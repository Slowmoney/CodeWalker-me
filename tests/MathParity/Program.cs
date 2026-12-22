// MathParity: the math CodeWalker used from SharpDX against what replaced it (System.Numerics + CodeWalker.Mathematics).
// Each case feeds the same seeded random inputs (plus edge values) through one operation and hashes the bits of every result.
//   MathParity            compare every case with expected.txt; exit code = number of cases that differ
//   MathParity dump CASE  print the case's results one per line (hex bits) to diff against the SharpDX recorder
// The SharpDX side is this same file compiled with SHARPDX defined, in a throwaway project that references
// SharpDX.Mathematics 4.2.0 (no project in this repository references SharpDX any more): `record` there prints expected.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
#if SHARPDX
using SharpDX;
using V2 = SharpDX.Vector2;
using V3 = SharpDX.Vector3;
using V4 = SharpDX.Vector4;
using Q = SharpDX.Quaternion;
using M = SharpDX.Matrix;
using P = SharpDX.Plane;
using M3 = SharpDX.Matrix3x3;
using BB = SharpDX.BoundingBox;
using BS = SharpDX.BoundingSphere;
using R = SharpDX.Ray;
using Col = SharpDX.Color;
using Col4 = SharpDX.Color4;
#else
using CodeWalker.Mathematics;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;
using V4 = System.Numerics.Vector4;
using Q = System.Numerics.Quaternion;
using M = System.Numerics.Matrix4x4;
using P = System.Numerics.Plane;
using M3 = CodeWalker.Mathematics.Matrix3x3;
using BB = CodeWalker.Mathematics.BoundingBox;
using BS = CodeWalker.Mathematics.BoundingSphere;
using R = CodeWalker.Mathematics.Ray;
using Col = CodeWalker.Mathematics.Color;
using Col4 = CodeWalker.Mathematics.Color4;
#endif

static class Program
{
    const int N = 20000;

    static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        var cases = Cases.All();
        if (args.Length >= 2 && args[0] == "dump")
        {
            var c = cases.First(x => x.Name == args[1]);
            var h = new Hasher { Dump = Console.Out };
            c.Run(h);
            return 0;
        }
        var results = cases.Select(c => { var h = new Hasher(); c.Run(h); return (c.Name, h.Value, h.Count); }).ToList();
        if (args.Length >= 1 && args[0] == "record")
        {
            foreach (var r in results) Console.WriteLine($"{r.Name} {r.Value:x16} {r.Count}");
            return 0;
        }
        var expPath = Path.Combine(AppContext.BaseDirectory, "expected.txt");
        var exp = File.ReadAllLines(expPath).Where(l => l.Trim().Length > 0 && !l.StartsWith("#"))
            .Select(l => l.Split(' ')).ToDictionary(p => p[0], p => (p[1], p[2]));
        int fails = 0;
        foreach (var r in results)
        {
            if (!exp.TryGetValue(r.Name, out var e)) { Console.WriteLine($"MISSING {r.Name}"); fails++; continue; }
            bool ok = e.Item1 == r.Value.ToString("x16") && e.Item2 == r.Count.ToString();
            if (!ok) fails++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {r.Name}{(ok ? "" : $"  got {r.Value:x16} {r.Count}, expected {e.Item1} {e.Item2}")}");
        }
        foreach (var k in exp.Keys.Except(results.Select(r => r.Name))) { Console.WriteLine($"NOT RUN {k}"); fails++; }
        Console.WriteLine(fails == 0 ? $"ALL PASS ({results.Count} cases)" : $"{fails} FAILED");
        return fails;
    }
}

class Hasher
{
    public ulong Value = 14695981039346656037UL;
    public int Count;
    public TextWriter Dump;
    void Mix(uint v) { for (int i = 0; i < 4; i++) { Value ^= (byte)(v >> (i * 8)); Value *= 1099511628211UL; } }
    public void F(float f) { uint b = BitConverter.SingleToUInt32Bits(f); Mix(b); Count++; Dump?.WriteLine($"{Count} f {b:x8} {f.ToString("R", CultureInfo.InvariantCulture)}"); }
    public void U(uint v) { Mix(v); Count++; Dump?.WriteLine($"{Count} u {v:x8}"); }
    public void B(bool v) => U(v ? 1u : 0u);
    public void S(string s) { foreach (var ch in s) Mix(ch); Mix(0xFFFFFFFF); Count++; Dump?.WriteLine($"{Count} s {s}"); }
    public void V(V2 v) { F(v.X); F(v.Y); }
    public void V(V3 v) { F(v.X); F(v.Y); F(v.Z); }
    public void V(V4 v) { F(v.X); F(v.Y); F(v.Z); F(v.W); }
    public void V(Q q) { F(q.X); F(q.Y); F(q.Z); F(q.W); }
    public void V(P p) { F(p.Normal.X); F(p.Normal.Y); F(p.Normal.Z); F(p.D); }
    public void V(M m) { F(m.M11); F(m.M12); F(m.M13); F(m.M14); F(m.M21); F(m.M22); F(m.M23); F(m.M24); F(m.M31); F(m.M32); F(m.M33); F(m.M34); F(m.M41); F(m.M42); F(m.M43); F(m.M44); }
    public void V(M3 m) { F(m.M11); F(m.M12); F(m.M13); F(m.M21); F(m.M22); F(m.M23); F(m.M31); F(m.M32); F(m.M33); }
    public void V(BB b) { V(b.Minimum); V(b.Maximum); }
    public void V(BS s) { V(s.Center); F(s.Radius); }
}

class Case
{
    public string Name;
    public Action<Hasher> Run;
}

