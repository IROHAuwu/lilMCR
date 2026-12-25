#if UNITY_EDITOR && VRC_SDK_VRCSDK3
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;

namespace liltoon_MCR
{
    /// <summary>
    /// "Lock to World" of the Light Adjuster's shadow direction submenu: the shadow direction the avatar has at that moment
    /// stays where it is in the world while the avatar turns.
    ///
    ///  - PCSS: a rotation constraint on lilMCR_PCSS_Light follows the light's own parent (the same rotation as without it)
    ///    until the menu turns Freeze To World on. The Heading / Direction angles below it still work while locked.
    ///  - Contact Shadow is computed in the material, which cannot read a transform. "World Lock" below the adjuster has a
    ///    second frame that is frozen together with the light, and a frame that always faces the world axes. A contact
    ///    sender on the first, seen by two proximity receivers on the second, gives the world X and Z of the locked
    ///    front (_MCR_AdjShadowLockX / Z). Every client measures this itself: only the menu toggle is synced.
    ///
    /// Every client freezes the direction when it receives the toggle, so somebody who joins later freezes the direction
    /// the avatar has when it loads for them.
    /// </summary>
    internal static class MacaronShadowLock
    {
        internal const string Parameter = "Macaron/ShadowLock";
        internal const string LayerName = "Macaron Shadow World Lock";
        internal const string ObjectName = "World Lock";
        private const string ParameterX = "Macaron/ShadowLockX";
        private const string ParameterZ = "Macaron/ShadowLockZ";
        private const string FrozenName = "Frozen", UpName = "Up", WorldName = "World";
        private const string UndoName = "Macaron Light Adjuster";

        // The sender is never at a receiver's center or edge, so a receiver that does not work (0) gives no valid front.
        private const float Arm = 0.1f, Offset = 0.125f, Radius = 0.25f, SenderRadius = 0.001f;
        private const string Tag = "MCR_ShadowLock";

        /// <summary>Receiver value when the locked front has component u (-1 to 1) along the receiver's world axis.</summary>
        internal static float Proximity(float u)
        {
            return 1f - (Mathf.Sqrt(Arm * Arm + Offset * Offset - 2f * Arm * Offset * u) - SenderRadius) / Radius;
        }

        // The inverse of Proximity. It is quadratic, so two keys with the exact slopes hold it without error.
        private static AnimationCurve DecodeCurve()
        {
            var keys = new Keyframe[2];
            for(int i = 0; i < 2; i++)
            {
                float distance = (1f - i) * Radius + SenderRadius;
                float slope = distance * Radius / (Arm * Offset);
                keys[i] = new Keyframe(i, (Arm * Arm + Offset * Offset - distance * distance) / (2f * Arm * Offset), slope, slope);
            }
            return new AnimationCurve(keys);
        }

        //------------------------------------------------------------------------------------------
        // Objects

        /// <summary>Creates or refreshes the measuring objects below the adjuster.</summary>
        internal static void Ensure(GameObject avatar, Transform adjuster)
        {
            Transform root = Child(adjuster, ObjectName, Vector3.zero);
            Transform frozen = Child(root, FrozenName, Vector3.zero);
            Transform up = Child(root, UpName, Vector3.up);
            Transform world = Child(root, WorldName, Vector3.zero);

            Follow(frozen, avatar.transform);
            if(frozen.GetComponent<VRCContactSender>() == null)
            {
                var sender = Undo.AddComponent<VRCContactSender>(frozen.gameObject);
                sender.shapeType = ContactBase.ShapeType.Sphere;
                sender.radius = SenderRadius;
                sender.position = Vector3.forward * Arm;
                sender.collisionTags = new List<string> { Tag };
                MacaronLightAdjuster.Dirty(sender);
            }
            if(world.GetComponent<VRCAimConstraint>() == null)
            {
                // Y toward the avatar's up, Z as close as possible to the world's Z.
                var aim = Undo.AddComponent<VRCAimConstraint>(world.gameObject);
                aim.Sources.Add(new VRCConstraintSource(up, 1f));
                aim.AimAxis = Vector3.up;
                aim.UpAxis = Vector3.forward;
                aim.WorldUp = VRCConstraintBase.WorldUpType.Vector;
                aim.WorldUpVector = Vector3.forward;
                aim.GlobalWeight = 1f; aim.Locked = true; aim.IsActive = true;
                aim.ApplyConfigurationChanges();
                MacaronLightAdjuster.Dirty(aim);
            }
            if(world.GetComponent<VRCContactReceiver>() == null)
            {
                for(int i = 0; i < 2; i++)
                {
                    var receiver = Undo.AddComponent<VRCContactReceiver>(world.gameObject);
                    receiver.shapeType = ContactBase.ShapeType.Sphere;
                    receiver.radius = Radius;
                    receiver.position = (i == 0 ? Vector3.right : Vector3.forward) * Offset;
                    receiver.allowSelf = true;
                    receiver.allowOthers = false;
                    receiver.collisionTags = new List<string> { Tag };
                    receiver.receiverType = ContactReceiver.ReceiverType.Proximity;
                    receiver.parameter = i == 0 ? ParameterX : ParameterZ;
                    MacaronLightAdjuster.Dirty(receiver);
                }
            }
        }

