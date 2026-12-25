#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
using VRC.SDKBase.Editor.BuildPipeline;
#endif

namespace liltoon_MCR
{
    // Build-time shader variant stripper for Macaron/* and Hidden/Macaron/* shaders (O4 + O5 Slim):
    //   Rule 1 (Avatar & World builds): strip unused variants in LILMCR_PCSS_SHADOW, keeping only
    //          (SPOT + SHADOWS_DEPTH) and the shadowless DIRECTIONAL fallback.
    //   Rule 2 (VRChat Avatar builds only): clear the unused Meta pass.
    //   Rule 3 (VRChat Avatar builds only): strip static/dynamic lightmap and editor visualization variants.
    //   Rule 4 (VRChat Avatar builds only): clear passes of the shared ltspass_* shaders that no material using that shader draws
    //          (the back pass without a two-pass material, the outline passes without an outline).
    //   Rule 5 (VRChat Avatar builds only): strip the variants whose lilMCR keywords no material of the avatar has. Unity always
    //          adds the one without keywords. It holds all occlusion methods, is by far the slowest to compile, and is only used
    //          by a material with an animated method.
    // All rules use blacklist/exclusion checks so VR stereo, instancing, fog, local keywords, and realtime shadows
    // are always preserved. Third-party and world shaders outside Macaron/ are never touched.
    [InitializeOnLoad]
    public sealed class MacaronShaderStripper : IPreprocessShaders
    {
        private const string PrefDisableKey = "lilMCR.DisableShaderStripper";
        private const string MenuPath = MacaronCore.MenuRoot + "Disable Shader Stripper (アップロード最適化を無効化)";

        private static bool s_isVrcAvatarBuild;
        private static int s_passes;
        private static int s_in;
        private static int s_out;
        private static int s_metaCleared;
        private static int s_pcssStripped;
        private static int s_lightmapStripped;
        private static int s_unusedPassCleared;
        private static int s_unusedKeywordsStripped;
        private static long s_elapsedTicks;
        private static bool s_hasStats;
        private static bool s_avatarModeForStats;
        private static bool s_hasCachedDisabled;
        private static bool s_cachedDisabled;
        private static readonly Dictionary<Shader, bool> s_isMacaronShaderCache = new Dictionary<Shader, bool>();
        private static DateTime s_avatarBuildStart = DateTime.MaxValue;
        private static AvatarNeeds s_needs;

        // What the materials of the avatar in this build draw. Known is false when that could not be read: then nothing is
        // stripped because of it.
        internal sealed class AvatarNeeds
        {
            public bool Known;
            /// <summary>By name of a shared pass shader: the passes that the materials using it draw, null when not readable.</summary>
            public readonly Dictionary<string, HashSet<string>> Passes = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            /// <summary>By shader name, shared pass shaders included: the enabled keywords of each material that draws with it.</summary>
            public readonly Dictionary<string, List<string[]>> Materials = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);
        }

        // Pure-reflection handles for optional secondary build-error cleanup on IVRCSdkAvatarBuilderApi.
        private static bool s_disposed;
        private static FieldInfo s_panelWindowField;
        private static PropertyInfo s_panelWindowProp;
        private static MethodInfo s_tryGetBuilderClosed;
        private static EventInfo s_panelEnableEvent;
        private static Delegate s_panelEnableHandler;
        private static object s_boundBuilder;
        private static EventInfo s_buildFinishEvent;
        private static Delegate s_buildFinishHandler;
        private static EventInfo s_buildErrorEvent;
        private static Delegate s_buildErrorHandler;
#if LILMCR_PERF_DIAG
        private static bool s_loggedPerfDiagWarning;
#endif

