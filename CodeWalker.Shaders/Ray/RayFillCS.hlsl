//Fills the output texture RWTex2D[RC.Index0] (RC.Width x RC.Height).
//RC.Pass 0: one colour, asfloat(RC.Extra[0]).
//RC.Pass 1: placeholder sky, a vertical gradient from asfloat(RC.Extra[0]) at the top to asfloat(RC.Extra[1]) at the bottom.
#include "RayCommon.hlsli"

[RootSignature(RAY_RS)]
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if ((id.x >= RC.Width) || (id.y >= RC.Height)) return;
    float4 a = asfloat(RC.Extra[0]);
    float4 c = a;
    if (RC.Pass == 1)
    {
        float t = (id.y + 0.5) / RC.Height;
        c = lerp(a, asfloat(RC.Extra[1]), t * t);
    }
    RWTex2D[RC.Index0][id.xy] = c;
}
