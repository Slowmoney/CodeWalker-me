using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;

namespace CodeWalker.Minimap
{
    /// <summary>
    /// The numbers of minimap.ymt (CMiniMap__Tunables) the emulator needs: how the raster tiles are laid out, how the vector tiles are, and the
    /// switches that decide what the radar draws. Read through the PSO to XML conversion CodeWalker already has, by field name.
    /// </summary>
    public sealed class MinimapTunables
    {
        public int BitmapTilesX, BitmapTilesY;
        public float BitmapTileSizeX, BitmapTileSizeY, BitmapStartX, BitmapStartY;
        public bool AlwaysDrawBitmap;
        public float BitmapRequiredZoom;
        public float WorldSizeX, WorldSizeY, WorldStartX, WorldStartY;
        public bool DrawVectorSeaPaused, DrawVectorSeaMinimap;

        /// <summary>The game's own values (from the vanilla minimap.ymt): used when the project has no minimap.ymt.</summary>
        public static readonly MinimapTunables Vanilla = new MinimapTunables
        {
            BitmapTilesX = 2, BitmapTilesY = 3, BitmapTileSizeX = 4500, BitmapTileSizeY = 4500, BitmapStartX = -4140, BitmapStartY = 8400,
            AlwaysDrawBitmap = false, BitmapRequiredZoom = 80,
            WorldSizeX = 9400, WorldSizeY = 12492, WorldStartX = -4500, WorldStartY = 8000,
            DrawVectorSeaPaused = false, DrawVectorSeaMinimap = false,
        };

