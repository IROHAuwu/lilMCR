using System;
using System.Collections.Generic;
using UnityEngine;

namespace liltoon_MCR.NeckSeam
{
    internal struct NeckSeed
    {
        public Vector3 Point;
        public Vector2 OtherUV, OwnUV;
        public Vector3 OtherNormal, OwnNormal;
        public int OtherA, OtherB, OtherC, OwnA, OwnB, OwnC;
        public Vector2 OtherW, OwnW;
    }

    internal sealed class NeckField
    {
        public Mesh Mesh;
        public Renderer DisplayRenderer;
        public Mesh DisplayMesh;
        public int Slot;
        public Vector3[] Positions, Normals;
        public Vector2[] UV;
        public int[] Triangles;
        public float[] Distance;
        public float[] Amount;          // how strongly each vertex takes the other side: 1 on the seam, fading to 0
        public int[] Origin;
        public int[] Spot;
        public NeckSeed[] Seeds;
        public float Decay, Limit, Tolerance, NeckRadius;
        public int ContactFaces;
        internal NeckSpread Spreader;

        public bool Reached(int v) => Origin[v] >= 0 && Distance[v] < Limit;

        // Values given on the seam, carried over the surface the same way Amount is (see NeckSpread).
        internal Vector4[] Spread(Vector4[] seedValues)
        {
            var bySpot = Spreader.Solve(seedValues);
            var result = new Vector4[Positions.Length];
            for (int v = 0; v < result.Length; v++) result[v] = bySpot[Spot[v]];
            return result;
        }
    }

    // Screened diffusion over the mesh surface. Seam vertices are held at the seam values; where the surface
    // continues into another material, and at the edge of the working region, the change is held at zero;
    // in between every vertex solves  (A_i + l^2 * sum_j w_ij) u_i - l^2 * sum_j w_ij u_j = 0
    // with cotangent weights w and lumped vertex areas A. Away from the seam the result fades like exp(-d / l)
    // along the actual surface, and since what spreads is a correction rather than a replacement color,
    // texture detail near the seam is kept.
    internal sealed class NeckSpread
    {
        readonly int spots;
        readonly int[] freeList;
        readonly float[] b, r, z, p, q;
        readonly int[] seedOf;          // per spot: seed index when held at a seam value, -1 otherwise
        readonly bool[] free;
        readonly int[] start, nbr;      // CSR adjacency of free spots
        readonly float[] wgt, diag;
        readonly float k;

        internal NeckSpread(Vector3[] pos, int[] corners, bool[] inside, bool[] zero, int[] seedOf, float decay)
        {
            spots = pos.Length;
            this.seedOf = seedOf;
            k = decay * decay;
            var area = new float[spots];
            var edges = new Dictionary<long, float>();
            for (int f = 0; f + 2 < corners.Length; f += 3)
            {
                int a = corners[f], b = corners[f + 1], c = corners[f + 2];
                if (!inside[a] || !inside[b] || !inside[c]) continue;
                Vector3 pa = pos[a], pb = pos[b], pc = pos[c];
                float twice = Vector3.Cross(pb - pa, pc - pa).magnitude;
                if (twice <= 1e-14f) continue;
                area[a] += twice / 6f; area[b] += twice / 6f; area[c] += twice / 6f;
                Add(edges, b, c, .5f * Vector3.Dot(pb - pa, pc - pa) / twice);
                Add(edges, a, c, .5f * Vector3.Dot(pa - pb, pc - pb) / twice);
                Add(edges, a, b, .5f * Vector3.Dot(pa - pc, pb - pc) / twice);
            }
            free = new bool[spots];
            for (int s = 0; s < spots; s++) free[s] = inside[s] && !zero[s] && seedOf[s] < 0;
            int freeCount = 0;
            for (int s = 0; s < spots; s++) if (free[s]) freeCount++;
            freeList = new int[freeCount];
            for (int s = 0, i = 0; s < spots; s++) if (free[s]) freeList[i++] = s;
            b = new float[spots];
            r = new float[spots];
            z = new float[spots];
            p = new float[spots];
            q = new float[spots];
            var lists = new List<KeyValuePair<int, float>>[spots];
            diag = new float[spots];
            foreach (var e in edges)
            {
                int a = (int)(e.Key >> 32), b = (int)(e.Key & 0xffffffff);
                float w = Mathf.Max(e.Value, 0f);
                if (w <= 0f) continue;
                if (free[a]) { (lists[a] ?? (lists[a] = new List<KeyValuePair<int, float>>(8))).Add(new KeyValuePair<int, float>(b, w)); diag[a] += k * w; }
                if (free[b]) { (lists[b] ?? (lists[b] = new List<KeyValuePair<int, float>>(8))).Add(new KeyValuePair<int, float>(a, w)); diag[b] += k * w; }
            }
            start = new int[spots + 1];
            int total = 0;
            for (int s = 0; s < spots; s++) { start[s] = total; if (free[s] && lists[s] != null) total += lists[s].Count; diag[s] += area[s]; }
            start[spots] = total;
            nbr = new int[total];
            wgt = new float[total];
            for (int s = 0; s < spots; s++)
            {
                if (!free[s] || lists[s] == null) continue;
                int at = start[s];
                foreach (var pair in lists[s]) { nbr[at] = pair.Key; wgt[at] = k * pair.Value; at++; }
            }
        }

