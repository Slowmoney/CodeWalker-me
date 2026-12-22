using System;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;

// Colours, bounds, rays and collision tests that SharpDX.Mathematics gave and System.Numerics lacks.
// Same member names, same field layout, same arithmetic (same operation order), so files, XML and frames stay identical.
namespace CodeWalker.Mathematics
{
    public static class MathUtil
    {
        public const float ZeroTolerance = 1e-6f;
        public const float Pi = (float)Math.PI;
        public const float TwoPi = (float)(2 * Math.PI);
        public const float PiOverTwo = (float)(Math.PI / 2);
        public const float PiOverFour = (float)(Math.PI / 4);
        public static bool IsZero(float a) => Math.Abs(a) < ZeroTolerance;
        public static bool IsOne(float a) => IsZero(a - 1.0f);
        public static bool NearEqual(float a, float b)
        {
            if (IsZero(a - b)) return true;
            int aInt = BitConverter.SingleToInt32Bits(a);
            int bInt = BitConverter.SingleToInt32Bits(b);
            if ((aInt < 0) != (bInt < 0)) return false;
            int ulp = Math.Abs(aInt - bInt);
            return ulp <= 4;
        }
        public static float DegreesToRadians(float degree) => degree * (Pi / 180.0f);
        public static float RadiansToDegrees(float radian) => radian * (180.0f / Pi);
        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static float Lerp(float from, float to, float amount) => (1 - amount) * from + amount * to;
    }

    public enum ContainmentType { Disjoint, Contains, Intersects }
    public enum PlaneIntersectionType { Back, Front, Intersecting }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Color : IEquatable<Color>
    {
        public byte R, G, B, A;

        public Color(byte value) { R = G = B = A = value; }
        public Color(float value) { R = G = B = A = ToByte(value); }
        public Color(byte red, byte green, byte blue, byte alpha) { R = red; G = green; B = blue; A = alpha; }
        public Color(byte red, byte green, byte blue) { R = red; G = green; B = blue; A = 255; }
        public Color(int red, int green, int blue, int alpha) { R = ToByte(red); G = ToByte(green); B = ToByte(blue); A = ToByte(alpha); }
        public Color(int red, int green, int blue) : this(red, green, blue, 255) { }
        public Color(float red, float green, float blue, float alpha) { R = ToByte(red); G = ToByte(green); B = ToByte(blue); A = ToByte(alpha); }
        public Color(float red, float green, float blue) { R = ToByte(red); G = ToByte(green); B = ToByte(blue); A = 255; }
        public Color(Vector4 value) { R = ToByte(value.X); G = ToByte(value.Y); B = ToByte(value.Z); A = ToByte(value.W); }
        public Color(Vector3 value, float alpha) { R = ToByte(value.X); G = ToByte(value.Y); B = ToByte(value.Z); A = ToByte(alpha); }
        public Color(Vector3 value) { R = ToByte(value.X); G = ToByte(value.Y); B = ToByte(value.Z); A = 255; }
        public Color(uint rgba) { A = (byte)((rgba >> 24) & 255); B = (byte)((rgba >> 16) & 255); G = (byte)((rgba >> 8) & 255); R = (byte)(rgba & 255); }
        public Color(int rgba) : this((uint)rgba) { }

        public byte this[int index]
        {
            get { switch (index) { case 0: return R; case 1: return G; case 2: return B; case 3: return A; } throw new ArgumentOutOfRangeException(nameof(index)); }
            set { switch (index) { case 0: R = value; break; case 1: G = value; break; case 2: B = value; break; case 3: A = value; break; default: throw new ArgumentOutOfRangeException(nameof(index)); } }
        }

        public int ToBgra() { uint value = B; value |= (uint)G << 8; value |= (uint)R << 16; value |= (uint)A << 24; return (int)value; }
        public int ToRgba() { uint value = R; value |= (uint)G << 8; value |= (uint)B << 16; value |= (uint)A << 24; return (int)value; }
        public int ToAbgr() { uint value = A; value |= (uint)B << 8; value |= (uint)G << 16; value |= (uint)R << 24; return (int)value; }
        public Vector3 ToVector3() => new Vector3(R / 255.0f, G / 255.0f, B / 255.0f);
        public Vector4 ToVector4() => new Vector4(R / 255.0f, G / 255.0f, B / 255.0f, A / 255.0f);
        public Color4 ToColor4() => new Color4(R / 255.0f, G / 255.0f, B / 255.0f, A / 255.0f);
        public byte[] ToArray() => new[] { R, G, B, A };

