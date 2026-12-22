using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CodeWalker.World
{
    public class Camera
    {
        public Vector3 TargetRotation = Vector3.Zero;
        public Vector3 CurrentRotation = Vector3.Zero;
        public float Smoothness;// 10.0f;//0.15f;
        public float Sensitivity;// 0.005f;
        public float TargetDistance = 1.0f;
        public float CurrentDistance = 1.0f;
        /// <summary>Legacy zoom-easing fields, kept for API compatibility; zoom smoothing is now
        /// framerate-independent exponential smoothing (see UpdateFollow).</summary>
        public float ZoomCurrentTime = 0.0f;
        public float ZoomTargetTime = 0.35f;
        public float ZoomVelocity = 0.0f;
        public float ZoomSpeed = 0.1f;
        /// <summary>
        /// Fraction of the current distance covered per mouse-wheel notch (0.15 = 15% closer).
        ///
        /// This is proportional, not a fixed number of metres: it gives the same feel at every
        /// scale, which is what makes zoom predictable. A fixed step cannot work here because
        /// the camera ranges from 1cm to 11km - a step big enough to matter at 11km would jump
        /// straight past the pivot when you start 1cm away.
        /// </summary>
        public float ZoomStep = 0.15f;
        /// <summary>
        /// Smallest absolute step, so a notch always makes progress even when the proportional
        /// step underflows near the minimum distance. Kept well below that distance so the first
        /// zoom-in notch doesn't slam the camera to the floor.
        /// </summary>
        public float ZoomMinStep = 0.0001f; //0.1mm
        public float Width = 1920.0f;
        public float Height = 1080.0f;
        public float FieldOfView;// 1.0f;
        public float FieldOfViewFactor = 0.5f / (float)Math.Tan(/*FieldOfView*/ 1.0f * 0.5f);
        public float AspectRatio = 1920.0f / 1080.0f;
        public float ZNear = 0.01f;
        public float ZFar = 100000.0f;
        public Entity FollowEntity = null;
        public Vector3 LocalLookAt = MathCompat.ForwardLH;
        public float VOffset = 0.0f;
        public bool UpdateProj = true;
        public bool IsMapView = false;
        public bool IsOrthographic = false;
        public float OrthographicSize = 20.0f;
        public float OrthographicTargetSize = 20.0f;
        public Matrix ProjMatrix = Matrix.Identity;
        public Vector3 Position = Vector3.Zero;
        public Vector3 UpDirection = MathCompat.Up;
        public Vector3 ViewDirection = MathCompat.ForwardLH;
        public Quaternion ViewQuaternion = Quaternion.Identity;
        public Quaternion ViewInvQuaternion = Quaternion.Identity;
        public Matrix ViewMatrix = Matrix.Identity;
        public Matrix ViewInvMatrix = Matrix.Identity;
        public Matrix ViewProjMatrix = Matrix.Identity;
        public Matrix ViewProjInvMatrix = Matrix.Identity;
        public Frustum ViewFrustum = new Frustum();
        public Vector3 MouseRayNear = Vector3.Zero;
        public Vector3 MouseRayFar = Vector3.Zero;
        public Ray MouseRay;
        private float MouseX = 0;
        private float MouseY = 0;
        private object syncRoot = new object();


        public Camera(float smoothness, float sensitivity, float fov)
        {
            Smoothness = smoothness;
            Sensitivity = sensitivity;
            FieldOfView = fov;
            FieldOfViewFactor = 0.5f / (float)Math.Tan(FieldOfView * 0.5f);
        }


        /// <summary>A copy with just what the scene thread needs (position, matrices, frustum), safe to read while this camera moves on.</summary>
        public Camera CloneForScene()
        {
            var c = new Camera(Smoothness, Sensitivity, FieldOfView);
            lock (syncRoot)
            {
                c.Position = Position;
                c.ViewMatrix = ViewMatrix;
                c.ProjMatrix = ProjMatrix;
                c.ViewProjMatrix = ViewProjMatrix;
                c.IsOrthographic = IsOrthographic;
                c.IsMapView = IsMapView;
                c.OrthographicSize = OrthographicSize;
                c.AspectRatio = AspectRatio;
                for (int i = 0; i < ViewFrustum.Planes.Length; i++) c.ViewFrustum.Planes[i] = ViewFrustum.Planes[i];
                c.ViewFrustum.Position = ViewFrustum.Position;
            }
            return c;
        }

        public void SetMousePosition(int x, int y)
        {
            MouseX = (x / Width) * 2.0f - 1.0f;
            MouseY = (y / Height) * -2.0f + 1.0f;
        }

        public void SetFollowEntity(Entity e)
        {
            FollowEntity = e;
        }

        public void Update(float elapsed)
        {
            lock (syncRoot)
            {
                UpdateFollow(elapsed);
                if (UpdateProj) UpdateProjMatrix();

                //float mx = (LastMouseX / Width) * 2.0f;
                //float my = (LastMouseY / Height) * -2.0f;

                ////MousedItem = nullptr;
                ////MousedThing = nullptr;
                ////MousedItemSpace = nullptr;

                UpdateProjection();//, mx, my);
            }
        }
        private void UpdateFollow(float elapsed)
        {
            const float ythresh = 1.55f;
            const float nythresh = -1.55f;
            Vector3 up = MathCompat.Up;// new Vector3(0.0f, 1.0f, 0.0f);
            if (TargetRotation.Y > ythresh) TargetRotation.Y = ythresh;
            if (TargetRotation.Y < nythresh) TargetRotation.Y = nythresh;
            float sv = Math.Min(Smoothness * elapsed, 1.0f);
            CurrentRotation = CurrentRotation + ((TargetRotation - CurrentRotation) * sv);

            if (TargetDistance > 11000.0f) TargetDistance = 11000.0f; //11km max zoom dist
            if (TargetDistance < 0.00001f) TargetDistance = 0.00001f; //10 microns: effectively "touch the pivot"

            //Zoom smoothing. The old code multiplied the remaining gap by a constant 0.1 per
            //frame, which made the response depend on framerate and never quite settle. Use
            //exponential smoothing instead, so the feel is identical at any FPS.
            //
            //Note: the original also applied a 2-second ease-in cube ramp. That made the camera
            //visibly trail the wheel (and lagged 50%+ during continuous scrolling), which is the
            //"floaty" feel we want gone. Exponential smoothing alone is already smooth, so no
            //extra ramp is applied here.
            const float zoomResponse = 30.0f; //higher = snappier; ~99% of the gap in 0.17s
            float zoomAlpha = 1.0f - (float)Math.Exp(-zoomResponse * elapsed);

            float deltaDist = (TargetDistance - CurrentDistance) * zoomAlpha;
            CurrentDistance += deltaDist;
            if (Math.Abs(TargetDistance - CurrentDistance) < 1e-5f) CurrentDistance = TargetDistance;

            //the near plane is derived from CurrentDistance, so the projection has to be
            //rebuilt while the camera is moving - otherwise close-up geometry keeps vanishing.
            if (Math.Abs(deltaDist) > 1e-7f) UpdateProj = true;

            if (IsOrthographic || IsMapView)
            {
                if (OrthographicTargetSize > 20000.0f) OrthographicTargetSize = 20000.0f;
                if (OrthographicTargetSize < 1.0f) OrthographicTargetSize = 1.0f;
                OrthographicSize = OrthographicSize + ((OrthographicTargetSize - OrthographicSize) * sv);
                UpdateProj = true;
            }




            if (IsMapView)
            {
                //in map view, need a constant view matrix aligned to XY.

                Vector3 cpos = new Vector3();
                if (FollowEntity != null)
                {
                    cpos = FollowEntity.Position;
                }
                LocalLookAt = Vector3.Zero;
                Position = cpos;
                Position.Z = 1000.0f;
                ViewDirection = -Vector3.UnitZ;
                UpDirection = Vector3.UnitY;
            }
            else
            {
                //normal view mode

                Vector3 rdir = new Vector3();
                float cryd = (float)Math.Cos(CurrentRotation.Y);
                rdir.X = -(float)Math.Sin(-CurrentRotation.X) * cryd;
                rdir.Z = -(float)Math.Cos(-CurrentRotation.X) * cryd;
                rdir.Y = (float)Math.Sin(CurrentRotation.Y);
                Vector3 lookat = new Vector3(0.0f, VOffset, 0.0f);
                Vector3 cpos = new Vector3();
                if (FollowEntity != null)
                {
                    up = FollowEntity.Orientation.Multiply(up);
                    lookat = FollowEntity.Orientation.Multiply(lookat);
                    rdir = FollowEntity.Orientation.Multiply(rdir);
                    cpos = FollowEntity.Position;
                }
                LocalLookAt = (rdir * CurrentDistance) + lookat;
                Position = cpos + LocalLookAt;
                ViewDirection = MathCompat.Normalize(-rdir);
                UpDirection = up;
            }


            //M16FLookAt(LocalProjection.ViewMatrix, V3F(0.0f, 0.0f, 0.0f), LocalProjection.ViewDirection, LocalProjection.UpDirection);
            ViewQuaternion = MathCompat.LookAtRH(Vector3.Zero, ViewDirection, UpDirection);
            ViewInvQuaternion = MathCompat.Invert(ViewQuaternion);
            ViewMatrix = ViewQuaternion.ToMatrix();
            ViewInvMatrix = MathCompat.Invert(ViewMatrix);

        }
        private void UpdateProjMatrix()
        {
            if (IsMapView)
            {
                ProjMatrix = MathCompat.OrthoRH(AspectRatio * OrthographicSize, OrthographicSize, 3000.0f, 1.0f);
            }
            else if (IsOrthographic)
            {
                ProjMatrix = MathCompat.OrthoRH(AspectRatio * OrthographicSize, OrthographicSize, ZFar, ZNear);
            }
            else
            {
                //Scale the near plane with how close the camera actually is. With a fixed 1cm
                //near plane, flying right up to geometry made it vanish instead of filling the
                //screen - which looked like "zooming stops working". Blender does the same thing.
                float neardist = Math.Max(CurrentDistance * 0.01f, 1e-5f); //1% of the gap, floor 10um
                neardist = Math.Min(neardist, ZNear);                       //...never worse than the default
                neardist = Math.Min(neardist, ZFar * 0.5f);                 //sanity vs far plane

                //Keep the far plane generous enough that distant world geometry still renders.
                //It only shrinks while the camera is genuinely close to something, which is
                //exactly when a huge far/near ratio would start z-fighting anyway.
                float fardist = Math.Max(CurrentDistance * 2000.0f, 5000.0f);
                fardist = Math.Max(fardist, neardist * 1000.0f);
                fardist = Math.Min(fardist, ZFar); //never exceed what the user configured

                ProjMatrix = MathCompat.PerspectiveFovRH(FieldOfView, AspectRatio, fardist, neardist);
            }
            //ProjMatrix._33/=ZFar;
            //ProjMatrix._43/=ZFar;
            UpdateProj = false;
        }
        private void UpdateProjection() //CameraSpaceProjection& p, float mx, float my)
        {
            float mx = MouseX;
            float my = MouseY;
            ViewProjMatrix = Matrix.Multiply(ViewMatrix, ProjMatrix);
            ViewProjInvMatrix = MathCompat.Invert(ViewProjMatrix);
            MouseRayNear = ViewProjInvMatrix.MultiplyW(new Vector3(mx, my, 1.0f));
            MouseRayFar = ViewProjInvMatrix.MultiplyW(new Vector3(mx, my, 0.0f));
            MouseRay.Position = Vector3.Zero;
            MouseRay.Direction = MathCompat.Normalize(MouseRayFar - MouseRayNear);
            if (IsMapView || IsOrthographic)
            {
                MouseRay.Position = MouseRayNear;
            }
            ViewFrustum.Update(ref ViewProjMatrix);
            ViewFrustum.Position = Position;
        }
        private void UpdateMousedItem()
        {
            //////MousedItem = nullptr;
            //////MousedThing = nullptr;
            //////MousedItemSpace = nullptr;
            ////int i = 0;
            //////var cp = &SpaceProjections[i++];
            //////auto item = cp->MousedItem;
            //////auto thing = cp->MousedThing;
            ////auto count = cp->MouseTestedItems;
            //////while((item==nullptr) && (thing==nullptr) && (i<SpaceProjections.size()))
            ////Moused.Clear();
            ////if (cp->Moused.HasValue) Moused.Set(cp->Moused);
            ////while (!Moused.HasValue && (i < SpaceProjections.size()))
            ////{
            ////    cp = &SpaceProjections[i++];
            ////    //item = cp->MousedItem;
            ////    //thing = cp->MousedThing;
            ////    if (cp->Moused.HasValue)
            ////    {
            ////        Moused.Set(cp->Moused);
            ////    }
            ////    count += cp->MouseTestedItems;
            ////}
            //////if((item!=nullptr) || (thing!=nullptr))
            //////{
            //////    MousedItem = item;
            //////    MousedThing = thing;
            //////    MousedItemSpace = cp->MousedItemSpace;
            //////}
        }
        public void OnWindowResize(int w, int h)
        {
            lock (syncRoot)
            {
                Width = (float)w;
                Height = (float)h;
                AspectRatio = Width / Height;
                UpdateProj = true;
            }
        }

        public void ControllerRotate(float x, float y, float elapsed)
        {
            lock (syncRoot)
            {
                TargetRotation.X += x*elapsed;
                TargetRotation.Y += y*elapsed;
            }
        }

        public void ControllerZoom(float z)
        {
            lock (syncRoot)
            {
                float v = (z < 0) ? (1.0f - z) : (z > 0) ? (1.0f / (1.0f + z)) : 1.0f;
                TargetDistance *= v;
                OrthographicTargetSize *= v;
            }
        }

        public void MouseRotate(int x, int y)
        {
            lock (syncRoot)
            {
                TargetRotation.X += x * Sensitivity;
                TargetRotation.Y += y * Sensitivity;
            }
        }

        /// <summary>
        /// World units of movement per second for free-fly navigation.
        ///
        /// The original code multiplied this by the camera distance, so every wheel notch also
        /// changed how fast you moved - and near the pivot the speed collapsed to nearly zero.
        /// In a free-fly view the speed should be constant; zoom only affects the view.
        /// </summary>
        public float GetMoveSpeed(float baseSpeed)
        {
            //Kept as a method so callers stay uniform, but the speed no longer depends on zoom.
            return baseSpeed;
        }

        /// <summary>
        /// Blender-style zoom: proportional to the current distance, so a notch always covers
        /// the same fraction (15%) whether you are 11km out or 1cm from the pivot. A small
        /// absolute floor guarantees the step never underflows to nothing.
        /// </summary>
        public void MouseZoom(int z)
        {
            lock (syncRoot)
            {
                if (z == 0) return;

                float notches = Math.Abs(z) / 120.0f;
                if (notches < 0.01f) notches = 0.01f;

                float factor = (float)Math.Pow(1.0f + ZoomStep, notches);
                float step = TargetDistance - (TargetDistance / factor); //fraction of the distance
                if (step < ZoomMinStep * notches) step = ZoomMinStep * notches;

                TargetDistance += (z > 0) ? -step : step; //wheel up = move closer

                //Orthographic size has its own scale (1..20000), so it keeps its own step.
                OrthographicTargetSize *= (z > 0) ? (1.0f / factor) : factor;
            }
        }

        /// <summary>
        /// Blender-style pan: slides the orbit pivot (the follow entity) across the view plane,
        /// instead of changing the orbit angles or the orbit distance. The camera keeps looking
        /// at the same relative offset, so the view appears to slide sideways.
        /// dx/dy are screen pixel deltas (y positive = downwards, as in WinForms).
        /// </summary>
        public void Pan(int dx, int dy)
        {
            lock (syncRoot)
            {
                if (FollowEntity == null) return;
                if ((dx == 0) && (dy == 0)) return;

                //how much world space one screen pixel covers at the pivot distance.
                float dist = IsOrthographic ? OrthographicSize : CurrentDistance;
                float scale = (2.0f * dist * (float)Math.Tan(FieldOfView * 0.5f)) / Height;
                if (float.IsNaN(scale) || float.IsInfinity(scale) || (scale <= 0.0f)) return; //degenerate proj/view

                //derive the camera basis from the inverse view quaternion. this is the same
                //transform already used for movement, so handedness stays consistent.
                //note: ViewInv*UnitX gives the camera's LEFT, so negate it to get screen-right.
                Vector3 right = -ViewInvQuaternion.Multiply(Vector3.UnitX);
                Vector3 up = ViewInvQuaternion.Multiply(Vector3.UnitY);

                if (IsMapView)
                {
                    //map view has a fixed axis-aligned orientation, so use world axes directly.
                    right = Vector3.UnitX;
                    up = Vector3.UnitY;
                }

                //dragging right should move the world right, i.e. the pivot left. positive dx => -right.
                Vector3 shift = (right * -dx) + (up * dy);
                shift *= scale;

                if (IsMapView)
                {
                    shift.Z = 0.0f; //keep the pivot on the map plane
                }

                FollowEntity.Position += shift;
            }
        }

    }

    public class Frustum
    {
        public Plane[] Planes = new Plane[6];
        public Vector3 Position;

        public void Update(ref Matrix vp)
        {
            //left, right, top, bottom, near, far
            Planes[0] = MathCompat.Normalize(new Plane((vp.M14 + vp.M11), (vp.M24 + vp.M21), (vp.M34 + vp.M31), (vp.M44 + vp.M41)));
            Planes[1] = MathCompat.Normalize(new Plane((vp.M14 - vp.M11), (vp.M24 - vp.M21), (vp.M34 - vp.M31), (vp.M44 - vp.M41)));
            Planes[2] = MathCompat.Normalize(new Plane((vp.M14 - vp.M12), (vp.M24 - vp.M22), (vp.M34 - vp.M32), (vp.M44 - vp.M42)));
            Planes[3] = MathCompat.Normalize(new Plane((vp.M14 + vp.M12), (vp.M24 + vp.M22), (vp.M34 + vp.M32), (vp.M44 + vp.M42)));
            Planes[4] = MathCompat.Normalize(new Plane((vp.M14 - vp.M13), (vp.M24 - vp.M23), (vp.M34 - vp.M33), (vp.M44 - vp.M43)));
            Planes[5] = MathCompat.Normalize(new Plane((vp.M13), (vp.M23), (vp.M33), 0.0f));//(vp.M43));
        }

        //public bool ContainsSphere(ref Vector3 c, float cls, float r)
        //{
        //    //cls = c length squared, for optimization
        //    if (cls < (r * r))
        //    {
        //        return true; //frustrum center is in the sphere
        //    }
        //    float nr = -r;
        //    for (int i = 0; i < 6; i++)
        //    {
        //        if (MathCompat.DotCoordinate(Planes[i], c) < nr)
        //        {
        //            return false;
        //        }
        //    }
        //    return true;
        //}
        public bool ContainsSphereNoClipNoOpt(ref Vector3 c, float r)
        {
            float nr = -r;
            for (int i = 0; i < 5; i++)
            {
                if (MathCompat.DotCoordinate(Planes[i], c) < nr)
                {
                    return false;
                }
            }
            return true;
        }
        public bool ContainsAABBNoClip(ref Vector3 cen, ref Vector3 e)
        {
            var c = cen - Position;
            for (int i = 0; i < 5; i++)
            {
                var pn = Planes[i].Normal;
                var d = (c.X * pn.X) + (c.Y * pn.Y) + (c.Z * pn.Z); //MathCompat.Dot(c, pn);// 
                var r = (e.X * (pn.X > 0 ? pn.X : -pn.X)) + (e.Y * (pn.Y > 0 ? pn.Y : -pn.Y)) + (e.Z * (pn.Z > 0 ? pn.Z : -pn.Z)); //MathCompat.Dot(e, pn.Abs()); //
                if ((d + r) < 0) return false;
            }
            return true;
        }
        public bool ContainsAABBNoClipNoOpt(ref Vector3 bmin, ref Vector3 bmax)
        {
            var c = (bmax + bmin) * 0.5f - Position;
            var e = (bmax - bmin) * 0.5f;
            for (int i = 0; i < 5; i++)
            {
                var pd = Planes[i].D;
                var pn = Planes[i].Normal;
                var d = (c.X * pn.X) + (c.Y * pn.Y) + (c.Z * pn.Z);
                var r = (e.X * (pn.X > 0 ? pn.X : -pn.X)) + (e.Y * (pn.Y > 0 ? pn.Y : -pn.Y)) + (e.Z * (pn.Z > 0 ? pn.Z : -pn.Z));
                if ((d + r) < -pd) return false;
                //if ((d - r) < -pd) ; //intersecting
            }
            return true;
        }
        public bool ContainsAABBNoFrontClipNoOpt(ref Vector3 bmin, ref Vector3 bmax)
        {
            var c = (bmax + bmin) * 0.5f - Position;
            var e = (bmax - bmin) * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                var pd = Planes[i].D;
                var pn = Planes[i].Normal;
                var d = (c.X * pn.X) + (c.Y * pn.Y) + (c.Z * pn.Z);
                var r = (e.X * (pn.X > 0 ? pn.X : -pn.X)) + (e.Y * (pn.Y > 0 ? pn.Y : -pn.Y)) + (e.Z * (pn.Z > 0 ? pn.Z : -pn.Z));
                if ((d + r) < -pd) return false;
                //if ((d - r) < -pd) ; //intersecting
            }
            return true;
        }

    }
}
