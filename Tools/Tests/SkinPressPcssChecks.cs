// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -projectPath <copy> -executeMethod SkinPressPcssChecks.Run -logFile <log>   (with a graphics device)
// Skin Press set for one mesh only: it survives material swap clips in the build, leaves with the mesh, and the target
// list is stored on prefab instances. The receiver also covers meshes that start hidden. The PCSS passes compile with it.
// In an open editor call SkinPressPcssChecks.RunOpen(): only the checks that need no scene of their own, nothing is left behind.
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
        foreach (Action check in new Action[] { SwapClipOn, SwapClipOff, RemovedMesh, UncheckedMaterial, PrefabInstance, HiddenBounds, LayerCells, EmptyMeshLayers, TessellatedPcss, SoftnessMask }.Concat(Open))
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

    static Action[] Open => new Action[] { ReplacedMesh, PreviewComponents, SwappedAssetInPreview, WindowKeepsAvatar, RebuiltTestHand, SheerHairArea, SheerHairPreview, SoftMaskTicked };

    public static string RunOpen()
    {
        int passed = 0, failed = 0;
        Object[] selection = Selection.objects;
        foreach (Action check in Open)
        {
            var before = new HashSet<GameObject>(UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects());
            try
            {
                MacaronCore.EnsureFolder(Folder);
                check();
                Debug.Log("SKINPRESS PASS " + check.Method.Name);
                passed++;
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("SKINPRESS FAIL " + check.Method.Name + " | " + e.GetBaseException());
            }
            finally
            {
                foreach (GameObject left in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                    if (!before.Contains(left)) Object.DestroyImmediate(left);
                AssetDatabase.DeleteAsset(Folder);
            }
        }
        Selection.objects = selection.Where(o => o != null).ToArray();
        string result = $"SKINPRESS RESULT passed={passed} failed={failed}";
        Debug.Log(result);
        return result;
    }

    // Another mesh dragged into a row of the target list.
    static void ReplacedMesh()
    {
        const string panel = "liltoon_MCR.Indent.MacaronIndentInspector";
        var indent = NewAvatar(out GameObject avatar);
        NewAvatar(out GameObject other);
        Material shared = NewMaterial("Shared", true);
        Renderer body = AddMesh(avatar, "Body", shared), optimized = AddMesh(avatar, "Body_optimized", shared), foreign = AddMesh(other, "Foreign", NewMaterial("Foreign", false));
        indent.targetRenderers.Add(body);

        Call(panel, "ReplaceTargetRenderer", avatar, indent, 0, foreign);
        Require(indent.targetRenderers.Single() == body, "a mesh of another avatar took the row");
        Call(panel, "ReplaceTargetRenderer", avatar, indent, 0, optimized);
        Require(indent.targetRenderers.Single() == optimized, "the mesh was not replaced");
        Require(shared.GetFloat(Enable) > .5f, "Skin Press went off on the material of the new mesh");
        indent.targetRenderers.Add(body);
        Call(panel, "ReplaceTargetRenderer", avatar, indent, 1, optimized);
        Require(indent.targetRenderers.SequenceEqual(new[] { optimized, body }), "a mesh is listed twice");
        indent.targetRenderers.RemoveAt(1);
        Call(panel, "ReplaceTargetRenderer", avatar, indent, 0, null);
        Require(shared.GetFloat(Enable) < .5f, "Skin Press stays on without a target mesh");
    }

    // The preview dents the meshes of every active component, like the build.
    static void PreviewComponents()
    {
        var first = NewAvatar(out GameObject avatar);
        Material m = NewMaterial("Body", true);
        Renderer body = AddMesh(avatar, "Body", m), outfit = AddMesh(avatar, "Outfit", m);
        List<Renderer> Targets() => (List<Renderer>)Call("liltoon_MCR.Indent.MacaronIndentPreview", "CollectTargetRenderers", avatar);
        first.targetRenderers.Add(body);
        var second = new GameObject("OutfitSkinPress").AddComponent<MacaronIndent>();
        second.transform.SetParent(avatar.transform, false);
        second.targetRenderers.Add(outfit);
        Require(Targets().SequenceEqual(new[] { body, outfit }), "two components: " + string.Join(", ", Targets().Select(x => x.name)));
        first.gameObject.SetActive(false);
        Require(Targets().SequenceEqual(new[] { outfit }), "an inactive component still takes part");
        second.enabled = false;
        Require(Targets().Count == 0, "only inactive components, but meshes are pressed");
        Object.DestroyImmediate(first); Object.DestroyImmediate(second);
        Require(Targets().Count == 2, "without a component every lilMCR mesh counts");
    }

    // A slot setting belongs to one material. A copy of it made by another preview keeps the setting, another asset does not get it.
    static void SwappedAssetInPreview()
    {
        const string preview = "liltoon_MCR.Indent.MacaronIndentPreview";
        var indent = NewAvatar(out GameObject avatar);
        Material source = NewMaterial("Body", false), swapped = NewMaterial("Swapped", false);
        Renderer body = AddMesh(avatar, "Body", source), proxy = AddMesh(avatar, "Proxy", swapped);
        proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
        indent.targetRenderers.Add(body);
        indent.SetMaterialSlot(body, 0, source, true);
        var copy = new Material(source);
        var session = (IDisposable)Activator.CreateInstance(Find(preview + "+ScopedProxySession"));
        try
        {
            Call(preview, "UpdateSlotPreviews", avatar, null, null);
            void Apply() => session.GetType().GetMethod("Apply", All).Invoke(session, new object[] { body, proxy });
            Apply();
            Require(proxy.sharedMaterial == swapped, "a swapped-in material gets the setting of the slot's own material");
            proxy.sharedMaterial = copy;
            Apply();
            Require(proxy.sharedMaterial != copy && proxy.sharedMaterial.GetFloat(Enable) > .5f && copy.GetFloat(Enable) < .5f, "a temporary copy lost the setting");
        }
        finally
        {
            session.Dispose();
            Call(preview, "UpdateSlotPreviews", null, null, null);
            Object.DestroyImmediate(copy);
            Object.DestroyImmediate(proxy.gameObject);
        }
    }

    // OnEnable also runs on every script reload: the selection must not take the window away from its avatar.
    static void WindowKeepsAvatar()
    {
        NewAvatar(out GameObject avatar); NewAvatar(out GameObject other);
        var window = ScriptableObject.CreateInstance<MacaronIndentWindow>();
        try
        {
            FieldInfo field = typeof(MacaronIndentWindow).GetField("avatar", All);
            field.SetValue(window, avatar);
            Selection.activeGameObject = other;
            typeof(MacaronIndentWindow).GetMethod("OnEnable", All).Invoke(window, null);
            Require((GameObject)field.GetValue(window) == avatar, "the window moved to the selected avatar");
        }
        finally { Object.DestroyImmediate(window); }
    }

    static void RebuiltTestHand()
    {
        const string preview = "liltoon_MCR.Indent.MacaronIndentPreview";
        if ((GameObject)Call(preview, "FindSceneTestHand") != null) { Debug.Log("SKINPRESS SKIP a test hand is in the scene"); return; }
        NewAvatar(out GameObject avatar);
        GameObject hand = null;
        try
        {
            Undo.IncrementCurrentGroup();
            hand = (GameObject)Call(preview, "CreateTestHand", avatar);
            Undo.IncrementCurrentGroup();
            Call(preview, "CreateTestHand", avatar);
            Undo.FlushUndoRecordObjects();
            Require(hand.transform.childCount == 6, "nodes of the rebuilt hand: " + hand.transform.childCount);
            Undo.PerformUndo();
            Require(hand.transform.childCount == 6, "nodes after undo: " + hand.transform.childCount);
            Undo.PerformRedo();
            Require(hand.transform.childCount == 6, "nodes after redo: " + hand.transform.childCount);
        }
        finally
        {
            Call(preview, "DestroySceneTestHand");
            Call(preview, "SetAvatar", new object[] { null });
        }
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

    static VRCAvatarDescriptor PlayInFx(GameObject avatar, AnimationClip clip)
    {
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
        return descriptor;
    }

    // Sheer Hair moves the eyes to a sub mesh without depth effects. They dent with the skin around them, also when only the Skin Press
    // panel switched it on, and a menu that animates the occlusion of the face does not bring it back there.
    static void SheerHairArea()
    {
        try
        {
            foreach (bool panel in new[] { false, true })
            {
                string what = panel ? "on by the panel: " : "on in the material: ";
                var indent = NewAvatar(out GameObject avatar);
                Material source = NewMaterial("Face", !panel);
                source.SetFloat("_MCR_OccEnable", 0f);
                source.SetFloat("_MCR_ShadowEnable", 0f);
                Renderer face = AddMesh(avatar, "Face", source), strands = AddMesh(avatar, "Hair", NewMaterial("Hair", false));
                indent.targetRenderers.Add(face);
                if (panel) indent.SetMaterialSlot(face, 0, source, true);
                var hair = new GameObject("SheerHair").AddComponent<Macaron.Hair.MacaronSheerHair>();
                hair.transform.SetParent(avatar.transform, false);
                hair.face = face;
                hair.hair.Add(new Macaron.Hair.HairTarget { renderer = strands, slots = 1 });
                hair.selection.Add(new Macaron.Hair.FaceSelection { triangles = Enumerable.Range(0, 20).ToArray() });
                var clip = new AnimationClip();
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Face", typeof(MeshRenderer), "material._MCR_OccEnable"), AnimationCurve.Constant(0f, 1f, 1f));
                PlayInFx(avatar, clip);

                AvatarProcessor.ProcessAvatar(avatar);

                Material[] area = face.sharedMaterials.Where(m => m != null && m.name.Contains("Hair Area")).ToArray();
                Require(area.Length == 1, what + area.Length + " sub meshes for the eyes");
                Require(face.sharedMaterials[0].GetFloat(Enable) > .5f && !face.sharedMaterials[0].IsKeywordEnabled(MacaronCore.KeywordNoDepthFx), what + "the skin itself");
                Require(area[0].GetFloat(Enable) > .5f && area[0].IsKeywordEnabled(MacaronCore.KeywordIndent), what + "the eyes do not dent with the skin");
                Require(area[0].IsKeywordEnabled(MacaronCore.KeywordNoDepthFx), what + "the occlusion comes back over the eyes");
                Object.DestroyImmediate(avatar);
                foreach (string file in new[] { "Outfit.anim", "FX.controller", "Face.mat", "Hair.mat" }) AssetDatabase.DeleteAsset(Folder + "/" + file);
            }
        }
        finally { AvatarProcessor.CleanTemporaryAssets(); }
    }

    // The same in the Scene view: Skin Press comes after Sheer Hair there and has to follow the parts that one put into other slots.
    static void SheerHairPreview()
    {
        const string preview = "liltoon_MCR.Indent.MacaronIndentPreview", input = "Macaron.Hair.HairInput";
        foreach (bool on in new[] { true, false })
        foreach (bool whole in new[] { true, false })
        {
            string what = (on ? "on" : "off") + " by the panel, " + (whole ? "the whole slot: " : "a part of the slot: ");
            var indent = NewAvatar(out GameObject avatar);
            Material skin = NewMaterial("Face", !on), strand = NewMaterial("Hair", !on);
            Renderer face = AddMesh(avatar, "Face", skin), strands = AddMesh(avatar, "Hair", strand);
            indent.targetRenderers.Add(face);
            indent.targetRenderers.Add(strands);
            indent.SetMaterialSlot(face, 0, skin, on);
            indent.SetMaterialSlot(strands, 0, strand, on);
            var hair = new GameObject("SheerHair").AddComponent<Macaron.Hair.MacaronSheerHair>();
            hair.transform.SetParent(avatar.transform, false);
            hair.face = face;
            hair.hair.Add(new Macaron.Hair.HairTarget { renderer = strands, slots = 1 });
            int count = face.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
            hair.selection.Add(new Macaron.Hair.FaceSelection { triangleCount = count, triangles = Enumerable.Range(0, whole ? count : 20).ToArray() });

            object result = Call("Macaron.Hair.HairBuilder", "Build", hair, Call(input, "FromRenderers", hair), false);
            var outputs = (System.Collections.IDictionary)result.GetType().GetField("outputs", All).GetValue(result);
            var session = (IDisposable)Activator.CreateInstance(Find(preview + "+ScopedProxySession"));
            var proxies = new List<GameObject>();
            try
            {
                Call(preview, "UpdateSlotPreviews", avatar, null, null);
                // One frame: the materials of Sheer Hair, then what Skin Press makes of them.
                (Material[] before, Material[] after) Frame(Renderer original, Renderer proxy)
                {
                    Call(input, "Assign", proxy, outputs[original]);
                    Material[] before = proxy.sharedMaterials;
                    session.GetType().GetMethod("Apply", All).Invoke(session, new object[] { original, proxy });
                    return (before, proxy.sharedMaterials);
                }
                int seen = 0;
                foreach (Renderer original in new[] { face, strands })
                {
                    Renderer proxy = AddMesh(avatar, "Proxy", null);
                    proxies.Add(proxy.gameObject);
                    proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
                    var (before, after) = Frame(original, proxy);
                    Material[] next = Frame(original, proxy).after;
                    for (int i = 0; i < before.Length; i++)
                    {
                        string name = before[i] != null ? before[i].name : "";
                        bool area = name.Contains("Hair Area");
                        if (!area && !name.Contains("Hair Sheer")) continue;
                        seen++;
                        Require(after[i].IsKeywordEnabled(MacaronCore.KeywordIndent) == on, what + name + " does not follow the setting");
                        Require(after[i].renderQueue == before[i].renderQueue && after[i].shader == before[i].shader, what + name + " is drawn in another way");
                        Require(next[i] == after[i], what + name + " is made again every frame");
                        if (!area) continue;
                        Require(after[i].GetFloat("_MCR_Active") == (on ? skin.GetFloat("_MCR_Active") : 0f), what + "lilMCR on the eyes: " + after[i].GetFloat("_MCR_Active"));
                        Require(after[i].IsKeywordEnabled(MacaronCore.KeywordNoDepthFx), what + "the occlusion comes back over the eyes");
                    }
                    session.GetType().GetMethod("ReleaseAll", All).Invoke(session, null);
                    Require(proxy.sharedMaterials.SequenceEqual(before), what + "the materials of Sheer Hair do not come back");
                }
                Require(seen == 5, what + seen + " parts");     // the eyes, the depth and three levels of the hair
                Require((skin.GetFloat(Enable) > .5f) != on && (strand.GetFloat(Enable) > .5f) != on, what + "a material asset was changed");
            }
            finally
            {
                session.Dispose();
                Call(preview, "UpdateSlotPreviews", null, null, null);
                result.GetType().GetMethod("Destroy", All).Invoke(result, null);
                foreach (GameObject proxy in proxies) Object.DestroyImmediate(proxy);
            }
            Object.DestroyImmediate(avatar);
            foreach (string file in new[] { "Face.mat", "Hair.mat" }) AssetDatabase.DeleteAsset(Folder + "/" + file);
        }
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
        VRCAvatarDescriptor descriptor = PlayInFx(avatar, clip);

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

    // "Softness From Mask" starts ticked where Skin Press is turned on for the first time; whoever used it before keeps the look.
    static void SoftMaskTicked()
    {
        const string soft = MacaronCore.PropIndentSoftMask;
        Shader shader = MacaronCore.MainShader;
        Require(shader.GetPropertyDefaultFloatValue(shader.FindPropertyIndex(soft)) == 0f, "saved materials without the value would change");
        var indent = NewAvatar(out GameObject avatar);
        Material fresh = NewMaterial("Fresh", false), used = NewMaterial("Used", true), masked = NewMaterial("Masked", false), kept = NewMaterial("Kept", false);
        var mask = new Texture2D(4, 4);
        AssetDatabase.CreateAsset(mask, Folder + "/Mask.asset");
        masked.SetTexture("_MCR_IndentMask", mask);
        Material[] all = { fresh, used, masked, kept };
        void Values(string step, params float[] wanted) =>
            Require(all.Select(m => m.GetFloat(soft)).SequenceEqual(wanted), step + ": " + string.Join(", ", all.Select(m => m.GetFloat(soft))));

        // The switch of one mesh, as the Inspector of a material and the Skin Press panel use it.
        Renderer body = AddMesh(avatar, "Body", fresh), arms = AddMesh(avatar, "Arms", fresh);
        body.sharedMaterials = all;
        indent.autoDetectRenderers = false;
        // Kept is on for this avatar already, on the component only.
        indent.SetMaterialSlot(body, 3, kept, true);
        Undo.ClearAll();
        void Switch(Renderer r, int slot, bool on)
        {
            object error = Call("liltoon_MCR.Indent.MacaronIndentInspector", "SetMaterialSlot", avatar, r, slot, r.sharedMaterials[slot], on);
            Require(error == null, "slot " + slot + ": " + error);
        }
        Switch(body, 0, true);
        Values("first mesh", 1f, 0f, 0f, 0f);
        Undo.PerformUndo();
        Values("undo", 0f, 0f, 0f, 0f);
        Require(!indent.TryGetMaterialSlot(body, 0, fresh, out _), "undo took only one of the two back");
        Undo.PerformRedo();
        Values("redo", 1f, 0f, 0f, 0f);
        for (int slot = 1; slot < 4; slot++) Switch(body, slot, true);
        Values("materials in use", 1f, 0f, 0f, 0f);
        fresh.SetFloat(soft, 0f);
        Switch(arms, 0, true);
        Values("unticked by the user, then one more mesh", 0f, 0f, 0f, 0f);
        Switch(body, 0, false);
        Switch(arms, 0, false);
        Values("off", 0f, 0f, 0f, 0f);

        // The batch window changes the materials themselves.
        var window = ScriptableObject.CreateInstance<MacaronBatchEditor>();
        try
        {
            Type t = typeof(MacaronBatchEditor);
            t.GetField("source", All).SetValue(window, Enum.ToObject(t.GetNestedType("Source", All), 0));
            ((List<Material>)t.GetField("targets", All).GetValue(window)).AddRange(new[] { fresh, used, masked });
            Require((bool)t.GetMethod("EnsureWork", All).Invoke(window, null), "no work material");
            t.GetMethod("LoadFromFirstTarget", All).Invoke(window, null);
            var work = (Material)t.GetField("work", All).GetValue(window);
            void Press(float on)
            {
                work.SetFloat(Enable, on);
                t.GetMethod("ApplyPropByName", All).Invoke(window, new object[] { Enable, Enable });
            }
            Press(1f);
            Values("batch on", 1f, 0f, 0f, 0f);
            Require(work.GetFloat(soft) == 1f, "the batch window does not show the tick");
            Press(0f);
            Values("batch off", 1f, 0f, 0f, 0f);
        }
        finally { Object.DestroyImmediate(window); }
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

    // A round contact pressed into 10 cm of flat skin. The softness mask off changes no bit, black is as hard as the material
    // says, white as soft as before, and a gradient between them neither tears nor turns over.
    static void SoftnessMask()
    {
        const int size = 128;
        const float width = .1f;
        Shader look = MacaronCore.MainShader;
        string[] values = Enumerable.Range(0, look.GetPropertyCount()).Select(look.GetPropertyName)
            .Where(n => n.StartsWith("_MCR_Indent") && !n.Contains("Breast") && !n.Contains("Switched") && !n.EndsWith("Color") && n != "_MCR_IndentMask").ToArray();
        Shader shader = ShaderUtil.CreateShaderAsset(@"Shader ""Hidden/MCR_SoftnessMaskCheck""
{
    Properties { _MCR_IndentMask ("""", 2D) = ""white"" {} _MCR_GlobalMask ("""", 2D) = ""white"" {} }
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        CGPROGRAM
        #pragma target 5.0
        #pragma vertex vert_img
        #pragma fragment frag
        #define _MCR_INDENT_ON 1
        #define MCR_INDENT_NO_TESSELLATION
        #include ""UnityCG.cginc""
        float " + string.Join(", ", values) + @", _MCR_Active, _MCR_AdjActive, _MCR_LocalOnly, _MCR_AdjLocalOnly, _MCR_UzuIsLocal;
        float4 _MCR_GlobalMask_ST;
        float4x4 _VRChatContact_Transforms_MCR_Indent[9]; float4 _VRChatContact_Data_MCR_Indent[9];
        Texture2D _MCR_GlobalMask, _MCR_IndentMask; SamplerState mcr_linear_clamp_sampler;
        #define lil_sampler_linear_repeat mcr_linear_clamp_sampler
        #define LIL_SAMPLE_2D_LOD(t,s,u,l) t.SampleLevel(s,u,l)
        #define LIL_MATRIX_M unity_ObjectToWorld
        float3 lilTransformOStoWS(float3 p) { return p; }
        float3 lilTransformWStoOS(float3 p) { return p; }
        float3 lilTransformNormalOStoWS(float3 n, bool b) { return n; }
        #include ""Assets/!Macaron_edit/lilMCR/mcr_indent.hlsl""
        float4 frag(v2f_img i) : SV_Target
        {
            float4 p = float4((i.uv.x - 0.5) * 0.1, 0.0, (i.uv.y - 0.5) * 0.1, 1.0), t = float4(1.0, 0.0, 0.0, 1.0);
            float3 n = float3(0.0, 1.0, 0.0);
            float shade;
            Macaron_IndentOS(p, n, t, float2(0.0, 0.0), i.uv, false, shade);
            return float4(p.xyz, shade);
        }
        ENDCG
    } }
}", false);
        var material = new Material(shader);
        var masks = new List<Texture2D>();
        RenderTexture active = RenderTexture.active;
        RenderTexture rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        var read = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
        try
        {
            Require(!ShaderUtil.ShaderHasError(shader), "the test shader does not compile");
            Texture2D Mask(Func<float, float> soft)
            {
                var mask = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp };
                mask.SetPixels(Enumerable.Range(0, size * size).Select(i => new Color(1f, soft((i % size + .5f) / size), 0f)).ToArray());
                mask.Apply();
                masks.Add(mask);
                return mask;
            }
            Color[] Press(Texture2D mask, float use, float softness, float hardest = .003f)
            {
                foreach (string n in values) material.SetFloat(n, look.GetPropertyDefaultFloatValue(look.FindPropertyIndex(n)));
                foreach (string n in new[] { Enable, "_MCR_IndentAdjActive", "_MCR_Active", "_MCR_AdjActive" }) material.SetFloat(n, 1f);
                material.SetFloat("_MCR_IndentMaxDepth", .01f);
                material.SetFloat("_MCR_IndentCustomRadius", .012f);
                material.SetFloat("_MCR_IndentCustomHeight", 0f);
                material.SetFloat("_MCR_IndentSoftness", softness);
                material.SetFloat("_MCR_IndentSoftMask", use);
                material.SetFloat("_MCR_IndentSoftMin", hardest);
                material.SetTexture("_MCR_IndentMask", mask);
                float Bits(int i) => BitConverter.ToSingle(BitConverter.GetBytes(i), 0);
                var places = Enumerable.Repeat(Matrix4x4.identity, 9).ToArray();
                places[0] = Matrix4x4.Translate(new Vector3(0f, .002f, 0f));
                var data = new Vector4[9];
                data[0] = new Vector4(Bits(1), Bits(1 << 3), 0f, 0f);       // a custom sender of player 1
                data[8] = new Vector4(Bits(2), Bits(1), 0f, 0f);            // one contact
                material.SetMatrixArray("_VRChatContact_Transforms_MCR_Indent", places);
                material.SetVectorArray("_VRChatContact_Data_MCR_Indent", data);
                Graphics.Blit(null, rt, material);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                return read.GetPixels();
            }
            float Apart(Color[] a, Color[] b) => a.Zip(b, (x, y) => Mathf.Max(Mathf.Abs(x.r - y.r), Mathf.Abs(x.g - y.g), Mathf.Abs(x.b - y.b), Mathf.Abs(x.a - y.a))).Max();

            Texture2D white = Mask(x => 1f), black = Mask(x => 0f), ramp = Mask(x => Mathf.Clamp01(.5f + (x - .5f) * 5f));    // over 2 cm
            Color[] soft = Press(white, 0f, .016f), hard = Press(white, 0f, .003f), blend = Press(ramp, 1f, .016f);
            Require(soft.Min(c => c.g) < -.004f, "the contact leaves no dent: " + soft.Min(c => c.g));
            Require(Apart(soft, hard) > .001f, "soft and hard look the same");
            Require(Press(ramp, 0f, .016f).SequenceEqual(soft), "a mask changes the skin while the setting is off");
            Require(Apart(Press(white, 1f, .016f), soft) < 1e-6f, "white is not the softness of the material");
            Require(Apart(Press(black, 1f, .016f), hard) < 1e-6f, "black is not the hardest softness");
            Require(Apart(Press(black, 1f, .016f, .05f), soft) < 1e-6f, "the hardest softness makes the skin softer");
            float left = 0f, right = 0f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    if (x < size * 3 / 10) left = Mathf.Max(left, Mathf.Abs(blend[i].g - hard[i].g));
                    if (x > size * 7 / 10) right = Mathf.Max(right, Mathf.Abs(blend[i].g - soft[i].g));
                    if (x + 1 == size || y + 1 == size) continue;
                    Color a = blend[i], u = blend[i + 1], v = blend[i + size];
                    float area = ((u.r - a.r) * (v.b - a.b) - (u.b - a.b) * (v.r - a.r)) * (size / width) * (size / width);
                    Require(area > .4f, "the skin folds at " + x + ", " + y + ": " + area);
                    Require(Mathf.Max(Mathf.Abs(u.g - a.g), Mathf.Abs(v.g - a.g)) < 2f * width / size, "the skin tears at " + x + ", " + y);
                }
            Require(left < 1e-6f && right < 1e-6f, "outside the gradient: " + left + ", " + right);
        }
        finally
        {
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(rt);
            foreach (Object o in masks.Cast<Object>().Concat(new Object[] { read, material, shader })) Object.DestroyImmediate(o);
        }

        // Sheer Hair draws the hair again with shaders of its own, which have to be pressed the same way.
        Material hair = NewMaterial("Hair", true);
        hair.SetFloat("_MCR_IndentSoftMask", 1f);
        hair.SetFloat("_MCR_IndentSoftMin", .007f);
        foreach (string name in new[] { "MacaronHairDepth", "MacaronHairFakeShadow" })
        {
            Shader part = AssetDatabase.LoadAssetAtPath<Shader>("Assets/!Macaron_edit/lilMCR_SheerHair/Shader/" + name + ".shader");
            Require(part != null && !ShaderUtil.ShaderHasError(part), name + " has an error");
            var copy = new Material(part);
            Call("Macaron.Hair.HairBuilder", "CopyIndentToAux", hair, copy);
            Require(copy.GetFloat("_MCR_IndentSoftMask") == 1f && copy.GetFloat("_MCR_IndentSoftMin") == .007f, name + " does not get the softness mask");
            Object.DestroyImmediate(copy);
        }
    }
}
