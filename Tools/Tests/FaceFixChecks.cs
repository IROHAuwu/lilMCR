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
        Debug.Log($"FACEFIX RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
