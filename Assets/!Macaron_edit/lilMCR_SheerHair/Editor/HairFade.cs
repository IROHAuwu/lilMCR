using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Macaron.Hair
{
    /// <summary>
    /// The transparency of the selected eye / brow materials. The sheer mask covers whole triangles; where the material
    /// itself fades out (Edge Fade, a brow drawn on a transparent sheet) the bangs have to turn opaque again, or the skin
    /// shows through them as a bright line around the brow.
    /// </summary>
    internal static class HairFade
    {
        public enum Kind { None, Cutout, Blend }

        const float Solid = 0.95f;      // alpha from which a surface counts as covering what is behind it
        const int ReadSize = 1024;

        /// <summary>How the material turns its alpha into transparency. None for opaque and special shaders.</summary>
        public static Kind KindOf(Material m)
        {
            if (!HairBuilder.IsLilToonMaterial(m)) return Kind.None;
            string name = m.shader.name;
            if (name.Contains("Multi"))
            {
                int mode = m.HasProperty("_TransparentMode") ? Mathf.RoundToInt(m.GetFloat("_TransparentMode")) : 0;
                return mode == 1 ? Kind.Cutout : mode == 2 ? Kind.Blend : Kind.None;
            }
            if (name.Contains("Fur") || name.Contains("Gem") || name.Contains("Refraction") || name.Contains("FakeShadow")) return Kind.None;
            if (name.Contains("Transparent")) return Kind.Blend;
            return HairBuilder.IsCutoutShader(m.shader) ? Kind.Cutout : Kind.None;
        }

        /// <summary>
        /// The triangles whose own transparency decides how sheer the bangs are. A triangle in front of another selected
        /// surface (an eye highlight over the iris) is left out: that surface shows through its transparent parts, so
        /// the bangs stay sheer there.
        /// </summary>
        public static HashSet<int> FadingTriangles(Mesh mesh, IReadOnlyList<Material> materials, int subMeshes,
            Dictionary<int, HashSet<int>> selected, int slot, Vector3 forward)
        {
            var fading = new HashSet<int>(selected[slot]);
            var positions = mesh.vertices;
            var tris = mesh.GetTriangles(slot);
            var toView = Quaternion.Inverse(Quaternion.LookRotation(forward));
            var view = new Vector3[positions.Length];
            for (int i = 0; i < view.Length; i++) view[i] = toView * positions[i];

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (int t in fading)
                for (int k = 0; k < 3; k++)
                {
                    Vector2 p = view[tris[t * 3 + k]];
                    min = Vector2.Min(min, p); max = Vector2.Max(max, p);
                }
            float size = Mathf.Max(max.x - min.x, max.y - min.y);
            if (!(size > 0f)) return fading;

            using (var surfaces = new Surfaces(mesh, materials, subMeshes, selected, view, min, size))
                fading.RemoveWhere(t =>
                {
                    Vector3 a = view[tris[t * 3]], b = view[tris[t * 3 + 1]], c = view[tris[t * 3 + 2]], mid = (a + b + c) / 3f;
                    // Slightly inside the corners, so a point on a shared edge does not miss.
                    return surfaces.SelectedBehind(mid) && surfaces.SelectedBehind(Vector3.Lerp(a, mid, 0.02f))
                        && surfaces.SelectedBehind(Vector3.Lerp(b, mid, 0.02f)) && surfaces.SelectedBehind(Vector3.Lerp(c, mid, 0.02f));
                });
            return fading;
        }

        /// <summary>The highest alpha the material draws on the triangles, 1 when nothing of it is visible.</summary>
        public static float FullAlpha(Mesh mesh, Material material, int[] triangles)
        {
            const float Enough = 0.99f;
            const int Samples = 8192;
            var uv = mesh.uv;
            int count = triangles.Length / 3;
            if (KindOf(material) != Kind.Blend || uv.Length == 0 || count == 0) return 1f;
            float full = 0f;
            using (var reader = new AlphaReader(material))
            {
                // The centers first: most brows are solid there. Then a grid, denser the fewer triangles there are.
                for (int t = 0; t < count && full < Enough; t++)
                    full = Mathf.Max(full, reader.Alpha((uv[triangles[t * 3]] + uv[triangles[t * 3 + 1]] + uv[triangles[t * 3 + 2]]) / 3f));
                int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(2f * Samples / count)), 2, 128);
                for (int t = 0; t < count && full < Enough; t++)
                {
                    Vector2 a = uv[triangles[t * 3]], b = uv[triangles[t * 3 + 1]] - a, c = uv[triangles[t * 3 + 2]] - a;
                    for (int i = 0; i <= n && full < Enough; i++)
                        for (int k = 0; k <= n - i; k++)
                            full = Mathf.Max(full, reader.Alpha(a + b * ((float)i / n) + c * ((float)k / n)));
                }
            }
            return full > 0f ? Mathf.Min(full, 1f) : 1f;
        }

        /// <summary>The face as seen from the front, in a grid over the fading triangles. View space: z grows toward the viewer.</summary>
        sealed class Surfaces : IDisposable
        {
            const int Cells = 64;

            struct Triangle
            {
                public int a, b, c, slot;
                public bool selected;
            }

            readonly Vector3[] view;
            readonly Vector2 min;
            readonly float perCell, gap;
            readonly List<Triangle> triangles = new List<Triangle>();
            readonly List<int>[] grid = new List<int>[Cells * Cells];
            readonly Dictionary<int, AlphaReader> readers = new Dictionary<int, AlphaReader>();
            readonly IReadOnlyList<Material> materials;
            readonly Vector2[] uv;
            readonly Kind[] kinds;

            public Surfaces(Mesh mesh, IReadOnlyList<Material> materials, int subMeshes, Dictionary<int, HashSet<int>> selected,
                Vector3[] view, Vector2 min, float size)
            {
                this.view = view; this.min = min; this.materials = materials;
                perCell = Cells / size;
                gap = size * 1e-4f;
                uv = mesh.uv;
                kinds = new Kind[subMeshes];
                for (int slot = 0; slot < subMeshes; slot++)
                {
                    var m = materials[slot];
                    if (m == null || m.shader == null || mesh.GetTopology(slot) != MeshTopology.Triangles) continue;
                    if (HairBuilder.IsFakeShadowMaterial(m) || HairBuilder.IsNonForwardDepthOnly(m)) continue;
                    // A transparent material of another shader: nothing is known about its alpha.
                    if (!HairBuilder.IsLilToonMaterial(m) && m.renderQueue > 2450) continue;
                    kinds[slot] = KindOf(m);
                    int cull = m.HasProperty("_Cull") ? m.GetInt("_Cull") : 2;
                    selected.TryGetValue(slot, out var picked);
                    var tris = mesh.GetTriangles(slot);
                    for (int t = 0; t * 3 < tris.Length; t++)
                        Add(new Triangle { a = tris[t * 3], b = tris[t * 3 + 1], c = tris[t * 3 + 2], slot = slot, selected = picked != null && picked.Contains(t) }, cull);
                }
            }

            void Add(Triangle t, int cull)
            {
                Vector3 a = view[t.a], b = view[t.b], c = view[t.c];
                // Unity's front faces are clockwise, and x points left when looking at the face.
                float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                if (area == 0f || cull == 2 && area < 0f || cull == 1 && area > 0f) return;
                int x0 = Cell(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - min.x), x1 = Cell(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - min.x);
                int y0 = Cell(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - min.y), y1 = Cell(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - min.y);
                if (x1 < 0 || y1 < 0 || x0 >= Cells || y0 >= Cells) return;
                for (int y = Mathf.Max(y0, 0); y <= Mathf.Min(y1, Cells - 1); y++)
                    for (int x = Mathf.Max(x0, 0); x <= Mathf.Min(x1, Cells - 1); x++)
                        (grid[y * Cells + x] ?? (grid[y * Cells + x] = new List<int>())).Add(triangles.Count);
                triangles.Add(t);
            }

            int Cell(float offset) { return Mathf.FloorToInt(Mathf.Clamp(offset * perCell, -1f, Cells)); }

            /// <summary>True when the nearest solid surface behind the point belongs to the selection.</summary>
            public bool SelectedBehind(Vector3 p)
            {
                int x = Mathf.Clamp(Cell(p.x - min.x), 0, Cells - 1), y = Mathf.Clamp(Cell(p.y - min.y), 0, Cells - 1);
                var cell = grid[y * Cells + x];
                if (cell == null) return false;
                float nearest = float.MinValue;
                bool selected = false;
                foreach (int i in cell)
                {
                    var t = triangles[i];
                    Vector3 a = view[t.a], b = view[t.b], c = view[t.c];
                    float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    float v = ((p.x - a.x) * (c.y - a.y) - (p.y - a.y) * (c.x - a.x)) / area;
                    float w = ((b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x)) / area;
                    float u = 1f - v - w;
                    if (u < 0f || v < 0f || w < 0f) continue;
                    float z = u * a.z + v * b.z + w * c.z;
                    if (z > p.z - gap || z <= nearest) continue;
                    if (kinds[t.slot] != Kind.None && uv.Length == view.Length
                        && Reader(t.slot).Alpha(u * uv[t.a] + v * uv[t.b] + w * uv[t.c]) < Solid) continue;
                    nearest = z; selected = t.selected;
                }
                return selected;
            }

            AlphaReader Reader(int slot)
            {
                if (!readers.TryGetValue(slot, out var r)) readers[slot] = r = new AlphaReader(materials[slot]);
                return r;
            }

            public void Dispose() { foreach (var r in readers.Values) r.Dispose(); }
        }

        /// <summary>The alpha a lilToon material draws at a UV, the same terms as in MacaronHairMask.shader.</summary>
        internal sealed class AlphaReader : IDisposable
        {
            readonly Kind kind;
            readonly Texture2D main, mask;
            readonly Vector4 mainST, maskST;
            readonly float color, cutoff, scale, value;
            readonly int mode;

            public AlphaReader(Material m)
            {
                kind = KindOf(m);
                mainST = ST(m, "_MainTex"); maskST = ST(m, "_AlphaMask");
                color = m.HasProperty("_Color") ? m.GetColor("_Color").a : 1f;
                cutoff = m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff") : 0.5f;
                mode = m.HasProperty("_AlphaMaskMode") && m.HasProperty("_AlphaMask") ? Mathf.RoundToInt(m.GetFloat("_AlphaMaskMode")) : 0;
                scale = m.HasProperty("_AlphaMaskScale") ? m.GetFloat("_AlphaMaskScale") : 1f;
                value = m.HasProperty("_AlphaMaskValue") ? m.GetFloat("_AlphaMaskValue") : 0f;
                main = m.HasProperty("_MainTex") ? Read(m.GetTexture("_MainTex")) : null;
                if (mode != 0) mask = Read(m.GetTexture("_AlphaMask"));
            }

            public float Alpha(Vector2 uv)
            {
                uv = new Vector2(uv.x * mainST.x + mainST.z, uv.y * mainST.y + mainST.w);
                float a = (main ? main.GetPixelBilinear(uv.x, uv.y).a : 1f) * color;
                if (mode != 0)
                {
                    float k = Mathf.Clamp01((mask ? mask.GetPixelBilinear(uv.x * maskST.x + maskST.z, uv.y * maskST.y + maskST.w).r : 1f) * scale + value);
                    a = mode == 1 ? k : mode == 2 ? a * k : mode == 3 ? Mathf.Clamp01(a + k) : Mathf.Clamp01(a - k);
                }
                return a < cutoff ? 0f : kind == Kind.Cutout ? 1f : a;
            }

            static Vector4 ST(Material m, string name)
            {
                if (!m.HasProperty(name)) return new Vector4(1f, 1f, 0f, 0f);
                Vector2 s = m.GetTextureScale(name), o = m.GetTextureOffset(name);
                return new Vector4(s.x, s.y, o.x, o.y);
            }

            static Texture2D Read(Texture source)
            {
                if (source == null) return null;
                int w = Mathf.Min(source.width, ReadSize), h = Mathf.Min(source.height, ReadSize);
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var active = RenderTexture.active;
                try
                {
                    Graphics.Blit(source, rt);
                    RenderTexture.active = rt;
                    var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave, wrapModeU = source.wrapModeU, wrapModeV = source.wrapModeV };
                    copy.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                    copy.Apply(false, false);
                    return copy;
                }
                finally
                {
                    RenderTexture.active = active;
                    RenderTexture.ReleaseTemporary(rt);
                }
            }

            public void Dispose()
            {
                if (main) Object.DestroyImmediate(main);
                if (mask) Object.DestroyImmediate(mask);
            }
        }
    }
}
