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

        static MSPreview()
        {
            AssemblyReloadEvents.beforeAssemblyReload += EndAll;
            EditorApplication.quitting += EndAll;
        }

        public static bool Active { get { return s_saved.Count > 0 || AnimationMode.InAnimationMode(); } }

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
            s_saved.Clear();
            StopSampling();
        }

        /// <summary>Opens Modular Avatar's own Reaction Debugger for this object (when that MA version has it).</summary>
        public static bool OpenReactionDebugger(GameObject target)
        {
            try
            {
                var type = typeof(ModularAvatarMenuItem).Assembly.GetType("nadena.dev.modular_avatar.core.editor.Simulator.ROSimulator");
                if (type == null)
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        type = asm.GetType("nadena.dev.modular_avatar.core.editor.Simulator.ROSimulator");
                        if (type != null) break;
                    }
                }
                var m = type != null ? type.GetMethod("OpenDebugger", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) : null;
                if (m == null) return false;
                m.Invoke(null, new object[] { target });
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
