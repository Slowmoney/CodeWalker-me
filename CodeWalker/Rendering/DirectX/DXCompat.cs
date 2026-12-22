using System;
using Vortice.Direct3D11;
using Vortice.DXGI;
using VColor4 = Vortice.Mathematics.Color4;
using VViewport = Vortice.Mathematics.Viewport;

namespace CodeWalker
{
    //Glue between CodeWalker and Vortice.Direct3D11.
    //Vortice takes uint for slots, counts and offsets where CodeWalker computes ints, and its own colour/viewport types where
    //CodeWalker keeps its own (CodeWalker.Mathematics) ones. These overloads are only picked when the Vortice method itself does not fit
    //(an instance method always wins over an extension), so plain literals still go straight to Vortice.
    //Lives in the CodeWalker namespace so every CodeWalker.* namespace sees it without a using.
    //SharpDX had a ready-made binding (buffer + stride + offset) that CodeWalker keeps around per drawable; Vortice has none
    public struct VertexBufferBinding
    {
        public ID3D11Buffer Buffer;
        public int Stride;
        public int Offset;
        public VertexBufferBinding(ID3D11Buffer buffer, int stride, int offset) { Buffer = buffer; Stride = stride; Offset = offset; }
    }

    //SharpDX.DataStream.Create(byte[], ...): the array pinned while a D3D call reads it
    public sealed class PinnedArray : IDisposable
    {
        private System.Runtime.InteropServices.GCHandle handle;
        public IntPtr DataPointer { get; private set; }
        public static PinnedArray Create(Array data)
        {
            var p = new PinnedArray();
            p.handle = System.Runtime.InteropServices.GCHandle.Alloc(data, System.Runtime.InteropServices.GCHandleType.Pinned);
            p.DataPointer = p.handle.AddrOfPinnedObject();
            return p;
        }
        public void Dispose() { if (handle.IsAllocated) handle.Free(); DataPointer = IntPtr.Zero; }
    }

