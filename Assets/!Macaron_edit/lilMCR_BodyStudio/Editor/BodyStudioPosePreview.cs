using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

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
                // Mark pose preview active BEFORE sampling so BodyStudioPreviewFilter freezes rest-pose meshes
                // and BodyStudioBoneResolver is never polluted by the posed bones.
                BodyStudioPreviewState.SetPosePreviewActive(true);
                if (!AnimationMode.InAnimationMode())
                {
                    AnimationMode.StartAnimationMode();
                }
                s_ownsAnimationMode = true;
            }

            s_targetAvatar = avatarRoot;
            s_activeKind = kind;
            s_activeClip = clip;
            s_normalizedTime = Mathf.Clamp01(normalizedTime);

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
            SceneView.RepaintAll();
            return true;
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

            if (wasActive)
            {
                BodyStudioPreviewState.SetPosePreviewActive(false);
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
