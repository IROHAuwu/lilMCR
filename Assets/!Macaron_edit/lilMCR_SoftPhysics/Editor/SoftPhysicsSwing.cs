#if LILMCR_VRCSDK_AVATARS
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// How one side swings. A PhysBone angle limit stops dead, which looks like hitting a wall, so there is none. The PhysBone
    /// moves a hidden weight that sits at the front of the bone and is free to stretch and squash. The bone only aims at it:
    ///   angle = share * atan(offset / (share * length))
    /// Small swings are the same as without a limit, large ones give less and less and never pass share * 90 degrees.
    /// The offset along the walking direction is left out, otherwise running would pull the weight behind the pivot and throw
    /// the bone around. It still shows as squash and stretch.
    /// </summary>
    internal sealed class SoftSwing
    {
        /// <summary>The PhysBone starts this far behind the pivot, in lengths, so its length keeps telling front from back.</summary>
        public const float Behind = 0.6f;
        public const float MaxStretch = 4f;     // of the PhysBone
        const float FullTurn = 90f;             // atan at infinity, degrees
        const float SmallestShare = 0.04f;

        public readonly Vector3 arm;            // pivot to weight in the bone's local space
        public readonly float length;           // the same in metres
        public readonly Quaternion toFrame;     // bone at rest -> x sideways, y up, z the direction that is left out

        // The rest follows the sliders.
        public float share = 0.4f;              // of the turn that the bone takes
        public float up = 1f, sideways = 1f;    // offset that counts, 0 to 1

        /// <summary>Up/down and sideways count the same, so one step follows both.</summary>
        public bool Even { get { return Mathf.Abs(up - sideways) < 0.005f; } }

        SoftSwing(Vector3 arm, float length, Quaternion toFrame)
        {
            this.arm = arm;
            this.length = length;
            this.toFrame = toFrame;
        }

        /// <summary>Length of the PhysBone itself.</summary>
        public float Lever { get { return (1f + Behind) * length; } }
        /// <summary>Distance from the pivot to the point the bone aims at.</summary>
        public float Aim { get { return Mathf.Max(share, SmallestShare); } }

        /// <summary>For a bone that stands as modelled.</summary>
        public static SoftSwing Of(SoftFrame frame, SoftSidePlan side)
        {
            Transform main = side.main;
            // The middle of the breast itself, so it does not matter how the bones of the avatar are laid out.
            Vector3 arm = side.middleLocal;
            float length = main.TransformVector(arm).magnitude;
            Vector3 front = main.TransformVector(arm).normalized;
            Quaternion rotation = frame.rotation;
            // A bone that does not point forward swings around its own direction.
            if (Vector3.Dot(front, rotation * Vector3.forward) < 0.6f)
            {
                Vector3 top = Vector3.Cross(front, rotation * Vector3.right);
                rotation = Quaternion.LookRotation(front, top.sqrMagnitude > 0.01f ? top : rotation * Vector3.up);
            }
            return new SoftSwing(arm, length, Quaternion.Inverse(main.rotation) * rotation);
        }

        /// <summary>A bone that takes the whole turn, for the zones.</summary>
        public static SoftSwing Whole(Vector3 axis, float length)
        {
            return new SoftSwing(axis, length, Quaternion.FromToRotation(Vector3.forward, axis)) { share = 1f };
        }

        public void Tune(SoftTuning t)
        {
            float most = Mathf.Max(t.pitch, t.yaw);
            share = Mathf.Clamp01(most / FullTurn);
            up = most > 0f ? t.pitch / most : 1f;
            sideways = most > 0f ? t.yaw / most : 1f;
        }

        /// <summary>Shape strength for a length change that would be 1 at the designed limit: also without a hard end.</summary>
        public static float Give(float change)
        {
            if (!(change > 0f)) return 0f;
            float c = change * change;
            return change / Mathf.Sqrt(Mathf.Sqrt(1f + c * c));
        }

        /// <summary>The length change that <see cref="Give"/> turns into this strength.</summary>
        public static float Taken(float give)
        {
            if (!(give > 0f)) return 0f;
            float g = give * give;
            return g * g < 1f ? give / Mathf.Sqrt(Mathf.Sqrt(1f - g * g)) : float.PositiveInfinity;
        }

        /// <summary>Squash that gravity alone gives the PhysBone when the avatar lies on its back. The shape for that pose is made without it.</summary>
        public static float Sag(SoftTuning t) { return t.squash > 0f ? Give(t.gravity * t.stretchMotion / t.squash) : 0f; }

        /// <summary>Share of that sag when gravity points this far to the back: the PhysBone's gravity fades in with the lean.</summary>
        public static float Lying(float along)
        {
            along = Mathf.Clamp01(along);
            return along * (1f - Mathf.Sqrt(1f - along * along));
        }

        /// <summary>Length change of the PhysBone, as a share of its lever, that means 1 for Give.</summary>
        public static float Unit(SoftTuning t)
        {
            return t.stretchMotion > 0f ? t.squash / (t.stretchMotion * (1f + Behind)) : 0f;
        }
    }
}
#endif
