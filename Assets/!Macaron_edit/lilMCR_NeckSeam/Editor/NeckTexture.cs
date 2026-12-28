using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace liltoon_MCR.NeckSeam
{
    internal sealed class NeckCoverage
    {
        internal struct Hit { public int Pixel, A, B, C; public float WA, WB, WC; }

        public int Width, Height;
        public float[] Amount;
        public bool[] Covered;
        public readonly List<Hit> Hits = new List<Hit>();
        public readonly List<KeyValuePair<int, int>> Padding = new List<KeyValuePair<int, int>>();    // texel, the hit it copies
        public NeckField Field;

        // Per-vertex values interpolated over the texel's triangle. Values outside the working region are zero.
        internal bool Mix(Vector4[] values, Hit h, out Vector4 result)
        {
            result = values[h.A] * h.WA + values[h.B] * h.WB + values[h.C] * h.WC;
            return true;
        }

        // Interpolation limited to vertices that have a nearest seam point, for values tied to one.
        internal bool MixReached(Vector4[] values, Hit h, out Vector4 result)
        {
            result = Vector4.zero;
            float total = 0;
            if (Field.Reached(h.A)) { result += values[h.A] * h.WA; total += h.WA; }
            if (Field.Reached(h.B)) { result += values[h.B] * h.WB; total += h.WB; }
            if (Field.Reached(h.C)) { result += values[h.C] * h.WC; total += h.WC; }
            if (total <= 1e-6f) return false;
            result /= total;
            return true;
        }

        internal Vector2 TexelUV(int pixel) => new Vector2((pixel % Width + .5f) / Width, (pixel / Width + .5f) / Height);

        internal void Pad<T>(T[] pixels)
        {
            foreach (var p in Padding) pixels[p.Key] = pixels[p.Value];
        }
    }

    internal static class NeckTexture
    {
        internal sealed class Result
        {
            public Texture2D Color, Mask;
            public bool Baked;
        }

        internal static Vector2Int OutputSize(Material material, int maxSize)
        {
            int device = SystemInfo.maxTextureSize;
            int limit = device > 0 ? Mathf.Min(maxSize, device) : maxSize;
            return NeckImage.SizeOf(material.GetTexture(NeckLook.Main), limit);
        }

        internal static NeckCoverage Cover(NeckField field, NeckLook look, Vector2Int size, int padding)
        {
            int vertices = field.Positions.Length;
            if (field.UV.Length != vertices) throw new ArgumentException(NeckText.Pick("網格資料與預覽不一致，請重新產生預覽。", "The mesh data no longer matches. Generate the preview again.", "メッシュのデータが一致しません。プレビューを作り直してください。", "메시 데이터가 일치하지 않습니다. 미리보기를 다시 생성하세요."));
            int width = size.x, height = size.y, count = width * height;
            var cov = new NeckCoverage { Width = width, Height = height, Amount = new float[count], Covered = new bool[count], Field = field };
            var amount = field.Amount;
            var hitOf = new int[count];
            for (int i = 0; i < count; i++) hitOf[i] = -1;
            var uvs = new Vector2[vertices];
            for (int v = 0; v < vertices; v++) uvs[v] = look.MainUV(field.UV[v]);
            var tris = field.Triangles;
            int minX = 0, maxX = width - 1, minY = 0, maxY = height - 1;
            // The triangles away from the seam only stop the padding, so they are drawn second and only around the texels found first.
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    if (cov.Hits.Count == 0) break;
                    minX = width; maxX = -1; minY = height; maxY = -1;
                    foreach (var h in cov.Hits)
                    {
                        int hx = h.Pixel % width, hy = h.Pixel / width;
                        minX = Mathf.Min(minX, hx); maxX = Mathf.Max(maxX, hx); minY = Mathf.Min(minY, hy); maxY = Mathf.Max(maxY, hy);
                    }
                    minX = Mathf.Max(minX - padding, 0); maxX = Mathf.Min(maxX + padding, width - 1);
                    minY = Mathf.Max(minY - padding, 0); maxY = Mathf.Min(maxY + padding, height - 1);
                }
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    Vector2 pa = uvs[a], pb = uvs[b], pc = uvs[c];
                    bool affected = Mathf.Max(amount[a], Mathf.Max(amount[b], amount[c])) > 1e-4f;
                    if (affected != (pass == 0)) continue;
                    bool inside = InTile(pa) && InTile(pb) && InTile(pc);
                    if (affected && !inside)
                        throw new ArgumentException(NeckText.Pick("接縫附近的 UV 套用材質縮放與偏移後，必須落在 0–1 範圍內。",
                            "Seam UVs must stay in the 0–1 tile after material tiling and offset.",
                            "境界付近の UV はマテリアルのタイリング・オフセット適用後に 0–1 に収まる必要があります。",
                            "타일링과 오프셋 적용 후 경계 근처 UV는 0–1 범위여야 합니다."));
                    if (!inside) continue;
                    Vector2 ab = pb - pa, ac = pc - pa;
                    float det = Cross(ab, ac);
                    if (Mathf.Abs(det) < 1e-12f) continue;
                    int left = Mathf.Max(First(pa.x, pb.x, pc.x, width), minX), right = Mathf.Min(Last(pa.x, pb.x, pc.x, width), maxX);
                    int bottom = Mathf.Max(First(pa.y, pb.y, pc.y, height), minY), top = Mathf.Min(Last(pa.y, pb.y, pc.y, height), maxY);
                    for (int y = bottom; y <= top; y++)
                        for (int x = left; x <= right; x++)
                        {
                            Vector2 ap = new Vector2((x + 0.5f) / width, (y + 0.5f) / height) - pa;
                            float v = Cross(ap, ac) / det, w = Cross(ab, ap) / det, u = 1f - v - w;
                            if (u < -1e-6f || v < -1e-6f || w < -1e-6f) continue;
                            int pixel = y * width + x;
                            cov.Covered[pixel] = true;
                            if (!affected) continue;
                            float here = Mathf.Clamp01(u * amount[a] + v * amount[b] + w * amount[c]);
                            if (here <= 1e-4f || here <= cov.Amount[pixel]) continue;
                            cov.Amount[pixel] = here;
                            var hit = new NeckCoverage.Hit { Pixel = pixel, A = a, B = b, C = c, WA = u, WB = v, WC = w };
                            if (hitOf[pixel] >= 0) cov.Hits[hitOf[pixel]] = hit;
                            else { hitOf[pixel] = cov.Hits.Count; cov.Hits.Add(hit); }
                        }
                }
            }
            if (cov.Hits.Count == 0)
                throw new InvalidOperationException(NeckText.Pick("此解析度下沒有任何貼圖像素落在接縫範圍內。請提高解析度、加寬融合寬度或檢查材質槽。",
                    "No texels fall inside the seam range. Increase the resolution or blend width, or check the slot.",
                    "境界範囲に入るテクセルがありません。解像度やなじませ幅を上げるか、スロットを確認してください。",
                    "경계 범위에 해당하는 텍셀이 없습니다. 해상도나 혼합 폭을 늘리거나 슬롯을 확인하세요."));
            BuildPadding(cov, padding);
            return cov;
        }

        static readonly Vector2Int[] Around =
        {
            new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1), new Vector2Int(-1, 0),
            new Vector2Int(1, 0), new Vector2Int(-1, 1), new Vector2Int(0, 1), new Vector2Int(1, 1)
        };

        static void BuildPadding(NeckCoverage cov, int padding)
        {
            if (padding <= 0) return;
            int width = cov.Width, height = cov.Height;
            var owner = new int[width * height];
            for (int i = 0; i < owner.Length; i++) owner[i] = -1;
            var ring = new List<int>(cov.Hits.Count);
            foreach (var h in cov.Hits) { owner[h.Pixel] = h.Pixel; ring.Add(h.Pixel); }
            for (int step = 0; step < padding && ring.Count > 0; step++)
            {
                var outer = new List<int>();
                foreach (int p in ring)
                {
                    int px = p % width, py = p / width;
                    foreach (var o in Around)
                    {
                        int qx = px + o.x, qy = py + o.y;
                        if ((uint)qx >= (uint)width || (uint)qy >= (uint)height) continue;
                        int q = qy * width + qx;
                        if (cov.Covered[q] || owner[q] >= 0) continue;
                        owner[q] = owner[p];
                        outer.Add(q);
                        cov.Padding.Add(new KeyValuePair<int, int>(q, owner[p]));
                    }
                }
                ring = outer;
            }
        }

        // gains: per vertex, log of the per-channel factor each texel is multiplied by.
        internal static Result Bake(NeckCoverage cov, Vector4[] gains, Material material, NeckLook look)
        {
            int width = cov.Width, height = cov.Height, count = width * height;
            bool bake = NeckLook.Adjusted(material);
            bool linear = NeckImage.Linear;
            var source = look.MainImage;
            if (source == null || source.Width != width || source.Height != height)
                source = NeckImage.Read(material.GetTexture(NeckLook.Main), new Vector2Int(width, height));
            var output = new Color32[count];
            if (source != null) Array.Copy(source.Pixels, output, count);
            else for (int i = 0; i < count; i++) output[i] = new Color32(255, 255, 255, 255);
            if (bake) look.Bake(output, width, height);
            foreach (var h in cov.Hits)
            {
                cov.Mix(gains, h, out var g);
                var stored = output[h.Pixel];
                Color c = NeckImage.Decode(stored, linear);
                c.r *= Mathf.Exp(g.x); c.g *= Mathf.Exp(g.y); c.b *= Mathf.Exp(g.z);
                output[h.Pixel] = NeckImage.Encode(c, stored.a, linear);
            }
            cov.Pad(output);
            var amount = (float[])cov.Amount.Clone();
            cov.Pad(amount);
            var mask = new Color32[count];
            for (int i = 0; i < count; i++) { byte k = NeckImage.Byte(amount[i]); mask[i] = new Color32(k, k, k, 255); }
            Texture2D colorTex = null, maskTex = null;
            try
            {
                colorTex = Make(output, width, height, false, material.name + "_Neck");
                maskTex = Make(mask, width, height, true, material.name + "_NeckMask");
                return new Result { Color = colorTex, Mask = maskTex, Baked = bake };
            }
            catch
            {
                if (colorTex) Object.DestroyImmediate(colorTex);
                if (maskTex) Object.DestroyImmediate(maskTex);
                throw;
            }
        }

        internal static Texture2D Make(Color32[] pixels, int width, int height, bool linear, string name)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, linear) { name = name, hideFlags = HideFlags.HideAndDontSave };
            try
            {
                tex.SetPixels32(pixels);
                tex.Apply(false, false);
                return tex;
            }
            catch { Object.DestroyImmediate(tex); throw; }
        }

        static bool InTile(Vector2 uv) => uv.x >= -1e-5f && uv.x <= 1.00001f && uv.y >= -1e-5f && uv.y <= 1.00001f;
        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        static int First(float a, float b, float c, int n) =>
            Mathf.Clamp(Mathf.CeilToInt(Mathf.Min(a, Mathf.Min(b, c)) * n - 0.50001f), 0, n - 1);
        static int Last(float a, float b, float c, int n) =>
            Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(a, Mathf.Max(b, c)) * n - 0.49999f), 0, n - 1);
    }
}
