using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace CodeWalker
{
    public partial class WorldForm
    {
        //Tools for the selected drawable light (selection mode "Drawable Light"): which way it leaks through the walls, and a culling plane
        //set from the surface above it (ceiling) or from the surface in the middle of the screen (wall). The edit is live; "Save model" writes it
        //to the project's ydr / yft / ydd.

        private Panel lightToolsPanel;
        private Label lightToolsLabel;
        private CheckBox lightLeaksCheck;
        private MapSelection lightToolsItem;      //MapSelection is a struct: lightToolsActive says whether it holds a light
        private bool lightToolsActive;
        private readonly HashSet<GameFile> lightEditedModels = new HashSet<GameFile>();

        private const int LightLeakRays = 256;

        public Vector3 CameraPosition { get { return camera.Position; } }

        /// <summary>Selects a drawable light of an entity (selection mode "Drawable Light") and goes there; used by the lights list</summary>
        public void SelectDrawableLight(YmapEntityDef ent, Archetype arch, DrawableBase drawable, LightAttributes light, Vector3 worldPosition)
        {
            if ((ent == null) || (light == null)) return;
            SetSelectionMode("Drawable Light");
            var sel = new MapSelection { EntityDef = ent, Archetype = arch, Drawable = drawable, DrawableLight = light };
            SelectItem(sel);
            GoToPosition(worldPosition);
        }

        private void InitLightTools()
        {
            lightToolsPanel = new Panel { Dock = DockStyle.Bottom, Height = 132, Visible = false };
            lightLeaksCheck = new CheckBox { Text = "Show leaks (red: lights through a surface, green: culled)", Left = 4, Top = 4, Width = 190, Height = 32, AutoSize = false };
            lightLeaksCheck.CheckedChanged += (s, e) => LightToolsRefreshLeaks();
            var ceiling = new Button { Text = "Cull plane: ceiling", Left = 4, Top = 38, Width = 94, Height = 24 };
            ceiling.Click += (s, e) => LightToolsSetPlane(false);
            var wall = new Button { Text = "Cull plane: wall", Left = 100, Top = 38, Width = 94, Height = 24 };
            wall.Click += (s, e) => LightToolsSetPlane(true);
            var clear = new Button { Text = "Remove plane", Left = 4, Top = 64, Width = 94, Height = 24 };
            clear.Click += (s, e) => LightToolsClearPlane();
            var save = new Button { Text = "Save model...", Left = 100, Top = 64, Width = 94, Height = 24 };
            save.Click += (s, e) => LightToolsSave();
            lightToolsLabel = new Label { Left = 4, Top = 92, Width = 190, Height = 38, AutoEllipsis = false };
            lightToolsPanel.Controls.AddRange(new Control[] { lightLeaksCheck, ceiling, wall, clear, save, lightToolsLabel });

            SelExtensionPropertyGrid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            SelectionExtensionTabPage.Controls.Add(lightToolsPanel);
            SelectionExtensionTabPage.Resize += (s, e) => LightToolsLayout();
            LightToolsLayout();
        }

        private void LightToolsLayout()
        {
            if (lightToolsPanel == null) return;
            int h = SelectionExtensionTabPage.ClientSize.Height - SelExtensionPropertyGrid.Top - (lightToolsPanel.Visible ? lightToolsPanel.Height : 0);
            SelExtensionPropertyGrid.Height = Math.Max(h, 40);
        }

        //the tab shows a light: show its tools; any other item: hide them (and the lines)
        private void UpdateLightTools(MapSelection item, bool hasItem = true)
        {
            if (lightToolsPanel == null) return;
            bool isLight = hasItem && (item.DrawableLight != null) && (item.EntityDef != null);
            lightToolsActive = isLight;
            lightToolsItem = isLight ? item : default(MapSelection);
            lightToolsPanel.Visible = isLight;
            LightToolsLayout();
            if (!isLight)
            {
                Renderer.LightLeakLines = null;
                return;
            }
            lightToolsLabel.Text = DescribeLightPlane(item.DrawableLight);
            LightToolsRefreshLeaks();
        }

        private static string DescribeLightPlane(LightAttributes l)
        {
            if ((l.Flags & Renderer.LightFlagUseCullPlane) == 0) return "No culling plane.";
            return "Culling plane: normal " + FloatUtil.GetVector3String(l.CullingPlaneNormal) + ", offset " + FloatUtil.ToString(l.CullingPlaneOffset);
        }

        // ---------------------------------------------------------------------------------------------------------- geometry

        private bool LightToolsFrame(out YmapEntityDef ent, out LightAttributes l, out Vector3 lpWorld, out Quaternion ori, out Vector3 scale)
        {
            ent = lightToolsActive ? lightToolsItem.EntityDef : null;
            l = lightToolsActive ? lightToolsItem.DrawableLight : null;
            lpWorld = Vector3.Zero;
            ori = Quaternion.Identity;
            scale = Vector3.One;
            if ((ent == null) || (l == null)) return false;
            ori = ent.Orientation;
            scale = ent.Scale;
            if ((scale.X == 0) || (scale.Y == 0) || (scale.Z == 0)) scale = Vector3.One;
            lpWorld = ent.Position + ori.Multiply(l.Position * scale);
            return true;
        }

        private static IEnumerable<Vector3> SphereDirections(int n)
        {
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            for (int i = 0; i < n; i++)
            {
                double z = 1.0 - (2.0 * i + 1.0) / n;
                double r = Math.Sqrt(Math.Max(0, 1.0 - z * z));
                double a = golden * i;
                yield return new Vector3((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r), (float)z);
            }
        }

        //is the point (model space) cut off by the light's culling plane (the shader: dot(lightPos - pixel, N) - offset > 0)
        private static bool CulledByPlane(LightAttributes l, Vector3 modelPoint)
        {
            if ((l.Flags & Renderer.LightFlagUseCullPlane) == 0) return false;
            return (Vector3.Dot(l.Position - modelPoint, l.CullingPlaneNormal) - l.CullingPlaneOffset) > 0;
        }

        private void LightToolsRefreshLeaks()
        {
            if ((lightLeaksCheck == null) || !lightLeaksCheck.Checked || !lightToolsActive)
            {
                Renderer.LightLeakLines = null;
                return;
            }
            YmapEntityDef ent; LightAttributes l; Vector3 lp; Quaternion ori; Vector3 scale;
            if (!LightToolsFrame(out ent, out l, out lp, out ori, out scale)) return;

            var cursor = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            var lines = new List<Rendering.Renderer.LightLeakLine>();
            int blocked = 0, leaking = 0, culled = 0, free = 0, nohit = 0;
            try
            {
                var inv = Quaternion.Invert(ori);
                float range = Math.Max(l.Falloff, 0.5f);
                bool spot = (l.Type == LightType.Spot);
                var ldir = spot ? Vector3.Normalize(ori.Multiply(l.Direction)) : Vector3.Zero;
                float cosCone = spot ? (float)Math.Cos(Math.Min(Math.Max(Math.Max(l.ConeInnerAngle, l.ConeOuterAngle), 1f), 89f) * Math.PI / 180.0) : -1f;
                uint cred = (uint)new Color4(1.0f, 0.15f, 0.1f, 1.0f).ToRgba();
                uint cgreen = (uint)new Color4(0.2f, 0.9f, 0.3f, 1.0f).ToRgba();
                foreach (var d in SphereDirections(LightLeakRays))
                {
                    if (spot && (Vector3.Dot(d, ldir) < cosCone)) continue;
                    var hit = Raycast(new Ray(lp, d));
                    if (!hit.Hit) { nohit++; continue; }
                    if (hit.HitDist >= range) { free++; continue; }
                    blocked++;
                    var through = lp + d * (hit.HitDist + 0.05f);
                    var modelPoint = inv.Multiply(through - ent.Position) / scale;
                    if (CulledByPlane(l, modelPoint))
                    {
                        culled++;
                        lines.Add(new Rendering.Renderer.LightLeakLine { A = lp + d * hit.HitDist, B = lp + d * range, Colour = cgreen });
                    }
                    else
                    {
                        leaking++;
                        lines.Add(new Rendering.Renderer.LightLeakLine { A = lp + d * hit.HitDist, B = lp + d * range, Colour = cred });
                    }
                }
            }
            finally
            {
                Cursor.Current = cursor;
            }
            Renderer.LightLeakLines = lines.ToArray();
            string stats = "Leaks: " + leaking + " of " + blocked + " rays that hit a surface within " + FloatUtil.ToString(l.Falloff) + " m go through it, " + culled + " culled";
            if (nohit == LightLeakRays) stats = "No collision found around the light (turn collisions on and move closer).";
            lightToolsLabel.Text = DescribeLightPlane(l) + "\n" + stats;
        }

        // ---------------------------------------------------------------------------------------------------------- editing

        private void LightToolsSetPlane(bool fromScreenCentre)
        {
            YmapEntityDef ent; LightAttributes l; Vector3 lp; Quaternion ori; Vector3 scale;
            if (!LightToolsFrame(out ent, out l, out lp, out ori, out scale)) return;

            Ray ray;
            if (fromScreenCentre)
            {
                ray = new Ray(camera.Position, Vector3.Normalize(camera.ViewDirection)); //what the crosshair is on
            }
            else
            {
                ray = new Ray(lp, Vector3.UnitZ); //straight up from the lamp
            }
            var hit = Raycast(ray);
            if (!hit.Hit)
            {
                lightToolsLabel.Text = fromScreenCentre ? "Nothing under the crosshair: look at the wall (collision has to be loaded)." : "Nothing above the light: collision isn't loaded there.";
                return;
            }
            var pw = ray.Position + ray.Direction * hit.HitDist;
            var nw = hit.Normal;
            if (nw.LengthSquared() < 1e-6f) { lightToolsLabel.Text = "The surface has no usable normal."; return; }
            nw.Normalize();

            var inv = Quaternion.Invert(ori);
            var pm = inv.Multiply(pw - ent.Position) / scale;
            var nm = Vector3.Normalize(inv.Multiply(nw));
            if (Vector3.Dot(nm, l.Position - pm) < 0) nm = -nm; //the lit side is the one the lamp is on
            float offset = Vector3.Dot(l.Position - pm, nm) + 0.05f;

            l.CullingPlaneNormal = nm;
            l.CullingPlaneOffset = offset;
            l.Flags |= Renderer.LightFlagUseCullPlane;
            LightToolsEdited(l);
        }

        private void LightToolsClearPlane()
        {
            var l = lightToolsActive ? lightToolsItem.DrawableLight : null;
            if (l == null) return;
            l.Flags &= ~Renderer.LightFlagUseCullPlane;
            l.CullingPlaneNormal = Vector3.Zero;
            l.CullingPlaneOffset = 0;
            LightToolsEdited(l);
        }

        private void LightToolsEdited(LightAttributes l)
        {
            l.UpdateRenderable = true;
            var model = LightToolsModelFile();
            if (model != null) lightEditedModels.Add(model);
            SelExtensionPropertyGrid.Refresh();
            lightToolsLabel.Text = DescribeLightPlane(l) + (model != null ? "\nEdited, not saved yet." : "");
            LightToolsRefreshLeaks();
        }

        //the model file the selected light is in
        private GameFile LightToolsModelFile()
        {
            if (!lightToolsActive) return null;
            var arch = lightToolsItem.Archetype ?? lightToolsItem.EntityDef?.Archetype;
            var cache = gameFileCache;
            if ((arch == null) || (cache == null) || !cache.IsInited) return null;
            var def = arch._BaseArchetypeDef;
            uint asset = def.assetName.Hash;
            if (asset == 0) asset = arch.Hash;
            switch (def.assetType)
            {
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT: return cache.GetYft(asset);
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLEDICTIONARY: return cache.GetYdd(def.drawableDictionary.Hash);
                default: return cache.GetYdr(asset) ?? (GameFile)cache.GetYft(asset);
            }
        }

        private void LightToolsSave()
        {
            var model = LightToolsModelFile();
            if (model == null)
            {
                lightToolsLabel.Text = "Can't find the model file of this light.";
                return;
            }
            string path = model.FilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path) || (model.RpfFileEntry?.Path?.Length > 0))
            {
                lightToolsLabel.Text = "The model isn't a file of the project (" + (model.Name ?? "") + "): only the project's own ydr / yft / ydd can be saved.";
                return;
            }
            if (MessageBox.Show(this, "Overwrite " + path + " with the edited model?", "Save model", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try
            {
                byte[] bytes = null;
                if (model is YdrFile) bytes = ((YdrFile)model).Save();
                else if (model is YftFile) bytes = ((YftFile)model).Save();
                else if (model is YddFile) bytes = ((YddFile)model).Save();
                if (bytes == null) { lightToolsLabel.Text = "The model couldn't be built."; return; }
                File.WriteAllBytes(path, bytes);
                lightEditedModels.Remove(model);
                lightToolsLabel.Text = "Saved " + path;
            }
            catch (Exception ex)
            {
                lightToolsLabel.Text = "Save failed: " + ex.Message;
            }
        }
    }
}
