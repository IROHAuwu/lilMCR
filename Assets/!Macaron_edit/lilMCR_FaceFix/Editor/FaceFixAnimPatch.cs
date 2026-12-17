using System;
using System.Collections.Generic;
using System.Reflection;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.FaceFix
{
    /// <summary>
    /// Build-time handling of expression animations (non-destructive mode). Expressions often write every face shape,
    /// most of them as 0, just to reset the face; for an edit key that would undo the user's edit and leave the repair
    /// mismatched. A curve on an edit key whose keys are all 0 is turned into the user's edit weight in a copy of the
    /// clip; curves where an expression really uses the key (any non-zero key) are left as they are.
    /// Only copies are changed (saved with the build); the project's animations are never touched.
    /// </summary>
    internal static class FaceFixAnimPatch
    {
        const string ShapePrefix = "blendShape.";

        /// <summary>Patches the avatar's controllers (descriptor layers, Animators, MA Merge Animator). Returns patched curves.</summary>
        public static int Apply(GameObject avatar, SkinnedMeshRenderer face, Dictionary<string, float> editWeights, Action<UnityEngine.Object> save)
        {
            if (avatar == null || face == null || editWeights == null || editWeights.Count == 0) return 0;
            int patched = 0;

            // descriptor layers and Animators: paths from the avatar root
            string rootPath = AnimationUtility.CalculateTransformPath(face.transform, avatar.transform);
            var rootMap = new Dictionary<AnimationClip, AnimationClip>();
            foreach (var clip in CollectRootControllerClips(avatar))
            {
                if (clip == null || rootMap.ContainsKey(clip)) continue;
                var copy = PatchClip(clip, rootPath, editWeights, ref patched);
                if (copy != null) { rootMap[clip] = copy; if (save != null) save(copy); }
            }
            if (rootMap.Count > 0) MacaronBuildClipUtility.RebindAvatarClips(avatar, rootMap, null, save);

            // MA Merge Animator: paths from the component (relative mode) or the avatar root (absolute mode)
            var mergeType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator");
            var merges = mergeType != null ? avatar.GetComponentsInChildren(mergeType, true) : new Component[0];
            foreach (var m in merges)
            {
                if (m == null || !m.gameObject.activeInHierarchy || (m is Behaviour beh && !beh.enabled)) continue;
                var rc = Read(m, "animator") as RuntimeAnimatorController;
                if (rc == null) continue;
                Transform basis = avatar.transform;
                object mode = Read(m, "pathMode");
                if (mode != null && Convert.ToInt32(mode) == 0)
                {
                    basis = m.transform;
                    var refObj = Read(m, "relativePathRoot");
                    var get = refObj != null ? refObj.GetType().GetMethod("Get", new[] { typeof(Component) }) : null;
                    var go = get != null ? get.Invoke(refObj, new object[] { m }) as GameObject : null;
                    if (go != null) basis = go.transform;
                }
                if (!face.transform.IsChildOf(basis)) continue;
                string path = AnimationUtility.CalculateTransformPath(face.transform, basis);
                var map = new Dictionary<AnimationClip, AnimationClip>();
                foreach (var clip in rc.animationClips)
                {
                    if (clip == null || map.ContainsKey(clip)) continue;
                    var copy = PatchClip(clip, path, editWeights, ref patched);
                    if (copy != null) { map[clip] = copy; if (save != null) save(copy); }
                }
                if (map.Count == 0) continue;
                var rebound = MacaronBuildClipUtility.RebindOneController(rc, map, null, save);
                if (rebound != null && rebound != rc) Write(m, "animator", rebound);
            }
            return patched;
        }

        /// <summary>A copy of the clip with all-zero edit-key curves set to the edit weight, or null when nothing changes.</summary>
        static AnimationClip PatchClip(AnimationClip clip, string facePath, Dictionary<string, float> editWeights, ref int patched)
        {
            AnimationClip copy = null;
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.type != typeof(SkinnedMeshRenderer) || b.path != facePath || b.propertyName == null || !b.propertyName.StartsWith(ShapePrefix, StringComparison.Ordinal)) continue;
                float w;
                if (!editWeights.TryGetValue(b.propertyName.Substring(ShapePrefix.Length), out w)) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null || curve.length == 0 || !AllZero(curve)) continue;
                if (copy == null) { copy = UnityEngine.Object.Instantiate(clip); copy.name = clip.name; }
                var keys = curve.keys;
                for (int k = 0; k < keys.Length; k++) { keys[k].value = w; keys[k].inTangent = 0f; keys[k].outTangent = 0f; }
                AnimationUtility.SetEditorCurve(copy, b, new AnimationCurve(keys));
                patched++;
            }
            return copy;
        }

        static List<AnimationClip> CollectRootControllerClips(GameObject avatar)
        {
            var clips = new List<AnimationClip>();
            var seen = new HashSet<AnimationClip>();
            Action<RuntimeAnimatorController> addController = rc =>
            {
                if (rc == null) return;
                foreach (var clip in rc.animationClips)
                    if (clip != null && seen.Add(clip)) clips.Add(clip);
            };
            foreach (var anim in avatar.GetComponentsInChildren<Animator>(true))
            {
                if (anim != null) addController(anim.runtimeAnimatorController);
            }
            foreach (var comp in avatar.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                using (var so = new SerializedObject(comp))
                {
                    foreach (var field in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                    {
                        var layers = so.FindProperty(field);
                        if (layers == null || !layers.isArray) continue;
                        for (int i = 0; i < layers.arraySize; i++)
                        {
                            var layer = layers.GetArrayElementAtIndex(i);
                            var isDef = layer.FindPropertyRelative("isDefault");
                            if (isDef != null && isDef.boolValue) continue;
                            var ac = layer.FindPropertyRelative("animatorController")?.objectReferenceValue as RuntimeAnimatorController;
                            addController(ac);
                        }
                    }
                }
            }
            return clips;
        }

        static bool AllZero(AnimationCurve c)
        {
            foreach (var k in c.keys) if (Mathf.Abs(k.value) > 0.01f) return false;
            return true;
        }

        static Type FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }

        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        static object Read(object o, string name)
        {
            var f = o.GetType().GetField(name, Flags);
            if (f != null) return f.GetValue(o);
            var p = o.GetType().GetProperty(name, Flags);
            return p != null ? p.GetValue(o, null) : null;
        }

        static void Write(object o, string name, object value)
        {
            var f = o.GetType().GetField(name, Flags);
            if (f != null) { f.SetValue(o, value); return; }
            var p = o.GetType().GetProperty(name, Flags);
            if (p != null && p.CanWrite) p.SetValue(o, value, null);
        }
    }
}
