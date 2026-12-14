using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CodeWalker.GameFiles
{
    /// <summary>
    /// A small snapshot of what the model viewer needs to find textures without scanning the whole game:
    /// which archive holds each texture dictionary, the dictionary parents (gtxd / vehicles.meta), the HD
    /// dictionary bindings, and each archetype's texture dictionary. It is written to disk after the full
    /// game file cache has been built once, and is used again as long as the game archives haven't changed.
    /// </summary>
    public class TxdIndex
    {
        private const int FileVersion = 1;
        private const uint Magic = 0x58545743; //"CWTX"

        public string Key;
        public string[] RpfPaths = new string[0]; //archives (relative to the game folder) that hold texture dictionaries
        public Dictionary<uint, int> Ytds = new Dictionary<uint, int>(); //texture dictionary name hash -> index in RpfPaths
        public Dictionary<uint, uint> Parents = new Dictionary<uint, uint>(); //child txd -> parent txd
        public Dictionary<uint, uint> Hd = new Dictionary<uint, uint>(); //txd/asset -> HD txd
        public Dictionary<uint, uint> ArchTxd = new Dictionary<uint, uint>(); //archetype -> texture dictionary (only where it differs from the archetype name)


        public static string FilePath
        {
            get
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodeWalker");
                return Path.Combine(dir, "txdindex.bin");
            }
        }


        /// <summary>Identifies the installed game: the size and date of every archive. Null when the folder can't be read.</summary>
        public static string ComputeKey(string gtaFolder, bool gen9)
        {
            try
            {
                if (string.IsNullOrEmpty(gtaFolder) || !Directory.Exists(gtaFolder)) return null;
                var root = gtaFolder.TrimEnd('\\', '/') + "\\";
                var sb = new StringBuilder();
                sb.Append(root.ToLowerInvariant()).Append('|').Append(gen9 ? "g9" : "g8").Append('|').Append(FileVersion);
                var files = new List<string>();
                foreach (var fi in new DirectoryInfo(gtaFolder).EnumerateFiles("*.rpf", SearchOption.AllDirectories))
                {
                    var rel = fi.FullName.Substring(root.Length);
                    if (rel.StartsWith("mods\\", StringComparison.OrdinalIgnoreCase)) continue; //user mods don't invalidate the vanilla index
                    files.Add(rel.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks);
                }
                files.Sort(StringComparer.Ordinal);
                ulong h = 14695981039346656037UL; //FNV-1a, 64 bit
                foreach (var f in files)
                {
                    for (int i = 0; i < f.Length; i++)
                    {
                        h ^= f[i];
                        h *= 1099511628211UL;
                    }
                    h ^= 10;
                    h *= 1099511628211UL;
                }
                sb.Append('|').Append(files.Count).Append('|').Append(h.ToString("x16"));
                return sb.ToString();
            }
            catch
            {
                return null;
            }
        }


        /// <summary>True when the saved index file belongs to this exact game state.</summary>
        public static bool IsCurrent(string key)
        {
            try
            {
                var path = FilePath;
                if (!File.Exists(path) || (key == null)) return false;
                using (var br = new BinaryReader(File.OpenRead(path), Encoding.UTF8))
                {
                    if (br.ReadUInt32() != Magic) return false;
                    if (br.ReadInt32() != FileVersion) return false;
                    return br.ReadString() == key;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Reads the saved index, or returns null if there isn't one for this game as it is installed now.</summary>
        public static TxdIndex Load(string gtaFolder, bool gen9)
        {
            try
            {
                var path = FilePath;
                if (!File.Exists(path)) return null;
                var key = ComputeKey(gtaFolder, gen9);
                if (key == null) return null;

                using (var br = new BinaryReader(new BufferedStream(File.OpenRead(path), 1 << 16), Encoding.UTF8))
                {
                    if (br.ReadUInt32() != Magic) return null;
                    if (br.ReadInt32() != FileVersion) return null;
                    if (br.ReadString() != key) return null; //the game was updated or moved: the index is stale

                    var idx = new TxdIndex();
                    idx.Key = key;
                    int rc = br.ReadInt32();
                    idx.RpfPaths = new string[rc];
                    for (int i = 0; i < rc; i++) idx.RpfPaths[i] = br.ReadString();

                    int n = br.ReadInt32();
                    idx.Ytds = new Dictionary<uint, int>(n);
                    for (int i = 0; i < n; i++)
                    {
                        uint h = br.ReadUInt32();
                        idx.Ytds[h] = br.ReadInt32();
                    }
                    idx.Parents = ReadPairs(br);
                    idx.Hd = ReadPairs(br);
                    idx.ArchTxd = ReadPairs(br);
                    if (br.ReadUInt32() != Magic) return null; //truncated
                    return idx;
                }
            }
            catch
            {
                return null;
            }
        }

        public void Save()
        {
            var path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + ".tmp";
            using (var bw = new BinaryWriter(new BufferedStream(File.Create(tmp), 1 << 16), Encoding.UTF8))
            {
                bw.Write(Magic);
                bw.Write(FileVersion);
                bw.Write(Key ?? "");
                bw.Write(RpfPaths.Length);
                foreach (var p in RpfPaths) bw.Write(p);
                bw.Write(Ytds.Count);
                foreach (var kvp in Ytds)
                {
                    bw.Write(kvp.Key);
                    bw.Write(kvp.Value);
                }
                WritePairs(bw, Parents);
                WritePairs(bw, Hd);
                WritePairs(bw, ArchTxd);
                bw.Write(Magic);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static Dictionary<uint, uint> ReadPairs(BinaryReader br)
        {
            int n = br.ReadInt32();
            var d = new Dictionary<uint, uint>(n);
            for (int i = 0; i < n; i++)
            {
                uint k = br.ReadUInt32();
                d[k] = br.ReadUInt32();
            }
            return d;
        }
        private static void WritePairs(BinaryWriter bw, Dictionary<uint, uint> d)
        {
            bw.Write(d.Count);
            foreach (var kvp in d)
            {
                bw.Write(kvp.Key);
                bw.Write(kvp.Value);
            }
        }

    }
}
