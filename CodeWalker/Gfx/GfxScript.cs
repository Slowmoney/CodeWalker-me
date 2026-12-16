using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CodeWalker.Gfx
{
    /// <summary>
    /// One block of ActionScript bytecode out of a DoAction / DoInitAction tag. A DoInitAction belongs to a sprite and is where the compiler
    /// puts the code of a class (the sprites named "__Packages.xxx" are empty, the class itself is in here).
    /// </summary>
    public class GfxScript
    {
        public int OwnerId = -1;   //sprite the code belongs to, -1 for the main timeline
        public int Frame;          //0-based frame of the timeline the code is on (DoAction)
        public bool IsInit;        //DoInitAction: runs once, before the first frame
        public byte[] Code;

        private As2Listing listing;
        public As2Listing GetListing() { return listing ?? (listing = As2Decompiler.Decompile(Code)); }
    }

    public class As2Listing
    {
        public List<string> Lines = new List<string>();
        public List<string> Members = new List<string>();   //"method  X.prototype.name(a, b)", "value   X.NAME = 3", ...
        public bool Truncated;
        public string Error;
        public int MethodCount;
    }

    /// <summary>
    /// Turns ActionScript 2 bytecode into readable pseudo-code. It follows the stack, so calls, members and assignments read like source.
    /// Jumps are left as "goto @offset" (no loop / if recovery). It is for reading what a clip or class does, nothing here runs the code.
    /// </summary>
    public static class As2Decompiler
    {
        public static As2Listing Decompile(byte[] code)
        {
            return new As2Reader(code).Go();
        }
    }

    internal class As2Expr
    {
        public string T;            //how it reads
        public string Lit;          //the string, for a string literal
        public bool Call;           //a call / delete: shown as a statement when its result is dropped
        public string Fn;           //parameter list, for a function
        public List<string> Body;   //body lines, for a function
        public As2Expr(string t) { T = t; }
    }

    internal class As2Stop : Exception { }

    internal class As2Closer
    {
        public int Pos;
        public string Reopen;
    }

    internal class As2Reader
    {
        private const int MaxLines = 8000;
        private static readonly string[] PropNames = { "_x", "_y", "_xscale", "_yscale", "_currentframe", "_totalframes", "_alpha", "_visible", "_width", "_height", "_rotation", "_target", "_framesloaded", "_name", "_droptarget", "_url", "_highquality", "_focusrect", "_soundbuftime", "_quality", "_xmouse", "_ymouse" };

        private readonly byte[] d;
        private List<string> pool = new List<string>();
        private HashSet<int> targets = new HashSet<int>();
        private List<string> cur;
        private As2Listing res = new As2Listing();
        private int lineCount;
        private string[] alias = new string[256];       //what a register holds, once it is known to be a class / prototype
        private As2Expr[] regFn = new As2Expr[256];    //registers that hold a function (the constructor of a class)

        public As2Reader(byte[] code) { d = code ?? new byte[0]; }

        public As2Listing Go()
        {
            try
            {
                PreScan();
                cur = res.Lines;
                Run(0, d.Length, 0, new string[256]);
            }
            catch (As2Stop) { res.Truncated = true; }
            catch (Exception ex) { res.Error = ex.Message; }
            return res;
        }

        //jump targets, so that they can be marked with a label
        private void PreScan()
        {
            int p = 0;
            while (p < d.Length)
            {
                int op = d[p++];
                int len = 0;
                if (op >= 0x80)
                {
                    if (p + 2 > d.Length) return;
                    len = d[p] | (d[p + 1] << 8);
                    p += 2;
                }
                if (((op == 0x99) || (op == 0x9D)) && (len >= 2) && (p + 2 <= d.Length))
                    targets.Add(p + len + (short)(d[p] | (d[p + 1] << 8)));
                p += len;
            }
        }

        private void Line(int ind, string text)
        {
            if (++lineCount > MaxLines) throw new As2Stop();
            cur.Add(new string(' ', Math.Max(0, ind) * 2) + text);
        }

        private static As2Expr Pop(List<As2Expr> st)
        {
            if (st.Count == 0) return new As2Expr("<empty stack>");
            var e = st[st.Count - 1];
            st.RemoveAt(st.Count - 1);
            return e;
        }

        private static As2Expr Str(string s) { return new As2Expr(Quote(s)) { Lit = s }; }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: if (c < 32) sb.Append("\\x" + ((int)c).ToString("x2")); else sb.Append(c); break;
                }
            }
            return sb.Append('"').ToString();
        }

        private static bool IsIdent(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (!(char.IsLetter(s[0]) || (s[0] == '_') || (s[0] == '$'))) return false;
            for (int i = 1; i < s.Length; i++) if (!(char.IsLetterOrDigit(s[i]) || (s[i] == '_') || (s[i] == '$'))) return false;
            return true;
        }

        private static string NameOf(As2Expr e) { return e.Lit ?? e.T; }

        private static string Member(As2Expr obj, As2Expr name)
        {
            if (IsIdent(name.Lit)) return obj.T + "." + name.Lit;
            return obj.T + "[" + name.T + "]";
        }

        private static int ToInt(As2Expr e)
        {
            int n; double v;
            if (int.TryParse(e.T, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            if (double.TryParse(e.T, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return (int)v;
            return 0;
        }

        private static bool IsNumber(string t)
        {
            double v;
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        private static string BinOp(int op)
        {
            switch (op)
            {
                case 0x0A: case 0x21: case 0x47: return "+";
                case 0x0B: return "-";
                case 0x0C: return "*";
                case 0x0D: return "/";
                case 0x0E: case 0x13: case 0x49: return "==";
                case 0x0F: case 0x29: case 0x48: return "<";
                case 0x10: return "&&";
                case 0x11: return "||";
                case 0x3F: return "%";
                case 0x54: return "instanceof";
                case 0x60: return "&";
                case 0x61: return "|";
                case 0x62: return "^";
                case 0x63: return "<<";
                case 0x64: return ">>";
                case 0x65: return ">>>";
                case 0x66: return "===";
                case 0x67: case 0x68: return ">";
            }
            return null;
        }

        private string ReadStr(ref int q, int lim)
        {
            int s = q;
            while ((q < lim) && (d[q] != 0)) q++;
            var r = Encoding.UTF8.GetString(d, s, q - s);
            if (q < lim) q++;
            return r;
        }

        private ushort U16(int q) { return (ushort)(d[q] | (d[q + 1] << 8)); }

        private string CallText(string target, List<As2Expr> st)
        {
            int n = ToInt(Pop(st));
            var args = new List<string>();
            for (int i = 0; (i < n) && (i < 64); i++) args.Add(Pop(st).T);
            return target + "(" + string.Join(", ", args) + ")";
        }

        //"lhs = value;", the body of a function written out below it
        private void EmitAssign(int ind, string lhs, As2Expr val, string recordAs)
        {
            int rn;
            if ((val.T.Length > 2) && val.T.StartsWith("$r") && int.TryParse(val.T.Substring(2), out rn) && (rn >= 0) && (rn < 256) && (alias[rn] == null) && !lhs.StartsWith("$r") && !lhs.StartsWith("var "))
            {
                alias[rn] = lhs; //from here on "$r1.x" reads as "TheClass.x"
                var f = regFn[rn];
                if (f != null) res.Members.Add("class   " + lhs + "(" + f.Fn + ")");
            }
            if (val.Body != null)
            {
                Line(ind, lhs + " = function(" + val.Fn + ") {");
                foreach (var l in val.Body) { if (++lineCount > MaxLines) throw new As2Stop(); cur.Add(l); }
                Line(ind, "};");
                if (recordAs != null) { res.Members.Add("method  " + recordAs + "(" + val.Fn + ")"); res.MethodCount++; }
            }
            else
            {
                Line(ind, lhs + " = " + val.T + ";");
                if ((recordAs != null) && ((val.Lit != null) || IsNumber(val.T) || (val.T == "true") || (val.T == "false") || (val.T == "null")))
                    res.Members.Add("value   " + recordAs + " = " + val.T);
            }
        }

        private void Run(int p, int end, int ind, string[] regs)
        {
            var st = new List<As2Expr>();
            var closers = new List<As2Closer>();
            end = Math.Min(end, d.Length);
            while (p < end)
            {
                while ((closers.Count > 0) && (closers[closers.Count - 1].Pos <= p))
                {
                    var c = closers[closers.Count - 1];
                    closers.RemoveAt(closers.Count - 1);
                    ind--;
                    if (c.Reopen == null) Line(ind, "}");
                    else { Line(ind, "} " + c.Reopen); ind++; }
                }
                if (targets.Contains(p)) Line(ind - 1, "@" + p.ToString("X4") + ":");

                int op = d[p++];
                int len = 0;
                if (op >= 0x80)
                {
                    if (p + 2 > end) break;
                    len = U16(p);
                    p += 2;
                }
                int ds = p;
                int next = p + len;
                if (next > end) { Line(ind, "// instruction runs past the end of the block"); break; }
                int after = next;

                var bin = (op < 0x80) ? BinOp(op) : null;
                if (bin != null)
                {
                    var b = Pop(st); var a = Pop(st);
                    st.Add(new As2Expr("(" + a.T + " " + bin + " " + b.T + ")"));
                    p = after;
                    continue;
                }

                switch (op)
                {
                    case 0x00: break;
                    case 0x04: Line(ind, "nextFrame();"); break;
                    case 0x05: Line(ind, "prevFrame();"); break;
                    case 0x06: Line(ind, "play();"); break;
                    case 0x07: Line(ind, "stop();"); break;
                    case 0x08: Line(ind, "toggleHighQuality();"); break;
                    case 0x09: Line(ind, "stopAllSounds();"); break;
                    case 0x12: { var x = Pop(st); st.Add(new As2Expr(x.T.StartsWith("!") ? x.T.Substring(1) : "!" + x.T)); break; }
                    case 0x14: case 0x31: st.Add(new As2Expr("length(" + Pop(st).T + ")")); break;
                    case 0x15: case 0x35: { var c = Pop(st); var i = Pop(st); var s = Pop(st); st.Add(new As2Expr("substring(" + s.T + ", " + i.T + ", " + c.T + ")")); break; }
                    case 0x17: { var e = Pop(st); if (e.Call) Line(ind, e.T + ";"); break; }
                    case 0x18: st.Add(new As2Expr("int(" + Pop(st).T + ")")); break;
                    case 0x1C: { var n = Pop(st); st.Add(new As2Expr(n.Lit ?? "eval(" + n.T + ")")); break; }
                    case 0x1D: { var v = Pop(st); var n = Pop(st); EmitAssign(ind, n.Lit ?? "eval(" + n.T + ")", v, IsIdent(n.Lit) ? n.Lit : null); break; }
                    case 0x20: Line(ind, "setTarget(" + Pop(st).T + ");"); break;
                    case 0x22: { var i = Pop(st); var t = Pop(st); int pi = ToInt(i); st.Add(new As2Expr(NameOf(t) + "." + ((pi >= 0 && pi < PropNames.Length) ? PropNames[pi] : "_prop" + pi))); break; }
                    case 0x23: { var v = Pop(st); var i = Pop(st); var t = Pop(st); int pi = ToInt(i); Line(ind, NameOf(t) + "." + ((pi >= 0 && pi < PropNames.Length) ? PropNames[pi] : "_prop" + pi) + " = " + v.T + ";"); break; }
                    case 0x24: { var dp = Pop(st); var t = Pop(st); var s = Pop(st); Line(ind, "duplicateMovieClip(" + s.T + ", " + t.T + ", " + dp.T + ");"); break; }
                    case 0x25: Line(ind, "removeMovieClip(" + Pop(st).T + ");"); break;
                    case 0x26: Line(ind, "trace(" + Pop(st).T + ");"); break;
                    case 0x27: { var t = Pop(st); Pop(st); Pop(st); Line(ind, "startDrag(" + t.T + ");"); break; }
                    case 0x28: Line(ind, "stopDrag();"); break;
                    case 0x2A: Line(ind, "throw " + Pop(st).T + ";"); break;
                    case 0x2B: { var b = Pop(st); var a = Pop(st); st.Add(new As2Expr("cast(" + a.T + ", " + b.T + ")")); break; }
                    case 0x2C:
                        {
                            var ctor = Pop(st); int n = ToInt(Pop(st)); var ifs = new List<string>();
                            for (int i = 0; (i < n) && (i < 64); i++) ifs.Add(NameOf(Pop(st)));
                            Line(ind, NameOf(ctor) + " implements " + string.Join(", ", ifs) + ";");
                            res.Members.Add("implements  " + NameOf(ctor) + " : " + string.Join(", ", ifs));
                            break;
                        }
                    case 0x30: st.Add(new As2Expr("random(" + Pop(st).T + ")")); break;
                    case 0x32: case 0x36: st.Add(new As2Expr("ord(" + Pop(st).T + ")")); break;
                    case 0x33: case 0x37: st.Add(new As2Expr("chr(" + Pop(st).T + ")")); break;
                    case 0x34: st.Add(new As2Expr("getTimer()") { Call = true }); break;
                    case 0x3A: { var n = Pop(st); var o = Pop(st); st.Add(new As2Expr("delete " + Member(o, n)) { Call = true }); break; }
                    case 0x3B: st.Add(new As2Expr("delete " + NameOf(Pop(st))) { Call = true }); break;
                    case 0x3C: { var v = Pop(st); var n = Pop(st); EmitAssign(ind, "var " + NameOf(n), v, null); break; }
                    case 0x3D: { var n = Pop(st); st.Add(new As2Expr(CallText(NameOf(n), st)) { Call = true }); break; }
                    case 0x3E: Line(ind, "return " + Pop(st).T + ";"); break;
                    case 0x40: { var n = Pop(st); st.Add(new As2Expr("new " + CallText(NameOf(n), st)) { Call = true }); break; }
                    case 0x41: Line(ind, "var " + NameOf(Pop(st)) + ";"); break;
                    case 0x42:
                        {
                            int n = ToInt(Pop(st)); var items = new List<string>();
                            for (int i = 0; (i < n) && (i < 256); i++) items.Add(Pop(st).T);
                            st.Add(new As2Expr("[" + string.Join(", ", items) + "]"));
                            break;
                        }
                    case 0x43:
                        {
                            int n = ToInt(Pop(st)); var items = new List<string>();
                            for (int i = 0; (i < n) && (i < 256); i++) { var v = Pop(st); var k = Pop(st); items.Add(NameOf(k) + ": " + v.T); }
                            st.Add(new As2Expr("{" + string.Join(", ", items) + "}"));
                            break;
                        }
                    case 0x44: st.Add(new As2Expr("typeof " + Pop(st).T)); break;
                    case 0x45: st.Add(new As2Expr("targetPath(" + Pop(st).T + ")")); break;
                    case 0x46: case 0x55: { var o = Pop(st); st.Add(new As2Expr("null")); st.Add(new As2Expr("enumerate(" + o.T + ")")); break; } //the names, with a null under them that ends the loop
                    case 0x4A: st.Add(new As2Expr("Number(" + Pop(st).T + ")")); break;
                    case 0x4B: st.Add(new As2Expr("String(" + Pop(st).T + ")")); break;
                    case 0x4C: { var e = Pop(st); st.Add(e); st.Add(e); break; }
                    case 0x4D: { var b = Pop(st); var a = Pop(st); st.Add(b); st.Add(a); break; }
                    case 0x4E: { var n = Pop(st); var o = Pop(st); st.Add(new As2Expr(Member(o, n))); break; }
                    case 0x4F:
                        {
                            var v = Pop(st); var n = Pop(st); var o = Pop(st);
                            var target = Member(o, n);
                            EmitAssign(ind, target, v, IsIdent(n.Lit) ? target : null);
                            break;
                        }
                    case 0x50: st.Add(new As2Expr("(" + Pop(st).T + " + 1)")); break;
                    case 0x51: st.Add(new As2Expr("(" + Pop(st).T + " - 1)")); break;
                    case 0x52:
                        {
                            var n = Pop(st); var o = Pop(st);
                            bool direct = (n.Lit == "") || (n.T == "undefined");
                            st.Add(new As2Expr(CallText(direct ? o.T : Member(o, n), st)) { Call = true });
                            break;
                        }
                    case 0x53:
                        {
                            var n = Pop(st); var o = Pop(st);
                            bool direct = (n.Lit == "") || (n.T == "undefined");
                            st.Add(new As2Expr("new " + CallText(direct ? o.T : Member(o, n), st)) { Call = true });
                            break;
                        }
                    case 0x69:
                        {
                            var sup = Pop(st); var sub = Pop(st);
                            Line(ind, NameOf(sub) + " extends " + NameOf(sup) + ";");
                            res.Members.Add("extends  " + NameOf(sub) + " : " + NameOf(sup));
                            break;
                        }

                    case 0x81: Line(ind, "gotoFrame(" + U16(ds) + ");"); break;
                    case 0x83: { int q = ds; var url = ReadStr(ref q, next); var tg = ReadStr(ref q, next); Line(ind, "getURL(" + Quote(url) + ", " + Quote(tg) + ");"); break; }
                    case 0x87:
                        {
                            int r = d[ds];
                            var top = Pop(st);
                            var rn = regs[r] ?? ("$r" + r);
                            if (top.T != rn) EmitAssign(ind, rn, top, null);
                            //a register that holds a plain value reads as that value afterwards ($r2 = X.prototype); a function is named when it is assigned somewhere
                            alias[r] = null; regFn[r] = null;
                            if (top.Body != null) regFn[r] = top;
                            else if (!top.Call && (top.Lit == null) && (top.T != rn) && !top.T.StartsWith("$r") && (top.T.IndexOf(' ') < 0) && (top.T.Length < 120)) alias[r] = top.T;
                            st.Add(new As2Expr(rn));
                            break;
                        }
                    case 0x88:
                        {
                            int q = ds; int n = U16(q); q += 2;
                            pool = new List<string>();
                            for (int i = 0; (i < n) && (q < next); i++) pool.Add(ReadStr(ref q, next));
                            break;
                        }
                    case 0x8A: Line(ind, "// waitForFrame(" + U16(ds) + ", skip " + d[ds + 2] + ")"); break;
                    case 0x8B: { int q = ds; Line(ind, "setTarget(" + Quote(ReadStr(ref q, next)) + ");"); break; }
                    case 0x8C: { int q = ds; Line(ind, "gotoLabel(" + Quote(ReadStr(ref q, next)) + ");"); break; }
                    case 0x8D: Pop(st); Line(ind, "// waitForFrame2(skip " + d[ds] + ")"); break;
                    case 0x8E:
                    case 0x9B:
                        {
                            int q = ds;
                            var name = ReadStr(ref q, next);
                            int n = U16(q); q += 2;
                            var fregs = new string[256];
                            if (op == 0x8E)
                            {
                                q++; //register count
                                int flags = U16(q); q += 2;
                                int r = 1;
                                if ((flags & 0x01) != 0) fregs[r++] = "this";
                                if ((flags & 0x04) != 0) fregs[r++] = "arguments";
                                if ((flags & 0x10) != 0) fregs[r++] = "super";
                                if ((flags & 0x40) != 0) fregs[r++] = "_root";
                                if ((flags & 0x80) != 0) fregs[r++] = "_parent";
                                if ((flags & 0x100) != 0) fregs[r++] = "_global";
                            }
                            var ps = new List<string>();
                            for (int i = 0; (i < n) && (q < next); i++)
                            {
                                int reg = 0;
                                if (op == 0x8E) reg = d[q++];
                                var pn = ReadStr(ref q, next);
                                ps.Add(pn);
                                if (reg != 0) fregs[reg] = pn;
                            }
                            int size = (q + 2 <= next) ? U16(q) : 0;
                            int bodyStart = next;
                            int bodyEnd = Math.Min(end, bodyStart + size);
                            var saved = cur;
                            var savedAlias = alias; var savedFn = regFn;
                            var body = new List<string>();
                            cur = body; alias = new string[256]; regFn = new As2Expr[256];
                            try { Run(bodyStart, bodyEnd, ind + 1, fregs); }
                            finally { cur = saved; alias = savedAlias; regFn = savedFn; }
                            var plist = string.Join(", ", ps);
                            if (name.Length > 0)
                            {
                                Line(ind, "function " + name + "(" + plist + ") {");
                                foreach (var l in body) { if (++lineCount > MaxLines) throw new As2Stop(); cur.Add(l); }
                                Line(ind, "}");
                                res.Members.Add("function  " + name + "(" + plist + ")");
                                res.MethodCount++;
                            }
                            else
                            {
                                st.Add(new As2Expr("function(" + plist + ") {...}") { Fn = plist, Body = body });
                            }
                            after = bodyEnd;
                            break;
                        }
                    case 0x8F:
                        {
                            int q = ds;
                            int flags = d[q++];
                            int trySize = U16(q); q += 2;
                            int catchSize = U16(q); q += 2;
                            int finallySize = U16(q); q += 2;
                            string cname = ((flags & 4) != 0) ? ("$r" + d[q]) : ReadStr(ref q, next);
                            int tryEnd = next + trySize, catchEnd = tryEnd + catchSize, finEnd = catchEnd + finallySize;
                            Line(ind, "try {"); ind++;
                            if (finallySize > 0) closers.Add(new As2Closer { Pos = finEnd });
                            if (catchSize > 0) closers.Add(new As2Closer { Pos = catchEnd, Reopen = (finallySize > 0) ? "finally {" : null });
                            closers.Add(new As2Closer { Pos = tryEnd, Reopen = (catchSize > 0) ? "catch (" + cname + ") {" : ((finallySize > 0) ? "finally {" : null) });
                            break;
                        }
                    case 0x94:
                        {
                            var o = Pop(st);
                            Line(ind, "with (" + o.T + ") {"); ind++;
                            closers.Add(new As2Closer { Pos = next + U16(ds) });
                            break;
                        }
                    case 0x96:
                        {
                            int q = ds;
                            while (q < next)
                            {
                                int t = d[q++];
                                if (t == 0) st.Add(Str(ReadStr(ref q, next)));
                                else if (t == 1) { st.Add(new As2Expr(BitConverter.ToSingle(d, q).ToString("R", CultureInfo.InvariantCulture))); q += 4; }
                                else if (t == 2) st.Add(new As2Expr("null"));
                                else if (t == 3) st.Add(new As2Expr("undefined"));
                                else if (t == 4) { int r = d[q++]; st.Add(new As2Expr(regs[r] ?? alias[r] ?? ("$r" + r))); }
                                else if (t == 5) st.Add(new As2Expr(d[q++] != 0 ? "true" : "false"));
                                else if (t == 6)
                                {
                                    ulong hi = BitConverter.ToUInt32(d, q), lo = BitConverter.ToUInt32(d, q + 4); //the two halves are swapped in a SWF
                                    st.Add(new As2Expr(BitConverter.Int64BitsToDouble((long)((hi << 32) | lo)).ToString("R", CultureInfo.InvariantCulture)));
                                    q += 8;
                                }
                                else if (t == 7) { st.Add(new As2Expr(BitConverter.ToInt32(d, q).ToString(CultureInfo.InvariantCulture))); q += 4; }
                                else if ((t == 8) || (t == 9))
                                {
                                    int idx = (t == 8) ? d[q++] : U16(q);
                                    if (t == 9) q += 2;
                                    st.Add((idx < pool.Count) ? Str(pool[idx]) : new As2Expr("<constant " + idx + ">"));
                                }
                                else { Line(ind, "// unknown push type " + t); break; }
                            }
                            break;
                        }
                    case 0x99: Line(ind, "goto @" + (next + (short)U16(ds)).ToString("X4") + ";"); break;
                    case 0x9A: { var tg = Pop(st); var url = Pop(st); Line(ind, "getURL(" + url.T + ", " + tg.T + ");"); break; }
                    case 0x9D: { var c = Pop(st); Line(ind, "if (" + c.T + ") goto @" + (next + (short)U16(ds)).ToString("X4") + ";"); break; }
                    case 0x9E: Line(ind, "call(" + Pop(st).T + ");"); break;
                    case 0x9F: { var f = Pop(st); Line(ind, (((d[ds] & 1) != 0) ? "gotoAndPlay(" : "gotoAndStop(") + f.T + ");"); break; }
                    default:
                        Line(ind, "// opcode 0x" + op.ToString("X2") + (len > 0 ? " (" + len + " bytes)" : ""));
                        break;
                }
                p = after;
            }
            while (closers.Count > 0)
            {
                closers.RemoveAt(closers.Count - 1);
                ind--;
                Line(ind, "}");
            }
        }
    }
}
