// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod CoreChecks.Run -logFile <log>
// In an open editor call CoreChecks.RunAll(): it runs the checks that leave the open scene alone and returns the report.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

public static class CoreChecks
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRCoreCheck";

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static Material LilMaterial(string name)
    {
        var m = new Material(Shader.Find("lilToon")) { name = name };
        AssetDatabase.CreateAsset(m, Folder + "/" + name + ".mat");
        return m;
    }

    // Convert replaces the renderer's material: the MA colour toggles have to follow, and Restore has to put them back.
    static void CheckMaterialSwitches()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        var avatar = new GameObject("MaterialSwitchCheck");
        var window = ScriptableObject.CreateInstance<MacaronConverter>();
        try
        {
            avatar.AddComponent<VRCAvatarDescriptor>();
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(avatar.transform, false);
            Material red = LilMaterial("Red"), blue = LilMaterial("Blue"), green = LilMaterial("Green"), unused = LilMaterial("Unused");
            var renderer = body.GetComponent<Renderer>();
            renderer.sharedMaterial = red;

            var menu = new GameObject("Menu");
            menu.transform.SetParent(avatar.transform, false);
            var swap = menu.AddComponent<ModularAvatarMaterialSwap>();
            swap.Swaps = new List<MatSwap> { new MatSwap { From = red, To = blue }, new MatSwap { From = unused, To = unused } };
            var setter = menu.AddComponent<ModularAvatarMaterialSetter>();
            setter.Objects = new List<MaterialSwitchObject> { new MaterialSwitchObject { Object = new AvatarObjectReference(body), Material = green, MaterialIndex = 0 } };
            Undo.IncrementCurrentGroup();

            MacaronConverter.ConvertAvatarForPcssOnly(avatar);
            Material converted = renderer.sharedMaterial;
            Require(converted != red && MacaronCore.IsMacaronMaterial(converted), "renderer was not converted");
            Require(swap.Swaps[0].From == converted, "Material Swap no longer matches the renderer");
            Require(swap.Swaps[0].To != blue && MacaronCore.IsMacaronMaterial(swap.Swaps[0].To), "Material Swap target was not converted");
            Require(swap.Swaps[1].From == unused && swap.Swaps[1].To == unused, "a swap without a renderer was changed");
            Require(setter.Objects[0].Material != green && MacaronCore.IsMacaronMaterial(setter.Objects[0].Material), "Material Setter was not converted");

            typeof(MacaronConverter).GetField("avatar", Instance).SetValue(window, avatar);
            typeof(MacaronConverter).GetMethod("Restore", Instance).Invoke(window, null);
            Require(renderer.sharedMaterial == red, "renderer was not restored");
            Require(swap.Swaps[0].From == red && swap.Swaps[0].To == blue, "Material Swap was not restored");
            Require(setter.Objects[0].Material == green, "Material Setter was not restored");

            Undo.PerformUndo();
            Require(renderer.sharedMaterial == converted && swap.Swaps[0].From == converted, "undo of Restore");
            Undo.PerformRedo();
            Require(renderer.sharedMaterial == red && swap.Swaps[0].From == red, "redo of Restore");
        }
        finally
        {
            Object.DestroyImmediate(window);
            Object.DestroyImmediate(avatar);
            AssetDatabase.DeleteAsset(MacaronCore.ConvertedMaterialsDir + "/MaterialSwitchCheck");
            AssetDatabase.DeleteAsset(Folder);
        }
    }

    // World Shadow skips pixels with stencil bit 128: the materials an MA toggle switches to need it as well.
    static void CheckWorldShadowSwitches()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        var avatar = new GameObject("WorldShadowSwitchCheck");
        GameObject other = null;
        try
        {
            avatar.AddComponent<VRCAvatarDescriptor>();
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.transform.SetParent(avatar.transform, false);
            Material red = LilMaterial("Red"), blue = LilMaterial("Blue"), green = LilMaterial("Green");
            body.GetComponent<Renderer>().sharedMaterial = red;
            var swap = body.AddComponent<ModularAvatarMaterialSwap>();
            swap.Swaps = new List<MatSwap> { new MatSwap { From = red, To = blue } };
            var setter = body.AddComponent<ModularAvatarMaterialSetter>();
            setter.Objects = new List<MaterialSwitchObject> { new MaterialSwitchObject { Object = new AvatarObjectReference(body), Material = green, MaterialIndex = 0 } };

            bool Marked(Material m) => ((int)m.GetFloat("_StencilRef") & 128) != 0;
            MacaronWorldShadowReceivers.Apply(avatar, MacaronWorldShadowReceivers.MaterialFolder(Folder));
            Material worn = body.GetComponent<Renderer>().sharedMaterial, to = swap.Swaps[0].To, set = setter.Objects[0].Material;
            Require(Marked(worn) && swap.Swaps[0].From == worn, "renderer or Swap source");
            Require(to != blue && Marked(to), "Material Swap target still receives the shadow");
            Require(set != green && Marked(set), "Material Setter target still receives the shadow");
            Require(!Marked(red) && !Marked(blue) && !Marked(green), "an original material was changed");

            MacaronWorldShadowReceivers.Apply(avatar, MacaronWorldShadowReceivers.MaterialFolder(Folder));
            Require(swap.Swaps[0].To == to && setter.Objects[0].Material == set, "a second run made new copies");

            // A copy that only the toggle of another avatar in the scene uses belongs to both.
            other = Object.Instantiate(avatar);
            string path = AssetDatabase.GetAssetPath(to);
            Require(MacaronCore.FindExternallyReferencedAssets(avatar, new[] { path }).Contains(path), "the other avatar's toggle was not seen");
        }
        finally
        {
            Object.DestroyImmediate(avatar);
            if (other) Object.DestroyImmediate(other);
            AssetDatabase.DeleteAsset(Folder);
        }
    }

    static void InOpenScene(string name, Action<GameObject> check)
    {
        MacaronCore.EnsureFolder(Folder);
        var avatar = new GameObject(name);
        try
        {
            avatar.AddComponent<VRCAvatarDescriptor>();
            check(avatar);
        }
        finally
        {
            Object.DestroyImmediate(avatar);
            AssetDatabase.DeleteAsset(Folder);
            MacaronCore.InvalidateOwnershipCache();
        }
    }

    static Transform Child(Transform parent, string name)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        return t;
    }

    static Material Part(Transform parent, string name, Material material)
    {
        Child(parent, name).gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
        return material;
    }

    static Material MacaronMaterial(string name)
    {
        var m = new Material(MacaronCore.MainShader) { name = name };
        AssetDatabase.CreateAsset(m, Folder + "/" + name + ".mat");
        return m;
    }

    static AnimationClip SwitchClip(string path, string property)
    {
        var clip = new AnimationClip { name = property };
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(MeshRenderer), "material." + property), AnimationCurve.Linear(0f, 0f, 1f, 1f));
        return clip;
    }

    static AnimationClip SwapClip(string path, Material material)
    {
        var clip = new AnimationClip { name = "Swap " + material.name };
        AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve(path, typeof(MeshRenderer), "m_Materials.Array.data[0]"),
            new[] { new ObjectReferenceKeyframe { time = 0f, value = material } });
        return clip;
    }

    static AnimatorController Controller(string name, Motion motion)
    {
        var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/" + name + ".controller");
        if (!AssetDatabase.Contains(motion)) AssetDatabase.AddObjectToAsset(motion, controller);
        controller.AddMotion(motion);
        return controller;
    }

    // MA Merge Motion (Blend Tree) keeps its clips on the component until Modular Avatar runs, after the material sync.
    static void CheckMergeMotion() => InOpenScene("MergeMotionCheck", avatar =>
    {
        Transform outfit = Child(avatar.transform, "Outfit"), menu = Child(avatar.transform, "Menu");
        Material coat = Part(outfit, "Coat", MacaronMaterial("Coat")), other = Part(avatar.transform, "Coat", MacaronMaterial("Other"));
        var tree = new BlendTree { name = "Tree", blendType = BlendTreeType.Direct };
        AssetDatabase.CreateAsset(tree, Folder + "/Tree.asset");
        AnimationClip relative = SwitchClip("Coat", "_MCR_OccEnable"), absolute = SwitchClip("Outfit/Coat", "_MCR_SkinEnable");
        foreach (var clip in new[] { relative, absolute }) AssetDatabase.AddObjectToAsset(clip, tree);
        tree.AddChild(relative);

        Require(!MacaronCore.HasAnimatedDepthProps(avatar), "a switch is animated without a component");
        var merge = outfit.gameObject.AddComponent<ModularAvatarMergeBlendTree>();
        merge.Motion = tree;
        merge.PathMode = MergeAnimatorPathMode.Relative;
        Require(MacaronCore.CollectAnimatedMaterials(avatar).Depth.SetEquals(new[] { coat }) && MacaronCore.HasAnimatedDepthProps(avatar), "relative to the component");
        outfit.gameObject.SetActive(false);
        Require(MacaronCore.CollectAnimatedMaterials(avatar).Depth.SetEquals(new[] { coat }), "inactive component");

        var moved = menu.gameObject.AddComponent<ModularAvatarMergeBlendTree>();
        moved.Motion = tree;
        moved.PathMode = MergeAnimatorPathMode.Relative;
        moved.RelativePathRoot.Set(avatar);
        Require(MacaronCore.CollectAnimatedMaterials(avatar).Depth.SetEquals(new[] { coat, other }), "Relative Path Root");
        moved.Motion = absolute;
        moved.PathMode = MergeAnimatorPathMode.Absolute;
        Require(MacaronCore.CollectAnimatedMaterials(avatar).Skin.SetEquals(new[] { coat }), "a clip with paths from the avatar");

        // Build passes change copies of the clips: the component has to get the copy, the project keeps its tree.
        var made = new List<Object>();
        var session = new MacaronBuildClipUtility.BuildClipSession(avatar, o => false, made.Add);
        AnimationClip relativeCopy = session.GetWritableClip(relative, outfit), absoluteCopy = session.GetWritableClip(absolute, avatar.transform);
        session.CommitRebindings();
        try
        {
            Require(merge.Motion != tree && ((BlendTree)merge.Motion).children.Single().motion == relativeCopy, "blend tree on the component");
            Require(moved.Motion == absoluteCopy, "single clip on the component");
            Require(tree.children.Single().motion == relative && made.Contains(merge.Motion), "the project's tree was changed, or the copy was not saved");
        }
        finally { foreach (Object o in made) Object.DestroyImmediate(o); }
    });

    // Outfit prefabs animate their own parts: the paths start at the outfit, not at the avatar.
    static void CheckConverterOutfitSwaps() => InOpenScene("OutfitSwapCheck", avatar =>
    {
        Transform outfit = Child(avatar.transform, "Outfit");
        Part(outfit, "Coat", LilMaterial("Worn"));
        Material own = LilMaterial("Own"), root = LilMaterial("Root"), motion = LilMaterial("Motion");
        void Merge(Transform on, string name, Material material, string path, MergeAnimatorPathMode mode)
        {
            var merge = on.gameObject.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = Controller(name, SwapClip(path, material));
            merge.pathMode = mode;
        }
        Merge(outfit, "Own", own, "Coat", MergeAnimatorPathMode.Relative);
        Merge(Child(avatar.transform, "Menu"), "Root", root, "Outfit/Coat", MergeAnimatorPathMode.Absolute);
        AnimationClip clip = SwapClip("Coat", motion);
        AssetDatabase.CreateAsset(clip, Folder + "/Motion.anim");
        outfit.gameObject.AddComponent<ModularAvatarMergeBlendTree>().Motion = clip;

        var entries = (IEnumerable)typeof(MacaronConverter).GetMethod("CollectAvatarEntries", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { avatar, null });
        var found = entries.Cast<object>().Select(e => (Material)e.GetType().GetField("Material", Instance).GetValue(e)).ToArray();
        Require(found.Contains(own), "a swap relative to the outfit is missing");
        Require(found.Contains(root), "a swap relative to the avatar is missing");
        Require(found.Contains(motion), "a swap in an MA Merge Motion is missing");
        Require(found.Length == found.Distinct().Count(), "a material is listed twice");
    });

    // Prefab -> controller -> blend tree -> clip -> material: both materials of the tree belong to the other avatar as well.
    static void CheckIndirectOwners() => InOpenScene("OwnerCheck", avatar =>
    {
        Material inside = LilMaterial("Inside"), outside = LilMaterial("Outside"), alone = LilMaterial("Alone");
        var tree = new BlendTree { name = "Tree", blendType = BlendTreeType.Direct };
        AssetDatabase.CreateAsset(tree, Folder + "/Tree.asset");
        AnimationClip embedded = SwapClip("Coat", inside), external = SwapClip("Coat", outside), own = SwapClip("Coat", alone);
        AssetDatabase.AddObjectToAsset(embedded, tree);
        AssetDatabase.CreateAsset(external, Folder + "/Outside.anim");
        AssetDatabase.CreateAsset(own, Folder + "/Alone.anim");
        tree.AddChild(embedded);
        tree.AddChild(external);
        AnimatorController shared = Controller("Shared", tree);
        avatar.AddComponent<Animator>().runtimeAnimatorController = shared;
        avatar.AddComponent<ModularAvatarMergeBlendTree>().Motion = own;

        var other = new GameObject("Other");
        try
        {
            other.AddComponent<Animator>().runtimeAnimatorController = shared;
            PrefabUtility.SaveAsPrefabAsset(other, Folder + "/Other.prefab");
        }
        finally { Object.DestroyImmediate(other); }
        AssetDatabase.SaveAssets();
        MacaronCore.InvalidateOwnershipCache();
        string[] paths = new[] { inside, outside, alone }.Select(AssetDatabase.GetAssetPath).ToArray();
        HashSet<string> found = MacaronCore.FindExternallyReferencedAssets(avatar, paths);
        Require(found.Contains(paths[0]) && found.Contains(paths[1]), "used by the other avatar, but found only: " + string.Join(", ", found));
        Require(!found.Contains(paths[2]), "a clip of the avatar's own MA Merge Motion counts as another user");
    });

    // VRCFury makes its clips after NDMF: the switches its components animate have to be known before. Needs VRCFury.
    static void CheckVrcFurySwitches() => InOpenScene("VrcFuryCheck", avatar =>
    {
        Type Vf(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VF.Model." + name)).FirstOrDefault(t => t != null);
        void Set(object target, string field, object value) => target.GetType().GetField(field, Instance).SetValue(target, value);
        Material coat = Part(avatar.transform, "Coat", MacaronMaterial("Coat"));
        Require(MacaronCore.CollectAnimatedMaterials(avatar).Depth.Count == 0, "a switch is animated without VRCFury");
        if (Vf("VRCFury") == null) { Debug.Log("CORE SKIP VRCFury is not installed"); return; }

        AnimationClip clip = SwitchClip("Coat", "_MCR_SkinEnable");
        AssetDatabase.CreateAsset(clip, Folder + "/Skin.anim");
        object property = System.Activator.CreateInstance(Vf("StateAction.MaterialPropertyAction"), true);
        Set(property, "propertyName", "_MCR_OccEnable");
        object reference = System.Activator.CreateInstance(Vf("GuidAnimationClip"), true);
        Set(reference, "objRef", clip);
        object clipAction = System.Activator.CreateInstance(Vf("StateAction.AnimationClipAction"), true);
        Set(clipAction, "clip", reference);
        Component Toggle(object action)
        {
            object toggle = System.Activator.CreateInstance(Vf("Feature.Toggle"), true);
            object state = toggle.GetType().GetField("state", Instance).GetValue(toggle);
            ((IList)state.GetType().GetField("actions", Instance).GetValue(state)).Add(action);
            Component c = Child(avatar.transform, "Toggle").gameObject.AddComponent(Vf("VRCFury"));
            Set(c, "content", toggle);
            return c;
        }
        Toggle(property);
        var found = MacaronCore.CollectAnimatedMaterials(avatar);
        Require(found.Depth.Contains(coat) && found.Skin.Count == 0 && found.Look.Count == 0, "Material Property action");
        Require(MacaronCore.HasAnimatedDepthProps(avatar), "the depth light would be removed");
        Toggle(clipAction).gameObject.SetActive(false);
        found = MacaronCore.CollectAnimatedMaterials(avatar);
        Require(found.Depth.Contains(coat) && found.Skin.Contains(coat) && found.Indent.Count == 0, "Animation Clip action");
    });

    // An avatar that is switched off in the scene is a normal avatar; a depth light that is switched off below it is not.
    static void CheckDepthStatusInactiveAvatar() => InOpenScene("DepthStatusCheck", avatar =>
    {
        DepthSourceStatus Status() { MacaronPrereqCache.Invalidate(); return MacaronPrereqCache.GetDepthStatus(avatar); }
        MacaronDepthSource.Ensure(avatar);
        GameObject holder = MacaronContainer.FindDepthSource(avatar).gameObject;
        foreach (bool active in new[] { true, false })
        {
            avatar.SetActive(active);
            holder.SetActive(true);
            Require(Status() == DepthSourceStatus.Ready, "avatar active=" + active + ": " + Status());
            holder.SetActive(false);
            Require(Status() == DepthSourceStatus.Disabled, "light off, avatar active=" + active + ": " + Status());
        }
        Object.DestroyImmediate(holder);
        Require(Status() == DepthSourceStatus.Missing, "no light: " + Status());
    });

    // An empty object field of a loaded component is not a real null in the editor; neither is a deleted menu.
    static void CheckUntouchedInstaller() => InOpenScene("InstallerCheck", avatar =>
    {
        bool Untouched(Component c) => (bool)typeof(MacaronLightAdjuster).GetMethod("IsDefaultMenuInstaller", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { c });
        var installer = Child(avatar.transform, "Installer").gameObject.AddComponent<ModularAvatarMenuInstaller>();
        Require(Untouched(installer), "new installer");
        PrefabUtility.SaveAsPrefabAsset(installer.gameObject, Folder + "/Installer.prefab");
        var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Installer.prefab").GetComponent<ModularAvatarMenuInstaller>();
        Require(Untouched(loaded) && Untouched(Object.Instantiate(loaded, avatar.transform)), "loaded installer");
        foreach (string field in new[] { "menuToAppend", "installTargetMenu" })
        {
            var menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            typeof(ModularAvatarMenuInstaller).GetField(field).SetValue(installer, menu);
            Require(!Untouched(installer), field + " is set");
            Object.DestroyImmediate(menu);
            Require(Untouched(installer), field + " was deleted");
        }
    });

    static readonly Action[] OpenSceneChecks =
    {
        CheckMergeMotion, CheckConverterOutfitSwaps, CheckIndirectOwners, CheckVrcFurySwitches, CheckDepthStatusInactiveAvatar, CheckUntouchedInstaller,
    };

    static string RunChecks(IEnumerable<Action> checks, out int failed)
    {
        int passed = 0;
        failed = 0;
        var log = new StringBuilder();
        foreach (Action check in checks)
        {
            try { check(); passed++; log.AppendLine("CORE PASS " + check.Method.Name); }
            catch (Exception e) { failed++; log.AppendLine("CORE FAIL " + check.Method.Name + " | " + e.GetBaseException()); }
        }
        return log.Append($"CORE RESULT passed={passed} failed={failed}").ToString();
    }

    public static string RunAll() => RunChecks(OpenSceneChecks, out _);

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        string result = RunChecks(new Action[] { CheckMaterialSwitches, CheckWorldShadowSwitches }.Concat(OpenSceneChecks), out int failed);
        foreach (string line in result.Split('\n')) Debug.Log(line);
        EditorApplication.Exit(failed);
    }
}
