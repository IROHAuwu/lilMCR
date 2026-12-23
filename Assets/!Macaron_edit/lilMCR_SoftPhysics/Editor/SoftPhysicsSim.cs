#if LILMCR_VRCSDK_AVATARS
using System.Collections.Generic;
using UnityEngine;
using VRC.Dynamics;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// A small stand-in for the PhysBone solver, used only by the Edit Mode preview: one weight per bone, which the bone aims at
    /// as SoftSwing describes. Spring, pull, gravity and the reported lengths follow measurements in Play Mode with
    /// SDK 3.10.7. Collisions, grabbing and anything the avatar's other PhysBones do are not simulated.
    /// </summary>
    internal sealed class SoftSimChain
    {
        public const float Step = 1f / 60f;

        readonly Transform bone;
        readonly SoftSwing swing;
        readonly Quaternion rest;
        readonly Vector3 axis;          // in the bone's local space
        readonly float behind;          // the PhysBone starts this far behind the bone, metres
        Vector3 end, velocity, lastRest;
        bool started;

        public float pull = 0.3f, spring = 0.7f, immobile, gravity;
        public float maxAngle = 180f;       // a hard stop, only the zones have one
        public float stretchMotion, maxLengthChange;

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
            Stretch = Angle = 0f;
            velocity = Vector3.zero;
            bone.localRotation = rest;
        }

        /// <summary>Adds speed, in metres per second.</summary>
        public void Push(Vector3 speed) { velocity += speed * Step; }

        /// <param name="tilt">0 while the chest stands as modelled, 1 from 90 degrees on.</param>
        public void Advance(float tilt)
        {
            Quaternion space = bone.parent.rotation * rest;
            Vector3 front = space * axis, home = bone.position + front * swing.length;
            if (!started) { end = lastRest = home; started = true; }
            end += immobile * (home - lastRest);
            lastRest = home;

            Vector3 target = home + Vector3.down * (gravity * Mathf.Clamp01(tilt) * swing.length);
            velocity = velocity * spring + (1f - spring) * pull * (target - end);
            end += velocity;

            float lever = swing.length + behind;
            Vector3 from = bone.position - front * behind, d = end - from;
            float length = Mathf.Min(d.magnitude, (1f + SoftSwing.MaxStretch) * lever);
            Stretch = maxLengthChange > 1e-5f ? stretchMotion * (length - lever) / (maxLengthChange * swing.length) : 0f;

            Quaternion frame = space * swing.toFrame;
            Vector3 offset = Quaternion.Inverse(frame) * (from + d.normalized * length - home);
            offset = new Vector3(offset.x * swing.sideways, offset.y * swing.up, 0f);
            Vector3 straight = Quaternion.Inverse(swing.toFrame) * axis, aim = straight * (swing.Aim * swing.length) + offset;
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
            left = new SoftSimChain(plan.left.main, SoftSwing.Of(plan.frame, plan.left));
            right = new SoftSimChain(plan.right.main, SoftSwing.Of(plan.frame, plan.right));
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
            foreach (SoftSimChain z in zones)
            {
                z.pull = SoftZones.Pull(t);
                z.spring = t.spring;
                z.immobile = t.immobile;
            }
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
                case SoftShape.FlowLeft: return SoftField.Weight(-down.x);
                case SoftShape.FlowRight: return SoftField.Weight(down.x);
                case SoftShape.FlowUp: return SoftField.Weight(down.y);
                case SoftShape.FlowBack: return SoftField.Weight(-down.z);
                case SoftShape.FlowFront: return SoftField.Weight(down.z);
                case SoftShape.SquashLeft: return SoftSwing.Give(-left.Stretch);
                case SoftShape.SquashRight: return SoftSwing.Give(-right.Stretch);
                case SoftShape.StretchLeft: return SoftSwing.Give(left.Stretch);
                default: return SoftSwing.Give(right.Stretch);
            }
        }
    }
}
#endif