        // Lazily initialized on first shader strip call (main thread during build) with zero per-variant allocations.
        private static class Keywords
        {
            internal static readonly ShaderKeyword Spot = new ShaderKeyword("SPOT");
            internal static readonly ShaderKeyword Directional = new ShaderKeyword("DIRECTIONAL");
            internal static readonly ShaderKeyword Point = new ShaderKeyword("POINT");
            internal static readonly ShaderKeyword PointCookie = new ShaderKeyword("POINT_COOKIE");
            internal static readonly ShaderKeyword DirectionalCookie = new ShaderKeyword("DIRECTIONAL_COOKIE");
            internal static readonly ShaderKeyword ShadowsDepth = new ShaderKeyword("SHADOWS_DEPTH");
            internal static readonly ShaderKeyword ShadowsCube = new ShaderKeyword("SHADOWS_CUBE");
            internal static readonly ShaderKeyword ShadowsScreen = new ShaderKeyword("SHADOWS_SCREEN");
            internal static readonly ShaderKeyword ShadowsSoft = new ShaderKeyword("SHADOWS_SOFT");
            internal static readonly ShaderKeyword LightmapShadowMixing = new ShaderKeyword("LIGHTMAP_SHADOW_MIXING");
            internal static readonly ShaderKeyword ShadowsShadowmask = new ShaderKeyword("SHADOWS_SHADOWMASK");
            internal static readonly ShaderKeyword MixedLightingSubtractive = new ShaderKeyword("_MIXED_LIGHTING_SUBTRACTIVE");
            internal static readonly ShaderKeyword LightmapOn = new ShaderKeyword("LIGHTMAP_ON");
            internal static readonly ShaderKeyword DirLightmapCombined = new ShaderKeyword("DIRLIGHTMAP_COMBINED");
            internal static readonly ShaderKeyword DynamicLightmapOn = new ShaderKeyword("DYNAMICLIGHTMAP_ON");
            internal static readonly ShaderKeyword EditorVisualization = new ShaderKeyword("EDITOR_VISUALIZATION");
        }

        static MacaronShaderStripper()
        {
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            InitSdkBuilderReflection();
        }

        public int callbackOrder { get { return 100; } }

        [MenuItem(MenuPath, false, 70)]
        private static void ToggleDisableStripper()
        {
            bool disabled = !EditorPrefs.GetBool(PrefDisableKey, false);
            EditorPrefs.SetBool(PrefDisableKey, disabled);
            if(s_hasCachedDisabled) s_cachedDisabled = disabled;
            Menu.SetChecked(MenuPath, disabled);
            Debug.Log("[lilMCR Stripper] Shader stripper " + (disabled ? "DISABLED" : "ENABLED") + " (" + PrefDisableKey + ").");
        }

        [MenuItem(MenuPath, true)]
        private static bool ValidateToggleDisableStripper()
        {
            Menu.SetChecked(MenuPath, EditorPrefs.GetBool(PrefDisableKey, false));
            return true;
        }

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            bool disabled = s_hasCachedDisabled
                ? s_cachedDisabled
                : EditorPrefs.GetBool(PrefDisableKey, false);
            if(disabled) return;
            if(shader == null || data == null) return;
            if(!IsMacaronShader(shader)) return;

            int inCount = data.Count;
            if(inCount == 0) return;

            long startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            bool avatarBuild = s_isVrcAvatarBuild;
            if(!s_hasStats)
            {
                s_hasStats = true;
                s_avatarModeForStats = avatarBuild;
            }
            else if(avatarBuild)
            {
                s_avatarModeForStats = true;
            }

            s_passes++;
            s_in += inCount;

            // Rule 2 (O5, Avatar builds only): avatars do not participate in baked lightmap GI Meta bounce.
            if(avatarBuild && snippet.passType == PassType.Meta)
            {
                s_metaCleared += inCount;
                data.Clear();
                s_elapsedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - startTicks;
                return;
            }

            if(avatarBuild)
            {
                if(s_needs == null) s_needs = ReadAvatarNeeds();
                // Rule 4 (Avatar builds only).
                if(IsUnusedPass(shader.name, snippet.passName, s_needs))
                {
                    s_unusedPassCleared += inCount;
                    data.Clear();
                    s_elapsedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - startTicks;
                    return;
                }
                // Rule 5 (Avatar builds only).
                s_unusedKeywordsStripped += StripUnusedKeywords(shader, data, s_needs);
            }

