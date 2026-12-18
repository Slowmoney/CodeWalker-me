//Test: reads normal, UV0, colour0 and tangent of RC.Count vertices of Raw[RC.Index0] (layout in RC.Extra[0..2]) into
//RWRaw[RC.Index1], 13 floats per vertex.
#include "RayCommon.hlsli"

[RootSignature(RAY_RS)]
[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= RC.Count) return;
    RayVertexLayout l = RayLayoutFromRows(RC.Extra[0], RC.Extra[1], RC.Extra[2]);
    ByteAddressBuffer vb = Raw[RC.Index0];
    RWByteAddressBuffer o = RWRaw[RC.Index1];
    uint v = id.x;
    uint a = v * 13 * 4;
    float3 n = RayLoadNormal(vb, l, v);
    float2 uv = RayLoadUV(vb, l, v, 0);
    float4 c = RayLoadColour(vb, l, v, 0);
    float4 t = RayLoadTangent(vb, l, v);
    o.Store3(a, asuint(n));
    o.Store2(a + 12, asuint(uv));
    o.Store4(a + 20, asuint(c));
    o.Store4(a + 36, asuint(t));
}
