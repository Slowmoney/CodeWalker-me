using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System.Collections.Generic;
using Matrix3x4 = Vortice.Mathematics.Matrix3x4;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// What the Ray mode traces: the world around the camera at one moment, gathered without a frustum (RaySceneGatherer).
    /// Version grows whenever what is in it changes (entities in or out, models or textures finished loading).
    /// </summary>
    public class RayScene
    {
        public readonly List<RaySceneEntity> Entities = new List<RaySceneEntity>();
        public readonly List<RayGrassBatch> Grass = new List<RayGrassBatch>();
        public readonly List<RaySceneLight> Lights = new List<RaySceneLight>();
        public readonly List<RayWaterQuad> Water = new List<RayWaterQuad>();
        /// <summary>Share of the entities in the radius whose model and textures are loaded (0..1).</summary>
        public float LoadProgress;
        /// <summary>Everything that can be loaded is (what never turned up within RaySceneGatherer.GiveUpMs counts as done).</summary>
        public bool Complete;
        public int Version;
        /// <summary>The radius actually used (smaller than asked for when the memory ceiling was hit).</summary>
        public float Radius;
        /// <summary>Estimated GPU bytes for the scene (geometry, BLAS, textures).</summary>
        public long EstimatedBytes;
        /// <summary>For the status line: LOD-tree leaves in the radius and ymaps in the tree.</summary>
        public int LeafCount, YmapCount, RootCount;
    }

    /// <summary>A drawable as the Ray mode sees it: CodeWalker's CPU model data (no D3D11 buffers), shared by all entities using it.</summary>
    public class RayDrawable
    {
        public Renderable Rndbl;
        /// <summary>The geometries to trace: those of the HD models that are drawn in the final render.</summary>
        public RenderableGeometry[] Geometries;
        /// <summary>For each geometry, its model's transform (identity when the drawable has none).</summary>
        public Matrix[] GeometryModelTransforms;
        /// <summary>For each geometry, its textures (HD ones where they exist and HD textures are used).</summary>
        public Texture[][] Textures;
        public bool TexturesHD;
        public bool TexturesLoaded;
        /// <summary>Estimated GPU bytes: vertices, indices and BLAS (textures are counted per texture by the gatherer).</summary>
        public long GeometryBytes;
    }

    public class RaySceneEntity
    {
        public RayDrawable Drawable;
        public Renderable Rndbl;
        /// <summary>The entity's own transform (scale, rotation, position); each geometry adds its model transform (RayAccel.EntityWorld).</summary>
        public Matrix3x4 World;
        public YmapEntityDef Entity;
        public Texture[][] Textures;
        public Vector3 Position;
        public Quaternion Orientation;
        public Vector3 Scale;
        public uint TintPaletteIndex;
        public bool Interior;
    }

    /// <summary>A lamp in world space. Colour is the lamp's 0..1 colour; Intensity is in GTA's units (HD lights as authored, LOD lights 48 × their 0..1 intensity, so that both give CodeWalker's colour × intensity scale).</summary>
    public class RaySceneLight
    {
        public int Type; //LightType: 1 point, 2 spot, 4 capsule
        public Vector3 Position, Direction, TangentX;
        public Vector3 Colour;
        public float Intensity, Falloff, FalloffExponent, InnerAngle, OuterAngle, CapsuleExtent;
        public bool Lod;
    }

    public struct RayGrassInstance
    {
        public Vector3 Position;
        public float Scale;
        public Vector3 Normal;
        public Vector3 Colour;
    }

    /// <summary>One ymap grass batch: one model, many placements.</summary>
    public class RayGrassBatch
    {
        public RayDrawable Drawable;
        public RayGrassInstance[] Instances;
    }

    public struct RayWaterQuad
    {
        public Vector2 Min, Max;
        public float Z;
        public int Type; //WaterQuad.Type: 0 a full quad, 1-4 a triangle
    }
}
