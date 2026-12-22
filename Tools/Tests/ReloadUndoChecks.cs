// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -projectPath <copy> -executeMethod ReloadUndoChecks.Run -logFile <log>   (with a graphics device)
// Undo and Redo after a script reload and after Play Mode: files follow, and the user's other steps are still there.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

public static class ReloadUndoChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRReloadCheck", Name = "ReloadUndoCheck";
    static readonly string[] Subjects = { "light adjuster", "pcss coverage", "edge fade" }, Modes = { "no reload", "script reload", "play mode" };
    static int Get(string k, int d = 0) => SessionState.GetInt("ReloadUndo." + k, d);
    static void Set(string k, int v) => SessionState.SetInt("ReloadUndo." + k, v);
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
    static GameObject Avatar => GameObject.Find(Name);
    static GameObject Plain => Object.FindObjectsOfType<GameObject>().First(g => g.name.StartsWith("plain"));
    static double next;

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        foreach (string k in new[] { "case", "passed", "failed" }) Set(k, 0);
        Set("stage", 1); EditorApplication.update += Tick;
    }
    [InitializeOnLoadMethod]
    static void Hook()
    {
        if (Get("stage") == 0) return;
        next = EditorApplication.timeSinceStartup + 2; EditorApplication.update += Tick;
    }

    static void Setup()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); Undo.ClearAll(); MacaronCore.EnsureFolder(Folder);
        var go = new GameObject(Name); go.AddComponent<Animator>(); go.AddComponent<VRCAvatarDescriptor>(); new GameObject("plain 0");
        var body = GameObject.CreatePrimitive(PrimitiveType.Plane); body.name = "Body"; body.transform.SetParent(go.transform, false);
        var tex = new Texture2D(32, 32); File.WriteAllBytes(Folder + "/Main.png", tex.EncodeToPNG()); AssetDatabase.ImportAsset(Folder + "/Main.png");
        var m = new Material(MacaronCore.MainShader); m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/Main.png"));
        AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Body.mat")); body.GetComponent<Renderer>().sharedMaterial = m;
        Change(0); Undo.ClearAll();
    }
    static void Change(int i)
    {
        switch (Get("case") / Modes.Length)
        {
            case 0:
                int items = MacaronLightAdjuster.ItemCount; var on = Enumerable.Range(0, items).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
                try { for (int k = 0; k < items; k++) MacaronLightAdjuster.SetItemEnabled(k, k != i); MacaronLightAdjuster.Generate(Avatar, Folder); }
                finally { for (int k = 0; k < items; k++) MacaronLightAdjuster.SetItemEnabled(k, on[k]); }
                break;
            case 1: Find("lilMCR.PCSS.LilMCRPcssSetup").GetMethod("SetCoverage", All).Invoke(null, new object[] { Avatar, .7f + .2f * i }); break;
            case 2:
                var r = Avatar.GetComponentInChildren<Renderer>(); var mesh = r.GetComponent<MeshFilter>().sharedMesh; int n = mesh.triangles.Length / 3;
                Type st = Find("lilMCR.EdgeFade.EdgeFadeSettings"), tt = Find("lilMCR.EdgeFade.EdgeFadeTarget"), apply = Find("lilMCR.EdgeFade.EdgeFadeApply");
                object s = Activator.CreateInstance(st), t = Activator.CreateInstance(tt);
                st.GetField("width").SetValue(s, .1f + .2f * i); st.GetField("source").SetValue(s, Enum.ToObject(st.GetNestedType("Source"), 1)); st.GetField("maskResolution").SetValue(s, 256);
                tt.GetField("renderer").SetValue(t, r); tt.GetField("triangleCount").SetValue(t, n);
                tt.GetField("triangles").SetValue(t, Enumerable.Range(0, n).ToArray()); tt.GetField("edgeTriangles").SetValue(t, Enumerable.Range(0, n).ToArray());
                var info = apply.GetMethod("ReadInfo", All).Invoke(null, new object[] { r.sharedMaterial });
                if (info != null) tt.GetField("originalMaterial").SetValue(t, apply.GetMethod("LoadOriginal", All).Invoke(null, new[] { info }));
                var messages = new System.Collections.Generic.List<string>();
                if (!(bool)apply.GetMethod("Apply", All).Invoke(null, new[] { s, t, messages })) throw new Exception("Edge Fade: " + string.Join(" ", messages));
                break;
        }
    }
    static string Hash(string path) { using (var md5 = MD5.Create()) return File.Exists(path) ? BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(path)), 0, 4) : "none"; }
    static string State()
    {
        string s = Plain.name + " ";
        switch (Get("case") / Modes.Length)
        {
            case 0:
                var adjuster = MacaronLightAdjuster.FindAdjuster(Avatar); if (adjuster == null) return s + "no menu";
                var merge = adjuster.GetComponents<Component>().First(c => c != null && c.GetType().Name == "ModularAvatarMergeAnimator");
                var ctrl = merge.GetType().GetField("animator").GetValue(merge) as AnimatorController;
                return s + (ctrl == null ? "no controller" : string.Join(",", ctrl.layers.Select(l => l.name)));
            case 1: return s + ((float)Find("lilMCR.PCSS.LilMCRPcssSetup").GetMethod("GetCoverage", All).Invoke(null, new object[] { Avatar })).ToString("F1");
            default:
                string p = AssetDatabase.GetAssetPath(Avatar.GetComponentInChildren<Renderer>().sharedMaterial);
                return s + Path.GetFileName(p) + " mask " + Hash(p.Replace(".mat", "_Mask.png")) + " info " + AssetImporter.GetAtPath(p).userData.GetHashCode();
        }
    }
    static void Step(Action a, int i) { Undo.IncrementCurrentGroup(); int g = Undo.GetCurrentGroup(); a(); Undo.FlushUndoRecordObjects(); Undo.CollapseUndoOperations(g); Undo.IncrementCurrentGroup(); Save(i); }
    static void Save(int i) { string s = State(); if (i > 0 && s == SessionState.GetString("ReloadUndo.s" + (i - 1), "")) throw new Exception("step " + i + " changed nothing: " + s); SessionState.SetString("ReloadUndo.s" + i, s); }
    static void Check(int i, string step)
    {
        string want = SessionState.GetString("ReloadUndo.s" + i, ""), got = State();
        if (want != got) throw new Exception(step + ": want [" + want + "] got [" + got + "]");
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup < next || EditorApplication.isCompiling) return;
        next = EditorApplication.timeSinceStartup + .4;
        int stage = Get("stage"); Set("stage", stage + 1); string title = Subjects[Get("case") / Modes.Length] + ", " + Modes[Get("case") % Modes.Length];
        try { if (!Do(stage, Get("case") % Modes.Length)) return; Debug.Log("RELOAD PASS " + title); Set("passed", Get("passed") + 1); }
        catch (Exception e) { Debug.Log("RELOAD FAIL " + title + " | " + e.GetBaseException().Message.Replace("\n", " ")); Set("failed", Get("failed") + 1); }
        Set("stage", 1); Set("case", Get("case") + 1);
        if (Get("case") < Subjects.Length * Modes.Length) return;
        Set("stage", 0); EditorApplication.update -= Tick; EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(Folder); AssetDatabase.DeleteAsset(MacaronCore.GeneratedDir + "/" + Name);
        Debug.Log("RELOAD RESULT passed=" + Get("passed") + " failed=" + Get("failed")); EditorApplication.Exit(Get("failed") == 0 ? 0 : 1);
    }
    static bool Do(int stage, int mode)
    {
        if (stage == 1) { Setup(); Save(0); }
        else if (stage == 2 || stage == 4) Step(() => Change(stage / 2), stage - 1);
        else if (stage == 3 || stage == 5) Step(() => { Undo.RecordObject(Plain, "rename"); Plain.name = "plain " + stage; }, stage - 1);
        else if (stage == 6) { if (mode == 1) EditorUtility.RequestScriptReload(); if (mode == 2) EditorApplication.EnterPlaymode(); }
        else if (stage == 7) { if (EditorApplication.isPlaying) { EditorApplication.ExitPlaymode(); Set("stage", 7); } else if (EditorApplication.isPlayingOrWillChangePlaymode) Set("stage", 7); }
        else if (stage < 13) { Check(12 - stage, stage == 8 ? "before undo" : "undo " + (stage - 8)); if (stage < 12) Undo.PerformUndo(); else Undo.PerformRedo(); }
        else if (stage < 17) { Check(stage - 12, "redo " + (stage - 12)); if (stage < 16) Undo.PerformRedo(); }
        return stage == 16;
    }
}
