// In a disposable lilMCR project, copy this file to Assets/Editor.
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod HairEyeChecks.Run -logFile <log>
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public static class HairEyeChecks
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType(name)).First(t => t != null);

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void CheckOverlay(bool explicitOverlay)
    {
        var builder = Find("Macaron.Hair.HairBuilder");
        var work = builder.GetNestedType("Work", BindingFlags.NonPublic);
        var face = Activator.CreateInstance(work, true);
        var selection = Find("Macaron.Hair.FaceSelection");
        var picks = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(selection));
        var mesh = new Mesh();
        var baseMat = new Material(Shader.Find("Hidden/Macaron/HairFakeShadow")) { renderQueue = 3000 };
        var overlay = new Material(baseMat);
        var area = new Material(baseMat);
        var areaOverlay = new Material(overlay);
        var root = new GameObject("HairOverlayTest");
        var clip = new AnimationClip();
        var ctrl = new AnimatorController();
        var result = Activator.CreateInstance(Find("Macaron.Hair.HairBuildResult"), true);
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up,
                new Vector3(8,0,0), new Vector3(9,0,0), new Vector3(9,1,0) };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[]{0,1,2,3,4,5}, 0);
            mesh.SetTriangles(new[]{0,1,2}, 1);
            for (int slot = explicitOverlay ? 1 : 0; slot >= 0; slot--)
            {
                var pick = Activator.CreateInstance(selection);
                selection.GetField("subMesh").SetValue(pick, slot);
                selection.GetField("triangles").SetValue(pick, new[]{0});
                picks.Add(pick);
            }
            var materials = new List<Material>{baseMat,overlay};
            work.GetField("mesh").SetValue(face, mesh);
            work.GetField("materials").SetValue(face, materials);
            Func<Material,Material> convert = m => m == baseMat ? area : areaOverlay;
            var splits = (List<(int orig, int dest, bool full)>)builder.GetMethod("SplitArea", Static)
                .Invoke(null, new object[]{face,picks,2,convert});
            int first = materials.IndexOf(area), last = materials.IndexOf(areaOverlay);
            Require(first >= 0 && last > first, $"area slot {first}, overlay slot {last}");
            Require(mesh.GetTriangles(0).SequenceEqual(new[]{3,4,5}) && mesh.GetIndexCount(1)==0
                && mesh.GetTriangles(first).SequenceEqual(new[]{0,1,2})
                && mesh.GetTriangles(last).SequenceEqual(new[]{0,1,2}), "triangle loss or duplication");

            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = materials.ToArray();
            var hair = root.AddComponent(Find("Macaron.Hair.MacaronSheerHair"));
            hair.GetType().GetField("face").SetValue(hair, renderer);
            EditorCurveBinding Binding(int index) => EditorCurveBinding.PPtrCurve("", typeof(SkinnedMeshRenderer),
                $"m_Materials.Array.data[{index}]");
            AnimationUtility.SetObjectReferenceCurve(clip, Binding(1),
                new[]{new ObjectReferenceKeyframe { time=.5f, value=overlay }});
            ctrl.AddLayer("Test");
            ctrl.layers[0].stateMachine.AddState("Swap").motion = clip;
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = ctrl;
            Func<(int slot, Material mat),Material> resolve = pair => convert(pair.mat);
            builder.GetMethod("SyncSplitAreaClips", Static).Invoke(null, new object[]{hair,splits,resolve,result});
            var output = animator.runtimeAnimatorController.animationClips.Single();
            var key = AnimationUtility.GetObjectReferenceCurve(output, Binding(last)).Single();
            Require(key.value == areaOverlay && Mathf.Approximately(key.time,.5f), "overlay animation");
            Require(AnimationUtility.GetObjectReferenceCurve(clip, Binding(1)).Single().value == overlay, "source clip modified");
        }
        finally
        {
            Object.DestroyImmediate(root);
            result.GetType().GetMethod("Destroy").Invoke(result, null);
            foreach (var obj in new Object[]{ctrl,clip,mesh,baseMat,overlay,area,areaOverlay})
                if (obj != null) Object.DestroyImmediate(obj);
        }
    }

    static void CheckBoundary(int sides, int expected)
    {
        // A fan has one boundary. 100001 edges close exactly at the traversal limit.
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        try
        {
            var points = new Vector3[sides + 1];
            var tris = new int[sides * 3];
            // Avoid the pathological a^b hash distribution of sequential Int64 edge keys.
            var order = Enumerable.Range(0, sides).ToArray();
            var random = new System.Random(42);
            for (int i=sides-1; i>0; i--)
            {
                int j = random.Next(i+1);
                (order[i],order[j]) = (order[j],order[i]);
            }
            for (int i=0; i<sides; i++)
            {
                float angle = i * (2 * Mathf.PI / sides);
                points[order[i]] = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);
                tris[3*i] = order[i];
                tris[3*i+1] = order[(i+1) % sides];
                tris[3*i+2] = sides;
            }
            mesh.vertices = points;
            mesh.triangles = tris;
            var ids = new[]{tris};
            var loops = (IList)Find("lilMCR.EyeAOCap.EyeCapBuilder").GetMethod("BoundaryLoops", Static)
                .Invoke(null, new object[]{mesh,ids,ids,points.Length,points,0});
            Require(loops.Count == expected, $"expected {expected} closed loops, got {loops.Count}");
            if (expected == 1)
                Require(((int[])loops[0].GetType().GetField("vertices").GetValue(loops[0])).Length == sides, "truncated");
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    // A script reload restores the plain fields of the UV window but not its holes: they must be loaded again.
    static void CheckHoleWindowReload()
    {
        var window = ScriptableObject.CreateInstance(Find("lilMCR.EyeAOCap.EyeCapUvWindow"));
        var mesh = new Mesh();
        try
        {
            const BindingFlags field = BindingFlags.Instance | BindingFlags.NonPublic;
            var loaded = window.GetType().GetField("loadedMesh", field);
            loaded.SetValue(window, mesh);
            window.GetType().GetField("tris", field).SetValue(window, new int[3]);
            window.GetType().GetMethod("OnDisable", field).Invoke(window, null);
            window.GetType().GetMethod("OnEnable", field).Invoke(window, null);
            Require(loaded.GetValue(window) as Mesh == null, "the window keeps an empty hole list after a reload");
        }
        finally { Object.DestroyImmediate(window); Object.DestroyImmediate(mesh); }
    }

    // The hair helper shaders share the Skin Press code but have none of its tessellation properties. An error in a keyword
    // variant only shows when that variant is compiled.
    static void CheckHairSkinPressVariants()
    {
        foreach (string name in new[] { "Hidden/Macaron/HairDepth", "Hidden/Macaron/HairFakeShadow" })
        {
            var sub = ShaderUtil.GetShaderData(Shader.Find(name)).GetSubshader(0);
            for (int i = 0; i < sub.PassCount; i++)
                foreach (var stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                    foreach (var keywords in new[] { new[] { "_MCR_INDENT_ON" }, new[] { "_MCR_INDENT_ON", "STEREO_INSTANCING_ON", "INSTANCING_ON" }, new string[0] })
                    {
                        var v = sub.GetPass(i).CompileVariant(stage, keywords, ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                        Require(v.Success, $"{name} {stage} {string.Join(" ", keywords)}: " + string.Join("; ", v.Messages.Select(m => m.message)));
                    }
        }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch project only");
        int passed=0, failed=0;
        void Test(string name, Action action)
        {
            try { action(); Debug.Log("GEOMETRY PASS " + name); passed++; }
            catch (Exception ex) { Debug.LogError("GEOMETRY FAIL " + name + " " + ex.GetBaseException()); failed++; }
        }
        Test("automatic overlay", () => CheckOverlay(false));
        Test("explicit overlay", () => CheckOverlay(true));
        Test("closed eye", () => CheckBoundary(12,1));
        Test("closed at limit", () => CheckBoundary(100001,1));
        Test("open at limit", () => CheckBoundary(100002,0));
        Test("eye hole window after a reload", CheckHoleWindowReload);
        Test("hair shaders with Skin Press", CheckHairSkinPressVariants);
        Debug.Log($"GEOMETRY RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed==0 ? 0 : 1);
    }
}
