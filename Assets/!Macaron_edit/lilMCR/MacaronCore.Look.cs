#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR
{
    /// <summary>Optional looks that have their own shader keyword. Used to keep the variant of a look that is off at rest
    /// but switched on by an animation.</summary>
    [Flags]
    public enum MacaronLook
    {
        None = 0,
        Halftone = 1,
        Droplet = 2,
        Pattern = 4,
        Transmission = 8,
        PcssHalftone = 16,
        /// <summary>The light menu's "Lock to World". Off at rest on every material, so only builds use its keyword.</summary>
        ShadowLock = 32,
        /// <summary>GTAO's Wide Amount is animated: the kernels with the wide band stay.</summary>
        GtaoWide = 64,
    }

    // Offset Rim, halftone, droplets, shadow pattern and transmission: which materials can use them, and their keywords /
    // derived values. Part of MacaronCore (see MacaronCore.cs).
    public static partial class MacaronCore
    {
        public const string KeywordOffsetRim = "_MCR_OFFSET_RIM_ON";
        public const string KeywordHalftone = "_MCR_HALFTONE_ON";
        public const string KeywordDroplet = "_MCR_DROPLET_ON";
        public const string KeywordPattern = "_LMP_PATTERN_ON";
        public const string KeywordTransmission = "_LMP_TRANS_ON";
        public const string KeywordPcssHalftone = "_LMP_HALFTONE_ON";
        public const string KeywordShadowLock = "_MCR_SHADOW_LOCK_ON";
        /// <summary>Set while GTAO's Wide Amount is 0: leaves the wide band out of the compiled shader.</summary>
        public const string KeywordGtaoNoWide = "_MCR_GTAO_NO_WIDE";

        public const string PropRimMode = "_MCR_DepthRimMode";
        public const string PropRimGradient = "_MCR_OffsetRimGradient";
        /// <summary>Height of the avatar and of the mesh origin, for the height gradient (written by WriteAvatarBasis).</summary>
        public const string PropRimBody = "_MCR_OffsetRimBody";
        /// <summary>Avatar scale in VRChat, animated by the build pass (MacaronRimGradientPass).</summary>
        public const string PropRimScale = "_MCR_OffsetRimScale";
        public const string PropHalftone = "_MCR_HalftoneEnable";
        public const string PropDroplet = "_MCR_DropletEnable";
        public const string PropDropletMask = "_MCR_DropletMask";
        public const string PropPattern = "_lilMCRPCSS_Pattern";
        public const string PropPatternKind = "_lilMCRPCSS_PatternKind";
        public const string PropPatternTex = "_lilMCRPCSS_PatternTex";
        public const string PropTransmission = "_lilMCRPCSS_Trans";
        public const string PropTransmissionMask = "_lilMCRPCSS_TransMask";
        public const string PropPcssHalftone = "_lilMCRPCSS_Halftone";
        public const string PropShadowLock = "_MCR_AdjShadowLock";
        public const string PropGtaoWide = "_MCR_GTAOWideAmount";
        public const string PropPcssMode = "_lilMCRPCSS_Mode";
        private const string PropPcssDstBlend = "_lilMCRPCSS_DstBlend";

        /// <summary>Value of _lilMCRPCSS_PatternKind that uses the user's own texture.</summary>
        public const int PatternKindOwn = 7;

        // Bundled patterns (Textures/MCR_Pattern*.png), in the order of _lilMCRPCSS_PatternKind.
        private static readonly string[] PatternTexGuids =
        {
            "304537bb7b1d518a83f93759e4b5fbf0",   // Leaves
            "54c883f1f54e56b3a183085c4e756ef8",   // Blinds
            "083b4e430399546788c9d539da58b9c2",   // Window
            "b6df762051ca58bcb435572b745850d6",   // Water
            "836b89f342855a45b6490330b9c5f750",   // Stars
            "3bdf1140208853b580ba4cda58d7bc0a",   // Sakura
            "8474aac1e1d25878be918211fb4f67e6",   // Lattice
        };

        // GUID of the user's own pattern texture while a bundled one is in the slot (restored with "Your own texture").
        private const string OwnPatternTag = "MCR_PatternTex";
        // Build clones only: looks switched on by an animation. Later passes copy the material and sync it again.
        private const string KeepLookTag = "MCR_KeepLook";

        // _lilMCRPCSS_DstBlend values (UnityEngine.Rendering.BlendMode Zero / SrcAlpha).
        private const float DstBlendZero = 0f, DstBlendSrcAlpha = 5f;

        //------------------------------------------------------------------------------------------
        // Property groups

        /// <summary>Settings of the "Other" section that exist only in the lilMCR PCSS shaders.</summary>
        public static bool IsPcssLookProperty(string name)
        {
            return name != null && (IsPcssOnlyLook(name) || name == PropPcssHalftone);
        }

        // Shadow pattern and transmission: need the blocker distance / the PCSS light, not computed for PCF.
        private static bool IsPcssOnlyLook(string name)
        {
            return name.StartsWith(PropPattern, StringComparison.Ordinal) || name.StartsWith(PropTransmission, StringComparison.Ordinal);
        }

        private static bool IsMainLookProperty(string name)
        {
            return name != null && (name.StartsWith("_MCR_Halftone", StringComparison.Ordinal) || name.StartsWith("_MCR_Droplet", StringComparison.Ordinal));
        }

        /// <summary>True when the setting has no effect on m because its PCSS shadow type is PCF.</summary>
        public static bool IsLockedByPcf(Material m, string name)
        {
            return m != null && name != null && IsPcssOnlyLook(name) && m.HasProperty(PropPcssMode) && m.GetFloat(PropPcssMode) > 0.5f;
        }

        /// <summary>Shader default of a Vector property.</summary>
        public static Vector4 DefaultVector(Shader shader, string name)
        {
            int i = shader != null ? shader.FindPropertyIndex(name) : -1;
            return i >= 0 ? shader.GetPropertyDefaultVectorValue(i) : Vector4.zero;
        }

        //------------------------------------------------------------------------------------------
        // Keywords and derived values

        private static bool IsOn(Material m, string prop)
        {
            return m.HasProperty(prop) && m.GetFloat(prop) > 0.5f;
        }

        // A keyword of a family that does not have the look (Fur, Lite ...) must stay off, or every sync reports a change.
        private static bool DeclaresKeyword(Material m, string keyword)
        {
            return m.shader.keywordSpace.FindKeyword(keyword).isValid;
        }

        /// <summary>True when the material draws Offset Rim with a height gradient.</summary>
        public static bool UsesRimGradient(Material m)
        {
            return IsMacaronMaterial(m) && IsOn(m, PropRimGradient) && IsOn(m, PropRimMode) && DeclaresKeyword(m, KeywordOffsetRim);
        }

        private static bool WantLook(Material m, string prop, bool keep, string keyword)
        {
            return m.HasProperty(prop) && (keep || m.GetFloat(prop) > 0.5f) && DeclaresKeyword(m, keyword);
        }

        private static bool WantDroplet(Material m, MacaronLook keep)
        {
            return WantLook(m, PropDroplet, (keep & MacaronLook.Droplet) != 0, KeywordDroplet);
        }

        // Only for materials that compile GTAO, so the other methods do not get a second, identical variant.
        private static bool WantGtaoNoWide(Material m, MacaronLook keep)
        {
            return (keep & MacaronLook.GtaoWide) == 0 && m.HasProperty(PropGtaoWide) && m.GetFloat(PropGtaoWide) <= 0f
                && !m.IsKeywordEnabled(KeywordNoDepthFx) && !m.IsKeywordEnabled(KeywordOccSSAO)
                && !m.IsKeywordEnabled(KeywordOccRay) && !m.IsKeywordEnabled(KeywordOccSoft);
        }

        // One rule for the check and the change: apply = false only reports whether something would change.
        private static bool SyncLook(Material m, MacaronLook keep, bool forBuildClone, bool apply)
        {
            bool changed = false;
            MacaronLook stored = StoredKeepLook(m);
            // Materials that are edited, and families without the keyword, do not need the lock.
            bool hasLock = DeclaresKeyword(m, KeywordShadowLock);
            if(!forBuildClone || !hasLock) keep &= ~MacaronLook.ShadowLock;
            bool hasNoWide = DeclaresKeyword(m, KeywordGtaoNoWide);
            if(!hasNoWide) keep &= ~MacaronLook.GtaoWide;
            keep |= stored;
            if(forBuildClone)
            {
                if(keep != stored)
                {
                    changed = true;
                    if(apply) m.SetOverrideTag(KeepLookTag, ((int)keep).ToString(CultureInfo.InvariantCulture));
                }
            }

            bool pcf = IsOn(m, PropPcssMode);
            bool offsetRim = IsOn(m, PropRimMode) && DeclaresKeyword(m, KeywordOffsetRim);
            bool halftone = WantLook(m, PropHalftone, (keep & MacaronLook.Halftone) != 0, KeywordHalftone);
            bool droplet = WantDroplet(m, keep);
            bool pattern = !pcf && WantLook(m, PropPattern, (keep & MacaronLook.Pattern) != 0, KeywordPattern);
            bool trans = !pcf && WantLook(m, PropTransmission, (keep & MacaronLook.Transmission) != 0, KeywordTransmission);
            // Its own switch, but the settings are those of the main pass: only for shaders that have them.
            bool pcssHalftone = DeclaresKeyword(m, KeywordHalftone) && WantLook(m, PropPcssHalftone, (keep & MacaronLook.PcssHalftone) != 0, KeywordPcssHalftone);

            changed |= SetKeyword(m, KeywordOffsetRim, offsetRim, apply);
            changed |= SetKeyword(m, KeywordHalftone, halftone, apply);
            changed |= SetKeyword(m, KeywordDroplet, droplet, apply);
            changed |= SetKeyword(m, KeywordPattern, pattern, apply);
            changed |= SetKeyword(m, KeywordTransmission, trans, apply);
            changed |= SetKeyword(m, KeywordPcssHalftone, pcssHalftone, apply);
            changed |= SetKeyword(m, KeywordShadowLock, hasLock && (keep & MacaronLook.ShadowLock) != 0, apply);
            changed |= SetKeyword(m, KeywordGtaoNoWide, hasNoWide && WantGtaoNoWide(m, keep), apply);

            if(m.HasProperty(PropPcssDstBlend))
            {
                float blend = trans ? DstBlendSrcAlpha : DstBlendZero;
                if(!Mathf.Approximately(m.GetFloat(PropPcssDstBlend), blend))
                {
                    changed = true;
                    if(apply) m.SetFloat(PropPcssDstBlend, blend);
                }
            }

            if(pattern) changed |= SyncPatternTexture(m, forBuildClone, apply);
            if(forBuildClone)
            {
                // Textures of looks that are off would still be uploaded with the avatar.
                if(!pattern) changed |= ClearTexture(m, PropPatternTex, apply);
                if(!trans) changed |= ClearTexture(m, PropTransmissionMask, apply);
                if(!droplet) changed |= ClearTexture(m, PropDropletMask, apply);
            }
            return changed;
        }

        private static bool SetKeyword(Material m, string keyword, bool want, bool apply)
        {
            if(m.IsKeywordEnabled(keyword) == want) return false;
            if(apply)
            {
                if(want) m.EnableKeyword(keyword); else m.DisableKeyword(keyword);
            }
            return true;
        }

        private static bool ClearTexture(Material m, string prop, bool apply)
        {
            if(!m.HasProperty(prop) || m.GetTexture(prop) == null) return false;
            if(apply) m.SetTexture(prop, null);
            return true;
        }

        private static MacaronLook StoredKeepLook(Material m)
        {
            int value;
            return int.TryParse(m.GetTag(KeepLookTag, false, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                ? (MacaronLook)value : MacaronLook.None;
        }

        private static string TextureGuid(Texture t)
        {
            string guid;
            long id;
            return t != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(t, out guid, out id) ? guid : "";
        }

        // The slot follows the pattern kind: a bundled texture for 0 - 6, the user's own for 7.
        private static bool SyncPatternTexture(Material m, bool forBuildClone, bool apply)
        {
            if(!m.HasProperty(PropPatternTex) || !m.HasProperty(PropPatternKind)) return false;
            Texture held = m.GetTexture(PropPatternTex);
            string heldGuid = TextureGuid(held);
            bool heldBundled = Array.IndexOf(PatternTexGuids, heldGuid) >= 0;
            int kind = Mathf.RoundToInt(m.GetFloat(PropPatternKind));

            if(kind < 0 || kind >= PatternTexGuids.Length)
            {
                if(!heldBundled) return false;
                if(!apply) return true;
                string own = m.GetTag(OwnPatternTag, false, "");
                m.SetTexture(PropPatternTex, own.Length > 0 ? AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(own)) : null);
                return true;
            }

            if(heldGuid == PatternTexGuids[kind]) return false;
            Texture want = AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(PatternTexGuids[kind]));
            if(want == null || want == held) return false;
            if(!apply) return true;
            // Remember the user's own texture (an emptied slot forgets it).
            if(!forBuildClone && !heldBundled && m.GetTag(OwnPatternTag, false, "") != heldGuid) m.SetOverrideTag(OwnPatternTag, heldGuid);
            m.SetTexture(PropPatternTex, want);
            return true;
        }

        // Reset: the bundled texture leaves the slot, the user's own stays unless textures are reset too.
        private static void ResetPatternTexture(Material m, bool includeTextures)
        {
            if(includeTextures) m.SetOverrideTag(OwnPatternTag, "");
            if(m.HasProperty(PropPatternTex) && Array.IndexOf(PatternTexGuids, TextureGuid(m.GetTexture(PropPatternTex))) >= 0)
            {
                string own = m.GetTag(OwnPatternTag, false, "");
                m.SetTexture(PropPatternTex, own.Length > 0 ? AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(own)) : null);
            }
        }

        /// <summary>Called after a section reset (texture slots kept).</summary>
        public static void ResetPatternTexture(Material m) { if(m != null) ResetPatternTexture(m, false); }

        //------------------------------------------------------------------------------------------
        // Looks switched by an animation

        private static MacaronLook AnimatedLookOf(string propName)
        {
            switch(propName)
            {
                case "material." + PropHalftone: return MacaronLook.Halftone;
                case "material." + PropDroplet: return MacaronLook.Droplet;
                case "material." + PropPattern: return MacaronLook.Pattern;
                case "material." + PropTransmission: return MacaronLook.Transmission;
                case "material." + PropPcssHalftone: return MacaronLook.PcssHalftone;
                case "material." + PropShadowLock: return MacaronLook.ShadowLock;
                case "material." + PropGtaoWide: return MacaronLook.GtaoWide;
                default: return MacaronLook.None;
            }
        }

        /// <summary>The materials of avatar whose look switches are animated by any clip, with the looks each one needs.</summary>
        public static Dictionary<Material, MacaronLook> CollectAnimatedLookMaterials(GameObject avatar)
        {
            return LooksOf(ScanAnimatedMaterials(avatar, AnimLooks));
        }

        private static Dictionary<Material, MacaronLook> LooksOf(HashSet<Material>[] found)
        {
            var result = new Dictionary<Material, MacaronLook>();
            for(int g = AnimLookShift; g < AnimGroups; g++)
            {
                var look = (MacaronLook)(1 << (g - AnimLookShift));
                foreach(Material m in found[g])
                {
                    MacaronLook have;
                    result.TryGetValue(m, out have);
                    result[m] = have | look;
                }
            }
            return result;
        }
    }
}
#endif
