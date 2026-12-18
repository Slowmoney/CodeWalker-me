using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Minimap;
using CodeWalker.Project;

// Interior floor plans: int<hash>.gfx for every MLO of the project, and the rules that tell what is wrong with them.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static string Fixture(string name)
    {
        foreach (var d in new[] { @"H:\modding\CodeWalker-me\tests\Minimap\fixtures", Path.Combine(Environment.CurrentDirectory, "tests", "Minimap", "fixtures") })
            if (File.Exists(Path.Combine(d, name))) return Path.Combine(d, name);
        throw new FileNotFoundException(name);
    }
    const uint VanHash = 1428674261, MjHash = 3225121564;

    static MloArchetype Mlo(uint hash, params int[] floors)
    {
        var a = new MloArchetype();
        a._BaseArchetypeDef.name = new MetaHash(hash);
        a.Hash = new MetaHash(hash);
        a.rooms = floors.Select(f => new MCMloRoomDef { _Data = new CMloRoomDef { floorId = f } }).ToArray();
        return a;
    }
    static YtypFile Ytyp(params MloArchetype[] mlos) { return new YtypFile { AllArchetypes = mlos.Cast<Archetype>().ToArray() }; }
    static MapResource Movie(uint hash, byte[] data, string path = null)
    {
        return new MapResource { Kind = MapResourceKind.InteriorMovie, Name = "int" + hash + ".gfx", Hash = hash, Source = MapSource.Project, Path = path ?? ("x:\\int" + hash + ".gfx"), Read = () => data };
    }
    static MapCheckContext Ctx(IEnumerable<MapResource> items, params YtypFile[] ytyps)
    {
        var c = new MapCheckContext { Resources = MapResourceSet.FromItems(items), Tunables = MinimapTunables.Vanilla };
        c.Ytyps = ytyps.ToList();
        return c;
    }
    static List<MapFinding> Ids(MapCheckContext c, string prefix) { return MapChecks.Run(c).Where(f => f.Id.StartsWith(prefix)).ToList(); }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        var van = File.ReadAllBytes(Fixture("int1428674261.gfx"));
        var mj = File.ReadAllBytes(Fixture("int3225121564.gfx"));

        // the game's own and Majestic's real movies with MLOs of the same hash and floors
        var ok = Ctx(new[] { Movie(VanHash, van), Movie(MjHash, mj) }, Ytyp(Mlo(VanHash, 0, 1, 2), Mlo(MjHash, -1, 0, 1, 2, 3)));
        var all = MapChecks.Run(ok);
        Check("two real movies: no interior finding at all", !all.Any(f => f.Id.StartsWith("interior.") && f.Level != FindingLevel.Info), string.Join("; ", all.Where(f => f.Id.StartsWith("interior.")).Select(f => f.Id + ": " + f.Text)));

        // the reader
        var info = MapInteriors.Read(Movie(VanHash, van));
        Check("reader: label, clip, floors, the game call", (info.Error == null) && info.Labels.Contains("INT" + VanHash) && info.HasInteriorClip && info.Levels.SetEquals(new[] { "level_0", "level_1", "level_2" }) && info.GameCalls.Any(c => c.StartsWith("INTERIOR_IS_LOADED(3,")), info.Error + " labels=" + string.Join(",", info.Labels) + " levels=" + string.Join(",", info.Levels) + " calls=" + string.Join(",", info.GameCalls));
        var infoMj = MapInteriors.Read(Movie(MjHash, mj));
        Check("reader: underground level_u1 is read", infoMj.Levels.Contains("level_u1"), string.Join(",", infoMj.Levels));
        Check("level names: 0 -> level_0, 2 -> level_2, -1 -> level_u1", (MapInteriors.LevelName(0) == "level_0") && (MapInteriors.LevelName(2) == "level_2") && (MapInteriors.LevelName(-1) == "level_u1"));

        // the list of interiors
        var set = MapResourceSet.FromItems(new[] { Movie(VanHash, van) });
        var list = MapInteriors.Of(new[] { Ytyp(Mlo(VanHash, 0, 1, 2, 2), Mlo(555, 0)) }, set);
        Check("Of: one entry per MLO, floors without repeats", (list.Count == 2) && list[0].Floors.SequenceEqual(new[] { 0, 1, 2 }) && (list[0].Hash == VanHash), list.Count + " " + string.Join(",", list.SelectMany(l => l.Floors)));
        Check("Of: a missing movie is a Missing resource", list[1].Movie.Source == MapSource.Missing);
        Check("Of: nothing in, nothing out", MapInteriors.Of(new YtypFile[0], set).Count == 0 && MapInteriors.Of(null, set).Count == 0);

        // ResolveInterior
        Check("ResolveInterior: the project's movie", set.ResolveInterior(VanHash).Source == MapSource.Project);
        Check("ResolveInterior: unknown hash -> Missing named after the hash", (set.ResolveInterior(7).Source == MapSource.Missing) && (set.ResolveInterior(7).Name == "int7.gfx"));

        // missing movie
        var miss = Ids(Ctx(new MapResource[0], Ytyp(Mlo(VanHash, 0))), "interior.missing-gfx");
        Check("interior.missing-gfx: an MLO with no movie is an error", (miss.Count == 1) && (miss[0].Level == FindingLevel.Error) && miss[0].Text.Contains("int" + VanHash + ".gfx"), string.Join("|", miss.Select(m => m.Text)));

        // a movie of another interior under this name
        var wrong = Ids(Ctx(new[] { Movie(555, van) }, Ytyp(Mlo(555, 0, 1, 2))), "interior.label");
        Check("interior.label: the movie carries another frame label", (wrong.Count == 1) && (wrong[0].Level == FindingLevel.Error), string.Join("|", wrong.Select(m => m.Text)));

        // no call
        var nocall = Ctx(new[] { Movie(VanHash, van) }, Ytyp(Mlo(VanHash, 0, 1, 2)));
        nocall.InteriorInfoProvider = r => { var i = MapInteriors.Read(r); i.GameCalls.Clear(); return i; };
        var nc = Ids(nocall, "interior.call");
        Check("interior.call: no INTERIOR_IS_LOADED(3, ...)", (nc.Count == 1) && (nc[0].Level == FindingLevel.Error));

        // no clip
        var noclip = Ctx(new[] { Movie(VanHash, van) }, Ytyp(Mlo(VanHash, 0, 1, 2)));
        noclip.InteriorInfoProvider = r => { var i = MapInteriors.Read(r); i.HasInteriorClip = false; return i; };
        Check("interior.clip: no 'interior' clip", Ids(noclip, "interior.clip").Count == 1);

        // floors
        var fl = Ids(Ctx(new[] { Movie(VanHash, van) }, Ytyp(Mlo(VanHash, 0, 1, 2, 5, -3))), "interior.floors");
        Check("interior.floors: floor 5 and -3 have no level clip (warnings)", fl.Count == 2 && fl.All(f => f.Level == FindingLevel.Warning), string.Join("|", fl.Select(m => m.Text)));

        // unsupported
        var un = Ctx(new[] { Movie(VanHash, van) }, Ytyp(Mlo(VanHash, 0, 1, 2)));
        un.InteriorInfoProvider = r => { var i = MapInteriors.Read(r); i.PlayerNotes.Add("(not a function: foo)"); return i; };
        var uns = Ids(un, "interior.unsupported");
        Check("interior.unsupported: the player's notes are shown as info", (uns.Count == 1) && (uns[0].Level == FindingLevel.Info));

        // junk: unreadable, and the run goes on
        var junk = Ctx(new[] { Movie(VanHash, new byte[100]) }, Ytyp(Mlo(VanHash, 0, 1, 2)));
        var un2 = Ids(junk, "interior.unreadable");
        Check("interior.unreadable: junk bytes", (un2.Count == 1) && (un2[0].Level == FindingLevel.Error), string.Join("|", un2.Select(m => m.Text)));
        Check("junk: no other interior rule trips on it", Ids(junk, "interior.").All(f => f.Id == "interior.unreadable"), string.Join(",", Ids(junk, "interior.").Select(f => f.Id)));

        // registration: needs a content.xml next to it
        var root = Path.Combine(Path.GetTempPath(), "minimap-t12-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var gfx = Path.Combine(root, "int" + VanHash + ".gfx");
            File.WriteAllBytes(gfx, van);
            Check("registration: silent without content.xml", Ids(Ctx(new[] { Movie(VanHash, van, gfx) }, Ytyp(Mlo(VanHash, 0, 1, 2))), "interior.registration").Count == 0);
            File.WriteAllText(Path.Combine(root, "content.xml"), "<CDataFileMgr__ContentsOfDataFileXml><dataFiles><Item><filename>dlc/other.rpf</filename><fileType>RPF_FILE</fileType></Item></dataFiles></CDataFileMgr__ContentsOfDataFileXml>");
            var reg = Ids(Ctx(new[] { Movie(VanHash, van, gfx) }, Ytyp(Mlo(VanHash, 0, 1, 2))), "interior.registration");
            Check("registration: content.xml that doesn't name the movie -> warning, assumption", (reg.Count == 1) && (reg[0].Level == FindingLevel.Warning) && reg[0].Assumption, string.Join("|", reg.Select(m => m.Text)));
            File.WriteAllText(Path.Combine(root, "content.xml"), "<x><filename>int" + VanHash + ".gfx</filename><fileType>RPF_FILE</fileType></x>");
            Check("registration: silent once the movie is named", Ids(Ctx(new[] { Movie(VanHash, van, gfx) }, Ytyp(Mlo(VanHash, 0, 1, 2))), "interior.registration").Count == 0);
        }
        finally { try { Directory.Delete(root, true); } catch { } }

        // the window: the Interior tab lists the MLOs of the project and plays the movie
        var pf = new ProjectFile { Name = "t", Filepath = Path.Combine(Path.GetTempPath(), "t12.cwproj") };
        pf.YtypFiles.Add(Ytyp(Mlo(VanHash, 0, 1, 2)));
        var vanFile = Path.Combine(Path.GetTempPath(), "int" + VanHash + ".gfx");
        File.WriteAllBytes(vanFile, van);
        try
        {
            pf.AddMapResource(vanFile);
            var model = new MapEmuModel(() => pf, null);
            var form = new MapEmuForm(model);
            form.Show();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 30000) { Application.DoEvents(); System.Threading.Thread.Sleep(20); if ((model.Resources != null) && !model.Busy) break; }
            Application.DoEvents(); System.Threading.Thread.Sleep(200); Application.DoEvents();
            Check("model lists the interior", (model.Interiors != null) && (model.Interiors.Count == 1) && (model.Interiors[0].Hash == VanHash));
            Check("the Interior tab shows it", form.InteriorList.Items.Count == 1, "items " + form.InteriorList.Items.Count);
            form.Tabs.SelectedIndex = 2; Application.DoEvents();   //the list is only live once its tab is shown; wide enough for the plan beside the lists
            form.InteriorList.Items[0].Selected = true;
            Application.DoEvents();
            sw.Restart();
            while ((sw.ElapsedMilliseconds < 5000) && !form.InteriorLog.Text.Contains("INTERIOR_IS_LOADED")) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Check("selecting it plays the movie: the game call is in the log", form.InteriorLog.Text.Contains("INTERIOR_IS_LOADED(3,"), form.InteriorLog.Text);
            Check("the floors are listed", form.InteriorFloors.Items.Count == 3, "floors " + form.InteriorFloors.Items.Count);
            Check("the first floor is switched on by itself", form.InteriorFloors.SelectedIndex == 0, "selected " + form.InteriorFloors.SelectedIndex);
            Func<int> ink = () =>
            {
                var v = form.InteriorView;
                using (var bmp = new System.Drawing.Bitmap(v.Width, v.Height))
                {
                    v.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, v.Width, v.Height));
                    int n = 0;
                    for (int y = 0; y < bmp.Height; y += 2) for (int x = 0; x < bmp.Width; x += 2) { var c = bmp.GetPixel(x, y); if (Math.Abs(c.R - 40) + Math.Abs(c.G - 40) + Math.Abs(c.B - 40) > 12) n++; }
                    return n;
                }
            };
            int first = ink();
            Check("the window shows the plan (not an empty dark panel)", first > 300, "ink " + first);
            form.InteriorFloors.SelectedIndex = 1; Application.DoEvents();
            int second = ink();
            Check("picking another floor changes the picture", (second > 100) && (second != first), "ink " + second + " vs " + first);
            form.Close();
        }
        finally { try { File.Delete(vanFile); } catch { } }
        Environment.Exit(fails == 0 ? 0 : 1);
        return 0;
    }
}
