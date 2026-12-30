// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod BodyStudioChecks.Run -logFile <log>
// The rule and preview checks also work in a normal open project: BodyStudioChecks.RunOpenScene() returns the result.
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
        Avatar(withStudio);
    }

    // rig: changes the skeleton before the humanoid avatar is made from it.
    static void Avatar(bool withStudio = true, Action<Func<string, Transform>> rig = null)
    {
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
        rig?.Invoke(BoneOf);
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

    // Every switch lilMCR makes is in the lilMCR menu, once and with an icon, however the avatar is set up.
    static void OneMenu()
    {
        var bridge = Find("lilMCR.EyeAOCap.EyeCapPlugin").GetNestedType("EyeCapMaBridge", BindingFlags.NonPublic);
        void Module(Transform parent, string name, string label)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            go.AddComponent<ModularAvatarMenuInstaller>();
            var item = go.AddComponent<ModularAvatarMenuItem>();
            item.label = label;
            item.Control = new VRCExpressionsMenu.Control { name = label, icon = icons[0], type = VRCExpressionsMenu.Control.ControlType.SubMenu };
            item.MenuSource = SubmenuSource.Children;
        }
        string Tree(VRCExpressionsMenu m, int depth = 0) => m == null || depth > 6 ? "" : string.Join(",", m.controls.Select(c =>
            c.name + (c.icon ? "" : "(no icon)") + (c.subMenu ? "[" + Tree(c.subMenu, depth + 1) + "]" : "")));
        var log = new List<string>();
        void Case(string name, string wanted, bool presets, Action prepare)
        {
            Avatar();
            if (presets) Presets("A", "B"); else studio.toggle.enabled = true;
            studio.toggle.menuDisplayName = "Body";
            Sync();
            prepare();
            var lid = new GameObject("Lid"); lid.transform.SetParent(root.transform, false);
            Require((bool)Call(null, bridge, "CreateMenuToggle", root, lid, "Eye", "Macaron/EyeAOGuard", true), "no eye toggle");
            AvatarProcessor.ProcessAvatar(root);
            string got = Tree(root.GetComponent<VRCAvatarDescriptor>().expressionsMenu);
            var order = got.Split(',', '[', ']').Where(x => x != "").OrderBy(x => x).ToArray();
            if (!got.StartsWith("lilMCR[") || got.IndexOf("lilMCR[", 1) >= 0 || got.Contains("(no icon)") || !order.SequenceEqual(wanted.Split(',').OrderBy(x => x)))
                log.Add(name + ": " + got);
            // Only one entry at the top.
            if (root.GetComponent<VRCAvatarDescriptor>().expressionsMenu.controls.Count != 1) log.Add(name + ": more than one entry at the top: " + got);
            Debug.Log("BODY INFO menu, " + name + ": " + got);
            Object.DestroyImmediate(root);
        }
        Transform Container() => MacaronContainer.FindRoot(root);
        Case("made by the window", "lilMCR,Body,Eye", false, () => { });
        Case("presets", "lilMCR,Body,A,B,Eye", true, () => { });
        Case("no menu on the lilMCR object", "lilMCR,Body,Eye", false, () =>
        {
            Object.DestroyImmediate(Container().GetComponent<ModularAvatarMenuItem>());
            Object.DestroyImmediate(Container().GetComponent<ModularAvatarMenuInstaller>());
        });
        Case("no icons from an older version", "lilMCR,Body,A,B,Eye", true, () => { foreach (var i in studio.GetComponentsInChildren<ModularAvatarMenuItem>(true)) i.Control.icon = null; });
        Case("older layout", "lilMCR,Body,Eye,Light", false, () => Module(root.transform, MacaronContainer.LegacyLightAdjusterName, "Light"));
        Case("only the older layout", "lilMCR,Light,Eye", false, () =>
        {
            Object.DestroyImmediate(Container().gameObject);
            Module(root.transform, MacaronContainer.LegacyLightAdjusterName, "Light");
        });
        Case("studio on another object", "lilMCR,Body,Eye", false, () => studio.transform.SetParent(Child(root.transform, "Mine", 0, 0), false));
        Require(log.Count == 0, string.Join(" | ", log));

        // An entry the user moved into a submenu of their own stays there.
        Avatar(); studio.toggle.enabled = true; studio.toggle.menuDisplayName = "Body"; Sync();
        Module(root.transform, "Own", "Own");
        studio.transform.SetParent(root.transform.Find("Own"), false);
        AvatarProcessor.ProcessAvatar(root);
        string own = Tree(root.GetComponent<VRCAvatarDescriptor>().expressionsMenu);
        Object.DestroyImmediate(root);
        Debug.Log("BODY INFO menu, moved by the user: " + own);
        Require(own.Contains("Own[Body]") && own.IndexOf("Body") == own.LastIndexOf("Body"), "moved by the user: " + own);
    }

    // The lilMCR object is switched off: the switch still has to work, so it is not put below that object.
    static void OneMenuContainerOff()
    {
        Avatar(false);
        var container = MacaronContainer.EnsureRoot(root, false).gameObject;
        container.AddComponent<ModularAvatarMenuInstaller>();
        var item = container.AddComponent<ModularAvatarMenuItem>();
        item.label = "lilMCR"; item.MenuSource = SubmenuSource.Children;
        item.Control = new VRCExpressionsMenu.Control { name = "lilMCR", icon = icons[0], type = VRCExpressionsMenu.Control.ControlType.SubMenu };
        container.SetActive(false);
        var entry = new GameObject("Entry"); entry.transform.SetParent(root.transform, false);
        entry.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control { name = "Entry", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "P" } };
        MacaronLightAdjuster.PlaceInRootMenu(root, entry);
        Require(entry.activeInHierarchy, "the entry is switched off with the lilMCR object");
        AvatarProcessor.ProcessAvatar(root);
        var menu = root.GetComponent<VRCAvatarDescriptor>().expressionsMenu;
        Require(menu.controls.Count == 1 && menu.controls[0].subMenu.controls.Single().name == "Entry", "not in the lilMCR menu: " + BuiltMenu());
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

    static Transform BoneOf(string name) => root.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
    static readonly Type Resolver = typeof(BodyStudioBoneResolver);

    // One small triangle around each bone, weighted to it alone.
    static SkinnedMeshRenderer PerBone(string name, Transform parent, params Transform[] bones)
    {
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var v = new List<Vector3>(); var w = new List<BoneWeight>();
        for (int b = 0; b < bones.Length; b++)
            foreach (var o in new[] { new Vector3(.02f, .01f, 0), new Vector3(0, .03f, .01f), new Vector3(-.01f, 0, .02f) })
            {
                v.Add(go.transform.InverseTransformPoint(bones[b].position + o));
                w.Add(new BoneWeight { boneIndex0 = b, weight0 = 1 });
            }
        var mesh = new Mesh { name = name, vertices = v.ToArray(), triangles = Enumerable.Range(0, v.Count).ToArray(), boneWeights = w.ToArray() };
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * go.transform.localToWorldMatrix).ToArray();
        var r = go.AddComponent<SkinnedMeshRenderer>();
        r.sharedMesh = mesh; r.bones = bones; r.rootBone = bones[0]; r.localBounds = mesh.bounds;
        return r;
    }

    static Dictionary<Transform, Matrix4x4> Post(out Dictionary<Transform, Matrix4x4> pre)
    {
        BodyStudioBoneResolver.InvalidateCache(root);
        BodyStudioBoneResolver.ComputePrePostBoneMatrices(root, BodyStudioBoneResolver.Resolve(root),
            in studio.main, in studio.fine, in studio.protection, out pre, out var post);
        return post;
    }
    static Vector3 At(Dictionary<Transform, Matrix4x4> world, string bone) => world[BoneOf(bone)].GetColumn(3);
    static void Close(float got, float want, string m) => Require(Mathf.Abs(got - want) < 1e-4f, $"{m}: {got:F5}, expected {want:F5}");

    static void HelperBones()
    {
        Avatar(rig: bone =>
        {
            bone("LeftLowerArm").SetParent(Child(bone("LeftUpperArm"), "UpperArm_Twist_L", 0, 0), true);
            Child(bone("RightLowerArm"), "Forearm_Twist_R", .12f, 0);
            var centre = Child(bone("Chest"), "Breast", 0, .05f, .08f);
            Child(centre, "Breast_L", -.05f, 0); Child(centre, "Breast_R", .05f, 0);
        });
        var arms = PerBone("Arms", root.transform, new[] { "LeftUpperArm", "UpperArm_Twist_L", "LeftLowerArm", "LeftHand", "RightLowerArm", "Forearm_Twist_R", "RightHand", "Breast_L", "Breast_R" }.Select(BoneOf).ToArray());
        studio.main = BodyMainParams.Default();
        studio.main.armLength = SymmetricFloat.Create(1.2f);
        studio.fine.lowerArmThickness = SymmetricFloat.Create(1.4f);
        var post = Post(out var pre);
        Close(Vector3.Distance(At(post, "LeftUpperArm"), At(post, "LeftLowerArm")),
            1.2f * Vector3.Distance(At(pre, "LeftUpperArm"), At(pre, "LeftLowerArm")), "upper arm length with a twist bone in between");
        var map = BodyStudioBoneResolver.Resolve(root);
        var twist = BodyStudioBoneResolver.ComputeBoneTargets(root, map, studio).Where(t => t.Bone == BoneOf("Forearm_Twist_R")).ToArray();
        Require(twist.Length == 1, "Forearm twist bone is not scaled");
        Close(twist[0].ScaleMultiplier.y, 1.4f, "Forearm twist thickness");
        // Modular Avatar puts the mesh of a bone with a Scale Adjuster on a child of that bone.
        var carrier = Child(BoneOf("Forearm_Twist_R"), "ScaleProxy", 0, 0);
        arms.bones = arms.bones.Select(b => b == carrier.parent ? carrier : b).ToArray();
        BodyStudioBoneResolver.InvalidateCache(root);
        Require(BodyStudioBoneResolver.ComputeBoneTargets(root, BodyStudioBoneResolver.Resolve(root), studio).Any(t => t.Bone == carrier.parent && t.IsIsolatedScale), "Forearm twist bone with a Scale Adjuster is not scaled after Modular Avatar");
        Require(map.LeftBreastChain.Contains(BoneOf("Breast_L")) && map.RightBreastChain.Contains(BoneOf("Breast_R")), "breast bones below a centre bone");
    }

    // Avatar Optimizer gives the Animator its controller again after Body Studio. Unity then writes back the pose the Animator is bound with.
    static void LaterControllerKeepsBones()
    {
        // Longer torso; longer legs, where Modular Avatar moves the hips after Body Studio; and a Floor Adjuster of the user.
        foreach (int step in new[] { 0, 1, 2 })
        {
            Avatar(rig: bone => { Child(bone("Chest"), "Strap", 0, .1f, .1f); });
            var strapMesh = PerBone("Straps", root.transform, BoneOf("Chest"), BoneOf("Strap")).sharedMesh;
            studio.main = BodyMainParams.Default(); studio.main.torsoLength = 1.3f;
            if (step == 1) studio.main.legLength = SymmetricFloat.Create(1.2f);
            if (step == 2) Child(root.transform, "Marker", 0, .03f).gameObject.AddComponent<ModularAvatarFloorAdjuster>();
            float chest = BoneOf("Chest").localPosition.y, strap = BoneOf("Strap").localPosition.y, foot = BoneOf("LeftFoot").position.y - (step == 2 ? .03f : 0);
            var controller = new UnityEditor.Animations.AnimatorController(); controller.AddLayer("Base");
            try
            {
                AvatarProcessor.ProcessAvatar(root);
                var animator = root.GetComponent<Animator>();
                var built = root.GetComponentsInChildren<Transform>(true).ToDictionary(t => t, t => t.localPosition);
                void Check(string when)
                {
                    when = "step " + step + " " + when;
                    Close(BoneOf("Chest").localPosition.y, chest * 1.3f, when + ": chest");
                    Close(BoneOf("Strap").localPosition.y, strap * 1.3f, when + ": helper bone");
                    Close(BoneOf("LeftFoot").position.y, foot, when + ": foot above the floor");
                    foreach (var p in built) Require((p.Key.localPosition - p.Value).magnitude < 1e-4f, when + ": " + p.Key.name + " moved");
                }
                Check("after the build");
                animator.runtimeAnimatorController = controller; Check("after a new controller");
                animator.Rebind(); Check("after Rebind");
            }
            finally
            {
                Object.DestroyImmediate(root); Destroy(controller); AvatarProcessor.CleanTemporaryAssets();
                Object.DestroyImmediate(strapMesh);
            }
        }
    }

    static void ClothNames()
    {
        Avatar();
        var hips = BoneOf("Hips");
        var outfit = Child(root.transform, "Outfit_Brown", 0, 0);
        foreach (string name in new[] { "Corset", "Tops_Brown", "Eyebrow", "Brow_L", "Bodysuit" }) Skinned(name, outfit, hips, .16f);
        var suit = new Material(body.sharedMaterial) { name = "Bodysuit" };
        try
        {
            BoneOf("Bodysuit").GetComponent<Renderer>().sharedMaterial = suit;
            var found = BodyStudioClothingDetector.Detect(root, studio.cloth);
            string cloth = string.Join(",", found.ClothingTargets.Select(t => t.Renderer.name).OrderBy(n => n, StringComparer.Ordinal));
            string bodies = string.Join(",", found.BodyRenderers.Select(r => r.name));
            Require(cloth == "Bodysuit,Corset,Tops_Brown" && bodies == "Body", $"clothes [{cloth}] body [{bodies}]");
        }
        finally { Object.DestroyImmediate(suit); }
    }

    // Hair follows its bones only, whatever it is called and however it is attached. Hoods and scarves are clothes.
    static void HairIsNoCloth()
    {
        Avatar(false);
        var cloth = BodyClothSettings.Default();
        Transform armature = root.transform.Find("Armature"), head = BoneOf("Head"), chest = BoneOf("Chest"), neck = BoneOf("Neck");
        Transform Own(string outfit) { var t = Object.Instantiate(armature.gameObject, Child(root.transform, outfit, 0, 0)).transform; t.name = "Armature"; return t; }
        // Every bone of the armature is listed, as exporters do it; only the given ones carry weight.
        SkinnedMeshRenderer Worn(string name, Transform bones, params (string bone, float share)[] weights)
        {
            var list = bones.GetComponentsInChildren<Transform>(true).ToList();
            var r = Skinned(name, bones == armature ? root.transform : bones.parent, bones.Find("Hips"), .2f);
            var bw = new BoneWeight();
            int At(int i) => list.FindIndex(t => t.name == weights[i].bone);
            bw.boneIndex0 = At(0); bw.weight0 = weights[0].share;
            if (weights.Length > 1) { bw.boneIndex1 = At(1); bw.weight1 = weights[1].share; }
            r.sharedMesh.boneWeights = Enumerable.Repeat(bw, r.sharedMesh.vertexCount).ToArray();
            r.sharedMesh.bindposes = list.Select(b => b.worldToLocalMatrix * r.transform.localToWorldMatrix).ToArray();
            r.bones = list.ToArray();
            // The next new asset would load the saved mesh again.
            EditorUtility.SetDirty(r.sharedMesh); AssetDatabase.SaveAssetIfDirty(r.sharedMesh);
            return r;
        }

        Child(Child(head, "Back01", 0, -.1f, -.1f), "Back02", 0, -.3f);
        Worn("Long", armature, ("Head", .4f), ("Back02", .6f));
        Worn("LongOnChest", armature, ("Back02", .8f), ("Chest", .2f));
        Worn("Twintail_Ribbon", armature, ("Back01", 1f));
        var merged = Own("StyleA");
        Worn("StyleA_Mesh", merged, ("Head", .3f), ("Back02", .7f));
        merged.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(armature.gameObject);
        Worn("StyleB_Mesh", Own("StyleB"), ("Head", .3f), ("Back02", .7f));
        var proxied = Child(Child(root.transform, "StyleC", 0, 0), "Roots", 0, 1.6f); Child(proxied, "Strand", 0, -.2f);
        var loose = Skinned("StyleC_Mesh", proxied.parent, BoneOf("Hips"), .2f);
        loose.bones = new[] { proxied, proxied.GetChild(0), proxied.GetChild(0) };
        var proxy = proxied.gameObject.AddComponent<ModularAvatarBoneProxy>(); proxy.target = head;

        Worn("Hood_Up", armature, ("Head", .6f), ("Chest", .4f));
        Worn("Snood", armature, ("Neck", .7f), ("Chest", .3f));
        Child(chest, "End", 0, -.3f);
        Worn("Muffler", armature, ("Neck", .3f), ("End", .7f));
        var coat = Own("Coat");
        Worn("Coat_Mesh", coat, ("Chest", .9f), ("Head", .1f));
        coat.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(armature.gameObject);

        void Check(string when)
        {
            BodyStudioBoneResolver.InvalidateCache(root);
            var found = BodyStudioClothingDetector.Detect(root, cloth);
            string clothes = string.Join(",", found.ClothingTargets.Select(t => t.Renderer.name).OrderBy(n => n, StringComparer.Ordinal));
            Require(clothes == "Coat_Mesh,Hood_Up,Muffler,Snood" && found.BodyRenderers.Single() == body, $"{when}: clothes [{clothes}]");
        }
        Check("in the scene");
        // The solver runs after Modular Avatar has merged the armatures.
        AvatarProcessor.ProcessAvatar(root);
        Check("after the merge");
        AvatarProcessor.CleanTemporaryAssets();
    }

    static void RigidLock()
    {
        Avatar();
        var mesh = Object.Instantiate(body.sharedMesh);
        try
        {
            var tris = mesh.triangles; int half = tris.Length / 6 * 3;
            mesh.subMeshCount = 2;
            mesh.SetTriangles(tris.Take(half).ToArray(), 0); mesh.SetTriangles(tris.Skip(half).ToArray(), 1);
            body.sharedMesh = mesh; body.sharedMaterials = new[] { body.sharedMaterial, body.sharedMaterial };
            var cloth = BodyClothSettings.Default(); cloth.autoDetectRigidIslands = false;
            cloth.rigidSubMeshLocks.Add(new RigidSubMeshLock { renderer = body, subMeshIndex = 1 });
            object graph = Call(null, Find("lilMCR.BodyStudio.BodyClothGraph"), "Build", body, mesh, mesh.vertices, cloth);
            var weld = (int[])graph.GetType().GetField("VertToWeld", All).GetValue(graph);
            var rigid = (bool[])graph.GetType().GetField("IsWeldRigid", All).GetValue(graph);
            var locked = new HashSet<int>(mesh.GetTriangles(1).Select(i => weld[i]));
            for (int i = 0; i < rigid.Length; i++) Require(rigid[i] == locked.Contains(i), $"weld {i} rigid={rigid[i]}");
            cloth.rigidSubMeshLocks[0].subMeshIndex = -1;
            Require(cloth.IsSubMeshLockedRigid(body, 0, body.sharedMaterial), "a lock on all SubMeshes has no effect");
            cloth.rigidSubMeshLocks[0].renderer = null;
            Require(!cloth.IsSubMeshLockedRigid(body, 0, body.sharedMaterial), "an empty lock takes effect");
            // The garment of the lock is deleted: its SubMesh number does not pass on to the others.
            var jacket = Child(root.transform, "Jacket", 0, 0).gameObject.AddComponent<MeshRenderer>();
            cloth.rigidSubMeshLocks[0].renderer = jacket; cloth.rigidSubMeshLocks[0].subMeshIndex = 1;
            Require(cloth.IsSubMeshLockedRigid(jacket, 1, null), "a lock on one SubMesh has no effect");
            Object.DestroyImmediate(jacket.gameObject);
            Require(!cloth.IsSubMeshLockedRigid(body, 1, body.sharedMaterial), "the lock of a deleted garment takes effect on the body");
            cloth.rigidSubMeshLocks[0].material = body.sharedMaterial; cloth.rigidSubMeshLocks[0].subMeshIndex = -1;
            Require(cloth.IsSubMeshLockedRigid(body, 0, body.sharedMaterial), "a lock on a material has no effect");
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    // A locked part of a connected sheet stands on a bump. The cloth sewn to it follows and stays out of the skin.
    static void LockStaysSewn()
    {
        const int n = 41; const float cell = .006f;
        root = new GameObject("BodyChecks_Lock");
        var sheet = root.AddComponent<MeshRenderer>();
        var points = new Vector3[n * n];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(i % n * cell, 0, i / n * cell);
        bool Locked(int x, int y) => x >= 15 && x < 25 && y >= 15 && y < 25;
        List<int> soft = new List<int>(), hard = new List<int>();
        for (int y = 0; y < n - 1; y++)
            for (int x = 0; x < n - 1; x++)
            {
                int a = y * n + x;
                (Locked(x, y) ? hard : soft).AddRange(new[] { a, a + n, a + 1, a + 1, a + n, a + n + 1 });
            }
        var mesh = new Mesh { vertices = points, subMeshCount = 2 };
        try
        {
            mesh.SetTriangles(soft, 0); mesh.SetTriangles(hard, 1); mesh.RecalculateNormals();
            var cloth = BodyClothSettings.Default(); cloth.autoDetectRigidIslands = false;
            cloth.rigidSubMeshLocks.Add(new RigidSubMeshLock { renderer = sheet, subMeshIndex = 1 });
            object graph = Call(null, Find("lilMCR.BodyStudio.BodyClothGraph"), "Build", sheet, mesh, points, cloth);
            var weld = (int[])graph.GetType().GetField("VertToWeld", All).GetValue(graph);
            var rigid = (bool[])graph.GetType().GetField("IsWeldRigid", All).GetValue(graph);
            var tris = mesh.triangles;
            foreach (float bump in new[] { 0f, .012f, 0f })
            {
                var rest = new Vector3[n * n]; var clearance = new float[n * n]; var gap = new float[n * n];
                var normal = new Vector3[n * n]; var u = new Vector3[n * n];
                for (int i = 0; i < points.Length; i++)
                {
                    int w = weld[i];
                    rest[w] = points[i]; clearance[w] = .003f; normal[w] = Vector3.up;
                    gap[w] = .01f + (rigid[w] ? bump : 0);
                    u[w] = normal[w] * gap[w];
                }
                Call(null, Find("lilMCR.BodyStudio.BodyClothGuard"), "KeepInOnePiece", graph, tris, rest, rest, clearance, gap, normal, cloth, u);
                float slope = 0, low = 1, bent = 0;
                for (int i = 0; i < tris.Length; i++)
                {
                    int a = weld[tris[i]], b = weld[tris[i % 3 == 2 ? i - 2 : i + 1]];
                    float edge = Vector3.Distance(rest[a], rest[b]);
                    slope = Mathf.Max(slope, Vector3.Distance(u[a], u[b]) / edge);
                    if (rigid[a] && rigid[b]) bent = Mathf.Max(bent, Mathf.Abs(Vector3.Distance(rest[a] + u[a], rest[b] + u[b]) - edge));
                    low = Mathf.Min(low, u[a].y);
                }
                Require(slope < .42f && low > .009f && bent < 1e-5f, $"bump {bump}: slope {slope}, lowest {low}, rigid part bent by {bent}");
            }
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    static void MergeOrder()
    {
        foreach (bool beltFirst in new[] { true, false })
        {
            Avatar(); studio.main.overallHeight = 1.2f;
            var armature = root.transform.Find("Armature");
            Transform Copy(string name) { var t = Object.Instantiate(armature.gameObject, Child(root.transform, name, 0, 0)).transform; t.name = "Armature"; return t; }
            Transform belt = beltFirst ? Copy("Belt") : null, dress = Copy("Dress");
            if (belt == null) belt = Copy("Belt");
            belt.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(dress.gameObject);
            dress.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(armature.gameObject);
            var post = Post(out _);
            const string chest = "Hips/Spine/Chest";
            Close(post[belt.Find(chest)].m13, post[armature.Find(chest)].m13, "belt on a merged dress, belt first " + beltFirst);
            Object.DestroyImmediate(root);
        }
    }

    // Shadow copy of the bones as the NDMF preview has it; an MA Scale Adjuster puts one more child below its bone.
    sealed class Preview : IDisposable
    {
        static readonly Type Node = Find("lilMCR.BodyStudio.BodyStudioPreviewNode");
        readonly GameObject shadow = new GameObject("PreviewShadow");
        readonly SkinnedMeshRenderer source, proxy;
        readonly object node;

        public Preview(SkinnedMeshRenderer source)
        {
            this.source = source;
            proxy = shadow.AddComponent<SkinnedMeshRenderer>();
            proxy.sharedMesh = source.sharedMesh;
            proxy.bones = source.bones.Select(b =>
            {
                var t = Child(shadow.transform, b.name, 0, 0);
                var adjuster = b.GetComponent<ModularAvatarScaleAdjuster>();
                if (adjuster == null) return t;
                t = Child(t, "[Scale Adjuster Proxy]", 0, 0); t.localScale = adjuster.Scale; return t;
            }).ToArray();
            node = System.Activator.CreateInstance(Node, root, new List<(Renderer, Renderer)> { (source, proxy) }, new Dictionary<Renderer, Mesh> { { source, source.sharedMesh } });
        }

        public object Key => Node.GetField("_skeletonKey", All).GetValue(node);

        public Vector3[] Frame()
        {
            Call(node, Node, "OnFrameGroup");
            Mesh mesh = proxy.sharedMesh;
            var weights = mesh.boneWeights; var v = mesh.vertices; var bind = mesh.bindposes;
            for (int i = 0; i < v.Length; i++)
            {
                int b = weights[i].boneIndex0;
                var skin = source.bones[b].localToWorldMatrix;
                if (proxy.bones[b].name != source.bones[b].name) skin *= Matrix4x4.Scale(proxy.bones[b].localScale);
                v[i] = (skin * bind[b]).MultiplyPoint3x4(v[i]);
            }
            return v;
        }

        public void Dispose() { ((IDisposable)node).Dispose(); Object.DestroyImmediate(shadow); }
    }

    static float Apart(Vector3[] a, Vector3[] b) => a.Zip(b, (p, q) => Vector3.Distance(p, q)).Max();

    static void PreviewFollows()
    {
        Avatar(rig: bone => { foreach (int s in new[] { -1, 1 }) bone(s < 0 ? "LeftLowerArm" : "RightLowerArm").localPosition = new Vector3(.2f * s, -.2f, 0); });
        body.gameObject.SetActive(false);
        BodyStudioBoneResolver.InvalidateCache(root);
        studio.main.overallHeight = 1.1f;
        studio.fine.upperArmThickness = SymmetricFloat.Create(1.4f);
        studio.cloth.enabled = false;
        var mesh = PerBone("Limbs", root.transform, new[] { "LeftUpperArm", "LeftLowerArm", "RightUpperArm", "Head", "LeftFoot" }.Select(BoneOf).ToArray());
        Vector3[] Fresh() { using (var p = new Preview(mesh)) return p.Frame(); }
        using (var live = new Preview(mesh))
        {
            var start = live.Frame(); object key = live.Key;
            Require(Apart(live.Frame(), start) == 0 && ReferenceEquals(key, live.Key), "an idle frame builds a new key");
            void Step(string what, Action change)
            {
                change();
                var got = live.Frame(); var want = Fresh();
                Require(Apart(got, start) > 1e-4f, what + ": nothing changed");
                Require(Apart(got, want) < 1e-5f, $"{what}: preview is {Apart(got, want):F5} m off");
                start = got;
            }
            Step("oblique scale", () => studio.protection.enableObliqueBoneScale = !studio.protection.enableObliqueBoneScale);
            Step("rotated arm", () => BoneOf("LeftUpperArm").localRotation = Quaternion.Euler(0, 0, 60));
            Step("moved hips", () => BoneOf("Hips").localPosition += new Vector3(.1f, 0, .05f));
            key = live.Key;
            root.transform.position += new Vector3(3, 0, 1); live.Frame();
            Require(ReferenceEquals(key, live.Key), "moving the whole avatar rebuilds the preview");
            mesh.transform.localPosition += new Vector3(.2f, 0, 0); live.Frame();
            Require(ReferenceEquals(key, live.Key), "moving a renderer object rebuilds the other meshes");
        }
    }

    // Avatar Optimizer's Remove Mesh and Sheer Hair show a copy of the preview mesh: NDMF has to make them again when it changed.
    static void PreviewCopiesFollow()
    {
        var nodeType = Find("lilMCR.BodyStudio.BodyStudioPreviewNode");
        foreach (bool copies in new[] { true, false })
        {
            Avatar(); studio.cloth.enabled = false; studio.main.overallHeight = 1.1f;
            var shadow = new GameObject("PreviewShadow"); Mesh copy = null; object node = null;
            try
            {
                var proxy = shadow.AddComponent<SkinnedMeshRenderer>();
                proxy.sharedMesh = body.sharedMesh; proxy.bones = body.bones;
                node = System.Activator.CreateInstance(nodeType, root, new List<(Renderer, Renderer)> { (body, proxy) }, new Dictionary<Renderer, Mesh> { { body, body.sharedMesh } });
                var context = new nadena.dev.ndmf.preview.ComputeContext("BodyStudioChecks");
                double later = EditorApplication.timeSinceStartup + 10;
                // One camera frame: NDMF resets the proxy, runs this filter and then the ones behind it.
                void Frame()
                {
                    proxy.sharedMesh = body.sharedMesh;
                    Call(node, nodeType, "OnFrameGroup"); Call(node, nodeType, "OnFrame", body, proxy);
                    if (!copies) return;
                    if (copy == null) copy = Object.Instantiate(proxy.sharedMesh);
                    proxy.sharedMesh = copy;
                }
                bool Asks() { Call(node, nodeType, "UpdateStaleCopies", later += 1); return context.IsInvalidated; }

                Call(node, nodeType, "HandOver", context);
                Frame(); Frame();
                Require(!Asks(), "asks for new copies although they are up to date");
                studio.protection.floorOffsetY = .1f; Frame();
                BodyStudioPreviewState.SetInteractiveDrag(true, false);
                Require(!Asks(), "asks while the slider is dragged");
                BodyStudioPreviewState.SetInteractiveDrag(false, false);
                Require(Asks() == copies, copies ? "the copy keeps the old floor" : "asks without a filter that copies");

                context = new nadena.dev.ndmf.preview.ComputeContext("BodyStudioChecks");
                Call(node, nodeType, "HandOver", context); Object.DestroyImmediate(copy);
                Frame(); Frame();
                Require(!Asks(), "asks again after the copies were made");
                studio.main.overallHeight = 1.2f; Frame();
                // A slider event between two frames puts the own mesh back on the proxy.
                Call(node, nodeType, "OnFrameGroup"); if (copies) proxy.sharedMesh = body.sharedMesh;
                Require(Asks() == copies, copies ? "the copy keeps the old height" : "asks without a filter that copies");
            }
            finally
            {
                BodyStudioPreviewState.SetInteractiveDrag(false, false);
                ((IDisposable)node)?.Dispose(); Object.DestroyImmediate(shadow); Object.DestroyImmediate(copy); Object.DestroyImmediate(root);
            }
        }
    }

    static void PreviewScaleAdjuster()
    {
        Avatar(); body.gameObject.SetActive(false);
        studio.main.overallHeight = 1.1f; studio.cloth.enabled = false;
        var head = BoneOf("Head");
        head.gameObject.AddComponent<ModularAvatarScaleAdjuster>().Scale = new Vector3(1.2f, 1.2f, 1.2f);
        var mesh = PerBone("HeadMesh", root.transform, head);
        var post = Post(out _);
        var skin = post[head] * Matrix4x4.Scale(Vector3.one * 1.2f) * mesh.sharedMesh.bindposes[0];
        var want = mesh.sharedMesh.vertices.Select(v => skin.MultiplyPoint3x4(v)).ToArray();
        using (var p = new Preview(mesh)) { float off = Apart(p.Frame(), want); Require(off < 1e-4f, $"head is {off:F5} m away from the build"); }
    }

    static GameObject Block(string name, Transform parent, Vector3 at, float tilt)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at; go.transform.localRotation = Quaternion.Euler(tilt, 0, tilt / 2); go.transform.localScale = Vector3.one * .03f;
        return go;
    }

    // An animation that switches the objects on and off, merged from a new object "Switch".
    static UnityEditor.Animations.AnimatorController Switch(params string[] paths)
    {
        var clip = new AnimationClip();
        foreach (string path in paths) clip.SetCurve(path, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1, 1));
        var controller = new UnityEditor.Animations.AnimatorController { name = "Switch" };
        controller.AddLayer("Switch"); controller.layers[0].stateMachine.AddState("On").motion = clip;
        var animator = Child(root.transform, "Switch", 0, 0).gameObject.AddComponent<ModularAvatarMergeAnimator>();
        animator.animator = controller; animator.pathMode = MergeAnimatorPathMode.Absolute; animator.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
        return controller;
    }

    static void Destroy(UnityEditor.Animations.AnimatorController controller)
    {
        if (controller == null) return;
        var machine = controller.layers[0].stateMachine;
        foreach (var state in machine.states) { Object.DestroyImmediate(state.state.motion); Object.DestroyImmediate(state.state); }
        Object.DestroyImmediate(machine); Object.DestroyImmediate(controller);
    }

    // Outfit bones that the avatar does not have, and accessories without bones, are shown where the build puts them.
    static void PreviewPlacesExtras()
    {
        var pose = Find("lilMCR.BodyStudio.BodyStudioPosePreview");
        foreach (string mode in new[] { "straight", "oblique", "animated", "object toggle" })
        {
            Avatar(rig: bone =>
            {
                foreach (int s in new[] { -1, 1 }) bone(s < 0 ? "LeftFoot" : "RightFoot").localPosition = new Vector3(.28f * s, -.34f, .1f);
                bone("RightHand").localPosition = new Vector3(.18f, -.16f, 0);
            });
            var armature = root.transform.Find("Armature");
            var outfit = Child(root.transform, "Outfit", 0, 0);
            var merged = Object.Instantiate(armature.gameObject, outfit).transform; merged.name = "Armature";
            Transform Worn(string name) => merged.GetComponentsInChildren<Transform>().First(t => t.name == name);
            merged.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(armature.gameObject);

            var ribbon = Child(Worn("LeftLowerLeg"), "Ribbon", .03f, -.3f, .05f);
            var garter = Child(Worn("LeftUpperLeg"), "Garter", -.07f, -.2f, .03f);
            // A bone that carries a component stays in the build, and what hangs on it moves in another way.
            if (mode != "animated") Worn("LeftUpperLeg").gameObject.AddComponent(Find("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider"));
            var bones = new[] { Worn("LeftLowerLeg"), ribbon, Child(ribbon, "RibbonEnd", 0, -.05f, .02f), garter, Child(Worn("RightLowerLeg"), "Knee_Helper", .02f, -.1f, .03f),
                Child(Worn("RightLowerArm"), "Sleeve", .1f, -.03f), Child(Worn("Spine"), "Belt", .1f, .08f, .1f) };
            bones[4].localRotation = Quaternion.Euler(0, 0, 40);
            var mesh = PerBone("Extras", outfit, bones);

            Block("Pad", BoneOf("RightUpperLeg"), new Vector3(.08f, -.25f, .02f), 30);
            Block("Watch", BoneOf("RightLowerArm"), new Vector3(.12f, -.03f, .02f), 25);
            Block("Buckle", Worn("LeftLowerArm"), new Vector3(-.1f, .04f, 0), 20);
            var holster = Block("Holster", root.transform, new Vector3(.3f, 1.5f, .05f), 50).AddComponent<ModularAvatarBoneProxy>();
            holster.target = BoneOf("RightUpperArm"); holster.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            var blocks = new[] { "Pad", "Watch", "Buckle", "Holster" };

            studio.main = BodyMainParams.Default(); studio.cloth.enabled = false; studio.toggle.enabled = false;
            studio.protection.enableObliqueBoneScale = mode == "oblique";
            studio.main.legLength = SymmetricFloat.Create(1.2f); studio.main.armLength = SymmetricFloat.Create(1.15f); studio.main.torsoLength = 1.1f;
            studio.main.thighThickness = SymmetricFloat.Create(1.3f); studio.main.calfThickness = SymmetricFloat.Create(1.4f); studio.main.armThickness = SymmetricFloat.Create(1.25f);

            UnityEditor.Animations.AnimatorController controller = null; AnimationClip still = new AnimationClip(); GameObject copy = null;
            try
            {
                if (mode == "animated") controller = Switch("Outfit");
                else if (mode == "object toggle")
                {
                    var menu = Child(root.transform, "Switch", 0, 0).gameObject;
                    menu.AddComponent<ModularAvatarMenuInstaller>();
                    menu.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control { name = "Switch", type = VRCExpressionsMenu.Control.ControlType.Toggle, value = 1,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = "BodyChecksSwitch" } };
                    var target = new AvatarObjectReference(); target.Set(outfit.gameObject);
                    menu.AddComponent<ModularAvatarObjectToggle>().Objects = new List<ToggledObject> { new ToggledObject { Object = target, Active = false } };
                }

                BodyStudioBoneResolver.InvalidateCache(root);
                var map = BodyStudioBoneResolver.Resolve(root);
                object targets = Call(null, Resolver, "ComputePreviewTargets", root, map, studio.main, studio.fine, studio.protection);
                object floor = Call(null, Resolver, "PreviewFloor", root, Call(null, Resolver, "FloorMarkers", root));
                var args = new object[] { root, map, studio.main, studio.fine, studio.protection, null, null, 0f, 0f, floor, targets };
                Call(null, Resolver, "ComputePrePostBoneMatricesInternal", args);
                var post = (Dictionary<Transform, Matrix4x4>)args[6];

                copy = Object.Instantiate(root);
                AvatarProcessor.ProcessAvatar(copy);
                Transform Built(string name) => copy.GetComponentsInChildren<Transform>(true).First(t => t.name == name || t.name.StartsWith(name + "$"));
                Vector3[] Corners(Matrix4x4 m) => new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward }.Select(m.MultiplyPoint3x4).ToArray();
                foreach (string name in blocks)
                {
                    float off = Apart(Corners(post[BoneOf(name)]), Corners(Built(name).localToWorldMatrix));
                    Require(off < 1e-4f, $"{mode}: {name} is {off * 1000:F1} mm off");
                }

                void Compare(string when, Vector3[] shown)
                {
                    var want = Baked(Built("Extras").GetComponent<SkinnedMeshRenderer>());
                    for (int i = 0; i < want.Length; i++)
                        Require(Vector3.Distance(shown[i], want[i]) < 1e-4f, $"{mode}, {when}: {bones[i / 3].name} is {Vector3.Distance(shown[i], want[i]) * 1000:F1} mm off");
                }
                using (var preview = new Preview(mesh))
                {
                    Compare("at rest", preview.Frame());
                    var bent = Quaternion.Euler(50, 0, 0); string leg = "Armature/Hips/LeftUpperLeg/LeftLowerLeg";
                    still.SetCurve("Armature", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, 0));
                    Require((bool)Call(null, pose, "Sample", root, Enum.ToObject(Find("lilMCR.BodyStudio.BodyStudioPoseKind"), 4), still, 0f), "pose preview did not start");
                    // What Sample does after a clip has turned the bone.
                    Call(null, pose, "RestoreRestTransformsOnly"); root.transform.Find(leg).localRotation = bent; Call(null, pose, "ApplyRigidBoneDeltasOnPose", root);
                    copy.transform.Find(leg).localRotation = bent;
                    Compare("in a pose", preview.Frame());
                    root.transform.Find(leg).localRotation = Quaternion.identity;
                    Call(null, pose, "Stop");
                }

                // An in-game toggle of Body Studio animates only the bones of the avatar.
                studio.toggle.enabled = true;
                var plain = (List<BodyBoneTransformTarget>)Call(null, Resolver, "ComputePreviewTargets", root, map, studio.main, studio.fine, studio.protection);
                Require(plain.All(t => t.Bone != ribbon && t.Bone.name != "Pad"), "extras move although the in-game toggle leaves them");
            }
            finally
            {
                Call(null, pose, "Stop");
                Object.DestroyImmediate(copy); AvatarProcessor.CleanTemporaryAssets();
                Object.DestroyImmediate(mesh.sharedMesh); Object.DestroyImmediate(root);
                Destroy(controller); Object.DestroyImmediate(still);
            }
        }
    }

    // Two copies of one outfit, one of them switched on and off by two objects above each other, are the same after the build.
    static void SwitchedOutfitLikeUnswitched()
    {
        foreach (string own in new[] { "nothing", "a collider", "a PhysBone blocker", "a scale adjuster" })
        {
            Avatar();
            var armature = root.transform.Find("Armature");
            var outfit = Child(Child(root.transform, "Wardrobe", 0, 0), "Outfit", 0, 0);
            var merged = Object.Instantiate(armature.gameObject, outfit).transform; merged.name = "Armature";
            Transform Worn(string name) => merged.GetComponentsInChildren<Transform>().First(t => t.name == name);
            merged.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(armature.gameObject);
            foreach (string bone in new[] { "LeftUpperLeg", "LeftLowerLeg", "LeftLowerArm" })
            {
                if (own == "a collider") Worn(bone).gameObject.AddComponent(Find("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider"));
                if (own == "a PhysBone blocker") Worn(bone).gameObject.AddComponent<ModularAvatarPBBlocker>();
                if (own == "a scale adjuster") Worn(bone).gameObject.AddComponent<ModularAvatarScaleAdjuster>().Scale = new Vector3(1.1f, 1, 1.1f);
            }
            var ribbon = Child(Worn("LeftLowerLeg"), "Ribbon", .03f, -.3f, .05f);
            var knee = Child(Worn("RightLowerLeg"), "Knee_Helper", .02f, -.1f, .03f); knee.localRotation = Quaternion.Euler(0, 0, 40);
            var mesh = PerBone("Extras", outfit, Worn("LeftLowerLeg"), ribbon, Child(ribbon, "RibbonEnd", 0, -.05f, .02f), knee,
                Child(Worn("LeftUpperLeg"), "Garter", -.07f, -.2f, .03f), Child(Worn("Spine"), "Belt", .1f, .08f, .1f));
            Block("Buckle", Worn("LeftLowerArm"), new Vector3(-.1f, .04f, 0), 20);
            var contact = Child(Worn("LeftUpperLeg"), "Socket", .05f, -.25f, .06f).gameObject.AddComponent(Find("VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver"));
            contact.GetType().GetField("position").SetValue(contact, new Vector3(.02f, -.01f, .03f));

            studio.main = BodyMainParams.Default(); studio.cloth.enabled = false; studio.toggle.enabled = false;
            studio.main.legLength = SymmetricFloat.Create(1.2f); studio.main.armLength = SymmetricFloat.Create(1.15f); studio.main.torsoLength = 1.1f;
            studio.main.thighThickness = SymmetricFloat.Create(1.3f); studio.main.calfThickness = SymmetricFloat.Create(1.4f); studio.main.armThickness = SymmetricFloat.Create(1.25f);
            UnityEditor.Animations.AnimatorController controller = null; GameObject plain = null, switched = null;
            try
            {
                plain = Object.Instantiate(root);
                controller = Switch("Wardrobe", "Wardrobe/Outfit");
                switched = Object.Instantiate(root);
                // A build takes assets that are no files into its own folder and first deletes the one of an avatar with the same name.
                foreach (var avatar in new[] { plain, switched })
                {
                    avatar.name = avatar == plain ? "RigPlain" : "RigSwitched";
                    var animator = avatar.GetComponent<Animator>(); animator.avatar = Object.Instantiate(animator.avatar);
                    foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.sharedMesh = Object.Instantiate(r.sharedMesh);
                    foreach (var r in avatar.GetComponentsInChildren<MeshFilter>(true)) if (!AssetDatabase.Contains(r.sharedMesh)) r.sharedMesh = Object.Instantiate(r.sharedMesh);
                    AvatarProcessor.ProcessAvatar(avatar);
                }

                Transform[] Built(GameObject avatar, string name) => avatar.GetComponentsInChildren<Transform>(true).Where(t => t.name == name || t.name.StartsWith(name + "$")).ToArray();
                Transform One(GameObject avatar, string name) => Built(avatar, name).First();
                Require(One(switched, "Ribbon").parent.name.StartsWith("Outfit$") && One(plain, "Ribbon").parent.name.StartsWith("LeftLowerLeg"), own + ": the switch of Modular Avatar is not where the check expects it");
                float moved = Vector3.Distance(One(plain, "LeftLowerLeg").InverseTransformPoint(One(plain, "Ribbon").position), armature.Find("Hips/LeftUpperLeg/LeftLowerLeg").InverseTransformPoint(ribbon.position));
                Require(moved > .05f, own + ": the length of the leg does not move the ribbon");

                Vector3[] Corners(Transform t) => new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward }.Select(t.TransformPoint).ToArray();
                void Same(string what, Vector3[] a, Vector3[] b) => Require(Apart(a, b) < 1e-4f, $"on a bone with {own}: {what} of the switched outfit is {Apart(a, b) * 1000:F1} mm off");
                void Compare(string when)
                {
                    foreach (string name in new[] { "Ribbon", "RibbonEnd", "Knee_Helper", "Garter", "Belt", "Buckle", "Socket", "Hips", "LeftFoot" })
                        Same(name + when, Corners(One(switched, name)), Corners(One(plain, name)));
                    Vector3 Contact(GameObject avatar) { var c = One(avatar, "Socket").GetComponent(contact.GetType()); return c.transform.TransformPoint((Vector3)c.GetType().GetField("position").GetValue(c)); }
                    Same("the contact" + when, new[] { Contact(switched) }, new[] { Contact(plain) });
                    Same("the mesh" + when, Baked(One(switched, "Extras").GetComponent<SkinnedMeshRenderer>()), Baked(One(plain, "Extras").GetComponent<SkinnedMeshRenderer>()));
                    if (own != "a collider") return;
                    foreach (string bone in new[] { "LeftUpperLeg", "LeftLowerLeg", "LeftLowerArm" })
                    {
                        Transform[] a = Built(switched, bone), b = Built(plain, bone);
                        Require(a.Length == 2 && b.Length == 2, bone + ": the outfit bone with the collider is missing");
                        for (int i = 0; i < 2; i++) Same($"{a[i].name}{when}", Corners(a[i]), Corners(b[i]));
                    }
                }
                Compare("");
                foreach (var avatar in new[] { plain, switched }) avatar.transform.Find("Armature/Hips/LeftUpperLeg/LeftLowerLeg").localRotation = Quaternion.Euler(50, 0, 0);
                Compare(" with a bent knee");
            }
            finally
            {
                Object.DestroyImmediate(plain); Object.DestroyImmediate(switched); AvatarProcessor.CleanTemporaryAssets();
                Object.DestroyImmediate(mesh.sharedMesh); Object.DestroyImmediate(root); Destroy(controller);
            }
        }
    }

    // Outfits that each have an MA Scale Adjuster on the same bone all follow the thickness of that bone in the build,
    // like an outfit without one whose mesh already has the adjusted shape.
    static void ScaleAdjustersOfSeveralOutfits()
    {
        foreach (var (switched, oblique, own) in new[] { (false, false, false), (true, false, false), (false, true, false), (false, false, true), (true, true, true) })
        {
            string which = (switched ? "switched" : "unswitched") + (oblique ? ", oblique" : "") + (own ? ", avatar with its own adjuster" : "");
            Avatar(rig: bone => { foreach (int s in new[] { -1, 1 }) bone(s < 0 ? "LeftFoot" : "RightFoot").localPosition = new Vector3(.28f * s, -.34f, .1f); });
            var armature = root.transform.Find("Armature"); var hips = BoneOf("Hips"); var calf = BoneOf("LeftLowerLeg");
            // The bones of outfit B have other names, axes and places than those of the avatar.
            Transform Outfit(string name, string suffix)
            {
                var outfit = Child(root.transform, name, 0, 0);
                var merged = Object.Instantiate(armature.gameObject, outfit).transform; merged.name = "Armature";
                foreach (var t in merged.GetComponentsInChildren<Transform>()) if (t != merged) t.name += suffix;
                var merge = merged.gameObject.AddComponent<ModularAvatarMergeArmature>(); merge.mergeTarget.Set(armature.gameObject); merge.suffix = suffix;
                return merged.GetComponentsInChildren<Transform>().First(t => t.name == "LeftLowerLeg" + suffix);
            }
            Transform a = Outfit("OutfitA", ""), b = Outfit("OutfitB", "_B"), plain = Outfit("Plain", "");
            b.localPosition += new Vector3(.03f, -.02f, .01f); b.localRotation = Quaternion.Euler(0, 0, 90);
            var meshes = new[] { PerBone("MeshA", root.transform, a), PerBone("MeshB", root.transform, b), PerBone("Reference", root.transform, plain, plain) };
            foreach (var r in meshes) r.rootBone = hips;
            const float Size = 1.2f;
            meshes[2].sharedMesh.vertices = meshes[0].sharedMesh.vertices.Select(v => a.position + (v - a.position) * Size)
                .Concat(meshes[1].sharedMesh.vertices.Select(v => b.position + (v - b.position) * Size)).ToArray();
            foreach (var bone in new[] { a, b }) bone.gameObject.AddComponent<ModularAvatarScaleAdjuster>().Scale = Vector3.one * Size;
            if (own) calf.gameObject.AddComponent<ModularAvatarScaleAdjuster>().Scale = Vector3.one * 1.1f;

            studio.main = BodyMainParams.Default(); studio.cloth.enabled = false; studio.toggle.enabled = false;
            studio.protection.enableObliqueBoneScale = oblique;
            studio.main.legLength = SymmetricFloat.Create(1.2f); studio.main.calfThickness = SymmetricFloat.Create(1.6f);
            var sources = meshes.Select(r => r.sharedMesh).ToArray();
            UnityEditor.Animations.AnimatorController controller = null; GameObject copy = null;
            try
            {
                if (switched) controller = Switch("OutfitA", "OutfitB");
                copy = Object.Instantiate(root);
                AvatarProcessor.ProcessAvatar(copy);
                Vector3[] Built(string name) => Baked(copy.transform.Find(name).GetComponent<SkinnedMeshRenderer>());
                Vector3[] want = Built("Reference");
                foreach (string name in new[] { "MeshA", "MeshB" })
                {
                    float off = Apart(Built(name), want.Skip(name == "MeshA" ? 0 : 3).Take(3).ToArray());
                    Require(off < 1e-4f, $"{which}: {name} is {off * 1000:F1} mm off");
                }
            }
            finally
            {
                Object.DestroyImmediate(copy); AvatarProcessor.CleanTemporaryAssets();
                foreach (var mesh in sources) Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root); Destroy(controller);
            }
        }
    }

    // Each state of the in-game toggle gives the avatar and its outfits the shape that a build without the toggle has, down to the floor height
    // for the state that the avatar starts in.
    static void ToggleStatesLikeStaticBuilds()
    {
        foreach (var (multi, own, switched, startCustom) in new[] { (false, false, false, false), (true, false, false, false), (false, true, true, false), (false, false, true, true), (true, true, false, true) })
        {
            string which = (multi ? "presets" : "binary") + (own ? ", avatar with its own adjuster" : "") + (switched ? ", switched outfits" : "") + (startCustom ? ", starts in the custom shape" : "");
            Avatar(rig: bone => { foreach (string side in new[] { "Left", "Right" }) Child(bone(side + "UpperLeg"), side + "Leg_Twist", 0, -.2f); });
            Object.DestroyImmediate(body.gameObject);
            var armature = root.transform.Find("Armature"); var hips = BoneOf("Hips");
            // Outfit B has bones with other names, axes and places. Outfit C has a thigh bone that Modular Avatar keeps.
            SkinnedMeshRenderer Outfit(string name, string suffix, Action<Transform> thigh)
            {
                var outfit = Child(root.transform, name, 0, 0);
                var merged = Object.Instantiate(armature.gameObject, outfit).transform; merged.name = "Armature";
                Transform Worn(string bone) => merged.GetComponentsInChildren<Transform>().First(t => t.name == bone);
                var bones = new[] { "LeftUpperLeg", "LeftLeg_Twist", "LeftLowerLeg", "LeftFoot" }.Select(Worn).ToArray();
                foreach (var t in merged.GetComponentsInChildren<Transform>()) if (t != merged) t.name += suffix;
                var merge = merged.gameObject.AddComponent<ModularAvatarMergeArmature>(); merge.mergeTarget.Set(armature.gameObject); merge.suffix = suffix;
                thigh(bones[0]);
                var mesh = PerBone("Mesh" + name, root.transform, bones); mesh.rootBone = hips; return mesh;
            }
            Vector3 factor = Vector3.one * 1.2f;
            var meshes = new[]
            {
                PerBone("Skin", root.transform, new[] { "Hips", "LeftUpperLeg", "LeftLeg_Twist", "LeftLowerLeg", "LeftFoot", "RightUpperLeg", "RightLowerLeg", "RightFoot" }.Select(BoneOf).ToArray()),
                Outfit("A", "", _ => { }),
                Outfit("B", "_B", t =>
                {
                    t.localPosition += new Vector3(.03f, -.02f, .01f); t.localRotation = Quaternion.Euler(0, 0, 90);
                    t.gameObject.AddComponent<ModularAvatarScaleAdjuster>().Scale = factor;
                }),
                Outfit("C", "", t =>
                {
                    t.gameObject.AddComponent(Find("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider"));
                    t.gameObject.AddComponent<ModularAvatarScaleAdjuster>().Scale = factor;
                }),
            };
            if (own) BoneOf("LeftUpperLeg").gameObject.AddComponent<ModularAvatarScaleAdjuster>().Scale = new Vector3(1.1f, 1, 1.25f);
            var sources = meshes.Select(r => r.sharedMesh).ToArray();

            studio.cloth.enabled = false; studio.protection.enableObliqueBoneScale = false;
            // The Animator of a humanoid holds the joints: the toggle leaves the longer legs out.
            BodyMainParams Shape(float thigh, float leg)
            {
                var m = BodyMainParams.Default(); m.thighThickness = SymmetricFloat.Create(thigh); m.legLength = SymmetricFloat.Create(leg); if (thigh > 1) m.overallHeight = 1.1f; return m;
            }
            BodyMainParams custom = Shape(1.5f, 1.2f), thin = Shape(.8f, 1);
            var shapes = multi ? new[] { BodyMainParams.Default(), thin, custom } : new[] { BodyMainParams.Default(), custom };
            BodyMainParams Joints(BodyMainParams m) { m.legLength = SymmetricFloat.Create(1); return m; }
            UnityEditor.Animations.AnimatorController controller = null; var built = new List<GameObject>();
            GameObject Build(string name, BodyMainParams main, bool toggle)
            {
                studio.main = main;
                studio.toggle.enabled = false;
                if (toggle && multi)
                {
                    Presets(shapes.Select((_, i) => "Shape" + i).ToArray());
                    for (int i = 0; i < shapes.Length; i++) studio.toggle.presets[i].main = shapes[i];
                }
                studio.toggle.enabled = toggle;
                studio.toggle.mode = multi ? BodyToggleMode.MultiPreset : BodyToggleMode.Binary;
                studio.toggle.defaultToCustom = startCustom; studio.toggle.defaultPresetIndex = startCustom ? shapes.Length - 1 : 0;
                var copy = Object.Instantiate(root); copy.name = "Toggle" + name; built.Add(copy);
                // A build takes assets that are no files into its own folder and first deletes the one of an avatar with the same name.
                var animator = copy.GetComponent<Animator>(); animator.avatar = Object.Instantiate(animator.avatar);
                foreach (var r in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.sharedMesh = Object.Instantiate(r.sharedMesh);
                AvatarProcessor.ProcessAvatar(copy);
                return copy;
            }
            Vector3[] Built(GameObject avatar, string name) => Baked(avatar.transform.Find(name).GetComponent<SkinnedMeshRenderer>());

            try
            {
                if (switched) controller = Switch("A", "B", "C");
                var still = shapes.Select((m, i) => Build("Static" + i, Joints(m), false)).ToArray();
                var live = Build("Live", custom, true);
                var fx = live.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
                var clips = fx.animationClips.Distinct().Where(c => c.name.StartsWith("BS_Toggle_State_")).OrderBy(c => c.name).ToArray();
                Require(clips.Length == shapes.Length, $"{which}: {clips.Length} clips for {shapes.Length} states");
                foreach (var clip in clips)
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                        Require(AnimationUtility.GetAnimatedObject(live, binding) != null, $"{which}: {clip.name} animates {binding.type.Name} {binding.propertyName} of {binding.path}, which is not there");
                Require(!clips.SelectMany(AnimationUtility.GetCurveBindings).Any(b => b.propertyName.StartsWith("m_LocalPosition") && b.path.EndsWith("LowerLeg")), which + ": a clip moves a knee");

                Require(Apart(Built(still[0], "Skin"), Built(still[shapes.Length - 1], "Skin")) > .05f, which + ": the custom shape is the same as the default");
                // A humanoid pose would override the bones. The Animator still holds the pose from before the build: a fresh one instead.
                Object.DestroyImmediate(live.GetComponent<Animator>()); live.AddComponent<Animator>();
                if (startCustom) Close(live.GetComponent<VRCAvatarDescriptor>().ViewPosition.y, still[shapes.Length - 1].GetComponent<VRCAvatarDescriptor>().ViewPosition.y, which + ": view height");
                Transform Pelvis(GameObject avatar) => avatar.transform.Find("Armature/Hips");
                void Compare(int state, string when)
                {
                    float floor = Pelvis(still[state]).position.y - Pelvis(live).position.y;
                    if (startCustom && state == shapes.Length - 1) Require(Mathf.Abs(floor) < 1e-4f, $"{which}, {when}: the floor is {floor * 1000:F1} mm off");
                    foreach (var r in meshes)
                    {
                        float off = Apart(Built(live, r.name).Select(v => v + Vector3.up * floor).ToArray(), Built(still[state], r.name));
                        Require(off < 1e-4f, $"{which}, {when}: {r.name} is {off * 1000:F1} mm off");
                    }
                }
                Compare(0, "before any animation");
                for (int i = 0; i < clips.Length; i++) { clips[i].SampleAnimation(live, 0); Compare(i, "state " + i); }
                clips[0].SampleAnimation(live, 0); Compare(0, "back in the first state");
            }
            finally
            {
                foreach (var copy in built) Object.DestroyImmediate(copy);
                AvatarProcessor.CleanTemporaryAssets();
                foreach (var mesh in sources) Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root); Destroy(controller);
            }
        }
    }

    // Heels that come with an outfit are part of the floor height in the preview, on top of the user's floor marker.
    static void FloorUnderMergedShoes()
    {
        foreach (bool marker in new[] { false, true })
        {
            Avatar(); studio.main.overallHeight = 1.2f; studio.cloth.enabled = false;
            var armature = root.transform.Find("Armature");
            var outfit = Child(root.transform, "Outfit", 0, 0);
            var merged = Object.Instantiate(armature.gameObject, outfit).transform; merged.name = "Armature";
            merged.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(armature.gameObject);
            var feet = new[] { "Left", "Right" }.Select(side => merged.Find($"Hips/{side}UpperLeg/{side}LowerLeg/{side}Foot")).ToArray();
            var mesh = PerBone("Heels", outfit, feet);
            mesh.sharedMesh.vertices = mesh.sharedMesh.vertices.Select(v => v + Vector3.down * .12f).ToArray();
            if (marker) Child(feet[0], "Marker", 0, -.12f).gameObject.AddComponent<ModularAvatarFloorAdjuster>();
            GameObject copy = null;
            try
            {
                float Shown(object floor)
                {
                    var args = new object[] { root, BodyStudioBoneResolver.Resolve(root), studio.main, studio.fine, studio.protection, null, null, 0f, 0f, floor, null };
                    Call(null, Resolver, "ComputePrePostBoneMatricesInternal", args);
                    return ((Dictionary<Transform, Matrix4x4>)args[6])[armature.Find("Hips")].m13;
                }
                BodyStudioBoneResolver.InvalidateCache(root);
                float hips = Shown(Call(null, Resolver, "PreviewFloor", root, Call(null, Resolver, "FloorMarkers", root)));
                copy = Object.Instantiate(root);
                AvatarProcessor.ProcessAvatar(copy);
                Close(hips, copy.transform.Find("Armature/Hips").position.y, "hips above the floor in heels, marker " + marker);
                outfit.tag = "EditorOnly"; BodyStudioBoneResolver.InvalidateCache(root);
                float barefoot = Shown(Call(null, Resolver, "PreviewFloor", root, Array.Empty<Component>()));
                Require(marker || hips - barefoot > .005f, "the heels do not change the floor height");
            }
            finally
            {
                Object.DestroyImmediate(copy); AvatarProcessor.CleanTemporaryAssets();
                Object.DestroyImmediate(mesh.sharedMesh); Object.DestroyImmediate(root);
            }
        }
    }

    static void FloorRules()
    {
        Avatar(); studio.main = BodyMainParams.Default(); studio.protection.floorOffsetY = .05f;
        Child(root.transform.Find("Armature"), "Prop", .3f, .5f);
        var post = Post(out var pre);
        Close(At(post, "Prop").y, At(pre, "Prop").y, "object beside the hips");
        Close(At(post, "Hips").y, At(pre, "Hips").y - .05f, "hips");

        Child(root.transform, "Marker", 0, .03f).gameObject.AddComponent<ModularAvatarFloorAdjuster>();
        var off = Child(root.transform, "OldOutfit", 0, 0); off.tag = "EditorOnly";
        Child(off, "OldMarker", 0, .2f).gameObject.AddComponent<ModularAvatarFloorAdjuster>();
        BodyStudioBoneResolver.InvalidateCache(root);
        object floor = Call(null, Resolver, "PreviewFloor", root, Call(null, Resolver, "FloorMarkers", root));
        var args = new object[] { root, BodyStudioBoneResolver.Resolve(root), studio.main, studio.fine, studio.protection, null, null, 0f, 0f, floor, null };
        Call(null, Resolver, "ComputePrePostBoneMatricesInternal", args);
        Close(At((Dictionary<Transform, Matrix4x4>)args[6], "Hips").y, At(pre, "Hips").y - .08f, "hips with a second marker that is not uploaded");
        Require(!BodyStudioBoneResolver.RunDoctorChecks(root, studio).Any(w => w.Code == "BS_MA_FLOOR_CONFLICT"), "conflict with a marker that is not uploaded");
    }

    static void TwoStudios()
    {
        Avatar(); studio.main.overallHeight = 1.1f;
        float want = At(Post(out _), "Head").y;
        var old = Child(root.transform, "OldPrefab", 0, 0); old.SetAsFirstSibling();
        old.gameObject.AddComponent<MacaronBodyStudio>().main.overallHeight = .9f;
        using (new OverrideTemporaryDirectoryScope(Folder)) AvatarProcessor.ProcessAvatar(root);
        Close(root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head).position.y, want, "head height in the build");
    }

    static void PoseClone()
    {
        Avatar(); studio.main.overallHeight = 1.2f;
        Child(Child(root.transform, "Hidden", 0, 0), "Under", 0, 1);
        root.transform.Find("Hidden").tag = "EditorOnly";
        root.transform.Find("Hidden").SetAsFirstSibling();
        string Pose(GameObject go) => string.Join("|", go.GetComponentsInChildren<Transform>(true).Where(t => t != go.transform)
            .Select(t => t.name + t.localPosition.ToString("F5") + t.localRotation.ToString("F5") + t.localScale.ToString("F5")));
        var pose = Find("lilMCR.BodyStudio.BodyStudioPosePreview");
        var clip = new AnimationClip(); GameObject clone = null, other = Object.Instantiate(root);
        clip.SetCurve("Armature/Hips/Spine", typeof(Transform), "localPosition.z", AnimationCurve.Constant(0, 1, .1f));
        try
        {
            Object.DestroyImmediate(other.transform.Find("Hidden").gameObject);
            string rest = Pose(other);
            Require((bool)Call(null, pose, "Sample", root, Enum.ToObject(Find("lilMCR.BodyStudio.BodyStudioPoseKind"), 4), clip, 0f), "pose preview did not start");
            clone = Object.Instantiate(root);
            Object.DestroyImmediate(clone.transform.Find("Hidden").gameObject);
            Require(Pose(clone) != rest, "pose without effect");
            Call(null, pose, "RestoreRestPoseOnClone", clone);
            Require(Pose(clone) == rest, "a manual bake keeps the pose");
            other.transform.Find("Armature/Hips").localPosition += Vector3.right; rest = Pose(other);
            Call(null, pose, "RestoreRestPoseOnClone", other);
            Require(Pose(other) == rest, "another avatar was changed");
        }
        finally
        {
            Call(null, pose, "Stop");
            Object.DestroyImmediate(clip); Object.DestroyImmediate(clone); Object.DestroyImmediate(other);
        }
    }

    // The solver and the window measure the skeleton of the scene, which stands in another pose during the pose preview.
    static void PoseIsNotMeasured()
    {
        Avatar(); EditorWindow w = null;
        var pose = Find("lilMCR.BodyStudio.BodyStudioPosePreview"); var resolver = Find("lilMCR.BodyStudio.BodyStudioBoneResolver");
        var clip = new AnimationClip(); clip.SetCurve("Armature", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, 0));
        var hips = root.transform.Find("Armature/Hips"); var upright = hips.localRotation;
        bool Posed() => (bool)pose.GetProperty("IsActive", All).GetValue(null);
        void LieDown()
        {
            Require((bool)Call(null, pose, "Sample", root, Enum.ToObject(Find("lilMCR.BodyStudio.BodyStudioPoseKind"), 4), clip, 0f), "pose preview did not start");
            hips.localRotation = Quaternion.Euler(80, 0, 0);
        }
        var preset = BodyStudioPreset.GetAnimeArchetypePresets().First(p => p.targets.useAdaptiveTargets && p.targets.targetHeightMeters > .3f);
        try
        {
            var map = Call(null, resolver, "Resolve", root);
            BodyMainParams Solve(Type type, string method) => ((BodyStudioPresetData)Call(null, type, method, root, map, preset)).main;
            Call(null, pose, "Stop"); BodyMainParams want = Solve(resolver, "SolveAdaptivePreset");
            LieDown();
            var lying = Solve(resolver, "SolveAdaptivePreset");
            Require(Mathf.Abs(lying.headSize - want.headSize) + Mathf.Abs(lying.overallHeight - want.overallHeight) > .02f, "the pose changes nothing, the test covers nothing");
            Call(null, resolver, "InvalidateCache", root);
            var got = Solve(Find("lilMCR.BodyStudio.BodyStudioPresetView"), "SolveFromRestPose");
            Close(got.headSize, want.headSize, "head size of a preset chosen during the pose");
            Close(got.overallHeight, want.overallHeight, "height of a preset chosen during the pose");
            Require(!Posed() && hips.localRotation == upright, "the pose stays");

            w = Open(); Tick(w);
            float Height0() => ((BodyBaselineProfile)Win.GetField("cachedBaselineProfile", All).GetValue(w)).HeightMeters;
            float Original() => ((BodyEstimatedMetrics)Win.GetField("cachedBaseMetrics", All).GetValue(w)).OriginalHeightMeters;
            float height = Height0(), original = Original(); Require(height > .5f && original > .5f, "fixture");
            LieDown(); Call(w, Win, "HandleUndoRedo"); Tick(w);
            Close(Original(), original, "original height after an Undo during the pose"); Close(Height0(), height, "baseline after an Undo during the pose");
            BodyStudioPreviewState.NotifyTopologyChanged(); LieDown(); Tick(w);
            Close(Original(), original, "original height after a mesh change during the pose"); Close(Height0(), height, "baseline after a mesh change during the pose");
            LieDown(); Tick(w); Require(Posed(), "the regular refresh ends the pose");
            studio.main.overallHeight += .02f; Tick(w); Tick(w);
            Close(Original(), original, "original height after an Inspector edit during the pose"); Close(Height0(), height, "baseline after an Inspector edit during the pose");
        }
        finally
        {
            Call(null, pose, "Stop");
            if (w != null) Object.DestroyImmediate(w);
            Object.DestroyImmediate(clip);
        }
    }

    // An EditorOnly mesh is not in the build: the preview must not fit the clothes to it.
    static void EditorOnlyIsNoBody()
    {
        Avatar();
        var used = Skinned("Shinano_kisekae", root.transform, BoneOf("Hips"), .14f);
        var spare = Child(root.transform, "Spare", 0, 0); Skinned("Dress", spare, BoneOf("Hips"), .17f);
        object Signature() => Call(null, Filter, "ComputeAvatarTopologySignature", root, null, null);
        object before = Signature();
        body.tag = "EditorOnly"; spare.tag = "EditorOnly";
        Require(!before.Equals(Signature()), "the preview does not notice the tag");
        var cloth = BodyClothSettings.Default();
        foreach (bool picked in new[] { false, true })
        {
            if (picked) cloth.bodyReferenceRenderers.Add(body);
            var found = BodyStudioClothingDetector.Detect(root, cloth);
            Require(found.BodyRenderers.Count == 1 && found.BodyRenderers[0] == used && found.ClothingTargets.Count == 0,
                $"picked={picked}: body [{string.Join(",", found.BodyRenderers.Select(r => r.name))}] clothes [{string.Join(",", found.ClothingTargets.Select(t => t.Renderer.name))}]");
        }
    }

    // Only a preset is a preset: another JSON would silently reset the proportions.
    static void PresetFiles()
    {
        bool Reads(string json, out BodyStudioPresetData data) => BodyStudioPreset.TryFromJson(json, out data, out _);
        string report = JsonUtility.ToJson(System.Activator.CreateInstance(Find("lilMCR.BodyStudio.BodyStudioDiagnosticReport")));
        Require(report.Contains("\"main\""), "fixture");
        foreach (string json in new[] { "{}", "{\"foo\":1}", "{\"version\":1,\"presets\":[]}", report })
            Require(!Reads(json, out _), "taken for a preset: " + json.Substring(0, Math.Min(40, json.Length)));
        var draft = BodyStudioDraft.Default(); draft.main.overallHeight = 1.2f;
        string export = BodyStudioPreset.ToJson(draft, "presets");
        Require(Reads(export, out var back) && back.name == "presets" && Mathf.Abs(back.main.overallHeight - 1.2f) < 1e-5f, "an export does not load");
        // Exports of older versions know fewer values.
        Require(Reads("{\"name\":\"Old\",\"main\":{\"overallHeight\":1.1}}", out back) && Mathf.Abs(back.main.overallHeight - 1.1f) < 1e-5f
            && back.main.headSize == 1f && back.fine.spineLength == 1f, "an export with fewer values does not load");

        var store = Find("lilMCR.BodyStudio.BodyStudioUserPresetStore");
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lilMCRBodyChecks_" + Guid.NewGuid().ToString("N"));
        string Names() => string.Join(",", ((IReadOnlyList<BodyStudioPresetData>)Call(null, store, "LoadAll", true)).Select(p => p.name).OrderBy(n => n, StringComparer.Ordinal));
        Call(null, store, "SetOverrideDirectoryForTests", dir);
        try
        {
            var saved = (BodyStudioPresetData)Call(null, store, "SaveNew", "presets", "presets", draft);
            Require(saved != null && Names() == "presets", "a preset with the name presets is lost: " + Names());
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "library.json"), "{\"version\":1,\"presets\":[" + BodyStudioPreset.ToJson(draft, "A") + "," + BodyStudioPreset.ToJson(draft, "B") + "]}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "other.json"), "{\"foo\":1}");
            Require(Names() == "A,B,presets", "library file: " + Names());
            Require((bool)Call(null, store, "Rename", saved.id, "C", "") && Names() == "A,B,C", "rename: " + Names());
            Require((bool)Call(null, store, "Delete", saved.id) && Names() == "A,B", "delete: " + Names());
        }
        finally
        {
            Call(null, store, "SetOverrideDirectoryForTests", (string)null);
            if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
        }
    }

    static void WindowFollowsEdits()
    {
        Avatar(); var dress = Skinned("Dress", root.transform, BoneOf("Hips"), .17f); var w = Open();
        try
        {
            Tick(w);
            Call(w, Win, "MutateDraft", "Exclude", (Action<BodyStudioDraft>)(d => d.cloth.excludedRenderers.Add(dress)));
            // The next Layout event refreshes, not the one after 2 s.
            Require((bool)Win.GetProperty("CachesAreStale", All).GetValue(w), "the clothing list stays empty after an edit");
            Tick(w); Require(!(bool)Win.GetProperty("CachesAreStale", All).GetValue(w), "the window refreshes with every event");
            var found = (BodyClothingClassification)Win.GetField("cachedClothing", All).GetValue(w);
            Require(found != null && found.ClothingTargets.Single().Renderer == dress && found.ClothingTargets[0].IsExcludedByUser, "the clothing list after an edit");

            Require((bool)Call(w, Win, "ApplyDraft") && !w.hasUnsavedChanges, "apply");
            Call(w, Win, "SetActivePresetName", "X");
            Require(w.hasUnsavedChanges && Dirty(w), "the name of a saved preset is not seen as a change");
            Require((bool)Call(w, Win, "ApplyDraft") && studio.activePresetName == "X" && !w.hasUnsavedChanges, "the name of a saved preset is not applied");
        }
        finally { Object.DestroyImmediate(w); }
    }

    static void WindowKeepsAvatar()
    {
        Avatar(); var first = root; var w = Open(); var selected = Selection.objects;
        Avatar(); var second = root; GameObject marker = null;
        try
        {
            Selection.activeGameObject = second;
            Call(w, Win, "OnDisable"); Call(w, Win, "OnEnable");
            Require((GameObject)Win.GetField("avatar", All).GetValue(w) == first, "a script reload switches to the selected avatar");

            var dirty = Win.GetField("cachesDirty", All); dirty.SetValue(w, false);
            Call(w, Win, "OnHierarchyChanged"); Require(!(bool)dirty.GetValue(w), "unchanged hierarchy drops the caches");
            var visible = first.GetComponentInChildren<SkinnedMeshRenderer>().gameObject;
            visible.SetActive(false); Call(w, Win, "OnHierarchyChanged");
            Require((bool)dirty.GetValue(w), "a switched-off body keeps the old measurements"); visible.SetActive(true);

            // The last step before the edits; the one Undo below has to end up here.
            Undo.IncrementCurrentGroup(); marker = new GameObject("BodyUndoMarker"); Undo.RegisterCreatedObjectUndo(marker, "marker");
            float height = Draft(w).main.overallHeight;
            Undo.IncrementCurrentGroup(); Height(w, 1.2f); Undo.IncrementCurrentGroup(); Height(w, height); Undo.IncrementCurrentGroup();
            second.GetComponentInChildren<MacaronBodyStudio>().main.overallHeight = .9f;
            Call(w, Win, "SetAvatar", second);
            Undo.PerformUndo();
            Close(Draft(w).main.overallHeight, .9f, "Undo wrote a value of the old avatar");
        }
        finally
        {
            Selection.objects = selected;
            // Leaves no Redo step that brings the marker back.
            if (marker == null && !ReferenceEquals(marker, null)) Undo.PerformRedo();
            if (marker != null) Undo.ClearUndo(marker);
            Object.DestroyImmediate(w); Object.DestroyImmediate(marker); Object.DestroyImmediate(first); Object.DestroyImmediate(second);
        }
    }

    static void FlatPreviewSignature()
    {
        Avatar();
        var type = Find("lilMCR.BodyStudio.BodyStudioAvatarPreview2D");
        var view = System.Activator.CreateInstance(type); var other = new Material(body.sharedMaterial);
        try
        {
            object Signature() => Call(view, type, "ComputeAvatarRendererSignature", root);
            object before = Signature();
            Require(before.Equals(Signature()), "signature is not stable");
            body.sharedMaterial = other;
            Require(!before.Equals(Signature()), "a new material keeps the old picture");
        }
        finally { ((IDisposable)view).Dispose(); Object.DestroyImmediate(other); }
    }

    // Tubes around both thighs. The cloth follows its leg only halfway, so thicker legs push it, and each leg into the other.
    static SkinnedMeshRenderer Thighs(string name, Func<float, float, float> radius, float follow, Vector3? button = null)
    {
        const int around = 40, along = 50;
        var bones = new[] { BoneOf("Hips"), BoneOf("LeftUpperLeg"), BoneOf("RightUpperLeg") };
        var v = new List<Vector3>(); var w = new List<BoneWeight>(); var t = new List<int>();
        for (int leg = 1; leg <= 2; leg++)
        {
            int start = v.Count;
            for (int y = 0; y <= along; y++)
                for (int x = 0; x < around; x++)
                {
                    float a = x * Mathf.PI * 2 / around, h = y / (float)along;
                    v.Add(new Vector3(bones[leg].position.x + Mathf.Cos(a) * radius(a, h), .6f + .33f * h, Mathf.Sin(a) * radius(a, h)));
                    w.Add(new BoneWeight { boneIndex0 = leg, weight0 = follow, boneIndex1 = 0, weight1 = 1 - follow });
                }
            for (int y = 0; y < along; y++)
                for (int x = 0; x < around; x++)
                {
                    int i = start + y * around + x, j = start + y * around + (x + 1) % around;
                    t.AddRange(new[] { i, i + around, j, j, i + around, j + around });
                }
        }
        if (button is Vector3 at)
        {
            int start = v.Count;
            foreach (var o in new[] { new Vector3(-.005f, 0, 0), new Vector3(.005f, 0, 0), new Vector3(0, .009f, 0), new Vector3(0, .004f, .004f) })
            {
                v.Add(at + o); w.Add(new BoneWeight { boneIndex0 = 1, weight0 = follow, boneIndex1 = 0, weight1 = 1 - follow });
            }
            foreach (int i in new[] { 0, 1, 3, 1, 2, 3, 2, 0, 3, 0, 2, 1 }) t.Add(start + i);
        }
        var go = new GameObject(name); go.transform.SetParent(root.transform, false);
        var mesh = new Mesh { name = name, vertices = v.ToArray(), triangles = t.ToArray(), boneWeights = w.ToArray() };
        mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
        mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * go.transform.localToWorldMatrix).ToArray();
        AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + name + ".asset"));
        var r = go.AddComponent<SkinnedMeshRenderer>();
        r.sharedMesh = mesh; r.bones = bones; r.rootBone = bones[0]; r.localBounds = mesh.bounds; r.sharedMaterial = body.sharedMaterial;
        return r;
    }

    static Vector3[] Baked(SkinnedMeshRenderer r)
    {
        var mesh = new Mesh();
        try { r.BakeMesh(mesh, true); return mesh.vertices.Select(r.transform.TransformPoint).ToArray(); }
        finally { Object.DestroyImmediate(mesh); }
    }

    static void Whole(string where, int[] tris, Vector3[] plain, Vector3[] fitted, int button)
    {
        int torn = 0, moved = 0;
        for (int i = 0; i < tris.Length; i++)
        {
            int a = tris[i], b = tris[i % 3 == 2 ? i - 2 : i + 1];
            float ratio = Vector3.Distance(fitted[a], fitted[b]) / Vector3.Distance(plain[a], plain[b]);
            if (ratio > 1.9f || ratio < .5f) torn++;
        }
        for (int i = 0; i < button; i++) if (Vector3.Distance(plain[i], fitted[i]) > .002f) moved++;
        Require(moved > button / 10, $"{where}: only {moved} vertices were moved, the test covers nothing");
        Require(torn == 0, $"{where}: {torn} torn or crushed edges");
        // The button sits on the front of the left leg: its closest cloth vertex must have moved with it.
        int near = Enumerable.Range(0, button).OrderBy(i => Vector3.Distance(plain[i], plain[button])).First();
        float drift = Vector3.Distance(fitted[button] - plain[button], fitted[near] - plain[near]);
        Require(drift < .004f, $"{where}: the button is {drift * 1000:F1} mm off its cloth");
        Debug.Log($"BODY INFO {where}: {moved} of {button} vertices moved");
    }

    static void ClothStaysWhole()
    {
        Avatar();
        var plainBody = body;
        var skin = body = Thighs("Body", (a, h) => .082f, 1f);
        Object.DestroyImmediate(plainBody.gameObject);
        // A patch of the trousers already sits a little inside the skin, as on many outfits.
        var trousers = Thighs("Trousers", (a, h) => Mathf.Sin(a * 3) * Mathf.Sin(h * 9) > .75f ? .0812f : .0845f, .5f, new Vector3(BoneOf("LeftUpperLeg").position.x, .75f, .0865f));
        int[] tris = trousers.sharedMesh.triangles; int button = trousers.sharedMesh.vertexCount - 4;
        studio.main = BodyMainParams.Default(); studio.toggle.enabled = false;
        studio.main.thighThickness = SymmetricFloat.Create(1.35f);

        var post = Post(out var pre);
        var source = trousers.sharedMesh;
        var bodyRefs = new List<(Renderer renderer, Mesh mesh, Renderer weightSource)> { (skin, skin.sharedMesh, null) };
        using (var gpu = new BodyStudioPreviewGPU())
        {
            Vector3[] Shown(bool fit)
            {
                var args = new object[] { trousers, source, bodyRefs, pre, post, studio.cloth, null, null, null, fit };
                var mesh = (Mesh)Call(gpu, typeof(BodyStudioPreviewGPU), "SolvePreviewMesh", args);
                try { trousers.sharedMesh = mesh; return Baked(trousers); }
                finally { trousers.sharedMesh = source; Object.DestroyImmediate(mesh); }
            }
            Whole("preview", tris, Shown(false), Shown(true), button);
        }

        Vector3[] Built(bool fit)
        {
            var copy = Object.Instantiate(root);
            try
            {
                copy.GetComponentInChildren<MacaronBodyStudio>(true).cloth.enabled = fit;
                AvatarProcessor.ProcessAvatar(copy);
                return Baked(copy.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Trousers"));
            }
            finally { Object.DestroyImmediate(copy); AvatarProcessor.CleanTemporaryAssets(); }
        }
        Whole("build", tris, Built(false), Built(true), button);
    }

    // A charm of the shirt lies on top of the sweater. The sweater grows more than the charm, which has to stay outside.
    static void CharmStaysOutside()
    {
        Avatar();
        var plainBody = body;
        body = Thighs("Body", (a, h) => .082f, 1f);
        Object.DestroyImmediate(plainBody.gameObject);
        float leg = BoneOf("LeftUpperLeg").position.x;
        Thighs("Shirt", (a, h) => .084f, .6f, new Vector3(leg, .75f, .0905f));
        Thighs("Sweater", (a, h) => .088f, 1f);
        studio.main = BodyMainParams.Default(); studio.toggle.enabled = false;
        studio.main.thighThickness = SymmetricFloat.Create(1.35f);

        (float charm, float sweater, float shirt) Built(bool fit)
        {
            var copy = Object.Instantiate(root);
            try
            {
                copy.GetComponentInChildren<MacaronBodyStudio>(true).cloth.enabled = fit;
                AvatarProcessor.ProcessAvatar(copy);
                Vector3[] Of(string name) => Baked(copy.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == name));
                bool Front(Vector3 p) => Mathf.Abs(p.x - leg) < .02f && Mathf.Abs(p.y - .75f) < .03f && p.z > 0;
                var shirt = Of("Shirt"); int cloth = shirt.Length - 4;
                return (shirt.Skip(cloth).Min(p => p.z), Of("Sweater").Where(Front).Max(p => p.z), shirt.Take(cloth).Where(Front).Max(p => p.z));
            }
            finally { Object.DestroyImmediate(copy); AvatarProcessor.CleanTemporaryAssets(); }
        }
        var plain = Built(false); var fitted = Built(true);
        Require(plain.charm < plain.sweater, $"the charm stays outside on its own, the test covers nothing {plain}");
        Require(fitted.charm > fitted.sweater && fitted.sweater > fitted.shirt, $"wrong order {fitted}");
        Require(fitted.sweater - plain.sweater < .003f, $"the charm pushes the sweater {plain} {fitted}");
    }

    // Trousers on their own skeleton, attached by VRCFury after Body Studio has run: no fit for the place they are taken from.
    static void VrcFuryClothesAreNotFitted()
    {
        Type Vf(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VF.Model." + name)).FirstOrDefault(x => x != null);
        if (Vf("Feature.ArmatureLink") == null) { Debug.Log("BODY SKIP VRCFury is not installed"); return; }
        Avatar();
        var plainBody = body;
        body = Thighs("Body", (a, h) => .082f, 1f);
        Object.DestroyImmediate(plainBody.gameObject);
        var trousers = Thighs("Trousers", (a, h) => .0845f, 1f);
        var outfit = Child(root.transform, "Outfit", 0, 0);
        var skeleton = Object.Instantiate(root.transform.Find("Armature").gameObject, outfit, false).transform;
        trousers.transform.SetParent(outfit, false);
        trousers.bones = trousers.bones.Select(b => skeleton.GetComponentsInChildren<Transform>().First(x => x.name == b.name)).ToArray();
        trousers.rootBone = trousers.bones[0];
        var source = trousers.sharedMesh.vertices;
        studio.toggle.enabled = false;

        // How far the build moves the vertices of the mesh itself.
        float Fitted(float height, float gap = 0)
        {
            studio.main = BodyMainParams.Default();
            studio.fine.thighGap = SymmetricFloat.Create(gap);
            studio.main.overallHeight = height;
            studio.main.thighThickness = SymmetricFloat.Create(1.25f);
            var copy = Object.Instantiate(root);
            // The build takes assets that are no files into its temporary ones, which are deleted afterwards.
            var animator = copy.GetComponent<Animator>();
            animator.avatar = Object.Instantiate(animator.avatar);
            try
            {
                AvatarProcessor.ProcessAvatar(copy);
                return Apart(copy.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Trousers").sharedMesh.vertices, source);
            }
            finally { Object.DestroyImmediate(copy); AvatarProcessor.CleanTemporaryAssets(); }
        }
        bool Warned() => BodyStudioBoneResolver.RunDoctorChecks(root, studio).Any(w => w.Code == "BS_VRCFURY_LINK" && w.Context is Component c && c.transform == outfit);

        Require(!Warned(), "a warning without a link");
        Require(Fitted(1.03f) > .002f, "the trousers are not fitted without a link, the test covers nothing");
        Require(Fitted(1f, .02f) > .002f, "the trousers are not fitted with moved legs, the test covers nothing");

        object link = System.Activator.CreateInstance(Vf("Feature.ArmatureLink"), true);
        link.GetType().GetField("propBone", All).SetValue(link, trousers.rootBone.gameObject);
        link.GetType().GetField("recursive", All).SetValue(link, true);
        var fury = outfit.gameObject.AddComponent(Vf("VRCFury"));
        fury.GetType().GetField("content", All).SetValue(fury, link);

        Require(Warned(), "no warning for the linked trousers");
        float left = Fitted(1.03f), thicker = Fitted(1f);
        Require(left < 1e-5f, $"the linked trousers are fitted {left * 1000:F1} mm before they are moved");
        Require(thicker > .002f, "thicker legs alone do not move the trousers any more");

        // The state of a prefab from an older VRCFury: it had other fields for the target and the kind of link. Only the legs move here.
        void Old(string field, int value) { var f = link.GetType().GetField(field, All); f.SetValue(link, Enum.ToObject(f.FieldType, value)); }
        link.GetType().GetField("recursive", All).SetValue(link, false);
        link.GetType().GetProperty("Version", All).SetValue(link, 5);
        Old("boneOnAvatar", (int)HumanBodyBones.Hips); Old("linkMode", 0);
        Require(Warned(), "no warning for trousers with an old link");
        left = Fitted(1f, .02f);
        Require(left < 1e-5f, $"the trousers with an old link are fitted {left * 1000:F1} mm before they are moved");
    }

    static readonly Action[] OpenSceneChecks = { HelperBones, LaterControllerKeepsBones, ClothNames, HairIsNoCloth, RigidLock, LockStaysSewn, CharmStaysOutside, MergeOrder, PreviewFollows, PreviewCopiesFollow, PreviewScaleAdjuster, PreviewPlacesExtras,
        SwitchedOutfitLikeUnswitched, ScaleAdjustersOfSeveralOutfits, ToggleStatesLikeStaticBuilds, FloorUnderMergedShoes, FloorRules, TwoStudios, PoseClone, PoseIsNotMeasured, EditorOnlyIsNoBody, PresetFiles, WindowFollowsEdits, WindowKeepsAvatar, FlatPreviewSignature, ClothStaysWhole,
        VrcFuryClothesAreNotFitted, OneMenu, OneMenuContainerOff };

    static void InOpenScene(Action test)
    {
        root = null;
        try { test(); }
        finally
        {
            if (root != null)
            {
                foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (r.sharedMesh != null && !EditorUtility.IsPersistent(r.sharedMesh)) Object.DestroyImmediate(r.sharedMesh);
                Object.DestroyImmediate(root);
            }
        }
    }

    public static string RunOpenScene()
    {
        bool hadFolder = AssetDatabase.IsValidFolder(Folder);
        MacaronCore.EnsureFolder(Folder);
        var log = new System.Text.StringBuilder();
        foreach (Action test in OpenSceneChecks)
        {
            try { InOpenScene(test); log.AppendLine("BODY PASS " + test.Method.Name); }
            catch (Exception e) { log.AppendLine("BODY FAIL " + test.Method.Name + " " + e.GetBaseException()); }
        }
        if (!hadFolder) AssetDatabase.DeleteAsset(Folder);
        return log.ToString();
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { IconBinary, IconPresets, IconBuild, UndoAfterReopen, InspectorReset, InspectorResetDirty, InspectorGuards, StudioDeleted,
            ApplyUndoRedo, PrefabRevert, RenamedOutfitBone, ReorderedBones, InactiveStudioBuild, DisabledStudioBuild, MissingBoneBuild })
        {
            try { test(); Debug.Log("BODY PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("BODY FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        foreach (string line in RunOpenScene().Split(new[] { "\nBODY " }, StringSplitOptions.None))
        {
            if (line.Contains("FAIL ")) { Debug.LogError(line); failed++; }
            else { Debug.Log(line); passed++; }
        }
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log($"BODY RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
