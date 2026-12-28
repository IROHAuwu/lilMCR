using System;
using System.Collections.Generic;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public struct CCCluster
    {
        public Vector3 lab;
        public float weight;
    }

    public static class CCSampler
    {
        // Reads texture pixels into OKLab samples. Pixels outside the mesh coverage or nearly transparent are skipped.
        public static void Gather(Color[] px, Color[] coverage, Color tint, int maxSamples, List<Vector3> samples, List<float> weights)
        {
            int n = px.Length;
            int step = Mathf.Max(1, n / Mathf.Max(1, maxSamples));
            float tr = CCMath.ToLinear(tint.r), tg = CCMath.ToLinear(tint.g), tb = CCMath.ToLinear(tint.b);
            for(int i = 0; i < n; i += step)
            {
                float cov = coverage == null ? 1f : coverage[i].a;
                if(cov < 0.5f) continue;
                Color c = px[i];
                if(c.a < 0.05f) continue;
                samples.Add(CCMath.LinearToLab(CCMath.ToLinear(c.r) * tr, CCMath.ToLinear(c.g) * tg, CCMath.ToLinear(c.b) * tb));
                weights.Add(cov * Mathf.Clamp01(c.a));
            }
        }
    }

    // Finds the dominant colors of a sample set as density peaks (flat-kernel mean shift, Comaniciu & Meer 2002)
    // in a CCSpace embedding. Deterministic: no random initialisation, and the number of colors follows the data.
    public static class CCPeaks
    {
        public class Options
        {
            public int maxPeaks = 12;
            public float bandwidth = 0.035f;
            public float minShare = 0.002f;
            public bool shadeAware = true;
        }

        struct Bin
        {
            public Vector3 e, lab, at;
            public float w;
        }

        struct Near
        {
            public Vector3 e, weighted;
            public float w;
        }

        public static List<CCCluster> Find(List<Vector3> samples, List<float> weights, Options opt, out CCSpace space)
        {
            space = opt.shadeAware ? CCSpace.Shade(CCSpace.WeightedMedianL(samples, weights)) : CCSpace.Plain;
            var result = new List<CCCluster>();
            int n = samples.Count;
            if(n == 0) return result;
            var emb = new Vector3[n];
            for(int i = 0; i < n; i++) emb[i] = space.Embed(samples[i]);

            float h = opt.bandwidth;
            for(int attempt = 0; attempt < 12; attempt++, h *= 1.3f)
            {
                result = Solve(samples, weights, emb, h, opt.minShare);
                if(result.Count <= opt.maxPeaks) break;
            }
            return result;
        }

        static List<CCCluster> Solve(List<Vector3> samples, List<float> weights, Vector3[] emb, float h, float minShare)
        {
            float cell = h * 0.5f;
            var index = new Dictionary<long, int>();
            var bins = new List<Bin>();
            for(int i = 0; i < emb.Length; i++)
            {
                long key = Key(emb[i], cell);
                int bi;
                if(!index.TryGetValue(key, out bi)) { bi = bins.Count; index[key] = bi; bins.Add(new Bin()); }
                Bin b = bins[bi];
                float w = weights[i];
                b.e += emb[i] * w; b.lab += samples[i] * w; b.w += w;
                bins[bi] = b;
            }
            int B = bins.Count;
            float total = 0f;
            for(int i = 0; i < B; i++) { Bin b = bins[i]; b.e /= b.w; b.lab /= b.w; b.at = b.e; bins[i] = b; total += b.w; }

            // Spatial hash of bins by kernel-sized cells for neighbor lookups: place and weighted place of every bin of a cell.
            var grid = new Dictionary<long, List<Near>>();
            for(int i = 0; i < B; i++)
            {
                Bin b = bins[i];
                long k = Key(b.e, h);
                List<Near> l;
                if(!grid.TryGetValue(k, out l)) { l = new List<Near>(); grid[k] = l; }
                l.Add(new Near { e = b.e, weighted = b.e * b.w, w = b.w });
            }
            var cells = new Dictionary<long, Near[]>(grid.Count);
            foreach(var kv in grid) cells[kv.Key] = kv.Value.ToArray();
            var around = new Near[27][];

            float h2 = h * h;
            for(int i = 0; i < B; i++)
            {
                Vector3 x = bins[i].e;
                int ax = int.MinValue, ay = 0, az = 0, found = 0;
                for(int it = 0; it < 40; it++)
                {
                    Vector3 sum = Vector3.zero; float sw = 0f;
                    int cx = Mathf.FloorToInt(x.x / h), cy = Mathf.FloorToInt(x.y / h), cz = Mathf.FloorToInt(x.z / h);
                    if(cx != ax || cy != ay || cz != az)
                    {
                        ax = cx; ay = cy; az = cz; found = 0;
                        for(int dx = -1; dx <= 1; dx++)
                            for(int dy = -1; dy <= 1; dy++)
                                for(int dz = -1; dz <= 1; dz++)
                                {
                                    Near[] l;
                                    if(cells.TryGetValue(Pack(cx + dx, cy + dy, cz + dz), out l)) around[found++] = l;
                                }
                    }
                    for(int c = 0; c < found; c++)
                    {
                        Near[] l = around[c];
                        for(int j = 0; j < l.Length; j++)
                        {
                            if((l[j].e - x).sqrMagnitude > h2) continue;
                            sum += l[j].weighted; sw += l[j].w;
                        }
                    }
                    if(sw <= 0f) break;
                    Vector3 nx = sum / sw;
                    bool done = (nx - x).sqrMagnitude < 1e-10f;
                    x = nx;
                    if(done) break;
                }
                Bin b = bins[i]; b.at = x; bins[i] = b;
            }

            // Merge converged points into peaks, heaviest bins first.
            var order = new int[B];
            for(int i = 0; i < B; i++) order[i] = i;
            Array.Sort(order, (p, q) => bins[q].w.CompareTo(bins[p].w));
            var peaks = new List<Vector3>();
            var peakW = new List<float>();
            float merge2 = h2 * 0.25f;
            foreach(int i in order)
            {
                int found = -1;
                for(int p = 0; p < peaks.Count; p++) if((peaks[p] - bins[i].at).sqrMagnitude < merge2) { found = p; break; }
                if(found < 0) { found = peaks.Count; peaks.Add(bins[i].at); peakW.Add(0f); }
                peakW[found] += bins[i].w;
            }

            var centers = new List<Vector3>();
            for(int p = 0; p < peaks.Count; p++) if(peakW[p] >= minShare * total) centers.Add(peaks[p]);
            if(centers.Count == 0) { int best = 0; for(int p = 1; p < peaks.Count; p++) if(peakW[p] > peakW[best]) best = p; centers.Add(peaks[best]); }

            // A few weighted nearest-peak passes so absorbed bins pull their peak's center.
            var cw = new float[0];
            var labs = new Vector3[0];
            for(int pass = 0; pass < 4; pass++)
            {
                int K = centers.Count;
                var se = new Vector3[K]; var sl = new Vector3[K]; cw = new float[K];
                for(int i = 0; i < B; i++)
                {
                    int best = Closest(centers, bins[i].e);
                    se[best] += bins[i].e * bins[i].w; sl[best] += bins[i].lab * bins[i].w; cw[best] += bins[i].w;
                }
                var next = new List<Vector3>(); var nl = new List<Vector3>(); var nw = new List<float>();
                for(int k = 0; k < K; k++) if(cw[k] > 0f) { next.Add(se[k] / cw[k]); nl.Add(sl[k] / cw[k]); nw.Add(cw[k]); }
                centers = next; labs = nl.ToArray(); cw = nw.ToArray();
            }

            var result = new List<CCCluster>();
            for(int k = 0; k < centers.Count; k++) result.Add(new CCCluster { lab = labs[k], weight = cw[k] / total });
            result.Sort((x, y) => y.weight.CompareTo(x.weight));
            return result;
        }

        static int Closest(List<Vector3> centers, Vector3 e)
        {
            int best = 0; float bd = float.MaxValue;
            for(int k = 0; k < centers.Count; k++) { float d = (centers[k] - e).sqrMagnitude; if(d < bd) { bd = d; best = k; } }
            return best;
        }

        static long Key(Vector3 e, float cell)
        {
            return Pack(Mathf.FloorToInt(e.x / cell), Mathf.FloorToInt(e.y / cell), Mathf.FloorToInt(e.z / cell));
        }

        static long Pack(int x, int y, int z)
        {
            return ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
        }
    }
}
