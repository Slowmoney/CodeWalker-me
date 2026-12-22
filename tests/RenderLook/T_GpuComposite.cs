using CodeWalker;
using CodeWalker.Rendering;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.IO;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterGpu()
        {
            Register("GpuComposite", T_GpuComposite);
        }

        static ID3D11Device MakeDevice()
        {
            ID3D11Device dev;
            ID3D11DeviceContext ctx;
            var levels = new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
            var r = D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.None, levels, out dev, out ctx);
            if (r.Failure) r = D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.None, levels, out dev, out ctx);
            r.CheckError();
            ctx.Dispose();
            return dev;
        }

        static ID3D11Texture2D MakeTex(ID3D11Device dev, int w, float[] rgba, BindFlags bind)
        {
            var desc = new Texture2DDescription
            {
                Width = (uint)w, Height = 1, MipLevels = 1, ArraySize = 1, Format = Format.R32G32B32A32_Float,
                SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default, BindFlags = bind,
            };
            var h = GCHandle.Alloc(rgba, GCHandleType.Pinned);
            try { return dev.CreateTexture2D(desc, new[] { new SubresourceData(h.AddrOfPinnedObject(), (uint)(w * 16), 0) }); }
            finally { h.Free(); }
        }

        /// <summary>Runs GameLookFinalPS over a 1-row image and returns the output pixels.</summary>
        static Vector4[] RunFinalPS(ID3D11Device dev, Vector3[] hdr, Vector3[] bloom, GameLookPSVars vars)
        {
            int w = hdr.Length;
            var ctx = dev.ImmediateContext;
            var src = new float[w * 4]; var blo = new float[w * 4];
            for (int i = 0; i < w; i++)
            {
                src[i * 4] = hdr[i].X; src[i * 4 + 1] = hdr[i].Y; src[i * 4 + 2] = hdr[i].Z; src[i * 4 + 3] = 1;
                blo[i * 4] = bloom[i].X; blo[i * 4 + 1] = bloom[i].Y; blo[i * 4 + 2] = bloom[i].Z; blo[i * 4 + 3] = 1;
            }
            using var srcTex = MakeTex(dev, w, src, BindFlags.ShaderResource);
            using var bloTex = MakeTex(dev, w, blo, BindFlags.ShaderResource);
            using var rt = MakeTex(dev, w, new float[w * 4], BindFlags.RenderTarget);
            using var srcSrv = dev.CreateShaderResourceView(srcTex);
            using var bloSrv = dev.CreateShaderResourceView(bloTex);
            using var rtv = dev.CreateRenderTargetView(rt);

            var dir = Path.Combine(AppContext.BaseDirectory, "Shaders");
            var vsb = File.ReadAllBytes(Path.Combine(dir, "PPFinalPassVS.cso"));
            using var vs = dev.CreateVertexShader(vsb);
            using var ps = dev.CreatePixelShader(File.ReadAllBytes(Path.Combine(dir, "GameLookFinalPS.cso")));
            using var layout = dev.CreateInputLayout(new[] { new InputElementDescription("POSITION", 0, Format.R32G32B32A32_Float, 0, 0) }, vsb);
            var tri = new float[] { -1, -1, 0, 1, -1, 3, 0, 1, 3, -1, 0, 1 };
            var th = GCHandle.Alloc(tri, GCHandleType.Pinned);
            ID3D11Buffer vb;
            try { vb = dev.CreateBuffer(new BufferDescription((uint)(tri.Length * 4), BindFlags.VertexBuffer), new SubresourceData(th.AddrOfPinnedObject())); }
            finally { th.Free(); }
            var vh = GCHandle.Alloc(new[] { vars }, GCHandleType.Pinned);
            ID3D11Buffer cb;
            try { cb = dev.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<GameLookPSVars>(), BindFlags.ConstantBuffer), new SubresourceData(vh.AddrOfPinnedObject())); }
            finally { vh.Free(); }
            using var pointS = dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
            using var linS = dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));

            ctx.OMSetRenderTargets(rtv);
            ctx.RSSetViewport(new Vortice.Mathematics.Viewport(0, 0, w, 1));
            ctx.IASetInputLayout(layout);
            ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            ctx.IASetVertexBuffer(0, vb, 16, 0);
            ctx.VSSetShader(vs);
            ctx.PSSetShader(ps);
            ctx.PSSetShaderResources(0, new[] { srcSrv, null, bloSrv });
            ctx.PSSetConstantBuffer(1, cb);
            ctx.PSSetSamplers(0, new[] { pointS, linS });
            ctx.Draw(3, 0);

            var sd = rt.Description; sd.Usage = ResourceUsage.Staging; sd.BindFlags = BindFlags.None; sd.CPUAccessFlags = CpuAccessFlags.Read;
            using var staging = dev.CreateTexture2D(sd);
            ctx.CopyResource(staging, rt);
            var map = ctx.Map(staging, 0, MapMode.Read);
            var outp = new float[w * 4];
            Marshal.Copy(map.DataPointer, outp, 0, w * 4);
            ctx.Unmap(staging, 0);
            vb.Dispose(); cb.Dispose();
            var res = new Vector4[w];
            for (int i = 0; i < w; i++) res[i] = new Vector4(outp[i * 4], outp[i * 4 + 1], outp[i * 4 + 2], outp[i * 4 + 3]);
            return res;
        }

        static void CompareGpu(ID3D11Device dev, string name, Vector3[] hdr, Vector3[] bloom, GameLookPSVars v)
        {
            var gpu = RunFinalPS(dev, hdr, bloom, v);
            float exposure = (float)Math.Pow(2.0, v.Misc.Z);
            for (int i = 0; i < hdr.Length; i++)
            {
                var uv = new Vector2((i + 0.5f) / hdr.Length, 0.5f);
                var cpu = GameLookReference.Pixel(hdr[i], bloom[i], uv, exposure, v);
                float d = Math.Max(Math.Abs(gpu[i].X - cpu.X), Math.Max(Math.Abs(gpu[i].Y - cpu.Y), Math.Abs(gpu[i].Z - cpu.Z)));
                Check(name + "-px" + i, d < 1.0f / 255.0f, "gpu " + gpu[i] + " cpu " + cpu + " d " + d);
            }
        }

        static void T_GpuComposite()
        {
            using var dev = MakeDevice();
            var hdr = new[] { new Vector3(0.02f), new Vector3(0.18f), new Vector3(1, 0.5f, 0.25f), new Vector3(8) };
            var zero = new[] { Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero };
            var s = new RenderLookSettings();
            string err; s.TrySet("brightness", "1", out err);
            var v = GameLookParams.Compute(Tc(ExtraSunny()), s, 0.0f);
            CompareGpu(dev, "vanilla", hdr, zero, v);

            //every colour step on: tint, desaturation, vignette, gradient, bloom, another exposure
            var tc = ExtraSunny();
            tc["postfx_desaturation"] = 0.6f; tc["postfx_correct_col_r"] = 0.8f; tc["postfx_correct_cutoff"] = 0.4f; tc["postfx_shift_col_b"] = 1.2f;
            tc["postfx_vignetting_intensity"] = 0.5f; tc["postfx_vignetting_contrast"] = 0.3f; tc["postfx_vignetting_col_r"] = 0.2f;
            tc["postfx_grad_top_col_g"] = 0.7f; tc["postfx_grad_bottom_col_b"] = 0.6f; tc["postfx_intensity_bloom"] = 0.5f;
            var v2 = GameLookParams.Compute(Tc(tc), s, 1.5f);
            var bloom = new[] { new Vector3(0.1f), new Vector3(0.5f, 0.2f, 0.1f), new Vector3(2), Vector3.Zero };
            CompareGpu(dev, "tinted", hdr, bloom, v2);
            var white = GameLookReference.Pixel(new Vector3(100), Vector3.Zero, new Vector2(0.5f), 1, v);
            Check("reference-white-clamped", white.X <= 1 && white.X > 0.9f, white.ToString());
        }
    }
}
