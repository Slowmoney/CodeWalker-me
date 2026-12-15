using CodeWalker.GameFiles;
using CodeWalker.Utils;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CodeWalker.Project.Panels
{
    /// <summary>
    /// The textures of a project item as thumbnails: all the textures of a ytd, or the textures a model (ydr, ydd, yft or an archetype's
    /// drawable) needs and where each one comes from (embedded, its txd, a parent txd, a global lookup, or nowhere: missing).
    /// </summary>
    public class TexturesPanel : ProjectPanel
    {
        public ProjectForm ProjectForm;
        public object Subject { get; private set; }

        private const int ThumbSize = 96;
        private const int MaxWaitMs = 30000;

        private sealed class Entry
        {
            public string Name;
            public string Group;
            public string Param;     //shader parameter(s) that use it
            public Texture Tex;      //null when missing
            public bool Missing;
            public ListViewItem Item;
        }

        private readonly Label header;
        private readonly ListView list;
        private readonly ImageList thumbs;
        private readonly PictureBox preview;
        private readonly TextBox info;
        private readonly Timer timer;
        private readonly Queue<Entry> thumbQueue = new Queue<Entry>();
        private readonly List<Entry> entries = new List<Entry>();
        private Func<bool> step;      //polled by the timer until it returns true (everything it waits for is loaded)
        private DateTime started;
        private string title = "";
        private string status = "";

        public TexturesPanel(ProjectForm projectForm)
        {
            ProjectForm = projectForm;
            Text = "Textures";
            ClientSize = new Size(640, 460);

            header = new Label { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 0), AutoEllipsis = true };

            thumbs = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(ThumbSize, ThumbSize) };
            thumbs.Images.Add("pending", MakePlaceholder(Color.FromArgb(60, 60, 60), "..."));
            thumbs.Images.Add("missing", MakePlaceholder(Color.FromArgb(120, 30, 30), "X"));
            list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.LargeIcon,
                LargeImageList = thumbs,
                ShowGroups = true,
                MultiSelect = false,
                HideSelection = false,
            };
            list.SelectedIndexChanged += (s, e) => ShowSelected();

            preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(40, 40, 40) };
            info = new TextBox { Dock = DockStyle.Bottom, Height = 64, Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = SystemColors.Control, Font = new Font("Consolas", 9f) };
            var right = new Panel { Dock = DockStyle.Right, Width = 260 };
            right.Controls.Add(preview);
            right.Controls.Add(info);
            var split = new Splitter { Dock = DockStyle.Right, Width = 4 };

            Controls.Add(list);       //the fill control goes first, then the ones docked to the edges
            Controls.Add(split);
            Controls.Add(right);
            Controls.Add(header);

            timer = new Timer { Interval = 120 };
            timer.Tick += (s, e) => Tick();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Stop();
                timer.Dispose();
                var old = preview.Image;
                preview.Image = null;
                old?.Dispose();
                thumbs.Dispose();
            }
            base.Dispose(disposing);
        }

        public void SetSubject(object subject)
        {
            Subject = subject;
            Tag = subject;
            timer.Stop();
            thumbQueue.Clear();
            entries.Clear();
            list.Items.Clear();
            list.Groups.Clear();
            while (thumbs.Images.Count > 2) thumbs.Images.RemoveAt(2);
            SetPreview(null, "");
            started = DateTime.UtcNow;
            step = null;

            var cache = ProjectForm?.GameFileCache;
            if ((cache == null) || !cache.IsInited)
            {
                SetHeader(NameOf(subject), "The game file cache isn't loaded yet - select the item again once it is.");
                return;
            }

            if (subject is YtdFile) step = StartYtd((YtdFile)subject, cache);
            else if (subject is YdrFile) step = StartModel(((YdrFile)subject).Name, ShortHash((GameFile)subject), 0, GameFileType.Ydr, cache);
            else if (subject is YddFile) step = StartModel(((YddFile)subject).Name, ShortHash((GameFile)subject), 0, GameFileType.Ydd, cache);
            else if (subject is YftFile) step = StartModel(((YftFile)subject).Name, ShortHash((GameFile)subject), 0, GameFileType.Yft, cache);
            else if (subject is Archetype) step = StartArchetype((Archetype)subject, cache);
            if (step == null)
            {
                SetHeader(NameOf(subject), "Nothing to show textures for.");
                return;
            }
            SetHeader(title, "loading...");
            timer.Start();
            Tick();
        }

        private static string NameOf(object o)
        {
            var f = o as GameFile;
            if (f != null) return f.RpfFileEntry?.Name ?? f.Name ?? "";
            var a = o as Archetype;
            if (a != null) return a.Name;
            return "";
        }
        private static uint ShortHash(GameFile f)
        {
            var e = f.RpfFileEntry;
            if (e == null) return JenkHash.GenHash(System.IO.Path.GetFileNameWithoutExtension(f.Name ?? "").ToLowerInvariant());
            if (e.ShortNameHash == 0) e.ShortNameHash = JenkHash.GenHash(e.GetShortNameLower());
            return e.ShortNameHash;
        }
        private static bool Ready(GameFile f) { return ModelTextureResolver.Ready(f); }
        private static string HashName(uint h) { return ModelTextureResolver.HashName(h); }

        private void SetHeader(string what, string state)
        {
            title = what;
            status = state;
            header.Text = what + (string.IsNullOrEmpty(state) ? "" : "\n" + state);
            Text = "Textures: " + what;
        }

        // ---- what to load ---------------------------------------------------------------------------------------------------

        private Func<bool> StartYtd(YtdFile ytd, GameFileCache cache)
        {
            string name = NameOf(ytd);
            title = name;
            uint hash = ShortHash(ytd);
            return () =>
            {
                var file = Ready(ytd) ? ytd : (cache.GetYtd(hash) ?? ytd);
                if (!Ready(file)) return false;
                var dict = file.TextureDict;
                string group = name;
                var texs = dict?.Textures?.data_items;
                if (texs != null)
                {
                    foreach (var t in texs) if (t != null) entries.Add(new Entry { Name = t.Name, Group = group, Tex = t });
                }
                SetHeader(name, entries.Count + " texture" + (entries.Count == 1 ? "" : "s"));
                return true;
            };
        }

        private Func<bool> StartArchetype(Archetype arch, GameFileCache cache)
        {
            var def = arch._BaseArchetypeDef;
            uint asset = def.assetName.Hash;
            if (asset == 0) asset = arch.Hash;
            GameFileType type;
            uint mhash;
            switch (def.assetType)
            {
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT: type = GameFileType.Yft; mhash = asset; break;
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLEDICTIONARY: type = GameFileType.Ydd; mhash = def.drawableDictionary.Hash; break;
                default: type = GameFileType.Ydr; mhash = asset; break;
            }
            uint txd = def.textureDictionary.Hash;
            if (txd == 0) txd = asset;
            return StartModel(arch.Name, mhash, txd, type, cache, asset);
        }

        //model of the given type, its texture dictionary chain, then the textures its shaders use
        private Func<bool> StartModel(string name, uint modelHash, uint txdHash, GameFileType type, GameFileCache cache, uint drawableName = 0)
        {
            title = name;
            if (txdHash == 0)
            {
                //a model on its own: use the txd of the archetype that uses it, otherwise one named like the model
                txdHash = modelHash;
                var a = cache.GetArchetype(modelHash);
                if ((a != null) && (a._BaseArchetypeDef.textureDictionary.Hash != 0)) txdHash = a._BaseArchetypeDef.textureDictionary.Hash;
            }
            var chain = ModelTextureResolver.GetTxdChain(txdHash, cache);
            return () =>
            {
                GameFile model = null;
                switch (type)
                {
                    case GameFileType.Ydr: model = cache.GetYdr(modelHash); break;
                    case GameFileType.Yft: model = cache.GetYft(modelHash); break;
                    case GameFileType.Ydd: model = cache.GetYdd(modelHash); break;
                }
                if (model == null)
                {
                    SetHeader(name, HashName(modelHash) + "." + type.ToString().ToLowerInvariant() + " not found");
                    return true;
                }
                if (!Ready(model)) return false;

                var ytds = new List<YtdFile>();
                bool allLoaded = true;
                foreach (var h in chain)
                {
                    var y = cache.GetYtd(h);
                    ytds.Add(y);
                    if ((y != null) && !Ready(y)) allLoaded = false;
                }
                if (!allLoaded) return false;

                foreach (var mt in ModelTextureResolver.Resolve(model, chain, ytds, cache))
                {
                    entries.Add(new Entry { Name = mt.Name, Param = mt.Param, Tex = mt.Tex, Group = mt.Group, Missing = mt.Missing });
                }
                int missing = entries.Count(x => x.Missing);
                SetHeader(name, entries.Count + " texture" + (entries.Count == 1 ? "" : "s") + ((missing > 0) ? ", " + missing + " MISSING" : "")
                    + "   (txd: " + string.Join(" > ", chain.Select(HashName)) + ")");
                return true;
            };
        }

        // ---- polling and thumbnails -----------------------------------------------------------------------------------------

        private void Tick()
        {
            if (step != null)
            {
                bool done;
                try { done = step(); }
                catch (Exception ex)
                {
                    SetHeader(title, "failed: " + ex.Message);
                    step = null;
                    timer.Stop();
                    return;
                }
                if (!done && ((DateTime.UtcNow - started).TotalMilliseconds > MaxWaitMs))
                {
                    SetHeader(title, "timed out waiting for the files to load");
                    done = true;
                    entries.Clear();
                }
                if (!done) return;
                step = null;
                BuildList();
            }
            for (int n = 0; (n < 6) && (thumbQueue.Count > 0); n++)
            {
                var e = thumbQueue.Dequeue();
                if (e.Item == null) continue;
                var bmp = MakeThumb(e.Tex);
                if (bmp != null)
                {
                    thumbs.Images.Add(bmp);
                    e.Item.ImageIndex = thumbs.Images.Count - 1;
                }
            }
            if (thumbQueue.Count == 0) timer.Stop();
        }

        private void BuildList()
        {
            list.BeginUpdate();
            try
            {
                var groups = new Dictionary<string, ListViewGroup>();
                foreach (var e in entries.OrderBy(x => x.Missing ? 0 : 1).ThenBy(x => x.Group, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    ListViewGroup g;
                    if (!groups.TryGetValue(e.Group, out g))
                    {
                        g = new ListViewGroup(e.Group);
                        groups[e.Group] = g;
                        list.Groups.Add(g);
                    }
                    var it = new ListViewItem(e.Name, e.Missing ? 1 : 0) { Group = g, Tag = e };
                    e.Item = it;
                    list.Items.Add(it);
                    if (!e.Missing) thumbQueue.Enqueue(e);
                }
                for (int i = 0; i < list.Groups.Count; i++)
                {
                    var g = list.Groups[i];
                    g.Header = g.Header + " (" + g.Items.Count + ")";
                }
            }
            finally
            {
                list.EndUpdate();
            }
            if (list.Items.Count > 0) list.Items[0].Selected = true;
        }

        private void ShowSelected()
        {
            if (list.SelectedItems.Count == 0) return;
            var e = list.SelectedItems[0].Tag as Entry;
            if (e == null) return;
            var sb = new StringBuilder();
            sb.AppendLine(e.Name);
            if (e.Tex != null)
            {
                sb.AppendLine(e.Tex.Width + " x " + e.Tex.Height + ", " + e.Tex.Format + ", " + e.Tex.Levels + " mip" + ((e.Tex.Levels == 1) ? "" : "s"));
            }
            else
            {
                sb.AppendLine("not found in the project or the game files");
            }
            sb.Append(e.Group);
            if (!string.IsNullOrEmpty(e.Param)) sb.Append("   (" + e.Param + ")");
            Bitmap big = null;
            if (e.Tex != null)
            {
                int mip = 0;
                while ((mip < e.Tex.Levels - 1) && (Math.Max(e.Tex.Width, e.Tex.Height) >> mip > 1024)) mip++;
                big = MakeBitmap(e.Tex, mip);
            }
            SetPreview(big, sb.ToString());
        }

        private void SetPreview(Bitmap bmp, string text)
        {
            var old = preview.Image;
            preview.Image = bmp;
            old?.Dispose();
            info.Text = text;
        }

        // ---- bitmaps --------------------------------------------------------------------------------------------------------

        private static Bitmap MakePlaceholder(Color back, string text)
        {
            var bmp = new Bitmap(ThumbSize, ThumbSize, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var f = new Font("Segoe UI", 20f, FontStyle.Bold))
            {
                g.Clear(back);
                var sz = g.MeasureString(text, f);
                g.DrawString(text, f, Brushes.White, (ThumbSize - sz.Width) / 2, (ThumbSize - sz.Height) / 2);
            }
            return bmp;
        }

        /// <summary>The texture's pixels at the given mip as a bitmap (null when it can't be decoded)</summary>
        public static Bitmap MakeBitmap(Texture tex, int mip)
        {
            try
            {
                int cmip = Math.Min(Math.Max(mip, 0), Math.Max(tex.Levels - 1, 0));
                byte[] pixels = DDSIO.GetPixels(tex, cmip);
                int w = Math.Max(tex.Width >> cmip, 1);
                int h = Math.Max(tex.Height >> cmip, 1);
                if (pixels == null) return null;
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var rect = new Rectangle(0, 0, w, h);
                var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, bmp.PixelFormat);
                try
                {
                    int bytes = Math.Min(data.Stride * h, pixels.Length);
                    Marshal.Copy(pixels, 0, data.Scan0, bytes);
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
                return bmp;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Bitmap MakeThumb(Texture tex)
        {
            if (tex == null) return null;
            int mip = 0;
            while ((mip < tex.Levels - 1) && (Math.Max(tex.Width, tex.Height) >> mip > ThumbSize * 2)) mip++;
            using (var src = MakeBitmap(tex, mip))
            {
                if (src == null) return MakePlaceholder(Color.FromArgb(90, 60, 20), "?");
                var bmp = new Bitmap(ThumbSize, ThumbSize, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(40, 40, 40));
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    float s = Math.Min((float)ThumbSize / src.Width, (float)ThumbSize / src.Height);
                    float w = src.Width * s, h = src.Height * s;
                    g.DrawImage(src, (ThumbSize - w) / 2, (ThumbSize - h) / 2, w, h);
                }
                return bmp;
            }
        }
    }
}
