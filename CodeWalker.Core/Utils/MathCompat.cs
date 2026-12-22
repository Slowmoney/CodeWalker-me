using System;
using System.Globalization;
using System.Numerics;

// SharpDX.Mathematics functions that System.Numerics lacks or computes differently (another operation order,
// division instead of multiplying by the inverse, other singular cases). Each body repeats SharpDX's arithmetic,
// so values written to game files and XML stay bit-identical. In-place instance methods are 'ref this' extensions.
namespace CodeWalker.Mathematics
{
    public static class MathCompat
    {
        public static readonly Vector3 Up = new Vector3(0, 1, 0);
        public static readonly Vector3 Down = new Vector3(0, -1, 0);
        public static readonly Vector3 Left = new Vector3(-1, 0, 0);
        public static readonly Vector3 Right = new Vector3(1, 0, 0);
        public static readonly Vector3 ForwardLH = new Vector3(0, 0, 1);
        public static readonly Vector3 ForwardRH = new Vector3(0, 0, -1);
        public static readonly Vector3 BackwardLH = new Vector3(0, 0, -1);
        public static readonly Vector3 BackwardRH = new Vector3(0, 0, 1);

        // ---- vectors ----

        public static Vector2 Normalize(Vector2 v) { v.Normalize(); return v; }
        public static Vector3 Normalize(Vector3 v) { v.Normalize(); return v; }
        public static Vector4 Normalize(Vector4 v) { v.Normalize(); return v; }
        public static void Normalize(ref Vector3 v, out Vector3 result) { result = v; result.Normalize(); }

