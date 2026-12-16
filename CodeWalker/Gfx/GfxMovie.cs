using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CodeWalker.Gfx
{
    /// <summary>A running movie clip: a timeline with its own frame, play state, variables and the clips placed on it.</summary>
    public class GfxClip
    {
        public GfxMovie Movie;
        public GfxClip Parent;
        public GfxTimeline Timeline;
        public string Name;
        public ushort Depth;
        public ushort CharId;
        public int Level;
        public int Frame;
        public bool Playing = true;
        public bool Visible = true;
        public float Alpha = 1f;
        public bool AlphaSet;         //a script set _alpha: that replaces the alpha the timeline placed the clip with
        public bool Dynamic;          //made by script (attachMovie), not placed by the timeline
        public AsObject ClassProto;   //the class registered for this clip (Object.registerClass): its methods and properties
        public AsFunc ClassCtor;
        public bool Moved;            //the frame changed, its scripts still have to run
        public bool JustCreated = true;
        public Dictionary<string, object> Vars = new Dictionary<string, object>();
        public SortedDictionary<ushort, GfxClip> Children = new SortedDictionary<ushort, GfxClip>();

        //the alpha (0..1) the timeline placed this clip with
        public float PlacedAlpha()
        {
            if (Parent == null) return 1f;
            foreach (var it in Parent.Timeline.GetDisplayList(Parent.Frame)) if (it.Depth == Depth) return it.Cx.AM;
            return 1f;
        }

        public string Path
        {
            get { return (Parent == null) ? "_level0" : Parent.Path + "." + (Name ?? ("instance" + Depth)); }
        }

        public void GotoFrame(int zeroBased)
        {
            Frame = Math.Max(0, Math.Min(Timeline.FrameCount - 1, zeroBased));
            Moved = true;
        }

        //gotoAndPlay(5) / gotoAndPlay("label"): numbers start at 1
        public void GotoFrameValue(object v)
        {
            var s = v as string;
            if (s != null)
            {
                int lf;
                if (Timeline.Labels.TryGetValue(s, out lf)) { GotoFrame(lf); return; }
                double dn;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out dn)) { GotoFrame((int)dn - 1); }
                return;
            }
            var d = GfxVm.ToNum(v);
            if (!double.IsNaN(d)) GotoFrame((int)d - 1);
        }

        public void GotoLabel(string label)
        {
            int lf;
            if (Timeline.Labels.TryGetValue(label, out lf)) GotoFrame(lf);
        }

        public GfxClip FindChild(string name)
        {
            foreach (var c in Children.Values)
                if ((c.Name != null) && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) return c;
            return null;
        }

        public void Remove()
        {
            if (Parent == null) return;
            foreach (var kv in Parent.Children) if (ReferenceEquals(kv.Value, this)) { Parent.Children.Remove(kv.Key); break; }
        }
    }

    /// <summary>
    /// Plays a GfxFile: keeps a tree of running clips, advances them one frame at a time and runs their frame scripts, classes and
    /// functions in a GfxVm. The renderer draws this tree. Calls the movie makes to the game are only logged (Output).
    /// </summary>
    public class GfxMovie
    {
        private const int StepBudget = 400000;
        private const int MaxLevel = 22;

        public GfxFile File;
        public GfxClip Root;
        public GfxVm Vm;
        public bool AnimateNested = true;
        public List<string> Output = new List<string>();
        public int OutputVersion;
        public Dictionary<string, AsFunc> RegisteredClasses = new Dictionary<string, AsFunc>();
        private HashSet<string> seenOnce = new HashSet<string>();
        public Dictionary<string, KeyValuePair<object, object>> Callbacks = new Dictionary<string, KeyValuePair<object, object>>();

        /// <summary>sprite = null plays the whole movie (its main timeline), otherwise that one clip is the root.</summary>
        public GfxMovie(GfxFile file, GfxSprite sprite, bool animateNested = true)
        {
            File = file;
            AnimateNested = animateNested;
            Root = new GfxClip { Movie = this, Timeline = (sprite != null) ? sprite.Timeline : file.Root, CharId = (sprite != null) ? sprite.Id : (ushort)0, JustCreated = false };
            Vm = new GfxVm(this);
            Vm.Budget = StepBudget;
            foreach (var sc in file.Scripts) if (sc.IsInit) RunScript(sc.Code, Root);   //the classes
            Root.Moved = true;
            SettleTree(Root, 0);
        }

        public void Out(string line)
        {
            if (Output.Count >= 400) Output.RemoveRange(0, 100);
            Output.Add(line);
            OutputVersion++;
        }

        //a message that would repeat for every frame is only shown the first time
        public void OutOnce(string line)
        {
            if (seenOnce.Add(line)) Out(line);
        }

        private void RunScript(byte[] code, GfxClip clip)
        {
            try { Vm.RunCode(code, clip); }
            catch (AsAbort) { Out("(a script was stopped: it ran too long)"); }
            catch (AsThrow ex) { Out("(uncaught throw: " + GfxVm.Describe(ex.Value) + ")"); }
            catch (Exception ex) { Out("(script error: " + ex.Message + ")"); }
        }

        // ------------------------------------------------------------------ playing

        /// <summary>One frame: every playing clip goes to its next frame, then the scripts of that frame run.</summary>
        public void Step()
        {
            Vm.Budget = StepBudget;
            Tick(Root);
            SettleTree(Root, 0);
        }

        /// <summary>The slider: put the main timeline on a frame (its scripts run, the clips on it start over).</summary>
        public void GotoRootFrame(int frame)
        {
            if ((frame == Root.Frame) && !Root.Moved) return;
            Vm.Budget = StepBudget;
            Root.GotoFrame(frame);
            SettleTree(Root, 0);
        }

        private void Tick(GfxClip c)
        {
            if (c.Level > MaxLevel) return;
            if (c.JustCreated) c.JustCreated = false;
            else if (c.Playing && (c.Timeline.FrameCount > 1))
            {
                c.Frame = (c.Frame + 1) % c.Timeline.FrameCount;
                c.Moved = true;
            }
            Settle(c);
            object ef;
            if (!c.Vars.TryGetValue("onEnterFrame", out ef) && (c.ClassProto != null)) ef = c.ClassProto.Get("onEnterFrame");
            if (ef is AsFunc)
            {
                try { Vm.Call((AsFunc)ef, c, new object[0]); }
                catch (AsAbort) { Out("(onEnterFrame was stopped: it ran too long)"); }
                catch (AsThrow ex) { Out("(uncaught throw: " + GfxVm.Describe(ex.Value) + ")"); }
                catch (Exception ex) { Out("(onEnterFrame error: " + ex.Message + ")"); }
            }
            if ((c.Parent == null) || AnimateNested)
                foreach (var ch in c.Children.Values.ToList()) Tick(ch);
        }

        //runs what is waiting on a clip whose frame changed: the clips of the frame come to life, then its scripts run
        private void Settle(GfxClip c)
        {
            int guard = 0;
            while (c.Moved && (guard++ < 16))
            {
                c.Moved = false;
                Sync(c);
                RunFrameScripts(c);
            }
        }

        private void SettleTree(GfxClip c, int level)
        {
            if (level > MaxLevel) return;
            Settle(c);
            foreach (var ch in c.Children.Values.ToList()) SettleTree(ch, level + 1);
        }

        private void RunFrameScripts(GfxClip c)
        {
            List<byte[]> l;
            if (!c.Timeline.FrameScripts.TryGetValue(c.Frame, out l)) return;
            foreach (var code in l.ToArray()) RunScript(code, c);
        }

        //make the clips of the current frame: keep a clip that stays on its depth, start a new one where another character is placed
        private void Sync(GfxClip c)
        {
            if (c.Level >= MaxLevel) return;
            var list = c.Timeline.GetDisplayList(c.Frame);
            var present = new HashSet<ushort>();
            foreach (var it in list)
            {
                GfxCharacter ch;
                if (!File.Characters.TryGetValue(it.CharId, out ch)) continue;
                var sp = ch as GfxSprite;
                if (sp == null) continue;
                present.Add(it.Depth);
                GfxClip ex;
                if (c.Children.TryGetValue(it.Depth, out ex) && !ex.Dynamic && (ex.CharId == it.CharId))
                {
                    if (it.Name != null) ex.Name = it.Name;
                    continue;
                }
                var nc = NewClip(sp, c, it.Depth, it.Name);
                c.Children[it.Depth] = nc;
                nc.Moved = true;
                Settle(nc);
                RunCtor(nc);
            }
            List<ushort> gone = null;
            foreach (var kv in c.Children)
                if (!kv.Value.Dynamic && !present.Contains(kv.Key)) (gone ?? (gone = new List<ushort>())).Add(kv.Key);
            if (gone != null) foreach (var k in gone) c.Children.Remove(k);
        }

        private GfxClip NewClip(GfxSprite sp, GfxClip parent, ushort depth, string name)
        {
            var c = new GfxClip { Movie = this, Parent = parent, Timeline = sp.Timeline, CharId = sp.Id, Depth = depth, Name = name, Level = parent.Level + 1 };
            AsFunc reg;
            if (!string.IsNullOrEmpty(sp.Name) && RegisteredClasses.TryGetValue(sp.Name, out reg)) { c.ClassCtor = reg; c.ClassProto = reg.Get("prototype") as AsObject; }
            return c;
        }

        //the constructor of the class registered for a clip runs once the clip is made
        private void RunCtor(GfxClip c)
        {
            if (c.ClassCtor == null) return;
            try { Vm.Call(c.ClassCtor, c, new object[0]); }
            catch (AsAbort) { Out("(a constructor was stopped: it ran too long)"); }
            catch (AsThrow ex) { Out("(uncaught throw: " + GfxVm.Describe(ex.Value) + ")"); }
            catch (Exception ex) { Out("(constructor error: " + ex.Message + ")"); }
        }

        // ------------------------------------------------------------------ for scripts

        public object AttachMovie(GfxClip parent, string linkage, string newName, int depth)
        {
            GfxSprite sp = null;
            foreach (var ch in File.Characters.Values)
                if ((ch.Name == linkage) && ((sp = ch as GfxSprite) != null)) break;
            if ((sp == null) || (parent.Level >= MaxLevel)) { Out("(attachMovie: nothing exported as \"" + linkage + "\")"); return AsUndefined.V; }
            var c = NewClip(sp, parent, (ushort)depth, newName);
            c.Dynamic = true;
            parent.Children[(ushort)depth] = c;
            c.Moved = true;
            Settle(c);
            RunCtor(c);
            return c;
        }

        public object CreateEmpty(GfxClip parent, string name, int depth)
        {
            if (parent.Level >= MaxLevel) return AsUndefined.V;
            var c = new GfxClip { Movie = this, Parent = parent, Timeline = new GfxTimeline(), Depth = (ushort)depth, Name = name, Level = parent.Level + 1, Dynamic = true };
            parent.Children[(ushort)depth] = c;
            return c;
        }

        // ------------------------------------------------------------------ driven by the user, like the game would

        //where a line is an assignment: the index of its "=", or -1
        private static int AssignIndex(string s)
        {
            char quote = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if ((c == '"') || (c == '\'')) { quote = c; continue; }
                if (c == '(') return -1;   //a call
                if (c != '=') continue;
                if ((i + 1 < s.Length) && (s[i + 1] == '=')) return -1;
                if ((i > 0) && ("=!<>".IndexOf(s[i - 1]) >= 0)) return -1;
                return i;
            }
            return -1;
        }

        /// <summary>Runs a call such as: _root.mc.method("text", 1, true)  or  METHOD 1 2, sets a property (_root.mc._alpha = 100) or shows a value. Returns the line to show.</summary>
        public string Invoke(string text)
        {
            text = (text ?? "").Trim().TrimEnd(';').Trim();
            if (text.Length == 0) return null;
            int eq = AssignIndex(text);
            if (eq > 0)
            {
                Vm.Budget = StepBudget;
                string r2;
                try { Vm.AssignPath(text.Substring(0, eq).Trim(), ParseArg(text.Substring(eq + 1))); r2 = ""; }
                catch (Exception ex) { r2 = "  (error: " + ex.Message + ")"; }
                SettleTree(Root, 0);
                Out("> " + text + r2);
                return text;
            }
            string path; var args = new List<object>();
            int p = text.IndexOf('(');
            if (p > 0)
            {
                path = text.Substring(0, p).Trim();
                int q = text.LastIndexOf(')');
                var inner = text.Substring(p + 1, ((q > p) ? q : text.Length) - p - 1);
                foreach (var tok in SplitArgs(inner, ',')) args.Add(ParseArg(tok));
            }
            else
            {
                var toks = SplitArgs(text, ' ');
                path = toks[0];
                for (int i = 1; i < toks.Count; i++) args.Add(ParseArg(toks[i]));
            }
            Vm.Budget = StepBudget;
            string res;
            try
            {
                if ((p <= 0) && (args.Count == 0))
                {
                    var pv = Vm.GetPath(path);   //just a name: a function is called, anything else is shown
                    if (!(pv is AsFunc)) { Out("> " + text + "\n" + GfxVm.Inspect(pv, 2)); return text; }
                }
                var r = Vm.InvokePath(path, args.ToArray());
                res = (r is AsUndefined) ? "" : "  =>  " + GfxVm.Describe(r);
            }
            catch (AsAbort) { res = "  (stopped: it ran too long)"; }
            catch (AsThrow ex) { res = "  (uncaught throw: " + GfxVm.Describe(ex.Value) + ")"; }
            catch (Exception ex) { res = "  (error: " + ex.Message + ")"; }
            SettleTree(Root, 0);
            Out("> " + text + res);
            return text;
        }

        private static List<string> SplitArgs(string s, char sep)
        {
            var r = new List<string>();
            var sb = new StringBuilder();
            char quote = '\0';
            foreach (var c in s)
            {
                if (quote != '\0') { sb.Append(c); if (c == quote) quote = '\0'; continue; }
                if ((c == '"') || (c == '\'')) { quote = c; sb.Append(c); continue; }
                if ((c == sep) || ((sep == ' ') && char.IsWhiteSpace(c)))
                {
                    if ((sep == ' ') && (sb.Length == 0)) continue;
                    r.Add(sb.ToString().Trim()); sb.Length = 0;
                    continue;
                }
                sb.Append(c);
            }
            if ((sb.Length > 0) || (sep == ',' && r.Count > 0)) r.Add(sb.ToString().Trim());
            if (r.Count == 0) r.Add("");
            return r;
        }

        private static bool IsPathLike(string t)
        {
            if (t.Length == 0) return false;
            if (!(char.IsLetter(t[0]) || (t[0] == '_') || (t[0] == '$'))) return false;
            foreach (var c in t) if (!(char.IsLetterOrDigit(c) || (c == '_') || (c == '$') || (c == '.'))) return false;
            return true;
        }

        //a literal, or the value at a path (_root.mc, level_0._alpha); a word that is neither stays a string
        private object ParseArg(string t)
        {
            t = t.Trim();
            if ((t.Length >= 2) && (((t[0] == '"') && (t[t.Length - 1] == '"')) || ((t[0] == '\'') && (t[t.Length - 1] == '\'')))) return t.Substring(1, t.Length - 2);
            if (t == "true") return true;
            if (t == "false") return false;
            if (t == "null") return null;
            if (t == "undefined") return AsUndefined.V;
            double d;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            if (IsPathLike(t))
            {
                try { var v = Vm.GetPath(t); if (!(v is AsUndefined)) return v; } catch { }
            }
            return t;
        }
    }
}
