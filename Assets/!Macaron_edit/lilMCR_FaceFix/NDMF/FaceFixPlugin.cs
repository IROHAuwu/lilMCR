using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: ExportsPlugin(typeof(lilMCR.FaceFix.FaceFixPlugin))]

namespace lilMCR.FaceFix
{
    public sealed class FaceFixPlugin : Plugin<FaceFixPlugin>
    {
        public override string QualifiedName => "macaron.lilmcr-face-fix";
        public override string DisplayName => "lilMCR Face Fix";

        protected override void Configure()
        {
            // Triturbo 1.0.22 purges its authoring components during Generating.
            // Keep names only. We still need the final mesh and weights after Fermata.
            InPhase(BuildPhase.Resolving)
                .Run("Remember Triturbo-managed face keys", RememberKeys);

            // Never order this entire phase after Triturbo: it can also run after MA.
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("com.fermatashop.fermata-ft.face-mesh-patch")
                .AfterPlugin("com.fermatashop.fermata-ft.native-modular")
                .BeforePlugin("macaron.lilmcr-eye-ao-guard")
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Face Fix (preset-free eyelid & mouth repair)", Apply)
                .PreviewingWith(new FaceFixPreviewFilter());
        }

        sealed class FtState
        {
            public readonly Dictionary<SkinnedMeshRenderer, HashSet<string>> keys =
                new Dictionary<SkinnedMeshRenderer, HashSet<string>>();
        }

        static void RememberKeys(BuildContext ctx)
        {
            var avatar = ctx.AvatarRootObject;
            foreach (var c in avatar.GetComponentsInChildren<MacaronFaceFix>(true))
            {
                if (!c.isActiveAndEnabled || !c.faceRenderer || c.IsPermanentBakeActive || !c.excludeTriturboManagedShapes) continue;
                var keys = ctx.GetState<FtState>().keys;
                if (!keys.ContainsKey(c.faceRenderer))
                    keys.Add(c.faceRenderer, FaceFixAnalyzer.CaptureTriturboKeys(avatar, c.faceRenderer));
            }
        }

