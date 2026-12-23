#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using liltoon_MCR;

namespace lilMCR.SoftPhysics
{
    /// <summary>What the rig step created, for the FX layer and the build report.</summary>
    internal sealed class SoftRigResult
    {
        public string leftParameter, rightParameter;    // PhysBone parameter names, null when a side has no own chain
        public bool sensor;
        public int physBonesAdded, collidersAdded, contactsAdded;
        public readonly List<VRCPhysBoneBase> switchable = new List<VRCPhysBoneBase>();     // the in-game motion switch acts on these
        public int constraintsAdded;
        public float lengthUnit;                        // see SoftSwing.Unit
    }

    /// <summary>Writes PhysBones, colliders and the gravity sensor. Only ever called on the build copy of an avatar.</summary>
    internal static class SoftRig
    {
        public static SoftRigResult Apply(SoftPlan plan, Func<Component, bool> isAnimated, Func<Component, bool> isSwitched, Func<Component, bool> isEnabledAnimated)
        {
            var result = new SoftRigResult { lengthUnit = SoftSwing.Unit(plan.tuning) };
            foreach (List<VRCPhysBoneBase> list in new[] { plan.left.own, plan.right.own, plan.both }) Wake(plan, list, isAnimated, isSwitched);
            SplitShared(plan, isAnimated, result);
            List<VRCPhysBoneColliderBase> arms = plan.quality >= SoftQuality.Ultra ? AddArms(plan, result) : null;
            result.leftParameter = ApplySide(plan, plan.left, arms, result);
            result.rightParameter = ApplySide(plan, plan.right, arms, result);
            Meet(plan, result);
            foreach (VRCPhysBoneBase pb in plan.both)
            {
                Tune(plan, pb, arms);
                pb.limitType = VRCPhysBoneBase.LimitType.Angle;
                pb.maxAngleX = Mathf.Max(plan.tuning.pitch, plan.tuning.yaw);
            }
            if (plan.zoneSet != null)
            {
                plan.zoneSet.AddBones(plan);
                foreach (SoftZoneSide z in new[] { plan.zoneSet.Left, plan.zoneSet.Right })
                    if (z.physBone != null) { result.switchable.Add(z.physBone); result.physBonesAdded++; }
            }
            if (plan.skinPress)
                foreach (SoftSidePlan side in new[] { plan.left, plan.right }) { AddMarker(plan, side); result.contactsAdded++; }
            foreach (List<VRCPhysBoneBase> list in new[] { plan.left.own, plan.right.own, plan.both })
                foreach (VRCPhysBoneBase pb in list)
                {
                    // An outfit or size menu that toggles the object does not get in the way: both have to be on. Only another
                    // writer of the same checkbox would.
                    if (!pb.enabled || (isEnabledAnimated != null && isEnabledAnimated(pb))) continue;
                    result.switchable.Add(pb);
                }
            foreach (VRCPhysBoneBase pb in result.switchable) pb.resetWhenDisabled = true;
            if (plan.Flows(plan.quality)) result.sensor = AddSensor(plan, result);
            return result;
        }

        // Some avatars ship with the breast PhysBones switched off. When nothing on the avatar can switch them on, one is
        // switched on here. A chain that a menu or outfit toggles keeps its state.
        static void Wake(SoftPlan plan, List<VRCPhysBoneBase> list, Func<Component, bool> isAnimated, Func<Component, bool> isSwitched)
        {
            if (!SoftPlan.Asleep(list)) return;
            foreach (VRCPhysBoneBase b in list)
                if (isSwitched != null && isSwitched(b)) return;
            VRCPhysBoneBase pb = list[0];
            GameObject go = pb.gameObject;
            bool parentsOn = go.transform.parent == null || go.transform.parent.gameObject.activeInHierarchy;
            bool alone = go.transform.childCount == 0 && go.GetComponents<Component>().Length == 2;
            if (go.activeInHierarchy || (parentsOn && alone))
            {
                pb.enabled = true;
                go.SetActive(true);
                return;
            }
            // Switching the object on would also switch on whatever else is there, so the PhysBone moves to its own object.
            // Animated values are bound to the old place and stay there.
            if (isAnimated != null && isAnimated(pb)) return;
            var own = new GameObject("MCR_SoftBone");
            own.transform.SetParent(plan.chest, false);
            var copy = own.AddComponent<VRCPhysBone>();
            Transform root = pb.GetRootTransform();
            EditorUtility.CopySerialized(pb, copy);
            copy.rootTransform = root;
            copy.enabled = true;
            list[0] = copy;
            UnityEngine.Object.DestroyImmediate(pb);
        }