// inputs, the same on both sides: a seeded System.Random per case and a fixed list of edge values
class Gen
{
    readonly Random r;
    int k;
    static readonly float[] Edge = { 0f, -0f, 1f, -1f, 0.5f, 1e-7f, -1e-7f, 1e-6f, 2e-6f, 1e-30f, 1e10f, -1e10f, 65504f, 65519f, 65520f, 70000f, 6.1e-5f, 5.96e-8f, 2.98e-8f, 3e-8f, float.Epsilon, float.MaxValue, 3.14159265f, 100f };
    public Gen(string seed) { r = new Random(seed.Aggregate(17, (a, c) => a * 31 + c)); }
    public float F(float range = 100f) { k++; if (k % 37 == 0) return Edge[r.Next(Edge.Length)] * (r.Next(2) == 0 ? 1 : -1); return (float)(r.NextDouble() * 2 - 1) * range; }
    public float Pos(float lo, float hi) => lo + (float)r.NextDouble() * (hi - lo);
    public float Angle() => (float)(r.NextDouble() * 4 - 2) * 3.14159265f;
    public int I(int n) => r.Next(n);
    public V2 V2(float range = 100f) => new V2(F(range), F(range));
    public V3 V3(float range = 100f) => new V3(F(range), F(range), F(range));
    public V4 V4(float range = 100f) => new V4(F(range), F(range), F(range), F(range));
    public Q Q() => new Q(F(1), F(1), F(1), F(1));
    public M M(float range = 10f)
    {
        var m = new M();
        m.M11 = F(range); m.M12 = F(range); m.M13 = F(range); m.M14 = F(range);
        m.M21 = F(range); m.M22 = F(range); m.M23 = F(range); m.M24 = F(range);
        m.M31 = F(range); m.M32 = F(range); m.M33 = F(range); m.M34 = F(range);
        m.M41 = F(range); m.M42 = F(range); m.M43 = F(range); m.M44 = F(range);
        return m;
    }
    // an affine transform (scale, rotation, translation) built element by element, so neither library builds it
    public M Affine()
    {
        var m = M(1);
        m.M14 = 0; m.M24 = 0; m.M34 = 0; m.M44 = 1;
        m.M41 = F(); m.M42 = F(); m.M43 = F();
        return m;
    }
    public BB Box(float range = 100f)
    {
        var a = V3(range); var b = new V3(Pos(0, range), Pos(0, range), Pos(0, range));
        return new BB(a, a + b);
    }
    public BS Sphere(float range = 100f) => new BS(V3(range), Pos(0, range * 0.5f));
}

static class Cases
{
    const int N = 20000;

