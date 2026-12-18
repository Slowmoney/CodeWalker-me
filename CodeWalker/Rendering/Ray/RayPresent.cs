using System;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>Draws the Ray output texture over the whole back buffer (D3D11 side; a fullscreen quad, no depth, no blending).</summary>
    public class RayPresent : IDisposable
    {
        private ID3D11VertexShader vs;
        private ID3D11PixelShader ps;
        private ID3D11InputLayout layout;
        private UnitQuad quad;

        public RayPresent(ID3D11Device device)
        {
            byte[] bvs = PathUtil.ReadAllBytes("Shaders\\PPFinalPassVS.cso");
            vs = device.CreateVertexShader(bvs);
            ps = device.CreatePixelShader(PathUtil.ReadAllBytes("Shaders\\RayPresentPS.cso"));
            quad = new UnitQuad(device, true);
            layout = device.CreateInputLayout(new[]
            {
                new InputElementDescription("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 16, 0),
            }, bvs);
        }

        /// <summary>Draws srv on the window's render target (the caller has set the states: solid, no blend, no depth).</summary>
        public void Render(ID3D11DeviceContext context, DXManager dxman, ID3D11ShaderResourceView srv)
        {
            dxman.SetDefaultRenderTarget(context);
            context.VSSetShader(vs);
            context.PSSetShader(ps);
            context.PSSetShaderResource(0, srv);
            context.IASetInputLayout(layout);
            quad.Draw(context);
            context.VSSetShader(null);
            context.PSSetShader(null);
            context.PSSetShaderResource(0, null);
        }

        public void Dispose()
        {
            layout?.Dispose(); layout = null;
            quad?.Dispose(); quad = null;
            ps?.Dispose(); ps = null;
            vs?.Dispose(); vs = null;
        }
    }
}