        // Left and right need their own limits and their own squash reading, so one PhysBone on the shared parent becomes two.
        static void SplitShared(SoftPlan plan, Func<Component, bool> isAnimated, SoftRigResult result)
        {
            if (plan.both.Count != 1 || plan.left.own.Count > 0 || plan.right.own.Count > 0) return;
            VRCPhysBoneBase source = plan.both[0];
            if (isAnimated != null && isAnimated(source)) return;
            foreach (SoftSidePlan side in new[] { plan.left, plan.right })
            {
                var go = new GameObject(source.name + (side.right ? "_R" : "_L"));
                go.transform.SetParent(source.transform, false);
                var copy = go.AddComponent<VRCPhysBone>();
                EditorUtility.CopySerialized(source, copy);
                copy.rootTransform = side.main;
                copy.multiChildType = VRCPhysBoneBase.MultiChildType.Ignore;
                if (!string.IsNullOrEmpty(copy.parameter)) copy.parameter += side.right ? "_R" : "_L";
                side.own.Add(copy);
                result.physBonesAdded++;
            }
            UnityEngine.Object.DestroyImmediate(source);
            result.physBonesAdded--;
            plan.both.Clear();
        }

        static string ApplySide(SoftPlan plan, SoftSidePlan side, List<VRCPhysBoneColliderBase> arms, SoftRigResult result)
        {
            if (plan.both.Count > 0 && side.own.Count == 0) return null;
            if (side.own.Count == 0)
            {
                var pb = side.main.gameObject.AddComponent<VRCPhysBone>();
                pb.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
                pb.radius = LocalLength(side.main, 0.5f * side.shape.radius);
                side.own.Add(pb);
                result.physBonesAdded++;
            }
            SoftSwing swing = SoftSwing.Of(plan.frame, side);
            swing.Tune(plan.tuning);
            Transform weight = AddSwing(side, swing, result);
            side.weight = weight;
            foreach (VRCPhysBoneBase pb in side.own)
            {
                Tune(plan, pb, arms);
                pb.rootTransform = weight.parent;
                pb.endpointPosition = Vector3.zero;
                pb.gravity = plan.tuning.gravity * swing.length / swing.Lever;      // it moves the weight by this share of the lever
                pb.limitType = VRCPhysBoneBase.LimitType.None;
                pb.maxSquish = 1f;
                pb.maxStretch = SoftSwing.MaxStretch;
                pb.stretchMotion = 1f;
                pb.maxSquishCurve = pb.maxStretchCurve = pb.stretchMotionCurve = new AnimationCurve();
            }

            // All PhysBones of one side share the parameter name; an outfit variant takes over when it is switched on.
            string name = null;
            foreach (VRCPhysBoneBase pb in side.own)
                if (!string.IsNullOrEmpty(pb.parameter)) { name = pb.parameter; break; }
            if (name == null) name = side.right ? "MCR_Soft/R" : "MCR_Soft/L";
            foreach (VRCPhysBoneBase pb in side.own)
                if (string.IsNullOrEmpty(pb.parameter)) pb.parameter = name;
            return name;
        }

        static void Tune(SoftPlan plan, VRCPhysBoneBase pb, List<VRCPhysBoneColliderBase> arms)
        {
            SoftTuning t = plan.tuning;
            pb.version = VRCPhysBoneBase.Version.Version_1_1;
            pb.integrationType = VRCPhysBoneBase.IntegrationType.Simplified;
            pb.pull = t.pull;
            pb.spring = t.spring;
            pb.stiffness = 0f;
            pb.immobileType = VRCPhysBoneBase.ImmobileType.AllMotion;
            pb.immobile = t.immobile;
            pb.gravity = t.gravity;
            pb.gravityFalloff = 1f;     // no sag at rest: the model already stands in gravity
            pb.pullCurve = pb.springCurve = pb.immobileCurve = pb.gravityCurve = pb.gravityFalloffCurve = new AnimationCurve();
            if (arms != null) Collide(pb, arms);
        }

        static void Collide(VRCPhysBoneBase pb, List<VRCPhysBoneColliderBase> with)
        {
            if (pb.allowCollision == VRCPhysBoneBase.AdvancedBool.False) return;
            if (pb.colliders == null) pb.colliders = new List<VRCPhysBoneColliderBase>();
            foreach (VRCPhysBoneColliderBase c in with)
                if (!pb.colliders.Contains(c)) pb.colliders.Add(c);
        }

