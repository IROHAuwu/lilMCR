// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod CoreChecks.Run -logFile <log>
// In an open editor call CoreChecks.RunAll(): it runs the checks that leave the open scene alone and returns the report.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using lilMCR.MenuStudio;
using liltoon_MCR;
using liltoon_MCR.Indent;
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

    // The converted materials of an avatar; everything made for them is deleted again.
    static void WithConvertedFolder(string avatarName, Action<string> check)
    {
        string folder = MacaronCore.ConvertedMaterialsDir + "/" + avatarName, made = folder;
        while (!AssetDatabase.IsValidFolder(Path.GetDirectoryName(made).Replace('\\', '/'))) made = Path.GetDirectoryName(made).Replace('\\', '/');
        try { check(folder); }
        finally { AssetDatabase.DeleteAsset(made); }
    }

    // A duplicated avatar shares its clips: they keep the original material, so a copy made for them would be used by nothing.
    static void CheckNoUnusedCopies() => InOpenScene("UnusedCopyCheck", avatar =>
    {
        Part(avatar.transform, "Coat", MacaronMaterial("Worn"));
        Material swapped = MacaronMaterial("Swapped"), plain = LilMaterial("Plain");
        swapped.SetFloat("_MCR_OccEnable", 1f);
        EditorUtility.SetDirty(swapped);
        AnimatorController controller = Controller("Swaps", SwapClip("Coat", swapped));
        AnimationClip second = SwapClip("Coat", plain);
        AssetDatabase.AddObjectToAsset(second, controller);
        controller.AddMotion(second);
        avatar.AddComponent<Animator>().runtimeAnimatorController = controller;
        AssetDatabase.SaveAssets();
        MacaronCore.InvalidateOwnershipCache();

        GameObject twin = Object.Instantiate(avatar);
        twin.name = "UnusedCopyTwin";
        try
        {
            WithConvertedFolder(twin.name, folder =>
            {
                void OnlyWorn(string step)
                {
                    string[] files = Directory.GetFiles(folder, "*.mat").Select(Path.GetFileName).ToArray();
                    string worn = Path.GetFileName(AssetDatabase.GetAssetPath(twin.GetComponentInChildren<Renderer>().sharedMaterial));
                    Require(files.SequenceEqual(new[] { worn }), step + ": worn " + worn + ", files " + string.Join(", ", files));
                }
                MacaronDepthSource.Ensure(twin);
                for (int run = 1; run <= 2; run++)
                {
                    int switched = MacaronDepthSource.DisableDepthFeaturesForPcssOnly(twin);
                    OnlyWorn("PCSS only, run " + run);
                    Require(switched == (run == 1 ? 1 : 0), "PCSS only, run " + run + " counts " + switched + " materials");
                }
                Require(swapped.GetFloat("_MCR_OccEnable") > 0.5f, "the other avatar's material was changed");
                Require(MacaronContainer.FindDepthSource(twin) != null, "the depth light the clip's material needs is gone");
                for (int run = 1; run <= 2; run++)
                {
                    MacaronConverter.PcssOnlyConvertResult result = MacaronConverter.ConvertAvatarForPcssOnly(twin);
                    OnlyWorn("Convert, run " + run);
                    Require(result.Converted == 0 && result.Reset == 1 && result.Skipped == 2, $"Convert, run {run}: {result.Converted} / {result.Reset} / {result.Skipped}");
                }
            });
        }
        finally { Object.DestroyImmediate(twin); }
    });

    // Restore takes the Light Adjuster away while another module stays below lilMCR: no menu and no switch without a function.
    static void CheckRestoreRemovesMasterSwitch() => InOpenScene("RestoreMenuCheck", avatar =>
    {
        const string cleanup = "Macaron.Converter.RestoreCleanup";
        bool hadCleanup = EditorPrefs.HasKey(cleanup), oldCleanup = EditorPrefs.GetBool(cleanup, true);
        bool[] items = Enumerable.Range(0, MacaronLightAdjuster.ItemCount).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
        var all = (Array)typeof(MacaronLightAdjuster).GetProperty("Items", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        string[] keys = all.Cast<object>().Select(x => "Macaron.LightAdjuster.Item." + x.GetType().GetField("Key").GetValue(x)).ToArray();
        bool[] had = keys.Select(EditorPrefs.HasKey).ToArray();
        var window = ScriptableObject.CreateInstance<MacaronConverter>();
        try
        {
            WithConvertedFolder(avatar.name, folder =>
            {
                Material original = Part(avatar.transform, "Body", LilMaterial("Body"));
                var renderer = avatar.GetComponentInChildren<MeshRenderer>();
                MacaronConverter.ConvertAvatarForPcssOnly(avatar);
                for (int i = 0; i < items.Length; i++) MacaronLightAdjuster.SetItemEnabled(i, true);
                Require(MacaronLightAdjuster.Generate(avatar, Folder) == MacaronLightAdjuster.Result.Added, "no Light Adjuster");
                Transform root = MacaronContainer.FindRoot(avatar), other = Child(root, MacaronContainer.ParamCompressorName);
                Undo.RegisterCreatedObjectUndo(other.gameObject, "Other module");
                bool Menu() => root.Find(MacaronContainer.MasterSwitchName) != null && root.GetComponent<ModularAvatarMenuItem>() != null && root.GetComponent<ModularAvatarMenuInstaller>() != null;
                Require(Menu(), "the menu to remove is missing");
                Undo.IncrementCurrentGroup();

                EditorPrefs.SetBool(cleanup, true);
                typeof(MacaronConverter).GetField("avatar", Instance).SetValue(window, avatar);
                typeof(MacaronConverter).GetMethod("Restore", Instance).Invoke(window, null);
                Require(renderer.sharedMaterial == original && MacaronContainer.FindLightAdjuster(avatar) == null, "Restore did not run");
                Require(root != null && other != null, "the other module was removed");
                Require(root.Find(MacaronContainer.MasterSwitchName) == null, "a switch that drives nothing stays");
                Require(root.GetComponent<ModularAvatarMenuItem>() == null && root.GetComponent<ModularAvatarMenuInstaller>() == null, "an empty menu stays");
                Undo.PerformUndo();
                Require(Menu() && MacaronContainer.FindLightAdjuster(avatar) != null && renderer.sharedMaterial != original, "undo of Restore");
            });
        }
        finally
        {
            Object.DestroyImmediate(window);
            for (int i = 0; i < items.Length; i++)
                if (had[i]) MacaronLightAdjuster.SetItemEnabled(i, items[i]); else EditorPrefs.DeleteKey(keys[i]);
            if (hadCleanup) EditorPrefs.SetBool(cleanup, oldCleanup); else EditorPrefs.DeleteKey(cleanup);
        }
    });

    // Menu Studio controls become clips only in the build: the tools have to know them before, also on an avatar that is switched off.
    static void CheckMenuStudioDepthSwitch() => InOpenScene("MenuStudioDepthCheck", avatar =>
    {
        Material coat = Part(avatar.transform, "Coat", MacaronMaterial("Coat"));
        MacaronDepthSource.Ensure(avatar);
        MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar);
        Require(MacaronContainer.FindDepthSource(avatar) == null, "a depth light without any use stays");

        Transform control = Child(avatar.transform, "Radial");
        var drive = new MSDrive { target = avatar.transform.Find("Coat").gameObject, kind = MSDriveKind.MaterialFloat, property = "_MCR_SkinEnable" };
        control.gameObject.AddComponent<MacaronMenuRadial>().drives.Add(drive);
        Require(!MacaronCore.HasAnimatedDepthProps(avatar), "another property counts as a depth switch");
        drive.property = "_MCR_OccEnable";
        foreach (bool active in new[] { true, false })
        {
            avatar.SetActive(active);
            Require(MacaronDepthSource.NeedsDepthSource(avatar), "avatar active=" + active + ": the depth light would be removed");
            Require(MacaronCore.CollectAnimatedMaterials(avatar).Depth.SetEquals(new[] { coat }), "avatar active=" + active + ": the material was not found");
        }
        MacaronDepthSource.Ensure(avatar);
        MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar);
        Require(MacaronContainer.FindDepthSource(avatar) != null, "the depth light the control needs was removed");
        control.gameObject.SetActive(false);
        Require(!MacaronDepthSource.NeedsDepthSource(avatar), "a control that is switched off counts");
    });

    // Another tool's output from a receiver copy carries the tags of the copy, but the tool finds it by its folder.
    static void CheckWorldShadowLeavesToolFolders() => InOpenScene("WorldShadowFolderCheck", avatar =>
    {
        Part(avatar.transform, "Body", LilMaterial("Body"));
        Part(avatar.transform, "Brows", LilMaterial("Brows"));
        Renderer body = avatar.transform.Find("Body").GetComponent<Renderer>(), brows = avatar.transform.Find("Brows").GetComponent<Renderer>();
        string receivers = MacaronWorldShadowReceivers.MaterialFolder(Folder);
        MacaronWorldShadowReceivers.Apply(avatar, receivers);

        MacaronCore.EnsureFolder(Folder + "/EdgeFade");
        string output = Folder + "/EdgeFade/Brows.mat";
        AssetDatabase.CreateAsset(new Material(brows.sharedMaterial), output);
        brows.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(output);
        Require(MacaronWorldShadowReceivers.IsReceiverCopy(brows.sharedMaterial), "fixture: the output has no tags of the copy");
        MacaronCore.EnsureFolder(Folder + "/WorldShadow 1");
        string old = Folder + "/WorldShadow 1/Body_WSR.mat";
        Require(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(body.sharedMaterial), old) == "", "fixture: not moved");

        foreach (Vector4? capture in new Vector4?[] { null, new Vector4(1f, 2f, 3f, 4f) })
        {
            MacaronWorldShadowReceivers.Apply(avatar, receivers, capture);
            Require(AssetDatabase.GetAssetPath(brows.sharedMaterial) == output, "the output went to " + AssetDatabase.GetAssetPath(brows.sharedMaterial));
        }
        Require(AssetDatabase.GetAssetPath(body.sharedMaterial) == receivers + "/Body_WSR.mat", "a copy of an earlier version stays in " + AssetDatabase.GetAssetPath(body.sharedMaterial));
    });

    static Material ClipMaterial(AnimationClip clip) =>
        (Material)AnimationUtility.GetObjectReferenceCurve(clip, AnimationUtility.GetObjectReferenceCurveBindings(clip).Single()).Single().value;

    // A clip puts its own material back in game: it needs the receiver copy as much as the renderer.
    static void CheckWorldShadowClips() => InOpenScene("WorldShadowClipCheck", avatar =>
    {
        Material white = Part(avatar.transform, "Coat", MacaronMaterial("White")), black = MacaronMaterial("Black");
        var renderer = avatar.GetComponentInChildren<MeshRenderer>();
        AnimationClip first = SwapClip("Coat", white), second = SwapClip("Coat", black);
        AnimatorController controller = Controller("Colors", first);
        AssetDatabase.AddObjectToAsset(second, controller);
        controller.AddMotion(second);
        avatar.AddComponent<Animator>().runtimeAnimatorController = controller;
        AssetDatabase.SaveAssets();
        MacaronCore.InvalidateOwnershipCache();
        string receivers = MacaronWorldShadowReceivers.MaterialFolder(Folder);
        string Files() => string.Join(", ", Directory.GetFiles(receivers, "*.mat").Select(Path.GetFileName).OrderBy(f => f));
        void Untouched(string step)
        {
            Require(ClipMaterial(first) == white && ClipMaterial(second) == black, step + ": a clip was changed");
            Require(!MacaronWorldShadowReceivers.IsReceiverCopy(white) && !MacaronWorldShadowReceivers.IsReceiverCopy(black), step + ": an original was changed");
        }

        GameObject twin = Object.Instantiate(avatar);
        try
        {
            string result = MacaronWorldShadowReceivers.Apply(twin, receivers, new Vector4(1f, 2f, 3f, 4f));
            Untouched("clips shared with another avatar");
            Require(MacaronWorldShadowReceivers.IsReceiverCopy(twin.GetComponentInChildren<Renderer>().sharedMaterial) && renderer.sharedMaterial == white, "renderers of the two avatars");
            Require(result.Contains(first.name) && result.Contains(second.name), "the shared clips are not named: " + result);
            Require(Files() == "White_WSR.mat", "a file that nothing uses: " + Files());
        }
        finally { Object.DestroyImmediate(twin); }
        MacaronCore.InvalidateOwnershipCache();

        Undo.IncrementCurrentGroup();
        MacaronWorldShadowReceivers.Apply(avatar, receivers, new Vector4(1f, 2f, 3f, 4f));
        Material worn = renderer.sharedMaterial, other = ClipMaterial(second);
        void Captures(float key)
        {
            Require(renderer.sharedMaterial == worn && ClipMaterial(first) == worn && ClipMaterial(second) == other, "the renderer and the clips use different copies");
            foreach (Material m in new[] { worn, other })
            {
                Require(MacaronWorldShadowReceivers.IsReceiverCopy(m) && ((int)m.GetFloat("_StencilRef") & 128) != 0, m.name + " still receives the shadow");
                Require(m.GetVector("_MCR_WorldCapture").w == key, m.name + " has the capture key " + m.GetVector("_MCR_WorldCapture").w);
            }
            Require(Files() == "Black_WSR.mat, White_WSR.mat", "files: " + Files());
        }
        Captures(4f);
        Undo.PerformUndo();
        Require(renderer.sharedMaterial == white, "undo of the renderer");
        Untouched("undo");
        Undo.PerformRedo();
        Captures(4f);

        MacaronWorldShadowReceivers.Apply(avatar, receivers, new Vector4(1f, 2f, 3f, 8f));
        Captures(8f);
        typeof(MacaronWorldShadow).GetMethod("ClearCaptureKeys", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { avatar });
        Captures(0f);

        var window = ScriptableObject.CreateInstance<MacaronConverter>();
        try
        {
            typeof(MacaronConverter).GetField("avatar", Instance).SetValue(window, avatar);
            typeof(MacaronConverter).GetMethod("Restore", Instance).Invoke(window, null);
        }
        finally { Object.DestroyImmediate(window); }
        Require(renderer.sharedMaterial == white, "Restore of the renderer");
        Untouched("Restore");
    });

    // Skin Press of one slot names the material: it goes on with the file that another tool puts there, in the build as well.
    static void CheckSkinPressFollowsMaterials() => InOpenScene("SkinPressMaterialCheck", avatar =>
    {
        const string enable = "_MCR_IndentEnable";
        Material skin = Part(avatar.transform, "Body", MacaronMaterial("Skin"));
        Part(avatar.transform, "Arms", skin);
        skin.SetFloat(enable, 0f);
        Renderer body = avatar.transform.Find("Body").GetComponent<Renderer>(), arms = avatar.transform.Find("Arms").GetComponent<Renderer>();
        foreach (Renderer r in new[] { body, arms }) r.gameObject.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        var indent = Child(avatar.transform, MacaronIndent.ObjectName).gameObject.AddComponent<MacaronIndent>();
        indent.SetMaterialSlot(body, 0, skin, true);
        indent.SetMaterialSlot(arms, 0, skin, false);
        void On(MacaronIndent c, Renderer r, bool wanted, string step) =>
            Require(c.TryGetMaterialSlot(r, 0, r.sharedMaterial, out bool on) && on == wanted, step + ": the setting of " + r.name + " is lost");

        var twin = Object.Instantiate(avatar);
        twin.name = "SkinPressMaterialTwin";
        try
        {
            WithConvertedFolder(twin.name, folder =>
            {
                MacaronConverter.ConvertAvatarForPcssOnly(twin);
                Renderer copy = twin.transform.Find("Body").GetComponent<Renderer>();
                Require(copy.sharedMaterial != skin && body.sharedMaterial == skin, "fixture: the shared material was not copied");
                On(twin.GetComponentInChildren<MacaronIndent>(), copy, true, "Convert");
                On(indent, body, true, "Convert of the other avatar");
            });
        }
        finally { Object.DestroyImmediate(twin); }
        MacaronCore.InvalidateOwnershipCache();

        Undo.IncrementCurrentGroup();
        MacaronWorldShadowReceivers.Apply(avatar, MacaronWorldShadowReceivers.MaterialFolder(Folder));
        Require(body.sharedMaterial != skin, "fixture: no receiver copy");
        On(indent, body, true, "World Shadow");
        On(indent, arms, false, "World Shadow");
        Undo.PerformUndo();
        Require(body.sharedMaterial == skin, "undo of the renderer");
        On(indent, body, true, "undo");
        Undo.PerformRedo();
        On(indent, body, true, "redo");

        // One renderer gets another file: the setting of the other one stays with the material it still has.
        Material before = body.sharedMaterial;
        var painted = new Material(before) { name = "Painted" };
        AssetDatabase.CreateAsset(painted, Folder + "/Painted.mat");
        body.sharedMaterial = painted;
        MacaronMaterialEvents.Notify(body, before, painted);
        On(indent, body, true, "one renderer");
        On(indent, arms, false, "the other renderer");

        var made = new List<Object>();
        try
        {
            var plugin = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("liltoon_MCR.Indent.MacaronIndentPlugin")).First(t => t != null);
            plugin.GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Single(m => m.Name == "ApplyMaterialSlots" && m.GetParameters().Length == 4)
                .Invoke(null, new object[] { avatar, (Func<Object, bool>)(o => false), (Action<Object>)made.Add, null });
            Require(body.sharedMaterial.GetFloat(enable) == 1f && arms.sharedMaterial.GetFloat(enable) == 0f, "the build does not have the settings");
        }
        finally { foreach (Object o in made) Object.DestroyImmediate(o); }
    });

    // Batch Settings and PCSS Batch have to change the other colours of an outfit too, not only the one the renderer wears.
    static void CheckBatchReachesSwitchedMaterials() => InOpenScene("BatchSwitchCheck", avatar =>
    {
        const string reach = "_MCR_UzuAmount", enable = "_MCR_UzuEnable";
        avatar.GetComponent<VRCAvatarDescriptor>().ViewPosition = new Vector3(0f, .8f, 0f);
        Material worn = Part(avatar.transform, "Coat", MacaronMaterial("Worn")), clip = MacaronMaterial("Clip"), set = MacaronMaterial("Set"), late = MacaronMaterial("Late");
        Transform coat = avatar.transform.Find("Coat");
        coat.localRotation = Quaternion.Euler(0f, 90f, 0f);
        AnimationClip swap = SwapClip("Coat", clip);
        AnimatorController controller = Controller("Swaps", swap);
        avatar.AddComponent<Animator>().runtimeAnimatorController = controller;
        Child(avatar.transform, "Setter").gameObject.AddComponent<ModularAvatarMaterialSetter>().Objects = new List<MaterialSwitchObject> {
            new MaterialSwitchObject { Object = new AvatarObjectReference(coat.gameObject), Material = set, MaterialIndex = 0 } };
        AssetDatabase.SaveAssets();

        object Get(object o, string field) => o.GetType().GetField(field, Instance).GetValue(o);
        object Call(object o, string method, params object[] args) => o.GetType().GetMethod(method, Instance).Invoke(o, args);
        var window = ScriptableObject.CreateInstance<MacaronBatchEditor>();
        var pcssWindow = ScriptableObject.CreateInstance<lilMCR.PCSS.LilMCRPcssBatch>();
        GameObject twin = null;
        try
        {
            typeof(MacaronBatchEditor).GetField("avatar", Instance).SetValue(window, avatar);
            Call(window, "EnsureWork");
            Material[] Targets() { Call(window, "CollectTargets"); return ((List<Material>)Get(window, "targets")).ToArray(); }
            Material[] found = Targets();
            Require(found.Length == 3 && found[0] == worn && found.Contains(clip) && found.Contains(set), "targets: " + string.Join(", ", found.Select(m => m.name)));

            float wanted = MacaronUzumore.ReachFor(avatar);
            Vector4 axis = clip.GetVector(MacaronCore.BasisProps[0]);
            Undo.IncrementCurrentGroup();
            Call(window, "ApplyTierWithDepthGuard", MacaronCore.TierHigh);
            foreach (Material m in found)
            {
                Require(MacaronCore.AppliedTier(m) == MacaronCore.TierHigh, m.name + " did not get the tier");
                Require(Mathf.Approximately(m.GetFloat(reach), wanted), m.name + ": reach " + m.GetFloat(reach) + ", avatar " + wanted);
                Require(m.GetVector(MacaronCore.BasisProps[0]) == worn.GetVector(MacaronCore.BasisProps[0]), m.name + ": avatar axis");
            }
            Require(clip.GetVector(MacaronCore.BasisProps[0]) != axis, "fixture: the axis is the default one");
            Undo.PerformUndo();
            foreach (Material m in found) Require(MacaronCore.AppliedTier(m) == -1, "one Undo leaves the tier on " + m.name);

            // Turned on: switched materials without the avatar's values get them, a value the user chose stays.
            MacaronUzumore.Setup(avatar);
            worn.SetFloat(reach, .2f);
            clip.SetOverrideTag(MacaronUzumore.SetupTag, "");
            clip.SetFloat(reach, .2f);
            ((Material)Get(window, "work")).SetFloat(enable, 1f);
            Call(window, "ApplyPropByName", enable, enable);
            Require(Mathf.Approximately(clip.GetFloat(reach), wanted) && Mathf.Approximately(worn.GetFloat(reach), .2f), "reach after the switch: " + clip.GetFloat(reach) + ", worn " + worn.GetFloat(reach));

            // The window reads the clips again after a change, not each time the hierarchy changes.
            Targets(); // Undo makes it read them once more
            AnimationUtility.SetObjectReferenceCurve(swap, AnimationUtility.GetObjectReferenceCurveBindings(swap)[0], new[] { clip, late }.Select((m, i) => new ObjectReferenceKeyframe { time = i, value = m }).ToArray());
            Require(!Targets().Contains(late), "the clips are read again without a change");
            Call(window, "OnProjectChange");
            Require(Targets().Contains(late), "a changed clip is not read again");
            Material outfit = MacaronMaterial("Outfit");
            var merge = Child(avatar.transform, "Outfit").gameObject.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = Controller("Outfit", SwapClip("Coat", outfit));
            merge.pathMode = MergeAnimatorPathMode.Absolute;
            Require(Targets().Contains(outfit), "a new controller is not read");

            Shader pcss = Shader.Find("Macaron/PCSS/lilToon");
            Require(pcss != null, "fixture: no PCSS shader");
            foreach (Material m in new[] { worn, clip, set }) m.shader = pcss;
            typeof(lilMCR.PCSS.LilMCRPcssBatch).GetField("avatar", Instance).SetValue(pcssWindow, avatar);
            var inPcss = (List<Material>)Call(pcssWindow, "CollectMaterials");
            Require(inPcss.Count == 3 && inPcss[0] == worn && inPcss.Contains(clip) && inPcss.Contains(set), "PCSS Batch: " + string.Join(", ", inPcss.Select(m => m.name)));

            // The Converter sets the values without a choice of the user: not those of a material another avatar uses.
            AssetDatabase.SaveAssets();
            twin = Object.Instantiate(avatar);
            clip.SetFloat(reach, .2f);
            MacaronCore.InvalidateOwnershipCache();
            MacaronUzumore.Setup(avatar);
            Require(Mathf.Approximately(clip.GetFloat(reach), .2f), "the reach of the other avatar's material was changed");
            Object.DestroyImmediate(twin);
            MacaronCore.InvalidateOwnershipCache();
            MacaronUzumore.Setup(avatar);
            Require(Mathf.Approximately(clip.GetFloat(reach), wanted), "a material of a clip keeps the default reach");
        }
        finally
        {
            if (twin) Object.DestroyImmediate(twin);
            Object.DestroyImmediate(window);
            Object.DestroyImmediate(pcssWindow);
        }
    });

    // The build copies the FX controller to add its layers. Every threshold has to survive, also in trees whose stored range
    // does not fit their children (VRCFury makes such trees): Unity respaces the children when the range changes after them.
    static void CheckCopiedBlendTrees() => InOpenScene("BlendTreeCopyCheck", avatar =>
    {
        var made = new List<Object>();
        T Keep<T>(T o) where T : Object { made.Add(o); return o; }
        string Values(BlendTree tree)
        {
            using (var so = new SerializedObject(tree))
            {
                var text = new StringBuilder();
                foreach (string field in new[] { "m_MinThreshold", "m_MaxThreshold" }) text.Append(field + " " + so.FindProperty(field).floatValue.ToString("R") + "; ");
                foreach (string field in new[] { "m_UseAutomaticThresholds", "m_NormalizedBlendValues" }) text.Append(field + " " + so.FindProperty(field).boolValue + "; ");
                return text + tree.blendType.ToString() + " " + tree.blendParameter + " " + tree.blendParameterY + "; "
                    + string.Join(" | ", tree.children.Select(c => c.threshold.ToString("R") + " " + c.position.ToString("R") + " " + c.timeScale + " " + c.cycleOffset + " " + c.mirror + " " + c.directBlendParameter));
            }
        }
        BlendTree Tree(string name, BlendTreeType type, bool automatic, float min, float max, Motion motion, params float[] at)
        {
            var tree = Keep(new BlendTree { name = name, blendType = type, blendParameter = "X", blendParameterY = "Y", useAutomaticThresholds = false });
            tree.children = at.Select((x, i) => new ChildMotion { motion = i == 0 || motion == null ? Keep(new AnimationClip { name = name + i }) : motion, position = new Vector2(x, i), timeScale = 1f + i, cycleOffset = .1f * i, directBlendParameter = "X" }).ToArray();
            using (var so = new SerializedObject(tree))
            {
                SerializedProperty children = so.FindProperty("m_Childs");
                for (int i = 0; i < at.Length; i++) children.GetArrayElementAtIndex(i).FindPropertyRelative("m_Threshold").floatValue = at[i];
                so.FindProperty("m_MinThreshold").floatValue = min;
                so.FindProperty("m_MaxThreshold").floatValue = max;
                so.FindProperty("m_UseAutomaticThresholds").boolValue = automatic;
                so.FindProperty("m_NormalizedBlendValues").boolValue = type == BlendTreeType.Direct;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            Require(tree.children.Select(c => c.threshold).SequenceEqual(at), "fixture " + name + ": " + Values(tree));
            return tree;
        }

        BlendTree inner = Tree("Inner", BlendTreeType.Simple1D, false, 0f, 0f, null, 0f, 1f);
        var trees = new[]
        {
            Tree("NoRange", BlendTreeType.Simple1D, false, 0f, 0f, null, 0f, 1f),
            Tree("WrongRange", BlendTreeType.Simple1D, false, 0f, 1f, null, -1f, .3f, 5f),
            Tree("RightRange", BlendTreeType.Simple1D, false, -1f, 5f, null, -1f, .3f, 5f),
            Tree("Automatic", BlendTreeType.Simple1D, true, 0f, 1f, null, 0f, .5f, 1f),
            Tree("Outer", BlendTreeType.Simple1D, false, 0f, 0f, inner, 0f, .01f),
            Tree("Plane", BlendTreeType.FreeformCartesian2D, false, 0f, 0f, null, 0f, .4f, 3f),
            Tree("Direct", BlendTreeType.Direct, false, 0f, 0f, inner, 0f, .4f, 3f),
        };
        var source = Keep(new AnimatorController { name = "Source" });
        source.AddParameter("X", AnimatorControllerParameterType.Float);
        source.AddParameter("Y", AnimatorControllerParameterType.Float);
        var machine = Keep(new AnimatorStateMachine { name = "Layer" });
        source.AddLayer(new AnimatorControllerLayer { name = "Layer", stateMachine = machine, defaultWeight = 1f });
        foreach (BlendTree tree in trees) Keep(machine.AddState(tree.name)).motion = tree;
        string[] before = trees.Concat(new[] { inner }).Select(Values).ToArray();

        void Same(AnimatorController copy, string how)
        {
            Require(copy != null && copy != source, how + ": no copy");
            ChildAnimatorState[] states = copy.layers[0].stateMachine.states;
            for (int i = 0; i < trees.Length; i++)
            {
                var tree = (BlendTree)states.Single(s => s.state.name == trees[i].name).state.motion;
                Require(tree != trees[i] && Values(tree) == before[i], how + ", " + trees[i].name + ": " + before[i] + " became " + Values(tree));
                foreach (BlendTree nested in tree.children.Select(c => c.motion).OfType<BlendTree>())
                    Require(nested != inner && Values(nested) == before[trees.Length], how + ", tree inside " + trees[i].name + ": " + Values(nested));
            }
            Require(trees.Concat(new[] { inner }).Select(Values).SequenceEqual(before), how + ": the source changed");
        }
        Same(MacaronBuildClipUtility.CloneControllerStandalone(source, avatar, o => made.Add(o)), "copy");

        // The same with a clip swapped in, as Face Fix and the clip rebind do it.
        var clip = (AnimationClip)inner.children[1].motion;
        var swapped = Keep(new AnimationClip { name = "Swapped" });
        var rebound = (AnimatorController)MacaronBuildClipUtility.RebindOneController(source, new Dictionary<AnimationClip, AnimationClip> { { clip, swapped } }, null, o => made.Add(o), avatar);
        Same(rebound, "clip swap");
        var outer = (BlendTree)rebound.layers[0].stateMachine.states.Single(s => s.state.name == "Outer").state.motion;
        Require(((BlendTree)outer.children[1].motion).children[1].motion == swapped, "the clip was not swapped");

        foreach (Object o in made.Where(o => o != null && !EditorUtility.IsPersistent(o)).ToArray()) Object.DestroyImmediate(o);
    });

    static readonly Action[] OpenSceneChecks =
    {
        CheckMergeMotion, CheckConverterOutfitSwaps, CheckIndirectOwners, CheckVrcFurySwitches, CheckDepthStatusInactiveAvatar, CheckUntouchedInstaller,
        CheckNoUnusedCopies, CheckRestoreRemovesMasterSwitch, CheckMenuStudioDepthSwitch,
        CheckWorldShadowLeavesToolFolders, CheckWorldShadowClips, CheckSkinPressFollowsMaterials,
        CheckBatchReachesSwitchedMaterials, CheckCopiedBlendTrees,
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
