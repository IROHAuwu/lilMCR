using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public static class CCUI
    {
        static GUIStyle cardTitle, cardSub, chip, chipOn, seg, dropTitle, dropSub, statusStyle, swatchLabel, ticketTick;
        // Palette names: [selected, too long for the ticket].
        static readonly GUIStyle[,] ticketName = new GUIStyle[2, 2];
        static readonly GUIContent measured = new GUIContent();
        static bool skinPro;

        static bool Pro { get { return EditorGUIUtility.isProSkin; } }
        public static Color CardBg { get { return Pro ? new Color(1f, 1f, 1f, 0.035f) : new Color(0f, 0f, 0f, 0.035f); } }
        public static Color CardBorder { get { return Pro ? new Color(1f, 1f, 1f, 0.08f) : new Color(0f, 0f, 0f, 0.12f); } }
        public static Color Muted { get { return Pro ? new Color(1f, 1f, 1f, 0.55f) : new Color(0f, 0f, 0f, 0.55f); } }

        static void Init()
        {
            if(cardTitle != null && skinPro == Pro) return;
            skinPro = Pro;
            cardTitle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
            cardSub = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            cardSub.normal.textColor = Muted;
            chip = new GUIStyle(EditorStyles.miniButton) { fixedHeight = 20f, padding = new RectOffset(8, 8, 2, 2), margin = new RectOffset(2, 2, 2, 2) };
            chipOn = new GUIStyle(chip) { fontStyle = FontStyle.Bold };
            seg = new GUIStyle(EditorStyles.miniButtonMid) { fixedHeight = 24f, fontSize = 11 };
            dropTitle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            dropSub = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            dropSub.normal.textColor = Muted;
            statusStyle = new GUIStyle(EditorStyles.miniLabel) { richText = true, wordWrap = true };
            swatchLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
            swatchLabel.normal.textColor = Muted;
            ticketTick = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 10 };
            ticketTick.normal.textColor = new Color(0.2f, 0.2f, 0.25f);
            for(int bold = 0; bold < 2; bold++)
                for(int small = 0; small < 2; small++)
                {
                    var st = new GUIStyle(EditorStyles.centeredGreyMiniLabel);
                    if(bold == 1) st.fontStyle = FontStyle.Bold;
                    if(small == 1) st.fontSize = 8;
                    ticketName[bold, small] = st;
                }
        }

        public static void RoundRect(Rect r, Color c, float radius = 6f, float border = 0f)
        {
            if(Event.current.type != EventType.Repaint) return;
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, border, radius);
        }

        public static bool BeginCard(string title, string subtitle = null, bool? toggle = null, bool mainSwitch = false, Action headerExtra = null)
        {
            Init();
            Rect r = EditorGUILayout.BeginVertical(GUIStyle.none);
            if(Event.current.type == EventType.Repaint && r.height > 1f)
            {
                RoundRect(r, CardBg, 8f);
                RoundRect(r, CardBorder, 8f, 1f);
            }
            GUILayout.Space(6f);
            bool on = toggle ?? true;
            using(new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(10f);
                if(toggle.HasValue && mainSwitch)
                {
                    on = Switch(on, true);
                    GUILayout.Space(6f);
                    GUILayout.Label(title, cardTitle);
                    var st = new GUIStyle(EditorStyles.boldLabel);
                    st.normal.textColor = on ? new Color(0.45f, 0.85f, 0.55f) : Muted;
                    GUILayout.Label(on ? CCText.T("開啟") : CCText.T("關閉"), st, GUILayout.ExpandWidth(false));
                    if(headerExtra != null) { GUILayout.Space(6f); headerExtra(); }
                    GUILayout.FlexibleSpace();
                }
                else
                {
                    GUILayout.Label(title, cardTitle);
                    GUILayout.FlexibleSpace();
                    if(headerExtra != null) headerExtra();
                    if(toggle.HasValue) on = Switch(on);
                }
                GUILayout.Space(8f);
            }
            if(!string.IsNullOrEmpty(subtitle))
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(10f);
                    GUILayout.Label(subtitle, cardSub);
                    GUILayout.Space(8f);
                }
            }
            GUILayout.Space(2f);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(10f);
            EditorGUILayout.BeginVertical();
            return on;
        }

        public static void EndCard()
        {
            EditorGUILayout.EndVertical();
            GUILayout.Space(8f);
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(8f);
            EditorGUILayout.EndVertical();
            GUILayout.Space(6f);
        }

        public static bool Switch(bool on, bool large = false)
        {
            float w = large ? 46f : 34f, h = large ? 24f : 18f;
            Rect r = GUILayoutUtility.GetRect(w, h, GUILayout.Width(w), GUILayout.Height(h));
            r.y += 1f;
            if(Event.current.type == EventType.Repaint)
            {
                Color track = on ? new Color(0.45f, 0.8f, 0.55f) : (Pro ? new Color(1f, 1f, 1f, 0.18f) : new Color(0f, 0f, 0f, 0.2f));
                RoundRect(r, track, h * 0.5f);
                float k = h - 4f;
                Rect knob = new Rect(on ? r.xMax - k - 2f : r.x + 2f, r.y + 2f, k, k);
                RoundRect(knob, Color.white, k * 0.5f);
            }
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            if(GUI.Button(r, GUIContent.none, GUIStyle.none)) { on = !on; GUI.changed = true; }
            return on;
        }

        public static int Segmented(int value, string[] labels, float height = 24f)
        {
            Init();
            using(new EditorGUILayout.HorizontalScope())
            {
                for(int i = 0; i < labels.Length; i++)
                {
                    GUIStyle st = i == 0 ? EditorStyles.miniButtonLeft : i == labels.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                    st = new GUIStyle(st) { fixedHeight = height, fontStyle = i == value ? FontStyle.Bold : FontStyle.Normal };
                    Color old = GUI.backgroundColor;
                    if(i == value) GUI.backgroundColor = MacaronGUI.Accent;
                    if(GUILayout.Toggle(i == value, labels[i], st) && i != value) { value = i; GUI.changed = true; }
                    GUI.backgroundColor = old;
                }
            }
            return value;
        }

        public static int Chips(int value, string[] labels)
        {
            Init();
            float width = EditorGUIUtility.currentViewWidth - 60f;
            int i = 0;
            while(i < labels.Length)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    float used = 0f;
                    while(i < labels.Length)
                    {
                        GUIStyle st = i == value ? chipOn : chip;
                        float w = st.CalcSize(new GUIContent(labels[i])).x + 6f;
                        if(used > 0f && used + w > width) break;
                        Color old = GUI.backgroundColor;
                        if(i == value) GUI.backgroundColor = MacaronGUI.Accent;
                        if(GUILayout.Button(labels[i], st, GUILayout.Width(w)) && i != value) { value = i; GUI.changed = true; }
                        GUI.backgroundColor = old;
                        used += w + 4f;
                        i++;
                    }
                    GUILayout.FlexibleSpace();
                }
            }
            return value;
        }

        public static float Slider(GUIContent label, float value, float min, float max, float def)
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                value = EditorGUILayout.Slider(label, value, min, max);
                bool changed = Mathf.Abs(value - def) > 1e-4f;
                using(new EditorGUI.DisabledScope(!changed))
                {
                    if(GUILayout.Button(new GUIContent("↺", CCText.T("還原預設值")), EditorStyles.miniButton, GUILayout.Width(26f))) { value = def; GUI.changed = true; GUI.FocusControl(null); }
                }
            }
            return value;
        }

        public static float EndsSlider(GUIContent label, float value, float min, float max, float def, string leftEnd, string rightEnd)
        {
            Init();
            value = Slider(label, value, min, max, def);
            Rect r = GUILayoutUtility.GetRect(10f, 11f, GUILayout.ExpandWidth(true));
            if(Event.current.type == EventType.Repaint)
            {
                float x0 = r.x + EditorGUIUtility.labelWidth + 2f;
                float x1 = r.xMax - 26f - 4f - 54f;
                var l = new GUIStyle(cardSub) { alignment = TextAnchor.UpperLeft, fontSize = 9, wordWrap = false };
                var rr = new GUIStyle(l) { alignment = TextAnchor.UpperRight };
                GUI.Label(new Rect(x0, r.y - 2f, Mathf.Max(10f, x1 - x0), 12f), leftEnd, l);
                GUI.Label(new Rect(x0, r.y - 2f, Mathf.Max(10f, x1 - x0), 12f), rightEnd, rr);
            }
            return value;
        }

        public static int ChoiceRow(GUIContent label, int value, string[] choices)
        {
            Init();
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                for(int i = 0; i < choices.Length; i++)
                {
                    GUIStyle st = choices.Length == 1 ? EditorStyles.miniButton
                                : i == 0 ? EditorStyles.miniButtonLeft : i == choices.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                    st = new GUIStyle(st) { fixedHeight = 20f, fontStyle = i == value ? FontStyle.Bold : FontStyle.Normal };
                    Color old = GUI.backgroundColor;
                    if(i == value) GUI.backgroundColor = MacaronGUI.Accent;
                    if(GUILayout.Toggle(i == value, choices[i], st) && i != value) { value = i; GUI.changed = true; }
                    GUI.backgroundColor = old;
                }
            }
            return value;
        }

        public static void SubHeading(string text)
        {
            Init();
            GUILayout.Space(2f);
            var st = new GUIStyle(EditorStyles.miniBoldLabel);
            st.normal.textColor = Muted;
            GUILayout.Label(text, st);
        }

        public static readonly float[] RoleShare4 = { 0.46f, 0.26f, 0.16f, 0.12f };
        public static readonly float[] RoleShare3 = { 0.56f, 0.27f, 0.17f };

        public static void RoundRectCorners(Rect r, Color c, Vector4 radii)
        {
            if(Event.current.type != EventType.Repaint) return;
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, Vector4.zero, radii);
        }

        public static bool PaletteTicket(Rect r, IList<Color> colors, float[] share, string name, bool selected)
        {
            Init();
            Rect band = new Rect(r.x + 3f, r.y + 3f, r.width - 6f, 22f);
            bool hover = r.Contains(Event.current.mousePosition);
            if(Event.current.type == EventType.Repaint)
            {
                if(selected) RoundRect(new Rect(r.x, r.y, r.width, 28f), MacaronGUI.Accent, 8f);
                else if(hover) RoundRect(new Rect(r.x, r.y, r.width, 28f), CardBorder, 8f);
                float x = band.x;
                int n = Mathf.Min(colors.Count, share.Length);
                for(int k = 0; k < n; k++)
                {
                    float w = k == n - 1 ? band.xMax - x : band.width * share[k];
                    var radii = new Vector4(k == 0 ? 6f : 0f, k == n - 1 ? 6f : 0f, k == n - 1 ? 6f : 0f, k == 0 ? 6f : 0f);
                    RoundRectCorners(new Rect(x, band.y, w, band.height), colors[k], radii);
                    x += w;
                }
                if(selected)
                {
                    Rect dot = new Rect(band.x + 3f, band.y + 3f, 14f, 14f);
                    RoundRect(dot, Color.white, 7f);
                    GUI.Label(dot, "✓", ticketTick);
                }
            }
            int on = selected ? 1 : 0;
            measured.text = name;
            GUIStyle nameStyle = ticketName[on, ticketName[on, 0].CalcSize(measured).x > r.width ? 1 : 0];
            GUI.Label(new Rect(r.x, r.y + 28f, r.width, 15f), name, nameStyle);
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            return GUI.Button(r, new GUIContent("", name), GUIStyle.none);
        }

        public static void BeforeAfter(Color before, Color after, float share, string tooltip)
        {
            Init();
            Rect r = GUILayoutUtility.GetRect(64f, 20f, GUILayout.Width(64f), GUILayout.Height(20f));
            if(Event.current.type == EventType.Repaint)
            {
                Rect pill = new Rect(r.x, r.y + 1f, r.width, 14f);
                float half = pill.width * 0.5f;
                RoundRectCorners(new Rect(pill.x, pill.y, half, pill.height), before, new Vector4(7f, 0f, 0f, 7f));
                RoundRectCorners(new Rect(pill.x + half, pill.y, half, pill.height), after, new Vector4(0f, 7f, 7f, 0f));
                RoundRect(pill, CardBorder, 7f, 1f);
                Rect bar = new Rect(r.x, r.y + 17f, r.width, 2f);
                EditorGUI.DrawRect(bar, CardBorder);
                EditorGUI.DrawRect(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(share), bar.height), MacaronGUI.Accent);
            }
            GUI.Label(r, new GUIContent("", tooltip));
        }

        public static void PaletteStrip(string[] labels, Func<int, Color> get, Action<int, Color> set, string[] tips = null)
        {
            Init();
            // Laid out by hand: a layout ColorField asks for more than 200 px, so four of them never fit in the window.
            Rect row = GUILayoutUtility.GetRect(10f, 42f, GUILayout.ExpandWidth(true));
            float cell = (row.width + 4f) / labels.Length;
            for(int i = 0; i < labels.Length; i++)
            {
                float x = row.x + cell * i;
                GUI.Label(new Rect(x, row.y, cell - 4f, 14f), new GUIContent(labels[i], tips != null && i < tips.Length ? tips[i] : null), EditorStyles.centeredGreyMiniLabel);
                Color c = get(i);
                Color n = EditorGUI.ColorField(new Rect(x, row.y + 16f, cell - 4f, 24f), GUIContent.none, c, true, false, false);
                if(n != c) set(i, n);
            }
        }

        public static void FramedSwatches(IList<Color> colors, Color current, Action<Color> set, float size = 22f)
        {
            if(colors == null || colors.Count == 0) return;
            float avail = Mathf.Max(EditorGUIUtility.currentViewWidth - EditorGUIUtility.labelWidth - 60f, 120f);
            float step = size * 1.6f + 6f;
            int perRow = Mathf.Max(1, Mathf.FloorToInt(avail / step));
            using(new EditorGUILayout.VerticalScope())
            {
                for(int start = 0; start < colors.Count; start += perRow)
                {
                    Rect row = GUILayoutUtility.GetRect(10f, size + 4f, GUILayout.ExpandWidth(true));
                    for(int k = 0; k < perRow && start + k < colors.Count; k++)
                    {
                        int i = start + k;
                        Rect r = new Rect(row.x + step * k + 2f, row.y + 2f, step - 6f, size);
                        bool sel = ColorClose(colors[i], current);
                        if(Event.current.type == EventType.Repaint)
                        {
                            EditorGUI.DrawRect(r, colors[i]);
                            Color border = sel ? MacaronGUI.Accent : new Color(0f, 0f, 0f, 0.45f);
                            float t = sel ? 2f : 1f;
                            EditorGUI.DrawRect(new Rect(r.x - t, r.y - t, r.width + 2f * t, t), border);
                            EditorGUI.DrawRect(new Rect(r.x - t, r.yMax, r.width + 2f * t, t), border);
                            EditorGUI.DrawRect(new Rect(r.x - t, r.y, t, r.height), border);
                            EditorGUI.DrawRect(new Rect(r.xMax, r.y, t, r.height), border);
                        }
                        EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                        if(GUI.Button(r, new GUIContent("", CCMath.Hex(colors[i])), GUIStyle.none)) { set(colors[i]); GUI.changed = true; }
                    }
                }
            }
        }

        public static void Divider()
        {
            GUILayout.Space(6f);
            Rect r = GUILayoutUtility.GetRect(10f, 1f, GUILayout.ExpandWidth(true));
            if(Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, CardBorder);
            GUILayout.Space(4f);
        }

        public static void Swatches(IList<Color> colors, Color current, Action<Color> set, IList<string> tips = null, float size = 22f)
        {
            if(colors == null || colors.Count == 0) return;
            Rect row = GUILayoutUtility.GetRect(10f, size + 4f, GUILayout.ExpandWidth(true));
            float step = Mathf.Min(size + 6f, row.width / colors.Count);
            for(int i = 0; i < colors.Count; i++)
            {
                Rect r = new Rect(row.x + step * i + 2f, row.y + 2f, step - 4f, size);
                bool sel = ColorClose(colors[i], current);
                if(sel) RoundRect(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), MacaronGUI.Accent, 7f);
                RoundRect(r, colors[i], 5f);
                RoundRect(r, CardBorder, 5f, 1f);
                EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                string tip = tips != null && i < tips.Count ? tips[i] : CCMath.Hex(colors[i]);
                if(GUI.Button(r, new GUIContent("", tip), GUIStyle.none)) { set(colors[i]); GUI.changed = true; }
            }
        }

        static bool ColorClose(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.004f && Mathf.Abs(a.g - b.g) < 0.004f && Mathf.Abs(a.b - b.b) < 0.004f;
        }

        public static void RowLabel(string label, float width = 92f)
        {
            Init();
            GUILayout.Label(label, cardSub, GUILayout.Width(width), GUILayout.Height(22f));
        }

        public static bool LabeledSwitch(string label, bool on, string tooltip = null)
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                on = Switch(on);
                GUILayout.Space(4f);
                GUILayout.Label(new GUIContent(label, tooltip), GUILayout.Height(20f));
            }
            return on;
        }

        public static Color ColorBox(Color c, float width = 0f)
        {
            return width > 0f
                ? EditorGUILayout.ColorField(GUIContent.none, c, true, false, false, GUILayout.Width(width), GUILayout.Height(22f))
                : EditorGUILayout.ColorField(GUIContent.none, c, true, false, false, GUILayout.Height(22f));
        }

        public static GameObject DropZone(string title, string subtitle)
        {
            Init();
            Rect r = GUILayoutUtility.GetRect(10f, 130f, GUILayout.ExpandWidth(true));
            Event e = Event.current;
            bool hover = r.Contains(e.mousePosition) && DragAndDrop.objectReferences.Length > 0;
            if(e.type == EventType.Repaint)
            {
                RoundRect(r, hover ? new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.25f) : CardBg, 10f);
                RoundRect(r, hover ? MacaronGUI.Accent : CardBorder, 10f, 2f);
            }
            GUI.Label(new Rect(r.x + 10f, r.y + 34f, r.width - 20f, 26f), title, dropTitle);
            GUI.Label(new Rect(r.x + 10f, r.y + 64f, r.width - 20f, 40f), subtitle, dropSub);
            if(!r.Contains(e.mousePosition)) return null;
            if(e.type == EventType.DragUpdated)
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                e.Use();
            }
            else if(e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                e.Use();
                foreach(var o in DragAndDrop.objectReferences)
                {
                    var go = o as GameObject;
                    if(go != null && !EditorUtility.IsPersistent(go)) return go;
                }
            }
            return null;
        }

        public static bool ImageDrop(Rect r, string text, out Texture2D tex, out string filePath)
        {
            Init();
            tex = null; filePath = null;
            Event e = Event.current;
            bool hover = r.Contains(e.mousePosition) && (DragAndDrop.objectReferences.Length > 0 || DragAndDrop.paths.Length > 0);
            if(e.type == EventType.Repaint)
            {
                RoundRect(r, hover ? new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.2f) : CardBg, 8f);
                RoundRect(r, hover ? MacaronGUI.Accent : CardBorder, 8f, 1f);
            }
            GUI.Label(r, text, dropSub);
            if(!r.Contains(e.mousePosition)) return false;
            if(e.type == EventType.DragUpdated) { DragAndDrop.visualMode = DragAndDropVisualMode.Copy; e.Use(); }
            else if(e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                e.Use();
                foreach(var o in DragAndDrop.objectReferences)
                    if(o is Texture2D) { tex = (Texture2D)o; return true; }
                foreach(string p in DragAndDrop.paths)
                {
                    string ext = System.IO.Path.GetExtension(p).ToLowerInvariant();
                    if(ext == ".png" || ext == ".jpg" || ext == ".jpeg") { filePath = p; return true; }
                }
            }
            return false;
        }

        public static void Status(Color dot, string text)
        {
            Init();
            using(new EditorGUILayout.HorizontalScope())
            {
                Rect d = GUILayoutUtility.GetRect(10f, 16f, GUILayout.Width(10f));
                RoundRect(new Rect(d.x + 1f, d.y + 4f, 8f, 8f), dot, 4f);
                GUILayout.Label(text, statusStyle);
            }
        }

        public static void HoldToCompare(GUIContent content, float width)
        {
            Rect r = GUILayoutUtility.GetRect(content, EditorStyles.miniButton, GUILayout.Width(width), GUILayout.Height(20f));
            Event e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            switch(e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if(r.Contains(e.mousePosition) && e.button == 0)
                    {
                        GUIUtility.hotControl = id;
                        CCPreview.Suspend();
                        SceneView.RepaintAll();
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if(GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        CCPreview.Resume();
                        SceneView.RepaintAll();
                        e.Use();
                    }
                    break;
                case EventType.Repaint:
                    EditorStyles.miniButton.Draw(r, content, id, GUIUtility.hotControl == id, r.Contains(e.mousePosition));
                    break;
            }
        }
    }
}
