using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.MeshEditor
{
    /// <summary>
    /// Interactive UV + 3D Scene View Mesh Editor matching Mask Generator's layout:
    /// Delete, Detach, Flip Normals, and Mirror L↔R with bone, BlendShape, and VRCPhysBone preservation.
    /// </summary>
    public sealed class MeshEditorWindow : EditorWindow
    {
        [MenuItem(MacaronCore.MenuRoot + "Mesh Editor メッシュ編集", false, 49)]
        public static void Open()
        {
            var window = GetWindow<MeshEditorWindow>();
            window.minSize = new Vector2(620f, 700f);
            if (window.source == null && Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject))
            {
                window.source = Selection.activeGameObject.GetComponent<Renderer>();
                window.slot = 0;
                window.Load();
            }
            window.Show();
            window.Focus();
        }

        [SerializeField] private Renderer source;
        [SerializeField] private int slot;
        [SerializeField] private int mode = 1; // 0: Triangles, 1: UV Islands, 2: 3D Shells

        private Mesh mesh;
        private Mesh originalMesh;
        private string originalMeshPath;
        private Material material;
        private readonly List<Material> materialScratch = new List<Material>();
        private Texture background;
        private Vector2[] uv;
        private int[] indices;
        private int[] uvIslands;
        private int[] shellIslands;
        private bool[] selected;
        private readonly LinkedList<bool[]> history = new LinkedList<bool[]>();

        private Vector2 pan;
        private float zoom = 1f;
        private bool painting, panning, erase, scenePainting, sceneErase;
        private Vector3[] lines, screenUV;
        private Rect cachedImage;
        private bool screenDirty = true;
        private int selectedCount;
        private int weightedBoneCount, linkedPhysBoneCount;
        private bool rigInfoDirty = true;

        private const int GridSize = 64;
        private List<int>[] cells;
        private readonly List<int> broadTriangles = new List<int>();
        private readonly HashSet<int> hitIslands = new HashSet<int>();
        private readonly Dictionary<int, List<int>> uvIslandMembers = new Dictionary<int, List<int>>();
        private readonly Dictionary<int, List<int>> shellIslandMembers = new Dictionary<int, List<int>>();
        private readonly HashSet<int> hoveredGroup = new HashSet<int>();
        private int hoveredSeedTri = -1;

        private int[] visitStamp;
        private int stamp;
        private Vector2 lastPaint;
        private bool hasLastPaint;

        private bool showWire = true;
        private float brushSize = 12f;
        private const float MinBrush = 1f, MaxBrush = 150f;

        private bool scenePickActive;
        private bool highlightInScene = true;
        private bool removeOnDetach = true;
        private bool flipKeepFront;
        private bool mirrorDetachNew = true;
        private bool mirrorAutoCloneRig = true;

        private string error;
        private string statusMessage;

        private static Material overlayMat;
        private readonly Vector2[] clipPolyA = new Vector2[12];
        private readonly Vector2[] clipPolyB = new Vector2[12];
        private MeshEditorSceneBridge sceneBridge;

        private void OnEnable()
        {
            if (sceneBridge == null) sceneBridge = new MeshEditorSceneBridge();
            titleContent = new GUIContent("lilMCR · " + MT.T("網格編輯器"));
            wantsMouseMove = true;
            SceneView.beforeSceneGui -= OnBeforeSceneGUI;
            SceneView.beforeSceneGui += OnBeforeSceneGUI;
            SceneView.duringSceneGui -= OnDuringSceneGUI;
            SceneView.duringSceneGui += OnDuringSceneGUI;
            AssemblyReloadEvents.beforeAssemblyReload -= CleanupResources;
            AssemblyReloadEvents.beforeAssemblyReload += CleanupResources;
            UndoHook(true);
            Load();
        }

        private void OnDisable()
        {
            scenePickActive = false;
            AssemblyReloadEvents.beforeAssemblyReload -= CleanupResources;
            SceneView.beforeSceneGui -= OnBeforeSceneGUI;
            SceneView.duringSceneGui -= OnDuringSceneGUI;
            UndoHook(false);
            CleanupResources();
            SceneView.RepaintAll();
        }

        private void CleanupResources()
        {
            if (sceneBridge != null)
            {
                sceneBridge.Dispose();
                sceneBridge = null;
            }
            if (overlayMat != null)
            {
                DestroyImmediate(overlayMat);
                overlayMat = null;
            }
        }

        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        void UndoEvent(in UndoRedoInfo info) { OnUndoRedo(); }
#else
        void UndoHook(bool on) { Undo.undoRedoPerformed -= OnUndoRedo; if (on) Undo.undoRedoPerformed += OnUndoRedo; }
#endif

        private void OnUndoRedo()
        {
            if (source != null)
            {
                Load();
                Repaint();
                SceneView.RepaintAll();
            }
        }

        private void OnGUI()
        {
            titleContent.text = "lilMCR · " + MT.T("網格編輯器");
            MacaronGUI.Banner("lilMCR · " + MT.T("網格編輯器"),
                MT.T("選取 UV 或 Scene 網格三角面以刪除、獨立拆分、翻轉法線或左右鏡像，完整保留骨骼權重、形態鍵與 PhysBone。"));
            ML.LanguagePopup();

            // Source selector card (matches Mask Generator template)
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                source = (Renderer)EditorGUILayout.ObjectField(MT.T("模型 Renderer"), source, typeof(Renderer), true);
                if (EditorGUI.EndChangeCheck())
                {
                    slot = 0;
                    Load();
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(MT.T("使用目前選取物件")))
                    {
                        source = Selection.activeGameObject == null ? null : Selection.activeGameObject.GetComponent<Renderer>();
                        slot = 0;
                        Load();
                    }
                    if (GUILayout.Button(MT.T("重新讀取網格"))) Load();
                    if (GUILayout.Button(MT.T("重設視野")))
                    {
                        zoom = 1f;
                        pan = Vector2.zero;
                        screenDirty = true;
                    }
                }
                if (source != null)
                {
                    source.GetSharedMaterials(materialScratch);
                    var labels = new string[materialScratch.Count];
                    for (int i = 0; i < materialScratch.Count; i++)
                        labels[i] = i + ": " + (materialScratch[i] == null ? MT.T("無材質") : materialScratch[i].name);
                    materialScratch.Clear();
                    EditorGUI.BeginChangeCheck();
                    slot = EditorGUILayout.Popup(MT.T("材質槽 / Submesh"), slot, labels);
                    if (EditorGUI.EndChangeCheck()) Load();

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUIContent origInfo = originalMesh != null
                            ? new GUIContent(MT.F("原版網格：{0}", originalMesh.name), originalMeshPath)
                            : new GUIContent(MT.T("目前為原版網格（或尚無編輯紀錄）"), originalMeshPath ?? "");
                        EditorGUILayout.LabelField(origInfo, EditorStyles.miniLabel);

                        using (new EditorGUI.DisabledScope(EditorApplication.isPlaying || originalMesh == null))
                        {
                            Color prevBg = GUI.backgroundColor;
                            if (!EditorApplication.isPlaying && originalMesh != null) GUI.backgroundColor = new Color(0.65f, 0.92f, 0.72f, 1f);
                            if (GUILayout.Button(
                                    new GUIContent(MT.T("換回原版網格"), MT.T("將目前物件的 Mesh 一鍵切回編輯前的原版網格資產（支援 Ctrl+Z 復原，不刪除已產生的資產）。")),
                                    GUILayout.Width(138f), GUILayout.Height(20f)))
                            {
                                RunOp(MeshEditorOps.RestoreOriginalMesh(source));
                            }
                            GUI.backgroundColor = prevBg;
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(error))
            {
                EditorGUILayout.HelpBox(error, MessageType.Info);
            }

            // Selection toolbar (matches Mask Generator + 3D Shell mode)
            using (new EditorGUILayout.HorizontalScope())
            {
                int nextMode = GUILayout.Toolbar(mode, new[] { MT.T("三角面"), MT.T("UV 島"), MT.T("3D 連通塊") });
                if (nextMode != mode)
                {
                    mode = nextMode;
                    RefreshHoveredGroup(hoveredSeedTri);
                }
                showWire = GUILayout.Toggle(showWire, MT.T("網格"), GUILayout.Width(80f));
                using (new EditorGUI.DisabledScope(selected == null))
                {
                    if (GUILayout.Button(MT.T("全選"), GUILayout.Width(58f))) ChangeAll(0);
                    if (GUILayout.Button(MT.T("清除"), GUILayout.Width(52f))) ChangeAll(1);
                    if (GUILayout.Button(MT.T("反選"), GUILayout.Width(52f))) ChangeAll(2);
                }
                using (new EditorGUI.DisabledScope(history.Count == 0))
                {
                    if (GUILayout.Button(MT.T("復原"), GUILayout.Width(52f))) UndoSelectionStep();
                }
            }

            // Bidirectional Scene <-> UV interaction toolbar
            using (new EditorGUILayout.HorizontalScope())
            {
                Color prevBg = GUI.backgroundColor;
                if (scenePickActive) GUI.backgroundColor = new Color(0.45f, 0.90f, 1.0f, 1f);
                bool nextPick = GUILayout.Toggle(
                    scenePickActive,
                    new GUIContent(MT.T("點擊 Scene 選取網格"), MT.T("按下後可直接在 Scene 視窗左鍵點擊或拖曳選取 3D 網格並同步高亮 UV 圖（Shift 取消，Alt 旋轉視角）。")),
                    GUI.skin.button,
                    GUILayout.Height(24f));
                GUI.backgroundColor = prevBg;
                if (nextPick != scenePickActive)
                {
                    scenePickActive = nextPick;
                    if (scenePickActive) highlightInScene = true;
                    SceneView.RepaintAll();
                }

                EditorGUI.BeginChangeCheck();
                highlightInScene = GUILayout.Toggle(
                    highlightInScene,
                    new GUIContent(MT.T("Scene 高亮顯示"), MT.T("在 Scene 視窗即時以橘色／青色標記目前 UV 選取與滑鼠懸停的三角面。")),
                    GUILayout.Width(130f));
                if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();

                using (new EditorGUI.DisabledScope(selectedCount == 0))
                {
                    if (GUILayout.Button(MT.T("聚焦 Scene"), GUILayout.Width(86f), GUILayout.Height(22f))) FocusSelectionInScene();
                    if (GUILayout.Button(MT.T("聚焦 UV"), GUILayout.Width(76f), GUILayout.Height(22f))) FocusSelectionInUV();
                }
            }

            GUIContent brushLabel = new GUIContent(
                MT.T("筆刷大小"),
                MT.T("左鍵拖曳以圓形筆刷選取；Shift＋左鍵取消；[ / ] 調整筆刷大小；中鍵移動；滾輪縮放。"));
            brushSize = EditorGUILayout.Slider(brushLabel, brushSize, MinBrush, MaxBrush);

            Rect canvas = GUILayoutUtility.GetRect(100f, 180f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawCanvas(canvas);

            if (rigInfoDirty)
            {
                MeshEditorOps.InspectSelectionRig(source, slot, selected, out weightedBoneCount, out linkedPhysBoneCount);
                rigInfoDirty = false;
            }

            // Bottom Action Panel
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    MT.F("已選 {0} / {1} 個三角面（涉及 {2} 根骨骼、{3} 個 PhysBone）",
                        selectedCount, selected == null ? 0 : selected.Length, weightedBoneCount, linkedPhysBoneCount),
                    EditorStyles.miniBoldLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    removeOnDetach = EditorGUILayout.ToggleLeft(MT.T("獨立時從原網格移除"), removeOnDetach);
                    flipKeepFront = EditorGUILayout.ToggleLeft(MT.T("翻轉法線時保留正面（雙面化）"), flipKeepFront);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    mirrorDetachNew = EditorGUILayout.ToggleLeft(MT.T("左右鏡像獨立為新物件"), mirrorDetachNew);
                    mirrorAutoCloneRig = EditorGUILayout.ToggleLeft(MT.T("自動鏡像缺少的骨骼與 VRCPhysBone"), mirrorAutoCloneRig);
                }

                GUILayout.Space(3f);
                if (EditorApplication.isPlaying)
                {
                    EditorGUILayout.HelpBox(MT.T("請先退出播放模式再編輯 Mesh。"), MessageType.Info);
                }
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying || selected == null || selectedCount == 0))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(MT.T("刪除選取面 (Delete)"), GUILayout.Height(28f)))
                            RunOp(MeshEditorOps.DeleteSelected(source, slot, selected));
                        if (GUILayout.Button(MT.T("獨立為新物件 (Detach)"), GUILayout.Height(28f)))
                            RunOp(MeshEditorOps.DetachSelected(source, slot, selected, removeOnDetach));
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(new GUIContent(MT.T("完全獨立（含骨骼）"), MT.T("獨立為新物件，並複製它用到的骨骼（往上保留到主幹，其餘不用的骨骼不複製）與相關 PhysBone，以 MA Merge Armature 合併回角色。")), GUILayout.Height(28f)))
                            RunOp(MeshEditorOps.DetachIndependent(source, slot, selected, removeOnDetach));
                        if (GUILayout.Button(new GUIContent(MT.T("上下翻轉 180°"), MT.T("以選取部分的中心為軸，沿角色前後方向原地轉半圈（上下顛倒）。")), GUILayout.Height(28f)))
                            RunOp(MeshEditorOps.FlipUpsideDownSelected(source, slot, selected));
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(MT.T("翻轉法線 (Flip Normals)"), GUILayout.Height(28f)))
                            RunOp(MeshEditorOps.FlipNormalsSelected(source, slot, selected, flipKeepFront));
                        if (GUILayout.Button(MT.T("左右鏡像 (Mirror L↔R)"), GUILayout.Height(28f)))
                            RunOp(MeshEditorOps.MirrorSelected(source, slot, selected, mirrorDetachNew, mirrorAutoCloneRig));
                    }
                }
            }

            if (!string.IsNullOrEmpty(statusMessage))
            {
                EditorGUILayout.HelpBox(statusMessage, MessageType.None);
            }
        }

        private void RunOp(MeshOpResult result)
        {
            statusMessage = result.Message;
            if (result.Ok)
            {
                Mesh refreshedMesh = MeshEditorOps.GetSharedMesh(source);
                if (refreshedMesh != null && refreshedMesh.subMeshCount > 0)
                    slot = Mathf.Clamp(slot, 0, refreshedMesh.subMeshCount - 1);
                Load();
                if (result.CreatedObject != null) EditorGUIUtility.PingObject(result.CreatedObject);
                SceneView.RepaintAll();
            }
            Repaint();
        }

        //------------------------------------------------------------------------------------------
        // Mesh Loading & Island Topology

        private void Load()
        {
            uv = null;
            indices = null;
            selected = null;
            uvIslands = null;
            shellIslands = null;
            lines = null;
            screenUV = null;
            cells = null;
            screenDirty = true;
            selectedCount = 0;
            weightedBoneCount = 0;
            linkedPhysBoneCount = 0;
            rigInfoDirty = true;
            hoveredSeedTri = -1;
            hoveredGroup.Clear();
            broadTriangles.Clear();
            uvIslandMembers.Clear();
            shellIslandMembers.Clear();
            hitIslands.Clear();
            history.Clear();
            material = null;
            mesh = null;
            originalMesh = null;
            originalMeshPath = null;
            background = null;
            error = null;
            painting = panning = scenePainting = false;
            hasLastPaint = false;
            visitStamp = null;

            if (sceneBridge != null) sceneBridge.Clear();
            if (source == null) return;

            MeshEditorOps.TryFindOriginalMesh(source, out originalMesh, out originalMeshPath, out _);

            mesh = MeshEditorOps.GetSharedMesh(source);
            if (mesh == null) { error = MT.T("找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。"); return; }

            if (slot < 0 || slot >= mesh.subMeshCount) { error = MT.T("材質槽沒有對應的 Submesh。"); return; }
            source.GetSharedMaterials(materialScratch);
            material = slot < materialScratch.Count ? materialScratch[slot] : null;
            materialScratch.Clear();

            if (mesh.GetTopology(slot) != MeshTopology.Triangles) { error = MT.T("只支援三角形拓撲。"); return; }

            Vector3[] verts = mesh.vertices;
            Vector2[] coords = mesh.uv;
            if (coords == null || coords.Length != mesh.vertexCount) coords = new Vector2[mesh.vertexCount];
            int[] tris = mesh.GetTriangles(slot);
            if (tris == null || tris.Length == 0) { error = MT.T("此槽沒有三角面或尚未載入。"); return; }

            Vector2 scale = Vector2.one, offset = Vector2.zero;
            if (material != null && material.HasProperty("_MainTex"))
            {
                background = material.GetTexture("_MainTex");
                scale = material.GetTextureScale("_MainTex");
                offset = material.GetTextureOffset("_MainTex");
            }

            var displayUv = new Vector2[coords.Length];
            for (int i = 0; i < coords.Length; i++) displayUv[i] = Vector2.Scale(coords[i], scale) + offset;

            uv = displayUv;
            indices = tris;
            selected = new bool[tris.Length / 3];
            visitStamp = new int[selected.Length];
            stamp = 0;
            uvIslands = BuildIslands(verts, displayUv, tris, matchUv: true);
            shellIslands = BuildIslands(verts, displayUv, tris, matchUv: false);
            lines = new Vector3[tris.Length * 2];
            screenUV = new Vector3[displayUv.Length];
            BuildPickGridAndGroups();
            if (sceneBridge != null) sceneBridge.Bind(source, mesh, slot, tris);
            error = MT.T("提示：UV 圖可超出 0–1 顯示；點擊 Scene 可直接挑選任何面片。");
            SceneView.RepaintAll();
        }

        private readonly struct PosUvKey : IEquatable<PosUvKey>
        {
            private readonly int px, py, pz, ux, uy;

            public PosUvKey(Vector3 p, Vector2 u, bool includeUv)
            {
                px = Mathf.RoundToInt(p.x * 10000f);
                py = Mathf.RoundToInt(p.y * 10000f);
                pz = Mathf.RoundToInt(p.z * 10000f);
                if (includeUv)
                {
                    ux = Mathf.RoundToInt(u.x * 10000f);
                    uy = Mathf.RoundToInt(u.y * 10000f);
                }
                else
                {
                    ux = 0;
                    uy = 0;
                }
            }

            public bool Equals(PosUvKey other) { return px == other.px && py == other.py && pz == other.pz && ux == other.ux && uy == other.uy; }
            public override bool Equals(object obj) { return obj is PosUvKey other && Equals(other); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = px;
                    h = (h * 397) ^ py;
                    h = (h * 397) ^ pz;
                    h = (h * 397) ^ ux;
                    h = (h * 397) ^ uy;
                    return h;
                }
            }
        }

        private static int Root(int[] parents, int a)
        {
            while (parents[a] != a) { parents[a] = parents[parents[a]]; a = parents[a]; }
            return a;
        }

        private static int[] BuildIslands(Vector3[] verts, Vector2[] coords, int[] tris, bool matchUv)
        {
            int n = tris.Length / 3;
            var parents = new int[n];
            var points = new Dictionary<PosUvKey, int>(n * 2);
            var edges = new Dictionary<ulong, int>(n * 2);
            for (int i = 0; i < n; i++) parents[i] = i;

            for (int t = 0; t < n; t++)
            {
                for (int e = 0; e < 3; e++)
                {
                    int va = tris[t * 3 + e];
                    int vb = tris[t * 3 + (e + 1) % 3];
                    var a = new PosUvKey(verts[va], coords[va], matchUv);
                    var b = new PosUvKey(verts[vb], coords[vb], matchUv);
                    if (!points.TryGetValue(a, out int ia)) { ia = points.Count; points.Add(a, ia); }
                    if (!points.TryGetValue(b, out int ib)) { ib = points.Count; points.Add(b, ib); }
                    if (ia == ib) continue;
                    ulong key = ((ulong)(uint)Math.Min(ia, ib) << 32) | (uint)Math.Max(ia, ib);
                    if (edges.TryGetValue(key, out int other))
                        parents[Root(parents, t)] = Root(parents, other);
                    else
                        edges.Add(key, t);
                }
            }
            for (int i = 0; i < n; i++) parents[i] = Root(parents, i);
            return parents;
        }

        private int[] ActiveIslands { get { return mode == 2 ? shellIslands : uvIslands; } }
        private Dictionary<int, List<int>> ActiveIslandMembers { get { return mode == 2 ? shellIslandMembers : uvIslandMembers; } }

        private void BuildPickGridAndGroups()
        {
            cells = new List<int>[GridSize * GridSize];
            for (int t = 0; t < selected.Length; t++)
            {
                if (!uvIslandMembers.TryGetValue(uvIslands[t], out List<int> uvList))
                    uvIslandMembers.Add(uvIslands[t], uvList = new List<int>());
                uvList.Add(t);

                if (!shellIslandMembers.TryGetValue(shellIslands[t], out List<int> shList))
                    shellIslandMembers.Add(shellIslands[t], shList = new List<int>());
                shList.Add(t);

                Vector2 a = uv[indices[3 * t]], b = uv[indices[3 * t + 1]], c = uv[indices[3 * t + 2]];
                float loX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                float hiX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                float loY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                float hiY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                if (loX < -0.001f || hiX > 1.001f || loY < -0.001f || hiY > 1.001f)
                {
                    broadTriangles.Add(t);
                    continue;
                }
                int x0 = Mathf.Clamp((int)Math.Floor(loX * GridSize), 0, GridSize - 1);
                int x1 = Mathf.Clamp((int)Math.Floor(hiX * GridSize), 0, GridSize - 1);
                int y0 = Mathf.Clamp((int)Math.Floor(loY * GridSize), 0, GridSize - 1);
                int y1 = Mathf.Clamp((int)Math.Floor(hiY * GridSize), 0, GridSize - 1);
                if ((x1 - x0 + 1) * (y1 - y0 + 1) > 64) { broadTriangles.Add(t); continue; }
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        int cell = y * GridSize + x;
                        if (cells[cell] == null) cells[cell] = new List<int>();
                        cells[cell].Add(t);
                    }
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Selection State & Bidirectional Highlighting

        private void SetSelected(int t, bool value)
        {
            if (selected[t] == value) return;
            selected[t] = value;
            selectedCount += value ? 1 : -1;
            rigInfoDirty = true;
        }

        private void ApplySelectionAtTriangle(int triIndex, bool selectValue)
        {
            if (selected == null || (uint)triIndex >= (uint)selected.Length) return;
            if (mode == 0)
            {
                SetSelected(triIndex, selectValue);
            }
            else
            {
                int island = ActiveIslands[triIndex];
                if (ActiveIslandMembers.TryGetValue(island, out List<int> members))
                {
                    for (int i = 0; i < members.Count; i++) SetSelected(members[i], selectValue);
                }
            }
        }

        private void RefreshHoveredGroup(int seedTri)
        {
            hoveredSeedTri = seedTri;
            hoveredGroup.Clear();
            if (selected == null || (uint)seedTri >= (uint)selected.Length) return;
            if (mode == 0)
            {
                hoveredGroup.Add(seedTri);
            }
            else
            {
                int island = ActiveIslands[seedTri];
                if (ActiveIslandMembers.TryGetValue(island, out List<int> members))
                {
                    for (int i = 0; i < members.Count; i++) hoveredGroup.Add(members[i]);
                }
            }
        }

        private void Remember()
        {
            if (selected == null) return;
            if (history.Count >= 32) history.RemoveFirst();
            history.AddLast((bool[])selected.Clone());
        }

        private void UndoSelectionStep()
        {
            if (history.Count == 0) return;
            selected = history.Last.Value;
            history.RemoveLast();
            selectedCount = 0;
            for (int i = 0; i < selected.Length; i++) if (selected[i]) selectedCount++;
            rigInfoDirty = true;
            SceneView.RepaintAll();
        }

        private void ChangeAll(int action)
        {
            Remember();
            for (int i = 0; i < selected.Length; i++) SetSelected(i, action == 0 || (action == 2 && !selected[i]));
            SceneView.RepaintAll();
        }

        private void FocusSelectionInScene()
        {
            if (sceneBridge == null || !sceneBridge.ComputeSelectionBounds(selected, out Bounds bounds)) return;
            SceneView sv = SceneView.lastActiveSceneView;
            if (sv != null) sv.Frame(bounds, false);
        }

        private void FocusSelectionInUV()
        {
            if (selected == null || selectedCount == 0 || uv == null || indices == null) return;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            for (int t = 0; t < selected.Length; t++)
            {
                if (!selected[t]) continue;
                for (int k = 0; k < 3; k++)
                {
                    Vector2 p = uv[indices[t * 3 + k]];
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }
            }
            if (minX > maxX) return;
            float span = Mathf.Max(0.05f, Mathf.Max(maxX - minX, maxY - minY));
            float nextZoom = Mathf.Clamp(0.8f / span, 0.25f, 16f);
            Vector2 mid = new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
            float baseSide = Mathf.Max(1f, Mathf.Min(cachedImage.width > 0 ? cachedImage.width / zoom : 400f, cachedImage.height > 0 ? cachedImage.height / zoom : 400f));
            zoom = nextZoom;
            float zoomedSide = baseSide * zoom;
            pan = new Vector2((0.5f - mid.x) * zoomedSide, (mid.y - 0.5f) * zoomedSide);
            screenDirty = true;
            Repaint();
        }

        //------------------------------------------------------------------------------------------
        // SceneView Ray Picking & 3D Highlighting

        private void OnBeforeSceneGUI(SceneView view)
        {
            if (!scenePickActive || source == null || selected == null || sceneBridge == null) return;
            Event ev = Event.current;
            if (ev == null) return;
            if (ev.type == EventType.Layout)
                HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            if (ev.alt) return;

            if (ev.type == EventType.MouseMove)
            {
                Ray ray = HandleUtility.GUIPointToWorldRay(ev.mousePosition);
                int prev = hoveredSeedTri;
                int hit = sceneBridge.PickTriangle(ray, out int tri) ? tri : -1;
                if (hit != prev)
                {
                    RefreshHoveredGroup(hit);
                    Repaint();
                    view.Repaint();
                }
                return;
            }

            if (ev.button != 0) return;

            if (ev.type == EventType.MouseDown)
            {
                Ray ray = HandleUtility.GUIPointToWorldRay(ev.mousePosition);
                if (sceneBridge.PickTriangle(ray, out int hitTri))
                {
                    Remember();
                    scenePainting = true;
                    sceneErase = ev.shift;
                    RefreshHoveredGroup(hitTri);
                    ApplySelectionAtTriangle(hitTri, !sceneErase);
                    Repaint();
                    view.Repaint();
                    ev.Use();
                }
            }
            else if (ev.type == EventType.MouseDrag && scenePainting)
            {
                Ray ray = HandleUtility.GUIPointToWorldRay(ev.mousePosition);
                if (sceneBridge.PickTriangle(ray, out int hitTri))
                {
                    RefreshHoveredGroup(hitTri);
                    ApplySelectionAtTriangle(hitTri, !sceneErase);
                    Repaint();
                    view.Repaint();
                }
                ev.Use();
            }
            else if (ev.rawType == EventType.MouseUp && scenePainting)
            {
                scenePainting = false;
                ev.Use();
            }
        }

        private void OnDuringSceneGUI(SceneView view)
        {
            if (view == null || view.camera == null || sceneBridge == null || !highlightInScene) return;
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.Repaint) return;
            sceneBridge.DrawSceneOverlay(view.camera, selected, hoveredGroup);
        }

        //------------------------------------------------------------------------------------------
        // UV Brush & Clipped Canvas Rendering

        private void PickTriangle(int t, Vector2 p, float r)
        {
            if (visitStamp[t] == stamp) return;
            visitStamp[t] = stamp;
            if (!TouchesCircle(p, r, uv[indices[3 * t]], uv[indices[3 * t + 1]], uv[indices[3 * t + 2]])) return;
            if (mode == 0) SetSelected(t, !erase);
            else hitIslands.Add(ActiveIslands[t]);
        }

        private void UpdateHoverFromUV(Vector2 p)
        {
            int hitTri = -1;
            if (selected != null && uv != null && indices != null)
            {
                if (cells != null && p.x >= 0f && p.x <= 1f && p.y >= 0f && p.y <= 1f)
                {
                    int x = Mathf.Clamp((int)Math.Floor(p.x * GridSize), 0, GridSize - 1);
                    int y = Mathf.Clamp((int)Math.Floor(p.y * GridSize), 0, GridSize - 1);
                    List<int> list = cells[y * GridSize + x];
                    if (list != null)
                    {
                        for (int i = 0; i < list.Count; i++)
                        {
                            int t = list[i];
                            if (Inside(p, uv[indices[3 * t]], uv[indices[3 * t + 1]], uv[indices[3 * t + 2]])) { hitTri = t; break; }
                        }
                    }
                }
                if (hitTri < 0)
                {
                    for (int i = 0; i < broadTriangles.Count; i++)
                    {
                        int t = broadTriangles[i];
                        if (Inside(p, uv[indices[3 * t]], uv[indices[3 * t + 1]], uv[indices[3 * t + 2]])) { hitTri = t; break; }
                    }
                }
            }
            if (hitTri != hoveredSeedTri)
            {
                RefreshHoveredGroup(hitTri);
                if (highlightInScene) SceneView.RepaintAll();
            }
        }

        private void PaintAt(Vector2 p, float r)
        {
            hitIslands.Clear();
            if (++stamp == int.MaxValue) { stamp = 1; Array.Clear(visitStamp, 0, visitStamp.Length); }
            if (cells == null)
            {
                for (int t = 0; t < selected.Length; t++) PickTriangle(t, p, r);
            }
            else
            {
                if (p.x + r >= 0f && p.x - r <= 1f && p.y + r >= 0f && p.y - r <= 1f)
                {
                    int x0 = Mathf.Clamp((int)Math.Floor((p.x - r) * GridSize), 0, GridSize - 1);
                    int x1 = Mathf.Clamp((int)Math.Floor((p.x + r) * GridSize), 0, GridSize - 1);
                    int y0 = Mathf.Clamp((int)Math.Floor((p.y - r) * GridSize), 0, GridSize - 1);
                    int y1 = Mathf.Clamp((int)Math.Floor((p.y + r) * GridSize), 0, GridSize - 1);
                    for (int y = y0; y <= y1; y++)
                    {
                        for (int x = x0; x <= x1; x++)
                        {
                            List<int> list = cells[y * GridSize + x];
                            if (list != null) for (int k = 0; k < list.Count; k++) PickTriangle(list[k], p, r);
                        }
                    }
                }
                for (int k = 0; k < broadTriangles.Count; k++) PickTriangle(broadTriangles[k], p, r);
            }

            if (mode != 0)
            {
                Dictionary<int, List<int>> membersMap = ActiveIslandMembers;
                foreach (int island in hitIslands)
                {
                    if (membersMap.TryGetValue(island, out List<int> list))
                        for (int i = 0; i < list.Count; i++) SetSelected(list[i], !erase);
                }
            }
        }

        private void PaintStroke(Vector2 p, float r)
        {
            if (hasLastPaint)
            {
                float step = Mathf.Max(r * 0.5f, 1e-4f);
                float dist = Vector2.Distance(lastPaint, p);
                int n = Mathf.Min(Mathf.CeilToInt(dist / step), 256);
                for (int i = 1; i < n; i++) PaintAt(Vector2.Lerp(lastPaint, p, (float)i / n), r);
            }
            PaintAt(p, r);
            lastPaint = p;
            hasLastPaint = true;
        }

        private static bool TouchesCircle(Vector2 p, float r, Vector2 a, Vector2 b, Vector2 c)
        {
            if (Inside(p, a, b, c)) return true;
            float r2 = r * r;
            return SegmentDistSq(p, a, b) <= r2 || SegmentDistSq(p, b, c) <= r2 || SegmentDistSq(p, c, a) <= r2;
        }

        private static float SegmentDistSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len = Vector2.Dot(ab, ab);
            float t = len > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len) : 0f;
            return (a + ab * t - p).sqrMagnitude;
        }

        private static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

        private static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = Cross(b - a, c - a);
            if (Mathf.Abs(area) < 1e-12f) return false;
            float x = Cross(b - a, p - a), y = Cross(c - b, p - b), z = Cross(a - c, p - c);
            return area > 0f ? x >= -1e-8f && y >= -1e-8f && z >= -1e-8f : x <= 1e-8f && y <= 1e-8f && z <= 1e-8f;
        }

        private static Vector2 ToScreen(Vector2 p, Rect r)
        {
            return new Vector2(r.x + p.x * r.width, r.yMax - p.y * r.height);
        }

        private void UpdateScreenCache(Rect image)
        {
            if (!screenDirty && cachedImage == image) return;
            for (int i = 0; i < uv.Length; i++) screenUV[i] = ToScreen(uv[i], image);
            for (int t = 0; t < selected.Length; t++)
            {
                Vector3 a = screenUV[indices[t * 3]], b = screenUV[indices[t * 3 + 1]], c = screenUV[indices[t * 3 + 2]];
                int k = t * 6;
                lines[k] = a; lines[k + 1] = b;
                lines[k + 2] = b; lines[k + 3] = c;
                lines[k + 4] = c; lines[k + 5] = a;
            }
            cachedImage = image;
            screenDirty = false;
        }

        private static Material OverlayMaterial()
        {
            if (overlayMat == null)
            {
                Shader s = Shader.Find("Hidden/Internal-Colored");
                if (s != null)
                {
                    overlayMat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
                    overlayMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    overlayMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    overlayMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                    overlayMat.SetInt("_ZWrite", 0);
                }
            }
            return overlayMat;
        }

        private static bool ClipLineRect(ref Vector2 a, ref Vector2 b, float w, float h)
        {
            float dx = b.x - a.x, dy = b.y - a.y;
            float t0 = 0f, t1 = 1f;
            if (!ClipTest(-dx, a.x, ref t0, ref t1)) return false;
            if (!ClipTest(dx, w - a.x, ref t0, ref t1)) return false;
            if (!ClipTest(-dy, a.y, ref t0, ref t1)) return false;
            if (!ClipTest(dy, h - a.y, ref t0, ref t1)) return false;
            if (t1 < 1f) b = new Vector2(a.x + t1 * dx, a.y + t1 * dy);
            if (t0 > 0f) a = new Vector2(a.x + t0 * dx, a.y + t0 * dy);
            return true;
        }

        private static bool ClipTest(float p, float q, ref float t0, ref float t1)
        {
            if (Mathf.Abs(p) < 1e-8f) return q >= 0f;
            float r = q / p;
            if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        internal static int ClipPolygonRect(Vector2 a, Vector2 b, Vector2 c, float w, float h, Vector2[] polyA, Vector2[] polyB)
        {
            polyA[0] = a; polyA[1] = b; polyA[2] = c;
            int n = 3;
            for (int edge = 0; edge < 4; edge++)
            {
                Vector2[] src = (edge & 1) == 0 ? polyA : polyB;
                Vector2[] dst = (edge & 1) == 0 ? polyB : polyA;
                int outCount = 0;
                if (n > 0)
                {
                    Vector2 prev = src[n - 1];
                    bool prevIn = IsInsideClipEdge(prev, edge, w, h);
                    for (int i = 0; i < n; i++)
                    {
                        Vector2 cur = src[i];
                        bool curIn = IsInsideClipEdge(cur, edge, w, h);
                        if (curIn)
                        {
                            if (!prevIn) dst[outCount++] = IntersectClipEdge(prev, cur, edge, w, h);
                            dst[outCount++] = cur;
                        }
                        else if (prevIn)
                        {
                            dst[outCount++] = IntersectClipEdge(prev, cur, edge, w, h);
                        }
                        prev = cur;
                        prevIn = curIn;
                    }
                }
                n = outCount;
                if (n == 0) return 0;
            }
            return n;
        }

        private static bool IsInsideClipEdge(Vector2 p, int edge, float w, float h)
        {
            switch (edge)
            {
                case 0: return p.x >= 0f;
                case 1: return p.x <= w;
                case 2: return p.y >= 0f;
                default: return p.y <= h;
            }
        }

        private static Vector2 IntersectClipEdge(Vector2 a, Vector2 b, int edge, float w, float h)
        {
            float t;
            switch (edge)
            {
                case 0: t = (0f - a.x) / (b.x - a.x); return new Vector2(0f, a.y + t * (b.y - a.y));
                case 1: t = (w - a.x) / (b.x - a.x); return new Vector2(w, a.y + t * (b.y - a.y));
                case 2: t = (0f - a.y) / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), 0f);
                default: t = (h - a.y) / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), h);
            }
        }

        private static void EmitClippedTriangle(Vector2 v0, Vector2 v1, Vector2 v2, float w, float h, Vector2[] bufA, Vector2[] bufB)
        {
            float minX = Mathf.Min(v0.x, Mathf.Min(v1.x, v2.x));
            float maxX = Mathf.Max(v0.x, Mathf.Max(v1.x, v2.x));
            if (maxX < 0f || minX > w) return;
            float minY = Mathf.Min(v0.y, Mathf.Min(v1.y, v2.y));
            float maxY = Mathf.Max(v0.y, Mathf.Max(v1.y, v2.y));
            if (maxY < 0f || minY > h) return;

            if (minX >= 0f && maxX <= w && minY >= 0f && maxY <= h)
            {
                GL.Vertex3(v0.x, v0.y, 0f);
                GL.Vertex3(v1.x, v1.y, 0f);
                GL.Vertex3(v2.x, v2.y, 0f);
                return;
            }

            int count = ClipPolygonRect(v0, v1, v2, w, h, bufA, bufB);
            for (int i = 1; i + 1 < count; i++)
            {
                GL.Vertex3(bufA[0].x, bufA[0].y, 0f);
                GL.Vertex3(bufA[i].x, bufA[i].y, 0f);
                GL.Vertex3(bufA[i + 1].x, bufA[i + 1].y, 0f);
            }
        }

        private static void DrawClippedCircle(Vector2 center, float radius, float w, float h, int segments = 36)
        {
            if (center.x + radius < 0f || center.x - radius > w || center.y + radius < 0f || center.y - radius > h) return;
            float step = Mathf.PI * 2f / segments;
            Vector2 prev = new Vector2(center.x + radius, center.y);
            for (int i = 1; i <= segments; i++)
            {
                float ang = i * step;
                Vector2 next = new Vector2(center.x + Mathf.Cos(ang) * radius, center.y + Mathf.Sin(ang) * radius);
                Vector2 a = prev, b = next;
                if (ClipLineRect(ref a, ref b, w, h))
                {
                    GL.Vertex3(a.x, a.y, 0f);
                    GL.Vertex3(b.x, b.y, 0f);
                }
                prev = next;
            }
        }

        private void DrawCanvas(Rect canvas)
        {
            GUI.Box(canvas, GUIContent.none);
            GUI.BeginGroup(canvas);
            try
            {
                Event ev = Event.current;
                float cw = canvas.width;
                float ch = canvas.height;
                float side = Mathf.Max(1f, Mathf.Min(cw, ch) - 16f) * zoom;
                var image = new Rect((cw - side) * 0.5f + pan.x, (ch - side) * 0.5f + pan.y, side, side);
                bool hovering = new Rect(0f, 0f, cw, ch).Contains(ev.mousePosition);

                if (ev.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(image, new Color(0.25f, 0.25f, 0.25f));
                    if (background != null) GUI.DrawTexture(image, background, ScaleMode.StretchToFill, false);
                    if (indices != null)
                    {
                        if (showWire || selectedCount > 0 || hoveredGroup.Count > 0) UpdateScreenCache(image);
                        Material mat = OverlayMaterial();
                        if (mat != null)
                        {
                            mat.SetPass(0);
                            if (selectedCount > 0)
                            {
                                GL.Begin(GL.TRIANGLES);
                                GL.Color(new Color(1f, 0.55f, 0f, 0.45f));
                                for (int t = 0; t < selected.Length; t++)
                                {
                                    if (!selected[t]) continue;
                                    EmitClippedTriangle(screenUV[indices[t * 3]], screenUV[indices[t * 3 + 1]], screenUV[indices[t * 3 + 2]], cw, ch, clipPolyA, clipPolyB);
                                }
                                GL.End();
                            }
                            if (hoveredGroup.Count > 0)
                            {
                                GL.Begin(GL.TRIANGLES);
                                GL.Color(new Color(0.18f, 0.92f, 1f, 0.55f));
                                foreach (int t in hoveredGroup)
                                {
                                    if ((uint)t >= (uint)selected.Length) continue;
                                    EmitClippedTriangle(screenUV[indices[t * 3]], screenUV[indices[t * 3 + 1]], screenUV[indices[t * 3 + 2]], cw, ch, clipPolyA, clipPolyB);
                                }
                                GL.End();
                            }
                            if (showWire && lines != null)
                            {
                                GL.Begin(GL.LINES);
                                GL.Color(new Color(1f, 0.15f, 0.15f, 0.85f));
                                for (int i = 0; i + 1 < lines.Length; i += 2)
                                {
                                    Vector2 a = lines[i], b = lines[i + 1];
                                    if (ClipLineRect(ref a, ref b, cw, ch))
                                    {
                                        GL.Vertex3(a.x, a.y, 0f);
                                        GL.Vertex3(b.x, b.y, 0f);
                                    }
                                }
                                GL.End();
                            }
                            if (hovering && !panning && selected != null)
                            {
                                GL.Begin(GL.LINES);
                                GL.Color(erase && painting ? new Color(0.4f, 0.8f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.9f));
                                DrawClippedCircle(ev.mousePosition, brushSize, cw, ch);
                                GL.End();
                            }
                        }
                    }
                }

                if (ev.type == EventType.MouseMove && hovering)
                {
                    var p = new Vector2((ev.mousePosition.x - image.x) / side, 1f - (ev.mousePosition.y - image.y) / side);
                    UpdateHoverFromUV(p);
                    Repaint();
                }
                if (ev.type == EventType.KeyDown && hovering && (ev.keyCode == KeyCode.LeftBracket || ev.keyCode == KeyCode.RightBracket))
                {
                    brushSize = Mathf.Clamp(brushSize * (ev.keyCode == KeyCode.RightBracket ? 1.25f : 0.8f), MinBrush, MaxBrush);
                    ev.Use();
                    Repaint();
                }
                if (ev.type == EventType.ScrollWheel && hovering)
                {
                    float next = Mathf.Clamp(zoom * Mathf.Pow(1.12f, -ev.delta.y), 0.25f, 16f);
                    Vector2 center = new Vector2(cw, ch) * 0.5f;
                    pan = ev.mousePosition - center - (ev.mousePosition - center - pan) * (next / zoom);
                    zoom = next;
                    screenDirty = true;
                    ev.Use();
                    Repaint();
                }
                if (ev.type == EventType.MouseDown && hovering && ev.button == 2) { panning = true; ev.Use(); }
                if (ev.type == EventType.MouseDrag && panning) { pan += ev.delta; screenDirty = true; ev.Use(); Repaint(); }
                if (ev.type == EventType.MouseDown && hovering && ev.button == 0 && selected != null)
                {
                    Remember();
                    painting = true;
                    erase = ev.shift;
                    hasLastPaint = false;
                }
                if (painting && hovering && (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag))
                {
                    var p = new Vector2((ev.mousePosition.x - image.x) / side, 1f - (ev.mousePosition.y - image.y) / side);
                    PaintStroke(p, brushSize / side);
                    if (highlightInScene) SceneView.RepaintAll();
                    ev.Use();
                    Repaint();
                }
                if (ev.rawType == EventType.MouseUp && (painting || panning))
                {
                    painting = false;
                    panning = false;
                    hasLastPaint = false;
                }
            }
            finally
            {
                GUI.EndGroup();
            }
        }
    }
}
