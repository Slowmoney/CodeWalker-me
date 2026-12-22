using CodeWalker.Rendering;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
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
        static void RegisterGpuSSAO()
        {
            Register("GpuSSAO", T_GpuSSAO);
            Register("SSAOPower", T_SSAOPower);
        }

        const int AoW = 96, AoH = 64;

        /// <summary>A camera at the origin looking along +Y and down; depth and normals of the given planes (nearest hit wins).</summary>
        static (float[] depth, float[] normals, Matrix viewProjInv, float projScale) MakeScene(params Vector4[] planes)
        {
            var view = MathCompat.MatrixLookAtLH(Vector3.Zero, new Vector3(0, 1, -0.35f), Vector3.UnitZ);
            var proj = MathCompat.PerspectiveFovLH((float)Math.PI / 3, (float)AoW / AoH, 0.1f, 1000.0f);
            var vp = view * proj;
            var vpi = MathCompat.Invert(vp);
            var depth = new float[AoW * AoH];
            var normals = new float[AoW * AoH * 4];
            for (int y = 0; y < AoH; y++)
            {
                for (int x = 0; x < AoW; x++)
                {
                    float nx = (x + 0.5f) / AoW * 2 - 1, ny = 1 - (y + 0.5f) / AoH * 2;
                    var a = MathCompat.Transform(new Vector4(nx, ny, 0, 1), vpi); var p0 = new Vector3(a.X, a.Y, a.Z) / a.W;
                    var b = MathCompat.Transform(new Vector4(nx, ny, 1, 1), vpi); var p1 = new Vector3(b.X, b.Y, b.Z) / b.W;
                    var dir = MathCompat.Normalize(p1 - p0);
                    float best = float.MaxValue; Vector3 bn = Vector3.Zero;
                    foreach (var pl in planes) //plane: n.p + w = 0, n towards the camera
                    {
                        var n = new Vector3(pl.X, pl.Y, pl.Z);
                        float dn = MathCompat.Dot(n, dir);
                        if (dn >= 0) continue;
                        float t = -(MathCompat.Dot(n, p0) + pl.W) / dn;
                        if ((t > 0) && (t < best)) { best = t; bn = n; }
                    }
                    int i = y * AoW + x;
                    if (best == float.MaxValue) { depth[i] = 0; continue; } //nothing: sky
                    var c = MathCompat.Transform(new Vector4(p0 + dir * best, 1), vp);
                    depth[i] = c.Z / c.W;
                    normals[i * 4] = bn.X * 0.5f + 0.5f; normals[i * 4 + 1] = bn.Y * 0.5f + 0.5f; normals[i * 4 + 2] = bn.Z * 0.5f + 0.5f; normals[i * 4 + 3] = 1;
                }
            }
            return (depth, normals, vpi, proj.M22 * AoH * 0.5f);
        }

        static ID3D11Texture2D MakeTex2D(ID3D11Device dev, float[] data, Format f, int texelBytes, BindFlags bind)
        {
            var desc = new Texture2DDescription
            {
                Width = AoW, Height = AoH, MipLevels = 1, ArraySize = 1, Format = f,
                SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default, BindFlags = bind,
            };
            if (data == null) return dev.CreateTexture2D(desc);
            var h = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { return dev.CreateTexture2D(desc, new[] { new SubresourceData(h.AddrOfPinnedObject(), (uint)(AoW * texelBytes), 0) }); }
            finally { h.Free(); }
        }

        /// <summary>Runs GameLookSSAOPS (full resolution, no MSAA) and returns the AO channel per pixel.</summary>
        static float[] RunSSAO(ID3D11Device dev, (float[] depth, float[] normals, Matrix vpi, float projScale) s)
        {
            var ctx = dev.ImmediateContext;
            using var dtex = MakeTex2D(dev, s.depth, Format.R32_Float, 4, BindFlags.ShaderResource);
            using var ntex = MakeTex2D(dev, s.normals, Format.R32G32B32A32_Float, 16, BindFlags.ShaderResource);
            using var rt = MakeTex2D(dev, null, Format.R32G32B32A32_Float, 16, BindFlags.RenderTarget);
            using var dsrv = dev.CreateShaderResourceView(dtex);
            using var nsrv = dev.CreateShaderResourceView(ntex);
            using var rtv = dev.CreateRenderTargetView(rt);
            var dir = Path.Combine(AppContext.BaseDirectory, "Shaders");
            var vsb = File.ReadAllBytes(Path.Combine(dir, "PPFinalPassVS.cso"));
            using var vs = dev.CreateVertexShader(vsb);
            using var ps = dev.CreatePixelShader(File.ReadAllBytes(Path.Combine(dir, "GameLookSSAOPS.cso")));
            using var layout = dev.CreateInputLayout(new[] { new InputElementDescription("POSITION", 0, Format.R32G32B32A32_Float, 0, 0) }, vsb);
            var tri = new float[] { -1, -1, 0, 1, -1, 3, 0, 1, 3, -1, 0, 1 };
            var th = GCHandle.Alloc(tri, GCHandleType.Pinned);
            ID3D11Buffer vb;
            try { vb = dev.CreateBuffer(new BufferDescription((uint)(tri.Length * 4), BindFlags.VertexBuffer), new SubresourceData(th.AddrOfPinnedObject())); }
            finally { th.Free(); }
            var vars = SSAOPass.MakeVars(s.vpi, s.projScale, AoW, AoH, 1, 16);
            var vh = GCHandle.Alloc(new[] { vars }, GCHandleType.Pinned);
            ID3D11Buffer cb;
            try { cb = dev.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<GameLookSSAOVars>(), BindFlags.ConstantBuffer), new SubresourceData(vh.AddrOfPinnedObject())); }
            finally { vh.Free(); }

            ctx.OMSetRenderTargets(rtv);
            ctx.RSSetViewport(new Vortice.Mathematics.Viewport(0, 0, AoW, AoH));
            ctx.IASetInputLayout(layout);
            ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            ctx.IASetVertexBuffer(0, vb, 16, 0);
            ctx.VSSetShader(vs);
            ctx.PSSetShader(ps);
            ctx.PSSetShaderResources(0, new[] { dsrv, nsrv });
            ctx.PSSetConstantBuffer(0, cb);
            ctx.Draw(3, 0);

            var sd = rt.Description; sd.Usage = ResourceUsage.Staging; sd.BindFlags = BindFlags.None; sd.CPUAccessFlags = CpuAccessFlags.Read;
            using var staging = dev.CreateTexture2D(sd);
            ctx.CopyResource(staging, rt);
            var map = ctx.Map(staging, 0, MapMode.Read);
            var ao = new float[AoW * AoH];
            var row = new float[AoW * 4];
            for (int y = 0; y < AoH; y++)
            {
                Marshal.Copy(map.DataPointer + (int)(y * map.RowPitch), row, 0, AoW * 4);
                for (int x = 0; x < AoW; x++) ao[y * AoW + x] = row[x * 4];
            }
            ctx.Unmap(staging, 0);
            vb.Dispose(); cb.Dispose();
            return ao;
        }

        static void T_GpuSSAO()
        {
            using var dev = MakeDevice();
            //a flat ground 2 m below the camera: nothing occludes it
            var flat = MakeScene(new Vector4(0, 0, 1, 2));
            var ao = RunSSAO(dev, flat);
            float min = 1;
            for (int i = 0; i < ao.Length; i++) if (flat.depth[i] != 0) min = Math.Min(min, ao[i]);
            Check("ssao-flat", min > 0.95f, "min " + min);

            //the ground meeting a wall 6 m ahead (facing the camera): the crease darkens
            var corner = MakeScene(new Vector4(0, 0, 1, 2), new Vector4(0, -1, 0, 6));
            ao = RunSSAO(dev, corner);
            float edge = 1; float far = 1; int edges = 0; float edgeSum = 0;
            for (int y = 1; y < AoH - 1; y++)
            {
                for (int x = 1; x < AoW - 1; x++)
                {
                    int i = y * AoW + x;
                    bool crease = corner.normals[i * 4 + 2] > 0.9f && corner.normals[(i - AoW) * 4 + 2] < 0.6f; //ground pixel just under a wall pixel
                    if (crease) { edge = Math.Min(edge, ao[i]); edges++; edgeSum += ao[i]; }
                }
            }
            for (int x = 0; x < AoW; x++) far = Math.Min(far, ao[(AoH - 1) * AoW + x]); //the ground right in front of the camera
            Check("ssao-corner-found", edges > 10, edges.ToString());
            Check("ssao-corner", edge < 0.8f, "edge " + edge + " mean " + (edgeSum / Math.Max(edges, 1)));
            //a crease is darkened, not blacked out
            Check("ssao-corner-not-black", edgeSum / Math.Max(edges, 1) > 0.2f, "mean " + (edgeSum / Math.Max(edges, 1)));
            Check("ssao-corner-open-ground", far > 0.95f, "far " + far);
        }

        static void T_SSAOPower()
        {
            var tc = new System.Collections.Generic.Dictionary<string, float> { { "ssao_inten", 4 }, { "ssao_type", 0 }, { "ssao_cp_strength", 0.5f }, { "ssao_qs_strength", 1 } };
            Check("ssao-power-cp", Near(SSAOPass.Power(Tc(tc)), 2));
            tc["ssao_type"] = 1;
            Check("ssao-power-qs", Near(SSAOPass.Power(Tc(tc)), 4));
            tc["ssao_inten"] = 0;
            Check("ssao-power-off", Near(SSAOPass.Power(Tc(tc)), 0));
        }
    }
}
