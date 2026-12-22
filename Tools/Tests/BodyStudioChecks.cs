// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod BodyStudioChecks.Run -logFile <log>
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using lilMCR.BodyStudio;
using liltoon_MCR;
using nadena.dev.ndmf;
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

public static class BodyStudioChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRBodyCheck";
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null) ?? throw new Exception("missing type " + name);
    static void Require(bool ok, string m) { if (!ok) throw new Exception(m); }
    static object Call(object target, Type t, string method, params object[] args)
        => t.GetMethods(All).First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(target, args);

    static Transform Child(Transform parent, string name, float x, float y, float z = 0)
    {
        var t = new GameObject(name).transform; t.SetParent(parent, false); t.localPosition = new Vector3(x, y, z); return t;
    }

    static GameObject root; static MacaronBodyStudio studio; static SkinnedMeshRenderer body; static Texture2D[] icons;

    static void Setup(bool withStudio = true)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Undo.ClearAll();
        root = new GameObject("BodyCheck");
        var human = new List<HumanBone>();
        Transform Bone(Transform parent, string name, float x, float y, float z = 0)
        {
            human.Add(new HumanBone { boneName = name, humanName = name, limit = new HumanLimit { useDefaultValues = true } });
            return Child(parent, name, x, y, z);
        }
        var hips = Bone(Child(root.transform, "Armature", 0, 0), "Hips", 0, 1);
        var chest = Bone(Bone(hips, "Spine", 0, .15f), "Chest", 0, .2f);
        Bone(Bone(chest, "Neck", 0, .18f), "Head", 0, .12f);
        foreach (int s in new[] { -1, 1 })
        {
            string side = s < 0 ? "Left" : "Right";
            var foot = Bone(Bone(Bone(hips, side + "UpperLeg", .09f * s, -.03f), side + "LowerLeg", 0, -.45f, .02f), side + "Foot", 0, -.44f, -.02f);
            Bone(foot, side + "Toes", 0, -.06f, .14f);
            Bone(Bone(Bone(chest, side + "UpperArm", .18f * s, .1f), side + "LowerArm", s * .29f, 0), side + "Hand", s * .24f, 0);
        }
        var av = AvatarBuilder.BuildHumanAvatar(root, new HumanDescription {
            human = human.ToArray(), skeleton = root.GetComponentsInChildren<Transform>().Select(t =>
                new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray(),
            armStretch = .05f, legStretch = .05f, upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f });
        Require(av.isValid && av.isHuman, "fixture");
        root.AddComponent<Animator>().avatar = av;
        root.AddComponent<VRCAvatarDescriptor>().ViewPosition = new Vector3(0, 1.67f, .08f);
        body = Skinned("Body", root.transform, root.transform.Find("Armature/Hips"), 0.15f);
        if (withStudio)
        {
            studio = Child(MacaronContainer.EnsureRoot(root, false), MacaronBodyStudio.ObjectName, 0, 0).gameObject.AddComponent<MacaronBodyStudio>();
            studio.main.overallHeight = 1.05f;
        }
        else studio = null;
        icons = Enumerable.Range(0, 5).Select(i => new Texture2D(4, 4) { name = "Icon" + i }).ToArray();
        foreach (var i in icons) i.Compress(false);
        foreach (var i in icons) AssetDatabase.CreateAsset(i, Folder + "/" + i.name + ".asset");
    }

    // A tube around hips, spine and chest, weighted to those bones.
    static SkinnedMeshRenderer Skinned(string name, Transform parent, Transform hips, float radius)
    {
        var bones = new[] { hips, hips.GetChild(0), hips.GetChild(0).GetChild(0) };
        var v = new List<Vector3>(); var w = new List<BoneWeight>(); var t = new List<int>();
        for (int y = 0; y <= 8; y++)
            for (int x = 0; x <= 12; x++)
            {
                float a = x * Mathf.PI * 2 / 12;
                v.Add(new Vector3(Mathf.Cos(a) * radius, .9f + y * .06f, Mathf.Sin(a) * radius));
                w.Add(new BoneWeight { boneIndex0 = y / 3, weight0 = 1 });
            }
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 12; x++)
            {
                int i = y * 13 + x;
                t.AddRange(new[] { i, i + 13, i + 1, i + 1, i + 13, i + 14 });
            }
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = name, vertices = v.ToArray(), triangles = t.ToArray(), boneWeights = w.ToArray() };
        mesh.uv = v.Select(p => new Vector2(p.x, p.y)).ToArray();
        mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
        mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * go.transform.localToWorldMatrix).ToArray();
        MacaronCore.EnsureFolder(Folder);
        AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + name + ".asset"));
        var r = go.AddComponent<SkinnedMeshRenderer>();
        r.sharedMesh = mesh; r.bones = bones; r.rootBone = hips; r.localBounds = mesh.bounds;
        r.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Diffuse.mat");
        return r;
    }

    static readonly Type Menu = Find("lilMCR.BodyStudio.BodyStudioMenuIntegrator");
    static readonly Type Win = Find("lilMCR.BodyStudio.BodyStudioWindow");
    static readonly Type Filter = Find("lilMCR.BodyStudio.BodyStudioPreviewFilter");

    static void Sync() => Call(null, Menu, "SyncInGameToggleSetup", root, studio);
    static ModularAvatarMenuItem[] Items() => studio.GetComponentsInChildren<ModularAvatarMenuItem>(true).Where(i => i.gameObject.activeSelf && i.gameObject != studio.gameObject).ToArray();
    static string Icons() => string.Join(",", Items().Select(i => i.Control.name + "=" + (i.Control.icon ? i.Control.icon.name : "none")));

    static void Presets(params string[] names)
    {
        studio.toggle.enabled = true;
        studio.toggle.mode = BodyToggleMode.MultiPreset;
        studio.toggle.presets = names.Select((n, i) => { var e = new BodyTogglePresetEntry { name = n, main = BodyMainParams.Default(), fine = BodyFineParams.Default() }; e.main.overallHeight = 1f + i * .05f; return e; }).ToList();
    }

    static void IconBinary()
    {
        Setup(); studio.toggle.enabled = true; Sync();
        var item = studio.GetComponent<ModularAvatarMenuItem>();
        item.Control.icon = icons[0];
        Sync();
        Require(studio.GetComponent<ModularAvatarMenuItem>().Control.icon == icons[0], "icon lost after Apply");
    }

    static void IconPresets()
    {
        Setup(); Presets("A", "B", "C"); Sync();
        studio.GetComponent<ModularAvatarMenuItem>().Control.icon = icons[4];
        var items = Items(); for (int i = 0; i < 3; i++) items[i].Control.icon = icons[i];
        string before = Icons();
        Sync();
        Require(Icons() == before, "expected " + before + " got " + Icons());
        Require(studio.GetComponent<ModularAvatarMenuItem>().Control.icon == icons[4], "submenu icon lost");
        studio.toggle.presets[1].name = "B2"; Sync();
        Require(Icons() == "A=Icon0,B2=Icon1,C=Icon2", "rename: " + Icons());
        studio.toggle.presets.RemoveAt(0); Sync();
        Require(Icons() == "B2=Icon1,C=Icon2", "delete: " + Icons());
        Undo.PerformUndo();
        Debug.Log("BODY INFO icons after undo: " + Icons());
    }

    static IEnumerable<VRCExpressionsMenu.Control> Controls(VRCExpressionsMenu m, int depth = 0)
    {
        if (m == null || depth > 6) yield break;
        foreach (var c in m.controls) { yield return c; foreach (var s in Controls(c.subMenu, depth + 1)) yield return s; }
    }
    static string BuiltMenu() => string.Join(",", Controls(root.GetComponent<VRCAvatarDescriptor>().expressionsMenu).Select(c => c.name + "=" + (c.icon ? c.icon.name : "none")));

    static void IconBuild()
    {
        Setup(); Presets("A", "B"); Sync();
        studio.GetComponent<ModularAvatarMenuItem>().Control.icon = icons[4];
        var items = Items(); for (int i = 0; i < 2; i++) items[i].Control.icon = icons[i];
        AvatarProcessor.ProcessAvatar(root);
        string menu = BuiltMenu();
        Debug.Log("BODY INFO built menu " + menu);
        Require(menu.Contains("A=Icon0") && menu.Contains("B=Icon1") && menu.Contains("=Icon4"), "built menu lost icons: " + menu);
    }

    static EditorWindow Open() { var w = (EditorWindow)ScriptableObject.CreateInstance(Win); Call(w, Win, "SetAvatar", root); return w; }
    static BodyStudioDraft Draft(EditorWindow w) => (BodyStudioDraft)Win.GetField("workingDraft", All).GetValue(w);
    static bool Dirty(EditorWindow w) => (bool)Call(w, Win, "IsDraftDirty");
    static void Height(EditorWindow w, float h) => Call(w, Win, "MutateDraft", "Height", (Action<BodyStudioDraft>)(d => d.main.overallHeight = h));
    static void Tick(EditorWindow w) => Call(w, Win, "RefreshCachesNow");   // what OnGUI does at most every 2 s
    static void Matches(EditorWindow w, string step)
    {
        Tick(w);
        var s = root.GetComponentInChildren<MacaronBodyStudio>(true);
        var d = BodyStudioDraft.FromComponent(s);
        Require(Draft(w).ContentEquals(d) && !Dirty(w), $"{step}: window height={Draft(w).main.overallHeight} dirty={Dirty(w)}, avatar height={d.main.overallHeight}");
        var pushed = BodyStudioPreviewState.GetDraftOverrideFor(root);
        Require(pushed != null && pushed.ContentEquals(d), step + ": preview draft is stale");
    }

    static void UndoAfterReopen()
    {
        Setup(); var w = Open(); Height(w, 1.1f); Require((bool)Call(w, Win, "ApplyDraft"), "apply");
        Object.DestroyImmediate(w); w = Open();
        try { Undo.PerformUndo(); Require(Mathf.Abs(studio.main.overallHeight - 1.05f) < 1e-5f, "undo did not revert component"); Matches(w, "undo"); }
        finally { Object.DestroyImmediate(w); }
    }

    static void InspectorReset()
    {
        Setup(); var w = Open();
        try
        {
            Matches(w, "open");
            Undo.IncrementCurrentGroup(); Undo.RecordObject(studio, "Reset"); studio.ResetAll(); Undo.FlushUndoRecordObjects();
            Matches(w, "reset");
            Undo.PerformUndo(); Matches(w, "undo reset");
        }
        finally { Object.DestroyImmediate(w); }
    }

    static void InspectorResetDirty()
    {
        Setup(); var w = Open();
        try
        {
            Height(w, 1.12f);
            Undo.IncrementCurrentGroup(); Undo.RecordObject(studio, "Reset"); studio.ResetAll(); Undo.FlushUndoRecordObjects();
            Tick(w);
            Require(Dirty(w) && Mathf.Abs(Draft(w).main.overallHeight - 1.12f) < 1e-5f, "pending edit lost");
            Call(w, Win, "RevertDraftToBaseline");
            Matches(w, "revert after reset");
        }
        finally { Object.DestroyImmediate(w); }
    }

    static void InspectorGuards()
    {
        Setup(); var w = Open();
        try
        {
            // Same statements as BodyStudioInspector.DrawStaticProtectionSection.
            Undo.IncrementCurrentGroup(); Undo.RecordObject(studio, "Guards");
            studio.protection.enableObliqueBoneScale = !studio.protection.enableObliqueBoneScale;
            BodyStudioPreviewState.GetDraftOverrideFor(root).protection.enableObliqueBoneScale = studio.protection.enableObliqueBoneScale;
            Undo.FlushUndoRecordObjects(); BodyStudioPreviewState.RequestRefresh();
            Win.GetField("draftDirtyCacheValid", All).SetValue(w, false);
            Matches(w, "guards");
            Undo.PerformUndo(); Matches(w, "undo guards");
        }
        finally { Object.DestroyImmediate(w); }
    }

    static void StudioDeleted()
    {
        Setup(); var w = Open();
        try { Undo.IncrementCurrentGroup(); Undo.DestroyObjectImmediate(studio.gameObject); Matches(w, "delete"); Undo.PerformUndo(); Matches(w, "undo delete"); }
        finally { Object.DestroyImmediate(w); }
    }

    static void ApplyUndoRedo()
    {
        Setup(); var w = Open();
        try
        {
            Undo.IncrementCurrentGroup(); Height(w, 1.1f); Undo.FlushUndoRecordObjects();
            Call(w, Win, "ApplyDraft"); Matches(w, "apply");
            Undo.PerformUndo(); Tick(w);
            Require(Mathf.Abs(studio.main.overallHeight - 1.05f) < 1e-5f && Dirty(w) && Mathf.Abs(Draft(w).main.overallHeight - 1.1f) < 1e-5f,
                $"undo apply: component={studio.main.overallHeight} draft={Draft(w).main.overallHeight} dirty={Dirty(w)}");
            Undo.PerformRedo(); Matches(w, "redo apply");
            Require(Mathf.Abs(studio.main.overallHeight - 1.1f) < 1e-5f, "redo value");
        }
        finally { Object.DestroyImmediate(w); }
    }

    static void PrefabRevert()
    {
        Setup();
        var prefab = Folder + "/Avatar.prefab";
        PrefabUtility.SaveAsPrefabAssetAndConnect(root, prefab, InteractionMode.AutomatedAction);
        studio = root.GetComponentInChildren<MacaronBodyStudio>(true);
        var w = Open();
        try
        {
            Height(w, 1.1f); Call(w, Win, "ApplyDraft"); Matches(w, "apply on instance");
            PrefabUtility.RevertObjectOverride(studio, InteractionMode.AutomatedAction);
            Require(Mathf.Abs(studio.main.overallHeight - 1.05f) < 1e-5f, "revert failed");
            Matches(w, "revert override");
            // Icons on menu items that come from the prefab itself.
            Presets("A", "B"); Sync(); PrefabUtility.ApplyPrefabInstance(root, InteractionMode.AutomatedAction);
            var items = Items(); items[0].Control.icon = icons[0]; items[1].Control.icon = icons[1]; Sync();
            Require(Icons() == "A=Icon0,B=Icon1", "prefab children: " + Icons());
        }
        finally { Object.DestroyImmediate(w); }
    }

    static int Bindings(GameObject go) => ((Dictionary<Transform, Transform>)Call(null, typeof(BodyStudioBoneResolver), "CapturePreMaSkinBoneMap", go, null)).Count;

    static void RenamedOutfitBone()
    {
        Setup();
        var outfit = Child(root.transform, "Dress", 0, 0);
        var arm = Object.Instantiate(root.transform.Find("Armature").gameObject, outfit).transform; arm.name = "Armature.1";
        Skinned("DressMesh", outfit, arm.GetChild(0), .17f);
        arm.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(root.transform.Find("Armature").gameObject);
        arm.GetChild(0).name = "Hips_wrong";
        void Check() => Call(null, Filter, "RunDelayedTopologyCheck");   // hierarchyChanged, 0.15 s later
        Check(); Check();
        int wrong = Bindings(root);
        arm.GetChild(0).name = "Hips";
        Check();
        int preview = Bindings(root);
        var clone = Object.Instantiate(root); int build = Bindings(clone); Object.DestroyImmediate(clone);
        Debug.Log($"BODY INFO rename bindings wrong={wrong} preview={preview} build={build}");
        Require(build > wrong && preview == build, $"preview keeps {preview} matched bones, build has {build}");
        int rev = BodyStudioPreviewState.TopologyRevision; Check();
        Require(rev == BodyStudioPreviewState.TopologyRevision, "unchanged hierarchy invalidates the preview");
    }

    static void DeletePresetDefault()
    {
        var d = BodyStudioDraft.Default();
        d.toggle.presets = new[] { "A", "B", "C", "D" }.Select(n => new BodyTogglePresetEntry { name = n }).ToList();
        d.toggle.mode = BodyToggleMode.MultiPreset; d.toggle.defaultPresetIndex = 2;
        d.toggle.presets.RemoveAt(0); d.Clamp();   // the lambda of the delete button + MutateDraft's Clamp
        Debug.Log("BODY INFO default was C, after deleting A it is " + d.toggle.presets[d.toggle.defaultPresetIndex].name);
    }

    static void InactiveStudioBuild() { StudioOff(() => studio.gameObject.SetActive(false)); }
    static void DisabledStudioBuild() { StudioOff(() => studio.enabled = false); }
    static void StudioOff(Action off)
    {
        Setup(); studio.toggle.enabled = true; Sync();
        off();
        AvatarProcessor.ProcessAvatar(root);
        var desc = root.GetComponent<VRCAvatarDescriptor>();
        var ps = desc.expressionParameters == null || desc.expressionParameters.parameters == null ? "" : string.Join(",", desc.expressionParameters.parameters.Select(p => p.name));
        Debug.Log("BODY INFO inactive studio: menu [" + BuiltMenu() + "] params [" + ps + "]");
        Require(!BuiltMenu().Contains("Body Studio") && !ps.Contains("BodyStudio"), "dead toggle in the build");
    }

    static void MissingBoneBuild()
    {
        Setup(); studio.main.torsoWaistWidth = 1.2f;
        var outfit = Child(root.transform, "Dress", 0, 0);
        var arm = Object.Instantiate(root.transform.Find("Armature").gameObject, outfit).transform; arm.name = "Armature.1";
        var dress = Skinned("DressMesh", outfit, arm.GetChild(0), .17f);
        arm.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(root.transform.Find("Armature").gameObject);
        var off = Skinned("Skirt", root.transform, root.transform.Find("Armature/Hips"), .18f); off.gameObject.SetActive(false);
        Object.DestroyImmediate(arm.Find("Hips/Spine/Chest").gameObject);
        var meshes = new[] { body.sharedMesh, dress.sharedMesh, off.sharedMesh };
        var before = meshes.Select(m => EditorJsonUtility.ToJson(m)).ToArray();
        AvatarProcessor.ProcessAvatar(root);
        for (int i = 0; i < 3; i++) Require(before[i] == EditorJsonUtility.ToJson(meshes[i]), "source mesh modified " + meshes[i].name);
        foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            Require(r.sharedMesh != null && r.sharedMesh.vertices.All(p => !float.IsNaN(p.x + p.y + p.z)), "bad mesh " + r.name);
    }

    // Two renderers share the same bones: a new bone order on the second one is a change as well.
    static void ReorderedBones()
    {
        Setup();
        var hips = root.transform.Find("Armature").GetChild(0);
        Skinned("First", root.transform, hips, .17f);
        Skinned("Second", root.transform, hips, .18f);
        var second = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Second");
        void Check() => Call(null, Filter, "RunDelayedTopologyCheck");
        Check(); Check();
        var bones = second.bones;
        if (bones.Length < 2) bones = new[] { hips, hips.parent };
        second.bones = bones; Check();
        int rev = BodyStudioPreviewState.TopologyRevision;
        second.bones = bones.Reverse().ToArray(); Check();
        Require(rev != BodyStudioPreviewState.TopologyRevision, "a new bone order keeps the old preview data");
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { IconBinary, IconPresets, IconBuild, UndoAfterReopen, InspectorReset, InspectorResetDirty, InspectorGuards, StudioDeleted,
            ApplyUndoRedo, PrefabRevert, RenamedOutfitBone, ReorderedBones, DeletePresetDefault, InactiveStudioBuild, DisabledStudioBuild, MissingBoneBuild })
        {
            try { test(); Debug.Log("BODY PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("BODY FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log($"BODY RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