        static void Add(Dictionary<long, float> edges, int a, int b, float w)
        {
            if (a > b) { int t = a; a = b; b = t; }
            long key = ((long)a << 32) | (uint)b;
            edges.TryGetValue(key, out float old);
            edges[key] = old + w;
        }

        internal Vector4[] Solve(Vector4[] seedValues)
        {
            var result = new Vector4[spots];
            for (int s = 0; s < spots; s++) if (seedOf[s] >= 0) result[s] = seedValues[seedOf[s]];
            for (int c = 0; c < 4; c++)
            {
                bool any = false;
                foreach (var v in seedValues) if (v[c] != 0f) { any = true; break; }
                if (!any) continue;
                var x = new float[spots];
                for (int s = 0; s < spots; s++) x[s] = seedOf[s] >= 0 ? seedValues[seedOf[s]][c] : 0f;
                Conjugate(x);
                foreach (int s in freeList) result[s][c] = x[s];
            }
            return result;
        }

        // Jacobi-preconditioned conjugate gradients on the free spots; held spots stay at their values in x.
        void Conjugate(float[] x)
        {
            double rz = 0, bb = 0;
            foreach (int s in freeList)
            {
                float held = 0f;
                for (int i = start[s]; i < start[s + 1]; i++) if (!free[nbr[i]]) held += wgt[i] * x[nbr[i]];
                b[s] = held;
                x[s] = 0f;
                r[s] = held;
                z[s] = r[s] / diag[s];
                p[s] = z[s];
                rz += r[s] * z[s];
                bb += held * held;
            }
            if (bb <= 1e-24) return;
            for (int it = 0; it < 600; it++)
            {
                double pq = 0;
                foreach (int s in freeList)
                {
                    float v = diag[s] * p[s];
                    for (int i = start[s]; i < start[s + 1]; i++) if (free[nbr[i]]) v -= wgt[i] * p[nbr[i]];
                    q[s] = v;
                    pq += p[s] * v;
                }
                if (pq <= 0) break;
                float alpha = (float)(rz / pq);
                double rr = 0, rzNext = 0;
                foreach (int s in freeList)
                {
                    x[s] += alpha * p[s];
                    r[s] -= alpha * q[s];
                    z[s] = r[s] / diag[s];
                    rr += r[s] * r[s];
                    rzNext += r[s] * z[s];
                }
                if (rr <= 1e-12 * bb) break;
                float beta = (float)(rzNext / rz);
                rz = rzNext;
                foreach (int s in freeList) p[s] = z[s] + beta * p[s];
            }
        }
    }

    internal static class NeckGeometry
    {
        struct Face
        {
            public int A, B, C;
            public Bounds Box;
            public int Index(int i) => i == 0 ? A : i == 1 ? B : C;
        }

        sealed class Surface
        {
            public Vector3[] Points, Normals;
            public Vector2[] UV;
            public int[] Slot;
            public Face[] Near;
            public int[] Spot;
            public int SpotCount;
            public bool[] SharedSpot;
            public Renderer DisplayRenderer;
            public Mesh DisplayMesh;
        }

        static string Msg(string zh, string en, string ja, string ko) => NeckText.Pick(zh, en, ja, ko);

