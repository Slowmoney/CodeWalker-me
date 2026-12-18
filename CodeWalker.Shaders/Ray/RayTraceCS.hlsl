//The path tracer: RC.Count passes per pixel per dispatch, added into the accumulation texture (rgb sum, a = passes).
//Light: sun and moon discs (cone NEE), the baked sky (CDF NEE), emissive surfaces (hit only); MIS (power heuristic) against
//the BSDF; Russian roulette after the 3rd bounce. RC.Pass bit 0: overwrite the accumulation instead of adding (reset).
//Scene: TLAS (root t0), instance records Raw[F.InstSrv] (RayGpuScene, 80 bytes: data SRV, VB offset, IB offset, material,
//tint V, flags, 2 pad, 12 layout uints with VB offset already added), materials Raw[F.MatSrv].
#include "RayCommon.hlsli"
#include "RaySky.hlsli"
#include "RayMaterial.hlsli"
#include "RayBrdf.hlsli"

#include "RayFrame.hlsli"
#include "RayLights.hlsli"

#define RAY_INSTANCE_STRIDE 80

struct RayInstanceRec
{
    uint DataSrv, IBOffset, MaterialIndex, Flags;
    float TintV;
    RayVertexLayout Layout;
};

RayInstanceRec RayLoadInstance(uint id)
{
    ByteAddressBuffer b = Raw[NonUniformResourceIndex(F.InstSrv)];
    uint a = id * RAY_INSTANCE_STRIDE;
    uint4 r0 = b.Load4(a), r1 = b.Load4(a + 16);
    RayInstanceRec r;
    r.DataSrv = r0.x; r.IBOffset = r0.z; r.MaterialIndex = r0.w;
    r.TintV = asfloat(r1.x); r.Flags = r1.y;
    r.Layout = RayLayoutFromRows(b.Load4(a + 32), b.Load4(a + 48), b.Load4(a + 64));
    return r;
}

uint3 RayLoadTriangle(ByteAddressBuffer vb, uint ibOffset, uint prim)
{
    uint addr = ibOffset + prim * 6;
    uint2 w = vb.Load2(addr & ~3u);
    if (addr & 2) return uint3(w.x >> 16, w.y & 0xFFFF, w.y >> 16);
    return uint3(w.x & 0xFFFF, w.x >> 16, w.y & 0xFFFF);
}

//opacity test of a non-opaque candidate (cutout / stochastic materials)
bool RayCandidateKeeps(uint inst, uint prim, float2 bc, float coneWidth, float3x4 o2w, float3 dir, inout RayRng rng)
{
    RayInstanceRec r = RayLoadInstance(inst);
    RayMaterial m = RayLoadMaterial(Raw[NonUniformResourceIndex(F.MatSrv)], r.MaterialIndex);
    ByteAddressBuffer vb = Raw[NonUniformResourceIndex(r.DataSrv)];
    uint3 t = RayLoadTriangle(vb, r.IBOffset, prim);
    float3 w = float3(1 - bc.x - bc.y, bc.x, bc.y);
    float2 uv0 = RayLoadUV(vb, r.Layout, t.x, 0) * w.x + RayLoadUV(vb, r.Layout, t.y, 0) * w.y + RayLoadUV(vb, r.Layout, t.z, 0) * w.z;
    float2 uv1 = RayLoadUV(vb, r.Layout, t.x, 1) * w.x + RayLoadUV(vb, r.Layout, t.y, 1) * w.y + RayLoadUV(vb, r.Layout, t.z, 1) * w.z;
    float3 q0 = mul(o2w, float4(RayLoadPosition(vb, r.Layout, t.x), 1));
    float3 q1 = mul(o2w, float4(RayLoadPosition(vb, r.Layout, t.y), 1));
    float3 q2 = mul(o2w, float4(RayLoadPosition(vb, r.Layout, t.z), 1));
    float3 gn = normalize(cross(q1 - q0, q2 - q0));
    float lod = RayLodBase(q0, q1, q2, RayLoadUV(vb, r.Layout, t.x, 0), RayLoadUV(vb, r.Layout, t.y, 0), RayLoadUV(vb, r.Layout, t.z, 0), coneWidth, dot(gn, dir));
    float a = RayMaterialOpacity(m, uv0, uv1, lod);
    if (m.AlphaMode == RAY_ALPHA_CUTOUT) return a >= m.AlphaCutoff;
    if (m.AlphaMode == RAY_ALPHA_STOCHASTIC) return RayRand(rng) < a;
    return true;
}

