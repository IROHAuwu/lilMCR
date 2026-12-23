using System;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    internal enum SoftShape
    {
        FlowLeft = 0,   // gravity points to the avatar's left
        FlowRight = 1,
        FlowBack = 2,   // lying on the back
        FlowFront = 3,  // face down
        FlowUp = 4,     // upside down
        SquashLeft = 5,
        SquashRight = 6,
        StretchLeft = 7,
        StretchRight = 8,
    }

    /// <summary>One breast measured in the chest frame (x right, y up, z forward; world metres).</summary>
    internal struct SoftSide
    {
        public Vector3 center;
        public float radius;
        public float wall;      // z where the movement starts
        public float depth;     // wall to the tip
        public float sign;      // -1 left, +1 right
    }

    /// <summary>How far each kind of shape goes.</summary>
    internal struct SoftAmounts
    {
        public float side;      // lying on the side, 1 = as designed
        public float flow;      // towards the head, 1 = as designed
        public float flatten;   // share of the depth lost on the back
        public float lengthen;  // share of the depth gained face down
        public float squash;    // length change of the bone

        /// <summary>The most any feel and slider can ask for.</summary>
        public static readonly SoftAmounts Most = new SoftAmounts
        {
            side = SoftTuning.MostSide, flow = SoftTuning.MostFlow, flatten = SoftTuning.MostFlatten, lengthen = SoftTuning.MostLengthen, squash = SoftTuning.MostSquash,
        };

        public static SoftAmounts Of(SoftTuning t, bool gravity)
        {
            return new SoftAmounts
            {
                side = gravity ? t.side : 0f, flow = gravity ? t.flow : 0f, flatten = gravity ? t.flatten : 0f, lengthen = gravity ? t.lengthen : 0f, squash = t.squash,
            };
        }

        public float this[SoftShape s]
        {
            get
            {
                switch (s)
                {
                    case SoftShape.FlowBack: return flatten;
                    case SoftShape.FlowFront: return lengthen;
                    case SoftShape.FlowLeft: case SoftShape.FlowRight: return side;
                    case SoftShape.FlowUp: return flow;
                    default: return squash;
                }
            }
        }
    }

    /// <summary>
    /// The deformation as a displacement of space, not of one mesh. Skin and every layer of clothing sample the same
    /// function, so as long as p -> p + D(p) stays one-to-one no layer can pass through another. That holds when D
    /// presses no direction together completely: the symmetric part of -dD/dp stays below 1 everywhere, which makes the map
    /// monotone. Sliding sideways and getting longer cost little there, unlike in the plain norm of dD/dp. The constructor
    /// turns each kind of shape down until the worst mix of a gravity direction and both squash shapes stays under
    /// MaxStrain. Every shape is linear in its amount, so a shape key made for one amount shows any other one exactly.
    /// </summary>
    internal sealed class SoftField
    {
        public const int ShapeCount = 9;
        public const float MaxStrain = 0.8f;
        const float MaxSquashStrain = 0.4f;     // the rest is left to gravity
        const float Reach = 1.6f;               // sideways reach in radii
        const int Grid = 18;

        struct Sample
        {
            public float side, back, front, up;     // strain for an amount of 1
            public float squash;                    // both sides together, for an amount of 1
        }

        readonly SoftSide left, right;
        readonly Sample[] samples;
        readonly float[] amount = new float[ShapeCount];

        /// <summary>What was asked for.</summary>
        public readonly SoftAmounts wanted;

        /// <summary>1 when the requested strength fits, lower when a shape had to be reduced.</summary>
        public float Limiter { get; private set; }

        public SoftField(SoftSide left, SoftSide right, SoftAmounts wanted) : this(left, right, wanted, null) { }

        SoftField(SoftSide left, SoftSide right, SoftAmounts wanted, Sample[] samples)
        {
            this.left = left;
            this.right = right;
            this.wanted = wanted;
            this.samples = samples ?? Measure();
            Limit();
        }

        /// <summary>The same breasts with other amounts. Much cheaper than a new field.</summary>
        public SoftField With(SoftAmounts other) { return new SoftField(left, right, other, samples); }

        public static string Name(SoftShape s) { return "MCR_Soft_" + s; }

        /// <summary>Amount after the limits.</summary>
        public float Amount(SoftShape s) { return amount[(int)s]; }

        public bool Touches(Vector3 p) { return Reaches(left, p) || Reaches(right, p); }

        public Vector3 Eval(SoftShape shape, Vector3 p) { return amount[(int)shape] * Unit(shape, p); }

        /// <summary>The displacement for an amount of 1.</summary>
        public Vector3 Unit(SoftShape shape, Vector3 p)
        {
            switch (shape)
            {
                case SoftShape.SquashLeft: return Squash(left, p, 1f);
                case SoftShape.SquashRight: return Squash(right, p, 1f);
                case SoftShape.StretchLeft: return Squash(left, p, -1f);
                case SoftShape.StretchRight: return Squash(right, p, -1f);
                default:
                    Vector3 a = Flow(left, shape, p), b = Flow(right, shape, p), sum = a + b;
                    // Between the two, where both reach, the depth does not add up twice.
                    if (shape == SoftShape.FlowBack) sum.z += a.z * b.z * 2f / (left.depth + right.depth);
                    else if (shape == SoftShape.FlowFront) sum.z -= a.z * b.z * 2f / (left.depth + right.depth);
                    return sum;
            }
        }

        /// <summary>Columns of dD/dp for an amount of 1.</summary>
        public void UnitJacobian(SoftShape shape, Vector3 p, out Vector3 dx, out Vector3 dy, out Vector3 dz)
        {
            float e = 0.01f * Mathf.Max(1e-4f, Mathf.Min(left.radius, right.radius));
            float k = 0.5f / e;
            dx = (Unit(shape, p + new Vector3(e, 0, 0)) - Unit(shape, p - new Vector3(e, 0, 0))) * k;
            dy = (Unit(shape, p + new Vector3(0, e, 0)) - Unit(shape, p - new Vector3(0, e, 0))) * k;
            dz = (Unit(shape, p + new Vector3(0, 0, e)) - Unit(shape, p - new Vector3(0, 0, e))) * k;
        }

        // ---------------------------------------------------------------- shapes

        // The model stands in gravity, so standing is the zero of every shape. Turned over, the breast first loses the sag it
        // was modelled with (the small upward parts), then gives way in the new direction and keeps its volume.
        static Vector3 Flow(in SoftSide s, SoftShape shape, Vector3 p)
        {
            float dx = p.x - s.center.x, dy = p.y - s.center.y, r = s.radius * Reach;
            float q = (dx * dx + dy * dy) / (r * r);
            if (q >= 1f || p.z <= s.wall) return Vector3.zero;
            float lateral = (1f - q) * (1f - q);
            float h = Mathf.Clamp01((p.z - s.wall) / s.depth);
            float w = lateral * Smooth(h) * Mathf.Min(s.radius, s.depth);  // sideways parts; a flat chest has little to move
            float d = lateral * Ramp(h) * s.depth;              // depth parts
            float middle = w * (1.3f - 0.8f * h);               // more around the middle than at the tip
            dx /= s.radius;
            dy /= s.radius;
            switch (shape)
            {
                case SoftShape.FlowLeft: return Side(s, -1f, dx, dy, w, d, middle);
                case SoftShape.FlowRight: return Side(s, 1f, dx, dy, w, d, middle);
                case SoftShape.FlowUp: return new Vector3(0f, 0.35f * w, 0.03f * d);
                // Flat and wide, the weight slides towards the arms and the collarbones.
                case SoftShape.FlowBack: return new Vector3(0.38f * s.sign * w + 0.45f * dx * middle, 0.34f * w + 0.55f * dy * middle, -d);
                // Hangs: longer, with a narrower base and a full tip.
                default: return new Vector3(-0.55f * dx * middle, 0.2f * w - 0.55f * dy * middle, d);
            }
        }

        // Lying on the side both fall the same way. The lower one is pulled long, most at its lower end; the upper one follows
        // as a whole and comes to rest on it, so the two do not pile up in the cleavage. Both get narrower across the pull.
        static Vector3 Side(in SoftSide s, float direction, float dx, float dy, float w, float d, float middle)
        {
            float along = s.sign == direction ? 0.42f * w + 0.35f * direction * dx * middle : 0.32f * w;
            return new Vector3(direction * along, 0.03f * w - 0.3f * dy * middle, -0.14f * d);
        }

        // Shorter along the axis, wider around it. The factors keep the volume at the amounts the feels use.
        static Vector3 Squash(in SoftSide s, Vector3 p, float sign)
        {
            float dx = p.x - s.center.x, dy = p.y - s.center.y, r = s.radius * Reach;
            float q = (dx * dx + dy * dy) / (r * r);
            if (q >= 1f || p.z <= s.wall) return Vector3.zero;
            float lateral = (1f - q) * (1f - q), h = Mathf.Clamp01((p.z - s.wall) / s.depth), w = lateral * Smooth(h);
            float widen = sign > 0f ? 0.58f : -0.43f;
            return new Vector3(dx * widen * w, dy * widen * w, -sign * s.depth * lateral * Ramp(h));
        }

        static bool Reaches(in SoftSide s, Vector3 p)
        {
            float dx = p.x - s.center.x, dy = p.y - s.center.y, r = s.radius * Reach;
            return dx * dx + dy * dy < r * r && p.z > s.wall;
        }

        static float Smooth(float h) { return h * h * (3f - 2f * h); }

        // 0 to 1 like Smooth, but close to a straight line: the same length change with less strain.
        static float Ramp(float h)
        {
            const float soft = 0.2f, k = 1f / (1f - soft);
            if (h < soft) return 0.5f * k * h * h / soft;
            if (h > 1f - soft) return 1f - 0.5f * k * (1f - h) * (1f - h) / soft;
            return k * (h - 0.5f * soft);
        }

        // ---------------------------------------------------------------- limits

        Sample[] Measure()
        {
            var list = new System.Collections.Generic.List<Sample>(2 * (Grid + 1) * (Grid + 1) * (Grid + 1));
            foreach (SoftSide s in new[] { left, right })
            {
                float r = s.radius * Reach;
                for (int i = 0; i <= Grid; i++)
                    for (int j = 0; j <= Grid; j++)
                        for (int k = 0; k <= Grid; k++)
                        {
                            var p = new Vector3(s.center.x + r * (2f * i / Grid - 1f), s.center.y + r * (2f * j / Grid - 1f), s.wall + s.depth * 1.05f * k / Grid);
                            if (Reaches(s, p)) list.Add(At(p));
                        }
            }
            return list.ToArray();
        }

        Sample At(Vector3 p)
        {
            return new Sample
            {
                side = Mathf.Max(Strain(SoftShape.FlowLeft, p), Strain(SoftShape.FlowRight, p)),
                back = Strain(SoftShape.FlowBack, p), front = Strain(SoftShape.FlowFront, p), up = Strain(SoftShape.FlowUp, p),
                squash = Mathf.Max(Strain(SoftShape.SquashLeft, p), Strain(SoftShape.StretchLeft, p))
                    + Mathf.Max(Strain(SoftShape.SquashRight, p), Strain(SoftShape.StretchRight, p)),
            };
        }

        // Largest eigenvalue of -(J + J transposed) / 2, not below 0: how much the shape presses its worst direction together.
        float Strain(SoftShape shape, Vector3 p)
        {
            UnitJacobian(shape, p, out Vector3 x, out Vector3 y, out Vector3 z);
            return Mathf.Max(0f, Largest(-x.x, -y.y, -z.z, -0.5f * (x.y + y.x), -0.5f * (x.z + z.x), -0.5f * (y.z + z.y)));
        }

        // Squash first, then every gravity direction on its own, then all of them together: asking for a lot of one kind
        // takes as little as possible from the others.
        void Limit()
        {
            float squash = Mathf.Max(0f, wanted.squash), flow = Mathf.Max(0f, wanted.flow), aside = Mathf.Max(0f, wanted.side);
            float flatten = Mathf.Max(0f, wanted.flatten), lengthen = Mathf.Max(0f, wanted.lengthen);
            float worst = 0f;
            foreach (Sample s in samples) worst = Mathf.Max(worst, s.squash);
            if (worst * squash > MaxSquashStrain) squash = MaxSquashStrain / worst;

            // Breasts that nearly touch add up in between, where squash alone can use half of the room. Then it gives some back.
            SoftAmounts final = WithSquash(squash, aside, flow, flatten, lengthen, out float kept);
            if (kept < 1f && squash > 0f) final = WithSquash(squash * Mathf.Max(0.7f, Mathf.Sqrt(kept)), aside, flow, flatten, lengthen, out kept);
            Limiter = 1f;
            for (int i = 0; i < ShapeCount; i++)
            {
                amount[i] = final[(SoftShape)i];
                float asked = wanted[(SoftShape)i];
                if (asked > 0f) Limiter = Mathf.Min(Limiter, amount[i] / asked);
            }
        }

        /// <param name="kept">What is left of the gravity amount that had to give up most, 0 to 1.</param>
        SoftAmounts WithSquash(float squash, float aside, float flow, float flatten, float lengthen, out float kept)
        {
            float back = 0f, front = 0f, side = 0f, up = 0f;
            foreach (Sample s in samples)
            {
                float room = 1f / (MaxStrain - s.squash * squash);
                back = Mathf.Max(back, s.back * room);
                front = Mathf.Max(front, s.front * room);
                side = Mathf.Max(side, s.side * room);
                up = Mathf.Max(up, s.up * room);
            }
            float over = Mathf.Max(1f, Mathf.Max(Mathf.Max(back * flatten, front * lengthen), Mathf.Max(side * aside, up * flow)));
            if (back * flatten > 1f) flatten = 1f / back;
            if (front * lengthen > 1f) lengthen = 1f / front;
            if (side * aside > 1f) aside = 1f / side;
            if (up * flow > 1f) flow = 1f / up;

            float mix = 0f;
            if (aside > 0f || flow > 0f || flatten > 0f || lengthen > 0f)
                foreach (Sample s in samples) mix = Mathf.Max(mix, Gravity(s, aside, flow, flatten, lengthen) / (MaxStrain - s.squash * squash));
            float together = mix > 1f ? 1f / mix : 1f;
            kept = together / over;
            return new SoftAmounts { side = aside * together, flow = flow * together, flatten = flatten * together, lengthen = lengthen * together, squash = squash };
        }

        /// <summary>Upper bound of the strain at p over every unit gravity direction, with both sides fully squashed or stretched.</summary>
        internal float StrainAt(Vector3 p)
        {
            Sample s = At(p);
            return Gravity(s, Amount(SoftShape.FlowLeft), Amount(SoftShape.FlowUp), Amount(SoftShape.FlowBack), Amount(SoftShape.FlowFront)) + s.squash * Amount(SoftShape.SquashLeft);
        }

        /// <summary>
        /// Weight of a gravity shape when gravity points this far along its axis (-1 to 1). The power keeps the sum of all
        /// weights low between two axes: every direction may use nearly the full strain room on its own, where weights that
        /// follow gravity directly would have to share it.
        /// </summary>
        public static float Weight(float along) { return along > 0f ? along * Mathf.Sqrt(along) : 0f; }

        // For a unit g, |gx|^1.5 a + |gy|^1.5 b + |gz|^1.5 c is at most the fourth root of a4 + b4 + c4 (Hoelder).
        static float Gravity(in Sample s, float side, float flow, float flatten, float lengthen)
        {
            float x = s.side * side, y = s.up * flow, z = Mathf.Max(s.back * flatten, s.front * lengthen);
            x *= x; y *= y; z *= z;
            return Mathf.Sqrt(Mathf.Sqrt(x * x + y * y + z * z));
        }

        // Largest eigenvalue of a symmetric 3x3 matrix in closed form.
        static float Largest(float xx, float yy, float zz, float xy, float xz, float yz)
        {
            float mean = (xx + yy + zz) / 3f, a = xx - mean, b = yy - mean, c = zz - mean;
            float p = Mathf.Sqrt((a * a + b * b + c * c + 2f * (xy * xy + xz * xz + yz * yz)) / 6f);
            if (p < 1e-9f) return mean;
            float k = 1f / p;
            a *= k; b *= k; c *= k; xy *= k; xz *= k; yz *= k;
            float half = 0.5f * (a * (b * c - yz * yz) - xy * (xy * c - yz * xz) + xz * (xy * yz - b * xz));
            return mean + 2f * p * Mathf.Cos(Mathf.Acos(Mathf.Clamp(half, -1f, 1f)) / 3f);
        }
    }
}
