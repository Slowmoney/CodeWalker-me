using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeWalker.Project
{
    public sealed class ProjectLightRow
    {
        public YmapEntityDef Entity;
        public Archetype Archetype;
        public DrawableBase Drawable;
        public LightAttributes Light;
        public int Index;
        public Vector3 World;
        public float Distance;
    }

    /// <summary>The lights of the models of the project's ymap entities (used by the lights panel and the MCP list_lights / light_leaks / set_light)</summary>
    public static class ProjectLightScan
    {
        /// <summary>
        /// Lights within radius of centre, or all the lights of onlyEnt. The models are asked from the cache without waiting: `pending` is the number
        /// of models that weren't loaded yet (call again later).
        /// </summary>
        public static List<ProjectLightRow> Collect(IEnumerable<YmapFile> ymaps, GameFileCache cache, Vector3 centre, float radius, YmapEntityDef onlyEnt, out int pending, int max = 4000)
        {
            var rows = new List<ProjectLightRow>();
            pending = 0;
            if ((ymaps == null) || (cache == null) || !cache.IsInited) return rows;
            var drawableOf = new Dictionary<Archetype, DrawableBase>();
            foreach (var ymap in ymaps)
            {
                var ents = ymap.AllEntities;
                if (ents == null) continue;
                foreach (var ent in ents)
                {
                    if ((ent == null) || (ent.Archetype == null)) continue;
                    if (onlyEnt != null) { if (ent != onlyEnt) continue; }
                    else if ((ent.Position - centre).Length() > radius + 10f) continue;
                    var arch = ent.Archetype;
                    DrawableBase d;
                    if (!drawableOf.TryGetValue(arch, out d))
                    {
                        d = cache.TryGetDrawable(arch);
                        drawableOf[arch] = d;
                        if (d == null) pending++;
                    }
                    var lights = (d != null) ? Rendering.Renderer.GetDrawableLightAttributes(d) : null;
                    if (lights == null) continue;
                    var scale = ent.Scale;
                    if ((scale.X == 0) || (scale.Y == 0) || (scale.Z == 0)) scale = Vector3.One;
                    for (int i = 0; i < lights.Length; i++)
                    {
                        var l = lights[i];
                        if (l == null) continue;
                        var wp = ent.Position + ent.Orientation.Multiply(l.Position * scale);
                        float dist = (wp - centre).Length();
                        if ((onlyEnt == null) && (dist > radius)) continue;
                        rows.Add(new ProjectLightRow { Entity = ent, Archetype = arch, Drawable = d, Light = l, Index = i, World = wp, Distance = dist });
                        if (rows.Count >= max) return rows;
                    }
                }
            }
            return rows;
        }

        /// <summary>The same, asking again until the models are loaded (or maxSeconds passed): for callers that aren't on the UI thread</summary>
        public static List<ProjectLightRow> CollectWait(IEnumerable<YmapFile> ymaps, GameFileCache cache, Vector3 centre, float radius, YmapEntityDef onlyEnt, out int pending, double maxSeconds = 10, int max = 4000)
        {
            var started = DateTime.UtcNow;
            var list = ymaps.ToList();
            while (true)
            {
                var rows = Collect(list, cache, centre, radius, onlyEnt, out pending, max);
                if ((pending == 0) || ((DateTime.UtcNow - started).TotalSeconds > maxSeconds)) return rows;
                System.Threading.Thread.Sleep(50);
            }
        }
    }
}
