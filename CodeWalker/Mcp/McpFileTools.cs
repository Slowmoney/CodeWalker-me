using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CodeWalker.Mcp
{
    //File/data tools: UI-free, they run on the MCP worker threads using CodeWalker.Core.
    //They only read; nothing here modifies files or the project.

    public static class McpFileTools
    {
        public static void Register(McpServer s, Func<GameFileCache> getCache)
        {
            Func<string, string, Dictionary<string, object>> S = McpSchema.Prop;

            s.AddTool("read_xml",
                "Convert a map/model file (ymap, ytyp, ydr, ydd, yft, ytd, ybn, ymt, ynd, ynv, rel, ...) to CodeWalker XML and return it as text. " +
                "Text files (xml, meta, lua, toml, json, txt) are returned as they are. Use offset/max_chars to page through big results.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "path", S("string", "Absolute path of the file on disk") },
                    { "offset", S("integer", "Character offset to start from (default 0)") },
                    { "max_chars", S("integer", "Maximum characters to return (default 20000)") },
                }, "path"),
                a => ReadXml(a));

            s.AddTool("list_archetypes",
                "List the archetypes defined in a ytyp file: name, texture dictionary, drawable dictionary, extension types (ladder, door, light...).",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "path", S("string", "Absolute path of the .ytyp") },
                    { "filter", S("string", "Only archetypes whose name contains this text") },
                    { "limit", S("integer", "Maximum number of archetypes (default 200)") },
                }, "path"),
                a => ListArchetypes(a));

            s.AddTool("list_entities",
                "List the entities placed in a ymap file: archetype name, position, rotation, lod level, parent index.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "path", S("string", "Absolute path of the .ymap") },
                    { "filter", S("string", "Only entities whose archetype name contains this text") },
                    { "offset", S("integer", "Skip this many entities (default 0)") },
                    { "limit", S("integer", "Maximum number of entities (default 200)") },
                }, "path"),
                a => ListEntities(a));

            s.AddTool("ytd_info",
                "List the textures inside a ytd file: name, size, format, mip levels.",
                McpSchema.Obj(new Dictionary<string, object> { { "path", S("string", "Absolute path of the .ytd") } }, "path"),
                a => YtdInfo(a, getCache));

            s.AddTool("ydr_info",
                "Summarise a ydr file: bounds, models, shaders and the textures each shader references, and the embedded texture dictionary.",
                McpSchema.Obj(new Dictionary<string, object> { { "path", S("string", "Absolute path of the .ydr") } }, "path"),
                a => YdrInfo(a));

            s.AddTool("find_archetype",
                "Look up an archetype by name in the loaded game + project (as the renderer sees it): which ytyp defines it, its texture dictionary, drawable name, and whether a drawable file exists.",
                McpSchema.Obj(new Dictionary<string, object> { { "name", S("string", "Archetype name, or its hash number") } }, "name"),
                a => FindArchetype(a, getCache));

            s.AddTool("txd_chain",
                "Show the texture dictionary parent chain for a txd name, exactly as the renderer resolves it (project gtxd.meta relationships first, then vanilla): each hop, where the parent comes from, whether the ytd exists/loaded and how many textures it has.",
                McpSchema.Obj(new Dictionary<string, object> { { "name", S("string", "Texture dictionary (ytd) name without extension") } }, "name"),
                a => TxdChain(a, getCache));

            s.AddTool("resolve_textures",
                "For a ydr (path) and a texture dictionary name, report where every texture the model references would be found, walking the txd parent chain like the renderer does. Textures reported as MISSING are the ones that render untextured.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "path", S("string", "Absolute path of the .ydr") },
                    { "txd", S("string", "Texture dictionary name the archetype uses (default: the ydr file name)") },
                }, "path"),
                a => ResolveTextures(a, getCache));
        }


        //---------------------------------------------------------------- helpers

        private static string Hs(uint hash)
        {
            if (hash == 0) return "";
            var s = JenkIndex.TryGetString(hash);
            if (!string.IsNullOrEmpty(s)) return s;
            if (Enum.IsDefined(typeof(MetaName), hash)) return ((MetaName)hash).ToString(); //shader parameter names etc.
            return "0x" + hash.ToString("X8");
        }

        private static string Hs(MetaName n) { return Hs((uint)n); }

        //matches a name filter against a hashed name: by substring when the name is known, or by hash of the filter text
        private static bool Matches(uint hash, string name, string filter)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            if (name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return JenkHash.GenHash(filter.ToLowerInvariant()) == hash;
        }

        private static string Num(float f) { return f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }

        private static string V3(System.Numerics.Vector3 v) { return Num(v.X) + ", " + Num(v.Y) + ", " + Num(v.Z); }

        private static string RequirePath(McpArgs a)
        {
            var p = a.GetString("path");
            if (string.IsNullOrEmpty(p)) throw new ArgumentException("path is required");
            if (!File.Exists(p)) throw new FileNotFoundException("File not found: " + p);
            return p;
        }

        //Loads a loose file into a RpfFileEntry + decompressed data, like the Explorer does for files from the filesystem.
        private static RpfFileEntry CreateFileEntry(string path, ref byte[] data)
        {
            var name = Path.GetFileName(path);
            RpfFileEntry e;
            uint rsc7 = (data?.Length > 4) ? BitConverter.ToUInt32(data, 0) : 0;
            if (rsc7 == 0x37435352) //RSC7
            {
                e = RpfFile.CreateResourceFileEntry(ref data, 0);
                data = ResourceBuilder.Decompress(data);
            }
            else
            {
                var be = new RpfBinaryFileEntry();
                be.FileSize = (uint)data.Length;
                be.FileUncompressedSize = be.FileSize;
                e = be;
            }
            e.Name = name;
            e.NameLower = name.ToLowerInvariant();
            e.NameHash = JenkHash.GenHash(e.NameLower);
            e.ShortNameHash = JenkHash.GenHash(Path.GetFileNameWithoutExtension(e.NameLower));
            e.Path = path;
            return e;
        }

        private static T LoadFile<T>(string path) where T : class, PackedFile, new()
        {
            var data = File.ReadAllBytes(path);
            var e = CreateFileEntry(path, ref data);
            var f = RpfFile.GetFile<T>(e, data);
            if (f == null) throw new InvalidDataException("Unable to load " + path);
            return f;
        }

        private static McpToolResult Page(string text, McpArgs a, string header)
        {
            int offset = Math.Max(0, a.GetInt("offset", 0));
            int max = Math.Max(1, a.GetInt("max_chars", 20000));
            if (offset > text.Length) offset = text.Length;
            int len = Math.Min(max, text.Length - offset);
            var sb = new StringBuilder();
            sb.AppendLine(header + " [chars " + offset + "-" + (offset + len) + " of " + text.Length + (offset + len < text.Length ? "; call again with offset=" + (offset + len) : "") + "]");
            sb.Append(text, offset, len);
            return McpToolResult.FromText(sb.ToString());
        }

        private static string Str(object o) { return o == null ? "" : o.ToString(); }


        //---------------------------------------------------------------- tools

        private static McpToolResult ReadXml(McpArgs a)
        {
            var path = RequirePath(a);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".xml" || ext == ".meta" || ext == ".lua" || ext == ".toml" || ext == ".json" || ext == ".txt" || ext == ".cfg")
            {
                return Page(File.ReadAllText(path), a, path);
            }
            var data = File.ReadAllBytes(path);
            var e = CreateFileEntry(path, ref data);
            string newfn;
            var xml = MetaXml.GetXml(e, data, out newfn, "");
            if (string.IsNullOrEmpty(xml)) return McpToolResult.Error("Unable to convert " + Path.GetFileName(path) + " to XML (unsupported or damaged file)");
            return Page(xml, a, newfn ?? path);
        }

        private static McpToolResult ListArchetypes(McpArgs a)
        {
            var path = RequirePath(a);
            var filter = a.GetString("filter");
            int limit = a.GetInt("limit", 200);
            var ytyp = LoadFile<YtypFile>(path);
            var res = new List<object>();
            int total = ytyp.AllArchetypes?.Length ?? 0;
            int matched = 0;
            if (ytyp.AllArchetypes != null)
            {
                foreach (var arch in ytyp.AllArchetypes)
                {
                    var name = Hs(arch.Hash);
                    if (!Matches(arch.Hash, name, filter)) continue;
                    matched++;
                    if (res.Count >= limit) continue;
                    var ext = new List<string>();
                    if (arch.Extensions != null) foreach (var x in arch.Extensions) ext.Add(x?.GetType().Name ?? "?");
                    res.Add(new Dictionary<string, object> {
                        { "name", name },
                        { "type", arch.Type.ToString() },
                        { "asset", Hs(arch._BaseArchetypeDef.assetName) },
                        { "txd", Hs(arch.TextureDict) },
                        { "drawableDict", Hs(arch.DrawableDict) },
                        { "lodDist", arch.LodDist },
                        { "extensions", ext },
                    });
                }
            }
            return McpToolResult.FromJson(new Dictionary<string, object> {
                { "file", Path.GetFileName(path) }, { "total", total }, { "matched", matched }, { "returned", res.Count }, { "archetypes", res } });
        }

        private static McpToolResult ListEntities(McpArgs a)
        {
            var path = RequirePath(a);
            var filter = a.GetString("filter");
            int offset = Math.Max(0, a.GetInt("offset", 0));
            int limit = a.GetInt("limit", 200);
            var ymap = LoadFile<YmapFile>(path);
            var res = new List<object>();
            int total = ymap.AllEntities?.Length ?? 0;
            int matched = 0;
            if (ymap.AllEntities != null)
            {
                foreach (var ent in ymap.AllEntities)
                {
                    var an = Hs(ent.CEntityDef.archetypeName);
                    if (!Matches(ent.CEntityDef.archetypeName, an, filter)) continue;
                    matched++;
                    if ((matched <= offset) || (res.Count >= limit)) continue;
                    res.Add(new Dictionary<string, object> {
                        { "index", ent.Index },
                        { "archetype", an },
                        { "position", V3(ent.Position) },
                        { "rotation", Num(ent.Orientation.X) + ", " + Num(ent.Orientation.Y) + ", " + Num(ent.Orientation.Z) + ", " + Num(ent.Orientation.W) },
                        { "scale", V3(ent.Scale) },
                        { "lodLevel", ent.CEntityDef.lodLevel.ToString() },
                        { "flags", ent.CEntityDef.flags },
                        { "parentIndex", ent.CEntityDef.parentIndex },
                    });
                }
            }
            return McpToolResult.FromJson(new Dictionary<string, object> {
                { "file", Path.GetFileName(path) }, { "total", total }, { "matched", matched }, { "offset", offset }, { "returned", res.Count }, { "entities", res } });
        }

        private static McpToolResult YtdInfo(McpArgs a, Func<GameFileCache> getCache)
        {
            var path = RequirePath(a);
            var ytd = LoadFile<YtdFile>(path);
            var res = new List<object>();
            var tex = ytd.TextureDict?.Textures?.data_items;
            if (tex != null)
            {
                foreach (var t in tex)
                {
                    res.Add(new Dictionary<string, object> {
                        { "name", t.Name }, { "width", t.Width }, { "height", t.Height }, { "format", t.Format.ToString() }, { "mips", t.Levels } });
                }
            }
            return McpToolResult.FromJson(new Dictionary<string, object> { { "file", Path.GetFileName(path) }, { "count", res.Count }, { "textures", res } });
        }

        private static IEnumerable<KeyValuePair<string, TextureBase>> ShaderTextures(DrawableBase d)
        {
            var shaders = d?.ShaderGroup?.Shaders?.data_items;
            if (shaders == null) yield break;
            foreach (var sh in shaders)
            {
                var ps = sh?.ParametersList?.Parameters;
                if (ps == null) continue;
                var hs = sh.ParametersList.Hashes;
                for (int i = 0; i < ps.Length; i++)
                {
                    var tb = ps[i]?.Data as TextureBase;
                    if (tb == null) continue;
                    var pname = ((hs != null) && (i < hs.Length)) ? Hs(hs[i]) : ("param" + i);
                    yield return new KeyValuePair<string, TextureBase>(Hs(sh.Name) + ":" + pname, tb);
                }
            }
        }

        private static McpToolResult YdrInfo(McpArgs a)
        {
            var path = RequirePath(a);
            var ydr = LoadFile<YdrFile>(path);
            var d = ydr.Drawable;
            if (d == null) return McpToolResult.Error("The ydr has no drawable");
            var shaders = new List<object>();
            if (d.ShaderGroup?.Shaders?.data_items != null)
            {
                foreach (var sh in d.ShaderGroup.Shaders.data_items)
                {
                    var texs = new List<string>();
                    var ps = sh?.ParametersList?.Parameters;
                    var hs = sh?.ParametersList?.Hashes;
                    if (ps != null)
                    {
                        for (int i = 0; i < ps.Length; i++)
                        {
                            var tb = ps[i]?.Data as TextureBase;
                            if (tb == null) continue;
                            texs.Add(((hs != null) && (i < hs.Length) ? Hs(hs[i]) : "param" + i) + " = " + tb.Name + ((tb is Texture) ? " (embedded)" : ""));
                        }
                    }
                    shaders.Add(new Dictionary<string, object> { { "shader", Hs(sh.FileName) }, { "textures", texs } });
                }
            }
            var embedded = new List<string>();
            var et = d.ShaderGroup?.TextureDictionary?.Textures?.data_items;
            if (et != null) foreach (var t in et) embedded.Add(t.Name);
            int geoms = 0;
            if (d.AllModels != null) foreach (var m in d.AllModels) geoms += m?.Geometries?.Length ?? 0;
            return McpToolResult.FromJson(new Dictionary<string, object> {
                { "file", Path.GetFileName(path) },
                { "name", d.Name },
                { "boundingCenter", V3(d.BoundingCenter) },
                { "boundingRadius", d.BoundingSphereRadius },
                { "models", d.AllModels?.Length ?? 0 },
                { "geometries", geoms },
                { "shaders", shaders },
                { "embeddedTextures", embedded },
            });
        }

        private static McpToolResult FindArchetype(McpArgs a, Func<GameFileCache> getCache)
        {
            var cache = getCache();
            if ((cache == null) || !cache.IsInited) return McpToolResult.Error("Game file cache isn't loaded yet");
            var name = a.GetString("name");
            uint hash;
            if (!uint.TryParse(name, out hash)) hash = JenkHash.GenHash(name.ToLowerInvariant());
            var arch = cache.GetArchetype(hash);
            if (arch == null) return McpToolResult.Error("Archetype not found: " + name + " (hash 0x" + hash.ToString("X8") + ")");
            var assetHash = arch._BaseArchetypeDef.assetName;
            var ext = new List<string>();
            if (arch.Extensions != null) foreach (var x in arch.Extensions) ext.Add(x?.GetType().Name ?? "?");
            return McpToolResult.FromJson(new Dictionary<string, object> {
                { "name", Hs(arch.Hash) },
                { "type", arch.Type.ToString() },
                { "ytyp", arch.Ytyp?.Name ?? arch.Ytyp?.RpfFileEntry?.Name },
                { "ytypPath", arch.Ytyp?.FilePath ?? arch.Ytyp?.RpfFileEntry?.Path },
                { "asset", Hs(assetHash) },
                { "txd", Hs(arch.TextureDict) },
                { "drawableDict", Hs(arch.DrawableDict) },
                { "lodDist", arch.LodDist },
                { "extensions", ext },
                { "ydrFileInGame", (cache.YdrDict != null) && cache.YdrDict.ContainsKey(assetHash) },
            });
        }

        private static YtdFile WaitYtd(GameFileCache cache, uint hash, int timeoutMs)
        {
            var ytd = cache.GetYtd(hash);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while ((ytd != null) && !ytd.Loaded && (sw.ElapsedMilliseconds < timeoutMs))
            {
                Thread.Sleep(50);
                ytd = cache.GetYtd(hash); //keep requesting, the content thread may drop requests
            }
            return ytd;
        }

        private static McpToolResult TxdChain(McpArgs a, Func<GameFileCache> getCache)
        {
            var cache = getCache();
            if ((cache == null) || !cache.IsInited) return McpToolResult.Error("Game file cache isn't loaded yet");
            var name = a.GetString("name").ToLowerInvariant();
            if (name.EndsWith(".ytd")) name = name.Substring(0, name.Length - 4);
            JenkIndex.Ensure(name);
            uint hash = JenkHash.GenHash(name);
            var hops = new List<object>();
            var seen = new HashSet<uint>();
            for (int i = 0; (i < 64) && (hash != 0) && seen.Add(hash); i++)
            {
                var ytd = WaitYtd(cache, hash, 4000);
                uint parent = cache.TryGetParentYtdHash(hash);
                string file = null;
                if (ytd != null) file = (ytd.FilePath ?? ytd.RpfFileEntry?.Path);
                hops.Add(new Dictionary<string, object> {
                    { "txd", Hs(hash) },
                    { "exists", ytd != null },
                    { "loaded", ytd?.Loaded ?? false },
                    { "textures", ytd?.TextureDict?.Textures?.data_items?.Length ?? 0 },
                    { "file", file },
                    { "parent", Hs(parent) },
                    { "parentFrom", parent == 0 ? "" : (cache.IsProjectTxdRelationship(hash) ? "project gtxd.meta" : "vanilla gtxd") },
                });
                hash = parent;
            }
            return McpToolResult.FromJson(new Dictionary<string, object> {
                { "txd", name }, { "projectRelationships", cache.ProjectTxdRelationshipCount }, { "chain", hops } });
        }

        private static McpToolResult ResolveTextures(McpArgs a, Func<GameFileCache> getCache)
        {
            var cache = getCache();
            if ((cache == null) || !cache.IsInited) return McpToolResult.Error("Game file cache isn't loaded yet");
            var path = RequirePath(a);
            var ydr = LoadFile<YdrFile>(path);
            var d = ydr.Drawable;
            if (d == null) return McpToolResult.Error("The ydr has no drawable");
            var txd = (a.GetString("txd") ?? Path.GetFileNameWithoutExtension(path)).ToLowerInvariant();
            if (txd.EndsWith(".ytd")) txd = txd.Substring(0, txd.Length - 4);
            JenkIndex.Ensure(txd);

            //the txd hierarchy, as the renderer builds it
            var chain = new List<uint>();
            var seen = new HashSet<uint>();
            uint h = JenkHash.GenHash(txd);
            while ((h != 0) && seen.Add(h) && (chain.Count < 64)) { chain.Add(h); h = cache.TryGetParentYtdHash(h); }
            var ytds = new List<YtdFile>();
            foreach (var ch in chain) ytds.Add(WaitYtd(cache, ch, 4000));

            var rows = new List<object>();
            var missing = new List<string>();
            var done = new HashSet<string>();
            foreach (var kv in ShaderTextures(d))
            {
                var tb = kv.Value;
                if (!done.Add(tb.Name ?? "")) continue;
                string where = null;
                if (tb is Texture) where = "embedded in the ydr";
                uint th = tb.NameHash != 0 ? tb.NameHash : JenkHash.GenHash((tb.Name ?? "").ToLowerInvariant());
                if (where == null)
                {
                    for (int i = 0; i < ytds.Count; i++)
                    {
                        if ((ytds[i] != null) && ytds[i].Loaded && (ytds[i].TextureDict?.Lookup(th) != null))
                        {
                            where = Hs(chain[i]) + (i == 0 ? "" : " (parent #" + i + ")");
                            break;
                        }
                    }
                }
                if (where == null)
                {
                    var embedded = d.ShaderGroup?.TextureDictionary?.Lookup(th);
                    if (embedded != null) where = "embedded dictionary";
                }
                if (where == null)
                {
                    var gytd = cache.TryGetTextureDictForTexture(th);
                    if (gytd != null) where = "global lookup: " + Hs(gytd.Key.Hash);
                }
                if (where == null) { where = "MISSING"; missing.Add(tb.Name); }
                rows.Add(new Dictionary<string, object> { { "param", kv.Key }, { "texture", tb.Name }, { "foundIn", where } });
            }

            var chainInfo = new List<object>();
            for (int i = 0; i < chain.Count; i++)
            {
                chainInfo.Add(Hs(chain[i]) + (ytds[i] == null ? " (no ytd found)" : (ytds[i].Loaded ? "" : " (not loaded)")));
            }
            return McpToolResult.FromJson(new Dictionary<string, object> {
                { "model", Path.GetFileName(path) }, { "txd", txd }, { "txdChain", chainInfo },
                { "missingCount", missing.Count }, { "missing", missing }, { "textures", rows } });
        }
    }
}
