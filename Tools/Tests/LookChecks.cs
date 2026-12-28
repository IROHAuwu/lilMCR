// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, lilToon, the VRChat SDK and Modular Avatar.
// Unity -batchmode -projectPath <copy> -executeMethod LookChecks.Run -logFile <log>   (with a D3D11 device, no -nographics)
// In an open editor call LookChecks.RunAll() instead: it returns the report and does not close Unity.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using liltoon_MCR.ColorChanger;
using liltoon_MCR.Indent;
using lilMCR.PCSS;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

public static class LookChecks
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRLookCheck";
    const string Main = "Macaron/lilToon", Pcss = "Macaron/PCSS/lilToon";

    static readonly string[] Keywords =
    {
        MacaronCore.KeywordOffsetRim, MacaronCore.KeywordHalftone, MacaronCore.KeywordDroplet,
        MacaronCore.KeywordPattern, MacaronCore.KeywordTransmission, MacaronCore.KeywordPcssHalftone,
        MacaronCore.KeywordShadowLock,
    };

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static Material New(string shader)
    {
        Shader s = Shader.Find(shader);
        Require(s != null, "missing shader " + shader);
        var m = new Material(s) { name = shader.Replace('/', '_') };
        MacaronCore.SyncShaderKeywords(m);
        return m;
    }

    static Material Set(Material m, string prop, float value)
    {
        Require(m.HasProperty(prop), m.shader.name + " has no " + prop);
        m.SetFloat(prop, value);
        MacaronCore.SyncShaderKeywords(m);
        return m;
    }

    static string On(Material m) { return string.Join(" ", Keywords.Where(m.IsKeywordEnabled)); }

    // Only the part of the sync that belongs to the looks: Fur does not declare the occlusion method keywords, so
    // the complete sync has always reported a change for it.
    static bool Settled(Material m)
    {
        return !(bool)typeof(MacaronCore).GetMethod("SyncLook", Any).Invoke(null, new object[] { m, MacaronLook.None, false, false });
    }

    static bool Supports(Material m, string prop)
    {
        return (bool)typeof(MacaronCore).GetMethod("SupportsFinishProperty", Any).Invoke(null, new object[] { m, prop });
    }

    static Texture Asset(string name)
    {
        string path = Folder + "/" + name + ".asset";
        var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (t != null) return t;
        t = new Texture2D(4, 4) { name = name };
        AssetDatabase.CreateAsset(t, path);
        return t;
    }

    // Existing materials: nothing turns on, nothing is assigned, a second sync of the looks changes nothing.
    static void OffByDefault()
    {
        foreach (string shader in new[] { Main, Pcss, "Macaron/lilToonLite", "Hidden/Macaron/PCSS/Fur", "Hidden/Macaron/PCSS/Gem", "Hidden/Macaron/PCSS/Refraction", "Macaron/PCSS/lilToonMulti" })
        {
            Material m = New(shader);
            Require(On(m) == "", shader + " starts with " + On(m));
            Require(Settled(m), shader + " changes on every sync");
            if (!m.HasProperty(MacaronCore.PropPatternTex)) continue;
            Require(m.GetTexture(MacaronCore.PropPatternTex) == null, shader + " has a pattern texture while it is off");
            Require(m.GetFloat("_lilMCRPCSS_DstBlend") == 0f, shader + " blend changed");
        }
    }

    static void KeywordsFollowSwitches()
    {
        Material m = New(Main);
        Require(On(Set(m, MacaronCore.PropRimMode, 1f)) == MacaronCore.KeywordOffsetRim, "offset rim: " + On(m));
        Set(m, MacaronCore.PropRimMode, 0f);
        Require(On(Set(m, MacaronCore.PropHalftone, 1f)) == MacaronCore.KeywordHalftone, "halftone: " + On(m));
        Set(m, MacaronCore.PropHalftone, 0f);
        Require(On(Set(m, MacaronCore.PropDroplet, 1f)) == MacaronCore.KeywordDroplet, "droplet: " + On(m));

        Material p = New(Pcss);
        Set(p, MacaronCore.PropPcssHalftone, 1f);
        Require(On(p) == MacaronCore.KeywordPcssHalftone, "PCSS halftone alone: " + On(p));
        Set(p, MacaronCore.PropPcssHalftone, 0f);
        Set(p, MacaronCore.PropHalftone, 1f);
        Require(On(p) == MacaronCore.KeywordHalftone, "halftone alone: " + On(p));
        Set(p, MacaronCore.PropPcssHalftone, 1f);
        Require(p.IsKeywordEnabled(MacaronCore.KeywordHalftone) && p.IsKeywordEnabled(MacaronCore.KeywordPcssHalftone), "both halftones: " + On(p));
        Set(p, MacaronCore.PropPattern, 1f);
        Set(p, MacaronCore.PropTransmission, 1f);
        Require(p.IsKeywordEnabled(MacaronCore.KeywordPattern) && p.IsKeywordEnabled(MacaronCore.KeywordTransmission), "PCSS looks: " + On(p));
        Require(p.GetFloat("_lilMCRPCSS_DstBlend") == 5f, "transmission blend");

        // PCF: not computed, values kept.
        Set(p, MacaronCore.PropPcssMode, 1f);
        Require(!p.IsKeywordEnabled(MacaronCore.KeywordPattern) && !p.IsKeywordEnabled(MacaronCore.KeywordTransmission), "PCF keeps " + On(p));
        Require(p.IsKeywordEnabled(MacaronCore.KeywordPcssHalftone), "halftone works with PCF");
        Require(p.GetFloat("_lilMCRPCSS_DstBlend") == 0f && p.GetFloat(MacaronCore.PropPattern) == 1f, "PCF values");
        Require(MacaronCore.IsLockedByPcf(p, "_lilMCRPCSS_PatternSize") && MacaronCore.IsLockedByPcf(p, "_lilMCRPCSS_PatternArea") && !MacaronCore.IsLockedByPcf(p, MacaronCore.PropPcssHalftone), "PCF lock");
        Set(p, MacaronCore.PropPcssMode, 0f);
        Require(p.IsKeywordEnabled(MacaronCore.KeywordPattern) && p.GetFloat("_lilMCRPCSS_DstBlend") == 5f, "back to PCSS");
    }

    // Families without a look: the switch may be stored (copy / paste) but nothing turns on and nothing repeats.
    static void UnsupportedFamilies()
    {
        foreach (string shader in new[] { "Macaron/lilToonLite", "Hidden/Macaron/PCSS/Fur", "Hidden/Macaron/PCSS/Gem", "Hidden/Macaron/PCSS/Refraction", "Macaron/PCSS/lilToonMulti" })
        {
            Material m = New(shader);
            m.SetFloat(MacaronCore.PropHalftone, 1f);
            m.SetFloat(MacaronCore.PropDroplet, 1f);
            if (m.HasProperty(MacaronCore.PropPcssHalftone)) m.SetFloat(MacaronCore.PropPcssHalftone, 1f);
            MacaronCore.SyncShaderKeywords(m);
            Require(On(m) == "", shader + " turned on " + On(m));
            Require(Settled(m), shader + " changes on every sync");
            Require(!Supports(m, MacaronCore.PropHalftone) && !Supports(m, MacaronCore.PropDroplet), shader + " offers the rows");
        }
        Require(!Supports(New(Main), MacaronCore.PropPattern) && !Supports(New(Main), MacaronCore.PropPcssHalftone), "PCSS rows without PCSS");
        Require(Supports(New(Pcss), MacaronCore.PropPattern) && Supports(New(Pcss), MacaronCore.PropTransmission), "PCSS rows with PCSS");
        if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 || QualitySettings.activeColorSpace != ColorSpace.Linear) return;
        foreach (string shader in new[] { Main, Pcss, "Hidden/Macaron/CutoutOutline", "Hidden/Macaron/PCSS/TransparentOutline", "Hidden/Macaron/Tessellation/Opaque" })
        {
            Material m = New(shader);
            Require(Supports(m, MacaronCore.PropHalftone) && Supports(m, MacaronCore.PropDroplet), shader + " does not offer the rows");
            Set(m, MacaronCore.PropHalftone, 1f);
            Set(m, MacaronCore.PropDroplet, 1f);
            Require(m.IsKeywordEnabled(MacaronCore.KeywordHalftone) && m.IsKeywordEnabled(MacaronCore.KeywordDroplet), shader + ": " + On(m));
        }
    }

    // Size and density can be set for all three patterns, start at the standard look and never need another variant.
    static void SizeAndDensity()
    {
        Material m = New(Pcss);
        Set(m, MacaronCore.PropHalftone, 1f);
        Set(m, MacaronCore.PropDroplet, 1f);
        Set(m, MacaronCore.PropPattern, 1f);
        string before = On(m);
        var rows = MacaronCore.Sections.First(x => x.Id == MacaronCore.FinishSection).Props;
        foreach (string prop in new[] { "_MCR_HalftoneSize", "_MCR_HalftoneDensity", "_MCR_DropletSize", "_MCR_DropletBeads", "_MCR_DropletFlow", "_MCR_DropletReflect",
            "_lilMCRPCSS_PatternSize", "_lilMCRPCSS_PatternDensity" })
        {
            Require(rows.Any(r => r.Name == prop && r.Kind == MacaronPropKind.Slider && !string.IsNullOrEmpty(r.Label)), prop + " has no row");
            Vector2 range = m.shader.GetPropertyRangeLimits(m.shader.FindPropertyIndex(prop));
            Require(range.x < m.GetFloat(prop) && range.y > m.GetFloat(prop), prop + " cannot go both ways");
            foreach (float value in new[] { range.x, range.y }) Require(On(Set(m, prop, value)) == before, prop + " changed the variant");
        }
        foreach (string prop in new[] { "_MCR_HalftoneDensity", "_lilMCRPCSS_PatternDensity" }) Require(New(Pcss).GetFloat(prop) == 1f, prop + " does not start at 1");

        // Lines run in one direction on the whole body unless the user asks for the UV layout.
        Require(New(Pcss).GetFloat("_MCR_HalftoneUV") == 0f && rows.Any(r => r.Name == "_MCR_HalftoneUV" && r.Kind == MacaronPropKind.Toggle), "halftone direction row");
        Require(On(Set(m, "_MCR_HalftoneUV", 1f)) == before, "_MCR_HalftoneUV changed the variant");
        foreach (string prop in new[] { "_MCR_HalftoneLess", "_MCR_HalftoneSoft" })
        {
            Require(New(Pcss).GetFloat(prop) == 0f && rows.Any(r => r.Name == prop && r.Kind == MacaronPropKind.Slider), prop + " row");
            Require(On(Set(m, prop, 1f)) == before, prop + " changed the variant");
        }

        // The density of a bundled pattern is stored in more than one channel. Water has none: its brightness decides.
        for (int kind = 0; kind < MacaronCore.PatternKindOwn; kind++)
        {
            Set(m, MacaronCore.PropPatternKind, kind);
            var t = (Texture2D)m.GetTexture(MacaronCore.PropPatternTex);
            Require(!UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsSRGBFormat(t.graphicsFormat)
                && UnityEngine.Experimental.Rendering.GraphicsFormatUtility.GetComponentCount(t.graphicsFormat) >= (kind == 3 ? 1 : 3), t.name + ": " + t.graphicsFormat);
        }
        Set(m, MacaronCore.PropPcssMode, 1f);
        Require(MacaronCore.IsLockedByPcf(m, "_lilMCRPCSS_PatternDensity"), "PCF lock of the density");
    }

    // Unity takes constant buffers with the same name and size for one buffer. The look keywords exist in the fragment stage
    // only, so their variables must not change the size of $Globals, or it can become as large as the vertex stage's one.
    static void LooksHaveTheirOwnBuffers()
    {
        var forward = new[] { "_MCR_HALFTONE_ON", "_MCR_DROPLET_ON", "_MCR_OFFSET_RIM_ON", "_MCR_SHADOW_LOCK_ON" };
        var pcss = new[] { "_LMP_HALFTONE_ON", "_LMP_PATTERN_ON", "_LMP_TRANS_ON" };
        CheckBuffers(Main, "FORWARD", new[] { "DIRECTIONAL" }, forward);
        CheckBuffers(Pcss, "LILMCR_PCSS_SHADOW", new[] { "SPOT", "SHADOWS_DEPTH" }, pcss);
    }

    static void CheckBuffers(string shader, string passName, string[] common, string[] looks)
    {
        ShaderData.Subshader sub = ShaderUtil.GetShaderData(Shader.Find(shader)).GetSubshader(0);
        ShaderData.Pass pass = Enumerable.Range(0, sub.PassCount).Select(sub.GetPass).First(x => x.Name == passName);
        int plain = GlobalsSize(pass, common);
        foreach (string look in looks) Require(GlobalsSize(pass, common.Concat(new[] { look }).ToArray()) == plain, passName + ": " + look + " changes $Globals");
        Require(GlobalsSize(pass, common.Concat(looks).ToArray()) == plain, passName + ": all looks together change $Globals");
    }

    static int GlobalsSize(ShaderData.Pass pass, string[] keywords)
    {
        ShaderData.VariantCompileInfo v = pass.CompileVariant(UnityEditor.Rendering.ShaderType.Fragment, keywords,
            UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
        Require(v.Success, string.Join(" ", keywords) + " does not compile");
        return v.ConstantBuffers.First(x => x.Name == "$Globals").Size;
    }

    static ShaderData.Pass Pass(string shader, string name)
    {
        ShaderData.Subshader sub = ShaderUtil.GetShaderData(Shader.Find(shader)).GetSubshader(0);
        return Enumerable.Range(0, sub.PassCount).Select(sub.GetPass).First(x => x.Name == name);
    }

    static ShaderData.VariantCompileInfo Compile(ShaderData.Pass pass, UnityEditor.Rendering.ShaderType stage, string keywords)
    {
        ShaderData.VariantCompileInfo v = pass.CompileVariant(stage, keywords.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries),
            UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
        Require(v.Success, pass.Name + " " + stage + " " + keywords + ": " + string.Join(" / ", v.Messages.Select(x => x.message + " @" + x.line).Distinct()));
        return v;
    }

    // The passes with a vertex function of their own read the data of lilToon's UDIM Discard and ID Mask, so hidden parts of a
    // mesh cast no World Shadow and no PCSS shadow. (Whether lilToon compiles these features depends on its shader settings.)
    static void HiddenPartsInOwnPasses()
    {
        foreach (string shader in new[] { Pcss, "Macaron/PCSS/lilToonMulti", "Hidden/Macaron/PCSS/Tessellation/Opaque" })
            foreach (string name in new[] { "MCR_WORLD_CAPTURE", "LILMCR_PCSS_SHADOW" })
                foreach (string press in new[] { "", " _MCR_INDENT_ON" })
                {
                    string keywords = (name == "LILMCR_PCSS_SHADOW" ? "SPOT SHADOWS_DEPTH" : "") + press;
                    ShaderData.VariantCompileInfo v = Compile(Pass(shader, name), UnityEditor.Rendering.ShaderType.Vertex, keywords);
                    Compile(Pass(shader, name), UnityEditor.Rendering.ShaderType.Fragment, keywords);
                    if (shader.Contains("Multi"))        // always compiled in this one
                        Require(v.Attributes.Contains(UnityEngine.Rendering.VertexAttribute.TexCoord1) && v.Attributes.Contains(UnityEngine.Rendering.VertexAttribute.TexCoord7),
                            shader + " " + name + keywords + " does not read the UV sets");
                }
    }

    // lilToonMulti compiles the main color correction by keyword; the tint of the PCSS shadow needs it like the surface.
    static void MultiPcssFollowsMainColorCorrection()
    {
        ShaderData.Pass pass = Pass("Macaron/PCSS/lilToonMulti", "LILMCR_PCSS_SHADOW");
        byte[] plain = Compile(pass, UnityEditor.Rendering.ShaderType.Fragment, "SPOT SHADOWS_DEPTH").ShaderData;
        byte[] corrected = Compile(pass, UnityEditor.Rendering.ShaderType.Fragment, "SPOT SHADOWS_DEPTH EFFECT_HUE_VARIATION").ShaderData;
        Require(!plain.SequenceEqual(corrected), "the keyword changes nothing");
    }

    // Vertex outputs of a D3D11 shader (OSGN chunk: count, 8, then 24 bytes each with name offset and semantic index first).
    static List<string> VertexOutputs(byte[] dxbc)
    {
        int at = Encoding.ASCII.GetString(dxbc).IndexOf("OSGN", StringComparison.Ordinal);
        Require(at >= 0, "no output signature");
        int data = at + 8;
        return Enumerable.Range(0, BitConverter.ToInt32(dxbc, data)).Select(i =>
        {
            int name = data + BitConverter.ToInt32(dxbc, data + 8 + i * 24);
            return Encoding.ASCII.GetString(dxbc, name, Array.IndexOf(dxbc, (byte)0, name) - name) + BitConverter.ToInt32(dxbc, data + 12 + i * 24);
        }).ToList();
    }

    // Opaque materials have no alpha in the shadow maps, so the world position (TEXCOORD4) must not be interpolated there.
    static void OpaqueShadowPassHasNoPosition()
    {
        foreach (string press in new[] { "", " _MCR_INDENT_ON" })
        {
            List<string> outputs = VertexOutputs(Compile(Pass(Main, "SHADOW_CASTER"), UnityEditor.Rendering.ShaderType.Vertex, "SHADOWS_DEPTH" + press).ShaderData);
            Require(outputs.Contains("TEXCOORD1") && !outputs.Contains("TEXCOORD4"), "shadow pass" + press + " writes " + string.Join(" ", outputs));
        }
    }

    // Both shadow passes multiply a color that already has the fog in it, so they need the fog factor in every variant that draws.
    static void ShadowPassesKnowTheFog()
    {
        foreach (string shader in new[] { Pcss, "Hidden/Macaron/PCSS/Cutout", "Hidden/Macaron/PCSS/Transparent", "Macaron/PCSS/lilToonLite", "Hidden/Macaron/PCSS/Fur", "Hidden/Macaron/PCSS/Tessellation/Opaque", "Macaron/PCSS/lilToonMulti" })
            foreach (string eyes in new[] { "", " STEREO_INSTANCING_ON" })
            {
                ShaderData.Pass pass = Pass(shader, "LILMCR_PCSS_SHADOW");
                var stage = shader.Contains("Tessellation") ? UnityEditor.Rendering.ShaderType.Domain : UnityEditor.Rendering.ShaderType.Vertex;
                Require(!VertexOutputs(Compile(pass, stage, "SPOT SHADOWS_DEPTH" + eyes).ShaderData).Contains("TEXCOORD4"), shader + eyes + ": the pass without fog is not the plain one");
                foreach (string fog in new[] { " FOG_LINEAR", " FOG_EXP", " FOG_EXP2" })
                {
                    Require(VertexOutputs(Compile(pass, stage, "SPOT SHADOWS_DEPTH" + fog + eyes).ShaderData).Contains("TEXCOORD4"), shader + fog + eyes + ": no fog");
                    Compile(pass, UnityEditor.Rendering.ShaderType.Fragment, "SPOT SHADOWS_DEPTH" + fog + eyes);
                }
            }
        ShaderData.Pass world = ShaderUtil.GetShaderData(Shader.Find("Hidden/liltoon_MCR/WorldShadow")).GetSubshader(0).GetPass(0);
        foreach (string eyes in new[] { "", " STEREO_INSTANCING_ON" })
        {
            byte[] plain = Compile(world, UnityEditor.Rendering.ShaderType.Fragment, eyes).ShaderData;
            foreach (string fog in new[] { "FOG_LINEAR", "FOG_EXP", "FOG_EXP2" })
                Require(!Compile(world, UnityEditor.Rendering.ShaderType.Fragment, fog + eyes).ShaderData.SequenceEqual(plain), "World Shadow " + fog + eyes + ": no fog");
        }
    }

    static readonly string[] BlackStates = { "ColorMask", "ZTest", "DstBlendFA", "BlendOpFA", "BlendOpAlphaFA", "BlendOpAlpha", "SrcBlendAlpha", "DstBlendAlpha",
        "StencilComp", "StencilWriteMask", "StencilPass", "StencilFail", "StencilZFail" };

    // Macaron_SkipBlackForwardAdd as it is in custom_insert.hlsl: red = 1 where the draw is left out. Passes: plain, fur.
    static Shader BlackLightProbe()
    {
        string insert = AssetDatabase.FindAssets("custom_insert").Select(AssetDatabase.GUIDToAssetPath).Single(p => p.EndsWith("lilMCR/custom_insert.hlsl", StringComparison.Ordinal));
        string source = System.IO.File.ReadAllText(insert);
        string[] floats = new[] { "_", "_Fur" }.SelectMany(p => BlackStates.Select(s => p + s)).ToArray();
        string functions = "#include \"UnityCG.cginc\"\nfloat4 _ProbeLight;\n#define _LightColor0 _ProbeLight\n" + string.Concat(floats.Select(f => "float " + f + ";\n"))
            + Function(source, "bool Macaron_BlackDrawAddsNothing(") + Function(source, "bool Macaron_SkipBlackForwardAdd(")
            + "float4 vert(float4 v : POSITION, float2 uv : TEXCOORD0) : SV_Position { return float4(uv * 2 - 1, 0.5, 1); }\n"
            + "float4 frag(float4 p : SV_Position) : SV_Target { return Macaron_SkipBlackForwardAdd() ? 1 : 0; }\n";
        string text = "Shader \"Hidden/LookCheckBlack\" { Properties { _ProbeLight(\"\", Vector) = (0,0,0,0)\n" + string.Concat(floats.Select(f => f + "(\"\", Float) = 0\n")) + "} SubShader { Cull Off ZTest Always\n"
            + string.Concat(new[] { "", "#define LIL_FUR\n" }.Select(define => "Pass { CGPROGRAM\n#pragma vertex vert\n#pragma fragment frag\n#pragma target 5.0\n" + define + functions + "ENDCG }\n")) + "} }\n";
        System.IO.File.WriteAllText(Folder + "/BlackLightProbe.shader", text);
        AssetDatabase.ImportAsset(Folder + "/BlackLightProbe.shader");
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(Folder + "/BlackLightProbe.shader");
        Require(shader != null && !ShaderUtil.ShaderHasError(shader), "probe shader");
        return shader;
    }

    static bool LeftOut(Material m, int pass)
    {
        RenderTexture rt = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear), old = RenderTexture.active;
        var tex = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        try
        {
            Graphics.Blit(null, rt, m, pass);
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            return tex.GetPixel(0, 0).r > 0.5f;
        }
        finally { RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(tex); }
    }

    // A black light (the PCSS light) draws no fur in lilToon's additional light passes, but only where the render states of the material guarantee that nothing would change.
    static void BlackLightLeavesOutFur()
    {
        Shader probe = BlackLightProbe();
        var cases = new[]
        {
            new { Shader = Main, Pass = 0, Groups = new[] { "_" } },
            new { Shader = "Hidden/Macaron/Fur", Pass = 1, Groups = new[] { "_", "_Fur" } },
            new { Shader = "Hidden/Macaron/FurCutout", Pass = 1, Groups = new[] { "_", "_Fur" } },
            new { Shader = "Hidden/Macaron/FurTwoPass", Pass = 1, Groups = new[] { "_", "_Fur" } },
            new { Shader = "Hidden/Macaron/MultiFur", Pass = 1, Groups = new[] { "_", "_Fur" } },
        };
        foreach (var c in cases)
        {
            Material source = New(c.Shader), m = new Material(probe);
            foreach (string name in c.Groups.SelectMany(g => BlackStates.Select(s => g + s)))
            {
                Require(source.HasProperty(name), c.Shader + " has no " + name);
                m.SetFloat(name, source.GetFloat(name));
            }
            Require(LeftOut(m, c.Pass), c.Shader + ": the default states draw a black light");
            m.SetVector("_ProbeLight", new Vector4(0f, 0.01f, 0f, 1f));
            Require(!LeftOut(m, c.Pass), c.Shader + ": a light with a color is left out");
            m.SetVector("_ProbeLight", new Vector4(0f, 0f, 0f, 1f));
            foreach (string g in c.Groups)
            {
                Action<string, float> drawn = (state, value) =>
                {
                    float before = m.GetFloat(g + state);
                    m.SetFloat(g + state, value);
                    Require(!LeftOut(m, c.Pass), c.Shader + ": left out with " + g + state + " " + value);
                    m.SetFloat(g + state, before);
                };
                drawn("DstBlendFA", 0f); drawn("BlendOpFA", 1f); drawn("BlendOpAlphaFA", 1f); drawn("ZTest", 3f); drawn("ZTest", 0f);
                drawn("SrcBlendAlpha", 0f); drawn("StencilComp", 3f); drawn("StencilZFail", 2f); drawn("StencilPass", 3f);
                drawn("ZTest", 2f);
                if (g != "_") drawn("ColorMask", 0f);
            }
            if (c.Pass > 0) Require(!LeftOut(new Material(probe), c.Pass), c.Shader + ": left out without the properties");
        }

        // The real passes.
        Func<string, string, UnityEditor.Rendering.ShaderType, string, bool> reads = (shader, pass, stage, state) =>
            Compile(Pass(shader, pass), stage, "POINT").ConstantBuffers.Any(b => b.Fields.Any(f => f.Name == state));
        var vertex = UnityEditor.Rendering.ShaderType.Vertex;
        Require(reads("Hidden/Macaron/Fur", "FORWARD_ADD", vertex, "_FurStencilZFail") && reads("Hidden/Macaron/Fur", "FORWARD_ADD_FUR", vertex, "_FurStencilZFail"), "fur draws a black light");
        Require(reads("Hidden/Macaron/Fur", "FORWARD_ADD_FUR", UnityEditor.Rendering.ShaderType.Geometry, "_FurStencilZFail")
            && reads("Hidden/Macaron/FurTwoPass", "FORWARD_ADD_FUR_PRE", UnityEditor.Rendering.ShaderType.Geometry, "_FurStencilZFail"), "the shells of a black light are built");
    }

    // An avatar with a PCSS light: "Worn" is on the renderer, "Clipped" comes with a clip, "Set" with an MA Material Setter.
    static void WithPcssAvatar(Action<GameObject, Material[]> check)
    {
        var root = new GameObject("LookPcssAvatar", typeof(VRC.SDK3.Avatars.Components.VRCAvatarDescriptor));   // MA references need an avatar root
        try
        {
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Quad);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            Material[] materials = new[] { "Worn", "Clipped", "Set" }.Select(name =>
            {
                Material m = New(Pcss);
                AssetDatabase.CreateAsset(m, Folder + "/Pcss" + name + ".mat");
                return m;
            }).ToArray();
            body.GetComponent<Renderer>().sharedMaterial = materials[0];
            var clip = new AnimationClip { name = "PcssSwap" };
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                new[] { new ObjectReferenceKeyframe { time = 0f, value = materials[1] } });
            AssetDatabase.CreateAsset(clip, Folder + "/PcssSwap.anim");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/PcssSwap.controller");
            controller.AddMotion(clip);
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            var setter = new GameObject("Setter");
            setter.transform.SetParent(root.transform, false);
            setter.AddComponent<ModularAvatarMaterialSetter>().Objects = new List<MaterialSwitchObject> {
                new MaterialSwitchObject { Object = new AvatarObjectReference(body), Material = materials[2], MaterialIndex = 0 } };
            LilMCRPcssSetup.Apply(root);
            check(root, materials);
        }
        finally { DestroyPcssAvatar(root); }
    }

    static void DestroyPcssAvatar(GameObject root)
    {
        LilMCRPcssSetup.Remove(root, true);
        AssetDatabase.DeleteAsset(LilMCRPcssSetup.AvatarFolder(root));
        if (AssetDatabase.IsValidFolder(LilMCRPcssSetup.AssetFolder) && AssetDatabase.FindAssets("", new[] { LilMCRPcssSetup.AssetFolder }).Length == 0)
            AssetDatabase.DeleteAsset(LilMCRPcssSetup.AssetFolder);
        Object.DestroyImmediate(root);
    }

    // Skinned cubes of 1 m on a hip bone 0.75 m above the ground, below an armature of the given scale.
    static GameObject SkinnedPcssAvatar(string name, float armatureScale, params KeyValuePair<string, Material>[] parts)
    {
        var root = new GameObject(name, typeof(VRC.SDK3.Avatars.Components.VRCAvatarDescriptor), typeof(Animator));
        var armature = new GameObject("Armature").transform;
        armature.SetParent(root.transform, false);
        armature.localScale = Vector3.one * armatureScale;
        var hips = new GameObject("Hips").transform;
        hips.SetParent(armature, false);
        hips.position = new Vector3(0f, 0.75f, 0f);
        string path = Folder + "/Skinned" + armatureScale + ".asset";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh == null)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mesh = Object.Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(cube);
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1f }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { Matrix4x4.Scale(Vector3.one / armatureScale) };
            AssetDatabase.CreateAsset(mesh, path);
        }
        foreach (var part in parts)
        {
            var r = new GameObject(part.Key).AddComponent<SkinnedMeshRenderer>();
            r.transform.SetParent(root.transform, false);
            r.sharedMesh = mesh; r.bones = new[] { hips }; r.rootBone = hips; r.sharedMaterial = part.Value;
            r.localBounds = new Bounds(Vector3.zero, Vector3.one / armatureScale);
        }
        return root;
    }

    // What the hips need for every direction of the light, in meters: the object matrix of a skinned mesh has no scale.
    static float NeededPcssReach(GameObject avatar)
    {
        Vector3 hips = avatar.transform.Find("Armature/Hips").position, light = LilMCRPcssSetup.FindLight(avatar).transform.position, center = LilMCRPcssSetup.FindRig(avatar).position;
        return Mathf.Max(Vector3.Distance(hips, light), Vector3.Distance(hips, center) + Vector3.Distance(center, light)) + 0.75f;
    }

    static void PcssReachOfScaledAvatars()
    {
        foreach (var scale in new[] { new Vector2(1f, 1f), new Vector2(100f, 1f), new Vector2(1f, 1.5f), new Vector2(1f, 2f), new Vector2(100f, 0.5f) })
        {
            Material m = New(Pcss);
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath(Folder + "/PcssReach.mat"));
            GameObject root = SkinnedPcssAvatar("LookPcssReachAvatar", scale.x, new KeyValuePair<string, Material>("Body", m));
            try
            {
                root.transform.localScale = Vector3.one * scale.y;
                LilMCRPcssSetup.Apply(root);
                float reach = m.GetFloat("_lilMCRPCSS_Reach"), needed = NeededPcssReach(root);
                Require(Mathf.Abs(reach - needed) < 0.001f, "armature x" + scale.x + ", avatar x" + scale.y + ": reach " + reach + " instead of " + needed);
            }
            finally { DestroyPcssAvatar(root); }
        }
    }

    // Build of an avatar set up by a version that divided the reach by the scale of the bones: corrected on the copy, and
    // range and reach follow ScaleFactor. "Bare" gets a PCSS material only by a clip, the reach of "Own" is animated by the user.
    static void PcssScaleBuild()
    {
        const string layerName = "lilMCR PCSS Scale", reachCurve = "material._lilMCRPCSS_Reach";
        const VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType FX = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX;
        Material worn = New(Pcss), clipped = New(Pcss), plain = new Material(Shader.Find("Standard"));
        AssetDatabase.CreateAsset(worn, Folder + "/PcssScaleWorn.mat");
        AssetDatabase.CreateAsset(clipped, Folder + "/PcssScaleClipped.mat");
        AssetDatabase.CreateAsset(plain, Folder + "/PcssScalePlain.mat");
        GameObject root = SkinnedPcssAvatar("LookPcssScaleAvatar", 100f, new KeyValuePair<string, Material>("Worn", worn),
            new KeyValuePair<string, Material>("Bare", plain), new KeyValuePair<string, Material>("Own", worn));
        GameObject built = null;
        try
        {
            GameObject prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
            prop.name = "Prop"; prop.transform.SetParent(root.transform, false);
            prop.transform.localPosition = new Vector3(0f, 0.75f, 0f); // At scale 1: a smaller mesh gets a longer reach.
            prop.GetComponent<Renderer>().sharedMaterial = worn;

            var clip = new AnimationClip { name = "PcssScale" };
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Bare", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"),
                new[] { new ObjectReferenceKeyframe { time = 0f, value = clipped } });
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Own", typeof(SkinnedMeshRenderer), reachCurve), AnimationCurve.Constant(0f, 1f, 7f));
            AssetDatabase.CreateAsset(clip, Folder + "/PcssScale.anim");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/PcssScale.controller");
            controller.AddMotion(clip);
            var boolScale = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/PcssScaleBool.controller");
            boolScale.AddParameter("ScaleFactor", AnimatorControllerParameterType.Bool);
            var descriptor = root.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            descriptor.customizeAnimationLayers = true;
            descriptor.specialAnimationLayers = new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];
            Func<RuntimeAnimatorController, VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[]> layers = c => new[] {
                new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer { type = FX, animatorController = c, isDefault = c == null } };
            descriptor.baseAnimationLayers = layers(controller);
            LilMCRPcssSetup.Apply(root);
            float needed = NeededPcssReach(root);
            foreach (Material m in new[] { worn, clipped })
            {
                Require(LilMCRPcssSetup.IsPcss(m) && Mathf.Abs(m.GetFloat("_lilMCRPCSS_Reach") - needed) < 0.001f, "Apply: " + m.name);
                m.SetFloat("_lilMCRPCSS_Reach", needed / 100f);
            }
            var files = new Object[] { worn, clipped, plain, clip };
            Func<string> stored = () => string.Join("\n", files.Select(f => EditorJsonUtility.ToJson(f)));
            string before = stored();

            Func<Action<GameObject>, AnimatorController> build = change =>
            {
                if (built != null) Object.DestroyImmediate(built);
                built = Object.Instantiate(root);
                change(built);
                nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(built);
                Require(stored() == before, "a file of the project was changed");
                return built.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == FX).animatorController as AnimatorController;
            };
            Func<string, float> reachOf = name => built.transform.Find(name).GetComponent<Renderer>().sharedMaterial.GetFloat("_lilMCRPCSS_Reach");

            AnimatorController fx = build(a => { });
            Require(Mathf.Abs(reachOf("Worn") - needed) < 0.001f, "the build keeps a reach of " + reachOf("Worn") + " instead of " + needed);
            var swapped = fx.animationClips.Distinct().SelectMany(c => AnimationUtility.GetObjectReferenceCurveBindings(c).SelectMany(b => AnimationUtility.GetObjectReferenceCurve(c, b)))
                .Select(k => k.value as Material).Where(m => m != null && LilMCRPcssSetup.IsPcss(m)).ToArray();
            Require(swapped.Length > 0 && swapped.All(m => Mathf.Abs(m.GetFloat("_lilMCRPCSS_Reach") - needed) < 0.001f), "reach of the material in the clip");
            Light light = LilMCRPcssSetup.FindLight(built);
            string lightPath = AnimationUtility.CalculateTransformPath(light.transform, built.transform);
            var tree = (BlendTree)fx.layers.Single(l => l.name == layerName).stateMachine.defaultState.motion;
            Require(tree.blendParameter == "ScaleFactor" && fx.parameters.Single(p => p.name == "ScaleFactor").defaultFloat == 1f, "scale parameter");
            Require(tree.children.Length == 2, "end points of the scale");
            foreach (ChildMotion child in tree.children)
            {
                var end = (AnimationClip)child.motion;
                EditorCurveBinding[] curves = AnimationUtility.GetCurveBindings(end);
                string[] names = curves.Select(b => b.path + " " + b.propertyName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                string[] want = new[] { "Bare " + reachCurve, "Worn " + reachCurve, lightPath + " m_Range" }.OrderBy(x => x, StringComparer.Ordinal).ToArray();
                Require(names.SequenceEqual(want), "scaled values: " + string.Join(", ", names));
                foreach (EditorCurveBinding b in curves)
                {
                    float value = AnimationUtility.GetEditorCurve(end, b).Evaluate(0f), one = b.path == lightPath ? light.range : needed, now;
                    Require(Mathf.Abs(value - one * child.threshold) <= 0.001f * child.threshold, b.path + " at scale " + child.threshold + ": " + value);
                    if (b.path != "Bare") Require(AnimationUtility.GetFloatValue(built, b, out now) && Mathf.Abs(now - one) < 0.001f, "Unity does not know " + b.path + " " + b.propertyName);
                }
            }

            fx = build(a => a.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>().baseAnimationLayers = layers(null));
            Require(fx != null && fx.layers.Any(l => l.name == layerName), "no FX layer: the light does not follow the avatar scale");

            fx = build(a => a.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>().baseAnimationLayers = layers(boolScale));
            Require(fx.layers.All(l => l.name != layerName) && fx.parameters.Single(p => p.name == "ScaleFactor").type == AnimatorControllerParameterType.Bool, "a ScaleFactor of another type");
            Require(Mathf.Abs(reachOf("Worn") - needed) < 0.001f, "reach without the scale layer: " + reachOf("Worn"));

            fx = build(a => Object.DestroyImmediate(LilMCRPcssSetup.FindRig(a).gameObject));
            Require(fx.layers.All(l => l.name != layerName) && fx.parameters.All(p => p.name != "ScaleFactor"), "an avatar without the light got the scale layer");
            Require(Mathf.Approximately(reachOf("Worn"), needed / 100f), "an avatar without the light got another reach");
        }
        finally
        {
            if (built != null) Object.DestroyImmediate(built);
            DestroyPcssAvatar(root);
        }
    }

    // Every PCSS material the avatar can end up with follows its light, not only the worn one.
    static void PcssMaterialsOfTheMenu() => WithPcssAvatar((avatar, materials) =>
    {
        Vector4 Projection(Material m) => m.GetVector("_lilMCRPCSS_Projection");
        void Follow(string when)
        {
            int id = int.Parse(LilMCRPcssSetup.FindLight(avatar).cookie.name.Split('_').Last());
            foreach (Material m in materials)
                Require(m.GetFloat("_lilMCRPCSS_LightId") == id && Projection(m) == Projection(materials[0]) && m.GetFloat("_lilMCRPCSS_Reach") == materials[0].GetFloat("_lilMCRPCSS_Reach"),
                    when + ": " + AssetDatabase.GetAssetPath(m));
        }
        Follow("Apply");
        Vector4 before = Projection(materials[0]);
        LilMCRPcssSetup.SetCoverage(avatar, 1f);
        LilMCRPcssSetup.SetDirection(avatar, Vector3.forward, true);
        Require(Projection(materials[0]) != before, "the coverage changed nothing");
        Follow("coverage");
        LilMCRPcssSetup.SetCoverage(avatar, 2f);
        LilMCRPcssSetup.SetDirection(avatar, Vector3.right, false);
        Follow("drag");
        LilMCRPcssSharedShadow.SetForAvatar(avatar, false);
        Require(materials.All(m => m.GetFloat(LilMCRPcssSharedShadow.Property) == 0f), "self shadows only");
        Require(LilMCRPcssSetup.Remove(avatar) == 3 && !materials.Any(LilMCRPcssSetup.IsPcss), "a material keeps the PCSS shader after Remove");
    });

    // The coverage goes with a duplicated avatar, whose name and object ID have no saved value.
    static void PcssCoverageOfCopy() => WithPcssAvatar((avatar, materials) =>
    {
        LilMCRPcssSetup.SetCoverage(avatar, 1.5f);
        LilMCRPcssSetup.SetDirection(avatar, Vector3.forward, true);
        GameObject copy = Object.Instantiate(avatar);
        try
        {
            copy.name = "LookPcssAvatarCopy";
            float angle = LilMCRPcssSetup.FindLight(copy).spotAngle;
            Require(Mathf.Approximately(LilMCRPcssSetup.GetCoverage(copy), 1.5f), "coverage of the copy: " + LilMCRPcssSetup.GetCoverage(copy));
            LilMCRPcssSetup.SetDirection(copy, Vector3.right, true);
            Require(LilMCRPcssSetup.FindLight(copy).spotAngle == angle, "the light of the copy covers less");
            string[] Copies() => AssetDatabase.FindAssets("t:Material", new[] { LilMCRPcssSetup.AvatarFolder(copy) });
            int count = Copies().Length;
            LilMCRPcssSetup.SetDirection(copy, Vector3.forward, true);
            Require(Copies().Length == count, "every change leaves another material file");
        }
        finally { AssetDatabase.DeleteAsset(LilMCRPcssSetup.AvatarFolder(copy)); Object.DestroyImmediate(copy); }
    });

    // The scene can come back with another value than this PC saved last (another PC, closed without saving): the light wins.
    static void PcssCoverageFollowsLight() => WithPcssAvatar((avatar, materials) =>
    {
        LilMCRPcssSetup.SetCoverage(avatar, 0.7f);
        Light light = LilMCRPcssSetup.FindLight(avatar);
        Require(Mathf.Approximately(light.shadowRadius, 0.7f), "the light does not keep the coverage: " + light.shadowRadius);
        LilMCRPcssSetup.SetDirection(avatar, Vector3.forward, true);
        float angle = light.spotAngle;
        LilMCRPcssSetup.SetCoverage(avatar, 1.5f);
        light.shadowRadius = 0.7f;
        Require(Mathf.Approximately(LilMCRPcssSetup.GetCoverage(avatar), 0.7f), "an old saved value is shown: " + LilMCRPcssSetup.GetCoverage(avatar));
        LilMCRPcssSetup.SetDirection(avatar, Vector3.right, true);
        Require(light.spotAngle == angle && Mathf.Approximately(light.shadowRadius, 0.7f), "a new direction changes the coverage: " + angle + " -> " + light.spotAngle);
    });

    static void PatternTexture()
    {
        Material m = New(Pcss);
        Set(m, MacaronCore.PropPattern, 1f);
        var seen = new HashSet<Texture>();
        for (int kind = 0; kind < MacaronCore.PatternKindOwn; kind++)
        {
            Set(m, MacaronCore.PropPatternKind, kind);
            Texture t = m.GetTexture(MacaronCore.PropPatternTex);
            Require(t != null && seen.Add(t), "pattern " + kind + " has no texture of its own");
            // Only Water reads a single channel; the others keep density or groups of figures in the other channels.
            var format = ((Texture2D)t).format;
            Require(format == (kind == 3 ? TextureFormat.BC4 : TextureFormat.BC7), "pattern " + kind + " is imported as " + format);
        }
        Set(m, MacaronCore.PropPatternKind, MacaronCore.PatternKindOwn);
        Require(m.GetTexture(MacaronCore.PropPatternTex) == null, "own pattern starts with a bundled texture");
        Texture own = Asset("Own");
        m.SetTexture(MacaronCore.PropPatternTex, own);
        MacaronCore.SyncShaderKeywords(m);
        Require(m.GetTexture(MacaronCore.PropPatternTex) == own, "own texture replaced");
        Set(m, MacaronCore.PropPatternKind, 2f);
        Require(m.GetTexture(MacaronCore.PropPatternTex) != own, "bundled texture not assigned");
        Set(m, MacaronCore.PropPatternKind, MacaronCore.PatternKindOwn);
        Require(m.GetTexture(MacaronCore.PropPatternTex) == own, "own texture not restored");
        // An emptied slot stays empty.
        m.SetTexture(MacaronCore.PropPatternTex, null);
        MacaronCore.SyncShaderKeywords(m);
        Set(m, MacaronCore.PropPatternKind, 0f);
        Set(m, MacaronCore.PropPatternKind, MacaronCore.PatternKindOwn);
        Require(m.GetTexture(MacaronCore.PropPatternTex) == null, "a removed texture came back");
    }

    static void PcssRemovedAndAddedAgain()
    {
        Material m = New(Pcss);
        Texture mask = Asset("Mask");
        Set(m, MacaronCore.PropPattern, 1f);
        Set(m, MacaronCore.PropPatternKind, 4f);
        Set(m, MacaronCore.PropTransmission, 1f);
        m.SetTexture(MacaronCore.PropTransmissionMask, mask);
        Texture star = m.GetTexture(MacaronCore.PropPatternTex);
        m.shader = Shader.Find(Main);
        MacaronCore.SyncShaderKeywords(m);
        Require(On(m) == "", "without PCSS: " + On(m));
        m.shader = Shader.Find(Pcss);
        MacaronCore.SyncShaderKeywords(m);
        Require(m.IsKeywordEnabled(MacaronCore.KeywordPattern) && m.IsKeywordEnabled(MacaronCore.KeywordTransmission), "PCSS again: " + On(m));
        Require(m.GetFloat(MacaronCore.PropPatternKind) == 4f && m.GetTexture(MacaronCore.PropPatternTex) == star
            && m.GetTexture(MacaronCore.PropTransmissionMask) == mask, "settings lost");
    }

    static void BuildClone()
    {
        Material m = New(Pcss);
        Require(!MacaronCore.NeedsBuildMaterialSync(m, false, false) || MacaronCore.SyncShaderKeywordsForBuild(m, false, false), "check without a change");
        Texture mask = Asset("Mask");
        m.SetTexture(MacaronCore.PropPatternTex, Asset("Own"));
        m.SetTexture(MacaronCore.PropTransmissionMask, mask);
        m.SetTexture(MacaronCore.PropDropletMask, mask);
        MacaronCore.SyncShaderKeywords(m);
        Require(m.GetTexture(MacaronCore.PropPatternTex) != null && m.GetTexture(MacaronCore.PropDropletMask) == mask, "an asset lost its textures");
        Require(!m.IsKeywordEnabled(MacaronCore.KeywordMasks), "droplet mask counts while the droplets are off");
        Require(MacaronCore.NeedsBuildMaterialSync(m, false, false), "unused textures not noticed");
        var clone = new Material(m);
        MacaronCore.SyncShaderKeywordsForBuild(clone, false, false);
        Require(clone.GetTexture(MacaronCore.PropPatternTex) == null && clone.GetTexture(MacaronCore.PropTransmissionMask) == null
            && clone.GetTexture(MacaronCore.PropDropletMask) == null, "unused textures stay in the build");
        Require(!MacaronCore.NeedsBuildMaterialSync(clone, false, false), "the clone still needs a sync");

        // Switched on by an animation: keyword and textures stay, also in a later copy.
        var kept = new Material(m);
        const MacaronLook look = MacaronLook.Droplet | MacaronLook.Pattern | MacaronLook.Transmission;
        MacaronCore.SyncShaderKeywordsForBuild(kept, false, false, false, false, look);
        Require(!MacaronCore.NeedsBuildMaterialSync(kept, false, false, false, false, look), "the kept clone still needs a sync");
        var later = new Material(kept);
        MacaronCore.SyncShaderKeywordsForBuild(later, false, false);
        foreach (Material k in new[] { kept, later })
        {
            Require(k.IsKeywordEnabled(MacaronCore.KeywordDroplet) && k.IsKeywordEnabled(MacaronCore.KeywordPattern)
                && k.IsKeywordEnabled(MacaronCore.KeywordTransmission) && !k.IsKeywordEnabled(MacaronCore.KeywordHalftone), "kept looks: " + On(k));
            Require(k.IsKeywordEnabled(MacaronCore.KeywordMasks) && k.GetTexture(MacaronCore.PropDropletMask) == mask
                && k.GetTexture(MacaronCore.PropPatternTex) != null, "kept textures");
        }
    }

    // The menu's world lock: only a build copy whose lock is animated has the code, and no later sync takes it away.
    static void WorldLockOnlyWhereAnimated()
    {
        foreach (string shader in new[] { Main, Pcss, "Macaron/lilToonLite", "Macaron/lilToonMulti", "Hidden/Macaron/Gem", "Hidden/Macaron/Refraction" })
        {
            Material m = New(shader);
            m.SetFloat(MacaronCore.PropShadowLock, 1f);
            typeof(MacaronCore).GetMethod("SyncLook", Any).Invoke(null, new object[] { m, MacaronLook.ShadowLock, false, true });
            Require(On(m) == "", shader + ": a material that is edited has " + On(m));
            var plain = new Material(m);
            MacaronCore.SyncShaderKeywordsForBuild(plain, false, false);
            Require(On(plain) == "", shader + ": a build without the lock has " + On(plain));
            var locked = new Material(m);
            Require(MacaronCore.NeedsBuildMaterialSync(locked, false, false, false, false, MacaronLook.ShadowLock), shader + ": the lock is not noticed");
            MacaronCore.SyncShaderKeywordsForBuild(locked, false, false, false, false, MacaronLook.ShadowLock);
            var later = new Material(locked);
            MacaronCore.SyncShaderKeywordsForBuild(later, false, false);
            MacaronCore.SyncShaderKeywords(later);
            Require(On(locked) == MacaronCore.KeywordShadowLock && On(later) == On(locked), shader + ": " + On(locked) + " / " + On(later));
            Require(Settled(later), shader + " changes on every sync");
        }
        Material fur = New("Hidden/Macaron/Fur");
        MacaronCore.SyncShaderKeywordsForBuild(fur, false, false, false, false, MacaronLook.ShadowLock);
        Require(On(fur) == "" && Settled(fur) && fur.GetTag("MCR_KeepLook", false, "") == "", "Fur has no lock");
    }

    // The GTAO variant without the wide band: only while Wide Amount is 0 at rest and in every animation.
    static void NoWideBandOnlyAtZero()
    {
        foreach (string shader in new[] { Main, Pcss, "Macaron/lilToonLite", "Macaron/lilToonMulti", "Hidden/Macaron/Gem", "Hidden/Macaron/Refraction" })
        {
            Material m = New(shader);
            Set(m, "_MCR_OccEnable", 1f);
            Set(m, MacaronCore.PropOccMethod, 2f);
            bool Narrow(Material k) => k.IsKeywordEnabled(MacaronCore.KeywordGtaoNoWide);
            Require(Narrow(m) && Settled(m), shader + ": GTAO without Wide compiles the wide band");
            Require(!Narrow(Set(new Material(m), MacaronCore.PropGtaoWide, 0.5f)), shader + ": Wide Amount has no effect");
            var animated = new Material(m);
            Require(MacaronCore.NeedsBuildMaterialSync(animated, false, false, false, false, MacaronLook.GtaoWide), shader + ": the animated amount is not noticed");
            MacaronCore.SyncShaderKeywordsForBuild(animated, false, false, false, false, MacaronLook.GtaoWide);
            var later = new Material(animated);
            MacaronCore.SyncShaderKeywordsForBuild(later, false, false);
            Require(!Narrow(animated) && !Narrow(later), shader + ": an animated Wide Amount lost its code");
        }
        Material ssao = New(Main);
        Set(ssao, "_MCR_OccEnable", 1f);
        Set(ssao, MacaronCore.PropOccMethod, 0f);
        Require(!ssao.IsKeywordEnabled(MacaronCore.KeywordGtaoNoWide), "SSAO has a second variant");
    }

    // The project scan takes back occlusion keywords that contradict the settings, and never sets one: an animation may need the rest.
    static void ScanClearsWrongOcclusionKeywords()
    {
        MethodInfo sync = typeof(MacaronCore).GetMethods(Any).Single(x => x.Name == "SyncShaderKeywords" && x.GetParameters().Length > 3);
        string[] all = { MacaronCore.KeywordOccSSAO, MacaronCore.KeywordOccRay, MacaronCore.KeywordOccGTAO, MacaronCore.KeywordOccSoft, MacaronCore.KeywordNoDepthFx };
        foreach (string shader in new[] { Main, "Macaron/lilToonLite" })
            foreach (bool on in new[] { true, false })
                foreach (string[] held in new[] { all, new string[0] })
                {
                    Material m = New(shader);
                    foreach (string prop in new[] { "_MCR_OccEnable", "_MCR_ShadowEnable", "_MCR_DepthRimEnable" }) m.SetFloat(prop, on ? 1f : 0f);
                    m.SetFloat(MacaronCore.PropOccMethod, 2f);
                    foreach (string k in all) if (held.Contains(k)) m.EnableKeyword(k); else m.DisableKeyword(k);
                    sync.Invoke(null, new object[] { m, false, false, false, false, false, false, MacaronLook.None });
                    string want = held.Length == 0 ? "" : on ? MacaronCore.KeywordOccGTAO : MacaronCore.KeywordNoDepthFx;
                    Require(string.Join(" ", all.Where(m.IsKeywordEnabled)) == want, shader + ", depth effects " + on + ": " + string.Join(" ", all.Where(m.IsKeywordEnabled)));
                }
    }

    static void AnimatedSwitches()
    {
        var root = new GameObject("LookCheckAvatar");
        try
        {
            var animator = root.AddComponent<Animator>();
            Material a = New(Pcss), b = New(Pcss), c = New(Pcss);
            foreach (var kv in new[] { new KeyValuePair<string, Material>("A", a), new KeyValuePair<string, Material>("B", b), new KeyValuePair<string, Material>("C", c) })
            {
                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = kv.Key;
                go.transform.SetParent(root.transform, false);
                go.GetComponent<Renderer>().sharedMaterial = kv.Value;
            }
            var clip = new AnimationClip { name = "Look" };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("A", typeof(MeshRenderer), "material." + MacaronCore.PropDroplet), AnimationCurve.Constant(0f, 1f, 1f));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("A", typeof(MeshRenderer), "material." + MacaronCore.PropPattern), AnimationCurve.Constant(0f, 1f, 1f));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("B", typeof(MeshRenderer), "material." + MacaronCore.PropPattern), AnimationCurve.Constant(0f, 1f, 1f));
            // The other groups of the same scan: a switch, a path that does not exist (every material counts), a swapped material.
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("C", typeof(MeshRenderer), "material._MCR_OccEnable"), AnimationCurve.Constant(0f, 1f, 1f));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Gone", typeof(MeshRenderer), "material._MCR_SkinEnable"), AnimationCurve.Constant(0f, 1f, 1f));
            Material d = New(Pcss);
            AssetDatabase.CreateAsset(d, Folder + "/Swapped.mat");
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("A", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                new[] { new ObjectReferenceKeyframe { time = 0f, value = d } });
            AssetDatabase.CreateAsset(clip, Folder + "/Look.anim");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Look.controller");
            controller.AddMotion(clip);
            animator.runtimeAnimatorController = controller;

            MacaronCore.AnimatedMaterials all = MacaronCore.CollectAnimatedMaterials(root);
            foreach (Dictionary<Material, MacaronLook> found in new[] { all.Look, MacaronCore.CollectAnimatedLookMaterials(root) })
            {
                MacaronLook la, lb, ld;
                found.TryGetValue(a, out la);
                found.TryGetValue(b, out lb);
                found.TryGetValue(d, out ld);
                Require(la == (MacaronLook.Droplet | MacaronLook.Pattern), "A: " + la);
                Require(lb == MacaronLook.Pattern, "B: " + lb);
                Require(ld == la, "swapped into A: " + ld);
                Require(!found.ContainsKey(c), "C has no animated look");
            }
            Require(all.Depth.SetEquals(new[] { c }) && all.Depth.SetEquals(MacaronCore.CollectAnimatedDepthMaterials(root)), "depth switches");
            Require(all.Skin.IsSupersetOf(new[] { a, b, c, d }) && all.Skin.SetEquals(MacaronCore.CollectAnimatedSkinMaterials(root)), "unresolved path");
            Require(all.Indent.Count == 0 && all.OccMethod.Count == 0, "groups nothing animates");
        }
        finally { Object.DestroyImmediate(root); }
    }

    static Material WithLookTextures(string name)
    {
        Material m = New(Pcss);
        m.name = name;
        m.SetTexture(MacaronCore.PropPatternTex, Asset("Own"));
        Set(m, MacaronCore.PropPatternKind, MacaronCore.PatternKindOwn);
        m.SetTexture(MacaronCore.PropTransmissionMask, Asset("Mask"));
        m.SetTexture(MacaronCore.PropDropletMask, Asset("Mask"));
        return m;
    }

    static void RequireLooks(Material m, bool kept, string where)
    {
        foreach (string prop in new[] { MacaronCore.PropPatternTex, MacaronCore.PropTransmissionMask, MacaronCore.PropDropletMask })
            Require(m.GetTexture(prop) != null == kept, where + ": " + prop + (kept ? " was cleared" : " stays in the build"));
        foreach (string keyword in new[] { MacaronCore.KeywordPattern, MacaronCore.KeywordTransmission, MacaronCore.KeywordDroplet })
            Require(m.IsKeywordEnabled(keyword) == kept, where + ": " + keyword);
    }

    // Tools that copy a material during a build: a look that only an animation switches on keeps its textures.
    static void BuildCopiesKeepAnimatedLooks()
    {
        var root = new GameObject("LookCopyAvatar");
        try
        {
            Material animated = WithLookTextures("Animated"), still = WithLookTextures("Still");
            foreach (Material m in new[] { animated, still })
            {
                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = m.name;
                go.transform.SetParent(root.transform, false);
                go.GetComponent<Renderer>().sharedMaterial = m;
            }
            var clip = new AnimationClip { name = "Copies" };
            foreach (string prop in new[] { MacaronCore.PropDroplet, MacaronCore.PropPattern, MacaronCore.PropTransmission })
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Animated", typeof(MeshRenderer), "material." + prop), AnimationCurve.Constant(0f, 1f, 1f));
            AssetDatabase.CreateAsset(clip, Folder + "/Copies.anim");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Copies.controller");
            controller.AddMotion(clip);
            root.AddComponent<Animator>().runtimeAnimatorController = controller;

            // Color Changer, for a whole material and for a single slot.
            var result = new CCSession.Result();
            result.materials[animated] = new Material(animated);
            result.materials[still] = new Material(still);
            result.perSlot.Add(new CCSession.SlotMaterial { original = animated, material = new Material(animated) });
            Material slot = result.perSlot[0].material;
            Dictionary<Material, Material> map = CCOutput.Persist(result, o => { }, MacaronCore.CollectAnimatedMaterials(root));
            RequireLooks(map[animated], true, "Color Changer");
            RequireLooks(slot, true, "Color Changer slot");
            RequireLooks(map[still], false, "Color Changer, not animated");

            // The see-through layer of Sheer Hair is a later copy with the transparent shader: it reads the kept looks from the tag.
            Type hair = AppDomain.CurrentDomain.GetAssemblies().SelectMany(x => x.GetTypes()).First(t => t.Name == "HairBuilder");
            foreach (Material source in new[] { map[animated], map[still] })
            {
                var layer = (Material)hair.GetMethod("MakeTranslucent", Any).Invoke(null, new object[] { source, 0, 0.5f, 3000, false, new List<string>() });
                Require(layer.shader != source.shader, "the layer uses the same shader");
                RequireLooks(layer, source == map[animated], "Sheer Hair");
            }
        }
        finally { Object.DestroyImmediate(root); }
    }

    // Complete NDMF builds: an animation switches the looks of "Body" on, and its material is changed by a clip, an MA Material
    // Swap and an MA Material Setter, without and with Skin Press (switched on in the material, or only on the panel).
    // Every material that "Body" can end up with keeps the looks; those of "Still", which nothing animates, are cleaned.
    static void SwitchedMaterialsKeepLooks()
    {
        foreach (string press in new[] { "off", "material", "panel" })
        {
            string where = "Skin Press " + press;
            var root = new GameObject("LookSwitchAvatar");
            try
            {
                var made = new Dictionary<string, Material>();
                Func<string, Material> stored = name =>
                {
                    Material m = WithLookTextures(name);
                    if (press == "material") Set(m, "_MCR_IndentEnable", 1f);
                    AssetDatabase.CreateAsset(m, Folder + "/" + press + name + ".mat");
                    return made[name] = m;
                };
                Material worn = stored("Worn"), clipped = stored("Clipped"), swapped = stored("Swapped"), set = stored("Set");
                Material still = stored("StillWorn"), stillSet = stored("StillSet");
                Func<string, Material, GameObject> mesh = (name, m) =>
                {
                    GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Object.DestroyImmediate(go.GetComponent<Collider>());
                    go.name = name;
                    go.transform.SetParent(root.transform, false);
                    go.GetComponent<Renderer>().sharedMaterial = m;
                    return go;
                };
                GameObject body = mesh("Body", worn), other = mesh("Still", still);
                string before = string.Join("\n", made.Values.Select(m => EditorJsonUtility.ToJson(m)));

                var clip = new AnimationClip { name = "Switches" };
                foreach (string prop in new[] { MacaronCore.PropDroplet, MacaronCore.PropPattern, MacaronCore.PropTransmission })
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(MeshRenderer), "material." + prop), AnimationCurve.Constant(0f, 1f, 1f));
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0f, value = worn }, new ObjectReferenceKeyframe { time = 1f, value = clipped } });
                AssetDatabase.CreateAsset(clip, Folder + "/" + press + ".anim");
                var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/" + press + ".controller");
                controller.AddMotion(clip);
                root.AddComponent<Animator>();
                var descriptor = root.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                descriptor.customizeAnimationLayers = true;
                descriptor.baseAnimationLayers = new[] { new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer {
                    type = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX, animatorController = controller } };
                descriptor.specialAnimationLayers = new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];

                Func<string, GameObject> toggle = name =>
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<ModularAvatarMenuInstaller>();
                    go.AddComponent<ModularAvatarMenuItem>().Control = new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control {
                        name = name, type = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType.Toggle, value = 1f };
                    return go;
                };
                toggle("Swap").AddComponent<ModularAvatarMaterialSwap>().Swaps = new List<MatSwap> { new MatSwap { From = worn, To = swapped } };
                toggle("Setter").AddComponent<ModularAvatarMaterialSetter>().Objects = new List<MaterialSwitchObject> {
                    new MaterialSwitchObject { Object = new AvatarObjectReference(body), Material = set, MaterialIndex = 0 },
                    new MaterialSwitchObject { Object = new AvatarObjectReference(other), Material = stillSet, MaterialIndex = 0 } };

                if (press != "off")
                {
                    var holder = new GameObject(MacaronIndent.ObjectName);
                    holder.transform.SetParent(root.transform, false);
                    var indent = holder.AddComponent<MacaronIndent>();
                    indent.installMenu = false;
                    indent.targetRenderers.Add(body.GetComponent<Renderer>());
                    indent.targetRenderers.Add(other.GetComponent<Renderer>());
                    if (press == "panel")
                    {
                        indent.SetMaterialSlot(body.GetComponent<Renderer>(), 0, worn, true);
                        indent.SetMaterialSlot(other.GetComponent<Renderer>(), 0, still, true);
                    }
                }

                nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(root);

                var found = new Dictionary<string, HashSet<Material>> { { "Body", new HashSet<Material>() }, { "Still", new HashSet<Material>() } };
                foreach (string name in found.Keys) found[name].Add(root.transform.Find(name).GetComponent<Renderer>().sharedMaterial);
                var fx = descriptor.baseAnimationLayers.First(l => l.type == VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
                foreach (AnimationClip c in fx.animationClips.Distinct())
                    foreach (EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(c))
                        foreach (ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(c, b))
                            if (k.value is Material && found.ContainsKey(b.path)) found[b.path].Add((Material)k.value);

                foreach (string source in new[] { "Worn", "Clipped", "Swapped", "Set" })
                    Require(found["Body"].Any(m => m.name.Contains(source)), where + ": no " + source + " in the build: " + string.Join(" ", found["Body"].Select(m => m.name)));
                Require(found["Still"].Any(m => m.name.Contains("StillSet")), where + ": no StillSet in the build");
                foreach (Material m in found["Body"]) RequireLooks(m, true, where + ", " + m.name);
                foreach (Material m in found["Still"]) RequireLooks(m, false, where + ", " + m.name);
                if (press != "off")
                    Require(root.transform.Find("Body").GetComponent<Renderer>().sharedMaterial.IsKeywordEnabled(MacaronCore.KeywordIndent), where + ": not in the build");
                Require(string.Join("\n", made.Values.Select(m => EditorJsonUtility.ToJson(m))) == before, where + ": a material of the project was changed");
            }
            finally { Object.DestroyImmediate(root); }
        }
    }

    static void ResetAndCopy()
    {
        Material m = New(Pcss);
        Texture own = Asset("Own");
        Set(m, MacaronCore.PropPattern, 1f);
        Set(m, MacaronCore.PropPatternKind, MacaronCore.PatternKindOwn);
        m.SetTexture(MacaronCore.PropPatternTex, own);
        Set(m, MacaronCore.PropPatternKind, 1f);
        Set(m, MacaronCore.PropRimMode, 1f);
        Set(m, MacaronCore.PropHalftone, 1f);

        Material copy = New(Pcss);
        foreach (int i in MacaronCore.McrPropertyIndices(m.shader)) MacaronCore.CopyProperty(m, copy, m.shader.GetPropertyName(i));
        MacaronCore.SyncShaderKeywords(copy);
        Require(On(copy) == On(m) && copy.GetTexture(MacaronCore.PropPatternTex) == m.GetTexture(MacaronCore.PropPatternTex), "copy: " + On(copy));

        MacaronCore.ResetToDefaults(m, false);
        Require(On(m) == "" && m.GetFloat(MacaronCore.PropPattern) == 0f, "reset: " + On(m));
        Require(m.GetTexture(MacaronCore.PropPatternTex) == own, "reset without textures lost the user's own texture");
        MacaronCore.ResetToDefaults(m, true);
        Require(m.GetTexture(MacaronCore.PropPatternTex) == null, "reset with textures");
    }

    // Quality tiers leave the rim type and the looks alone.
    static void TiersKeepLooks()
    {
        Material m = New(Pcss);
        Set(m, MacaronCore.PropRimMode, 1f);
        Set(m, MacaronCore.PropDroplet, 1f);
        Set(m, MacaronCore.PropPattern, 1f);
        string before = On(m);
        for (int tier = 0; tier < MacaronCore.TierLabels.Length; tier++)
        {
            MacaronCore.ApplyTier(m, tier);
            Require(On(m) == before, "tier " + tier + ": " + On(m));
        }
    }

    static void TableAndTexts()
    {
        Shader main = Shader.Find(Main), pcss = Shader.Find(Pcss);
        var keys = new HashSet<string>(ML.Keys);
        foreach (MacaronSection s in MacaronCore.Sections.Where(x => x.Id == "rim" || x.Id == MacaronCore.FinishSection))
        {
            foreach (MacaronProp p in s.Props)
            {
                Shader shader = MacaronCore.IsPcssLookProperty(p.Name) ? pcss : main;
                Require(shader.FindPropertyIndex(p.Name) >= 0, p.Name + " is not in " + shader.name);
                Require(p.TextureExtra == null || shader.FindPropertyIndex(p.TextureExtra) >= 0, p.TextureExtra + " is missing");
                Require(p.ParentToggle == null || s.Props.Any(x => x.Name == p.ParentToggle && x.Kind == MacaronPropKind.Toggle), p.Name + " has no parent row");
                Require(p.ParentOther == null || p.ParentToggle != null && s.Props.Any(x => x.Name == p.ParentOther && x.Kind == MacaronPropKind.Toggle), p.Name + " has no second parent row");
                foreach (string text in new[] { p.Label, p.Tooltip }.Concat(p.Options ?? new string[0]).Concat(p.PairLabels ?? new string[0]))
                    Require(string.IsNullOrEmpty(text) || text == "Offset Rim" || keys.Contains(text), "not translated: " + text);
            }
        }
    }

    // One PCSS, one PCF and one plain material: the batch row changes only the ones that can show the look.
    static void BatchWindow()
    {
        var window = ScriptableObject.CreateInstance<MacaronBatchEditor>();
        try
        {
            Material plain = New(Main), soft = New(Pcss), pcf = Set(New(Pcss), MacaronCore.PropPcssMode, 1f);
            Type t = typeof(MacaronBatchEditor);
            t.GetField("source", Any).SetValue(window, Enum.ToObject(t.GetNestedType("Source", Any), 0));
            ((List<Material>)t.GetField("targets", Any).GetValue(window)).AddRange(new[] { plain, pcf, soft });
            Require((bool)t.GetMethod("EnsureWork", Any).Invoke(window, null), "no work material");
            Action load = () => t.GetMethod("LoadFromFirstTarget", Any).Invoke(window, null);
            load();
            var work = (Material)t.GetField("work", Any).GetValue(window);
            Require(work.HasProperty(MacaronCore.PropPattern), "PCSS rows missing");

            Action<string, float> apply = (prop, value) =>
            {
                work.SetFloat(prop, value);
                t.GetMethod("ApplyPropByName", Any).Invoke(window, new object[] { prop, prop });
            };
            apply(MacaronCore.PropPattern, 1f);
            Require(soft.IsKeywordEnabled(MacaronCore.KeywordPattern), "PCSS material not changed");
            Require(pcf.GetFloat(MacaronCore.PropPattern) == 0f, "PCF material changed");
            Require(work.GetTexture(MacaronCore.PropPatternTex) == soft.GetTexture(MacaronCore.PropPatternTex), "the window does not show the pattern");
            apply(MacaronCore.PropRimMode, 1f);
            Require(new[] { plain, soft, pcf }.All(m => m.IsKeywordEnabled(MacaronCore.KeywordOffsetRim)), "rim type not applied to all");

            // A source without PCSS leaves the PCSS looks of the targets alone (the loop of "copy settings from").
            Material source = Set(New(Main), MacaronCore.PropRimMode, 0f);
            Require(!source.HasProperty(MacaronCore.PropPattern), "plain material has PCSS properties");

            ((List<Material>)t.GetField("targets", Any).GetValue(window)).RemoveAll(m => m != plain);
            load();
            Require(!work.HasProperty(MacaronCore.PropPattern), "PCSS rows shown without PCSS");
        }
        finally { Object.DestroyImmediate(window); }
    }

    static string Function(string source, string head)
    {
        int start = source.IndexOf(head, StringComparison.Ordinal);
        Require(start >= 0, "not found: " + head);
        return source.Substring(start, source.IndexOf("\n}", start, StringComparison.Ordinal) + 2 - start) + "\n";
    }

    // The direction functions of Offset Rim as they are in custom_insert.hlsl, on one quad: left half = main light, right half = second.
    static Shader RimProbe()
    {
        string insert = AssetDatabase.FindAssets("custom_insert").Select(AssetDatabase.GUIDToAssetPath).Single(p => p.EndsWith("lilMCR/custom_insert.hlsl", StringComparison.Ordinal));
        string source = System.IO.File.ReadAllText(insert);
        string[] floats = { "_MCR_OffsetRimSpace", "_MCR_OffsetRimFollow", "_MCR_AdjShadowStrength", "_MCR_AdjShadowYaw", "_MCR_AdjShadowPitch", "_MCR_AdjShadowLock", "_MCR_AdjShadowLockX", "_MCR_AdjShadowLockZ",
            "_MCR_AdjLightStrength", "_MCR_AdjLightYaw", "_MCR_AdjLightPitch" };
        string[] vectors = { "_MCR_OffsetRimDirection", "_MCR_OffsetRimDirection2", "_MCR_AvatarBasisX", "_MCR_AvatarBasisY", "_MCR_AvatarBasisZ" };
        string text = "Shader \"Hidden/LookCheckRim\" { Properties {\n"
            + string.Concat(floats.Select(f => f + "(\"\", Float) = 0\n")) + string.Concat(vectors.Select(v => v + "(\"\", Vector) = (0,0,0,0)\n"))
            + "} SubShader { Cull Off ZTest Always Pass { CGPROGRAM\n#pragma vertex vert\n#pragma fragment frag\n#pragma target 5.0\n#define _MCR_SHADOW_LOCK_ON\n#include \"UnityCG.cginc\"\n"
            + "#define MCR_EPS 1e-6\nstatic const float4x4 same = {1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1};\n#define LIL_MATRIX_M same\n#define LIL_MATRIX_V same\n"
            + string.Concat(floats.Select(f => "float " + f + ";\n")) + string.Concat(vectors.Select(v => "float4 " + v + ";\n"))
            + Function(source, "float3 MCR_LightDirViewLocked(") + Function(source, "float MCR_ShadowLock(") + Function(source, "float3 MCR_SlerpDir(") + Function(source, "void MCR_OffsetRimTurn(") + Function(source, "void MCR_OffsetRimLights(")
            + "float4 vert(float4 v : POSITION, float2 uv : TEXCOORD0, out float2 o : TEXCOORD0) : SV_Position { o = uv; return float4(uv * 2 - 1, 0.5, 1); }\n"
            + "float4 frag(float4 p : SV_Position, float2 uv : TEXCOORD0) : SV_Target { float3 a, b; MCR_OffsetRimLights(true, a, b); return float4(uv.x < 0.5 ? a : b, 1); }\nENDCG } } }\n";
        System.IO.File.WriteAllText(Folder + "/RimProbe.shader", text);
        AssetDatabase.ImportAsset(Folder + "/RimProbe.shader");
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(Folder + "/RimProbe.shader");
        Require(shader != null && !ShaderUtil.ShaderHasError(shader), "probe shader");
        return shader;
    }

    static Vector3[] RimLights(Material m)
    {
        RenderTexture rt = RenderTexture.GetTemporary(2, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear), old = RenderTexture.active;
        var tex = new Texture2D(2, 1, TextureFormat.RGBAFloat, false, true);
        try
        {
            Graphics.Blit(null, rt, m);
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 2, 1), 0, 0);
            return tex.GetPixels().Select(c => new Vector3(c.r, c.g, c.b)).ToArray();
        }
        finally { RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(tex); }
    }

    static void Near(Vector3 a, Vector3 b, string what)
    {
        Require(Vector3.Distance(a, b) < 0.002f, what + ": " + a.ToString("F3") + " instead of " + b.ToString("F3"));
    }

    // Offset Rim follows the directions of the light menu, and both lights turn like one rig.
    static void RimFollowsLightMenu()
    {
        Func<float, float, Vector3> at = (yaw, pitch) =>
        {
            float y = yaw * Mathf.Deg2Rad, p = pitch * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(y) * Mathf.Cos(p), Mathf.Sin(p), Mathf.Cos(y) * Mathf.Cos(p));
        };
        Vector3 first = at(50f, 20f), second = at(-70f, 5f);
        var m = new Material(RimProbe());
        m.SetVector("_MCR_AvatarBasisX", Vector3.right); m.SetVector("_MCR_AvatarBasisY", Vector3.up); m.SetVector("_MCR_AvatarBasisZ", Vector3.forward);
        m.SetVector("_MCR_OffsetRimDirection", first * 2f); m.SetVector("_MCR_OffsetRimDirection2", second);
        m.SetFloat("_MCR_OffsetRimFollow", 1f);
        Vector3[] v = RimLights(m);
        Near(v[0], first, "menu off, main"); Near(v[1], second, "menu off, second");

        foreach (string menu in new[] { "Shadow", "Light" })
        {
            m.SetFloat("_MCR_Adj" + menu + "Yaw", 90f); m.SetFloat("_MCR_Adj" + menu + "Pitch", 20f); m.SetFloat("_MCR_Adj" + menu + "Strength", 1f);
            v = RimLights(m);
            Near(v[0], at(90f, 20f), menu + " yaw, main"); Near(v[1], at(-30f, 5f), menu + " yaw, second");
            foreach (float yaw in new[] { -180f, -75f, 0f, 130f })
                foreach (float pitch in new[] { -90f, -30f, 0f, 45f, 90f })
                {
                    m.SetFloat("_MCR_Adj" + menu + "Yaw", yaw); m.SetFloat("_MCR_Adj" + menu + "Pitch", pitch);
                    v = RimLights(m);
                    Near(v[0], at(yaw, Mathf.Clamp(pitch, -89f, 89f)), menu + " " + yaw + "/" + pitch);
                    Require(Mathf.Abs(Vector3.Angle(v[0], v[1]) - Vector3.Angle(first, second)) < 0.2f, menu + " " + yaw + "/" + pitch + ": the lights moved against each other");
                }
            m.SetFloat("_MCR_OffsetRimFollow", 0f);
            v = RimLights(m);
            Near(v[0], first, "not following, main"); Near(v[1], second, "not following, second");
            m.SetFloat("_MCR_OffsetRimFollow", 1f);
            m.SetFloat("_MCR_Adj" + menu + "Strength", 0.5f); m.SetFloat("_MCR_Adj" + menu + "Yaw", 90f); m.SetFloat("_MCR_Adj" + menu + "Pitch", 20f);
            Near(RimLights(m)[0], (first + at(90f, 20f)).normalized, menu + " half strength");
            m.SetFloat("_MCR_Adj" + menu + "Strength", 0f);
        }

        // Both menus in use: the light direction counts.
        m.SetFloat("_MCR_AdjShadowStrength", 1f); m.SetFloat("_MCR_AdjShadowYaw", -40f); m.SetFloat("_MCR_AdjLightStrength", 1f);
        Near(RimLights(m)[0], at(90f, 20f), "both menus");
        // World lock: shadow direction on the frozen front (here a quarter turn), world axes for World without a PCSS light (2).
        m.SetFloat("_MCR_AdjLightStrength", 0f); m.SetFloat("_MCR_AdjShadowPitch", 0f); m.SetFloat("_MCR_AdjShadowLock", 1f); m.SetFloat("_MCR_AdjShadowLockX", 1f);
        Vector3 d = at(-40f, 0f);
        Near(RimLights(m)[0], new Vector3(d.z, 0f, d.x), "locked");
        m.SetFloat("_MCR_OffsetRimSpace", 2f); m.SetFloat("_MCR_AdjShadowLock", 2f);
        Near(RimLights(m)[0], d, "locked, world axes");
    }

    // Build with a height gradient: measured per mesh origin, shared materials split only where the origin differs, avatar
    // scaling through ScaleFactor, nothing for an avatar without the gradient.
    static void RimGradientBuild()
    {
        foreach (float gradient in new[] { 2f, 0f })
        {
            var root = new GameObject("LookGradientAvatar");
            Mesh mesh = null;
            try
            {
                Material m = Set(Set(New(Main), MacaronCore.PropRimMode, 1f), "_MCR_DepthRimEnable", 1f);
                Set(m, MacaronCore.PropRimGradient, gradient);
                AssetDatabase.CreateAsset(m, Folder + "/Gradient" + gradient + ".mat");
                string stored = EditorJsonUtility.ToJson(m);
                var descriptor = root.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                descriptor.ViewPosition = new Vector3(0f, 0.93f * 1.5f, 0.1f);       // body height 1.5 m
                var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Gradient" + gradient + ".controller");
                descriptor.customizeAnimationLayers = true;
                descriptor.baseAnimationLayers = new[] { new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer {
                    type = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX, animatorController = controller } };
                descriptor.specialAnimationLayers = new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];
                root.AddComponent<Animator>();
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                mesh = Object.Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1f }, mesh.vertexCount).ToArray();
                mesh.bindposes = new[] { Matrix4x4.identity };
                AssetDatabase.CreateAsset(mesh, Folder + "/Gradient" + gradient + ".asset");
                foreach (var bone in new[] { new KeyValuePair<string, float>("Hips", 0.75f), new KeyValuePair<string, float>("Head", 1.35f) })
                {
                    var b = new GameObject(bone.Key).transform;
                    b.SetParent(root.transform, false);
                    b.localPosition = new Vector3(0f, bone.Value, 0f);
                    b.localRotation = Quaternion.Euler(0f, 0f, 90f);                 // bone axes that are not the avatar's
                    foreach (string part in new[] { "A", "B" })
                    {
                        var r = new GameObject(bone.Key + part).AddComponent<SkinnedMeshRenderer>();
                        r.transform.SetParent(root.transform, false);
                        r.sharedMesh = mesh; r.bones = new[] { b }; r.rootBone = b; r.sharedMaterial = m;
                    }
                }
                cube.name = "Prop"; cube.transform.SetParent(root.transform, false);
                cube.transform.localPosition = new Vector3(0f, 0.75f, 0f); cube.transform.localScale = Vector3.one * 0.2f;
                cube.GetComponent<Renderer>().sharedMaterial = m;

                nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(root);

                Require(EditorJsonUtility.ToJson(m) == stored, "the project's material was changed");
                Func<string, Renderer> find = name => root.GetComponentsInChildren<Renderer>(true).Single(r => r.name == name);
                var fx = descriptor.baseAnimationLayers[0].animatorController as AnimatorController;
                bool scaled = fx != null && fx.layers.Any(l => l.name == "lilMCR Offset Rim Scale");
                Require(scaled == gradient > 0f, "scale layer " + scaled + " with gradient " + gradient);
                if (gradient == 0f) continue;
                Require(!AssetDatabase.GetAssetPath(fx).StartsWith(Folder), "the project's controller was changed");
                Require(find("HipsA").sharedMaterial == find("HipsB").sharedMaterial && find("HeadA").sharedMaterial == find("HeadB").sharedMaterial, "materials split without need");
                foreach (var want in new[] { new KeyValuePair<string, Vector2>("HipsA", new Vector2(1f / 1.5f, 0.5f)), new KeyValuePair<string, Vector2>("HeadA", new Vector2(1f / 1.5f, 0.9f)), new KeyValuePair<string, Vector2>("Prop", new Vector2(0.2f / 1.5f, 0.5f)) })
                {
                    Vector4 body = find(want.Key).sharedMaterial.GetVector(MacaronCore.PropRimBody);
                    Require(Vector2.Distance(body, want.Value) < 0.001f, want.Key + " height " + body.ToString("F4"));
                }
                Require(Vector3.Distance(find("HipsA").sharedMaterial.GetVector("_MCR_AvatarBasisY"), new Vector3(1f, 0f, 0f)) < 0.001f, "up axis of the bone");
                var tree = (BlendTree)fx.layers.First(l => l.name == "lilMCR Offset Rim Scale").stateMachine.defaultState.motion;
                Require(tree.blendParameter == "ScaleFactor" && fx.parameters.Single(p => p.name == "ScaleFactor").defaultFloat == 1f, "scale parameter");
                foreach (ChildMotion child in tree.children)
                {
                    EditorCurveBinding[] curves = AnimationUtility.GetCurveBindings((AnimationClip)child.motion);
                    Require(curves.Select(x => x.path).OrderBy(x => x).SequenceEqual(new[] { "HeadA", "HeadB", "HipsA", "HipsB" }), "scaled meshes: " + string.Join(" ", curves.Select(x => x.path)));
                    Require(curves.All(x => Mathf.Approximately(AnimationUtility.GetEditorCurve((AnimationClip)child.motion, x).Evaluate(0f), child.threshold)), "scale values");
                }
            }
            finally { Object.DestroyImmediate(root); }
        }
    }

    // Materials that a clip or an MA Material Setter puts into a slot, and the worn one that comes back, are measured for the
    // mesh that gets them. "Bare" wears no gradient and only gets one by a clip: it follows the avatar scale as well.
    static void RimGradientSwaps()
    {
        var root = new GameObject("LookGradientSwapAvatar");
        try
        {
            var files = new List<Object>();
            Func<string, float, Material> stored = (name, gradient) =>
            {
                Material m = Set(Set(Set(New(Main), MacaronCore.PropRimMode, 1f), "_MCR_DepthRimEnable", 1f), MacaronCore.PropRimGradient, gradient);
                AssetDatabase.CreateAsset(m, Folder + "/GradientSwap" + name + ".mat");
                files.Add(m);
                return m;
            };
            Material worn = stored("Worn", 2f), clipped = stored("Clipped", 2f), set = stored("Set", 2f), plain = stored("Plain", 0f);

            var descriptor = root.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            descriptor.ViewPosition = new Vector3(0f, 0.93f * 1.5f, 0.1f);           // body height 1.5 m
            root.AddComponent<Animator>();
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh mesh = Object.Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1f }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            AssetDatabase.CreateAsset(mesh, Folder + "/GradientSwap.asset");
            var heights = new Dictionary<string, float> { { "Low", 0.3f }, { "High", 1.2f }, { "Bare", 0.75f } };
            foreach (var h in heights)
            {
                var b = new GameObject(h.Key + "Bone").transform;
                b.SetParent(root.transform, false);
                b.localPosition = new Vector3(0f, h.Value, 0f);
                var r = new GameObject(h.Key).AddComponent<SkinnedMeshRenderer>();
                r.transform.SetParent(root.transform, false);
                r.sharedMesh = mesh; r.bones = new[] { b }; r.rootBone = b; r.sharedMaterial = h.Key == "Bare" ? plain : worn;
            }
            cube.name = "Prop"; cube.transform.SetParent(root.transform, false);
            cube.transform.localPosition = new Vector3(0f, 0.6f, 0f); cube.transform.localScale = Vector3.one * 0.2f;
            cube.GetComponent<Renderer>().sharedMaterial = plain;

            var clip = new AnimationClip { name = "GradientSwaps" };
            foreach (string name in new[] { "Low", "High", "Bare", "Prop" })
            {
                bool wears = name == "Low" || name == "High";
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve(name, wears || name == "Bare" ? typeof(SkinnedMeshRenderer) : typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0f, value = wears ? worn : plain }, new ObjectReferenceKeyframe { time = 1f, value = clipped } });
            }
            AssetDatabase.CreateAsset(clip, Folder + "/GradientSwap.anim");
            files.Add(clip);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/GradientSwap.controller");
            controller.AddMotion(clip);
            descriptor.customizeAnimationLayers = true;
            descriptor.baseAnimationLayers = new[] { new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer {
                type = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX, animatorController = controller } };
            descriptor.specialAnimationLayers = new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];

            var toggle = new GameObject("Setter");
            toggle.transform.SetParent(root.transform, false);
            toggle.AddComponent<ModularAvatarMenuInstaller>();
            toggle.AddComponent<ModularAvatarMenuItem>().Control = new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control {
                name = "Setter", type = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType.Toggle, value = 1f };
            toggle.AddComponent<ModularAvatarMaterialSetter>().Objects = new[] { "Low", "High" }.Select(name =>
                new MaterialSwitchObject { Object = new AvatarObjectReference(root.transform.Find(name).gameObject), Material = set, MaterialIndex = 0 }).ToList();
            string before = string.Join("\n", files.Select(f => EditorJsonUtility.ToJson(f)));

            nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(root);

            Require(string.Join("\n", files.Select(f => EditorJsonUtility.ToJson(f))) == before, "a file of the project was changed");
            var fx = (AnimatorController)descriptor.baseAnimationLayers.First(l => l.type == VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
            var seen = new Dictionary<string, HashSet<Material>>();
            foreach (AnimationClip c in fx.animationClips.Distinct())
                foreach (EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(c))
                    foreach (ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(c, b))
                    {
                        var m = k.value as Material;
                        if (m == null || !MacaronCore.UsesRimGradient(m)) continue;
                        if (!seen.ContainsKey(b.path)) seen[b.path] = new HashSet<Material>();
                        seen[b.path].Add(m);
                        Vector2 want = b.path == "Prop" ? new Vector2(0.2f / 1.5f, 0.4f) : new Vector2(1f / 1.5f, heights[b.path] / 1.5f);
                        Vector4 body = m.GetVector(MacaronCore.PropRimBody);
                        Require(Vector2.Distance(body, want) < 0.001f, b.path + ", " + m.name + ": height " + body.ToString("F4") + " instead of " + want.ToString("F4"));
                    }
            foreach (string name in new[] { "Low", "High" })
            {
                Require(seen.ContainsKey(name) && seen[name].Count == 3, name + ": " + (seen.ContainsKey(name) ? seen[name].Count : 0) + " gradient materials in the clips instead of 3");
                Require(seen[name].Contains(root.transform.Find(name).GetComponent<Renderer>().sharedMaterial), name + ": the clips do not switch back to the worn material");
            }
            Require(seen.ContainsKey("Bare") && seen.ContainsKey("Prop"), "no gradient material for the meshes that wear none");
            var tree = (BlendTree)fx.layers.First(l => l.name == "lilMCR Offset Rim Scale").stateMachine.defaultState.motion;
            foreach (ChildMotion child in tree.children)
            {
                string[] paths = AnimationUtility.GetCurveBindings((AnimationClip)child.motion).Select(x => x.path).OrderBy(x => x).ToArray();
                Require(paths.SequenceEqual(new[] { "Bare", "High", "Low" }), "scaled meshes: " + string.Join(" ", paths));
            }
        }
        finally { Object.DestroyImmediate(root); }
    }

    // What a client shows once the layers have settled, with the main switch on and the Local Only menu item off.
    static bool LightOn(GameObject avatar, AnimatorController fx, Light light, bool wearer)
    {
        string path = AnimationUtility.CalculateTransformPath(light.transform, avatar.transform);
        Func<AnimatorCondition, bool> met = c =>
        {
            float v = c.parameter == "Macaron/Active" || c.parameter == "IsLocal" && wearer ? 1f : 0f;
            switch (c.mode)
            {
                case AnimatorConditionMode.If: return v > 0.5f;
                case AnimatorConditionMode.IfNot: return v < 0.5f;
                case AnimatorConditionMode.Greater: return v > c.threshold;
                case AnimatorConditionMode.Less: return v < c.threshold;
                case AnimatorConditionMode.Equals: return v == c.threshold;
                default: return v != c.threshold;
            }
        };
        bool on = light.enabled;
        foreach (AnimatorControllerLayer layer in fx.layers)
        {
            AnimatorState state = layer.stateMachine != null ? layer.stateMachine.defaultState : null;
            for (int i = 0; state != null && i < 4; i++)
            {
                AnimatorStateTransition next = state.transitions.FirstOrDefault(t => t.destinationState != null && t.conditions.All(met));
                if (next == null) break;
                state = next.destinationState;
            }
            var clip = state != null ? state.motion as AnimationClip : null;
            if (clip == null) continue;
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                if (b.type == typeof(Light) && b.path == path) on = AnimationUtility.GetEditorCurve(clip, b).Evaluate(0f) > 0.5f;
        }
        return on;
    }

    // The light layers are made while every material is Local Only. A material the others can see later gets its light in the
    // build, only that light, and the file of the controller stays as it is.
    static void LocalOnlyLightsInTheBuild()
    {
        var root = new GameObject("LookLocalOnlyAvatar");
        GameObject built = null;
        try
        {
            var descriptor = root.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            root.AddComponent<Animator>();
            descriptor.customizeAnimationLayers = true;
            descriptor.baseAnimationLayers = new[] { new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer {
                type = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX, animatorController = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/LocalOnlyFx.controller") } };
            descriptor.specialAnimationLayers = new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];
            Func<string, string, Material> part = (name, shader) =>
            {
                Material m = Set(New(shader), MacaronLocalOnly.Prop, 1f);
                AssetDatabase.CreateAsset(m, Folder + "/LocalOnly" + name + ".mat");
                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.name = name;
                go.transform.SetParent(root.transform, false);
                go.GetComponent<Renderer>().sharedMaterial = m;
                return m;
            };
            Material body = part("Body", Main), face = part("Face", Pcss);

            MacaronDepthSource.Ensure(root);
            Transform at = MacaronContainer.EnsureRoot(root);
            foreach (string name in new[] { MacaronContainer.PcssLightName, "Heading", "Direction", "Key Light" })
            {
                var t = new GameObject(name).transform;
                t.SetParent(at, false);
                at = t;
            }
            at.gameObject.AddComponent<Light>();
            Require(MacaronLightAdjuster.Generate(root, Folder) == MacaronLightAdjuster.Result.Added, "no Light Adjuster");
            var controller = (AnimatorController)root.GetComponentInChildren<ModularAvatarMergeAnimator>(true).animator;
            string file = System.IO.File.ReadAllText(AssetDatabase.GetAssetPath(controller));

            foreach (var c in new[] { new { body = 1f, face = 1f, depth = false, pcss = false }, new { body = 0f, face = 1f, depth = true, pcss = false },
                new { body = 1f, face = 0f, depth = true, pcss = true } })
            {
                body.SetFloat(MacaronLocalOnly.Prop, c.body);
                face.SetFloat(MacaronLocalOnly.Prop, c.face);
                built = Object.Instantiate(root);
                nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(built);
                var fx = (AnimatorController)built.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>().baseAnimationLayers
                    .First(l => l.type == VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
                Light depth = MacaronContainer.FindDepthSource(built).GetComponentInChildren<Light>(true), pcss = MacaronContainer.FindPcssRig(built).GetComponentInChildren<Light>(true);
                string step = "Local Only on Body " + c.body + ", on Face " + c.face + ": ";
                Require(LightOn(built, fx, depth, true) && LightOn(built, fx, pcss, true), step + "a light is off for the wearer");
                Require(LightOn(built, fx, depth, false) == c.depth, step + "depth light for others " + !c.depth);
                Require(LightOn(built, fx, pcss, false) == c.pcss, step + "PCSS light for others " + !c.pcss);
                Object.DestroyImmediate(built);
            }
            AssetDatabase.SaveAssets();
            Require(System.IO.File.ReadAllText(AssetDatabase.GetAssetPath(controller)) == file, "the project's controller was changed");
        }
        finally
        {
            Object.DestroyImmediate(root);
            if (built != null) Object.DestroyImmediate(built);
        }
    }

    public static string RunAll()
    {
        var report = new StringBuilder();
        int failed = 0;
        AssetDatabase.DeleteAsset(Folder);
        AssetDatabase.CreateFolder("Assets", Folder.Substring("Assets/".Length));
        try
        {
            foreach (Action check in new Action[] { OffByDefault, KeywordsFollowSwitches, UnsupportedFamilies, SizeAndDensity, LooksHaveTheirOwnBuffers, HiddenPartsInOwnPasses, MultiPcssFollowsMainColorCorrection, OpaqueShadowPassHasNoPosition,
                ShadowPassesKnowTheFog, BlackLightLeavesOutFur,
                PatternTexture, PcssRemovedAndAddedAgain, PcssMaterialsOfTheMenu, PcssCoverageOfCopy, PcssCoverageFollowsLight, PcssReachOfScaledAvatars, PcssScaleBuild,
                BuildClone, WorldLockOnlyWhereAnimated, NoWideBandOnlyAtZero, ScanClearsWrongOcclusionKeywords, AnimatedSwitches, BuildCopiesKeepAnimatedLooks, SwitchedMaterialsKeepLooks, ResetAndCopy, TiersKeepLooks, TableAndTexts, BatchWindow, RimFollowsLightMenu, RimGradientBuild, RimGradientSwaps, LocalOnlyLightsInTheBuild })
            {
                try { check(); report.AppendLine("PASS " + check.Method.Name); }
                catch (Exception e)
                {
                    failed++;
                    report.AppendLine("FAIL " + check.Method.Name + ": " + (e.InnerException ?? e));
                }
            }
        }
        finally { AssetDatabase.DeleteAsset(Folder); }
        report.AppendLine("LOOK RESULT failed=" + failed);
        return report.ToString();
    }

    public static void Run()
    {
        string report = RunAll();
        Debug.Log(report);
        EditorApplication.Exit(report.Contains("failed=0") ? 0 : 1);
    }
}
