using System;
using System.Collections.Generic;
using System.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    /// <summary>
    /// Mod-shop logic shared by VehicleForm and Studio: resolves a vehicle's kit (carvariations -> carcols -> fragment parts),
    /// pushes the chosen option of every slot into the renderer's draw flags / extra parts, and toggles the stock body.
    /// Moved out of VehicleForm so there is one implementation.
    /// </summary>
    public class VehicleModApplier
    {
        private readonly GameFileCache gfc;
        private readonly Renderer renderer;
        private readonly Action<string> log;
        private readonly Dictionary<uint, DrawableBase> partCache = new Dictionary<uint, DrawableBase>();
        private List<string> hiddenStock = new List<string>();
        private WheelEntry wheel;                                   //chosen mod wheel, null = stock
        private readonly Dictionary<uint, List<DrawableBase>> wheelCache = new Dictionary<uint, List<DrawableBase>>();
        private HashSet<string> filterHidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string filterIsolated;

        public VehicleModApplier(GameFileCache gfc, Renderer renderer, Action<string> log = null)
        {
            this.gfc = gfc;
            this.renderer = renderer;
            this.log = log;
        }

        /// <summary>The resolved kit of the loaded vehicle, or null when nothing is loaded.</summary>
        public VehicleMods Current { get; private set; }

        /// <summary>Names (carcols turnOffBones) of the stock parts the selected options replace.</summary>
        public IReadOnlyList<string> HiddenStockParts { get { return hiddenStock; } }

        /// <summary>False for the picture host: it only needs to know which mod parts sit inside the fragment, not to load the separate .yft files.</summary>
        public bool LoadExternalParts { get; set; } = true;

        /// <summary>How many separate mod .yft files are held for reuse.</summary>
        public int PartCacheCount { get { return partCache.Count; } }

        /// <summary>Builds the mod list of a vehicle without touching the renderer or the vehicle that is on screen (for a load that may still be superseded).</summary>
        public VehicleMods Build(Vehicle vehicle)
        {
            partCache.Clear();                          //parts of the previous car are not needed again
            if ((vehicle == null) || (vehicle.Yft == null)) return null;
            return VehicleMods.Build(vehicle, gfc, LoadExternalParts ? (Func<uint, string, DrawableBase>)LoadPartDrawable : ((h, n) => null));
        }

        /// <summary>Makes a built kit the current one: drops the previous vehicle's renderer state. Call it when the vehicle itself becomes the shown one.</summary>
        public void Install(Vehicle vehicle, VehicleMods mods)
        {
            ClearRendererState();
            Current = mods;
            wheel = null;
            if (wheelCache.Count > 8) wheelCache.Clear();
            filterHidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            filterIsolated = null;
            hiddenStock = new List<string>();
        }

        /// <summary>Drops the previous vehicle's renderer state and builds the mod list for this one. Throws only on unexpected errors.</summary>
        public VehicleMods Load(Vehicle vehicle)
        {
            var mods = Build(vehicle);
            Install(vehicle, mods);
            return mods;
        }

        /// <summary>Chooses an option of a slot; -1 (or an index that doesn't exist) means stock. Call Apply afterwards.</summary>
        public void Select(eVehicleModType type, int optionIndex)
        {
            var slot = Current?.Slots.FirstOrDefault(s => s.Type == type);
            if (slot == null) return;
            slot.Selected = slot.Options.FirstOrDefault(o => !o.IsStock && o.Index == optionIndex);
        }

        /// <summary>
        /// Pushes the selections into the renderer. Every part in the fragment's DrawableArray is hidden, then only the chosen
        /// parts are switched back on (the mod shop shows one option per slot). Parts that live in separate .yft files aren't in
        /// the fragment, so they're handed to the renderer as extras with the bone they bolt onto (from carcols).
        /// </summary>
        public void Apply(Vehicle vehicle)
        {
            var mods = Current;
            if (vehicle == null) return;

            var hidden = new List<string>();
            lock (renderer.RenderSyncRoot)
            {
                var extras = new List<DrawableBase>();
                var infrag = new HashSet<DrawableBase>();
                if (mods != null)
                {
                    foreach (var part in mods.PartsByName.Values)
                    {
                        renderer.SelectionDrawableDrawFlags[part] = false;
                        infrag.Add(part);
                    }
                }

                foreach (var slot in (mods != null ? mods.Slots : new List<VehicleModSlot>()))
                {
                    var opt = slot.Selected;
                    if (opt == null) continue;

                    if (opt.TurnOffBones != null)
                    {
                        foreach (var b in opt.TurnOffBones) if (!hidden.Contains(b)) hidden.Add(b);
                    }
                    if (opt.Drawable == null) continue;

                    if (infrag.Contains(opt.Drawable) && !opt.IsExternal)
                    {
                        renderer.SelectionDrawableDrawFlags[opt.Drawable] = true;
                    }
                    else
                    {
                        extras.Add(opt.Drawable); //external .yft part, drawn alongside the vehicle

                        //Parts bound to a real bone (bumper_f, exhaust_3, ...) are authored around their own origin and need the
                        //car's bone matrix. Parts bound to chassis are already in vehicle space, so no entry is stored.
                        if (opt.NeedsBoneTransform && !string.IsNullOrEmpty(opt.BoneName))
                        {
                            renderer.VehiclePartBones[opt.Drawable] = opt.BoneName;
                        }
                        else
                        {
                            renderer.VehiclePartBones.Remove(opt.Drawable);
                        }
                    }
                }

                bool wheelsReplaced = AttachWheels(vehicle, extras);

                renderer.VehicleWheelParts.Clear();
                foreach (var p in VehicleParts.List(vehicle))
                {
                    if (!p.IsWheel) continue;
                    if (p.Drawable1 != null) renderer.VehicleWheelParts.Add(p.Drawable1);
                    if (p.Drawable2 != null) renderer.VehicleWheelParts.Add(p.Drawable2);
                }
                foreach (var d in renderer.VehicleAbsoluteParts) renderer.VehicleWheelParts.Add(d); //fitted mod wheels

                var key = (uint)(vehicle?.NameHash ?? 0);
                if (extras.Count > 0) renderer.VehicleExtraParts[key] = extras;
                else renderer.VehicleExtraParts.Remove(key);

                ApplyPartFilter(vehicle, hidden, wheelsReplaced, extras, mods);
            }
            hiddenStock = hidden;
        }

        /// <summary>Chooses a mod wheel (type, position within the type); a negative type or index means the stock wheels. Call Apply afterwards.</summary>
        public void SelectWheel(int type, int index)
        {
            wheel = null;
            if (type < 0 || index < 0) return;
            var table = gfc?.VehicleGlobalColors?.Wheels;
            if (table == null || type >= table.Length || table[type] == null || index >= table[type].Length) return;
            var w = table[type][index];
            if (w == null) return;
            wheel = new WheelEntry { Type = type, Index = index, ModelHash = w.wheelName, Name = JenkIndex.TryGetString(w.wheelName), Label = w.modShopLabel, RimRadius = w.rimRadius, Rear = w.rear };
        }

        /// <summary>
        /// Which stock parts the user hid, and the one part to show alone (null = none). The stock parts that chosen mods take off, and the stock
        /// wheels when a mod wheel is fitted, are hidden on top of this. Call Apply afterwards.
        /// </summary>
        public void SetPartFilter(IEnumerable<string> hiddenParts, string isolated)
        {
            filterHidden = new HashSet<string>(hiddenParts ?? new string[0], StringComparer.OrdinalIgnoreCase);
            filterIsolated = string.IsNullOrEmpty(isolated) ? null : isolated;
        }

        /// <summary>
        /// Fits the chosen wheel on every wheel bone of the car. Each wheel needs its own drawable (a part's bone matrix is stored with
        /// the part), so the model is loaded once per wheel. Returns true when mod wheels are going to be drawn, i.e. the stock ones go.
        /// </summary>
        private bool AttachWheels(Vehicle vehicle, List<DrawableBase> extras)
        {
            if (wheel == null) return false;
            var bones = VehicleParts.List(vehicle).Where(p => p.IsWheel).ToList();
            if (bones.Count == 0) return false;
            var drawables = GetWheelDrawables((uint)wheel.ModelHash, bones.Count);
            if (drawables == null || drawables.Count < bones.Count) return false;
            //the mod wheel is made to the size of the stock one on the same bone (a car's wheels aren't all the same size)
            float anyStock = bones.Select(b => WheelRadius(b.Drawable1)).FirstOrDefault(r => r > 0);
            for (int i = 0; i < bones.Count; i++)
            {
                var d = drawables[i];
                float stock = WheelRadius(bones[i].Drawable1);
                if (stock <= 0) stock = anyStock;
                float mod = WheelRadius(d);
                renderer.VehiclePartScales[d] = (stock > 0 && mod > 0) ? Math.Max(0.5f, Math.Min(2.0f, stock / mod)) : 1.0f;
                renderer.SelectionDrawableDrawFlags[d] = true;
                renderer.VehiclePartBones[d] = bones[i].Name;
                renderer.VehicleAbsoluteParts.Add(d);
                extras.Add(d);
            }
            return true;
        }

        /// <summary>Outer radius of a wheel model: the wheel axle is X, so the diameter is the extent in Y and Z. 0 when the drawable has no geometry.</summary>
        public static float WheelRadius(DrawableBase d)
        {
            if (d == null || d.AllModels == null || d.AllModels.Length == 0) return 0f;
            var size = d.BoundingBoxMax - d.BoundingBoxMin;
            return (size.Y + size.Z) * 0.25f;
        }

        private List<DrawableBase> GetWheelDrawables(uint hash, int count)
        {
            List<DrawableBase> list;
            if (!wheelCache.TryGetValue(hash, out list)) { list = new List<DrawableBase>(); wheelCache[hash] = list; }
            if (list.Count >= count) return list;
            try
            {
                var entry = gfc.GetYdrEntry(hash);
                if (entry == null) { if (log != null) log("Wheel model not found: " + hash); return null; }
                while (list.Count < count)
                {
                    var data = entry.File.ExtractFile(entry);
                    var ydr = RpfFile.GetFile<YdrFile>(entry, data);
                    if (ydr?.Drawable == null) return null;
                    list.Add(ydr.Drawable);
                }
                return list;
            }
            catch (Exception ex)
            {
                if (log != null) log("Wheel load failed: " + ex.Message);
                return null;
            }
        }

        /// <summary>Switches the stock fragment parts on and off: the user's hidden / isolated parts, parts taken off by mods, replaced wheels.</summary>
        private void ApplyPartFilter(Vehicle vehicle, List<string> modHidden, bool wheelsReplaced, List<DrawableBase> extras, VehicleMods mods)
        {
            var parts = VehicleParts.List(vehicle);
            bool isolate = filterIsolated != null;
            if (isolate)
            {
                //the isolated part is shown alone: no bolt-on parts either (done first: the mod parts list can name fragment children too)
                foreach (var d in extras) renderer.SelectionDrawableDrawFlags[d] = false;
                if (mods != null) foreach (var d in mods.PartsByName.Values) renderer.SelectionDrawableDrawFlags[d] = false;
            }
            foreach (var p in parts)
            {
                bool show;
                if (isolate) show = string.Equals(p.Name, filterIsolated, StringComparison.OrdinalIgnoreCase);
                else show = !filterHidden.Contains(p.Name) && !modHidden.Contains(p.Name, StringComparer.OrdinalIgnoreCase) && !(wheelsReplaced && p.IsWheel);
                renderer.SelectionDrawableDrawFlags[p.Drawable1] = show;
                if (p.Drawable2 != null) renderer.SelectionDrawableDrawFlags[p.Drawable2] = show;
            }
        }

        /// <summary>Puts every slot back to stock and applies it.</summary>
        public void Reset(Vehicle vehicle)
        {
            if (Current == null) return;
            foreach (var slot in Current.Slots) slot.Selected = null;
            Apply(vehicle);
        }

        /// <summary>Re-links every option to its part after the fragment was reloaded, then applies.</summary>
        public void Relink(Vehicle vehicle)
        {
            if (Current == null) return;
            Current.RelinkParts(vehicle);
            Apply(vehicle);
        }

        public bool IsStockBodyHidden(Vehicle vehicle)
        {
            return (vehicle != null) &&
                   (renderer.VehicleHiddenGeometries.Count > 0) &&
                   (renderer.VehicleHiddenGeometriesOwner == (uint)vehicle.NameHash);
        }

        /// <summary>
        /// Shows or hides the car's whole body shell under the selected mod parts. The stock body can't be hidden piecewise:
        /// a vehicle's body is one merged drawable whose geometries all span the entire car, so hiding is all-or-nothing.
        /// </summary>
        public void SetHideStock(bool hide, Vehicle vehicle)
        {
            var drawable = vehicle?.Yft?.Fragment?.Drawable;
            lock (renderer.RenderSyncRoot)
            {
                renderer.VehicleHiddenGeometries.Clear();
                renderer.VehicleHiddenGeometriesOwner = 0;
                if (!hide || (drawable == null)) return;

                if (drawable.AllModels != null)
                {
                    foreach (var model in drawable.AllModels)
                    {
                        if (model?.Geometries == null) continue;
                        foreach (var geom in model.Geometries)
                        {
                            if (geom != null) renderer.VehicleHiddenGeometries.Add(geom);
                        }
                    }
                }
                renderer.VehicleHiddenGeometriesOwner = (uint)vehicle.NameHash;
            }
        }

        /// <summary>Forgets cached part drawables (call when the game cache is reloaded).</summary>
        public void Clear()
        {
            partCache.Clear();
            wheelCache.Clear();
            Current = null;
            hiddenStock = new List<string>();
        }

        private void ClearRendererState()
        {
            lock (renderer.RenderSyncRoot)
            {
                renderer.VehicleExtraParts.Clear();
                renderer.VehiclePartBones.Clear(); //bone attachments are per vehicle
                renderer.VehicleAbsoluteParts.Clear();
                renderer.VehicleWheelParts.Clear();
                renderer.VehiclePartScales.Clear();
                renderer.SelectionDrawableDrawFlags.Clear();
                renderer.VehicleHiddenGeometries.Clear(); //the hidden-geometry set is per vehicle too
                renderer.VehicleHiddenGeometriesOwner = 0;
            }
        }

        /// <summary>
        /// Loads a vehicle mod part from the game's yft index. Base-game cars store each part as a separate .yft named like the
        /// carcols modelName. The file is read directly rather than through GameFileCache.GetYft, which queues it for the loader
        /// (one request at a time, dropping old ones), so resolving 60+ parts that way mostly timed out.
        /// </summary>
        private DrawableBase LoadPartDrawable(uint hash, string name)
        {
            DrawableBase cached;
            if (partCache.TryGetValue(hash, out cached)) return cached;

            try
            {
                var entry = gfc.GetYftEntry(hash);
                if ((entry == null) && !string.IsNullOrEmpty(name))
                {
                    entry = gfc.GetYftEntry(JenkHash.GenHash(name)); //fall back to hashing the resolved name, in case casing differs
                }
                if (entry == null) return null;

                var data = entry.File.ExtractFile(entry);
                if (data == null) return null;

                var yft = RpfFile.GetFile<YftFile>(entry, data);
                var drawable = yft?.Fragment?.Drawable;
                if (drawable != null) partCache[hash] = drawable;
                return drawable;
            }
            catch (Exception ex)
            {
                if (log != null) log("Mod part load failed (" + name + "): " + ex.Message);
                return null;
            }
        }
    }
}
