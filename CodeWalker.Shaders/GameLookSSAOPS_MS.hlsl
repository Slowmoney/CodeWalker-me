//The game look's SSAO over a multisampled G-buffer (sample 0); see GameLookSSAO.hlsli.
Texture2DMS<float> DepthTex : register(t0);
Texture2DMS<float4> NormalTex : register(t1);

float LoadDepth(int2 p) { return DepthTex.Load(p, 0); }
float3 LoadNormal(int2 p) { return NormalTex.Load(p, 0).xyz * 2 - 1; }

#include "GameLookSSAO.hlsli"