    static Case C(string name, Action<Hasher, Gen> body) => new Case { Name = name, Run = h => body(h, new Gen(name)) };

#if SHARPDX
    // ---- SharpDX side ----
    static ushort HalfPack(float f) => new SharpDX.Half(f).RawValue;
    static float HalfUnpack(ushort u) { var h = new SharpDX.Half(); h.RawValue = u; return (float)h; }
    static V3 Normalize(V3 v) => V3.Normalize(v);
    static V2 Normalize(V2 v) => V2.Normalize(v);
    static V4 Normalize(V4 v) => V4.Normalize(v);
    static Q Normalize(Q q) => Q.Normalize(q);
    static P Normalize(P p) => P.Normalize(p);
    static void NormalizeInPlace(ref V3 v) => v.Normalize();
    static V2 Lerp(V2 a, V2 b, float t) => V2.Lerp(a, b, t);
    static V3 Lerp(V3 a, V3 b, float t) => V3.Lerp(a, b, t);
    static V4 Lerp(V4 a, V4 b, float t) => V4.Lerp(a, b, t);
    static V3 Clamp(V3 v, V3 a, V3 b) => V3.Clamp(v, a, b);
    static V3 Min(V3 a, V3 b) => V3.Min(a, b);
    static V3 Max(V3 a, V3 b) => V3.Max(a, b);
    static V3 Reflect(V3 a, V3 n) => V3.Reflect(a, n);
    static V3 TransformCoordinate(V3 v, M m) => V3.TransformCoordinate(v, m);
    static V3 TransformNormal(V3 v, M m) => V3.TransformNormal(v, m);
    static V4 Transform(V3 v, M m) => V3.Transform(v, m);
    static V4 Transform(V4 v, M m) => V4.Transform(v, m);
    static V3 Transform(V3 v, Q q) => V3.Transform(v, q);
    static V3 Transform(V3 v, M3 m) => V3.Transform(v, m);
    static float Dot(V3 a, V3 b) => V3.Dot(a, b);
    static V3 Cross(V3 a, V3 b) => V3.Cross(a, b);
    static float Length(V3 a) => a.Length();
    static float LengthSquared(V3 a) => a.LengthSquared();
    static float Dot(V2 a, V2 b) => V2.Dot(a, b);
    static float Length(V2 a) => a.Length();
    static float LengthSquared(V2 a) => a.LengthSquared();
    static float Dot(Q a, Q b) => Q.Dot(a, b);
    static float Length(Q a) => a.Length();
    static float LengthSquared(Q a) => a.LengthSquared();
    static float Distance(V3 a, V3 b) => V3.Distance(a, b);
    static Q Invert(Q q) => Q.Invert(q);
    static Q Conjugate(Q q) { q.Conjugate(); return q; }
    static Q Mul(Q a, Q b) => a * b;
    static V3 Axis(Q q) => q.Axis;
    static float Angle(Q q) => q.Angle;
    static Q RotationAxis(V3 a, float ang) => Q.RotationAxis(a, ang);
    static Q RotationYawPitchRoll(float y, float p, float r) => Q.RotationYawPitchRoll(y, p, r);
    static Q RotationMatrix(M m) => Q.RotationMatrix(m);
    static Q RotationMatrix(M3 m) { Q.RotationMatrix(ref m, out var q); return q; }
    static Q QLookAtLH(V3 e, V3 t, V3 u) => Q.LookAtLH(e, t, u);
    static Q QLookAtRH(V3 e, V3 t, V3 u) => Q.LookAtRH(e, t, u);
    static Q RotationLookAtLH(V3 f, V3 u) => Q.RotationLookAtLH(f, u);
    static Q RotationLookAtRH(V3 f, V3 u) => Q.RotationLookAtRH(f, u);
    static Q Slerp(Q a, Q b, float t) => Q.Slerp(a, b, t);
    static M Invert(M m) => M.Invert(m);
    static M Transpose(M m) => M.Transpose(m);
    static M Mul(M a, M b) => a * b;
    static bool Decompose(M m, out V3 s, out Q r, out V3 t) => m.Decompose(out s, out r, out t);
    static M Scaling(V3 s) => M.Scaling(s);
    static M Translation(V3 t) => M.Translation(t);
    static M RotationX(float a) => M.RotationX(a);
    static M RotationY(float a) => M.RotationY(a);
    static M RotationZ(float a) => M.RotationZ(a);
    static M RotationQuaternion(Q q) => M.RotationQuaternion(q);
    static M Affine(float s, Q r, V3 t) => M.AffineTransformation(s, r, t);
    static M Transformation(V3 sc, Q sr, V3 s, V3 rc, Q r, V3 t) => M.Transformation(sc, sr, s, rc, r, t);
    static M LookAtLH(V3 e, V3 t, V3 u) => M.LookAtLH(e, t, u);
    static M LookAtRH(V3 e, V3 t, V3 u) => M.LookAtRH(e, t, u);
    static M OrthoLH(float w, float h, float n, float f) => M.OrthoLH(w, h, n, f);
    static M OrthoRH(float w, float h, float n, float f) => M.OrthoRH(w, h, n, f);
    static M OrthoOffCenterLH(float l, float r, float b, float t, float n, float f) => M.OrthoOffCenterLH(l, r, b, t, n, f);
    static M OrthoOffCenterRH(float l, float r, float b, float t, float n, float f) => M.OrthoOffCenterRH(l, r, b, t, n, f);
    static M PerspectiveFovLH(float fov, float a, float n, float f) => M.PerspectiveFovLH(fov, a, n, f);
    static M PerspectiveFovRH(float fov, float a, float n, float f) => M.PerspectiveFovRH(fov, a, n, f);
    static M3 M3RotationZ(float a) => M3.RotationZ(a);
    static M3 M3LookAtLH(V3 e, V3 t, V3 u) => M3.LookAtLH(e, t, u);
    static M3 M3LookAtRH(V3 e, V3 t, V3 u) => M3.LookAtRH(e, t, u);
    static P PlaneFromPointNormal(V3 p, V3 n) => new P(p, n);
    static P PlaneFromPoints(V3 a, V3 b, V3 c) => new P(a, b, c);
    static float DotCoordinate(P p, V3 v) { P.DotCoordinate(ref p, ref v, out float r); return r; }
    static void ClosestPointPointTriangle(V3 p, V3 a, V3 b, V3 c, out V3 r) => Collision.ClosestPointPointTriangle(ref p, ref a, ref b, ref c, out r);
    static bool NearEqual(float a, float b) => MathUtil.NearEqual(a, b);
    static bool Eq(V2 a, V2 b) => a == b;
    static bool Eq(V3 a, V3 b) => a == b;
    static bool Eq(V4 a, V4 b) => a == b;
    static bool Eq(Q a, Q b) => a == b;
    static bool Eq(M a, M b) => a == b;
    static bool Eq(BB a, BB b) => a == b;
    static bool Eq(BS a, BS b) => a == b;
    static bool IsZero(V3 v) => v.IsZero;
    static string Text(V2 v) => v.ToString();
    static string Text(V3 v) => v.ToString();
    static string Text(V4 v) => v.ToString();
    static string Text(Q q) => q.ToString();
    static string Text(M m) => m.ToString();
    static V3 CameraForwardRH() => V3.ForwardRH;
    static V3 CameraForwardLH() => V3.ForwardLH;
    static V3 Up() => V3.Up;
    static V3 Right() => V3.Right;
#else
    // ---- System.Numerics + CodeWalker.Mathematics side ----
    static ushort HalfPack(float f) => new CodeWalker.Mathematics.Half(f).RawValue;
    static float HalfUnpack(ushort u) => (float)new CodeWalker.Mathematics.Half(u);
    static V3 Normalize(V3 v) => MathCompat.Normalize(v);
    static V2 Normalize(V2 v) => MathCompat.Normalize(v);
    static V4 Normalize(V4 v) => MathCompat.Normalize(v);
    static Q Normalize(Q q) => MathCompat.Normalize(q);
    static P Normalize(P p) => MathCompat.Normalize(p);
    static void NormalizeInPlace(ref V3 v) => v.Normalize();
    static V2 Lerp(V2 a, V2 b, float t) => MathCompat.Lerp(a, b, t);
    static V3 Lerp(V3 a, V3 b, float t) => MathCompat.Lerp(a, b, t);
    static V4 Lerp(V4 a, V4 b, float t) => MathCompat.Lerp(a, b, t);
    static V3 Clamp(V3 v, V3 a, V3 b) => MathCompat.Clamp(v, a, b);
    static V3 Min(V3 a, V3 b) => MathCompat.Min(a, b);
    static V3 Max(V3 a, V3 b) => MathCompat.Max(a, b);
    static V3 Reflect(V3 a, V3 n) => MathCompat.Reflect(a, n);
    static V3 TransformCoordinate(V3 v, M m) => MathCompat.TransformCoordinate(v, m);
    static V3 TransformNormal(V3 v, M m) => MathCompat.TransformNormal(v, m);
    static V4 Transform(V3 v, M m) => MathCompat.Transform(v, m);
    static V4 Transform(V4 v, M m) => MathCompat.Transform(v, m);
    static V3 Transform(V3 v, Q q) => MathCompat.Transform(v, q);
    static V3 Transform(V3 v, M3 m) => M3.Transform(v, m);
    static float Dot(V3 a, V3 b) => MathCompat.Dot(a, b);
    static V3 Cross(V3 a, V3 b) => V3.Cross(a, b);
    static float Length(V3 a) => a.Length();
    static float LengthSquared(V3 a) => a.LengthSquared();
    static float Dot(V2 a, V2 b) => MathCompat.Dot(a, b);
    static float Length(V2 a) => a.Length();
    static float LengthSquared(V2 a) => a.LengthSquared();
    static float Dot(Q a, Q b) => MathCompat.Dot(a, b);
    static float Length(Q a) => MathCompat.Length(a);
    static float LengthSquared(Q a) => MathCompat.LengthSquared(a);
    static float Distance(V3 a, V3 b) => V3.Distance(a, b);
    static Q Invert(Q q) => MathCompat.Invert(q);
    static Q Conjugate(Q q) { q.Conjugate(); return q; }
    static Q Mul(Q a, Q b) => a * b;
    static V3 Axis(Q q) => q.Axis();
    static float Angle(Q q) => q.Angle();
    static Q RotationAxis(V3 a, float ang) => MathCompat.RotationAxis(a, ang);
    static Q RotationYawPitchRoll(float y, float p, float r) => MathCompat.RotationYawPitchRoll(y, p, r);
    static Q RotationMatrix(M m) => MathCompat.RotationMatrix(m);
    static Q RotationMatrix(M3 m) => MathCompat.RotationMatrix(m);
    static Q QLookAtLH(V3 e, V3 t, V3 u) => MathCompat.LookAtLH(e, t, u);
    static Q QLookAtRH(V3 e, V3 t, V3 u) => MathCompat.LookAtRH(e, t, u);
    static Q RotationLookAtLH(V3 f, V3 u) => MathCompat.RotationLookAtLH(f, u);
    static Q RotationLookAtRH(V3 f, V3 u) => MathCompat.RotationLookAtRH(f, u);
    static Q Slerp(Q a, Q b, float t) => MathCompat.Slerp(a, b, t);
    static M Invert(M m) => MathCompat.Invert(m);
    static M Transpose(M m) => M.Transpose(m);
    static M Mul(M a, M b) => a * b;
    static bool Decompose(M m, out V3 s, out Q r, out V3 t) => m.Decompose(out s, out r, out t);
    static M Scaling(V3 s) => MathCompat.Scaling(s);
    static M Translation(V3 t) => MathCompat.Translation(t);
    static M RotationX(float a) => MathCompat.RotationX(a);
    static M RotationY(float a) => MathCompat.RotationY(a);
    static M RotationZ(float a) => MathCompat.RotationZ(a);
    static M RotationQuaternion(Q q) => MathCompat.RotationQuaternion(q);
    static M Affine(float s, Q r, V3 t) => MathCompat.AffineTransformation(s, r, t);
    static M Transformation(V3 sc, Q sr, V3 s, V3 rc, Q r, V3 t) => MathCompat.Transformation(sc, sr, s, rc, r, t);
    static M LookAtLH(V3 e, V3 t, V3 u) => MathCompat.MatrixLookAtLH(e, t, u);
    static M LookAtRH(V3 e, V3 t, V3 u) => MathCompat.MatrixLookAtRH(e, t, u);
    static M OrthoLH(float w, float h, float n, float f) => MathCompat.OrthoLH(w, h, n, f);
    static M OrthoRH(float w, float h, float n, float f) => MathCompat.OrthoRH(w, h, n, f);
    static M OrthoOffCenterLH(float l, float r, float b, float t, float n, float f) => MathCompat.OrthoOffCenterLH(l, r, b, t, n, f);
    static M OrthoOffCenterRH(float l, float r, float b, float t, float n, float f) => MathCompat.OrthoOffCenterRH(l, r, b, t, n, f);
    static M PerspectiveFovLH(float fov, float a, float n, float f) => MathCompat.PerspectiveFovLH(fov, a, n, f);
    static M PerspectiveFovRH(float fov, float a, float n, float f) => MathCompat.PerspectiveFovRH(fov, a, n, f);
    static M3 M3RotationZ(float a) => M3.RotationZ(a);
    static M3 M3LookAtLH(V3 e, V3 t, V3 u) => M3.LookAtLH(e, t, u);
    static M3 M3LookAtRH(V3 e, V3 t, V3 u) => M3.LookAtRH(e, t, u);
    static P PlaneFromPointNormal(V3 p, V3 n) => MathCompat.PlaneFromPointNormal(p, n);
    static P PlaneFromPoints(V3 a, V3 b, V3 c) => MathCompat.PlaneFromPoints(a, b, c);
    static float DotCoordinate(P p, V3 v) => MathCompat.DotCoordinate(p, v);
    static void ClosestPointPointTriangle(V3 p, V3 a, V3 b, V3 c, out V3 r) => Collision.ClosestPointPointTriangle(ref p, ref a, ref b, ref c, out r);
    static bool NearEqual(float a, float b) => MathUtil.NearEqual(a, b);
    static bool Eq(V2 a, V2 b) => MathCompat.NearEqual(a, b);
    static bool Eq(V3 a, V3 b) => MathCompat.NearEqual(a, b);
    static bool Eq(V4 a, V4 b) => MathCompat.NearEqual(a, b);
    static bool Eq(Q a, Q b) => MathCompat.NearEqual(a, b);
    static bool Eq(M a, M b) => MathCompat.NearEqual(a, b);
    static bool Eq(BB a, BB b) => a == b;
    static bool Eq(BS a, BS b) => a == b;
    static bool IsZero(V3 v) => MathCompat.IsZero(v);
    static string Text(V2 v) => MathCompat.ToText(v);
    static string Text(V3 v) => MathCompat.ToText(v);
    static string Text(V4 v) => MathCompat.ToText(v);
    static string Text(Q q) => MathCompat.ToText(q);
    static string Text(M m) => MathCompat.ToText(m);
    static V3 CameraForwardRH() => MathCompat.ForwardRH;
    static V3 CameraForwardLH() => MathCompat.ForwardLH;
    static V3 Up() => MathCompat.Up;
    static V3 Right() => MathCompat.Right;
#endif

