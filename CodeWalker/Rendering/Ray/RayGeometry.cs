using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Runtime.InteropServices;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// Where each vertex component lives in a GTA vertex buffer, for the path tracer (it reads the raw bytes, ByteAddressBuffer).
    /// Offsets are bytes from the vertex start, −1 when the component is absent; types are VertexComponentType values.
    /// Same layout as RayVertexLayout in RayCommon.hlsli (three 16-byte rows).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RayVertexLayout
    {
        public uint Stride;
        public int PosOffset, NormalOffset, UV0Offset;
        public int UV1Offset, Colour0Offset, Colour1Offset, TangentOffset;
        public uint PosType, NormalType, UVType, TangentType;

        public const int UintCount = 12;

        public uint[] ToUints()
        {
            return new[]
            {
                Stride, (uint)PosOffset, (uint)NormalOffset, (uint)UV0Offset,
                (uint)UV1Offset, (uint)Colour0Offset, (uint)Colour1Offset, (uint)TangentOffset,
                PosType, NormalType, UVType, TangentType,
            };
        }
    }

    public static class RayGeometry
    {
        //the component types the HLSL loaders decode, per semantic
        private static readonly VertexComponentType[] PosTypes = { VertexComponentType.Float3, VertexComponentType.Float4, VertexComponentType.Half4 };
        private static readonly VertexComponentType[] NormalTypes = { VertexComponentType.Float3, VertexComponentType.Float4, VertexComponentType.Half4, VertexComponentType.RGBA8SNorm };
        private static readonly VertexComponentType[] UVTypes = { VertexComponentType.Float2, VertexComponentType.Half2 };
        private static readonly VertexComponentType[] ColourTypes = { VertexComponentType.Colour };
        private static readonly VertexComponentType[] TangentTypes = { VertexComponentType.Float4, VertexComponentType.Half4, VertexComponentType.RGBA8SNorm, VertexComponentType.Float3 };

        /// <summary>The layout of a vertex buffer; false (with a reason) when there is no position or a component has a type the ray shaders can't read.</summary>
        public static bool TryGetLayout(VertexData vd, out RayVertexLayout l, out string why)
        {
            l = new RayVertexLayout { PosOffset = -1, NormalOffset = -1, UV0Offset = -1, UV1Offset = -1, Colour0Offset = -1, Colour1Offset = -1, TangentOffset = -1 };
            why = null;
            var d = vd?.Info;
            if ((d == null) || (vd.VertexBytes == null))
            {
                why = "no vertex data";
                return false;
            }
            int stride = vd.VertexStride;
            if ((stride <= 0) || ((stride & 3) != 0) || (stride != d.Stride))
            {
                why = "vertex stride " + stride + " (declaration " + d.Stride + ") is not a whole number of 4-byte words";
                return false;
            }
            l.Stride = (uint)stride;
            uint uvType = 0;
            for (int k = 0; k < 16; k++)
            {
                if (((d.Flags >> k) & 1) == 0) continue;
                var t = d.GetComponentType(k);
                int off = d.GetComponentOffset(k);
                var sem = (VertexSemantics)k;
                VertexComponentType[] ok;
                switch (sem)
                {
                    case VertexSemantics.Position: ok = PosTypes; l.PosOffset = off; l.PosType = (uint)t; break;
                    case VertexSemantics.Normal: ok = NormalTypes; l.NormalOffset = off; l.NormalType = (uint)t; break;
                    case VertexSemantics.Colour0: ok = ColourTypes; l.Colour0Offset = off; break;
                    case VertexSemantics.Colour1: ok = ColourTypes; l.Colour1Offset = off; break;
                    case VertexSemantics.TexCoord0:
                    case VertexSemantics.TexCoord1:
                        ok = UVTypes;
                        if ((uvType != 0) && (uvType != (uint)t))
                        {
                            why = "TexCoord0 and TexCoord1 have different types (" + (VertexComponentType)uvType + ", " + t + ")";
                            return false;
                        }
                        uvType = (uint)t;
                        if (sem == VertexSemantics.TexCoord0) l.UV0Offset = off; else l.UV1Offset = off;
                        break;
                    case VertexSemantics.Tangent: ok = TangentTypes; l.TangentOffset = off; l.TangentType = (uint)t; break;
                    default:
                        //blend weights/indices, other UV sets, binormal: not read, but they must have a size so the offsets are right
                        if (VertexComponentTypes.GetSizeInBytes(t) == 0)
                        {
                            why = sem + " has an unknown component type " + t;
                            return false;
                        }
                        continue;
                }
                if (Array.IndexOf(ok, t) < 0)
                {
                    why = sem + " has a component type the ray shaders can't read: " + t;
                    return false;
                }
            }
            l.UVType = uvType;
            if (l.PosOffset < 0)
            {
                why = "no position";
                return false;
            }
            return true;
        }

        /// <summary>The positions as float3 per vertex (the BLAS input), or null when the data is too short.</summary>
        public static float[] Positions(VertexData vd, RayVertexLayout l)
        {
            var b = vd?.VertexBytes;
            int n = vd?.VertexCount ?? 0;
            if ((b == null) || (n <= 0) || (l.PosOffset < 0) || ((long)n * l.Stride > b.Length)) return null;
            var p = new float[n * 3];
            var t = (VertexComponentType)l.PosType;
            for (int v = 0; v < n; v++)
            {
                int o = (int)(v * l.Stride) + l.PosOffset;
                if (t == VertexComponentType.Half4)
                {
                    p[v * 3] = HalfToFloat(b, o);
                    p[v * 3 + 1] = HalfToFloat(b, o + 2);
                    p[v * 3 + 2] = HalfToFloat(b, o + 4);
                }
                else
                {
                    p[v * 3] = BitConverter.ToSingle(b, o);
                    p[v * 3 + 1] = BitConverter.ToSingle(b, o + 4);
                    p[v * 3 + 2] = BitConverter.ToSingle(b, o + 8);
                }
            }
            return p;
        }

        private static float HalfToFloat(byte[] b, int o)
        {
            return (float)BitConverter.ToHalf(b, o);
        }

        /// <summary>
        /// Whether a geometry can go into a BLAS: readable vertices, 16-bit indices in whole triangles, all in range,
        /// and at least one triangle with an area (bad data is skipped, never sent to the GPU).
        /// </summary>
        public static bool IsUsable(DrawableGeometry g)
        {
            var vd = g?.VertexData;
            var idx = g?.IndexBuffer?.Indices;
            if ((vd == null) || (idx == null) || (vd.VertexCount <= 0)) return false;
            int n = idx.Length;
            if ((n == 0) || (n % 3 != 0)) return false;
            if (!TryGetLayout(vd, out var l, out _)) return false;
            var p = Positions(vd, l);
            if (p == null) return false;
            int vc = vd.VertexCount;
            bool any = false;
            for (int i = 0; i < n; i += 3)
            {
                int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                if ((a >= vc) || (b >= vc) || (c >= vc)) return false;
                if (any || (a == b) || (b == c) || (a == c)) continue;
                var pa = new Vector3(p[a * 3], p[a * 3 + 1], p[a * 3 + 2]);
                var e1 = new Vector3(p[b * 3], p[b * 3 + 1], p[b * 3 + 2]) - pa;
                var e2 = new Vector3(p[c * 3], p[c * 3 + 1], p[c * 3 + 2]) - pa;
                var cr = Vector3.Cross(e1, e2);
                if (!float.IsNaN(cr.X) && !float.IsNaN(cr.Y) && !float.IsNaN(cr.Z) && (cr.LengthSquared() > 1e-12f)) any = true;
            }
            return any;
        }
    }
}
