using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeWalker.ParticleViewer
{
    /// <summary>Samples the keyframes of a particle property (time in KeyframeTime.X, 0..1, linear between keys).</summary>
    public static class Kf
    {
        public static bool Has(ParticleKeyframeProp p)
        {
            var v = p?.Values?.data_items;
            return (v != null) && (v.Length > 0);
        }

        public static Vector4 Sample(ParticleKeyframeProp p, float t, Vector4 def)
        {
            var v = p?.Values?.data_items;
            if ((v == null) || (v.Length == 0)) return def;
            if ((v.Length == 1) || (t <= v[0].KeyframeTime.X)) return v[0].KeyframeValue;
            for (int i = 1; i < v.Length; i++)
            {
                var b = v[i];
                if (t <= b.KeyframeTime.X)
                {
                    var a = v[i - 1];
                    float span = b.KeyframeTime.X - a.KeyframeTime.X;
                    float f = (span > 1e-6f) ? (t - a.KeyframeTime.X) / span : 1.0f;
                    return MathCompat.Lerp(a.KeyframeValue, b.KeyframeValue, f);
                }
            }
            return v[v.Length - 1].KeyframeValue;
        }

        public static Vector3 XYZ(Vector4 v)
        {
            return new Vector3(v.X, v.Y, v.Z);
        }
    }

    /// <summary>One event of an effect: a particle rule fed by an emitter rule during part of the effect's duration.</summary>
    public class SimEvent
    {
        public int Index;
        public ParticleEventEmitter Event;
        public ParticleEmitterRule Emitter;
        public ParticleRule Rule;
        public float Start; //seconds
        public float End;
        public bool Muted;
        public bool Solo;
        public double SpawnAccumulator;
        public int Spawned; //since the last reset

        //the behaviours of the rule that the simulation cares about
        public ParticleBehaviourAcceleration Accel;
        public ParticleBehaviourNoise Noise;
        public ParticleBehaviourRotation Rot;
        public ParticleBehaviourSize Size;
        public ParticleBehaviourColour Colour;
        public ParticleBehaviourAnimateTexture Anim;
        public ParticleBehaviourSprite Sprite;
        public ParticleBehaviourDampening Damp;

        public string Name { get { return Event?.EmitterRuleName?.ToString() ?? ("event " + Index); } }
        public bool IsAdditive { get { return (Rule != null) && (Rule.BlendSet == 1); } }
        public int FrameCount
        {
            get
            {
                if (Rule == null) return 1;
                int last = (int)Rule.TexFrameIDMax;
                if (Anim != null) last = Math.Max(last, Anim.LastFrameID);
                return Math.Max(1, last + 1);
            }
        }
    }

    public class SimParticle
    {
        public SimEvent Event;
        public Vector3 Pos;
        public Vector3 Vel;
        public float Age;
        public float Life;
        public float Angle; //degrees
        public float AngleSpeed;
        public float Frame;
        public float R0, R1, R2, R3, R4, R5; //per particle random numbers (0..1) used to pick between the min and max keyframes
        public Vector3 NoisePhase;

        //results of the last update, read by the renderer
        public float Width;
        public float Height;
        public Vector4 Colour;
        public float Ratio { get { return (Life > 1e-6f) ? Math.Min(Age / Life, 1.0f) : 1.0f; } }
    }

    /// <summary>
    /// A small CPU simulation of a ptfx effect, driven by the very same objects the ypt is made of (so edits to them show up right away).
    /// It is an approximation of the game's particle system: keyframes are sampled linearly, evolutions and bias links are ignored.
    /// </summary>
    public class ParticleSimulation
    {
        public const float Step = 1.0f / 60.0f;
        public const int MaxParticles = 20000;

        public YptFile Ypt { get; private set; }
        public ParticleEffectRule Effect { get; private set; }
        public List<SimEvent> Events { get; private set; } = new List<SimEvent>();
        public List<SimParticle> Particles { get; private set; } = new List<SimParticle>();

        public float Duration { get; private set; } = 1.0f;
        public bool Infinite { get; private set; }
        public int LoopCount { get; private set; } = 1;
        public float Tail { get; private set; } //how long the last particles live after the last event
        public float PreUpdateTime { get; private set; }

        public bool Loop = false; //wrap at the end of the effect instead of letting the particles die out
        public bool PreUpdate = true;
        public bool Gravity = true;
        public float Time { get; private set; } //playhead, 0 .. TimelineLength
        public int Seed = 12345;

        private Random rng = new Random(12345);
        private double gameplayTimeAccumulator;

        public ParticleSimulation(YptFile ypt, ParticleEffectRule effect)
        {
            Ypt = ypt;
            Effect = effect;
            Rebuild();
            Loop = Infinite;
        }

        /// <summary>The length of the timeline in seconds: the effect itself plus the time its last particles need to fade out.</summary>
        public float TimelineLength
        {
            get
            {
                if (Loop || Infinite) return Duration;
                return Duration * Math.Max(1, LoopCount) + Tail;
            }
        }

        /// <summary>Reads the effect again (after the user changed something). Mute / solo flags are kept.</summary>
        public void Rebuild()
        {
            var old = Events.ToDictionary(e => e.Index, e => e);
            Events = new List<SimEvent>();
            if (Effect == null) return;

            float dmin = Effect.DurationMin, dmax = Effect.DurationMax;
            Duration = (dmin + dmax) * 0.5f;
            if (Duration < 0.05f) Duration = Math.Max(0.05f, Math.Max(dmin, dmax));
            if (Duration < 0.05f) Duration = 1.0f;
            Infinite = (Effect.NumLoops < 0);
            LoopCount = Math.Max(1, Effect.NumLoops);
            PreUpdateTime = Math.Max(0, Effect.PreUpdateTime);

            var evs = Effect.EventEmitters?.data_items;
            int n = Effect.EventEmittersCount;
            Tail = 0;
            for (int i = 0; (evs != null) && (i < n) && (i < evs.Length); i++)
            {
                var ev = evs[i];
                if (ev == null) continue;
                var se = new SimEvent();
                se.Index = i;
                se.Event = ev;
                se.Emitter = ev.EmitterRule;
                se.Rule = ev.ParticleRule;
                se.Start = ev.StartRatio * Duration;
                se.End = ev.EndRatio * Duration;
                if (old.TryGetValue(i, out var o)) { se.Muted = o.Muted; se.Solo = o.Solo; }

                var beh = se.Rule?.AllBehaviours?.data_items;
                if (beh != null)
                {
                    foreach (var b in beh)
                    {
                        if (b is ParticleBehaviourAcceleration) se.Accel = (ParticleBehaviourAcceleration)b;
                        else if (b is ParticleBehaviourNoise) se.Noise = (ParticleBehaviourNoise)b;
                        else if (b is ParticleBehaviourRotation) se.Rot = (ParticleBehaviourRotation)b;
                        else if (b is ParticleBehaviourSize) se.Size = (ParticleBehaviourSize)b;
                        else if (b is ParticleBehaviourColour) se.Colour = (ParticleBehaviourColour)b;
                        else if (b is ParticleBehaviourAnimateTexture) se.Anim = (ParticleBehaviourAnimateTexture)b;
                        else if (b is ParticleBehaviourSprite) se.Sprite = (ParticleBehaviourSprite)b;
                        else if (b is ParticleBehaviourDampening) se.Damp = (ParticleBehaviourDampening)b;
                    }
                }
                Events.Add(se);

                var life = EmitterProp(se.Emitter, "particleLife");
                float maxlife = 0;
                var vals = life?.Values?.data_items;
                if (vals != null) foreach (var v in vals) maxlife = Math.Max(maxlife, Math.Max(v.KeyframeValue.X, v.KeyframeValue.Y));
                Tail = Math.Max(Tail, maxlife);
            }
            Tail = Math.Min(Tail, 30.0f);
        }

        public static ParticleKeyframeProp EmitterProp(ParticleEmitterRule e, string part)
        {
            var kp = e?.KeyframeProps;
            if (kp == null) return null;
            foreach (var k in kp)
            {
                if ((k != null) && k.Name.ToString().IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return k;
            }
            return null;
        }

        private bool EventActive(SimEvent e)
        {
            if (e.Muted) return false;
            bool anySolo = false;
            foreach (var x in Events) if (x.Solo) { anySolo = true; break; }
            return !anySolo || e.Solo;
        }

        public void Reset()
        {
            Particles.Clear();
            Time = 0;
            rng = new Random(Seed);
            foreach (var e in Events) { e.SpawnAccumulator = 0; e.Spawned = 0; }

            if (PreUpdate && (PreUpdateTime > 0) && (Infinite || Loop))
            {
                //start with the effect already running, like in the game
                bool wasLoop = Loop;
                Loop = true;
                float pt = Math.Min(PreUpdateTime, Duration * 4.0f);
                for (float t = 0; t < pt; t += Step) Advance(Step, false);
                Loop = wasLoop;
                Time = 0;
                foreach (var e in Events) { e.SpawnAccumulator = 0; }
            }
        }

        public void SeekTo(float t)
        {
            Reset();
            t = Math.Max(0, Math.Min(t, TimelineLength));
            float step = Step;
            while (Time + step <= t + 1e-5f) Advance(step, false);
        }

        /// <summary>Advances the simulation by dt seconds (in fixed steps).</summary>
        public void Advance(float dt, bool accumulate = true)
        {
            if (!accumulate)
            {
                StepOnce(dt);
                return;
            }
            gameplayTimeAccumulator += dt;
            int guard = 0;
            while ((gameplayTimeAccumulator >= Step) && (guard++ < 600))
            {
                StepOnce(Step);
                gameplayTimeAccumulator -= Step;
            }
        }

        private void StepOnce(float dt)
        {
            Time += dt;
            if (Loop || Infinite)
            {
                if (Time >= Duration)
                {
                    Time -= Duration;
                    foreach (var e in Events) e.SpawnAccumulator = 0;
                }
            }
            else
            {
                float total = Duration * Math.Max(1, LoopCount) + Tail;
                if (Time > total) Time = total;
            }

            //emit
            float cyc = Time;
            int cycleIndex = 0;
            if (!(Loop || Infinite) && (LoopCount > 1))
            {
                cycleIndex = (int)(Time / Duration);
                cyc = Time - cycleIndex * Duration;
            }
            bool emitting = Loop || Infinite || (cycleIndex < Math.Max(1, LoopCount));
            if (emitting && !(Time >= Duration * Math.Max(1, LoopCount) && !(Loop || Infinite)))
            {
                foreach (var e in Events)
                {
                    if (!EventActive(e) || (e.Emitter == null) || (e.Rule == null)) continue;
                    if ((cyc < e.Start) || (cyc > e.End))
                    {
                        e.SpawnAccumulator = 0;
                        continue;
                    }
                    float span = Math.Max(1e-4f, e.End - e.Start);
                    float evR = Math.Min(1.0f, (cyc - e.Start) / span);
                    var rate = Kf.Sample(EmitterProp(e.Emitter, "spawnRateOverTime"), evR, Vector4.Zero);
                    float spawnRate = (rate.X + rate.Y) * 0.5f;
                    var pb = Kf.Sample(EmitterProp(e.Emitter, "playbackRateScalar"), evR, Vector4.One);
                    float playback = (pb.X > 0) ? pb.X : 1.0f;
                    e.SpawnAccumulator += spawnRate * dt * playback;
                    while ((e.SpawnAccumulator >= 1.0) && (Particles.Count < MaxParticles))
                    {
                        e.SpawnAccumulator -= 1.0;
                        Spawn(e, evR);
                    }
                    if (e.SpawnAccumulator > 1000) e.SpawnAccumulator = 0;
                }
            }

            //update
            for (int i = Particles.Count - 1; i >= 0; i--)
            {
                var p = Particles[i];
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    Particles[i] = Particles[Particles.Count - 1];
                    Particles.RemoveAt(Particles.Count - 1);
                    continue;
                }
                UpdateParticle(p, dt);
            }
        }

        private float Rnd() { return (float)rng.NextDouble(); }

        private Vector3 SampleDomain(ParticleDomain d, float evR, out bool valid)
        {
            valid = false;
            if (d == null) return Vector3.Zero;
            var pos = Kf.XYZ(Kf.Sample(d.PositionKFP, evR, Vector4.Zero));
            var outer = Kf.XYZ(Kf.Sample(d.SizeOuterKFP, evR, Vector4.Zero));
            var inner = Kf.XYZ(Kf.Sample(d.SizeInnerKFP, evR, Vector4.Zero));
            var rot = Kf.XYZ(Kf.Sample(d.RotationKFP, evR, Vector4.Zero));
            valid = Kf.Has(d.PositionKFP) || Kf.Has(d.SizeOuterKFP);

            Vector3 p = Vector3.Zero;
            switch (d.DomainType)
            {
                case ParticleDomainType.Sphere:
                    {
                        Vector3 dir;
                        do { dir = new Vector3(Rnd() * 2 - 1, Rnd() * 2 - 1, Rnd() * 2 - 1); } while (dir.LengthSquared() > 1.0f);
                        p = dir * outer * 0.5f;
                        break;
                    }
                case ParticleDomainType.Cylinder:
                    {
                        float a = Rnd() * (float)Math.PI * 2;
                        float r = (float)Math.Sqrt(Rnd());
                        p = new Vector3((float)Math.Cos(a) * r * outer.X * 0.5f, (float)Math.Sin(a) * r * outer.Y * 0.5f, (Rnd() - 0.5f) * outer.Z);
                        break;
                    }
                case ParticleDomainType.Attractor:
                    break;
                default: //box
                    {
                        bool hasInner = (inner.X > 0) || (inner.Y > 0) || (inner.Z > 0);
                        for (int tries = 0; tries < 8; tries++)
                        {
                            p = new Vector3((Rnd() - 0.5f) * outer.X, (Rnd() - 0.5f) * outer.Y, (Rnd() - 0.5f) * outer.Z);
                            if (!hasInner) break;
                            bool inside = (Math.Abs(p.X) < inner.X * 0.5f) && (Math.Abs(p.Y) < inner.Y * 0.5f) && (Math.Abs(p.Z) < inner.Z * 0.5f);
                            if (!inside) break;
                        }
                        break;
                    }
            }
            if ((rot.X != 0) || (rot.Y != 0) || (rot.Z != 0))
            {
                const float d2r = (float)(Math.PI / 180.0);
                var m = MathCompat.RotationX(rot.X * d2r) * MathCompat.RotationY(rot.Y * d2r) * MathCompat.RotationZ(rot.Z * d2r);
                p = MathCompat.TransformNormal(p, m);
            }
            return pos + p;
        }

        private void Spawn(SimEvent e, float evR)
        {
            var p = new SimParticle();
            p.Event = e;
            p.R0 = Rnd(); p.R1 = Rnd(); p.R2 = Rnd(); p.R3 = Rnd(); p.R4 = Rnd(); p.R5 = Rnd();
            p.NoisePhase = new Vector3(Rnd() * 6.2832f, Rnd() * 6.2832f, Rnd() * 6.2832f);

            var life = Kf.Sample(EmitterProp(e.Emitter, "particleLife"), evR, new Vector4(1, 1, 0, 0));
            p.Life = Math.Max(0.02f, life.X + (life.Y - life.X) * Rnd());

            bool ok;
            var cd = e.Emitter.CreationDomainObj;
            var cp = SampleDomain(cd, evR, out ok);
            p.Pos = cp;

            var td = e.Emitter.TargetDomainObj;
            if (td != null)
            {
                var tp = SampleDomain(td, evR, out ok);
                if (ok)
                {
                    var speed = Kf.Sample(EmitterProp(e.Emitter, "speedScalar"), evR, Vector4.One);
                    float sc = (speed.X != 0) ? speed.X : 1.0f;
                    p.Vel = ((td.IsPointRelative != 0) ? tp : (tp - cp)) * sc;
                }
            }

            if (e.Rot != null)
            {
                float a0 = Kf.Sample(e.Rot.InitialAngleMinKFP, 0, Vector4.Zero).X;
                float a1 = Kf.Sample(e.Rot.InitialAngleMaxKFP, 0, Vector4.Zero).X;
                p.Angle = a0 + (a1 - a0) * p.R2;
            }

            int fmin = (int)e.Rule.TexFrameIDMin, fmax = (int)e.Rule.TexFrameIDMax;
            if (fmax < fmin) fmax = fmin;
            p.Frame = fmin + (int)(Rnd() * (fmax - fmin + 1));
            if (p.Frame > fmax) p.Frame = fmax;

            UpdateParticle(p, 0);
            Particles.Add(p);
        }

        private void UpdateParticle(SimParticle p, float dt)
        {
            var e = p.Event;
            float t = p.Ratio;

            //forces
            var acc = Vector3.Zero;
            if (e.Accel != null)
            {
                var a0 = Kf.XYZ(Kf.Sample(e.Accel.XYZMinKFP, t, Vector4.Zero));
                var a1 = Kf.XYZ(Kf.Sample(e.Accel.XYZMaxKFP, t, Vector4.Zero));
                acc = a0 + (a1 - a0) * p.R4;
                if ((e.Accel.EnableGravity != 0) && Gravity) acc += new Vector3(0, 0, -9.81f);
            }
            if (dt > 0)
            {
                if (e.Damp != null)
                {
                    var d0 = Kf.XYZ(Kf.Sample(e.Damp.XYZMinKFP, t, Vector4.Zero));
                    var d1 = Kf.XYZ(Kf.Sample(e.Damp.XYZMaxKFP, t, Vector4.Zero));
                    var d = d0 + (d1 - d0) * p.R4;
                    p.Vel = new Vector3(p.Vel.X * (1 - Math.Min(1, d.X * dt)), p.Vel.Y * (1 - Math.Min(1, d.Y * dt)), p.Vel.Z * (1 - Math.Min(1, d.Z * dt)));
                }
                p.Vel += acc * dt;
                var move = p.Vel;
                if (e.Noise != null)
                {
                    var n0 = Kf.XYZ(Kf.Sample(e.Noise.VelNoiseMinKFP, t, Vector4.Zero));
                    var n1 = Kf.XYZ(Kf.Sample(e.Noise.VelNoiseMaxKFP, t, Vector4.Zero));
                    var nm = n0 + (n1 - n0) * p.R5;
                    float ph = p.Age * 2.3f;
                    var nz = new Vector3((float)Math.Sin(ph + p.NoisePhase.X), (float)Math.Sin(ph * 1.31f + p.NoisePhase.Y), (float)Math.Sin(ph * 0.87f + p.NoisePhase.Z));
                    move += nz * nm;
                }
                p.Pos += move * dt;

                //rotation
                if (e.Rot != null)
                {
                    float r0 = Kf.Sample(e.Rot.AngleMinKFP, t, Vector4.Zero).X;
                    float r1 = Kf.Sample(e.Rot.AngleMaxKFP, t, Vector4.Zero).X;
                    float rs = r0 + (r1 - r0) * p.R3;
                    if (e.Rot.AccumulateAngle != 0) p.Angle += rs * dt; else p.Angle += rs * dt;
                }

                //texture animation
                if (e.Anim != null)
                {
                    int last = Math.Max(e.Anim.LastFrameID, (int)e.Rule.TexFrameIDMin);
                    if (e.Anim.IsScaledOverParticleLife != 0)
                    {
                        p.Frame = (int)(e.Rule.TexFrameIDMin + (last - e.Rule.TexFrameIDMin) * t);
                    }
                    else
                    {
                        float rate = Kf.Sample(e.Anim.AnimRateKFP, t, Vector4.Zero).X;
                        p.Frame += rate * dt;
                        int cnt = last - (int)e.Rule.TexFrameIDMin + 1;
                        if (cnt > 0)
                        {
                            if (e.Anim.IsHeldOnLastFrame != 0) p.Frame = Math.Min(p.Frame, last);
                            else if (p.Frame > last) p.Frame = e.Rule.TexFrameIDMin + ((p.Frame - e.Rule.TexFrameIDMin) % cnt);
                        }
                    }
                }
            }

            //look
            float w = 0.5f, h = 0.5f;
            if (e.Size != null)
            {
                var s0 = Kf.Sample(e.Size.WhdMinKFP, t, new Vector4(0.5f, 0.5f, 0.5f, 0));
                var s1 = Kf.Sample(e.Size.WhdMaxKFP, t, new Vector4(0.5f, 0.5f, 0.5f, 0));
                var s = MathCompat.Lerp(s0, s1, p.R0);
                w = s.X; h = s.Y;
                if ((e.Size.IsProportional != 0) || (h <= 0)) h = w;
                var scale = Kf.Sample(e.Size.TblrScalarKFP, t, Vector4.One);
                if (scale.X > 0) { w *= scale.X; h *= scale.X; }
            }
            p.Width = w;
            p.Height = h;

            var col = new Vector4(1, 1, 1, 1);
            if (e.Colour != null)
            {
                var c0 = Kf.Sample(e.Colour.RGBAMinKFP, t, new Vector4(1, 1, 1, 1));
                var c1 = (e.Colour.RGBAMaxEnable != 0) ? Kf.Sample(e.Colour.RGBAMaxKFP, t, c0) : c0;
                col = MathCompat.Lerp(c0, c1, p.R1);
                if (Kf.Has(e.Colour.EmissiveIntensityKFP))
                {
                    float em = Kf.Sample(e.Colour.EmissiveIntensityKFP, t, Vector4.One).X;
                    if (em > 0) { col.X *= em; col.Y *= em; col.Z *= em; }
                }
            }
            p.Colour = col;
        }

        /// <summary>Particles by event index, for the "who is alive" counters.</summary>
        public int CountAlive(SimEvent e)
        {
            int n = 0;
            foreach (var p in Particles) if (p.Event == e) n++;
            return n;
        }
    }
}
