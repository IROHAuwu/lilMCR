using System;
using System.Collections.Generic;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Animation side of Menu Studio's own controls (Radial, 2D stick, Cycle, Snapshot): clips from drives, and the FX
    /// controller that is handed to MA Merge Animator at build. Also used by the window's preview.
    /// </summary>
    internal static class MSAnim
    {
        public const float ClipLength = 1f;

        // ---------------------------------------------------------------------------------------------------------------
        // Curves

        struct Binding
        {
            public string path;
            public Type type;
            public string property;
        }

        static IEnumerable<KeyValuePair<Binding, int>> Bindings(MSDrive d, Transform root)
        {
            if (d == null || d.target == null || root == null) yield break;
            string path = AnimationUtility.CalculateTransformPath(d.target.transform, root);
            Type rendererType = d.target.GetComponent<SkinnedMeshRenderer>() != null ? typeof(SkinnedMeshRenderer)
                : d.target.GetComponent<MeshRenderer>() != null ? typeof(MeshRenderer) : typeof(Renderer);
            switch (d.kind)
            {
                case MSDriveKind.ObjectActive:
                    yield return Pair(path, typeof(GameObject), "m_IsActive", 0);
                    break;
                case MSDriveKind.BlendShape:
                    yield return Pair(path, typeof(SkinnedMeshRenderer), "blendShape." + d.property, 0);
                    break;
                case MSDriveKind.MaterialFloat:
                    yield return Pair(path, rendererType, "material." + d.property, 0);
                    break;
                case MSDriveKind.MaterialColor:
                    yield return Pair(path, rendererType, "material." + d.property + ".r", 0);
                    yield return Pair(path, rendererType, "material." + d.property + ".g", 1);
                    yield return Pair(path, rendererType, "material." + d.property + ".b", 2);
                    yield return Pair(path, rendererType, "material." + d.property + ".a", 3);
                    break;
                case MSDriveKind.LocalPosition:
                    for (int i = 0; i < 3; i++) yield return Pair(path, typeof(Transform), "m_LocalPosition." + "xyz"[i], i);
                    break;
                case MSDriveKind.LocalRotation:
                    for (int i = 0; i < 3; i++) yield return Pair(path, typeof(Transform), "localEulerAnglesRaw." + "xyz"[i], i);
                    break;
                case MSDriveKind.LocalScale:
                    for (int i = 0; i < 3; i++) yield return Pair(path, typeof(Transform), "m_LocalScale." + "xyz"[i], i);
                    break;
            }
        }

        static KeyValuePair<Binding, int> Pair(string path, Type type, string prop, int component)
        {
            return new KeyValuePair<Binding, int>(new Binding { path = path, type = type, property = prop }, component);
        }

        /// <summary>The value this drive has on the avatar right now (used to fill new keys).</summary>
        public static Vector4 CurrentValue(MSDrive d)
        {
            if (d == null || d.target == null) return Vector4.zero;
            var t = d.target.transform;
            switch (d.kind)
            {
                case MSDriveKind.ObjectActive: return new Vector4(d.target.activeSelf ? 1 : 0, 0, 0, 0);
                case MSDriveKind.BlendShape:
                {
                    var smr = d.target.GetComponent<SkinnedMeshRenderer>();
                    if (smr == null || smr.sharedMesh == null) return Vector4.zero;
                    int i = smr.sharedMesh.GetBlendShapeIndex(d.property);
                    return new Vector4(i >= 0 ? smr.GetBlendShapeWeight(i) : 0, 0, 0, 0);
                }
                case MSDriveKind.MaterialFloat:
                case MSDriveKind.MaterialColor:
                {
                    var r = d.target.GetComponent<Renderer>();
                    if (r == null || string.IsNullOrEmpty(d.property)) return Vector4.zero;
                    Material m = null;
                    var mats = r.sharedMaterials;
                    if (mats != null)
                    {
                        for (int i = 0; i < mats.Length; i++)
                        {
                            if (mats[i] != null && mats[i].HasProperty(d.property)) { m = mats[i]; break; }
                        }
                    }
                    if (m == null) return Vector4.zero;
                    if (d.kind == MSDriveKind.MaterialFloat) return new Vector4(m.GetFloat(d.property), 0, 0, 0);
                    Color c = m.GetColor(d.property);
                    return new Vector4(c.r, c.g, c.b, c.a);
                }
                case MSDriveKind.LocalPosition: return t.localPosition;
                case MSDriveKind.LocalRotation: return t.localEulerAngles;
                case MSDriveKind.LocalScale: return t.localScale;
            }
            return Vector4.zero;
        }

        static bool Stepped(MSDrive d) { return d.kind == MSDriveKind.ObjectActive; }

        /// <summary>Radial clip: every drive keyed over 0..1 (Motion Time).</summary>
        public static AnimationClip RadialClip(IList<MSDrive> drives, Transform root, string name)
        {
            var clip = new AnimationClip { name = name };
            foreach (var d in drives)
            {
                if (d == null || d.keys == null || d.keys.Count == 0) continue;
                var keys = new List<MSKey>(d.keys);
                keys.Sort((a, b) => a.time.CompareTo(b.time));
                foreach (var b in Bindings(d, root))
                {
                    var curve = new AnimationCurve();
                    float firstTime = Mathf.Clamp01(keys[0].time) * ClipLength;
                    float lastTime = Mathf.Clamp01(keys[keys.Count - 1].time) * ClipLength;
                    if (firstTime > 1e-5f)
                        curve.AddKey(new Keyframe(0f, keys[0].value[b.Value]));
                    foreach (var k in keys)
                        curve.AddKey(new Keyframe(Mathf.Clamp01(k.time) * ClipLength, k.value[b.Value]));
                    if (lastTime < ClipLength - 1e-5f || curve.length < 2)
                        curve.AddKey(new Keyframe(ClipLength, keys[keys.Count - 1].value[b.Value]));
                    for (int i = 0; i < curve.length; i++)
                    {
                        var mode = Stepped(d) ? AnimationUtility.TangentMode.Constant : AnimationUtility.TangentMode.Linear;
                        AnimationUtility.SetKeyLeftTangentMode(curve, i, mode);
                        AnimationUtility.SetKeyRightTangentMode(curve, i, mode);
                    }
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(b.Key.path, b.Key.type, b.Key.property), curve);
                }
            }
            return clip;
        }

        /// <summary>A still pose: each drive at one value.</summary>
        public static AnimationClip PoseClip(IList<MSDrive> drives, Transform root, Func<MSDrive, Vector4> value, string name)
        {
            var clip = new AnimationClip { name = name };
            foreach (var d in drives)
            {
                if (d == null) continue;
                Vector4 v = value(d);
                foreach (var b in Bindings(d, root))
                {
                    var curve = new AnimationCurve(new Keyframe(0, v[b.Value]), new Keyframe(1f / 60f, v[b.Value]));
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(b.Key.path, b.Key.type, b.Key.property), curve);
                }
            }
            return clip;
        }

        public static Vector4 KeyOr(MSDrive d, int index)
        {
            if (d == null || d.keys == null || d.keys.Count == 0) return Vector4.zero;
            return d.keys[Mathf.Clamp(index, 0, d.keys.Count - 1)].value;
        }

        /// <summary>Radial value of a drive at t (linear between keys, stepped for on/off).</summary>
        public static Vector4 Evaluate(MSDrive d, float t)
        {
            if (d == null || d.keys == null || d.keys.Count == 0) return Vector4.zero;
            var keys = new List<MSKey>(d.keys);
            keys.Sort((a, b) => a.time.CompareTo(b.time));
            if (Stepped(d))
            {
                Vector4 val = keys[0].value;
                for (int i = 0; i < keys.Count; i++)
                {
                    if (t + 1e-5f >= keys[i].time) val = keys[i].value;
                    else break;
                }
                return val;
            }
            if (t <= keys[0].time) return keys[0].value;
            for (int i = 1; i < keys.Count; i++)
            {
                if (t > keys[i].time) continue;
                float span = Mathf.Max(keys[i].time - keys[i - 1].time, 1e-5f);
                return Vector4.Lerp(keys[i - 1].value, keys[i].value, (t - keys[i - 1].time) / span);
            }
            return keys[keys.Count - 1].value;
        }

        /// <summary>2D stick value of a drive (matches Unity FreeformCartesian2D gradient band weights for preview).</summary>
        public static Vector4 EvaluatePuppet(MSDrive d, Vector2 xy)
        {
            Vector2[] pts = { Vector2.zero, Vector2.up, Vector2.right, Vector2.down, Vector2.left };
            Vector4[] vals =
            {
                KeyOr(d, MacaronMenuPuppet.Rest),
                KeyOr(d, MacaronMenuPuppet.Up),
                KeyOr(d, MacaronMenuPuppet.Right),
                KeyOr(d, MacaronMenuPuppet.Down),
                KeyOr(d, MacaronMenuPuppet.Left),
            };
            float sum = 0f;
            Vector4 acc = Vector4.zero;
            for (int i = 0; i < 5; i++)
            {
                float w = 1f;
                Vector2 pi = pts[i];
                Vector2 pToPi = xy - pi;
                for (int j = 0; j < 5; j++)
                {
                    if (j == i) continue;
                    Vector2 edge = pts[j] - pi;
                    float denom = Vector2.Dot(edge, edge);
                    if (denom <= 1e-6f) continue;
                    float cand = 1f - Vector2.Dot(pToPi, edge) / denom;
                    if (cand < w) w = cand;
                }
                if (w > 0f)
                {
                    acc += vals[i] * w;
                    sum += w;
                }
            }
            return sum > 1e-6f ? acc / sum : vals[0];
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Controllers (built at upload; nothing is written to the project)

        static AnimatorControllerLayer AddLayer(AnimatorController c, string name, List<UnityEngine.Object> generated)
        {
            var sm = new AnimatorStateMachine { name = name, hideFlags = HideFlags.HideInHierarchy };
            if (generated != null) generated.Add(sm);
            var layer = new AnimatorControllerLayer { name = name, stateMachine = sm, defaultWeight = 1f };
            c.AddLayer(layer);
            return layer;
        }

        static void AddParam(AnimatorController c, string name, AnimatorControllerParameterType type, float def)
        {
            foreach (var p in c.parameters) if (p.name == name) return;
            c.AddParameter(new AnimatorControllerParameter
            {
                name = name, type = type, defaultFloat = def, defaultInt = Mathf.RoundToInt(def), defaultBool = def > 0.5f
            });
        }

        static AnimatorState AddState(AnimatorStateMachine sm, string name, Motion motion, Vector3 pos)
        {
            var s = sm.AddState(name, pos);
            s.motion = motion;
            s.writeDefaultValues = false;
            return s;
        }

        /// <summary>Everything Menu Studio generates for one avatar, as one FX controller (null if nothing).</summary>
        public static AnimatorController BuildController(GameObject avatarRoot, List<UnityEngine.Object> generated,
            List<ParameterConfig> parameters, Dictionary<string, List<string>> renamed = null)
        {
            var root = avatarRoot.transform;
            var c = new AnimatorController { name = "lilMCR Menu Studio" };
            bool any = false;
            // States that only run a parameter driver still get a clip (a key on a path that does not exist), so
            // Write Defaults settings never matter for them.
            var empty = new AnimationClip { name = "MS Empty" };
            AnimationUtility.SetEditorCurve(empty, EditorCurveBinding.FloatCurve("__lilMCR_MenuStudio_Dummy", typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0, 1f / 60f, 0));
            generated.Add(empty);

            foreach (var r in avatarRoot.GetComponentsInChildren<MacaronMenuRadial>(true))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || string.IsNullOrEmpty(r.parameter) || r.drives.Count == 0) continue;
                any = true;
                AddParam(c, r.parameter, AnimatorControllerParameterType.Float, r.defaultValue);
                var layer = AddLayer(c, "MS Radial " + r.parameter, generated);
                var clip = RadialClip(r.drives, root, r.parameter);
                generated.Add(clip);
                var s = AddState(layer.stateMachine, "Radial", clip, new Vector3(300, 100));
                s.timeParameterActive = true;
                s.timeParameter = r.parameter;
                s.speed = 1;
                parameters.Add(Config(r.parameter, ParameterSyncType.Float, r.defaultValue, r.saved, false));
            }

            foreach (var p in avatarRoot.GetComponentsInChildren<MacaronMenuPuppet>(true))
            {
                if (!p.enabled || !p.gameObject.activeInHierarchy || string.IsNullOrEmpty(p.parameterX) || string.IsNullOrEmpty(p.parameterY) || p.drives.Count == 0) continue;
                any = true;
                AddParam(c, p.parameterX, AnimatorControllerParameterType.Float, 0);
                AddParam(c, p.parameterY, AnimatorControllerParameterType.Float, 0);
                var layer = AddLayer(c, "MS Stick " + p.parameterX, generated);
                var tree = new BlendTree
                {
                    name = "MS Stick",
                    blendType = BlendTreeType.FreeformCartesian2D,
                    blendParameter = p.parameterX,
                    blendParameterY = p.parameterY,
                    useAutomaticThresholds = false,
                    hideFlags = HideFlags.HideInHierarchy,
                };
                Vector2[] at = { Vector2.zero, Vector2.up, Vector2.right, Vector2.down, Vector2.left };
                string[] names = { "Rest", "Up", "Right", "Down", "Left" };
                for (int i = 0; i < 5; i++)
                {
                    int k = i;
                    var clip = PoseClip(p.drives, root, d => KeyOr(d, k), "MS Stick " + names[i]);
                    generated.Add(clip);
                    tree.AddChild(clip, at[i]);
                }
                generated.Add(tree);
                AddState(layer.stateMachine, "Stick", tree, new Vector3(300, 100));
                parameters.Add(Config(p.parameterX, ParameterSyncType.Float, 0, p.saved, false));
                parameters.Add(Config(p.parameterY, ParameterSyncType.Float, 0, p.saved, false));
            }

            foreach (var cy in avatarRoot.GetComponentsInChildren<MacaronMenuCycle>(true))
            {
                int n = cy.stateNames != null ? cy.stateNames.Count : 0;
                if (!cy.enabled || !cy.gameObject.activeInHierarchy || string.IsNullOrEmpty(cy.parameter) || n < 2) continue;
                any = true;
                AddParam(c, cy.parameter, AnimatorControllerParameterType.Int, 0);
                AddParam(c, cy.PressParameter, AnimatorControllerParameterType.Bool, 0);

                // Pose: one state per value of the Int.
                var pose = AddLayer(c, "MS Cycle " + cy.parameter, generated);
                AnimatorState firstPoseState = null;
                for (int i = 0; i < n; i++)
                {
                    int k = i;
                    var clip = PoseClip(cy.drives, root, d => KeyOr(d, k), "MS Cycle " + cy.stateNames[i]);
                    generated.Add(clip);
                    var s = AddState(pose.stateMachine, cy.stateNames[i], clip, new Vector3(300, 60 + 60 * i));
                    if (i == 0)
                    {
                        pose.stateMachine.defaultState = s;
                        firstPoseState = s;
                    }
                    var t = pose.stateMachine.AddAnyStateTransition(s);
                    t.hasExitTime = false;
                    t.duration = 0;
                    t.canTransitionToSelf = false;
                    t.AddCondition(AnimatorConditionMode.Equals, i, cy.parameter);
                }
                if (firstPoseState != null)
                {
                    var tUnder = pose.stateMachine.AddAnyStateTransition(firstPoseState);
                    tUnder.hasExitTime = false;
                    tUnder.duration = 0;
                    tUnder.canTransitionToSelf = false;
                    tUnder.AddCondition(AnimatorConditionMode.Less, 0, cy.parameter);
                    var tOver = pose.stateMachine.AddAnyStateTransition(firstPoseState);
                    tOver.hasExitTime = false;
                    tOver.duration = 0;
                    tOver.canTransitionToSelf = false;
                    tOver.AddCondition(AnimatorConditionMode.Greater, n - 1, cy.parameter);
                }

                // Step: each press moves the Int on by one (local; the Int is synced to everyone).
                var step = AddLayer(c, "MS Cycle Step " + cy.parameter, generated);
                var idle = AddState(step.stateMachine, "Idle", empty, new Vector3(300, 0));
                step.stateMachine.defaultState = idle;
                for (int i = 0; i < n; i++)
                {
                    var s = AddState(step.stateMachine, "Next " + i, empty, new Vector3(550, 60 * i));
                    var driver = s.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                    driver.localOnly = true;
                    driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>
                    {
                        new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = cy.parameter, value = (i + 1) % n }
                    };
                    var go = idle.AddTransition(s);
                    go.hasExitTime = false;
                    go.duration = 0;
                    go.AddCondition(AnimatorConditionMode.If, 0, cy.PressParameter);
                    go.AddCondition(AnimatorConditionMode.Equals, i, cy.parameter);
                    var back = s.AddTransition(idle);
                    back.hasExitTime = false;
                    back.duration = 0;
                    back.AddCondition(AnimatorConditionMode.IfNot, 0, cy.PressParameter);
                }
                // Runtime recovery: if saved data or an outdated Snapshot sets an out-of-range Int (< 0 or >= n),
                // pressing Next resets the cycle back to state 0 instead of stalling permanently in Idle.
                var recover = AddState(step.stateMachine, "Recover", empty, new Vector3(550, 60 * n));
                var recDriver = recover.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                recDriver.localOnly = true;
                recDriver.parameters = new List<VRC_AvatarParameterDriver.Parameter>
                {
                    new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = cy.parameter, value = 0 }
                };
                var goUnder = idle.AddTransition(recover);
                goUnder.hasExitTime = false;
                goUnder.duration = 0;
                goUnder.AddCondition(AnimatorConditionMode.If, 0, cy.PressParameter);
                goUnder.AddCondition(AnimatorConditionMode.Less, 0, cy.parameter);
                var goOver = idle.AddTransition(recover);
                goOver.hasExitTime = false;
                goOver.duration = 0;
                goOver.AddCondition(AnimatorConditionMode.If, 0, cy.PressParameter);
                goOver.AddCondition(AnimatorConditionMode.Greater, n - 1, cy.parameter);
                var backRec = recover.AddTransition(idle);
                backRec.hasExitTime = false;
                backRec.duration = 0;
                backRec.AddCondition(AnimatorConditionMode.IfNot, 0, cy.PressParameter);

                parameters.Add(Config(cy.parameter, ParameterSyncType.Int, 0, cy.saved, false));
                parameters.Add(Config(cy.PressParameter, ParameterSyncType.Bool, 0, false, true));
            }

            var cycleStateCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var cy in avatarRoot.GetComponentsInChildren<MacaronMenuCycle>(true))
            {
                if (cy != null && cy.enabled && cy.gameObject.activeInHierarchy && !string.IsNullOrEmpty(cy.parameter) && cy.stateNames != null && cy.stateNames.Count >= 2)
                    cycleStateCounts[cy.parameter] = cy.stateNames.Count;
            }

            foreach (var sn in avatarRoot.GetComponentsInChildren<MacaronMenuSnapshot>(true))
            {
                if (!sn.enabled || !sn.gameObject.activeInHierarchy || string.IsNullOrEmpty(sn.pressParameter) || sn.values.Count == 0) continue;
                any = true;
                AddParam(c, sn.pressParameter, AnimatorControllerParameterType.Bool, 0);
                var layer = AddLayer(c, "MS Snapshot " + sn.pressParameter, generated);
                var idle = AddState(layer.stateMachine, "Idle", empty, new Vector3(300, 0));
                layer.stateMachine.defaultState = idle;
                var apply = AddState(layer.stateMachine, "Apply", empty, new Vector3(550, 0));
                var driver = apply.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                driver.localOnly = true;
                driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>();
                foreach (var v in sn.values)
                {
                    if (string.IsNullOrEmpty(v.parameter)) continue;
                    float val = v.value;
                    if (cycleStateCounts.TryGetValue(v.parameter, out int maxStates) && (val < 0f || val >= maxStates))
                    {
                        int clamped = Mathf.Clamp(Mathf.RoundToInt(val), 0, maxStates - 1);
                        Debug.LogWarning("[lilMCR Menu Studio] Snapshot '" + sn.name + "' referenced out-of-range Cycle value " + val + " for '" + v.parameter + "' (valid 0.." + (maxStates - 1) + "); clamped to " + clamped + ".");
                        val = clamped;
                    }
                    // The driver sits at the avatar root, outside the accessories whose MA Parameters rename the parameter.
                    List<string> names;
                    if (renamed == null || !renamed.TryGetValue(v.parameter, out names)) names = new List<string> { v.parameter };
                    foreach (string name in names)
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = name, value = val });
                }
                var go = idle.AddTransition(apply);
                go.hasExitTime = false;
                go.duration = 0;
                go.AddCondition(AnimatorConditionMode.If, 0, sn.pressParameter);
                var back = apply.AddTransition(idle);
                back.hasExitTime = false;
                back.duration = 0;
                back.AddCondition(AnimatorConditionMode.IfNot, 0, sn.pressParameter);
                parameters.Add(Config(sn.pressParameter, ParameterSyncType.Bool, 0, false, true));
            }

            if (!any)
            {
                generated.Remove(empty);
                UnityEngine.Object.DestroyImmediate(empty);
                UnityEngine.Object.DestroyImmediate(c);
                return null;
            }
            generated.Add(c);
            return c;
        }

        static ParameterConfig Config(string name, ParameterSyncType type, float def, bool saved, bool localOnly)
        {
            return new ParameterConfig
            {
                nameOrPrefix = name,
                remapTo = "",
                syncType = type,
                localOnly = localOnly,
                defaultValue = def,
                hasExplicitDefaultValue = true,
                saved = saved,
            };
        }
    }
}
