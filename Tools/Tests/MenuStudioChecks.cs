// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod MenuStudioChecks.Run -logFile <log>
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

    static void NewAvatar()
    {
        Call(Preview, "EndAll");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Undo.ClearAll();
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

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { AccessoryInAConvertedSubmenu, AppendedMenuThatMaIgnores, AccessoryIntoItsOwnSubmenu, DuplicateToggles, EditDuringPreview,
            OpenPageSurvivesRebuild, SyncedBits, SnapshotSetsRenamedParameters, DriveKindStartsFromTheScene })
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
