using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CodeWalker.Rendering
{
    /// <summary>The SSAO pass's constants (cbuffer GameLookSSAOVars, GameLookSSAO.hlsli).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GameLookSSAOVars
    {
        public Matrix ViewProjInv; //transposed for the shader
        public Vector4 Params0; //x: radius (m), y: bias (m per m), z: intensity, w: px per m at 1 m
        public Vector4 Params1; //x,y: G-buffer size, z: G-buffer px per AO px, w: sample count
    }

    /// <summary>
    /// The game look's ambient occlusion: GameLookSSAOPS(_MS) over the G-buffer into a float texture (AO, distance), then a depth-aware
    /// blur. High = the G-buffer's resolution, Normal = half. Only exists while the game look with AO is on (Release frees it).
    /// The game applies AO^g_SSAOStrength; Power() gives it from the timecycle (ssao_inten x the strength of the ssao_type in use).
    /// </summary>
    public class SSAOPass : IDisposable
    {
        public const float Radius = 1.5f;
        public const float BiasPerMetre = 0.002f;
        public const float Intensity = 0.25f; //a 90 degree crease: about 0.5 at the edge, 0.7 on average (T_GpuSSAO)

        ID3D11PixelShader PS;
        ID3D11PixelShader PSMS;
        ID3D11PixelShader BlurPS;
        GpuVarsBuffer<GameLookSSAOVars> Vars;
        GpuTexture AO;
        GpuTexture Blurred;
        int TexW, TexH, FullW, FullH;

        /// <summary>G-buffer pixels per AO pixel (1 or 2), 0 when there is no AO texture.</summary>
        public int Scale { get; private set; }
        public long VramUsage { get; private set; }
        public ID3D11ShaderResourceView SRV => Blurred?.SRV;

        public SSAOPass(ID3D11Device device)
        {
            PS = device.CreatePixelShader(PathUtil.ReadAllBytes("Shaders\\GameLookSSAOPS.cso"));
            PSMS = device.CreatePixelShader(PathUtil.ReadAllBytes("Shaders\\GameLookSSAOPS_MS.cso"));
            BlurPS = device.CreatePixelShader(PathUtil.ReadAllBytes("Shaders\\GameLookSSAOBlurPS.cso"));
            Vars = new GpuVarsBuffer<GameLookSSAOVars>(device);
        }

        public static GameLookSSAOVars MakeVars(Matrix viewProjInv, float projScale, int fullW, int fullH, int scale, int samples)
        {
            return new GameLookSSAOVars
            {
                ViewProjInv = Matrix.Transpose(viewProjInv),
                Params0 = new Vector4(Radius, BiasPerMetre, Intensity, projScale),
                Params1 = new Vector4(fullW, fullH, scale, samples),
            };
        }

        /// <summary>The power the AO is raised to: ssao_inten x ssao_cp_strength (ssao_type 0) or ssao_qs_strength.</summary>
        public static float Power(Func<string, float> tc)
        {
            float s = (tc("ssao_type") < 0.5f) ? tc("ssao_cp_strength") : tc("ssao_qs_strength");
            return Math.Max(tc("ssao_inten") * s, 0.0f);
        }

        /// <summary>Whether the AO pass runs: a quality is chosen and the timecycle gives it some strength (AO^0 = 1, and pow(0, 0) is NaN).</summary>
        public static bool Active(AoQuality q, float power)
        {
            return (q != AoQuality.Off) && (power > 1e-4f);
        }

        /// <summary>Makes sure the textures fit the G-buffer and the quality; false for AoQuality.Off (and frees them).</summary>
        public bool Ensure(ID3D11Device device, int fullW, int fullH, AoQuality q)
        {
            if (q == AoQuality.Off) { Release(); return false; }
            int sc = (q == AoQuality.High) ? 1 : 2;
            int w = Math.Max((fullW + sc - 1) / sc, 1), h = Math.Max((fullH + sc - 1) / sc, 1);
            if ((AO != null) && (sc == Scale) && (w == TexW) && (h == TexH) && (fullW == FullW) && (fullH == FullH)) return true;
            Release();
            AO = new GpuTexture(device, w, h, Format.R16G16_Float);
            Blurred = new GpuTexture(device, w, h, Format.R16G16_Float);
            TexW = w; TexH = h; FullW = fullW; FullH = fullH; Scale = sc;
            VramUsage = AO.VramUsage + Blurred.VramUsage;
            return true;
        }

        public void Release()
        {
            AO?.Dispose(); AO = null;
            Blurred?.Dispose(); Blurred = null;
            Scale = 0; TexW = TexH = FullW = FullH = 0;
            VramUsage = 0;
        }

        /// <summary>Renders the AO from the G-buffer. Leaves its own render target bound: the caller restores its own.</summary>
        public void Render(ID3D11DeviceContext context, GpuMultiTexture gbuffers, Camera camera, ID3D11VertexShader vs, ID3D11InputLayout layout, UnitQuad quad)
        {
            if (AO == null) return;
            int samples = (Scale == 1) ? 16 : 12;
            Vars.Vars = MakeVars(camera.ViewProjInvMatrix, camera.ProjMatrix.M22 * FullH * 0.5f, FullW, FullH, Scale, samples);
            Vars.Update(context);
            Vars.SetPSCBuffer(context, 0);

            var bs = context.OMGetBlendState(out var bf, out var mask);
            context.OMSetBlendState(null, new Vortice.Mathematics.Color4(1, 1, 1, 1), 0xFFFFFFFF);
            context.RSSetViewport(new Vortice.Mathematics.Viewport(0, 0, TexW, TexH));
            context.VSSetShader(vs);
            context.IASetInputLayout(layout);

            AO.SetRenderTarget(context);
            context.PSSetShader(gbuffers.Multisampled ? PSMS : PS);
            context.PSSetShaderResources(0, gbuffers.DepthSRV, gbuffers.SRVs[1]);
            quad.Draw(context);
            context.PSSetShaderResources(0, null, null);

            Blurred.SetRenderTarget(context);
            context.PSSetShader(BlurPS);
            context.PSSetShaderResources(0, AO.SRV);
            quad.Draw(context);
            context.PSSetShaderResources(0, null, null);

            context.OMSetBlendState(bs, bf, mask);
            bs?.Dispose(); //the Get added a reference
            context.PSSetConstantBuffer(0, null);
        }

        public void Dispose()
        {
            Release();
            PS?.Dispose(); PS = null;
            PSMS?.Dispose(); PSMS = null;
            BlurPS?.Dispose(); BlurPS = null;
            Vars?.Dispose(); Vars = null;
        }
    }
}
