using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Matrix3x4 = Vortice.Mathematics.Matrix3x4;

namespace CodeWalker.Rendering.Ray
{
    public static class RayAccel
    {
        /// <summary>
        /// An entity's object-to-world transform as a DXR instance matrix: the same world BasicVS.hlsli gives
        /// (vertex × model transform, × scale, rotated by the orientation, + position).
        /// </summary>
        public static Matrix3x4 EntityWorld(Matrix modelTransform, Vector3 scale, Quaternion orientation, Vector3 position)
        {
            var w = modelTransform * MathCompat.Scaling(scale) * MathCompat.RotationQuaternion(orientation) * MathCompat.Translation(position);
            //SharpDX matrices are for row vectors (p × W); DXR's 3x4 is for column vectors (W' × p): its rows are W's columns
            return new Matrix3x4(
                w.M11, w.M21, w.M31, w.M41,
                w.M12, w.M22, w.M32, w.M42,
                w.M13, w.M23, w.M33, w.M43);
        }

        public static ulong Align(ulong v, ulong a)
        {
            return (v + a - 1) / a * a;
        }
    }

    /// <summary>
    /// Big D3D12 buffers handed out in pieces (a committed resource is at least 64 KB, and a city has tens of thousands
    /// of geometries). First fit with merging of free neighbours; a chunk is freed when nothing in it is used.
    /// </summary>
    public class RayBufferPool : IDisposable
    {
        public class Chunk
        {
            public ID3D12Resource Resource;
            public ulong Size;
            public int RawSrv = -1; //a raw SRV over the whole chunk, when the pool makes them
            public readonly List<(ulong Offset, ulong Size)> Free = new List<(ulong, ulong)>();
            public ulong Used;
        }

        public struct Alloc
        {
            public Chunk Chunk;
            public ulong Offset, Size;
            public bool Valid => Chunk != null;
            public ulong Gpu => Chunk.Resource.GPUVirtualAddress + Offset;
        }

        public readonly List<Chunk> Chunks = new List<Chunk>();
        public ulong UsedBytes;

        private readonly RayDevice ray;
        private readonly ResourceStates state;
        private readonly ResourceFlags flags;
        private readonly ulong chunkSize;
        private readonly bool rawSrv;

        public RayBufferPool(RayDevice ray, ResourceStates state, ResourceFlags flags, ulong chunkSize, bool rawSrv)
        {
            this.ray = ray;
            this.state = state;
            this.flags = flags;
            this.chunkSize = chunkSize;
            this.rawSrv = rawSrv;
        }

        public Alloc Allocate(ulong size, ulong align = 256)
        {
            size = RayAccel.Align(Math.Max(size, 4), align);
            foreach (var c in Chunks)
            {
                var a = TryTake(c, size, align);
                if (a.Valid) return a;
            }
            var n = new Chunk { Size = Math.Max(chunkSize, RayAccel.Align(size, 65536)) };
            n.Resource = ray.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, ResourceDescription.Buffer(n.Size, flags), state);
            if (rawSrv) n.RawSrv = ray.CreateRawSrv(n.Resource, n.Size);
            n.Free.Add((0, n.Size));
            Chunks.Add(n);
            return TryTake(n, size, align);
        }

        private Alloc TryTake(Chunk c, ulong size, ulong align)
        {
            for (int i = 0; i < c.Free.Count; i++)
            {
                var (off, len) = c.Free[i];
                ulong start = RayAccel.Align(off, align);
                if (start + size > off + len) continue;
                c.Free.RemoveAt(i);
                if (start > off) c.Free.Insert(i++, (off, start - off));
                if (start + size < off + len) c.Free.Insert(i, (start + size, off + len - start - size));
                c.Used += size;
                UsedBytes += size;
                return new Alloc { Chunk = c, Offset = start, Size = size };
            }
            return default;
        }