struct RayHit
{
    bool Hit;
    uint Instance, Prim;
    float2 Bary;
    float T;
    float3x4 ObjectToWorld, WorldToObject;
};

//cone: width at the origin + spread (radians) per unit of distance
RayHit RayTraceClosest(float3 o, float3 d, float tmax, float width, float spread, inout RayRng rng)
{
    RayDesc ray;
    ray.Origin = o; ray.Direction = d; ray.TMin = 0; ray.TMax = tmax;
    RayQuery<RAY_FLAG_NONE> q;
    q.TraceRayInline(Scene, RAY_FLAG_NONE, 0xFF, ray);
    while (q.Proceed())
    {
        if (q.CandidateType() == CANDIDATE_NON_OPAQUE_TRIANGLE)
        {
            if (RayCandidateKeeps(q.CandidateInstanceID(), q.CandidatePrimitiveIndex(), q.CandidateTriangleBarycentrics(),
                width + spread * q.CandidateTriangleRayT(), q.CandidateObjectToWorld3x4(), d, rng))
                q.CommitNonOpaqueTriangleHit();
        }
    }
    RayHit h;
    h.Hit = (q.CommittedStatus() == COMMITTED_TRIANGLE_HIT);
    h.Instance = 0; h.Prim = 0; h.Bary = 0; h.T = tmax;
    h.ObjectToWorld = 0; h.WorldToObject = 0;
    if (h.Hit)
    {
        h.Instance = q.CommittedInstanceID();
        h.Prim = q.CommittedPrimitiveIndex();
        h.Bary = q.CommittedTriangleBarycentrics();
        h.T = q.CommittedRayT();
        h.ObjectToWorld = q.CommittedObjectToWorld3x4();
        h.WorldToObject = q.CommittedWorldToObject3x4();
    }
    return h;
}

bool RayVisible(float3 o, float3 d, float tmax, float width, inout RayRng rng)
{
    RayDesc ray;
    ray.Origin = o; ray.Direction = d; ray.TMin = 0; ray.TMax = tmax;
    RayQuery<RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH> q;
    q.TraceRayInline(Scene, RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH, 0xFF, ray);
    while (q.Proceed())
    {
        if (q.CandidateType() == CANDIDATE_NON_OPAQUE_TRIANGLE)
        {
            if (RayCandidateKeeps(q.CandidateInstanceID(), q.CandidatePrimitiveIndex(), q.CandidateTriangleBarycentrics(),
                width, q.CandidateObjectToWorld3x4(), d, rng))
                q.CommitNonOpaqueTriangleHit();
        }
    }
    return q.CommittedStatus() == COMMITTED_NOTHING;
}

struct RayShadingPoint
{
    float3 P, Ng, Ns, Tangent, Bitangent;
    RaySurface S;
};

