using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace liltoon_MCR.NeckSeam
{
    internal sealed class NeckBones
    {
        public Transform[] Bones;
        public float[] Weights;
    }

    internal static class NeckWeights
    {
        internal const int MaxInfluences = 4;

        internal static List<KeyValuePair<Transform, float>>[] Read(SkinnedMeshRenderer r)
        {
            var mesh = r.sharedMesh;
            var bones = r.bones;
            NativeArray<byte> per = mesh.GetBonesPerVertex();
            NativeArray<BoneWeight1> all = mesh.GetAllBoneWeights();
            var result = new List<KeyValuePair<Transform, float>>[mesh.vertexCount];
            int k = 0;
            for (int v = 0; v < result.Length; v++)
            {
                int n = v < per.Length ? per[v] : 0;
                var list = new List<KeyValuePair<Transform, float>>(n);
                for (int j = 0; j < n; j++, k++)
                {
                    var w = all[k];
                    if (w.weight <= 0 || w.boneIndex < 0 || w.boneIndex >= bones.Length || !bones[w.boneIndex]) continue;
                    list.Add(new KeyValuePair<Transform, float>(bones[w.boneIndex], w.weight));
                }
                result[v] = list;
            }
            return result;
        }

        static void Add(Dictionary<Transform, float> into, List<KeyValuePair<Transform, float>> from, float scale)
        {
            if (scale <= 0) return;
            foreach (var p in from)
            {
                into.TryGetValue(p.Key, out float w);
                into[p.Key] = w + p.Value * scale;
            }
        }

        static NeckBones Pack(Dictionary<Transform, float> map, int keep)
        {
            var list = new List<KeyValuePair<Transform, float>>(map);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            if (list.Count > keep) list.RemoveRange(keep, list.Count - keep);
            float sum = 0;
            foreach (var p in list) sum += p.Value;
            if (sum <= 1e-8f) return null;
            var result = new NeckBones { Bones = new Transform[list.Count], Weights = new float[list.Count] };
            for (int i = 0; i < list.Count; i++) { result.Bones[i] = list[i].Key; result.Weights[i] = list[i].Value / sum; }
            return result;
        }

        internal static void Plan(NeckPart part, SkinnedMeshRenderer other, bool halfway, float smoothing)
        {
            var field = part.Field;
            var seeds = field.Seeds;
            var far = Read(other);
            var own = halfway ? Read(part.Renderer) : null;
            var maps = new Dictionary<Transform, float>[seeds.Length];
            for (int i = 0; i < seeds.Length; i++)
            {
                var sd = seeds[i];
                var map = new Dictionary<Transform, float>();
                float scale = halfway ? .5f : 1f;
                Add(map, far[sd.OtherA], (1f - sd.OtherW.x - sd.OtherW.y) * scale);
                Add(map, far[sd.OtherB], sd.OtherW.x * scale);
                Add(map, far[sd.OtherC], sd.OtherW.y * scale);
                if (halfway)
                {
                    Add(map, own[sd.OwnA], (1f - sd.OwnW.x - sd.OwnW.y) * .5f);
                    Add(map, own[sd.OwnB], sd.OwnW.x * .5f);
                    Add(map, own[sd.OwnC], sd.OwnW.y * .5f);
                }
                maps[i] = map;
            }
            var goals = new NeckBones[seeds.Length];
            var kernel = NeckPlan.Kernel(seeds, smoothing);
            for (int i = 0; i < seeds.Length; i++)
            {
                if (kernel == null) { goals[i] = Pack(maps[i], 8); continue; }
                var sum = new Dictionary<Transform, float>();
                float total = 0;
                foreach (var pair in kernel[i]) { foreach (var p in maps[pair.Key]) { sum.TryGetValue(p.Key, out float w); sum[p.Key] = w + p.Value * pair.Value; } total += pair.Value; }
                goals[i] = Pack(sum, 8);
            }
            int count = field.Positions.Length;
            part.WeightGoal = new NeckBones[count];
            part.WeightAmount = new float[count];
            part.WeightSource = other;
            int moved = 0;
            for (int v = 0; v < count; v++)
            {
                if (!field.Reached(v)) continue;
                float w = field.Amount[v];
                var goal = goals[field.Origin[v]];
                if (w <= 1e-3f || goal == null) continue;
                part.WeightGoal[v] = goal;
                part.WeightAmount[v] = w;
                moved++;
            }
            part.WeightCount = moved;
            if (moved == 0) { part.WeightGoal = null; part.WeightAmount = null; }
        }
    }
}