        /// <summary>The hidden weight of SoftSwing and the constraints that make the bone aim at it. Returns the weight.</summary>
        static Transform AddSwing(SoftSidePlan side, SoftSwing swing, SoftRigResult result)
        {
            Transform main = side.main;
            Vector3 front = main.TransformVector(swing.arm);
            Transform holder = Node(main.parent, "MCR_SoftSwing", Vector3.zero);
            holder.SetPositionAndRotation(main.position, main.rotation * swing.toFrame);

            Transform root = Node(holder, "Lever", Vector3.zero);
            root.SetPositionAndRotation(main.position - SoftSwing.Behind * front, main.rotation);
            root.localScale = main.localScale;      // radius and collision keep the units of the bone
            Transform weight = Node(root, "Weight", (1f + SoftSwing.Behind) * swing.arm);

            // Only up/down and sideways are followed. Different amounts need one step for each.
            Transform follow = holder;
            bool even = Mathf.Abs(swing.up - swing.sideways) < 0.005f;
            if (!even)
            {
                bool lessSideways = swing.sideways < swing.up;
                follow = Follow(holder, weight, lessSideways, !lessSideways, Mathf.Min(swing.sideways, swing.up), result);
                follow = Follow(follow, weight, !lessSideways, lessSideways, 1f, result);
            }
            else follow = Follow(holder, weight, true, true, 1f, result);
            Transform target = Node(follow, "Target", Vector3.zero);
            target.position = main.position + swing.Aim * front;

            var aim = main.gameObject.AddComponent<VRCAimConstraint>();
            aim.Sources.Add(new VRCConstraintSource(target, 1f));
            aim.AimAxis = swing.arm.normalized;
            aim.WorldUp = VRCConstraintBase.WorldUpType.None;
            aim.RotationAtRest = main.localEulerAngles;
            Switch(aim, swing.share, result);
            return weight;
        }

        static Transform Follow(Transform parent, Transform source, bool x, bool y, float amount, SoftRigResult result)
        {
            Transform t = Node(parent, "Follow", Vector3.zero);
            t.position = source.position;
            var c = t.gameObject.AddComponent<VRCPositionConstraint>();
            c.Sources.Add(new VRCConstraintSource(source, 1f));
            c.PositionAtRest = t.localPosition;
            c.AffectsPositionX = x;
            c.AffectsPositionY = y;
            c.AffectsPositionZ = false;
            Switch(c, amount, result);
            return t;
        }

        static void Switch(VRCConstraintBase c, float weight, SoftRigResult result)
        {
            c.GlobalWeight = weight;
            c.Locked = true;
            c.IsActive = true;
            result.constraintsAdded++;
        }

        // Nothing stops a side at the middle of the chest, so the two have to feel each other: pushed together by the arms or a
        // hand they meet, swinging the same way they do not get in each other's way.
        static void Meet(SoftPlan plan, SoftRigResult result)
        {
            if (plan.quality < SoftQuality.Ultra || plan.left.weight == null || plan.right.weight == null) return;
            float gap = (plan.left.weight.position - plan.right.weight.position).magnitude;
            foreach ((SoftSidePlan side, SoftSidePlan other) in new[] { (plan.left, plan.right), (plan.right, plan.left) })
            {
                float own = 0f;
                foreach (VRCPhysBoneBase pb in side.own)
                {
                    float scale = Mathf.Abs(side.weight.parent.lossyScale.x);
                    pb.radius = Mathf.Min(pb.radius, 0.6f * gap / Mathf.Max(1e-6f, scale));
                    own = Mathf.Max(own, pb.radius * scale);
                }
                var go = new GameObject("MCR_SoftMeet");
                go.transform.SetParent(other.weight, false);
                var c = go.AddComponent<VRCPhysBoneCollider>();
                c.rootTransform = go.transform;
                c.shapeType = VRCPhysBoneColliderBase.ShapeType.Sphere;
                c.radius = LocalLength(go.transform, Mathf.Max(0.1f * gap, 0.98f * gap - own - 2f * plan.press));
                result.collidersAdded++;
                foreach (VRCPhysBoneBase pb in side.own) Collide(pb, new List<VRCPhysBoneColliderBase> { c });
            }
        }

        // Tells the breast profile of Skin Press where this breast is and how large: the transform's scale is the radius.
        static void AddMarker(SoftPlan plan, SoftSidePlan side)
        {
            SoftSide s = side.shape;
            Transform t = Node(side.main, "MCR_SoftBreast", Vector3.zero);
            t.position = plan.frame.ToWorld(new Vector3(s.center.x, s.center.y, s.wall + 0.45f * s.depth));
            t.localScale = Vector3.one * (Mathf.Max(s.radius, 0.6f * s.depth) / Mathf.Max(1e-6f, Mathf.Abs(side.main.lossyScale.x)));
            var sender = t.gameObject.AddComponent<VRCContactSender>();
            sender.rootTransform = t;
            sender.shapeType = ContactBase.ShapeType.Sphere;
            sender.radius = 0.5f;
            sender.localOnly = false;
            sender.collisionTags = new List<string> { side.right ? MacaronBreastPress.TagRight : MacaronBreastPress.TagLeft };
            foreach (List<VRCPhysBoneBase> list in new[] { side.own, plan.both })
                foreach (VRCPhysBoneBase pb in list)
                {
                    if (pb.ignoreTransforms == null) pb.ignoreTransforms = new List<Transform>();
                    pb.ignoreTransforms.Add(t);
                }
        }

