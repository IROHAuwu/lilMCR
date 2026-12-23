#if LILMCR_VRCSDK_AVATARS
using System.Collections.Generic;
using UnityEngine;
using VRC.Dynamics;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// A small stand-in for the PhysBone solver, used only by the Edit Mode preview: one weight per bone, which the bone aims at
    /// as SoftSwing describes. Spring, pull, gravity and the reported lengths follow measurements in Play Mode with
    /// SDK 3.10.7. Arms, hands and the mouse move the weight as colliders and a grab do in game. What the avatar's other
    /// PhysBones do is not simulated.
    /// </summary>
    internal sealed class SoftSimChain
    {
        public const float Step = 1f / 60f;

        readonly Transform bone;
        readonly SoftSwing swing;
        readonly Quaternion rest;
        readonly Vector3 axis;          // in the bone's local space
        readonly float behind;          // the PhysBone starts this far behind the bone, metres
        Vector3 end, velocity, lastRest, sag;
        bool started;

        public float pull = 0.3f, spring = 0.7f, immobile, gravity;
        public float maxAngle = 180f;       // a hard stop, only the zones have one
        public float stretchMotion, maxLengthChange;
        public float outward;               // lying on the back: the whole swing turns this far around the frame's up axis, degrees
        public Vector3 lift;                // and this keeps the weight out of the chest, world space, metres
        public Vector3? held;               // where a grab wants the weight

        /// <summary>Length change as a share of the designed limit; negative is squashed. Goes on past 1, see SoftSwing.Give.</summary>
        public float Stretch { get; private set; }
        /// <summary>Degrees.</summary>
        public float Angle { get; private set; }

        /// <param name="bone">Stands as modelled.</param>
        public SoftSimChain(Transform bone, SoftSwing swing, float behind = SoftSwing.Behind)
        {
            this.bone = bone;
            this.swing = swing;
            this.behind = behind * swing.length;
            rest = bone.localRotation;
            axis = (Quaternion.Inverse(bone.rotation) * bone.TransformVector(swing.arm)).normalized;
        }

        public void Tune(SoftTuning t)
        {
            swing.Tune(t);
            pull = t.pull;
            spring = t.spring;
            immobile = t.immobile;
            gravity = t.gravity;
        }

        public void Reset()
        {
            started = false;
            held = null;
            outward = 0f;
            lift = Vector3.zero;
            Stretch = Angle = 0f;
            velocity = sag = Vector3.zero;
            bone.localRotation = rest;
        }

        /// <summary>Adds speed, in metres per second.</summary>
        public void Push(Vector3 speed) { velocity += speed * Step; }

        /// <param name="tilt">0 while the chest stands as modelled, 1 from 90 degrees on.</param>
        public void Advance(float tilt)
        {
            Move(tilt);
            Turn();
        }

        /// <summary>The weight, world space.</summary>
        public Vector3 End { get { return started ? end : Home; } }
        /// <summary>Where it rests, without gravity.</summary>
        public Vector3 Home { get { return Start + Front * swing.length; } }
        /// <summary>Where it comes to rest with gravity. The lift on the back is only there to be used up by it.</summary>
        public Vector3 Settled { get { return Home + sag; } }

        Quaternion Frame { get { return bone.parent.rotation * rest * swing.toFrame; } }
        Quaternion Outward { get { return Quaternion.Euler(0f, outward, 0f); } }
        Vector3 Start { get { return bone.position + lift; } }
        Vector3 Front { get { return Frame * Outward * (Quaternion.Inverse(swing.toFrame) * axis); } }

        /// <summary>Moves the weight out of something. Like in a PhysBone, that also gives it speed.</summary>
        public void Shift(Vector3 by)
        {
            end += by;
            velocity += by;
        }

        /// <summary>The weight alone.</summary>
        public void Move(float tilt)
        {
            Vector3 home = Home;
            sag = Vector3.down * (gravity * Mathf.Clamp01(tilt) * swing.length);
            if (!started) { end = lastRest = home; started = true; }
            end += immobile * (home - lastRest);
            lastRest = home;

            if (held.HasValue)
            {
                // No further than the PhysBone would let a hand pull it.
                Vector3 from = Start - Front * behind;
                Vector3 goal = from + Vector3.ClampMagnitude(held.Value - from, (1f + SoftSwing.MaxStretch) * (swing.length + behind));
                velocity = 0.6f * (goal - end);
                end += velocity;
                return;
            }
            Vector3 target = home + sag;
            velocity = velocity * spring + (1f - spring) * pull * (target - end);
            end += velocity;
        }

        /// <summary>The bone aims at the weight.</summary>
        public void Turn()
        {
            Quaternion space = bone.parent.rotation * rest, frame = Frame;
            Vector3 front = Front, home = Home;
            float lever = swing.length + behind;
            Vector3 from = Start - front * behind, d = end - from;
            float length = Mathf.Min(d.magnitude, (1f + SoftSwing.MaxStretch) * lever);
            Stretch = maxLengthChange > 1e-5f ? stretchMotion * (length - lever) / (maxLengthChange * swing.length) : 0f;

            // The offset is taken in the frame that is turned outward and shown to the bone in one that is turned further, because
            // the bone takes only a share. Both angles then simply add up.
            Vector3 offset = Quaternion.Inverse(frame * Outward) * (from + d.normalized * length - home);
            offset = new Vector3(offset.x * swing.sideways, offset.y * swing.up, 0f);
            Vector3 straight = Quaternion.Inverse(swing.toFrame) * axis;
            Vector3 aim = Quaternion.Euler(0f, outward / swing.Aim, 0f) * (straight * (swing.Aim * swing.length) + offset);
            // The frame's up axis stays up, as in the aim constraint of the build.
            Quaternion turn = Quaternion.LookRotation(aim, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(straight, Vector3.up));
            turn = Quaternion.Slerp(Quaternion.identity, frame * turn * Quaternion.Inverse(frame), swing.share);
            Angle = Quaternion.Angle(Quaternion.identity, turn);
            if (Angle > maxAngle)
            {
                turn = Quaternion.Slerp(Quaternion.identity, turn, maxAngle / Angle);
                Angle = maxAngle;
            }
            bone.rotation = turn * space;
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
        readonly SoftSwing leftSwing, rightSwing;
        readonly List<SoftBar> near = new List<SoftBar>();
        readonly float between;             // the weights at rest, 0 = they do not feel each other
        float gap;                          // and at least this
        readonly List<SoftSimChain> zones = new List<SoftSimChain>();
        readonly List<Target> targets = new List<Target>();
        readonly Quaternion chestToFrame;
        SoftField field;                    // the plan's field with the current sliders
        SoftAmounts amounts;
        SoftTuning tuning;
        /// <summary>Fills in what can push the breasts at the moment.</summary>
        public System.Action<List<SoftBar>> bars;
        Vector3 down = Vector3.down;        // gravity in the chest frame, smoothed like the pendulum

        public SoftSim(SoftPlan plan, GameObject avatar)
        {
            this.plan = plan;
            chestToFrame = Quaternion.Inverse(plan.chest.rotation) * plan.frame.rotation;
            leftSwing = SoftSwing.Of(plan.frame, plan.left);
            rightSwing = SoftSwing.Of(plan.frame, plan.right);
            left = new SoftSimChain(plan.left.main, leftSwing);
            right = new SoftSimChain(plan.right.main, rightSwing);
            // The wall in the middle that the build gives them, see SoftRig.Meet.
            if (plan.quality >= SoftQuality.Ultra) between = Mathf.Max(0f, Vector3.Dot(right.Home - left.Home, plan.frame.rotation * Vector3.right));
            // The bones are turned here; the constraints of the build would turn them back.
            foreach (VRCConstraintBase c in avatar.GetComponentsInChildren<VRCConstraintBase>(true))
                if (c.transform == plan.left.main || c.transform == plan.right.main) c.enabled = false;
            if (plan.zoneSet != null && plan.zoneSet.Ready)
                foreach (SoftZoneSide z in new[] { plan.zoneSet.Left, plan.zoneSet.Right })
                    foreach (Transform b in z.bones)
                    {
                        float reach = (b.TransformPoint(z.physBone.endpointPosition) - b.position).magnitude;
                        zones.Add(new SoftSimChain(b, SoftSwing.Whole(Vector3.up, reach), 0f) { maxAngle = z.angle });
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

        /// <summary>Takes over a changed feel without a new build.</summary>
        public void Tune(SoftTuning t)
        {
            tuning = t;
            SoftAmounts now = SoftAmounts.Of(t, plan.quality >= SoftQuality.High);
            if (plan.field != null && (field == null || !now.Equals(amounts)))
            {
                amounts = now;
                field = plan.field.With(now);
            }
            foreach (SoftSimChain c in new[] { left, right })
            {
                c.Tune(t);
                c.stretchMotion = plan.field != null ? t.stretchMotion : 0f;
                c.maxLengthChange = plan.field != null ? t.squash : 0f;
            }
            Press = plan.PressOf(t);
            gap = between > 0f ? plan.Apart(plan.left, leftSwing, between, Press) + plan.Apart(plan.right, rightSwing, between, Press) : 0f;
            foreach (SoftSimChain z in zones)
            {
                z.pull = SoftZones.Pull(t);
                z.spring = t.spring;
                z.immobile = t.immobile;
            }
        }

        /// <summary>How flat the two sides may press each other, metres. The materials need it too.</summary>
        public float Press { get; private set; }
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
            // The pendulum settles in about 45 ms.
            down = Vector3.Slerp(down, Quaternion.Inverse(chest) * Vector3.down, 0.6f).normalized;
            float back = SoftPlan.Flows(plan.quality, tuning) ? SoftField.Weight(-down.z) : 0f;
            Lie(left, plan.left, leftSwing, chest, back);
            Lie(right, plan.right, rightSwing, chest, back);
            left.Move(tilt);
            right.Move(tilt);
            PushOut(chest * Vector3.right);
            left.Turn();
            right.Turn();
            foreach (SoftSimChain z in zones) z.Advance(0f);
        }

        // See SoftRig.AddSwing.
        void Lie(SoftSimChain chain, SoftSidePlan side, SoftSwing swing, Quaternion chest, float back)
        {
            chain.outward = back * side.shape.sign * SoftPlan.Outward(side, swing, tuning) * Mathf.Rad2Deg;
            chain.lift = chest * new Vector3(0f, 0f, back * tuning.gravity * swing.length);
        }

        void PushOut(Vector3 sideways)
        {
            near.Clear();
            bars?.Invoke(near);
            // The way out of one can lead into the next.
            for (int round = 0; round < 2; round++)
            {
                foreach (SoftSimChain c in new[] { left, right })
                {
                    if (c.held.HasValue) continue;
                    float ball = plan.BallOf(c == left ? plan.left : plan.right);
                    foreach (SoftBar b in near)
                    {
                        float depth = b.Depth(c.End, ball, out Vector3 away);
                        if (depth > 0f) c.Shift(depth * away);
                    }
                }
                if (gap <= 0f) continue;
                float close = gap - Vector3.Dot(right.End - left.End, sideways);
                if (close <= 0f) continue;
                // One that is held stays where the hand is, and the other makes all the room.
                if (!left.held.HasValue) left.Shift((right.held.HasValue ? -1f : -0.5f) * close * sideways);
                if (!right.held.HasValue) right.Shift((left.held.HasValue ? 1f : 0.5f) * close * sideways);
            }
        }

        // ---------------------------------------------------------------- mouse

        SoftSimChain Chain(bool isRight) { return isRight ? right : left; }

        public Vector3 Weight(bool isRight) { return Chain(isRight).End; }
        /// <summary>Where the weight comes to rest when nothing pushes it.</summary>
        public Vector3 Settled(bool isRight) { return Chain(isRight).Settled; }
        /// <summary>The middle of the breast as it is drawn. The bone turns less than its weight moves.</summary>
        public Vector3 Skin(bool isRight)
        {
            SoftSidePlan side = isRight ? plan.right : plan.left;
            return side.main.TransformPoint(side.middleLocal);
        }

        public void Grab(bool isRight, Vector3 to) { Chain(isRight).held = to; }
        public void Let(bool isRight) { Chain(isRight).held = null; }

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

        // Flat on the back only the shape for that pose counts, see SoftFx.
        float Sag { get { return SoftPlan.Flows(plan.quality, tuning) ? SoftSwing.Sag(tuning) * SoftSwing.Lying(-down.z) : 0f; } }

        float Weight(SoftShape s)
        {
            switch (s)
            {
                case SoftShape.FlowLeft: return SoftField.Weight(-down.x);
                case SoftShape.FlowRight: return SoftField.Weight(down.x);
                case SoftShape.FlowUp: return SoftField.Weight(down.y);
                case SoftShape.FlowBack: case SoftShape.SlideBack: return SoftField.Weight(-down.z);
                case SoftShape.FlowFront: return SoftField.Weight(down.z);
                case SoftShape.SquashLeft: return Mathf.Max(0f, SoftSwing.Give(-left.Stretch) - Sag);
                case SoftShape.SquashRight: return Mathf.Max(0f, SoftSwing.Give(-right.Stretch) - Sag);
                case SoftShape.StretchLeft: return SoftSwing.Give(left.Stretch);
                default: return SoftSwing.Give(right.Stretch);
            }
        }
    }
}
#endif
