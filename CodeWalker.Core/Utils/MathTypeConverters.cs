using System;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using CodeWalker.Mathematics;

namespace CodeWalker
{
    //Property grids show a struct through its TypeConverter, which falls back to ToString(): System.Numerics prints
    //"<1, 2, 3>" where SharpDX printed "X:1 Y:2 Z:3". Register() gives the System.Numerics types a display-only
    //converter with SharpDX's text (SharpDX's netstandard types had no converter either, so nothing became editable or read-only).
    public static class MathTypeConverters
    {
        static bool registered;

        public static void Register()
        {
            if (registered) return;
            registered = true;
            foreach (var t in new[] { typeof(Vector2), typeof(Vector3), typeof(Vector4), typeof(Quaternion), typeof(Matrix4x4) })
            {
                TypeDescriptor.AddAttributes(t, new TypeConverterAttribute(typeof(SharpDXTextConverter)));
            }
        }

        public class SharpDXTextConverter : TypeConverter
        {
            public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
            {
                if (destinationType == typeof(string))
                {
                    switch (value)
                    {
                        case Vector2 v: return MathCompat.ToText(v);
                        case Vector3 v: return MathCompat.ToText(v);
                        case Vector4 v: return MathCompat.ToText(v);
                        case Quaternion q: return MathCompat.ToText(q);
                        case Matrix4x4 m: return MathCompat.ToText(m);
                    }
                }
                return base.ConvertTo(context, culture, value, destinationType);
            }
        }
    }
}