        public void Free(Alloc a)
        {
            if (!a.Valid) return;
            var c = a.Chunk;
            c.Used -= a.Size;
            UsedBytes -= a.Size;
            if (c.Used == 0)
            {
                Chunks.Remove(c);
                ray.FreeDescriptor(c.RawSrv);
                c.Resource.Dispose();
                return;
            }
            //insert sorted by offset and merge with the neighbours
            int i = 0;
            while ((i < c.Free.Count) && (c.Free[i].Offset < a.Offset)) i++;
            c.Free.Insert(i, (a.Offset, a.Size));
            if ((i + 1 < c.Free.Count) && (c.Free[i].Offset + c.Free[i].Size == c.Free[i + 1].Offset))
            {
                c.Free[i] = (c.Free[i].Offset, c.Free[i].Size + c.Free[i + 1].Size);
                c.Free.RemoveAt(i + 1);
            }
            if ((i > 0) && (c.Free[i - 1].Offset + c.Free[i - 1].Size == c.Free[i].Offset))
            {
                c.Free[i - 1] = (c.Free[i - 1].Offset, c.Free[i - 1].Size + c.Free[i].Size);
                c.Free.RemoveAt(i);
            }
        }

        public void Dispose()
        {
            foreach (var c in Chunks)
            {
                ray.FreeDescriptor(c.RawSrv);
                c.Resource.Dispose();
            }
            Chunks.Clear();
            UsedBytes = 0;
        }
    }

    /// <summary>One geometry on the GPU: its vertex and index bytes (in a pooled buffer with a raw SRV) and its BLAS.</summary>
    public class RayBlas
    {
        public DrawableGeometry Geometry;
        public uint GeometryIndex;
        public bool Opaque = true;
        public bool Built;
        public long LastUse;
        public RayVertexLayout Layout;
        public int VertexCount, IndexCount;

        /// <summary>The pooled buffers (shared with other geometries) and where this one is in them.</summary>
        public ID3D12Resource VB => vb.Chunk?.Resource;
        public ID3D12Resource IB => ib.Chunk?.Resource;
        public ID3D12Resource Blas => accel.Chunk?.Resource;
        public ulong BlasAddress => accel.Gpu;
        /// <summary>Raw SRV (descriptor index) over the buffer holding the vertices and the 16-bit indices.</summary>
        public int DataSrv => vb.Chunk?.RawSrv ?? -1;
        public uint VBOffset => (uint)vb.Offset;
        public uint IBOffset => (uint)ib.Offset;

        internal RayBufferPool.Alloc vb, ib, accel;
        internal ulong scratchSize;
        internal byte[] vertexBytes;
        internal byte[] indexBytes;
    }

    /// <summary>
    /// BLAS per DrawableGeometry (the key is the object). Get makes the entry and queues its build; BuildPending uploads and
    /// builds the queued ones in one submission (with a byte budget, so a big scene doesn't make one huge GPU job).
    /// </summary>
    public class RayBlasCache : IDisposable
    {
        public long Bytes => (long)(data.UsedBytes + accel.UsedBytes);
        public int Count => byIndex.Count;
        public int PendingCount => pending.Count;

        private readonly RayDevice ray;
        private readonly RayBufferPool data;
        private readonly RayBufferPool accel;
        private readonly Dictionary<DrawableGeometry, RayBlas> map = new Dictionary<DrawableGeometry, RayBlas>();
        private readonly HashSet<DrawableGeometry> unusable = new HashSet<DrawableGeometry>();
        private readonly Dictionary<uint, RayBlas> byIndex = new Dictionary<uint, RayBlas>();
        private readonly List<RayBlas> pending = new List<RayBlas>();
        private readonly Stack<uint> freeIndices = new Stack<uint>();
        private uint nextIndex;

        public RayBlasCache(RayDevice ray)
        {
            this.ray = ray;
            data = new RayBufferPool(ray, ResourceStates.Common, ResourceFlags.None, 64u << 20, true);
            accel = new RayBufferPool(ray, ResourceStates.RaytracingAccelerationStructure, ResourceFlags.AllowUnorderedAccess, 64u << 20, false);
        }

        /// <summary>The geometry's entry (null when it can't be ray traced); a new one is built by the next BuildPending.</summary>
        public RayBlas Get(DrawableGeometry g, bool opaque = true)
        {
            if (g == null) return null;
            if (map.TryGetValue(g, out var b))
            {
                b.LastUse = Environment.TickCount64;
                return b;
            }
            if (unusable.Contains(g)) return null;
            if (!RayGeometry.IsUsable(g) || !RayGeometry.TryGetLayout(g.VertexData, out var layout, out _))
            {
                unusable.Add(g);
                return null;
            }
            var vd = g.VertexData;
            var idx = g.IndexBuffer.Indices;
            b = new RayBlas
            {
                Geometry = g,
                Opaque = opaque,
                Layout = layout,
                VertexCount = vd.VertexCount,
                IndexCount = idx.Length,
                LastUse = Environment.TickCount64,
            };
            b.vertexBytes = vd.VertexBytes;
            b.indexBytes = new byte[RayAccel.Align((ulong)idx.Length * 2, 4)];
            Buffer.BlockCopy(idx, 0, b.indexBytes, 0, idx.Length * 2);

            var pre = ray.Device.GetRaytracingAccelerationStructurePrebuildInfo(BlasInputs(b, 0, 0));
            b.vb = data.Allocate((ulong)((long)vd.VertexCount * layout.Stride));
            b.ib = data.Allocate((ulong)b.indexBytes.Length);
            b.accel = accel.Allocate(pre.ResultDataMaxSizeInBytes);
            b.scratchSize = RayAccel.Align(pre.ScratchDataSizeInBytes, 256);
            b.GeometryIndex = (freeIndices.Count > 0) ? freeIndices.Pop() : nextIndex++;
            map[g] = b;
            byIndex[b.GeometryIndex] = b;
            pending.Add(b);
            return b;
        }

        public RayBlas ByIndex(uint geometryIndex)
        {
            return byIndex.TryGetValue(geometryIndex, out var b) ? b : null;
        }

        public void Touch(DrawableGeometry g)
        {
            if ((g != null) && map.TryGetValue(g, out var b)) b.LastUse = Environment.TickCount64;
        }

        private static BuildRaytracingAccelerationStructureInputs BlasInputs(RayBlas b, ulong vbAddr, ulong ibAddr)
        {
            var l = b.Layout;
            var fmt = (l.PosType == (uint)VertexComponentType.Half4) ? Format.R16G16B16A16_Float : Format.R32G32B32_Float;
            var tri = new RaytracingGeometryTrianglesDescription(
                new GpuVirtualAddressAndStride((vbAddr != 0) ? vbAddr + (ulong)l.PosOffset : 0, l.Stride),
                fmt, (uint)b.VertexCount, 0, (ibAddr != 0) ? ibAddr : 0, Format.R16_UInt, (uint)b.IndexCount);
            return new BuildRaytracingAccelerationStructureInputs
            {
                Type = RaytracingAccelerationStructureType.BottomLevel,
                Flags = RaytracingAccelerationStructureBuildFlags.PreferFastTrace,
                Layout = ElementsLayout.Array,
                DescriptorsCount = 1, //Vortice sends this as NumDescs, not the array's length
                GeometryDescriptions = new[] { new RaytracingGeometryDescription(tri, RaytracingGeometryFlags.NoDuplicateAnyHitInvocation) },
            };
        }

        /// <summary>Uploads and builds queued entries, at most about maxBytes of vertex/index data per call (always at least one); returns how many.</summary>
        public int BuildPending(long maxBytes = long.MaxValue)
        {
            if (pending.Count == 0) return 0;
            var batch = new List<RayBlas>();
            ulong upBytes = 0, scratchBytes = 0;
            foreach (var b in pending)
            {
                ulong bytes = RayAccel.Align((ulong)b.vertexBytes.Length, 256) + RayAccel.Align((ulong)b.indexBytes.Length, 256);
                if ((batch.Count > 0) && ((long)(upBytes + bytes) > maxBytes)) break;
                batch.Add(b);
                upBytes += bytes;
                scratchBytes += b.scratchSize;
            }
            pending.RemoveRange(0, batch.Count);

            using var upload = ray.CreateBuffer(upBytes, HeapType.Upload);
            using var scratch = ray.CreateBuffer(scratchBytes, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            var srcOffsets = new ulong[batch.Count * 2];
            unsafe
            {
                byte* p;
                upload.Map(0, null, &p).CheckError();
                ulong o = 0;
                for (int i = 0; i < batch.Count; i++)
                {
                    var b = batch[i];
                    srcOffsets[i * 2] = o;
                    fixed (byte* s = b.vertexBytes) Buffer.MemoryCopy(s, p + o, b.vertexBytes.Length, (long)b.vb.Size < b.vertexBytes.Length ? (long)b.vb.Size : b.vertexBytes.Length);
                    o += RayAccel.Align((ulong)b.vertexBytes.Length, 256);
                    srcOffsets[i * 2 + 1] = o;
                    fixed (byte* s = b.indexBytes) Buffer.MemoryCopy(s, p + o, b.indexBytes.Length, b.indexBytes.Length);
                    o += RayAccel.Align((ulong)b.indexBytes.Length, 256);
                }
                upload.Unmap(0);
            }

            ray.ExecuteAndWait(cl =>
            {
                var chunks = new HashSet<ID3D12Resource>();
                for (int i = 0; i < batch.Count; i++)
                {
                    var b = batch[i];
                    ulong vlen = Math.Min((ulong)b.vertexBytes.Length, b.vb.Size);
                    cl.CopyBufferRegion(b.vb.Chunk.Resource, b.vb.Offset, upload, srcOffsets[i * 2], vlen);
                    cl.CopyBufferRegion(b.ib.Chunk.Resource, b.ib.Offset, upload, srcOffsets[i * 2 + 1], (ulong)b.indexBytes.Length);
                    chunks.Add(b.vb.Chunk.Resource);
                    chunks.Add(b.ib.Chunk.Resource);
                }
                //the copies promoted the pooled buffers to CopyDest; the builds read them as shader resources
                foreach (var c in chunks) cl.ResourceBarrierTransition(c, ResourceStates.CopyDest, ResourceStates.NonPixelShaderResource);
                ulong so = 0;
                foreach (var b in batch)
                {
                    var desc = new BuildRaytracingAccelerationStructureDescription
                    {
                        DestinationAccelerationStructureData = b.accel.Gpu,
                        Inputs = BlasInputs(b, b.vb.Gpu, b.ib.Gpu),
                        ScratchAccelerationStructureData = scratch.GPUVirtualAddress + so,
                    };
                    cl.BuildRaytracingAccelerationStructure(desc);
                    so += b.scratchSize;
                }
                foreach (var c in accel.Chunks) cl.ResourceBarrierUnorderedAccessView(c.Resource);
            });
            foreach (var b in batch)
            {
                b.Built = true;
                b.vertexBytes = null;
                b.indexBytes = null;
            }
            return batch.Count;
        }

        /// <summary>Frees every entry keep() says no to (waits for the GPU first: a frame in flight may still use them).</summary>
        public void Evict(Func<DrawableGeometry, bool> keep)
        {
            var drop = new List<RayBlas>();
            foreach (var kv in map)
            {
                if (!keep(kv.Key)) drop.Add(kv.Value);
            }
            unusable.RemoveWhere(g => !keep(g));
            if (drop.Count == 0) return;
            ray.WaitIdle();
            foreach (var b in drop)
            {
                map.Remove(b.Geometry);
                byIndex.Remove(b.GeometryIndex);
                pending.Remove(b);
                freeIndices.Push(b.GeometryIndex);
                data.Free(b.vb);
                data.Free(b.ib);
                accel.Free(b.accel);
                b.Built = false;
            }
        }

        public void Dispose()
        {
            if (ray?.Device != null) { try { ray.WaitIdle(); } catch { } }
            map.Clear();
            byIndex.Clear();
            pending.Clear();
            unusable.Clear();
            data.Dispose();
            accel.Dispose();
        }
    }

    /// <summary>One entity's geometry in the TLAS.</summary>
    public struct RayInstance
    {
        public Matrix3x4 World;
        public uint GeometryIndex;
        public uint MaterialIndex;
        public uint Mask;
        /// <summary>False for alpha-tested/blended materials: the ray shaders see these as candidates and decide.</summary>
        public bool Opaque;
    }

    /// <summary>
    /// The top-level structure over the instances. InstanceID = the instance's index in the list given to Build (instances
    /// whose BLAS is missing or not built yet are left out, so CommittedInstanceIndex is not that index; use the ID).
    /// Build writes the instance descriptions into an upload buffer the GPU reads when the list runs: the caller lets that
    /// list finish (ExecuteAndWait) before the next Build.
    /// </summary>
    public class RayTlas : IDisposable
    {
        public ID3D12Resource Resource;
        public int InstanceCount;

        private readonly RayDevice ray;
        private ID3D12Resource instances;
        private ID3D12Resource scratch;
        private ulong instancesCapacity, resultCapacity, scratchCapacity;

        public RayTlas(RayDevice ray)
        {
            this.ray = ray;
        }

        public void Build(ID3D12GraphicsCommandList4 cl, IReadOnlyList<RayInstance> inst, RayBlasCache blas)
        {
            var descs = new List<RaytracingInstanceDescription>(inst.Count);
            for (int i = 0; i < inst.Count; i++)
            {
                var it = inst[i];
                var b = blas.ByIndex(it.GeometryIndex);
                if ((b == null) || !b.Built) continue;
                descs.Add(new RaytracingInstanceDescription
                {
                    Transform = it.World,
                    InstanceID = (Vortice.UInt24)(uint)i,
                    InstanceMask = (byte)(it.Mask & 0xFF),
                    InstanceContributionToHitGroupIndex = (Vortice.UInt24)0u,
                    Flags = it.Opaque ? RaytracingInstanceFlags.ForceOpaque : RaytracingInstanceFlags.ForceNonOpaque,
                    AccelerationStructure = b.BlasAddress,
                });
            }
            InstanceCount = descs.Count;

            ulong need = (ulong)Math.Max(descs.Count, 1) * 64;
            if (need > instancesCapacity)
            {
                instances?.Dispose();
                instancesCapacity = Math.Max(need, instancesCapacity * 2);
                instances = ray.CreateBuffer(instancesCapacity, HeapType.Upload);
            }
            unsafe
            {
                byte* p;
                instances.Map(0, null, &p).CheckError();
                for (int i = 0; i < descs.Count; i++) Unsafe.Write(p + i * 64, descs[i]);
                instances.Unmap(0);
            }

            var inputs = new BuildRaytracingAccelerationStructureInputs
            {
                Type = RaytracingAccelerationStructureType.TopLevel,
                Flags = RaytracingAccelerationStructureBuildFlags.PreferFastTrace,
                Layout = ElementsLayout.Array,
                DescriptorsCount = (uint)descs.Count,
                InstanceDescriptions = (descs.Count > 0) ? instances.GPUVirtualAddress : 0,
            };
            var pre = ray.Device.GetRaytracingAccelerationStructurePrebuildInfo(inputs);
            ulong res = RayAccel.Align(Math.Max(pre.ResultDataMaxSizeInBytes, 256), 256);
            if (res > resultCapacity)
            {
                Resource?.Dispose();
                resultCapacity = Math.Max(res, resultCapacity * 2);
                Resource = ray.CreateBuffer(resultCapacity, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.RaytracingAccelerationStructure);
            }
            ulong scr = RayAccel.Align(Math.Max(pre.ScratchDataSizeInBytes, 256), 256);
            if (scr > scratchCapacity)
            {
                scratch?.Dispose();
                scratchCapacity = Math.Max(scr, scratchCapacity * 2);
                scratch = ray.CreateBuffer(scratchCapacity, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            }
            cl.BuildRaytracingAccelerationStructure(new BuildRaytracingAccelerationStructureDescription
            {
                DestinationAccelerationStructureData = Resource.GPUVirtualAddress,
                Inputs = inputs,
                ScratchAccelerationStructureData = scratch.GPUVirtualAddress,
            });
            cl.ResourceBarrierUnorderedAccessView(Resource);
        }

        public long Bytes => (long)(instancesCapacity + resultCapacity + scratchCapacity);

        public void Dispose()
        {
            if (ray?.Device != null) { try { ray.WaitIdle(); } catch { } }
            instances?.Dispose(); instances = null;
            scratch?.Dispose(); scratch = null;
            Resource?.Dispose(); Resource = null;
            instancesCapacity = resultCapacity = scratchCapacity = 0;
        }
    }
}