        static void Apply(BuildContext ctx)
        {
            GameObject avatar = ctx.AvatarRootObject;
            var done = new HashSet<SkinnedMeshRenderer>();
            foreach (MacaronFaceFix c in avatar.GetComponentsInChildren<MacaronFaceFix>(true))
            {
                try
                {
                    if (c.enabled && c.gameObject.activeInHierarchy && c.faceRenderer != null && c.faceRenderer.sharedMesh != null)
                    {
                        if (!done.Add(c.faceRenderer))
                        {
                            Debug.LogWarning("[lilMCR Face Fix] " + FaceFixText.F("{0} 已經有另一個 Face Fix，這個元件不會重複套用。", c.faceRenderer.name), c);
                        }
                        else if (!c.IsPermanentBakeActive)
                        {
                            ctx.GetState<FtState>().keys.TryGetValue(c.faceRenderer, out var keys);
                            FaceFixAnalysis analysis = FaceFixAnalyzer.Analyze(avatar, c, c.faceRenderer,
                                bypassCache: true, rememberedKeys: keys);
                            FaceFixBuildResult res = FaceFixBuilder.Build(c.faceRenderer, c, analysis);
                            if (res != null && res.mesh != null)
                            {
                                ctx.AssetSaver.SaveAsset(res.mesh);
                                c.faceRenderer.sharedMesh = res.mesh;
                                if (c.applyMode == MacaronFaceFix.ApplyMode.BakeBase)
                                {
                                    for (int i = 0; i < res.weightsToZero.Count; i++)
                                        c.faceRenderer.SetBlendShapeWeight(res.weightsToZero[i], 0f);
                                }
                                else
                                {
                                    // Expressions that only reset an edit key to 0 keep the edit instead (copies of the clips).
                                    var edits = new Dictionary<string, float>(StringComparer.Ordinal);
                                    foreach (var m in analysis.modifiers)
                                        if (m.effectiveModifier && !string.IsNullOrEmpty(m.name)) edits[m.name] = m.sceneWeight;
                                    FaceFixAnimPatch.Apply(avatar, c.faceRenderer, edits, o => ctx.AssetSaver.SaveAsset(o));
                                }
                            }
                            else
                            {
                                res?.Destroy();
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError("[lilMCR Face Fix] " + e, c);
                }

                GameObject go = c.gameObject;
                Object.DestroyImmediate(c);
                if (go != avatar && go.name != "lilMCR" && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 1)
                    Object.DestroyImmediate(go);
            }
        }
    }

    internal sealed class FaceFixPreviewFilter : IRenderFilter
    {
        internal static readonly TogglablePreviewNode Toggle =
            TogglablePreviewNode.Create(() => "lilMCR Face Fix", "macaron.lilmcr-face-fix/Preview", true);

        static readonly PublishedValue<int> ToggleVersion = new PublishedValue<int>(0, "lilMCR Face Fix preview toggle");

        static FaceFixPreviewFilter()
        {
            FaceFixPreviewState.ToggleChanged += () => ToggleVersion.Value = ToggleVersion.Value + 1;
        }

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes() { yield return Toggle; }

        public bool IsEnabled(ComputeContext context) =>
            context.Observe(Toggle.IsEnabled) && context.Observe(ToggleVersion, _ => FaceFixPreviewState.PreviewEnabled);

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            // Only the component the Inspector is previewing: other avatars get no proxy and no rebuild.
            int previewId = context.Observe(ToggleVersion, _ => FaceFixPreviewState.PreviewComponentId);
            if (previewId == 0) return groups.ToImmutable();
            var taken = new HashSet<Renderer>();
            foreach (MacaronFaceFix c in context.GetComponentsByType<MacaronFaceFix>())
            {
                if (c == null || c.GetInstanceID() != previewId || !context.ActiveAndEnabled(c)) continue;
                SkinnedMeshRenderer face = context.Observe(c, x => x.faceRenderer, (a, b) => a == b);
                Mesh bakedMesh = context.Observe(c, x => x.permanentBakedMesh, (a, b) => a == b);
                Mesh faceMesh = face != null ? context.Observe(face, r => r.sharedMesh, (a, b) => a == b) : null;
                if (face == null || (bakedMesh != null && faceMesh == bakedMesh) || !taken.Add(face)) continue;
                groups.Add(RenderGroup.For(face).WithData(c, (a, b) => a == b));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var c = group.GetData<MacaronFaceFix>();
            context.Observe(c, Snapshot, (a, b) => a == b);
            context.Observe(ToggleVersion, _ => FaceFixPreviewState.Revision);
            int compId = c.GetInstanceID();

            Mesh builtMesh = null;
            List<int> weightsToZero = null;

            foreach (var (original, proxy) in proxyPairs)
            {
                var origSmr = original as SkinnedMeshRenderer;
                var proxySmr = proxy as SkinnedMeshRenderer;
                if (origSmr == null || proxySmr == null || proxySmr.sharedMesh == null) continue;

                int sc = proxySmr.sharedMesh.blendShapeCount;
                context.Observe(origSmr, r => WeightHash(r, sc), (a, b) => a == b);

                GameObject root = FaceFixInspector.FindAvatarRoot(c.gameObject);
                FaceFixAnalysis analysis = FaceFixAnalyzer.Analyze(root, c, origSmr, proxySmr.sharedMesh);
                FaceFixBuildResult res = FaceFixBuilder.Build(origSmr, c, analysis, proxySmr.sharedMesh);
                if (res != null && res.mesh != null)
                {
                    builtMesh = res.mesh;
                    weightsToZero = c.applyMode == MacaronFaceFix.ApplyMode.BakeBase ? res.weightsToZero : null;
                }
                else
                {
                    res?.Destroy();
                }
                break;
            }

            return Task.FromResult<IRenderFilterNode>(new FaceFixPreviewNode(compId, builtMesh, weightsToZero));
        }

        static int WeightHash(SkinnedMeshRenderer smr, int shapeCount)
        {
            unchecked
            {
                int h = 17;
                int n = smr.sharedMesh != null ? Mathf.Min(shapeCount, smr.sharedMesh.blendShapeCount) : 0;
                for (int i = 0; i < n; i++) h = h * 31 + Mathf.RoundToInt(smr.GetBlendShapeWeight(i) * 100f);
                return h;
            }
        }

        static string Snapshot(MacaronFaceFix c)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(c.faceRenderer ? c.faceRenderer.GetInstanceID() : 0)
              .Append('|').Append((int)c.applyMode)
              .Append('|').Append(c.fixEyes ? 1 : 0)
              .Append('|').Append(c.fixMouth ? 1 : 0)
              .Append('|').Append(c.blinkAnchorOverride ?? "")
              .Append('|').Append(c.maskSmoothRings)
              .Append('|').Append(c.eyeballPenetrationGuard ? 1 : 0)
              .Append('|').Append(c.eyeballMargin.ToString("R"))
              .Append('|').Append(c.includeLowConfidenceTargets ? 1 : 0)
              .Append('|').Append(c.excludeTriturboManagedShapes ? 1 : 0)
              .Append('|').Append(string.Join(",", c.forcedModifiers))
              .Append('|').Append(string.Join(",", c.excludedModifiers))
              .Append('|').Append(string.Join(",", c.forcedTargets))
              .Append('|').Append(string.Join(",", c.excludedTargets));
            return sb.ToString();
        }
    }

    internal sealed class FaceFixPreviewNode : IRenderFilterNode
    {
        readonly int compId;
        readonly Mesh mesh;
        readonly List<int> weightsToZero;
        string cachedShapeName = "";
        int cachedShapeIndex = -1;

        public FaceFixPreviewNode(int compId, Mesh mesh, List<int> weightsToZero)
        {
            this.compId = compId;
            this.mesh = mesh;
            this.weightsToZero = weightsToZero;
        }

        public RenderAspects WhatChanged => mesh != null ? (RenderAspects.Mesh | RenderAspects.Shapes) : RenderAspects.Shapes;

        public Task<IRenderFilterNode> Refresh(IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context, RenderAspects updatedAspects)
        {
            return Task.FromResult<IRenderFilterNode>(null);
        }

        public void OnFrame(Renderer original, Renderer proxy)
        {
            var origSmr = original as SkinnedMeshRenderer;
            var smr = proxy as SkinnedMeshRenderer;
            if (smr == null) return;

            if (mesh != null && smr.sharedMesh != mesh) smr.sharedMesh = mesh;
            Mesh activeMesh = smr.sharedMesh;
            if (activeMesh == null) return;

            if (weightsToZero != null)
            {
                for (int i = 0; i < weightsToZero.Count; i++)
                    smr.SetBlendShapeWeight(weightsToZero[i], 0f);
            }

            string activeName = FaceFixPreviewState.TargetComponentId == compId
                ? FaceFixPreviewState.TestShapeName : "";

            if (!string.Equals(cachedShapeName, activeName, StringComparison.Ordinal))
            {
                if (cachedShapeIndex >= 0 && cachedShapeIndex < activeMesh.blendShapeCount)
                {
                    float restore = (origSmr != null && origSmr.sharedMesh != null && cachedShapeIndex < origSmr.sharedMesh.blendShapeCount)
                        ? origSmr.GetBlendShapeWeight(cachedShapeIndex) : 0f;
                    smr.SetBlendShapeWeight(cachedShapeIndex, restore);
                }
                cachedShapeName = activeName;
                cachedShapeIndex = !string.IsNullOrEmpty(activeName) ? activeMesh.GetBlendShapeIndex(activeName) : -1;
            }

            if (cachedShapeIndex >= 0 && cachedShapeIndex < activeMesh.blendShapeCount)
                smr.SetBlendShapeWeight(cachedShapeIndex, FaceFixPreviewState.TestWeight);
        }

        public void OnFrameGroup() { }

        public void Dispose()
        {
            if (mesh != null) Object.DestroyImmediate(mesh);
        }
    }
}
