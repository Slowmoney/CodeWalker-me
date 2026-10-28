using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CodeWalker.World
{
    /// <summary>
    /// A ped component slot. These map 1:1 onto the 12 component indices that
    /// CPedVariationInfo uses, so the order here matters and must not change.
    /// </summary>
    public enum PedComponentType
    {
        Head = 0,
        Berd = 1,
        Hair = 2,
        Uppr = 3,
        Lowr = 4,
        Hand = 5,
        Feet = 6,
        Teef = 7,
        Accs = 8,
        Task = 9,
        Decl = 10,
        Jbib = 11,
    }

    /// <summary>
    /// One drawable (.ydd) found in a pack, together with any textures that were
    /// found alongside it.
    /// </summary>
    public class PedPackComponent
    {
        public PedComponentType Type { get; set; }
        public int Index { get; set; }      //the _000_ / _001_ number
        public string Suffix { get; set; }  //the trailing letters, e.g. "u" in jbib_000_u

        public string DrawableName { get; set; }   //e.g. "jbib_000_u"
        public string DrawablePath { get; set; }

        public YddFile Ydd { get; set; }
        public Drawable Drawable { get; set; }

        /// <summary>Textures belonging to this component, keyed by their full name.</summary>
        public Dictionary<string, PedPackTexture> Textures { get; set; } = new Dictionary<string, PedPackTexture>();

        public override string ToString()
        {
            if (Textures.Count == 0) return DrawableName;
            return DrawableName + "  (" + Textures.Count + " tex)";
        }
    }

    /// <summary>
    /// A texture (.ytd) belonging to a component. The letter (a/b/c...) is the
    /// texture variant, which is what the "+ a_uni" suffix means in the UI.
    /// </summary>
    public class PedPackTexture
    {
        public string Name { get; set; }        //e.g. "jbib_diff_000_a_uni"
        public string Path { get; set; }
        public string Variant { get; set; }     //e.g. "a"
        public YtdFile Ytd { get; set; }
        public Texture Texture { get; set; }
    }

    /// <summary>
    /// Loads a clothing pack from a plain folder of .ydd/.ytd files, so that packs
    /// which are not installed into GTA V can still be previewed in PedViewer.
    ///
    /// Files are matched by their standard GTA component naming convention:
    ///     &lt;type&gt;_&lt;index&gt;_&lt;suffix&gt;.ydd      e.g. jbib_000_u.ydd
    ///     &lt;type&gt;_diff_&lt;index&gt;_&lt;variant&gt;_&lt;suffix&gt;.ytd   e.g. jbib_diff_000_a_uni.ytd
    /// </summary>
    public class PedPack
    {
        public string FolderPath { get; set; }
        public string Name { get; set; }

        /// <summary>Components grouped by type, each list sorted by index.</summary>
        public Dictionary<PedComponentType, List<PedPackComponent>> Components { get; set; }
            = new Dictionary<PedComponentType, List<PedPackComponent>>();

        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>Set when the pack looks like it targets a female ped.</summary>
        public bool IsFemale { get; set; }


        private static readonly PedComponentType[] AllTypes =
            (PedComponentType[])Enum.GetValues(typeof(PedComponentType));


        /// <summary>
        /// Parses a drawable filename into its component type / index / suffix.
        /// Returns false for anything that doesn't follow the convention.
        /// </summary>
        private static bool TryParseDrawableName(string nameNoExt, out PedComponentType type, out int index, out string suffix)
        {
            type = PedComponentType.Head;
            index = 0;
            suffix = null;

            var parts = nameNoExt.ToLowerInvariant().Split('_');
            if (parts.Length < 3) return false;

            if (!Enum.TryParse(parts[0], true, out type)) return false;
            if (!AllTypes.Contains(type)) return false;
            if (!int.TryParse(parts[1], out index)) return false;

            suffix = parts[2];
            return true;
        }

        /// <summary>
        /// Parses a texture filename: &lt;type&gt;_diff_&lt;index&gt;_&lt;variant&gt;_&lt;suffix&gt;
        /// </summary>
        private static bool TryParseTextureName(string nameNoExt, out PedComponentType type, out int index, out string variant)
        {
            type = PedComponentType.Head;
            index = 0;
            variant = null;

            var parts = nameNoExt.ToLowerInvariant().Split('_');
            if (parts.Length < 5) return false;
            if (parts[1] != "diff") return false;

            if (!Enum.TryParse(parts[0], true, out type)) return false;
            if (!AllTypes.Contains(type)) return false;
            if (!int.TryParse(parts[2], out index)) return false;

            variant = parts[3];
            return true;
        }


        /// <summary>
        /// Scans a folder (recursively) and loads every component and texture it finds.
        /// Loading happens on a background thread since .ydd/.ytd parsing is slow.
        /// </summary>
        public static PedPack Load(string folderpath, Action<string> updateStatus = null)
        {
            if (string.IsNullOrEmpty(folderpath) || !Directory.Exists(folderpath)) return null;

            var pack = new PedPack();
            pack.FolderPath = folderpath;
            pack.Name = new DirectoryInfo(folderpath).Name;

            updateStatus?.Invoke("Scanning pack: " + pack.Name);

            List<string> yddpaths;
            List<string> ytdpaths;
            try
            {
                yddpaths = Directory.GetFiles(folderpath, "*.ydd", SearchOption.AllDirectories).ToList();
                ytdpaths = Directory.GetFiles(folderpath, "*.ytd", SearchOption.AllDirectories).ToList();
            }
            catch (Exception ex)
            {
                pack.Warnings.Add("Failed to scan folder: " + ex.Message);
                return pack;
            }

            //a pack that mentions _f_ is almost certainly for a female ped.
            var lower = folderpath.ToLowerInvariant();
            pack.IsFemale = lower.Contains("female") || lower.Contains("_f_") || lower.Contains("_f.");

            //--- load drawables ---
            foreach (var path in yddpaths)
            {
                var nameNoExt = Path.GetFileNameWithoutExtension(path);
                PedComponentType type;
                int index;
                string suffix;
                if (!TryParseDrawableName(nameNoExt, out type, out index, out suffix))
                {
                    pack.Warnings.Add("Unrecognised drawable name: " + Path.GetFileName(path));
                    continue;
                }

                updateStatus?.Invoke("Loading " + Path.GetFileName(path) + "...");

                YddFile ydd = null;
                try
                {
                    var data = File.ReadAllBytes(path);
                    ydd = new YddFile();
                    ydd.Load(data);
                }
                catch (Exception ex)
                {
                    pack.Warnings.Add("Failed to load " + Path.GetFileName(path) + ": " + ex.Message);
                    continue;
                }

                var drawables = ydd?.Drawables;
                if ((drawables == null) || (drawables.Length == 0))
                {
                    pack.Warnings.Add("No drawables inside " + Path.GetFileName(path));
                    continue;
                }

                var comp = new PedPackComponent
                {
                    Type = type,
                    Index = index,
                    Suffix = suffix,
                    DrawableName = nameNoExt.ToLowerInvariant(),
                    DrawablePath = path,
                    Ydd = ydd,
                    Drawable = drawables[0], //a component dict holds exactly one drawable
                };

                if (drawables.Length > 1)
                {
                    pack.Warnings.Add(Path.GetFileName(path) + " contains " + drawables.Length + " drawables; using the first.");
                }

                List<PedPackComponent> list;
                if (!pack.Components.TryGetValue(type, out list))
                {
                    list = new List<PedPackComponent>();
                    pack.Components[type] = list;
                }
                list.Add(comp);
            }

            //--- load textures and attach them to their component ---
            foreach (var path in ytdpaths)
            {
                var nameNoExt = Path.GetFileNameWithoutExtension(path);
                PedComponentType type;
                int index;
                string variant;
                if (!TryParseTextureName(nameNoExt, out type, out index, out variant))
                {
                    //not a component diffuse (could be a prop texture etc) - just skip it quietly
                    continue;
                }

                List<PedPackComponent> list;
                if (!pack.Components.TryGetValue(type, out list)) continue;

                var comp = list.FirstOrDefault(c => c.Index == index);
                if (comp == null) continue;

                updateStatus?.Invoke("Loading " + Path.GetFileName(path) + "...");

                YtdFile ytd = null;
                try
                {
                    var data = File.ReadAllBytes(path);
                    ytd = new YtdFile();
                    ytd.Load(data);
                }
                catch (Exception ex)
                {
                    pack.Warnings.Add("Failed to load " + Path.GetFileName(path) + ": " + ex.Message);
                    continue;
                }

                var texs = ytd?.TextureDict?.Textures?.data_items;
                if ((texs == null) || (texs.Length == 0))
                {
                    pack.Warnings.Add("No textures inside " + Path.GetFileName(path));
                    continue;
                }

                comp.Textures[nameNoExt.ToLowerInvariant()] = new PedPackTexture
                {
                    Name = nameNoExt.ToLowerInvariant(),
                    Path = path,
                    Variant = variant,
                    Ytd = ytd,
                    Texture = texs[0], //a component texture dict holds exactly one diffuse
                };
            }

            //--- sort for stable, predictable UI order ---
            foreach (var kvp in pack.Components)
            {
                kvp.Value.Sort((a, b) =>
                {
                    var c = a.Index.CompareTo(b.Index);
                    if (c != 0) return c;
                    return string.Compare(a.Suffix, b.Suffix, StringComparison.OrdinalIgnoreCase);
                });
            }

            updateStatus?.Invoke("Pack loaded: " + pack.Name);
            return pack;
        }


        public List<PedPackComponent> GetComponents(PedComponentType type)
        {
            List<PedPackComponent> list;
            if (Components.TryGetValue(type, out list)) return list;
            return new List<PedPackComponent>();
        }

        public int TotalComponentCount
        {
            get { return Components.Values.Sum(l => l.Count); }
        }

        public int TotalTextureCount
        {
            get { return Components.Values.Sum(l => l.Sum(c => c.Textures.Count)); }
        }


        public string GetSummary()
        {
            var sb = new StringBuilder();
            sb.Append(Name);
            sb.Append("  —  ");
            sb.Append(TotalComponentCount);
            sb.Append(" components, ");
            sb.Append(TotalTextureCount);
            sb.Append(" textures");

            if (Components.Count > 0)
            {
                sb.Append("  [");
                var names = Components.Keys
                    .OrderBy(t => (int)t)
                    .Select(t => t.ToString().ToLowerInvariant() + ":" + Components[t].Count);
                sb.Append(string.Join(", ", names));
                sb.Append("]");
            }

            return sb.ToString();
        }
    }
}
