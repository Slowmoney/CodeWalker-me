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

        /// <summary>Drops the previous vehicle's renderer state and builds the mod list for this one. Throws only on unexpected errors.</summary>
        public VehicleMods Load(Vehicle vehicle)
        {
            ClearRendererState();
            Current = null;
            hiddenStock = new List<string>();
            if ((vehicle == null) || (vehicle.Yft == null)) return null;

            //The loader must be supplied BEFORE Build, because that's when parts are resolved.
            Current = VehicleMods.Build(vehicle, gfc, LoadPartDrawable);
            return Current;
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
            if (mods == null) return;

            var hidden = new List<string>();
            lock (renderer.RenderSyncRoot)
            {
                foreach (var part in mods.PartsByName.Values)
                {
                    renderer.SelectionDrawableDrawFlags[part] = false;
                }

                var infrag = new HashSet<DrawableBase>(mods.PartsByName.Values);
                var extras = new List<DrawableBase>();

                foreach (var slot in mods.Slots)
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

                var key = (uint)(vehicle?.NameHash ?? 0);
                if (extras.Count > 0) renderer.VehicleExtraParts[key] = extras;
                else renderer.VehicleExtraParts.Remove(key);
            }
            hiddenStock = hidden;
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
            Current = null;
            hiddenStock = new List<string>();
        }

        private void ClearRendererState()
        {
            lock (renderer.RenderSyncRoot)
            {
                renderer.VehicleExtraParts.Clear();
                renderer.VehiclePartBones.Clear(); //bone attachments are per vehicle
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
