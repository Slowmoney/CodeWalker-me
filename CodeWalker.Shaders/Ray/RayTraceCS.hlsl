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

//opacity test of a non-opaque candidate (cutout / stochastic materials); glass and water: hit by path rays, let through by shadow rays
bool RayCandidateKeeps(uint inst, uint prim, float2 bc, float coneWidth, float3x4 o2w, float3 dir, bool shadow, inout RayRng rng)
{
    RayInstanceRec r = RayLoadInstance(inst);
    RayMaterial m = RayLoadMaterial(Raw[NonUniformResourceIndex(F.MatSrv)], r.MaterialIndex);
    if ((m.AlphaMode == RAY_ALPHA_GLASS) || (m.AlphaMode == RAY_ALPHA_WATER)) return !shadow;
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
                width + spread * q.CandidateTriangleRayT(), q.CandidateObjectToWorld3x4(), d, false, rng))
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
                width, q.CandidateObjectToWorld3x4(), d, true, rng))
                q.CommitNonOpaqueTriangleHit();
        }
    }
    return q.CommittedStatus() == COMMITTED_NOTHING;
}

struct RayShadingPoint
{
    float3 P, Ng, Ns, Tangent, Bitangent;
    RaySurface S;
    uint Mode;  //RayMaterial.AlphaMode
    bool Front; //the ray came from the side the triangle (and its geometric normal) faces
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
    bool front = dot(ng, dir) <= 0;
    if (!front) ng = -ng; //two-sided: face the ray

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
    if (((F.Flags & RAY_FRAME_WET) != 0) && (m.AlphaMode != RAY_ALPHA_GLASS) && (m.AlphaMode != RAY_ALPHA_WATER) && (ng.z >= 0.7))
    {
        //rain: an upward surface turns glossy (RayMaterials.WetSurface)
        sp.S.Roughness *= 0.35;
        sp.S.Specular = min(sp.S.Specular * 1.5, 1);
    }
    sp.Ns = sp.S.Normal;
    if (dot(sp.Ns, ng) < 0) sp.Ns = normalize(sp.Ns - ng * (dot(sp.Ns, ng) * 1.01));
    sp.Ng = ng;
    sp.Tangent = tw; sp.Bitangent = bt;
    sp.Mode = m.AlphaMode;
    sp.Front = front;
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

//haze: Henyey-Greenstein phase (strong forward peak: bright shafts looking towards the sun); cosTheta between the light's
//travel and the view ray's, i.e. dot(direction to the light, ray direction)
#define RAY_HAZE_G 0.76
float RayHazePhase(float cosTheta)
{
    float g = RAY_HAZE_G;
    return (1 - g * g) / (4 * RAY_PI * pow(max(1 + g * g - 2 * g * cosTheta, 1e-6), 1.5));
}

//single scattering of the sun, the moon and the sky in the air along a camera ray segment [0, seg]: one point by distance
//sampling (pdf ∝ σ·e^(−σt) on the segment), so the estimate is (1 − e^(−σ·seg)) × the light scattered towards the eye there
float3 RayHazeInscatter(float3 o, float3 d, float seg, float3 skyAmbient, bool sun, bool moon, inout RayRng rng)
{
    float sigma = F.HazeDensity;
    float a = 1 - exp(-sigma * seg);
    float t = -log(max(1 - RayRand(rng) * a, 1e-12)) / sigma;
    float3 p = o + d * t;
    float3 Ls = skyAmbient; //an even sky: the phase integrates to 1
    if (sun)
    {
        float3 wl = RayDiscSample(F.SunDir, F.SunRadius, RayRand2(rng));
        if (RayVisible(p, wl, 1e7, 0, rng)) Ls += F.SunIlluminance * RayHazePhase(dot(wl, d));
    }
    if (moon)
    {
        float3 wl = RayDiscSample(F.MoonDir, F.SunRadius, RayRand2(rng));
        if (RayVisible(p, wl, 1e7, 0, rng)) Ls += F.MoonIlluminance * RayHazePhase(dot(wl, d));
    }
    return a * Ls;
}

//water: eta 1.33; absorption per metre (red goes first), and the light scattered back by the water body
#define RAY_WATER_ETA 1.33
static const float3 RayWaterSigma = float3(0.40, 0.09, 0.07);
static const float3 RayWaterAlbedo = float3(0.03, 0.16, 0.20);

//small wind waves on (near-)horizontal water: a sum of four sines; n faces the ray, so does the result
float3 RayWaterNormal(float3 p, float3 n)
{
    if (abs(n.z) < 0.7) return n;
    static const float4 W[4] = { float4(0.83, 0.55, 0.9, 0.035), float4(-0.42, 0.91, 1.7, 0.02), float4(0.97, -0.24, 3.1, 0.012), float4(-0.71, -0.70, 5.3, 0.006) };
    float2 g = 0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float k = W[i].z;
        g += W[i].xy * (W[i].w * k * cos(dot(W[i].xy, p.xy) * k + i * 1.7));
    }
    float3 w = normalize(float3(-g, 1));
    return (n.z < 0) ? float3(w.xy, -w.z) : w;
}

float3 RayOffset(float3 p, float3 n)
{
    float m = max(max(abs(p.x), abs(p.y)), abs(p.z));
    return p + n * (0.0015 + m * 4e-6);
}

