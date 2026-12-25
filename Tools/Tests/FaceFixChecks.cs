// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod FaceFixChecks.Run -logFile <log>
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using lilMCR.FaceFix;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class FaceFixChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
    static void Require(bool ok, string m) { if (!ok) throw new Exception(m); }

    // Flat sheet in the XY plane facing +z; all lengths in meters times lpm (mesh units per meter).
    static void Sheet(int n, float edge, float z, float lpm, List<Vector3> verts, List<int> tris)
    {
        int start = verts.Count;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) verts.Add(new Vector3(x * edge, y * edge, z) * lpm);
        for (int y = 0; y < n - 1; y++) for (int x = 0; x < n - 1; x++)
        {
            int i = start + y * n + x;
            tris.AddRange(new[] { i, i + 1, i + n, i + 1, i + n + 1, i + n });
        }
    }

    // Dense lids have ~1 mm edges; x100 armatures (Blender's default FBX export) store meshes 100 times smaller.
    public static void SkinClearance(float lpm, float edge)
    {
        const int n = 12;
        var verts = new List<Vector3>(); var tris = new List<int>();
        Sheet(n, edge, 0f, lpm, verts, tris);
        var v = verts.ToArray();
        var type = Find("lilMCR.FaceFix.FaceFixBuilder").GetNestedType("FaceSkinGrid", All);
        object grid = Activator.CreateInstance(type, All, null, new object[]
            { tris.ToArray(), null, v.Length, Vector3.right, Vector3.up, Vector3.forward, lpm }, null);
        type.GetMethods(All).First(m => m.Name == "Rebuild" && m.GetParameters().Length == 1).Invoke(grid, new object[] { v });
        var args = new object[] { new Vector3(5.3f * edge, 5.3f * edge, .001f) * lpm, v, .003f * lpm, 0f, Vector3.zero, -1, Vector3.zero };
        bool hit = (bool)type.GetMethod("TryQueryClearance", All).Invoke(grid, args);
        Require(hit, $"no skin found below the overlay (lpm={lpm} edge={edge})");
        float clearance = (float)args[3] / lpm;
        Require(Mathf.Abs(clearance - .001f) < 1e-5f, $"clearance {clearance} m instead of 0.001 (lpm={lpm} edge={edge})");
        Require(Vector3.Dot((Vector3)args[4], Vector3.forward) > .999f, $"skin normal {args[4]} (lpm={lpm} edge={edge})");
    }

    // Lash sheets 0.2 mm in front of the lid must stay separate vertices at every FBX scale.
    static void Weld(float lpm)
    {
        var verts = new List<Vector3>(); var tris = new List<int>();
        Sheet(12, .001f, 0f, lpm, verts, tris);
        Sheet(12, .001f, .0002f, lpm, verts, tris);
        var mesh = new Mesh { vertices = verts.ToArray(), triangles = tris.ToArray() };
        try
        {
            var cacheType = Find("lilMCR.FaceFix.FaceFixMeshCache");
            object cache = Activator.CreateInstance(cacheType, true);
            cacheType.GetField("localUnitsPerMeter", All).SetValue(cache, lpm);
            Find("lilMCR.FaceFix.FaceFixAnalyzer").GetMethod("BuildTopology", All).Invoke(null, new[] { mesh, verts.ToArray(), cache });
            int welded = (int)cacheType.GetField("weldedCount", All).GetValue(cache);
            Require(welded == verts.Count, $"{verts.Count - welded} distinct vertices merged (lpm={lpm})");
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    public static void TrackingNames()
    {
        var classify = Find("lilMCR.FaceFix.FaceFixStandardFt").GetMethod("ClassifyStandardFt", All);
        void Role(string shape, string role)
        {
            string actual = classify.Invoke(null, new object[] { shape }).ToString();
            Require(actual == role, shape + ": " + actual + " instead of " + role);
        }
        foreach (string s in new[] { "Left", "Right" })
        {
            foreach (string k in new[] { "LipSuckUpper", "LipSuckLower", "LipSuckCorner", "LipFunnelUpper", "LipFunnelLower", "LipPuckerUpper", "LipPuckerLower" })
                Role(k + s, "MouthAdditiveFt");
            Role("NasalDilation" + s, "NonClosureUpperOrTongueFt");
            Role("NasalConstrict" + s, "NonClosureUpperOrTongueFt");
        }
        Role("JawMandibleRaise", "MouthAdditiveFt");
        foreach (string s in new[] { "_L", "_R" })
        {
            foreach (string k in new[] { "mouthSmile", "mouthFrown", "mouthDimple", "mouthStretch", "mouthPress", "mouthUpperUp", "mouthLowerDown" })
                Role(k + s, "MouthAdditiveFt");
            foreach (string k in new[] { "browDown", "browOuterUp", "noseSneer", "eyeLookIn" }) Role(k + s, "NonClosureUpperOrTongueFt");
            Role("eyeBlink" + s, "EyeClosureTarget");
        }
        foreach (string s in new[] { "Smile", "angry_L", "eye_small_R", "mouth_small", "Hair", "Tail" }) Role(s, "None");
    }

    // Neck Seam saves a new head mesh after a permanent Face Fix bake: the bake must stay active or the build applies it twice.
    static void BakeSurvivesMeshSwap()
    {
        var root = new GameObject("Avatar");
        var baked = new Mesh { name = "Baked", vertices = new Vector3[3], triangles = new[] { 0, 1, 2 } };
        var neck = Object.Instantiate(baked);
        try
        {
            var face = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
            face.transform.SetParent(root.transform);
            var fix = root.AddComponent<MacaronFaceFix>();
            fix.faceRenderer = face; fix.permanentBakedMesh = baked; face.sharedMesh = baked;
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(face, "swap");
            face.sharedMesh = neck;
            MacaronMeshEditEvents.Notify(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Flip, AvatarRoot = root.transform, SourceRenderer = face,
                PreviousMesh = baked, NewMesh = neck, SourceMeshChanged = true,
            });
            Undo.FlushUndoRecordObjects();
            Require(fix.IsPermanentBakeActive, "permanent bake dropped after the mesh was replaced");
            Undo.PerformUndo();
            Require(face.sharedMesh == baked && fix.IsPermanentBakeActive, "undo left mesh and bake state different");
        }
        finally
        {
            Object.DestroyImmediate(root); Object.DestroyImmediate(baked); Object.DestroyImmediate(neck);
        }
    }

    // Resets inside an MA Merge Motion (Blend Tree) keep the edit like those of every other controller. Needs Modular Avatar.
    public static void MergeMotionResets()
    {
        var mergeType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("nadena.dev.modular_avatar.core.ModularAvatarMergeBlendTree")).FirstOrDefault(t => t != null);
        if (mergeType == null) { Debug.Log("FACEFIX SKIP Modular Avatar is not installed"); return; }
        var avatar = new GameObject("Avatar");
        var made = new List<Object>();
        AnimationClip Clip(string path, float value)
        {
            var clip = new AnimationClip { name = path + value };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), "blendShape.eye_big"), AnimationCurve.Constant(0f, 1f, value));
            made.Add(clip);
            return clip;
        }
        float Value(Motion motion)
        {
            var clip = (AnimationClip)motion;
            return AnimationUtility.GetEditorCurve(clip, AnimationUtility.GetCurveBindings(clip).Single()).Evaluate(.5f);
        }
        try
        {
            var gimmick = new GameObject("Gimmick").transform; gimmick.SetParent(avatar.transform);
            var face = new GameObject("Face").AddComponent<SkinnedMeshRenderer>(); face.transform.SetParent(gimmick);
            AnimationClip reset = Clip("Face", 0f), used = Clip("Face", 60f), other = Clip("Gimmick/Face", 0f);
            var tree = new UnityEditor.Animations.BlendTree { blendType = UnityEditor.Animations.BlendTreeType.Direct };
            made.Add(tree);
            foreach (var clip in new[] { reset, used, other }) tree.AddChild(clip);
            var merge = gimmick.gameObject.AddComponent(mergeType);
            MacaronCore.WriteMergeMotion(merge, tree);

            var apply = Find("lilMCR.FaceFix.FaceFixAnimPatch").GetMethod("Apply", All);
            object[] args = apply.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
            args[0] = avatar; args[1] = face; args[2] = new Dictionary<string, float> { { "eye_big", 30f } }; args[3] = (Action<Object>)made.Add;
            Require((int)apply.Invoke(null, args) == 1, "patched curves");
            var patched = (UnityEditor.Animations.BlendTree)MacaronCore.ReadMergeMotion(merge);
            Require(patched != tree && tree.children[0].motion == reset && Value(reset) == 0f, "the project's tree or clip was changed");
            Require(Value(patched.children[0].motion) == 30f, "the reset still removes the edit");
            Require(patched.children[1].motion == used && patched.children[2].motion == other, "a clip that needs no change was replaced");
        }
        finally
        {
            Object.DestroyImmediate(avatar);
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
        }
    }

    static void EditCurve(AnimationClip clip, params float[] values) => AnimationUtility.SetEditorCurve(clip,
        EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.eye_big"),
        new AnimationCurve(values.Select((v, i) => new Keyframe(i, v, 0f, 0f)).ToArray()));

    // A face with a blink and an edit key at 30, and an Animator whose clips write the edit key.
    static void WithFace(Action<GameObject, MacaronFaceFix, Mesh, Func<AnimationClip[]>, List<Object>> check, params AnimationClip[] clips)
    {
        var avatar = new GameObject("Avatar");
        var made = new List<Object>(clips);
        try
        {
            var verts = new List<Vector3>(); var tris = new List<int>();
            Sheet(12, .004f, 0f, 1f, verts, tris);
            var mesh = new Mesh { name = "Face", vertices = verts.ToArray(), triangles = tris.ToArray() }; made.Add(mesh);
            mesh.RecalculateNormals();
            mesh.AddBlendShapeFrame("blink", 100f, verts.Select(v => Vector3.down * .01f).ToArray(), null, null);
            mesh.AddBlendShapeFrame("eye_big", 100f, verts.Select(v => Vector3.up * .01f).ToArray(), null, null);
            var face = new GameObject("Face").AddComponent<SkinnedMeshRenderer>(); face.transform.SetParent(avatar.transform);
            face.sharedMesh = mesh;
            face.SetBlendShapeWeight(1, 30f);
            var controller = new UnityEditor.Animations.AnimatorController(); made.Add(controller);
            controller.AddLayer("Expressions");
            var states = controller.layers[0].stateMachine; made.Add(states);
            foreach (var clip in clips)
            {
                var state = states.AddState(clip.name); made.Add(state);
                state.motion = clip;
            }
            var animator = avatar.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            var fix = new GameObject("Fix").AddComponent<MacaronFaceFix>(); fix.transform.SetParent(avatar.transform);
            fix.faceRenderer = face;
            fix.forcedModifiers.Add("eye_big");
            check(avatar, fix, mesh, () => animator.runtimeAnimatorController.animationClips, made);
        }
        finally
        {
            Object.DestroyImmediate(avatar);
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
        }
    }

    static float EditValue(IEnumerable<AnimationClip> clips, string name)
    {
        var clip = clips.Single(c => c.name == name);
        return AnimationUtility.GetEditorCurve(clip, AnimationUtility.GetCurveBindings(clip).Single()).Evaluate(.5f);
    }

    static AnimationClip EditClip(string name, params float[] values)
    {
        var clip = new AnimationClip { name = name };
        EditCurve(clip, values);
        return clip;
    }

    // A clip that holds the edit key at the user's own value: exact as it is in non-destructive mode, so no advice to bake.
    public static void HeldEditIsNoConflict()
    {
        AnimationClip reset = EditClip("Reset", 0f, 0f), held = EditClip("Held", 30f, 30f);
        WithFace((avatar, fix, mesh, clips, made) =>
        {
            int Used(float weight)
            {
                fix.faceRenderer.SetBlendShapeWeight(1, weight);
                var analyze = Find("lilMCR.FaceFix.FaceFixAnalyzer").GetMethod("Analyze", All);
                object[] args = analyze.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
                args[0] = avatar; args[1] = fix; args[2] = fix.faceRenderer; args[4] = true;
                object analysis = analyze.Invoke(null, args);
                Require((int)analysis.GetType().GetField("selectedModifierCount", All).GetValue(analysis) == 1, "the edit key is not an edit");
                return (int)analysis.GetType().GetField("animUsedModifierCount", All).GetValue(analysis);
            }
            Require(Used(30f) == 0, "a clip at the edit's own weight counts as a conflict");
            Require(Used(20f) == 1, "a clip at another weight is no conflict");
            EditCurve(held, 30f, 45f);
            Require(Used(30f) == 1, "a clip that moves the key is no conflict");
        }, reset, held);
    }

    // Clips of an avatar whose repaired mesh is an asset. What was baked decides, not the mode chosen later.
    public static void PermanentBakeClips()
    {
        void Case(bool baseBake)
        {
            AnimationClip reset = EditClip("Reset", 0f, 0f), held = EditClip("Held", 30f, 30f), used = EditClip("Used", 60f, 60f);
            WithFace((avatar, fix, mesh, clips, made) =>
            {
                var baked = Object.Instantiate(mesh); made.Add(baked);
                fix.originalMeshBackup = mesh; fix.permanentBakedMesh = baked; fix.faceRenderer.sharedMesh = baked;
                fix.applyMode = MacaronFaceFix.ApplyMode.BakeBase;
                fix.faceRenderer.SetBlendShapeWeight(1, baseBake ? 0f : 30f);
                if (baseBake) fix.originalBakedWeights.Add(new MacaronFaceFix.SavedWeight { name = "eye_big", weight = 30f });
                Find("lilMCR.FaceFix.FaceFixPlugin").GetMethod("PatchPermanentBake", All)
                    .Invoke(null, new object[] { avatar, fix, null, null, null, (Action<Object>)made.Add });
                var built = clips();
                string bake = baseBake ? "bake into the base: " : "non-destructive bake: ";
                Require(EditValue(built, "Reset") == (baseBake ? 0f : 30f), bake + "a reset plays the edit key at " + EditValue(built, "Reset"));
                Require(EditValue(built, "Held") == (baseBake ? 0f : 30f), bake + "a held edit plays the edit key at " + EditValue(built, "Held"));
                Require(EditValue(built, "Used") == 60f, bake + "an expression that uses the key was changed");
                Require(EditValue(new[] { reset, held, used }, "Held") == 30f && EditValue(new[] { reset, held, used }, "Reset") == 0f, "the project's clip was changed");
            }, reset, held, used);
        }
        Case(false);
        Case(true);
    }

    // Without the original mesh a restore can only pretend: the baked mesh would be repaired a second time.
    public static void LostOriginalIsNotRestored()
    {
        WithFace((avatar, fix, mesh, clips, made) =>
        {
            fix.permanentBakedMesh = mesh;
            object restored = Find("lilMCR.FaceFix.FaceFixBuilder").GetMethod("RestorePermanentAsset", All).Invoke(null, new object[] { fix });
            Require(false.Equals(restored) && fix.IsPermanentBakeActive, "a bake without its original counts as restored");
            fix.originalMeshBackup = Object.Instantiate(mesh); made.Add(fix.originalMeshBackup);
            restored = Find("lilMCR.FaceFix.FaceFixBuilder").GetMethod("RestorePermanentAsset", All).Invoke(null, new object[] { fix });
            Require(true.Equals(restored) && fix.faceRenderer.sharedMesh == fix.originalMeshBackup, "the original is not restored");
        });
    }

    // Mesh Editor steps back past the mesh the bake started from, to the one of the prefab: the edit is on no mesh then.
    public static void RestoreToAnEarlierMesh()
    {
        WithFace((avatar, fix, mesh, clips, made) =>
        {
            Mesh edited = Object.Instantiate(mesh), baked = Object.Instantiate(mesh); made.Add(edited); made.Add(baked);
            fix.originalMeshBackup = edited; fix.permanentBakedMesh = baked;
            fix.originalBakedWeights.Add(new MacaronFaceFix.SavedWeight { name = "eye_big", weight = 60f });
            fix.faceRenderer.sharedMesh = mesh;
            fix.faceRenderer.SetBlendShapeWeight(1, 0f);
            MacaronMeshEditEvents.Notify(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Restore, AvatarRoot = avatar.transform, SourceRenderer = fix.faceRenderer,
                PreviousMesh = baked, NewMesh = mesh, SourceMeshChanged = true,
            });
            Require(!fix.IsPermanentBakeActive, "the bake is still active on a mesh without it");
            Require(fix.faceRenderer.GetBlendShapeWeight(1) == 60f, "the edit is lost: " + fix.faceRenderer.GetBlendShapeWeight(1));
        });
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch test only");
        int passed = 0, failed = 0;
        void Case(string name, Action check)
        {
            try { check(); Debug.Log("FACEFIX PASS " + name); passed++; }
            catch (Exception e) { Debug.LogError("FACEFIX FAIL " + name + " " + e); failed++; }
        }
        foreach (float lpm in new[] { 1f, .01f, 100f })
        {
            foreach (float edge in new[] { .004f, .001f }) Case($"clearance lpm={lpm} edge={edge}", () => SkinClearance(lpm, edge));
            Case($"weld lpm={lpm}", () => Weld(lpm));
        }
        Case("tracking names", TrackingNames);
        Case("bake survives mesh swap", BakeSurvivesMeshSwap);
        Case("resets in MA Merge Motion", MergeMotionResets);
        Case("clip at the edit weight", HeldEditIsNoConflict);
        Case("clips after a permanent bake", PermanentBakeClips);
        Case("lost original mesh", LostOriginalIsNotRestored);
        Case("restore to an earlier mesh", RestoreToAnEarlierMesh);
        Debug.Log($"FACEFIX RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
