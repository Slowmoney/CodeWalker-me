using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>The water.xml quads as traceable geometry (flat, facing up) with the Water material.</summary>
    public static class RayWater
    {
        /// <summary>Quads per mesh: 4 vertices each, under the 16-bit index limit.</summary>
        public const int QuadsPerMesh = 16000;
        /// <summary>Metres per UV unit (the water material has no textures yet; kept for a bump map).</summary>
        public const float UvScale = 1.0f / 16;

        /// <summary>One mesh per QuadsPerMesh quads; corners 0 (minX, minY), 1 (maxX, minY), 2 (minX, maxY), 3 (maxX, maxY);
        /// type 0 the full quad, 1–4 the game's triangles (as RenderableWaterQuad), wound to face +Z.</summary>
        public static List<DrawableGeometry> BuildMeshes(IReadOnlyList<RayWaterQuad> quads)
        {
            var res = new List<DrawableGeometry>();
            if (quads == null) return res;
            for (int start = 0; start < quads.Count; start += QuadsPerMesh)
            {
                int n = Math.Min(QuadsPerMesh, quads.Count - start);
                var decl = new VertexDeclaration { Flags = (uint)VertexType.PNCCTTTX, Types = VertexDeclarationTypes.GTAV1 };
                decl.UpdateCountAndStride();
                var vd = new VertexData { Info = decl, VertexType = VertexType.PNCCTTTX, VertexStride = decl.Stride, VertexCount = n * 4, VertexBytes = new byte[n * 4 * decl.Stride] };
                var idx = new List<ushort>(n * 6);
                var white = new Color(255, 255, 255, 255);
                for (int q = 0; q < n; q++)
                {
                    var w = quads[start + q];
                    var c = new[]
                    {
                        new Vector3(w.Min.X, w.Min.Y, w.Z), new Vector3(w.Max.X, w.Min.Y, w.Z),
                        new Vector3(w.Min.X, w.Max.Y, w.Z), new Vector3(w.Max.X, w.Max.Y, w.Z),
                    };
                    int b = q * 4;
                    for (int i = 0; i < 4; i++)
                    {
                        vd.SetVector3(b + i, (int)VertexSemantics.Position, c[i]);
                        vd.SetVector3(b + i, (int)VertexSemantics.Normal, Vector3.UnitZ);
                        vd.SetColour(b + i, (int)VertexSemantics.Colour0, white);
                        vd.SetColour(b + i, (int)VertexSemantics.Colour1, white);
                        vd.SetVector2(b + i, (int)VertexSemantics.TexCoord0, new Vector2(c[i].X, c[i].Y) * UvScale);
                        vd.SetVector4(b + i, (int)VertexSemantics.Tangent, new Vector4(1, 0, 0, 1));
                    }
                    switch (w.Type)
                    {
                        case 0: Tri(idx, c, b, 0, 2, 1); Tri(idx, c, b, 1, 2, 3); break;
                        case 1: Tri(idx, c, b, 0, 1, 2); break;
                        case 2: Tri(idx, c, b, 0, 3, 2); break;
                        case 3: Tri(idx, c, b, 1, 3, 2); break;
                        case 4: Tri(idx, c, b, 0, 1, 3); break;
                    }
                }
                var ia = idx.ToArray();
                res.Add(new DrawableGeometry
                {
                    VertexData = vd,
                    IndexBuffer = new IndexBuffer { Indices = ia, IndicesCount = (uint)ia.Length },
                    IndicesCount = (uint)ia.Length,
                    VerticesCount = (ushort)Math.Min(vd.VertexCount, ushort.MaxValue),
                });
            }
            return res;
        }

        private static void Tri(List<ushort> idx, Vector3[] c, int b, int i0, int i1, int i2)
        {
            var z = Vector3.Cross(c[i1] - c[i0], c[i2] - c[i0]).Z;
            idx.Add((ushort)(b + i0));
            if (z >= 0) { idx.Add((ushort)(b + i1)); idx.Add((ushort)(b + i2)); }
            else { idx.Add((ushort)(b + i2)); idx.Add((ushort)(b + i1)); }
        }

        /// <summary>The water surface: smooth dielectric (the tracer adds waves, refraction and absorption).</summary>
        public static RayMaterial Material(RayTextures tex)
        {
            var m = RayMaterials.FromGeometry(null, null, tex, 0);
            m.AlphaMode = (uint)RayAlphaMode.Water;
            m.Roughness = 0.02f;
            m.SpecIntensity = 1;
            return m;
        }
    }
}
