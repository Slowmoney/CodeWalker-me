using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// GTA textures as D3D12 textures in RayDevice's bindless heap (Tex2D[] in the shaders), all mips that the data holds.
    /// Get returns the descriptor index at once and queues the upload; Flush uploads everything queued (before the frame that reads it).
    /// One UNORM view per texture: shaders linearise the colour ones themselves (RayMaterial.hlsli).
    /// A texture without usable data (none, unknown format, too short, BC with a size that isn't a multiple of 4) gets Grey.
    /// </summary>
    public class RayTextures : IDisposable
    {
        public const int BuiltInCount = 4;
        /// <summary>Upload staging per Flush batch.</summary>
        public const long UploadBatchBytes = 64L << 20;

        public uint Grey { get; private set; }
        public uint FlatNormal { get; private set; }
        public uint Black { get; private set; }
        public uint White { get; private set; }

        /// <summary>GPU bytes of all textures (as GetCopyableFootprints lays them out).</summary>
        public long Bytes { get; private set; }
        public int Count => entries.Count;
        public int PendingCount => pending.Count;

        private class Entry
        {
            public ID3D12Resource Resource;
            public int Descriptor;
            public byte[] Data;
            public int[] SrcOffsets, SrcRowPitch, SrcRows;
            public ResourceDescription Desc;
            public long GpuBytes;
        }

        private readonly RayDevice ray;
        private readonly object sync = new object();
        private readonly Dictionary<Texture, uint> byTexture = new Dictionary<Texture, uint>();
        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<Entry> pending = new List<Entry>();

        public RayTextures(RayDevice ray)
        {
            this.ray = ray;
            Grey = AddSolid(128, 128, 128, 255);
            FlatNormal = AddSolid(128, 128, 255, 255);
            Black = AddSolid(0, 0, 0, 255);
            White = AddSolid(255, 255, 255, 255);
        }

        private uint AddSolid(byte r, byte g, byte b, byte a)
        {
            var e = Create(Format.R8G8B8A8_UNorm, 1, 1, new[] { r, g, b, a }, new[] { 0 }, new[] { 4 }, new[] { 1 }, ShaderComponentMapping.Default);
            return (uint)e.Descriptor;
        }

        /// <summary>The bindless index of the texture (Grey when it can't be used). Same texture → same index.</summary>
        public uint Get(Texture t)
        {
            if (t == null) return Grey;
            lock (sync)
            {
                if (byTexture.TryGetValue(t, out var idx)) return idx;
                idx = Grey;
                try
                {
                    var e = FromTexture(t);
                    if (e != null) idx = (uint)e.Descriptor;
                }
                catch
                {
                    idx = Grey;
                }
                byTexture[t] = idx;
                return idx;
            }
        }

        private Entry FromTexture(Texture t)
        {
            var data = t.Data?.FullData;
            if (data == null || data.Length == 0) return null;
            var format = TextureFormats.GetDXGIFormat(t.Format);
            if (format == Format.Unknown) return null;
            int w = t.Width, h = t.Height;
            if (w <= 0 || h <= 0) return null;
            bool bc = IsBlockCompressed(format);
            if (bc && (((w & 3) != 0) || ((h & 3) != 0))) return null;

            var offsets = new List<int>();
            var pitches = new List<int>();
            var rows = new List<int>();
            int offset = 0;
            int levels = Math.Max(1, (int)t.Levels);
            for (int i = 0; i < levels; i++)
            {
                int mw = Math.Max(1, w >> i), mh = Math.Max(1, h >> i);
                TextureFormats.ComputePitch(format, mw, mh, out int rowPitch, out int slicePitch, 0);
                if (slicePitch <= 0 || offset + slicePitch > data.Length) break; //only the mips the data holds
                offsets.Add(offset);
                pitches.Add(rowPitch);
                rows.Add(bc ? Math.Max(1, (mh + 3) / 4) : mh);
                offset += slicePitch;
                if ((mw == 1) && (mh == 1)) break;
            }
            if (offsets.Count == 0) return null;

            uint mapping = ShaderComponentMapping.Default;
            if (format == Format.R8_UNorm) //L8: luminance
            {
                mapping = ShaderComponentMapping.Encode(ShaderComponentMappingSource.FromMemoryComponent0, ShaderComponentMappingSource.FromMemoryComponent0,
                    ShaderComponentMappingSource.FromMemoryComponent0, ShaderComponentMappingSource.ForceValue1);
            }
            return Create(format, w, h, data, offsets.ToArray(), pitches.ToArray(), rows.ToArray(), mapping);
        }

        private Entry Create(Format format, int w, int h, byte[] data, int[] offsets, int[] pitches, int[] rows, uint mapping)
        {
            var desc = ResourceDescription.Texture2D(format, (uint)w, (uint)h, 1, (ushort)offsets.Length);
            var res = ray.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.CopyDest);
            int d = ray.AllocateDescriptor();
            ray.Device.CreateShaderResourceView(res, new ShaderResourceViewDescription
            {
                Format = format,
                ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture2D,
                Shader4ComponentMapping = mapping,
                Texture2D = new Texture2DShaderResourceView { MostDetailedMip = 0, MipLevels = (uint)offsets.Length },
            }, ray.Cpu(d));
            ray.Device.GetCopyableFootprints(desc, 0, (uint)offsets.Length, 0, (PlacedSubresourceFootPrint[])null, null, null, out ulong total);
            var e = new Entry
            {
                Resource = res, Descriptor = d, Data = data, Desc = desc,
                SrcOffsets = offsets, SrcRowPitch = pitches, SrcRows = rows, GpuBytes = (long)total,
            };
            entries.Add(e);
            pending.Add(e);
            Bytes += e.GpuBytes;
            return e;
        }

        private static bool IsBlockCompressed(Format f)
        {
            switch (f)
            {
                case Format.BC1_UNorm:
                case Format.BC2_UNorm:
                case Format.BC3_UNorm:
                case Format.BC4_UNorm:
                case Format.BC5_UNorm:
                case Format.BC7_UNorm:
                    return true;
            }
            return false;
        }

        /// <summary>Uploads every queued texture (in batches of UploadBatchBytes) and waits for the GPU.</summary>
        public void Flush()
        {
            List<Entry> todo;
            lock (sync)
            {
                if (pending.Count == 0) return;
                todo = new List<Entry>(pending);
                pending.Clear();
            }
            int start = 0;
            while (start < todo.Count)
            {
                long bytes = 0;
                int end = start;
                while (end < todo.Count && (end == start || bytes + todo[end].GpuBytes <= UploadBatchBytes))
                {
                    bytes += Align(todo[end].GpuBytes, 512);
                    end++;
                }
                UploadBatch(todo, start, end, bytes);
                start = end;
            }
        }

        private static long Align(long v, long a) => (v + a - 1) / a * a;

        private unsafe void UploadBatch(List<Entry> todo, int start, int end, long bytes)
        {
            using var upload = ray.CreateBuffer((ulong)bytes, HeapType.Upload);
            byte* mapped;
            void* p;
            upload.Map(0, null, &p).CheckError();
            mapped = (byte*)p;
            var copies = new List<(Entry e, PlacedSubresourceFootPrint[] fp)>();
            long baseOffset = 0;
            for (int k = start; k < end; k++)
            {
                var e = todo[k];
                int n = e.SrcOffsets.Length;
                var fp = new PlacedSubresourceFootPrint[n];
                var numRows = new uint[n];
                var rowSize = new ulong[n];
                fixed (PlacedSubresourceFootPrint* pf = fp)
                fixed (uint* pr = numRows)
                fixed (ulong* ps = rowSize)
                {
                    ray.Device.GetCopyableFootprints(e.Desc, 0, (uint)n, (ulong)baseOffset, pf, pr, ps, out ulong _);
                }
                for (int m = 0; m < n; m++)
                {
                    int srcPitch = e.SrcRowPitch[m];
                    int copy = (int)Math.Min((ulong)srcPitch, rowSize[m]);
                    int rowsToCopy = (int)Math.Min(numRows[m], (uint)e.SrcRows[m]);
                    fixed (byte* src = e.Data)
                    {
                        for (int r = 0; r < rowsToCopy; r++)
                        {
                            long so = e.SrcOffsets[m] + (long)r * srcPitch;
                            if (so + copy > e.Data.Length) break;
                            Buffer.MemoryCopy(src + so, mapped + (long)fp[m].Offset + (long)r * fp[m].Footprint.RowPitch, copy, copy);
                        }
                    }
                }
                copies.Add((e, fp));
                baseOffset += Align(e.GpuBytes, 512);
                e.Data = null; //the CPU copy belongs to the game file; drop our reference
            }
            upload.Unmap(0, null);

            ray.ExecuteAndWait(cl =>
            {
                foreach (var (e, fp) in copies)
                {
                    for (int m = 0; m < fp.Length; m++)
                    {
                        cl.CopyTextureRegion(new TextureCopyLocation(e.Resource, (uint)m), 0, 0, 0, new TextureCopyLocation(upload, fp[m]), null);
                    }
                    cl.ResourceBarrierTransition(e.Resource, ResourceStates.CopyDest, ResourceStates.AllShaderResource);
                }
            });
        }

        public void Dispose()
        {
            lock (sync)
            {
                foreach (var e in entries)
                {
                    e.Resource?.Dispose();
                    ray.FreeDescriptor(e.Descriptor);
                }
                entries.Clear();
                pending.Clear();
                byTexture.Clear();
                Bytes = 0;
            }
        }
    }
}
