//Random numbers and the surface BSDF for the path tracer: Lambert + GGX (Smith height-correlated, Heitz 2018 VNDF sampling),
//one-sample lobe choice by Fresnel weight; the power heuristic for MIS.
#ifndef RAY_BRDF_HLSLI
#define RAY_BRDF_HLSLI

#include "RaySky.hlsli"
#include "RayMaterial.hlsli"

#ifndef RAY_PI
#define RAY_PI 3.14159265358979
#endif

//---------------------------------------------------------------- PCG

uint RayPcg(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

struct RayRng
{
    uint s;
};

RayRng RayRngInit(uint2 px, uint frame)
{
    RayRng r;
    r.s = RayPcg(px.x + RayPcg(px.y + RayPcg(frame)));
    return r;
}

float RayRand(inout RayRng r)
{
    r.s = RayPcg(r.s);
    return (r.s >> 8) * (1.0 / 16777216.0);
}

float2 RayRand2(inout RayRng r)
{
    float a = RayRand(r);
    return float2(a, RayRand(r));
}

//---------------------------------------------------------------- frames

//orthonormal basis around n (Duff et al. 2017)
void RayBasis(float3 n, out float3 t, out float3 b)
{
    float s = (n.z >= 0) ? 1.0 : -1.0;
    float a = -1.0 / (s + n.z);
    float c = n.x * n.y * a;
    t = float3(1 + s * n.x * n.x * a, s * c, -s * n.x);
    b = float3(c, s + n.y * n.y * a, -n.y);
}

float3 RayToWorld(float3 v, float3 t, float3 b, float3 n) { return v.x * t + v.y * b + v.z * n; }
float3 RayToLocal(float3 v, float3 t, float3 b, float3 n) { return float3(dot(v, t), dot(v, b), dot(v, n)); }

float RayPowerHeuristic(float a, float b)
{
    float a2 = a * a, b2 = b * b;
    return (a2 + b2 > 0) ? a2 / (a2 + b2) : 0;
}

//---------------------------------------------------------------- GGX

float RayGgxD(float noh, float a2)
{
    float d = noh * noh * (a2 - 1) + 1;
    return a2 / (RAY_PI * d * d);
}

float RayGgxG1(float nov, float a2)
{
    return 2 * nov / (nov + sqrt(a2 + (1 - a2) * nov * nov));
}

float RayGgxG2(float nov, float nol, float a2)
{
    float gv = nol * sqrt(a2 + (1 - a2) * nov * nov);
    float gl = nov * sqrt(a2 + (1 - a2) * nol * nol);
    return 2 * nov * nol / (gv + gl);
}

//Heitz 2018: a microfacet normal visible from ve (local frame, z = normal)
float3 RayGgxSampleVndf(float3 ve, float alpha, float2 u)
{
    float3 vh = normalize(float3(alpha * ve.x, alpha * ve.y, ve.z));
    float lensq = vh.x * vh.x + vh.y * vh.y;
    float3 t1 = (lensq > 0) ? float3(-vh.y, vh.x, 0) * rsqrt(lensq) : float3(1, 0, 0);
    float3 t2 = cross(vh, t1);
    float r = sqrt(u.x);
    float phi = 2 * RAY_PI * u.y;
    float p1 = r * cos(phi), p2 = r * sin(phi);
    float s = 0.5 * (1 + vh.z);
    p2 = (1 - s) * sqrt(max(0, 1 - p1 * p1)) + s * p2;
    float3 nh = p1 * t1 + p2 * t2 + sqrt(max(0, 1 - p1 * p1 - p2 * p2)) * vh;
    return normalize(float3(alpha * nh.x, alpha * nh.y, max(1e-6, nh.z)));
}

//RayMaterials.FresnelDielectric: unpolarised, eta = n(other side) / n(this side); 1 past the critical angle
float RayFresnelDielectric(float cosI, float eta)
{
    cosI = saturate(cosI);
    float sinT2 = (1 - cosI * cosI) / (eta * eta);
    if (sinT2 >= 1) return 1;
    float cosT = sqrt(1 - sinT2);
    float rs = (cosI - eta * cosT) / (cosI + eta * cosT);
    float rp = (eta * cosI - cosT) / (eta * cosI + cosT);
    return 0.5 * (rs * rs + rp * rp);
}

float3 RayFresnelSchlick(float3 f0, float c)
{
    float m = saturate(1 - c);
    float m5 = m * m * m * m * m;
    return f0 + (1 - f0) * m5;
}

//---------------------------------------------------------------- the surface BSDF (local frame around the shading normal)

struct RayBsdf
{
    float3 Diffuse;   //albedo × (1 − metallic) × (1 − F(n·v)), Lambert
    float3 F0;
    float SpecScale;  //GTA's spec intensity scales the whole highlight, grazing Fresnel included (metals: 1)
    float Alpha;      //GGX alpha = roughness²
    float SpecProb;   //chance to sample the specular lobe
};

RayBsdf RayMakeBsdf(RaySurface s, float nov)
{
    RayBsdf b;
    float3 f0 = lerp(0.04.xxx, s.Albedo, saturate(s.Metallic));
    b.F0 = f0;
    b.SpecScale = lerp(saturate(s.Specular), 1.0, saturate(s.Metallic));
    b.Alpha = max(s.Roughness * s.Roughness, 0.002);
    float3 fv = b.SpecScale * RayFresnelSchlick(f0, nov);
    b.Diffuse = s.Albedo * (1 - saturate(s.Metallic)) * (1 - fv);
    float ws = RayLuminance(fv), wd = RayLuminance(b.Diffuse);
    if (ws <= 0) b.SpecProb = 0;
    else if (wd <= 0) b.SpecProb = 1;
    else b.SpecProb = clamp(ws / (ws + wd), 0.1, 0.9);
    return b;
}

//f(v, l) and its pdf (the one-sample mix), both local; f is 0 below the surface
float3 RayBsdfEval(RayBsdf b, float3 v, float3 l, out float pdf)
{
    pdf = 0;
    if ((v.z <= 0) || (l.z <= 0)) return 0;
    float3 f = b.Diffuse / RAY_PI;
    pdf = (1 - b.SpecProb) * l.z / RAY_PI;
    if (b.SpecProb > 0)
    {
        float3 h = normalize(v + l);
        float a2 = b.Alpha * b.Alpha;
        float d = RayGgxD(h.z, a2);
        float voh = saturate(dot(v, h));
        f += d * RayGgxG2(v.z, l.z, a2) * b.SpecScale * RayFresnelSchlick(b.F0, voh) / (4 * v.z * l.z);
        pdf += b.SpecProb * RayGgxG1(v.z, a2) * d / (4 * v.z);
    }
    return f;
}

//samples l; returns false when nothing usable came out
bool RayBsdfSample(RayBsdf b, float3 v, inout RayRng rng, out float3 l)
{
    float2 u = RayRand2(rng);
    if (RayRand(rng) < b.SpecProb)
    {
        float3 h = RayGgxSampleVndf(v, b.Alpha, u);
        l = reflect(-v, h);
    }
    else
    {
        float r = sqrt(u.x), phi = 2 * RAY_PI * u.y;
        l = float3(r * cos(phi), r * sin(phi), sqrt(max(0, 1 - u.x)));
    }
    return l.z > 0;
}

#endif
