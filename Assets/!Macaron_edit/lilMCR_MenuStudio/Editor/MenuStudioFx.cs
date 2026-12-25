using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using liltoon_MCR;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// What a menu parameter switches through the avatar's own animator layers (FX and the rest): the states its
    /// conditions lead to and the blend trees it drives, read into "object + what changes". Read only.
    /// </summary>
    internal static class MSFx
    {
        public sealed class Target
        {
            public Transform transform;
            public string path;
            public readonly SortedSet<string> what = new SortedSet<string>();
        }

        static readonly Dictionary<string, List<Target>> s_cache = new Dictionary<string, List<Target>>();
        static VRCAvatarDescriptor s_cacheFor;

        public static void ClearCache() { s_cache.Clear(); s_state.Clear(); }

        public static List<Target> TargetsOf(VRCAvatarDescriptor avatar, string parameter, float value, bool isInt)
        {
            if (avatar == null || string.IsNullOrEmpty(parameter)) return new List<Target>();
            if (s_cacheFor != avatar) { ClearCache(); s_cacheFor = avatar; }
            string key = parameter + "|" + (isInt ? Mathf.RoundToInt(value).ToString() : "");
            List<Target> list;
            if (s_cache.TryGetValue(key, out list)) return list;

            var clips = new HashSet<AnimationClip>();
            var layers = new List<VRCAvatarDescriptor.CustomAnimLayer>();
            if (avatar.baseAnimationLayers != null) layers.AddRange(avatar.baseAnimationLayers);
            if (avatar.specialAnimationLayers != null) layers.AddRange(avatar.specialAnimationLayers);
            foreach (var layer in layers)
            {
                var ctrl = layer.animatorController as AnimatorController;
                if (layer.isDefault || ctrl == null) continue;
                foreach (var l in ctrl.layers) Scan(l.stateMachine, parameter, value, isInt, clips);
            }

            var byPath = new Dictionary<string, Target>();
            foreach (var clip in clips)
            {
                foreach (var b in AnimationUtility.GetCurveBindings(clip)) Add(avatar, byPath, b);
                foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip)) Add(avatar, byPath, b);
            }
            list = new List<Target>(byPath.Values);
            list.Sort((a, b) => string.CompareOrdinal(a.path, b.path));
            s_cache[key] = list;
            return list;
        }

        /// <summary>A value the "on" animation of a parameter value puts on an object (show/hide or a blend shape).</summary>
        public struct StateValue { public GameObject go; public SkinnedMeshRenderer smr; public string shape; public float value; }

        static readonly Dictionary<string, List<StateValue>> s_state = new Dictionary<string, List<StateValue>>();

        /// <summary>
        /// What the avatar's animator layers set when the parameter has this value (only conditions this value makes
        /// true are followed), as show/hide and blend-shape values at the start of each clip.
        /// </summary>
        public static List<StateValue> StateFor(VRCAvatarDescriptor avatar, string parameter, float value)
        {
            var list = new List<StateValue>();
            if (avatar == null || string.IsNullOrEmpty(parameter)) return list;
            if (s_cacheFor != avatar) { s_cache.Clear(); s_state.Clear(); s_cacheFor = avatar; }
            string key = parameter + "|" + value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (s_state.TryGetValue(key, out list)) return list;
            list = new List<StateValue>();
            var clips = new HashSet<AnimationClip>();
            var layers = new List<VRCAvatarDescriptor.CustomAnimLayer>();
            if (avatar.baseAnimationLayers != null) layers.AddRange(avatar.baseAnimationLayers);
            foreach (var layer in layers)
            {
                var ctrl = layer.animatorController as AnimatorController;
                if (layer.isDefault || ctrl == null) continue;
                AnimatorControllerParameterType type = AnimatorControllerParameterType.Float;
                bool found = false;
                foreach (var cp in ctrl.parameters) if (cp.name == parameter) { type = cp.type; found = true; }
                if (!found) continue;
                foreach (var l in ctrl.layers) ScanStrict(l.stateMachine, parameter, value, type, clips);
            }
            foreach (var clip in clips)
            {
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    var t = string.IsNullOrEmpty(b.path) ? avatar.transform : avatar.transform.Find(b.path);
                    if (t == null) continue;
                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length == 0) continue;
                    float v = curve.Evaluate(0f);
                    if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive") list.Add(new StateValue { go = t.gameObject, value = v });
                    else if (b.type == typeof(SkinnedMeshRenderer) && b.propertyName.StartsWith("blendShape."))
                    {
                        var smr = t.GetComponent<SkinnedMeshRenderer>();
                        if (smr != null) list.Add(new StateValue { smr = smr, shape = b.propertyName.Substring("blendShape.".Length), value = v });
                    }
                }
            }
            s_state[key] = list;
            return list;
        }

        static void ScanStrict(AnimatorStateMachine sm, string p, float v, AnimatorControllerParameterType type, HashSet<AnimationClip> clips)
        {
            if (sm == null) return;
            var trs = new List<AnimatorTransitionBase>(sm.anyStateTransitions);
            trs.AddRange(sm.entryTransitions);
            foreach (var cs in sm.states) trs.AddRange(cs.state.transitions);
            foreach (var t in trs)
            {
                if (t == null || !Holds(t.conditions, p, v, type)) continue;
                if (t.destinationState != null) Collect(t.destinationState.motion, clips, null, 0, false);
            }
            foreach (var child in sm.stateMachines) ScanStrict(child.stateMachine, p, v, type, clips);
        }

        /// <summary>The transition mentions the parameter and this value satisfies every condition on it.</summary>
        static bool Holds(AnimatorCondition[] conditions, string p, float v, AnimatorControllerParameterType type)
        {
            if (conditions == null) return false;
            bool mentioned = false;
            foreach (var c in conditions)
            {
                if (c.parameter != p) continue;
                mentioned = true;
                bool ok;
                switch (c.mode)
                {
                    case AnimatorConditionMode.If: ok = v > 0.5f; break;
                    case AnimatorConditionMode.IfNot: ok = v <= 0.5f; break;
                    case AnimatorConditionMode.Equals: ok = Mathf.RoundToInt(v) == Mathf.RoundToInt(c.threshold); break;
                    case AnimatorConditionMode.NotEqual: ok = Mathf.RoundToInt(v) != Mathf.RoundToInt(c.threshold); break;
                    case AnimatorConditionMode.Greater: ok = v > c.threshold; break;
                    case AnimatorConditionMode.Less: ok = v < c.threshold; break;
                    default: ok = true; break;
                }
                if (!ok) return false;
            }
            return mentioned;
        }

        static void Add(VRCAvatarDescriptor avatar, Dictionary<string, Target> byPath, EditorCurveBinding b)
        {
            string what;
            if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive") what = MSText.T("顯示");
            else if (b.propertyName.StartsWith("blendShape.")) what = b.propertyName.Substring("blendShape.".Length);
            else if (b.propertyName.StartsWith("m_Materials")) what = MSText.T("材質");
            else if (b.propertyName.StartsWith("material.")) what = MSText.T("材質數值");
            else if (b.propertyName.StartsWith("m_LocalPosition") || b.propertyName.StartsWith("m_LocalRotation") || b.propertyName.StartsWith("localEulerAngles") || b.propertyName.StartsWith("m_LocalScale")) what = MSText.T("位置");
            else if (b.propertyName == "m_Enabled") what = MSText.T("元件開關");
            else what = b.propertyName;
            Target t;
            if (!byPath.TryGetValue(b.path, out t))
            {
                t = new Target { path = b.path, transform = string.IsNullOrEmpty(b.path) ? avatar.transform : avatar.transform.Find(b.path) };
                byPath[b.path] = t;
            }
            t.what.Add(what);
        }

        static void Scan(AnimatorStateMachine sm, string parameter, float value, bool isInt, HashSet<AnimationClip> clips)
        {
            if (sm == null) return;
            foreach (var t in sm.anyStateTransitions) Follow(t, parameter, value, isInt, clips);
            foreach (var t in sm.entryTransitions) if (Matches(t.conditions, parameter, value, isInt) && t.destinationState != null) Collect(t.destinationState.motion, clips, null, 0, false);
            foreach (var cs in sm.states)
            {
                foreach (var t in cs.state.transitions) Follow(t, parameter, value, isInt, clips);
                // a blend tree that blends by this parameter (radial-style) or a state timed by it
                if (cs.state.timeParameterActive && cs.state.timeParameter == parameter) Collect(cs.state.motion, clips, null, 0, false);
                Collect(cs.state.motion, clips, parameter, value, true);
            }
            foreach (var child in sm.stateMachines) Scan(child.stateMachine, parameter, value, isInt, clips);
        }

        static void Follow(AnimatorStateTransition t, string parameter, float value, bool isInt, HashSet<AnimationClip> clips)
        {
            if (t == null || !Matches(t.conditions, parameter, value, isInt)) return;
            if (t.destinationState != null) Collect(t.destinationState.motion, clips, null, 0, false);
            else if (t.destinationStateMachine != null)
                foreach (var cs in t.destinationStateMachine.states) Collect(cs.state.motion, clips, null, 0, false);
        }

        /// <summary>A condition on the parameter that this menu value makes true (any for bool / float; equal for int).</summary>
        static bool Matches(AnimatorCondition[] conditions, string parameter, float value, bool isInt)
        {
            if (conditions == null) return false;
            foreach (var c in conditions)
            {
                if (c.parameter != parameter) continue;
                if (!isInt) return true;
                int v = Mathf.RoundToInt(value);
                switch (c.mode)
                {
                    case AnimatorConditionMode.Equals: if (Mathf.RoundToInt(c.threshold) == v) return true; break;
                    case AnimatorConditionMode.NotEqual: if (Mathf.RoundToInt(c.threshold) != v) return true; break;
                    case AnimatorConditionMode.Greater: if (v > c.threshold) return true; break;
                    case AnimatorConditionMode.Less: if (v < c.threshold) return true; break;
                    default: return true;
                }
            }
            return false;
        }

        /// <summary>Clips of a motion. With onlyBlendBy set, only blend trees that blend by that parameter count.</summary>
        static void Collect(Motion m, HashSet<AnimationClip> clips, string onlyBlendBy, float value, bool needBlend)
        {
            if (m == null) return;
            var clip = m as AnimationClip;
            if (clip != null) { if (!needBlend) clips.Add(clip); return; }
            var tree = m as BlendTree;
            if (tree == null) return;
            bool direct = tree.blendType == BlendTreeType.Direct;   // each child has a parameter of its own; the tree's two are unused
            bool by = !direct && (tree.blendParameter == onlyBlendBy || (tree.blendType != BlendTreeType.Simple1D && tree.blendParameterY == onlyBlendBy));
            foreach (var child in tree.children)
                Collect(child.motion, clips, onlyBlendBy, value, needBlend && !by && !(direct && child.directBlendParameter == onlyBlendBy));
        }

        /// <summary>The parameters the avatar's MA Merge Motions (Blend Tree) blend by.</summary>
        public static void AddMergeMotionParameters(GameObject avatar, HashSet<string> names)
        {
            foreach (var m in MacaronCore.MergeMotions(avatar))
                if (!MSVrcFury.IsEditorOnly(m.transform, avatar.transform)) AddBlendParameters(MacaronCore.ReadMergeMotion(m), names);
        }

        static void AddBlendParameters(Motion m, HashSet<string> names)
        {
            var tree = m as BlendTree;
            if (tree == null) return;
            bool direct = tree.blendType == BlendTreeType.Direct;
            if (!direct)
            {
                names.Add(tree.blendParameter ?? "");
                if (tree.blendType != BlendTreeType.Simple1D) names.Add(tree.blendParameterY ?? "");
            }
            foreach (var child in tree.children)
            {
                if (direct) names.Add(child.directBlendParameter ?? "");
                AddBlendParameters(child.motion, names);
            }
        }
    }
}
