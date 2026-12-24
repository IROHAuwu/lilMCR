#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.Dynamics;

namespace lilMCR.SoftPhysics
{
    /// <summary>One upper or lower arm as a round, tapered bar measured on the skin.</summary>
    internal sealed class SoftArm
    {
        const float Upper = 0.12f;          // the shoulder end of the upper arm is chest, not arm
        const float Usual = 0.14f;          // radius per length when no mesh can be measured
        const float SleeveMost = 1.25f;     // loose sleeves are not solid
        const float AloneMost = 1.4f;       // the same against the usual size, when there is only a sleeve to go by

        public Transform bone, next;
        public Vector3 from, to;            // middle of the arm at both ends, world space, avatar as modelled
        public float fromRadius, toRadius;  // metres
        public Transform mark;              // build only: tells Skin Press where it is
        public VRCPhysBoneColliderBase own; // a collider of the avatar that already fits this arm

        Vector3 fromLocal, toLocal;         // the same on the bone, for a pose that changed since
        float boneScale;
        float fromMeasured, toMeasured;

        public void Now(out Vector3 a, out Vector3 b, out float scale)
        {
            a = bone.TransformPoint(fromLocal);
            b = bone.TransformPoint(toLocal);
            scale = Mathf.Abs(bone.lossyScale.x) / boneScale;
        }

        public float Radius { get { return 0.5f * (fromRadius + toRadius); } }
        public float Length { get { return (to - from).magnitude; } }

        /// <param name="size">The user's correction: 1 as measured, 0 when the arms do not push.</param>
        public void Resize(float size)
        {
            fromRadius = fromMeasured * size;
            toRadius = toMeasured * size;
        }

        /// <param name="size">See Resize.</param>
        public static List<SoftArm> Find(GameObject avatar, Animator anim, SkinnedMeshRenderer body, float size)
        {
            var list = new List<SoftArm>();
            foreach ((HumanBodyBones a, HumanBodyBones b) in new[]
            {
                (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
                (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            })
            {
                Transform bone = anim.GetBoneTransform(a), next = anim.GetBoneTransform(b);
                if (bone == null || next == null || !((next.position - bone.position).magnitude > 1e-4f)) continue;
                float start = a == HumanBodyBones.LeftUpperArm || a == HumanBodyBones.RightUpperArm ? Upper : 0f;
                float usual = Usual * (next.position - bone.position).magnitude;
                list.Add(new SoftArm
                {
                    bone = bone, next = next, fromRadius = usual, toRadius = usual,
                    from = Vector3.Lerp(bone.position, next.position, start), to = next.position,
                });
            }
            Measure(avatar, anim, body, list);
            foreach (SoftArm arm in list)
            {
                arm.fromMeasured = arm.fromRadius;
                arm.toMeasured = arm.toRadius;
                arm.Resize(size);
                arm.fromLocal = arm.bone.InverseTransformPoint(arm.from);
                arm.toLocal = arm.bone.InverseTransformPoint(arm.to);
                arm.boneScale = Mathf.Max(1e-6f, Mathf.Abs(arm.bone.lossyScale.x));
            }
            VRCPhysBoneColliderBase[] colliders = avatar.GetComponentsInChildren<VRCPhysBoneColliderBase>(true);
            foreach (SoftArm arm in list) arm.own = Array.Find(colliders, arm.Fits);
            return list;
        }

        // ---------------------------------------------------------------- size

        /// <summary>Middle and radius of the arm at a third and at three quarters of its length, on one mesh.</summary>
        struct Fit
        {
            public Vector2 middle0, middle1;
            public float radius0, radius1;
            public float Mean { get { return 0.5f * (radius0 + radius1); } }
        }

        const float At0 = 0.35f, At1 = 0.78f;

        static void Measure(GameObject avatar, Animator anim, SkinnedMeshRenderer body, List<SoftArm> arms)
        {
            var bodyFits = new Fit?[arms.Count];
            var others = new List<Fit>[arms.Count];
            foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r != body && (!r.enabled || !r.gameObject.activeInHierarchy)) continue;
                Mesh mesh = r.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                Transform[] bones = r.bones;      // every read makes a new array
                int[] owner = Owners(anim, bones, arms);
                if (owner == null) continue;
                Vector3[] vertices = mesh.vertices;
                Matrix4x4[] bind = mesh.bindposes;
                var counts = mesh.GetBonesPerVertex();
                var weights = mesh.GetAllBoneWeights();
                if (counts.Length != vertices.Length) continue;
                var points = new List<Vector3>[arms.Count];
                int at = 0;
                for (int v = 0; v < vertices.Length; v++)
                {
                    int arm = -1;
                    float share = 0f;
                    Vector3 p = Vector3.zero;
                    for (int c = counts[v]; c > 0; c--, at++)
                    {
                        BoneWeight1 w = weights[at];
                        if (w.boneIndex < 0 || w.boneIndex >= owner.Length || w.boneIndex >= bind.Length || owner[w.boneIndex] < 0) continue;
                        // The strongest bone comes first. One bone is enough for a radius.
                        if (arm < 0) { arm = owner[w.boneIndex]; p = bones[w.boneIndex].TransformPoint(bind[w.boneIndex].MultiplyPoint3x4(vertices[v])); }
                        if (owner[w.boneIndex] == arm) share += w.weight;
                    }
                    if (share < 0.6f) continue;
                    if (points[arm] == null) points[arm] = new List<Vector3>();
                    points[arm].Add(p);
                }
                for (int i = 0; i < arms.Count; i++)
                {
                    if (points[i] == null || !arms[i].TryFit(points[i], out Fit fit)) continue;
                    if (r == body) bodyFits[i] = fit;
                    else (others[i] ?? (others[i] = new List<Fit>())).Add(fit);
                }
            }
            for (int i = 0; i < arms.Count; i++)
            {
                Fit? skin = bodyFits[i];
                if (others[i] != null)
                {
                    others[i].Sort((a, b) => a.Mean.CompareTo(b.Mean));
                    float most = float.MaxValue;
                    // The closest layer when the body has no arms, or only a shrunk rest of them under the clothes.
                    if (skin == null || skin.Value.Mean < 0.6f * others[i][0].Mean)
                    {
                        skin = others[i][0];
                        most = AloneMost * arms[i].Radius;
                    }
                    // Clothes over the skin make the arm wider, but only so much.
                    float mean = skin.Value.Mean, wide = others[i][others[i].Count - 1].Mean;
                    float grow = Mathf.Min(Mathf.Clamp(wide / mean, 1f, SleeveMost), most / mean);
                    Fit f = skin.Value;
                    f.radius0 *= grow;
                    f.radius1 *= grow;
                    skin = f;
                }
                if (skin != null) arms[i].Take(skin.Value);
            }
        }

