using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Bakes welded tangent-space smooth normals and optional Humanoid hand classification into UV6.
    /// Encoding matches MCR_IndentDecodeUV6 in mcr_indent.hlsl:
    ///   Body / neutral : (ox, oy)         where ox, oy in [-1, 1]
    ///   Left hand      : (ox + 4.0, oy)   -> vertexHand = +1
    ///   Right hand     : (ox - 4.0, oy)   -> vertexHand = -1
    /// </summary>
    public static class SmoothNormalBaker
    {
        private const float PositionQuantizeScale = 10000f;
        private const float SmallMesh = 0.02f;
        private const float HandOffset = 4f;
        private const int GroupSteps = 64;           // more than a depth can have
        private const float ShareSteps = 64f;       // for a whole share; the shader holds the same number, times HandOffset
        private const float HandWeightThreshold = 0.5f;
        /// <summary>For a mesh that has no tangents. The shader uses the same one.</summary>
        public static readonly Vector4 NoTangent = new Vector4(1f, 0f, 0f, 1f);

        private readonly struct PosKey : IEquatable<PosKey>
        {
            public readonly int X;
            public readonly int Y;
            public readonly int Z;

            public PosKey(Vector3 v, float scale)
            {
                X = Mathf.RoundToInt(v.x * scale);
                Y = Mathf.RoundToInt(v.y * scale);
                Z = Mathf.RoundToInt(v.z * scale);
            }

            public bool Equals(PosKey other)
            {
                return X == other.X && Y == other.Y && Z == other.Z;
            }

            public override bool Equals(object obj)
            {
                return obj is PosKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = X;
                    h = (h * 397) ^ Y;
                    h = (h * 397) ^ Z;
                    return h;
                }
            }
        }

        /// <summary>What lies on top of a vertex, for the breast profile.</summary>
        public struct Cover
        {
            /// <summary>How far below the outermost layer, in steps of the shader.</summary>
            public byte steps;
            /// <summary>All of it is put away: the vertex is bare at the moment.</summary>
            public bool bare;
            /// <summary>Not 0: whether anything covers it depends on what is worn in game. See MacaronIndentSwitches.</summary>
            public byte group;
            /// <summary><see cref="normal"/> takes the place of the vertex's own smooth normal.</summary>
            public bool turned;
            /// <summary>The direction it is pressed in, encoded in the tangent space of the vertex.</summary>
            public Vector2 normal;
        }

        /// <summary>
        /// Clones <paramref name="sourceMesh"/> and writes octahedral tangent-space smooth normals
        /// (plus +4 / -4 Humanoid hand side tag in UV6.x when enabled) into channel 6.
        /// Never mutates <paramref name="sourceMesh"/>.
        /// </summary>
        /// <param name="wholeArms">Tag the arms like the hands: the avatar's own arms press the breasts, not their own sleeves.</param>
        /// <param name="covers">Breast profile only: what lies above each vertex. The steps are 4 apart in UV6.y.</param>
        /// <param name="shares">Breast profile only: how much of a breast bone's movement each vertex takes along, negative on the left.</param>
        public static Mesh BakeSmoothNormalsAndHandMask(
            Mesh sourceMesh,
            SkinnedMeshRenderer smr,
            Animator animator,
            bool includeHandMask,
            bool wholeArms = false,
            Cover[] covers = null,
            float[] shares = null)
        {
            if (sourceMesh == null) return null;

            Mesh baked = UnityEngine.Object.Instantiate(sourceMesh);
            baked.name = sourceMesh.name + "_MCR_IndentUV6";

            Vector3[] vertices = baked.vertices;
            int vertCount = vertices != null ? vertices.Length : 0;
            if (vertCount == 0) return baked;

            Vector3[] normals = baked.normals;
            if (normals == null || normals.Length != vertCount)
            {
                baked.RecalculateNormals();
                normals = baked.normals;
            }
            Vector4[] tangents = baked.tangents;
            bool hasTangents = tangents != null && tangents.Length == vertCount;

            Vector3[] smoothNormalsOS = ComputeWeldedSmoothNormals(baked, vertices, normals);
            int[] handSides = includeHandMask
                ? ComputeVertexHandSides(baked, vertCount, smr, animator, wholeArms)
                : null;

            var uv6 = new List<Vector2>(vertCount);
            for (int i = 0; i < vertCount; i++)
            {
                Vector3 nOS = normals != null && i < normals.Length ? normals[i] : Vector3.up;
                Vector4 t4 = hasTangents ? tangents[i] : NoTangent;
                Vector3 smoothOS = smoothNormalsOS[i];

                Cover cover = covers != null && i < covers.Length ? covers[i] : default;
                Vector2 oct = cover.turned ? cover.normal : EncodeToTangentOctahedral(smoothOS, nOS, t4);
                int side = handSides != null ? handSides[i] : 0;
                if (side > 0) oct.x += HandOffset;
                else if (side < 0) oct.x -= HandOffset;
                else if (shares != null && i < shares.Length)
                {
                    // One step means a hand.
                    int steps = Mathf.RoundToInt(ShareSteps * Mathf.Clamp(shares[i], -1f, 1f));
                    if (Mathf.Abs(steps) > 1) oct.x += HandOffset * steps;
                }
                oct.y += HandOffset * (GroupSteps * (cover.group > 0 ? cover.group : cover.bare ? 1 : 0) + cover.steps);
                uv6.Add(oct);
            }

            baked.SetUVs(6, uv6);
            return baked;
        }

        // Vertices closer than 0.1 mm are one. Clothes are often exported with a scale of 100 on the object, and then the whole mesh
        // is a centimeter long: there the same distance would weld a hem to the cloth beside it.
        private static float WeldScale(Vector3[] vertices)
        {
            if (vertices.Length == 0) return PositionQuantizeScale;
            Vector3 min = vertices[0], max = vertices[0];
            foreach (Vector3 v in vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
            float size = (max - min).magnitude;
            return size > 0f && size < SmallMesh ? PositionQuantizeScale / size : PositionQuantizeScale;
        }

        /// <param name="wanted">Null: all. The others get no normal, and a mesh that is only needed in one place takes less time.</param>
        public static Vector3[] ComputeWeldedSmoothNormals(Mesh mesh, Vector3[] vertices, Vector3[] fallbackNormals, bool[] wanted = null)
        {
            int vertCount = vertices.Length;
            float scale = WeldScale(vertices);
            int[] bucketOfVertex = new int[vertCount];
            var buckets = new Dictionary<PosKey, int>(vertCount);
            var sums = new Vector3[vertCount];
            var totals = new float[vertCount];

            for (int i = 0; i < vertCount; i++)
            {
                if (wanted != null && !wanted[i]) continue;
                PosKey key = new PosKey(vertices[i], scale);
                if (!buckets.TryGetValue(key, out int id))
                {
                    id = buckets.Count;
                    buckets.Add(key, id);
                }
                bucketOfVertex[i] = id;
            }
            // Their triangles count where they lie on a wanted one.
            for (int i = 0; wanted != null && i < vertCount; i++)
                if (!wanted[i]) bucketOfVertex[i] = buckets.TryGetValue(new PosKey(vertices[i], scale), out int id) ? id : -1;

            int subMeshCount = buckets.Count > 0 ? mesh.subMeshCount : 0;
            for (int sm = 0; sm < subMeshCount; sm++)
            {
                int[] tris = mesh.GetTriangles(sm);
                if (tris == null || tris.Length < 3) continue;

                // The angles take nearly all of the time and need nothing from other triangles. The sums stay in the order of the
                // triangles, or the last digit would depend on the threads.
                int count = tris.Length / 3;
                var faces = new Vector3[count];         // zero: does not count
                var angles = new Vector3[count];
                Parallel.ForEach(Partitioner.Create(0, count), range =>
                {
                    for (int t = range.Item1; t < range.Item2; t++)
                    {
                        int i0 = tris[3 * t];
                        int i1 = tris[3 * t + 1];
                        int i2 = tris[3 * t + 2];
                        if ((uint)i0 >= (uint)vertCount || (uint)i1 >= (uint)vertCount || (uint)i2 >= (uint)vertCount)
                            continue;
                        if (bucketOfVertex[i0] < 0 && bucketOfVertex[i1] < 0 && bucketOfVertex[i2] < 0) continue;

                        Vector3 p0 = vertices[i0];
                        Vector3 p1 = vertices[i1];
                        Vector3 p2 = vertices[i2];

                        Vector3 e01 = p1 - p0;
                        Vector3 e02 = p2 - p0;
                        Vector3 e12 = p2 - p1;

                        // Cross length equals 2 * triangle area, giving area * angle weighting.
                        Vector3 weightedFace = Vector3.Cross(e01, e02);
                        if (!(weightedFace.magnitude > 0f)) continue;

                        float l01Sq = e01.sqrMagnitude;
                        float l02Sq = e02.sqrMagnitude;
                        float l12Sq = e12.sqrMagnitude;
                        if (l01Sq <= 1e-20f || l02Sq <= 1e-20f || l12Sq <= 1e-20f) continue;

                        Vector3 u01 = e01 * (1f / Mathf.Sqrt(l01Sq));
                        Vector3 u02 = e02 * (1f / Mathf.Sqrt(l02Sq));
                        Vector3 u12 = e12 * (1f / Mathf.Sqrt(l12Sq));

                        faces[t] = weightedFace;
                        angles[t] = new Vector3(
                            Mathf.Max(1e-4f, Mathf.Acos(Mathf.Clamp(Vector3.Dot(u01, u02), -1f, 1f))),
                            Mathf.Max(1e-4f, Mathf.Acos(Mathf.Clamp(Vector3.Dot(-u01, u12), -1f, 1f))),
                            Mathf.Max(1e-4f, Mathf.Acos(Mathf.Clamp(Vector3.Dot(-u02, -u12), -1f, 1f))));
                    }
                });

                for (int t = 0; t < count; t++)
                {
                    Vector3 weightedFace = faces[t];
                    float size = weightedFace.magnitude;
                    if (!(size > 0f)) continue;

                    void Add(int bucket, float angle)
                    {
                        if (bucket < 0) return;
                        sums[bucket] += weightedFace * angle;
                        totals[bucket] += size * angle;
                    }
                    Add(bucketOfVertex[tris[3 * t]], angles[t].x);
                    Add(bucketOfVertex[tris[3 * t + 1]], angles[t].y);
                    Add(bucketOfVertex[tris[3 * t + 2]], angles[t].z);
                }
            }

            var result = new Vector3[vertCount];
            for (int i = 0; i < vertCount; i++)
            {
                if (wanted != null && !wanted[i]) continue;
                Vector3 s = sums[bucketOfVertex[i]];
                float length = s.magnitude;
                // Compared with the triangles themselves: they may be a millimeter wide in a mesh made in any unit. Vector3.normalized
                // gives zero for anything shorter than 1e-5, which is most hems and frills.
                if (length > 1e-4f * totals[bucketOfVertex[i]])
                {
                    result[i] = s / length;
                }
                else if (fallbackNormals != null && i < fallbackNormals.Length && fallbackNormals[i].sqrMagnitude > 1e-12f)
                {
                    result[i] = fallbackNormals[i].normalized;
                }
                else
                {
                    result[i] = Vector3.up;
                }
            }
            return result;
        }

        public static Vector2 EncodeToTangentOctahedral(Vector3 smoothOS, Vector3 normalOS, Vector4 tangentOS)
        {
            if (normalOS.sqrMagnitude <= 1e-12f) return Vector2.zero;
            Vector3 nOS = normalOS.normalized;

            Vector3 tRaw = new Vector3(tangentOS.x, tangentOS.y, tangentOS.z);
            tRaw -= nOS * Vector3.Dot(nOS, tRaw);
            if (tRaw.sqrMagnitude <= 1e-12f) return Vector2.zero;

            Vector3 tOS = tRaw.normalized;
            float sign = tangentOS.w >= 0f ? 1f : -1f;
            Vector3 bOS = Vector3.Cross(nOS, tOS) * sign;

            Vector3 nTS = new Vector3(
                Vector3.Dot(smoothOS, tOS),
                Vector3.Dot(smoothOS, bOS),
                Vector3.Dot(smoothOS, nOS));

            float nLenSq = nTS.sqrMagnitude;
            if (nLenSq <= 1e-20f) return Vector2.zero;
            nTS *= 1f / Mathf.Sqrt(nLenSq);

            float l1 = Mathf.Abs(nTS.x) + Mathf.Abs(nTS.y) + Mathf.Abs(nTS.z);
            if (l1 <= 1e-12f) return Vector2.zero;

            Vector2 oct = new Vector2(nTS.x / l1, nTS.y / l1);
            if (nTS.z < 0f)
            {
                float ox = (1f - Mathf.Abs(oct.y)) * (oct.x >= 0f ? 1f : -1f);
                float oy = (1f - Mathf.Abs(oct.x)) * (oct.y >= 0f ? 1f : -1f);
                oct = new Vector2(ox, oy);
            }

            return new Vector2(Mathf.Clamp(oct.x, -1f, 1f), Mathf.Clamp(oct.y, -1f, 1f));
        }

        /// <summary>1 on the left hand (or arm), -1 on the right one, 0 elsewhere. Null: the mesh has neither.</summary>
        internal static int[] ComputeVertexHandSides(Mesh mesh, int vertCount, SkinnedMeshRenderer smr, Animator animator, bool wholeArms)
        {
            if (smr == null || animator == null || !animator.isHuman) return null;

            Transform leftHand = animator.GetBoneTransform(wholeArms ? HumanBodyBones.LeftUpperArm : HumanBodyBones.LeftHand);
            Transform rightHand = animator.GetBoneTransform(wholeArms ? HumanBodyBones.RightUpperArm : HumanBodyBones.RightHand);
            if (leftHand == null && rightHand == null) return null;

            var leftBones = new HashSet<Transform>();
            var rightBones = new HashSet<Transform>();
            CollectSubtree(leftHand, leftBones);
            CollectSubtree(rightHand, rightBones);

            Transform[] smrBones = smr.bones;
            if (smrBones == null || smrBones.Length == 0) return null;

            int[] boneSide = new int[smrBones.Length];
            bool anyHandBone = false;
            for (int b = 0; b < smrBones.Length; b++)
            {
                Transform t = smrBones[b];
                if (t == null) continue;
                if (leftBones.Contains(t)) { boneSide[b] = 1; anyHandBone = true; }
                else if (rightBones.Contains(t)) { boneSide[b] = -1; anyHandBone = true; }
            }
            if (!anyHandBone) return null;

            var sides = new int[vertCount];
            NativeArray<byte> bonesPerVertex = mesh.GetBonesPerVertex();
            NativeArray<BoneWeight1> allWeights = mesh.GetAllBoneWeights();

            if (bonesPerVertex.IsCreated && bonesPerVertex.Length == vertCount && allWeights.IsCreated)
            {
                int cursor = 0;
                int totalWeights = allWeights.Length;
                for (int v = 0; v < vertCount; v++)
                {
                    int count = bonesPerVertex[v];
                    float wL = 0f;
                    float wR = 0f;
                    for (int k = 0; k < count && cursor < totalWeights; k++, cursor++)
                    {
                        BoneWeight1 bw = allWeights[cursor];
                        if ((uint)bw.boneIndex >= (uint)boneSide.Length) continue;
                        int side = boneSide[bw.boneIndex];
                        if (side > 0) wL += bw.weight;
                        else if (side < 0) wR += bw.weight;
                    }
                    sides[v] = ClassifyHandWeight(wL, wR);
                }
                return sides;
            }

            BoneWeight[] fallbackWeights = mesh.boneWeights;
            if (fallbackWeights != null && fallbackWeights.Length == vertCount)
            {
                for (int v = 0; v < vertCount; v++)
                {
                    BoneWeight bw = fallbackWeights[v];
                    float wL = 0f;
                    float wR = 0f;
                    AccumulateBoneWeight(bw.boneIndex0, bw.weight0, boneSide, ref wL, ref wR);
                    AccumulateBoneWeight(bw.boneIndex1, bw.weight1, boneSide, ref wL, ref wR);
                    AccumulateBoneWeight(bw.boneIndex2, bw.weight2, boneSide, ref wL, ref wR);
                    AccumulateBoneWeight(bw.boneIndex3, bw.weight3, boneSide, ref wL, ref wR);
                    sides[v] = ClassifyHandWeight(wL, wR);
                }
            }

            return sides;
        }

        private static void CollectSubtree(Transform root, HashSet<Transform> target)
        {
            if (root == null) return;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != null) target.Add(t);
            }
        }

        private static void AccumulateBoneWeight(int boneIndex, float weight, int[] boneSide, ref float wL, ref float wR)
        {
            if (weight <= 0f || (uint)boneIndex >= (uint)boneSide.Length) return;
            int side = boneSide[boneIndex];
            if (side > 0) wL += weight;
            else if (side < 0) wR += weight;
        }

        private static int ClassifyHandWeight(float wL, float wR)
        {
            if (wL >= HandWeightThreshold && wL > wR) return 1;
            if (wR >= HandWeightThreshold && wR > wL) return -1;
            return 0;
        }
    }
}
