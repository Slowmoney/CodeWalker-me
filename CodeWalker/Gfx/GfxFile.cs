using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace CodeWalker.Gfx
{
    //Reader for Scaleform GFx files (GFX/CFX) and plain SWF (FWS/CWS): enough of the format to list the characters
    //and draw the timeline (shapes, sprites, bitmaps, text boxes). Scripts are not run.

    public class GfxBitReader
    {
        public byte[] Data;
        public int Pos;      //byte position
        public int End;
        private int bit;     //bits already used in the current byte

        public GfxBitReader(byte[] data, int pos, int end)
        {
            Data = data; Pos = pos; End = end;
        }
        public bool Eof { get { return Pos >= End; } }
        public void Align() { if (bit != 0) { bit = 0; Pos++; } }
        public uint ReadUB(int n)
        {
            uint r = 0;
            for (int i = 0; i < n; i++)
            {
                if (Pos >= End) throw new EndOfStreamException();
                r = (r << 1) | (uint)((Data[Pos] >> (7 - bit)) & 1);
                if (++bit == 8) { bit = 0; Pos++; }
            }
            return r;
        }
        public int ReadSB(int n)
        {
            if (n == 0) return 0;
            uint v = ReadUB(n);
            if ((v & (1u << (n - 1))) != 0) return (int)(v | (0xFFFFFFFFu << n));
            return (int)v;
        }
        public float ReadFB(int n) { return ReadSB(n) / 65536.0f; }
        public byte ReadU8() { Align(); if (Pos >= End) throw new EndOfStreamException(); return Data[Pos++]; }
        public ushort ReadU16() { Align(); if (Pos + 2 > End) throw new EndOfStreamException(); var v = BitConverter.ToUInt16(Data, Pos); Pos += 2; return v; }
        public short ReadS16() { return (short)ReadU16(); }
        public uint ReadU32() { Align(); if (Pos + 4 > End) throw new EndOfStreamException(); var v = BitConverter.ToUInt32(Data, Pos); Pos += 4; return v; }
        public string ReadString()
        {
            Align();
            int s = Pos;
            while ((Pos < End) && (Data[Pos] != 0)) Pos++;
            var str = Encoding.UTF8.GetString(Data, s, Pos - s);
            if (Pos < End) Pos++;
            return str;
        }
        public GfxRect ReadRect()
        {
            int n = (int)ReadUB(5);
            var r = new GfxRect();
            r.XMin = ReadSB(n); r.XMax = ReadSB(n); r.YMin = ReadSB(n); r.YMax = ReadSB(n);
            Align();
            return r;
        }
        public GfxMatrix ReadMatrix()
        {
            var m = new GfxMatrix();
            if (ReadUB(1) == 1) { int n = (int)ReadUB(5); m.A = ReadFB(n); m.D = ReadFB(n); }
            if (ReadUB(1) == 1) { int n = (int)ReadUB(5); m.B = ReadFB(n); m.C = ReadFB(n); }
            int nt = (int)ReadUB(5);
            m.Tx = ReadSB(nt); m.Ty = ReadSB(nt);
            Align();
            return m;
        }
        public GfxCxForm ReadCxForm(bool alpha)
        {
            var c = new GfxCxForm();
            bool hasAdd = ReadUB(1) == 1;
            bool hasMult = ReadUB(1) == 1;
            int n = (int)ReadUB(4);
            if (hasMult)
            {
                c.RM = ReadSB(n) / 256f; c.GM = ReadSB(n) / 256f; c.BM = ReadSB(n) / 256f;
                if (alpha) c.AM = ReadSB(n) / 256f;
            }
            if (hasAdd)
            {
                c.RA = ReadSB(n); c.GA = ReadSB(n); c.BA = ReadSB(n);
                if (alpha) c.AA = ReadSB(n);
            }
            Align();
            return c;
        }
        public GfxColor ReadRGB() { return new GfxColor(255, ReadU8(), ReadU8(), ReadU8()); }
        public GfxColor ReadRGBA() { var r = ReadU8(); var g = ReadU8(); var b = ReadU8(); var a = ReadU8(); return new GfxColor(a, r, g, b); }
    }

    public struct GfxRect
    {
        public int XMin, XMax, YMin, YMax;
        public int Width { get { return XMax - XMin; } }
        public int Height { get { return YMax - YMin; } }
        public override string ToString() { return (XMin / 20f) + "," + (YMin / 20f) + " - " + (XMax / 20f) + "," + (YMax / 20f); }
    }
    public struct GfxColor
    {
        public byte A, R, G, B;
        public GfxColor(int a, int r, int g, int b) { A = (byte)a; R = (byte)r; G = (byte)g; B = (byte)b; }
    }
    public class GfxMatrix
    {
        public float A = 1, B = 0, C = 0, D = 1, Tx = 0, Ty = 0; //x' = A*x + C*y + Tx ; y' = B*x + D*y + Ty
        public GfxMatrix Clone() { return (GfxMatrix)MemberwiseClone(); }
    }
    public class GfxCxForm
    {
        public float RM = 1, GM = 1, BM = 1, AM = 1;
        public int RA, GA, BA, AA;
        public bool IsIdentity { get { return (RM == 1) && (GM == 1) && (BM == 1) && (AM == 1) && (RA == 0) && (GA == 0) && (BA == 0) && (AA == 0); } }
        public GfxCxForm Clone() { return (GfxCxForm)MemberwiseClone(); }
        //this applied after 'parent'
        public GfxCxForm Concat(GfxCxForm parent)
        {
            if ((parent == null) || parent.IsIdentity) return this;
            var r = new GfxCxForm();
            r.RM = RM * parent.RM; r.GM = GM * parent.GM; r.BM = BM * parent.BM; r.AM = AM * parent.AM;
            r.RA = (int)(RA * parent.RM + parent.RA); r.GA = (int)(GA * parent.GM + parent.GA); r.BA = (int)(BA * parent.BM + parent.BA); r.AA = (int)(AA * parent.AM + parent.AA);
            return r;
        }
        public GfxColor Apply(GfxColor c)
        {
            return new GfxColor(Clamp(c.A * AM + AA), Clamp(c.R * RM + RA), Clamp(c.G * GM + GA), Clamp(c.B * BM + BA));
        }
        private static int Clamp(float v) { return v < 0 ? 0 : (v > 255 ? 255 : (int)v); }
    }

    public class GfxGradStop { public int Ratio; public GfxColor Color; }
    public class GfxFillStyle
    {
        public byte Type;    //0 solid, 0x10 linear, 0x12 radial, 0x13 focal, 0x40-0x43 bitmap
        public GfxColor Color;
        public GfxMatrix Matrix;
        public List<GfxGradStop> Stops = new List<GfxGradStop>();
        public ushort BitmapId;
        public float Focal;
    }
    public class GfxLineStyle
    {
        public int Width;    //twips
        public GfxColor Color;
        public GfxFillStyle Fill;
    }
    public struct GfxEdge
    {
        public int X0, Y0, X1, Y1;
        public int Cx, Cy;
        public bool Curve;
        public GfxEdge Reversed() { return new GfxEdge { X0 = X1, Y0 = Y1, X1 = X0, Y1 = Y0, Cx = Cx, Cy = Cy, Curve = Curve }; }
    }

    public enum GfxCharType { Shape, Sprite, Bitmap, EditText, StaticText, Font, Button, Sound, Other }

    public class GfxCharacter
    {
        public ushort Id;
        public GfxCharType Type;
        public string Name;       //export name, if any
        public string Details;
        public GfxRect Bounds;
        public bool HasBounds;
        public int TagType;
    }
    public class GfxShape : GfxCharacter
    {
        public List<GfxFillStyle> Fills = new List<GfxFillStyle>();
        public List<GfxLineStyle> Lines = new List<GfxLineStyle>();
        public Dictionary<int, List<GfxEdge>> FillEdges = new Dictionary<int, List<GfxEdge>>(); //by index into Fills
        public Dictionary<int, List<GfxEdge>> LineEdges = new Dictionary<int, List<GfxEdge>>(); //by index into Lines
        public object Cache; //render cache owned by the renderer
    }
    public class GfxImport : GfxCharacter
    {
        public string Url;   //the character lives in another file; only its name is known here
    }
    public class GfxSprite : GfxCharacter
    {
        public GfxTimeline Timeline = new GfxTimeline();
    }
    public class GfxBitmap : GfxCharacter
    {
        public byte[] Data;       //JPEG or lossless data (see Kind)
        public int Kind;          //1 jpeg, 2 lossless, 3 external
        public int Width, Height;
        public int LosslessFormat;
        public byte[] AlphaData;  //JPEG3
        public string FileName;   //external image
        public object Cache;
    }
    public class GfxGlyph
    {
        public int Code;           //character code (Unicode)
        public float Advance;      //in font units
        public GfxShape Shape;     //the outline, filled with style 1
    }
    public class GfxFont : GfxCharacter
    {
        public string FontName;
        public bool Bold, Italic, HasLayout;
        public int EmSquare = 20480;   //font units per em
        public float Ascent, Descent, Leading;
        public int KerningPairs;
        public List<GfxGlyph> Glyphs = new List<GfxGlyph>();
        public Dictionary<int, GfxGlyph> ByCode = new Dictionary<int, GfxGlyph>();
    }

    public class GfxEditText : GfxCharacter
    {
        public string Variable;
        public string InitialText;
        public GfxColor Color = new GfxColor(255, 0, 0, 0);
        public int FontHeight = 240;
    }

    public class GfxOp
    {
        public bool Remove;
        public ushort Depth;
        public bool HasChar;
        public ushort CharId;
        public bool Move;
        public GfxMatrix Matrix;
        public GfxCxForm Cx;
        public string Name;
        public int ClipDepth = -1;
    }
    public class GfxDisplayItem
    {
        public ushort Depth;
        public ushort CharId;
        public GfxMatrix Matrix = new GfxMatrix();
        public GfxCxForm Cx = new GfxCxForm();
        public string Name;
        public int ClipDepth = -1;
        public GfxDisplayItem Clone() { return (GfxDisplayItem)MemberwiseClone(); }
    }
    public class GfxTimeline
    {
        public List<List<GfxOp>> Frames = new List<List<GfxOp>>();
        public List<GfxOp> Current = new List<GfxOp>();
        public int ActionCount;
        public Dictionary<string, int> Labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   //frame label -> 0-based frame
        public Dictionary<int, List<byte[]>> FrameScripts = new Dictionary<int, List<byte[]>>();                 //DoAction code of each frame
        public void AddScript(byte[] code)
        {
            List<byte[]> l;
            if (!FrameScripts.TryGetValue(Frames.Count, out l)) FrameScripts[Frames.Count] = l = new List<byte[]>();
            l.Add(code);
        }
        public int FrameCount { get { return Math.Max(1, Frames.Count); } }
        private List<GfxDisplayItem>[] cache;

        public void EndFrame() { Frames.Add(Current); Current = new List<GfxOp>(); }
        public void Finish() { if (Current.Count > 0) EndFrame(); cache = null; }

        //display list (sorted by depth) after the given frame has been executed
        public List<GfxDisplayItem> GetDisplayList(int frame)
        {
            if (Frames.Count == 0) return new List<GfxDisplayItem>();
            if (frame < 0) frame = 0;
            if (frame >= Frames.Count) frame = Frames.Count - 1;
            if (cache == null) cache = new List<GfxDisplayItem>[Frames.Count];
            int start = frame;
            while ((start >= 0) && (cache[start] == null)) start--;
            var state = new SortedDictionary<ushort, GfxDisplayItem>();
            if (start >= 0)
            {
                foreach (var it in cache[start]) state[it.Depth] = it.Clone();
            }
            for (int f = start + 1; f <= frame; f++)
            {
                foreach (var op in Frames[f])
                {
                    if (op.Remove) { state.Remove(op.Depth); continue; }
                    GfxDisplayItem item;
                    state.TryGetValue(op.Depth, out item);
                    if (op.HasChar && (!op.Move || (item == null)))
                    {
                        item = new GfxDisplayItem { Depth = op.Depth, CharId = op.CharId };
                        state[op.Depth] = item;
                    }
                    else if (op.HasChar && op.Move)
                    {
                        item = item.Clone(); item.CharId = op.CharId; state[op.Depth] = item;
                    }
                    else if (item != null)
                    {
                        item = item.Clone(); state[op.Depth] = item;
                    }
                    if (item == null) continue;
                    if (op.Matrix != null) item.Matrix = op.Matrix;
                    if (op.Cx != null) item.Cx = op.Cx;
                    if (op.Name != null) item.Name = op.Name;
                    if (op.ClipDepth >= 0) item.ClipDepth = op.ClipDepth;
                }
                var snap = new List<GfxDisplayItem>();
                foreach (var kv in state) snap.Add(kv.Value);
                cache[f] = snap;
            }
            return cache[frame] ?? new List<GfxDisplayItem>();
        }
    }

    public class GfxFile
    {
        public string Path;
        public string Signature;       //GFX, CFX, FWS, CWS
        public bool IsScaleform { get { return Signature == "GFX" || Signature == "CFX"; } }
        public byte Version;
        public uint FileLength;
        public GfxRect Stage;
        public float FrameRate;
        public int RootFrameCount;
        public GfxColor Background = new GfxColor(255, 255, 255, 255);
        public bool HasBackground;

        public GfxTimeline Root = new GfxTimeline();
        public Dictionary<ushort, GfxCharacter> Characters = new Dictionary<ushort, GfxCharacter>();
        public List<string> Imports = new List<string>();
        public List<string> Exports = new List<string>();
        public List<string> ExporterInfo = new List<string>();
        public List<string> ScriptStrings = new List<string>();
        public Dictionary<int, int> TagCounts = new Dictionary<int, int>();
        public List<string> Errors = new List<string>();
        public int ScriptCount;
        public List<GfxScript> Scripts = new List<GfxScript>();   //the bytecode of every DoAction / DoInitAction, read on demand
        private int curSprite = -1;

        public static GfxFile Load(byte[] data, string path = null)
        {
            if ((data == null) || (data.Length < 8)) throw new InvalidDataException("Not a GFX/SWF file (too short)");
            var f = new GfxFile();
            f.Path = path;
            f.Signature = Encoding.ASCII.GetString(data, 0, 3);
            if ((f.Signature != "GFX") && (f.Signature != "CFX") && (f.Signature != "FWS") && (f.Signature != "CWS"))
                throw new InvalidDataException("Not a GFX/SWF file (signature " + f.Signature + ")");
            f.Version = data[3];
            f.FileLength = BitConverter.ToUInt32(data, 4);

            byte[] body;
            if ((f.Signature == "CFX") || (f.Signature == "CWS"))
            {
                using (var ms = new MemoryStream(data, 10, data.Length - 10)) //skip the 2 zlib header bytes
                using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (var outs = new MemoryStream())
                {
                    ds.CopyTo(outs);
                    body = outs.ToArray();
                }
            }
            else
            {
                body = new byte[data.Length - 8];
                Buffer.BlockCopy(data, 8, body, 0, body.Length);
            }

            var br = new GfxBitReader(body, 0, body.Length);
            f.Stage = br.ReadRect();
            f.FrameRate = br.ReadU16() / 256f;
            f.RootFrameCount = br.ReadU16();
            f.ParseTags(br, f.Root, body.Length, false);
            f.Root.Finish();
            return f;
        }

        private static string TagName(int t)
        {
            switch (t)
            {
                case 0: return "End"; case 1: return "ShowFrame"; case 2: return "DefineShape"; case 4: return "PlaceObject"; case 5: return "RemoveObject";
                case 6: return "DefineBits"; case 8: return "JPEGTables"; case 9: return "SetBackgroundColor"; case 10: return "DefineFont"; case 11: return "DefineText";
                case 12: return "DoAction"; case 13: return "DefineFontInfo"; case 14: return "DefineSound"; case 20: return "DefineBitsLossless"; case 21: return "DefineBitsJPEG2";
                case 22: return "DefineShape2"; case 24: return "Protect"; case 26: return "PlaceObject2"; case 28: return "RemoveObject2"; case 32: return "DefineShape3";
                case 33: return "DefineText2"; case 34: return "DefineButton2"; case 35: return "DefineBitsJPEG3"; case 36: return "DefineBitsLossless2"; case 37: return "DefineEditText";
                case 39: return "DefineSprite"; case 43: return "FrameLabel"; case 45: return "SoundStreamHead2"; case 48: return "DefineFont2"; case 56: return "ExportAssets";
                case 57: return "ImportAssets"; case 59: return "DoInitAction"; case 69: return "FileAttributes"; case 70: return "PlaceObject3"; case 71: return "ImportAssets2";
                case 73: return "DefineFontAlignZones"; case 74: return "CSMTextSettings"; case 75: return "DefineFont3"; case 76: return "SymbolClass"; case 77: return "Metadata";
                case 82: return "DoABC"; case 83: return "DefineShape4"; case 88: return "DefineFontName";
                case 1000: return "ExporterInfo"; case 1001: return "DefineExternalImage"; case 1002: return "FontTextureInfo"; case 1003: return "DefineExternalGradient";
                case 1004: return "DefineGradientMap"; case 1005: return "DefineCompactedFont"; case 1006: return "DefineExternalSound"; case 1007: return "DefineExternalStreamSound";
                case 1008: return "DefineSubImage"; case 1009: return "DefineExternalImage2"; case 1010: return "DefineExternalImage3";
            }
            return "Tag" + t;
        }
        public static string GetTagName(int t) { return TagName(t); }

        private void ParseTags(GfxBitReader br, GfxTimeline tl, int end, bool inSprite)
        {
            while (br.Pos + 2 <= end)
            {
                int h = br.ReadU16();
                int type = h >> 6;
                int len = h & 0x3F;
                if (len == 0x3F) len = (int)br.ReadU32();
                int start = br.Pos;
                int tend = Math.Min(end, start + len);
                if (type == 0) { br.Pos = tend; break; }
                int c; TagCounts.TryGetValue(type, out c); TagCounts[type] = c + 1;

                var tr = new GfxBitReader(br.Data, start, tend);
                try
                {
                    ParseTag(type, tr, tend, tl, inSprite);
                }
                catch (Exception ex)
                {
                    Errors.Add(TagName(type) + " (" + type + ") at " + start + ": " + ex.Message);
                }
                br.Pos = tend;
            }
        }

        private void AddChar(GfxCharacter ch)
        {
            Characters[ch.Id] = ch;
        }

        private void ParseTag(int type, GfxBitReader br, int tend, GfxTimeline tl, bool inSprite)
        {
            switch (type)
            {
                case 1: tl.EndFrame(); break;
                case 9: { var c = br.ReadRGB(); if (!inSprite) { Background = c; HasBackground = true; } break; }
                case 2: case 22: case 32: case 83: ParseShape(type, br); break;
                case 39: ParseSprite(br, tend); break;
                case 4: case 26: case 70: ParsePlace(type, br, tl); break;
                case 5: { br.ReadU16(); var depth = br.ReadU16(); tl.Current.Add(new GfxOp { Remove = true, Depth = depth }); break; }
                case 28: { var depth = br.ReadU16(); tl.Current.Add(new GfxOp { Remove = true, Depth = depth }); break; }
                case 12: case 59:
                    {
                        int owner = curSprite;
                        if (type == 59) owner = br.ReadU16(); //DoInitAction: the sprite it initialises (the class of a "__Packages" sprite)
                        tl.ActionCount++; ScriptCount++;
                        ExtractStrings(br.Data, br.Pos, tend);
                        var code = new byte[Math.Max(0, tend - br.Pos)];
                        Buffer.BlockCopy(br.Data, br.Pos, code, 0, code.Length);
                        Scripts.Add(new GfxScript { OwnerId = owner, Frame = tl.Frames.Count, IsInit = (type == 59), Code = code });
                        if (type == 12) tl.AddScript(code);
                        break;
                    }
                case 43: { var lbl = br.ReadString(); if (!tl.Labels.ContainsKey(lbl)) tl.Labels[lbl] = tl.Frames.Count; break; }
                case 56:
                    {
                        int n = br.ReadU16();
                        for (int i = 0; i < n; i++)
                        {
                            var id = br.ReadU16(); var name = br.ReadString();
                            Exports.Add(id + " = " + name);
                            GfxCharacter ch;
                            if (Characters.TryGetValue(id, out ch)) ch.Name = name;
                            else pendingExports[id] = name;
                        }
                        break;
                    }
                case 57: case 71:
                    {
                        var url = br.ReadString();
                        if (type == 71) { br.ReadU16(); }
                        int n = br.ReadU16();
                        var names = new List<string>();
                        for (int i = 0; i < n; i++)
                        {
                            var id = br.ReadU16(); var nm = br.ReadString();
                            names.Add(nm);
                            AddChar(new GfxImport { Id = id, Type = GfxCharType.Other, TagType = type, Name = nm, Url = url, Details = "imported from " + url });
                        }
                        Imports.Add(url + ": " + string.Join(", ", names));
                        break;
                    }
                case 20: case 36: ParseLossless(type, br, tend); break;
                case 21: case 35: ParseJpeg(type, br, tend); break;
                case 37: ParseEditText(br); break;
                case 11: case 33: { var id = br.ReadU16(); var ch = new GfxCharacter { Id = id, Type = GfxCharType.StaticText, TagType = type, Bounds = br.ReadRect(), HasBounds = true, Details = "static text" }; AddChar(ch); break; }
                case 48: case 75: ParseFont(type, br); break;
                case 10: { var id = br.ReadU16(); AddChar(new GfxCharacter { Id = id, Type = GfxCharType.Font, TagType = type, Details = "font (old style, no outlines read)" }); break; }
                case 34: { var id = br.ReadU16(); AddChar(new GfxCharacter { Id = id, Type = GfxCharType.Button, TagType = type, Details = "button" }); break; }
                case 14: { var id = br.ReadU16(); AddChar(new GfxCharacter { Id = id, Type = GfxCharType.Sound, TagType = type, Details = "sound" }); break; }
                case 1000: ParseExporterInfo(br, tend); break;
                case 1001: case 1009: case 1010: ParseExternalImage(type, br, tend); break;
            }
            ApplyPendingExports();
        }

        private readonly Dictionary<ushort, string> pendingExports = new Dictionary<ushort, string>();
        private void ApplyPendingExports()
        {
            if (pendingExports.Count == 0) return;
            List<ushort> done = null;
            foreach (var kv in pendingExports)
            {
                GfxCharacter ch;
                if (Characters.TryGetValue(kv.Key, out ch)) { ch.Name = kv.Value; (done ?? (done = new List<ushort>())).Add(kv.Key); }
            }
            if (done != null) foreach (var d in done) pendingExports.Remove(d);
        }

        private void ExtractStrings(byte[] d, int s, int e)
        {
            var sb = new StringBuilder();
            for (int i = s; i < e; i++)
            {
                byte b = d[i];
                if ((b >= 32) && (b < 127)) sb.Append((char)b);
                else
                {
                    if ((sb.Length >= 3) && (b == 0) && (ScriptStrings.Count < 2000)) ScriptStrings.Add(sb.ToString());
                    sb.Length = 0;
                }
            }
        }

        private void ParseExporterInfo(GfxBitReader br, int tend)
        {
            //version u16, flags u32 (only when version >= 0x10a), bitmap formats..., then the exporting tool's name and file list; keep it simple
            var data = br.Data;
            var sb = new StringBuilder();
            for (int i = br.Pos; i < tend; i++)
            {
                byte b = data[i];
                if ((b >= 32) && (b < 127)) sb.Append((char)b);
                else { if (sb.Length >= 3) ExporterInfo.Add(sb.ToString()); sb.Length = 0; }
            }
            if (sb.Length >= 3) ExporterInfo.Add(sb.ToString());
        }

        private void ParseExternalImage(int type, GfxBitReader br, int tend)
        {
            var id = br.ReadU16();
            var bmp = new GfxBitmap { Id = id, Type = GfxCharType.Bitmap, Kind = 3, TagType = type };
            try
            {
                if (type == 1001)
                {
                    br.ReadU16(); //format
                    bmp.Width = br.ReadU16(); bmp.Height = br.ReadU16();
                    int n = br.ReadU8();
                    bmp.FileName = Encoding.UTF8.GetString(br.Data, br.Pos, Math.Min(n, tend - br.Pos));
                }
                else
                {
                    br.ReadU16(); //format
                    br.ReadU16(); //reserved/flags
                    bmp.Width = br.ReadU16(); bmp.Height = br.ReadU16();
                    int n = br.ReadU8();
                    bmp.FileName = Encoding.UTF8.GetString(br.Data, br.Pos, Math.Min(n, tend - br.Pos));
                }
            }
            catch { }
            bmp.Details = "external image " + bmp.Width + "x" + bmp.Height + " " + bmp.FileName;
            AddChar(bmp);
        }

        private void ParseEditText(GfxBitReader br)
        {
            var et = new GfxEditText { Id = br.ReadU16(), Type = GfxCharType.EditText, TagType = 37 };
            et.Bounds = br.ReadRect(); et.HasBounds = true;
            br.Align();
            int f1 = br.ReadU8(), f2 = br.ReadU8();
            if ((f1 & 1) != 0) { br.ReadU16(); if ((f2 & 0x80) != 0) br.ReadString(); et.FontHeight = br.ReadU16(); }
            if ((f1 & 4) != 0) et.Color = br.ReadRGBA();
            if ((f1 & 2) != 0) br.ReadU16();
            if ((f2 & 0x20) != 0) { br.ReadU8(); br.ReadU16(); br.ReadU16(); br.ReadU16(); br.ReadU16(); }
            et.Variable = br.ReadString();
            if ((f1 & 0x80) != 0) et.InitialText = br.ReadString();
            et.Details = "text box" + (string.IsNullOrEmpty(et.Variable) ? "" : " var=" + et.Variable) + (string.IsNullOrEmpty(et.InitialText) ? "" : " \"" + et.InitialText + "\"");
            AddChar(et);
        }

        //DefineFont2 / DefineFont3: outlines of the glyphs, character codes, and (if there) metrics
        private void ParseFont(int type, GfxBitReader br)
        {
            var f = new GfxFont { Id = br.ReadU16(), Type = GfxCharType.Font, TagType = type };
            int flags = br.ReadU8();
            br.ReadU8(); //language
            int nameLen = br.ReadU8();
            var nb = new byte[nameLen];
            for (int i = 0; i < nameLen; i++) nb[i] = br.ReadU8();
            f.FontName = Encoding.UTF8.GetString(nb).TrimEnd('\0');
            int n = br.ReadU16();
            bool wideOff = (flags & 8) != 0, wideCodes = ((flags & 4) != 0) || (type == 75);
            f.Bold = (flags & 1) != 0; f.Italic = (flags & 2) != 0; f.HasLayout = (flags & 0x80) != 0;
            f.EmSquare = (type == 75) ? 20480 : 1024;
            int tableStart = br.Pos;
            var offs = new uint[n];
            for (int i = 0; i < n; i++) offs[i] = wideOff ? br.ReadU32() : br.ReadU16();
            uint codeOff = wideOff ? br.ReadU32() : br.ReadU16();
            int codePos = tableStart + (int)codeOff;
            var cr = new GfxBitReader(br.Data, codePos, br.End);
            for (int i = 0; i < n; i++)
            {
                var gl = new GfxGlyph { Code = wideCodes ? cr.ReadU16() : cr.ReadU8() };
                var sh = new GfxShape { Type = GfxCharType.Shape, TagType = 2 };
                sh.Fills.Add(new GfxFillStyle { Type = 0, Color = new GfxColor(255, 255, 255, 255) });
                try { ReadShapeBody(new GfxBitReader(br.Data, tableStart + (int)offs[i], br.End), 2, sh); }
                catch (Exception ex) { if (Errors.Count < 50) Errors.Add("font " + f.FontName + " glyph " + i + ": " + ex.Message); }
                gl.Shape = sh;
                f.Glyphs.Add(gl);
                if (!f.ByCode.ContainsKey(gl.Code)) f.ByCode[gl.Code] = gl;
            }
            if (f.HasLayout)
            {
                try
                {
                    var lr = new GfxBitReader(br.Data, codePos + n * (wideCodes ? 2 : 1), br.End);
                    f.Ascent = lr.ReadS16(); f.Descent = lr.ReadS16(); f.Leading = lr.ReadS16();
                    for (int i = 0; i < n; i++) f.Glyphs[i].Advance = lr.ReadS16();
                    for (int i = 0; i < n; i++) lr.ReadRect();
                    f.KerningPairs = lr.ReadU16();
                }
                catch (Exception ex) { if (Errors.Count < 50) Errors.Add("font " + f.FontName + " metrics: " + ex.Message); }
            }
            int cols = 16, rows = (n + cols - 1) / cols + 2;
            f.Bounds = new GfxRect { XMin = 0, YMin = 0, XMax = cols * 1400, YMax = rows * 1400 };
            f.HasBounds = true;
            f.Details = (string.IsNullOrEmpty(f.FontName) ? "font" : f.FontName) + (f.Bold ? " bold" : "") + (f.Italic ? " italic" : "") + ", " + n + " glyphs";
            AddChar(f);
        }

        private void ParseSprite(GfxBitReader br, int tend)
        {
            var sp = new GfxSprite { Id = br.ReadU16(), Type = GfxCharType.Sprite, TagType = 39 };
            int frames = br.ReadU16();
            var prevSprite = curSprite;
            curSprite = sp.Id;
            try { ParseTags(br, sp.Timeline, tend, true); }
            finally { curSprite = prevSprite; }
            sp.Timeline.Finish();
            sp.Details = sp.Timeline.FrameCount + " frame(s), " + sp.Timeline.Frames.Sum(f => f.Count) + " placements" + (sp.Timeline.ActionCount > 0 ? ", " + sp.Timeline.ActionCount + " script(s)" : "");
            AddChar(sp);
        }

        private void ParsePlace(int type, GfxBitReader br, GfxTimeline tl)
        {
            var op = new GfxOp();
            if (type == 4)
            {
                op.CharId = br.ReadU16(); op.HasChar = true;
                op.Depth = br.ReadU16();
                op.Matrix = br.ReadMatrix();
                if (!br.Eof) op.Cx = br.ReadCxForm(false);
                tl.Current.Add(op);
                return;
            }
            int f1 = br.ReadU8();
            int f2 = (type == 70) ? br.ReadU8() : 0;
            op.Depth = br.ReadU16();
            op.Move = (f1 & 1) != 0;
            if ((type == 70) && (((f2 & 0x08) != 0) || (((f2 & 0x10) != 0) && ((f1 & 2) != 0)))) br.ReadString(); //class name
            if ((f1 & 2) != 0) { op.CharId = br.ReadU16(); op.HasChar = true; }
            if ((f1 & 4) != 0) op.Matrix = br.ReadMatrix();
            if ((f1 & 8) != 0) op.Cx = br.ReadCxForm(true);
            if ((f1 & 0x10) != 0) br.ReadU16();
            if ((f1 & 0x20) != 0) op.Name = br.ReadString();
            if ((f1 & 0x40) != 0) op.ClipDepth = br.ReadU16();
            tl.Current.Add(op);
        }

        private void ParseLossless(int type, GfxBitReader br, int tend)
        {
            var bmp = new GfxBitmap { Id = br.ReadU16(), Type = GfxCharType.Bitmap, Kind = 2, TagType = type };
            bmp.LosslessFormat = br.ReadU8();
            bmp.Width = br.ReadU16(); bmp.Height = br.ReadU16();
            int colors = 0;
            if (bmp.LosslessFormat == 3) colors = br.ReadU8() + 1;
            int len = tend - br.Pos;
            var comp = new byte[len];
            Buffer.BlockCopy(br.Data, br.Pos, comp, 0, len);
            using (var ms = new MemoryStream(comp, 2, Math.Max(0, len - 2)))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var outs = new MemoryStream())
            {
                ds.CopyTo(outs);
                bmp.Data = outs.ToArray();
            }
            bmp.Details = "lossless bitmap " + bmp.Width + "x" + bmp.Height + (type == 36 ? " (alpha)" : "") + " fmt " + bmp.LosslessFormat + (colors > 0 ? " (" + colors + " colours)" : "");
            AddChar(bmp);
        }

        private void ParseJpeg(int type, GfxBitReader br, int tend)
        {
            var bmp = new GfxBitmap { Id = br.ReadU16(), Type = GfxCharType.Bitmap, Kind = 1, TagType = type };
            int alphaOffset = 0;
            if (type == 35) alphaOffset = (int)br.ReadU32();
            int jpegLen = (type == 35) ? alphaOffset : (tend - br.Pos);
            bmp.Data = new byte[jpegLen];
            Buffer.BlockCopy(br.Data, br.Pos, bmp.Data, 0, jpegLen);
            if (type == 35)
            {
                int alen = tend - br.Pos - jpegLen;
                if (alen > 2)
                {
                    using (var ms = new MemoryStream(br.Data, br.Pos + jpegLen + 2, alen - 2))
                    using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                    using (var outs = new MemoryStream())
                    {
                        ds.CopyTo(outs);
                        bmp.AlphaData = outs.ToArray();
                    }
                }
            }
            bmp.Details = "JPEG bitmap" + (type == 35 ? " (alpha)" : "");
            AddChar(bmp);
        }

        //---------------------------------------------------------------- shapes

        private GfxFillStyle ReadFill(GfxBitReader br, int type)
        {
            var fs = new GfxFillStyle();
            fs.Type = br.ReadU8();
            if (fs.Type == 0)
            {
                fs.Color = (type >= 32) ? br.ReadRGBA() : br.ReadRGB();
            }
            else if ((fs.Type == 0x10) || (fs.Type == 0x12) || (fs.Type == 0x13))
            {
                fs.Matrix = br.ReadMatrix();
                br.Align();
                br.ReadUB(2); br.ReadUB(2);
                int n = (int)br.ReadUB(4);
                for (int i = 0; i < n; i++)
                {
                    var ratio = br.ReadU8();
                    var col = (type >= 32) ? br.ReadRGBA() : br.ReadRGB();
                    fs.Stops.Add(new GfxGradStop { Ratio = ratio, Color = col });
                }
                if (fs.Type == 0x13) fs.Focal = br.ReadU16() / 256f;
            }
            else if ((fs.Type >= 0x40) && (fs.Type <= 0x43))
            {
                fs.BitmapId = br.ReadU16();
                fs.Matrix = br.ReadMatrix();
            }
            return fs;
        }
        private int ReadCount(GfxBitReader br, int type)
        {
            int n = br.ReadU8();
            if ((n == 0xFF) && (type != 2)) n = br.ReadU16();
            return n;
        }
        private void ReadStyles(GfxBitReader br, int type, GfxShape shape)
        {
            int nf = ReadCount(br, type);
            for (int i = 0; i < nf; i++) shape.Fills.Add(ReadFill(br, type));
            int nl = ReadCount(br, type);
            for (int i = 0; i < nl; i++)
            {
                var ls = new GfxLineStyle();
                ls.Width = br.ReadU16();
                if (type == 83)
                {
                    int flags1 = br.ReadU8(), flags2 = br.ReadU8();
                    int join = (flags1 >> 4) & 3; bool hasFill = (flags1 & 8) != 0;
                    if (join == 2) br.ReadU16();
                    if (hasFill) ls.Fill = ReadFill(br, type); else ls.Color = br.ReadRGBA();
                    if (ls.Fill != null) ls.Color = (ls.Fill.Type == 0) ? ls.Fill.Color : (ls.Fill.Stops.Count > 0 ? ls.Fill.Stops[0].Color : new GfxColor(255, 0, 0, 0));
                }
                else
                {
                    ls.Color = (type >= 32) ? br.ReadRGBA() : br.ReadRGB();
                }
                shape.Lines.Add(ls);
            }
        }

        //the records of a shape (a character's, or a glyph of a font), from the fill / line bit counts to the end record
        private void ReadShapeBody(GfxBitReader br, int type, GfxShape shape)
        {
            int fillBits = (int)br.ReadUB(4), lineBits = (int)br.ReadUB(4);
            int fillBase = 0, lineBase = 0;
            int x = 0, y = 0, fill0 = 0, fill1 = 0, line = 0;
            while (true)
            {
                if (br.ReadUB(1) == 0)
                {
                    uint flags = br.ReadUB(5);
                    if (flags == 0) break;
                    if ((flags & 1) != 0)
                    {
                        int nb = (int)br.ReadUB(5);
                        x = br.ReadSB(nb); y = br.ReadSB(nb);
                    }
                    if ((flags & 2) != 0) fill0 = (int)br.ReadUB(fillBits);
                    if ((flags & 4) != 0) fill1 = (int)br.ReadUB(fillBits);
                    if ((flags & 8) != 0) line = (int)br.ReadUB(lineBits);
                    if ((flags & 16) != 0)
                    {
                        br.Align();
                        fillBase = shape.Fills.Count; lineBase = shape.Lines.Count;
                        ReadStyles(br, type, shape);
                        br.Align();
                        fillBits = (int)br.ReadUB(4); lineBits = (int)br.ReadUB(4);
                        //style numbers restart from 1 after new styles; pending selections are reset by the encoder
                        if ((flags & 2) == 0) fill0 = 0;
                        if ((flags & 4) == 0) fill1 = 0;
                        if ((flags & 8) == 0) line = 0;
                    }
                }
                else
                {
                    var e = new GfxEdge { X0 = x, Y0 = y };
                    if (br.ReadUB(1) == 1)
                    {
                        int nb = (int)br.ReadUB(4) + 2;
                        int dx = 0, dy = 0;
                        if (br.ReadUB(1) == 1) { dx = br.ReadSB(nb); dy = br.ReadSB(nb); }
                        else if (br.ReadUB(1) == 1) dy = br.ReadSB(nb);
                        else dx = br.ReadSB(nb);
                        x += dx; y += dy;
                        e.X1 = x; e.Y1 = y;
                    }
                    else
                    {
                        int nb = (int)br.ReadUB(4) + 2;
                        int cdx = br.ReadSB(nb), cdy = br.ReadSB(nb), adx = br.ReadSB(nb), ady = br.ReadSB(nb);
                        e.Cx = x + cdx; e.Cy = y + cdy; e.Curve = true;
                        x += cdx + adx; y += cdy + ady;
                        e.X1 = x; e.Y1 = y;
                    }
                    if (fill0 != 0) Add(shape.FillEdges, fillBase + fill0 - 1, e.Reversed());
                    if (fill1 != 0) Add(shape.FillEdges, fillBase + fill1 - 1, e);
                    if (line != 0) Add(shape.LineEdges, lineBase + line - 1, e);
                }
            }
        }

        private void ParseShape(int type, GfxBitReader br)
        {
            var shape = new GfxShape { Id = br.ReadU16(), Type = GfxCharType.Shape, TagType = type };
            shape.Bounds = br.ReadRect(); shape.HasBounds = true;
            if (type == 83) { br.ReadRect(); br.ReadU8(); }
            ReadStyles(br, type, shape);
            br.Align();
            ReadShapeBody(br, type, shape);
            shape.Details = shape.Fills.Count + " fill(s), " + shape.Lines.Count + " line(s)";
            AddChar(shape);
        }
        private static void Add(Dictionary<int, List<GfxEdge>> d, int key, GfxEdge e)
        {
            List<GfxEdge> l;
            if (!d.TryGetValue(key, out l)) { l = new List<GfxEdge>(); d[key] = l; }
            l.Add(e);
        }
    }

    internal static class GfxLinq
    {
        public static int Sum<T>(this List<T> list, Func<T, int> f) { int s = 0; foreach (var i in list) s += f(i); return s; }
    }
}
