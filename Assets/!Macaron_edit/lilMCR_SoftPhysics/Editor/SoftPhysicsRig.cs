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
        public readonly List<VRCConstraintBase> lying = new List<VRCConstraintBase>();      // weight 1 = flat on the back
        public int constraintsAdded;
        public float lengthUnit;                        // see SoftSwing.Unit
        public float sag;                               // see SoftSwing.Sag, 0 when nothing corrects it
    }

    /// <summary>Writes PhysBones, colliders and the gravity sensor. Only ever called on the build copy of an avatar.</summary>
    internal static class SoftRig
    {
        /// <param name="isAnimated">Any property of the PhysBone is animated.</param>
        /// <param name="isTuned">The same without its checkbox.</param>
        /// <param name="isRead">Something on the avatar uses what a PhysBone with this parameter name reports.</param>
        public static SoftRigResult Apply(SoftPlan plan, Func<Component, bool> isAnimated, Func<Component, bool> isTuned, Func<Component, bool> isSwitched, Func<Component, bool> isEnabledAnimated,
            Func<string, bool> isRead)
        {
            List<VRCPhysBoneBase> unused = LeaveOut(plan, isSwitched);
            var result = new SoftRigResult { lengthUnit = SoftSwing.Unit(plan.tuning), sag = plan.Flows(plan.quality) ? SoftSwing.Sag(plan.tuning) : 0f };
            foreach (List<VRCPhysBoneBase> list in new[] { plan.left.own, plan.right.own, plan.both }) Wake(plan, list, list == plan.left.own ? "_L" : list == plan.right.own ? "_R" : "", isTuned, isSwitched);
            SplitShared(plan, isAnimated, result);
            // The preview's slider can bring the arms in later.
            List<VRCPhysBoneColliderBase> arms = plan.ArmsPush || (plan.range.HasValue && plan.quality >= SoftQuality.Ultra) ? AddArms(plan, result) : null;
            result.leftParameter = ApplySide(plan, plan.left, arms, isSwitched, isRead, result);
            result.rightParameter = ApplySide(plan, plan.right, arms, isSwitched, isRead, result);
            // With one name for both, each side would show how far the other one is pressed.
            if (result.rightParameter != null && result.rightParameter == result.leftParameter && !isRead(result.leftParameter))
            {
                foreach (VRCPhysBoneBase pb in plan.right.own)
                    if (pb.parameter == result.rightParameter) pb.parameter += "_R";
                result.rightParameter += "_R";
            }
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
            // What was added below the bones is not theirs to move, and VRChat ranks a chain by its length even when it is off.
            unused.AddRange(plan.both);
            foreach (VRCPhysBoneBase pb in unused)
                foreach (Transform t in pb.GetRootTransform().GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("MCR_Soft", StringComparison.Ordinal) && !t.parent.name.StartsWith("MCR_Soft", StringComparison.Ordinal) && (pb.ignoreTransforms == null || !pb.ignoreTransforms.Contains(t))) Ignore(pb, t);
            if (plan.Flows(plan.quality)) result.sensor = AddSensor(plan, result);
            return result;
        }

        // A chain that was replaced by another one and left on the avatar, switched off. Waking it as well would move the same bones
        // twice.
        static List<VRCPhysBoneBase> LeaveOut(SoftPlan plan, Func<Component, bool> isSwitched)
        {
            var unused = new List<VRCPhysBoneBase>();
            bool Unused(List<VRCPhysBoneBase> list) { return SoftPlan.Asleep(list) && !list.Exists(pb => isSwitched(pb)); }
            void Drop(List<VRCPhysBoneBase> list) { unused.AddRange(list); list.Clear(); }
            if (plan.both.Count == 0 || plan.left.own.Count + plan.right.own.Count == 0) return unused;
            if (Unused(plan.both)) Drop(plan.both);
            else if (!SoftPlan.Asleep(plan.both))
                foreach (SoftSidePlan side in new[] { plan.left, plan.right })
                    if (Unused(side.own)) Drop(side.own);
            return unused;
        }

        /// <summary>
        /// An animation reaches only the first PhysBone of an object. The others get an object of their own, so the motion switch
        /// does not act on somebody else's.
        /// </summary>
        public static void Separate(SoftPlan plan, SoftRigResult result, Func<Component, bool> isSwitched)
        {
            Transform avatar = plan.animator.transform;
            int made = 0;
            for (int i = 0; i < result.switchable.Count; i++)
            {
                VRCPhysBoneBase pb = result.switchable[i];
                if (pb.GetComponent(pb.GetType()) == pb) continue;
                // A new object below a chain would become part of it. On the chest it would miss what switches the old one.
                bool inChain = Array.Exists(avatar.GetComponentsInChildren<VRCPhysBoneBase>(true), b => pb.transform.IsChildOf(b.GetRootTransform()));
                if (inChain && isSwitched(pb)) continue;
                var own = new GameObject("MCR_SoftMotion" + ++made);
                own.transform.SetParent(inChain ? plan.chest : pb.transform, false);
                var copy = own.AddComponent<VRCPhysBone>();
                Transform root = pb.GetRootTransform();
                EditorUtility.CopySerialized(pb, copy);
                copy.rootTransform = root;
                result.switchable[i] = copy;
                foreach (List<VRCPhysBoneBase> list in new[] { plan.left.own, plan.right.own, plan.both })
                    if (list.IndexOf(pb) is int at && at >= 0) list[at] = copy;
                UnityEngine.Object.DestroyImmediate(pb);
            }
        }

        // Some avatars ship with the breast PhysBones switched off, some of them until a size menu is used. Whoever adds Soft
        // Physics wants to see them move, as in the preview, so a side's only chain is switched on here, out of reach of the
        // animation that would switch it off again. Several chains that a menu picks from keep their state.
        static void Wake(SoftPlan plan, List<VRCPhysBoneBase> list, string side, Func<Component, bool> isTuned, Func<Component, bool> isSwitched)
        {
            if (!SoftPlan.Asleep(list)) return;
            bool switched = isSwitched != null && list.Exists(b => isSwitched(b));
            if (switched && list.Count > 1) return;
            VRCPhysBoneBase pb = list[0];
            GameObject go = pb.gameObject;
            bool parentsOn = go.transform.parent == null || go.transform.parent.gameObject.activeInHierarchy;
            bool alone = go.transform.childCount == 0 && go.GetComponents<Component>().Length == 2;
            if (!switched && (go.activeInHierarchy || (parentsOn && alone)))
            {
                pb.enabled = true;
                go.SetActive(true);
                return;
            }
            // Switching the object on would also switch on whatever else is there, so the PhysBone moves to its own object.
            // Animated values are bound to the old place and stay there.
            if (isTuned != null && isTuned(pb)) return;
            var own = new GameObject("MCR_SoftBone" + side);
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

        static string ApplySide(SoftPlan plan, SoftSidePlan side, List<VRCPhysBoneColliderBase> arms, Func<Component, bool> isSwitched, Func<string, bool> isRead, SoftRigResult result)
        {
            if (plan.both.Count > 0 && side.own.Count == 0) return null;
            if (side.own.Count == 0)
            {
                var pb = side.main.gameObject.AddComponent<VRCPhysBone>();
                pb.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
                side.own.Add(pb);
                result.physBonesAdded++;
            }
            SoftSwing swing = SoftSwing.Of(plan.frame, side);
            swing.Tune(plan.tuning);
            Transform weight = AddSwing(plan, side, swing, result);
            side.weight = weight;
            // Outfits that a menu picks from take turns on one lever. But next to a chain that is always on, a second one would
            // write the same transforms, and what only one of them feels (a hand that grabs it) would be undone by the other. So it
            // gets a lever of its own, where it still feeds its parameters.
            VRCPhysBoneBase lead = side.own.Count > 1 ? side.own.Find(pb => SoftPlan.IsOn(pb) && (isSwitched == null || !isSwitched(pb))) : null;
            int twins = 0;
            foreach (VRCPhysBoneBase pb in side.own)
            {
                Tune(plan, pb, arms);
                pb.rootTransform = weight.parent;
                if (lead != null && pb != lead)
                {
                    pb.rootTransform = UnityEngine.Object.Instantiate(weight.parent.gameObject, weight.parent.parent).transform;
                    pb.rootTransform.name = weight.parent.name + ++twins;
                    pb.allowGrabbing = pb.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
                }
                // One ball around the weight, as large as the breast. The start of the lever is behind the back and must not touch
                // anything: with a radius of 0 there, SDK 3.10.7 collides with the ball alone (measured in Play Mode).
                pb.radius = LocalLength(weight.parent, plan.BallOf(side));
                pb.radiusCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
                pb.endpointPosition = Vector3.zero;
                pb.gravity = plan.tuning.gravity * swing.length / swing.Lever;      // it moves the weight by this share of the lever
                pb.limitType = VRCPhysBoneBase.LimitType.None;
                pb.maxSquish = 1f;
                pb.maxStretch = SoftSwing.MaxStretch;
                pb.stretchMotion = 1f;
                pb.maxSquishCurve = pb.maxStretchCurve = pb.stretchMotionCurve = new AnimationCurve();
            }

            // All PhysBones of one side share the parameter name; an outfit variant takes over when it is switched on.
            string name = lead != null && !string.IsNullOrEmpty(lead.parameter) ? lead.parameter : null;
            foreach (VRCPhysBoneBase pb in side.own)
                if (name == null && lead == null && !string.IsNullOrEmpty(pb.parameter)) { name = pb.parameter; break; }
            if (name == null) name = side.right ? "MCR_Soft/R" : "MCR_Soft/L";
            foreach (VRCPhysBoneBase pb in side.own)
            {
                if (string.IsNullOrEmpty(pb.parameter) && (lead == null || pb == lead)) pb.parameter = name;
                else if (lead != null && pb != lead && pb.parameter == name) pb.parameter = "";
                else if (lead == null && pb.parameter != name && !isRead(pb.parameter)) pb.parameter = name;
            }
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
            if (pb.colliders != null)
                pb.colliders.RemoveAll(c => c == null || plan.walls.Contains(c) && !plan.both.Contains(pb) || plan.Replaced(c));       // one that could not be split keeps its own feel
            if (arms != null) Collide(pb, arms);
        }

        // "Allow Collision" is about the hands of the players. What is in the list collides either way.
        static void Collide(VRCPhysBoneBase pb, List<VRCPhysBoneColliderBase> with)
        {
            if (pb.colliders == null) pb.colliders = new List<VRCPhysBoneColliderBase>();
            foreach (VRCPhysBoneColliderBase c in with)
                if (!pb.colliders.Contains(c)) pb.colliders.Add(c);
        }

        /// <summary>The hidden weight of SoftSwing and the constraints that make the bone aim at it. Returns the weight.</summary>
        static Transform AddSwing(SoftPlan plan, SoftSidePlan side, SoftSwing swing, SoftRigResult result)
        {
            Transform main = side.main;
            Vector3 front = main.TransformVector(swing.arm);
            // Animations find an object by its path. Both sides often hang on the same bone and need names of their own.
            Transform holder = Node(main.parent, "MCR_SoftSwing" + (side.right ? "_R" : "_L"), Vector3.zero);
            holder.SetPositionAndRotation(main.position, main.rotation * swing.toFrame);

            // Lying on the back, the whole PhysBone turns outward and keeps the weight in the breast, where gravity alone would sink
            // it into the chest. It moves on from there as usual, so arms meet the breast where it is seen.
            Transform place = holder, ahead = null;
            float outward = 0f;
            if (plan.Flows(plan.quality))
            {
                outward = side.shape.sign * SoftPlan.Outward(side, swing, plan.tuning) * Mathf.Rad2Deg;
                Vector3 lift = plan.frame.rotation * new Vector3(0f, 0f, plan.tuning.gravity * swing.length);
                place = Lean<VRCParentConstraint>(holder, "Rest", lift, outward, result);
                // The bone takes only a share of the turn it is shown, so it is shown more.
                if (outward != 0f) ahead = Lean<VRCRotationConstraint>(holder, "Ahead", Vector3.zero, outward / swing.Aim, result);
            }

            Transform root = Node(place, "Lever", Vector3.zero);
            root.SetPositionAndRotation(main.position - SoftSwing.Behind * front, main.rotation);
            root.localScale = main.localScale;      // radius and collision keep the units of the bone
            Transform weight = Node(root, "Weight", (1f + SoftSwing.Behind) * swing.arm);

            // Only up/down and sideways are followed. Different amounts need one step for each.
            Transform follow = place, source = weight;
            if (ahead != null)
            {
                // What the weight does in its own turned frame, once more in the frame that is turned further.
                source = Follow(place, weight, true, true, 1f, result);
                follow = ahead;
            }
            if (!swing.Even)
            {
                bool lessSideways = swing.sideways < swing.up;
                follow = Follow(follow, source, lessSideways, !lessSideways, Mathf.Min(swing.sideways, swing.up), result);
                follow = Follow(follow, source, !lessSideways, lessSideways, 1f, result);
            }
            else follow = Follow(follow, source, true, true, 1f, result);
            Transform target = Node(follow, "Target", Vector3.zero);
            target.position = main.position + swing.Aim * front;

            var aim = main.gameObject.AddComponent<VRCAimConstraint>();
            aim.Sources.Add(new VRCConstraintSource(target, 1f));
            aim.AimAxis = swing.arm.normalized;
            // Without an up axis the constraint would take it from the world and roll the bone while the avatar turns.
            aim.WorldUp = VRCConstraintBase.WorldUpType.ObjectRotationUp;
            aim.WorldUpTransform = holder;
            aim.WorldUpVector = Vector3.up;
            aim.UpAxis = main.InverseTransformDirection(Vector3.ProjectOnPlane(holder.up, front)).normalized;
            aim.RotationAtRest = main.localEulerAngles;
            Switch(aim, swing.share, result);
            return weight;
        }

        // A place that goes to its goal while the avatar lies on its back. The FX layer turns the weight up with gravity.
        static Transform Lean<T>(Transform holder, string name, Vector3 lift, float outward, SoftRigResult result) where T : VRCConstraintBase
        {
            Transform goal = Node(holder, name + "Back", Vector3.zero), t = Node(holder, name, Vector3.zero);
            goal.position += lift;
            goal.localRotation = Quaternion.Euler(0f, outward, 0f);
            var c = t.gameObject.AddComponent<T>();
            c.Sources.Add(new VRCConstraintSource(goal, 1f));
            Switch(c, 0f, result);
            result.lying.Add(c);
            return t;
        }

        // A source that hangs on another node than the parent is followed inside its own frame.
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
            c.SolveInLocalSpace = source.name == "Follow";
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

        // Nothing stops a side at the middle of the chest, so the two have to feel each other when the arms or a hand push them
        // together. Balls that push each other directly move twice as far as they should, one frame late, and squeezed by both
        // arms they jump up and down past each other. So both lean on one wall that always stands halfway between them: swinging
        // the same way they take it along and never feel it, squeezed from both sides it stands still.
        static void Meet(SoftPlan plan, SoftRigResult result)
        {
            if (plan.quality < SoftQuality.Ultra || plan.left.weight == null || plan.right.weight == null) return;
            Transform holder = Node(plan.chest, "MCR_SoftMiddle", Vector3.zero);
            Vector3 left = plan.left.weight.position, right = plan.right.weight.position;
            holder.SetPositionAndRotation(0.5f * (left + right), plan.frame.rotation);
            Transform middle = Node(holder, "Follow", Vector3.zero);
            var follow = middle.gameObject.AddComponent<VRCPositionConstraint>();
            follow.Sources.Add(new VRCConstraintSource(plan.left.weight, 1f));
            follow.Sources.Add(new VRCConstraintSource(plan.right.weight, 1f));
            follow.PositionAtRest = middle.localPosition;
            follow.AffectsPositionY = follow.AffectsPositionZ = false;
            Switch(follow, 1f, result);
            float gap = Vector3.Dot(right - left, holder.right);
            foreach (SoftSidePlan side in new[] { plan.left, plan.right })
            {
                float own = 0f;
                foreach (VRCPhysBoneBase pb in side.own) own = Mathf.Max(own, pb.radius * Mathf.Abs(side.weight.parent.lossyScale.x));
                Vector3 outward = side.right ? holder.right : -holder.right;
                var go = new GameObject("MCR_SoftMeet");
                go.transform.SetParent(middle, false);
                SoftSwing swing = SoftSwing.Of(plan.frame, side);
                swing.Tune(plan.tuning);
                go.transform.position = middle.position - outward * (own - plan.Apart(side, swing, gap, plan.press));
                go.transform.rotation = Quaternion.LookRotation(holder.forward, outward);
                var c = go.AddComponent<VRCPhysBoneCollider>();
                c.rootTransform = go.transform;
                c.shapeType = VRCPhysBoneColliderBase.ShapeType.Plane;
                result.collidersAdded++;
                foreach (VRCPhysBoneBase pb in side.own) Collide(pb, new List<VRCPhysBoneColliderBase> { c });
            }
        }

        // Tells the breast profile of Skin Press about this breast. The transform's scale says how large it is, how far the middle
        // between both is and how far it can come closer before they meet; the sender's radius is how far it is from the ribs.
        static void AddMarker(SoftPlan plan, SoftSidePlan side)
        {
            Transform t = Node(side.main, "MCR_SoftBreast", Vector3.zero);
            t.SetPositionAndRotation(plan.frame.ToWorld(side.Mark), plan.frame.rotation);
            t.localScale = new Vector3(side.Size, side.toMiddle, side.untilTouch) / Mathf.Max(1e-6f, Mathf.Abs(side.main.lossyScale.x));
            var sender = t.gameObject.AddComponent<VRCContactSender>();
            sender.rootTransform = t;
            sender.shapeType = ContactBase.ShapeType.Sphere;
            sender.radius = LocalLength(t, side.Front);
            sender.localOnly = false;
            sender.collisionTags = new List<string> { side.right ? MacaronBreastPress.TagRight : MacaronBreastPress.TagLeft };
            foreach (List<VRCPhysBoneBase> list in new[] { side.own, plan.both })
                foreach (VRCPhysBoneBase pb in list) Ignore(pb, t);
        }

        // A helper below a moving bone is not one more joint of the chain.
        static void Ignore(VRCPhysBoneBase pb, Transform t)
        {
            if (pb.ignoreTransforms == null) pb.ignoreTransforms = new List<Transform>();
            pb.ignoreTransforms.Add(t);
        }

        static float LocalLength(Transform t, float metres)
        {
            Vector3 v = t.lossyScale;
            float s = Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));
            return s > 1e-6f ? metres / s : metres;
        }

        static List<VRCPhysBoneColliderBase> AddArms(SoftPlan plan, SoftRigResult result)
        {
            var list = new List<VRCPhysBoneColliderBase>();
            foreach (SoftArm arm in plan.arms)
            {
                Vector3 line = arm.to - arm.from;
                float half = 0.5f * line.magnitude;
                VRCPhysBoneColliderBase c = arm.own;
                if (c == null)
                {
                    c = ArmNode(arm, "MCR_SoftArm").gameObject.AddComponent<VRCPhysBoneCollider>();
                    c.rootTransform = c.transform;
                    c.shapeType = VRCPhysBoneColliderBase.ShapeType.Capsule;
                    c.radius = LocalLength(c.transform, arm.Radius + plan.ArmAhead);
                    c.height = LocalLength(c.transform, 2f * (half + arm.Radius + plan.ArmAhead));      // round ends included
                    result.collidersAdded++;
                }
                list.Add(c);
                if (!plan.skinPress) continue;

                // Tells the breast profile of Skin Press where the arm is.
                Transform t = arm.mark = ArmNode(arm, "MCR_SoftArmPress");
                Vector3 size = Resize(plan, arm);
                var sender = t.gameObject.AddComponent<VRCContactSender>();
                sender.rootTransform = t;
                // Exactly the arm, so it only counts, and costs, while it is near the breasts.
                float wide = Mathf.Max(size.x, size.z), most = Mathf.Max(wide, half);
                sender.shapeType = ContactBase.ShapeType.Capsule;
                sender.radius = wide / most;
                sender.height = 2f * (half + wide) / most;
                sender.localOnly = false;
                sender.collisionTags = new List<string> { MacaronBreastPress.TagArm };
                result.contactsAdded++;
            }
            return list;
        }

        /// <summary>Preview only: the marks of the arms after SoftPlan.Adjust.</summary>
        internal static void Resize(SoftPlan plan)
        {
            foreach (SoftArm arm in plan.arms)
                if (arm.mark != null) Resize(plan, arm);
        }

        // The mark's scale is the arm's size: both radii and half its length. The shader's depth comes in softly and stays a little
        // behind the arm, so its arm is that much thicker.
        static Vector3 Resize(SoftPlan plan, SoftArm arm)
        {
            float ahead = 0.08f * plan.dent;
            var size = new Vector3(arm.fromRadius + ahead, 0.5f * arm.Length, arm.toRadius + ahead);
            arm.mark.localScale = Vector3.one;
            arm.mark.localScale = LocalLength(arm.mark, 1f) * size;
            return size;
        }

        /// <summary>A node in the middle of the arm with Y along it.</summary>
        static Transform ArmNode(SoftArm arm, string name)
        {
            Transform t = Node(arm.bone, name, Vector3.zero);
            t.SetPositionAndRotation(0.5f * (arm.from + arm.to), Quaternion.FromToRotation(Vector3.up, arm.to - arm.from));
            return t;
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
