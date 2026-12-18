//Per-frame constants of the path tracer (b1), the same layout as RayFrameConstants in RayIntegrator.cs.
#ifndef RAY_FRAME_HLSLI
#define RAY_FRAME_HLSLI

struct RayFrame
{
    float3 CamPos; float TanHalfFov;
    float3 CamRight; float Aspect;
    float3 CamUp; uint Width;
    float3 CamForward; uint Height;
    float3 SunDir; uint FrameIndex;
    float3 SunIlluminance; uint MaxBounces;
    float3 MoonDir; uint LightCount;
    float3 MoonIlluminance; float SkyScale;
    uint AccumUav, InstSrv, MatSrv, SkySrv;
    uint CdfSrv, LightSrv, OutputUav, ExposureUav;
    float ExposureComp, ManualEV, SunRadius, EmissiveScale;
    uint Flags, GridSrv; float Bloom, HazeDensity;
    float HazeFar, MinEV; uint Pad2, Pad3;
};
#define RAY_FRAME_WET 1
ConstantBuffer<RayFrame> F : register(b1);

#endif