RayShadingPoint RayShade(RayHit h, float3 dir, float coneWidth)
{
    RayInstanceRec r = RayLoadInstance(h.Instance);
    RayMaterial m = RayLoadMaterial(Raw[NonUniformResourceIndex(F.MatSrv)], r.MaterialIndex);
    ByteAddressBuffer vb = Raw[NonUniformResourceIndex(r.DataSrv)];
    uint3 t = RayLoadTriangle(vb, r.IBOffset, h.Prim);
    float3 w = float3(1 - h.Bary.x - h.Bary.y, h.Bary.x, h.Bary.y);
    RayVertexLayout l = r.Layout;

    float3 p0 = mul(h.ObjectToWorld, float4(RayLoadPosition(vb, l, t.x), 1));
    float3 p1 = mul(h.ObjectToWorld, float4(RayLoadPosition(vb, l, t.y), 1));
    float3 p2 = mul(h.ObjectToWorld, float4(RayLoadPosition(vb, l, t.z), 1));
    RayShadingPoint sp;
    sp.P = p0 * w.x + p1 * w.y + p2 * w.z;
    float3 ng = cross(p1 - p0, p2 - p0);
    float ngl = length(ng);
    ng = (ngl > 1e-20) ? ng / ngl : -dir;
    if (dot(ng, dir) > 0) ng = -ng; //two-sided: face the ray

    float3x3 n2w = (float3x3)h.WorldToObject; //normals: mul(n, W)
    float3 n = RayLoadNormal(vb, l, t.x) * w.x + RayLoadNormal(vb, l, t.y) * w.y + RayLoadNormal(vb, l, t.z) * w.z;
    n = mul(n, n2w);
    float nl = length(n);
    n = (nl > 1e-12) ? n / nl : ng;
    if (dot(n, ng) < 0) n = -n;

    float4 tg = RayLoadTangent(vb, l, t.x) * w.x + RayLoadTangent(vb, l, t.y) * w.y + RayLoadTangent(vb, l, t.z) * w.z;
    float3 tw = mul((float3x3)h.ObjectToWorld, tg.xyz);
    tw = tw - n * dot(n, tw);
    float tl = length(tw);
    float3 bt;
    if (tl > 1e-8)
    {
        tw /= tl;
        bt = cross(n, tw) * ((tg.w < 0) ? -1.0 : 1.0);
    }
    else RayBasis(n, tw, bt);

    RayHitAttribs a;
    a.Normal = n; a.Tangent = tw; a.Bitangent = bt;
    a.UV0 = RayLoadUV(vb, l, t.x, 0) * w.x + RayLoadUV(vb, l, t.y, 0) * w.y + RayLoadUV(vb, l, t.z, 0) * w.z;
    a.UV1 = RayLoadUV(vb, l, t.x, 1) * w.x + RayLoadUV(vb, l, t.y, 1) * w.y + RayLoadUV(vb, l, t.z, 1) * w.z;
    a.Colour0 = RayLoadColour(vb, l, t.x, 0) * w.x + RayLoadColour(vb, l, t.y, 0) * w.y + RayLoadColour(vb, l, t.z, 0) * w.z;
    a.Colour1 = RayLoadColour(vb, l, t.x, 1) * w.x + RayLoadColour(vb, l, t.y, 1) * w.y + RayLoadColour(vb, l, t.z, 1) * w.z;
    a.TintV = r.TintV;
    a.Lod = RayLodBase(p0, p1, p2, RayLoadUV(vb, l, t.x, 0), RayLoadUV(vb, l, t.y, 0), RayLoadUV(vb, l, t.z, 0), coneWidth, dot(ng, dir));
    sp.S = RayEvalMaterial(m, a);
    sp.Ns = sp.S.Normal;
    if (dot(sp.Ns, ng) < 0) sp.Ns = normalize(sp.Ns - ng * (dot(sp.Ns, ng) * 1.01));
    sp.Ng = ng;
    sp.Tangent = tw; sp.Bitangent = bt;
    return sp;
}

//disc light (sun, moon): radiance towards d, 0 outside the disc
float3 RayDiscRadiance(float3 d, float3 lightDir, float3 illuminance, float radius)
{
    if (dot(d, lightDir) <= 0) return 0;
    float s = length(cross(d, lightDir));
    if (s > radius) return 0;
    return illuminance / (RAY_PI * radius * radius);
}

float3 RayDiscSample(float3 lightDir, float radius, float2 u)
{
    float3 t, b;
    RayBasis(lightDir, t, b);
    float r = radius * sqrt(u.x), phi = 2 * RAY_PI * u.y;
    return normalize(lightDir + t * (r * cos(phi)) + b * (r * sin(phi)));
}

