#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Config = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.ColliderConfig;

namespace lilMCR.SoftPhysics
{
    /// <summary>A round, possibly tapered bar in world space.</summary>
    internal struct SoftBar
    {
        public Vector3 a, b;
        public float ra, rb;

        /// <summary>How deep a ball is inside it and the way out.</summary>
        public float Depth(Vector3 point, float ball, out Vector3 away)
        {
            Vector3 d = b - a;
            float t = d.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(point - a, d) / d.sqrMagnitude) : 0f;
            Vector3 off = point - a - t * d;
            float far = off.magnitude;
            away = far > 1e-6f ? off / far : Vector3.up;
            return Mathf.Lerp(ra, rb, t) + ball - far;
        }

        /// <summary>Distance along the ray to its surface, about. Negative when the ray misses it.</summary>
        public float Hit(Ray ray, float more, out float along)
        {
            // Closest points of the ray and the middle line.
            Vector3 d = b - a, w = ray.origin - a;
            float dd = Vector3.Dot(d, d), rd = Vector3.Dot(ray.direction, d), wd = Vector3.Dot(w, d), wr = Vector3.Dot(w, ray.direction);
            float below = dd - rd * rd;
            along = dd > 1e-12f && below > 1e-9f * dd ? Mathf.Clamp01((wd - rd * wr) / below) : 0f;
            Vector3 p = a + along * d;
            float t = Vector3.Dot(p - ray.origin, ray.direction), r = Mathf.Lerp(ra, rb, along) + more;
            float miss = (ray.origin + t * ray.direction - p).magnitude;
            return t > 0f && miss < r ? Mathf.Max(0f, t - Mathf.Sqrt(r * r - miss * miss)) : -1f;
        }
    }

    internal enum SoftPart
    {
        None,
        Breast,
        UpperArm,
        LowerArm,
        Hand,
    }

    /// <summary>
    /// One arm of the preview copy that the mouse can move. The arm is bent so that the point that was taken goes where it is
    /// asked to; a hand on the body also turns its palm towards it.
    /// </summary>
    internal sealed class SoftLimb
    {
        public readonly bool right;
        readonly Transform upper, lower, hand;
        readonly Quaternion upperRest, lowerRest, handRest;     // local, as the preview starts
        readonly List<Config> touch = new List<Config>();       // palm first, then the fingers that VRChat uses
        readonly Vector3 fingers, inside, palm;                 // on the hand bone: direction, palm side, middle of the palm
        readonly bool turns;                                    // both directions are known
        readonly List<SoftFinger> chains = new List<SoftFinger>();
        readonly float unit;

        SoftPart part;
        float share = 1f;           // of the lower arm, up to the point that was taken
        Vector3 now;                // where the taken point is
        float facing;               // 0 the hand hangs as modelled, 1 its palm lies on the surface
        Vector3 toward = Vector3.forward, elbow;    // in the chest frame: where the palm looks, and to which side the elbow points
        bool lowering;

        public SoftLimb(Animator anim, VRCAvatarDescriptor avatar, bool right, float unit)
        {
            this.right = right;
            this.unit = unit;
            upper = anim.GetBoneTransform(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
            lower = anim.GetBoneTransform(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
            hand = anim.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            if (!Ok) return;
            upperRest = upper.localRotation;
            lowerRest = lower.localRotation;
            handRest = hand.localRotation;

            Transform middle = anim.GetBoneTransform(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
            Transform index = anim.GetBoneTransform(right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
            Transform little = anim.GetBoneTransform(right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
            Vector3 along = middle != null ? middle.position - hand.position : 0.33f * (hand.position - lower.position);
            fingers = hand.InverseTransformDirection(along.normalized);
            if (index != null && little != null)
            {
                Vector3 across = index.position - little.position;
                Vector3 n = right ? Vector3.Cross(along, across) : Vector3.Cross(across, along);
                turns = n.sqrMagnitude > 1e-12f;
                inside = hand.InverseTransformDirection(n.normalized);
            }
            if (avatar != null)
            {
                Take(right ? avatar.collider_handR : avatar.collider_handL, 0.5f * along);
                Finger(anim, right ? avatar.collider_fingerIndexR : avatar.collider_fingerIndexL, right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
                Finger(anim, right ? avatar.collider_fingerMiddleR : avatar.collider_fingerMiddleL, right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
                Finger(anim, right ? avatar.collider_fingerRingR : avatar.collider_fingerRingL, right ? HumanBodyBones.RightRingProximal : HumanBodyBones.LeftRingProximal);
                Finger(anim, right ? avatar.collider_fingerLittleR : avatar.collider_fingerLittleL, right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
            }
            palm = touch.Count > 0 && touch[0].transform == hand ? touch[0].position : hand.InverseTransformPoint(hand.position + 0.7f * along);
        }

        public bool Ok { get { return upper != null && lower != null && hand != null; } }
        public Transform Upper { get { return upper; } }
        public Transform Lower { get { return lower; } }
        public bool Held { get { return part != SoftPart.None; } }

        // The avatar's own hand colliders. Ones that nobody has looked at yet have no size; then a usual hand is used.
        void Take(Config c, Vector3 palmAt)
        {
            if (c.state == VRCAvatarDescriptor.ColliderConfig.State.Disabled) return;
            if (c.transform != null && c.radius > 1e-5f && c.transform.IsChildOf(hand)) { touch.Add(c); return; }
            float scale = Mathf.Max(1e-6f, Mathf.Abs(hand.lossyScale.x));
            touch.Add(new Config
            {
                transform = hand, position = hand.InverseTransformPoint(hand.position + 1.2f * palmAt), rotation = Quaternion.FromToRotation(Vector3.up, fingers),
                radius = 0.45f * palmAt.magnitude / scale, height = 1.8f * palmAt.magnitude / scale,
            });
        }

        // A collider without a bone is one that the SDK has not filled in yet; it makes them like this.
        void Finger(Animator anim, Config c, HumanBodyBones first)
        {
            Transform near = anim.GetBoneTransform(first), middle = anim.GetBoneTransform(first + 1), last = anim.GetBoneTransform(first + 2);
            if (last == null) { last = middle; middle = near; }
            if (near == null || middle == null || last == null || last == middle) return;
            Vector3 along = last.position - middle.position;
            if (turns) chains.Add(new SoftFinger(near, middle, last, along));
            if (c.state == VRCAvatarDescriptor.ColliderConfig.State.Disabled) return;
            if (c.transform != null && c.radius > 1e-5f && c.transform.IsChildOf(hand)) { touch.Add(c); return; }
            float length = along.magnitude / Mathf.Max(1e-6f, Mathf.Abs(last.lossyScale.x));
            touch.Add(new Config
            {
                transform = last, position = Vector3.zero, rotation = Quaternion.FromToRotation(Vector3.up, last.InverseTransformDirection(along)),
                radius = 0.4f * length, height = 2f * length,
            });
        }

        /// <summary>One step of the fingers: they bend until they lie on one of these balls (w = radius), or straighten when they touch none.</summary>
        public void Wrap(Vector4 one, Vector4 other, bool near)
        {
            Vector3 n = hand.TransformDirection(inside);
            foreach (SoftFinger f in chains) f.Wrap(one, other, near, n);
        }

        /// <summary>Palm and fingers as they stand now. True for the palm.</summary>
        public void Touching(Action<SoftBar, bool> found)
        {
            for (int i = 0; i < touch.Count; i++)
            {
                Config c = touch[i];
                float scale = Mathf.Abs(c.transform.lossyScale.x), r = c.radius * scale;
                Vector3 middle = c.transform.TransformPoint(c.position), half = c.transform.rotation * Valid(c.rotation) * Vector3.up * Mathf.Max(0f, 0.5f * c.height * scale - r);
                found(new SoftBar { a = middle - half, b = middle + half, ra = r, rb = r }, c.transform == hand);
            }
        }

        static Quaternion Valid(Quaternion q) { return q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w > 0.5f ? q : Quaternion.identity; }

        public Vector3 Palm { get { return hand.TransformPoint(palm); } }

        /// <summary>The whole hand, for picking it with the mouse.</summary>
        public SoftBar HandBar
        {
            get
            {
                float size = 0.3f * (hand.position - lower.position).magnitude;
                Vector3 along = hand.TransformDirection(fingers);
                return new SoftBar { a = hand.position + 0.2f * size * along, b = hand.position + 1.9f * size * along, ra = 0.55f * size, rb = 0.55f * size };
            }
        }

        public void Hold(SoftPart what, float along, Quaternion chest)
        {
            part = what;
            share = Mathf.Clamp(along, 0.3f, 1f);
            lowering = false;
            now = Point;
            // A bent arm keeps its elbow where it is when somebody takes it again.
            Vector3 whole = hand.position - upper.position, side = Vector3.ProjectOnPlane(lower.position - upper.position, whole);
            elbow = side.magnitude > 0.08f * whole.magnitude ? Quaternion.Inverse(chest) * side.normalized : Usual;
        }

        Vector3 Usual { get { return new Vector3(right ? 0.9f : -0.9f, -0.6f, -0.25f).normalized; } }

        public void Drop() { part = SoftPart.None; }

        /// <summary>How an arm stands, for the same arm of the next copy.</summary>
        internal sealed class Kept
        {
            public Quaternion upper, lower, hand;
            public Vector3 toward, elbow;
            public float facing;
            public bool lowering;
            public float[] fingers;
        }

        public Kept Keep()
        {
            return new Kept
            {
                upper = upper.localRotation, lower = lower.localRotation, hand = hand.localRotation, toward = toward, elbow = elbow, facing = facing,
                lowering = lowering, fingers = chains.ConvertAll(f => f.Bend).ToArray(),
            };
        }

        public void Return(Kept k)
        {
            upper.localRotation = k.upper;
            lower.localRotation = k.lower;
            hand.localRotation = k.hand;
            toward = k.toward;
            elbow = k.elbow;
            facing = k.facing;
            lowering = k.lowering;
            for (int i = 0; i < Mathf.Min(chains.Count, k.fingers.Length); i++) chains[i].Set(k.fingers[i], hand.TransformDirection(inside));
        }

        public void LetHang() { part = SoftPart.None; lowering = true; }

        public void Restore()
        {
            if (!Ok) return;
            part = SoftPart.None;
            lowering = false;
            facing = 0f;
            foreach (SoftFinger f in chains) f.Restore();
            Hang();
        }

        void Hang()
        {
            upper.localRotation = upperRest;
            lower.localRotation = lowerRest;
            hand.localRotation = handRest;
        }

        public Vector3 Point
        {
            get
            {
                switch (part)
                {
                    case SoftPart.UpperArm: return Vector3.Lerp(upper.position, lower.position, share);
                    case SoftPart.LowerArm: return Vector3.Lerp(lower.position, hand.position, share);
                    default: return Palm;
                }
            }
        }

        /// <summary>One step of an arm that nobody holds.</summary>
        public void Rest()
        {
            if (!lowering) return;
            facing = 0f;
            upper.localRotation = Quaternion.Slerp(upper.localRotation, upperRest, 0.15f);
            lower.localRotation = Quaternion.Slerp(lower.localRotation, lowerRest, 0.15f);
            hand.localRotation = Quaternion.Slerp(hand.localRotation, handRest, 0.15f);
            if (Quaternion.Angle(upper.localRotation, upperRest) + Quaternion.Angle(lower.localRotation, lowerRest) + Quaternion.Angle(hand.localRotation, handRest) > 0.2f) return;
            Hang();
            lowering = false;
        }

        /// <summary>One step towards the goal.</summary>
        /// <param name="chest">x to the avatar's right, y up, z forward.</param>
        /// <param name="surface">Out of the body where the hand touches it, zero when it is in the air.</param>
        public void Follow(Vector3 goal, Quaternion chest, Vector3 surface)
        {
            // Never so fast that it jumps through what it should push.
            now += Vector3.ClampMagnitude(0.45f * (goal - now), 0.022f * unit);
            if (part == SoftPart.UpperArm)
            {
                Vector3 from = lower.position - upper.position, to = now - upper.position;
                if (to.sqrMagnitude > 1e-10f) upper.rotation = Quaternion.FromToRotation(from, to) * upper.rotation;
                return;
            }
            bool onto = part == SoftPart.Hand && turns && surface != Vector3.zero;
            facing = Mathf.MoveTowards(facing, onto ? 1f : 0f, 0.06f);
            if (onto) toward = Vector3.Slerp(toward, Quaternion.Inverse(chest) * -surface, facing < 0.1f ? 1f : 0.2f).normalized;
            elbow = Vector3.Slerp(elbow, Usual, 0.04f).normalized;
            Vector3 pole = chest * elbow, offset = hand.TransformVector(palm);
            // The hand turns with the lower arm, so its middle needs a second look.
            for (int round = 0; round < 2; round++)
            {
                Hang();
                bool byHand = part == SoftPart.Hand;
                Bend(byHand ? now - offset : now, byHand ? 1f : share, pole);
                if (facing > 0f && turns) Face(chest * toward, chest * Vector3.forward);
                offset = hand.TransformVector(palm);
            }
        }

        // Shoulder, elbow, and a point on the line from the elbow to the wrist.
        void Bend(Vector3 goal, float reach, Vector3 pole)
        {
            Vector3 start = upper.position;
            float a = (lower.position - start).magnitude, b = reach * (hand.position - lower.position).magnitude;
            Vector3 d = goal - start;
            float far = Mathf.Clamp(d.magnitude, Mathf.Abs(a - b) + 0.02f * a, 0.999f * (a + b));
            d = d.sqrMagnitude > 1e-12f ? d.normalized : Vector3.down;
            Vector3 side = Vector3.ProjectOnPlane(pole, d);
            side = side.sqrMagnitude > 1e-8f ? side.normalized : Vector3.Cross(d, Vector3.right).normalized;
            float cos = Mathf.Clamp((a * a + far * far - b * b) / (2f * a * far), -1f, 1f);
            Vector3 elbow = start + a * (cos * d + Mathf.Sqrt(1f - cos * cos) * side), end = start + far * d;
            upper.rotation = Quaternion.FromToRotation(lower.position - start, elbow - start) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, end - elbow) * lower.rotation;
        }

        // Half of the roll comes from the lower arm, as in a real one; the wrist takes the rest, as far as it can.
        // An arm that comes straight from the side has its fingers in front of the body, not through what it pushes.
        void Face(Vector3 to, Vector3 front)
        {
            Vector3 arm = (hand.position - lower.position).normalized, along = Vector3.ProjectOnPlane(arm + 0.4f * front, to);
            if (along.sqrMagnitude < 0.02f) return;
            Quaternion before = hand.rotation;
            Quaternion goal = Quaternion.LookRotation(along, to) * Quaternion.Inverse(Quaternion.LookRotation(hand.TransformDirection(fingers), hand.TransformDirection(inside))) * before;
            Quaternion turn = goal * Quaternion.Inverse(before);
            if (turn.w < 0f) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            float roll = 2f * Mathf.Atan2(turn.x * arm.x + turn.y * arm.y + turn.z * arm.z, turn.w) * Mathf.Rad2Deg;
            lower.rotation = Quaternion.AngleAxis(0.5f * facing * Mathf.Clamp(roll, -150f, 150f), arm) * lower.rotation;
            hand.rotation = Quaternion.RotateTowards(hand.rotation, Quaternion.Slerp(hand.rotation, goal, facing), 80f);
        }
    }

    /// <summary>A finger of the preview copy. All of its joints bend by about the same angle.</summary>
    internal sealed class SoftFinger
    {
        const float Most = 65f, Fastest = 3f;       // degrees, degrees a step
        const float Near = 0.8f, Last = 0.7f;       // of the middle joint's angle

        readonly Transform near, middle, last;
        readonly Quaternion nearRest, middleRest, lastRest;
        readonly Vector3 tip;                       // on the last bone, half way along what the eye takes for its tip
        readonly float thick, length;               // of the finger, metres
        float bend;

        public SoftFinger(Transform near, Transform middle, Transform last, Vector3 along)
        {
            this.near = near;
            this.middle = middle;
            this.last = last;
            nearRest = near.localRotation;
            middleRest = middle.localRotation;
            lastRest = last.localRotation;
            tip = last.InverseTransformVector(0.6f * along);
            thick = 0.4f * along.magnitude;
            length = (middle.position - near.position).magnitude + (last.position - middle.position).magnitude + 0.6f * along.magnitude;
        }

        public void Restore()
        {
            bend = 0f;
            near.localRotation = nearRest;
            middle.localRotation = middleRest;
            last.localRotation = lastRest;
        }

        float Gap(Vector3 end, Vector4 ball)
        {
            return Mathf.Min((end - (Vector3)ball).magnitude, (last.position - (Vector3)ball).magnitude) - ball.w - thick;
        }

        /// <param name="palm">Out of the palm.</param>
        public void Wrap(Vector4 one, Vector4 other, bool touching, Vector3 palm)
        {
            if (!touching && bend <= 0f) return;
            Vector3 end = last.TransformPoint(tip);
            float change = -Fastest, most = Most;
            if (touching)
            {
                float a = Gap(end, one), b = Gap(end, other);
                change = Mathf.Clamp(Mathf.Min(a, b) / Mathf.Max(1e-5f, (end - near.position).magnitude) * 25f, -Fastest, Fastest);
                // One that ends beside the ball would look for it until it is a fist. No finger bends further than the ball does along it.
                most = Mathf.Min(Most, 1.3f * length / ((a < b ? one : other).w + thick) * Mathf.Rad2Deg / (Near + 1f + Last));
            }
            Set(Mathf.Clamp(bend + change, 0f, Mathf.Max(most, bend - Fastest)), palm);
        }

        public float Bend { get { return bend; } }

        /// <param name="palm">Out of the palm.</param>
        public void Set(float degrees, Vector3 palm)
        {
            bend = degrees;
            near.localRotation = nearRest;
            middle.localRotation = middleRest;
            last.localRotation = lastRest;
            Vector3 axis = Vector3.Cross(middle.position - near.position, palm);
            if (axis.sqrMagnitude < 1e-14f) return;
            axis.Normalize();
            near.rotation = Quaternion.AngleAxis(Near * bend, axis) * near.rotation;
            middle.rotation = Quaternion.AngleAxis(bend, axis) * middle.rotation;
            if (last != middle) last.rotation = Quaternion.AngleAxis(Last * bend, axis) * last.rotation;
        }
    }

    /// <summary>
    /// The mouse in the preview: takes a breast or an arm, and keeps an arm that is moved across the body on its surface. The
    /// screen has no depth, so without that a hand would end up behind or far in front of what it is held over.
    /// </summary>
    internal sealed class SoftTouch
    {
        readonly SoftPlan plan;
        readonly SoftSim sim;
        readonly Vector3 origin;            // of the chest frame, on the chest bone
        readonly float unit;
        public readonly SoftLimb[] limbs;

        SoftPart part;
        bool right;
        Vector3 start, grabbed;             // where the mouse took it, and the weight at that moment
        Vector3 offset;                     // from there to the point of the arm that follows
        bool waiting;                       // the mouse did not move yet; a click alone changes nothing
        Ray ray;
        Vector3 facing;                     // direction of the view
        float press;                        // metres into the surface, the mouse wheel changes it
        bool raising;
        int steps;

        public SoftTouch(SoftPlan plan, SoftSim sim, GameObject avatar, float unit)
        {
            this.plan = plan;
            this.sim = sim;
            this.unit = unit;
            origin = plan.chest.InverseTransformPoint(plan.frame.origin);
            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            limbs = Array.FindAll(new[] { new SoftLimb(plan.animator, descriptor, false, unit), new SoftLimb(plan.animator, descriptor, true, unit) }, l => l.Ok);
            sim.bars = Bars;
        }

        public SoftPart Part { get { return part; } }

        /// <summary>An animation moves the arms. The mouse can still pull the breasts.</summary>
        public bool Animated { get; private set; }

        public void Animate(bool on)
        {
            if (on && !Animated) Restore();     // whoever plays the animation reads the arms before this
            Animated = on;
        }

        // ---------------------------------------------------------------- what is where

        void Bars(List<SoftBar> list)
        {
            list.Clear();
            if (plan.ArmsPush)
                foreach (SoftArm arm in plan.arms)
                {
                    SoftBar b = Bar(arm);
                    b.ra += plan.ArmAhead;
                    b.rb += plan.ArmAhead;
                    list.Add(b);
                }
            foreach (SoftLimb l in limbs) l.Touching((b, isPalm) => list.Add(b));
        }

        static SoftBar Bar(SoftArm arm)
        {
            arm.Now(out Vector3 a, out Vector3 b, out float scale);
            return new SoftBar { a = a, b = b, ra = arm.fromRadius * scale, rb = arm.toRadius * scale };
        }

        // Also for a setting where the arms do not push and have no size.
        float Thick(SoftLimb l, SoftPart what)
        {
            SoftArm arm = plan.arms.Find(x => x.bone == (what == SoftPart.UpperArm ? l.Upper : l.Lower));
            return arm != null && arm.Radius > 1e-4f ? arm.Radius : 0.03f * unit;
        }

        /// <summary>The nearest thing under the mouse that can be moved.</summary>
        public SoftPart Find(Ray r, out bool isRight, out Vector3 at, out float size)
        {
            float best = float.MaxValue, bestSize = 0f;
            SoftPart found = SoftPart.None;
            bool side = false;
            void Try(SoftBar b, SoftPart what, bool rightSide)
            {
                float t = b.Hit(r, 0f, out _);
                if (t < 0f || t >= best) return;
                best = t;
                found = what;
                side = rightSide;
                bestSize = Mathf.Max(b.ra, b.rb);
            }
            foreach (bool s in new[] { false, true })
            {
                Vector3 p = sim.Skin(s);
                float ball = (s ? plan.right : plan.left).ball;
                Try(new SoftBar { a = p, b = p, ra = ball, rb = ball }, SoftPart.Breast, s);
            }
            foreach (SoftLimb l in limbs)
            {
                if (Animated) break;
                Try(l.HandBar, SoftPart.Hand, l.right);
                foreach (SoftPart what in new[] { SoftPart.UpperArm, SoftPart.LowerArm })
                {
                    float thick = 1.15f * Thick(l, what);
                    Transform a = what == SoftPart.UpperArm ? l.Upper : l.Lower;
                    SoftBar whole = l.HandBar;
                    Vector3 end = what == SoftPart.UpperArm ? l.Lower.position : whole.a;
                    Try(new SoftBar { a = a.position, b = end, ra = thick, rb = thick }, what, l.right);
                }
            }
            isRight = side;
            at = r.GetPoint(found == SoftPart.None ? 0f : best);
            size = bestSize;
            return found;
        }

        // ---------------------------------------------------------------- mouse

        public bool Take(Ray r, Vector3 view)
        {
            SoftPart what = Find(r, out right, out Vector3 at, out _);
            if (what == SoftPart.None) return false;
            raising = false;
            Release();
            part = what;
            start = at;
            press = 0f;
            Aim(r, view);
            waiting = true;
            if (what == SoftPart.Breast) { grabbed = sim.Weight(right); return true; }
            SoftLimb limb = Limb;
            Transform a = what == SoftPart.UpperArm ? limb.Upper : limb.Lower;
            float along = 1f;
            if (what != SoftPart.Hand)
            {
                Vector3 line = (what == SoftPart.UpperArm ? limb.Lower.position : limb.HandBar.a) - a.position;
                along = Vector3.Dot(at - a.position, line) / Mathf.Max(1e-10f, line.sqrMagnitude);
            }
            limb.Hold(what, along, sim.ChestFrame);
            offset = limb.Point - start;
            return true;
        }

        public void Aim(Ray r, Vector3 view)
        {
            ray = r;
            facing = view;
            waiting = false;
        }

        /// <summary>Further in or out, metres. Deeper than the deepest dent the hand would only disappear.</summary>
        public void Press(float change) { press = Mathf.Clamp(press + change, -0.04f * unit, Mathf.Max(0f, 0.9f * plan.Deepest - Rest) + 0.012f * unit); }

        // As far as skin gives way, and a little more so that the breast moves.
        float Rest { get { return 0.6f * plan.dent + 0.01f * unit; } }

        public void Release()
        {
            if (part == SoftPart.Breast) sim.Let(right);
            part = SoftPart.None;
            if (raising) return;        // turning the view does not stop the arms on their way
            foreach (SoftLimb l in limbs) l.Drop();
        }

        public void Lower()
        {
            raising = false;
            Release();
            foreach (SoftLimb l in limbs) l.LetHang();
        }

        /// <summary>Both hands go beside the breasts, where they are easy to reach.</summary>
        public void Raise()
        {
            Release();
            raising = true;
            steps = 0;
            foreach (SoftLimb l in limbs) l.Hold(SoftPart.Hand, 1f, sim.ChestFrame);
        }

        public void Restore()
        {
            raising = false;
            Release();
            foreach (SoftLimb l in limbs) l.Restore();
        }

        /// <summary>How both arms stand. An animation stands them itself.</summary>
        internal sealed class Kept
        {
            public bool raising;
            public readonly Dictionary<bool, SoftLimb.Kept> arms = new Dictionary<bool, SoftLimb.Kept>();
        }

        public Kept Keep()
        {
            var k = new Kept { raising = raising };
            foreach (SoftLimb l in limbs) k.arms[l.right] = l.Keep();
            return k;
        }

        public void Return(Kept k)
        {
            foreach (SoftLimb l in limbs)
                if (k.arms.TryGetValue(l.right, out SoftLimb.Kept arm)) l.Return(arm);
            if (k.raising) Raise();
        }

        SoftLimb Limb { get { return Array.Find(limbs, l => l.right == right); } }

        // ---------------------------------------------------------------- time

        /// <summary>Before the bones swing.</summary>
        public void Advance()
        {
            Quaternion chest = sim.ChestFrame;
            Vector3 at = plan.chest.TransformPoint(origin);
            if (raising)
            {
                foreach (SoftLimb l in limbs)
                {
                    SoftSide s = (l.right ? plan.right : plan.left).shape;
                    Vector3 breast = at + chest * s.center;
                    float x = Mathf.Max(Mathf.Abs(s.center.x) + s.radius, plan.ribs.wide) + 0.05f * unit;
                    Vector3 goal = at + chest * new Vector3(s.sign * x, s.center.y - 0.3f * s.radius, s.wall + 0.8f * s.depth);
                    l.Follow(goal, chest, (goal - breast).normalized);
                }
                if (++steps < 90) return;
                raising = false;
                foreach (SoftLimb l in limbs) l.Drop();
                return;
            }
            if (!Animated)
            {
                foreach (SoftLimb l in limbs)
                    if (!l.Held) l.Rest();
                Wrap();
            }
            if (part == SoftPart.None) return;
            float plane = Vector3.Dot(start - ray.origin, facing) / Mathf.Max(0.05f, Vector3.Dot(ray.direction, facing));
            if (part == SoftPart.Breast)
            {
                sim.Grab(right, grabbed + ray.GetPoint(plane) - start);
                return;
            }
            if (waiting) return;
            SoftLimb limb = Limb;
            Vector3 surface = Vector3.zero;
            float lift = part == SoftPart.Hand ? 0.018f * unit : Thick(limb, part);
            float touch = part == SoftPart.UpperArm ? -1f : Surface(ray, lift, at, chest, out surface);
            if (touch >= 0f) plane = touch + Rest + press;
            else { plane += press; surface = Vector3.zero; }
            limb.Follow(ray.GetPoint(plane) + (touch >= 0f ? Vector3.zero : offset), chest, surface);
        }

        // A straight hand touches a round breast with its palm only. The fingers may reach the other side.
        void Wrap()
        {
            Vector4 a = sim.Skin(false), b = sim.Skin(true);
            a.w = plan.left.ball;
            b.w = plan.right.ball;
            foreach (SoftLimb l in limbs)
                l.Wrap(a, b, Mathf.Min((l.Palm - (Vector3)a).magnitude - a.w, (l.Palm - (Vector3)b).magnitude - b.w) < 0.045f * unit);
        }

        // Where something this thick, moved along the ray, first touches the breasts at rest or the ribs. The breasts as they are
        // now would run away from the hand that follows them.
        float Surface(Ray r, float lift, Vector3 at, Quaternion chest, out Vector3 normal)
        {
            float best = -1f;
            normal = Vector3.zero;
            foreach (bool s in new[] { false, true })
            {
                Vector3 p = sim.Settled(s);
                float ball = (s ? plan.right : plan.left).ball;
                float t = new SoftBar { a = p, b = p, ra = ball, rb = ball }.Hit(r, lift, out _);
                if (t < 0f || (best >= 0f && t >= best)) continue;
                best = t;
                normal = (r.GetPoint(t) - p).normalized;
            }
            Quaternion back = Quaternion.Inverse(chest);
            Vector3 o = back * (r.origin - at), d = back * r.direction;
            float w = plan.ribs.wide + lift, h = plan.ribs.deep + lift;
            float ox = o.x / w, oz = (o.z - plan.ribs.middle) / h, dx = d.x / w, dz = d.z / h;
            float a = dx * dx + dz * dz, b = ox * dx + oz * dz, c = ox * ox + oz * oz - 1f, under = b * b - a * c;
            if (a > 1e-9f && under > 0f)
            {
                float t = (-b - Mathf.Sqrt(under)) / a, y = o.y + t * d.y;
                if (t > 0f && y < 0f && y > -2.6f * plan.ribs.wide && (best < 0f || t < best))
                {
                    best = t;
                    normal = chest * new Vector3((ox + t * dx) / w, 0f, (oz + t * dz) / h).normalized;
                }
            }
            return best;
        }
    }
}
#endif