        public static Color FromBgra(uint color) => new Color((byte)((color >> 16) & 255), (byte)((color >> 8) & 255), (byte)(color & 255), (byte)((color >> 24) & 255));
        public static Color FromBgra(int color) => FromBgra((uint)color);
        public static Color FromRgba(uint color) => new Color(color);
        public static Color FromRgba(int color) => new Color(color);
        public static Color FromAbgr(uint color) => new Color((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);

        public static Color Lerp(Color start, Color end, float amount)
        {
            //SharpDX: MathUtil.Lerp(byte, byte, float) = (byte)((1 - amount) * from + amount * to)
            return new Color(
                (byte)MathUtil.Lerp(start.R, end.R, amount), (byte)MathUtil.Lerp(start.G, end.G, amount),
                (byte)MathUtil.Lerp(start.B, end.B, amount), (byte)MathUtil.Lerp(start.A, end.A, amount));
        }
        public static Color Scale(Color value, float scale) => new Color((byte)(value.R * scale), (byte)(value.G * scale), (byte)(value.B * scale), (byte)(value.A * scale));
        public static Color operator *(Color value, float scale) => Scale(value, scale);
        public static Color operator *(float scale, Color value) => Scale(value, scale);
        public static Color operator *(Color left, Color right) => new Color((byte)(left.R * right.R / 255.0f), (byte)(left.G * right.G / 255.0f), (byte)(left.B * right.B / 255.0f), (byte)(left.A * right.A / 255.0f));
        public static Color operator +(Color left, Color right) => new Color((byte)(left.R + right.R), (byte)(left.G + right.G), (byte)(left.B + right.B), (byte)(left.A + right.A));
        public static Color operator -(Color left, Color right) => new Color((byte)(left.R - right.R), (byte)(left.G - right.G), (byte)(left.B - right.B), (byte)(left.A - right.A));

        public static explicit operator Vector3(Color value) => value.ToVector3();
        public static explicit operator Vector4(Color value) => value.ToVector4();
        public static implicit operator Color4(Color value) => value.ToColor4();
        public static explicit operator Color(Vector3 value) => new Color(value.X, value.Y, value.Z, 1.0f);
        public static explicit operator Color(Vector4 value) => new Color(value.X, value.Y, value.Z, value.W);
        public static explicit operator Color(Color4 value) => new Color(value.Red, value.Green, value.Blue, value.Alpha);
        public static explicit operator int(Color value) => value.ToRgba();
        public static explicit operator Color(int value) => new Color(value);

        public static bool operator ==(Color left, Color right) => left.Equals(right);
        public static bool operator !=(Color left, Color right) => !left.Equals(right);
        public bool Equals(Color other) => R == other.R && G == other.G && B == other.B && A == other.A;
        public override bool Equals(object obj) => obj is Color c && Equals(c);
        public override int GetHashCode() => ToRgba();
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "A:{0} R:{1} G:{2} B:{3}", A, R, G, B);

        public static byte ToByte(float component) => ToByte((int)(component * 255.0f));
        public static byte ToByte(int value) => (byte)(value < 0 ? 0 : value > 255 ? 255 : value);

