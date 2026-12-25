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
            public readonly Dictionary<SkinnedMeshRenderer, HashSet<AnimationClip>> resetClips =
                new Dictionary<SkinnedMeshRenderer, HashSet<AnimationClip>>();
            public readonly Dictionary<SkinnedMeshRenderer, HashSet<RuntimeAnimatorController>> skipControllers =
                new Dictionary<SkinnedMeshRenderer, HashSet<RuntimeAnimatorController>>();
        }

        static bool IsTriturbo(Type type) =>
            type != null && (type.Name == "EyeTrackingSettingsComponent"
            || type.Name == "MouthTrackingSettingsComponent"
            || (type.Namespace ?? "").StartsWith("Triturbo.FaceTrackingFramework", StringComparison.Ordinal));

        static HashSet<Transform> CollectTriturboRoots(GameObject avatar)
        {
            var roots = new HashSet<Transform>();
            foreach (var comp in avatar.GetComponentsInChildren<Component>(true))
            {
                if (comp != null && IsTriturbo(comp.GetType()))
                    roots.Add(comp.transform);
            }
            return roots;
        }

        static HashSet<RuntimeAnimatorController> CollectTriturboMergeControllers(
            Transform avatarRoot,
            HashSet<Transform> triturboRoots,
            Component[] merges,
            HashSet<AnimationClip> resetClips)
        {
            if (merges == null || merges.Length == 0) return null;
            HashSet<RuntimeAnimatorController> skip = null;
            for (int i = 0; i < merges.Length; i++)
            {
                var m = merges[i];
                if (m == null) continue;
                var rc = FaceFixAnimPatch.ReadMergeAnimatorController(m);
                if (rc == null) continue;

                bool hit = false;
                if (triturboRoots != null && triturboRoots.Count > 0)
                {
                    for (Transform t = m.transform; t != null; t = t.parent)
                    {
                        if (triturboRoots.Contains(t)) { hit = true; break; }
                        if (t == avatarRoot) break;
                    }
                }
                if (!hit && resetClips != null && resetClips.Count > 0)
                {
                    foreach (var clip in FaceFixAnimPatch.CollectControllerClips(rc))
                    {
                        if (clip != null && resetClips.Contains(clip)) { hit = true; break; }
                    }
                }
                if (hit)
                {
                    if (skip == null) skip = new HashSet<RuntimeAnimatorController>();
                    skip.Add(rc);
                }
            }
            return skip;
        }

        static void RememberKeys(BuildContext ctx)
        {
            var avatar = ctx.AvatarRootObject;
            var state = ctx.GetState<FtState>();
            HashSet<Transform> triturboRoots = null;
            Component[] merges = null;

            foreach (var c in avatar.GetComponentsInChildren<MacaronFaceFix>(true))
            {
                if (!c.enabled || !c.gameObject.activeInHierarchy || c.faceRenderer == null || !c.faceRenderer.transform.IsChildOf(avatar.transform)) continue;
                if (state.keys.ContainsKey(c.faceRenderer)) continue;

                FaceFixAnalyzer.CaptureTriturboState(avatar, c.faceRenderer, out var keys, out var resetClips);
                state.keys.Add(c.faceRenderer, keys);
                state.resetClips.Add(c.faceRenderer, resetClips);
                // Do not skip clips by name alone: ordinary expression clips sharing a name with a
                // Triturbo reset clip must still be patched (MS-18). Exact clip references (resetClips)
                // and Triturbo MergeAnimator controllers (skipControllers) already guard Triturbo assets.

                HashSet<RuntimeAnimatorController> skipControllers = null;
                if (keys != null || (resetClips != null && resetClips.Count > 0))
                {
                    if (triturboRoots == null) triturboRoots = CollectTriturboRoots(avatar);
                    if (merges == null) merges = FaceFixAnimPatch.GetMergeAnimators(avatar);
                    skipControllers = CollectTriturboMergeControllers(avatar.transform, triturboRoots, merges, resetClips);
                }
                state.skipControllers[c.faceRenderer] = skipControllers;
            }
        }

        static Dictionary<string, float> CollectPatchEdits(FaceFixAnalysis analysis, bool triturboNonFtOnlyOnly)
        {
            var edits = new Dictionary<string, float>(StringComparer.Ordinal);
            if (analysis == null) return edits;
            for (int i = 0; i < analysis.modifiers.Count; i++)
            {
                var m = analysis.modifiers[i];
                if (!m.effectiveModifier || string.IsNullOrEmpty(m.name)) continue;
                if (triturboNonFtOnlyOnly && !m.triturboNonFtOnly) continue;
                edits[m.name] = m.sceneWeight;
            }
            return edits;
        }

        /// <summary>The clips of an avatar whose mesh asset already holds the repair.</summary>
        static void PatchPermanentBake(GameObject avatar, MacaronFaceFix c, HashSet<string> rememberedKeys, HashSet<AnimationClip> resetClips,
            HashSet<RuntimeAnimatorController> skipControllers, Action<Object> save)
        {
            // Saved weights exist only when the edit was baked into the base; the mode may have been changed since then.
            var baked = new Dictionary<string, float>(StringComparer.Ordinal);
            if (c.originalBakedWeights != null)
                foreach (var saved in c.originalBakedWeights)
                    if (!string.IsNullOrEmpty(saved.name)) baked[saved.name] = saved.weight;
            bool baseBake = baked.Count > 0 && c.applyMode == MacaronFaceFix.ApplyMode.BakeBase;

            Dictionary<string, float> edits = null;
            if (!baseBake || (rememberedKeys != null && rememberedKeys.Count > 0))
            {
                Mesh analyzeMesh = c.originalMeshBackup != null ? c.originalMeshBackup : c.faceRenderer.sharedMesh;
                FaceFixAnalysis analysis = FaceFixAnalyzer.Analyze(avatar, c, c.faceRenderer,
                    meshOverride: analyzeMesh, bypassCache: true,
                    rememberedKeys: rememberedKeys, rememberedResetClips: resetClips);
                edits = CollectPatchEdits(analysis, triturboNonFtOnlyOnly: baseBake);
                resetClips = analysis.cache.triturboResetClips;
            }
            FaceFixAnimPatch.ApplyWithBaked(avatar, c.faceRenderer, edits, baked, save, resetClips, null, skipControllers);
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
                        // A component copied to another avatar still points at the face of the first one, which is no build copy.
                        if (!c.faceRenderer.transform.IsChildOf(avatar.transform))
                        {
                            Debug.LogWarning("[lilMCR Face Fix] " + FaceFixText.T("這個臉部 Renderer 屬於別的角色，請改選這個角色自己的臉部。"), c);
                        }
                        else if (!done.Add(c.faceRenderer))
                        {
                            Debug.LogWarning("[lilMCR Face Fix] " + FaceFixText.F("{0} 已經有另一個 Face Fix，這個元件不會重複套用。", c.faceRenderer.name), c);
                        }
                        else
                        {
                            var state = ctx.GetState<FtState>();
                            state.keys.TryGetValue(c.faceRenderer, out var keys);
                            state.resetClips.TryGetValue(c.faceRenderer, out var resetClips);
                            state.skipControllers.TryGetValue(c.faceRenderer, out var skipControllers);
                            HashSet<string> rememberedKeys = c.excludeTriturboManagedShapes ? keys : null;

                            if (!c.IsPermanentBakeActive)
                            {
                                FaceFixAnalysis analysis = FaceFixAnalyzer.Analyze(avatar, c, c.faceRenderer,
                                    bypassCache: true, rememberedKeys: rememberedKeys, rememberedResetClips: resetClips);
                                FaceFixBuildResult res = FaceFixBuilder.Build(c.faceRenderer, c, analysis);
                                if (res != null && res.mesh != null)
                                {
                                    Mesh prevFaceMesh = c.faceRenderer.sharedMesh;
                                    ctx.AssetSaver.SaveAsset(res.mesh);
                                    if (prevFaceMesh != null && prevFaceMesh != res.mesh)
                                        ObjectRegistry.RegisterReplacedObject(prevFaceMesh, res.mesh);
                                    c.faceRenderer.sharedMesh = res.mesh;
                                    bool bakeBase = c.applyMode == MacaronFaceFix.ApplyMode.BakeBase;
                                    var baked = new Dictionary<string, float>(StringComparer.Ordinal);
                                    if (bakeBase)
                                    {
                                        for (int i = 0; i < res.weightsToZero.Count; i++)
                                        {
                                            int shape = res.weightsToZero[i];
                                            baked[res.mesh.GetBlendShapeName(shape)] = c.faceRenderer.GetBlendShapeWeight(shape);
                                            c.faceRenderer.SetBlendShapeWeight(shape, 0f);
                                        }
                                    }
                                    // Expressions that only reset an edit key to 0 keep the edit instead (copies of the clips).
                                    // In BakeBase mode, only unbaked triturboNonFtOnly modifiers still need clip patching.
                                    var edits = CollectPatchEdits(analysis, triturboNonFtOnlyOnly: bakeBase);
                                    FaceFixAnimPatch.ApplyWithBaked(avatar, c.faceRenderer, edits, baked, o => ctx.AssetSaver.SaveAsset(o),
                                        analysis.cache.triturboResetClips, null, skipControllers);
                                }
                                else
                                {
                                    res?.Destroy();
                                }
                            }
                            else PatchPermanentBake(avatar, c, rememberedKeys, resetClips, skipControllers, o => ctx.AssetSaver.SaveAsset(o));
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

        internal static readonly PublishedValue<int> ToggleVersion = new PublishedValue<int>(0, "lilMCR Face Fix preview toggle");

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
#if LILMCR_NDMF_GROUP_EQUALITY
                groups.Add(RenderGroup.For(face).WithData(c, (a, b) => a == b));
#else
                groups.Add(RenderGroup.For(face).WithData(c));
#endif
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var c = group.GetData<MacaronFaceFix>();
            string snapshot = Snapshot(c);
            int revision = FaceFixPreviewState.Revision;
            context.Observe(c, Snapshot, (a, b) => a == b);
            context.Observe(ToggleVersion, _ => FaceFixPreviewState.Revision);
            int compId = c.GetInstanceID();

            SkinnedMeshRenderer trackedOrigSmr = null;
            Mesh origBaseMesh = null;
            int observedShapeCount = 0;
            int weightHash = 0;
            Mesh builtMesh = null;
            List<int> weightsToZero = null;

            foreach (var (original, proxy) in proxyPairs)
            {
                var origSmr = original as SkinnedMeshRenderer;
                var proxySmr = proxy as SkinnedMeshRenderer;
                if (origSmr == null || proxySmr == null || proxySmr.sharedMesh == null) continue;

                Mesh sourceMesh = proxySmr.sharedMesh;
                if (sourceMesh.name.EndsWith("_MCR_BodyStudioPreview", StringComparison.Ordinal) && origSmr.sharedMesh != null)
                {
                    sourceMesh = origSmr.sharedMesh;
                    proxySmr.sharedMesh = sourceMesh;
                }

                int sc = sourceMesh.blendShapeCount;
                weightHash = WeightHash(origSmr, sc);
                context.Observe(origSmr, r => WeightHash(r, sc), (a, b) => a == b);

                trackedOrigSmr = origSmr;
                origBaseMesh = origSmr.sharedMesh;
                observedShapeCount = sc;

                GameObject root = FaceFixInspector.FindAvatarRoot(c.gameObject);
                FaceFixAnalysis analysis = FaceFixAnalyzer.Analyze(root, c, origSmr, sourceMesh);
                FaceFixBuildResult res = FaceFixBuilder.Build(origSmr, c, analysis, sourceMesh);
                if (res != null && res.mesh != null)
                {
                    builtMesh = res.mesh;
                    weightsToZero = c.applyMode == MacaronFaceFix.ApplyMode.BakeBase ? res.weightsToZero : null;
                    proxySmr.sharedMesh = builtMesh;
                    if (weightsToZero != null)
                    {
                        for (int i = 0; i < weightsToZero.Count; i++)
                            proxySmr.SetBlendShapeWeight(weightsToZero[i], 0f);
                    }
                }
                else
                {
                    res?.Destroy();
                }
                break;
            }

            return Task.FromResult<IRenderFilterNode>(new FaceFixPreviewNode(
                compId, c, trackedOrigSmr, origBaseMesh, observedShapeCount,
                snapshot, revision, weightHash, builtMesh, weightsToZero));
        }

        internal static int WeightHash(SkinnedMeshRenderer smr, int shapeCount)
        {
            unchecked
            {
                int h = 17;
                int n = smr.sharedMesh != null ? Mathf.Min(shapeCount, smr.sharedMesh.blendShapeCount) : 0;
                for (int i = 0; i < n; i++) h = h * 31 + Mathf.RoundToInt(smr.GetBlendShapeWeight(i) * 100f);
                return h;
            }
        }

        internal static string Snapshot(MacaronFaceFix c)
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
        readonly MacaronFaceFix comp;
        readonly SkinnedMeshRenderer origSmr;
        readonly Mesh origBaseMesh;
        readonly int observedShapeCount;
        readonly string snapshot;
        readonly int revision;
        readonly int weightHash;
        Mesh mesh;
        readonly List<int> weightsToZero;
        string cachedShapeName = "";
        int cachedShapeIndex = -1;

        public FaceFixPreviewNode(
            int compId,
            MacaronFaceFix comp,
            SkinnedMeshRenderer origSmr,
            Mesh origBaseMesh,
            int observedShapeCount,
            string snapshot,
            int revision,
            int weightHash,
            Mesh mesh,
            List<int> weightsToZero)
        {
            this.compId = compId;
            this.comp = comp;
            this.origSmr = origSmr;
            this.origBaseMesh = origBaseMesh;
            this.observedShapeCount = observedShapeCount;
            this.snapshot = snapshot;
            this.revision = revision;
            this.weightHash = weightHash;
            this.mesh = mesh;
            this.weightsToZero = weightsToZero;
        }

        public RenderAspects WhatChanged => mesh != null ? (RenderAspects.Mesh | RenderAspects.Shapes) : RenderAspects.Shapes;

        public Task<IRenderFilterNode> Refresh(IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context, RenderAspects updatedAspects)
        {
            if ((updatedAspects & (RenderAspects.Mesh | RenderAspects.Shapes)) != 0)
                return Task.FromResult<IRenderFilterNode>(null);

            if (comp == null || origSmr == null || origSmr.sharedMesh == null || origSmr.sharedMesh != origBaseMesh)
                return Task.FromResult<IRenderFilterNode>(null);

            // OnFrame receives the latest proxy directly, so verify the matching pair still exists.
            bool foundPair = false;
            if (proxyPairs != null)
            {
                foreach (var (original, proxy) in proxyPairs)
                {
                    if (original == origSmr && proxy is SkinnedMeshRenderer)
                    {
                        foundPair = true;
                        break;
                    }
                }
            }
            if (!foundPair)
                return Task.FromResult<IRenderFilterNode>(null);

            // Guard against Refresh triggered by our own ComputeContext invalidations (updatedAspects == 0).
            if (!string.Equals(FaceFixPreviewFilter.Snapshot(comp), snapshot, StringComparison.Ordinal)
                || FaceFixPreviewState.Revision != revision
                || FaceFixPreviewFilter.WeightHash(origSmr, observedShapeCount) != weightHash)
                return Task.FromResult<IRenderFilterNode>(null);

            if (context != null)
            {
                context.Observe(comp, FaceFixPreviewFilter.Snapshot, (a, b) => a == b);
                context.Observe(FaceFixPreviewFilter.ToggleVersion, _ => FaceFixPreviewState.Revision);
                context.Observe(origSmr, r => FaceFixPreviewFilter.WeightHash(r, observedShapeCount), (a, b) => a == b);
            }

            return Task.FromResult<IRenderFilterNode>(this);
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
            if (mesh != null)
            {
                Object.DestroyImmediate(mesh);
                mesh = null;
            }
        }
    }
}
