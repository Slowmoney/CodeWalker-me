//--------------------------------------------------------------------------------------
// Game look copy of PPBloomFilterBPHCS.hlsl: the bright pass is the game's (exposure, timecycle threshold), the blur is the same.
// File: BrightPassAndHorizFilterCS.hlsl
//
// The CS for bright pass and horizontal blur, used in CS path of 
// HDRToneMappingCS11 sample
// 
// Copyright (c) Microsoft Corporation. All rights reserved.
//--------------------------------------------------------------------------------------
static const float  MIDDLE_GRAY = 0.72f;
static const float  LUM_WHITE = 1.5f;
static const float  BRIGHT_THRESHOLD = 50.0f;//0.8f;

Texture2D Input : register( t0 ); 
StructuredBuffer<float> lum : register( t1 );
RWStructuredBuffer<float4> Result : register( u0 );

cbuffer cb0
{
    float4  g_avSampleWeights[15];
    uint    g_outputwidth;
    float   g_inverse;
    int2    g_inputsize;
}

cbuffer cbLook : register(b1)
{
    float4  g_look;   //x exposure (2^EV), y threshold (postfx_bright_pass_thresh), z width (postfx_bright_pass_thresh_width)
}

#define kernelhalf 7
#define groupthreads 128
groupshared float4 temp[groupthreads];

[numthreads( groupthreads, 1, 1 )]
void main( uint3 Gid : SV_GroupID, uint GI : SV_GroupIndex )
{
    int2 coord = int2( GI - kernelhalf + (groupthreads - kernelhalf * 2) * Gid.x, Gid.y );
    coord = coord.xy * 8 + int2(4, 3);
    coord = clamp( coord, int2(0, 0), int2(g_inputsize.x-1, g_inputsize.y-1) );
    float4 vColor = Input.Load( int3(coord, 0) );

    // Bright pass of the game look: on the exposed colour, the part above the timecycle's threshold, ramping in over its width
    vColor.rgb = max(0.0f, vColor.rgb) * g_look.x;
    float l = dot(vColor.rgb, float3(0.2125, 0.7154, 0.0721));
    vColor.rgb *= saturate((l - g_look.y) / max(g_look.z, 0.001));
    vColor.a = 1.0f;

    temp[GI] = vColor;

    GroupMemoryBarrierWithGroupSync();

    // Horizontal blur
    if ( GI >= kernelhalf && 
        GI < (groupthreads - kernelhalf) && 
        ( (Gid.x * (groupthreads - 2 * kernelhalf) + GI - kernelhalf) < g_outputwidth) )
    {
        float4 vOut = 0;

        [unroll]
        for ( int i = -kernelhalf; i <= kernelhalf; ++i )
            vOut += temp[GI + i] * g_avSampleWeights[i + kernelhalf];

        Result[GI - kernelhalf + (groupthreads - kernelhalf * 2) * Gid.x + Gid.y * g_outputwidth] = float4(vOut.rgb, 1.0f);
    }
}
