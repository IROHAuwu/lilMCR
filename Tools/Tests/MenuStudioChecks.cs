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

    static void Fury(string feature, params (string field, object value)[] values) => FuryOn(Child(feature), feature, values);

    static Component FuryOn(GameObject go, string feature, params (string field, object value)[] values)
    {
        object content = System.Activator.CreateInstance(Installed("VF.Model.Feature." + feature), true);
        foreach (var v in values) Put(content, v.field, v.value);
        var component = go.AddComponent(Installed("VF.Model.VRCFury"));
        Put(component, "content", content);
        return component;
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

    static ModularAvatarMenuItem Tool(string name, Transform parent, Control control)
    {
        var item = Child(name, parent).AddComponent<ModularAvatarMenuItem>();
        control.name = item.label = "Tool " + name;   // as the Light Adjuster writes its items
        item.Control = control;
        item.MenuSource = SubmenuSource.Children;
        return item;
    }

    static ModularAvatarMenuItem ToolMenu()
    {
        var root = Tool("lilMCR", null, Sub("", null));
        root.gameObject.AddComponent<ModularAvatarMenuInstaller>();
        return root;
    }

    // The menu shows the new name; an object that something finds by its name keeps it.
    static void RenameKeepsPaths()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        var tools = ToolMenu();
        var shadow = Tool("lilMCR_WorldShadow", tools.transform, Sub("", null));
        var row = Tool("Brightness", shadow.transform, Switch("Brightness"));
        var hat = Item("Hat", "Hat");
        hat.gameObject.AddComponent<MeshRenderer>();
        var lamp = Item("Lamp", "Lamp");
        lamp.gameObject.AddComponent<Light>();
        var animated = Item("Animated", "Animated");
        var beside = Item("Beside", "Beside");
        MacaronCore.EnsureFolder(Folder);
        var fx = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Paths.controller");
        fx.layers[0].stateMachine.AddState("On").motion = DirectTree("Paths", ("Animated", Clip("Animated/Deep", typeof(GameObject), "m_IsActive", 1)));
        avatar.customizeAnimationLayers = true;
        avatar.baseAnimationLayers = new[] { new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.FX, animatorController = fx } };

        foreach (var item in new[] { tools, shadow, row, hat, lamp, animated })
        {
            string before = item.name;
            Call(Edit, "Rename", item, "New " + before);
            Require(item.name == before && item.label == "New " + before, before + " became " + item.name + " / " + item.label);
        }
        Call(Edit, "Rename", beside, "Hat");
        Require(beside.name == "Beside" && beside.label == "Hat", "took the name of the object next to it");
        Call(Edit, "Rename", shadow, "");
        Require(shadow.name == "lilMCR_WorldShadow" && shadow.label == " ", "an empty name");
        Require(Has(Root(), "New lilMCR"), "the menu does not show the new name");

        var plain = Create("Toggle", "Plain");
        Call(Edit, "Rename", plain, "Coat");
        Require(plain.name == "Coat" && plain.label == "", "a toggle of its own: " + plain.name + " / " + plain.label);
        Call(Edit, "Rename", plain, "<b>Boots</b>");
        Require(plain.name == "Boots" && plain.label == "<b>Boots</b>", "a styled toggle: " + plain.name + " / " + plain.label);
    }

    static void ToolsStayInTheirMenu()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        var folder = Create("SubMenu", "Folder");
        var tools = ToolMenu();
        var master = Tool("lilMCR_MasterSwitch", tools.transform, Switch("Master"));
        var adjuster = Tool("lilMCR_LightAdjuster", tools.transform, Sub("", null));
        Tool("Brightness", adjuster.transform, Switch("Brightness"));
        object Own(ModularAvatarMenuItem item) => Slot(Page("Tool lilMCR"), item.label);

        Require(!(bool)Call(Edit, "Move", Own(adjuster), Page("Folder"), int.MaxValue, avatar) && adjuster.transform.parent == tools.transform, "adjuster moved");
        Require(!(bool)Call(Edit, "Move", Own(master), Root(), 0, avatar) && master.transform.parent == tools.transform, "master switch moved");
        Require(Call(Edit, "Group", Own(adjuster), Own(master), Page("Tool lilMCR"), 0, "New", avatar) == null && tools.transform.childCount == 2, "grouped");
        Require(!(bool)Call(Edit, "MergeSubmenus", Slot(Root(), "Tool lilMCR"), Slot(Root(), "Folder")), "container emptied");
        Require(!(bool)Call(Edit, "MergeSubmenus", Own(adjuster), Slot(Root(), "Folder")) && adjuster != null, "adjuster emptied");
        Require((bool)Call(Edit, "Move", Own(adjuster), Page("Tool lilMCR"), 0, avatar) && adjuster.transform.GetSiblingIndex() == 0, "order in its own menu");
        Require((bool)Call(Edit, "Move", Slot(Page("Tool lilMCR"), master.label), Page("Tool lilMCR"), 0, avatar) && folder != null, "order of the switch");
    }

    static void EditorOnlyIsNotUploaded()
    {
        NewAvatar();
        Accessory("Hat", Menu("HatMenu", Switch("HatOn")), null);
        var outfit = Child("Outfit");
        Accessory("Bag", Menu("BagMenu", Switch("BagOn")), null).transform.SetParent(outfit.transform, false);
        var cycle = Child("Cycle", outfit.transform).AddComponent<MacaronMenuCycle>();
        cycle.parameter = "Step";
        cycle.stateNames = new List<string> { "1", "2" };
        int Bits() => (int)Get(Call(Find("lilMCR.MenuStudio.MSDoctor"), "Analyze", avatar, Model(), true), "bitsUsed");
        int Print() => (int)Call(Find("lilMCR.MenuStudio.MSModel"), "ComputeHierarchyFingerprint", avatar);
        Shows(Root(), "HatOn,BagOn", "fixture");
        Require(Bits() == 8, "fixture bits: " + Bits());
        int before = Print();
        outfit.tag = "EditorOnly";
        Require(Print() != before, "the window does not notice the tag");
        Shows(Root(), "HatOn", "with an EditorOnly outfit");
        Require(Bits() == 0, "bits: " + Bits());
    }

    // Siblings of one name and a '/' in a name: the build copy gets every previewed default back on the right object.
    static void PreviewLeavesTheBuildCopy()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        var unused = Create("Toggle", "A");
        var first = Create("Toggle", "A");
        var second = Create("Toggle", "A");
        var slash = Create("Toggle", "A");
        slash.name = "Hat/Cap";
        unused.tag = "EditorOnly";
        first.isDefault = true;
        Call(Preview, "SetToggle", second, true, avatar);
        Call(Preview, "SetToggle", slash, true, avatar);
        foreach (bool stripped in new[] { false, true })
        {
            var copy = UnityEngine.Object.Instantiate(avatar.gameObject);
            try
            {
                Transform Copied(int i) => copy.GetComponentsInChildren<ModularAvatarMenuItem>(true)[i].transform;
                if (stripped) UnityEngine.Object.DestroyImmediate(Copied(0).gameObject);
                int skip = stripped ? 0 : 1;
                foreach (var type in new[] { Preview, Find("lilMCR.EdgeFade.EdgeFadeWindow") })
                    foreach (var (item, at) in new[] { (first, 0), (second, 1), (slash, 2) })
                        Require((Transform)Call(type, "Counterpart", avatar.transform, item.transform, copy.transform) == Copied(at + skip), type.Name + ": wrong object for " + item.name + " " + at);
                Call(Preview, "RestoreOnBuild", copy);
                string defaults = string.Join(",", copy.GetComponentsInChildren<ModularAvatarMenuItem>(true).Skip(skip).Select(i => i.isDefault));
                Require(defaults == "True,False,False", "uploaded defaults: " + defaults);
            }
            finally { UnityEngine.Object.DestroyImmediate(copy); }
        }
        Call(Preview, "EndAll");
    }

    // Two avatars with the same menu paths: previewing one must not change the upload of the other.
    static void PreviewLeavesOtherAvatars()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        var item = Create("Toggle", "A");
        var made = new List<GameObject>();
        try
        {
            var other = UnityEngine.Object.Instantiate(avatar.gameObject); made.Add(other);
            other.name = "OtherMenuCheck";
            other.GetComponentsInChildren<ModularAvatarMenuItem>(true).Single(i => i.name == "A").isDefault = true;
            Call(Preview, "SetToggle", item, true, avatar);
            foreach (var (source, name, expected) in new[] { (avatar.gameObject, "MenuCheck(Clone)", false), (avatar.gameObject, "VRCF Test Copy for MenuCheck", false),
                (other, "OtherMenuCheck(Clone)", true), (other, "VRCF Test Copy for OtherMenuCheck", true), (other, "Renamed", true) })
            {
                var copy = UnityEngine.Object.Instantiate(source); made.Add(copy);
                copy.name = name;
                Call(Preview, "RestoreOnBuild", copy);
                Require(copy.GetComponentsInChildren<ModularAvatarMenuItem>(true).Single(i => i.name == "A").isDefault == expected, name + ": uploaded default " + !expected);
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }
        finally
        {
            Call(Preview, "EndAll");
            foreach (var go in made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
        }
    }

    static void MiddleStepOfABlendTree()
    {
        NewAvatar();
        MacaronCore.EnsureFolder(Folder);
        var mesh = Child("Mesh").AddComponent<MeshRenderer>();
        var materials = new Material[3];
        var clips = new AnimationClip[3];
        for (int i = 0; i < 3; i++)
        {
            materials[i] = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(materials[i], Folder + "/Look" + i + ".mat");
            clips[i] = new AnimationClip { name = "Look" + i };
            AnimationUtility.SetObjectReferenceCurve(clips[i], EditorCurveBinding.PPtrCurve("Mesh", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                new[] { new ObjectReferenceKeyframe { time = 0, value = materials[i] } });
        }
        mesh.sharedMaterial = materials[0];
        var tree = DirectTree("Looks", clips.Select(c => ("Look", (Motion)c)).ToArray());
        tree.blendType = BlendTreeType.Simple1D;
        tree.useAutomaticThresholds = false;
        tree.blendParameter = "Look";
        tree.children = clips.Select((c, i) => new ChildMotion { motion = c, threshold = i, timeScale = 1 }).ToArray();
        var fx = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Looks.controller");
        fx.AddParameter("Look", AnimatorControllerParameterType.Float);
        fx.layers[0].stateMachine.AddState("Look").motion = tree;
        avatar.customizeAnimationLayers = true;
        avatar.baseAnimationLayers = new[] { new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.FX, animatorController = fx } };
        foreach (int step in new[] { 2, 1 })
        {
            Call(Preview, "SetFxParam", avatar, "Look", (float)step);
            Require(mesh.sharedMaterial == materials[step], "step " + step + " shows " + mesh.sharedMaterial.name);
        }
        Call(Preview, "EndAll");
        Require(mesh.sharedMaterial == materials[0], "not restored");
    }

    // MA splits a long page before VRCFury adds to it.
    static void VrcFuryAfterALongPage()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        for (int i = 1; i <= 8; i++) Create("Toggle", "M" + i);
        Create("SubMenu", "Clothes");
        Fury("MoveMenuItem", ("fromPath", "Nothing"), ("toPath", "Else"));
        Shows(Root(), "M1,M2,M3,M4,M5,M6,M7,M8,Clothes", "VRCFury adds nothing");
        Fury("Toggle", ("name", "A"));
        Fury("Toggle", ("name", "Clothes/Hat"));
        Shows(Root(), "M1,M2,M3,M4,M5,M6,M7,More,A,Clothes", "root page");
        Shows(Page("More"), "M8,Clothes", "second page");
        Shows(Page("Clothes"), "Hat", "VRCFury's own folder");

        // Both pages show children of one object.
        object more = Page("More");
        Require((bool)Call(Edit, "Move", Slot(Get(more, "parent"), "M3"), more, 0, avatar), "M3 to More");
        Shows(Root(), "M1,M2,M4,M5,M6,M7,M8,More,A,Clothes", "root page without M3");
        Shows(Page("More"), "M3,Clothes", "second page with M3");
        more = Page("More");
        Require((bool)Call(Edit, "Move", Slot(more, "M3"), Get(more, "parent"), int.MaxValue, avatar), "M3 back");
        Shows(Root(), "M1,M2,M4,M5,M6,M7,M3,More,A,Clothes", "root page with M3");
        object root = Root();
        Require((bool)Call(Edit, "Move", Slot(root, "M1"), root, 7, avatar), "M1 to the end of its page");
        Shows(Root(), "M2,M4,M5,M6,M7,M3,M1,More,A,Clothes", "root page with M1 last");

        var window = ScriptableObject.CreateInstance(Find("lilMCR.MenuStudio.MenuStudioWindow"));
        try
        {
            Put(window, "avatar", avatar);
            window.GetType().GetMethod("Rebuild", All).Invoke(window, null);
            window.GetType().GetMethod("Create", All).Invoke(window, new[] { Enum.Parse(Kind, "Toggle"), "New" });
            Require(Get(window, "selected") != null && (string)Get(Get(window, "selected"), "name") == "New", "the new control is not selected");
            Require(Slots(Get(window, "page")).Contains(Get(window, "selected")), "the page of the new control is not shown");
        }
        finally { UnityEngine.Object.DestroyImmediate(window); }
    }

    static object Inside(object page, string submenu) => Get(Slot(page, submenu), "submenu");

    // An accessory goes to the other page as a whole, also past a control VRCFury put in front of "More".
    static void AccessoryOnALongVrcFuryPage()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        for (int i = 1; i <= 7; i++) Create("Toggle", "M" + i);
        Accessory("Hat", Menu("HatMenu", Switch("H1"), Switch("H2")), null);
        object root = Root();
        Require((bool)Call(Edit, "Move", Slot(root, "H1"), root, 0, avatar), "accessory to the front");
        Fury("Toggle", ("name", "A"));
        Shows(Root(), "H1,H2,M1,M2,M3,M4,M5,More,A", "fixture");
        object more = Page("More");
        Require((bool)Call(Edit, "Move", Slot(Get(more, "parent"), "H1"), more, 0, avatar), "accessory to More");
        Shows(Root(), "M1,M2,M3,M4,M5,M6,M7,More,A", "root page without the accessory");
        Shows(Page("More"), "H1,H2", "second page with the accessory");
        more = Page("More");
        Require((bool)Call(Edit, "Move", Slot(more, "H2"), Get(more, "parent"), int.MaxValue, avatar), "accessory back");
        Shows(Root(), "M1,M2,M3,M4,M5,H1,H2,More,A", "root page with the accessory");

        FuryOn(avatar.gameObject, "ReorderMenuItem", ("path", "A"), ("position", 7));
        Shows(Root(), "M1,M2,M3,M4,M5,H1,H2,A,More", "A in front of More");
        more = Page("More");
        Require((bool)Call(Edit, "Move", Slot(more, "M7"), Get(more, "parent"), int.MaxValue, avatar), "M7 back");
        Shows(Root(), "M1,M2,M3,M4,M5,M7,H1,A,More", "root page with M7");
    }

    // Pages that exist only in the window: a drop on More or Previous, and a new control behind More.
    static void WheelPagesOfALongMenu()
    {
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        for (int i = 1; i <= 8; i++) Create("Toggle", "T" + i);
        var window = ScriptableObject.CreateInstance(Find("lilMCR.MenuStudio.MenuStudioWindow"));
        void Run(string method, params object[] args) => window.GetType().GetMethod(method, All).Invoke(window, args);
        try
        {
            Put(window, "avatar", avatar);
            Run("Rebuild");
            Run("Create", Enum.Parse(Kind, "Toggle"), "New");
            Require((int)Get(window, "split") == 1, "the wheel does not show the new control");
            object page = Get(window, "page");
            Run("Drop", Slot(page, "T8"), null, 7, 0, false, 0);
            Shows(Root(), "T1,T2,T3,T4,T5,T6,T8,T7,New", "T8 on Previous");
            Run("Rebuild");
            page = Get(window, "page");
            var first = ((IList)page.GetType().GetMethod("SplitPages", Type.EmptyTypes).Invoke(page, null))[0];
            Run("Drop", Slot(page, "T1"), first, 0, 8, false, 0);
            Shows(Root(), "T2,T3,T4,T5,T6,T8,T7,T1,New", "T1 on More");
        }
        finally { UnityEngine.Object.DestroyImmediate(window); }
    }

    // Needs lilycalInventory and VRCFury.
    static void LilycalOnALongVrcFuryPage()
    {
        var prop = Installed("jp.lilxyzw.lilycalinventory.runtime.Prop");
        if (prop == null || Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP lilycalInventory or VRCFury is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        for (int i = 1; i <= 8; i++) Create("Toggle", "M" + i);
        Child("Glasses").AddComponent(prop);
        Fury("Toggle", ("name", "A"));
        Shows(Root(), "Glasses,M1,M2,M3,M4,M5,M6,More,A", "fixture");
        foreach (string step in new[] { "a new menu object", "its menu object" })
        {
            object more = Page("More");
            Require((bool)Call(Edit, "Move", Slot(Get(more, "parent"), "Glasses"), more, 0, avatar), "to More with " + step);
            Shows(Root(), "M1,M2,M3,M4,M5,M6,M7,More,A", "root page with " + step);
            Shows(Page("More"), "Glasses,M8", "second page with " + step);
            more = Page("More");
            Require((bool)Call(Edit, "Move", Slot(more, "Glasses"), Get(more, "parent"), int.MaxValue, avatar), "back with " + step);
            Shows(Root(), "M1,M2,M3,M4,M5,M6,Glasses,More,A", "root page after the way back with " + step);
        }
    }

    static int FuryComponents() => avatar.GetComponentsInChildren(Installed("VF.Model.VRCFury"), true).Length;

    // Only its path puts a VRCFury toggle into an MA folder.
    static void VrcFuryTogglesStayInTheirFolder()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        Create("Toggle", "Own");
        foreach (string name in new[] { "Hat", "Shoes", "Coat", "Boots" }) Fury("Toggle", ("name", name));
        object root = Root();
        Require(Call(Edit, "Group", Slot(root, "Shoes"), Slot(root, "Hat"), root, 1, "New", avatar) != null, "not grouped");
        root = Root();
        Require(Call(Edit, "Group", Slot(root, "Boots"), Slot(root, "Coat"), root, 2, "New", avatar) != null, "not grouped again");
        Shows(Root(), "Own,New,New 2", "two folders");
        Shows(Page("New"), "Hat,Shoes", "first folder");
        Shows(Page("New 2"), "Coat,Boots", "second folder");

        Undo.IncrementCurrentGroup();
        Call(Edit, "RenameSlot", Slot(Root(), "New"), "Clothes", avatar);
        Shows(Root(), "Own,Clothes,New 2", "after renaming");
        Shows(Page("Clothes"), "Hat,Shoes", "renamed folder");
        Undo.IncrementCurrentGroup();
        root = Root();
        Require((bool)Call(Edit, "Move", Slot(root, "Clothes"), Inside(root, "New 2"), int.MaxValue, avatar), "not moved");
        Shows(Root(), "Own,New 2", "after moving");
        Shows(Page("New 2"), "Clothes,Coat,Boots", "outer folder");
        Shows(Inside(Page("New 2"), "Clothes"), "Hat,Shoes", "moved folder");
        Undo.PerformUndo();
        Shows(Root(), "Own,Clothes,New 2", "undo of the move");
        Shows(Page("Clothes"), "Hat,Shoes", "folder after the undo");
        root = Root();
        Undo.IncrementCurrentGroup();
        Require((bool)Call(Edit, "MergeSubmenus", Slot(root, "Clothes"), Slot(root, "New 2")), "not merged");
        Shows(Root(), "Own,New 2", "after merging");
        Shows(Page("New 2"), "Hat,Shoes,Coat,Boots", "merged folder");
        Undo.IncrementCurrentGroup();
        Call(Edit, "Delete", Slot(Root(), "New 2"), avatar);
        Shows(Root(), "Own", "after deleting");
        Require(FuryComponents() == 0, "toggles left: " + FuryComponents());
        Undo.PerformUndo();
        Shows(Page("New 2"), "Hat,Shoes,Coat,Boots", "undo of the deletion");
    }

    // VRCFury finds a folder behind "More" only by a path through it.
    static void VrcFuryTogglesFollowBehindMore()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        Create("SubMenu", "First");
        for (int i = 1; i <= 6; i++) Create("Toggle", "M" + i);
        Create("SubMenu", "Last");
        Fury("Toggle", ("name", "First/Hat"));
        Fury("Toggle", ("name", "Last/Coat"));
        Shows(Root(), "First,M1,M2,M3,M4,M5,M6,Last", "fixture");
        Create("Toggle", "M7");
        Create("SubMenu", "Empty");
        Shows(Page("Last"), "Coat", "folder that went behind More");
        object root = Root();
        Require((bool)Call(Edit, "Move", Slot(Inside(root, "First"), "Hat"), Inside(root, "Empty"), int.MaxValue, avatar), "not moved");
        Shows(Root(), "First,M1,M2,M3,M4,M5,M6,Last,M7,Empty", "root page");
        Shows(Page("Empty"), "Hat", "folder behind More");
        Call(Edit, "Delete", Slot(Root(), "M1"), avatar);
        Shows(Root(), "First,M2,M3,M4,M5,M6,Last,M7,Empty", "root page with Last in front of More");
        Shows(Page("Last"), "Coat", "folder that came back");
        Shows(Page("Empty"), "Hat", "folder that is still behind More");
    }

    // The controls of a menu asset keep their path, so a rule of the avatar has to bring them along.
    static void VrcFuryMenuAssetStaysInItsFolder()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        Create("SubMenu", "Props");
        object entry = System.Activator.CreateInstance(Installed("VF.Model.Feature.FullController+MenuEntry"), true);
        object reference = System.Activator.CreateInstance(Installed("VF.Model.GuidMenu"), true);
        Put(reference, "objRef", Menu("Lamps", Switch("Lamp")));
        Put(entry, "menu", reference);
        Put(entry, "prefix", "Props");
        var entries = (IList)System.Activator.CreateInstance(typeof(List<>).MakeGenericType(entry.GetType()));
        entries.Add(entry);
        Fury("FullController", ("menus", entries));
        Shows(Page("Props"), "Lamp", "fixture");
        foreach (string name in new[] { "Things", "Stuff", "Props" })
        {
            Call(Edit, "RenameSlot", Slots(Root())[0], name, avatar);
            Shows(Root(), name, "renamed to " + name);
            Shows(Page(name), "Lamp", "in " + name);
            Require(FuryComponents() == (name == "Props" ? 1 : 2), "rules for " + name + ": " + (FuryComponents() - 1));
        }
        Require((int)Call(Find("lilMCR.MenuStudio.MSVrcFury"), "CountUndeletable", Page("Props")) == 1, "the question does not say that it is only hidden");
        Call(Edit, "Delete", Slot(Root(), "Props"), avatar);
        Shows(Root(), "", "after deleting");
    }

    static void TwoVrcFuryTogglesOfOnePath()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        foreach (int i in new[] { 1, 2 }) Fury("Toggle", ("name", "Clothes/Hat"));
        var rule = FuryOn(avatar.gameObject, "MoveMenuItem", ("fromPath", "Clothes/Hat"), ("toPath", "Hats/Hat"));
        Shows(Page("Hats"), "Hat,Hat", "fixture");

        var window = ScriptableObject.CreateInstance(Find("lilMCR.MenuStudio.MenuStudioWindow"));
        try
        {
            var second = Slots(Page("Hats"))[1];
            Put(window, "avatar", avatar);
            Put(window, "page", Page("Hats"));
            Put(window, "selected", second);
            window.GetType().GetMethod("Rebuild", All).Invoke(window, null);
            object selected = Get(window, "selected");
            Require(selected != null && selected != second && (Component)Get(selected, "vfComponent") == (Component)Get(second, "vfComponent"), "the selection went to the other toggle");
        }
        finally { UnityEngine.Object.DestroyImmediate(window); }

        Call(Edit, "Delete", Slots(Page("Hats"))[0], avatar);
        Require(rule != null, "the other toggle lost its rule");
        Shows(Page("Hats"), "Hat", "after deleting one");
        Call(Edit, "Delete", Slots(Page("Hats"))[0], avatar);
        Require(rule == null, "a rule without a toggle was left");
    }

    // Icon and order rules go by path. A renamed toggle takes them along, the other one of that path keeps them.
    static void RenameOneOfTwoVrcFuryToggles()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        MacaronCore.EnsureFolder(Folder);
        var icon = new Texture2D(4, 4);
        AssetDatabase.CreateAsset(icon, Folder + "/Icon.asset");
        foreach (string name in new[] { "Clothes/Hat", "Clothes/Hat", "Clothes/Shoes" }) Fury("Toggle", ("name", name));
        object reference = System.Activator.CreateInstance(Installed("VF.Model.GuidTexture2d"), true);
        Put(reference, "objRef", icon);
        FuryOn(avatar.gameObject, "SetIcon", ("path", "Clothes/Hat"), ("icon", reference));
        FuryOn(avatar.gameObject, "ReorderMenuItem", ("path", "Clothes/Hat"), ("position", 0));
        string Rules(string feature) => string.Join(",", avatar.GetComponents(Installed("VF.Model.VRCFury")).Select(c => Get(c, "content"))
            .Where(f => f != null && f.GetType().Name == feature).Select(f => (string)Get(f, "path")).OrderBy(p => p, StringComparer.Ordinal));
        void Rename(string from, string to)
        {
            Require((bool)Call(Find("lilMCR.MenuStudio.MSVrcFury"), "RenameToggle", Slot(Page("Clothes"), from), to), "not renamed");
            foreach (var s in Slots(Page("Clothes"))) Require((Texture2D)Get(s, "icon") == ((string)Get(s, "name") == "Shoes" ? null : icon), "icon of " + Get(s, "name") + " after " + from + " -> " + to);
        }
        Rename("Hat", "Cap");
        Require(Rules("SetIcon") == "Clothes/Cap,Clothes/Hat" && Rules("ReorderMenuItem") == "Clothes/Cap,Clothes/Hat", "rules: " + Rules("SetIcon") + " / " + Rules("ReorderMenuItem"));
        Rename("Hat", "Bow");
        Require(Rules("SetIcon") == "Clothes/Bow,Clothes/Cap" && Rules("ReorderMenuItem") == "Clothes/Bow,Clothes/Cap", "rules at the end: " + Rules("SetIcon") + " / " + Rules("ReorderMenuItem"));
    }

    // Icon and order rules follow a folder and the folders inside it: each stays one rule, in its place among the others.
    static void VrcFuryRulesFollowNestedFolders()
    {
        if (Installed("VF.Model.VRCFury") == null) { Debug.Log("MENU SKIP VRCFury is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        MacaronCore.EnsureFolder(Folder);
        Texture2D NewIcon(string name)
        {
            var t = new Texture2D(4, 4);
            AssetDatabase.CreateAsset(t, Folder + "/" + name + ".asset");
            return t;
        }
        Texture2D icon = NewIcon("Icon"), other = NewIcon("Other");
        Create("SubMenu", "A");
        Create("SubMenu", "Sub");
        object root = Root();
        Require((bool)Call(Edit, "Move", Slot(root, "Sub"), Inside(root, "A"), 0, avatar), "folder not nested");
        foreach (string path in new[] { "A/T", "A/T", "A/Sub/X", "A/Sub/Y", "A/Sub/Z" }) Fury("Toggle", ("name", path));
        void Icon(string path, Texture2D texture)
        {
            object reference = System.Activator.CreateInstance(Installed("VF.Model.GuidTexture2d"), true);
            Put(reference, "objRef", texture);
            FuryOn(avatar.gameObject, "SetIcon", ("path", path), ("icon", reference));
        }
        Icon("A/T", icon);
        Icon("A/Sub/X", icon);
        FuryOn(avatar.gameObject, "ReorderMenuItem", ("path", "A/Sub/Y"), ("position", 0));
        FuryOn(avatar.gameObject, "ReorderMenuItem", ("path", "A/Sub/Z"), ("position", 0));
        void Check(string name)
        {
            Require(FuryComponents() == 9, name + ": " + (FuryComponents() - 5) + " rules instead of 4");
            Shows(Page(name), "Sub,T,T", name);
            Shows(Inside(Page(name), "Sub"), "Z,Y,X", name + "/Sub");
            Require(Slots(Page(name)).Skip(1).All(s => (Texture2D)Get(s, "icon") == icon), "icons of " + name);
            Require((Texture2D)Get(Slot(Inside(Page(name), "Sub"), "X"), "icon") == icon, "icon in " + name + "/Sub");
        }
        Check("A");
        string last = "A";
        foreach (string name in new[] { "B", "C", "A" })
        {
            Undo.IncrementCurrentGroup();
            Require((bool)Call(Edit, "RenameSlot", Slot(Root(), last), name, avatar), "not renamed");
            Check(last = name);
        }
        Undo.PerformUndo();
        Check("C");
        Create("SubMenu", "Target");
        root = Root();
        Require((bool)Call(Edit, "MergeSubmenus", Slot(root, "C"), Slot(root, "Target")), "not merged");
        Check("Target");

        // Two rules of one path: the last one decides, so that one gets the new icon.
        Icon("Target/Sub/X", icon);
        Require((bool)Call(Find("lilMCR.MenuStudio.MSVrcFury"), "UpsertSetIcon", avatar, "Target/Sub/X", other), "icon not set");
        Require((Texture2D)Get(Slot(Inside(Page("Target"), "Sub"), "X"), "icon") == other, "the new icon is not shown");
    }

    // On an avatar that is switched off a control keeps its one menu object as well.
    static void LilycalOnAHiddenAvatar()
    {
        var prop = Installed("jp.lilxyzw.lilycalinventory.runtime.Prop");
        if (prop == null) { Debug.Log("MENU SKIP lilycalInventory is not installed"); return; }
        NewAvatar();
        Call(Edit, "ExtractOwnMenu", avatar);
        Create("SubMenu", "Folder");
        Create("Toggle", "M");
        Child("Glasses").AddComponent(prop);
        avatar.gameObject.SetActive(false);
        for (int i = 1; i <= 2; i++)
        {
            object root = Root();
            Require((bool)Call(Edit, "Move", Slot(root, "Glasses"), Inside(root, "Folder"), 0, avatar), "into the folder, round " + i);
            Shows(Page("Folder"), "Glasses", "folder in round " + i);
            root = Root();
            Require((bool)Call(Edit, "Move", Slot(Inside(root, "Folder"), "Glasses"), root, int.MaxValue, avatar), "back, round " + i);
            Shows(Page("Folder"), "", "empty folder in round " + i);
            int objects = avatar.GetComponentsInChildren<MacaronMenuProxyMarker>(true).Length;
            Require(objects == 1, objects + " menu objects for one control in round " + i);
        }
    }

    static readonly Action[] OpenSceneChecks = { PreviewLeavesOtherAvatars, VrcFuryRulesFollowNestedFolders, LilycalOnAHiddenAvatar, RenameOneOfTwoVrcFuryToggles, RenameKeepsPaths, ToolsStayInTheirMenu, EditorOnlyIsNotUploaded, PreviewLeavesTheBuildCopy, MiddleStepOfABlendTree,
        VrcFuryAfterALongPage, AccessoryOnALongVrcFuryPage, WheelPagesOfALongMenu, LilycalOnALongVrcFuryPage, VrcFuryTogglesStayInTheirFolder,
        VrcFuryTogglesFollowBehindMore, VrcFuryMenuAssetStaysInItsFolder, TwoVrcFuryTogglesOfOnePath, DeleteOneControlOfAnAccessory, DirectBlendTreeTargets, ClickThroughAnAutomaticGroup, ControlsThatWorkAreNotReported,
        MergeMotionPreview, SnapshotOfAnInvertedToggle, IconOfHiddenClothing, VrcFuryMenuOrder, VrcFuryRulesHitEveryMatch, LilycalMenuOrder };

    const string GeneratedFolder = "Assets/lilMCR";   // Menu Studio saves the empty menu of an avatar below it
    static HashSet<string> Generated() => new HashSet<string>(AssetDatabase.GetAllAssetPaths().Where(p => p == GeneratedFolder || p.StartsWith(GeneratedFolder + "/", StringComparison.Ordinal)));

    /// <summary>For an open editor: only the checks that leave the open scene alone. Returns the report.</summary>
    public static string RunOpenScene()
    {
        var log = new System.Text.StringBuilder();
        int failed = 0;
        var generatedBefore = Generated();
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
        finally
        {
            keepScene = false;
            foreach (string path in Generated().Except(generatedBefore).OrderByDescending(p => p.Length).ToList()) AssetDatabase.DeleteAsset(path);
        }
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
