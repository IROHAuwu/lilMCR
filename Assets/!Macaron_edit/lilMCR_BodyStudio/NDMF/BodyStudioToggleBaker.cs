using System;
using System.Collections.Generic;
using liltoon_MCR;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Layer 3 In-Game Toggle Baker:
    /// - Pass 0 (PrepareToggleTargets, before MA): configures MA Menu/Parameters/MergeAnimator, ensures
    ///   ModularAvatarScaleAdjuster targets exist for animated isolated bones, and builds an in-memory FX
    ///   AnimatorController driving isolated MA Scale Adjusters (m_Scale.*) and propagating/offset bones
    ///   while leaving all rest-pose Transform scales untouched so MA MergeArmature never inverts bindposes.
    /// - Pass 1 (MoveScaleCurvesToProxies, after MA): MA replaces each Scale Adjuster by a child object that has its scale,
    ///   so the m_Scale curves become Transform curves of that object.
    /// - Pass 2 (BakeToggleFX, after MA late-transform-stages and cloth fit, before AAO): injects cloth fit
    ///   BlendShape curves (lilMCR_BodyStudio_Fit_* 0->100) into the merged FX clips so AAO Trace and Optimize preserves them.
    /// Zero temporary .asset files are created on disk.
    /// </summary>
    public static class BodyStudioToggleBaker
    {
        private const string LayerName = "lilMCR Body Studio";
        private const string ClipPrefix = "BS_Toggle_State_";

        private sealed class ToggleBakeState
        {
            public bool Active;
            public bool IsBinary;
            public int StateCount;
            public readonly Dictionary<int, AnimationClip> StateClips = new Dictionary<int, AnimationClip>();
            // What each state multiplies the MA Scale Adjuster of a bone with.
            public readonly Dictionary<Transform, Vector3[]> IsolatedScales = new Dictionary<Transform, Vector3[]>();
        }

        private struct StateSpec
        {
            public string Name;
            public BodyMainParams Main;
            public BodyFineParams Fine;
        }

        internal static void PrepareToggleTargets(
            BuildContext ctx,
            MacaronBodyStudio studio,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            if (ctx == null || ctx.AvatarRootObject == null) return;
            var state = ctx.GetState<ToggleBakeState>();
            state.Active = false;
            state.StateClips.Clear();
            state.IsolatedScales.Clear();

            if (studio == null || studio.toggle == null || !studio.toggle.enabled)
            {
                BodyStudioMenuIntegrator.CleanupInGameToggleSetupInternal(ctx.AvatarRootObject, recordUndo: false);
                return;
            }

            if (!BodyStudioMenuIntegrator.IsModularAvatarAvailable)
            {
                Debug.LogWarning("[lilMCR Body Studio] Modular Avatar is not installed; skipping Layer 3 in-game toggle.", studio);
                return;
            }

            GameObject avatarRoot = ctx.AvatarRootObject;
            studio.toggle.Clamp();

            // Build state specifications
            var specs = BuildStateSpecs(studio, out bool isBinary);
            if (specs.Count < 2)
            {
                BodyStudioMenuIntegrator.CleanupInGameToggleSetupInternal(avatarRoot, recordUndo: false);
                return;
            }

            // Ensure MA MenuItem / Parameters exist on studio.gameObject
            BodyStudioMenuIntegrator.SyncInGameToggleSetupInternal(avatarRoot, studio, recordUndo: false);
            MacaronLightAdjuster.PlaceInRootMenu(avatarRoot, studio.gameObject);

            // Build in-memory FX controller (zero disk .asset files)
            AnimatorController controller = BuildInMemoryController(ctx, avatarRoot, studio, specs, isBinary, state, preMaBoneMap);
            if (controller == null) return;

            Type tMerge = BodyStudioMenuIntegrator.MAType("ModularAvatarMergeAnimator");
            if (tMerge == null) return;

            Component merge = studio.GetComponent(tMerge) ?? studio.gameObject.AddComponent(tMerge);
            BodyStudioMenuIntegrator.SetMember(merge, "animator", controller, true);
            BodyStudioMenuIntegrator.SetEnum(merge, "layerType", "FX", true);
            BodyStudioMenuIntegrator.SetEnum(merge, "pathMode", "Absolute", true);
            BodyStudioMenuIntegrator.SetMember(merge, "matchAvatarWriteDefaults", true, false);
            BodyStudioMenuIntegrator.SetMember(merge, "deleteAttachedAnimator", true, false);

            state.Active = true;
            state.IsBinary = isBinary;
            state.StateCount = specs.Count;
        }

        internal static void MoveScaleCurvesToProxies(BuildContext ctx)
        {
            var state = ctx.GetState<ToggleBakeState>();
            if (!state.Active || state.IsolatedScales.Count == 0) return;

            Type tScaleAdj = BodyStudioMenuIntegrator.MAType("ModularAvatarScaleAdjuster");
            GameObject avatarRoot = ctx.AvatarRootObject;
            var proxies = new List<(string path, Vector3 scale, Vector3[] byState)>(state.IsolatedScales.Count);
            foreach (var kv in state.IsolatedScales)
            {
                Transform proxy = kv.Key != null && kv.Key.GetComponent(tScaleAdj) == null ? BodyStudioBonePass.AnimatedScaleProxy(kv.Key) : null;
                if (proxy != null)
                    proxies.Add((AnimationUtility.CalculateTransformPath(proxy, avatarRoot.transform), proxy.localScale, kv.Value));
            }

            foreach (var kv in CollectStateClips(ctx, state))
            {
                foreach (AnimationClip clip in kv.Value)
                {
                    EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                    var animated = new HashSet<string>(StringComparer.Ordinal);
                    foreach (EditorCurveBinding b in bindings)
                    {
                        if (b.type == typeof(Transform) && b.propertyName.StartsWith("m_LocalScale", StringComparison.Ordinal))
                            animated.Add(b.path);
                    }

                    // A Modular Avatar version that moves the curves itself has left nothing to do.
                    var curves = new CurveBatch();
                    foreach (var (path, scale, byState) in proxies)
                    {
                        if (!animated.Contains(path))
                            curves.AddVector3Constant(path, typeof(Transform), "m_LocalScale", Vector3.Scale(scale, byState[kv.Key]));
                    }

                    foreach (EditorCurveBinding b in bindings)
                    {
                        if (b.type == tScaleAdj && AnimationUtility.GetAnimatedObject(avatarRoot, b) == null)
                            curves.Add(b, null);
                    }
                    curves.Apply(clip);
                }
            }
        }

        public static void BakeToggleFX(
            BuildContext ctx,
            MacaronBodyStudio studio,
            IReadOnlyList<ClothFitBlendShapeResult> clothShapes)
        {
            if (ctx == null || ctx.AvatarRootObject == null || studio == null || studio.toggle == null || !studio.toggle.enabled)
                return;

            var state = ctx.GetState<ToggleBakeState>();
            if (!state.Active || state.StateClips.Count == 0)
                return;

            if (clothShapes == null || clothShapes.Count == 0)
                return;

            Dictionary<int, List<AnimationClip>> clipsByStateIndex = CollectStateClips(ctx, state);

            Transform avatarTf = ctx.AvatarRootTransform;
            var curvesByState = new CurveBatch[state.StateCount];
            for (int s = 0; s < curvesByState.Length; s++)
                curvesByState[s] = new CurveBatch();
            for (int c = 0; c < clothShapes.Count; c++)
            {
                ClothFitBlendShapeResult shape = clothShapes[c];
                if (shape == null || shape.TargetRenderer == null || string.IsNullOrEmpty(shape.BlendShapeName))
                    continue;

                Mesh mesh = shape.TargetRenderer.sharedMesh;
                if (mesh == null || mesh.GetBlendShapeIndex(shape.BlendShapeName) < 0)
                    continue;

                string rPath = AnimationUtility.CalculateTransformPath(shape.TargetRenderer.transform, avatarTf);
                EditorCurveBinding binding = EditorCurveBinding.FloatCurve(
                    rPath,
                    typeof(SkinnedMeshRenderer),
                    "blendShape." + shape.BlendShapeName);

                for (int s = 0; s < state.StateCount; s++)
                {
                    float weight = state.IsBinary
                        ? (s == 1 ? 100f : 0f)
                        : (s == shape.PresetIndex ? 100f : 0f);

                    curvesByState[s].Add(binding, ConstantCurve(weight));
                }
            }

            for (int s = 0; s < curvesByState.Length; s++)
            {
                if (!clipsByStateIndex.TryGetValue(s, out List<AnimationClip> clips)) continue;
                for (int k = 0; k < clips.Count; k++)
                {
                    if (clips[k] != null)
                        curvesByState[s].Apply(clips[k]);
                }
            }
        }

        // Both the original clips and any MA-cloned clips in the merged FX controller.
        private static Dictionary<int, List<AnimationClip>> CollectStateClips(BuildContext ctx, ToggleBakeState state)
        {
            var clipsByStateIndex = new Dictionary<int, List<AnimationClip>>();
            foreach (var kv in state.StateClips)
            {
                if (kv.Value != null)
                    clipsByStateIndex[kv.Key] = new List<AnimationClip> { kv.Value };
            }

            CollectMergedFxStateClips(ctx.AvatarRootObject, state.StateCount, clipsByStateIndex);
            // Another animation of the user can have the name of one of these clips.
            foreach (List<AnimationClip> clips in clipsByStateIndex.Values)
                clips.RemoveAll(c => EditorUtility.IsPersistent(c) && !ctx.IsTemporaryAsset(c));
            return clipsByStateIndex;
        }

        /// <summary>
        /// The Animator of a humanoid keeps the joints where the avatar has them, whatever a clip says. A length that only stretches
        /// the mesh would push it past the next joint, so states of the in-game toggle leave out everything that moves a joint.
        /// Changes the studio of the build copy.
        /// </summary>
        internal static void DropJointMoves(MacaronBodyStudio studio)
        {
            if (studio == null || studio.toggle == null || !studio.toggle.enabled || !BodyStudioMenuIntegrator.IsModularAvatarAvailable) return;
            bool dropped = DropJointMoves(ref studio.main, ref studio.fine);
            if (studio.toggle.presets != null)
            {
                foreach (BodyTogglePresetEntry preset in studio.toggle.presets)
                    if (preset != null) dropped |= DropJointMoves(ref preset.main, ref preset.fine);
            }
            if (dropped)
                Debug.LogWarning("[lilMCR Body Studio] The in-game toggle cannot change lengths and joint positions (legs, arms, torso, neck, shoulders, fingers): "
                    + "they keep the original size. Turn the in-game toggle off to build them into the avatar.", studio);
        }

        private static bool DropJointMoves(ref BodyMainParams main, ref BodyFineParams fine)
        {
            BodyMainParams m = main, m0 = BodyMainParams.Default();
            BodyFineParams f = fine, f0 = BodyFineParams.Default();
            m.neckLength = m0.neckLength;
            m.shoulderWidth = m0.shoulderWidth;
            m.torsoLength = m0.torsoLength;
            m.armLength = m0.armLength;
            m.legLength = m0.legLength;
            f.collarboneLength = f0.collarboneLength;
            f.shoulderHeight = f0.shoulderHeight;
            f.shoulderPosture = f0.shoulderPosture;
            f.neckOffsetY = f0.neckOffsetY;
            f.neckOffsetZ = f0.neckOffsetZ;
            f.torsoPostureZ = f0.torsoPostureZ;
            f.spineLength = f0.spineLength;
            f.chestLength = f0.chestLength;
            f.upperArmLength = f0.upperArmLength;
            f.lowerArmLength = f0.lowerArmLength;
            f.fingerLength = f0.fingerLength;
            f.upperLegLength = f0.upperLegLength;
            f.lowerLegLength = f0.lowerLegLength;
            f.thighGap = f0.thighGap;
            f.calfLengthRatio = f0.calfLengthRatio;
            bool dropped = !m.Equals(main) || !f.Equals(fine);
            main = m;
            fine = f;
            return dropped;
        }

        private static List<StateSpec> BuildStateSpecs(MacaronBodyStudio studio, out bool isBinary)
        {
            var specs = new List<StateSpec>();
            BodyToggleSettings toggle = studio.toggle;

            if (toggle.mode == BodyToggleMode.Binary || (toggle.presets == null || toggle.presets.Count < 2))
            {
                isBinary = true;
                specs.Add(new StateSpec
                {
                    Name = "Original",
                    Main = BodyMainParams.Default(),
                    Fine = BodyFineParams.Default(),
                });
                specs.Add(new StateSpec
                {
                    Name = "Custom",
                    Main = studio.main,
                    Fine = studio.fine,
                });
                return specs;
            }

            isBinary = false;
            int count = Mathf.Min(BodyToggleSettings.MaxPresets, toggle.presets.Count);
            for (int i = 0; i < count; i++)
            {
                BodyTogglePresetEntry entry = toggle.presets[i];
                specs.Add(new StateSpec
                {
                    Name = !string.IsNullOrWhiteSpace(entry?.name) ? entry.name : ("Preset_" + i),
                    Main = entry != null ? entry.main : BodyMainParams.Default(),
                    Fine = entry != null ? entry.fine : BodyFineParams.Default(),
                });
            }
            return specs;
        }

        private static AnimatorController BuildInMemoryController(
            BuildContext ctx,
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            List<StateSpec> specs,
            bool isBinary,
            ToggleBakeState bakeState,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            BodyBoneMap map = BodyStudioBoneResolver.Resolve(avatarRoot);
            BodyProtectionSettings prot = studio.protection ?? BodyProtectionSettings.Default();
            Type tScaleAdj = BodyStudioMenuIntegrator.MAType("ModularAvatarScaleAdjuster");

            // Collect targets for each state and discover union of animated bones
            var perStateTargets = new List<Dictionary<Transform, BodyBoneTransformTarget>>(specs.Count);
            var animatedIsolated = new HashSet<Transform>();
            var animatedPropScale = new HashSet<Transform>();
            var animatedPosition = new HashSet<Transform>();

            for (int s = 0; s < specs.Count; s++)
            {
                BodyMainParams m = specs[s].Main;
                BodyFineParams f = specs[s].Fine;
                var list = BodyStudioBoneResolver.ComputeBoneTargets(avatarRoot, map, in m, in f, in prot, preMaBoneMap);
                var dict = new Dictionary<Transform, BodyBoneTransformTarget>(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    BodyBoneTransformTarget t = list[i];
                    if (t.Bone == null) continue;
                    dict[t.Bone] = t;

                    bool hasIso = t.IsIsolatedScale && (t.ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f;
                    bool hasProp = t.IsIsolatedScale
                        ? (t.HasPropagatedScale && (t.PropagatedScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f)
                        : (t.ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f;
                    if (hasIso)
                    {
                        if (tScaleAdj != null) animatedIsolated.Add(t.Bone);
                        else animatedPropScale.Add(t.Bone);
                    }
                    if (hasProp)
                    {
                        animatedPropScale.Add(t.Bone);
                    }
                    if (t.LocalPositionDelta.sqrMagnitude > 1e-12f)
                    {
                        animatedPosition.Add(t.Bone);
                    }
                }
                perStateTargets.Add(dict);
            }

            // Capture baseline (Original) values and ensure MA Scale Adjuster exists before MA ScaleAdjusterPass runs
            var baseIsolatedScale = new Dictionary<Transform, Vector3>();
            foreach (Transform b in animatedIsolated)
            {
                Component adj = b.GetComponent(tScaleAdj);
                if (adj == null)
                {
                    adj = b.gameObject.AddComponent(tScaleAdj);
                    BodyStudioBonePass.WriteMAScale(adj, Vector3.one);
                }
                baseIsolatedScale[b] = BodyStudioBonePass.ReadMAScale(adj);
            }
            var baseLocalScale = new Dictionary<Transform, Vector3>();
            foreach (Transform b in animatedPropScale)
                baseLocalScale[b] = b.localScale;
            var baseLocalPos = new Dictionary<Transform, Vector3>();
            foreach (Transform b in animatedPosition)
                baseLocalPos[b] = b.localPosition;

            var controller = new AnimatorController { name = "lilMCR_BodyStudio_FX" };
            ctx.AssetSaver.SaveAsset(controller);

            string paramName = BodyStudioMenuIntegrator.GetPrimaryParameterName(studio.toggle);
            if (isBinary)
            {
                controller.AddParameter(new AnimatorControllerParameter
                {
                    name = paramName,
                    type = AnimatorControllerParameterType.Bool,
                    defaultBool = studio.toggle.defaultToCustom,
                });
            }
            else
            {
                controller.AddParameter(new AnimatorControllerParameter
                {
                    name = paramName,
                    type = AnimatorControllerParameterType.Int,
                    defaultInt = Mathf.Clamp(studio.toggle.defaultPresetIndex, 0, specs.Count - 1),
                });
            }

            controller.AddLayer(LayerName);
            AnimatorControllerLayer[] layers = controller.layers;
            layers[0].defaultWeight = 1f;
            AnimatorStateMachine sm = layers[0].stateMachine;
            if (sm != null) ctx.AssetSaver.SaveAsset(sm);

            Transform avatarTf = avatarRoot.transform;
            var states = new AnimatorState[specs.Count];

            for (int s = 0; s < specs.Count; s++)
            {
                var clip = new AnimationClip { name = ClipPrefix + s };
                var dict = perStateTargets[s];
                var curves = new CurveBatch();

                foreach (Transform b in animatedIsolated)
                {
                    Vector3 baseS = baseIsolatedScale[b];
                    Vector3 delta = dict.TryGetValue(b, out BodyBoneTransformTarget t) && t.IsIsolatedScale
                        ? t.ScaleMultiplier
                        : Vector3.one;
                    if (!bakeState.IsolatedScales.TryGetValue(b, out Vector3[] byState))
                        bakeState.IsolatedScales[b] = byState = new Vector3[specs.Count];
                    byState[s] = delta;
                    Vector3 finalS = Vector3.Scale(baseS, delta);
                    string path = AnimationUtility.CalculateTransformPath(b, avatarTf);
                    curves.AddVector3Constant(path, tScaleAdj, "m_Scale", finalS);
                }

                foreach (Transform b in animatedPropScale)
                {
                    Vector3 baseS = baseLocalScale[b];
                    Vector3 delta = Vector3.one;
                    if (dict.TryGetValue(b, out BodyBoneTransformTarget t))
                    {
                        if (t.IsIsolatedScale)
                        {
                            if (tScaleAdj == null)
                                delta = t.HasPropagatedScale ? Vector3.Scale(t.PropagatedScaleMultiplier, t.ScaleMultiplier) : t.ScaleMultiplier;
                            else
                                delta = t.HasPropagatedScale ? t.PropagatedScaleMultiplier : Vector3.one;
                        }
                        else
                        {
                            delta = t.ScaleMultiplier;
                        }
                    }
                    Vector3 finalS = Vector3.Scale(baseS, delta);
                    string path = AnimationUtility.CalculateTransformPath(b, avatarTf);
                    curves.AddVector3Constant(path, typeof(Transform), "m_LocalScale", finalS);
                }

                foreach (Transform b in animatedPosition)
                {
                    Vector3 baseP = baseLocalPos[b];
                    Vector3 deltaP = dict.TryGetValue(b, out BodyBoneTransformTarget t) ? t.LocalPositionDelta : Vector3.zero;
                    Vector3 finalP = baseP + deltaP;
                    string path = AnimationUtility.CalculateTransformPath(b, avatarTf);
                    curves.AddVector3Constant(path, typeof(Transform), "m_LocalPosition", finalP);
                }

                curves.Apply(clip);
                ctx.AssetSaver.SaveAsset(clip);
                bakeState.StateClips[s] = clip;

                AnimatorState st = sm.AddState(specs[s].Name);
                st.motion = clip;
                st.writeDefaultValues = false;
                states[s] = st;
            }

            if (isBinary)
            {
                sm.defaultState = studio.toggle.defaultToCustom ? states[1] : states[0];

                AnimatorStateTransition toCustom = states[0].AddTransition(states[1]);
                toCustom.hasExitTime = false;
                toCustom.duration = 0f;
                toCustom.AddCondition(AnimatorConditionMode.If, 0f, paramName);

                AnimatorStateTransition toOrig = states[1].AddTransition(states[0]);
                toOrig.hasExitTime = false;
                toOrig.duration = 0f;
                toOrig.AddCondition(AnimatorConditionMode.IfNot, 0f, paramName);
            }
            else
            {
                int defIdx = Mathf.Clamp(studio.toggle.defaultPresetIndex, 0, states.Length - 1);
                sm.defaultState = states[defIdx];

                for (int s = 0; s < states.Length; s++)
                {
                    AnimatorStateTransition anyTr = sm.AddAnyStateTransition(states[s]);
                    anyTr.hasExitTime = false;
                    anyTr.duration = 0f;
                    anyTr.canTransitionToSelf = false;
                    anyTr.AddCondition(AnimatorConditionMode.Equals, s, paramName);
                }
            }

            controller.layers = layers;
            return controller;
        }

        private static void CollectMergedFxStateClips(
            GameObject avatarRoot,
            int stateCount,
            Dictionary<int, List<AnimationClip>> clipsByStateIndex)
        {
            foreach (Component comp in avatarRoot.GetComponents<Component>())
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                using (var so = new SerializedObject(comp))
                {
                    SerializedProperty baseLayers = so.FindProperty("baseAnimationLayers");
                    if (baseLayers == null || !baseLayers.isArray) continue;

                    for (int i = 0; i < baseLayers.arraySize; i++)
                    {
                        SerializedProperty layerProp = baseLayers.GetArrayElementAtIndex(i);
                        SerializedProperty isDef = layerProp.FindPropertyRelative("isDefault");
                        if (isDef != null && isDef.boolValue) continue;

                        var ac = layerProp.FindPropertyRelative("animatorController")?.objectReferenceValue as AnimatorController;
                        if (ac == null) continue;

                        foreach (AnimatorControllerLayer acLayer in ac.layers)
                        {
                            if (acLayer == null || acLayer.stateMachine == null) continue;
                            CollectStateMachineClips(acLayer.stateMachine, stateCount, clipsByStateIndex);
                        }
                    }
                }
            }
        }

        private static void CollectStateMachineClips(
            AnimatorStateMachine sm,
            int stateCount,
            Dictionary<int, List<AnimationClip>> clipsByStateIndex)
        {
            if (sm == null) return;
            foreach (ChildAnimatorState childState in sm.states)
            {
                AnimationClip clip = childState.state != null ? childState.state.motion as AnimationClip : null;
                if (clip == null || string.IsNullOrEmpty(clip.name)) continue;
                if (!clip.name.StartsWith(ClipPrefix, StringComparison.Ordinal)) continue;

                if (int.TryParse(clip.name.Substring(ClipPrefix.Length), out int idx)
                    && idx >= 0 && idx < stateCount)
                {
                    if (!clipsByStateIndex.TryGetValue(idx, out List<AnimationClip> list))
                    {
                        list = new List<AnimationClip>();
                        clipsByStateIndex[idx] = list;
                    }
                    if (!list.Contains(clip)) list.Add(clip);
                }
            }
            foreach (ChildAnimatorStateMachine sub in sm.stateMachines)
            {
                if (sub.stateMachine != null)
                    CollectStateMachineClips(sub.stateMachine, stateCount, clipsByStateIndex);
            }
        }

        // SetEditorCurve rebuilds the whole clip after every curve, SetEditorCurves once.
        private sealed class CurveBatch
        {
            private readonly List<EditorCurveBinding> _bindings = new List<EditorCurveBinding>();
            private readonly List<AnimationCurve> _curves = new List<AnimationCurve>();

            public void Add(EditorCurveBinding binding, AnimationCurve curve)
            {
                _bindings.Add(binding);
                _curves.Add(curve);
            }

            public void AddVector3Constant(string path, Type targetType, string propertyPrefix, Vector3 value)
            {
                Add(EditorCurveBinding.FloatCurve(path, targetType, propertyPrefix + ".x"), ConstantCurve(value.x));
                Add(EditorCurveBinding.FloatCurve(path, targetType, propertyPrefix + ".y"), ConstantCurve(value.y));
                Add(EditorCurveBinding.FloatCurve(path, targetType, propertyPrefix + ".z"), ConstantCurve(value.z));
            }

            public void Apply(AnimationClip clip)
            {
                if (_bindings.Count > 0) AnimationUtility.SetEditorCurves(clip, _bindings.ToArray(), _curves.ToArray());
            }
        }

        private static AnimationCurve ConstantCurve(float value)
        {
            return AnimationCurve.Constant(0f, 1f / 60f, value);
        }
    }
}