    //SharpDX.Utilities.Read / Write: copy structs to and from mapped GPU memory
    public static unsafe class PtrUtil
    {
        public static T Read<T>(IntPtr source) where T : struct { return System.Runtime.CompilerServices.Unsafe.Read<T>((void*)source); }
        public static IntPtr Write<T>(IntPtr destination, ref T data) where T : struct
        {
            System.Runtime.CompilerServices.Unsafe.Write((void*)destination, data);
            return destination + System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        }
        public static IntPtr Write<T>(IntPtr destination, T[] data, int offset, int count) where T : struct
        {
            var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<T>(data, offset, count));
            bytes.CopyTo(new Span<byte>((void*)destination, bytes.Length));
            return destination + bytes.Length;
        }
    }

    public static class DXCompat
    {
        public static VColor4 ToVortice(this CodeWalker.Mathematics.Color4 c) { return new VColor4(c.Red, c.Green, c.Blue, c.Alpha); }
        public static VColor4 ToVortice(this CodeWalker.Mathematics.Color c) { return new VColor4(c.R / 255.0f, c.G / 255.0f, c.B / 255.0f, c.A / 255.0f); }


        //---- shader stages ----

        public static void VSSetShaderResource(this ID3D11DeviceContext c, int slot, ID3D11ShaderResourceView v) { c.VSSetShaderResource((uint)slot, v); }
        public static void PSSetShaderResource(this ID3D11DeviceContext c, int slot, ID3D11ShaderResourceView v) { c.PSSetShaderResource((uint)slot, v); }
        public static void GSSetShaderResource(this ID3D11DeviceContext c, int slot, ID3D11ShaderResourceView v) { c.GSSetShaderResource((uint)slot, v); }
        public static void CSSetShaderResource(this ID3D11DeviceContext c, int slot, ID3D11ShaderResourceView v) { c.CSSetShaderResource((uint)slot, v); }
        public static void VSSetShaderResources(this ID3D11DeviceContext c, int slot, params ID3D11ShaderResourceView[] v) { c.VSSetShaderResources((uint)slot, v); }
        public static void PSSetShaderResources(this ID3D11DeviceContext c, int slot, params ID3D11ShaderResourceView[] v) { c.PSSetShaderResources((uint)slot, v); }
        public static void GSSetShaderResources(this ID3D11DeviceContext c, int slot, params ID3D11ShaderResourceView[] v) { c.GSSetShaderResources((uint)slot, v); }
        public static void CSSetShaderResources(this ID3D11DeviceContext c, int slot, params ID3D11ShaderResourceView[] v) { c.CSSetShaderResources((uint)slot, v); }

        public static void VSSetConstantBuffer(this ID3D11DeviceContext c, int slot, ID3D11Buffer b) { c.VSSetConstantBuffer((uint)slot, b); }
        public static void PSSetConstantBuffer(this ID3D11DeviceContext c, int slot, ID3D11Buffer b) { c.PSSetConstantBuffer((uint)slot, b); }
        public static void GSSetConstantBuffer(this ID3D11DeviceContext c, int slot, ID3D11Buffer b) { c.GSSetConstantBuffer((uint)slot, b); }
        public static void CSSetConstantBuffer(this ID3D11DeviceContext c, int slot, ID3D11Buffer b) { c.CSSetConstantBuffer((uint)slot, b); }
        public static void VSSetConstantBuffers(this ID3D11DeviceContext c, int slot, params ID3D11Buffer[] b) { c.VSSetConstantBuffers((uint)slot, b); }
        public static void PSSetConstantBuffers(this ID3D11DeviceContext c, int slot, params ID3D11Buffer[] b) { c.PSSetConstantBuffers((uint)slot, b); }

        public static void VSSetSampler(this ID3D11DeviceContext c, int slot, ID3D11SamplerState s) { c.VSSetSampler((uint)slot, s); }
        public static void PSSetSampler(this ID3D11DeviceContext c, int slot, ID3D11SamplerState s) { c.PSSetSampler((uint)slot, s); }
        public static void GSSetSampler(this ID3D11DeviceContext c, int slot, ID3D11SamplerState s) { c.GSSetSampler((uint)slot, s); }
        public static void CSSetSampler(this ID3D11DeviceContext c, int slot, ID3D11SamplerState s) { c.CSSetSampler((uint)slot, s); }
        public static void VSSetSamplers(this ID3D11DeviceContext c, int slot, params ID3D11SamplerState[] s) { c.VSSetSamplers((uint)slot, s); }
        public static void PSSetSamplers(this ID3D11DeviceContext c, int slot, params ID3D11SamplerState[] s) { c.PSSetSamplers((uint)slot, s); }

        public static void CSSetUnorderedAccessView(this ID3D11DeviceContext c, int slot, ID3D11UnorderedAccessView v) { c.CSSetUnorderedAccessView((uint)slot, v); }


        //---- input assembler, output merger, rasterizer ----

        public static void IASetVertexBuffer(this ID3D11DeviceContext c, int slot, ID3D11Buffer b, int stride, int offset = 0) { c.IASetVertexBuffer((uint)slot, b, (uint)stride, (uint)offset); }
        public static void IASetVertexBuffers(this ID3D11DeviceContext c, int slot, VertexBufferBinding b) { c.IASetVertexBuffer((uint)slot, b.Buffer, (uint)b.Stride, (uint)b.Offset); }
        public static void IASetIndexBuffer(this ID3D11DeviceContext c, ID3D11Buffer b, Format format, int offset) { c.IASetIndexBuffer(b, format, (uint)offset); }

        public static void OMSetDepthStencilState(this ID3D11DeviceContext c, ID3D11DepthStencilState s, int stencilRef) { c.OMSetDepthStencilState(s, (uint)stencilRef); }
        public static void OMSetBlendState(this ID3D11DeviceContext c, ID3D11BlendState s, CodeWalker.Mathematics.Color4 factor, uint sampleMask = 0xFFFFFFFF) { c.OMSetBlendState(s, factor.ToVortice(), sampleMask); }
        public static void OMSetBlendState(this ID3D11DeviceContext c, ID3D11BlendState s, Vortice.Mathematics.Color4? factor, int sampleMask) { c.OMSetBlendState(s, (factor ?? new Vortice.Mathematics.Color4(1, 1, 1, 1)), unchecked((uint)sampleMask)); }



        //---- clears, draws, resources ----

        public static void ClearRenderTargetView(this ID3D11DeviceContext c, ID3D11RenderTargetView v, CodeWalker.Mathematics.Color4 colour) { c.ClearRenderTargetView(v, colour.ToVortice()); }
        public static void ClearRenderTargetView(this ID3D11DeviceContext c, ID3D11RenderTargetView v, CodeWalker.Mathematics.Color colour) { c.ClearRenderTargetView(v, colour.ToVortice()); }

        public static void Draw(this ID3D11DeviceContext c, int vertexCount, int startVertex) { c.Draw((uint)vertexCount, (uint)startVertex); }
        public static void DrawIndexed(this ID3D11DeviceContext c, int indexCount, int startIndex, int baseVertex) { c.DrawIndexed((uint)indexCount, (uint)startIndex, baseVertex); }
        public static void DrawInstanced(this ID3D11DeviceContext c, int vertexCountPerInstance, int instanceCount, int startVertex, int startInstance) { c.DrawInstanced((uint)vertexCountPerInstance, (uint)instanceCount, (uint)startVertex, (uint)startInstance); }
        public static void DrawIndexedInstanced(this ID3D11DeviceContext c, int indexCountPerInstance, int instanceCount, int startIndex, int baseVertex, int startInstance) { c.DrawIndexedInstanced((uint)indexCountPerInstance, (uint)instanceCount, (uint)startIndex, baseVertex, (uint)startInstance); }
        public static void Dispatch(this ID3D11DeviceContext c, int x, int y, int z) { c.Dispatch((uint)x, (uint)y, (uint)z); }

        public static MappedSubresource Map(this ID3D11DeviceContext c, ID3D11Resource r, int subresource, MapMode mode, Vortice.Direct3D11.MapFlags flags) { return c.Map(r, (uint)subresource, mode, flags); }
        public static void Unmap(this ID3D11DeviceContext c, ID3D11Resource r, int subresource) { c.Unmap(r, (uint)subresource); }
        public static void ResolveSubresource(this ID3D11DeviceContext c, ID3D11Resource dst, int dstSub, ID3D11Resource src, int srcSub, Format format) { c.ResolveSubresource(dst, (uint)dstSub, src, (uint)srcSub, format); }
        public static void CopySubresourceRegion(this ID3D11DeviceContext c, ID3D11Resource dst, int dstSub, int dstX, int dstY, int dstZ, ID3D11Resource src, int srcSub, Vortice.Mathematics.Box? srcBox = null) { c.CopySubresourceRegion(dst, (uint)dstSub, (uint)dstX, (uint)dstY, (uint)dstZ, src, (uint)srcSub, srcBox); }
    }
}
