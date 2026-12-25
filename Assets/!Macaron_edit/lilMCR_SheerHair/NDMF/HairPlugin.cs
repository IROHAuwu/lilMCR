using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using nadena.dev.ndmf.localization;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: ExportsPlugin(typeof(Macaron.Hair.HairPlugin))]
[assembly: ExportsPlugin(typeof(Macaron.Hair.HairPluginFaceMemory))]

namespace Macaron.Hair
{
    public sealed class HairPlugin : Plugin<HairPlugin>
    {
        public override string QualifiedName => "macaron.lilmcr-hair";
        public override string DisplayName => "lilMCR Sheer Hair";

        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("nadena.dev.modular-avatar.late-transform-stages")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Sheer Hair (eyes through hair / fake shadow)", ctx => Apply(ctx))
                .PreviewingWith(new HairPreviewFilter());
        }

        private const string ValidationKey = "SheerHair:InvalidSettings";
        private static readonly Localizer ValidationText = new Localizer("en-US", () =>
            new List<(string, Func<string, string>)>
            {
                ("en-US", key => key == ValidationKey ? HairBuildValidation.Title :
                    key == ValidationKey + ":description" ? "{0}" : null)
            });

        static void Apply(BuildContext ctx)
        {
            foreach (var s in ctx.AvatarRootObject.GetComponentsInChildren<MacaronSheerHair>(true))
            {
                if (HairBuildValidation.NeedsHair(s))
                {
                    var input = HairInput.FromRenderers(s);
                    var faces = ctx.GetState<HairPluginFaceMemory.Faces>().before;
                    if (s.face && input.TryGetValue(s.face, out var face) && faces.TryGetValue(s.face, out var before)) face.before = before;
                    var result = HairBuilder.Build(s, input, isPluginBuild: true);
                    if (result.error != null)
                    {
                        using (ErrorReport.WithContextObject(s))
                            ErrorReport.ReportError(ValidationText, ErrorSeverity.Error, ValidationKey, result.error);
                        continue;
                    }
                    foreach (var w in result.warnings) Debug.LogWarning("[lilMCR Sheer Hair] " + w, s);
                    foreach (var pair in result.outputs)
                    {
                        HairInput.Assign(pair.Key, pair.Value);
                        // The faces that went to a sub mesh of their own are not removed: a second component must not take them for it.
                        faces.Remove(pair.Key);
                    }
                    HairBuilder.RecordBuildClones(ctx.AvatarRootObject, result);
                    foreach (var o in result.created) ctx.AssetSaver.SaveAsset(o);
                }
                // The dedicated holder object goes with it when nothing else lives there; never destroy the shared lilMCR container.
                var go = s.gameObject;
                Object.DestroyImmediate(s);
                if (go != ctx.AvatarRootObject && go.name != "lilMCR" && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 1)
                    Object.DestroyImmediate(go);
            }
        }
    }

    /// <summary>
    /// Remembers the face mesh the area was selected on: Modular Avatar can remove faces from it before Sheer Hair runs. A plugin
    /// of its own, because other modules run between Modular Avatar and Sheer Hair and name Sheer Hair as a whole.
    /// </summary>
    public sealed class HairPluginFaceMemory : Plugin<HairPluginFaceMemory>
    {
        internal sealed class Faces
        {
            public readonly Dictionary<Renderer, Mesh> before = new Dictionary<Renderer, Mesh>();
        }

        public override string QualifiedName => "macaron.lilmcr-hair.face-memory";
        public override string DisplayName => "lilMCR Sheer Hair (before Modular Avatar)";

        protected override void Configure()
        {
            // Face Fix can move the vertices, Eye AO Guard adds some.
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("macaron.lilmcr-face-fix")
                .AfterPlugin("macaron.lilmcr-eye-ao-guard")
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Sheer Hair: remember the face mesh", Remember);
        }

        static void Remember(BuildContext ctx)
        {
            foreach (var s in ctx.AvatarRootObject.GetComponentsInChildren<MacaronSheerHair>(true))
            {
                var mesh = s.face ? HairBuilder.GetMesh(s.face) : null;
                if (mesh) ctx.GetState<Faces>().before[s.face] = mesh;
            }
        }
    }

    /// <summary>NDMF preview: shows the result on the scene avatar without changing it.</summary>
    internal sealed class HairPreviewFilter : IRenderFilter
    {
        internal static readonly TogglablePreviewNode Toggle =
            TogglablePreviewNode.Create(() => "lilMCR Sheer Hair", "macaron.lilmcr-hair/Preview", true);

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes() { yield return Toggle; }
        public bool IsEnabled(ComputeContext context) { return context.Observe(Toggle.IsEnabled); }
        public bool CanEnableRenderers => false;
        public bool StrictRenderGroup => false;

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            var taken = new HashSet<Renderer>();
            foreach (var s in context.GetComponentsByType<MacaronSheerHair>())
            {
                if (s == null || !context.ActiveAndEnabled(s)) continue;
                var renderers = context.Observe(s, c => HairInput.Renderers(c).ToList(), (a, b) => a.SequenceEqual(b));
                if (s.face == null || renderers.Count < 2) continue;
                if (renderers.Any(taken.Contains)) continue;
                foreach (var r in renderers) taken.Add(r);
#if LILMCR_NDMF_GROUP_EQUALITY
                groups.Add(RenderGroup.For(renderers).WithData(s, (a, b) => a == b));
#else
                groups.Add(RenderGroup.For(renderers).WithData(s));
#endif
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var s = group.GetData<MacaronSheerHair>();
            context.Observe(s, c => Snapshot(c), (a, b) => a == b);
            // Other tools (lilMCR Color Changer, Neck Seam) preview by swapping the scene renderer's materials / mesh
            // without an Undo record, which NDMF does not see. Rebuild when the sources change.
            context.Observe(HairSourceWatch.Version);
            var input = new Dictionary<Renderer, RendererState>();
            foreach (var (original, proxy) in proxyPairs)
            {
                if (original == null || proxy == null) continue;
                HairSourceWatch.Track(original);
                var mats = proxy.sharedMaterials;
                foreach (var m in mats) if (m != null) context.Observe(m);
                input[original] = new RendererState(HairBuilder.GetMesh(proxy), mats) { before = HairBuilder.GetMesh(original) };
            }
            HairBuildResult result = null;
            try { result = HairBuilder.Build(s, input); }
            catch (Exception e) { HairPreviewStatus.Set(s, e.Message); return Task.FromResult<IRenderFilterNode>(new HairPreviewNode(null)); }
            HairPreviewStatus.Set(s, result.error ?? (result.warnings.Count > 0 ? string.Join("\n", result.warnings) : null));
            return Task.FromResult<IRenderFilterNode>(new HairPreviewNode(result));
        }

        // Every serialized value that changes the result (Observe compares this string).
        static string Snapshot(MacaronSheerHair s)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(s.face ? s.face.GetInstanceID() : 0).Append('|');
            if (s.hair != null) foreach (var h in s.hair) sb.Append(h?.renderer ? h.renderer.GetInstanceID() : 0).Append(':').Append(h?.slots ?? 0).Append(',');
            sb.Append('|').Append(s.sheerBangs).Append(s.areaOcclusionOff).Append(s.hairOpacity).Append(s.angleFade).Append(s.fadeStart).Append(s.fadeEnd);
            if (s.selection != null) foreach (var sel in s.selection) if (sel?.triangles != null)
                sb.Append('#').Append(sel.subMesh).Append(':').Append(sel.triangleCount).Append(':').Append(sel.triangles.Length).Append(':').Append(Hash(sel.triangles));
            sb.Append('|').Append(s.castShadow).Append(s.receiverSlots).Append(s.shadowTint).Append(s.shadowTexture ? s.shadowTexture.GetInstanceID() : 0)
              .Append(s.shadowDirection.ToString("F4")).Append(s.shadowOffset.ToString("F5")).Append(s.shadowUseHairAlpha).Append(s.receiverContactShadowOff);
            return sb.ToString();
        }

        static int Hash(int[] a)
        {
            unchecked { int h = 17; foreach (var v in a) h = h * 31 + v; return h; }
        }
    }

    internal sealed class HairPreviewNode : IRenderFilterNode
    {
        readonly HairBuildResult result;
        public HairPreviewNode(HairBuildResult result) { this.result = result; }
        public RenderAspects WhatChanged => RenderAspects.Mesh | RenderAspects.Material;

        public Task<IRenderFilterNode> Refresh(IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context, RenderAspects updatedAspects)
        {
            return Task.FromResult<IRenderFilterNode>(null);
        }

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (result == null || original == null || proxy == null) return;
            if (result.outputs.TryGetValue(original, out var state)) HairInput.Assign(proxy, state);
        }

        public void OnFrameGroup() { }

        public void Dispose() { result?.Destroy(); }
    }

    /// <summary>
    /// Watches the meshes / materials of the scene renderers the preview was built from. A change made by script
    /// (another tool's scene preview) bumps <see cref="Version"/>, which every preview node observes.
    /// </summary>
    internal static class HairSourceWatch
    {
        internal static readonly PublishedValue<int> Version = new PublishedValue<int>(0, "lilMCR Sheer Hair sources");
        static readonly Dictionary<Renderer, int> signatures = new Dictionary<Renderer, int>();
        static bool hooked;

        public static void Track(Renderer r)
        {
            if (r == null) return;
            if (!hooked) { hooked = true; UnityEditor.EditorApplication.update += Poll; }
            signatures[r] = Signature(r);
        }

        public static void NotifyUpstreamPreviewChanged()
        {
            signatures.Clear();
            Version.Value = Version.Value + 1;
        }

        static readonly List<Material> matScratch = new List<Material>(8);
        static double nextPollTime;

        static int Signature(Renderer r)
        {
            unchecked
            {
                var mesh = HairBuilder.GetMesh(r);
                int h = mesh ? mesh.GetInstanceID() : 0;
                matScratch.Clear();
                r.GetSharedMaterials(matScratch);
                for (int i = 0; i < matScratch.Count; i++)
                {
                    var m = matScratch[i];
                    h = h * 31 + (m ? m.GetInstanceID() : 0);
                }
                matScratch.Clear();
                return h;
            }
        }

        static readonly List<Renderer> gone = new List<Renderer>();

        static void Poll()
        {
            if (signatures.Count == 0) return;
            double now = UnityEditor.EditorApplication.timeSinceStartup;
            if (now < nextPollTime) return;
            nextPollTime = now + 0.2;
            bool changed = false;
            gone.Clear();
            foreach (var pair in signatures)
            {
                if (pair.Key == null) { gone.Add(pair.Key); continue; }
                if (Signature(pair.Key) != pair.Value) { changed = true; break; }
            }
            foreach (var r in gone) signatures.Remove(r);
            if (!changed) return;
            // The rebuilt nodes register their renderers again.
            signatures.Clear();
            Version.Value = Version.Value + 1;
        }
    }
}
