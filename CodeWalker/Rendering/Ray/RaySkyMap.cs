using System.Numerics;
using CodeWalker.Mathematics;
using System;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// The sky (RaySky model, + moonlit sky + stars) baked on the GPU into a latitude–longitude HDR map, with a table for
    /// importance sampling. Map: texel (x, y) looks along Direction(x, y): φ = (x + ½)/Width·2π from +X towards +Y,
    /// θ = (y + ½)/Height·π from +Z (up). CDF buffer (floats): Width×Height per-row CDFs (each ends at 1), Height marginal
    /// row CDF, then the luminance integral over the sphere (pdf per solid angle of a direction = its luminance / integral).
    /// </summary>
    public class RaySkyMap : IDisposable
    {
        public const int Width = 512;
        public const int Height = 256;
        /// <summary>Star texture value 1 → this many cd/m².</summary>
        public const float StarScale = 0.02f;
        public const int CdfCount = Width * Height + Height + 1;

        public uint SkySRV => (uint)skySrv;
        public uint CdfSRV => (uint)cdfSrv;
        public ID3D12Resource Sky => sky;

        private readonly RayDevice ray;
        private ID3D12Resource sky, cdf;
        private int skySrv = -1, skyUav = -1, cdfSrv = -1, cdfUav = -1;
        private float[] last;

        public RaySkyMap(RayDevice ray)
        {
            this.ray = ray;
            var desc = ResourceDescription.Texture2D(Format.R32G32B32A32_Float, Width, Height, 1, 1, 1, 0, ResourceFlags.AllowUnorderedAccess);
            sky = ray.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.AllShaderResource);
            skySrv = ray.AllocateDescriptor();
            ray.Device.CreateShaderResourceView(sky, new ShaderResourceViewDescription
            {
                Format = Format.R32G32B32A32_Float,
                ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture2D,
                Shader4ComponentMapping = ShaderComponentMapping.Default,
                Texture2D = new Texture2DShaderResourceView { MipLevels = 1 },
            }, ray.Cpu(skySrv));
            skyUav = ray.AllocateDescriptor();
            ray.Device.CreateUnorderedAccessView(sky, null, new UnorderedAccessViewDescription
            {
                Format = Format.R32G32B32A32_Float,
                ViewDimension = UnorderedAccessViewDimension.Texture2D,
            }, ray.Cpu(skyUav));
            ulong bytes = (ulong)CdfCount * 4;
            cdf = ray.CreateBuffer(bytes, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            cdfSrv = ray.CreateRawSrv(cdf, bytes);
            cdfUav = ray.CreateRawUav(cdf, bytes);
        }

        public static Vector3 Direction(int x, int y)
        {
            double phi = (x + 0.5) / Width * 2 * Math.PI;
            double theta = (y + 0.5) / Height * Math.PI;
            return new Vector3((float)(Math.Sin(theta) * Math.Cos(phi)), (float)(Math.Sin(theta) * Math.Sin(phi)), (float)Math.Cos(theta));
        }

        /// <summary>Bakes the sky; false (nothing done) when the inputs are the same as last time. starTex: bindless index or uint.MaxValue.</summary>
        public bool Update(Vector3 sunDir, Vector3 moonDir, float moonPhase, float turbidity, float cloudiness, uint starTex)
        {
            var key = new[] { sunDir.X, sunDir.Y, sunDir.Z, moonDir.X, moonDir.Y, moonDir.Z, moonPhase, turbidity, cloudiness, starTex };
            if (last != null)
            {
                bool same = true;
                for (int i = 0; i < key.Length; i++) if (last[i] != key[i]) { same = false; break; }
                if (same) return false;
            }
            last = key;
            Bake(sunDir, moonDir, moonPhase, turbidity, cloudiness, starTex, null);
            return true;
        }

        /// <summary>A sky of one radiance everywhere, no sun or moon in it (tests: the furnace).</summary>
        public void FillUniform(Vector3 radiance)
        {
            last = null;
            Bake(Vector3.UnitZ, -Vector3.UnitZ, 0, RaySky.DefaultTurbidity, 0, uint.MaxValue, radiance);
        }

        /// <summary>Puts the map and its table into the frame constants.</summary>
        public void Bind(ref RayFrameConstants fc)
        {
            fc.SkySrv = SkySRV;
            fc.CdfSrv = CdfSRV;
        }

        private void Bake(Vector3 sunDir, Vector3 moonDir, float moonPhase, float turbidity, float cloudiness, uint starTex, Vector3? uniform)
        {
            var cs = ray.LoadCompute("RaySkyCS");
            float moonScale = RaySky.MoonRatio * RaySky.MoonPhaseFunction(moonPhase);
            ray.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(cs);
                cl.ResourceBarrierTransition(sky, ResourceStates.AllShaderResource, ResourceStates.UnorderedAccess);
                cl.SetComputeRoot32BitConstant(0, (uint)skyUav, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)cdfUav, 1);
                cl.SetComputeRoot32BitConstant(0, starTex, 2);
                cl.SetComputeRoot32BitConstant(0, (uint)Width, 5);
                cl.SetComputeRoot32BitConstant(0, (uint)Height, 6);
                uint F(float f) => BitConverter.SingleToUInt32Bits(f);
                cl.SetComputeRoot32BitConstant(0, F(sunDir.X), 8);
                cl.SetComputeRoot32BitConstant(0, F(sunDir.Y), 9);
                cl.SetComputeRoot32BitConstant(0, F(sunDir.Z), 10);
                cl.SetComputeRoot32BitConstant(0, F(turbidity), 11);
                cl.SetComputeRoot32BitConstant(0, F(moonDir.X), 12);
                cl.SetComputeRoot32BitConstant(0, F(moonDir.Y), 13);
                cl.SetComputeRoot32BitConstant(0, F(moonDir.Z), 14);
                cl.SetComputeRoot32BitConstant(0, F(cloudiness), 15);
                cl.SetComputeRoot32BitConstant(0, F(moonScale), 16);
                cl.SetComputeRoot32BitConstant(0, F(StarScale), 17);
                cl.SetComputeRoot32BitConstant(0, uniform.HasValue ? 1u : 0u, 18);
                var u = uniform ?? Vector3.Zero;
                cl.SetComputeRoot32BitConstant(0, F(u.X), 20);
                cl.SetComputeRoot32BitConstant(0, F(u.Y), 21);
                cl.SetComputeRoot32BitConstant(0, F(u.Z), 22);

                cl.SetComputeRoot32BitConstant(0, 0u, 7);
                cl.SetComputeRoot32BitConstant(0, (uint)(Width * Height), 4);
                cl.Dispatch((uint)(Width * Height + 63) / 64, 1, 1);
                cl.ResourceBarrierUnorderedAccessView(cdf);
                cl.ResourceBarrierUnorderedAccessView(sky);

                cl.SetComputeRoot32BitConstant(0, 1u, 7);
                cl.SetComputeRoot32BitConstant(0, (uint)Height, 4);
                cl.Dispatch((uint)(Height + 63) / 64, 1, 1);
                cl.ResourceBarrierUnorderedAccessView(cdf);

                cl.SetComputeRoot32BitConstant(0, 2u, 7);
                cl.SetComputeRoot32BitConstant(0, 1u, 4);
                cl.Dispatch(1, 1, 1);
                cl.ResourceBarrierUnorderedAccessView(cdf);
                cl.ResourceBarrierTransition(sky, ResourceStates.UnorderedAccess, ResourceStates.AllShaderResource);
            });
        }

        /// <summary>The CDF buffer (tests).</summary>
        public float[] ReadCdf()
        {
            var b = ray.ReadBack(cdf, (ulong)CdfCount * 4, ResourceStates.UnorderedAccess);
            var f = new float[CdfCount];
            Buffer.BlockCopy(b, 0, f, 0, b.Length);
            return f;
        }

        public void Dispose()
        {
            ray.FreeDescriptor(skySrv); ray.FreeDescriptor(skyUav); ray.FreeDescriptor(cdfSrv); ray.FreeDescriptor(cdfUav);
            skySrv = skyUav = cdfSrv = cdfUav = -1;
            sky?.Dispose(); sky = null;
            cdf?.Dispose(); cdf = null;
        }
    }
}
