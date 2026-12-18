#ifndef RAY_COMMON_HLSLI
#define RAY_COMMON_HLSLI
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

//---------------------------------------------------------------- GTA vertex buffers (RayGeometry.cs, RayVertexLayout)

//VertexComponentType values
#define RAY_VT_HALF2 1
#define RAY_VT_HALF4 3
#define RAY_VT_FLOAT2 5
#define RAY_VT_FLOAT3 6
#define RAY_VT_FLOAT4 7
#define RAY_VT_COLOUR 9
#define RAY_VT_SNORM8 10

struct RayVertexLayout
{
    uint Stride;
    int PosOffset, NormalOffset, UV0Offset;
    int UV1Offset, Colour0Offset, Colour1Offset, TangentOffset;
    uint PosType, NormalType, UVType, TangentType;
};

RayVertexLayout RayLayoutFromRows(uint4 a, uint4 b, uint4 c)
{
    RayVertexLayout l;
    l.Stride = a.x; l.PosOffset = (int)a.y; l.NormalOffset = (int)a.z; l.UV0Offset = (int)a.w;
    l.UV1Offset = (int)b.x; l.Colour0Offset = (int)b.y; l.Colour1Offset = (int)b.z; l.TangentOffset = (int)b.w;
    l.PosType = c.x; l.NormalType = c.y; l.UVType = c.z; l.TangentType = c.w;
    return l;
}

float4 RaySNorm8x4(uint u)
{
    int4 i = int4(u << 24, u << 16, u << 8, u) >> 24; //sign-extend each byte
    return max(float4(i) / 127.0, -1.0);
}

float4 RayUNorm8x4(uint u)
{
    return float4(u & 0xFF, (u >> 8) & 0xFF, (u >> 16) & 0xFF, u >> 24) / 255.0;
}

float4 RayHalf4(uint2 u)
{
    return float4(f16tof32(u.x), f16tof32(u.x >> 16), f16tof32(u.y), f16tof32(u.y >> 16));
}

//a 4-component value of any of the vector types at a byte address (missing components: 0, w of Float3: 0)
float4 RayLoad4(ByteAddressBuffer vb, uint addr, uint type)
{
    switch (type)
    {
        case RAY_VT_FLOAT4: return asfloat(vb.Load4(addr));
        case RAY_VT_FLOAT3: return float4(asfloat(vb.Load3(addr)), 0);
        case RAY_VT_FLOAT2: return float4(asfloat(vb.Load2(addr)), 0, 0);
        case RAY_VT_HALF4: return RayHalf4(vb.Load2(addr));
        case RAY_VT_HALF2: { uint u = vb.Load(addr); return float4(f16tof32(u), f16tof32(u >> 16), 0, 0); }
        case RAY_VT_SNORM8: return RaySNorm8x4(vb.Load(addr));
        case RAY_VT_COLOUR: return RayUNorm8x4(vb.Load(addr));
    }
    return 0;
}

uint RayVertexAddr(RayVertexLayout l, uint index, int offset)
{
    return index * l.Stride + (uint)offset;
}

float3 RayLoadPosition(ByteAddressBuffer vb, RayVertexLayout l, uint index)
{
    return RayLoad4(vb, RayVertexAddr(l, index, l.PosOffset), l.PosType).xyz;
}

//object-space normal, not normalised; (0,0,1) when the buffer has none
float3 RayLoadNormal(ByteAddressBuffer vb, RayVertexLayout l, uint index)
{
    if (l.NormalOffset < 0) return float3(0, 0, 1);
    return RayLoad4(vb, RayVertexAddr(l, index, l.NormalOffset), l.NormalType).xyz;
}

float2 RayLoadUV(ByteAddressBuffer vb, RayVertexLayout l, uint index, uint set)
{
    int off = (set == 0) ? l.UV0Offset : l.UV1Offset;
    if (off < 0) return 0;
    return RayLoad4(vb, RayVertexAddr(l, index, off), l.UVType).xy;
}

//vertex colour 0..1; white when absent
float4 RayLoadColour(ByteAddressBuffer vb, RayVertexLayout l, uint index, uint set)
{
    int off = (set == 0) ? l.Colour0Offset : l.Colour1Offset;
    if (off < 0) return 1;
    return RayUNorm8x4(vb.Load(RayVertexAddr(l, index, off)));
}

//xyz = tangent, w = bitangent sign; all 0 when the buffer has none (the caller builds one)
float4 RayLoadTangent(ByteAddressBuffer vb, RayVertexLayout l, uint index)
{
    if (l.TangentOffset < 0) return 0;
    return RayLoad4(vb, RayVertexAddr(l, index, l.TangentOffset), l.TangentType);
}

#endif