        /// <summary>Removes everything Ensure and AddFreezeLayer added to the avatar.</summary>
        internal static void Remove(GameObject avatar)
        {
            Transform rig = MacaronContainer.FindPcssRig(avatar);
            VRCRotationConstraint constraint = rig != null ? rig.GetComponent<VRCRotationConstraint>() : null;
            if(constraint != null && IsOurs(constraint)) Undo.DestroyObjectImmediate(constraint);

            Transform adjuster = MacaronLightAdjuster.FindAdjuster(avatar);
            Transform root = adjuster != null ? adjuster.Find(ObjectName) : null;
            // Inside a Prefab the object stays; without the controller's layers it does nothing.
            if(root != null && MacaronContainer.CanRestructure(root.gameObject)) Undo.DestroyObjectImmediate(root.gameObject);
        }

        private static Transform Child(Transform parent, string name, Vector3 position)
        {
            Transform t = parent.Find(name);
            if(t != null) return t;
            var go = new GameObject(name);
            go.transform.localPosition = position;   // before it is registered: a later change would be lost on Redo
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            Undo.SetTransformParent(go.transform, parent, false, UndoName);
            return go.transform;
        }

        // Another constraint on the light, or one that is always frozen, is the user's own setup.
        private static bool IsOurs(VRCRotationConstraint constraint)
        {
            if(constraint.FreezeToWorld || constraint.Sources.Count != 1) return false;
            Transform source = constraint.Sources[0].SourceTransform;
            return source != null && source != constraint.transform && constraint.transform.IsChildOf(source);
        }

        // Keeps the rotation t has below source. False when t has a constraint of the user's own.
        private static bool Follow(Transform t, Transform source)
        {
            Vector3 offset = (Quaternion.Inverse(source.rotation) * t.rotation).eulerAngles;
            var constraint = t.GetComponent<VRCRotationConstraint>();
            if(constraint != null)
            {
                if(!IsOurs(constraint)) return false;
                if(constraint.Sources[0].SourceTransform == source
                   && Quaternion.Angle(Quaternion.Euler(constraint.RotationOffset), Quaternion.Euler(offset)) < 0.01f) return true;
                Undo.RecordObject(constraint, UndoName);
                constraint.Sources.Clear();
            }
            else constraint = Undo.AddComponent<VRCRotationConstraint>(t.gameObject);
            constraint.Sources.Add(new VRCConstraintSource(source, 1f));
            constraint.RotationOffset = offset;
            constraint.RotationAtRest = t.localEulerAngles;
            constraint.GlobalWeight = 1f; constraint.Locked = true; constraint.IsActive = true;
            constraint.SolveInLocalSpace = false;
            constraint.RebakeOffsetsWhenUnfrozen = false;   // unlocking goes back to the direction relative to the avatar
            constraint.FreezeToWorld = false;
            constraint.ApplyConfigurationChanges();
            MacaronLightAdjuster.Dirty(constraint);
            return true;
        }

        //------------------------------------------------------------------------------------------
        // Controller

