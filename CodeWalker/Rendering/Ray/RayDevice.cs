using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using ID3D11Device = Vortice.Direct3D11.ID3D11Device;
using Vortice.DXGI;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// The «Ray» mode's Direct3D 12 device: on the same adapter as the viewer's D3D11 device, with a direct queue,
    /// one shader-visible bindless descriptor heap and the shared root signature of the Ray shaders (RayCommon.hlsli).
    /// Shader Model 6.5 (Windows 10's in-box runtime has no 6.6): bindless through unbounded descriptor tables, which needs
    /// Resource Binding Tier 3. Create never throws: without DXR 1.1 / SM 6.5 / Tier 3 it returns Supported = false and a Reason
    /// (in Russian, for the UI).
    /// </summary>
    public class RayDevice : IDisposable
    {
        public const int DescriptorCount = 1 << 16;

        public ID3D12Device5 Device;
        public ID3D12CommandQueue Queue;
        public ID3D12RootSignature RootSignature;
        public ID3D12DescriptorHeap Descriptors; //CBV/SRV/UAV, shader visible
        public bool Supported;
        public string Reason;
        public ulong AdapterLuid;

        private ID3D12CommandAllocator allocator;
        private ID3D12GraphicsCommandList4 list;
        private ID3D12Fence fence;
        private ulong fenceValue;
        private AutoResetEvent fenceEvent;
        private uint descriptorSize;
        private int nextDescriptor;
        private readonly Stack<int> freeDescriptors = new Stack<int>();
        private readonly Dictionary<string, ID3D12PipelineState> pipelines = new Dictionary<string, ID3D12PipelineState>();
        private readonly object sync = new object();

        public static RayDevice Create(ID3D11Device d3d11, bool forceUnsupported = false)
        {
            var r = new RayDevice();
            try
            {
                if (forceUnsupported)
                {
                    r.Reason = "Трассировка лучей отключена в настройках";
                    return r;
                }
                using var dxgi = d3d11.QueryInterface<IDXGIDevice>();
                using var adapter = dxgi.GetAdapter();
                var l = adapter.Description.Luid;
                r.AdapterLuid = ((ulong)(uint)l.HighPart << 32) | l.LowPart;

                if (D3D12.D3D12CreateDevice(adapter, FeatureLevel.Level_12_0, out ID3D12Device5 dev).Failure || dev == null)
                {
                    r.Reason = "Видеокарта не поддерживает Direct3D 12";
                    return r;
                }
                r.Device = dev;

                var o5 = new FeatureDataD3D12Options5();
                if (!dev.CheckFeatureSupport(Vortice.Direct3D12.Feature.Options5, ref o5) || o5.RaytracingTier < RaytracingTier.Tier1_1)
                {
                    r.Reason = "Видеокарта или драйвер без DXR 1.1 (аппаратной трассировки лучей)";
                    return r;
                }
                var sm = new FeatureDataShaderModel { HighestShaderModel = ShaderModel.Model6_5 };
                if (!dev.CheckFeatureSupport(Vortice.Direct3D12.Feature.ShaderModel, ref sm) || sm.HighestShaderModel < ShaderModel.Model6_5)
                {
                    r.Reason = "Драйвер без Shader Model 6.5";
                    return r;
                }
                var o = new FeatureDataD3D12Options();
                if (!dev.CheckFeatureSupport(Vortice.Direct3D12.Feature.Options, ref o) || o.ResourceBindingTier < ResourceBindingTier.Tier3)
                {
                    r.Reason = "Видеокарта без Resource Binding Tier 3";
                    return r;
                }

                r.Queue = dev.CreateCommandQueue(new CommandQueueDescription(CommandListType.Direct));
                r.allocator = dev.CreateCommandAllocator(CommandListType.Direct);
                r.list = dev.CreateCommandList<ID3D12GraphicsCommandList4>(0, CommandListType.Direct, r.allocator, null);
                r.list.Close();
                r.fence = dev.CreateFence(0);
                r.fenceEvent = new AutoResetEvent(false);
                r.Descriptors = dev.CreateDescriptorHeap(new DescriptorHeapDescription(DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, DescriptorCount, DescriptorHeapFlags.ShaderVisible));
                r.descriptorSize = dev.GetDescriptorHandleIncrementSize(DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);
                r.RootSignature = dev.CreateRootSignature(0, ReadShader("RayClearCS")); //every Ray shader carries the same RAY_RS
                r.Supported = true;
            }
            catch (Exception ex)
            {
                r.Supported = false;
                r.Reason = "Не удалось создать устройство D3D12: " + ex.Message;
            }
            return r;
        }

        public static byte[] ReadShader(string name)
        {
            return File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shaders", name + ".cso"));
        }

        /// <summary>The compute pipeline of Shaders/name.cso (cached).</summary>
        public ID3D12PipelineState LoadCompute(string name)
        {
            lock (sync)
            {
                if (pipelines.TryGetValue(name, out var p)) return p;
                p = Device.CreateComputePipelineState(new ComputePipelineStateDescription { RootSignature = RootSignature, ComputeShader = ReadShader(name) });
                pipelines[name] = p;
                return p;
            }
        }

        /// <summary>Records a command list (descriptor heap and root signature already set), runs it and waits for the GPU.</summary>
        public void ExecuteAndWait(Action<ID3D12GraphicsCommandList4> record)
        {
            lock (sync)
            {
                allocator.Reset();
                list.Reset(allocator, null);
                list.SetDescriptorHeaps(Descriptors);
                list.SetComputeRootSignature(RootSignature);
                var start = Descriptors.GetGPUDescriptorHandleForHeapStart();
                for (uint i = 3; i <= 6; i++) list.SetComputeRootDescriptorTable(i, start); //the bindless tables all alias the heap
                record(list);
                list.Close();
                Queue.ExecuteCommandList(list);
                WaitIdle();
            }
        }

        public void WaitIdle()
        {
            fenceValue++;
            Queue.Signal(fence, fenceValue);
            if (fence.CompletedValue < fenceValue)
            {
                fence.SetEventOnCompletion(fenceValue, fenceEvent.SafeWaitHandle.DangerousGetHandle());
                fenceEvent.WaitOne();
            }
        }

        //---------------------------------------------------------------- resources

        public ID3D12Resource CreateBuffer(ulong bytes, HeapType heap = HeapType.Default, ResourceFlags flags = ResourceFlags.None, ResourceStates state = ResourceStates.Common)
        {
            if (heap == HeapType.Upload) state = ResourceStates.GenericRead;
            if (heap == HeapType.Readback) state = ResourceStates.CopyDest;
            return Device.CreateCommittedResource(new HeapProperties(heap), HeapFlags.None, ResourceDescription.Buffer(Math.Max(bytes, 4), flags), state);
        }

        /// <summary>Copies a default-heap buffer into a readback buffer and returns its bytes (waits for the GPU).</summary>
        public byte[] ReadBack(ID3D12Resource buffer, ulong bytes, ResourceStates currentState)
        {
            using var rb = CreateBuffer(bytes, HeapType.Readback);
            ExecuteAndWait(cl =>
            {
                if (currentState != ResourceStates.CopySource) cl.ResourceBarrierTransition(buffer, currentState, ResourceStates.CopySource);
                cl.CopyBufferRegion(rb, 0, buffer, 0, bytes);
                if (currentState != ResourceStates.CopySource) cl.ResourceBarrierTransition(buffer, ResourceStates.CopySource, currentState);
            });
            var result = new byte[bytes];
            unsafe
            {
                void* p;
                rb.Map(0, null, &p).CheckError();
                fixed (byte* d = result) Buffer.MemoryCopy(p, d, (long)bytes, (long)bytes);
                rb.Unmap(0);
            }
            return result;
        }

        /// <summary>A buffer in an upload heap filled with data (for CPU → GPU copies and small constant data).</summary>
        public unsafe ID3D12Resource CreateUpload<T>(T[] data) where T : unmanaged
        {
            ulong bytes = (ulong)(data.Length * sizeof(T));
            var r = CreateBuffer(bytes, HeapType.Upload);
            void* p;
            r.Map(0, null, &p).CheckError();
            fixed (T* s = data) Buffer.MemoryCopy(s, p, (long)bytes, (long)bytes);
            r.Unmap(0, null);
            return r;
        }

        //---------------------------------------------------------------- descriptors (bindless)

        public int AllocateDescriptor()
        {
            lock (sync)
            {
                if (freeDescriptors.Count > 0) return freeDescriptors.Pop();
                if (nextDescriptor >= DescriptorCount) throw new InvalidOperationException("Ray: descriptor heap full");
                return nextDescriptor++;
            }
        }

        public void FreeDescriptor(int index)
        {
            if (index < 0) return;
            lock (sync) freeDescriptors.Push(index);
        }

        public CpuDescriptorHandle Cpu(int index)
        {
            return Descriptors.GetCPUDescriptorHandleForHeapStart() + index * (int)descriptorSize;
        }

        public int CreateStructuredUav(ID3D12Resource buffer, int count, int stride)
        {
            int i = AllocateDescriptor();
            Device.CreateUnorderedAccessView(buffer, null, new UnorderedAccessViewDescription
            {
                Format = Format.Unknown,
                ViewDimension = UnorderedAccessViewDimension.Buffer,
                Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)count, StructureByteStride = (uint)stride },
            }, Cpu(i));
            return i;
        }

        public int CreateStructuredSrv(ID3D12Resource buffer, int count, int stride)
        {
            int i = AllocateDescriptor();
            Device.CreateShaderResourceView(buffer, new ShaderResourceViewDescription
            {
                Format = Format.Unknown,
                ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Buffer,
                Shader4ComponentMapping = ShaderComponentMapping.Default,
                Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)count, StructureByteStride = (uint)stride },
            }, Cpu(i));
            return i;
        }

        public int CreateRawUav(ID3D12Resource buffer, ulong bytes)
        {
            int i = AllocateDescriptor();
            Device.CreateUnorderedAccessView(buffer, null, new UnorderedAccessViewDescription
            {
                Format = Format.R32_Typeless,
                ViewDimension = UnorderedAccessViewDimension.Buffer,
                Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)((bytes + 3) / 4), Flags = BufferUnorderedAccessViewFlags.Raw },
            }, Cpu(i));
            return i;
        }

        public int CreateRawSrv(ID3D12Resource buffer, ulong bytes)
        {
            int i = AllocateDescriptor();
            Device.CreateShaderResourceView(buffer, new ShaderResourceViewDescription
            {
                Format = Format.R32_Typeless,
                ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Buffer,
                Shader4ComponentMapping = ShaderComponentMapping.Default,
                Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)((bytes + 3) / 4), Flags = BufferShaderResourceViewFlags.Raw },
            }, Cpu(i));
            return i;
        }

        public void Dispose()
        {
            if (Device != null && Queue != null && fence != null)
            {
                try { WaitIdle(); } catch { }
            }
            foreach (var p in pipelines.Values) p.Dispose();
            pipelines.Clear();
            RootSignature?.Dispose(); RootSignature = null;
            Descriptors?.Dispose(); Descriptors = null;
            list?.Dispose(); list = null;
            allocator?.Dispose(); allocator = null;
            fence?.Dispose(); fence = null;
            fenceEvent?.Dispose(); fenceEvent = null;
            Queue?.Dispose(); Queue = null;
            Device?.Dispose(); Device = null;
            Supported = false;
        }
    }
}
