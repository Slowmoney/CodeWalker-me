using CodeWalker.GameFiles;
using CodeWalker.Utils;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeWalker.ParticleViewer
{
    public enum PtfxLevel
    {
        Crash = 0,      //the game crashes
        Invisible = 1,  //the effect starts but nothing is drawn
        Warn = 2,       //does not work the way it was meant to
        Info = 3,       //unusual, vanilla hardly ever does it
    }

    /// <summary>One finding of the particle file checks: where it is, what it does in the game, and (sometimes) how to fix it.</summary>
    public class PtfxProblem
    {
        public PtfxLevel Level;
        public int Check;                 //number of the check in the specification (1..11)
        public string Dictionary;         //name of the ypt (the name given to REQUEST_NAMED_PTFX_ASSET)
        public string Effect;             //effect(s) that use the rule, for display
        public readonly HashSet<string> Effects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string Event;              //event of the effect, for display
        public string Rule;               //rule (particle / emitter) the problem is in
        public string Field;              //field of the rule
        public string Text;
        public string Vanilla;            //what the vanilla files do
        public object Target;             //what to select in the tree when the problem is opened
        public string FixText;            //what the fix does (null: no fix)
        public Func<string> Fix;          //applies the fix, returns a short result text

        public string LevelName
        {
            get
            {
                switch (Level)
                {
                    case PtfxLevel.Crash: return "CRASH";
                    case PtfxLevel.Invisible: return "INVISIBLE";
                    case PtfxLevel.Warn: return "WARN";
                    default: return "INFO";
                }
            }
        }
        public bool CanFix { get { return Fix != null; } }
    }

    /// <summary>The frame grids of the textures: the game takes them from common/data/effects/ptxclipregions.dat by texture name, not from the ypt.</summary>
    public class PtfxClipRegions
    {
        public struct Grid { public int Cols, Rows; public int Frames { get { return Cols * Rows; } } }

        public readonly Dictionary<string, Grid> Grids = new Dictionary<string, Grid>(StringComparer.OrdinalIgnoreCase);
        public string Source;

        public bool TryGet(string textureName, out Grid g)
        {
            g = default(Grid);
            return !string.IsNullOrEmpty(textureName) && Grids.TryGetValue(textureName, out g);
        }

        /// <summary>Lines are "name cols rows" followed by the frame rectangles.</summary>
        public static PtfxClipRegions Parse(string text, string source)
        {
            var res = new PtfxClipRegions { Source = source };
            if (text == null) return res;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if ((line.Length == 0) || line.StartsWith("#") || line.StartsWith("//")) continue;
                var t = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length < 3) continue;
                int c, r;
                if (!int.TryParse(t[1], out c) || !int.TryParse(t[2], out r) || (c < 1) || (r < 1)) continue;
                res.Grids[t[0]] = new Grid { Cols = c, Rows = r };
            }
            return res;
        }

        public static PtfxClipRegions LoadFile(string path)
        {
            return Parse(File.ReadAllText(path), path);
        }

        /// <summary>Reads the file out of common.rpf of the game folder (needs the game keys: they are loaded when they aren't yet). Null when it can't be read.</summary>
        public static PtfxClipRegions LoadFromGame(out string error)
        {
            error = null;
            try
            {
                var folder = GTAFolder.CurrentGTAFolder;
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) { error = "The game folder isn't set."; return null; }
                if (GTA5Keys.PC_AES_KEY == null)
                {
                    GTA5Keys.LoadFromPath(folder, GTAFolder.IsGen9, CodeWalker.Properties.Settings.Default.Key);
                }
                var rpfPath = Path.Combine(folder, "common.rpf");
                if (!File.Exists(rpfPath)) { error = "common.rpf not found in the game folder."; return null; }
                var rpf = new RpfFile(rpfPath, "common.rpf");
                rpf.ScanStructure(s => { }, e => { });
                if (rpf.AllEntries == null) { error = "common.rpf couldn't be read."; return null; }
                foreach (var e in rpf.AllEntries)
                {
                    var fe = e as RpfFileEntry;
                    if ((fe == null) || (fe.Path == null)) continue;
                    if (fe.Path.EndsWith("effects\\ptxclipregions.dat", StringComparison.OrdinalIgnoreCase))
                    {
                        var data = rpf.ExtractFile(fe);
                        if (data == null) continue;
                        return Parse(Encoding.UTF8.GetString(data), "common.rpf\\" + fe.Path);
                    }
                }
                error = "ptxclipregions.dat not found in common.rpf.";
                return null;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }
    }

    /// <summary>
    /// Finds the things in a particle file (.ypt) that make an effect crash the game, stay invisible, or work differently than meant.
    /// Every finding says where it is (effect, event, rule, field) and what it does in the game.
    /// </summary>
    public static class PtfxDiagnostics
    {
        public const int MaxEventsPerEffect = 7; //the vanilla maximum (core.ypt)

        // ptfx_sprite: the 21 shader variables every particle rule of this shader carries
        private struct StdVar { public string Name; public uint Id; public ParticleShaderVarType Type; public StdVar(string n, uint i, ParticleShaderVarType t) { Name = n; Id = i; Type = t; } }
        private static readonly StdVar[] SpriteVars =
        {
            new StdVar("wraplightingterm", 32, ParticleShaderVarType.Vector2), new StdVar("softness", 31, ParticleShaderVarType.Keyframe),
            new StdVar("superalpha", 23, ParticleShaderVarType.Keyframe), new StdVar("directionalmult", 22, ParticleShaderVarType.Vector2),
            new StdVar("ambientmult", 21, ParticleShaderVarType.Vector2), new StdVar("shadowamount", 20, ParticleShaderVarType.Keyframe),
            new StdVar("extralightmult", 19, ParticleShaderVarType.Vector2), new StdVar("camerabias", 18, ParticleShaderVarType.Vector2),
            new StdVar("camerashrink", 17, ParticleShaderVarType.Keyframe), new StdVar("normalarc", 16, ParticleShaderVarType.Keyframe),
            new StdVar("dirnormalbias", 15, ParticleShaderVarType.Keyframe), new StdVar("softnesscurve", 14, ParticleShaderVarType.Vector2),
            new StdVar("softnessshadowmult", 13, ParticleShaderVarType.Vector2), new StdVar("softnessshadowoffset", 12, ParticleShaderVarType.Vector2),
            new StdVar("normalmapmult", 11, ParticleShaderVarType.Vector2), new StdVar("alphacutoffminmax", 10, ParticleShaderVarType.Vector4),
            new StdVar("rg_blendstartdistance", 9, ParticleShaderVarType.Vector2), new StdVar("rg_blendenddistance", 8, ParticleShaderVarType.Vector2),
            new StdVar("refractionmap", 7, ParticleShaderVarType.Texture), new StdVar("normalspecmap", 6, ParticleShaderVarType.Texture),
            new StdVar("diffusetex2", 4, ParticleShaderVarType.Texture),
        };

        private const string VanillaSuperalpha = "Vanilla (1683 rules): 1 in 370, empty in 244, a ramp from 0 (0 -> 1 ...) in about 90, a single 0 in a handful.";
        private const string VanillaExternal = "Vanilla: diffusetex2 always has ExternalReference = 0 (1560 of 1560).";
        private const string VanillaEvents = "Vanilla core.ypt: 7 events at most.";

        private static string S(string_r s) { return (s != null) ? (s.Value ?? "") : ""; }
        private static string N(string s) { return string.IsNullOrEmpty(s) ? "(none)" : s; }
        private static uint H(string s) { return JenkHash.GenHash((s ?? "").ToLowerInvariant()); }
        //the identity of a rule: its name when it has one (the stored hash isn't always filled in), else the stored hash
        private static uint Key(string_r name, MetaHash stored) { var n = S(name); return (n.Length > 0) ? H(n) : stored.Hash; }

        private class Use
        {
            public readonly List<string> Effects = new List<string>();
            public int FirstEvent = -1;
            public ParticleEffectRule FirstEffect;
        }

        // ---------------------------------------------------------------- keyframe helpers

        private static ParticleKeyframePropValue[] Keys(ParticleKeyframeProp p)
        {
            var v = p?.Values?.data_items;
            return (v == null) ? new ParticleKeyframePropValue[0] : v.Where(x => x != null).ToArray();
        }
        private static bool AllZero(ParticleKeyframeProp p, params Func<Vector4, float>[] comps)
        {
            var k = Keys(p);
            if (k.Length == 0) return false;
            foreach (var key in k) foreach (var c in comps) if (Math.Abs(c(key.KeyframeValue)) > 1e-6f) return false;
            return true;
        }
        private static bool AllZeroAlpha(params ParticleKeyframeProp[] props)
        {
            int n = 0;
            foreach (var p in props)
            {
                foreach (var key in Keys(p)) { n++; if (Math.Abs(key.KeyframeValue.W) > 1e-6f) return false; }
            }
            return n > 0;
        }
        private static bool AllZeroComp(Func<Vector4, float> comp, params ParticleKeyframeProp[] props)
        {
            int n = 0;
            foreach (var p in props)
            {
                foreach (var key in Keys(p)) { n++; if (Math.Abs(comp(key.KeyframeValue)) > 1e-6f) return false; }
            }
            return n > 0;
        }

        private static uint VarId(ParticleShaderVar v)
        {
            if (v is ParticleShaderVarKeyframe) return ((ParticleShaderVarKeyframe)v).ShaderVarID;
            if (v is ParticleShaderVarTexture) return ((ParticleShaderVarTexture)v).ShaderVarID;
            if (v is ParticleShaderVarVector) return ((ParticleShaderVarVector)v).ShaderVarID;
            return 0;
        }
        private static string VarName(ParticleShaderVar v)
        {
            var s = v.Name.ToString();
            return string.IsNullOrEmpty(s) ? ("0x" + v.Name.Hash.ToString("X8")) : s;
        }

        // ---------------------------------------------------------------- the checks

        /// <summary>Checks one ypt. The clip regions (optional) allow check 9.</summary>
        public static List<PtfxProblem> Check(YptFile ypt, string dictName, PtfxClipRegions clips)
        {
            var res = new List<PtfxProblem>();
            var pl = ypt?.PtfxList;
            if (pl == null) return res;
            dictName = dictName ?? S(pl.Name);

            var effects = (pl.EffectRuleDictionary?.EffectRules?.data_items ?? new ParticleEffectRule[0]).Where(x => x != null).ToArray();
            var emitters = (pl.EmitterRuleDictionary?.EmitterRules?.data_items ?? new ParticleEmitterRule[0]).Where(x => x != null).ToArray();
            var rules = (pl.ParticleRuleDictionary?.ParticleRules?.data_items ?? new ParticleRule[0]).Where(x => x != null).ToArray();

            Action<PtfxProblem> add = p => { p.Dictionary = dictName; res.Add(p); };

            // lookups by name, to resolve a reference that the loader left unresolved
            var emitterByHash = new Dictionary<uint, ParticleEmitterRule>();
            foreach (var e in emitters) emitterByHash[Key(e.Name, e.NameHash)] = e;
            var ruleByHash = new Dictionary<uint, ParticleRule>();
            foreach (var r in rules) ruleByHash[Key(r.Name, r.NameHash)] = r;
            var effectByHash = new Dictionary<uint, ParticleEffectRule>();
            foreach (var e in effects) effectByHash[Key(e.Name, e.NameHash)] = e;

            var dictTextures = new Dictionary<uint, Texture>();
            var tx = pl.TextureDictionary?.Textures?.data_items;
            if (tx != null) foreach (var t in tx) if (t != null) dictTextures[t.NameHash] = t;

            // ---- 5: two rules with one name in one dictionary
            CheckDuplicates(effects.Select(e => Tuple.Create(S(e.Name), Key(e.Name, e.NameHash), (object)e)), "effect", add);
            CheckDuplicates(emitters.Select(e => Tuple.Create(S(e.Name), Key(e.Name, e.NameHash), (object)e)), "emitter rule", add);
            CheckDuplicates(rules.Select(e => Tuple.Create(S(e.Name), Key(e.Name, e.NameHash), (object)e)), "particle rule", add);

            // ---- walk the effects: 1, references (5), and who uses which rule
            var emitterUse = new Dictionary<ParticleEmitterRule, Use>();
            var ruleUse = new Dictionary<ParticleRule, Use>();
            var pairs = new List<Tuple<ParticleEffectRule, int, ParticleEventEmitter, ParticleEmitterRule, ParticleRule>>();

            foreach (var eff in effects)
            {
                string en = S(eff.Name);
                int count = eff.EventEmittersCount;
                if (count > MaxEventsPerEffect)
                {
                    var p = new PtfxProblem
                    {
                        Level = PtfxLevel.Crash, Check = 1, Effect = en, Target = eff, Field = "EventEmitters",
                        Text = "Effect " + en + ": " + count + " events, the maximum is " + MaxEventsPerEffect + " - split it into several effects. The game crashes (access violation) while updating it.",
                        Vanilla = VanillaEvents,
                    };
                    p.Effects.Add(en);
                    add(p);
                }
                var evs = eff.EventEmitters?.data_items;
                for (int i = 0; (evs != null) && (i < count) && (i < evs.Length); i++)
                {
                    var ev = evs[i];
                    if (ev == null) continue;
                    string evText = "Event " + i;
                    var er = ev.EmitterRule;
                    if ((er == null) && !emitterByHash.TryGetValue(H(S(ev.EmitterRuleName)), out er)) er = null;
                    var pr = ev.ParticleRule;
                    if ((pr == null) && !ruleByHash.TryGetValue(H(S(ev.ParticleRuleName)), out pr)) pr = null;

                    if (er == null)
                    {
                        var p = new PtfxProblem
                        {
                            Level = PtfxLevel.Invisible, Check = 5, Effect = en, Event = evText, Target = ev, Field = "EmitterRule", Rule = N(S(ev.EmitterRuleName)),
                            Text = "The emitter rule \"" + S(ev.EmitterRuleName) + "\" isn't in the emitter dictionary of this ypt. The event emits nothing (the game may crash).",
                        };
                        p.Effects.Add(en);
                        add(p);
                    }
                    else
                    {
                        Use u; if (!emitterUse.TryGetValue(er, out u)) emitterUse[er] = u = new Use { FirstEvent = i, FirstEffect = eff };
                        if (!u.Effects.Contains(en)) u.Effects.Add(en);
                    }
                    if (pr == null)
                    {
                        var p = new PtfxProblem
                        {
                            Level = PtfxLevel.Invisible, Check = 5, Effect = en, Event = evText, Target = ev, Field = "ParticleRule", Rule = N(S(ev.ParticleRuleName)),
                            Text = "The particle rule \"" + S(ev.ParticleRuleName) + "\" isn't in the particle dictionary of this ypt. Nothing is drawn for this event (the game may crash).",
                        };
                        p.Effects.Add(en);
                        add(p);
                    }
                    else
                    {
                        Use u; if (!ruleUse.TryGetValue(pr, out u)) ruleUse[pr] = u = new Use { FirstEvent = i, FirstEffect = eff };
                        if (!u.Effects.Contains(en)) u.Effects.Add(en);
                    }
                    pairs.Add(Tuple.Create(eff, i, ev, er, pr));
                }
            }

            // ---- 5: effects spawned by particles
            foreach (var r in rules)
            {
                foreach (var spf in new[] { Tuple.Create("EffectSpawnerAtRatio", r.EffectSpawnerAtRatio), Tuple.Create("EffectSpawnerOnCollision", r.EffectSpawnerOnCollision) })
                {
                    var sp = spf.Item2;
                    if (sp == null) continue;
                    var nm = S(sp.EffectRuleName);
                    if (string.IsNullOrEmpty(nm) && (sp.EffectRule == null)) continue; //nothing to spawn: zeros there are normal
                    if ((sp.EffectRule != null) || effectByHash.ContainsKey(H(nm))) continue;
                    Use u; ruleUse.TryGetValue(r, out u);
                    var p = new PtfxProblem
                    {
                        Level = PtfxLevel.Invisible, Check = 5, Target = r, Rule = S(r.Name), Field = spf.Item1 + ".EffectRule",
                        Text = "The particle spawns the effect \"" + nm + "\" which isn't in the effect dictionary of this ypt. The spawned effect is missing (the game may crash).",
                    };
                    UseInto(p, u);
                    add(p);
                }
            }

            // ---- 5: rules nobody refers to
            foreach (var e in emitters)
            {
                if (emitterUse.ContainsKey(e)) continue;
                add(new PtfxProblem { Level = PtfxLevel.Warn, Check = 5, Target = e, Rule = S(e.Name), Text = "Emitter rule " + S(e.Name) + " isn't used by any event of any effect." });
            }
            foreach (var r in rules)
            {
                if (ruleUse.ContainsKey(r)) continue;
                add(new PtfxProblem { Level = PtfxLevel.Warn, Check = 5, Target = r, Rule = S(r.Name), Text = "Particle rule " + S(r.Name) + " isn't used by any event of any effect." });
            }

            // ---- emitters: 6 (spawn rate, life)
            foreach (var kv in emitterUse)
            {
                var er = kv.Key;
                string rn = S(er.Name);
                var rate = ParticleSimulation.EmitterProp(er, "spawnRateOverTime");
                var dist = ParticleSimulation.EmitterProp(er, "spawnRateOverDist");
                if (AllZero(rate, v => v.X, v => v.Y) && (!Kf.Has(dist) || AllZero(dist, v => v.X, v => v.Y)))
                {
                    var p = Make(PtfxLevel.Invisible, 6, kv.Value, er, rn, "m_spawnRateOverTimeKFP",
                        "The spawn rate over time is 0 in every key (and the rate over distance is empty or 0): the emitter never creates a particle.");
                    add(p);
                }
                var life = ParticleSimulation.EmitterProp(er, "particleLife");
                if (AllZero(life, v => v.X, v => v.Y))
                {
                    add(Make(PtfxLevel.Invisible, 6, kv.Value, er, rn, "m_particleLifeKFP", "The particle life is 0 in every key: particles die the moment they are born."));
                }
            }

            // ---- particle rules: 2, 3, 4, 6, 7, 8, 9
            foreach (var r in rules)
            {
                ruleUse.TryGetValue(r, out Use use);
                string rn = S(r.Name);
                var vars = (r.ShaderVars?.data_items ?? new ParticleShaderVar[0]).Where(v => v != null).ToArray();
                var behs = (r.AllBehaviours?.data_items ?? new ParticleBehaviour[0]).Where(b => b != null).ToArray();

                // 2: superalpha
                foreach (var v in vars.OfType<ParticleShaderVarKeyframe>())
                {
                    if ((v.ShaderVarID != 23) && (v.Name.Hash != H("superalpha"))) continue;
                    var items = (v.Items?.data_items ?? new ParticleShaderVarKeyframeItem[0]).Where(x => x != null).ToArray();
                    if ((items.Length == 0) || items.Any(x => Math.Abs(x.Unknown_10h) > 1e-6f)) continue;
                    var p = Make(PtfxLevel.Invisible, 2, use, r, rn, "superalpha (ShaderVarID 23)",
                        "superalpha is 0 in every key: the particles are completely transparent, the effect \"works\" but there is nothing to see.");
                    p.Vanilla = VanillaSuperalpha;
                    p.FixText = "Set superalpha to 1";
                    var cap = items;
                    p.Fix = () => { foreach (var x in cap) x.Unknown_10h = 1.0f; return "superalpha of " + rn + " set to 1"; };
                    add(p);
                }

                // 3 and 4: textures
                foreach (var tv in vars.OfType<ParticleShaderVarTexture>())
                {
                    var tn = S(tv.TextureName);
                    if (string.IsNullOrEmpty(tn)) continue;
                    bool inDict = dictTextures.ContainsKey(H(tn)) || dictTextures.ContainsKey(tv.TextureNameHash.Hash);
                    string vn = VarName(tv);
                    if ((tv.ExternalReference != 0) && inDict)
                    {
                        var p = Make(PtfxLevel.Invisible, 3, use, r, rn, vn + ".ExternalReference",
                            "The texture " + tn + " is marked external, but it is in this ypt's own texture dictionary. The game looks for it in an external dictionary, doesn't find it and draws the particle without a texture (invisible).");
                        p.Target = tv;
                        p.Vanilla = VanillaExternal;
                        p.FixText = "Set ExternalReference to 0";
                        var cap = tv;
                        p.Fix = () => { cap.ExternalReference = 0; return vn + " of " + rn + ": ExternalReference = 0"; };
                        add(p);
                    }
                    else if ((tv.ExternalReference == 0) && !inDict)
                    {
                        var p = Make(PtfxLevel.Invisible, 4, use, r, rn, vn + ".TextureName",
                            "The texture " + tn + " isn't in this ypt's texture dictionary and isn't marked external: the particle is drawn without a texture.");
                        p.Target = tv;
                        add(p);
                    }
                }

                // 6: invisible by its own parameters
                var colour = behs.OfType<ParticleBehaviourColour>().FirstOrDefault();
                if ((colour != null) && (r.IsRefract == 0) && AllZeroAlpha(colour.RGBAMinKFP, colour.RGBAMaxKFP)) //refraction (heat haze) rules are driven by other values: not judged by colour alpha
                {
                    var p = Make(PtfxLevel.Invisible, 6, use, r, rn, "Colour: m_rgbaMinKFP / m_rgbaMaxKFP", "The alpha is 0 in every key of the colour: nothing is visible.");
                    p.Target = colour;
                    add(p);
                }
                var sprite = behs.OfType<ParticleBehaviourSprite>().FirstOrDefault();
                if ((r.DrawType == 0) && (sprite == null))
                {
                    add(Make(PtfxLevel.Invisible, 6, use, r, rn, "AllBehaviours", "The rule draws sprites but has no Sprite behaviour: nothing is drawn."));
                }
                if ((sprite != null) && (sprite.DisableDraw != 0))
                {
                    var p = Make(PtfxLevel.Invisible, 6, use, r, rn, "Sprite.DisableDraw", "DisableDraw = 1: the particles are simulated but never drawn.");
                    p.Target = sprite;
                    add(p);
                }

                // 7: technique name against the flags
                CheckTechnique(r, rn, use, add);

                // 8: the set of shader variables
                CheckShaderVars(r, rn, use, vars, add);

                // 9: frame animation and the clip regions
                CheckFrames(r, rn, use, vars, behs, clips, dictTextures, add);
            }

            // ---- 6: size, looked at together with the emitter that feeds the rule
            var sizeDone = new HashSet<string>();
            foreach (var pr in pairs)
            {
                var er = pr.Item4; var rule = pr.Item5;
                if ((er == null) || (rule == null)) continue;
                var size = (rule.AllBehaviours?.data_items ?? new ParticleBehaviour[0]).OfType<ParticleBehaviourSize>().FirstOrDefault();
                if (size == null) continue;
                bool w0 = AllZeroComp(v => v.X, size.WhdMinKFP, size.WhdMaxKFP);
                bool h0 = AllZeroComp(v => v.Y, size.WhdMinKFP, size.WhdMaxKFP);
                if (!w0 && !h0) continue;
                var scalar = ParticleSimulation.EmitterProp(er, "sizeScalar");
                if (Kf.Has(scalar) && !AllZero(scalar, v => v.X, v => v.Y)) continue;
                var key = (S(rule.Name) + "|" + S(er.Name));
                if (!sizeDone.Add(key)) continue;
                ruleUse.TryGetValue(rule, out Use use);
                var p = Make(PtfxLevel.Invisible, 6, use, rule, S(rule.Name), "Size: m_whdMinKFP / m_whdMaxKFP",
                    "The " + (w0 && h0 ? "width and height are" : (w0 ? "width is" : "height is")) + " 0 in every key and the emitter " + S(er.Name) + " has no size scalar to change that: the particles have no area.");
                p.Target = size;
                add(p);
            }

            // ---- 11: where to look when the effect isn't visible
            if (res.Any(p => (p.Level == PtfxLevel.Crash) || (p.Level == PtfxLevel.Invisible)))
            {
                add(new PtfxProblem
                {
                    Level = PtfxLevel.Info, Check = 11, Target = pl,
                    Text = "The name for REQUEST_NAMED_PTFX_ASSET is \"" + dictName + "\" (the file name without .ypt). The game unloads the dictionary as soon as nothing refers to it: if the effect is missing although none of the problems above apply, check that the asset is still requested.",
                });
            }

            return res.OrderBy(p => (int)p.Level).ThenBy(p => p.Check).ThenBy(p => p.Effect ?? "").ThenBy(p => p.Rule ?? "").ToList();
        }

        /// <summary>Checks several ypts: every one of them, plus effect names that occur in more than one of them.</summary>
        public static List<PtfxProblem> CheckFolder(IEnumerable<KeyValuePair<string, YptFile>> files, PtfxClipRegions clips)
        {
            var res = new List<PtfxProblem>();
            var seen = new Dictionary<uint, List<string>>();
            var names = new Dictionary<uint, string>();
            foreach (var f in files)
            {
                res.AddRange(Check(f.Value, f.Key, clips));
                var effs = f.Value?.PtfxList?.EffectRuleDictionary?.EffectRules?.data_items;
                if (effs == null) continue;
                foreach (var e in effs)
                {
                    if (e == null) continue;
                    var h = Key(e.Name, e.NameHash);
                    List<string> l; if (!seen.TryGetValue(h, out l)) seen[h] = l = new List<string>();
                    if (!l.Contains(f.Key)) l.Add(f.Key);
                    names[h] = S(e.Name);
                }
            }
            foreach (var kv in seen)
            {
                if (kv.Value.Count < 2) continue;
                var p = new PtfxProblem
                {
                    Level = PtfxLevel.Warn, Check = 5, Dictionary = string.Join(", ", kv.Value), Effect = names[kv.Key],
                    Text = "The effect " + names[kv.Key] + " exists in " + kv.Value.Count + " ypts of this resource (" + string.Join(", ", kv.Value) + "). When it is started by its name it isn't clear which one runs.",
                };
                p.Effects.Add(names[kv.Key]);
                res.Add(p);
            }
            return res.OrderBy(p => (int)p.Level).ThenBy(p => p.Dictionary ?? "").ThenBy(p => p.Check).ToList();
        }

        /// <summary>Check 10, for the text of a .ypt.xml: RandomIndex is one byte, a bigger value is silently cut when the file is built.</summary>
        public static List<PtfxProblem> CheckXmlText(string xml, string dictName)
        {
            var res = new List<PtfxProblem>();
            if (string.IsNullOrEmpty(xml)) return res;
            var rx = new Regex("<RandomIndex\\s+value=\"(-?\\d+)\"", RegexOptions.IgnoreCase);
            foreach (Match m in rx.Matches(xml))
            {
                long v;
                if (!long.TryParse(m.Groups[1].Value, out v)) continue;
                if ((v >= 0) && (v <= 255)) continue;
                int line = 1;
                for (int i = 0; i < m.Index; i++) if (xml[i] == '\n') line++;
                res.Add(new PtfxProblem
                {
                    Level = PtfxLevel.Warn, Check = 10, Dictionary = dictName, Field = "RandomIndex = " + v,
                    Text = "Line " + line + ": RandomIndex " + v + " doesn't fit a byte (0..255). When the ypt is built it is cut to " + (v & 255) + ".",
                });
            }
            return res;
        }

        // ---------------------------------------------------------------- parts

        private static void UseInto(PtfxProblem p, Use u)
        {
            if (u == null) return;
            foreach (var e in u.Effects) p.Effects.Add(e);
            p.Effect = (u.Effects.Count == 0) ? null : (u.Effects[0] + ((u.Effects.Count > 1) ? " (+" + (u.Effects.Count - 1) + ")" : ""));
            p.Event = (u.FirstEvent >= 0) ? ("Event " + u.FirstEvent) : null;
        }

        private static PtfxProblem Make(PtfxLevel level, int check, Use use, object target, string rule, string field, string text)
        {
            var p = new PtfxProblem { Level = level, Check = check, Target = target, Rule = rule, Field = field, Text = text };
            UseInto(p, use);
            return p;
        }

        private static void CheckDuplicates(IEnumerable<Tuple<string, uint, object>> items, string kind, Action<PtfxProblem> add)
        {
            foreach (var g in items.GroupBy(i => i.Item2).Where(g => g.Count() > 1))
            {
                var first = g.First();
                add(new PtfxProblem
                {
                    Level = PtfxLevel.Warn, Check = 5, Target = first.Item3, Rule = first.Item1,
                    Text = g.Count() + " " + kind + "s are called " + first.Item1 + " in this dictionary: a lookup by name finds only one of them.",
                });
            }
        }

        private static void CheckTechnique(ParticleRule r, string rn, Use use, Action<PtfxProblem> add)
        {
            string expected;
            if (r.ProjectionMode != 0)
            {
                expected = "RGBA_proj";
            }
            else
            {
                string b;
                switch (r.DiffuseMode)
                {
                    case 0: b = "RGBA"; break;
                    case 4: b = "RGB"; break;
                    case 5: b = "RG_Blend"; break;
                    default: b = null; break;
                }
                if (b == null) return; //a mode this check doesn't know
                expected = b + (r.IsLit != 0 ? "_lit" : "") + (r.IsSoft != 0 ? "_soft" : "") + (r.IsScreenSpace != 0 ? "_screen" : "")
                    + (r.IsRefract != 0 ? "_refract" : "") + (r.IsNormalSpec != 0 ? "_normalspec" : "");
            }
            var actual = S(r.ShaderTechnique);
            if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return;
            var p = Make(PtfxLevel.Warn, 7, use, r, rn, "ShaderTechnique",
                "The technique is \"" + actual + "\" but the flags (DiffuseMode " + r.DiffuseMode + ", lit " + r.IsLit + ", soft " + r.IsSoft + ", screen " + r.IsScreenSpace
                + ", refract " + r.IsRefract + ", normalspec " + r.IsNormalSpec + ", projection " + r.ProjectionMode + ") give \"" + expected + "\". The game may pick another technique and draw differently (or not at all).");
            add(p);
        }

        private static void CheckShaderVars(ParticleRule r, string rn, Use use, ParticleShaderVar[] vars, Action<PtfxProblem> add)
        {
            if (!string.Equals(S(r.ShaderFile), "ptfx_sprite", StringComparison.OrdinalIgnoreCase)) return;
            //by name hash: the names themselves may not be known to the hash index
            var have = new Dictionary<uint, ParticleShaderVar>();
            foreach (var v in vars) have[v.Name.Hash] = v;
            var std = new Dictionary<uint, StdVar>();
            foreach (var sv in SpriteVars) std[H(sv.Name)] = sv;

            var missing = SpriteVars.Where(sv => !have.ContainsKey(H(sv.Name))).Select(sv => sv.Name).ToList();
            var extra = have.Where(kv => !std.ContainsKey(kv.Key)).Select(kv => VarName(kv.Value)).ToList();
            var badId = new List<string>(); var badType = new List<string>();
            foreach (var kv in have)
            {
                StdVar sd;
                if (!std.TryGetValue(kv.Key, out sd)) continue;
                if (VarId(kv.Value) != sd.Id) badId.Add(sd.Name + " (" + VarId(kv.Value) + ", expected " + sd.Id + ")");
                if (kv.Value.Type != sd.Type) badType.Add(sd.Name + " (" + kv.Value.Type + ", expected " + sd.Type + ")");
            }
            Action<string, List<string>> rep = (what, list) =>
            {
                if (list.Count == 0) return;
                add(Make(PtfxLevel.Warn, 8, use, r, rn, "ShaderVars", "Shader variables " + what + ": " + string.Join(", ", list) + ". The standard set of ptfx_sprite is 21 variables."));
            };
            rep("missing", missing); rep("not in the standard set", extra); rep("with another ShaderVarID", badId); rep("of another type", badType);
        }

        private static void CheckFrames(ParticleRule r, string rn, Use use, ParticleShaderVar[] vars, ParticleBehaviour[] behs, PtfxClipRegions clips,
            Dictionary<uint, Texture> dictTextures, Action<PtfxProblem> add)
        {
            var anim = behs.OfType<ParticleBehaviourAnimateTexture>().FirstOrDefault();
            bool animated = (anim != null) || (r.TexFrameIDMax > 0);
            var diffuse = vars.OfType<ParticleShaderVarTexture>().FirstOrDefault(v => (v.ShaderVarID == 4) || (v.Name.Hash == H("diffusetex2")));
            var tn = (diffuse != null) ? S(diffuse.TextureName) : "";
            if (string.IsNullOrEmpty(tn)) return;

            if (clips == null)
            {
                return; //reported once for the whole file by the caller
            }
            PtfxClipRegions.Grid g;
            bool known = clips.TryGet(tn, out g);

            if (animated && !known)
            {
                add(Make(PtfxLevel.Warn, 9, use, r, rn, "diffusetex2 = " + tn,
                    "The rule is animated, but the texture name " + tn + " isn't in ptxclipregions.dat: the game has no frame grid for it, so there is no animation and the whole texture is drawn as one frame."));
                return;
            }
            if (!known) return;

            if (animated)
            {
                int frames = g.Frames;
                if ((anim != null) && (anim.LastFrameID > frames))
                {
                    add(Make(PtfxLevel.Warn, 9, use, r, rn, "AnimateTexture.LastFrameID",
                        "LastFrameID " + anim.LastFrameID + " is more than the " + frames + " frames (grid " + g.Cols + "x" + g.Rows + ", texture " + TexSize(dictTextures, tn) + ") of " + tn + " in ptxclipregions.dat."));
                }
                if (r.TexFrameIDMax > frames)
                {
                    add(Make(PtfxLevel.Warn, 9, use, r, rn, "TexFrameIDMax",
                        "TexFrameIDMax " + r.TexFrameIDMax + " is more than the " + frames + " frames (grid " + g.Cols + "x" + g.Rows + ", texture " + TexSize(dictTextures, tn) + ") of " + tn + " in ptxclipregions.dat."));
                }
            }

            Texture tex = null;
            if (diffuse.Texture != null) tex = diffuse.Texture;
            else dictTextures.TryGetValue(H(tn), out tex);

            // an atlas that is not animated shows only frame 0: tell when that frame is hardly there
            if ((g.Frames > 1) && !animated && (tex != null))
            {
                float a = FirstFrameAlpha(tex, g.Cols, g.Rows);
                if ((a >= 0) && (a < 0.03f))
                {
                    add(Make(PtfxLevel.Info, 9, use, r, rn, "AnimateTexture",
                        "The texture " + tn + " is an animated atlas (" + g.Cols + " x " + g.Rows + ") but the rule has no AnimateTexture: only the first frame is drawn, and its average alpha is " + (a * 100).ToString("0.0") + "% - it is almost transparent."));
                }
            }
        }

        private static string TexSize(Dictionary<uint, Texture> dict, string name)
        {
            Texture t;
            return dict.TryGetValue(H(name), out t) ? (t.Width + "x" + t.Height) : "not in this ypt";
        }

        /// <summary>Average alpha (0..1) of the first frame of an atlas; -1 when the texture can't be decoded.</summary>
        public static float FirstFrameAlpha(Texture t, int cols, int rows)
        {
            try
            {
                var px = DDSIO.GetPixels(t, 0);
                int w = t.Width, h = t.Height;
                if ((px == null) || (px.Length < w * h * 4) || (cols < 1) || (rows < 1)) return -1;
                int cw = Math.Max(1, w / cols), ch = Math.Max(1, h / rows);
                long sum = 0; long n = 0;
                int stepX = Math.Max(1, cw / 64), stepY = Math.Max(1, ch / 64);
                for (int y = 0; y < ch; y += stepY)
                {
                    for (int x = 0; x < cw; x += stepX)
                    {
                        sum += px[(y * w + x) * 4 + 3];
                        n++;
                    }
                }
                return (n > 0) ? (sum / (float)n) / 255.0f : -1;
            }
            catch { return -1; }
        }
    }
}
