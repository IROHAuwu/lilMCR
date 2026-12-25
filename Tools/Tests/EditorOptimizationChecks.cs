// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod EditorOptimizationChecks.Run -logFile <log>
// In an open editor call EditorOptimizationChecks.RunOpenScene() instead: it returns the report and changes neither the scene nor the project.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

public static class EditorOptimizationChecks
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType(name)).First(t => t != null);

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    delegate bool Line(ref Vector2 a, ref Vector2 b, float w, float h);
    delegate int Polygon(Vector2 a, Vector2 b, Vector2 c, float w, float h, Vector2[] x, Vector2[] y);
    static T Bind<T>(string type, string method) where T : Delegate
        => (T)Find(type).GetMethod(method, Static).CreateDelegate(typeof(T));

    static void CheckUv()
    {
        // Mask Generator stays independent of the core assembly and supplies a reference implementation.
        const string mask = "LilMCR.MaskGenerator.UvMaskWindow";
        const string mesh = "liltoon_MCR.MeshEditor.MeshEditorWindow";
        const string hair = "Macaron.Hair.HairUvWindow";
        var reference = Bind<Polygon>(mask, "ClipPolygonRect");
        var line = Bind<Line>(mask, "ClipLineRect");
        var polygons = new[] { Bind<Polygon>(mesh, "ClipPolygonRect"), Bind<Polygon>(hair, "ClipPolygonRect") };
        var lines = new[] { Bind<Line>(mesh, "ClipLineRect"), Bind<Line>(hair, "ClipLineRect") };
        var x = new Vector2[12]; var y = new Vector2[12];
        var p = new Vector2[12]; var q = new Vector2[12];
        var random = new System.Random(221);
        Vector2 Next() => new Vector2(random.Next(-1500, 3000) * .25f, random.Next(-800, 1600) * .25f);
        const float w = 327.5f, h = 143.25f;
        for (int i = 0; i < 4096; ++i)
        {
            Vector2 a = Next(), b = Next(), c = Next();
            if (i % 11 == 0) a.x = b.x = 0;
            if (i % 13 == 0) a.y = b.y = h;
            if (i % 17 == 0) c = a;
            int count = reference(a, b, c, w, h, x, y);
            foreach (var clip in polygons)
            {
                Require(clip(a, b, c, w, h, p, q) == count, "polygon size " + i);
                for (int j = 0; j < count; ++j) Require(x[j].Equals(p[j]), "polygon vertex " + i);
            }
            Vector2 start = a, end = b;
            bool expected = line(ref start, ref end, w, h);
            foreach (var clip in lines)
            {
                Vector2 s = a, e = b;
                Require(clip(ref s, ref e, w, h) == expected && s.Equals(start) && e.Equals(end), "line " + i);
            }
        }
        var screen = new Vector3[3]; var edges = new Vector3[6];
        MacaronUv.FillScreenCache(new Rect(-10, 20, 100, 50), new[] { Vector2.zero, Vector2.one, Vector2.up },
            new[] { 2, 1, 0 }, 1, screen, edges);
        Require(screen[0].Equals(new Vector3(-10, 70)) && screen[1].Equals(new Vector3(90, 20)) &&
            screen[2].Equals(new Vector3(-10, 20)), "screen UVs");
        Require(edges.SequenceEqual(new[] { screen[2], screen[1], screen[1], screen[0], screen[0], screen[2] }), "edge order");
    }

    static void CheckLid()
    {
        var collect = Bind<Action<List<int>, List<int>>>("lilMCR.EyeAOCap.EyeCapInspector", "CollectLidBoundary");
        var result = new List<int>();
        collect(new List<int> { 0, 1, 2, 2, 1, 3 }, result);
        var edges = new HashSet<int>();
        for (int i = 0; i < result.Count; i += 2) edges.Add(10 * result[i] + result[i + 1]);
        Require(result.Count == 8 && edges.SetEquals(new[] { 1, 2, 13, 23 }), "shared lid edge");
    }

    static void CheckOverlay()
    {
        var type = Find("liltoon_MCR.ColorChanger.CCWindow").GetNestedType("OverlayLines", BindingFlags.NonPublic);
        var buffer = Activator.CreateInstance(type, new object[] { 12 });
        T BindInstance<T>(string method) where T : Delegate
            => (T)type.GetMethod(method).CreateDelegate(typeof(T), buffer);
        var clear = BindInstance<Action>("Clear");
        var add = BindInstance<Action<Vector3, Vector3, Vector3>>("AddTriangle");
        var vertices = BindInstance<Func<Vector3[]>>("Segments");
        add(Vector3.zero, Vector3.up, Vector3.right);
        var first = vertices();
        clear();
        add(Vector3.forward, Vector3.right, Vector3.down);
        Require(ReferenceEquals(first, vertices()) && first[0] == Vector3.forward, "stale overlay position");
        add(Vector3.one, Vector3.up, Vector3.zero);
        Require(vertices().Length == 12 && (bool)type.GetProperty("Full").GetValue(buffer), "line limit");
        clear();
        Require(vertices().Length == 0, "empty overlay");
        add(Vector3.up, Vector3.left, Vector3.zero);
        Require(vertices().SequenceEqual(new[] { Vector3.up, Vector3.left, Vector3.left,
            Vector3.zero, Vector3.zero, Vector3.up }), "stale overlay tail");
    }

    static void CheckHierarchy()
    {
        var root = new GameObject("HierarchyCheck");
        try
        {
            var child = new GameObject("Inactive");
            child.transform.SetParent(root.transform);
            child.SetActive(false);
            var renderer = child.AddComponent<MeshRenderer>();
            var scratch = new List<Renderer>();
            var method = Find("lilMCR.BodyStudio.BodyStudioWindow").GetMethod("CountChildren", Static)
                .MakeGenericMethod(typeof(Renderer));
            int Count() => (int)method.Invoke(null, new object[] { root, scratch });
            Require(Count() == 1 && scratch.Count == 0, "inactive renderer or retained references");
            Object.DestroyImmediate(renderer);
            Require(Count() == 0, "stale renderer count");
        }
        finally { Object.DestroyImmediate(root); }
    }

    static void CheckClothing()
    {
        var root = new GameObject("ShapeCheck");
        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right,
                Vector3.forward, Vector3.forward + Vector3.up, Vector3.forward + Vector3.right };
            mesh.triangles = new[] { 0, 1, 2, 3, 4, 5 };
            var delta = new Vector3[6];
            delta[1] = Vector3.down;
            mesh.AddBlendShapeFrame("Hide", 100, delta, null, null);
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            var method = Find("lilMCR.BodyStudio.BodySurfaceBvh").GetMethod("CollectActiveNonCollapsedTriangles", Static);
            int[] Collect(bool useShapes) => (int[])method.Invoke(null, new object[] { smr, mesh, useShapes, .05f, null });
            Require(Collect(true).Length == 6, "rest triangles");
            smr.SetBlendShapeWeight(0, 100);
            Require(Collect(true).SequenceEqual(new[] { 3, 4, 5 }), "collapsed triangles");
            Require(Collect(false).Length == 6, "disabled BlendShapes");
            smr.SetBlendShapeWeight(0, 0);
            Require(Collect(true).Length == 6, "restored triangles");
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
    }

    // The notice "nothing uses the depth light" and its button.
    static void CheckUnusedDepthLight()
    {
        var root = new GameObject("DepthLightCheck");
        var worn = new Material(Shader.Find("Macaron/lilToon"));
        var swapped = new Material(worn);
        var clip = new AnimationClip();
        // As on an avatar: files. Unity does not list what a controller in memory refers to.
        const string folder = "Assets/lilMCR_OptimizationCheck";
        AssetDatabase.CreateFolder("Assets", "lilMCR_OptimizationCheck");
        AssetDatabase.CreateAsset(swapped, folder + "/Swapped.mat");
        AssetDatabase.CreateAsset(clip, folder + "/Clip.anim");
        try
        {
            var body = new GameObject("Body");
            body.transform.SetParent(root.transform);
            body.AddComponent<MeshRenderer>().sharedMaterial = worn;
            string[] switches = { "_MCR_OccEnable", "_MCR_ShadowEnable", "_MCR_DepthRimEnable" };
            foreach (string s in switches) { worn.SetFloat(s, 0f); swapped.SetFloat(s, 0f); }
            MacaronDepthSource.InstallAndSync(root);

            var uses = (System.Collections.IDictionary)typeof(MacaronPrereqCache).GetField("DepthUses", Static).GetValue(null);
            var refresh = typeof(MacaronPrereqCache).GetMethod("RefreshDepthUse", Static);
            bool Unused()
            {
                MacaronPrereqCache.Invalidate();
                MacaronPrereqCache.IsDepthLightUnused(root);
                refresh.Invoke(null, new[] { root, uses[root.GetInstanceID()] });
                return MacaronPrereqCache.IsDepthLightUnused(root);
            }

            Require(!MacaronPrereqCache.IsDepthLightUnused(root), "an answer before the first check: it ran inside OnGUI");
            Require(Unused(), "a light nothing uses is not noticed");
            foreach (string s in switches)
            {
                worn.SetFloat(s, 1f);
                Require(!MacaronPrereqCache.IsDepthLightUnused(root), s + " is switched on and the notice stays");
                Require(!Unused(), s + " needs the light");
                Require(!MacaronDepthSource.RemoveUnused(root) && MacaronContainer.FindDepthSource(root) != null, s + ": the light was removed");
                worn.SetFloat(s, 0f);
            }

            root.AddComponent<Animator>().runtimeAnimatorController = AnimatorController.CreateAnimatorControllerAtPathWithClip(folder + "/Controller.controller", clip);
            Require(Unused(), "an empty clip counts");
            var slot = EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, slot, new[] { new ObjectReferenceKeyframe { value = swapped } });
            Require(Unused(), "a swapped material without depth effects counts");
            swapped.SetFloat("_MCR_OccEnable", 1f);
            Require(!Unused(), "a material that a clip brings in needs the light");
            AnimationUtility.SetObjectReferenceCurve(clip, slot, null);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(MeshRenderer), "material._MCR_ShadowEnable"), AnimationCurve.Constant(0f, 1f, 1f));
            Require(!Unused() && !MacaronDepthSource.RemoveUnused(root), "a clip that switches a depth effect on needs the light");
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(MeshRenderer), "material._MCR_ShadowEnable"), null);

            var worldShadow = new GameObject(MacaronContainer.WorldShadowName);
            worldShadow.transform.SetParent(MacaronContainer.FindDepthSource(root).parent);
            Require(!Unused(), "World Shadow needs the light");
            Object.DestroyImmediate(worldShadow);

            Require(Unused() && MacaronDepthSource.RemoveUnused(root), "the light was not removed");
            Require(MacaronContainer.FindDepthSource(root) == null && !MacaronPrereqCache.IsDepthLightUnused(root), "the light is still there");
            Undo.PerformUndo();
            Require(MacaronContainer.FindDepthSource(root) != null, "one undo does not bring the light back");
        }
        finally
        {
            Undo.ClearUndo(root);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(worn);
            AssetDatabase.DeleteAsset(folder);
        }
    }

    /// <summary>Times the clip walks of a build on an avatar in the scene (nothing is changed): the one of the keyword sync,
    /// which an avatar without a lilMCR material skips, and the one of the Offset Rim gradient. The material list is what a
    /// check before the second walk would cost.</summary>
    public static string TimeClipWalks(GameObject avatar, int runs = 7)
    {
        if (avatar == null) return "no avatar";
        int clips = 0, curves = 0, swaps = 0, materials = 0, macaron = 0;
        void List()
        {
            List<Material> all = MacaronCore.CollectAvatarMaterials(avatar);
            materials = all.Count;
            macaron = all.Count(MacaronCore.IsMacaronMaterial);
        }
        void Keywords() => MacaronCore.CollectAnimatedMaterials(avatar);
        void Gradient()
        {
            clips = swaps = 0;
            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                clips++;
                foreach (EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(scoped.Clip))
                {
                    if (!typeof(Renderer).IsAssignableFrom(b.type) || !MacaronBuildClipUtility.TryParseMaterialSlotIndex(b.propertyName, out _)) continue;
                    swaps++;
                    Array.Exists(AnimationUtility.GetObjectReferenceCurve(scoped.Clip, b), k => MacaronCore.UsesRimGradient(k.value as Material));
                }
            }
        }
        string Time(string name, Action walk)
        {
            var ms = new double[Math.Max(1, runs)];
            for (int i = 0; i < ms.Length; i++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                walk();
                ms[i] = watch.Elapsed.TotalMilliseconds;
            }
            double first = ms[0];
            Array.Sort(ms);
            return $"{name}: first {first:F1} ms, median {ms[ms.Length / 2]:F1} ms, best {ms[0]:F1} ms\n";
        }
        string report = Time("material list", List) + Time("keyword sync walk", Keywords) + Time("Offset Rim walk", Gradient);
        foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar)) curves += AnimationUtility.GetCurveBindings(scoped.Clip).Length;
        return $"{avatar.name}: {clips} clips, {curves} curves, {swaps} material swaps, {materials} materials ({macaron} lilMCR), {Math.Max(1, runs)} runs\n" + report;
    }

    static readonly Action[] Checks = { CheckUv, CheckLid, CheckOverlay, CheckHierarchy, CheckClothing, CheckUnusedDepthLight };

    public static string RunOpenScene()
    {
        var log = new System.Text.StringBuilder();
        int failed = 0;
        foreach (Action test in Checks)
        {
            try { test(); log.AppendLine("OPT PASS " + test.Method.Name); }
            catch (Exception e) { log.AppendLine("OPT FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        return log.Append($"OPT RESULT passed={Checks.Length - failed} failed={failed}").ToString();
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        string report = RunOpenScene();
        Debug.Log(report);
        EditorApplication.Exit(report.EndsWith("failed=0") ? 0 : 1);
    }
}
