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
            if (item != null) s.AppendLine("  control " + JsonUtility.ToJson(Read(item, "Control")));
            var parameters = Find(t, "ModularAvatarParameters");
            if (parameters != null)
                foreach (object p in (IList)Read(parameters, "parameters"))
                    s.AppendLine("  parameter " + Read(p, "nameOrPrefix") + " " + Read(p, "defaultValue"));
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
        int failed = 0;
        try { CheckMenuOnly(); Debug.Log("ADJUSTER UNDO PASS"); }
        catch (Exception e) { Debug.LogError("ADJUSTER UNDO FAIL " + e.GetBaseException()); failed = 1; }
        Debug.Log($"ADJUSTER UNDO RESULT passed={1 - failed} failed={failed}");
        EditorApplication.Exit(failed);
    }
}
