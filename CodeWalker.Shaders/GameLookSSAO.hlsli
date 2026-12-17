//SSAO for the game look ("Как в игре"), the shared part of GameLookSSAOPS(_MS).
//The game's own AO (ssao.fxc: CP/QS mixes, multi-resolution passes) ends in AO^g_SSAOStrength and is decoded in the directional pass
//as part of the ambient factors (see GameLookLighting.cs). This is one pass of scalable ambient obscurance (McGuire et al. 2012)
//over CodeWalker's G-buffer; SSAOPass.Power gives the game's strength, applied in GameLookDirectional.
//The including file defines LoadDepth(int2) and LoadNormal(int2) for its G-buffer (plain or multisampled).

cbuffer GameLookSSAOVars : register(b0)
{
    float4x4 ViewProjInv;
    float4 SSAOParams0; //x: radius (m), y: bias (m per m of distance), z: intensity, w: px per m at 1 m
    float4 SSAOParams1; //x,y: G-buffer size (px), z: G-buffer px per AO px, w: sample count
}

float3 SSAOPosition(float2 px, float depth) //camera-relative position of a G-buffer pixel (px at its centre)
{
    float2 ndc = float2(px.x / SSAOParams1.x * 2 - 1, 1 - px.y / SSAOParams1.y * 2);
    float4 p = mul(float4(ndc, depth, 1), ViewProjInv);
    return p.xyz / p.w;
}

//out: x = AO (1 = open), y = distance from the camera (0 = sky), for the depth-aware blur
float4 main(float4 pos : SV_POSITION) : SV_TARGET
{
    int2 size = int2(SSAOParams1.xy);
    int2 fp = min(int2(pos.xy * SSAOParams1.z), size - 1); //the G-buffer pixel
    float depth = LoadDepth(fp);
    if (depth == 0) return float4(1, 0, 0, 1); //sky
    float3 P = SSAOPosition(fp + 0.5, depth);
    float3 N = normalize(LoadNormal(fp));
    float dist = length(P);
    float r = SSAOParams0.x;
    float rpx = min(r * SSAOParams0.w / max(dist, 0.001), 96);
    if (rpx < 1) return float4(1, dist, 0, 1); //too far for the radius to cover a pixel

    uint K = (uint)SSAOParams1.w;
    float rot = frac(sin(dot(float2(fp), float2(12.9898, 78.233))) * 43758.5453) * 6.2831853; //per pixel, the blur evens it out
    float r2 = r * r;
    float bias = SSAOParams0.y * dist;
    float sum = 0;
    [loop]
    for (uint i = 0; i < K; i++)
    {
        float a = (i + 0.5) / K;
        float ang = a * 6.2831853 * 7 + rot; //a spiral of 7 turns
        int2 q = clamp(fp + int2(round(float2(cos(ang), sin(ang)) * (rpx * a))), int2(0, 0), size - 1);
        float qd = LoadDepth(q);
        if (qd == 0) continue;
        float3 v = SSAOPosition(q + 0.5, qd) - P;
        float vv = dot(v, v);
        float vn = dot(v, N);
        float f = max(r2 - vv, 0);
        sum += f * f * f * max((vn - bias) / (vv + 0.01 * r2), 0);
    }
    float ao = max(0, 1 - sum * SSAOParams0.z * 5 / (K * r2 * r2 * r2));
    return float4(ao, dist, 0, 1);
}
