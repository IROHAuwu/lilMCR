#if LILMCR_AAO_API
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
    [ComponentInformation(typeof(MacaronIndent))]
    internal sealed class MacaronIndentAaoInformation : ComponentInformation<MacaronIndent>
    {
        protected override void CollectDependency(MacaronIndent component, ComponentDependencyCollector collector)
        {
            var root = RuntimeUtil.FindAvatarInParents(component.transform);
            if (root != null) collector.AddDependency(root, component).EvenIfDependantDisabled();
            else collector.MarkEntrypoint();

            if (component.targetRenderers == null) return;
            foreach (var renderer in component.targetRenderers)
            {
                if (renderer != null) collector.AddDependency(renderer).EvenIfDependantDisabled();
            }
        }
    }
}
#endif
