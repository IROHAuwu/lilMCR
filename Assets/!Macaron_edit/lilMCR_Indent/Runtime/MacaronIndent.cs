using System;
using System.Collections.Generic;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// lilMCR Skin Press configuration attached under &lt;AvatarRoot&gt;/lilMCR/lilMCR_SkinPress.
    /// Everything is applied non-destructively at build time by NDMF; the scene avatar is never modified.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Skin Press")]
    public sealed class MacaronIndent : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const string ObjectName = "lilMCR_SkinPress";
        public const string LegacyObjectName = "lilMCR_Indent";
        public const string ParameterBase = "MCR_Indent";
        public const string PreviewMaterialSuffix = " (Skin Press Preview)";
        public const string MenuParameter = "Macaron/Active";
        public const int MaxCollisionTags = 16;

        public const string PropTessEnable = "_MCR_IndentTessEnable";
        public const string PropTessMaxFactor = "_MCR_IndentTessMaxFactor";
        public const string PropTessTargetEdge = "_MCR_IndentTessTargetEdge";
        public const string PropTessMode = "_MCR_IndentTessMode";

        public const float DefaultTessMaxFactor = 6f;
        public const float MinTessMaxFactor = 1f;
        public const float MaxTessMaxFactor = 16f;

        public const float DefaultTessTargetEdge = 0.005f;
        public const float MinTessTargetEdge = 0.002f;
        public const float MaxTessTargetEdge = 0.02f;

        /// <summary>
        /// Fixed bit order matching mcr_indent.hlsl tag decoding:
        /// bit 0 = Finger, bit 1 = Hand, bit 2 = FingerLittle, bit 3 = MCR_Indent,
        /// bit 4 = HandL, bit 5 = HandR, bit 6 = FingerL, bit 7 = FingerR.
        /// </summary>
        public static readonly string[] DefaultCollisionTags =
        {
            "Finger",
            "Hand",
            "FingerLittle",
            "MCR_Indent",
            "HandL",
            "HandR",
            "FingerL",
            "FingerR",
        };

        [Header("Contact Detection")]
        public bool allowSelf;
        public bool allowOthers = true;
        public bool excludeOwnHands = true;
        public bool localOnly;

        [Header("Build & Menu")]
        public bool bakeSmoothNormals = true;
        public bool installMenu = true;
        public bool syncShaderKeywords = true;

        [Header("Auto-Tessellation (PC)")]
        public bool autoTessellation = false;
        [Range(MinTessMaxFactor, MaxTessMaxFactor)]
        public float tessellationMaxFactor = DefaultTessMaxFactor;
        [Range(MinTessTargetEdge, MaxTessTargetEdge)]
        public float tessellationTargetEdge = DefaultTessTargetEdge;

        [Header("Target Renderers")]
        public bool autoDetectRenderers = false;
        public List<Renderer> targetRenderers = new List<Renderer>();
        public List<string> extraTags = new List<string>();

        public float GetEffectiveTessMaxFactor()
        {
            return tessellationMaxFactor <= 0f
                ? DefaultTessMaxFactor
                : Mathf.Clamp(tessellationMaxFactor, MinTessMaxFactor, MaxTessMaxFactor);
        }

        public float GetEffectiveTessTargetEdge()
        {
            return tessellationTargetEdge <= 0f
                ? DefaultTessTargetEdge
                : Mathf.Clamp(tessellationTargetEdge, MinTessTargetEdge, MaxTessTargetEdge);
        }

        [Serializable]
        public sealed class MaterialSlotSetting
        {
            public Renderer renderer;
            public int slot;
            public Material source;
            public bool enabled;
        }

        [HideInInspector]
        public List<MaterialSlotSetting> materialSlots = new List<MaterialSlotSetting>();

        public bool TryGetMaterialSlot(Renderer renderer, int slot, Material source, out bool enabled)
        {
            enabled = false;
            if(materialSlots == null) return false;
            foreach(var entry in materialSlots)
            {
                if(entry == null || entry.renderer != renderer || entry.slot != slot || entry.source != source) continue;
                enabled = entry.enabled;
                return true;
            }
            return false;
        }

        public void SetMaterialSlot(Renderer renderer, int slot, Material source, bool enabled)
        {
            if(materialSlots == null) materialSlots = new List<MaterialSlotSetting>();
            materialSlots.RemoveAll(entry => entry == null || (entry.renderer == renderer && entry.slot == slot));
            materialSlots.Add(new MaterialSlotSetting { renderer = renderer, slot = slot, source = source, enabled = enabled });
        }

        /// <summary>
        /// Builds the ordered collision tag list (max 16 tags) preserving DefaultCollisionTags bit positions.
        /// </summary>
        public List<string> BuildCollisionTags()
        {
            var tags = new List<string>(DefaultCollisionTags.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < DefaultCollisionTags.Length; i++)
            {
                string tag = DefaultCollisionTags[i];
                if (seen.Add(tag)) tags.Add(tag);
            }

            if (extraTags != null)
            {
                for (int i = 0; i < extraTags.Count && tags.Count < MaxCollisionTags; i++)
                {
                    string raw = extraTags[i];
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string trimmed = raw.Trim();
                    if (seen.Add(trimmed)) tags.Add(trimmed);
                }
            }

            return tags;
        }
    }
}
