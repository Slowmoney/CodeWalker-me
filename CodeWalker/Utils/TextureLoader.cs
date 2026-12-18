using System.Runtime.InteropServices;
using Vortice.Direct3D11;

namespace CodeWalker.Utils
{
    public class TextureLoader
    {
        /// <summary>
        /// Loads an image file (png, jpg...) into an immutable RGBA texture with premultiplied alpha,
        /// the same layout the old WIC loader produced (Format32bppPRGBA).
        /// </summary>
        public static ID3D11Texture2D CreateTexture2DFromFile(ID3D11Device device, string filename)
        {
            using (var src = new System.Drawing.Bitmap(filename))
            {
                int w = src.Width, h = src.Height;
                var rect = new System.Drawing.Rectangle(0, 0, w, h);
                var bd = src.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var pixels = new byte[w * h * 4];
                try
                {
                    for (int y = 0; y < h; y++)
                    {
                        Marshal.Copy(bd.Scan0 + y * bd.Stride, pixels, y * w * 4, w * 4);
                    }
                }
                finally
                {
                    src.UnlockBits(bd);
                }
                for (int i = 0; i < pixels.Length; i += 4) //BGRA -> premultiplied RGBA
                {
                    int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2], a = pixels[i + 3];
                    pixels[i] = (byte)((r * a + 127) / 255);
                    pixels[i + 1] = (byte)((g * a + 127) / 255);
                    pixels[i + 2] = (byte)((b * a + 127) / 255);
                }

                var desc = new Texture2DDescription()
                {
                    Width = (uint)w,
                    Height = (uint)h,
                    ArraySize = 1,
                    BindFlags = BindFlags.ShaderResource,
                    Usage = ResourceUsage.Immutable,
                    CPUAccessFlags = CpuAccessFlags.None,
                    Format = Vortice.DXGI.Format.R8G8B8A8_UNorm,
                    MipLevels = 1,
                    MiscFlags = ResourceOptionFlags.None,
                    SampleDescription = new Vortice.DXGI.SampleDescription(1, 0),
                };
                var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                try
                {
                    return device.CreateTexture2D(desc, new SubresourceData(handle.AddrOfPinnedObject(), (uint)(w * 4), 0));
                }
                finally
                {
                    handle.Free();
                }
            }
        }
    }
}
