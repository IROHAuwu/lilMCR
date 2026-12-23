#if LILMCR_VRCSDK_AVATARS
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// A small stand-in for the PhysBone solver, used only by the Edit Mode preview: one weight at the end of every moving
    /// bone, as in the real solver. Spring, pull, gravity and the reported lengths follow measurements in Play Mode with
    /// SDK 3.10.7. Collisions, grabbing and anything the avatar's other PhysBones do are not simulated.
    /// </summary>
    internal sealed class SoftSimChain
    {
        public const float Step = 1f / 60f;

        sealed class Joint
        {
            public Transform bone, next;
            public Quaternion rest;
            public Vector3 axis;            // in the bone's local space
            public Vector3 nextPosition;
            public Quaternion toLimit;      // limit frame of the first bone -> of this bone
            public float length;            // metres
            public Vector3 end, velocity, lastRest;
        }

        readonly List<Joint> joints = new List<Joint>();
        readonly float total;
        bool started;

        /// <summary>Limit frame in the first bone's rest space: y = middle of the allowed range, x = up/down swing axis.</summary>
        public Quaternion limitFrame = Quaternion.identity;
        public float maxPitch = 180f, maxYaw = 180f;        // degrees, every bone
        public float pull = 0.3f, spring = 0.7f, immobile, gravity;
        public float maxLengthChange, stretchMotion;

        /// <summary>Length change as a share of its limit, -1 to 1; negative is squashed. VRChat reports _Squish and _Stretch the same way (measured).</summary>
        public float Stretch { get; private set; }
        /// <summary>Degrees, all bones together.</summary>
        public float Angle { get; private set; }

        /// <param name="count">Bones that turn, the first one included.</param>
        /// <param name="length">First bone to the front of the skin; used where no child gives the length.</param>
        public SoftSimChain(Transform main, Transform tip, Vector3 axis, int count, float length)
        {
            axis = axis.normalized;
            Quaternion fromFirst = Quaternion.Inverse(Quaternion.FromToRotation(Vector3.up, axis));
            Transform bone = main;
            for (int i = 0; i < Mathf.Max(1, count) && bone != null; i++)
            {
                Transform next = i == 0 ? tip : bone.childCount > 0 ? bone.GetChild(0) : null;
                if (next != null && next.localPosition.sqrMagnitude < 1e-12f) next = null;
                float span = next != null ? (next.position - bone.position).magnitude : Mathf.Max(0.25f * length, length - total);
                Vector3 a = i == 0 ? axis : next != null ? next.localPosition.normalized : Quaternion.Inverse(bone.rotation) * (main.rotation * axis);
                joints.Add(new Joint
                {
                    bone = bone, next = next, rest = bone.localRotation, axis = a, length = Mathf.Max(1e-4f, span),
                    nextPosition = next != null ? next.localPosition : Vector3.zero, toLimit = Quaternion.FromToRotation(Vector3.up, a) * fromFirst,
                });
                total += joints[i].length;
                bone = next;
            }
        }

        public void Reset()
        {
            started = false;
            Stretch = Angle = 0f;
            foreach (Joint j in joints)
            {
                j.velocity = Vector3.zero;
                j.bone.localRotation = j.rest;
                if (j.next != null) j.next.localPosition = j.nextPosition;
            }
        }

        /// <summary>Adds speed, in metres per second.</summary>
        public void Push(Vector3 speed)
        {
            foreach (Joint j in joints) j.velocity += speed * Step;
        }

        /// <param name="tilt">0 while the chest stands as modelled, 1 from 90 degrees on.</param>
        public void Advance(float tilt)
        {
            float sum = 0f;
            Angle = 0f;
            foreach (Joint j in joints)
            {
                Quaternion space = j.bone.parent.rotation * j.rest;
                Vector3 anchor = j.bone.position;
                Vector3 restDir = space * j.axis;
                Vector3 rest = anchor + restDir * j.length;
                if (!started) { j.end = j.lastRest = rest; j.velocity = Vector3.zero; }
                j.end += immobile * (rest - j.lastRest);
                j.lastRest = rest;

                Vector3 target = rest + Vector3.down * (gravity * Mathf.Clamp01(tilt) * j.length);
                Vector3 before = j.end;
                j.velocity = j.velocity * spring + (1f - spring) * pull * (target - j.end);
                j.end += j.velocity;

                Vector3 d = j.end - anchor;
                float free = d.magnitude;
                Vector3 dir = free > 1e-6f ? d / free : restDir;
                float now = Mathf.Clamp(Mathf.LerpUnclamped(j.length, free, stretchMotion), (1f - maxLengthChange) * j.length, (1f + maxLengthChange) * j.length);
                dir = Limit(space * j.toLimit * limitFrame, dir, out bool limited);
                if (limited)
                {
                    // What the limit takes away does not come back as speed.
                    j.end = anchor + dir * free;
                    j.velocity = j.end - before;
                }
                sum += now;
                Angle += Vector3.Angle(restDir, dir);
                j.bone.rotation = Quaternion.FromToRotation(restDir, dir) * space;
                if (j.next != null) j.next.localPosition = j.nextPosition * (now / j.length);
            }
            started = true;
            Stretch = maxLengthChange > 1e-5f ? (sum / total - 1f) / maxLengthChange : 0f;
        }

        Vector3 Limit(Quaternion frame, Vector3 dir, out bool limited)
        {
            Vector3 l = Quaternion.Inverse(frame) * dir;
            var side = new Vector2(l.z, l.x);           // turning around x moves the bone along z, around z along x
            float flat = side.magnitude;
            float angle = Mathf.Atan2(flat, l.y) * Mathf.Rad2Deg;
            limited = false;
            if (flat < 1e-6f) return dir;
            side /= flat;
            var e = new Vector2(side.x / Mathf.Max(0.01f, maxPitch), side.y / Mathf.Max(0.01f, maxYaw));
            float most = 1f / e.magnitude;
            if (angle <= most) return dir;
            limited = true;
            float a = most * Mathf.Deg2Rad;
            return frame * new Vector3(Mathf.Sin(a) * side.y, Mathf.Cos(a), Mathf.Sin(a) * side.x);
        }
    }

    /// <summary>Both sides, their zones and the gravity shapes of one built avatar.</summary>
    internal sealed class SoftSim
    {
        sealed class Target
        {
            public SkinnedMeshRenderer renderer;
            public SoftShape shape;
            public int index;
        }

        readonly SoftPlan plan;
        readonly SoftSimChain left, right;
        readonly List<SoftSimChain> zones = new List<SoftSimChain>();
        readonly List<Target> targets = new List<Target>();
        readonly Quaternion chestToFrame;
        SoftField field;                    // the plan's field with the current sliders
        SoftAmounts amounts;
        Vector3 down = Vector3.down;        // gravity in the chest frame, smoothed like the pendulum

        public SoftSim(SoftPlan plan, GameObject avatar)
        {
            this.plan = plan;
            chestToFrame = Quaternion.Inverse(plan.chest.rotation) * plan.frame.rotation;
            left = Side(plan.left);
            right = Side(plan.right);
            if (plan.zoneSet != null && plan.zoneSet.Ready)
                foreach (SoftZoneSide z in new[] { plan.zoneSet.Left, plan.zoneSet.Right })
                    foreach (Transform b in z.bones)
                    {
                        float reach = (b.TransformPoint(z.physBone.endpointPosition) - b.position).magnitude;
                        zones.Add(new SoftSimChain(b, null, Vector3.up, 1, reach) { maxPitch = z.angle, maxYaw = z.angle });
                    }
            foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null) continue;
                for (int i = 0; i < SoftField.ShapeCount; i++)
                {
                    int index = r.sharedMesh.GetBlendShapeIndex(SoftField.Name((SoftShape)i));
                    if (index >= 0) targets.Add(new Target { renderer = r, shape = (SoftShape)i, index = index });
                }
            }
            Tune(plan.tuning);
        }

        static SoftSimChain Side(SoftSidePlan s)
        {
            return new SoftSimChain(s.main, s.tip, s.axis, s.joints, s.reach);
        }

        /// <summary>Takes over a changed feel without a new build.</summary>
        public void Tune(SoftTuning t)
        {
            SoftAmounts now = SoftAmounts.Of(t, plan.quality >= SoftQuality.High);
            if (plan.field != null && (field == null || !now.Equals(amounts)))
            {
                amounts = now;
                field = plan.field.With(now);
            }
            Tune(left, plan.left, t);
            Tune(right, plan.right, t);
            foreach (SoftSimChain z in zones)
            {
                z.pull = SoftZones.Pull(t);
                z.spring = t.spring;
                z.immobile = t.immobile;
            }
        }

        void Tune(SoftSimChain c, SoftSidePlan side, SoftTuning t)
        {
            SoftLimits l = SoftRig.Limits(plan, side, t);
            c.pull = t.pull;
            c.spring = t.spring;
            c.immobile = t.immobile;
            c.gravity = t.gravity;
            c.maxPitch = l.pitch;
            c.maxYaw = l.yaw;
            c.limitFrame = SoftRig.LimitFrame(side, l.outward, RestToFrame(side));
            c.maxLengthChange = plan.field != null ? t.squash : 0f;
            c.stretchMotion = plan.field != null ? t.stretchMotion : 0f;
        }

        // The chest may be in any pose now, so the rest rotation is remembered from the first call.
        readonly Dictionary<SoftSidePlan, Quaternion> rest = new Dictionary<SoftSidePlan, Quaternion>();
        Quaternion RestToFrame(SoftSidePlan side)
        {
            if (!rest.TryGetValue(side, out Quaternion q)) rest[side] = q = Quaternion.Inverse(side.main.rotation) * plan.frame.rotation;
            return q;
        }

        public Quaternion ChestFrame { get { return plan.chest.rotation * chestToFrame; } }
        /// <summary>Null when the quality has no shapes.</summary>
        public SoftField Field { get { return field; } }
        public float LeftAngle { get { return left.Angle; } }
        public float RightAngle { get { return right.Angle; } }

        public void Reset()
        {
            left.Reset();
            right.Reset();
            foreach (SoftSimChain z in zones) z.Reset();
            down = Quaternion.Inverse(ChestFrame) * Vector3.down;
        }

        public void Push(Vector3 speed)
        {
            left.Push(speed);
            right.Push(speed);
            foreach (SoftSimChain z in zones) z.Push(speed);
        }

        public void Advance()
        {
            Quaternion chest = ChestFrame;
            // Measured: gravity with full falloff fades in with the lean and is complete from 90 degrees on.
            float tilt = 1f - Mathf.Max(0f, Vector3.Dot(chest * Vector3.up, Vector3.up));
            left.Advance(tilt);
            right.Advance(tilt);
            foreach (SoftSimChain z in zones) z.Advance(0f);
            // The pendulum settles in about 45 ms.
            down = Vector3.Slerp(down, Quaternion.Inverse(chest) * Vector3.down, 0.6f).normalized;
        }

        /// <summary>Writes the shape keys for the current state.</summary>
        public void Show()
        {
            foreach (Target t in targets)
                if (t.renderer != null) t.renderer.SetBlendShapeWeight(t.index, 100f * Weight(t.shape) * Share(t.shape));
        }

        // The keys of a preview copy are made for the largest amounts.
        float Share(SoftShape s)
        {
            if (field == null) return 1f;
            float made = plan.range != null ? plan.range.Value[s] : plan.field.Amount(s);
            return made > 0f ? Mathf.Clamp01(field.Amount(s) / made) : 0f;
        }

        float Weight(SoftShape s)
        {
            switch (s)
            {
                case SoftShape.FlowLeft: return Mathf.Max(0f, -down.x);
                case SoftShape.FlowRight: return Mathf.Max(0f, down.x);
                case SoftShape.FlowUp: return Mathf.Max(0f, down.y);
                case SoftShape.FlowBack: return Mathf.Max(0f, -down.z);
                case SoftShape.FlowFront: return Mathf.Max(0f, down.z);
                case SoftShape.SquashLeft: return Mathf.Clamp01(-left.Stretch);
                case SoftShape.SquashRight: return Mathf.Clamp01(-right.Stretch);
                case SoftShape.StretchLeft: return Mathf.Clamp01(left.Stretch);
                default: return Mathf.Clamp01(right.Stretch);
            }
        }
    }
}
#endif
