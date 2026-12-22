using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using CodeWalker.GameFiles;
using CodeWalker.Mathematics;

namespace RenderLookTests
{
    static partial class Program
    {
        //vectors keep SharpDX's text ("X:1 Y:2 Z:3") wherever the UI shows them
        static void RegisterVectorText()
        {
            Register("VectorTextUnchanged", T_VectorTextUnchanged);
        }

        static void T_VectorTextUnchanged()
        {
            var old = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            try
            {
                var item = new WatermapFile.WaterPool { Position = new Vector3(1, 2, 3), Size = new Vector3(4, 5, 6) };
                var s = item.ToString();
                Check("watermap-item-text", s.Contains("Size: X:4 Y:5 Z:6") && s.Contains("Pos: X:1 Y:2 Z:3"), s);

                CodeWalker.MathTypeConverters.Register();
                Check("grid-vector3", TypeDescriptor.GetConverter(typeof(Vector3)).ConvertToString(new Vector3(1, 2, 3)) == "X:1 Y:2 Z:3");
                Check("grid-vector2", TypeDescriptor.GetConverter(typeof(Vector2)).ConvertToString(new Vector2(1, 2)) == "X:1 Y:2");
                Check("grid-vector4", TypeDescriptor.GetConverter(typeof(Vector4)).ConvertToString(new Vector4(1, 2, 3, 4)) == "X:1 Y:2 Z:3 W:4");
                Check("grid-quaternion", TypeDescriptor.GetConverter(typeof(Quaternion)).ConvertToString(new Quaternion(1, 2, 3, 4)) == "X:1 Y:2 Z:3 W:4");
                Check("grid-matrix", TypeDescriptor.GetConverter(typeof(Matrix4x4)).ConvertToString(Matrix4x4.Identity) == MathCompat.ToText(Matrix4x4.Identity));
            }
            finally { CultureInfo.CurrentCulture = old; }
        }
    }
}