float3 RaySkyPoint(uint2 texel)
{
    return Tex2D[NonUniformResourceIndex(F.SkySrv)].Load(int3(texel, 0)).rgb * F.SkyScale;
}

float3 RayOffset(float3 p, float3 n)
{
    float m = max(max(abs(p.x), abs(p.y)), abs(p.z));
    return p + n * (0.0015 + m * 4e-6);
}

//spread: the camera's pixel angle; the cone widens by it per metre, and by ~1° per metre after the first bounce
float3 RayTracePath(float3 o, float3 d, float spread, inout RayRng rng)
{
    float width = 0;
    ByteAddressBuffer cdf = Raw[NonUniformResourceIndex(F.CdfSrv)];
    bool sky = RaySkyIntegral(cdf) > 0;
    float discPdf = 1.0 / (RAY_PI * F.SunRadius * F.SunRadius);
    bool sun = (RayLuminance(F.SunIlluminance) > 0) && (F.SunDir.z > -F.SunRadius);
    bool moon = (RayLuminance(F.MoonIlluminance) > 0) && (F.MoonDir.z > -F.SunRadius);
    float3 L = 0, T = 1;
    float lastPdf = 0;
    for (uint bounce = 0; bounce <= F.MaxBounces; bounce++)
    {
        RayHit h = RayTraceClosest(o, d, 1e7, width, spread, rng);
        if (!h.Hit)
        {
            if (bounce == 0)
            {
                L += T * Tex2D[NonUniformResourceIndex(F.SkySrv)].SampleLevel(SampWrap, RaySkyMapUV(d), 0).rgb * F.SkyScale;
                L += T * (RayDiscRadiance(d, F.SunDir, F.SunIlluminance, F.SunRadius) + RayDiscRadiance(d, F.MoonDir, F.MoonIlluminance, F.SunRadius));
            }
            else
            {
                if (sky) L += T * RaySkyPoint(RaySkyTexel(d)) * RayPowerHeuristic(lastPdf, RaySkyPdf(cdf, d));
                float wd = RayPowerHeuristic(lastPdf, discPdf);
                L += T * wd * (RayDiscRadiance(d, F.SunDir, F.SunIlluminance, F.SunRadius) + RayDiscRadiance(d, F.MoonDir, F.MoonIlluminance, F.SunRadius));
            }
            break;
        }
        width += spread * h.T;
        RayShadingPoint sp = RayShade(h, d, width);
        L += T * sp.S.Emission;
        if (bounce == F.MaxBounces) break;

        float3 tt, bb;
        RayBasis(sp.Ns, tt, bb);
        float3 v = RayToLocal(-d, tt, bb, sp.Ns);
        if (v.z <= 1e-5) v = normalize(float3(v.xy, 1e-5));
        RayBsdf bsdf = RayMakeBsdf(sp.S, v.z);
        float3 po = RayOffset(sp.P, sp.Ng);

        //next-event estimation
        if (sun)
        {
            float3 wl = RayDiscSample(F.SunDir, F.SunRadius, RayRand2(rng));
            if (dot(wl, sp.Ng) > 0)
            {
                float pb;
                float3 f = RayBsdfEval(bsdf, v, RayToLocal(wl, tt, bb, sp.Ns), pb);
                if (any(f > 0) && RayVisible(po, wl, 1e7, width, rng))
                    L += T * f * max(dot(wl, sp.Ns), 0) * F.SunIlluminance * RayPowerHeuristic(discPdf, pb);
            }
        }
        if (moon)
        {
            float3 wl = RayDiscSample(F.MoonDir, F.SunRadius, RayRand2(rng));
            if (dot(wl, sp.Ng) > 0)
            {
                float pb;
                float3 f = RayBsdfEval(bsdf, v, RayToLocal(wl, tt, bb, sp.Ns), pb);
                if (any(f > 0) && RayVisible(po, wl, 1e7, width, rng))
                    L += T * f * max(dot(wl, sp.Ns), 0) * F.MoonIlluminance * RayPowerHeuristic(discPdf, pb);
            }
        }
        if (sky)
        {
            float pl;
            uint2 texel;
            float3 wl = RaySkySample(cdf, RayRand2(rng), pl, texel);
            if ((pl > 0) && (dot(wl, sp.Ng) > 0))
            {
                float pb;
                float3 f = RayBsdfEval(bsdf, v, RayToLocal(wl, tt, bb, sp.Ns), pb);
                if (any(f > 0) && RayVisible(po, wl, 1e7, width, rng))
                    L += T * f * max(dot(wl, sp.Ns), 0) * RaySkyPoint(texel) / pl * RayPowerHeuristic(pl, pb);
            }
        }
        if (F.LightCount > 0)
        {
            //one lamp by RIS; lamps have no geometry of their own, so no MIS (their bulbs are emissive surfaces, found by BSDF rays)
            RayLight lamp;
            float W;
            if (RayPickLight(Raw[NonUniformResourceIndex(F.LightSrv)], Raw[NonUniformResourceIndex(F.GridSrv)], sp.P, sp.Ns, rng, lamp, W))
            {
                float3 lp = RayLightPoint(lamp, float3(RayRand2(rng), RayRand(rng)));
                float3 tv = lp - sp.P;
                float dd = length(tv);
                float3 wl = tv / max(dd, 1e-6);
                if ((dd > 1e-4) && (dot(wl, sp.Ng) > 0))
                {
                    float att = RayLightAttenuation(dd, lamp.Falloff) * RayLightCone(lamp, -wl);
                    float pb;
                    float3 f = RayBsdfEval(bsdf, v, RayToLocal(wl, tt, bb, sp.Ns), pb);
                    //the shadow ray stops short of the lamp: its own housing and bulb must not shade it
                    float tmax = dd - max(0.5, 2 * lamp.Radius);
                    if ((att > 0) && any(f > 0) && ((tmax <= 0) || RayVisible(po, wl, tmax, width, rng)))
                        L += T * f * max(dot(wl, sp.Ns), 0) * lamp.Intensity * att * W;
                }
            }
        }

        //continue the path
        float3 ll;
        if (!RayBsdfSample(bsdf, v, rng, ll)) break;
        float pdf;
        float3 f = RayBsdfEval(bsdf, v, ll, pdf);
        float3 wi = RayToWorld(ll, tt, bb, sp.Ns);
        if ((pdf <= 0) || (dot(wi, sp.Ng) <= 0)) break;
        T *= f * ll.z / pdf;
        lastPdf = pdf;
        if (bounce >= 3)
        {
            float q = clamp(max(T.x, max(T.y, T.z)), 0.05, 0.95);
            if (RayRand(rng) > q) break;
            T /= q;
        }
        o = po;
        d = wi;
        spread = max(spread, 0.02);
    }
    return L;
}

[RootSignature(RAY_RS)]
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if ((id.x >= F.Width) || (id.y >= F.Height)) return;
    float3 sum = 0;
    for (uint p = 0; p < RC.Count; p++)
    {
        RayRng rng = RayRngInit(id.xy, F.FrameIndex + p);
        float2 j = RayRand2(rng);
        float sx = ((id.x + j.x) / F.Width * 2 - 1) * F.TanHalfFov * F.Aspect;
        float sy = (1 - (id.y + j.y) / F.Height * 2) * F.TanHalfFov;
        float3 d = normalize(F.CamForward + F.CamRight * sx + F.CamUp * sy);
        float3 c = RayTracePath(F.CamPos, d, 2 * F.TanHalfFov / F.Height, rng);
        if (all(isfinite(c))) sum += max(c, 0);
    }
    RWTexture2D<float4> acc = RWTex2D[F.AccumUav];
    float4 prev = ((RC.Pass & 1) != 0) ? 0 : acc[id.xy];
    acc[id.xy] = prev + float4(sum, RC.Count);
}
