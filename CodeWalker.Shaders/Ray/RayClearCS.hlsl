//Test/utility: writes i * 0.5 as floats into the raw UAV buffer RWRaw[RC.Index0], RC.Count items.
#include "RayCommon.hlsli"

[RootSignature(RAY_RS)]
[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x < RC.Count) RWRaw[RC.Index0].Store(id.x * 4, asuint(id.x * 0.5));
}
