using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace liltoon_MCR.NeckSeam
{
    // One lilToon effect group (shadow, MatCap, rim, ...) that the seam can carry across with a mask.
    // Everything about the group is read from lilToon's own naming: "_Use<Group>" switches it, its settings all
    // start with "_<Group>", and the strength texture is the first of <Group>BlendMask, <Group>StrengthMask,
    // <Group>Mask, <Group>ColorTex that the shader has.
    internal sealed class NeckChannel
    {
        public readonly string Group;
        public string Switch => "_Use" + Group;
        public string Stem => "_" + Group;
        public string MaskProperty { get; private set; }
        public string AmountProperty { get; private set; }
        public bool AmountIsColor { get; private set; }
        // Blend masks and color textures follow the material's tiling; strength masks and plain masks are read
        // on the main UV as they are.
        public bool MaskUsesTiling { get; private set; }
        // lilToon's shadow only: with 1 (Flat) or 2 (SDF) the strength mask holds the shape of the shadow, not its strength.
        public string TypeProperty => Stem + "MaskType";
        public int TypeOf(Material m) => m && m.HasProperty(TypeProperty) ? Mathf.RoundToInt(m.GetFloat(TypeProperty)) : 0;
        // A UV texture that colors the effect directly (emission map) and must agree with the copied mask.
        public string ColorMap { get; private set; }

        NeckChannel(string group) { Group = group; }

        internal static NeckChannel Resolve(string group, params Shader[] shaders)
        {
            var c = new NeckChannel(group);
            string stem = c.Stem;
            bool Has(string p) { foreach (var s in shaders) if (s && s.FindPropertyIndex(p) >= 0) return true; return false; }
            if (Has(stem + "BlendMask")) c.Set(stem + "BlendMask", stem + "Blend", false, true);
            else if (Has(stem + "StrengthMask")) c.Set(stem + "StrengthMask", stem + "Strength", false, false);
            else if (Has(stem + "Mask")) c.Set(stem + "Mask", stem + "Color", true, false);
            else if (Has(stem + "ColorTex")) c.Set(stem + "ColorTex", stem + "Color", true, true);
            else return null;
            if (Has(stem + "Map")) c.ColorMap = stem + "Map";
            return c;
        }

        void Set(string mask, string amount, bool color, bool tiling)
        {
            MaskProperty = mask; AmountProperty = amount; AmountIsColor = color; MaskUsesTiling = tiling;
        }

        // Settings of this group in the given shader. Names that belong to a longer group with its own switch
        // ("_MatCap2nd..." while copying "_MatCap") are left to that group.
        internal IEnumerable<(string, ShaderPropertyType)> Settings(Shader shader)
        {
            var nested = new List<string>();
            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                if (name.Length > Switch.Length && name.StartsWith(Switch, StringComparison.Ordinal))
                    nested.Add("_" + name.Substring(4));
            }
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                if (!name.StartsWith(Stem, StringComparison.Ordinal)) continue;
                if (nested.Exists(n => name.StartsWith(n, StringComparison.Ordinal))) continue;
                yield return (name, shader.GetPropertyType(i));
            }
        }

        // The look textures of a group (the MatCap image, the emission gradient) are copied as they are;
        // its other textures are painted in the source mesh's UV layout and cannot be reused on this mesh.
        internal bool KeepsTexture(string name) => name == Stem + "Tex" || name == Stem + "GradTex";
    }

    internal sealed class NeckMaterialLayer
    {
        public NeckChannel Channel;
        public Material Reference;
        public bool Copy;
        public Vector4 Scalar;
        public Texture2D Mask;

        public void Apply(Material m, Texture mask)
        {
            var c = Channel;
            if (Copy && Reference)
            {
                foreach (var (name, kind) in c.Settings(Reference.shader))
                    if (m.HasProperty(name)) Transfer(Reference, m, name, kind, c.KeepsTexture(name));
                m.SetFloat(c.Switch, 1);
                if (m.HasProperty(c.TypeProperty)) m.SetFloat(c.TypeProperty, 0);    // the mask written below is a strength
                if (c.ColorMap != null && m.HasProperty(c.ColorMap)) m.SetTexture(c.ColorMap, null);
            }
            if (c.AmountIsColor)
            {
                Color col = Scalar;
                m.SetColor(c.AmountProperty, NeckImage.Linear ? new Color(Mathf.LinearToGammaSpace(col.r), Mathf.LinearToGammaSpace(col.g), Mathf.LinearToGammaSpace(col.b), col.a) : col);
            }
            else m.SetFloat(c.AmountProperty, Scalar.x);
            m.SetTexture(c.MaskProperty, mask);
            m.SetTextureScale(c.MaskProperty, Vector2.one);
            m.SetTextureOffset(c.MaskProperty, Vector2.zero);
            if (m.HasProperty(c.MaskProperty + "_ScrollRotate")) m.SetVector(c.MaskProperty + "_ScrollRotate", Vector4.zero);
        }

        static void Transfer(Material from, Material to, string name, ShaderPropertyType kind, bool keepTexture)
        {
            if (kind == ShaderPropertyType.Texture)
            {
                to.SetTexture(name, keepTexture ? from.GetTexture(name) : null);
                to.SetTextureScale(name, from.GetTextureScale(name));
                to.SetTextureOffset(name, from.GetTextureOffset(name));
            }
            else if (kind == ShaderPropertyType.Color) to.SetColor(name, from.GetColor(name));
            else if (kind == ShaderPropertyType.Vector) to.SetVector(name, from.GetVector(name));
            else if (kind == ShaderPropertyType.Int) to.SetInteger(name, from.GetInteger(name));
            else to.SetFloat(name, from.GetFloat(name));
        }
    }

    internal static class NeckMaterial
    {
        // lilToon effect groups the seam blends, in the order they are written.
        internal static readonly string[] Groups = { "Shadow", "MatCap", "MatCap2nd", "Rim", "RimShade", "Emission" };

        static bool On(Material m, NeckChannel c) => m && m.HasProperty(c.Switch) && m.GetFloat(c.Switch) > .5f &&
            m.HasProperty(c.MaskProperty) && m.HasProperty(c.AmountProperty);

        static Vector4 AmountOf(Material m, NeckChannel c)
        {
            if (!c.AmountIsColor) { float s = m.GetFloat(c.AmountProperty); return new Vector4(s, s, s, s); }
            Color col = m.GetColor(c.AmountProperty);
            return NeckImage.Linear ? new Color(Mathf.GammaToLinearSpace(col.r), Mathf.GammaToLinearSpace(col.g), Mathf.GammaToLinearSpace(col.b), col.a) : col;
        }

        sealed class MaskReader
        {
            readonly NeckImage image;
            readonly Vector2 scale, offset;
            internal MaskReader(Material m, string property, bool ignoreST, int limit)
            {
                image = NeckImage.Read(m.GetTexture(property), limit);
                scale = ignoreST ? Vector2.one : m.GetTextureScale(property);
                offset = ignoreST ? Vector2.zero : m.GetTextureOffset(property);
            }
            internal void Fill(Color32[] pixels, int width, int height, Func<Vector4, Color32> convert)
            {
                Color last = Color.white;
                Color32 result = convert(last);
                if (image == null)
                {
                    for (int i = 0; i < pixels.Length; i++) pixels[i] = result;
                    return;
                }
                var grid = new NeckImage.Grid(image, width, height, scale, offset);
                for (int y = 0, i = 0; y < height; y++)
                    for (int x = 0; x < width; x++, i++)
                    {
                        Color c = grid.At(x, y);
                        if (c.r != last.r || c.g != last.g || c.b != last.b || c.a != last.a) { last = c; result = convert(c); }
                        pixels[i] = result;
                    }
            }

            internal Vector4 At(Vector2 mainUV) => image == null ? Vector4.one : (Vector4)image.Sample(Vector2.Scale(mainUV, scale) + offset);
        }

        static Vector4 Mul(Vector4 a, Vector4 b) => Vector4.Scale(a, b);
        static Vector4 Max(Vector4 a, Vector4 b) => Vector4.Max(a, b);
        static Vector4 Ratio(Vector4 v, Vector4 s) => new Vector4(R(v.x, s.x), R(v.y, s.y), R(v.z, s.z), R(v.w, s.w));
        static float R(float v, float s) => s > 1e-6f ? Mathf.Clamp01(v / s) : 0f;

        internal static List<NeckMaterialLayer> Build(NeckCoverage cov, Material own, Material reference, bool halfway,
            float smoothing, int maxSize)
        {
            var layers = new List<NeckMaterialLayer>();
            var field = cov.Field;
            var seeds = field.Seeds;
            int vertices = field.Positions.Length, count = cov.Width * cov.Height;
            Vector2 ownST = own.GetTextureScale(NeckLook.Main), ownOff = own.GetTextureOffset(NeckLook.Main);
            Vector2 refST = reference ? reference.GetTextureScale(NeckLook.Main) : Vector2.one;
            Vector2 refOff = reference ? reference.GetTextureOffset(NeckLook.Main) : Vector2.zero;
            foreach (var group in Groups)
            {
                var f = NeckChannel.Resolve(group, own.shader, reference ? reference.shader : null);
                if (f == null) continue;
                bool ownOn = On(own, f), refOn = On(reference, f);
                if (!ownOn && !refOn) continue;
                if (!own.HasProperty(f.MaskProperty) || !own.HasProperty(f.Switch)) continue;
                int refType = refOn ? f.TypeOf(reference) : 0;
                if (ownOn && f.TypeOf(own) != 0) continue;
                bool meet = halfway && refType == 0;     // the other side is left as it is: come all the way
                if (f.ColorMap != null && ownOn && refOn) continue;
                if (f.ColorMap != null && refOn && reference.HasProperty(f.ColorMap + "_UVMode") && reference.GetFloat(f.ColorMap + "_UVMode") != 0) continue;
                Vector4 os = ownOn ? AmountOf(own, f) : Vector4.zero, rs = refOn ? AmountOf(reference, f) : Vector4.zero;
                if (ownOn && refOn && os == rs && !own.GetTexture(f.MaskProperty) && (refType == 1 || !reference.GetTexture(f.MaskProperty))) continue;
                Vector4 ns = ownOn && refOn ? Max(os, rs) : ownOn ? os : rs;

                var ownMask = ownOn ? new MaskReader(own, f.MaskProperty, !f.MaskUsesTiling, maxSize) : null;
                var refMask = refOn ? new MaskReader(reference, f.MaskProperty, !f.MaskUsesTiling, maxSize) : null;
                var refMap = refOn && f.ColorMap != null ? NeckImage.Read(reference.GetTexture(f.ColorMap), maxSize) : null;
                Vector2 mapST = refOn && f.ColorMap != null ? reference.GetTextureScale(f.ColorMap) : Vector2.one;
                Vector2 mapOff = refOn && f.ColorMap != null ? reference.GetTextureOffset(f.ColorMap) : Vector2.zero;

                var goals = new Vector4[seeds.Length];
                for (int i = 0; i < seeds.Length; i++)
                {
                    Vector4 g = Vector4.zero;
                    if (refOn)
                    {
                        var main = Vector2.Scale(seeds[i].OtherUV, refST) + refOff;
                        Vector4 strength = refType == 1 ? Vector4.one : refMask.At(main);
                        if (refType == 2) strength = Vector4.one * strength.w;
                        g = Mul(rs, strength);
                        if (refMap != null) g = Mul(g, refMap.Sample(Vector2.Scale(seeds[i].OtherUV, mapST) + mapOff));
                    }
                    if (meet)
                    {
                        var mine = ownOn ? Mul(os, ownMask.At(Vector2.Scale(seeds[i].OwnUV, ownST) + ownOff)) : Vector4.zero;
                        g = (g + mine) * .5f;
                    }
                    goals[i] = g;
                }
                goals = NeckPlan.Smooth(seeds, goals, smoothing);
                var perVertex = new Vector4[vertices];
                float strongest = 0;
                for (int v = 0; v < vertices; v++)
                {
                    int o = field.Origin[v];
                    if (o < 0) continue;
                    perVertex[v] = Ratio(goals[o], ns);
                    strongest = Mathf.Max(strongest, Mathf.Max(Mathf.Max(perVertex[v].x, perVertex[v].y), Mathf.Max(perVertex[v].z, perVertex[v].w)));
                }
                if (!ownOn && strongest < 1f / 255f) continue;

                var pixels = new Color32[count];
                if (ownOn) ownMask.Fill(pixels, cov.Width, cov.Height, strength => Bytes(Ratio(Mul(os, strength), ns)));
                foreach (var h in cov.Hits)
                {
                    if (!cov.MixReached(perVertex, h, out var want)) continue;
                    Vector4 start = ownOn ? Ratio(Mul(os, ownMask.At(cov.TexelUV(h.Pixel))), ns) : Vector4.zero;
                    pixels[h.Pixel] = Bytes(Vector4.Lerp(start, want, cov.Amount[h.Pixel]));
                }
                cov.Pad(pixels);
                layers.Add(new NeckMaterialLayer
                {
                    Channel = f, Reference = reference, Copy = !ownOn, Scalar = ns,
                    Mask = NeckTexture.Make(pixels, cov.Width, cov.Height, true, own.name + f.MaskProperty)
                });
            }
            return layers;
        }

        static Color32 Bytes(Vector4 v) => new Color32(NeckImage.Byte(v.x), NeckImage.Byte(v.y), NeckImage.Byte(v.z), NeckImage.Byte(v.w));

        internal static void Dispose(List<NeckMaterialLayer> layers)
        {
            if (layers == null) return;
            foreach (var l in layers) if (l.Mask) Object.DestroyImmediate(l.Mask);
            layers.Clear();
        }
    }
}
