using System;
using System.Runtime.InteropServices;
using System.Threading;
using Vortice.Direct3D12;
using Vortice.DXGI;
using ID3D11Device = Vortice.Direct3D11.ID3D11Device;
using ID3D11Device1 = Vortice.Direct3D11.ID3D11Device1;
using ID3D11Device5 = Vortice.Direct3D11.ID3D11Device5;
using ID3D11DeviceContext = Vortice.Direct3D11.ID3D11DeviceContext;
using ID3D11DeviceContext4 = Vortice.Direct3D11.ID3D11DeviceContext4;
using ID3D11Fence = Vortice.Direct3D11.ID3D11Fence;
using ID3D11ShaderResourceView = Vortice.Direct3D11.ID3D11ShaderResourceView;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// The Ray image handed from D3D12 to the viewer's D3D11 device: one shared R8G8B8A8_UNorm texture (D3D12 writes it as a UAV,
    /// D3D11 reads it through D3D11SRV) and one shared fence (D3D12 signals after writing, the D3D11 context waits on the GPU).
    /// The constructor throws when the texture or the fence can't be shared; RayRenderer turns that into Supported = false.
    /// </summary>
    public class RayOutput : IDisposable
    {
        /// <summary>Live shared textures, counting both sides (2 per RayOutput); for the leak test.</summary>
        public static int LiveResources => liveResources;
        private static int liveResources;

        public ID3D12Resource Target12;
        public int TargetUav = -1; //descriptor index of Target12's UAV (RWTex2D[])
        public ID3D11Texture2D D3D11Texture;
        public ID3D11ShaderResourceView D3D11SRV;
        public int Width, Height;

        private readonly RayDevice ray;
        private readonly ID3D11Device d3d11;
        private ID3D12Fence fence12;
        private ID3D11Fence fence11;
        private ulong fenceValue;

        public RayOutput(RayDevice ray, ID3D11Device d3d11, int w, int h)
        {
            this.ray = ray;
            this.d3d11 = d3d11;
            try
            {
                fence12 = ray.Device.CreateFence(0, FenceFlags.Shared);
                IntPtr fh = ray.Device.CreateSharedHandle(fence12, null, null);
                try
                {
                    using var dev5 = d3d11.QueryInterface<ID3D11Device5>();
                    fence11 = dev5.OpenSharedFence<ID3D11Fence>(fh);
                }
                finally { CloseHandle(fh); }
                Create(w, h);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Resize(int w, int h)
        {
            if ((w == Width) && (h == Height)) return;
            ray.WaitIdle(); //nothing in flight may still write the old texture
            ReleaseTexture();
            Create(w, h);
        }

        private void Create(int w, int h)
        {
            Width = Math.Max(w, 1);
            Height = Math.Max(h, 1);
            var desc = ResourceDescription.Texture2D(Format.R8G8B8A8_UNorm, (uint)Width, (uint)Height, 1, 1, 1, 0, ResourceFlags.AllowUnorderedAccess | ResourceFlags.AllowRenderTarget | ResourceFlags.AllowSimultaneousAccess);
            //D3D11 opens a D3D12 texture only with RenderTarget, and with UAV only together with SimultaneousAccess (probed on the
            //RTX 5080 / Windows 10 runtime); SimultaneousAccess also means no state barriers: every write decays to Common at the
            //end of the command list, where the D3D11 side reads it after the shared fence
            Target12 = ray.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.Shared, desc, ResourceStates.Common);
            Interlocked.Increment(ref liveResources);
            TargetUav = ray.AllocateDescriptor();
            ray.Device.CreateUnorderedAccessView(Target12, null, new UnorderedAccessViewDescription
            {
                Format = Format.R8G8B8A8_UNorm,
                ViewDimension = UnorderedAccessViewDimension.Texture2D,
            }, ray.Cpu(TargetUav));

            IntPtr th = ray.Device.CreateSharedHandle(Target12, null, null);
            try
            {
                using var dev1 = d3d11.QueryInterface<ID3D11Device1>();
                D3D11Texture = dev1.OpenSharedResource1<ID3D11Texture2D>(th);
                Interlocked.Increment(ref liveResources);
            }
            finally { CloseHandle(th); }
            D3D11SRV = d3d11.CreateShaderResourceView(D3D11Texture);
        }

        /// <summary>Fills the whole texture with one colour on the D3D12 queue (waits for it).</summary>
        public void Fill(float r, float g, float b, float a)
        {
            Run(0, new[] { r, g, b, a }, null);
        }

        /// <summary>The placeholder picture while there is no scene: a sky gradient from top to bottom colour.</summary>
        public void FillGradient(float[] top, float[] bottom)
        {
            Run(1, top, bottom);
        }

        private void Run(uint pass, float[] c0, float[] c1)
        {
            var pso = ray.LoadCompute("RayFillCS");
            ray.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(pso);
                cl.SetComputeRoot32BitConstant(0, (uint)TargetUav, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)Width, 5);
                cl.SetComputeRoot32BitConstant(0, (uint)Height, 6);
                cl.SetComputeRoot32BitConstant(0, pass, 7);
                for (uint i = 0; i < 4; i++)
                {
                    cl.SetComputeRoot32BitConstant(0, BitConverter.SingleToUInt32Bits(c0[i]), 8 + i);
                    if (c1 != null) cl.SetComputeRoot32BitConstant(0, BitConverter.SingleToUInt32Bits(c1[i]), 12 + i);
                }
                cl.Dispatch((uint)((Width + 7) / 8), (uint)((Height + 7) / 8), 1);
            });
        }

        /// <summary>Signals the shared fence on the D3D12 queue after everything sent so far.</summary>
        public void SignalFrom12()
        {
            fenceValue++;
            ray.Queue.Signal(fence12, fenceValue);
        }

        /// <summary>Makes the D3D11 context wait (on the GPU) for the last SignalFrom12 before it reads the texture.</summary>
        public void WaitIn11(ID3D11DeviceContext ctx)
        {
            using var ctx4 = ctx.QueryInterface<ID3D11DeviceContext4>();
            ctx4.Wait(fence11, fenceValue);
        }

        private void ReleaseTexture()
        {
            D3D11SRV?.Dispose(); D3D11SRV = null;
            if (D3D11Texture != null) { D3D11Texture.Dispose(); D3D11Texture = null; Interlocked.Decrement(ref liveResources); }
            ray.FreeDescriptor(TargetUav); TargetUav = -1;
            if (Target12 != null) { Target12.Dispose(); Target12 = null; Interlocked.Decrement(ref liveResources); }
        }

        public void Dispose()
        {
            if (ray?.Device != null) { try { ray.WaitIdle(); } catch { } }
            ReleaseTexture();
            fence11?.Dispose(); fence11 = null;
            fence12?.Dispose(); fence12 = null;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
