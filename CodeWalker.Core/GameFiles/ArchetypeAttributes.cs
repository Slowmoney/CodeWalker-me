using System;

namespace CodeWalker.GameFiles
{
    /// <summary>
    /// The "special attribute" of an archetype (CBaseArchetypeDef.specialAttribute): one of 32 mutually exclusive values,
    /// MODEL_ATTRIBUTE_* in the game's BaseModelInfo.h. It is a number, not a set of bits.
    /// </summary>
    public static class ArchetypeAttributes
    {
        public const uint NothingSpecial = 0;
        public const uint Ladder = 2;
        public const uint TrafficLight = 3;
        public const uint BendablePlant = 4;
        public const uint GarageDoor = 5;
        public const uint MloWaterLevel = 6;
        public const uint NormalDoor = 7;
        public const uint SlidingDoor = 8;
        public const uint BarrierDoor = 9;
        public const uint SlidingDoorVertical = 10;
        public const uint RailCrossingDoor = 12;

        private static readonly string[] names =
        {
            "Nothing special",                       //0
            "Unused (1)",                            //1
            "Ladder",                                //2
            "Traffic light",                         //3
            "Bendable plant",                        //4
            "Garage door",                           //5
            "MLO water level",                       //6
            "Normal door",                           //7
            "Sliding door",                          //8
            "Barrier door",                          //9
            "Sliding door (vertical)",               //10
            "Noisy bush",                            //11
            "Rail crossing door",                    //12
            "Noisy deformable bush",                 //13
            "Single axis rotation",                  //14
            "Has dynamic cover bound",               //15
            "Rumble on light collision with vehicle",//16
            "Rail crossing light",                   //17
            //18..31: the values after 17 (unused, debug, rubbish, clock, deprecated tree, street light) are listed in the game source
            //with one entry too many for 5 bits, so their numbers are not certain and they are not named here
        };

        public static string GetName(uint attribute)
        {
            if (attribute < names.Length) return names[attribute];
            return (attribute <= 31) ? "Not named (18..31)" : "Out of range (the game masks it with 31)";
        }

        public static bool IsDoor(uint attribute)
        {
            return attribute == GarageDoor || attribute == NormalDoor || attribute == SlidingDoor ||
                   attribute == BarrierDoor || attribute == SlidingDoorVertical || attribute == RailCrossingDoor;
        }
    }
}
