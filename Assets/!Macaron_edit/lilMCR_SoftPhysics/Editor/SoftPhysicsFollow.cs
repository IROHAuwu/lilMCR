#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// Clothes that lie on the skin have weights of their own. Where they take a little less of the breast's movement along than
    /// the skin under them, the skin comes out as soon as the breast moves further than the gap between the two, which is often
    /// below a millimetre. This brings them closer to the share of the skin below, on the build copy, until a large movement no
    /// longer uses up the gap. Cloth that has the room keeps its own, and so does cloth over skin that is put away, which cannot
    /// come out. The weights are chosen so that whole triangles follow the skin, not only their corners: a strap may have few of
    /// them. Straps, rings and buckles keep their shape. Nothing moves at rest, and the game has nothing more to calculate.
    /// </summary>
    internal sealed class SoftFollow
    {
        const int MaxInfluences = 4;        // VRChat skins with four bones per vertex
        // Shares of the breast's size.
        const float Moves = 3f;             // the largest movement that the gap has to be enough for
        const float Near = 0.45f, Far = 0.65f;      // between these it goes back to its own weights
        const float Mixes = 2.5f;           // skin counts up to this many times the distance of the nearest
        const float Inner = 1.9f, Outer = 2.3f;     // the change fades out around the breast
        const float Spans = 0.02f, Bridge = 0.12f;  // cloth this far from the skin spans the valley, the further the more ...
        const float Apart = 0.5f;           // ... and leaves this much of what it takes from both sides at once to the chest
        const float Wider = 2f, Slack = 0.05f;      // how much more than before cloth in the valley may be pulled apart
        const float Small = 0.6f, Large = 1f;       // a stiff piece up to this size stays stiff: buttons, buckles, rings
        const float Stiffest = 0.2f, Softest = 0.35f;       // it is one when its own weights differ less than this
        const float Least = 0.004f;         // a smaller change of the weights is not worth it
        const float Fine = 0.08f;           // distance of the places on the clothes that are compared with the skin
        const float Hidden = 0.1f;          // skin that a shape key has moved further than this is put away
        const int Rounds = 24;

        readonly SoftPlan plan;
        readonly float size, widest, cell;  // widest: radius of the largest triangle
        readonly Vector3[] marks;
        readonly Vector3[] points;          // the skin, world space
        readonly List<Transform> bones = new List<Transform>();     // of the breasts, as far as the skin uses them
        readonly bool[] onLeft;             // for every one of them
        readonly HashSet<Transform> used = new HashSet<Transform>();
        readonly float[] shares;            // for every vertex of the skin, one number per bone
        readonly Triangle[] triangles;
        // The triangles by the cell their middle lies in. All of them lie near the breasts, so the box of cells is small.
        readonly Vector3Int low, cells;
        readonly int[] starts, sorted;      // of each cell: where its triangles begin in sorted

        struct Triangle
        {
            public int a, b, c;
            public Vector3 middle;
            public float radius, area;
            public bool hidden;             // under the clothes that are worn now
        }

        // A place on the clothes: corners and their shares, and how much of the cloth it stands for.
        struct Sample
        {
            public int a, b, c;
            public Vector3 corners;
            public float area;
        }

        struct Near3
        {
            public int triangle;
            public float square;
            public Vector3 corners;         // shares of the three corners in the closest point
        }

        SoftFollow(SoftPlan plan, SoftSkin skin)
        {
            this.plan = plan;
            size = Mathf.Min(plan.left.Size, plan.right.Size);
            marks = new[] { plan.frame.ToWorld(plan.left.Mark), plan.frame.ToWorld(plan.right.Mark) };
            points = skin.world;

            Mesh mesh = plan.body.sharedMesh;
            Transform[] all = plan.body.bones;
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            var own = new int[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                own[i] = -1;
                if (all[i] == null || !all[i].IsChildOf(plan.left.top) && !all[i].IsChildOf(plan.right.top)) continue;
                own[i] = bones.IndexOf(all[i]);
                if (own[i] >= 0) continue;
                own[i] = bones.Count;
                bones.Add(all[i]);
            }
            onLeft = new bool[bones.Count];
            for (int i = 0; i < onLeft.Length; i++) onLeft[i] = bones[i].IsChildOf(plan.left.top);
            shares = new float[points.Length * bones.Count];
            var torso = new bool[points.Length];
            for (int v = 0, at = 0; v < counts.Length; v++)
            {
                float total = 0f;
                int first = at;
                bool Holds(BoneWeight1 w) { return w.weight > 0f && w.boneIndex < all.Length && all[w.boneIndex] != null; }
                for (int c = counts[v]; c > 0; c--, at++)
                    if (Holds(weights[at])) total += weights[at].weight;
                for (int i = first; i < at; i++)
                {
                    BoneWeight1 w = weights[i];
                    if (!Holds(w)) continue;
                    used.Add(all[w.boneIndex]);
                    if (own[w.boneIndex] >= 0) shares[v * bones.Count + own[w.boneIndex]] += w.weight / total;
                }
                torso[v] = skin.torso[v] >= 0.5f;       // an arm that hangs beside the breast is not what the clothes lie on
            }

            bool[] hidden = PutAway(plan.body, points, Hidden * size);
            var near = new List<Triangle>();
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] t = mesh.GetTriangles(sub);
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!torso[t[i]] || !torso[t[i + 1]] || !torso[t[i + 2]]) continue;
                    Vector3 a = points[t[i]], b = points[t[i + 1]], c = points[t[i + 2]], middle = (a + b + c) / 3f;
                    if (Away(middle) > Outer + 3f * Far) continue;
                    float area = Vector3.Cross(b - a, c - a).magnitude;
                    if (!(area > 0f)) continue;
                    float radius = Mathf.Max((a - middle).magnitude, Mathf.Max((b - middle).magnitude, (c - middle).magnitude));
                    widest = Mathf.Max(widest, radius);
                    near.Add(new Triangle { a = t[i], b = t[i + 1], c = t[i + 2], middle = middle, radius = radius, area = area,
                        hidden = hidden[t[i]] || hidden[t[i + 1]] || hidden[t[i + 2]] });
                }
            }
            triangles = near.ToArray();
            cell = Mathf.Max(0.15f * size, 0.5f * widest);
            if (triangles.Length == 0) return;
            Vector3 min = triangles[0].middle, max = min;
            foreach (Triangle t in triangles) { min = Vector3.Min(min, t.middle); max = Vector3.Max(max, t.middle); }
            low = Cell(min);
            cells = Cell(max) - low + Vector3Int.one;
            starts = new int[cells.x * cells.y * cells.z + 1];
            sorted = new int[triangles.Length];
            int Index(int i) { Vector3Int at = Cell(triangles[i].middle) - low; return (at.z * cells.y + at.y) * cells.x + at.x; }
            for (int i = 0; i < triangles.Length; i++) starts[Index(i) + 1]++;
            for (int i = 1; i < starts.Length; i++) starts[i] += starts[i - 1];
            var next = (int[])starts.Clone();
            for (int i = 0; i < triangles.Length; i++) sorted[next[Index(i)]++] = i;
        }

        // The plan reads the skin at its full size. An outfit may crumple it away where nobody sees it.
        static bool[] PutAway(SkinnedMeshRenderer body, Vector3[] points, float far)
        {
            var result = new bool[points.Length];
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                body.BakeMesh(mesh, true);
                Vector3[] now = mesh.vertices;
                Matrix4x4 place = body.transform.localToWorldMatrix;
                for (int v = 0; v < now.Length && v < result.Length; v++) result[v] = (place.MultiplyPoint3x4(now[v]) - points[v]).sqrMagnitude > far * far;
            }
            finally { Object.DestroyImmediate(mesh); }
            return result;
        }

        /// <summary>Null when the skin under the clothes is not known.</summary>
        public static SoftFollow Create(SoftPlan plan)
        {
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in plan.skins)
            {
                if (e.Key != plan.body) continue;
                var follow = new SoftFollow(plan, e.Value);
                return follow.bones.Count > 0 && follow.triangles.Length > 0 ? follow : null;
            }
            return null;
        }

        Vector3Int Cell(Vector3 p) { return Vector3Int.FloorToInt(p / cell); }

        // Distance to the nearer breast, in its own size.
        float Away(Vector3 p)
        {
            return Mathf.Min((p - marks[0]).magnitude / plan.left.Size, (p - marks[1]).magnitude / plan.right.Size);
        }

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// The skin below a place: what it takes along of each bone, and how far away it is. Skin further away than the nearest
        /// counts the less the closer the cloth lies, so cloth that spans the valley between the breasts or the fold below them
        /// gets something in between and does not tear where the nearest skin changes sides. Below zero: too far away.
        /// seen: how much of that skin is not put away.
        /// </summary>
        float Below(Vector3 p, List<Near3> near, float[] result, out float seen)
        {
            near.Clear();
            seen = 0f;
            // The middle of a triangle is a part of it, so the nearest one says how far there is to look.
            float best = Far * size, look = best;       // look: how far away skin still counts
            Vector3Int at = Cell(p) - low;
            // From the inside out, until everything that is left lies too far away to count.
            for (int ring = 0; (ring - 1) * cell - widest <= look; ring++)
                for (int z = Mathf.Max(at.z - ring, 0); z <= Mathf.Min(at.z + ring, cells.z - 1); z++)
                    for (int y = Mathf.Max(at.y - ring, 0); y <= Mathf.Min(at.y + ring, cells.y - 1); y++)
                    {
                        bool side = ring == 0 || Mathf.Abs(z - at.z) == ring || Mathf.Abs(y - at.y) == ring;
                        for (int x = at.x - ring; x <= at.x + ring; x += side ? 1 : 2 * ring)
                        {
                            if (x < 0 || x >= cells.x) continue;
                            int index = (z * cells.y + y) * cells.x + x;
                            for (int k = starts[index]; k < starts[index + 1]; k++)
                            {
                                int i = sorted[k];
                                ref readonly Triangle t = ref triangles[i];
                                float dx = t.middle.x - p.x, dy = t.middle.y - p.y, dz = t.middle.z - p.z;
                                float square = dx * dx + dy * dy + dz * dz, reach = look + t.radius;
                                if (square > reach * reach) continue;
                                if (square < best * best)
                                {
                                    best = Mathf.Sqrt(square);
                                    look = Mathf.Min(look, Mixes * best);
                                }
                                near.Add(new Near3 { triangle = i, square = square });
                            }
                        }
                    }
            int count = 0;
            for (int e = 0; e < near.Count; e++)
            {
                ref readonly Triangle t = ref triangles[near[e].triangle];
                float reach = look + t.radius;
                if (near[e].square > reach * reach) continue;
                Vector3 a = points[t.a], b = points[t.b], c = points[t.c];
                Vector3 corners = Closest(p, a, b, c);
                float square = (corners.x * a + corners.y * b + corners.z * c - p).sqrMagnitude;
                if (square >= look * look) continue;
                if (square < best * best)
                {
                    best = Mathf.Sqrt(square);
                    look = Mathf.Min(look, Mixes * best);
                }
                near[count++] = new Near3 { triangle = near[e].triangle, square = square, corners = corners };
            }
            near.RemoveRange(count, near.Count - count);
            if (near.Count == 0) return -1f;
            int n = bones.Count;
            Array.Clear(result, 0, n);
            float small = 2.5e-5f * size * size, sum = 0f;
            foreach (Near3 e in near)
            {
                float k = (best * best + small) / (e.square + small);
                // Falls to zero at the distance from where on nothing was looked at.
                k -= 1f / (Mixes * Mixes);
                if (k <= 0f) continue;
                ref readonly Triangle t = ref triangles[e.triangle];
                k = k * k * k * t.area;
                sum += k;
                if (!t.hidden) seen += k;
                for (int i = 0; i < n; i++)
                    result[i] += k * (e.corners.x * shares[t.a * n + i] + e.corners.y * shares[t.b * n + i] + e.corners.z * shares[t.c * n + i]);
            }
            for (int i = 0; i < n; i++) result[i] /= sum;
            seen /= sum;
            return best;
        }

        // Ericson, Real-Time Collision Detection 5.1.5.
        internal static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return new Vector3(1f, 0f, 0f);
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return new Vector3(0f, 1f, 0f);
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) { float v = d1 / (d1 - d3); return new Vector3(1f - v, v, 0f); }
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return new Vector3(0f, 0f, 1f);
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) { float w = d2 / (d2 - d6); return new Vector3(1f - w, 0f, w); }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) { float w = (d4 - d3) / (d4 - d3 + (d5 - d6)); return new Vector3(0f, 1f - w, w); }
            float all = 1f / (va + vb + vc);
            return new Vector3(va * all, vb * all, vc * all);
        }

        // Merged clothes may keep a bone of their own that sits exactly on the avatar's and moves with it.
        static Transform Same(Transform bone, HashSet<Transform> of)
        {
            for (Transform t = bone; t != null; t = t.parent)
            {
                if ((t.position - bone.position).sqrMagnitude > 1e-8f) return null;
                if (of.Contains(t)) return t;
            }
            return null;
        }

        /// <summary>Gives one piece of clothing the shares of the skin below it. Null when nothing changes.</summary>
        public Mesh Fit(SkinnedMeshRenderer r, SoftSkin skin, Mesh source, bool owned)
        {
            if (r == plan.body) return null;
            Transform[] all = r.bones;
            Matrix4x4[] bind = source.bindposes;
            var counts = source.GetBonesPerVertex();
            var weights = source.GetAllBoneWeights();
            int count = source.vertexCount, n = bones.Count, slots = Mathf.Min(all.Length, bind.Length);
            if (counts.Length != count || skin.world.Length != count) return null;

            // What each bone is: 0 and up = one of the breasts' bones, Torso = the skin hangs on it too, Other = the clothes' own.
            const int Torso = -1, Other = -2;
            var kind = new int[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i] != null ? Same(all[i], used) : null;
                kind[i] = t == null || !plan.torso.Contains(all[i]) && !bones.Contains(t) ? Other : bones.Contains(t) ? bones.IndexOf(t) : Torso;
            }
            if (!Array.Exists(kind, k => k >= 0)) return null;
            bool Holds(BoneWeight1 w) { return w.weight > 0f && w.boneIndex < slots && all[w.boneIndex] != null; }      // not a bone that is gone
            var before = new float[count * n];
            var free = new float[count];        // share that hangs on bones of the skin
            var start = new int[count];
            for (int v = 0, at = 0; v < count; v++)
            {
                start[v] = at;
                float total = 0f;
                for (int c = counts[v]; c > 0; c--, at++)
                    if (Holds(weights[at])) total += weights[at].weight;
                if (total <= 1e-6f) continue;
                for (int i = start[v]; i < at; i++)
                {
                    BoneWeight1 w = weights[i];
                    if (!Holds(w) || kind[w.boneIndex] == Other) continue;
                    free[v] += w.weight / total;
                    if (kind[w.boneIndex] >= 0) before[v * n + kind[w.boneIndex]] += w.weight / total;
                }
            }

            // A piece that takes nothing of the breasts along was made to stay where it is.
            const float Takes = 0.02f;
            bool any = false;
            for (int v = 0; v < count && !any; v++)
            {
                float sum = 0f;
                for (int i = 0; i < n; i++) sum += before[v * n + i];
                any = sum > Takes;
            }
            if (!any) return null;

            int[] same = Same(skin.world), piece = Pieces(source, same);
            var greatest = new float[count];    // by the number of the piece
            for (int v = 0; v < count; v++)
            {
                float sum = 0f;
                for (int i = 0; i < n; i++) sum += before[v * n + i];
                greatest[piece[v]] = Mathf.Max(greatest[piece[v]], sum);
            }
            float[] change = Change(Samples(source, skin, same, v => greatest[piece[v]] > Takes).ToArray(), plan.Worn(r), skin.world, same, before, free);
            Hold(source, skin.world, same, before, change);
            Stiff(skin, piece, greatest, before, change);

            var newBones = new List<Transform>(all);
            var newBind = new List<Matrix4x4>(bind);
            while (newBind.Count < newBones.Count) newBind.Add(Matrix4x4.identity);
            while (newBones.Count < newBind.Count) newBones.Add(null);
            var slot = new Dictionary<Transform, int>();
            for (int i = 0; i < slots; i++)
                if (kind[i] != Other && !slot.ContainsKey(Same(all[i], used))) slot[Same(all[i], used)] = i;
            int Slot(Transform bone, int like)
            {
                if (slot.TryGetValue(bone, out int index)) return index;
                slot[bone] = index = newBones.Count;
                newBones.Add(bone);
                newBind.Add(bone.worldToLocalMatrix * all[like].localToWorldMatrix * bind[like]);
                return index;
            }

            var outCounts = new byte[count];
            var outWeights = new List<BoneWeight1>(weights.Length + count);
            var vertex = new List<BoneWeight1>();
            int Side(BoneWeight1 w)
            {
                int bone = w.boneIndex < slots ? kind[w.boneIndex] : bones.IndexOf(newBones[w.boneIndex]);
                return bone < 0 ? 2 : onLeft[bone] ? 0 : 1;
            }
            var changed = new List<int>();
            for (int v = 0; v < count; v++)
            {
                float most = 0f, ownShare = 0f, newShare = 0f, total = 0f;
                for (int i = v * n; i < v * n + n; i++)
                {
                    most = Mathf.Max(most, Mathf.Abs(change[i]));
                    ownShare += before[i];
                    newShare += Mathf.Max(0f, before[i] + change[i]);
                }
                int end = start[v] + counts[v], like = -1;
                if (most < Least)
                {
                    for (int i = start[v]; i < end; i++) outWeights.Add(weights[i]);
                    outCounts[v] = counts[v];
                    continue;
                }
                vertex.Clear();
                for (int i = start[v]; i < end; i++)
                    if (Holds(weights[i])) total += weights[i].weight;
                // What does not hang on the breasts keeps its proportions.
                float scale = Mathf.Max(1f, newShare), rest = 1f - ownShare, left = 1f - newShare / scale, k = rest > 1e-3f ? left / rest : 0f;
                for (int i = start[v]; i < end; i++)
                {
                    BoneWeight1 w = weights[i];
                    if (!Holds(w)) continue;
                    if (like < 0 || w.weight > weights[like].weight) like = i;
                    if (kind[w.boneIndex] < 0) vertex.Add(new BoneWeight1 { boneIndex = w.boneIndex, weight = k * w.weight / total });
                }
                // All its bones are gone, so there is no telling where it belongs.
                if (like < 0)
                {
                    for (int i = start[v]; i < end; i++) outWeights.Add(weights[i]);
                    outCounts[v] = counts[v];
                    continue;
                }
                int reference = weights[like].boneIndex;
                if (rest <= 1e-3f) vertex.Add(new BoneWeight1 { boneIndex = Slot(plan.left.top.parent, reference), weight = left });
                for (int i = 0; i < n; i++)
                {
                    float w = (before[v * n + i] + change[v * n + i]) / scale;
                    if (w > 1e-4f) vertex.Add(new BoneWeight1 { boneIndex = Slot(bones[i], reference), weight = w });
                }
                vertex.Sort((x, y) => y.weight.CompareTo(x.weight));
                // One bone too many: the largest of the same breast, or of the rest, takes over the smallest. So what the place takes
                // along of each breast stays the same.
                while (vertex.Count > MaxInfluences)
                {
                    int last = vertex.Count, to;
                    do
                    {
                        int side = Side(vertex[--last]);
                        to = vertex.FindIndex(0, last, w => Side(w) == side);
                    }
                    while (to < 0);
                    vertex[to] = new BoneWeight1 { boneIndex = vertex[to].boneIndex, weight = vertex[to].weight + vertex[last].weight };
                    vertex.RemoveAt(last);
                }
                vertex.RemoveAll(w => w.weight <= 0f);
                total = 0f;
                foreach (BoneWeight1 w in vertex) total += w.weight;
                for (int i = 0; i < vertex.Count; i++) vertex[i] = new BoneWeight1 { boneIndex = vertex[i].boneIndex, weight = vertex[i].weight / total };
                outCounts[v] = (byte)vertex.Count;
                outWeights.AddRange(vertex);
                changed.Add(v);
            }
            if (changed.Count == 0) return null;

            Mesh result = owned ? source : Object.Instantiate(source);
            if (!owned) result.name = source.name + "_MCR_Soft";
            KeepPlace(result, newBones, newBind, outCounts, outWeights, changed, skin);
            result.bindposes = newBind.ToArray();
            SoftSkin.Write(result, outCounts, outWeights);
            r.bones = newBones.ToArray();
            return result;
        }

        // Vertices are split at UV borders and hard edges: the first one at the same place.
        static int[] Same(Vector3[] at)
        {
            var first = new Dictionary<Vector3, int>();
            var same = new int[at.Length];
            for (int v = 0; v < same.Length; v++)
                if (!first.TryGetValue(at[v], out same[v])) first[at[v]] = same[v] = v;
            return same;
        }

        /// <summary>
        /// Places all over the clothes near the breasts: the corners of triangles that are small enough, and places inside the
        /// others, whose corners say too little about what lies between them.
        /// </summary>
        List<Sample> Samples(Mesh mesh, SoftSkin worn, int[] same, Predicate<int> follows)
        {
            Vector3[] at = worn.world;
            var result = new List<Sample>();
            var corners = new float[at.Length];     // the area that each of them stands for
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] t = mesh.GetTriangles(sub);
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!follows(t[i])) continue;
                    Vector3 a = at[t[i]], b = at[t[i + 1]], c = at[t[i + 2]];
                    float edge = Mathf.Max((a - b).magnitude, Mathf.Max((b - c).magnitude, (c - a).magnitude));
                    if (Away((a + b + c) / 3f) > Outer + edge / size) continue;
                    if (!worn.Placed(t[i]) || !worn.Placed(t[i + 1]) || !worn.Placed(t[i + 2])) continue;
                    float area = Vector3.Cross(b - a, c - a).magnitude;
                    if (!(area > 0f)) continue;
                    if (edge <= Fine * size)
                    {
                        for (int j = i; j < i + 3; j++) corners[same[t[j]]] += area / 3f;
                        continue;
                    }
                    int parts = Mathf.Min(Mathf.CeilToInt(edge / (Fine * size)), 8);
                    for (int x = 0; x < parts; x++)
                        for (int j = 0; j < 2 * (parts - x) - 1; j++)
                        {
                            // The middles of the small triangles, every other one upside down.
                            float third = (j & 1) == 0 ? 1f / 3f : 2f / 3f, u = (x + third) / parts, v = (j / 2 + third) / parts;
                            result.Add(new Sample { a = t[i], b = t[i + 1], c = t[i + 2], corners = new Vector3(1f - u - v, u, v), area = area / (parts * parts) });
                        }
                }
            }
            for (int v = 0; v < corners.Length; v++)
                if (corners[v] > 0f) result.Add(new Sample { a = v, b = v, c = v, corners = new Vector3(1f, 0f, 0f), area = corners[v] });
            return result;
        }

        /// <summary>
        /// How the shares of the clothes have to change so that every place on them moves as the skin below it, as well as their
        /// triangles can. Each round hands what is still missing in a place on to its corners.
        /// </summary>
        float[] Change(Sample[] samples, bool worn, Vector3[] at, int[] same, float[] before, float[] free)
        {
            int n = bones.Count;
            var change = new float[before.Length];
            var wanted = new float[samples.Length * n];
            using (var lists = new ThreadLocal<(List<Near3> near, float[] skin)>(() => (new List<Near3>(), new float[n])))
                Parallel.For(0, samples.Length, k =>
                {
                    ref readonly Sample s = ref samples[k];
                    float hold = s.corners.x * free[s.a] + s.corners.y * free[s.b] + s.corners.z * free[s.c];
                    if (hold <= 0f) return;
                    Vector3 p = s.corners.x * at[s.a] + s.corners.y * at[s.b] + s.corners.z * at[s.c];
                    hold *= 1f - Smooth((Away(p) - Inner) / (Outer - Inner));
                    if (hold <= 0f) return;
                    (List<Near3> near, float[] skin) = lists.Value;
                    float gap = Below(p, near, skin, out float seen);
                    if (gap < 0f) return;
                    hold *= 1f - Smooth((gap / size - Near) / (Far - Near));
                    if (worn) hold *= seen;     // what is worn now has put it away
                    // Halfway between two breasts that move apart or past each other lies inside of both. The chest stays in front.
                    float l = 0f, r = 0f;
                    for (int i = 0; i < n; i++)
                        if (onLeft[i]) l += skin[i];
                        else r += skin[i];
                    float both = Apart * Mathf.Min(l, r) * Smooth((gap / size - Spans) / (Bridge - Spans));
                    if (both > 0f)
                        for (int i = 0; i < n; i++) skin[i] *= 1f - both / (onLeft[i] ? l : r);
                    // How differently the two move: what they take from each bone, and the chest as the last one.
                    float sum = 0f, differs = 0f;
                    for (int i = 0; i < n; i++)
                    {
                        float d = skin[i] - s.corners.x * before[s.a * n + i] - s.corners.y * before[s.b * n + i] - s.corners.z * before[s.c * n + i];
                        wanted[k * n + i] = d;
                        sum += d;
                        differs += Mathf.Abs(d);
                    }
                    differs = 0.5f * (differs + Mathf.Abs(sum));
                    float allowed = gap / (Moves * size);
                    hold *= differs > allowed ? 1f - allowed / differs : 0f;
                    for (int i = 0; i < n; i++) wanted[k * n + i] *= hold;
                });
            var all = new float[at.Length];
            foreach (Sample s in samples)
            {
                all[same[s.a]] += s.area * s.corners.x;
                all[same[s.b]] += s.area * s.corners.y;
                all[same[s.c]] += s.area * s.corners.z;
            }
            // The places inside of triangles come first, then the vertices. Only the first ones tie vertices together.
            int inside = samples.Length;
            while (inside > 0 && samples[inside - 1].a == samples[inside - 1].b) inside--;
            var tied = new bool[at.Length];
            var ends = new Vector3Int[inside];
            for (int k = 0; k < inside; k++)
            {
                ref readonly Sample s = ref samples[k];
                ends[k] = new Vector3Int(same[s.a], same[s.b], same[s.c]);
                tied[ends[k].x] = tied[ends[k].y] = tied[ends[k].z] = true;
            }
            var together = new List<int>();         // vertices
            for (int v = 0; v < tied.Length; v++)
                if (tied[v] && all[v] > 0f) together.Add(v);
            var corners = new List<int>();          // samples: the vertices among them
            for (int k = inside; k < samples.Length; k++)
                if (tied[same[samples[k].a]]) corners.Add(k);
            // The bones have nothing to do with each other.
            Parallel.For(0, n, i =>
            {
                bool any = false;
                var now = new float[all.Length];
                for (int k = 0; k < samples.Length; k++)
                {
                    float w = wanted[k * n + i];
                    if (w == 0f) continue;
                    if (k < inside || tied[same[samples[k].a]]) { any = true; continue; }
                    // Nothing else pulls at this one. It is there after a round or two.
                    int v = same[samples[k].a];
                    for (int round = 0; round < Rounds; round++)
                    {
                        float was = now[v], m = samples[k].area * (w - was);
                        now[v] += m / all[v];
                        if (now[v] == was) break;
                    }
                }
                var missing = any ? new float[all.Length] : null;
                for (int round = 0; any && round < Rounds; round++)
                {
                    foreach (int v in together) missing[v] = 0f;
                    for (int k = 0; k < inside; k++)
                    {
                        ref readonly Sample s = ref samples[k];
                        int a = ends[k].x, b = ends[k].y, c = ends[k].z;
                        float m = s.area * (wanted[k * n + i] - s.corners.x * now[a] - s.corners.y * now[b] - s.corners.z * now[c]);
                        missing[a] += s.corners.x * m;
                        missing[b] += s.corners.y * m;
                        missing[c] += s.corners.z * m;
                    }
                    foreach (int k in corners)
                    {
                        int v = same[samples[k].a];
                        float m = samples[k].area * (wanted[k * n + i] - now[v]);
                        missing[v] += m;
                    }
                    any = false;
                    foreach (int v in together)
                    {
                        float was = now[v];
                        now[v] += missing[v] / all[v];
                        any |= now[v] != was;
                    }
                }
                for (int v = 0; v < all.Length; v++) change[v * n + i] = now[v];
            });
            for (int v = 0; v < same.Length; v++)
                if (same[v] != v) Array.Copy(change, same[v] * n, change, v * n, n);
            return change;
        }

        /// <summary>
        /// Between the breasts the skin of both sides moves apart. A bodysuit has weights for that, while a strap that runs down
        /// there moves as one across its width, and following the skin would pull it wide. So along every edge the shares differ
        /// little more than they did. Each place gets the middle between the lowest and the highest share that the others leave
        /// it, which holds everywhere at once, however fine the mesh is.
        /// </summary>
        void Hold(Mesh mesh, Vector3[] at, int[] same, float[] before, float[] change)
        {
            int n = bones.Count;
            // What it takes of each side, before and now. How a side shares it out among its own bones is not of interest: they
            // move nearly alike, and there are more of them the higher the quality.
            float[][] was = { new float[at.Length], new float[at.Length] }, now = { new float[at.Length], new float[at.Length] };
            var changes = new bool[at.Length];
            for (int v = 0; v < at.Length; v++)
                for (int i = 0; i < n; i++)
                {
                    int side = onLeft[i] ? 0 : 1;
                    was[side][v] += before[v * n + i];
                    now[side][v] += Mathf.Max(0f, before[v * n + i] + change[v * n + i]);
                    changes[v] |= change[v * n + i] != 0f;
                }
            float Most(int side, int v) { return Mathf.Max(was[side][v], now[side][v]); }
            var seen = new HashSet<long>();
            var edges = new List<(int a, int b, float room)>();
            var touched = new HashSet<int>();
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] t = mesh.GetTriangles(sub);
                for (int i = 0; i < t.Length; i++)
                {
                    int a = same[t[i]], b = same[t[i % 3 == 2 ? i - 2 : i + 1]];
                    if (a == b || !changes[a] && !changes[b]) continue;
                    if (Mathf.Min(Mathf.Max(Most(0, a), Most(0, b)), Mathf.Max(Most(1, a), Most(1, b))) <= 0.02f) continue;
                    if (!seen.Add((long)Mathf.Min(a, b) << 32 | (uint)Mathf.Max(a, b))) continue;
                    edges.Add((a, b, Slack * (at[a] - at[b]).magnitude / size));
                    touched.Add(a);
                    touched.Add(b);
                }
            }
            if (edges.Count == 0) return;
            var room = new float[edges.Count];
            float[] low = new float[at.Length], high = new float[at.Length], parts = new float[n];
            for (int side = 0; side < 2; side++)
            {
                for (int e = 0; e < room.Length; e++) room[e] = Mathf.Max(Wider * Mathf.Abs(was[side][edges[e].a] - was[side][edges[e].b]), edges[e].room);
                foreach (int v in touched) low[v] = high[v] = now[side][v];
                // Back and forth, so that it reaches the far end in few rounds.
                bool moved = true;
                for (int round = 0; moved && round < touched.Count; round++)
                {
                    moved = false;
                    for (int k = 0; k < room.Length; k++)
                    {
                        int e = (round & 1) == 0 ? k : room.Length - 1 - k, a = edges[e].a, b = edges[e].b;
                        float most = room[e] + 1e-4f;
                        if (high[a] > high[b] + most) { high[a] = high[b] + room[e]; moved = true; }
                        else if (high[b] > high[a] + most) { high[b] = high[a] + room[e]; moved = true; }
                        if (low[a] < low[b] - most) { low[a] = low[b] - room[e]; moved = true; }
                        else if (low[b] < low[a] - most) { low[b] = low[a] - room[e]; moved = true; }
                    }
                }
                // Less of a side: less of each of its bones. More of it: as here, or as around here where it took nothing yet.
                Array.Clear(parts, 0, n);
                float all = 0f;
                foreach (int v in touched)
                    for (int i = 0; i < n; i++)
                        if (onLeft[i] == (side == 0)) { float x = Mathf.Max(0f, before[v * n + i] + change[v * n + i]); parts[i] += x; all += x; }
                if (all <= 0f) continue;
                foreach (int v in touched)
                {
                    float wanted = 0.5f * (low[v] + high[v]), has = now[side][v], less = has > wanted ? wanted / has : 1f, more = Mathf.Max(0f, wanted - has) / (has + 0.05f);
                    for (int i = 0; i < n; i++)
                    {
                        if (onLeft[i] != (side == 0)) continue;
                        float x = Mathf.Max(0f, before[v * n + i] + change[v * n + i]);
                        change[v * n + i] = less * x + more * (x + 0.05f * parts[i] / all) - before[v * n + i];
                    }
                }
            }
            for (int v = 0; v < same.Length; v++)
                if (same[v] != v) Array.Copy(change, same[v] * n, change, v * n, n);
        }

        // Everything that hangs together, by a number.
        static int[] Pieces(Mesh mesh, int[] same)
        {
            var parent = (int[])same.Clone();
            int Root(int v)
            {
                while (parent[v] != v) v = parent[v] = parent[parent[v]];
                return v;
            }
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] t = mesh.GetTriangles(sub);
                for (int i = 0; i < t.Length; i += 3)
                {
                    parent[Root(t[i + 1])] = Root(t[i]);
                    parent[Root(t[i + 2])] = Root(t[i]);
                }
            }
            for (int v = 0; v < parent.Length; v++) parent[v] = Root(v);
            return parent;
        }

        // A button, buckle or ring moves as one, so it keeps its shape.
        void Stiff(SoftSkin worn, int[] piece, float[] greatest, float[] before, float[] change)
        {
            var groups = new Dictionary<int, List<int>>();
            for (int v = 0; v < piece.Length; v++)
            {
                if (greatest[piece[v]] <= 0.02f || !worn.Placed(v)) continue;
                if (!groups.TryGetValue(piece[v], out List<int> list)) groups[piece[v]] = list = new List<int>();
                list.Add(v);
            }
            int n = bones.Count;
            foreach (List<int> list in groups.Values)
            {
                Vector3[] at = worn.world;
                Vector3 min = at[list[0]], max = min;
                foreach (int v in list) { min = Vector3.Min(min, at[v]); max = Vector3.Max(max, at[v]); }
                float differs = 0f;
                for (int side = 0; side < 2; side++)
                {
                    float low = float.MaxValue, high = float.MinValue;
                    foreach (int v in list)
                    {
                        float sum = 0f;
                        for (int i = 0; i < n; i++)
                            if (onLeft[i] == (side == 0)) sum += before[v * n + i];
                        low = Mathf.Min(low, sum);
                        high = Mathf.Max(high, sum);
                    }
                    differs = Mathf.Max(differs, high - low);
                }
                float stiff = (1f - Smooth(((max - min).magnitude / size - Small) / (Large - Small))) * (1f - Smooth((differs - Stiffest) / (Softest - Stiffest)));
                if (stiff <= 0f) continue;
                for (int i = 0; i < n; i++)
                {
                    float sum = 0f;
                    foreach (int v in list) sum += change[v * n + i];
                    foreach (int v in list) change[v * n + i] = Mathf.Lerp(change[v * n + i], sum / list.Count, stiff);
                }
            }
        }

        // Other weights only leave a vertex where it is when all its bones stand as they did when the mesh was bound. A breast whose
        // bone was made larger does not, so the vertex itself takes up the difference.
        static void KeepPlace(Mesh mesh, List<Transform> bones, List<Matrix4x4> bind, byte[] counts, List<BoneWeight1> weights, List<int> changed, SoftSkin skin)
        {
            var now = new Matrix4x4[bones.Count];
            for (int i = 0; i < now.Length; i++) now[i] = bones[i] != null ? bones[i].localToWorldMatrix * bind[i] : Matrix4x4.zero;
            Vector3[] points = mesh.vertices, normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            float close = 1e-5f * mesh.bounds.size.magnitude;
            var moved = new List<(int vertex, Matrix4x4 back, float normal, float tangent)>();
            int at = 0, next = 0;
            for (int v = 0; v < counts.Length && next < changed.Count; at += counts[v], v++)
            {
                if (changed[next] != v) continue;
                next++;
                Matrix4x4 m = Matrix4x4.zero;
                for (int i = at; i < at + counts[v]; i++)
                {
                    // Field by field: the indexer of Matrix4x4 costs more than the sum itself.
                    ref Matrix4x4 b = ref now[weights[i].boneIndex];
                    float share = weights[i].weight;
                    m.m00 += share * b.m00; m.m10 += share * b.m10; m.m20 += share * b.m20; m.m30 += share * b.m30;
                    m.m01 += share * b.m01; m.m11 += share * b.m11; m.m21 += share * b.m21; m.m31 += share * b.m31;
                    m.m02 += share * b.m02; m.m12 += share * b.m12; m.m22 += share * b.m22; m.m32 += share * b.m32;
                    m.m03 += share * b.m03; m.m13 += share * b.m13; m.m23 += share * b.m23; m.m33 += share * b.m33;
                }
                if (Mathf.Abs(m.determinant) < 1e-18f) continue;
                Matrix4x4 back = m.inverse * skin.matrix[v];
                Vector3 p = back.MultiplyPoint3x4(points[v]);
                if (!((p - points[v]).sqrMagnitude > close * close)) continue;
                points[v] = p;
                float normal = 0f, tangent = 0f;        // what the shapes below have to be scaled by as well
                if (v < normals.Length)
                {
                    Vector3 to = back.inverse.transpose.MultiplyVector(normals[v]);
                    normals[v] = to.normalized;
                    normal = to.magnitude > 1e-12f ? 1f / to.magnitude : 0f;
                }
                if (v < tangents.Length)
                {
                    Vector3 to = back.MultiplyVector(tangents[v]), t = to.normalized;
                    tangents[v] = new Vector4(t.x, t.y, t.z, tangents[v].w);
                    tangent = to.magnitude > 1e-12f ? 1f / to.magnitude : 0f;
                }
                moved.Add((v, back, normal, tangent));
            }
            if (moved.Count == 0) return;
            mesh.vertices = points;
            if (normals.Length == points.Length) mesh.normals = normals;
            if (tangents.Length == points.Length) mesh.tangents = tangents;
            KeepShapes(mesh, moved);
        }

        // The shape keys are steps in the mesh's own space, which now stands differently at these vertices.
        static void KeepShapes(Mesh mesh, List<(int vertex, Matrix4x4 back, float normal, float tangent)> moved)
        {
            var names = new HashSet<string>();
            for (int s = 0; s < mesh.blendShapeCount; s++)
                if (!names.Add(mesh.GetBlendShapeName(s))) return;      // two of one name cannot be written again
            if (names.Count == 0) return;
            Mesh from = Object.Instantiate(mesh);
            try
            {
                mesh.ClearBlendShapes();
                Vector3[] dv = new Vector3[mesh.vertexCount], dn = new Vector3[dv.Length], dt = new Vector3[dv.Length];
                for (int s = 0; s < from.blendShapeCount; s++)
                    for (int f = 0; f < from.GetBlendShapeFrameCount(s); f++)
                    {
                        from.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                        foreach ((int v, Matrix4x4 back, float normal, float tangent) in moved)
                        {
                            dv[v] = back.MultiplyVector(dv[v]);
                            if (dn[v] != Vector3.zero) dn[v] = normal * back.inverse.transpose.MultiplyVector(dn[v]);
                            if (dt[v] != Vector3.zero) dt[v] = tangent * back.MultiplyVector(dt[v]);
                        }
                        mesh.AddBlendShapeFrame(from.GetBlendShapeName(s), from.GetBlendShapeFrameWeight(s, f), dv, dn, dt);
                    }
            }
            finally { Object.DestroyImmediate(from); }
        }
    }
}
#endif