        public static readonly Color Zero = FromBgra(0x00000000);
        public static readonly Color Transparent = FromBgra(0x00000000);
        public static readonly Color White = FromBgra(0xFFFFFFFF);
        public static readonly Color Black = FromBgra(0xFF000000);
        public static readonly Color Red = FromBgra(0xFFFF0000);
        public static readonly Color Green = FromBgra(0xFF008000);
        public static readonly Color Blue = FromBgra(0xFF0000FF);
        public static readonly Color Yellow = FromBgra(0xFFFFFF00);
        public static readonly Color Cyan = FromBgra(0xFF00FFFF);
        public static readonly Color Magenta = FromBgra(0xFFFF00FF);
        public static readonly Color Orange = FromBgra(0xFFFFA500);
        public static readonly Color Purple = FromBgra(0xFF800080);
        public static readonly Color Gray = FromBgra(0xFF808080);
        public static readonly Color LightGray = FromBgra(0xFFD3D3D3);
        public static readonly Color DarkGray = FromBgra(0xFFA9A9A9);
        public static readonly Color DimGray = FromBgra(0xFF696969);
        public static readonly Color Lime = FromBgra(0xFF00FF00);
        public static readonly Color Pink = FromBgra(0xFFFFC0CB);
        public static readonly Color Brown = FromBgra(0xFFA52A2A);
        public static readonly Color SkyBlue = FromBgra(0xFF87CEEB);
        public static readonly Color DarkGreen = FromBgra(0xFF006400);
        public static readonly Color DarkRed = FromBgra(0xFF8B0000);
        public static readonly Color DarkBlue = FromBgra(0xFF00008B);
        public static readonly Color DarkOrange = FromBgra(0xFFFF8C00);
        public static readonly Color Gold = FromBgra(0xFFFFD700);
        public static readonly Color LightBlue = FromBgra(0xFFADD8E6);
        public static readonly Color LightGreen = FromBgra(0xFF90EE90);
        public static readonly Color Violet = FromBgra(0xFFEE82EE);
        public static readonly Color Silver = FromBgra(0xFFC0C0C0);
        public static readonly Color Olive = FromBgra(0xFF808000);
        public static readonly Color Teal = FromBgra(0xFF008080);
        public static readonly Color Navy = FromBgra(0xFF000080);
        public static readonly Color Maroon = FromBgra(0xFF800000);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Color4 : IEquatable<Color4>
    {
        public float Red, Green, Blue, Alpha;

        public static readonly Color4 Black = new Color4(0.0f, 0.0f, 0.0f, 1.0f);
        public static readonly Color4 White = new Color4(1.0f, 1.0f, 1.0f, 1.0f);

        public Color4(float value) { Red = Green = Blue = Alpha = value; }
        public Color4(float red, float green, float blue, float alpha) { Red = red; Green = green; Blue = blue; Alpha = alpha; }
        public Color4(Vector4 value) { Red = value.X; Green = value.Y; Blue = value.Z; Alpha = value.W; }
        public Color4(Vector3 value, float alpha) { Red = value.X; Green = value.Y; Blue = value.Z; Alpha = alpha; }
        public Color4(uint rgba)
        {
            Alpha = ((rgba >> 24) & 255) / 255.0f; Blue = ((rgba >> 16) & 255) / 255.0f;
            Green = ((rgba >> 8) & 255) / 255.0f; Red = (rgba & 255) / 255.0f;
        }
        public Color4(int rgba) : this((uint)rgba) { }
        public Color4(float[] values) { Red = values[0]; Green = values[1]; Blue = values[2]; Alpha = values[3]; }

        public float this[int index]
        {
            get { switch (index) { case 0: return Red; case 1: return Green; case 2: return Blue; case 3: return Alpha; } throw new ArgumentOutOfRangeException(nameof(index)); }
            set { switch (index) { case 0: Red = value; break; case 1: Green = value; break; case 2: Blue = value; break; case 3: Alpha = value; break; default: throw new ArgumentOutOfRangeException(nameof(index)); } }
        }

        public int ToBgra()
        {
            uint a = (uint)(Alpha * 255.0f) & 255; uint r = (uint)(Red * 255.0f) & 255;
            uint g = (uint)(Green * 255.0f) & 255; uint b = (uint)(Blue * 255.0f) & 255;
            uint value = b; value |= g << 8; value |= r << 16; value |= a << 24; return (int)value;
        }
        public int ToRgba()
        {
            uint a = (uint)(Alpha * 255.0f) & 255; uint r = (uint)(Red * 255.0f) & 255;
            uint g = (uint)(Green * 255.0f) & 255; uint b = (uint)(Blue * 255.0f) & 255;
            uint value = r; value |= g << 8; value |= b << 16; value |= a << 24; return (int)value;
        }
        public Vector3 ToVector3() => new Vector3(Red, Green, Blue);
        public Vector4 ToVector4() => new Vector4(Red, Green, Blue, Alpha);
        public float[] ToArray() => new[] { Red, Green, Blue, Alpha };

        public static Color4 Min(Color4 left, Color4 right)
        {
            return new Color4(
                (left.Red < right.Red) ? left.Red : right.Red, (left.Green < right.Green) ? left.Green : right.Green,
                (left.Blue < right.Blue) ? left.Blue : right.Blue, (left.Alpha < right.Alpha) ? left.Alpha : right.Alpha);
        }
        public static Color4 Max(Color4 left, Color4 right)
        {
            return new Color4(
                (left.Red > right.Red) ? left.Red : right.Red, (left.Green > right.Green) ? left.Green : right.Green,
                (left.Blue > right.Blue) ? left.Blue : right.Blue, (left.Alpha > right.Alpha) ? left.Alpha : right.Alpha);
        }
        public static Color4 Lerp(Color4 start, Color4 end, float amount)
        {
            return new Color4(
                MathUtil.Lerp(start.Red, end.Red, amount), MathUtil.Lerp(start.Green, end.Green, amount),
                MathUtil.Lerp(start.Blue, end.Blue, amount), MathUtil.Lerp(start.Alpha, end.Alpha, amount));
        }
        public static Color4 operator +(Color4 left, Color4 right) => new Color4(left.Red + right.Red, left.Green + right.Green, left.Blue + right.Blue, left.Alpha + right.Alpha);
        public static Color4 operator -(Color4 left, Color4 right) => new Color4(left.Red - right.Red, left.Green - right.Green, left.Blue - right.Blue, left.Alpha - right.Alpha);
        public static Color4 operator *(Color4 value, float scale) => new Color4(value.Red * scale, value.Green * scale, value.Blue * scale, value.Alpha * scale);
        public static Color4 operator *(float scale, Color4 value) => value * scale;
        public static Color4 operator *(Color4 left, Color4 right) => new Color4(left.Red * right.Red, left.Green * right.Green, left.Blue * right.Blue, left.Alpha * right.Alpha);

        public static implicit operator Vector4(Color4 value) => new Vector4(value.Red, value.Green, value.Blue, value.Alpha);
        public static explicit operator Vector3(Color4 value) => new Vector3(value.Red, value.Green, value.Blue);
        public static explicit operator Color4(Vector3 value) => new Color4(value.X, value.Y, value.Z, 1.0f);
        public static explicit operator Color4(Vector4 value) => new Color4(value.X, value.Y, value.Z, value.W);
        public static explicit operator int(Color4 value) => value.ToRgba();
        public static explicit operator Color4(int value) => new Color4(value);

        public static bool operator ==(Color4 left, Color4 right) => left.Equals(right);
        public static bool operator !=(Color4 left, Color4 right) => !left.Equals(right);
        public bool Equals(Color4 other) => Alpha == other.Alpha && Red == other.Red && Green == other.Green && Blue == other.Blue;
        public override bool Equals(object obj) => obj is Color4 c && Equals(c);
        public override int GetHashCode() => HashCode.Combine(Red, Green, Blue, Alpha);
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "Alpha:{0} Red:{1} Green:{2} Blue:{3}", Alpha, Red, Green, Blue);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct BoundingBox : IEquatable<BoundingBox>
    {
        public Vector3 Minimum, Maximum;

        public BoundingBox(Vector3 minimum, Vector3 maximum) { Minimum = minimum; Maximum = maximum; }

        public float Width => Maximum.X - Minimum.X;
        public float Height => Maximum.Y - Minimum.Y;
        public float Depth => Maximum.Z - Minimum.Z;
        public Vector3 Size => Maximum - Minimum;
        public Vector3 Center => (Maximum + Minimum) * 0.5f;

        public Vector3[] GetCorners() { var r = new Vector3[8]; GetCorners(r); return r; }
        public void GetCorners(Vector3[] corners)
        {
            corners[0] = new Vector3(Minimum.X, Maximum.Y, Maximum.Z);
            corners[1] = new Vector3(Maximum.X, Maximum.Y, Maximum.Z);
            corners[2] = new Vector3(Maximum.X, Minimum.Y, Maximum.Z);
            corners[3] = new Vector3(Minimum.X, Minimum.Y, Maximum.Z);
            corners[4] = new Vector3(Minimum.X, Maximum.Y, Minimum.Z);
            corners[5] = new Vector3(Maximum.X, Maximum.Y, Minimum.Z);
            corners[6] = new Vector3(Maximum.X, Minimum.Y, Minimum.Z);
            corners[7] = new Vector3(Minimum.X, Minimum.Y, Minimum.Z);
        }

        public bool Intersects(ref Ray ray) => Collision.RayIntersectsBox(ref ray, ref this, out float _);
        public bool Intersects(Ray ray) => Intersects(ref ray);
        public bool Intersects(ref Ray ray, out float distance) => Collision.RayIntersectsBox(ref ray, ref this, out distance);
        public bool Intersects(ref Ray ray, out Vector3 point) => Collision.RayIntersectsBox(ref ray, ref this, out point);
        public PlaneIntersectionType Intersects(ref Plane plane) => Collision.PlaneIntersectsBox(ref plane, ref this);
        public bool Intersects(ref BoundingBox box) => Collision.BoxIntersectsBox(ref this, ref box);
        public bool Intersects(BoundingBox box) => Intersects(ref box);
        public bool Intersects(ref BoundingSphere sphere) => Collision.BoxIntersectsSphere(ref this, ref sphere);
        public bool Intersects(BoundingSphere sphere) => Intersects(ref sphere);
        public ContainmentType Contains(ref Vector3 point) => Collision.BoxContainsPoint(ref this, ref point);
        public ContainmentType Contains(Vector3 point) => Contains(ref point);
        public ContainmentType Contains(ref BoundingBox box) => Collision.BoxContainsBox(ref this, ref box);
        public ContainmentType Contains(BoundingBox box) => Contains(ref box);
        public ContainmentType Contains(ref BoundingSphere sphere) => Collision.BoxContainsSphere(ref this, ref sphere);
        public ContainmentType Contains(BoundingSphere sphere) => Contains(ref sphere);

        public static BoundingBox FromPoints(Vector3[] points)
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            for (int i = 0; i < points.Length; ++i) { min = MathCompat.Min(min, points[i]); max = MathCompat.Max(max, points[i]); }
            return new BoundingBox(min, max);
        }
        public static void FromPoints(Vector3[] points, out BoundingBox result) { result = FromPoints(points); }
        public static BoundingBox FromSphere(BoundingSphere sphere)
        {
            return new BoundingBox(
                new Vector3(sphere.Center.X - sphere.Radius, sphere.Center.Y - sphere.Radius, sphere.Center.Z - sphere.Radius),
                new Vector3(sphere.Center.X + sphere.Radius, sphere.Center.Y + sphere.Radius, sphere.Center.Z + sphere.Radius));
        }
        public static void Merge(ref BoundingBox value1, ref BoundingBox value2, out BoundingBox result)
        {
            result = new BoundingBox(MathCompat.Min(value1.Minimum, value2.Minimum), MathCompat.Max(value1.Maximum, value2.Maximum));
        }
        public static BoundingBox Merge(BoundingBox value1, BoundingBox value2) { Merge(ref value1, ref value2, out var r); return r; }

