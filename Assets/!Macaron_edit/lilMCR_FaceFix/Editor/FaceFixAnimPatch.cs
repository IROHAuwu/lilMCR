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
    /// For an edit written into the base mesh it is the other way round: a curve that holds the key at the edit weight
    /// would add the edit a second time and is turned into 0.
    /// Only copies are changed (saved with the build); the project's animations are never touched.
    /// </summary>
    internal static class FaceFixAnimPatch
    {
        const string ShapePrefix = "blendShape.";

        /// <summary>Patches the avatar's controllers (descriptor layers, Animators, MA Merge Animator) and MA Merge Motions. Returns patched curves.</summary>
        public static int Apply(GameObject avatar, SkinnedMeshRenderer face, Dictionary<string, float> editWeights, Action<UnityEngine.Object> save,
            HashSet<AnimationClip> skipClips = null, HashSet<string> skipClipNames = null, HashSet<RuntimeAnimatorController> skipControllers = null) =>
            ApplyWithBaked(avatar, face, editWeights, null, save, skipClips, skipClipNames, skipControllers);

        /// <summary>bakedWeights: former weights of the edit keys that are now part of the base mesh.</summary>
        public static int ApplyWithBaked(GameObject avatar, SkinnedMeshRenderer face, Dictionary<string, float> editWeights, Dictionary<string, float> bakedWeights,
            Action<UnityEngine.Object> save, HashSet<AnimationClip> skipClips, HashSet<string> skipClipNames, HashSet<RuntimeAnimatorController> skipControllers)
        {
            if (avatar == null || face == null) return 0;
            if ((editWeights == null || editWeights.Count == 0) && (bakedWeights == null || bakedWeights.Count == 0)) return 0;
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

                var localMap = PatchClips(MacaronCore.CollectControllerClips(rc), path);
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

            Dictionary<AnimationClip, AnimationClip> PatchClips(List<AnimationClip> clips, string path)
            {
                if (!clippedByPath.TryGetValue(path, out var pathClipCache))
                {
                    pathClipCache = new Dictionary<AnimationClip, AnimationClip>();
                    clippedByPath[path] = pathClipCache;
                }

                var localMap = new Dictionary<AnimationClip, AnimationClip>();
                foreach (var clip in clips)
                {
                    if (clip == null || localMap.ContainsKey(clip)) continue;
                    if (ShouldSkipClip(clip, skipClips, skipClipNames)) continue;
                    if (!pathClipCache.TryGetValue(clip, out var copy))
                    {
                        copy = PatchClip(clip, path, editWeights, bakedWeights, ref patched);
                        pathClipCache[clip] = copy;
                        if (copy != null)
                        {
                            if (save != null) save(copy);
                            MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, clip, copy);
                        }
                    }
                    if (copy != null) localMap[clip] = copy;
                }
                return localMap;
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
                if (m == null) continue;   // Modular Avatar merges inactive and disabled ones too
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

            // MA Merge Motion (Blend Tree): the same path rules
            foreach (var m in MacaronCore.MergeMotions(avatar))
            {
                var motion = MacaronCore.ReadMergeMotion(m);
                Transform basis = MacaronCore.ResolveMergeAnimatorPathRoot(m, avatar.transform);
                if (motion == null || !face.transform.IsChildOf(basis)) continue;
                var map = PatchClips(MacaronCore.CollectMotionClips(motion), AnimationUtility.CalculateTransformPath(face.transform, basis));
                if (map.Count > 0) MacaronCore.WriteMergeMotion(m, MacaronBuildClipUtility.RebindOneMotion(motion, map, save));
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

        /// <summary>
        /// A copy of the clip with all-zero edit-key curves set to the edit weight and baked keys held at their former
        /// weight set to 0, or null when nothing changes.
        /// </summary>
        static AnimationClip PatchClip(AnimationClip clip, string facePath, Dictionary<string, float> editWeights, Dictionary<string, float> bakedWeights, ref int patched)
        {
            AnimationClip copy = null;
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.type != typeof(SkinnedMeshRenderer) || b.path != facePath || b.propertyName == null || !b.propertyName.StartsWith(ShapePrefix, StringComparison.Ordinal)) continue;
                string shape = b.propertyName.Substring(ShapePrefix.Length);
                float from = 0f, to = 0f;
                if ((editWeights == null || !editWeights.TryGetValue(shape, out to))
                    && (bakedWeights == null || !bakedWeights.TryGetValue(shape, out from))) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null || curve.length == 0 || !Holds(curve, from)) continue;
                if (copy == null) { copy = UnityEngine.Object.Instantiate(clip); copy.name = clip.name; }
                var keys = curve.keys;
                for (int k = 0; k < keys.Length; k++) { keys[k].value = to; keys[k].inTangent = 0f; keys[k].outTangent = 0f; }
                AnimationUtility.SetEditorCurve(copy, b, new AnimationCurve(keys));
                patched++;
            }
            return copy;
        }

        static double EvalCubicBezier(double p0, double p1, double p2, double p3, double s)
        {
            double u = 1.0 - s;
            return u * u * u * p0 + 3.0 * u * u * s * p1 + 3.0 * u * s * s * p2 + s * s * s * p3;
        }

        /// <summary>Does the curve stay at the value all the time (within 0.01)?</summary>
        internal static bool Holds(AnimationCurve c, float held)
        {
            var keys = c.keys;
            if (keys == null || keys.Length == 0) return true;
            for (int i = 0; i < keys.Length; i++)
            {
                if (Mathf.Abs(keys[i].value - held) > 0.01f) return false;
                if (i + 1 < keys.Length)
                {
                    float dt = keys[i + 1].time - keys[i].time;
                    if (dt > 1e-5f)
                    {
                        float outTan = keys[i].outTangent;
                        float inTan = keys[i + 1].inTangent;
                        if (float.IsInfinity(outTan) || float.IsInfinity(inTan)) continue;

                        // Exact interior extrema for both unweighted Hermite (w=1/3) and Unity weighted cubic Bezier curves.
                        // Because time x(s) is monotonic on s in [0,1], extrema of y(t) == extrema of y(s).
                        bool useOutW = keys[i].weightedMode == WeightedMode.Out || keys[i].weightedMode == WeightedMode.Both;
                        bool useInW = keys[i + 1].weightedMode == WeightedMode.In || keys[i + 1].weightedMode == WeightedMode.Both;
                        double w0 = useOutW ? Math.Max(0.0, Math.Min(1.0, (double)keys[i].outWeight)) : (1.0 / 3.0);
                        double w1 = useInW ? Math.Max(0.0, Math.Min(1.0, (double)keys[i + 1].inWeight)) : (1.0 / 3.0);

                        double p0 = (double)keys[i].value - held;
                        double p3 = (double)keys[i + 1].value - held;
                        double p1 = p0 + (double)outTan * w0 * dt;
                        double p2 = p3 - (double)inTan * w1 * dt;

                        double d0 = p1 - p0;
                        double d1 = p2 - p1;
                        double d2 = p3 - p2;
                        double a = d0 - 2.0 * d1 + d2;
                        double b = d1 - d0;
                        double c0 = d0;
                        if (Math.Abs(a) < 1e-12)
                        {
                            if (Math.Abs(b) > 1e-12)
                            {
                                double s = -c0 / (2.0 * b);
                                if (s > 0.0 && s < 1.0 && Math.Abs(EvalCubicBezier(p0, p1, p2, p3, s)) > 0.01)
                                    return false;
                            }
                        }
                        else
                        {
                            double disc = b * b - a * c0;
                            if (disc >= 0.0)
                            {
                                double sqrtDisc = Math.Sqrt(disc);
                                double s1 = (-b - sqrtDisc) / a;
                                double s2 = (-b + sqrtDisc) / a;
                                if (s1 > 0.0 && s1 < 1.0 && Math.Abs(EvalCubicBezier(p0, p1, p2, p3, s1)) > 0.01)
                                    return false;
                                if (s2 > 0.0 && s2 < 1.0 && Math.Abs(EvalCubicBezier(p0, p1, p2, p3, s2)) > 0.01)
                                    return false;
                            }
                        }
                    }
                }
            }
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
