using nadena.dev.ndmf;
using UnityEngine;

[assembly: ExportsPlugin(typeof(liltoon_MCR.MacaronPreviewGuardPlugin))]

namespace liltoon_MCR
{
    /// <summary>
    /// Runs at the very start of NDMF Resolving so Manual Bake and Play Mode builds restore all live editor
    /// previews (Color Changer, Neck Seam, Menu Studio, Skin Press, etc.) just like VRCSDK uploads.
    /// Kept in its own plugin class so ordering never conflicts with MacaronParamCompressorPlugin passes.
    /// </summary>
    public sealed class MacaronPreviewGuardPlugin : Plugin<MacaronPreviewGuardPlugin>
    {
        public override string QualifiedName => "liltoon_MCR.preview-guard";
        public override string DisplayName => "lilMCR: restore live preview edits";

        protected override void Configure()
        {
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("liltoon_MCR.color-changer")
                .BeforePlugin("liltoon_MCR.pcss")
                .BeforePlugin("macaron.lilmcr-face-fix")
                .BeforePlugin("liltoon_MCR.param-compressor")
                .BeforePlugin("nadena.dev.modular-avatar")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .BeforePlugin("jp.lilxyzw.lilycalinventory")
                .BeforePlugin("meltzzz.morphia")
                .Run("lilMCR: restore live preview edits", ctx =>
                {
                    if(ctx == null || ctx.AvatarRootObject == null) return;
                    int n = MacaronPreviewCoordinator.RestoreCloneForBuild(ctx.AvatarRootObject);
                    if(n > 0)
                        Debug.Log("[lilMCR] Restored live preview overrides on " + n + " build-clone renderer(s) before NDMF resolving.");
                });
        }
    }
}
