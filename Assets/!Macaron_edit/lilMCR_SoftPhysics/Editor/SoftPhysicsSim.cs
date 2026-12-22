#if LILMCR_VRCSDK_AVATARS
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// A small stand-in for the PhysBone solver, used only by the Edit Mode preview. Spring and pull follow the Simplified
    /// step responses measured in Play Mode with SDK 3.10.7 (half period and first overshoot within about 10 percent).
    /// Collisions, grabbing and anything the avatar's other PhysBones do are not simulated.
    /// </summary>
    internal sealed class SoftSimChain
    {
        public const float Step = 1f / 60f;

        readonly Transform main, tip;       // tip only when it is a joint that turns too
        readonly Transform stretchTip;
        readonly Quaternion mainRest, tipRest;
        readonly Vector3 tipPosition;
        readonly Vector3 axis;              // in the main bone's local space
        readonly int joints;
        readonly float length;              // metres
        Vector3 end, velocity, lastRest;
        bool started;

        /// <summary>Limit frame in the main bone's rest space: y = middle of the allowed range, x = up/down swing axis.</summary>
        public Quaternion limitFrame = Quaternion.identity;
        public float maxPitch = 180f, maxYaw = 180f;        // degrees, whole chain
        public float pull = 0.3f, spring = 0.7f, immobile, gravity;
        public float maxLengthChange, stretchMotion;

        /// <summary>Length change of the chain, -1 to 1; negative is squashed. What VRChat reports as _Squish and _Stretch.</summary>
        public float Stretch { get; private set; }
        public float Angle { get; private set; }

        public SoftSimChain(Transform main, Transform tip, Vector3 axis, int joints, float length)
        {
            this.main = main;
            this.tip = joints > 1 ? tip : null;
            this.axis = axis.normalized;
            this.joints = this.tip != null ? Mathf.Max(1, joints) : 1;
            this.length = Mathf.Max(1e-4f, length);
            mainRest = main.localRotation;
            tipRest = tip != null ? tip.localRotation : Quaternion.identity;
            tipPosition = tip != null ? tip.localPosition : Vector3.zero;
            stretchTip = tip;
        }

        public void Reset()
        {
            started = false;
            velocity = Vector3.zero;
            Stretch = Angle = 0f;
            main.localRotation = mainRest;
            if (stretchTip != null)
            {
                stretchTip.localRotation = tipRest;
                stretchTip.localPosition = tipPosition;
            }
        }

        /// <summary>Adds speed, in metres per second.</summary>
        public void Push(Vector3 speed) { velocity += speed * Step; }

        /// <param name="tilt">0 while the chest stands as modelled, 1 when it is upside down.</param>
        public void Advance(float tilt)
        {
            Quaternion space = main.parent.rotation * mainRest;
            Vector3 anchor = main.position;
            Vector3 restDir = space * axis;
            Vector3 rest = anchor + restDir * length;
            if (!started)
            {
                end = lastRest = rest;
                velocity = Vector3.zero;
                started = true;
            }
            end += immobile * (rest - lastRest);
            lastRest = rest;

            Vector3 target = anchor + Vector3.Slerp(restDir, Vector3.down, gravity * Mathf.Clamp01(tilt)).normalized * length;
            Vector3 before = end;
            velocity = velocity * spring + (1f - spring) * pull * (target - end);
            end += velocity;

            Vector3 d = end - anchor;
            float free = d.magnitude;
            Vector3 dir = free > 1e-6f ? d / free : restDir;
            float now = Mathf.Clamp(Mathf.LerpUnclamped(length, free, stretchMotion), (1f - maxLengthChange) * length, (1f + maxLengthChange) * length);
            dir = Limit(space * limitFrame, dir, out bool limited);
            Vector3 next = anchor + dir * now;
            if (limited || Mathf.Abs(now - free) > 1e-6f)
            {
                // What the limit takes away does not come back as speed.
                end = next;
                if (limited) velocity = end - before;
            }

            Stretch = now / length - 1f;
            Angle = Vector3.Angle(restDir, dir);
            Quaternion turn = Quaternion.FromToRotation(restDir, dir);
            if (tip != null)
            {
                Quaternion part = Quaternion.Slerp(Quaternion.identity, turn, 1f / joints);
                main.rotation = part * space;
                tip.localRotation = tipRest;
                tip.rotation = part * tip.rotation;
            }
            else main.rotation = turn * space;
            if (stretchTip != null) stretchTip.localPosition = tipPosition * (now / length);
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
            float length = s.tip != null ? (s.tip.position - s.main.position).magnitude : s.reach;
            return new SoftSimChain(s.main, s.tip, s.axis, s.joints, Mathf.Max(length, 0.5f * s.reach));
        }

        /// <summary>Takes over a changed feel without a new build.</summary>
        public void Tune(SoftTuning t)
        {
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
            c.maxPitch = l.pitch * side.joints;
            c.maxYaw = l.yaw * side.joints;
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
            float tilt = 0.5f * (1f - Vector3.Dot(chest * Vector3.up, Vector3.up));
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
                if (t.renderer != null) t.renderer.SetBlendShapeWeight(t.index, 100f * Weight(t.shape));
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
