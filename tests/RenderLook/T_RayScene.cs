using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Ray;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayScene()
        {
            Register("RayLeaves", T_RayLeaves);
            Register("RaySceneLights", T_RaySceneLights);
            Register("RayGrass", T_RayGrass);
            Register("RayBudget", T_RayBudget);
            Register("RayWater", T_RayWater);
            Register("RayMemorySetting", T_RayMemorySetting);
        }

        static YmapEntityDef MakeLeafEntity(Vector3 pos, float lodDist, float half = 1, uint numChildren = 0, float childLodDist = 0)
        {
            var e = new YmapEntityDef();
            e.Position = pos;
            e.BBMin = pos - new Vector3(half);
            e.BBMax = pos + new Vector3(half);
            e.BBCenter = pos;
            e.BBExtent = new Vector3(half);
            e.LodDist = lodDist;
            e.ChildLodDist = childLodDist;
            e._CEntityDef.numChildren = numChildren;
            e._CEntityDef.lodLevel = (numChildren > 0) ? rage__eLodType.LODTYPES_DEPTH_LOD : rage__eLodType.LODTYPES_DEPTH_HD;
            return e;
        }

        static void T_RayLeaves()
        {
            var lm = new RenderLodManager();
            var behind = MakeLeafEntity(new Vector3(-50, 0, 0), 200);   //behind any camera looking +X: no frustum here
            var far = MakeLeafEntity(new Vector3(2000, 0, 0), 5000);    //beyond the radius
            var bigEdge = MakeLeafEntity(new Vector3(1600, 0, 0), 5000, 200); //centre outside, box reaches inside
            var outOfLod = MakeLeafEntity(new Vector3(0, -300, 0), 100);  //in the radius, beyond its own LodDist
            var parent = MakeLeafEntity(new Vector3(0, 300, 0), 1000, 10, 2, 100);
            var c1 = MakeLeafEntity(new Vector3(5, 300, 0), 100);
            var c2 = MakeLeafEntity(new Vector3(-5, 300, 0), 100);
            c1.Parent = parent; c2.Parent = parent;
            parent.LodManagerAddChild(c1);
            parent.LodManagerAddChild(c2);
            foreach (var e in new[] { behind, far, bigEdge, outOfLod, parent }) lm.RootEntities[e] = e;

            var leaves = new List<YmapEntityDef>();
            lm.CollectLeavesInRadius(Vector3.Zero, 1500, leaves);
            Check("ray-leaves-behind", leaves.Contains(behind));
            Check("ray-leaves-outside", !leaves.Contains(far));
            Check("ray-leaves-aabb", leaves.Contains(bigEdge));
            Check("ray-leaves-loddist", !leaves.Contains(outOfLod));
            Check("ray-leaves-lod-parent", leaves.Contains(parent) && !leaves.Contains(c1), string.Join(",", leaves.Select(l => l.Position.ToString())));

            leaves.Clear();
            lm.CollectLeavesInRadius(new Vector3(0, 250, 0), 1500, leaves);
            Check("ray-leaves-children", leaves.Contains(c1) && leaves.Contains(c2) && !leaves.Contains(parent));

            leaves.Clear();
            lm.CollectLeavesInRadius(new Vector3(0, 250, 0), 1500, leaves, 10);
            Check("ray-leaves-hdradius", leaves.Contains(parent) && !leaves.Contains(c1));

            parent.LodManagerRemoveChild(c2); //a child not loaded yet: the parent stays
            leaves.Clear();
            lm.CollectLeavesInRadius(new Vector3(0, 250, 0), 1500, leaves);
            Check("ray-leaves-incomplete", leaves.Contains(parent) && !leaves.Contains(c1));

            Check("ray-leaves-visible-untouched", lm.VisibleLeaves.Count == 0);
            Check("ray-leaves-distance-untouched", parent.Distance == 0 && c1.Distance == 0, parent.Distance + " " + c1.Distance);

            //the gatherer looks again when ymaps come or go, even if the camera stays put
            int v0 = lm.StructureVersion;
            var ymap = new YmapFile();
            var ymaps = new Dictionary<MetaHash, YmapFile> { { new MetaHash(1234), ymap } };
            lm.UpdateStructure(ymaps);
            int v1 = lm.StructureVersion;
            lm.UpdateStructure(ymaps);
            int v2 = lm.StructureVersion;
            lm.UpdateStructure(new Dictionary<MetaHash, YmapFile>());
            int v3 = lm.StructureVersion;
            Check("ray-tree-version", (v1 != v0) && (v2 == v1) && (v3 != v2), v0 + " " + v1 + " " + v2 + " " + v3);
        }

        static void T_RaySceneLights()
        {
            Check("ray-light-on-9.5", RaySceneGatherer.LightOnAt(0x00000F00, 9.5f));
            Check("ray-light-off-13", !RaySceneGatherer.LightOnAt(0x00000F00, 13));
            Check("ray-light-noflags", RaySceneGatherer.LightOnAt(0, 3));
            Check("ray-light-highbits", RaySceneGatherer.LightOnAt(0x0F000000, 3)); //no hour bits: always on
            Check("ray-light-23.9", RaySceneGatherer.LightOnAt(0x00800000, 23.9f));
            Check("ray-light-24", RaySceneGatherer.LightOnAt(0x00000001, 24.0f)); //24:00 is hour 0

            var l = new RenderableLight { Position = new Vector3(1, 0, 0) };
            var p1 = RaySceneGatherer.LightWorld(l, Matrix.Identity, Quaternion.Identity, Vector3.One, new Vector3(10, 20, 30));
            var p2 = RaySceneGatherer.LightWorld(l, Matrix.Identity, Quaternion.Identity, new Vector3(2), new Vector3(10, 20, 30));
            Check("ray-light-world", (p1 - new Vector3(11, 20, 30)).Length() < 1e-5f, p1.ToString());
            Check("ray-light-scale", (p2 - new Vector3(12, 20, 30)).Length() < 1e-5f, p2.ToString());
            var q = MathCompat.RotationAxis(Vector3.UnitZ, MathUtil.PiOverTwo);
            var p3 = RaySceneGatherer.LightWorld(l, MathCompat.Translation(0, 0, 1), q, new Vector3(2), Vector3.Zero);
            Check("ray-light-bone-rot", (p3 - new Vector3(0, 2, 2)).Length() < 1e-4f, p3.ToString());
        }

        static void T_RayGrass()
        {
            var min = new Vector3(10, 20, 30);
            var max = new Vector3(20, 40, 35);
            var d = new rage__fwGrassInstanceListDef__InstanceData();
            d.Position = new ArrayOfUshorts3 { u0 = 0, u1 = 0, u2 = 0 };
            d.NormalX = 128; d.NormalY = 128; //~(0,0,1)
            d.Scale = 0;
            d.Color = new ArrayOfBytes3 { b0 = 255, b1 = 0, b2 = 51 };
            var g0 = RaySceneGatherer.GrassInstance(d, min, max, new Vector2(0.5f, 1.5f));
            d.Position = new ArrayOfUshorts3 { u0 = 65535, u1 = 65535, u2 = 65535 };
            d.Scale = 255;
            d.NormalX = 255; d.NormalY = 128; //~(1,0,0)
            var g1 = RaySceneGatherer.GrassInstance(d, min, max, new Vector2(0.5f, 1.5f));
            Check("ray-grass-min", (g0.Position - min).Length() < 1e-4f, g0.Position.ToString());
            Check("ray-grass-max", (g1.Position - max).Length() < 1e-3f, g1.Position.ToString());
            Check("ray-grass-scale", Math.Abs(g0.Scale - 0.5f) < 1e-5f && Math.Abs(g1.Scale - 1.5f) < 1e-5f, g0.Scale + " " + g1.Scale);
            Check("ray-grass-normal-up", g0.Normal.Z > 0.999f, g0.Normal.ToString());
            Check("ray-grass-normal-x", g1.Normal.X > 0.99f && Math.Abs(g1.Normal.Length() - 1) < 1e-4f, g1.Normal.ToString());
            Check("ray-grass-colour", (g0.Colour - new Vector3(1, 0, 0.2f)).Length() < 1e-3f, g0.Colour.ToString());
        }

        static void T_RayBudget()
        {
            Func<float, float, long> est = (r, hd) => (long)(r * 1000) + (long)(Math.Min(hd, r) * 10000);

            float r = RaySceneGatherer.PlanBudget(1500, 20000000, est, out float hd, out string msg);
            Check("ray-budget-fits", r == 1500 && hd >= 1500 && string.IsNullOrEmpty(msg), r + " " + hd + " " + msg);

            r = RaySceneGatherer.PlanBudget(1500, 8000000, est, out hd, out msg);
            Check("ray-budget-lod", r == 1500 && Math.Abs(hd - 500) < 1e-3f && !string.IsNullOrEmpty(msg), r + " " + hd + " " + msg);

            r = RaySceneGatherer.PlanBudget(1500, 3000000, est, out hd, out msg);
            Check("ray-budget-radius", r < 700 && r > 500 && Math.Abs(hd - r / 3) < 1e-3f && est(r, hd) <= 3000000 && !string.IsNullOrEmpty(msg), r + " " + hd + " " + msg);

            r = RaySceneGatherer.PlanBudget(1500, 1, est, out hd, out msg);
            Check("ray-budget-floor", r >= RaySceneGatherer.MinRadius && r < RaySceneGatherer.MinRadius / 0.8f && !string.IsNullOrEmpty(msg), r + " " + msg);
        }

        static void T_RayMemorySetting()
        {
            var s = new RaySettings();
            Check("ray-memory-default-auto", s.MemoryMB == 0);
            Check("ray-memory-set", s.TrySet("memory", "4096", out _) && s.MemoryMB == 4096);
            Check("ray-memory-auto", s.TrySet("memory", "auto", out _) && s.MemoryMB == 0);
            Check("ray-memory-bad", !s.TrySet("memory", "10", out var err) && !string.IsNullOrEmpty(err) && s.MemoryMB == 0);
            var d = new Dictionary<string, object>();
            s.AddTo(d);
            Check("ray-memory-listed", d.ContainsKey("memory") && (string)d["memory"] == "auto");
            Check("ray-ceiling-auto", RaySceneGatherer.CeilingBytes(0, 8L << 30) == (4L << 30));
            Check("ray-ceiling-fixed", RaySceneGatherer.CeilingBytes(2048, 8L << 30) == (2048L << 20));
        }

        static void T_RayWater()
        {
            var quads = new List<WaterQuad>
            {
                new WaterQuad { minX = -10, maxX = 10, minY = -10, maxY = 10, z = 1, Type = 0 },
                new WaterQuad { minX = 2000, maxX = 2100, minY = 0, maxY = 100, Type = 2 },
                new WaterQuad { minX = 1450, maxX = 1600, minY = -5, maxY = 5, z = null, Type = 3 },
            };
            var w = RaySceneGatherer.WaterInRadius(quads, Vector3.Zero, 1500);
            Check("ray-water-count", w.Count == 2, w.Count.ToString());
            Check("ray-water-quad", w.Count > 0 && w[0].Min == new Vector2(-10, -10) && w[0].Max == new Vector2(10, 10) && w[0].Z == 1 && w[0].Type == 0);
            Check("ray-water-noz", w.Count > 1 && w[1].Z == 0 && w[1].Type == 3);
            //the water list fills on the loading thread: Ray takes it only once loaded (enumerating it mid-load threw every frame)
            var loading = new Water();
            loading.WaterQuads.AddRange(quads);
            Check("ray-water-loading", RaySceneGatherer.ReadyWater(loading) == null && RaySceneGatherer.ReadyWater(null) == null);
            loading.Inited = true;
            Check("ray-water-ready", RaySceneGatherer.ReadyWater(loading) == loading.WaterQuads);
        }
    }
}
