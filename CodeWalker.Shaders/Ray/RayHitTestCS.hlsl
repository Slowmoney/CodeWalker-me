//Test: one inline ray query per ray against the TLAS (root SRV t0). Rays: Raw[RC.Index0], float3 origin + float3 direction each.
//Out: RWRaw[RC.Index1], 6 dwords per ray: hit (0/1), InstanceID, PrimitiveIndex, t, barycentrics u, v.
//RC.Pass 0: non-opaque candidates are rejected (never committed), as an alpha test that discards everything would;
//RC.Pass 1: they are committed (an alpha test that keeps everything).
#include "RayCommon.hlsli"

[RootSignature(RAY_RS)]
[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= RC.Count) return;
    ByteAddressBuffer rays = Raw[RC.Index0];
    RWByteAddressBuffer o = RWRaw[RC.Index1];
    RayDesc ray;
    ray.Origin = asfloat(rays.Load3(id.x * 24));
    ray.Direction = asfloat(rays.Load3(id.x * 24 + 12));
    ray.TMin = 0.0;
    ray.TMax = 1e30;
    RayQuery<RAY_FLAG_NONE> q;
    q.TraceRayInline(Scene, RAY_FLAG_NONE, 0xFF, ray);
    while (q.Proceed())
    {
        if ((RC.Pass == 1) && (q.CandidateType() == CANDIDATE_NON_OPAQUE_TRIANGLE)) q.CommitNonOpaqueTriangleHit();
    }
    uint a = id.x * 24;
    if (q.CommittedStatus() == COMMITTED_TRIANGLE_HIT)
    {
        float2 bc = q.CommittedTriangleBarycentrics();
        o.Store3(a, uint3(1, q.CommittedInstanceID(), q.CommittedPrimitiveIndex()));
        o.Store3(a + 12, asuint(float3(q.CommittedRayT(), bc)));
    }
    else
    {
        o.Store3(a, 0);
        o.Store3(a + 12, 0);
    }
}