        public static void Normalize(ref this Vector2 v)
        {
            float length = (float)Math.Sqrt((v.X * v.X) + (v.Y * v.Y));
            if (!MathUtil.IsZero(length)) { float inv = 1.0f / length; v.X *= inv; v.Y *= inv; }
        }
        public static void Normalize(ref this Vector3 v)
        {
            float length = (float)Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));
            if (!MathUtil.IsZero(length)) { float inv = 1.0f / length; v.X *= inv; v.Y *= inv; v.Z *= inv; }
        }
        public static void Normalize(ref this Vector4 v)
        {
            //length summed in SharpDX's order: System.Numerics' SIMD dot adds the terms in another order
            float length = (float)Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z) + (v.W * v.W));
            if (!MathUtil.IsZero(length)) { float inv = 1.0f / length; v.X *= inv; v.Y *= inv; v.Z *= inv; v.W *= inv; }
        }

        //SharpDX lerps each component with MathUtil.Lerp: (1 - amount) * from + amount * to
        public static Vector2 Lerp(Vector2 start, Vector2 end, float amount)
            => new Vector2(MathUtil.Lerp(start.X, end.X, amount), MathUtil.Lerp(start.Y, end.Y, amount));
        public static Vector3 Lerp(Vector3 start, Vector3 end, float amount)
            => new Vector3(MathUtil.Lerp(start.X, end.X, amount), MathUtil.Lerp(start.Y, end.Y, amount), MathUtil.Lerp(start.Z, end.Z, amount));
        public static Vector4 Lerp(Vector4 start, Vector4 end, float amount)
            => new Vector4(MathUtil.Lerp(start.X, end.X, amount), MathUtil.Lerp(start.Y, end.Y, amount), MathUtil.Lerp(start.Z, end.Z, amount), MathUtil.Lerp(start.W, end.W, amount));

        public static Vector3 Clamp(Vector3 value, Vector3 min, Vector3 max)
        {
            float x = value.X; x = (x > max.X) ? max.X : x; x = (x < min.X) ? min.X : x;
            float y = value.Y; y = (y > max.Y) ? max.Y : y; y = (y < min.Y) ? min.Y : y;
            float z = value.Z; z = (z > max.Z) ? max.Z : z; z = (z < min.Z) ? min.Z : z;
            return new Vector3(x, y, z);
        }
        public static Vector3 Min(Vector3 a, Vector3 b)
            => new Vector3((a.X < b.X) ? a.X : b.X, (a.Y < b.Y) ? a.Y : b.Y, (a.Z < b.Z) ? a.Z : b.Z);
        public static Vector3 Max(Vector3 a, Vector3 b)
            => new Vector3((a.X > b.X) ? a.X : b.X, (a.Y > b.Y) ? a.Y : b.Y, (a.Z > b.Z) ? a.Z : b.Z);
        public static Vector2 Min(Vector2 a, Vector2 b) => new Vector2((a.X < b.X) ? a.X : b.X, (a.Y < b.Y) ? a.Y : b.Y);
        public static Vector2 Max(Vector2 a, Vector2 b) => new Vector2((a.X > b.X) ? a.X : b.X, (a.Y > b.Y) ? a.Y : b.Y);
        public static Vector4 Min(Vector4 a, Vector4 b) => new Vector4((a.X < b.X) ? a.X : b.X, (a.Y < b.Y) ? a.Y : b.Y, (a.Z < b.Z) ? a.Z : b.Z, (a.W < b.W) ? a.W : b.W);
        public static Vector4 Max(Vector4 a, Vector4 b) => new Vector4((a.X > b.X) ? a.X : b.X, (a.Y > b.Y) ? a.Y : b.Y, (a.Z > b.Z) ? a.Z : b.Z, (a.W > b.W) ? a.W : b.W);
        public static void Min(ref Vector3 a, ref Vector3 b, out Vector3 result) { result = Min(a, b); }
        public static void Max(ref Vector3 a, ref Vector3 b, out Vector3 result) { result = Max(a, b); }
        //dot products summed as SharpDX did. System.Numerics' SIMD Vector2/Vector3.Dot turn a -0 result into +0
        //(the unused lanes add +0), and Quaternion.Dot/Length add the four terms in another order.
        public static float Dot(Vector2 a, Vector2 b) => (a.X * b.X) + (a.Y * b.Y);
        public static float Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
        public static float Dot(Quaternion a, Quaternion b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W);
        public static float LengthSquared(Quaternion q) => (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z) + (q.W * q.W);
        public static float Length(Quaternion q) => (float)Math.Sqrt(LengthSquared(q));
        public static Vector3 Abs(Vector3 v) => new Vector3(Math.Abs(v.X), Math.Abs(v.Y), Math.Abs(v.Z));
        public static Vector3 Reflect(Vector3 vector, Vector3 normal)
        {
            float dot = (vector.X * normal.X) + (vector.Y * normal.Y) + (vector.Z * normal.Z);
            return new Vector3(vector.X - ((2.0f * dot) * normal.X), vector.Y - ((2.0f * dot) * normal.Y), vector.Z - ((2.0f * dot) * normal.Z));
        }

        public static Vector3 TransformCoordinate(Vector3 coordinate, Matrix4x4 transform)
        {
            float x = (coordinate.X * transform.M11) + (coordinate.Y * transform.M21) + (coordinate.Z * transform.M31) + transform.M41;
            float y = (coordinate.X * transform.M12) + (coordinate.Y * transform.M22) + (coordinate.Z * transform.M32) + transform.M42;
            float z = (coordinate.X * transform.M13) + (coordinate.Y * transform.M23) + (coordinate.Z * transform.M33) + transform.M43;
            float w = 1f / ((coordinate.X * transform.M14) + (coordinate.Y * transform.M24) + (coordinate.Z * transform.M34) + transform.M44);
            return new Vector3(x * w, y * w, z * w);
        }
        public static void TransformCoordinate(ref Vector3 coordinate, ref Matrix4x4 transform, out Vector3 result) { result = TransformCoordinate(coordinate, transform); }
        public static Vector3 TransformNormal(Vector3 normal, Matrix4x4 transform)
        {
            return new Vector3(
                (normal.X * transform.M11) + (normal.Y * transform.M21) + (normal.Z * transform.M31),
                (normal.X * transform.M12) + (normal.Y * transform.M22) + (normal.Z * transform.M32),
                (normal.X * transform.M13) + (normal.Y * transform.M23) + (normal.Z * transform.M33));
        }
        public static void TransformNormal(ref Vector3 normal, ref Matrix4x4 transform, out Vector3 result) { result = TransformNormal(normal, transform); }
        //SharpDX Vector3.Transform(Vector3, Matrix) gives the homogeneous Vector4 (no divide by w)
        public static Vector4 Transform(Vector3 vector, Matrix4x4 transform)
        {
            return new Vector4(
                (vector.X * transform.M11) + (vector.Y * transform.M21) + (vector.Z * transform.M31) + transform.M41,
                (vector.X * transform.M12) + (vector.Y * transform.M22) + (vector.Z * transform.M32) + transform.M42,
                (vector.X * transform.M13) + (vector.Y * transform.M23) + (vector.Z * transform.M33) + transform.M43,
                (vector.X * transform.M14) + (vector.Y * transform.M24) + (vector.Z * transform.M34) + transform.M44);
        }
        public static Vector4 Transform(Vector4 vector, Matrix4x4 transform)
        {
            return new Vector4(
                (vector.X * transform.M11) + (vector.Y * transform.M21) + (vector.Z * transform.M31) + (vector.W * transform.M41),
                (vector.X * transform.M12) + (vector.Y * transform.M22) + (vector.Z * transform.M32) + (vector.W * transform.M42),
                (vector.X * transform.M13) + (vector.Y * transform.M23) + (vector.Z * transform.M33) + (vector.W * transform.M43),
                (vector.X * transform.M14) + (vector.Y * transform.M24) + (vector.Z * transform.M34) + (vector.W * transform.M44));
        }
        public static Vector3 Transform(Vector3 vector, Quaternion rotation)
        {
            float x = rotation.X + rotation.X, y = rotation.Y + rotation.Y, z = rotation.Z + rotation.Z;
            float wx = rotation.W * x, wy = rotation.W * y, wz = rotation.W * z;
            float xx = rotation.X * x, xy = rotation.X * y, xz = rotation.X * z;
            float yy = rotation.Y * y, yz = rotation.Y * z, zz = rotation.Z * z;
            return new Vector3(
                ((vector.X * ((1.0f - yy) - zz)) + (vector.Y * (xy - wz))) + (vector.Z * (xz + wy)),
                ((vector.X * (xy + wz)) + (vector.Y * ((1.0f - xx) - zz))) + (vector.Z * (yz - wx)),
                ((vector.X * (xz - wy)) + (vector.Y * (yz + wx))) + (vector.Z * ((1.0f - xx) - yy)));
        }
        public static void Transform(ref Vector3 vector, ref Quaternion rotation, out Vector3 result) { result = Transform(vector, rotation); }

        public static float[] ToArray(this Vector2 v) => new[] { v.X, v.Y };
        public static float[] ToArray(this Vector3 v) => new[] { v.X, v.Y, v.Z };
        public static float[] ToArray(this Vector4 v) => new[] { v.X, v.Y, v.Z, v.W };
        public static float[] ToArray(this Quaternion q) => new[] { q.X, q.Y, q.Z, q.W };
        public static Vector4 ToVector4(this Quaternion q) => new Vector4(q.X, q.Y, q.Z, q.W);
        public static Quaternion ToQuaternion(this Vector4 v) => new Quaternion(v.X, v.Y, v.Z, v.W);
        //SharpDX RandomUtil: MathUtil.Lerp(min, max, NextDouble())
        public static double NextDouble(this Random random, double min, double max) { double a = random.NextDouble(); return (1 - a) * min + a * max; }
        public static float NextFloat(this Random random, float min, float max) { float a = (float)random.NextDouble(); return (1 - a) * min + a * max; }
        public static Vector3 XYZ(this Vector4 v) => new Vector3(v.X, v.Y, v.Z);

        // SharpDX ToString texts, for the few places that show or store them
        public static string ToText(Vector2 v) => string.Format(CultureInfo.CurrentCulture, "X:{0} Y:{1}", v.X, v.Y);
        public static string ToText(Vector3 v) => string.Format(CultureInfo.CurrentCulture, "X:{0} Y:{1} Z:{2}", v.X, v.Y, v.Z);
        public static string ToText(Vector4 v) => string.Format(CultureInfo.CurrentCulture, "X:{0} Y:{1} Z:{2} W:{3}", v.X, v.Y, v.Z, v.W);
        public static string ToText(Quaternion q) => string.Format(CultureInfo.CurrentCulture, "X:{0} Y:{1} Z:{2} W:{3}", q.X, q.Y, q.Z, q.W);

        public static string ToText(Matrix4x4 m) => string.Format(CultureInfo.CurrentCulture,
            "[M11:{0} M12:{1} M13:{2} M14:{3}] [M21:{4} M22:{5} M23:{6} M24:{7}] [M31:{8} M32:{9} M33:{10} M34:{11}] [M41:{12} M42:{13} M43:{14} M44:{15}]",
            m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);

        // SharpDX ==, != and Equals of vectors, quaternions and matrices: each component within 1e-6 or 4 ulps (MathUtil.NearEqual)
        //SharpDX IsZero: exact
        public static bool IsZero(Vector3 v) => v.X == 0 && v.Y == 0 && v.Z == 0;
        public static bool NearEqual(Vector2 a, Vector2 b) => MathUtil.NearEqual(b.X, a.X) && MathUtil.NearEqual(b.Y, a.Y);
        public static bool NearEqual(Vector3 a, Vector3 b) => MathUtil.NearEqual(b.X, a.X) && MathUtil.NearEqual(b.Y, a.Y) && MathUtil.NearEqual(b.Z, a.Z);
        public static bool NearEqual(Vector4 a, Vector4 b) => MathUtil.NearEqual(b.X, a.X) && MathUtil.NearEqual(b.Y, a.Y) && MathUtil.NearEqual(b.Z, a.Z) && MathUtil.NearEqual(b.W, a.W);
        public static bool NearEqual(Quaternion a, Quaternion b) => MathUtil.NearEqual(b.X, a.X) && MathUtil.NearEqual(b.Y, a.Y) && MathUtil.NearEqual(b.Z, a.Z) && MathUtil.NearEqual(b.W, a.W);
        public static bool NearEqual(Matrix4x4 a, Matrix4x4 b) =>
            MathUtil.NearEqual(b.M11, a.M11) && MathUtil.NearEqual(b.M12, a.M12) && MathUtil.NearEqual(b.M13, a.M13) && MathUtil.NearEqual(b.M14, a.M14) &&
            MathUtil.NearEqual(b.M21, a.M21) && MathUtil.NearEqual(b.M22, a.M22) && MathUtil.NearEqual(b.M23, a.M23) && MathUtil.NearEqual(b.M24, a.M24) &&
            MathUtil.NearEqual(b.M31, a.M31) && MathUtil.NearEqual(b.M32, a.M32) && MathUtil.NearEqual(b.M33, a.M33) && MathUtil.NearEqual(b.M34, a.M34) &&
            MathUtil.NearEqual(b.M41, a.M41) && MathUtil.NearEqual(b.M42, a.M42) && MathUtil.NearEqual(b.M43, a.M43) && MathUtil.NearEqual(b.M44, a.M44);

        // ---- quaternions ----

        public static Quaternion Normalize(Quaternion q) { q.Normalize(); return q; }
        public static void Normalize(ref this Quaternion q)
        {
            float length = (float)Math.Sqrt((q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z) + (q.W * q.W));
            if (!MathUtil.IsZero(length)) { float inverse = 1.0f / length; q.X *= inverse; q.Y *= inverse; q.Z *= inverse; q.W *= inverse; }
        }
        public static Quaternion Invert(Quaternion q) { q.Invert(); return q; }
        public static void Invert(ref Quaternion q, out Quaternion result) { result = q; result.Invert(); }
        public static void Invert(ref this Quaternion q)
        {
            float lengthSq = (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z) + (q.W * q.W);
            if (!MathUtil.IsZero(lengthSq))
            {
                lengthSq = 1.0f / lengthSq;
                q.X = -q.X * lengthSq; q.Y = -q.Y * lengthSq; q.Z = -q.Z * lengthSq; q.W = q.W * lengthSq;
            }
        }
        public static void Conjugate(ref this Quaternion q) { q.X = -q.X; q.Y = -q.Y; q.Z = -q.Z; }
        public static Vector3 Axis(this Quaternion q)
        {
            float length = (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z);
            if (MathUtil.IsZero(length)) return Vector3.UnitX;
            float inv = 1.0f / (float)Math.Sqrt(length);
            return new Vector3(q.X * inv, q.Y * inv, q.Z * inv);
        }
        public static float Angle(this Quaternion q)
        {
            float length = (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z);
            if (MathUtil.IsZero(length)) return 0.0f;
            return (float)(2.0 * Math.Acos(MathUtil.Clamp(q.W, -1f, 1f)));
        }

        public static Quaternion RotationAxis(Vector3 axis, float angle)
        {
            Vector3 normalized = Normalize(axis);
            float half = angle * 0.5f;
            float sin = (float)Math.Sin(half);
            float cos = (float)Math.Cos(half);
            return new Quaternion(normalized.X * sin, normalized.Y * sin, normalized.Z * sin, cos);
        }
        public static void RotationAxis(ref Vector3 axis, float angle, out Quaternion result) { result = RotationAxis(axis, angle); }
        public static Quaternion RotationYawPitchRoll(float yaw, float pitch, float roll)
        {
            float halfRoll = roll * 0.5f, halfPitch = pitch * 0.5f, halfYaw = yaw * 0.5f;
            float sinRoll = (float)Math.Sin(halfRoll), cosRoll = (float)Math.Cos(halfRoll);
            float sinPitch = (float)Math.Sin(halfPitch), cosPitch = (float)Math.Cos(halfPitch);
            float sinYaw = (float)Math.Sin(halfYaw), cosYaw = (float)Math.Cos(halfYaw);
            return new Quaternion(
                (cosYaw * sinPitch * cosRoll) + (sinYaw * cosPitch * sinRoll),
                (sinYaw * cosPitch * cosRoll) - (cosYaw * sinPitch * sinRoll),
                (cosYaw * cosPitch * sinRoll) - (sinYaw * sinPitch * cosRoll),
                (cosYaw * cosPitch * cosRoll) + (sinYaw * sinPitch * sinRoll));
        }
        public static Quaternion RotationMatrix(Matrix4x4 matrix)
        {
            Quaternion result;
            float sqrt, half;
            float scale = matrix.M11 + matrix.M22 + matrix.M33;
            if (scale > 0.0f)
            {
                sqrt = (float)Math.Sqrt(scale + 1.0f);
                result.W = sqrt * 0.5f;
                sqrt = 0.5f / sqrt;
                result.X = (matrix.M23 - matrix.M32) * sqrt;
                result.Y = (matrix.M31 - matrix.M13) * sqrt;
                result.Z = (matrix.M12 - matrix.M21) * sqrt;
            }
            else if ((matrix.M11 >= matrix.M22) && (matrix.M11 >= matrix.M33))
            {
                sqrt = (float)Math.Sqrt(1.0f + matrix.M11 - matrix.M22 - matrix.M33);
                half = 0.5f / sqrt;
                result.X = 0.5f * sqrt;
                result.Y = (matrix.M12 + matrix.M21) * half;
                result.Z = (matrix.M13 + matrix.M31) * half;
                result.W = (matrix.M23 - matrix.M32) * half;
            }
            else if (matrix.M22 > matrix.M33)
            {
                sqrt = (float)Math.Sqrt(1.0f + matrix.M22 - matrix.M11 - matrix.M33);
                half = 0.5f / sqrt;
                result.X = (matrix.M21 + matrix.M12) * half;
                result.Y = 0.5f * sqrt;
                result.Z = (matrix.M32 + matrix.M23) * half;
                result.W = (matrix.M31 - matrix.M13) * half;
            }
            else
            {
                sqrt = (float)Math.Sqrt(1.0f + matrix.M33 - matrix.M11 - matrix.M22);
                half = 0.5f / sqrt;
                result.X = (matrix.M31 + matrix.M13) * half;
                result.Y = (matrix.M32 + matrix.M23) * half;
                result.Z = 0.5f * sqrt;
                result.W = (matrix.M12 - matrix.M21) * half;
            }
            return result;
        }
        public static void RotationMatrix(ref Matrix4x4 matrix, out Quaternion result) { result = RotationMatrix(matrix); }
        public static Quaternion RotationMatrix(Matrix3x3 m)
        {
            var m4 = new Matrix4x4(m.M11, m.M12, m.M13, 0, m.M21, m.M22, m.M23, 0, m.M31, m.M32, m.M33, 0, 0, 0, 0, 1);
            return RotationMatrix(m4);
        }
        public static Quaternion LookAtLH(Vector3 eye, Vector3 target, Vector3 up)
        {
            Matrix3x3 matrix = Matrix3x3.LookAtLH(eye, target, up);
            return RotationMatrix(matrix);
        }
        public static Quaternion LookAtRH(Vector3 eye, Vector3 target, Vector3 up)
        {
            Matrix3x3 matrix = Matrix3x3.LookAtRH(eye, target, up);
            return RotationMatrix(matrix);
        }
        public static Quaternion RotationLookAtLH(Vector3 forward, Vector3 up) => LookAtLH(Vector3.Zero, forward, up);
        public static Quaternion RotationLookAtRH(Vector3 forward, Vector3 up) => LookAtRH(Vector3.Zero, forward, up);
        public static Quaternion Slerp(Quaternion start, Quaternion end, float amount)
        {
            float opposite, inverse;
            float dot = (start.X * end.X) + (start.Y * end.Y) + (start.Z * end.Z) + (start.W * end.W);
            if (Math.Abs(dot) > 1.0f - MathUtil.ZeroTolerance)
            {
                inverse = 1.0f - amount;
                opposite = amount * Math.Sign(dot);
            }
            else
            {
                float acos = (float)Math.Acos(Math.Abs(dot));
                float invSin = (float)(1.0 / Math.Sin(acos));
                inverse = (float)Math.Sin((1.0f - amount) * acos) * invSin;
                opposite = (float)Math.Sin(amount * acos) * invSin * Math.Sign(dot);
            }
            return new Quaternion(
                (inverse * start.X) + (opposite * end.X), (inverse * start.Y) + (opposite * end.Y),
                (inverse * start.Z) + (opposite * end.Z), (inverse * start.W) + (opposite * end.W));
        }

        // ---- matrices ----

        //SharpDX: a matrix whose determinant is exactly 0 inverts to all zeros (System.Numerics gives NaN)
        public static Matrix4x4 Invert(Matrix4x4 value)
        {
            float b0 = (value.M31 * value.M42) - (value.M32 * value.M41);
            float b1 = (value.M31 * value.M43) - (value.M33 * value.M41);
            float b2 = (value.M34 * value.M41) - (value.M31 * value.M44);
            float b3 = (value.M32 * value.M43) - (value.M33 * value.M42);
            float b4 = (value.M34 * value.M42) - (value.M32 * value.M44);
            float b5 = (value.M33 * value.M44) - (value.M34 * value.M43);

            float d11 = value.M22 * b5 + value.M23 * b4 + value.M24 * b3;
            float d12 = value.M21 * b5 + value.M23 * b2 + value.M24 * b1;
            float d13 = value.M21 * -b4 + value.M22 * b2 + value.M24 * b0;
            float d14 = value.M21 * b3 + value.M22 * -b1 + value.M23 * b0;

            float det = value.M11 * d11 - value.M12 * d12 + value.M13 * d13 - value.M14 * d14;
            if (Math.Abs(det) == 0.0f) return default;

            det = 1f / det;

            float a0 = (value.M11 * value.M22) - (value.M12 * value.M21);
            float a1 = (value.M11 * value.M23) - (value.M13 * value.M21);
            float a2 = (value.M14 * value.M21) - (value.M11 * value.M24);
            float a3 = (value.M12 * value.M23) - (value.M13 * value.M22);
            float a4 = (value.M14 * value.M22) - (value.M12 * value.M24);
            float a5 = (value.M13 * value.M24) - (value.M14 * value.M23);

            float d21 = value.M12 * b5 + value.M13 * b4 + value.M14 * b3;
            float d22 = value.M11 * b5 + value.M13 * b2 + value.M14 * b1;
            float d23 = value.M11 * -b4 + value.M12 * b2 + value.M14 * b0;
            float d24 = value.M11 * b3 + value.M12 * -b1 + value.M13 * b0;

            float d31 = value.M42 * a5 + value.M43 * a4 + value.M44 * a3;
            float d32 = value.M41 * a5 + value.M43 * a2 + value.M44 * a1;
            float d33 = value.M41 * -a4 + value.M42 * a2 + value.M44 * a0;
            float d34 = value.M41 * a3 + value.M42 * -a1 + value.M43 * a0;

            float d41 = value.M32 * a5 + value.M33 * a4 + value.M34 * a3;
            float d42 = value.M31 * a5 + value.M33 * a2 + value.M34 * a1;
            float d43 = value.M31 * -a4 + value.M32 * a2 + value.M34 * a0;
            float d44 = value.M31 * a3 + value.M32 * -a1 + value.M33 * a0;

            Matrix4x4 result;
            result.M11 = +d11 * det; result.M12 = -d21 * det; result.M13 = +d31 * det; result.M14 = -d41 * det;
            result.M21 = -d12 * det; result.M22 = +d22 * det; result.M23 = -d32 * det; result.M24 = +d42 * det;
            result.M31 = +d13 * det; result.M32 = -d23 * det; result.M33 = +d33 * det; result.M34 = -d43 * det;
            result.M41 = -d14 * det; result.M42 = +d24 * det; result.M43 = -d34 * det; result.M44 = +d44 * det;
            return result;
        }
        public static void Invert(ref Matrix4x4 value, out Matrix4x4 result) { result = Invert(value); }
        public static void Invert(ref this Matrix4x4 m) { m = Invert(m); }
        public static void Transpose(ref this Matrix4x4 m) { m = Matrix4x4.Transpose(m); }

        public static Vector3 ScaleVector(this Matrix4x4 m) => new Vector3(m.M11, m.M22, m.M33);
        public static Vector4 Row1(this Matrix4x4 m) => new Vector4(m.M11, m.M12, m.M13, m.M14);
        public static Vector4 Row2(this Matrix4x4 m) => new Vector4(m.M21, m.M22, m.M23, m.M24);
        public static Vector4 Row3(this Matrix4x4 m) => new Vector4(m.M31, m.M32, m.M33, m.M34);
        public static Vector4 Row4(this Matrix4x4 m) => new Vector4(m.M41, m.M42, m.M43, m.M44);
        public static Vector4 Column1(this Matrix4x4 m) => new Vector4(m.M11, m.M21, m.M31, m.M41);
        public static Vector4 Column2(this Matrix4x4 m) => new Vector4(m.M12, m.M22, m.M32, m.M42);
        public static Vector4 Column3(this Matrix4x4 m) => new Vector4(m.M13, m.M23, m.M33, m.M43);
        public static Vector4 Column4(this Matrix4x4 m) => new Vector4(m.M14, m.M24, m.M34, m.M44);
        public static void SetRow1(ref this Matrix4x4 m, Vector4 v) { m.M11 = v.X; m.M12 = v.Y; m.M13 = v.Z; m.M14 = v.W; }
        public static void SetRow2(ref this Matrix4x4 m, Vector4 v) { m.M21 = v.X; m.M22 = v.Y; m.M23 = v.Z; m.M24 = v.W; }
        public static void SetRow3(ref this Matrix4x4 m, Vector4 v) { m.M31 = v.X; m.M32 = v.Y; m.M33 = v.Z; m.M34 = v.W; }
        public static void SetRow4(ref this Matrix4x4 m, Vector4 v) { m.M41 = v.X; m.M42 = v.Y; m.M43 = v.Z; m.M44 = v.W; }
        public static void SetColumn1(ref this Matrix4x4 m, Vector4 v) { m.M11 = v.X; m.M21 = v.Y; m.M31 = v.Z; m.M41 = v.W; }
        public static void SetColumn2(ref this Matrix4x4 m, Vector4 v) { m.M12 = v.X; m.M22 = v.Y; m.M32 = v.Z; m.M42 = v.W; }
        public static void SetColumn3(ref this Matrix4x4 m, Vector4 v) { m.M13 = v.X; m.M23 = v.Y; m.M33 = v.Z; m.M43 = v.W; }
        public static void SetColumn4(ref this Matrix4x4 m, Vector4 v) { m.M14 = v.X; m.M24 = v.Y; m.M34 = v.Z; m.M44 = v.W; }
        public static void SetScaleVector(ref this Matrix4x4 m, Vector3 v) { m.M11 = v.X; m.M22 = v.Y; m.M33 = v.Z; }
        //SharpDX new Matrix(float[16]), row by row
        public static Matrix4x4 MatrixFromArray(float[] v) => new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
        public static float[] ToArray(this Matrix4x4 m) => new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 };

        public static bool Decompose(this Matrix4x4 m, out Vector3 scale, out Quaternion rotation, out Vector3 translation)
        {
            translation = new Vector3(m.M41, m.M42, m.M43);
            scale = new Vector3(
                (float)Math.Sqrt((m.M11 * m.M11) + (m.M12 * m.M12) + (m.M13 * m.M13)),
                (float)Math.Sqrt((m.M21 * m.M21) + (m.M22 * m.M22) + (m.M23 * m.M23)),
                (float)Math.Sqrt((m.M31 * m.M31) + (m.M32 * m.M32) + (m.M33 * m.M33)));
            if (MathUtil.IsZero(scale.X) || MathUtil.IsZero(scale.Y) || MathUtil.IsZero(scale.Z))
            {
                rotation = Quaternion.Identity;
                return false;
            }
            var r = new Matrix4x4();
            r.M11 = m.M11 / scale.X; r.M12 = m.M12 / scale.X; r.M13 = m.M13 / scale.X;
            r.M21 = m.M21 / scale.Y; r.M22 = m.M22 / scale.Y; r.M23 = m.M23 / scale.Y;
            r.M31 = m.M31 / scale.Z; r.M32 = m.M32 / scale.Z; r.M33 = m.M33 / scale.Z;
            r.M44 = 1f;
            rotation = RotationMatrix(r);
            return true;
        }

        public static Matrix4x4 Scaling(float x, float y, float z) => Matrix4x4.CreateScale(x, y, z);
        public static Matrix4x4 Scaling(Vector3 scale) => Matrix4x4.CreateScale(scale);
        public static Matrix4x4 Scaling(float scale) => Matrix4x4.CreateScale(scale);
        public static Matrix4x4 Translation(Vector3 v) => Matrix4x4.CreateTranslation(v);
        public static Matrix4x4 Translation(float x, float y, float z) => Matrix4x4.CreateTranslation(x, y, z);
        public static Matrix4x4 RotationX(float angle) { float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle); var r = Matrix4x4.Identity; r.M22 = cos; r.M23 = sin; r.M32 = -sin; r.M33 = cos; return r; }
        public static Matrix4x4 RotationY(float angle) { float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle); var r = Matrix4x4.Identity; r.M11 = cos; r.M13 = -sin; r.M31 = sin; r.M33 = cos; return r; }
        public static Matrix4x4 RotationZ(float angle) { float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle); var r = Matrix4x4.Identity; r.M11 = cos; r.M12 = sin; r.M21 = -sin; r.M22 = cos; return r; }
        public static Matrix4x4 RotationQuaternion(Quaternion rotation)
        {
            float xx = rotation.X * rotation.X, yy = rotation.Y * rotation.Y, zz = rotation.Z * rotation.Z;
            float xy = rotation.X * rotation.Y, zw = rotation.Z * rotation.W, zx = rotation.Z * rotation.X;
            float yw = rotation.Y * rotation.W, yz = rotation.Y * rotation.Z, xw = rotation.X * rotation.W;
            var result = Matrix4x4.Identity;
            result.M11 = 1.0f - (2.0f * (yy + zz));
            result.M12 = 2.0f * (xy + zw);
            result.M13 = 2.0f * (zx - yw);
            result.M21 = 2.0f * (xy - zw);
            result.M22 = 1.0f - (2.0f * (zz + xx));
            result.M23 = 2.0f * (yz + xw);
            result.M31 = 2.0f * (zx + yw);
            result.M32 = 2.0f * (yz - xw);
            result.M33 = 1.0f - (2.0f * (yy + xx));
            return result;
        }
        public static void RotationQuaternion(ref Quaternion rotation, out Matrix4x4 result) { result = RotationQuaternion(rotation); }

        public static Matrix4x4 AffineTransformation(float scaling, Quaternion rotation, Vector3 translation)
            => Scaling(scaling) * RotationQuaternion(rotation) * Translation(translation);
        public static Matrix4x4 Transformation(Vector3 scalingCenter, Quaternion scalingRotation, Vector3 scaling, Vector3 rotationCenter, Quaternion rotation, Vector3 translation)
        {
            Matrix4x4 sr = RotationQuaternion(scalingRotation);
            return Translation(-scalingCenter) * Matrix4x4.Transpose(sr) * Scaling(scaling) * sr * Translation(scalingCenter)
                * Translation(-rotationCenter) * RotationQuaternion(rotation) * Translation(rotationCenter) * Translation(translation);
        }

        public static Matrix4x4 MatrixLookAtLH(Vector3 eye, Vector3 target, Vector3 up)
        {
            Vector3 zaxis = Normalize(target - eye);
            Vector3 xaxis = Normalize(Vector3.Cross(up, zaxis));
            Vector3 yaxis = Vector3.Cross(zaxis, xaxis);
            var result = Matrix4x4.Identity;
            result.M11 = xaxis.X; result.M21 = xaxis.Y; result.M31 = xaxis.Z;
            result.M12 = yaxis.X; result.M22 = yaxis.Y; result.M32 = yaxis.Z;
            result.M13 = zaxis.X; result.M23 = zaxis.Y; result.M33 = zaxis.Z;
            result.M41 = MathCompat.Dot(xaxis, eye); result.M42 = MathCompat.Dot(yaxis, eye); result.M43 = MathCompat.Dot(zaxis, eye);
            result.M41 = -result.M41; result.M42 = -result.M42; result.M43 = -result.M43;
            return result;
        }
        public static Matrix4x4 MatrixLookAtRH(Vector3 eye, Vector3 target, Vector3 up)
        {
            Vector3 zaxis = Normalize(eye - target);
            Vector3 xaxis = Normalize(Vector3.Cross(up, zaxis));
            Vector3 yaxis = Vector3.Cross(zaxis, xaxis);
            var result = Matrix4x4.Identity;
            result.M11 = xaxis.X; result.M21 = xaxis.Y; result.M31 = xaxis.Z;
            result.M12 = yaxis.X; result.M22 = yaxis.Y; result.M32 = yaxis.Z;
            result.M13 = zaxis.X; result.M23 = zaxis.Y; result.M33 = zaxis.Z;
            result.M41 = MathCompat.Dot(xaxis, eye); result.M42 = MathCompat.Dot(yaxis, eye); result.M43 = MathCompat.Dot(zaxis, eye);
            result.M41 = -result.M41; result.M42 = -result.M42; result.M43 = -result.M43;
            return result;
        }
        public static Matrix4x4 OrthoRH(float width, float height, float znear, float zfar)
        {
            float halfWidth = width * 0.5f, halfHeight = height * 0.5f;
            return OrthoOffCenterRH(-halfWidth, halfWidth, -halfHeight, halfHeight, znear, zfar);
        }
        public static Matrix4x4 OrthoLH(float width, float height, float znear, float zfar)
        {
            float halfWidth = width * 0.5f, halfHeight = height * 0.5f;
            return OrthoOffCenterLH(-halfWidth, halfWidth, -halfHeight, halfHeight, znear, zfar);
        }
        public static Matrix4x4 OrthoOffCenterLH(float left, float right, float bottom, float top, float znear, float zfar)
        {
            float zRange = 1.0f / (zfar - znear);
            var result = Matrix4x4.Identity;
            result.M11 = 2.0f / (right - left);
            result.M22 = 2.0f / (top - bottom);
            result.M33 = zRange;
            result.M41 = (left + right) / (left - right);
            result.M42 = (top + bottom) / (bottom - top);
            result.M43 = -znear * zRange;
            return result;
        }
        public static Matrix4x4 OrthoOffCenterRH(float left, float right, float bottom, float top, float znear, float zfar)
        {
            var result = OrthoOffCenterLH(left, right, bottom, top, znear, zfar);
            result.M33 *= -1.0f;
            return result;
        }
        public static Matrix4x4 PerspectiveFovLH(float fov, float aspect, float znear, float zfar)
        {
            float yScale = (float)(1.0 / Math.Tan(fov * 0.5f));
            float q = zfar / (zfar - znear);
            var result = new Matrix4x4();
            result.M11 = yScale / aspect;
            result.M22 = yScale;
            result.M33 = q;
            result.M34 = 1.0f;
            result.M43 = -q * znear;
            return result;
        }
        public static Matrix4x4 PerspectiveFovRH(float fov, float aspect, float znear, float zfar)
        {
            float yScale = (float)(1.0 / Math.Tan(fov * 0.5f));
            float q = zfar / (znear - zfar);
            var result = new Matrix4x4();
            result.M11 = yScale / aspect;
            result.M22 = yScale;
            result.M33 = q;
            result.M34 = -1.0f;
            result.M43 = q * znear;
            return result;
        }

        // ---- planes ----

        public static Plane PlaneFromPointNormal(Vector3 point, Vector3 normal)
            => new Plane(normal, -MathCompat.Dot(normal, point));
        public static Plane PlaneFromPoints(Vector3 point1, Vector3 point2, Vector3 point3)
        {
            float x1 = point2.X - point1.X, y1 = point2.Y - point1.Y, z1 = point2.Z - point1.Z;
            float x2 = point3.X - point1.X, y2 = point3.Y - point1.Y, z2 = point3.Z - point1.Z;
            float yz = (y1 * z2) - (z1 * y2), xz = (z1 * x2) - (x1 * z2), xy = (x1 * y2) - (y1 * x2);
            float invPyth = 1.0f / (float)Math.Sqrt((yz * yz) + (xz * xz) + (xy * xy));
            var n = new Vector3(yz * invPyth, xz * invPyth, xy * invPyth);
            return new Plane(n, -((n.X * point1.X) + (n.Y * point1.Y) + (n.Z * point1.Z)));
        }
        public static Plane Normalize(Plane plane)
        {
            float magnitude = 1.0f / (float)Math.Sqrt((plane.Normal.X * plane.Normal.X) + (plane.Normal.Y * plane.Normal.Y) + (plane.Normal.Z * plane.Normal.Z));
            return new Plane(plane.Normal.X * magnitude, plane.Normal.Y * magnitude, plane.Normal.Z * magnitude, plane.D * magnitude);
        }
        public static void Normalize(ref this Plane plane) { plane = Normalize(plane); }
        public static float DotCoordinate(Plane left, Vector3 right)
            => (left.Normal.X * right.X) + (left.Normal.Y * right.Y) + (left.Normal.Z * right.Z) + left.D;
    }

    // SharpDX.Matrix3x3, only what CodeWalker uses
    public struct Matrix3x3
    {
        public float M11, M12, M13, M21, M22, M23, M31, M32, M33;
        public static readonly Matrix3x3 Identity = new Matrix3x3 { M11 = 1, M22 = 1, M33 = 1 };
        public Vector3 Row1 { get => new Vector3(M11, M12, M13); set { M11 = value.X; M12 = value.Y; M13 = value.Z; } }
        public Vector3 Row2 { get => new Vector3(M21, M22, M23); set { M21 = value.X; M22 = value.Y; M23 = value.Z; } }
        public Vector3 Row3 { get => new Vector3(M31, M32, M33); set { M31 = value.X; M32 = value.Y; M33 = value.Z; } }
        public float[] ToArray() => new[] { M11, M12, M13, M21, M22, M23, M31, M32, M33 };

        public static Matrix3x3 RotationZ(float angle)
        {
            float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            var r = Identity; r.M11 = cos; r.M12 = sin; r.M21 = -sin; r.M22 = cos; return r;
        }
        public static Matrix3x3 LookAtLH(Vector3 eye, Vector3 target, Vector3 up)
        {
            Vector3 zaxis = MathCompat.Normalize(target - eye);
            Vector3 xaxis = MathCompat.Normalize(Vector3.Cross(up, zaxis));
            Vector3 yaxis = Vector3.Cross(zaxis, xaxis);
            var result = Identity;
            result.M11 = xaxis.X; result.M21 = xaxis.Y; result.M31 = xaxis.Z;
            result.M12 = yaxis.X; result.M22 = yaxis.Y; result.M32 = yaxis.Z;
            result.M13 = zaxis.X; result.M23 = zaxis.Y; result.M33 = zaxis.Z;
            return result;
        }
        public static Matrix3x3 LookAtRH(Vector3 eye, Vector3 target, Vector3 up)
        {
            Vector3 zaxis = MathCompat.Normalize(eye - target);
            Vector3 xaxis = MathCompat.Normalize(Vector3.Cross(up, zaxis));
            Vector3 yaxis = Vector3.Cross(zaxis, xaxis);
            var result = Identity;
            result.M11 = xaxis.X; result.M21 = xaxis.Y; result.M31 = xaxis.Z;
            result.M12 = yaxis.X; result.M22 = yaxis.Y; result.M32 = yaxis.Z;
            result.M13 = zaxis.X; result.M23 = zaxis.Y; result.M33 = zaxis.Z;
            return result;
        }
        public static Vector3 Transform(Vector3 v, Matrix3x3 m) => new Vector3(
            (v.X * m.M11) + (v.Y * m.M21) + (v.Z * m.M31),
            (v.X * m.M12) + (v.Y * m.M22) + (v.Z * m.M32),
            (v.X * m.M13) + (v.Y * m.M23) + (v.Z * m.M33));
    }
}