        public static bool operator ==(BoundingBox left, BoundingBox right) => left.Equals(right);
        public static bool operator !=(BoundingBox left, BoundingBox right) => !left.Equals(right);
        public bool Equals(BoundingBox other) => MathCompat.NearEqual(Minimum, other.Minimum) && MathCompat.NearEqual(Maximum, other.Maximum);
        public override bool Equals(object obj) => obj is BoundingBox b && Equals(b);
        public override int GetHashCode() => HashCode.Combine(Minimum, Maximum);
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "Minimum:{0} Maximum:{1}", MathCompat.ToText(Minimum), MathCompat.ToText(Maximum));
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct BoundingSphere : IEquatable<BoundingSphere>
    {
        public Vector3 Center;
        public float Radius;

        public BoundingSphere(Vector3 center, float radius) { Center = center; Radius = radius; }

        public bool Intersects(ref Ray ray) => Collision.RayIntersectsSphere(ref ray, ref this, out float _);
        public bool Intersects(ref Ray ray, out float distance) => Collision.RayIntersectsSphere(ref ray, ref this, out distance);
        public bool Intersects(ref Ray ray, out Vector3 point) => Collision.RayIntersectsSphere(ref ray, ref this, out point);
        public bool Intersects(ref BoundingBox box) => Collision.BoxIntersectsSphere(ref box, ref this);
        public bool Intersects(BoundingBox box) => Intersects(ref box);
        public bool Intersects(ref BoundingSphere sphere) => Collision.SphereIntersectsSphere(ref this, ref sphere);
        public bool Intersects(BoundingSphere sphere) => Intersects(ref sphere);
        public bool Intersects(ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3) => Collision.SphereIntersectsTriangle(ref this, ref vertex1, ref vertex2, ref vertex3);
        public ContainmentType Contains(ref BoundingBox box) => Collision.SphereContainsBox(ref this, ref box);
        public ContainmentType Contains(BoundingBox box) => Contains(ref box);
        public ContainmentType Contains(ref Vector3 point) => Collision.SphereContainsPoint(ref this, ref point);
        public ContainmentType Contains(Vector3 point) => Contains(ref point);

        public static void FromBox(ref BoundingBox box, out BoundingSphere result)
        {
            Vector3 center = MathCompat.Lerp(box.Minimum, box.Maximum, 0.5f);
            float x = box.Minimum.X - box.Maximum.X;
            float y = box.Minimum.Y - box.Maximum.Y;
            float z = box.Minimum.Z - box.Maximum.Z;
            float distance = (float)Math.Sqrt((x * x) + (y * y) + (z * z));
            result = new BoundingSphere(center, distance * 0.5f);
        }
        public static BoundingSphere FromBox(BoundingBox box) { FromBox(ref box, out var r); return r; }

        public static bool operator ==(BoundingSphere left, BoundingSphere right) => left.Equals(right);
        public static bool operator !=(BoundingSphere left, BoundingSphere right) => !left.Equals(right);
        public bool Equals(BoundingSphere other) => MathCompat.NearEqual(Center, other.Center) && Radius == other.Radius;
        public override bool Equals(object obj) => obj is BoundingSphere s && Equals(s);
        public override int GetHashCode() => HashCode.Combine(Center, Radius);
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "Center:{0} Radius:{1}", MathCompat.ToText(Center), Radius.ToString(CultureInfo.CurrentCulture));
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Ray : IEquatable<Ray>
    {
        public Vector3 Position, Direction;

        public Ray(Vector3 position, Vector3 direction) { Position = position; Direction = direction; }

        public bool Intersects(ref Vector3 point)
        {
            Vector3 m = Position - point;
            float b = MathCompat.Dot(m, Direction);
            float c = MathCompat.Dot(m, m) - MathUtil.ZeroTolerance;
            if (c > 0f && b > 0f) return false;
            float discriminant = b * b - c;
            return discriminant >= 0f;
        }
        public bool Intersects(ref BoundingBox box) => Collision.RayIntersectsBox(ref this, ref box, out float _);
        public bool Intersects(BoundingBox box) => Intersects(ref box);
        public bool Intersects(ref BoundingBox box, out float distance) => Collision.RayIntersectsBox(ref this, ref box, out distance);
        public bool Intersects(ref BoundingBox box, out Vector3 point) => Collision.RayIntersectsBox(ref this, ref box, out point);
        public bool Intersects(ref BoundingSphere sphere) => Collision.RayIntersectsSphere(ref this, ref sphere, out float _);
        public bool Intersects(BoundingSphere sphere) => Intersects(ref sphere);
        public bool Intersects(ref BoundingSphere sphere, out float distance) => Collision.RayIntersectsSphere(ref this, ref sphere, out distance);
        public bool Intersects(ref BoundingSphere sphere, out Vector3 point) => Collision.RayIntersectsSphere(ref this, ref sphere, out point);
        public bool Intersects(ref Plane plane) => Collision.RayIntersectsPlane(ref this, ref plane, out float _);
        public bool Intersects(ref Plane plane, out float distance) => Collision.RayIntersectsPlane(ref this, ref plane, out distance);
        public bool Intersects(ref Plane plane, out Vector3 point) => Collision.RayIntersectsPlane(ref this, ref plane, out point);
        public bool Intersects(ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3) => Collision.RayIntersectsTriangle(ref this, ref vertex1, ref vertex2, ref vertex3, out float _);
        public bool Intersects(ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3, out float distance) => Collision.RayIntersectsTriangle(ref this, ref vertex1, ref vertex2, ref vertex3, out distance);
        public bool Intersects(ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3, out Vector3 point) => Collision.RayIntersectsTriangle(ref this, ref vertex1, ref vertex2, ref vertex3, out point);

        public static bool operator ==(Ray left, Ray right) => left.Equals(right);
        public static bool operator !=(Ray left, Ray right) => !left.Equals(right);
        public bool Equals(Ray other) => MathCompat.NearEqual(Position, other.Position) && MathCompat.NearEqual(Direction, other.Direction);
        public override bool Equals(object obj) => obj is Ray r && Equals(r);
        public override int GetHashCode() => HashCode.Combine(Position, Direction);
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "Position:{0} Direction:{1}", MathCompat.ToText(Position), MathCompat.ToText(Direction));
    }

    public static class Collision
    {
        public static bool RayIntersectsBox(ref Ray ray, ref BoundingBox box, out float distance)
        {
            distance = 0f;
            float tmax = float.MaxValue;
            if (MathUtil.IsZero(ray.Direction.X))
            {
                if (ray.Position.X < box.Minimum.X || ray.Position.X > box.Maximum.X) { distance = 0f; return false; }
            }
            else
            {
                float inverse = 1.0f / ray.Direction.X;
                float t1 = (box.Minimum.X - ray.Position.X) * inverse;
                float t2 = (box.Maximum.X - ray.Position.X) * inverse;
                if (t1 > t2) { float temp = t1; t1 = t2; t2 = temp; }
                distance = Math.Max(t1, distance);
                tmax = Math.Min(t2, tmax);
                if (distance > tmax) { distance = 0f; return false; }
            }
            if (MathUtil.IsZero(ray.Direction.Y))
            {
                if (ray.Position.Y < box.Minimum.Y || ray.Position.Y > box.Maximum.Y) { distance = 0f; return false; }
            }
            else
            {
                float inverse = 1.0f / ray.Direction.Y;
                float t1 = (box.Minimum.Y - ray.Position.Y) * inverse;
                float t2 = (box.Maximum.Y - ray.Position.Y) * inverse;
                if (t1 > t2) { float temp = t1; t1 = t2; t2 = temp; }
                distance = Math.Max(t1, distance);
                tmax = Math.Min(t2, tmax);
                if (distance > tmax) { distance = 0f; return false; }
            }
            if (MathUtil.IsZero(ray.Direction.Z))
            {
                if (ray.Position.Z < box.Minimum.Z || ray.Position.Z > box.Maximum.Z) { distance = 0f; return false; }
            }
            else
            {
                float inverse = 1.0f / ray.Direction.Z;
                float t1 = (box.Minimum.Z - ray.Position.Z) * inverse;
                float t2 = (box.Maximum.Z - ray.Position.Z) * inverse;
                if (t1 > t2) { float temp = t1; t1 = t2; t2 = temp; }
                distance = Math.Max(t1, distance);
                tmax = Math.Min(t2, tmax);
                if (distance > tmax) { distance = 0f; return false; }
            }
            return true;
        }
        public static bool RayIntersectsBox(ref Ray ray, ref BoundingBox box, out Vector3 point)
        {
            if (!RayIntersectsBox(ref ray, ref box, out float distance)) { point = Vector3.Zero; return false; }
            point = ray.Position + (ray.Direction * distance);
            return true;
        }

        public static bool RayIntersectsSphere(ref Ray ray, ref BoundingSphere sphere, out float distance)
        {
            Vector3 m = ray.Position - sphere.Center;
            float b = MathCompat.Dot(m, ray.Direction);
            float c = MathCompat.Dot(m, m) - (sphere.Radius * sphere.Radius);
            if (c > 0f && b > 0f) { distance = 0f; return false; }
            float discriminant = b * b - c;
            if (discriminant < 0f) { distance = 0f; return false; }
            distance = -b - (float)Math.Sqrt(discriminant);
            if (distance < 0f) distance = 0f;
            return true;
        }
        public static bool RayIntersectsSphere(ref Ray ray, ref BoundingSphere sphere, out Vector3 point)
        {
            if (!RayIntersectsSphere(ref ray, ref sphere, out float distance)) { point = Vector3.Zero; return false; }
            point = ray.Position + (ray.Direction * distance);
            return true;
        }

        public static bool RayIntersectsPlane(ref Ray ray, ref Plane plane, out float distance)
        {
            float direction = MathCompat.Dot(plane.Normal, ray.Direction);
            if (MathUtil.IsZero(direction)) { distance = 0f; return false; }
            float position = MathCompat.Dot(plane.Normal, ray.Position);
            distance = (-plane.D - position) / direction;
            if (distance < 0f) { distance = 0f; return false; }
            return true;
        }
        public static bool RayIntersectsPlane(ref Ray ray, ref Plane plane, out Vector3 point)
        {
            if (!RayIntersectsPlane(ref ray, ref plane, out float distance)) { point = Vector3.Zero; return false; }
            point = ray.Position + (ray.Direction * distance);
            return true;
        }

        public static bool RayIntersectsTriangle(ref Ray ray, ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3, out float distance)
        {
            Vector3 edge1, edge2;
            edge1.X = vertex2.X - vertex1.X; edge1.Y = vertex2.Y - vertex1.Y; edge1.Z = vertex2.Z - vertex1.Z;
            edge2.X = vertex3.X - vertex1.X; edge2.Y = vertex3.Y - vertex1.Y; edge2.Z = vertex3.Z - vertex1.Z;
            Vector3 directioncrossedge2;
            directioncrossedge2.X = (ray.Direction.Y * edge2.Z) - (ray.Direction.Z * edge2.Y);
            directioncrossedge2.Y = (ray.Direction.Z * edge2.X) - (ray.Direction.X * edge2.Z);
            directioncrossedge2.Z = (ray.Direction.X * edge2.Y) - (ray.Direction.Y * edge2.X);
            float determinant = (edge1.X * directioncrossedge2.X) + (edge1.Y * directioncrossedge2.Y) + (edge1.Z * directioncrossedge2.Z);
            if (MathUtil.IsZero(determinant)) { distance = 0f; return false; }
            float inversedeterminant = 1.0f / determinant;
            Vector3 distanceVector;
            distanceVector.X = ray.Position.X - vertex1.X; distanceVector.Y = ray.Position.Y - vertex1.Y; distanceVector.Z = ray.Position.Z - vertex1.Z;
            float triangleU = (distanceVector.X * directioncrossedge2.X) + (distanceVector.Y * directioncrossedge2.Y) + (distanceVector.Z * directioncrossedge2.Z);
            triangleU *= inversedeterminant;
            if (triangleU < 0f || triangleU > 1f) { distance = 0f; return false; }
            Vector3 distancecrossedge1;
            distancecrossedge1.X = (distanceVector.Y * edge1.Z) - (distanceVector.Z * edge1.Y);
            distancecrossedge1.Y = (distanceVector.Z * edge1.X) - (distanceVector.X * edge1.Z);
            distancecrossedge1.Z = (distanceVector.X * edge1.Y) - (distanceVector.Y * edge1.X);
            float triangleV = ((ray.Direction.X * distancecrossedge1.X) + (ray.Direction.Y * distancecrossedge1.Y)) + (ray.Direction.Z * distancecrossedge1.Z);
            triangleV *= inversedeterminant;
            if (triangleV < 0f || triangleU + triangleV > 1f) { distance = 0f; return false; }
            float raydistance = (edge2.X * distancecrossedge1.X) + (edge2.Y * distancecrossedge1.Y) + (edge2.Z * distancecrossedge1.Z);
            raydistance *= inversedeterminant;
            if (raydistance < 0f) { distance = 0f; return false; }
            distance = raydistance;
            return true;
        }
        public static bool RayIntersectsTriangle(ref Ray ray, ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3, out Vector3 point)
        {
            if (!RayIntersectsTriangle(ref ray, ref vertex1, ref vertex2, ref vertex3, out float distance)) { point = Vector3.Zero; return false; }
            point = ray.Position + (ray.Direction * distance);
            return true;
        }

        public static PlaneIntersectionType PlaneIntersectsBox(ref Plane plane, ref BoundingBox box)
        {
            Vector3 min, max;
            max.X = (plane.Normal.X >= 0.0f) ? box.Minimum.X : box.Maximum.X;
            max.Y = (plane.Normal.Y >= 0.0f) ? box.Minimum.Y : box.Maximum.Y;
            max.Z = (plane.Normal.Z >= 0.0f) ? box.Minimum.Z : box.Maximum.Z;
            min.X = (plane.Normal.X >= 0.0f) ? box.Maximum.X : box.Minimum.X;
            min.Y = (plane.Normal.Y >= 0.0f) ? box.Maximum.Y : box.Minimum.Y;
            min.Z = (plane.Normal.Z >= 0.0f) ? box.Maximum.Z : box.Minimum.Z;
            float distance = MathCompat.Dot(plane.Normal, max);
            if (distance + plane.D > 0.0f) return PlaneIntersectionType.Front;
            distance = MathCompat.Dot(plane.Normal, min);
            if (distance + plane.D < 0.0f) return PlaneIntersectionType.Back;
            return PlaneIntersectionType.Intersecting;
        }

        public static bool BoxIntersectsBox(ref BoundingBox box1, ref BoundingBox box2)
        {
            if (box1.Minimum.X > box2.Maximum.X || box2.Minimum.X > box1.Maximum.X) return false;
            if (box1.Minimum.Y > box2.Maximum.Y || box2.Minimum.Y > box1.Maximum.Y) return false;
            if (box1.Minimum.Z > box2.Maximum.Z || box2.Minimum.Z > box1.Maximum.Z) return false;
            return true;
        }
        public static bool BoxIntersectsSphere(ref BoundingBox box, ref BoundingSphere sphere)
        {
            Vector3 vector = MathCompat.Clamp(sphere.Center, box.Minimum, box.Maximum);
            float distance = DistanceSquared(sphere.Center, vector);
            return distance <= sphere.Radius * sphere.Radius;
        }
        public static bool SphereIntersectsSphere(ref BoundingSphere sphere1, ref BoundingSphere sphere2)
        {
            float radiisum = sphere1.Radius + sphere2.Radius;
            return DistanceSquared(sphere1.Center, sphere2.Center) <= radiisum * radiisum;
        }
        public static ContainmentType BoxContainsPoint(ref BoundingBox box, ref Vector3 point)
        {
            if (box.Minimum.X <= point.X && box.Maximum.X >= point.X &&
                box.Minimum.Y <= point.Y && box.Maximum.Y >= point.Y &&
                box.Minimum.Z <= point.Z && box.Maximum.Z >= point.Z)
                return ContainmentType.Contains;
            return ContainmentType.Disjoint;
        }
        public static ContainmentType BoxContainsBox(ref BoundingBox box1, ref BoundingBox box2)
        {
            if (box1.Maximum.X < box2.Minimum.X || box1.Minimum.X > box2.Maximum.X) return ContainmentType.Disjoint;
            if (box1.Maximum.Y < box2.Minimum.Y || box1.Minimum.Y > box2.Maximum.Y) return ContainmentType.Disjoint;
            if (box1.Maximum.Z < box2.Minimum.Z || box1.Minimum.Z > box2.Maximum.Z) return ContainmentType.Disjoint;
            if (box1.Minimum.X <= box2.Minimum.X && (box2.Maximum.X <= box1.Maximum.X &&
                box1.Minimum.Y <= box2.Minimum.Y && box2.Maximum.Y <= box1.Maximum.Y) &&
                box1.Minimum.Z <= box2.Minimum.Z && box2.Maximum.Z <= box1.Maximum.Z)
                return ContainmentType.Contains;
            return ContainmentType.Intersects;
        }
        public static ContainmentType BoxContainsSphere(ref BoundingBox box, ref BoundingSphere sphere)
        {
            Vector3 vector = MathCompat.Clamp(sphere.Center, box.Minimum, box.Maximum);
            float distance = DistanceSquared(sphere.Center, vector);
            if (distance > sphere.Radius * sphere.Radius) return ContainmentType.Disjoint;
            if ((((box.Minimum.X + sphere.Radius <= sphere.Center.X) && (sphere.Center.X <= box.Maximum.X - sphere.Radius)) && ((box.Maximum.X - box.Minimum.X > sphere.Radius) &&
                (box.Minimum.Y + sphere.Radius <= sphere.Center.Y))) && (((sphere.Center.Y <= box.Maximum.Y - sphere.Radius) && (box.Maximum.Y - box.Minimum.Y > sphere.Radius)) &&
                (((box.Minimum.Z + sphere.Radius <= sphere.Center.Z) && (sphere.Center.Z <= box.Maximum.Z - sphere.Radius)) && (box.Maximum.Z - box.Minimum.Z > sphere.Radius))))
                return ContainmentType.Contains;
            return ContainmentType.Intersects;
        }
        public static ContainmentType SphereContainsPoint(ref BoundingSphere sphere, ref Vector3 point)
        {
            if (DistanceSquared(point, sphere.Center) <= sphere.Radius * sphere.Radius) return ContainmentType.Contains;
            return ContainmentType.Disjoint;
        }

        public static ContainmentType SphereContainsBox(ref BoundingSphere sphere, ref BoundingBox box)
        {
            if (!BoxIntersectsSphere(ref box, ref sphere)) return ContainmentType.Disjoint;
            float r2 = sphere.Radius * sphere.Radius;
            Vector3 c = sphere.Center;
            if (Len2(c.X - box.Minimum.X, c.Y - box.Maximum.Y, c.Z - box.Maximum.Z) > r2) return ContainmentType.Intersects;
            if (Len2(c.X - box.Maximum.X, c.Y - box.Maximum.Y, c.Z - box.Maximum.Z) > r2) return ContainmentType.Intersects;
            if (Len2(c.X - box.Maximum.X, c.Y - box.Minimum.Y, c.Z - box.Maximum.Z) > r2) return ContainmentType.Intersects;
            if (Len2(c.X - box.Minimum.X, c.Y - box.Minimum.Y, c.Z - box.Maximum.Z) > r2) return ContainmentType.Intersects;
            if (Len2(c.X - box.Minimum.X, c.Y - box.Maximum.Y, c.Z - box.Minimum.Z) > r2) return ContainmentType.Intersects;
            if (Len2(c.X - box.Maximum.X, c.Y - box.Maximum.Y, c.Z - box.Minimum.Z) > r2) return ContainmentType.Intersects;
            if (Len2(c.X - box.Maximum.X, c.Y - box.Minimum.Y, c.Z - box.Minimum.Z) > r2) return ContainmentType.Intersects;
            if (Len2(c.X - box.Minimum.X, c.Y - box.Minimum.Y, c.Z - box.Minimum.Z) > r2) return ContainmentType.Intersects;
            return ContainmentType.Contains;
        }
        private static float Len2(float x, float y, float z) => (x * x) + (y * y) + (z * z);

        public static bool SphereIntersectsTriangle(ref BoundingSphere sphere, ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3)
        {
            ClosestPointPointTriangle(ref sphere.Center, ref vertex1, ref vertex2, ref vertex3, out Vector3 point);
            Vector3 v = point - sphere.Center;
            float dot = MathCompat.Dot(v, v);
            return dot <= sphere.Radius * sphere.Radius;
        }
        //As in SharpDX 4.2: the region tests there have no early return, so the result is always the last
        //assignment (the projection on the triangle's plane). Kept: same hits as before.
        //Ericson, Real-Time Collision Detection p.136, with each region's early return (as SharpDX 4.2 has it)
        public static void ClosestPointPointTriangle(ref Vector3 point, ref Vector3 vertex1, ref Vector3 vertex2, ref Vector3 vertex3, out Vector3 result)
        {
            Vector3 ab = vertex2 - vertex1;
            Vector3 ac = vertex3 - vertex1;
            Vector3 ap = point - vertex1;
            float d1 = MathCompat.Dot(ab, ap);
            float d2 = MathCompat.Dot(ac, ap);
            if (d1 <= 0.0f && d2 <= 0.0f) { result = vertex1; return; }
            Vector3 bp = point - vertex2;
            float d3 = MathCompat.Dot(ab, bp);
            float d4 = MathCompat.Dot(ac, bp);
            if (d3 >= 0.0f && d4 <= d3) { result = vertex2; return; }
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0.0f && d1 >= 0.0f && d3 <= 0.0f) { float v = d1 / (d1 - d3); result = vertex1 + v * ab; return; }
            Vector3 cp = point - vertex3;
            float d5 = MathCompat.Dot(ab, cp);
            float d6 = MathCompat.Dot(ac, cp);
            if (d6 >= 0.0f && d5 <= d6) { result = vertex3; return; }
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0.0f && d2 >= 0.0f && d6 <= 0.0f) { float w = d2 / (d2 - d6); result = vertex1 + w * ac; return; }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0.0f && (d4 - d3) >= 0.0f && (d5 - d6) >= 0.0f) { float w = (d4 - d3) / ((d4 - d3) + (d5 - d6)); result = vertex2 + w * (vertex3 - vertex2); return; }
            float denom = 1.0f / (va + vb + vc);
            float v2 = vb * denom;
            float w2 = vc * denom;
            result = vertex1 + ab * v2 + ac * w2;
        }

        //SharpDX: x*x + y*y + z*z of the difference, in this order
        private static float DistanceSquared(Vector3 a, Vector3 b)
        {
            float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
            return (x * x) + (y * y) + (z * z);
        }
    }
}
