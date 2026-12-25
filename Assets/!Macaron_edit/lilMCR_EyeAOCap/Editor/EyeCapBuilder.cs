using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace lilMCR.EyeAOCap
{
    /// <summary>One open boundary loop of the face mesh (after welding by position).</summary>
    internal sealed class CapLoop
    {
        public int index;
        public int component;           // connected piece (shell) of the mesh the loop belongs to
        public int level;               // how the mesh was split to find it (0 welded, 1 per material, 2 per UV island)
        public int[] vertices;          // original vertex index per loop corner, in order
        public Vector3 centroid;        // world, from the baked pose
        public float area;              // world, area of the loop polygon
        public Vector3[] world;         // world corners (for the Scene view)
    }

    /// <summary>Boundary loops of a face mesh and which of them are the eyes.</summary>
    internal sealed class CapAnalysis
    {
        public Mesh mesh;
        public List<CapLoop> loops = new List<CapLoop>();
        public CapLoop left, right;                  // picked by Auto
        // Blink region (faces without an opening): the upper eyelid patch, built in its closed (blink 100%) shape.
        public List<int> lidTriangles = new List<int>();         // original vertex indices, 3 per triangle
        public Dictionary<int, int> lidGroup = new Dictionary<int, int>();   // vertex -> eye (0 / 1)
        public int blinkShape = -1;
        public int LidCount { get { var g = new HashSet<int>(lidGroup.Values); return g.Count; } }
        public List<string> warnings = new List<string>();
        public List<string> notes = new List<string>();
        public bool usedBlinkFallback;               // (kept for the Inspector) the blink region was used
        public float span = 0.06f;                   // distance between the eyes (world), the scale of the search
        public Vector3 center;                       // between the eyes (world)
        public Vector3[] world;                      // baked world position per vertex
    }

    internal sealed class CapBuildResult
    {
        public Mesh cap;                             // lid mesh: same bones / bindposes as the face
        public List<string> shapeNames = new List<string>();     // shape keys kept on the lid
        public List<string> warnings = new List<string>();
        public int lidCount;

        public void Destroy() { if (cap != null) Object.DestroyImmediate(cap); cap = null; }
    }

    /// <summary>
    /// Builds the eye lid from the face mesh: weld by position, find the open boundary loops, pick the eye openings,
    /// triangulate them by ear clipping and copy every attribute (bones, every shape key frame) of the rim vertices.
    /// With domeHeight 0 every lid vertex is an exact copy of a face vertex, so expressions follow without any error.
    /// </summary>
    internal static class EyeCapBuilder
    {
        //------------------------------------------------------------------------------------------
        // Analysis

        public static CapAnalysis Analyze(SkinnedMeshRenderer face, MacaronEyeAOCap s, Transform leftEye, Transform rightEye, Transform head)
        {
            var a = new CapAnalysis();
            if (face == null || face.sharedMesh == null) { a.warnings.Add(EyeCapText.T("請指定臉部的 Skinned Mesh Renderer。")); return a; }
            var mesh = face.sharedMesh;
            a.mesh = mesh;
            a.world = BakeWorld(face);

            if (s.rimMode == MacaronEyeAOCap.RimMode.BlinkRegion)
            {
                AnalyzeBlink(face, s, leftEye, rightEye, head, a);
                return a;
            }

            var positions = mesh.vertices;
            var weld = Weld(positions, Mathf.Max(s.weldEpsilon, 1e-9f));
            Scale(a, leftEye, rightEye, head, face);

            // The opening is looked for on three splits of the mesh, stopping at the first that shows both eyes:
            //  0 welded by position: a real hole in the skin;
            //  1 per material: the eye whites are their own material, sewn to the skin by vertices at the same position;
            //  2 per UV island (shared vertex indices): same material, but the eye whites are their own island.
            // Sewn eye whites hide the hole at split 0, which is why a face with an opening could look closed.
            var perLevel = new List<CapLoop>[3];
            for (int level = 0; level < 3 && s.rimMode == MacaronEyeAOCap.RimMode.Auto; level++)
            {
                var ids = CornerIds(mesh, weld, level, out int idCount, out var origTris);
                perLevel[level] = BoundaryLoops(mesh, ids, origTris, idCount, a.world, level);
                var trial = new CapAnalysis { mesh = mesh, world = a.world, span = a.span, center = a.center, loops = perLevel[level] };
                PickEyes(trial, mesh, ids, idCount, leftEye, rightEye, head, face);
                if (trial.left != null && trial.right != null || level == 2 && (trial.left != null || trial.right != null))
                {
                    a.loops = trial.loops; a.left = trial.left; a.right = trial.right;
                    if (level > 0) a.notes.Add(level == 1
                        ? EyeCapText.T("眼白和皮膚是不同材質、以重疊頂點相接，已用材質的分界找到眼洞。")
                        : EyeCapText.T("眼白和皮膚以重疊頂點相接，已用 UV 島的分界找到眼洞。"));
                    break;
                }
            }
            for (int i = 0; i < a.loops.Count; i++) a.loops[i].index = i;

            if (s.rimMode == MacaronEyeAOCap.RimMode.Manual)
            {
                a.loops = ManualOutlines(mesh, a.world, s, a);
                for (int i = 0; i < a.loops.Count; i++) a.loops[i].index = i;
                if (a.loops.Count == 0 && a.warnings.Count == 0)
                    a.warnings.Add(EyeCapText.T("還沒有選取眼洞。請按「開啟 UV 選取視窗」，點選皮膚 UV 上的眼洞。"));
            }
            else if (s.rimMode == MacaronEyeAOCap.RimMode.Auto)
            {
                if (a.left == null && a.right == null)
                    a.warnings.Add(EyeCapText.T("自動找不到眼洞的開口。請把「眼洞的找法」改成「手動」，在 UV 選取視窗中點選皮膚 UV 上的眼洞。"));
                else if (a.left == null || a.right == null)
                    a.warnings.Add(EyeCapText.T("只找到一隻眼睛的開口。請改用「手動」，在 UV 選取視窗中選取兩隻眼睛。"));
            }
            return a;
        }

        /// <summary>Loops (original vertex indices) the lid is built from for the current mode.</summary>
        public static List<int[]> ChosenOutlines(CapAnalysis a, MacaronEyeAOCap s)
        {
            var list = new List<int[]>();
            switch (s.rimMode)
            {
                case MacaronEyeAOCap.RimMode.Manual:
                    foreach (var l in a.loops) list.Add(l.vertices);
                    break;
                default:
                    if (a.left != null) list.Add(a.left.vertices);
                    if (a.right != null && a.right != a.left) list.Add(a.right.vertices);
                    break;
            }
            return list;
        }

        static Vector3[] BakeWorld(SkinnedMeshRenderer face)
        {
            var baked = new Mesh();
            try
            {
                face.BakeMesh(baked, false);
                var v = baked.vertices;
                var m = Matrix4x4.TRS(face.transform.position, face.transform.rotation, Vector3.one);
                for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
                return v;
            }
            finally { Object.DestroyImmediate(baked); }
        }

        /// <summary>Bakes world-space vertex positions into reusable buffers for Scene View overlay drawing.</summary>
        internal static bool BakeWorldInto(SkinnedMeshRenderer bakeSource, Mesh reusableBaked, List<Vector3> outWorld)
        {
            if (bakeSource == null || bakeSource.sharedMesh == null || reusableBaked == null || outWorld == null)
                return false;
            outWorld.Clear();
            reusableBaked.Clear();
            bakeSource.BakeMesh(reusableBaked, false);
            reusableBaked.GetVertices(outWorld);
            var m = Matrix4x4.TRS(bakeSource.transform.position, bakeSource.transform.rotation, Vector3.one);
            for (int i = 0; i < outWorld.Count; i++) outWorld[i] = m.MultiplyPoint3x4(outWorld[i]);
            return true;
        }

        //------------------------------------------------------------------------------------------
        // Weld & boundary loops

        /// <summary>Weld id (smallest vertex index at the same position) per vertex.</summary>
        public static int[] Weld(Vector3[] v, float eps)
        {
            int n = v.Length;
            var id = new int[n];
            float cell = eps * 2f;
            var grid = new Dictionary<(long, long, long), List<int>>();
            float eps2 = eps * eps;
            for (int i = 0; i < n; i++)
            {
                var p = v[i];
                long cx = (long)Math.Floor(p.x / cell), cy = (long)Math.Floor(p.y / cell), cz = (long)Math.Floor(p.z / cell);
                int found = -1;
                for (int dx = -1; dx <= 1 && found < 0; dx++)
                for (int dy = -1; dy <= 1 && found < 0; dy++)
                for (int dz = -1; dz <= 1 && found < 0; dz++)
                {
                    if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
                    foreach (int j in list) if ((v[j] - p).sqrMagnitude <= eps2) { found = id[j]; break; }
                }
                id[i] = found >= 0 ? found : i;
                var key = (cx, cy, cz);
                if (!grid.TryGetValue(key, out var bucket)) grid[key] = bucket = new List<int>(2);
                bucket.Add(i);
            }
            return id;
        }

        /// <summary>One hole of a UV island: its outline (vertex indices, in order) and the outline in UV.</summary>
        internal sealed class UvHole
        {
            public int[] vertices;
            public Vector2[] uv;
            public float area;
        }

        /// <summary>
        /// Holes of the UV islands of one sub mesh. Each UV island (triangles sharing vertex indices) is closed up along
        /// its own UV seams (vertices at the same position inside the island count as one), so a seam that cuts into
        /// the skin does not show as a crack or a flap on the hole; every outline of the island except its outer
        /// border is a hole. Gaps between different islands are never holes.
        /// </summary>
        const int MinHoleVertices = 5;       // a hole outlined by 3-4 vertices is a missing face, not an opening
        const float MinHoleArea = 5e-4f;     // of the 0-1 UV square
        const float MinHoleShare = 0.1f;     // of the biggest hole of the same sub mesh

        internal static List<UvHole> UvHoles(Mesh mesh, int sub)
        {
            var result = new List<UvHole>();
            if (mesh == null || sub < 0 || sub >= mesh.subMeshCount || mesh.GetTopology(sub) != MeshTopology.Triangles) return result;
            int n = mesh.vertexCount;
            var uvList = new List<Vector2>();
            mesh.GetUVs(0, uvList);
            if (uvList.Count != n) return result;
            var pos = mesh.vertices;
            var t = mesh.GetTriangles(sub);
            var island = Components(new[] { t }, n);

            // Triangles per island.
            var byIsland = new Dictionary<int, List<int>>();
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int c = island[t[i]];
                if (!byIsland.TryGetValue(c, out var list)) byIsland[c] = list = new List<int>();
                list.Add(i);
            }
            foreach (var pair in byIsland)
            {
                // Weld by position inside this island only: the representative is a vertex of the island itself.
                var rep = new Dictionary<Vector3, int>();
                var ids = new int[pair.Value.Count * 3];
                int k = 0;
                foreach (int i in pair.Value)
                    for (int c = 0; c < 3; c++)
                    {
                        int v = t[i + c];
                        if (!rep.TryGetValue(pos[v], out int r)) rep[pos[v]] = r = v;
                        ids[k++] = r;
                    }
                var loops = BoundaryLoops(mesh, new[] { ids }, null, n, pos, 2);
                if (loops.Count < 2) continue;
                CapLoop outer = null; float outerArea = -1f;
                var areas = new float[loops.Count];
                for (int li = 0; li < loops.Count; li++)
                {
                    var l = loops[li];
                    float ar = 0f;
                    for (int i = 0, j = l.vertices.Length - 1; i < l.vertices.Length; j = i++)
                    {
                        var p = uvList[l.vertices[j]]; var q = uvList[l.vertices[i]];
                        ar += p.x * q.y - q.x * p.y;
                    }
                    areas[li] = Mathf.Abs(ar) * 0.5f;
                    if (areas[li] > outerArea) { outerArea = areas[li]; outer = l; }
                }
                for (int li = 0; li < loops.Count; li++)
                {
                    var l = loops[li];
                    if (l == outer || l.vertices.Length < MinHoleVertices || areas[li] < MinHoleArea) continue;
                    var h = new UvHole { vertices = l.vertices, uv = new Vector2[l.vertices.Length], area = areas[li] };
                    for (int i = 0; i < l.vertices.Length; i++) h.uv[i] = uvList[l.vertices[i]];
                    result.Add(h);
                }
            }
            // Small slivers left by modelling (stray triangles, slits along seams) are not openings anyone wants to
            // cover: drop holes far smaller than the biggest one of this sub mesh.
            float biggest = 0f;
            foreach (var h in result) biggest = Mathf.Max(biggest, h.area);
            result.RemoveAll(h => h.area < biggest * MinHoleShare);
            return result;
        }

        internal static int HoleKey(int sub, int vertex) { return (sub << 24) | vertex; }

        /// <summary>Manual mode: the UV island holes picked in the UV window.</summary>
        static List<CapLoop> ManualOutlines(Mesh mesh, Vector3[] world, MacaronEyeAOCap s, CapAnalysis a)
        {
            var result = new List<CapLoop>();
            if (s.manualHoles == null || s.manualHoles.Count == 0) return result;
            if (mesh.vertexCount != s.manualVertexCount)
            {
                a.warnings.Add(EyeCapText.T("臉部網格已變更，請重新選取範圍。"));
                return result;
            }
            var bySub = new Dictionary<int, List<UvHole>>();
            foreach (int key in s.manualHoles)
            {
                int sub = key >> 24, v = key & 0xffffff;
                if (!bySub.TryGetValue(sub, out var holes)) bySub[sub] = holes = UvHoles(mesh, sub);
                foreach (var h in holes)
                {
                    if (Array.IndexOf(h.vertices, v) < 0) continue;
                    var cl = new CapLoop { level = 2, vertices = h.vertices, world = new Vector3[h.vertices.Length] };
                    Vector3 c = Vector3.zero;
                    for (int i = 0; i < h.vertices.Length; i++) { cl.world[i] = world[h.vertices[i]]; c += cl.world[i]; }
                    cl.centroid = c / h.vertices.Length;
                    cl.area = NewellNormal(cl.world).magnitude * 0.5f;
                    result.Add(cl);
                    break;
                }
            }
            return result;
        }

        /// <summary>
        /// Vertex id per triangle corner (per sub mesh) for a split of the mesh. Ids below the vertex count are vertex
        /// indices; at level 1 the sub mesh number is added in steps of the vertex count (id % vertexCount = vertex).
        /// </summary>
        static int[][] CornerIds(Mesh mesh, int[] weld, int level, out int idCount, out int[][] origTris)
        {
            int n = mesh.vertexCount;
            idCount = level == 1 ? n * Mathf.Max(1, mesh.subMeshCount) : n;
            var ids = new int[mesh.subMeshCount][];
            origTris = new int[mesh.subMeshCount][];
            var pos = level == 2 ? mesh.vertices : null;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) { ids[s] = Array.Empty<int>(); origTris[s] = Array.Empty<int>(); continue; }
                var t = mesh.GetTriangles(s);
                origTris[s] = t;
                var c = new int[t.Length];
                if (level == 2)
                {
                    // Per UV island, closed up along its own UV seams (same as UvHoles): a seam cut into the skin
                    // would otherwise run out of the opening as a slit and the lid would follow it onto the skin.
                    var island = Components(new[] { t }, n);
                    var rep = new Dictionary<(int, Vector3), int>();
                    for (int i = 0; i < t.Length; i++)
                    {
                        int v = t[i];
                        var key = (island[v], pos[v]);
                        if (!rep.TryGetValue(key, out int r)) rep[key] = r = v;
                        c[i] = r;
                    }
                }
                else for (int i = 0; i < t.Length; i++) c[i] = level == 0 ? weld[t[i]] : weld[t[i]] + s * n;
                ids[s] = c;
            }
            return ids;
        }

        private struct BoundaryHalfEdge { public int a, b, origA, origB, sub; }

        static List<CapLoop> BoundaryLoops(Mesh mesh, int[][] ids, int[][] origTris, int idCount, Vector3[] world, int level)
        {
            int n = mesh.vertexCount;
            var count = new Dictionary<long, int>(liltoon_MCR.MacaronEdgeKeyComparer.Instance);
            var directed = new List<BoundaryHalfEdge>();
            for (int s = 0; s < ids.Length; s++)
            {
                var t = ids[s];
                var orig = (origTris != null && s < origTris.Length) ? origTris[s] : null;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    if (a == b || b == c || c == a) continue;
                    int oa = orig != null ? orig[i] : (a % n);
                    int ob = orig != null ? orig[i + 1] : (b % n);
                    int oc = orig != null ? orig[i + 2] : (c % n);
                    Count(count, a, b); Count(count, b, c); Count(count, c, a);
                    directed.Add(new BoundaryHalfEdge { a = a, b = b, origA = oa, origB = ob, sub = s });
                    directed.Add(new BoundaryHalfEdge { a = b, b = c, origA = ob, origB = oc, sub = s });
                    directed.Add(new BoundaryHalfEdge { a = c, b = a, origA = oc, origB = oa, sub = s });
                }
            }
            // Boundary edges keep the direction and originating triangle vertices of their only triangle.
            var boundary = new List<BoundaryHalfEdge>();
            var next = new Dictionary<int, List<int>>();
            for (int i = 0; i < directed.Count; i++)
            {
                var e = directed[i];
                if (count[Key(e.a, e.b)] != 1) continue;
                int bi = boundary.Count;
                boundary.Add(e);
                if (!next.TryGetValue(e.a, out var l)) next[e.a] = l = new List<int>(1);
                l.Add(bi);
            }
            var used = new bool[boundary.Count];
            var loops = new List<CapLoop>();
            for (int firstIdx = 0; firstIdx < boundary.Count; firstIdx++)
            {
                if (used[firstIdx]) continue;
                var firstEdge = boundary[firstIdx];
                var loopEdges = new List<BoundaryHalfEdge> { firstEdge };
                used[firstIdx] = true;
                BoundaryHalfEdge cur = firstEdge;
                int guard = 0;
                while (cur.b != firstEdge.a && guard++ < 100000)
                {
                    if (!next.TryGetValue(cur.b, out var outs)) { loopEdges = null; break; }
                    int pick = -1;
                    // Prefer continuing along the same original vertex, then the same submesh, to avoid jumping across overlapping shells.
                    foreach (int oi in outs)
                    {
                        if (used[oi]) continue;
                        if (boundary[oi].origA == cur.origB) { pick = oi; break; }
                    }
                    if (pick < 0)
                    {
                        foreach (int oi in outs)
                        {
                            if (used[oi]) continue;
                            if (boundary[oi].sub == cur.sub) { pick = oi; break; }
                        }
                    }
                    if (pick < 0)
                    {
                        foreach (int oi in outs)
                        {
                            if (!used[oi]) { pick = oi; break; }
                        }
                    }
                    if (pick < 0) { loopEdges = null; break; }
                    used[pick] = true;
                    cur = boundary[pick];
                    loopEdges.Add(cur);
                }
                // The traversal limit can stop a valid-looking chain before it closes.
                if (loopEdges == null || loopEdges.Count < 3 || cur.b != firstEdge.a) continue;
                var cl = new CapLoop { level = level, vertices = new int[loopEdges.Count], world = new Vector3[loopEdges.Count] };
                Vector3 c = Vector3.zero;
                cl.component = firstEdge.a;      // welded id; turned into a component by PickEyes
                for (int i = 0; i < loopEdges.Count; i++)
                {
                    int v = loopEdges[i].origA;
                    cl.vertices[i] = v;
                    cl.world[i] = world[v];
                    c += cl.world[i];
                }
                cl.centroid = c / loopEdges.Count;
                cl.area = NewellNormal(cl.world).magnitude * 0.5f;
                loops.Add(cl);
            }
            return loops;
        }

        static long Key(int a, int b) { return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; }
        static void Count(Dictionary<long, int> d, int a, int b) { long k = Key(a, b); d.TryGetValue(k, out int n); d[k] = n + 1; }

        /// <summary>
        /// The eye opening is a hole of the skin: a boundary loop of the piece of the mesh that covers most of the area
        /// around the eyes (eyeballs, irises, lashes and highlights are usually separate pieces), around the eye bone
        /// (the bone projects inside the loop), and the innermost such loop.
        /// </summary>
        static void Scale(CapAnalysis a, Transform leftEye, Transform rightEye, Transform head, SkinnedMeshRenderer face)
        {
            a.span = 0.06f;
            if (leftEye != null && rightEye != null) a.span = Mathf.Max((leftEye.position - rightEye.position).magnitude, 0.005f);
            else if (head != null)
            {
                float size = Mathf.Abs(head.lossyScale.y);
                // An FBX in another unit has an armature scaled by 100 (or 0.01): that factor is not the size of the avatar.
                var owner = head.GetComponentInParent<Animator>(true);
                float avatar = owner != null ? Mathf.Abs(owner.transform.lossyScale.y) : size;
                if (size > avatar * 5f || size * 5f < avatar) size = avatar;
                a.span = 0.06f * size;
            }
            a.center = leftEye != null && rightEye != null ? (leftEye.position + rightEye.position) * 0.5f
                : head != null ? head.position : face.bounds.center;
        }

        static void PickEyes(CapAnalysis a, Mesh mesh, int[][] ids, int idCount, Transform leftEye, Transform rightEye, Transform head, SkinnedMeshRenderer face)
        {
            float span = a.span;
            float minArea = (0.05f * span) * (0.05f * span), maxArea = (0.9f * span) * (0.9f * span);
            float maxDist = 0.6f * span;
            Vector3 center = a.center;
            int[] comp = Components(ids, idCount);
            var areaNear = new Dictionary<int, float>();
            float radius = 1.5f * span;
            int nv = mesh.vertexCount;
            foreach (var t in ids)
            {
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 p0 = a.world[t[i] % nv], p1 = a.world[t[i + 1] % nv], p2 = a.world[t[i + 2] % nv];
                    if (((p0 + p1 + p2) / 3f - center).sqrMagnitude > radius * radius) continue;
                    int c = comp[t[i]];
                    areaNear.TryGetValue(c, out float ar);
                    areaNear[c] = ar + Vector3.Cross(p1 - p0, p2 - p0).magnitude * 0.5f;
                }
            }
            int skin = -1; float best = 0f;
            foreach (var pair in areaNear) if (pair.Value > best) { best = pair.Value; skin = pair.Key; }
            foreach (var l in a.loops) l.component = comp[l.component];

            CapLoop Pick(Vector3 eye, CapLoop exclude)
            {
                CapLoop pick = null; float pickArea = float.MaxValue;
                CapLoop near = null; float nearD = float.MaxValue;
                foreach (var l in a.loops)
                {
                    if (l == exclude || l.component != skin || l.area < minArea || l.area > maxArea) continue;
                    // Eye bones often sit deep in the head (eyeball center), several cm behind the opening: a loop the
                    // bone projects into may be further away than a loop merely near it.
                    float d = (l.centroid - eye).magnitude;
                    if (d > 1.5f * span) continue;
                    if (Encloses(l, eye)) { if (l.area < pickArea) { pickArea = l.area; pick = l; } }
                    else if (d <= maxDist && d < nearD) { nearD = d; near = l; }
                }
                return pick ?? near;
            }

            if (leftEye != null) a.left = Pick(leftEye.position, null);
            if (rightEye != null) a.right = Pick(rightEye.position, a.left);
            if (leftEye == null && rightEye == null && head != null)
            {
                // No eye bones: the two skin holes nearest the head, one on each side.
                Vector3 side = face.transform.root.right;
                CapLoop l = null, r = null; float dl = float.MaxValue, dr = float.MaxValue;
                foreach (var loop in a.loops)
                {
                    if (loop.component != skin || loop.area < minArea || loop.area > maxArea) continue;
                    float d = (loop.centroid - head.position).magnitude;
                    if (d > span * 2.5f) continue;
                    if (Vector3.Dot(loop.centroid - head.position, side) < 0f) { if (d < dl) { dl = d; l = loop; } }
                    else if (d < dr) { dr = d; r = loop; }
                }
                a.left = l; a.right = r;
            }
        }

        /// <summary>Connected pieces of a split of the mesh (component id per corner id).</summary>
        static int[] Components(int[][] ids, int idCount)
        {
            var parent = new int[idCount];
            for (int i = 0; i < idCount; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            foreach (var t in ids)
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = Find(t[i]), b = Find(t[i + 1]), c = Find(t[i + 2]);
                    if (a != b) parent[a] = b;
                    b = Find(b); c = Find(c);
                    if (b != c) parent[b] = c;
                }
            var comp = new int[idCount];
            for (int i = 0; i < idCount; i++) comp[i] = Find(i);
            return comp;
        }

        /// <summary>Does the eye point project inside the loop polygon (on the loop's own plane)?</summary>
        static bool Encloses(CapLoop l, Vector3 p)
        {
            var n = NewellNormal(l.world);
            if (n.sqrMagnitude < 1e-20f) return false;
            Basis(n / n.magnitude, out var u, out var w);
            int m = l.world.Length;
            var q = new Vector2(Vector3.Dot(p - l.centroid, u), Vector3.Dot(p - l.centroid, w));
            bool inside = false;
            for (int i = 0, j = m - 1; i < m; j = i++)
            {
                var a = l.world[i] - l.centroid; var b = l.world[j] - l.centroid;
                var pa = new Vector2(Vector3.Dot(a, u), Vector3.Dot(a, w));
                var pb = new Vector2(Vector3.Dot(b, u), Vector3.Dot(b, w));
                if ((pa.y > q.y) != (pb.y > q.y) && q.x < (pb.x - pa.x) * (q.y - pa.y) / (pb.y - pa.y) + pa.x) inside = !inside;
            }
            return inside;
        }

        //------------------------------------------------------------------------------------------
        // Blink region: faces without an opening (the eye whites are part of the skin). The smooth surface over the
        // eye already exists in the mesh: the upper eyelid when the eye is closed. The lid is a copy of the eyelid
        // triangles in their closed (blink 100%) shape, with every other shape key's movement kept except the part that
        // closes the eye. The eyelid when closed lies exactly over the eye opening, so the lid covers the opening.

        public static bool UsesLidPatch(CapAnalysis a, MacaronEyeAOCap s)
        {
            return s.rimMode == MacaronEyeAOCap.RimMode.BlinkRegion || (s.rimMode == MacaronEyeAOCap.RimMode.Auto && a.usedBlinkFallback);
        }

        static void AnalyzeBlink(SkinnedMeshRenderer face, MacaronEyeAOCap s, Transform leftEye, Transform rightEye, Transform head, CapAnalysis a)
        {
            var mesh = face.sharedMesh;
            int shape = string.IsNullOrEmpty(s.blinkShapeName) ? -1 : mesh.GetBlendShapeIndex(s.blinkShapeName);
            if (shape < 0) { a.warnings.Add(EyeCapText.T("找不到指定的眨眼 Shape Key。")); return; }
            a.blinkShape = shape;
            int n = mesh.vertexCount;
            var dv = new Vector3[n];
            mesh.GetBlendShapeFrameVertices(shape, mesh.GetBlendShapeFrameCount(shape) - 1, dv, null, null);
            float maxMove = 0f;
            for (int i = 0; i < n; i++) maxMove = Mathf.Max(maxMove, dv[i].magnitude);
            if (maxMove < 1e-6f) { a.warnings.Add(EyeCapText.T("眨眼 Shape Key 幾乎沒有移動任何頂點。")); return; }
            var moving = new bool[n];
            for (int i = 0; i < n; i++) moving[i] = dv[i].magnitude >= 0.4f * maxMove;

            // Only the sub mesh holding most of the eyelid (lashes / effects on other materials are left out).
            int bestSub = -1, bestCount = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                var tr = mesh.GetTriangles(sub);
                int count = 0;
                for (int i = 0; i + 2 < tr.Length; i += 3) if (moving[tr[i]] && moving[tr[i + 1]] && moving[tr[i + 2]]) count++;
                if (count > bestCount) { bestCount = count; bestSub = sub; }
            }
            if (bestSub < 0) { a.warnings.Add(EyeCapText.T("眨眼 Shape Key 幾乎沒有移動任何頂點。")); return; }
            var t = mesh.GetTriangles(bestSub);
            Vector3 side = face.transform.root.right;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                if (!(moving[t[i]] && moving[t[i + 1]] && moving[t[i + 2]])) continue;
                a.lidTriangles.Add(t[i]); a.lidTriangles.Add(t[i + 1]); a.lidTriangles.Add(t[i + 2]);
                for (int k = 0; k < 3; k++)
                {
                    int v = t[i + k];
                    if (a.lidGroup.ContainsKey(v)) continue;
                    int g;
                    if (leftEye != null && rightEye != null) g = (a.world[v] - leftEye.position).sqrMagnitude <= (a.world[v] - rightEye.position).sqrMagnitude ? 0 : 1;
                    else if (head != null) g = Vector3.Dot(a.world[v] - head.position, side) < 0f ? 0 : 1;
                    else g = Vector3.Dot(a.world[v], side) < 0f ? 0 : 1;
                    a.lidGroup[v] = g;
                }
            }
        }

        static CapBuildResult BuildLidPatch(SkinnedMeshRenderer face, MacaronEyeAOCap s, CapAnalysis a, CapBuildResult r)
        {
            var src = a.mesh;
            int n = src.vertexCount;
            var map = new List<int>();
            var index = new Dictionary<int, int>();
            var tris = new List<int>(a.lidTriangles.Count);
            foreach (int v in a.lidTriangles)
            {
                if (!index.TryGetValue(v, out int k)) { k = map.Count; index[v] = k; map.Add(v); }
                tris.Add(k);
            }
            int cn = map.Count;
            var pos = src.vertices;
            var nrm = src.normals;
            if (nrm == null || nrm.Length != n) { var tmp = Object.Instantiate(src); tmp.RecalculateNormals(); nrm = tmp.normals; Object.DestroyImmediate(tmp); }
            int bf = src.GetBlendShapeFrameCount(a.blinkShape) - 1;
            var bdv = new Vector3[n]; var bdn = new Vector3[n];
            src.GetBlendShapeFrameVertices(a.blinkShape, bf, bdv, bdn, null);

            // Meters -> mesh units (bones may scale the mesh).
            float meshLen = 0f, worldLen = 0f;
            for (int i = 0; i + 2 < a.lidTriangles.Count; i += 3)
            {
                int v0 = a.lidTriangles[i], v1 = a.lidTriangles[i + 1];
                meshLen += (pos[v1] - pos[v0]).magnitude; worldLen += (a.world[v1] - a.world[v0]).magnitude;
            }
            float toMesh = worldLen > 1e-9f ? meshLen / worldLen : 1f;

            var cv = new Vector3[cn]; var cnrm = new Vector3[cn];
            for (int k = 0; k < cn; k++)
            {
                int v = map[k];
                var closedN = (nrm[v] + bdn[v]);
                closedN = closedN.sqrMagnitude > 1e-12f ? closedN.normalized : nrm[v];
                cnrm[k] = closedN;
                cv[k] = pos[v] + bdv[v] - closedN * (s.inset * toMesh);
            }
            var cap = new Mesh { name = src.name + "_EyeAOGuard" };
            if (cn > 65535) cap.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            cap.vertices = cv;
            cap.normals = cnrm;
            cap.bindposes = src.bindposes;
            CopyBoneWeights(src, cap, map, new List<(int[] corners, float[] weights, float lift)>());
            cap.SetTriangles(tris, 0);

            // Shape keys: each key's movement minus its eye-closing part (per eye), so the lid stays closed. The blink
            // key itself becomes empty and is dropped.
            var dv = new Vector3[n]; var dn = new Vector3[n];
            for (int sIdx = 0; sIdx < src.blendShapeCount; sIdx++)
            {
                if (sIdx == a.blinkShape) continue;
                int frames = src.GetBlendShapeFrameCount(sIdx);
                var fv = new Vector3[frames][]; var fn = new Vector3[frames][];
                bool any = false;
                for (int f = 0; f < frames; f++)
                {
                    src.GetBlendShapeFrameVertices(sIdx, f, dv, dn, null);
                    var kk = new float[2]; var den = new float[2];
                    for (int k = 0; k < cn; k++)
                    {
                        int v = map[k], g = a.lidGroup.TryGetValue(v, out int gg) ? gg : 0;
                        kk[g] += Vector3.Dot(dv[v], bdv[v]); den[g] += bdv[v].sqrMagnitude;
                    }
                    for (int g = 0; g < 2; g++) kk[g] = den[g] > 1e-20f ? Mathf.Clamp01(kk[g] / den[g]) : 0f;
                    var ov = new Vector3[cn]; var on = new Vector3[cn];
                    for (int k = 0; k < cn; k++)
                    {
                        int v = map[k], g = a.lidGroup.TryGetValue(v, out int gg) ? gg : 0;
                        ov[k] = dv[v] - bdv[v] * kk[g];
                        on[k] = dn[v] - bdn[v] * kk[g];
                        if (!any && ov[k].sqrMagnitude > 1e-14f) any = true;
                    }
                    fv[f] = ov; fn[f] = on;
                }
                if (!any) continue;
                string name = src.GetBlendShapeName(sIdx);
                for (int f = 0; f < frames; f++) cap.AddBlendShapeFrame(name, src.GetBlendShapeFrameWeight(sIdx, f), fv[f], fn[f], null);
                r.shapeNames.Add(name);
            }
            cap.RecalculateBounds();
            r.cap = cap;
            r.lidCount = a.LidCount;
            return r;
        }

        //------------------------------------------------------------------------------------------
        // Build

        public static CapBuildResult Build(SkinnedMeshRenderer face, MacaronEyeAOCap s, CapAnalysis a)
        {
            var r = new CapBuildResult();
            r.warnings.AddRange(a.warnings);
            if (UsesLidPatch(a, s))
            {
                if (face == null || a.mesh == null || a.lidTriangles.Count == 0 || a.blinkShape < 0) return r;
                return BuildLidPatch(face, s, a, r);
            }
            var outlines = ChosenOutlines(a, s);
            if (face == null || a.mesh == null || outlines.Count == 0) return r;
            var src = a.mesh;
            int n = src.vertexCount;
            var pos = src.vertices;
            var nrm = src.normals;
            if (nrm == null || nrm.Length != n)
            {
                var tmp = Object.Instantiate(src);
                tmp.RecalculateNormals();
                nrm = tmp.normals;
                Object.DestroyImmediate(tmp);
            }

            // Cap vertices: map[k] = source vertex for rim corners; interior (dome) vertices carry blend weights.
            var map = new List<int>();
            var interior = new List<(int[] corners, float[] weights, float lift)>();
            var tris = new List<int>();
            var offsets = new List<Vector3>();          // per cap vertex: inset / dome offset in mesh space

            foreach (var outline in outlines)
            {
                int m = outline.Length;
                if (m < 3) continue;
                var p3 = new Vector3[m];
                for (int i = 0; i < m; i++) p3[i] = pos[outline[i]];
                Vector3 newell = NewellNormal(p3);
                if (newell.sqrMagnitude < 1e-20f) continue;
                // Not .normalized: it gives zero below a length of 1e-5, and this is an area in mesh units, which are
                // 1/100 of a meter below an armature scaled by 100.
                Vector3 planeN = newell / newell.magnitude;
                // Toward the eye: against the face normals around the rim.
                Vector3 avgN = Vector3.zero;
                foreach (int v in outline) avgN += nrm[v];
                Vector3 into = avgN.sqrMagnitude > 1e-12f ? -avgN.normalized : -planeN;
                // Meters -> mesh units for this rim (bones may scale the mesh).
                float meshLen = 0f, worldLen = 0f;
                for (int i = 0; i < m; i++)
                {
                    meshLen += (p3[(i + 1) % m] - p3[i]).magnitude;
                    worldLen += (a.world[outline[(i + 1) % m]] - a.world[outline[i]]).magnitude;
                }
                float toMesh = worldLen > 1e-9f ? meshLen / worldLen : 1f;

                Basis(planeN, out var u, out var w);
                Vector3 c = Vector3.zero;
                foreach (var p in p3) c += p;
                c /= m;
                var p2 = new Vector2[m];
                for (int i = 0; i < m; i++) { var d = p3[i] - c; p2[i] = new Vector2(Vector3.Dot(d, u), Vector3.Dot(d, w)); }

                var ears = EarClip(p2, 1e-12f * Mathf.Min(1f, toMesh * toMesh));
                int baseIndex = map.Count;
                for (int i = 0; i < m; i++) { map.Add(outline[i]); offsets.Add(into * (s.inset * toMesh)); }

                if (s.domeHeight <= 0f)
                {
                    foreach (var t in ears) { tris.Add(baseIndex + t.a); tris.Add(baseIndex + t.b); tris.Add(baseIndex + t.c); }
                    continue;
                }

                // Dome: the ear triangles are subdivided twice (edge midpoints, shared; 16 per ear triangle: the 4 mm
                // dome is as smooth in the depth texture as with a third level, at a quarter of the triangles), every new vertex is a
                // linear blend of the rim (weights averaged with the midpoints, exact in the lid plane) and is lifted
                // toward the viewer by a spherical-cap profile of its distance from the rim: a smooth surface that
                // continues the curve of the face instead of a flat lid sunk in a bowl.
                var vp = new List<Vector2>();
                var vw = new List<float[]>();
                for (int i = 0; i < m; i++) { vp.Add(p2[i]); var w0 = new float[m]; w0[i] = 1f; vw.Add(w0); }
                var cur = new List<int>();
                foreach (var t in ears) { cur.Add(t.a); cur.Add(t.b); cur.Add(t.c); }
                for (int level = 0; level < 2; level++)
                {
                    var mids = new Dictionary<long, int>(liltoon_MCR.MacaronEdgeKeyComparer.Instance);
                    int Mid(int x, int y)
                    {
                        long key = x < y ? ((long)x << 32) | (uint)y : ((long)y << 32) | (uint)x;
                        if (mids.TryGetValue(key, out int v)) return v;
                        v = vp.Count;
                        vp.Add((vp[x] + vp[y]) * 0.5f);
                        var w1 = new float[m];
                        for (int i = 0; i < m; i++) w1[i] = (vw[x][i] + vw[y][i]) * 0.5f;
                        vw.Add(w1);
                        mids[key] = v;
                        return v;
                    }
                    var next = new List<int>(cur.Count * 4);
                    for (int i = 0; i + 2 < cur.Count; i += 3)
                    {
                        int t0 = cur[i], t1 = cur[i + 1], t2 = cur[i + 2];
                        int m01 = Mid(t0, t1), m12 = Mid(t1, t2), m20 = Mid(t2, t0);
                        next.AddRange(new[] { t0, m01, m20, m01, t1, m12, m20, m12, t2, m01, m12, m20 });
                    }
                    cur = next;
                }
                float maxD = 1e-9f;
                var dist = new float[vp.Count];
                for (int k = m; k < vp.Count; k++) { dist[k] = DistanceToPolygon(vp[k], p2); maxD = Mathf.Max(maxD, dist[k]); }
                var local = new int[vp.Count];
                for (int k = 0; k < m; k++) local[k] = baseIndex + k;
                var corners = new int[m];
                for (int i = 0; i < m; i++) corners[i] = outline[i];
                for (int k = m; k < vp.Count; k++)
                {
                    float t = Mathf.Clamp01(dist[k] / maxD);
                    float lift = s.domeHeight * toMesh * Mathf.Sqrt(Mathf.Max(0f, 1f - (1f - t) * (1f - t)));
                    local[k] = map.Count;
                    map.Add(-1 - interior.Count);
                    interior.Add((corners, vw[k], lift));
                    offsets.Add(into * (s.inset * toMesh) - into * lift);
                }
                foreach (int v in cur) tris.Add(local[v]);
            }
            if (tris.Count == 0) { r.warnings.Add(EyeCapText.T("眼洞的形狀無法三角化。")); return r; }
            r.lidCount = outlines.Count;

            int cn = map.Count;
            var cv = new Vector3[cn];
            var cnrm = new Vector3[cn];
            for (int k = 0; k < cn; k++)
            {
                if (map[k] >= 0) { cv[k] = pos[map[k]]; cnrm[k] = nrm[map[k]]; }
                else
                {
                    var it = interior[-1 - map[k]];
                    Vector3 p = Vector3.zero, q = Vector3.zero;
                    for (int i = 0; i < it.corners.Length; i++) { p += pos[it.corners[i]] * it.weights[i]; q += nrm[it.corners[i]] * it.weights[i]; }
                    cv[k] = p; cnrm[k] = q.sqrMagnitude > 1e-12f ? q.normalized : Vector3.forward;
                }
                cv[k] += offsets[k];
            }

            var cap = new Mesh { name = src.name + "_EyeAOGuard" };
            if (cn > 65535) cap.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            cap.vertices = cv;
            cap.normals = cnrm;
            cap.bindposes = src.bindposes;
            CopyBoneWeights(src, cap, map, interior);
            cap.SetTriangles(tris, 0);
            CopyBlendShapes(src, cap, map, interior, r.shapeNames);
            cap.RecalculateBounds();
            r.cap = cap;
            return r;
        }

        static void CopyBoneWeights(Mesh src, Mesh cap, List<int> map, List<(int[] corners, float[] weights, float lift)> interior)
        {
            var bpv = src.GetBonesPerVertex();
            var all = src.GetAllBoneWeights();
            if (bpv.Length == 0) return;
            var start = new int[bpv.Length];
            int acc = 0;
            for (int i = 0; i < bpv.Length; i++) { start[i] = acc; acc += bpv[i]; }

            var outCount = new List<byte>();
            var outW = new List<BoneWeight1>();
            for (int k = 0; k < map.Count; k++)
            {
                if (map[k] >= 0)
                {
                    int v = map[k];
                    outCount.Add(bpv[v]);
                    for (int j = 0; j < bpv[v]; j++) outW.Add(all[start[v] + j]);
                    continue;
                }
                var it = interior[-1 - map[k]];
                var sum = new Dictionary<int, float>();
                for (int i = 0; i < it.corners.Length; i++)
                {
                    float wt = it.weights[i];
                    if (Mathf.Abs(wt) < 1e-6f) continue;
                    int v = it.corners[i];
                    for (int j = 0; j < bpv[v]; j++)
                    {
                        var bw = all[start[v] + j];
                        sum.TryGetValue(bw.boneIndex, out float cur);
                        sum[bw.boneIndex] = cur + bw.weight * wt;
                    }
                }
                var list = new List<KeyValuePair<int, float>>(sum);
                list.RemoveAll(p => p.Value <= 0f);
                list.Sort((x, y) => y.Value.CompareTo(x.Value));
                if (list.Count > 4) list.RemoveRange(4, list.Count - 4);
                float total = 0f;
                foreach (var p in list) total += p.Value;
                if (list.Count == 0 || total <= 0f)
                {
                    int v = it.corners[0];
                    outCount.Add(bpv[v]);
                    for (int j = 0; j < bpv[v]; j++) outW.Add(all[start[v] + j]);
                    continue;
                }
                outCount.Add((byte)list.Count);
                foreach (var p in list) outW.Add(new BoneWeight1 { boneIndex = p.Key, weight = p.Value / total });
            }
            WriteBoneWeights(cap, outCount.ToArray(), outW.ToArray());
        }

        /// <summary>
        /// Mesh.SetBoneWeights refuses the weights of the whole mesh when one vertex has none (loose vertices of the face
        /// may). Mesh.boneWeights takes such a vertex, with the same empty weights as in the source mesh.
        /// </summary>
        static void WriteBoneWeights(Mesh mesh, byte[] counts, BoneWeight1[] weights)
        {
            int empty = 0, most = 0;
            foreach (byte c in counts) { if (c == 0) empty++; most = Mathf.Max(most, c); }
            if (empty > 0 && most <= 4)
            {
                var four = new BoneWeight[counts.Length];
                for (int v = 0, at = 0; v < counts.Length; at += counts[v++])
                {
                    var b = new BoneWeight();
                    if (counts[v] > 0) { b.boneIndex0 = weights[at].boneIndex; b.weight0 = weights[at].weight; }
                    if (counts[v] > 1) { b.boneIndex1 = weights[at + 1].boneIndex; b.weight1 = weights[at + 1].weight; }
                    if (counts[v] > 2) { b.boneIndex2 = weights[at + 2].boneIndex; b.weight2 = weights[at + 2].weight; }
                    if (counts[v] > 3) { b.boneIndex3 = weights[at + 3].boneIndex; b.weight3 = weights[at + 3].weight; }
                    four[v] = b;
                }
                mesh.boneWeights = four;
                return;
            }
            if (empty > 0)
            {
                // More than 4 bones on some vertex: only SetBoneWeights keeps them. An entry without weight stands for "none".
                var all = new List<BoneWeight1>(weights.Length + empty);
                for (int v = 0, at = 0; v < counts.Length; v++)
                {
                    if (counts[v] == 0) { all.Add(new BoneWeight1()); counts[v] = 1; continue; }
                    for (int c = counts[v]; c > 0; c--) all.Add(weights[at++]);
                }
                weights = all.ToArray();
            }
            using (var c = new NativeArray<byte>(counts, Allocator.Temp))
            using (var w = new NativeArray<BoneWeight1>(weights, Allocator.Temp))
                mesh.SetBoneWeights(c, w);
        }

        static void CopyBlendShapes(Mesh src, Mesh cap, List<int> map, List<(int[] corners, float[] weights, float lift)> interior, List<string> kept)
        {
            int n = src.vertexCount, cn = map.Count;
            var dv = new Vector3[n]; var dn = new Vector3[n]; var dt = new Vector3[n];
            var cv = new Vector3[cn]; var cnn = new Vector3[cn]; var ct = new Vector3[cn];
            for (int s = 0; s < src.blendShapeCount; s++)
            {
                int frames = src.GetBlendShapeFrameCount(s);
                // Most keys never touch the lid: read the positions alone until one frame moves it.
                bool moves = false;
                for (int f = 0; f < frames && !moves; f++)
                {
                    src.GetBlendShapeFrameVertices(s, f, dv, null, null);
                    moves = MovesCap(dv, map, interior);
                }
                if (!moves) continue;     // the lid does not move with this key: not copied, not synced
                string name = src.GetBlendShapeName(s);
                for (int f = 0; f < frames; f++)
                {
                    src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    for (int k = 0; k < cn; k++)
                    {
                        if (map[k] >= 0) { cv[k] = dv[map[k]]; cnn[k] = dn[map[k]]; ct[k] = dt[map[k]]; }
                        else
                        {
                            var it = interior[-1 - map[k]];
                            cv[k] = Blend(dv, it.corners, it.weights);
                            cnn[k] = Blend(dn, it.corners, it.weights);
                            ct[k] = Vector3.zero;
                        }
                    }
                    cap.AddBlendShapeFrame(name, src.GetBlendShapeFrameWeight(s, f), cv, cnn, ct);
                }
                kept.Add(name);
            }
        }

        static bool MovesCap(Vector3[] dv, List<int> map, List<(int[] corners, float[] weights, float lift)> interior)
        {
            for (int k = 0; k < map.Count; k++)
            {
                Vector3 d;
                if (map[k] >= 0) d = dv[map[k]];
                else
                {
                    var it = interior[-1 - map[k]];
                    d = Blend(dv, it.corners, it.weights);
                }
                if (d.sqrMagnitude > 0f) return true;
            }
            return false;
        }

        static Vector3 Blend(Vector3[] values, int[] corners, float[] weights)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < corners.Length; i++) sum += values[corners[i]] * weights[i];
            return sum;
        }

        //------------------------------------------------------------------------------------------
        // Face mesh + lid as an extra sub mesh (Submesh output and the NDMF preview)

        /// <summary>
        /// drawnSlots = material slots of the face. Unity does not draw a sub mesh without a slot; the lid's own slot comes
        /// after all of them, so those sub meshes get a slot too and are left empty to stay invisible.
        /// </summary>
        public static Mesh CombineWithFace(Mesh face, Mesh cap, int drawnSlots)
        {
            int n = face.vertexCount, m = cap.vertexCount, total = n + m;
            var mesh = new Mesh { name = face.name + "_EyeAOGuard" };
            mesh.indexFormat = total > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : face.indexFormat;

            var v = new List<Vector3>(total); face.GetVertices(v); var tmp3 = new List<Vector3>(); cap.GetVertices(tmp3); v.AddRange(tmp3);
            mesh.SetVertices(v);
            var nn = new List<Vector3>(); face.GetNormals(nn);
            if (nn.Count == n) { tmp3.Clear(); cap.GetNormals(tmp3); nn.AddRange(tmp3); mesh.SetNormals(nn); }
            var tt = new List<Vector4>(); face.GetTangents(tt);
            if (tt.Count == n) { for (int i = 0; i < m; i++) tt.Add(new Vector4(1, 0, 0, 1)); mesh.SetTangents(tt); }
            if (face.HasVertexAttribute(VertexAttribute.Color))
            {
                // Same format as the face: 8 bit colors written as Color would take 16 bytes per vertex.
                if (face.GetVertexAttributeFormat(VertexAttribute.Color) == VertexAttributeFormat.UNorm8)
                {
                    var cc = new List<Color32>(); face.GetColors(cc);
                    if (cc.Count == n) { for (int i = 0; i < m; i++) cc.Add(new Color32(255, 255, 255, 255)); mesh.SetColors(cc); }
                }
                else
                {
                    var cc = new List<Color>(); face.GetColors(cc);
                    if (cc.Count == n) { for (int i = 0; i < m; i++) cc.Add(Color.white); mesh.SetColors(cc); }
                }
            }
            for (int ch = 0; ch < 8; ch++)
            {
                var attribute = VertexAttribute.TexCoord0 + ch;
                if (!face.HasVertexAttribute(attribute)) continue;
                int dimension = face.GetVertexAttributeDimension(attribute);
                if (dimension <= 2)
                {
                    var uv = new List<Vector2>(total); face.GetUVs(ch, uv);
                    if (uv.Count == n) { for (int i = 0; i < m; i++) uv.Add(Vector2.zero); mesh.SetUVs(ch, uv); }
                }
                else if (dimension == 3)
                {
                    var uv = new List<Vector3>(total); face.GetUVs(ch, uv);
                    if (uv.Count == n) { for (int i = 0; i < m; i++) uv.Add(Vector3.zero); mesh.SetUVs(ch, uv); }
                }
                else
                {
                    var uv = new List<Vector4>(total); face.GetUVs(ch, uv);
                    if (uv.Count == n) { for (int i = 0; i < m; i++) uv.Add(Vector4.zero); mesh.SetUVs(ch, uv); }
                }
            }
            mesh.bindposes = face.bindposes;
            var fb = face.GetBonesPerVertex(); var fw = face.GetAllBoneWeights();
            var cb = cap.GetBonesPerVertex(); var cw = cap.GetAllBoneWeights();
            if (fb.Length == n)
            {
                var counts = new byte[fb.Length + cb.Length];
                var weights = new BoneWeight1[fw.Length + cw.Length];
                NativeArray<byte>.Copy(fb, 0, counts, 0, fb.Length);
                if (cb.Length > 0) NativeArray<byte>.Copy(cb, 0, counts, fb.Length, cb.Length);
                if (fw.Length > 0) NativeArray<BoneWeight1>.Copy(fw, 0, weights, 0, fw.Length);
                if (cw.Length > 0) NativeArray<BoneWeight1>.Copy(cw, 0, weights, fw.Length, cw.Length);
                WriteBoneWeights(mesh, counts, weights);
            }
            mesh.subMeshCount = face.subMeshCount + 1;
            for (int s = 0; s < face.subMeshCount && s < drawnSlots; s++) mesh.SetIndices(face.GetIndices(s), face.GetTopology(s), s, false);
            var capTris = cap.GetTriangles(0);
            for (int i = 0; i < capTris.Length; i++) capTris[i] += n;
            mesh.SetTriangles(capTris, face.subMeshCount, false);

            // Every face shape key, extended by the lid's deltas of the same name (zero when the lid does not move).
            var dv = new Vector3[n]; var dn = new Vector3[n]; var dt = new Vector3[n];
            var cv = new Vector3[m]; var cn = new Vector3[m]; var ct = new Vector3[m];
            var ov = new Vector3[total]; var on = new Vector3[total]; var ot = new Vector3[total];
            for (int s = 0; s < face.blendShapeCount; s++)
            {
                string name = face.GetBlendShapeName(s);
                int capIndex = cap.GetBlendShapeIndex(name);
                int frames = face.GetBlendShapeFrameCount(s);
                for (int f = 0; f < frames; f++)
                {
                    face.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    Array.Copy(dv, ov, n); Array.Copy(dn, on, n); Array.Copy(dt, ot, n);
                    if (capIndex >= 0 && f < cap.GetBlendShapeFrameCount(capIndex))
                    {
                        cap.GetBlendShapeFrameVertices(capIndex, f, cv, cn, ct);
                        Array.Copy(cv, 0, ov, n, m); Array.Copy(cn, 0, on, n, m); Array.Copy(ct, 0, ot, n, m);
                    }
                    else { Array.Clear(ov, n, m); Array.Clear(on, n, m); Array.Clear(ot, n, m); }
                    mesh.AddBlendShapeFrame(name, face.GetBlendShapeFrameWeight(s, f), ov, on, ot);
                }
            }
            mesh.bounds = face.bounds;
            return mesh;
        }

        //------------------------------------------------------------------------------------------
        // Geometry helpers

        public static Vector3 NewellNormal(IList<Vector3> p)
        {
            Vector3 n = Vector3.zero;
            for (int i = 0; i < p.Count; i++)
            {
                var a = p[i]; var b = p[(i + 1) % p.Count];
                n.x += (a.y - b.y) * (a.z + b.z);
                n.y += (a.z - b.z) * (a.x + b.x);
                n.z += (a.x - b.x) * (a.y + b.y);
            }
            return n;
        }

        static void Basis(Vector3 n, out Vector3 u, out Vector3 w)
        {
            u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            w = Vector3.Cross(n, u);
        }

        static float Cross(Vector2 o, Vector2 a, Vector2 b) { return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x); }

        internal struct Tri { public int a, b, c; }

        /// <summary>Ear clipping of a simple polygon (either winding). Corners up to the area "flat" are not ears. Returns corner indices.</summary>
        internal static List<Tri> EarClip(Vector2[] p, float flat = 1e-12f)
        {
            int n = p.Length;
            var result = new List<Tri>();
            var idx = new List<int>(n);
            for (int i = 0; i < n; i++) idx.Add(i);
            float area = 0f;
            for (int i = 0; i < n; i++) { var a = p[i]; var b = p[(i + 1) % n]; area += a.x * b.y - b.x * a.y; }
            if (area < 0f) idx.Reverse();      // work counter clockwise
            int guard = 0;
            while (idx.Count > 3 && guard++ < n * n + 10)
            {
                bool clipped = false;
                for (int k = 0; k < idx.Count; k++)
                {
                    int i0 = idx[(k + idx.Count - 1) % idx.Count], i1 = idx[k], i2 = idx[(k + 1) % idx.Count];
                    if (Cross(p[i0], p[i1], p[i2]) <= flat) continue;     // reflex or flat
                    bool inside = false;
                    for (int j = 0; j < idx.Count && !inside; j++)
                    {
                        int q = idx[j];
                        if (q == i0 || q == i1 || q == i2) continue;
                        if (PointInTri(p[q], p[i0], p[i1], p[i2])) inside = true;
                    }
                    if (inside) continue;
                    result.Add(new Tri { a = i0, b = i1, c = i2 });
                    idx.RemoveAt(k);
                    clipped = true;
                    break;
                }
                if (!clipped)
                {
                    // Degenerate (self touching / collinear) rest: fan it, better than a hole.
                    for (int k = 1; k + 1 < idx.Count; k++) result.Add(new Tri { a = idx[0], b = idx[k], c = idx[k + 1] });
                    return result;
                }
            }
            if (idx.Count == 3) result.Add(new Tri { a = idx[0], b = idx[1], c = idx[2] });
            return result;
        }

        static bool PointInTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(a, b, p), d2 = Cross(b, c, p), d3 = Cross(c, a, p);
            return d1 >= 0f && d2 >= 0f && d3 >= 0f;
        }

        static float DistanceToPolygon(Vector2 x, Vector2[] p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < p.Length; i++)
            {
                var a = p[i]; var b = p[(i + 1) % p.Length];
                var ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(x - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-20f));
                best = Mathf.Min(best, (a + ab * t - x).magnitude);
            }
            return best;
        }

    }
}
