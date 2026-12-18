using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vortice.Direct3D12;
using Matrix3x4 = Vortice.Mathematics.Matrix3x4;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// What the path tracer reads: the BLAS cache, the TLAS, the textures, and per instance an 80-byte record (RayTraceCS:
    /// data SRV, VB offset, IB offset, material index, tint V, flags, 2 pad, the vertex layout with the VB offset added to its
    /// offsets) and one RayMaterial (instance i uses material i). Set queues the geometry; Update builds what is pending and
    /// uploads; Bind puts it into the frame constants.
    /// </summary>
    public class RayGpuScene : IDisposable
    {
        public struct Item
        {
            public DrawableGeometry Geometry;
            public RayMaterial Material;
            public Matrix3x4 World;
            public float TintV;
        }

        public const int InstanceStride = 80;

        public readonly RayBlasCache Blas;
        public readonly RayTlas Tlas;
        public readonly RayTextures Textures;
        public int InstanceCount => Tlas.InstanceCount;
        public int ItemCount => items.Count;
        public int PendingBlas => Blas.PendingCount;

        private readonly RayDevice ray;
        private List<Item> items = new List<Item>();
        private bool dirty = true;
        private ID3D12Resource instBuf, matBuf;
        private ulong instCap, matCap;
        private int instSrv = -1, matSrv = -1;

        public RayGpuScene(RayDevice ray)
        {
            this.ray = ray;
            Blas = new RayBlasCache(ray);
            Tlas = new RayTlas(ray);
            Textures = new RayTextures(ray);
        }

        /// <summary>Only plain opaque materials skip the candidate test: cutout/stochastic need the alpha test,
        /// glass and water must be let through by shadow rays.</summary>
        public static bool IsOpaque(RayMaterial m)
        {
            return m.AlphaMode == (uint)RayAlphaMode.Opaque;
        }

        public void Set(IReadOnlyList<Item> list)
        {
            items = new List<Item>(list);
            foreach (var it in items) Blas.Get(it.Geometry, IsOpaque(it.Material));
            dirty = true;
        }

        /// <summary>Builds pending BLAS (up to blasBytes of geometry), uploads textures, records and materials, builds the TLAS; true when what the rays see changed.</summary>
        public bool Update(long blasBytes = long.MaxValue)
        {
            bool built = Blas.BuildPending(blasBytes) > 0;
            Textures.Flush();
            if (!dirty && !built) return false;
            dirty = false;

            int n = Math.Max(items.Count, 1);
            var rec = new byte[n * InstanceStride];
            var mats = new RayMaterial[n];
            var inst = new List<RayInstance>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                mats[i] = it.Material;
                var b = Blas.Get(it.Geometry, IsOpaque(it.Material));
                var r = new uint[20];
                if (b != null)
                {
                    r[0] = (uint)Math.Max(b.DataSrv, 0);
                    r[1] = b.VBOffset;
                    r[2] = b.IBOffset;
                    var l = b.Layout;
                    uint Off(int o) => (o < 0) ? unchecked((uint)-1) : (uint)o + b.VBOffset;
                    var lu = new[]
                    {
                        l.Stride, Off(l.PosOffset), Off(l.NormalOffset), Off(l.UV0Offset),
                        Off(l.UV1Offset), Off(l.Colour0Offset), Off(l.Colour1Offset), Off(l.TangentOffset),
                        l.PosType, l.NormalType, l.UVType, l.TangentType,
                    };
                    Array.Copy(lu, 0, r, 8, 12);
                    inst.Add(new RayInstance { World = it.World, GeometryIndex = b.GeometryIndex, MaterialIndex = (uint)i, Mask = 0xFF, Opaque = IsOpaque(it.Material) });
                }
                else
                {
                    inst.Add(new RayInstance { GeometryIndex = uint.MaxValue }); //keeps InstanceID == item index; skipped by the TLAS
                }
                r[3] = (uint)i;
                r[4] = BitConverter.SingleToUInt32Bits(it.TintV);
                Buffer.BlockCopy(r, 0, rec, i * InstanceStride, InstanceStride);
            }
            var matBytes = new byte[n * RayMaterials.Stride];
            unsafe
            {
                fixed (byte* d = matBytes)
                {
                    for (int i = 0; i < n; i++) Unsafe.Write(d + i * RayMaterials.Stride, mats[i]);
                }
            }

            Ensure(ref instBuf, ref instCap, ref instSrv, (ulong)rec.Length);
            Ensure(ref matBuf, ref matCap, ref matSrv, (ulong)matBytes.Length);
            using var upRec = ray.CreateUpload(rec);
            using var upMat = ray.CreateUpload(matBytes);
            ray.ExecuteAndWait(cl =>
            {
                cl.CopyBufferRegion(instBuf, 0, upRec, 0, (ulong)rec.Length);
                cl.CopyBufferRegion(matBuf, 0, upMat, 0, (ulong)matBytes.Length);
                Tlas.Build(cl, inst, Blas);
            });
            return true;
        }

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
            fc.InstSrv = (uint)Math.Max(instSrv, 0);
            fc.MatSrv = (uint)Math.Max(matSrv, 0);
            fc.TlasAddress = Tlas.Resource?.GPUVirtualAddress ?? 0;
        }

        public void Dispose()
        {
            ray.WaitIdle();
            ray.FreeDescriptor(instSrv); ray.FreeDescriptor(matSrv);
            instSrv = matSrv = -1;
            instBuf?.Dispose(); matBuf?.Dispose();
            instBuf = matBuf = null;
            Tlas.Dispose();
            Blas.Dispose();
            Textures.Dispose();
        }
    }
}
