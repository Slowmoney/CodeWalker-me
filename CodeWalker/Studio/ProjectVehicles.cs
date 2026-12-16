using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;

namespace CodeWalker.Studio
{
    /// <summary>Which of the project's .yft files are vehicles, by model name (a pack opened in Project form).</summary>
    public static class ProjectVehicles
    {
        /// <summary>
        /// One model name per vehicle: "car.yft" and "car_hi.yft" are both "car". A file that is already loaded and has no
        /// chassis bone is a part or a prop, not a vehicle, and is left out; one that is not loaded yet (streamed on demand) is kept.
        /// </summary>
        public static IEnumerable<string> Names(IEnumerable<YftFile> files)
        {
            if (files == null) yield break;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                if (f == null) continue;
                var file = f.Name ?? f.RpfFileEntry?.Name ?? Path.GetFileName(f.FilePath ?? "");
                var stem = Path.GetFileNameWithoutExtension(file ?? "");
                if (string.IsNullOrEmpty(stem)) continue;
                stem = stem.ToLowerInvariant();
                if (stem.EndsWith("_hi")) stem = stem.Substring(0, stem.Length - 3);
                if (stem.Length == 0 || !LooksLikeVehicle(f)) continue;
                if (seen.Add(stem)) yield return stem;
            }
        }

        private static bool LooksLikeVehicle(YftFile f)
        {
            if (!f.Loaded) return true;                       //unknown until it is read
            var bones = f.Fragment?.Drawable?.Skeleton?.Bones?.Items;
            if (bones == null) return false;
            return bones.Any(b => string.Equals(b?.Name, "chassis", StringComparison.OrdinalIgnoreCase));
        }
    }
}
