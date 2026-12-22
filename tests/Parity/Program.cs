using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;

// Parity: byte-for-byte guard for the SharpDX -> System.Numerics move.
// For every corpus file it hashes three paths through CodeWalker.Core:
//   xml     the XML export (MetaXml.GetXml) plus every file it writes next to it (textures)
//   import  that XML read back into a binary (XmlMeta.GetData)
//   resave     the binary loaded and saved again (Save()), null where the type has none
//   resavexml  the XML export of that re-saved binary: the values, without padding bytes
// A field that differs between two snapshots of the same build (meta struct padding is not cleared on save,
// so ymap re-saves change from run to run) is marked UNSTABLE by "merge" and skipped by "compare".
// corpus lines: "rpf:<entry path>" (from the GTA folder) or "file:<absolute path>" (loose file)
//
//   Parity corpus   <gtaDir> <out corpus.txt> [extra file...]
//   Parity snapshot <gtaDir> <corpus.txt> <out.json>
//   Parity merge    <a.json> <b.json> <out.json>                two runs of one build -> baseline
//   Parity compare  <gtaDir> <corpus.txt> <expected.json>      exit code = number of differing files
static class Program
{
    static readonly string[] Types = { ".ydr", ".ydd", ".yft", ".ytd", ".ybn", ".ymap", ".ytyp", ".ynd", ".ynv", ".ycd", ".ypt", ".awc", ".rel" };
    const int PerType = 15;

