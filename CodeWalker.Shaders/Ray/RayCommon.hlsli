//Shared by every Ray (DXR) compute shader. Shader Model 6.5 (the in-box D3D12 runtime of Windows 10 has no 6.6):
//inline RayQuery (DXR 1.1) and bindless through unbounded descriptor tables, all aliasing the start of RayDevice.Descriptors
//(Resource Binding Tier 3), so a resource is addressed by its descriptor index.
//One root signature for all of them (RayDevice.RootSignature):
//  0: b0 = 32 root constants (RayRootConstants), 1: b1 = frame constants (CBV), 2: t0 = the TLAS (root SRV),
//  3: Tex2D[] (t0, space1), 4: Raw[] (t0, space2), 5: RWRaw[] (u0, space3), 6: RWTex2D[] (u0, space4); s0 = anisotropic wrap, s1 = linear clamp.

#define RAY_RS \
    "RootConstants(num32BitConstants=32, b0), CBV(b1), SRV(t0), " \
    "DescriptorTable(SRV(t0, space=1, numDescriptors=unbounded, flags=DESCRIPTORS_VOLATILE)), " \
    "DescriptorTable(SRV(t0, space=2, numDescriptors=unbounded, flags=DESCRIPTORS_VOLATILE)), " \
    "DescriptorTable(UAV(u0, space=3, numDescriptors=unbounded, flags=DESCRIPTORS_VOLATILE)), " \
    "DescriptorTable(UAV(u0, space=4, numDescriptors=unbounded, flags=DESCRIPTORS_VOLATILE)), " \
    "StaticSampler(s0, filter=FILTER_ANISOTROPIC, maxAnisotropy=16, addressU=TEXTURE_ADDRESS_WRAP, addressV=TEXTURE_ADDRESS_WRAP, addressW=TEXTURE_ADDRESS_WRAP), " \
    "StaticSampler(s1, filter=FILTER_MIN_MAG_MIP_LINEAR, addressU=TEXTURE_ADDRESS_CLAMP, addressV=TEXTURE_ADDRESS_CLAMP, addressW=TEXTURE_ADDRESS_CLAMP)"

struct RayRootConstants
{
    uint Index0; //descriptor indices of the pass's resources (meaning per shader)
    uint Index1;
    uint Index2;
    uint Index3;
    uint Count;  //item count / pass-specific
    uint Width;
    uint Height;
    uint Pass;
    uint4 Extra[6];
};

ConstantBuffer<RayRootConstants> RC : register(b0);
RaytracingAccelerationStructure Scene : register(t0);

Texture2D<float4> Tex2D[] : register(t0, space1);
ByteAddressBuffer Raw[] : register(t0, space2);
RWByteAddressBuffer RWRaw[] : register(u0, space3);
RWTexture2D<float4> RWTex2D[] : register(u0, space4);

SamplerState SampWrap : register(s0);
SamplerState SampClamp : register(s1);
