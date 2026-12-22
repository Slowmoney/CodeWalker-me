using System;
using System.Runtime.InteropServices;

namespace CodeWalker.Mathematics
{
    // Half-precision floats with SharpDX's packing. float -> half TRUNCATES the mantissa (the base/shift tables of
    // "Fast Half Float Conversions", J. van der Zijp, which SharpDX.HalfUtils used); System.Half rounds to nearest,
    // so ~41% of floats would get another bit pattern and vertex data imported from XML would change.
    // half -> float uses SharpDX's table unpack too: it matches System.Half except for NaNs, whose payload it keeps unquieted.
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    public struct Half : IEquatable<Half>
    {
        public ushort RawValue;

        public Half(float value) { RawValue = Pack(value); }
        public Half(ushort rawValue) { RawValue = rawValue; }

        public static implicit operator float(Half h) => Unpack(h.RawValue);
        public static implicit operator Half(float f) => new Half(f);
        public static implicit operator System.Half(Half h) => BitConverter.UInt16BitsToHalf(h.RawValue);

        public static float[] ConvertToFloat(Half[] values)
        {
            var r = new float[values.Length];
            for (int i = 0; i < values.Length; i++) r[i] = Unpack(values[i].RawValue);
            return r;
        }
        public static Half[] ConvertToHalf(float[] values)
        {
            var r = new Half[values.Length];
            for (int i = 0; i < values.Length; i++) r[i] = new Half(values[i]);
            return r;
        }

        //SharpDX's table unpack: same as System.Half for every value except NaNs, whose payload it keeps unquieted (7C01 -> 7F802000)
        public static float Unpack(ushort h) => BitConverter.UInt32BitsToSingle(UnpackMantissa[UnpackOffset[h >> 10] + (h & 0x3ff)] + UnpackExponent[h >> 10]);
        static readonly uint[] UnpackMantissa = BuildUnpackMantissa();
        static readonly uint[] UnpackExponent = BuildUnpackExponent();
        static readonly uint[] UnpackOffset = BuildUnpackOffset();
        static uint[] BuildUnpackMantissa()
        {
            var t = new uint[2048];
            for (int i = 1; i < 1024; i++)
            {
                uint m = (uint)i << 13, e = 0;
                while ((m & 0x00800000) == 0) { e -= 0x00800000; m <<= 1; }
                m &= ~0x00800000u; e += 0x38800000;
                t[i] = m | e;
            }
            for (int i = 1024; i < 2048; i++) t[i] = 0x38000000u + ((uint)(i - 1024) << 13);
            return t;
        }
        static uint[] BuildUnpackExponent()
        {
            var t = new uint[64];
            for (int i = 1; i < 31; i++) t[i] = (uint)i << 23;
            t[31] = 0x47800000; t[32] = 0x80000000;
            for (int i = 33; i < 63; i++) t[i] = 0x80000000u + ((uint)(i - 32) << 23);
            t[63] = 0xc7800000;
            return t;
        }
        static uint[] BuildUnpackOffset()
        {
            var t = new uint[64];
            for (int i = 1; i < 64; i++) t[i] = 1024;
            t[32] = 0;
            return t;
        }

        public static ushort Pack(float f)
        {
            uint i = BitConverter.SingleToUInt32Bits(f);
            return (ushort)(BaseTable[(i >> 23) & 0x1ff] + ((i & 0x007fffff) >> ShiftTable[i >> 23]));
        }

        private static readonly ushort[] BaseTable = new ushort[512];
        private static readonly byte[] ShiftTable = new byte[512];
        static Half()
        {
            for (int i = 0; i < 256; i++)
            {
                int e = i - 127;
                ushort b; byte s;
                if (e < -24) { b = 0x0000; s = 24; }                          // too small: zero
                else if (e < -14) { b = (ushort)(0x0400 >> (-e - 14)); s = (byte)(-e - 1); } // denormal
                else if (e <= 15) { b = (ushort)((e + 15) << 10); s = 13; }   // normal
                else if (e < 128) { b = 0x7C00; s = 24; }                     // too large: infinity
                else { b = 0x7C00; s = 13; }                                  // infinity and NaN
                BaseTable[i] = b; BaseTable[i | 0x100] = (ushort)(b | 0x8000);
                ShiftTable[i] = s; ShiftTable[i | 0x100] = s;
            }
        }

        public bool Equals(Half other) => RawValue == other.RawValue;
        public override bool Equals(object obj) => obj is Half h && Equals(h);
        public override int GetHashCode() => RawValue;
        public override string ToString() => Unpack(RawValue).ToString();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    public struct Half2 : IEquatable<Half2>
    {
        public Half X, Y;
        public Half2(Half x, Half y) { X = x; Y = y; }
        public Half2(float x, float y) { X = new Half(x); Y = new Half(y); }
        public Half2(ushort x, ushort y) { X = new Half(x); Y = new Half(y); }
        public bool Equals(Half2 o) => X.Equals(o.X) && Y.Equals(o.Y);
        public override bool Equals(object obj) => obj is Half2 h && Equals(h);
        public override int GetHashCode() => (X.RawValue << 16) | Y.RawValue;
        public static explicit operator System.Numerics.Vector2(Half2 h) => new System.Numerics.Vector2((float)h.X, (float)h.Y);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    public struct Half4 : IEquatable<Half4>
    {
        public Half X, Y, Z, W;
        public Half4(Half x, Half y, Half z, Half w) { X = x; Y = y; Z = z; W = w; }
        public Half4(float x, float y, float z, float w) { X = new Half(x); Y = new Half(y); Z = new Half(z); W = new Half(w); }
        public Half4(ushort x, ushort y, ushort z, ushort w) { X = new Half(x); Y = new Half(y); Z = new Half(z); W = new Half(w); }
        public bool Equals(Half4 o) => X.Equals(o.X) && Y.Equals(o.Y) && Z.Equals(o.Z) && W.Equals(o.W);
        public override bool Equals(object obj) => obj is Half4 h && Equals(h);
        public override int GetHashCode() => HashCode.Combine(X.RawValue, Y.RawValue, Z.RawValue, W.RawValue);
        public static explicit operator System.Numerics.Vector4(Half4 h) => new System.Numerics.Vector4((float)h.X, (float)h.Y, (float)h.Z, (float)h.W);
    }
}
