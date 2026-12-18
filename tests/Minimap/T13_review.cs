using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using CodeWalker.Minimap;
using CodeWalker.Project;

// Fixes after the whole-branch review: odd names and paths, loose files over archive entries, unreadable files in the panel,
// the bAlwaysDrawBitmap box, cache eviction, and the focus check that must not freeze the window.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";
    const string Xml = @"H:\modding\stalker-viewer\tools\minimapbuild\minimap.ymt.xml";

    static bool Pump(Func<bool> cond, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); if (cond()) return true; Thread.Sleep(20); }
        Application.DoEvents();
        return cond();
    }
    static MapResource Item(MapResourceKind k, int a, int b, string path, string entryPath = null)
    {
        var name = k == MapResourceKind.VectorTile ? "minimap_" + a + "_" + b + ".ydd" : "minimap_" + a + "_" + b + ".ytd";
        return new MapResource { Kind = k, Name = name, A = a, B = b, Source = MapSource.Project, Path = path, EntryPath = entryPath, Read = () => new byte[0] };
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        var root = Path.Combine(Path.GetTempPath(), "minimap-t13-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // 1. names that cannot be parsed are just not map resources (and don't take the folder with them)
            Check("a number too big for an int: not a resource, no exception", MapResourceClassifier.Classify("minimap_99999999999_0.ytd").Kind == MapResourceKind.Unknown);
            Check("non-ASCII digits: not a resource, no exception", MapResourceClassifier.Classify("minimap_\u0661_\u0662.ytd").Kind == MapResourceKind.Unknown);
            var folder = Path.Combine(root, "stream"); Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "minimap_99999999999_0.ytd"), new byte[20]);
            File.Copy(Path.Combine(Res, "stream", "minimap_2_0.ytd"), Path.Combine(folder, "minimap_2_0.ytd"));
            var set = MapResourceResolver.Build(new[] { folder }, null);
            Check("the good tile of the folder is still found", set.Resolve(MapResourceKind.RadarTile, 2, 0).Source == MapSource.Project);

            // 2. a resource on another drive than the project
            var pf = new ProjectFile { Name = "t", Filepath = Path.Combine(root, "t.cwproj") };
            string other = (Path.GetPathRoot(root).StartsWith("C", StringComparison.OrdinalIgnoreCase) ? @"D:\no-such\a" : @"C:\no-such\a") + "\\minimap_2_0.ytd";
            pf.AddMapResource(other);
            pf.AddMapResource(Path.Combine(folder, "minimap_2_0.ytd"));
            List<string> paths = null; Exception pex = null;
            try { paths = pf.GetMapResourcePaths(); } catch (Exception ex) { pex = ex; }
            Check("a path on another drive comes back whole, the rest is not lost", (pex == null) && paths.Count == 2 && paths.Any(p => string.Equals(p, other, StringComparison.OrdinalIgnoreCase)), pex != null ? pex.Message : string.Join(" | ", paths ?? new List<string>()));
            pf.MapResourceFilenames.Add("bad<>|name\0x");
            try { paths = pf.GetMapResourcePaths(); pex = null; } catch (Exception ex) { pex = ex; }
            Check("a stored entry that can't be a path doesn't break the list", pex == null, pex?.Message);

            // 3. a loose file wins over an archive entry of the same name, in any order
            var loose = Item(MapResourceKind.VectorTile, 3, 5, @"x:\stream\minimap_3_5.ydd");
            var arch = Item(MapResourceKind.VectorTile, 3, 5, @"x:\data\minimap.rpf", @"x:\data\minimap.rpf\minimap_3_5.ydd");
            Check("loose listed first, archive later: the loose file wins", ReferenceEquals(MapResourceSet.FromItems(new[] { loose, arch }).Resolve(MapResourceKind.VectorTile, 3, 5), loose));
            Check("archive first, loose later: the loose file wins", ReferenceEquals(MapResourceSet.FromItems(new[] { arch, loose }).Resolve(MapResourceKind.VectorTile, 3, 5), loose));
            var loose2 = Item(MapResourceKind.VectorTile, 3, 5, @"x:\other\minimap_3_5.ydd");
            Check("two loose files: the last listed wins", ReferenceEquals(MapResourceSet.FromItems(new[] { loose, loose2 }).Resolve(MapResourceKind.VectorTile, 3, 5), loose2));

            // 4. unreadable files are told about
            var ctx = new MapCheckContext
            {
                Resources = MapResourceSet.FromItems(new[] { Item(MapResourceKind.RadarTile, 2, 0, @"x:\a.ytd"), Item(MapResourceKind.PauseTile, 2, 0, @"x:\b.ytd"), Item(MapResourceKind.VectorTile, 3, 5, @"x:\c.ydd"),
                    new MapResource { Kind = MapResourceKind.Archive, Name = "minimap.rpf", Source = MapSource.Project, Path = @"x:\minimap.rpf", Note = "cannot be read: bad header", Read = () => new byte[0] } }),
                TileInfoProvider = r => new MapTileInfo { Error = r.Name + " cannot be read: nope" },
                VectorInfoProvider = r => new MapVectorInfo { Error = r.Name + " cannot be read: nope" },
            };
            var found = MapChecks.Run(ctx);
            Check("radar.unreadable (error)", found.Any(f => f.Id == "radar.unreadable" && f.Level == FindingLevel.Error));
            Check("pause.unreadable (error)", found.Any(f => f.Id == "pause.unreadable" && f.Level == FindingLevel.Error));
            Check("vector.unreadable (error)", found.Any(f => f.Id == "vector.unreadable" && f.Level == FindingLevel.Error));
            var au = found.Where(f => f.Id == "archive.unreadable").ToList();
            Check("archive.unreadable says what it replaces", (au.Count == 1) && (au[0].Level == FindingLevel.Error) && au[0].Text.Contains("bad header"), string.Join("|", au.Select(a => a.Text)));

            // 5. the xml form of minimap.ymt with a BOM
            if (File.Exists(Xml))
            {
                var data = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(File.ReadAllBytes(Xml)).ToArray();
                string err;
                var t = MinimapTunables.Load(new MapResource { Kind = MapResourceKind.Tunables, Name = "minimap.ymt", Source = MapSource.Project, Read = () => data }, out err);
                Check("minimap.ymt as xml with a BOM reads", (t != null) && (t.BitmapStartX == -4140), err);
                var data2 = new byte[] { (byte)'\r', (byte)'\n' }.Concat(File.ReadAllBytes(Xml)).ToArray();
                var t2 = MinimapTunables.Load(new MapResource { Kind = MapResourceKind.Tunables, Name = "minimap.ymt", Source = MapSource.Project, Read = () => data2 }, out err);
                Check("minimap.ymt as xml after blank lines reads", (t2 != null) && (t2.BitmapStartX == -4140), err);
            }

            // 6. the cache lets go of what it evicts, and can grow
            var cache = new TileCache<string>(k => k, 2);
            var ev = new AutoResetEvent(false); cache.Ready += () => ev.Set();
            foreach (var k in new[] { "k1", "k2", "k3" }) { cache.Request(k); ev.WaitOne(2000); }
            var gone = cache.TakeEvicted();
            Check("TakeEvicted gives the evicted value once", (gone.Count == 1) && (gone[0] == "k1") && (cache.TakeEvicted().Count == 0), string.Join(",", gone));
            cache.EnsureCapacity(5);
            foreach (var k in new[] { "k4", "k5", "k6" }) { cache.Request(k); ev.WaitOne(2000); }
            string v;
            Check("EnsureCapacity(5) keeps five", new[] { "k2", "k3", "k4", "k5", "k6" }.All(k => cache.TryGet(k, out v)) && (cache.TakeEvicted().Count == 0));
            cache.EnsureCapacity(1);
            Check("EnsureCapacity never shrinks", cache.TryGet("k2", out v));
            cache.Clear();
            Check("Clear hands the values over for disposal", cache.TakeEvicted().Count == 5);

            // 7. a model that failed is rebuilt, a quiet focus check doesn't rebuild, a changed file does (all off the UI thread)
            var bad = new MapEmuModel(() => { throw new InvalidOperationException("boom"); }, null);
            bad.Rebuild(); Pump(() => bad.Findings.Count > 0 && !bad.Busy, 20000);
            Check("after a failed build FilesChanged says rebuild", bad.FilesChanged() && bad.LastBuildFailed);

            var pf2 = new ProjectFile { Name = "t", Filepath = Path.Combine(root, "t2.cwproj") };
            var f2 = Path.Combine(root, "own"); Directory.CreateDirectory(f2);
            File.Copy(Path.Combine(Res, "stream", "minimap_2_0.ytd"), Path.Combine(f2, "minimap_2_0.ytd"));
            pf2.AddMapResource(f2);
            var m = new MapEmuModel(() => pf2, null);
            int changed = 0; m.Changed += () => Interlocked.Increment(ref changed);
            m.Rebuild(); Pump(() => m.Resources != null && !m.Busy, 30000); Pump(() => false, 200);
            int c0 = changed;
            m.RebuildIfFilesChanged(); Pump(() => false, 800);
            Check("nothing changed: no rebuild", changed == c0, "changed " + (changed - c0));
            File.Copy(Path.Combine(Res, "stream", "minimap_2_1.ytd"), Path.Combine(f2, "minimap_2_1.ytd"));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            m.RebuildIfFilesChanged();
            long returned = sw.ElapsedMilliseconds;
            Check("a new file: rebuilt, and the call itself returns at once", Pump(() => changed > c0 && !m.Busy, 20000) && (returned < 250), "returned in " + returned + " ms");
            Check("the new tile is in the set", m.Resources.Resolve(MapResourceKind.RadarTile, 2, 1).Source == MapSource.Project);

            // 8. the bAlwaysDrawBitmap box follows the values (vanilla: off), and a local choice survives a rebuild
            var form = new MapEmuForm(m);
            form.Show();
            Pump(() => !m.Busy, 20000); Pump(() => false, 300);
            Check("vanilla values: canvas and checkbox agree (off)", !form.Radar.AlwaysDrawBitmap && !form.AlwaysCheck.Checked, form.Radar.AlwaysDrawBitmap + " / " + form.AlwaysCheck.Checked);
            form.AlwaysCheck.Checked = true;
            Check("ticking the box turns it on in the canvas", form.Radar.AlwaysDrawBitmap);
            m.Rebuild(); Pump(() => !m.Busy, 20000); Pump(() => false, 300);
            Check("a rebuild keeps the local choice", form.Radar.AlwaysDrawBitmap && form.AlwaysCheck.Checked);
            form.Close();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
        Environment.Exit(fails == 0 ? 0 : 1);
        return 0;
    }
}
