// Copy into Assets/Editor of a disposable Unity project with LilMCR, VRCSDK, NDMF and MA.
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod ParamCompressorChecks.Run -logFile <path>
// In an open editor call ParamCompressorChecks.RunOpenScene() instead: it returns the report and changes neither the scene nor the project.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

public static class ParamCompressorChecks
{
    const string Folder = "Assets/lilMCRParamCheck";
    static GameObject root;
    static MacaronParamCompressor compressor;

    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static int Estimated() => MacaronParamEstimate.Cached(root, compressor, false).Before;
    static int Built() => root.GetComponent<VRCAvatarDescriptor>().expressionParameters.CalcTotalCost();

    static void Setup(bool ownAssets)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        NewAvatar(ownAssets);
    }

    static void NewAvatar(bool ownAssets)
    {
        MacaronCore.EnsureFolder(Folder);
        root = new GameObject("ParamCheck");
        root.AddComponent<Animator>();
        var descriptor = root.AddComponent<VRCAvatarDescriptor>();
        descriptor.customExpressions = true;
        descriptor.customizeAnimationLayers = true;
        VRCAvatarDescriptor.CustomAnimLayer Layer(VRCAvatarDescriptor.AnimLayerType type) => new VRCAvatarDescriptor.CustomAnimLayer { type = type, isDefault = true };
        descriptor.baseAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Base, VRCAvatarDescriptor.AnimLayerType.Additive, VRCAvatarDescriptor.AnimLayerType.Gesture,
            VRCAvatarDescriptor.AnimLayerType.Action, VRCAvatarDescriptor.AnimLayerType.FX }.Select(Layer).ToArray();
        descriptor.specialAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Sitting, VRCAvatarDescriptor.AnimLayerType.TPose, VRCAvatarDescriptor.AnimLayerType.IKPose }.Select(Layer).ToArray();
        if (ownAssets)
        {
            var own = ScriptableObject.CreateInstance<VRCExpressionParameters>();
            own.parameters = new VRCExpressionParameters.Parameter[0];
            AssetDatabase.CreateAsset(own, Folder + "/Parameters.asset");
            descriptor.expressionParameters = own;
            var menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            AssetDatabase.CreateAsset(menu, Folder + "/Menu.asset");
            descriptor.expressionsMenu = menu;
        }
        compressor = MacaronParamCompressorSetup.Add(root).GetComponent<MacaronParamCompressor>();
    }

    static void AddBools(string name, int count)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.AddComponent<ModularAvatarParameters>().parameters = Enumerable.Range(0, count)
            .Select(i => new ParameterConfig { nameOrPrefix = name + i, syncType = ParameterSyncType.Bool }).ToList();
    }

    static void InspectorSeesNewParameters()
    {
        Setup(true); AddBools("A", 10);
        var first = Editor.CreateEditor(compressor);
        Require(Estimated() == 10, "first estimate " + Estimated());
        Object.DestroyImmediate(first);
        AddBools("B", 20);
        var again = Editor.CreateEditor(compressor);
        Require(Estimated() == 30, "selecting the compressor again shows an old estimate " + Estimated());
        Object.DestroyImmediate(again);
    }

    static void NoticeSeesNewParameters()
    {
        Setup(true); AddBools("A", 10);
        Require(Estimated() == 10, "first estimate " + Estimated());
        AddBools("B", 290);
        MacaronParamNotice.ResetEstimate();
        Require(Estimated() == 300, "the upload notice shows an old estimate " + Estimated());
    }

    static void NoParametersAsset()
    {
        Setup(false); AddBools("A", 10);
        int estimated = Estimated();
        AvatarProcessor.ProcessAvatar(root);
        Require(estimated > 10 && Built() == estimated, $"estimate {estimated}, build {Built()}");
    }

    static void EstimateMatchesBuild()
    {
        Setup(true); AddBools("A", 300);
        var merge = new GameObject("Merge").AddComponent<ModularAvatarMergeAnimator>();
        merge.transform.SetParent(root.transform, false);
        merge.animator = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/FX.controller");
        merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
        var estimate = MacaronParamEstimate.Cached(root, compressor, true);
        Require(estimate.Before == 300 && estimate.Compresses && estimate.After <= 256, $"estimate {estimate.Before} -> {estimate.After}");
        AvatarProcessor.ProcessAvatar(root);
        Require(Built() == estimate.After, $"estimate {estimate.After}, build {Built()}");
    }

    //------------------------------------------------------------------------------------------
    // These also run in an open project.

    static GameObject Child(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        return go;
    }

    static void AddParameter(string name, ParameterSyncType type) =>
        Child("Parameter " + name).AddComponent<ModularAvatarParameters>().parameters = new List<ParameterConfig> { new ParameterConfig { nameOrPrefix = name, syncType = type } };

    static VRCExpressionsMenu.Control Radial(string parameter) => new VRCExpressionsMenu.Control
    {
        name = parameter, type = VRCExpressionsMenu.Control.ControlType.RadialPuppet,
        subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = parameter } }
    };

    // The build ignores a compressor that is switched off: the tools must not call it installed, and Add switches it on again.
    static void SwitchedOffCompressor()
    {
        NewAvatar(true);
        GameObject go = compressor.gameObject;
        Transform container = go.transform.parent;
        Require(MacaronParamCompressorSetup.Has(root), "new compressor not found");
        root.SetActive(false);
        Require(MacaronParamCompressorSetup.Has(root), "an avatar that is hidden in the scene counts as not set up");
        root.SetActive(true);
        foreach (string off in new[] { "object", "container", "component" })
        {
            if (off == "object") go.SetActive(false); else if (off == "container") container.gameObject.SetActive(false); else compressor.enabled = false;
            Require(!MacaronParamCompressorSetup.Has(root), "counts as working with the " + off + " switched off");
            Require(MacaronParamCompressorSetup.Add(root) == go && go.activeInHierarchy && compressor.enabled && MacaronParamCompressorSetup.Has(root), "Add with the " + off + " switched off");
        }
        // Inside an outfit that is switched off: the outfit stays off, a new compressor is made.
        GameObject outfit = Child("Outfit");
        go.transform.SetParent(outfit.transform, false);
        outfit.SetActive(false);
        GameObject added = MacaronParamCompressorSetup.Add(root);
        Require(added != go && !outfit.activeSelf && MacaronParamCompressorSetup.Has(root), "compressor in a hidden outfit");
    }

    // An avatar that is hidden in the scene costs the same as a visible one; a control that is switched off inside it costs nothing.
    static void EstimateOfHiddenAvatar()
    {
        NewAvatar(true); AddBools("A", 300);
        var scene = new GameObject("ParamCheckParent");
        try
        {
            var radial = Child("Radial").AddComponent<lilMCR.MenuStudio.MacaronMenuRadial>();
            radial.parameter = "Radial";
            radial.drives.Add(new lilMCR.MenuStudio.MSDrive());
            var cycle = Child("Cycle").AddComponent<lilMCR.MenuStudio.MacaronMenuCycle>();
            cycle.parameter = "Cycle";
            cycle.stateNames = new List<string> { "a", "b", "c" };
            MacaronParamEstimate.Result Read() => MacaronParamEstimate.Estimate(root, compressor);
            MacaronParamEstimate.Result shown = Read();
            Require(shown.Before == 316, "visible avatar: " + shown.Before);
            void Same(string when)
            {
                MacaronParamEstimate.Result r = Read();
                Require(r.Before == shown.Before && r.AfterNative == shown.AfterNative && r.OptimizedInts == shown.OptimizedInts && r.After == shown.After,
                    $"{when}: {r.Before} / {r.AfterNative} / {r.After} instead of {shown.Before} / {shown.AfterNative} / {shown.After}");
            }
            root.SetActive(false);
            Same("hidden avatar");
            root.SetActive(true);
            root.transform.SetParent(scene.transform, false);
            scene.SetActive(false);
            Same("avatar in a hidden group");
            radial.gameObject.SetActive(false);
            Require(Read().Before == shown.Before - 8, "a radial that is switched off still counts: " + Read().Before);
        }
        finally { root.transform.SetParent(null, false); Object.DestroyImmediate(scene); }
    }

    // The estimate reads the menu asset of an MA Menu Item, and MA Merge Motion, like the build that comes after Modular Avatar.
    static void EstimateReadsMenuAssetAndMergeMotion()
    {
        NewAvatar(true); AddBools("A", 300); AddParameter("Outfit", ParameterSyncType.Int); AddParameter("Dial", ParameterSyncType.Float);
        var menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        for (int i = 0; i < 4; i++)
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Outfit " + i, type = VRCExpressionsMenu.Control.ControlType.Toggle, value = i, parameter = new VRCExpressionsMenu.Control.Parameter { name = "Outfit" } });
        menu.controls.Add(Radial("Dial"));
        AssetDatabase.CreateAsset(menu, Folder + "/Sub.asset");
        var item = Child("Item").AddComponent<ModularAvatarMenuItem>();
        item.Control = new VRCExpressionsMenu.Control { name = "Item", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = menu };
        MacaronParamEstimate.Result Read() => MacaronParamEstimate.Estimate(root, compressor);

        item.MenuSource = SubmenuSource.Children;
        MacaronParamEstimate.Result r = Read();
        Require(r.OptimizedInts == 0 && r.OptimizedFloats == 0, $"unused menu asset: {r.OptimizedInts} Int, {r.OptimizedFloats} Float");
        item.MenuSource = SubmenuSource.MenuAsset;
        r = Read();
        Require(r.OptimizedInts == 1 && r.OptimizedFloats == 1, $"menu asset: {r.OptimizedInts} Int, {r.OptimizedFloats} Float");

        var tree = new BlendTree { name = "Dense", blendType = BlendTreeType.Simple1D, blendParameter = "Dial", useAutomaticThresholds = false };
        AssetDatabase.CreateAsset(tree, Folder + "/Dense.asset");
        tree.children = Enumerable.Range(0, 5).Select(i => new ChildMotion { threshold = i * 0.005f, timeScale = 1f }).ToArray();
        Child("Motion").AddComponent<ModularAvatarMergeBlendTree>().Motion = tree;
        r = Read();
        Require(r.OptimizedInts == 1 && r.OptimizedFloats == 0, "dense thresholds in a Merge Motion are not seen");
    }

    // A radial that steps through materials keeps its precision like one that steps through objects, also below a BlendTree.
    static void SteppedMaterialRadial()
    {
        NewAvatar(true); AddBools("A", 300); AddParameter("Dial", ParameterSyncType.Float);
        Child("Item").AddComponent<ModularAvatarMenuItem>().Control = Radial("Dial");
        AnimationClip Clip(string name, bool swap)
        {
            var clip = new AnimationClip { name = name };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(MeshRenderer), "material._Cutoff"), AnimationCurve.Linear(0f, 0f, 1f, 1f));
            var materials = new Object[2];
            for (int i = 0; i < 2; i++)
            {
                materials[i] = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(materials[i], Folder + "/" + name + i + ".mat");
            }
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                Enumerable.Range(0, 20).Select(i => new ObjectReferenceKeyframe { time = i / 20f, value = materials[swap ? i % 2 : 0] }).ToArray());
            AssetDatabase.CreateAsset(clip, Folder + "/" + name + ".anim");
            return clip;
        }
        AnimationClip still = Clip("Still", false), stepped = Clip("Stepped", true);
        var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Radial.controller");
        controller.AddParameter("Dial", AnimatorControllerParameterType.Float);
        controller.AddParameter("Blend", AnimatorControllerParameterType.Float);
        AnimatorState state = controller.layers[0].stateMachine.AddState("Dial");
        state.timeParameterActive = true;
        state.timeParameter = "Dial";
        var tree = new BlendTree { name = "Tree", blendParameter = "Blend" };
        AssetDatabase.AddObjectToAsset(tree, controller);
        tree.AddChild(still);
        tree.AddChild(stepped);
        var merge = Child("Merge").AddComponent<ModularAvatarMergeAnimator>();
        merge.animator = controller;
        merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
        foreach (Motion motion in new Motion[] { still, stepped, tree })
        {
            state.motion = motion;
            int floats = MacaronParamEstimate.Estimate(root, compressor).OptimizedFloats;
            Require(floats == (motion == still ? 1 : 0), motion.name + ": " + floats + " Float reduced");
        }
    }

    // Complete build. An MA Material Setter that is always on is applied without a clip, and VRCFury swaps materials after NDMF:
    // both must get the build copy with the synced keywords, not the material of the project.
    static void SwitchedMaterialsAreSynced()
    {
        NewAvatar(true);
        Material New(string name, Color color)
        {
            var m = new Material(Shader.Find("Macaron/lilToon")) { color = color };
            foreach (string p in new[] { "_MCR_OccEnable", "_MCR_ShadowEnable", "_MCR_DepthRimEnable" }) m.SetFloat(p, 0f);
            m.DisableKeyword("_MCR_NO_DEPTH_FX");
            AssetDatabase.CreateAsset(m, Folder + "/" + name + ".mat");
            Require(MacaronCore.NeedsBuildMaterialSync(m, false, false), "the test material needs no sync");
            return m;
        }
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Quad);
        body.name = "Body";
        body.transform.SetParent(root.transform, false);
        body.GetComponent<Renderer>().sharedMaterial = New("Worn", Color.white);
        Material set = New("Set", Color.red), fury = New("Fury", Color.blue);
        Child("Setter").AddComponent<ModularAvatarMaterialSetter>().Objects = new List<MaterialSwitchObject> {
            new MaterialSwitchObject { Object = new AvatarObjectReference(body), Material = set, MaterialIndex = 0 } };

        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type Vf(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VF.Model." + name)).FirstOrDefault(t => t != null);
        void Set(object target, string field, object value) => target.GetType().GetField(field, Instance).SetValue(target, value);
        object reference = null;
        if (Vf("VRCFury") == null) Debug.Log("PARAM SKIP VRCFury is not installed");
        else
        {
            reference = System.Activator.CreateInstance(Vf("GuidMaterial"), true);
            Set(reference, "objRef", fury);
            object action = System.Activator.CreateInstance(Vf("StateAction.MaterialAction"), true);
            Set(action, "renderer", body.GetComponent<Renderer>());
            Set(action, "mat", reference);
            object toggle = System.Activator.CreateInstance(Vf("Feature.Toggle"), true);
            object state = toggle.GetType().GetField("state", Instance).GetValue(toggle);
            ((IList)state.GetType().GetField("actions", Instance).GetValue(state)).Add(action);
            Set(Child("Fury").AddComponent(Vf("VRCFury")), "content", toggle);
        }

        AvatarProcessor.ProcessAvatar(root);

        void Synced(Material m, Material source, string what) => Require(m != null && m != source && m.IsKeywordEnabled("_MCR_NO_DEPTH_FX"), what + " ends with " + m);
        Material worn = body.GetComponent<Renderer>().sharedMaterial;
        Require(worn != null && worn.color == Color.red, "the setter was not applied: " + worn);
        Synced(worn, set, "MA Material Setter");
        Require(!set.IsKeywordEnabled("_MCR_NO_DEPTH_FX") && !fury.IsKeywordEnabled("_MCR_NO_DEPTH_FX"), "a project material was changed");
        if (reference == null) return;
        // Written through the serialized data, so the managed objects of the component are new ones.
        using (var so = new SerializedObject(root.transform.Find("Fury").GetComponent(Vf("VRCFury"))))
        {
            Material found = null;
            SerializedProperty p = so.GetIterator();
            while (p.Next(true)) if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue is Material m) found = m;
            Synced(found, fury, "VRCFury Material Swap");
        }
    }

    static readonly string[] FeatureTextures = { "_MCR_SkinTex", "_MCR_SkinMask", "_MCR_OccMask", "_MCR_ShadowMask" };
    static int Held(Material m) => FeatureTextures.Count(p => m.GetTexture(p) != null);

    // A material with every feature texture assigned and in sync, so that nothing but the textures asks for a build copy.
    static Material Textured(string name, Texture texture, params string[] on)
    {
        var m = new Material(Shader.Find("Macaron/lilToon"));
        foreach (string p in new[] { "_MCR_SkinEnable", "_MCR_OccEnable", "_MCR_ShadowEnable", "_MCR_DepthRimEnable" }) m.SetFloat(p, on.Contains(p) ? 1f : 0f);
        foreach (string p in FeatureTextures) m.SetTexture(p, texture);
        MacaronCore.SyncShaderKeywordsForBuild(m, false, false);
        MacaronCore.SyncCapturePass(m);
        Require(Held(m) == 4 && m.IsKeywordEnabled("_MCR_MASKS_ON"), "the keyword sync empties the slots too early");
        AssetDatabase.CreateAsset(m, Folder + "/" + name + ".mat");
        return m;
    }

    static Renderer Quad(string name, Material material)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        quad.transform.SetParent(root.transform, false);
        quad.GetComponent<Renderer>().sharedMaterial = material;
        return quad.GetComponent<Renderer>();
    }

    static Texture NewTexture()
    {
        var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "Mask" };
        AssetDatabase.CreateAsset(texture, Folder + "/Mask.asset");
        return texture;
    }

    // Complete build: textures of features that are off stay out of the avatar, those that an animation can switch on stay in.
    static void UnusedTexturesStayOut() => UnusedTexturesStayOut(null);

    // Avatar Optimizer copies every material of the avatar again.
    static void UnusedTexturesStayOutWithOptimizer()
    {
        Type optimizer = TypeCache.GetTypesDerivedFrom<Component>().FirstOrDefault(t => t.FullName == "Anatawa12.AvatarOptimizer.TraceAndOptimize");
        if (optimizer != null) UnusedTexturesStayOut(optimizer);
    }

    static void UnusedTexturesStayOut(Type optimizer)
    {
        NewAvatar(true);
        if (optimizer != null) root.AddComponent(optimizer);
        Texture texture = NewTexture();
        var plain = new Material(Shader.Find("Standard"));
        AssetDatabase.CreateAsset(plain, Folder + "/Plain.mat");
        Material off = Textured("Off", texture), used = Textured("Used", texture, "_MCR_SkinEnable", "_MCR_ShadowEnable"), animated = Textured("Animated", texture),
            swapped = Textured("Swapped", texture), set = Textured("Set", texture);
        Renderer offQuad = Quad("OffQuad", off), usedQuad = Quad("UsedQuad", used), animatedQuad = Quad("AnimatedQuad", animated), setQuad = Quad("SetQuad", plain);
        Quad("SwapQuad", plain);
        Child("Setter").AddComponent<ModularAvatarMaterialSetter>().Objects = new List<MaterialSwitchObject> {
            new MaterialSwitchObject { Object = new AvatarObjectReference(setQuad.gameObject), Material = set, MaterialIndex = 0 } };

        var clip = new AnimationClip { name = "Switches" };
        foreach (string p in new[] { "_MCR_SkinEnable", "_MCR_OccEnable" })
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("AnimatedQuad", typeof(MeshRenderer), "material." + p), AnimationCurve.Constant(0f, 1f, 1f));
        AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("SwapQuad", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
            new[] { new ObjectReferenceKeyframe { value = swapped } });
        AssetDatabase.CreateAsset(clip, Folder + "/Switches.anim");
        var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Switches.controller");
        controller.layers[0].stateMachine.AddState("Switches").motion = clip;
        var merge = Child("Merge").AddComponent<ModularAvatarMergeAnimator>();
        merge.animator = controller;
        merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
        merge.pathMode = MergeAnimatorPathMode.Absolute;

        AvatarProcessor.ProcessAvatar(root);

        void Empty(Material m, Material source, string what)
        {
            Require(m != null && m != source && m.shader == source.shader, what + " ends with " + m);
            Require(Held(m) == 0, what + " keeps " + Held(m) + " textures");
            Require(!m.IsKeywordEnabled("_MCR_MASKS_ON"), what + " still samples masks");
        }
        Empty(offQuad.sharedMaterial, off, "the worn material");
        Empty(setQuad.sharedMaterial, set, "MA Material Setter");
        Material inClip = MacaronCore.CollectAvatarScopedAnimationClips(root).SelectMany(c => AnimationUtility.GetObjectReferenceCurveBindings(c.Clip)
            .SelectMany(b => AnimationUtility.GetObjectReferenceCurve(c.Clip, b))).Select(k => k.value as Material).FirstOrDefault(m => m != null && MacaronCore.IsMacaronMaterial(m));
        Empty(inClip, swapped, "the clip");
        Require(Held(usedQuad.sharedMaterial) == 4, "a feature that is on lost a texture");
        Require(Held(animatedQuad.sharedMaterial) == 4, "an animated feature lost a texture");
        foreach (Material m in new[] { off, used, animated, swapped, set }) Require(Held(m) == 4, "a project material was changed: " + m.name);
    }

    // Only the passes: a feature that a later pass turns back on in a copy keeps its textures, and so does a material of the scene.
    static void LateSwitchKeepsTextures()
    {
        NewAvatar(true);
        Texture texture = NewTexture();
        Renderer late = Quad("Late", Textured("Late", texture)), off = Quad("Off", Textured("Off", texture)), scene = Quad("Scene", null);
        var inScene = new Material(Textured("Scene", texture));
        scene.sharedMaterial = inScene;
        Material first = null;
        try
        {
            var ctx = new BuildContext(root, null);
            MacaronParamCompressorPass.SyncAnimatedDepthKeywords(ctx);
            first = late.sharedMaterial;
            Require(Held(first) == 4 && !AssetDatabase.Contains(first), "the textures left before the last pass");
            var copy = new Material(first);
            MacaronBuildMaterialMap.RecordClone(root, first, copy);
            MacaronCore.SyncShaderKeywordsForBuild(copy, true, false, false, true);
            late.sharedMaterial = copy;
            MacaronParamCompressorPass.ClearUnusedTextures(ctx);
            Require(Held(off.sharedMaterial) == 0, "unused textures stay");
            Require(Held(copy) == 4, "a feature switched on by a later pass lost a texture");
            Require(scene.sharedMaterial == inScene && Held(inScene) == 4, "a material of the scene was changed");
        }
        finally
        {
            MacaronBuildMaterialMap.Clear(root);
            foreach (Material m in new[] { first, late.sharedMaterial, off.sharedMaterial, inScene })
                if (m != null && !AssetDatabase.Contains(m)) Object.DestroyImmediate(m);
        }
    }

    static readonly Action[] OpenSceneChecks = { SwitchedOffCompressor, EstimateOfHiddenAvatar, EstimateReadsMenuAssetAndMergeMotion, SteppedMaterialRadial, SwitchedMaterialsAreSynced,
        UnusedTexturesStayOut, UnusedTexturesStayOutWithOptimizer, LateSwitchKeepsTextures };

    public static string RunOpenScene()
    {
        var log = new StringBuilder();
        int failed = 0;
        foreach (Action check in OpenSceneChecks)
        {
            root = null;
            AssetDatabase.DeleteAsset(Folder);
            try { check(); log.AppendLine("PARAM PASS " + check.Method.Name); }
            catch (Exception e) { failed++; log.AppendLine("PARAM FAIL " + check.Method.Name + " " + e.GetBaseException()); }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(Folder);
                AvatarProcessor.CleanTemporaryAssets();
                MacaronParamNotice.ResetEstimate();
            }
        }
        return log.Append("PARAM RESULT failed=" + failed).ToString();
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { InspectorSeesNewParameters, NoticeSeesNewParameters, NoParametersAsset, EstimateMatchesBuild,
            () => { string report = RunOpenScene(); if (!report.EndsWith("failed=0")) throw new Exception(report); } })
        {
            try { test(); Debug.Log("PARAM PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("PARAM FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log($"PARAM RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
