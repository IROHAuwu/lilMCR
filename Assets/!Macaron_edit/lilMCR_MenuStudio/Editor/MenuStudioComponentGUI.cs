using System;
using System.Collections.Generic;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace lilMCR.MenuStudio
{
    /// <summary>IMGUI editors for Menu Studio's own components (used in the window and in the Inspector).</summary>
    internal static class MSComponentGUI
    {
        const string UndoName = "lilMCR Menu Studio";
        static readonly string[] KindNames = { "物件開關", "形態鍵", "材質數值", "材質顏色", "位置", "旋轉", "縮放" };

        static string[] Kinds()
        {
            var a = new string[KindNames.Length];
            for (int i = 0; i < a.Length; i++) a[i] = MSText.T(KindNames[i]);
            return a;
        }

        /// <summary>Target, what is driven, and the property (blend shape / material property popups).</summary>
        static bool DriveHeader(MSDrive d, out bool remove)
        {
            remove = false;
            bool changed = false;
            using (new EditorGUILayout.HorizontalScope())
            {
                var t = (GameObject)EditorGUILayout.ObjectField(d.target, typeof(GameObject), true);
                if (t != d.target) { d.target = t; changed = true; }
                var k = (MSDriveKind)EditorGUILayout.Popup((int)d.kind, Kinds(), GUILayout.Width(90));
                if (k != d.kind) { d.kind = k; changed = true; }
                if (GUILayout.Button("×", GUILayout.Width(22))) remove = true;
            }
            if (d.kind == MSDriveKind.BlendShape)
            {
                var smr = d.target != null ? d.target.GetComponent<SkinnedMeshRenderer>() : null;
                if (smr != null && smr.sharedMesh != null)
                {
                    var names = new string[smr.sharedMesh.blendShapeCount];
                    for (int i = 0; i < names.Length; i++) names[i] = smr.sharedMesh.GetBlendShapeName(i);
                    int cur = Array.IndexOf(names, d.property);
                    int next = EditorGUILayout.Popup(MSText.T("形態鍵"), cur, names);
                    if (next != cur && next >= 0) { d.property = names[next]; changed = true; }
                }
                else EditorGUILayout.HelpBox(MSText.T("目標要有 Skinned Mesh Renderer。"), MessageType.None);
            }
            else if (d.kind == MSDriveKind.MaterialFloat || d.kind == MSDriveKind.MaterialColor)
            {
                var r = d.target != null ? d.target.GetComponent<Renderer>() : null;
                var m = r != null ? r.sharedMaterial : null;
                if (m != null && m.shader != null)
                {
                    var names = new List<string>();
                    int count = ShaderUtil.GetPropertyCount(m.shader);
                    for (int i = 0; i < count; i++)
                    {
                        var type = ShaderUtil.GetPropertyType(m.shader, i);
                        bool color = type == ShaderUtil.ShaderPropertyType.Color;
                        bool number = type == ShaderUtil.ShaderPropertyType.Float || type == ShaderUtil.ShaderPropertyType.Range;
                        if (d.kind == MSDriveKind.MaterialColor ? color : number) names.Add(ShaderUtil.GetPropertyName(m.shader, i));
                    }
                    int cur = names.IndexOf(d.property);
                    int next = EditorGUILayout.Popup(MSText.T("材質屬性"), cur, names.ToArray());
                    if (next != cur && next >= 0) { d.property = names[next]; changed = true; }
                }
                else EditorGUILayout.HelpBox(MSText.T("目標要有 Renderer 與材質。"), MessageType.None);
            }
            return changed;
        }

        static Vector4 ValueField(MSDrive d, string label, Vector4 v)
        {
            switch (d.kind)
            {
                case MSDriveKind.ObjectActive:
                    return new Vector4(EditorGUILayout.Toggle(label, v.x > 0.5f) ? 1 : 0, 0, 0, 0);
                case MSDriveKind.BlendShape:
                    return new Vector4(EditorGUILayout.Slider(label, v.x, 0, 100), 0, 0, 0);
                case MSDriveKind.MaterialFloat:
                    return new Vector4(EditorGUILayout.FloatField(label, v.x), 0, 0, 0);
                case MSDriveKind.MaterialColor:
                {
                    Color c = EditorGUILayout.ColorField(new GUIContent(label), new Color(v.x, v.y, v.z, v.w), true, true, true);
                    return new Vector4(c.r, c.g, c.b, c.a);
                }
                default:
                    return EditorGUILayout.Vector3Field(label, v);
            }
        }

        static void AddDriveButtons(List<MSDrive> drives, int keyCount, Func<MSDrive, int, MSKey> init, UnityEngine.Object owner)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(MSText.T("＋ 加入驅動")))
                {
                    Undo.RecordObject(owner, UndoName);
                    var d = new MSDrive { kind = MSDriveKind.BlendShape };
                    for (int i = 0; i < keyCount; i++) d.keys.Add(init(d, i));
                    drives.Add(d);
                    EditorUtility.SetDirty(owner);
                }
            }
            var drop = GUILayoutUtility.GetRect(10, 28, GUILayout.ExpandWidth(true));
            GUI.Box(drop, MSText.T("把物件拖到這裡：加入物件開關"), EditorStyles.helpBox);
            var e = Event.current;
            if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && drop.Contains(e.mousePosition))
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (e.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    Undo.RecordObject(owner, UndoName);
                    foreach (var o in DragAndDrop.objectReferences)
                    {
                        var go = o as GameObject;
                        if (go == null) continue;
                        var d = new MSDrive { target = go, kind = MSDriveKind.ObjectActive };
                        for (int i = 0; i < keyCount; i++) d.keys.Add(init(d, i));
                        drives.Add(d);
                    }
                    EditorUtility.SetDirty(owner);
                }
                e.Use();
            }
        }

        // ---------------------------------------------------------------------------------------------------------------

        public static void Radial(MacaronMenuRadial r, ref float previewT, Action<float> preview)
        {
            EditorGUI.BeginChangeCheck();
            string p = EditorGUILayout.TextField(MSText.T("參數名稱"), r.parameter);
            float def = EditorGUILayout.Slider(MSText.T("預設值"), r.defaultValue, 0, 1);
            bool saved = EditorGUILayout.Toggle(MSText.T("切換世界時保留"), r.saved);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(r, UndoName);
                r.parameter = p; r.defaultValue = def; r.saved = saved;
                SyncRadialParameter(r);
                EditorUtility.SetDirty(r);
            }
            GUILayout.Space(4);
            float t = EditorGUILayout.Slider(MSText.T("預覽位置"), previewT, 0, 1);
            if (!Mathf.Approximately(t, previewT)) { previewT = t; if (preview != null) preview(t); }

            for (int i = 0; i < r.drives.Count; i++)
            {
                var d = r.drives[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    bool remove;
                    EditorGUI.BeginChangeCheck();
                    bool hc = DriveHeader(d, out remove);
                    for (int k = 0; k < d.keys.Count; k++)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var key = d.keys[k];
                            key.time = EditorGUILayout.Slider(key.time, 0, 1, GUILayout.Width(150));
                            using (new EditorGUILayout.VerticalScope()) key.value = ValueField(d, "", key.value);
                            if (GUILayout.Button(MSText.T("目前值"), GUILayout.Width(52))) key.value = MSAnim.CurrentValue(d);
                            d.keys[k] = key;
                            if (d.keys.Count > 2 && GUILayout.Button("−", GUILayout.Width(22))) { d.keys.RemoveAt(k); GUIUtility.ExitGUI(); }
                        }
                    }
                    if (GUILayout.Button(MSText.T("＋ 加一段（多段曲線）"))) d.keys.Add(new MSKey(previewT, MSAnim.Evaluate(d, previewT)));
                    if (EditorGUI.EndChangeCheck() || hc) { Undo.RecordObject(r, UndoName); EditorUtility.SetDirty(r); }
                    if (remove) { Undo.RecordObject(r, UndoName); r.drives.RemoveAt(i); EditorUtility.SetDirty(r); GUIUtility.ExitGUI(); }
                }
            }
            AddDriveButtons(r.drives, 2, (d, i) => new MSKey(i, i == 0 ? MSAnim.CurrentValue(d) : MSAnim.CurrentValue(d)), r);
        }

        /// <summary>The radial menu item drives the component's parameter.</summary>
        public static void SyncRadialParameter(MacaronMenuRadial r)
        {
            var item = r.GetComponent<ModularAvatarMenuItem>();
            if (item == null || item.Control == null) return;
            Undo.RecordObject(item, UndoName);
            item.Control.type = VRCExpressionsMenu.Control.ControlType.RadialPuppet;
            item.Control.subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = r.parameter } };
            EditorUtility.SetDirty(item);
        }

        static readonly string[] PuppetNames = { "中央（放開時）", "上", "右", "下", "左" };

        public static void Puppet(MacaronMenuPuppet p, ref Vector2 previewXY, Action<Vector2> preview)
        {
            EditorGUI.BeginChangeCheck();
            string x = EditorGUILayout.TextField(MSText.T("橫向參數"), p.parameterX);
            string y = EditorGUILayout.TextField(MSText.T("縱向參數"), p.parameterY);
            bool saved = EditorGUILayout.Toggle(MSText.T("切換世界時保留"), p.saved);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(p, UndoName);
                p.parameterX = x; p.parameterY = y; p.saved = saved;
                var item = p.GetComponent<ModularAvatarMenuItem>();
                if (item != null && item.Control != null)
                {
                    Undo.RecordObject(item, UndoName);
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet;
                    item.Control.subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = x }, new VRCExpressionsMenu.Control.Parameter { name = y } };
                    EditorUtility.SetDirty(item);
                }
                EditorUtility.SetDirty(p);
            }
            var xy = EditorGUILayout.Vector2Field(MSText.T("預覽位置（-1～1）"), previewXY);
            xy = new Vector2(Mathf.Clamp(xy.x, -1, 1), Mathf.Clamp(xy.y, -1, 1));
            if (xy != previewXY) { previewXY = xy; if (preview != null) preview(xy); }

            for (int i = 0; i < p.drives.Count; i++)
            {
                var d = p.drives[i];
                while (d.keys.Count < 5) d.keys.Add(new MSKey(0, MSAnim.CurrentValue(d)));
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    bool remove;
                    EditorGUI.BeginChangeCheck();
                    bool hc = DriveHeader(d, out remove);
                    for (int k = 0; k < 5; k++)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var key = d.keys[k];
                            using (new EditorGUILayout.VerticalScope()) key.value = ValueField(d, MSText.T(PuppetNames[k]), key.value);
                            if (GUILayout.Button(MSText.T("目前值"), GUILayout.Width(52))) key.value = MSAnim.CurrentValue(d);
                            d.keys[k] = key;
                        }
                    }
                    if (EditorGUI.EndChangeCheck() || hc) { Undo.RecordObject(p, UndoName); EditorUtility.SetDirty(p); }
                    if (remove) { Undo.RecordObject(p, UndoName); p.drives.RemoveAt(i); EditorUtility.SetDirty(p); GUIUtility.ExitGUI(); }
                }
            }
            AddDriveButtons(p.drives, 5, (d, i) => new MSKey(0, MSAnim.CurrentValue(d)), p);
        }

        public static void Cycle(MacaronMenuCycle c, ref int previewState, Action<int> preview)
        {
            EditorGUI.BeginChangeCheck();
            string param = EditorGUILayout.TextField(MSText.T("參數名稱"), c.parameter);
            bool saved = EditorGUILayout.Toggle(MSText.T("切換世界時保留"), c.saved);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(c, UndoName);
                c.parameter = param; c.saved = saved;
                var item = c.GetComponent<ModularAvatarMenuItem>();
                if (item != null && item.Control != null)
                {
                    Undo.RecordObject(item, UndoName);
                    item.Control.type = VRCExpressionsMenu.Control.ControlType.Button;
                    item.Control.parameter = new VRCExpressionsMenu.Control.Parameter { name = c.PressParameter };
                    EditorUtility.SetDirty(item);
                }
                EditorUtility.SetDirty(c);
            }
            EditorGUILayout.LabelField(MSText.T("狀態（每按一次換到下一個，最後一個之後回到第一個）"), EditorStyles.miniBoldLabel);
            for (int s = 0; s < c.stateNames.Count; s++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool on = GUILayout.Toggle(previewState == s, "", EditorStyles.radioButton, GUILayout.Width(18));
                    if (on && previewState != s) { previewState = s; if (preview != null) preview(s); }
                    EditorGUI.BeginChangeCheck();
                    string n = EditorGUILayout.TextField(c.stateNames[s]);
                    if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(c, UndoName); c.stateNames[s] = n; EditorUtility.SetDirty(c); }
                    if (GUILayout.Button(MSText.T("記錄目前值"), GUILayout.Width(80)))
                    {
                        Undo.RecordObject(c, UndoName);
                        foreach (var d in c.drives) { Pad(d, c.stateNames.Count); d.keys[s] = new MSKey(0, MSAnim.CurrentValue(d)); }
                        EditorUtility.SetDirty(c);
                    }
                    if (c.stateNames.Count > 2 && GUILayout.Button("−", GUILayout.Width(22)))
                    {
                        Undo.RecordObject(c, UndoName);
                        c.stateNames.RemoveAt(s);
                        foreach (var d in c.drives) if (d.keys.Count > s) d.keys.RemoveAt(s);
                        EditorUtility.SetDirty(c);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            if (GUILayout.Button(MSText.T("＋ 加入狀態")))
            {
                Undo.RecordObject(c, UndoName);
                c.stateNames.Add(((char)('A' + c.stateNames.Count % 26)).ToString());
                foreach (var d in c.drives) Pad(d, c.stateNames.Count);
                EditorUtility.SetDirty(c);
            }
            for (int i = 0; i < c.drives.Count; i++)
            {
                var d = c.drives[i];
                Pad(d, c.stateNames.Count);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    bool remove;
                    EditorGUI.BeginChangeCheck();
                    bool hc = DriveHeader(d, out remove);
                    for (int s = 0; s < c.stateNames.Count; s++)
                    {
                        var key = d.keys[s];
                        key.value = ValueField(d, c.stateNames[s], key.value);
                        d.keys[s] = key;
                    }
                    if (EditorGUI.EndChangeCheck() || hc) { Undo.RecordObject(c, UndoName); EditorUtility.SetDirty(c); }
                    if (remove) { Undo.RecordObject(c, UndoName); c.drives.RemoveAt(i); EditorUtility.SetDirty(c); GUIUtility.ExitGUI(); }
                }
            }
            int count = c.stateNames.Count;
            AddDriveButtons(c.drives, count, (d, i) => new MSKey(0, MSAnim.CurrentValue(d)), c);
        }

        static void Pad(MSDrive d, int count)
        {
            while (d.keys.Count < count) d.keys.Add(new MSKey(0, MSAnim.CurrentValue(d)));
        }

        public static void Snapshot(MacaronMenuSnapshot s, GameObject avatarRoot)
        {
            EditorGUILayout.LabelField(MSText.T("按下時一次設定這些參數："), EditorStyles.miniBoldLabel);
            for (int i = 0; i < s.values.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    var v = s.values[i];
                    v.parameter = EditorGUILayout.TextField(v.parameter);
                    v.value = EditorGUILayout.FloatField(v.value, GUILayout.Width(60));
                    if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(s, UndoName); s.values[i] = v; EditorUtility.SetDirty(s); }
                    if (GUILayout.Button("×", GUILayout.Width(22))) { Undo.RecordObject(s, UndoName); s.values.RemoveAt(i); EditorUtility.SetDirty(s); GUIUtility.ExitGUI(); }
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(MSText.T("＋ 加入"))) { Undo.RecordObject(s, UndoName); s.values.Add(new MSParamValue()); EditorUtility.SetDirty(s); }
                if (avatarRoot != null && GUILayout.Button(MSText.T("擷取目前的預設狀態")))
                {
                    Undo.RecordObject(s, UndoName);
                    s.values = CaptureDefaults(avatarRoot, s);
                    EditorUtility.SetDirty(s);
                }
            }
            EditorGUILayout.HelpBox(MSText.T("「擷取目前的預設狀態」會記下每個開關目前的預設（含預覽模式中切換的結果）。做「一鍵還原」時，先把所有開關恢復預設再擷取。"), MessageType.None);
        }

        /// <summary>Every toggle / radial / cycle parameter of the avatar at its current default.</summary>
        public static List<MSParamValue> CaptureDefaults(GameObject avatarRoot, MacaronMenuSnapshot self)
        {
            var map = new Dictionary<string, float>();
            var order = new List<string>();
            foreach (var item in avatarRoot.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                if (item == null || item.Control == null) continue;
                if (self != null && item.gameObject == self.gameObject) continue;
                var c = item.Control;
                string p = c.parameter != null ? c.parameter.name : "";
                if (string.IsNullOrEmpty(p) && c.type == VRCExpressionsMenu.Control.ControlType.Toggle && HasReaction(item))
                    p = MSEdit.NameAutomaticParameter(item, avatarRoot);   // MA would pick a name only at build time
                if (string.IsNullOrEmpty(p)) continue;
                if (c.type == VRCExpressionsMenu.Control.ControlType.Toggle)
                {
                    if (!map.ContainsKey(p)) { map[p] = 0; order.Add(p); }
                    if (item.isDefault) map[p] = c.value;
                }
            }
            foreach (var r in avatarRoot.GetComponentsInChildren<MacaronMenuRadial>(true))
                if (!string.IsNullOrEmpty(r.parameter) && !map.ContainsKey(r.parameter)) { map[r.parameter] = r.defaultValue; order.Add(r.parameter); }
            foreach (var c in avatarRoot.GetComponentsInChildren<MacaronMenuCycle>(true))
                if (!string.IsNullOrEmpty(c.parameter) && !map.ContainsKey(c.parameter)) { map[c.parameter] = 0; order.Add(c.parameter); }
            var list = new List<MSParamValue>();
            foreach (var p in order) list.Add(new MSParamValue { parameter = p, value = map[p] });
            return list;
        }

        /// <summary>A toggle that drives something (an MA reactive component on it or below it).</summary>
        static bool HasReaction(ModularAvatarMenuItem item)
        {
            return item.GetComponentInChildren<ReactiveComponent>(true) != null;
        }

        public static void Title(MacaronMenuTitle t)
        {
            EditorGUI.BeginChangeCheck();
            bool en = EditorGUILayout.Toggle(MSText.T("顯示中央標題"), t.titleEnabled);
            string text = EditorGUILayout.TextField(MSText.T("標題文字"), t.text);
            Color color = EditorGUILayout.ColorField(MSText.T("顏色"), t.color);
            bool bold = EditorGUILayout.Toggle(MSText.T("粗體"), t.bold);
            int size = EditorGUILayout.IntSlider(MSText.T("大小"), t.size, 8, 60);
            float off = EditorGUILayout.Slider(MSText.T("垂直位置 (em)"), t.voffsetEm, 0, 40);
            int slot = EditorGUILayout.IntField(new GUIContent(MSText.T("寫在第幾格（-1 = 自動）"), MSText.T("自動：找出最接近正下方的那一格。")), t.slotOverride);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(t, UndoName);
                t.titleEnabled = en; t.text = text; t.color = color; t.bold = bold; t.size = size; t.voffsetEm = off; t.slotOverride = Mathf.Max(-1, slot);
                EditorUtility.SetDirty(t);
            }
            EditorGUILayout.HelpBox(MSText.T("標題寫在正下方那一格的名稱裡，用 voffset 推到中央。VRChat 裡有效，Gesture Manager 看不到；VRChat 改版可能跑掉。"), MessageType.None);
        }
    }

    // ---- Inspector editors for the components (same GUI as the window) ----

    [CustomEditor(typeof(MacaronMenuRadial))]
    internal sealed class MacaronMenuRadialEditor : Editor
    {
        float t;
        public override void OnInspectorGUI()
        {
            MacaronGUI.Banner("lilMCR Menu Studio · Radial", MSText.T("0～100% 無段控制"));
            ML.LanguagePopup();
            MSComponentGUI.Radial((MacaronMenuRadial)target, ref t, null);
        }
    }

    [CustomEditor(typeof(MacaronMenuPuppet))]
    internal sealed class MacaronMenuPuppetEditor : Editor
    {
        Vector2 xy;
        public override void OnInspectorGUI()
        {
            MacaronGUI.Banner("lilMCR Menu Studio · 2D", MSText.T("2D 搖桿"));
            ML.LanguagePopup();
            MSComponentGUI.Puppet((MacaronMenuPuppet)target, ref xy, null);
        }
    }

    [CustomEditor(typeof(MacaronMenuCycle))]
    internal sealed class MacaronMenuCycleEditor : Editor
    {
        int s;
        public override void OnInspectorGUI()
        {
            MacaronGUI.Banner("lilMCR Menu Studio · Cycle", MSText.T("循環切換"));
            ML.LanguagePopup();
            MSComponentGUI.Cycle((MacaronMenuCycle)target, ref s, null);
        }
    }

    [CustomEditor(typeof(MacaronMenuSnapshot))]
    internal sealed class MacaronMenuSnapshotEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            MacaronGUI.Banner("lilMCR Menu Studio · Snapshot", MSText.T("造型快照"));
            ML.LanguagePopup();
            var s = (MacaronMenuSnapshot)target;
            var avatar = s.GetComponentInParent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            MSComponentGUI.Snapshot(s, avatar != null ? avatar.gameObject : null);
        }
    }

    [CustomEditor(typeof(MacaronMenuTitle))]
    internal sealed class MacaronMenuTitleEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            MacaronGUI.Banner("lilMCR Menu Studio · Title", MSText.T("圓盤中央標題"));
            ML.LanguagePopup();
            MSComponentGUI.Title((MacaronMenuTitle)target);
        }
    }
}
