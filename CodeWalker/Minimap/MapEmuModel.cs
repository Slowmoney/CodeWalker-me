using CodeWalker.GameFiles;
using CodeWalker.Project;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CodeWalker.Minimap
{
    /// <summary>
    /// What the map emulator window shows: the set of resources, the tunables and the "what is needed" findings. They are built on a worker
    /// thread and swapped in whole, so the window never waits for them; <see cref="Changed"/> says a new snapshot is there (raised on the worker thread).
    /// </summary>
    public sealed class MapEmuModel
    {
        private readonly Func<ProjectFile> project;
        private readonly GameFileCache game;
        private readonly object sync = new object();
        private bool busy, again;
        private volatile string stamp = "";
        private Snapshot pending;
        /// <summary>The last build threw (the findings say what): the next focus check rebuilds even if no file changed.</summary>
        public volatile bool LastBuildFailed;

        /// <summary>What a build reads of the project, copied on the caller's (UI) thread: the worker never walks lists the UI may be editing.</summary>
        private sealed class Snapshot
        {
            public ProjectFile Project;
            public List<string> Paths = new List<string>();
            public List<YmapFile> Ymaps = new List<YmapFile>();
            public List<YtypFile> Ytyps = new List<YtypFile>();
            public Exception Error;
        }
        private Snapshot Take()
        {
            var s = new Snapshot();
            try
            {
                s.Project = project();
                if (s.Project != null)
                {
                    s.Paths = s.Project.GetMapResourcePaths();
                    s.Ymaps = s.Project.YmapFiles.ToList();
                    s.Ytyps = s.Project.YtypFiles.ToList();
                }
            }
            catch (Exception ex) { s.Error = ex; }
            return s;
        }

        public volatile MapResourceSet Resources;
        public volatile MinimapTunables Tunables = MinimapTunables.Vanilla;
        public volatile IReadOnlyList<MapFinding> Findings = new MapFinding[0];
        public volatile MapZoomData Zoom;
        public volatile IReadOnlyList<MapInterior> Interiors = new MapInterior[0];
        public volatile bool ProjectTunables;
        public bool Busy { get { lock (sync) return busy; } }
        public event Action Changed;

        public MapEmuModel(Func<ProjectFile> project, GameFileCache game)
        {
            this.project = project;
            this.game = game;
        }

        public ProjectFile Project { get { try { return project(); } catch (Exception) { return null; } } }
        public GameFileCache Game { get { return game; } }

        /// <summary>Builds a new snapshot in the background. Asked again while it runs, it runs once more afterwards.</summary>
        public void Rebuild() { StartBuild(Take()); }

        /// <summary>
        /// The window got focus: looks at the listed files on a worker thread and rebuilds when something changed (or the last build failed).
        /// Returns at once; nothing happens while a build is running.
        /// </summary>
        public void RebuildIfFilesChanged()
        {
            if (Busy) return;
            var snap = Take();
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { if (LastBuildFailed || (StampOf(snap.Paths) != stamp)) StartBuild(snap); }
                catch (Exception) { }
            });
        }

        private void StartBuild(Snapshot snap)
        {
            lock (sync)
            {
                pending = snap;
                if (busy) { again = true; return; }
                busy = true;
            }
            var th = new Thread(Work) { IsBackground = true, Name = "Map emulator", Priority = ThreadPriority.BelowNormal };
            th.Start();
        }

        private void Work()
        {
            while (true)
            {
                Snapshot snap;
                lock (sync) { snap = pending; }
                try { Build(snap); LastBuildFailed = false; }
                catch (Exception ex)
                {
                    LastBuildFailed = true;
                    Findings = new[] { new MapFinding { Id = "rebuild.failed", Level = FindingLevel.Error, Text = "the map resources could not be examined: " + ex.Message } };
                    if (Resources == null) Resources = MapResourceSet.FromItems(new MapResource[0]);
                }
                var handler = Changed;
                try { if (handler != null) handler(); } catch (Exception) { }
                lock (sync)
                {
                    if (!again) { busy = false; return; }
                    again = false;
                }
            }
        }

        private void Build(Snapshot snap)
        {
            if (snap.Error != null) throw snap.Error;
            var pf = snap.Project;
            var paths = snap.Paths;
            var newStamp = StampOf(paths); //taken before the files are read, kept only if the build succeeds
            var g = ((game != null) && game.IsInited) ? game : null;
            var set = MapResourceResolver.Build(paths, g);

            var ctx = new MapCheckContext { Resources = set, Game = g };
            var extra = new List<MapFinding>();

            var ymt = set.Resolve(MapResourceKind.Tunables, 0, 0);
            if (ymt.Source != MapSource.Missing)
            {
                string err;
                var t = MinimapTunables.Load(ymt, out err);
                if (t != null) { ctx.Tunables = t; ctx.ProjectTunables = true; } else ctx.TunablesError = err;
            }
            var zoom = set.Resolve(MapResourceKind.ZoomData, 0, 0);
            if (zoom.Source != MapSource.Missing)
            {
                string err;
                ctx.Zoom = MapZoomData.Load(zoom, out err);
                if (ctx.Zoom == null) ctx.ZoomError = err;
            }
            if (pf != null)
            {
                ctx.Ymaps = snap.Ymaps;
                ctx.Ytyps = snap.Ytyps;
                ctx.Area = MapChecks.AreaOf(ctx.Ymaps);
            }

            if (paths.Count == 0)
                extra.Add(new MapFinding { Id = "resources.none", Level = FindingLevel.Info, Text = "no map resources in the project: add files or folders (minimap_*.ytd, minimap_*_*.ydd, minimap.ymt, mapZoomData.meta, int*.gfx, or the archives minimap.rpf / scaleform_web.rpf)" });
            foreach (var ig in set.Ignored)
                extra.Add(new MapFinding { Id = "resources.ignored", Level = FindingLevel.Info, Text = "not a map resource, skipped: " + ig });
            if (g == null)
                extra.Add(new MapFinding { Id = "game.not-ready", Level = FindingLevel.Info, Text = "the game files are not loaded: the game's own tiles can't be used as a fallback or for comparison" });

            var findings = extra.Concat(MapChecks.Run(ctx)).ToList();

            Interiors = ctx.Interiors;
            Tunables = ctx.Tunables;
            ProjectTunables = ctx.ProjectTunables;
            Zoom = ctx.Zoom;
            Resources = set;
            Findings = findings;
            stamp = newStamp;
        }

        /// <summary>True when a file or folder of the list has changed on disk since the last build (time or size).</summary>
        public bool FilesChanged()
        {
            try
            {
                if (LastBuildFailed) return true;
                var pf = project();
                var paths = (pf != null) ? pf.GetMapResourcePaths() : new List<string>();
                return StampOf(paths) != stamp;
            }
            catch (Exception) { return false; }
        }

        private static string StampOf(List<string> paths)
        {
            var sb = new StringBuilder();
            foreach (var p in paths)
            {
                try
                {
                    if (Directory.Exists(p))
                    {
                        sb.Append(p).Append('|');
                        foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories)) { var fi = new FileInfo(f); sb.Append(f).Append(fi.LastWriteTimeUtc.Ticks).Append(fi.Length).Append(';'); }
                    }
                    else if (File.Exists(p)) { var fi = new FileInfo(p); sb.Append(p).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append(fi.Length).Append(';'); }
                    else sb.Append(p).Append("|gone;");
                }
                catch (Exception) { sb.Append(p).Append("|?;"); }
            }
            return sb.ToString();
        }
    }
}
