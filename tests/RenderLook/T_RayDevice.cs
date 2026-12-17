using CodeWalker.Rendering.Ray;
using System;
using Vortice.Direct3D11;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayDevice()
        {
            Register("RayDevice", T_RayDevice);
        }

        static ID3D11Device rayD3D11;
        static RayDevice rayDevice;

        /// <summary>One D3D11 + D3D12 pair for all Ray tests (creating D3D12 devices over and over is slow).</summary>
        static RayDevice MakeRay()
        {
            if (rayDevice == null)
            {
                rayD3D11 = MakeDevice();
                rayDevice = RayDevice.Create(rayD3D11);
            }
            return rayDevice;
        }

        /// <summary>True (and prints SKIP) when this machine can't run Ray tests.</summary>
        static bool RaySkip(RayDevice r, string name)
        {
            if (r != null && r.Supported) return false;
            Console.WriteLine("SKIP " + name + " (" + (r?.Reason ?? "no device") + ")");
            return true;
        }

        static ulong D3D11AdapterLuid(ID3D11Device d)
        {
            using var dxgi = d.QueryInterface<IDXGIDevice>();
            using var adapter = dxgi.GetAdapter();
            var l = adapter.Description.Luid;
            return ((ulong)(uint)l.HighPart << 32) | l.LowPart;
        }

        /// <summary>Runs a Ray compute shader over a fresh float UAV buffer (descriptor in RC.Index0, RC.Count = count) and returns the buffer.</summary>
        static float[] RunTestCompute(RayDevice r, string shader, int count, int threadGroupSize)
        {
            using var buf = r.CreateBuffer((ulong)(count * 4), HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            int uav = r.CreateRawUav(buf, (ulong)(count * 4));
            var pso = r.LoadCompute(shader);
            r.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(pso);
                cl.SetComputeRoot32BitConstant(0, (uint)uav, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)count, 4);
                cl.Dispatch((uint)((count + threadGroupSize - 1) / threadGroupSize), 1, 1);
            });
            var bytes = r.ReadBack(buf, (ulong)(count * 4), ResourceStates.UnorderedAccess);
            r.FreeDescriptor(uav);
            var f = new float[count];
            Buffer.BlockCopy(bytes, 0, f, 0, count * 4);
            return f;
        }

        static void T_RayDevice()
        {
            var r = MakeRay();
            Check("ray-device-supported", r.Supported, r.Reason);
            if (RaySkip(r, "RayDevice")) return;
            Check("ray-device-same-adapter", r.AdapterLuid == D3D11AdapterLuid(rayD3D11), r.AdapterLuid.ToString("X") + " vs " + D3D11AdapterLuid(rayD3D11).ToString("X"));

            using (var off = RayDevice.Create(rayD3D11, forceUnsupported: true))
            {
                Check("ray-device-forced-off", !off.Supported && !string.IsNullOrEmpty(off.Reason), off.Reason);
            }

            //RayClearCS writes i * 0.5 into a 16-float UAV buffer (bindless, descriptor 0)
            var data = RunTestCompute(r, "RayClearCS", 16, 64);
            bool ok = data.Length == 16;
            for (int i = 0; ok && i < 16; i++) ok = Math.Abs(data[i] - i * 0.5f) < 1e-6f;
            Check("ray-device-compute", ok, string.Join(",", data));
        }
    }
}
