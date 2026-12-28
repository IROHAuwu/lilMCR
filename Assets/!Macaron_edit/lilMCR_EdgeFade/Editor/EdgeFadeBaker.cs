using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace lilMCR.EdgeFade
{
    internal sealed class EdgeFadeOutput
    {
        public Renderer renderer;
        public int slot;
        public Material source;             // the material the result was made from
        public Material material;           // processed copy
        public Texture2D mask;              // generated alpha (written into _AlphaMask, or null when baked into the main texture)
        public Texture2D maskView;          // the fade alone, for the Inspector / UV window preview
        public Texture2D main;              // rewritten main texture (background color taken out), or null
        public string info;                 // auto values (background color, tolerance)
    }

    internal sealed class EdgeFadeResult
    {
        public List<EdgeFadeOutput> outputs = new List<EdgeFadeOutput>();
        public List<Object> created = new List<Object>();
        public List<string> warnings = new List<string>();

        public void Destroy()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }
    }

    /// <summary>
    /// Builds the faded materials. Every selected piece is rasterized into UV space at mask resolution, then each UV
    /// island is shaped by its own source:
    ///  - Texture: the drawing is told apart from its background (the color around the selection's outline; alpha from
    ///    the Oklab distance to it, background connected to the outline only); the drawing keeps its own soft edge and
    ///    fades inward over a width measured from its outline (exact Euclidean distance transform).
    ///  - Mesh edge: the open edges of the mesh (welded by position) are drawn into UV space and the alpha fades
    ///    inward from them, the same way.
    /// The fade width is a part of each shape's center depth, or millimeters through the measured texel size.
    /// </summary>
    internal static class EdgeFadeBaker
    {
        public static EdgeFadeResult Build(EdgeFadeSettings c, Func<Renderer, Mesh> meshOf, Func<Renderer, Material[]> materialsOf)
        {
            var r = new EdgeFadeResult();
            if (c.targets == null) return r;
            foreach (var t in c.targets)
            {
                if (t == null || t.renderer == null || t.triangles == null || t.triangles.Length == 0) continue;
                try { BuildTarget(c, t, meshOf(t.renderer), materialsOf(t.renderer), r); }
                catch (Exception e) { r.warnings.Add(t.renderer.name + ": " + e.Message); }
            }
            var unique = new List<string>();
            foreach (var w in r.warnings) if (!unique.Contains(w)) unique.Add(w);
            r.warnings = unique;
            return r;
        }

        /// <summary>The material the result is made from: the original one once Apply has replaced it.</summary>
        internal static Material SourceMaterial(EdgeFadeTarget t, Material[] mats)
        {
            if (t.originalMaterial != null) return t.originalMaterial;
            return mats != null && t.slot >= 0 && t.slot < mats.Length ? mats[t.slot] : null;
        }

        static bool IsEdgeFadeMask(string path)
        {
            // <folder>/EdgeFade/<name>_EdgeFade[_2]_Mask.png
            return path.EndsWith("_Mask.png") && path.Contains("/EdgeFade/") && System.IO.Path.GetFileName(path).Contains("_EdgeFade");
        }

        static void BuildTarget(EdgeFadeSettings c, EdgeFadeTarget t, Mesh mesh, Material[] mats, EdgeFadeResult r)
        {
            if (mesh == null) return;
            var mat = SourceMaterial(t, mats);
            if (mat == null) return;
            // A copy of an applied material (made by an avatar conversion, or duplicated by hand) no longer knows its
            // original, and one that came with an exported package may not find it: fading it again stacks a second
            // fade on the first.
            var oldMask = mat.HasProperty("_AlphaMask") ? mat.GetTexture("_AlphaMask") : null;
            if (oldMask != null && IsEdgeFadeMask(AssetDatabase.GetAssetPath(oldMask)))
                r.warnings.Add(EFText.F("{0}：這個材質已經含有邊緣淡出的遮罩（可能是轉換或複製出來的），再套用會疊加兩次淡出。請改從原本的材質套用。", mat.name));
            int sub = Mathf.Min(t.slot, mesh.subMeshCount - 1);
            var tris = mesh.GetTriangles(sub);
            if (tris.Length / 3 != t.triangleCount)
            {
                r.warnings.Add(EFText.F("{0}：網格已變更，請重新選取範圍。", t.renderer.name));
                return;
            }
            var selected = new List<int>();
            foreach (int ti in t.triangles) if (ti >= 0 && ti * 3 + 2 < tris.Length) selected.Add(ti);
            if (selected.Count == 0) return;
            var edgeSet = new HashSet<int>(t.edgeTriangles ?? Array.Empty<int>());

            var uvList = new List<Vector2>();
            mesh.GetUVs(0, uvList);
            if (uvList.Count != mesh.vertexCount) { r.warnings.Add(EFText.F("{0}：網格沒有 UV。", t.renderer.name)); return; }
            var uv = uvList.ToArray();
            Vector4 st = mat.HasProperty("_MainTex") ? new Vector4(mat.GetTextureScale("_MainTex").x, mat.GetTextureScale("_MainTex").y, mat.GetTextureOffset("_MainTex").x, mat.GetTextureOffset("_MainTex").y) : new Vector4(1, 1, 0, 0);
            var main = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
            int R = Mathf.Clamp(c.maskResolution, 128, 4096);
            if (main != null) R = Mathf.Min(R, Mathf.Max(main.width, main.height));

            // Every UV island is shaped by the texture or by the mesh edge (chosen per island in the UV window).
            var texSel = new List<int>(); var edgeSel = new List<int>();
            foreach (int ti in selected) (edgeSet.Contains(ti) || main == null ? edgeSel : texSel).Add(ti);
            if (main == null && selected.Count > edgeSet.Count) r.warnings.Add(EFText.F("{0}：材質沒有主貼圖，改用網格邊緣。", mat.name));
            var covered = new bool[R * R];
            var texCovered = new bool[R * R];
            var edgeCovered = new bool[R * R];
            Raster(uv, tris, texSel, st, R, texCovered);
            Raster(uv, tris, edgeSel, st, R, edgeCovered);
            for (int i = 0; i < covered.Length; i++) covered[i] = texCovered[i] || edgeCovered[i];

            float pxWidthMm = 0f;
            if (c.widthMode == EdgeFadeSettings.WidthMode.Millimeters)
            {
                float mpp = MetersPerPixel(t.renderer, mesh, uv, tris, selected, st, R);
                pxWidthMm = mpp > 0f ? c.widthMm * 0.001f / mpp : 0f;
            }

            var mask = new float[R * R];
            for (int i = 0; i < mask.Length; i++) mask[i] = 1f;

            Color32[] mainPixels = null; int mw = 0, mh = 0;
            bool mainChanged = false;
            string info = null;
            if (texSel.Count > 0)
            {
                mainPixels = ReadTexture(main, out mw, out mh);
                // Each island has its own background (the color around its own outline).
                var label = Label(texCovered, R, R, out int islands);
                var keyAlpha = new float[R * R];
                for (int i = 0; i < keyAlpha.Length; i++) keyAlpha[i] = 1f;
                var keys = new Color[islands];
                var infos = new List<string>();
                bool noInk = false;
                // Bounds are collected once. All thresholding and flood fills stay local to an island.
                var bounds = new RectInt[islands];
                for (int i = 0; i < label.Length; i++)
                {
                    int k = label[i];
                    if (k < 0) continue;
                    int x = i % R, y = i / R;
                    var rect = bounds[k];
                    if (rect.width == 0) bounds[k] = new RectInt(x, y, 1, 1);
                    else bounds[k] = new RectInt(
                        Mathf.Min(rect.xMin, x), Mathf.Min(rect.yMin, y),
                        Mathf.Max(rect.xMax, x + 1) - Mathf.Min(rect.xMin, x),
                        Mathf.Max(rect.yMax, y + 1) - Mathf.Min(rect.yMin, y));
                }
                int capacity = 0;
                foreach (RectInt rect in bounds) capacity = Mathf.Max(capacity, rect.width * rect.height);
                var part = new bool[capacity];
                var scratch = new BackgroundScratch(capacity, c.connectedOnly);
                for (int k = 0; k < islands; k++)
                {
                    int count = 0, inkCount = 0;
                    RectInt rect = bounds[k];
                    for (int y = 0; y < rect.height; y++)
                        for (int x = 0; x < rect.width; x++)
                        {
                            int i = y * rect.width + x;
                            part[i] = label[(rect.y + y) * R + rect.x + x] == k;
                            if (part[i]) count++;
                        }
                    var a = Background(c, mainPixels, mw, mh, part, R, rect, scratch, out keys[k], out string partInfo, r.warnings, mat.name);
                    for (int y = 0; y < rect.height; y++)
                        for (int x = 0; x < rect.width; x++)
                        {
                            int i = y * rect.width + x;
                            if (!part[i]) continue;
                            keyAlpha[(rect.y + y) * R + rect.x + x] = a[i];
                            if (a[i] >= 0.5f) inkCount++;
                        }
                    if (count < 64) continue;
                    if (infos.Count < 3) infos.Add(partInfo);
                    if (inkCount == 0) noInk = true;
                }
                info = string.Join("\n", infos);
                if (noInk) r.warnings.Add(EFText.F("{0}：選取範圍內找不到與底色不同的圖案，整片都會變透明。請關閉「自動判斷底色」手動指定，或改用網格邊緣。", mat.name));
                // The outline of the island fades too, so the edge always ends transparent even where the color there
                // is not background (the min keeps whichever is more transparent).
                var outline = InwardFade(c, texCovered, null, R, pxWidthMm, 1f);
                for (int i = 0; i < mask.Length; i++) if (texCovered[i]) mask[i] = Mathf.Min(keyAlpha[i], outline[i]);
                Unmix(c, mainPixels, mw, mh, keyAlpha, R, texCovered, label, keys);
                mainChanged = c.unmix > 0f;
            }
            if (edgeSel.Count > 0)
            {
                var lines = OpenEdgeLines(mesh, uv, tris, edgeSel, st, R, c.selectionBorder);
                var fade = InwardFade(c, edgeCovered, lines, R, pxWidthMm, 1f);
                for (int i = 0; i < mask.Length; i++) if (edgeCovered[i] && !texCovered[i]) mask[i] = fade[i];
            }
            Dilate(mask, covered, R, 6);

            // Output material (preview-only until EdgeFadeApply writes clean assets to disk).
            // Apply again keeps what was changed on the applied material; only what Edge Fade writes starts from the original.
            var current = mats != null && t.slot >= 0 && t.slot < mats.Length ? mats[t.slot] : null;
            var applied = current != null && current != mat ? EdgeFadeApply.ReadInfo(current) : null;
            if (applied != null && EdgeFadeApply.LoadOriginal(applied) != mat) applied = null;
            var copy = new Material(applied != null ? current : mat) { name = mat.name + "_EdgeFade", hideFlags = HideFlags.HideAndDontSave };
            r.created.Add(copy);
            if (applied != null) EdgeFadeMaterials.ResetWritten(copy, mat, EdgeFadeApply.ReadSettings(applied).renderMode, c.renderMode);
            var view = MaskTexture(mask, R, mat.name + "_EdgeFadeMask");
            r.created.Add(view);
            var output = new EdgeFadeOutput { renderer = t.renderer, slot = t.slot, source = mat, material = copy, maskView = view, info = info };

            bool sourceOpaque = IsOpaque(mat);
            bool hasMask = copy.HasProperty("_AlphaMask") && copy.HasProperty("_AlphaMaskMode");
            int mode = hasMask ? Mathf.RoundToInt(copy.GetFloat("_AlphaMaskMode")) : 0;
            if (hasMask && mode <= 2)
            {
                var old = copy.GetTexture("_AlphaMask");
                var final = mask;
                // lilToon ignores the mask in opaque materials: a leftover one was never visible.
                if (mode != 0 && old != null && !sourceOpaque)
                {
                    // Existing mask in use: its effective value times ours, in one texture.
                    final = (float[])mask.Clone();
                    float scale = copy.HasProperty("_AlphaMaskScale") ? copy.GetFloat("_AlphaMaskScale") : 1f;
                    float value = copy.HasProperty("_AlphaMaskValue") ? copy.GetFloat("_AlphaMaskValue") : 0f;
                    var op = ReadTexture(old, out int ow, out int oh);
                    bool srgb = !(old is Texture2D t2) || GraphicsFormatUtility.IsSRGBFormat(t2.graphicsFormat);
                    MultiplyMask(final, R, op, ow, oh, copy.GetTextureScale("_AlphaMask"), copy.GetTextureOffset("_AlphaMask"), main, srgb, scale, value);
                }
                // Replace: alpha = mask (the main texture's alpha was never shown on an opaque material, it may be
                // anything). Multiply: alpha = main alpha x mask.
                bool replace = c.maskMode == EdgeFadeSettings.MaskMode.Replace
                    || (c.maskMode == EdgeFadeSettings.MaskMode.Auto && (sourceOpaque || mode == 1));
                var maskTex = final == mask ? view : MaskTexture(final, R, mat.name + "_EdgeFadeMask");
                if (maskTex != view) r.created.Add(maskTex);
                copy.SetTexture("_AlphaMask", maskTex);
                copy.SetTextureScale("_AlphaMask", Vector2.one);
                copy.SetTextureOffset("_AlphaMask", Vector2.zero);
                copy.SetFloat("_AlphaMaskMode", replace ? 1f : 2f);
                if (copy.HasProperty("_AlphaMaskScale")) copy.SetFloat("_AlphaMaskScale", 1f);
                if (copy.HasProperty("_AlphaMaskValue")) copy.SetFloat("_AlphaMaskValue", 0f);
                output.mask = maskTex;
            }
            else
            {
                // No usable alpha mask on this shader (Lite, other shaders): the fade goes into the main texture's alpha.
                if (main == null) { r.warnings.Add(EFText.F("{0}：材質沒有主貼圖，無法套用。", mat.name)); return; }
                if (mainPixels == null) mainPixels = ReadTexture(main, out mw, out mh);
                for (int y = 0; y < mh; y++)
                    for (int x = 0; x < mw; x++)
                    {
                        float m = SampleBilinear(mask, R, (x + 0.5f) / mw, (y + 0.5f) / mh);
                        var p = mainPixels[y * mw + x];
                        p.a = (byte)Mathf.RoundToInt((sourceOpaque ? 255 : p.a) * m);
                        mainPixels[y * mw + x] = p;
                    }
                mainChanged = true;
            }
            // Only read, not changed: the material keeps the original texture, without a second copy of it on the avatar.
            if (mainChanged)
            {
                var tex = ColorTexture(mainPixels, mw, mh, main, mat.name + "_EdgeFadeMain");
                r.created.Add(tex);
                copy.SetTexture("_MainTex", tex);
                output.main = tex;
            }
            // Most of the slot left unselected = the brows / lines are painted on the skin: the material keeps a queue
            // that stays in the depth texture, or the whole face would lose SSAO and contact shadows.
            // edgeTriangles only selects an algorithm for an already-selected face.
            int picked = selected.Count;
            bool sharesSlot = t.triangleCount > 0 && picked < t.triangleCount * 0.9f;
            EdgeFadeMaterials.ApplyRenderMode(copy, c, r.warnings, sharesSlot);
            r.outputs.Add(output);
        }

        //------------------------------------------------------------------------------------------
        // Raster and distances

        static bool IsOpaque(Material m)
        {
            string name = m.shader.name;
            if (name.Contains("Transparent") || name.Contains("Cutout") || name.Contains("Overlay")) return false;
            if (!m.HasProperty("_lilToonVersion")) return true;
            if (name.Contains("Fur") || name.Contains("Gem") || name.Contains("Refraction")) return false;
            // Multi has one shader for all modes.
            return !(name.Contains("Multi") && m.HasProperty("_TransparentMode") && m.GetFloat("_TransparentMode") > 0.5f);
        }

        // Multiplies in the value lilToon reads from an alpha mask: with its own tiling and the main texture's wrap mode.
        static void MultiplyMask(float[] into, int R, Color32[] px, int w, int h, Vector2 st, Vector2 offset, Texture sampler, bool srgb, float scale, float value)
        {
            var columns = MaskPixels(R, w, st.x, offset.x, sampler != null ? sampler.wrapModeU : TextureWrapMode.Repeat);
            var rows = MaskPixels(R, h, st.y, offset.y, sampler != null ? sampler.wrapModeV : TextureWrapMode.Repeat);
            for (int y = 0; y < R; y++)
                for (int x = 0; x < R; x++)
                {
                    byte r = px[rows[y] * w + columns[x]].r;
                    into[y * R + x] *= Mathf.Clamp01((srgb ? ToLinear(r) : r / 255f) * scale + value);
                }
        }

        static int[] MaskPixels(int R, int size, float scale, float offset, TextureWrapMode wrap)
        {
            var pixels = new int[R];
            for (int i = 0; i < R; i++)
            {
                if (scale == 1f && offset == 0f) { pixels[i] = Mathf.Min(size - 1, i * size / R); continue; }
                float u = (i + 0.5f) / R * scale + offset;
                if (wrap == TextureWrapMode.Mirror) u = Mathf.PingPong(u, 1f);
                else if (wrap == TextureWrapMode.MirrorOnce) u = Mathf.Abs(u);
                else if (wrap == TextureWrapMode.Repeat) u -= Mathf.Floor(u);
                pixels[i] = Mathf.Clamp(Mathf.FloorToInt(u * size), 0, size - 1);
            }
            return pixels;
        }

        static void Raster(Vector2[] uv, int[] tris, List<int> selected, Vector4 st, int R, bool[] covered)
        {
            foreach (int ti in selected)
            {
                TriangleUv(uv, tris, ti, st, out Vector2 a, out Vector2 b, out Vector2 cc);
                a *= R; b *= R; cc *= R;
                Span(a.x, b.x, cc.x, R, out int minX, out int maxX);
                Span(a.y, b.y, cc.y, R, out int minY, out int maxY);
                float area = (b.x - a.x) * (cc.y - a.y) - (b.y - a.y) * (cc.x - a.x);
                if (Mathf.Abs(area) < 1e-12f) continue;
                for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float w0 = ((b.x - p.x) * (cc.y - p.y) - (b.y - p.y) * (cc.x - p.x)) / area;
                        float w1 = ((cc.x - p.x) * (a.y - p.y) - (cc.y - p.y) * (a.x - p.x)) / area;
                        float w2 = 1f - w0 - w1;
                        const float e = -0.02f;      // a hair of conservative raster: no gaps between triangles
                        if (w0 < e || w1 < e || w2 < e) continue;
                        covered[Wrap(y, R) * R + Wrap(x, R)] = true;
                    }
            }
        }

        // Pixel range of a triangle. Only one that crosses the tile border may leave 0..R-1; its pixels wrap around.
        static void Span(float a, float b, float c, int R, out int min, out int max)
        {
            float lo = Mathf.Min(a, Mathf.Min(b, c)), hi = Mathf.Max(a, Mathf.Max(b, c));
            bool wraps = lo < 0f || hi > R;
            min = Mathf.Max(wraps ? -R : 0, Mathf.FloorToInt(lo) - 1);
            max = Mathf.Min(wraps ? 2 * R - 1 : R - 1, Mathf.CeilToInt(hi) + 1);
        }

        static int Wrap(int i, int R) { return i >= 0 && i < R ? i : (i % R + R) % R; }

        static int Pixel(float p, int R) { return p >= 0f && p <= R ? Mathf.Min((int)p, R - 1) : Wrap(Mathf.FloorToInt(p), R); }

        /// <summary>Open edges of the mesh (welded by position) that belong to the selection, drawn into UV space.</summary>
        static bool[] OpenEdgeLines(Mesh mesh, Vector2[] uv, int[] tris, List<int> selected, Vector4 st, int R, bool selectionBorder)
        {
            var weld = Weld(mesh.vertices);
            // A card with a reversed copy of its faces is still one sheet: the copy does not close its border.
            var seen = new HashSet<(int, int, int)>();
            bool Repeated(int a, int b, int c)
            {
                if (a > b) (a, b) = (b, a);
                if (b > c) (b, c) = (c, b);
                if (a > b) (a, b) = (b, a);
                return !seen.Add((a, b, c));
            }
            // Only an edge between two vertices of the selection is looked up below.
            var part = new bool[weld.Length];
            foreach (int ti in selected) for (int k = 0; k < 3; k++) part[weld[tris[ti * 3 + k]]] = true;
            var use = new Dictionary<long, int>(liltoon_MCR.MacaronEdgeKeyComparer.Instance);
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                var tt = mesh.GetTriangles(s);
                for (int i = 0; i + 2 < tt.Length; i += 3)
                {
                    int near = 0;
                    for (int k = 0; k < 3; k++) if (part[weld[tt[i + k]]]) near++;
                    if (near < 2 || Repeated(weld[tt[i]], weld[tt[i + 1]], weld[tt[i + 2]])) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int a = weld[tt[i + k]], b = weld[tt[i + (k + 1) % 3]];
                        if (a == b) continue;
                        long key = Key(a, b); use.TryGetValue(key, out int u); use[key] = u + 1;
                    }
                }
            }
            var selUse = new Dictionary<long, int>(liltoon_MCR.MacaronEdgeKeyComparer.Instance);
            seen.Clear();
            if (selectionBorder)
                foreach (int ti in selected)
                {
                    if (Repeated(weld[tris[ti * 3]], weld[tris[ti * 3 + 1]], weld[tris[ti * 3 + 2]])) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int a = weld[tris[ti * 3 + k]], b = weld[tris[ti * 3 + (k + 1) % 3]];
                        if (a == b) continue;
                        long key = Key(a, b); selUse.TryGetValue(key, out int u); selUse[key] = u + 1;
                    }
                }
            var lines = new bool[R * R];
            var corner = new Vector2[3];
            foreach (int ti in selected)
            {
                TriangleUv(uv, tris, ti, st, out corner[0], out corner[1], out corner[2]);
                for (int k = 0; k < 3; k++)
                {
                    int va = tris[ti * 3 + k], vb = tris[ti * 3 + (k + 1) % 3];
                    long key = Key(weld[va], weld[vb]);
                    bool edge = use.TryGetValue(key, out int u) && u == 1;
                    if (!edge && selectionBorder && selUse.TryGetValue(key, out int su) && su == 1) edge = true;
                    if (!edge) continue;
                    Vector2 a = corner[k] * R, b = corner[(k + 1) % 3] * R;
                    int steps = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude * 2f));
                    for (int s = 0; s <= steps; s++)
                    {
                        var p = Vector2.Lerp(a, b, s / (float)steps);
                        lines[Pixel(p.y, R) * R + Pixel(p.x, R)] = true;
                    }
                }
            }
            return lines;
        }

        /// <summary>
        /// Fade inside each shape (connected set of "inside" pixels) from its outline, or from the given edge pixels.
        /// Relative width: part of that shape's deepest distance. Shapes without any edge pixel stay opaque.
        /// </summary>
        static float[] InwardFade(EdgeFadeSettings c, bool[] inside, bool[] edges, int R, float pxWidthMm, float outside)
        {
            var source = new bool[R * R];
            for (int i = 0; i < source.Length; i++) source[i] = edges != null ? edges[i] : !inside[i];
            var dist = Edt(source, R, inside);
            var label = Label(inside, R, R, out int count);
            var maxD = new float[count];
            var hasEdge = new bool[count];
            for (int y = 0; y < R; y++)
                for (int x = 0; x < R; x++)
                {
                    int i = y * R + x, l = label[i];
                    if (l < 0) continue;
                    // A shape that fills the whole texture has nothing outside: measure from the texture border.
                    if (edges == null && float.IsInfinity(dist[i])) dist[i] = Mathf.Min(Mathf.Min(x, R - 1 - x), Mathf.Min(y, R - 1 - y)) + 1f;
                    maxD[l] = Mathf.Max(maxD[l], dist[i]);
                    if (edges == null)
                    {
                        if (x == 0 || y == 0 || x == R - 1 || y == R - 1 || !inside[i - 1] || !inside[i + 1] || !inside[i - R] || !inside[i + R]) hasEdge[l] = true;
                    }
                    else if (edges[i]) hasEdge[l] = true;
                }
            var fade = new float[R * R];
            for (int i = 0; i < fade.Length; i++)
            {
                int l = label[i];
                if (l < 0) { fade[i] = outside; continue; }
                if (!hasEdge[l]) { fade[i] = 1f; continue; }
                // Distances are measured between pixel centers: the outline pixel sits half a pixel inside.
                float d = Mathf.Max(0f, dist[i] - (edges == null ? 0.5f : 0f));
                float w = c.widthMode == EdgeFadeSettings.WidthMode.Relative ? Mathf.Max(maxD[l] * c.width, 0.75f) : Mathf.Max(pxWidthMm, 0.75f);
                fade[i] = FadeCurve(c, d / w);
            }
            return fade;
        }

        /// <summary>
        /// Exact Euclidean distance (pixels) to the nearest source pixel (Felzenszwalb &amp; Huttenlocher), for the
        /// wanted pixels only; the other values have no meaning.
        /// </summary>
        internal static float[] Edt(bool[] source, int R, bool[] wanted)
        {
            // Down and up along the columns, row by row: the vertical distance.
            var o = new float[R * R];
            for (int i = 0; i < o.Length; i++) o[i] = source[i] ? 0f : i >= R ? o[i - R] + 1f : float.PositiveInfinity;
            for (int i = o.Length - R - 1; i >= 0; i--) if (o[i + R] + 1f < o[i]) o[i] = o[i + R] + 1f;
            // Every squared distance is an integer, so the comparisons below are exact.
            var f = new double[R]; var v = new int[R]; var z = new double[R];
            for (int start = 0; start < o.Length; start += R)
            {
                int first = 0, last = R - 1;
                while (first < R && !wanted[start + first]) first++;
                if (first == R) continue;
                while (!wanted[start + last]) last--;
                int n = 0;
                for (int q = 0; q < R; q++)
                {
                    float h = o[start + q];
                    if (float.IsInfinity(h)) continue;
                    double fq = (double)h * h, s = double.NegativeInfinity;
                    while (n > 0)
                    {
                        int p = v[n - 1];
                        s = ((fq + (double)q * q) - (f[n - 1] + (double)p * p)) / (2.0 * q - 2.0 * p);
                        if (s > z[n - 1]) break;
                        n--;
                        s = double.NegativeInfinity;
                    }
                    v[n] = q; f[n] = fq; z[n] = s; n++;
                }
                if (n == 0) continue;
                int k = 0;
                for (int q = first; q <= last; q++)
                {
                    while (k + 1 < n && z[k + 1] < q) k++;
                    if (wanted[start + q]) o[start + q] = (float)Math.Sqrt((double)(q - v[k]) * (q - v[k]) + f[k]);
                }
            }
            return o;
        }

        static int[] Label(bool[] on, int width, int height, out int count, int[] reuse = null, Stack<int> reuseStack = null)
        {
            int length = width * height;
            var label = reuse ?? new int[length];
            for (int i = 0; i < length; i++) label[i] = -1;
            count = 0;
            var stack = reuseStack ?? new Stack<int>();
            stack.Clear();
            for (int s = 0; s < length; s++)
            {
                if (!on[s] || label[s] >= 0) continue;
                label[s] = count; stack.Push(s);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(); int x = i % width, y = i / width;
                    if (x > 0 && on[i - 1] && label[i - 1] < 0) { label[i - 1] = count; stack.Push(i - 1); }
                    if (x < width - 1 && on[i + 1] && label[i + 1] < 0) { label[i + 1] = count; stack.Push(i + 1); }
                    if (y > 0 && on[i - width] && label[i - width] < 0) { label[i - width] = count; stack.Push(i - width); }
                    if (y < height - 1 && on[i + width] && label[i + width] < 0) { label[i + width] = count; stack.Push(i + width); }
                }
                count++;
            }
            return label;
        }

        /// <summary>Median world size of one mask pixel over the selected triangles (meters).</summary>
        static float MetersPerPixel(Renderer renderer, Mesh mesh, Vector2[] uv, int[] tris, List<int> selected, Vector4 st, int R)
        {
            var world = WorldPositions(renderer, mesh);
            var ratios = new List<float>();
            foreach (int ti in selected)
                for (int k = 0; k < 3; k++)
                {
                    int a = tris[ti * 3 + k], b = tris[ti * 3 + (k + 1) % 3];
                    var du = new Vector2((uv[a].x - uv[b].x) * st.x, (uv[a].y - uv[b].y) * st.y) * R;
                    float pu = du.magnitude;
                    if (pu < 1e-3f) continue;
                    ratios.Add((world[a] - world[b]).magnitude / pu);
                }
            return ratios.Count > 0 ? Median(ratios) : 0f;
        }

        //------------------------------------------------------------------------------------------
        // Texture: background -> transparent

        /// <summary>
        /// 1 = drawing, 0 = background, soft in between. The background color is the median of the selection's outline
        /// (or the color set by hand); the alpha grows with the Oklab distance to it between a noise floor (taken from the
        /// outline) and the distance of the strongest colors of the drawing.
        /// </summary>
        private sealed class BackgroundScratch
        {
            internal readonly Vector3[] lab;
            internal readonly Color[] lin;
            internal readonly float[] distances, alpha;
            internal readonly bool[] filled, enclosed;
            internal readonly int[] spots;
            internal readonly Queue<int> queue = new Queue<int>();
            internal readonly Stack<int> stack = new Stack<int>();
            internal BackgroundScratch(int count, bool connected)
            {
                lab = new Vector3[count];
                lin = new Color[count];
                distances = new float[count];
                alpha = new float[count];
                if (connected)
                {
                    filled = new bool[count];
                    enclosed = new bool[count];
                    spots = new int[count];
                }
            }
        }

        static float[] Background(EdgeFadeSettings c, Color32[] px, int w, int h, bool[] covered, int R, RectInt rect, BackgroundScratch scratch, out Color key, out string info, List<string> warnings, string matName)
        {
            int width = rect.width, height = rect.height;
            int length = width * height;
            var lab = scratch.lab;
            var lin = scratch.lin;
            int bx = Mathf.Max(1, Mathf.Min(4, w / R)), by = Mathf.Max(1, Mathf.Min(4, h / R));
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    if (!covered[i]) continue;
                    // Box filter over the texels under this mask pixel (up to 4 x 4).
                    int sx = Mathf.Min(w - 1, (rect.x + x) * w / R), sy = Mathf.Min(h - 1, (rect.y + y) * h / R);
                    float rr = 0f, gg = 0f, bb = 0f; int n = 0;
                    for (int oy = 0; oy < by; oy++)
                        for (int ox = 0; ox < bx; ox++)
                        {
                            var p = px[Mathf.Min(h - 1, sy + oy) * w + Mathf.Min(w - 1, sx + ox)];
                            rr += ToLinear(p.r); gg += ToLinear(p.g); bb += ToLinear(p.b); n++;
                        }
                    lin[i] = new Color(rr / n, gg / n, bb / n, 1f);
                    lab[i] = Oklab(lin[i]);
                }
            bool Rim(int x, int y) { int i = y * width + x; return covered[i] && (x == 0 || y == 0 || x == width - 1 || y == height - 1 || !covered[i - 1] || !covered[i + 1] || !covered[i - width] || !covered[i + width]); }

            key = c.keyColor.linear;
            if (c.autoKey)
            {
                var rs = new List<float>(); var gs = new List<float>(); var bs = new List<float>();
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        if (Rim(x, y)) { int i = y * width + x; rs.Add(lin[i].r); gs.Add(lin[i].g); bs.Add(lin[i].b); }
                key = rs.Count > 0 ? new Color(Median(rs), Median(gs), Median(bs), 1f) : Color.white;
            }
            var keyLab = Oklab(key);
            var de = scratch.distances;
            for (int i = 0; i < length; i++) if (covered[i]) de[i] = (lab[i] - keyLab).magnitude;

            // Color to alpha: at or below t0 the pixel is background (alpha 0), at t1 and beyond it is drawing (alpha 1),
            // in between the alpha follows the distance, so faint strokes (brow tips) stay as faint, not cut off.
            var rimDe = new List<float>();
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    if (!covered[i]) continue;
                    if (Rim(x, y)) rimDe.Add(de[i]);
                }
            float t0 = Mathf.Max(0f, c.tolerance), t1 = t0 + Mathf.Max(0.005f, c.transition);
            info = EFText.F("底色 RGB({0},{1},{2})，容許度 {3:F3}，過渡 {4:F3}", Mathf.RoundToInt(key.gamma.r * 255), Mathf.RoundToInt(key.gamma.g * 255), Mathf.RoundToInt(key.gamma.b * 255), t0, t1 - t0);

            // How much of the outline really is background: a selection drawn edge to edge has no background to find.
            int rimBg = 0;
            foreach (var d in rimDe) if (d < Mathf.Lerp(t0, t1, 0.5f)) rimBg++;
            if (c.autoKey && rimDe.Count > 0 && rimBg < rimDe.Count * 0.6f)
                warnings.Add(EFText.F("{0}：選取範圍外圍的顏色不一致，自動判斷的底色可能不準。", matName));

            var alpha = scratch.alpha;
            for (int i = 0; i < length; i++)
            {
                if (!covered[i]) { alpha[i] = 1f; continue; }
                float a = Mathf.Clamp01((de[i] - t0) / (t1 - t0));
                alpha[i] = Mathf.Pow(a * a * (3f - 2f * a), c.gamma);
            }
            if (c.connectedOnly)
            {
                // Background colored areas enclosed by the drawing (highlights, the white of a ring) stay opaque: only
                // what the outline reaches through background-like pixels may become transparent. Every pixel that
                // would be even partly transparent must be reached, so a highlight keeps no see-through fringe.
                float reach = t1;
                var filled = scratch.filled;
                Array.Clear(filled, 0, length);
                var queue = scratch.queue;
                queue.Clear();
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int i = y * width + x;
                        if (Rim(x, y) && de[i] < reach) { filled[i] = true; queue.Enqueue(i); }
                    }
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue(); int x = i % width, y = i / width;
                    void Try(int j) { if (!filled[j] && covered[j] && de[j] < reach) { filled[j] = true; queue.Enqueue(j); } }
                    if (x > 0) Try(i - 1); if (x < width - 1) Try(i + 1); if (y > 0) Try(i - width); if (y < height - 1) Try(i + width);
                }
                // Small enclosed spots are highlights; a large enclosed area is background the outline did not reach
                // (an island whose border runs through the drawing).
                var enclosed = scratch.enclosed;
                int coveredCount = 0;
                for (int i = 0; i < length; i++) { if (covered[i]) coveredCount++; enclosed[i] = covered[i] && !filled[i] && de[i] < reach; }
                var spots = Label(enclosed, width, height, out int spotCount, scratch.spots, scratch.stack);
                var spotSize = new int[spotCount];
                for (int i = 0; i < length; i++) if (spots[i] >= 0) spotSize[spots[i]]++;
                for (int i = 0; i < length; i++)
                    if (spots[i] >= 0 && spotSize[spots[i]] < coveredCount * 0.25f) alpha[i] = 1f;
            }
            return alpha;
        }

        internal static float FadeCurve(EdgeFadeSettings c, float normalized)
        {
            float t = Mathf.Clamp01(normalized - c.edgeOffset);
            if (c.curve == EdgeFadeSettings.Curve.Smoothstep) t = t * t * (3f - 2f * t);
            t = Mathf.Pow(t, c.gamma);
            return Mathf.Lerp(c.alphaMin, c.alphaMax, t);
        }


        /// <summary>
        /// Texture coordinates of a triangle. Pieces laid out in another UV tile share the texture, so the triangle moves
        /// as a whole into the 0-1 tile that holds its center: wrapping each corner alone would tear a triangle that
        /// touches the border (a corner at exactly 1 would jump to 0).
        /// </summary>
        internal static void TriangleUv(Vector2[] uv, int[] tris, int ti, Vector4 st, out Vector2 a, out Vector2 b, out Vector2 c)
        {
            var scale = new Vector2(st.x, st.y); var offset = new Vector2(st.z, st.w);
            a = Vector2.Scale(uv[tris[ti * 3]], scale) + offset;
            b = Vector2.Scale(uv[tris[ti * 3 + 1]], scale) + offset;
            c = Vector2.Scale(uv[tris[ti * 3 + 2]], scale) + offset;
            Vector2 center = (a + b + c) / 3f;
            var tile = new Vector2(Mathf.Floor(center.x), Mathf.Floor(center.y));
            a -= tile; b -= tile; c -= tile;
        }

        /// <summary>Copies edge values a few pixels outward so filtering and mipmaps do not pull white into the fade.</summary>
        static void Dilate(float[] mask, bool[] covered, int R, int steps)
        {
            var state = new byte[covered.Length];      // 1 = has a value, 2 = waits in "next"
            List<int> now = new List<int>(), next = new List<int>();
            void Neighbor(int i) { if (state[i] == 0) { state[i] = 2; next.Add(i); } }
            void Spread(int i)
            {
                int x = i % R;
                if (x > 0) Neighbor(i - 1);
                if (x < R - 1) Neighbor(i + 1);
                if (i >= R) Neighbor(i - R);
                if (i < state.Length - R) Neighbor(i + R);
            }
            for (int i = 0; i < state.Length; i++) if (covered[i]) state[i] = 1;
            for (int i = 0; i < state.Length; i++) if (covered[i]) Spread(i);
            for (int s = 0; s < steps; s++)
            {
                (now, next) = (next, now);
                next.Clear();
                foreach (int i in now)
                {
                    int x = i % R;
                    float sum = 0f; int cnt = 0;
                    if (x > 0 && state[i - 1] == 1) { sum += mask[i - 1]; cnt++; }
                    if (x < R - 1 && state[i + 1] == 1) { sum += mask[i + 1]; cnt++; }
                    if (i >= R && state[i - R] == 1) { sum += mask[i - R]; cnt++; }
                    if (i < state.Length - R && state[i + R] == 1) { sum += mask[i + R]; cnt++; }
                    mask[i] = sum / cnt;
                }
                foreach (int i in now) state[i] = 1;
                foreach (int i in now) Spread(i);
            }
        }

        static float SampleBilinear(float[] m, int R, float u, float v)
        {
            float x = u * R - 0.5f, y = v * R - 0.5f;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(x), 0, R - 1), y0 = Mathf.Clamp(Mathf.FloorToInt(y), 0, R - 1);
            int x1 = Mathf.Min(x0 + 1, R - 1), y1 = Mathf.Min(y0 + 1, R - 1);
            float fx = Mathf.Clamp01(x - x0), fy = Mathf.Clamp01(y - y0);
            return Mathf.Lerp(Mathf.Lerp(m[y0 * R + x0], m[y0 * R + x1], fx), Mathf.Lerp(m[y1 * R + x0], m[y1 * R + x1], fx), fy);
        }

        static Vector3[] WorldPositions(Renderer renderer, Mesh mesh)
        {
            if (renderer is SkinnedMeshRenderer smr)
            {
                var baked = new Mesh();
                try
                {
                    smr.BakeMesh(baked, false);
                    var v = baked.vertices;
                    if (v.Length == mesh.vertexCount)
                    {
                        var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                        for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
                        return v;
                    }
                }
                finally { Object.DestroyImmediate(baked); }
            }
            var p = mesh.vertices;
            var l2w = renderer.transform.localToWorldMatrix;
            for (int i = 0; i < p.Length; i++) p[i] = l2w.MultiplyPoint3x4(p[i]);
            return p;
        }

        static int[] Weld(Vector3[] v)
        {
            var id = new int[v.Length];
            var map = new Dictionary<Vector3, int>();
            for (int i = 0; i < v.Length; i++)
            {
                if (map.TryGetValue(v[i], out int j)) id[i] = j;
                else { map[v[i]] = i; id[i] = i; }
            }
            return id;
        }

        static long Key(int a, int b) { return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; }


        /// <summary>Takes the background color out of the semi transparent pixels and fills the transparent ones with the nearest ink color.</summary>
        static void Unmix(EdgeFadeSettings c, Color32[] px, int w, int h, float[] keyAlpha, int R, bool[] covered, int[] label, Color[] keys)
        {
            if (c.unmix <= 0f) return;
            var ink = new bool[w * h];
            var opaque = new Queue<int>();
            int[] columns = new int[w], rows = new int[h];
            for (int x = 0; x < w; x++) columns[x] = Mathf.Min(R - 1, x * R / w);
            for (int y = 0; y < h; y++) rows[y] = Mathf.Min(R - 1, y * R / h) * R;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int ri = rows[y] + columns[x];
                    if (!covered[ri]) continue;
                    float a = SampleBilinear(keyAlpha, R, (x + 0.5f) / w, (y + 0.5f) / h);
                    int i = y * w + x;
                    if (a >= 0.999f) { ink[i] = true; opaque.Enqueue(i); continue; }
                    if (a < 0.02f) continue;
                    var p = px[i];
                    var key = keys[Mathf.Max(0, label[ri])];
                    float rr = ToLinear(p.r), gg = ToLinear(p.g), bb = ToLinear(p.b);
                    float inv = 1f / Mathf.Max(a, 0.05f);
                    var o = new Color(Mathf.Clamp01((rr - (1f - a) * key.r) * inv), Mathf.Clamp01((gg - (1f - a) * key.g) * inv), Mathf.Clamp01((bb - (1f - a) * key.b) * inv));
                    // Weak pixels barely show and are the most error prone to unmix (it divides by alpha): they keep
                    // their own color, which also avoids a dark fringe along the outline.
                    o = Color.Lerp(new Color(rr, gg, bb), o, c.unmix * Mathf.Clamp01((a - 0.2f) / 0.5f));
                    px[i] = new Color32(ToGamma(o.r), ToGamma(o.g), ToGamma(o.b), p.a);
                    if (a >= 0.5f) { ink[i] = true; opaque.Enqueue(i); }
                }
            // Fill the (now transparent) background with the nearest ink color: no white fringe from filtering / mipmaps.
            while (opaque.Count > 0)
            {
                int i = opaque.Dequeue(); int x = i % w, y = i / w;
                void Spread(int j, int jx, int jy)
                {
                    if (ink[j] || !covered[rows[jy] + columns[jx]]) return;
                    ink[j] = true;
                    var s = px[i]; var d = px[j];
                    px[j] = new Color32(s.r, s.g, s.b, d.a);
                    opaque.Enqueue(j);
                }
                if (x > 0) Spread(i - 1, x - 1, y); if (x < w - 1) Spread(i + 1, x + 1, y); if (y > 0) Spread(i - w, x, y - 1); if (y < h - 1) Spread(i + w, x, y + 1);
            }
        }

        static float Median(List<float> v) { v.Sort(); return v[v.Count / 2]; }
        private static readonly float[] GammaToLinearBytes = BuildGammaTable();

        private static float[] BuildGammaTable()
        {
            var values = new float[256];
            for (int i = 0; i < values.Length; i++)
                values[i] = Mathf.GammaToLinearSpace(i / 255f);
            return values;
        }

        static float ToLinear(byte b) { return GammaToLinearBytes[b]; }
        static byte ToGamma(float v) { return (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(v)) * 255f), 0, 255); }

        static Vector3 Oklab(Color c)
        {
            float l = 0.4122214708f * c.r + 0.5363325363f * c.g + 0.0514459929f * c.b;
            float m = 0.2119034982f * c.r + 0.6806995451f * c.g + 0.1073969566f * c.b;
            float s = 0.0883024619f * c.r + 0.2817188376f * c.g + 0.6299787005f * c.b;
            l = Mathf.Pow(Mathf.Max(l, 0f), 1f / 3f); m = Mathf.Pow(Mathf.Max(m, 0f), 1f / 3f); s = Mathf.Pow(Mathf.Max(s, 0f), 1f / 3f);
            return new Vector3(
                0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
        }

        //------------------------------------------------------------------------------------------
        // Textures

        /// <summary>Reads any texture (no Read/Write needed) as sRGB-encoded bytes.</summary>
        internal static Color32[] ReadTexture(Texture src, out int w, out int h)
        {
            w = src.width; h = src.height;
            bool linear = src is Texture2D t2 && !GraphicsFormatUtility.IsSRGBFormat(t2.graphicsFormat);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Texture2D tex = null;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                return tex.GetPixels32();
            }
            finally
            {
                if (tex) Object.DestroyImmediate(tex);
                if (RenderTexture.active == rt) RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        static Texture2D MaskTexture(float[] mask, int R, string name)
        {
            var tex = new Texture2D(R, R, TextureFormat.R8, true, true) { name = name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var bytes = new byte[R * R];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(mask[i] * 255f), 0, 255);
            tex.SetPixelData(bytes, 0);
            tex.Apply(true, false);
            return tex;
        }

        static Texture2D ColorTexture(Color32[] px, int w, int h, Texture like, string name)
        {
            bool linear = like is Texture2D t2 && !GraphicsFormatUtility.IsSRGBFormat(t2.graphicsFormat);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, linear) { name = name, wrapMode = like.wrapMode, filterMode = like.filterMode, anisoLevel = like.anisoLevel, hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }
    }
}
