// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod MenuStudioChecks.Run -logFile <log>
// In an open editor call MenuStudioChecks.RunOpenScene() instead: it returns the report and leaves the scene and the project as they were.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using lilMCR.MenuStudio;
using liltoon_MCR;
using nadena.dev.ndmf;
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Control = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control;

public static class MenuStudioChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRMenuCheck";
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null) ?? throw new Exception("missing type " + name);
    static void Require(bool ok, string m) { if (!ok) throw new Exception(m); }
    static object Call(Type t, string method, params object[] args)
        => t.GetMethods(All).First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(null, args);
    static object Get(object o, string name)
    {
        var p = o.GetType().GetProperty(name, All);
        return p != null ? p.GetValue(o) : o.GetType().GetField(name, All).GetValue(o);
    }

    static readonly Type Edit = Find("lilMCR.MenuStudio.MSEdit");
    static readonly Type Preview = Find("lilMCR.MenuStudio.MSPreview");
    static readonly Type Kind = Find("lilMCR.MenuStudio.MSNewKind");
    static VRCAvatarDescriptor avatar;
    static bool keepScene;

    static void NewAvatar()
    {
        Call(Preview, "EndAll");
        if (!keepScene)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Undo.ClearAll();
        }
        else if (avatar != null) UnityEngine.Object.DestroyImmediate(avatar.gameObject);
        avatar = new GameObject("MenuCheck").AddComponent<VRCAvatarDescriptor>();
    }

    static VRCExpressionsMenu Menu(string name, params Control[] controls)
    {
        MacaronCore.EnsureFolder(Folder);
        var m = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        m.name = name;
        m.controls = controls.ToList();
        AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + name + ".asset"));
        return m;
    }

    static Control Switch(string name) => new Control { name = name, type = Control.ControlType.Toggle, value = 1, parameter = new Control.Parameter { name = name } };
    static Control Sub(string name, VRCExpressionsMenu menu) => new Control { name = name, type = Control.ControlType.SubMenu, subMenu = menu, parameter = new Control.Parameter { name = "" } };

    static ModularAvatarMenuInstaller Accessory(string name, VRCExpressionsMenu append, VRCExpressionsMenu target)
    {
        var go = new GameObject(name);
        go.transform.SetParent(avatar.transform, false);
        var inst = go.AddComponent<ModularAvatarMenuInstaller>();
        inst.menuToAppend = append;
        inst.installTargetMenu = target;
        return inst;
    }

    static object Model() => System.Activator.CreateInstance(Find("lilMCR.MenuStudio.MSModel"), All, null, new object[] { avatar }, null);
    static object Root() => Get(Model(), "root");
    static List<object> Slots(object page) => ((IEnumerable)Get(page, "slots")).Cast<object>().ToList();
    static object Slot(object page, string name) => Slots(page).FirstOrDefault(s => (string)Get(s, "name") == name) ?? throw new Exception("no " + name + " among " + string.Join(",", Slots(page).Select(s => Get(s, "name"))));
    static bool Has(object page, string name) => Slots(page).Any(s => (string)Get(s, "name") == name);
    static ModularAvatarMenuItem Create(string kind, string name) => (ModularAvatarMenuItem)Call(Edit, "CreateItem", Root(), int.MaxValue, Enum.Parse(Kind, kind), name);

    static void AccessoryInAConvertedSubmenu()
    {
        NewAvatar();
        var clothes = Menu("Clothes", Switch("Shirt"));
        avatar.expressionsMenu = Menu("Main", Sub("Clothes", clothes));
        var hat = Accessory("Hat", Menu("HatMenu", Switch("HatOn")), clothes);
        Accessory("Bag", Menu("BagMenu", Switch("BagOn")), avatar.expressionsMenu);
        Require(Has(Get(Slot(Root(), "Clothes"), "submenu"), "HatOn") && Has(Root(), "BagOn"), "fixture");
        Undo.IncrementCurrentGroup();
        Call(Edit, "ConvertAllToObjects", avatar);
        Undo.IncrementCurrentGroup();
        Require(Has(Get(Slot(Root(), "Clothes"), "submenu"), "Shirt"), "own control lost");
        Require(Has(Get(Slot(Root(), "Clothes"), "submenu"), "HatOn"), "accessory lost from the converted submenu");
        Require(Has(Root(), "BagOn"), "accessory lost from the root menu");
        Undo.PerformUndo();
        Require(hat.installTargetMenu == clothes && Has(Get(Slot(Root(), "Clothes"), "submenu"), "HatOn"), "undo");
    }

    static void AppendedMenuThatMaIgnores()
    {
        NewAvatar();
        var inst = Accessory("Hat", Menu("OldMenu", Switch("Old")), null);
        inst.gameObject.AddComponent<ModularAvatarMenuGroup>();
        Require(!(bool)Call(Edit, "HasMenuAssets", avatar), "offered to convert an ignored menu");
        Call(Edit, "ConvertAllToObjects", avatar);
        Require(!Has(Root(), "Old"), "an ignored menu appeared");
    }

    static void AccessoryIntoItsOwnSubmenu()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        var inst = Accessory("Outfit", null, null);
        inst.gameObject.AddComponent<ModularAvatarMenuGroup>();
        foreach (string name in new[] { "Folder", "Coat" })
        {
            var item = new GameObject(name).AddComponent<ModularAvatarMenuItem>();
            item.transform.SetParent(inst.transform, false);
            item.Control = name == "Folder" ? Sub("", null) : Switch("Coat");
            item.MenuSource = SubmenuSource.Children;
        }
        // An item on the clothes themselves is placed with an Install Target for the whole outfit.
        inst.transform.Find("Coat").gameObject.AddComponent<MeshFilter>();
        var root = Root();
        var coat = Slot(root, "Coat");
        var folder = Get(Slot(root, "Folder"), "submenu");
        Require((bool)Call(Edit, "CanDropIntoPage", coat, root), "refused a normal place");
        Require(!(bool)Call(Edit, "CanDropIntoPage", coat, folder), "accepted a loop");
        Call(Edit, "Move", coat, folder, 0, avatar);
        Require(Has(Root(), "Coat") && Has(Root(), "Folder"), "outfit lost from the menu");
    }

    static void DuplicateToggles()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        var a = Create("Toggle", "A");
        var b = Create("Toggle", "B");
        Call(Edit, "SetExclusiveWith", a, b, true, avatar.gameObject);
        var c = Create("Toggle", "C");
        string named = (string)Call(Edit, "NameAutomaticParameter", c, avatar.gameObject);
        a.isDefault = true;
        foreach (string name in new[] { "A", "C" })
        {
            var model = Model();
            Require((bool)Call(Edit, "Duplicate", Slot(Get(model, "root"), name), model), "duplicate " + name);
        }
        var items = avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true);
        var a2 = items.First(i => i.name == "A (Copy)");
        var c2 = items.First(i => i.name == "C (Copy)");
        string group = a.Control.parameter.name;
        Require(a2.Control.parameter.name == group && !a2.isDefault && a.isDefault, "copy left the exclusive group");
        Require(new[] { a, b, a2 }.Select(i => i.Control.value).Distinct().Count() == 3, "copy switches together with the original");
        Require(c.Control.parameter.name == named && c2.Control.parameter.name != named && c2.Control.parameter.name.Length > 0, "copy shares the original's parameter");
    }

    static void EditDuringPreview()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        var a = Create("Toggle", "A");
        Call(Preview, "SetToggle", a, true, avatar);
        Require(a.isDefault, "fixture");
        bool seen = true;
        Call(Preview, "WithOriginals", (Action)(() => seen = a.isDefault));
        Require(!seen, "the change saw the previewed value");
        Require(a.isDefault, "preview was lost");
        Call(Preview, "EndAll");
        Require(!a.isDefault, "default changed");
    }

    static void OpenPageSurvivesRebuild()
    {
        NewAvatar();
        var deep = Menu("Deep", Switch("X"));
        avatar.expressionsMenu = Menu("Main2", Sub("One", Menu("One", Sub("Two", deep))));
        var page = Get(Slot(Get(Slot(Root(), "One"), "submenu"), "Two"), "submenu");
        var pages = (IDictionary)Get(Model(), "pages");
        Require(pages.Contains(Get(page, "key")), "page not found after a rebuild");
    }

    static void SyncedBits()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        Create("Radial", "R").GetComponent<MacaronMenuRadial>().drives.Add(new MSDrive { target = avatar.gameObject });
        Create("Puppet", "P").GetComponent<MacaronMenuPuppet>().drives.Add(new MSDrive { target = avatar.gameObject });
        var floats = nadena.dev.ndmf.ParameterInfo.ForUI.GetParametersForObject(avatar.gameObject)
            .Where(p => p.WantSynced && p.ParameterType == AnimatorControllerParameterType.Float).Select(p => p.EffectiveName).Distinct().Count();
        Require(floats == 3, "floats counted: " + floats);
    }

    static void SnapshotSetsRenamedParameters()
    {
        NewAvatar();
        var snap = new GameObject("Snap").AddComponent<MacaronMenuSnapshot>();
        snap.transform.SetParent(avatar.transform, false);
        snap.pressParameter = "Press";
        snap.values.Add(new MSParamValue { parameter = "Hat", value = 1 });
        snap.values.Add(new MSParamValue { parameter = "Bag", value = 1 });
        var generated = new List<UnityEngine.Object>();
        var c = (AnimatorController)Call(Find("lilMCR.MenuStudio.MSAnim"), "BuildController", avatar.gameObject, generated, new List<ParameterConfig>(),
            new Dictionary<string, List<string>> { { "Hat", new List<string> { "Hat$1" } } });
        var names = c.layers.SelectMany(l => l.stateMachine.states).SelectMany(s => s.state.behaviours).OfType<VRCAvatarParameterDriver>()
            .SelectMany(d => d.parameters).Select(p => p.name).ToArray();
        Require(names.SequenceEqual(new[] { "Hat$1", "Bag" }), string.Join(",", names));
    }

    static void DriveKindStartsFromTheScene()
    {
        NewAvatar();
        var d = new MSDrive { target = avatar.gameObject, kind = MSDriveKind.LocalScale };
        d.keys.Add(new MSKey(0, new Vector4(1, 0, 0, 0)));
        d.keys.Add(new MSKey(1, Vector4.zero));
        Call(Find("lilMCR.MenuStudio.MSComponentGUI"), "ResetKeys", d);
        Require(d.keys.Count == 2 && d.keys[1].time == 1 && d.keys.All(k => (Vector3)k.value == Vector3.one), "scale keys");
    }

    static object Model(bool lilycalBuilt) => System.Activator.CreateInstance(Find("lilMCR.MenuStudio.MSModel"), All, null, new object[] { avatar, lilycalBuilt }, null);
    static object Page(string submenu) => Get(Slot(Root(), submenu), "submenu");
    static void Shows(object page, string expected, string what)
    {
        string names = string.Join(",", Slots(page).Select(s => Get(s, "name")));
        Require(names == expected, what + ": " + names + " instead of " + expected);
    }

    static GameObject Child(string name, Transform parent = null)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent != null ? parent : avatar.transform, false);
        return go;
    }

    static ModularAvatarMenuItem Item(string name, string parameter)
    {
        var item = Child(name).AddComponent<ModularAvatarMenuItem>();
        item.Control = Switch(parameter);
        return item;
    }

    static ModularAvatarObjectToggle ObjectToggle(GameObject on, GameObject target, bool active)
    {
        var reference = new AvatarObjectReference();
        reference.Set(target);
        var toggle = on.AddComponent<ModularAvatarObjectToggle>();
        toggle.Objects = new List<ToggledObject> { new ToggledObject { Object = reference, Active = active } };
        return toggle;
    }

    static AnimationClip Clip(string path, Type type, string property, float value)
    {
        var clip = new AnimationClip { name = path };
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, property), AnimationCurve.Constant(0, 1 / 60f, value));
        return clip;
    }

    static BlendTree DirectTree(string name, params (string parameter, Motion motion)[] children)
    {
        MacaronCore.EnsureFolder(Folder);
        var tree = new BlendTree { name = name, blendType = BlendTreeType.Direct };
        AssetDatabase.CreateAsset(tree, AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + name + ".asset"));
        foreach (var c in children) if (!AssetDatabase.Contains(c.motion)) AssetDatabase.AddObjectToAsset(c.motion, tree);
        tree.children = children.Select(c => new ChildMotion { motion = c.motion, directBlendParameter = c.parameter, timeScale = 1 }).ToArray();
        return tree;
    }

    // One control of a placed accessory goes to the trash: the others stay where the accessory was placed.
    static void DeleteOneControlOfAnAccessory()
    {
        NewAvatar();
        var clothes = Menu("Clothes", Switch("Shirt"));
        avatar.expressionsMenu = Menu("Main", Sub("Clothes", clothes));
        Accessory("Hat", Menu("HatMenu", Switch("One"), Switch("Two"), Switch("Three")), clothes);
        Call(Edit, "ConvertAllToObjects", avatar);
        Shows(Page("Clothes"), "Shirt,One,Two,Three", "fixture");
        Call(Edit, "Delete", Slot(Page("Clothes"), "Two"), avatar);
        Shows(Page("Clothes"), "Shirt,One,Three", "after deleting");
        Require((bool)Call(Edit, "RemovePlacement", Slot(Page("Clothes"), "One")), "placement not removed");
        Shows(Page("Clothes"), "Shirt", "after putting the accessory back");
        Require(Has(Root(), "One") && Has(Root(), "Three"), "accessory lost");
    }

    static void DirectBlendTreeTargets()
    {
        NewAvatar();
        foreach (string name in new[] { "Hat", "Shoes" }) Child(name);
        var tree = DirectTree("Toggles", ("Hat", Clip("Hat", typeof(GameObject), "m_IsActive", 1)), ("Shoes", Clip("Shoes", typeof(GameObject), "m_IsActive", 1)));
        var fx = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/FX.controller");
        fx.layers[0].stateMachine.AddState("On").motion = tree;
        avatar.customizeAnimationLayers = true;
        avatar.baseAnimationLayers = new[] { new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.FX, animatorController = fx } };
        var targets = (IEnumerable)Call(Find("lilMCR.MenuStudio.MSFx"), "TargetsOf", avatar, "Hat", 1f, false);
        string paths = string.Join(",", targets.Cast<object>().Select(t => Get(t, "path")));
        Require(paths == "Hat", "targets of Hat: " + paths);
    }

    static void ClickThroughAnAutomaticGroup()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        foreach (string name in new[] { "A", "B", "C" })
        {
            var item = Create("Toggle", name);
            item.Control.parameter = new Control.Parameter { name = "Group" };
            item.Control.value = 1;
            item.automaticValue = true;
            item.isDefault = false;
        }
        var page = Root();
        string On() => string.Join(",", Slots(page).Where(s => (bool)Call(Preview, "IsSlotOn", s, avatar)).Select(s => Get(s, "name")));
        foreach (string name in new[] { "A", "B" })
        {
            Call(Preview, "ToggleSlot", Slot(page, name), avatar);
            Require(On() == name, "after a click on " + name + " on: " + On());
        }
        Call(Preview, "ToggleSlot", Slot(page, "B"), avatar);
        Require(On() == "", "after switching off on: " + On());
        Call(Preview, "EndAll");
    }

    static void ControlsThatWorkAreNotReported()
    {
        NewAvatar();
        ObjectToggle(Item("Hat", "Head").gameObject, Child("HatMesh"), true);
        var working = new[] { Item("None", "Head"), Item("Lamp", "Lamp") };
        var idle = Item("Idle", "Unused");
        var merge = Child("Outfit").AddComponent<ModularAvatarMergeBlendTree>();
        merge.Motion = DirectTree("Merged", ("Lamp", Clip("HatMesh", typeof(GameObject), "m_IsActive", 1)));
        var report = Call(Find("lilMCR.MenuStudio.MSDoctor"), "Analyze", avatar, Model(), true);
        var reported = ((IEnumerable)Get(report, "issues")).Cast<object>().Select(i => (UnityEngine.Object)Get(i, "context")).ToList();
        foreach (var item in working) Require(!reported.Contains(item), item.name + " is reported");
        Require(reported.Contains(idle), "a control without an effect is not reported");
    }

    // The motion's always-on parameter is declared elsewhere; the material keeps its own value for the rest of a weight.
    static void MergeMotionPreview()
    {
        NewAvatar();
        MacaronCore.EnsureFolder(Folder);
        var material = new Material(Shader.Find("Standard"));
        material.SetFloat("_Glossiness", 1);
        material.color = new Color(.1f, .2f, .3f, 1);
        AssetDatabase.CreateAsset(material, Folder + "/Shine.mat");
        var mesh = Child("Mesh").AddComponent<MeshRenderer>();
        mesh.sharedMaterial = material;
        var outfit = Child("Outfit");
        outfit.SetActive(false);
        var inner = DirectTree("Inner", ("Shine", Clip("Mesh", typeof(MeshRenderer), "material._Glossiness", 0)));
        var merge = outfit.AddComponent<ModularAvatarMergeBlendTree>();
        merge.Motion = DirectTree("Outer", ("One", inner));
        merge.PathMode = MergeAnimatorPathMode.Absolute;
        outfit.AddComponent<ModularAvatarParameters>().parameters = new List<ParameterConfig> { new ParameterConfig { nameOrPrefix = "One", defaultValue = 1, syncType = ParameterSyncType.NotSynced } };

        Call(Preview, "SetFxParam", avatar, "Shine", .5f);
        var block = new MaterialPropertyBlock();
        mesh.GetPropertyBlock(block);
        Require(Mathf.Abs(block.GetFloat("_Glossiness") - .5f) < .001f, "previewed value: " + block.GetFloat("_Glossiness"));
        Call(Preview, "EndAll");
        float green = (float)Call(Preview, "ReadCurrentCurveValue", mesh.transform, EditorCurveBinding.FloatCurve("Mesh", typeof(MeshRenderer), "material._Color.g"));
        Require(Mathf.Abs(green - .2f) < .001f, "colour channel: " + green);
    }

    static void SnapshotOfAnInvertedToggle()
    {
        NewAvatar();
        var hat = Child("Hat");
        var item = Item("HideHat", "HideHat");
        ObjectToggle(item.gameObject, hat, false).Inverted = true;
        var gui = Find("lilMCR.MenuStudio.MSComponentGUI");
        Require((bool)Call(gui, "IsOnNow", item, avatar, "HideHat"), "visible hat: stored as off");
        hat.SetActive(false);
        Require(!(bool)Call(gui, "IsOnNow", item, avatar, "HideHat"), "hidden hat: stored as on");
    }

    static void IconOfHiddenClothing()
    {
        NewAvatar();
        var coat = Child("Coat");
        coat.AddComponent<MeshRenderer>();
        Child("Button", coat.transform).AddComponent<MeshRenderer>();
        var hood = Child("Hood", coat.transform);
        hood.AddComponent<MeshRenderer>();
        hood.SetActive(false);
        foreach (bool active in new[] { true, false })
        {
            coat.SetActive(active);
            var seen = (Renderer[])Call(Find("lilMCR.MenuStudio.MSIcons"), "VisibleRenderers", coat);
            string names = string.Join(",", seen.Select(r => r.name));
            Require(names == "Coat,Button", "coat active=" + active + ": " + names);
        }
    }

    static Type Installed(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);
    static void Put(object target, string field, object value) => target.GetType().GetField(field, All).SetValue(target, value);

    static void Fury(string feature, params (string field, object value)[] values)
    {
        object content = System.Activator.CreateInstance(Installed("VF.Model.Feature." + feature), true);
        foreach (var v in values) Put(content, v.field, v.value);
        Put(Child(feature).AddComponent(Installed("VF.Model.VRCFury")), "content", content);
    }

    // The page order of a real VRCFury build. Needs VRCFury.
    static void VrcFuryMenuOrder()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        avatar.expressionsMenu = Menu("Main", Switch("Own"));
        Fury("Toggle", ("name", "Wear"));
        object entry = System.Activator.CreateInstance(Installed("VF.Model.Feature.FullController+MenuEntry"), true);
        object reference = System.Activator.CreateInstance(Installed("VF.Model.GuidMenu"), true);
        Put(reference, "objRef", Menu("Prop", Sub("First", Menu("First", Sub("Second", Menu("Second", Switch("Deep")))))));
        Put(entry, "menu", reference);
        var entries = (IList)System.Activator.CreateInstance(typeof(List<>).MakeGenericType(entry.GetType()));
        entries.Add(entry);
        Fury("FullController", ("menus", entries));
        Child("Plug").AddComponent(Installed("VF.Component.VRCFuryHapticPlug"));
        Shows(Root(), "Own,Wear,First", "a plug alone makes no menu");
        Shows(Get(Slot(Page("First"), "Second"), "submenu"), "Deep", "a submenu of a submenu");

        var socket = Child("Socket").AddComponent(Installed("VF.Component.VRCFuryHapticSocket"));
        Put(socket, "name", "Lap");
        Shows(Root(), "Own,SPS,Wear,First", "with a socket");
        var sps = Slots(Page("SPS")).Select(s => (string)Get(s, "name")).ToList();
        Require(sps.Take(2).SequenceEqual(new[] { "Auto", "Lap" }), "SPS page: " + string.Join(",", sps));
        var options = Installed("VF.Model.Feature.SpsOptions");
        if (options.GetField("legacyModeAvailable", All) != null && (bool)Get(System.Activator.CreateInstance(options, true), "legacyModeAvailable"))
            Require(sps.Last() == "Legacy Mode", "SPS page: " + string.Join(",", sps));
        Put(socket, "enableAuto", false);
        Require(!Has(Page("SPS"), "Auto"), "Auto without an automatic socket");
    }

    static void VrcFuryRulesHitEveryMatch()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        avatar.expressionsMenu = Menu("Main", Switch("A"), Switch("B"), Switch("C"), Switch("D"));
        foreach (string path in new[] { "Clothes/Hat", "Clothes/Hat", "Clothes/Shoes" }) Fury("Toggle", ("name", path));
        Shows(Page("Clothes"), "Hat,Hat,Shoes", "fixture");
        Fury("MoveMenuItem", ("fromPath", "Clothes/Hat"), ("toPath", ""));
        Shows(Page("Clothes"), "Shoes", "after hiding Hat");
        Fury("MoveMenuItem", ("fromPath", "Clothes"), ("toPath", ""));
        Fury("ReorderMenuItem", ("path", "A"), ("position", -1));
        Shows(Root(), "B,C,A,D", "second to last");
    }

    // lilycalInventory's controls join the avatar's menu in hierarchy order, before the accessories. Needs lilycalInventory.
    static void LilycalMenuOrder()
    {
        const string Types = "jp.lilxyzw.lilycalinventory.runtime.";
        if (Installed(Types + "MenuBaseComponent") == null) { Debug.Log("MENU SKIP lilycalInventory is not installed"); return; }
        NewAvatar();
        avatar.expressionsMenu = Menu("Main", Switch("Own"));
        Accessory("Hat", Menu("HatMenu", Switch("HatOn")), null);
        Child("Glasses").AddComponent(Installed(Types + "Prop"));
        var folder = Child("Folder");
        folder.AddComponent(Installed(Types + "MenuFolder"));
        Child("Ring", folder.transform).AddComponent(Installed(Types + "Prop"));
        Shows(Root(), "Own,Glasses,Folder,HatOn", "props and folders");
        Child("Dress").AddComponent(Installed(Types + "AutoDresser"));
        Shows(Root(), "Own,AutoDresser,Glasses,Folder,HatOn", "with a dresser");
        Shows(Get(Model(true), "root"), "Own,HatOn", "during a build, when they are in the menu asset already");
    }

    static readonly Action[] OpenSceneChecks = { DeleteOneControlOfAnAccessory, DirectBlendTreeTargets, ClickThroughAnAutomaticGroup, ControlsThatWorkAreNotReported,
        MergeMotionPreview, SnapshotOfAnInvertedToggle, IconOfHiddenClothing, VrcFuryMenuOrder, VrcFuryRulesHitEveryMatch, LilycalMenuOrder };

    /// <summary>For an open editor: only the checks that leave the open scene alone. Returns the report.</summary>
    public static string RunOpenScene()
    {
        var log = new System.Text.StringBuilder();
        int failed = 0;
        keepScene = true;
        avatar = null;
        try
        {
            foreach (var check in OpenSceneChecks)
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                try { check(); log.AppendLine("MENU PASS " + check.Method.Name); }
                catch (Exception e) { failed++; log.AppendLine("MENU FAIL " + check.Method.Name + " " + e.GetBaseException()); }
                finally
                {
                    Call(Preview, "EndAll");
                    Undo.RevertAllDownToGroup(group);
                    if (avatar != null) UnityEngine.Object.DestroyImmediate(avatar.gameObject);
                    AssetDatabase.DeleteAsset(Folder);
                }
            }
        }
        finally { keepScene = false; }
        return log.Append("MENU RESULT failed=" + failed).ToString();
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { AccessoryInAConvertedSubmenu, AppendedMenuThatMaIgnores, AccessoryIntoItsOwnSubmenu, DuplicateToggles, EditDuringPreview,
            OpenPageSurvivesRebuild, SyncedBits, SnapshotSetsRenamedParameters, DriveKindStartsFromTheScene }.Concat(OpenSceneChecks))
        {
            try { test(); Debug.Log("MENU PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("MENU FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log($"MENU RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
