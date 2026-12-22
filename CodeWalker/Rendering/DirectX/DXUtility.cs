using Vortice.Direct3D11;
using Vortice.DXGI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Vortice.Direct3D;

namespace CodeWalker.Rendering
{
    public static class DXUtility
    {

        public static ID3D11Buffer CreateBuffer(ID3D11Device device, int size, ResourceUsage usage, BindFlags bindFlags, CpuAccessFlags cpuAccessFlags, ResourceOptionFlags miscFlags, int structByteStride)
        {
            var desc = new BufferDescription();
            desc.ByteWidth = (uint)size;
            desc.Usage = usage;
            desc.BindFlags = bindFlags;
            desc.CPUAccessFlags = cpuAccessFlags;
            desc.MiscFlags = miscFlags;
            desc.StructureByteStride = (uint)structByteStride;
            return device.CreateBuffer(desc);
        }
        public static ID3D11Texture2D CreateTexture2D(ID3D11Device device, int width, int height, int mipLevels, int arraySize, Format format, int sampleCount, int sampleQuality, ResourceUsage usage, BindFlags bindFlags, CpuAccessFlags cpuAccessFlags, ResourceOptionFlags miscFlags)
        {
            var td = new Texture2DDescription();
            td.Width = (uint)width;
            td.Height = (uint)height;
            td.MipLevels = (uint)mipLevels;
            td.ArraySize = (uint)arraySize;
            td.Format = format;
            td.SampleDescription = new SampleDescription((uint)sampleCount, (uint)sampleQuality);
            td.Usage = usage;
            td.BindFlags = bindFlags;
            td.CPUAccessFlags = cpuAccessFlags;
            td.MiscFlags = miscFlags;
            return device.CreateTexture2D(td);
        }
        public static ID3D11SamplerState CreateSamplerState(ID3D11Device device, TextureAddressMode addressU, TextureAddressMode addressV, TextureAddressMode addressW, CodeWalker.Mathematics.Color4 border, ComparisonFunction comparisonFunc, Filter filter, int maxAnisotropy, float maxLOD, float minLOD, float mipLODBias)
        {
            var smpDesc = new SamplerDescription();
            smpDesc.AddressU = addressU;
            smpDesc.AddressV = addressV;
            smpDesc.AddressW = addressW;
            smpDesc.BorderColor = border.ToVortice();
            smpDesc.ComparisonFunc = comparisonFunc;
            smpDesc.Filter = filter;
            smpDesc.MaxAnisotropy = (uint)maxAnisotropy;
            smpDesc.MaxLOD = maxLOD;
            smpDesc.MinLOD = minLOD;
            smpDesc.MipLODBias = mipLODBias;
            return device.CreateSamplerState(smpDesc);
        }
        public static ID3D11SamplerState CreateSamplerState(ID3D11Device device, TextureAddressMode address, CodeWalker.Mathematics.Color4 border, ComparisonFunction comparisonFunc, Filter filter, int maxAnisotropy, float maxLOD, float minLOD, float mipLODBias)
        {
            return CreateSamplerState(device, address, address, address, border, comparisonFunc, filter, maxAnisotropy, maxLOD, minLOD, mipLODBias);
        }
        public static ID3D11ShaderResourceView CreateShaderResourceView(ID3D11Device device, ID3D11Resource resource, Format format, ShaderResourceViewDimension viewDimension, int mipLevels, int mostDetailedMip, int arraySize, int firstArraySlice)
        {
            var srvd = new ShaderResourceViewDescription();
            srvd.Format = format;
            srvd.ViewDimension = viewDimension;
            switch (viewDimension)
            {
                case ShaderResourceViewDimension.Buffer:
                    //SharpDX also wrote ElementOffset/ElementWidth, but those share memory with FirstElement/NumElements: these are what stuck
                    srvd.Buffer.FirstElement = (uint)firstArraySlice;
                    srvd.Buffer.NumElements = (uint)arraySize;
                    break;
                case ShaderResourceViewDimension.Texture2D:
                    srvd.Texture2D.MipLevels = (uint)mipLevels;
                    srvd.Texture2D.MostDetailedMip = (uint)mostDetailedMip;
                    break;
                case ShaderResourceViewDimension.Texture2DArray:
                    srvd.Texture2DArray.MipLevels = (uint)mipLevels;
                    srvd.Texture2DArray.MostDetailedMip = (uint)mostDetailedMip;
                    srvd.Texture2DArray.ArraySize = (uint)arraySize;
                    srvd.Texture2DArray.FirstArraySlice = (uint)firstArraySlice;
                    break;
                case ShaderResourceViewDimension.TextureCube:
                    srvd.TextureCube.MipLevels = (uint)mipLevels;
                    srvd.TextureCube.MostDetailedMip = (uint)mostDetailedMip;
                    break;
                case ShaderResourceViewDimension.Texture3D:
                    srvd.Texture3D.MipLevels = (uint)mipLevels;
                    srvd.Texture3D.MostDetailedMip = (uint)mostDetailedMip;
                    break;
                case ShaderResourceViewDimension.Texture2DMultisampled:
                case ShaderResourceViewDimension.Texture2DMultisampledArray:
                    //nothing to do here
                    break;
                default:
                    throw new Exception(); //not implemented....
            }
            return device.CreateShaderResourceView(resource, srvd);
        }
        public static ID3D11UnorderedAccessView CreateUnorderedAccessView(ID3D11Device device, ID3D11Resource resource, Format format, UnorderedAccessViewDimension viewDimension, int firstElement, int numElements, BufferUnorderedAccessViewFlags flags, int mipSlice)
        {
            var uavd = new UnorderedAccessViewDescription();
            uavd.Format = format;
            uavd.ViewDimension = viewDimension;
            switch (viewDimension)
            {
                case UnorderedAccessViewDimension.Texture1D:
                    uavd.Texture1D.MipSlice = (uint)mipSlice;
                    break;
                case UnorderedAccessViewDimension.Texture1DArray:
                    uavd.Texture1DArray.MipSlice = (uint)mipSlice;
                    uavd.Texture1DArray.ArraySize = (uint)numElements;
                    uavd.Texture1DArray.FirstArraySlice = (uint)firstElement;
                    break;
                case UnorderedAccessViewDimension.Texture2D:
                    uavd.Texture2D.MipSlice = (uint)mipSlice;
                    break;
                case UnorderedAccessViewDimension.Texture2DArray:
                    uavd.Texture2DArray.MipSlice = (uint)mipSlice;
                    uavd.Texture2DArray.ArraySize = (uint)numElements;
                    uavd.Texture2DArray.FirstArraySlice = (uint)firstElement;
                    break;
                case UnorderedAccessViewDimension.Texture3D:
                    uavd.Texture3D.MipSlice = (uint)mipSlice;
                    uavd.Texture3D.WSize = (uint)numElements;
                    uavd.Texture3D.FirstWSlice = (uint)firstElement;
                    break;
                case UnorderedAccessViewDimension.Buffer:
                    uavd.Buffer.NumElements = (uint)numElements;
                    uavd.Buffer.FirstElement = (uint)firstElement;
                    uavd.Buffer.Flags = flags;
                    break;
                case UnorderedAccessViewDimension.Unknown:
                default:
                    return null;
            }
            return device.CreateUnorderedAccessView(resource, uavd);
        }
        public static ID3D11RenderTargetView CreateRenderTargetView(ID3D11Device device, ID3D11Resource renderTarget, Format format, RenderTargetViewDimension viewDimension, int mipSlice, int arraySize, int firstArraySlice)
        {
            var rtvd = new RenderTargetViewDescription();
            rtvd.Format = format;
            rtvd.ViewDimension = viewDimension;
            switch (viewDimension)
            {
                case RenderTargetViewDimension.Buffer:
                    //as with SharpDX's union: FirstElement 0 and NumElements arraySize are what ended up in the description
                    rtvd.Buffer.FirstElement = 0;
                    rtvd.Buffer.NumElements = (uint)arraySize;
                    break;
                case RenderTargetViewDimension.Texture2D:
                    rtvd.Texture2D.MipSlice = (uint)mipSlice;
                    break;
                case RenderTargetViewDimension.Texture2DArray:
                    rtvd.Texture2DArray.MipSlice = (uint)mipSlice;
                    rtvd.Texture2DArray.ArraySize = (uint)arraySize;
                    rtvd.Texture2DArray.FirstArraySlice = (uint)firstArraySlice;
                    break;
                case RenderTargetViewDimension.Texture2DMultisampled:
                    break;
                case RenderTargetViewDimension.Texture2DMultisampledArray:
                    rtvd.Texture2DMSArray.ArraySize = (uint)arraySize;
                    rtvd.Texture2DMSArray.FirstArraySlice = (uint)firstArraySlice;
                    break;
                case RenderTargetViewDimension.Texture3D:
                    rtvd.Texture3D.MipSlice = (uint)mipSlice;
                    rtvd.Texture3D.WSize = (uint)arraySize;
                    rtvd.Texture3D.FirstWSlice = (uint)firstArraySlice;
                    break;
            }
            return device.CreateRenderTargetView(renderTarget, rtvd);
        }
        public static ID3D11DepthStencilView CreateDepthStencilView(ID3D11Device device, ID3D11Texture2D depthStencil, Format format, DepthStencilViewDimension viewDimension)
        {
            var dsvd = new DepthStencilViewDescription();
            dsvd.Format = format;
            dsvd.Flags = DepthStencilViewFlags.None;
            dsvd.ViewDimension = viewDimension;
            dsvd.Texture2D.MipSlice = 0;
            return device.CreateDepthStencilView(depthStencil, dsvd);
        }
        public static ID3D11DepthStencilView CreateDepthStencilView(ID3D11Device device, ID3D11Texture2D depthStencil, Format format, int arraySlice)
        {
            var dsvd = new DepthStencilViewDescription();
            dsvd.Format = format;
            dsvd.Flags = DepthStencilViewFlags.None;
            dsvd.ViewDimension = DepthStencilViewDimension.Texture2DArray;
            dsvd.Texture2DArray.ArraySize = 1;
            dsvd.Texture2DArray.FirstArraySlice = (uint)arraySlice;
            dsvd.Texture2DArray.MipSlice = 0;
            return device.CreateDepthStencilView(depthStencil, dsvd);
        }
        public static ID3D11DepthStencilState CreateDepthStencilState(ID3D11Device device, bool depthEnable, DepthWriteMask writeMask, ComparisonFunction func, bool stencilEnable, byte stencilReadMask, byte stencilWriteMask, DepthStencilOperationDescription frontFace, DepthStencilOperationDescription backFace)
        {
            var dsd = new DepthStencilDescription();
            dsd.DepthEnable = depthEnable;
            dsd.DepthWriteMask = writeMask;
            dsd.DepthFunc = func;
            dsd.StencilEnable = stencilEnable;
            dsd.StencilReadMask = stencilReadMask;
            dsd.StencilWriteMask = stencilWriteMask;
            dsd.FrontFace = frontFace;
            dsd.BackFace = backFace;
            return device.CreateDepthStencilState(dsd);
        }
        public static ID3D11DepthStencilState CreateDepthStencilState(ID3D11Device device, bool depthEnable, DepthWriteMask writeMask)
        {
            //stencil stays off here (it was a disabled experiment before too): both faces zeroed, as before
            var frontFace = new DepthStencilOperationDescription();
            var backFace = new DepthStencilOperationDescription();
            return CreateDepthStencilState(device, depthEnable, writeMask, ComparisonFunction.LessEqual, false, 0, 0, frontFace, backFace);
        }
        public static ID3D11RasterizerState CreateRasterizerState(ID3D11Device device, FillMode fillMode, CullMode cullMode, bool depthClipEnable, bool scissorEnable, bool multisampleEnable, int depthBias, float depthBiasClamp, float slopeScaledDepthBias)
        {
            var drd = new RasterizerDescription();
            drd.FillMode = fillMode;
            drd.CullMode = cullMode;
            drd.FrontCounterClockwise = false;
            drd.DepthBias = depthBias;
            drd.DepthBiasClamp = depthBiasClamp;
            drd.SlopeScaledDepthBias = slopeScaledDepthBias;
            drd.DepthClipEnable = depthClipEnable;
            drd.ScissorEnable = scissorEnable;
            drd.MultisampleEnable = multisampleEnable;
            drd.AntialiasedLineEnable = false;
            return device.CreateRasterizerState(drd);
        }
        public static ID3D11RasterizerState CreateRasterizerState(ID3D11Device device, FillMode fillMode, CullMode cullMode, bool depthClipEnable, bool scissorEnable, bool multisampleEnable)
        {
            return CreateRasterizerState(device, fillMode, cullMode, depthClipEnable, scissorEnable, multisampleEnable, 0, 0.0f, 0.0f);
        }
        public static ID3D11RasterizerState CreateRasterizerState(ID3D11Device device, FillMode fillMode, CullMode cullMode, bool depthClipEnable, bool multisampleEnable)
        {
            return CreateRasterizerState(device, fillMode, cullMode, depthClipEnable, false, multisampleEnable);
        }
        public static ID3D11RasterizerState CreateRasterizerState(ID3D11Device device, bool depthClipEnable, bool multisampleEnable)
        {
            return CreateRasterizerState(device, FillMode.Solid, CullMode.Back, depthClipEnable, false, multisampleEnable);
        }
        public static ID3D11BlendState CreateBlendState(ID3D11Device device, bool blendEnable, BlendOperation op, Blend src, Blend dst, BlendOperation opAlpha, Blend srcAlpha, Blend dstAlpha, ColorWriteEnable writeMask)
        {
            var bsd = new BlendDescription();
            bsd.RenderTarget[0].BlendEnable = blendEnable;
            bsd.RenderTarget[0].BlendOperation = op;
            bsd.RenderTarget[0].SourceBlend = src;
            bsd.RenderTarget[0].DestinationBlend = dst;
            bsd.RenderTarget[0].BlendOperationAlpha = opAlpha;
            bsd.RenderTarget[0].SourceBlendAlpha = srcAlpha;
            bsd.RenderTarget[0].DestinationBlendAlpha = dstAlpha;
            bsd.RenderTarget[0].RenderTargetWriteMask = writeMask;
            return device.CreateBlendState(bsd);
        }



