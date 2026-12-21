using UnityEngine;

namespace liltoon_MCR
{
    // Editor-only geometry for UV tools. All scratch buffers belong to the calling window.
    public static class MacaronUv
    {
        public static float SegmentDistSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len = Vector2.Dot(ab, ab);
            float t = len > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len) : 0f;
            return (a + ab * t - p).sqrMagnitude;
        }

        private static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

        public static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = Cross(b - a, c - a);
            if (Mathf.Abs(area) < 1e-12f) return false;
            float x = Cross(b - a, p - a), y = Cross(c - b, p - b), z = Cross(a - c, p - c);
            return area > 0f ? x >= -1e-8f && y >= -1e-8f && z >= -1e-8f : x <= 1e-8f && y <= 1e-8f && z <= 1e-8f;
        }

        private static Vector2 ToScreen(Vector2 p, Rect r)
        {
            return new Vector2(r.x + p.x * r.width, r.yMax - p.y * r.height);
        }

        public static void FillScreenCache(Rect image, Vector2[] uv, int[] indices, int triangleCount,
            Vector3[] screenUV, Vector3[] lines)
        {
            for (int i = 0; i < uv.Length; i++) screenUV[i] = ToScreen(uv[i], image);
            for (int t = 0; t < triangleCount; t++)
            {
                Vector3 a = screenUV[indices[t * 3]], b = screenUV[indices[t * 3 + 1]], c = screenUV[indices[t * 3 + 2]];
                int k = t * 6;
                lines[k] = a; lines[k + 1] = b;
                lines[k + 2] = b; lines[k + 3] = c;
                lines[k + 4] = c; lines[k + 5] = a;
            }
        }

        // Edge Fade and Eye AO historically reconstruct even unclipped endpoints.
        // Keep that rounding separate from the brush tools, which preserve exact endpoints.
        public static bool ClipLineRect(ref Vector2 a, ref Vector2 b, float w, float h, bool reconstructEndpoints = false)
        {
            float dx = b.x - a.x, dy = b.y - a.y;
            float t0 = 0f, t1 = 1f;
            if (!ClipTest(-dx, a.x, ref t0, ref t1)) return false;
            if (!ClipTest(dx, w - a.x, ref t0, ref t1)) return false;
            if (!ClipTest(-dy, a.y, ref t0, ref t1)) return false;
            if (!ClipTest(dy, h - a.y, ref t0, ref t1)) return false;
            if (reconstructEndpoints || t1 < 1f) b = new Vector2(a.x + t1 * dx, a.y + t1 * dy);
            if (reconstructEndpoints || t0 > 0f) a = new Vector2(a.x + t0 * dx, a.y + t0 * dy);
            return true;
        }

        private static bool ClipTest(float p, float q, ref float t0, ref float t1)
        {
            if (Mathf.Abs(p) < 1e-8f) return q >= 0f;
            float r = q / p;
            if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        // Sutherland-Hodgman clipping. Supply two distinct buffers of at least seven vertices.
        // After the fourth pass the result is in polyA.
        public static int ClipPolygonRect(Vector2 a, Vector2 b, Vector2 c, float w, float h, Vector2[] polyA, Vector2[] polyB)
        {
            polyA[0] = a; polyA[1] = b; polyA[2] = c;
            int n = 3;
            for (int edge = 0; edge < 4; edge++)
            {
                Vector2[] src = (edge & 1) == 0 ? polyA : polyB;
                Vector2[] dst = (edge & 1) == 0 ? polyB : polyA;
                int outCount = 0;
                if (n > 0)
                {
                    Vector2 prev = src[n - 1];
                    bool prevIn = IsInsideClipEdge(prev, edge, w, h);
                    for (int i = 0; i < n; i++)
                    {
                        Vector2 cur = src[i];
                        bool curIn = IsInsideClipEdge(cur, edge, w, h);
                        if (curIn)
                        {
                            if (!prevIn) dst[outCount++] = IntersectClipEdge(prev, cur, edge, w, h);
                            dst[outCount++] = cur;
                        }
                        else if (prevIn)
                        {
                            dst[outCount++] = IntersectClipEdge(prev, cur, edge, w, h);
                        }
                        prev = cur;
                        prevIn = curIn;
                    }
                }
                n = outCount;
                if (n == 0) return 0;
            }
            return n;
        }

        private static bool IsInsideClipEdge(Vector2 p, int edge, float w, float h)
        {
            switch (edge)
            {
                case 0: return p.x >= 0f;
                case 1: return p.x <= w;
                case 2: return p.y >= 0f;
                default: return p.y <= h;
            }
        }

        private static Vector2 IntersectClipEdge(Vector2 a, Vector2 b, int edge, float w, float h)
        {
            float t;
            switch (edge)
            {
                case 0: t = (0f - a.x) / (b.x - a.x); return new Vector2(0f, a.y + t * (b.y - a.y));
                case 1: t = (w - a.x) / (b.x - a.x); return new Vector2(w, a.y + t * (b.y - a.y));
                case 2: t = (0f - a.y) / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), 0f);
                default: t = (h - a.y) / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), h);
            }
        }

        public static void EmitClippedTriangle(Vector2 v0, Vector2 v1, Vector2 v2, float w, float h, Vector2[] bufA, Vector2[] bufB)
        {
            float minX = Mathf.Min(v0.x, Mathf.Min(v1.x, v2.x));
            float maxX = Mathf.Max(v0.x, Mathf.Max(v1.x, v2.x));
            if (maxX < 0f || minX > w) return;
            float minY = Mathf.Min(v0.y, Mathf.Min(v1.y, v2.y));
            float maxY = Mathf.Max(v0.y, Mathf.Max(v1.y, v2.y));
            if (maxY < 0f || minY > h) return;

            if (minX >= 0f && maxX <= w && minY >= 0f && maxY <= h)
            {
                GL.Vertex3(v0.x, v0.y, 0f);
                GL.Vertex3(v1.x, v1.y, 0f);
                GL.Vertex3(v2.x, v2.y, 0f);
                return;
            }

            int count = ClipPolygonRect(v0, v1, v2, w, h, bufA, bufB);
            for (int i = 1; i + 1 < count; i++)
            {
                GL.Vertex3(bufA[0].x, bufA[0].y, 0f);
                GL.Vertex3(bufA[i].x, bufA[i].y, 0f);
                GL.Vertex3(bufA[i + 1].x, bufA[i + 1].y, 0f);
            }
        }

        public static void DrawClippedCircle(Vector2 center, float radius, float w, float h, int segments = 36)
        {
            if (center.x + radius < 0f || center.x - radius > w || center.y + radius < 0f || center.y - radius > h) return;
            float step = Mathf.PI * 2f / segments;
            Vector2 prev = new Vector2(center.x + radius, center.y);
            for (int i = 1; i <= segments; i++)
            {
                float ang = i * step;
                Vector2 next = new Vector2(center.x + Mathf.Cos(ang) * radius, center.y + Mathf.Sin(ang) * radius);
                Vector2 a = prev, b = next;
                if (ClipLineRect(ref a, ref b, w, h))
                {
                    GL.Vertex3(a.x, a.y, 0f);
                    GL.Vertex3(b.x, b.y, 0f);
                }
                prev = next;
            }
        }
    }
}
