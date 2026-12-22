// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod MeshSafetyChecks.Run -logFile <log>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using liltoon_MCR;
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
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        foreach (string p in made) AssetDatabase.DeleteAsset(p);
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log("MESHQA RESULT passed=" + passed + " failed=" + failed);
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