    public static List<Case> All()
    {
        var l = new List<Case>();

        // ---- half ----
        l.Add(C("HalfPackRandom", (h, g) =>
        {
            var r = new Random(1234);
            var buf = new byte[4];
            for (int i = 0; i < 2000000; i++)
            {
                float f;
                if ((i & 1) == 0) { r.NextBytes(buf); f = BitConverter.ToSingle(buf, 0); }
                else f = (float)(r.NextDouble() * 2 - 1) * (float)Math.Pow(2, r.Next(-26, 17));
                h.U(HalfPack(f));
            }
        }));
        l.Add(C("HalfPackEdges", (h, g) =>
        {
            float[] e = { 0f, -0f, 1f, -1f, 65504f, 65519f, 65520f, 65536f, 1e10f, float.PositiveInfinity, float.NegativeInfinity, float.NaN, 6.1035156e-5f, 6.0975552e-5f,
                5.9604645e-8f, 2.9802322e-8f, 2.98e-8f, 3e-8f, 1e-10f, float.Epsilon, -float.Epsilon, 0.1f, 0.2f, 0.3333333f, 2049f, 2051f, 4097f, -2049f, 1.0009765625f, 1.00048828125f };
            foreach (var f in e) h.U(HalfPack(f));
            for (uint b = 0x33000000; b < 0x38800000; b += 0x1000) h.U(HalfPack(BitConverter.UInt32BitsToSingle(b))); //denormal range
            for (uint b = 0x477FE000 - 0x40000; b < 0x47800000 + 0x40000; b += 0x400) h.U(HalfPack(BitConverter.UInt32BitsToSingle(b))); //around max
        }));
        l.Add(C("HalfUnpackAll", (h, g) => { for (int u = 0; u < 65536; u++) h.F(HalfUnpack((ushort)u)); }));

        // ---- vectors ----
        l.Add(C("V3Normalize", (h, g) => { for (int i = 0; i < N; i++) { var v = g.V3(); if (i % 50 == 0) v *= 1e-7f; h.V(Normalize(v)); } h.V(Normalize(new V3())); h.V(Normalize(new V3(1e-7f, 0, 0))); }));
        l.Add(C("V3NormalizeInPlace", (h, g) => { for (int i = 0; i < N; i++) { var v = g.V3(); if (i % 50 == 0) v *= 1e-7f; NormalizeInPlace(ref v); h.V(v); } }));
        l.Add(C("V2Normalize", (h, g) => { for (int i = 0; i < N; i++) { var v = g.V2(); if (i % 50 == 0) v *= 1e-7f; h.V(Normalize(v)); } }));
        l.Add(C("V4Normalize", (h, g) => { for (int i = 0; i < N; i++) { var v = g.V4(); if (i % 50 == 0) v *= 1e-7f; h.V(Normalize(v)); } }));
        l.Add(C("VLerp", (h, g) => { for (int i = 0; i < N; i++) { float t = g.F(2); h.V(Lerp(g.V2(), g.V2(), t)); h.V(Lerp(g.V3(), g.V3(), t)); h.V(Lerp(g.V4(), g.V4(), t)); } }));
        l.Add(C("V3ClampMinMax", (h, g) => { for (int i = 0; i < N; i++) { var a = g.V3(); var b = g.V3(); h.V(Min(a, b)); h.V(Max(a, b)); h.V(Clamp(g.V3(), Min(a, b), Max(a, b))); } }));
        l.Add(C("V3Reflect", (h, g) => { for (int i = 0; i < N; i++) h.V(Reflect(g.V3(), Normalize(g.V3()))); }));
        l.Add(C("V3DotCrossLength", (h, g) => { for (int i = 0; i < N; i++) { var a = g.V3(); var b = g.V3(); h.F(Dot(a, b)); h.V(Cross(a, b)); h.F(Length(a)); h.F(Distance(a, b)); } }));
        l.Add(C("V3TransformCoordinate", (h, g) => { for (int i = 0; i < N; i++) { var m = i % 3 == 0 ? g.Affine() : g.M(); h.V(TransformCoordinate(g.V3(), m)); } }));
        l.Add(C("V3TransformNormal", (h, g) => { for (int i = 0; i < N; i++) h.V(TransformNormal(g.V3(), g.M())); }));
        l.Add(C("V3TransformToV4", (h, g) => { for (int i = 0; i < N; i++) h.V(Transform(g.V3(), g.M())); }));
        l.Add(C("V4Transform", (h, g) => { for (int i = 0; i < N; i++) h.V(Transform(g.V4(), g.M())); }));
        l.Add(C("V3TransformQuat", (h, g) => { for (int i = 0; i < N; i++) h.V(Transform(g.V3(), g.Q())); }));
        l.Add(C("V3TransformM3", (h, g) => { for (int i = 0; i < N; i++) h.V(Transform(g.V3(), M3LookAtLH(g.V3(), g.V3(), Up()))); }));
        l.Add(C("Directions", (h, g) => { h.V(Up()); h.V(Right()); h.V(CameraForwardLH()); h.V(CameraForwardRH()); }));

        // reductions the code calls straight on System.Numerics types: inputs with exact and signed zeros
        l.Add(C("Reductions", (h, g) =>
        {
            float Z(float f) => g.I(4) == 0 ? 0f : g.I(3) == 0 ? -0f : f;
            for (int i = 0; i < N; i++)
            {
                var a = new V3(Z(g.F()), Z(g.F()), Z(g.F())); var b = new V3(Z(g.F()), Z(g.F()), Z(g.F()));
                h.F(Dot(a, b)); h.F(Length(a)); h.F(LengthSquared(a)); h.F(Distance(a, b)); h.V(Cross(a, b));
                var a2 = new V2(a.X, a.Y); var b2 = new V2(b.X, b.Y);
                h.F(Dot(a2, b2)); h.F(Length(a2)); h.F(LengthSquared(a2));
                var qa = new Q(Z(g.F(1)), Z(g.F(1)), Z(g.F(1)), Z(g.F(1))); var qb = new Q(Z(g.F(1)), Z(g.F(1)), Z(g.F(1)), Z(g.F(1)));
                h.F(Dot(qa, qb)); h.F(Length(qa)); h.F(LengthSquared(qa)); h.V(Mul(qa, qb));
                var ma = g.M(); var mb = g.M(); ma.M12 = Z(ma.M12); ma.M21 = -0f; mb.M21 = Z(mb.M21); mb.M12 = 0f; h.V(Mul(ma, mb));
            }
        }));

        l.Add(C("Operators", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var a = g.V3(); var b = g.V3(); float f = g.F(10);
                h.V(a + b); h.V(a - b); h.V(a * b); h.V(a / b); h.V(a * f); h.V(f * a); h.V(a / f); h.V(-a);
                var a2 = g.V2(); var b2 = g.V2(); h.V(a2 * f); h.V(a2 / f); h.V(a2 / b2); h.V(a2 * b2);
                var a4 = g.V4(); var b4 = g.V4(); h.V(a4 * f); h.V(a4 / f); h.V(a4 / b4); h.V(a4 + b4);
                var q = g.Q(); var q2 = g.Q(); h.V(q + q2); h.V(q - q2); h.V(q * f); h.V(-q);
                var m = g.M(); var m2 = g.M(); h.V(m + m2); h.V(m - m2); h.V(m * f); h.V(-m);
            }
        }));

        // ---- quaternions ----
        l.Add(C("QNormalize", (h, g) => { for (int i = 0; i < N; i++) { var q = g.Q(); if (i % 50 == 0) q = new Q(q.X * 1e-7f, q.Y * 1e-7f, q.Z * 1e-7f, q.W * 1e-7f); h.V(Normalize(q)); } }));
        l.Add(C("QInvert", (h, g) => { for (int i = 0; i < N; i++) h.V(Invert(g.Q())); h.V(Invert(new Q(0, 0, 0, 0))); }));
        l.Add(C("QConjugateMul", (h, g) => { for (int i = 0; i < N; i++) { var a = g.Q(); h.V(Conjugate(a)); h.V(Mul(a, g.Q())); } }));
        l.Add(C("QAxisAngle", (h, g) => { for (int i = 0; i < N; i++) { var q = Normalize(g.Q()); h.V(Axis(q)); h.F(Angle(q)); } h.V(Axis(new Q(0, 0, 0, 1))); h.F(Angle(new Q(0, 0, 0, 1))); }));
        l.Add(C("QRotationAxis", (h, g) => { for (int i = 0; i < N; i++) h.V(RotationAxis(g.V3(), g.Angle())); }));
        l.Add(C("QYawPitchRoll", (h, g) => { for (int i = 0; i < N; i++) h.V(RotationYawPitchRoll(g.Angle(), g.Angle(), g.Angle())); }));
        l.Add(C("QRotationMatrix", (h, g) => { for (int i = 0; i < N; i++) { h.V(RotationMatrix(RotationQuaternion(Normalize(g.Q())))); h.V(RotationMatrix(g.M(1))); } }));
        l.Add(C("QRotationMatrix3", (h, g) => { for (int i = 0; i < N; i++) h.V(RotationMatrix(M3LookAtRH(g.V3(), g.V3(), Up()))); }));
        l.Add(C("QLookAt", (h, g) => { for (int i = 0; i < N; i++) { var e = g.V3(); var t = g.V3(); h.V(QLookAtLH(e, t, Up())); h.V(QLookAtRH(e, t, Up())); h.V(RotationLookAtLH(t, Up())); h.V(RotationLookAtRH(t, Up())); } }));
        l.Add(C("QSlerp", (h, g) => { for (int i = 0; i < N; i++) { var a = Normalize(g.Q()); var b = i % 20 == 0 ? a : Normalize(g.Q()); h.V(Slerp(a, b, g.Pos(0, 1))); } }));

        // ---- matrices ----
        l.Add(C("MInvert", (h, g) =>
        {
            for (int i = 0; i < N; i++) h.V(Invert(i % 2 == 0 ? g.M() : g.Affine()));
            var s = g.M(); s.M21 = s.M11; s.M22 = s.M12; s.M23 = s.M13; s.M24 = s.M14; h.V(Invert(s)); //singular
            h.V(Invert(new M()));
        }));
        l.Add(C("MMulTranspose", (h, g) => { for (int i = 0; i < N; i++) { var a = g.M(); h.V(Mul(a, g.M())); h.V(Transpose(a)); } }));
        l.Add(C("MDecompose", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var m = Mul(Mul(Scaling(new V3(g.Pos(0.1f, 5), g.Pos(0.1f, 5), g.Pos(0.1f, 5))), RotationQuaternion(Normalize(g.Q()))), Translation(g.V3()));
                if (i % 100 == 0) m.M11 = m.M12 = m.M13 = 0;
                h.B(Decompose(m, out var s, out var r, out var t)); h.V(s); h.V(r); h.V(t);
            }
        }));
        l.Add(C("MBuild", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                h.V(Scaling(g.V3())); h.V(Translation(g.V3()));
                h.V(RotationX(g.Angle())); h.V(RotationY(g.Angle())); h.V(RotationZ(g.Angle()));
                h.V(RotationQuaternion(g.Q()));
            }
        }));
        l.Add(C("MAffineTransformation", (h, g) => { for (int i = 0; i < N; i++) { h.V(Affine(g.Pos(0.1f, 5), Normalize(g.Q()), g.V3())); h.V(Transformation(g.V3(), Normalize(g.Q()), g.V3(5), g.V3(), Normalize(g.Q()), g.V3())); } }));
        l.Add(C("MLookAt", (h, g) => { for (int i = 0; i < N; i++) { var e = g.V3(); var t = g.V3(); h.V(LookAtLH(e, t, Up())); h.V(LookAtRH(e, t, Up())); } }));
        l.Add(C("MProjection", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                float n = g.Pos(0.01f, 10), f = n + g.Pos(1, 10000);
                h.V(OrthoLH(g.Pos(1, 1000), g.Pos(1, 1000), n, f)); h.V(OrthoRH(g.Pos(1, 1000), g.Pos(1, 1000), n, f));
                float l0 = g.F(), b0 = g.F();
                h.V(OrthoOffCenterLH(l0, l0 + g.Pos(1, 100), b0, b0 + g.Pos(1, 100), n, f)); h.V(OrthoOffCenterRH(l0, l0 + g.Pos(1, 100), b0, b0 + g.Pos(1, 100), n, f));
                h.V(PerspectiveFovLH(g.Pos(0.1f, 3), g.Pos(0.3f, 3), n, f)); h.V(PerspectiveFovRH(g.Pos(0.1f, 3), g.Pos(0.3f, 3), n, f));
            }
        }));
        l.Add(C("M3Build", (h, g) => { for (int i = 0; i < N; i++) { h.V(M3RotationZ(g.Angle())); var e = g.V3(); var t = g.V3(); h.V(M3LookAtLH(e, t, Up())); h.V(M3LookAtRH(e, t, Up())); } }));

        // ---- planes ----
        l.Add(C("Plane", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var p = PlaneFromPointNormal(g.V3(), Normalize(g.V3())); h.V(p);
                var q = PlaneFromPoints(g.V3(), g.V3(), g.V3()); h.V(q);
                h.V(Normalize(new P(g.F(), g.F(), g.F(), g.F())));
                h.F(DotCoordinate(q, g.V3()));
            }
        }));

        // ---- bounds and collision ----
        l.Add(C("RayBox", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var b = g.Box(); var pos = i % 5 == 0 ? (b.Minimum + b.Maximum) * 0.5f : g.V3(200);
                var dir = Normalize(g.V3()); if (i % 7 == 0) dir = new V3(dir.X, 0, 0); if (i % 11 == 0) dir = new V3(0, dir.Y, dir.Z);
                var r = new R(pos, dir);
                h.B(Collision.RayIntersectsBox(ref r, ref b, out float d)); h.F(d);
                h.B(Collision.RayIntersectsBox(ref r, ref b, out V3 pt)); h.V(pt);
            }
        }));
        l.Add(C("RaySphere", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var s = g.Sphere(); var r = new R(i % 5 == 0 ? s.Center : g.V3(200), Normalize(g.V3()));
                h.B(Collision.RayIntersectsSphere(ref r, ref s, out float d)); h.F(d);
                h.B(Collision.RayIntersectsSphere(ref r, ref s, out V3 pt)); h.V(pt);
            }
        }));
        l.Add(C("RayPlane", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var p = PlaneFromPointNormal(g.V3(), Normalize(g.V3())); var r = new R(g.V3(200), Normalize(g.V3()));
                if (i % 13 == 0) r = new R(r.Position, Cross(p.Normal, Right()));
                h.B(Collision.RayIntersectsPlane(ref r, ref p, out float d)); h.F(d);
                h.B(Collision.RayIntersectsPlane(ref r, ref p, out V3 pt)); h.V(pt);
            }
        }));
        l.Add(C("RayTriangle", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var a = g.V3(20); var b = g.V3(20); var c = g.V3(20);
                var target = (a + b + c) * (1f / 3f) + g.V3(10);
                var pos = g.V3(100); var r = new R(pos, Normalize(target - pos));
                h.B(Collision.RayIntersectsTriangle(ref r, ref a, ref b, ref c, out float d)); h.F(d);
                h.B(Collision.RayIntersectsTriangle(ref r, ref a, ref b, ref c, out V3 pt)); h.V(pt);
            }
        }));
        l.Add(C("BoxSphereTests", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var b1 = g.Box(); var b2 = g.Box(); var s1 = g.Sphere(); var s2 = g.Sphere(); var pt = g.V3();
                if (i % 4 == 0) { b2 = new BB(b1.Minimum + new V3(1, 1, 1), b1.Maximum - new V3(1, 1, 1)); s1 = new BS((b1.Minimum + b1.Maximum) * 0.5f, 0.5f); }
                var pl = PlaneFromPointNormal(g.V3(), Normalize(g.V3()));
                h.B(Collision.BoxIntersectsBox(ref b1, ref b2)); h.B(Collision.BoxIntersectsSphere(ref b1, ref s1)); h.B(Collision.SphereIntersectsSphere(ref s1, ref s2));
                h.U((uint)Collision.BoxContainsPoint(ref b1, ref pt)); h.U((uint)Collision.BoxContainsBox(ref b1, ref b2)); h.U((uint)Collision.BoxContainsSphere(ref b1, ref s1));
                h.U((uint)Collision.SphereContainsPoint(ref s1, ref pt)); h.U((uint)Collision.SphereContainsBox(ref s2, ref b2));
                h.U((uint)Collision.PlaneIntersectsBox(ref pl, ref b1));
                var a = g.V3(); var b = g.V3(); var c = g.V3();
                h.B(Collision.SphereIntersectsTriangle(ref s1, ref a, ref b, ref c));
            }
        }));
        l.Add(C("ClosestPointPointTriangle", (h, g) =>
        {
            for (int i = 0; i < N; i++) { var a = g.V3(20); var b = g.V3(20); var c = g.V3(20); ClosestPointPointTriangle(g.V3(40), a, b, c, out var r); h.V(r); }
        }));
        l.Add(C("BoundsBuild", (h, g) =>
        {
            var corners = new V3[8];
            for (int i = 0; i < N; i++)
            {
                var pts = new V3[1 + g.I(10)]; for (int k = 0; k < pts.Length; k++) pts[k] = g.V3();
                var b = BB.FromPoints(pts); h.V(b);
                var b2 = g.Box(); h.V(BB.Merge(b, b2));
                b2.GetCorners(corners); foreach (var c in corners) h.V(c);
                var s = g.Sphere(); h.V(BB.FromSphere(s)); h.V(BS.FromBox(b2));
            }
        }));

        // ---- equality ----
        l.Add(C("NearEqual", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                float a = g.F(), d = i % 3 == 0 ? 0 : (float)Math.Pow(10, -g.I(9)) * (g.I(2) == 0 ? 1 : -1);
                h.B(NearEqual(a, a + d));
                int ulp = g.I(8); h.B(NearEqual(a, BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(a) + ulp)));
                var v = g.V3(); var w = v + new V3(d, 0, d);
                h.B(Eq(new V2(v.X, v.Y), new V2(w.X, w.Y))); h.B(Eq(v, w)); h.B(Eq(new V4(v, 1), new V4(w, 1)));
                h.B(Eq(new Q(v.X, v.Y, v.Z, 1), new Q(w.X, w.Y, w.Z, 1)));
                var m = g.M(); var m2 = m; m2.M43 += d; h.B(Eq(m, m2));
                h.B(Eq(new BB(v, v + new V3(1, 1, 1)), new BB(w, w + new V3(1, 1, 1))));
                h.B(Eq(new BS(v, 1), new BS(w, 1)));
                h.B(IsZero(i % 5 == 0 ? new V3() : new V3(d * 1e-3f, 0, 0)));
            }
        }));

        // ---- text ----
        foreach (var culture in new[] { "", "en-US", "ru-RU" })
            l.Add(C("Text_" + (culture == "" ? "invariant" : culture), (h, g) =>
            {
                var old = Thread.CurrentThread.CurrentCulture;
                Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                try
                {
                    for (int i = 0; i < 2000; i++) { h.S(Text(g.V2())); h.S(Text(g.V3())); h.S(Text(g.V4())); h.S(Text(g.Q())); h.S(Text(g.M())); }
                }
                finally { Thread.CurrentThread.CurrentCulture = old; }
            }));

        // ---- colours ----
        l.Add(C("Color", (h, g) =>
        {
            for (int i = 0; i < N; i++)
            {
                var c = new Col(g.F(1.5f), g.F(1.5f), g.F(1.5f), g.F(1.5f));
                h.U((uint)c.ToRgba()); h.U((uint)c.ToBgra());
                uint u = (uint)g.I(int.MaxValue) * 2u + (uint)g.I(2);
                var c2 = Col.FromBgra(u); h.U((uint)c2.ToRgba()); var c3 = new Col(u); h.U((uint)c3.ToRgba());
                var c4 = Col.FromRgba(u); h.U((uint)c4.ToBgra());
                h.V(c.ToVector4()); h.V(c.ToVector3());
                var l4 = Col.Lerp(c, c2, g.Pos(0, 1)); h.U((uint)l4.ToRgba());
                var s4 = Col.Scale(c, g.Pos(0, 1)); h.U((uint)s4.ToRgba());
                Col4 f = c; h.F(f.Red); h.F(f.Green); h.F(f.Blue); h.F(f.Alpha);
                var f2 = new Col4(u); h.F(f2.Red); h.F(f2.Green); h.F(f2.Blue); h.F(f2.Alpha); h.U((uint)f2.ToRgba()); h.U((uint)f2.ToBgra());
                var f3 = new Col4(g.F(2), g.F(2), g.F(2), g.F(2)); h.U((uint)f3.ToRgba()); h.U((uint)f3.ToBgra());
                var l5 = Col4.Lerp(f2, f3, g.F(2)); h.F(l5.Red); h.F(l5.Green); h.F(l5.Blue); h.F(l5.Alpha);
                var cv = new Col(g.V3(1.2f)); h.U((uint)cv.ToRgba());
                var cb = new Col(g.I(400) - 50, g.I(400) - 50, g.I(400) - 50, g.I(400) - 50); h.U((uint)cb.ToRgba());
            }
            h.U((uint)Col.White.ToRgba()); h.U((uint)Col.Black.ToRgba()); h.U((uint)Col.Red.ToRgba()); h.U((uint)Col.DarkGray.ToRgba()); h.U((uint)Col.DimGray.ToRgba());
            h.U((uint)Col.Orange.ToRgba()); h.U((uint)Col.Yellow.ToRgba()); h.U((uint)Col.Green.ToRgba()); h.U((uint)Col.Blue.ToRgba()); h.U((uint)Col.Transparent.ToRgba());
        }));

        return l;
    }
}
