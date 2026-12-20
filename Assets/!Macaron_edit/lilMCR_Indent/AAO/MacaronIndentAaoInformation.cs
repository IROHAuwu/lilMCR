#if LILMCR_AAO_API && LILMCR_NDMF
using Anatawa12.AvatarOptimizer.API;
using nadena.dev.ndmf.runtime;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Tells Avatar Optimizer (Trace and Optimize) what lilMCR Skin Press needs, so it is no longer reported as an
    /// unknown component. The component is consumed by lilMCR after AAO (Optimizing phase) and then removed, so AAO must
    /// keep it, whether or not its GameObject is active, together with the renderers it targets. AAO rewrites the
    /// targetRenderers references itself when it merges those renderers.
    /// </summary>
    // Compatibility notes (lilMCR.Indent.AAO.asmdef cannot hold JSON comments):
    // - versionDefines keeps com.anatawa12.avatar-optimizer scoped to "[1.9.0,2.0.0)": includes 1.9.x and future 1.10.x
    //   minor releases while excluding < 1.9.0 and breaking 2.0.0+ major releases. When outside range, defineConstraints
    //   skips compiling this assembly cleanly (preventing missing/breaking API compile errors), and MacaronIndentAaoHelper
    //   in lilMCR.Indent.Editor falls back to soft reflection.
    // - SemVer prerelease caveat: in Unity's interval syntax, 2.0.0-* prereleases sort below 2.0.0 and still match
    //   "[1.9.0,2.0.0)"; re-check in Unity's Assembly Definition Inspector if AAO publishes breaking 2.0.0 prereleases.
    // - Both LILMCR_AAO_API and LILMCR_NDMF are required because RuntimeUtil.FindAvatarInParents comes from
    //   nadena.dev.ndmf.runtime.
    // - materialSlots are applied in BuildPhase.Transforming before AAO runs, so only targetRenderers are registered here.
    // - autoReferenced is false and no .asmdef references lilMCR.Indent.AAO; MacaronIndentInspector probes it via
    //   Type.GetType("liltoon_MCR.Indent.MacaronIndentAaoInformation, lilMCR.Indent.AAO").
    [ComponentInformation(typeof(MacaronIndent))]
    internal sealed class MacaronIndentAaoInformation : ComponentInformation<MacaronIndent>
    {
        // Note on _MCR_IndentTessEnable / _MCR_IndentTessMaxFactor / _MCR_IndentTessTargetEdge / _MCR_IndentTessMode:
        // All four uniforms are declared in lilCustomShaderProperties.lilblock across both standard and Tessellation
        // Macaron shaders, so AAO RemoveUnusedMaterialProperties retains them on temporary clones automatically.
        // Auto-Tessellation shader switching runs in BuildPhase.Optimizing AfterPlugin("com.anatawa12.avatar-optimizer"),
        // and CollectMutations intentionally avoids ModifyProperties on renderers so AAO MergeSkinnedMesh stays unblocked.
        protected override void CollectDependency(MacaronIndent component, ComponentDependencyCollector collector)
        {
            var root = RuntimeUtil.FindAvatarInParents(component.transform);
            if (root != null) collector.AddDependency(root, component).EvenIfDependantDisabled();
            else collector.MarkEntrypoint();

            if (component.targetRenderers != null)
            {
                foreach (var renderer in component.targetRenderers)
                {
                    if (renderer != null) collector.AddDependency(renderer).EvenIfDependantDisabled();
                }
            }

            if (component.materialSlots != null)
            {
                foreach (var slot in component.materialSlots)
                {
                    if (slot != null && slot.renderer != null)
                        collector.AddDependency(slot.renderer).EvenIfDependantDisabled();
                }
            }
        }
    }
}
#endif
