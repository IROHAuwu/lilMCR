using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace liltoon_MCR.ColorChanger
{
    public static class CCMaterials
    {
        public static readonly string[] PaletteTextures = { "_ShadowColorTex", "_Shadow2ndColorTex", "_Shadow3rdColorTex", "_OutlineTex" };

        // Textures that are not laid out like the main texture; they are recolored by their own colors.
        public static readonly string[] SelfKeyedTextures =
        {
            "_Main2ndTex", "_Main3rdTex", "_MatCapTex", "_MatCap2ndTex", "_RimColorTex", "_EmissionMap", "_Emission2ndMap",
            "_BacklightColorTex", "_ReflectionColorTex", "_GlitterColorTex"
        };

        // lilToon reads these textures only while the switch of their feature is on.
        static readonly Dictionary<string, string> FeatureSwitches = new Dictionary<string, string>
        {
            { "_Main2ndTex", "_UseMain2ndTex" }, { "_Main3rdTex", "_UseMain3rdTex" }, { "_MatCapTex", "_UseMatCap" }, { "_MatCap2ndTex", "_UseMatCap2nd" },
            { "_RimColorTex", "_UseRim" }, { "_EmissionMap", "_UseEmission" }, { "_Emission2ndMap", "_UseEmission2nd" }, { "_BacklightColorTex", "_UseBacklight" },
            { "_ReflectionColorTex", "_UseReflection" }, { "_GlitterColorTex", "_UseGlitter" },
            { "_ShadowColorTex", "_UseShadow" }, { "_Shadow2ndColorTex", "_UseShadow" }, { "_Shadow3rdColorTex", "_UseShadow" },
        };

        // The switch that keeps the material from reading this texture, or null while it is read.
        // lilToonMulti has its features in shader keywords, and a shader built on lilToon may read the texture for something of its own.
        public static string OffSwitch(Material m, string prop)
        {
            string use;
            if(!FeatureSwitches.TryGetValue(prop, out use) || !m.HasProperty(use) || m.GetFloat(use) != 0f) return null;
            string shader = m.shader.name;
            bool known = shader == "lilToon" || shader.StartsWith("Hidden/lilToon", StringComparison.Ordinal) || shader.StartsWith("_lil/", StringComparison.Ordinal) || IsLilMCR(m);
            return known && shader.IndexOf("Multi", StringComparison.Ordinal) < 0 ? use : null;
        }

        // Every feature switch that something on the avatar can turn on: an animation clip that it references in any way, or a
        // component or asset with the name of the property (VRCFury, Menu Studio and similar tools make their clips later in the build).
        public static HashSet<string> SwitchedFeatures(GameObject avatar)
        {
            var found = new HashSet<string>();
            var seen = new HashSet<UnityEngine.Object>();
            var open = new List<UnityEngine.Object>();
            foreach(var c in avatar.GetComponentsInChildren<MonoBehaviour>(true))
                if(c != null && seen.Add(c)) AddNamedSwitches(c, found, open);
            open.Add(avatar);
            while(open.Count > 0)
            {
                UnityEngine.Object[] roots = open.ToArray();
                open.Clear();
                foreach(UnityEngine.Object o in EditorUtility.CollectDependencies(roots))
                {
                    if(o == null || !seen.Add(o)) continue;
                    var clip = o as AnimationClip;
                    if(clip != null) foreach(EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip)) AddSwitchNames(b.propertyName, found);
                    else if(o is ScriptableObject) AddNamedSwitches(o, found, open);
                }
                open.RemoveAll(seen.Contains);
            }
            return found;
        }

        static void AddSwitchNames(string text, HashSet<string> found)
        {
            if(string.IsNullOrEmpty(text) || text.IndexOf("_Use", StringComparison.Ordinal) < 0) return;
            foreach(string use in FeatureSwitches.Values) if(text.IndexOf(use, StringComparison.Ordinal) >= 0) found.Add(use);
        }

        // Reads the serialized data only, so it depends on no version of any tool. Clips and controllers are added to motions.
        static void AddNamedSwitches(UnityEngine.Object o, HashSet<string> found, List<UnityEngine.Object> motions)
        {
            using(var so = new SerializedObject(o))
            {
                // [SerializeReference] data can point back at itself.
                var seenReferences = new HashSet<long>();
                SerializedProperty p = so.GetIterator();
                bool enter = true;
                while(p.Next(enter))
                {
                    enter = false;
                    switch(p.propertyType)
                    {
                        case SerializedPropertyType.Generic:
                            enter = !p.isArray || p.arraySize > 0 && MayHoldNames(p.GetArrayElementAtIndex(0).propertyType);
                            break;
                        case SerializedPropertyType.ManagedReference:
                            enter = seenReferences.Add(p.managedReferenceId);
                            break;
                        case SerializedPropertyType.String:
                            AddSwitchNames(p.stringValue, found);
                            break;
                        case SerializedPropertyType.ObjectReference:
                            UnityEngine.Object value = p.objectReferenceValue;
                            if(value is RuntimeAnimatorController || value is Motion) motions.Add(value);
                            break;
                    }
                }
            }
        }

        static bool MayHoldNames(SerializedPropertyType type)
        {
            return type == SerializedPropertyType.Generic || type == SerializedPropertyType.ManagedReference || type == SerializedPropertyType.String || type == SerializedPropertyType.ObjectReference;
        }

        // Light effects: a grey or white texture here is light, so it is left alone (see IsNeutralTexture).
        static readonly string[] LightTextures = { "_MatCapTex", "_MatCap2ndTex", "_RimColorTex", "_ReflectionColorTex", "_GlitterColorTex", "_BacklightColorTex" };

        static readonly Dictionary<Texture, bool> neutralCache = new Dictionary<Texture, bool>();

        static CCMaterials()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ClearNeutralCache;
        }

        public static void ClearNeutralCache()
        {
            neutralCache.Clear();
        }

        public static bool KeepLightTexture(string prop, Texture tex)
        {
            return Array.IndexOf(LightTextures, prop) >= 0 && IsNeutralTexture(tex);
        }

        // True when almost no pixel of the texture carries visible color (chroma under 0.03 in OKLab).
        public static bool IsNeutralTexture(Texture tex)
        {
            if(tex == null) return true;
            bool n;
            if(neutralCache.TryGetValue(tex, out n)) return n;
            const int S = 32;
            var prev = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(S, S, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D t = null;
            int colored = 0;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                t = new Texture2D(S, S, TextureFormat.RGBA32, false, false);
                t.ReadPixels(new Rect(0, 0, S, S), 0, 0);
                t.Apply();
                foreach(var c in t.GetPixels()) if(CCMath.ToLch(CCMath.SrgbToLab(c)).y >= 0.03f) colored++;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if(t != null) UnityEngine.Object.DestroyImmediate(t);
            }
            n = colored <= S * S / 50;
            neutralCache[tex] = n;
            return n;
        }

        // A shadow color texture of the LUT type is looked up by color, not by UV. Left as it is, it follows the new colors.
        public static bool IsShadowLut(Material m, string prop)
        {
            return prop.StartsWith("_Shadow", StringComparison.Ordinal) && m.HasProperty("_ShadowColorType") && m.GetFloat("_ShadowColorType") == 1f;
        }

        static readonly string[] SkipColorProps = { "_Color", "_MCR_SkinScatterColor", "_MCR_SkinMottleColor", "_MCR_SkinSheerColor" };

        public static bool IsSupported(Material m)
        {
            return m != null && m.shader != null && m.HasProperty("_lilToonVersion");
        }

        public static bool IsLilMCR(Material m)
        {
            return m != null && MacaronCore.IsMacaronMaterial(m);
        }

        public static string Key(Material m)
        {
            if(m == null) return "";
            string guid;
            long local;
            if(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out guid, out local) && !string.IsNullOrEmpty(guid))
                return guid + ":" + local;
            return "scene:" + m.name;
        }

        enum Hit { Outfit, Hair, EarTail, Lash, Brow, Eye, Body }
        enum Match { Exact, Prefix, Inside }

        struct Term
        {
            public string w; public Hit hit; public Match m;
            public Term(string w, Hit hit, Match m) { this.w = w; this.hit = hit; this.m = m; }
        }

        static readonly Term[] Phrases =
        {
            new Term("hairpin", Hit.Outfit, Match.Inside), new Term("hairclip", Hit.Outfit, Match.Inside), new Term("hairband", Hit.Outfit, Match.Inside),
            new Term("hairtie", Hit.Outfit, Match.Inside), new Term("hairbow", Hit.Outfit, Match.Inside), new Term("hairornament", Hit.Outfit, Match.Inside),
            new Term("hairacc", Hit.Outfit, Match.Inside), new Term("hairflower", Hit.Outfit, Match.Inside), new Term("kamikazari", Hit.Outfit, Match.Inside),
            new Term("earring", Hit.Outfit, Match.Inside), new Term("earcuff", Hit.Outfit, Match.Inside), new Term("earphone", Hit.Outfit, Match.Inside),
            new Term("earmuff", Hit.Outfit, Match.Inside), new Term("eyepatch", Hit.Outfit, Match.Inside), new Term("eyewear", Hit.Outfit, Match.Inside),
            new Term("eyelet", Hit.Outfit, Match.Inside), new Term("glasses", Hit.Outfit, Match.Inside), new Term("megane", Hit.Outfit, Match.Inside),
            new Term("sunglass", Hit.Outfit, Match.Inside), new Term("goggle", Hit.Outfit, Match.Inside), new Term("headband", Hit.Outfit, Match.Inside),
            new Term("headdress", Hit.Outfit, Match.Inside), new Term("headphone", Hit.Outfit, Match.Inside), new Term("headset", Hit.Outfit, Match.Inside),
            new Term("headpiece", Hit.Outfit, Match.Inside), new Term("headwear", Hit.Outfit, Match.Inside), new Term("bodysuit", Hit.Outfit, Match.Inside),
            new Term("tailcoat", Hit.Outfit, Match.Inside), new Term("chair", Hit.Outfit, Match.Exact),
            new Term("ponytail", Hit.Hair, Match.Inside), new Term("twintail", Hit.Hair, Match.Inside), new Term("sidetail", Hit.Hair, Match.Inside),
            new Term("maegami", Hit.Hair, Match.Inside), new Term("ushirogami", Hit.Hair, Match.Inside), new Term("yokogami", Hit.Hair, Match.Inside),
            new Term("ahoge", Hit.Hair, Match.Inside),
            new Term("eyelash", Hit.Lash, Match.Inside), new Term("matsuge", Hit.Lash, Match.Inside), new Term("matuge", Hit.Lash, Match.Inside),
            new Term("eyebrow", Hit.Brow, Match.Inside), new Term("mayuge", Hit.Brow, Match.Inside),
            new Term("eyeliner", Hit.Body, Match.Inside), new Term("eyeline", Hit.Body, Match.Inside), new Term("eyeshadow", Hit.Body, Match.Inside),
            new Term("kemomimi", Hit.EarTail, Match.Inside), new Term("nekomimi", Hit.EarTail, Match.Inside),
            new Term("foxtail", Hit.EarTail, Match.Inside), new Term("cattail", Hit.EarTail, Match.Inside), new Term("dogtail", Hit.EarTail, Match.Inside),
        };

        static readonly Term[] Words =
        {
            new Term("hair", Hit.Hair, Match.Inside), new Term("kami", Hit.Hair, Match.Exact), new Term("bang", Hit.Hair, Match.Exact),
            new Term("bangs", Hit.Hair, Match.Exact), new Term("fringe", Hit.Hair, Match.Exact), new Term("braid", Hit.Hair, Match.Prefix),
            new Term("wig", Hit.Hair, Match.Exact), new Term("tress", Hit.Hair, Match.Prefix),

            new Term("ear", Hit.EarTail, Match.Exact), new Term("ears", Hit.EarTail, Match.Exact), new Term("mimi", Hit.EarTail, Match.Inside),
            new Term("tail", Hit.EarTail, Match.Prefix), new Term("shippo", Hit.EarTail, Match.Prefix),

            new Term("lash", Hit.Lash, Match.Prefix),
            new Term("brow", Hit.Brow, Match.Exact), new Term("brows", Hit.Brow, Match.Exact), new Term("mayu", Hit.Brow, Match.Exact),

            new Term("eye", Hit.Eye, Match.Prefix), new Term("iris", Hit.Eye, Match.Exact), new Term("hitomi", Hit.Eye, Match.Exact),
            new Term("pupil", Hit.Eye, Match.Prefix), new Term("sclera", Hit.Eye, Match.Exact),

            new Term("body", Hit.Body, Match.Exact), new Term("face", Hit.Body, Match.Exact), new Term("skin", Hit.Body, Match.Exact),
            new Term("head", Hit.Body, Match.Exact), new Term("karada", Hit.Body, Match.Exact), new Term("kao", Hit.Body, Match.Exact),
            new Term("sotai", Hit.Body, Match.Exact), new Term("mouth", Hit.Body, Match.Prefix), new Term("teeth", Hit.Body, Match.Exact),
            new Term("tooth", Hit.Body, Match.Exact), new Term("tongue", Hit.Body, Match.Exact), new Term("nail", Hit.Body, Match.Prefix),
            new Term("cheek", Hit.Body, Match.Prefix), new Term("tear", Hit.Body, Match.Exact), new Term("tears", Hit.Body, Match.Exact),

            new Term("cloth", Hit.Outfit, Match.Prefix), new Term("costume", Hit.Outfit, Match.Prefix), new Term("outfit", Hit.Outfit, Match.Prefix),
            new Term("dress", Hit.Outfit, Match.Prefix), new Term("shirt", Hit.Outfit, Match.Inside), new Term("skirt", Hit.Outfit, Match.Inside),
            new Term("jacket", Hit.Outfit, Match.Prefix), new Term("coat", Hit.Outfit, Match.Inside), new Term("hoodie", Hit.Outfit, Match.Prefix),
            new Term("parka", Hit.Outfit, Match.Prefix), new Term("sweater", Hit.Outfit, Match.Prefix), new Term("cardigan", Hit.Outfit, Match.Prefix),
            new Term("vest", Hit.Outfit, Match.Exact), new Term("blouse", Hit.Outfit, Match.Prefix), new Term("pants", Hit.Outfit, Match.Inside),
            new Term("shorts", Hit.Outfit, Match.Exact), new Term("trouser", Hit.Outfit, Match.Prefix), new Term("jeans", Hit.Outfit, Match.Exact),
            new Term("sock", Hit.Outfit, Match.Prefix), new Term("stocking", Hit.Outfit, Match.Prefix), new Term("tights", Hit.Outfit, Match.Exact),
            new Term("glove", Hit.Outfit, Match.Prefix), new Term("shoe", Hit.Outfit, Match.Prefix), new Term("boot", Hit.Outfit, Match.Prefix),
            new Term("sandal", Hit.Outfit, Match.Prefix), new Term("hat", Hit.Outfit, Match.Exact), new Term("cap", Hit.Outfit, Match.Exact),
            new Term("beret", Hit.Outfit, Match.Exact), new Term("ribbon", Hit.Outfit, Match.Prefix), new Term("frill", Hit.Outfit, Match.Prefix),
            new Term("lace", Hit.Outfit, Match.Exact), new Term("belt", Hit.Outfit, Match.Prefix), new Term("cape", Hit.Outfit, Match.Exact),
            new Term("cloak", Hit.Outfit, Match.Prefix), new Term("apron", Hit.Outfit, Match.Prefix), new Term("kimono", Hit.Outfit, Match.Prefix),
            new Term("yukata", Hit.Outfit, Match.Prefix), new Term("uniform", Hit.Outfit, Match.Prefix), new Term("armor", Hit.Outfit, Match.Prefix),
            new Term("tops", Hit.Outfit, Match.Exact), new Term("bottoms", Hit.Outfit, Match.Exact), new Term("bikini", Hit.Outfit, Match.Prefix),
            new Term("swimsuit", Hit.Outfit, Match.Prefix), new Term("collar", Hit.Outfit, Match.Prefix), new Term("choker", Hit.Outfit, Match.Prefix),
            new Term("necklace", Hit.Outfit, Match.Prefix), new Term("bracelet", Hit.Outfit, Match.Prefix), new Term("accessory", Hit.Outfit, Match.Prefix),
        };

        static readonly Term[] CjkPhrases =
        {
            new Term("髪飾", Hit.Outfit, Match.Inside), new Term("髪留", Hit.Outfit, Match.Inside), new Term("髪ゴム", Hit.Outfit, Match.Inside),
            new Term("髮飾", Hit.Outfit, Match.Inside), new Term("髮夾", Hit.Outfit, Match.Inside), new Term("发夹", Hit.Outfit, Match.Inside),
            new Term("发饰", Hit.Outfit, Match.Inside), new Term("ヘアピン", Hit.Outfit, Match.Inside), new Term("ヘアゴム", Hit.Outfit, Match.Inside),
            new Term("ヘアバンド", Hit.Outfit, Match.Inside), new Term("眼帯", Hit.Outfit, Match.Inside), new Term("眼罩", Hit.Outfit, Match.Inside),
            new Term("眼鏡", Hit.Outfit, Match.Inside), new Term("眼镜", Hit.Outfit, Match.Inside), new Term("メガネ", Hit.Outfit, Match.Inside),
            new Term("イヤリング", Hit.Outfit, Match.Inside), new Term("ピアス", Hit.Outfit, Match.Inside), new Term("耳飾", Hit.Outfit, Match.Inside),
            new Term("耳環", Hit.Outfit, Match.Inside), new Term("耳环", Hit.Outfit, Match.Inside), new Term("体操", Hit.Outfit, Match.Inside),
            new Term("머리띠", Hit.Outfit, Match.Inside), new Term("머리핀", Hit.Outfit, Match.Inside), new Term("안경", Hit.Outfit, Match.Inside),
            new Term("귀걸이", Hit.Outfit, Match.Inside),
            new Term("まつ毛", Hit.Lash, Match.Inside), new Term("まつげ", Hit.Lash, Match.Inside), new Term("マツゲ", Hit.Lash, Match.Inside),
            new Term("睫毛", Hit.Lash, Match.Inside), new Term("속눈썹", Hit.Lash, Match.Inside),
            new Term("眉毛", Hit.Brow, Match.Inside), new Term("눈썹", Hit.Brow, Match.Inside),
            new Term("アホ毛", Hit.Hair, Match.Inside), new Term("ケモミミ", Hit.EarTail, Match.Inside),
        };

        static readonly Term[] CjkWords =
        {
            new Term("髪", Hit.Hair, Match.Inside), new Term("髮", Hit.Hair, Match.Inside), new Term("头发", Hit.Hair, Match.Inside),
            new Term("ヘア", Hit.Hair, Match.Inside), new Term("머리", Hit.Hair, Match.Inside), new Term("헤어", Hit.Hair, Match.Inside),
            new Term("睫", Hit.Lash, Match.Inside), new Term("眉", Hit.Brow, Match.Inside),
            new Term("耳", Hit.EarTail, Match.Inside), new Term("尻尾", Hit.EarTail, Match.Inside), new Term("しっぽ", Hit.EarTail, Match.Inside),
            new Term("シッポ", Hit.EarTail, Match.Inside), new Term("尾", Hit.EarTail, Match.Inside), new Term("귀", Hit.EarTail, Match.Inside),
            new Term("꼬리", Hit.EarTail, Match.Inside),
            new Term("瞳", Hit.Eye, Match.Inside), new Term("目", Hit.Eye, Match.Inside), new Term("眼", Hit.Eye, Match.Inside),
            new Term("눈", Hit.Eye, Match.Inside),
            new Term("顔", Hit.Body, Match.Inside), new Term("臉", Hit.Body, Match.Inside), new Term("脸", Hit.Body, Match.Inside),
            new Term("体", Hit.Body, Match.Inside), new Term("身體", Hit.Body, Match.Inside), new Term("身体", Hit.Body, Match.Inside),
            new Term("肌", Hit.Body, Match.Inside), new Term("皮膚", Hit.Body, Match.Inside), new Term("皮肤", Hit.Body, Match.Inside),
            new Term("口", Hit.Body, Match.Inside), new Term("歯", Hit.Body, Match.Inside), new Term("牙", Hit.Body, Match.Inside),
            new Term("舌", Hit.Body, Match.Inside), new Term("爪", Hit.Body, Match.Inside), new Term("涙", Hit.Body, Match.Inside),
            new Term("頬", Hit.Body, Match.Inside), new Term("얼굴", Hit.Body, Match.Inside), new Term("몸", Hit.Body, Match.Inside),
            new Term("피부", Hit.Body, Match.Inside),
            new Term("服", Hit.Outfit, Match.Inside), new Term("衣装", Hit.Outfit, Match.Inside), new Term("衣裳", Hit.Outfit, Match.Inside),
            new Term("靴", Hit.Outfit, Match.Inside), new Term("帽", Hit.Outfit, Match.Inside), new Term("袖", Hit.Outfit, Match.Inside),
            new Term("裙", Hit.Outfit, Match.Inside), new Term("褲", Hit.Outfit, Match.Inside), new Term("裤", Hit.Outfit, Match.Inside),
            new Term("スカート", Hit.Outfit, Match.Inside), new Term("シャツ", Hit.Outfit, Match.Inside), new Term("ジャケット", Hit.Outfit, Match.Inside),
            new Term("コート", Hit.Outfit, Match.Inside), new Term("リボン", Hit.Outfit, Match.Inside), new Term("フリル", Hit.Outfit, Match.Inside),
            new Term("手袋", Hit.Outfit, Match.Inside), new Term("ソックス", Hit.Outfit, Match.Inside), new Term("옷", Hit.Outfit, Match.Inside),
            new Term("의상", Hit.Outfit, Match.Inside), new Term("치마", Hit.Outfit, Match.Inside), new Term("신발", Hit.Outfit, Match.Inside),
            new Term("모자", Hit.Outfit, Match.Inside),
        };

        const float WMaterial = 3f, WRenderer = 1.5f, WTexture = 1.25f, WMesh = 1f;
        static readonly Hit[] TieOrder = { Hit.Lash, Hit.Brow, Hit.Hair, Hit.EarTail, Hit.Body, Hit.Eye, Hit.Outfit };

        static bool IsCjk(char c)
        {
            return (c >= 0x3040 && c <= 0x30FF) || (c >= 0x3400 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xF900 && c <= 0xFAFF);
        }

        static List<string> LatinWords(string s)
        {
            var words = new List<string>();
            var cur = new System.Text.StringBuilder();
            for(int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                char prev = i > 0 ? s[i - 1] : '\0';
                char next = i + 1 < s.Length ? s[i + 1] : '\0';
                bool letter = c < 128 && char.IsLetter(c);
                bool split = !letter
                          || (char.IsUpper(c) && prev < 128 && char.IsLower(prev))
                          || (char.IsUpper(c) && prev < 128 && char.IsUpper(prev) && next < 128 && char.IsLower(next));
                if(split && cur.Length > 0) { words.Add(cur.ToString().ToLowerInvariant()); cur.Length = 0; }
                if(letter) cur.Append(c);
            }
            if(cur.Length > 0) words.Add(cur.ToString().ToLowerInvariant());
            return words;
        }

        static bool Matches(Term t, string word)
        {
            switch(t.m)
            {
                case Match.Exact: return word == t.w;
                case Match.Prefix: return word.StartsWith(t.w, StringComparison.Ordinal);
                default: return word.IndexOf(t.w, StringComparison.Ordinal) >= 0;
            }
        }

        static void Score(string name, float weight, float[] score, List<string> notes)
        {
            if(string.IsNullOrEmpty(name)) return;

            List<string> words = LatinWords(name);
            var used = new bool[words.Count];
            for(int len = 3; len >= 1; len--)
                for(int i = 0; i + len <= words.Count; i++)
                {
                    bool free = true;
                    for(int k = i; k < i + len; k++) free &= !used[k];
                    if(!free) continue;
                    string joined = string.Concat(words.GetRange(i, len).ToArray());
                    foreach(Term t in Phrases)
                    {
                        if(!Matches(t, joined)) continue;
                        if(len > 1 && joined != t.w) continue;
                        score[(int)t.hit] += weight;
                        notes.Add(t.w);
                        for(int k = i; k < i + len; k++) used[k] = true;
                        break;
                    }
                }
            for(int i = 0; i < words.Count; i++)
            {
                if(used[i]) continue;
                foreach(Term t in Words)
                    if(Matches(t, words[i])) { score[(int)t.hit] += weight; notes.Add(t.w); break; }
            }

            var cjk = new System.Text.StringBuilder();
            foreach(char c in name) cjk.Append(IsCjk(c) ? c : ' ');
            string rest = cjk.ToString();
            if(rest.Trim().Length == 0) return;
            foreach(Term t in CjkPhrases)
            {
                int at;
                while((at = rest.IndexOf(t.w, StringComparison.Ordinal)) >= 0)
                {
                    score[(int)t.hit] += weight;
                    notes.Add(t.w);
                    rest = rest.Substring(0, at) + new string(' ', t.w.Length) + rest.Substring(at + t.w.Length);
                }
            }
            var seen = new HashSet<Hit>();
            foreach(Term t in CjkWords)
                if(!seen.Contains(t.hit) && rest.IndexOf(t.w, StringComparison.Ordinal) >= 0) { score[(int)t.hit] += weight; notes.Add(t.w); seen.Add(t.hit); }
        }

        static readonly CCCategory[] HitCategory = { CCCategory.Outfit, CCCategory.Hair, CCCategory.EarTail, CCCategory.Lash, CCCategory.Brow, CCCategory.Eye, CCCategory.Skip };

        public static CCCategory AutoCategory(CCSlot s, bool avatarTarget)
        {
            string why;
            return AutoCategory(s, avatarTarget, out why);
        }

        public static CCCategory AutoCategory(CCSlot s, bool avatarTarget, out string why)
        {
            why = "";
            if(!IsSupported(s.material)) return CCCategory.Skip;
            if(!avatarTarget) return CCCategory.Outfit;
            Mesh mesh = CCMesh.SharedMesh(s.renderer);
            Texture tex = MainTex(s.material);
            return Classify(s.material.name, tex != null ? tex.name : null, s.renderer != null ? s.renderer.name : null, mesh != null ? mesh.name : null, out why);
        }

        public static CCCategory Classify(string material, string texture, string renderer, string mesh, out string why)
        {
            var score = new float[7];
            var notes = new List<string>();
            Score(material, WMaterial, score, notes);
            Score(texture, WTexture, score, notes);
            Score(renderer, WRenderer, score, notes);
            Score(mesh, WMesh, score, notes);
            Hit best = Hit.Outfit;
            float top = 0f;
            foreach(Hit h in TieOrder)
                if(score[(int)h] > top + 1e-4f) { top = score[(int)h]; best = h; }
            why = notes.Count == 0 ? "" : string.Join(", ", notes.Distinct().ToArray());
            return top <= 0f ? CCCategory.Outfit : HitCategory[(int)best];
        }

        public static bool IsAvatarRoot(GameObject go)
        {
            if(go == null) return false;
            var anim = go.GetComponent<Animator>();
            if(anim != null && anim.isHuman) return true;
            foreach(var c in go.GetComponents<Component>())
                if(c != null && c.GetType().Name == "VRCAvatarDescriptor") return true;
            return false;
        }

        public static Texture MainTex(Material m)
        {
            return m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
        }

        public static Color MaterialTint(Material m)
        {
            return m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
        }

        public static Vector4 Hsvg(Material m)
        {
            return m.HasProperty("_MainTexHSVG") ? m.GetVector("_MainTexHSVG") : new Vector4(0, 1, 1, 1);
        }

        // lilToon limits the tone correction with the red channel of this mask.
        public static Texture ToneMask(Material m)
        {
            return HasToneCorrection(m) && m.HasProperty("_MainColorAdjustMask") ? m.GetTexture("_MainColorAdjustMask") : null;
        }

        public static bool HasToneCorrection(Material m)
        {
            Vector4 v = Hsvg(m);
            return Mathf.Abs(v.x) > 1e-4f || Mathf.Abs(v.y - 1f) > 1e-4f || Mathf.Abs(v.z - 1f) > 1e-4f || Mathf.Abs(v.w - 1f) > 1e-4f;
        }

        public static bool HasGradationMap(Material m)
        {
            return m.HasProperty("_MainGradationStrength") && m.GetFloat("_MainGradationStrength") > 0.001f
                && m.HasProperty("_MainGradationTex") && m.GetTexture("_MainGradationTex") != null;
        }

        public static bool IsMetallicMaterial(Material m)
        {
            bool refl = !m.HasProperty("_UseReflection") || m.GetFloat("_UseReflection") > 0.5f;
            return refl && m.HasProperty("_Metallic") && m.GetFloat("_Metallic") >= 0.5f;
        }

        // Recolors a material's color properties. Each color goes through the transfer that pick() returns for
        // it (for an outfit: the transfer of the outfit color it is closest to), so a tint that belongs to the
        // trim follows the trim. A colorful property whose hue is far from that transfer's source color is
        // treated as unrelated and only follows lightness. Lightness moves only on properties that show as
        // absolute colors (shadow colors, an outline without texture); the rest keep it.
        public static void RecolorProperties(Material dst, Func<Vector3, CCXfer> pick)
        {
            Shader sh = dst.shader;
            int n = sh.GetPropertyCount();
            for(int i = 0; i < n; i++)
            {
                if(sh.GetPropertyType(i) != ShaderPropertyType.Color) continue;
                string name = sh.GetPropertyName(i);
                if(Array.IndexOf(SkipColorProps, name) >= 0) continue;
                Color c = dst.GetColor(name);
                float hdr = Mathf.Max(1f, Mathf.Max(c.r, Mathf.Max(c.g, c.b)));
                c.r /= hdr; c.g /= hdr; c.b /= hdr;
                Vector3 lab = CCMath.SrgbToLab(c);
                // White / grey light effects (MatCap, reflection, rim light, glitter) are light, not paint:
                // tinting them would turn polished metal buttons into colored plastic.
                if(IsLightEffect(name) && CCMath.ToLch(lab).y < 0.03f) continue;
                CCXfer x = pick(lab);
                if(x.IsIdentity) continue;
                float follow = LightFollowFor(dst, name);
                Vector3 lch = CCMath.ToLch(lab);
                // Shadow / shade / outline colors tint the material itself, so they always follow its transfer.
                // On a near-white, grey or faintly tinted source the old tint has no reliable hue to rotate from: give it the new hue.
                bool shade = IsShadeTint(name);
                bool unrelated = !shade && lch.y > 0.05f && (x.srcC < 0.03f || Mathf.Abs(CCMath.HueDelta(x.srcH, lch.z)) > 60f);
                Vector3 o;
                if(shade && x.srcC < 0.06f && lch.y > 0.02f)
                {
                    Vector2 k = x.dstK * CCMath.Floor(lab.x);
                    float gc = k.magnitude;
                    o = gc > 0.005f ? CCMath.FromLch(new Vector3(lab.x, Mathf.Max(gc, lch.y), Mathf.Atan2(k.y, k.x) * Mathf.Rad2Deg)) : new Vector3(lab.x, 0f, 0f);
                }
                else o = unrelated ? lab : x.ApplyHueOnly(lab);
                if(follow > 0f) o.x = Mathf.Lerp(lab.x, x.MapL(lab.x), follow);
                else if(unrelated) continue;
                Color oc = CCMath.LabToSrgb(o, c.a);
                oc.r *= hdr; oc.g *= hdr; oc.b *= hdr;
                dst.SetColor(name, oc);
            }
        }

        static bool IsShadeTint(string name)
        {
            return name.IndexOf("Shadow", StringComparison.Ordinal) >= 0 || name.IndexOf("Shade", StringComparison.Ordinal) >= 0
                || name.IndexOf("OccTint", StringComparison.Ordinal) >= 0 || name.StartsWith("_Outline", StringComparison.Ordinal);
        }

        static bool IsLightEffect(string name)
        {
            return name.IndexOf("MatCap", StringComparison.Ordinal) >= 0 || name.IndexOf("Reflection", StringComparison.Ordinal) >= 0
                || (name.IndexOf("Rim", StringComparison.Ordinal) >= 0 && name.IndexOf("RimShade", StringComparison.Ordinal) < 0)
                || name.IndexOf("Glitter", StringComparison.Ordinal) >= 0 || name.IndexOf("Specular", StringComparison.Ordinal) >= 0;
        }

        public static void RecolorProperties(Material dst, CCXfer x)
        {
            if(x.IsIdentity) return;
            RecolorProperties(dst, _ => x);
        }

        // lilToon: shadow colors are drawn as-is unless blended toward the main color; an outline color is
        // drawn as-is when no outline texture multiplies it.
        static float LightFollowFor(Material m, string name)
        {
            switch(name)
            {
                case "_ShadowColor": case "_Shadow2ndColor": case "_Shadow3rdColor": case "_ShadowBorderColor": case "_MCR_ShadowColor":
                    return 1f - (m.HasProperty("_ShadowMainStrength") ? Mathf.Clamp01(m.GetFloat("_ShadowMainStrength")) : 0f);
                case "_OutlineColor":
                    return m.HasProperty("_OutlineTex") && m.GetTexture("_OutlineTex") != null ? 0f : 1f;
                default:
                    return 0f;
            }
        }

        public static IEnumerable<string> TextureProps(Material m)
        {
            Shader sh = m.shader;
            int n = sh.GetPropertyCount();
            for(int i = 0; i < n; i++)
                if(sh.GetPropertyType(i) == ShaderPropertyType.Texture) yield return sh.GetPropertyName(i);
        }
    }

    internal sealed class CCMaterialsCacheInvalidator : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if((importedAssets != null && importedAssets.Length > 0) || (deletedAssets != null && deletedAssets.Length > 0))
                CCMaterials.ClearNeutralCache();
        }
    }
}
