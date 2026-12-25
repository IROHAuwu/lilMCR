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
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    // Core: constants, shader helpers, capture pass, keywords, occlusion method switch, direction / axis, misc.
    // The rest of the class: MacaronCore.Table.cs, MacaronCore.Tiers.cs, MacaronCore.Ownership.cs.
    public static partial class MacaronCore
    {
        public const string ShaderRoot = "Macaron";
        public const string ShaderMain = ShaderRoot + "/lilToon";
        public const string PropPrefix = "_MCR_";
        public const string ConvertedMaterialsDir = "Assets/lilMCR/ConvertedMaterials";
        public const string LegacyConvertedMaterialsDir = "Assets/liltoon_MCR_ConvertedMaterials";
        public const string GeneratedDir = "Assets/lilMCR/Generated";
        public const string LegacyGeneratedDir = "Assets/liltoon_MCR_Generated";
        public const string ConvertedFolder = ConvertedMaterialsDir;
        public const string ConvertedSuffix = "_MCR";
        public const string DepthSourceName = MacaronContainer.LegacyDepthSourceName;   // legacy constant; new code uses MacaronContainer.DepthSourceName
        public const string MenuRoot = "Macaron/";

        /// <summary>True when path lies inside either the current (Assets/lilMCR/ConvertedMaterials) or legacy converted materials directory.</summary>
        public static bool IsConvertedMaterialsPath(string path)
        {
            if(string.IsNullOrEmpty(path)) return false;
            return path.StartsWith(ConvertedMaterialsDir + "/", StringComparison.Ordinal)
                || path.StartsWith(LegacyConvertedMaterialsDir + "/", StringComparison.Ordinal);
        }

        public const string FinishSection = "finishlook";
        internal const string FinishGT7 = "_MCR_FinishGT7";

        internal static bool IsFinishProperty(string name)
        {
            return name == FinishGT7 || IsMainLookProperty(name) || IsPcssLookProperty(name);
        }

        internal static bool SupportsFinish(Material m) { return SupportsFinishProperty(m, FinishGT7); }

        internal static bool SupportsFinishProperty(Material m, string property)
        {
            // Drawn by the PCSS pass: every family that has the pass has the property.
            if(IsPcssLookProperty(property))
                return m && m.HasProperty(property) && (property != PropPcssHalftone || SupportsFinishProperty(m, PropHalftone));
            if(!m || !m.shader || !m.HasProperty(FinishGT7) ||
               UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null ||
               SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 ||
               QualitySettings.activeColorSpace != ColorSpace.Linear) return false;
            FinishFamily family;
            if(!finishFamilies.TryGetValue(m.shader, out family))
            {
                switch(m.shader.name.Replace("Macaron/PCSS/", "Macaron/"))
                {
                    case "Macaron/lilToon":
                    case "Hidden/Macaron/OpaqueOutline":
                    case "Hidden/Macaron/Cutout":
                    case "Hidden/Macaron/CutoutOutline":
                    case "Hidden/Macaron/Tessellation/Opaque":
                    case "Hidden/Macaron/Tessellation/OpaqueOutline":
                    case "Hidden/Macaron/Tessellation/Cutout":
                    case "Hidden/Macaron/Tessellation/CutoutOutline": family = FinishFamily.Solid; break;
                    case "Hidden/Macaron/Transparent":
                    case "Hidden/Macaron/TransparentOutline":
                    case "Hidden/Macaron/OnePassTransparent":
                    case "Hidden/Macaron/OnePassTransparentOutline":
                    case "Hidden/Macaron/TwoPassTransparent":
                    case "Hidden/Macaron/TwoPassTransparentOutline":
                    case "Hidden/Macaron/Tessellation/Transparent":
                    case "Hidden/Macaron/Tessellation/TransparentOutline":
                    case "Hidden/Macaron/Tessellation/OnePassTransparent":
                    case "Hidden/Macaron/Tessellation/OnePassTransparentOutline":
                    case "Hidden/Macaron/Tessellation/TwoPassTransparent":
                    case "Hidden/Macaron/Tessellation/TwoPassTransparentOutline": family = FinishFamily.Transparent; break;
                    default: family = FinishFamily.None; break;
                }
                finishFamilies[m.shader] = family;
            }
            return family == FinishFamily.Solid || (family == FinishFamily.Transparent && IsFinishProperty(property));
        }

        private enum FinishFamily { None, Solid, Transparent }

        // Shader.name builds a new string on every read, and the windows ask for every row and material on every GUI event.
        private static readonly Dictionary<Shader, FinishFamily> finishFamilies = new Dictionary<Shader, FinishFamily>();

        // A shader gets another name only by an import.
        private sealed class FinishFamilyPostprocessor : AssetPostprocessor
        {
            private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
            {
                if(finishFamilies.Count > 0 && (HasShader(importedAssets) || HasShader(deletedAssets))) finishFamilies.Clear();
            }

            private static bool HasShader(string[] paths)
            {
                foreach(string p in paths)
                    if(p.EndsWith(".lilcontainer", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }

        public const string PropShadowSpace = "_MCR_ShadowSpace";
        public const string PropShadowDirection = "_MCR_ShadowDirection";
        public static readonly string[] BasisProps = { "_MCR_AvatarBasisX", "_MCR_AvatarBasisY", "_MCR_AvatarBasisZ" };

        // Stored in Traditional Chinese; draw them through ML.T / ML.TA. Must stay above Sections (static init order).
        public static readonly string[] SpaceLabels = { "跟隨角色", "跟隨鏡頭", "世界座標" };
        public static readonly string[] SpaceHelp =
        {
            "從角色正面看的方向。角色轉身、走動時，影子方向跟著角色一起轉，不受世界光源影響。",
            "以畫面為基準：不論從哪個角度看，影子都落在畫面上的同一個方向。",
            "以世界座標 X / Y / Z 為基準（前後 = Z 軸）。"
        };

        public static readonly List<MacaronSection> Sections = BuildSections();

        /// <summary>Standard lilToon settings shown in Batch Settings ("lilToon 標準設定"). These are lilToon's own
        /// properties: the material Inspector never draws them (lilToon does), Macaron's reset / copy / tiers never touch them.</summary>
        public static readonly List<MacaronSection> LilToonSections = BuildLilToonSections();

        //------------------------------------------------------------------------------------------
        // Shader helpers

        public static Shader MainShader { get { return Shader.Find(ShaderMain); } }

        public static bool IsMacaronShader(Shader shader)
        {
            if(shader == null) return false;
            // "Macaron/lilToon" and the hidden variants "Hidden/Macaron/..."
            string n = shader.name;
            return n.StartsWith(ShaderRoot + "/", StringComparison.Ordinal) || n.StartsWith("Hidden/" + ShaderRoot + "/", StringComparison.Ordinal);
        }

        public static bool IsMacaronMaterial(Material m)
        {
            return m != null && IsMacaronShader(m.shader);
        }

        public static bool IsBasisProp(string name)
        {
            return Array.IndexOf(BasisProps, name) >= 0;
        }

        /// <summary>Per-avatar data written by the tools: never reset, copied or batch-edited.</summary>
        public static bool IsAvatarDataProp(string name)
        {
            // _MCR_UzuIsLocal: animated by the IsLocal layer (Uzumore, Local Only), its stored value must stay 0.
            return IsBasisProp(name) || name == "_MCR_WorldCapture" || name == "_MCR_UzuIsLocal" || name == PropRimBody || name == PropRimScale;
        }

        /// <summary>Set per mesh (Uzumore Layer Offset: inner meshes larger): editable, but never copied from one material
        /// to another (Copy / Paste settings, "Apply all settings of this material").</summary>
        public static bool IsPerMeshProp(string name)
        {
            return name == "_MCR_UzuBias";
        }

        //------------------------------------------------------------------------------------------
        // World capture pass (MCR_WORLD_CAPTURE, LightMode "Always")
        //
        // The pass is submitted for every camera that sees the material, even though it only draws inside this
        // avatar's own world-shadow capture (_MCR_WorldCapture.w = capture key). Materials without a capture key
        // switch it off per material. Material.SetShaderPassEnabled works by LightMode, so this is only done
        // when the capture pass is the shader's single "Always" pass; otherwise the pass stays on (safe default).
        // The capture key is static per material (never animated), so the pass state is derived from it.

        public const string CaptureLightMode = "Always";
        public const string CapturePassName = "MCR_WORLD_CAPTURE";
        // Not cached: lilToon regenerates the shader in place, and a pass scan is a few iterations.
        private static readonly HashSet<string> warnedAlways = new HashSet<string>();

        /// <summary>True when the capture pass is the only "Always" pass of the shader (safe to toggle by LightMode).</summary>
        public static bool CapturePassToggleable(Material m)
        {
            Shader shader = m == null ? null : m.shader;
            if(shader == null) return false;
            bool result;
#if UNITY_2021_2_OR_NEWER
            int always = 0;
            bool hasCapture = false;
            var lightMode = new ShaderTagId("LightMode");
            for(int i = 0; i < shader.passCount; i++)
            {
                if(shader.FindPassTagValue(i, lightMode).name != CaptureLightMode) continue;
                always++;
                hasCapture |= m.GetPassName(i) == CapturePassName;
            }
            result = always == 1 && hasCapture;
            if(always > 1 && warnedAlways.Add(shader.name))
                Debug.LogWarning("[lilMCR] " + shader.name + ": more than one \"Always\" pass; the world capture pass is left enabled.");
#else
            result = false;
#endif
            return result;
        }

        // Skin: the detail texture shipped with lilMCR (Textures/MCR_SkinDetail.png).
        public const string SkinTexGuid = "c3a1f0d2b7e44c6f9a58d1e2037b64aa";

        // Cloth fiber: plain weave (Textures/MCR_ClothDetail.png), same channel layout as the skin texture.
        public const string ClothTexGuid = "d4b2e1c3a8f55d70ab69e2f3148c75bb";

        // Dedicated per-kind detail textures (RG normal, B cavity, A variation):
        //   Stocking / Silk / Knit: packed from Poly Haven CC0 scans (cotton_jersey, crepe_satin, knitted_fleece).
        //   Leather / Brushed Metal: packed from ambientCG CC0 scans (Leather026, Metal009 + scratches).
        //   Hair Strand: procedural seamless multi-lock strand detail texture.
        public const string StockingTexGuid     = "a1c3e5f7091b42d48e6a2c4d8f01b2c3";
        public const string SilkTexGuid         = "b2d4f6a8102c43e59f7b3d5e9a12c3d4";
        public const string KnitTexGuid         = "c3e5a7b9213d44f6a08c4e6fab23d4e5";
        public const string LeatherTexGuid      = "d4f6b8ca324e45a7b19d5f70bc34e5f6";
        public const string BrushedMetalTexGuid = "e5a7c9db435f46b8c2ae6081cd45f6a7";
        public const string HairTexGuid         = "f6b8daec546047c9d3bf7192de56a7b8";

        public const string PropSkinKind = "_MCR_SkinKind";

        private static readonly Dictionary<string, float> BundledSkinKindByGuid = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { SkinTexGuid, 0f },
            { ClothTexGuid, 1f },
            { StockingTexGuid, 3f },
            { SilkTexGuid, 4f },
            { KnitTexGuid, 5f },
            { LeatherTexGuid, 6f },
            { BrushedMetalTexGuid, 7f },
            { HairTexGuid, 8f },
        };

        private static bool IsBundledSkinTexture(Texture t)
        {
            if(t == null) return false;
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(t));
            return !string.IsNullOrEmpty(guid) && BundledSkinKindByGuid.ContainsKey(guid);
        }

        /// <summary>Clears _MCR_SkinTex when it holds one of lilMCR's bundled detail textures (preserving custom user textures).</summary>
        public static void ClearBundledSkinTexture(Material m)
        {
            if(m == null || !m.HasProperty("_MCR_SkinTex")) return;
            if(IsBundledSkinTexture(m.GetTexture("_MCR_SkinTex"))) m.SetTexture("_MCR_SkinTex", null);
        }

        private static bool IsNormalMapAsset(Texture t)
        {
            if(t == null) return false;
            TextureImporter importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;
            return importer != null && importer.textureType == TextureImporterType.NormalMap;
        }

        private static bool IsCustomNormalKind(float kind)
        {
            return Mathf.Abs(kind - 2f) < 0.5f;
        }

        private static string SkinKindTexGuid(Material m)
        {
            int kind = m.HasProperty(PropSkinKind) ? Mathf.RoundToInt(m.GetFloat(PropSkinKind)) : 0;
            SkinKindPreset p;
            return SkinKindPresets.TryGetValue(kind, out p) ? p.TexGuid : SkinTexGuid;
        }

        private struct SkinKindPreset
        {
            public string TexGuid;
            public float Detail, LilNormal, Even, Size, Tiling, Wide, Specular, Smoothness, Aniso, SpecTint, Sheen, Scatter, Coat, CoatSmooth, CoatWet, Sheer, SheerPower, Mottle;
            public Color MottleColor, SheerColor;
        }

        private static readonly Dictionary<int, SkinKindPreset> SkinKindPresets = new Dictionary<int, SkinKindPreset>
        {
            // 0: Skin
            { 0, new SkinKindPreset { TexGuid = SkinTexGuid, Detail = 1.0f, LilNormal = 1.0f, Even = 1f, Size = 0.04f, Tiling = 30f, Wide = 0f, Specular = 1.5f, Smoothness = 0.5f, Aniso = 0f, SpecTint = 0f, Sheen = 0.3f, Scatter = 0.5f, Coat = 0f, CoatSmooth = 0.92f, CoatWet = 0f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0.35f, MottleColor = new Color(0.8f, 0.52f, 0.48f, 1f) } },
            // 1: Cloth Fiber
            { 1, new SkinKindPreset { TexGuid = ClothTexGuid, Detail = 1.0f, LilNormal = 0.8f, Even = 1f, Size = 0.06f, Tiling = 16f, Wide = 0f, Specular = 0.25f, Smoothness = 0.15f, Aniso = 0f, SpecTint = 0.25f, Sheen = 0.65f, Scatter = 0f, Coat = 0f, CoatSmooth = 0.85f, CoatWet = 0f, Sheer = 0.15f, SheerColor = new Color(0.90f, 0.90f, 0.92f, 1f), SheerPower = 3.2f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 3: Stocking (fine sheer weft-knit nylon)
            { 3, new SkinKindPreset { TexGuid = StockingTexGuid, Detail = 0.90f, LilNormal = 0.65f, Even = 1f, Size = 0.18f, Tiling = 10f, Wide = 0f, Specular = 1.1f, Smoothness = 0.55f, Aniso = 0.55f, SpecTint = 0.35f, Sheen = 0.85f, Scatter = 0.10f, Coat = 0f, CoatSmooth = 0.90f, CoatWet = 0f, Sheer = 0.75f, SheerColor = new Color(0.10f, 0.09f, 0.12f, 1f), SheerPower = 2.0f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 4: Silk / Satin (fine diagonal satin twill weave)
            { 4, new SkinKindPreset { TexGuid = SilkTexGuid, Detail = 0.55f, LilNormal = 0.55f, Even = 1f, Size = 0.20f, Tiling = 10f, Wide = 0f, Specular = 1.85f, Smoothness = 0.78f, Aniso = 0.72f, SpecTint = 0.55f, Sheen = 0.55f, Scatter = 0f, Coat = 0.15f, CoatSmooth = 0.88f, CoatWet = 0f, Sheer = 0.40f, SheerColor = new Color(0.96f, 0.94f, 0.98f, 1f), SheerPower = 2.4f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 5: Knit / Wool (chunky interlocking knit loops)
            { 5, new SkinKindPreset { TexGuid = KnitTexGuid, Detail = 1.25f, LilNormal = 1.0f, Even = 1f, Size = 0.22f, Tiling = 6f, Wide = 0.15f, Specular = 0.20f, Smoothness = 0.10f, Aniso = -0.35f, SpecTint = 0.45f, Sheen = 0.85f, Scatter = 0f, Coat = 0f, CoatSmooth = 0.80f, CoatWet = 0f, Sheer = 0.35f, SheerColor = new Color(0.95f, 0.93f, 0.90f, 1f), SheerPower = 2.8f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 6: Leather (uniform organic pebble grain)
            { 6, new SkinKindPreset { TexGuid = LeatherTexGuid, Detail = 1.15f, LilNormal = 1.0f, Even = 1f, Size = 0.20f, Tiling = 7f, Wide = 0.25f, Specular = 1.65f, Smoothness = 0.62f, Aniso = 0f, SpecTint = 0.10f, Sheen = 0.25f, Scatter = 0f, Coat = 0.45f, CoatSmooth = 0.86f, CoatWet = 0.15f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0.12f, MottleColor = new Color(0.45f, 0.40f, 0.36f, 1f) } },
            // 7: Brushed Metal (directional brushed hairline + scratches)
            { 7, new SkinKindPreset { TexGuid = BrushedMetalTexGuid, Detail = 0.85f, LilNormal = 0.90f, Even = 0f, Size = 0.20f, Tiling = 6f, Wide = 0f, Specular = 2.40f, Smoothness = 0.72f, Aniso = 0.78f, SpecTint = 0.95f, Sheen = 0.20f, Scatter = 0f, Coat = 0.20f, CoatSmooth = 0.94f, CoatWet = 0f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 8: Hair Strand (multi-lock silky vertical strands)
            { 8, new SkinKindPreset { TexGuid = HairTexGuid, Detail = 0.85f, LilNormal = 0.50f, Even = 0f, Size = 0.18f, Tiling = 8f, Wide = 0f, Specular = 1.50f, Smoothness = 0.65f, Aniso = -0.75f, SpecTint = 0.55f, Sheen = 0.30f, Scatter = 0.15f, Coat = 0.15f, CoatSmooth = 0.90f, CoatWet = 0f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
        };

        private static void SetColorIfPresent(Material m, string prop, Color val)
        {
            if(m.HasProperty(prop)) m.SetColor(prop, val);
        }

        private struct IndentPresetData
        {
            public float MaxDepth, Softness, Sharpness, Bulge, SideSquish, NormalStrength, BackFade;
            public float TintStrength, TintBlend, TintFalloff;
            public float CreaseStrength;
            public float ShadowIntensity, ShadowAlbedoTint, ShadowSoftness, ShadowFalloff;
            public Color TintColor, CreaseColor, ShadowColor;
        }

        private static readonly Dictionary<MacaronIndentPreset, IndentPresetData> IndentPresets = new Dictionary<MacaronIndentPreset, IndentPresetData>
        {
            {
                MacaronIndentPreset.SoftFace, new IndentPresetData
                {
                    MaxDepth = 0.005f, Softness = 0.010f, Sharpness = 0.90f, Bulge = 0.08f, SideSquish = 0.20f,
                    NormalStrength = 0.40f, BackFade = 0.95f,
                    TintStrength = 0.22f, TintColor = new Color(0.98f, 0.58f, 0.58f, 1f), TintBlend = 0f, TintFalloff = 1.10f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.82f, 0.64f, 0.64f, 1f),
                    ShadowIntensity = 0.28f, ShadowColor = new Color(0.74f, 0.62f, 0.64f, 1f), ShadowAlbedoTint = 0.70f,
                    ShadowSoftness = 1.25f, ShadowFalloff = 1.30f,
                }
            },
            {
                MacaronIndentPreset.SoftSkin, new IndentPresetData
                {
                    MaxDepth = 0.006f, Softness = 0.012f, Sharpness = 1.00f, Bulge = 0.15f, SideSquish = 0.35f,
                    NormalStrength = 0.55f, BackFade = 0.85f,
                    TintStrength = 0.26f, TintColor = new Color(0.96f, 0.54f, 0.54f, 1f), TintBlend = 0f, TintFalloff = 1.00f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.76f, 0.56f, 0.56f, 1f),
                    ShadowIntensity = 0.35f, ShadowColor = new Color(0.68f, 0.56f, 0.58f, 1f), ShadowAlbedoTint = 0.65f,
                    ShadowSoftness = 1.35f, ShadowFalloff = 1.20f,
                }
            },
            {
                MacaronIndentPreset.SquishyCheek, new IndentPresetData
                {
                    MaxDepth = 0.010f, Softness = 0.016f, Sharpness = 0.85f, Bulge = 0.25f, SideSquish = 0.40f,
                    NormalStrength = 0.60f, BackFade = 0.85f,
                    TintStrength = 0.32f, TintColor = new Color(0.98f, 0.50f, 0.52f, 1f), TintBlend = 0f, TintFalloff = 1.15f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.76f, 0.55f, 0.56f, 1f),
                    ShadowIntensity = 0.35f, ShadowColor = new Color(0.68f, 0.55f, 0.58f, 1f), ShadowAlbedoTint = 0.65f,
                    ShadowSoftness = 1.45f, ShadowFalloff = 1.20f,
                }
            },
            {
                MacaronIndentPreset.Cloth, new IndentPresetData
                {
                    MaxDepth = 0.007f, Softness = 0.009f, Sharpness = 1.35f, Bulge = 0.08f, SideSquish = 0.15f,
                    NormalStrength = 0.75f, BackFade = 0.90f,
                    TintStrength = 0.00f, TintColor = new Color(0.85f, 0.85f, 0.88f, 1f), TintBlend = 1f, TintFalloff = 1.00f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.64f, 0.64f, 0.70f, 1f),
                    ShadowIntensity = 0.40f, ShadowColor = new Color(0.58f, 0.58f, 0.64f, 1f), ShadowAlbedoTint = 0.75f,
                    ShadowSoftness = 1.25f, ShadowFalloff = 1.10f,
                }
            },
        };

        /// <summary>Applies a curated Contact Indent feel/shading preset to m. Caller records Undo / marks dirty.</summary>
        public static void ApplyIndentPreset(Material m, MacaronIndentPreset preset)
        {
            if(m == null || !IndentPresets.TryGetValue(preset, out IndentPresetData d)) return;
            SetFloatIfPresent(m, "_MCR_IndentMaxDepth", d.MaxDepth);
            SetFloatIfPresent(m, "_MCR_IndentSoftness", d.Softness);
            SetFloatIfPresent(m, "_MCR_IndentSharpness", d.Sharpness);
            SetFloatIfPresent(m, "_MCR_IndentBulge", d.Bulge);
            SetFloatIfPresent(m, "_MCR_IndentSideSquish", d.SideSquish);
            SetFloatIfPresent(m, "_MCR_IndentNormalStrength", d.NormalStrength);
            SetFloatIfPresent(m, "_MCR_IndentBackFade", d.BackFade);
            SetFloatIfPresent(m, "_MCR_IndentTintStrength", d.TintStrength);
            SetColorIfPresent(m, "_MCR_IndentTintColor", d.TintColor);
            SetFloatIfPresent(m, "_MCR_IndentTintBlend", d.TintBlend);
            SetFloatIfPresent(m, "_MCR_IndentTintFalloff", d.TintFalloff);
            SetFloatIfPresent(m, "_MCR_IndentCreaseStrength", d.CreaseStrength);
            SetColorIfPresent(m, "_MCR_IndentCreaseColor", d.CreaseColor);
            SetFloatIfPresent(m, "_MCR_IndentShadowIntensity", d.ShadowIntensity);
            SetColorIfPresent(m, "_MCR_IndentShadowColor", d.ShadowColor);
            SetFloatIfPresent(m, "_MCR_IndentShadowAlbedoTint", d.ShadowAlbedoTint);
            SetFloatIfPresent(m, "_MCR_IndentShadowSoftness", d.ShadowSoftness);
            SetFloatIfPresent(m, "_MCR_IndentShadowFalloff", d.ShadowFalloff);
        }

        /// <summary>True when a material name looks like eyes, eyelashes, teeth, tongue, or hair (typically skipped for skin indentation).</summary>
        public static bool IsLikelyDelicateNonSkinMaterial(Material m)
        {
            if(m == null) return false;
            string n = m.name.ToLowerInvariant();
            if(n.IndexOf("lash", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("brow", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("cornea", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("iris", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("pupil", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("highlight", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("sclera", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("tear", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("tooth", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("teeth", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("tongue", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("hair", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("ahoge", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("bangs", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("twintail", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("まつげ", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("まつ毛", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("瞳", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("眉", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("白目", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("歯", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("舌", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("髪", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("目", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
            if(n.IndexOf("eye", StringComparison.Ordinal) >= 0 &&
               n.IndexOf("eyelid", StringComparison.Ordinal) < 0 &&
               n.IndexOf("face", StringComparison.Ordinal) < 0)
            {
                return true;
            }
            return false;
        }

        private static void SetFloatIfPresent(Material m, string prop, float val)
        {
            if(m.HasProperty(prop)) m.SetFloat(prop, val);
        }

        /// <summary>Kind popup changed: sets the starting values of that kind and swaps the detail texture, unless the
        /// slot holds a texture of the user's own. The caller records Undo / marks dirty.</summary>
        public static void SwitchSkinKind(Material m, float kind)
        {
            if(m == null || !m.HasProperty(PropSkinKind)) return;
            if(IsCustomNormalKind(kind))
            {
                // A normal map of the user's own: the values stay, only the bundled texture leaves the slot (it is not
                // in the normal map layout).
                m.SetFloat(PropSkinKind, 2f);
                if(m.HasProperty("_MCR_SkinTex") && IsBundledSkinTexture(m.GetTexture("_MCR_SkinTex"))) m.SetTexture("_MCR_SkinTex", null);
                return;
            }
            int k = Mathf.RoundToInt(kind);
            if(!SkinKindPresets.TryGetValue(k, out SkinKindPreset p)) { k = 0; p = SkinKindPresets[0]; }
            m.SetFloat(PropSkinKind, k);
            SetFloatIfPresent(m, "_MCR_SkinDetail", p.Detail);
            SetFloatIfPresent(m, "_MCR_SkinLilNormal", p.LilNormal);
            SetFloatIfPresent(m, "_MCR_SkinEven", p.Even);
            SetFloatIfPresent(m, "_MCR_SkinSize", p.Size);
            SetFloatIfPresent(m, "_MCR_SkinTiling", p.Tiling);
            SetFloatIfPresent(m, "_MCR_SkinWide", p.Wide);
            SetFloatIfPresent(m, "_MCR_SkinSpecular", p.Specular);
            SetFloatIfPresent(m, "_MCR_SkinSmoothness", p.Smoothness);
            SetFloatIfPresent(m, "_MCR_SkinAniso", p.Aniso);
            SetFloatIfPresent(m, "_MCR_SkinSpecTint", p.SpecTint);
            SetFloatIfPresent(m, "_MCR_SkinSheen", p.Sheen);
            SetFloatIfPresent(m, "_MCR_SkinScatter", p.Scatter);
            SetFloatIfPresent(m, "_MCR_SkinCoat", p.Coat);
            SetFloatIfPresent(m, "_MCR_SkinCoatSmoothness", p.CoatSmooth);
            SetFloatIfPresent(m, "_MCR_SkinCoatWetDarken", p.CoatWet);
            SetFloatIfPresent(m, "_MCR_SkinSheer", p.Sheer);
            SetFloatIfPresent(m, "_MCR_SkinSheerPower", p.SheerPower);
            if(m.HasProperty("_MCR_SkinSheerColor")) m.SetColor("_MCR_SkinSheerColor", p.SheerColor);
            SetFloatIfPresent(m, "_MCR_SkinMottle", p.Mottle);
            if(m.HasProperty("_MCR_SkinMottleColor")) m.SetColor("_MCR_SkinMottleColor", p.MottleColor);
            if(!m.HasProperty("_MCR_SkinTex")) return;
            // A detail texture of the user's own (lilMCR layout) stays; a normal map cannot be used by these kinds.
            Texture held = m.GetTexture("_MCR_SkinTex");
            if(held != null && !IsBundledSkinTexture(held) && !IsNormalMapAsset(held)) return;
            Texture tex = AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(p.TexGuid));
            if(tex != null) m.SetTexture("_MCR_SkinTex", tex);
        }

        /// <summary>True when changing this popup does more than set its float value (SwitchPopup).</summary>
        public static bool IsSwitchPopup(string name)
        {
            return name == PropOccMethod || name == PropSkinKind;
        }

        /// <summary>Popups whose change does more than set the value. Returns false for an ordinary popup.</summary>
        public static bool SwitchPopup(Material m, string name, float value)
        {
            if(name == PropOccMethod) { SwitchOccMethod(m, value); return true; }
            if(name == PropSkinKind) { SwitchSkinKind(m, value); return true; }
            return false;
        }

        /// <summary>Skin turned on with an empty detail texture slot: fills in the texture shipped with lilMCR.
        /// Returns true when the material was changed (the caller records Undo / marks dirty).</summary>
        public static bool EnsureSkinTexture(Material m)
        {
            if(m == null || !m.HasProperty("_MCR_SkinTex") || !m.HasProperty("_MCR_SkinEnable")) return false;
            Texture held = m.GetTexture("_MCR_SkinTex");
            if(held != null)
            {
                // The kind follows the texture: a texture imported as a normal map is read as one (kind 2), and the
                // bundled textures never are. Read in the wrong layout, part of a normal map ended up in the color
                // variation, which follows the UV whatever Even Density says (two patterns at once).
                if(!m.HasProperty(PropSkinKind)) return false;
                bool asNormalMap = IsCustomNormalKind(m.GetFloat(PropSkinKind));
                if(IsBundledSkinTexture(held))
                {
                    if(!asNormalMap) return false;
                    string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(held));
                    float restoredKind;
                    m.SetFloat(PropSkinKind, BundledSkinKindByGuid.TryGetValue(guid, out restoredKind) ? restoredKind : 0f);
                    return true;
                }
                if(asNormalMap || !IsNormalMapAsset(held)) return false;
                m.SetFloat(PropSkinKind, 2f);
                return true;
            }
            if(m.GetFloat("_MCR_SkinEnable") <= 0.5f) return false;
            if(m.HasProperty(PropSkinKind) && IsCustomNormalKind(m.GetFloat(PropSkinKind))) return false;    // waits for the user's normal map
            Texture tex = AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(SkinKindTexGuid(m)));
            if(tex == null) return false;
            m.SetTexture("_MCR_SkinTex", tex);
            return true;
        }

        public const string KeywordSkin = "_MCR_SKIN_ON";
        public const string KeywordMasks = "_MCR_MASKS_ON";
        public const string KeywordNoDepthFx = "_MCR_NO_DEPTH_FX";
        public const string KeywordNoCasterMask = "_MCR_NO_CASTER_MASK";
        public const string KeywordIndent = "_MCR_INDENT_ON";
        public const string KeywordIndentBreast = "_MCR_INDENT_BREAST_ON";     // only on build copies, set with _MCR_IndentBreastMode
        public const string KeywordOccSSAO = "_MCR_OCC_SSAO";
        public const string KeywordOccRay = "_MCR_OCC_RAY";
        public const string KeywordOccGTAO = "_MCR_OCC_GTAO";
        public const string KeywordOccSoft = "_MCR_OCC_SOFT";
        private static readonly string[] OccMethodKeywords =
        {
            KeywordOccSSAO,
            KeywordOccRay,
            KeywordOccGTAO,
            KeywordOccSoft,
        };

        // Mask textures gated by _MCR_MASKS_ON (in ForwardBase).
        // _MCR_CasterMask is only sampled in ShadowCaster/Depth/MCR_WORLD_CAPTURE; _MCR_SkinMask is gated by _MCR_SKIN_ON.
        public static readonly string[] MaskTextureProps =
        {
            "_MCR_GlobalMask",
            "_MCR_OccMask",
            "_MCR_ShadowMask",
            "_MCR_UzuMask",
            "_MCR_IndentMask",
            PropDropletMask,
        };

        /// <summary>True when any depth-dependent lilMCR feature (Occlusion, Contact Shadow, Depth Rim) is enabled on m.</summary>
        public static bool UsesDepthFeatures(Material m)
        {
            if(m == null) return false;
            bool occ = m.HasProperty("_MCR_OccEnable") && m.GetFloat("_MCR_OccEnable") >= 0.5f;
            bool shd = m.HasProperty("_MCR_ShadowEnable") && m.GetFloat("_MCR_ShadowEnable") >= 0.5f;
            bool rim = m.HasProperty("_MCR_DepthRimEnable") && m.GetFloat("_MCR_DepthRimEnable") >= 0.5f;
            return occ || shd || rim;
        }

        /// <summary>True when a heavy transparent/refraction shader enables _MCR_SKIN_ON + _MCR_MASKS_ON
        /// with depth effects active (or Refraction with _MCR_SKIN_ON + _MCR_INDENT_ON + _MCR_MASKS_ON).</summary>
        public static bool Exceeds64TextureBudget(Material m)
        {
            if(m == null || m.shader == null || !m.HasProperty("_MCR_Active")) return false;
            bool useSkin = m.HasProperty("_MCR_SkinEnable") && m.GetFloat("_MCR_SkinEnable") > 0.5f;
            if(!useSkin) return false;
            bool useDepth = UsesDepthFeatures(m);
            bool useIndent = m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f;
            bool hasMasks = false;
            for(int i = 0; i < MaskTextureProps.Length; i++)
            {
                string prop = MaskTextureProps[i];
                if(!useIndent && prop == "_MCR_IndentMask") continue;
                if(prop == PropDropletMask && !IsOn(m, PropDroplet)) continue;
                if(m.HasProperty(prop) && m.GetTexture(prop) != null) { hasMasks = true; break; }
            }
            if(!hasMasks) return false;
            string sn = m.shader.name;
            if(sn.IndexOf("Lite", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("Gem", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("OutlineOnly", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            bool isRefraction = sn.IndexOf("Refraction", StringComparison.OrdinalIgnoreCase) >= 0;
            if(!useDepth && !(isRefraction && useIndent)) return false;
            return sn.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   isRefraction ||
                   sn.IndexOf("Overlay", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (sn.IndexOf("Multi", StringComparison.OrdinalIgnoreCase) >= 0 && m.renderQueue >= 2450);
        }

        /// <summary>Keeps lilMCR's local feature keywords in sync with material properties so unused
        /// textures and depth-effect passes are compiled out. Returns true when the material was changed.</summary>
        public static bool SyncShaderKeywords(Material m)
        {
            return SyncShaderKeywords(m, false, true);
        }

        /// <summary>SyncShaderKeywords with optional forceAllowDepthFx (keeps _MCR_NO_DEPTH_FX disabled for animated materials).</summary>
        public static bool SyncShaderKeywords(Material m, bool forceAllowDepthFx)
        {
            return SyncShaderKeywords(m, forceAllowDepthFx, true);
        }

        /// <summary>Set by the NDMF keyword-sync plugin on domain load so MacaronKeywordAvatarSync defers to
        /// non-destructive NDMF Resolving material clones instead of mutating disk .mat assets during build.</summary>
        public static bool NdmfBuildKeywordSyncActive;

        /// <summary>True when either lilMCR or PCSS caster mask texture is assigned on m.</summary>
        public static bool UsesCasterMask(Material m)
        {
            if(m == null) return false;
            if(m.HasProperty("_MCR_CasterMask") && m.GetTexture("_MCR_CasterMask") != null) return true;
            if(m.HasProperty("_lilMCRPCSS_CasterMask") && m.GetTexture("_lilMCRPCSS_CasterMask") != null) return true;
            return false;
        }

        private static bool WantNoCasterMask(Material m, bool forBuildClone)
        {
            if(m == null) return false;
            // Editable Material Variants keep _MCR_NO_CASTER_MASK disabled so parent caster mask edits propagate safely.
            if(!forBuildClone && m.isVariant) return false;
            return !UsesCasterMask(m);
        }

        // Whether a mask that _MCR_MASKS_ON gates is assigned; those of Skin Press and the droplets count only while they are in use.
        private static bool HoldsMask(Material m, bool indent, bool droplet)
        {
            for(int i = 0; i < MaskTextureProps.Length; i++)
            {
                string prop = MaskTextureProps[i];
                if(!indent && prop == "_MCR_IndentMask") continue;
                if(!droplet && prop == PropDropletMask) continue;
                if(m.HasProperty(prop) && m.GetTexture(prop) != null) return true;
            }
            return false;
        }

        /// <summary>Takes the Part Detail and depth effect textures out of a build clone whose keywords compiled these features
        /// out: they would still be uploaded with the avatar. Only for finished materials, because a later pass can sync a copy
        /// of the clone with another set of animations and turn the feature back on. apply = false only reports a change.</summary>
        public static bool ClearUnusedTextures(Material m, bool apply)
        {
            if(!IsMacaronMaterial(m)) return false;
            bool changed = false;
            // Families that do not declare the keyword are left alone: their code may not depend on it.
            if(DeclaresKeyword(m, KeywordSkin) && !m.IsKeywordEnabled(KeywordSkin) && !IsOn(m, "_MCR_SkinEnable"))
            {
                changed |= ClearTexture(m, "_MCR_SkinTex", apply);
                changed |= ClearTexture(m, "_MCR_SkinMask", apply);
            }
            if(DeclaresKeyword(m, KeywordNoDepthFx) && m.IsKeywordEnabled(KeywordNoDepthFx) && !UsesDepthFeatures(m)
                && !Array.Exists(OccMethodKeywords, k => m.IsKeywordEnabled(k)))
            {
                bool masks = ClearTexture(m, "_MCR_OccMask", apply);
                masks |= ClearTexture(m, "_MCR_ShadowMask", apply);
                if(masks && apply && !HoldsMask(m, m.IsKeywordEnabled(KeywordIndent), m.IsKeywordEnabled(KeywordDroplet))) m.DisableKeyword(KeywordMasks);
                changed |= masks;
            }
            return changed;
        }

        /// <summary>SyncShaderKeywords for NDMF build clones. forceAllowIndent keeps _MCR_INDENT_ON, and lets _MCR_IndentMask
        /// count for _MCR_MASKS_ON, on a material whose _MCR_IndentEnable is 0 at rest but turned on by an animation.
        /// forceAllowSkin keeps _MCR_SKIN_ON when _MCR_SkinEnable is animated on at runtime. keepLook keeps the keywords of
        /// animated looks; it is stored on the clone, so a later sync of a copy keeps them too.</summary>
        public static bool SyncShaderKeywordsForBuild(Material m, bool forceAllowDepthFx, bool forceAllowIndent, bool forceAllowDynamicOcc = false, bool forceAllowSkin = false, MacaronLook keepLook = MacaronLook.None)
        {
            return SyncShaderKeywords(m, forceAllowDepthFx, true, forceAllowIndent, forceAllowDynamicOcc, forceAllowSkin, true, keepLook);
        }

        /// <summary>Read-only check: true when <paramref name="m"/> needs any keyword, blue-noise, or capture-pass update
        /// for a build clone, so NDMF passes only clone disk .mat assets that actually require changes.</summary>
        public static bool NeedsBuildMaterialSync(Material m, bool forceAllowDepthFx, bool forceAllowIndent, bool forceAllowDynamicOcc = false, bool forceAllowSkin = false, MacaronLook keepLook = MacaronLook.None)
        {
            if(m == null || m.shader == null || !m.HasProperty("_MCR_Active")) return false;
            if(m.HasProperty("_MCR_BlueNoise") && m.HasProperty("_MCR_BlueNoiseReady"))
            {
                Texture current = m.GetTexture("_MCR_BlueNoise");
                if(current == null && FindBlueNoise() != null) return true;
                float ready = current != null ? 1f : 0f;
                if(!Mathf.Approximately(m.GetFloat("_MCR_BlueNoiseReady"), ready)) return true;
            }
            bool wantSkin = forceAllowSkin || (m.HasProperty("_MCR_SkinEnable") && m.GetFloat("_MCR_SkinEnable") > 0.5f);
            bool wantIndent = forceAllowIndent || (m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f);
            bool wantDroplet = WantDroplet(m, keepLook | StoredKeepLook(m));
            bool wantMasks = HoldsMask(m, wantIndent, wantDroplet);
            if(m.IsKeywordEnabled(KeywordSkin) != wantSkin) return true;
            if(m.IsKeywordEnabled(KeywordMasks) != wantMasks) return true;
            if(m.IsKeywordEnabled(KeywordIndent) != wantIndent) return true;
            bool wantNoDepthFx = !forceAllowDepthFx && !UsesDepthFeatures(m);
            if(m.IsKeywordEnabled(KeywordNoDepthFx) != wantNoDepthFx) return true;
            bool wantNoCasterMask = WantNoCasterMask(m, true);
            if(m.IsKeywordEnabled(KeywordNoCasterMask) != wantNoCasterMask) return true;
            string wantOccKw = null;
            if(!wantNoDepthFx && !forceAllowDynamicOcc && m.HasProperty(PropOccMethod))
            {
                int method = Mathf.RoundToInt(m.GetFloat(PropOccMethod));
                if(method == 0) wantOccKw = KeywordOccSSAO;
                else if(method == 1) wantOccKw = KeywordOccRay;
                else if(method == 2) wantOccKw = KeywordOccGTAO;
                else if(method == 3) wantOccKw = KeywordOccSoft;
            }
            for(int i = 0; i < OccMethodKeywords.Length; i++)
            {
                string kw = OccMethodKeywords[i];
                bool want = kw == wantOccKw;
                if(m.IsKeywordEnabled(kw) != want) return true;
            }
            if(SyncLook(m, keepLook, true, false)) return true;
            bool wantCapture;
            if(CapturePassNeedsChange(m, out wantCapture)) return true;
            return false;
        }

        // Occlusion blue noise (Textures/MCR_BlueNoise.png). Assigned with the keyword sync, so the Inspector, the project
        // scan and the upload hook all set it; the material flag lets the shader fall back to its hash noise without it.
        public const string BlueNoiseGuid = "51dae7e32e88437c9dd1a80f306b3702";
        private const string BlueNoiseFileName = "MCR_BlueNoise.png";
        private static string blueNoisePathCache;
        private static string blueNoiseImportChecked;   // path whose import settings were already checked (or queued)
        private static bool blueNoiseMissing;

        [InitializeOnLoadMethod]
        private static void RegisterBlueNoiseCacheCleanup()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ClearBlueNoiseCache;
            AssemblyReloadEvents.beforeAssemblyReload += ClearBlueNoiseCache;
        }

        private static void ClearBlueNoiseCache()
        {
            blueNoisePathCache = null;
            blueNoiseImportChecked = null;
            blueNoiseMissing = false;
        }

        private sealed class BlueNoiseCachePostprocessor : AssetPostprocessor
        {
            private static readonly string[] TextureExtensions = { ".png", ".jpg", ".jpeg", ".tga", ".psd", ".exr", ".tif", ".tiff" };

            private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
            {
                if(HasTexturePath(importedAssets) || HasTexturePath(deletedAssets)
                || HasTexturePath(movedAssets) || HasTexturePath(movedFromAssetPaths))
                {
                    ClearBlueNoiseCache();
                }
            }

            private static bool HasTexturePath(string[] paths)
            {
                if(paths == null) return false;
                for(int i = 0; i < paths.Length; i++)
                {
                    string p = paths[i];
                    if(string.IsNullOrEmpty(p)) continue;
                    for(int e = 0; e < TextureExtensions.Length; e++)
                    {
                        if(p.EndsWith(TextureExtensions[e], StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                return false;
            }
        }

        // GUID first. If the .meta was lost when the folder was copied (new GUID), look the file up by name, preferring a
        // copy inside a lilMCR folder, and restore the import settings the shader needs: a regenerated .meta imports it as
        // compressed sRGB with mips, which would bend the noise values. Cached so the project scan does not search per material.
        private static Texture2D FindBlueNoise()
        {
            if(blueNoiseMissing) return null;
            string path = AssetDatabase.GUIDToAssetPath(BlueNoiseGuid);
            if(string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                path = blueNoisePathCache;
                if(string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    path = null;
                    foreach(string guid in AssetDatabase.FindAssets("MCR_BlueNoise t:Texture2D"))
                    {
                        string p = AssetDatabase.GUIDToAssetPath(guid);
                        if(Path.GetFileName(p) != BlueNoiseFileName) continue;
                        if(path == null || (p.IndexOf("lilMCR", StringComparison.OrdinalIgnoreCase) >= 0 && path.IndexOf("lilMCR", StringComparison.OrdinalIgnoreCase) < 0)) path = p;
                    }
                    if(path == null)
                    {
                        blueNoisePathCache = null;
                        blueNoiseMissing = true;
                        return null;
                    }
                    blueNoisePathCache = path;
                }
                FixBlueNoiseImport(path);
            }
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(tex == null) blueNoiseMissing = true;
            return tex;
        }

        // Checked once per path. The reimport itself is deferred: this runs from the Inspector's OnGUI and the upload
        // hook, where an import in the middle is unsafe. Until then the texture is used as imported.
        private static void FixBlueNoiseImport(string path)
        {
            if(blueNoiseImportChecked == path) return;
            blueNoiseImportChecked = path;
            if(BlueNoiseImportOk(AssetImporter.GetAtPath(path) as TextureImporter)) return;
            EditorApplication.delayCall += () =>
            {
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if(ti == null || BlueNoiseImportOk(ti)) return;
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = false;
                ti.mipmapEnabled = false;
                ti.filterMode = FilterMode.Point;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.alphaSource = TextureImporterAlphaSource.None;
                var sa = ti.GetPlatformTextureSettings("Standalone");
                if(sa.overridden) { sa.overridden = false; ti.SetPlatformTextureSettings(sa); }
                ti.SaveAndReimport();
            };
        }

        private static bool BlueNoiseImportOk(TextureImporter ti)
        {
            if(ti == null) return true;
            var sa = ti.GetPlatformTextureSettings("Standalone");
            return !ti.sRGBTexture && !ti.mipmapEnabled && ti.filterMode == FilterMode.Point
                && ti.textureCompression == TextureImporterCompression.Uncompressed && ti.npotScale == TextureImporterNPOTScale.None
                && ti.wrapMode == TextureWrapMode.Repeat && ti.textureType == TextureImporterType.Default && !sa.overridden;
        }

        private static bool SyncBlueNoise(Material m)
        {
            if(!m.HasProperty("_MCR_BlueNoise") || !m.HasProperty("_MCR_BlueNoiseReady")) return false;
            bool changed = false;
            Texture current = m.GetTexture("_MCR_BlueNoise");
            if(current == null)
            {
                current = FindBlueNoise();
                if(current != null) { m.SetTexture("_MCR_BlueNoise", current); changed = true; }
            }
            float ready = current != null ? 1f : 0f;
            if(!Mathf.Approximately(m.GetFloat("_MCR_BlueNoiseReady"), ready)) { m.SetFloat("_MCR_BlueNoiseReady", ready); changed = true; }
            return changed;
        }

        internal static bool SyncShaderKeywords(Material m, bool forceAllowDepthFx, bool syncNoDepthFx, bool forceAllowIndent = false, bool forceAllowDynamicOcc = false, bool forceAllowSkin = false, bool forBuildClone = false, MacaronLook keepLook = MacaronLook.None)
        {
            if(m == null || m.shader == null || !m.HasProperty("_MCR_Active")) return false;
            bool blueNoiseChanged = SyncBlueNoise(m);
            bool wantSkin = forceAllowSkin || (m.HasProperty("_MCR_SkinEnable") && m.GetFloat("_MCR_SkinEnable") > 0.5f);
            bool wantIndent = forceAllowIndent || (m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f);
            bool wantDroplet = WantDroplet(m, keepLook | StoredKeepLook(m));
            bool wantMasks = HoldsMask(m, wantIndent, wantDroplet);
            bool changed = false;
            if(m.IsKeywordEnabled(KeywordSkin) != wantSkin)
            {
                if(wantSkin) m.EnableKeyword(KeywordSkin); else m.DisableKeyword(KeywordSkin);
                changed = true;
            }
            if(m.IsKeywordEnabled(KeywordMasks) != wantMasks)
            {
                if(wantMasks) m.EnableKeyword(KeywordMasks); else m.DisableKeyword(KeywordMasks);
                changed = true;
            }
            if(m.IsKeywordEnabled(KeywordIndent) != wantIndent)
            {
                if(wantIndent) m.EnableKeyword(KeywordIndent); else m.DisableKeyword(KeywordIndent);
                changed = true;
            }
            if(syncNoDepthFx)
            {
                bool wantNoDepthFx = !forceAllowDepthFx && !UsesDepthFeatures(m);
                if(m.IsKeywordEnabled(KeywordNoDepthFx) != wantNoDepthFx)
                {
                    if(wantNoDepthFx) m.EnableKeyword(KeywordNoDepthFx); else m.DisableKeyword(KeywordNoDepthFx);
                    changed = true;
                }
                bool wantNoCasterMask = WantNoCasterMask(m, forBuildClone);
                if(m.IsKeywordEnabled(KeywordNoCasterMask) != wantNoCasterMask)
                {
                    if(wantNoCasterMask) m.EnableKeyword(KeywordNoCasterMask); else m.DisableKeyword(KeywordNoCasterMask);
                    changed = true;
                }
                string wantOccKw = null;
                if(!wantNoDepthFx && !forceAllowDynamicOcc && m.HasProperty(PropOccMethod))
                {
                    int method = Mathf.RoundToInt(m.GetFloat(PropOccMethod));
                    if(method == 0) wantOccKw = KeywordOccSSAO;
                    else if(method == 1) wantOccKw = KeywordOccRay;
                    else if(method == 2) wantOccKw = KeywordOccGTAO;
                    else if(method == 3) wantOccKw = KeywordOccSoft;
                }
                for(int i = 0; i < OccMethodKeywords.Length; i++)
                {
                    string kw = OccMethodKeywords[i];
                    bool want = kw == wantOccKw;
                    if(m.IsKeywordEnabled(kw) != want)
                    {
                        if(want) m.EnableKeyword(kw); else m.DisableKeyword(kw);
                        changed = true;
                    }
                }
            }
            if(SyncLook(m, keepLook, forBuildClone, true)) changed = true;
            return changed || blueNoiseChanged;
        }

        /// <summary>True when an animation clip on avatar (other than the Light Adjuster's), a Menu Studio control or a VRCFury component
        /// animates _MCR_OccEnable, _MCR_ShadowEnable, or _MCR_DepthRimEnable.</summary>
        public static bool HasAnimatedDepthProps(GameObject avatar)
        {
            if(avatar == null) return false;
            string adjusterCtrlPath = AdjusterControllerPath(avatar);
            foreach(AnimationClip clip in CollectAvatarAnimationClips(avatar))
            {
                if(clip == null) continue;
                if(!string.IsNullOrEmpty(adjusterCtrlPath) && string.Equals(AssetDatabase.GetAssetPath(clip), adjusterCtrlPath, StringComparison.Ordinal))
                    continue;
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                if(bindings == null) continue;
                for(int i = 0; i < bindings.Length; i++)
                {
                    if(IsAnimatedDepthPropName(bindings[i].propertyName)) return true;
                }
            }
            return System.Linq.Enumerable.Any(MenuStudioAnimatedTargets(avatar, AnimDepth)) || VrcFuryAnimatedGroups(avatar, AnimDepth) != 0;
        }

        /// <summary>Returns the set of materials on avatar whose depth feature enable switches are animated by any clip
        /// (falls back conservatively to all avatar materials if a binding path cannot be resolved directly).</summary>
        public static HashSet<Material> CollectAnimatedDepthMaterials(GameObject avatar)
        {
            return CollectAnimatedGroup(avatar, AnimDepth);
        }

        private static bool IsAnimatedDepthPropName(string propName)
        {
            return string.Equals(propName, "material._MCR_OccEnable", StringComparison.Ordinal)
                || string.Equals(propName, "material._MCR_ShadowEnable", StringComparison.Ordinal)
                || string.Equals(propName, "material._MCR_DepthRimEnable", StringComparison.Ordinal);
        }

        private static bool IsAnimatedIndentPropName(string propName)
        {
            return string.Equals(propName, "material._MCR_IndentEnable", StringComparison.Ordinal);
        }

        private static bool IsAnimatedOccMethodPropName(string propName)
        {
            return string.Equals(propName, "material._MCR_OccMethod", StringComparison.Ordinal);
        }

        private static bool IsAnimatedSkinPropName(string propName)
        {
            return string.Equals(propName, "material._MCR_SkinEnable", StringComparison.Ordinal);
        }

        /// <summary>Returns the set of materials on avatar whose _MCR_IndentEnable switch is animated by any clip.</summary>
        public static HashSet<Material> CollectAnimatedIndentMaterials(GameObject avatar)
        {
            return CollectAnimatedGroup(avatar, AnimIndent);
        }

        /// <summary>Returns the set of materials on avatar whose _MCR_OccMethod is animated by any clip (keeps dynamic fallback).</summary>
        public static HashSet<Material> CollectAnimatedOccMethodMaterials(GameObject avatar)
        {
            return CollectAnimatedGroup(avatar, AnimOcc);
        }

        /// <summary>Returns the set of materials on avatar whose _MCR_SkinEnable switch is animated by any clip.</summary>
        public static HashSet<Material> CollectAnimatedSkinMaterials(GameObject avatar)
        {
            return CollectAnimatedGroup(avatar, AnimSkin);
        }

        // One bit per group of switches, so one scan of the clips can answer for all of them. The looks follow, in the order of MacaronLook.
        private const int AnimDepth = 1, AnimIndent = 2, AnimOcc = 4, AnimSkin = 8, AnimLookShift = 4, AnimGroups = 10;
        private const int AnimLooks = ((1 << AnimGroups) - 1) & ~((1 << AnimLookShift) - 1);

        private static int AnimatedGroupOf(string propName)
        {
            if(propName == null || !propName.StartsWith("material._", StringComparison.Ordinal)) return 0;
            if(IsAnimatedDepthPropName(propName)) return AnimDepth;
            if(IsAnimatedIndentPropName(propName)) return AnimIndent;
            if(IsAnimatedOccMethodPropName(propName)) return AnimOcc;
            if(IsAnimatedSkinPropName(propName)) return AnimSkin;
            return (int)AnimatedLookOf(propName) << AnimLookShift;
        }

        /// <summary>The materials of an avatar whose switches are animated by any clip, Menu Studio control or VRCFury component.</summary>
        public sealed class AnimatedMaterials
        {
            public readonly HashSet<Material> Depth, Indent, OccMethod, Skin;
            /// <summary>The looks each material needs.</summary>
            public readonly Dictionary<Material, MacaronLook> Look;

            internal AnimatedMaterials(HashSet<Material>[] found)
            {
                Depth = found[0];
                Indent = found[1];
                OccMethod = found[2];
                Skin = found[3];
                Look = LooksOf(found);
            }

            /// <summary>SyncShaderKeywordsForBuild for clone, with what is animated on source (the material it was made from).</summary>
            public bool SyncClone(Material clone, Material source)
            {
                if(source == null) return SyncShaderKeywordsForBuild(clone, false, false);
                MacaronLook keepLook;
                Look.TryGetValue(source, out keepLook);
                return SyncShaderKeywordsForBuild(clone, Depth.Contains(source), Indent.Contains(source), OccMethod.Contains(source), Skin.Contains(source), keepLook);
            }
        }

        /// <summary>Everything the CollectAnimated...Materials functions return, from one scan of the avatar's clips.</summary>
        public static AnimatedMaterials CollectAnimatedMaterials(GameObject avatar)
        {
            return new AnimatedMaterials(ScanAnimatedMaterials(avatar, (1 << AnimGroups) - 1));
        }

        private static HashSet<Material> CollectAnimatedGroup(GameObject avatar, int group)
        {
            int index = 0;
            while(1 << index != group) index++;
            return ScanAnimatedMaterials(avatar, group)[index];
        }

        // groups: the groups to look for. The result has one set per group (index = bit number).
        private static HashSet<Material>[] ScanAnimatedMaterials(GameObject avatar, int groups)
        {
            var result = new HashSet<Material>[AnimGroups];
            var animatedTransforms = new HashSet<Transform>[AnimGroups];
            for(int g = 0; g < AnimGroups; g++)
            {
                result[g] = new HashSet<Material>();
                animatedTransforms[g] = new HashSet<Transform>();
            }
            if(avatar == null) return result;
            string adjusterCtrlPath = AdjusterControllerPath(avatar);
            int unresolved = 0, moving = 0;

            List<ScopedAnimationClip> scopedClips = CollectAvatarScopedAnimationClips(avatar);
            for(int c = 0; c < scopedClips.Count; c++)
            {
                AnimationClip clip = scopedClips[c].Clip;
                Transform pathRoot = scopedClips[c].PathRoot;
                if(clip == null || pathRoot == null) continue;
                // Of the light menu's own switches only the world lock has a keyword that has to be kept.
                int wanted = groups;
                if(!string.IsNullOrEmpty(adjusterCtrlPath) && string.Equals(AssetDatabase.GetAssetPath(clip), adjusterCtrlPath, StringComparison.Ordinal))
                    wanted &= (int)MacaronLook.ShadowLock << AnimLookShift;
                if(wanted == 0) continue;
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                if(bindings == null) continue;
                for(int i = 0; i < bindings.Length; i++)
                {
                    int group = AnimatedGroupOf(bindings[i].propertyName) & wanted;
                    if(group == 0) continue;
                    string path = bindings[i].path ?? "";
                    Transform t = string.IsNullOrEmpty(path) ? pathRoot : pathRoot.Find(path);
                    if(t == null)
                    {
                        unresolved |= group;
                        continue;
                    }
                    AddAnimatedTarget(t, group, animatedTransforms, result);
                }
            }

            // Also scan Menu Studio components (Radial / Puppet / Cycle), which remain serialized authoring components
            // during BuildPhase.Resolving and only generate AnimationClips later in BuildPhase.Generating.
            foreach(KeyValuePair<Transform, int> target in MenuStudioAnimatedTargets(avatar, groups))
                AddAnimatedTarget(target.Key, target.Value, animatedTransforms, result);

            // VRCFury makes its clips after NDMF has finished, for objects and materials that are not known here.
            unresolved |= VrcFuryAnimatedGroups(avatar, groups);

            if(unresolved != 0)
            {
                List<Material> all = CollectAvatarMaterials(avatar);
                for(int g = 0; g < AnimGroups; g++)
                {
                    if((unresolved & (1 << g)) == 0) continue;
                    foreach(Material m in all)
                        if(m != null) result[g].Add(m);
                }
            }

            // Materials that a clip swaps into the animated slots.
            for(int g = 0; g < AnimGroups; g++)
                if((unresolved & (1 << g)) == 0 && animatedTransforms[g].Count > 0) moving |= 1 << g;
            if(moving == 0) return result;

            // The same for MA Material Setter / Material Swap, which become clips only later in the build.
            foreach(KeyValuePair<Material, Renderer> switched in CollectSwitchedMaterials(avatar))
                for(int g = 0; g < AnimGroups; g++)
                    if((moving & (1 << g)) != 0 && animatedTransforms[g].Contains(switched.Value.transform)) result[g].Add(switched.Key);

            for(int c = 0; c < scopedClips.Count; c++)
            {
                AnimationClip clip = scopedClips[c].Clip;
                Transform pathRoot = scopedClips[c].PathRoot;
                if(clip == null || pathRoot == null) continue;
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    string path = b.path ?? "";
                    Transform targetTf = string.IsNullOrEmpty(path) ? pathRoot : pathRoot.Find(path);
                    if(targetTf == null) continue;
                    ObjectReferenceKeyframe[] keys = null;
                    for(int g = 0; g < AnimGroups; g++)
                    {
                        if((moving & (1 << g)) == 0 || !animatedTransforms[g].Contains(targetTf)) continue;
                        if(keys == null) keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                        foreach(ObjectReferenceKeyframe k in keys)
                        {
                            Material km = k.value as Material;
                            if(km != null) result[g].Add(km);
                        }
                    }
                }
            }
            return result;
        }

        private static void AddAnimatedTarget(Transform t, int group, HashSet<Transform>[] animatedTransforms, HashSet<Material>[] result)
        {
            int g = 0;
            while(1 << g != group) g++;
            // The first hit already added the materials.
            if(!animatedTransforms[g].Add(t)) return;
            foreach(Renderer r in t.GetComponents<Renderer>())
            {
                if(r == null) continue;
                foreach(Material m in r.sharedMaterials)
                    if(m != null) result[g].Add(m);
            }
        }

        // The objects whose material switches Menu Studio controls animate, each with its group.
        private static IEnumerable<KeyValuePair<Transform, int>> MenuStudioAnimatedTargets(GameObject avatar, int groups)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach(MonoBehaviour mb in avatar.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(mb == null || !mb.enabled || !IsActiveInAvatar(mb.transform, avatar.transform)) continue;
                Type mbType = mb.GetType();
                string tn = mbType.Name;
                if(tn != "MacaronMenuRadial" && tn != "MacaronMenuPuppet" && tn != "MacaronMenuCycle") continue;
                FieldInfo fDrives = mbType.GetField("drives", flags);
                var drives = fDrives != null ? fDrives.GetValue(mb) as System.Collections.IEnumerable : null;
                if(drives == null) continue;
                foreach(object d in drives)
                {
                    if(d == null) continue;
                    Type dType = d.GetType();
                    FieldInfo fKind = dType.GetField("kind", flags);
                    FieldInfo fProp = dType.GetField("property", flags);
                    FieldInfo fTarget = dType.GetField("target", flags);
                    if(fKind == null || fProp == null || fTarget == null) continue;
                    // MSDriveKind.MaterialFloat == 2
                    if(Convert.ToInt32(fKind.GetValue(d)) != 2) continue;
                    string prop = fProp.GetValue(d) as string;
                    int group = string.IsNullOrEmpty(prop) ? 0 : AnimatedGroupOf("material." + prop) & groups;
                    if(group == 0) continue;
                    var go = fTarget.GetValue(d) as GameObject;
                    if(go != null) yield return new KeyValuePair<Transform, int>(go.transform, group);
                }
            }
        }

        // The groups that VRCFury components animate: "Material Property" actions, and the clips and controllers they
        // reference. Read from the serialized data by field name only, so it depends on no version of VRCFury.
        private static int VrcFuryAnimatedGroups(GameObject avatar, int groups)
        {
            Type type = MacaronLightAdjuster.FindType("VF.Component.VRCFuryComponent") ?? MacaronLightAdjuster.FindType("VF.Model.VRCFury");
            if(type == null || !typeof(Component).IsAssignableFrom(type)) return 0;

            int found = 0;
            var clips = new List<AnimationClip>();
            var seenClips = new HashSet<AnimationClip>();
            foreach(Component c in avatar.GetComponentsInChildren(type, true))
            {
                if(c == null) continue;
                using(var so = new SerializedObject(c))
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
                                enter = true;
                                break;
                            case SerializedPropertyType.ManagedReference:
                                enter = seenReferences.Add(p.managedReferenceId);
                                break;
                            case SerializedPropertyType.String:
                                if(p.name == "propertyName") found |= AnimatedGroupOf("material." + p.stringValue) & groups;
                                break;
                            case SerializedPropertyType.ObjectReference:
                                UnityEngine.Object value = p.objectReferenceValue;
                                if(value is RuntimeAnimatorController) CollectControllerClips((RuntimeAnimatorController)value, clips, seenClips);
                                else if(value is Motion) CollectMotionClips((Motion)value, clips, seenClips, new HashSet<UnityEditor.Animations.BlendTree>());
                                break;
                        }
                    }
                }
            }
            foreach(AnimationClip clip in clips)
            {
                if(found == groups) break;
                foreach(EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip)) found |= AnimatedGroupOf(b.propertyName) & groups;
            }
            return found;
        }

        private static string AdjusterControllerPath(GameObject avatar)
        {
            Transform adj = MacaronContainer.FindLightAdjuster(avatar);
            if(adj == null) return null;
            Type mergeType = MacaronLightAdjuster.MAType("ModularAvatarMergeAnimator");
            Component merge = mergeType != null ? adj.GetComponent(mergeType) : null;
            UnityEngine.Object ctrl = merge != null ? MacaronLightAdjuster.GetMember(merge, "animator") as UnityEngine.Object : null;
            return ctrl != null ? AssetDatabase.GetAssetPath(ctrl) : null;
        }

        /// <summary>SyncShaderKeywords for every lilMCR material under Assets/ and loaded scenes.
        /// Keeps _MCR_NO_DEPTH_FX untouched during whole-project background scans so animated materials and Material Variants stay safe.</summary>
        public static int SyncAllProjectMaterialKeywords()
        {
            int count = 0;
            var visited = new HashSet<Material>();
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            for(int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                // Only .mat files can be lilMCR materials that need a fix (materials inside models are read-only).
                if(string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;
                // Loading a material also loads its textures: skip text-serialized files that are not lilMCR.
                if(!MayBeMacaronMaterialFile(path)) continue;
                Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if(m == null || !visited.Add(m)) continue;
                if(SyncShaderKeywords(m, false, false))
                {
                    EditorUtility.SetDirty(m);
                    count++;
                }
            }
            Renderer[] renderers = UnityEngine.Object.FindObjectsOfType<Renderer>(true);
            for(int i = 0; i < renderers.Length; i++)
            {
                count += SyncMaterialKeywords(renderers[i].sharedMaterials, visited, null, false);
            }
            return count;
        }

        public static List<Material> CollectAvatarMaterials(GameObject avatar)
        {
            var result = new List<Material>();
            if(avatar == null) return result;
            var seen = new HashSet<Material>();
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(r == null) continue;
                foreach(Material m in r.sharedMaterials)
                {
                    Material unwrapped = UnwrapPreviewMaterial(m);
                    if(unwrapped != null && seen.Add(unwrapped)) result.Add(unwrapped);
                }
            }
            foreach(UnityEngine.Object o in EditorUtility.CollectDependencies(new UnityEngine.Object[] { avatar }))
            {
                Material m = o as Material;
                if(m != null && seen.Add(m)) result.Add(m);
            }
            return result;
        }

        /// <summary>SyncShaderKeywords for every lilMCR material an avatar uses: on its renderers and anything it
        /// references (animator controllers, animation clips with material swaps, Modular Avatar components).
        /// Disables _MCR_NO_DEPTH_FX on materials whose depth enable switches are animated.</summary>
        public static int SyncAvatarMaterialKeywords(GameObject avatar)
        {
            if(avatar == null) return 0;
            var visited = new HashSet<Material>();
            AnimatedMaterials animated = CollectAnimatedMaterials(avatar);
            return SyncMaterialKeywords(CollectAvatarMaterials(avatar), visited, animated.Depth, true, animated.Indent, animated.OccMethod, animated.Skin, animated.Look);
        }

        private static int SyncMaterialKeywords(IList<Material> mats, HashSet<Material> visited, HashSet<Material> forceAllowDepthFxMats, bool syncNoDepthFx, HashSet<Material> forceAllowIndentMats = null, HashSet<Material> forceAllowDynamicOccMats = null, HashSet<Material> forceAllowSkinMats = null, Dictionary<Material, MacaronLook> keepLookMats = null)
        {
            if(mats == null) return 0;
            int count = 0;
            for(int j = 0; j < mats.Count; j++)
            {
                Material m = mats[j];
                if(m == null || !visited.Add(m)) continue;
                bool allowDepth = forceAllowDepthFxMats != null && forceAllowDepthFxMats.Contains(m);
                bool allowIndent = forceAllowIndentMats != null && forceAllowIndentMats.Contains(m);
                bool allowDynamicOcc = forceAllowDynamicOccMats != null && forceAllowDynamicOccMats.Contains(m);
                bool allowSkin = forceAllowSkinMats != null && forceAllowSkinMats.Contains(m);
                MacaronLook keepLook = MacaronLook.None;
                if(keepLookMats != null) keepLookMats.TryGetValue(m, out keepLook);
                if(SyncShaderKeywords(m, allowDepth, syncNoDepthFx, allowIndent, allowDynamicOcc, allowSkin, false, keepLook))
                {
                    EditorUtility.SetDirty(m);
                    count++;
                }
            }
            return count;
        }

        // False only for a text-serialized material file that neither mentions a lilMCR property nor is a Material
        // Variant (a variant stores only what it overrides, so it may inherit every lilMCR value from its parent).
        // Binary or unreadable files return true (they are loaded and checked).
        internal static bool MayBeMacaronMaterialFile(string path)
        {
            try
            {
                string text = System.IO.File.ReadAllText(path);
                if(!text.StartsWith("%YAML", StringComparison.Ordinal)) return true;
                if(text.IndexOf("_MCR_", StringComparison.Ordinal) >= 0) return true;
                // Plain materials write "m_Parent: {fileID: 0}"; anything else is a variant (older files have no m_Parent).
                int parent = text.IndexOf("m_Parent:", StringComparison.Ordinal);
                return parent >= 0 && text.IndexOf("m_Parent: {fileID: 0}", parent, StringComparison.Ordinal) != parent;
            }
            catch(Exception)
            {
                return true;
            }
        }

        /// <summary>Enables the capture pass only for materials that take part in a world shadow capture.
        /// Returns true when the material was changed (the caller records Undo / marks dirty).</summary>
        public static bool SyncCapturePass(Material m)
        {
            bool want;
            if(!CapturePassNeedsChange(m, out want)) return false;
            m.SetShaderPassEnabled(CaptureLightMode, want);
            return true;
        }

        // Wanted state of the capture pass; true when the material's current state differs from it.
        private static bool CapturePassNeedsChange(Material m, out bool want)
        {
            want = true;
            if(m == null || !m.HasProperty("_MCR_WorldCapture")) return false;
            want = m.GetVector("_MCR_WorldCapture").w > 0.5f || !CapturePassToggleable(m);
            return m.GetShaderPassEnabled(CaptureLightMode) != want;
        }

        /// <summary>SyncCapturePass for every material of an avatar (renderers and animation/dependency materials).
        /// Records Undo by default for edit-time calls; pass recordUndo: false from build hooks.</summary>
        public static int SyncCapturePasses(GameObject avatar, bool recordUndo = true)
        {
            if(avatar == null) return 0;
            int changed = 0;
            foreach(Material m in CollectAvatarMaterials(avatar))
            {
                bool want;
                if(m == null || !CapturePassNeedsChange(m, out want)) continue;
                if(recordUndo) Undo.RecordObject(m, "Macaron Capture Pass");
                m.SetShaderPassEnabled(CaptureLightMode, want);
                EditorUtility.SetDirty(m);
                changed++;
            }
            return changed;
        }

        /// <summary>lilMCR's settings in shader: every _MCR_ property and the PCSS ones of the "Other" section.</summary>
        public static IEnumerable<int> McrPropertyIndices(Shader shader)
        {
            if(shader == null) yield break;
            int count = shader.GetPropertyCount();
            for(int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                if(name.StartsWith(PropPrefix, StringComparison.Ordinal) || IsPcssLookProperty(name)) yield return i;
            }
        }

        /// <summary>All lilMCR settings (McrPropertyIndices) back to the shader defaults (= Natural). The avatar axis is kept.</summary>
        public static void ResetToDefaults(Material m, bool includeTextures)
        {
            if(m == null || m.shader == null) return;
            Shader shader = m.shader;
            foreach(int i in McrPropertyIndices(shader))
            {
                string name = shader.GetPropertyName(i);
                if(IsAvatarDataProp(name)) continue;
                SetToDefault(m, shader, i, includeTextures);
            }
            if(!includeTextures) ClearBundledSkinTexture(m);
            ResetPatternTexture(m, includeTextures);
            ClearOccMethodStore(m);
            m.SetOverrideTag(TierTag, "");
            m.SetOverrideTag(LegacyTierTag, "");
            // Uzumore's per-avatar values are back at the defaults: let Batch Settings set them up again.
            m.SetOverrideTag(MacaronUzumore.SetupTag, "");
            // The direction chosen in the Converter is this material's default.
            int space;
            Vector3 direction;
            if(TryGetConvertedDirection(m, out space, out direction)) ApplyDirection(m, space, direction);
            SyncShaderKeywords(m);
        }

        //------------------------------------------------------------------------------------------
        // Occlusion method switch (SSAO / Ray March / GTAO)
        //
        // Some occlusion settings are used by both methods. Each method keeps its own copy: when the method changes,
        // the values of the method being left are stored in a material override tag and the stored values of the
        // new method are restored. The first switch to SSAO (nothing stored yet) applies the SSAO starting values.

        public const string PropOccMethod = "_MCR_OccMethod";
        private const string OccStoreTag = "MCR_OccStore";

        /// <summary>Occlusion settings shared by every method (kept per method).</summary>
        public static readonly string[] OccSharedProps =
        {
            "_MCR_OccQuality", "_MCR_OccScreenLOD", "_MCR_OccAmount", "_MCR_OccContrast", "_MCR_OccNoise",
            "_MCR_OccTintNear", "_MCR_OccAlbedoTint", "_MCR_OccReflection", "_MCR_OccBlend",
        };

        // SSAO starting values. Shared ones are always applied on the first switch; SSAO-only ones only while they
        // are still at the shader default (an earlier SSAO setup of this material is kept).
        private static readonly KeyValuePair<string, Vector4>[] SsaoSharedStart =
        {
            new KeyValuePair<string, Vector4>("_MCR_OccQuality", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccScreenLOD", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccAmount", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccContrast", new Vector4(0f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccNoise", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccTintNear", new Vector4(99f / 255f, 99f / 255f, 99f / 255f, 1f)),   // #636363
            new KeyValuePair<string, Vector4>("_MCR_OccAlbedoTint", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccReflection", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccBlend", new Vector4(0f, 0, 0, 0)),
        };
        private static readonly KeyValuePair<string, Vector4>[] SsaoOwnStart =
        {
            new KeyValuePair<string, Vector4>("_MCR_SSAOReach", new Vector4(2f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_SSAODepthReach", new Vector4(0.01f, 0, 0, 0)),
        };

        // Soft SSAO starting values of the shared settings (its own settings start from the shader defaults).
        private static readonly KeyValuePair<string, Vector4>[] SoftSharedStart =
        {
            new KeyValuePair<string, Vector4>("_MCR_OccQuality", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccAmount", new Vector4(0.8f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccNoise", new Vector4(1f, 0, 0, 0)),
        };

        private static string OccStoreTagName(int method) { return OccStoreTag + method; }

        /// <summary>Changes the occlusion method of a material, keeping each method's own shared settings.
        /// The caller records Undo and marks the material dirty.</summary>
        // Occlusion Quality values: Standard, legacy Standard without the 2x2 quad share, and Photo (Very Heavy).
        public const float OccQualityStandard = 1f, OccQualityNo2x2 = 4f, OccQualityPhoto = 5f;
        public const string OccPhotoWarning = "僅供靜態攝影與特寫截圖使用，會大幅增加 GPU 負擔。不建議作為日常常駐設定（VR 頭顯會自動降一檔為最高，拍照相機與桌機則全效執行）。";

        public static void SwitchOccMethod(Material m, float method)
        {
            if(m == null || !m.HasProperty(PropOccMethod)) return;
            int from = Mathf.RoundToInt(m.GetFloat(PropOccMethod));
            int to = Mathf.RoundToInt(method);
            m.SetFloat(PropOccMethod, method);
            if(from == to) return;

            m.SetOverrideTag(OccStoreTagName(from), SerializeProps(m, OccSharedProps));
            string stored = m.GetTag(OccStoreTagName(to), false, "");
            if(!string.IsNullOrEmpty(stored))
            {
                DeserializeProps(m, stored);
            }
            else if(to == 0)
            {
                foreach(var kv in SsaoSharedStart) SetValue(m, kv.Key, kv.Value);
                foreach(var kv in SsaoOwnStart) if(IsAtDefault(m, kv.Key)) SetValue(m, kv.Key, kv.Value);
            }
            else
            {
                // First switch to Ray March / GTAO / Soft SSAO: the shared settings start from the shader defaults.
                foreach(string name in OccSharedProps) ResetPropertyToDefault(m, name);
                if(to == 3) foreach(var kv in SoftSharedStart) SetValue(m, kv.Key, kv.Value);
            }
            // SSAO / GTAO have no 2x2 share: "Standard (no 2x2)" is the same as Standard there and is not offered.
            if(to != 1 && m.HasProperty("_MCR_OccQuality") && Mathf.Approximately(m.GetFloat("_MCR_OccQuality"), OccQualityNo2x2))
                m.SetFloat("_MCR_OccQuality", OccQualityStandard);
        }

        //------------------------------------------------------------------------------------------
        // Direction chosen in the Converter. It is the "default" of the material from then on: the reset buttons and the
        // direction pad's "恢復預設方向" use it instead of the shader default.

        private const string ConvertedDirectionTag = "MCR_ConvertDir";

        public static void SetConvertedDirection(Material m, int space, Vector3 direction)
        {
            if(m == null) return;
            if(direction.sqrMagnitude < 1e-6f) direction = Vector3.up;
            direction.Normalize();
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            m.SetOverrideTag(ConvertedDirectionTag, string.Format(ci, "{0:R},{1:R},{2:R},{3}", direction.x, direction.y, direction.z, space));
        }

        /// <summary>The direction / space written by the Converter. false for materials converted before it was recorded.</summary>
        public static bool TryGetConvertedDirection(Material m, out int space, out Vector3 direction)
        {
            space = DefaultSpace();
            direction = DefaultDirection();
            if(m == null) return false;
            string[] parts = m.GetTag(ConvertedDirectionTag, false, "").Split(',');
            if(parts.Length != 4) return false;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var ns = System.Globalization.NumberStyles.Float;
            float x, y, z;
            int sp;
            if(!float.TryParse(parts[0], ns, ci, out x) || !float.TryParse(parts[1], ns, ci, out y) || !float.TryParse(parts[2], ns, ci, out z)
                || !int.TryParse(parts[3], System.Globalization.NumberStyles.Integer, ci, out sp)) return false;
            Vector3 d = new Vector3(x, y, z);
            if(d.sqrMagnitude < 1e-6f) return false;
            space = Mathf.Clamp(sp, 0, 2);
            direction = d.normalized;
            return true;
        }

        /// <summary>Reset target of the direction pad: the conversion direction when it was made in the same space, else the shader default.</summary>
        public static Vector3 DefaultDirectionFor(Material m, int space)
        {
            int convertedSpace;
            Vector3 d;
            return TryGetConvertedDirection(m, out convertedSpace, out d) && convertedSpace == space ? d : DefaultDirection();
        }

        public static void ApplyDirection(Material m, int space, Vector3 direction)
        {
            if(m == null) return;
            if(direction.sqrMagnitude < 1e-6f) direction = Vector3.up;
            direction.Normalize();
            if(m.HasProperty(PropShadowSpace)) m.SetFloat(PropShadowSpace, space);
            if(m.HasProperty(PropShadowDirection)) m.SetVector(PropShadowDirection, new Vector4(direction.x, direction.y, direction.z, 0f));
        }

        //------------------------------------------------------------------------------------------
        // Avatar axis ("跟隨角色" space)
        //
        // The shader turns the direction into object space with _MCR_AvatarBasisX/Y/Z and then uses
        // unity_ObjectToWorld. For a SkinnedMeshRenderer that matrix is the root bone (or the renderer
        // when there is no root bone), so the axes are written in that space.
        //   X = right as seen from the front (= the avatar's left), Y = up, Z = the avatar's front.

        public static Transform ObjectSpaceTransform(Renderer r)
        {
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            if(smr != null && smr.rootBone != null) return smr.rootBone;
            return r.transform;
        }

        public static void ComputeAvatarBasis(Renderer r, Transform avatarRoot, out Vector3 bx, out Vector3 by, out Vector3 bz)
        {
            Transform root = avatarRoot != null ? avatarRoot : r.transform.root;
            Matrix4x4 worldToObject = ObjectSpaceTransform(r).worldToLocalMatrix;
            bx = SafeNormalize(worldToObject.MultiplyVector(-root.right), Vector3.left);
            by = SafeNormalize(worldToObject.MultiplyVector(root.up), Vector3.up);
            bz = SafeNormalize(worldToObject.MultiplyVector(root.forward), Vector3.forward);
        }

        public static void WriteAvatarBasis(Material m, Renderer r, Transform avatarRoot)
        {
            WriteAvatarBasis(m, r, avatarRoot, 0f);
        }

        /// <summary>bodyHeight: MacaronUzumore.BodyHeight of the avatar where many materials are written, 0 = measure it here.</summary>
        public static void WriteAvatarBasis(Material m, Renderer r, Transform avatarRoot, float bodyHeight)
        {
            if(m == null || r == null || !m.HasProperty(BasisProps[0])) return;
            Vector3 bx, by, bz;
            ComputeAvatarBasis(r, avatarRoot, out bx, out by, out bz);
            m.SetVector(BasisProps[0], new Vector4(bx.x, bx.y, bx.z, 0f));
            m.SetVector(BasisProps[1], new Vector4(by.x, by.y, by.z, 0f));
            m.SetVector(BasisProps[2], new Vector4(bz.x, bz.y, bz.z, 0f));
            if(!m.HasProperty(PropRimBody)) return;
            Transform root = avatarRoot != null ? avatarRoot : r.transform.root;
            m.SetVector(PropRimBody, ComputeRimBody(r, root, by, bodyHeight > 0f ? bodyHeight : MacaronUzumore.BodyHeight(root.gameObject)));
        }

        /// <summary>_MCR_OffsetRimBody of a renderer: x = 1 / body height in units of its object space, y = height of its
        /// origin (0 floor .. 1 top). Skinned vertices are drawn with an object matrix without scale, so x is per meter there.</summary>
        public static Vector4 ComputeRimBody(Renderer r, Transform root, Vector3 upOS, float bodyHeight)
        {
            Transform space = ObjectSpaceTransform(r);
            float height = Mathf.Max(bodyHeight, 0.01f);
            float unit = r is SkinnedMeshRenderer ? 1f : space.localToWorldMatrix.MultiplyVector(upOS).magnitude;
            return new Vector4(unit / height, Vector3.Dot(space.position - root.position, root.up) / height, 0f, 0f);
        }

        private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        {
            return v.sqrMagnitude > 1e-10f ? v.normalized : fallback;
        }

        /// <summary>VRC Avatar Descriptor above t, else the top-most Animator, else the hierarchy root.</summary>
        public static Transform FindAvatarRoot(Transform t)
        {
            Transform animatorRoot = null;
            for(Transform cur = t; cur != null; cur = cur.parent)
            {
                foreach(Component c in cur.GetComponents<Component>())
                {
                    if(c != null && c.GetType().Name == "VRCAvatarDescriptor") return cur;
                }
                if(cur.GetComponent<Animator>() != null) animatorRoot = cur;
            }
            return animatorRoot != null ? animatorRoot : (t != null ? t.root : null);
        }

        /// <summary>Renderers of an avatar, SkinnedMeshRenderers first (their space wins when a material is shared).</summary>
        public static List<Renderer> AvatarRenderers(GameObject avatar)
        {
            List<Renderer> list = new List<Renderer>();
            if(avatar == null) return list;
            list.AddRange(avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(r is SkinnedMeshRenderer) continue;
                if(r is MeshRenderer) list.Add(r);
            }
            return list;
        }

        /// <summary>True when nothing below avatar switches t off. An avatar that is itself switched off in the scene
        /// (or its parent) does not count: VRChat always shows it.</summary>
        public static bool IsActiveInAvatar(Transform t, Transform avatar)
        {
            for(; t != null && t != avatar; t = t.parent)
                if(!t.gameObject.activeSelf) return false;
            return true;
        }

        /// <summary>World bounds of the renderers that are active in avatar. False when there is none.</summary>
        internal static bool TryGetActiveBounds(GameObject avatar, Predicate<Renderer> include, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(!IsActiveInAvatar(r.transform, avatar.transform) || (include != null && !include(r))) continue;
                Bounds b = WorldBounds(r);
                if(!any) { bounds = b; any = true; } else bounds.Encapsulate(b);
            }
            return any;
        }

        // Renderer.bounds is not kept up to date on inactive objects.
        private static Bounds WorldBounds(Renderer r)
        {
            if(r.gameObject.activeInHierarchy) return r.bounds;
            Bounds local;
            var filter = r.GetComponent<MeshFilter>();
            if(r is SkinnedMeshRenderer) local = ((SkinnedMeshRenderer)r).localBounds;
            else if(r is MeshRenderer && filter != null && filter.sharedMesh != null) local = filter.sharedMesh.bounds;
            else return r.bounds;
            Matrix4x4 m = ObjectSpaceTransform(r).localToWorldMatrix;
            Vector3 extents = Vector3.zero;
            for(int axis = 0; axis < 3; axis++)
            {
                Vector3 v = m.GetColumn(axis) * local.extents[axis];
                extents += new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
            }
            return new Bounds(m.MultiplyPoint3x4(local.center), extents * 2f);
        }

        /// <summary>Writes the avatar axis of every given material that appears in the avatar. Returns the count.</summary>
        public static int WriteAvatarBasisForAvatar(GameObject avatar, ICollection<Material> only)
        {
            if(avatar == null) return 0;
            HashSet<Material> done = new HashSet<Material>();
            float bodyHeight = MacaronUzumore.BodyHeight(avatar);
            foreach(Renderer r in AvatarRenderers(avatar))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || done.Contains(m) || !IsMacaronMaterial(m)) continue;
                    if(only != null && !only.Contains(m)) continue;
                    WriteAvatarBasis(m, r, avatar.transform, bodyHeight);
                    EditorUtility.SetDirty(m);
                    done.Add(m);
                }
            }
            return done.Count;
        }

        /// <summary>Finds the materials in the open scenes and writes their avatar axis. Returns the count.</summary>
        public static int WriteAvatarBasisFromScene(ICollection<Material> materials)
        {
            HashSet<Material> done = new HashSet<Material>();
            List<Renderer> renderers = new List<Renderer>();
            renderers.AddRange(UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>(true));
            renderers.AddRange(UnityEngine.Object.FindObjectsOfType<MeshRenderer>(true));
            foreach(Renderer r in renderers)
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || done.Contains(m) || !materials.Contains(m)) continue;
                    WriteAvatarBasis(m, r, FindAvatarRoot(r.transform));
                    EditorUtility.SetDirty(m);
                    done.Add(m);
                }
            }
            return done.Count;
        }

        //------------------------------------------------------------------------------------------
        // Misc

        // Creates an asset folder and any missing parents, deepest existing ancestor first (recursive).
        public static void EnsureFolder(string assetPath)
        {
            string path = assetPath.Replace('\\', '/').TrimEnd('/');
            if(path.Length == 0 || AssetDatabase.IsValidFolder(path)) return;
            int cut = path.LastIndexOf('/');
            if(cut <= 0) return;                      // "Assets" itself always exists
            string parent = path.Substring(0, cut);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(cut + 1));
        }

        private static readonly HashSet<char> InvalidFileChars = new HashSet<char>(System.IO.Path.GetInvalidFileNameChars());

        // One pass over the name with a single buffer (instead of one string copy per invalid character).
        public static string SafeFileName(string name)
        {
            if(string.IsNullOrEmpty(name)) return "Avatar";
            char[] chars = name.ToCharArray();
            for(int i = 0; i < chars.Length; i++) if(InvalidFileChars.Contains(chars[i])) chars[i] = '_';
            string safe = new string(chars).Trim();
            return safe.Length == 0 ? "Avatar" : safe;
        }

        //------------------------------------------------------------------------------------------
        // NDMF Preview Proxy Resolution (side-effect-free reflection, zero new asmdef dependencies)

        private const string NdmfProxyNamePrefix = "Proxy renderer for ";
        private static bool s_ndmfProxyBound;
        private static bool s_ndmfCleanupHooked;
        private static MethodInfo s_getOriginalForProxy;
        private static FieldInfo s_previewSceneField;
        private static string s_previewSceneName = "___NDMF Preview___";
        private static readonly Dictionary<GameObject, List<Renderer>> s_previewProxyMap = new Dictionary<GameObject, List<Renderer>>();
        private static readonly List<Renderer> s_previewProxyScratch = new List<Renderer>();
        private static readonly List<GameObject> s_previewRootScratch = new List<GameObject>();
        private static double s_previewProxyScanTime = -1.0;
        private static int s_lastPreviewRootCount = -1;

        private static void EnsureNdmfProxyBinding()
        {
            if(!s_ndmfCleanupHooked)
            {
                s_ndmfCleanupHooked = true;
                AssemblyReloadEvents.beforeAssemblyReload += InvalidatePreviewProxyCache;
                EditorApplication.playModeStateChanged += state =>
                {
                    if(state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredEditMode)
                        InvalidatePreviewProxyCache();
                };
            }
            if(s_ndmfProxyBound) return;
            s_ndmfProxyBound = true;
            try
            {
                Assembly ndmfAsm = null;
                foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if(string.Equals(a.GetName().Name, "nadena.dev.ndmf", StringComparison.Ordinal))
                    {
                        ndmfAsm = a;
                        break;
                    }
                }
                if(ndmfAsm == null) return;

                Type ndmfPreviewType = ndmfAsm.GetType("nadena.dev.ndmf.preview.NDMFPreview");
                if(ndmfPreviewType != null)
                {
                    s_getOriginalForProxy = ndmfPreviewType.GetMethod(
                        "GetOriginalObjectForProxy",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(GameObject) },
                        null);
                }

                Type sceneMgrType = ndmfAsm.GetType("nadena.dev.ndmf.preview.NDMFPreviewSceneManager");
                if(sceneMgrType != null)
                {
                    s_previewSceneField = sceneMgrType.GetField("_previewScene", BindingFlags.NonPublic | BindingFlags.Static);
                    FieldInfo nameField = sceneMgrType.GetField("PreviewSceneName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if(nameField != null)
                    {
                        string val = nameField.GetValue(null) as string;
                        if(!string.IsNullOrEmpty(val)) s_previewSceneName = val;
                    }
                }
            }
            catch
            {
                s_getOriginalForProxy = null;
                s_previewSceneField = null;
            }
        }

        private static Scene FindActiveNdmfPreviewScene()
        {
            Scene previewScene = default;
            if(s_previewSceneField != null)
            {
                try
                {
                    object val = s_previewSceneField.GetValue(null);
                    if(val is Scene sc) previewScene = sc;
                }
                catch { }
            }
            if(!previewScene.IsValid() || !previewScene.isLoaded)
            {
                previewScene = SceneManager.GetSceneByName(s_previewSceneName);
            }
            if(!previewScene.IsValid() || !previewScene.isLoaded) return default;
            return previewScene;
        }

        private static void ScanPreviewProxies(Scene previewScene)
        {
            foreach(List<Renderer> list in s_previewProxyMap.Values) list.Clear();
            s_previewProxyMap.Clear();

            previewScene.GetRootGameObjects(s_previewRootScratch);
            int rootCount = s_previewRootScratch.Count;
            if(s_getOriginalForProxy != null)
            {
                for(int i = 0; i < rootCount; i++)
                {
                    GameObject root = s_previewRootScratch[i];
                    if(root == null) continue;
                    foreach(Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if(r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                        GameObject orig = ResolveOriginalObject(r.gameObject);
                        if(orig == null || orig == r.gameObject) continue;
                        if(!s_previewProxyMap.TryGetValue(orig, out List<Renderer> list))
                        {
                            list = new List<Renderer>(1);
                            s_previewProxyMap[orig] = list;
                        }
                        list.Add(r);
                    }
                }
            }
            s_previewProxyScanTime = EditorApplication.timeSinceStartup;
            s_lastPreviewRootCount = rootCount;
        }

        private static bool SameRendererKind(Renderer a, Renderer b)
        {
            return (a is SkinnedMeshRenderer && b is SkinnedMeshRenderer)
                || (a is MeshRenderer && b is MeshRenderer);
        }

        private static void CollectFallbackProxies(Scene previewScene, Renderer original, List<Renderer> results)
        {
            string expectedName = NdmfProxyNamePrefix + original.gameObject.name;
            previewScene.GetRootGameObjects(s_previewRootScratch);
            var origSmr = original as SkinnedMeshRenderer;
            MeshFilter origMf = origSmr == null ? original.GetComponent<MeshFilter>() : null;
            Mesh origMesh = origMf != null ? origMf.sharedMesh : null;
            Transform expectedRoot = origSmr != null ? (origSmr.rootBone != null ? origSmr.rootBone : origSmr.transform) : null;

            for(int i = 0; i < s_previewRootScratch.Count; i++)
            {
                GameObject root = s_previewRootScratch[i];
                if(root == null || !string.Equals(root.name, expectedName, StringComparison.Ordinal)) continue;
                Renderer proxy = root.GetComponent<Renderer>();
                if(proxy == null || proxy == original || !proxy.enabled || !proxy.gameObject.activeInHierarchy) continue;
                if(!SameRendererKind(original, proxy)) continue;

                bool same;
                if(origSmr != null)
                {
                    var proxySmr = proxy as SkinnedMeshRenderer;
                    same = proxySmr != null && proxySmr.rootBone == expectedRoot;
                }
                else
                {
                    MeshFilter proxyMf = proxy.GetComponent<MeshFilter>();
                    Mesh proxyMesh = proxyMf != null ? proxyMf.sharedMesh : null;
                    bool posMatch = (proxy.transform.position - original.transform.position).sqrMagnitude < 1e-6f;
                    same = posMatch && (proxyMesh == origMesh || IsPrefixVertexCompatible(origMesh, proxyMesh));
                }
                if(same) results.Add(proxy);
            }
        }

        private static bool RefreshProxyCacheIfNeeded(out Scene previewScene)
        {
            EnsureNdmfProxyBinding();
            previewScene = FindActiveNdmfPreviewScene();
            if(!previewScene.IsValid() || !previewScene.isLoaded)
            {
                if(s_previewProxyMap.Count > 0) s_previewProxyMap.Clear();
                return false;
            }
            if(s_getOriginalForProxy != null)
            {
                double now = EditorApplication.timeSinceStartup;
                if(now - s_previewProxyScanTime > 0.05 || previewScene.rootCount != s_lastPreviewRootCount)
                {
                    ScanPreviewProxies(previewScene);
                }
            }
            return true;
        }

        /// <summary>
        /// Monotonic revision bumped when an NDMF preview filter mutates proxy mesh geometry
        /// (vertices, normals, or bindposes) in-place without replacing the Mesh instance.
        /// </summary>
        public static int PreviewGeometryRevision { get; private set; }

        /// <summary>Notifies Scene View geometry caches that proxy mesh data changed in-place.</summary>
        public static void NotifyPreviewGeometryChanged()
        {
            PreviewGeometryRevision = unchecked(PreviewGeometryRevision + 1);
        }

        /// <summary>Returns the sharedMesh of a SkinnedMeshRenderer or the sibling MeshFilter of a MeshRenderer.</summary>
        public static Mesh GetRendererSharedMesh(Renderer r)
        {
            if(r == null) return null;
            if(r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            return mf != null ? mf.sharedMesh : null;
        }

        /// <summary>
        /// True when <paramref name="candidateMesh"/> preserves the vertex prefix and original submesh layout
        /// of <paramref name="sourceMesh"/> (e.g. BodyStudio deformed vertices or EyeCap appended lid submesh).
        /// Zero-allocation and safe on non-readable meshes.
        /// </summary>
        public static bool IsPrefixVertexCompatible(Mesh sourceMesh, Mesh candidateMesh)
        {
            if(sourceMesh == null || candidateMesh == null) return false;
            if(candidateMesh == sourceMesh) return true;
            if(candidateMesh.vertexCount < sourceMesh.vertexCount) return false;
            int srcSub = sourceMesh.subMeshCount;
            if(candidateMesh.subMeshCount < srcSub) return false;
            if(candidateMesh.vertexCount == sourceMesh.vertexCount && candidateMesh.subMeshCount == srcSub) return true;
            for(int s = 0; s < srcSub; s++)
            {
                if(candidateMesh.GetTopology(s) != sourceMesh.GetTopology(s)) return false;
                if(candidateMesh.GetIndexCount(s) != sourceMesh.GetIndexCount(s)) return false;
            }
            return true;
        }

        /// <summary>
        /// True when <paramref name="candidateMesh"/> preserves the vertex prefix of <paramref name="sourceMesh"/>
        /// even if a downstream preview filter moved triangles out of original submeshes into appended submeshes
        /// (e.g. Sheer Hair splitting eye/brow triangles out of BodyStudio's deformed face mesh).
        /// Zero-allocation and safe on non-readable meshes.
        /// </summary>
        private static bool IsVertexPrefixSplitCompatible(Mesh sourceMesh, Mesh candidateMesh)
        {
            if(sourceMesh == null || candidateMesh == null) return false;
            if(candidateMesh == sourceMesh) return true;
            if(IsPrefixVertexCompatible(sourceMesh, candidateMesh)) return true;
            if(candidateMesh.vertexCount < sourceMesh.vertexCount) return false;
            int srcSub = sourceMesh.subMeshCount;
            if(candidateMesh.subMeshCount < srcSub) return false;
            for(int s = 0; s < srcSub; s++)
            {
                if(candidateMesh.GetTopology(s) != sourceMesh.GetTopology(s)) return false;
                if(candidateMesh.GetIndexCount(s) > sourceMesh.GetIndexCount(s)) return false;
            }
            return true;
        }

        /// <summary>
        /// Collects all active NDMF preview proxy renderers corresponding to <paramref name="original"/>.
        /// Returns the number of proxies added to <paramref name="results"/>.
        /// </summary>
        public static int ResolvePreviewRenderers(Renderer original, List<Renderer> results)
        {
            if(results == null) return 0;
            results.Clear();
            if(original == null || EditorApplication.isPlayingOrWillChangePlaymode) return 0;
            if(!RefreshProxyCacheIfNeeded(out Scene previewScene)) return 0;

            if(s_getOriginalForProxy != null)
            {
                bool rescanNeeded = false;
                if(s_previewProxyMap.TryGetValue(original.gameObject, out List<Renderer> cached))
                {
                    for(int i = 0; i < cached.Count; i++)
                    {
                        Renderer p = cached[i];
                        if(p == null || !p.enabled || !p.gameObject.activeInHierarchy) { rescanNeeded = true; break; }
                        if(SameRendererKind(original, p)) results.Add(p);
                    }
                }
                if(rescanNeeded)
                {
                    results.Clear();
                    ScanPreviewProxies(previewScene);
                    if(s_previewProxyMap.TryGetValue(original.gameObject, out cached))
                    {
                        for(int i = 0; i < cached.Count; i++)
                        {
                            Renderer p = cached[i];
                            if(p != null && p.enabled && p.gameObject.activeInHierarchy && SameRendererKind(original, p))
                                results.Add(p);
                        }
                    }
                }
                return results.Count;
            }

            CollectFallbackProxies(previewScene, original, results);
            return results.Count;
        }

        /// <summary>
        /// Resolves the currently active NDMF preview proxy renderer for an original scene renderer,
        /// or returns <paramref name="original"/> when preview is inactive or NDMF is absent.
        /// </summary>
        public static Renderer ResolvePreviewRenderer(Renderer original)
        {
            if(original == null || EditorApplication.isPlayingOrWillChangePlaymode) return original;
            int count = ResolvePreviewRenderers(original, s_previewProxyScratch);
            Renderer result = count > 0 ? s_previewProxyScratch[count - 1] : original;
            s_previewProxyScratch.Clear();
            return result;
        }

        /// <summary>
        /// Resolves the preferred renderer and mesh for Scene View raycasting, bounds, and BakeMesh overlays.
        /// When <paramref name="allowAppendedVertices"/> is true, accepts proxies whose mesh preserves the
        /// source vertex prefix and submesh layout (e.g. EyeCapPreviewFilter combined with BodyStudioPreviewFilter).
        /// </summary>
        public static bool TryResolvePreviewGeometry(
            Renderer original,
            Mesh sourceMesh,
            out Renderer targetRenderer,
            out Mesh targetMesh,
            bool allowAppendedVertices = true)
        {
            return TryResolvePreviewGeometryCore(original, sourceMesh, out targetRenderer, out targetMesh, allowAppendedVertices, true);
        }

        /// <summary>
        /// Like <see cref="TryResolvePreviewGeometry(Renderer, Mesh, out Renderer, out Mesh, bool)"/>, but also accepts
        /// preview proxies whose original submeshes were split into appended submeshes without reindexing vertices
        /// (e.g. BodyStudio combined with Sheer Hair). Only use when the caller indexes vertices using its own original triangles.
        /// </summary>
        public static bool TryResolvePreviewVertexGeometry(
            Renderer original,
            Mesh sourceMesh,
            out Renderer targetRenderer,
            out Mesh targetMesh,
            bool allowAppendedVertices = true)
        {
            return TryResolvePreviewGeometryCore(original, sourceMesh, out targetRenderer, out targetMesh, allowAppendedVertices, false);
        }

        private static bool TryResolvePreviewGeometryCore(
            Renderer original,
            Mesh sourceMesh,
            out Renderer targetRenderer,
            out Mesh targetMesh,
            bool allowAppendedVertices,
            bool requireSubmeshLayout)
        {
            targetRenderer = original;
            targetMesh = sourceMesh != null ? sourceMesh : GetRendererSharedMesh(original);
            if(original == null) return false;
            if(sourceMesh == null) sourceMesh = targetMesh;

            int count = ResolvePreviewRenderers(original, s_previewProxyScratch);
            for(int i = count - 1; i >= 0; i--)
            {
                Renderer proxy = s_previewProxyScratch[i];
                Mesh proxyMesh = GetRendererSharedMesh(proxy);
                if(proxyMesh == null) continue;
                bool ok = sourceMesh == null
                    || (allowAppendedVertices
                        ? (requireSubmeshLayout
                            ? IsPrefixVertexCompatible(sourceMesh, proxyMesh)
                            : IsVertexPrefixSplitCompatible(sourceMesh, proxyMesh))
                        : (proxyMesh.vertexCount == sourceMesh.vertexCount && proxyMesh.subMeshCount == sourceMesh.subMeshCount));
                if(ok)
                {
                    targetRenderer = proxy;
                    targetMesh = proxyMesh;
                    s_previewProxyScratch.Clear();
                    return true;
                }
            }
            s_previewProxyScratch.Clear();
            return targetMesh != null;
        }

        /// <summary>
        /// Overload of <see cref="TryResolvePreviewGeometry(Renderer, Mesh, out Renderer, out Mesh, bool)"/>
        /// for callers that track only the source vertex count (e.g. Color Changer cached slot positions).
        /// </summary>
        public static bool TryResolvePreviewGeometry(
            Renderer original,
            int requiredVertexCount,
            out Renderer targetRenderer,
            out Mesh targetMesh,
            bool allowAppendedVertices = true)
        {
            targetRenderer = original;
            targetMesh = GetRendererSharedMesh(original);
            if(original == null) return false;

            int count = ResolvePreviewRenderers(original, s_previewProxyScratch);
            for(int i = count - 1; i >= 0; i--)
            {
                Renderer proxy = s_previewProxyScratch[i];
                Mesh proxyMesh = GetRendererSharedMesh(proxy);
                if(proxyMesh == null) continue;
                bool ok = requiredVertexCount <= 0
                    || (allowAppendedVertices
                        ? proxyMesh.vertexCount >= requiredVertexCount
                        : proxyMesh.vertexCount == requiredVertexCount);
                if(ok)
                {
                    targetRenderer = proxy;
                    targetMesh = proxyMesh;
                    s_previewProxyScratch.Clear();
                    return true;
                }
            }
            s_previewProxyScratch.Clear();
            return targetMesh != null;
        }

        /// <summary>
        /// Resolves an NDMF preview proxy GameObject back to its original scene GameObject,
        /// or returns <paramref name="obj"/> unchanged.
        /// </summary>
        public static GameObject ResolveOriginalObject(GameObject obj)
        {
            if(obj == null) return null;
            EnsureNdmfProxyBinding();
            if(s_getOriginalForProxy == null) return obj;
            try
            {
                GameObject orig = s_getOriginalForProxy.Invoke(null, new object[] { obj }) as GameObject;
                return orig != null ? orig : obj;
            }
            catch
            {
                return obj;
            }
        }

        /// <summary>
        /// Returns true when <paramref name="obj"/> belongs to NDMF's hidden preview scene or is a registered
        /// NDMF preview proxy object. Safe and cheap when NDMF is absent.
        /// </summary>
        public static bool IsNdmfPreviewObject(GameObject obj)
        {
            if(obj == null) return false;
            EnsureNdmfProxyBinding();
            Scene sc = obj.scene;
            if(sc.IsValid() && string.Equals(sc.name, s_previewSceneName, StringComparison.Ordinal))
                return true;
            if(s_getOriginalForProxy != null)
            {
                GameObject orig = ResolveOriginalObject(obj);
                if(orig != null && orig != obj) return true;
            }
            return false;
        }

        /// <summary>Clears the cached mapping between scene renderers and NDMF preview proxies.</summary>
        public static void InvalidatePreviewProxyCache()
        {
            s_previewProxyScanTime = -1.0;
            s_lastPreviewRootCount = -1;
            s_previewProxyScratch.Clear();
            s_previewRootScratch.Clear();
            foreach(List<Renderer> list in s_previewProxyMap.Values) list.Clear();
            s_previewProxyMap.Clear();
        }

        /// <summary>Unwraps a temporary live-preview material back to its original asset material.</summary>
        public static Material UnwrapPreviewMaterial(Material material)
        {
            return MacaronPreviewCoordinator.UnwrapMaterial(material);
        }

    }
}
#endif
