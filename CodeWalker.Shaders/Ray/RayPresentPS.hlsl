//Draws the Ray output (already tonemapped RGBA8, the size of the window) on the back buffer, pixel for pixel.
Texture2D<float4> RayImage : register(t0);

struct VSOutput
{
    float4 Pos : SV_POSITION;
    float2 Tex : TEXCOORD0;
};

float4 main(VSOutput input) : SV_TARGET
{
    return float4(RayImage.Load(int3(input.Pos.xy, 0)).rgb, 1);
}
