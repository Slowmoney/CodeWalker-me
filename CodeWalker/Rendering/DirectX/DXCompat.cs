using System;
using Vortice.Direct3D11;
using Vortice.DXGI;
using VColor4 = Vortice.Mathematics.Color4;
using VViewport = Vortice.Mathematics.Viewport;

namespace CodeWalker
{
    //Glue between CodeWalker and Vortice.Direct3D11.
    //Vortice takes uint for slots, counts and offsets where CodeWalker computes ints, and its own colour/viewport types where
    //CodeWalker keeps SharpDX.Mathematics ones. These overloads are only picked when the Vortice method itself does not fit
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

    public static class DXCompat
    {
        public static VColor4 ToVortice(this SharpDX.Color4 c) { return new VColor4(c.Red, c.Green, c.Blue, c.Alpha); }
        public static VColor4 ToVortice(this SharpDX.Color c) { return new VColor4(c.R / 255.0f, c.G / 255.0f, c.B / 255.0f, c.A / 255.0f); }
        public static VColor4 ToVortice(this SharpDX.Mathematics.Interop.RawColor4 c) { return new VColor4(c.R, c.G, c.B, c.A); }
        public static VViewport ToVortice(this SharpDX.ViewportF v) { return new VViewport(v.X, v.Y, v.Width, v.Height, v.MinDepth, v.MaxDepth); }
        public static VViewport ToVortice(this SharpDX.Viewport v) { return new VViewport(v.X, v.Y, v.Width, v.Height, v.MinDepth, v.MaxDepth); }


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
        public static void OMSetBlendState(this ID3D11DeviceContext c, ID3D11BlendState s, SharpDX.Color4 factor, uint sampleMask = 0xFFFFFFFF) { c.OMSetBlendState(s, factor.ToVortice(), sampleMask); }
        public static void OMSetBlendState(this ID3D11DeviceContext c, ID3D11BlendState s, SharpDX.Mathematics.Interop.RawColor4 factor, uint sampleMask = 0xFFFFFFFF) { c.OMSetBlendState(s, factor.ToVortice(), sampleMask); }
        public static void OMSetBlendState(this ID3D11DeviceContext c, ID3D11BlendState s, SharpDX.Mathematics.Interop.RawColor4? factor, int sampleMask) { c.OMSetBlendState(s, (factor ?? new SharpDX.Mathematics.Interop.RawColor4(1, 1, 1, 1)).ToVortice(), unchecked((uint)sampleMask)); }

        public static void RSSetViewport(this ID3D11DeviceContext c, SharpDX.ViewportF v) { c.RSSetViewport(v.ToVortice()); }
        public static void RSSetViewport(this ID3D11DeviceContext c, SharpDX.Viewport v) { c.RSSetViewport(v.ToVortice()); }


        //---- clears, draws, resources ----

        public static void ClearRenderTargetView(this ID3D11DeviceContext c, ID3D11RenderTargetView v, SharpDX.Color4 colour) { c.ClearRenderTargetView(v, colour.ToVortice()); }
        public static void ClearRenderTargetView(this ID3D11DeviceContext c, ID3D11RenderTargetView v, SharpDX.Color colour) { c.ClearRenderTargetView(v, colour.ToVortice()); }
        public static void ClearRenderTargetView(this ID3D11DeviceContext c, ID3D11RenderTargetView v, SharpDX.Mathematics.Interop.RawColor4 colour) { c.ClearRenderTargetView(v, colour.ToVortice()); }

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
