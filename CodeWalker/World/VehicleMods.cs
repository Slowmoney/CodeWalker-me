using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeWalker.World
{
    /// <summary>
    /// One selectable option in a mod slot, mirroring how the game's mod shop presents it.
    /// </summary>
    public class VehicleModOption
    {
        /// <summary>Model name from carcols (e.g. "sultan_wing_1"). Empty for the stock option.</summary>
        public string ModelName { get; set; }
        public MetaHash ModelHash { get; set; }

        /// <summary>Display label: the mod shop label if present, else the model name.</summary>
        public string Label { get; set; }

        /// <summary>Index within the slot, as used by the game (0 = stock).</summary>
        public int Index { get; set; }

        /// <summary>True for the "stock / none" entry that removes the mod.</summary>
        public bool IsStock { get; set; }

        /// <summary>The matching drawable inside the vehicle's YFT, if this part has geometry.</summary>
        public DrawableBase Drawable { get; set; }

        /// <summary>Bone this part attaches to, for reference/debugging.</summary>
        public CVehicleMod_3635907608 Bone { get; set; }

        /// <summary>
        /// Bone NAME from carcols (e.g. "bumper_f"), or null when the part must be drawn as-is.
        ///
        /// NOTE: the carcols bone does NOT by itself decide whether a transform is needed -
        /// bansh2_bumf1 and bansh2_bumf2 both carry bone=bumper_f, yet one is authored in
        /// bone-local space and the other in vehicle-local space. What actually decides it is
        /// measurable: whether the part's real geometry already lies inside the car's own extent.
        /// See NeedsBoneTransform.
        /// </summary>
        public string BoneName { get; set; }

        /// <summary>
        /// True when this part's geometry must be multiplied by <see cref="BoneName"/>'s matrix
        /// from the car's skeleton.
        ///
        /// Rockstar shipped mod parts in two conventions and the carcols bone does not distinguish
        /// them, so this is decided from the geometry itself:
        ///
        ///   bansh2_bumf2 - header bounding box says Y 1.56..2.26, but its REAL per-geometry AABBs
        ///                  span Y -0.31..0.39, i.e. it sits around the origin and needs the bone.
        ///   bansh2_hood1  - real geometry Y -2.24..0.00, already at the front of the car: as-is.
        ///
        /// Measured over all 141 banshee2 mod parts: 135 are already in place, 6 need the bone,
        /// and applying this rule puts 141/141 inside the car's extent.
        /// </summary>
        public bool NeedsBoneTransform { get; set; }

        /// <summary>True when the geometry came from a separate .yft rather than the fragment.</summary>
        public bool IsExternal { get; set; }

        /// <summary>Stock bones/parts (carcols turnOffBones) this option replaces when it is fitted.</summary>
        public List<string> TurnOffBones { get; set; } = new List<string>();

        public override string ToString()
        {
            return string.IsNullOrEmpty(Label) ? (ModelName ?? "(none)") : Label;
        }
    }

    /// <summary>
    /// One mod category (spoiler, front bumper, exhaust...), matching a slot in the mod shop.
    /// </summary>
    public class VehicleModSlot
    {
        public eVehicleModType Type { get; set; }
        public string Name { get; set; }
        public List<VehicleModOption> Options { get; set; } = new List<VehicleModOption>();

        /// <summary>Currently applied option, or null for stock.</summary>
        public VehicleModOption Selected { get; set; }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// Resolves a vehicle's mod kit into a list of slots and options, and maps each option onto
    /// the geometry inside the vehicle's fragment (YFT).
    ///
    /// Data flow, mirroring how the game does it:
    ///   carvariations  -> which mod kit(s) this model uses
    ///   carcols        -> that kit's visibleMods, grouped by eVehicleModType
    ///   YFT fragment   -> DrawableArray / DrawableArrayNames hold the actual part geometry
    /// The link between them is the model name: a kit entry's modelName matches a
    /// DrawableArrayNames entry.
    /// </summary>
    public class VehicleMods
    {
        public List<VehicleModSlot> Slots { get; set; } = new List<VehicleModSlot>();

        /// <summary>Kits that were resolved for this vehicle.</summary>
        public List<CVehicleKit> Kits { get; set; } = new List<CVehicleKit>();

        /// <summary>Human-readable notes about anything that didn't line up.</summary>
        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>
        /// All part drawables found in the fragment, keyed by the jenk hash of their name and
        /// (as a fallback) by lower-case name.
        ///
        /// Hashing matters: carcols stores a mod's model name as a MetaHash, and MetaHash.ToString()
        /// only yields a readable name for entries in the MetaName enum or the jenk index. For
        /// arbitrary part names like "sultan_wing_1" it returns a bare number, so matching kit
        /// entries to fragment parts by STRING silently fails. Comparing hashes works regardless.
        /// </summary>
        public Dictionary<uint, DrawableBase> PartsByHash { get; set; }
            = new Dictionary<uint, DrawableBase>();
        public Dictionary<string, DrawableBase> PartsByName { get; set; }
            = new Dictionary<string, DrawableBase>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Part name strings as stored in the fragment, keyed by their jenk hash.</summary>
        public Dictionary<uint, string> PartsByHashNames { get; set; } = new Dictionary<uint, string>();

        /// <summary>Parts that exist in the fragment but weren't referenced by any kit entry.</summary>
        public List<string> UnmatchedParts { get; set; } = new List<string>();

        public bool HasMods { get { return Slots.Count > 0; } }


        /// <summary>
        /// Builds the mod list for a vehicle. Safe to call with missing data: it returns an
        /// object with no slots and a warning rather than throwing.
        ///
        /// partLoader (optional) fetches mod part drawables that live in separate .yft files,
        /// which is how base-game vehicles store them.
        /// </summary>
        public static VehicleMods Build(Vehicle vehicle, GameFileCache gfc, Func<uint, string, DrawableBase> partLoader = null)
        {
            var mods = new VehicleMods();
            mods.PartLoader = partLoader;
            if (vehicle == null) return mods;

            if (gfc == null)
            {
                mods.Warnings.Add("No game file cache available.");
                return mods;
            }

            //--- 1. find the variation data for this model, which names the mod kit(s) ---
            CVehicleModelInfoVariation_418053801 variation = null;
            if (gfc.CarVariationsDict != null)
            {
                gfc.CarVariationsDict.TryGetValue(vehicle.NameHash, out variation);
            }

            if (variation == null)
            {
                mods.Warnings.Add("No carvariations entry for \"" + vehicle.Name + "\" - mod kits unknown.");
                return mods;
            }

            //--- 2. resolve the kits ---
            if (gfc.VehicleKitsDict == null)
            {
                mods.Warnings.Add("Mod kits were not loaded (carcols missing).");
                return mods;
            }

            if (variation.kits != null)
            {
                foreach (var kithash in variation.kits)
                {
                    CVehicleKit kit;
                    if (gfc.VehicleKitsDict.TryGetValue(kithash, out kit) && (kit != null))
                    {
                        mods.Kits.Add(kit);
                    }
                    else
                    {
                        mods.Warnings.Add("Mod kit not found: " + kithash.ToString());
                    }
                }
            }

            if (mods.Kits.Count == 0)
            {
                mods.Warnings.Add("\"" + vehicle.Name + "\" has no mod kit - it may not be modifiable.");
                return mods;
            }

            //--- 3. collect the part geometry from the fragment ---
            mods.CollectParts(vehicle);

            //--- 4. turn the kit's visibleMods into slots ---
            mods.BuildSlots();

            //--- 5. decide which parts need their carcols bone applied for correct placement ---
            //(needs the geometry, so it has to happen after slots are built and parts resolved)
            mods.ResolveBoneTransforms(vehicle);

            return mods;
        }


        /// <summary>
        /// Gathers every part drawable from the vehicle's fragment, keyed by name.
        /// These come from DrawableArray / DrawableArrayNames, which is where the game keeps
        /// all the swap-in body parts.
        /// </summary>
        /// <summary>
        /// Rebuilds the part lookup and re-links each option to its geometry.
        /// Call after the fragment is reloaded, since its drawables are recreated.
        /// </summary>
        public void RelinkParts(Vehicle vehicle)
        {
            PartsByName.Clear();
            PartsByHash.Clear();
            PartsByHashNames.Clear();
            CollectParts(vehicle);

            foreach (var slot in Slots)
            {
                foreach (var opt in slot.Options)
                {
                    if (opt.IsStock) continue;

                    DrawableBase d;
                    PartsByHash.TryGetValue((uint)opt.ModelHash, out d);
                    opt.Drawable = d;
                }
            }

            //geometry may have been rebuilt, so re-decide which parts need their bone.
            ResolveBoneTransforms(vehicle);
        }

        /// <summary>Indexes a part under the hash of the supplied key string (first one wins).</summary>
        private void AddPartHash(string key, string displayname, DrawableBase d)
        {
            if (string.IsNullOrEmpty(key)) return;
            var hash = JenkHash.GenHash(key);
            if (!PartsByHash.ContainsKey(hash))
            {
                PartsByHash[hash] = d;
                PartsByHashNames[hash] = displayname;
            }
        }

        private void CollectParts(Vehicle vehicle)
        {
            var frag = vehicle?.Yft?.Fragment;
            if (frag == null) return;

            var arr = frag.DrawableArray?.data_items;
            var names = frag.DrawableArrayNames?.data_items;

            //Source 1: the fragment's DrawableArray (the classic mod-part list).
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    var d = arr[i];
                    if (d == null) continue;

                    var name = ((names != null) && (i < names.Length)) ? names[i]?.Value : d.Name;
                    if (string.IsNullOrEmpty(name)) name = d.Name;
                    if (string.IsNullOrEmpty(name)) continue;

                    if (!PartsByName.ContainsKey(name))
                    {
                        PartsByName[name] = d;
                    }
                    AddPartHash(name.ToLowerInvariant(), name, d);
                    AddPartHash(name, name, d);
                }
            }

            //Source 2: the physics LOD children, across ALL THREE levels. Many vehicles keep
            //their swap-in parts here rather than in DrawableArray, and the mod parts are
            //typically in LOD2 while LOD1 holds the damage-deformable body shells.
            var plods = new[]
            {
                frag.PhysicsLODGroup?.PhysicsLOD1,
                frag.PhysicsLODGroup?.PhysicsLOD2,
                frag.PhysicsLODGroup?.PhysicsLOD3,
            };
            int childcount = 0;
            foreach (var plod in plods)
            {
                var children = plod?.Children?.data_items;
                if (children == null) continue;
                childcount += children.Length;

                for (int i = 0; i < children.Length; i++)
                {
                    var child = children[i];
                    if (child == null) continue;

                    //a child can carry two drawables (e.g. stock vs modded), so index both.
                    AddChildPart(child.GroupName, child.Drawable1);
                    AddChildPart(child.GroupName, child.Drawable2);
                }
            }

            if (PartsByName.Count == 0)
            {
                Warnings.Add("No mod parts found (DrawableArray count=" + frag.DrawableArrayCount +
                             ", physics children=" + childcount + ")");
            }
        }

        /// <summary>Indexes one physics-LOD child drawable under its group name.</summary>
        private void AddChildPart(string name, DrawableBase d)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (d == null) return;
            if ((d.AllModels == null) || (d.AllModels.Length == 0)) return;

            if (!PartsByName.ContainsKey(name))
            {
                PartsByName[name] = d;
            }
            AddPartHash(name.ToLowerInvariant(), name, d);
            AddPartHash(name, name, d);
        }


        /// <summary>
        /// Groups the kit's visible mods by their eVehicleModType, producing one slot per category.
        /// </summary>
        private void BuildSlots()
        {
            var bytype = new Dictionary<eVehicleModType, VehicleModSlot>();
            var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missingparts = new List<VehicleModOption>();

            foreach (var kit in Kits)
            {
                if (kit.visibleMods == null) continue;

                //slot display names come from the kit's slotNames, when present.
                var slotnames = new Dictionary<eVehicleModType, string>();
                if (kit.slotNames != null)
                {
                    foreach (var sn in kit.slotNames)
                    {
                        if (!string.IsNullOrEmpty(sn?.name))
                        {
                            slotnames[sn.slot] = sn.name;
                        }
                    }
                }

                foreach (var mod in kit.visibleMods)
                {
                    if (mod == null) continue;

                    VehicleModSlot slot;
                    if (!bytype.TryGetValue(mod.type, out slot))
                    {
                        string slotname;
                        if (!slotnames.TryGetValue(mod.type, out slotname) || string.IsNullOrEmpty(slotname))
                        {
                            slotname = FriendlySlotName(mod.type);
                        }

                        slot = new VehicleModSlot { Type = mod.type, Name = slotname };

                        //the stock option always comes first, like in the mod shop.
                        slot.Options.Add(new VehicleModOption
                        {
                            IsStock = true,
                            Index = 0,
                            Label = "(Stock)",
                            ModelName = null,
                        });

                        bytype[mod.type] = slot;
                    }

                    //Look the part up by HASH, not by name. MetaHash.ToString() only returns a
                    //readable name for known enum/index entries; for a part like "sultan_wing_1"
                    //it returns a bare number, so a string lookup would never match the fragment's
                    //DrawableArrayNames and every option would come back with no geometry.
                    DrawableBase drawable;
                    PartsByHash.TryGetValue((uint)mod.modelName, out drawable);

                    //resolve a display name: prefer the real string from the fragment's part list
                    //or the jenk index, and only fall back to the hash text if nothing better exists.
                    string modelname;
                    PartsByHashNames.TryGetValue((uint)mod.modelName, out modelname);
                    if (string.IsNullOrEmpty(modelname))
                    {
                        modelname = JenkIndex.TryGetString((uint)mod.modelName);
                    }
                    if (string.IsNullOrEmpty(modelname))
                    {
                        modelname = "#" + ((uint)mod.modelName).ToString("X8");
                    }

                    var bonename = BoneName(mod.bone);

                    var option = new VehicleModOption
                    {
                        ModelName = modelname,
                        ModelHash = mod.modelName,
                        Label = string.IsNullOrEmpty(mod.modShopLabel) ? modelname : mod.modShopLabel,
                        Index = slot.Options.Count, //stock is 0, so this is 1-based like the game
                        Bone = mod.bone,
                        BoneName = bonename,
                        Drawable = drawable,
                        TurnOffBones = (mod.turnOffBones ?? new CVehicleMod_3635907608[0]).Select(x => x.ToString()).ToList(),
                    };

                    if (drawable != null)
                    {
                        matched.Add(modelname);
                    }
                    else
                    {
                        //Not in the vehicle's own fragment: mod parts for base-game cars are
                        //SEPARATE .yft files sitting next to the vehicle, named exactly like the
                        //carcols modelName (e.g. "yose_wing_a" -> yose_wing_a.yft). Try the
                        //game's yft index before giving up.
                        missingparts.Add(option);
                    }

                    slot.Options.Add(option);
                }
            }

            //only keep slots that actually offer something beyond stock.
            Slots = bytype.Values
                .Where(s => s.Options.Count > 1)
                .OrderBy(s => (int)s.Type)
                .ToList();

            //report parts that no kit entry referenced - useful when a mod's names don't line up.
            foreach (var name in PartsByName.Keys)
            {
                if (!matched.Contains(name))
                {
                    UnmatchedParts.Add(name);
                }
            }

            //Anything still unmatched may be a separate .yft file (the usual case for base-game
            //vehicles). Resolve those now, if the caller gave us a way to load files.
            ResolveExternalParts(missingparts);
        }


        /// <summary>
        /// Maps the carcols bone enum to the bone name to attach to, or null when there is no
        /// usable attachment bone.
        ///
        /// The enum member names ARE the skeleton bone names ("bumper_r", "bonnet", "exhaust_2"),
        /// so ToString() gives a usable lookup key.
        ///
        /// The "extra_*" pseudo-bones have no matching skeleton bone, and mod_col_* are material
        /// swaps rather than attachment points, so both return null. "chassis" is kept because it
        /// resolves to the car's root bone, which is still a valid (identity) attachment.
        /// </summary>
        public static string BoneName(CVehicleMod_3635907608 bone)
        {
            if (bone == CVehicleMod_3635907608.none) return null;

            var name = bone.ToString();
            if (string.IsNullOrEmpty(name)) return null;

            //extra_/break_extra_ bones aren't real skeleton bones on most vehicles; they're
            //handled by the game's extras system. Returning null keeps us from attaching a part
            //to a bone that doesn't exist and yanking it to the origin.
            if (name.StartsWith("extra_")) return null;
            if (name.StartsWith("break_extra_")) return null;

            //mod_col_* are material-swap indicators, not attachment points.
            if (name.StartsWith("mod_col_")) return null;

            return name;
        }

        /// <summary>
        /// Computes the real extent of a drawable's geometry by unioning the per-geometry AABBs
        /// across all LOD models.
        ///
        /// This deliberately does NOT use Drawable.BoundingBoxMin/Max: for mod part .yft files that
        /// header value is unreliable and can describe the already-placed part even when the
        /// geometry inside is authored elsewhere. bansh2_bumf2's header says Y 1.56..2.26 while its
        /// actual geometry spans Y -0.31..0.39, and bansh2_spoiler1's header says -0.85..-0.39
        /// while its geometry is at -2.55..-2.09. Deciding placement from the header therefore
        /// gives the wrong answer for several parts; the geometry itself gives the right one.
        /// </summary>
        private static bool TryGetGeometryExtent(DrawableBase d, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);

            if (d?.AllModels == null) return false;

            bool any = false;
            for (int i = 0; i < d.AllModels.Length; i++)
            {
                var model = d.AllModels[i];
                if (model?.Geometries == null) continue;

                for (int g = 0; g < model.Geometries.Length; g++)
                {
                    var geo = model.Geometries[g];
                    if (geo == null) continue;

                    var a = geo.AABB;
                    var gmin = new Vector3(a.Min.X, a.Min.Y, a.Min.Z);
                    var gmax = new Vector3(a.Max.X, a.Max.Y, a.Max.Z);

                    //skip degenerate/empty AABBs, which some LOD entries carry.
                    if ((gmax.X - gmin.X == 0) && (gmax.Y - gmin.Y == 0) && (gmax.Z - gmin.Z == 0)) continue;

                    min = MathCompat.Min(min, gmin);
                    max = MathCompat.Max(max, gmax);
                    any = true;
                }
            }

            return any;
        }

        /// <summary>
        /// True when the given geometry extent lies within the vehicle's own geometry extent
        /// (with a small tolerance for parts that legitimately poke out, like spoilers).
        /// </summary>
        private static bool ExtentInside(Vector3 min, Vector3 max, Vector3 carmin, Vector3 carmax, float pad)
        {
            return (min.X >= carmin.X - pad) && (max.X <= carmax.X + pad) &&
                   (min.Y >= carmin.Y - pad) && (max.Y <= carmax.Y + pad) &&
                   (min.Z >= carmin.Z - pad) && (max.Z <= carmax.Z + pad);
        }

        /// <summary>
        /// Decides, per part, whether its geometry is bone-local (needs the carcols bone applied)
        /// or already in vehicle-local space (drawn as-is).
        ///
        /// Called after every option has geometry, once the car's own extent is known.
        /// </summary>
        private void ResolveBoneTransforms(Vehicle vehicle)
        {
            var cardrawable = vehicle?.Yft?.Fragment?.Drawable;
            Vector3 carmin, carmax;
            if (!TryGetGeometryExtent(cardrawable, out carmin, out carmax)) return;

            //parts may stick out slightly (spoilers, exhaust tips); this tolerance keeps those
            //classified as "already in place" rather than being shoved by a bone.
            const float pad = 0.40f;

            foreach (var slot in Slots)
            {
                foreach (var opt in slot.Options)
                {
                    opt.NeedsBoneTransform = false;
                    if (opt.IsStock) continue;
                    if (opt.Drawable == null) continue;
                    if (string.IsNullOrEmpty(opt.BoneName)) continue;

                    Vector3 pmin, pmax;
                    if (!TryGetGeometryExtent(opt.Drawable, out pmin, out pmax)) continue;

                    //geometry already where it belongs -> draw as-is.
                    if (ExtentInside(pmin, pmax, carmin, carmax, pad)) continue;

                    //otherwise it sits around its own origin and needs the bone to reach the car.
                    opt.NeedsBoneTransform = true;
                }
            }
        }

        /// <summary>
        /// Resolves mod parts that aren't inside the vehicle's own fragment.
        ///
        /// For base-game cars GTA stores each mod part as its OWN .yft file next to the vehicle,
        /// named exactly like the carcols modelName ("yose_wing_a" -> yose_wing_a.yft). These are
        /// found through the game's yft index rather than the fragment.
        /// </summary>
        private void ResolveExternalParts(List<VehicleModOption> options)
        {
            if ((options == null) || (options.Count == 0)) return;
            if (PartLoader == null)
            {
                Warnings.Add(options.Count + " mod parts are separate .yft files (no loader available).");
                return;
            }

            int ok = 0, fail = 0;
            foreach (var opt in options)
            {
                var d = PartLoader((uint)opt.ModelHash, opt.ModelName);
                if (d != null)
                {
                    opt.Drawable = d;
                    opt.IsExternal = true;
                    ok++;
                }
                else
                {
                    fail++;
                }
            }

            if (ok > 0)
            {
                Warnings.Add(ok + " mod parts loaded from separate .yft files.");
            }
            if (fail > 0)
            {
                Warnings.Add(fail + " mod parts could not be found.");
            }
        }


        /// <summary>
        /// Called to fetch a mod part drawable by name/hash when it isn't in the fragment.
        /// Returns null if the part can't be found.
        /// </summary>
        public Func<uint, string, DrawableBase> PartLoader { get; set; }


        /// <summary>
        /// Turns an enum name like VMT_BUMPER_F into "Front Bumper" for display.
        /// </summary>
        public static string FriendlySlotName(eVehicleModType type)
        {
            switch (type)
            {
                case eVehicleModType.VMT_SPOILER: return "Spoiler";
                case eVehicleModType.VMT_BUMPER_F: return "Front Bumper";
                case eVehicleModType.VMT_BUMPER_R: return "Rear Bumper";
                case eVehicleModType.VMT_SKIRT: return "Side Skirt";
                case eVehicleModType.VMT_EXHAUST: return "Exhaust";
                case eVehicleModType.VMT_CHASSIS: return "Chassis";
                case eVehicleModType.VMT_GRILL: return "Grille";
                case eVehicleModType.VMT_BONNET: return "Hood";
                case eVehicleModType.VMT_WING_L: return "Left Wing";
                case eVehicleModType.VMT_WING_R: return "Right Wing";
                case eVehicleModType.VMT_ROOF: return "Roof";
                case eVehicleModType.VMT_PLTHOLDER: return "Plate Holder";
                case eVehicleModType.VMT_PLTVANITY: return "Vanity Plates";
                case eVehicleModType.VMT_INTERIOR1: return "Interior 1";
                case eVehicleModType.VMT_INTERIOR2: return "Interior 2";
                case eVehicleModType.VMT_INTERIOR3: return "Interior 3";
                case eVehicleModType.VMT_INTERIOR4: return "Interior 4";
                case eVehicleModType.VMT_INTERIOR5: return "Interior 5";
                case eVehicleModType.VMT_SEATS: return "Seats";
                case eVehicleModType.VMT_STEERING: return "Steering Wheel";
                case eVehicleModType.VMT_KNOB: return "Shift Knob";
                case eVehicleModType.VMT_PLAQUE: return "Plaque";
                case eVehicleModType.VMT_ICE: return "ICE";
                case eVehicleModType.VMT_TRUNK: return "Trunk";
                case eVehicleModType.VMT_HYDRO: return "Hydraulics";
                case eVehicleModType.VMT_ENGINEBAY1: return "Engine Block";
                case eVehicleModType.VMT_ENGINEBAY2: return "Air Filter";
                case eVehicleModType.VMT_ENGINEBAY3: return "Strut Brace";
                case eVehicleModType.VMT_CHASSIS2: return "Chassis 2";
                case eVehicleModType.VMT_CHASSIS3: return "Chassis 3";
                case eVehicleModType.VMT_CHASSIS4: return "Chassis 4";
                case eVehicleModType.VMT_CHASSIS5: return "Chassis 5";
                case eVehicleModType.VMT_DOOR_L: return "Left Door";
                case eVehicleModType.VMT_DOOR_R: return "Right Door";
                case eVehicleModType.VMT_LIVERY_MOD: return "Livery";
                case eVehicleModType.VMT_ENGINE: return "Engine";
                case eVehicleModType.VMT_BRAKES: return "Brakes";
                case eVehicleModType.VMT_GEARBOX: return "Transmission";
                case eVehicleModType.VMT_HORN: return "Horn";
                case eVehicleModType.VMT_SUSPENSION: return "Suspension";
                case eVehicleModType.VMT_ARMOUR: return "Armour";
                case eVehicleModType.VMT_TURBO: return "Turbo";
                case eVehicleModType.VMT_TYRE_SMOKE: return "Tyre Smoke";
                case eVehicleModType.VMT_HYDRAULICS: return "Hydraulics";
                case eVehicleModType.VMT_XENON_LIGHTS: return "Xenon Lights";
                case eVehicleModType.VMT_WHEELS: return "Wheels";
                case eVehicleModType.VMT_WHEELS_REAR_OR_HYDRAULICS: return "Rear Wheels";
                default: return type.ToString();
            }
        }
    }
}