        public static int ElementSize(Format format)
        {
            //FormatHelper.SizeOfInBytes?
            switch (format)
            {
                case Format.R32G32B32A32_Typeless:
                case Format.R32G32B32A32_Float:
                case Format.R32G32B32A32_UInt:
                case Format.R32G32B32A32_SInt:
                    return 16;

                case Format.R32G32B32_Typeless:
                case Format.R32G32B32_Float:
                case Format.R32G32B32_UInt:
                case Format.R32G32B32_SInt:
                    return 12;

                case Format.R16G16B16A16_Typeless:
                case Format.R16G16B16A16_Float:
                case Format.R16G16B16A16_UNorm:
                case Format.R16G16B16A16_UInt:
                case Format.R16G16B16A16_SNorm:
                case Format.R16G16B16A16_SInt:
                case Format.R32G32_Typeless:
                case Format.R32G32_Float:
                case Format.R32G32_UInt:
                case Format.R32G32_SInt:
                case Format.R32G8X24_Typeless:
                case Format.D32_Float_S8X24_UInt:
                case Format.R32_Float_X8X24_Typeless:
                case Format.X32_Typeless_G8X24_UInt:
                    return 8;

                case Format.R10G10B10A2_Typeless:
                case Format.R10G10B10A2_UNorm:
                case Format.R10G10B10A2_UInt:
                case Format.R11G11B10_Float:
                case Format.R8G8B8A8_Typeless:
                case Format.R8G8B8A8_UNorm:
                case Format.R8G8B8A8_UNorm_SRgb:
                case Format.R8G8B8A8_UInt:
                case Format.R8G8B8A8_SNorm:
                case Format.R8G8B8A8_SInt:
                case Format.R16G16_Typeless:
                case Format.R16G16_Float:
                case Format.R16G16_UNorm:
                case Format.R16G16_UInt:
                case Format.R16G16_SNorm:
                case Format.R16G16_SInt:
                case Format.R32_Typeless:
                case Format.D32_Float:
                case Format.R32_Float:
                case Format.R32_UInt:
                case Format.R32_SInt:
                case Format.R24G8_Typeless:
                case Format.D24_UNorm_S8_UInt:
                case Format.R24_UNorm_X8_Typeless:
                case Format.X24_Typeless_G8_UInt:
                case Format.B8G8R8A8_UNorm:
                case Format.B8G8R8X8_UNorm:
                    return 4;

                case Format.R8G8_Typeless:
                case Format.R8G8_UNorm:
                case Format.R8G8_UInt:
                case Format.R8G8_SNorm:
                case Format.R8G8_SInt:
                case Format.R16_Typeless:
                case Format.R16_Float:
                case Format.D16_UNorm:
                case Format.R16_UNorm:
                case Format.R16_UInt:
                case Format.R16_SNorm:
                case Format.R16_SInt:
                case Format.B5G6R5_UNorm:
                case Format.B5G5R5A1_UNorm:
                    return 2;

                case Format.R8_Typeless:
                case Format.R8_UNorm:
                case Format.R8_UInt:
                case Format.R8_SNorm:
                case Format.R8_SInt:
                case Format.A8_UNorm:
                    return 1;

                // Compressed format; http://msdn2.microsoft.com/en-us/library/bb694531(VS.85).aspx
                case Format.BC2_Typeless:
                case Format.BC2_UNorm:
                case Format.BC2_UNorm_SRgb:
                case Format.BC3_Typeless:
                case Format.BC3_UNorm:
                case Format.BC3_UNorm_SRgb:
                case Format.BC5_Typeless:
                case Format.BC5_UNorm:
                case Format.BC5_SNorm:
                    return 16;

                // Compressed format; http://msdn2.microsoft.com/en-us/library/bb694531(VS.85).aspx
                case Format.R1_UNorm:
                case Format.BC1_Typeless:
                case Format.BC1_UNorm:
                case Format.BC1_UNorm_SRgb:
                case Format.BC4_Typeless:
                case Format.BC4_UNorm:
                case Format.BC4_SNorm:
                    return 8;

                // Compressed format; http://msdn2.microsoft.com/en-us/library/bb694531(VS.85).aspx
                case Format.R9G9B9E5_SharedExp:
                    return 4;

                // These are compressed, but bit-size information is unclear.
                case Format.R8G8_B8G8_UNorm:
                case Format.G8R8_G8B8_UNorm:
                    return 4;

                case Format.Unknown:
                default:
                    return 0;
            }
        }




    }
}
