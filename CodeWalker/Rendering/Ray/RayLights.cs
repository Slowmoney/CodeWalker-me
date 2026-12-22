using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D12;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>A lamp as the tracer reads it (RayLights.hlsli RayLight, 80 bytes).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct RayGpuLight
    {
        public Vector3 Position; public float Radius;
        public Vector3 Direction; public float CosInner;
        public Vector3 Intensity; public float CosOuter; //candela
        public Vector3 TangentX; public float CapsuleHalf;
        public float Falloff; public uint Type; public uint Pad0, Pad1;
    }

    /// <summary>
    /// The scene's lamps on the GPU: the lamp buffer and a uniform grid of cells (~32 m) listing the lamps whose range
    /// reaches each cell. The tracer picks one lamp per shading point by RIS over 8 candidates from its cell.
    /// </summary>
    public sealed class RayLights : IDisposable
    {
        public const int Stride = 80;
        public const float CellSize = 32;
        public const int MaxCells = 1 << 20;
        /// <summary>Candela per unit of game lamp intensity (× colour × lamp scale). Picked by eye on night downtown frames.</summary>
        public const float CandelaPerUnit = 30;

        private readonly RayDevice ray;
        private ID3D12Resource lightBuf, gridBuf;
        private ulong lightCap, gridCap;
        private int lightSrv = -1, gridSrv = -1;
        public int Count { get; private set; }
        public int CellCount { get; private set; }

        public RayLights(RayDevice ray)
        {
            this.ray = ray;
        }

        public static RayGpuLight FromScene(RaySceneLight l, float lampScale)
        {
            float falloff = Math.Max(l.Falloff, 1e-3f);
            bool spot = l.Type == 2;
            float inner = Math.Min(l.InnerAngle, l.OuterAngle), outer = Math.Max(l.InnerAngle, l.OuterAngle);
            return new RayGpuLight
            {
                Position = l.Position,
                Radius = Radius(falloff),
                Direction = l.Direction,
                CosInner = spot ? (float)Math.Cos(inner) : -2,
                Intensity = l.Colour * (l.Intensity * lampScale * CandelaPerUnit),
                CosOuter = spot ? (float)Math.Cos(outer) : -3,
                TangentX = l.TangentX,
                CapsuleHalf = (l.Type == 4) ? Math.Max(l.CapsuleExtent, 0) * 0.5f : 0,
                Falloff = falloff,
                Type = (uint)l.Type,
            };
        }

        /// <summary>The lamp's size (soft shadows, and the near clamp of the inverse square).</summary>
        public static float Radius(float falloff) => Math.Max(0.05f, 0.02f * falloff);

        /// <summary>Inverse square, clamped at the lamp's radius, smoothly windowed to 0 at the falloff distance.</summary>
        public static float Attenuation(float d, float falloff)
        {
            if (d >= falloff) return 0;
            float r = Radius(falloff);
            float x = d / falloff;
            float x4 = x * x * x * x;
            float win = Math.Max(1 - x4, 0);
            return win * win / Math.Max(d * d, r * r);
        }

        /// <summary>The spot cone, linear in the cosine (as the game's light shaders); 1 for other lamps.</summary>
        public static float Cone(RayGpuLight l, Vector3 fromLamp)
        {
            if (l.Type != 2) return 1;
            float c = MathCompat.Dot(fromLamp, l.Direction);
            return Math.Clamp((c - l.CosOuter) / Math.Max(l.CosInner - l.CosOuter, 1e-4f), 0, 1);
        }

        /// <summary>CPU twin of the tracer's unshadowed lamp irradiance at p (normal n); a capsule is 16 points along its axis.</summary>
        public static Vector3 Irradiance(RayGpuLight l, Vector3 p, Vector3 n)
        {
            int k = (l.Type == 4) ? 16 : 1;
            Vector3 e = Vector3.Zero;
            for (int i = 0; i < k; i++)
            {
                var lp = l.Position;
                if (k > 1) lp += l.Direction * (l.CapsuleHalf * ((i + 0.5f) / k * 2 - 1));
                var v = p - lp;
                float d = v.Length();
                if (d <= 1e-6f) continue;
                var dir = v / d;
                float cos = Math.Max(-MathCompat.Dot(dir, n), 0);
                e += l.Intensity * (Attenuation(d, l.Falloff) * Cone(l, dir) * cos);
            }
            return e / k;
        }

        /// <summary>Uploads the lamps and their grid (waits for the GPU).</summary>
        public void Build(IReadOnlyList<RaySceneLight> lights, float lampScale)
        {
            var gl = new List<RayGpuLight>(lights?.Count ?? 0);
            if (lights != null)
            {
                foreach (var l in lights)
                {
                    if (l == null) continue;
                    var g = FromScene(l, lampScale);
                    if ((g.Intensity.X + g.Intensity.Y + g.Intensity.Z) <= 0) continue;
                    if (!float.IsFinite(g.Position.X + g.Position.Y + g.Position.Z)) continue;
                    gl.Add(g);
                }
            }
            Count = gl.Count;
            var grid = BuildGrid(gl);
            CellCount = (int)grid[7];

            var lb = new byte[Math.Max(gl.Count, 1) * Stride];
            unsafe
            {
                fixed (byte* d = lb)
                {
                    for (int i = 0; i < gl.Count; i++) Unsafe.Write(d + i * Stride, gl[i]);
                }
            }
            var gb = new byte[grid.Length * 4];
            Buffer.BlockCopy(grid, 0, gb, 0, gb.Length);
            Ensure(ref lightBuf, ref lightCap, ref lightSrv, (ulong)lb.Length);
            Ensure(ref gridBuf, ref gridCap, ref gridSrv, (ulong)gb.Length);
            using var upL = ray.CreateUpload(lb);
            using var upG = ray.CreateUpload(gb);
            ray.ExecuteAndWait(cl =>
            {
                cl.CopyBufferRegion(lightBuf, 0, upL, 0, (ulong)lb.Length);
                cl.CopyBufferRegion(gridBuf, 0, upG, 0, (ulong)gb.Length);
            });
        }

        /// <summary>
        /// The grid: uint[0..2] origin (float), [3] cell size (float), [4..6] cells per axis, [7] cell count,
        /// [8 .. 8+count] offsets of each cell's list, then the lamp indices.
        /// </summary>
        public static uint[] BuildGrid(List<RayGpuLight> lights)
        {
            if (lights.Count == 0) return new uint[] { 0, 0, 0, F(CellSize), 0, 0, 0, 0, 0 };
            var mn = new Vector3(float.MaxValue);
            var mx = new Vector3(float.MinValue);
            foreach (var l in lights)
            {
                var r = new Vector3(l.Falloff + l.CapsuleHalf);
                mn = MathCompat.Min(mn, l.Position - r);
                mx = MathCompat.Max(mx, l.Position + r);
            }
            float cell = CellSize;
            int nx, ny, nz;
            while (true)
            {
                nx = Math.Max(1, (int)Math.Ceiling((mx.X - mn.X) / cell));
                ny = Math.Max(1, (int)Math.Ceiling((mx.Y - mn.Y) / cell));
                nz = Math.Max(1, (int)Math.Ceiling((mx.Z - mn.Z) / cell));
                if ((long)nx * ny * nz <= MaxCells) break;
                cell *= 2;
            }
            int count = nx * ny * nz;
            var lists = new List<int>[count];
            for (int i = 0; i < lights.Count; i++)
            {
                var l = lights[i];
                float rad = l.Falloff + l.CapsuleHalf;
                int x0 = Math.Clamp((int)((l.Position.X - rad - mn.X) / cell), 0, nx - 1), x1 = Math.Clamp((int)((l.Position.X + rad - mn.X) / cell), 0, nx - 1);
                int y0 = Math.Clamp((int)((l.Position.Y - rad - mn.Y) / cell), 0, ny - 1), y1 = Math.Clamp((int)((l.Position.Y + rad - mn.Y) / cell), 0, ny - 1);
                int z0 = Math.Clamp((int)((l.Position.Z - rad - mn.Z) / cell), 0, nz - 1), z1 = Math.Clamp((int)((l.Position.Z + rad - mn.Z) / cell), 0, nz - 1);
                for (int z = z0; z <= z1; z++)
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            var bmin = mn + new Vector3(x, y, z) * cell;
                            var c = MathCompat.Clamp(l.Position, bmin, bmin + new Vector3(cell));
                            if ((c - l.Position).LengthSquared() > rad * rad) continue;
                            int ci = (z * ny + y) * nx + x;
                            (lists[ci] ??= new List<int>()).Add(i);
                        }
            }
            int total = 0;
            foreach (var li in lists) total += li?.Count ?? 0;
            var g = new uint[8 + count + 1 + total];
            g[0] = F(mn.X); g[1] = F(mn.Y); g[2] = F(mn.Z); g[3] = F(cell);
            g[4] = (uint)nx; g[5] = (uint)ny; g[6] = (uint)nz; g[7] = (uint)count;
            uint off = 0;
            int ip = 8 + count + 1;
            for (int c = 0; c < count; c++)
            {
                g[8 + c] = off;
                var li = lists[c];
                if (li == null) continue;
                foreach (var i in li) g[ip + off++] = (uint)i;
            }
            g[8 + count] = off;
            return g;
        }

        private static uint F(float f) => BitConverter.SingleToUInt32Bits(f);

        private void Ensure(ref ID3D12Resource buf, ref ulong cap, ref int srv, ulong bytes)
        {
            if ((buf != null) && (bytes <= cap)) return;
            ray.WaitIdle();
            ray.FreeDescriptor(srv);
            buf?.Dispose();
            cap = Math.Max(bytes, cap * 2);
            buf = ray.CreateBuffer(cap, HeapType.Default);
            srv = ray.CreateRawSrv(buf, cap);
        }

        public void Bind(ref RayFrameConstants fc)
        {
            fc.LightCount = (uint)Count;
            fc.LightSrv = (uint)Math.Max(lightSrv, 0);
            fc.GridSrv = (uint)Math.Max(gridSrv, 0);
        }

        public void Dispose()
        {
            ray.WaitIdle();
            ray.FreeDescriptor(lightSrv); ray.FreeDescriptor(gridSrv);
            lightSrv = gridSrv = -1;
            lightBuf?.Dispose(); gridBuf?.Dispose();
            lightBuf = gridBuf = null;
        }
    }
}
