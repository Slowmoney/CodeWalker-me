using CodeWalker.GameFiles;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// Builds the RayScene: everything around the camera within the radius, frustum or not, with the same LOD rules and the
    /// same toggles as the world view. Models come from GameFileCache as CPU data (own Renderables, no D3D11 buffers or
    /// textures), and they stay loaded because every gather asks for them again. Runs on the render thread, under the render
    /// lock (the LOD tree only changes under it).
    /// </summary>
    public class RaySceneGatherer
    {
        public const float MinRadius = 100;
        /// <summary>A model or texture that hasn't turned up this long after it was first asked for counts as missing (the scene is Complete without it).</summary>
        public const int GiveUpMs = 15000;
        /// <summary>A gather that isn't complete yet runs again at most this often.</summary>
        public const int RefreshMs = 250;
        /// <summary>BLAS bytes per triangle in the memory estimate (what DXR builds take on NVIDIA, roughly).</summary>
        public const long BlasBytesPerTriangle = 64;

        /// <summary>GPU bytes the scene may take (RaySettings.MemoryMB, or half the free video memory).</summary>
        public long MemoryCeiling = long.MaxValue;
        /// <summary>Why the scene is smaller than asked for, for the status line; null when it isn't.</summary>
        public string LimitMessage;
        public RayScene Current => current;

        private RayScene current;
        private long lastGatherTicks;
        private long lastSignature;
        private int lastContent;
        private readonly Dictionary<DrawableBase, RayDrawable> drawables = new Dictionary<DrawableBase, RayDrawable>();
        private readonly Dictionary<DrawableBase, long> drawableUse = new Dictionary<DrawableBase, long>();
        private readonly Dictionary<Archetype, long> pendingSince = new Dictionary<Archetype, long>();
        private readonly Dictionary<YmapGrassInstanceBatch, RayGrassBatch> grassBatches = new Dictionary<YmapGrassInstanceBatch, RayGrassBatch>();
        private readonly List<YmapEntityDef> leaves = new List<YmapEntityDef>();
        private readonly HashSet<Texture> countedTextures = new HashSet<Texture>();

        /// <summary>The scene for this input. Cheap when nothing changed: the last scene is returned until the input changes, or every RefreshMs while it is still loading.</summary>
        public RayScene Gather(RaySceneInput input, Renderer r)
        {
            long now = Environment.TickCount64;
            long sig = Signature(input) * 31 + r.RayLods.StructureVersion;
            if ((current != null) && (sig == lastSignature) && (current.Complete || ((now - lastGatherTicks) < RefreshMs)))
            {
                return current;
            }
            lastGatherTicks = now;
            lastSignature = sig;

            var lods = r.RayLods;
            var scene = new RayScene();
            float hour = input.TimeOfDay;

            //how much fits: the full radius in HD, then LOD beyond R/3, then a smaller radius
            Func<float, float, long> estimate = (rad, hd) => Estimate(input, r, lods, rad, hd);
            float radius = PlanBudget(input.Radius, MemoryCeiling, estimate, out float hdRadius, out string msg);
            LimitMessage = msg;
            scene.Radius = radius;

            leaves.Clear();
            lods.CollectLeavesInRadius(input.Centre, radius, leaves, hdRadius);
            scene.LeafCount = leaves.Count;
            scene.YmapCount = lods.CurrentYmaps.Count;
            scene.RootCount = lods.RootEntities.Count;

            int total = 0, ready = 0;
            var hdLightHashes = new HashSet<uint>();
            countedTextures.Clear();
            long bytes = 0;
            var used = new HashSet<RayDrawable>();
            int content = 17;
            if (input.ShowProps)
            {
                var ents = new List<YmapEntityDef>();
                foreach (var ent in leaves)
                {
                    if (!r.RayIncludes(ent)) continue;
                    if (r.HideEntities.ContainsKey(ent.EntityHash)) continue;
                    if (ent.IsMlo)
                    {
                        if (input.ShowInteriors) AddInterior(ent, input, r, ents);
                        continue;
                    }
                    ents.Add(ent);
                }
                foreach (var ent in ents)
                {
                    total++;
                    bool hdtex = (ent.Position - input.Centre).Length() <= hdRadius;
                    var rd = GetDrawable(ent.Archetype, r, hdtex, now);
                    if ((rd == null) || !rd.TexturesLoaded)
                    {
                        if (GaveUp(ent.Archetype, now)) ready++;
                        if (rd == null) continue;
                    }
                    else
                    {
                        ready++;
                        pendingSince.Remove(ent.Archetype);
                    }
                    var se = new RaySceneEntity
                    {
                        Drawable = rd,
                        Rndbl = rd.Rndbl,
                        Textures = rd.Textures,
                        Entity = ent,
                        Position = ent.Position,
                        Orientation = ent.Orientation,
                        Scale = ent.Scale,
                        World = RayAccel.EntityWorld(Matrix.Identity, ent.Scale, ent.Orientation, ent.Position),
                        TintPaletteIndex = ent._CEntityDef.tintValue,
                        Interior = (ent.MloParent != null),
                    };
                    scene.Entities.Add(se);
                    content = content * 31 + ent.GetHashCode();
                    content = content * 31 + rd.GetHashCode() + (rd.TexturesLoaded ? 1 : 0);
                    if (used.Add(rd)) bytes += rd.GeometryBytes;
                    bytes += TextureBytes(rd);
                    AddEntityLights(se, input, hour, hdLightHashes, scene.Lights);
                }
            }

            if (r.renderlodlights)
            {
                foreach (var ymap in lods.CurrentYmaps.Values)
                {
                    var lls = ymap.LODLights?.LodLights;
                    if (lls == null) continue;
                    for (int i = 0; i < lls.Length; i++)
                    {
                        var l = lls[i];
                        if (hdLightHashes.Contains(l.Hash)) continue; //the lamp itself is in the scene
                        if ((l.Position - input.Centre).LengthSquared() > radius * radius) continue;
                        if (!LightOnAt(l.TimeAndStateFlags, hour)) continue;
                        scene.Lights.Add(LodLight(l));
                    }
                }
            }

            if (r.rendergrass)
            {
                foreach (var ymap in lods.CurrentYmaps.Values)
                {
                    var batches = ymap.GrassInstanceBatches;
                    if (batches == null) continue;
                    foreach (var b in batches)
                    {
                        if (!BoxInSphere(b.AABBMin, b.AABBMax, input.Centre, radius)) continue;
                        var gb = GetGrass(b, r, now);
                        if (gb == null) continue;
                        scene.Grass.Add(gb);
                        content = content * 31 + gb.GetHashCode() + (gb.Drawable.TexturesLoaded ? 1 : 0);
                        if (used.Add(gb.Drawable)) bytes += gb.Drawable.GeometryBytes;
                        bytes += TextureBytes(gb.Drawable);
                        bytes += gb.Instances.Length * 64L; //instance descriptions
                    }
                }
            }

            if (input.ShowWater && (input.WaterQuads != null))
            {
                scene.Water.AddRange(WaterInRadius(input.WaterQuads, input.Centre, radius));
            }

            content = content * 31 + scene.Lights.Count;
            content = content * 31 + scene.Water.Count;
            scene.LoadProgress = (total > 0) ? (float)ready / total : 1.0f;
            scene.Complete = (ready >= total);
            scene.EstimatedBytes = bytes;
            scene.Version = (current?.Version ?? 0) + ((content != lastContent) ? 1 : 0);
            if (current == null) scene.Version = 1;
            lastContent = content;
            current = scene;
            ForgetUnused(now);
            return scene;
        }

        /// <summary>Forgets everything (the next Gather starts over).</summary>
        public void Clear()
        {
            current = null;
            drawables.Clear();
            drawableUse.Clear();
            pendingSince.Clear();
            grassBatches.Clear();
        }

        private static long Signature(RaySceneInput input)
        {
            long h = 17;
            h = h * 31 + input.Centre.GetHashCode();
            h = h * 31 + input.Radius.GetHashCode();
            h = h * 31 + ((int)Math.Floor(input.TimeOfDay)).GetHashCode(); //lamps switch by the hour
            h = h * 31 + (input.ShowInteriors ? 1 : 0);
            h = h * 31 + (input.ShowProps ? 2 : 0);
            h = h * 31 + (input.ShowWater ? 4 : 0);
            h = h * 31 + (input.WaterQuads?.Count ?? 0);
            return h;
        }

        private long Estimate(RaySceneInput input, Renderer r, RenderLodManager lods, float radius, float hdRadius)
        {
            var ls = new List<YmapEntityDef>();
            lods.CollectLeavesInRadius(input.Centre, radius, ls, hdRadius);
            var seen = new HashSet<RayDrawable>();
            var texs = new HashSet<Texture>();
            long bytes = 0;
            foreach (var ent in ls)
            {
                if (ent.Archetype == null) continue;
                var d = r.RayGameFiles?.TryGetDrawable(ent.Archetype);
                if ((d == null) || !drawables.TryGetValue(d, out var rd)) continue; //not loaded yet: counts once it is
                if (seen.Add(rd)) bytes += rd.GeometryBytes;
                if (rd.Textures == null) continue;
                bool hd = (ent.Position - input.Centre).Length() <= hdRadius;
                foreach (var ta in rd.Textures)
                {
                    if (ta == null) continue;
                    foreach (var t in ta)
                    {
                        if ((t != null) && texs.Add(t)) bytes += TextureSize(t, hd);
                    }
                }
            }
            return bytes;
        }

        private long TextureBytes(RayDrawable rd)
        {
            long bytes = 0;
            if (rd.Textures == null) return 0;
            foreach (var ta in rd.Textures)
            {
                if (ta == null) continue;
                foreach (var t in ta)
                {
                    if ((t != null) && countedTextures.Add(t)) bytes += TextureSize(t, true);
                }
            }
            return bytes;
        }

        private static long TextureSize(Texture t, bool hd)
        {
            return t.Data?.FullData?.Length ?? 0;
        }

        private void AddInterior(YmapEntityDef ent, RaySceneInput input, Renderer r, List<YmapEntityDef> outEnts)
        {
            var mlo = ent.MloInstance;
            if (mlo == null) return;
            if (mlo.Entities != null)
            {
                foreach (var intent in mlo.Entities)
                {
                    if (intent?.Archetype == null) continue;
                    if (!r.RayIncludes(intent)) continue;
                    if (!BoxInSphere(intent.BBMin, intent.BBMax, input.Centre, input.Radius)) continue;
                    outEnts.Add(intent);
                }
            }
            if (mlo.EntitySets != null)
            {
                foreach (var set in mlo.EntitySets)
                {
                    if ((set == null) || !set.VisibleOrForced || (set.Entities == null)) continue;
                    foreach (var intent in set.Entities)
                    {
                        if (intent?.Archetype == null) continue;
                        if (!r.RayIncludes(intent)) continue;
                        if (!BoxInSphere(intent.BBMin, intent.BBMax, input.Centre, input.Radius)) continue;
                        outEnts.Add(intent);
                    }
                }
            }
        }

        private bool GaveUp(Archetype arch, long now)
        {
            if (arch == null) return true;
            if (!pendingSince.TryGetValue(arch, out var since))
            {
                pendingSince[arch] = now;
                return false;
            }
            return (now - since) > GiveUpMs;
        }

        /// <summary>The Ray view of an archetype's drawable; null while the drawable isn't loaded. Textures are looked up again until they all are.</summary>
        private RayDrawable GetDrawable(Archetype arch, Renderer r, bool hdTextures, long now)
        {
            if (arch == null) return null;
            var d = r.RayGameFiles?.TryGetDrawable(arch);
            if (d == null) return null;
            return GetDrawable(d, arch, r, hdTextures, now);
        }

        private RayDrawable GetDrawable(DrawableBase d, Archetype arch, Renderer r, bool hdTextures, long now)
        {
            drawableUse[d] = now;
            if (!drawables.TryGetValue(d, out var rd))
            {
                rd = MakeDrawable(d, r);
                drawables[d] = rd;
            }
            if (!rd.TexturesLoaded || (hdTextures && !rd.TexturesHD))
            {
                rd.Textures = r.ResolveGeometryTextures(rd.Rndbl, arch, rd.Geometries, hdTextures || rd.TexturesHD, out bool loaded);
                rd.TexturesLoaded = loaded;
                rd.TexturesHD = hdTextures || rd.TexturesHD;
            }
            return rd;
        }

        private static RayDrawable MakeDrawable(DrawableBase d, Renderer r)
        {
            var rndbl = new Renderable();
            rndbl.Init(d); //CPU side only: Load(device) is never called
            var geoms = new List<RenderableGeometry>();
            var xforms = new List<Matrix>();
            long bytes = 0;
            foreach (var model in rndbl.HDModels)
            {
                if (model == null) continue;
                if (!r.RayModelIncluded(model)) continue;
                foreach (var geom in model.Geometries)
                {
                    if ((geom == null) || geom.disableRendering) continue;
                    geoms.Add(geom);
                    xforms.Add(model.UseTransform ? model.Transform : Matrix.Identity);
                    var g = geom.DrawableGeom;
                    long vb = g?.VertexData?.VertexBytes?.Length ?? 0;
                    long ni = g?.IndexBuffer?.Indices?.Length ?? 0;
                    bytes += vb + ni * 2 + (ni / 3) * BlasBytesPerTriangle;
                }
            }
            return new RayDrawable
            {
                Rndbl = rndbl,
                Geometries = geoms.ToArray(),
                GeometryModelTransforms = xforms.ToArray(),
                GeometryBytes = bytes,
            };
        }

        private RayGrassBatch GetGrass(YmapGrassInstanceBatch b, Renderer r, long now)
        {
            if ((b.Instances == null) || (b.Instances.Length == 0)) return null;
            var rd = GetDrawable(b.Archetype, r, true, now);
            if (rd == null) return null;
            if (!grassBatches.TryGetValue(b, out var gb) || (gb.Drawable != rd) || b.HasChanged)
            {
                var sr = b.Batch.ScaleRange;
                var inst = new RayGrassInstance[b.Instances.Length];
                for (int i = 0; i < inst.Length; i++)
                {
                    inst[i] = GrassInstance(b.Instances[i], b.AABBMin, b.AABBMax, new Vector2(sr.X, sr.Y));
                }
                gb = new RayGrassBatch { Drawable = rd, Instances = inst };
                grassBatches[b] = gb;
            }
            return gb;
        }

        private void ForgetUnused(long now)
        {
            const long keepMs = 60000;
            List<DrawableBase> old = null;
            foreach (var kv in drawableUse)
            {
                if ((now - kv.Value) > keepMs) (old ??= new List<DrawableBase>()).Add(kv.Key);
            }
            if (old == null) return;
            foreach (var d in old)
            {
                drawableUse.Remove(d);
                drawables.Remove(d);
            }
            var oldGrass = new List<YmapGrassInstanceBatch>();
            foreach (var kv in grassBatches)
            {
                if (!drawables.ContainsValue(kv.Value.Drawable)) oldGrass.Add(kv.Key);
            }
            foreach (var g in oldGrass) grassBatches.Remove(g);
        }

        private void AddEntityLights(RaySceneEntity se, RaySceneInput input, float hour, HashSet<uint> hdHashes, List<RaySceneLight> outLights)
        {
            var rndbl = se.Rndbl;
            if (rndbl.Lights == null) return;
            var ent = se.Entity;
            ent.EnsureLights(rndbl.Key);
            if (ent.Lights != null)
            {
                foreach (var li in ent.Lights) hdHashes.Add(li.Hash);
            }
            foreach (var rl in rndbl.Lights)
            {
                if (rl == null) continue;
                if (!LightOnAt(rl.TimeFlags, hour)) continue;
                var bone = (rl.Bone != null) ? rl.Bone.AnimTransform : Matrix.Identity;
                var pos = LightWorld(rl, bone, ent.Orientation, ent.Scale, ent.Position);
                var dir = MathCompat.Transform(MathCompat.TransformNormal(rl.Direction, bone), ent.Orientation);
                var tan = MathCompat.Transform(MathCompat.TransformNormal(rl.TangentX, bone), ent.Orientation);
                var src = rl.OwnerLight;
                var col = (src != null) ? new Vector3(src.ColorR, src.ColorG, src.ColorB) / 255.0f : Vector3.One;
                outLights.Add(new RaySceneLight
                {
                    Type = (int)rl.Type,
                    Position = pos,
                    Direction = SafeNormalize(dir, -Vector3.UnitZ),
                    TangentX = SafeNormalize(tan, Vector3.UnitX),
                    Colour = col,
                    Intensity = rl.Intensity,
                    Falloff = rl.Falloff,
                    FalloffExponent = rl.FalloffExponent,
                    InnerAngle = rl.ConeInnerAngle,
                    OuterAngle = rl.ConeOuterAngle,
                    CapsuleExtent = rl.CapsuleExtent.X,
                });
            }
        }

        private static RaySceneLight LodLight(YmapLODLight l)
        {
            var c = l.Colour;
            var type = l.Type;
            float outer = l.ConeOuterAngleOrCapExt * 0.012319971f; //pi/255, as RenderableLODLights
            return new RaySceneLight
            {
                Type = (int)type,
                Position = l.Position,
                Direction = SafeNormalize(l.Direction, -Vector3.UnitZ),
                TangentX = SafeNormalize(l.TangentX, Vector3.UnitX),
                Colour = new Vector3(c.R, c.G, c.B) / 255.0f,
                Intensity = (c.A / 255.0f) * 48.0f, //the LOD light shader's colour × 96 is 2 × intensity, as for HD lights
                Falloff = l.Falloff,
                FalloffExponent = l.FalloffExponent,
                InnerAngle = l.ConeInnerAngle * 0.012319971f,
                OuterAngle = (type == LightType.Capsule) ? 0 : outer,
                CapsuleExtent = (type == LightType.Capsule) ? l.ConeOuterAngleOrCapExt * 0.25f : 0,
                Lod = true,
            };
        }

        private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        {
            float len = v.Length();
            return (len > 1e-6f) ? v / len : fallback;
        }

        private static bool BoxInSphere(Vector3 min, Vector3 max, Vector3 centre, float radius)
        {
            var c = MathCompat.Clamp(centre, min, max);
            return (c - centre).LengthSquared() <= radius * radius;
        }

        /// <summary>Whether a lamp with these time flags is on at this hour: bit floor(hour) of the low 24 bits; a lamp with no hour bits is always on.</summary>
        public static bool LightOnAt(uint timeFlags, float hour)
        {
            uint hours = timeFlags & 0xFFFFFFu;
            if (hours == 0) return true;
            int h = (int)Math.Floor(hour) % 24;
            if (h < 0) h += 24;
            return ((hours >> h) & 1u) != 0;
        }

        /// <summary>A lamp's world position: its bone's transform, then the entity's scale, rotation and position.</summary>
        public static Vector3 LightWorld(RenderableLight l, Matrix boneTransform, Quaternion entRot, Vector3 entScale, Vector3 entPos)
        {
            var p = MathCompat.TransformCoordinate(l.Position, boneTransform);
            return entPos + MathCompat.Transform(p * entScale, entRot);
        }

        /// <summary>One grass placement, decoded as the grass vertex shader does (BasicVS.hlsli GetGrassInstancePosition), without the per-instance random scale.</summary>
        public static RayGrassInstance GrassInstance(rage__fwGrassInstanceListDef__InstanceData d, Vector3 aabbMin, Vector3 aabbMax, Vector2 scaleRange)
        {
            var q = new Vector3(d.Position.u0, d.Position.u1, d.Position.u2) / 65535.0f;
            float nx = d.NormalX * 0.0078431373f - 1.0f;
            float ny = d.NormalY * 0.0078431373f - 1.0f;
            float nz = (float)Math.Sqrt(Math.Max(0.0f, 1.0f - nx * nx - ny * ny));
            return new RayGrassInstance
            {
                Position = aabbMin + (aabbMax - aabbMin) * q,
                Scale = scaleRange.X + (scaleRange.Y - scaleRange.X) * (d.Scale / 255.0f),
                Normal = SafeNormalize(new Vector3(nx, ny, nz), Vector3.UnitZ),
                Colour = new Vector3(d.Color.b0, d.Color.b1, d.Color.b2) / 255.0f,
            };
        }

        /// <summary>
        /// Fits the scene under the memory ceiling: the whole radius in HD if it fits; else entities beyond R/3 at their LOD level
        /// (and without HD textures); else the radius shrinks by 20% at a time (not below MinRadius). Returns the radius to use;
        /// message says what was cut (null when nothing was).
        /// </summary>
        public static float PlanBudget(float radius, long ceiling, Func<float, float, long> estimate, out float hdRadius, out string message)
        {
            hdRadius = float.MaxValue;
            message = null;
            if (estimate(radius, hdRadius) <= ceiling) return radius;
            hdRadius = radius / 3.0f;
            if (estimate(radius, hdRadius) <= ceiling)
            {
                message = string.Format("Ray: не хватает видеопамяти — дальше {0:0} м объекты с LOD-уровня", hdRadius);
                return radius;
            }
            float r = radius;
            while (r > MinRadius)
            {
                r = Math.Max(r * 0.8f, MinRadius);
                hdRadius = r / 3.0f;
                if (estimate(r, hdRadius) <= ceiling) break;
            }
            message = string.Format("Ray: не хватает видеопамяти — радиус уменьшен до {0:0} м", r);
            return r;
        }

        /// <summary>The memory ceiling: the set MB, or half the free video memory when it is 0 (auto).</summary>
        public static long CeilingBytes(int memoryMB, long freeVideoBytes)
        {
            return (memoryMB > 0) ? ((long)memoryMB << 20) : Math.Max(freeVideoBytes / 2, 256L << 20);
        }

        /// <summary>The world's water quads once loaded; null while the loading thread is still filling the list.</summary>
        public static IReadOnlyList<WaterQuad> ReadyWater(CodeWalker.World.Water water)
        {
            return ((water != null) && water.Inited) ? water.WaterQuads : null;
        }

        /// <summary>The water quads that reach into the circle around the centre (in plan).</summary>
        public static List<RayWaterQuad> WaterInRadius(IEnumerable<WaterQuad> quads, Vector3 centre, float radius)
        {
            var res = new List<RayWaterQuad>();
            if (quads == null) return res;
            foreach (var q in quads)
            {
                if (q == null) continue;
                float cx = Math.Clamp(centre.X, q.minX, q.maxX);
                float cy = Math.Clamp(centre.Y, q.minY, q.maxY);
                float dx = cx - centre.X, dy = cy - centre.Y;
                if (dx * dx + dy * dy > radius * radius) continue;
                res.Add(new RayWaterQuad
                {
                    Min = new Vector2(q.minX, q.minY),
                    Max = new Vector2(q.maxX, q.maxY),
                    Z = q.z ?? 0.0f,
                    Type = q.Type,
                });
            }
            return res;
        }
    }
}