            bool isPcssPass = string.Equals(snippet.passName, "LILMCR_PCSS_SHADOW", StringComparison.Ordinal);
            if(isPcssPass || avatarBuild)
            {
                for(int i = data.Count - 1; i >= 0; i--)
                {
                    ShaderKeywordSet kws = data[i].shaderKeywordSet;

                    // Rule 1 (O4, Avatar & World builds): keep only dedicated PCSS spot depth shadows and shadowless DIRECTIONAL fallback.
                    if(isPcssPass && !IsAllowedPcssVariant(kws))
                    {
                        data.RemoveAt(i);
                        s_pcssStripped++;
                        continue;
                    }

                    // Rule 3 (O5, Avatar builds only): strip static/dynamic lightmap and editor visualization variants.
                    if(avatarBuild && HasForbiddenAvatarLightmapKeyword(kws))
                    {
                        data.RemoveAt(i);
                        s_lightmapStripped++;
                    }
                }
            }

            s_out += data.Count;
            s_elapsedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - startTicks;
        }

        private static bool IsSharedPassShader(string shaderName)
        {
            return shaderName.IndexOf("/ltspass_", StringComparison.Ordinal) >= 0;
        }

        /// <summary>True when passName belongs to a shared pass shader and no material of the avatar draws it.</summary>
        internal static bool IsUnusedPass(string shaderName, string passName, AvatarNeeds needs)
        {
            HashSet<string> drawn;
            if(!needs.Known || string.IsNullOrEmpty(passName) || !needs.Passes.TryGetValue(shaderName, out drawn)) return false;
            return drawn != null && !drawn.Contains(passName);
        }

        // Compares only the keywords that this stage of this pass has. A material whose exact variant is missing would draw with
        // a similar one, so then all of them stay.
        private static int StripUnusedKeywords(Shader shader, IList<ShaderCompilerData> data, AvatarNeeds needs)
        {
            List<string[]> materials;
            if(!needs.Known || !needs.Materials.TryGetValue(shader.name, out materials)) return 0;
            List<LocalKeyword> keywords = OwnKeywords(shader);
            if(keywords.Count == 0 || keywords.Count > 64) return 0;

            var variants = new ulong[data.Count];
            ulong stage = 0;
            for(int i = 0; i < variants.Length; i++)
            {
                ShaderKeywordSet set = data[i].shaderKeywordSet;
                for(int k = 0; k < keywords.Count; k++)
                    if(set.IsEnabled(keywords[k])) variants[i] |= 1UL << k;
                stage |= variants[i];
            }

            var used = new HashSet<ulong>();
            foreach(string[] enabled in materials)
            {
                ulong bits = 0;
                for(int k = 0; k < keywords.Count; k++)
                    if(Array.IndexOf(enabled, keywords[k].name) >= 0) bits |= 1UL << k;
                bits &= stage;
                if(used.Add(bits) && Array.IndexOf(variants, bits) < 0) return 0;
            }

            int before = data.Count;
            for(int i = before - 1; i >= 0; i--)
                if(!used.Contains(variants[i])) data.RemoveAt(i);
            return before - data.Count;
        }

        private static List<LocalKeyword> OwnKeywords(Shader shader)
        {
            var own = new List<LocalKeyword>();
            foreach(LocalKeyword keyword in shader.keywordSpace.keywords)
                if(keyword.name.StartsWith("_MCR_", StringComparison.Ordinal) || keyword.name.StartsWith("_LMP_", StringComparison.Ordinal)) own.Add(keyword);
            return own;
        }

        // The SDK saves the finished avatar (after NDMF, VRCFury and all callbacks) as this prefab and bundles nothing else, so its
        // dependencies are exactly the materials in the upload, those of animations included.
        private static AvatarNeeds ReadAvatarNeeds()
        {
            var needs = new AvatarNeeds();
            try
            {
                var roots = new List<UnityEngine.Object>();
                foreach(string file in Directory.GetFiles("Assets", "prefab-id-v1_*.prefab"))
                {
                    // A build that failed can leave its prefab behind.
                    if(File.GetLastWriteTimeUtc(file) < s_avatarBuildStart) continue;
                    var root = AssetDatabase.LoadAssetAtPath<GameObject>(file.Replace('\\', '/'));
                    if(root == null) return needs;
                    roots.Add(root);
                }
                if(roots.Count == 0) return needs;
                var materials = new List<Material>();
                foreach(UnityEngine.Object o in EditorUtility.CollectDependencies(roots.ToArray()))
                    if(o is Material) materials.Add((Material)o);
                AddNeeds(needs, materials);
                needs.Known = true;
            }
            catch(Exception e)
            {
                needs.Known = false;
                Debug.LogWarning("[lilMCR Stripper] " + e.Message);
            }
            return needs;
        }

        /// <summary>Adds what materials draw. Other shaders count too: a tool can wrap or copy a lilMCR shader.</summary>
        internal static void AddNeeds(AvatarNeeds needs, IEnumerable<Material> materials)
        {
            var sources = new Dictionary<Shader, List<string>>();
            foreach(Material m in materials)
            {
                if(m == null || m.shader == null) continue;
                List<string> names;
                if(!sources.TryGetValue(m.shader, out names)) sources[m.shader] = names = AddPasses(needs, m.shader);
                string[] keywords = m.shaderKeywords;
                foreach(string name in names)
                {
                    List<string[]> list;
                    if(!needs.Materials.TryGetValue(name, out list)) needs.Materials[name] = list = new List<string[]>();
                    list.Add(keywords);
                }
            }
        }

        // Returns the shaders that a material with this shader draws with: itself and the shared ones it takes passes from.
        private static List<string> AddPasses(AvatarNeeds needs, Shader shader)
        {
            var sources = new List<string> { shader.name };
            HashSet<string> names = null;
            foreach(UnityEngine.Object o in EditorUtility.CollectDependencies(new UnityEngine.Object[] { shader }))
            {
                var shared = o as Shader;
                if(shared == null || shared == shader || !IsSharedPassShader(shared.name)) continue;
                sources.Add(shared.name);
                if(names == null) names = PassNames(shader);
                HashSet<string> drawn;
                if(!needs.Passes.TryGetValue(shared.name, out drawn))
                    needs.Passes[shared.name] = drawn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(drawn == null) continue;
                // Every shader draws FORWARD or FORWARD_OUTLINE: without them the names were not readable.
                if(names.Contains("FORWARD") || names.Contains("FORWARD_OUTLINE")) drawn.UnionWith(names);
                else needs.Passes[shared.name] = null;
            }
            return sources;
        }

        private static HashSet<string> PassNames(Shader shader)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ShaderData shaderData = ShaderUtil.GetShaderData(shader);
            for(int s = 0; s < shaderData.SubshaderCount; s++)
            {
                ShaderData.Subshader subshader = shaderData.GetSubshader(s);
                for(int p = 0; p < subshader.PassCount; p++) names.Add(subshader.GetPass(p).Name);
            }
            return names;
        }

        private static bool IsAllowedPcssVariant(ShaderKeywordSet kws)
        {
            if(kws.IsEnabled(Keywords.Point)
                || kws.IsEnabled(Keywords.PointCookie)
                || kws.IsEnabled(Keywords.DirectionalCookie)
                || kws.IsEnabled(Keywords.ShadowsCube)
                || kws.IsEnabled(Keywords.ShadowsScreen)
                || kws.IsEnabled(Keywords.ShadowsSoft)
                || kws.IsEnabled(Keywords.LightmapShadowMixing)
                || kws.IsEnabled(Keywords.ShadowsShadowmask)
                || kws.IsEnabled(Keywords.MixedLightingSubtractive))
            {
                return false;
            }

            bool hasSpot = kws.IsEnabled(Keywords.Spot);
            bool hasDirectional = kws.IsEnabled(Keywords.Directional);
            bool hasShadowsDepth = kws.IsEnabled(Keywords.ShadowsDepth);

            // Category 1: SPOT + SHADOWS_DEPTH (no DIRECTIONAL).
            if(hasSpot && hasShadowsDepth && !hasDirectional)
                return true;

            // Category 2: shadowless DIRECTIONAL fallback (no SPOT, no SHADOWS_DEPTH).
            if(hasDirectional && !hasSpot && !hasShadowsDepth)
                return true;

            return false;
        }

        private static bool HasForbiddenAvatarLightmapKeyword(ShaderKeywordSet kws)
        {
            return kws.IsEnabled(Keywords.LightmapOn)
                || kws.IsEnabled(Keywords.DirLightmapCombined)
                || kws.IsEnabled(Keywords.DynamicLightmapOn)
                || kws.IsEnabled(Keywords.EditorVisualization);
        }

        private static bool IsMacaronShader(Shader shader)
        {
            bool isMacaron;
            if(s_hasCachedDisabled && s_isMacaronShaderCache.TryGetValue(shader, out isMacaron))
                return isMacaron;

            string shaderName = shader.name;
            isMacaron = !string.IsNullOrEmpty(shaderName)
                && (shaderName.StartsWith("Macaron/", StringComparison.Ordinal)
                    || shaderName.StartsWith("Hidden/Macaron/", StringComparison.Ordinal));

            if(s_hasCachedDisabled)
                s_isMacaronShaderCache[shader] = isMacaron;
            return isMacaron;
        }

        private static void CacheBuildStartPrefs()
        {
            s_cachedDisabled = EditorPrefs.GetBool(PrefDisableKey, false);
            s_hasCachedDisabled = true;
            s_isMacaronShaderCache.Clear();
        }

        internal static void ResetState()
        {
            s_isVrcAvatarBuild = false;
            s_passes = 0;
            s_in = 0;
            s_out = 0;
            s_metaCleared = 0;
            s_pcssStripped = 0;
            s_lightmapStripped = 0;
            s_unusedPassCleared = 0;
            s_unusedKeywordsStripped = 0;
            s_elapsedTicks = 0;
            s_hasStats = false;
            s_avatarModeForStats = false;
            s_hasCachedDisabled = false;
            s_cachedDisabled = false;
            s_isMacaronShaderCache.Clear();
            s_avatarBuildStart = DateTime.MaxValue;
            s_needs = null;
        }

        internal static void ResetStats(bool avatarMode)
        {
            s_passes = 0;
            s_in = 0;
            s_out = 0;
            s_metaCleared = 0;
            s_pcssStripped = 0;
            s_lightmapStripped = 0;
            s_unusedPassCleared = 0;
            s_unusedKeywordsStripped = 0;
            s_elapsedTicks = 0;
            s_hasStats = true;
            s_avatarModeForStats = avatarMode;
        }

        internal static void BeginAvatarBuild()
        {
            TryBindAvatarBuilder();
            s_isVrcAvatarBuild = true;
            s_avatarBuildStart = DateTime.UtcNow;
            s_needs = null;
            ResetStats(true);
            CacheBuildStartPrefs();
        }

        internal static void BeginNonAvatarBuild()
        {
            ResetState();
            ResetStats(false);
            CacheBuildStartPrefs();
        }

        internal static void OnAvatarPreprocess()
        {
            TryBindAvatarBuilder();
            s_isVrcAvatarBuild = true;
            s_avatarBuildStart = DateTime.UtcNow;
            s_needs = null;
            if(!s_hasStats)
                ResetStats(true);
            else
                s_avatarModeForStats = true;
            if(!s_hasCachedDisabled)
                CacheBuildStartPrefs();
        }

        internal static void FlushAndReset(bool allowZeroPassLog)
        {
            FlushSummary(allowZeroPassLog);
            ResetState();
        }

        private static void FlushSummary(bool allowZeroPassLog)
        {
            bool enabled = !(s_hasCachedDisabled ? s_cachedDisabled : EditorPrefs.GetBool(PrefDisableKey, false));
            bool shouldLog = s_passes > 0 || (s_hasStats && (!enabled || allowZeroPassLog));
            if(!shouldLog) return;

            double pct = s_in > 0 ? (100.0 * (s_in - s_out) / s_in) : 0.0;
            double ms = s_elapsedTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Debug.Log(string.Format(
                CultureInfo.InvariantCulture,
                "[lilMCR Stripper] enabled={0}, avatarMode={1}, passes={2}, in={3}, out={4} (-{5:F1}%), metaCleared={6}, pcssStripped={7}, lightmapStripped={8}, unusedPasses={9}, unusedKeywords={10}, ms={11:F1}",
                enabled,
                s_avatarModeForStats,
                s_passes,
                s_in,
                s_out,
                pct,
                s_metaCleared,
                s_pcssStripped,
                s_lightmapStripped,
                s_unusedPassCleared,
                s_unusedKeywordsStripped,
                ms));
        }

        private static void InitSdkBuilderReflection()
        {
            try
            {
                Assembly sdkBaseEditorAsm = null;
                Assembly sdk3AEditorAsm = null;
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for(int i = 0; i < loaded.Length; i++)
                {
                    Assembly asm = loaded[i];
                    if(asm == null) continue;
                    string asmName = asm.GetName().Name;
                    if(string.Equals(asmName, "VRC.SDKBase.Editor", StringComparison.Ordinal))
                        sdkBaseEditorAsm = asm;
                    else if(string.Equals(asmName, "VRC.SDK3A.Editor", StringComparison.Ordinal))
                        sdk3AEditorAsm = asm;
                    if(sdkBaseEditorAsm != null && sdk3AEditorAsm != null)
                        break;
                }

                if(sdkBaseEditorAsm == null || sdk3AEditorAsm == null)
                    return;

                Type panelType = sdkBaseEditorAsm.GetType("VRCSdkControlPanel", false);
                Type avatarBuilderType = sdk3AEditorAsm.GetType("VRC.SDK3A.Editor.IVRCSdkAvatarBuilderApi", false);
                if(panelType == null)
                    return;
                if(avatarBuilderType == null)
                {
#if LILMCR_PERF_DIAG
                    LogPerfDiagWarningOnce("VRCSdkControlPanel was found, but VRC.SDK3A.Editor.IVRCSdkAvatarBuilderApi is missing.");
#endif
                    return;
                }

                EventInfo panelEnableEvent = panelType.GetEvent("OnSdkPanelEnable", BindingFlags.Static | BindingFlags.Public);
                MethodInfo tryGetBuilderOpen = FindTryGetBuilderMethod(panelType);
                if(panelEnableEvent == null || tryGetBuilderOpen == null)
                {
#if LILMCR_PERF_DIAG
                    LogPerfDiagWarningOnce("VRCSdkControlPanel was found, but OnSdkPanelEnable or TryGetBuilder<T> is missing.");
#endif
                    return;
                }

                s_panelWindowField = panelType.GetField("window", BindingFlags.Static | BindingFlags.Public);
                s_panelWindowProp = s_panelWindowField == null
                    ? panelType.GetProperty("window", BindingFlags.Static | BindingFlags.Public)
                    : null;
                s_tryGetBuilderClosed = tryGetBuilderOpen.MakeGenericMethod(avatarBuilderType);

                Delegate panelHandler = CreateCompatibleHandler(
                    panelEnableEvent.EventHandlerType,
                    nameof(OnSdkPanelEnabled),
                    nameof(OnSdkPanelEnabledFallback));
                if(panelHandler != null)
                {
                    panelEnableEvent.AddEventHandler(null, panelHandler);
                    s_panelEnableEvent = panelEnableEvent;
                    s_panelEnableHandler = panelHandler;
                }

                EditorApplication.delayCall += TryBindAvatarBuilder;
            }
            catch(Exception)
            {
                // Degrade silently when VRCSDK is absent, World-only, or uses a different API layout.
            }
        }

        private static MethodInfo FindTryGetBuilderMethod(Type panelType)
        {
            MethodInfo[] methods = panelType.GetMethods(BindingFlags.Static | BindingFlags.Public);
            for(int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if(!string.Equals(m.Name, "TryGetBuilder", StringComparison.Ordinal)) continue;
                if(!m.IsGenericMethodDefinition) continue;
                if(m.GetGenericArguments().Length != 1) continue;
                ParameterInfo[] ps = m.GetParameters();
                if(ps.Length == 1 && ps[0].IsOut)
                    return m;
            }
            return null;
        }

        private static EventInfo FindInstanceEvent(Type runtimeType, string eventName)
        {
            if(runtimeType == null) return null;
            EventInfo ev = runtimeType.GetEvent(eventName, BindingFlags.Instance | BindingFlags.Public);
            if(ev != null) return ev;

            Type[] interfaces = runtimeType.GetInterfaces();
            for(int i = 0; i < interfaces.Length; i++)
            {
                ev = interfaces[i].GetEvent(eventName, BindingFlags.Instance | BindingFlags.Public);
                if(ev != null) return ev;
            }

            return runtimeType.GetEvent(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
        }

        private static Delegate CreateCompatibleHandler(Type handlerType, string primaryMethodName, string fallbackMethodName)
        {
            if(handlerType == null) return null;
            Type self = typeof(MacaronShaderStripper);
            MethodInfo primary = self.GetMethod(primaryMethodName, BindingFlags.Static | BindingFlags.NonPublic);
            if(primary != null)
            {
                Delegate d = Delegate.CreateDelegate(handlerType, primary, false);
                if(d != null) return d;
            }

            MethodInfo fallback = self.GetMethod(fallbackMethodName, BindingFlags.Static | BindingFlags.NonPublic);
            if(fallback != null)
                return Delegate.CreateDelegate(handlerType, fallback, false);

            return null;
        }

        private static void OnSdkPanelEnabled(object sender, EventArgs args)
        {
            ScheduleBindAvatarBuilder();
        }

        private static void OnSdkPanelEnabledFallback(object sender, object args)
        {
            ScheduleBindAvatarBuilder();
        }

        private static void ScheduleBindAvatarBuilder()
        {
            if(s_disposed) return;
            TryBindAvatarBuilder();
            EditorApplication.delayCall += TryBindAvatarBuilder;
        }

        private static void TryBindAvatarBuilder()
        {
            if(s_disposed || s_tryGetBuilderClosed == null) return;
            try
            {
                if(s_panelWindowField != null)
                {
                    if((s_panelWindowField.GetValue(null) as UnityEngine.Object) == null) return;
                }
                else if(s_panelWindowProp != null)
                {
                    if((s_panelWindowProp.GetValue(null, null) as UnityEngine.Object) == null) return;
                }

                object[] invokeArgs = new object[] { null };
                object okObj = s_tryGetBuilderClosed.Invoke(null, invokeArgs);
                if(!(okObj is bool) || !(bool)okObj) return;

                object builder = invokeArgs[0];
                if(builder == null || ReferenceEquals(s_boundBuilder, builder)) return;

                UnbindAvatarBuilder();

                Type builderType = builder.GetType();
                EventInfo finishEv = FindInstanceEvent(builderType, "OnSdkBuildFinish");
                EventInfo errorEv = FindInstanceEvent(builderType, "OnSdkBuildError");
                if(finishEv == null && errorEv == null)
                {
#if LILMCR_PERF_DIAG
                    LogPerfDiagWarningOnce("IVRCSdkAvatarBuilderApi instance was found, but OnSdkBuildFinish and OnSdkBuildError are missing.");
#endif
                    return;
                }

                if(finishEv != null)
                {
                    Delegate finishHandler = CreateCompatibleHandler(
                        finishEv.EventHandlerType,
                        nameof(OnSdkAvatarBuildEnded),
                        nameof(OnSdkAvatarBuildEndedFallback));
                    if(finishHandler != null)
                    {
                        finishEv.AddEventHandler(builder, finishHandler);
                        s_boundBuilder = builder;
                        s_buildFinishEvent = finishEv;
                        s_buildFinishHandler = finishHandler;
                    }
                }

                if(errorEv != null)
                {
                    Delegate errorHandler = CreateCompatibleHandler(
                        errorEv.EventHandlerType,
                        nameof(OnSdkAvatarBuildEnded),
                        nameof(OnSdkAvatarBuildEndedFallback));
                    if(errorHandler != null)
                    {
                        errorEv.AddEventHandler(builder, errorHandler);
                        s_boundBuilder = builder;
                        s_buildErrorEvent = errorEv;
                        s_buildErrorHandler = errorHandler;
                    }
                }
            }
            catch(Exception)
            {
                // Degrade silently when VRCSDK builder state or event layout differs.
            }
        }

        private static void OnSdkAvatarBuildEnded(object sender, string message)
        {
            FlushAndReset(false);
        }

        private static void OnSdkAvatarBuildEndedFallback(object sender, object args)
        {
            FlushAndReset(false);
        }

        private static void OnBeforeAssemblyReload()
        {
            s_disposed = true;
            UnbindAll();
            ResetState();
        }

        private static void UnbindAll()
        {
            try
            {
                AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            }
            catch(Exception) { }

            try
            {
                if(s_panelEnableEvent != null && s_panelEnableHandler != null)
                    s_panelEnableEvent.RemoveEventHandler(null, s_panelEnableHandler);
            }
            catch(Exception) { }
            s_panelEnableEvent = null;
            s_panelEnableHandler = null;

            UnbindAvatarBuilder();
        }

        private static void UnbindAvatarBuilder()
        {
            object builder = s_boundBuilder;
            EventInfo finishEv = s_buildFinishEvent;
            Delegate finishHandler = s_buildFinishHandler;
            EventInfo errorEv = s_buildErrorEvent;
            Delegate errorHandler = s_buildErrorHandler;

            s_boundBuilder = null;
            s_buildFinishEvent = null;
            s_buildFinishHandler = null;
            s_buildErrorEvent = null;
            s_buildErrorHandler = null;

            if(builder == null) return;
            try
            {
                if(finishEv != null && finishHandler != null)
                    finishEv.RemoveEventHandler(builder, finishHandler);
            }
            catch(Exception) { }
            try
            {
                if(errorEv != null && errorHandler != null)
                    errorEv.RemoveEventHandler(builder, errorHandler);
            }
            catch(Exception) { }
        }

#if LILMCR_PERF_DIAG
        private static void LogPerfDiagWarningOnce(string message)
        {
            if(s_loggedPerfDiagWarning) return;
            s_loggedPerfDiagWarning = true;
            Debug.LogWarning("[lilMCR Stripper] " + message);
        }
#endif
    }

    // Law 2: force-reset avatar build state before any Unity File -> Build / World BuildPlayer starts.
    internal sealed class MacaronShaderStripperPreprocessBuild : IPreprocessBuildWithReport
    {
        public int callbackOrder { get { return int.MinValue; } }

        public void OnPreprocessBuild(BuildReport report)
        {
            MacaronShaderStripper.BeginNonAvatarBuild();
        }
    }

    internal sealed class MacaronShaderStripperPostprocessBuild : IPostprocessBuildWithReport
    {
        public int callbackOrder { get { return int.MaxValue; } }

        public void OnPostprocessBuild(BuildReport report)
        {
            MacaronShaderStripper.FlushAndReset(true);
        }
    }

