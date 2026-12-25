#if LILMCR_VRCSDK_AVATARS
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// The skin between the breasts at rest, on a grid over height and depth: how far each side is from the middle, what share of
    /// its breast's movement it makes, and whether one can look into the valley there. Skin Press reads it as a small texture and
    /// moves both sides with their bones, so the contact fits whatever the avatar looks like and wears.
    /// The grid's center is the middle at the height and depth of the left mark. Lengths are metres at avatar scale 1.
    /// </summary>
    internal sealed class SoftInner
    {
        public const int Cells = 32;                // MCR_PRESS_CELLS of the shader
        const int Fine = 4, Lines = Cells * Fine;   // measured on a finer grid
        const float Wide = 1.25f;                   // the grid reaches this much of the radius up, down, back and forward
        const float Least = 0.02f;                  // skin that follows its breast less belongs to the chest
        const float Smooth = 0.7f;                  // cells
        const float Closed = 0.2f, Open = 0.5f;     // depth of the valley, of the radius: clothes span it up to here, a contact from here on

        public float half;                          // the grid from its center to its edges
        public Vector2 right;                       // how much higher and further in front than the left mark the right one is
        /// <summary>Left half, then right half; across: height, down: depth.</summary>
        readonly float[] distance = new float[2 * Cells * Cells], share = new float[2 * Cells * Cells], open = new float[2 * Cells * Cells];
        Texture2D picture;

        static int At(int side, int up, int front) { return (side * Cells + up) * Cells + front; }

        public float Distance(bool right, float up, float front) { return Read(distance, right, up, front); }
        public float Share(bool right, float up, float front) { return Read(share, right, up, front); }
        /// <summary>0: clothes or skin reach from one side to the other in front. 1: a valley, whose walls press on each other.</summary>
        public float OpenAt(bool right, float up, float front) { return Read(open, right, up, front); }

        /// <summary>As the graphics card reads it.</summary>
        float Read(float[] from, bool right, float up, float front)
        {
            float u = Mathf.Clamp((up / half + 1f) * 0.5f * Cells - 0.5f, 0f, Cells - 1f), v = Mathf.Clamp((front / half + 1f) * 0.5f * Cells - 0.5f, 0f, Cells - 1f);
            int i = Mathf.Min((int)u, Cells - 2), j = Mathf.Min((int)v, Cells - 2), s = right ? 1 : 0;
            return Mathf.Lerp(Mathf.Lerp(from[At(s, i, j)], from[At(s, i + 1, j)], u - i), Mathf.Lerp(from[At(s, i, j + 1)], from[At(s, i + 1, j + 1)], u - i), v - j);
        }

        /// <summary>
        /// What the materials read. Upper half: distance, share, open. Lower half: how distance and share change upwards and forward,
        /// so the normals of the contact stay smooth. Made once; it belongs to whoever builds the materials. As much again is left
        /// empty: a build lists the clothes that are switched in game there, and only then lets go of the readable copy.
        /// </summary>
        public Texture2D Picture
        {
            get
            {
                if (picture != null) return picture;
                var pixels = new Color[8 * Cells * Cells];
                float step = 2f * half / Cells;
                for (int s = 0; s < 2; s++)
                    for (int i = 0; i < Cells; i++)
                        for (int j = 0; j < Cells; j++)
                        {
                            int at = At(s, i, j), i0 = Mathf.Max(i - 1, 0), i1 = Mathf.Min(i + 1, Cells - 1), j0 = Mathf.Max(j - 1, 0), j1 = Mathf.Min(j + 1, Cells - 1);
                            Vector2 Slope(float[] of)
                            {
                                return new Vector2((of[At(s, i1, j)] - of[At(s, i0, j)]) / ((i1 - i0) * step), (of[At(s, i, j1)] - of[At(s, i, j0)]) / ((j1 - j0) * step));
                            }
                            Vector2 d = Slope(distance), w = Slope(share);
                            pixels[j * 2 * Cells + s * Cells + i] = new Color(distance[at], share[at], open[at], 0f);
                            pixels[(j + Cells) * 2 * Cells + s * Cells + i] = new Color(d.x, d.y, w.x, w.y);
                        }
                picture = new Texture2D(2 * Cells, 4 * Cells, TextureFormat.RGBAHalf, false, true)
                {
                    name = "MCR_SoftBreasts",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 0,
                };
                picture.SetPixels(pixels);
                picture.Apply(false, false);
                return picture;
            }
        }

        /// <summary>The avatar in chest space: across from the middle, up, forward, as shares of the radius.</summary>
        sealed class Seen
        {
            public Vector3[] at;
            public float[] share;       // left below 0, right above
            public int[] triangles;
            public bool[] moves;        // per triangle: hangs together with something that follows a breast
        }

        /// <summary>
        /// Hair, a tie or a pendant in front of the breasts does not span them. Its pieces have no weight on either side,
        /// while clothes hang together with skin or cloth that has, even where their own middle has none.
        /// </summary>
        static bool[] Moving(Seen s)
        {
            var first = new Dictionary<Vector3, int>();
            var root = new int[s.at.Length];
            for (int v = 0; v < root.Length; v++) root[v] = -1;
            int Root(int v)
            {
                while (root[v] != v) v = root[v] = root[root[v]];
                return v;
            }
            // Vertices are split at UV borders and hard edges.
            foreach (int v in s.triangles)
            {
                if (root[v] >= 0) continue;
                var place = new Vector3(Mathf.Round(s.at[v].x * 1e4f), Mathf.Round(s.at[v].y * 1e4f), Mathf.Round(s.at[v].z * 1e4f));
                if (first.TryGetValue(place, out int same)) root[v] = same;
                else { first.Add(place, v); root[v] = v; }
            }
            for (int i = 0; i < s.triangles.Length; i += 3)
            {
                int a = Root(s.triangles[i]);
                root[Root(s.triangles[i + 1])] = a;
                root[Root(s.triangles[i + 2])] = Root(a);
            }
            var follows = new bool[root.Length];
            foreach (int v in s.triangles)
                if (Mathf.Abs(s.share[v]) >= Least) follows[Root(v)] = true;
            var moves = new bool[s.triangles.Length / 3];
            for (int i = 0; i < moves.Length; i++) moves[i] = follows[Root(s.triangles[3 * i])];
            return moves;
        }

        /// <summary>The least value a triangle has at every place of the grid. z of a corner is the value, w comes along.</summary>
        static void Draw(Vector4 a, Vector4 b, Vector4 c, float[] least, float[] along)
        {
            float area = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
            if (!(Mathf.Abs(area) > 1e-9f)) return;
            float Line(float place) { return (place / Wide + 1f) * 0.5f * Lines - 0.5f; }
            int x0 = Mathf.Max(0, Mathf.CeilToInt(Line(Mathf.Min(a.x, Mathf.Min(b.x, c.x))))), x1 = Mathf.Min(Lines - 1, Mathf.FloorToInt(Line(Mathf.Max(a.x, Mathf.Max(b.x, c.x)))));
            int y0 = Mathf.Max(0, Mathf.CeilToInt(Line(Mathf.Min(a.y, Mathf.Min(b.y, c.y))))), y1 = Mathf.Min(Lines - 1, Mathf.FloorToInt(Line(Mathf.Max(a.y, Mathf.Max(b.y, c.y)))));
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    float px = Place(x), py = Place(y);
                    float u = ((px - a.x) * (c.y - a.y) - (c.x - a.x) * (py - a.y)) / area;
                    float v = ((b.x - a.x) * (py - a.y) - (px - a.x) * (b.y - a.y)) / area;
                    if (u < -1e-5f || v < -1e-5f || u + v > 1.00001f) continue;
                    float value = a.z + (b.z - a.z) * u + (c.z - a.z) * v;
                    int at = x * Lines + y;
                    if (value >= least[at]) continue;
                    least[at] = value;
                    if (along != null) along[at] = a.w + (b.w - a.w) * u + (c.w - a.w) * v;
                }
        }

        static float Place(int line) { return ((line + 0.5f) / Lines * 2f - 1f) * Wide; }

        static float[] Empty(int n) { var a = new float[n]; for (int i = 0; i < n; i++) a[i] = float.MaxValue; return a; }

        /// <summary>
        /// How deep one can look between the breasts from the front, for every height. Clothes that span them close the valley:
        /// they fold where the sides meet, and there is nothing to press flat.
        /// </summary>
        static float[] Depth(List<Seen> all)
        {
            float[] front = Empty(Lines * Lines);
            foreach (Seen s in all)
                for (int i = 0; i < s.triangles.Length; i += 3)
                {
                    if (!s.moves[i / 3]) continue;
                    Vector3 a = s.at[s.triangles[i]], b = s.at[s.triangles[i + 1]], c = s.at[s.triangles[i + 2]];
                    Draw(new Vector4(a.y, a.x, -a.z), new Vector4(b.y, b.x, -b.z), new Vector4(c.y, c.x, -c.z), front, null);
                }
            var depth = new float[Lines];
            for (int y = 0; y < Lines; y++)
            {
                float most = -9f, middle = 9f;
                for (int x = 0; x < Lines; x++)
                {
                    float across = Mathf.Abs(Place(x)), z = front[y * Lines + x] == float.MaxValue ? -9f : -front[y * Lines + x];
                    if (across < 1f) most = Mathf.Max(most, z);
                    if (across < 0.06f) middle = Mathf.Min(middle, z);
                }
                depth[y] = most - middle;
            }
            return depth;
        }

        void Side(List<Seen> all, int side, float[] depth, float room, float unit)
        {
            float sign = side == 0 ? -1f : 1f;
            float[] near = Empty(Lines * Lines), follow = new float[Lines * Lines];
            foreach (Seen s in all)
            {
                for (int i = 0; i < s.triangles.Length; i += 3)
                {
                    int a = s.triangles[i], b = s.triangles[i + 1], c = s.triangles[i + 2];
                    float wa = sign * s.share[a], wb = sign * s.share[b], wc = sign * s.share[c];
                    if (wa < Least && wb < Least && wc < Least) continue;
                    Vector4 Corner(Vector3 p, float w) { return new Vector4(p.y, p.z, sign * p.x, Mathf.Max(w, 0f)); }
                    Draw(Corner(s.at[a], wa), Corner(s.at[b], wb), Corner(s.at[c], wc), near, follow);
                }
            }

            float[] far = new float[Lines * Lines], moves = new float[Lines * Lines], opens = new float[Lines];
            var known = new bool[Lines];
            for (int y = 0; y < Lines; y++)
            {
                int row = y * Lines, first = -1, last = -1;
                for (int z = 0; z < Lines; z++)
                    if (near[row + z] < room) { if (first < 0) first = z; last = z; }
                if (first < 0) continue;
                known[y] = true;
                opens[y] = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Closed, Open, depth[y]));
                // From the front backwards it only gets closer: behind the first skin that reaches the middle there is a body, which
                // follows less and less towards the ribs.
                float best = float.MaxValue, start = 0f, share = 0f;
                for (int z = last; z >= 0; z--)
                {
                    float x = Mathf.Max(near[row + z], 0f);
                    if (near[row + z] < room && x <= best + 0.02f)
                    {
                        best = Mathf.Min(best, x);
                        start = Place(z);
                        share = follow[row + z];
                        moves[row + z] = share;
                    }
                    else moves[row + z] = share * Mathf.Clamp01((Place(z) + 0.95f * Wide) / Mathf.Max(start + 0.95f * Wide, 1e-3f));
                    far[row + z] = best;
                }
                // Clothes that span the valley move with the breasts beside it, not as the seam in the middle does.
                if (opens[y] < 1f)
                {
                    float beside = 0f;
                    for (int z = last, n = 0; z >= 0 && n < 6; z--)
                        if (near[row + z] < 0.35f) { beside = Mathf.Max(beside, follow[row + z]); n++; }
                    for (int z = last; z >= 0; z--) moves[row + z] = Mathf.Lerp(Mathf.Max(moves[row + z], beside), moves[row + z], opens[y]);
                }
                for (int z = last + 1; z < Lines; z++) { far[row + z] = far[row + last] + 2f * (Place(z) - Place(last)); moves[row + z] = moves[row + last]; }
            }

            // Heights without skin take after the next one that has some.
            for (int y = 0; y < Lines; y++)
            {
                if (known[y]) continue;
                int next = -1;
                for (int d = 1; d < Lines && next < 0; d++) next = y - d >= 0 && known[y - d] ? y - d : y + d < Lines && known[y + d] ? y + d : -1;
                for (int z = 0; z < Lines; z++)
                {
                    far[y * Lines + z] = next < 0 ? 1f : far[next * Lines + z] + 0.5f * Mathf.Abs(Place(y) - Place(next));
                    moves[y * Lines + z] = next < 0 ? 0f : moves[next * Lines + z];
                }
                opens[y] = next < 0 ? 0f : opens[next];
            }
            for (int i = 0; i < far.Length; i++) far[i] = Mathf.Min(far[i], 1f);

            // The change from open to closed belongs under the edge of the clothes.
            float[] wide = new float[Lines * Lines];
            for (int y = 0; y < Lines; y++)
            {
                float most = 0f;
                for (int d = -Fine; d <= Fine; d++) most = Mathf.Max(most, opens[Mathf.Clamp(y + d, 0, Lines - 1)]);
                for (int z = 0; z < Lines; z++) wide[y * Lines + z] = most;
            }
            Shrink(far, distance, side, unit);
            Shrink(moves, share, side, 1f);
            Shrink(wide, open, side, 1f);
        }

        /// <summary>Smooth, and as many cells as the shader reads.</summary>
        void Shrink(float[] from, float[] to, int side, float unit)
        {
            const float width = Smooth * Fine;
            int reach = Mathf.CeilToInt(3f * width);
            var bell = new float[2 * reach + 1];
            float sum = 0f;
            for (int i = -reach; i <= reach; i++) sum += bell[i + reach] = Mathf.Exp(-0.5f * i * i / (width * width));
            var once = new float[from.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                float[] a = pass == 0 ? from : once, b = pass == 0 ? once : new float[from.Length];
                bool across = pass == 0;
                Parallel.For(0, Lines, y =>
                {
                    for (int z = 0; z < Lines; z++)
                    {
                        float v = 0f;
                        for (int i = -reach; i <= reach; i++)
                            v += bell[i + reach] * (across ? a[y * Lines + Mathf.Clamp(z + i, 0, Lines - 1)] : a[Mathf.Clamp(y + i, 0, Lines - 1) * Lines + z]);
                        b[y * Lines + z] = v / sum;
                    }
                });
                if (pass == 1) once = b;
            }
            for (int y = 0; y < Lines; y++)
                for (int z = 0; z < Lines; z++)
                    to[At(side, y / Fine, z / Fine)] += once[y * Lines + z] * unit / (Fine * Fine);
        }

        /// <param name="middle">Where the skins of both sides meet, across, in the chest's frame.</param>
        public static SoftInner Of(SoftPlan plan, float middle, float scale)
        {
            Vector3 mark = plan.left.Mark, other = plan.right.Mark - mark;
            float radius = Mathf.Max(1e-4f, 0.5f * (plan.left.Size + plan.right.Size));
            var center = new Vector3(middle, mark.y, mark.z);
            Quaternion turn = Quaternion.Inverse(plan.frame.rotation);
            var all = new List<Seen>();
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in plan.skins)
            {
                if (!plan.Worn(e.Key)) continue;
                SoftSkin skin = e.Value;
                var s = new Seen { at = new Vector3[skin.world.Length], share = new float[skin.world.Length] };
                for (int v = 0; v < s.at.Length; v++)
                {
                    s.at[v] = (turn * (skin.world[v] - plan.frame.origin) - center) / radius;
                    s.share[v] = skin.rightWeight[v] - skin.leftWeight[v];
                }
                Mesh mesh = e.Key.sharedMesh;
                var kept = new List<int>();
                bool Near(int v) { Vector3 p = s.at[v]; return Mathf.Abs(p.x) < 1.5f * Wide && Mathf.Abs(p.y) < 1.5f * Wide && Mathf.Abs(p.z) < 1.5f * Wide; }
                for (int m = 0; m < mesh.subMeshCount; m++)
                {
                    if (mesh.GetTopology(m) != MeshTopology.Triangles) continue;
                    int[] t = mesh.GetTriangles(m);
                    for (int i = 0; i < t.Length; i += 3)
                        if (Near(t[i]) || Near(t[i + 1]) || Near(t[i + 2])) { kept.Add(t[i]); kept.Add(t[i + 1]); kept.Add(t[i + 2]); }
                }
                s.triangles = kept.ToArray();
                if (s.triangles.Length == 0) continue;
                s.moves = Moving(s);
                all.Add(s);
            }

            float unit = radius / scale;
            var result = new SoftInner { half = Wide * unit, right = new Vector2(other.y, other.z) / scale };
            float[] depth = Depth(all);
            result.Side(all, 0, depth, 1f, unit);
            result.Side(all, 1, depth, 1f, unit);
            return result;
        }
    }
}
#endif
