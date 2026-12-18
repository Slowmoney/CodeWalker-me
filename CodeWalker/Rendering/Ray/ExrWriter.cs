using System;
using System.IO;
using System.Text;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// OpenEXR 2.0, single part, scanline, no compression, channels B G R as half floats (linear radiance, the Ray capture).
    /// One line per block; values beyond half range are clamped, NaN/negative become 0.
    /// </summary>
    public static class ExrWriter
    {
        public const uint Magic = 20000630;

        /// <summary>rgb: 3 floats per pixel, rows top to bottom.</summary>
        public static void Write(string path, int w, int h, float[] rgb) => Write(path, w, h, rgb, 3);

        /// <summary>stride floats per pixel (3 = rgb, 4 = rgba: alpha is not written), rows top to bottom.</summary>
        public static void Write(string path, int w, int h, float[] rgb, int stride)
        {
            if ((w <= 0) || (h <= 0)) throw new ArgumentException("EXR: empty image");
            if ((stride < 3) || (rgb == null) || (rgb.Length < (long)w * h * stride)) throw new ArgumentException("EXR: not enough pixels");
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
            using var bw = new BinaryWriter(fs, Encoding.ASCII);
            bw.Write(Magic);
            bw.Write(2); //version 2, single part scanline
            void Attr(string name, string type, int size)
            {
                bw.Write(Encoding.ASCII.GetBytes(name)); bw.Write((byte)0);
                bw.Write(Encoding.ASCII.GetBytes(type)); bw.Write((byte)0);
                bw.Write(size);
            }
            string[] channels = { "B", "G", "R" };
            Attr("channels", "chlist", channels.Length * 18 + 1);
            foreach (var c in channels)
            {
                bw.Write(Encoding.ASCII.GetBytes(c)); bw.Write((byte)0);
                bw.Write(1); //HALF
                bw.Write((byte)0); bw.Write((byte)0); bw.Write((byte)0); bw.Write((byte)0); //pLinear + reserved
                bw.Write(1); bw.Write(1); //x/y sampling
            }
            bw.Write((byte)0);
            Attr("compression", "compression", 1); bw.Write((byte)0);
            Attr("dataWindow", "box2i", 16); bw.Write(0); bw.Write(0); bw.Write(w - 1); bw.Write(h - 1);
            Attr("displayWindow", "box2i", 16); bw.Write(0); bw.Write(0); bw.Write(w - 1); bw.Write(h - 1);
            Attr("lineOrder", "lineOrder", 1); bw.Write((byte)0);
            Attr("pixelAspectRatio", "float", 4); bw.Write(1.0f);
            Attr("screenWindowCenter", "v2f", 8); bw.Write(0.0f); bw.Write(0.0f);
            Attr("screenWindowWidth", "float", 4); bw.Write(1.0f);
            bw.Write((byte)0);

            int lineBytes = w * 2 * channels.Length;
            long first = fs.Position + 8L * h;
            for (int y = 0; y < h; y++) bw.Write(first + (long)y * (8 + lineBytes));
            var line = new byte[lineBytes];
            for (int y = 0; y < h; y++)
            {
                bw.Write(y);
                bw.Write(lineBytes);
                for (int c = 0; c < 3; c++)
                {
                    int src = 2 - c; //B G R from r g b
                    for (int x = 0; x < w; x++)
                    {
                        ushort v = ToHalf(rgb[((long)y * w + x) * stride + src]);
                        int o = (c * w + x) * 2;
                        line[o] = (byte)v;
                        line[o + 1] = (byte)(v >> 8);
                    }
                }
                bw.Write(line);
            }
        }

        public static ushort ToHalf(float v)
        {
            if (!(v > 0)) v = 0; //NaN and negatives
            if (v > 65504) v = 65504;
            return BitConverter.HalfToUInt16Bits((Half)v);
        }
    }
}
