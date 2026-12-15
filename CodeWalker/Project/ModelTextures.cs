using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeWalker.Project
{
    public class ModelTexture
    {
        public string Name;
        public string Param;     //shader parameter(s) that use it
        public Texture Tex;      //null when missing
        public string Group;     //where it was found: "Embedded in the model", "name.ytd", "name.ytd (parent)", "Global lookup: ...", "MISSING"
        public bool Missing;
        public string Shader;    //the first shader that uses it
        public bool AlphaShader; //that shader blends or cuts out by alpha (decal / cutout / alpha in its name)
    }

    /// <summary>Which textures a model's shaders ask for, and where each of them is found (the model, its txd, the txd's parents, the global lookup)</summary>
    public static class ModelTextureResolver
    {
        public static string HashName(uint h)
        {
            var s = JenkIndex.TryGetString(h);
            return string.IsNullOrEmpty(s) ? "hash_" + h.ToString("X8") : s;
        }

        //loaded by the cache's loader thread, or read straight from a file by the project
        public static bool Ready(GameFile f)
        {
            if (f.Loaded) return true;
            if ((f as YtdFile)?.TextureDict != null) return true;
            if ((f as YdrFile)?.Drawable != null) return true;
            if ((f as YftFile)?.Fragment != null) return true;
            if ((f as YddFile)?.DrawableDict != null) return true;
            return false;
        }

        public static List<DrawableBase> GetDrawables(GameFile model)
        {
            var drawables = new List<DrawableBase>();
            var ydr = model as YdrFile;
            var yft = model as YftFile;
            var ydd = model as YddFile;
            if (ydr?.Drawable != null) drawables.Add(ydr.Drawable);
            if (yft?.Fragment?.Drawable != null) drawables.Add(yft.Fragment.Drawable);
            if (yft?.Fragment?.DrawableCloth != null) drawables.Add(yft.Fragment.DrawableCloth);
            if (ydd?.Drawables != null) drawables.AddRange(ydd.Drawables.Where(d => d != null));
            else if ((ydd != null) && (ydd.Dict != null)) drawables.AddRange(ydd.Dict.Values.Where(d => d != null));
            return drawables;
        }

        /// <summary>The txd and the chain of its parents (project gtxd.meta first, then the game's)</summary>
        public static List<uint> GetTxdChain(uint txdHash, GameFileCache cache)
        {
            var chain = new List<uint>();
            var seen = new HashSet<uint>();
            for (uint h = txdHash; (h != 0) && seen.Add(h) && (chain.Count < 32); h = cache.TryGetParentYtdHash(h)) chain.Add(h);
            return chain;
        }

        /// <summary>The textures the (loaded) model needs, resolved against the loaded ytds of its txd chain (null entries: no such ytd)</summary>
        public static List<ModelTexture> Resolve(GameFile model, List<uint> chain, List<YtdFile> ytds, GameFileCache cache)
        {
            var res = new List<ModelTexture>();
            var byName = new Dictionary<string, ModelTexture>();
            foreach (var d in GetDrawables(model))
            {
                var shaders = d.ShaderGroup?.Shaders?.data_items;
                if (shaders == null) continue;
                foreach (var sh in shaders)
                {
                    var ps = sh?.ParametersList?.Parameters;
                    if (ps == null) continue;
                    var hs = sh.ParametersList.Hashes;
                    for (int i = 0; i < ps.Length; i++)
                    {
                        var tb = ps[i]?.Data as TextureBase;
                        if (tb == null) continue;
                        string tname = tb.Name ?? "";
                        string param = ((hs != null) && (i < hs.Length)) ? HashName((uint)hs[i]) : "param" + i;
                        ModelTexture e;
                        if (byName.TryGetValue(tname, out e))
                        {
                            if (!e.Param.Contains(param)) e.Param += ", " + param;
                            continue;
                        }
                        string shname = sh.Name.ToString() ?? "";
                        e = new ModelTexture { Name = tname, Param = param, Shader = shname };
                        e.AlphaShader = (shname.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0) || (shname.IndexOf("cutout", StringComparison.OrdinalIgnoreCase) >= 0) || (shname.IndexOf("alpha", StringComparison.OrdinalIgnoreCase) >= 0);
                        byName[tname] = e;
                        Find(e, tb, d, chain, ytds, cache);
                        res.Add(e);
                    }
                }
            }
            return res;
        }

        private static void Find(ModelTexture e, TextureBase tb, DrawableBase d, List<uint> chain, List<YtdFile> ytds, GameFileCache cache)
        {
            var embeddedHere = tb as Texture;
            if (embeddedHere != null)
            {
                e.Tex = embeddedHere;
                e.Group = "Embedded in the model";
                return;
            }
            uint th = (tb.NameHash != 0) ? tb.NameHash : JenkHash.GenHash((tb.Name ?? "").ToLowerInvariant());
            for (int i = 0; i < ytds.Count; i++)
            {
                var t = ytds[i]?.TextureDict?.Lookup(th);
                if (t == null) continue;
                e.Tex = t;
                e.Group = HashName(chain[i]) + ".ytd" + ((i == 0) ? "" : " (parent)");
                return;
            }
            var embedded = d.ShaderGroup?.TextureDictionary?.Lookup(th);
            if (embedded != null)
            {
                e.Tex = embedded;
                e.Group = "Embedded in the model";
                return;
            }
            var gytd = cache.TryGetTextureDictForTexture(th);
            var gt = gytd?.TextureDict?.Lookup(th);
            if (gt != null)
            {
                e.Tex = gt;
                e.Group = "Global lookup: " + HashName(gytd.RpfFileEntry?.ShortNameHash ?? 0) + ".ytd";
                return;
            }
            e.Missing = true;
            e.Group = "MISSING";
        }
    }
}
