using System;
using System.Collections.Generic;
using System.Drawing;
using CodeWalker.GameFiles;

namespace CodeWalker.Studio
{
    public class PaintColor
    {
        public int Id;           //index in the carcols colour table: this is the id vehicles store in carvariations
        public string Name;      //carcols colorName, e.g. "black"
        public Color Rgb;        //exact colour from carcols (alpha dropped)
        public string Group;     //metallic setting of the colour, e.g. "METALLIC_ID_NORMAL"
    }

    /// <summary>The game's vehicle colour table (carcols.ymt) plus an approximation of the paint finishes.</summary>
    public class PaintPalette
    {
        private readonly List<PaintColor> colors = new List<PaintColor>();
        public IReadOnlyList<PaintColor> Colors { get { return colors; } }

        public static PaintPalette FromCache(GameFileCache gfc)
        {
            var p = new PaintPalette();
            var table = gfc?.VehicleGlobalColors?.Colors;
            if (table == null) return p;
            for (int i = 0; i < table.Length; i++)
            {
                var c = table[i];
                if (c == null) continue;
                uint argb = c.color;
                p.colors.Add(new PaintColor
                {
                    Id = i,
                    Name = string.IsNullOrWhiteSpace(c.colorName) ? ("color " + i) : c.colorName.Trim(),
                    Rgb = Color.FromArgb(255, (int)((argb >> 16) & 0xFF), (int)((argb >> 8) & 0xFF), (int)(argb & 0xFF)),
                    Group = c.metallicID.ToString(),
                });
            }
            return p;
        }

        public PaintColor ById(int id)
        {
            for (int i = 0; i < colors.Count; i++) if (colors[i].Id == id) return colors[i];
            return null;
        }

        /// <summary>
        /// Approximate look of a finish for the preview (the game does this in its shader, the viewer doesn't):
        /// matte = 15 % towards the colour's grey; chrome = bright grey from the colour's luminance;
        /// worn = 35 % towards dusty brown-grey; metal = 50 % towards the colour's grey.
        /// </summary>
        public static Color Apply(PaintFinish finish, Color c)
        {
            int lum = (int)Math.Round(0.299 * c.R + 0.587 * c.G + 0.114 * c.B);
            switch (finish)
            {
                case PaintFinish.Matte: return Mix(c, Color.FromArgb(lum, lum, lum), 0.15);
                case PaintFinish.Chrome: { int l = (int)Math.Round(0.5 * lum + 0.5 * 200); return Color.FromArgb(c.A, l, l, l); }
                case PaintFinish.Worn: return Mix(c, Color.FromArgb(120, 110, 100), 0.35);
                case PaintFinish.Metal: return Mix(c, Color.FromArgb(lum, lum, lum), 0.5);
                default: return c;
            }
        }

        private static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb(a.A,
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }
    }
}
