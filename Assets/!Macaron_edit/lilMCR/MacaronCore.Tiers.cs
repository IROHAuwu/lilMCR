#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if VRC_SDK_VRCSDK3
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    // Quality tiers. Part of MacaronCore (see MacaronCore.cs).
    public static partial class MacaronCore
    {
        //------------------------------------------------------------------------------------------
        // Quality tiers (one-click presets: Converter, Batch Settings, lilMCR PCSS Batch)
        //
        // Every Macaron (_MCR_) and lilMCR PCSS (_lilMCRPCSS_) value of the tier is written; PCSS values are skipped on
        // materials without PCSS. Not written: per-avatar data (avatar axis, world capture key), the shadow direction
        // chosen in the Converter, mask textures, and the PCSS light's own data (light ID, projection, reach) and the
        // avatar-wide "self shadows only" option. The occlusion method changes through SwitchOccMethod, so the
        // per-method settings of the method that is left are kept for a later manual switch.

        public const int TierLightest = 0, TierLight = 1, TierStandard = 2, TierHigh = 3, TierOverkill = 4;
        // Styles follow the quality tiers (TierStyleFirst..TierMax); the buttons show them in a block of their own.
        public const int TierStyleDeep = 5, TierStylePink = 6, TierStyleCyan = 7, TierStyleStd = 8;
        public const int TierStyleFirst = TierStyleDeep;
        /// <summary>The last tier (tiers are 0..TierMax).</summary>
        public const int TierMax = TierStyleStd;
        public const string TierStyleHeader = "風格化";
        public static readonly string[] TierLabels = { "最輕量", "輕量", "標準", "高品質", "Overkill", "POI風(濃)", "POI風(軟粉)", "POI風(軟青)", "POI風(超濃)" };
        // Order of the style buttons (the tier numbers stay as they are: materials store them).
        public static readonly int[] TierStyleOrder = { TierStyleDeep, TierStyleStd, TierStylePink, TierStyleCyan };
        public static readonly string[] TierTooltips =
        {
            "預估成本：角色像素 +40～70%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +50～90%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +80～140%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +110～190%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +280～500%（對比 lilMCR 全關），PCSS 陰影貼圖另佔約 256 MB 顯示記憶體。",
            "柔和 SSAO（最高品質，每像素 32 次取樣）搭配柔邊的接觸陰影。縫隙的陰影又深又窄，顏色跟著材質本身的顏色。",
            "柔和 SSAO（最高品質，每像素 32 次取樣）搭配細的接觸陰影，陰影帶粉色。粉色會套用到所有材質，要改請調「近處顏色」或把「帶入底色」調回 1。",
            "和「POI風(軟粉)」相同的柔和 SSAO 與細接觸陰影，陰影改為淡青色。顏色會套用到所有材質，要改請調「近處顏色」或把「帶入底色」調回 1。",
            "柔和 SSAO（最高品質，每像素 32 次取樣）範圍中等、顏色為黑色，搭配較長（5 cm）的灰色接觸陰影。影子比「POI風(濃)」更長、範圍更大，背光面也會整片變暗。",
        };

        private static KeyValuePair<string, Vector4> T(string name, float x, float y, float z, float w)
        {
            return new KeyValuePair<string, Vector4>(name, new Vector4(x, y, z, w));
        }

        // Base table = Ray March Standard. Every other tier is this table with some values changed
        // (WithOverrides), so every tier writes the same set of properties.
        private static readonly KeyValuePair<string, Vector4>[] TierBase_ =
        {
            T("_MCR_Active", 1f, 0f, 0f, 0f),
            T("_MCR_AdjActive", 1f, 0f, 0f, 0f),
            T("_MCR_AdjLocalOnly", 0f, 0f, 0f, 0f),
            T("_MCR_AdjBrightness", 1f, 0f, 0f, 0f),
            T("_MCR_AdjFixedBrightness", 0f, 0f, 0f, 0f),
            T("_MCR_AdjLightColorInfluence", 1f, 0f, 0f, 0f),
            T("_MCR_AdjLightPitch", 45f, 0f, 0f, 0f),
            T("_MCR_AdjLightStrength", 0f, 0f, 0f, 0f),
            T("_MCR_AdjLightYaw", 0f, 0f, 0f, 0f),
            T("_MCR_AdjShadowLock", 0f, 0f, 0f, 0f),
            T("_MCR_AdjShadowLockX", 0f, 0f, 0f, 0f),
            T("_MCR_AdjShadowLockZ", 0f, 0f, 0f, 0f),
            T("_MCR_AdjShadowPitch", 45f, 0f, 0f, 0f),
            T("_MCR_AdjShadowStrength", 0f, 0f, 0f, 0f),
            T("_MCR_AdjShadowYaw", 0f, 0f, 0f, 0f),
            T("_MCR_AdjSaturation", 1f, 0f, 0f, 0f),
            T("_MCR_AdjTemperature", 0f, 0f, 0f, 0f),
            T("_MCR_AlphaAware", 1f, 0f, 0f, 0f),
            T("_MCR_AlphaShadowCutoff", 0.5f, 0f, 0f, 0f),
            T("_MCR_Amount", 1f, 0f, 0f, 0f),
            T("_MCR_CasterMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_FloorBrightness", 0f, 0f, 0f, 0f),
            T("_MCR_GlobalMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_NormalSmooth", 1f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 1f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccAngle", 60f, 0f, 0f, 0f),
            T("_MCR_OccBlend", 0f, 0f, 0f, 0f),
            T("_MCR_OccContrast", 0f, 0f, 0f, 0f),
            T("_MCR_OccEnable", 1f, 0f, 0f, 0f),
            T("_MCR_OccFocus", 0.5f, 0f, 0f, 0f),
            T("_MCR_OccMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccMaskFlip", 0f, 0f, 0f, 0f),
            T("_MCR_OccMethod", 1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 1f, 0f, 0f, 0f),
            T("_MCR_OccReach", 0.02f, 0f, 0f, 0f),
            T("_MCR_OccReflection", 1f, 0f, 0f, 0f),
            T("_MCR_OccScaleMode", 0f, 0f, 0f, 0f),
            T("_MCR_OccScreenLOD", 1f, 0f, 0f, 0f),
            T("_MCR_OccSoftness", 1f, 0f, 0f, 0f),
            T("_MCR_OccThickness", 0.015f, 0f, 0f, 0f),
            T("_MCR_SSAOReach", 9.5f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowAlbedoTint", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0.4f, 0f, 0f, 0f),
            T("_MCR_ShadowEnable", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowJitter", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowLength", 0.005f, 0f, 0f, 0f),
            T("_MCR_ShadowMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowNormalReject", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowReject", 0.2f, 0f, 0f, 0f),
            T("_MCR_ShadowScreenLOD", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowSoftness", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowThickness", 0.0005f, 0f, 0f, 0f),
            T("_lilMCRPCSS_AlbedoTint", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_BackShadow", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_BlockerRange", 0.5f, 0f, 0f, 0f),
            T("_lilMCRPCSS_ConeEdge", 0.01f, 0f, 0f, 0f),
            T("_lilMCRPCSS_DepthBias", 0f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Enable", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_LightSize", 0.012f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MaxLevel", 0.0005f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 2f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Mode", 0f, 0f, 0f, 0f),
            T("_lilMCRPCSS_NormalBias", 4f, 0f, 0f, 0f),
            T("_lilMCRPCSS_PenumbraAlbedo", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_PenumbraSaturation", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_PenumbraTint", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_ScreenLOD", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_ShadowSaturation", 0.1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Strength", 1f, 0f, 0f, 0f),
            T("_MCR_FadeDistance", 0f, 5f, 0f, 0f),
            T("_MCR_OccTintFar", 0f, 0f, 0f, 1f),
            T("_MCR_OccTintNear", 0.37f, 0.37f, 0.37f, 1f),
            T("_MCR_SSAODepthReach", 0.04f, 0f, 0f, 0f),
            T("_MCR_SSAOBias", 0.0008f, 0f, 0f, 0f),
            T("_MCR_SSAOSpread", 0.35f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0.0025f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 0.4f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.22f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftRadius", 0.0165f, 0f, 0f, 0f),
            T("_MCR_SSAOEdgeReject", 0.3f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0.21960777f, 0.21960777f, 0.21960777f, 1f),
            T("_MCR_ShadowOffset", 0f, 0.001f, 0f, 0f),
            T("_lilMCRPCSS_ShadowColor", 0.7f, 0.7f, 0.7f, 1f),
            T("_lilMCRPCSS_PenumbraColor", 1f, 0.6f, 0.4f, 1f),
            T("_lilMCRPCSS_PenumbraColor2", 0.85f, 0.35f, 0.5f, 1f),
            // GTAO (shader defaults; no tier uses GTAO)
            T("_MCR_GTAOReach", 0.01f, 0f, 0f, 0f),
            T("_MCR_GTAODepthReach", 0.05f, 0f, 0f, 0f),
            T("_MCR_GTAOSoftness", 0.6f, 0f, 0f, 0f),
            T("_MCR_GTAOFullSteps", 0f, 0f, 0f, 0f),
            T("_MCR_GTAOWideAmount", 0f, 0f, 0f, 0f),
            T("_MCR_GTAOWideReach", 0.06f, 0f, 0f, 0f),
            // Uzumore: reset non-mesh options back to defaults, keeping per-mesh Layer Offset (_MCR_UzuBias) and
            // avatar-scaled Reach (_MCR_UzuAmount) intact for Folder/Project batch edits.
            T("_MCR_UzuEnable", 1f, 0f, 0f, 0f),
            T("_MCR_UzuBrightness", 0.2f, 0f, 0f, 0f),
            T("_MCR_UzuBackReject", 0.5f, 0f, 0f, 0f),
            T("_MCR_UzuSelf", 0f, 0f, 0f, 0f),
            T("_MCR_UzuMaskAmount", 1f, 0f, 0f, 0f),
            // Depth Rim Light: enabled on all quality tiers (0..4), disabled on POI styles (5..8).
            // Written explicitly on every tier so applying a tier always resets custom edits.
            T("_MCR_DepthRimEnable", 1f, 0f, 0f, 0f),
            T("_MCR_DepthRimColor", 1f, 1f, 1f, 1f),
            T("_MCR_DepthRimIntensity", 0.85f, 0f, 0f, 0f),
            T("_MCR_DepthRimDirection", 1f, 0f, 0f, 0f),
            T("_MCR_DepthRimWidth", 2f, 0f, 0f, 0f),
            T("_MCR_DepthRimThreshold", 0.03f, 0f, 0f, 0f),
            T("_MCR_DepthRimPower", 2.5f, 0f, 0f, 0f),
            T("_MCR_DepthRimAlbedoTint", 0.25f, 0f, 0f, 0f),
            T("_MCR_DepthRimMaskAmount", 1f, 0f, 0f, 0f),
        };

        // The other tiers are the base (High) tier with these values changed.
        private static readonly KeyValuePair<string, Vector4>[] TierLightest_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 0f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 0f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0.5f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0.5943396f, 0.5943396f, 0.5943396f, 1f),
            T("_MCR_SSAOReach", 2.5f, 0f, 0f, 0f),
            T("_MCR_SSAODepthReach", 0.016f, 0f, 0f, 0f),
            T("_MCR_SSAOBias", 0f, 0f, 0f, 0f),
            T("_MCR_SSAOSpread", 0.6f, 0f, 0f, 0f),
            T("_MCR_SSAOEdgeReject", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", -1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 1.5f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 0f, 0f, 0f, 0f),
        });

        // Standard: Ray March Standard from TierBase_, medium contact shadow, Low PCSS sampling.
        private static readonly KeyValuePair<string, Vector4>[] TierStandard_ = WithOverrides(new[]
        {
            T("_MCR_OccThickness", 0.005f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 0f, 0f, 0f, 0f),
        });

        // High: Ray March Fine (from TierBase_'s Ray March: 6 rays x 12 steps), the Standard tier's thin occluders,
        // medium contact shadow, Standard PCSS sampling (from TierBase_).
        private static readonly KeyValuePair<string, Vector4>[] HighOverrides =
        {
            T("_MCR_OccQuality", 2f, 0f, 0f, 0f),
            T("_MCR_OccThickness", 0.005f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 2f, 0f, 0f, 0f),
        };
        private static readonly KeyValuePair<string, Vector4>[] TierHigh_ = WithOverrides(HighOverrides);

        // Light: the Lightest SSAO at Standard quality, a Low contact shadow, Low PCSS sampling and minimum blur 2.
        private static readonly KeyValuePair<string, Vector4>[] TierLight_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 0f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 1f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0.5f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0.5943396f, 0.5943396f, 0.5943396f, 1f),
            T("_MCR_SSAOReach", 2.5f, 0f, 0f, 0f),
            T("_MCR_SSAODepthReach", 0.016f, 0f, 0f, 0f),
            T("_MCR_SSAOBias", 0f, 0f, 0f, 0f),
            T("_MCR_SSAOSpread", 0.6f, 0f, 0f, 0f),
            T("_MCR_SSAOEdgeReject", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 0f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 2f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 0f, 0f, 0f, 0f),
        });

        // (TierStandard_ and TierHigh_ are defined above.)

        // Overkill: everything at the highest quality.
        private static readonly KeyValuePair<string, Vector4>[] TierOverkill_ = WithOverrides(new[]
        {
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            // Enough directions at this quality for a mostly fixed pattern: far less grain.
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccThickness", 0.005f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 3f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 3f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 3f, 0f, 0f, 0f),
        });

        // Styles: looks to choose from, shown in their own block under the quality tiers. Each one is a tier of its own
        // (the High table with its overrides), so it can be applied, recorded and replaced like any other tier.

        // Deep soft creases: Soft SSAO at its best quality with a short Radius gathered near the pixel and the
        // contrast curve at its strongest (narrow, deep crease shading in the material's own color), and a soft-edged
        // contact shadow without the back side shade.
        private static readonly KeyValuePair<string, Vector4>[] TierStyleDeep_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 3f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccContrast", -1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 1f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0f, 0f, 0f, 1f),
            T("_MCR_SSAOEdgeReject", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftRadius", 0.004f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.7f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.7f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0f, 0f, 0f, 1f),
            T("_MCR_ShadowLength", 0.0079f, 0f, 0f, 0f),
            T("_MCR_ShadowSoftness", 12.69f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 2f, 0f, 0f, 0f),
            T("_MCR_ShadowJitter", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0f, 0f, 0f, 0f),
            T("_MCR_DepthRimEnable", 0f, 0f, 0f, 0f),
        });

        // Soft pink: Soft SSAO at its best quality with a wide, gentle falloff, and a thin contact shadow without the
        // back side shade. The shading is a fixed skin-shadow pink on every material (Albedo Tint off).
        private static readonly KeyValuePair<string, Vector4>[] StylePinkOverrides =
        {
            T("_MCR_OccMethod", 3f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 0.8f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0.856f, 0.698f, 0.724f, 1f),
            T("_MCR_SoftRadius", 0.0165f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.22f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0.0025f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 0.4f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0.896f, 0.706f, 0.769f, 1f),
            T("_MCR_ShadowJitter", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0f, 0f, 0f, 0f),
            T("_MCR_DepthRimEnable", 0f, 0f, 0f, 0f),
        };
        private static readonly KeyValuePair<string, Vector4>[] TierStylePink_ = WithOverrides(StylePinkOverrides);

        // Soft cyan: Soft pink with a pale cyan (#B2C9DA) for both the occlusion tint and the contact shadow.
        // (Soft SSAO only uses the near tint; the far tint is left alone so it cannot leak into another method.)
        private static readonly KeyValuePair<string, Vector4>[] TierStyleCyan_ = WithOverrides(StylePinkOverrides, new[]
        {
            T("_MCR_OccTintNear", 0.698f, 0.788f, 0.855f, 1f),
            T("_MCR_ShadowColor", 0.698f, 0.788f, 0.855f, 1f),
        });

        // Standard: Soft SSAO at its best quality with a medium Radius, a plain black tint and subtract blend, and a
        // longer gray contact shadow with most of the back side shade.
        private static readonly KeyValuePair<string, Vector4>[] TierStyleStd_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 3f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccBlend", 1f, 0f, 0f, 0f),
            T("_MCR_OccContrast", -0.2f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0f, 0f, 0f, 1f),
            T("_MCR_SSAOEdgeReject", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftRadius", 0.009f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.38f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0.0006f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 0.38f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.865f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0.311f, 0.311f, 0.311f, 1f),
            T("_MCR_ShadowLength", 0.05f, 0f, 0f, 0f),
            T("_MCR_ShadowThickness", 0.003f, 0f, 0f, 0f),
            // Keeps surfaces that face away from the light from shading themselves (long shadow, thick occluder).
            T("_MCR_ShadowNormalReject", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowSoftness", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 2f, 0f, 0f, 0f),
            T("_MCR_ShadowJitter", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 0.75f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0f, 0f, 0f, 0f),
            T("_MCR_DepthRimEnable", 0f, 0f, 0f, 0f),
        });

        // The base table with the override lists applied in order (a later list wins).
        private static KeyValuePair<string, Vector4>[] WithOverrides(params KeyValuePair<string, Vector4>[][] overrideLists)
        {
            var result = (KeyValuePair<string, Vector4>[])TierBase_.Clone();
            foreach(var overrides in overrideLists)
            {
                for(int i = 0; i < result.Length; i++)
                {
                    foreach(var o in overrides) if(o.Key == result[i].Key) result[i] = o;
                }
            }
            return result;
        }

        private static KeyValuePair<string, Vector4>[] TierValues(int tier)
        {
            switch(tier)
            {
                case TierLightest: return TierLightest_;
                case TierLight: return TierLight_;
                case TierHigh: return TierHigh_;
                case TierOverkill: return TierOverkill_;
                case TierStyleDeep: return TierStyleDeep_;
                case TierStylePink: return TierStylePink_;
                case TierStyleCyan: return TierStyleCyan_;
                case TierStyleStd: return TierStyleStd_;
                default: return TierStandard_;
            }
        }

        /// <summary>Applies a quality tier to one material. The caller records Undo and marks it dirty.</summary>
        public static void ApplyTier(Material m, int tier)
        {
            if(m == null || m.shader == null || !m.HasProperty(PropOccMethod)) return;
            bool isFur = m.shader.name.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0;
            KeyValuePair<string, Vector4>[] values = TierValues(tier);
            foreach(var kv in values)
            {
                if(kv.Key == PropOccMethod) { SwitchOccMethod(m, kv.Value.x); break; }
            }
            foreach(var kv in values)
            {
                if(kv.Key == PropOccMethod) continue;
                if(isFur && (kv.Key == "_MCR_OccEnable" || kv.Key == "_MCR_ShadowEnable" || kv.Key == "_MCR_DepthRimEnable")) continue;
                SetValue(m, kv.Key, kv.Value);
            }
            int applied = tier >= TierLightest && tier <= TierMax ? tier : TierStandard;
            m.SetOverrideTag(TierTag, applied.ToString(System.Globalization.CultureInfo.InvariantCulture));
            m.SetOverrideTag(LegacyTierTag, "");
            SyncShaderKeywords(m);
        }

        // The tier last applied to a material is kept in an override tag, so lilMCR PCSS can follow it when it is set up later.
        // "MCR_Tier" is an older 4-tier numbering (0 Lightest, 1 Light, 2 High, 3 Overkill), still read for older materials.
        private const string TierTag = "MCR_Tier2";
        private const string LegacyTierTag = "MCR_Tier";
        private static readonly int[] LegacyTierMap = { TierLightest, TierLight, TierHigh, TierOverkill };

        /// <summary>The quality tier last applied to the material, or -1 (never applied, or reset since).</summary>
        public static int AppliedTier(Material m)
        {
            if(m == null) return -1;
            var ns = System.Globalization.NumberStyles.Integer;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            int t;
            if(int.TryParse(m.GetTag(TierTag, false, ""), ns, ci, out t))
                return t >= TierLightest && t <= TierMax ? t : -1;
            if(int.TryParse(m.GetTag(LegacyTierTag, false, ""), ns, ci, out t) && t >= 0 && t < LegacyTierMap.Length)
                return LegacyTierMap[t];
            return -1;
        }

        /// <summary>The quality tier applied to most of the avatar's materials, or -1 when none has one.</summary>
        public static int AppliedTier(GameObject avatar)
        {
            if(avatar == null) return -1;
            int[] votes = new int[TierMax + 1];
            var seen = new HashSet<Material>();
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || !seen.Add(m)) continue;
                    int t = AppliedTier(m);
                    if(t >= 0) votes[t]++;
                }
            }
            int best = -1;
            for(int t = 0; t < votes.Length; t++) if(votes[t] > 0 && (best < 0 || votes[t] > votes[best])) best = t;
            return best;
        }

        /// <summary>Writes only the tier values whose names start with prefix (lilMCR PCSS values after its shader swap).</summary>
        public static void ApplyTierValues(Material m, int tier, string prefix)
        {
            if(m == null || m.shader == null) return;
            foreach(var kv in TierValues(tier)) if(kv.Key.StartsWith(prefix, StringComparison.Ordinal)) SetValue(m, kv.Key, kv.Value);
        }

        /// <summary>Per-avatar part of a tier that lives outside Macaron. lilMCR PCSS registers the shadow map
        /// resolution of its light here (Macaron cannot reference the add-on's assembly).</summary>
        public static event Action<GameObject, int> TierAppliedToAvatar;

        /// <summary>Call after ApplyTier on an avatar's materials.</summary>
        public static void ApplyTierToAvatar(GameObject avatar, int tier) { ApplyTierToAvatar(avatar, tier, null); }

        /// <summary>ApplyTierToAvatar that leaves the given materials alone (the Converter's excluded materials).</summary>
        public static void ApplyTierToAvatar(GameObject avatar, int tier, ICollection<Material> exclude)
        {
            string unused;
            ApplyTierToAvatar(avatar, tier, exclude, out unused);
        }

        internal static void ApplyTierToAvatar(GameObject avatar, int tier, ICollection<Material> exclude, out string uzumoreMessage)
        {
            uzumoreMessage = "";
            if(avatar == null) return;
            // The tier reset Uzumore's Reach / Layer Offset: set them for this avatar again.
            uzumoreMessage = MacaronUzumore.Setup(avatar, exclude);
            if(TierAppliedToAvatar != null) TierAppliedToAvatar(avatar, tier);
        }

        /// <summary>ApplyTier for several materials with one Undo step. Returns the number changed.</summary>
        public static int ApplyTier(IEnumerable<Material> materials, int tier)
        {
            var list = new List<Material>();
            foreach(Material m in materials) if(m != null && m.HasProperty(PropOccMethod) && !list.Contains(m)) list.Add(m);
            if(list.Count == 0) return 0;
            Undo.RecordObjects(list.ToArray(), "Macaron Quality Tier");
            foreach(Material m in list)
            {
                ApplyTier(m, tier);
                EditorUtility.SetDirty(m);
            }
            return list.Count;
        }

        // Highest value of _MCR_OccMethod (0 SSAO, 1 Ray March, 2 GTAO, 3 Soft SSAO).
        public const int MaxOccMethod = 3;

        public static void ClearOccMethodStore(Material m)
        {
            if(m == null) return;
            for(int method = 0; method <= MaxOccMethod; method++) m.SetOverrideTag(OccStoreTagName(method), "");
        }

        // Float / Range / Color / Vector properties only: name=x,y,z,w;...
        private static string SerializeProps(Material m, string[] names)
        {
            var sb = new System.Text.StringBuilder();
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach(string name in names)
            {
                int i = m.shader.FindPropertyIndex(name);
                if(i < 0) continue;
                Vector4 v = GetValue(m, name, m.shader.GetPropertyType(i));
                sb.Append(name).Append('=')
                  .Append(v.x.ToString("R", ci)).Append(',').Append(v.y.ToString("R", ci)).Append(',')
                  .Append(v.z.ToString("R", ci)).Append(',').Append(v.w.ToString("R", ci)).Append(';');
            }
            return sb.ToString();
        }

        private static void DeserializeProps(Material m, string data)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach(string entry in data.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = entry.IndexOf('=');
                if(eq <= 0) continue;
                string name = entry.Substring(0, eq);
                if(Array.IndexOf(OccSharedProps, name) < 0) continue;      // only the shared settings
                string[] parts = entry.Substring(eq + 1).Split(',');
                if(parts.Length != 4) continue;
                var v = new Vector4();
                bool ok = true;
                for(int c = 0; c < 4; c++)
                {
                    float f;
                    if(!float.TryParse(parts[c], System.Globalization.NumberStyles.Float, ci, out f)) { ok = false; break; }
                    v[c] = f;
                }
                if(ok) SetValue(m, name, v);
            }
        }

        private static Vector4 GetValue(Material m, string name, UnityEngine.Rendering.ShaderPropertyType type)
        {
            if(type == UnityEngine.Rendering.ShaderPropertyType.Color) { Color c = m.GetColor(name); return new Vector4(c.r, c.g, c.b, c.a); }
            if(type == UnityEngine.Rendering.ShaderPropertyType.Vector) return m.GetVector(name);
            return new Vector4(m.GetFloat(name), 0, 0, 0);
        }

        private static void SetValue(Material m, string name, Vector4 v)
        {
            int i = m.shader.FindPropertyIndex(name);
            if(i < 0) return;
            var type = m.shader.GetPropertyType(i);
            if(type == UnityEngine.Rendering.ShaderPropertyType.Color) m.SetColor(name, new Color(v.x, v.y, v.z, v.w));
            else if(type == UnityEngine.Rendering.ShaderPropertyType.Vector) m.SetVector(name, v);
#if UNITY_2021_1_OR_NEWER
            else if(type == UnityEngine.Rendering.ShaderPropertyType.Int) m.SetInt(name, Mathf.RoundToInt(v.x));
#endif
            else if(type == UnityEngine.Rendering.ShaderPropertyType.Float || type == UnityEngine.Rendering.ShaderPropertyType.Range) m.SetFloat(name, v.x);
        }

        private static bool IsAtDefault(Material m, string name)
        {
            int i = m.shader.FindPropertyIndex(name);
            if(i < 0) return false;
            var type = m.shader.GetPropertyType(i);
            Vector4 cur = GetValue(m, name, type);
            Vector4 def = type == UnityEngine.Rendering.ShaderPropertyType.Vector || type == UnityEngine.Rendering.ShaderPropertyType.Color
                ? m.shader.GetPropertyDefaultVectorValue(i)
                : new Vector4(m.shader.GetPropertyDefaultFloatValue(i), 0, 0, 0);
            return (cur - def).sqrMagnitude < 1e-10f;
        }

        public static void ResetPropertyToDefault(Material m, string name, bool includeTextures = true)
        {
            if(m == null || m.shader == null) return;
            int i = m.shader.FindPropertyIndex(name);
            if(i < 0) return;
            int space;
            Vector3 direction;
            if((name == PropShadowDirection || name == PropShadowSpace) && TryGetConvertedDirection(m, out space, out direction))
            {
                // The direction chosen in the Converter is this material's default.
                if(name == PropShadowDirection) m.SetVector(name, new Vector4(direction.x, direction.y, direction.z, 0f));
                else m.SetFloat(name, space);
                return;
            }
            SetToDefault(m, m.shader, i, includeTextures);
        }

        private static void SetToDefault(Material m, Shader shader, int i, bool includeTextures)
        {
            string name = shader.GetPropertyName(i);
            switch(shader.GetPropertyType(i))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    m.SetFloat(name, shader.GetPropertyDefaultFloatValue(i));
                    break;
                case ShaderPropertyType.Int:
                    m.SetInteger(name, shader.GetPropertyDefaultIntValue(i));
                    break;
                case ShaderPropertyType.Color:
                    m.SetColor(name, shader.GetPropertyDefaultVectorValue(i));
                    break;
                case ShaderPropertyType.Vector:
                    m.SetVector(name, shader.GetPropertyDefaultVectorValue(i));
                    break;
                case ShaderPropertyType.Texture:
                    if(!includeTextures) break;
                    m.SetTexture(name, null);
                    m.SetTextureScale(name, Vector2.one);
                    m.SetTextureOffset(name, Vector2.zero);
                    break;
            }
        }

        /// <summary>Copies one property (any type) from src to dst. Both must have it.</summary>
        public static void CopyProperty(Material src, Material dst, string name)
        {
            if(src == null || dst == null || dst.shader == null) return;
            if(!src.HasProperty(name) || !dst.HasProperty(name)) return;
            int i = dst.shader.FindPropertyIndex(name);
            if(i < 0) return;
            switch(dst.shader.GetPropertyType(i))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    dst.SetFloat(name, src.GetFloat(name));
                    break;
                case ShaderPropertyType.Int:
                    dst.SetInteger(name, src.GetInteger(name));
                    break;
                case ShaderPropertyType.Color:
                    dst.SetColor(name, src.GetColor(name));
                    break;
                case ShaderPropertyType.Vector:
                    dst.SetVector(name, src.GetVector(name));
                    break;
                case ShaderPropertyType.Texture:
                    dst.SetTexture(name, src.GetTexture(name));
                    dst.SetTextureScale(name, src.GetTextureScale(name));
                    dst.SetTextureOffset(name, src.GetTextureOffset(name));
                    break;
            }
        }

        public static Vector3 DefaultDirection()
        {
            Shader s = MainShader;
            if(s != null)
            {
                int i = s.FindPropertyIndex(PropShadowDirection);
                if(i >= 0)
                {
                    Vector4 v = s.GetPropertyDefaultVectorValue(i);
                    Vector3 d = new Vector3(v.x, v.y, v.z);
                    if(d.sqrMagnitude > 1e-6f) return d.normalized;
                }
            }
            return new Vector3(-0.35820895f, 0.23880596f, 0.9025841f).normalized;
        }

        /// <summary>The shader default of the Contact Shadow "方向基準" (0 Avatar / 1 Camera / 2 World).</summary>
        public static int DefaultSpace()
        {
            Shader s = MainShader;
            if(s != null)
            {
                int i = s.FindPropertyIndex(PropShadowSpace);
                if(i >= 0) return Mathf.Clamp(Mathf.RoundToInt(s.GetPropertyDefaultFloatValue(i)), 0, 2);
            }
            return 0;
        }

    }
}
#endif
