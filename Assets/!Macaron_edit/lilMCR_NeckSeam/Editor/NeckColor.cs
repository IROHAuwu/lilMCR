using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace liltoon_MCR.NeckSeam
{
    internal sealed class NeckImage
    {
        internal readonly int Width, Height;
        internal readonly Color32[] Pixels;
        readonly TextureWrapMode wrapU, wrapV;
        readonly bool point;
        readonly bool linear = Linear;
        internal static bool Linear => QualitySettings.activeColorSpace == ColorSpace.Linear;

        NeckImage(int width, int height, Color32[] pixels, TextureWrapMode u, TextureWrapMode v, bool point)
        {
            Width = width; Height = height; Pixels = pixels; wrapU = u; wrapV = v; this.point = point;
        }

        internal static Vector2Int SizeOf(Texture texture, int limit)
        {
            if (!texture) return Vector2Int.one * Mathf.Min(1024, limit);
            float scale = Mathf.Min(1f, (float)limit / Mathf.Max(texture.width, texture.height));
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(texture.width * scale)),
                Mathf.Max(1, Mathf.RoundToInt(texture.height * scale)));
        }

        internal static NeckImage Read(Texture texture, int limit) => texture ? Read(texture, SizeOf(texture, limit)) : null;

        /// <summary>The same pixels read with the filter and wrap mode of another texture (lilToon shares the main sampler).</summary>
        internal NeckImage WithSampler(Texture other) => new NeckImage(Width, Height, Pixels, other.wrapModeU, other.wrapModeV, other.filterMode == FilterMode.Point);

        internal static NeckImage Read(Texture texture, Vector2Int size)
        {
            if (!texture) return null;
            if (texture.dimension != TextureDimension.Tex2D)
                throw new ArgumentException(NeckText.Pick("貼圖「" + texture.name + "」必須是 2D 貼圖。", "Texture \"" + texture.name + "\" must be 2D.",
                    "テクスチャ「" + texture.name + "」は 2D である必要があります。", "텍스처 \"" + texture.name + "\"는 2D여야 합니다."));
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException(NeckText.Pick("讀取貼圖需要圖形裝置。", "Reading textures requires a graphics device.",
                    "テクスチャの読み取りにはグラフィックスデバイスが必要です。", "텍스처를 읽으려면 그래픽 장치가 필요합니다."));
            RenderTexture previous = RenderTexture.active;
            bool previousWrite = GL.sRGBWrite;
            RenderTexture rt = RenderTexture.GetTemporary(size.x, size.y, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D copy = null;
            try
            {
                GL.sRGBWrite = Linear;
                Graphics.Blit(texture, rt);
                RenderTexture.active = rt;
                copy = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, false);
                copy.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0, false);
                return new NeckImage(size.x, size.y, copy.GetPixels32(), texture.wrapModeU, texture.wrapModeV,
                    texture.filterMode == FilterMode.Point);
            }
            finally
            {
                RenderTexture.active = previous;
                GL.sRGBWrite = previousWrite;
                if (copy) Object.DestroyImmediate(copy);
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static readonly float[] GammaToLinearBytes = BuildGammaTable();

        private static float[] BuildGammaTable()
        {
            var values = new float[256];
            for (int i = 0; i < values.Length; i++)
                values[i] = Mathf.GammaToLinearSpace(((Color)new Color32((byte)i, 0, 0, 0)).r);
            return values;
        }

        internal static Color Decode(Color32 stored) => Decode(stored, Linear);

        internal static Color Decode(Color32 stored, bool linear)
        {
            Color c = stored;
            return linear ? new Color(GammaToLinearBytes[stored.r], GammaToLinearBytes[stored.g], GammaToLinearBytes[stored.b], c.a) : c;
        }

        internal static Color32 Encode(Color shader, byte alpha) => Encode(shader, alpha, Linear);

        internal static Color32 Encode(Color shader, byte alpha, bool linear)
        {
            if (linear) shader = new Color(Mathf.LinearToGammaSpace(Mathf.Max(0, shader.r)),
                Mathf.LinearToGammaSpace(Mathf.Max(0, shader.g)), Mathf.LinearToGammaSpace(Mathf.Max(0, shader.b)), shader.a);
            return new Color32(Byte(shader.r), Byte(shader.g), Byte(shader.b), alpha);
        }

        internal static byte Byte(float f) => (byte)Mathf.RoundToInt(Mathf.Clamp01(f) * 255f);

        internal Color Sample(Vector2 uv)
        {
            float x = uv.x * Width - 0.5f, y = uv.y * Height - 0.5f;
            if (point) return At(Mathf.FloorToInt(x + 0.5f), Mathf.FloorToInt(y + 0.5f));
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            Color lo = Color.LerpUnclamped(At(ix, iy), At(ix + 1, iy), fx);
            Color hi = Color.LerpUnclamped(At(ix, iy + 1), At(ix + 1, iy + 1), fx);
            return Color.LerpUnclamped(lo, hi, fy);
        }

        internal Color Ramp(float x)
        {
            float p = Mathf.Clamp01(x) * Width - 0.5f;
            int i = Mathf.FloorToInt(p), row = Height / 2;
            return Color.LerpUnclamped(Raw(Mathf.Clamp(i, 0, Width - 1), row), Raw(Mathf.Clamp(i + 1, 0, Width - 1), row), p - i);
        }

        Color Raw(int x, int y) => Decode(Pixels[y * Width + x], linear);
        Color At(int x, int y) => Decode(Pixels[Wrap(y, Height, wrapV) * Width + Wrap(x, Width, wrapU)], linear);

        static int Wrap(int i, int n, TextureWrapMode mode)
        {
            if (mode == TextureWrapMode.Clamp) return Mathf.Clamp(i, 0, n - 1);
            if (mode == TextureWrapMode.MirrorOnce) return Mathf.Clamp(i < 0 ? -i - 1 : i, 0, n - 1);
            int period = mode == TextureWrapMode.Mirror ? n * 2 : n;
            i %= period;
            if (i < 0) i += period;
            return i < n ? i : period - 1 - i;
        }
    }

    internal sealed class NeckLook
    {
        internal const string Main = "_MainTex";
        static readonly Vector4 NoTone = new Vector4(0, 1, 1, 1);
        readonly NeckImage main, mask, gradation;
        internal NeckImage MainImage => main;
        readonly bool linear = NeckImage.Linear;
        readonly Vector2 scale, offset;
        readonly Vector4 hsvg;
        readonly float gradationStrength;
        readonly Color tint;
        readonly bool tone;

        internal NeckLook(Material material, int limit)
        {
            if (!material || !material.HasProperty(Main))
                throw new ArgumentException(NeckText.Pick("材質需要 _MainTex 主貼圖欄位。", "The material needs a _MainTex property.",
                    "マテリアルに _MainTex が必要です。", "머티리얼에 _MainTex 속성이 필요합니다."));
            scale = material.GetTextureScale(Main);
            offset = material.GetTextureOffset(Main);
            main = NeckImage.Read(material.GetTexture(Main), limit);
            tint = material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
            if (linear) tint = tint.linear;
            hsvg = material.HasProperty("_MainTexHSVG") ? material.GetVector("_MainTexHSVG") : NoTone;
            gradationStrength = material.HasProperty("_MainGradationStrength") ? material.GetFloat("_MainGradationStrength") : 0;
            var ramp = material.HasProperty("_MainGradationTex") ? material.GetTexture("_MainGradationTex") : null;
            if (!ramp) gradationStrength = 0;
            tone = hsvg != NoTone || gradationStrength != 0;
            if (tone)
            {
                var adjust = material.HasProperty("_MainColorAdjustMask") ? material.GetTexture("_MainColorAdjustMask") : null;
                mask = NeckImage.Read(adjust, limit);
                var mainTexture = material.GetTexture(Main);
                if (mask != null && mainTexture) mask = mask.WithSampler(mainTexture);
                if (gradationStrength != 0) gradation = NeckImage.Read(ramp, new Vector2Int(Mathf.Min(ramp.width, 1024), Mathf.Max(1, Mathf.Min(ramp.height, 4))));
            }
        }

        internal Vector2 MainUV(Vector2 uv0) => Vector2.Scale(uv0, scale) + offset;

        internal Color At(Vector2 uv0)
        {
            var uv = MainUV(uv0);
            return Apply(main != null ? main.Sample(uv) : Color.white, uv);
        }

        internal Color Apply(Color texel, Vector2 uv)
        {
            Color c = texel;
            if (tone)
            {
                Color corrected = Tone(c);
                if (gradation != null) corrected = Gradation(corrected);
                float amount = mask != null ? mask.Sample(uv).r : 1f;
                c = Color.LerpUnclamped(c, corrected, amount);
            }
            c.r *= tint.r; c.g *= tint.g; c.b *= tint.b;
            c.a = texel.a;
            return c;
        }

        Color Tone(Color c)
        {
            float r = Mathf.Pow(Mathf.Abs(c.r), hsvg.w), g = Mathf.Pow(Mathf.Abs(c.g), hsvg.w), b = Mathf.Pow(Mathf.Abs(c.b), hsvg.w);
            float max = Mathf.Max(r, Mathf.Max(g, b)), min = Mathf.Min(r, Mathf.Min(g, b)), span = max - min;
            float h = 0;
            if (span > 1e-10f)
            {
                if (max == r) h = (g - b) / span / 6f;
                else if (max == g) h = (2f + (b - r) / span) / 6f;
                else h = (4f + (r - g) / span) / 6f;
            }
            float s = max > 1e-10f ? span / max : 0, v = max;
            h += hsvg.x;
            s = Mathf.Clamp01(s * hsvg.y);
            v = Mathf.Clamp01(v * hsvg.z);
            return new Color(Channel(h + 1f, s, v), Channel(h + 2f / 3f, s, v), Channel(h + 1f / 3f, s, v), c.a);
        }

        static float Channel(float shifted, float s, float v)
        {
            float k = Mathf.Clamp01(Mathf.Abs((shifted - Mathf.Floor(shifted)) * 6f - 3f) - 1f);
            return v - v * s + v * s * k;
        }

        Color Gradation(Color c)
        {
            float x = c.r, y = c.g, z = c.b;
            if (linear) { x = Mathf.LinearToGammaSpace(Mathf.Max(0, x)); y = Mathf.LinearToGammaSpace(Mathf.Max(0, y)); z = Mathf.LinearToGammaSpace(Mathf.Max(0, z)); }
            float r = gradation.Ramp(x).r, g = gradation.Ramp(y).g, b = gradation.Ramp(z).b;
            if (linear) { r = Mathf.GammaToLinearSpace(r); g = Mathf.GammaToLinearSpace(g); b = Mathf.GammaToLinearSpace(b); }
            return Color.LerpUnclamped(c, new Color(r, g, b, c.a), gradationStrength);
        }

        internal static bool Adjusted(Material m)
        {
            if (!m) return false;
            bool tinted = false;
            if (m.HasProperty("_Color"))
            {
                Color main = m.GetColor("_Color");
                tinted = new Vector3(main.r, main.g, main.b) != Vector3.one;
            }
            bool toned = m.HasProperty("_MainTexHSVG") && m.GetVector("_MainTexHSVG") != NoTone;
            bool mapped = m.HasProperty("_MainGradationTex") && m.GetTexture("_MainGradationTex") &&
                m.HasProperty("_MainGradationStrength") && Mathf.Abs(m.GetFloat("_MainGradationStrength")) > 0f;
            return tinted || toned || mapped;
        }

        internal static void Neutralize(Material m)
        {
            if (m.HasProperty("_Color"))
            {
                Color keepAlpha = m.GetColor("_Color");
                keepAlpha.r = keepAlpha.g = keepAlpha.b = 1f;
                m.SetColor("_Color", keepAlpha);
            }
            if (m.HasProperty("_MainGradationStrength")) m.SetFloat("_MainGradationStrength", 0);
            if (m.HasProperty("_MainTexHSVG")) m.SetVector("_MainTexHSVG", NoTone);
        }
    }
}
