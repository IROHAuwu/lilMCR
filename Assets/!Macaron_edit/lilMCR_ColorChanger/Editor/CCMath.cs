using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public static class CCMath
    {
        public static float ToLinear(float c)
        {
            return c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        public static float ToGamma(float c)
        {
            c = Mathf.Max(c, 0f);
            return c <= 0.0031308f ? c * 12.92f : 1.055f * Mathf.Pow(c, 1f / 2.4f) - 0.055f;
        }

        // OKLab: Björn Ottosson, https://bottosson.github.io/posts/oklab/
        static readonly float[] M1 = { 0.4122214708f, 0.5363325363f, 0.0514459929f, 0.2119034982f, 0.6806995451f, 0.1073969566f, 0.0883024619f, 0.2817188376f, 0.6299787005f };
        static readonly float[] M2 = { 0.2104542553f, 0.7936177850f, -0.0040720468f, 1.9779984951f, -2.4285922050f, 0.4505937099f, 0.0259040371f, 0.7827717662f, -0.8086757660f };
        static readonly float[] M2Inv = { 1f, 0.3963377774f, 0.2158037573f, 1f, -0.1055613458f, -0.0638541728f, 1f, -0.0894841775f, -1.2914855480f };
        static readonly float[] M1Inv = { 4.0767416621f, -3.3077115913f, 0.2309699292f, -1.2684380046f, 2.6097574011f, -0.3413193965f, -0.0041960863f, -0.7034186147f, 1.7076147010f };

        static Vector3 Mul(float[] m, Vector3 v)
        {
            return new Vector3(m[0] * v.x + m[1] * v.y + m[2] * v.z, m[3] * v.x + m[4] * v.y + m[5] * v.z, m[6] * v.x + m[7] * v.y + m[8] * v.z);
        }

        public static Vector3 LinearToLab(float r, float g, float b)
        {
            Vector3 lms = Mul(M1, new Vector3(r, g, b));
            return Mul(M2, new Vector3(Cbrt(lms.x), Cbrt(lms.y), Cbrt(lms.z)));
        }

        public static Vector3 LabToLinear(Vector3 lab)
        {
            Vector3 q = Mul(M2Inv, lab);
            return Mul(M1Inv, new Vector3(q.x * q.x * q.x, q.y * q.y * q.y, q.z * q.z * q.z));
        }

        static float Cbrt(float v)
        {
            return v < 0f ? -Mathf.Pow(-v, 1f / 3f) : Mathf.Pow(v, 1f / 3f);
        }

        public static Vector3 SrgbToLab(Color c)
        {
            return LinearToLab(ToLinear(c.r), ToLinear(c.g), ToLinear(c.b));
        }

        public static Color LabToSrgb(Vector3 lab, float alpha = 1f)
        {
            Vector3 lin = CCGamut.ClipToSrgb(lab);
            return new Color(ToGamma(Mathf.Clamp01(lin.x)), ToGamma(Mathf.Clamp01(lin.y)), ToGamma(Mathf.Clamp01(lin.z)), alpha);
        }

        public static Vector3 ToLch(Vector3 lab)
        {
            float c = Mathf.Sqrt(lab.y * lab.y + lab.z * lab.z);
            float h = Mathf.Atan2(lab.z, lab.y) * Mathf.Rad2Deg;
            if(h < 0f) h += 360f;
            return new Vector3(lab.x, c, h);
        }

        public static Vector3 FromLch(Vector3 lch)
        {
            float r = lch.z * Mathf.Deg2Rad;
            return new Vector3(lch.x, lch.y * Mathf.Cos(r), lch.y * Mathf.Sin(r));
        }

        public static Vector3 SrgbToLch(Color c) { return ToLch(SrgbToLab(c)); }
        public static Color LchToSrgb(float l, float c, float h) { return LabToSrgb(FromLch(new Vector3(l, c, h))); }

        public static float HueDelta(float a, float b)
        {
            return Mathf.Repeat(b - a + 180f, 360f) - 180f;
        }

        public static float Distance(Vector3 a, Vector3 b) { return (a - b).magnitude; }

        public static float NeutralChromaLimit(float lightness)
        {
            float dark = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.30f, lightness));
            float light = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.90f, 0.96f, lightness));
            return 0.025f + 0.035f * dark + 0.015f * light;
        }

        public static bool IsNeutral(Vector3 lab)
        {
            Vector3 l = ToLch(lab);
            return l.y < NeutralChromaLimit(l.x);
        }

        // Rough skin-tone test in OKLCh: warm hue band, low-to-mid chroma, mid-to-high lightness.
        public static bool IsSkinLike(Vector3 lab)
        {
            Vector3 l = ToLch(lab);
            return l.x > 0.62f && l.x < 0.93f && l.y > 0.025f && l.y < 0.11f && l.z > 25f && l.z < 75f;
        }

        public static string Hex(Color c)
        {
            return "#" + ColorUtility.ToHtmlStringRGB(c);
        }

        public static string HexOfLab(Vector3 lab)
        {
            return Hex(LabToSrgb(lab));
        }

        // Soft floor used when dividing chroma by lightness, so dark noise is not amplified.
        public static float Floor(float L) { return Mathf.Sqrt(L * L + 0.01f); }
    }

    // Metric space for comparing texture colors.
    // Shading in OKLab scales the whole Lab vector (cube root of a linear gain), so a fabric in light and
    // in shadow lies on one ray from black. The embedding separates "how far along the ray" (log lightness)
    // from "which ray" (chroma divided by lightness), and lets shading differences count as ratios.
    public struct CCSpace
    {
        public bool shade;
        public float lref;
        public float sigma;

        public const float DefaultSigma = 0.6f;
        public static CCSpace Plain { get { return new CCSpace { shade = false, lref = 1f, sigma = 1f }; } }
        public static CCSpace Shade(float lref) { return new CCSpace { shade = true, lref = Mathf.Clamp(lref, 0.2f, 0.95f), sigma = DefaultSigma }; }

        public Vector3 Embed(Vector3 lab)
        {
            if(!shade) return lab;
            float L = Mathf.Max(lab.x, 0f);
            float k = lref / CCMath.Floor(L);
            return new Vector3(sigma * Mathf.Log(L + 0.05f), lab.y * k, lab.z * k);
        }

        public float Dist2(Vector3 a, Vector3 b) { return (Embed(a) - Embed(b)).sqrMagnitude; }

        public Vector4 ShaderParams { get { return new Vector4(shade ? 1f : 0f, lref, sigma, 0f); } }

        public static float WeightedMedianL(System.Collections.Generic.List<Vector3> samples, System.Collections.Generic.List<float> weights)
        {
            int n = samples.Count;
            if(n == 0) return 0.6f;
            var idx = new int[n];
            for(int i = 0; i < n; i++) idx[i] = i;
            System.Array.Sort(idx, (x, y) => samples[x].x.CompareTo(samples[y].x));
            float total = 0f;
            for(int i = 0; i < n; i++) total += weights[i];
            float acc = 0f;
            for(int i = 0; i < n; i++) { acc += weights[idx[i]]; if(acc >= total * 0.5f) return samples[idx[i]].x; }
            return samples[idx[n - 1]].x;
        }
    }

    // Color transfer from a source color c to a target t, applied to every pixel p near c.
    // Lightness: OKLab L is perceptually uniform, so the pixel's offset from the source center is kept as is
    // (same visible contrast), and only rolls off exponentially as it nears black or white, so dark line art
    // and highlights never clip flat: Lo = L' * exp(-d / L') below, 1 - (1 - L') * exp(-d / (1 - L')) above.
    // Chroma works on chromaticity k = ab / floor(L): ko = kt + D (kp - kc), ab = floor(Lo) * ko, where D
    // turns and scales the pixel's own deviation from the source color.
    public struct CCXfer
    {
        public bool active;
        public float srcL, dstL;
        public Vector2 srcK, dstK;
        public float d00, d01, d10, d11;
        public float srcC, srcH;

        public static CCXfer Identity
        {
            get { return new CCXfer { active = false, srcL = 0.5f, dstL = 0.5f, d00 = 1f, d11 = 1f }; }
        }

        public bool IsIdentity
        {
            get
            {
                if(!active) return true;
                return Mathf.Abs(dstL - srcL) < 1e-5f && (dstK - srcK).sqrMagnitude < 1e-10f
                    && Mathf.Abs(d00 - 1f) < 1e-5f && Mathf.Abs(d11 - 1f) < 1e-5f && Mathf.Abs(d01) < 1e-5f && Mathf.Abs(d10) < 1e-5f;
            }
        }

        public float LightShift { get { return active ? dstL - srcL : 0f; } }

        static Vector2 Chromaticity(Vector3 lab) { float f = CCMath.Floor(Mathf.Max(lab.x, 0f)); return new Vector2(lab.y / f, lab.z / f); }

        public static CCXfer Between(Vector3 source, Vector3 target, float lightness)
        {
            var x = new CCXfer { active = true };
            Vector3 s = CCMath.ToLch(source);
            x.srcC = s.y; x.srcH = s.z;
            x.srcL = Mathf.Clamp(source.x, 0.02f, 0.98f);
            x.dstL = Mathf.Clamp(Mathf.Lerp(source.x, target.x, lightness), 0f, 1f);
            x.srcK = Chromaticity(source);
            Vector3 tl = target; tl.x = x.dstL;
            x.dstK = Chromaticity(tl) ;
            // Detail matrix: rotate by the hue change and scale by the chromaticity ratio, fading to identity
            // when the source has almost no chroma (no meaningful hue to rotate from).
            float ks = x.srcK.magnitude, kt = x.dstK.magnitude;
            // A faint cast (a blue-grey or lilac-white) is still the color's hue: rotate fully from about 0.05 so the
            // shaded parts of such a color do not keep the old tint next to the new one.
            float q = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.01f, 0.05f, ks));
            float ang = Mathf.Atan2(x.dstK.y, x.dstK.x) - Mathf.Atan2(x.srcK.y, x.srcK.x);
            float g = ks > 1e-4f ? Mathf.Clamp(kt / ks, 0.3f, 2.5f) : 1f;
            float c = Mathf.Cos(ang) * g, sn = Mathf.Sin(ang) * g;
            x.d00 = Mathf.Lerp(1f, c, q); x.d01 = Mathf.Lerp(0f, -sn, q);
            x.d10 = Mathf.Lerp(0f, sn, q); x.d11 = Mathf.Lerp(1f, c, q);
            return x;
        }

        public float MapL(float L)
        {
            float d = L - srcL;
            float lo = Mathf.Max(dstL, 1e-3f), hi = Mathf.Max(1f - dstL, 1e-3f);
            float o = d < 0f ? lo * Mathf.Exp(d / lo) : 1f - hi * Mathf.Exp(-d / hi);
            return Mathf.Clamp01(o);
        }

        Vector2 MapK(Vector3 lab)
        {
            Vector2 k = Chromaticity(lab) - srcK;
            return dstK + new Vector2(d00 * k.x + d01 * k.y, d10 * k.x + d11 * k.y);
        }

        public Vector3 Apply(Vector3 lab)
        {
            if(!active) return lab;
            float L = MapL(lab.x);
            Vector2 k = MapK(lab) * CCMath.Floor(L);
            return new Vector3(L, k.x, k.y);
        }

        public Vector3 ApplyHueOnly(Vector3 lab)
        {
            if(!active) return lab;
            Vector2 k = MapK(lab) * CCMath.Floor(Mathf.Max(lab.x, 0f));
            return new Vector3(lab.x, k.x, k.y);
        }

        // Three texels for the shader's transfer table.
        public Vector4 Texel0 { get { return new Vector4(srcL, srcK.x, srcK.y, dstL); } }
        public Vector4 Texel1(float adjust) { return new Vector4(dstK.x, dstK.y, active ? 1f : 0f, adjust); }
        public Vector4 Texel2 { get { return new Vector4(d00, d01, d10, d11); } }
    }

    // sRGB gamut clipping that keeps lightness and hue and lowers chroma to the exact gamut boundary.
    // Algorithm and polynomial fits from Björn Ottosson, "sRGB gamut clipping" (2021), MIT License.
    public static class CCGamut
    {
        static bool Inside(Vector3 lin)
        {
            const float e = 1e-6f;
            return lin.x >= -e && lin.y >= -e && lin.z >= -e && lin.x <= 1f + e && lin.y <= 1f + e && lin.z <= 1f + e;
        }

        public static Vector3 ClipToSrgb(Vector3 lab)
        {
            Vector3 lin = CCMath.LabToLinear(lab);
            if(lab.x >= 0f && lab.x <= 1f && Inside(lin)) return lin;
            float L = lab.x;
            float C = Mathf.Max(1e-5f, Mathf.Sqrt(lab.y * lab.y + lab.z * lab.z));
            float a = lab.y / C, b = lab.z / C;
            float L0 = Mathf.Clamp01(L);
            float t = Mathf.Clamp01(Intersect(a, b, L, C, L0));
            Vector3 o = new Vector3(L0 * (1f - t) + t * L, t * C * a, t * C * b);
            return CCMath.LabToLinear(o);
        }

        static float MaxSaturation(float a, float b)
        {
            float k0, k1, k2, k3, k4, wl, wm, ws;
            if(-1.88170328f * a - 0.80936493f * b > 1f)
            { k0 = 1.19086277f; k1 = 1.76576728f; k2 = 0.59662641f; k3 = 0.75515197f; k4 = 0.56771245f; wl = 4.0767416621f; wm = -3.3077115913f; ws = 0.2309699292f; }
            else if(1.81444104f * a - 1.19445276f * b > 1f)
            { k0 = 0.73956515f; k1 = -0.45954404f; k2 = 0.08285427f; k3 = 0.12541070f; k4 = 0.14503204f; wl = -1.2684380046f; wm = 2.6097574011f; ws = -0.3413193965f; }
            else
            { k0 = 1.35733652f; k1 = -0.00915799f; k2 = -1.15130210f; k3 = -0.50559606f; k4 = 0.00692167f; wl = -0.0041960863f; wm = -0.7034186147f; ws = 1.7076147010f; }
            float S = k0 + k1 * a + k2 * b + k3 * a * a + k4 * a * b;
            float kl = 0.3963377774f * a + 0.2158037573f * b;
            float km = -0.1055613458f * a - 0.0638541728f * b;
            float ks = -0.0894841775f * a - 1.2914855480f * b;
            float l_ = 1f + S * kl, m_ = 1f + S * km, s_ = 1f + S * ks;
            float l = l_ * l_ * l_, m = m_ * m_ * m_, s = s_ * s_ * s_;
            float lds = 3f * kl * l_ * l_, mds = 3f * km * m_ * m_, sds = 3f * ks * s_ * s_;
            float lds2 = 6f * kl * kl * l_, mds2 = 6f * km * km * m_, sds2 = 6f * ks * ks * s_;
            float f = wl * l + wm * m + ws * s;
            float f1 = wl * lds + wm * mds + ws * sds;
            float f2 = wl * lds2 + wm * mds2 + ws * sds2;
            return S - f * f1 / (f1 * f1 - 0.5f * f * f2);
        }

        static void Cusp(float a, float b, out float Lc, out float Cc)
        {
            float S = MaxSaturation(a, b);
            Vector3 rgb = CCMath.LabToLinear(new Vector3(1f, S * a, S * b));
            Lc = Mathf.Pow(1f / Mathf.Max(Mathf.Max(rgb.x, rgb.y), Mathf.Max(rgb.z, 1e-6f)), 1f / 3f);
            Cc = Lc * S;
        }

        static float Intersect(float a, float b, float L1, float C1, float L0)
        {
            float Lc, Cc;
            Cusp(a, b, out Lc, out Cc);
            if((L1 - L0) * Cc - (Lc - L0) * C1 <= 0f)
                return Cc * L0 / (C1 * Lc + Cc * (L0 - L1));
            float t = Cc * (L0 - 1f) / (C1 * (Lc - 1f) + Cc * (L0 - L1));
            float dL = L1 - L0, dC = C1;
            float kl = 0.3963377774f * a + 0.2158037573f * b;
            float km = -0.1055613458f * a - 0.0638541728f * b;
            float ks = -0.0894841775f * a - 1.2914855480f * b;
            float ldt = dL + dC * kl, mdt = dL + dC * km, sdt = dL + dC * ks;
            float L = L0 * (1f - t) + t * L1, C = t * C1;
            float l_ = L + C * kl, m_ = L + C * km, s_ = L + C * ks;
            float l = l_ * l_ * l_, m = m_ * m_ * m_, s = s_ * s_ * s_;
            float l1 = 3f * ldt * l_ * l_, m1 = 3f * mdt * m_ * m_, s1 = 3f * sdt * s_ * s_;
            float l2 = 6f * ldt * ldt * l_, m2 = 6f * mdt * mdt * m_, s2 = 6f * sdt * sdt * s_;
            float best = float.MaxValue;
            Step(4.0767416621f, -3.3077115913f, 0.2309699292f, l, m, s, l1, m1, s1, l2, m2, s2, ref best);
            Step(-1.2684380046f, 2.6097574011f, -0.3413193965f, l, m, s, l1, m1, s1, l2, m2, s2, ref best);
            Step(-0.0041960863f, -0.7034186147f, 1.7076147010f, l, m, s, l1, m1, s1, l2, m2, s2, ref best);
            return best < float.MaxValue ? t + best : t;
        }

        static void Step(float wl, float wm, float ws, float l, float m, float s, float l1, float m1, float s1, float l2, float m2, float s2, ref float best)
        {
            float r = wl * l + wm * m + ws * s - 1f;
            float r1 = wl * l1 + wm * m1 + ws * s1;
            float r2 = wl * l2 + wm * m2 + ws * s2;
            float u = r1 / (r1 * r1 - 0.5f * r * r2);
            if(u >= 0f) best = Mathf.Min(best, -r * u);
        }
    }
}
