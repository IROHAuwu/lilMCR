using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public class CCMaterialEntry
    {
        public Material material;
        public string key;
        public CCCategory auto;
        public CCCategory category;
        public bool supported;
        public bool lilMCR;
        public bool byEyeBones;
        public string autoWhy;
    }

    public class CCGroup
    {
        public Vector3 lab;
        public float frac;
        public int parent = -1;
        public bool neutral;
        public bool metal;
        public CCFamily family;
        public float effArea;
        public bool fabric;
    }

    public class CCFamily
    {
        public string key;
        public Vector3 lab;
        public float area;
        public bool neutral;
        public bool metal;
        public bool fabric;
        public readonly List<CCGroup> groups = new List<CCGroup>();

        public CCRole autoRole = CCRole.Auto;
        public CCRole role = CCRole.Auto;
        public bool dyed;
        public Vector3 target;
        public CCXfer change = CCXfer.Identity;
        public CCXfer ornamentChange = CCXfer.Identity;
        public CCXfer pairAlt = CCXfer.Identity;    // for garments moved to the Pair color by balancing
        public CCXfer popAlt = CCXfer.Identity;     // for garments moved to the Pop color by balancing
        public Color Source { get { return CCMath.LabToSrgb(lab); } }
        public Color Result { get { return CCMath.LabToSrgb(change.Apply(lab)); } }
    }

    // A connected piece of an outfit mesh.
    public class CCPiece
    {
        public CCSlot slot;
        public float area;
        public Bounds bounds;
        public float[] hist;
        public int anchor = -1;
        public bool fitting;
        public float[] visible;       // visible amount per color group (after shading follows the anchor)
        public int variant;           // 0 own colors, 1 fitting color, 2 balanced to Pair, 3 balanced to Pop
    }

    public class CCTexJob
    {
        public string key;
        public Texture source;
        public Color tint = Color.white;
        public Vector4 hsvg = new Vector4(0, 1, 1, 1);
        public bool tone;
        public Texture toneMask;
        public readonly List<CCSlot> slots = new List<CCSlot>();
        public readonly List<string> parts = new List<string>();
        public float meshArea;

        public readonly List<CCGroup> groups = new List<CCGroup>();
        public RenderTexture anchorRT;
        public bool[,] follow;
        // Analysis-resolution copies used to measure what is visible on the avatar.
        public Color[] analysisPx, analysisAnchor;
        public Vector2Int analysisDims;
        public float[] visible;
        public List<CCPiece> pieces = new List<CCPiece>();
        public float ornamentArea;
        public float[,] soft;

        public CCCategory category;
        public CCSpace space = CCSpace.Plain;
        public RenderTexture attrA, attrB;
        public RenderTexture attrC;
        public Vector3 reference;
        public bool[] iris;
        public bool oddSupported = true;

        public RenderTexture toned;
        public bool tonedShared;      // toned belongs to a job of another session
        public Texture Src { get { return toned != null ? (Texture)toned : source; } }
        public readonly List<string> bakedLayers = new List<string>();

        public void Release()
        {
            CCGpu.Release(anchorRT); anchorRT = null;
            CCGpu.Release(attrA); attrA = null;
            CCGpu.Release(attrB); attrB = null;
            CCGpu.Release(attrC); attrC = null;
            if(!tonedShared) CCGpu.Release(toned);
            toned = null;
        }
    }

    public class CCSession : IDisposable
    {
        public GameObject root;
        public bool avatarTarget;
        public CCAvatarFrame frame;
        public List<CCSlot> slots = new List<CCSlot>();
        public readonly List<CCMaterialEntry> materials = new List<CCMaterialEntry>();
        public readonly List<CCTexJob> outfitJobs = new List<CCTexJob>();
        public readonly List<CCTexJob> hairJobs = new List<CCTexJob>();
        public readonly List<CCTexJob> eyeJobs = new List<CCTexJob>();
        public readonly List<CCFamily> families = new List<CCFamily>();
        public readonly List<string> outfitParts = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public bool dyeActive;
        public int eyeBoneMaterials;
        public bool EyeBonesFound { get { return frame != null && frame.leftEye != null && frame.rightEye != null; } }

        public bool HasOutfit { get { return outfitJobs.Count > 0; } }
        // Share of the hair that automatic streaks recolor.
        public float StreakShare(CCHairSettings h)
        {
            if(hairColors == null || !h.autoStreaks) return 0f;
            float t = hairColors.outfitJobs.Sum(j => j.meshArea);
            float orn = t > 0f ? hairColors.outfitJobs.Sum(j => j.ornamentArea) / t : 0f;
            return orn + hairColors.BalancedShare;
        }

        public float OrnamentShare { get { float t = outfitJobs.Sum(j => j.meshArea); return t > 0f ? outfitJobs.Sum(j => j.ornamentArea) / t : 0f; } }
        public bool FoundHair { get { return hairJobs.Any(j => j.category == CCCategory.Hair || j.category == CCCategory.EarTail); } }
        public bool HasEarTail { get { return hairJobs.Any(j => j.slots.Any(s => Category(s.material) == CCCategory.EarTail)); } }
        public bool HasEyes { get { return eyeJobs.Count > 0; } }
        public bool OddEyeSupported { get { return eyeJobs.All(j => j.oddSupported); } }

        const int AttrSize = 1024;
        public const int MaxParts = 64;
        public const int MaxPieces = 1024;
        public const int PaletteSize = 16;
        const float BlendWidth = 0.47f;
        const float IrisBlendWidth = 0.2f;
        float outfitSize = -1f;

        readonly Dictionary<string, CCCategory> categoryByKey = new Dictionary<string, CCCategory>();

        public CCCategory Category(Material m)
        {
            CCCategory c;
            return categoryByKey.TryGetValue(CCMaterials.Key(m), out c) ? c : CCCategory.Skip;
        }

        public CCSession hairColors;

        // Analyze only what the settings recolor: for a build, which generates once with the same settings.
        public bool onlyUsed;

        public static CCOutfitSettings HairAsOutfit(CCHairSettings h)
        {
            return new CCOutfitSettings
            {
                enabled = true, customized = true,
                baseColor = h.color, pair = h.innerColor, pop = h.pop, detail = h.pop,
                lightness = h.lightness, brightness = h.brightness, contrast = h.contrast, saturation = h.saturation,
                neutralTint = 0.5f, ornamentMode = h.autoStreaks ? 1 : 0, protectMetal = true, balanceParts = h.autoStreaks, streaks = h.autoStreaks, neutralUse = 0.5f, linkColorProperties = true,
                overrides = h.colorOverrides ?? (h.colorOverrides = new List<CCFamilyOverride>()),
            };
        }

        public void Dispose() => Dispose(true);

        void Dispose(bool flushMeshCache)
        {
            analyzeVersion++;
            rolesKey = null;
            if(hairColors != null) { hairColors.Dispose(false); hairColors = null; }
            foreach(var j in outfitJobs) j.Release();
            foreach(var j in hairJobs) j.Release();
            foreach(var j in eyeJobs) j.Release();
            outfitJobs.Clear(); hairJobs.Clear(); eyeJobs.Clear();
            if(flushMeshCache) CCMesh.FlushCache();
        }

        public void Analyze(GameObject target, MacaronColorChanger settings, bool outfitAnalysis = true)
        {
            Dispose();
            outfitSize = -1f;
            switchedFeatures = null;
            root = target;
            avatarTarget = CCMaterials.IsAvatarRoot(target);
            frame = CCAvatarFrame.Find(target);
            slots = CCMesh.CollectSlots(target);
            analyzeVersion++;
            materials.Clear(); families.Clear(); outfitParts.Clear(); warnings.Clear(); categoryByKey.Clear();

            eyeBoneMaterials = 0;
            var eyeBones = new HashSet<Transform>();
            if(avatarTarget)
            {
                foreach(var b in new[] { frame.leftEye, frame.rightEye })
                    if(b != null) foreach(var t in b.GetComponentsInChildren<Transform>(true)) eyeBones.Add(t);
                if(eyeBones.Count > 0)
                    foreach(var s in slots) s.eyeTriangles = CCMesh.EyeTriangles(s, eyeBones);
            }

            bool useOutfit = outfitAnalysis, useHair = true, useHairColors = outfitAnalysis, useEyes = true;
            if(onlyUsed && settings != null)
            {
                useOutfit &= settings.outfit.enabled && settings.outfit.customized;
                useHair = settings.hair.enabled;
                useHairColors &= useHair && (settings.hair.mode == 1 || settings.hair.autoStreaks);
                useEyes = settings.eyes.recolor;
            }

            var rules = new RuleSet(settings != null ? settings.materialRules : null);

            foreach(var s in slots)
            {
                string key = CCMaterials.Key(s.material);
                CCMaterialEntry e = materials.FirstOrDefault(x => x.key == key);
                if(e == null)
                {
                    e = new CCMaterialEntry
                    {
                        material = s.material,
                        key = key,
                        supported = CCMaterials.IsSupported(s.material),
                        lilMCR = CCMaterials.IsLilMCR(s.material),
                    };
                    e.auto = CCMaterials.AutoCategory(s, avatarTarget, out e.autoWhy);
                    if(e.supported && s.eyeTriangles != null && s.triangles != null && s.triangles.Length > 0
                       && s.eyeTriangles.Length >= s.triangles.Length * 0.8f && e.auto != CCCategory.Lash && e.auto != CCCategory.Brow)
                    {
                        e.auto = CCCategory.Eye;
                        e.byEyeBones = true;
                    }
                    CCCategory ruled;
                    bool hasRule = rules.TryGet(s.material, out ruled);
                    e.category = e.supported && hasRule ? ruled : e.auto;
                    if(!e.supported) e.category = CCCategory.Skip;
                    materials.Add(e);
                    categoryByKey[key] = e.category;
                }
            }
            materials.Sort((a, b) => a.category != b.category ? a.category.CompareTo(b.category) : string.CompareOrdinal(a.material.name, b.material.name));

            foreach(var s in slots)
            {
                CCCategory c = Category(s.material);
                if(c == CCCategory.Skip) continue;
                CCMesh.LoadGeometry(s);
                switch(c)
                {
                    case CCCategory.Outfit: if(useOutfit) AddToJob(outfitJobs, s, c, true); break;
                    case CCCategory.Eye: if(useEyes) AddToJob(eyeJobs, s, c, false); break;
                    default: if(useHair) AddToJob(hairJobs, s, c, false); break;
                }
            }

            foreach(var s in slots)
            {
                if(!useEyes) break;
                if(s.eyeTriangles == null || s.eyeTriangles.Length < 12) continue;
                CCMaterialEntry e = materials.FirstOrDefault(x => x.key == CCMaterials.Key(s.material));
                if(e == null || !e.supported || e.category != CCCategory.Skip) continue;
                var eye = new CCSlot
                {
                    renderer = s.renderer, submesh = s.submesh, material = s.material, partPath = s.partPath,
                    positions = s.positions, normals = s.normals, uvs = s.uvs, triangles = s.eyeTriangles, boneEye = true,
                };
                AddToJob(eyeJobs, eye, CCCategory.Eye, false);
                e.byEyeBones = true;
                eyeBoneMaterials++;
            }
            eyeBoneMaterials += materials.Count(x => x.byEyeBones && x.category == CCCategory.Eye);

            foreach(var j in outfitJobs.Concat(hairJobs.Where(IsRecolored)).Concat(eyeJobs)) Decode(j);
            foreach(var j in eyeJobs) BakeLayers(j);
            foreach(var j in outfitJobs) AnalyzeOutfit(j);
            MeasureVisibility();
            BuildFamilies();
            outfitParts.AddRange(outfitJobs.SelectMany(j => j.parts).Distinct().OrderBy(p => p));

            if(hairJobs.Count > 0 || eyeJobs.Count > 0)
            {
                if(!frame.HasHead) warnings.Add(CCText.T("找不到頭部骨骼，髮色的漸層與內層色會不準確。"));
                AnalyzeHair();
                foreach(var j in eyeJobs) AnalyzeEye(j);
            }
            foreach(var m in materials)
                if(m.category != CCCategory.Skip && CCMaterials.HasGradationMap(m.material))
                    warnings.Add(CCText.F("「{0}」使用了漸層映射（Gradation Map），換色結果可能和預覽不同。", m.material.name));

            if(useHairColors && hairJobs.Any(j => j.category == CCCategory.Hair))
            {
                hairColors = new CCSession();
                hairColors.AnalyzeHairOf(this);
                if(!hairColors.HasOutfit) { hairColors.Dispose(false); hairColors = null; }
            }
        }

        // The hair of an analyzed session as if it were an outfit. Uses its slots and decoded textures, so it is disposed first.
        void AnalyzeHairOf(CCSession from)
        {
            root = from.root;
            avatarTarget = from.avatarTarget;
            frame = from.frame;
            slots = from.slots;
            foreach(var kv in from.categoryByKey) categoryByKey[kv.Key] = kv.Value;
            foreach(var s in slots) if(Category(s.material) == CCCategory.Hair) AddToJob(outfitJobs, s, CCCategory.Outfit, true);
            foreach(var j in outfitJobs)
            {
                CCTexJob same = from.hairJobs.FirstOrDefault(x => x.slots[0] == j.slots[0]);
                if(same != null && same.toned != null) { j.toned = same.toned; j.tonedShared = true; j.tint = Color.white; }
                else Decode(j);
                AnalyzeOutfit(j);
            }
            MeasureVisibility();
            BuildFamilies();
            outfitParts.AddRange(outfitJobs.SelectMany(j => j.parts).Distinct().OrderBy(p => p));
        }

        // The categories set by hand: by the material itself, by the one it was converted from, by the name.
        internal sealed class RuleSet
        {
            readonly Dictionary<string, CCCategory> byKey = new Dictionary<string, CCCategory>();
            readonly Dictionary<string, CCCategory> byName = new Dictionary<string, CCCategory>();

            public RuleSet(IEnumerable<CCMaterialRule> rules)
            {
                if(rules == null) return;
                foreach(var r in rules)
                {
                    if(r == null || string.IsNullOrEmpty(r.key)) continue;
                    byKey[r.key] = r.category;
                    if(!string.IsNullOrEmpty(r.displayName)) byName[BaseName(r.displayName)] = r.category;
                }
            }

            public bool TryGet(Material m, out CCCategory category)
            {
                if(byKey.TryGetValue(CCMaterials.Key(m), out category)) return true;
                if(byKey.Count == 0) return false;
                Material src = ConverterSource(m);
                if(src != null && byKey.TryGetValue(CCMaterials.Key(src), out category)) return true;
                return byName.TryGetValue(BaseName(m.name), out category) || byName.TryGetValue(CopiedName(m.name), out category);
            }
        }

        // True when a rule of another material (same name, or the material this one was made from) sets the category.
        internal static bool InheritsRule(Material m, List<CCMaterialRule> rules)
        {
            Material src = ConverterSource(m);
            string sourceKey = src != null ? CCMaterials.Key(src) : null, name = BaseName(m.name), copied = CopiedName(m.name);
            return rules.Any(r =>
            {
                if(string.IsNullOrEmpty(r.key)) return false;
                if(r.key == sourceKey) return true;
                if(string.IsNullOrEmpty(r.displayName)) return false;
                string other = BaseName(r.displayName);
                return other == name || other == copied;
            });
        }

        static readonly System.Text.RegularExpressions.Regex CopySuffix = new System.Text.RegularExpressions.Regex(@"_(WSR|EdgeFade(_\d+)?)( \d+)?$");

        // The name of the material that a World Shadow or Edge Fade file was made from. Only for looking up: a rule of such
        // a file must not reach the material it came from.
        static string CopiedName(string n)
        {
            n = BaseName(n);
            while(true)
            {
                string shorter = BaseName(CopySuffix.Replace(n, ""));
                if(shorter == n || shorter.Length == 0) return n;
                n = shorter;
            }
        }

        static string BaseName(string n)
        {
            if(string.IsNullOrEmpty(n)) return "";
            bool again = true;
            while(again)
            {
                again = false;
                foreach(string suffix in new[] { " (lilMCR Color)", "(Clone)", " (Clone)", " (Instance)", "_MCR" })
                    if(n.EndsWith(suffix)) { n = n.Substring(0, n.Length - suffix.Length).TrimEnd(); again = true; }
            }
            return n.Trim();
        }

        static System.Reflection.MethodInfo findSource;
        static bool findSourceLooked;

        static Material ConverterSource(Material m)
        {
            if(m == null) return null;
            if(!findSourceLooked)
            {
                findSourceLooked = true;
                foreach(var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = asm.GetType("liltoon_MCR.MacaronConverter", false);
                    if(t == null) continue;
                    findSource = t.GetMethod("FindSource", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                                             null, new[] { typeof(Material) }, null);
                    break;
                }
            }
            if(findSource == null) return null;
            try { return findSource.Invoke(null, new object[] { m }) as Material; }
            catch { return null; }
        }

        static string JobKey(Material m, CCCategory c)
        {
            Texture t = CCMaterials.MainTex(m);
            string tk = t == null ? "none:" + m.GetInstanceID() : t.GetInstanceID().ToString();
            Texture mask = CCMaterials.ToneMask(m);
            return (int)c + "|" + tk + "|" + CCMath.Hex(CCMaterials.MaterialTint(m)) + "|" + CCMaterials.Hsvg(m) + (mask != null ? "|" + mask.GetInstanceID() : "");
        }

        void AddToJob(List<CCTexJob> jobs, CCSlot s, CCCategory c, bool outfit)
        {
            CCCategory jc = c == CCCategory.EarTail ? CCCategory.Hair : c;
            string key = JobKey(s.material, jc);
            CCTexJob job = jobs.FirstOrDefault(j => j.key == key);
            if(job == null)
            {
                job = new CCTexJob
                {
                    key = key,
                    source = CCMaterials.MainTex(s.material),
                    tint = CCMaterials.MaterialTint(s.material),
                    hsvg = CCMaterials.Hsvg(s.material),
                    tone = CCMaterials.HasToneCorrection(s.material),
                    toneMask = CCMaterials.ToneMask(s.material),
                    category = jc,
                };
                if(!outfit && job.source == null) return;
                jobs.Add(job);
            }
            job.slots.Add(s);
            if(!job.parts.Contains(s.partPath)) job.parts.Add(s.partPath);
            job.meshArea += Mathf.Max(s.worldArea, 1e-6f);
        }

        // Decodes the material's main color into one texture: lilToon tone correction (HSVG) first, then the
        // main color multiply. Everything after this works on the decoded texture with a white tint.
        static void Decode(CCTexJob j)
        {
            if(j.source == null) return;
            j.toned = Decoded(j.source, j.tone ? j.hsvg : new Vector4(0f, 1f, 1f, 1f), j.toneMask, j.tint);
            j.tint = Color.white;
        }

        static RenderTexture Decoded(Texture source, Vector4 hsvg, Texture mask, Color tint)
        {
            Vector2Int size = CCGpu.OutputSize(source);
            RenderTexture rt = CCGpu.NewColorRT(size.x, size.y);
            Material m = CCGpu.Mat;
            m.SetVector("_HSVG", hsvg);
            m.SetTexture("_BaseTex", source);
            m.SetTexture("_HsvgMask", mask != null ? mask : Texture2D.whiteTexture);
            m.SetVector("_Tint", LinearTint(tint));
            Graphics.Blit(source, rt, m, CCGpu.PassDecode);
            return rt;
        }

        static void BakeLayers(CCTexJob j)
        {
            if(j.source == null || j.slots.Count == 0) return;
            Material m = j.slots[0].material;
            if(j.slots.Any(s => s.material != m)) return;
            if(m.HasProperty("_MainTex") && (m.GetTextureScale("_MainTex") != Vector2.one || m.GetTextureOffset("_MainTex") != Vector2.zero)) return;
            // The layer masks are read with the sampler of the main texture: the decoded copy takes over the original's.
            foreach(string n in new[] { "2nd", "3rd" })
            {
                if(!Has(m, "_UseMain" + n + "Tex") || m.GetFloat("_UseMain" + n + "Tex") < 0.5f) continue;
                if(!CanBakeLayer(m, n)) continue;
                Texture lt = m.GetTexture("_Main" + n + "Tex");
                Texture mask = Has(m, "_Main" + n + "BlendMask") ? m.GetTexture("_Main" + n + "BlendMask") : null;
                Material p = CCGpu.Mat;
                p.SetTexture("_LayerTex", lt != null ? lt : Texture2D.whiteTexture);
                Vector2 sc = lt != null ? m.GetTextureScale("_Main" + n + "Tex") : Vector2.one, of = lt != null ? m.GetTextureOffset("_Main" + n + "Tex") : Vector2.zero;
                p.SetVector("_LayerST", new Vector4(sc.x, sc.y, of.x, of.y));
                p.SetColor("_LayerColor", m.GetColor("_Color" + n));
                p.SetTexture("_LayerMask", mask != null ? mask : Texture2D.whiteTexture);
                p.SetFloat("_HasMask", mask != null ? 1f : 0f);
                p.SetFloat("_BlendMode", Has(m, "_Main" + n + "TexBlendMode") ? m.GetFloat("_Main" + n + "TexBlendMode") : 0f);
                p.SetVector("_Tint", LinearTint(j.tint));
                Vector2Int size = CCGpu.OutputSize(j.source);
                RenderTexture baked = CCGpu.NewColorRT(size.x, size.y);
                p.SetTexture("_BaseTex", j.Src);
                if(j.toned != null)
                {
                    j.toned.filterMode = j.source.filterMode;
                    j.toned.wrapModeU = j.source.wrapModeU;
                    j.toned.wrapModeV = j.source.wrapModeV;
                }
                Graphics.Blit(j.Src, baked, p, CCGpu.PassLayer);
                if(j.toned != null) CCGpu.Release(j.toned);
                j.toned = baked;
                j.tint = Color.white;
                j.bakedLayers.Add(n);
            }
        }

        static bool Has(Material m, string p) { return m.HasProperty(p); }

        // A lilToon 2nd / 3rd main layer can be folded into the main texture only when it is a static image
        // on the main UVs that blends as plain color: anything animated, projected or masked by mode stays live.
        static bool CanBakeLayer(Material m, string n)
        {
            string p = "_Main" + n;
            Func<string, bool> on = name => Has(m, name) && m.GetFloat(name) > 0.5f;
            bool projected = on(p + "Tex_UVMode") || on(p + "TexIsDecal") || on(p + "TexIsMSDF") || on(p + "TexIsLeftOnly") || on(p + "TexIsRightOnly")
                             || (Has(m, p + "TexAngle") && Mathf.Abs(m.GetFloat(p + "TexAngle")) > 1e-4f);
            bool animated = (Has(m, p + "Tex_ScrollRotate") && m.GetVector(p + "Tex_ScrollRotate") != Vector4.zero)
                            || (Has(m, p + "DissolveParams") && m.GetVector(p + "DissolveParams").x > 0.5f) || on("_AudioLink2Main" + n);
            bool shaded = (Has(m, p + "EnableLighting") && m.GetFloat(p + "EnableLighting") < 0.999f) || on(p + "Tex_Cull")
                          || (Has(m, p + "DistanceFade") && Mathf.Abs(m.GetVector(p + "DistanceFade").z) > 1e-4f)
                          || (Has(m, "_MCR_Main" + n + "TexHSVG") && m.GetVector("_MCR_Main" + n + "TexHSVG") != new Vector4(0f, 1f, 1f, 1f));
            return !projected && !animated && !shaded && !on(p + "TexAlphaMode");
        }

        // ---------------- Outfit analysis ----------------
        // 1. sample the decoded texture over the mesh coverage and find its color peaks
        // 2. drop peaks that are only blend edges between two others
        // 3. measure which peaks blend into each other in the texture
        // 4. split the mesh into connected pieces; each piece gets an anchor color (the one that explains most
        //    of the piece once its own lighter / darker versions are counted)
        // 5. a color that anchors a lot of mesh is a fabric of its own; other colors link to the color they
        //    shade, globally (families) and per piece (the anchor texture used when recoloring)
        // 6. small fittings (buttons, buckles…) are found from the piece size distribution

        static int AnalysisDim(int texSize) { return Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(texSize, 1) / 5), 128, 384); }

        static Vector2Int AnalysisDims(Texture t)
        {
            int d = AnalysisDim(Mathf.Max(t.width, t.height));
            float aspect = t.width / (float)Mathf.Max(1, t.height);
            return aspect >= 1f ? new Vector2Int(d, Mathf.Max(4, Mathf.RoundToInt(d / aspect))) : new Vector2Int(Mathf.Max(4, Mathf.RoundToInt(d * aspect)), d);
        }

        void AnalyzeOutfit(CCTexJob j)
        {
            if(j.source == null)
            {
                Vector3 lab = CCMath.SrgbToLab(j.tint);
                j.groups.Add(new CCGroup { lab = lab, frac = 1f, neutral = CCMath.IsNeutral(lab), metal = j.slots.Any(s => CCMaterials.IsMetallicMaterial(s.material)) && IsMetalColor(lab), effArea = j.meshArea });
                return;
            }

            Vector2Int ad = AnalysisDims(j.Src);
            var all = new CCUvMesh();
            foreach(var s in j.slots) CCMesh.AppendUv(all, s, vi => Vector4.one, vi => Vector4.one);
            RenderTexture cov = CCGpu.NewDataRT(ad.x, ad.y, true);
            CCGpu.Raster(all, cov, false);
            Color[] covPx = CCGpu.ReadData(cov);
            CCGpu.Release(cov);

            Color[] px = CCGpu.ReadColors(j.Src, ad.x, ad.y);
            var samples = new List<Vector3>();
            var weights = new List<float>();
            CCSampler.Gather(px, covPx, j.tint, 16384, samples, weights);
            if(samples.Count == 0) CCSampler.Gather(px, null, j.tint, 16384, samples, weights);
            List<CCCluster> clusters = CCPeaks.Find(samples, weights, new CCPeaks.Options { maxPeaks = 12, bandwidth = 0.035f, minShare = 0.002f }, out j.space);
            clusters = DropMixClusters(j.space, clusters);
            var keep = new List<CCCluster>();
            foreach(var c in clusters)
            {
                if((c.weight >= 0.004f && keep.Count < PaletteSize) || keep.Count == 0) { keep.Add(c); continue; }
                int best = ClosestTo(j.space, keep.Select(x => x.lab).ToList(), c.lab);
                var k = keep[best]; k.weight += c.weight; keep[best] = k;
            }
            bool metalMat = j.slots.Any(s => CCMaterials.IsMetallicMaterial(s.material));
            foreach(var c in keep)
                j.groups.Add(new CCGroup { lab = c.lab, frac = c.weight, neutral = CCMath.IsNeutral(c.lab), metal = metalMat && IsMetalColor(c.lab) });
            j.soft = Transitions(j, px, covPx);
            AnalyzePieces(j, px, ad);
        }

        static float Sq(float x) { return x * x; }

        // How strongly group q reads as a lighter / darker version of group p, 0..1.
        // Shading keeps chromaticity (the CCSpace yz axes) and moves along log-lightness (x axis), so the score
        // falls off with chromaticity distance, and with lightness distance beyond the span shading usually covers.
        // Colors that visibly blend into each other in the texture get a bonus. "local" is the looser test used
        // inside one mesh piece, where context makes the relation clearer.
        static float ShadeLink(CCTexJob j, int q, int p, bool local)
        {
            if(q == p) return 1f;
            CCGroup a = j.groups[q], b = j.groups[p];
            if(a.metal != b.metal) return 0f;
            Vector3 ea = j.space.Embed(a.lab), eb = j.space.Embed(b.lab);
            float chroma = new Vector2(ea.y - eb.y, ea.z - eb.z).magnitude;
            float light = Mathf.Abs(ea.x - eb.x);
            float cTol = local ? 0.10f : 0.065f, lSpan = local ? 0.55f : 0.35f;
            float s = Mathf.Exp(-Sq(chroma / cTol)) * Mathf.Exp(-Sq(Mathf.Max(0f, light - lSpan) / 0.25f));
            float blend = j.soft != null ? Mathf.Clamp01(Mathf.Max(j.soft[q, p], j.soft[p, q]) * 3f) : 0f;
            if(a.neutral && b.neutral)
            {
                // Two greys always agree in hue, so hue says nothing about whether one shades the other. Past
                // a modest lightness ratio (about 1.5x) they count as one ramp only where they actually blend
                // into each other; a white collar on a black dress meets it at a hard edge.
                float far = Mathf.InverseLerp(0.25f, 0.45f, light);
                s *= Mathf.Lerp(1f, Mathf.Clamp01((blend - 0.1f) / 0.4f), far);
            }
            if(a.neutral != b.neutral)
            {
                // Black / white / grey and a colored group pair up only when the colored one is faint; across
                // the whole texture (families) this is stricter than inside one piece.
                float cMax = Mathf.Max(CCMath.ToLch(a.lab).y, CCMath.ToLch(b.lab).y);
                s *= local ? Mathf.Clamp01(1f - (cMax - 0.035f) / 0.06f) : Mathf.Clamp01(1f - (cMax - 0.02f) / 0.03f);
            }
            return Mathf.Clamp01(s * (0.75f + 0.5f * blend));
        }

        const float LinkGlobal = 0.5f, LinkLocal = 0.4f;

        // follow[g, c]: inside a piece anchored on c, group g is a lighter / darker version of c.
        // Starts from the direct shade links, then grows along smooth blends: a group that is darker than the
        // anchor, not strongly colored, and blends smoothly into a group already in the set is part of the same
        // shading ramp (e.g. white fabric shaded through blue-grey into a deep hood interior). Printed details
        // have hard edges, so they do not blend and stay out.
        static bool[,] ShadeSets(CCTexJob j, List<Vector3> emb)
        {
            int G = j.groups.Count;
            var follow = new bool[G, G];
            for(int c = 0; c < G; c++)
            {
                for(int g = 0; g < G; g++) follow[g, c] = g == c || ShadeLink(j, g, c, true) >= LinkLocal;
                if(j.soft == null) continue;
                bool grew = true;
                while(grew)
                {
                    grew = false;
                    for(int g = 0; g < G; g++)
                    {
                        if(follow[g, c] || j.groups[g].metal != j.groups[c].metal) continue;
                        if(emb[g].x > emb[c].x + 0.05f || CCMath.ToLch(j.groups[g].lab).y > 0.10f) continue;
                        for(int x = 0; x < G; x++)
                        {
                            if(x == g || !follow[x, c]) continue;
                            if(Mathf.Max(j.soft[g, x], j.soft[x, g]) >= 0.08f) { follow[g, c] = true; grew = true; break; }
                        }
                    }
                }
            }
            return follow;
        }

        void AnalyzePieces(CCTexJob j, Color[] px, Vector2Int ad)
        {
            int G = j.groups.Count;
            var emb = j.groups.Select(g => j.space.Embed(g.lab)).ToList();
            float tr = CCMath.ToLinear(j.tint.r), tg = CCMath.ToLinear(j.tint.g), tb = CCMath.ToLinear(j.tint.b);
            var cache = new Dictionary<int, int>();
            Func<Vector2, int> groupAt = uv =>
            {
                int x = Mathf.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * ad.x), 0, ad.x - 1);
                int y = Mathf.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * ad.y), 0, ad.y - 1);
                int idx = y * ad.x + x, g;
                if(cache.TryGetValue(idx, out g)) return g;
                Color c = px[idx];
                g = c.a < 0.05f ? -1 : NearestEmbedded(emb, j.space.Embed(CCMath.LinearToLab(CCMath.ToLinear(c.r) * tr, CCMath.ToLinear(c.g) * tg, CCMath.ToLinear(c.b) * tb)));
                cache[idx] = g;
                return g;
            };

            // Per-piece area-weighted color histograms, sampled at four points per triangle.
            var pieces = new List<CCPiece>();
            var vertexPiece = new Dictionary<CCSlot, int[]>();
            var pieceBase = new Dictionary<CCSlot, int>();
            foreach(var s in j.slots)
            {
                if(!CCMesh.LoadGeometry(s)) continue;
                int count;
                int[] vp = CCMesh.Pieces(s, out count);
                vertexPiece[s] = vp;
                pieceBase[s] = pieces.Count;
                for(int p = 0; p < count; p++) pieces.Add(new CCPiece { slot = s, hist = new float[G] });
                var started = new bool[count];
                int[] t = s.triangles;
                Vector4 st = CCMesh.MainST(s.material);
                Vector2 sc = new Vector2(st.x, st.y), of = new Vector2(st.z, st.w);
                for(int i = 0; i + 2 < t.Length; i += 3)
                {
                    CCPiece pc = pieces[pieceBase[s] + vp[t[i]]];
                    Vector3 p0 = s.positions[t[i]], p1 = s.positions[t[i + 1]], p2 = s.positions[t[i + 2]];
                    float ar = Vector3.Cross(p1 - p0, p2 - p0).magnitude * 0.5f * (s.shownByDefault ? 1f : 0.05f);
                    pc.area += ar;
                    if(!started[vp[t[i]]]) { pc.bounds = new Bounds(p0, Vector3.zero); started[vp[t[i]]] = true; }
                    pc.bounds.Encapsulate(p0); pc.bounds.Encapsulate(p1); pc.bounds.Encapsulate(p2);
                    Vector2 u0 = Vector2.Scale(s.uvs[t[i]], sc) + of, u1 = Vector2.Scale(s.uvs[t[i + 1]], sc) + of, u2 = Vector2.Scale(s.uvs[t[i + 2]], sc) + of;
                    Vector2 cen = (u0 + u1 + u2) / 3f;
                    foreach(var uv in new[] { cen, (cen + u0) * 0.5f, (cen + u1) * 0.5f, (cen + u2) * 0.5f })
                    {
                        int g = groupAt(uv);
                        if(g >= 0) pc.hist[g] += ar * 0.25f;
                    }
                }
            }

            // Anchor: the piece's largest color, unless that color is the shaded side of another color present in
            // the piece (darker on the log-lightness axis and linked to it); then the lit color anchors, so a
            // mostly shadowed piece still anchors on its fabric color.
            var follow = ShadeSets(j, emb);
            foreach(var pc in pieces)
            {
                int top = -1; float topMass = 0f, total = 0f;
                for(int c = 0; c < G; c++) { total += pc.hist[c]; if(pc.hist[c] > topMass) { topMass = pc.hist[c]; top = c; } }
                if(top < 0) continue;
                int lit = top; float litL = emb[top].x;
                for(int c = 0; c < G; c++)
                {
                    if(c == top || pc.hist[c] < 0.15f * total || !follow[top, c]) continue;
                    if(emb[c].x > litL) { lit = c; litL = emb[c].x; }
                }
                pc.anchor = lit;
            }

            // Fabric: anchors at least 8% of the job's mesh.
            float jobArea = Mathf.Max(pieces.Sum(p => p.area), 1e-9f);
            var anchorArea = new float[G];
            foreach(var pc in pieces) if(pc.anchor >= 0) anchorArea[pc.anchor] += pc.area;
            for(int g = 0; g < G; g++) j.groups[g].fabric = anchorArea[g] / jobArea >= 0.08f;

            // Global shade links (families): biggest groups first, each non-fabric group joins the root group it
            // links to most strongly. A group may also join a smaller fabric when it is darker than that fabric
            // and blends into it: painted shading often covers more texture than the lit color it belongs to.
            for(int q = 0; q < G; q++) j.groups[q].parent = -1;
            for(int q = 0; q < G; q++)
            {
                if(j.groups[q].fabric) continue;
                int best = -1; float bs = LinkGlobal;
                for(int p = 0; p < G; p++)
                {
                    if(p == q) continue;
                    bool bigger = p < q && j.groups[p].parent < 0 && j.groups[q].frac <= j.groups[p].frac * 1.25f;
                    bool shadeOfFabric = j.groups[p].fabric && emb[q].x < emb[p].x && j.soft != null
                        && Mathf.Max(j.soft[q, p], j.soft[p, q]) >= 0.15f;
                    if(!bigger && !shadeOfFabric) continue;
                    float s = ShadeLink(j, q, p, false);
                    if(s > bs) { bs = s; best = p; }
                }
                j.groups[q].parent = best;
            }

            // Effective area: inside a piece, a color that follows the anchor counts toward the anchor.
            foreach(var g in j.groups) g.effArea = 0f;
            foreach(var pc in pieces)
                for(int g = 0; g < G; g++)
                {
                    if(pc.hist[g] <= 0f) continue;
                    int to = pc.anchor >= 0 && follow[g, pc.anchor] ? pc.anchor : g;
                    j.groups[to].effArea += pc.hist[g];
                }

            j.follow = follow;
            j.pieces = pieces;
            foreach(var pc in pieces) pc.fitting = false;
            FindFittings(pieces);
            j.ornamentArea = pieces.Where(p => p.fitting).Sum(p => p.area);

            // Anchor texture: r = anchor row, g = part column, b = piece column, a = coverage.
            Vector2Int ss = new Vector2Int(Mathf.Clamp(j.Src.width, 4, 2048), Mathf.Clamp(j.Src.height, 4, 2048));
            j.anchorRT = CCGpu.NewDataRT(ss.x, ss.y, true);
            var uvm = new CCUvMesh();
            foreach(var s in j.slots)
            {
                int[] vp; int pb;
                if(!vertexPiece.TryGetValue(s, out vp) || !pieceBase.TryGetValue(s, out pb)) continue;
                float part = (Mathf.Clamp(j.parts.IndexOf(s.partPath), 0, MaxParts - 1) + 0.5f) / MaxParts;
                CCMesh.AppendUv(uvm, s, vi =>
                {
                    CCPiece pc = pieces[pb + vp[vi]];
                    float row = pc.anchor >= 0 ? (pc.anchor + 0.5f) / PaletteSize : -1f;
                    return new Vector4(row, part, (Mathf.Min(pb + vp[vi], MaxPieces - 1) + 0.5f) / MaxPieces, 1f);
                }, vi => Vector4.one);
            }
            CCGpu.Raster(uvm, j.anchorRT, false);
            CCGpu.Dilate(j.anchorRT, 8, false);

            j.analysisPx = px;
            j.analysisDims = ad;
            RenderTexture prev = RenderTexture.active;
            RenderTexture small = RenderTexture.GetTemporary(ad.x, ad.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            try
            {
                small.filterMode = FilterMode.Point;
                Graphics.Blit(j.anchorRT, small);
                j.analysisAnchor = CCGpu.ReadData(small);
            }
            finally
            {
                RenderTexture.active = prev;
                ReleaseTemp(small);
            }
            if(uvm.Wraps) { CCGpu.Raster(uvm, j.anchorRT, false, true); CCGpu.Dilate(j.anchorRT, 8, false); }
        }

        // World bounds from the serialized local bounds: those of a renderer that is switched off are not kept up to date.
        static Bounds StaticBounds(Renderer r)
        {
            var smr = r as SkinnedMeshRenderer;
            Matrix4x4 m = (smr != null && smr.rootBone != null ? smr.rootBone : r.transform).localToWorldMatrix;
            Bounds local = r.localBounds;
            Vector3 e = local.extents, x = m.MultiplyVector(new Vector3(e.x, 0f, 0f)), y = m.MultiplyVector(new Vector3(0f, e.y, 0f)), z = m.MultiplyVector(new Vector3(0f, 0f, e.z));
            var half = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x), Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(m.MultiplyPoint3x4(local.center), half * 2f);
        }

        static Mesh WorldMesh(CCSlot s)
        {
            var m = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = s.positions;
            m.uv = s.uvs;
            m.SetTriangles(s.triangles, 0, false);
            return m;
        }

        // How much of each color the avatar actually shows. The outfit is drawn from six directions (front
        // weighted most) with its UVs as color; every visible pixel is looked up in the analysed texture and
        // counted for its color, or for the piece's anchor when it is that anchor's shading. Layers hidden under
        // other clothes, switched-off props and insides count little or nothing.
        void MeasureVisibility()
        {
            var jobs = outfitJobs.Where(j => j.analysisPx != null && j.groups.Count > 0).ToList();
            if(jobs.Count == 0) return;
            var drawn = new List<KeyValuePair<CCSlot, int>>();
            // The renderers of a target that is itself switched off cannot be drawn: their baked geometry is drawn instead,
            // so an outfit that starts hidden gets the colors it was given while it was shown.
            bool off = !root.activeInHierarchy;
            var baked = new Dictionary<CCSlot, Mesh>();
            bool any = false;
            Bounds b = new Bounds();
            for(int ji = 0; ji < jobs.Count; ji++)
                foreach(var s in jobs[ji].slots)
                {
                    if(s.renderer == null || !s.renderer.enabled || (off ? !s.shownByDefault || !CCMesh.LoadGeometry(s) : !s.renderer.gameObject.activeInHierarchy)) continue;
                    drawn.Add(new KeyValuePair<CCSlot, int>(s, ji));
                    Bounds rb = off ? StaticBounds(s.renderer) : s.renderer.bounds;
                    if(!any) { b = rb; any = true; } else b.Encapsulate(rb);
                }
            if(!any) return;
            var embedded = jobs.Select(j => j.groups.Select(q => j.space.Embed(q.lab)).ToList()).ToList();
            foreach(var j in jobs)
            {
                j.visible = new float[j.groups.Count];
                foreach(var pc in j.pieces) pc.visible = new float[j.groups.Count];
            }

            Vector3 fwd = frame != null ? frame.forward : Vector3.forward, up = frame != null ? frame.up : Vector3.up;
            Vector3 right = Vector3.Cross(up, fwd).normalized;
            var views = new[]
            {
                new KeyValuePair<Vector3, float>(fwd, 1f), new KeyValuePair<Vector3, float>((fwd + right).normalized, 0.8f),
                new KeyValuePair<Vector3, float>((fwd - right).normalized, 0.8f), new KeyValuePair<Vector3, float>(right, 0.55f),
                new KeyValuePair<Vector3, float>(-right, 0.55f), new KeyValuePair<Vector3, float>(-fwd, 0.6f),
            };
            const int N = 320;
            var rt = new RenderTexture(N, N, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            var read = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
            Material mat = CCGpu.Mat;
            float radius = b.extents.magnitude;
            var caches = jobs.Select(_ => new Dictionary<int, int>()).ToList();
            try
            {
                if(off) foreach(var kv in drawn) if(!baked.ContainsKey(kv.Key)) baked[kv.Key] = WorldMesh(kv.Key);
                foreach(var view in views)
                {
                    Vector3 eye = b.center + view.Key * radius * 2f;
                    Matrix4x4 v = Matrix4x4.TRS(eye, Quaternion.LookRotation(-view.Key, up), new Vector3(1f, 1f, -1f)).inverse;
                    // SetViewProjectionMatrices converts the projection for the graphics API itself: converted twice, the farthest surface wins.
                    Matrix4x4 p = Matrix4x4.Ortho(-radius, radius, -radius, radius, 0.01f, radius * 4f);
                    using(var cmd = new UnityEngine.Rendering.CommandBuffer())
                    {
                        cmd.SetRenderTarget(rt);
                        cmd.ClearRenderTarget(true, true, Color.clear);
                        cmd.SetViewProjectionMatrices(v, p);
                        foreach(var kv in drawn)
                        {
                            cmd.SetGlobalFloat("_CCJob", (kv.Value + 0.5f) / 64f);
                            cmd.SetGlobalVector("_CCUvST", CCMesh.MainST(kv.Key.material));
                            if(off) cmd.DrawMesh(baked[kv.Key], Matrix4x4.identity, mat, 0, CCGpu.PassVisible);
                            else cmd.DrawRenderer(kv.Key.renderer, mat, kv.Key.submesh, CCGpu.PassVisible);
                        }
                        Graphics.ExecuteCommandBuffer(cmd);
                    }
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0, 0, N, N), 0, 0);
                    read.Apply(false);
                    RenderTexture.active = prev;
                    Color[] px = read.GetPixels();
                    for(int i = 0; i < px.Length; i++)
                    {
                        if(px[i].a < 0.5f) continue;
                        int ji = Mathf.Clamp(Mathf.FloorToInt(px[i].b * 64f), 0, jobs.Count - 1);
                        CCTexJob j = jobs[ji];
                        Vector2Int ad = j.analysisDims;
                        int x = Mathf.Clamp((int)((px[i].r - Mathf.Floor(px[i].r)) * ad.x), 0, ad.x - 1);
                        int y = Mathf.Clamp((int)((px[i].g - Mathf.Floor(px[i].g)) * ad.y), 0, ad.y - 1);
                        int idx = y * ad.x + x, g;
                        if(!caches[ji].TryGetValue(idx, out g))
                        {
                            Color c = j.analysisPx[idx];
                            g = c.a < 0.05f ? -1 : NearestEmbedded(embedded[ji],
                                j.space.Embed(CCMath.LinearToLab(CCMath.ToLinear(c.r), CCMath.ToLinear(c.g), CCMath.ToLinear(c.b))));
                            caches[ji][idx] = g;
                        }
                        if(g < 0) continue;
                        Color an = j.analysisAnchor[idx];
                        int a = an.a > 0.5f && an.r >= 0f ? Mathf.Clamp(Mathf.FloorToInt(an.r * PaletteSize), 0, j.groups.Count - 1) : -1;
                        int to = a >= 0 && j.follow != null && j.follow[g, a] ? a : g;
                        j.visible[to] += view.Value;
                        int pi = Mathf.FloorToInt(an.b * MaxPieces);
                        if(an.a > 0.5f && pi >= 0 && pi < j.pieces.Count) j.pieces[pi].visible[to] += view.Value;
                    }
                }
            }
            finally
            {
                // The command buffer's SetRenderTarget can leave rt as the active target: never release the active one.
                if(RenderTexture.active == rt) RenderTexture.active = null;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(read);
                foreach(var m in baked.Values) UnityEngine.Object.DestroyImmediate(m);
            }
        }

        // Small fittings. Sorted from largest to smallest, garment panels make up the bulk of an outfit's
        // area; the pieces left in the tail after 92% of the area are candidates. A candidate counts as a
        // fitting when it is also compact and sits on a much larger piece (a button on a shirt, not a loose
        // accessory).
        void FindFittings(List<CCPiece> pieces)
        {
            float size = OutfitSize();
            float jobTotal = pieces.Sum(p => p.area);
            if(jobTotal <= 0f) return;
            // Pieces of (almost) the same area, such as the left and right half of a symmetric part, are taken as one
            // block: they are either all in the tail or none, so mirror pieces always get the same treatment and a
            // last-digit difference in area (the avatar moved, a build copy) cannot flip which one counts.
            var sorted = pieces.OrderByDescending(x => x.area).ToList();
            float acc = 0f;
            for(int i = 0; i < sorted.Count;)
            {
                int k = i;
                float block = 0f;
                while(k < sorted.Count && sorted[k].area >= sorted[i].area * 0.999f) { block += sorted[k].area; k++; }
                bool tail = acc >= 0.92f * jobTotal;
                acc += block;
                for(int m = i; m < k; m++)
                {
                    CCPiece p = sorted[m];
                    if(!tail) continue;
                    float extent = Mathf.Max(p.bounds.size.x, Mathf.Max(p.bounds.size.y, p.bounds.size.z)) / size;
                    if(extent > 0.08f) continue;
                    Bounds grown = p.bounds; grown.Expand(p.bounds.size.magnitude * 0.2f + size * 0.005f);
                    p.fitting = pieces.Any(o => o != p && o.area >= p.area * 5f && o.bounds.Intersects(grown));
                }
                i = k;
            }
        }

        static int NearestEmbedded(List<Vector3> emb, Vector3 e)
        {
            int best = 0; float bd = float.MaxValue;
            for(int i = 0; i < emb.Count; i++) { float d = (emb[i] - e).sqrMagnitude; if(d < bd) { bd = d; best = i; } }
            return best;
        }

        static float[,] Transitions(CCTexJob j, Color[] px, Color[] cov)
        {
            int G = j.groups.Count;
            var mix = new float[G, G];
            var count = new float[G];
            var labs = j.groups.Select(g => j.space.Embed(g.lab)).ToArray();
            Color lt = new Color(CCMath.ToLinear(j.tint.r), CCMath.ToLinear(j.tint.g), CCMath.ToLinear(j.tint.b));
            int step = Mathf.Max(1, px.Length / 40000);
            for(int i = 0; i < px.Length; i += step)
            {
                if(cov[i].a < 0.5f || px[i].a < 0.1f) continue;
                Vector3 p = j.space.Embed(CCMath.LinearToLab(CCMath.ToLinear(px[i].r) * lt.r, CCMath.ToLinear(px[i].g) * lt.g, CCMath.ToLinear(px[i].b) * lt.b));
                int a = -1, b = -1; float da = float.MaxValue, db = float.MaxValue;
                for(int g = 0; g < G; g++)
                {
                    float d = (p - labs[g]).sqrMagnitude;
                    if(d < da) { db = da; b = a; da = d; a = g; }
                    else if(d < db) { db = d; b = g; }
                }
                count[a] += 1f;
                if(b < 0) continue;
                Vector3 ab = labs[b] - labs[a];
                float len2 = ab.sqrMagnitude;
                if(len2 < 1e-6f) continue;
                float t = Vector3.Dot(p - labs[a], ab) / len2;
                if(t < 0.15f || t > 0.85f) continue;
                Vector3 perp = p - (labs[a] + ab * t);
                if(perp.sqrMagnitude > 0.2f * len2) continue;
                mix[a, b] += 1f; mix[b, a] += 1f;
            }
            var r = new float[G, G];
            for(int a = 0; a < G; a++)
                for(int b = 0; b < G; b++)
                    if(a != b) r[a, b] = mix[a, b] / Mathf.Max(1f, Mathf.Min(count[a], count[b]));
            return r;
        }

        static int ClosestTo(CCSpace space, List<Vector3> labs, Vector3 lab)
        {
            Vector3 e = space.Embed(lab);
            int best = 0; float bd = float.MaxValue;
            for(int i = 0; i < labs.Count; i++)
            {
                float dd = (space.Embed(labs[i]) - e).sqrMagnitude;
                if(dd < bd) { bd = dd; best = i; }
            }
            return best;
        }

        // Removes clusters that are only the blended edge between two larger clusters.
        static List<CCCluster> DropMixClusters(CCSpace space, List<CCCluster> cl)
        {
            var list = cl.OrderByDescending(c => c.weight).ToList();
            bool changed = true;
            while(changed)
            {
                changed = false;
                for(int c = list.Count - 1; c >= 0 && !changed; c--)
                {
                    Vector3 p = space.Embed(list[c].lab);
                    for(int a = 0; a < list.Count && !changed; a++)
                    {
                        if(a == c || list[a].weight < list[c].weight * 1.5f) continue;
                        for(int b = a + 1; b < list.Count; b++)
                        {
                            if(b == c || list[b].weight < list[c].weight * 1.5f) continue;
                            Vector3 A = space.Embed(list[a].lab), B = space.Embed(list[b].lab), ab = B - A;
                            float len2 = Vector3.Dot(ab, ab);
                            if(len2 < 0.01f) continue;
                            float t = Vector3.Dot(p - A, ab) / len2;
                            if(t < 0.12f || t > 0.88f) continue;
                            Vector3 perp = p - (A + ab * t);
                            if(perp.sqrMagnitude > 0.0006f + 0.02f * len2) continue;
                            int into = t < 0.5f ? a : b;
                            var x = list[into]; x.weight += list[c].weight; list[into] = x;
                            list.RemoveAt(c);
                            changed = true;
                            break;
                        }
                    }
                }
            }
            return list.OrderByDescending(c => c.weight).ToList();
        }

        float OutfitSize()
        {
            if(outfitSize > 0f) return outfitSize;
            bool any = false;
            Bounds all = new Bounds();
            foreach(var job in outfitJobs)
                foreach(var sl in job.slots)
                {
                    if(!CCMesh.LoadGeometry(sl) || sl.triangles == null) continue;
                    foreach(int v in sl.triangles)
                    {
                        if(!any) { all = new Bounds(sl.positions[v], Vector3.zero); any = true; }
                        else all.Encapsulate(sl.positions[v]);
                    }
                }
            outfitSize = any ? Mathf.Max(all.size.magnitude, 1e-4f) : 1f;
            return outfitSize;
        }

        static bool IsMetalColor(Vector3 lab)
        {
            Vector3 l = CCMath.ToLch(lab);
            bool gold = l.z > 45f && l.z < 110f && l.y < 0.14f;
            return CCMath.IsNeutral(lab) || gold;
        }

        // Families: root groups (no parent) are merged across textures when they are the same kind and close
        // in color; a family's area is the mesh area its groups explain.
        void BuildFamilies()
        {
            families.Clear();
            var roots = new List<KeyValuePair<CCTexJob, CCGroup>>();
            foreach(var j in outfitJobs)
                foreach(var g in j.groups)
                    if(g.parent < 0) roots.Add(new KeyValuePair<CCTexJob, CCGroup>(j, g));
            // A family's weight mixes its mesh area with how much of it is visible on the avatar (mostly the latter).
            float meshTotal = 0f, visTotal = 0f;
            foreach(var j in outfitJobs)
                for(int g = 0; g < j.groups.Count; g++)
                {
                    meshTotal += j.groups[g].effArea > 0f ? j.groups[g].effArea : j.groups[g].frac * j.meshArea;
                    if(j.visible != null) visTotal += j.visible[g];
                }
            Func<CCTexJob, CCGroup, float> areaOf = (j, g) =>
            {
                int idx = j.groups.IndexOf(g);
                float a = 0f, v = 0f;
                for(int k = 0; k < j.groups.Count; k++)
                {
                    if(k != idx && j.groups[k].parent != idx) continue;
                    CCGroup x = j.groups[k];
                    a += x.effArea > 0f ? x.effArea : x.frac * j.meshArea;
                    if(j.visible != null) v += j.visible[k];
                }
                float meshShare = meshTotal > 0f ? a / meshTotal : 0f;
                return visTotal > 0f ? 0.25f * meshShare + 0.75f * v / visTotal : meshShare;
            };
            roots.Sort((x, y) => areaOf(y.Key, y.Value).CompareTo(areaOf(x.Key, x.Value)));
            foreach(var kv in roots)
            {
                CCGroup g = kv.Value;
                float area = areaOf(kv.Key, g);
                CCFamily f = families.FirstOrDefault(x => x.neutral == g.neutral && x.metal == g.metal && x.fabric == g.fabric && (x.lab - g.lab).magnitude < 0.07f);
                if(f == null) { f = new CCFamily { lab = g.lab, neutral = g.neutral, metal = g.metal }; families.Add(f); }
                f.lab = (f.lab * f.area + g.lab * area) / Mathf.Max(f.area + area, 1e-9f);
                f.area += area;
                f.fabric |= g.fabric;
                f.groups.Add(g);
                g.family = f;
            }
            foreach(var j in outfitJobs)
                foreach(var g in j.groups)
                    if(g.parent >= 0) g.family = j.groups[g.parent].family;
            families.Sort((a, b) => b.area.CompareTo(a.area));
            float total = families.Sum(f => f.area);
            var seen = new HashSet<string>();
            foreach(var f in families)
            {
                f.area = total > 0f ? f.area / total : 0f;
                string k = CCMath.HexOfLab(f.lab); int n = 2;
                string key = k;
                while(!seen.Add(key)) key = k + "-" + (n++);
                f.key = key;
            }
        }

        public Color[] DetectedColors(CCOutfitSettings o)
        {
            AssignRoles(o);
            var result = new Color[CCPlan.Slots];
            var byArea = families.OrderByDescending(f => f.area).ToList();
            for(int r = 0; r < CCPlan.Slots; r++)
            {
                CCFamily f = families.Where(x => x.autoRole == (CCRole)r).OrderByDescending(x => x.area).FirstOrDefault();
                if(f == null) f = byArea.Count > r ? byArea[r] : byArea.FirstOrDefault();
                result[r] = f != null ? f.Source : Color.gray;
            }
            return result;
        }

        // Adjacency between families, from the color transitions measured while analysing the textures.
        float[,] FamilyAdjacency()
        {
            int n = families.Count;
            var adj = new float[n, n];
            var idx = new Dictionary<CCFamily, int>();
            for(int i = 0; i < n; i++) idx[families[i]] = i;
            foreach(var j in outfitJobs)
            {
                if(j.soft == null) continue;
                int G = j.groups.Count;
                for(int a = 0; a < G; a++)
                    for(int b = 0; b < G; b++)
                    {
                        if(a == b) continue;
                        CCFamily fa = j.groups[a].family, fb = j.groups[b].family;
                        if(fa == null || fb == null || fa == fb) continue;
                        int ia = idx[fa], ib = idx[fb];
                        adj[ia, ib] = Mathf.Max(adj[ia, ib], Mathf.Clamp01(j.soft[a, b] * 4f));
                    }
            }
            return adj;
        }

        int analyzeVersion, rolesVersion = -1;
        string rolesKey;
        static readonly Unity.Profiling.ProfilerMarker RoleMarker = new Unity.Profiling.ProfilerMarker("CC.AssignRoles.Core");

        public void AssignRoles(CCOutfitSettings o)
        {
            // streaks is nonserialized. Hair and outfit each have their own session.
            string key = JsonUtility.ToJson(o) + (o.streaks ? "|S1" : "|S0");
            if(rolesVersion == analyzeVersion && rolesKey == key) return;
            rolesKey = null;
            using(RoleMarker.Auto()) AssignRolesCore(o);
            rolesVersion = analyzeVersion;
            rolesKey = key;
        }

        // A family's color, and with it its key, moves a little when parts are shown, hidden or edited. A setting whose
        // key is gone goes to the closest family that no other setting has, within half the distance at which families merge.
        const float RematchDistance = 0.035f;

        public Dictionary<string, CCFamilyOverride> MatchOverrides(List<CCFamilyOverride> overrides)
        {
            var ov = new Dictionary<string, CCFamilyOverride>();
            if(overrides == null) return ov;
            foreach(var x in overrides) if(x != null && !string.IsNullOrEmpty(x.key)) ov[x.key] = x;
            if(ov.Count == 0) return ov;
            var free = families.Where(f => !ov.ContainsKey(f.key)).ToList();
            var lost = new List<KeyValuePair<CCFamilyOverride, Vector3>>();
            foreach(var x in ov.Values)
            {
                Color c;
                if(x.key.Length < 7 || families.Any(f => f.key == x.key) || !ColorUtility.TryParseHtmlString(x.key.Substring(0, 7), out c)) continue;
                lost.Add(new KeyValuePair<CCFamilyOverride, Vector3>(x, CCMath.SrgbToLab(c)));
            }
            while(free.Count > 0 && lost.Count > 0)
            {
                int bx = -1; CCFamily bf = null; float bd = RematchDistance;
                for(int i = 0; i < lost.Count; i++)
                    foreach(var f in free)
                    {
                        float d = (f.lab - lost[i].Value).magnitude;
                        if(d < bd) { bd = d; bx = i; bf = f; }
                    }
                if(bf == null) break;
                ov[bf.key] = lost[bx].Key;
                free.Remove(bf); lost.RemoveAt(bx);
            }
            return ov;
        }

        void AssignRolesCore(CCOutfitSettings o)
        {
            var ov = MatchOverrides(o.overrides);
            var palette = new Vector3[CCPlan.Slots];
            for(int r = 0; r < CCPlan.Slots; r++) palette[r] = CCMath.SrgbToLab(o.Get(r));

            foreach(var f in families)
            {
                f.autoRole = CCRole.Auto; f.role = CCRole.Auto; f.dyed = false;
                f.change = CCXfer.Identity; f.ornamentChange = CCXfer.Identity; f.target = f.lab;
            }

            var plan = new CCPlan(families, FamilyAdjacency(), palette, o);
            int[] free = plan.Solve(null);
            for(int i = 0; i < families.Count; i++) families[i].autoRole = plan.RoleOf(free[i]);

            int[] chosen = free;
            bool anyManual = families.Any(f => { CCFamilyOverride x; return ov.TryGetValue(f.key, out x) && (x.useColor || x.role != CCRole.Auto); });
            if(anyManual)
            {
                var fixedOpt = new int[families.Count];
                for(int i = 0; i < families.Count; i++)
                {
                    fixedOpt[i] = -1;
                    CCFamilyOverride x;
                    if(!ov.TryGetValue(families[i].key, out x)) continue;
                    if(x.useColor) fixedOpt[i] = CCPlan.Manual;
                    else if(x.role == CCRole.Lock) fixedOpt[i] = CCPlan.Locked;
                    else if(x.role != CCRole.Auto) fixedOpt[i] = (int)x.role;
                }
                plan.SetManualColors(families.Select(f => { CCFamilyOverride x; return ov.TryGetValue(f.key, out x) && x.useColor ? (Vector3?)CCMath.SrgbToLab(x.color) : null; }).ToArray());
                chosen = plan.Solve(fixedOpt);
            }

            dyeActive = false;
            for(int i = 0; i < families.Count; i++)
            {
                CCFamily f = families[i];
                int opt = chosen[i];
                CCFamilyOverride x;
                ov.TryGetValue(f.key, out x);
                if(opt == CCPlan.Manual && x != null)
                {
                    f.role = x.role == CCRole.Lock ? CCRole.Auto : x.role;
                    f.target = CCMath.SrgbToLab(x.color);
                    f.change = CCXfer.Between(f.lab, f.target, o.lightness);
                    f.ornamentChange = f.change;
                    continue;
                }
                f.role = plan.RoleOf(opt);
                if(opt == CCPlan.Locked) continue;
                f.target = plan.TargetOf(i, opt, chosen);
                f.dyed = f.neutral && opt < CCPlan.Slots;
                dyeActive |= f.dyed;
                float light = opt == CCPlan.StayNeutral ? 0f : o.lightness;
                f.change = CCXfer.Between(f.lab, f.target, light);

                bool manualRole = x != null && x.role != CCRole.Auto;
                int orn = manualRole ? 0 : o.ornamentMode;
                if((orn == 1 || orn == 2) && f.neutral && f.lab.x >= 0.6f && o.protectMetal && !o.streaks)
                {
                    // White and silver fittings (buttons, rivets, buckles) read as hardware: they keep their color.
                    f.ornamentChange = CCXfer.Identity;
                }
                else if(orn == 1 || orn == 2)
                {
                    // Other fittings take the accent color itself, at the accent's lightness, so a black bow
                    // becomes a real accent instead of a dark tint of it.
                    int slot = orn == 1 ? 2 : 3;
                    f.ornamentChange = CCXfer.Between(f.lab, palette[slot], Mathf.Max(o.lightness, 0.75f));
                }
                else if(orn == 3) f.ornamentChange = CCXfer.Identity;
                else f.ornamentChange = f.change;
            }
            BalanceParts(o, palette, ov);
        }

        // Part balancing. A pleasing outfit usually reads as roughly 60% main color, 30% second color and 10%
        // accent. When the Base family alone fills far more than that of what is visible and the Pair / Pop
        // colors are barely seen, whole secondary garments of the Base family (socks, shoes, a hat: anything
        // that is its own part of the avatar) take the Pair or Pop color instead. The garment showing the most
        // Base stays Base, and only the Base color and its shading on the moved garments change, so prints,
        // trims and line art on them stay as planned.
        public float BalancedShare { get; private set; }

        void BalanceParts(CCOutfitSettings o, Vector3[] palette, Dictionary<string, CCFamilyOverride> ov)
        {
            BalancedShare = 0f;
            foreach(var f in families) { f.pairAlt = f.change; f.popAlt = f.change; }
            foreach(var j in outfitJobs) foreach(var pc in j.pieces) pc.variant = pc.fitting ? 1 : 0;
            if(!o.balanceParts) return;

            // Visible amount per family and per (part, family).
            float total = 0f;
            var famVis = new Dictionary<CCFamily, float>();
            var partVis = new Dictionary<string, float>();
            CCFamily main = families.FirstOrDefault(f => f.role == CCRole.Base && !f.metal);
            if(main == null) return;
            CCFamilyOverride mo;
            if(ov.TryGetValue(main.key, out mo) && (mo.useColor || mo.role != CCRole.Auto)) return;
            foreach(var j in outfitJobs)
                foreach(var pc in j.pieces)
                {
                    if(pc.visible == null) continue;
                    for(int g = 0; g < pc.visible.Length; g++)
                    {
                        float v = pc.visible[g];
                        if(v <= 0f) continue;
                        total += v;
                        CCFamily f = j.groups[g].family;
                        if(f == null) continue;
                        float a; famVis.TryGetValue(f, out a); famVis[f] = a + v;
                        if(f == main && !pc.fitting && (o.keptParts == null || !o.keptParts.Contains(pc.slot.partPath)))
                        { partVis.TryGetValue(pc.slot.partPath, out a); partVis[pc.slot.partPath] = a + v; }
                    }
                }
            if(total <= 0f) return;
            Func<CCRole, float> share = role => families.Where(f => f.role == role).Sum(f => { float a; famVis.TryGetValue(f, out a); return a; }) / total;
            float baseShare = share(CCRole.Base), pairShare = share(CCRole.Pair), popShare = share(CCRole.Pop);
            if(o.streaks) { BalanceStrands(main, palette, total, baseShare, pairShare, popShare, o); return; }
            if(partVis.Count < 2) return;
            if(baseShare < 0.62f || (pairShare >= 0.2f && popShare >= 0.05f)) return;

            // Exposure: how much of a part's surface is actually seen. Layers worn under others (an inner shirt,
            // the scalp mesh under hair) are left alone: recoloring them would only show through gaps.
            var partArea = new Dictionary<string, float>();
            foreach(var j in outfitJobs)
                foreach(var pc in j.pieces)
                    if(pc.anchor >= 0 && pc.anchor < j.groups.Count && j.groups[pc.anchor].family == main && !pc.fitting)
                    { float a; partArea.TryGetValue(pc.slot.partPath, out a); partArea[pc.slot.partPath] = a + pc.area; }
            Func<string, float> exposure = p => { float a; return partArea.TryGetValue(p, out a) && a > 0f ? partVis[p] / a : 0f; };

            // Candidates: every part showing Base except the one showing the most.
            var parts = partVis.OrderByDescending(kv => kv.Value).ToList();
            float mainExposure = exposure(parts[0].Key);
            var cand = parts.Skip(1).Where(kv => exposure(kv.Key) >= 0.35f * mainExposure)
                .Select(kv => new KeyValuePair<string, float>(kv.Key, kv.Value / total)).Where(kv => kv.Value >= 0.005f).ToList();
            var toPair = new HashSet<string>();
            var toPop = new HashSet<string>();
            float b = baseShare;

            // Pop first, as it needs a small part: the one bringing Pop closest to 10%, at most 15%.
            if(popShare < 0.05f)
            {
                var pick = cand.Where(kv => popShare + kv.Value <= 0.15f && b - kv.Value >= 0.45f)
                               .OrderBy(kv => Mathf.Abs(popShare + kv.Value - 0.1f)).Take(1).ToList();
                foreach(var kv in pick) { toPop.Add(kv.Key); popShare += kv.Value; b -= kv.Value; }
            }
            // Pair: the largest remaining parts first, toward 30%, never past 40%, keeping Base at 45% or more.
            if(pairShare < 0.2f)
                foreach(var kv in cand.Where(kv => !toPop.Contains(kv.Key)).OrderByDescending(kv => kv.Value))
                {
                    if(pairShare >= 0.25f) break;
                    if(pairShare + kv.Value > 0.4f || b - kv.Value < 0.45f) continue;
                    toPair.Add(kv.Key); pairShare += kv.Value; b -= kv.Value;
                }
            if(toPair.Count == 0 && toPop.Count == 0) return;

            float light = 1f;
            main.pairAlt = CCXfer.Between(main.lab, palette[1], light);
            main.popAlt = CCXfer.Between(main.lab, palette[2], light);
            foreach(var j in outfitJobs)
                foreach(var pc in j.pieces)
                {
                    if(pc.fitting || pc.anchor < 0 || pc.anchor >= j.groups.Count || j.groups[pc.anchor].family != main) continue;
                    if(toPair.Contains(pc.slot.partPath)) pc.variant = 2;
                    else if(toPop.Contains(pc.slot.partPath)) pc.variant = 3;
                }
            BalancedShare = baseShare - b;
        }

        // Automatic hair streaks. The unit is a strand (a separate piece of a hair mesh), paired with its mirror
        // image so both sides match. Only thin strands qualify: no bigger than the median strand, and a pair
        // showing at most 3% of the visible hair. The biggest piece of every hair part and strands mostly hidden
        // under others stay Base. The thinnest go to the Pop color (toward 5%, at most 7%), the next ones to the
        // Pair color (toward 5%, at most 7%).
        void BalanceStrands(CCFamily main, Vector3[] palette, float total, float baseShare, float pairShare, float popShare, CCOutfitSettings o)
        {
            var mine = new List<CCPiece>();
            var vis = new Dictionary<CCPiece, float>();
            foreach(var j in outfitJobs)
                foreach(var pc in j.pieces)
                {
                    if(pc.fitting || pc.visible == null || pc.anchor < 0 || pc.anchor >= j.groups.Count || j.groups[pc.anchor].family != main) continue;
                    if(o.keptParts != null && o.keptParts.Contains(pc.slot.partPath)) continue;
                    float v = 0f;
                    for(int g = 0; g < pc.visible.Length; g++) if(j.groups[g].family == main) v += pc.visible[g];
                    if(v <= 0f) continue;
                    mine.Add(pc); vis[pc] = v;
                }
            if(mine.Count < 2) return;
            var biggest = new HashSet<CCPiece>(mine.GroupBy(p => p.slot.partPath).Select(g => g.OrderByDescending(p => vis[p]).First()));
            var exposures = mine.Select(p => vis[p] / Mathf.Max(p.area, 1e-9f)).OrderBy(x => x).ToList();
            float median = exposures[exposures.Count / 2];
            var areas = mine.Select(p => p.area).OrderBy(x => x).ToList();
            float thin = areas[areas.Count / 2];
            var pool = mine.Where(p => !biggest.Contains(p) && p.area <= thin * 1.05f && vis[p] / Mathf.Max(p.area, 1e-9f) >= 0.5f * median).ToList();

            // Mirror pairs across the avatar's center.
            Vector3 right = frame.right;
            float cx = mine.Average(p => Vector3.Dot(p.bounds.center, right));
            var groups = new List<List<CCPiece>>();
            var used = new HashSet<CCPiece>();
            foreach(var p in pool.OrderByDescending(p => vis[p]))
            {
                if(used.Contains(p)) continue;
                used.Add(p);
                var g = new List<CCPiece> { p };
                Vector3 m = p.bounds.center;
                float side = Vector3.Dot(m, right);
                m = m - right * side + right * (2f * cx - side);
                float tol = 0.15f * Mathf.Max(p.bounds.size.magnitude, 1e-4f);
                CCPiece twin = pool.Where(q => !used.Contains(q) && (q.bounds.center - m).magnitude < tol && q.area > 0.7f * p.area && q.area < 1.4f * p.area)
                                   .OrderBy(q => (q.bounds.center - m).magnitude).FirstOrDefault();
                if(twin != null) { used.Add(twin); g.Add(twin); }
                groups.Add(g);
            }
            Func<List<CCPiece>, float> gv = g => g.Sum(p => vis[p]) / total;
            groups = groups.Where(g => gv(g) <= 0.03f).ToList();
            var toPop = new HashSet<CCPiece>();
            var toPair = new HashSet<CCPiece>();
            float b = baseShare, popAdded = 0f, pairAdded = 0f;
            foreach(var g in groups.OrderBy(gv))
            {
                if(popAdded >= 0.05f) break;
                float v = gv(g);
                if(popAdded + v > 0.07f) continue;
                foreach(var p in g) toPop.Add(p);
                popAdded += v; b -= v;
            }
            foreach(var g in groups.Where(g => !g.Any(toPop.Contains)).OrderBy(gv))
            {
                if(pairAdded >= 0.05f) break;
                float v = gv(g);
                if(pairAdded + v > 0.07f) continue;
                foreach(var p in g) toPair.Add(p);
                pairAdded += v; b -= v;
            }
            if(toPop.Count == 0 && toPair.Count == 0) return;
            main.pairAlt = CCXfer.Between(main.lab, palette[1], 1f);
            main.popAlt = CCXfer.Between(main.lab, palette[2], 1f);
            foreach(var p in toPair) p.variant = 2;
            foreach(var p in toPop) p.variant = 3;
            BalancedShare = baseShare - b;
        }

        static Vector3 TintedNeutral(Vector3 grey, Vector3 setColor, float strength)
        {
            Vector3 s = CCMath.ToLch(setColor);
            float room = 1f - Mathf.Clamp01(Mathf.Abs(grey.x - 0.55f) / 0.45f) * 0.6f;
            float c = Mathf.Min(Mathf.Max(s.y, 0.08f) * strength * 1.1f, 0.15f) * room;
            float h = s.z * Mathf.Deg2Rad;
            return new Vector3(grey.x, grey.y + c * Mathf.Cos(h), grey.z + c * Mathf.Sin(h));
        }

        static Vector3 DyedTarget(Vector3 baseLab, Vector3 setColor, float keep)
        {
            Vector3 s = CCMath.ToLch(setColor);
            float L = Mathf.Lerp(s.x, baseLab.x, keep);
            float room = 1f - Mathf.Clamp01((Mathf.Abs(L - 0.6f) - 0.2f) / 0.4f) * 0.7f;
            float c = s.y * Mathf.Lerp(1f, room, keep);
            return CCMath.FromLch(new Vector3(L, c, s.z));
        }

        // Chooses, for every color family, one palette slot (or "stay neutral" for black / white / grey)
        // by minimising one cost over the whole outfit: lightness fit, preserved contrast between adjacent
        // families, families staying distinguishable, palette structure, and how much neutrals take part.
        class CCPlan
        {
            public const int Slots = 4;
            public const int StayNeutral = 4;
            public const int Locked = 5;
            public const int Manual = 6;
            const float SameSlotKeep = 0.85f;

            readonly List<CCFamily> fams;
            readonly float[,] adj;
            readonly Vector3[] palette;
            readonly CCOutfitSettings o;
            readonly int n;
            readonly float[] area;
            readonly float total;
            readonly bool[] lockedAuto;
            readonly List<float> coloredAreas = new List<float>(), anyAreas = new List<float>();
            readonly int bigOnes;
            readonly float colored;
            readonly Pair[] pairs;

            // What Cost needs of families i < j that no assignment changes.
            struct Pair { public float weight, gap, w, dSrc, sep; }

            Vector3?[] manualColor;

            public CCPlan(List<CCFamily> families, float[,] adjacency, Vector3[] palette, CCOutfitSettings o)
            {
                fams = families; adj = adjacency; this.palette = palette; this.o = o;
                n = fams.Count;
                area = fams.Select(f => f.area).ToArray();
                lockedAuto = new bool[n];
                for(int i = 0; i < n; i++)
                {
                    CCFamily f = fams[i];
                    lockedAuto[i] = (f.metal && o.protectMetal) || (o.protectSkin && !f.neutral && CCMath.IsSkinLike(f.lab));
                }
                total = Mathf.Max(Enumerable.Range(0, n).Where(i => !lockedAuto[i]).Sum(i => area[i]), 1e-6f);
                manualColor = new Vector3?[n];
                float u = Mathf.Clamp01(o.neutralUse);
                for(int i = 0; i < n; i++)
                {
                    if(lockedAuto[i]) continue;
                    if(!fams[i].neutral) coloredAreas.Add(area[i]);
                    if(!fams[i].neutral || u >= 0.05f) anyAreas.Add(area[i]);
                    if(area[i] >= 0.01f && (!fams[i].neutral || u > 0.3f)) bigOnes++;
                }
                coloredAreas.Sort((x, y) => y.CompareTo(x));
                anyAreas.Sort((x, y) => y.CompareTo(x));
                // Colored area counts by how colorful it is: faint tints barely carry a palette color.
                for(int i = 0; i < n; i++)
                    if(!lockedAuto[i] && !fams[i].neutral) colored += area[i] * Mathf.Clamp01(CCMath.ToLch(fams[i].lab).y / 0.08f);
                pairs = new Pair[n * (n - 1) / 2];
                for(int i = 0, k = 0; i < n; i++)
                    for(int j = i + 1; j < n; j++, k++)
                    {
                        float pair = Mathf.Sqrt(area[i] * area[j]);
                        pairs[k] = new Pair
                        {
                            weight = pair,
                            gap = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.015f, 0.06f, ChromaGap(fams[i].lab, fams[j].lab))),
                            w = pair * (adj[i, j] + adj[j, i]),
                            dSrc = fams[i].lab.x - fams[j].lab.x,
                            sep = Mathf.Min((fams[i].lab - fams[j].lab).magnitude, 0.10f),
                        };
                    }
            }

            public void SetManualColors(Vector3?[] colors) { manualColor = colors; }

            public CCRole RoleOf(int opt)
            {
                if(opt >= 0 && opt < Slots) return (CCRole)opt;
                if(opt == Locked) return CCRole.Lock;
                return CCRole.Auto;
            }

            bool Allowed(int i, int opt)
            {
                if(opt == StayNeutral) return fams[i].neutral;
                if(opt < Slots && fams[i].neutral && o.neutralUse < 0.05f) return false;
                return opt < Slots;
            }

            float[] SlotMeanL(int[] a)
            {
                var sum = new float[Slots]; var w = new float[Slots];
                for(int i = 0; i < n; i++) if(a[i] < Slots) { sum[a[i]] += fams[i].lab.x * area[i]; w[a[i]] += area[i]; }
                for(int s = 0; s < Slots; s++) sum[s] = w[s] > 0f ? sum[s] / w[s] : palette[s].x;
                return sum;
            }

            public Vector3 TargetOf(int i, int opt, int[] a)
            {
                CCFamily f = fams[i];
                if(opt == StayNeutral) return TintedNeutral(f.lab, palette[NeighborSlot(i, a)], o.neutralTint);
                if(opt >= Slots) return f.lab;
                float meanL = SlotMeanL(a)[opt];
                Vector3 p = palette[opt];
                float L = Mathf.Clamp(p.x + (f.lab.x - meanL) * SameSlotKeep, 0.03f, 0.97f);
                Vector3 t = new Vector3(L, p.y, p.z);
                return f.neutral ? DyedTarget(f.lab, t, o.dyeLight) : t;
            }

            // A neutral that stays neutral is tinted toward the slot of its most adjacent colored neighbor.
            int NeighborSlot(int i, int[] a)
            {
                int best = 0; float bw = 0f;
                for(int k = 0; k < n; k++)
                {
                    if(k == i || a[k] >= Slots) continue;
                    float w = adj[i, k] + adj[k, i] + 0.05f * area[k];
                    if(w > bw) { bw = w; best = a[k]; }
                }
                return best;
            }

            Vector3 ResultOf(int i, int[] a, float[] meanL)
            {
                int opt = a[i];
                CCFamily f = fams[i];
                if(opt == Manual && manualColor[i].HasValue) { Vector3 m = manualColor[i].Value; m.x = Mathf.Lerp(f.lab.x, m.x, o.lightness); return m; }
                if(opt >= Slots) return f.lab;
                Vector3 p = palette[opt];
                float L = Mathf.Clamp(p.x + (f.lab.x - meanL[opt]) * SameSlotKeep, 0.03f, 0.97f);
                if(f.neutral) L = Mathf.Lerp(L, f.lab.x, o.dyeLight);
                return new Vector3(Mathf.Lerp(f.lab.x, L, o.lightness), p.y, p.z);
            }

            // Difference in hue / chroma only (lightness ignored): shades of one color can share a slot,
            // different colors should not.
            static float ChromaGap(Vector3 x, Vector3 y)
            {
                float fx = CCMath.Floor(Mathf.Max(x.x, 0f)), fy = CCMath.Floor(Mathf.Max(y.x, 0f));
                float da = x.y / fx - y.y / fy, db = x.z / fx - y.z / fy;
                return Mathf.Sqrt(da * da + db * db) * 0.6f;
            }

            float Cost(int[] a)
            {
                float[] meanL = SlotMeanL(a);
                var res = new Vector3[n];
                for(int i = 0; i < n; i++) res[i] = ResultOf(i, a, meanL);
                float e = 0f;
                var share = new float[Slots];
                float u = Mathf.Clamp01(o.neutralUse);
                for(int i = 0; i < n; i++)
                {
                    float ai = area[i];
                    if(a[i] < Slots)
                    {
                        share[a[i]] += lockedAuto[i] ? 0f : ai;
                        e += 0.5f * ai * Mathf.Abs(fams[i].lab.x - palette[a[i]].x);
                        if(fams[i].neutral) e += 0.8f * ai * (1f - u);
                    }
                    else if(a[i] == StayNeutral) e += 0.8f * ai * u;
                }
                for(int i = 0, k = 0; i < n; i++)
                    for(int j = i + 1; j < n; j++, k++)
                    {
                        float pair = pairs[k].weight;
                        // Distinct colors sharing one slot lose the outfit's color structure.
                        if(a[i] == a[j] && a[i] < Slots)
                            e += 1.5f * pair * pairs[k].gap;
                        // Adjacent colors keep their light / dark relation.
                        float w = pairs[k].w;
                        if(w > 0f)
                        {
                            float dSrc = pairs[k].dSrc, dRes = res[i].x - res[j].x;
                            e += 0.5f * w * (dSrc - dRes) * (dSrc - dRes);
                            if(Mathf.Abs(dSrc) > 0.06f && dSrc * dRes < 0f) e += 0.1f * w;
                        }
                        // Colors that could be told apart still can.
                        e += 2f * pair * Mathf.Max(0f, pairs[k].sep - (res[i] - res[j]).magnitude);
                    }
                // Palette structure: Base should carry the largest area and Pair the second largest. A neutral
                // counts for this only when the colored parts alone are too small to carry the base.
                var ranked = colored / total >= 0.35f ? coloredAreas : anyAreas;
                float first = ranked.Count > 0 ? ranked[0] : 0f, second = ranked.Count > 1 ? ranked[1] : 0f;
                e += 1.5f * Mathf.Max(0f, 0.35f - share[0] / total);
                e += 2.0f * Mathf.Max(0f, first - share[0]) / total;
                e += 1.0f * Mathf.Max(0f, second - share[1]) / total;
                for(int s = 1; s < Slots; s++) e += 0.8f * Mathf.Max(0f, share[s] - share[0]) / total;
                // One slot swallowing almost everything hides the rest of the palette; Pair ranks above Pop / Detail.
                e += 0.8f * Mathf.Max(0f, share[0] / total - 0.6f);
                e += 0.4f * (Mathf.Max(0f, share[2] - share[1]) + Mathf.Max(0f, share[3] - share[1])) / total;
                // Pop and Detail are accents: they should stay small.
                e += 1.0f * Mathf.Max(0f, share[2] / total - 0.2f);
                e += 1.0f * Mathf.Max(0f, share[3] / total - 0.12f);
                for(int s = 0; s < Mathf.Min(Slots, bigOnes); s++) if(share[s] <= 0f) e += 0.12f * (1f - 0.2f * s);
                return e;
            }

            int NearestSlotByL(int i)
            {
                int best = 0; float bd = float.MaxValue;
                for(int s = 0; s < Slots; s++) { float d = Mathf.Abs(fams[i].lab.x - palette[s].x); if(d < bd) { bd = d; best = s; } }
                return best;
            }

            int[] Start(int kind, int[] fixedOpt)
            {
                var a = new int[n];
                var order = Enumerable.Range(0, n).OrderByDescending(i => area[i]).ToList();
                int next = kind == 2 ? 1 : 0;
                bool baseTaken = false;
                foreach(int i in order)
                {
                    if(fixedOpt != null && fixedOpt[i] >= 0) { a[i] = fixedOpt[i]; continue; }
                    if(lockedAuto[i]) { a[i] = Locked; continue; }
                    CCFamily f = fams[i];
                    if(f.neutral)
                    {
                        if(kind == 2 && !baseTaken && Allowed(i, 0)) { a[i] = 0; baseTaken = true; }
                        else a[i] = StayNeutral;
                        continue;
                    }
                    if(kind == 1) { a[i] = NearestSlotByL(i); continue; }
                    a[i] = next < Slots ? next++ : NearestSlotByL(i);
                }
                return a;
            }

            public int[] Solve(int[] fixedOpt)
            {
                int[] best = null; float lowest = float.MaxValue;
                for(int kind = 0; kind < 3; kind++)
                {
                    int[] a = Start(kind, fixedOpt);
                    float c = Descend(a, fixedOpt);
                    if(c < lowest - 1e-7f) { lowest = c; best = a; }
                }
                return best ?? new int[n];
            }

            float Descend(int[] a, int[] fixedOpt)
            {
                float cur = Cost(a);
                var order = Enumerable.Range(0, n).OrderByDescending(i => area[i]).ToList();
                for(int round = 0; round < 3; round++)
                {
                    bool moved = true;
                    for(int sweep = 0; sweep < 30 && moved; sweep++)
                    {
                        moved = false;
                        foreach(int i in order)
                        {
                            if(lockedAuto[i] || (fixedOpt != null && fixedOpt[i] >= 0)) continue;
                            int keep = a[i];
                            for(int opt = 0; opt <= StayNeutral; opt++)
                            {
                                if(opt == keep || !Allowed(i, opt)) continue;
                                a[i] = opt;
                                float c = Cost(a);
                                if(c < cur - 1e-7f) { cur = c; keep = opt; moved = true; }
                            }
                            a[i] = keep;
                        }
                    }
                    bool swapped = false;
                    var top = order.Where(i => a[i] < Slots && !lockedAuto[i] && (fixedOpt == null || fixedOpt[i] < 0)).Take(6).ToList();
                    for(int x = 0; x < top.Count; x++)
                        for(int y = x + 1; y < top.Count; y++)
                        {
                            int i = top[x], j = top[y];
                            if(a[i] == a[j]) continue;
                            int t = a[i]; a[i] = a[j]; a[j] = t;
                            float c = Cost(a);
                            if(c < cur - 1e-7f) { cur = c; swapped = true; }
                            else { a[j] = a[i]; a[i] = t; }
                        }
                    if(!swapped) break;
                }
                return cur;
            }
        }

        // Lashes and brows keep their colors.
        static bool IsRecolored(CCTexJob j) { return j.category != CCCategory.Lash && j.category != CCCategory.Brow; }

        void AnalyzeHair()
        {
            var hairSlots = hairJobs.Where(j => j.category == CCCategory.Hair).SelectMany(j => j.slots).ToList();
            Vector3 c = frame.HasHead ? frame.headCenter : Vector3.zero;
            Vector3 right = frame.right, up = frame.up, fwd = frame.forward;
            if(!frame.HasHead)
            {
                var all = hairSlots.Where(s => s.positions != null && s.positions.Length > 0).SelectMany(s => s.positions).ToList();
                if(all.Count > 0)
                {
                    var b = new Bounds(all[0], Vector3.zero);
                    foreach(var p in all) b.Encapsulate(p);
                    c = b.center + up * b.extents.y * 0.5f;
                }
            }
            var ys = new List<float>(); var xs = new List<float>(); var zs = new List<float>();
            float headR = frame.HasHead ? frame.headSize * 0.9f : 0f;
            var tip = new Dictionary<CCSlot, float[]>();
            int hairVerts = hairSlots.Sum(s => s.positions != null ? s.triangles.Distinct().Count() : 0);
            var globalD = new List<float>();
            foreach(var s in hairSlots)
            {
                if(s.positions == null || s.triangles.Length == 0) continue;
                foreach(int vi in s.triangles.Distinct())
                {
                    Vector3 p = s.positions[vi] - c;
                    ys.Add(Vector3.Dot(p, up));
                    xs.Add(Mathf.Abs(Vector3.Dot(p, right)));
                    zs.Add(Mathf.Abs(Vector3.Dot(p, fwd)));
                    globalD.Add(Mathf.Max(0f, p.magnitude - headR));
                }
            }
            float yLo = Percentile(ys, 0.02f, -0.1f), yHi = Percentile(ys, 0.98f, 0.1f);
            if(yHi - yLo < 1e-3f) { yLo -= 0.05f; yHi += 0.05f; }
            float xHi = Mathf.Max(Percentile(xs, 0.98f, 0.1f), 1e-3f), zHi = Mathf.Max(Percentile(zs, 0.98f, 0.1f), 1e-3f);
            float dLo = Percentile(globalD, 0.02f, 0f), dHi = Mathf.Max(Percentile(globalD, 0.98f, 0.1f), dLo + 1e-3f);
            foreach(var s in hairSlots)
            {
                if(s.positions == null || s.triangles.Length == 0) continue;
                int pieces;
                int[] vp = CCMesh.Pieces(s, out pieces);
                var pMin = Enumerable.Repeat(float.MaxValue, pieces).ToArray();
                var pMax = Enumerable.Repeat(float.MinValue, pieces).ToArray();
                var pCount = new int[pieces];
                var verts = s.triangles.Distinct().ToArray();
                foreach(int vi in verts)
                {
                    float d = (s.positions[vi] - c).magnitude;
                    int p = vp[vi];
                    pMin[p] = Mathf.Min(pMin[p], d); pMax[p] = Mathf.Max(pMax[p], d);
                    pCount[p]++;
                }
                var t = new float[s.positions.Length];
                foreach(int vi in verts)
                {
                    int p = vp[vi];
                    float d = (s.positions[vi] - c).magnitude;
                    float global = Mathf.InverseLerp(dLo, dHi, Mathf.Max(0f, d - headR));
                    bool strand = pMax[p] - pMin[p] > 0.02f && pCount[p] < hairVerts * 0.5f;
                    float local = strand ? Mathf.InverseLerp(pMin[p], pMax[p], d) : global;
                    float w = strand ? Mathf.Clamp01((pMax[p] - pMin[p]) / 0.08f) : 0f;
                    t[vi] = Mathf.Lerp(global, local, w * 0.8f);
                }
                tip[s] = t;
            }

            var partAttr = new Dictionary<CCSlot, Vector3[]>();
            foreach(var s in hairJobs.Where(IsRecolored).SelectMany(j => j.slots))
            {
                if(s.positions == null || s.triangles.Length == 0 || partAttr.ContainsKey(s)) continue;
                int n = CCMesh.IslandCount(s);
                var q = new Vector3[s.positions.Length];
                if(n > 0)
                {
                    var mn = Enumerable.Repeat(Vector3.one * float.MaxValue, n).ToArray();
                    var mx = Enumerable.Repeat(Vector3.one * float.MinValue, n).ToArray();
                    Func<int, Vector3> proj = vi => { Vector3 p = s.positions[vi] - c; return new Vector3(Vector3.Dot(p, right), Vector3.Dot(p, up), Vector3.Dot(p, fwd)); };
                    for(int t = 0; t < s.triIsland.Length; t++)
                    {
                        int p = s.triIsland[t];
                        for(int k = 0; k < 3; k++) { Vector3 v = proj(s.triangles[t * 3 + k]); mn[p] = Vector3.Min(mn[p], v); mx[p] = Vector3.Max(mx[p], v); }
                    }
                    for(int t = 0; t < s.triIsland.Length; t++)
                    {
                        int p = s.triIsland[t];
                        Vector3 mid = (mn[p] + mx[p]) * 0.5f, half = Vector3.Max((mx[p] - mn[p]) * 0.5f, Vector3.one * 1e-5f);
                        for(int k = 0; k < 3; k++)
                        {
                            int vi = s.triangles[t * 3 + k];
                            Vector3 v = proj(vi);
                            q[vi] = new Vector3(Mathf.Clamp((v.x - mid.x) / half.x, -1f, 1f),
                                                Mathf.Clamp01((v.y - mn[p].y) / (half.y * 2f)),
                                                Mathf.Clamp(-(v.z - mid.z) / half.z, -1f, 1f));
                        }
                    }
                }
                partAttr[s] = q;
            }

            foreach(var j in hairJobs)
            {
                if(!IsRecolored(j)) continue;
                Vector2Int size = AttrDims(j.Src);
                j.attrC = CCGpu.NewDataRT(size.x, size.y);
                var uvc = new CCUvMesh();
                foreach(var s in j.slots)
                {
                    Vector3[] q;
                    if(!partAttr.TryGetValue(s, out q)) continue;
                    CCMesh.AppendUv(uvc, s, vi => new Vector4(q[vi].x, q[vi].y, q[vi].z, 1f), vi => new Vector4(0, 0, 0, 1));
                }
                CCGpu.Raster(uvc, j.attrC, false, true);
                CCGpu.Dilate(j.attrC, 6, true);

                j.attrA = CCGpu.NewDataRT(size.x, size.y);
                j.attrB = CCGpu.NewDataRT(size.x, size.y);
                var uvm = new CCUvMesh();
                foreach(var s in j.slots)
                {
                    bool ear = Category(s.material) == CCCategory.EarTail;
                    CCSlot slot = s;
                    CCMesh.AppendUv(uvm, s,
                        vi =>
                        {
                            Vector3 p = slot.positions[vi] - c;
                            float side = Mathf.Clamp(Vector3.Dot(p, right) / xHi, -1f, 1f);
                            float h = Mathf.Clamp01(Mathf.InverseLerp(yLo, yHi, Vector3.Dot(p, up)));
                            float[] tt;
                            float d = tip.TryGetValue(slot, out tt) ? tt[vi] : Mathf.InverseLerp(dLo, dHi, Mathf.Max(0f, (slot.positions[vi] - c).magnitude - headR));
                            return new Vector4(side, h, d, 1f);
                        },
                        vi =>
                        {
                            Vector3 p = slot.positions[vi] - c;
                            Vector3 n = slot.normals[vi];
                            float inner = Vector3.Dot(n, -p.normalized) * 0.5f + 0.5f;
                            float fb = Mathf.Clamp(-Vector3.Dot(p, fwd) / zHi, -1f, 1f);
                            return new Vector4(inner, ear ? 1f : 0f, fb, 1f);
                        });
                }
                RasterAttributes(uvm, j.attrA, j.attrB, 6, false);
                // Measured without the wrapped copies: they must not move the color the whole hair is keyed to.
                j.reference = MeanLab(j, j.attrB);
                if(uvm.Wraps) RasterAttributes(uvm, j.attrA, j.attrB, 6, true);
            }
        }

        static void RasterAttributes(CCUvMesh uvm, RenderTexture a, RenderTexture b, int dilate, bool wrap)
        {
            CCGpu.Raster(uvm, a, false, wrap);
            CCGpu.Raster(uvm, b, true, wrap);
            CCGpu.Dilate(a, dilate, true);
            CCGpu.Dilate(b, dilate, true);
        }

        static float Percentile(List<float> v, float q, float fallback)
        {
            if(v.Count == 0) return fallback;
            var sorted = v.OrderBy(x => x).ToList();
            return sorted[Mathf.Clamp(Mathf.RoundToInt(q * (sorted.Count - 1)), 0, sorted.Count - 1)];
        }

        static Vector2Int AttrDims(Texture t)
        {
            return new Vector2Int(Mathf.Clamp(t.width, 4, AttrSize), Mathf.Clamp(t.height, 4, AttrSize));
        }

        static Vector3 MeanLab(CCTexJob j, RenderTexture coverage)
        {
            Vector2Int ad = AnalysisDims(j.Src);
            Color[] cov;
            RenderTexture prev = RenderTexture.active;
            RenderTexture small = RenderTexture.GetTemporary(ad.x, ad.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            try
            {
                small.filterMode = FilterMode.Point;
                Graphics.Blit(coverage, small);
                cov = CCGpu.ReadData(small);
            }
            finally
            {
                RenderTexture.active = prev;
                ReleaseTemp(small);
            }
            Color[] px = CCGpu.ReadColors(j.Src, ad.x, ad.y);
            var hair = new List<Vector3>();
            var ear = new List<Vector3>();
            Color lt = new Color(CCMath.ToLinear(j.tint.r), CCMath.ToLinear(j.tint.g), CCMath.ToLinear(j.tint.b));
            for(int i = 0; i < px.Length; i++)
            {
                if(cov[i].a < 0.5f || px[i].a < 0.1f) continue;
                Vector3 lab = CCMath.LinearToLab(CCMath.ToLinear(px[i].r) * lt.r, CCMath.ToLinear(px[i].g) * lt.g, CCMath.ToLinear(px[i].b) * lt.b);
                if(cov[i].g > 0.5f) ear.Add(lab); else hair.Add(lab);
            }
            var use = hair.Count > 0 ? hair : ear;
            if(use.Count > 0)
            {
                var ls = use.Select(v => v.x).OrderBy(v => v).ToList();
                float median = ls[ls.Count / 2];
                float a = use.Average(v => v.y), bb = use.Average(v => v.z);
                return new Vector3(median, a, bb);
            }
            return new Vector3(0.6f, 0f, 0f);
        }

        void AnalyzeEye(CCTexJob j)
        {
            Vector2Int size = AttrDims(j.Src);
            j.attrA = CCGpu.NewDataRT(size.x, size.y);
            j.attrB = CCGpu.NewDataRT(size.x, size.y);
            bool bones = frame.leftEye != null && frame.rightEye != null;
            Vector3 lp = bones ? frame.leftEye.position : Vector3.zero, rp = bones ? frame.rightEye.position : Vector3.zero;
            float eyeDist = bones ? Mathf.Max(Vector3.Distance(lp, rp), 0.01f) : 0.06f;
            float radius = eyeDist * 0.6f;
            float irisR = eyeDist * 0.2f;
            Vector3 up = frame.up;

            var uvm = new CCUvMesh();
            var left = new CCUvMesh();
            var rightM = new CCUvMesh();
            foreach(var s in j.slots)
            {
                CCSlot slot = s;
                Func<int, Vector3> eyeOf = vi =>
                {
                    if(!bones) return Vector3.zero;
                    Vector3 p = slot.positions[vi];
                    return (p - lp).sqrMagnitude <= (p - rp).sqrMagnitude ? lp : rp;
                };
                Func<int, int, int, bool> near = null;
                if(bones && !slot.boneEye && slot.eyeTriangles != null && slot.eyeTriangles.Length >= 3)
                {
                    var eyeSet = new HashSet<long>();
                    for(int t = 0; t + 2 < slot.eyeTriangles.Length; t += 3) eyeSet.Add(TriKey(slot.eyeTriangles[t], slot.eyeTriangles[t + 1], slot.eyeTriangles[t + 2]));
                    near = (a, b, cc) => eyeSet.Contains(TriKey(a, b, cc));
                }
                else if(bones && !slot.boneEye)
                {
                    near = (a, b, cc) =>
                    {
                        Vector3 p = (slot.positions[a] + slot.positions[b] + slot.positions[cc]) / 3f;
                        return Mathf.Min((p - lp).magnitude, (p - rp).magnitude) < radius;
                    };
                    bool any = false;
                    for(int t = 0; t + 2 < slot.triangles.Length && !any; t += 3) any = near(slot.triangles[t], slot.triangles[t + 1], slot.triangles[t + 2]);
                    if(!any) near = null;
                }
                float loL = float.MaxValue, hiL = float.MinValue, loR = float.MaxValue, hiR = float.MinValue;
                if(bones)
                    for(int t = 0; t + 2 < slot.triangles.Length; t += 3)
                    {
                        int i0 = slot.triangles[t], i1 = slot.triangles[t + 1], i2 = slot.triangles[t + 2];
                        if(near != null && !near(i0, i1, i2)) continue;
                        foreach(int vi in new[] { i0, i1, i2 })
                        {
                            bool isR = eyeOf(vi) == rp;
                            float y = Vector3.Dot(slot.positions[vi] - (isR ? rp : lp), up);
                            if(isR) { loR = Mathf.Min(loR, y); hiR = Mathf.Max(hiR, y); } else { loL = Mathf.Min(loL, y); hiL = Mathf.Max(hiL, y); }
                        }
                    }
                Func<int, Vector4> attrA = vi =>
                {
                    if(!bones) return new Vector4(0, 0, 0, 1);
                    Vector3 e = eyeOf(vi);
                    bool isR = e == rp;
                    float lo = isR ? loR : loL, hi = isR ? hiR : hiL;
                    float y = Vector3.Dot(slot.positions[vi] - e, up);
                    float v = hi > lo + 1e-5f ? (y - lo) / (hi - lo) * 2f - 1f : Mathf.Clamp(y / irisR, -1f, 1f);
                    return new Vector4(0, Mathf.Clamp(v, -1f, 1f), 0, 1);
                };
                Func<int, Vector4> attrB = vi =>
                {
                    float side = bones && eyeOf(vi) == rp ? 1f : -1f;
                    return new Vector4(0, side, 0, 1);
                };
                CCMesh.AppendUv(uvm, s, attrA, attrB, near);
                if(bones)
                {
                    Func<int, int, int, bool> inArea = near ?? ((a, b, cc) => true);
                    CCMesh.AppendUv(left, s, attrA, attrB, (a, b, cc) => inArea(a, b, cc) && eyeOf(a) == lp);
                    CCMesh.AppendUv(rightM, s, attrA, attrB, (a, b, cc) => inArea(a, b, cc) && eyeOf(a) == rp);
                }
            }
            RasterAttributes(uvm, j.attrA, j.attrB, 6, false);

            if(bones && !left.Empty && !rightM.Empty)
            {
                RenderTexture l = CCGpu.NewDataRT(128, 128, true), r = CCGpu.NewDataRT(128, 128, true);
                CCGpu.Raster(left, l, false);
                CCGpu.Raster(rightM, r, false);
                Color[] lc = CCGpu.ReadData(l), rc = CCGpu.ReadData(r);
                CCGpu.Release(l); CCGpu.Release(r);
                int both = 0, any = 0;
                for(int i = 0; i < lc.Length; i++)
                {
                    bool a = lc[i].a > 0.5f, b = rc[i].a > 0.5f;
                    if(a || b) any++;
                    if(a && b) both++;
                }
                j.oddSupported = any == 0 || both / (float)any < 0.3f;
            }
            else j.oddSupported = false;

            Vector2Int ad = AnalysisDims(j.Src);
            Color[] cov;
            RenderTexture prev = RenderTexture.active;
            RenderTexture small = RenderTexture.GetTemporary(ad.x, ad.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            try
            {
                small.filterMode = FilterMode.Point;
                Graphics.Blit(j.attrB, small);
                cov = CCGpu.ReadData(small);
            }
            finally
            {
                RenderTexture.active = prev;
                ReleaseTemp(small);
            }
            if(uvm.Wraps) RasterAttributes(uvm, j.attrA, j.attrB, 6, true);
            Color[] px = CCGpu.ReadColors(j.Src, ad.x, ad.y);
            var samples = new List<Vector3>();
            var weights = new List<float>();
            CCSampler.Gather(px, cov, j.tint, 12000, samples, weights);
            CCSpace eyeSpace;
            List<CCCluster> cl = CCPeaks.Find(samples, weights, new CCPeaks.Options { maxPeaks = 12, bandwidth = 0.035f, minShare = 0.002f, shadeAware = false }, out eyeSpace);
            if(cl.Count > PaletteSize) cl.RemoveRange(PaletteSize, cl.Count - PaletteSize);
            j.groups.Clear();
            foreach(var c in cl) j.groups.Add(new CCGroup { lab = c.lab, frac = c.weight });
            j.iris = new bool[j.groups.Count];
            int bestIdx = -1; float bestScore = 0f;
            for(int i = 0; i < j.groups.Count; i++)
            {
                Vector3 l = CCMath.ToLch(j.groups[i].lab);
                float score = l.y * Mathf.Sqrt(j.groups[i].frac);
                if(l.x > 0.12f && l.x < 0.95f && score > bestScore) { bestScore = score; bestIdx = i; }
            }
            if(bestIdx < 0) { j.reference = new Vector3(0.5f, 0f, 0f); return; }
            Vector3 best = CCMath.ToLch(j.groups[bestIdx].lab);
            Vector3 sum = Vector3.zero; float w = 0f;
            for(int i = 0; i < j.groups.Count; i++)
            {
                Vector3 l = CCMath.ToLch(j.groups[i].lab);
                bool colorful = l.y > 0.028f && l.x > 0.06f && l.x < 0.97f;
                bool greyIris = best.y < 0.035f && i == bestIdx;
                j.iris[i] = colorful || greyIris || i == bestIdx;
                bool sameHue = best.y < 0.035f || Mathf.Abs(CCMath.HueDelta(l.z, best.z)) < 50f;
                if(j.iris[i] && sameHue) { sum += j.groups[i].lab * j.groups[i].frac; w += j.groups[i].frac; }
            }
            j.reference = w > 0f ? sum / w : j.groups[bestIdx].lab;
        }

        public class SlotMaterial
        {
            public Renderer renderer;
            public int index;
            public Material original;
            public Material material;
        }

        public class Result : IDisposable
        {
            public readonly Dictionary<Material, Material> materials = new Dictionary<Material, Material>();
            public readonly List<RenderTexture> textures = new List<RenderTexture>();
            public readonly HashSet<Material> shifted = new HashSet<Material>();
            public readonly List<SlotMaterial> perSlot = new List<SlotMaterial>();
            // The picture each texture was made from, where it is one.
            public readonly Dictionary<RenderTexture, Texture2D> sources = new Dictionary<RenderTexture, Texture2D>();
            // A result that is no longer needed: its textures are written again instead of new ones.
            internal Result spare;
            // What the avatar can switch on, or null: also the textures of features that are off are recolored.
            internal Func<HashSet<string>> switched;

            internal bool Unused(Material m, string prop)
            {
                string use = switched != null ? CCMaterials.OffSwitch(m, prop) : null;
                return use != null && !switched().Contains(use);
            }

            public void Dispose()
            {
                // Never destroy materials already persisted via SaveAsset / CreateAsset (protects partial-export exception paths).
                foreach(var m in materials.Values) if(m != null && !EditorUtility.IsPersistent(m)) UnityEngine.Object.DestroyImmediate(m);
                foreach(var p in perSlot) if(p != null && p.material != null && !EditorUtility.IsPersistent(p.material)) UnityEngine.Object.DestroyImmediate(p.material);
                foreach(var t in textures) CCGpu.Release(t);
                materials.Clear(); textures.Clear(); perSlot.Clear(); sources.Clear();
            }
        }

        static Vector4 LinearTint(Color c)
        {
            return new Vector4(CCMath.ToLinear(c.r), CCMath.ToLinear(c.g), CCMath.ToLinear(c.b), 1f);
        }

        static Vector4 Lab4(Vector3 lab, float w = 0f) { return new Vector4(lab.x, lab.y, lab.z, w); }

        public Result Generate(MacaronColorChanger s) { return Generate(s, null, false); }

        // spare: a result to take the textures from; it loses those that are used.
        // everything: also recolor the textures of features that are off (for files that stay in the project).
        public Result Generate(MacaronColorChanger s, Result spare, bool everything)
        {
            var r = new Result { spare = spare, switched = everything ? null : (Func<HashSet<string>>)SwitchedFeatures };
            try
            {
                if(s.outfit.enabled && s.outfit.customized && HasOutfit)
                {
                    AssignRoles(s.outfit);
                    foreach(var j in outfitJobs) GenerateOutfit(j, s.outfit, r);
                }
                bool hairByColor = s.hair.enabled && (s.hair.mode == 1 || s.hair.autoStreaks) && hairColors != null;
                if(hairByColor)
                {
                    CCOutfitSettings ho = HairAsOutfit(s.hair);
                    hairColors.AssignRoles(ho);
                    foreach(var j in hairColors.outfitJobs) hairColors.GenerateOutfit(j, ho, r);
                }
                if(FoundHair)
                    foreach(var j in hairJobs)
                    {
                        // Hair recolored by its own colors is done above; ears or a tail on the same texture still take the hair settings.
                        bool earsOnly = hairByColor && j.category == CCCategory.Hair && j.slots.Any(x => Category(x.material) != CCCategory.EarTail);
                        if(earsOnly && !j.slots.Any(x => Category(x.material) == CCCategory.EarTail)) continue;
                        GenerateHair(j, s, r, earsOnly);
                    }
                if(s.eyes.recolor)
                    foreach(var j in eyeJobs) GenerateEye(j, s.eyes, r);
                if(s.partGroups != null)
                    foreach(var g in s.partGroups.Where(x => x != null && x.enabled).OrderBy(x => x.hair ? 1 : 0)) GeneratePartGroup(g, r);
                return r;
            }
            catch
            {
                r.Dispose();
                throw;
            }
            finally
            {
                r.spare = null;
                r.switched = null;
            }
        }

        HashSet<string> switchedFeatures;

        /// <summary>A menu or a clip may have been made since: the next recoloring looks again.</summary>
        internal void ForgetSwitches() { switchedFeatures = null; }

        HashSet<string> SwitchedFeatures()
        {
            if(switchedFeatures != null || root == null) return switchedFeatures ?? new HashSet<string>();
            Transform avatar = null;
            for(Transform t = root.transform; t != null; t = t.parent) if(CCMaterials.IsAvatarRoot(t.gameObject)) avatar = t;
            return switchedFeatures = CCMaterials.SwitchedFeatures((avatar != null ? avatar : root.transform.root).gameObject);
        }

        // Textures of features that are off keep the original, or take a texture that was made of it for another material: one file less.
        sealed class UnusedTextures
        {
            readonly List<(Material material, string prop, Texture texture)> list = new List<(Material, string, Texture)>();

            public void Add(Material m, string prop, Texture texture) { list.Add((m, prop, texture)); }

            public void Share(params Dictionary<Texture, RenderTexture>[] made)
            {
                foreach(var u in list)
                    foreach(var d in made)
                    {
                        RenderTexture rt;
                        if(!d.TryGetValue(u.texture, out rt)) continue;
                        u.material.SetTexture(u.prop, rt);
                        break;
                    }
            }
        }

        public List<KeyValuePair<CCSlot, Func<int, bool>>> PartsOf(CCPartGroup g)
        {
            var list = new List<KeyValuePair<CCSlot, Func<int, bool>>>();
            if(g.parts == null) return list;
            foreach(var grp in g.parts.Where(x => x != null).GroupBy(x => x.path + "\n" + x.submesh))
            {
                var first = grp.First();
                CCSlot slot = slots.FirstOrDefault(x => x.partPath == first.path && x.submesh == first.submesh && !x.boneEye);
                if(slot == null || CCMesh.IslandCount(slot) == 0) continue;
                var ids = new HashSet<int>(grp.Select(x => x.part));
                var chosen = new bool[slot.islandIds.Length];
                bool any = false;
                for(int i = 0; i < chosen.Length; i++) if(ids.Contains(slot.islandIds[i])) { chosen[i] = true; any = true; }
                if(!any) continue;
                CCSlot sl = slot;
                list.Add(new KeyValuePair<CCSlot, Func<int, bool>>(slot, t => chosen[sl.triIsland[t]]));
            }
            return list;
        }

        void GeneratePartGroup(CCPartGroup g, Result r)
        {
            var picked = PartsOf(g);
            if(picked.Count > 0) DyeParts(g, picked, r);
        }

        void DyeParts(CCMeshColor mc, List<KeyValuePair<CCSlot, Func<int, bool>>> picked, Result r)
        {
            Vector3 up = frame.up;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach(var kv in picked)
            {
                CCSlot slot = kv.Key;
                if(!CCMesh.LoadGeometry(slot)) continue;
                for(int t = 0; t + 2 < slot.triangles.Length; t += 3)
                {
                    if(kv.Value != null && !kv.Value(t / 3)) continue;
                    for(int k = 0; k < 3; k++) { float y = Vector3.Dot(slot.positions[slot.triangles[t + k]], up); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); }
                }
            }
            if(lo > hi) return;
            if(mc.gradient && mc.perMesh)
            {
                foreach(var kv in picked)
                {
                    CCSlot slot = kv.Key;
                    float[] vh = PartHeights(slot, up);
                    DyeSlot(mc, slot, kv.Value, vi => vh[vi], r);
                }
                return;
            }
            float span = Mathf.Max(hi - lo, 1e-4f);
            foreach(var kv in picked)
            {
                CCSlot sl = kv.Key;
                DyeSlot(mc, sl, kv.Value, vi => (Vector3.Dot(sl.positions[vi], up) - lo) / span, r);
            }
        }

        public static float[] PartHeights(CCSlot slot, Vector3 up)
        {
            if(slot == null) return new float[0];
            int n = CCMesh.IslandCount(slot);
            if(slot.positions == null) return new float[0];
            var vh = new float[slot.positions.Length];
            if(n == 0) return vh;
            var lo = Enumerable.Repeat(float.MaxValue, n).ToArray();
            var hi = Enumerable.Repeat(float.MinValue, n).ToArray();
            for(int t = 0; t < slot.triIsland.Length; t++)
            {
                int p = slot.triIsland[t];
                for(int k = 0; k < 3; k++) { float y = Vector3.Dot(slot.positions[slot.triangles[t * 3 + k]], up); lo[p] = Mathf.Min(lo[p], y); hi[p] = Mathf.Max(hi[p], y); }
            }
            for(int t = 0; t < slot.triIsland.Length; t++)
            {
                int p = slot.triIsland[t];
                float span = Mathf.Max(hi[p] - lo[p], 1e-5f);
                for(int k = 0; k < 3; k++)
                {
                    int vi = slot.triangles[t * 3 + k];
                    vh[vi] = (Vector3.Dot(slot.positions[vi], up) - lo[p]) / span;
                }
            }
            return vh;
        }

        void DyeSlot(CCMeshColor mc, CCSlot slot, Func<int, bool> filter, Func<int, float> heightOf, Result r)
        {
            RenderTexture decoded = null;
            try { DyeSlot(mc, slot, filter, heightOf, r, ref decoded); }
            finally { CCGpu.Release(decoded); }
        }

        void DyeSlot(CCMeshColor mc, CCSlot slot, Func<int, bool> filter, Func<int, float> heightOf, Result r, ref RenderTexture decoded)
        {
            if(slot.material == null || !slot.material.HasProperty("_MainTex")) return;
            Material baseMat;
            bool generated = r.materials.TryGetValue(slot.material, out baseMat);
            if(!generated) baseMat = slot.material;
            SlotMaterial prev = r.perSlot.FirstOrDefault(p => p.renderer == slot.renderer && p.index == slot.submesh);
            if(prev != null) { baseMat = prev.material; generated = true; }

            Texture input = baseMat.GetTexture("_MainTex");
            Color tint = !generated && baseMat.HasProperty("_Color") ? baseMat.GetColor("_Color") : Color.white;
            var pg = mc as CCPartGroup;
            bool fromOriginal = pg != null && !pg.onTop && generated;
            Texture srcTex = fromOriginal ? slot.material.GetTexture("_MainTex") : null;
            Color srcTint = fromOriginal && slot.material.HasProperty("_Color") ? slot.material.GetColor("_Color") : Color.white;
            if(fromOriginal && (srcTex == null || srcTex.dimension != UnityEngine.Rendering.TextureDimension.Tex2D)) fromOriginal = false;
            Texture like = input;
            Texture raw = fromOriginal ? srcTex : generated ? null : input;
            if(raw != null && raw.dimension == UnityEngine.Rendering.TextureDimension.Tex2D && CCMaterials.HasToneCorrection(slot.material))
            {
                // The output resets lilToon's tone correction, so it has to be part of the colors read here.
                decoded = Decoded(raw, CCMaterials.Hsvg(slot.material), CCMaterials.ToneMask(slot.material), fromOriginal ? srcTint : tint);
                if(fromOriginal) { srcTex = decoded; srcTint = Color.white; }
                else { input = decoded; tint = Color.white; }
            }
            Material m = prev != null ? prev.material
                : CloneStandaloneMaterial(baseMat, slot.material.name + " (lilMCR Mesh)");
            if(prev == null)
            {
                if(!generated && filter == null && r.shifted.Add(m)) CCMaterials.RecolorProperties(m, CCXfer.Between(MeanLab(input, null, tint), CCMath.SrgbToLab(mc.color), 0f));
                r.perSlot.Add(new SlotMaterial { renderer = slot.renderer, index = slot.submesh, original = slot.material, material = m });
            }
            if(input == null || input.dimension != UnityEngine.Rendering.TextureDimension.Tex2D)
            {
                if(filter == null && m.HasProperty("_Color")) { Color c = mc.color; c.a = m.GetColor("_Color").a; m.SetColor("_Color", c); }
                return;
            }
            if(!CCMesh.LoadGeometry(slot)) return;

            var uvm = new CCUvMesh();
            CCMesh.AppendUv(uvm, slot,
                vi => new Vector4(0f, Mathf.Clamp01(heightOf(vi)) * 2f - 1f, 0f, 1f),
                vi => new Vector4(0f, 0f, 0f, 1f), null, filter);
            Vector2Int size = CCGpu.OutputSize(input);
            Material pass = CCGpu.Mat;
            RenderTexture attrA = null, attrB = null, outRt;
            try
            {
                attrA = CCGpu.NewDataRT(size.x, size.y);
                attrB = CCGpu.NewDataRT(size.x, size.y);
                int grow = filter == null ? 8 : 3;
                RasterAttributes(uvm, attrA, attrB, grow, false);

                Vector3 reference = fromOriginal ? MeanLab(srcTex, attrB, srcTint) : MeanLab(input, attrB, tint);
                if(uvm.Wraps) RasterAttributes(uvm, attrA, attrB, grow, true);
                pass.SetFloat("_UseSrc", fromOriginal ? 1f : 0f);
                if(fromOriginal) { pass.SetTexture("_SrcTex", srcTex); pass.SetVector("_SrcTint", LinearTint(srcTint)); }
                pass.SetFloat("_Count", 0f);
                pass.SetVector("_Space", CCSpace.Plain.ShaderParams);
                pass.SetTexture("_AttrA", attrA);
                pass.SetTexture("_AttrB", attrB);
                pass.SetFloat("_UseAttr", 1f);
                pass.SetFloat("_AllIris", 1f);
                pass.SetFloat("_Outside", 0f);
                pass.SetFloat("_ProtectWhite", mc.keepWhite ? 1f : 0f);
                pass.SetVector("_Ref", Lab4(reference));
                Vector3 a = CCMath.SrgbToLab(mc.color), b = CCMath.SrgbToLab(mc.gradient ? mc.colorB : mc.color);
                pass.SetVector("_TopL", Lab4(a)); pass.SetVector("_BotL", Lab4(b));
                pass.SetVector("_TopR", Lab4(a)); pass.SetVector("_BotR", Lab4(b));
                pass.SetFloat("_TwoTone", mc.gradient ? 1f : 0f);
                float g0 = Mathf.Min(mc.start, mc.end), g1 = Mathf.Max(Mathf.Max(mc.start, mc.end), g0 + 0.01f);
                pass.SetFloat("_GradLo", g0); pass.SetFloat("_GradHi", g1);
                pass.SetFloat("_Odd", 0f);
                pass.SetFloat("_Lightness", mc.lightness);
                pass.SetFloat("_EyeShading", mc.shading);
                pass.SetFloat("_Brightness", 0f);
                pass.SetFloat("_Contrast", 1f);
                pass.SetFloat("_Saturation", 1f);
                pass.SetFloat("_Pivot", 0.5f);
                pass.SetVector("_Tint", LinearTint(tint));
                outRt = NewOutput(like, r);
                outRt.name = slot.material.name + " (lilMCR Mesh)";
                Graphics.Blit(input, outRt, pass, CCGpu.PassIris);
            }
            finally
            {
                pass.SetFloat("_AllIris", 0f);
                pass.SetFloat("_UseSrc", 0f);
                pass.SetFloat("_ProtectWhite", 1f);
                pass.SetFloat("_GradLo", 0.2f); pass.SetFloat("_GradHi", 0.8f);
                CCGpu.Release(attrA); CCGpu.Release(attrB);
            }
            ResetMain(m, outRt);
        }

        // Graphics.Blit leaves its target active: release a temporary only after clearing it from the active slot.
        static void ReleaseTemp(RenderTexture rt)
        {
            if(RenderTexture.active == rt) RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
        }

        static long TriKey(int a, int b, int c) { return ((long)a * 73856093L) ^ ((long)b * 19349663L) ^ ((long)c * 83492791L); }

        static Vector3 MeanLab(Texture tex, RenderTexture coverage, Color tint)
        {
            if(tex == null) return CCMath.SrgbToLab(tint);
            int N = AnalysisDim(Mathf.Max(tex.width, tex.height));
            Color[] px = CCGpu.ReadColors(tex, N, N);
            Color[] cov = null;
            if(coverage != null)
            {
                RenderTexture prev = RenderTexture.active;
                RenderTexture small = RenderTexture.GetTemporary(N, N, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                try
                {
                    small.filterMode = FilterMode.Point;
                    Graphics.Blit(coverage, small);
                    cov = CCGpu.ReadData(small);
                }
                finally
                {
                    RenderTexture.active = prev;
                    ReleaseTemp(small);
                }
            }
            var ls = new List<float>();
            Vector2 ab = Vector2.zero; float w = 0f;
            for(int i = 0; i < px.Length; i++)
            {
                if(cov != null && cov[i].a < 0.5f) continue;
                if(px[i].a < 0.1f) continue;
                Color c = px[i] * tint;
                Vector3 lab = CCMath.SrgbToLab(c);
                ls.Add(lab.x);
                ab += new Vector2(lab.y, lab.z); w += 1f;
            }
            if(w < 1f) return CCMath.SrgbToLab(tint);
            ls.Sort();
            ab /= w;
            return new Vector3(ls[ls.Count / 2], ab.x, ab.y);
        }

        static Material CloneStandaloneMaterial(Material src, string name)
        {
            Material m;
            if(src.isVariant && src.parent == null && src.shader != null)
            {
                m = new Material(src.shader) { name = name, hideFlags = HideFlags.DontSave };
                m.CopyPropertiesFromMaterial(src);
                m.shaderKeywords = src.shaderKeywords;
                m.renderQueue = src.renderQueue;
                m.enableInstancing = src.enableInstancing;
                m.doubleSidedGI = src.doubleSidedGI;
            }
            else
            {
                m = new Material(src) { name = name, hideFlags = HideFlags.DontSave };
                if(m.isVariant) m.parent = null;
            }
            return m;
        }

        Material NewMaterial(Material src, Result r)
        {
            Material m;
            if(r.materials.TryGetValue(src, out m)) return m;
            m = CloneStandaloneMaterial(src, src.name + " (lilMCR Color)");
            r.materials[src] = m;
            return m;
        }

        static void ResetMain(Material m, RenderTexture main)
        {
            m.SetTexture("_MainTex", main);
            if(m.HasProperty("_Color"))
            {
                Color c = m.GetColor("_Color");
                m.SetColor("_Color", new Color(1f, 1f, 1f, c.a));
            }
            if(m.HasProperty("_MainTexHSVG")) m.SetVector("_MainTexHSVG", new Vector4(0, 1, 1, 1));
        }

        RenderTexture NewOutput(Texture like, Result r)
        {
            Vector2Int size = CCGpu.OutputSize(like);
            RenderTexture rt = null;
            List<RenderTexture> spare = r.spare != null ? r.spare.textures : null;
            for(int i = 0; spare != null && rt == null && i < spare.Count; i++)
                if(spare[i] != null && spare[i].IsCreated() && spare[i].width == size.x && spare[i].height == size.y) { rt = spare[i]; spare.RemoveAt(i); }
            if(rt == null) rt = CCGpu.NewColorRT(size.x, size.y);
            rt.wrapModeU = like.wrapModeU;
            rt.wrapModeV = like.wrapModeV;
            rt.wrapModeW = like.wrapModeW;
            rt.filterMode = like.filterMode;
            rt.name = like.name + " (lilMCR Color)";
            r.textures.Add(rt);
            var source = like as Texture2D;
            var made = like as RenderTexture;
            if(made != null) r.sources.TryGetValue(made, out source);
            r.sources[rt] = source;
            return rt;
        }

        // Recolor data for one texture job, uploaded as three small textures:
        //  _XferTex   3 x (4 * PaletteSize): per entry the normal, fitting, balanced-to-Pair and balanced-to-Pop
        //             transfers, three texels each
        //  _PieceTex  MaxPieces x 1: transfer variant of each piece
        //  _FollowTex PaletteSize x PaletteSize: 1 where entry x follows anchor y inside a piece
        //  _KeptTex   MaxParts x 1: 1 where the part is switched off
        class RecolorTables : IDisposable
        {
            public Texture2D xfer, follow, kept, piece;
            public void Dispose() { foreach(var t in new[] { xfer, follow, kept, piece }) if(t != null) UnityEngine.Object.DestroyImmediate(t); }
        }

        static Texture2D DataTex(int w, int h)
        {
            return new Texture2D(w, h, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        }

        RecolorTables BindRecolor(Material pass, CCTexJob j, CCOutfitSettings o)
        {
            const int E = PaletteSize;
            int count = Mathf.Min(j.groups.Count, E);
            var manual = new HashSet<string>(MatchOverrides(o.overrides).Where(kv => kv.Value.useColor || kv.Value.role != CCRole.Auto).Select(kv => kv.Key));

            const int V = 4;
            var t = new RecolorTables { xfer = DataTex(3, E * V), follow = DataTex(E, E), kept = DataTex(MaxParts, 1), piece = DataTex(MaxPieces, 1) };
            var xp = new Color[3 * E * V];
            var entries = new Vector4[E];
            for(int e = 0; e < E; e++)
            {
                CCFamily f = e < count ? j.groups[e].family : null;
                if(e < count) entries[e] = Lab4(j.space.Embed(j.groups[e].lab));
                for(int v = 0; v < V; v++)
                {
                    CCXfer x = f == null ? CCXfer.Identity : v == 0 ? f.change : v == 1 ? f.ornamentChange : v == 2 ? f.pairAlt : f.popAlt;
                    if(!x.active && e < count) { x.srcL = Mathf.Clamp(j.groups[e].lab.x, 0.02f, 0.98f); x.dstL = x.srcL; }
                    int row = (e * V + v) * 3;
                    xp[row] = (Color)x.Texel0; xp[row + 1] = (Color)x.Texel1(1f); xp[row + 2] = (Color)x.Texel2;
                }
            }
            t.xfer.SetPixels(xp); t.xfer.Apply(false, false);

            var fp = new Color[E * E];
            for(int y = 0; y < count; y++)
                for(int x = 0; x < count; x++)
                {
                    bool own = j.groups[x].family != null && manual.Contains(j.groups[x].family.key);
                    bool f = j.follow != null && x < j.follow.GetLength(0) && y < j.follow.GetLength(1) && j.follow[x, y] && !own;
                    fp[y * E + x] = f ? Color.white : Color.clear;
                }
            t.follow.SetPixels(fp); t.follow.Apply(false, false);

            var kp = new Color[MaxParts];
            for(int i = 0; i < Mathf.Min(MaxParts, j.parts.Count); i++)
                kp[i] = o.keptParts != null && o.keptParts.Contains(j.parts[i]) ? Color.white : Color.clear;
            t.kept.SetPixels(kp); t.kept.Apply(false, false);

            var pp = new Color[MaxPieces];
            for(int i = 0; i < Mathf.Min(MaxPieces, j.pieces.Count); i++) pp[i] = new Color(j.pieces[i].variant / (float)V, 0, 0, 0);
            t.piece.SetPixels(pp); t.piece.Apply(false, false);

            pass.SetVectorArray("_Entries", entries);
            pass.SetFloat("_Count", count);
            pass.SetVector("_Space", j.space.ShaderParams);
            pass.SetTexture("_XferTex", t.xfer);
            pass.SetTexture("_FollowTex", t.follow);
            pass.SetTexture("_KeptTex", t.kept);
            pass.SetTexture("_PieceTex", t.piece);
            pass.SetTexture("_AnchorTex", j.anchorRT != null ? (Texture)j.anchorRT : Texture2D.blackTexture);
            pass.SetFloat("_HasAnchors", j.anchorRT != null ? 1f : 0f);
            pass.SetFloat("_BlendWidth", BlendWidth);
            pass.SetFloat("_Brightness", o.brightness);
            pass.SetFloat("_Contrast", o.contrast);
            pass.SetFloat("_Saturation", o.saturation);
            float pivot = 0f, pw = 0f;
            foreach(var g in j.groups)
            {
                CCXfer ch = g.family != null ? g.family.change : CCXfer.Identity;
                pivot += (g.lab.x + ch.LightShift) * g.frac; pw += g.frac;
            }
            pass.SetFloat("_Pivot", pw > 0f ? Mathf.Clamp01(pivot / pw) : 0.5f);
            return t;
        }

        // The transfer of the outfit color closest to a given color, for material color properties.
        CCXfer TransferFor(CCTexJob j, Vector3 lab)
        {
            if(j.groups.Count == 0) return CCXfer.Identity;
            int g = ClosestTo(j.space, j.groups.Select(x => x.lab).ToList(), lab);
            CCFamily f = j.groups[g].family;
            return f != null ? f.change : CCXfer.Identity;
        }

        void GenerateOutfit(CCTexJob j, CCOutfitSettings o, Result r)
        {
            if(j.parts.All(p => o.keptParts != null && o.keptParts.Contains(p))) return;
            if(!j.groups.Any(g => g.family != null && !g.family.change.IsIdentity)) return;

            if(j.source == null)
            {
                CCXfer a = j.groups.Count > 0 && j.groups[0].family != null ? j.groups[0].family.change : CCXfer.Identity;
                foreach(var slot in j.slots)
                {
                    if(o.keptParts != null && o.keptParts.Contains(slot.partPath)) continue;
                    Material m = NewMaterial(slot.material, r);
                    if(m.HasProperty("_Color"))
                    {
                        Color c = m.GetColor("_Color");
                        m.SetColor("_Color", CCMath.LabToSrgb(a.Apply(CCMath.SrgbToLab(c)), c.a));
                    }
                    if(o.linkColorProperties && r.shifted.Add(m)) CCMaterials.RecolorProperties(m, a);
                }
                return;
            }

            Material pass = CCGpu.Mat;
            var outputs = new Dictionary<Texture, RenderTexture>();
            using(var tables = BindRecolor(pass, j, o))
            {
                // Main texture and textures laid out like it: keyed by the decoded main texture.
                Func<Texture, bool, RenderTexture> keyed = (tex, isMain) =>
                {
                    RenderTexture rt;
                    if(outputs.TryGetValue(tex, out rt)) return rt;
                    pass.SetTexture("_KeyTex", j.Src);
                    pass.SetVector("_KeyTint", Vector4.one);
                    pass.SetVector("_Tint", Vector4.one);
                    rt = NewOutput(tex, r);
                    Graphics.Blit(isMain ? j.Src : tex, rt, pass, CCGpu.PassPalette);
                    outputs[tex] = rt;
                    return rt;
                };
                RenderTexture main = keyed(j.source, true);
                var own = new Dictionary<Texture, RenderTexture>();
                var unused = new UnusedTextures();
                foreach(var slot in j.slots)
                {
                    Material src = slot.material;
                    Material m = NewMaterial(src, r);
                    ResetMain(m, main);
                    foreach(string prop in CCMaterials.PaletteTextures)
                    {
                        if(CCMaterials.IsShadowLut(src, prop)) continue;
                        Texture tex = src.HasProperty(prop) ? src.GetTexture(prop) : null;
                        if(tex == null) continue;
                        if(tex != j.source && r.Unused(src, prop)) { unused.Add(m, prop, tex); continue; }
                        m.SetTexture(prop, tex == j.source ? main : keyed(tex, false));
                    }
                    // Other color textures have their own layout: each pixel is keyed by its own color.
                    foreach(string prop in CCMaterials.SelfKeyedTextures)
                    {
                        Texture tex = src.HasProperty(prop) ? src.GetTexture(prop) : null;
                        if(tex == null) continue;
                        if(tex != j.source && r.Unused(src, prop)) { unused.Add(m, prop, tex); continue; }
                        if(CCMaterials.KeepLightTexture(prop, tex)) continue;
                        if(tex == j.source) { m.SetTexture(prop, main); continue; }
                        RenderTexture rt;
                        if(!own.TryGetValue(tex, out rt))
                        {
                            pass.SetFloat("_HasAnchors", 0f);
                            pass.SetTexture("_KeyTex", tex);
                            pass.SetVector("_KeyTint", Vector4.one);
                            pass.SetVector("_Tint", Vector4.one);
                            rt = NewOutput(tex, r);
                            Graphics.Blit(tex, rt, pass, CCGpu.PassPalette);
                            pass.SetFloat("_HasAnchors", j.anchorRT != null ? 1f : 0f);
                            own[tex] = rt;
                        }
                        m.SetTexture(prop, rt);
                    }
                    if(o.linkColorProperties && r.shifted.Add(m)) CCMaterials.RecolorProperties(m, lab => TransferFor(j, lab));
                }
                unused.Share(outputs, own);
            }
        }

        // One transfer applied to every texture of a material that is not laid out like the main texture.
        void ApplyTransferTo(Material src, Material m, Texture mainSrc, RenderTexture main, CCXfer change, Dictionary<Texture, RenderTexture> cache, UnusedTextures unused, Result r)
        {
            if(change.IsIdentity) return;
            Material pass = CCGpu.Mat;
            foreach(string prop in CCMaterials.SelfKeyedTextures)
            {
                Texture t = src.HasProperty(prop) ? src.GetTexture(prop) : null;
                if(t == null) continue;
                if((t != mainSrc || main == null) && r.Unused(src, prop)) { unused.Add(m, prop, t); continue; }
                if(CCMaterials.KeepLightTexture(prop, t)) continue;
                if(t == mainSrc && main != null) { m.SetTexture(prop, main); continue; }
                RenderTexture o;
                if(!cache.TryGetValue(t, out o))
                {
                    pass.SetVector("_X0", change.Texel0);
                    pass.SetVector("_X1", change.Texel1(1f));
                    pass.SetVector("_X2", change.Texel2);
                    pass.SetFloat("_KeepL", 1f);
                    pass.SetVector("_Tint", Vector4.one);
                    o = NewOutput(t, r);
                    Graphics.Blit(t, o, pass, CCGpu.PassTransfer);
                    cache[t] = o;
                }
                m.SetTexture(prop, o);
            }
        }

        void GenerateHair(CCTexJob j, MacaronColorChanger s, Result r, bool earsOnly = false)
        {
            CCHairSettings h = s.hair;
            Material pass = CCGpu.Mat;
            bool baseOn;
            Vector3 baseTarget;
            int earMode = h.earTailMode;
            bool inner = false;
            int gcount = 0;
            var gk = new Vector4[8]; var ga = new Vector4[8]; var gb = new Vector4[8]; var gr = new Vector4[8];
            float shading = h.shading;

            if(!IsRecolored(j)) return;
            if(!h.enabled) return;
            baseOn = h.recolor;
            baseTarget = CCMath.SrgbToLab(h.color);
            inner = h.inner;
            foreach(var g in h.gradients)
            {
                if(g == null || !g.enabled || gcount >= 8) continue;
                gk[gcount] = new Vector4((int)g.kind, g.includeEarTail ? 1f : 0f, g.perMesh ? 1f : 0f, 0f);
                ga[gcount] = Lab4(CCMath.SrgbToLab(g.colorA), g.keepA ? 1f : 0f);
                gb[gcount] = Lab4(CCMath.SrgbToLab(g.colorB), g.keepB ? 1f : 0f);
                gr[gcount] = new Vector4(g.start, g.end, g.strength, 0f);
                gcount++;
            }
            bool onlyEarJob = earsOnly || j.slots.All(x => Category(x.material) == CCCategory.EarTail);
            bool earGrad = h.gradients.Any(g => g != null && g.enabled && g.includeEarTail);
            if(onlyEarJob)
            {
                if(earMode == 2 && !earGrad) return;
                if(earMode == 0 && !baseOn && !earGrad) return;
            }
            else if(!baseOn && !inner && gcount == 0 && !(HasEarTail && earMode == 1)) return;

            pass.SetTexture("_AttrA", j.attrA);
            pass.SetTexture("_AttrB", j.attrB);
            pass.SetTexture("_AttrC", j.attrC != null ? (Texture)j.attrC : j.attrA);
            pass.SetVector("_Ref", Lab4(j.reference));
            pass.SetFloat("_Shading", shading);
            pass.SetFloat("_HairLightness", h.lightness);
            pass.SetFloat("_BaseOn", baseOn ? 1f : 0f);
            pass.SetVector("_BaseTarget", Lab4(baseTarget));
            pass.SetFloat("_EarMode", earMode);
            pass.SetVector("_EarTarget", Lab4(CCMath.SrgbToLab(h.earTailColor)));
            pass.SetFloat("_InnerOn", inner ? 1f : 0f);
            pass.SetVector("_InnerTarget", Lab4(CCMath.SrgbToLab(h.innerColor)));
            pass.SetFloat("_InnerSoft", h.innerSoftness);
            pass.SetFloat("_InnerRange", h.innerRange);
            pass.SetFloat("_GCount", gcount);
            pass.SetVectorArray("_GKind", gk);
            pass.SetVectorArray("_GA", ga);
            pass.SetVectorArray("_GB", gb);
            pass.SetVectorArray("_GRange", gr);
            pass.SetVector("_Tint", LinearTint(j.tint));
            pass.SetFloat("_Brightness", h.brightness);
            pass.SetFloat("_Contrast", h.contrast);
            pass.SetFloat("_Saturation", h.saturation);
            pass.SetFloat("_Pivot", baseOn ? baseTarget.x : j.reference.x);

            RenderTexture main = NewOutput(j.source, r);
            Graphics.Blit(j.Src, main, pass, CCGpu.PassHair);

            CCXfer hairChange = baseOn ? CCXfer.Between(j.reference, baseTarget, 1f) : CCXfer.Identity;
            CCXfer earChange = earMode == 0 ? hairChange : earMode == 1 ? CCXfer.Between(j.reference, CCMath.SrgbToLab(h.earTailColor), 1f) : CCXfer.Identity;
            var hairCache = new Dictionary<Texture, RenderTexture>();
            // Ears with a color of their own need their own copies of the textures that take one color as a whole.
            var earCache = earMode == 0 ? hairCache : new Dictionary<Texture, RenderTexture>();
            var laidOut = new Dictionary<Texture, RenderTexture>();
            var outlines = new Dictionary<Texture, RenderTexture>();
            var unused = new UnusedTextures();
            foreach(var slot in j.slots)
            {
                Material src = slot.material;
                bool ear = Category(src) == CCCategory.EarTail;
                if(earsOnly && !ear) continue;
                CCXfer change = ear ? earChange : hairChange;
                var cache = ear ? earCache : hairCache;
                Material m = NewMaterial(src, r);
                ResetMain(m, main);
                foreach(string prop in CCMaterials.PaletteTextures)
                {
                    if(!src.HasProperty(prop) || CCMaterials.IsShadowLut(src, prop)) continue;
                    Texture t = src.GetTexture(prop);
                    if(t == null) continue;
                    if(t == j.source && !(prop == "_OutlineTex" && inner)) { m.SetTexture(prop, main); continue; }
                    if(r.Unused(src, prop)) { unused.Add(m, prop, t); continue; }
                    bool outline = prop == "_OutlineTex";
                    RenderTexture o;
                    bool flat = outline && inner;
                    if(flat ? !outlines.TryGetValue(t, out o) : !cache.TryGetValue(t, out o) && !laidOut.TryGetValue(t, out o))
                    {
                        pass.SetVector("_Tint", Vector4.one);
                        pass.SetFloat("_InnerOn", outline ? 0f : (inner ? 1f : 0f));
                        o = NewOutput(t, r);
                        Graphics.Blit(t, o, pass, CCGpu.PassHair);
                        pass.SetFloat("_InnerOn", inner ? 1f : 0f);
                        (flat ? outlines : laidOut)[t] = o;
                    }
                    if(!outline) cache[t] = o;
                    m.SetTexture(prop, o);
                }
                ApplyTransferTo(src, m, j.source, main, change, cache, unused, r);
                if(r.shifted.Add(m)) CCMaterials.RecolorProperties(m, change);
            }
            unused.Share(hairCache, earCache, laidOut, outlines);
        }

        void GenerateEye(CCTexJob j, CCEyeSettings e, Result r)
        {
            if(j.iris == null || j.groups.Count == 0) return;
            Material pass = CCGpu.Mat;
            var entries = new Vector4[PaletteSize];
            int count = Mathf.Min(PaletteSize, j.groups.Count);
            for(int i = 0; i < count; i++) entries[i] = Lab4(j.groups[i].lab, j.iris[i] ? 1f : 0f);
            pass.SetVectorArray("_Entries", entries);
            pass.SetFloat("_Count", count);
            pass.SetVector("_Space", CCSpace.Plain.ShaderParams);
            pass.SetFloat("_BlendWidth", IrisBlendWidth);
            pass.SetTexture("_AttrA", j.attrA);
            pass.SetTexture("_AttrB", j.attrB);
            pass.SetFloat("_UseAttr", 1f);
            pass.SetVector("_Ref", Lab4(j.reference));
            pass.SetVector("_TopL", Lab4(CCMath.SrgbToLab(e.top)));
            pass.SetVector("_BotL", Lab4(CCMath.SrgbToLab(e.twoTone ? e.bottom : e.top)));
            bool odd = e.oddEye && j.oddSupported;
            pass.SetVector("_TopR", Lab4(CCMath.SrgbToLab(odd ? e.rightTop : e.top)));
            pass.SetVector("_BotR", Lab4(CCMath.SrgbToLab(odd ? (e.twoTone ? e.rightBottom : e.rightTop) : (e.twoTone ? e.bottom : e.top))));
            pass.SetFloat("_TwoTone", e.twoTone ? 1f : 0f);
            pass.SetFloat("_Odd", odd ? 1f : 0f);
            pass.SetFloat("_Lightness", e.lightness);
            pass.SetFloat("_EyeShading", e.shading);
            pass.SetFloat("_Brightness", e.brightness);
            pass.SetFloat("_Contrast", e.contrast);
            pass.SetFloat("_Saturation", e.saturation);
            pass.SetFloat("_Pivot", Mathf.Lerp(j.reference.x, CCMath.SrgbToLab(e.top).x, e.lightness));
            pass.SetFloat("_AllIris", 0f);
            pass.SetFloat("_ProtectWhite", 1f);
            pass.SetFloat("_GradLo", 0.2f); pass.SetFloat("_GradHi", 0.8f);
            pass.SetFloat("_Outside", j.slots.All(x => !x.boneEye) ? 1f : 0f);
            pass.SetVector("_Tint", LinearTint(j.tint));
            RenderTexture main = NewOutput(j.source, r);
            Graphics.Blit(j.Src, main, pass, CCGpu.PassIris);
            var layers = new Dictionary<Texture, RenderTexture>();
            foreach(var slot in j.slots)
            {
                Material m = NewMaterial(slot.material, r);
                ResetMain(m, main);
                foreach(string n in j.bakedLayers) m.SetFloat("_UseMain" + n + "Tex", 0f);
                if(!slot.boneEye && r.shifted.Add(m)) RecolorEyeLayers(m, j, e, r, layers);
            }
        }

        void RecolorEyeLayers(Material m, CCTexJob j, CCEyeSettings e, Result r, Dictionary<Texture, RenderTexture> done)
        {
            string[] layers = { "2nd", "3rd" };
            foreach(string n in layers)
            {
                string use = "_UseMain" + n + "Tex";
                if(!m.HasProperty(use) || m.GetFloat(use) < 0.5f) continue;
                string colProp = "_Color" + n, layerTexProp = "_Main" + n + "Tex";
                if(m.HasProperty(colProp))
                {
                    Color c = m.GetColor(colProp);
                    m.SetColor(colProp, MapEyeColor(c, j, e));
                }
                Texture t = m.HasProperty(layerTexProp) ? m.GetTexture(layerTexProp) : null;
                if(t == null || t.dimension != UnityEngine.Rendering.TextureDimension.Tex2D) continue;
                RenderTexture rt;
                if(!done.TryGetValue(t, out rt))
                {
                    Material pass = CCGpu.Mat;
                    pass.SetFloat("_UseAttr", 0f);
                    pass.SetFloat("_Outside", 0f);
                    pass.SetFloat("_AllIris", 1f);
                    pass.SetVector("_Tint", new Vector4(1, 1, 1, 1));
                    rt = NewOutput(t, r);
                    Graphics.Blit(t, rt, pass, CCGpu.PassIris);
                    done[t] = rt;
                }
                m.SetTexture(layerTexProp, rt);
            }
            CCGpu.Mat.SetFloat("_AllIris", 0f);
        }

        static Color MapEyeColor(Color src, CCTexJob j, CCEyeSettings e)
        {
            Vector3 lab = CCMath.SrgbToLab(src);
            Vector3 lch = CCMath.ToLch(lab);
            if(lab.x > 0.86f && lch.y < 0.05f) return src;
            Vector3 top = CCMath.SrgbToLab(e.top), bot = CCMath.SrgbToLab(e.twoTone ? e.bottom : e.top);
            Vector3 target = Vector3.Lerp(bot, top, 0.5f);
            float rl = Mathf.Clamp(j.reference.x, 0.05f, 0.95f);
            float center = Mathf.Clamp(Mathf.Lerp(rl, target.x, e.lightness), 0.04f, 0.97f);
            float sh = Mathf.Max(e.shading, 0.05f);
            float L = lab.x <= rl ? center * Mathf.Pow(Mathf.Clamp01(lab.x / rl), sh)
                                  : 1f - (1f - center) * Mathf.Pow(Mathf.Clamp01((1f - lab.x) / (1f - rl)), sh);
            Vector3 rch = CCMath.ToLch(j.reference), tch = CCMath.ToLch(target);
            float dev = rch.y > 0.02f && lch.y > 0.02f ? CCMath.HueDelta(rch.z, lch.z) : 0f;
            float c = rch.y > 0.02f ? tch.y * Mathf.Clamp(lch.y / rch.y, 0.25f, 1.6f) : tch.y;
            Vector3 o = CCMath.FromLch(new Vector3(L, c, tch.z + dev * 0.25f));
            float pivot = Mathf.Lerp(j.reference.x, top.x, e.lightness);
            o.x = (o.x - pivot) * e.contrast + pivot + e.brightness;
            o.y *= e.saturation; o.z *= e.saturation;
            return CCMath.LabToSrgb(o, src.a);
        }

        // Mask export. Each mask is computed with the same space and blending as the recolor itself, so a
        // mask lines up exactly with what changed. Files: <texture>__color01_<hex>.png and <texture>__slot_<name>.png.
        // Each mask goes to write as soon as it is made and is destroyed afterwards.
        public void MakeMasks(CCOutfitSettings o, Action<string, Texture2D> write)
        {
            AssignRoles(o);
            Material pass = CCGpu.Mat;
            var slotFiles = new[] { new KeyValuePair<string, CCRole>("base", CCRole.Base), new KeyValuePair<string, CCRole>("pair", CCRole.Pair),
                                    new KeyValuePair<string, CCRole>("pop", CCRole.Pop), new KeyValuePair<string, CCRole>("detail", CCRole.Detail) };
            foreach(var j in outfitJobs)
            {
                if(j.source == null) continue;
                string baseName = SafeFileName(j.source.name);
                Vector2Int size = CCGpu.OutputSize(j.source);
                Action<string, Func<CCGroup, bool>> one = (name, sel) =>
                {
                    var entries = new Vector4[PaletteSize];
                    int count = Mathf.Min(PaletteSize, j.groups.Count);
                    bool any = false;
                    for(int i = 0; i < count; i++)
                    {
                        bool on = sel(j.groups[i]);
                        any |= on;
                        entries[i] = Lab4(j.space.Embed(j.groups[i].lab), on ? 1f : 0f);
                    }
                    if(!any) return;
                    pass.SetVectorArray("_Entries", entries);
                    pass.SetFloat("_Count", count);
                    pass.SetFloat("_BlendWidth", BlendWidth);
                    pass.SetVector("_Space", j.space.ShaderParams);
                    pass.SetTexture("_AnchorTex", j.anchorRT != null ? (Texture)j.anchorRT : Texture2D.blackTexture);
                    pass.SetFloat("_HasAnchors", j.anchorRT != null ? 1f : 0f);
                    pass.SetVector("_Tint", LinearTint(j.tint));
                    RenderTexture rt = CCGpu.NewMaskRT(size.x, size.y);
                    Texture2D t = null;
                    try
                    {
                        Graphics.Blit(j.Src, rt, pass, CCGpu.PassMask);
                        t = CCGpu.ReadBack(rt, true);
                        write(baseName + "__" + name + ".png", t);
                    }
                    finally
                    {
                        CCGpu.Release(rt);
                        if(t != null) UnityEngine.Object.DestroyImmediate(t);
                    }
                };
                for(int fi = 0; fi < families.Count; fi++)
                {
                    CCFamily f = families[fi];
                    one("color" + (fi + 1).ToString("00") + "_" + f.key.TrimStart('#').ToLowerInvariant(), g => g.family == f);
                }
                foreach(var kv in slotFiles)
                {
                    CCRole role = kv.Value;
                    one("slot_" + kv.Key, g => g.family != null && !g.family.change.IsIdentity && g.family.role == role);
                }
                one("slot_neutral", g => g.family != null && g.family.neutral && !g.family.dyed && g.family.role == CCRole.Auto && !g.family.change.IsIdentity);
                one("unchanged", g => g.family != null && g.family.change.IsIdentity);
            }
        }

        public static string SafeFileName(string s)
        {
            if(string.IsNullOrEmpty(s)) return "Texture";
            foreach(char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }
    }
}
