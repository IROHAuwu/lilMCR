using System;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

[assembly: ExportsPlugin(typeof(lilMCR.PCSS.LilMCRPcssPlugin))]

namespace lilMCR.PCSS
{
    /// <summary>
    /// Clears the "Editor preview" Default layer from dedicated lilMCR PCSS lights on the NDMF build copy.
    /// Runs during both Manual Bake and VRCSDK builds; skips Play Mode (Av3Emulator / Gesture Manager) so
    /// preview shadows remain visible on the Default layer while testing.
    /// </summary>
    public sealed class LilMCRPcssPlugin : Plugin<LilMCRPcssPlugin>
    {
        public override string QualifiedName => "liltoon_MCR.pcss";
        public override string DisplayName => "lilMCR PCSS";

        protected override void Configure()
        {
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR PCSS: clear editor preview layers", ClearEditorPreview);
        }

        private static void ClearEditorPreview(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            try
            {
                if(LilMCRPcssSetup.ClearEditorPreviewForBuild(ctx.AvatarRootObject))
                {
                    Debug.Log("[lilMCR PCSS] " + ctx.AvatarRootObject.name
                        + ": editor preview was on. The built avatar uses the VRChat layers only (the scene is unchanged).");
                }
            }
            catch(Exception e)
            {
                // Never stop a build because of this.
                Debug.LogWarning("[lilMCR PCSS] " + e.Message);
            }
        }
    }
}
