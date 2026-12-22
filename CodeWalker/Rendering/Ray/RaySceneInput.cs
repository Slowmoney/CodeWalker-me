using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using System.Collections.Generic;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// What the Ray frame is made from, collected by Renderer every frame from CodeWalker's own state (camera, time, weather,
    /// toggles). Task 2 fills what the placeholder needs; the scene snapshot (Task 5) reads the rest.
    /// </summary>
    public class RaySceneInput
    {
        /// <summary>Scene centre (the camera position), world space.</summary>
        public Vector3 Centre;
        /// <summary>Scene radius, metres (RaySettings.Radius).</summary>
        public float Radius = 1500;
        /// <summary>Hours, 0..24.</summary>
        public float TimeOfDay = 12;
        public string Weather = "";
        /// <summary>Unit vectors towards the sun and the moon.</summary>
        public Vector3 SunDir = Vector3.UnitZ;
        public Vector3 MoonDir = -Vector3.UnitZ;
        /// <summary>0 = new moon, 1 = full moon.</summary>
        public float MoonPhase = 1;
        public bool ShowInteriors = true;
        public bool ShowProps = true;
        public bool ShowWater = true;
        /// <summary>The world's water quads (null when there is no water to show).</summary>
        public IReadOnlyList<WaterQuad> WaterQuads;

        /// <summary>A copy (the capture keeps the state of the press; the water list is shared, it doesn't change).</summary>
        public RaySceneInput Clone() => (RaySceneInput)MemberwiseClone();
    }
}