        static float LocalLength(Transform t, float metres)
        {
            float s = t.lossyScale.x;
            return Mathf.Abs(s) > 1e-6f ? metres / Mathf.Abs(s) : metres;
        }

        static List<VRCPhysBoneColliderBase> AddArms(SoftPlan plan, SoftRigResult result)
        {
            var list = new List<VRCPhysBoneColliderBase>();
            var pairs = new[]
            {
                (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
                (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            };
            foreach ((HumanBodyBones from, HumanBodyBones to) in pairs)
            {
                Transform a = plan.animator.GetBoneTransform(from), b = plan.animator.GetBoneTransform(to);
                if (a == null || b == null) continue;
                Vector3 local = a.InverseTransformPoint(b.position);
                float length = local.magnitude;
                if (!(length > 1e-5f)) continue;
                var go = new GameObject("MCR_SoftArm");
                go.transform.SetParent(a, false);
                go.transform.localPosition = 0.5f * local;
                go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, local);
                var c = go.AddComponent<VRCPhysBoneCollider>();
                c.rootTransform = go.transform;
                c.shapeType = VRCPhysBoneColliderBase.ShapeType.Capsule;
                c.radius = 0.14f * length;
                c.height = length;
                list.Add(c);
                result.collidersAdded++;
            }
            return list;
        }

        // Lab-tested sensor: gravity 1, pull 0.6, no spring, immobile 1. The tip is within 5 degrees of straight down in
        // every pose at half, normal and double scale, and settles in about 45 ms.
        static bool AddSensor(SoftPlan plan, SoftRigResult result)
        {
            Transform chest = plan.chest;
            float scale = chest.lossyScale.x;
            if (!(Mathf.Abs(scale) > 1e-6f)) return false;
            var root = new GameObject("MCR_SoftGravity");
            root.SetActive(false);
            Transform rt = root.transform;
            rt.SetParent(chest, false);
            rt.SetPositionAndRotation(chest.position, plan.frame.rotation);
            rt.localScale = Vector3.one / scale;

            Transform joint = Node(rt, "Pendulum", Vector3.zero);
            Transform tip = Node(joint, "Tip", Vector3.down * SoftSensor.Arm);
            var pb = joint.gameObject.AddComponent<VRCPhysBone>();
            pb.rootTransform = joint;
            pb.version = VRCPhysBoneBase.Version.Version_1_1;
            pb.integrationType = VRCPhysBoneBase.IntegrationType.Simplified;
            pb.allowCollision = pb.allowGrabbing = pb.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
            pb.gravity = 1f;
            pb.gravityFalloff = 0f;
            pb.pull = 0.6f;
            pb.spring = 0f;
            pb.immobileType = VRCPhysBoneBase.ImmobileType.AllMotion;
            pb.immobile = 1f;
            result.physBonesAdded++;

            var sender = tip.gameObject.AddComponent<VRCContactSender>();
            sender.rootTransform = tip;
            sender.shapeType = ContactBase.ShapeType.Sphere;
            sender.radius = SoftSensor.Sender;
            sender.localOnly = false;
            sender.collisionTags = new List<string> { SoftSensor.Tag };
            string[] names = { SoftSensor.ParamX, SoftSensor.ParamY, SoftSensor.ParamZ };
            Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
            for (int i = 0; i < 3; i++)
            {
                Transform t = Node(rt, "Receiver" + "XYZ"[i], axes[i] * SoftSensor.Offset);
                var rx = t.gameObject.AddComponent<VRCContactReceiver>();
                rx.rootTransform = t;
                rx.shapeType = ContactBase.ShapeType.Sphere;
                rx.radius = SoftSensor.Radius;
                rx.allowSelf = true;
                rx.allowOthers = rx.localOnly = false;
                rx.collisionTags = new List<string> { SoftSensor.Tag };
                rx.receiverType = ContactReceiver.ReceiverType.Proximity;
                rx.parameter = names[i];
            }
            root.SetActive(true);
            result.contactsAdded += 4;
            return true;
        }

        static Transform Node(Transform parent, string name, Vector3 position)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = position;
            return t;
        }
    }
}
#endif