        /// <summary>
        /// Reads the XML form of the file. A field that isn't there gets the default of the structure (0 / false) and its name goes to
        /// <paramref name="missingFields"/>: a minimap.ymt of the project replaces the game's one as a whole, it doesn't inherit from it.
        /// </summary>
        public static MinimapTunables FromXml(string xml, out List<string> missingFields)
        {
            missingFields = new List<string>();
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            XmlNode item = doc.SelectSingleNode("//Item[@type='CMiniMap__Tunables']") ?? doc.DocumentElement;

            var res = new MinimapTunables();
            var miss = missingFields;

            Func<string, string, XmlElement> find = (section, field) => item.SelectSingleNode(".//" + section + "/" + field) as XmlElement;
            Func<string, string, float> num = (section, field) =>
            {
                var e = find(section, field);
                float f;
                if ((e == null) || !float.TryParse(e.GetAttribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out f)) { miss.Add(field); return 0; }
                return f;
            };
            Func<string, string, bool> flag = (section, field) =>
            {
                var e = find(section, field);
                if (e == null) { miss.Add(field); return false; }
                var v = e.GetAttribute("value");
                return string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || (v == "1");
            };
            Action<string, string, Action<float, float>> vec = (section, field, set) =>
            {
                var e = find(section, field);
                float x, y;
                if ((e == null) || !float.TryParse(e.GetAttribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !float.TryParse(e.GetAttribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out y)) { miss.Add(field); return; }
                set(x, y);
            };

            res.BitmapTilesX = (int)num("Bitmap", "iBitmapTilesX");
            res.BitmapTilesY = (int)num("Bitmap", "iBitmapTilesY");
            vec("Bitmap", "vBitmapTileSize", (x, y) => { res.BitmapTileSizeX = x; res.BitmapTileSizeY = y; });
            vec("Bitmap", "vBitmapStart", (x, y) => { res.BitmapStartX = x; res.BitmapStartY = y; });
            res.AlwaysDrawBitmap = flag("Bitmap", "bAlwaysDrawBitmap");
            res.BitmapRequiredZoom = num("Camera", "fBitmapRequiredZoom");
            vec("Tiles", "vMiniMapWorldSize", (x, y) => { res.WorldSizeX = x; res.WorldSizeY = y; });
            vec("Tiles", "vMiniMapWorldStart", (x, y) => { res.WorldStartX = x; res.WorldStartY = y; });
            res.DrawVectorSeaPaused = flag("Tiles", "bDrawVectorSeaPaused");
            res.DrawVectorSeaMinimap = flag("Tiles", "bDrawVectorSeaMinimap");
            return res;
        }

        /// <summary>Reads minimap.ymt (binary PSO, or its XML form). Null with the reason in <paramref name="error"/> when it can't be read.</summary>
        public static MinimapTunables Load(MapResource ymt, out string error)
        {
            error = null;
            try
            {
                if ((ymt == null) || (ymt.Read == null)) { error = "minimap.ymt is not there"; return null; }
                var data = ymt.Read();
                if ((data == null) || (data.Length == 0)) { error = "minimap.ymt is empty"; return null; }

                string xml;
                int start = 0;
                if ((data.Length > 3) && (data[0] == 0xEF) && (data[1] == 0xBB) && (data[2] == 0xBF)) start = 3;      //a BOM
                while ((start < data.Length) && ((data[start] == (byte)' ') || (data[start] == (byte)'\t') || (data[start] == (byte)'\r') || (data[start] == (byte)'\n'))) start++;
                if ((start < data.Length) && (data[start] == (byte)'<'))
                {
                    xml = System.Text.Encoding.UTF8.GetString(data, start, data.Length - start);
                }
                else
                {
                    var file = new YmtFile();
                    file.Load(data, new RpfBinaryFileEntry { Name = "minimap.ymt", NameLower = "minimap.ymt" });
                    if (!file.Loaded) { error = "minimap.ymt is not a PSO file"; return null; }
                    string fn;
                    xml = MetaXml.GetXml(file, out fn);
                    if (string.IsNullOrEmpty(xml)) { error = "minimap.ymt could not be converted to XML"; return null; }
                }
                List<string> missing;
                var res = FromXml(xml, out missing);
                res.MissingFields = missing;
                return res;
            }
            catch (Exception ex)
            {
                error = "minimap.ymt cannot be read: " + ex.Message;
                return null;
            }
        }

        /// <summary>Fields the file doesn't have (they were taken as 0 / false).</summary>
        public List<string> MissingFields = new List<string>();
    }
    /// <summary>
    /// mapZoomData.meta: the zoom steps of the pause map. Format (looked at in the game's and in Majestic's files): plain XML,
    /// sMapZoomData / zoomLevels / Item with fZoomScale, fZoomSpeed, fScrollSpeed and vTiles x, y. The first five items are the zoom levels of the map
    /// itself (ZOOM_LEVEL_0..4 in the game's comments), the rest are special views (golf course, interior, gallery) - that split is an assumption.
    /// </summary>
    public sealed class MapZoomData
    {
        public List<float> Zooms = new List<float>();
        public int TilesX, TilesY;      //vTiles of the first level
        public IEnumerable<float> PauseZooms { get { return System.Linq.Enumerable.Take(Zooms, 5); } }

        public static MapZoomData Load(MapResource meta, out string error)
        {
            error = null;
            try
            {
                if ((meta == null) || (meta.Read == null)) { error = "mapZoomData.meta is not there"; return null; }
                var data = meta.Read();
                var doc = new XmlDocument();
                using (var ms = new System.IO.MemoryStream(data ?? new byte[0])) doc.Load(ms);
                var items = doc.SelectNodes("//zoomLevels/Item");
                var res = new MapZoomData();
                foreach (XmlNode item in items)
                {
                    var z = item.SelectSingleNode("fZoomScale") as XmlElement;
                    float f;
                    if ((z == null) || !float.TryParse(z.GetAttribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out f)) continue;
                    if (res.Zooms.Count == 0)
                    {
                        var t = item.SelectSingleNode("vTiles") as XmlElement;
                        float tx, ty;
                        if ((t != null) && float.TryParse(t.GetAttribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out tx) && float.TryParse(t.GetAttribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out ty)) { res.TilesX = (int)tx; res.TilesY = (int)ty; }
                    }
                    res.Zooms.Add(f);
                }
                if (res.Zooms.Count == 0) { error = "mapZoomData.meta has no zoom levels"; return null; }
                return res;
            }
            catch (Exception ex)
            {
                error = "mapZoomData.meta cannot be read: " + ex.Message;
                return null;
            }
        }
    }
}
