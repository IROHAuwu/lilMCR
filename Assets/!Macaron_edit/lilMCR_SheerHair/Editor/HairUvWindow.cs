using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace Macaron.Hair
{
    /// <summary>
    /// UV selection of the sheer area. Same layout and controls as lilMCR's Mask Generator (Triangles / UV
    /// islands brush, wireframe, select all / clear / invert / undo, [ ] brush size, middle button pan, wheel zoom),
    /// but the result is stored in the lilMCR Sheer Hair component at once instead of being exported as a texture.
    /// </summary>
    internal sealed class HairUvWindow : EditorWindow
    {
        static HairUvWindow current;
        public static bool IsOpen => current != null;
        public static void RepaintIfOpen() { if (current) { current.Reload(false); current.Repaint(); } }

        // Shared with the Scene view selection of the inspector.
        internal static int Mode { get => EditorPrefs.GetInt("Macaron.Hair.Mode", 1); set => EditorPrefs.SetInt("Macaron.Hair.Mode", value); }
        internal static float BrushSize { get => EditorPrefs.GetFloat("Macaron.Hair.Brush", 12f); set => EditorPrefs.SetFloat("Macaron.Hair.Brush", Mathf.Clamp(value, MinBrush, MaxBrush)); }
        internal const float MinBrush = 1, MaxBrush = 150;

        MacaronSheerHair s;
        int slot;
        Mesh mesh;
        Material material;
        Texture background;
        Vector2[] uv;
        int[] indices, islands;
        bool[] selected;
        int pickedCount;
        readonly LinkedList<KeyValuePair<int, bool[]>> history = new LinkedList<KeyValuePair<int, bool[]>>();
        Vector2 pan;
        float zoom = 1;
        bool painting, panning, erase, showWire = true;
        Vector3[] lines, screenUV;
        Rect cachedImage;
        bool screenDirty = true;
        const int GridSize = 64;
        List<int>[] cells;
        readonly List<int> broadTriangles = new List<int>();
        readonly HashSet<int> hitIslands = new HashSet<int>();
        readonly Dictionary<int, List<int>> islandMembers = new Dictionary<int, List<int>>();
        int[] visitStamp;
        int stamp;
        Vector2 lastPaint;
        bool hasLastPaint;
        string error;
        string areaName = "";                    // name the next saved selection is stored under
        string autoAreaName;                     // the default name last shown (replaced while the user has not typed)
        static Material overlayMat;
        static bool reloadHooked;
        readonly Vector2[] clipPolyA = new Vector2[12];
        readonly Vector2[] clipPolyB = new Vector2[12];

        static void CleanupOverlayMaterial()
        {
            if (overlayMat != null)
            {
                UnityEngine.Object.DestroyImmediate(overlayMat);
                overlayMat = null;
            }
        }

        public static void Open(MacaronSheerHair s)
        {
            var w = GetWindow<HairUvWindow>();
            w.minSize = new Vector2(600, 650);
            w.s = s;
            var first = s.selection.FirstOrDefault(x => x?.triangles != null && x.triangles.Length > 0);
            w.slot = first != null ? first.subMesh : 0;
            w.history.Clear();
            w.Reload(true);
            w.Show();
            w.Focus();
        }

        void OnEnable() { current = this; wantsMouseMove = true; UndoHook(true); }
        void OnDisable() { if (current == this) current = null; UndoHook(false); SceneView.RepaintAll(); }
        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        void UndoEvent(in UndoRedoInfo info) { OnUndo(); }
#else
        void UndoHook(bool on) { Undo.undoRedoPerformed -= OnUndo; if (on) Undo.undoRedoPerformed += OnUndo; }
#endif

        void OnUndo() { Reload(false); Repaint(); }

        void OnGUI()
        {
            titleContent.text = HT.T("透髮 UV 選取");
            ML.LanguagePopup();
            EditorGUILayout.LabelField(HT.T("選中的 UV 面 → 眼睛／眉毛透過瀏海"), EditorStyles.boldLabel);
            if (s == null) { EditorGUILayout.HelpBox(HT.T("請從 lilMCR Sheer Hair 元件的「UV 選取…」按鈕開啟。"), MessageType.Info); return; }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField(HT.T("模型 Renderer"), s.face, typeof(Renderer), true);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(HT.T("重新讀取 UV"))) Reload(true);
                    if (GUILayout.Button(HT.T("重設視野"))) { zoom = 1; pan = Vector2.zero; screenDirty = true; }
                }
                if (s.face != null)
                {
                    var mats = s.face.sharedMaterials;
                    int count = mesh != null ? mesh.subMeshCount : mats.Length;
                    var labels = new string[count];
                    for (int i = 0; i < count; i++)
                    {
                        int n = SelectionUtil.Set(s, i).Count;
                        labels[i] = i + ": " + (i < mats.Length && mats[i] != null ? mats[i].name : HT.T("無材質")) + (n > 0 ? "  [" + n + "]" : "");
                    }
                    EditorGUI.BeginChangeCheck();
                    slot = EditorGUILayout.Popup(HT.T("材質槽 / Submesh"), Mathf.Clamp(slot, 0, Mathf.Max(0, count - 1)), labels);
                    if (EditorGUI.EndChangeCheck()) Reload(true);
                }
            }
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(HT.T(error), MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                Mode = GUILayout.Toolbar(Mode, new[] { HT.T("三角面"), HT.T("UV 島") });
                showWire = GUILayout.Toggle(showWire, HT.T("網格"), GUILayout.Width(100));
                using (new EditorGUI.DisabledScope(selected == null))
                {
                    if (GUILayout.Button(HT.T("全選"))) ChangeAll(0);
                    if (GUILayout.Button(HT.T("清除"))) ChangeAll(1);
                    if (GUILayout.Button(HT.T("反選"))) ChangeAll(2);
                }
                using (new EditorGUI.DisabledScope(history.Count == 0))
                    if (GUILayout.Button(HT.T("復原"))) UndoStep();
            }
            var brushLabel = new GUIContent(HT.T("筆刷大小"), HT.T("左鍵拖曳以圓形筆刷選取；Shift＋左鍵取消；[ / ] 調整筆刷大小；中鍵移動；滾輪縮放。"));
            BrushSize = EditorGUILayout.Slider(brushLabel, BrushSize, MinBrush, MaxBrush);
            var canvas = GUILayoutUtility.GetRect(100, 100, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawCanvas(canvas);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(HT.F("已選 {0} / {1} 個三角面（橘色）", pickedCount, selected == null ? 0 : selected.Length), EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField(HT.T("選取會即時存入元件，Scene 的 NDMF 預覽會同步更新。"), EditorStyles.wordWrappedMiniLabel);
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(HT.T("儲存／載入選取範圍"), EditorStyles.miniBoldLabel);
                string autoName = DefaultAreaName();
                if (string.IsNullOrEmpty(areaName) || areaName == autoAreaName) areaName = autoName;
                autoAreaName = autoName;
                using (new EditorGUILayout.HorizontalScope())
                {
                    areaName = EditorGUILayout.TextField(new GUIContent(HT.T("儲存名稱"),
                        HT.T("目前選取用這個名稱儲存。之後可以在「已儲存的範圍」清單中一鍵載入。")), areaName);
                    using (new EditorGUI.DisabledScope(selected == null || pickedCount == 0))
                        if (GUILayout.Button(new GUIContent(HT.T("儲存"), HT.T("把這個材質槽的選取範圍用上面的名稱儲存。")), GUILayout.Width(60))) SaveArea();
                }
                Rect listButton = GUILayoutUtility.GetRect(new GUIContent(HT.T("已儲存的範圍…")), GUI.skin.button, GUILayout.Height(24));
                using (new EditorGUI.DisabledScope(selected == null))
                    if (GUI.Button(listButton, new GUIContent(HT.T("已儲存的範圍…"),
                        HT.T("列出以前儲存的選取範圍（也包含遮罩生成器的遮罩）。按一下就載入到目前材質槽，可用「復原」取消。"))))
                        PopupWindow.Show(listButton, new AreaLibraryPopup(this));
            }
        }

        //------------------------------------------------------------------------------------------
        // Data

        void Reload(bool resetView)
        {
            uv = null; indices = null; selected = null; islands = null; lines = null; screenUV = null;
            cells = null; broadTriangles.Clear(); islandMembers.Clear(); hitIslands.Clear();
            mesh = null; material = null; background = null; error = null; pickedCount = 0;
            screenDirty = true; painting = panning = false; hasLastPaint = false; visitStamp = null;
            if (resetView) { pan = Vector2.zero; zoom = 1; }
            if (s == null || s.face == null) return;
            mesh = HairBuilder.GetMesh(s.face);
            if (mesh == null) { error = "找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。"; return; }
            if (mesh.subMeshCount <= 0) { error = "Mesh 沒有任何 Submesh。"; return; }
            slot = Mathf.Clamp(slot, 0, mesh.subMeshCount - 1);
            var mats = s.face.sharedMaterials;
            material = slot < mats.Length ? liltoon_MCR.MacaronCore.UnwrapPreviewMaterial(mats[slot]) : null;
            if (mesh.GetTopology(slot) != MeshTopology.Triangles) { error = "只支援三角形拓撲。"; return; }
            var coords = mesh.uv;
            if (coords == null || coords.Length != mesh.vertexCount) coords = new Vector2[mesh.vertexCount];
            Vector2 scale = Vector2.one, offset = Vector2.zero;
            if (material != null && material.HasProperty("_MainTex"))
            {
                background = material.GetTexture("_MainTex");
                scale = material.GetTextureScale("_MainTex");
                offset = material.GetTextureOffset("_MainTex");
            }
            for (int i = 0; i < coords.Length; i++) coords[i] = Vector2.Scale(coords[i], scale) + offset;
            uv = coords;
            indices = mesh.GetTriangles(slot);
            selected = new bool[indices.Length / 3];
            foreach (int t in SelectionUtil.Set(s, slot)) if (t >= 0 && t < selected.Length) { selected[t] = true; pickedCount++; }
            visitStamp = new int[selected.Length]; stamp = 0;
            islands = FaceMeshCache.BuildIslands(indices, uv, mesh.vertices);
            lines = new Vector3[indices.Length * 2];
            screenUV = new Vector3[uv.Length];
            BuildPickGrid();
        }

        //------------------------------------------------------------------------------------------
        // Saved selection images

        void SaveArea()
        {
            if (s == null || selected == null || uv == null) return;
            const string folder = "Assets/lilMCR/SheerHair";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/lilMCR")) AssetDatabase.CreateFolder("Assets", "lilMCR");
                AssetDatabase.CreateFolder("Assets/lilMCR", "SheerHair");
            }
            string name = SanitizeName(areaName);
            if (string.IsNullOrEmpty(name)) name = SanitizeName(DefaultAreaName());
            string path = folder + "/" + name + ".png";
            if (File.Exists(path) && !EditorUtility.DisplayDialog(HT.T("名稱已存在"),
                HT.F("已經有名為「{0}」的選取範圍。要覆蓋嗎？", name), HT.T("覆蓋"), HT.T("取消"))) return;
            if (background != null && AssetDatabase.LoadAssetAtPath<Texture>(path) == background) return;
            const int size = 2048;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            try
            {
                tex.SetPixels32(RasterizeArea(uv, indices, selected, size));
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally { DestroyImmediate(tex); }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default; importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.None; importer.mipmapEnabled = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed; importer.maxTextureSize = size;
                importer.userData = AreaMetaTag + "|" + (indices != null ? indices.Length / 3 : -1) + "|" + (mesh != null ? mesh.name.Replace("|", "_") : "");
                importer.SaveAndReimport();
            }
            ShowNotification(new GUIContent(HT.F("已儲存 {0} 個三角面的選取範圍。", pickedCount)));
        }

        string DefaultAreaName()
        {
            if (s == null) return "Avatar_SheerHair_Area";
            var root = HairBuilder.FindAvatarRoot(s.transform);
            string name = SanitizeName(root != null ? root.name : "Avatar");
            return (string.IsNullOrEmpty(name) ? "Avatar" : name) + "_SheerHair_Area";
        }

        static string SanitizeName(string name)
        {
            if (name == null) return "";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim().TrimEnd('.');
        }

        //------------------------------------------------------------------------------------------
        // Saved selections list: named PNGs of this tool (Assets/lilMCR/SheerHair) and the Mask Generator's masks
        // (Assets/lilMCR/MaskLibrary, black = selected as well). The importer's userData records the mesh.

        const string AreaFolder = "Assets/lilMCR/SheerHair";
        const string MaskLibraryFolder = "Assets/lilMCR/MaskLibrary";
        const string AreaMetaTag = "lilMCRHairArea";

        sealed class AreaEntry
        {
            public string Path, Name, Mesh = "";
            public int Triangles = -1;
            public bool FromMaskGenerator;
            public DateTime Time;
        }

        static List<AreaEntry> LoadEntries(string folder, bool fromMasks)
        {
            var list = new List<AreaEntry>();
            if (!AssetDatabase.IsValidFolder(folder)) return list;
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var e = new AreaEntry { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), FromMaskGenerator = fromMasks };
                var importer = AssetImporter.GetAtPath(path);
                string[] meta = importer != null && importer.userData != null ? importer.userData.Split('|') : new string[0];
                if (!fromMasks && meta.Length >= 3 && meta[0] == AreaMetaTag) { int.TryParse(meta[1], out e.Triangles); e.Mesh = meta[2]; }
                if (fromMasks && meta.Length >= 4 && meta[0] == "lilMCRMask") { int.TryParse(meta[2], out e.Triangles); e.Mesh = meta[3]; }
                try { e.Time = File.GetLastWriteTime(path); } catch (Exception) { e.Time = DateTime.MinValue; }
                list.Add(e);
            }
            return list;
        }

        void LoadEntry(AreaEntry e)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(e.Path);
            if (tex == null) return;
            LoadArea(tex);
        }

        sealed class AreaLibraryPopup : PopupWindowContent
        {
            readonly HairUvWindow owner;
            List<AreaEntry> areas, masks;
            Vector2 scroll;

            public AreaLibraryPopup(HairUvWindow owner)
            {
                this.owner = owner;
                string meshName = owner.mesh != null ? owner.mesh.name : null;
                Comparison<AreaEntry> order = (a, b) =>
                {
                    bool am = meshName != null && a.Mesh == meshName, bm = meshName != null && b.Mesh == meshName;
                    if (am != bm) return am ? -1 : 1;
                    return b.Time.CompareTo(a.Time);
                };
                areas = LoadEntries(AreaFolder, false); areas.Sort(order);
                masks = LoadEntries(MaskLibraryFolder, true); masks.Sort(order);
            }

            public override Vector2 GetWindowSize()
            {
                int rows = areas.Count + masks.Count;
                return new Vector2(420, Mathf.Clamp(60 + Mathf.Max(rows, 1) * 38, 90, 460));
            }

            public override void OnGUI(Rect rect)
            {
                if (areas.Count == 0 && masks.Count == 0)
                {
                    EditorGUILayout.LabelField(HT.T("已儲存的範圍"), EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(HT.T("還沒有儲存的選取範圍。用「儲存」存下目前選取後會出現在這裡。"), EditorStyles.wordWrappedMiniLabel);
                    return;
                }
                scroll = EditorGUILayout.BeginScrollView(scroll);
                Section(HT.T("已儲存的範圍"), areas, true);
                if (masks.Count > 0) Section(HT.T("遮罩生成器的遮罩"), masks, false);
                EditorGUILayout.EndScrollView();
            }

            void Section(string title, List<AreaEntry> list, bool canDelete)
            {
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                string meshName = owner.mesh != null ? owner.mesh.name : null;
                int tris = owner.indices != null ? owner.indices.Length / 3 : -1;
                var style = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, wordWrap = false, fixedHeight = 34 };
                foreach (AreaEntry e in list)
                {
                    bool sameMesh = meshName != null && e.Mesh == meshName;
                    bool changed = sameMesh && e.Triangles >= 0 && tris >= 0 && e.Triangles != tris;
                    string info = (string.IsNullOrEmpty(e.Mesh) ? "" : e.Mesh)
                        + (sameMesh ? "　" + HT.T(changed ? "（網格已改變）" : "（目前模型）") : "");
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(new GUIContent(e.Name + "\n" + info, HT.T("按一下載入到目前材質槽。")), style))
                        { owner.LoadEntry(e); editorWindow.Close(); GUIUtility.ExitGUI(); }
                        if (canDelete && GUILayout.Button(new GUIContent("✕", HT.T("刪除這個選取範圍。")), GUILayout.Width(26), GUILayout.Height(34)))
                        {
                            if (EditorUtility.DisplayDialog(HT.T("刪除選取範圍"), HT.F("要刪除「{0}」嗎？", e.Name), HT.T("刪除"), HT.T("取消")))
                                AssetDatabase.DeleteAsset(e.Path);
                            editorWindow.Close();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        void LoadArea(Texture2D areaImage)
        {
            if (s == null || selected == null || areaImage == null) return;
            bool[] picked = ReadArea(areaImage, uv, indices);
            Remember();
            for (int t = 0; t < selected.Length; t++) SetSelected(t, picked[t]);
            Commit();
            Repaint();
            ShowNotification(new GUIContent(HT.F("已載入 {0} 個三角面。", pickedCount)));
        }

        // Black where a selected triangle covers a pixel centre; every selected triangle also marks the pixel under its
        // centroid, so the centroid test in ReadArea finds even triangles smaller than a pixel.
        internal static Color32[] RasterizeArea(Vector2[] coords, int[] tris, bool[] selection, int size)
        {
            var black = new bool[size * size];
            for (int t = 0; t < selection.Length; t++)
            {
                if (!selection[t]) continue;
                // Same wrap as ReadArea: a triangle whose centroid lies in another UV tile is drawn shifted into 0-1.
                Vector2 ua = coords[tris[t * 3]], ub = coords[tris[t * 3 + 1]], uc = coords[tris[t * 3 + 2]];
                Vector2 cen = (ua + ub + uc) / 3f;
                Vector2 tile = new Vector2(Mathf.Floor(cen.x), Mathf.Floor(cen.y));
                if (float.IsNaN(tile.x) || float.IsInfinity(tile.x) || float.IsNaN(tile.y) || float.IsInfinity(tile.y)) continue;
                Vector2 a = (ua - tile) * size, b = (ub - tile) * size, c = (uc - tile) * size;
                int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, size - 1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        if (!black[y * size + x] && InsideTriangle(new Vector2(x + 0.5f, y + 0.5f), a, b, c)) black[y * size + x] = true;
                Vector2 m = (a + b + c) / 3f;
                black[Mathf.Clamp((int)m.y, 0, size - 1) * size + Mathf.Clamp((int)m.x, 0, size - 1)] = true;
            }
            var pixels = new Color32[black.Length];
            for (int i = 0; i < pixels.Length; i++) { byte v = black[i] ? (byte)0 : (byte)255; pixels[i] = new Color32(v, v, v, 255); }
            return pixels;
        }

        static bool InsideTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        // Black (red < 0.5) at a triangle's UV centroid selects it. Read through a render texture so compressed or
        // non-readable imports (for example a Mask Generator mask) work too.
        internal static bool[] ReadArea(Texture tex, Vector2[] coords, int[] tris)
        {
            int w = tex.width, h = tex.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            Color32[] pixels;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                read.Apply();
                pixels = read.GetPixels32();
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rt); DestroyImmediate(read); }
            var result = new bool[tris.Length / 3];
            for (int t = 0; t < result.Length; t++)
            {
                Vector2 c = (coords[tris[t * 3]] + coords[tris[t * 3 + 1]] + coords[tris[t * 3 + 2]]) / 3f;
                if (float.IsNaN(c.x) || float.IsInfinity(c.x) || float.IsNaN(c.y) || float.IsInfinity(c.y)) continue;
                int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(c.x, 1f) * w), 0, w - 1);
                int y = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(c.y, 1f) * h), 0, h - 1);
                result[t] = pixels[y * w + x].r < 128;
            }
            return result;
        }

        void Commit()
        {
            if (s == null || selected == null) return;
            Undo.RecordObject(s, "lilMCR Sheer Hair UV selection");
            var set = new HashSet<int>();
            for (int t = 0; t < selected.Length; t++) if (selected[t]) set.Add(t);
            SelectionUtil.Store(s, slot, selected.Length, set);
            EditorUtility.SetDirty(s);
            SceneView.RepaintAll();
        }

        void Remember()
        {
            if (selected == null) return;
            if (history.Count >= 32) history.RemoveFirst();
            history.AddLast(new KeyValuePair<int, bool[]>(slot, (bool[])selected.Clone()));
        }

        void UndoStep()
        {
            var last = history.Last.Value;
            history.RemoveLast();
            if (last.Key != slot) { slot = last.Key; Reload(false); }
            if (selected == null || last.Value.Length != selected.Length) return;
            selected = last.Value;
            pickedCount = selected.Count(v => v);
            Commit();
        }

        void SetSelected(int t, bool value)
        {
            if (selected[t] == value) return;
            selected[t] = value;
            pickedCount += value ? 1 : -1;
        }

        void ChangeAll(int action)
        {
            Remember();
            for (int i = 0; i < selected.Length; i++) SetSelected(i, action == 0 || (action == 2 && !selected[i]));
            Commit();
        }

        //------------------------------------------------------------------------------------------
        // Brush

        void BuildPickGrid()
        {
            cells = new List<int>[GridSize * GridSize];
            for (int t = 0; t < selected.Length; t++)
            {
                if (!islandMembers.TryGetValue(islands[t], out var members)) islandMembers.Add(islands[t], members = new List<int>());
                members.Add(t);
                Vector2 a = uv[indices[3 * t]], b = uv[indices[3 * t + 1]], c = uv[indices[3 * t + 2]];
                float loX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), hiX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                float loY = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), hiY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                if (loX < -0.001f || hiX > 1.001f || loY < -0.001f || hiY > 1.001f) { broadTriangles.Add(t); continue; }
                int x0 = Mathf.Clamp((int)Math.Floor(loX * GridSize), 0, GridSize - 1), x1 = Mathf.Clamp((int)Math.Floor(hiX * GridSize), 0, GridSize - 1);
                int y0 = Mathf.Clamp((int)Math.Floor(loY * GridSize), 0, GridSize - 1), y1 = Mathf.Clamp((int)Math.Floor(hiY * GridSize), 0, GridSize - 1);
                if ((x1 - x0 + 1) * (y1 - y0 + 1) > 64) { broadTriangles.Add(t); continue; }
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
                {
                    int cell = y * GridSize + x;
                    if (cells[cell] == null) cells[cell] = new List<int>();
                    cells[cell].Add(t);
                }
            }
        }

        void PickTriangle(int t, Vector2 p, float r)
        {
            if (visitStamp[t] == stamp) return;
            visitStamp[t] = stamp;
            if (!TouchesCircle(p, r, uv[indices[3 * t]], uv[indices[3 * t + 1]], uv[indices[3 * t + 2]])) return;
            if (Mode == 0) SetSelected(t, !erase); else hitIslands.Add(islands[t]);
        }

        internal static bool TouchesCircle(Vector2 p, float r, Vector2 a, Vector2 b, Vector2 c)
        {
            if (Inside(p, a, b, c)) return true;
            float r2 = r * r;
            return SegmentDistSq(p, a, b) <= r2 || SegmentDistSq(p, b, c) <= r2 || SegmentDistSq(p, c, a) <= r2;
        }

        static float SegmentDistSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len = Vector2.Dot(ab, ab);
            float t = len > 0 ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len) : 0;
            return (a + ab * t - p).sqrMagnitude;
        }

        static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

        static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = Cross(b - a, c - a);
            if (Mathf.Abs(area) < 1e-12f) return false;
            float x = Cross(b - a, p - a), y = Cross(c - b, p - b), z = Cross(a - c, p - c);
            return area > 0 ? x >= -1e-8f && y >= -1e-8f && z >= -1e-8f : x <= 1e-8f && y <= 1e-8f && z <= 1e-8f;
        }

        void PaintAt(Vector2 p, float r)
        {
            hitIslands.Clear();
            if (++stamp == int.MaxValue) { stamp = 1; Array.Clear(visitStamp, 0, visitStamp.Length); }
            if (p.x + r >= 0 && p.x - r <= 1 && p.y + r >= 0 && p.y - r <= 1)
            {
                int x0 = Mathf.Clamp((int)Math.Floor((p.x - r) * GridSize), 0, GridSize - 1), x1 = Mathf.Clamp((int)Math.Floor((p.x + r) * GridSize), 0, GridSize - 1);
                int y0 = Mathf.Clamp((int)Math.Floor((p.y - r) * GridSize), 0, GridSize - 1), y1 = Mathf.Clamp((int)Math.Floor((p.y + r) * GridSize), 0, GridSize - 1);
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
                {
                    var list = cells[y * GridSize + x];
                    if (list != null) foreach (int t in list) PickTriangle(t, p, r);
                }
            }
            foreach (int t in broadTriangles) PickTriangle(t, p, r);
            if (Mode == 1) foreach (int island in hitIslands) foreach (int t in islandMembers[island]) SetSelected(t, !erase);
        }

        void PaintStroke(Vector2 p, float r)
        {
            if (hasLastPaint)
            {
                float step = Mathf.Max(r * 0.5f, 1e-4f);
                int n = Mathf.Min(Mathf.CeilToInt(Vector2.Distance(lastPaint, p) / step), 256);
                for (int i = 1; i < n; i++) PaintAt(Vector2.Lerp(lastPaint, p, (float)i / n), r);
            }
            PaintAt(p, r);
            lastPaint = p; hasLastPaint = true;
        }

        //------------------------------------------------------------------------------------------
        // Canvas

        static Vector2 ToScreen(Vector2 p, Rect r) { return new Vector2(r.x + p.x * r.width, r.yMax - p.y * r.height); }

        void UpdateScreenCache(Rect image)
        {
            if (!screenDirty && cachedImage == image) return;
            for (int i = 0; i < uv.Length; i++) screenUV[i] = ToScreen(uv[i], image);
            for (int t = 0; t < selected.Length; t++)
            {
                Vector3 a = screenUV[indices[t * 3]], b = screenUV[indices[t * 3 + 1]], c = screenUV[indices[t * 3 + 2]];
                int k = t * 6; lines[k] = a; lines[k + 1] = b; lines[k + 2] = b; lines[k + 3] = c; lines[k + 4] = c; lines[k + 5] = a;
            }
            cachedImage = image; screenDirty = false;
        }

        internal static Material OverlayMaterial()
        {
            if (overlayMat == null)
            {
                overlayMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                if (!reloadHooked)
                {
                    reloadHooked = true;
                    AssemblyReloadEvents.beforeAssemblyReload += CleanupOverlayMaterial;
                }
                overlayMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                overlayMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                overlayMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                overlayMat.SetInt("_ZWrite", 0);
                overlayMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            return overlayMat;
        }

        static bool ClipLineRect(ref Vector2 a, ref Vector2 b, float w, float h)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float t0 = 0f, t1 = 1f;
            if (!ClipTest(-dx, a.x, ref t0, ref t1)) return false;
            if (!ClipTest(dx, w - a.x, ref t0, ref t1)) return false;
            if (!ClipTest(-dy, a.y, ref t0, ref t1)) return false;
            if (!ClipTest(dy, h - a.y, ref t0, ref t1)) return false;
            if (t1 < 1f) b = new Vector2(a.x + t1 * dx, a.y + t1 * dy);
            if (t0 > 0f) a = new Vector2(a.x + t0 * dx, a.y + t0 * dy);
            return true;
        }

        static bool ClipTest(float p, float q, ref float t0, ref float t1)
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

        static bool IsInsideClipEdge(Vector2 p, int edge, float w, float h)
        {
            switch (edge)
            {
                case 0: return p.x >= 0f;
                case 1: return p.x <= w;
                case 2: return p.y >= 0f;
                default: return p.y <= h;
            }
        }

        static Vector2 IntersectClipEdge(Vector2 a, Vector2 b, int edge, float w, float h)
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

        static void EmitClippedTriangle(Vector2 v0, Vector2 v1, Vector2 v2, float w, float h, Vector2[] bufA, Vector2[] bufB)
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

        static void DrawClippedCircle(Vector2 center, float radius, float w, float h, int segments = 36)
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

        void DrawCanvas(Rect canvas)
        {
            // After a script reload the editor restores the plain arrays but not the pick grid: rebuild everything.
            if (selected != null && (cells == null || visitStamp == null || islands == null)) Reload(false);
            GUI.Box(canvas, GUIContent.none);
            GUI.BeginGroup(canvas);
            try
            {
                var ev = Event.current;
                float cw = canvas.width;
                float ch = canvas.height;
                float side = Mathf.Max(1, Mathf.Min(cw, ch) - 16) * zoom;
                var image = new Rect((cw - side) * 0.5f + pan.x, (ch - side) * 0.5f + pan.y, side, side);
                bool hovering = new Rect(0, 0, cw, ch).Contains(ev.mousePosition);
                if (ev.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(image, new Color(0.25f, 0.25f, 0.25f));
                    if (background != null) GUI.DrawTexture(image, background, ScaleMode.StretchToFill, false);
                    if (indices != null)
                    {
                        UpdateScreenCache(image);
                        Material mat = OverlayMaterial();
                        if (mat != null)
                        {
                            mat.SetPass(0);
                            if (pickedCount > 0)
                            {
                                GL.Begin(GL.TRIANGLES);
                                GL.Color(new Color(1, 0.55f, 0, 0.45f));
                                for (int t = 0; t < selected.Length; t++)
                                {
                                    if (!selected[t]) continue;
                                    Vector2 v0 = screenUV[indices[t * 3]], v1 = screenUV[indices[t * 3 + 1]], v2 = screenUV[indices[t * 3 + 2]];
                                    EmitClippedTriangle(v0, v1, v2, cw, ch, clipPolyA, clipPolyB);
                                }
                                GL.End();
                            }
                            if (showWire && lines != null)
                            {
                                GL.Begin(GL.LINES);
                                GL.Color(new Color(1, 0.15f, 0.15f, 0.85f));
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
                            if (hovering && !panning)
                            {
                                GL.Begin(GL.LINES);
                                GL.Color(erase && painting ? new Color(0.4f, 0.8f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.9f));
                                DrawClippedCircle(ev.mousePosition, BrushSize, cw, ch);
                                GL.End();
                            }
                        }
                    }
                }
                if (ev.type == EventType.MouseMove && hovering) Repaint();
                if (ev.type == EventType.KeyDown && hovering && (ev.keyCode == KeyCode.LeftBracket || ev.keyCode == KeyCode.RightBracket))
                {
                    BrushSize = BrushSize * (ev.keyCode == KeyCode.RightBracket ? 1.25f : 0.8f);
                    ev.Use(); Repaint();
                }
                if (ev.type == EventType.ScrollWheel && hovering)
                {
                    float next = Mathf.Clamp(zoom * Mathf.Pow(1.12f, -ev.delta.y), 0.25f, 16);
                    Vector2 center = new Vector2(canvas.width, canvas.height) * 0.5f;
                    pan = ev.mousePosition - center - (ev.mousePosition - center - pan) * (next / zoom);
                    zoom = next; screenDirty = true; ev.Use(); Repaint();
                }
                if (ev.type == EventType.MouseDown && hovering && ev.button == 2) { panning = true; ev.Use(); }
                if (ev.type == EventType.MouseDrag && panning) { pan += ev.delta; screenDirty = true; ev.Use(); Repaint(); }
                if (ev.type == EventType.MouseDown && hovering && ev.button == 0 && selected != null)
                { Remember(); painting = true; erase = ev.shift; hasLastPaint = false; }
                if (painting && hovering && (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag))
                {
                    var p = new Vector2((ev.mousePosition.x - image.x) / side, 1 - (ev.mousePosition.y - image.y) / side);
                    PaintStroke(p, BrushSize / side);
                    ev.Use(); Repaint();
                }
                if (ev.rawType == EventType.MouseUp && (painting || panning))
                {
                    if (painting) Commit();
                    painting = false; panning = false; hasLastPaint = false;
                }
            }
            finally { GUI.EndGroup(); }
        }
    }
}
