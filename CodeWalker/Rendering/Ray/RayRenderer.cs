using CodeWalker.World;
using System;
using Vortice.Direct3D11;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// The «Ray» mode: owns the D3D12 side (RayDevice, RayOutput) and makes one window frame per Frame call.
    /// Everything D3D12 is created on the first Frame and freed by Release (Renderer calls it when the mode is left),
    /// so the mode costs nothing while it is off.
    /// </summary>
    public class RayRenderer : IDisposable
    {
        public bool Supported = true;
        public string Reason = "";
        public RaySettings Settings;
        /// <summary>Accumulated samples per pixel of the current picture.</summary>
        public int Samples;
        /// <summary>One line for the status bar.</summary>
        public string Status = "";

        public ID3D11ShaderResourceView OutputSRV => output?.D3D11SRV;

        private readonly ID3D11Device d3d11;
        private RayDevice ray;
        private RayOutput output;

        private static bool? probed;
        private static string probeReason = "";

        public RayRenderer(ID3D11Device d3d11)
        {
            this.d3d11 = d3d11;
            Settings = new RaySettings();
        }

        /// <summary>
        /// Whether this machine can run the mode (DXR 1.1, SM 6.5, sharing with D3D11); checked once with a short-lived
        /// D3D12 device and remembered. For the menu item and the MCP tool.
        /// </summary>
        public static bool Probe(ID3D11Device d3d11, out string reason)
        {
            if (!probed.HasValue)
            {
                using (var r = RayDevice.Create(d3d11))
                {
                    probed = r.Supported;
                    probeReason = r.Reason ?? "";
                    if (r.Supported)
                    {
                        try { using (new RayOutput(r, d3d11, 4, 4)) { } }
                        catch (Exception ex)
                        {
                            probed = false;
                            probeReason = "Не удалось передать кадр из D3D12 в окно: " + ex.Message;
                        }
                    }
                }
            }
            reason = probeReason;
            return probed.Value;
        }

        public void Frame(ID3D11DeviceContext ctx, Camera cam, RaySceneInput input, int w, int h)
        {
            if (!Supported) return;
            try
            {
                if (ray == null)
                {
                    ray = RayDevice.Create(d3d11);
                    if (!ray.Supported)
                    {
                        Fail(ray.Reason);
                        return;
                    }
                }
                if (output == null) output = new RayOutput(ray, d3d11, w, h);
                else output.Resize(w, h);

                //no scene yet (Tasks 4-5): a sky gradient so the mode is visible; darker when the sun is down
                float day = Math.Clamp(input.SunDir.Z * 4 + 0.5f, 0.05f, 1);
                output.FillGradient(new[] { 0.22f * day, 0.40f * day, 0.78f * day, 1 }, new[] { 0.72f * day, 0.80f * day, 0.90f * day, 1 });
                output.SignalFrom12();
                output.WaitIn11(ctx);
                Samples = 0;
                Status = "Ray: сцена ещё не собрана";
            }
            catch (Exception ex)
            {
                Fail("Ошибка Ray: " + ex.Message);
            }
        }

        private void Fail(string reason)
        {
            Supported = false;
            Reason = reason;
            Status = reason;
            Release();
        }

        /// <summary>Frees everything D3D12 (the next Frame makes it again).</summary>
        public void Release()
        {
            output?.Dispose(); output = null;
            ray?.Dispose(); ray = null;
            Samples = 0;
        }

        public void Dispose()
        {
            Release();
        }
    }
}
