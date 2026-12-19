#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using nadena.dev.ndmf.preview;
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
            public int Index;
            public string Name;
            public Renderer Renderer;
            public Renderer PlannedMergeTarget;
        }

        private sealed class SnapshotState
        {
            public readonly Dictionary<MacaronIndent, List<TargetSnapshot>> Targets = new Dictionary<MacaronIndent, List<TargetSnapshot>>();
        }

        // NDMF treats a lookup that returns the key itself as missing, so the reports use ASCII keys mapped to the
        // Traditional Chinese row of the IT table (whose columns give the four languages).
        private const string KeyRemapped = "liltoon_MCR.indent.target-remapped";
        private const string KeyLost = "liltoon_MCR.indent.target-lost";
        private const string KeyMissingReceiver = "liltoon_MCR.indent.receiver-missing";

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
            if (key == KeyMissingReceiver)
            {
                switch (column)
                {
                    case 0: return "lilMCR Skin Press：角色「{0}」的下列材質已啟用，但找不到對應的接觸接收器；建置後不會有凹陷。\n{1}";
                    case 2: return "lilMCR Skin Press：アバター「{0}」の以下のマテリアルに接触レシーバーがありません。ビルド後はへこみません。\n{1}";
                    case 3: return "lilMCR Skin Press: 아바타 '{0}'의 다음 머티리얼에 접촉 리시버가 없어 빌드 후 눌림 효과가 적용되지 않습니다.\n{1}";
                    default: return "lilMCR Skin Press: Avatar '{0}' has enabled materials without a matching contact receiver. They will not indent after building.\n{1}";
                }
            }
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
                .Run("lilMCR Contact Indent: apply scoped material slots", ApplyMaterialSlots)
                .PreviewingWith(new MacaronIndentPreviewFilter())
                .Then.Run("lilMCR Contact Indent: snapshot target meshes", Snapshot);

            InPhase(BuildPhase.Optimizing)
                .AfterPlugin("com.anatawa12.avatar-optimizer")
                .BeforePlugin("liltoon_MCR.param-compressor")
                .Run("lilMCR Contact Indent (UV6 smooth normals & Contact Receivers)", Apply)
                .Then.Run("lilMCR Skin Press: check contact coverage", WarnMissingReceivers);
        }


        private static bool ContainsAnimated(HashSet<Material> animated, Material baseMat, Material entrySource, Material origin)
        {
            if (animated == null || animated.Count == 0) return false;
            return (baseMat != null && animated.Contains(baseMat))
                || (entrySource != null && animated.Contains(entrySource))
                || (origin != null && animated.Contains(origin));
        }

        private static void ApplyMaterialSlots(BuildContext ctx)
        {
            var used = new HashSet<(Renderer, int)>();
            HashSet<Material> animatedDepth = null;
            HashSet<Material> animatedOcc = null;
            HashSet<Material> animatedSkin = null;
            foreach(var comp in ctx.AvatarRootObject.GetComponentsInChildren<MacaronIndent>(true))
            {
                if(!comp.enabled || !comp.gameObject.activeInHierarchy || comp.materialSlots == null) continue;
                foreach(var entry in comp.materialSlots)
                {
                    if(entry == null || !IsValidTargetRenderer(entry.renderer, ctx.AvatarRootTransform) ||
                        entry.source == null || entry.slot < 0 || !entry.source.HasProperty("_MCR_IndentEnable")) continue;
                    var r = entry.renderer;
                    var slots = r.sharedMaterials;
                    if(slots == null || entry.slot >= slots.Length) continue;
                    var current = slots[entry.slot];
                    bool preview = current != null && (current.hideFlags & HideFlags.DontSaveInEditor) != 0 &&
                        current.name == entry.source.name + MacaronIndent.PreviewMaterialSuffix;
                    bool matched = preview || current == entry.source ||
                        MacaronBuildMaterialMap.IsDerivedFrom(ctx.AvatarRootObject, current, entry.source);
                    if(!matched || !used.Add((r, entry.slot))) continue;
                    if(preview)
                    {
                        current = entry.source;
                        slots[entry.slot] = entry.source;
                        r.sharedMaterials = slots;
                    }
                    Material baseMat = current;
                    if(baseMat == null || !baseMat.HasProperty("_MCR_IndentEnable")) continue;
                    if((baseMat.GetFloat("_MCR_IndentEnable") > 0.5f) == entry.enabled) continue;
                    var copy = new Material(baseMat) { name = baseMat.name + "_MCR_IndentSlot" };
                    if(copy.isVariant) copy.parent = null;
                    copy.SetFloat("_MCR_IndentEnable", entry.enabled ? 1f : 0f);
                    if(animatedDepth == null) animatedDepth = MacaronCore.CollectAnimatedDepthMaterials(ctx.AvatarRootObject);
                    if(animatedOcc == null) animatedOcc = MacaronCore.CollectAnimatedOccMethodMaterials(ctx.AvatarRootObject);
                    if(animatedSkin == null) animatedSkin = MacaronCore.CollectAnimatedSkinMaterials(ctx.AvatarRootObject);
                    Material origin = MacaronBuildMaterialMap.ResolveOriginal(ctx.AvatarRootObject, baseMat);
                    bool allowDepth = ContainsAnimated(animatedDepth, baseMat, entry.source, origin);
                    bool allowOcc = ContainsAnimated(animatedOcc, baseMat, entry.source, origin);
                    bool allowSkin = ContainsAnimated(animatedSkin, baseMat, entry.source, origin);
                    MacaronCore.SyncShaderKeywordsForBuild(copy, allowDepth, false, allowOcc, allowSkin);
                    if(allowOcc) ClearOccMethodKeywords(copy);
                    ctx.AssetSaver.SaveAsset(copy);
                    MacaronBuildMaterialMap.RecordClone(ctx.AvatarRootObject, baseMat, copy);
                    slots[entry.slot] = copy;
                    r.sharedMaterials = slots;
                }
            }
        }

        private static void Snapshot(BuildContext ctx)
        {
            MacaronIndent[] components = ctx.AvatarRootObject.GetComponentsInChildren<MacaronIndent>(true);
            if (components == null || components.Length == 0) return;

            SnapshotState state = ctx.GetState<SnapshotState>();
            HashSet<Material> animatedIndentMats = null;
            MacaronIndentAaoHelper.Analysis aao = null;
            for (int c = 0; c < components.Length; c++)
            {
                MacaronIndent comp = components[c];
                if (comp == null || !comp.enabled || !comp.gameObject.activeInHierarchy) continue;
                if (comp.autoDetectRenderers || comp.targetRenderers == null) continue;
                if (animatedIndentMats == null) animatedIndentMats = MacaronCore.CollectAnimatedIndentMaterials(ctx.AvatarRootObject);
                if (aao == null) aao = MacaronIndentAaoHelper.Analyze(ctx.AvatarRootObject);

                var list = new List<TargetSnapshot>();
                for (int i = 0; i < comp.targetRenderers.Count; i++)
                {
                    Renderer r = comp.targetRenderers[i];
                    if (!IsValidTargetRenderer(r, ctx.AvatarRootTransform)) continue;
                    if (!HasIndentEnabledMaterial(r, animatedIndentMats)) continue;
                    Renderer plannedDest = null;
                    if (aao.TryResolveMergeTarget(r, out Renderer dest) && dest != null && dest.transform.IsChildOf(ctx.AvatarRootTransform))
                        plannedDest = dest;
                    list.Add(new TargetSnapshot { Index = i, Name = r.name, Renderer = r, PlannedMergeTarget = plannedDest });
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
            HashSet<Material> animatedOccMats = MacaronCore.CollectAnimatedOccMethodMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedSkinMats = MacaronCore.CollectAnimatedSkinMaterials(ctx.AvatarRootObject);
            SnapshotState snapshots = ctx.GetState<SnapshotState>();
            var clonedMaterials = new Dictionary<Material, Material>();
            var uv6ClonedMaterials = new Dictionary<Material, Material>();
            var bakedRenderers = new HashSet<Renderer>();
            var syncedRenderers = new HashSet<Renderer>();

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
                        animatedIndentMats,
                        snapshots);
                    ReportMergedTargets(ctx.AvatarRootObject, comp, snapshots, targets);

                    if (comp.syncShaderKeywords && targets.Count > 0)
                    {
                        syncedRenderers.UnionWith(targets);
                        SyncTargetKeywords(
                            ctx,
                            targets,
                            animatedIndentMats,
                            animatedDepthMats,
                            animatedOccMats,
                            animatedSkinMats,
                            clonedMaterials);
                    }

                    if (comp.bakeSmoothNormals && targets.Count > 0)
                    {
                        BakeRenderersUV6(ctx, targets, avatarAnimator, bakedRenderers, uv6ClonedMaterials);
                    }

                    if (targets.Count > 0)
                    {
                        CreateContactReceivers(ctx, comp, go, targets);
                    }
                }

                // Remove IEditorOnly MacaronIndent component; keep the holder GameObject alive for VRCContactReceiver and MA components.
                UnityEngine.Object.DestroyImmediate(comp);
            }

            SyncMaterialSwapKeys(ctx, syncedRenderers, bakedRenderers, animatedIndentMats, animatedDepthMats, animatedOccMats, animatedSkinMats);
        }

        // A material object key replaces the entire slot, including the build-only keyword/UV6 fixes.
        // Handle final MA/AAO paths on avatar clips; persistent disk clips are cloned lazily before editing
        // so source .anim/.controller assets are never mutated while shared materials on another renderer stay untouched.
        private static void SyncMaterialSwapKeys(
            BuildContext ctx, HashSet<Renderer> synced, HashSet<Renderer> baked,
            HashSet<Material> animatedIndent, HashSet<Material> animatedDepth, HashSet<Material> animatedOcc,
            HashSet<Material> animatedSkin)
        {
            if (synced.Count == 0 && baked.Count == 0) return;
            var copies = new Dictionary<(Material, bool, bool), Material>();
            var session = new MacaronBuildClipUtility.BuildClipSession(
                ctx.AvatarRootObject, o => ctx.IsTemporaryAsset(o), o => ctx.AssetSaver.SaveAsset(o));
            foreach (AnimationClip rawClip in MacaronCore.CollectAvatarAnimationClips(ctx.AvatarRootObject))
            {
                if (rawClip == null) continue;
                AnimationClip writableClip = null;
                foreach (EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(rawClip))
                {
                    if (!typeof(Renderer).IsAssignableFrom(binding.type) ||
                        !binding.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    Transform t = string.IsNullOrEmpty(binding.path)
                        ? ctx.AvatarRootTransform : ctx.AvatarRootTransform.Find(binding.path);
                    Renderer r = t != null ? t.GetComponent(binding.type) as Renderer : null;
                    if (r == null) continue;
                    bool sync = synced.Contains(r);
                    bool ready = baked.Contains(r);
                    if (!sync && !ready) continue;

                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(rawClip, binding);
                    bool changed = false;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        Material src = keys[i].value as Material;
                        if (src == null || !MacaronCore.IsMacaronMaterial(src)) continue;
                        bool indent = animatedIndent.Contains(src) ||
                            (src.HasProperty("_MCR_IndentEnable") && src.GetFloat("_MCR_IndentEnable") > 0.5f);
                        bool depth = animatedDepth.Contains(src);
                        bool occ = animatedOcc.Contains(src);
                        bool skin = animatedSkin.Contains(src);
                        bool setReady = ready && src.HasProperty("_MCR_IndentUV6Ready") &&
                            src.GetFloat("_MCR_IndentUV6Ready") < 0.5f;
                        if (!setReady && !(sync && NeedsKeywordSync(src, indent, depth, occ, skin))) continue;

                        var key = (src, sync, ready);
                        if (!copies.TryGetValue(key, out Material copy))
                        {
                            copy = new Material(src) { name = src.name + "_MCR_Indent" };
                            if (copy.isVariant) copy.parent = null;
                            if (sync) MacaronCore.SyncShaderKeywordsForBuild(copy, depth, indent, occ, skin);
                            if (setReady) copy.SetFloat("_MCR_IndentUV6Ready", 1f);
                            ctx.AssetSaver.SaveAsset(copy);
                            MacaronBuildMaterialMap.RecordClone(ctx.AvatarRootObject, src, copy);
                            copies.Add(key, copy);
                        }
                        keys[i].value = copy;
                        changed = true;
                    }
                    if (changed)
                    {
                        if (writableClip == null) writableClip = session.GetWritableClip(rawClip);
                        AnimationUtility.SetObjectReferenceCurve(writableClip, binding, keys);
                    }
                }
            }
            session.CommitRebindings();
        }

        private static List<Renderer> ResolveSurvivingRenderers(
            GameObject avatarRoot,
            MacaronIndent comp,
            HashSet<Material> animatedIndentMats,
            SnapshotState snapshots)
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

            if (snapshots != null && snapshots.Targets.TryGetValue(comp, out List<TargetSnapshot> snapList))
            {
                for (int i = 0; i < snapList.Count; i++)
                {
                    TargetSnapshot snap = snapList[i];
                    if (IsValidTargetRenderer(snap.Renderer, avatarRoot.transform)) continue;
                    Renderer dest = snap.PlannedMergeTarget;
                    if (dest != null && IsValidTargetRenderer(dest, avatarRoot.transform)
                        && seen.Add(dest) && HasIndentEnabledMaterial(dest, animatedIndentMats))
                    {
                        result.Add(dest);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// For every manual target that existed before AAO but is gone now: resolves the rewritten or planned merged
        /// destination renderer (even if that destination was already in targets), reporting where it went or warning if lost.
        /// </summary>
        private static void ReportMergedTargets(
            GameObject avatarRoot,
            MacaronIndent comp,
            SnapshotState snapshots,
            List<Renderer> targets)
        {
            if (snapshots == null || !snapshots.Targets.TryGetValue(comp, out List<TargetSnapshot> list)) return;

            var targetSet = new HashSet<Renderer>(targets);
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

                string destName = null;
                if (comp.targetRenderers != null && snap.Index >= 0 && snap.Index < comp.targetRenderers.Count)
                {
                    Renderer rewritten = comp.targetRenderers[snap.Index];
                    if (rewritten != null && rewritten != snap.Renderer && targetSet.Contains(rewritten))
                        destName = rewritten.name;
                }
                if (string.IsNullOrEmpty(destName) && snap.PlannedMergeTarget != null && targetSet.Contains(snap.PlannedMergeTarget))
                    destName = snap.PlannedMergeTarget.name;
                if (string.IsNullOrEmpty(destName) && successors.Count > 0)
                    destName = string.Join(", ", successors);

                if (!string.IsNullOrEmpty(destName))
                {
                    ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.Information, KeyRemapped, snap.Name, destName);
                    Debug.Log("[lilMCR Skin Press] " + IT.F(MsgRemapped, snap.Name, destName));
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
            HashSet<Material> animatedOccMats,
            HashSet<Material> animatedSkinMats,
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
                    bool allowOcc = animatedOccMats.Contains(src);
                    bool allowSkin = animatedSkinMats.Contains(src);
                    if (!NeedsKeywordSync(src, allowIndent, allowDepth, allowOcc, allowSkin)) continue;

                    Material targetMat;
                    if (EditorUtility.IsPersistent(src))
                    {
                        if (!clonedMaterials.TryGetValue(src, out targetMat))
                        {
                            targetMat = UnityEngine.Object.Instantiate(src);
                            if (targetMat.isVariant) targetMat.parent = null;
                            targetMat.name = src.name + "_MCR_Indent";
                            ctx.AssetSaver.SaveAsset(targetMat);
                            MacaronBuildMaterialMap.RecordClone(ctx.AvatarRootObject, src, targetMat);
                            clonedMaterials[src] = targetMat;
                            clonedMaterials[targetMat] = targetMat;
                        }
                        if (targetMat != src)
                        {
                            mats[slot] = targetMat;
                            replacedAny = true;
                        }
                    }
                    else
                    {
                        targetMat = src;
                    }

                    // Same wantIndent as NeedsKeywordSync: an animated _MCR_IndentEnable keeps the dedicated mask in _MCR_MASKS_ON.
                    MacaronCore.SyncShaderKeywordsForBuild(targetMat, allowDepth, allowIndent, allowOcc, allowSkin);
                    if (allowIndent) targetMat.EnableKeyword(MacaronCore.KeywordIndent);
                    else targetMat.DisableKeyword(MacaronCore.KeywordIndent);
                }

                if (replacedAny) r.sharedMaterials = mats;
            }
        }

        private static readonly string[] OccMethodKeywords =
        {
            MacaronCore.KeywordOccSSAO, MacaronCore.KeywordOccRay, MacaronCore.KeywordOccGTAO, MacaronCore.KeywordOccSoft,
        };

        private static void ClearOccMethodKeywords(Material m)
        {
            for (int i = 0; i < OccMethodKeywords.Length; i++) m.DisableKeyword(OccMethodKeywords[i]);
        }

        private static bool NeedsKeywordSync(Material m, bool wantIndent, bool allowDepth, bool allowDynamicOcc, bool allowSkin = false)
        {
            if (m.IsKeywordEnabled(MacaronCore.KeywordIndent) != wantIndent) return true;

            bool wantSkin = allowSkin || (m.HasProperty("_MCR_SkinEnable") && m.GetFloat("_MCR_SkinEnable") > 0.5f);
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
            if (m.IsKeywordEnabled(MacaronCore.KeywordNoDepthFx) != wantNoDepth) return true;

            // One occlusion method compiled in, or all of them (no keyword) when _MCR_OccMethod is animated.
            int method = -1;
            if (!wantNoDepth && !allowDynamicOcc && m.HasProperty("_MCR_OccMethod"))
                method = Mathf.RoundToInt(m.GetFloat("_MCR_OccMethod"));
            for (int i = 0; i < OccMethodKeywords.Length; i++)
                if (m.IsKeywordEnabled(OccMethodKeywords[i]) != (i == OccIndexOfMethod(method))) return true;
            return false;
        }

        // _MCR_OccMethod 0 SSAO, 1 Ray March, 2 GTAO, 3 Soft SSAO -> index in OccMethodKeywords (same order).
        private static int OccIndexOfMethod(int method) => method >= 0 && method <= 3 ? method : -1;

        private static void BakeRenderersUV6(
            BuildContext ctx,
            List<Renderer> targets,
            Animator avatarAnimator,
            HashSet<Renderer> bakedRenderers,
            Dictionary<Material, Material> uv6ClonedMaterials)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer r = targets[i];
                if (r == null || bakedRenderers.Contains(r)) continue;

                Mesh src = GetMesh(r);
                if (src == null) continue;

                Mesh baked = SmoothNormalBaker.BakeSmoothNormalsAndHandMask(
                    src,
                    r as SkinnedMeshRenderer,
                    avatarAnimator,
                    true);
                if (baked == null) continue;

                ctx.AssetSaver.SaveAsset(baked);
                MacaronBuildMaterialMap.RegisterObjectReplacement(ctx.AvatarRootObject, src, baked);
                AssignMesh(r, baked);
                bakedRenderers.Add(r);
                MarkMaterialsUV6Ready(ctx, r, uv6ClonedMaterials);
            }
        }

        private static void MarkMaterialsUV6Ready(
            BuildContext ctx,
            Renderer r,
            Dictionary<Material, Material> uv6ClonedMaterials)
        {
            Material[] mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0) return;

            bool replacedAny = false;
            for (int slot = 0; slot < mats.Length; slot++)
            {
                Material src = mats[slot];
                if (src == null || !MacaronCore.IsMacaronMaterial(src)) continue;
                if (!src.HasProperty("_MCR_IndentUV6Ready")) continue;
                if (src.GetFloat("_MCR_IndentUV6Ready") > 0.5f) continue;

                Material targetMat;
                if (!uv6ClonedMaterials.TryGetValue(src, out targetMat))
                {
                    targetMat = UnityEngine.Object.Instantiate(src);
                    if (targetMat.isVariant) targetMat.parent = null;
                    targetMat.name = src.name.EndsWith("_MCR_Indent", StringComparison.Ordinal)
                        ? src.name + "_UV6"
                        : src.name + "_MCR_Indent_UV6";
                    targetMat.SetFloat("_MCR_IndentUV6Ready", 1f);
                    ctx.AssetSaver.SaveAsset(targetMat);
                    MacaronBuildMaterialMap.RecordClone(ctx.AvatarRootObject, src, targetMat);
                    uv6ClonedMaterials[src] = targetMat;
                    uv6ClonedMaterials[targetMat] = targetMat;
                }
                if (targetMat != src)
                {
                    mats[slot] = targetMat;
                    replacedAny = true;
                }
            }

            if (replacedAny) r.sharedMaterials = mats;
        }


        private static void WarnMissingReceivers(BuildContext ctx)
        {
            var active = new HashSet<Renderer>();
            foreach(var receiver in ctx.AvatarRootObject.GetComponentsInChildren<VRCContactReceiver>(true))
            {
                if(receiver == null || !receiver.enabled || !receiver.gameObject.activeInHierarchy || !receiver.writeToMaterials ||
                    !receiver.writeToMaterialsContactTags || (!receiver.allowSelf && !receiver.allowOthers) ||
                    receiver.separateShaderParameter != MacaronIndent.ParameterBase ||
                    receiver.shaderTargetRenderers == null) continue;
                foreach(var renderer in receiver.shaderTargetRenderers)
                    if(renderer != null) active.Add(renderer);
            }
            HashSet<Material> animatedIndentMats = MacaronCore.CollectAnimatedIndentMaterials(ctx.AvatarRootObject);
            var missing = new List<string>();
            foreach(var renderer in ctx.AvatarRootObject.GetComponentsInChildren<Renderer>(false))
            {
                if(active.Contains(renderer)) continue;
                var materials = renderer.sharedMaterials;
                for(int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if(material == null || !material.HasProperty("_MCR_IndentEnable")) continue;
                    bool activeAtRest = material.GetFloat("_MCR_IndentEnable") > 0.5f;
                    if(!activeAtRest && !animatedIndentMats.Contains(material)) continue;
                    missing.Add($"{AnimationUtility.CalculateTransformPath(renderer.transform, ctx.AvatarRootTransform)} [{i + 1}] / {material.name}");
                }
            }
            if(missing.Count > 0)
            {
                string joined = string.Join("\n", missing);
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyMissingReceiver,
                    ctx.AvatarRootObject.name, joined);
                int col = ML.Current == ML.Language.English ? 1
                    : ML.Current == ML.Language.Japanese ? 2
                    : ML.Current == ML.Language.Korean ? 3 : 0;
                Debug.LogWarning("[lilMCR Skin Press] " + string.Format(ReportText(KeyMissingReceiver, col),
                    ctx.AvatarRootObject.name, joined));
            }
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
            Transform spaceTf = rootTransform != null ? rootTransform : holderTf;
            Vector3 spaceLossy = spaceTf.lossyScale;
            float maxScale = Mathf.Max(
                Mathf.Abs(spaceLossy.x),
                Mathf.Max(Mathf.Abs(spaceLossy.y), Mathf.Abs(spaceLossy.z)));
            if (maxScale < 1e-4f) maxScale = 1f;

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

                Vector3 worldCenter = hasBounds ? bounds.center : spaceTf.position + Vector3.up;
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
                rx.position = spaceTf.InverseTransformPoint(worldCenter);
                rx.radius = Mathf.Clamp(worldRadius / maxScale, 0.5f, 3.0f);
                rx.collisionTags = new List<string>(collisionTags);
                rx.shaderTargetRenderers = chunk;
            }
        }
    }


    // Standard NDMF preview filter for scoped Skin Press material overrides and contact sync.
    // Respects NDMF's global preview toggle and never creates standalone sessions or overrides cameras.
    [InitializeOnLoad]
    internal sealed class MacaronIndentPreviewFilter : IRenderFilter
    {
        internal static readonly TogglablePreviewNode Toggle =
            TogglablePreviewNode.Create(() => "lilMCR Skin Press", "liltoon_MCR.indent/Preview", true);

        private static readonly PublishedValue<Renderer[]> Targets =
            new PublishedValue<Renderer[]>(Array.Empty<Renderer>(), "lilMCR Skin Press");
        private static readonly PublishedValue<int> StateVersion =
            new PublishedValue<int>(0, "lilMCR Skin Press State");

        static MacaronIndentPreviewFilter()
        {
            MacaronIndentPreview.ScopedPreviewTargetsChanged -= OnTargetsChanged;
            MacaronIndentPreview.ScopedPreviewTargetsChanged += OnTargetsChanged;
            MacaronIndentPreview.ScopedPreviewStateChanged -= OnStateChanged;
            MacaronIndentPreview.ScopedPreviewStateChanged += OnStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Cleanup;
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
            EditorApplication.quitting -= Cleanup;
            EditorApplication.quitting += Cleanup;
            Targets.Value = MacaronIndentPreview.GetScopedPreviewTargets() ?? Array.Empty<Renderer>();
        }

        private static void OnTargetsChanged(Renderer[] targets)
        {
            Targets.Value = targets ?? Array.Empty<Renderer>();
        }

        private static void OnStateChanged()
        {
            StateVersion.Value = StateVersion.Value + 1;
        }

        private static void Cleanup()
        {
            MacaronIndentPreview.ScopedPreviewTargetsChanged -= OnTargetsChanged;
            MacaronIndentPreview.ScopedPreviewStateChanged -= OnStateChanged;
        }

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes() { yield return Toggle; }
        public bool IsEnabled(ComputeContext context) { return context.Observe(Toggle.IsEnabled); }
        public bool CanEnableRenderers => false;

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var renderer in context.Observe(Targets, targets => targets, (a, b) => ReferenceEquals(a, b)))
            {
                if (renderer != null) groups.Add(RenderGroup.For(renderer));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            context.Observe(StateVersion);
            var node = new MacaronIndentPreviewNode();
            node.UpdatePairsAndApply(proxyPairs);
            return Task.FromResult<IRenderFilterNode>(node);
        }

        private sealed class MacaronIndentPreviewNode : IRenderFilterNode
        {
            private readonly MacaronIndentPreview.ScopedProxySession _session =
                new MacaronIndentPreview.ScopedProxySession();
            private readonly List<(Renderer original, Renderer proxy)> _pairs =
                new List<(Renderer original, Renderer proxy)>();

            public RenderAspects WhatChanged => RenderAspects.Material;

            public void UpdatePairsAndApply(IEnumerable<(Renderer, Renderer)> proxyPairs)
            {
                _pairs.Clear();
                if (proxyPairs != null)
                {
                    foreach (var pair in proxyPairs) _pairs.Add(pair);
                }
                _session.PruneRemovedProxies(_pairs);
                for (int i = 0; i < _pairs.Count; i++)
                {
                    _session.Apply(_pairs[i].original, _pairs[i].proxy);
                }
            }

            public Task<IRenderFilterNode> Refresh(
                IEnumerable<(Renderer, Renderer)> proxyPairs,
                ComputeContext context,
                RenderAspects updatedAspects)
            {
                if ((updatedAspects & RenderAspects.Material) != 0)
                {
                    return Task.FromResult<IRenderFilterNode>(null);
                }
                if (context != null) context.Observe(StateVersion);
                UpdatePairsAndApply(proxyPairs);
                return Task.FromResult<IRenderFilterNode>(this);
            }

            public void OnFrame(Renderer original, Renderer proxy)
            {
                _session.Apply(original, proxy);
            }

            public void OnFrameGroup() { }

            public void Dispose()
            {
                _session.Dispose();
                _pairs.Clear();
            }
        }
    }
}
#endif