    static int Main(string[] args)
    {
        if (args.Length < 3) { Console.Error.WriteLine("usage: Parity corpus|snapshot|compare <gtaDir> <corpus.txt> [...]"); return -1; }
        var cmd = args[0]; var gta = args[1];
        if (cmd == "corpus") return Corpus(gta, args[2], args.Skip(3).ToArray());
        if (cmd == "snapshot") { var r = Snapshot(gta, args[2]); File.WriteAllText(args[3], JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true })); Console.WriteLine($"{r.Count} files"); return 0; }
        if (cmd == "merge")
        {
            var a = JsonSerializer.Deserialize<Dictionary<string, Hashes>>(File.ReadAllText(args[1]));
            var b = JsonSerializer.Deserialize<Dictionary<string, Hashes>>(File.ReadAllText(args[2]));
            int unstable = 0;
            foreach (var kv in a)
            {
                var o = b[kv.Key]; var x = kv.Value;
                if (x.xml != o.xml) { x.xml = "UNSTABLE"; unstable++; }
                if (x.import != o.import) { x.import = "UNSTABLE"; unstable++; }
                if (x.resave != o.resave) { x.resave = "UNSTABLE"; unstable++; }
                if (x.resavexml != o.resavexml) { x.resavexml = "UNSTABLE"; unstable++; }
            }
            File.WriteAllText(args[3], JsonSerializer.Serialize(new SortedDictionary<string, Hashes>(a, StringComparer.Ordinal), new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"{a.Count} files, {unstable} unstable fields");
            return 0;
        }
        if (cmd == "compare")
        {
            var exp = JsonSerializer.Deserialize<Dictionary<string, Hashes>>(File.ReadAllText(args[3]));
            var got = Snapshot(gta, args[2]);
            int bad = 0;
            foreach (var kv in exp)
            {
                got.TryGetValue(kv.Key, out var g);
                var d = Diff(kv.Value, g);
                if (d != null) { bad++; Console.WriteLine("DIFF " + kv.Key + ": " + d); }
            }
            foreach (var k in got.Keys.Where(k => !exp.ContainsKey(k))) { bad++; Console.WriteLine("NEW " + k); }
            Console.WriteLine(bad == 0 ? $"ALL MATCH ({exp.Count} files)" : $"{bad} DIFFER");
            return bad;
        }
        Console.Error.WriteLine("unknown command " + cmd); return -1;
    }

    public class Hashes { public string xml { get; set; } public string import { get; set; } public string resave { get; set; } public string resavexml { get; set; } }

    static string Diff(Hashes a, Hashes b)
    {
        if (b == null) return "missing";
        var d = new List<string>();
        if (a.xml != "UNSTABLE" && a.xml != b.xml) d.Add("xml");
        if (a.import != "UNSTABLE" && a.import != b.import) d.Add("import");
        if (a.resave != "UNSTABLE" && a.resave != b.resave) d.Add("resave");
        if (a.resavexml != "UNSTABLE" && a.resavexml != b.resavexml) d.Add("resavexml");
        return d.Count == 0 ? null : string.Join(",", d);
    }

    static RpfManager LoadGame(string gta)
    {
        GTA5Keys.LoadFromPath(gta, false, null);
        var m = new RpfManager();
        m.Init(gta, false, s => { }, s => { }, false, true);
        return m;
    }

    static int Corpus(string gta, string outFile, string[] extra)
    {
        var m = LoadGame(gta);
        var lines = new List<string>();
        var all = m.AllRpfs.SelectMany(r => r.AllEntries ?? new List<RpfEntry>()).OfType<RpfFileEntry>().OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var t in Types)
            lines.AddRange(all.Where(e => e.Name.EndsWith(t, StringComparison.OrdinalIgnoreCase)).Take(PerType).Select(e => "rpf:" + e.Path));
        lines.AddRange(extra.Select(f => "file:" + Path.GetFullPath(f)));
        File.WriteAllLines(outFile, lines);
        Console.WriteLine($"{lines.Count} corpus lines");
        return 0;
    }

    static Dictionary<string, Hashes> Snapshot(string gta, string corpusFile)
    {
        var lines = File.ReadAllLines(corpusFile).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
        RpfManager m = lines.Any(l => l.StartsWith("rpf:")) ? LoadGame(gta) : null;
        Dictionary<string, RpfFileEntry> byPath = null;
        if (m != null)
        {
            byPath = new Dictionary<string, RpfFileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in m.AllRpfs) foreach (var e in r.AllEntries ?? new List<RpfEntry>()) if (e is RpfFileEntry fe) byPath[fe.Path] = fe;
        }
        var res = new SortedDictionary<string, Hashes>(StringComparer.Ordinal);
        var tmpRoot = Path.Combine(Path.GetTempPath(), "cw_parity_" + Environment.ProcessId);
        int n = 0;
        foreach (var line in lines)
        {
            n++;
            RpfFileEntry e; byte[] data;
            if (line.StartsWith("rpf:")) { e = byPath[line.Substring(4)]; data = e.File.ExtractFile(e); }
            else { var p = line.Substring(5); data = File.ReadAllBytes(p); e = CreateFileEntry(p, ref data); }
            res[line] = HashOne(e, data, Path.Combine(tmpRoot, n.ToString()));
            if (n % 25 == 0 || Environment.GetEnvironmentVariable("PARITY_TRACE") == "1")
                Console.WriteLine($"  {n}/{lines.Count} {System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 >> 20} MB {line}");
        }
        try { Directory.Delete(tmpRoot, true); } catch { }
        return new Dictionary<string, Hashes>(res);
    }

    static Hashes HashOne(RpfFileEntry e, byte[] data, string dir)
    {
        var h = new Hashes();
        Directory.CreateDirectory(dir);
        string xml = null, fn = null;
        try
        {
            xml = MetaXml.GetXml(e, (byte[])data.Clone(), out fn, dir);
            var sb = new StringBuilder(Sha(Encoding.UTF8.GetBytes(xml ?? "")));
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                sb.Append('|').Append(Path.GetRelativePath(dir, f)).Append('=').Append(Sha(File.ReadAllBytes(f)));
            h.xml = Sha(Encoding.UTF8.GetBytes(sb.ToString()));
        }
        catch (Exception ex) { h.xml = "ERR:" + ex.GetType().Name; }

        if (!string.IsNullOrEmpty(xml) && !string.IsNullOrEmpty(fn))
        {
            try
            {
                var fnl = fn.ToLowerInvariant();
                var fmt = XmlMeta.GetXMLFormat(fnl, out int trim);
                var doc = new XmlDocument(); doc.LoadXml(xml);
                var fpathin = Path.Combine(dir, Path.GetFileNameWithoutExtension(fn.Substring(0, fn.Length - trim)));
                var bin = XmlMeta.GetData(doc, fmt, fpathin);
                h.import = bin == null ? "null" : Sha(bin);
            }
            catch (Exception ex) { h.import = "ERR:" + ex.GetType().Name; }
        }
        else h.import = "noxml";

        byte[] saved = null;
        try { saved = Resave(e, (byte[])data.Clone()); h.resave = saved == null ? null : Sha(saved); }
        catch (Exception ex) { h.resave = "ERR:" + ex.GetType().Name; }
        if (saved != null)
        {
            try
            {
                var d2 = dir + "_resave"; Directory.CreateDirectory(d2);
                var p2 = Path.Combine(d2, e.Name); File.WriteAllBytes(p2, saved);
                var bytes2 = File.ReadAllBytes(p2); var e2 = CreateFileEntry(p2, ref bytes2);
                var x2 = MetaXml.GetXml(e2, bytes2, out _, "");
                h.resavexml = Sha(Encoding.UTF8.GetBytes(x2 ?? ""));
            }
            catch (Exception ex) { h.resavexml = "ERR:" + ex.GetType().Name; }
        }
        return h;
    }

    static readonly Dictionary<string, Type> FileTypes = new Dictionary<string, Type>
    {
        [".ydr"] = typeof(YdrFile), [".ydd"] = typeof(YddFile), [".yft"] = typeof(YftFile), [".ytd"] = typeof(YtdFile),
        [".ybn"] = typeof(YbnFile), [".ymap"] = typeof(YmapFile), [".ytyp"] = typeof(YtypFile), [".ynd"] = typeof(YndFile),
        [".ynv"] = typeof(YnvFile), [".ycd"] = typeof(YcdFile), [".ypt"] = typeof(YptFile), [".rel"] = typeof(RelFile),
        //no .awc: audio has no math types, and re-saving some (brigham.awc) and exporting the result took > 30 GB
    };

    static byte[] Resave(RpfFileEntry e, byte[] data)
    {
        var ext = Path.GetExtension(e.Name).ToLowerInvariant();
        if (!FileTypes.TryGetValue(ext, out var t)) return null;
        var get = typeof(RpfFile).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(mi => mi.Name == "GetFile" && mi.IsGenericMethod && mi.GetParameters().Length == 2).MakeGenericMethod(t);
        var file = get.Invoke(null, new object[] { e, data });
        var save = t.GetMethod("Save", Type.EmptyTypes);
        if (save == null) return null;
        return save.Invoke(file, null) as byte[];
    }

    static RpfFileEntry CreateFileEntry(string path, ref byte[] data)
    {
        var name = Path.GetFileName(path);
        RpfFileEntry e;
        uint rsc7 = (data?.Length > 4) ? BitConverter.ToUInt32(data, 0) : 0;
        if (rsc7 == 0x37435352) { e = RpfFile.CreateResourceFileEntry(ref data, 0); data = ResourceBuilder.Decompress(data); }
        else { var be = new RpfBinaryFileEntry(); be.FileSize = (uint)data.Length; be.FileUncompressedSize = be.FileSize; e = be; }
        e.Name = name; e.NameLower = name.ToLowerInvariant();
        e.NameHash = JenkHash.GenHash(e.NameLower);
        e.ShortNameHash = JenkHash.GenHash(Path.GetFileNameWithoutExtension(e.NameLower));
        e.Path = path;
        return e;
    }

    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
}
