using CodeWalker.GameFiles;
using CodeWalker.Rendering.Ray;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;
using Vortice.Direct3D12;
using Matrix3x4 = Vortice.Mathematics.Matrix3x4;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayAccel()
        {
            Register("RayEntityWorld", T_RayEntityWorld);
            Register("RayHits", T_RayHits);
            Register("RayBlasEvict", T_RayBlasEvict);
        }

        /// <summary>BasicVS.hlsli ModelTransform, on the CPU: (p × Transform) × Scale, rotated by mulvq, + position.</summary>
        static Vector3 BasicVSWorld(Vector3 p, Matrix model, Vector3 scale, Quaternion q, Vector3 pos)
        {
            var t = MathCompat.TransformCoordinate(p, model);
            var s = t * scale;
            var u = new Vector3(q.X, q.Y, q.Z);
            float w = q.W;
            var b = (MathCompat.Dot(u, s) * u * 2.0f) + (w * w - MathCompat.Dot(u, u)) * s + (Vector3.Cross(u, s) * w * 2.0f); //mulvq
            return b + pos;
        }

        static Vector3 Apply(Matrix3x4 m, Vector3 p)
        {
            return new Vector3(
                m.M11 * p.X + m.M12 * p.Y + m.M13 * p.Z + m.M14,
                m.M21 * p.X + m.M22 * p.Y + m.M23 * p.Z + m.M24,
                m.M31 * p.X + m.M32 * p.Y + m.M33 * p.Z + m.M34);
        }

        static void T_RayEntityWorld()
        {
            var model = MathCompat.RotationQuaternion(MathCompat.RotationYawPitchRoll(0.3f, -0.7f, 1.1f)) * MathCompat.Translation(0.5f, -2, 3);
            var scale = new Vector3(1.5f, 0.75f, 2);
            var q = MathCompat.Normalize(new Quaternion(0.2f, -0.4f, 0.1f, 0.9f));
            var pos = new Vector3(100, -200, 30);
            var w = RayAccel.EntityWorld(model, scale, q, pos);
            float worst = 0;
            foreach (var p in new[] { Vector3.Zero, new Vector3(1, 2, 3), new Vector3(-5, 0.5f, 7) })
            {
                worst = Math.Max(worst, (Apply(w, p) - BasicVSWorld(p, model, scale, q, pos)).Length());
            }
            Check("ray-entityworld-basicvs", worst < 1e-4f, worst.ToString("E2"));
            var id = RayAccel.EntityWorld(Matrix.Identity, Vector3.One, Quaternion.Identity, Vector3.Zero);
            Check("ray-entityworld-identity", (Apply(id, new Vector3(1, 2, 3)) - new Vector3(1, 2, 3)).Length() < 1e-6f);
        }

        /// <summary>One triangle (0,0,0) (1,0,0) (0,1,0) as a GTAV1 geometry.</summary>
        static DrawableGeometry MakeUnitTriangle()
        {
            var vd = MakeVertexData(VertexType.PNCCTTTX, (ulong)VertexDeclarationTypes.GTAV1, 3);
            vd.SetVector3(0, 0, new Vector3(0, 0, 0));
            vd.SetVector3(1, 0, new Vector3(1, 0, 0));
            vd.SetVector3(2, 0, new Vector3(0, 1, 0));
            return MakeGeometry(vd, new ushort[] { 0, 1, 2 });
        }

        /// <summary>RayHitTestCS: one ray per float3 origin + float3 direction; returns 6 dwords per ray (hit, instance, primitive, t, u, v).</summary>
        static uint[] RunHitTest(RayDevice r, RayTlas tlas, float[] rays, uint pass = 0)
        {
            int n = rays.Length / 6;
            using var rb = r.CreateUpload(rays);
            int raysSrv = r.CreateRawSrv(rb, (ulong)(rays.Length * 4));
            ulong outBytes = (ulong)(n * 6 * 4);
            using var ob = r.CreateBuffer(outBytes, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            int outUav = r.CreateRawUav(ob, outBytes);
            var pso = r.LoadCompute("RayHitTestCS");
            r.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(pso);
                cl.SetComputeRoot32BitConstant(0, (uint)raysSrv, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)outUav, 1);
                cl.SetComputeRoot32BitConstant(0, (uint)n, 4);
                cl.SetComputeRoot32BitConstant(0, pass, 7);
                cl.SetComputeRootShaderResourceView(2, tlas.Resource.GPUVirtualAddress);
                cl.Dispatch(1, 1, 1);
            });
            var b = r.ReadBack(ob, outBytes, ResourceStates.UnorderedAccess);
            r.FreeDescriptor(raysSrv);
            r.FreeDescriptor(outUav);
            var u = new uint[n * 6];
            Buffer.BlockCopy(b, 0, u, 0, b.Length);
            return u;
        }

        static void T_RayHits()
        {
            var r = MakeRay();
            if (RaySkip(r, "RayHits")) return;
            using var cache = new RayBlasCache(r);
            using var tlas = new RayTlas(r);
            var tri = MakeUnitTriangle();
            var blas = cache.Get(tri);
            Check("ray-blas-get", blas != null && cache.Get(tri) == blas, "same geometry, same BLAS");
            cache.BuildPending();
            Check("ray-blas-built", blas != null && blas.Built && cache.Bytes > 0, cache.Bytes.ToString());

            var rot = RayAccel.EntityWorld(Matrix.Identity, Vector3.One, MathCompat.RotationAxis(Vector3.UnitZ, MathUtil.PiOverTwo), new Vector3(10, 0, 0));
            var inst = new List<RayInstance>
            {
                new RayInstance { World = RayAccel.EntityWorld(Matrix.Identity, Vector3.One, Quaternion.Identity, Vector3.Zero), GeometryIndex = blas.GeometryIndex, MaterialIndex = 7, Mask = 0xFF, Opaque = true },
                new RayInstance { World = rot, GeometryIndex = blas.GeometryIndex, MaterialIndex = 8, Mask = 0xFF, Opaque = true },
                new RayInstance { World = RayAccel.EntityWorld(Matrix.Identity, Vector3.One, Quaternion.Identity, new Vector3(20, 0, 0)), GeometryIndex = blas.GeometryIndex, MaterialIndex = 9, Mask = 0xFF, Opaque = false },
            };
            r.ExecuteAndWait(cl => tlas.Build(cl, inst, cache));

            //straight down from z = 5: instance 0 at (0.25, 0.25); instance 1 at local (0.25, 0.5) → world (9.5, 0.25); a miss; the non-opaque one (rejected)
            float[] rays =
            {
                0.25f, 0.25f, 5,  0, 0, -1,
                9.5f, 0.25f, 5,   0, 0, -1,
                5, 5, 5,          0, 0, -1,
                20.25f, 0.25f, 5, 0, 0, -1,
            };
            var o = RunHitTest(r, tlas, rays);
            float F(int i) => BitConverter.UInt32BitsToSingle(o[i]);
            string Row(int k) => o[k * 6] + " inst " + o[k * 6 + 1] + " prim " + o[k * 6 + 2] + " t " + F(k * 6 + 3) + " uv " + F(k * 6 + 4) + "," + F(k * 6 + 5);
            Check("ray-hit-instance0", o[0] == 1 && o[1] == 0 && o[2] == 0 && Math.Abs(F(3) - 5) < 1e-4f && Math.Abs(F(4) - 0.25f) < 1e-4f && Math.Abs(F(5) - 0.25f) < 1e-4f, Row(0));
            Check("ray-hit-instance1-rotated", o[6] == 1 && o[7] == 1 && o[8] == 0 && Math.Abs(F(9) - 5) < 1e-4f && Math.Abs(F(10) - 0.25f) < 1e-4f && Math.Abs(F(11) - 0.5f) < 1e-4f, Row(1));
            Check("ray-hit-miss", o[12] == 0, Row(2));
            Check("ray-hit-nonopaque-rejected", o[18] == 0, Row(3));
            o = RunHitTest(r, tlas, rays, 1);
            Check("ray-hit-nonopaque-accepted", o[18] == 1 && o[19] == 2 && Math.Abs(F(21) - 5) < 1e-4f && Math.Abs(F(22) - 0.25f) < 1e-4f, Row(3));

            //an unusable geometry gets no BLAS
            Check("ray-blas-unusable", cache.Get(MakeGeometry(MakeGtav1(), new ushort[] { 0, 0, 0 })) == null);
            //an empty instance list still makes a valid TLAS (nothing is hit)
            r.ExecuteAndWait(cl => tlas.Build(cl, new List<RayInstance>(), cache));
            o = RunHitTest(r, tlas, new float[] { 0.25f, 0.25f, 5, 0, 0, -1 });
            Check("ray-tlas-empty", o[0] == 0, Row(0));
        }

        static void T_RayBlasEvict()
        {
            var r = MakeRay();
            if (RaySkip(r, "RayBlasEvict")) return;
            using var cache = new RayBlasCache(r);
            var geoms = new List<DrawableGeometry>();
            for (int i = 0; i < 200; i++)
            {
                var g = MakeUnitTriangle();
                geoms.Add(g);
                cache.Get(g);
            }
            cache.BuildPending();
            long full = cache.Bytes;
            //200 tiny geometries share pooled buffers: far below 200 × 3 committed resources (64 KB each)
            Check("ray-blas-pooled", full < 200L * 3 * 65536 / 4, (full / 1024) + " KB");
            cache.Evict(g => geoms.IndexOf(g) < 50);
            Check("ray-blas-evict", cache.Count == 50 && cache.Bytes < full && cache.Bytes > 0, cache.Count + " left, " + cache.Bytes + " bytes");
            var again = cache.Get(geoms[100]);
            cache.BuildPending();
            Check("ray-blas-rebuild", again != null && again.Built && cache.Count == 51);
            cache.Evict(g => false);
            Check("ray-blas-evict-all", cache.Count == 0 && cache.Bytes == 0, cache.Bytes.ToString());
        }
    }
}
