//The game look's SSAO over a plain (not multisampled) G-buffer; see GameLookSSAO.hlsli.
Texture2D<float> DepthTex : register(t0);
Texture2D<float4> NormalTex : register(t1);

float LoadDepth(int2 p) { return DepthTex.Load(int3(p, 0)); }
float3 LoadNormal(int2 p) { return NormalTex.Load(int3(p, 0)).xyz * 2 - 1; }

#include "GameLookSSAO.hlsli"
