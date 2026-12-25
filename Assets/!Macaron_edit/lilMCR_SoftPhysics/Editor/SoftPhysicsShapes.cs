using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.SoftPhysics
{
    /// <summary>The chest frame: origin and axes in world space.</summary>
    internal struct SoftFrame
    {
        public Vector3 origin;
        public Quaternion rotation;

        public Vector3 ToLocal(Vector3 world) { return Quaternion.Inverse(rotation) * (world - origin); }
        public Vector3 ToWorld(Vector3 local) { return origin + rotation * local; }
    }

    /// <summary>Skinned vertices of one renderer in its current pose, with the matrix that took each vertex there.</summary>
    internal sealed class SoftSkin
    {
        public Vector3[] world;
        public Matrix4x4[] matrix;
        public float[] torso;       // share of the weight on torso bones
        public float[] leftWeight, rightWeight;

        public static SoftSkin Read(SkinnedMeshRenderer r, HashSet<Transform> torsoBones, HashSet<Transform> leftBones, HashSet<Transform> rightBones)
        {
            Mesh mesh = r != null ? r.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) return null;
            Transform[] bones = r.bones;
            Matrix4x4[] bind = mesh.bindposes;
            if (bones.Length == 0 || bind.Length == 0) return null;

            int n = mesh.vertexCount;
            var skin = new Matrix4x4[Mathf.Min(bones.Length, bind.Length)];
            var kind = new int[skin.Length];
            bool any = false;
            for (int i = 0; i < skin.Length; i++)
            {
                if (bones[i] == null) { skin[i] = Matrix4x4.zero; continue; }
                skin[i] = bones[i].localToWorldMatrix * bind[i];
                if (torsoBones.Contains(bones[i])) { kind[i] |= 1; any = true; }
                if (leftBones.Contains(bones[i])) kind[i] |= 2;
                if (rightBones.Contains(bones[i])) kind[i] |= 4;
            }
            if (!any) return null;

            var s = new SoftSkin
            {
                matrix = new Matrix4x4[n], torso = new float[n], leftWeight = new float[n], rightWeight = new float[n],
            };
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            if (counts.Length != n) return null;
            int at = 0;
            for (int v = 0; v < n; v++)
            {
                Matrix4x4 m = Matrix4x4.zero;
                float total = 0f;
                for (int c = counts[v]; c > 0; c--, at++)
                {
                    BoneWeight1 w = weights[at];
                    if (w.boneIndex < 0 || w.boneIndex >= skin.Length || w.weight <= 0f || bones[w.boneIndex] == null) continue;
                    // Field by field: the indexer of Matrix4x4 costs more than the sum itself.
                    ref Matrix4x4 b = ref skin[w.boneIndex];
                    float share = w.weight;
                    m.m00 += b.m00 * share; m.m10 += b.m10 * share; m.m20 += b.m20 * share; m.m30 += b.m30 * share;
                    m.m01 += b.m01 * share; m.m11 += b.m11 * share; m.m21 += b.m21 * share; m.m31 += b.m31 * share;
                    m.m02 += b.m02 * share; m.m12 += b.m12 * share; m.m22 += b.m22 * share; m.m32 += b.m32 * share;
                    m.m03 += b.m03 * share; m.m13 += b.m13 * share; m.m23 += b.m23 * share; m.m33 += b.m33 * share;
                    total += w.weight;
                    if ((kind[w.boneIndex] & 1) != 0) s.torso[v] += w.weight;
                    if ((kind[w.boneIndex] & 2) != 0) s.leftWeight[v] += w.weight;
                    if ((kind[w.boneIndex] & 4) != 0) s.rightWeight[v] += w.weight;
                }
                if (total <= 1e-6f) { s.matrix[v] = Matrix4x4.zero; continue; }
                if (Mathf.Abs(total - 1f) > 1e-5f)
                {
                    float k = 1f / total;
                    m.m00 *= k; m.m10 *= k; m.m20 *= k; m.m30 *= k;
                    m.m01 *= k; m.m11 *= k; m.m21 *= k; m.m31 *= k;
                    m.m02 *= k; m.m12 *= k; m.m22 *= k; m.m32 *= k;
                    m.m03 *= k; m.m13 *= k; m.m23 *= k; m.m33 *= k;
                    s.torso[v] *= k; s.leftWeight[v] *= k; s.rightWeight[v] *= k;
                }
                s.matrix[v] = m;
            }
            s.world = ShapedVertices(r, mesh, s);
            for (int v = 0; v < n; v++)
                if (s.Placed(v)) s.world[v] = s.matrix[v].MultiplyPoint3x4(s.world[v]);
            return s;
        }

        /// <summary>False for a vertex without any bone that is still there: nobody knows where it is.</summary>
        internal bool Placed(int v) { return matrix[v] != Matrix4x4.zero; }

        /// <summary>Unity takes no weights at all when a single vertex hangs on nothing, as loose ones may. Those get the first bone.</summary>
        internal static void Write(Mesh mesh, byte[] counts, List<BoneWeight1> weights)
        {
            if (Array.IndexOf(counts, (byte)0) >= 0)
            {
                var all = new List<BoneWeight1>(weights.Count + counts.Length);
                counts = (byte[])counts.Clone();
                for (int v = 0, at = 0; v < counts.Length; v++)
                {
                    if (counts[v] == 0) { all.Add(new BoneWeight1 { boneIndex = 0, weight = 1f }); counts[v] = 1; continue; }
                    for (int c = counts[v]; c > 0; c--) all.Add(weights[at++]);
                }
                weights = all;
            }
            var array = new NativeArray<BoneWeight1>(weights.ToArray(), Allocator.Temp);
            var perVertex = new NativeArray<byte>(counts, Allocator.Temp);
            try { mesh.SetBoneWeights(perVertex, array); }
            finally { perVertex.Dispose(); array.Dispose(); }
        }

        // Mesh vertices with the renderer's current shape keys applied (a body slider set in the scene moves the skin).
        // Keys that crumple the chest away under clothes are left out: they hide the skin, they do not give it its size,
        // and an outfit menu may take them back in game.
        static Vector3[] ShapedVertices(SkinnedMeshRenderer r, Mesh mesh, SoftSkin skin)
        {
            Vector3[] p = mesh.vertices;
            Vector3[] a = null, b = null, source = null;
            List<int> chest = null;
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                float w = r.GetBlendShapeWeight(i);
                if (Mathf.Abs(w) < 1e-4f) continue;
                if (a == null) { a = new Vector3[p.Length]; b = new Vector3[p.Length]; source = mesh.vertices; chest = ChestTriangles(mesh, skin); }
                int frames = mesh.GetBlendShapeFrameCount(i), hi = 0;
                while (hi < frames - 1 && mesh.GetBlendShapeFrameWeight(i, hi) < w) hi++;
                float wh = mesh.GetBlendShapeFrameWeight(i, hi);
                mesh.GetBlendShapeFrameVertices(i, hi, b, null, null);
                if (hi == 0)
                {
                    if (Mathf.Abs(wh) < 1e-6f) continue;
                    float k = w / wh;
                    for (int v = 0; v < p.Length; v++) b[v] *= k;
                }
                else
                {
                    float wl = mesh.GetBlendShapeFrameWeight(i, hi - 1);
                    float k = Mathf.Abs(wh - wl) < 1e-6f ? 1f : (w - wl) / (wh - wl);
                    mesh.GetBlendShapeFrameVertices(i, hi - 1, a, null, null);
                    for (int v = 0; v < p.Length; v++) b[v] = Vector3.LerpUnclamped(a[v], b[v], k);
                }
                if (Crumples(source, b, chest, 1e-3f * mesh.bounds.size.magnitude)) continue;
                for (int v = 0; v < p.Length; v++) p[v] += b[v];
            }
            return p;
        }

        static List<int> ChestTriangles(Mesh mesh, SoftSkin skin)
        {
            var list = new List<int>();
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                if (mesh.GetTopology(i) != MeshTopology.Triangles) continue;
                int[] t = mesh.GetTriangles(i);
                for (int k = 0; k < t.Length; k += 3)
                {
                    bool on = true;
                    for (int c = 0; c < 3; c++) on &= skin.leftWeight[t[k + c]] + skin.rightWeight[t[k + c]] >= 0.05f;
                    if (on) { list.Add(t[k]); list.Add(t[k + 1]); list.Add(t[k + 2]); }
                }
            }
            return list;
        }

        /// <summary>
        /// True when the part of the chest that a shape moves loses nearly all of its area. Flattening a breast
        /// completely still keeps about half of it.
        /// </summary>
        internal static bool Crumples(Vector3[] source, Vector3[] delta, List<int> triangles, float moved)
        {
            const float left = 0.2f;
            float limit = moved * moved;
            double before = 0, after = 0;
            for (int k = 0; k < triangles.Count; k += 3)
            {
                int i = triangles[k], j = triangles[k + 1], l = triangles[k + 2];
                if (delta[i].sqrMagnitude < limit || delta[j].sqrMagnitude < limit || delta[l].sqrMagnitude < limit) continue;
                Vector3 e = source[j] - source[i], f = source[l] - source[i];
                before += Vector3.Cross(e, f).magnitude;
                after += Vector3.Cross(e + delta[j] - delta[i], f + delta[l] - delta[i]).magnitude;
            }
            return before > 0 && after < left * before;
        }
    }

    internal static class SoftShapeBuilder
    {
        const float MinimumMove = 2e-5f;    // metres; smaller shapes are not worth a slot

        // Vertices that mostly follow an arm or the head keep their place. Full strength from half torso weight on.
        internal static float Follow(float torso)
        {
            float t = Mathf.Clamp01(torso * 2f);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Returns a copy of the mesh with the soft shapes added, or null when none of them reaches this renderer.
        /// With a range the keys reach that far; at the field's own amounts they still look exactly like a build without one.
        /// </summary>
        public static Mesh Build(SkinnedMeshRenderer r, SoftSkin skin, SoftFrame frame, SoftField field, IReadOnlyList<SoftShape> shapes, List<SoftShape> added,
            SoftAmounts? range = null)
        {
            added.Clear();
            Mesh source = r.sharedMesh;
            int n = source.vertexCount;
            var hit = new List<int>();
            var local = new Vector3[n];
            for (int v = 0; v < n; v++)
            {
                if (skin.torso[v] <= 0f) continue;
                local[v] = frame.ToLocal(skin.world[v]);
                if (field.Touches(local[v])) hit.Add(v);
            }
            if (hit.Count == 0) return null;

            Vector3[] normals = source.normals;
            Vector4[] tangents = source.tangents;
            bool hasN = normals.Length == n, hasT = tangents.Length == n;
            // World vector -> mesh vector: positions and tangents use M^-1, normals M^T.
            var spaces = new Space[hit.Count];
            Quaternion turned = frame.rotation, back = Quaternion.Inverse(turned);
            for (int i = 0; i < spaces.Length; i++)
            {
                Matrix4x4 m = Linear(skin.matrix[hit[i]]), inverse = m.inverse;
                spaces[i] = new Space { inverse = inverse, transposed = m.transpose, inverseTransposed = inverse.transpose };
            }
            var moved = new float[hit.Count];       // squared

            Mesh result = null;
            var dv = new Vector3[n];
            var dn = new Vector3[n];
            var dt = new Vector3[n];
            foreach (SoftShape shape in shapes)
            {
                float largest = 0f, amount = field.Amount(shape), gain = 1f;
                if (range != null)
                {
                    float most = range.Value[shape];
                    amount = Mathf.Max(amount, 0.25f * most);
                    gain = most / amount;
                }
                Parallel.For(0, spaces.Length, i =>
                {
                    int v = hit[i];
                    float w = Follow(skin.torso[v]);
                    Vector3 d = field.Unit(shape, local[v]) * (amount * w);
                    moved[i] = d.sqrMagnitude;
                    dv[v] = spaces[i].inverse.MultiplyVector(turned * d) * gain;
                    if (!hasN && !hasT) return;
                    field.UnitJacobian(shape, local[v], out Vector3 jx, out Vector3 jy, out Vector3 jz);
                    jx *= amount * w; jy *= amount * w; jz *= amount * w;
                    if (hasN) dn[v] = NormalDelta(normals[v], spaces[i], turned, back, jx, jy, jz) * gain;
                    if (hasT) dt[v] = TangentDelta(tangents[v], skin.matrix[v], spaces[i], turned, back, jx, jy, jz) * gain;
                });
                foreach (float m in moved) largest = Mathf.Max(largest, m);
                if (largest < MinimumMove * MinimumMove) continue;
                if (result == null)
                {
                    result = Object.Instantiate(source);
                    result.name = source.name + "_MCR_Soft";
                }
                string name = SoftField.Name(shape);
                if (result.GetBlendShapeIndex(name) >= 0) continue;
                result.AddBlendShapeFrame(name, 100f, dv, hasN ? dn : null, hasT ? dt : null);
                added.Add(shape);
            }
            return result;
        }

        // Directions between the mesh and the world at one vertex.
        struct Space
        {
            public Matrix4x4 inverse, transposed, inverseTransposed;
        }

        static Matrix4x4 Linear(Matrix4x4 m)
        {
            m.m03 = m.m13 = m.m23 = 0f;
            m.m30 = m.m31 = m.m32 = 0f;
            m.m33 = 1f;
            return m;
        }

        static Vector3 NormalDelta(Vector3 normal, in Space space, Quaternion frame, Quaternion toFrame, Vector3 jx, Vector3 jy, Vector3 jz)
        {
            Vector3 nw = toFrame * space.inverseTransposed.MultiplyVector(normal);
            // Cofactors of I + J give the direction of its inverse transpose without a division.
            Vector3 a = new Vector3(1f + jx.x, jx.y, jx.z), b = new Vector3(jy.x, 1f + jy.y, jy.z), c = new Vector3(jz.x, jz.y, 1f + jz.z);
            Vector3 bent = Vector3.Cross(b, c) * nw.x + Vector3.Cross(c, a) * nw.y + Vector3.Cross(a, b) * nw.z;
            Vector3 back = space.transposed.MultiplyVector(frame * bent);
            float len = back.magnitude;
            return len > 1e-12f ? back / len * normal.magnitude - normal : Vector3.zero;
        }

        static Vector3 TangentDelta(Vector4 tangent, Matrix4x4 m, in Space space, Quaternion frame, Quaternion toFrame, Vector3 jx, Vector3 jy, Vector3 jz)
        {
            var t = new Vector3(tangent.x, tangent.y, tangent.z);
            Vector3 tw = toFrame * m.MultiplyVector(t);
            Vector3 back = space.inverse.MultiplyVector(frame * (tw + jx * tw.x + jy * tw.y + jz * tw.z));
            float len = back.magnitude;
            return len > 1e-12f ? back / len * t.magnitude - t : Vector3.zero;
        }
    }
}
