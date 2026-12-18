using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// lilMCR Body Studio configuration attached under &lt;AvatarRoot&gt;/lilMCR/lilMCR_BodyStudio.
    /// Stores Main/Fine body proportions, clothing anti-clipping overrides, safety protections, and opt-in
    /// in-game toggle settings. Processed non-destructively by NDMF at build time with zero temp .asset files.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Body Studio")]
    public sealed class MacaronBodyStudio : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const string ObjectName = "lilMCR_BodyStudio";
        public const string FitBlendShapePrefix = "lilMCR_BodyStudio_Fit_";
        public const string ParameterPrefix = "Macaron/BodyStudio";

        public BodyMainParams main = BodyMainParams.Default();
        public BodyFineParams fine = BodyFineParams.Default();
        public BodyClothSettings cloth = BodyClothSettings.Default();
        public BodyProtectionSettings protection = BodyProtectionSettings.Default();
        public BodyToggleSettings toggle = BodyToggleSettings.Default();
        public string activePresetName = "";

        public void ResetAll()
        {
            main = BodyMainParams.Default();
            fine = BodyFineParams.Default();
            activePresetName = "";
        }

        public void ResetRegion(BodyStudioRegionId region)
        {
            BodyStudioDraft.ResetRegionParams(region, ref main, ref fine);
        }

        public bool IsDefault(float eps = 1e-4f)
        {
            return main.IsDefault(eps) && fine.IsDefault(eps);
        }

        public bool IsRegionModified(BodyStudioRegionId region, BodyStudioTab tab, float eps = 1e-4f)
        {
            return BodyStudioDraft.IsRegionModifiedParams(region, tab, in main, in fine, eps);
        }

        public string ComputePreviewHash()
        {
            return BodyStudioDraft.ComputePreviewHashValues(in main, in fine, cloth, protection);
        }

        private void OnValidate()
        {
            main.Clamp();
            fine.Clamp();
            if (cloth == null) cloth = BodyClothSettings.Default();
            cloth.Clamp();
            if (protection == null) protection = BodyProtectionSettings.Default();
            protection.Clamp();
            if (toggle == null) toggle = BodyToggleSettings.Default();
            toggle.Clamp();
        }
    }
}
