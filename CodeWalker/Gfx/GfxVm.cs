using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace CodeWalker.Gfx
{
    public sealed class AsUndefined
    {
        public static readonly AsUndefined V = new AsUndefined();
        private AsUndefined() { }
        public override string ToString() { return "undefined"; }
    }

    /// <summary>An ActionScript object. Also an Array when Items is set.</summary>
    public class AsObject
    {
        public Dictionary<string, object> Props = new Dictionary<string, object>();
        public AsObject Proto;
        public List<object> Items;
        public Dictionary<string, AsFunc[]> Accessors;   //addProperty: getter, setter

        public virtual object Get(string name)
        {
            if (Items != null)
            {
                if (name == "length") return (double)Items.Count;
                int i;
                if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out i)) return (i < Items.Count) ? Items[i] : AsUndefined.V;
            }
            for (var o = this; o != null; o = o.Proto)
            {
                object v;
                if (o.Props.TryGetValue(name, out v)) return v;
            }
            return AsUndefined.V;
        }
        public bool Has(string name)
        {
            for (var o = this; o != null; o = o.Proto) if (o.Props.ContainsKey(name)) return true;
            return false;
        }
        public void Set(string name, object v)
        {
            if (Items != null)
            {
                int i;
                if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out i) && (i < 100000))
                {
                    while (Items.Count <= i) Items.Add(AsUndefined.V);
                    Items[i] = v;
                    return;
                }
                if (name == "length") { int n = (int)Math.Max(0, Math.Min(100000, GfxVm.ToNum(v))); while (Items.Count > n) Items.RemoveAt(Items.Count - 1); while (Items.Count < n) Items.Add(AsUndefined.V); return; }
            }
            Props[name] = v;
        }
    }

    public class AsFunc : AsObject
    {
        public byte[] Code; public int Start, Size;
        public string[] Params; public int[] ParamRegs;
        public int Flags; public bool V2;
        public string[] Pool;
        public GfxClip Clip;
        public List<Dictionary<string, object>> Scopes;
        public string Name;
        public Func<object, object[], object> Native;   //(this, arguments)

        public override object Get(string name)
        {
            if ((name == "prototype") && !Props.ContainsKey("prototype")) Props["prototype"] = new AsObject();
            return base.Get(name);
        }
    }

    internal class AsThrow : Exception { public object Value; }
    internal class AsAbort : Exception { }

    internal class AsFrame
    {
        public byte[] Code;
        public string[] Pool = new string[0];
        public GfxClip Clip;            //the timeline the code belongs to
        public GfxClip Target;          //setTarget
        public object This;
        public List<Dictionary<string, object>> Scopes;   //innermost first; the last one is the variables of the clip
        public object[] Regs = new object[256];
        public List<object> Stack = new List<object>();
        public object[] Args = new object[0];
        public List<object> With = new List<object>();
        public bool Returned;
        public object ReturnValue = AsUndefined.V;
    }

    /// <summary>
    /// A small ActionScript 2 virtual machine: enough to run the frame scripts, classes and functions of a Scaleform movie
    /// (variables, objects, arrays, calls, classes and prototypes, timeline control). The movie it runs in is a GfxMovie.
    /// </summary>
    public class GfxVm
    {
        public GfxMovie Movie;
        public AsObject Global = new AsObject();
        public int Budget;
        private int depth;
        private readonly Random rng = new Random(1);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private static readonly string[] PropNames = { "_x", "_y", "_xscale", "_yscale", "_currentframe", "_totalframes", "_alpha", "_visible", "_width", "_height", "_rotation", "_target", "_framesloaded", "_name", "_droptarget", "_url", "_highquality", "_focusrect", "_soundbuftime", "_quality", "_xmouse", "_ymouse" };

        public GfxVm(GfxMovie movie)
        {
            Movie = movie;
            InitGlobals();
        }

        // ------------------------------------------------------------------ values

        public static bool ToBool(object v)
        {
            if ((v == null) || (v is AsUndefined)) return false;
            if (v is bool) return (bool)v;
            if (v is double) { var d = (double)v; return (d != 0) && !double.IsNaN(d); }
            var s = v as string;
            if (s != null) return s.Length > 0;
            return true;
        }

        public static double ToNum(object v)
        {
            if (v == null) return 0;
            if (v is double) return (double)v;
            if (v is bool) return ((bool)v) ? 1 : 0;
            var s = v as string;
            if (s != null)
            {
                s = s.Trim();
                double d;
                if (s.Length == 0) return double.NaN;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                return double.NaN;
            }
            return double.NaN;
        }

        public static string NumToStr(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            if (double.IsPositiveInfinity(d)) return "Infinity";
            if (double.IsNegativeInfinity(d)) return "-Infinity";
            if ((d == Math.Floor(d)) && (Math.Abs(d) < 1e15)) return ((long)d).ToString(CultureInfo.InvariantCulture);
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        public static string ToStr(object v)
        {
            if (v == null) return "null";
            if (v is AsUndefined) return "undefined";
            if (v is bool) return ((bool)v) ? "true" : "false";
            if (v is double) return NumToStr((double)v);
            var s = v as string;
            if (s != null) return s;
            var c = v as GfxClip;
            if (c != null) return c.Path;
            var f = v as AsFunc;
            if (f != null) return "[type Function]";
            var o = v as AsObject;
            if (o != null)
            {
                if (o.Items != null)
                {
                    var parts = new List<string>();
                    foreach (var i in o.Items) parts.Add(ToStr(i));
                    return string.Join(",", parts);
                }
                return "[object Object]";
            }
            return v.ToString();
        }

        private static int ToInt32(object v)
        {
            var d = ToNum(v);
            if (double.IsNaN(d) || double.IsInfinity(d)) return 0;
            return unchecked((int)(long)d);
        }

        private static bool LooseEq(object a, object b)
        {
            bool au = (a == null) || (a is AsUndefined), bu = (b == null) || (b is AsUndefined);
            if (au || bu) return au && bu;
            if ((a is double) && (b is double)) return (double)a == (double)b;
            if ((a is string) && (b is string)) return (string)a == (string)b;
            if ((a is bool) && (b is bool)) return (bool)a == (bool)b;
            if (((a is double) || (a is bool) || (a is string)) && ((b is double) || (b is bool) || (b is string))) return ToNum(a) == ToNum(b);
            return ReferenceEquals(a, b);
        }

        private static bool StrictEq(object a, object b)
        {
            if ((a == null) && (b == null)) return true;
            if ((a == null) || (b == null)) return false;
            if (a.GetType() != b.GetType()) return false;
            if (a is double) return (double)a == (double)b;
            if (a is string) return (string)a == (string)b;
            if (a is bool) return (bool)a == (bool)b;
            return ReferenceEquals(a, b);
        }

        private static string TypeOf(object v)
        {
            if (v == null) return "null";
            if (v is AsUndefined) return "undefined";
            if (v is double) return "number";
            if (v is string) return "string";
            if (v is bool) return "boolean";
            if (v is AsFunc) return "function";
            if (v is GfxClip) return "movieclip";
            return "object";
        }

        private static AsFunc Fn(Func<object, object[], object> f) { return new AsFunc { Native = f }; }
        private static object Arg(object[] a, int i) { return (i < a.Length) ? a[i] : AsUndefined.V; }

        // ------------------------------------------------------------------ globals

        private void InitGlobals()
        {
            var g = Global.Props;
            var objectCtor = Fn((t, a) => new AsObject());
            objectCtor.Props["registerClass"] = Fn((t, a) =>
            {
                var cls = Arg(a, 1) as AsFunc;
                if (cls != null) Movie.RegisteredClasses[ToStr(Arg(a, 0))] = cls; else Movie.RegisteredClasses.Remove(ToStr(Arg(a, 0)));
                return true;
            });
            g["Object"] = objectCtor;
            g["Array"] = Fn((t, a) =>
            {
                var o = new AsObject { Items = new List<object>() };
                if ((a.Length == 1) && (a[0] is double)) { int n = (int)Math.Max(0, Math.Min(100000, (double)a[0])); for (int i = 0; i < n; i++) o.Items.Add(AsUndefined.V); }
                else o.Items.AddRange(a);
                return o;
            });
            var math = new AsObject();
            math.Props["PI"] = Math.PI;
            math.Props["floor"] = Fn((t, a) => Math.Floor(ToNum(Arg(a, 0))));
            math.Props["ceil"] = Fn((t, a) => Math.Ceiling(ToNum(Arg(a, 0))));
            math.Props["round"] = Fn((t, a) => Math.Floor(ToNum(Arg(a, 0)) + 0.5));
            math.Props["abs"] = Fn((t, a) => Math.Abs(ToNum(Arg(a, 0))));
            math.Props["sqrt"] = Fn((t, a) => Math.Sqrt(ToNum(Arg(a, 0))));
            math.Props["sin"] = Fn((t, a) => Math.Sin(ToNum(Arg(a, 0))));
            math.Props["cos"] = Fn((t, a) => Math.Cos(ToNum(Arg(a, 0))));
            math.Props["atan2"] = Fn((t, a) => Math.Atan2(ToNum(Arg(a, 0)), ToNum(Arg(a, 1))));
            math.Props["pow"] = Fn((t, a) => Math.Pow(ToNum(Arg(a, 0)), ToNum(Arg(a, 1))));
            math.Props["min"] = Fn((t, a) => Math.Min(ToNum(Arg(a, 0)), ToNum(Arg(a, 1))));
            math.Props["max"] = Fn((t, a) => Math.Max(ToNum(Arg(a, 0)), ToNum(Arg(a, 1))));
            math.Props["random"] = Fn((t, a) => rng.NextDouble());
            math.Props["tan"] = Fn((t, a) => Math.Tan(ToNum(Arg(a, 0))));
            math.Props["asin"] = Fn((t, a) => Math.Asin(ToNum(Arg(a, 0))));
            math.Props["acos"] = Fn((t, a) => Math.Acos(ToNum(Arg(a, 0))));
            math.Props["atan"] = Fn((t, a) => Math.Atan(ToNum(Arg(a, 0))));
            math.Props["exp"] = Fn((t, a) => Math.Exp(ToNum(Arg(a, 0))));
            math.Props["log"] = Fn((t, a) => Math.Log(ToNum(Arg(a, 0))));
            g["Math"] = math;

            var ext = new AsObject();
            ext.Props["call"] = Fn((t, a) =>
            {
                var parts = new List<string>();
                for (int i = 1; i < a.Length; i++) parts.Add(Describe(a[i]));
                Movie.Out("-> game: " + ToStr(Arg(a, 0)) + "(" + string.Join(", ", parts) + ")");
                return AsUndefined.V;
            });
            ext.Props["addCallback"] = Fn((t, a) =>
            {
                Movie.Callbacks[ToStr(Arg(a, 0))] = new KeyValuePair<object, object>(Arg(a, 1), Arg(a, 2));
                return true;
            });
            var external = new AsObject(); external.Props["ExternalInterface"] = ext;
            var flash = new AsObject(); flash.Props["external"] = external;
            g["flash"] = flash;

            var stage = new AsObject();
            stage.Props["width"] = Math.Max(1.0, Movie.File.Stage.Width / 20.0);
            stage.Props["height"] = Math.Max(1.0, Movie.File.Stage.Height / 20.0);
            g["Stage"] = stage;
            g["Key"] = new AsObject();

            g["trace"] = Fn((t, a) => { Movie.Out(ToStr(Arg(a, 0))); return AsUndefined.V; });
            //console.log(x) / console.dir(x): objects are written out with their members
            var console = new AsObject();
            Func<object, object[], object> logFn = (t, a) =>
            {
                var sb = new StringBuilder();
                for (int i = 0; i < a.Length; i++) { if (i > 0) sb.Append(' '); sb.Append((a[i] is string) ? (string)a[i] : Inspect(a[i], 3)); }
                Movie.Out(sb.ToString());
                return AsUndefined.V;
            };
            foreach (var nm in new[] { "log", "dir", "info", "warn", "error", "debug" }) console.Props[nm] = Fn(logFn);
            g["console"] = console;
            g["dump"] = Fn((t, a) => { Movie.Out(Inspect(Arg(a, 0), 4)); return AsUndefined.V; });
            g["fscommand"] = Fn((t, a) => { Movie.Out("-> game fscommand: " + ToStr(Arg(a, 0)) + " " + ToStr(Arg(a, 1))); return AsUndefined.V; });
            g["ASSetPropFlags"] = Fn((t, a) => AsUndefined.V);
            g["setInterval"] = Fn((t, a) => 0.0);
            g["setTimeout"] = Fn((t, a) => 0.0);
            g["clearInterval"] = Fn((t, a) => AsUndefined.V);
            g["getTimer"] = Fn((t, a) => (double)clock.ElapsedMilliseconds);
            g["random"] = Fn((t, a) => Math.Floor(rng.NextDouble() * ToNum(Arg(a, 0))));
            g["int"] = Fn((t, a) => (double)ToInt32(Arg(a, 0)));
            g["Number"] = Fn((t, a) => ToNum(Arg(a, 0)));
            g["String"] = Fn((t, a) => ToStr(Arg(a, 0)));
            g["Boolean"] = Fn((t, a) => ToBool(Arg(a, 0)));
            g["isNaN"] = Fn((t, a) => double.IsNaN(ToNum(Arg(a, 0))));
            g["parseFloat"] = Fn((t, a) => ToNum(Arg(a, 0)));
            g["parseInt"] = Fn((t, a) =>
            {
                var s = ToStr(Arg(a, 0)).Trim();
                int radix = (a.Length > 1) ? ToInt32(a[1]) : 10;
                if ((radix == 10) && (s.StartsWith("0x") || s.StartsWith("0X"))) { radix = 16; s = s.Substring(2); }
                if ((radix < 2) || (radix > 16)) radix = 10;
                double r = 0; int n = 0;
                foreach (var c in s)
                {
                    int dv = (c >= '0' && c <= '9') ? c - '0' : (c >= 'a' && c <= 'f') ? c - 'a' + 10 : (c >= 'A' && c <= 'F') ? c - 'A' + 10 : 99;
                    if (dv >= radix) break;
                    r = r * radix + dv; n++;
                }
                return (n == 0) ? double.NaN : r;
            });
        }

        //how a value reads in the output
        public static string Describe(object v) { return Describe(v, 0); }

        private static string Describe(object v, int level)
        {
            var s = v as string;
            if (s != null) return "\"" + s + "\"";
            var c = v as GfxClip;
            if (c != null) return "[MovieClip " + c.Path + " " + (c.Frame + 1) + "/" + c.Timeline.FrameCount + "]";
            var f = v as AsFunc;
            if (f != null) return FuncText(f);
            var o = v as AsObject;
            if (o != null)
            {
                if (level >= 1) return (o.Items != null) ? "[" + o.Items.Count + " items]" : "{" + o.Props.Count + " members}";
                var parts = new List<string>();
                if (o.Items != null)
                {
                    foreach (var i in o.Items) { parts.Add(Describe(i, level + 1)); if (parts.Count > 20) { parts.Add("..."); break; } }
                    return "[" + string.Join(", ", parts) + "]";
                }
                foreach (var kv in o.Props)
                {
                    if (kv.Key == "__constructor__") continue;
                    parts.Add(kv.Key + ": " + Describe(kv.Value, level + 1));
                    if (parts.Count >= 8) { parts.Add("..."); break; }
                }
                return "{" + string.Join(", ", parts) + "}";
            }
            return ToStr(v);
        }

        private static string FuncText(AsFunc f)
        {
            if (f.Native != null) return "function (built in)";
            return "function " + (f.Name ?? "") + "(" + (f.Params != null ? string.Join(", ", f.Params) : "") + ")";
        }

        /// <summary>A value written out with its members, nested down to maxDepth levels (console.log, the call box).</summary>
        public static string Inspect(object v, int maxDepth)
        {
            var sb = new StringBuilder();
            Insp(sb, v, 0, maxDepth, new List<object>());
            return sb.ToString();
        }

        private static void Insp(StringBuilder sb, object v, int level, int maxDepth, List<object> path)
        {
            if (sb.Length > 30000) { sb.Append("..."); return; }
            string pad = new string(' ', (level + 1) * 2), endPad = new string(' ', level * 2);
            var c = v as GfxClip;
            var o = v as AsObject;
            if ((c == null) && ((o == null) || (v is AsFunc && ((AsFunc)v).Props.Count == 0))) { sb.Append(Describe(v, 1)); return; }
            foreach (var p in path) if (ReferenceEquals(p, v)) { sb.Append("<circular>"); return; }
            if (level >= maxDepth) { sb.Append(Describe(v, 1)); return; }
            path.Add(v);
            if (c != null)
            {
                sb.Append("MovieClip " + c.Path + " {\n");
                sb.Append(pad + "_currentframe: " + (c.Frame + 1) + " / " + c.Timeline.FrameCount + (c.Playing ? "  (playing)" : "  (stopped)") + "\n");
                sb.Append(pad + "_visible: " + (c.Visible ? "true" : "false") + "   _alpha: " + (c.AlphaSet ? c.Alpha : c.PlacedAlpha()) * 100.0 + "\n");
                if (c.ClassCtor != null) sb.Append(pad + "class: " + FuncText(c.ClassCtor) + "\n");
                foreach (var ch in c.Children.Values)
                {
                    sb.Append(pad + (ch.Name ?? ("instance" + ch.Depth)) + ": ");
                    Insp(sb, ch, level + 1, maxDepth, path);
                    sb.Append("\n");
                }
                foreach (var kv in c.Vars)
                {
                    sb.Append(pad + kv.Key + ": ");
                    Insp(sb, kv.Value, level + 1, maxDepth, path);
                    sb.Append("\n");
                }
                sb.Append(endPad + "}");
            }
            else
            {
                var fn = o as AsFunc;
                bool arr = o.Items != null;
                sb.Append(fn != null ? FuncText(fn) + " " : "").Append(arr ? "[\n" : "{\n");
                if (arr)
                    for (int i = 0; i < o.Items.Count; i++)
                    {
                        if (i >= 100) { sb.Append(pad + "... (" + (o.Items.Count - i) + " more)\n"); break; }
                        sb.Append(pad + "[" + i + "]: ");
                        Insp(sb, o.Items[i], level + 1, maxDepth, path);
                        sb.Append("\n");
                    }
                int n = 0;
                foreach (var kv in o.Props)
                {
                    if (kv.Key == "__constructor__") continue;
                    if (++n > 100) { sb.Append(pad + "...\n"); break; }
                    sb.Append(pad + kv.Key + ": ");
                    Insp(sb, kv.Value, level + 1, maxDepth, path);
                    sb.Append("\n");
                }
                if ((o.Proto != null) && ((o.Proto.Props.Count > 0) || (o.Proto.Proto != null) || ((o.Proto.Items != null) && (o.Proto.Items.Count > 0))))
                {
                    sb.Append(pad + "__proto__: "); Insp(sb, o.Proto, level + 1, maxDepth, path); sb.Append("\n");
                }
                if ((sb.Length > 1) && (sb[sb.Length - 1] == '\n') && ((sb[sb.Length - 2] == '{') || (sb[sb.Length - 2] == '[')))
                    sb.Length -= 1;   //nothing inside: {} / []
                else sb.Append(endPad);
                sb.Append(arr ? "]" : "}");
            }
            path.RemoveAt(path.Count - 1);
        }

        // ------------------------------------------------------------------ entry points

        private AsFrame TopFrame(byte[] code, GfxClip clip)
        {
            var f = new AsFrame { Code = code, Clip = clip, This = clip };
            f.Scopes = new List<Dictionary<string, object>> { clip.Vars };
            return f;
        }

        public void RunCode(byte[] code, GfxClip clip)
        {
            if ((code == null) || (code.Length == 0)) return;
            var f = TopFrame(code, clip);
            Exec(f, 0, code.Length);
        }

        /// <summary>Calls a function by its path ("_root.mc.method", "SET_X"), like the game does with Invoke.</summary>
        public object InvokePath(string path, object[] args)
        {
            KeyValuePair<object, object> cb;
            if (Movie.Callbacks.TryGetValue(path, out cb))
            {
                var inst = cb.Key; var m = cb.Value;
                var mf = (m as AsFunc) ?? (GetMember(inst, ToStr(m)) as AsFunc);
                if (mf != null) return Call(mf, inst, args);
            }
            var f = TopFrame(new byte[0], Movie.Root);
            return CallNamed(f, path, args);
        }

        /// <summary>The value at a path such as "_root.mc._alpha".</summary>
        public object GetPath(string path)
        {
            return GetVariable(TopFrame(new byte[0], Movie.Root), path);
        }

        /// <summary>path = value</summary>
        public void AssignPath(string path, object value)
        {
            SetVariable(TopFrame(new byte[0], Movie.Root), path, value);
        }

        public object Call(AsFunc fn, object thisObj, object[] args)
        {
            if (fn.Native != null) return fn.Native(thisObj, args);
            if (fn.Code == null) return AsUndefined.V;
            if (depth > 40) return AsUndefined.V;
            depth++;
            try
            {
                var f = new AsFrame { Code = fn.Code, Pool = fn.Pool ?? new string[0], Clip = fn.Clip ?? Movie.Root, This = thisObj ?? (object)fn.Clip, Args = args };
                var locals = new Dictionary<string, object>();
                f.Scopes = new List<Dictionary<string, object>> { locals };
                if (fn.Scopes != null) f.Scopes.AddRange(fn.Scopes); else f.Scopes.Add(f.Clip.Vars);
                if (fn.V2)
                {
                    int r = 1;
                    if ((fn.Flags & 0x01) != 0) f.Regs[r++] = f.This;
                    if ((fn.Flags & 0x04) != 0) f.Regs[r++] = ArgsObject(f);
                    if ((fn.Flags & 0x10) != 0) f.Regs[r++] = AsUndefined.V;
                    if ((fn.Flags & 0x40) != 0) f.Regs[r++] = Movie.Root;
                    if ((fn.Flags & 0x80) != 0) f.Regs[r++] = (object)f.Clip.Parent ?? AsUndefined.V;
                    if ((fn.Flags & 0x100) != 0) f.Regs[r++] = Global;
                }
                for (int i = 0; (fn.Params != null) && (i < fn.Params.Length); i++)
                {
                    var v = (i < args.Length) ? args[i] : AsUndefined.V;
                    if ((fn.ParamRegs != null) && (fn.ParamRegs[i] != 0)) f.Regs[fn.ParamRegs[i]] = v;
                    else locals[fn.Params[i]] = v;
                }
                Exec(f, fn.Start, fn.Start + fn.Size);
                return f.ReturnValue;
            }
            finally { depth--; }
        }

        private static AsObject ArgsObject(AsFrame f)
        {
            return new AsObject { Items = new List<object>(f.Args) };
        }

        private object Construct(object ctor, object[] args)
        {
            var fn = ctor as AsFunc;
            if (fn == null) return AsUndefined.V;
            if (fn.Native != null)
            {
                var o = new AsObject();
                var r = fn.Native(o, args);
                return (r is AsObject) ? r : o;
            }
            var obj = new AsObject { Proto = fn.Get("prototype") as AsObject };
            Call(fn, obj, args);
            return obj;
        }

        // ------------------------------------------------------------------ members and variables

        private bool TryClipMember(GfxClip c, string name, out object v)
        {
            switch (name)
            {
                case "_currentframe": v = (double)(c.Frame + 1); return true;
                case "_totalframes": case "_framesloaded": v = (double)c.Timeline.FrameCount; return true;
                case "_name": v = (object)c.Name ?? ""; return true;
                case "_visible": v = c.Visible; return true;
                case "_alpha": v = (c.AlphaSet ? c.Alpha : c.PlacedAlpha()) * 100.0; return true;
                case "_parent": v = (object)c.Parent ?? AsUndefined.V; return true;
                case "_root": v = Movie.Root; return true;
                case "_target": v = c.Path; return true;
                case "_url": v = ""; return true;
                case "play": v = Fn((t, a) => { c.Playing = true; return AsUndefined.V; }); return true;
                case "stop": v = Fn((t, a) => { c.Playing = false; return AsUndefined.V; }); return true;
                case "nextFrame": v = Fn((t, a) => { c.Playing = false; c.GotoFrame(c.Frame + 1); return AsUndefined.V; }); return true;
                case "prevFrame": v = Fn((t, a) => { c.Playing = false; c.GotoFrame(c.Frame - 1); return AsUndefined.V; }); return true;
                case "gotoAndPlay": v = Fn((t, a) => { c.GotoFrameValue(Arg(a, 0)); c.Playing = true; return AsUndefined.V; }); return true;
                case "gotoAndStop": v = Fn((t, a) => { c.GotoFrameValue(Arg(a, 0)); c.Playing = false; return AsUndefined.V; }); return true;
                case "attachMovie": v = Fn((t, a) => Movie.AttachMovie(c, ToStr(Arg(a, 0)), ToStr(Arg(a, 1)), (int)ToNum(Arg(a, 2)))); return true;
                case "createEmptyMovieClip": v = Fn((t, a) => Movie.CreateEmpty(c, ToStr(Arg(a, 0)), (int)ToNum(Arg(a, 1)))); return true;
                case "removeMovieClip": v = Fn((t, a) => { c.Remove(); return AsUndefined.V; }); return true;
                case "getBytesLoaded": case "getBytesTotal": v = Fn((t, a) => 1.0); return true;
                case "hitTest": v = Fn((t, a) => false); return true;
                case "getNextHighestDepth": v = Fn((t, a) => { double m = -1; foreach (var k in c.Children.Keys) m = Math.Max(m, k); return m + 1; }); return true;
                case "addProperty": v = Fn((t, a) => { AddAccessor(c.ClassProto ?? (c.ClassProto = new AsObject()), ToStr(Arg(a, 0)), Arg(a, 1) as AsFunc, Arg(a, 2) as AsFunc); return true; }); return true;
                case "getBounds": case "getRect": v = Fn((t, a) => { var o = new AsObject(); foreach (var k in new[] { "xMin", "xMax", "yMin", "yMax" }) o.Props[k] = 0.0; return o; }); return true;
                case "moveTo": case "lineTo": case "curveTo": case "clear": case "beginFill": case "beginBitmapFill": case "beginGradientFill": case "endFill": case "lineStyle":
                case "setMask": case "swapDepths": case "startDrag": case "stopDrag": case "localToGlobal": case "globalToLocal":
                    v = Fn((t, a) => AsUndefined.V); return true;
            }
            if (c.Vars.TryGetValue(name, out v)) return true;
            var child = c.FindChild(name);
            if (child != null) { v = child; return true; }
            if (c.ClassProto != null)
            {
                v = c.ClassProto.Get(name);
                if (!(v is AsUndefined)) return true;
            }
            v = AsUndefined.V;
            return false;
        }

        public object GetMember(object o, string name)
        {
            var clip = o as GfxClip;
            if (clip != null)
            {
                object cv;
                var cac = (clip.ClassProto != null) ? FindAccessor(clip.ClassProto, name) : null;
                if ((cac != null) && (cac[0] != null)) return Call(cac[0], clip, new object[0]);
                if (TryClipMember(clip, name, out cv)) return cv;
                return AsUndefined.V;
            }
            var obj = o as AsObject;
            if (obj != null)
            {
                var ac = FindAccessor(obj, name);
                if ((ac != null) && (ac[0] != null)) return Call(ac[0], obj, new object[0]);
                var v = obj.Get(name);
                if (!(v is AsUndefined)) return v;
                var fn = obj as AsFunc;
                if (fn != null)
                {
                    if (name == "call") return Fn((t, a) => Call(fn, Arg(a, 0) is AsUndefined ? null : Arg(a, 0), a.Length > 1 ? Sub(a, 1) : new object[0]));
                    if (name == "apply") return Fn((t, a) => { var arr = Arg(a, 1) as AsObject; return Call(fn, Arg(a, 0) is AsUndefined ? null : Arg(a, 0), (arr != null && arr.Items != null) ? arr.Items.ToArray() : new object[0]); });
                }
                if (obj.Items != null) return ArrayMember(obj, name);
                if (name == "addProperty") return Fn((t, a) => { AddAccessor(obj, ToStr(Arg(a, 0)), Arg(a, 1) as AsFunc, Arg(a, 2) as AsFunc); return true; });
                if (name == "toString") return Fn((t, a) => ToStr(obj));
                if (name == "hasOwnProperty") return Fn((t, a) => obj.Props.ContainsKey(ToStr(Arg(a, 0))));
                return AsUndefined.V;
            }
            var s = o as string;
            if (s != null) return StringMember(s, name);
            if ((o is double) || (o is bool))
            {
                if (name == "toString") return Fn((t, a) => ToStr(o));
            }
            return AsUndefined.V;
        }

        private static AsFunc[] FindAccessor(AsObject o, string name)
        {
            AsFunc[] a;
            for (var p = o; p != null; p = p.Proto)
                if ((p.Accessors != null) && p.Accessors.TryGetValue(name, out a)) return a;
            return null;
        }

        private static void AddAccessor(AsObject o, string name, AsFunc getter, AsFunc setter)
        {
            if (o.Accessors == null) o.Accessors = new Dictionary<string, AsFunc[]>();
            o.Accessors[name] = new[] { getter, setter };
        }

        private static object[] Sub(object[] a, int from)
        {
            var r = new object[Math.Max(0, a.Length - from)];
            Array.Copy(a, from, r, 0, r.Length);
            return r;
        }

        private object ArrayMember(AsObject arr, string name)
        {
            switch (name)
            {
                case "push": return Fn((t, a) => { arr.Items.AddRange(a); return (double)arr.Items.Count; });
                case "pop": return Fn((t, a) => { if (arr.Items.Count == 0) return AsUndefined.V; var v = arr.Items[arr.Items.Count - 1]; arr.Items.RemoveAt(arr.Items.Count - 1); return v; });
                case "shift": return Fn((t, a) => { if (arr.Items.Count == 0) return AsUndefined.V; var v = arr.Items[0]; arr.Items.RemoveAt(0); return v; });
                case "unshift": return Fn((t, a) => { arr.Items.InsertRange(0, a); return (double)arr.Items.Count; });
                case "join": return Fn((t, a) => { var parts = new List<string>(); foreach (var i in arr.Items) parts.Add(ToStr(i)); return string.Join(a.Length > 0 ? ToStr(a[0]) : ",", parts); });
                case "indexOf": return Fn((t, a) => { for (int i = 0; i < arr.Items.Count; i++) if (StrictEq(arr.Items[i], Arg(a, 0))) return (double)i; return -1.0; });
                case "concat": return Fn((t, a) => { var r = new AsObject { Items = new List<object>(arr.Items) }; foreach (var x in a) { var xo = x as AsObject; if ((xo != null) && (xo.Items != null)) r.Items.AddRange(xo.Items); else r.Items.Add(x); } return r; });
                case "slice": return Fn((t, a) => { int s = (int)ToNum(Arg(a, 0)); int e = (a.Length > 1) ? (int)ToNum(a[1]) : arr.Items.Count; if (s < 0) s += arr.Items.Count; if (e < 0) e += arr.Items.Count; s = Math.Max(0, Math.Min(arr.Items.Count, s)); e = Math.Max(s, Math.Min(arr.Items.Count, e)); return new AsObject { Items = arr.Items.GetRange(s, e - s) }; });
                case "splice":
                    return Fn((t, a) =>
                    {
                        int s = (int)ToNum(Arg(a, 0)); if (s < 0) s += arr.Items.Count;
                        s = Math.Max(0, Math.Min(arr.Items.Count, s));
                        int n = (a.Length > 1) ? (int)ToNum(a[1]) : arr.Items.Count - s;
                        n = Math.Max(0, Math.Min(arr.Items.Count - s, n));
                        var removed = new AsObject { Items = arr.Items.GetRange(s, n) };
                        arr.Items.RemoveRange(s, n);
                        if (a.Length > 2) arr.Items.InsertRange(s, Sub(a, 2));
                        return removed;
                    });
                case "reverse": return Fn((t, a) => { arr.Items.Reverse(); return arr; });
                case "toString": return Fn((t, a) => ToStr(arr));
            }
            return AsUndefined.V;
        }

        private object StringMember(string s, string name)
        {
            switch (name)
            {
                case "length": return (double)s.Length;
                case "toUpperCase": return Fn((t, a) => s.ToUpperInvariant());
                case "toLowerCase": return Fn((t, a) => s.ToLowerInvariant());
                case "charAt": return Fn((t, a) => { int i = (int)ToNum(Arg(a, 0)); return (i >= 0 && i < s.Length) ? s[i].ToString() : ""; });
                case "indexOf": return Fn((t, a) => (double)s.IndexOf(ToStr(Arg(a, 0)), Math.Max(0, Math.Min(s.Length, a.Length > 1 ? (int)ToNum(a[1]) : 0)), StringComparison.Ordinal));
                case "substring": return Fn((t, a) => { int b = Math.Max(0, Math.Min(s.Length, (int)ToNum(Arg(a, 0)))); int e = a.Length > 1 ? Math.Max(0, Math.Min(s.Length, (int)ToNum(a[1]))) : s.Length; if (e < b) { var x = b; b = e; e = x; } return s.Substring(b, e - b); });
                case "substr": return Fn((t, a) => { int b = (int)ToNum(Arg(a, 0)); if (b < 0) b += s.Length; b = Math.Max(0, Math.Min(s.Length, b)); int n = a.Length > 1 ? (int)ToNum(a[1]) : s.Length - b; n = Math.Max(0, Math.Min(s.Length - b, n)); return s.Substring(b, n); });
                case "split": return Fn((t, a) => { var r = new AsObject { Items = new List<object>() }; var sep = ToStr(Arg(a, 0)); if (sep.Length == 0) foreach (var c in s) r.Items.Add(c.ToString()); else foreach (var p in s.Split(new[] { sep }, StringSplitOptions.None)) r.Items.Add(p); return r; });
                case "toString": return Fn((t, a) => s);
            }
            return AsUndefined.V;
        }

        public void SetMember(object o, string name, object value)
        {
            var clip = o as GfxClip;
            if (clip != null)
            {
                var sac = (clip.ClassProto != null) ? FindAccessor(clip.ClassProto, name) : null;
                if ((sac != null) && (sac[1] != null)) { Call(sac[1], clip, new object[] { value }); return; }
                switch (name)
                {
                    case "_visible": clip.Visible = ToBool(value); return;
                    case "_alpha": { var d = ToNum(value); clip.Alpha = double.IsNaN(d) ? 1f : (float)Math.Max(0, d / 100.0); clip.AlphaSet = true; return; }
                    case "_currentframe": case "_totalframes": case "_name": case "_parent": case "_root": return;
                }
                clip.Vars[name] = value;
                return;
            }
            var obj = o as AsObject;
            if (obj != null)
            {
                var oac = FindAccessor(obj, name);
                if ((oac != null) && (oac[1] != null)) { Call(oac[1], obj, new object[] { value }); return; }
                obj.Set(name, value);
            }
        }

        private static string[] SplitPath(string path)
        {
            return path.Split('.');
        }

        private object LookupIdent(AsFrame f, string id)
        {
            for (int i = f.With.Count - 1; i >= 0; i--)
            {
                var w = f.With[i];
                var wo = w as AsObject;
                if (((wo != null) && wo.Has(id)) || ((w is GfxClip) && !(GetMember(w, id) is AsUndefined))) return GetMember(w, id);
            }
            object v;
            foreach (var s in f.Scopes) if (s.TryGetValue(id, out v)) return v;
            switch (id)
            {
                case "this": return f.This ?? AsUndefined.V;
                case "_root": case "_level0": return Movie.Root;
                case "_global": return Global;
                case "arguments": return ArgsObject(f);
            }
            if (TryClipMember(f.Clip, id, out v)) return v;
            if (Global.Props.TryGetValue(id, out v)) return v;
            return AsUndefined.V;
        }

        private object GetVariable(AsFrame f, string name)
        {
            if (name.IndexOf('.') < 0) return LookupIdent(f, name);
            var parts = SplitPath(name);
            object cur = LookupIdent(f, parts[0]);
            for (int i = 1; i < parts.Length; i++)
            {
                if ((cur is AsUndefined) || (cur == null)) return AsUndefined.V;
                cur = GetMember(cur, parts[i]);
            }
            return cur;
        }

        private void SetVariable(AsFrame f, string name, object value)
        {
            int dot = name.LastIndexOf('.');
            if (dot > 0)
            {
                var owner = GetVariable(f, name.Substring(0, dot));
                SetMember(owner, name.Substring(dot + 1), value);
                return;
            }
            for (int i = f.With.Count - 1; i >= 0; i--)
            {
                var wo = f.With[i] as AsObject;
                if ((wo != null) && wo.Has(name)) { wo.Set(name, value); return; }
            }
            foreach (var s in f.Scopes) if (s.ContainsKey(name)) { s[name] = value; return; }
            if (name.StartsWith("_")) { SetMember(f.Clip, name, value); return; }
            f.Scopes[f.Scopes.Count - 1][name] = value;
        }

        // a target given to setTarget / GetProperty: a clip, or the path of one
        private GfxClip ToClip(AsFrame f, object v)
        {
            var c = v as GfxClip;
            if (c != null) return c;
            var s = v as string;
            if (s == null) return null;
            if (s.Length == 0) return f.Target ?? f.Clip;
            var r = GetVariable(f, s.Replace('/', '.').TrimStart('.')) as GfxClip;
            return r;
        }

        private object CallNamed(AsFrame f, string name, object[] args)
        {
            var tc = f.Target ?? f.Clip;
            switch (name)
            {
                case "stop": tc.Playing = false; return AsUndefined.V;
                case "play": tc.Playing = true; return AsUndefined.V;
                case "nextFrame": tc.Playing = false; tc.GotoFrame(tc.Frame + 1); return AsUndefined.V;
                case "prevFrame": tc.Playing = false; tc.GotoFrame(tc.Frame - 1); return AsUndefined.V;
                case "gotoAndPlay": tc.GotoFrameValue(Arg(args, 0)); tc.Playing = true; return AsUndefined.V;
                case "gotoAndStop": tc.GotoFrameValue(Arg(args, 0)); tc.Playing = false; return AsUndefined.V;
            }
            object thisObj = null, fn;
            int dot = name.LastIndexOf('.');
            if (dot > 0)
            {
                thisObj = GetVariable(f, name.Substring(0, dot));
                fn = GetMember(thisObj, name.Substring(dot + 1));
            }
            else fn = LookupIdent(f, name);
            var af = fn as AsFunc;
            if (af == null) { Movie.OutOnce("(not a function: " + name + ")"); return AsUndefined.V; }
            return Call(af, thisObj, args);
        }

        private static object Pop(AsFrame f)
        {
            if (f.Stack.Count == 0) return AsUndefined.V;
            var v = f.Stack[f.Stack.Count - 1];
            f.Stack.RemoveAt(f.Stack.Count - 1);
            return v;
        }
        private static void Push(AsFrame f, object v) { f.Stack.Add(v); }

        private object[] PopArgs(AsFrame f)
        {
            int n = (int)Math.Max(0, Math.Min(256, ToNum(Pop(f))));
            var a = new object[n];
            for (int i = 0; i < n; i++) a[i] = Pop(f);
            return a;
        }

        private static ushort U16(byte[] d, int q) { return (ushort)(d[q] | (d[q + 1] << 8)); }

        private static string ReadStr(byte[] d, ref int q, int lim)
        {
            int s = q;
            while ((q < lim) && (d[q] != 0)) q++;
            var r = Encoding.UTF8.GetString(d, s, q - s);
            if (q < lim) q++;
            return r;
        }

        // ------------------------------------------------------------------ the interpreter

        private int Exec(AsFrame f, int pc, int end)
        {
            var d = f.Code;
            end = Math.Min(end, d.Length);
            while ((pc >= 0) && (pc < end) && !f.Returned)
            {
                if (--Budget < 0) throw new AsAbort();
                int op = d[pc++];
                int len = 0;
                if (op >= 0x80)
                {
                    if (pc + 2 > end) break;
                    len = U16(d, pc);
                    pc += 2;
                }
                int ds = pc;
                int next = pc + len;
                if (next > end) break;
                pc = next;

                switch (op)
                {
                    case 0x00: break;
                    case 0x04: { var c = f.Target ?? f.Clip; c.Playing = false; c.GotoFrame(c.Frame + 1); break; }
                    case 0x05: { var c = f.Target ?? f.Clip; c.Playing = false; c.GotoFrame(c.Frame - 1); break; }
                    case 0x06: (f.Target ?? f.Clip).Playing = true; break;
                    case 0x07: (f.Target ?? f.Clip).Playing = false; break;
                    case 0x08: case 0x09: break;
                    case 0x0A: case 0x47: // Add / Add2
                        {
                            var b = Pop(f); var a = Pop(f);
                            if ((op == 0x47) && ((a is string) || (b is string) || (a is AsObject) || (b is AsObject))) Push(f, ToStr(a) + ToStr(b));
                            else Push(f, ToNum(a) + ToNum(b));
                            break;
                        }
                    case 0x0B: { var b = Pop(f); var a = Pop(f); Push(f, ToNum(a) - ToNum(b)); break; }
                    case 0x0C: { var b = Pop(f); var a = Pop(f); Push(f, ToNum(a) * ToNum(b)); break; }
                    case 0x0D: { var b = Pop(f); var a = Pop(f); Push(f, ToNum(a) / ToNum(b)); break; }
                    case 0x0E: { var b = Pop(f); var a = Pop(f); Push(f, ToNum(a) == ToNum(b)); break; }
                    case 0x0F: case 0x48: { var b = Pop(f); var a = Pop(f); Push(f, Less(a, b)); break; }
                    case 0x10: { var b = Pop(f); var a = Pop(f); Push(f, ToBool(a) && ToBool(b)); break; }
                    case 0x11: { var b = Pop(f); var a = Pop(f); Push(f, ToBool(a) || ToBool(b)); break; }
                    case 0x12: Push(f, !ToBool(Pop(f))); break;
                    case 0x13: { var b = Pop(f); var a = Pop(f); Push(f, ToStr(a) == ToStr(b)); break; }
                    case 0x14: case 0x31: Push(f, (double)ToStr(Pop(f)).Length); break;
                    case 0x15: case 0x35:
                        {
                            int cnt = (int)ToNum(Pop(f)); int idx = (int)ToNum(Pop(f)); var s = ToStr(Pop(f));
                            idx = Math.Max(0, idx - 1);
                            if (idx > s.Length) idx = s.Length;
                            cnt = Math.Max(0, Math.Min(cnt, s.Length - idx));
                            Push(f, s.Substring(idx, cnt));
                            break;
                        }
                    case 0x17: Pop(f); break;
                    case 0x18: Push(f, (double)ToInt32(Pop(f))); break;
                    case 0x1C: Push(f, GetVariable(f, ToStr(Pop(f)))); break;
                    case 0x1D: { var v = Pop(f); var n = ToStr(Pop(f)); SetVariable(f, n, v); break; }
                    case 0x20: { var t = Pop(f); f.Target = (ToStr(t).Length == 0) ? null : ToClip(f, t); break; }
                    case 0x21: { var b = Pop(f); var a = Pop(f); Push(f, ToStr(a) + ToStr(b)); break; }
                    case 0x22:
                        {
                            int pi = (int)ToNum(Pop(f)); var t = ToClip(f, Pop(f));
                            object v = AsUndefined.V;
                            if ((t != null) && (pi >= 0) && (pi < PropNames.Length)) TryClipMember(t, PropNames[pi], out v);
                            Push(f, v);
                            break;
                        }
                    case 0x23:
                        {
                            var v = Pop(f); int pi = (int)ToNum(Pop(f)); var t = ToClip(f, Pop(f));
                            if ((t != null) && (pi >= 0) && (pi < PropNames.Length)) SetMember(t, PropNames[pi], v);
                            break;
                        }
                    case 0x24: Pop(f); Pop(f); Pop(f); break; //duplicateMovieClip
                    case 0x25: { var c = ToClip(f, Pop(f)); if (c != null) c.Remove(); break; }
                    case 0x26: Movie.Out(ToStr(Pop(f))); break;
                    case 0x27: Pop(f); Pop(f); Pop(f); break;
                    case 0x28: break;
                    case 0x29: { var b = Pop(f); var a = Pop(f); Push(f, string.CompareOrdinal(ToStr(a), ToStr(b)) < 0); break; }
                    case 0x2A: throw new AsThrow { Value = Pop(f) };
                    case 0x2B: { var cls = Pop(f); var obj = Pop(f); Push(f, InstanceOf(obj, cls) ? obj : null); break; }
                    case 0x2C: { Pop(f); int n = (int)ToNum(Pop(f)); for (int i = 0; i < n; i++) Pop(f); break; }
                    case 0x30: Push(f, Math.Floor(rng.NextDouble() * ToNum(Pop(f)))); break;
                    case 0x32: case 0x36: { var s = ToStr(Pop(f)); Push(f, s.Length > 0 ? (double)s[0] : 0.0); break; }
                    case 0x33: case 0x37: Push(f, ((char)ToInt32(Pop(f))).ToString()); break;
                    case 0x34: Push(f, (double)clock.ElapsedMilliseconds); break;
                    case 0x3A: { var n = ToStr(Pop(f)); var o = Pop(f); var ao = o as AsObject; var c = o as GfxClip; if (ao != null) Push(f, ao.Props.Remove(n)); else if (c != null) Push(f, c.Vars.Remove(n)); else Push(f, false); break; }
                    case 0x3B: { var n = ToStr(Pop(f)); bool ok = false; foreach (var s in f.Scopes) if (s.Remove(n)) { ok = true; break; } Push(f, ok); break; }
                    case 0x3C: { var v = Pop(f); var n = ToStr(Pop(f)); f.Scopes[0][n] = v; break; }
                    case 0x3D: { var n = ToStr(Pop(f)); var args = PopArgs(f); Push(f, CallNamed(f, n, args)); break; }
                    case 0x3E: f.ReturnValue = Pop(f); f.Returned = true; break;
                    case 0x3F: { var b = Pop(f); var a = Pop(f); Push(f, ToNum(a) % ToNum(b)); break; }
                    case 0x40: { var n = ToStr(Pop(f)); var args = PopArgs(f); Push(f, Construct(GetVariable(f, n), args)); break; }
                    case 0x41: { var n = ToStr(Pop(f)); f.Scopes[0][n] = AsUndefined.V; break; }
                    case 0x42:
                        {
                            int n = (int)Math.Max(0, Math.Min(100000, ToNum(Pop(f))));
                            var arr = new AsObject { Items = new List<object>() };
                            for (int i = 0; i < n; i++) arr.Items.Add(Pop(f));
                            Push(f, arr);
                            break;
                        }
                    case 0x43:
                        {
                            int n = (int)Math.Max(0, Math.Min(100000, ToNum(Pop(f))));
                            var o = new AsObject();
                            for (int i = 0; i < n; i++) { var v = Pop(f); var k = ToStr(Pop(f)); o.Props[k] = v; }
                            Push(f, o);
                            break;
                        }
                    case 0x44: Push(f, TypeOf(Pop(f))); break;
                    case 0x45: { var c = Pop(f) as GfxClip; Push(f, c != null ? c.Path : (object)AsUndefined.V); break; }
                    case 0x46: case 0x55:
                        {
                            var o = (op == 0x46) ? GetVariable(f, ToStr(Pop(f))) : Pop(f);
                            Push(f, null);
                            foreach (var k in KeysOf(o)) Push(f, k);
                            break;
                        }
                    case 0x49: { var b = Pop(f); var a = Pop(f); Push(f, LooseEq(a, b)); break; }
                    case 0x4A: Push(f, ToNum(Pop(f))); break;
                    case 0x4B: Push(f, ToStr(Pop(f))); break;
                    case 0x4C: { var v = Pop(f); Push(f, v); Push(f, v); break; }
                    case 0x4D: { var b = Pop(f); var a = Pop(f); Push(f, b); Push(f, a); break; }
                    case 0x4E: { var n = ToStr(Pop(f)); var o = Pop(f); Push(f, GetMember(o, n)); break; }
                    case 0x4F: { var v = Pop(f); var n = ToStr(Pop(f)); var o = Pop(f); SetMember(o, n, v); break; }
                    case 0x50: Push(f, ToNum(Pop(f)) + 1); break;
                    case 0x51: Push(f, ToNum(Pop(f)) - 1); break;
                    case 0x52:
                        {
                            var n = Pop(f); var o = Pop(f); var args = PopArgs(f);
                            object fnv; object thisObj;
                            if ((n is AsUndefined) || ((n is string) && ((string)n).Length == 0)) { fnv = o; thisObj = null; }
                            else { fnv = GetMember(o, ToStr(n)); thisObj = o; }
                            var af = fnv as AsFunc;
                            if (af == null) { if (!(o is AsUndefined) && (o != null)) Movie.OutOnce("(not a function: " + ToStr(n) + ")"); Push(f, AsUndefined.V); }
                            else Push(f, Call(af, thisObj, args));
                            break;
                        }
                    case 0x53:
                        {
                            var n = Pop(f); var o = Pop(f); var args = PopArgs(f);
                            var ctor = ((n is AsUndefined) || ((n is string) && ((string)n).Length == 0)) ? o : GetMember(o, ToStr(n));
                            Push(f, Construct(ctor, args));
                            break;
                        }
                    case 0x54: { var cls = Pop(f); var obj = Pop(f); Push(f, InstanceOf(obj, cls)); break; }
                    case 0x60: { var b = Pop(f); var a = Pop(f); Push(f, (double)(ToInt32(a) & ToInt32(b))); break; }
                    case 0x61: { var b = Pop(f); var a = Pop(f); Push(f, (double)(ToInt32(a) | ToInt32(b))); break; }
                    case 0x62: { var b = Pop(f); var a = Pop(f); Push(f, (double)(ToInt32(a) ^ ToInt32(b))); break; }
                    case 0x63: { var b = Pop(f); var a = Pop(f); Push(f, (double)(ToInt32(a) << (ToInt32(b) & 31))); break; }
                    case 0x64: { var b = Pop(f); var a = Pop(f); Push(f, (double)(ToInt32(a) >> (ToInt32(b) & 31))); break; }
                    case 0x65: { var b = Pop(f); var a = Pop(f); Push(f, (double)((uint)ToInt32(a) >> (ToInt32(b) & 31))); break; }
                    case 0x66: { var b = Pop(f); var a = Pop(f); Push(f, StrictEq(a, b)); break; }
                    case 0x67: { var b = Pop(f); var a = Pop(f); Push(f, Less(b, a)); break; }
                    case 0x68: { var b = Pop(f); var a = Pop(f); Push(f, string.CompareOrdinal(ToStr(a), ToStr(b)) > 0); break; }
                    case 0x69:
                        {
                            var sup = Pop(f) as AsFunc; var sub = Pop(f) as AsFunc;
                            if ((sup != null) && (sub != null))
                            {
                                var proto = new AsObject { Proto = sup.Get("prototype") as AsObject };
                                proto.Props["__constructor__"] = sup;
                                sub.Props["prototype"] = proto;
                            }
                            break;
                        }

                    case 0x81: (f.Target ?? f.Clip).GotoFrame(U16(d, ds)); break;
                    case 0x83: { int q = ds; var url = ReadStr(d, ref q, next); var tg = ReadStr(d, ref q, next); Movie.Out("getURL " + url + " " + tg); break; }
                    case 0x87: { int r = d[ds]; var top = f.Stack.Count > 0 ? f.Stack[f.Stack.Count - 1] : AsUndefined.V; f.Regs[r] = top; break; }
                    case 0x88:
                        {
                            int q = ds; int n = U16(d, q); q += 2;
                            var pool = new string[n];
                            for (int i = 0; (i < n) && (q < next); i++) pool[i] = ReadStr(d, ref q, next);
                            f.Pool = pool;
                            break;
                        }
                    case 0x8A: case 0x8D: if (op == 0x8D) Pop(f); break;
                    case 0x8B: { int q = ds; var n = ReadStr(d, ref q, next); f.Target = (n.Length == 0) ? null : ToClip(f, n); break; }
                    case 0x8C: { int q = ds; (f.Target ?? f.Clip).GotoLabel(ReadStr(d, ref q, next)); break; }
                    case 0x8E:
                    case 0x9B:
                        {
                            int q = ds;
                            var fnName = ReadStr(d, ref q, next);
                            int n = U16(d, q); q += 2;
                            var fn = new AsFunc { Code = d, Pool = f.Pool, Clip = f.Clip, Scopes = f.Scopes, Name = fnName, V2 = (op == 0x8E) };
                            if (op == 0x8E) { q++; fn.Flags = U16(d, q); q += 2; }
                            fn.Params = new string[n]; fn.ParamRegs = new int[n];
                            for (int i = 0; (i < n) && (q < next); i++)
                            {
                                if (op == 0x8E) fn.ParamRegs[i] = d[q++];
                                fn.Params[i] = ReadStr(d, ref q, next);
                            }
                            int size = (q + 2 <= next) ? U16(d, q) : 0;
                            fn.Start = next; fn.Size = size;
                            pc = next + size;
                            if (fnName.Length > 0) f.Scopes[0][fnName] = fn; else Push(f, fn);
                            break;
                        }
                    case 0x8F:
                        {
                            int q = ds;
                            int flags = d[q++];
                            int trySize = U16(d, q); q += 2;
                            int catchSize = U16(d, q); q += 2;
                            int finallySize = U16(d, q); q += 2;
                            string cname = null; int creg = -1;
                            if ((flags & 4) != 0) creg = d[q]; else cname = ReadStr(d, ref q, next);
                            int tryEnd = next + trySize, catchEnd = tryEnd + catchSize, finEnd = catchEnd + finallySize;
                            int npc = tryEnd;
                            try
                            {
                                try
                                {
                                    npc = Exec(f, next, tryEnd);
                                    if (npc == tryEnd) npc = finEnd;
                                }
                                catch (AsThrow ex) when (catchSize > 0)
                                {
                                    if (creg >= 0) f.Regs[creg] = ex.Value; else f.Scopes[0][cname] = ex.Value;
                                    npc = Exec(f, tryEnd, catchEnd);
                                    if (npc == catchEnd) npc = finEnd;
                                }
                            }
                            finally
                            {
                                if (finallySize > 0) Exec(f, catchEnd, finEnd);
                            }
                            pc = npc;
                            break;
                        }
                    case 0x94:
                        {
                            var o = Pop(f);
                            int bodyEnd = next + U16(d, ds);
                            f.With.Add(o);
                            try { pc = Exec(f, next, bodyEnd); }
                            finally { f.With.RemoveAt(f.With.Count - 1); }
                            break;
                        }
                    case 0x96:
                        {
                            int q = ds;
                            while (q < next)
                            {
                                int t = d[q++];
                                if (t == 0) Push(f, ReadStr(d, ref q, next));
                                else if (t == 1) { Push(f, (double)BitConverter.ToSingle(d, q)); q += 4; }
                                else if (t == 2) Push(f, null);
                                else if (t == 3) Push(f, AsUndefined.V);
                                else if (t == 4) { int r = d[q++]; Push(f, f.Regs[r]); }
                                else if (t == 5) Push(f, d[q++] != 0);
                                else if (t == 6)
                                {
                                    ulong hi = BitConverter.ToUInt32(d, q), lo = BitConverter.ToUInt32(d, q + 4); //the two halves are swapped in a SWF
                                    Push(f, BitConverter.Int64BitsToDouble((long)((hi << 32) | lo)));
                                    q += 8;
                                }
                                else if (t == 7) { Push(f, (double)BitConverter.ToInt32(d, q)); q += 4; }
                                else if ((t == 8) || (t == 9))
                                {
                                    int idx = (t == 8) ? d[q++] : U16(d, q);
                                    if (t == 9) q += 2;
                                    Push(f, (idx < f.Pool.Length) ? f.Pool[idx] : (object)AsUndefined.V);
                                }
                                else break;
                            }
                            break;
                        }
                    case 0x99: pc = next + (short)U16(d, ds); break;
                    case 0x9A: { var tg = Pop(f); var url = Pop(f); Movie.Out("getURL " + ToStr(url) + " " + ToStr(tg)); break; }
                    case 0x9D: { var c = Pop(f); if (ToBool(c)) pc = next + (short)U16(d, ds); break; }
                    case 0x9E: Pop(f); break;
                    case 0x9F:
                        {
                            var fr = Pop(f);
                            var c = f.Target ?? f.Clip;
                            c.GotoFrameValue(fr);
                            c.Playing = (d[ds] & 1) != 0;
                            break;
                        }
                    default: break; //an opcode that does nothing here
                }
            }
            return pc;
        }

        private static bool Less(object a, object b)
        {
            if ((a is string) && (b is string)) return string.CompareOrdinal((string)a, (string)b) < 0;
            return ToNum(a) < ToNum(b);
        }

        private bool InstanceOf(object obj, object cls)
        {
            var o = obj as AsObject; var c = cls as AsFunc;
            if ((o == null) || (c == null)) return false;
            var proto = c.Get("prototype") as AsObject;
            for (var p = o.Proto; p != null; p = p.Proto) if (ReferenceEquals(p, proto)) return true;
            return false;
        }

        private static List<string> KeysOf(object o)
        {
            var keys = new List<string>();
            var ao = o as AsObject;
            if (ao != null)
            {
                if (ao.Items != null) for (int i = 0; i < ao.Items.Count; i++) keys.Add(i.ToString(CultureInfo.InvariantCulture));
                foreach (var k in ao.Props.Keys) if (k != "prototype" && k != "__constructor__") keys.Add(k);
            }
            var c = o as GfxClip;
            if (c != null) foreach (var k in c.Vars.Keys) keys.Add(k);
            return keys;
        }
    }
}
