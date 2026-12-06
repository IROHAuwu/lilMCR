using System;
using System.Collections.Generic;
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
        static Material overlayMat;
        static bool reloadHooked;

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

        void OnEnable() { current = this; wantsMouseMove = true; Undo.undoRedoPerformed += OnUndo; }
        void OnDisable() { if (current == this) current = null; Undo.undoRedoPerformed -= OnUndo; SceneView.RepaintAll(); }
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
            slot = Mathf.Clamp(slot, 0, mesh.subMeshCount - 1);
            var mats = s.face.sharedMaterials;
            material = slot < mats.Length ? mats[slot] : null;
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

        void DrawCanvas(Rect canvas)
        {
            // After a script reload the editor restores the plain arrays but not the pick grid: rebuild everything.
            if (selected != null && (cells == null || visitStamp == null || islands == null)) Reload(false);
            GUI.Box(canvas, GUIContent.none);
            GUI.BeginGroup(canvas);
            try
            {
                var ev = Event.current;
                float side = Mathf.Max(1, Mathf.Min(canvas.width, canvas.height) - 16) * zoom;
                var image = new Rect((canvas.width - side) * 0.5f + pan.x, (canvas.height - side) * 0.5f + pan.y, side, side);
                bool hovering = new Rect(0, 0, canvas.width, canvas.height).Contains(ev.mousePosition);
                if (ev.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(image, new Color(0.25f, 0.25f, 0.25f));
                    if (background != null) GUI.DrawTexture(image, background, ScaleMode.StretchToFill, false);
                    if (indices != null)
                    {
                        UpdateScreenCache(image);
                        if (pickedCount > 0)
                        {
                            OverlayMaterial().SetPass(0);
                            GL.Begin(GL.TRIANGLES);
                            GL.Color(new Color(1, 0.55f, 0, 0.45f));
                            for (int t = 0; t < selected.Length; t++)
                            {
                                if (!selected[t]) continue;
                                Vector3 v0 = screenUV[indices[t * 3]], v1 = screenUV[indices[t * 3 + 1]], v2 = screenUV[indices[t * 3 + 2]];
                                GL.Vertex3(v0.x, v0.y, 0f); GL.Vertex3(v1.x, v1.y, 0f); GL.Vertex3(v2.x, v2.y, 0f);
                            }
                            GL.End();
                        }
                        Handles.BeginGUI();
                        Color old = Handles.color;
                        try
                        {
                            if (showWire) { Handles.color = new Color(1, 0.15f, 0.15f, 0.85f); Handles.DrawLines(lines); }
                            if (hovering && !panning)
                            {
                                Handles.color = erase && painting ? new Color(0.4f, 0.8f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.9f);
                                Handles.DrawWireDisc(ev.mousePosition, Vector3.forward, BrushSize);
                            }
                        }
                        finally { Handles.color = old; Handles.EndGUI(); }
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
