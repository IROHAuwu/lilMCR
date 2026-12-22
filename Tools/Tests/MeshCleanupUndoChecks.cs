// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod MeshCleanupUndoChecks.Run -logFile <log>
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
using liltoon_MCR.ColorChanger;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public static class MeshCleanupUndoChecks
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType(name)).First(t => t != null);

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    sealed class Janitor
    {
        readonly MethodInfo register, after;
        readonly string folder;
        int next;

        public Janitor(string type, string folder)
        {
            register = Find(type).GetMethod("Register", Static);
            after = Find(type).GetMethod("AfterOperation", Static);
            this.folder = folder;
            MacaronCore.EnsureFolder(folder);
        }

        // The same steps as a real mesh edit: one undo group that creates the asset and assigns it.
        public string Edit(SkinnedMeshRenderer target)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/CleanupCheck" + next++ + ".asset");
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.up, Vector3.right }, triangles = new[] { 0, 1, 2 } };
            AssetDatabase.CreateAsset(mesh, path);
            register.Invoke(null, register.GetParameters().Length == 2 ? new object[] { path, group } : new object[] { path });
            Undo.RecordObject(target, "Cleanup check edit");
            target.sharedMesh = mesh;
            Undo.CollapseUndoOperations(group);
            after.Invoke(null, null);
            return path;
        }
    }

    static bool Exists(string path) => AssetDatabase.LoadAssetAtPath<Mesh>(path) != null;
    static SkinnedMeshRenderer NewRenderer(string name) => new GameObject(name).AddComponent<SkinnedMeshRenderer>();

    static void CheckJanitor(string type, string folder)
    {
        var janitor = new Janitor(type, folder);
        var made = new List<string>();
        try
        {
            var main = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // An additive scene needs a saved main scene.
            string scenePath = AssetDatabase.GenerateUniqueAssetPath(folder + "/CleanupCheck.unity");
            made.Add(scenePath);
            Require(EditorSceneManager.SaveScene(main, scenePath), "save scene");
            var target = NewRenderer("Target");

            // Never undone: closing its scene must not count as an undo.
            var other = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.SetActiveScene(other);
            string closed = janitor.Edit(NewRenderer("Closed"));
            made.Add(closed);
            EditorSceneManager.SetActiveScene(main);
            EditorSceneManager.CloseScene(other, true);
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(target.gameObject, "Rename");
            target.gameObject.name = "Renamed";
            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            string first = janitor.Edit(target);
            made.Add(first);
            Require(Exists(closed), "mesh of a closed scene was removed");

            // Undone and redone: still in use, kept.
            Undo.PerformUndo();
            Require(target.sharedMesh == null && Exists(first), "undo keeps the asset for redo");
            Undo.PerformRedo();
            Require(target.sharedMesh != null, "redo restores the mesh");
            string second = janitor.Edit(target);
            made.Add(second);
            Require(Exists(first), "redone mesh was removed");

            // Undone for good: the next edit clears the redo stack and cleans up.
            Undo.PerformUndo();
            Require(Exists(first) && Exists(second), "replaced mesh is back in use");
            made.Add(janitor.Edit(target));
            Require(!Exists(second), "undone mesh was not cleaned up");
            Require(Exists(first), "mesh replaced by a later edit was removed");
        }
        finally
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (string path in made) AssetDatabase.DeleteAsset(path);
        }
    }

    static void CheckMeshEditor() => CheckJanitor("liltoon_MCR.MeshEditor.MeshAssetJanitor", "Assets/lilMCR/MeshEditor");
    static void CheckFaceFix() => CheckJanitor("lilMCR.FaceFix.FaceFixMeshAssetJanitor", "Assets/lilMCR/FaceFix");

    static void CheckCompressorRedo()
    {
        var avatar = new GameObject("CompressorCheck");
        try
        {
            Undo.IncrementCurrentGroup();
            MacaronParamCompressorSetup.Add(avatar);
            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            Require(!MacaronParamCompressorSetup.Has(avatar), "undo removes the compressor");
            Undo.PerformRedo();
            Require(MacaronParamCompressorSetup.Has(avatar), "redo lost the compressor component");
        }
        finally { Object.DestroyImmediate(avatar); }
    }

    static void CheckColorChangerRedo()
    {
        var target = new GameObject("ColorChangerCheck");
        var draft = new GameObject("Draft") { hideFlags = HideFlags.HideAndDontSave };
        var window = ScriptableObject.CreateInstance<CCWindow>();
        try
        {
            void Set(string field, object value) => typeof(CCWindow).GetField(field, Instance).SetValue(window, value);
            var working = draft.AddComponent<MacaronColorChanger>();
            working.partGroups.Add(new CCPartGroup { label = "Check", lightness = .25f });
            Set("target", target);
            Set("working", working);
            Set("draftHolder", draft);
            typeof(CCWindow).GetMethod("ApplyNonDestructive", Instance).Invoke(window, null);
            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            Require(target.GetComponentInChildren<MacaronColorChanger>(true) == null, "undo removes the color changer");
            Undo.PerformRedo();
            var comp = target.GetComponentInChildren<MacaronColorChanger>(true);
            Require(comp != null, "redo lost the color changer component");
            Require(comp.scope == target.transform, "redo lost the scope");
            Require(comp.partGroups.Count == 1 && comp.partGroups[0].label == "Check" && comp.partGroups[0].lightness == .25f,
                "redo lost the settings");
        }
        finally
        {
            Object.DestroyImmediate(window);
            if (draft != null) Object.DestroyImmediate(draft);
            Object.DestroyImmediate(target);
        }
    }

    static void CheckEdgeKeys()
    {
        var plain = new Dictionary<ulong, int>();
        var mixed = new Dictionary<ulong, int>(MacaronEdgeKeyComparer.Instance);
        var signed = new Dictionary<long, int>(MacaronEdgeKeyComparer.Instance);
        for (uint a = 0; a < 4000; ++a)
            foreach (uint step in new uint[] { 1, 63, 64 })
            {
                ulong key = ((ulong)a << 32) | (a + step);
                plain.Add(key, (int)a);
                mixed.Add(key, (int)a);
                signed.Add((long)key, (int)a);
            }
        Require(plain.SequenceEqual(mixed), "edge order or values");
        Require(plain.All(p => signed[(long)p.Key] == p.Value), "signed edge keys");
        Require(plain.Keys.Select(k => MacaronEdgeKeyComparer.Instance.GetHashCode(k)).Distinct().Count() > plain.Count * 9 / 10, "edge hash spread");
    }

    static void CheckLidShapes()
    {
        var source = new Mesh();
        var cap = new Mesh();
        try
        {
            source.vertices = new Vector3[5];
            cap.vertices = new Vector3[3];
            var none = new Vector3[5];
            Vector3[] One(int index, Vector3 value) { var a = new Vector3[5]; a[index] = value; return a; }
            source.AddBlendShapeFrame("Mouth", 100, One(4, Vector3.up), One(0, Vector3.right), none);
            source.AddBlendShapeFrame("Lid", 50, none, One(0, Vector3.right), none);
            source.AddBlendShapeFrame("Lid", 100, One(1, Vector3.down), none, One(1, Vector3.left));
            source.AddBlendShapeFrame("Inner", 100, One(2, Vector3.up), One(3, Vector3.forward), none);
            var interior = new List<(int[] corners, float[] weights, float lift)> { (new[] { 2, 3 }, new[] { .25f, .75f }, 0f) };
            var kept = new List<string>();
            Find("lilMCR.EyeAOCap.EyeCapBuilder").GetMethod("CopyBlendShapes", Static)
                .Invoke(null, new object[] { source, cap, new List<int> { 0, 1, -1 }, interior, kept });
            Require(kept.SequenceEqual(new[] { "Lid", "Inner" }) && cap.blendShapeCount == 2, "copied keys");
            Require(cap.GetBlendShapeFrameCount(0) == 2 && cap.GetBlendShapeFrameWeight(0, 0) == 50, "still first frame");
            var v = new Vector3[3]; var n = new Vector3[3]; var t = new Vector3[3];
            cap.GetBlendShapeFrameVertices(0, 0, v, n, t);
            Require(v.All(x => x == Vector3.zero) && n[0] == Vector3.right, "first frame normals");
            cap.GetBlendShapeFrameVertices(0, 1, v, n, t);
            Require(v[1] == Vector3.down && t[1] == Vector3.left && n[0] == Vector3.zero, "second frame");
            cap.GetBlendShapeFrameVertices(1, 0, v, n, t);
            Require(v[2] == Vector3.up * .25f && n[2] == Vector3.forward * .75f, "interior vertex");
        }
        finally { Object.DestroyImmediate(source); Object.DestroyImmediate(cap); }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { CheckMeshEditor, CheckFaceFix, CheckCompressorRedo, CheckColorChangerRedo, CheckEdgeKeys, CheckLidShapes })
        {
            try { test(); Debug.Log("CLEANUP PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("CLEANUP FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        Debug.Log($"CLEANUP RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