        static Surface Read(SkinnedMeshRenderer renderer, int slot, Vector3 center, float cutoff)
        {
            var origMesh = NeckLive.OriginalMesh(renderer);
            if (!renderer || !origMesh)
                throw new InvalidOperationException(Msg("請指定有網格的 Renderer。", "Assign renderers with meshes.",
                    "メッシュを持つレンダラーを指定してください。", "메시가 있는 렌더러를 지정하세요."));
            if (slot < 0 || slot >= origMesh.subMeshCount || origMesh.GetTopology(slot) != MeshTopology.Triangles)
                throw new InvalidOperationException(Msg("所選材質槽沒有對應的三角形子網格。", "The selected material slot has no triangle submesh.",
                    "選択したマテリアルスロットに三角形のサブメッシュがありません。", "선택한 머티리얼 슬롯에 삼각형 서브메시가 없습니다."));

            SkinnedMeshRenderer geomRenderer = renderer;
            Mesh geomMesh = origMesh;
            if (MacaronCore.TryResolvePreviewGeometry(renderer, origMesh, out var targetR, out var targetMesh, allowAppendedVertices: true)
                && targetR is SkinnedMeshRenderer targetSmr && targetMesh != null)
            {
                geomRenderer = targetSmr;
                geomMesh = targetMesh;
            }

            if (geomRenderer != renderer && TryBakeSurface(geomRenderer, origMesh, geomMesh, slot, center, cutoff, allowFallback: true, out var proxySurface))
                return proxySurface;

            TryBakeSurface(renderer, origMesh, origMesh, slot, center, cutoff, allowFallback: false, out var origSurface);
            return origSurface;
        }

