// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules and lilToon.
// Unity -batchmode -projectPath <copy> -executeMethod LookChecks.Run -logFile <log>   (with a D3D11 device, no -nographics)
// In an open editor call LookChecks.RunAll() instead: it returns the report and does not close Unity.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using liltoon_MCR.ColorChanger;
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

    // Only the part of the sync that belongs to the looks: Lite and Fur do not declare the occlusion method keywords, so
    // the complete sync has always reported a change for them.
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
        Require(On(p) == "", "PCSS halftone without halftone: " + On(p));
        Set(p, MacaronCore.PropHalftone, 1f);
        Require(p.IsKeywordEnabled(MacaronCore.KeywordPcssHalftone), "PCSS halftone");
        Set(p, MacaronCore.PropPattern, 1f);
        Set(p, MacaronCore.PropTransmission, 1f);
        Require(p.IsKeywordEnabled(MacaronCore.KeywordPattern) && p.IsKeywordEnabled(MacaronCore.KeywordTransmission), "PCSS looks: " + On(p));
        Require(p.GetFloat("_lilMCRPCSS_DstBlend") == 5f, "transmission blend");

        // PCF: not computed, values kept.
        Set(p, MacaronCore.PropPcssMode, 1f);
        Require(!p.IsKeywordEnabled(MacaronCore.KeywordPattern) && !p.IsKeywordEnabled(MacaronCore.KeywordTransmission), "PCF keeps " + On(p));
        Require(p.IsKeywordEnabled(MacaronCore.KeywordPcssHalftone), "halftone works with PCF");
        Require(p.GetFloat("_lilMCRPCSS_DstBlend") == 0f && p.GetFloat(MacaronCore.PropPattern) == 1f, "PCF values");
        Require(MacaronCore.IsLockedByPcf(p, "_lilMCRPCSS_PatternSize") && !MacaronCore.IsLockedByPcf(p, MacaronCore.PropPcssHalftone), "PCF lock");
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
        foreach (string prop in new[] { "_MCR_HalftoneSize", "_MCR_HalftoneDensity", "_MCR_DropletSize", "_MCR_DropletBeads", "_MCR_DropletFlow",
            "_lilMCRPCSS_PatternSize", "_lilMCRPCSS_PatternDensity" })
        {
            Require(rows.Any(r => r.Name == prop && r.Kind == MacaronPropKind.Slider && !string.IsNullOrEmpty(r.Label)), prop + " has no row");
            Vector2 range = m.shader.GetPropertyRangeLimits(m.shader.FindPropertyIndex(prop));
            Require(range.x < m.GetFloat(prop) && range.y > m.GetFloat(prop), prop + " cannot go both ways");
            foreach (float value in new[] { range.x, range.y }) Require(On(Set(m, prop, value)) == before, prop + " changed the variant");
        }
        foreach (string prop in new[] { "_MCR_HalftoneDensity", "_lilMCRPCSS_PatternDensity" }) Require(New(Pcss).GetFloat(prop) == 1f, prop + " does not start at 1");

        // The density of a bundled pattern is stored in more than one channel.
        for (int kind = 0; kind < MacaronCore.PatternKindOwn; kind++)
        {
            Set(m, MacaronCore.PropPatternKind, kind);
            var t = (Texture2D)m.GetTexture(MacaronCore.PropPatternTex);
            Require(!UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsSRGBFormat(t.graphicsFormat)
                && UnityEngine.Experimental.Rendering.GraphicsFormatUtility.GetComponentCount(t.graphicsFormat) >= 3, t.name + ": " + t.graphicsFormat);
        }
        Set(m, MacaronCore.PropPcssMode, 1f);
        Require(MacaronCore.IsLockedByPcf(m, "_lilMCRPCSS_PatternDensity"), "PCF lock of the density");
    }

    // Unity takes constant buffers with the same name and size for one buffer. The look keywords exist in the fragment stage
    // only, so their variables must not change the size of $Globals, or it can become as large as the vertex stage's one.
    static void LooksHaveTheirOwnBuffers()
    {
        var forward = new[] { "_MCR_HALFTONE_ON", "_MCR_DROPLET_ON", "_MCR_OFFSET_RIM_ON" };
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

    public static string RunAll()
    {
        var report = new StringBuilder();
        int failed = 0;
        AssetDatabase.DeleteAsset(Folder);
        AssetDatabase.CreateFolder("Assets", Folder.Substring("Assets/".Length));
        try
        {
            foreach (Action check in new Action[] { OffByDefault, KeywordsFollowSwitches, UnsupportedFamilies, SizeAndDensity, LooksHaveTheirOwnBuffers, PatternTexture, PcssRemovedAndAddedAgain,
                BuildClone, AnimatedSwitches, BuildCopiesKeepAnimatedLooks, ResetAndCopy, TiersKeepLooks, TableAndTexts, BatchWindow })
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
