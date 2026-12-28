using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Macaron.Hair
{
    /// <summary>UV islands, baked world positions and ray picking for the selection tools.</summary>
    internal sealed class FaceMeshCache
    {
        public Mesh source;
        public int[][] triangles;          // per sub mesh, vertex indices
        public int[][] islands;            // per sub mesh, island id per triangle
        public Vector2[] uv;
        public Vector3[] world;            // last baked world positions
        Mesh baked;
        Renderer lastTarget;
        Mesh lastMesh;
        int lastPreviewGeomRev = -1;
        Matrix4x4 lastMatrix;
        Matrix4x4[] lastBones;
        float[] lastBlends;
        Bounds worldBounds;
        bool hasBounds;

        public Bounds WorldBounds => worldBounds;
        public bool HasWorldBounds => hasBounds;

        public static FaceMeshCache Create(Mesh mesh)
        {
            var c = new FaceMeshCache { source = mesh, uv = mesh.uv };
            if (c.uv == null || c.uv.Length != mesh.vertexCount) c.uv = new Vector2[mesh.vertexCount];
            var positions = mesh.vertices;
            c.triangles = new int[mesh.subMeshCount][];
            c.islands = new int[mesh.subMeshCount][];
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                c.triangles[s] = mesh.GetTopology(s) == MeshTopology.Triangles ? mesh.GetTriangles(s) : new int[0];
                c.islands[s] = BuildIslands(c.triangles[s], c.uv, positions);
            }
            return c;
        }

        /// <summary>Triangles only (no islands, no UV): for hover overlays and hair picking.</summary>
        public static FaceMeshCache CreateLight(Mesh mesh)
        {
            var c = new FaceMeshCache { source = mesh };
            c.triangles = new int[mesh.subMeshCount][];
            for (int s = 0; s < mesh.subMeshCount; s++)
                c.triangles[s] = mesh.GetTopology(s) == MeshTopology.Triangles ? mesh.GetTriangles(s) : new int[0];
            return c;
        }

        static int Root(int[] parents, int a)
        {
            while (parents[a] != a) { parents[a] = parents[parents[a]]; a = parents[a]; }
            return a;
        }

        readonly struct PosUvKey : IEquatable<PosUvKey>
        {
            readonly float px, py, pz, ux, uy;
            public PosUvKey(Vector3 p, Vector2 uv)
            {
                px = p.x == 0f ? 0f : p.x; py = p.y == 0f ? 0f : p.y; pz = p.z == 0f ? 0f : p.z;
                ux = uv.x == 0f ? 0f : uv.x; uy = uv.y == 0f ? 0f : uv.y;
            }
            public bool Equals(PosUvKey o) { return px == o.px && py == o.py && pz == o.pz && ux == o.ux && uy == o.uy; }
            public override bool Equals(object obj) { return obj is PosUvKey o && Equals(o); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = px.GetHashCode();
                    h = h * 397 ^ py.GetHashCode(); h = h * 397 ^ pz.GetHashCode();
                    h = h * 397 ^ ux.GetHashCode(); h = h * 397 ^ uy.GetHashCode();
                    return h;
                }
            }
        }

        // Same rule as lilMCR's Mask Generator: triangles sharing an edge (matched by 3D position and UV0) are one
        // island, so hard-normal splits stay connected and separate parts touching only in UV do not merge.
        public static int[] BuildIslands(int[] tris, Vector2[] uv, Vector3[] pos)
        {
            int n = tris.Length / 3;
            var parents = new int[n];
            var points = new Dictionary<PosUvKey, int>();
            var edges = new Dictionary<ulong, int>(liltoon_MCR.MacaronEdgeKeyComparer.Instance);
            for (int i = 0; i < n; i++) parents[i] = i;
            for (int t = 0; t < n; t++) for (int e = 0; e < 3; e++)
            {
                int va = tris[t * 3 + e], vb = tris[t * 3 + (e + 1) % 3];
                var a = new PosUvKey(pos[va], uv[va]);
                var b = new PosUvKey(pos[vb], uv[vb]);
                if (!points.TryGetValue(a, out int ia)) { ia = points.Count; points.Add(a, ia); }
                if (!points.TryGetValue(b, out int ib)) { ib = points.Count; points.Add(b, ib); }
                if (ia == ib) continue;
                ulong key = ((ulong)(uint)Math.Min(ia, ib) << 32) | (uint)Math.Max(ia, ib);
                if (edges.TryGetValue(key, out int other)) parents[Root(parents, t)] = Root(parents, other);
                else edges.Add(key, t);
            }
            for (int i = 0; i < n; i++) parents[i] = Root(parents, i);
            return parents;
        }

        readonly List<Vector3> bakedVertsScratch = new List<Vector3>();

        void ResolveTarget(Renderer r, out Renderer target, out Mesh targetMesh)
        {
            if (islands == null)
            {
                target = liltoon_MCR.MacaronCore.ResolvePreviewRenderer(r) ?? r;
                targetMesh = liltoon_MCR.MacaronCore.GetRendererSharedMesh(target);
                if (targetMesh == null)
                {
                    target = r;
                    targetMesh = liltoon_MCR.MacaronCore.GetRendererSharedMesh(target) ?? source;
                }
                return;
            }

            liltoon_MCR.MacaronCore.TryResolvePreviewVertexGeometry(r, source, out target, out targetMesh, allowAppendedVertices: true);
            if (target == null || targetMesh == null)
            {
                target = r;
                targetMesh = source;
            }
        }

        static Bounds ComputeBounds(Vector3[] pts)
        {
            if (pts == null || pts.Length == 0) return default;
            Bounds b = new Bounds(pts[0], Vector3.zero);
            for (int i = 1; i < pts.Length; i++) b.Encapsulate(pts[i]);
            b.Expand(0.01f);
            return b;
        }

        public bool RefreshIfNeeded(Renderer r)
        {
            if (r == null) return false;
            ResolveTarget(r, out var target, out var targetMesh);
            if (target == null || targetMesh == null) return false;

            Matrix4x4 rMat = target.transform.localToWorldMatrix;
            int geomRev = liltoon_MCR.MacaronCore.PreviewGeometryRevision;
            bool changed = world == null || target != lastTarget || targetMesh != lastMesh || geomRev != lastPreviewGeomRev || rMat != lastMatrix
                || world.Length != targetMesh.vertexCount;

            if (!changed && target is SkinnedMeshRenderer smr)
            {
                Transform[] bones = smr.bones;
                int boneLen = bones != null ? bones.Length : 0;
                if (lastBones == null || lastBones.Length != boneLen) changed = true;
                else if (bones != null)
                {
                    for (int i = 0; i < bones.Length; i++)
                    {
                        Matrix4x4 bm = bones[i] != null ? bones[i].localToWorldMatrix : Matrix4x4.zero;
                        if (lastBones[i] != bm) { changed = true; break; }
                    }
                }
                if (!changed)
                {
                    int bsCount = targetMesh.blendShapeCount;
                    if (lastBlends == null || lastBlends.Length != bsCount) changed = true;
                    else
                    {
                        for (int i = 0; i < bsCount; i++)
                        {
                            if (lastBlends[i] != smr.GetBlendShapeWeight(i)) { changed = true; break; }
                        }
                    }
                }
            }

            if (!changed) return false;
            Bake(r);
            return true;
        }

        public void Bake(Renderer r)
        {
            if (r == null) return;
            ResolveTarget(r, out var target, out var targetMesh);
            if (target == null || targetMesh == null) return;

            if (islands == null && targetMesh != source)
            {
                source = targetMesh;
                triangles = new int[targetMesh.subMeshCount][];
                for (int s = 0; s < targetMesh.subMeshCount; s++)
                    triangles[s] = targetMesh.GetTopology(s) == MeshTopology.Triangles ? targetMesh.GetTriangles(s) : new int[0];
            }

            lastTarget = target;
            lastMesh = targetMesh;
            lastPreviewGeomRev = liltoon_MCR.MacaronCore.PreviewGeometryRevision;
            lastMatrix = target.transform.localToWorldMatrix;

            if (target is SkinnedMeshRenderer smr)
            {
                Transform[] bones = smr.bones;
                int boneLen = bones != null ? bones.Length : 0;
                if (lastBones == null || lastBones.Length != boneLen) lastBones = new Matrix4x4[boneLen];
                if (bones != null)
                {
                    for (int i = 0; i < bones.Length; i++)
                        lastBones[i] = bones[i] != null ? bones[i].localToWorldMatrix : Matrix4x4.zero;
                }
                int bsCount = targetMesh.blendShapeCount;
                if (lastBlends == null || lastBlends.Length != bsCount) lastBlends = new float[bsCount];
                for (int i = 0; i < bsCount; i++) lastBlends[i] = smr.GetBlendShapeWeight(i);

                if (baked == null) baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                smr.BakeMesh(baked, false);
                bakedVertsScratch.Clear();
                baked.GetVertices(bakedVertsScratch);
                int vCount = bakedVertsScratch.Count;
                var m = Matrix4x4.TRS(target.transform.position, target.transform.rotation, Vector3.one);
                if (world == null || world.Length != vCount) world = new Vector3[vCount];
                for (int i = 0; i < vCount; i++) world[i] = m.MultiplyPoint3x4(bakedVertsScratch[i]);
            }
            else
            {
                lastBones = null;
                lastBlends = null;
                bakedVertsScratch.Clear();
                targetMesh.GetVertices(bakedVertsScratch);
                int vCount = bakedVertsScratch.Count;
                var m = target.transform.localToWorldMatrix;
                if (world == null || world.Length != vCount) world = new Vector3[vCount];
                for (int i = 0; i < vCount; i++) world[i] = m.MultiplyPoint3x4(bakedVertsScratch[i]);
            }

            hasBounds = world != null && world.Length > 0;
            worldBounds = hasBounds ? ComputeBounds(world) : default;
        }

        public void Dispose()
        {
            if (baked != null)
            {
                Object.DestroyImmediate(baked);
                baked = null;
            }
        }

        /// <summary>Nearest triangle hit by the ray: sub mesh, triangle number, hit point.</summary>
        public bool Raycast(Ray ray, out int subMesh, out int triangle, out Vector3 point)
        {
            subMesh = -1; triangle = -1; point = default;
            if (world == null) return false;
            float best = float.MaxValue;
            Vector3 origin = ray.origin, dir = ray.direction;
            for (int s = 0; s < triangles.Length; s++)
            {
                var tris = triangles[s];
                for (int t = 0; t < tris.Length / 3; t++)
                {
                    if (MissesTriangle(origin, dir, ref world[tris[t * 3]], ref world[tris[t * 3 + 1]], ref world[tris[t * 3 + 2]])) continue;
                    if (RayTriangle(ray, world[tris[t * 3]], world[tris[t * 3 + 1]], world[tris[t * 3 + 2]], out float d) && d < best)
                    {
                        best = d; subMesh = s; triangle = t;
                    }
                }
            }
            if (subMesh < 0) return false;
            point = ray.GetPoint(best);
            return true;
        }

        // The first half of RayTriangle without Vector3 calls. The limits are wider than there, so RayTriangle alone decides close cases.
        // The casts round like the Vector3 fields do; without them a Mono that keeps doubles in between differs for edge-on triangles.
        static bool MissesTriangle(in Vector3 o, in Vector3 d, ref Vector3 a, ref Vector3 b, ref Vector3 c)
        {
            float ex = (float)(c.x - a.x), ey = (float)(c.y - a.y), ez = (float)(c.z - a.z);
            float px = (float)(d.y * ez - d.z * ey), py = (float)(d.z * ex - d.x * ez), pz = (float)(d.x * ey - d.y * ex);
            float det = (float)(b.x - a.x) * px + (float)(b.y - a.y) * py + (float)(b.z - a.z) * pz;
            float u = ((float)(o.x - a.x) * px + (float)(o.y - a.y) * py + (float)(o.z - a.z) * pz) / det;
            return u < -0.001f || u > 1.001f;
        }

        static bool RayTriangle(Ray r, Vector3 a, Vector3 b, Vector3 c, out float dist)
        {
            dist = 0;
            var e1 = b - a; var e2 = c - a;
            var p = Vector3.Cross(r.direction, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-12f) return false;
            float inv = 1f / det;
            var tv = r.origin - a;
            float u = Vector3.Dot(tv, p) * inv;
            if (u < 0 || u > 1) return false;
            var q = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(r.direction, q) * inv;
            if (v < 0 || u + v > 1) return false;
            dist = Vector3.Dot(e2, q) * inv;
            return dist > 0;
        }


    }

    internal static class SelectionUtil
    {
        /// <summary>
        /// For every triangle a sub mesh had before: its number in the mesh that is left after a tool removed faces, -1 when it
        /// is gone. Null when the mesh changed in any other way. Such a tool keeps the order of the triangles.
        /// </summary>
        public static int[] NumbersAfterRemoval(Mesh before, Mesh after, int sub)
        {
            int[] old = before.GetTriangles(sub), now = after.GetTriangles(sub);
            int count = old.Length / 3, left = now.Length / 3;
            if (left >= count) return null;
            // Modular Avatar leaves one triangle without an area in a sub mesh that lost all of its faces.
            if (left == 1 && now[0] == now[1] && now[1] == now[2]) return Enumerable.Repeat(-1, count).ToArray();

            Vector3[] p0 = before.vertices, p1 = after.vertices;
            Vector2[] uv0 = before.uv, uv1 = after.uv;
            if (p0.Length != before.vertexCount || p1.Length != after.vertexCount) return null;
            bool hasUv = uv0.Length == p0.Length && uv1.Length == p1.Length;
            bool SameUv(int a, int b) => !hasUv || uv0[a].Equals(uv1[b]);
            bool SamePlace(int a, int b) => p0[a].Equals(p1[b]) && SameUv(a, b);

            int[] Walk(Func<int, int, bool> same)
            {
                var numbers = new int[count];
                int next = 0;
                for (int t = 0; t < count; t++)
                {
                    int a = t * 3, b = next * 3;
                    bool found = next < left && same(old[a], now[b]) && same(old[a + 1], now[b + 1]) && same(old[a + 2], now[b + 2]);
                    numbers[t] = found ? next++ : -1;
                }
                return next == left ? numbers : null;
            }

            // The preview keeps every vertex, a build drops the unused ones. With all vertices still there, their numbers also
            // tell faces apart that lie on each other, and find them when a preview in between moved them.
            bool allVertices = p1.Length >= p0.Length;
            return (allVertices ? Walk((a, b) => a == b && SamePlace(a, b)) : null)
                ?? Walk(SamePlace)
                ?? (allVertices ? Walk((a, b) => a == b && SameUv(a, b)) : null);
        }

        public static FaceSelection Get(MacaronSheerHair s, int sub, int triangleCount, bool create)
        {
            foreach (var sel in s.selection)
                if (sel != null && sel.subMesh == sub)
                {
                    if (sel.triangleCount != triangleCount && create) { sel.triangleCount = triangleCount; sel.triangles = new int[0]; }
                    return sel;
                }
            if (!create) return null;
            var n = new FaceSelection { subMesh = sub, triangleCount = triangleCount, triangles = new int[0] };
            s.selection.Add(n);
            return n;
        }

        public static HashSet<int> Set(MacaronSheerHair s, int sub)
        {
            var sel = Get(s, sub, 0, false);
            return sel != null && sel.triangles != null ? new HashSet<int>(sel.triangles) : new HashSet<int>();
        }

        public static void Store(MacaronSheerHair s, int sub, int triangleCount, HashSet<int> set)
        {
            var sel = Get(s, sub, triangleCount, true);
            sel.triangleCount = triangleCount;
            var arr = new int[set.Count];
            set.CopyTo(arr);
            System.Array.Sort(arr);
            sel.triangles = arr;
            if (arr.Length == 0) s.selection.Remove(sel);
        }
    }
}
