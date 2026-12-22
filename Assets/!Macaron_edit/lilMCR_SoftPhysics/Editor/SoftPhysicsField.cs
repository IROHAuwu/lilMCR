using System;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    internal enum SoftShape
    {
        FlowLeft = 0,   // gravity points to the avatar's left
        FlowRight = 1,
        FlowBack = 2,   // lying on the back
        FlowFront = 3,  // leaning forward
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

    /// <summary>
    /// The deformation as a displacement of space, not of one mesh. Skin and every layer of clothing sample the same
    /// function, so as long as p -> p + D(p) stays one-to-one no layer can pass through another. That holds when the
    /// norm of dD/dp is below 1; the constructor scales all shapes down together until the worst mix of a gravity
    /// direction and both squash shapes stays under MaxStrain.
    /// </summary>
    internal sealed class SoftField
    {
        public const int ShapeCount = 9;
        public const float MaxStrain = 0.7f;
        const float Reach = 1.6f;       // sideways reach in radii
        const int Grid = 18;

        readonly SoftSide left, right;
        readonly float flow, squash;

        /// <summary>1 when the requested strength fits, lower when it had to be reduced.</summary>
        public float Limiter { get; private set; }
        /// <summary>Largest strain found for the unreduced shapes.</summary>
        public float RequestedStrain { get; private set; }

        public SoftField(SoftSide left, SoftSide right, float flow, float squash)
        {
            this.left = left;
            this.right = right;
            this.flow = Mathf.Max(0f, flow);
            this.squash = Mathf.Max(0f, squash);
            Limiter = 1f;
            RequestedStrain = WorstStrain();
            if (RequestedStrain > MaxStrain) Limiter = MaxStrain / RequestedStrain;
        }

        public static string Name(SoftShape s) { return "MCR_Soft_" + s; }

        public bool Touches(Vector3 p) { return Weight(left, p) > 0f || Weight(right, p) > 0f; }

        public Vector3 Eval(SoftShape shape, Vector3 p)
        {
            switch (shape)
            {
                case SoftShape.SquashLeft: return Limiter * Squash(left, p, squash);
                case SoftShape.SquashRight: return Limiter * Squash(right, p, squash);
                case SoftShape.StretchLeft: return Limiter * Squash(left, p, -squash);
                case SoftShape.StretchRight: return Limiter * Squash(right, p, -squash);
                default: return Limiter * (Flow(left, shape, p) + Flow(right, shape, p));
            }
        }

        /// <summary>Columns of dD/dp.</summary>
        public void Jacobian(SoftShape shape, Vector3 p, out Vector3 dx, out Vector3 dy, out Vector3 dz)
        {
            float e = 0.01f * Mathf.Max(1e-4f, Mathf.Min(left.radius, right.radius));
            float k = 0.5f / e;
            dx = (Eval(shape, p + new Vector3(e, 0, 0)) - Eval(shape, p - new Vector3(e, 0, 0))) * k;
            dy = (Eval(shape, p + new Vector3(0, e, 0)) - Eval(shape, p - new Vector3(0, e, 0))) * k;
            dz = (Eval(shape, p + new Vector3(0, 0, e)) - Eval(shape, p - new Vector3(0, 0, e))) * k;
        }

        Vector3 Flow(in SoftSide s, SoftShape shape, Vector3 p)
        {
            float w = Weight(s, p) * s.radius * flow;
            if (w <= 0f) return Vector3.zero;
            Vector2 q = Radial(s, p);
            switch (shape)
            {
                case SoftShape.FlowLeft: return new Vector3(-0.16f * w, 0f, -0.02f * w);
                case SoftShape.FlowRight: return new Vector3(0.16f * w, 0f, -0.02f * w);
                case SoftShape.FlowBack: return new Vector3((0.09f * s.sign + 0.05f * q.x) * w, (0.04f + 0.05f * q.y) * w, -0.18f * w);
                case SoftShape.FlowFront: return new Vector3(-0.05f * q.x * w, -0.05f * q.y * w, 0.12f * w);
                default: return new Vector3(0f, 0.16f * w, -0.02f * w);
            }
        }

        // Shorter along the axis, wider around it: lx = ly = 1 / sqrt(lz) keeps the volume.
        static Vector3 Squash(in SoftSide s, Vector3 p, float amount)
        {
            float w = Weight(s, p);
            if (w <= 0f || Mathf.Approximately(amount, 0f)) return Vector3.zero;
            float widen = 1f / Mathf.Sqrt(Mathf.Clamp(1f - amount, 0.25f, 2f)) - 1f;
            Vector2 q = Radial(s, p) * s.radius * widen * w;
            // The bone already moves the tip; the shape adds half of the length change so thin skin follows as well.
            return new Vector3(q.x, q.y, -0.5f * amount * s.depth * w);
        }

        static Vector2 Radial(in SoftSide s, Vector3 p)
        {
            return new Vector2(p.x - s.center.x, p.y - s.center.y) / s.radius;
        }

        // Smooth in every direction. Constant in front of the tip, so loose clothing moves with the skin under it.
        static float Weight(in SoftSide s, Vector3 p)
        {
            float dx = p.x - s.center.x, dy = p.y - s.center.y, r = s.radius * Reach;
            float q = (dx * dx + dy * dy) / (r * r);
            if (q >= 1f || p.z <= s.wall) return 0f;
            float h = Mathf.Clamp01((p.z - s.wall) / s.depth);
            return (1f - q) * (1f - q) * h * h * (3f - 2f * h);
        }

        float WorstStrain()
        {
            float worst = 0f;
            foreach (SoftSide s in new[] { left, right })
            {
                float r = s.radius * Reach;
                for (int i = 0; i <= Grid; i++)
                    for (int j = 0; j <= Grid; j++)
                        for (int k = 0; k <= Grid; k++)
                        {
                            var p = new Vector3(s.center.x + r * (2f * i / Grid - 1f), s.center.y + r * (2f * j / Grid - 1f), s.wall + s.depth * 1.05f * k / Grid);
                            if (Weight(s, p) <= 0f) continue;
                            worst = Mathf.Max(worst, StrainAt(p));
                        }
            }
            return worst;
        }

        /// <summary>
        /// Upper bound of the strain at p over every unit gravity direction, with both sides fully squashed or stretched.
        /// Frobenius norms are never smaller than the operator norm, and |gx| a + |gy| b + |gz| c is at most sqrt(a2+b2+c2).
        /// </summary>
        internal float StrainAt(Vector3 p)
        {
            float x = Mathf.Max(Norm(SoftShape.FlowLeft, p), Norm(SoftShape.FlowRight, p));
            float z = Mathf.Max(Norm(SoftShape.FlowBack, p), Norm(SoftShape.FlowFront, p));
            float y = Norm(SoftShape.FlowUp, p);
            return Mathf.Sqrt(x * x + y * y + z * z)
                + Mathf.Max(Norm(SoftShape.SquashLeft, p), Norm(SoftShape.StretchLeft, p))
                + Mathf.Max(Norm(SoftShape.SquashRight, p), Norm(SoftShape.StretchRight, p));
        }

        float Norm(SoftShape shape, Vector3 p)
        {
            Jacobian(shape, p, out Vector3 a, out Vector3 b, out Vector3 c);
            return Mathf.Sqrt(a.sqrMagnitude + b.sqrMagnitude + c.sqrMagnitude);
        }
    }
}