        /// <summary>Writes the measured front to the materials (the menu toggle's own layer writes _MCR_AdjShadowLock).</summary>
        internal static void AddMeasureLayers(AnimatorController controller, Transform avatarRoot, List<Renderer> renderers)
        {
            for(int i = 0; i < 2; i++)
            {
                string parameter = i == 0 ? ParameterX : ParameterZ;
                controller.AddParameter(new AnimatorControllerParameter
                {
                    name = parameter, type = AnimatorControllerParameterType.Float, defaultFloat = Proximity(i),   // front = +Z
                });
                string name = "Macaron " + (i == 0 ? "ShadowLockX" : "ShadowLockZ");
                AnimatorStateMachine sm = AddLayer(controller, name);
                var clip = new AnimationClip { name = name };
                AnimationCurve curve = DecodeCurve();
                foreach(Renderer r in renderers)
                    clip.SetCurve(AnimationUtility.CalculateTransformPath(r.transform, avatarRoot), r.GetType(),
                        "material._MCR_Adj" + (i == 0 ? "ShadowLockX" : "ShadowLockZ"), curve);
                AssetDatabase.AddObjectToAsset(clip, controller);
                AnimatorState state = sm.AddState("Value");
                state.motion = clip;
                state.timeParameterActive = true;
                state.timeParameter = parameter;
                state.writeDefaultValues = false;
                sm.defaultState = state;
            }
        }

        /// <summary>
        /// Freezes the PCSS light and the measured frame together. Without a PCSS light to agree with, materials in world
        /// space already have a direction that stays in the world: _MCR_AdjShadowLock = 2 (instead of the 1 of the menu
        /// toggle's own layer, which comes before this one) keeps it. Rebuilt whenever the avatar's lights change.
        /// </summary>
        internal static void AddFreezeLayer(AnimatorController controller, Transform avatarRoot, List<Renderer> renderers)
        {
            var targets = new List<Transform>();
            Transform adjuster = MacaronLightAdjuster.FindAdjuster(avatarRoot.gameObject);
            Transform frozen = adjuster != null ? adjuster.Find(ObjectName + "/" + FrozenName) : null;
            if(frozen != null) targets.Add(frozen);
            bool pcss = false;
            Transform rig = MacaronContainer.FindPcssRig(avatarRoot.gameObject);
            Light light = rig != null ? rig.GetComponentInChildren<Light>(true) : null;
            // "Remove PCSS" can only switch off a light that is part of a Prefab, object and component. Only the object off: a menu toggle that starts off.
            if(light != null && rig.parent != null && (rig.gameObject.activeSelf || light.enabled))
            {
                if(Follow(rig, rig.parent)) { targets.Add(rig); pcss = true; }
                else Debug.LogWarning("[lilMCR Light Adjuster] " + rig.name + " has a rotation constraint of its own; Lock to World does not change it.", rig);
            }
            if(targets.Count == 0) return;

            AnimatorStateMachine sm = AddLayer(controller, LayerName);
            var states = new AnimatorState[2];
            for(int i = 0; i < 2; i++)
            {
                var clip = new AnimationClip { name = i == 0 ? "Shadow Follows Avatar" : "Shadow Locked to World" };
                foreach(Transform t in targets)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(t, avatarRoot),
                        typeof(VRCRotationConstraint), "FreezeToWorld"), AnimationCurve.Constant(0f, 1f / 60f, i));
                if(!pcss)
                    foreach(Renderer r in renderers)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(r.transform, avatarRoot),
                            r.GetType(), "material._MCR_AdjShadowLock"), AnimationCurve.Constant(0f, 1f / 60f, i * 2f));
                AssetDatabase.AddObjectToAsset(clip, controller);
                states[i] = sm.AddState(i == 0 ? "Off" : "On");
                states[i].motion = clip;
                states[i].writeDefaultValues = false;
            }
            sm.defaultState = states[0];
            for(int i = 0; i < 2; i++)
            {
                AnimatorStateTransition t = states[i].AddTransition(states[1 - i]);
                t.hasExitTime = false; t.duration = 0f;
                t.AddCondition(i == 0 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, Parameter);
            }
        }

        private static AnimatorStateMachine AddLayer(AnimatorController controller, string name)
        {
            controller.AddLayer(name);
            AnimatorControllerLayer[] layers = controller.layers;
            layers[layers.Length - 1].defaultWeight = 1f;
            controller.layers = layers;
            return layers[layers.Length - 1].stateMachine;
        }
    }
}
#endif
