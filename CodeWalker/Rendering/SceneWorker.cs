using CodeWalker.Mathematics;
using CodeWalker.GameFiles;
using CodeWalker.World;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace CodeWalker.Rendering
{
    /// <summary>What the data loop hands to the render loop: an immutable picture of what is visible.</summary>
    public sealed class SceneSnapshot
    {
        public YmapEntityDef[] Leaves;   //the entities to draw, after the LOD tree was walked and frustum-culled
        public YmapFile[] Ymaps;         //the visible ymaps
        public long Version;
    }

    /// <summary>
    /// The scene's share of the data loop (see DataLoop). The UI (and the render loop) only say what changed; the "scene" partition
    /// works out what is visible and publishes it as a snapshot, and the render loop just draws the latest one.
    ///
    ///   UI thread     : edits, input, panels. Calls Invalidate() after an edit and never walks the LOD tree.
    ///   Scene partition: when the camera moved, the settings changed, the UI invalidated the scene or the timer fired, finds the
    ///                   visible ymaps and LODs (RenderLodManager) and publishes a SceneSnapshot. Any number of invalidations
    ///                   while it is busy become one follow-up run.
    ///   Render thread : takes the newest snapshot, looks up renderables for its entities and draws.
    ///
    /// Structure changes (ymaps entering or leaving the LOD tree) are made under Renderer.RenderSyncRoot, the lock every edit and every
    /// frame already uses, so they can't overlap a frame or an edit. The expensive walk over the entities is done without it.
    /// </summary>
    public sealed class SceneWorker
    {
        private readonly Renderer renderer;
        private readonly Func<Camera, Dictionary<MetaHash, YmapFile>> buildVisibleYmaps;
        private readonly DataCell<SceneSnapshot> cell;
        private volatile Camera cameraSnapshot;
        private int quietTicks;

        //render thread only: what the last published camera looked like
        private bool published;
        private System.Numerics.Vector3 lastPos;
        private System.Numerics.Matrix4x4 lastViewProj;
        private long lastSig;

        public string LastError;

        public SceneSnapshot Current { get { return cell.Value; } }

        public SceneWorker(Renderer r, Func<Camera, Dictionary<MetaHash, YmapFile>> build, DataLoop data)
        {
            renderer = r;
            buildVisibleYmaps = build;
            var partition = data.Partition("scene", true);
            cell = new DataCell<SceneSnapshot>(partition, "scene", Compute);
            //look again now and then at things that finish loading without anything else changing
            data.Every(partition, TimeSpan.FromMilliseconds(100), Tick, "scene-tick");
        }

        /// <summary>Something that changes what is visible was edited: recalculate at the next opportunity.</summary>
        public void Invalidate()
        {
            cell.Invalidate();
        }

        /// <summary>Called by the render loop once per frame, after it has settled the camera. Only asks for a recalculation when something changed.</summary>
        public void PublishCamera(Camera cam)
        {
            long sig = renderer.SceneSettingsSignature();
            if (published && (MathCompat.NearEqual(cam.Position, lastPos)) && (MathCompat.NearEqual(cam.ViewProjMatrix, lastViewProj)) && (sig == lastSig)) return;
            published = true;
            lastPos = cam.Position;
            lastViewProj = cam.ViewProjMatrix;
            lastSig = sig;
            cameraSnapshot = cam.CloneForScene();
            cell.Invalidate();
        }

        private void Tick() //runs on the scene partition
        {
            //things that finish loading change what is visible without anything else changing: look again now and then,
            //more often while files are still streaming in
            if (renderer.IsStreaming || (++quietTicks >= 3))
            {
                quietTicks = 0;
                cell.Invalidate();
            }
        }

        private SceneSnapshot Compute() //runs on the scene partition
        {
            var previous = cell.Value;
            var cam = cameraSnapshot;
            if (cam == null) return previous;
            try
            {
                var snap = renderer.ComputeScene(cam, buildVisibleYmaps);
                if (snap == null)
                {
                    //the renderer held its lock for the whole wait: try again very soon
                    Task.Delay(5).ContinueWith(_ => cell.Invalidate());
                    return previous;
                }
                snap.Version = cell.Version + 1;
                return snap;
            }
            catch (Exception ex)
            {
                //an edit changed a list under the walk; the next pass sees the new state
                LastError = ex.GetType().Name + ": " + ex.Message;
                Debug.WriteLine("Scene thread: " + ex);
                Task.Delay(20).ContinueWith(_ => cell.Invalidate());
                return previous;
            }
        }
    }
}
