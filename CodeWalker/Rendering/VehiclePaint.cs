using System.Numerics;
using CodeWalker.Mathematics;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// Colours the renderer multiplies into vehicle paint / interior / dash geometry. Alpha 0 on a colour means "leave that part stock".
    /// </summary>
    public class VehiclePaint
    {
        public bool Enabled;
        public Color4 Primary, Secondary, Pearl, Wheel, Interior, Dash;
    }
}
