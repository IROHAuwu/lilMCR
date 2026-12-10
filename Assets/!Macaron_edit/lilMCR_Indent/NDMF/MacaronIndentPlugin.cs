#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using liltoon_MCR;
using nadena.dev.ndmf;
using nadena.dev.ndmf.localization;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Contact.Components;

[assembly: ExportsPlugin(typeof(liltoon_MCR.Indent.MacaronIndentPlugin))]

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// NDMF build plugin for lilMCR Contact Indent.
    /// Runs after Avatar Optimizer (so merged SMRs are finalized) and before Param Compressor
    /// (so final synced parameter counts include any installed menu parameters). A Transforming pass records the manual
    /// targets before AAO, so targets merged away by AAO are followed to the merged mesh (or reported) instead of dropped.
    /// </summary>
    public sealed class MacaronIndentPlugin : Plugin<MacaronIndentPlugin>
    {
        public override string QualifiedName => "liltoon_MCR.indent";
        public override string DisplayName => "lilMCR Contact Indent";

        // Manual targets recorded before Avatar Optimizer runs. AAO rewrites component references to a merged renderer
        // (Merge Skinned Mesh), so targetRenderers normally follows a merge by itself; the snapshot only detects a target
        // that disappeared without any successor, which is reported instead of being dropped silently.
        private sealed class TargetSnapshot
        {
            public string Name;
            public Renderer Renderer;
        }

        private sealed class SnapshotState
        {
            public readonly Dictionary<MacaronIndent, List<TargetSnapshot>> Targets = new Dictionary<MacaronIndent, List<TargetSnapshot>>();
        }

        // NDMF treats a lookup that returns the key itself as missing, so the reports use ASCII keys mapped to the
        // Traditional Chinese row of the IT table (whose columns give the four languages).
        private const string KeyRemapped = "liltoon_MCR.indent.target-remapped";
        private const string KeyLost = "liltoon_MCR.indent.target-lost";

        private static readonly Localizer ReportLocalizer = new Localizer("en-us", () => new List<(string, Func<string, string>)>
        {
            ("zh-hant", key => ReportText(key, 0)),
            ("en-us", key => ReportText(key, 1)),
            ("ja-jp", key => ReportText(key, 2)),
            ("ko-kr", key => ReportText(key, 3)),
        });

        private static string ReportText(string key, int column)
        {
            if (key == KeyRemapped) return IT.ForColumn(MsgRemapped, column);
            if (key == KeyLost) return IT.ForColumn(MsgLost, column);
            return null;
        }

        private const string MsgRemapped = "lilMCR Skin Press：目標網格「{0}」在建置時已被合併或移除（例如 AAO Merge Skinned Mesh），已自動改套用到合併後的「{1}」。";
        private const string MsgLost = "lilMCR Skin Press：目標網格「{0}」在建置時已被合併或移除，且沒有可接續的合併後網格，這部分不會產生凹陷。請把合併後的輸出網格加入 Skin Press 目標，或不要合併此網格。";

        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("macaron.lilmcr-hair")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Contact Indent: snapshot target meshes", Snapshot);

            InPhase(BuildPhase.Optimizing)
                .AfterPlugin("com.anatawa12.avatar-optimizer")
                .BeforePlugin("liltoon_MCR.param-compressor")
                .Run("lilMCR Contact Indent (UV6 smooth normals & Contact Receivers)", Apply);
        }

        private static void Snapshot(BuildContext ctx)
        {
            MacaronIndent[] components = ctx.AvatarRootObject.GetComponentsInChildren<MacaronIndent>(true);
            if (components == null || components.Length == 0) return;

            SnapshotState state = ctx.GetState<SnapshotState>();
            HashSet<Material> animatedIndentMats = null;
            for (int c = 0; c < components.Length; c++)
            {
                MacaronIndent comp = components[c];
                if (comp == null || !comp.enabled || !comp.gameObject.activeInHierarchy) continue;
                if (comp.autoDetectRenderers || comp.targetRenderers == null) continue;
                if (animatedIndentMats == null) animatedIndentMats = MacaronCore.CollectAnimatedIndentMaterials(ctx.AvatarRootObject);

                var list = new List<TargetSnapshot>();
                for (int i = 0; i < comp.targetRenderers.Count; i++)
                {
                    Renderer r = comp.targetRenderers[i];
                    if (!IsValidTargetRenderer(r, ctx.AvatarRootTransform)) continue;
                    if (!HasIndentEnabledMaterial(r, animatedIndentMats)) continue;
                    list.Add(new TargetSnapshot { Name = r.name, Renderer = r });
                }
                if (list.Count > 0) state.Targets[comp] = list;
            }
        }

        private static void Apply(BuildContext ctx)
        {
            MacaronIndent[] components = ctx.AvatarRootObject.GetComponentsInChildren<MacaronIndent>(true);
            if (components == null || components.Length == 0) return;

            Animator avatarAnimator = ctx.AvatarRootObject.GetComponent<Animator>();
            if (avatarAnimator == null)
                avatarAnimator = ctx.AvatarRootObject.GetComponentInChildren<Animator>(true);

            HashSet<Material> animatedIndentMats = MacaronCore.CollectAnimatedIndentMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedDepthMats = MacaronCore.CollectAnimatedDepthMaterials(ctx.AvatarRootObject);
            SnapshotState snapshots = ctx.GetState<SnapshotState>();
            var clonedMaterials = new Dictionary<Material, Material>();
            var bakedRenderers = new HashSet<Renderer>();

            for (int c = 0; c < components.Length; c++)
            {
                MacaronIndent comp = components[c];
                if (comp == null) continue;

                GameObject go = comp.gameObject;
                if (comp.enabled && go.activeInHierarchy)
                {
                    List<Renderer> targets = ResolveSurvivingRenderers(
                        ctx.AvatarRootObject,
                        comp,
                        animatedIndentMats);
                    ReportMergedTargets(ctx.AvatarRootObject, comp, snapshots, targets);

                    if (comp.syncShaderKeywords && targets.Count > 0)
                    {
                        SyncTargetKeywords(
                            ctx,
                            targets,
                            animatedIndentMats,
                            animatedDepthMats,
                            clonedMaterials);
                    }

                    if (comp.bakeSmoothNormals && targets.Count > 0)
                    {
                        BakeRenderersUV6(ctx, targets, avatarAnimator, bakedRenderers, clonedMaterials);
                    }

                    if (targets.Count > 0)
                    {
                        CreateContactReceivers(ctx, comp, go, targets);
                    }
                }

                // Remove IEditorOnly MacaronIndent component; keep the holder GameObject alive for VRCContactReceiver and MA components.
                UnityEngine.Object.DestroyImmediate(comp);
            }
        }

        private static List<Renderer> ResolveSurvivingRenderers(
            GameObject avatarRoot,
            MacaronIndent comp,
            HashSet<Material> animatedIndentMats)
        {
            var result = new List<Renderer>();
            var seen = new HashSet<Renderer>();

            if (comp.autoDetectRenderers)
            {
                List<Renderer> all = MacaronCore.AvatarRenderers(avatarRoot);
                for (int i = 0; i < all.Count; i++)
                {
                    Renderer r = all[i];
                    if (!IsValidTargetRenderer(r, avatarRoot.transform) || !seen.Add(r)) continue;
                    if (HasIndentEnabledMaterial(r, animatedIndentMats)) result.Add(r);
                }
                return result;
            }

            if (comp.targetRenderers != null)
            {
                for (int i = 0; i < comp.targetRenderers.Count; i++)
                {
                    Renderer r = comp.targetRenderers[i];
                    if (!IsValidTargetRenderer(r, avatarRoot.transform) || !seen.Add(r)) continue;
                    if (HasIndentEnabledMaterial(r, animatedIndentMats)) result.Add(r);
                }
            }
            return result;
        }

        /// <summary>
        /// For every manual target that existed before AAO but is gone now: when AAO rewrote the reference to the merged
        /// renderer (a target that was not a target before), reports where it went; otherwise warns that it was lost.
        /// </summary>
        private static void ReportMergedTargets(
            GameObject avatarRoot,
            MacaronIndent comp,
            SnapshotState snapshots,
            List<Renderer> targets)
        {
            if (snapshots == null || !snapshots.Targets.TryGetValue(comp, out List<TargetSnapshot> list)) return;

            var before = new HashSet<Renderer>();
            for (int i = 0; i < list.Count; i++)
                if (list[i].Renderer != null) before.Add(list[i].Renderer);
            var successors = new List<string>();
            for (int t = 0; t < targets.Count; t++)
                if (targets[t] != null && !before.Contains(targets[t])) successors.Add(targets[t].name);

            for (int i = 0; i < list.Count; i++)
            {
                TargetSnapshot snap = list[i];
                if (IsValidTargetRenderer(snap.Renderer, avatarRoot.transform)) continue;   // still there

                if (successors.Count > 0)
                {
                    string joined = string.Join(", ", successors);
                    ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.Information, KeyRemapped, snap.Name, joined);
                    Debug.Log("[lilMCR Skin Press] " + IT.F(MsgRemapped, snap.Name, joined));
                }
                else
                {
                    ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyLost, snap.Name);
                    Debug.LogWarning("[lilMCR Skin Press] " + IT.F(MsgLost, snap.Name));
                }
            }
        }

        private static bool IsValidTargetRenderer(Renderer r, Transform avatarRoot)
        {
            if (r == null || !r.transform.IsChildOf(avatarRoot)) return false;
            return GetMesh(r) != null;
        }

        private static Mesh GetMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer)
            {
                var mf = r.GetComponent<MeshFilter>();
                return mf != null ? mf.sharedMesh : null;
            }
            return null;
        }

        private static void AssignMesh(Renderer r, Mesh mesh)
        {
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
            else if (r is MeshRenderer)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = mesh;
            }
        }

        private static bool HasIndentEnabledMaterial(Renderer r, HashSet<Material> animatedIndentMats)
        {
            Material[] mats = r.sharedMaterials;
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (IsIndentMaterial(mats[i], animatedIndentMats)) return true;
            }
            return false;
        }

        private static bool IsIndentMaterial(Material m, HashSet<Material> animatedIndentMats)
        {
            if (m == null || !MacaronCore.IsMacaronMaterial(m)) return false;
            bool activeAtRest = m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f;
            return activeAtRest || m.IsKeywordEnabled(MacaronCore.KeywordIndent)
                || (animatedIndentMats != null && animatedIndentMats.Contains(m));
        }

        private static void SyncTargetKeywords(
            BuildContext ctx,
            List<Renderer> targets,
            HashSet<Material> animatedIndentMats,
            HashSet<Material> animatedDepthMats,
            Dictionary<Material, Material> clonedMaterials)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer r = targets[i];
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool replacedAny = false;
                for (int slot = 0; slot < mats.Length; slot++)
                {
                    Material src = mats[slot];
                    if (src == null || !MacaronCore.IsMacaronMaterial(src)) continue;

                    bool allowIndent = (src.HasProperty("_MCR_IndentEnable") && src.GetFloat("_MCR_IndentEnable") > 0.5f)
                        || animatedIndentMats.Contains(src);
                    bool allowDepth = animatedDepthMats.Contains(src);
                    if (!NeedsKeywordSync(src, allowIndent, allowDepth)) continue;

                    Material targetMat;
                    if (EditorUtility.IsPersistent(src))
                    {
                        if (!clonedMaterials.TryGetValue(src, out targetMat))
                        {
                            targetMat = UnityEngine.Object.Instantiate(src);
                            targetMat.name = src.name + "_MCR_Indent";
                            ctx.AssetSaver.SaveAsset(targetMat);
                            clonedMaterials[src] = targetMat;
                        }
                        mats[slot] = targetMat;
                        replacedAny = true;
                    }
                    else
                    {
                        targetMat = src;
                    }

                    // Same wantIndent as NeedsKeywordSync: an animated _MCR_IndentEnable keeps the dedicated mask in _MCR_MASKS_ON.
                    MacaronCore.SyncShaderKeywordsForBuild(targetMat, allowDepth, allowIndent);
                    if (allowIndent) targetMat.EnableKeyword(MacaronCore.KeywordIndent);
                    else targetMat.DisableKeyword(MacaronCore.KeywordIndent);
                }

                if (replacedAny) r.sharedMaterials = mats;
            }
        }

        private static bool NeedsKeywordSync(Material m, bool wantIndent, bool allowDepth)
        {
            if (m.IsKeywordEnabled(MacaronCore.KeywordIndent) != wantIndent) return true;

            bool wantSkin = m.HasProperty("_MCR_SkinEnable") && m.GetFloat("_MCR_SkinEnable") > 0.5f;
            if (m.IsKeywordEnabled(MacaronCore.KeywordSkin) != wantSkin) return true;

            bool wantMasks = false;
            string[] maskProps = MacaronCore.MaskTextureProps;
            for (int i = 0; i < maskProps.Length; i++)
            {
                string prop = maskProps[i];
                if (!wantIndent && prop == "_MCR_IndentMask") continue;
                if (m.HasProperty(prop) && m.GetTexture(prop) != null)
                {
                    wantMasks = true;
                    break;
                }
            }
            if (m.IsKeywordEnabled(MacaronCore.KeywordMasks) != wantMasks) return true;

            bool wantNoDepth = !allowDepth && !MacaronCore.UsesDepthFeatures(m);
            return m.IsKeywordEnabled(MacaronCore.KeywordNoDepthFx) != wantNoDepth;
        }

        private static void BakeRenderersUV6(
            BuildContext ctx,
            List<Renderer> targets,
            Animator avatarAnimator,
            HashSet<Renderer> bakedRenderers,
            Dictionary<Material, Material> clonedMaterials)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer r = targets[i];
                if (r == null || !bakedRenderers.Add(r)) continue;

                Mesh src = GetMesh(r);
                if (src == null) continue;

                Mesh baked = SmoothNormalBaker.BakeSmoothNormalsAndHandMask(
                    src,
                    r as SkinnedMeshRenderer,
                    avatarAnimator,
                    true);
                if (baked == null) continue;

                ctx.AssetSaver.SaveAsset(baked);
                AssignMesh(r, baked);
                MarkMaterialsUV6Ready(ctx, r, clonedMaterials);
            }
        }

        private static void MarkMaterialsUV6Ready(
            BuildContext ctx,
            Renderer r,
            Dictionary<Material, Material> clonedMaterials)
        {
            Material[] mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0) return;

            bool replacedAny = false;
            for (int slot = 0; slot < mats.Length; slot++)
            {
                Material src = mats[slot];
                if (src == null || !MacaronCore.IsMacaronMaterial(src)) continue;
                if (!src.HasProperty("_MCR_IndentUV6Ready")) continue;

                Material targetMat;
                if (EditorUtility.IsPersistent(src))
                {
                    if (!clonedMaterials.TryGetValue(src, out targetMat))
                    {
                        targetMat = UnityEngine.Object.Instantiate(src);
                        targetMat.name = src.name + "_MCR_Indent";
                        ctx.AssetSaver.SaveAsset(targetMat);
                        clonedMaterials[src] = targetMat;
                    }
                    mats[slot] = targetMat;
                    replacedAny = true;
                }
                else
                {
                    targetMat = src;
                }

                targetMat.SetFloat("_MCR_IndentUV6Ready", 1f);
            }

            if (replacedAny) r.sharedMaterials = mats;
        }

        private static void CreateContactReceivers(
            BuildContext ctx,
            MacaronIndent comp,
            GameObject holderGo,
            List<Renderer> targets)
        {
            const int maxPerReceiver = ContactReceiver.SHADER_MAX_UPDATED_RENDERERS; // 4
            Transform rootTransform = ctx.AvatarRootTransform;
            Transform holderTf = holderGo.transform;
            Vector3 holderLossy = holderTf.lossyScale;
            float maxHolderScale = Mathf.Max(
                Mathf.Abs(holderLossy.x),
                Mathf.Max(Mathf.Abs(holderLossy.y), Mathf.Abs(holderLossy.z)));
            if (maxHolderScale < 1e-4f) maxHolderScale = 1f;

            List<string> collisionTags = comp.BuildCollisionTags();

            for (int start = 0; start < targets.Count; start += maxPerReceiver)
            {
                int count = Math.Min(maxPerReceiver, targets.Count - start);
                var chunk = new Renderer[count];
                Bounds bounds = default;
                bool hasBounds = false;

                for (int i = 0; i < count; i++)
                {
                    Renderer r = targets[start + i];
                    chunk[i] = r;
                    if (!hasBounds)
                    {
                        bounds = r.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(r.bounds);
                    }
                }

                Vector3 worldCenter = hasBounds ? bounds.center : rootTransform.position + Vector3.up;
                float worldRadius = hasBounds ? bounds.extents.magnitude + 0.15f : 1.0f;

                var rx = holderGo.AddComponent<VRCContactReceiver>();
                rx.parameter = string.Empty; // Must never be null (AAO/validators expect non-null).
                rx.separateShaderParameter = MacaronIndent.ParameterBase;
                rx.writeToMaterials = true;
                rx.writeToMaterialsContactTags = true;
                rx.receiverType = ContactReceiver.ReceiverType.Constant;
                rx.allowSelf = comp.allowSelf;
                rx.allowOthers = comp.allowOthers;
                rx.localOnly = comp.localOnly;
                rx.rootTransform = rootTransform;
                rx.shapeType = ContactBase.ShapeType.Sphere;
                rx.position = holderTf.InverseTransformPoint(worldCenter);
                rx.radius = Mathf.Clamp(worldRadius / maxHolderScale, 0.5f, 3.0f);
                rx.collisionTags = new List<string>(collisionTags);
                rx.shaderTargetRenderers = chunk;
            }
        }
    }
}
#endif
