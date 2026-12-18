//Physical sky — the GPU twin of RaySky.cs (keep the two in step): sky radiance in cd/m², sun and moon illuminance in lux,
//Z up. Clear sky: Preetham (Perez) by turbidity, held at the horizon while the sun is below it and fading by e per degree;
//clouds: CIE overcast mixed in by cloudiness; sun × (1 − cloudiness)². Lat-long map (RaySkyMap): φ from +X towards +Y, θ from +Z.
#ifndef RAY_SKY_HLSLI
#define RAY_SKY_HLSLI

#define RAY_PI 3.14159265358979
#define RAY_SUN_ANGULAR_RADIUS 0.00465
#define RAY_SUN_EXTRATERRESTRIAL_LUX 128000.0
#define RAY_GROUND_ALBEDO 0.3
static const float3 RayNightGlow = float3(0.00045, 0.0005, 0.00065);

float RayLuminance(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

float3 RaySafeNormal(float3 v, float3 fallback)
{
    float l = length(v);
    return (l > 1e-6) ? v / l : fallback;
}

float3 RayClearSun(float3 s, float turbidity)
{
    float sinH = s.z;
    float vis = saturate((sinH + RAY_SUN_ANGULAR_RADIUS) / (2 * RAY_SUN_ANGULAR_RADIUS));
    if (vis <= 0) return 0;
    float h = max(sinH, 0);
    float hDeg = asin(saturate(h)) * 180 / RAY_PI;
    float m = 1.0 / (h + 0.50572 * pow(hDeg + 6.07995, -1.6364));
    float tau = 0.1 * max(turbidity, 1);
    return RAY_SUN_EXTRATERRESTRIAL_LUX * exp(-tau * float3(0.65, 1.0, 1.6) * m) * vis;
}

float3 RaySunIlluminance(float3 sunDir, float turbidity, float cloudiness)
{
    float c = saturate(cloudiness);
    return RayClearSun(RaySafeNormal(sunDir, float3(0, 0, 1)), turbidity) * ((1 - c) * (1 - c));
}

float RayPerez(float cosTheta, float gamma, float thetaS, float A, float B, float C, float D, float E)
{
    float cg = cos(gamma), cs = cos(thetaS);
    float f = (1 + A * exp(B / cosTheta)) * (1 + C * exp(D * gamma) + E * cg * cg);
    float f0 = (1 + A * exp(B)) * (1 + C * exp(D * thetaS) + E * cs * cs);
    return f / f0;
}

float3 RayXyYToRgb(float x, float y, float Y)
{
    if (!(y > 1e-6)) return 0;
    float X = x / y * Y, Z = (1 - x - y) / y * Y;
    return max(0, float3(
        3.2406 * X - 1.5372 * Y - 0.4986 * Z,
        -0.9689 * X + 1.8758 * Y + 0.0415 * Z,
        0.0557 * X - 0.2040 * Y + 1.0570 * Z));
}

//sky lit by one light (sun or moon at full strength), no glow
float3 RaySkyScattered(float3 dir, float3 lightDir, float turbidity, float cloudiness)
{
    float3 d = RaySafeNormal(dir, float3(0, 0, 1));
    float3 s = RaySafeNormal(lightDir, float3(0, 0, 1));
    float T = clamp(turbidity, 1.7, 10);
    float c = saturate(cloudiness);

    float elevDeg = asin(clamp(s.z, -1, 1)) * 180 / RAY_PI;
    float twilight = (elevDeg >= 0) ? 1 : exp(elevDeg);
    float3 sh = float3(s.xy, max(s.z, 0));
    float hl = length(s.xy);
    if (s.z < 0) sh = (hl > 1e-4) ? float3(s.xy / hl, 0) : float3(1, 0, 0);
    float thetaS = acos(saturate(sh.z));

    float ground = 1;
    if (d.z < 0) ground = 1 + (RAY_GROUND_ALBEDO - 1) * saturate(-d.z / 0.05);
    float cosTheta = max(d.z, 0.01);
    float3 dc = normalize(float3(d.xy, cosTheta));
    float gamma = acos(clamp(dot(dc, sh), -1, 1));

    float chi = (4.0 / 9.0 - T / 120.0) * (RAY_PI - 2 * thetaS);
    float Yz = ((4.0453 * T - 4.9710) * tan(chi) - 0.2155 * T + 2.4192) * 1000.0;
    float t1 = thetaS, t2 = t1 * t1, t3 = t2 * t1, TT = T * T;
    float xz = TT * (0.00166 * t3 - 0.00375 * t2 + 0.00209 * t1) + T * (-0.02903 * t3 + 0.06377 * t2 - 0.03202 * t1 + 0.00394) + (0.11693 * t3 - 0.21196 * t2 + 0.06052 * t1 + 0.25886);
    float yz = TT * (0.00275 * t3 - 0.00610 * t2 + 0.00317 * t1) + T * (-0.04214 * t3 + 0.08970 * t2 - 0.04153 * t1 + 0.00516) + (0.15346 * t3 - 0.26756 * t2 + 0.06670 * t1 + 0.26688);

    float Y = Yz * RayPerez(cosTheta, gamma, thetaS, 0.1787 * T - 1.4630, -0.3554 * T + 0.4275, -0.0227 * T + 5.3251, 0.1206 * T - 2.5771, -0.0670 * T + 0.3703);
    float x = xz * RayPerez(cosTheta, gamma, thetaS, -0.0193 * T - 0.2592, -0.0665 * T + 0.0008, -0.0004 * T + 0.2125, -0.0641 * T - 0.8989, -0.0033 * T + 0.0452);
    float y = yz * RayPerez(cosTheta, gamma, thetaS, -0.0167 * T - 0.2608, -0.0950 * T + 0.0092, -0.0079 * T + 0.2102, -0.0441 * T - 1.6537, -0.0109 * T + 0.0529);
    float3 clear = RayXyYToRgb(x, y, Y) * twilight;

    float eh = 0.2 * (RayLuminance(RayClearSun(s, T)) * max(s.z, 0) + RAY_PI * Yz * twilight);
    float lz = 9.0 / (7.0 * RAY_PI) * eh;
    float3 overcast = lz * (1 + 2 * cosTheta) / 3;

    return max(0, (clear * (1 - c) + overcast * c) * ground);
}

float3 RaySkyRadiance(float3 dir, float3 sunDir, float turbidity, float cloudiness)
{
    return RaySkyScattered(dir, sunDir, turbidity, cloudiness) + RayNightGlow;
}

//---------------------------------------------------------------- the baked map (RaySkyMap)

float2 RaySkyMapUV(float3 dir)
{
    float phi = atan2(dir.y, dir.x);
    if (phi < 0) phi += 2 * RAY_PI;
    return float2(phi / (2 * RAY_PI), acos(clamp(dir.z, -1, 1)) / RAY_PI);
}

float3 RaySkyMapDirection(float2 uv)
{
    float phi = uv.x * 2 * RAY_PI, theta = uv.y * RAY_PI;
    float st = sin(theta);
    return float3(st * cos(phi), st * sin(phi), cos(theta));
}

//---------------------------------------------------------------- importance sampling the baked map (RaySkyMap CDF buffer)

#define RAY_SKY_W 512
#define RAY_SKY_H 256

float RaySkyCdf(ByteAddressBuffer c, uint i) { return asfloat(c.Load(i * 4)); }

//first index in [base, base + n) whose CDF value is > u
uint RaySkyFind(ByteAddressBuffer c, uint base, uint n, float u)
{
    uint lo = 0, hi = n - 1;
    while (lo < hi)
    {
        uint mid = (lo + hi) / 2;
        if (RaySkyCdf(c, base + mid) > u) hi = mid; else lo = mid + 1;
    }
    return lo;
}

float RaySkyIntegral(ByteAddressBuffer c) { return RaySkyCdf(c, RAY_SKY_W * RAY_SKY_H + RAY_SKY_H); }

//probability of texel (x, y)
float RaySkyTexelProb(ByteAddressBuffer c, uint x, uint y)
{
    uint m = RAY_SKY_W * RAY_SKY_H;
    float py = RaySkyCdf(c, m + y) - ((y > 0) ? RaySkyCdf(c, m + y - 1) : 0);
    float px = RaySkyCdf(c, y * RAY_SKY_W + x) - ((x > 0) ? RaySkyCdf(c, y * RAY_SKY_W + x - 1) : 0);
    return max(px, 0) * max(py, 0);
}

uint2 RaySkyTexel(float3 dir)
{
    float2 uv = RaySkyMapUV(dir);
    return min(uint2(uv * float2(RAY_SKY_W, RAY_SKY_H)), uint2(RAY_SKY_W - 1, RAY_SKY_H - 1));
}

//pdf per solid angle of sampling dir (uniform inside the chosen texel in φ, θ)
float RaySkyPdf(ByteAddressBuffer c, float3 dir)
{
    uint2 t = RaySkyTexel(dir);
    float st = sqrt(saturate(1 - dir.z * dir.z));
    float area = (2 * RAY_PI / RAY_SKY_W) * (RAY_PI / RAY_SKY_H) * max(st, 1e-6);
    return RaySkyTexelProb(c, t.x, t.y) / area;
}

float3 RaySkySample(ByteAddressBuffer c, float2 u, out float pdf, out uint2 texel)
{
    uint m = RAY_SKY_W * RAY_SKY_H;
    uint y = RaySkyFind(c, m, RAY_SKY_H, u.y);
    float y0 = (y > 0) ? RaySkyCdf(c, m + y - 1) : 0, y1 = RaySkyCdf(c, m + y);
    uint x = RaySkyFind(c, y * RAY_SKY_W, RAY_SKY_W, u.x);
    float x0 = (x > 0) ? RaySkyCdf(c, y * RAY_SKY_W + x - 1) : 0, x1 = RaySkyCdf(c, y * RAY_SKY_W + x);
    float jx = saturate((u.x - x0) / max(x1 - x0, 1e-12));
    float jy = saturate((u.y - y0) / max(y1 - y0, 1e-12));
    float2 uv = float2((x + jx) / RAY_SKY_W, (y + jy) / RAY_SKY_H);
    float3 dir = RaySkyMapDirection(uv);
    float st = sqrt(saturate(1 - dir.z * dir.z));
    float area = (2 * RAY_PI / RAY_SKY_W) * (RAY_PI / RAY_SKY_H) * max(st, 1e-6);
    pdf = max(x1 - x0, 0) * max(y1 - y0, 0) / area;
    texel = uint2(x, y);
    return dir;
}

#endif
