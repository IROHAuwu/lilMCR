#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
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
        private static long s_elapsedTicks;
        private static bool s_hasStats;
        private static bool s_avatarModeForStats;
        private static bool s_hasCachedDisabled;
        private static bool s_cachedDisabled;
        private static readonly Dictionary<Shader, bool> s_isMacaronShaderCache = new Dictionary<Shader, bool>();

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
            s_elapsedTicks = 0;
            s_hasStats = false;
            s_avatarModeForStats = false;
            s_hasCachedDisabled = false;
            s_cachedDisabled = false;
            s_isMacaronShaderCache.Clear();
        }

        internal static void ResetStats(bool avatarMode)
        {
            s_passes = 0;
            s_in = 0;
            s_out = 0;
            s_metaCleared = 0;
            s_pcssStripped = 0;
            s_lightmapStripped = 0;
            s_elapsedTicks = 0;
            s_hasStats = true;
            s_avatarModeForStats = avatarMode;
        }

        internal static void BeginAvatarBuild()
        {
            TryBindAvatarBuilder();
            s_isVrcAvatarBuild = true;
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
                "[lilMCR Stripper] enabled={0}, avatarMode={1}, passes={2}, in={3}, out={4} (-{5:F1}%), metaCleared={6}, pcssStripped={7}, lightmapStripped={8}, ms={9:F1}",
                enabled,
                s_avatarModeForStats,
                s_passes,
                s_in,
                s_out,
                pct,
                s_metaCleared,
                s_pcssStripped,
                s_lightmapStripped,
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
