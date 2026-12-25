// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod MeshSafetyChecks.Run -logFile <log>
// In an open editor call MeshSafetyChecks.RunAll(): it runs the checks that leave the open scene alone and returns the report.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using Unity.Collections;
using Object = UnityEngine.Object;

public static class MeshSafetyChecks
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/MeshAgentCheck";
    const string Ops = "liltoon_MCR.MeshEditor.MeshEditorOps";
    static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
    static void Require(bool ok, string m) { if (!ok) throw new Exception(m); }
    static object Get(object o, string f) => o.GetType().GetField(f, All).GetValue(o);
    static void Info(string s) => Debug.Log("MESHQA INFO " + s);

    static GameObject avatar; static SkinnedMeshRenderer body; static Mesh source; static Transform[] bones;
    static readonly List<string> made = new List<string>();

    static object Op(string method, bool[] faces, params object[] extra)
    {
        var args = new object[] { body, 0, faces }.Concat(extra).ToArray();
        object r = Find(Ops).GetMethods(All).First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(null, args);
        Require((bool)Get(r, "Ok"), method + ": " + Get(r, "Message"));
        Undo.FlushUndoRecordObjects();
        Undo.IncrementCurrentGroup();
        return r;
    }

    static bool Exists(string p) => AssetDatabase.LoadAssetAtPath<Mesh>(p) != null;
    static string Path(object r) => (string)Get(r, "SavedAssetPath");

    // Grid on the +x side: unique positions, two submeshes, every vertex channel, five influences, multi frame shapes.
    static Mesh Rich(int n)
    {
        int count = n * n;
        var v = new Vector3[count]; var nor = new Vector3[count]; var tan = new Vector4[count];
        var u0 = new Vector2[count]; var u1 = new Vector3[count]; var u2 = new Vector4[count]; var u5 = new Vector2[count]; var col = new Color[count];
        for (int i = 0; i < count; i++)
        {
            int x = i % n, y = i / n;
            float fx = (float)x / n, fy = (float)y / n;
            v[i] = new Vector3(.05f + fx * .5f, fy * 1.2f, .05f * Mathf.Sin(x * .37f) * Mathf.Cos(y * .21f));
            nor[i] = new Vector3(Mathf.Sin(x), Mathf.Cos(y), 1.5f).normalized;
            tan[i] = new Vector4(nor[i].z, 0, -nor[i].x, (i & 1) == 0 ? 1 : -1);
            Vector3 t3 = ((Vector3)tan[i]).normalized; tan[i] = new Vector4(t3.x, t3.y, t3.z, tan[i].w);
            u0[i] = new Vector2(fx * 2 - .5f, fy); u1[i] = new Vector3(fy, fx, 3.25f); u2[i] = new Vector4(fx, fy, -7.5f, 12.125f); u5[i] = new Vector2(i, -i);
            col[i] = new Color(fx * 3f, fy, .3333333f, .1234567f);
        }
        var m = new Mesh { name = "Rich", indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        m.vertices = v; m.normals = nor; m.tangents = tan; m.colors = col;
        m.SetUVs(0, u0); m.SetUVs(1, u1); m.SetUVs(2, u2); m.SetUVs(5, u5);
        var a = new List<int>(); var b = new List<int>();
        for (int y = 0; y < n - 1; y++) for (int x = 0; x < n - 1; x++)
        {
            int i = y * n + x;
            (y < n / 2 ? a : b).AddRange(new[] { i, i + n, i + 1, i + 1, i + n, i + n + 1 });
        }
        m.subMeshCount = 2; m.SetTriangles(a, 0); m.SetTriangles(b, 1);
        var per = new NativeArray<byte>(count, Allocator.Temp); var w = new NativeArray<BoneWeight1>(count * 5, Allocator.Temp);
        for (int i = 0; i < count; i++)
        {
            per[i] = 5;
            float t = (float)(i % 17) / 17f;
            var ws = new[] { .4f + t * .2f, .3f - t * .1f, .15f - t * .05f, .1f - t * .03f, .05f - t * .02f };
            for (int k = 0; k < 5; k++) w[i * 5 + k] = new BoneWeight1 { boneIndex = (k + i) % 6, weight = ws[k] };
        }
        m.SetBoneWeights(per, w); per.Dispose(); w.Dispose();
        Vector3[] D(float s) { var d = new Vector3[count]; for (int i = 0; i < count; i++) d[i] = i % 3 == 0 ? new Vector3(s, s * .5f * (i % 7), -s) : Vector3.zero; return d; }
        m.AddBlendShapeFrame("Two", 40, D(.01f), D(.1f), D(.05f)); m.AddBlendShapeFrame("Two", 100, D(.03f), D(-.2f), D(.02f));
        m.AddBlendShapeFrame("Smile_L", 100, D(-.02f), null, null);
        m.RecalculateBounds();
        return m;
    }

    static void NewAvatar(int n)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Undo.ClearAll();
        MacaronCore.EnsureFolder(Folder);
        avatar = new GameObject("MeshAgentAvatar"); avatar.AddComponent<Animator>(); avatar.AddComponent<VRCAvatarDescriptor>();
        Transform Bone(string name, Transform p, Vector3 pos, float rot) { var b = new GameObject(name).transform; b.SetParent(p, false); b.localPosition = pos; b.localRotation = Quaternion.Euler(rot, rot * .5f, 0); return b; }
        var hips = Bone("Hips", avatar.transform, Vector3.up * .5f, -90);
        var chain = Bone("Ribbon.L", hips, new Vector3(.3f, .3f, 0), 20);
        var tip = Bone("Ribbon.L.001", chain, new Vector3(0, .3f, 0), 10);
        var chainR = Bone("Leg.L", hips, new Vector3(.1f, -.3f, 0), 5);
        var legR = Bone("Leg.R", hips, new Vector3(-.1f, -.3f, 0), 5);
        var spine = Bone("Spine", hips, new Vector3(0, .1f, 0), 3);
        bones = new[] { hips, chain, tip, chainR, legR, spine };
        chain.gameObject.AddComponent<VRCPhysBone>().rootTransform = chain;
        var go = new GameObject("Body"); go.transform.SetParent(avatar.transform, false);
        body = go.AddComponent<SkinnedMeshRenderer>();
        source = Rich(n);
        source.bindposes = bones.Select(b => b.worldToLocalMatrix * go.transform.localToWorldMatrix).ToArray();
        AssetDatabase.CreateAsset(source, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Rich.asset"));
        Material Mat(string s) { var m = new Material(MacaronCore.MainShader) { name = s }; AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + s + ".mat")); return m; }
        body.sharedMesh = source; body.bones = bones; body.rootBone = hips; body.sharedMaterials = new[] { Mat("A"), Mat("B"), Mat("Extra") };
        body.SetBlendShapeWeight(0, 40); body.SetBlendShapeWeight(1, 25);
        body.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.5f);
        AssetDatabase.SaveAssets();
    }

    static bool[] Faces(int from, int to)
    {
        var s = new bool[(int)body.sharedMesh.GetIndexCount(0) / 3];
        for (int i = from; i < to && i < s.Length; i++) s[i] = true;
        return s;
    }

    static string ScenePath() => AssetDatabase.GenerateUniqueAssetPath(Folder + "/Check.unity");

    // ---------- janitor

    static void RealOpUndoneIsTrashed()
    {
        NewAvatar(20);
        string a = Path(Op("DeleteSelected", Faces(0, 10))); Undo.PerformUndo();
        Require(body.sharedMesh == source, "undo restores"); Require(Exists(a), "kept for redo");
        string b = Path(Op("DeleteSelected", Faces(20, 30)));
        Require(!Exists(a) && Exists(b), "undone file stays: " + a);
        object d = Op("DetachSelected", Faces(0, 10), true);
        string made1 = Path(d); string main = AssetDatabase.GetAssetPath(body.sharedMesh);
        string created = AssetDatabase.GetAssetPath(((GameObject)Get(d, "CreatedObject")).GetComponent<SkinnedMeshRenderer>().sharedMesh);
        Undo.PerformUndo();
        Require(AssetDatabase.GetAssetPath(body.sharedMesh) == b, "undo detach");
        Op("DeleteSelected", Faces(5, 9));
        Require(!Exists(main) && !Exists(created), "detach files left: " + Exists(main) + " " + Exists(created));
        Require(Exists(b), "file still needed by undo removed");
    }

    static void SavedOpenScene()
    {
        NewAvatar(20);
        string scene = ScenePath();
        string a = Path(Op("DeleteSelected", Faces(0, 10)));
        Require(EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scene), "save");
        Undo.PerformUndo();
        Op("DeleteSelected", Faces(20, 30));
        bool kept = Exists(a);
        EditorSceneManager.OpenScene(scene);   // "Don't save"
        var again = GameObject.Find("Body").GetComponent<SkinnedMeshRenderer>();
        Info("saved scene after reopen: file kept=" + kept + " mesh=" + (again.sharedMesh == null ? "MISSING" : again.sharedMesh.name));
        Require(kept && again.sharedMesh != null, "saved file of the open scene lost its mesh");
    }

    static void SavedOpenSceneLaterSaved()
    {
        NewAvatar(20);
        string scene = ScenePath();
        string a = Path(Op("DeleteSelected", Faces(0, 10)));
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scene);
        Undo.PerformUndo();
        Op("DeleteSelected", Faces(20, 30));
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scene);
        Op("DeleteSelected", Faces(0, 3));
        Require(!Exists(a), "file nobody needs any more was left behind");
    }

    static void FaceFixSavedOpenScene()
    {
        NewAvatar(20);
        string scene = ScenePath();
        Type j = Find("lilMCR.FaceFix.FaceFixMeshAssetJanitor");
        string folder = "Assets/lilMCR/FaceFix"; MacaronCore.EnsureFolder(folder);
        string Bake()
        {
            Undo.IncrementCurrentGroup(); int g = Undo.GetCurrentGroup();
            string p = AssetDatabase.GenerateUniqueAssetPath(folder + "/AgentCheck.asset");
            var m = Object.Instantiate(source); AssetDatabase.CreateAsset(m, p); made.Add(p);
            j.GetMethod("Register", All).Invoke(null, new object[] { p, g });
            Undo.RecordObject(body, "Bake"); body.sharedMesh = m; Undo.CollapseUndoOperations(g);
            j.GetMethod("AfterOperation", All).Invoke(null, null); Undo.IncrementCurrentGroup();
            return p;
        }
        string a = Bake();
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scene);
        Undo.PerformUndo();
        string b = Bake();
        bool keptWhileSaved = Exists(a);
        string ga = AssetDatabase.AssetPathToGUID(a);
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scene);
        Bake();
        Info("face fix keptWhileSaved=" + keptWhileSaved + " afterwards=" + Exists(a));
        Require(keptWhileSaved, "bake used by the saved scene was removed");
        Require(!Exists(a) || AssetDatabase.AssetPathToGUID(a) != ga, "face fix bake left behind"); Require(Exists(b), "bake in undo history removed");
    }

    static void PreviewCopy(HideFlags flags)
    {
        NewAvatar(20);
        string a = Path(Op("DeleteSelected", Faces(0, 10)));
        var proxy = new GameObject("Proxy") { hideFlags = flags };
        var smr = proxy.AddComponent<SkinnedMeshRenderer>(); smr.sharedMesh = body.sharedMesh;
        try
        {
            Undo.PerformUndo();
            smr.sharedMesh = body.sharedMesh;    // the preview follows on the next frame
            Op("DeleteSelected", Faces(20, 30));
            Op("DeleteSelected", Faces(0, 3));
            Require(!Exists(a), "undone file stays because of a preview copy");
        }
        finally { Object.DestroyImmediate(proxy); }
    }
    static void PreviewCopyNdmf() => PreviewCopy(HideFlags.DontSave);
    static void PreviewCopyEdgeFade() => PreviewCopy(HideFlags.HideAndDontSave);

    static void DuplicatedAvatar()
    {
        NewAvatar(20);
        string a = Path(Op("DeleteSelected", Faces(0, 10)));
        var copy = Object.Instantiate(avatar);   // without undo: still needs the mesh after the undo
        Undo.PerformUndo();
        Op("DeleteSelected", Faces(20, 30)); Op("DeleteSelected", Faces(0, 3));
        Require(Exists(a) && copy.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh != null, "mesh of a duplicate removed");
    }

    static void PrefabKeeps()
    {
        NewAvatar(20);
        string a = Path(Op("DeleteSelected", Faces(0, 10)));
        PrefabUtility.SaveAsPrefabAsset(avatar, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Keep.prefab"));
        Undo.PerformUndo();
        Op("DeleteSelected", Faces(20, 30)); Op("DeleteSelected", Faces(0, 3));
        Require(Exists(a), "mesh of a prefab removed");
    }

    // ---------- data

    sealed class Data
    {
        public Mesh m; public Vector3[] v, n; public Vector4[] t; public Color[] c; public List<Vector4>[] uv = new List<Vector4>[8];
        public Vector3[][] dv, dn, dt; public float[][] w; public string[] boneNames;
        public Data(Mesh mesh, Transform[] bones)
        {
            m = mesh; v = m.vertices; n = m.normals; t = m.tangents; c = m.colors;
            for (int i = 0; i < 8; i++) { uv[i] = new List<Vector4>(); m.GetUVs(i, uv[i]); }
            var f = new List<Vector3[]>(); var fn = new List<Vector3[]>(); var ft = new List<Vector3[]>();
            for (int s = 0; s < m.blendShapeCount; s++) for (int k = 0; k < m.GetBlendShapeFrameCount(s); k++)
            { var a = new Vector3[v.Length]; var b = new Vector3[v.Length]; var d = new Vector3[v.Length]; m.GetBlendShapeFrameVertices(s, k, a, b, d); f.Add(a); fn.Add(b); ft.Add(d); }
            dv = f.ToArray(); dn = fn.ToArray(); dt = ft.ToArray();
            boneNames = bones.Select(b => b.name).ToArray();
            var per = m.GetBonesPerVertex(); var all = m.GetAllBoneWeights(); w = new float[v.Length][]; int at = 0;
            for (int i = 0; i < v.Length; i++)
            {
                w[i] = new float[MeshSafetyChecks.bones.Length];
                for (int k = 0; k < per[i]; k++, at++) w[i][Array.FindIndex(MeshSafetyChecks.bones, b => boneNames[all[at].boneIndex] == b.name)] += all[at].weight;
            }
        }
        public string Shapes => string.Join(",", Enumerable.Range(0, m.blendShapeCount).Select(s => m.GetBlendShapeName(s) + ":" + string.Join("/", Enumerable.Range(0, m.GetBlendShapeFrameCount(s)).Select(k => m.GetBlendShapeFrameWeight(s, k)))));
    }

    static void Compare(Data a, Data b, string label)
    {
        var at = new Dictionary<Vector3, int>(); for (int i = 0; i < a.v.Length; i++) at[a.v[i]] = i;
        Require(a.Shapes == b.Shapes, label + " shapes " + a.Shapes + " -> " + b.Shapes);
        for (int i = 0; i < 8; i++)
        {
            Require((a.uv[i].Count > 0) == (b.uv[i].Count > 0), label + " uv" + i + " lost");
            var ch = (VertexAttribute)((int)VertexAttribute.TexCoord0 + i);
            if (a.uv[i].Count > 0) Require(a.m.GetVertexAttributeDimension(ch) == b.m.GetVertexAttributeDimension(ch), label + " uv" + i + " size " + a.m.GetVertexAttributeDimension(ch) + "->" + b.m.GetVertexAttributeDimension(ch));
        }
        for (int i = 0; i < b.v.Length; i++)
        {
            Require(at.TryGetValue(b.v[i], out int s), label + " unknown position " + b.v[i]);
            Require(a.n[s] == b.n[i] && a.t[s] == b.t[i], label + " normal or tangent");
            Color x = a.c[s], y = b.c[i];
            Require(Mathf.Abs(x.r - y.r) + Mathf.Abs(x.g - y.g) + Mathf.Abs(x.b - y.b) + Mathf.Abs(x.a - y.a) < 1e-5f, label + " color " + x + " -> " + y);
            for (int c = 0; c < 8; c++) if (a.uv[c].Count > 0) Require(a.uv[c][s] == b.uv[c][i], label + " uv" + c + " value");
            for (int f = 0; f < a.dv.Length; f++) Require(a.dv[f][s] == b.dv[f][i] && a.dn[f][s] == b.dn[f][i] && a.dt[f][s] == b.dt[f][i], label + " shape delta " + f);
            for (int k = 0; k < a.w[s].Length; k++) Require(Mathf.Abs(a.w[s][k] - b.w[i][k]) < 1e-4f, label + " weight " + a.w[s][k] + " -> " + b.w[i][k]);
        }
    }

    static void Bounds(SkinnedMeshRenderer r, string label)
    {
        Info(label + " localBounds=" + r.localBounds + " original=" + body.localBounds + " root=" + (r.rootBone ? r.rootBone.name : "none"));
        var bake = new Mesh(); r.BakeMesh(bake, true);
        var b = r.bounds; b.Expand(.02f);
        foreach (var p in bake.vertices) Require(b.Contains(r.transform.TransformPoint(p)), label + " bounds " + b + " miss " + p);
    }

    static void Attributes(int n, int from, int to)
    {
        foreach (string mode in new[] { "Delete", "Detach", "Independent" })
        {
            NewAvatar(n);
            var before = new Data(source, body.bones);
            int tri0 = (int)source.GetIndexCount(0), tri1 = (int)source.GetIndexCount(1);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            object r = mode == "Delete" ? Op("DeleteSelected", Faces(from, to)) : Op(mode == "Detach" ? "DetachSelected" : "DetachIndependent", Faces(from, to), true);
            Info(mode + " " + n * n + " vertices " + watch.ElapsedMilliseconds + " ms");
            var m = body.sharedMesh;
            Require(m.subMeshCount == 2 && m.GetIndexCount(0) == tri0 - (to - from) * 3 && m.GetIndexCount(1) == tri1, mode + " index counts");
            Require(body.sharedMaterials.Length == 3 && body.sharedMaterials.All(x => x != null), mode + " materials");
            Require(m.indexFormat == (m.vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16) || m.vertexCount <= 65535, mode + " index format");
            Require(m.bindposes.Length == body.bones.Length, mode + " bindposes");
            Require(body.GetBlendShapeWeight(0) == 40 && body.GetBlendShapeWeight(1) == 25, mode + " shape weights");
            Compare(before, new Data(m, body.bones), mode + " source");
            Bounds(body, mode + " source");
            var go = Get(r, "CreatedObject") as GameObject;
            if (mode == "Delete") continue;
            var made = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
            Require(made.sharedMesh.GetIndexCount(0) == (to - from) * 3, mode + " created count");
            Require(made.bones.All(b => b != null) && made.sharedMesh.bindposes.Length == made.bones.Length, mode + " created bones");
            Require(made.GetBlendShapeWeight(0) == 40 && made.GetBlendShapeWeight(1) == 25, mode + " created weights");
            Compare(before, new Data(made.sharedMesh, made.bones), mode + " created");
            Bounds(made, mode + " created");
        }
    }
    static void AttributesSmall() => Attributes(24, 30, 150);
    static void AttributesLarge() => Attributes(270, 30, 40000);

    static string Key(Vector3 p) => Mathf.RoundToInt(p.x * 5000) + "," + Mathf.RoundToInt(p.y * 5000) + "," + Mathf.RoundToInt(p.z * 5000);
    static Vector3[] World(SkinnedMeshRenderer r) { var b = new Mesh(); r.BakeMesh(b, true); return b.vertices.Select(p => r.transform.TransformPoint(p)).ToArray(); }

    static void MirrorCheck(bool detach)
    {
        NewAvatar(24);
        var before = new Data(source, body.bones);
        var src = World(body);
        object r = Op("MirrorSelected", Faces(30, 150), detach, true);
        var target = detach ? ((GameObject)Get(r, "CreatedObject")).GetComponentInChildren<SkinnedMeshRenderer>(true) : body;
        Require(target.sharedMesh.bindposes.Length == target.bones.Length && target.bones.All(b => b != null), "bones");
        foreach (float w in new[] { 40f, 100f, 0f })
        {
            for (int s = 0; s < 2; s++) { body.SetBlendShapeWeight(s, w); target.SetBlendShapeWeight(s, w); }
            var holder = Object.Instantiate(body.gameObject, avatar.transform).GetComponent<SkinnedMeshRenderer>(); holder.sharedMesh = source; holder.bones = bones;
            for (int s = 0; s < 2; s++) holder.SetBlendShapeWeight(s, w);
            var ok = World(holder); Object.DestroyImmediate(holder.gameObject);
            int missing = 0, mirrored = 0; Vector3 worst = default;
            foreach (var p in World(target))
            {
                if (p.x > 0) continue;
                mirrored++;
                float best = ok.Min(q => (new Vector3(-q.x, q.y, q.z) - p).sqrMagnitude);
                if (best > 1e-6f) { missing++; worst = p; }
            }
            Info("mirror detach=" + detach + " w=" + w + " mirrored=" + mirrored + " off=" + missing);
            Require(mirrored > 0 && missing == 0, "mirrored vertex off at weight " + w + " " + worst);
        }
        Bounds(target, "mirror detach=" + detach);
    }
    static void MirrorMerged() => MirrorCheck(false);
    static void MirrorDetached() => MirrorCheck(true);

    static void PrefabInstanceReopen()
    {
        foreach (string mode in new[] { "Detach", "Independent", "Mirror", "MirrorDetach", "Delete" })
        {
            NewAvatar(20);
            string prefab = AssetDatabase.GenerateUniqueAssetPath(Folder + "/Instance.prefab");
            PrefabUtility.SaveAsPrefabAssetAndConnect(avatar, prefab, InteractionMode.AutomatedAction);
            Undo.ClearAll();
            string scene = ScenePath();
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scene);
            object r = mode == "Detach" ? Op("DetachSelected", Faces(0, 60), true) : mode == "Independent" ? Op("DetachIndependent", Faces(0, 60), true)
                : mode == "Delete" ? Op("DeleteSelected", Faces(0, 60)) : Op("MirrorSelected", Faces(0, 60), mode == "MirrorDetach", true);
            string Describe() => string.Join("; ", GameObject.Find("MeshAgentAvatar").GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(s =>
                s.name + " " + AssetDatabase.GetAssetPath(s.sharedMesh) + " bones=" + string.Join(",", s.bones.Select(b => b ? b.name : "null")) + " root=" + s.rootBone + " mats=" + s.sharedMaterials.Length + " w=" + s.GetBlendShapeWeight(0)))
                + " pb=" + GameObject.Find("MeshAgentAvatar").GetComponentsInChildren<VRCPhysBone>(true).Length;
            string now = Describe();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scene);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.OpenScene(scene);
            string then = Describe();
            Require(now == then && !then.Contains("null"), mode + "\n  " + now + "\n  " + then);
        }
    }

    static void Tight(string mode)
    {
        NewAvatar(24);
        // A one-sided accessory: bounds as large as the mesh.
        var bake = new Mesh(); body.BakeMesh(bake, true);
        var toRoot = body.rootBone.worldToLocalMatrix * body.transform.localToWorldMatrix;
        var auto = new Bounds(toRoot.MultiplyPoint3x4(bake.vertices[0]), Vector3.zero);
        foreach (var q in bake.vertices) auto.Encapsulate(toRoot.MultiplyPoint3x4(q));
        body.localBounds = auto;
        AssetDatabase.SaveAssets();
        Bounds(body, "tight before " + mode);
        object r = mode == "Flip" ? Op("FlipUpsideDownSelected", Faces(30, 150)) : mode == "Detach" ? Op("DetachSelected", Faces(30, 150), true) : Op("MirrorSelected", Faces(30, 150), mode == "MirrorDetach", true);
        Bounds(body, "tight source " + mode);
        var go = Get(r, "CreatedObject") as GameObject;
        if (go != null) Bounds(go.GetComponentInChildren<SkinnedMeshRenderer>(true), "tight created " + mode);
        var after = body.localBounds;
        Undo.PerformUndo();
        Require(body.localBounds == auto, "undo bounds");
        Undo.PerformRedo();
        Require(body.localBounds == after, "redo bounds");
    }
    static void TightMirror() => Tight("Mirror");
    static void TightMirrorDetach() => Tight("MirrorDetach");
    static void TightFlip() => Tight("Flip");
    static void TightDetach() => Tight("Detach");

    static void AuthoredBounds()
    {
        foreach (string mode in new[] { "Detach", "MirrorDetach" })
        {
            NewAvatar(24);
            object r = mode == "Detach" ? Op("DetachSelected", Faces(30, 150), true) : Op("MirrorSelected", Faces(30, 150), true, true);
            var made = ((GameObject)Get(r, "CreatedObject")).GetComponentInChildren<SkinnedMeshRenderer>(true);
            var a = body.localBounds; var b = made.localBounds;
            Require(b.min.x <= a.min.x && b.min.y <= a.min.y && b.min.z <= a.min.z && b.max.x >= a.max.x && b.max.y >= a.max.y && b.max.z >= a.max.z, mode + " bounds " + b + " smaller than " + a);
        }
    }

    static void PrefabStageKeeps()
    {
        NewAvatar(20);
        string prefab = AssetDatabase.GenerateUniqueAssetPath(Folder + "/Stage.prefab");
        PrefabUtility.SaveAsPrefabAsset(avatar, prefab);
        var stage = PrefabStageUtility.OpenPrefab(prefab);
        Require(stage != null, "no prefab stage in batch mode");
        var inner = stage.prefabContentsRoot.GetComponentInChildren<SkinnedMeshRenderer>();
        Info("prefab stage hideFlags=" + inner.gameObject.hideFlags);
        Require((inner.gameObject.hideFlags & HideFlags.DontSaveInEditor) == 0, "stage content looks like a preview");
        StageUtility.GoToMainStage();
    }

    // An expression clip that only resets the edited key has to keep the edit, wherever Modular Avatar takes it from.
    static void ResetClip(bool active)
    {
        NewAvatar(20);
        var clip = new AnimationClip { name = "Reset" };
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.Smile_L"), AnimationCurve.Constant(0, 1, 0));
        AssetDatabase.CreateAsset(clip, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Reset.anim"));
        var ac = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(AssetDatabase.GenerateUniqueAssetPath(Folder + "/Outfit.controller"));
        ac.AddMotion(clip);
        var outfit = new GameObject("Outfit"); outfit.transform.SetParent(avatar.transform, false);
        var merge = outfit.AddComponent(Find("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator"));
        void Set(string f, object v) => merge.GetType().GetField(f, All).SetValue(merge, v);
        Set("animator", ac); Set("pathMode", Enum.Parse(Find("nadena.dev.modular_avatar.core.MergeAnimatorPathMode"), "Absolute"));
        outfit.SetActive(active);
        Find("lilMCR.FaceFix.FaceFixAnimPatch").GetMethod("Apply", All).Invoke(null, new object[] { avatar, body, new Dictionary<string, float> { { "Smile_L", 25f } }, null, null, null, null });
        var result = ((RuntimeAnimatorController)Get(merge, "animator")).animationClips[0];
        float value = AnimationUtility.GetEditorCurve(result, AnimationUtility.GetCurveBindings(result)[0]).Evaluate(0);
        Info("reset clip active=" + active + " plays " + value + " (edit is 25)");
        Require(value == 25f, "the clip still resets the edit to " + value);
    }
    static void ResetClipActive() => ResetClip(true);
    static void ResetClipInactive() => ResetClip(false);

    //------------------------------------------------------------------------------------------
    // These also run in an open project: small rigs in the open scene, taken away again with their undo steps.

    static Transform Bone(string name, Transform parent, Vector3 position, float turn = 0)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false); t.localPosition = position; t.localRotation = Quaternion.Euler(turn, turn * .5f, 0);
        return t;
    }

    static Transform OpenAvatar()
    {
        avatar = new GameObject("lilMCRMeshSafetyCheck"); avatar.AddComponent<Animator>();
        var descriptor = avatar.AddComponent<VRCAvatarDescriptor>();
        descriptor.customizeAnimationLayers = true;
        descriptor.baseAnimationLayers = new[] { new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.FX, isDefault = true } };
        descriptor.specialAnimationLayers = new VRCAvatarDescriptor.CustomAnimLayer[0];
        var hips = Bone("Hips", Bone("Armature", avatar.transform, Vector3.zero), Vector3.up * .5f);
        hips.localRotation = Quaternion.Euler(-90, 0, 0);
        return hips;
    }

    // One small quad (two triangles) at every bone, bound in the current pose.
    static void Cloth(Transform parent, params Transform[] on)
    {
        bones = on;
        body = new GameObject("Cloth").AddComponent<SkinnedMeshRenderer>();
        body.transform.SetParent(parent, false);
        var v = new List<Vector3>(); var t = new List<int>(); var w = new List<BoneWeight>();
        for (int i = 0; i < on.Length; i++)
        {
            Vector3 c = body.transform.InverseTransformPoint(on[i].position);
            t.AddRange(new[] { v.Count, v.Count + 1, v.Count + 2, v.Count, v.Count + 2, v.Count + 3 });
            v.AddRange(new[] { c, c + new Vector3(.05f, 0, .01f), c + new Vector3(.05f, .04f, 0), c + new Vector3(0, .04f, .02f) });
            for (int k = 0; k < 4; k++) w.Add(new BoneWeight { boneIndex0 = i, weight0 = 1 });
        }
        source = new Mesh { name = "Cloth", hideFlags = HideFlags.HideAndDontSave, vertices = v.ToArray(), triangles = t.ToArray(), boneWeights = w.ToArray(),
            bindposes = on.Select(b => b.worldToLocalMatrix * body.transform.localToWorldMatrix).ToArray() };
        source.RecalculateNormals(); source.RecalculateBounds();
        body.sharedMesh = source; body.bones = on; body.rootBone = on[0]; body.localBounds = new Bounds(Vector3.zero, Vector3.one * 2);
        body.sharedMaterials = new Material[1];
    }

    static bool[] FacesOf(params int[] quads) => Enumerable.Range(0, (int)body.sharedMesh.GetIndexCount(0) / 3).Select(i => quads.Contains(i / 2)).ToArray();
    static SkinnedMeshRenderer Created(object result) => ((GameObject)Get(result, "CreatedObject")).GetComponentInChildren<SkinnedMeshRenderer>(true);

    // Unity does not draw a submesh without a material slot: no slot may appear for it.
    static void HiddenSubmeshStaysHidden()
    {
        var hips = OpenAvatar();
        Cloth(avatar.transform, hips, Bone("Tip", hips, Vector3.up * .2f), Bone("Other", hips, Vector3.right * .2f));
        source.subMeshCount = 2;
        source.SetTriangles(new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 }, 0); source.SetTriangles(new[] { 8, 9, 10, 8, 10, 11 }, 1);
        Op("DeleteSelected", FacesOf(0));
        Require(body.sharedMesh.subMeshCount == 2 && body.sharedMaterials.Length == 1, "slots after the edit: " + body.sharedMaterials.Length);
    }

    static void DeletedRenderer()
    {
        Cloth(OpenAvatar(), avatar.transform);
        var faces = FacesOf(0);
        Object.DestroyImmediate(body.gameObject);
        object r = Find(Ops).GetMethod("DeleteSelected", All).Invoke(null, new object[] { body, 0, faces });
        Require(!(bool)Get(r, "Ok") && !string.IsNullOrEmpty((string)Get(r, "Message")), "no message for a deleted renderer");
    }

    // One loose vertex without weights must not cost the whole mesh its weights.
    static void VertexWithoutWeights()
    {
        foreach (int most in new[] { 1, 5 })
        {
            if (avatar != null) Object.DestroyImmediate(avatar);
            var hips = OpenAvatar();
            Cloth(avatar.transform, new[] { hips }.Concat(Enumerable.Range(0, 5).Select(i => Bone("B" + i, hips, Vector3.up * .1f * i))).ToArray());
            if (most == 1) { var w = source.boneWeights; w[1] = default; source.boneWeights = w; }
            var counts = Enumerable.Repeat((byte)1, source.vertexCount).ToArray();
            var all = Enumerable.Range(0, source.vertexCount).Select(i => new BoneWeight1 { boneIndex = i / 4, weight = 1 }).ToList();
            if (most == 5)
            {
                counts[0] = 5; counts[1] = 0;
                all.RemoveRange(0, 2); all.InsertRange(0, Enumerable.Range(0, 5).Select(i => new BoneWeight1 { boneIndex = i, weight = .2f }));
                MacaronMeshWeights.Write(source, counts, all.ToArray());
            }
            var before = source.GetBonesPerVertex().ToArray();
            Require(before.Length == source.vertexCount, "weights refused, up to " + most + " bones");
            Require(before[0] == most && (most == 5 || source.boneWeights[1].weight0 == 0), "test mesh, up to " + most + " bones");
            Op("DeleteSelected", FacesOf(5));
            Mesh m = body.sharedMesh;
            Require(m.vertexCount == source.vertexCount - 4 && m.GetBonesPerVertex().Length == m.vertexCount, "the edited mesh lost its weights, up to " + most + " bones");
            for (int i = 0; i < m.vertexCount; i++)
            {
                BoneWeight a = source.boneWeights[i], b = m.boneWeights[i];
                Require(a.boneIndex0 == b.boneIndex0 && Mathf.Abs(a.weight0 - b.weight0) < 1e-4f, "weights of vertex " + i + ", up to " + most + " bones");
            }
        }
    }

    // The mirrored part sits where the source part is seen mirrored, also away from the bind pose.
    static void MirrorPosed()
    {
        foreach (string pose in new[] { "bind", "bone turned", "armature scaled", "opposite bone turned too", "opposite bone at rest" })
        {
            if (avatar != null) Object.DestroyImmediate(avatar);
            var hips = OpenAvatar();
            avatar.transform.SetPositionAndRotation(new Vector3(.4f, .1f, -.3f), Quaternion.Euler(0, 25, 0));
            bool leg = pose.StartsWith("opposite");
            var left = Bone(leg ? "Leg.L" : "Ribbon.L", hips, new Vector3(.2f, .1f, .1f), leg ? 0 : 20);
            var right = leg ? Bone("Leg.R", hips, new Vector3(-.2f, .1f, .1f)) : null;
            Cloth(avatar.transform, hips, left);
            Vector3[] rest = World(body);
            if (pose == "armature scaled") hips.parent.localScale = Vector3.one * 1.25f;
            else if (pose != "bind") left.localRotation *= Quaternion.Euler(0, 0, 30);
            if (pose == "opposite bone turned too") right.localRotation = Quaternion.Euler(0, 0, -30);
            // The opposite bone at rest shows the part at rest, as it will be once the pose is taken back.
            Vector3[] seen = pose == "opposite bone at rest" ? rest : World(body);
            var target = Created(Op("MirrorSelected", FacesOf(1), true, true));
            if (leg) Require(target.bones.Contains(right), "the opposite bone is not used");
            Vector3[] made = World(target);
            for (int k = 0; k < 4; k++)
            {
                Vector3 p = avatar.transform.InverseTransformPoint(seen[4 + k]);
                Vector3 goal = avatar.transform.TransformPoint(new Vector3(-p.x, p.y, p.z));
                Require(made.Min(q => Vector3.Distance(q, goal)) < 1e-4f, pose + ": corner " + k + " off by " + made.Min(q => Vector3.Distance(q, goal)));
            }
        }
    }

    static void Chain(Transform parent, out Transform start, out VRCPhysBone pb)
    {
        start = Bone("Ribbon.L", parent, new Vector3(.2f, .1f, 0), 10);
        Bone("SideEnd", Bone("Side", start, new Vector3(.05f, .1f, 0)), Vector3.up * .1f);
        Bone("TipEnd", Bone("Tip", start, new Vector3(0, .1f, 0)), Vector3.up * .1f);
        pb = start.gameObject.AddComponent<VRCPhysBone>();
        pb.ignoreTransforms = new List<Transform> { Bone("Pin", start, Vector3.right * .02f) };
        pb.pull = .2f;
    }

    // A PhysBone swings a bone only towards a child, and by the number and order of its children.
    static void RequireChain(Transform start, string what)
    {
        Require(start.childCount == 2, what + ": " + start.childCount + " children at the start of the chain");
        Require(start.GetChild(0).name.StartsWith("Side") && start.GetChild(1).name.StartsWith("Tip"), what + ": order of the children");
        Require(start.GetChild(0).childCount == 0 && start.GetChild(1).childCount == 1, what + ": the last weighted bone has no end");
    }

    static void MirroredChainMoves()
    {
        var hips = OpenAvatar();
        Chain(hips, out Transform start, out _);
        Cloth(avatar.transform, hips, start, start.Find("Tip"));
        Op("MirrorSelected", FacesOf(1, 2), true, true);
        var copy = hips.Find("Ribbon.R");
        Require(copy != null && copy.GetComponent<VRCPhysBone>() != null, "no mirrored PhysBone");
        RequireChain(copy, "mirror");
        Vector3 a = avatar.transform.InverseTransformPoint(start.Find("Tip/TipEnd").position), b = avatar.transform.InverseTransformPoint(copy.GetChild(1).GetChild(0).position);
        Require(Vector3.Distance(new Vector3(-a.x, a.y, a.z), b) < 1e-4f, "the end is not mirrored");
    }

    static ModularAvatarMergeArmature Merge(Transform from, Transform to)
    {
        var merge = from.gameObject.AddComponent<ModularAvatarMergeArmature>();
        merge.mergeTarget = new AvatarObjectReference(); merge.mergeTarget.Set(to.gameObject);
        return merge;
    }

    static void DetachedOutfitFollows()
    {
        foreach (bool meshFirst in new[] { false, true })
        {
            if (avatar != null) Object.DestroyImmediate(avatar);
            var hips = OpenAvatar();
            var outfit = Bone("Outfit", avatar.transform, Vector3.zero);
            var armature = Bone("Armature", outfit, Vector3.zero);
            var outfitHips = Bone("Hips", armature, hips.localPosition);
            outfitHips.localRotation = hips.localRotation;
            Merge(armature, hips.parent);
            Chain(outfitHips, out Transform start, out _);
            Cloth(outfit, outfitHips, start, start.Find("Tip"));
            if (meshFirst) body.transform.SetAsFirstSibling();
            string label = meshFirst ? "mesh first" : "armature first";
            var made = Created(Op("DetachIndependent", FacesOf(0, 1, 2), false));
            Require(made.bones.Length == 3, label + ": bones");
            RequireChain(made.bones[1], label);
            Require(made.transform.parent.GetComponentsInChildren<ModularAvatarMergeArmature>(true).Any(m => m.mergeTarget.Get(m) == armature.gameObject), label + ": the copy of the outfit armature is not merged");
            made.bones[1].GetComponent<VRCPhysBone>().pull = .9f;

            nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(avatar);
            Require(made != null && made.bones.Length == 3 && made.bones.All(b => b != null && b.IsChildOf(hips)), label + ": the detached part does not follow the avatar");
            var pulls = avatar.GetComponentsInChildren<VRCPhysBone>(true).Select(p => p.pull).OrderBy(p => p).ToArray();
            Require(pulls.SequenceEqual(new[] { .2f, .9f }), label + ": PhysBones after the build " + string.Join(" ", pulls));
        }
    }

    // Something else moves the original chain: the copy keeps the name, so that Modular Avatar joins the two.
    static void AnimatedChainStaysJoined()
    {
        var hips = OpenAvatar();
        Chain(hips, out Transform start, out VRCPhysBone pb);
        pb.isAnimated = true;
        Cloth(avatar.transform, hips, start, start.Find("Tip"));
        Require(Created(Op("DetachIndependent", FacesOf(1, 2), false)).bones[0].name == start.name, "an animated chain was taken apart");
    }

    static void BoundsWithoutRootBone()
    {
        var hips = OpenAvatar();
        Cloth(avatar.transform, hips, Bone("Tip", hips, Vector3.up * .2f, 40));
        body.rootBone = null; body.localBounds = new Bounds(new Vector3(0, .8f, 0), new Vector3(.4f, 1.2f, .3f));
        Bounds a = body.bounds, b = Created(Op("DetachIndependent", FacesOf(1), false)).bounds;
        Require(Vector3.Distance(a.center, b.center) < 1e-3f && Vector3.Distance(a.size, b.size) < 1e-3f, "bounds " + a + " -> " + b);
    }

    // Two 5 cm cards 2 mm apart are two parts, whatever unit the mesh is stored in.
    static void SmallUnits()
    {
        foreach (float unit in new[] { 1f, .01f })
        {
            Vector3 P(float x, float y) => new Vector3(x, y, 1.5f) * unit;
            var v = new[] { P(0, 0), P(.05f, 0), P(0, .05f), P(.05f, .05f), P(.052f, 0), P(.102f, 0), P(.052f, .05f), P(.102f, .05f) };
            var uv = new Vector2[8];
            var tris = new[] { 0, 1, 2, 1, 3, 2, 4, 5, 6, 5, 7, 6 };
            var islands = (int[])Find("liltoon_MCR.MeshEditor.MeshEditorWindow").GetMethod("BuildIslands", All).Invoke(null, new object[] { v, uv, tris, false });
            Require(islands[0] == islands[1] && islands[2] == islands[3] && islands[0] != islands[2], "parts at unit " + unit + ": " + string.Join(" ", islands));
            // Restore finds vertices by position: neighbours 0.4 mm apart stay apart.
            for (int i = 4; i < 8; i++) v[i] = v[i - 4] + new Vector3(.0004f * unit, 0, 0);
            var a = new Mesh { vertices = v, triangles = tris }; var b = Object.Instantiate(a);
            try
            {
                var e = new MacaronMeshEditEvent { Operation = MacaronMeshEditOperation.Restore, PreviousMesh = a, NewMesh = b, SourceMeshChanged = true };
                for (int i = 0; i < 8; i++) Require(e.RemapVertexCandidates(i).SequenceEqual(new[] { i }), "vertex " + i + " at unit " + unit);
            }
            finally { Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
        }
    }

    // An edit starts from the mesh of the edit before it: its file name must not grow until the path is too long for Windows.
    static void ManyEditsKeepAShortName()
    {
        var hips = OpenAvatar();
        Cloth(avatar.transform, Enumerable.Range(0, 7).Select(i => i == 0 ? hips : Bone("B" + i, hips, Vector3.up * .1f * i)).ToArray());
        for (int i = 0; i < 5; i++)
        {
            Op(i == 2 ? "FlipUpsideDownSelected" : "DeleteSelected", FacesOf(0));
            string file = AssetDatabase.GetAssetPath(body.sharedMesh).Split('/').Last();
            Require(file.StartsWith("Cloth_") && file.Length <= "Cloth_Deleted 10.asset".Length, "file after " + (i + 1) + " edits: '" + file + "'");
        }
    }

    // The PhysBone sits on a centre bone, or both sides have one already: the mirrored chain needs its end all the same.
    static void MirroredChainBelowOtherPhysBone()
    {
        foreach (string where in new[] { "centre", "both sides", "ignored" })
        {
            if (avatar != null) Object.DestroyImmediate(avatar);
            var hips = OpenAvatar();
            bool sides = where == "both sides";
            var start = Bone(sides ? "Leg.L" : "Skirt", hips, new Vector3(sides ? .1f : 0f, 0, -.1f));
            var goal = sides ? Bone("Leg.R", hips, new Vector3(-.1f, 0, -.1f)) : start;
            var ribbon = Bone("Ribbon.L", start, new Vector3(.1f, .1f, 0));
            Bone("Tip", ribbon, Vector3.up * .1f);
            var pb = start.gameObject.AddComponent<VRCPhysBone>();
            if (sides) goal.gameObject.AddComponent<VRCPhysBone>();
            if (where == "ignored") pb.ignoreTransforms = new List<Transform> { ribbon };
            Cloth(avatar.transform, hips, ribbon);
            Op("MirrorSelected", FacesOf(1), true, true);
            var copy = goal.Find("Ribbon.R");
            Require(copy != null, where + ": no mirrored chain");
            Require(copy.childCount == (where == "ignored" ? 0 : 1), where + ": " + copy.childCount + " children at the last weighted bone");
            Require(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length == (sides ? 2 : 1), where + ": number of PhysBones");
        }
    }

    // Lashes and lips have triangles far below a millimetre. A flat or empty triangle is never hit.
    static void PickSmallTriangles()
    {
        var hit = Find("liltoon_MCR.MeshEditor.MeshEditorSceneBridge").GetMethod("RayTriangleIntersect", All);
        bool Hit(Vector3 a, Vector3 b, Vector3 c, Vector3 direction)
        {
            Vector3 middle = (a + b + c) / 3f;
            return (bool)hit.Invoke(null, new object[] { new Ray(middle - direction.normalized, direction), a, b, c, 0f, false });
        }
        foreach (float edge in new[] { .05f, .001f, .0002f })
        {
            Vector3 b = Vector3.right * edge, c = Vector3.up * edge;
            Require(Hit(Vector3.zero, b, c, Vector3.forward), "a triangle of " + edge + " m is not hit");
            Require(!Hit(Vector3.zero, b, c, Vector3.right), "a triangle of " + edge + " m is hit from its edge");
        }
        Require(!Hit(Vector3.zero, Vector3.zero, Vector3.up, Vector3.forward), "an empty triangle is hit");
    }

    static SkinnedMeshRenderer BlinkingFace()
    {
        const int n = 12;
        var verts = Enumerable.Range(0, n * n).Select(i => new Vector3(i % n, i / n, 0f) * .004f).ToArray();
        var tris = new List<int>();
        for (int y = 0; y < n - 1; y++) for (int x = 0; x < n - 1; x++) { int i = y * n + x; tris.AddRange(new[] { i, i + 1, i + n, i + 1, i + n + 1, i + n }); }
        var mesh = new Mesh { name = "Cloth", hideFlags = HideFlags.HideAndDontSave, vertices = verts, triangles = tris.ToArray() };
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        mesh.AddBlendShapeFrame("blink", 100f, verts.Select(v => Vector3.down * .01f).ToArray(), null, null);
        mesh.AddBlendShapeFrame("eye_big", 100f, verts.Select(v => Vector3.up * .01f).ToArray(), null, null);
        var face = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
        face.transform.SetParent(avatar.transform, false);
        face.sharedMesh = mesh; face.sharedMaterials = new Material[1];
        face.SetBlendShapeWeight(1, 30f);
        return face;
    }

    // Face Fix or Eye AO Guard copied from one avatar to another still points at the first one's face, which the build must not touch.
    static void FaceOfAnotherAvatar()
    {
        foreach (bool lid in new[] { false, true }) foreach (bool own in new[] { true, false })
        {
            if (avatar != null) Object.DestroyImmediate(avatar);
            string what = lid ? "Eye AO Guard" : "Face Fix";
            OpenAvatar();
            var first = BlinkingFace();
            GameObject other = avatar;
            try
            {
                OpenAvatar();
                var second = BlinkingFace();
                Mesh a = first.sharedMesh, b = second.sharedMesh;
                var tool = new GameObject("Tool"); tool.transform.SetParent(avatar.transform, false);
                if (lid)
                {
                    var c = tool.AddComponent<lilMCR.EyeAOCap.MacaronEyeAOCap>();
                    c.sourceRenderer = own ? second : first; c.blinkShapeName = "blink"; c.menuToggle = false;
                    c.rimMode = lilMCR.EyeAOCap.MacaronEyeAOCap.RimMode.BlinkRegion; c.outputMode = lilMCR.EyeAOCap.MacaronEyeAOCap.OutputMode.Submesh;
                }
                else
                {
                    var c = tool.AddComponent<lilMCR.FaceFix.MacaronFaceFix>();
                    c.faceRenderer = own ? second : first; c.forcedModifiers.Add("eye_big");
                    c.applyMode = lilMCR.FaceFix.MacaronFaceFix.ApplyMode.BakeBase;
                }
                nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(avatar);
                Require(second.sharedMesh != b == own, what + (own ? " does nothing on its own avatar" : " changed a face it does not point at"));
                Require(first.sharedMesh == a && first.sharedMaterials.Length == 1 && first.sharedMaterials[0] == null && first.GetBlendShapeWeight(1) == 30f && first.transform.childCount == 0,
                    what + " changed the face of another avatar");
            }
            finally { Object.DestroyImmediate(other); }
        }
    }

    static readonly Action[] OpenProjectChecks = { HiddenSubmeshStaysHidden, DeletedRenderer, VertexWithoutWeights, MirrorPosed, MirroredChainMoves,
        DetachedOutfitFollows, AnimatedChainStaysJoined, BoundsWithoutRootBone, SmallUnits,
        ManyEditsKeepAShortName, MirroredChainBelowOtherPhysBone, PickSmallTriangles, FaceOfAnotherAvatar };

    static void InOpenProject(Action check)
    {
        const string output = "Assets/lilMCR/MeshEditor/lilMCRMeshSafetyCheck";
        bool hadParent = AssetDatabase.IsValidFolder("Assets/lilMCR"), hadFolder = AssetDatabase.IsValidFolder("Assets/lilMCR/MeshEditor");
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        avatar = null; body = null; source = null;
        try { check(); }
        finally
        {
            Undo.RevertAllDownToGroup(group);
            if (avatar != null) Object.DestroyImmediate(avatar);
            nadena.dev.ndmf.AvatarProcessor.CleanTemporaryAssets();
            foreach (Mesh m in Resources.FindObjectsOfTypeAll<Mesh>()) if (m.name == "Cloth" && m.hideFlags == HideFlags.HideAndDontSave) Object.DestroyImmediate(m);
            AssetDatabase.DeleteAsset(output);
            if (!hadFolder) AssetDatabase.DeleteAsset("Assets/lilMCR/MeshEditor");
            if (!hadParent) AssetDatabase.DeleteAsset("Assets/lilMCR");
        }
    }

    public static string RunAll()
    {
        var report = new System.Text.StringBuilder();
        int failed = 0;
        foreach (Action check in OpenProjectChecks)
        {
            try { InOpenProject(check); report.AppendLine("MESHQA PASS " + check.Method.Name); }
            catch (Exception e) { failed++; report.AppendLine("MESHQA FAIL " + check.Method.Name + " " + e.GetBaseException()); }
        }
        return report + "MESHQA RESULT failed=" + failed;
    }

    public static void Run()
    {
        if (!Application.isBatchMode) return;
        int failed = 0, passed = 0;
        foreach (var t in new Action[] { RealOpUndoneIsTrashed, SavedOpenScene, SavedOpenSceneLaterSaved, FaceFixSavedOpenScene, PreviewCopyNdmf, PreviewCopyEdgeFade,
            DuplicatedAvatar, PrefabKeeps, AttributesSmall, AttributesLarge, MirrorMerged, MirrorDetached, PrefabInstanceReopen, TightMirror, TightMirrorDetach, TightFlip, TightDetach, AuthoredBounds, PrefabStageKeeps, ResetClipActive, ResetClipInactive })
        {
            try { t(); Debug.Log("MESHQA PASS " + t.Method.Name); passed++; }
            catch (Exception e) { var b = e.GetBaseException(); Debug.LogError("MESHQA FAIL " + t.Method.Name + " " + b.Message.Replace("\n", " | ")); Debug.LogError(b.ToString()); failed++; }
        }
        string open = RunAll();
        Debug.Log(open);
        int openFailed = OpenProjectChecks.Count(c => open.Contains("FAIL " + c.Method.Name + " "));
        failed += openFailed; passed += OpenProjectChecks.Length - openFailed;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        foreach (string p in made) AssetDatabase.DeleteAsset(p);
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log("MESHQA RESULT passed=" + passed + " failed=" + failed);
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
