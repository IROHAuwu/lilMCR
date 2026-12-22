#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace lilMCR.SoftPhysics
{
    /// <summary>What the rig step created, for the FX layer and the build report.</summary>
    internal sealed class SoftRigResult
    {
        public string leftParameter, rightParameter;    // PhysBone parameter names, null when a side has no own chain
        public bool sensor;
        public int physBonesAdded, collidersAdded, contactsAdded;
        public float leftInward, rightInward;           // degrees
    }

    /// <summary>Writes PhysBones, colliders and the gravity sensor. Only ever called on the build copy of an avatar.</summary>
    internal static class SoftRig
    {
        const float SkinMargin = 0.0005f;   // keeps the inner skin half a millimetre off the middle

        public static SoftRigResult Apply(SoftPlan plan, Func<Component, bool> isAnimated, Func<Component, bool> isSwitched)
        {
            var result = new SoftRigResult();
            foreach (List<VRCPhysBoneBase> list in new[] { plan.left.own, plan.right.own, plan.both }) Wake(plan, list, isAnimated, isSwitched);
            SplitShared(plan, isAnimated, result);
            List<VRCPhysBoneColliderBase> arms = plan.quality >= SoftQuality.Ultra ? AddArms(plan, result) : null;
            result.leftParameter = ApplySide(plan, plan.left, arms, result, out result.leftInward);
            result.rightParameter = ApplySide(plan, plan.right, arms, result, out result.rightInward);
            foreach (VRCPhysBoneBase pb in plan.both) Tune(plan, null, pb, arms, false);
            if (plan.quality >= SoftQuality.High && plan.tuning.flow > 0f) result.sensor = AddSensor(plan, result);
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

        static string ApplySide(SoftPlan plan, SoftSidePlan side, List<VRCPhysBoneColliderBase> arms, SoftRigResult result, out float inward)
        {
            inward = 0f;
            if (plan.both.Count > 0 && side.own.Count == 0) return null;
            if (side.own.Count == 0)
            {
                var pb = side.main.gameObject.AddComponent<VRCPhysBone>();
                pb.rootTransform = side.main;
                pb.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
                pb.radius = LocalLength(side.main, 0.5f * side.shape.radius);
                if (side.tip == null) pb.endpointPosition = side.axis * LocalLength(side.main, side.reach);
                side.own.Add(pb);
                result.physBonesAdded++;
            }
            foreach (VRCPhysBoneBase pb in side.own) inward = Tune(plan, side, pb, arms, true);

            // All PhysBones of one side share the parameter name; an outfit variant takes over when it is switched on.
            string name = null;
            foreach (VRCPhysBoneBase pb in side.own)
                if (!string.IsNullOrEmpty(pb.parameter)) { name = pb.parameter; break; }
            if (name == null) name = side.right ? "MCR_Soft/R" : "MCR_Soft/L";
            foreach (VRCPhysBoneBase pb in side.own)
                if (string.IsNullOrEmpty(pb.parameter)) pb.parameter = name;
            return name;
        }

        static float Tune(SoftPlan plan, SoftSidePlan side, VRCPhysBoneBase pb, List<VRCPhysBoneColliderBase> arms, bool limits)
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

            bool shapes = plan.quality >= SoftQuality.Medium && side != null;
            if (shapes)
            {
                pb.maxSquish = t.squash;
                pb.maxStretch = t.squash;
                pb.stretchMotion = t.stretchMotion;
                pb.maxSquishCurve = pb.maxStretchCurve = pb.stretchMotionCurve = new AnimationCurve();
            }
            if (arms != null && pb.allowCollision != VRCPhysBoneBase.AdvancedBool.False)
            {
                if (pb.colliders == null) pb.colliders = new List<VRCPhysBoneColliderBase>();
                foreach (VRCPhysBoneColliderBase c in arms)
                    if (!pb.colliders.Contains(c)) pb.colliders.Add(c);
            }
            if (!limits || side == null)
            {
                pb.limitType = VRCPhysBoneBase.LimitType.Angle;
                pb.maxAngleX = Mathf.Max(t.pitch, t.yaw);
                return 0f;
            }

            float pitch = t.pitch / side.joints, yaw = t.yaw / side.joints;
            // Inward stops where the skin would reach the middle of the chest. A cleavage that already touches keeps 3 degrees.
            float room = Mathf.Asin(Mathf.Clamp01((side.innerGap - SkinMargin) / side.reach)) * Mathf.Rad2Deg;
            float inward = Mathf.Min(yaw, Mathf.Max(3f, room) / side.joints);
            pb.maxAngleXCurve = pb.maxAngleZCurve = pb.limitRotationXCurve = pb.limitRotationYCurve = pb.limitRotationZCurve = new AnimationCurve();
            if (plan.quality < SoftQuality.Medium)
            {
                pb.limitType = VRCPhysBoneBase.LimitType.Angle;
                pb.maxAngleX = Mathf.Min(pitch, Mathf.Max(inward, 0.5f * pitch));
                pb.limitRotation = Vector3.zero;
                return inward;
            }
            pb.limitType = VRCPhysBoneBase.LimitType.Polar;
            pb.maxAngleX = pitch;
            pb.maxAngleZ = 0.5f * (yaw + inward);
            pb.limitRotation = LimitRotation(plan.frame, side, 0.5f * (yaw - inward));
            return inward;
        }

        /// <summary>
        /// Euler offset that puts the limit's up/down axis on the chest's left-right axis and turns its middle outward.
        /// Measured in Play Mode: the limit frame starts as FromToRotation(up, bone axis); maxAngleX swings around its x,
        /// maxAngleZ around its z, and limitRotation is applied inside that frame.
        /// </summary>
        internal static Vector3 LimitRotation(SoftFrame frame, SoftSidePlan side, float outward)
        {
            Quaternion toBone = Quaternion.Inverse(side.main.rotation) * frame.rotation;
            Vector3 up = toBone * Vector3.up, right = toBone * Vector3.right;
            float sign = side.right ? 1f : -1f;
            Vector3 middle = Quaternion.AngleAxis(sign * outward, up) * side.axis;
            Vector3 x = Vector3.ProjectOnPlane(right, middle);
            if (x.sqrMagnitude < 1e-4f) return Vector3.zero;    // a bone that points sideways has no usable frame
            x.Normalize();
            Quaternion wanted = Quaternion.LookRotation(Vector3.Cross(x, middle), middle);
            Vector3 e = (Quaternion.Inverse(Quaternion.FromToRotation(Vector3.up, side.axis)) * wanted).eulerAngles;
            return new Vector3(Mathf.DeltaAngle(0f, e.x), Mathf.DeltaAngle(0f, e.y), Mathf.DeltaAngle(0f, e.z));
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
