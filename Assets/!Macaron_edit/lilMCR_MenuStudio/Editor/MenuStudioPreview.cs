using System;
using System.Collections.Generic;
using System.Reflection;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Scene preview while Menu Studio's preview mode is on.
    /// - MA toggles: MA already previews a menu item's "Default" state, so preview flips that flag on the clicked item
    ///   (and clears it on the others that share its parameter). Every flag is put back when preview ends.
    /// - Menu Studio's own animations (Radial, 2D stick, Cycle): sampled with AnimationMode, never saved.
    /// </summary>
    internal static class MSPreview
    {
        static readonly Dictionary<ModularAvatarMenuItem, bool> s_saved = new Dictionary<ModularAvatarMenuItem, bool>();
        static GameObject s_sampleRoot;
        static AnimationClip s_clip;
        static float s_time;

        /// <summary>Raised after preview ended for any reason (the window turns its preview switch off).</summary>
        public static event Action Ended;

        static MSPreview()
        {
            AssemblyReloadEvents.beforeAssemblyReload += EndAll;
            EditorApplication.quitting += EndAll;
            // the preview values must never be saved with the scene
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += (scene, path) => EndAll();
            // Play Mode without a domain reload (Gesture Manager, Av3Emulator) would otherwise keep the flipped defaults.
            EditorApplication.playModeStateChanged += state => { if (state == PlayModeStateChange.ExitingEditMode) EndAll(); };
        }

        /// <summary>
        /// Upload / build guard. The SDK may build a copy of the avatar made before this runs,
        /// so the original Default flags are written onto the copy too (matched by hierarchy path), then preview ends.
        /// </summary>
        internal static void RestoreOnBuild(GameObject built)
        {
            if (built != null && s_saved.Count > 0)
            {
                foreach (var kv in s_saved)
                {
                    var item = kv.Key;
                    if (item == null) continue;
                    var desc = item.GetComponentInParent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                    if (desc == null || desc.gameObject == built) continue;
                    string rel = RelativePath(desc.transform, item.transform);
                    if (rel == null) continue;
                    var t = rel.Length == 0 ? built.transform : built.transform.Find(rel);
                    if (t == null) continue;
                    var src = item.GetComponents<ModularAvatarMenuItem>();
                    var dst = t.GetComponents<ModularAvatarMenuItem>();
                    int idx = Array.IndexOf(src, item);
                    if (idx >= 0 && idx < dst.Length) dst[idx].isDefault = kv.Value;
                }
            }
            EndAll();
        }

        static string RelativePath(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (var c = t; c != null; c = c.parent)
            {
                if (c == root) { parts.Reverse(); return string.Join("/", parts.ToArray()); }
                parts.Add(c.name);
            }
            return null;
        }

        public static bool Active { get { return s_saved.Count > 0 || s_restore.Count > 0 || AnimationMode.InAnimationMode(); } }

        // ---- direct preview of Menu Studio's own drives ----
        // Sampling a clip on the avatar root goes through its humanoid Animator, which forces the default muscle pose
        // (the avatar sinks into the floor). So only the driven values are set, each one's original kept for restoring.
        static readonly Dictionary<string, Action> s_restore = new Dictionary<string, Action>();

        static void Keep(string key, Action restore) { if (!s_restore.ContainsKey(key)) s_restore[key] = restore; }

        /// <summary>Shows the drives at the given values on the avatar (nothing is recorded or saved).</summary>
        public static void ApplyDrives(IList<MSDrive> drives, Func<MSDrive, Vector4> valueOf)
        {
            if (drives == null) return;
            foreach (var d in drives)
            {
                if (d == null || d.target == null) continue;
                Vector4 v = valueOf(d);
                var go = d.target;
                var t = go.transform;
                string key = go.GetInstanceID() + "|" + (int)d.kind + "|" + d.property;
                switch (d.kind)
                {
                    case MSDriveKind.ObjectActive:
                    {
                        bool was = go.activeSelf;
                        Keep(key, () => { if (go != null) go.SetActive(was); });
                        go.SetActive(v.x > 0.5f);
                        break;
                    }
                    case MSDriveKind.BlendShape:
                    {
                        var smr = go.GetComponent<SkinnedMeshRenderer>();
                        if (smr == null || smr.sharedMesh == null) break;
                        int i = smr.sharedMesh.GetBlendShapeIndex(d.property);
                        if (i < 0) break;
                        float was = smr.GetBlendShapeWeight(i);
                        Keep(key, () => { if (smr != null) smr.SetBlendShapeWeight(i, was); });
                        smr.SetBlendShapeWeight(i, v.x);
                        break;
                    }
                    case MSDriveKind.MaterialFloat:
                    case MSDriveKind.MaterialColor:
                    {
                        // a property block shows the value without touching the material asset
                        var r = go.GetComponent<Renderer>();
                        if (r == null || string.IsNullOrEmpty(d.property)) break;
                        var was = new MaterialPropertyBlock();
                        r.GetPropertyBlock(was);
                        Keep(go.GetInstanceID() + "|mpb", () => { if (r != null) r.SetPropertyBlock(was.isEmpty ? null : was); });
                        var mpb = new MaterialPropertyBlock();
                        r.GetPropertyBlock(mpb);
                        if (d.kind == MSDriveKind.MaterialFloat) mpb.SetFloat(d.property, v.x);
                        else mpb.SetColor(d.property, new Color(v.x, v.y, v.z, v.w));
                        r.SetPropertyBlock(mpb);
                        break;
                    }
                    case MSDriveKind.LocalPosition:
                    {
                        Vector3 was = t.localPosition;
                        Keep(key, () => { if (t != null) t.localPosition = was; });
                        t.localPosition = v;
                        break;
                    }
                    case MSDriveKind.LocalRotation:
                    {
                        Quaternion was = t.localRotation;
                        Keep(key, () => { if (t != null) t.localRotation = was; });
                        t.localEulerAngles = v;
                        break;
                    }
                    case MSDriveKind.LocalScale:
                    {
                        Vector3 was = t.localScale;
                        Keep(key, () => { if (t != null) t.localScale = was; });
                        t.localScale = v;
                        break;
                    }
                }
            }
            SceneView.RepaintAll();
        }

        /// <summary>Is this toggle on in the preview (its Default flag).</summary>
        public static bool IsOn(ModularAvatarMenuItem item)
        {
            return item != null && item.isDefault;
        }

        public static void SetToggle(ModularAvatarMenuItem item, bool on, VRC.SDK3.Avatars.Components.VRCAvatarDescriptor avatar)
        {
            if (item == null || item.Control == null) return;
            string param = item.Control.parameter != null ? item.Control.parameter.name : "";
            if (on && !string.IsNullOrEmpty(param) && avatar != null)
            {
                // Same parameter = exclusive group: only one may be the default.
                foreach (var other in avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                {
                    if (other == item || other.Control == null || other.Control.parameter == null || other.Control.parameter.name != param) continue;
                    Set(other, false);
                }
            }
            Set(item, on);
        }

        static void Set(ModularAvatarMenuItem item, bool value)
        {
            if (item.isDefault == value) return;
            if (!s_saved.ContainsKey(item)) s_saved[item] = item.isDefault;
            item.isDefault = value;
            EditorUtility.SetDirty(item);
            SceneView.RepaintAll();
        }

        /// <summary>Plays one of Menu Studio's own clips on the avatar at a time (0..1).</summary>
        public static void Sample(GameObject avatarRoot, AnimationClip clip, float time)
        {
            if (avatarRoot == null || clip == null) return;
            if (s_clip != null && s_clip != clip) UnityEngine.Object.DestroyImmediate(s_clip);
            s_sampleRoot = avatarRoot;
            s_clip = clip;
            s_time = time;
            if (!AnimationMode.InAnimationMode()) AnimationMode.StartAnimationMode();
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(s_sampleRoot, s_clip, s_time * MSAnim.ClipLength);
            AnimationMode.EndSampling();
            SceneView.RepaintAll();
        }

        public static void StopSampling()
        {
            if (s_restore.Count > 0)
            {
                foreach (var undo in s_restore.Values) { try { undo(); } catch (Exception) { } }
                s_restore.Clear();
            }
            if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            if (s_clip != null) UnityEngine.Object.DestroyImmediate(s_clip);
            s_clip = null;
            s_sampleRoot = null;
            SceneView.RepaintAll();
        }

        /// <summary>Puts every flipped Default flag back and stops sampling.</summary>
        public static void EndAll()
        {
            foreach (var kv in s_saved)
            {
                if (kv.Key == null) continue;
                kv.Key.isDefault = kv.Value;
                EditorUtility.SetDirty(kv.Key);
            }
            bool had = s_saved.Count > 0 || s_restore.Count > 0 || AnimationMode.InAnimationMode();
            s_saved.Clear();
            StopSampling();
            if (had && Ended != null) Ended();
        }

    }

    /// <summary>Ends Menu Studio preview before VRChat builds or uploads the avatar.</summary>
    public sealed class MenuStudioPreviewBuildGuard : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return -13000; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            try { MSPreview.RestoreOnBuild(avatarGameObject); }
            catch (Exception e) { Debug.LogWarning("[lilMCR Menu Studio] Preview build guard: " + e.Message); }
            return true;
        }
    }
}
