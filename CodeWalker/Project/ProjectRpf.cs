using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeWalker.Project
{
    /// <summary>
    /// Lets project files live inside RPF archives (eg. a dlc.rpf). Such a file has a "virtual" path made of the
    /// archive's real path followed by the path inside the archive, eg. C:\mods\dlc.rpf\x64\levels\a.ymap
    /// (nested archives work the same way). Reading extracts it from the archive in the same format as a loose file,
    /// writing puts it back into the archive.
    /// </summary>
    public static class ProjectRpf
    {
        private class Source
        {
            public RpfFile Rpf;
            public string Dir;      //folder containing the archive
            public string TopName;  //file name of the archive
            public Dictionary<string, RpfFileEntry> Entries = new Dictionary<string, RpfFileEntry>(); //by lowercase path inside the rpf structure
        }

        private static readonly object sync = new object();
        private static readonly Dictionary<string, Source> sources = new Dictionary<string, Source>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> backedUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);


        /// <summary>Forget the scanned archives, they're re-scanned from disk on next use.</summary>
        public static void Invalidate()
        {
            lock (sync)
            {
                sources.Clear();
            }
        }

        /// <summary>Splits a virtual path into the real archive path and the path inside it.</summary>
        public static bool TrySplit(string path, out string rpfPath, out string inner)
        {
            rpfPath = null;
            inner = null;
            if (string.IsNullOrEmpty(path)) return false;
            int from = 0;
            while (from < path.Length)
            {
                int i = path.IndexOf(".rpf\\", from, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return false;
                var cand = path.Substring(0, i + 4);
                if (File.Exists(cand))
                {
                    rpfPath = cand;
                    inner = path.Substring(i + 5);
                    return true;
                }
                from = i + 5;
            }
            return false;
        }

        public static bool IsVirtualPath(string path)
        {
            string r, i;
            return !File.Exists(path) && TrySplit(path, out r, out i);
        }

        private static Source GetSource(string rpfPath)
        {
            lock (sync)
            {
                Source src;
                if (sources.TryGetValue(rpfPath, out src)) return src;

                var name = Path.GetFileName(rpfPath);
                var rpf = new RpfFile(rpfPath, name);
                rpf.ScanStructure(s => { }, e => { });
                if (rpf.LastException != null)
                {
                    throw new InvalidDataException("Couldn't read archive " + rpfPath + ": " + rpf.LastException.Message);
                }

                src = new Source { Rpf = rpf, TopName = name, Dir = Path.GetDirectoryName(rpfPath) };
                var stack = new Stack<RpfFile>();
                stack.Push(rpf);
                while (stack.Count > 0)
                {
                    var r = stack.Pop();
                    if (r.AllEntries != null)
                    {
                        foreach (var e in r.AllEntries)
                        {
                            var fe = e as RpfFileEntry;
                            if ((fe != null) && !string.IsNullOrEmpty(fe.Path)) src.Entries[fe.Path.ToLowerInvariant()] = fe;
                        }
                    }
                    if (r.Children != null) foreach (var c in r.Children) stack.Push(c);
                }
                sources[rpfPath] = src;
                return src;
            }
        }

        private static bool TryFind(string path, out Source src, out RpfFileEntry entry, out string rpfPath)
        {
            src = null;
            entry = null;
            string inner;
            if (!TrySplit(path, out rpfPath, out inner)) return false;
            src = GetSource(rpfPath);
            var key = (src.TopName + "\\" + inner).ToLowerInvariant();
            return src.Entries.TryGetValue(key, out entry);
        }

        /// <summary>
        /// How much memory the file takes once it is loaded, as the game itself counts it (the sizes in the resource header),
        /// without reading or unpacking it. Works for loose files and for files inside archives. 0 when unknown.
        /// </summary>
        public static long GetLoadedSize(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var head = new byte[16];
                    using (var fs = File.OpenRead(path))
                    {
                        if (fs.Read(head, 0, 16) == 16 && BitConverter.ToUInt32(head, 0) == 0x37435352) //RSC7
                        {
                            var re = new RpfResourceFileEntry { SystemFlags = BitConverter.ToUInt32(head, 8), GraphicsFlags = BitConverter.ToUInt32(head, 12) };
                            return (long)re.SystemSize + re.GraphicsSize;
                        }
                        return fs.Length * 3;
                    }
                }
                Source src; RpfFileEntry entry; string rpfPath;
                if (!TryFind(path, out src, out entry, out rpfPath)) return 0;
                var res = entry as RpfResourceFileEntry;
                if (res != null) return (long)res.SystemSize + res.GraphicsSize;
                var bin = entry as RpfBinaryFileEntry;
                if (bin != null) return Math.Max(bin.FileUncompressedSize, bin.FileSize) ;
                return entry.GetFileSize();
            }
            catch
            {
                return 0;
            }
        }

        public static bool Exists(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (File.Exists(path)) return true;
            try
            {
                Source src; RpfFileEntry entry; string rpfPath;
                return TryFind(path, out src, out entry, out rpfPath);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// The data as a valid deflate stream made of "stored" (not compressed) blocks. The loaders want the same layout as a loose resource file (RSC7 header
        /// and deflated data) and inflate it straight away, so deflating it properly only to inflate it again was most of the cost of reading from an archive.
        /// </summary>
        private static byte[] Stored(byte[] data)
        {
            const int block = 65535;
            int blocks = Math.Max(1, (data.Length + block - 1) / block);
            var res = new byte[data.Length + blocks * 5];
            int o = 0;
            for (int i = 0, pos = 0; i < blocks; i++)
            {
                int len = Math.Min(block, data.Length - pos);
                res[o++] = (byte)((i == blocks - 1) ? 1 : 0);   //BFINAL, BTYPE 00 (stored)
                res[o++] = (byte)(len & 0xFF);
                res[o++] = (byte)(len >> 8);
                res[o++] = (byte)(~len & 0xFF);
                res[o++] = (byte)((~len >> 8) & 0xFF);
                Buffer.BlockCopy(data, pos, res, o, len);
                o += len;
                pos += len;
            }
            return res;
        }

        public static byte[] ReadAllBytes(string path)
        {
            if (File.Exists(path)) return File.ReadAllBytes(path);

            Source src; RpfFileEntry entry; string rpfPath;
            if (!TryFind(path, out src, out entry, out rpfPath))
            {
                return File.ReadAllBytes(path); //throws the usual file-not-found exception
            }

            var owner = entry.File ?? src.Rpf;
            var data = owner.ExtractFile(entry);
            if (data == null)
            {
                throw new InvalidDataException("Couldn't extract " + path + (owner.LastException != null ? ": " + owner.LastException.Message : ""));
            }

            var res = entry as RpfResourceFileEntry;
            if (res != null)
            {
                //give it the same layout as a loose resource file: RSC7 header + compressed data
                data = ResourceBuilder.AddResourceHeader(res, Stored(data));
            }
            return data;
        }

        /// <summary>
        /// Writes the file: to disk as usual, or back into its archive when the path points inside an RPF.
        /// The archive is backed up (name.rpf.bak, once, never overwritten) before the first write.
        /// </summary>
        /// <param name="confirmEncryption">asked before an archive that doesn't use OPEN encryption gets converted to it</param>
        public static void WriteAllBytes(string path, byte[] data, Func<RpfFile, bool> confirmEncryption)
        {
            string rpfPath, inner;
            if (File.Exists(path) || !TrySplit(path, out rpfPath, out inner))
            {
                File.WriteAllBytes(path, data);
                return;
            }

            lock (sync)
            {
                //re-scan right before writing, the archive may have been changed since it was opened (by another tool, or by an earlier save)
                sources.Remove(rpfPath);
                var src = GetSource(rpfPath);
                RpfFileEntry entry;
                if (!src.Entries.TryGetValue((src.TopName + "\\" + inner).ToLowerInvariant(), out entry))
                {
                    throw new FileNotFoundException("The file is no longer inside the archive: " + path);
                }

                var rpf = entry.File;
                var dir = entry.Parent;
                if ((rpf == null) || (dir == null)) throw new InvalidOperationException("Can't find the folder of " + path + " inside the archive");

                if (!RpfFile.IsValidEncryption(rpf))
                {
                    if ((confirmEncryption != null) && !confirmEncryption(rpf)) throw new OperationCanceledException("Saving cancelled");
                }

                var bak = rpfPath + ".bak";
                if (backedUp.Add(rpfPath) && !File.Exists(bak))
                {
                    File.Copy(rpfPath, bak);
                }

                if (!RpfFile.IsValidEncryption(rpf))
                {
                    RpfFile.EnsureValidEncryption(rpf, f => true);
                }

                RpfFile.CreateFile(dir, entry.Name, data);

                sources.Remove(rpfPath); //structure changed, re-scan on next use
            }
        }

        /// <summary>Virtual paths of all files inside the archive that pass the filter (given the file name).</summary>
        public static List<string> EnumerateFiles(string rpfPath, Func<string, bool> accept)
        {
            var src = GetSource(rpfPath);
            var res = new List<string>();
            var top = src.TopName.ToLowerInvariant() + "\\";
            foreach (var kv in src.Entries.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var fe = kv.Value;
                if (fe.Name == null) continue;
                if (!accept(fe.Name)) continue;
                var rel = kv.Key;
                if (!rel.StartsWith(top)) continue;
                int li = rel.LastIndexOf('\\');
                var folder = (li >= top.Length) ? rel.Substring(top.Length, li - top.Length) : "";
                var vpath = src.Dir + "\\" + src.TopName + (folder.Length > 0 ? "\\" + folder : "") + "\\" + fe.Name;
                res.Add(vpath);
            }
            return res;
        }
    }
}
