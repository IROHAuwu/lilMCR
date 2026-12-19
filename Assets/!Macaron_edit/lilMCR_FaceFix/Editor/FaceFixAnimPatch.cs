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
        public static int Apply(GameObject avatar, SkinnedMeshRenderer face, Dictionary<string, float> editWeights, Action<UnityEngine.Object> save,
            HashSet<AnimationClip> skipClips = null, HashSet<string> skipClipNames = null, HashSet<RuntimeAnimatorController> skipControllers = null)
        {
            if (avatar == null || face == null || editWeights == null || editWeights.Count == 0) return 0;
            int patched = 0;

            var clippedByPath = new Dictionary<string, Dictionary<AnimationClip, AnimationClip>>(StringComparer.Ordinal);
            var reboundByPath = new Dictionary<string, Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>>(StringComparer.Ordinal);

            RuntimeAnimatorController PatchController(RuntimeAnimatorController rc, string path)
            {
                if (rc == null || ShouldSkipController(rc, skipControllers)) return rc;
                if (!reboundByPath.TryGetValue(path, out var reboundCache))
                {
                    reboundCache = new Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>();
                    reboundByPath[path] = reboundCache;
                }
                if (reboundCache.TryGetValue(rc, out var cachedRebound)) return cachedRebound;

                if (!clippedByPath.TryGetValue(path, out var pathClipCache))
                {
                    pathClipCache = new Dictionary<AnimationClip, AnimationClip>();
                    clippedByPath[path] = pathClipCache;
                }

                var localMap = new Dictionary<AnimationClip, AnimationClip>();
                foreach (var clip in MacaronCore.CollectControllerClips(rc))
                {
                    if (clip == null || localMap.ContainsKey(clip)) continue;
                    if (ShouldSkipClip(clip, skipClips, skipClipNames)) continue;
                    if (!pathClipCache.TryGetValue(clip, out var copy))
                    {
                        copy = PatchClip(clip, path, editWeights, ref patched);
                        pathClipCache[clip] = copy;
                        if (copy != null)
                        {
                            if (save != null) save(copy);
                            MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, clip, copy);
                        }
                    }
                    if (copy != null) localMap[clip] = copy;
                }

                if (localMap.Count == 0)
                {
                    reboundCache[rc] = rc;
                    return rc;
                }

                var rebound = MacaronBuildClipUtility.RebindOneController(rc, localMap, null, save, avatar);
                var result = rebound != null ? rebound : rc;
                reboundCache[rc] = result;
                return result;
            }

            // VRCAvatarDescriptor layers: paths from the avatar root
            if (face.transform.IsChildOf(avatar.transform))
            {
                string rootPath = AnimationUtility.CalculateTransformPath(face.transform, avatar.transform);
                foreach (var comp in avatar.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                    using (var so = new SerializedObject(comp))
                    {
                        bool changed = false;
                        foreach (var field in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                        {
                            var layers = so.FindProperty(field);
                            if (layers == null || !layers.isArray) continue;
                            for (int i = 0; i < layers.arraySize; i++)
                            {
                                var layer = layers.GetArrayElementAtIndex(i);
                                var isDef = layer.FindPropertyRelative("isDefault");
                                if (isDef != null && isDef.boolValue) continue;
                                var acProp = layer.FindPropertyRelative("animatorController");
                                var rc = acProp?.objectReferenceValue as RuntimeAnimatorController;
                                if (rc == null) continue;
                                var rebound = PatchController(rc, rootPath);
                                if (rebound != null && rebound != rc)
                                {
                                    acProp.objectReferenceValue = rebound;
                                    changed = true;
                                }
                            }
                        }
                        if (changed) so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
            }

            // Animator components: paths relative to each Animator's transform
            foreach (var anim in avatar.GetComponentsInChildren<Animator>(true))
            {
                if (anim == null || anim.runtimeAnimatorController == null) continue;
                if (!face.transform.IsChildOf(anim.transform)) continue;
                string path = AnimationUtility.CalculateTransformPath(face.transform, anim.transform);
                var rc = anim.runtimeAnimatorController;
                var rebound = PatchController(rc, path);
                if (rebound != null && rebound != rc) anim.runtimeAnimatorController = rebound;
            }

            // MA Merge Animator: paths from the component (relative mode) or the avatar root (absolute mode)
            foreach (var m in GetMergeAnimators(avatar))
            {
                if (m == null || !m.gameObject.activeInHierarchy || (m is Behaviour beh && !beh.enabled)) continue;
                var rc = ReadMergeAnimatorController(m);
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
                var rebound = PatchController(rc, path);
                if (rebound != null && rebound != rc) Write(m, "animator", rebound);
            }
            return patched;
        }

        internal static List<AnimationClip> CollectControllerClips(RuntimeAnimatorController rc) =>
            liltoon_MCR.MacaronCore.CollectControllerClips(rc);

        internal static Component[] GetMergeAnimators(GameObject avatar)
        {
            if (avatar == null) return Array.Empty<Component>();
            var mergeType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator");
            return mergeType != null ? avatar.GetComponentsInChildren(mergeType, true) : Array.Empty<Component>();
        }

        internal static RuntimeAnimatorController ReadMergeAnimatorController(Component merge) =>
            merge != null ? Read(merge, "animator") as RuntimeAnimatorController : null;

        static bool ShouldSkipController(RuntimeAnimatorController rc, HashSet<RuntimeAnimatorController> skipControllers)
        {
            if (rc == null || skipControllers == null || skipControllers.Count == 0) return false;
            if (skipControllers.Contains(rc)) return true;
            if (rc is AnimatorOverrideController aoc && aoc.runtimeAnimatorController != null
                && skipControllers.Contains(aoc.runtimeAnimatorController))
                return true;
            return false;
        }

        static bool ShouldSkipClip(AnimationClip clip, HashSet<AnimationClip> skipClips, HashSet<string> skipClipNames)
        {
            if (clip == null) return true;
            if (skipClips != null && skipClips.Contains(clip)) return true;
            if (skipClipNames != null && !string.IsNullOrEmpty(clip.name) && skipClipNames.Contains(clip.name)) return true;
            return false;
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
