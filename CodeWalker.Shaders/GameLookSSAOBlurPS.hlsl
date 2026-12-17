//The game look's SSAO blur: 5x5, weighted by how close each neighbour's distance is (keeps edges), over GameLookSSAOPS's output.
Texture2D<float2> AOTex : register(t0);

float4 main(float4 pos : SV_POSITION) : SV_TARGET
{
    uint w, h;
    AOTex.GetDimensions(w, h);
    int2 size = int2(w, h);
    int2 p = int2(pos.xy);
    float2 c = AOTex.Load(int3(p, 0));
    if (c.y <= 0) return float4(c.x, c.y, 0, 1); //sky
    float tol = 0.02 * c.y + 0.05;
    float sum = 0, wsum = 0;
    [unroll]
    for (int y = -2; y <= 2; y++)
    {
        [unroll]
        for (int x = -2; x <= 2; x++)
        {
            float2 s = AOTex.Load(int3(clamp(p + int2(x, y), int2(0, 0), size - 1), 0));
            float wt = (s.y > 0) ? exp(-abs(s.y - c.y) / tol) : 0;
            sum += s.x * wt;
            wsum += wt;
        }
    }
    return float4(sum / max(wsum, 0.0001), c.y, 0, 1);
}
