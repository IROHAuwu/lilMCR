using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace liltoon_MCR.NeckSeam
{
    internal sealed class NeckMeshResult
    {
        public Mesh Mesh;
        public Transform[] Bones;
        public int Weighted, Rebased;
    }

    internal static class NeckMesh
    {
        internal static bool Changes(NeckPart p) => (p.Normals != null && p.NormalCount > 0) || (p.WeightGoal != null && p.WeightCount > 0);

        internal static NeckMeshResult Build(SkinnedMeshRenderer renderer, IList<NeckPart> parts)
        {
            var source = renderer.sharedMesh;
            if (!source.isReadable)
                throw new InvalidOperationException(NeckText.Pick("網格「" + source.name + "」未開啟 Read/Write，無法寫入。",
                    "Mesh \"" + source.name + "\" is not Read/Write enabled, so it cannot be written.",
                    "メッシュ「" + source.name + "」の Read/Write が無効なため、書き込めません。",
                    "메시 \"" + source.name + "\"의 Read/Write가 꺼져 있어 쓸 수 없습니다."));
            var copy = Object.Instantiate(source);
            copy.name = source.name + " (Neck)";
            try
            {
                int count = copy.vertexCount;
                var fallback = renderer.transform.localToWorldMatrix;
                var bones = new List<Transform>(renderer.bones);
                var binds = new List<Matrix4x4>(source.bindposes);
                byte[] per = source.GetBonesPerVertex().ToArray();
                BoneWeight1[] all = source.GetAllBoneWeights().ToArray();
                var oldSkin = new Skin(bones.ToArray(), binds.ToArray(), per, all, fallback);
                var result = new NeckMeshResult { Mesh = copy, Bones = renderer.bones };

                var changed = new Dictionary<int, List<BoneWeight1>>();
                foreach (var part in parts)
                {
                    if (part.WeightGoal == null || part.WeightGoal.Length != count) continue;
                    var index = BoneIndex(part, bones, binds);
                    if (index == null) continue;
                    for (int v = 0; v < count; v++)
                    {
                        var goal = part.WeightGoal[v];
                        if (goal == null) continue;
                        float a = part.WeightAmount[v];
                        var mix = new Dictionary<int, float>();
                        var current = changed.TryGetValue(v, out var earlier) ? earlier : oldSkin.Influences(v);
                        foreach (var w in current) { mix.TryGetValue(w.boneIndex, out float x); mix[w.boneIndex] = x + w.weight * (1f - a); }
                        for (int i = 0; i < goal.Bones.Length; i++)
                        {
                            int b = index(goal.Bones[i]);
                            if (b < 0) continue;
                            mix.TryGetValue(b, out float x);
                            mix[b] = x + goal.Weights[i] * a;
                        }
                        var list = Limit(mix);
                        if (list.Count > 0) changed[v] = list;
                    }
                }
                Skin skin = oldSkin;
                if (changed.Count > 0)
                {
                    var newPer = new byte[count];
                    var newAll = new List<BoneWeight1>(all.Length + changed.Count * 4);
                    for (int v = 0; v < count; v++)
                    {
                        var list = changed.TryGetValue(v, out var c) ? c : oldSkin.Influences(v);
                        newPer[v] = (byte)list.Count;
                        newAll.AddRange(list);
                    }
                    copy.bindposes = binds.ToArray();
                    using (var nPer = new NativeArray<byte>(newPer, Allocator.Temp))
                    using (var nAll = new NativeArray<BoneWeight1>(newAll.ToArray(), Allocator.Temp))
                        copy.SetBoneWeights(nPer, nAll);
                    result.Bones = bones.ToArray();
                    result.Weighted = changed.Count;
                    skin = new Skin(result.Bones, binds.ToArray(), newPer, newAll.ToArray(), fallback);
                    result.Rebased = Rebase(copy, source, oldSkin, skin, changed.Keys);
                }

                var normals = copy.normals;
                var tangents = copy.tangents;
                bool hasTangents = tangents.Length == count;
                bool anyNormal = false;
                foreach (var part in parts)
                {
                    if (part.Normals == null || part.NormalCount == 0 || part.Normals.Length != count || normals.Length != count) continue;
                    for (int v = 0; v < count; v++)
                    {
                        if (!part.NormalChanged[v]) continue;
                        var turn = Quaternion.FromToRotation(part.Field.Normals[v], part.Normals[v]);
                        var m = skin.Matrix(v);
                        var inverse = m.inverse;
                        var world = inverse.transpose.MultiplyVector(normals[v]).normalized;
                        var local = m.transpose.MultiplyVector(turn * world);
                        if (local.sqrMagnitude > 1e-12f) normals[v] = local.normalized;
                        if (hasTangents)
                        {
                            var t = tangents[v];
                            var tl = inverse.MultiplyVector(turn * m.MultiplyVector(new Vector3(t.x, t.y, t.z)));
                            if (tl.sqrMagnitude > 1e-12f) { tl.Normalize(); tangents[v] = new Vector4(tl.x, tl.y, tl.z, t.w); }
                        }
                        anyNormal = true;
                    }
                }
                if (anyNormal)
                {
                    copy.normals = normals;
                    if (hasTangents) copy.tangents = tangents;
                }
                return result;
            }
            catch
            {
                Object.DestroyImmediate(copy);
                throw;
            }
        }

        static Func<Transform, int> BoneIndex(NeckPart part, List<Transform> bones, List<Matrix4x4> binds)
        {
            var other = part.WeightSource;
            var otherBones = other ? other.bones : Array.Empty<Transform>();
            var otherBinds = other && other.sharedMesh ? other.sharedMesh.bindposes : Array.Empty<Matrix4x4>();
            Matrix4x4? relation = null;
            for (int pass = 0; pass < 2 && relation == null; pass++)
                for (int i = 0; i < otherBones.Length && i < otherBinds.Length && relation == null; i++)
                {
                    var t = otherBones[i];
                    if (!t || (pass == 0 && t.name.IndexOf("neck", StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    int j = bones.IndexOf(t);
                    if (j >= 0 && j < binds.Count) relation = otherBinds[i].inverse * binds[j];
                }
            return t =>
            {
                if (!t) return -1;
                int j = bones.IndexOf(t);
                if (j >= 0) return j;
                int i = Array.IndexOf(otherBones, t);
                if (relation == null || i < 0 || i >= otherBinds.Length) return -1;
                bones.Add(t);
                binds.Add(otherBinds[i] * relation.Value);
                return bones.Count - 1;
            };
        }

        static List<BoneWeight1> Limit(Dictionary<int, float> mix)
        {
            var list = new List<BoneWeight1>(mix.Count);
            foreach (var p in mix) if (p.Value > 1e-6f) list.Add(new BoneWeight1 { boneIndex = p.Key, weight = p.Value });
            list.Sort((a, b) => b.weight.CompareTo(a.weight));
            if (list.Count > NeckWeights.MaxInfluences) list.RemoveRange(NeckWeights.MaxInfluences, list.Count - NeckWeights.MaxInfluences);
            float sum = 0;
            foreach (var w in list) sum += w.weight;
            for (int i = 0; i < list.Count; i++) { var w = list[i]; w.weight /= sum; list[i] = w; }
            return list;
        }

        static int Rebase(Mesh copy, Mesh source, Skin before, Skin after, IEnumerable<int> vertices)
        {
            var fix = new Dictionary<int, (Matrix4x4 matrix, bool mirrored)>();
            int singularCount = 0;
            foreach (int v in vertices)
            {
                var mAfter = after.Matrix(v);
                float detAfter = mAfter.determinant;
                if (float.IsNaN(detAfter) || float.IsInfinity(detAfter) || Mathf.Abs(detAfter) < 1e-6f)
                {
                    singularCount++;
                    continue;
                }
                var m = mAfter.inverse * before.Matrix(v);
                float detM = m.determinant;
                if (float.IsNaN(detM) || float.IsInfinity(detM) || Mathf.Abs(detM) < 1e-6f)
                {
                    singularCount++;
                    continue;
                }
                if (!Identity(m)) fix[v] = (m, detM < 0f);
            }
            if (singularCount > 0)
                Debug.LogWarning("[lilMCR Neck Seam] Skipped rebasing " + singularCount + " vertex/vertices with singular or near-singular skinning matrices.");
            if (fix.Count == 0) return 0;
            var positions = copy.vertices;
            var normals = copy.normals;
            var tangents = copy.tangents;
            var frameTransforms = source.blendShapeCount > 0
                ? new Dictionary<int, (Matrix4x4 normalMatrix, float normalInvLen, float tangentInvLen)>(fix.Count)
                : null;
            foreach (var p in fix)
            {
                int v = p.Key;
                var m = p.Value.matrix;
                Matrix4x4 nm = m.inverse.transpose;
                float normalInvLen = 1f, tangentInvLen = 1f;
                positions[v] = m.MultiplyPoint3x4(positions[v]);
                if (normals.Length == positions.Length)
                {
                    Vector3 tn = nm.MultiplyVector(normals[v]);
                    float len = tn.magnitude;
                    if (len > 1e-6f)
                    {
                        normalInvLen = 1f / len;
                        normals[v] = tn * normalInvLen;
                    }
                }
                if (tangents.Length == positions.Length)
                {
                    var t = tangents[v];
                    var d = m.MultiplyVector(new Vector3(t.x, t.y, t.z));
                    float len = d.magnitude;
                    if (len > Vector3.kEpsilon)
                    {
                        tangentInvLen = 1f / len;
                        d /= len;
                    }
                    else d = Vector3.zero;
                    // A reflection reverses the orientation of cross(normal, tangent).
                    tangents[v] = new Vector4(d.x, d.y, d.z, p.Value.mirrored ? -t.w : t.w);
                }
                if (frameTransforms != null) frameTransforms[v] = (nm, normalInvLen, tangentInvLen);
            }
            copy.vertices = positions;
            if (normals.Length == positions.Length) copy.normals = normals;
            if (tangents.Length == positions.Length) copy.tangents = tangents;
            if (frameTransforms != null)
            {
                // The source mesh is independent of the instantiated copy. Unity copies each frame on AddBlendShapeFrame.
                var move = new Vector3[source.vertexCount];
                var turn = new Vector3[source.vertexCount];
                var slide = new Vector3[source.vertexCount];
                copy.ClearBlendShapes();
                for (int shape = 0; shape < source.blendShapeCount; shape++)
                {
                    string label = source.GetBlendShapeName(shape);
                    for (int frame = 0; frame < source.GetBlendShapeFrameCount(shape); frame++)
                    {
                        source.GetBlendShapeFrameVertices(shape, frame, move, turn, slide);
                        foreach (var p in fix)
                        {
                            move[p.Key] = p.Value.matrix.MultiplyVector(move[p.Key]);
                            // Unity adds weighted deltas to the normalized base. Use the same
                            // divisor for both terms so T' + w*dT' stays parallel to M(T + w*dT).
                            var frameTransform = frameTransforms[p.Key];
                            turn[p.Key] = frameTransform.normalMatrix.MultiplyVector(turn[p.Key]) * frameTransform.normalInvLen;
                            slide[p.Key] = p.Value.matrix.MultiplyVector(slide[p.Key]) * frameTransform.tangentInvLen;
                        }
                        copy.AddBlendShapeFrame(label, source.GetBlendShapeFrameWeight(shape, frame), move, turn, slide);
                    }
                }
            }
            copy.RecalculateBounds();
            return fix.Count;
        }

        static bool Identity(Matrix4x4 m)
        {
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    if (Mathf.Abs(m[r, c] - (r == c ? 1f : 0f)) > 1e-5f) return false;
            return true;
        }

        sealed class Skin
        {
            readonly Matrix4x4[] bones;
            readonly int[] first;
            readonly byte[] perVertex;
            readonly BoneWeight1[] weights;
            readonly Matrix4x4 fallback;

            internal Skin(Transform[] transforms, Matrix4x4[] binds, byte[] per, BoneWeight1[] all, Matrix4x4 fallback)
            {
                this.fallback = fallback;
                perVertex = per;
                weights = all;
                first = new int[per.Length];
                int sum = 0;
                for (int v = 0; v < per.Length; v++) { first[v] = sum; sum += per[v]; }
                if (transforms == null || transforms.Length == 0 || binds.Length == 0) return;
                bones = new Matrix4x4[transforms.Length];
                for (int i = 0; i < bones.Length; i++)
                    bones[i] = transforms[i] && i < binds.Length ? transforms[i].localToWorldMatrix * binds[i] : fallback;
            }

            internal List<BoneWeight1> Influences(int v)
            {
                var list = new List<BoneWeight1>(v < perVertex.Length ? perVertex[v] : 0);
                if (v >= perVertex.Length) return list;
                for (int j = 0; j < perVertex[v]; j++) list.Add(weights[first[v] + j]);
                return list;
            }

            internal Matrix4x4 Matrix(int v)
            {
                if (bones == null || v >= perVertex.Length || perVertex[v] == 0) return fallback;
                Vector4 x = Vector4.zero, y = Vector4.zero, z = Vector4.zero, t = Vector4.zero;
                float used = 0;
                int end = first[v] + perVertex[v];
                for (int i = first[v]; i < end; i++)
                {
                    var influence = weights[i];
                    if ((uint)influence.boneIndex >= (uint)bones.Length || influence.weight <= 0) continue;
                    var bone = bones[influence.boneIndex];
                    x += bone.GetColumn(0) * influence.weight;
                    y += bone.GetColumn(1) * influence.weight;
                    z += bone.GetColumn(2) * influence.weight;
                    t += bone.GetColumn(3) * influence.weight;
                    used += influence.weight;
                }
                return used > 1e-6f ? new Matrix4x4(x, y, z, t) : fallback;
            }
        }
    }
}
