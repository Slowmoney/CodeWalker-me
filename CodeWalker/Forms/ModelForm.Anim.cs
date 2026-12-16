using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //Animation preview additions for ModelForm:
    // - load a clip dictionary (.ycd / .ycd.xml) from disk, not only from the game file cache
    // - use the skeleton of a .yft for a .ydd/.ydr without its own skeleton (ped components)
    // - timeline: play/pause, scrub, frame step, speed, loop
    public partial class ModelForm
    {
        Panel AnimPanel;
        Button AnimLoadYcdButton;
        Button AnimLoadSkelButton;
        CheckBox AnimYftMeshCheckBox;
        Label AnimFilesLabel;
        Button AnimPrevButton;
        Button AnimPlayButton;
        Button AnimNextButton;
        CheckBox AnimLoopCheckBox;
        ComboBox AnimSpeedComboBox;
        TrackBar AnimTrackBar;
        Label AnimTimeLabel;
        System.Windows.Forms.Timer AnimUITimer;

        volatile bool AnimPlaying = true;
        double AnimTime = 0.0; //clip time in seconds (playback units, before clip Rate/StartTime are applied)
        float AnimSpeed = 1.0f;
        volatile bool AnimForceUpdate = false;
        ClipMapEntry AnimLastClip = null;

        string AnimYcdSource = null; //file name of the clip dict loaded from disk
        Dictionary<string, ClipMapEntry> AnimClipsByName = new Dictionary<string, ClipMapEntry>();

        YftFile SkeletonYft = null; //yft providing the skeleton for a ydd/ydr
        string SkeletonSource = null;


        private void EnsureAnimPanel()
        {
            if (AnimPanel != null) return;

            AnimPanel = new Panel();
            AnimPanel.BorderStyle = BorderStyle.FixedSingle;
            AnimPanel.BackColor = SystemColors.Control;
            AnimPanel.Height = 58;
            AnimPanel.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            AnimLoadYcdButton = new Button() { Text = "Load YCD...", Location = new Point(4, 3), Size = new Size(80, 23) };
            AnimLoadYcdButton.Click += (s, e) => LoadYcdFromFileDialog();

            AnimLoadSkelButton = new Button() { Text = "YFT skeleton...", Location = new Point(88, 3), Size = new Size(95, 23) };
            AnimLoadSkelButton.Click += (s, e) => LoadSkeletonFromFileDialog();

            AnimYftMeshCheckBox = new CheckBox() { Text = "YFT mesh", Location = new Point(190, 6), AutoSize = true };

            AnimFilesLabel = new Label() { Location = new Point(270, 8), AutoSize = true, Text = "" };

            AnimPrevButton = new Button() { Text = "<", Location = new Point(4, 29), Size = new Size(26, 23) };
            AnimPrevButton.Click += (s, e) => AnimStepFrame(-1);

            AnimPlayButton = new Button() { Text = "Pause", Location = new Point(32, 29), Size = new Size(50, 23) };
            AnimPlayButton.Click += (s, e) => AnimSetPlaying(!AnimPlaying);

            AnimNextButton = new Button() { Text = ">", Location = new Point(84, 29), Size = new Size(26, 23) };
            AnimNextButton.Click += (s, e) => AnimStepFrame(1);

            AnimLoopCheckBox = new CheckBox() { Text = "Loop", Location = new Point(116, 32), AutoSize = true, Checked = true };

            AnimSpeedComboBox = new ComboBox() { Location = new Point(166, 30), Size = new Size(55, 21), DropDownStyle = ComboBoxStyle.DropDownList };
            AnimSpeedComboBox.Items.AddRange(new object[] { "0.1x", "0.25x", "0.5x", "1x", "1.5x", "2x" });
            AnimSpeedComboBox.SelectedIndex = 3;
            AnimSpeedComboBox.SelectedIndexChanged += (s, e) =>
            {
                var str = AnimSpeedComboBox.SelectedItem as string ?? "1x";
                float.TryParse(str.TrimEnd('x'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sp);
                AnimSpeed = (sp > 0) ? sp : 1.0f;
            };

            AnimTrackBar = new TrackBar() { Location = new Point(226, 29), AutoSize = false, Height = 26, Minimum = 0, Maximum = 1000, TickStyle = TickStyle.None, SmallChange = 1, LargeChange = 50 };
            AnimTrackBar.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            AnimTrackBar.Scroll += (s, e) =>
            {
                AnimSetPlaying(false);
                var len = GetAnimClipLength(AnimClip);
                AnimTime = (len > 0) ? ClampAnimTime(len * AnimTrackBar.Value / 1000.0, len) : 0.0;
                AnimForceUpdate = true;
            };

            AnimTimeLabel = new Label() { AutoSize = false, Size = new Size(190, 20), TextAlign = ContentAlignment.MiddleLeft, Text = "" };
            AnimTimeLabel.Anchor = AnchorStyles.Right | AnchorStyles.Top;

            AnimPanel.Controls.AddRange(new Control[] { AnimLoadYcdButton, AnimLoadSkelButton, AnimYftMeshCheckBox, AnimFilesLabel,
                AnimPrevButton, AnimPlayButton, AnimNextButton, AnimLoopCheckBox, AnimSpeedComboBox, AnimTrackBar, AnimTimeLabel });

            Controls.Add(AnimPanel);
            AnimPanel.BringToFront();

            ToolsPanel.VisibleChanged += (s, e) => LayoutAnimPanel();
            ToolsPanel.SizeChanged += (s, e) => LayoutAnimPanel();
            Resize += (s, e) => LayoutAnimPanel();
            LayoutAnimPanel();

            AnimUITimer = new System.Windows.Forms.Timer();
            AnimUITimer.Interval = 40;
            AnimUITimer.Tick += (s, e) => UpdateAnimUI();
            AnimUITimer.Start();
            FormClosed += (s, e) => { AnimUITimer?.Stop(); };
        }

        private void LayoutAnimPanel()
        {
            if (AnimPanel == null) return;
            int left = ToolsPanel.Visible ? (ToolsPanel.Right + 6) : 50;
            int bottom = StatusStrip.Visible ? StatusStrip.Top : ClientSize.Height;
            int width = Math.Max(420, ClientSize.Width - left - 12);
            AnimPanel.SetBounds(left, bottom - AnimPanel.Height - 6, width, AnimPanel.Height);
            int inner = AnimPanel.ClientSize.Width;
            AnimTimeLabel.Location = new Point(inner - AnimTimeLabel.Width - 2, 32);
            AnimTrackBar.Width = Math.Max(60, AnimTimeLabel.Left - AnimTrackBar.Left - 4);
        }

        private void AnimSetPlaying(bool playing)
        {
            AnimPlaying = playing;
            if (AnimPlayButton != null) AnimPlayButton.Text = playing ? "Pause" : "Play";
        }

        private void UpdateAnimUI()
        {
            if (AnimPanel == null) return;
            var clip = AnimClip;
            var len = GetAnimClipLength(clip);

            AnimLoadSkelButton.Enabled = (Ydd != null) || (Ydr != null);
            AnimYftMeshCheckBox.Enabled = (SkeletonYft != null);

            var files = new List<string>();
            if (!string.IsNullOrEmpty(AnimYcdSource)) files.Add("ycd: " + AnimYcdSource);
            if (!string.IsNullOrEmpty(SkeletonSource)) files.Add("skeleton: " + SkeletonSource);
            var ftext = string.Join("   ", files);
            if (AnimFilesLabel.Text != ftext) AnimFilesLabel.Text = ftext;

            if ((clip == null) || (len <= 0))
            {
                AnimTimeLabel.Text = (clip == null) ? "no clip" : "clip has no length";
                if (AnimTrackBar.Value != 0) AnimTrackBar.Value = 0;
                return;
            }

            var t = AnimTime;
            int tv = (int)Math.Round(1000.0 * t / len);
            tv = Math.Max(0, Math.Min(1000, tv));
            if (AnimTrackBar.Value != tv) AnimTrackBar.Value = tv;

            var anim = GetAnimClipAnimation(clip, out var startTime, out var rate);
            string ftxt = "";
            if ((anim != null) && (anim.Frames > 1) && (anim.Duration > 0))
            {
                var at = startTime + (float)(t * rate);
                var frame = at / anim.Duration * (anim.Frames - 1);
                ftxt = string.Format(System.Globalization.CultureInfo.InvariantCulture, "  frame {0:0.0}/{1}", frame, anim.Frames - 1);
            }
            AnimTimeLabel.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.000}/{1:0.000}s{2}", t, len, ftxt);
        }


        //called from the render thread each frame, before the model is rendered.
        private void UpdateAnimTimeline(float elapsed)
        {
            var clip = AnimClip;
            if (clip != AnimLastClip)
            {
                if (AnimLastClip != null)
                {
                    AnimLastClip.OverridePlayTime = false; //don't leave shared cache clips frozen
                }
                AnimLastClip = clip;
                AnimTime = 0.0;
                AnimForceUpdate = true;
            }
            if (clip == null) return;

            var len = GetAnimClipLength(clip);
            if (len <= 0) return;

            if (AnimPlaying)
            {
                var t = AnimTime + elapsed * AnimSpeed;
                if (t >= len)
                {
                    if (AnimLoopCheckBox?.Checked ?? true)
                    {
                        t %= len;
                    }
                    else
                    {
                        t = len;
                        AnimPlaying = false;
                        try { BeginInvoke(new Action(() => AnimSetPlaying(false))); } catch { }
                    }
                }
                AnimTime = ClampAnimTime(t, len);
            }

            var pt = (float)AnimTime;
            if (AnimForceUpdate)
            {
                //Renderable.UpdateAnims skips the update when the time didn't change - nudge it when the clip or pose changed.
                AnimForceUpdate = false;
                pt += 1e-5f;
            }
            clip.OverridePlayTime = true;
            clip.PlayTime = pt;
        }

        private static double ClampAnimTime(double t, double len)
        {
            //GetPlaybackTime wraps with %, so the exact end would show frame 0.
            var max = Math.Max(0.0, len - 1e-4);
            return Math.Max(0.0, Math.Min(max, t));
        }

        private void AnimStepFrame(int dir)
        {
            AnimSetPlaying(false);
            var clip = AnimClip;
            var len = GetAnimClipLength(clip);
            if (len <= 0) return;
            var anim = GetAnimClipAnimation(clip, out var startTime, out var rate);
            double dt = len / 30.0;
            if ((anim != null) && (anim.Frames > 1) && (anim.Duration > 0) && (rate > 0))
            {
                dt = (anim.Duration / (anim.Frames - 1)) / rate;
            }
            var f = Math.Round(AnimTime / dt) + dir;
            var nf = Math.Max(1, (int)Math.Round(len / dt));
            if (f < 0) f = nf - 1;
            if (f >= nf) f = 0;
            AnimTime = ClampAnimTime(f * dt, len);
            AnimForceUpdate = true;
        }

        private static double GetAnimClipLength(ClipMapEntry cme)
        {
            var clip = cme?.Clip;
            if (clip is ClipAnimation ca)
            {
                var rate = (ca.Rate > 0) ? ca.Rate : 1.0f;
                return (ca.EndTime - ca.StartTime) / rate;
            }
            if (clip is ClipAnimationList cl)
            {
                return cl.Duration;
            }
            return 0.0;
        }

        private static Animation GetAnimClipAnimation(ClipMapEntry cme, out float startTime, out float rate)
        {
            startTime = 0.0f;
            rate = 1.0f;
            var clip = cme?.Clip;
            if (clip is ClipAnimation ca)
            {
                startTime = ca.StartTime;
                rate = (ca.Rate > 0) ? ca.Rate : 1.0f;
                return ca.Animation;
            }
            if (clip is ClipAnimationList cl)
            {
                var first = cl.Animations?.Data?.FirstOrDefault(a => a?.Animation != null);
                if (first != null)
                {
                    startTime = first.StartTime;
                    rate = (first.Rate > 0) ? first.Rate : 1.0f;
                    return first.Animation;
                }
            }
            return null;
        }


        //fills the clip combo from a clip dictionary. used for game cache and disk ycds.
        private void PopulateClipList(YcdFile ycd)
        {
            Ycd = ycd;
            AnimClipsByName.Clear();

            ClipComboBox.Items.Clear();
            ClipComboBox.Items.Add("");

            if (ycd?.ClipMapEntries == null)
            {
                ClipComboBox.SelectedIndex = 0;
                AnimClip = null;
                return;
            }

            List<string> items = new List<string>();
            foreach (var cme in ycd.ClipMapEntries)
            {
                var name = cme?.Clip?.ShortName;
                if (string.IsNullOrEmpty(name)) continue;
                if (AnimClipsByName.ContainsKey(name)) continue;
                AnimClipsByName[name] = cme;
                items.Add(name);
            }

            items.Sort();
            foreach (var item in items)
            {
                ClipComboBox.Items.Add(item);
            }
        }

        private ClipMapEntry FindClip(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (AnimClipsByName.TryGetValue(name, out var cme)) return cme;
            MetaHash cliphash = JenkHash.GenHash(name);
            Ycd?.ClipMap?.TryGetValue(cliphash, out cme);
            return cme;
        }


        private void LoadYcdFromFileDialog()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "Open clip dictionary";
                ofd.Filter = "Clip dictionary (*.ycd;*.ycd.xml)|*.ycd;*.xml|All files (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                LoadYcdFromFile(ofd.FileName);
            }
        }

        public void LoadYcdFromFile(string path)
        {
            YcdFile ycd;
            try
            {
                if (path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    ycd = XmlYcd.GetYcd(File.ReadAllText(path));
                }
                else
                {
                    ycd = LoadResourceFromDisk<YcdFile>(path);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't load clip dictionary:\n" + ex.Message, "Load YCD");
                return;
            }

            AnimYcdSource = Path.GetFileName(path);
            PopulateClipList(ycd);

            //select the first clip so something plays straight away.
            if (ClipComboBox.Items.Count > 1)
            {
                ClipComboBox.SelectedIndex = 1;
                SelectClip(ClipComboBox.Items[1] as string);
            }
            AnimSetPlaying(true);
            UpdateStatus("Loaded " + AnimYcdSource + ": " + AnimClipsByName.Count + " clips");
        }


        private void LoadSkeletonFromFileDialog()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "Open fragment (.yft) with the skeleton";
                ofd.Filter = "Fragment (*.yft;*.yft.xml)|*.yft;*.xml|All files (*.*)|*.*";
                var dir = GetModelDiskFolder();
                if (dir != null) ofd.InitialDirectory = dir;
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                LoadSkeletonFromFile(ofd.FileName);
            }
        }

        public void LoadSkeletonFromFile(string path)
        {
            try
            {
                YftFile yft;
                if (path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    yft = XmlYft.GetYft(File.ReadAllText(path), Path.GetDirectoryName(path));
                }
                else
                {
                    yft = LoadResourceFromDisk<YftFile>(path);
                }
                if (!AttachSkeleton(yft, Path.GetFileName(path)))
                {
                    MessageBox.Show(this, "This file has no skeleton.", "YFT skeleton");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't load fragment:\n" + ex.Message, "YFT skeleton");
            }
        }

        private string GetModelDiskFolder()
        {
            var p = rpfFileEntry?.Path;
            if (string.IsNullOrEmpty(p)) return null;
            try
            {
                if (File.Exists(p)) return Path.GetDirectoryName(p);
            }
            catch { }
            return null;
        }

        private IEnumerable<DrawableBase> GetSkinTargetDrawables()
        {
            if (Ydd?.Drawables != null)
            {
                foreach (var d in Ydd.Drawables) if (d != null) yield return d;
            }
            else if (Ydr?.Drawable != null)
            {
                yield return Ydr.Drawable;
            }
        }

        //for ped components (.ydd) the skeleton lives in the ped .yft. find it next to the ydd.
        private void TryAutoAttachSkeleton()
        {
            var targets = GetSkinTargetDrawables().ToList();
            if (targets.Count == 0) return;
            if (targets.All(d => d.Skeleton != null)) return; //nothing to do

            var e = rpfFileEntry;
            if (e == null) return;
            var basename = Path.GetFileNameWithoutExtension(e.NameLower ?? e.Name ?? "");
            if (string.IsNullOrEmpty(basename)) return;
            var yftname = basename + ".yft";

            try
            {
                //1. loose file on disk next to the ydd
                var dir = GetModelDiskFolder();
                if (dir != null)
                {
                    var path = Path.Combine(dir, yftname);
                    if (File.Exists(path))
                    {
                        AttachSkeleton(LoadResourceFromDisk<YftFile>(path), yftname);
                        return;
                    }
                }

                //2. same folder inside the RPF
                var sib = e.Parent?.Files?.FirstOrDefault(f => f.NameLower == yftname);
                if (sib != null)
                {
                    AttachSkeleton(RpfFile.GetFile<YftFile>(sib), yftname);
                    return;
                }

                //3. game file cache (vanilla peds)
                if ((gameFileCache != null) && gameFileCache.IsInited)
                {
                    var hash = JenkHash.GenHash(basename);
                    var yft = gameFileCache.GetYft(hash);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while ((yft != null) && (!yft.Loaded) && (sw.ElapsedMilliseconds < 3000))
                    {
                        Thread.Sleep(5);
                        yft = gameFileCache.GetYft(hash);
                    }
                    if (yft?.Loaded ?? false)
                    {
                        AttachSkeleton(yft, yftname + " (game)");
                    }
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("Skeleton auto-load failed: " + ex.Message);
            }
        }

        private bool AttachSkeleton(YftFile yft, string sourceName)
        {
            var skel = yft?.Fragment?.Drawable?.Skeleton;
            if (skel == null) return false;

            lock (Renderer.RenderSyncRoot)
            {
                foreach (var d in GetSkinTargetDrawables())
                {
                    if (d.Skeleton == null)
                    {
                        d.Skeleton = skel;
                    }
                    else if (d.Skeleton != skel)
                    {
                        //same approach as Renderer.RenderPedComponent: point the drawable's bones at the fragment's bones.
                        var dskel = d.Skeleton;
                        if ((skel.Bones?.Items != null) && (dskel.Bones?.Items != null) && (dskel.BonesMap != null))
                        {
                            for (int b = 0; b < skel.Bones.Items.Length; b++)
                            {
                                var srcbone = skel.Bones.Items[b];
                                if (dskel.BonesMap.TryGetValue(srcbone.Tag, out var dstbone))
                                {
                                    if (srcbone == dstbone) break; //already done
                                    if ((dstbone.Index >= 0) && (dstbone.Index < dskel.Bones.Items.Length))
                                    {
                                        dskel.Bones.Items[dstbone.Index] = srcbone;
                                    }
                                    dskel.BonesMap[srcbone.Tag] = srcbone;
                                }
                            }
                            dskel.BonesSorted = skel.BonesSorted;
                        }
                    }
                    Renderer.Invalidate(d); //renderables capture the skeleton when created
                }
            }

            SkeletonYft = yft;
            SkeletonSource = sourceName;
            Skeleton = skel;
            UpdateStatus("Skeleton from " + sourceName);
            return true;
        }

        private void RenderSkeletonYftMesh()
        {
            if ((SkeletonYft?.Fragment == null) || !(AnimYftMeshCheckBox?.Checked ?? false)) return;
            Renderer.RenderFragment(null, null, SkeletonYft.Fragment, 0, AnimClip);
        }


        private static T LoadResourceFromDisk<T>(string path) where T : class, PackedFile, new()
        {
            var data = File.ReadAllBytes(path);
            uint rsc7 = (data.Length > 4) ? BitConverter.ToUInt32(data, 0) : 0;
            if (rsc7 != 0x37435352) throw new Exception("not an RSC7 resource: " + path);
            var e = RpfFile.CreateResourceFileEntry(ref data, 0);
            data = ResourceBuilder.Decompress(data);
            var name = Path.GetFileName(path);
            e.Name = name;
            e.NameLower = name.ToLowerInvariant();
            e.NameHash = JenkHash.GenHash(e.NameLower);
            e.ShortNameHash = JenkHash.GenHash(Path.GetFileNameWithoutExtension(e.NameLower));
            e.Path = path;
            var f = new T();
            f.Load(data, e);
            return f;
        }
    }
}