#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
    // Law 1 & Law 4: enable avatar stripping only for Avatar builds (never clear via delayCall), and explicitly lock off for World/Scene builds.
    public sealed class MacaronShaderStripperBuildRequested : IVRCSDKBuildRequestedCallback
    {
        public int callbackOrder { get { return -1000; } }

        public bool OnBuildRequested(VRCSDKRequestedBuildType requestedBuildType)
        {
            if(requestedBuildType == VRCSDKRequestedBuildType.Avatar)
                MacaronShaderStripper.BeginAvatarBuild();
            else
                MacaronShaderStripper.BeginNonAvatarBuild();
            return true;
        }
    }

    // Law 3: confirm avatar build state while excluding Play Mode emulators (Av3Emulator / Gesture Manager).
    public sealed class MacaronShaderStripperPreprocessAvatar : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return 200; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            try
            {
                if(!EditorApplication.isPlayingOrWillChangePlaymode)
                    MacaronShaderStripper.OnAvatarPreprocess();
            }
            catch(Exception e)
            {
                Debug.LogWarning("[lilMCR Stripper] " + e.Message);
            }
            return true;
        }
    }

    public sealed class MacaronShaderStripperPostprocessAvatar : IVRCSDKPostprocessAvatarCallback
    {
        public int callbackOrder { get { return int.MaxValue; } }

        public void OnPostprocessAvatar()
        {
            MacaronShaderStripper.FlushAndReset(true);
        }
    }
#endif
}
#endif