//under water: the transmittance of a straight path from p up to the water surface along wl
float3 RayWaterPath(bool inWater, float waterZ, float3 p, float3 wl)
{
    if (!inWater) return 1;
    if (wl.z <= 0.02) return 0;
    return exp(-RayWaterSigma * (max(waterZ - p.z, 0) / wl.z));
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
    bool lastSpecular = true; //camera ray, or a mirror/glass/water event: what it sees counts in full (no MIS)
    bool inWater = false;
    float waterZ = 0;
    int specularEvents = 0;
    //light reaching into water from above (sun, moon, zenith sky), for the water body's own glow
    float3 zenith = RaySkyPoint(RaySkyTexel(float3(0, 0, 1)));
    float3 waterDown = F.SunIlluminance * max(F.SunDir.z, 0) + F.MoonIlluminance * max(F.MoonDir.z, 0) + zenith * RAY_PI;
    bool hazeRay = F.HazeDensity > 0; //the camera ray, through its glass and water events
    for (int bounce = 0; bounce <= (int)F.MaxBounces; bounce++)
    {
        RayHit h = RayTraceClosest(o, d, 1e7, width, spread, rng);
        if (hazeRay && !inWater)
        {
            //the air between here and the hit (or the sky, HazeFar away) glows and dims what lies behind it
            float seg = min(h.Hit ? h.T : F.HazeFar, F.HazeFar);
            L += T * RayHazeInscatter(o, d, seg, zenith, sun, moon, rng);
            T *= exp(-F.HazeDensity * seg);
        }
        if (inWater)
        {
            float3 tr = exp(-RayWaterSigma * min(h.T, 200));
            L += T * (1 - tr) * RayWaterAlbedo * waterDown / RAY_PI;
            T *= tr;
        }
        if (!h.Hit)
        {
            if (lastSpecular)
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

        //glass (thin, no offset) and water (refracting): a smooth dielectric event, not counted as a bounce
        bool water = sp.Mode == RAY_ALPHA_WATER;
        if ((water || (sp.Mode == RAY_ALPHA_GLASS)) && (water || (RayRand(rng) >= sp.S.Opacity)) && (specularEvents < 12))
        {
            specularEvents++;
            float3 n = water ? RayWaterNormal(sp.P, sp.Ns) : sp.Ns;
            float cosI = saturate(dot(-d, n));
            float eta = water ? (sp.Front ? RAY_WATER_ETA : 1.0 / RAY_WATER_ETA) : 1.5;
            float fr = RayFresnelDielectric(cosI, eta);
            float pr = water ? fr : 2 * fr / (1 + fr); //thin glass: the inter-reflections of its two faces summed
            float3 nd;
            float3 side;
            if (RayRand(rng) < pr)
            {
                nd = reflect(d, n);
                side = sp.Ng;
            }
            else
            {
                nd = water ? refract(d, n, 1.0 / eta) : d;
                side = -sp.Ng;
                if (water)
                {
                    inWater = sp.Front;
                    waterZ = sp.P.z;
                }
            }
            if (dot(nd, side) <= 0) nd = reflect(nd, side); //a wave normal tipped it back through the surface
            //the haze stays on a path seen straight through glass and in mirrors: shafts behind windows and on the water
            o = RayOffset(sp.P, side);
            d = normalize(nd);
            lastSpecular = true;
            bounce--;
            continue;
        }
        hazeRay = false;
        if (bounce == (int)F.MaxBounces) break;

        float3 tt, bb;
        RayBasis(sp.Ns, tt, bb);
        float3 v = RayToLocal(-d, tt, bb, sp.Ns);
        if (v.z <= 1e-5) v = normalize(float3(v.xy, 1e-5));
        RayBsdf bsdf = RayMakeBsdf(sp.S, v.z);
        float3 po = RayOffset(sp.P, sp.Ng);

        //next-event estimation; under water, light from above loses what the water absorbs on the way up to its surface
        float3 nee = T;
        if (sun)
        {
            float3 wl = RayDiscSample(F.SunDir, F.SunRadius, RayRand2(rng));
            if (dot(wl, sp.Ng) > 0)
            {
                float pb;
                float3 f = RayBsdfEval(bsdf, v, RayToLocal(wl, tt, bb, sp.Ns), pb);
                if (any(f > 0) && RayVisible(po, wl, 1e7, width, rng))
                    L += nee * RayWaterPath(inWater, waterZ, sp.P, wl) * f * max(dot(wl, sp.Ns), 0) * F.SunIlluminance * RayPowerHeuristic(discPdf, pb);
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
                    L += nee * RayWaterPath(inWater, waterZ, sp.P, wl) * f * max(dot(wl, sp.Ns), 0) * F.MoonIlluminance * RayPowerHeuristic(discPdf, pb);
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
                    L += nee * RayWaterPath(inWater, waterZ, sp.P, wl) * f * max(dot(wl, sp.Ns), 0) * RaySkyPoint(texel) / pl * RayPowerHeuristic(pl, pb);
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
                        L += nee * RayWaterPath(inWater, waterZ, sp.P, wl) * f * max(dot(wl, sp.Ns), 0) * lamp.Intensity * att * W;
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
        lastSpecular = false;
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
    id.y += RC.Extra[0].x; //rows [Extra[0].x, Extra[0].y): a capture traces a big picture in slices
    if ((id.x >= F.Width) || (id.y >= F.Height) || (id.y >= RC.Extra[0].y)) return;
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
