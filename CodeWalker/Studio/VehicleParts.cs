using System;
using System.Collections.Generic;
using System.Linq;
using CodeWalker.GameFiles;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    /// <summary>One piece of the vehicle's fragment: a child with its own geometry, named after the skeleton bone it hangs on.</summary>
    public class VehiclePartInfo
    {
        public string Name;
        public ushort Tag;
        public FragDrawable Drawable1;
        public FragDrawable Drawable2;
        public bool IsWheel;
        /// <summary>The merged body shell (bumpers, bonnet, doors... are all inside it on most cars) rather than a fragment child.</summary>
        public bool IsBody;
    }

    public static class VehicleParts
    {
        //bone tags of the wheels (the renderer's own list): lf, rf, lm1-3, lr, rm1-3, rr
        private static readonly HashSet<ushort> WheelTags = new HashSet<ushort> { 27922, 26418, 29921, 29922, 29923, 27902, 5857, 5858, 5859, 26398 };

        public const string BodyName = "(body)";

        /// <summary>
        /// What the 3D view does with a stock part the mod kit turns off: parts with their own geometry (wheels...) are hidden in the preview,
        /// the rest is drawn as one body and stays visible even though the game hides it.
        /// </summary>
        public static string StockPartNote(Vehicle vehicle, string partName)
        {
            bool separate = List(vehicle).Any(p => !p.IsBody && string.Equals(p.Name, partName, StringComparison.OrdinalIgnoreCase));
            return separate ? " — в превью скрыта" : " — в превью не скрыта (часть общего кузова)";
        }

        public static bool IsWheelTag(ushort tag) { return WheelTags.Contains(tag); }

        /// <summary>The stock parts of a vehicle in fragment order. Empty for a vehicle that isn't loaded.</summary>
        public static List<VehiclePartInfo> List(Vehicle vehicle)
        {
            var result = new List<VehiclePartInfo>();
            var frag = vehicle?.Yft?.Fragment;
            var kids = frag?.PhysicsLODGroup?.PhysicsLOD1?.Children?.data_items;
            if (kids == null) return result;

            var bones = frag.Drawable?.Skeleton?.Bones?.Items;
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (frag.Drawable != null)
            {
                used.Add(BodyName);
                result.Add(new VehiclePartInfo { Name = BodyName, Tag = 0, Drawable1 = frag.Drawable, IsBody = true });
            }
            foreach (var kid in kids)
            {
                if (kid?.Drawable1 == null) continue;
                ushort tag = kid.BoneTag;
                string name = null;
                if (bones != null)
                {
                    var b = bones.FirstOrDefault(x => x != null && x.Tag == tag);
                    if (b != null) name = b.Name;
                }
                if (string.IsNullOrEmpty(name)) name = "part_" + tag;
                string unique = name; int n = 2;
                while (!used.Add(unique)) unique = name + "_" + (n++);
                result.Add(new VehiclePartInfo { Name = unique, Tag = tag, Drawable1 = kid.Drawable1, Drawable2 = kid.Drawable2, IsWheel = WheelTags.Contains(tag) });
            }
            return result;
        }
    }
}
