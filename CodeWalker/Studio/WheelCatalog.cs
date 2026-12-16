using System;
using System.Collections.Generic;
using CodeWalker.GameFiles;

namespace CodeWalker.Studio
{
    /// <summary>One wheel model from carcols (CVehicleModelInfoVarGlobal.Wheels), as listed in the mod shop.</summary>
    public class WheelEntry
    {
        /// <summary>Position in the flattened list (type after type); this is what StudioState.WheelIndex holds.</summary>
        public int Flat;
        public int Type;
        public string TypeName;
        /// <summary>Position inside its type.</summary>
        public int Index;
        public string Name;
        public string Label;
        public MetaHash ModelHash;
        public float RimRadius;
        public bool Rear;
        public override string ToString() { return string.IsNullOrEmpty(Label) ? Name : Label; }
    }

    public static class WheelCatalog
    {
        //order of CVehicleModelInfoVarGlobal.Wheels (the VWT_* comments in carcols.meta)
        private static readonly string[] TypeNames = { "Sport", "Muscle", "Lowrider", "SUV", "Offroad", "Tuner", "Bike", "High End", "Benny's" };

        public static string TypeName(int type) { return (type >= 0 && type < TypeNames.Length) ? TypeNames[type] : "Type " + type; }

        public static List<WheelEntry> FromCache(GameFileCache gfc)
        {
            var list = new List<WheelEntry>();
            var table = gfc?.VehicleGlobalColors?.Wheels;
            if (table == null) return list;
            for (int t = 0; t < table.Length; t++)
            {
                var arr = table[t];
                if (arr == null) continue;
                for (int i = 0; i < arr.Length; i++)
                {
                    var w = arr[i];
                    if (w == null) continue;
                    var name = JenkIndex.TryGetString(w.wheelName);
                    list.Add(new WheelEntry
                    {
                        Flat = list.Count, Type = t, TypeName = TypeName(t), Index = i,
                        Name = string.IsNullOrEmpty(name) ? "0x" + w.wheelName.Hash.ToString("X8") : name,
                        Label = w.modShopLabel, ModelHash = w.wheelName, RimRadius = w.rimRadius, Rear = w.rear,
                    });
                }
            }
            return list;
        }
    }
}
