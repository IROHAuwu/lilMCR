using System;
using System.Collections.Generic;
using liltoon_MCR;
using nadena.dev.ndmf;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: ExportsPlugin(typeof(lilMCR.BodyStudio.BodyStudioPlugin))]

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// NDMF build plugin for lilMCR Body Studio (3-stage Transforming pipeline):
    /// - Pass 0 (after Eye AO Guard, before Menu Studio and Modular Avatar):
    ///   Opt-in Layer 3 toggle menu/parameter/FX MergeAnimator &amp; MA Scale Adjuster target prep
    ///   (all bone transforms stay untouched at rest so MA MergeArmature never inverts clothing bindposes).
    /// - Pass 1 (after nadena.dev.modular-avatar, before nadena.dev.modular-avatar.late-transform-stages):
    ///   Skeleton deformation on the unified post-MA skeleton (ScaleProxy stacking + _BodyStudioScale for
    ///   merged clothes, propagating scales, metric offsets, animated curve stacking, direct accessories,
    ///   ViewPosition, PhysBones, and FloorAdjuster prep before late-transform-stages).
    /// - Pass 2 (after nadena.dev.modular-avatar.late-transform-stages, before Sheer Hair / Skin Press / AAO):
    ///   Refresh post-floor matrices, run BodyStudioClothFitPass, bake Layer 3 FX BlendShape curves,
    ///   strip authoring components, and register BodyStudioPreviewFilter.
    /// </summary>
    public sealed class BodyStudioPlugin : Plugin<BodyStudioPlugin>
    {
        public override string QualifiedName => "macaron.lilmcr-body-studio";
        public override string DisplayName => "lilMCR Body Studio";

        private sealed class BodyStudioBuildState
        {
            public MacaronBodyStudio ActiveStudio;
            public Dictionary<Transform, Transform> PreMaBoneMap;
            public BodyBonePassResult BoneResult;
            public HashSet<Transform> ObjectsBeforeMa, RemovedOutfitBones;
        }

        protected override void Configure()
        {
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Body Studio: rest pose", ctx => BodyStudioPosePreview.RestoreRestPoseOnClone(ctx.AvatarRootObject));

            InPhase(BuildPhase.Transforming)
                .AfterPlugin("macaron.lilmcr-eye-ao-guard")
                .BeforePlugin("macaron.lilmcr-menu-studio")
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Body Studio: toggle prep", RunPass0);

            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .BeforePlugin("nadena.dev.modular-avatar.late-transform-stages")
                .Run("lilMCR Body Studio: skeleton deformation", RunPass1);

            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar.late-transform-stages")
                .BeforePlugin("macaron.lilmcr-hair")
                .BeforePlugin("liltoon_MCR.indent")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Body Studio: cloth fit & toggle bake", RunPass2)
                .PreviewingWith(new BodyStudioPreviewFilter());
        }

        private static void RunPass0(BuildContext ctx)
        {
            if (ctx == null || ctx.AvatarRootObject == null) return;

            var studios = ctx.AvatarRootObject.GetComponentsInChildren<MacaronBodyStudio>(true);
            if (studios == null || studios.Length == 0) return;

            MacaronBodyStudio active = BodyStudioBoneResolver.FindActiveStudio(ctx.AvatarRootObject);
            for (int i = 0; i < studios.Length; i++)
            {
                MacaronBodyStudio s = studios[i];
                if (s == null || s == active || !s.enabled || !s.gameObject.activeInHierarchy) continue;
                Debug.LogWarning("[lilMCR Body Studio] Multiple active MacaronBodyStudio components found; ignoring '"
                    + s.name + "'.", s);
            }

            if (active == null)
            {
                // Switched off: do not leave a menu toggle and a synced parameter that drive nothing.
                BodyStudioMenuIntegrator.CleanupInGameToggleSetupInternal(ctx.AvatarRootObject, recordUndo: false);
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var state = ctx.GetState<BodyStudioBuildState>();
            state.ActiveStudio = active;
            BodyStudioToggleBaker.DropJointMoves(active);
            BodyBoneMap preMap = BodyStudioBoneResolver.Resolve(ctx.AvatarRootObject);
            state.PreMaBoneMap = BodyStudioBoneResolver.CapturePreMaSkinBoneMap(ctx.AvatarRootObject, preMap);
            BodyStudioToggleBaker.PrepareToggleTargets(ctx, active, state.PreMaBoneMap);
            if (state.PreMaBoneMap.Count > 0)
            {
                state.RemovedOutfitBones = BodyStudioBoneResolver.CollectRemovedOutfitBones(ctx.AvatarRootObject, preMap);
                state.ObjectsBeforeMa = new HashSet<Transform>(ctx.AvatarRootObject.GetComponentsInChildren<Transform>(true));
            }
            sw.Stop();
            BodyStudioDiagnosticsExporter.RecordPassTiming(ctx.AvatarRootObject, 0, sw.Elapsed.TotalMilliseconds);
        }

        private static void RunPass1(BuildContext ctx)
        {
            if (ctx == null || ctx.AvatarRootObject == null) return;

            var state = ctx.GetState<BodyStudioBuildState>();
            if (state.ActiveStudio == null) return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            BodyStudioBoneResolver.InvalidateCache(ctx.AvatarRootObject);
            HashSet<Transform> passThrough = state.ObjectsBeforeMa != null
                ? FindPassThrough(ctx.AvatarRootObject, state.ObjectsBeforeMa, state.RemovedOutfitBones) : null;
            // The in-game toggle animates only the bones of the avatar, not what hangs on them.
            bool toggle = state.ActiveStudio.toggle != null && state.ActiveStudio.toggle.enabled;
            if (!toggle) BodyStudioBoneResolver.SetPassThrough(passThrough);
            try { state.BoneResult = BodyStudioBonePass.Execute(ctx, state.ActiveStudio, state.PreMaBoneMap, toggle ? passThrough : null); }
            finally { BodyStudioBoneResolver.SetPassThrough(null); }
            sw.Stop();
            BodyStudioDiagnosticsExporter.RecordPassTiming(ctx.AvatarRootObject, 1, sw.Elapsed.TotalMilliseconds);
        }

        /// <summary>
        /// When an outfit is switched on and off, Merge Armature puts an empty object "name$GUID" for each switch between the bone of
        /// the avatar and what it moves there, and leaves merged bones below it that it removes otherwise.
        /// </summary>
        private static HashSet<Transform> FindPassThrough(GameObject avatarRoot, HashSet<Transform> before, HashSet<Transform> removed)
        {
            Type tag = BodyStudioBoneResolver.FindType("nadena.dev.modular_avatar.core.AvatarTagComponent");
            var found = new HashSet<Transform>();
            // Parents come first.
            foreach (Transform t in avatarRoot.GetComponentsInChildren<Transform>(true))
            {
                if (before.Contains(t))
                {
                    if (removed.Contains(t) && found.Contains(t.parent)) found.Add(t);
                    continue;
                }
                int dollar = t.name.Length - 37;
                if (dollar < 0 || IsVirtualScaleBone(t) || t.name[dollar] != '$' || !Guid.TryParseExact(t.name.Substring(dollar + 1), "D", out _)) continue;
                if (Array.TrueForAll(t.GetComponents<Component>(), c => c is Transform || (tag != null && tag.IsInstanceOfType(c)))) found.Add(t);
            }
            // An object of another plugin that moves a mesh is a bone.
            if (found.Count > 0)
                foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    foreach (Transform bone in smr.bones)
                        if (bone != null && !before.Contains(bone)) found.Remove(bone);
            return found;
        }

        private static void RunPass2(BuildContext ctx)
        {
            if (ctx == null || ctx.AvatarRootObject == null) return;

            var state = ctx.GetState<BodyStudioBuildState>();
            if (state.ActiveStudio != null && state.BoneResult != null)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                RefreshMatricesAfterFloor(ctx.AvatarRootObject, state.ActiveStudio, state.BoneResult);
                BindToFloor(state.BoneResult);
#if LILMCR_BODYSTUDIO_DIAG
                Animator diagAnim = state.BoneResult.BoneMap != null && state.BoneResult.BoneMap.Animator != null
                    ? state.BoneResult.BoneMap.Animator
                    : ctx.AvatarRootObject.GetComponent<Animator>();
                BodyStudioBonePass.LogLegDiag("Pass2-AfterFloor", diagAnim, state.BoneResult.BoneMap);
#endif
                List<ClothFitBlendShapeResult> clothShapes = BodyStudioClothFitPass.Execute(ctx, state.ActiveStudio, state.BoneResult);
                BodyStudioToggleBaker.BakeToggleFX(ctx, state.ActiveStudio, clothShapes);
                sw.Stop();
                BodyStudioDiagnosticsExporter.RecordPassTiming(ctx.AvatarRootObject, 2, sw.Elapsed.TotalMilliseconds);
            }

            // Remove editor-only authoring components on build clone so AAO / VRCSDK see a clean hierarchy.
            // Never destroy the shared <AvatarRoot>/lilMCR container.
            foreach (MacaronBodyStudio s in ctx.AvatarRootObject.GetComponentsInChildren<MacaronBodyStudio>(true))
            {
                if (s == null) continue;
                GameObject go = s.gameObject;
                Object.DestroyImmediate(s);
                if (go != ctx.AvatarRootObject
                    && go.name != MacaronContainer.RootName
                    && go.transform.childCount == 0
                    && go.GetComponents<Component>().Length == 1)
                {
                    Object.DestroyImmediate(go);
                }
            }
        }

        // The Floor Adjuster of Modular Avatar moves the hips after pass 1 bound the Animator.
        private static void BindToFloor(BodyBonePassResult result)
        {
            Animator anim = result.BoneMap != null ? result.BoneMap.Animator : null;
            if (anim == null || anim.avatar == null || result.BoneMap.Hips == null || result.BoundHipsPosition == null) return;
            if (result.BoneMap.Hips.localPosition == result.BoundHipsPosition.Value) return;
            BodyStudioBonePass.BindToCurrentPose(anim, anim.avatar);
        }

        internal static bool IsVirtualScaleBone(Transform t)
        {
            if (t == null) return false;
            return t.name == "ScaleProxy"
                || t.name.Contains("ScaleProxy")
                || t.name.Contains("ScaleAdjuster")
                || t.name.EndsWith("_BodyStudioScale", StringComparison.Ordinal);
        }

        /// <summary>
        /// Updates PreWorldMatrices / PostWorldMatrices after nadena.dev.modular-avatar.late-transform-stages
        /// (MA FloorAdjusterPass) has executed between Pass 1 and Pass 2.
        /// </summary>
        private static void RefreshMatricesAfterFloor(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyBonePassResult boneResult)
        {
            if (avatarRoot == null || boneResult == null) return;
            bool toggleMode = studio != null && studio.toggle != null && studio.toggle.enabled
                && BodyStudioMenuIntegrator.IsModularAvatarAvailable;

            float toggleFloorShiftY = 0f;
            Transform floorPivot = null;
            if (toggleMode && boneResult.BoneMap != null && boneResult.BoneMap.Hips != null
                && boneResult.PreWorldMatrices.TryGetValue(boneResult.BoneMap.Hips, out Matrix4x4 preHips))
            {
                toggleFloorShiftY = boneResult.BoneMap.Hips.position.y - preHips.GetColumn(3).y;
                floorPivot = BodyStudioBoneResolver.FindFloorShiftPivot(avatarRoot, boneResult.BoneMap);
            }

            RefreshSubtreeMatrices(avatarRoot.transform, toggleMode, toggleFloorShiftY, floorPivot, boneResult);

            if (!toggleMode && studio != null && studio.protection != null && studio.protection.syncConstraintsAndContacts)
            {
                BodyStudioBonePass.ApplyPostFloorConstraintSync(avatarRoot, boneResult);
            }
        }

        private static void RefreshSubtreeMatrices(
            Transform current,
            bool toggleMode,
            float toggleFloorShiftY,
            Transform floorPivot,
            BodyBonePassResult boneResult)
        {
            if (current == null) return;
            bool isVirtualScale = IsVirtualScaleBone(current);
            bool inToggleFloorSubtree = toggleMode
                && Mathf.Abs(toggleFloorShiftY) > 1e-6f
                && floorPivot != null
                && (current == floorPivot || current.IsChildOf(floorPivot));

            if (!boneResult.PreWorldMatrices.ContainsKey(current))
            {
                Transform parent = current.parent;
                if (parent != null && boneResult.PreWorldMatrices.TryGetValue(parent, out Matrix4x4 parentPre))
                {
                    boneResult.PreWorldMatrices[current] = isVirtualScale
                        ? parentPre * Matrix4x4.Rotate(current.localRotation)
                        : parentPre * Matrix4x4.TRS(current.localPosition, current.localRotation, current.localScale);
                }
                else
                {
                    boneResult.PreWorldMatrices[current] = current.localToWorldMatrix;
                }
            }
            else if (inToggleFloorSubtree)
            {
                boneResult.PreWorldMatrices[current] = Matrix4x4.Translate(new Vector3(0f, toggleFloorShiftY, 0f))
                    * boneResult.PreWorldMatrices[current];
            }

            if (!toggleMode)
            {
                // Non-toggle mode: live hierarchy after late-transform-stages reflects ScaleProxy / _BodyStudioScale + FloorAdjuster
                boneResult.PostWorldMatrices[current] = current.localToWorldMatrix;
            }
            else
            {
                if (!boneResult.PostWorldMatrices.ContainsKey(current))
                {
                    Transform parent = current.parent;
                    if (parent != null && boneResult.PostWorldMatrices.TryGetValue(parent, out Matrix4x4 parentPost))
                    {
                        boneResult.PostWorldMatrices[current] = isVirtualScale
                            ? parentPost * Matrix4x4.Scale(current.localScale)
                            : parentPost * Matrix4x4.TRS(current.localPosition, current.localRotation, current.localScale);
                    }
                    else
                    {
                        boneResult.PostWorldMatrices[current] = current.localToWorldMatrix;
                    }
                }
                else if (inToggleFloorSubtree)
                {
                    boneResult.PostWorldMatrices[current] = Matrix4x4.Translate(new Vector3(0f, toggleFloorShiftY, 0f))
                        * boneResult.PostWorldMatrices[current];
                }
            }

            for (int i = 0; i < current.childCount; i++)
                RefreshSubtreeMatrices(current.GetChild(i), toggleMode, toggleFloorShiftY, floorPivot, boneResult);
        }
    }
}
