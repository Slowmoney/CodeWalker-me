using CodeWalker.Rendering.Ray;
using System;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayOutput()
        {
            Register("RayOutput", T_RayOutput);
            Register("RayRelease", T_RayRelease);
        }

        /// <summary>This process's dedicated video memory use (DXGI 1.4), bytes.</summary>
        static ulong ProcessVram(ID3D11Device dev)
        {
            using var dxgi = dev.QueryInterface<IDXGIDevice>();
            using var a = dxgi.GetAdapter();
            using var a3 = a.QueryInterface<IDXGIAdapter3>();
            return a3.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local).CurrentUsage;
        }

        /// <summary>Review Focus 3: entering and leaving Ray many times gives all its video memory back.</summary>
        static void T_RayRelease()
        {
            var r0 = MakeRay();
            if (RaySkip(r0, "RayRelease")) return;
            var ctx = rayD3D11.ImmediateContext;
            var input = new RaySceneInput();
            using var rr = new RayRenderer(rayD3D11);
            void Cycle()
            {
                rr.Frame(ctx, null, input, 1280, 720);
                rr.Release();
                ctx.Flush(); //D3D11 frees released objects at a flush (the window does one every frame)
            }
            for (int i = 0; i < 3; i++) Cycle();
            ulong before = ProcessVram(rayD3D11);
            for (int i = 0; i < 20; i++) Cycle();
            ulong after = ProcessVram(rayD3D11);
            double mb = ((double)after - before) / (1024 * 1024);
            Check("ray-release-supported", rr.Supported, rr.Reason);
            Check("ray-release-no-leak", mb < 2.0, mb.ToString("0.00") + " MB after 20 cycles (1280x720 RGBA8 = 3.5 MB each)");
        }

        /// <summary>Copies a D3D11 RGBA8 texture to staging and returns its bytes, rows packed.</summary>
        static byte[] ReadTexture11(ID3D11Device dev, ID3D11Texture2D tex)
        {
            var d = tex.Description;
            d.Usage = ResourceUsage.Staging; d.BindFlags = BindFlags.None; d.CPUAccessFlags = CpuAccessFlags.Read; d.MiscFlags = ResourceOptionFlags.None;
            using var st = dev.CreateTexture2D(d);
            var ctx = dev.ImmediateContext;
            ctx.CopyResource(st, tex);
            var m = ctx.Map(st, 0, MapMode.Read);
            var b = new byte[d.Width * d.Height * 4];
            unsafe
            {
                for (int y = 0; y < d.Height; y++)
                {
                    fixed (byte* dst = &b[y * d.Width * 4]) Buffer.MemoryCopy((byte*)m.DataPointer + y * m.RowPitch, dst, d.Width * 4, d.Width * 4);
                }
            }
            ctx.Unmap(st, 0);
            return b;
        }

        static void T_RayOutput()
        {
            var r = MakeRay();
            if (RaySkip(r, "RayOutput")) return;
            int live0 = RayOutput.LiveResources;
            var ctx = rayD3D11.ImmediateContext;
            using (var o = new RayOutput(r, rayD3D11, 16, 8))
            {
                Check("ray-output-live", RayOutput.LiveResources == live0 + 2, RayOutput.LiveResources.ToString());
                o.Fill(0.25f, 0.5f, 0.75f, 1.0f); //on the D3D12 queue
                o.SignalFrom12();
                o.WaitIn11(ctx);
                var b = ReadTexture11(rayD3D11, o.D3D11Texture);
                bool ok = b.Length == 16 * 8 * 4;
                for (int i = 0; ok && i < b.Length; i += 4)
                    ok = Math.Abs(b[i] - 64) <= 1 && Math.Abs(b[i + 1] - 128) <= 1 && Math.Abs(b[i + 2] - 191) <= 1 && b[i + 3] == 255;
                Check("ray-output-shared", ok, b.Length >= 4 ? b[0] + "," + b[1] + "," + b[2] + "," + b[3] : "empty");
                Check("ray-output-srv", o.D3D11SRV != null);

                o.Resize(8, 4);
                var d = o.D3D11Texture.Description;
                Check("ray-output-resize", d.Width == 8 && d.Height == 4 && o.Width == 8 && o.Height == 4 && (int)o.Target12.Description.Width == 8, d.Width + "x" + d.Height);
                Check("ray-output-resize-live", RayOutput.LiveResources == live0 + 2, RayOutput.LiveResources.ToString());
                o.Fill(1, 0, 0, 1);
                o.SignalFrom12();
                o.WaitIn11(ctx);
                b = ReadTexture11(rayD3D11, o.D3D11Texture);
                Check("ray-output-resize-fill", b.Length == 8 * 4 * 4 && b[0] == 255 && b[1] == 0 && b[2] == 0, b.Length.ToString());
            }
            Check("ray-output-disposed", RayOutput.LiveResources == live0, RayOutput.LiveResources.ToString());
        }
    }
}
