using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace lilMCR.BodyStudio
{
    internal enum BodyStudioPoseKind
    {
        Rest = 0,
        Idle = 1,
        Crouch = 2,
        Prone = 3,
        Custom = 4,
    }

    /// <summary>
    /// Non-destructive edit-time pose preview using Unity's AnimationMode.
    /// Dynamically locates VRCSDK's vrc_AvatarV3LocomotionLayer clips in the user's project without bundling
    /// any VRCSDK assets, and hides built-in pose buttons automatically when the SDK is absent.
    /// Guarantees 100% T/A rest-pose restoration on Stop, window close, Play Mode entry, and Domain Reload.
    /// </summary>
    [InitializeOnLoad]
    internal static class BodyStudioPosePreview
    {
        private static bool s_clipsLoaded;
        private static AnimationClip s_idleClip;
        private static AnimationClip s_crouchClip;
        private static AnimationClip s_proneClip;

        private static bool s_ownsAnimationMode;
        private static GameObject s_targetAvatar;
        private static AnimationClip s_activeClip;
        private static BodyStudioPoseKind s_activeKind = BodyStudioPoseKind.Rest;
        private static float s_normalizedTime;

        private struct RestTransformSnapshot
        {
            public Transform Tf;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
            public Vector3 LocalScale;
        }

        private static readonly List<RestTransformSnapshot> s_restBackups = new List<RestTransformSnapshot>();
        private static readonly Dictionary<Transform, RestTransformSnapshot> s_restByTf = new Dictionary<Transform, RestTransformSnapshot>();
        private static readonly Dictionary<Transform, RestTransformSnapshot> s_restLocalByTf = new Dictionary<Transform, RestTransformSnapshot>();
        private static readonly Dictionary<Transform, Matrix4x4> s_restWorldByTf = new Dictionary<Transform, Matrix4x4>();
        private static readonly Dictionary<Transform, Matrix4x4> s_deformedRestWorldByTf = new Dictionary<Transform, Matrix4x4>();
        private static readonly Dictionary<Transform, Matrix4x4> s_postRestWorldByTf = new Dictionary<Transform, Matrix4x4>();
        private static List<BodyBoneTransformTarget> s_cachedBoneTargets;
        private static List<Transform> s_maSourceBones;
        private static BodyBoneMap s_cachedBoneMap;
        private static int s_restPoseRevision;
        private static bool s_suppressStateCallback;

        internal static GameObject ActiveAvatar => IsActive ? s_targetAvatar : null;
        internal static int RestPoseRevision => s_restPoseRevision;
        internal static float FloorDeltaY => s_floorDeltaY;
        internal static IReadOnlyDictionary<Transform, Matrix4x4> RestWorldMatrices => s_restWorldByTf;
        internal static IReadOnlyDictionary<Transform, Matrix4x4> DeformedRestWorldMatrices => s_deformedRestWorldByTf;
        internal static IReadOnlyDictionary<Transform, Matrix4x4> PostRestWorldMatrices => s_postRestWorldByTf;
        internal static List<BodyBoneTransformTarget> BoneTargets => s_cachedBoneTargets;
        private static Transform s_hipsBone;
        private static Transform s_floorPivot;
        private static Vector3 s_floorPivotRestWorldPos;
        private static float s_floorDeltaY;
        private static float s_overallHeight = 1f;
        private static readonly object s_hairPauseOwner = "Body Studio Pose";
        private static bool s_hairPauseHeld;

        public static bool IsActive => s_ownsAnimationMode && s_activeClip != null && s_targetAvatar != null;
        public static BodyStudioPoseKind ActiveKind => IsActive ? s_activeKind : BodyStudioPoseKind.Rest;
        public static AnimationClip ActiveClip => IsActive ? s_activeClip : null;
        public static float NormalizedTime => s_normalizedTime;
        public static bool HasBuiltInIdle => EnsureClipsLoaded() && s_idleClip != null;
        public static bool HasBuiltInCrouch => EnsureClipsLoaded() && s_crouchClip != null;
        public static bool HasBuiltInProne => EnsureClipsLoaded() && s_proneClip != null;
        public static bool HasAnyBuiltInClips => HasBuiltInIdle || HasBuiltInCrouch || HasBuiltInProne;

        static BodyStudioPosePreview()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting -= Stop;
            EditorApplication.quitting += Stop;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.projectChanged -= InvalidateClipCache;
            EditorApplication.projectChanged += InvalidateClipCache;
            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            PrefabStage.prefabSaving -= OnPrefabSaving;
            PrefabStage.prefabSaving += OnPrefabSaving;
            BodyStudioPreviewState.StateChanged -= OnPreviewStateChanged;
            BodyStudioPreviewState.StateChanged += OnPreviewStateChanged;
        }

        private static void OnPreviewStateChanged()
        {
            if (s_suppressStateCallback || !IsActive || s_targetAvatar == null || s_activeClip == null)
                return;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            // Recompute deformed rest matrices & bone targets from clean T/A rest transforms so dragging Body Studio
            // sliders while Pose Preview is active updates the posed avatar live without accumulating drift.
            RestoreRestTransformsOnly();
            RebuildTargetsFromCleanRest(s_targetAvatar);

            float len = Mathf.Max(0f, s_activeClip.length);
            float t = len > 0f ? s_normalizedTime * len : 0f;
            AnimationMode.BeginSampling();
            try
            {
                AnimationMode.SampleAnimationClip(s_targetAvatar, s_activeClip, t);
            }
            finally
            {
                AnimationMode.EndSampling();
            }
            ApplyRigidBoneDeltasOnPose(s_targetAvatar);
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            if (IsActive || s_ownsAnimationMode || BodyStudioPreviewState.IsPosePreviewActive)
                Stop();
        }

        private static void OnPrefabSaving(GameObject prefabContentsRoot)
        {
            if (IsActive || s_ownsAnimationMode || BodyStudioPreviewState.IsPosePreviewActive)
                Stop();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
                Stop();
        }

        public static void InvalidateClipCache()
        {
            s_clipsLoaded = false;
            s_idleClip = null;
            s_crouchClip = null;
            s_proneClip = null;
        }

        public static AnimationClip GetBuiltInClip(BodyStudioPoseKind kind)
        {
            if (!EnsureClipsLoaded()) return null;
            switch (kind)
            {
                case BodyStudioPoseKind.Idle: return s_idleClip;
                case BodyStudioPoseKind.Crouch: return s_crouchClip;
                case BodyStudioPoseKind.Prone: return s_proneClip;
                default: return null;
            }
        }

        public static bool StartBuiltIn(GameObject avatarRoot, BodyStudioPoseKind kind)
        {
            AnimationClip clip = GetBuiltInClip(kind);
            if (clip == null) return false;
            return Sample(avatarRoot, kind, clip, 0f);
        }

        public static bool Sample(GameObject avatarRoot, BodyStudioPoseKind kind, AnimationClip clip, float normalizedTime)
        {
            if (avatarRoot == null || clip == null || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Stop();
                return false;
            }

            if (s_targetAvatar != null && s_targetAvatar != avatarRoot)
            {
                Stop();
            }

            if (!s_ownsAnimationMode)
            {
                // Capture clean T/A rest-pose bone deltas BEFORE starting AnimationMode so posed bones never pollute
                // BodyStudioBoneResolver and BodyStudioPreviewFilter can bind deformed rest meshes to shifted joint pivots.
                s_targetAvatar = avatarRoot;
                CaptureRestPoseAndDeltas(avatarRoot);
                if (!s_hairPauseHeld)
                {
                    MacaronHairPreviewPause.Acquire(s_hairPauseOwner, out _);
                    s_hairPauseHeld = true;
                }
                s_suppressStateCallback = true;
                try
                {
                    BodyStudioPreviewState.SetPosePreviewActive(true);
                }
                finally
                {
                    s_suppressStateCallback = false;
                }
                if (!AnimationMode.InAnimationMode())
                {
                    AnimationMode.StartAnimationMode();
                }
                s_ownsAnimationMode = true;
            }
            else if (s_activeClip != null && s_activeClip != clip)
            {
                // Reset AnimationMode-driven properties from the previous clip without toggling IsPosePreviewActive.
                if (AnimationMode.InAnimationMode())
                    AnimationMode.StopAnimationMode();
                AnimationMode.StartAnimationMode();
            }

            s_targetAvatar = avatarRoot;
            s_activeKind = kind;
            s_activeClip = clip;
            s_normalizedTime = Mathf.Clamp01(normalizedTime);

            // Reset backed-up transforms to clean T/A rest pose before each sample so clips without
            // Hips/RootT curves never accumulate position or floor-shift drift when scrubbing.
            RestoreRestTransformsOnly();

            float len = Mathf.Max(0f, clip.length);
            float t = len > 0f ? s_normalizedTime * len : 0f;
            AnimationMode.BeginSampling();
            try
            {
                AnimationMode.SampleAnimationClip(avatarRoot, clip, t);
            }
            finally
            {
                AnimationMode.EndSampling();
            }
            ApplyRigidBoneDeltasOnPose(avatarRoot);
            SceneView.RepaintAll();
            return true;
        }

        private static void CaptureRestPoseAndDeltas(GameObject avatarRoot)
        {
            s_restBackups.Clear();
            s_restByTf.Clear();
            s_restWorldByTf.Clear();
            s_restLocalByTf.Clear();
            s_deformedRestWorldByTf.Clear();
            s_postRestWorldByTf.Clear();
            s_cachedBoneTargets = null;
            s_maSourceBones = null;
            s_cachedBoneMap = null;
            s_hipsBone = null;
            s_floorPivot = null;
            s_floorDeltaY = 0f;
            s_overallHeight = 1f;

            // Snapshot clean T/A world matrices for every transform under avatarRoot so 2D & 3D pose previews can map
            // Modular Avatar MergeArmature / BoneProxy outfits and deformed rest meshes onto the live posed skeleton.
            foreach (Transform tf in avatarRoot.GetComponentsInChildren<Transform>(true))
            {
                if (tf == null) continue;
                s_restWorldByTf[tf] = tf.localToWorldMatrix;
                s_restLocalByTf[tf] = Snapshot(tf);
            }
            foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.bones == null) continue;
                Transform[] bones = smr.bones;
                for (int b = 0; b < bones.Length; b++)
                {
                    Transform bt = bones[b];
                    if (bt != null && !s_restWorldByTf.ContainsKey(bt))
                        s_restWorldByTf[bt] = bt.localToWorldMatrix;
                }
            }

            RebuildTargetsFromCleanRest(avatarRoot);
        }

        private static void RebuildTargetsFromCleanRest(GameObject avatarRoot)
        {
            s_deformedRestWorldByTf.Clear();
            s_postRestWorldByTf.Clear();
            s_cachedBoneTargets = null;
            s_maSourceBones = null;
            s_cachedBoneMap = null;
            s_hipsBone = null;
            s_floorPivot = null;
            s_floorDeltaY = 0f;
            s_overallHeight = 1f;
            unchecked { s_restPoseRevision++; }
            if (s_restPoseRevision == 0) s_restPoseRevision = 1;

            BodyStudioDraft draft = BodyStudioPreviewState.GetDraftOverrideFor(avatarRoot);
            MacaronBodyStudio studio = null;
            if (draft == null)
            {
                Transform t = MacaronContainer.FindBodyStudio(avatarRoot);
                studio = t != null ? t.GetComponent<MacaronBodyStudio>() : avatarRoot.GetComponentInChildren<MacaronBodyStudio>(true);
            }
            if (draft == null && studio == null)
            {
                foreach (var kv in s_restWorldByTf)
                {
                    s_deformedRestWorldByTf[kv.Key] = kv.Value;
                    s_postRestWorldByTf[kv.Key] = kv.Value;
                }
                return;
            }

            BodyMainParams main = draft != null ? draft.main : studio.main;
            BodyFineParams fine = draft != null ? draft.fine : studio.fine;
            BodyProtectionSettings prot = (draft != null ? draft.protection : studio.protection) ?? BodyProtectionSettings.Default();
            main.Clamp();
            fine.Clamp();
            prot.Clamp();
            s_overallHeight = main.overallHeight;

            BodyBoneMap map = BodyStudioBoneResolver.Resolve(avatarRoot);
            if (!map.IsHumanoid)
            {
                foreach (var kv in s_restWorldByTf)
                {
                    s_deformedRestWorldByTf[kv.Key] = kv.Value;
                    s_postRestWorldByTf[kv.Key] = kv.Value;
                }
                return;
            }
            s_cachedBoneMap = map;
            s_hipsBone = map.Hips;
            s_cachedBoneTargets = BodyStudioBoneResolver.ComputePreviewTargets(avatarRoot, map, in main, in fine, prot);
            s_maSourceBones = BodyStudioBoneResolver.CollectModularAvatarSourceBones(avatarRoot, map);
            if (s_maSourceBones != null && s_maSourceBones.Count > 1)
            {
                Transform rootTf = avatarRoot.transform;
                s_maSourceBones.Sort((a, b) => GetDepth(a, rootTf).CompareTo(GetDepth(b, rootTf)));
            }

            var floor = BodyStudioBoneResolver.PreviewFloor(avatarRoot, BodyStudioBoneResolver.FloorMarkers(avatarRoot));
            BodyStudioBoneResolver.ComputePrePostBoneMatricesInternal(
                avatarRoot, map, in main, in fine, in prot,
                out _, out Dictionary<Transform, Matrix4x4> computedPostRest, out float yBefore, out float yAfter, floor, s_cachedBoneTargets);
            if (computedPostRest != null)
            {
                foreach (var kv in computedPostRest)
                    s_postRestWorldByTf[kv.Key] = kv.Value;
            }

            s_floorDeltaY = floor.FloorDeltaY(prot, yBefore, yAfter);
            s_floorPivot = BodyStudioBoneResolver.FindFloorShiftPivot(avatarRoot, map);
            s_floorPivotRestWorldPos = s_floorPivot != null
                ? (s_restWorldByTf.TryGetValue(s_floorPivot, out Matrix4x4 fpW) ? (Vector3)fpW.GetColumn(3) : s_floorPivot.position)
                : Vector3.zero;

            if (s_cachedBoneTargets != null)
            {
                for (int i = 0; i < s_cachedBoneTargets.Count; i++)
                    BackupRestTransform(s_cachedBoneTargets[i].Bone);
            }
            BackupRestTransform(s_hipsBone);
            BackupRestTransform(s_floorPivot);
            if (s_maSourceBones != null)
            {
                for (int i = 0; i < s_maSourceBones.Count; i++)
                    BackupRestTransform(s_maSourceBones[i]);
            }

            // Temporarily evaluate rigid-only rest transforms on the clean T/A pose to capture exact deformed joint
            // rest world matrices (W_tilde_rest), then restore clean T/A transforms before AnimationMode sampling.
            ApplyRigidBoneDeltasOnPose(avatarRoot);
            foreach (var kv in s_restWorldByTf)
            {
                if (kv.Key != null)
                {
                    Matrix4x4 defW = kv.Key.localToWorldMatrix;
                    s_deformedRestWorldByTf[kv.Key] = defW;
                    if (!s_postRestWorldByTf.ContainsKey(kv.Key))
                        s_postRestWorldByTf[kv.Key] = defW;
                }
            }
            RestoreRestTransformsOnly();
        }

        private static int GetDepth(Transform tf, Transform root)
        {
            int d = 0;
            for (Transform cur = tf; cur != null && cur != root; cur = cur.parent)
                d++;
            return d;
        }

        private static void BackupRestTransform(Transform tf)
        {
            if (tf == null || s_restByTf.ContainsKey(tf)) return;
            RestTransformSnapshot snap = Snapshot(tf);
            s_restBackups.Add(snap);
            s_restByTf[tf] = snap;
        }

        private static RestTransformSnapshot Snapshot(Transform tf)
        {
            return new RestTransformSnapshot
            {
                Tf = tf,
                LocalPos = tf.localPosition,
                LocalRot = tf.localRotation,
                LocalScale = tf.localScale,
            };
        }

        /// <summary>
        /// A manual bake clones the avatar as it stands in the scene, with the pose and the rigid part of the deformation.
        /// Gives such a clone its rest pose back; any other avatar stays untouched.
        /// </summary>
        internal static void RestoreRestPoseOnClone(GameObject clone)
        {
            if (!IsActive || clone == null || clone == s_targetAvatar) return;
            var changes = new List<(Transform tf, RestTransformSnapshot rest)>();
            if (!CollectPoseChanges(s_targetAvatar.transform, clone.transform, changes)) return;
            for (int i = 0; i < changes.Count; i++)
            {
                changes[i].tf.localPosition = changes[i].rest.LocalPos;
                changes[i].tf.localRotation = changes[i].rest.LocalRot;
                changes[i].tf.localScale = changes[i].rest.LocalScale;
            }
        }

        // False when copy is not a clone of posed. Earlier passes may have removed or added objects.
        private static bool CollectPoseChanges(Transform posed, Transform copy, List<(Transform, RestTransformSnapshot)> changes)
        {
            int at = 0;
            for (int i = 0; i < copy.childCount; i++)
            {
                Transform c = copy.GetChild(i);
                int match = at;
                while (match < posed.childCount && (posed.GetChild(match).name != c.name
                    || posed.GetChild(match).CompareTag("EditorOnly") != c.CompareTag("EditorOnly"))) match++;
                if (match == posed.childCount) continue;

                at = match + 1;
                Transform p = posed.GetChild(match);
                if (!p.localPosition.Equals(c.localPosition) || !p.localRotation.Equals(c.localRotation) || !p.localScale.Equals(c.localScale))
                    return false;
                if (s_restLocalByTf.TryGetValue(p, out RestTransformSnapshot rest)
                    && (!rest.LocalPos.Equals(p.localPosition) || !rest.LocalRot.Equals(p.localRotation) || !rest.LocalScale.Equals(p.localScale)))
                    changes.Add((c, rest));
                if (!CollectPoseChanges(p, c, changes)) return false;
            }
            return true;
        }

        private static void ApplyRigidBoneDeltasOnPose(GameObject avatarRoot)
        {
            if (s_cachedBoneTargets != null)
            {
                for (int i = 0; i < s_cachedBoneTargets.Count; i++)
                {
                    BodyBoneTransformTarget bt = s_cachedBoneTargets[i];
                    if (bt.Bone == null || !s_restByTf.TryGetValue(bt.Bone, out RestTransformSnapshot rest))
                        continue;

                    if (bt.Bone == s_hipsBone)
                    {
                        if (Mathf.Abs(s_overallHeight - 1f) > 1e-4f)
                        {
                            // Keep posed crouch/prone animation relative to rest height.
                            Vector3 posed = bt.Bone.localPosition;
                            Vector3 offset = posed - rest.LocalPos;
                            bt.Bone.localPosition = rest.LocalPos + bt.LocalPositionDelta + offset * s_overallHeight;
                        }
                        else if (bt.LocalPositionDelta.sqrMagnitude > 1e-12f)
                        {
                            bt.Bone.localPosition += bt.LocalPositionDelta;
                        }
                    }
                    else
                    {
                        // Reset non-Hips localPosition to rest + rigid length delta so rotated hands/fingers never drift.
                        bt.Bone.localPosition = rest.LocalPos + bt.LocalPositionDelta;
                    }

                    // Apply only non-isolated scales directly on live transforms; non-uniform limb thickness scales
                    // on parent bones would shear/stretch rotated child hands and fingers without ScaleProxy nodes.
                    Vector3 propScale = bt.IsIsolatedScale
                        ? (bt.HasPropagatedScale ? bt.PropagatedScaleMultiplier : Vector3.one)
                        : bt.ScaleMultiplier;
                    if ((propScale - Vector3.one).sqrMagnitude > 1e-8f)
                    {
                        bt.Bone.localScale = Vector3.Scale(rest.LocalScale, propScale);
                    }
                    else
                    {
                        bt.Bone.localScale = rest.LocalScale;
                    }
                }
            }

            if (s_floorPivot != null && Mathf.Abs(s_floorDeltaY) > BodyStudioBoneResolver.FloorShiftEpsilon)
            {
                if (s_floorPivot == s_hipsBone)
                    s_floorPivot.position -= new Vector3(0f, s_floorDeltaY, 0f);
                else
                    s_floorPivot.position = s_floorPivotRestWorldPos - new Vector3(0f, s_floorDeltaY, 0f);
            }

            ApplyModularAvatarBindingsOnPose(avatarRoot);
        }

        private static void ApplyModularAvatarBindingsOnPose(GameObject avatarRoot)
        {
            if (avatarRoot == null || s_cachedBoneMap == null || s_maSourceBones == null || s_maSourceBones.Count == 0)
                return;

            var preWorld = new Dictionary<Transform, Matrix4x4>(s_restWorldByTf.Count + 16);
            var propWorld = new Dictionary<Transform, Matrix4x4>(s_restWorldByTf.Count + 16);
            var postWorld = new Dictionary<Transform, Matrix4x4>(s_restWorldByTf.Count + 16);

            foreach (var kv in s_restWorldByTf)
            {
                if (kv.Key == null) continue;
                Matrix4x4 live = kv.Key.localToWorldMatrix;
                preWorld[kv.Key] = kv.Value;
                propWorld[kv.Key] = live;
                postWorld[kv.Key] = live;
            }

            BodyStudioBoneResolver.PropagateModularAvatarBindings(avatarRoot, s_cachedBoneMap, preWorld, propWorld, postWorld, s_cachedBoneTargets, isolatedScales: false);

            // Apply top-down so each outfit bone's parent.worldToLocalMatrix reflects the already-posed parent.
            for (int i = 0; i < s_maSourceBones.Count; i++)
            {
                Transform src = s_maSourceBones[i];
                if (src == null || !postWorld.TryGetValue(src, out Matrix4x4 targetWorld)) continue;
                ApplyLocalFromWorld(src, targetWorld);
            }
        }

        private static void ApplyLocalFromWorld(Transform tf, Matrix4x4 targetWorld)
        {
            Matrix4x4 parentInv = tf.parent != null ? tf.parent.worldToLocalMatrix : Matrix4x4.identity;
            Matrix4x4 local = parentInv * targetWorld;
            tf.localPosition = local.GetColumn(3);
            Vector3 c0 = local.GetColumn(0);
            Vector3 c1 = local.GetColumn(1);
            Vector3 c2 = local.GetColumn(2);
            float sx = c0.magnitude;
            float sy = c1.magnitude;
            float sz = c2.magnitude;
            if (sx <= 1e-6f || sy <= 1e-6f || sz <= 1e-6f) return;
            if (Vector3.Dot(Vector3.Cross(c0, c1), c2) < 0f)
                sx = -sx;
            Vector3 fwd = c2 / sz;
            Vector3 up = c1 / sy;
            if (Mathf.Abs(Vector3.Dot(fwd, up)) < 0.9999f)
                tf.localRotation = Quaternion.LookRotation(fwd, up);
            tf.localScale = new Vector3(sx, sy, sz);
        }

        private static void RestoreRestTransformsOnly()
        {
            for (int i = 0; i < s_restBackups.Count; i++)
            {
                RestTransformSnapshot snap = s_restBackups[i];
                if (snap.Tf == null) continue;
                snap.Tf.localPosition = snap.LocalPos;
                snap.Tf.localRotation = snap.LocalRot;
                snap.Tf.localScale = snap.LocalScale;
            }
        }

        private static void RestoreRestBackups()
        {
            RestoreRestTransformsOnly();
            s_restBackups.Clear();
            s_restByTf.Clear();
            s_restWorldByTf.Clear();
            s_restLocalByTf.Clear();
            s_deformedRestWorldByTf.Clear();
            s_postRestWorldByTf.Clear();
            s_cachedBoneTargets = null;
            s_maSourceBones = null;
            s_cachedBoneMap = null;
            s_hipsBone = null;
            s_floorPivot = null;
            s_floorDeltaY = 0f;
            s_overallHeight = 1f;
        }

        public static void Stop()
        {
            bool wasActive = s_ownsAnimationMode || BodyStudioPreviewState.IsPosePreviewActive;
            s_targetAvatar = null;
            s_activeClip = null;
            s_activeKind = BodyStudioPoseKind.Rest;
            s_normalizedTime = 0f;

            if (s_ownsAnimationMode)
            {
                s_ownsAnimationMode = false;
                if (AnimationMode.InAnimationMode())
                {
                    AnimationMode.StopAnimationMode();
                }
            }

            RestoreRestBackups();

            if (s_hairPauseHeld)
            {
                MacaronHairPreviewPause.Release(s_hairPauseOwner, out _);
                s_hairPauseHeld = false;
            }

            if (wasActive)
            {
                s_suppressStateCallback = true;
                try
                {
                    BodyStudioPreviewState.SetPosePreviewActive(false);
                }
                finally
                {
                    s_suppressStateCallback = false;
                }
                SceneView.RepaintAll();
            }
        }

        private static bool EnsureClipsLoaded()
        {
            if (s_clipsLoaded) return s_idleClip != null || s_crouchClip != null || s_proneClip != null;
            s_clipsLoaded = true;

            string[] guids = AssetDatabase.FindAssets("vrc_AvatarV3LocomotionLayer t:AnimatorController");
            if (guids == null || guids.Length == 0) return false;

            for (int g = 0; g < guids.Length; g++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[g]);
                var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
                if (ctrl == null || ctrl.layers == null) continue;

                for (int l = 0; l < ctrl.layers.Length; l++)
                {
                    AnimatorStateMachine sm = ctrl.layers[l]?.stateMachine;
                    if (sm == null) continue;
                    ScanStateMachine(sm, 0);
                }

                if (s_idleClip != null && s_crouchClip != null && s_proneClip != null)
                    break;
            }
            return s_idleClip != null || s_crouchClip != null || s_proneClip != null;
        }

        private static void ScanStateMachine(AnimatorStateMachine sm, int depth)
        {
            if (sm == null || depth > 4) return;
            ChildAnimatorState[] states = sm.states;
            if (states != null)
            {
                for (int i = 0; i < states.Length; i++)
                {
                    AnimatorState st = states[i].state;
                    if (st == null || st.motion == null) continue;
                    string n = (st.name ?? string.Empty).ToLowerInvariant();
                    if (s_idleClip == null && (n.Contains("standing") || n.Contains("idle")))
                        s_idleClip = FindFirstClip(st.motion, 0);
                    else if (s_crouchClip == null && n.Contains("crouch"))
                        s_crouchClip = FindFirstClip(st.motion, 0);
                    else if (s_proneClip == null && n.Contains("prone"))
                        s_proneClip = FindFirstClip(st.motion, 0);
                }
            }

            ChildAnimatorStateMachine[] subs = sm.stateMachines;
            if (subs != null)
            {
                for (int i = 0; i < subs.Length; i++)
                    ScanStateMachine(subs[i].stateMachine, depth + 1);
            }
        }

        private static AnimationClip FindFirstClip(Motion motion, int depth)
        {
            if (motion == null || depth > 4) return null;
            if (motion is AnimationClip clip) return clip;
            if (motion is BlendTree bt && bt.children != null)
            {
                // Prefer a standing/idle-named child first, else the first valid AnimationClip.
                AnimationClip fallback = null;
                ChildMotion[] children = bt.children;
                for (int i = 0; i < children.Length; i++)
                {
                    AnimationClip candidate = FindFirstClip(children[i].motion, depth + 1);
                    if (candidate == null) continue;
                    if (fallback == null) fallback = candidate;
                    string cn = (candidate.name ?? string.Empty).ToLowerInvariant();
                    if (cn.Contains("idle") || cn.Contains("still")) return candidate;
                }
                return fallback;
            }
            return null;
        }
    }
}
