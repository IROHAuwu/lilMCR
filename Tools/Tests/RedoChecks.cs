// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod RedoChecks.Run -logFile <log>
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using Object = UnityEngine.Object;

// Every tool that adds objects to an avatar: Undo must bring back the previous state and Redo the finished one,
// field by field. A component or value that Undo does not know about is lost on redo without any message.
public static class RedoChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRRedoCheck";

    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType(name)).FirstOrDefault(t => t != null) ?? throw new Exception("missing type " + name);

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static object Call(string type, string method, params object[] args)
        => Find(type).GetMethods(All).First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(null, args);

    static object New(string type, params object[] args) => Activator.CreateInstance(Find(type), All, null, args, null);
    static object Get(object target, string field) => target.GetType().GetField(field, All).GetValue(target);

    // Unity raises the near plane of a light to 1% of its range whenever the light is loaded.
    static string Json(Component c) => System.Text.RegularExpressions.Regex.Replace(EditorJsonUtility.ToJson(c, true), "\"m_NearPlane\": [^,\n]*", "");

    static Dictionary<string, string> Snapshot()
    {
        var s = new Dictionary<string, string>();
        void Visit(Transform t, string path)
        {
            path += "/" + t.GetSiblingIndex() + ":" + t.name;
            s[path] = EditorJsonUtility.ToJson(t.gameObject, true);
            int i = 0;
            foreach (var c in t.GetComponents<Component>())
                s[path + " [" + i++ + " " + (c == null ? "missing" : c.GetType().Name) + "]"] = c == null ? "" : Json(c);
            foreach (Transform child in t) Visit(child, path);
        }
        foreach (var go in EditorSceneManager.GetActiveScene().GetRootGameObjects().OrderBy(g => g.name)) Visit(go.transform, "");
        foreach (var m in Object.FindObjectsOfType<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct())
            s["material " + AssetDatabase.GetAssetPath(m)] = EditorJsonUtility.ToJson(m, true);
        return s;
    }

    static void Same(Dictionary<string, string> expected, Dictionary<string, string> actual, string step)
    {
        var diff = new List<string>();
        foreach (var p in expected)
        {
            if (!actual.TryGetValue(p.Key, out string now)) { diff.Add("lost " + p.Key); continue; }
            if (now == p.Value) continue;
            string[] a = p.Value.Split('\n'), b = now.Split('\n');
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            diff.Add("changed " + p.Key + ": " + (i < a.Length ? a[i].Trim() : "") + " -> " + (i < b.Length ? b[i].Trim() : ""));
        }
        diff.AddRange(actual.Keys.Where(k => !expected.ContainsKey(k)).Select(k => "extra " + k));
        Require(diff.Count == 0, step + " (" + diff.Count + "):\n  " + string.Join("\n  ", diff.Take(12)));
    }

    static GameObject avatar;
    static SkinnedMeshRenderer body;

    static Mesh Tube(string name, int bones)
    {
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var w = new List<BoneWeight>(); var t = new List<int>();
        const int rows = 8, columns = 8;
        for (int y = 0; y <= rows; y++)
            for (int x = 0; x <= columns; x++)
            {
                float a = x * Mathf.PI * 2 / columns;
                v.Add(new Vector3(Mathf.Cos(a) * .2f + .3f, y * .2f, Mathf.Sin(a) * .2f));
                uv.Add(new Vector2((float)x / columns, (float)y / rows));
                w.Add(new BoneWeight { boneIndex0 = Mathf.Min(y * bones / (rows + 1), bones - 1), weight0 = 1 });
            }
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
            {
                int i = y * (columns + 1) + x;
                t.AddRange(new[] { i, i + columns + 1, i + 1, i + 1, i + columns + 1, i + columns + 2 });
            }
        var mesh = new Mesh { name = name, vertices = v.ToArray(), uv = uv.ToArray(), triangles = t.ToArray(), boneWeights = w.ToArray() };
        mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
        var delta = new Vector3[v.Count]; delta[3] = Vector3.up * .01f;
        mesh.AddBlendShapeFrame("Blink", 100, delta, null, null);
        return mesh;
    }

    static void NewAvatar()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Undo.ClearAll();
        MacaronCore.EnsureFolder(Folder);
        avatar = new GameObject("RedoCheck");
        avatar.AddComponent<Animator>();
        avatar.AddComponent<VRCAvatarDescriptor>();
        Transform Bone(string name, Transform parent, Vector3 p) { var b = new GameObject(name).transform; b.SetParent(parent, false); b.localPosition = p; return b; }
        var hips = Bone("Hips", avatar.transform, Vector3.up * .5f);
        var chain = Bone("Ribbon.L", hips, new Vector3(.3f, .3f, 0));
        var tip = Bone("Ribbon.L.001", chain, new Vector3(0, .3f, 0));
        chain.gameObject.AddComponent<VRCPhysBone>().rootTransform = chain;
        var holder = Bone("PB_Ribbon.L", avatar.transform, Vector3.zero).gameObject.AddComponent<VRCPhysBone>();
        holder.rootTransform = tip;
        var mesh = Tube("RedoBody", 3);
        var go = new GameObject("Body");
        go.transform.SetParent(avatar.transform, false);
        go.layer = 9;
        go.transform.localPosition = new Vector3(.01f, .02f, .03f);
        go.transform.localRotation = Quaternion.Euler(0, 10, 0);
        body = go.AddComponent<SkinnedMeshRenderer>();
        body.receiveShadows = false;
        var bones = new[] { hips, chain, tip };
        mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * go.transform.localToWorldMatrix).ToArray();
        AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Body.asset"));
        var material = new Material(MacaronCore.MainShader);
        AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Body.mat"));
        body.sharedMesh = mesh; body.bones = bones; body.rootBone = hips; body.sharedMaterial = material;
        body.SetBlendShapeWeight(0, 40);
        body.localBounds = mesh.bounds;
        AssetDatabase.SaveAssets();
        Selection.activeGameObject = avatar;
    }

    static void Pending() => Find("liltoon_MCR.MacaronControllerHistory").GetMethod("ApplyPending", All).Invoke(null, null);

    static void RoundTrip(Action edit, Action prepare = null)
    {
        NewAvatar();
        prepare?.Invoke();
        // The SDK and the renderer fill in missing values on the first undo. Let that happen before comparing.
        Undo.IncrementCurrentGroup();
        Undo.RecordObject(body, "Warm up"); body.updateWhenOffscreen = true;
        Undo.IncrementCurrentGroup();
        Undo.PerformUndo();
        Undo.FlushUndoRecordObjects();
        Undo.IncrementCurrentGroup();
        int before = Undo.GetCurrentGroup();
        var start = Snapshot();
        edit();
        Undo.CollapseUndoOperations(before);   // several steps of one tool count as one here
        Undo.IncrementCurrentGroup();
        var done = Snapshot();
        Require(done.Count != start.Count || done.Any(p => !start.TryGetValue(p.Key, out string v) || v != p.Value), "the tool changed nothing");
        for (int i = 0; i < 2; i++)
        {
            Undo.PerformUndo(); Pending();
            Same(start, Snapshot(), "undo " + i);
            Undo.PerformRedo(); Pending();
            Same(done, Snapshot(), "redo " + i);
        }
    }

    static bool[] Faces() { var s = new bool[128]; for (int i = 70; i < 120; i++) s[i] = true; return s; }

    static void MeshOp(string method, params object[] extra) => RoundTrip(() =>
    {
        object r = Call("liltoon_MCR.MeshEditor.MeshEditorOps", method, new object[] { body, 0, Faces() }.Concat(extra).ToArray());
        Require((bool)Get(r, "Ok"), (string)Get(r, "Message"));
    });

    static void Detach() => MeshOp("DetachSelected", true);
    static void DetachIndependent() => MeshOp("DetachIndependent", true);
    static void DetachStatic() => RoundTrip(() =>
    {
        var r = avatar.transform.Find("Prop").GetComponent<Renderer>();
        var faces = new bool[r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3];
        for (int i = 0; i < 4; i++) faces[i] = true;
        object result = Call("liltoon_MCR.MeshEditor.MeshEditorOps", "DetachSelected", r, 0, faces, true);
        Require((bool)Get(result, "Ok"), (string)Get(result, "Message"));
    }, () =>
    {
        var prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
        prop.name = "Prop";
        prop.layer = 9;
        prop.transform.SetParent(avatar.transform, false);
        prop.transform.localPosition = new Vector3(.1f, .2f, .3f);
    });
    static void Mirror() => MeshOp("MirrorSelected", false, true);
    static void MirrorDetach() => MeshOp("MirrorSelected", true, true);
    static void Delete() => MeshOp("DeleteSelected");
    static void LightAdjuster() => RoundTrip(() => MacaronLightAdjuster.Generate(avatar, Folder));

    static void LightAdjusterItem()
    {
        int items = MacaronLightAdjuster.ItemCount;
        var selection = Enumerable.Range(0, items).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
        void Only(int skipped) { for (int i = 0; i < items; i++) MacaronLightAdjuster.SetItemEnabled(i, i != skipped); MacaronLightAdjuster.Generate(avatar, Folder); }
        try { for (int k = 0; k < items; k++) { int i = k; RoundTrip(() => Only(-1), () => Only(i)); } }
        finally { for (int i = 0; i < items; i++) MacaronLightAdjuster.SetItemEnabled(i, selection[i]); }
    }

    static void DepthSource() => RoundTrip(() => MacaronDepthSource.InstallAndSync(avatar));
    static void SkinPress() => RoundTrip(AddSkinPress);
    static void TestHand() => RoundTrip(() => Call("liltoon_MCR.Indent.MacaronIndentPreview", "CreateTestHand", avatar));
    static void Compressor() => RoundTrip(() => Call("liltoon_MCR.MacaronParamCompressorSetup", "Add", avatar));
    static void EyeCap() => RoundTrip(() => Call("lilMCR.EyeAOCap.EyeCapInspector", "AddToSelectedAvatar"));
    static void FaceFix() => RoundTrip(() => Call("lilMCR.FaceFix.FaceFixInspector", "AddToSelectedAvatar"));
    static void SheerHair() => RoundTrip(() => Hair.Invoke(null, null));
    static MethodInfo Hair => Find("Macaron.Hair.HairInspector").GetMethods(All).First(m => m.GetCustomAttributes(typeof(MenuItem), false).Any(a => !((MenuItem)a).validate) && m.GetParameters().Length == 0);
    static void PcssLight() => RoundTrip(() => Find("lilMCR.PCSS.LilMCRPcssSetup").GetMethods(All)
        .First(m => m.Name == "EnsureRig" && m.GetParameters().Length == 4).Invoke(null, new object[] { avatar, new Vector3(.3f, .5f, .8f), true, 0 }));

    static object Page() => Get(New("lilMCR.MenuStudio.MSModel", avatar.GetComponent<VRCAvatarDescriptor>()), "root");
    static void Root() => Call("lilMCR.MenuStudio.MSEdit", "ExtractOwnMenu", avatar.GetComponent<VRCAvatarDescriptor>());
    static object Create(string kind) => Call("lilMCR.MenuStudio.MSEdit", "CreateItem", Page(), 0, Enum.Parse(Find("lilMCR.MenuStudio.MSNewKind"), kind), "Item " + kind);
    static void MenuRoot() => RoundTrip(Root);
    // Three items, so that an object created or moved in front of others has to keep its place.
    static void Menu() { Root(); Create("SubMenu"); Create("Radial"); Create("Toggle"); }
    static void MenuItems() { foreach (string kind in Enum.GetNames(Find("lilMCR.MenuStudio.MSNewKind"))) { string k = kind; RoundTrip(() => Create(k), Menu); } }

    static object Model(out System.Collections.IList slots)
    {
        object model = New("lilMCR.MenuStudio.MSModel", avatar.GetComponent<VRCAvatarDescriptor>());
        slots = (System.Collections.IList)Get(Get(model, "root"), "slots");
        return model;
    }

    static MethodInfo Edit(string method) => Find("lilMCR.MenuStudio.MSEdit").GetMethod(method, All);

    static void MenuMove() => RoundTrip(() =>
    {
        object model = Model(out var slots);
        Require((bool)Edit("Move").Invoke(null, new[] { slots[2], Get(model, "root"), 0, avatar.GetComponent<VRCAvatarDescriptor>() }), "not moved");
    }, Menu);

    static void MenuGroup() => RoundTrip(() =>
    {
        object model = Model(out var slots);
        Require(Edit("Group").Invoke(null, new[] { slots[0], slots[1], Get(model, "root"), 1, "Folder", avatar.GetComponent<VRCAvatarDescriptor>() }) != null, "not grouped");
    }, Menu);

    static void MenuDelete() => RoundTrip(() => { Model(out var slots); Edit("Delete").Invoke(null, new[] { slots[1], avatar.GetComponent<VRCAvatarDescriptor>() }); }, Menu);

    static void MenuDuplicate() => RoundTrip(() =>
    {
        object model = Model(out var slots);
        Require((bool)Call("lilMCR.MenuStudio.MSEdit", "Duplicate", slots[0], model), "not duplicated");
    }, Menu);

    static void MenuToggle() => RoundTrip(() => Call("lilMCR.MenuStudio.MSEdit", "CreateToggleFor", Page(), 0, new List<GameObject> { body.gameObject }), Menu);

    static void AddSkinPress() => Find("liltoon_MCR.Indent.MacaronIndentWindow").GetMethod("AddOrUpdateIndentOnAvatar", All).Invoke(null, new object[] { avatar, null, false });
    static void SkinPressWithMenu() => RoundTrip(AddSkinPress, () => MacaronLightAdjuster.Generate(avatar, Folder));
    static void LightAdjusterAfterSkinPress() => RoundTrip(() => MacaronLightAdjuster.Generate(avatar, Folder), AddSkinPress);
    static void RemoveSkinPress() => RoundTrip(() => Call("liltoon_MCR.Indent.MacaronIndentWindow", "RemoveIndentFromAvatar", avatar, avatar.GetComponentInChildren(Find("liltoon_MCR.Indent.MacaronIndent"), true)), AddSkinPress);
    static void RemoveDepthSource() => RoundTrip(() => MacaronDepthSource.Remove(avatar), () => MacaronDepthSource.InstallAndSync(avatar));
    static void RemoveLightAdjuster() => RoundTrip(() =>
    {
        Undo.DestroyObjectImmediate(MacaronLightAdjuster.FindAdjuster(avatar).gameObject);
        MacaronLightAdjuster.CleanupRootMenuIfEmpty(avatar);
    }, () => { MacaronDepthSource.InstallAndSync(avatar); MacaronLightAdjuster.Generate(avatar, Folder); });

    static void WorldShadow() => RoundTrip(() => MacaronWorldShadow.Generate(avatar, Folder, 0, new Vector3(.3f, .8f, .5f)), ToPcss);
    static void ToPcss()
    {
        object r = Call("lilMCR.PCSS.LilMCRPcssSetup", "Apply", avatar, null);
        Require(MacaronWorldShadow.HasPcss(avatar), "PCSS was not applied: " + JsonUtility.ToJson(r) + string.Join(",", r.GetType().GetFields(All).Select(f => f.Name + "=" + f.GetValue(r))));
    }
    static void PcssApply() => RoundTrip(ToPcss);
    static void LightAdjusterWithPcss() => RoundTrip(() => MacaronLightAdjuster.Generate(avatar, Folder), ToPcss);

    static void MenuOnly(int skipped)
    {
        int items = MacaronLightAdjuster.ItemCount;
        var selection = Enumerable.Range(0, items).Select(MacaronLightAdjuster.ItemEnabled).ToArray();
        var window = ScriptableObject.CreateInstance(Find("liltoon_MCR.MacaronConverter"));
        try
        {
            for (int i = 0; i < items; i++) MacaronLightAdjuster.SetItemEnabled(i, i != skipped);
            window.GetType().GetField("avatar", All).SetValue(window, avatar);
            window.GetType().GetMethod("RunMenuOnly", All).Invoke(window, null);
            Require(MacaronLightAdjuster.FindAdjuster(avatar) != null, "no menu: " + window.GetType().GetField("resultMessage", All).GetValue(window));
        }
        finally
        {
            Object.DestroyImmediate(window);
            for (int i = 0; i < items; i++) MacaronLightAdjuster.SetItemEnabled(i, selection[i]);
        }
    }

    // The menu-only button of the converter: materials and the depth source stay exactly as they are.
    static void MenuOnlyButton()
    {
        foreach (Action prepare in new Action[] { () => { }, ToPcss, () => { ToPcss(); MacaronDepthSource.InstallAndSync(avatar); MenuOnly(-1); } })
        {
            string Materials() => string.Join("\n", avatar.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Select(m => AssetDatabase.GetAssetPath(m) + EditorJsonUtility.ToJson(m)));
            string Depth() { var t = MacaronContainer.FindDepthSource(avatar); return t == null ? "none" : EditorJsonUtility.ToJson(t.gameObject) + string.Join("", t.GetComponentsInChildren<Component>(true).Select(Json)); }
            string materials = null, depth = null;
            RoundTrip(() =>
            {
                materials = Materials(); depth = Depth();
                MenuOnly(1);
                Require(Materials() == materials, "materials changed");
                Require(Depth() == depth, "depth source changed");
            }, prepare);
            Require(Materials() == materials && Depth() == depth, "undo or redo changed materials or the depth source");
        }
    }

    static void MenuOnlyManyMaterials()
    {
        NewAvatar();
        for (int i = 0; i < 300; i++)
        {
            var r = Object.Instantiate(body.gameObject, avatar.transform).GetComponent<SkinnedMeshRenderer>();
            r.name = "Part " + i;
            var m = new Material(body.sharedMaterial);
            AssetDatabase.CreateAsset(m, Folder + "/Many" + i + ".mat");
            r.sharedMaterial = m;
        }
        var time = System.Diagnostics.Stopwatch.StartNew();
        MenuOnly(-1); long first = time.ElapsedMilliseconds;
        time.Restart(); MenuOnly(1); long update = time.ElapsedMilliseconds;
        time.Restart(); Undo.PerformUndo(); Pending(); long undo = time.ElapsedMilliseconds;
        Debug.Log("REDO TIME menu only, 300 materials: add " + first + " ms, update " + update + " ms, undo " + undo + " ms");
    }

    static void Converter() => RoundTrip(() =>
    {
        var type = Find("liltoon_MCR.MacaronConverter");
        var window = ScriptableObject.CreateInstance(type);
        try
        {
            type.GetField("avatar", All).SetValue(window, avatar);
            type.GetField("direction", All).SetValue(window, Find("liltoon_MCR.MacaronCore").GetMethod("DefaultDirection", All).Invoke(null, null));
            type.GetField("space", All).SetValue(window, Find("liltoon_MCR.MacaronCore").GetMethod("DefaultSpace", All).Invoke(null, null));
            type.GetField("directionInit", All).SetValue(window, true);
            type.GetMethod("BuildPlan", All).Invoke(window, null);
            type.GetMethod("Run", All).Invoke(window, null);
            Require(MacaronCore.IsMacaronMaterial(body.sharedMaterial), "not converted: " + type.GetField("resultMessage", All).GetValue(window));
        }
        finally { Object.DestroyImmediate(window); }
    }, () => body.sharedMaterial.shader = Shader.Find("lilToon"));

    static void PcssRemove() => RoundTrip(() => Find("lilMCR.PCSS.LilMCRPcssSetup").GetMethod("Remove", All, null, new[] { typeof(GameObject) }, null).Invoke(null, new object[] { avatar }),
        () => { ToPcss(); MacaronLightAdjuster.Generate(avatar, Folder); });
    static void DisableDepthFeatures() => RoundTrip(() => MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar), () => { ToPcss(); MacaronDepthSource.InstallAndSync(avatar); });

    static void BodyStudioToggle() => RoundTrip(BodyStudio);
    static void RemoveBodyStudioToggle() => RoundTrip(() => Call("lilMCR.BodyStudio.BodyStudioMenuIntegrator", "CleanupInGameToggleSetup", avatar), BodyStudio);
    static void BodyStudio()
    {
        var go = new GameObject("lilMCR_BodyStudio");
        Undo.RegisterCreatedObjectUndo(go, "Check");
        Undo.SetTransformParent(go.transform, MacaronContainer.EnsureRoot(avatar), false, "Check");
        var studio = Undo.AddComponent(go, Find("lilMCR.BodyStudio.MacaronBodyStudio"));
        object toggle = Get(studio, "toggle");
        toggle.GetType().GetField("enabled", All).SetValue(toggle, true);
        Call("lilMCR.BodyStudio.BodyStudioMenuIntegrator", "SyncInGameToggleSetup", avatar, studio);
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        Find("lilMCR.PCSS.LilMCRPcssGenerator").GetMethod("Regenerate", All).Invoke(null, new object[] { false });
        AssetDatabase.Refresh();
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { Detach, DetachStatic, DetachIndependent, Mirror, MirrorDetach, Delete, LightAdjuster, LightAdjusterItem, DepthSource, SkinPress,
            TestHand, Compressor, EyeCap, FaceFix, SheerHair, PcssLight, PcssApply, LightAdjusterWithPcss, MenuRoot, MenuItems, MenuMove, MenuGroup,
            MenuDelete, MenuDuplicate, MenuToggle, SkinPressWithMenu, LightAdjusterAfterSkinPress, RemoveSkinPress, RemoveDepthSource, RemoveLightAdjuster,
            WorldShadow, Converter, PcssRemove, DisableDepthFeatures, MenuOnlyButton, MenuOnlyManyMaterials, BodyStudioToggle, RemoveBodyStudioToggle })
        {
            try { test(); Debug.Log("REDO PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("REDO FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(Folder);
        AssetDatabase.DeleteAsset("Assets/lilMCR/MeshEditor/RedoCheck");
        Debug.Log($"REDO RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
