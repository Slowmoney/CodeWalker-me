using CodeWalker.GameFiles;
using CodeWalker.World;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace CodeWalker.Project.Panels
{
    public partial class ProjectExplorerPanel : ProjectPanel
    {
        public ProjectForm ProjectForm { get; set; }
        public ProjectFile CurrentProjectFile { get; set; }

        private bool inDoubleClick = false; //used in disabling double-click to expand tree nodes
        private List<TreeNode> SelectedNodes = new List<TreeNode>();

        //Nodes can be filled in when they are first opened: a project with thousands of files has far too many tree nodes to create up front.
        private readonly Dictionary<TreeNode, Action> lazyFill = new Dictionary<TreeNode, Action>();
        private const string LazyPlaceholderName = "\u0001lazy";
        private const int LazyCategoryThreshold = 300; //file lists longer than this are split into pages
        private const int AutoExpandMax = 25; //file lists up to this size are built at once (collapsed); everything else is built when it is opened
        private int revealing; //> 0 while a lookup may build the nodes on the way to an item (selecting, revealing); otherwise lookups only see what is built

        private void LazyChildren(TreeNode node, Action fill)
        {
            var ph = node.Nodes.Add("...");
            ph.Name = LazyPlaceholderName;
            lazyFill[node] = fill;
        }
        private void EnsureFilled(TreeNode node)
        {
            if (node == null) return;
            Action fill;
            if (!lazyFill.TryGetValue(node, out fill)) return;
            lazyFill.Remove(node);
            ProjectTreeView.BeginUpdate();
            try
            {
                foreach (var ph in node.Nodes.Find(LazyPlaceholderName, false)) ph.Remove();
                fill();
            }
            finally
            {
                ProjectTreeView.EndUpdate();
            }
        }
        //a few items are built right away (left collapsed: the user opens what they want); anything longer is only built when the user opens it
        private void FillOrDefer(TreeNode node, int count, Action fill)
        {
            if (count > AutoExpandMax)
            {
                LazyChildren(node, fill);
            }
            else
            {
                fill();
            }
        }

        //Lists of thousands of files (all the ymaps of the game map) are split into pages: creating a tree node costs a fraction of a
        //millisecond, so 10 000 of them in one go froze the window for many seconds. Only the page that holds the wanted file is built.
        private const int FileGroupSize = 200;
        private sealed class BigFileList
        {
            public System.Collections.IList Files;
            public Action<TreeNode, int, int> Fill;
        }
        private readonly Dictionary<TreeNode, BigFileList> bigLists = new Dictionary<TreeNode, BigFileList>();

        private void FillFileCategory(TreeNode cat, System.Collections.IList files, Action<TreeNode, int, int> fill, Func<int, string> nameAt)
        {
            if (files.Count <= AutoExpandMax)
            {
                fill(cat, 0, files.Count);
                return;
            }
            if (files.Count <= LazyCategoryThreshold)
            {
                LazyChildren(cat, () => fill(cat, 0, files.Count));
                return;
            }
            bigLists[cat] = new BigFileList { Files = files, Fill = fill };
            LazyChildren(cat, () =>
            {
                for (int start = 0; start < files.Count; start += FileGroupSize)
                {
                    int s0 = start;
                    int e0 = Math.Min(files.Count, start + FileGroupSize);
                    var gn = cat.Nodes.Add(nameAt(s0) + " ... " + nameAt(e0 - 1) + "  [" + (s0 + 1) + "-" + e0 + "]");
                    gn.Name = "FileGroup";
                    LazyChildren(gn, () => fill(gn, s0, e0));
                }
            });
        }

        //finds the tree node of a file in a file category. build=false: only if its page has already been built (nothing is created)
        private TreeNode FindFileNode(TreeNode cat, object file, bool build)
        {
            if (cat == null || file == null) return null;
            BigFileList big;
            if (bigLists.TryGetValue(cat, out big))
            {
                int idx = big.Files.IndexOf(file);
                if (idx < 0) return null;
                if (build) EnsureFilled(cat);
                else if (lazyFill.ContainsKey(cat)) return null;
                int gi = idx / FileGroupSize;
                if (gi >= cat.Nodes.Count) return null;
                var gn = cat.Nodes[gi];
                if (build) EnsureFilled(gn);
                else if (lazyFill.ContainsKey(gn)) return null;
                for (int i = 0; i < gn.Nodes.Count; i++)
                {
                    if (gn.Nodes[i].Tag == file) return gn.Nodes[i];
                }
                return null;
            }
            for (int i = 0; i < cat.Nodes.Count; i++)
            {
                if (cat.Nodes[i].Tag == file) return cat.Nodes[i];
            }
            return null;
        }

        //Long child lists (thousands of entities or LOD lights of one ymap) are built a little at a time from a timer, in slices of a few
        //milliseconds, so the window keeps responding while the rest appears. The first nodes are there at once. When something has to be
        //selected before its node exists, the list is built up to that node immediately.
        private sealed class Progressive
        {
            public TreeNode Node;
            public string BaseText;
            public int Count;
            public int Next;
            public Action<TreeNode, int> Add;
        }
        private readonly Dictionary<TreeNode, Progressive> progressive = new Dictionary<TreeNode, Progressive>();
        private System.Windows.Forms.Timer progressiveTimer;
        private const int ProgressiveFirstBatch = 150;
        private const double ProgressiveSliceMs = 10.0; //UI time per timer tick
        private const int ProgressiveTickMs = 25;

        private void StartProgressive(TreeNode node, int count, Action<TreeNode, int> add)
        {
            if (count <= ProgressiveFirstBatch * 2)
            {
                for (int i = 0; i < count; i++) add(node, i);
                return;
            }
            var p = new Progressive { Node = node, BaseText = node.Text, Count = count, Next = 0, Add = add };
            progressive[node] = p;
            AdvanceProgressive(p, ProgressiveFirstBatch, -1);
            if (progressiveTimer == null)
            {
                progressiveTimer = new System.Windows.Forms.Timer();
                progressiveTimer.Interval = ProgressiveTickMs;
                progressiveTimer.Tick += (s, e) => ProgressiveTick();
            }
            progressiveTimer.Start();
        }
        //adds nodes until index 'upTo' (exclusive) or until sliceMs is used up (sliceMs < 0: no limit); returns true when the list is complete
        private bool AdvanceProgressive(Progressive p, int upTo, double sliceMs)
        {
            upTo = Math.Min(upTo, p.Count);
            if (p.Next < upTo)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ProjectTreeView.BeginUpdate();
                try
                {
                    while (p.Next < upTo)
                    {
                        p.Add(p.Node, p.Next);
                        p.Next++;
                        if ((sliceMs >= 0) && ((p.Next & 7) == 0) && (sw.Elapsed.TotalMilliseconds >= sliceMs)) break;
                    }
                }
                finally
                {
                    ProjectTreeView.EndUpdate();
                }
            }
            if (p.Next >= p.Count)
            {
                progressive.Remove(p.Node);
                p.Node.Text = p.BaseText;
                return true;
            }
            p.Node.Text = p.BaseText + "  - loading " + p.Next + "/" + p.Count;
            return false;
        }
        private void ProgressiveTick()
        {
            if (progressive.Count == 0) { progressiveTimer.Stop(); return; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var p in new List<Progressive>(progressive.Values))
            {
                if (p.Node.TreeView == null) { progressive.Remove(p.Node); continue; } //the node was removed from the tree
                double left = ProgressiveSliceMs - sw.Elapsed.TotalMilliseconds;
                if (left <= 0) break;
                AdvanceProgressive(p, p.Count, left);
            }
            if (progressive.Count == 0) progressiveTimer.Stop();
        }
        //makes sure the nodes of a list exist up to index 'upTo' (exclusive)
        private void FinishProgressive(TreeNode node, int upTo)
        {
            Progressive p;
            if (node == null || !progressive.TryGetValue(node, out p)) return;
            if (node.TreeView == null) { progressive.Remove(node); return; }
            AdvanceProgressive(p, upTo, -1);
        }

        public ProjectExplorerPanel(ProjectForm projectForm)
        {
            ProjectForm = projectForm;
            InitializeComponent();
            ProjectTreeView.BeforeExpand += (s, e) => EnsureFilled(e.Node);
        }


        public void LoadProjectTree(ProjectFile projectFile)
        {
            //the tree is rebuilt after most edits; open it again down to where the user was (only what was open gets built)
            var open = ((projectFile != null) && (projectFile == CurrentProjectFile)) ? CaptureExpanded() : null;
            ProjectTreeView.BeginUpdate();
            try
            {
                LoadProjectTreeCore(projectFile);
                RestoreExpanded(open);
            }
            finally
            {
                ProjectTreeView.EndUpdate();
            }
        }
        private void LoadProjectTreeCore(ProjectFile projectFile)
        {
            lazyFill.Clear();
            progressive.Clear();
            bigLists.Clear();
            revealing = 0;
            ProjectTreeView.Nodes.Clear();

            CurrentProjectFile = projectFile;
            if (CurrentProjectFile == null) return;

            var pcstr = CurrentProjectFile.HasChanged ? "*" : "";

            var projnode = ProjectTreeView.Nodes.Add(pcstr + CurrentProjectFile.Name);
            projnode.Tag = CurrentProjectFile;


            if (CurrentProjectFile.YmapFiles.Count > 0)
            {
                var ymapsnode = projnode.Nodes.Add("Ymap Files");
                ymapsnode.Name = "Ymap";

                Action<TreeNode, int, int> fill = (fparent, fstart, fend) =>
                {
                    for (int fi = fstart; fi < fend; fi++)
                    {
                        var ymapfile = CurrentProjectFile.YmapFiles[fi];
                        var ycstr = ymapfile.HasChanged ? "*" : "";
                        string name = ymapfile.Name;
                        if (ymapfile.RpfFileEntry != null)
                        {
                            name = ymapfile.RpfFileEntry.Name;
                        }
                        var ymapnode = fparent.Nodes.Add(ycstr + name);
                        ymapnode.Tag = ymapfile;

                        LazyChildren(ymapnode, () => LoadYmapTreeNodes(ymapfile, ymapnode));

                        JenkIndex.Ensure(name);
                        JenkIndex.Ensure(Path.GetFileNameWithoutExtension(name));
                    }
                };
                FillFileCategory(ymapsnode, CurrentProjectFile.YmapFiles, fill, i => CurrentProjectFile.YmapFiles[i].RpfFileEntry?.Name ?? CurrentProjectFile.YmapFiles[i].Name);
            }

            if (CurrentProjectFile.YtypFiles.Count > 0)
            {
                var ytypsnode = projnode.Nodes.Add("Ytyp Files");
                ytypsnode.Name = "Ytyp";

                Action<TreeNode, int, int> fill = (fparent, fstart, fend) =>
                {
                    for (int fi = fstart; fi < fend; fi++)
                    {
                        var ytypfile = CurrentProjectFile.YtypFiles[fi];
                        var ycstr = ytypfile.HasChanged ? "*" : "";
                        string name = ytypfile.Name;
                        if (ytypfile.RpfFileEntry != null)
                        {
                            name = ytypfile.RpfFileEntry.Name;
                        }
                        var ytypnode = fparent.Nodes.Add(ycstr + name);
                        ytypnode.Tag = ytypfile;

                        LazyChildren(ytypnode, () => LoadYtypTreeNodes(ytypfile, ytypnode));

                        JenkIndex.Ensure(name);
                        JenkIndex.Ensure(Path.GetFileNameWithoutExtension(name));
                    }
                };
                FillFileCategory(ytypsnode, CurrentProjectFile.YtypFiles, fill, i => CurrentProjectFile.YtypFiles[i].RpfFileEntry?.Name ?? CurrentProjectFile.YtypFiles[i].Name);
            }

            if (CurrentProjectFile.YbnFiles.Count > 0)
            {
                var ybnsnode = projnode.Nodes.Add("Ybn Files");
                ybnsnode.Name = "Ybn";

                Action<TreeNode, int, int> fill = (fparent, fstart, fend) =>
                {
                    for (int fi = fstart; fi < fend; fi++)
                    {
                        var ybnfile = CurrentProjectFile.YbnFiles[fi];
                        var ycstr = ybnfile.HasChanged ? "*" : "";
                        string name = ybnfile.Name;
                        if (ybnfile.RpfFileEntry != null)
                        {
                            name = ybnfile.RpfFileEntry.Name;
                        }
                        var yndnode = fparent.Nodes.Add(ycstr + name);
                        yndnode.Tag = ybnfile;

                        LazyChildren(yndnode, () => LoadYbnTreeNodes(ybnfile, yndnode));
                    }
                };
                FillFileCategory(ybnsnode, CurrentProjectFile.YbnFiles, fill, i => CurrentProjectFile.YbnFiles[i].RpfFileEntry?.Name ?? CurrentProjectFile.YbnFiles[i].Name);
            }

            if (CurrentProjectFile.YndFiles.Count > 0)
            {
                var yndsnode = projnode.Nodes.Add("Ynd Files");
                yndsnode.Name = "Ynd";

                Action<TreeNode, int, int> fill = (fparent, fstart, fend) =>
                {
                    for (int fi = fstart; fi < fend; fi++)
                    {
                        var yndfile = CurrentProjectFile.YndFiles[fi];
                        var ycstr = yndfile.HasChanged ? "*" : "";
                        string name = yndfile.Name;
                        if (yndfile.RpfFileEntry != null)
                        {
                            name = yndfile.RpfFileEntry.Name;
                        }
                        var yndnode = fparent.Nodes.Add(ycstr + name);
                        yndnode.Tag = yndfile;

                        LazyChildren(yndnode, () => LoadYndTreeNodes(yndfile, yndnode));
                    }
                };
                FillFileCategory(yndsnode, CurrentProjectFile.YndFiles, fill, i => CurrentProjectFile.YndFiles[i].RpfFileEntry?.Name ?? CurrentProjectFile.YndFiles[i].Name);
            }

            if (CurrentProjectFile.YnvFiles.Count > 0)
            {
                var ynvsnode = projnode.Nodes.Add("Ynv Files");
                ynvsnode.Name = "Ynv";

                Action<TreeNode, int, int> fill = (fparent, fstart, fend) =>
                {
                    for (int fi = fstart; fi < fend; fi++)
                    {
                        var ynvfile = CurrentProjectFile.YnvFiles[fi];
                        var ycstr = ynvfile.HasChanged ? "*" : "";
                        string name = ynvfile.Name;
                        if (ynvfile.RpfFileEntry != null)
                        {
                            name = ynvfile.RpfFileEntry.Name;
                        }
                        var ynvnode = fparent.Nodes.Add(ycstr + name);
                        ynvnode.Tag = ynvfile;

                        LazyChildren(ynvnode, () => LoadYnvTreeNodes(ynvfile, ynvnode));
                    }
                };
                FillFileCategory(ynvsnode, CurrentProjectFile.YnvFiles, fill, i => CurrentProjectFile.YnvFiles[i].RpfFileEntry?.Name ?? CurrentProjectFile.YnvFiles[i].Name);
            }

            if (CurrentProjectFile.TrainsFiles.Count > 0)
            {
                var trainsnode = projnode.Nodes.Add("Trains Files");
                trainsnode.Name = "Trains";

                Action fill = () =>
                {
                    foreach (var trainfile in CurrentProjectFile.TrainsFiles)
                    {
                        var tcstr = trainfile.HasChanged ? "*" : "";
                        string name = trainfile.Name;
                        if (trainfile.RpfFileEntry != null)
                        {
                            name = trainfile.RpfFileEntry.Name;
                        }
                        var trainnode = trainsnode.Nodes.Add(tcstr + name);
                        trainnode.Tag = trainfile;

                        LazyChildren(trainnode, () => LoadTrainTrackTreeNodes(trainfile, trainnode));
                    }
                };
                FillOrDefer(trainsnode, CurrentProjectFile.TrainsFiles.Count, fill);
            }

            if (CurrentProjectFile.ScenarioFiles.Count > 0)
            {
                var scenariosnode = projnode.Nodes.Add("Scenario Files");
                scenariosnode.Name = "Scenarios";

                Action fill = () =>
                {
                    foreach (var scenariofile in CurrentProjectFile.ScenarioFiles)
                    {
                        var scstr = scenariofile.HasChanged ? "*" : "";
                        string name = scenariofile.Name;
                        if (scenariofile.RpfFileEntry != null)
                        {
                            name = scenariofile.RpfFileEntry.Name;
                        }
                        var scenarionode = scenariosnode.Nodes.Add(scstr + name);
                        scenarionode.Tag = scenariofile;

                        LazyChildren(scenarionode, () => LoadScenarioTreeNodes(scenariofile, scenarionode));
                    }
                };
                FillOrDefer(scenariosnode, CurrentProjectFile.ScenarioFiles.Count, fill);
            }

            if (CurrentProjectFile.AudioRelFiles.Count > 0)
            {
                var audiorelsnode = projnode.Nodes.Add("Audio Rel Files");
                audiorelsnode.Name = "AudioRels";

                Action fill = () =>
                {
                    foreach (var audiorelfile in CurrentProjectFile.AudioRelFiles)
                    {
                        var acstr = audiorelfile.HasChanged ? "*" : "";
                        string name = audiorelfile.Name;
                        if (audiorelfile.RpfFileEntry != null)
                        {
                            name = audiorelfile.RpfFileEntry.Name;
                        }
                        var audiorelnode = audiorelsnode.Nodes.Add(acstr + name);
                        audiorelnode.Tag = audiorelfile;

                        LazyChildren(audiorelnode, () => LoadAudioRelTreeNodes(audiorelfile, audiorelnode));
                    }
                };
                FillOrDefer(audiorelsnode, CurrentProjectFile.AudioRelFiles.Count, fill);
            }

            if (CurrentProjectFile.YdrFiles.Count > 0)
            {
                var ydrsnode = projnode.Nodes.Add("Ydr Files");
                ydrsnode.Name = "Ydr";

                Action fill = () =>
                {
                    foreach (var ydrfile in CurrentProjectFile.YdrFiles)
                    {
                        var ycstr = "";// ydrfile.HasChanged ? "*" : "";
                        string name = ydrfile.Name;
                        if (ydrfile.RpfFileEntry != null)
                        {
                            name = ydrfile.RpfFileEntry.Name;
                        }
                        var ydrnode = ydrsnode.Nodes.Add(ycstr + name);
                        ydrnode.Tag = ydrfile;

                        //LoadYdrTreeNodes(ydrfile, ydrnode);
                    }
                };
                FillOrDefer(ydrsnode, CurrentProjectFile.YdrFiles.Count, fill);
            }

            if (CurrentProjectFile.YddFiles.Count > 0)
            {
                var yddsnode = projnode.Nodes.Add("Ydd Files");
                yddsnode.Name = "Ydd";

                Action fill = () =>
                {
                    foreach (var yddfile in CurrentProjectFile.YddFiles)
                    {
                        var ycstr = "";// yddfile.HasChanged ? "*" : "";
                        string name = yddfile.Name;
                        if (yddfile.RpfFileEntry != null)
                        {
                            name = yddfile.RpfFileEntry.Name;
                        }
                        var yddnode = yddsnode.Nodes.Add(ycstr + name);
                        yddnode.Tag = yddfile;

                        //LoadYddTreeNodes(yddfile, yddnode);
                    }
                };
                FillOrDefer(yddsnode, CurrentProjectFile.YddFiles.Count, fill);
            }

            if (CurrentProjectFile.YftFiles.Count > 0)
            {
                var yftsnode = projnode.Nodes.Add("Yft Files");
                yftsnode.Name = "Yft";

                Action fill = () =>
                {
                    foreach (var yftfile in CurrentProjectFile.YftFiles)
                    {
                        var ycstr = "";// yftfile.HasChanged ? "*" : "";
                        string name = yftfile.Name;
                        if (yftfile.RpfFileEntry != null)
                        {
                            name = yftfile.RpfFileEntry.Name;
                        }
                        var yftnode = yftsnode.Nodes.Add(ycstr + name);
                        yftnode.Tag = yftfile;

                        //LoadYftTreeNodes(yftfile, yftnode);
                    }
                };
                FillOrDefer(yftsnode, CurrentProjectFile.YftFiles.Count, fill);
            }

            if (CurrentProjectFile.YtdFiles.Count > 0)
            {
                var ytdsnode = projnode.Nodes.Add("Ytd Files");
                ytdsnode.Name = "Ytd";

                Action fill = () =>
                {
                    foreach (var ytdfile in CurrentProjectFile.YtdFiles)
                    {
                        var ycstr = "";// ytdfile.HasChanged ? "*" : "";
                        string name = ytdfile.Name;
                        if (ytdfile.RpfFileEntry != null)
                        {
                            name = ytdfile.RpfFileEntry.Name;
                        }
                        var ytdnode = ytdsnode.Nodes.Add(ycstr + name);
                        ytdnode.Tag = ytdfile;

                        //LoadYtdTreeNodes(ytdfile, ytdnode);
                    }
                };
                FillOrDefer(ytdsnode, CurrentProjectFile.YtdFiles.Count, fill);
            }

            if (CurrentProjectFile.MapResourceFilenames.Count > 0)
            {
                var mapresnode = projnode.Nodes.Add("Map Resources");
                mapresnode.Name = "MapResources";
                foreach (var mr in CurrentProjectFile.MapResourceFilenames) mapresnode.Nodes.Add(mr);
            }

            if ((CurrentProjectFile.YmapFiles.Count > 0) || (CurrentProjectFile.YtypFiles.Count > 0))
            {
                //what the project refers to but can't find (checked when the node is opened, it walks every entity)
                var notfoundnode = projnode.Nodes.Add("Not found");
                notfoundnode.Name = "NotFound";
                LazyChildren(notfoundnode, () => FillNotFoundNodes(notfoundnode));
            }

            projnode.Expand();

        }

        private void FillNotFoundNodes(TreeNode node)
        {
            node.Nodes.Clear();
            var cache = ProjectForm?.GameFileCache;
            if ((cache == null) || !cache.IsInited)
            {
                node.Nodes.Add("The game file cache isn't loaded yet - collapse and open this again once it is");
                lazyFill[node] = () => FillNotFoundNodes(node); //try again next time it's opened
                return;
            }

            var cursor = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            List<MissingAsset> missing;
            var scanArchetypes = new List<Archetype>();
            try
            {
                var lookup = new GameFileCacheAssetLookup(cache, CurrentProjectFile.YtypFiles);
                missing = MissingAssetScanner.Scan(CurrentProjectFile.YmapFiles, CurrentProjectFile.YtypFiles, lookup, scanArchetypes);
            }
            finally
            {
                Cursor.Current = cursor;
            }

            node.Text = "Not found (" + missing.Count + ")";
            Action<MissingKind, string> addGroup = (kind, title) =>
            {
                var items = missing.Where(m => m.Kind == kind).ToList();
                if (items.Count == 0) return;
                var gnode = node.Nodes.Add(title + " (" + items.Count + ")");
                foreach (var m in items)
                {
                    var inode = gnode.Nodes.Add(m.FileName + " - " + m.Detail);
                    inode.Tag = m.Target; //selecting it shows the first thing that needs it
                    inode.ToolTipText = m.FileName + "  (hash " + m.Hash.ToString("X8") + ")";
                }
                gnode.Expand();
            };
            addGroup(MissingKind.Archetype, "Archetypes (no ytyp defines them)");
            addGroup(MissingKind.Model, "Models (ydr / yft / ydd)");
            addGroup(MissingKind.TextureDictionary, "Texture dictionaries (ytd)");
            addGroup(MissingKind.YtypDependency, "Ytyp dependencies");
            StartTextureScan(node, scanArchetypes, cache, missing.Count);
        }

        //the textures inside the project's models: the models have to be opened one by one, so it runs in the background
        private int textureScanId;
        private void StartTextureScan(TreeNode node, List<Archetype> archetypes, GameFileCache cache, int otherCount)
        {
            int id = ++textureScanId;
            var gnode = node.Nodes.Add("Textures the models need (scanning...)");
            gnode.Name = "NotFoundTextures";
            Func<bool> cancelled = () => (id != textureScanId) || IsDisposed || node.TreeView == null;
            DateTime lastUi = DateTime.MinValue;
            Action<int, int> progress = (done, total) =>
            {
                if ((DateTime.UtcNow - lastUi).TotalMilliseconds < 250) return;
                lastUi = DateTime.UtcNow;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (id == textureScanId) gnode.Text = "Textures the models need (scanning " + done + " / " + total + " models...)";
                    }));
                }
                catch (Exception) { }
            };
            System.Threading.Tasks.Task.Run(() =>
            {
                List<MissingAsset> found;
                try
                {
                    found = MissingAssetScanner.ScanModelTextures(archetypes, cache, progress, cancelled);
                }
                catch (Exception ex)
                {
                    found = null;
                    try { BeginInvoke(new Action(() => { if (id == textureScanId) gnode.Text = "Textures the models need (scan failed: " + ex.Message + ")"; })); } catch (Exception) { }
                }
                if ((found == null) || cancelled()) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if ((id != textureScanId) || (gnode.TreeView == null)) return;
                        ProjectTreeView.BeginUpdate();
                        try
                        {
                            gnode.Text = "Textures the models need (" + found.Count + ")";
                            foreach (var m in found)
                            {
                                var inode = gnode.Nodes.Add(m.FileName + " - " + m.Detail);
                                inode.Tag = m.Target;
                                inode.ToolTipText = m.FileName + "  (hash " + m.Hash.ToString("X8") + ")";
                            }
                            node.Text = "Not found (" + (otherCount + found.Count) + ")";
                            if (found.Count > 0) gnode.Expand();
                            else gnode.Text = "Textures the models need (none missing)";
                        }
                        finally
                        {
                            ProjectTreeView.EndUpdate();
                        }
                    }));
                }
                catch (Exception) { }
            });
        }

        private void LoadYmapTreeNodes(YmapFile ymap, TreeNode node)
        {
            lazyFill.Remove(node);
            if (ymap == null) return;

            if (!string.IsNullOrEmpty(node.Name)) return; //named nodes are eg Entities and CarGens

            node.Nodes.Clear();

            if ((ymap.AllEntities != null) && (ymap.AllEntities.Length > 0))
            {
                var entsnode = node.Nodes.Add("Entities (" + ymap.AllEntities.Length.ToString() + ")");
                entsnode.Name = "Entities";
                entsnode.Tag = ymap;
                var ents = ymap.AllEntities;
                LazyChildren(entsnode, () => StartProgressive(entsnode, ents.Length, (parent, i) =>
                {
                    var ent = ents[i];
                    var edef = ent.CEntityDef;
                    TreeNode enode;
                    if (ProjectForm.displayentityindexes)
                        enode = parent.Nodes.Add($"[{i}] {edef.archetypeName}");
                    else
                        enode = parent.Nodes.Add(edef.archetypeName.ToString());

                    enode.Tag = ent;
                }));
            }
            if ((ymap.CarGenerators != null) && (ymap.CarGenerators.Length > 0))
            {
                var cargensnode = node.Nodes.Add("Car Generators (" + ymap.CarGenerators.Length.ToString() + ")");
                cargensnode.Name = "CarGens";
                cargensnode.Tag = ymap;
                var cargens = ymap.CarGenerators;
                LazyChildren(cargensnode, () =>
                {
                for (int i = 0; i < cargens.Length; i++)
                {
                    var cargen = cargens[i];
                    var ccgnode = cargensnode.Nodes.Add(cargen.ToString());
                    ccgnode.Tag = cargen;
                }
                });
            }
            if ((ymap.LODLights?.LodLights != null) && (ymap.LODLights.LodLights.Length > 0))
            {
                var lodlightsnode = node.Nodes.Add("LOD Lights (" + ymap.LODLights.LodLights.Length.ToString() + ")");
                lodlightsnode.Name = "LodLights";
                lodlightsnode.Tag = ymap;
                var lodlights = ymap.LODLights.LodLights;
                LazyChildren(lodlightsnode, () => StartProgressive(lodlightsnode, lodlights.Length, (parent, i) =>
                {
                    var lodlight = lodlights[i];
                    var llnode = parent.Nodes.Add(lodlight.ToString());
                    llnode.Tag = lodlight;
                }));
            }
            if ((ymap.BoxOccluders != null) && (ymap.BoxOccluders.Length > 0))
            {
                var boxocclsnode = node.Nodes.Add("Box Occluders (" + ymap.BoxOccluders.Length.ToString() + ")");
                boxocclsnode.Name = "BoxOccluders";
                boxocclsnode.Tag = ymap;
                var boxes = ymap.BoxOccluders;
                LazyChildren(boxocclsnode, () =>
                {
                for (int i = 0; i < boxes.Length; i++)
                {
                    var box = boxes[i];
                    var boxnode = boxocclsnode.Nodes.Add(box.ToString());
                    boxnode.Tag = box;
                }
                });
            }
            if ((ymap.OccludeModels != null) && (ymap.OccludeModels.Length > 0))
            {
                var occlmodsnode = node.Nodes.Add("Occlude Models (" + ymap.OccludeModels.Length.ToString() + ")");
                occlmodsnode.Name = "OccludeModels";
                occlmodsnode.Tag = ymap;
                var models = ymap.OccludeModels;
                LazyChildren(occlmodsnode, () =>
                {
                for (int i = 0; i < models.Length; i++)
                {
                    var model = models[i];
                    var modnode = occlmodsnode.Nodes.Add(model.ToString());
                    modnode.Tag = model;
                }
                });
            }
            if ((ymap.GrassInstanceBatches != null) && (ymap.GrassInstanceBatches.Length > 0))
            {
                var grassbatchesnodes = node.Nodes.Add("Grass Batches (" + ymap.GrassInstanceBatches.Length.ToString() + ")");
                grassbatchesnodes.Name = "GrassBatches";
                grassbatchesnodes.Tag = ymap;
                var grassbatches = ymap.GrassInstanceBatches;
                LazyChildren(grassbatchesnodes, () =>
                {
                for (int i = 0; i < grassbatches.Length; i++)
                {
                    var batch = grassbatches[i];
                    var gbnode = grassbatchesnodes.Nodes.Add(batch.ToString());
                    gbnode.Tag = batch;
                }
                });
            }

        }
        private void LoadYtypTreeNodes(YtypFile ytyp, TreeNode node)
        {
            lazyFill.Remove(node);
            if (ytyp == null) return;

            if (!string.IsNullOrEmpty(node.Name)) return;

            node.Nodes.Clear();

            if ((ytyp.AllArchetypes != null) && (ytyp.AllArchetypes.Length > 0))
            {
                var archetypesnode = node.Nodes.Add("Archetypes (" + ytyp.AllArchetypes.Length.ToString() + ")");
                archetypesnode.Name = "Archetypes";
                archetypesnode.Tag = ytyp;
                var archetypes = ytyp.AllArchetypes;
                LazyChildren(archetypesnode, () =>
                {
                for (int i = 0; i < archetypes.Length; i++)
                {
                    var yarch = archetypes[i];
                    var tarch = archetypesnode.Nodes.Add(yarch.Name);
                    tarch.Tag = yarch;

                    if (yarch is MloArchetype mlo)
                    LazyChildren(tarch, () =>
                    {
                        var rooms = mlo.rooms;
                        var entities = mlo.entities;
                        var entsets = mlo.entitySets;
                        var portals = mlo.portals;
                        if ((rooms != null) && (rooms.Length > 0))
                        {
                            var roomsnode = tarch.Nodes.Add("Rooms (" + rooms.Length.ToString() + ")");
                            roomsnode.Name = "Rooms";
                            for (int j = 0; j < rooms.Length; j++)
                            {
                                var room = rooms[j];
                                var roomnode = roomsnode.Nodes.Add(room.Index.ToString() + ": " + room.RoomName);
                                roomnode.Tag = room;
                                var roomentities = room.AttachedObjects;
                                if ((roomentities != null) && (entities != null))
                                {
                                    for (int k = 0; k < roomentities.Length; k++)
                                    {
                                        var attachedObject = roomentities[k];
                                        if (attachedObject < entities.Length)
                                        {
                                            var ent = entities[attachedObject];
                                            var entnode = roomnode.Nodes.Add(ent.ToString());
                                            entnode.Tag = ent;
                                        }
                                    }
                                }
                            }
                        }
                        if ((portals != null) && (portals.Length > 0))
                        {
                            var portalsnode = tarch.Nodes.Add("Portals (" + portals.Length.ToString() + ")");
                            portalsnode.Name = "Portals";
                            for (int j = 0; j < portals.Length; j++)
                            {
                                var portal = portals[j];
                                var portalnode = portalsnode.Nodes.Add(portal.Name);
                                portalnode.Tag = portal;
                                var portalentities = portal.AttachedObjects;
                                if ((portalentities != null) && (entities != null))
                                {
                                    for (int k = 0; k < portalentities.Length; k++)
                                    {
                                        var attachedObject = portalentities[k];
                                        if (attachedObject < entities.Length)
                                        {
                                            var ent = entities[attachedObject];
                                            var entnode = portalnode.Nodes.Add(ent.ToString());
                                            entnode.Tag = ent;
                                        }
                                    }
                                }
                            }
                        }
                        if ((entsets != null) && (entsets.Length > 0))
                        {
                            var setsnode = tarch.Nodes.Add("Entity Sets (" + entsets.Length.ToString() + ")");
                            setsnode.Name = "EntitySets";
                            for (int j = 0; j < entsets.Length; j++)
                            {
                                var entset = entsets[j];
                                var setnode = setsnode.Nodes.Add(entset.Name);
                                setnode.Tag = entset;
                                var setlocs = entset.Locations;
                                var setents = entset.Entities;
                                if ((setents != null) && (setlocs != null))
                                {
                                    for (int k = 0; k < setents.Length; k++)
                                    {
                                        //var loc = (k < setlocs.Length) ? setlocs[k] : 0;
                                        //var room = ((rooms != null) && (loc < rooms.Length)) ? rooms[loc] : null;
                                        //var roomname = (room != null) ? room.RoomName : "[Room not found!]";
                                        var ent = setents[k];
                                        var entnode = setnode.Nodes.Add(/*roomname + ": " + */ ent.ToString());
                                        entnode.Tag = ent;
                                    }
                                }
                            }
                        }
                    });
                }
                });
            }
        }
        private void LoadYbnTreeNodes(YbnFile ybn, TreeNode node)
        {
            lazyFill.Remove(node);
            if (ybn == null) return;

            if (!string.IsNullOrEmpty(node.Name)) return; //named nodes are eg Nodes

            node.Nodes.Clear();

            if (ybn.Bounds != null)
            {
                LoadYbnBoundsTreeNode(ybn.Bounds, node);
            }

        }
        private void LoadYbnBoundsTreeNode(Bounds b, TreeNode node)
        {

            var boundsnode = node.Nodes.Add(b.Type.ToString());
            boundsnode.Tag = b;

            if (b is BoundComposite bc)
            {
                var children = bc.Children?.data_items;
                if (children != null)
                {
                    for (int i = 0; i < children.Length; i++)
                    {
                        var child = children[i];
                        if (child != null)
                        {
                            LoadYbnBoundsTreeNode(child, boundsnode);
                        }
                    }
                }
            }
            else if (b is BoundGeometry bg)
            {
                TreeNode n;
                n = boundsnode.Nodes.Add("Edit Polygon");
                n.Name = "EditPoly";
                n.Tag = b; //this tag should get updated with the selected poly!

                n = boundsnode.Nodes.Add("Edit Vertex");
                n.Name = "EditVertex";
                n.Tag = b; //this tag should get updated with the selected vertex!
            }

        }
        private void LoadYndTreeNodes(YndFile ynd, TreeNode node)
        {
            lazyFill.Remove(node);
            if (ynd == null) return;

            if (!string.IsNullOrEmpty(node.Name)) return; //named nodes are eg Nodes

            node.Nodes.Clear();



            if ((ynd.Nodes != null) && (ynd.Nodes.Length > 0))
            {
                var nodesnode = node.Nodes.Add("Nodes (" + ynd.Nodes.Length.ToString() + ")");
                nodesnode.Name = "Nodes";
                nodesnode.Tag = ynd;
                var nodes = ynd.Nodes;
                LazyChildren(nodesnode, () =>
                {
                for (int i = 0; i < nodes.Length; i++)
                {
                    var ynode = nodes[i];
                    var nnode = ynode.RawData;
                    var tnode = nodesnode.Nodes.Add(nnode.ToString());
                    tnode.Tag = ynode;
                }
                });
            }

        }
        private void LoadYnvTreeNodes(YnvFile ynv, TreeNode node)//TODO!
        {
            lazyFill.Remove(node);
            if (ynv == null) return;

            if (!string.IsNullOrEmpty(node.Name)) return; //named nodes are eg Polygons

            node.Nodes.Clear();


            TreeNode n;
            n = node.Nodes.Add("Edit Polygon");
            n.Name = "EditPoly";
            n.Tag = ynv; //this tag should get updated with the selected poly!

            n = node.Nodes.Add("Edit Portal");
            n.Name = "EditPortal";
            n.Tag = ynv; //this tag should get updated with the selected portal!

            n = node.Nodes.Add("Edit Point");
            n.Name = "EditPoint";
            n.Tag = ynv; //this tag should get updated with the selected point!


        }
        private void LoadTrainTrackTreeNodes(TrainTrack track, TreeNode node)
        {
            lazyFill.Remove(node);
            if (track == null) return;

            if (!string.IsNullOrEmpty(node.Name)) return; //named nodes are eg Nodes

            node.Nodes.Clear();



            if ((track.Nodes != null) && (track.Nodes.Count > 0))
            {
                var nodesnode = node.Nodes.Add("Nodes (" + track.Nodes.Count.ToString() + ")");
                nodesnode.Name = "Nodes";
                nodesnode.Tag = track;
                var nodes = track.Nodes;
                LazyChildren(nodesnode, () =>
                {
                for (int i = 0; i < nodes.Count; i++)
                {
                    var ynode = nodes[i];
                    var tnode = nodesnode.Nodes.Add(ynode.ToString());
                    tnode.Tag = ynode;
                }
                });
            }

        }
        private void LoadScenarioTreeNodes(YmtFile ymt, TreeNode node)
        {
            lazyFill.Remove(node);
            if (!string.IsNullOrEmpty(node.Name)) return; //named nodes are eg Points

            node.Nodes.Clear();

            var region = ymt?.ScenarioRegion;

            if (region == null) return;

            var nodes = region.Nodes;
            if ((nodes == null) || (nodes.Count == 0)) return;

            var pointsnode = node.Nodes.Add("Points (" + nodes.Count.ToString() + ")");
            pointsnode.Name = "Points";
            pointsnode.Tag = ymt;
            LazyChildren(pointsnode, () =>
            {
            for (int i = 0; i < nodes.Count; i++)
            {
                var snode = nodes[i];
                var tnode = pointsnode.Nodes.Add(snode.MedTypeName + ": " + snode.StringText);
                tnode.Tag = snode;
            }
            });

            //var sr = region.Region;
            //if (sr == null) return;
            //int pointCount = (sr.Points?.LoadSavePoints?.Length ?? 0) + (sr.Points?.MyPoints?.Length ?? 0);
            //int entityOverrideCount = (sr.EntityOverrides?.Length ?? 0);
            //int chainCount = (sr.Paths?.Chains?.Length ?? 0);
            //int clusterCount = (sr.Clusters?.Length ?? 0);
            //TreeNode pointsNode = null;
            //TreeNode entityOverridesNode = null;
            //TreeNode chainsNode = null;
            //TreeNode clustersNode = null;
            //if (pointCount > 0)
            //{
            //    pointsNode = node.Nodes.Add("Points (" + pointCount.ToString() + ")");
            //}
            //if (entityOverrideCount > 0)
            //{
            //    entityOverridesNode = node.Nodes.Add("Entity Overrides (" + entityOverrideCount.ToString() + ")");
            //}
            //if (chainCount > 0)
            //{
            //    chainsNode = node.Nodes.Add("Chains (" + chainsNode.ToString() + ")");
            //}
            //if (clusterCount > 0)
            //{
            //    clustersNode = node.Nodes.Add("Clusters (" + clusterCount.ToString() + ")");
            //}
            //for (int i = 0; i < nodes.Count; i++)
            //{
            //    var snode = nodes[i];
            //    if (snode == null) continue;
            //    if ((pointsNode != null) && ((snode.LoadSavePoint != null) || (snode.MyPoint != null)))
            //    {
            //        pointsNode.Nodes.Add(snode.ToString()).Tag = snode;
            //    }
            //    if ((entityOverridesNode != null) && ((snode.EntityOverride != null) || (snode.EntityPoint != null)))
            //    {
            //        entityOverridesNode.Nodes.Add(snode.ToString()).Tag = snode;
            //    }
            //    if ((chainsNode != null) && (snode.ChainingNode != null))
            //    {
            //        chainsNode.Nodes.Add(snode.ToString()).Tag = snode;
            //    }
            //    if ((clustersNode != null) && ((snode.Cluster != null) || (snode.ClusterLoadSavePoint != null) || (snode.ClusterMyPoint != null)))
            //    {
            //        clustersNode.Nodes.Add(snode.ToString()).Tag = snode;
            //    }
            //}

        }
        private void LoadAudioRelTreeNodes(RelFile rel, TreeNode node)
        {
            lazyFill.Remove(node);
            if (!string.IsNullOrEmpty(node.Name)) return; //named nodes are eg Zones, Rules

            node.Nodes.Clear();


            if (rel.RelDatasSorted == null) return; //nothing to see here


            var zones = new List<Dat151AmbientZone>();
            var rules = new List<Dat151AmbientRule>();
            var emitters = new List<Dat151StaticEmitter>();
            var zonelists = new List<Dat151AmbientZoneList>();
            var emitterlists = new List<Dat151StaticEmitterList>();
            var interiors = new List<Dat151InteriorSettings>();
            var interiorrooms = new List<Dat151InteriorRoom>();

            foreach (var reldata in rel.RelDatasSorted)
            {
                if (reldata is Dat151AmbientZone)
                {
                    zones.Add(reldata as Dat151AmbientZone);
                }
                if (reldata is Dat151AmbientRule)
                {
                    rules.Add(reldata as Dat151AmbientRule);
                }
                if (reldata is Dat151StaticEmitter)
                {
                    emitters.Add(reldata as Dat151StaticEmitter);
                }
                if (reldata is Dat151AmbientZoneList)
                {
                    zonelists.Add(reldata as Dat151AmbientZoneList);
                }
                if (reldata is Dat151StaticEmitterList)
                {
                    emitterlists.Add(reldata as Dat151StaticEmitterList);
                }
                if (reldata is Dat151InteriorSettings)
                {
                    interiors.Add(reldata as Dat151InteriorSettings);
                }
                if (reldata is Dat151InteriorRoom)
                {
                    interiorrooms.Add(reldata as Dat151InteriorRoom);
                }
            }



            if (zones.Count > 0)
            {
                var n = node.Nodes.Add("Ambient Zones (" + zones.Count.ToString() + ")");
                n.Name = "AmbientZones";
                n.Tag = rel;

                LazyChildren(n, () =>
                {
                for (int i = 0; i < zones.Count; i++)
                {
                    var zone = zones[i];
                    var tnode = n.Nodes.Add(zone.NameHash.ToString());
                    tnode.Tag = zone;
                }
                });
            }

            if (rules.Count > 0)
            {
                var n = node.Nodes.Add("Ambient Rules (" + rules.Count.ToString() + ")");
                n.Name = "AmbientRules";
                n.Tag = rel;

                LazyChildren(n, () =>
                {
                for (int i = 0; i < rules.Count; i++)
                {
                    var rule = rules[i];
                    var tnode = n.Nodes.Add(rule.NameHash.ToString());
                    tnode.Tag = rule;
                }
                });
            }

            if (emitters.Count > 0)
            {
                var n = node.Nodes.Add("Static Emitters (" + emitters.Count.ToString() + ")");
                n.Name = "StaticEmitters";
                n.Tag = rel;

                LazyChildren(n, () =>
                {
                for (int i = 0; i < emitters.Count; i++)
                {
                    var emitter = emitters[i];
                    var tnode = n.Nodes.Add(emitter.NameHash.ToString());
                    tnode.Tag = emitter;
                }
                });
            }



            if (zonelists.Count > 0)
            {
                var zonelistsnode = node.Nodes.Add("Ambient Zone Lists (" + zonelists.Count.ToString() + ")");
                zonelistsnode.Name = "AmbientZoneLists";
                zonelistsnode.Tag = rel;
                LazyChildren(zonelistsnode, () =>
                {
                for (int i = 0; i < zonelists.Count; i++)
                {
                    var zonelist = zonelists[i];
                    var tnode = zonelistsnode.Nodes.Add(zonelist.NameHash.ToString());
                    tnode.Tag = zonelist;
                }
                });
            }

            if (emitterlists.Count > 0)
            {
                var emitterlistsnode = node.Nodes.Add("Static Emitter Lists (" + emitterlists.Count.ToString() + ")");
                emitterlistsnode.Name = "StaticEmitterLists";
                emitterlistsnode.Tag = rel;
                LazyChildren(emitterlistsnode, () =>
                {
                for (int i = 0; i < emitterlists.Count; i++)
                {
                    var emitterlist = emitterlists[i];
                    var tnode = emitterlistsnode.Nodes.Add(emitterlist.NameHash.ToString());
                    tnode.Tag = emitterlist;
                }
                });
            }

            if (interiors.Count > 0)
            {
                var n = node.Nodes.Add("Interiors (" + interiors.Count.ToString() + ")");
                n.Name = "Interiors";
                n.Tag = rel;
                LazyChildren(n, () =>
                {
                for (int i = 0; i < interiors.Count; i++)
                {
                    var interior = interiors[i];
                    var tnode = n.Nodes.Add(interior.NameHash.ToString());
                    tnode.Tag = interior;
                }
                });
            }

            if (interiorrooms.Count > 0)
            {
                var n = node.Nodes.Add("Interior Rooms (" + interiorrooms.Count.ToString() + ")");
                n.Name = "InteriorRooms";
                n.Tag = rel;
                LazyChildren(n, () =>
                {
                for (int i = 0; i < interiorrooms.Count; i++)
                {
                    var room = interiorrooms[i];
                    var tnode = n.Nodes.Add(room.NameHash.ToString());
                    tnode.Tag = room;
                }
                });
            }


        }



        public void SetProjectHasChanged(bool changed)
        {
            if ((ProjectTreeView.Nodes.Count > 0) && (CurrentProjectFile != null))
            {
                //first node is the project...
                string changestr = changed ? "*" : "";
                ProjectTreeView.Nodes[0].Text = changestr + CurrentProjectFile.Name;
            }
        }
        public void SetYmapHasChanged(YmapFile ymap, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var ymnode = GetChildTreeNode(pnode, "Ymap");
                if (ymnode == null) return;
                string changestr = changed ? "*" : "";
                var ynode = FindFileNode(ymnode, ymap, false);
                if (ynode != null)
                {
                        string name = ymap.Name;
                        if (ymap.RpfFileEntry != null)
                        {
                            name = ymap.RpfFileEntry.Name;
                        }
                        ynode.Text = changestr + name;
                }
            }
        }
        public void SetYtypHasChanged(YtypFile ytyp, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var ytnode = GetChildTreeNode(pnode, "Ytyp");
                if (ytnode == null) return;
                string changestr = changed ? "*" : "";
                var ynode = FindFileNode(ytnode, ytyp, false);
                if (ynode != null)
                {
                        string name = ytyp.Name;
                        if (ytyp.RpfFileEntry != null)
                        {
                            name = ytyp.RpfFileEntry.Name;
                        }
                        ynode.Text = changestr + name;
                }
            }
        }
        public void SetYbnHasChanged(YbnFile ybn, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var ynnode = GetChildTreeNode(pnode, "Ybn");
                if (ynnode == null) return;
                string changestr = changed ? "*" : "";
                var ynode = FindFileNode(ynnode, ybn, false);
                if (ynode != null)
                {
                        string name = ybn.Name;
                        if (ybn.RpfFileEntry != null)
                        {
                            name = ybn.RpfFileEntry.Name;
                        }
                        ynode.Text = changestr + name;
                }
            }
        }
        public void SetYndHasChanged(YndFile ynd, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var ynnode = GetChildTreeNode(pnode, "Ynd");
                if (ynnode == null) return;
                string changestr = changed ? "*" : "";
                var ynode = FindFileNode(ynnode, ynd, false);
                if (ynode != null)
                {
                        string name = ynd.Name;
                        if (ynd.RpfFileEntry != null)
                        {
                            name = ynd.RpfFileEntry.Name;
                        }
                        ynode.Text = changestr + name;
                }
            }
        }
        public void SetYnvHasChanged(YnvFile ynv, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var ynnode = GetChildTreeNode(pnode, "Ynv");
                if (ynnode == null) return;
                string changestr = changed ? "*" : "";
                var ynode = FindFileNode(ynnode, ynv, false);
                if (ynode != null)
                {
                        string name = ynv.Name;
                        if (ynv.RpfFileEntry != null)
                        {
                            name = ynv.RpfFileEntry.Name;
                        }
                        ynode.Text = changestr + name;
                }
            }
        }
        public void SetTrainTrackHasChanged(TrainTrack track, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var trnode = GetChildTreeNode(pnode, "Trains");
                if (trnode == null) return;
                string changestr = changed ? "*" : "";
                for (int i = 0; i < trnode.Nodes.Count; i++)
                {
                    var tnode = trnode.Nodes[i];
                    if (tnode.Tag == track)
                    {
                        string name = track.Name;
                        if (track.RpfFileEntry != null)
                        {
                            name = track.RpfFileEntry.Name;
                        }
                        tnode.Text = changestr + name;
                        break;
                    }
                }
            }
        }
        public void SetScenarioHasChanged(YmtFile scenario, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var scnode = GetChildTreeNode(pnode, "Scenarios");
                if (scnode == null) return;
                string changestr = changed ? "*" : "";
                for (int i = 0; i < scnode.Nodes.Count; i++)
                {
                    var snode = scnode.Nodes[i];
                    if (snode.Tag == scenario)
                    {
                        string name = scenario.Name;
                        if (scenario.RpfFileEntry != null)
                        {
                            name = scenario.RpfFileEntry.Name;
                        }
                        snode.Text = changestr + name;
                        break;
                    }
                }
            }
        }
        public void SetAudioRelHasChanged(RelFile rel, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var pnode = ProjectTreeView.Nodes[0];
                var acnode = GetChildTreeNode(pnode, "AudioRels");
                if (acnode == null) return;
                string changestr = changed ? "*" : "";
                for (int i = 0; i < acnode.Nodes.Count; i++)
                {
                    var anode = acnode.Nodes[i];
                    if (anode.Tag == rel)
                    {
                        string name = rel.Name;
                        if (rel.RpfFileEntry != null)
                        {
                            name = rel.RpfFileEntry.Name;
                        }
                        anode.Text = changestr + name;
                        break;
                    }
                }
            }
        }
        public void SetGrassBatchHasChanged(YmapGrassInstanceBatch batch, bool changed)
        {
            if (ProjectTreeView.Nodes.Count > 0)
            {
                var gbnode = FindGrassTreeNode(batch);
                if (gbnode == null) return;
                string changestr = changed ? "*" : "";
                if (gbnode.Tag == batch)
                {
                    string name = batch.ToString();
                    gbnode.Text = changestr + name;
                }
            }
        }









        //The tree only has what the user has opened. A lookup (to rename a node after an edit, to remove one...) therefore finds nothing in
        //a branch that was never opened - that is fine, opening it builds it from the current data. Only a lookup that is there to
        //show an item (revealing > 0, see Reveal) builds the nodes on the way to it.
        private TreeNode GetChildTreeNode(TreeNode node, string name)
        {
            if (node == null) return null;
            if (revealing > 0) EnsureFilled(node);
            else if (lazyFill.ContainsKey(node)) return null;
            var nodes = node.Nodes.Find(name, false);
            if ((nodes == null) || (nodes.Length != 1)) return null;
            if (revealing > 0) EnsureFilled(nodes[0]);
            else if (lazyFill.ContainsKey(nodes[0])) return null;
            return nodes[0];
        }
        public TreeNode FindYmapTreeNode(YmapFile ymap)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var ymapsnode = GetChildTreeNode(projnode, "Ymap");
            if (ymapsnode == null) return null;
            var found = FindFileNode(ymapsnode, ymap, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindEntityTreeNode(YmapEntityDef ent)
        {
            if (ent == null) return null;
            TreeNode ymapnode = FindYmapTreeNode(ent.Ymap);
            if (ymapnode == null) return null;
            var entsnode = GetChildTreeNode(ymapnode, "Entities");
            if (entsnode == null) return null;
            int entidx = (ent.Ymap?.AllEntities != null) ? Array.IndexOf(ent.Ymap.AllEntities, ent) : -1;
            FinishProgressive(entsnode, entidx >= 0 ? entidx + 1 : int.MaxValue);
            if ((entidx >= 0) && (entidx < entsnode.Nodes.Count) && (entsnode.Nodes[entidx].Tag == ent)) return entsnode.Nodes[entidx];
            for (int i = 0; i < entsnode.Nodes.Count; i++)
            {
                TreeNode entnode = entsnode.Nodes[i];
                if (entnode.Tag == ent) return entnode;
            }
            return null;
        }
        public TreeNode FindCarGenTreeNode(YmapCarGen cargen)
        {
            if (cargen == null) return null;
            TreeNode ymapnode = FindYmapTreeNode(cargen.Ymap);
            if (ymapnode == null) return null;
            var cargensnode = GetChildTreeNode(ymapnode, "CarGens");
            if (cargensnode == null) return null;
            for (int i = 0; i < cargensnode.Nodes.Count; i++)
            {
                TreeNode cargennode = cargensnode.Nodes[i];
                if (cargennode.Tag == cargen) return cargennode;
            }
            return null;
        }
        public TreeNode FindLodLightTreeNode(YmapLODLight lodlight)
        {
            if (lodlight == null) return null;
            TreeNode ymapnode = FindYmapTreeNode(lodlight.Ymap);
            if (ymapnode == null) return null;
            var lodlightsnode = GetChildTreeNode(ymapnode, "LodLights");
            if (lodlightsnode == null) return null;
            int llidx = (lodlight.Ymap?.LODLights?.LodLights != null) ? Array.IndexOf(lodlight.Ymap.LODLights.LodLights, lodlight) : -1;
            FinishProgressive(lodlightsnode, llidx >= 0 ? llidx + 1 : int.MaxValue);
            if ((llidx >= 0) && (llidx < lodlightsnode.Nodes.Count) && (lodlightsnode.Nodes[llidx].Tag == lodlight)) return lodlightsnode.Nodes[llidx];
            for (int i = 0; i < lodlightsnode.Nodes.Count; i++)
            {
                TreeNode lodlightnode = lodlightsnode.Nodes[i];
                if (lodlightnode.Tag == lodlight) return lodlightnode;
            }
            return null;
        }
        public TreeNode FindBoxOccluderTreeNode(YmapBoxOccluder box)
        {
            if (box == null) return null;
            TreeNode ymapnode = FindYmapTreeNode(box.Ymap);
            if (ymapnode == null) return null;
            var boxesnode = GetChildTreeNode(ymapnode, "BoxOccluders");
            if (boxesnode == null) return null;
            for (int i = 0; i < boxesnode.Nodes.Count; i++)
            {
                TreeNode boxnode = boxesnode.Nodes[i];
                if (boxnode.Tag == box) return boxnode;
            }
            return null;
        }
        public TreeNode FindOccludeModelTreeNode(YmapOccludeModel model)
        {
            if (model == null) return null;
            TreeNode ymapnode = FindYmapTreeNode(model.Ymap);
            if (ymapnode == null) return null;
            var modelsnode = GetChildTreeNode(ymapnode, "OccludeModels");
            if (modelsnode == null) return null;
            for (int i = 0; i < modelsnode.Nodes.Count; i++)
            {
                TreeNode modelnode = modelsnode.Nodes[i];
                if (modelnode.Tag == model) return modelnode;
            }
            return null;
        }
        public TreeNode FindOccludeModelTriangleTreeNode(YmapOccludeModelTriangle tri)
        {
            if (tri == null) return null;
            TreeNode ymapnode = FindYmapTreeNode(tri.Ymap);
            if (ymapnode == null) return null;
            var modelsnode = GetChildTreeNode(ymapnode, "OccludeModels");
            if (modelsnode == null) return null;
            for (int i = 0; i < modelsnode.Nodes.Count; i++)
            {
                TreeNode modelnode = modelsnode.Nodes[i];
                if (modelnode.Tag == tri.Model) return modelnode;
            }
            return null;
        }
        public TreeNode FindGrassTreeNode(YmapGrassInstanceBatch batch)
        {
            if (batch == null) return null;
            TreeNode ymapnode = FindYmapTreeNode(batch.Ymap);
            if (ymapnode == null) return null;
            var batchnode = GetChildTreeNode(ymapnode, "GrassBatches");
            if (batchnode == null) return null;
            for (int i = 0; i < batchnode.Nodes.Count; i++)
            {
                TreeNode grassnode = batchnode.Nodes[i];
                if (grassnode.Tag == batch) return grassnode;
            }
            return null;
        }
        public TreeNode FindYtypTreeNode(YtypFile ytyp)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var ytypsnode = GetChildTreeNode(projnode, "Ytyp");
            if (ytypsnode == null) return null;
            var found = FindFileNode(ytypsnode, ytyp, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindArchetypeTreeNode(Archetype archetype)
        {
            if (archetype == null) return null;
            var ytypnode = FindYtypTreeNode(archetype.Ytyp);
            if (ytypnode == null) return null;
            var archetypenode = GetChildTreeNode(ytypnode, "Archetypes");
            if (archetypenode == null) return null;
            for (int i = 0; i < archetypenode.Nodes.Count; i++)
            {
                var archnode = archetypenode.Nodes[i];
                if (archnode.Tag == archetype) return archnode;
            }
            return null;
        }
        public TreeNode FindMloRoomTreeNode(MCMloRoomDef room)
        {
            if (room == null) return null;

            var mloarchetypenode = FindArchetypeTreeNode(room.OwnerMlo);
            if (mloarchetypenode != null)
            {
                var roomsnode = GetChildTreeNode(mloarchetypenode, "Rooms");
                if (roomsnode == null) return null;

                for (int j = 0; j < roomsnode.Nodes.Count; j++)
                {
                    var roomnode = roomsnode.Nodes[j];
                    if (roomnode.Tag == room) return roomnode;
                }
            }

            return null;
        }
        public TreeNode FindMloPortalTreeNode(MCMloPortalDef portal)
        {
            if (portal == null) return null;

            var mloarchetypenode = FindArchetypeTreeNode(portal.OwnerMlo);
            if (mloarchetypenode != null)
            {
                var portalsnode = GetChildTreeNode(mloarchetypenode, "Portals");
                if (portalsnode == null) return null;

                for (int j = 0; j < portalsnode.Nodes.Count; j++)
                {
                    var portalnode = portalsnode.Nodes[j];
                    if (portalnode.Tag == portal) return portalnode;
                }
            }

            return null;
        }
        public TreeNode FindMloEntitySetTreeNode(MCMloEntitySet entset)
        {
            if (entset == null) return null;

            var mloarchetypenode = FindArchetypeTreeNode(entset.OwnerMlo);
            if (mloarchetypenode != null)
            {
                var entsetsnode = GetChildTreeNode(mloarchetypenode, "EntitySets");
                if (entsetsnode == null) return null;

                for (int j = 0; j < entsetsnode.Nodes.Count; j++)
                {
                    var entsetnode = entsetsnode.Nodes[j];
                    if (entsetnode.Tag == entset) return entsetnode;
                }
            }

            return null;
        }
        public TreeNode FindMloEntityTreeNode(MCEntityDef ent)
        {
            var entityroom = ent?.OwnerMlo?.GetEntityRoom(ent);
            if (entityroom != null)
            {
                var roomnode = FindMloRoomTreeNode(entityroom);
                if (roomnode != null)
                {
                    for (var k = 0; k < roomnode.Nodes.Count; k++)
                    {
                        var entitynode = roomnode.Nodes[k];
                        if (entitynode.Tag == ent) return entitynode;
                    }
                }
            }

            var entityportal = ent?.OwnerMlo?.GetEntityPortal(ent);
            if (entityportal != null)
            {
                var portalnode = FindMloPortalTreeNode(entityportal);
                if (portalnode != null)
                {
                    for (var k = 0; k < portalnode.Nodes.Count; k++)
                    {
                        var entitynode = portalnode.Nodes[k];
                        if (entitynode.Tag == ent) return entitynode;
                    }
                }
            }

            var entityset = ent?.OwnerMlo?.GetEntitySet(ent);
            if (entityset != null)
            {
                var setnode = FindMloEntitySetTreeNode(entityset);
                if (setnode != null)
                {
                    for (var k = 0; k < setnode.Nodes.Count; k++)
                    {
                        var entitynode = setnode.Nodes[k];
                        if (entitynode.Tag == ent) return entitynode;
                    }
                }
            }

            return null;
        }
        public TreeNode FindYbnTreeNode(YbnFile ybn)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var ybnsnode = GetChildTreeNode(projnode, "Ybn");
            if (ybnsnode == null) return null;
            var found = FindFileNode(ybnsnode, ybn, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindCollisionBoundsTreeNode(Bounds b)
        {
            if (b == null) return null;
            var bnode = (b.Parent != null) ? FindCollisionBoundsTreeNode(b.Parent) : FindYbnTreeNode(b.GetRootYbn());
            if (bnode == null) return null;
            for (int i = 0; i < bnode.Nodes.Count; i++)
            {
                var nnode = bnode.Nodes[i];
                if (nnode.Tag == b) return nnode;
            }
            return null;
        }
        public TreeNode FindCollisionPolyTreeNode(BoundPolygon p)
        {
            if (p == null) return null;
            var ybnnode = FindCollisionBoundsTreeNode(p.Owner);
            var polynode = GetChildTreeNode(ybnnode, "EditPoly");
            if (polynode == null) return null;
            polynode.Tag = p;
            return polynode;
        }
        public TreeNode FindCollisionVertexTreeNode(BoundVertex v)
        {
            if (v == null) return null;
            var ybnnode = FindCollisionBoundsTreeNode(v.Owner);
            var vertnode = GetChildTreeNode(ybnnode, "EditVertex");
            if (vertnode == null) return null;
            vertnode.Tag = v;
            return vertnode;
        }
        public TreeNode FindYndTreeNode(YndFile ynd)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var yndsnode = GetChildTreeNode(projnode, "Ynd");
            if (yndsnode == null) return null;
            var found = FindFileNode(yndsnode, ynd, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindPathNodeTreeNode(YndNode n)
        {
            if (n == null) return null;
            TreeNode yndnode = FindYndTreeNode(n.Ynd);
            var nodesnode = GetChildTreeNode(yndnode, "Nodes");
            if (nodesnode == null) return null;
            for (int i = 0; i < nodesnode.Nodes.Count; i++)
            {
                TreeNode nnode = nodesnode.Nodes[i];
                if (nnode.Tag == n) return nnode;
            }
            return null;
        }
        public TreeNode FindYnvTreeNode(YnvFile ynv)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var ynvsnode = GetChildTreeNode(projnode, "Ynv");
            if (ynvsnode == null) return null;
            var found = FindFileNode(ynvsnode, ynv, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindNavPolyTreeNode(YnvPoly p)
        {
            if (p == null) return null;
            TreeNode ynvnode = FindYnvTreeNode(p.Ynv);
            var polynode = GetChildTreeNode(ynvnode, "EditPoly");
            if (polynode == null) return null;
            polynode.Tag = p;
            return polynode;
        }
        public TreeNode FindNavPointTreeNode(YnvPoint p)
        {
            if (p == null) return null;
            TreeNode ynvnode = FindYnvTreeNode(p.Ynv);
            var pointnode = GetChildTreeNode(ynvnode, "EditPoint");
            if (pointnode == null) return null;
            pointnode.Tag = p;
            return pointnode;
            //for (int i = 0; i < pointsnode.Nodes.Count; i++)
            //{
            //    TreeNode pnode = pointsnode.Nodes[i];
            //    if (pnode.Tag == p) return pnode;
            //}
            //return null;
        }
        public TreeNode FindNavPortalTreeNode(YnvPortal p)
        {
            if (p == null) return null;
            TreeNode ynvnode = FindYnvTreeNode(p.Ynv);
            var portalnode = GetChildTreeNode(ynvnode, "EditPortal");
            if (portalnode == null) return null;
            portalnode.Tag = p;
            return portalnode;
            //for (int i = 0; i < portalsnode.Nodes.Count; i++)
            //{
            //    TreeNode pnode = portalsnode.Nodes[i];
            //    if (pnode.Tag == p) return pnode;
            //}
            //return null;
        }
        public TreeNode FindTrainTrackTreeNode(TrainTrack track)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var trainsnode = GetChildTreeNode(projnode, "Trains");
            if (trainsnode == null) return null;
            var found = FindFileNode(trainsnode, track, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindTrainNodeTreeNode(TrainTrackNode n)
        {
            if (n == null) return null;
            TreeNode tracknode = FindTrainTrackTreeNode(n.Track);
            var nodesnode = GetChildTreeNode(tracknode, "Nodes");
            if (nodesnode == null) return null;
            for (int i = 0; i < nodesnode.Nodes.Count; i++)
            {
                TreeNode nnode = nodesnode.Nodes[i];
                if (nnode.Tag == n) return nnode;
            }
            return null;
        }
        public TreeNode FindScenarioTreeNode(YmtFile ymt)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var scenariosnode = GetChildTreeNode(projnode, "Scenarios");
            if (scenariosnode == null) return null;
            var found = FindFileNode(scenariosnode, ymt, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindScenarioNodeTreeNode(ScenarioNode p)
        {
            if (p == null) return null;
            TreeNode ymtnode = FindScenarioTreeNode(p.Ymt);
            var pointsnode = GetChildTreeNode(ymtnode, "Points");
            if (pointsnode == null) return null;
            for (int i = 0; i < pointsnode.Nodes.Count; i++)
            {
                TreeNode pnode = pointsnode.Nodes[i];
                if (pnode.Tag == p) return pnode;
            }
            return null;
        }
        public TreeNode FindAudioRelTreeNode(RelFile rel)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var relsnode = GetChildTreeNode(projnode, "AudioRels");
            if (relsnode == null) return null;
            var found = FindFileNode(relsnode, rel, revealing > 0);
            if ((found != null) && (revealing > 0)) EnsureFilled(found);
            return found;
        }
        public TreeNode FindAudioAmbientZoneTreeNode(AudioPlacement zone)
        {
            if (zone == null) return null;
            TreeNode relnode = FindAudioRelTreeNode(zone.RelFile);
            var zonesnode = GetChildTreeNode(relnode, "AmbientZones");
            if (zonesnode == null) return null;
            for (int i = 0; i < zonesnode.Nodes.Count; i++)
            {
                TreeNode znode = zonesnode.Nodes[i];
                if (znode.Tag == zone.AmbientZone) return znode;
            }
            return zonesnode;
        }
        public TreeNode FindAudioAmbientRuleTreeNode(AudioPlacement rule)
        {
            if (rule == null) return null;
            TreeNode relnode = FindAudioRelTreeNode(rule.RelFile);
            var rulesnode = GetChildTreeNode(relnode, "AmbientRules");
            if (rulesnode == null) return null;
            for (int i = 0; i < rulesnode.Nodes.Count; i++)
            {
                TreeNode rnode = rulesnode.Nodes[i];
                if (rnode.Tag == rule.AmbientRule) return rnode;
            }
            return rulesnode;
        }
        public TreeNode FindAudioAmbientRuleTreeNode(uint hash)
        {
            if (ProjectTreeView.Nodes.Count <= 0) return null;
            var projnode = ProjectTreeView.Nodes[0];
            var relsnode = GetChildTreeNode(projnode, "AudioRels");
            if (relsnode == null) return null;
            for (int i = 0; i < relsnode.Nodes.Count; i++)
            {
                var relnode = relsnode.Nodes[i];
                var rel = relnode.Tag as RelFile;
                if (rel == null) continue;
                var rulesnode = GetChildTreeNode(relnode, "AmbientRules");
                if (rulesnode == null) continue;
                for (int j = 0; j < rulesnode.Nodes.Count; j++)
                {
                    var rnode = rulesnode.Nodes[j];
                    var rule = rnode.Tag as Dat151AmbientRule;
                    if (rule == null) continue;
                    if (rule.NameHash == hash) return rnode;
                }
            }
            return null;
        }
        public TreeNode FindAudioStaticEmitterTreeNode(AudioPlacement emitter)
        {
            if (emitter == null) return null;
            TreeNode relnode = FindAudioRelTreeNode(emitter.RelFile);
            var zonenode = GetChildTreeNode(relnode, "StaticEmitters");
            if (zonenode == null) return null;
            //zonenode.Tag = emitter;
            for (int i = 0; i < zonenode.Nodes.Count; i++)
            {
                TreeNode znode = zonenode.Nodes[i];
                if (znode.Tag == emitter.StaticEmitter) return znode;
            }
            return zonenode;
        }
        public TreeNode FindAudioAmbientZoneListTreeNode(Dat151AmbientZoneList list)
        {
            if (list == null) return null;
            TreeNode relnode = FindAudioRelTreeNode(list.Rel);
            var zonelistsnode = GetChildTreeNode(relnode, "AmbientZoneLists");
            if (zonelistsnode == null) return null;
            for (int i = 0; i < zonelistsnode.Nodes.Count; i++)
            {
                TreeNode lnode = zonelistsnode.Nodes[i];
                if (lnode.Tag == list) return lnode;
            }
            return null;
        }
        public TreeNode FindAudioStaticEmitterListTreeNode(Dat151StaticEmitterList list)
        {
            if (list == null) return null;
            TreeNode relnode = FindAudioRelTreeNode(list.Rel);
            var emitterlistsnode = GetChildTreeNode(relnode, "StaticEmitterLists");
            if (emitterlistsnode == null) return null;
            for (int i = 0; i < emitterlistsnode.Nodes.Count; i++)
            {
                TreeNode enode = emitterlistsnode.Nodes[i];
                if (enode.Tag == list) return enode;
            }
            return null;
        }
        public TreeNode FindAudioInteriorTreeNode(Dat151InteriorSettings interior)
        {
            if (interior == null) return null;
            TreeNode relnode = FindAudioRelTreeNode(interior.Rel);
            var interiorsnode = GetChildTreeNode(relnode, "Interiors");
            if (interiorsnode == null) return null;
            for (int i = 0; i < interiorsnode.Nodes.Count; i++)
            {
                TreeNode enode = interiorsnode.Nodes[i];
                if (enode.Tag == interior) return enode;
            }
            return null;
        }
        public TreeNode FindAudioInteriorRoomTreeNode(Dat151InteriorRoom room)
        {
            if (room == null) return null;
            TreeNode relnode = FindAudioRelTreeNode(room.Rel);
            var roomsnode = GetChildTreeNode(relnode, "InteriorRooms");
            if (roomsnode == null) return null;
            for (int i = 0; i < roomsnode.Nodes.Count; i++)
            {
                TreeNode enode = roomsnode.Nodes[i];
                if (enode.Tag == room) return enode;
            }
            return null;
        }





        //---------------------------------------------------------------- reveal

        //Runs a lookup that may build the nodes on the way to an item, then opens the path down to it.
        private TreeNode Reveal(Func<TreeNode> find)
        {
            TreeNode n;
            revealing++;
            try
            {
                n = find();
            }
            finally
            {
                revealing--;
            }
            if (n != null) ExpandAncestors(n);
            return n;
        }
        private void ExpandAncestors(TreeNode n)
        {
            ProjectTreeView.BeginUpdate();
            try
            {
                for (var p = n.Parent; p != null; p = p.Parent)
                {
                    EnsureFilled(p);
                    if (!p.IsExpanded) p.Expand();
                }
            }
            finally
            {
                ProjectTreeView.EndUpdate();
            }
        }

        /// <summary>
        /// Opens the tree straight down to an item, building only the nodes on the way (nothing else gets created), and scrolls to it.
        /// Works for files, entities, archetypes, MLO parts, collision bounds, nodes, points... Returns false when the project doesn't have the item.
        /// select: also select it (this raises the selection event, like clicking on it).
        /// </summary>
        public bool RevealItem(object item, bool select = false)
        {
            if (item == null) return false;
            TreeNode tn = Reveal(() => FindItemNode(item));
            if (tn == null) return false;
            if (select)
            {
                if (ProjectTreeView.SelectedNode == tn) OnItemSelected?.Invoke(item);
                else ProjectTreeView.SelectedNode = tn;
            }
            tn.EnsureVisible();
            return true;
        }
        private TreeNode FindItemNode(object item)
        {
            if (item is YmapEntityDef) return FindEntityTreeNode((YmapEntityDef)item);
            if (item is GameFile) return FindFileTreeNode((GameFile)item);
            if (item is Archetype) return FindArchetypeTreeNode((Archetype)item);
            if (item is YmapCarGen) return FindCarGenTreeNode((YmapCarGen)item);
            if (item is YmapLODLight) return FindLodLightTreeNode((YmapLODLight)item);
            if (item is YmapBoxOccluder) return FindBoxOccluderTreeNode((YmapBoxOccluder)item);
            if (item is YmapOccludeModel) return FindOccludeModelTreeNode((YmapOccludeModel)item);
            if (item is YmapGrassInstanceBatch) return FindGrassTreeNode((YmapGrassInstanceBatch)item);
            if (item is MCEntityDef) return FindMloEntityTreeNode((MCEntityDef)item);
            if (item is MCMloRoomDef) return FindMloRoomTreeNode((MCMloRoomDef)item);
            if (item is MCMloPortalDef) return FindMloPortalTreeNode((MCMloPortalDef)item);
            if (item is MCMloEntitySet) return FindMloEntitySetTreeNode((MCMloEntitySet)item);
            if (item is Bounds) return FindCollisionBoundsTreeNode((Bounds)item);
            if (item is YndNode) return FindPathNodeTreeNode((YndNode)item);
            if (item is TrainTrack) return FindTrainTrackTreeNode((TrainTrack)item);
            if (item is TrainTrackNode) return FindTrainNodeTreeNode((TrainTrackNode)item);
            if (item is ScenarioNode) return FindScenarioNodeTreeNode((ScenarioNode)item);
            return null;
        }

        /// <summary>True when the project has this file (does not depend on what the tree has built).</summary>
        public bool IsFileInProject(GameFile f)
        {
            var p = CurrentProjectFile;
            if ((p == null) || (f == null)) return false;
            if (f is YmapFile) return p.YmapFiles.Contains((YmapFile)f);
            if (f is YtypFile) return p.YtypFiles.Contains((YtypFile)f);
            if (f is YbnFile) return p.YbnFiles.Contains((YbnFile)f);
            if (f is YndFile) return p.YndFiles.Contains((YndFile)f);
            if (f is YnvFile) return p.YnvFiles.Contains((YnvFile)f);
            return false;
        }

        //What is open in the tree is remembered across a rebuild by a path of keys, so the same nodes can be opened again
        private sealed class TreeKey
        {
            public string Name;
            public object Tag;
            public string Text;
            public int Index;
        }
        private List<List<TreeKey>> CaptureExpanded()
        {
            var res = new List<List<TreeKey>>();
            if (ProjectTreeView.Nodes.Count == 0) return res;
            CaptureExpandedRec(ProjectTreeView.Nodes[0], new List<TreeKey>(), res);
            return res;
        }
        private void CaptureExpandedRec(TreeNode node, List<TreeKey> path, List<List<TreeKey>> res)
        {
            if (lazyFill.ContainsKey(node)) return; //never opened: nothing below it
            for (int i = 0; i < node.Nodes.Count; i++)
            {
                var c = node.Nodes[i];
                if (!c.IsExpanded) continue;
                path.Add(new TreeKey { Name = c.Name, Tag = c.Tag, Text = c.Text, Index = i });
                res.Add(new List<TreeKey>(path)); //a parent always comes before its children
                CaptureExpandedRec(c, path, res);
                path.RemoveAt(path.Count - 1);
            }
        }
        private void RestoreExpanded(List<List<TreeKey>> paths)
        {
            if ((paths == null) || (ProjectTreeView.Nodes.Count == 0)) return;
            foreach (var path in paths)
            {
                var n = ProjectTreeView.Nodes[0];
                foreach (var key in path)
                {
                    EnsureFilled(n);
                    n = MatchChild(n, key);
                    if (n == null) break;
                }
                if ((n != null) && !n.IsExpanded)
                {
                    EnsureFilled(n);
                    n.Expand();
                }
            }
        }
        private TreeNode MatchChild(TreeNode parent, TreeKey key)
        {
            TreeNode first = null;
            for (int i = 0; i < parent.Nodes.Count; i++)
            {
                var c = parent.Nodes[i];
                bool same;
                if (!string.IsNullOrEmpty(key.Name)) same = (c.Name == key.Name);
                else if (key.Tag != null) same = ReferenceEquals(c.Tag, key.Tag);
                else same = (c.Text == key.Text);
                if (!same) continue;
                if (i == key.Index) return c; //several with the same name (pages of a long list): the same position wins
                if (first == null) first = c;
            }
            return first;
        }


        public void DeselectNode()
        {
            ProjectTreeView.SelectedNode = null;
        }
        public void TrySelectYmapTreeNode(YmapFile ymap)
        {
            TreeNode ymapnode = Reveal(() => FindYmapTreeNode(ymap));
            if (ymapnode != null)
            {
                if (ProjectTreeView.SelectedNode == ymapnode)
                {
                    OnItemSelected?.Invoke(ymap);
                }
                else
                {
                    ProjectTreeView.SelectedNode = ymapnode;
                }
            }
        }
        public void TrySelectEntityTreeNode(YmapEntityDef ent)
        {
            TreeNode entnode = Reveal(() => FindEntityTreeNode(ent));
            if (entnode != null)
            {
                if (ProjectTreeView.SelectedNode == entnode)
                {
                    OnItemSelected?.Invoke(ent);
                }
                else
                {
                    ProjectTreeView.SelectedNode = entnode;
                }
            }
        }
        public void TrySelectCarGenTreeNode(YmapCarGen cargen)
        {
            TreeNode cargennode = Reveal(() => FindCarGenTreeNode(cargen));
            if (cargennode != null)
            {
                if (ProjectTreeView.SelectedNode == cargennode)
                {
                    OnItemSelected?.Invoke(cargen);
                }
                else
                {
                    ProjectTreeView.SelectedNode = cargennode;
                }
            }
        }
        public void TrySelectLodLightTreeNode(YmapLODLight lodlight)
        {
            TreeNode lodlightnode = Reveal(() => FindLodLightTreeNode(lodlight));
            if (lodlightnode != null)
            {
                if (ProjectTreeView.SelectedNode == lodlightnode)
                {
                    OnItemSelected?.Invoke(lodlight);
                }
                else
                {
                    ProjectTreeView.SelectedNode = lodlightnode;
                }
            }
        }
        public void TrySelectBoxOccluderTreeNode(YmapBoxOccluder box)
        {
            TreeNode boxnode = Reveal(() => FindBoxOccluderTreeNode(box));
            if (boxnode != null)
            {
                if (ProjectTreeView.SelectedNode == boxnode)
                {
                    OnItemSelected?.Invoke(box);
                }
                else
                {
                    ProjectTreeView.SelectedNode = boxnode;
                }
            }
        }
        public void TrySelectOccludeModelTreeNode(YmapOccludeModel model)
        {
            TreeNode modelnode = Reveal(() => FindOccludeModelTreeNode(model));
            if (modelnode != null)
            {
                if (ProjectTreeView.SelectedNode == modelnode)
                {
                    OnItemSelected?.Invoke(model);
                }
                else
                {
                    ProjectTreeView.SelectedNode = modelnode;
                }
            }
        }
        public void TrySelectOccludeModelTriangleTreeNode(YmapOccludeModelTriangle tri)
        {
            TreeNode trinode = Reveal(() => FindOccludeModelTriangleTreeNode(tri));
            if (trinode != null)
            {
                if (ProjectTreeView.SelectedNode == trinode)
                {
                    OnItemSelected?.Invoke(tri);
                }
                else
                {
                    trinode.Tag = tri;//hack to allow the model's node to be selected instead
                    ProjectTreeView.SelectedNode = trinode;
                    trinode.Tag = tri.Model;
                }
            }
        }
        public void TrySelectGrassBatchTreeNode(YmapGrassInstanceBatch grassBatch)
        {
            TreeNode grassNode = Reveal(() => FindGrassTreeNode(grassBatch));
            if (grassNode != null)
            {
                if (ProjectTreeView.SelectedNode == grassNode)
                {
                    OnItemSelected?.Invoke(grassNode);
                }
                else
                {
                    ProjectTreeView.SelectedNode = grassNode;
                }
            }
        }
        public void TrySelectMloEntityTreeNode(MCEntityDef ent)
        {
            TreeNode entnode = Reveal(() => FindMloEntityTreeNode(ent));
            if (entnode != null)
            {
                if (ProjectTreeView.SelectedNode == entnode)
                {
                    OnItemSelected?.Invoke(ent);
                }
                else
                {
                    ProjectTreeView.SelectedNode = entnode;
                }
            }
        }
        public void TrySelectMloRoomTreeNode(MCMloRoomDef room)
        {
            TreeNode roomnode = Reveal(() => FindMloRoomTreeNode(room));
            if (roomnode != null)
            {
                if (ProjectTreeView.SelectedNode == roomnode)
                {
                    OnItemSelected?.Invoke(room);
                }
                else
                {
                    ProjectTreeView.SelectedNode = roomnode;
                }
            }
        }
        public void TrySelectMloPortalTreeNode(MCMloPortalDef portal)
        {
            TreeNode portalnode = Reveal(() => FindMloPortalTreeNode(portal));
            if (portalnode != null)
            {
                if (ProjectTreeView.SelectedNode == portalnode)
                {
                    OnItemSelected?.Invoke(portal);
                }
                else
                {
                    ProjectTreeView.SelectedNode = portalnode;
                }
            }
        }
        public void TrySelectMloEntitySetTreeNode(MCMloEntitySet set)
        {
            TreeNode setnode = Reveal(() => FindMloEntitySetTreeNode(set));
            if (setnode != null)
            {
                if (ProjectTreeView.SelectedNode == setnode)
                {
                    OnItemSelected?.Invoke(set);
                }
                else
                {
                    ProjectTreeView.SelectedNode = setnode;
                }
            }
        }
        public void TrySelectArchetypeTreeNode(Archetype archetype)
        {
            TreeNode archetypenode = Reveal(() => FindArchetypeTreeNode(archetype));
            if (archetypenode != null)
            {
                if (ProjectTreeView.SelectedNode == archetypenode)
                {
                    OnItemSelected?.Invoke(archetype);
                }
                else
                {
                    ProjectTreeView.SelectedNode = archetypenode;
                }
            }
        }
        public TreeNode FindFileTreeNode(GameFile f)
        {
            if (f is YmapFile) return FindYmapTreeNode((YmapFile)f);
            if (f is YtypFile) return FindYtypTreeNode((YtypFile)f);
            if (f is YbnFile) return FindYbnTreeNode((YbnFile)f);
            if (f is YndFile) return FindYndTreeNode((YndFile)f);
            if (f is YnvFile) return FindYnvTreeNode((YnvFile)f);
            return null;
        }
        public void TrySelectFileTreeNode(GameFile f)
        {
            var tnode = Reveal(() => FindFileTreeNode(f));
            if (tnode == null) return;
            if (ProjectTreeView.SelectedNode == tnode)
            {
                OnItemSelected?.Invoke(f);
            }
            else
            {
                ProjectTreeView.SelectedNode = tnode;
            }
            tnode.EnsureVisible();
        }
        public void TrySelectYbnTreeNode(YbnFile ybn)
        {
            var tnode = Reveal(() => FindYbnTreeNode(ybn));
            if (tnode == null) return;
            if (ProjectTreeView.SelectedNode == tnode)
            {
                OnItemSelected?.Invoke(ybn);
            }
            else
            {
                ProjectTreeView.SelectedNode = tnode;
            }
            tnode.EnsureVisible();
        }
        public void TrySelectCollisionBoundsTreeNode(Bounds bounds)
        {
            TreeNode tnode = Reveal(() => FindCollisionBoundsTreeNode(bounds));
            if (tnode == null)
            {
                tnode = Reveal(() => FindYbnTreeNode(bounds?.GetRootYbn()));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(bounds);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectCollisionPolyTreeNode(BoundPolygon poly)
        {
            TreeNode tnode = Reveal(() => FindCollisionPolyTreeNode(poly));
            if (tnode == null)
            {
                tnode = Reveal(() => FindCollisionBoundsTreeNode(poly?.Owner));
            }
            if (tnode == null)
            {
                tnode = Reveal(() => FindYbnTreeNode(poly?.Owner?.GetRootYbn()));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(poly);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectCollisionVertexTreeNode(BoundVertex vert)
        {
            TreeNode tnode = Reveal(() => FindCollisionVertexTreeNode(vert));
            if (tnode == null)
            {
                tnode = Reveal(() => FindCollisionBoundsTreeNode(vert?.Owner));
            }
            if (tnode == null)
            {
                tnode = Reveal(() => FindYbnTreeNode(vert?.Owner?.GetRootYbn()));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(vert);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectPathNodeTreeNode(YndNode node)
        {
            TreeNode tnode = Reveal(() => FindPathNodeTreeNode(node));
            if (tnode == null)
            {
                tnode = Reveal(() => FindYndTreeNode(node?.Ynd));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(node);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectNavPolyTreeNode(YnvPoly poly)
        {
            TreeNode tnode = Reveal(() => FindNavPolyTreeNode(poly));
            if (tnode == null)
            {
                tnode = Reveal(() => FindYnvTreeNode(poly?.Ynv));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(poly);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectNavPointTreeNode(YnvPoint point)
        {
            TreeNode tnode = Reveal(() => FindNavPointTreeNode(point));
            if (tnode == null)
            {
                tnode = Reveal(() => FindYnvTreeNode(point?.Ynv));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(point);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectNavPortalTreeNode(YnvPortal portal)
        {
            TreeNode tnode = Reveal(() => FindNavPortalTreeNode(portal));
            if (tnode == null)
            {
                tnode = Reveal(() => FindYnvTreeNode(portal?.Ynv));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(portal);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectTrainNodeTreeNode(TrainTrackNode node)
        {
            TreeNode tnode = Reveal(() => FindTrainNodeTreeNode(node));
            if (tnode == null)
            {
                tnode = Reveal(() => FindTrainTrackTreeNode(node?.Track));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(node);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectScenarioTreeNode(YmtFile scenario)
        {
            TreeNode tnode = Reveal(() => FindScenarioTreeNode(scenario));
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(scenario);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectScenarioNodeTreeNode(ScenarioNode node)
        {
            TreeNode tnode = Reveal(() => FindScenarioNodeTreeNode(node));
            if (tnode == null)
            {
                tnode = Reveal(() => FindScenarioTreeNode(node?.Ymt));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(node);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioRelTreeNode(RelFile rel)
        {
            TreeNode tnode = Reveal(() => FindAudioRelTreeNode(rel));
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(rel);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioAmbientZoneTreeNode(AudioPlacement zone)
        {
            TreeNode tnode = Reveal(() => FindAudioAmbientZoneTreeNode(zone));
            if (tnode == null)
            {
                tnode = Reveal(() => FindAudioRelTreeNode(zone?.RelFile));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(zone);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioAmbientRuleTreeNode(AudioPlacement rule)
        {
            TreeNode tnode = Reveal(() => FindAudioAmbientRuleTreeNode(rule));
            if (tnode == null)
            {
                tnode = Reveal(() => FindAudioRelTreeNode(rule?.RelFile));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(rule);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioAmbientRuleTreeNode(uint hash)
        {
            //variation for use by the button to select ambient rule from the ambient zone form
            var tnode = Reveal(() => FindAudioAmbientRuleTreeNode(hash));
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(tnode.Tag);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioStaticEmitterTreeNode(AudioPlacement emitter)
        {
            TreeNode tnode = Reveal(() => FindAudioStaticEmitterTreeNode(emitter));
            if (tnode == null)
            {
                tnode = Reveal(() => FindAudioRelTreeNode(emitter?.RelFile));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(emitter);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioAmbientZoneListTreeNode(Dat151AmbientZoneList list)
        {
            TreeNode tnode = Reveal(() => FindAudioAmbientZoneListTreeNode(list));
            if (tnode == null)
            {
                tnode = Reveal(() => FindAudioRelTreeNode(list?.Rel));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(list);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioStaticEmitterListTreeNode(Dat151StaticEmitterList list)
        {
            TreeNode tnode = Reveal(() => FindAudioStaticEmitterListTreeNode(list));
            if (tnode == null)
            {
                tnode = Reveal(() => FindAudioRelTreeNode(list?.Rel));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(list);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioInteriorTreeNode(Dat151InteriorSettings interior)
        {
            TreeNode tnode = Reveal(() => FindAudioInteriorTreeNode(interior));
            if (tnode == null)
            {
                tnode = Reveal(() => FindAudioRelTreeNode(interior?.Rel));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(interior);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }
        public void TrySelectAudioInteriorRoomTreeNode(Dat151InteriorRoom room)
        {
            TreeNode tnode = Reveal(() => FindAudioInteriorRoomTreeNode(room));
            if (tnode == null)
            {
                tnode = Reveal(() => FindAudioRelTreeNode(room?.Rel));
            }
            if (tnode != null)
            {
                if (ProjectTreeView.SelectedNode == tnode)
                {
                    OnItemSelected?.Invoke(room);
                }
                else
                {
                    ProjectTreeView.SelectedNode = tnode;
                }
            }
        }




        public void UpdateYmapTreeNode(YmapFile ymap)
        {
            var tn = FindYmapTreeNode(ymap);
            if (tn != null)
            {
                tn.Text = ymap.RpfFileEntry?.Name ?? ymap.Name;
            }
        }
        public void UpdateYtypTreeNode(YtypFile ytyp)
        {
            var tn = FindYtypTreeNode(ytyp);
            if (tn != null)
            {
                tn.Text = ytyp.RpfFileEntry?.Name ?? ytyp.Name;
            }
        }
        public void UpdateYbnTreeNode(YbnFile ybn)
        {
            var tn = FindYbnTreeNode(ybn);
            if (tn != null)
            {
                tn.Text = ybn.RpfFileEntry?.Name ?? ybn.Name;
            }
        }
        public void UpdateYndTreeNode(YndFile ynd)
        {
            var tn = FindYndTreeNode(ynd);
            if (tn != null)
            {
                tn.Text = ynd.RpfFileEntry?.Name ?? ynd.Name;
            }
        }
        public void UpdateYnvTreeNode(YnvFile ynv)
        {
            var tn = FindYnvTreeNode(ynv);
            if (tn != null)
            {
                tn.Text = ynv.RpfFileEntry?.Name ?? ynv.Name;
            }
        }
        public void UpdateTrainTrackTreeNode(TrainTrack track)
        {
            var tn = FindTrainTrackTreeNode(track);
            if (tn != null)
            {
                tn.Text = track.RpfFileEntry?.Name ?? track.Name;
            }
        }
        public void UpdateScenarioTreeNode(YmtFile scenarios)
        {
            var tn = FindScenarioTreeNode(scenarios);
            if (tn != null)
            {
                tn.Text = scenarios.RpfFileEntry?.Name ?? scenarios.Name;
            }
        }
        public void UpdateAudioRelTreeNode(RelFile rel)
        {
            var tn = FindAudioRelTreeNode(rel);
            if (tn != null)
            {
                tn.Text = rel.RpfFileEntry?.Name ?? rel.Name;
            }
        }
        public void UpdateArchetypeTreeNode(Archetype archetype)
        {
            var tn = FindArchetypeTreeNode(archetype);
            if (tn != null)
            {
                tn.Text = archetype._BaseArchetypeDef.ToString();
            }
        }
        public void UpdateEntityTreeNode(YmapEntityDef ent)
        {
            if (ent == null) return;
            var tn = FindEntityTreeNode(ent);
            var name = ent.CEntityDef.archetypeName.ToString();
            if (tn != null)
            {
                if (ProjectForm.displayentityindexes)
                    tn.Text = $"[{tn.Index}] {name}";
                else
                    tn.Text = name;
            }
            else
            {
                var instance = ent.MloParent?.MloInstance;
                var mcent = instance?.TryGetArchetypeEntity(ent);
                tn = FindMloEntityTreeNode(mcent);
                if (tn != null)
                {
                    if (ProjectForm.displayentityindexes)
                        tn.Text = $"[{tn.Index}] {name}";
                    else
                        tn.Text = name;
                }
            }
        }
        public void UpdateCarGenTreeNode(YmapCarGen cargen)
        {
            var tn = FindCarGenTreeNode(cargen);
            if (tn != null)
            {
                tn.Text = cargen.ToString();
            }
        }
        public void UpdateLodLightTreeNode(YmapLODLight lodlight)
        {
            var tn = FindLodLightTreeNode(lodlight);
            if (tn != null)
            {
                tn.Text = lodlight.ToString();
            }
        }
        public void UpdateBoxOccluderTreeNode(YmapBoxOccluder box)
        {
            var tn = FindBoxOccluderTreeNode(box);
            if (tn != null)
            {
                tn.Text = box.ToString();
            }
        }
        public void UpdateOccludeModelTreeNode(YmapOccludeModel model)
        {
            var tn = FindOccludeModelTreeNode(model);
            if (tn != null)
            {
                tn.Text = model.ToString();
            }
        }
        public void UpdatePathNodeTreeNode(YndNode node)
        {
            var tn = FindPathNodeTreeNode(node);
            if (tn != null)
            {
                tn.Text = node._RawData.ToString();
            }
        }
        public void UpdateNavPolyTreeNode(YnvPoly poly)
        {
            var tn = FindNavPolyTreeNode(poly);
            if (tn != null)
            {
            }
        }
        public void UpdateTrainNodeTreeNode(TrainTrackNode node)
        {
            var tn = FindTrainNodeTreeNode(node);
            if (tn != null)
            {
                tn.Text = node.ToString();
            }
        }
        public void UpdateScenarioNodeTreeNode(ScenarioNode node)
        {
            var tn = FindScenarioNodeTreeNode(node);
            if (tn != null)
            {
                tn.Text = node.MedTypeName + ": " + node.StringText;
            }
        }
        public void UpdateAudioAmbientZoneTreeNode(AudioPlacement zone)
        {
            var tn = FindAudioAmbientZoneTreeNode(zone);
            if (tn != null)
            {
                tn.Text = zone.NameHash.ToString();
            }
        }
        public void UpdateAudioAmbientRuleTreeNode(AudioPlacement rule)
        {
            var tn = FindAudioAmbientRuleTreeNode(rule);
            if (tn != null)
            {
                tn.Text = rule.NameHash.ToString();
            }
        }
        public void UpdateAudioStaticEmitterTreeNode(AudioPlacement emitter)
        {
            var tn = FindAudioStaticEmitterTreeNode(emitter);
            if (tn != null)
            {
                tn.Text = emitter.NameHash.ToString();
            }
        }
        public void UpdateAudioAmbientZoneListTreeNode(Dat151AmbientZoneList list)
        {
            var tn = FindAudioAmbientZoneListTreeNode(list);
            if (tn != null)
            {
                tn.Text = list.NameHash.ToString();
            }
        }
        public void UpdateAudioStaticEmitterListTreeNode(Dat151StaticEmitterList list)
        {
            var tn = FindAudioStaticEmitterListTreeNode(list);
            if (tn != null)
            {
                tn.Text = list.NameHash.ToString();
            }
        }
        public void UpdateAudioInteriorTreeNode(Dat151InteriorSettings interior)
        {
            var tn = FindAudioInteriorTreeNode(interior);
            if (tn != null)
            {
                tn.Text = interior.NameHash.ToString();
            }
        }
        public void UpdateAudioInteriorRoomTreeNode(Dat151InteriorRoom room)
        {
            var tn = FindAudioInteriorRoomTreeNode(room);
            if (tn != null)
            {
                tn.Text = room.NameHash.ToString();
            }
        }



        public void RemoveEntityTreeNode(YmapEntityDef ent)
        {
            var tn = FindEntityTreeNode(ent);
            if ((tn != null) && (tn.Parent != null))
            {
                FinishProgressive(tn.Parent, int.MaxValue);
                tn.Parent.Text = "Entities (" + ent.Ymap.AllEntities.Length.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveCarGenTreeNode(YmapCarGen cargen)
        {
            var tn = FindCarGenTreeNode(cargen);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Car Generators (" + cargen.Ymap.CarGenerators.Length.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveLodLightTreeNode(YmapLODLight lodlight)
        {
            var lodlights = lodlight?.LodLights?.LodLights;
            var tn = FindLodLightTreeNode(lodlight);
            if ((tn != null) && (tn.Parent != null) && (lodlights != null))
            {
                var pn = tn.Parent;
                var yn = pn.Parent;
                yn.Nodes.Remove(pn);
                pn = yn.Nodes.Add("LOD Lights (" + (lodlights?.Length.ToString() ?? "0") + ")");
                pn.Name = "LodLights";
                pn.Tag = lodlight.LodLights.Ymap;
                foreach (var ll in lodlights)
                {
                    var ntn = pn.Nodes.Add(ll.ToString());
                    ntn.Tag = ll;
                }
            }
        }
        public void RemoveBoxOccluderTreeNode(YmapBoxOccluder box)
        {
            var ymap = box?.Ymap;
            var tn = FindBoxOccluderTreeNode(box);
            if ((tn != null) && (tn.Parent != null) && (box != null))
            {
                var pn = tn.Parent;
                var yn = pn.Parent;
                yn.Nodes.Remove(pn);
                pn = yn.Nodes.Add("Box Occluders (" + (ymap?.BoxOccluders?.Length.ToString() ?? "0") + ")");
                pn.Name = "BoxOccluders";
                pn.Tag = ymap;
                if (ymap.BoxOccluders != null)
                {
                    foreach (var b in ymap.BoxOccluders)
                    {
                        var ntn = pn.Nodes.Add(b.ToString());
                        ntn.Tag = b;
                    }
                }
            }
        }
        public void RemoveOccludeModelTreeNode(YmapOccludeModel model)
        {
            var ymap = model?.Ymap;
            var tn = FindOccludeModelTreeNode(model);
            if ((tn != null) && (tn.Parent != null) && (model != null))
            {
                var pn = tn.Parent;
                var yn = pn.Parent;
                yn.Nodes.Remove(pn);
                pn = yn.Nodes.Add("Occlude Models (" + (ymap?.OccludeModels?.Length.ToString() ?? "0") + ")");
                pn.Name = "OccludeModels";
                pn.Tag = ymap;
                if (ymap.OccludeModels != null)
                {
                    foreach (var m in ymap.OccludeModels)
                    {
                        var ntn = pn.Nodes.Add(m.ToString());
                        ntn.Tag = m;
                    }
                }
            }
        }
        public void RemoveGrassBatchTreeNode(YmapGrassInstanceBatch batch)
        {
            var tn = FindGrassTreeNode(batch);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Grass Batches (" + batch.Ymap.GrassInstanceBatches.Length.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveArchetypeTreeNode(Archetype archetype)
        {
            var tn = FindArchetypeTreeNode(archetype);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Archetypes (" + archetype.Ytyp.AllArchetypes.Length.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveMloEntityTreeNode(MCEntityDef ent)
        {
            var tn = FindMloEntityTreeNode(ent);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveMloRoomTreeNode(MCMloRoomDef room)
        {
            var tn = FindMloRoomTreeNode(room);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Rooms (" + (room.OwnerMlo?.rooms?.Length.ToString() ?? "0") + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveMloPortalTreeNode(MCMloPortalDef portal)
        {
            var tn = FindMloPortalTreeNode(portal);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Portals (" + (portal.OwnerMlo?.portals?.Length.ToString() ?? "0") + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveMloEntitySetTreeNode(MCMloEntitySet set)
        {
            var tn = FindMloEntitySetTreeNode(set);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Entity Sets (" + (set.OwnerMlo?.entitySets?.Length.ToString() ?? "0") + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveCollisionBoundsTreeNode(Bounds bounds)
        {
            var tn = FindCollisionBoundsTreeNode(bounds);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemovePathNodeTreeNode(YndNode node)
        {
            var tn = FindPathNodeTreeNode(node);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Nodes (" + node.Ynd.Nodes.Length.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveTrainNodeTreeNode(TrainTrackNode node)
        {
            var tn = FindTrainNodeTreeNode(node);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Nodes (" + node.Track.Nodes.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveScenarioNodeTreeNode(ScenarioNode node)
        {
            var tn = FindScenarioNodeTreeNode(node);
            if ((tn != null) && (tn.Parent != null))
            {
                tn.Parent.Text = "Points (" + (node.Ymt?.ScenarioRegion?.Nodes?.Count ?? 0).ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveAudioAmbientZoneTreeNode(AudioPlacement zone)
        {
            var tn = FindAudioAmbientZoneTreeNode(zone);
            if ((tn != null) && (tn.Parent != null))
            {
                var zones = new List<Dat151AmbientZone>();
                foreach (var reldata in zone.RelFile.RelDatas)
                {
                    if (reldata is Dat151AmbientZone)
                    {
                        zones.Add(reldata as Dat151AmbientZone);
                    }
                }

                tn.Parent.Text = "Ambient Zones (" + zones.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveAudioAmbientRuleTreeNode(AudioPlacement rule)
        {
            var tn = FindAudioAmbientRuleTreeNode(rule);
            if ((tn != null) && (tn.Parent != null))
            {
                var rules = new List<Dat151AmbientRule>();
                foreach (var reldata in rule.RelFile.RelDatas)
                {
                    if (reldata is Dat151AmbientRule)
                    {
                        rules.Add(reldata as Dat151AmbientRule);
                    }
                }

                tn.Parent.Text = "Ambient Rules (" + rules.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveAudioStaticEmitterTreeNode(AudioPlacement emitter)
        {
            var tn = FindAudioStaticEmitterTreeNode(emitter);
            if ((tn != null) && (tn.Parent != null))
            {
                var emitters = new List<Dat151StaticEmitter>();
                foreach (var reldata in emitter.RelFile.RelDatas)
                {
                    if (reldata is Dat151StaticEmitter)
                    {
                        emitters.Add(reldata as Dat151StaticEmitter);
                    }
                }

                tn.Parent.Text = "Static Emitters (" + emitters.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveAudioAmbientZoneListTreeNode(Dat151AmbientZoneList list)
        {
            var tn = FindAudioAmbientZoneListTreeNode(list);
            if ((tn != null) && (tn.Parent != null))
            {
                var zonelists = new List<Dat151AmbientZoneList>();
                foreach (var reldata in list.Rel.RelDatas)
                {
                    if (reldata is Dat151AmbientZoneList)
                    {
                        zonelists.Add(reldata as Dat151AmbientZoneList);
                    }
                }

                tn.Parent.Text = "Ambient Zone Lists (" + zonelists.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveAudioStaticEmitterListTreeNode(Dat151StaticEmitterList list)
        {
            var tn = FindAudioStaticEmitterListTreeNode(list);
            if ((tn != null) && (tn.Parent != null))
            {
                var emitterlists = new List<Dat151StaticEmitterList>();
                foreach (var reldata in list.Rel.RelDatas)
                {
                    if (reldata is Dat151StaticEmitterList)
                    {
                        emitterlists.Add(reldata as Dat151StaticEmitterList);
                    }
                }

                tn.Parent.Text = "Static Emitter Lists (" + emitterlists.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveAudioInteriorTreeNode(Dat151InteriorSettings interior)
        {
            var tn = FindAudioInteriorTreeNode(interior);
            if ((tn != null) && (tn.Parent != null))
            {
                var interiors = new List<Dat151InteriorSettings>();
                foreach (var reldata in interior.Rel.RelDatas)
                {
                    if (reldata is Dat151InteriorSettings)
                    {
                        interiors.Add(reldata as Dat151InteriorSettings);
                    }
                }

                tn.Parent.Text = "Interiors (" + interiors.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }
        public void RemoveAudioInteriorRoomTreeNode(Dat151InteriorRoom room)
        {
            var tn = FindAudioInteriorRoomTreeNode(room);
            if ((tn != null) && (tn.Parent != null))
            {
                var interiors = new List<Dat151InteriorRoom>();
                foreach (var reldata in room.Rel.RelDatas)
                {
                    if (reldata is Dat151InteriorRoom)
                    {
                        interiors.Add(reldata as Dat151InteriorRoom);
                    }
                }

                tn.Parent.Text = "Interior Rooms (" + interiors.Count.ToString() + ")";
                tn.Parent.Nodes.Remove(tn);
            }
        }





        public event ProjectExplorerItemSelectHandler OnItemSelected;
        public event ProjectExplorerItemActivateHandler OnItemActivated;


        private void ClearSelectedNodes()
        {
            foreach (var node in SelectedNodes)
            {
                node.BackColor = Color.Empty;
                node.ForeColor = Color.Empty;
            }
            SelectedNodes.Clear();
        }


        private void ProjectTreeView_AfterSelect(object sender, TreeViewEventArgs e)
        {
            bool focused = ProjectForm?.ContainsFocus ?? this.ContainsFocus;
            bool addSelection = focused && ((ModifierKeys & Keys.Control) > 0);
            bool fillSelection = focused && ((ModifierKeys & Keys.Shift) > 0);
            if (addSelection)
            {
                if (SelectedNodes.Contains(e.Node))
                {
                    e.Node.BackColor = Color.Empty;
                    e.Node.ForeColor = Color.Empty;
                    SelectedNodes.Remove(e.Node);
                }
                else
                {
                    SelectedNodes.Add(e.Node);
                }
            }
            else if (fillSelection)
            {
                var snode = (SelectedNodes.Count == 0) ? null : SelectedNodes[SelectedNodes.Count - 1];
                var pnode = snode?.Parent;

                if ((pnode == null) || (pnode != e.Node?.Parent))
                {
                    SelectedNodes.Add(e.Node);
                }
                else
                {
                    bool start = false;
                    ClearSelectedNodes();
                    foreach (TreeNode cnode in pnode.Nodes)
                    {
                        if (start)
                        {
                            SelectedNodes.Add(cnode);
                        }
                        if (cnode == snode)
                        {
                            if (start) break;
                            else start = true;
                            SelectedNodes.Add(cnode);
                        }
                        if (cnode == e.Node)
                        {
                            if (start) break;
                            else start = true;
                            SelectedNodes.Add(cnode);
                        }
                    }
                }
            }
            else
            {
                ClearSelectedNodes();
                SelectedNodes.Add(e.Node);
            }
            if (SelectedNodes.Count > 1)
            {
                var objs = new List<object>();
                foreach (var node in SelectedNodes)
                {
                    node.BackColor = SystemColors.Highlight;
                    node.ForeColor = SystemColors.HighlightText;
                    objs.Add(node.Tag);
                }
                OnItemSelected?.Invoke(objs.ToArray());
            }
            else
            {
                OnItemSelected?.Invoke(ProjectTreeView.SelectedNode?.Tag);
            }
        }
        private void ProjectTreeView_DoubleClick(object sender, EventArgs e)
        {
            if (ProjectTreeView.SelectedNode != null)
            {
                OnItemActivated?.Invoke(ProjectTreeView.SelectedNode.Tag);
            }
        }

        private void ProjectTreeView_BeforeCollapse(object sender, TreeViewCancelEventArgs e)
        {
            //if (e.Node.Tag != CurrentProjectFile) return; //disabling doubleclick expand/collapse only for project node
            if (inDoubleClick == true && e.Action == TreeViewAction.Collapse) e.Cancel = true;
        }
        private void ProjectTreeView_BeforeExpand(object sender, TreeViewCancelEventArgs e)
        {
            //if (e.Node.Tag != CurrentProjectFile) return; //disabling doubleclick expand/collapse only for project node
            if (inDoubleClick == true && e.Action == TreeViewAction.Expand) e.Cancel = true;
        }
        private void ProjectTreeView_MouseDown(object sender, MouseEventArgs e)
        {
            inDoubleClick = (e.Clicks > 1); //disabling doubleclick expand/collapse
        }

        private void ProjectTreeView_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) != null) //disabling drag and drop text
                e.Effect = DragDropEffects.All;
        }

        private void ProjectTreeView_DragDrop(object sender, DragEventArgs e)
        {
            string[] files = (string[]) e.Data.GetData(DataFormats.FileDrop);
            ProjectForm.OpenFiles(files);

        }

    }
    public delegate void ProjectExplorerItemSelectHandler(object item);
    public delegate void ProjectExplorerItemActivateHandler(object item);
}
