using System;
using System.Collections.Generic;
using System.Globalization;

namespace CodeWalker.Studio
{
    public enum StudioRenderMode { Solid, Wireframe, Material, Rendered }
    public enum PaintFinish { Classic, Matte, Chrome, Worn, Metal }

    /// <summary>
    /// Everything the user can toggle in Studio. The UI writes it, the render loop and MCP read it.
    /// Variants (paint, livery, mods, parts) belong to one vehicle: choosing another vehicle clears them.
    /// </summary>
    public class StudioState
    {
        private int version;
        public int Version { get { return version; } }

        /// <summary>(state, property name). Raised on the thread that made the change.</summary>
        public event Action<StudioState, string> Changed;

        private string vehicleName;
        public string VehicleName
        {
            get { return vehicleName; }
            set
            {
                if (vehicleName == value) return;
                vehicleName = value;
                ClearVariant();
                Raise("VehicleName");
            }
        }

        private bool highDetail = true;
        public bool HighDetail { get { return highDetail; } set { if (highDetail != value) { highDetail = value; Raise("HighDetail"); } } }

        private int? primary, secondary, pearl, wheel, interior, dash, livery, wheelIndex;
        public int? PrimaryColorId { get { return primary; } set { if (primary != value) { primary = value; Raise("PrimaryColorId"); } } }
        public int? SecondaryColorId { get { return secondary; } set { if (secondary != value) { secondary = value; Raise("SecondaryColorId"); } } }
        public int? PearlColorId { get { return pearl; } set { if (pearl != value) { pearl = value; Raise("PearlColorId"); } } }
        public int? WheelColorId { get { return wheel; } set { if (wheel != value) { wheel = value; Raise("WheelColorId"); } } }
        public int? InteriorColorId { get { return interior; } set { if (interior != value) { interior = value; Raise("InteriorColorId"); } } }
        public int? DashColorId { get { return dash; } set { if (dash != value) { dash = value; Raise("DashColorId"); } } }
        public int? LiveryIndex { get { return livery; } set { if (livery != value) { livery = value; Raise("LiveryIndex"); } } }
        public int? WheelIndex { get { return wheelIndex; } set { if (wheelIndex != value) { wheelIndex = value; Raise("WheelIndex"); } } }

        private PaintFinish finish;
        public PaintFinish PrimaryFinish { get { return finish; } set { if (finish != value) { finish = value; Raise("PrimaryFinish"); } } }

        /// <summary>eVehicleModType -> option index; absent = stock.</summary>
        public Dictionary<int, int> ModSelection { get; } = new Dictionary<int, int>();
        /// <summary>Part/bone names hidden by the user.</summary>
        public HashSet<string> HiddenParts { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private bool hideStockBody;
        public bool HideStockBody { get { return hideStockBody; } set { if (hideStockBody != value) { hideStockBody = value; Raise("HideStockBody"); } } }

        private string isolatedPart;
        public string IsolatedPart { get { return isolatedPart; } set { if (isolatedPart != value) { isolatedPart = value; Raise("IsolatedPart"); } } }

        private StudioRenderMode renderMode = StudioRenderMode.Rendered;   //what a new window shows: the full game shading
        public StudioRenderMode RenderMode { get { return renderMode; } set { if (renderMode != value) { renderMode = value; Raise("RenderMode"); } } }

        /// <summary>Call after mutating ModSelection / HiddenParts directly.</summary>
        public void Touch(string name) { Raise(name); }

        public void ResetVariant()
        {
            ClearVariant();
            Raise("Variant");
        }

        private void ClearVariant()
        {
            primary = secondary = pearl = wheel = interior = dash = livery = wheelIndex = null;
            finish = PaintFinish.Classic;
            hideStockBody = false;
            isolatedPart = null;
            ModSelection.Clear();
            HiddenParts.Clear();
        }

        private void Raise(string name)
        {
            System.Threading.Interlocked.Increment(ref version);
            var h = Changed;
            if (h != null) h(this, name);
        }

        public Dictionary<string, object> ToDictionary()
        {
            var mods = new Dictionary<string, object>();
            foreach (var kv in ModSelection) mods[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
            return new Dictionary<string, object>
            {
                { "vehicle", vehicleName },
                { "highDetail", highDetail },
                { "primary", primary }, { "secondary", secondary }, { "pearl", pearl },
                { "wheelColor", wheel }, { "interior", interior }, { "dash", dash },
                { "finish", finish.ToString() },
                { "livery", livery }, { "wheelIndex", wheelIndex },
                { "mods", mods },
                { "hideStockBody", hideStockBody },
                { "hiddenParts", new List<string>(HiddenParts) },
                { "isolatedPart", isolatedPart },
                { "renderMode", renderMode.ToString() },
                { "version", version },
            };
        }

        /// <summary>Sets a property from text (MCP / scripts). Returns false with a message instead of throwing.</summary>
        public bool TrySet(string key, string value, out string error)
        {
            error = null;
            key = (key ?? "").Trim();
            value = (value ?? "").Trim();
            int n;
            bool isInt = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
            bool isNone = (value.Length == 0) || (value == "-1") || value.Equals("none", StringComparison.OrdinalIgnoreCase);
            bool intOk = isInt || isNone;
            int? ni = isNone ? (int?)null : n;
            if (!intOk) error = "'" + value + "' is not a whole number";

            if (key.StartsWith("mod:", StringComparison.OrdinalIgnoreCase))
            {
                int type;
                if (!int.TryParse(key.Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out type)) { error = "mod type must be a number: " + key; return false; }
                if (!intOk) return false;
                if (ni == null) ModSelection.Remove(type); else ModSelection[type] = ni.Value;
                Raise("ModSelection");
                return true;
            }
            switch (key.ToLowerInvariant())
            {
                case "primary": if (!intOk) return false; PrimaryColorId = ni; return true;
                case "secondary": if (!intOk) return false; SecondaryColorId = ni; return true;
                case "pearl": if (!intOk) return false; PearlColorId = ni; return true;
                case "wheel": if (!intOk) return false; WheelColorId = ni; return true;
                case "interior": if (!intOk) return false; InteriorColorId = ni; return true;
                case "dash": if (!intOk) return false; DashColorId = ni; return true;
                case "livery": if (!intOk) return false; LiveryIndex = ni; return true;
                case "wheelindex": if (!intOk) return false; WheelIndex = ni; return true;
                case "lod":
                    HighDetail = !(value.Equals("base", StringComparison.OrdinalIgnoreCase) || value.Equals("lo", StringComparison.OrdinalIgnoreCase) || value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase));
                    error = null;
                    return true;
                case "hidestock":
                    HideStockBody = value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
                    error = null;
                    return true;
                case "finish":
                    PaintFinish f;
                    if (!Enum.TryParse(value, true, out f)) { error = "finish must be one of " + string.Join("|", Enum.GetNames(typeof(PaintFinish))); return false; }
                    PrimaryFinish = f; error = null; return true;
                case "mode":
                    StudioRenderMode m;
                    if (!Enum.TryParse(value, true, out m)) { error = "mode must be one of " + string.Join("|", Enum.GetNames(typeof(StudioRenderMode))); return false; }
                    RenderMode = m; error = null; return true;
                default:
                    error = "unknown key '" + key + "'";
                    return false;
            }
        }
    }
}