        // Which arm each bone of a mesh belongs to: the bones below the arm, twist and sleeve bones included, without the next part.
        static int[] Owners(Animator anim, Transform[] bones, List<SoftArm> arms)
        {
            var owner = new int[bones.Length];
            bool any = false;
            var ends = new Dictionary<Transform, int>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                Transform t = anim.GetBoneTransform((HumanBodyBones)i);
                if (t != null) ends[t] = arms.FindIndex(x => x.bone == t);
            }
            for (int i = 0; i < bones.Length; i++)
            {
                owner[i] = -1;
                for (Transform t = bones[i]; t != null; t = t.parent)
                    if (ends.TryGetValue(t, out int arm)) { owner[i] = arm; break; }
                any |= owner[i] >= 0;
            }
            return any ? owner : null;
        }

        void Axes(out Vector3 along, out Vector3 u, out Vector3 w)
        {
            along = (to - from).normalized;
            u = Vector3.Cross(along, Mathf.Abs(along.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            w = Vector3.Cross(along, u);
        }

        bool TryFit(List<Vector3> points, out Fit fit)
        {
            Axes(out Vector3 along, out Vector3 u, out Vector3 w);
            var xs = new[] { new List<float>(), new List<float>() };
            var ys = new[] { new List<float>(), new List<float>() };
            float length = Length;
            foreach (Vector3 p in points)
            {
                Vector3 d = p - from;
                float t = Vector3.Dot(d, along) / length;
                if (t < 0.15f || t > 0.95f) continue;
                int half = t < 0.5f * (At0 + At1) ? 0 : 1;
                xs[half].Add(Vector3.Dot(d, u));
                ys[half].Add(Vector3.Dot(d, w));
            }
            fit = default;
            if (xs[0].Count < 12 || xs[1].Count < 12) return false;
            fit.radius0 = Round(xs[0], ys[0], out fit.middle0);
            fit.radius1 = Round(xs[1], ys[1], out fit.middle1);
            // A strap or a bracelet is not an arm.
            return Mathf.Min(fit.radius0, fit.radius1) > 0.04f * length && Mathf.Max(fit.radius0, fit.radius1) < 0.45f * length;
        }

        static float Round(List<float> x, List<float> y, out Vector2 middle)
        {
            x.Sort();
            y.Sort();
            float x0 = SoftPlan.At(x, 0.05f), x1 = SoftPlan.At(x, 0.95f), y0 = SoftPlan.At(y, 0.05f), y1 = SoftPlan.At(y, 0.95f);
            middle = 0.5f * new Vector2(x0 + x1, y0 + y1);
            return 0.25f * (x1 - x0 + y1 - y0);
        }

        void Take(Fit f)
        {
            Axes(out Vector3 along, out Vector3 u, out Vector3 w);
            Vector3 start = from;
            float length = Length, mean = f.Mean;
            Vector3 End(float t)
            {
                Vector2 m = Vector2.LerpUnclamped(f.middle0, f.middle1, (t - At0) / (At1 - At0));
                m = Vector2.ClampMagnitude(m, mean);
                return start + along * (t * length) + u * m.x + w * m.y;
            }
            float Wide(float t)
            {
                return Mathf.Clamp(Mathf.LerpUnclamped(f.radius0, f.radius1, (t - At0) / (At1 - At0)), 0.6f * mean, 1.5f * mean);
            }
            from = End(0f);
            to = End(1f);
            fromRadius = Wide(0f);
            toRadius = Wide(1f);
        }

        // ---------------------------------------------------------------- colliders of the avatar

        /// <summary>True for a collider that moves with this part of the arm.</summary>
        public bool Holds(VRCPhysBoneColliderBase c)
        {
            Transform t = c.GetRootTransform();
            return t != null && t.IsChildOf(bone) && !t.IsChildOf(next);
        }

        bool Fits(VRCPhysBoneColliderBase c)
        {
            if (!c.enabled || !c.gameObject.activeInHierarchy || c.insideBounds || c.shapeType != VRCPhysBoneColliderBase.ShapeType.Capsule || !Holds(c)) return false;
            SoftCollider s = SoftCollider.Of(c);
            Vector3 along = (to - from).normalized;
            float slack = 0.3f * Radius;
            return s.radius > 0.95f * Radius && s.radius < 1.25f * Radius
                && Mathf.Abs(Vector3.Dot((s.b - s.a).normalized, along)) > 0.97f
                && Vector3.ProjectOnPlane(0.5f * (s.a + s.b) - 0.5f * (from + to), along).magnitude < slack
                && (s.b - s.a).magnitude + 2f * s.radius > 0.75f * Length
                && Mathf.Abs(Vector3.Dot(0.5f * (s.a + s.b) - 0.5f * (from + to), along)) < 0.15f * Length;
        }
    }

    /// <summary>A PhysBone collider in world space.</summary>
    internal struct SoftCollider
    {
        public Vector3 a, b;            // ends of the middle line of a capsule, equal for a sphere
        public float radius;
        public bool plane, inside;

        public static SoftCollider Of(VRCPhysBoneColliderBase c)
        {
            Transform t = c.GetRootTransform();
            Vector3 s = t.lossyScale;
            float scale = Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
            Vector3 middle = t.TransformPoint(c.position), axis = t.rotation * c.rotation * Vector3.up;
            float half = c.shapeType == VRCPhysBoneColliderBase.ShapeType.Capsule ? Mathf.Max(0f, 0.5f * c.height - c.radius) * scale : 0f;
            bool plane = c.shapeType == VRCPhysBoneColliderBase.ShapeType.Plane;
            return new SoftCollider
            {
                a = middle - axis * half, b = plane ? middle + axis : middle + axis * half,
                radius = plane ? 0f : c.radius * scale, plane = plane, inside = c.insideBounds,
            };
        }

        /// <summary>How deep a ball is inside it, metres. Negative while there is room.</summary>
        public float Depth(Vector3 point, float ball)
        {
            if (plane) return ball - Vector3.Dot(point - a, b - a);
            Vector3 d = b - a;
            float t = d.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(point - a, d) / d.sqrMagnitude) : 0f;
            float distance = (point - a - t * d).magnitude;
            return inside ? distance + ball - radius : radius + ball - distance;
        }
    }
}
#endif