        static bool TryBakeSurface(SkinnedMeshRenderer geomRenderer, Mesh origMesh, Mesh geomMesh, int slot,
            Vector3 center, float cutoff, bool allowFallback, out Surface surface)
        {
            surface = null;
            int origVertCount = origMesh.vertexCount;
            int origSubCount = origMesh.subMeshCount;
            var baked = new Mesh();
            try
            {
                geomRenderer.BakeMesh(baked, false);
                var points = baked.vertices;
                var normals = baked.normals;
                var uv = baked.uv;
                if (points.Length < origVertCount || baked.subMeshCount < origSubCount
                    || baked.GetTopology(slot) != MeshTopology.Triangles)
                {
                    if (allowFallback) return false;
                    throw new InvalidOperationException(Msg("所選材質槽沒有對應的三角形子網格。", "The selected material slot has no triangle submesh.",
                        "選択したマテリアルスロットに三角形のサブメッシュがありません。", "선택한 머티리얼 슬롯에 삼각형 서브메시가 없습니다."));
                }
                if (uv.Length != points.Length)
                {
                    if (allowFallback) return false;
                    throw new InvalidOperationException(Msg("網格「" + origMesh.name + "」缺少完整的 UV0。", "Mesh \"" + origMesh.name + "\" needs UV0 on every vertex.",
                        "メッシュ「" + origMesh.name + "」の各頂点に UV0 が必要です。", "메시 \"" + origMesh.name + "\"의 모든 정점에 UV0가 필요합니다."));
                }

                // Read original submeshes only so appended preview submeshes (e.g. EyeCap lid) never affect indices or SharedSpot.
                var subTris = new int[origSubCount][];
                bool trimToOrig = points.Length > origVertCount;
                for (int sub = 0; sub < origSubCount; ++sub)
                {
                    if (baked.GetTopology(sub) != MeshTopology.Triangles) continue;
                    var tris = baked.GetTriangles(sub);
                    if (trimToOrig)
                    {
                        for (int i = 0; i < tris.Length; ++i)
                        {
                            if ((uint)tris[i] >= (uint)origVertCount) return false;
                        }
                    }
                    subTris[sub] = tris;
                }

                if (normals.Length != points.Length) normals = new Vector3[points.Length];
                if (trimToOrig)
                {
                    Array.Resize(ref points, origVertCount);
                    Array.Resize(ref normals, origVertCount);
                    Array.Resize(ref uv, origVertCount);
                }

                var matrix = Matrix4x4.TRS(geomRenderer.transform.position, geomRenderer.transform.rotation, Vector3.one);
                var normalMatrix = matrix.inverse.transpose;
                for (int i = 0; i < points.Length; ++i)
                {
                    points[i] = matrix.MultiplyPoint3x4(points[i]);
                    normals[i] = normalMatrix.MultiplyVector(normals[i]).normalized;
                }

                var rest = origMesh.isReadable ? origMesh.vertices : null;
                if (rest == null || rest.Length != points.Length) rest = points;
                var spot = new int[points.Length];
                var lookup = new Dictionary<Vector3, int>(points.Length);
                for (int i = 0; i < points.Length; ++i)
                {
                    if (!lookup.TryGetValue(rest[i], out int s)) { s = lookup.Count; lookup.Add(rest[i], s); }
                    spot[i] = s;
                }

                var indices = subTris[slot];
                var kept = new List<int>(indices.Length);
                var near = new List<Face>();
                var inSlot = new bool[lookup.Count];
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                    if (normal.sqrMagnitude <= 1e-24f) continue;
                    kept.Add(a); kept.Add(b); kept.Add(c);
                    inSlot[spot[a]] = inSlot[spot[b]] = inSlot[spot[c]] = true;
                    var box = new Bounds(points[a], Vector3.zero);
                    box.Encapsulate(points[b]);
                    box.Encapsulate(points[c]);
                    if (BoxDistanceSquared(box, center) <= cutoff * cutoff)
                        near.Add(new Face { A = a, B = b, C = c, Box = box });
                }
                var shared2 = new bool[lookup.Count];
                for (int sub = 0; sub < origSubCount; ++sub)
                {
                    if (sub == slot || subTris[sub] == null) continue;
                    foreach (int v in subTris[sub])
                        if (inSlot[spot[v]]) shared2[spot[v]] = true;
                }
                surface = new Surface
                {
                    Points = points, Normals = normals, UV = uv, Slot = kept.ToArray(),
                    Near = near.ToArray(), Spot = spot, SpotCount = lookup.Count, SharedSpot = shared2,
                    DisplayRenderer = geomRenderer, DisplayMesh = geomMesh
                };
                return true;
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); }
        }

        sealed class Node
        {
            public Bounds Box;
            public int Start, Count;
            public Node Left, Right;
        }

        static float BoxDistanceSquared(Bounds box, Vector3 point)
        {
            var gap = Vector3.Max(Vector3.zero, Vector3.Max(box.min - point, point - box.max));
            return gap.sqrMagnitude;
        }

        sealed class ByCenter : IComparer<Face>
        {
            readonly int axis;
            public ByCenter(int axis) { this.axis = axis; }
            public int Compare(Face x, Face y) => x.Box.center[axis].CompareTo(y.Box.center[axis]);
        }
        static readonly ByCenter[] Axes = { new ByCenter(0), new ByCenter(1), new ByCenter(2) };

        static Node Build(Face[] faces, int start, int count)
        {
            var node = new Node { Box = faces[start].Box, Start = start, Count = count };
            for (int i = start + 1; i < start + count; ++i) node.Box.Encapsulate(faces[i].Box);
            if (count <= 8) return node;
            var extent = node.Box.size;
            int axis = extent.x >= extent.y ? 0 : 1;
            if (extent.z > extent[axis]) axis = 2;
            Array.Sort(faces, start, count, Axes[axis]);
            int half = count / 2;
            node.Left = Build(faces, start, half);
            node.Right = Build(faces, start + half, count - half);
            return node;
        }

        internal static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector2 uvw)
        {
            var ab = b - a;
            var ac = c - a;
            var n = Vector3.Cross(ab, ac);
            float inverse = 1f / n.sqrMagnitude;
            uvw = new Vector2(Vector3.Dot(Vector3.Cross(p - a, ac), n) * inverse,
                Vector3.Dot(Vector3.Cross(ab, p - a), n) * inverse);
            if (uvw.x >= 0f && uvw.y >= 0f && uvw.x + uvw.y <= 1f)
                return a + ab * uvw.x + ac * uvw.y;
            float u = SegmentT(p, a, b), v = SegmentT(p, b, c), w = SegmentT(p, a, c);
            var pab = a + ab * u;
            var pbc = b + (c - b) * v;
            var pac = a + ac * w;
            float dab = (p - pab).sqrMagnitude, dbc = (p - pbc).sqrMagnitude, dac = (p - pac).sqrMagnitude;
            if (dab <= dbc && dab <= dac) { uvw = new Vector2(u, 0); return pab; }
            if (dbc <= dac) { uvw = new Vector2(1f - v, v); return pbc; }
            uvw = new Vector2(0, w);
            return pac;
        }

        static float SegmentT(Vector3 p, Vector3 a, Vector3 b)
        {
            var d = b - a;
            return d.sqrMagnitude > 0 ? Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude) : 0;
        }

        static Vector2 Mix(Vector2[] v, int a, int b, int c, Vector2 w) => v[a] * (1f - w.x - w.y) + v[b] * w.x + v[c] * w.y;
        static Vector3 Mix(Vector3[] v, int a, int b, int c, Vector2 w) => v[a] * (1f - w.x - w.y) + v[b] * w.x + v[c] * w.y;

        sealed class ContactScan
        {
            public Surface Other, Own;
            public float Radius, Gap, Limit;
            public Vector3 Center;
            public float[] Start;
            public NeckSeed[] Seed;
            public int Faces;
            readonly List<Vector3> witnesses = new List<Vector3>(24);
            readonly Vector3[] src = new Vector3[3], dst = new Vector3[3];
            Face current, partner;

            public void Scan(Face face, Node tree)
            {
                if (BoxDistanceSquared(face.Box, Center) > Radius * Radius) return;
                current = face;
                for (int i = 0; i < 3; ++i) dst[i] = Own.Points[face.Index(i)];
                var region = face.Box;
                region.Expand(2f * Gap);
                if (Visit(tree, region)) ++Faces;
            }

            bool Visit(Node node, Bounds region)
            {
                if (!node.Box.Intersects(region)) return false;
                if (node.Left != null)
                {
                    bool left = Visit(node.Left, region);
                    return Visit(node.Right, region) || left;
                }
                bool touched = false;
                for (int i = node.Start; i < node.Start + node.Count; ++i)
                {
                    var f = Other.Near[i];
                    if (f.Box.Intersects(region) && Pair(f)) touched = true;
                }
                return touched;
            }

            void Witness(Vector3 onOwn, Vector3 onOther)
            {
                if ((onOwn - onOther).sqrMagnitude > Gap * Gap) return;
                foreach (var w in witnesses)
                    if ((w - onOwn).sqrMagnitude < 1e-14f) return;
                witnesses.Add(onOwn);
            }

            void Pierce(Vector3 a, Vector3 b, Vector3[] face)
            {
                var normal = Vector3.Cross(face[1] - face[0], face[2] - face[0]);
                float x = Vector3.Dot(a - face[0], normal), y = Vector3.Dot(b - face[0], normal);
                if ((x > 0 && y > 0) || (x < 0 && y < 0) || x == y) return;
                var p = a + (b - a) * (x / (x - y));
                var q = Closest(p, face[0], face[1], face[2], out _);
                if (face == src) Witness(p, q); else Witness(q, p);
            }

            void Edges(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                var u = b - a;
                var v = d - c;
                var normal = Vector3.Cross(u, v);
                float denom = normal.sqrMagnitude;
                if (denom <= 1e-12f * u.sqrMagnitude * v.sqrMagnitude) return;
                var delta = c - a;
                float t = Vector3.Dot(Vector3.Cross(delta, v), normal) / denom;
                float s = Vector3.Dot(Vector3.Cross(delta, u), normal) / denom;
                if (t >= 0 && t <= 1 && s >= 0 && s <= 1) Witness(a + t * u, c + s * v);
            }

            bool Pair(Face other)
            {
                partner = other;
                witnesses.Clear();
                for (int i = 0; i < 3; ++i) src[i] = Other.Points[other.Index(i)];
                for (int i = 0; i < 3; ++i)
                {
                    int j = (i + 1) % 3;
                    Witness(dst[i], Closest(dst[i], src[0], src[1], src[2], out _));
                    Witness(Closest(src[i], dst[0], dst[1], dst[2], out _), src[i]);
                    Pierce(dst[i], dst[j], src);
                    Pierce(src[i], src[j], dst);
                    for (int k = 0; k < 3; ++k) Edges(dst[i], dst[j], src[k], src[(k + 1) % 3]);
                }
                bool touched = false;
                for (int i = 0; i < witnesses.Count; ++i)
                    for (int j = i; j < witnesses.Count; ++j)
                        if (Segment(witnesses[i], witnesses[j])) touched = true;
                return touched;
            }

            bool Segment(Vector3 a, Vector3 b)
            {
                var ab = b - a;
                float length = ab.magnitude;
                if (length > 1e-8f)
                {
                    var axis = ab / length;
                    float s = Vector3.Dot(Center - a, axis);
                    float room = Radius * Radius - ((Center - a) - s * axis).sqrMagnitude;
                    if (room < 0) return false;
                    float span = Mathf.Sqrt(room);
                    float lo = Mathf.Max(0f, s - span), hi = Mathf.Min(length, s + span);
                    if (lo > hi) return false;
                    b = a + hi * axis;
                    a += lo * axis;
                }
                else if ((a - Center).sqrMagnitude > Radius * Radius) return false;
                for (int i = 0; i < 3; ++i)
                {
                    int v = current.Index(i);
                    var seam = a + (b - a) * SegmentT(dst[i], a, b);
                    float d = Vector3.Distance(seam, dst[i]);
                    if (d >= Limit || d >= Start[v]) continue;
                    Start[v] = d;
                    Closest(seam, src[0], src[1], src[2], out var far);
                    Closest(seam, dst[0], dst[1], dst[2], out var own);
                    Seed[v] = new NeckSeed
                    {
                        Point = seam,
                        OtherUV = Mix(Other.UV, partner.A, partner.B, partner.C, far),
                        OtherNormal = Mix(Other.Normals, partner.A, partner.B, partner.C, far).normalized,
                        OwnUV = Mix(Own.UV, current.A, current.B, current.C, own),
                        OwnNormal = Mix(Own.Normals, current.A, current.B, current.C, own).normalized,
                        OtherA = partner.A, OtherB = partner.B, OtherC = partner.C, OtherW = far,
                        OwnA = current.A, OwnB = current.B, OwnC = current.C, OwnW = own,
                    };
                }
                return true;
            }
        }

        internal static float Flatten(Vector3 target, Vector3 p, float dp, Vector3 q, float dq)
        {
            if (dp <= 1e-9f || dq <= 1e-9f) return float.PositiveInfinity;
            float pq = (q - p).magnitude, pt = (target - p).magnitude, qt = (target - q).magnitude;
            if (pq < 1e-9f || pt < 1e-9f || qt < 1e-9f) return float.PositiveInfinity;
            float behindP = AngleFromSides(dp, pq, dq), behindQ = AngleFromSides(dq, pq, dp);
            if (float.IsNaN(behindP) || float.IsNaN(behindQ)) return float.PositiveInfinity;
            float aheadP = Vector3.Angle(q - p, target - p) * Mathf.Deg2Rad;
            float aheadQ = Vector3.Angle(p - q, target - q) * Mathf.Deg2Rad;
            float openP = behindP + aheadP;
            if (openP >= Mathf.PI || behindQ + aheadQ >= Mathf.PI) return float.PositiveInfinity;
            float squared = dp * dp + pt * pt - 2f * dp * pt * Mathf.Cos(openP);
            return squared > 0f ? Mathf.Sqrt(squared) : 0f;
        }

        static float AngleFromSides(float adjacent, float shared, float opposite)
        {
            float cos = (adjacent * adjacent + shared * shared - opposite * opposite) / (2f * adjacent * shared);
            return Mathf.Abs(cos) > 1f + 1e-3f ? float.NaN : Mathf.Acos(Mathf.Clamp(cos, -1f, 1f));
        }

        sealed class Wave
        {
            readonly Vector3[] at;
            readonly int[] corners;
            readonly List<int>[] edges, faces;
            readonly float[] dist;
            readonly int[] from;
            readonly bool[] settled;
            readonly float limit;
            readonly SortedSet<(float, int)> front = new SortedSet<(float, int)>();

            internal Wave(Vector3[] at, int[] corners, float[] dist, int[] from, float limit)
            {
                this.at = at; this.corners = corners; this.dist = dist; this.from = from; this.limit = limit;
                int n = at.Length;
                edges = new List<int>[n];
                faces = new List<int>[n];
                settled = new bool[n];
                for (int f = 0; f < corners.Length / 3; f++)
                    for (int k = 0; k < 3; k++)
                    {
                        int x = corners[f * 3 + k], y = corners[f * 3 + (k + 1) % 3];
                        Join(x, y); Join(y, x);
                        (faces[x] ?? (faces[x] = new List<int>(6))).Add(f);
                    }
                for (int s = 0; s < n; s++) if (from[s] >= 0) front.Add((dist[s], s));
            }

            internal List<int>[] Edges => edges;

            void Join(int x, int y)
            {
                var list = edges[x] ?? (edges[x] = new List<int>(6));
                if (!list.Contains(y)) list.Add(y);
            }

            void Relax(int s, float d, int origin)
            {
                if (settled[s] || !(d < dist[s])) return;
                if (dist[s] < limit) front.Remove((dist[s], s));
                dist[s] = d;
                from[s] = origin;
                front.Add((d, s));
            }

            internal void Run()
            {
                while (front.Count > 0)
                {
                    var (d, s) = front.Min;
                    front.Remove(front.Min);
                    if (settled[s]) continue;
                    settled[s] = true;
                    int origin = from[s];
                    if (edges[s] != null)
                        foreach (int n in edges[s]) Relax(n, d + Vector3.Distance(at[s], at[n]), origin);
                    if (faces[s] == null) continue;
                    foreach (int f in faces[s])
                    {
                        int k = corners[f * 3] == s ? 0 : corners[f * 3 + 1] == s ? 1 : 2;
                        int p = corners[f * 3 + (k + 1) % 3], q = corners[f * 3 + (k + 2) % 3];
                        if (settled[p]) Relax(q, Flatten(at[q], at[s], d, at[p], dist[p]), origin);
                        if (settled[q]) Relax(p, Flatten(at[p], at[s], d, at[q], dist[q]), origin);
                    }
                }
            }
        }

        internal const float DecayPerRadius = .22f;

        // Contact tolerance follows the mesh: a third of the typical edge length near the neck, so dense and
        // coarse avatars both find their seam without a setting.
        static float TypicalEdge(Surface a, Surface b)
        {
            var lengths = new List<float>();
            foreach (var s in new[] { a, b })
                for (int i = 0; i < s.Near.Length; i += Mathf.Max(1, s.Near.Length / 2000))
                {
                    var f = s.Near[i];
                    lengths.Add(Vector3.Distance(s.Points[f.A], s.Points[f.B]));
                    lengths.Add(Vector3.Distance(s.Points[f.B], s.Points[f.C]));
                }
            if (lengths.Count == 0) return .005f;
            lengths.Sort();
            return lengths[lengths.Count / 2];
        }

        // Neck size from the seam ring itself: mean distance of the seam points from their center.
        static float RingRadius(List<NeckSeed> seeds)
        {
            Vector3 c = Vector3.zero;
            foreach (var s in seeds) c += s.Point;
            c /= seeds.Count;
            float r = 0f;
            foreach (var s in seeds) r += Vector3.Distance(s.Point, c);
            return r / seeds.Count;
        }

        internal static NeckField Measure(SkinnedMeshRenderer receiver, int receiverSlot, SkinnedMeshRenderer other, int otherSlot,
            Vector3 center, float radius, float width)
        {
            if (!(radius > 0 && width > 0) || float.IsInfinity(radius + width))
                throw new InvalidOperationException(Msg("搜尋半徑與融合寬度必須是有限的正值。",
                    "Search radius and blend width must be finite and positive.",
                    "検索半径となじませ幅には有限の正の値を指定してください。", "검색 반경과 혼합 폭은 유한한 양수여야 합니다."));
            if (receiver == other && receiverSlot == otherSlot)
                throw new InvalidOperationException(Msg("請選擇不同的網格或材質槽。", "Select different meshes or material slots.",
                    "異なるメッシュまたはマテリアルスロットを選択してください。", "서로 다른 메시 또는 머티리얼 슬롯을 선택하세요."));
            var far = Read(other, otherSlot, center, radius * 1.1f);
            var own = Read(receiver, receiverSlot, center, radius * 1.1f);
            if (far.Near.Length == 0 || own.Near.Length == 0)
                throw new InvalidOperationException(Msg("搜尋範圍內沒有找到所選材質槽的網格。", "No faces from the selected slots lie within the search region.",
                    "検索範囲内に選択したスロットのポリゴンがありません。", "검색 범위에 선택한 슬롯의 면이 없습니다."));

            float edgeLength = TypicalEdge(far, own);
            float tolerance = Mathf.Clamp(edgeLength / 3f, .0002f, .003f);
            int count = own.Points.Length;
            var scan = new ContactScan
            {
                Other = far, Own = own, Center = center, Radius = radius, Gap = tolerance, Limit = edgeLength * 3f + tolerance,
                Start = new float[count], Seed = new NeckSeed[count]
            };
            for (int i = 0; i < count; ++i) scan.Start[i] = float.PositiveInfinity;
            var tree = Build(far.Near, 0, far.Near.Length);
            foreach (var f in own.Near) scan.Scan(f, tree);
            if (scan.Faces == 0)
                throw new InvalidOperationException(Msg("所選表面在搜尋範圍內沒有接觸。請檢查頸部定位與材質槽。",
                    "No contact found. Check the neck anchor and material slots.",
                    "接触が見つかりません。首の基準とマテリアルスロットを確認してください。", "접촉이 없습니다. 목 기준점과 머티리얼 슬롯을 확인하세요."));

            int spots = own.SpotCount;
            var seeds = new List<NeckSeed>();
            var seedOfSpot = new int[spots];
            var startOfSpot = new float[spots];
            var spotPos = new Vector3[spots];
            for (int s = 0; s < spots; ++s) { seedOfSpot[s] = -1; startOfSpot[s] = float.PositiveInfinity; }
            for (int v = 0; v < count; ++v)
            {
                int s = own.Spot[v];
                spotPos[s] = own.Points[v];
                if (!(scan.Start[v] < startOfSpot[s])) continue;
                startOfSpot[s] = scan.Start[v];
                if (seedOfSpot[s] < 0) { seedOfSpot[s] = seeds.Count; seeds.Add(scan.Seed[v]); }
                else seeds[seedOfSpot[s]] = scan.Seed[v];
            }
            if (seeds.Count == 0)
                throw new InvalidOperationException(Msg("接縫附近沒有可用的頂點。", "No vertex lies near the seam.",
                    "境界の近くに頂点がありません。", "경계 근처에 정점이 없습니다."));

            float neck = RingRadius(seeds);
            float decay = Mathf.Max(width * DecayPerRadius * neck, edgeLength * 1.5f);
            float limit = decay * 4f;
            var dist = new float[spots];
            var origin = new int[spots];
            for (int s = 0; s < spots; ++s)
            {
                origin[s] = seedOfSpot[s];
                dist[s] = seedOfSpot[s] >= 0 ? Mathf.Min(startOfSpot[s], limit * .5f) : limit;
            }

            var corners = new List<int>(own.Slot.Length);
            for (int i = 0; i < own.Slot.Length; i += 3)
            {
                int a = own.Spot[own.Slot[i]], b = own.Spot[own.Slot[i + 1]], c = own.Spot[own.Slot[i + 2]];
                if (a != b && b != c && a != c) { corners.Add(a); corners.Add(b); corners.Add(c); }
            }
            var cornerArray = corners.ToArray();
            var wave = new Wave(spotPos, cornerArray, dist, origin, limit);
            wave.Run();
            var links = wave.Edges;

            // Working region: spots the wave reached. Held at zero: its rim, and spots shared with another material.
            var inside = new bool[spots];
            for (int s = 0; s < spots; ++s) inside[s] = origin[s] >= 0 && dist[s] < limit;
            var zero = new bool[spots];
            for (int s = 0; s < spots; ++s)
            {
                if (!inside[s] || seedOfSpot[s] >= 0) continue;
                if (own.SharedSpot[s]) { zero[s] = true; continue; }
                if (links[s] != null) foreach (int n in links[s]) if (!inside[n]) { zero[s] = true; break; }
            }
            var spreader = new NeckSpread(spotPos, cornerArray, inside, zero, seedOfSpot, decay);
            var ones = new Vector4[seeds.Count];
            for (int i = 0; i < ones.Length; i++) ones[i] = new Vector4(1, 0, 0, 0);
            var amountOfSpot = spreader.Solve(ones);

            var field = new NeckField
            {
                Mesh = NeckLive.OriginalMesh(receiver),
                DisplayRenderer = own.DisplayRenderer,
                DisplayMesh = own.DisplayMesh,
                Slot = receiverSlot, Positions = own.Points, Normals = own.Normals,
                UV = own.UV, Triangles = own.Slot, Distance = new float[count], Amount = new float[count], Origin = new int[count], Spot = own.Spot,
                Seeds = seeds.ToArray(), Decay = decay, Limit = limit, Tolerance = tolerance, NeckRadius = neck,
                ContactFaces = scan.Faces, Spreader = spreader
            };
            for (int v = 0; v < count; ++v)
            {
                int s = own.Spot[v];
                field.Distance[v] = dist[s];
                field.Origin[v] = origin[s];
                field.Amount[v] = inside[s] ? Mathf.Clamp01(amountOfSpot[s].x) : 0f;
            }
            return field;
        }
    }
}
