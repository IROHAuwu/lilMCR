#if LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEngine;
using VRC.SDK3.Dynamics.Contact.Components;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Finds out what lies under what on the breasts. A hand presses every layer onto its own surface, so skin, underwear and
    /// clothes would end up in the same place and show through each other. The result goes into UV6, and mcr_indent.hlsl keeps
    /// the layers apart with it. A lower layer also gets the normal of the outermost one: where the two are not parallel, as
    /// under the edge of a bra, they would be pressed differently. Reads the pose the avatar has now; nothing is changed.
    /// </summary>
    internal static class MacaronIndentLayers
    {
        /// <summary>One step in UV6, metres at avatar scale 1. The shader holds the same number.</summary>
        const float Step = 0.00025f;
        const float Gap = 0.003f;           // two layers never need more than this between them
        const float Most = 0.009f;
        const float Reach = 0.03f;          // about the deepest dent: layers further apart never meet.
        const float Cell = 0.012f;

        struct Triangle
        {
            public Vector3 a, ab, ac;
            public int renderer, va, vb, vc;
        }

        sealed class Surface
        {
            public Renderer renderer;
            public Vector3[] points, normals;       // world, normals welded
            public Vector3[] ownNormals;            // the renderer's space
            public Vector4[] ownTangents;           // null: the shader has no frame to read a normal in
            public Matrix4x4 place;
            public bool[] used;             // the vertex is drawn by a material with the breast profile, and by no other
            public bool worn;
        }

        struct Hit
        {
            public float far;
            public int triangle;
            public Vector3 normal;
        }

        /// <summary>Per vertex of each renderer: what the outermost layer above it is like. Renderers with nothing above them are left out.</summary>
        internal static Dictionary<Renderer, SmoothNormalBaker.Cover[]> Measure(GameObject avatar)
        {
            var result = new Dictionary<Renderer, SmoothNormalBaker.Cover[]>();
            var breasts = new List<Vector4>();
            foreach (VRCContactSender s in avatar.GetComponentsInChildren<VRCContactSender>(true))
                if (s.collisionTags != null && (s.collisionTags.Contains(MacaronBreastPress.TagLeft) || s.collisionTags.Contains(MacaronBreastPress.TagRight)))
                {
                    Vector3 p = s.transform.position;
                    // Where the shader's falloff ends, and a little for the cloth above.
                    breasts.Add(new Vector4(p.x, p.y, p.z, 1.4f * Mathf.Abs(s.transform.lossyScale.x)));
                }
            if (breasts.Count == 0) return result;

            float scale = Mathf.Max(1e-4f, Mathf.Abs(avatar.transform.lossyScale.x));
            var surfaces = new List<Surface>();
            var triangles = new List<Triangle>();
            var grid = new Dictionary<Vector3Int, List<int>>();
            foreach (Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                Surface s = Read(r, breasts, surfaces.Count, scale, triangles, grid);
                if (s != null) surfaces.Add(s);
            }
            if (triangles.Count == 0) return result;

            var seen = new HashSet<int>();
            var hits = new List<Hit>();
            for (int i = 0; i < surfaces.Count; i++)
            {
                Surface s = surfaces[i];
                SmoothNormalBaker.Cover[] covers = null;
                for (int v = 0; v < s.points.Length; v++)
                {
                    if (!s.used[v] || !Inside(s.points[v], breasts, out Vector3 middle)) continue;
                    Vector3 up = s.normals[v];
                    if (up.sqrMagnitude < 0.5f) continue;
                    // The lining of clothes looks at the body, and the shader turns it around.
                    bool lining = Lining(s.points[v] - middle, up);
                    if (lining) up = -up;
                    Above(s.points[v], up, Reach * scale, scale, surfaces, triangles, grid, seen, hits);
                    if (hits.Count == 0) continue;
                    float below = Below(hits, surfaces, triangles, Gap * scale, out Vector3 normal);
                    var cover = new SmoothNormalBaker.Cover();
                    // The shader decides about the lining with the normal it gets, and has to come to the same answer.
                    Vector3 given = lining ? -normal : normal;
                    if (normal != Vector3.zero && s.ownTangents != null && Lining(s.points[v] - middle, given) == lining)
                    {
                        cover.turned = true;
                        cover.normal = SmoothNormalBaker.EncodeToTangentOctahedral(s.place.transpose.MultiplyVector(given), s.ownNormals[v], s.ownTangents[v]);
                        below *= Vector3.Dot(normal, up);       // the shader goes along this normal now
                    }
                    cover.steps = (byte)Mathf.RoundToInt(Mathf.Min(below, Most * scale) / (Step * scale));
                    if (cover.steps == 0 && !cover.turned) continue;
                    if (covers == null) covers = new SmoothNormalBaker.Cover[s.points.Length];
                    covers[v] = cover;
                }
                if (covers != null) result[s.renderer] = covers;
            }
            return result;
        }

        // The same test as MCR_BreastLining.
        static bool Lining(Vector3 fromMiddle, Vector3 normal)
        {
            float along = Vector3.Dot(fromMiddle, normal);
            return along < 0f && along * along > 0.16f * fromMiddle.sqrMagnitude;
        }

        // Clothes that are put away come from other outfits. They are not worn on top of each other, so each counts alone, on top
        // of what is worn. Without that the skin and the bra under a dress that is put away would be equally far below it, and
        // meet. normal: of the outermost layer that is worn, zero without one.
        static float Below(List<Hit> hits, List<Surface> surfaces, List<Triangle> triangles, float gap, out Vector3 normal)
        {
            hits.Sort((a, b) => a.far.CompareTo(b.far));
            normal = Vector3.zero;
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
                    if (i < 0) normal = h.normal;
                }
                most = Mathf.Max(most, sum);
            }
            return most;
        }

        static void Above(Vector3 from, Vector3 up, float reach, float scale, List<Surface> surfaces, List<Triangle> triangles,
            Dictionary<Vector3Int, List<int>> grid, HashSet<int> seen, List<Hit> hits)
        {
            seen.Clear();
            hits.Clear();
            Vector3 to = from + up * reach;
            Vector3Int least = Place(Vector3.Min(from, to), scale), most = Place(Vector3.Max(from, to), scale);
            float close = 0.0001f * scale;      // the vertex's own surface
            for (int x = least.x; x <= most.x; x++)
                for (int y = least.y; y <= most.y; y++)
                    for (int z = least.z; z <= most.z; z++)
                    {
                        if (!grid.TryGetValue(new Vector3Int(x, y, z), out List<int> list)) continue;
                        foreach (int i in list)
                        {
                            if (!seen.Add(i)) continue;
                            Triangle t = triangles[i];
                            // Only what looks the same way covers; its lining is no layer of its own.
                            Vector3 n = Vector3.Cross(t.ab, t.ac);
                            float facing = Vector3.Dot(n, up);
                            if (facing <= 0.2f * n.magnitude) continue;
                            float far = Vector3.Dot(t.a - from, n) / facing;
                            if (far <= close || far > reach) continue;
                            Vector3 p = from + far * up - t.a;
                            float inv = 1f / n.sqrMagnitude, v = Vector3.Dot(Vector3.Cross(p, t.ac), n) * inv, w = Vector3.Dot(Vector3.Cross(t.ab, p), n) * inv;
                            if (v < -1e-3f || w < -1e-3f || v + w > 1.001f) continue;
                            Vector3[] normals = surfaces[t.renderer].normals;
                            Vector3 smooth = ((1f - v - w) * normals[t.va] + v * normals[t.vb] + w * normals[t.vc]).normalized;
                            // An edge that is folded over has a normal of its own there.
                            if (Vector3.Dot(smooth, up) < 0.2f) smooth = n.normalized;
                            hits.Add(new Hit { far = far, triangle = i, normal = smooth });
                        }
                    }
        }

        static Surface Read(Renderer r, List<Vector4> breasts, int index, float scale, List<Triangle> triangles, Dictionary<Vector3Int, List<int>> grid)
        {
            Material[] materials = r.sharedMaterials;
            if (!Array.Exists(materials, IsBreast)) return null;
            Mesh mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh : r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0) return null;
            var s = new Surface { renderer = r, worn = r.enabled && r.gameObject.activeInHierarchy };
            if (!Pose(r, mesh, s)) return null;

            s.used = new bool[s.points.Length];
            var shared = new bool[s.points.Length];
            var covers = new List<int>();
            for (int i = 0; i < Mathf.Max(materials.Length, mesh.subMeshCount); i++)
            {
                // Extra materials draw the last submesh again.
                int sub = Mathf.Min(i, mesh.subMeshCount - 1);
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                bool breast = i < materials.Length && IsBreast(materials[i]);
                int[] corners = mesh.GetTriangles(sub);
                foreach (int v in corners)
                {
                    if (breast) s.used[v] = true;
                    else if (i < materials.Length && materials[i] != null) shared[v] = true;
                }
                if (breast) covers.AddRange(corners);
            }
            // Other materials would read the value as a normal.
            for (int v = 0; v < shared.Length; v++)
                if (shared[v]) s.used[v] = false;

            for (int t = 0; t + 2 < covers.Count; t += 3)
            {
                Vector3 a = s.points[covers[t]], b = s.points[covers[t + 1]], c = s.points[covers[t + 2]];
                if (!Inside(a, breasts, out _) && !Inside(b, breasts, out _) && !Inside(c, breasts, out _)) continue;
                var made = new Triangle { a = a, ab = b - a, ac = c - a, renderer = index, va = covers[t], vb = covers[t + 1], vc = covers[t + 2] };
                if (!(Vector3.Cross(made.ab, made.ac).sqrMagnitude > 0f)) continue;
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
        static bool Pose(Renderer r, Mesh mesh, Surface s)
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
                s.normals = SmoothNormalBaker.ComputeWeldedSmoothNormals(posed, s.points, s.ownNormals);
            }
            finally { if (made != null) UnityEngine.Object.DestroyImmediate(made); }
            // The numbers have to belong to the vertices of the mesh that is written later.
            if (s.points.Length != mesh.vertexCount || s.ownNormals.Length != s.points.Length) return false;
            if (s.ownTangents.Length != s.points.Length) s.ownTangents = null;
            s.place = place;
            Matrix4x4 turn = place.inverse.transpose;
            bool mirrored = place.determinant < 0f;
            for (int v = 0; v < s.points.Length; v++)
            {
                s.normals[v] = turn.MultiplyVector(s.normals[v]).normalized;
                s.points[v] = place.MultiplyPoint3x4(s.points[v]);
            }
            return !mirrored;
        }

        static bool Inside(Vector3 p, List<Vector4> breasts, out Vector3 middle)
        {
            middle = Vector3.zero;
            float best = 1f;
            foreach (Vector4 b in breasts)
            {
                float far = ((Vector3)b - p).sqrMagnitude / (b.w * b.w);
                if (far >= best) continue;
                best = far;
                middle = b;
            }
            return best < 1f;
        }

        static Vector3Int Place(Vector3 p, float scale) { return Vector3Int.FloorToInt(p / (Cell * scale)); }

        static bool IsBreast(Material m) { return m != null && m.IsKeywordEnabled(MacaronCore.KeywordIndentBreast); }
    }
}
#endif
