// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod LightAdjusterUndoChecks.Run -logFile <log>
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

public static class LightAdjusterUndoChecks
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRUndoCheck";

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static object Read(object target, string name)
    {
        var field = target.GetType().GetField(name, Instance);
        return field != null ? field.GetValue(target) : target.GetType().GetProperty(name, Instance).GetValue(target);
    }

    static Component Find(Transform t, string type) => t.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == type);

    static AnimatorController Controller(GameObject avatar)
        => (AnimatorController)Read(Find(MacaronLightAdjuster.FindAdjuster(avatar), "ModularAvatarMergeAnimator"), "animator");

    // Everything the user would see or feel: menu objects, MA parameters and the content of the controller.
    static string Describe(GameObject avatar)
    {
        var s = new StringBuilder();
        foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
        {
            s.Append(AnimationUtility.CalculateTransformPath(t, avatar.transform)).Append(" : ")
                .AppendLine(string.Join(",", t.GetComponents<Component>().Select(c => c.GetType().Name)));
            var item = Find(t, "ModularAvatarMenuItem");
            if (item != null) s.AppendLine("  control " + Read(item, "label") + " " + JsonUtility.ToJson(Read(item, "Control")));
            var parameters = Find(t, "ModularAvatarParameters");
            if (parameters != null)
                foreach (object p in (IList)Read(parameters, "parameters"))
                    s.AppendLine("  parameter " + Read(p, "nameOrPrefix") + " " + Read(p, "defaultValue") + " " + Read(p, "saved") + " " + Read(p, "localOnly"));
        }
        if (MacaronLightAdjuster.FindAdjuster(avatar) == null) return s.ToString();
        var controller = Controller(avatar);
        Require(controller != null, "controller reference");
        foreach (var p in controller.parameters) s.AppendLine($"{p.name} {p.type} {p.defaultFloat} {p.defaultBool}");
        foreach (var layer in controller.layers)
        {
            Require(layer.stateMachine != null && layer.stateMachine.states.Length > 0, "empty layer " + layer.name);
            s.AppendLine("layer " + layer.name);
            foreach (var child in layer.stateMachine.states)
            {
                var clip = child.state.motion as AnimationClip;
                Require(clip != null, "state without a clip " + child.state.name);
                s.AppendLine($"  {child.state.name} {child.state.transitions.Length} {clip.name} "
                    + string.Join(",", AnimationUtility.GetCurveBindings(clip).Select(b => b.path + "/" + b.propertyName)));
            }
        }
        return s.ToString();
    }

    static void Step(bool redo, int count)
    {
        for (int i = 0; i < count; i++) if (redo) Undo.PerformRedo(); else Undo.PerformUndo();
        // The Editor does this on its next tick, which a batch method never reaches.
        typeof(MacaronLightAdjuster).Assembly.GetType("liltoon_MCR.MacaronControllerHistory").GetMethod("ApplyPending", Static).Invoke(null, null);
    }

    static VRCExpressionsMenu.Control Control(Component item) => (VRCExpressionsMenu.Control)Read(item, "Control");

    static Component[] Rows(GameObject avatar, string parameter) => avatar.GetComponentsInChildren<Transform>(true).Select(t => Find(t, "ModularAvatarMenuItem"))
        .Where(i => i != null && (Control(i).parameter?.name == parameter || (Control(i).subParameters?.Any(p => p.name == parameter) ?? false))).ToArray();

    static Component Row(GameObject avatar, string parameter)
    {
        var rows = Rows(avatar, parameter);
        Require(rows.Length == 1, rows.Length + " rows for " + parameter);
        return rows[0];
    }

    static object Setting(GameObject avatar, string parameter) => ((IList)Read(Find(MacaronLightAdjuster.FindAdjuster(avatar), "ModularAvatarParameters"), "parameters"))
        .Cast<object>().Single(p => (string)Read(p, "nameOrPrefix") == parameter);

    static void Write(object target, string name, object value) => target.GetType().GetField(name, Instance).SetValue(target, value);

    // One undo step, like the button.
    static void UpdateMenu(GameObject avatar)
    {
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        MacaronLightAdjuster.Generate(avatar, Folder);
        Undo.CollapseUndoOperations(group);
    }

    // What the user changed in the menu and in MA Parameters is still there after an update.
    static void CheckUserEdits() => WithAvatar("UserEditsCheck", avatar =>
    {
        for (int i = 0; i < MacaronLightAdjuster.ItemCount; i++) MacaronLightAdjuster.SetItemEnabled(i, true);
        MacaronLightAdjuster.Generate(avatar, Folder);
        var adjuster = MacaronLightAdjuster.FindAdjuster(avatar);
        var icon = new Texture2D(4, 4);
        AssetDatabase.CreateAsset(icon, Folder + "/UserIcon.asset");

        var brightness = Row(avatar, "Macaron/Brightness");
        Control(brightness).icon = icon;
        Write(brightness, "label", "My brightness");
        brightness.transform.SetAsLastSibling();
        Row(avatar, "Macaron/Saturation").name = "Renamed";
        // A row in the user's own submenu, and one submenu whose rows were all moved out before it was deleted.
        var folder = new GameObject("My folder");
        folder.transform.SetParent(adjuster, false);
        var own = folder.AddComponent(brightness.GetType());
        Write(own, "Control", new VRCExpressionsMenu.Control { type = VRCExpressionsMenu.Control.ControlType.SubMenu });
        Row(avatar, "Macaron/ColorTemperature").transform.SetParent(folder.transform, false);
        var group = Row(avatar, "Macaron/LightFix").transform.parent;
        foreach (string p in new[] { "Macaron/LightFix", "Macaron/LightYaw", "Macaron/LightPitch" }) Row(avatar, p).transform.SetParent(adjuster, false);
        Object.DestroyImmediate(group.gameObject);
        var master = Row(avatar, "Macaron/Active");
        master.transform.SetAsLastSibling();
        var list = (IList)Read(Find(adjuster, "ModularAvatarParameters"), "parameters");
        for (int i = 0; i < list.Count; i++)
        {
            object p = list[i];
            if ((string)Read(p, "nameOrPrefix") != "Macaron/Brightness") continue;
            Write(p, "defaultValue", .25f); Write(p, "localOnly", true); Write(p, "saved", false); Write(p, "remapTo", "MyBrightness");
            list[i] = p;
        }
        // A parameter of the user's own menu item on the same component.
        object extra = Activator.CreateInstance(list[0].GetType());
        Write(extra, "nameOrPrefix", "MyToggle"); Write(extra, "remapTo", "MyRemap"); Write(extra, "saved", true);
        list.Add(extra);

        string edited = Describe(avatar);
        for (int i = 0; i < 2; i++)
        {
            UpdateMenu(avatar);
            Require(Describe(avatar) == edited, "update changed what the user edited\n" + edited + "\n---\n" + Describe(avatar));
        }
        Require(Control(brightness).icon == icon && (string)Read(brightness, "label") == "My brightness", "icon or name");
        Require((float)Read(Setting(avatar, "Macaron/Brightness"), "defaultValue") == .25f, "default value");
        Require((string)Read(Setting(avatar, "Macaron/Brightness"), "remapTo") == "MyBrightness", "remap");
        Require((string)Read(Setting(avatar, "MyToggle"), "remapTo") == "MyRemap", "the user's own parameter");
        Require(master.transform.GetSiblingIndex() == master.transform.parent.childCount - 1, "master switch order");

        // Taking the item out removes the edited row as well; undo and redo bring back both states.
        MacaronLightAdjuster.SetItemEnabled(Item("亮度"), false);
        UpdateMenu(avatar);
        Require(Rows(avatar, "Macaron/Brightness").Length == 0, "edited row stayed without its item");
        string without = Describe(avatar);
        Step(false, 1);
        Require(Describe(avatar) == edited, "undo");
        Step(true, 1);
        Require(Describe(avatar) == without, "redo");
    });

    // An avatar that is a prefab instance cannot lose objects, but a row without its item must not stay in the menu.
    static void CheckPrefabInstance() => WithAvatar("PrefabCheck", avatar =>
    {
        for (int i = 0; i < MacaronLightAdjuster.ItemCount; i++) MacaronLightAdjuster.SetItemEnabled(i, true);
        MacaronLightAdjuster.Generate(avatar, Folder);
        PrefabUtility.SaveAsPrefabAssetAndConnect(avatar, Folder + "/Avatar.prefab", InteractionMode.AutomatedAction);
        MacaronLightAdjuster.SetItemEnabled(Item("僅自己可見"), false);
        MacaronLightAdjuster.SetItemEnabled(Item("陰影方向"), false);
        MacaronLightAdjuster.Generate(avatar, Folder);
        foreach (string p in new[] { "Macaron/LocalOnly", "Macaron/ShadowFix", "Macaron/ShadowYaw", "Macaron/ShadowPitch" })
            Require(Rows(avatar, p).Length == 0, "dead menu entry " + p);
        Require(MacaronLightAdjuster.FindAdjuster(avatar).GetComponentsInChildren<Transform>(true).Select(t => Find(t, "ModularAvatarMenuItem"))
            .Count(i => i != null && Control(i).type == VRCExpressionsMenu.Control.ControlType.SubMenu) == 2, "empty submenu");
        for (int i = 0; i < MacaronLightAdjuster.ItemCount; i++) MacaronLightAdjuster.SetItemEnabled(i, true);
        MacaronLightAdjuster.Generate(avatar, Folder);
        Row(avatar, "Macaron/LocalOnly"); Row(avatar, "Macaron/ShadowFix");
    });

    static int Item(string label) => Enumerable.Range(0, MacaronLightAdjuster.ItemCount).Single(i => MacaronLightAdjuster.ItemLabel(i) == ML.T(label));

    static void WithAvatar(string name, Action<GameObject> check)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        var selection = Enumerable.Range(0, MacaronLightAdjuster.ItemCount).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
        try
        {
            var avatar = new GameObject(name);
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(avatar.transform, false);
            var material = new Material(MacaronCore.MainShader);
            AssetDatabase.CreateAsset(material, Folder + "/" + name + ".mat");
            body.GetComponent<Renderer>().sharedMaterial = material;
            check(avatar);
        }
        finally
        {
            for (int i = 0; i < selection.Length; i++) MacaronLightAdjuster.SetItemEnabled(i, selection[i]);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }
    }

    static void CheckMenuOnly()
    {
        Require(MacaronLightAdjuster.Available, "Modular Avatar and the VRChat SDK are required");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        int items = MacaronLightAdjuster.ItemCount;
        // The item selection is a per-user setting: put it back afterwards.
        var selection = Enumerable.Range(0, items).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
        var avatar = new GameObject("MenuOnlyUndoCheck");
        var window = ScriptableObject.CreateInstance<MacaronConverter>();
        string generated = null;
        try
        {
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(avatar.transform, false);
            var material = new Material(MacaronCore.MainShader);
            AssetDatabase.CreateAsset(material, Folder + "/Body.mat");
            body.GetComponent<Renderer>().sharedMaterial = material;
            AssetDatabase.SaveAssets();
            string materialBefore = EditorJsonUtility.ToJson(material);

            typeof(MacaronConverter).GetField("avatar", Instance).SetValue(window, avatar);
            void Update(int skipped)
            {
                for (int i = 0; i < items; i++) MacaronLightAdjuster.SetItemEnabled(i, i != skipped);
                typeof(MacaronConverter).GetMethod("RunMenuOnly", Instance).Invoke(window, null);
                Require(!string.IsNullOrEmpty((string)Read(window, "resultMessage")), "result message");
            }

            string none = Describe(avatar);
            Update(-1);
            string all = Describe(avatar);
            string path = AssetDatabase.GetAssetPath(Controller(avatar));
            generated = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string guid = AssetDatabase.AssetPathToGUID(path);

            // Every item: remove it, undo, redo, and go back.
            for (int i = 0; i < items; i++)
            {
                Update(i);
                string without = Describe(avatar);
                Require(without != all, "item was not removed: " + i);
                Step(false, 1);
                Require(Describe(avatar) == all, "undo of item " + i);
                Step(true, 1);
                Require(Describe(avatar) == without, "redo of item " + i);
                Step(false, 1);
            }

            Update(0);
            string first = Describe(avatar);
            Update(1);
            string second = Describe(avatar);
            Step(false, 2);
            Require(Describe(avatar) == all, "two steps back");
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Require(Describe(avatar) == all, "restored controller on disk");
            Step(true, 1);
            Require(Describe(avatar) == first, "one step forward");
            Step(true, 1);
            Require(Describe(avatar) == second, "two steps forward");
            Require(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(Controller(avatar))) == guid, "controller GUID");

            Step(false, 3);
            Require(Describe(avatar) == none, "undo of the first menu");
            Step(true, 1);
            Require(Describe(avatar) == all, "redo of the first menu");

            Require(body.GetComponent<Renderer>().sharedMaterial == material, "material was replaced");
            Require(EditorJsonUtility.ToJson(material) == materialBefore, "material was changed");
            Require(MacaronContainer.FindDepthSource(avatar) == null, "depth source was added");
        }
        finally
        {
            for (int i = 0; i < items; i++) MacaronLightAdjuster.SetItemEnabled(i, selection[i]);
            Object.DestroyImmediate(window);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
            if (generated != null) AssetDatabase.DeleteAsset(generated);
        }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { CheckMenuOnly, CheckUserEdits, CheckPrefabInstance })
        {
            try { test(); Debug.Log("ADJUSTER UNDO PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("ADJUSTER UNDO FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        Debug.Log($"ADJUSTER UNDO RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
