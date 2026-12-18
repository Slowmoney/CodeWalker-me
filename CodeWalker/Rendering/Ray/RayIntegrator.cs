using SharpDX;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>Per-frame constants of the path tracer (RayFrame.hlsli, b1). Camera as a basis instead of a matrix.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct RayFrameConstants
    {
        public Vector3 CamPos; public float TanHalfFov;
        public Vector3 CamRight; public float Aspect;
        public Vector3 CamUp; public uint Width;
        public Vector3 CamForward; public uint Height;
        public Vector3 SunDir; public uint FrameIndex;
        public Vector3 SunIlluminance; public uint MaxBounces;
        public Vector3 MoonDir; public uint LightCount;
        public Vector3 MoonIlluminance; public float SkyScale;
        public uint AccumUav, InstSrv, MatSrv, SkySrv;
        public uint CdfSrv, LightSrv, OutputUav, ExposureUav;
        public float ExposureComp, ManualEV, SunRadius, EmissiveScale;
        public uint Flags, GridSrv, Pad1, Pad2;
        /// <summary>Not in the constant buffer: the TLAS bound as root SRV t0.</summary>
        public ulong TlasAddress;

        public const int GpuBytes = 192;
    }

    /// <summary>The accumulation target: R32G32B32A32_Float, rgb = radiance sum, a = passes.</summary>
    public class RayAccum : IDisposable
    {
        public ID3D12Resource Resource;
        public int Uav = -1;
        public int Width, Height;
        private readonly RayDevice ray;

        public RayAccum(RayDevice ray, int w, int h)
        {
            this.ray = ray;
            Width = Math.Max(1, w);
            Height = Math.Max(1, h);
            var desc = ResourceDescription.Texture2D(Format.R32G32B32A32_Float, (uint)Width, (uint)Height, 1, 1, 1, 0, ResourceFlags.AllowUnorderedAccess);
            Resource = ray.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.UnorderedAccess);
            Uav = ray.AllocateDescriptor();
            ray.Device.CreateUnorderedAccessView(Resource, null, new UnorderedAccessViewDescription
            {
                Format = Format.R32G32B32A32_Float,
                ViewDimension = UnorderedAccessViewDimension.Texture2D,
            }, ray.Cpu(Uav));
        }

        public void Dispose()
        {
            ray.FreeDescriptor(Uav);
            Uav = -1;
            Resource?.Dispose();
            Resource = null;
        }
    }

    /// <summary>
    /// Progressive path tracing into RayAccum (RayTraceCS), then exposure (EV100 from the log-average luminance, or manual) and
    /// the ACES film curve into the output (RayTonemapCS). Dispatch records into the caller's list; the caller runs it.
    /// </summary>
    public class RayIntegrator : IDisposable
    {
        public RayAccum Accum;
        public int Samples;
        public int Width => Accum.Width;
        public int Height => Accum.Height;

        private readonly RayDevice ray;
        private ID3D12Resource constants;
        private ID3D12Resource exposure;
        private int exposureUav = -1;
        private bool clear = true;
        private int exposureGroups;

        public RayIntegrator(RayDevice ray, int w, int h)
        {
            this.ray = ray;
            constants = ray.CreateBuffer(256 * 4, HeapType.Upload);
            Resize(w, h);
        }

        /// <summary>EV100 for an average scene luminance (cd/m²), the reflected-light meter: log2(L·100/12.5).</summary>
        public static float AutoExposureEV(float averageLuminance)
        {
            double l = Math.Max(averageLuminance, 1e-4);
            return (float)(Math.Log2(l * 100.0 / 12.5) + NightBias(l));
        }

        /// <summary>The eye at night: a dark scene stays dark (+½ EV per stop under 1 cd/m², at most +2.5) instead of being metered to mid grey.</summary>
        public static double NightBias(double averageLuminance)
        {
            return Math.Clamp(-Math.Log2(averageLuminance) * 0.5, 0, 2.5);
        }

        /// <summary>The film curve on a grey value (exposure applied), display-encoded (sRGB) — the CPU twin of RayTonemapCS.</summary>
        public static float Tonemap(float x)
        {
            //ACES matrices keep grey grey (rows sum to 1), so the fit alone decides
            double v = x;
            double a = v * (v + 0.0245786) - 0.000090537;
            double b = v * (0.983729 * v + 0.4329510) + 0.238081;
            double c = Math.Clamp(a / b, 0, 1);
            return (float)(c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055);
        }

        public void Resize(int w, int h)
        {
            w = Math.Max(1, w); h = Math.Max(1, h);
            if ((Accum != null) && (Accum.Width == w) && (Accum.Height == h)) return;
            Accum?.Dispose();
            Accum = new RayAccum(ray, w, h);
            exposureGroups = ((w + 15) / 16) * ((h + 15) / 16);
            ray.FreeDescriptor(exposureUav);
            exposure?.Dispose();
            ulong bytes = 16 + (ulong)exposureGroups * 8;
            exposure = ray.CreateBuffer(bytes, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            exposureUav = ray.CreateRawUav(exposure, bytes);
            Reset();
        }

        public void Reset()
        {
            clear = true;
            Samples = 0;
        }

        private unsafe ulong WriteConstants(RayFrameConstants c, int slot)
        {
            c.AccumUav = (uint)Accum.Uav;
            c.ExposureUav = (uint)exposureUav;
            c.Width = (uint)Accum.Width;
            c.Height = (uint)Accum.Height;
            byte* p;
            constants.Map(0, null, &p).CheckError();
            Unsafe.Write(p + slot * 256, c);
            constants.Unmap(0);
            return constants.GPUVirtualAddress + (ulong)(slot * 256);
        }

        /// <summary>Records `passes` path-tracing passes into the accumulation (the list must run before the next call: one constant slot).</summary>
        public void Dispatch(ID3D12GraphicsCommandList4 cl, RayFrameConstants c, int passes)
        {
            if (passes <= 0) return;
            c.FrameIndex = (uint)Samples + c.FrameIndex * 7919u;
            var cb = WriteConstants(c, 0);
            cl.SetPipelineState(ray.LoadCompute("RayTraceCS"));
            cl.SetComputeRootConstantBufferView(1, cb);
            cl.SetComputeRootShaderResourceView(2, c.TlasAddress);
            cl.SetComputeRoot32BitConstant(0, (uint)passes, 4);
            cl.SetComputeRoot32BitConstant(0, clear ? 1u : 0u, 7);
            cl.Dispatch((uint)(Accum.Width + 7) / 8, (uint)(Accum.Height + 7) / 8, 1);
            cl.ResourceBarrierUnorderedAccessView(Accum.Resource);
            clear = false;
            Samples += passes;
        }

        /// <summary>Records exposure + tonemap of the accumulation into the output texture (a UAV index in the bindless heap).</summary>
        public void Tonemap(ID3D12GraphicsCommandList4 cl, RayFrameConstants c, int outputUav)
        {
            c.OutputUav = (uint)outputUav;
            var cb = WriteConstants(c, 1);
            RecordExposure(cl, cb);
            cl.SetComputeRoot32BitConstant(0, 2u, 7);
            cl.Dispatch((uint)(Accum.Width + 15) / 16, (uint)(Accum.Height + 15) / 16, 1);
        }

        private void RecordExposure(ID3D12GraphicsCommandList4 cl, ulong cb)
        {
            cl.SetPipelineState(ray.LoadCompute("RayTonemapCS"));
            cl.SetComputeRootConstantBufferView(1, cb);
            cl.SetComputeRoot32BitConstant(0, 0u, 7);
            cl.Dispatch((uint)(Accum.Width + 15) / 16, (uint)(Accum.Height + 15) / 16, 1);
            cl.ResourceBarrierUnorderedAccessView(exposure);
            cl.SetComputeRoot32BitConstant(0, 1u, 7);
            cl.SetComputeRoot32BitConstant(0, (uint)exposureGroups, 4);
            cl.Dispatch(1, 1, 1);
            cl.ResourceBarrierUnorderedAccessView(exposure);
        }

        /// <summary>Runs the exposure passes now and returns the EV (tests, status).</summary>
        public float MeasureEV(RayFrameConstants c)
        {
            ray.ExecuteAndWait(cl => RecordExposure(cl, WriteConstants(c, 1)));
            var b = ray.ReadBack(exposure, 8, ResourceStates.UnorderedAccess);
            return BitConverter.ToSingle(b, 0);
        }

        /// <summary>The accumulation as floats (rgba per pixel, rows packed) — tests.</summary>
        public unsafe float[] ReadAccum()
        {
            var desc = Accum.Resource.Description;
            var fp = new PlacedSubresourceFootPrint[1];
            var rows = new uint[1];
            var rowSize = new ulong[1];
            ray.Device.GetCopyableFootprints(desc, 0, 1, 0, fp, rows, rowSize, out ulong total);
            using var rb = ray.CreateBuffer(total, HeapType.Readback);
            ray.ExecuteAndWait(cl =>
            {
                cl.ResourceBarrierTransition(Accum.Resource, ResourceStates.UnorderedAccess, ResourceStates.CopySource);
                cl.CopyTextureRegion(new TextureCopyLocation(rb, fp[0]), 0, 0, 0, new TextureCopyLocation(Accum.Resource, 0), null);
                cl.ResourceBarrierTransition(Accum.Resource, ResourceStates.CopySource, ResourceStates.UnorderedAccess);
            });
            var result = new float[Accum.Width * Accum.Height * 4];
            byte* p;
            rb.Map(0, null, &p).CheckError();
            fixed (float* d = result)
            {
                for (int y = 0; y < Accum.Height; y++)
                {
                    Buffer.MemoryCopy(p + (long)fp[0].Footprint.RowPitch * y, (byte*)d + (long)y * Accum.Width * 16, Accum.Width * 16, Accum.Width * 16);
                }
            }
            rb.Unmap(0);
            return result;
        }

        public void Dispose()
        {
            Accum?.Dispose();
            Accum = null;
            ray.FreeDescriptor(exposureUav);
            exposureUav = -1;
            exposure?.Dispose();
            exposure = null;
            constants?.Dispose();
            constants = null;
        }
    }
}
