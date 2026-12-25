using System;
using System.Threading.Tasks;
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
        SlideBack = 9,  // lying on the back: around the ribs, together with FlowBack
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

    /// <summary>The torso at the height of the breasts as an ellipse in the chest frame. Metres.</summary>
    internal struct SoftTorso
    {
        public float middle;        // z
        public float wide, deep;    // half axes

        const float LeastSlope = 0.2f, MostSlope = 0.75f;

        /// <summary>Sine of the angle between the surface at x and the front.</summary>
        public float Slope(float x)
        {
            float k = Mathf.Min(Mathf.Abs(x) / wide, 0.9f), tan = k * deep / (wide * Mathf.Sqrt(1f - k * k));
            return Mathf.Clamp(tan / Mathf.Sqrt(1f + tan * tan), LeastSlope, MostSlope);
        }
    }

    /// <summary>How far each kind of shape goes.</summary>
    internal struct SoftAmounts
    {
        public float side;      // lying on the side, 1 = as designed
        public float flow;      // towards the head, 1 = as designed
        public float flatten;   // share of the depth lost on the back
        public float lengthen;  // share of the depth gained face down
        public float squash;    // length change of the bone
        public float slide;     // around the ribs on the back, 1 = as designed

        /// <summary>The most any feel and slider can ask for.</summary>
        public static readonly SoftAmounts Most = new SoftAmounts
        {
            side = SoftTuning.MostSide, flow = SoftTuning.MostFlow, flatten = SoftTuning.MostFlatten, lengthen = SoftTuning.MostLengthen, squash = SoftTuning.MostSquash, slide = SoftTuning.MostSpread,
        };

        public static SoftAmounts Of(SoftTuning t, bool gravity)
        {
            return new SoftAmounts
            {
                side = gravity ? t.side : 0f, flow = gravity ? t.flow : 0f, flatten = gravity ? t.flatten : 0f, lengthen = gravity ? t.lengthen : 0f, squash = t.squash,
                slide = gravity ? t.spread : 0f,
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
                    case SoftShape.SlideBack: return slide;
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
        public const int ShapeCount = 10;
        public const float MaxStrain = 0.8f;
        const float MaxSquashStrain = 0.4f;     // the rest is left to gravity
        const float Reach = 1.6f;               // sideways reach in radii
        const int Grid = 18;

        struct Sample
        {
            public float side, back, front, up, slide;  // strain for an amount of 1
            public float squash;                    // both sides together, for an amount of 1
        }

        readonly SoftSide left, right;
        readonly SoftTorso ribs;
        readonly Track leftTrack, rightTrack;
        readonly Sample[] samples;
        readonly float[] amount = new float[ShapeCount];

        /// <summary>What was asked for.</summary>
        public readonly SoftAmounts wanted;

        /// <summary>1 when the requested strength fits, lower when a shape had to be reduced.</summary>
        public float Limiter { get; private set; }

        public SoftField(SoftSide left, SoftSide right, SoftAmounts wanted) : this(left, right, default, wanted) { }

        /// <param name="ribs">Without it nothing slides around the body.</param>
        public SoftField(SoftSide left, SoftSide right, SoftTorso ribs, SoftAmounts wanted) : this(left, right, ribs, wanted, null) { }

        SoftField(SoftSide left, SoftSide right, SoftTorso ribs, SoftAmounts wanted, Sample[] samples)
        {
            this.left = left;
            this.right = right;
            this.ribs = ribs;
            leftTrack = Track.Of(left, ribs);
            rightTrack = Track.Of(right, ribs);
            this.wanted = wanted;
            this.samples = samples ?? Measure();
            Limit();
        }

        /// <summary>The same breasts with other amounts. Much cheaper than a new field.</summary>
        public SoftField With(SoftAmounts other) { return new SoftField(left, right, ribs, other, samples); }

        public static string Name(SoftShape s) { return "MCR_Soft_" + s; }

        /// <summary>Amount after the limits.</summary>
        public float Amount(SoftShape s) { return amount[(int)s]; }

        public bool Touches(Vector3 p) { return Reaches(left, p) || Reaches(right, p) || leftTrack.Holds(p) || rightTrack.Holds(p); }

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
                case SoftShape.SlideBack: return leftTrack.Move(p) + rightTrack.Move(p);     // never both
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

        /// <summary>
        /// The way around the ribs that one side takes on the back. What lies in front of the ribs moves along the ellipse of
        /// the torso, so skin at the side of the body turns towards the back instead of going straight out. Nothing moves at
        /// the breastbone and behind the armpit; in between, what is drawn out gets thinner and what is pushed together gets
        /// thicker by the same volume. An angle here is the parameter of the ellipse: 0 in front, 90 degrees at the side.
        /// </summary>
        readonly struct Track
        {
            const float Last = 2f;              // radians, just behind the armpit
            const float Least = 0.5f;           // room to come to rest in
            const float Thicker = 0.7f, Thinner = 0.25f;    // share of the volume that shows; FlowBack already takes off the top

            readonly SoftSide side;
            readonly SoftTorso ribs;
            readonly float start, most, end;    // angles: at rest, furthest, at rest again
            readonly float way;                 // metres along the ribs

            Track(in SoftSide side, in SoftTorso ribs, float start, float most, float end, float way)
            {
                this.side = side;
                this.ribs = ribs;
                this.start = start;
                this.most = most;
                this.end = end;
                this.way = way;
            }

            public static Track Of(in SoftSide s, in SoftTorso ribs)
            {
                if (!(ribs.wide > 0f) || !(ribs.deep > 0f)) return default;
                float x = Mathf.Abs(s.center.x), r = s.radius;
                float middle = Mathf.Atan2(x / ribs.wide, Mathf.Max(0f, s.wall + 0.5f * s.depth - ribs.middle) / ribs.deep), pace = Pace(ribs, middle);
                float most = Mathf.Min(middle + 0.5f * r / pace, Last - Least);
                float start = Mathf.Min(Mathf.Max(0f, middle - 1.1f * r / pace), most - 0.3f);
                float end = Mathf.Clamp(most + 1.8f * r / Pace(ribs, most), most + Least, Last);
                return new Track(s, ribs, Mathf.Max(0f, start), most, end, Mathf.Min(Way * x, 0.3f * r));
            }

            /// <summary>Metres of surface per radian.</summary>
            static float Pace(in SoftTorso t, float angle)
            {
                float s = t.deep * Mathf.Sin(angle), c = t.wide * Mathf.Cos(angle);
                return Mathf.Sqrt(s * s + c * c);
            }

            public bool Holds(Vector3 p) { return At(p, out _, out _, out _, out _, out _); }

            bool At(Vector3 p, out float angle, out float ring, out float pace, out float height, out float free)
            {
                angle = ring = pace = height = free = 0f;
                float x = p.x * side.sign, dy = (p.y - side.center.y) / (side.radius * Reach);
                if (!(way > 0f) || x <= 0f || dy * dy >= 1f) return false;
                float u = x / ribs.wide, v = (p.z - ribs.middle) / ribs.deep;
                angle = Mathf.Atan2(u, v);
                if (angle <= start || angle >= end) return false;
                ring = Mathf.Sqrt(u * u + v * v);
                pace = Pace(ribs, angle);
                height = (ring - 1f) * ribs.wide * ribs.deep / pace;
                // The deeper, the firmer it sits on the ribs. What floats far in front of the breast is not part of it.
                float h = height / side.depth;
                free = Smooth(Mathf.Clamp01((h + 0.4f) / 0.8f)) * Smooth(Mathf.Clamp01((3.2f - h) / 1.6f)) * (1f - dy * dy) * (1f - dy * dy);
                return free > 0f;
            }

            public Vector3 Move(Vector3 p)
            {
                if (!At(p, out float angle, out float ring, out float pace, out float height, out float free)) return Vector3.zero;
                float a = (angle - start) / (most - start), b = (end - angle) / (end - most);
                float share = angle < most ? Smooth(a) : Smooth(b);
                float grow = angle < most ? 6f * a * (1f - a) / (most - start) : -6f * b * (1f - b) / (end - most);
                float turned = angle + way * free * share / pace;
                float thick = height > 0f ? height * height / (height + 0.15f * side.depth) : 0f;
                height -= (grow > 0f ? Thinner : Thicker) * thick * way * free * grow / pace;
                float to = 1f + height * Pace(ribs, turned) / (ribs.wide * ribs.deep);
                return new Vector3(side.sign * ribs.wide * (to * Mathf.Sin(turned) - ring * Mathf.Sin(angle)), 0f, ribs.deep * (to * Mathf.Cos(turned) - ring * Mathf.Cos(angle)));
            }

            /// <summary>Points for the limits, between which nothing changes quickly.</summary>
            public void Fill(System.Collections.Generic.List<Vector3> list)
            {
                if (!(way > 0f)) return;
                const int around = 16, up = 8, deep = 8;
                for (int i = 1; i < around; i++)
                    for (int j = 1; j < up; j++)
                        for (int k = 0; k <= deep; k++)
                        {
                            float angle = Mathf.Lerp(start, end, (float)i / around), h = Mathf.Lerp(-0.35f, 1.2f, (float)k / deep) * side.depth;
                            float ring = 1f + h * Pace(ribs, angle) / (ribs.wide * ribs.deep);
                            list.Add(new Vector3(side.sign * ribs.wide * ring * Mathf.Sin(angle), side.center.y + side.radius * Reach * (2f * j / up - 1f), ribs.middle + ribs.deep * ring * Mathf.Cos(angle)));
                        }
            }
        }

        /// <summary>How far a side slides on the back, as a share of its distance from the middle. The bone does the rest, see SoftPlan.Outward.</summary>
        public const float Way = 0.26f;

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
            var list = new System.Collections.Generic.List<Vector3>(2 * (Grid + 1) * (Grid + 1) * (Grid + 1));
            foreach (SoftSide s in new[] { left, right })
            {
                float r = s.radius * Reach;
                for (int i = 0; i <= Grid; i++)
                    for (int j = 0; j <= Grid; j++)
                        for (int k = 0; k <= Grid; k++)
                        {
                            var p = new Vector3(s.center.x + r * (2f * i / Grid - 1f), s.center.y + r * (2f * j / Grid - 1f), s.wall + s.depth * 1.05f * k / Grid);
                            if (Reaches(s, p)) list.Add(p);
                        }
            }
            leftTrack.Fill(list);
            rightTrack.Fill(list);
            var result = new Sample[list.Count];
            Parallel.For(0, result.Length, i => result[i] = At(list[i]));
            return result;
        }

        Sample At(Vector3 p)
        {
            return new Sample
            {
                side = Mathf.Max(Strain(SoftShape.FlowLeft, p), Strain(SoftShape.FlowRight, p)),
                back = Strain(SoftShape.FlowBack, p), front = Strain(SoftShape.FlowFront, p), up = Strain(SoftShape.FlowUp, p),
                slide = ribs.wide > 0f ? Strain(SoftShape.SlideBack, p) : 0f,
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
            float flatten = Mathf.Max(0f, wanted.flatten), lengthen = Mathf.Max(0f, wanted.lengthen), slide = Mathf.Max(0f, wanted.slide);
            float worst = 0f;
            foreach (Sample s in samples) worst = Mathf.Max(worst, s.squash);
            if (worst * squash > MaxSquashStrain) squash = MaxSquashStrain / worst;

            // Breasts that nearly touch add up in between, where squash alone can use half of the room. Then it gives some back.
            SoftAmounts final = WithSquash(squash, aside, flow, flatten, lengthen, slide, out float kept);
            if (kept < 1f && squash > 0f) final = WithSquash(squash * Mathf.Max(0.7f, Mathf.Sqrt(kept)), aside, flow, flatten, lengthen, slide, out kept);
            Limiter = 1f;
            for (int i = 0; i < ShapeCount; i++)
            {
                amount[i] = final[(SoftShape)i];
                float asked = wanted[(SoftShape)i];
                if (asked > 0f) Limiter = Mathf.Min(Limiter, amount[i] / asked);
            }
        }

        /// <param name="kept">What is left of the gravity amount that had to give up most, 0 to 1.</param>
        SoftAmounts WithSquash(float squash, float aside, float flow, float flatten, float lengthen, float slide, out float kept)
        {
            float back = 0f, front = 0f, side = 0f, up = 0f;
            foreach (Sample s in samples)
            {
                float room = 1f / (MaxStrain - s.squash * squash);
                back = Mathf.Max(back, (s.back * flatten + s.slide * slide) * room);     // these two always come together
                front = Mathf.Max(front, s.front * room);
                side = Mathf.Max(side, s.side * room);
                up = Mathf.Max(up, s.up * room);
            }
            float over = Mathf.Max(1f, Mathf.Max(Mathf.Max(back, front * lengthen), Mathf.Max(side * aside, up * flow)));
            if (back > 1f) { flatten /= back; slide /= back; }
            if (front * lengthen > 1f) lengthen = 1f / front;
            if (side * aside > 1f) aside = 1f / side;
            if (up * flow > 1f) flow = 1f / up;

            float mix = 0f;
            if (aside > 0f || flow > 0f || flatten > 0f || lengthen > 0f || slide > 0f)
                foreach (Sample s in samples) mix = Mathf.Max(mix, Gravity(s, aside, flow, flatten, lengthen, slide) / (MaxStrain - s.squash * squash));
            float together = mix > 1f ? 1f / mix : 1f;
            kept = together / over;
            return new SoftAmounts { side = aside * together, flow = flow * together, flatten = flatten * together, lengthen = lengthen * together, squash = squash, slide = slide * together };
        }

        /// <summary>Upper bound of the strain at p over every unit gravity direction, with both sides fully squashed or stretched.</summary>
        internal float StrainAt(Vector3 p)
        {
            Sample s = At(p);
            return Gravity(s, Amount(SoftShape.FlowLeft), Amount(SoftShape.FlowUp), Amount(SoftShape.FlowBack), Amount(SoftShape.FlowFront), Amount(SoftShape.SlideBack)) + s.squash * Amount(SoftShape.SquashLeft);
        }

        /// <summary>
        /// Weight of a gravity shape when gravity points this far along its axis (-1 to 1). The power keeps the sum of all
        /// weights low between two axes: every direction may use nearly the full strain room on its own, where weights that
        /// follow gravity directly would have to share it.
        /// </summary>
        public static float Weight(float along) { return along > 0f ? along * Mathf.Sqrt(along) : 0f; }

        // For a unit g, |gx|^1.5 a + |gy|^1.5 b + |gz|^1.5 c is at most the fourth root of a4 + b4 + c4 (Hoelder).
        static float Gravity(in Sample s, float side, float flow, float flatten, float lengthen, float slide)
        {
            float x = s.side * side, y = s.up * flow, z = Mathf.Max(s.back * flatten + s.slide * slide, s.front * lengthen);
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
