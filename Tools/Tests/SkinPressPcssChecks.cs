// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -projectPath <copy> -executeMethod SkinPressPcssChecks.Run -logFile <log>   (with a graphics device)
// Skin Press set for one mesh only: it survives material swap clips in the build, leaves with the mesh, and the target
// list is stored on prefab instances. The receiver also covers meshes that start hidden. The PCSS passes compile with it.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
using liltoon_MCR.Indent;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using Object = UnityEngine.Object;

public static class SkinPressPcssChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRSkinPressCheck", Enable = "_MCR_IndentEnable", Sync = "liltoon_MCR.Indent.MacaronIndentMaterialSync";

    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType(name)).FirstOrDefault(t => t != null) ?? throw new Exception("missing type " + name);
    static object Call(string type, string method, params object[] args) => Find(type).GetMethod(method, All).Invoke(null, args);
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0;
        foreach (Action check in new Action[] { SwapClipOn, SwapClipOff, RemovedMesh, UncheckedMaterial, PrefabInstance, HiddenBounds, LayerCells, EmptyMeshLayers, TessellatedPcss })
        {
            try
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Undo.ClearAll();
                AssetDatabase.DeleteAsset(Folder);
                MacaronCore.EnsureFolder(Folder);
                check();
                Debug.Log("SKINPRESS PASS " + check.Method.Name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.Log("SKINPRESS FAIL " + check.Method.Name + " | " + e.GetBaseException());
            }
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log("SKINPRESS RESULT failed=" + failed);
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }

    static Material NewMaterial(string name, bool on)
    {
        var m = new Material(MacaronCore.MainShader);
        m.SetFloat(Enable, on ? 1f : 0f);
        MacaronCore.SyncShaderKeywords(m);
        AssetDatabase.CreateAsset(m, Folder + "/" + name + ".mat");
        return m;
    }

    static Renderer AddMesh(GameObject avatar, string name, Material m)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.name = name;
        go.transform.SetParent(avatar.transform, false);
        go.GetComponent<Renderer>().sharedMaterial = m;
        return go.GetComponent<Renderer>();
    }

    static MacaronIndent NewAvatar(out GameObject avatar)
    {
        avatar = new GameObject("SkinPressCheck");
        avatar.AddComponent<Animator>();
        avatar.AddComponent<VRCAvatarDescriptor>();
        var go = new GameObject(MacaronIndent.ObjectName);
        go.transform.SetParent(avatar.transform, false);
        var indent = go.AddComponent<MacaronIndent>();
        indent.installMenu = false;
        return indent;
    }

    static void Poll()
    {
        Find(Sync).GetField("nextCheck", All).SetValue(null, 0d);
        Find(Sync).GetField("componentsDirty", All).SetValue(null, true);
        Call(Sync, "Poll");
    }

    // The outfit clip of an avatar writes the slot's original material back; the panel's setting must win in the build.
    static void SwapClip(bool on)
    {
        var indent = NewAvatar(out GameObject avatar);
        Material source = NewMaterial("Body", !on);
        Renderer body = AddMesh(avatar, "Body", source), other = AddMesh(avatar, "Other", source);
        indent.targetRenderers.Add(body);
        indent.targetRenderers.Add(other);
        indent.SetMaterialSlot(body, 0, source, on);

        var clip = new AnimationClip();
        var keys = new[] { new ObjectReferenceKeyframe { time = 0f, value = source } };
        foreach (string path in new[] { "Body", "Other" })
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve(path, typeof(MeshRenderer), "m_Materials.Array.data[0]"), keys);
        AssetDatabase.CreateAsset(clip, Folder + "/Outfit.anim");
        var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/FX.controller");
        controller.AddMotion(clip);
        var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
        descriptor.customizeAnimationLayers = true;
        descriptor.baseAnimationLayers = new[]
        {
            new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.FX, animatorController = controller, isDefault = false }
        };
        // Always present on an avatar set up in the SDK inspector; NDMF reads it.
        descriptor.specialAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Sitting, VRCAvatarDescriptor.AnimLayerType.TPose, VRCAvatarDescriptor.AnimLayerType.IKPose }
            .Select(type => new VRCAvatarDescriptor.CustomAnimLayer { type = type, isDefault = true }).ToArray();

        AvatarProcessor.ProcessAvatar(avatar);

        Require((body.sharedMaterial.GetFloat(Enable) > .5f) == on, "the slot itself lost the setting");
        var fx = descriptor.baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
        int seen = 0;
        foreach (AnimationClip c in fx.animationClips.Distinct())
        foreach (EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(c))
        foreach (ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(c, b))
        {
            var m = k.value as Material;
            if (m == null) continue;
            seen++;
            bool want = b.path == "Body" ? on : !on;
            Require((m.GetFloat(Enable) > .5f) == want, "clip writes a material with Skin Press " + (want ? "off" : "on") + " to " + b.path);
        }
        Require(seen == 2, "material keys in the build: " + seen);
        Require((source.GetFloat(Enable) > .5f) != on, "the material asset was changed");
        Require(AnimationUtility.GetObjectReferenceCurveBindings(clip)
            .All(b => AnimationUtility.GetObjectReferenceCurve(clip, b).All(k => k.value == source)), "the clip asset was changed");
    }
    static void SwapClipOn() => SwapClip(true);
    static void SwapClipOff() => SwapClip(false);

    static void RemovedMesh()
    {
        var indent = NewAvatar(out GameObject avatar);
        Material a = NewMaterial("A", false), b = NewMaterial("B", true);
        Renderer body = AddMesh(avatar, "Body", a);
        body.sharedMaterials = new[] { a, b };
        // B stays on for a second target, so the panel leaves its asset alone.
        indent.targetRenderers.Add(body);
        indent.targetRenderers.Add(AddMesh(avatar, "Other", b));
        indent.SetMaterialSlot(body, 0, a, true);
        indent.SetMaterialSlot(body, 1, b, false);
        Undo.ClearAll();

        Undo.RecordObject(indent, "Remove Target Mesh");
        Call(Sync, "ReleaseRenderer", indent, body);
        indent.targetRenderers.Remove(body);
        Undo.FlushUndoRecordObjects();
        Require(!indent.TryGetMaterialSlot(body, 0, a, out _), "the removed mesh is still turned on");
        Require(indent.TryGetMaterialSlot(body, 1, b, out bool on) && !on, "the slot that was turned off came back on");
        Undo.PerformUndo();
        Require(indent.targetRenderers.Contains(body) && indent.TryGetMaterialSlot(body, 0, a, out on) && on, "undo did not restore the mesh");
    }

    static void UncheckedMaterial()
    {
        var indent = NewAvatar(out GameObject avatar);
        Material a = NewMaterial("A", false), b = NewMaterial("B", true);
        Renderer kept = AddMesh(avatar, "Kept", a), dropped = AddMesh(avatar, "Dropped", b);
        kept.sharedMaterials = new[] { a, b };
        indent.targetRenderers.Add(kept);
        indent.targetRenderers.Add(dropped);
        indent.SetMaterialSlot(kept, 0, a, true);
        Poll();
        b.SetFloat(Enable, 0f);
        Poll();
        Require(indent.targetRenderers.Contains(kept), "a mesh that is still on for itself left the list");
        Require(!indent.targetRenderers.Contains(dropped), "a mesh with nothing on stayed in the list");
    }

    static void PrefabInstance()
    {
        NewAvatar(out GameObject avatar);
        Material m = NewMaterial("Body", false);
        AddMesh(avatar, "Body", m);
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(avatar, Folder + "/Avatar.prefab");
        Object.DestroyImmediate(avatar);
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        Poll();
        m.SetFloat(Enable, 1f);
        Poll();
        string scene = Folder + "/Scene.unity";
        EditorSceneManager.SaveScene(instance.scene, scene);
        EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
        var indent = Object.FindObjectOfType<MacaronIndent>(true);
        Require(indent.targetRenderers.Count == 1 && indent.targetRenderers[0] != null, "the target mesh was lost with the scene reload");
    }

    static void HiddenBounds()
    {
        const string plugin = "liltoon_MCR.Indent.MacaronIndentPlugin";
        var indent = NewAvatar(out GameObject avatar);
        avatar.transform.position = new Vector3(2f, 0f, 1f);
        Material m = NewMaterial("Outfit", true);
        Renderer outfit = AddMesh(avatar, "Outfit", m);
        outfit.transform.localPosition = new Vector3(0f, 1.2f, 0f);
        outfit.transform.localScale = Vector3.one * .3f;
        Bounds shown = outfit.bounds;
        outfit.gameObject.SetActive(false);
        var hidden = (Bounds)Call(plugin, "RestBounds", outfit);
        Require((shown.center - hidden.center).magnitude < 1e-3f && (shown.size - hidden.size).magnitude < 1e-3f, "bounds " + shown + " became " + hidden);

        indent.targetRenderers.Add(outfit);
        AvatarProcessor.ProcessAvatar(avatar);
        var receivers = avatar.GetComponentsInChildren<VRCContactReceiver>(true);
        Require(receivers.Length == 1 && (receivers[0].position - new Vector3(0f, 1.2f, 0f)).magnitude < 1e-2f,
            "receiver at " + (receivers.Length == 1 ? receivers[0].position.ToString("F3") : receivers.Length + " receivers"));
    }

    // How many cells a triangle may cover: the count must not overflow, and a long thin one stays allowed.
    static void LayerCells()
    {
        foreach (var c in new[]
        {
            (new Vector3Int(1, 1, 1), true), (new Vector3Int(4096, 1, 1), true), (new Vector3Int(1, 1, 4096), true), (new Vector3Int(16, 16, 16), true),
            (new Vector3Int(2, 2048, 1), true), (new Vector3Int(4097, 1, 1), false), (new Vector3Int(16, 16, 17), false),
            (new Vector3Int(65536, 65536, 1), false), (new Vector3Int(2048, 2048, 1024), false), (new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue), false),
        })
            foreach (Vector3Int least in new[] { Vector3Int.zero, new Vector3Int(-3000, 5, -1) })
            {
                if (c.Item1.x == int.MaxValue && least != Vector3Int.zero) continue;
                Require((bool)Call("liltoon_MCR.Indent.MacaronIndentLayers", "Fits", least, least + c.Item1 - Vector3Int.one) == c.Item2, c.Item1 + " cells from " + least);
            }
        Require(!(bool)Call("liltoon_MCR.Indent.MacaronIndentLayers", "Fits", Vector3Int.one * int.MinValue, Vector3Int.one * int.MaxValue), "the whole range");
    }

    // A mesh with vertices but no submesh, drawn with the breast profile.
    static void EmptyMeshLayers()
    {
        NewAvatar(out GameObject avatar);
        Material m = NewMaterial("Breast", true);
        m.EnableKeyword(MacaronCore.KeywordIndentBreast);
        Renderer body = AddMesh(avatar, "Body", m);
        Mesh mesh = Object.Instantiate(body.GetComponent<MeshFilter>().sharedMesh);
        mesh.subMeshCount = 0;
        AssetDatabase.CreateAsset(mesh, Folder + "/Empty.asset");
        body.GetComponent<MeshFilter>().sharedMesh = mesh;
        var sender = new GameObject("Sender").AddComponent<VRCContactSender>();
        sender.transform.SetParent(avatar.transform, false);
        sender.collisionTags = new List<string> { MacaronBreastPress.TagLeft };
        bool logged = false;
        Application.LogCallback watch = (text, trace, type) => logged |= type == LogType.Error || type == LogType.Exception;
        Application.logMessageReceived += watch;
        try { Call("liltoon_MCR.Indent.MacaronIndentLayers", "Measure", avatar); }
        finally { Application.logMessageReceived -= watch; }
        Require(!logged, "an empty mesh logs an error");
    }

    // The PCSS pass has a displacement function of its own, which Unity compiles only once an avatar is drawn with it.
    static void TessellatedPcss()
    {
        var failed = new List<string>();
        int compiled = 0;
        foreach (string name in new[] { "Hidden/Macaron/PCSS/Tessellation/Opaque", "Macaron/PCSS/lilToon" })
        {
            Shader shader = Shader.Find(name);
            Require(shader != null, "no " + name);
            ShaderData.Subshader sub = ShaderUtil.GetShaderData(shader).GetSubshader(0);
            ShaderData.Pass pass = Enumerable.Range(0, sub.PassCount).Select(sub.GetPass).FirstOrDefault(x => x.Name == "LILMCR_PCSS_SHADOW");
            Require(pass != null, "no PCSS pass in " + name);
            bool tessellated = name.Contains("Tessellation");
            foreach (string eyes in new[] { "", " STEREO_INSTANCING_ON" })
                foreach (string breast in new[] { "", " _MCR_INDENT_BREAST_ON" })
                    foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Hull, ShaderType.Domain, ShaderType.Fragment })
                    {
                        if (!tessellated && (stage == ShaderType.Hull || stage == ShaderType.Domain)) continue;
                        string keywords = "SPOT SHADOWS_DEPTH _MCR_INDENT_ON" + breast + eyes;
                        var result = pass.CompileVariant(stage, keywords.Split(' '), ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                        compiled++;
                        if (!result.Success) failed.Add(name + " " + stage + " " + keywords + ": " + string.Join(" / ", result.Messages.Select(x => x.message + " @" + x.line).Distinct()));
                    }
        }
        Require(compiled == 24 && failed.Count == 0, failed.Count + " of " + compiled + " failed\n" + string.Join("\n", failed));
    }
}
