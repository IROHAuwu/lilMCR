#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using liltoon_MCR;
using UnityEngine;
using VRC.SDK3.Dynamics.Contact.Components;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Finds out what lies under what on the breasts. A hand presses every layer onto its own surface, so skin, underwear and
    /// clothes would end up in the same place and show through each other. The result goes into UV6, and mcr_indent.hlsl keeps
    /// the layers apart with it. Everything on the breasts also gets the direction it is pressed in from its place alone. Normals
    /// of its own would send the hem of a dress, its lining and the frills on it to different sides, and they would turn over
    /// or show what is under them. Reads the pose the avatar has now; nothing is changed.
    /// </summary>
    internal static class MacaronIndentLayers
    {
        /// <summary>One step in UV6, metres at avatar scale 1. The shader holds the same number.</summary>
        const float Step = 0.00025f;
        const float Gap = 0.003f;           // two layers never need more than this between them
        const float Most = 0.009f;
        const float Reach = 0.03f;          // about the deepest dent: layers further apart never meet.
        const float Far = 0.08f;            // clothes that span the valley or hang down are this far away at most and still cover
        const float Steep = 0.5f;           // along one piece of cloth or skin the depth below the outermost layer never changes faster
        const float Cell = 0.008f;
        const float Wide = 2f;              // of the breast's radius: the shader's falloff ends at 1.3 and moves with the breast

        struct Triangle
        {
            public Vector3 a, ab, ac, normal;       // the normal is twice the area long
            public int renderer, slot, va, vb, vc;
            public bool arm;                        // skin of an arm, a sleeve or a glove
        }

        sealed class Surface
        {
            public Renderer renderer;
            public Vector3[] points, normals;       // world, normals welded
            public Vector3[] ownNormals;            // the renderer's space
            public Vector4[] ownTangents;           // null: the mesh has none
            public Matrix4x4 place;
            public int[] slots;             // the material of a vertex
            public bool[] used;             // the vertex is drawn by a material with the breast profile, and by no other
            public bool[] wanted;           // and lies near a breast
            public bool worn;
            public int[] arms;              // not 0: the vertex goes with an arm. Null: none does
        }

        // What one thread needs to look for the layers above a place.
        sealed class Search
        {
            public int[] seen;              // the last way that looked at a triangle, which lies in several cells
            public int way;
            public readonly List<Hit> hits = new List<Hit>();
            public readonly List<int> found = new List<int>();      // clothes that are switched
        }

        struct Hit
        {
            public float far;
            public int triangle;
        }

        /// <summary>
        /// Which way is out, anywhere around the breasts: the normals of everything there, blurred over a third of a breast. It
        /// follows the shape of any chest and any clothes, and knows no difference between layers, sides, hems and folds.
        /// </summary>
        sealed class Outward
        {
            const float Share = 0.2f;           // of the radius: size of a cell
            const float Blur = 1.5f;            // cells
            const int Margin = 4;

            readonly List<Vector4> breasts;
            readonly Vector3 front, origin;
            readonly float cell;
            readonly Vector3Int size;
            Vector3[] sum;

            public Outward(List<Vector4> breasts, Vector3 front, List<Triangle> triangles)
            {
                this.breasts = breasts;
                this.front = front;
                float least = float.MaxValue;
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                foreach (Vector4 b in breasts)
                {
                    least = Mathf.Min(least, b.w);
                    min = Vector3.Min(min, (Vector3)b - b.w * Vector3.one);
                    max = Vector3.Max(max, (Vector3)b + b.w * Vector3.one);
                }
                // One breast may be far larger or further away than the other, so the number of cells has a limit.
                cell = Mathf.Max(Share * least, Mathf.Max(max.x - min.x, Mathf.Max(max.y - min.y, max.z - min.z)) / 48f);
                origin = min - Margin * cell * Vector3.one;
                size = Vector3Int.CeilToInt((max - min) / cell) + 2 * Margin * Vector3Int.one;
                sum = new Vector3[size.x * size.y * size.z];
                foreach (Triangle t in triangles) Add(t);
                Soften();
            }

            int At(int x, int y, int z) { return (z * size.y + y) * size.x + x; }

            // Out of the nearest breast, and forward, so the skin between them counts too. Only good enough to tell an outer side from a lining.
            Vector3 Away(Vector3 p)
            {
                Vector3 best = Vector3.zero;
                float least = float.MaxValue;
                foreach (Vector4 b in breasts)
                {
                    Vector3 d = (p - (Vector3)b) * (Wide / b.w);
                    if (d.sqrMagnitude >= least) continue;
                    least = d.sqrMagnitude;
                    best = d;
                }
                return (best + 0.8f * front).normalized;
            }

            void Add(Triangle t)
            {
                Vector3 area = t.normal;
                float length = area.magnitude, edge = Mathf.Max(t.ab.magnitude, Mathf.Max(t.ac.magnitude, (t.ac - t.ab).magnitude));
                int parts = Mathf.Clamp(Mathf.CeilToInt(edge / cell), 1, 16);
                Vector3 normal = area / length;
                area /= parts * parts;
                for (int i = 0; i < parts; i++)
                    for (int j = 0; j < 2 * (parts - i) - 1; j++)
                    {
                        // The middles of the small triangles, every other one upside down.
                        float third = (j & 1) == 0 ? 1f / 3f : 2f / 3f;
                        Vector3 p = t.a + ((i + third) * t.ab + (j / 2 + third) * t.ac) / parts;
                        float outside = Vector3.Dot(normal, Away(p));
                        if (outside <= 0f) continue;
                        Vector3Int c = Vector3Int.FloorToInt((p - origin) / cell);
                        if (c.x < 0 || c.y < 0 || c.z < 0 || c.x >= size.x || c.y >= size.y || c.z >= size.z) continue;
                        sum[At(c.x, c.y, c.z)] += outside * area;
                    }
            }

            void Soften()
            {
                int reach = Mathf.CeilToInt(3f * Blur);
                var bell = new float[reach + 1];
                for (int i = 0; i <= reach; i++) bell[i] = Mathf.Exp(-0.5f * i * i / (Blur * Blur));
                for (int axis = 0; axis < 3; axis++)
                {
                    var next = new Vector3[sum.Length];
                    int step = axis == 0 ? 1 : axis == 1 ? size.x : size.x * size.y, count = size[axis];
                    for (int i = 0; i < sum.Length; i++)
                    {
                        int at = i / step % count;
                        Vector3 v = bell[0] * sum[i];
                        for (int d = 1; d <= reach; d++)
                        {
                            if (at >= d) v += bell[d] * sum[i - d * step];
                            if (at + d < count) v += bell[d] * sum[i + d * step];
                        }
                        next[i] = v;
                    }
                    sum = next;
                }
            }

            /// <summary>The direction for a vertex with this normal. Towards the end of the breast's region it is the vertex's own.</summary>
            public Vector3 Of(Vector3 p, Vector3 own)
            {
                float inside = 0f;
                foreach (Vector4 b in breasts) inside = Mathf.Max(inside, Mathf.InverseLerp(1f, 0.8f, (p - (Vector3)b).magnitude / b.w));
                Vector3 g = (p - origin) / cell - 0.5f * Vector3.one;
                Vector3Int c = Vector3Int.FloorToInt(g);
                Vector3 v = Vector3.zero;
                for (int i = 0; i < 8; i++)
                {
                    int x = c.x + (i & 1), y = c.y + (i >> 1 & 1), z = c.z + (i >> 2);
                    if (x < 0 || y < 0 || z < 0 || x >= size.x || y >= size.y || z >= size.z) continue;
                    v += (1f - Mathf.Abs(g.x - x)) * (1f - Mathf.Abs(g.y - y)) * (1f - Mathf.Abs(g.z - z)) * sum[At(x, y, z)];
                }
                float length = v.magnitude;
                Vector3 all = length > 1e-12f ? v / length : Away(p), mixed = Vector3.Lerp(own, all, Mathf.SmoothStep(0f, 1f, inside));
                return mixed.sqrMagnitude > 1e-4f ? mixed.normalized : all;
            }
        }

        /// <summary>Per vertex of each renderer: what the outermost layer above it is like. Renderers with nothing above them are left out.</summary>
        internal static Dictionary<Renderer, SmoothNormalBaker.Cover[]> Measure(GameObject avatar) { return Find(avatar, false, out _); }

        /// <param name="animated">Look for clothes that are switched in game. The vertices under them get a group.</param>
        /// <param name="switches">Null when there are none.</param>
        internal static Dictionary<Renderer, SmoothNormalBaker.Cover[]> Find(GameObject avatar, bool animated, out MacaronIndentSwitches switches)
        {
            switches = null;
            var result = new Dictionary<Renderer, SmoothNormalBaker.Cover[]>();
            var breasts = new List<Vector4>();
            Vector3 front = Vector3.zero;
            foreach (VRCContactSender s in avatar.GetComponentsInChildren<VRCContactSender>(true))
                if (s.collisionTags != null && (s.collisionTags.Contains(MacaronBreastPress.TagLeft) || s.collisionTags.Contains(MacaronBreastPress.TagRight)))
                {
                    Vector3 p = s.transform.position;
                    breasts.Add(new Vector4(p.x, p.y, p.z, Wide * Mathf.Abs(s.transform.lossyScale.x)));
                    front += s.transform.forward;       // of the chest
                }
            if (breasts.Count == 0) return result;

            float scale = Mathf.Max(1e-4f, Mathf.Abs(avatar.transform.lossyScale.x));
            Animator animator = avatar.GetComponent<Animator>();
            var surfaces = new List<Surface>();
            var triangles = new List<Triangle>();
            var grid = new Dictionary<Vector3Int, List<int>>();
            foreach (Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                Surface s = Read(r, animator, breasts, surfaces.Count, scale, triangles, grid);
                if (s != null) surfaces.Add(s);
            }
            if (triangles.Count == 0) return result;
            if (animated && surfaces.Count > 1)
            {
                switches = new MacaronIndentSwitches(avatar, surfaces.ConvertAll(s => s.renderer));
                if (switches.None) switches = null;
            }
            MacaronIndentSwitches asked = switches;
            var waiting = new List<(SmoothNormalBaker.Cover[] covers, object[] keys)>();

            var outward = new Outward(breasts, front.normalized, triangles);
            // Every vertex looks for itself, so the order does not matter.
            using (var searches = new ThreadLocal<Search>(() => new Search { seen = new int[triangles.Count] }))
            for (int i = 0; i < surfaces.Count; i++)
            {
                Surface s = surfaces[i];
                var near = new List<int>();
                for (int v = 0; v < s.points.Length; v++)
                    if (s.wanted[v] && s.normals[v].sqrMagnitude >= 0.5f) near.Add(v);
                if (near.Count == 0) continue;
                var covers = new SmoothNormalBaker.Cover[s.points.Length];
                var depth = new float[s.points.Length];
                int renderer = i;
                Matrix4x4 turn = s.place.transpose;
                int[] seen = asked?.Between(i);
                var above = asked != null ? new int[s.points.Length][] : null;
                Parallel.ForEach(Partitioner.Create(0, near.Count, 256), range =>
                {
                    Search search = searches.Value;
                    int own = 0;        // the slot of the vertex
                    // The belly is not clothed by the breast over it, nor an armpit by its own folds. And what is worn does not lie
                    // under what is put away.
                    Predicate<Hit> clothes = h =>
                    {
                        Triangle t = triangles[h.triangle];
                        return t.renderer == renderer ? t.slot != own : !s.worn || surfaces[t.renderer].worn;
                    };
                    // False when one of them is always there.
                    bool Switched()
                    {
                        foreach (Hit h in search.hits)
                        {
                            Triangle t = triangles[h.triangle];
                            if (t.renderer == renderer ? t.slot != own : !MacaronIndentSwitches.Add(seen[t.renderer], search.found)) return false;
                        }
                        return true;
                    }
                    for (int k = range.Item1; k < range.Item2; k++)
                    {
                        int v = near[k];
                        Vector3 up = outward.Of(s.points[v], s.normals[v]);
                        var cover = new SmoothNormalBaker.Cover
                        {
                            turned = true,
                            normal = SmoothNormalBaker.EncodeToTangentOctahedral(turn.MultiplyVector(up), s.ownNormals[v],
                                s.ownTangents != null ? s.ownTangents[v] : SmoothNormalBaker.NoTangent),
                        };
                        // An arm that hangs beside the chest does not cover it, and will be elsewhere the next moment.
                        bool arm = s.arms != null && s.arms[v] != 0;
                        List<Hit> hits = search.hits;
                        Above(s.points[v], up, arm, Reach * scale, scale, triangles, grid, search);
                        if (hits.Count > 0) depth[v] = Mathf.Min(Below(hits, surfaces, triangles, Gap * scale), Most * scale);
                        own = s.slots[v];
                        cover.bare = !hits.Exists(clothes);
                        search.found.Clear();
                        bool switched = seen != null && Switched();
                        if (cover.bare || switched)
                        {
                            // Too far to be pressed together, so the least there is will do.
                            Above(s.points[v], up, arm, Far * scale, scale, triangles, grid, search);
                            if (cover.bare && hits.Exists(clothes))
                            {
                                cover.bare = false;
                                depth[v] = Mathf.Max(depth[v], Step * scale);
                            }
                            if (switched && Switched() && search.found.Count > 0)
                            {
                                search.found.Sort();
                                above[v] = search.found.ToArray();
                                if (cover.bare) depth[v] = Mathf.Max(depth[v], Step * scale);
                            }
                        }
                        covers[v] = cover;
                    }
                });
                Even(s, i, triangles, covers, depth);
                for (int v = 0; v < covers.Length; v++)
                {
                    covers[v].steps = (byte)Mathf.RoundToInt(depth[v] / (Step * scale));
                    if (covers[v].steps == 0) covers[v].bare = false;       // nothing to tell
                }
                result[s.renderer] = covers;
                if (asked == null) continue;
                var keys = new object[covers.Length];
                for (int v = 0; v < covers.Length; v++)
                    if (above[v] != null && covers[v].steps > 0) keys[v] = asked.KeyOf(above[v], s.renderer);
                waiting.Add((covers, keys));
            }
            asked?.Settle();
            foreach ((SmoothNormalBaker.Cover[] covers, object[] keys) in waiting)
                for (int v = 0; v < covers.Length; v++)
                    if (keys[v] != null) covers[v].group = MacaronIndentSwitches.GroupOf(keys[v]);
            return result;
        }

        // Under the edge of a collar, and from one fold of a frill to the next, the depth jumps between two vertices that are next to
        // each other. Pressed, they would end up that far apart and tear the triangle between them. So it rises gradually from
        // there. The outermost layer has none and stays that, so the order of the layers does not change.
        static void Even(Surface s, int index, List<Triangle> triangles, SmoothNormalBaker.Cover[] covers, float[] depth)
        {
            // Vertices are split at UV borders and hard edges.
            var first = new Dictionary<Vector3, int>();
            var same = new int[depth.Length];
            for (int v = 0; v < depth.Length; v++)
            {
                if (!covers[v].turned) continue;
                if (!first.TryGetValue(s.points[v], out same[v])) first[s.points[v]] = same[v] = v;
                depth[same[v]] = Mathf.Min(depth[same[v]], depth[v]);
            }
            // Who is next to whom: the neighbours of v are ends[starts[v]] to ends[starts[v + 1] - 1].
            var edges = new List<Vector2Int>();
            var starts = new int[depth.Length + 1];
            void Edge(int a, int b)
            {
                if (!covers[a].turned || !covers[b].turned || same[a] == same[b]) return;
                edges.Add(new Vector2Int(same[a], same[b]));
                starts[same[a] + 1]++;
                starts[same[b] + 1]++;
            }
            foreach (Triangle t in triangles)
            {
                if (t.renderer != index) continue;
                Edge(t.va, t.vb);
                Edge(t.vb, t.vc);
                Edge(t.vc, t.va);
            }
            for (int v = 0; v < depth.Length; v++) starts[v + 1] += starts[v];
            var next = (int[])starts.Clone();
            var ends = new int[2 * edges.Count];
            foreach (Vector2Int e in edges)
            {
                ends[next[e.x]++] = e.y;
                ends[next[e.y]++] = e.x;
            }
            // Every vertex may lower the ones next to it, and only one that was lowered itself has to look again.
            var waiting = new Queue<int>();
            var waits = new bool[depth.Length];
            for (int v = 0; v < depth.Length; v++)
                if (starts[v] < starts[v + 1]) { waiting.Enqueue(v); waits[v] = true; }
            while (waiting.Count > 0)
            {
                int v = waiting.Dequeue();
                waits[v] = false;
                float from = depth[v];
                Vector3 p = s.points[v];
                for (int i = starts[v]; i < starts[v + 1]; i++)
                {
                    int to = ends[i];
                    if (depth[to] <= from) continue;
                    float step = Steep * (p - s.points[to]).magnitude, most = from + step;
                    if (!(depth[to] > most)) continue;
                    depth[to] = most;
                    if (!waits[to]) { waiting.Enqueue(to); waits[to] = true; }
                }
            }
            for (int v = 0; v < depth.Length; v++)
                if (covers[v].turned) depth[v] = depth[same[v]];
        }

        // Clothes that are put away come from other outfits. They are not worn on top of each other, so each counts alone, on top
        // of what is worn. Without that the skin and the bra under a dress that is put away would be equally far below it, and
        // meet.
        static float Below(List<Hit> hits, List<Surface> surfaces, List<Triangle> triangles, float gap)
        {
            hits.Sort((a, b) => a.far.CompareTo(b.far));
            float most = 0f;
            for (int i = -1; i < hits.Count; i++)
            {
                // -1: what is worn alone.
                int extra = i < 0 ? -1 : triangles[hits[i].triangle].renderer;
                if (extra >= 0 && surfaces[extra].worn) continue;
                float sum = 0f, before = 0f;
                foreach (Hit h in hits)
                {
                    int renderer = triangles[h.triangle].renderer;
                    if (renderer != extra && !surfaces[renderer].worn) continue;
                    sum += Mathf.Min(h.far - before, gap);
                    before = h.far;
                }
                most = Mathf.Max(most, sum);
            }
            return most;
        }

        static void Above(Vector3 from, Vector3 up, bool arm, float reach, float scale, List<Triangle> triangles,
            Dictionary<Vector3Int, List<int>> grid, Search search)
        {
            List<Hit> hits = search.hits;
            int[] seen = search.seen;
            int way = ++search.way;
            hits.Clear();
            Vector3 to = from + up * reach;
            Vector3Int least = Place(Vector3.Min(from, to), scale), most = Place(Vector3.Max(from, to), scale);
            float close = 0.0001f * scale;      // the vertex's own surface
            float cell = Cell * scale, round = 0.87f * cell;        // a little more than from the middle of a cell to its corner
            for (int x = least.x; x <= most.x; x++)
                for (int y = least.y; y <= most.y; y++)
                    for (int z = least.z; z <= most.z; z++)
                    {
                        // The way up crosses few of the cells around it.
                        Vector3 middle = cell * new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) - from;
                        if ((middle - Mathf.Clamp(Vector3.Dot(middle, up), 0f, reach) * up).sqrMagnitude > round * round) continue;
                        if (!grid.TryGetValue(new Vector3Int(x, y, z), out List<int> list)) continue;
                        foreach (int i in list)
                        {
                            if (seen[i] == way) continue;
                            seen[i] = way;
                            Triangle t = triangles[i];
                            if (t.arm && !arm) continue;
                            // Only what looks the same way covers; its lining is no layer of its own.
                            Vector3 n = t.normal;
                            float facing = Vector3.Dot(n, up);
                            if (facing <= 0.2f * n.magnitude) continue;
                            float far = Vector3.Dot(t.a - from, n) / facing;
                            if (far <= close || far > reach) continue;
                            Vector3 p = from + far * up - t.a;
                            float inv = 1f / n.sqrMagnitude, v = Vector3.Dot(Vector3.Cross(p, t.ac), n) * inv, w = Vector3.Dot(Vector3.Cross(t.ab, p), n) * inv;
                            if (v < -1e-3f || w < -1e-3f || v + w > 1.001f) continue;
                            hits.Add(new Hit { far = far, triangle = i });
                        }
                    }
        }

        static Surface Read(Renderer r, Animator animator, List<Vector4> breasts, int index, float scale, List<Triangle> triangles, Dictionary<Vector3Int, List<int>> grid)
        {
            Material[] materials = r.sharedMaterials;
            if (!Array.Exists(materials, IsBreast)) return null;
            Mesh mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh : r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0) return null;
            var s = new Surface { renderer = r, worn = r.enabled && r.gameObject.activeInHierarchy };
            s.used = new bool[mesh.vertexCount];
            s.slots = new int[mesh.vertexCount];
            var shared = new bool[mesh.vertexCount];
            var covers = new List<int>();
            var slots = new List<int>();        // of each triangle
            for (int i = 0; i < Mathf.Max(materials.Length, mesh.subMeshCount); i++)
            {
                // Extra materials draw the last submesh again.
                int sub = Mathf.Min(i, mesh.subMeshCount - 1);
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                bool breast = i < materials.Length && IsBreast(materials[i]);
                int[] corners = mesh.GetTriangles(sub);
                foreach (int v in corners)
                {
                    if (breast) { s.used[v] = true; s.slots[v] = i; }
                    else if (i < materials.Length && materials[i] != null) shared[v] = true;
                }
                if (!breast) continue;
                covers.AddRange(corners);
                for (int t = 0; t + 2 < corners.Length; t += 3) slots.Add(i);
            }
            // Other materials would read the value as a normal.
            for (int v = 0; v < shared.Length; v++)
                if (shared[v]) s.used[v] = false;
            if (!Pose(r, mesh, s, breasts)) return null;
            s.arms = SmoothNormalBaker.ComputeVertexHandSides(mesh, mesh.vertexCount, r as SkinnedMeshRenderer, animator, true);

            for (int t = 0; t + 2 < covers.Count; t += 3)
            {
                Vector3 a = s.points[covers[t]], b = s.points[covers[t + 1]], c = s.points[covers[t + 2]];
                if (!Inside(a, breasts) && !Inside(b, breasts) && !Inside(c, breasts)) continue;
                var made = new Triangle { a = a, ab = b - a, ac = c - a, renderer = index, slot = slots[t / 3], va = covers[t], vb = covers[t + 1], vc = covers[t + 2] };
                made.normal = Vector3.Cross(made.ab, made.ac);
                made.arm = s.arms != null && s.arms[made.va] != 0 && s.arms[made.vb] != 0 && s.arms[made.vc] != 0;
                if (!(made.normal.sqrMagnitude > 0f)) continue;
                Vector3Int least = Place(Vector3.Min(a, Vector3.Min(b, c)), scale), most = Place(Vector3.Max(a, Vector3.Max(b, c)), scale);
                // A mesh this coarse has no shape to press.
                if (!Fits(least, most)) continue;
                for (int x = least.x; x <= most.x; x++)
                    for (int y = least.y; y <= most.y; y++)
                        for (int z = least.z; z <= most.z; z++)
                        {
                            var at = new Vector3Int(x, y, z);
                            if (!grid.TryGetValue(at, out List<int> list)) grid[at] = list = new List<int>();
                            list.Add(triangles.Count);
                        }
                triangles.Add(made);
            }
            return s;
        }

        // At most 4096 cells, however they are spread over the axes: a long thin triangle may be 4096 cells long. Each side is
        // checked first, so the product of the three always fits into 64 bits.
        internal static bool Fits(Vector3Int least, Vector3Int most)
        {
            const long limit = 4096;
            long x = (long)most.x - least.x + 1, y = (long)most.y - least.y + 1, z = (long)most.z - least.z + 1;
            return x > 0 && y > 0 && z > 0 && x <= limit && y <= limit && z <= limit && x * y * z <= limit;
        }

        // World space. The smooth normals are the ones the shader gets.
        static bool Pose(Renderer r, Mesh mesh, Surface s, List<Vector4> breasts)
        {
            Matrix4x4 place = r.transform.localToWorldMatrix;
            Mesh posed = mesh, made = null;
            try
            {
                if (r is SkinnedMeshRenderer skin)
                {
                    posed = made = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                    skin.BakeMesh(made, true);
                }
                s.points = posed.vertices;
                s.ownNormals = posed.normals;
                s.ownTangents = posed.tangents;
                // The numbers have to belong to the vertices of the mesh that is written later.
                if (s.points.Length != mesh.vertexCount || s.ownNormals.Length != s.points.Length) return false;
                s.wanted = new bool[s.points.Length];
                for (int v = 0; v < s.points.Length; v++) s.wanted[v] = s.used[v] && Inside(place.MultiplyPoint3x4(s.points[v]), breasts);
                s.normals = SmoothNormalBaker.ComputeWeldedSmoothNormals(posed, s.points, s.ownNormals, s.wanted);
            }
            finally { if (made != null) UnityEngine.Object.DestroyImmediate(made); }
            if (s.ownTangents.Length != s.points.Length) s.ownTangents = null;
            s.place = place;
            Matrix4x4 turn = place.inverse.transpose;
            bool mirrored = place.determinant < 0f;
            for (int v = 0; v < s.points.Length; v++)
            {
                if (s.wanted[v]) s.normals[v] = turn.MultiplyVector(s.normals[v]).normalized;
                s.points[v] = place.MultiplyPoint3x4(s.points[v]);
            }
            return !mirrored;
        }

        static bool Inside(Vector3 p, List<Vector4> breasts)
        {
            foreach (Vector4 b in breasts)
                if (((Vector3)b - p).sqrMagnitude < b.w * b.w) return true;
            return false;
        }

        static Vector3Int Place(Vector3 p, float scale) { return Vector3Int.FloorToInt(p / (Cell * scale)); }

        static bool IsBreast(Material m) { return m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast); }
    }
}
#endif
