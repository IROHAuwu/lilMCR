using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.EyeAOCap
{
    /// <summary>
    /// Manual eye openings for Eye AO Guard: the face's UV layout with the holes of its UV islands outlined. Clicking
    /// inside a hole (the eye openings in the skin) picks it; its outline becomes the lid. Mirrored eyes usually share
    /// one place in UV, so one click picks both. Same look as the Mask Generator / Sheer Hair UV windows.
    /// </summary>
    internal sealed class EyeCapUvWindow : EditorWindow
    {
        [SerializeField] MacaronEyeAOCap comp;
        [SerializeField] int sub = -1;
        Mesh loadedMesh;
        Vector2[] uv;
        int[] tris;
        Vector4 st = new Vector4(1, 1, 0, 0);
        Texture tex;
        List<EyeCapBuilder.UvHole> holes = new List<EyeCapBuilder.UvHole>();
        List<List<EyeCapBuilder.Tri>> fills = new List<List<EyeCapBuilder.Tri>>();
        HashSet<int> hover = new HashSet<int>();
        float zoom = 1f;
        Vector2 pan;
        static Material lineMat;
        bool showWire;
        readonly Vector2[] clipA = new Vector2[12], clipB = new Vector2[12];

        public static void Open(MacaronEyeAOCap c)
        {
            var w = GetWindow<EyeCapUvWindow>(true, EyeCapText.T("眼洞的 UV 選取"));
            w.minSize = new Vector2(520, 560);
            w.comp = c;
            w.sub = -1;
            w.Load();
            w.Show();
        }

        void OnEnable()
        {
            titleContent = new GUIContent(EyeCapText.T("眼洞的 UV 選取"));    // also after a script reload
            MacaronUndoHelper.Subscribe(OnUndo);
            AssemblyReloadEvents.beforeAssemblyReload -= DisposeLineMat;
            AssemblyReloadEvents.beforeAssemblyReload += DisposeLineMat;
        }
        void OnDisable()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= DisposeLineMat;
            MacaronUndoHelper.Unsubscribe(OnUndo);
            DisposeLineMat();
        }
        static void DisposeLineMat()
        {
            if (lineMat != null)
            {
                UnityEngine.Object.DestroyImmediate(lineMat);
                lineMat = null;
            }
        }
        void OnUndo()
        {
            if (loadedMesh != FaceMesh)
            {
                loadedMesh = null;
                tris = null;
                uv = null;
                tex = null;
                holes.Clear();
                fills.Clear();
                hover.Clear();
            }
            Repaint();
            SceneView.RepaintAll();
        }

        internal bool InvalidateCacheFor(Renderer sourceRenderer)
        {
            if (sourceRenderer != null && (comp == null || comp.sourceRenderer != sourceRenderer))
                return false;
            loadedMesh = null;
            tris = null;
            uv = null;
            tex = null;
            holes.Clear();
            fills.Clear();
            hover.Clear();
            Repaint();
            return true;
        }

        Mesh FaceMesh => comp != null && comp.sourceRenderer != null ? comp.sourceRenderer.sharedMesh : null;

        void Load()
        {
            holes.Clear(); fills.Clear(); hover.Clear(); tex = null; tris = null; uv = null; loadedMesh = null;
            var mesh = FaceMesh;
            if (mesh == null || mesh.subMeshCount <= 0) return;
            loadedMesh = mesh;
            if (sub < 0)
            {
                // Start on the sub mesh of the first picked hole, else the one with the most holes.
                sub = 0;
                if (comp.manualHoles != null && comp.manualHoles.Count > 0) sub = comp.manualHoles[0] >> 24;
                else
                {
                    int best = -1;
                    for (int s = 0; s < mesh.subMeshCount; s++) { int c = EyeCapBuilder.UvHoles(mesh, s).Count; if (c > best) { best = c; sub = s; } }
                }
            }
            sub = Mathf.Clamp(sub, 0, mesh.subMeshCount - 1);
            var list = new List<Vector2>(); mesh.GetUVs(0, list); uv = list.ToArray();
            tris = mesh.GetTopology(sub) == MeshTopology.Triangles ? mesh.GetTriangles(sub) : Array.Empty<int>();
            holes = EyeCapBuilder.UvHoles(mesh, sub);
            foreach (var h in holes) fills.Add(EyeCapBuilder.EarClip(h.uv));
            var mats = comp.sourceRenderer.sharedMaterials;
            var mat = sub < mats.Length ? mats[sub] : null;
            tex = mat != null && mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
            st = mat != null && mat.HasProperty("_MainTex")
                ? new Vector4(mat.GetTextureScale("_MainTex").x, mat.GetTextureScale("_MainTex").y, mat.GetTextureOffset("_MainTex").x, mat.GetTextureOffset("_MainTex").y)
                : new Vector4(1, 1, 0, 0);
        }

        bool IsPicked(int h)
        {
            foreach (int v in holes[h].vertices) if (comp.manualHoles.Contains(EyeCapBuilder.HoleKey(sub, v))) return true;
            return false;
        }

        HashSet<int> HolesAt(Rect canvas, Vector2 mouse)
        {
            var set = new HashSet<int>();
            for (int h = 0; h < holes.Count; h++)
            {
                var poly = holes[h].uv;
                bool inside = false;
                for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                {
                    var a = ToCanvas(canvas, poly[i]); var b = ToCanvas(canvas, poly[j]);
                    if ((a.y > mouse.y) != (b.y > mouse.y) && mouse.x < (b.x - a.x) * (mouse.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
                }
                if (inside) set.Add(h);
            }
            return set;
        }

        void Toggle(HashSet<int> hit)
        {
            var mesh = FaceMesh;
            Undo.RecordObject(comp, "lilMCR Eye AO Guard");
            bool on = false;
            foreach (int h in hit) if (IsPicked(h)) on = true;
            foreach (int h in hit)
            {
                comp.manualHoles.RemoveAll(k => (k >> 24) == sub && Array.IndexOf(holes[h].vertices, k & 0xffffff) >= 0);
                if (!on) comp.manualHoles.Add(EyeCapBuilder.HoleKey(sub, holes[h].vertices[0]));
            }
            comp.manualVertexCount = mesh.vertexCount;
            EditorUtility.SetDirty(comp);
            SceneView.RepaintAll();
            Repaint();
        }

        void OnGUI()
        {
            ML.LanguagePopup();
            if (comp == null || FaceMesh == null) { EditorGUILayout.HelpBox(EyeCapText.T("請指定臉部的 Skinned Mesh Renderer。"), MessageType.Info); return; }
            if (FaceMesh.subMeshCount <= 0) return;
            if (tris == null || loadedMesh != FaceMesh) Load();
            EditorGUILayout.HelpBox(EyeCapText.T("點一下皮膚 UV 上的眼洞（白框）就會選取（橘色 = 已選）。左右眼共用 UV 時一次會選到兩隻。洞的外框就是蓋子的形狀，Scene 中以綠色顯示。滾輪縮放、中鍵拖曳移動。"), MessageType.None);
            var mats = comp.sourceRenderer.sharedMaterials;
            var names = new string[FaceMesh.subMeshCount];
            for (int i = 0; i < names.Length; i++) names[i] = i + ": " + (i < mats.Length && mats[i] != null ? mats[i].name : "None");
            int s = EditorGUILayout.Popup(EyeCapText.T("材質"), sub, names);
            if (s != sub) { sub = s; Load(); }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(EyeCapText.T("清除")))
                {
                    Undo.RecordObject(comp, "lilMCR Eye AO Guard");
                    comp.manualHoles.Clear();
                    EditorUtility.SetDirty(comp);
                    SceneView.RepaintAll();
                }
                if (GUILayout.Button(EyeCapText.T("重設檢視"))) { zoom = 1f; pan = Vector2.zero; }
                showWire = GUILayout.Toggle(showWire, EyeCapText.T("網格線"), "Button", GUILayout.Width(70));
            }
            EditorGUILayout.LabelField(EyeCapText.F("已選 {0} 個眼洞（這個材質有 {1} 個洞）", comp.manualHoles.Count, holes.Count), EditorStyles.miniLabel);
            if (holes.Count == 0) EditorGUILayout.HelpBox(EyeCapText.T("這個材質的 UV 上沒有洞。請切換到皮膚的材質。"), MessageType.Warning);

            Rect area = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float size = Mathf.Min(area.width, area.height) * zoom;
            var canvas = new Rect(area.x + (area.width - size) * 0.5f + pan.x, area.y + (area.height - size) * 0.5f + pan.y, size, size);
            var e = Event.current;
            if (area.Contains(e.mousePosition))
            {
                if (e.type == EventType.ScrollWheel) { float z = Mathf.Clamp(zoom * (e.delta.y > 0 ? 0.9f : 1.1f), 0.5f, 16f); pan *= z / zoom; zoom = z; e.Use(); }
                if (e.type == EventType.MouseDrag && e.button == 2) { pan += e.delta; e.Use(); }
                if (e.type == EventType.MouseMove)
                {
                    var h = HolesAt(canvas, e.mousePosition);
                    if (!h.SetEquals(hover)) { hover = h; Repaint(); }
                }
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    var hit = HolesAt(canvas, e.mousePosition);
                    if (hit.Count > 0) Toggle(hit);
                    e.Use();
                }
            }
            if (e.type != EventType.Repaint) return;
            GUI.BeginGroup(area);
            try
            {
                var local = new Rect(canvas.x - area.x, canvas.y - area.y, canvas.width, canvas.height);
                EditorGUI.DrawRect(new Rect(0, 0, area.width, area.height), new Color(0.25f, 0.25f, 0.25f));
                if (tex != null) GUI.DrawTexture(local, tex, ScaleMode.StretchToFill, false);
                DrawHoles(local, area.width, area.height);
            }
            finally { GUI.EndGroup(); }
        }

        void DrawHoles(Rect canvas, float w, float h)
        {
            if (lineMat == null)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (shader == null) return;
                lineMat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                lineMat.SetInt("_Cull", 0);
                lineMat.SetInt("_ZWrite", 0);
                lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            lineMat.SetPass(0);
            GL.PushMatrix();
            if (showWire && tris != null && uv != null && uv.Length > 0)
            {
                GL.Begin(GL.LINES);
                GL.Color(new Color(1f, 0.15f, 0.15f, 0.5f));
                for (int i = 0; i + 2 < tris.Length; i += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int ia = tris[i + k], ib = tris[i + (k + 1) % 3];
                        if ((uint)ia >= (uint)uv.Length || (uint)ib >= (uint)uv.Length) continue;
                        var p = ToCanvas(canvas, uv[ia]); var q = ToCanvas(canvas, uv[ib]);
                        if (ClipLine(ref p, ref q, w, h)) { GL.Vertex3(p.x, p.y, 0); GL.Vertex3(q.x, q.y, 0); }
                    }
                GL.End();
            }
            // Orange = picked, white = under the cursor (the colors of the other lilMCR UV windows).
            GL.Begin(GL.TRIANGLES);
            for (int k = 0; k < holes.Count; k++)
            {
                bool on = IsPicked(k), hot = hover.Contains(k);
                if (!on && !hot) continue;
                GL.Color(on ? new Color(1f, 0.55f, 0f, hot ? 0.6f : 0.45f) : new Color(1f, 1f, 1f, 0.3f));
                var poly = holes[k].uv;
                foreach (var t in fills[k]) EmitTriangle(ToCanvas(canvas, poly[t.a]), ToCanvas(canvas, poly[t.b]), ToCanvas(canvas, poly[t.c]), w, h);
            }
            GL.End();
            GL.Begin(GL.LINES);
            for (int k = 0; k < holes.Count; k++)
            {
                bool on = IsPicked(k);
                GL.Color(on ? new Color(1f, 0.55f, 0f, 1f) : new Color(1f, 1f, 1f, 0.9f));
                var poly = holes[k].uv;
                for (int i = 0; i < poly.Length; i++)
                {
                    var p = ToCanvas(canvas, poly[i]); var q = ToCanvas(canvas, poly[(i + 1) % poly.Length]);
                    if (ClipLine(ref p, ref q, w, h)) { GL.Vertex3(p.x, p.y, 0); GL.Vertex3(q.x, q.y, 0); }
                }
            }
            GL.End();
            GL.PopMatrix();
        }

        Vector2 ToCanvas(Rect canvas, Vector2 u)
        {
            var p = new Vector2(u.x * st.x + st.z, u.y * st.y + st.w);
            p.x -= Mathf.Floor(p.x); p.y -= Mathf.Floor(p.y);
            return new Vector2(canvas.x + p.x * canvas.width, canvas.y + (1f - p.y) * canvas.height);
        }

        void EmitTriangle(Vector2 a, Vector2 b, Vector2 c, float w, float h)
        {
            float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            float minY = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), maxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            if (maxX < 0f || minX > w || maxY < 0f || minY > h) return;
            if (minX >= 0f && maxX <= w && minY >= 0f && maxY <= h)
            {
                GL.Vertex3(a.x, a.y, 0); GL.Vertex3(b.x, b.y, 0); GL.Vertex3(c.x, c.y, 0);
                return;
            }
            // Sutherland-Hodgman against the four canvas sides.
            clipA[0] = a; clipA[1] = b; clipA[2] = c;
            int n = 3;
            for (int side = 0; side < 4 && n > 0; side++)
            {
                var src = (side & 1) == 0 ? clipA : clipB;
                var dst = (side & 1) == 0 ? clipB : clipA;
                int m = 0;
                var prev = src[n - 1];
                bool prevIn = Inside(prev, side, w, h);
                for (int i = 0; i < n; i++)
                {
                    var cur = src[i];
                    bool curIn = Inside(cur, side, w, h);
                    if (curIn != prevIn) dst[m++] = Cross(prev, cur, side, w, h);
                    if (curIn) dst[m++] = cur;
                    prev = cur; prevIn = curIn;
                }
                n = m;
            }
            for (int i = 1; i + 1 < n; i++)
            {
                GL.Vertex3(clipA[0].x, clipA[0].y, 0); GL.Vertex3(clipA[i].x, clipA[i].y, 0); GL.Vertex3(clipA[i + 1].x, clipA[i + 1].y, 0);
            }
        }

        static bool Inside(Vector2 p, int side, float w, float h)
        {
            switch (side) { case 0: return p.x >= 0f; case 1: return p.x <= w; case 2: return p.y >= 0f; default: return p.y <= h; }
        }

        static Vector2 Cross(Vector2 a, Vector2 b, int side, float w, float h)
        {
            float t;
            switch (side)
            {
                case 0: t = -a.x / (b.x - a.x); return new Vector2(0f, a.y + t * (b.y - a.y));
                case 1: t = (w - a.x) / (b.x - a.x); return new Vector2(w, a.y + t * (b.y - a.y));
                case 2: t = -a.y / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), 0f);
                default: t = (h - a.y) / (b.y - a.y); return new Vector2(a.x + t * (b.x - a.x), h);
            }
        }

        static bool ClipLine(ref Vector2 a, ref Vector2 b, float w, float h)
        {
            float dx = b.x - a.x, dy = b.y - a.y, t0 = 0f, t1 = 1f;
            bool Test(float p, float q)
            {
                if (Mathf.Abs(p) < 1e-8f) return q >= 0f;
                float r = q / p;
                if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
                return true;
            }
            if (!Test(-dx, a.x) || !Test(dx, w - a.x) || !Test(-dy, a.y) || !Test(dy, h - a.y)) return false;
            var na = new Vector2(a.x + t0 * dx, a.y + t0 * dy);
            b = new Vector2(a.x + t1 * dx, a.y + t1 * dy);
            a = na;
            return true;
        }
    }
}
