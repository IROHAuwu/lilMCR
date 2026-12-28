using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace liltoon_MCR.NeckSeam
{
    internal enum NeckDirection { HeadToBody = 0, BodyToHead = 1, Halfway = 2 }

    internal sealed class NeckSettings
    {
        public Vector3 Center;
        public float Radius = .12f;
        public float Width = 1;          // relative to the neck size; 1 = the default blend
        public int MaxSize = 2048;
        public bool Color = true, Normal = true, Material = true, Weights = true, MatchShadow;
        public NeckDirection Direction;
    }

    internal sealed class NeckPart : IDisposable
    {
        public SkinnedMeshRenderer Renderer;
        public int Slot;
        public bool IsHead;
        public Material Material, Reference;
        public NeckField Field;
        public Texture2D Color, Mask;
        public bool Baked;
        public int Texels;
        public Vector3[] Normals;
        public bool[] NormalChanged;
        public int NormalCount;
        public Vector3[] Dots;
        public int[] DotVertices;
        public float[] DotAmounts;
        public List<NeckMaterialLayer> Layers = new List<NeckMaterialLayer>();
        public NeckBones[] WeightGoal;
        public float[] WeightAmount;
        public SkinnedMeshRenderer WeightSource;
        public int WeightCount;

        public void Dispose()
        {
            NeckMaterial.Dispose(Layers);
            if (Color) Object.DestroyImmediate(Color);
            if (Mask) Object.DestroyImmediate(Mask);
            Color = Mask = null;
        }
    }

    internal sealed class NeckPlan : IDisposable
    {
        internal readonly List<NeckPart> Parts = new List<NeckPart>();
        const int MaxDots = 6000;

        public void Dispose()
        {
            foreach (var p in Parts) p.Dispose();
            Parts.Clear();
        }

        internal static Material SlotMaterial(SkinnedMeshRenderer r, int slot) => NeckLive.OriginalMaterial(r, slot);

        internal static NeckPlan Build(SkinnedMeshRenderer head, int headSlot, SkinnedMeshRenderer body, int bodySlot,
            NeckSettings s, Action<string, float> progress)
        {
            var plan = new NeckPlan();
            try
            {
                bool halfway = s.Direction == NeckDirection.Halfway;
                var jobs = new List<NeckPart>();
                if (s.Direction != NeckDirection.BodyToHead)
                    jobs.Add(new NeckPart { Renderer = body, Slot = bodySlot, IsHead = false, Material = SlotMaterial(body, bodySlot),
                        Reference = SlotMaterial(head, headSlot) });
                if (s.Direction != NeckDirection.HeadToBody)
                    jobs.Add(new NeckPart { Renderer = head, Slot = headSlot, IsHead = true, Material = SlotMaterial(head, headSlot),
                        Reference = halfway ? null : SlotMaterial(body, bodySlot) });
                for (int k = 0; k < jobs.Count; k++)
                {
                    var part = jobs[k];
                    plan.Parts.Add(part);
                    var other = part.IsHead ? body : head;
                    int otherSlot = part.IsHead ? bodySlot : headSlot;
                    var otherMaterial = SlotMaterial(other, otherSlot);
                    float step = 1f / jobs.Count;
                    progress?.Invoke(NeckText.Pick("計算接觸與表面擴散", "Finding contact and spreading over the surface", "接触と表面の広がりを計算中", "접촉과 표면 확산 계산 중"), step * (k + .1f));
                    var field = NeckGeometry.Measure(part.Renderer, part.Slot, other, otherSlot, s.Center, s.Radius, s.Width);
                    part.Field = field;
                    var seeds = field.Seeds;
                    float smoothing = field.Decay * .5f;
                    // Texture padding follows the texture size (about 1/256 of the long side).
                    int padding = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(NeckTexture.OutputSize(part.Material, s.MaxSize).x, NeckTexture.OutputSize(part.Material, s.MaxSize).y) / 256f), 2, 16);

                    if (s.Color || s.Material)
                    {
                        progress?.Invoke(NeckText.Pick("讀取接縫顏色", "Reading seam colors", "境界の色を読み取り中", "경계 색상 읽는 중"), step * (k + .35f));
                        var ownLook = new NeckLook(part.Material, s.MaxSize);
                        var size = NeckTexture.OutputSize(part.Material, s.MaxSize);
                        var cov = NeckTexture.Cover(field, ownLook, size, padding);
                        part.Texels = cov.Hits.Count;
                        if (s.Color)
                        {
                            // What spreads is a per-channel gain (in log space) that makes this side match the
                            // other side exactly on the seam; meeting halfway takes half of it on each side.
                            var otherLook = new NeckLook(otherMaterial, s.MaxSize);
                            var gains = new Vector4[seeds.Length];
                            float share = halfway ? .5f : 1f;
                            for (int i = 0; i < seeds.Length; i++)
                                gains[i] = Gain(ownLook.At(seeds[i].OwnUV), otherLook.At(seeds[i].OtherUV), share);
                            gains = Smooth(seeds, gains, smoothing);
                            progress?.Invoke(NeckText.Pick("合成貼圖", "Blending texture", "テクスチャを合成中", "텍스처 혼합 중"), step * (k + .55f));
                            var result = NeckTexture.Bake(cov, field.Spread(gains), part.Material, ownLook);
                            part.Color = result.Color;
                            part.Mask = result.Mask;
                            part.Baked = result.Baked;
                        }
                        if (s.Material)
                        {
                            progress?.Invoke(NeckText.Pick("銜接材質設定", "Blending material settings", "マテリアル設定をなじませ中", "머티리얼 설정 혼합 중"), step * (k + .7f));
                            part.Layers = NeckMaterial.Build(cov, part.Material, otherMaterial, halfway, smoothing, s.MaxSize);
                        }
                    }

                    if (s.Normal) Turn(part, halfway, smoothing);
                    if (s.Weights)
                    {
                        progress?.Invoke(NeckText.Pick("對齊骨骼權重", "Matching bone weights", "ボーンウェイトを合わせ中", "본 웨이트 맞추는 중"), step * (k + .9f));
                        NeckWeights.Plan(part, other, halfway, smoothing);
                    }
                    Dots(part);
                }
                bool any = false;
                foreach (var p in plan.Parts) any |= p.NormalCount > 0 || p.WeightCount > 0 || NeckOutput.ChangesMaterialPublic(p, s.MatchShadow);
                if (!any)
                    throw new InvalidOperationException(NeckText.Pick("沒有任何地方需要變更：頭與身體在接縫上已經一致，或沒有開啟任何項目。",
                        "Nothing would change: head and body already match at the seam, or nothing is turned on.",
                        "変更される箇所がありません。頭と体が境界ですでに一致しているか、項目がオンになっていません。",
                        "변경될 부분이 없습니다. 머리와 바디가 경계에서 이미 같거나 켜진 항목이 없습니다."));
                return plan;
            }
            catch
            {
                plan.Dispose();
                throw;
            }
        }

        const float GainLimit = 2.3f;

        static Vector4 Gain(Color own, Color other, float share)
        {
            const float e = .02f;
            float G(float o, float t) => Mathf.Clamp(share * Mathf.Log((Mathf.Max(t, 0f) + e) / (Mathf.Max(o, 0f) + e)), -GainLimit, GainLimit);
            return new Vector4(G(own.r, other.r), G(own.g, other.g), G(own.b, other.b), 0f);
        }

        // Shading: the rotation that turns this side's seam normal into the other side's (axis times angle)
        // spreads over the surface and turns every normal by its share, so the normal detail of the surface
        // stays. Seam points whose normals disagree far more than the rest (a fold, a stray contact) are left
        // out and filled in from their neighbours.
        static void Turn(NeckPart part, bool halfway, float smoothing)
        {
            var f = part.Field;
            var seeds = f.Seeds;
            var turns = new Vector4[seeds.Length];
            var angles = new float[seeds.Length];
            for (int i = 0; i < seeds.Length; i++)
            {
                Vector3 own = seeds[i].OwnNormal, want = seeds[i].OtherNormal;
                if (own.sqrMagnitude < .5f || want.sqrMagnitude < .5f) { angles[i] = -1; continue; }
                var q = Quaternion.FromToRotation(own, want);
                q.ToAngleAxis(out float angle, out Vector3 axis);
                if (angle > 180f) angle -= 360f;
                if (halfway) angle *= .5f;
                angles[i] = Mathf.Abs(angle);
                turns[i] = axis.sqrMagnitude > .5f ? (Vector4)(axis.normalized * (angle * Mathf.Deg2Rad)) : Vector4.zero;
            }
            var sorted = new List<float>();
            foreach (var a in angles) if (a >= 0) sorted.Add(a);
            if (sorted.Count == 0) return;
            sorted.Sort();
            float cut = Mathf.Max(30f, sorted[sorted.Count / 2] * 3f);
            var use = new bool[seeds.Length];
            for (int i = 0; i < seeds.Length; i++) use[i] = angles[i] >= 0 && angles[i] <= cut;
            turns = Smooth(seeds, turns, Mathf.Max(smoothing, 1e-4f), use);
            var spread = f.Spread(turns);
            int count = f.Positions.Length;
            var normals = (Vector3[])f.Normals.Clone();
            var changed = new bool[count];
            int moved = 0;
            for (int v = 0; v < count; v++)
            {
                Vector3 r = spread[v];
                float angle = r.magnitude;
                if (angle * Mathf.Rad2Deg < .05f || f.Normals[v].sqrMagnitude < .5f) continue;
                normals[v] = (Quaternion.AngleAxis(angle * Mathf.Rad2Deg, r / angle) * f.Normals[v]).normalized;
                changed[v] = true;
                moved++;
            }
            if (moved > 0) { part.Normals = normals; part.NormalChanged = changed; part.NormalCount = moved; }
        }

        static void Dots(NeckPart part)
        {
            var f = part.Field;
            var seen = new HashSet<int>();
            var points = new List<Vector3>();
            var vertices = new List<int>();
            var amounts = new List<float>();
            for (int v = 0; v < f.Positions.Length && points.Count < MaxDots; v++)
            {
                float w = f.Amount[v];
                if (w <= .01f || !seen.Add(f.Spot[v])) continue;
                points.Add(f.Positions[v]);
                vertices.Add(v);
                amounts.Add(w);
            }
            part.Dots = points.ToArray();
            part.DotVertices = vertices.ToArray();
            part.DotAmounts = amounts.ToArray();
        }

        static readonly Vector3Int[] Cells = MakeCells();
        static Vector3Int[] MakeCells()
        {
            var list = new List<Vector3Int>(27);
            for (int i = 0; i < 27; i++) list.Add(new Vector3Int(i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1));
            return list.ToArray();
        }

        static long Pack(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

        internal static List<KeyValuePair<int, float>>[] Kernel(NeckSeed[] seeds, float radius)
        {
            if (radius <= 1e-6f || seeds.Length < 2) return null;
            float inv = 1f / radius, r2 = radius * radius;
            var bucket = new Dictionary<long, List<int>>();
            var home = new Vector3Int[seeds.Length];
            for (int i = 0; i < seeds.Length; i++)
            {
                var p = seeds[i].Point * inv;
                home[i] = Vector3Int.FloorToInt(p);
                long key = Pack(home[i].x, home[i].y, home[i].z);
                if (!bucket.TryGetValue(key, out var members)) bucket[key] = members = new List<int>();
                members.Add(i);
            }
            var result = new List<KeyValuePair<int, float>>[seeds.Length];
            for (int i = 0; i < seeds.Length; i++)
            {
                var found = new List<KeyValuePair<int, float>>();
                foreach (var c in Cells)
                {
                    var at = home[i] + c;
                    if (!bucket.TryGetValue(Pack(at.x, at.y, at.z), out var members)) continue;
                    foreach (int j in members)
                    {
                        float t = 1f - (seeds[j].Point - seeds[i].Point).sqrMagnitude / r2;
                        if (t > 0f) found.Add(new KeyValuePair<int, float>(j, t * t));
                    }
                }
                result[i] = found;
            }
            return result;
        }

        internal static Vector4[] Smooth(NeckSeed[] seeds, Vector4[] values, float radius, bool[] use = null)
        {
            var kernel = Kernel(seeds, radius);
            if (kernel == null) return values;
            var result = new Vector4[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                Vector4 sum = Vector4.zero;
                float weight = 0f;
                foreach (var pair in kernel[i])
                {
                    if (use != null && !use[pair.Key]) continue;
                    sum += values[pair.Key] * pair.Value; weight += pair.Value;
                }
                result[i] = weight > 0f ? sum / weight : use == null || use[i] ? values[i] : Vector4.zero;
            }
            return result;
        }
    }
}
