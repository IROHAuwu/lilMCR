#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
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
            // Before Sheer Hair, which copies the materials to sub meshes of its own.
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("nadena.dev.modular-avatar.late-transform-stages")
                .AfterPlugin("liltoon_MCR.color-changer")
                .AfterPlugin("liltoon_MCR.param-compressor")
                .BeforePlugin("macaron.lilmcr-hair")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Contact Indent: apply scoped material slots", ApplyMaterialSlots);
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("macaron.lilmcr-hair")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Contact Indent: snapshot target meshes", Snapshot)
                .PreviewingWith(new MacaronIndentPreviewFilter());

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

        // The looks (droplets, shadow pattern, ...) that an animation switches on: a copy keeps their keywords and textures.
        private static MacaronLook AnimatedLooks(Dictionary<Material, MacaronLook> animated, Material baseMat, Material entrySource, Material origin)
        {
            MacaronLook looks = MacaronLook.None;
            if (animated == null || animated.Count == 0) return looks;
            if (baseMat != null && animated.TryGetValue(baseMat, out MacaronLook own)) looks |= own;
            if (entrySource != null && animated.TryGetValue(entrySource, out MacaronLook source)) looks |= source;
            if (origin != null && animated.TryGetValue(origin, out MacaronLook first)) looks |= first;
            return looks;
        }

        private static void ApplyMaterialSlots(BuildContext ctx)
        {
            ApplyMaterialSlots(ctx.AvatarRootObject, o => ctx.IsTemporaryAsset(o), o => ctx.AssetSaver.SaveAsset(o), null);
        }

        /// <summary>only: the slots to look at, null for all. Slots that took the breast profile are settled already.</summary>
        internal static void ApplyMaterialSlots(GameObject avatar, Func<UnityEngine.Object, bool> isTemporary, Action<UnityEngine.Object> save, HashSet<(Renderer, int)> only)
        {
            var used = new HashSet<(Renderer, int)>();
            MacaronCore.AnimatedMaterials animated = null;
            var copiedSlots = new Dictionary<(Renderer, int), MacaronIndent.MaterialSlotSetting>();
            var copies = new Dictionary<(Material, bool), Material>();
            Material CloneForSlot(Material baseMat, MacaronIndent.MaterialSlotSetting entry)
            {
                if(copies.TryGetValue((baseMat, entry.enabled), out Material copy)) return copy;
                copy = new Material(baseMat) { name = baseMat.name + "_MCR_IndentSlot" };
                if(copy.isVariant) copy.parent = null;
                copy.SetFloat("_MCR_IndentEnable", entry.enabled ? 1f : 0f);
                if(animated == null) animated = MacaronCore.CollectAnimatedMaterials(avatar);
                Material origin = MacaronBuildMaterialMap.ResolveOriginal(avatar, baseMat);
                bool allowDepth = ContainsAnimated(animated.Depth, baseMat, entry.source, origin);
                bool allowOcc = ContainsAnimated(animated.OccMethod, baseMat, entry.source, origin);
                bool allowSkin = ContainsAnimated(animated.Skin, baseMat, entry.source, origin);
                MacaronLook keepLook = AnimatedLooks(animated.Look, baseMat, entry.source, origin);
                MacaronCore.SyncShaderKeywordsForBuild(copy, allowDepth, false, allowOcc, allowSkin, keepLook);
                if(allowOcc) ClearOccMethodKeywords(copy);
                save(copy);
                MacaronBuildMaterialMap.RecordClone(avatar, baseMat, copy);
                copies[(baseMat, entry.enabled)] = copy;
                return copy;
            }
            foreach(var comp in avatar.GetComponentsInChildren<MacaronIndent>(true))
            {
                if(!comp.enabled || !comp.gameObject.activeInHierarchy || comp.materialSlots == null) continue;
                foreach(var entry in comp.materialSlots)
                {
                    if(entry == null || !IsValidTargetRenderer(entry.renderer, avatar.transform) ||
                        entry.source == null || entry.slot < 0 || !entry.source.HasProperty("_MCR_IndentEnable")) continue;
                    if(only != null && !only.Contains((entry.renderer, entry.slot))) continue;
                    var r = entry.renderer;
                    var slots = r.sharedMaterials;
                    if(slots == null || entry.slot >= slots.Length) continue;
                    var current = slots[entry.slot];
                    bool preview = current != null && (current.hideFlags & HideFlags.DontSaveInEditor) != 0 &&
                        current.name == entry.source.name + MacaronIndent.PreviewMaterialSuffix;
                    bool matched = preview || current == entry.source ||
                        MacaronBuildMaterialMap.IsDerivedFrom(avatar, current, entry.source);
                    if(!matched || !used.Add((r, entry.slot))) continue;
                    if(preview)
                    {
                        current = entry.source;
                        slots[entry.slot] = entry.source;
                        r.sharedMaterials = slots;
                    }
                    Material baseMat = current;
                    if(baseMat == null || !baseMat.HasProperty("_MCR_IndentEnable") || baseMat.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)) continue;
                    if((baseMat.GetFloat("_MCR_IndentEnable") > 0.5f) == entry.enabled) continue;
                    slots[entry.slot] = CloneForSlot(baseMat, entry);
                    r.sharedMaterials = slots;
                    copiedSlots[(r, entry.slot)] = entry;
                }
            }
            if(copiedSlots.Count == 0) return;

            // A material key replaces the whole slot: a clip (the avatar's own, or a Material Setter's default state)
            // that writes the slot's original material back would undo the setting made on the Skin Press panel.
            var session = new MacaronBuildClipUtility.BuildClipSession(avatar, isTemporary, save);
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                AnimationClip rawClip = scoped.Clip;
                Transform pathRoot = scoped.PathRoot != null ? scoped.PathRoot : avatar.transform;
                if(rawClip == null || pathRoot == null) continue;
                AnimationClip writableClip = null;
                foreach(EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(rawClip))
                {
                    if(!typeof(Renderer).IsAssignableFrom(binding.type) ||
                        !MacaronBuildClipUtility.TryParseMaterialSlotIndex(binding.propertyName, out int slot)) continue;
                    Transform t = string.IsNullOrEmpty(binding.path) ? pathRoot : pathRoot.Find(binding.path);
                    Renderer r = t != null ? t.GetComponent(binding.type) as Renderer : null;
                    if(r == null || !copiedSlots.TryGetValue((r, slot), out var entry)) continue;
                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(rawClip, binding);
                    bool changed = false;
                    for(int i = 0; i < keys.Length; i++)
                    {
                        Material key = keys[i].value as Material;
                        if(key == null || !key.HasProperty("_MCR_IndentEnable") || key.IsKeywordEnabled(MacaronCore.KeywordIndentBreast) ||
                            (key.GetFloat("_MCR_IndentEnable") > 0.5f) == entry.enabled) continue;
                        if(key != entry.source && !MacaronBuildMaterialMap.IsDerivedFrom(avatar, key, entry.source)) continue;
                        keys[i].value = CloneForSlot(key, entry);
                        changed = true;
                    }
                    if(!changed) continue;
                    if(writableClip == null) writableClip = session.GetWritableClip(rawClip, pathRoot);
                    AnimationUtility.SetObjectReferenceCurve(writableClip, binding, keys);
                }
            }
            session.CommitRebindings();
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

        internal struct RendererTessBuildConfig
        {
            public bool AutoTess;
            public float MaxFactor;
            public float TargetEdge;
        }

        internal readonly struct BuildMaterialCloneKey : IEquatable<BuildMaterialCloneKey>
        {
            public readonly Material Source;
            public readonly bool WantTess;
            public readonly bool ForceTessEnable;
            public readonly bool OverrideTessParams;
            public readonly int MaxFactorBits;
            public readonly int TargetEdgeBits;
            public readonly bool SyncKeywords;
            public readonly bool AllowIndent;
            public readonly bool AllowDepth;
            public readonly bool AllowOcc;
            public readonly bool AllowSkin;
            public readonly MacaronLook KeepLook;
            public readonly bool SetUV6Ready;

            public BuildMaterialCloneKey(
                Material source,
                bool wantTess,
                bool forceTessEnable,
                bool overrideTessParams,
                int maxFactorBits,
                int targetEdgeBits,
                bool syncKeywords,
                bool allowIndent,
                bool allowDepth,
                bool allowOcc,
                bool allowSkin,
                MacaronLook keepLook,
                bool setUV6Ready)
            {
                Source = source;
                WantTess = wantTess;
                ForceTessEnable = forceTessEnable;
                OverrideTessParams = overrideTessParams;
                MaxFactorBits = maxFactorBits;
                TargetEdgeBits = targetEdgeBits;
                SyncKeywords = syncKeywords;
                AllowIndent = allowIndent;
                AllowDepth = allowDepth;
                AllowOcc = allowOcc;
                AllowSkin = allowSkin;
                KeepLook = keepLook;
                SetUV6Ready = setUV6Ready;
            }

            public bool Equals(BuildMaterialCloneKey other)
            {
                return ReferenceEquals(Source, other.Source)
                    && WantTess == other.WantTess
                    && ForceTessEnable == other.ForceTessEnable
                    && OverrideTessParams == other.OverrideTessParams
                    && MaxFactorBits == other.MaxFactorBits
                    && TargetEdgeBits == other.TargetEdgeBits
                    && SyncKeywords == other.SyncKeywords
                    && AllowIndent == other.AllowIndent
                    && AllowDepth == other.AllowDepth
                    && AllowOcc == other.AllowOcc
                    && AllowSkin == other.AllowSkin
                    && KeepLook == other.KeepLook
                    && SetUV6Ready == other.SetUV6Ready;
            }

            public override bool Equals(object obj)
            {
                return obj is BuildMaterialCloneKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Source != null ? RuntimeHelpers.GetHashCode(Source) : 0;
                    h = (h * 397) ^ (WantTess ? 1 : 0);
                    h = (h * 397) ^ (ForceTessEnable ? 1 : 0);
                    h = (h * 397) ^ (OverrideTessParams ? 1 : 0);
                    h = (h * 397) ^ MaxFactorBits;
                    h = (h * 397) ^ TargetEdgeBits;
                    h = (h * 397) ^ (SyncKeywords ? 1 : 0);
                    h = (h * 397) ^ (AllowIndent ? 1 : 0);
                    h = (h * 397) ^ (AllowDepth ? 1 : 0);
                    h = (h * 397) ^ (AllowOcc ? 1 : 0);
                    h = (h * 397) ^ (AllowSkin ? 1 : 0);
                    h = (h * 397) ^ (int)KeepLook;
                    h = (h * 397) ^ (SetUV6Ready ? 1 : 0);
                    return h;
                }
            }
        }

        private static HashSet<Material> CollectAnimatedTessMaterials(GameObject avatar)
        {
            var result = new HashSet<Material>();
            if (avatar == null) return result;

            var animatedTransforms = new HashSet<Transform>();
            bool unresolvedBinding = false;
            const string tessAnimProp = "material." + MacaronIndent.PropTessEnable;

            List<MacaronCore.ScopedAnimationClip> scopedClips = MacaronCore.CollectAvatarScopedAnimationClips(avatar);
            for (int c = 0; c < scopedClips.Count; c++)
            {
                AnimationClip clip = scopedClips[c].Clip;
                Transform pathRoot = scopedClips[c].PathRoot;
                if (clip == null || pathRoot == null) continue;
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                if (bindings == null) continue;
                for (int i = 0; i < bindings.Length; i++)
                {
                    if (!string.Equals(bindings[i].propertyName, tessAnimProp, StringComparison.Ordinal)) continue;
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, bindings[i]);
                    if (curve == null || !HasKeyframeAboveThreshold(curve, 0.5f)) continue;
                    string path = bindings[i].path ?? string.Empty;
                    Transform t = string.IsNullOrEmpty(path) ? pathRoot : pathRoot.Find(path);
                    if (t == null)
                    {
                        unresolvedBinding = true;
                        continue;
                    }
                    animatedTransforms.Add(t);
                    foreach (Renderer r in t.GetComponents<Renderer>())
                    {
                        if (r == null) continue;
                        foreach (Material m in r.sharedMaterials)
                            if (m != null) result.Add(m);
                    }
                }
            }

            if (unresolvedBinding)
            {
                foreach (Material m in MacaronCore.CollectAvatarMaterials(avatar))
                    if (m != null) result.Add(m);
                return result;
            }

            if (animatedTransforms.Count > 0)
            {
                for (int c = 0; c < scopedClips.Count; c++)
                {
                    AnimationClip clip = scopedClips[c].Clip;
                    Transform pathRoot = scopedClips[c].PathRoot;
                    if (clip == null || pathRoot == null) continue;
                    foreach (EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    {
                        string path = b.path ?? string.Empty;
                        Transform targetTf = string.IsNullOrEmpty(path) ? pathRoot : pathRoot.Find(path);
                        if (targetTf == null || !animatedTransforms.Contains(targetTf)) continue;
                        foreach (ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(clip, b))
                        {
                            Material km = k.value as Material;
                            if (km != null) result.Add(km);
                        }
                    }
                }
            }

            return result;
        }

        private static double EvalCubicBezier(double p0, double p1, double p2, double p3, double s)
        {
            double u = 1.0 - s;
            return u * u * u * p0 + 3.0 * u * u * s * p1 + 3.0 * u * s * s * p2 + s * s * s * p3;
        }

        private static bool HasKeyframeAboveThreshold(AnimationCurve curve, float threshold)
        {
            Keyframe[] keys = curve.keys;
            if (keys == null) return false;
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i].value > threshold) return true;
                if (i + 1 < keys.Length)
                {
                    float dt = keys[i + 1].time - keys[i].time;
                    if (dt > 1e-5f)
                    {
                        float outTan = keys[i].outTangent;
                        float inTan = keys[i + 1].inTangent;
                        if (float.IsInfinity(outTan) || float.IsInfinity(inTan)) continue;

                        // Exact interior extrema for both unweighted Hermite (w=1/3) and Unity weighted cubic Bezier curves.
                        // Because time x(s) is monotonic on s in [0,1], max_t y(t) == max_s y(s).
                        bool useOutW = keys[i].weightedMode == WeightedMode.Out || keys[i].weightedMode == WeightedMode.Both;
                        bool useInW = keys[i + 1].weightedMode == WeightedMode.In || keys[i + 1].weightedMode == WeightedMode.Both;
                        double w0 = useOutW ? Math.Max(0.0, Math.Min(1.0, (double)keys[i].outWeight)) : (1.0 / 3.0);
                        double w1 = useInW ? Math.Max(0.0, Math.Min(1.0, (double)keys[i + 1].inWeight)) : (1.0 / 3.0);

                        double p0 = keys[i].value;
                        double p3 = keys[i + 1].value;
                        double p1 = p0 + (double)outTan * w0 * dt;
                        double p2 = p3 - (double)inTan * w1 * dt;

                        double d0 = p1 - p0;
                        double d1 = p2 - p1;
                        double d2 = p3 - p2;
                        double a = d0 - 2.0 * d1 + d2;
                        double b = d1 - d0;
                        double c = d0;
                        if (Math.Abs(a) < 1e-12)
                        {
                            if (Math.Abs(b) > 1e-12)
                            {
                                double s = -c / (2.0 * b);
                                if (s > 0.0 && s < 1.0 && EvalCubicBezier(p0, p1, p2, p3, s) > threshold)
                                    return true;
                            }
                        }
                        else
                        {
                            double disc = b * b - a * c;
                            if (disc >= 0.0)
                            {
                                double sqrtDisc = Math.Sqrt(disc);
                                double s1 = (-b - sqrtDisc) / a;
                                double s2 = (-b + sqrtDisc) / a;
                                if (s1 > 0.0 && s1 < 1.0 && EvalCubicBezier(p0, p1, p2, p3, s1) > threshold)
                                    return true;
                                if (s2 > 0.0 && s2 < 1.0 && EvalCubicBezier(p0, p1, p2, p3, s2) > threshold)
                                    return true;
                            }
                        }
                    }
                }
            }
            return false;
        }

        private static void Apply(BuildContext ctx)
        {
            MacaronIndent[] components = ctx.AvatarRootObject.GetComponentsInChildren<MacaronIndent>(true);
            if (components == null || components.Length == 0) return;

            Animator avatarAnimator = ctx.AvatarRootObject.GetComponent<Animator>();
            if (avatarAnimator == null)
                avatarAnimator = ctx.AvatarRootObject.GetComponentInChildren<Animator>(true);

            MacaronCore.AnimatedMaterials animated = MacaronCore.CollectAnimatedMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedTessMats = CollectAnimatedTessMaterials(ctx.AvatarRootObject);
            SnapshotState snapshots = ctx.GetState<SnapshotState>();

            var allTargetRenderers = new List<Renderer>();
            var allTargetSet = new HashSet<Renderer>();
            var bakedRenderers = new HashSet<Renderer>();
            var syncedRenderers = new HashSet<Renderer>();
            var tessConfigs = new Dictionary<Renderer, RendererTessBuildConfig>();
            // Both go into UV6 only. Measured before the first component changes a mesh.
            Dictionary<Renderer, SmoothNormalBaker.Cover[]> layers = null;
            Dictionary<Renderer, float[]> shares = null;
            MacaronIndentSwitches switches = null;
            if (Array.Exists(components, c => c != null && c.enabled && c.gameObject.activeInHierarchy && c.bakeSmoothNormals))
            {
                layers = MacaronIndentLayers.Find(ctx.AvatarRootObject, true, out switches);
                shares = MacaronIndentShares.Measure(ctx.AvatarRootObject);
            }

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
                        animated.Indent,
                        snapshots);
                    ReportMergedTargets(ctx.AvatarRootObject, comp, snapshots, targets);

                    if (targets.Count > 0)
                    {
                        for (int tIdx = 0; tIdx < targets.Count; tIdx++)
                        {
                            Renderer r = targets[tIdx];
                            if (r == null) continue;
                            if (allTargetSet.Add(r))
                                allTargetRenderers.Add(r);

                            if (comp.autoTessellation)
                            {
                                if (!tessConfigs.TryGetValue(r, out RendererTessBuildConfig existingCfg) || !existingCfg.AutoTess)
                                {
                                    tessConfigs[r] = new RendererTessBuildConfig
                                    {
                                        AutoTess = true,
                                        MaxFactor = comp.GetEffectiveTessMaxFactor(),
                                        TargetEdge = comp.GetEffectiveTessTargetEdge(),
                                    };
                                }
                            }
                        }

                        if (comp.syncShaderKeywords)
                        {
                            syncedRenderers.UnionWith(targets);
                        }

                        if (comp.bakeSmoothNormals)
                        {
                            BakeRenderersUV6Meshes(ctx, targets, avatarAnimator, bakedRenderers, layers, shares);
                        }

                        CreateContactReceivers(ctx, comp, go, targets);
                    }
                }

                // Remove IEditorOnly MacaronIndent component; keep the holder GameObject alive for VRCContactReceiver and MA components.
                UnityEngine.Object.DestroyImmediate(comp);
            }

            if (allTargetRenderers.Count == 0) return;
            MacaronIndentBreast.CreateReceivers(ctx.AvatarRootObject, allTargetRenderers);

            BuildTarget buildTarget = EditorUserBuildSettings.activeBuildTarget;
            var cloneCache = new Dictionary<BuildMaterialCloneKey, Material>();
            ProcessBuildTargetMaterials(
                ctx.AvatarRootObject,
                o => ctx.AssetSaver.SaveAsset(o),
                buildTarget,
                null,
                allTargetRenderers,
                syncedRenderers,
                bakedRenderers,
                tessConfigs,
                animated.Indent,
                animated.Depth,
                animated.OccMethod,
                animated.Skin,
                animated.Look,
                animatedTessMats,
                cloneCache);

            // Before the material keys: those replace the clips that these are known by.
            switches?.Write(o => ctx.IsTemporaryAsset(o), o => ctx.AssetSaver.SaveAsset(o));

            SyncMaterialSwapKeys(
                ctx,
                buildTarget,
                null,
                allTargetSet,
                syncedRenderers,
                bakedRenderers,
                tessConfigs,
                animated.Indent,
                animated.Depth,
                animated.OccMethod,
                animated.Skin,
                animated.Look,
                animatedTessMats,
                cloneCache);

            MacaronIndentSwitches.Seal(switches, allTargetRenderers);
        }

        // A material object key replaces the entire slot, including the build-only keyword/UV6/Tessellation fixes.
        // Handle final MA/AAO paths on avatar clips; persistent disk clips are cloned lazily before editing
        // so source .anim/.controller assets are never mutated while shared materials on another renderer stay untouched.
        private static void SyncMaterialSwapKeys(
            BuildContext ctx,
            BuildTarget buildTarget,
            Func<string, Shader> shaderResolver,
            HashSet<Renderer> allTargets,
            HashSet<Renderer> synced,
            HashSet<Renderer> baked,
            Dictionary<Renderer, RendererTessBuildConfig> tessConfigs,
            HashSet<Material> animatedIndent,
            HashSet<Material> animatedDepth,
            HashSet<Material> animatedOcc,
            HashSet<Material> animatedSkin,
            Dictionary<Material, MacaronLook> animatedLooks,
            HashSet<Material> animatedTess,
            Dictionary<BuildMaterialCloneKey, Material> cloneCache)
        {
            if (allTargets.Count == 0) return;
            var session = new MacaronBuildClipUtility.BuildClipSession(
                ctx.AvatarRootObject, o => ctx.IsTemporaryAsset(o), o => ctx.AssetSaver.SaveAsset(o));
            Action<UnityEngine.Object> saveAsset = o => ctx.AssetSaver.SaveAsset(o);

            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(ctx.AvatarRootObject))
            {
                AnimationClip rawClip = scoped.Clip;
                Transform pathRoot = scoped.PathRoot != null ? scoped.PathRoot : ctx.AvatarRootTransform;
                if (rawClip == null || pathRoot == null) continue;
                AnimationClip writableClip = null;
                foreach (EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(rawClip))
                {
                    if (!typeof(Renderer).IsAssignableFrom(binding.type) ||
                        !binding.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    Transform t = string.IsNullOrEmpty(binding.path)
                        ? pathRoot : pathRoot.Find(binding.path);
                    Renderer r = t != null ? t.GetComponent(binding.type) as Renderer : null;
                    if (r == null || !allTargets.Contains(r)) continue;

                    bool sync = synced.Contains(r);
                    bool ready = baked.Contains(r);
                    tessConfigs.TryGetValue(r, out RendererTessBuildConfig tessCfg);

                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(rawClip, binding);
                    if (RewriteMaterialSwapKeyframes(
                        ctx.AvatarRootObject,
                        saveAsset,
                        buildTarget,
                        shaderResolver,
                        keys,
                        sync,
                        ready,
                        tessCfg,
                        animatedIndent,
                        animatedDepth,
                        animatedOcc,
                        animatedSkin,
                        animatedLooks,
                        animatedTess,
                        cloneCache))
                    {
                        if (writableClip == null) writableClip = session.GetWritableClip(rawClip, pathRoot);
                        AnimationUtility.SetObjectReferenceCurve(writableClip, binding, keys);
                    }
                }
            }
            session.CommitRebindings();
        }

        internal static bool RewriteMaterialSwapKeyframes(
            GameObject avatarRoot,
            Action<UnityEngine.Object> saveAsset,
            BuildTarget buildTarget,
            Func<string, Shader> shaderResolver,
            ObjectReferenceKeyframe[] keys,
            bool syncKeywords,
            bool bakedUV6,
            RendererTessBuildConfig tessCfg,
            HashSet<Material> animatedIndent,
            HashSet<Material> animatedDepth,
            HashSet<Material> animatedOcc,
            HashSet<Material> animatedSkin,
            Dictionary<Material, MacaronLook> animatedLooks,
            HashSet<Material> animatedTess,
            Dictionary<BuildMaterialCloneKey, Material> cloneCache)
        {
            if (keys == null || keys.Length == 0) return false;
            if (cloneCache == null) cloneCache = new Dictionary<BuildMaterialCloneKey, Material>();
            bool changed = false;
            for (int i = 0; i < keys.Length; i++)
            {
                Material src = keys[i].value as Material;
                if (src == null || !MacaronCore.IsMacaronMaterial(src)) continue;
                Material copy = ResolveOrCreateBuildMaterialClone(
                    avatarRoot,
                    saveAsset,
                    buildTarget,
                    shaderResolver,
                    src,
                    syncKeywords,
                    bakedUV6,
                    tessCfg,
                    animatedIndent,
                    animatedDepth,
                    animatedOcc,
                    animatedSkin,
                    animatedLooks,
                    animatedTess,
                    cloneCache);
                if (copy != null && !ReferenceEquals(copy, src))
                {
                    keys[i].value = copy;
                    changed = true;
                }
            }
            return changed;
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

        internal static void ProcessBuildTargetMaterials(
            GameObject avatarRoot,
            Action<UnityEngine.Object> saveAsset,
            BuildTarget buildTarget,
            Func<string, Shader> shaderResolver,
            IReadOnlyList<Renderer> targets,
            HashSet<Renderer> syncedRenderers,
            HashSet<Renderer> bakedRenderers,
            Dictionary<Renderer, RendererTessBuildConfig> tessConfigs,
            HashSet<Material> animatedIndentMats,
            HashSet<Material> animatedDepthMats,
            HashSet<Material> animatedOccMats,
            HashSet<Material> animatedSkinMats,
            Dictionary<Material, MacaronLook> animatedLooks,
            HashSet<Material> animatedTessMats,
            Dictionary<BuildMaterialCloneKey, Material> cloneCache)
        {
            if (targets == null || targets.Count == 0) return;
            if (cloneCache == null) cloneCache = new Dictionary<BuildMaterialCloneKey, Material>();

            for (int i = 0; i < targets.Count; i++)
            {
                Renderer r = targets[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool sync = syncedRenderers != null && syncedRenderers.Contains(r);
                bool ready = bakedRenderers != null && bakedRenderers.Contains(r);
                RendererTessBuildConfig tessCfg = default;
                if (tessConfigs != null) tessConfigs.TryGetValue(r, out tessCfg);

                bool replacedAny = false;
                for (int slot = 0; slot < mats.Length; slot++)
                {
                    Material src = mats[slot];
                    if (src == null || !MacaronCore.IsMacaronMaterial(src)) continue;

                    Material targetMat = ResolveOrCreateBuildMaterialClone(
                        avatarRoot,
                        saveAsset,
                        buildTarget,
                        shaderResolver,
                        src,
                        sync,
                        ready,
                        tessCfg,
                        animatedIndentMats,
                        animatedDepthMats,
                        animatedOccMats,
                        animatedSkinMats,
                        animatedLooks,
                        animatedTessMats,
                        cloneCache);

                    if (targetMat != null && !ReferenceEquals(targetMat, src))
                    {
                        mats[slot] = targetMat;
                        replacedAny = true;
                    }
                }

                if (replacedAny) r.sharedMaterials = mats;
            }
        }

        internal static Material ResolveOrCreateBuildMaterialClone(
            GameObject avatarRoot,
            Action<UnityEngine.Object> saveAsset,
            BuildTarget buildTarget,
            Func<string, Shader> shaderResolver,
            Material src,
            bool syncKeywords,
            bool bakedUV6,
            RendererTessBuildConfig tessConfig,
            HashSet<Material> animatedIndentMats,
            HashSet<Material> animatedDepthMats,
            HashSet<Material> animatedOccMats,
            HashSet<Material> animatedSkinMats,
            Dictionary<Material, MacaronLook> animatedLooks,
            HashSet<Material> animatedTessMats,
            Dictionary<BuildMaterialCloneKey, Material> cloneCache)
        {
            if (src == null || !MacaronCore.IsMacaronMaterial(src)) return src;

            Material origin = MacaronBuildMaterialMap.ResolveOriginal(avatarRoot, src);
            bool allowIndent = (src.HasProperty("_MCR_IndentEnable") && src.GetFloat("_MCR_IndentEnable") > 0.5f)
                || ContainsAnimated(animatedIndentMats, src, null, origin);
            // Sheer Hair marks the parts that stay without depth effects, also when an animation switches those on for the renderer.
            bool keepNoDepth = src.GetTag(MacaronCore.KeywordNoDepthFx, false, "") == "1";
            bool allowDepth = !keepNoDepth && ContainsAnimated(animatedDepthMats, src, null, origin);
            bool allowOcc = !keepNoDepth && ContainsAnimated(animatedOccMats, src, null, origin);
            bool allowSkin = ContainsAnimated(animatedSkinMats, src, null, origin);
            MacaronLook keepLook = AnimatedLooks(animatedLooks, src, null, origin);

            bool matTessRestOn = MacaronIndentTessellation.GetMaterialTessEnabled(src);
            bool matTessAnimated = ContainsAnimated(animatedTessMats, src, null, origin);
            bool effectiveTessRequest = allowIndent && (tessConfig.AutoTess || matTessRestOn || matTessAnimated);
            bool forceTessEnable = tessConfig.AutoTess || matTessRestOn;
            bool overrideTessParams = tessConfig.AutoTess;
            float maxFactor = tessConfig.AutoTess
                ? tessConfig.MaxFactor
                : MacaronIndentTessellation.GetMaterialTessMaxFactor(src);
            float targetEdge = tessConfig.AutoTess
                ? tessConfig.TargetEdge
                : MacaronIndentTessellation.GetMaterialTessTargetEdge(src);

            bool canTess = MacaronIndentTessellation.CanUpgradeOrConfigureTessellation(
                buildTarget,
                allowIndent,
                effectiveTessRequest,
                src.shader,
                shaderResolver,
                out Shader targetShader,
                out bool alreadyTess);

            bool needsTessApply = canTess
                && (!alreadyTess
                    || overrideTessParams
                    || (forceTessEnable && !matTessRestOn)
                    || Mathf.Abs(MacaronIndentTessellation.GetMaterialTessMode(src)) > 1e-4f);

            bool setUV6Ready = bakedUV6
                && src.HasProperty("_MCR_IndentUV6Ready")
                && src.GetFloat("_MCR_IndentUV6Ready") < 0.5f;

            bool doKeywordSync = syncKeywords && NeedsKeywordSync(src, allowIndent, allowDepth, allowOcc, allowSkin);

            if (!needsTessApply && !setUV6Ready && !doKeywordSync)
                return src;

            // Strict shared-material isolation (All-Pass Invariant #5):
            // Never mutate src in place, even when EditorUtility.IsPersistent(src) is false, because another
            // renderer/slot may share a non-persistent Resolving-stage clone without Tessellation or Skin Press.
            var key = new BuildMaterialCloneKey(
                src,
                canTess,
                forceTessEnable,
                overrideTessParams,
                canTess ? MacaronIndentPreview.FloatToIntBits(maxFactor) : 0,
                canTess ? MacaronIndentPreview.FloatToIntBits(targetEdge) : 0,
                syncKeywords || canTess,
                allowIndent,
                allowDepth,
                allowOcc,
                allowSkin,
                keepLook,
                setUV6Ready);

            if (!cloneCache.TryGetValue(key, out Material copy) || copy == null)
            {
                copy = UnityEngine.Object.Instantiate(src);
                int rq = copy.renderQueue;
                if (copy.isVariant) copy.parent = null;

                string suffix = (canTess && !alreadyTess) ? "_MCR_IndentTess" : "_MCR_Indent";
                if (setUV6Ready) suffix += "_UV6";
                copy.name = src.name + suffix;

                if (canTess)
                {
                    if (!alreadyTess)
                    {
                        copy.shader = targetShader;
                    }
                    copy.renderQueue = rq;

                    if (!alreadyTess)
                    {
                        copy.SetFloat(MacaronIndent.PropTessMode, 1f);
                        if (forceTessEnable) copy.SetFloat(MacaronIndent.PropTessEnable, 1f);
                        copy.SetFloat(MacaronIndent.PropTessMaxFactor, maxFactor);
                        copy.SetFloat(MacaronIndent.PropTessTargetEdge, targetEdge);
                    }
                    else
                    {
                        copy.SetFloat(MacaronIndent.PropTessMode, 0f);
                        if (forceTessEnable) copy.SetFloat(MacaronIndent.PropTessEnable, 1f);
                        if (overrideTessParams)
                        {
                            copy.SetFloat(MacaronIndent.PropTessMaxFactor, maxFactor);
                            copy.SetFloat(MacaronIndent.PropTessTargetEdge, targetEdge);
                        }
                    }

                    if (setUV6Ready) copy.SetFloat("_MCR_IndentUV6Ready", 1f);
                    MacaronCore.SyncCapturePass(copy);
                    MacaronCore.SyncShaderKeywordsForBuild(copy, allowDepth, allowIndent, allowOcc, allowSkin, keepLook);
                    if (allowIndent) copy.EnableKeyword(MacaronCore.KeywordIndent);
                    else copy.DisableKeyword(MacaronCore.KeywordIndent);
                }
                else
                {
                    copy.renderQueue = rq;
                    if (setUV6Ready) copy.SetFloat("_MCR_IndentUV6Ready", 1f);
                    if (syncKeywords)
                    {
                        MacaronCore.SyncCapturePass(copy);
                        MacaronCore.SyncShaderKeywordsForBuild(copy, allowDepth, allowIndent, allowOcc, allowSkin, keepLook);
                        if (allowIndent) copy.EnableKeyword(MacaronCore.KeywordIndent);
                        else copy.DisableKeyword(MacaronCore.KeywordIndent);
                    }
                }

                saveAsset?.Invoke(copy);
                MacaronBuildMaterialMap.RecordClone(avatarRoot, src, copy);
                cloneCache[key] = copy;
            }

            return copy;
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

        private static void BakeRenderersUV6Meshes(
            BuildContext ctx,
            List<Renderer> targets,
            Animator avatarAnimator,
            HashSet<Renderer> bakedRenderers,
            Dictionary<Renderer, SmoothNormalBaker.Cover[]> layers,
            Dictionary<Renderer, float[]> shares)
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
                    true,
                    Array.Exists(r.sharedMaterials, m => m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast)),
                    layers.TryGetValue(r, out SmoothNormalBaker.Cover[] covers) ? covers : null,
                    shares.TryGetValue(r, out float[] own) ? own : null);
                if (baked == null) continue;

                ctx.AssetSaver.SaveAsset(baked);
                MacaronBuildMaterialMap.RegisterObjectReplacement(ctx.AvatarRootObject, src, baked);
                AssignMesh(r, baked);
                bakedRenderers.Add(r);
            }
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
            HashSet<Material> animatedIndentMats = null;    // reads every clip: only when a material asks for it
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
                    if(!activeAtRest)
                    {
                        if(animatedIndentMats == null) animatedIndentMats = MacaronCore.CollectAnimatedIndentMaterials(ctx.AvatarRootObject);
                        if(!animatedIndentMats.Contains(material)) continue;
                    }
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
            WarnTessellationSeamMismatches(ctx);
        }

        private static bool IsTessellationShader(Shader shader)
        {
            if (shader == null || string.IsNullOrEmpty(shader.name)) return false;
            if (MacaronIndentTessellation.TryResolveTessellationTarget(shader.name, out _, out bool alreadyTess) && alreadyTess)
                return true;
            return shader.name.IndexOf("Tessellation", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void WarnTessellationSeamMismatches(BuildContext ctx)
        {
            foreach(var renderer in ctx.AvatarRootObject.GetComponentsInChildren<Renderer>(false))
            {
                var materials = renderer.sharedMaterials;
                if(materials == null || materials.Length < 2) continue;
                bool hasTess = false;
                bool hasNonTess = false;
                bool hasFirst = false;
                bool firstIndentOn = false;
                float firstEdge = -1f;
                float firstStrength = -1f;
                float firstFactorMax = -1f;
                int firstIndentTessEnable = -1;
                int firstIndentTessMode = -1;
                float firstIndentTessMax = -1f;
                float firstIndentTessEdge = -1f;
                bool paramMismatch = false;
                for(int i = 0; i < materials.Length; i++)
                {
                    var m = materials[i];
                    if(m == null || m.shader == null) continue;
                    // The breast profile alone never divides an edge outside the breasts, where the materials meet.
                    if(MacaronIndentBreast.OnlyBreasts(m)) continue;
                    bool isTess = IsTessellationShader(m.shader);
                    if(isTess)
                    {
                        hasTess = true;
                        bool indentOn = m.IsKeywordEnabled("_MCR_INDENT_ON");
                        bool hasIndentTess = m.HasProperty(MacaronIndent.PropTessEnable) && m.GetFloat(MacaronIndent.PropTessEnable) > 0.5f;
                        float edge = m.HasProperty("_TessEdge") ? m.GetFloat("_TessEdge") : 0f;
                        float strength = m.HasProperty("_TessStrength") ? m.GetFloat("_TessStrength") : 0f;
                        float factorMax = m.HasProperty("_TessFactorMax") ? m.GetFloat("_TessFactorMax") : 0f;
                        int indentTessEnable = hasIndentTess ? 1 : 0;
                        int indentTessMode = m.HasProperty(MacaronIndent.PropTessMode) ? Mathf.RoundToInt(m.GetFloat(MacaronIndent.PropTessMode)) : 0;
                        float indentTessMax = m.HasProperty(MacaronIndent.PropTessMaxFactor) ? m.GetFloat(MacaronIndent.PropTessMaxFactor) : 0f;
                        float indentTessEdge = m.HasProperty(MacaronIndent.PropTessTargetEdge) ? m.GetFloat(MacaronIndent.PropTessTargetEdge) : 0f;
                        if(!hasFirst)
                        {
                            hasFirst = true;
                            firstIndentOn = indentOn;
                            firstEdge = edge;
                            firstStrength = strength;
                            firstFactorMax = factorMax;
                            firstIndentTessEnable = indentTessEnable;
                            firstIndentTessMode = indentTessMode;
                            firstIndentTessMax = indentTessMax;
                            firstIndentTessEdge = indentTessEdge;
                        }
                        else if(indentOn != firstIndentOn
                            || indentTessEnable != firstIndentTessEnable
                            || indentTessMode != firstIndentTessMode
                            || Mathf.Abs(indentTessMax - firstIndentTessMax) > 1e-3f
                            || Mathf.Abs(indentTessEdge - firstIndentTessEdge) > 1e-3f
                            || ((!indentOn || indentTessMode == 0)
                                && (Mathf.Abs(edge - firstEdge) > 1e-3f
                                    || Mathf.Abs(strength - firstStrength) > 1e-3f
                                    || Mathf.Abs(factorMax - firstFactorMax) > 1e-3f)))
                        {
                            paramMismatch = true;
                        }
                    }
                    else
                    {
                        hasNonTess = true;
                    }
                }
                if(hasTess && (hasNonTess || paramMismatch))
                {
                    string path = AnimationUtility.CalculateTransformPath(renderer.transform, ctx.AvatarRootTransform);
                    Debug.LogWarning("[lilMCR Skin Press] Renderer '" + path
                        + "' mixes tessellated and non-tessellated materials (or differing tessellation parameters such as _TessEdge/_TessStrength/_TessFactorMax/_MCR_IndentTessMode/_MCR_INDENT_ON) across submeshes; shared seam boundaries may crack.", renderer);
                }
            }
        }

        // Unity does not keep Renderer.bounds up to date while a renderer is off (an outfit that starts hidden), so its
        // bounds are taken from the serialized ones; the receiver would otherwise miss the mesh once it is shown.
        internal static Bounds RestBounds(Renderer r)
        {
            if (r.enabled && r.gameObject.activeInHierarchy) return r.bounds;
            Transform space = r.transform;
            Bounds local;
            if (r is SkinnedMeshRenderer smr)
            {
                if (smr.rootBone != null) space = smr.rootBone;
                local = smr.localBounds;
            }
            else
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) return r.bounds;
                local = mf.sharedMesh.bounds;
            }
            Matrix4x4 m = space.localToWorldMatrix;
            var world = new Bounds(m.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                world.Encapsulate(m.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f))));
            }
            return world;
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
                        bounds = RestBounds(r);
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(RestBounds(r));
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
