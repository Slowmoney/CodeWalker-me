using CodeWalker.GameFiles;
using CodeWalker.Rendering.Ray;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Linq;
using Vortice.Direct3D12;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayGeometry()
        {
            Register("RayGeometryLayout", T_RayGeometryLayout);
            Register("RayGeometryUsable", T_RayGeometryUsable);
            Register("RayGeometryGpu", T_RayGeometryGpu);
        }

        static readonly Vector3[] TestPos = { new Vector3(1, 2, 3), new Vector3(-4.5f, 0.25f, 8), new Vector3(10, -2, 0.5f) };
        static readonly Vector3[] TestNrm = { new Vector3(0, 0, 1), new Vector3(0.6f, 0, 0.8f), new Vector3(0, -1, 0) };
        static readonly Vector2[] TestUV = { new Vector2(0.5f, 0.25f), new Vector2(-1.5f, 2), new Vector2(3, 0.125f) };
        static readonly Color[] TestCol = { new Color(255, 128, 0, 64), new Color(0, 0, 255, 255), new Color(10, 20, 30, 40) };
        static readonly Vector4[] TestTan = { new Vector4(1, 0, 0, 1), new Vector4(0, 1, 0, -1), new Vector4(0.8f, 0, -0.6f, 1) };

        static VertexData MakeVertexData(VertexType type, ulong types, int count)
        {
            var decl = new VertexDeclaration { Flags = (uint)type, Types = (VertexDeclarationTypes)types };
            decl.UpdateCountAndStride();
            return new VertexData { Info = decl, VertexType = type, VertexStride = decl.Stride, VertexCount = count, VertexBytes = new byte[count * decl.Stride] };
        }

        /// <summary>PNCCTTTX in the GTAV1 declaration (Float3 position and normal, Colour, Float2 UVs, Float4 tangent).</summary>
        static VertexData MakeGtav1()
        {
            var vd = MakeVertexData(VertexType.PNCCTTTX, (ulong)VertexDeclarationTypes.GTAV1, 3);
            for (int v = 0; v < 3; v++)
            {
                vd.SetVector3(v, (int)VertexSemantics.Position, TestPos[v]);
                vd.SetVector3(v, (int)VertexSemantics.Normal, TestNrm[v]);
                vd.SetColour(v, (int)VertexSemantics.Colour0, TestCol[v]);
                vd.SetColour(v, (int)VertexSemantics.Colour1, TestCol[2 - v]);
                vd.SetVector2(v, (int)VertexSemantics.TexCoord0, TestUV[v]);
                vd.SetVector2(v, (int)VertexSemantics.TexCoord1, TestUV[2 - v]);
                vd.SetVector4(v, (int)VertexSemantics.Tangent, TestTan[v]);
            }
            return vd;
        }

        /// <summary>PCCH2H4 with a Half4 position (cloth-style): RGBA8SNorm normal, Colour, Half2 UV, Half4 tangent.</summary>
        static VertexData MakeHalfPos()
        {
            //GTAV2 (0x030000000199A006) with the position nibble set to Half4 (3)
            var vd = MakeVertexData(VertexType.PCCH2H4, 0x030000000199A003, 3);
            for (int v = 0; v < 3; v++)
            {
                var p = TestPos[v];
                vd.SetHalf4(v, (int)VertexSemantics.Position, new Half4(p.X, p.Y, p.Z, 1));
                vd.SetRGBA8SNorm(v, (int)VertexSemantics.Normal, new Vector4(TestNrm[v], 0));
                vd.SetColour(v, (int)VertexSemantics.Colour0, TestCol[v]);
                vd.SetHalf2(v, (int)VertexSemantics.TexCoord0, new Half2(TestUV[v].X, TestUV[v].Y));
                vd.SetHalf4(v, (int)VertexSemantics.Tangent, new Half4(TestTan[v].X, TestTan[v].Y, TestTan[v].Z, TestTan[v].W));
            }
            return vd;
        }

        static DrawableGeometry MakeGeometry(VertexData vd, ushort[] indices)
        {
            return new DrawableGeometry
            {
                VertexData = vd,
                IndexBuffer = (indices != null) ? new IndexBuffer { Indices = indices, IndicesCount = (uint)indices.Length } : null,
                IndicesCount = (uint)(indices?.Length ?? 0),
                VerticesCount = (ushort)(vd?.VertexCount ?? 0),
            };
        }

        static bool PosMatch(float[] p, float tol)
        {
            if ((p == null) || (p.Length != 9)) return false;
            for (int v = 0; v < 3; v++)
            {
                if (Math.Abs(p[v * 3] - TestPos[v].X) > tol || Math.Abs(p[v * 3 + 1] - TestPos[v].Y) > tol || Math.Abs(p[v * 3 + 2] - TestPos[v].Z) > tol) return false;
            }
            return true;
        }

        static void T_RayGeometryLayout()
        {
            var vd = MakeGtav1();
            var decl = vd.Info;
            RayVertexLayout l;
            string why;
            Check("raygeo-gtav1-layout", RayGeometry.TryGetLayout(vd, out l, out why), why);
            Check("raygeo-gtav1-offsets",
                l.Stride == decl.Stride &&
                l.PosOffset == decl.GetComponentOffset((int)VertexSemantics.Position) &&
                l.NormalOffset == decl.GetComponentOffset((int)VertexSemantics.Normal) &&
                l.Colour0Offset == decl.GetComponentOffset((int)VertexSemantics.Colour0) &&
                l.Colour1Offset == decl.GetComponentOffset((int)VertexSemantics.Colour1) &&
                l.UV0Offset == decl.GetComponentOffset((int)VertexSemantics.TexCoord0) &&
                l.UV1Offset == decl.GetComponentOffset((int)VertexSemantics.TexCoord1) &&
                l.TangentOffset == decl.GetComponentOffset((int)VertexSemantics.Tangent),
                "stride " + l.Stride + " pos " + l.PosOffset + " n " + l.NormalOffset + " uv " + l.UV0Offset + " t " + l.TangentOffset);
            Check("raygeo-gtav1-types", l.PosType == (uint)VertexComponentType.Float3 && l.NormalType == (uint)VertexComponentType.Float3 && l.UVType == (uint)VertexComponentType.Float2 && l.TangentType == (uint)VertexComponentType.Float4);
            Check("raygeo-gtav1-positions", PosMatch(RayGeometry.Positions(vd, l), 1e-6f));

            var hv = MakeHalfPos();
            Check("raygeo-half-layout", RayGeometry.TryGetLayout(hv, out l, out why) && l.PosType == (uint)VertexComponentType.Half4 && l.UV1Offset == -1 && l.Colour1Offset == -1, why);
            Check("raygeo-half-positions", PosMatch(RayGeometry.Positions(hv, l), 0.01f), string.Join(",", RayGeometry.Positions(hv, l) ?? new float[0]));

            //a normal of an unknown component type (Unk1 = 0xB): the layout is refused with a reason
            var bad = MakeVertexData(VertexType.PNCCTTTX, ((ulong)VertexDeclarationTypes.GTAV1 & ~0xF000UL) | 0xB000UL, 3);
            Check("raygeo-unknown-type", !RayGeometry.TryGetLayout(bad, out l, out why) && !string.IsNullOrEmpty(why), why);
            Check("raygeo-null", !RayGeometry.TryGetLayout(null, out l, out why) && !string.IsNullOrEmpty(why), why);
        }

        static void T_RayGeometryUsable()
        {
            Check("raygeo-usable", RayGeometry.IsUsable(MakeGeometry(MakeGtav1(), new ushort[] { 0, 1, 2 })));
            Check("raygeo-no-indices", !RayGeometry.IsUsable(MakeGeometry(MakeGtav1(), null)));
            Check("raygeo-empty-indices", !RayGeometry.IsUsable(MakeGeometry(MakeGtav1(), new ushort[0])));
            Check("raygeo-indices-not-triangles", !RayGeometry.IsUsable(MakeGeometry(MakeGtav1(), new ushort[] { 0, 1, 2, 0 })));
            Check("raygeo-degenerate-repeat", !RayGeometry.IsUsable(MakeGeometry(MakeGtav1(), new ushort[] { 0, 0, 1, 2, 2, 1 })));
            var line = MakeGtav1(); //three points on one line: zero area
            line.SetVector3(1, 0, new Vector3(2, 4, 6));
            line.SetVector3(2, 0, new Vector3(3, 6, 9));
            Check("raygeo-degenerate-area", !RayGeometry.IsUsable(MakeGeometry(line, new ushort[] { 0, 1, 2 })));
            Check("raygeo-index-out-of-range", !RayGeometry.IsUsable(MakeGeometry(MakeGtav1(), new ushort[] { 0, 1, 3 })));
            Check("raygeo-no-vertices", !RayGeometry.IsUsable(MakeGeometry(null, new ushort[] { 0, 1, 2 })));
            Check("raygeo-null-geometry", !RayGeometry.IsUsable(null));
        }

        /// <summary>RayVertexTestCS reads normal, UV0, colour0 and tangent of 3 vertices (13 floats each) as the path tracer will.</summary>
        static float[] RunVertexTest(RayDevice r, VertexData vd, RayVertexLayout l)
        {
            var bytes = vd.VertexBytes;
            using var vb = r.CreateUpload(bytes);
            int vbSrv = r.CreateRawSrv(vb, (ulong)bytes.Length);
            const int floats = 3 * 13;
            using var outBuf = r.CreateBuffer(floats * 4, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            int outUav = r.CreateRawUav(outBuf, floats * 4);
            var pso = r.LoadCompute("RayVertexTestCS");
            var rows = l.ToUints();
            r.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(pso);
                cl.SetComputeRoot32BitConstant(0, (uint)vbSrv, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)outUav, 1);
                cl.SetComputeRoot32BitConstant(0, 3, 4);
                for (int i = 0; i < rows.Length; i++) cl.SetComputeRoot32BitConstant(0, rows[i], (uint)(8 + i));
                cl.Dispatch(1, 1, 1);
            });
            var b = r.ReadBack(outBuf, floats * 4, ResourceStates.UnorderedAccess);
            r.FreeDescriptor(vbSrv);
            r.FreeDescriptor(outUav);
            var f = new float[floats];
            Buffer.BlockCopy(b, 0, f, 0, floats * 4);
            return f;
        }

        static bool GpuVertexMatch(float[] f, float tol, out string info)
        {
            info = "";
            for (int v = 0; v < 3; v++)
            {
                var c = TestCol[v];
                float[] want =
                {
                    TestNrm[v].X, TestNrm[v].Y, TestNrm[v].Z,
                    TestUV[v].X, TestUV[v].Y,
                    c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f,
                    TestTan[v].X, TestTan[v].Y, TestTan[v].Z, TestTan[v].W,
                };
                for (int i = 0; i < 13; i++)
                {
                    if (Math.Abs(f[v * 13 + i] - want[i]) > tol)
                    {
                        info = "vertex " + v + " value " + i + ": " + f[v * 13 + i] + " want " + want[i];
                        return false;
                    }
                }
            }
            return true;
        }

        static void T_RayGeometryGpu()
        {
            var r = MakeRay();
            if (RaySkip(r, "RayGeometryGpu")) return;
            RayVertexLayout l;
            string why, info;
            var vd = MakeGtav1();
            RayGeometry.TryGetLayout(vd, out l, out why);
            Check("raygeo-gpu-gtav1", GpuVertexMatch(RunVertexTest(r, vd, l), 1e-3f, out info), info);
            var hv = MakeHalfPos();
            RayGeometry.TryGetLayout(hv, out l, out why);
            //SNorm8 normals are within 1/127, halves within 1e-3 relative
            Check("raygeo-gpu-half", GpuVertexMatch(RunVertexTest(r, hv, l), 0.01f, out info), info);
        }
    }
}
