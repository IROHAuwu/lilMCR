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

        static readonly Dictionary<Mesh, List<KeyValuePair<string, string>>> Shapes = new Dictionary<Mesh, List<KeyValuePair<string, string>>>();
        static readonly Dictionary<(Shader, MSDriveKind), (List<KeyValuePair<string,string>> items, Dictionary<string,string> labels)> Properties
            = new Dictionary<(Shader, MSDriveKind), (List<KeyValuePair<string,string>>, Dictionary<string,string>)>();
        static readonly Dictionary<(Shader, string), Vector2?> Ranges = new Dictionary<(Shader, string), Vector2?>();
        static string[] kindLabels;
        static ML.Language kindLanguage;

        static MSComponentGUI()
        {
            EditorApplication.projectChanged += ClearPropertyCaches;
            Undo.undoRedoPerformed += ClearPropertyCaches;
        }

        static void ClearPropertyCaches()
        {
            Properties.Clear();
            Ranges.Clear();
            Shapes.Clear();
        }

        static string[] Kinds()
        {
            if (kindLabels != null && kindLanguage == ML.Current) return kindLabels;
            kindLanguage = ML.Current;
            var a = new string[KindNames.Length];
            for (int i = 0; i < a.Length; i++) a[i] = MSText.T(KindNames[i]);
            return kindLabels = a;
        }

        /// <summary>A choice made in a search popup, applied on the next GUI pass of that drive.</summary>
        static readonly Dictionary<MSDrive, string> s_picked = new Dictionary<MSDrive, string>();

        /// <summary>Target, what is driven, and the property (searchable blend shape / material property lists).</summary>
        static bool DriveHeader(MSDrive d, UnityEngine.Object owner, out bool remove)
        {
            remove = false;
            bool changed = false;
            string picked;
            if (s_picked.TryGetValue(d, out picked))
            {
                s_picked.Remove(d);
                bool first = string.IsNullOrEmpty(d.property) && d.keys.TrueForAll(x => x.value == d.keys[0].value);
                d.property = picked; changed = true;
                if (first) ResetKeys(d);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                var t = (GameObject)EditorGUILayout.ObjectField(d.target, typeof(GameObject), true);
                if (t != d.target && (t == null || MSEdit.AcceptTargets(new[] { t }, owner).Count == 1))
                {
                    if (d.target == null && t != null && string.IsNullOrEmpty(d.property)) d.kind = MSEdit.GuessKind(t);
                    d.target = t; changed = true;
                }
                var k = (MSDriveKind)EditorGUILayout.Popup((int)d.kind, Kinds(), GUILayout.Width(90));
                if (k != d.kind) { d.kind = k; d.property = ""; ResetKeys(d); changed = true; }
                if (GUILayout.Button("×", GUILayout.Width(22))) remove = true;
            }
            if (d.target == null) return changed;
            if (d.kind == MSDriveKind.BlendShape)
            {
                var smr = d.target.GetComponent<SkinnedMeshRenderer>();
                if (smr != null && smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 0)
                {
                    var mesh = smr.sharedMesh;
                    if (!Shapes.TryGetValue(mesh, out var items) || items.Count != mesh.blendShapeCount)
                    {
                        items = new List<KeyValuePair<string, string>>(mesh.blendShapeCount);
                        for (int i = 0; i < mesh.blendShapeCount; i++)
                        {
                            string n = mesh.GetBlendShapeName(i);
                            items.Add(new KeyValuePair<string, string>(n, n));
                        }
                        Shapes[mesh] = items;
                    }
                    MSSearchPopup.Field(MSText.T("形態鍵"), d.property, MSText.T("形態鍵"), items, v => s_picked[d] = v);
                }
                else EditorGUILayout.LabelField(MSText.T("這個物件沒有形態鍵"), EditorStyles.miniLabel);
            }
            else if (d.kind == MSDriveKind.MaterialFloat || d.kind == MSDriveKind.MaterialColor)
            {
                var r = d.target.GetComponent<Renderer>();
                var m = FirstMaterialWithProperty(r, d.property);
                if (m == null && r != null)
                {
                    var mats = r.sharedMaterials;
                    if (mats != null)
                    {
                        for (int i = 0; i < mats.Length; i++)
                            if (mats[i] != null && mats[i].shader != null) { m = mats[i]; break; }
                    }
                }
                if (m != null && m.shader != null)
                {
                    var key = (m.shader, d.kind);
                    if (!Properties.TryGetValue(key, out var props))
                    {
                        var labels = new Dictionary<string, string>();
                        var items = new List<KeyValuePair<string, string>>();
                        int count = ShaderUtil.GetPropertyCount(m.shader);
                        for (int i = 0; i < count; i++)
                        {
                            if (ShaderUtil.IsShaderPropertyHidden(m.shader, i)) continue;
                            var type = ShaderUtil.GetPropertyType(m.shader, i);
                            bool color = type == ShaderUtil.ShaderPropertyType.Color;
                            bool number = type == ShaderUtil.ShaderPropertyType.Float || type == ShaderUtil.ShaderPropertyType.Range;
                            if (!(d.kind == MSDriveKind.MaterialColor ? color : number)) continue;
                            string name = ShaderUtil.GetPropertyName(m.shader, i);
                            string desc = ShaderUtil.GetPropertyDescription(m.shader, i);
                            string text = string.IsNullOrEmpty(desc) || desc == name ? name : desc + "  (" + name + ")";
                            items.Add(new KeyValuePair<string, string>(text, name));
                            labels[name] = text;
                        }
                        Properties[key] = props = (items, labels);
                    }
                    string shown = d.property != null && props.labels.TryGetValue(d.property, out var label) ? label : d.property;
                    MSSearchPopup.Field(MSText.T("材質屬性"), shown, m.shader.name, props.items, v => s_picked[d] = v);
                }
                else EditorGUILayout.LabelField(MSText.T("這個物件沒有材質"), EditorStyles.miniLabel);
            }
            return changed;
        }

        /// <summary>Keys of another kind or property mean nothing here (on/off as a scale flattens the object): start from the scene's value.</summary>
        static void ResetKeys(MSDrive d)
        {
            var now = MSAnim.CurrentValue(d);
            for (int i = 0; i < d.keys.Count; i++) d.keys[i] = new MSKey(d.keys[i].time, now);
        }

        /// <summary>
        /// Drive fields are edited in place, so the old state is put back for a moment and recorded before the new one
        /// is applied: Ctrl+Z then returns to the state before the edit.
        /// </summary>
        static void CommitDrive(MSDrive d, MSDrive before, UnityEngine.Object owner, MSDrive after = null)
        {
            if (after == null) after = d.Clone();
            CopyDrive(before, d);
            Undo.RecordObject(owner, UndoName);
            CopyDrive(after, d);
            EditorUtility.SetDirty(owner);
        }

        static void CopyDrive(MSDrive from, MSDrive to)
        {
            to.target = from.target; to.kind = from.kind; to.property = from.property;
            to.keys.Clear(); to.keys.AddRange(from.keys);
        }

        static Material FirstMaterialWithProperty(Renderer r, string prop)
        {
            if (r == null || string.IsNullOrEmpty(prop)) return null;
            var mats = r.sharedMaterials;
            if (mats == null) return null;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && mats[i].shader != null && mats[i].HasProperty(prop)) return mats[i];
            return null;
        }

        /// <summary>The shader's Range limits of a material float property, when it has them.</summary>
        static bool TryRange(MSDrive d, out float min, out float max)
        {
            min = 0; max = 1;
            var r = d.target != null ? d.target.GetComponent<Renderer>() : null;
            var m = FirstMaterialWithProperty(r, d.property);
            if (m == null || m.shader == null || string.IsNullOrEmpty(d.property)) return false;
            var key = (m.shader, d.property);
            if (!Ranges.TryGetValue(key, out var range))
            {
                int index = m.shader.FindPropertyIndex(d.property);
                if (index >= 0 && ShaderUtil.GetPropertyType(m.shader, index) == ShaderUtil.ShaderPropertyType.Range)
                    range = new Vector2(ShaderUtil.GetRangeLimits(m.shader, index, 1), ShaderUtil.GetRangeLimits(m.shader, index, 2));
                Ranges[key] = range;
            }
            if (!range.HasValue) return false;
            min = range.Value.x;
            max = range.Value.y;
            return true;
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
                {
                    float min, max;
                    return new Vector4(TryRange(d, out min, out max) ? EditorGUILayout.Slider(label, v.x, min, max) : EditorGUILayout.FloatField(label, v.x), 0, 0, 0);
                }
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
                    var d = new MSDrive { kind = MSDriveKind.ObjectActive };
                    for (int i = 0; i < keyCount; i++) d.keys.Add(init(d, i));
                    drives.Add(d);
                    EditorUtility.SetDirty(owner);
                }
            }
            var drop = GUILayoutUtility.GetRect(10, 28, GUILayout.ExpandWidth(true));
            GUI.Box(drop, MSText.T("把物件拖到這裡"), EditorStyles.helpBox);
            var e = Event.current;
            if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && drop.Contains(e.mousePosition))
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (e.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    Undo.RecordObject(owner, UndoName);
                    foreach (var go in MSEdit.AcceptTargets(DragAndDrop.objectReferences, owner))
                    {
                        var d = new MSDrive { target = go, kind = MSEdit.GuessKind(go) };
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
            if (previewT < 0f) previewT = r.defaultValue;     // a fresh selection starts at the default
            float t = previewT, def = r.defaultValue;
            EditorGUI.BeginChangeCheck();
            MSDials.Radial(ref t, ref def, r.drives);
            bool saved = EditorGUILayout.Toggle(MSText.T("切換世界時保留"), r.saved);
            if (EditorGUI.EndChangeCheck() && (!Mathf.Approximately(def, r.defaultValue) || saved != r.saved))
            {
                Undo.RecordObject(r, UndoName);
                r.defaultValue = Mathf.Clamp01(def); r.saved = saved;
                SyncRadialParameter(r);
                EditorUtility.SetDirty(r);
            }
            if (!Mathf.Approximately(t, previewT)) { previewT = t; if (preview != null) preview(t); }

            for (int i = 0; i < r.drives.Count; i++)
            {
                var d = r.drives[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    bool remove;
                    EditorGUI.BeginChangeCheck();
                    var before = d.Clone();
                    bool hc = DriveHeader(d, r, out remove);
                    float kt = previewT;
                    MSDials.KeyTrack(d, ref kt);
                    var order = new List<int>();
                    for (int k = 0; k < d.keys.Count; k++) order.Add(k);
                    order.Sort((a, b) => d.keys[a].time.CompareTo(d.keys[b].time));
                    foreach (int k in order)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var key = d.keys[k];
                            bool here = Mathf.Abs(key.time - previewT) < 0.005f;
                            if (GUILayout.Button(Mathf.RoundToInt(key.time * 100f) + "%", here ? EditorStyles.miniButtonMid : EditorStyles.miniButton, GUILayout.Width(44)))
                                kt = key.time;
                            using (new EditorGUILayout.VerticalScope()) key.value = ValueField(d, "", key.value);
                            if (GUILayout.Button(MSText.T("目前值"), GUILayout.Width(52))) key.value = MSAnim.CurrentValue(d);
                            d.keys[k] = key;
                        }
                    }
                    if (EditorGUI.EndChangeCheck() || hc) CommitDrive(d, before, r);
                    if (!Mathf.Approximately(kt, previewT)) { previewT = kt; if (preview != null) preview(kt); }
                    if (remove) { Undo.RecordObject(r, UndoName); r.drives.RemoveAt(i); EditorUtility.SetDirty(r); GUIUtility.ExitGUI(); }
                }
            }
            AddDriveButtons(r.drives, 2, (d, i) => new MSKey(i, MSAnim.CurrentValue(d)), r);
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
            string x = p.parameterX, y = p.parameterY;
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
            var xy = previewXY;
            MSDials.Puppet(ref xy);
            if (xy != previewXY) { previewXY = xy; if (preview != null) preview(xy); }
            int pose = MSDials.NearestPose(previewXY);

            for (int i = 0; i < p.drives.Count; i++)
            {
                var d = p.drives[i];
                while (d.keys.Count < 5) d.keys.Add(new MSKey(0, MSAnim.CurrentValue(d)));
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    bool remove;
                    EditorGUI.BeginChangeCheck();
                    var before = d.Clone();
                    bool hc = DriveHeader(d, p, out remove);
                    for (int k = 0; k < 5; k++)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var key = d.keys[k];
                            using (new EditorGUILayout.VerticalScope()) key.value = ValueField(d, (k == pose ? "▶ " : "") + MSText.T(PuppetNames[k]), key.value);
                            if (GUILayout.Button(MSText.T("目前值"), GUILayout.Width(52))) key.value = MSAnim.CurrentValue(d);
                            d.keys[k] = key;
                        }
                    }
                    if (EditorGUI.EndChangeCheck() || hc) CommitDrive(d, before, p);
                    if (remove) { Undo.RecordObject(p, UndoName); p.drives.RemoveAt(i); EditorUtility.SetDirty(p); GUIUtility.ExitGUI(); }
                }
            }
            AddDriveButtons(p.drives, 5, (d, i) => new MSKey(0, MSAnim.CurrentValue(d)), p);
        }

        public static void Cycle(MacaronMenuCycle c, ref int previewState, Action<int> preview)
        {
            EditorGUI.BeginChangeCheck();
            string param = c.parameter;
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
            EditorGUILayout.LabelField(MSText.T("每按一次換下一個"), EditorStyles.miniBoldLabel);
            for (int s = 0; s < c.stateNames.Count; s++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool on = GUILayout.Toggle(previewState == s, "", EditorStyles.radioButton, GUILayout.Width(18));
                    if (on && previewState != s) { previewState = s; if (preview != null) preview(s); }
                    EditorGUI.BeginChangeCheck();
                    string n = EditorGUILayout.TextField(c.stateNames[s]);
                    if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(c, UndoName); c.stateNames[s] = n; EditorUtility.SetDirty(c); }
                    if (GUILayout.Button(MSText.T("記錄目前值"), MacaronGUI.FitWidth(MSText.T("記錄目前值"), GUI.skin.button, 80f)))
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
                    var before = d.Clone();
                    bool hc = DriveHeader(d, c, out remove);
                    for (int s = 0; s < c.stateNames.Count; s++)
                    {
                        var key = d.keys[s];
                        key.value = ValueField(d, c.stateNames[s], key.value);
                        d.keys[s] = key;
                    }
                    if (EditorGUI.EndChangeCheck() || hc) CommitDrive(d, before, c);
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

        /// <summary>One line of the snapshot list: a toggle, an exclusive group, a radial or a cycle of the avatar.</summary>
        sealed class SnapRow
        {
            public string label, param;
            public ModularAvatarMenuItem autoItem;          // a toggle that has no parameter name yet
            public List<ModularAvatarMenuItem> group;       // exclusive group (shared parameter)
            public string[] options; public float[] values; // popup rows
            public bool slider, check;
        }

        static List<SnapRow> SnapRows(GameObject avatarRoot, MacaronMenuSnapshot self)
        {
            var rows = new List<SnapRow>();
            var byParam = new Dictionary<string, List<ModularAvatarMenuItem>>();
            var order = new List<string>();
            foreach (var item in avatarRoot.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                if (item == null || item.Control == null || item.Control.type != VRCExpressionsMenu.Control.ControlType.Toggle) continue;
                if (self != null && item.gameObject == self.gameObject) continue;
                string p = MSEdit.ParamOf(item);
                if (string.IsNullOrEmpty(p))
                {
                    if (HasReaction(item)) rows.Add(new SnapRow { label = MSEdit.ShownName(item.gameObject), autoItem = item, check = true });
                    continue;
                }
                List<ModularAvatarMenuItem> l;
                if (!byParam.TryGetValue(p, out l)) { byParam[p] = l = new List<ModularAvatarMenuItem>(); order.Add(p); }
                l.Add(item);
            }
            foreach (var p in order)
            {
                var l = byParam[p];
                if (l.Count == 1) { rows.Add(new SnapRow { label = MSEdit.ShownName(l[0].gameObject), param = p, group = l, check = true }); continue; }
                var names = new List<string> { MSText.T("全部關閉") };
                var vals = new List<float> { 0 };
                foreach (var it in l) { names.Add(MSEdit.ShownName(it.gameObject)); vals.Add(it.Control.value); }
                rows.Add(new SnapRow { label = string.Join(" / ", names.GetRange(1, names.Count - 1).ToArray()), param = p, group = l, options = names.ToArray(), values = vals.ToArray() });
            }
            foreach (var r in avatarRoot.GetComponentsInChildren<MacaronMenuRadial>(true))
                if (!string.IsNullOrEmpty(r.parameter)) rows.Add(new SnapRow { label = MSEdit.ShownName(r.gameObject), param = r.parameter, slider = true });
            foreach (var c in avatarRoot.GetComponentsInChildren<MacaronMenuCycle>(true))
            {
                if (string.IsNullOrEmpty(c.parameter)) continue;
                var vals = new float[c.stateNames.Count];
                for (int i = 0; i < vals.Length; i++) vals[i] = i;
                rows.Add(new SnapRow { label = MSEdit.ShownName(c.gameObject), param = c.parameter, options = c.stateNames.ToArray(), values = vals });
            }
            return rows;
        }

        static int IndexOfValue(float[] values, float v)
        {
            for (int i = 0; i < values.Length; i++) if (Mathf.Approximately(values[i], v)) return i;
            return 0;
        }

        /// <summary>
        /// "Use the look as it is now": each row says what the button does to it — leave it, or set it (on / off, which
        /// member of a group, a radial value). Parameters are handled behind the scenes.
        /// </summary>
        public static void Snapshot(MacaronMenuSnapshot s, GameObject avatarRoot)
        {
            if (avatarRoot == null) return;
            if (MacaronGUI.BigButton(MSText.T("記下現在的樣子"), 24))
            {
                Undo.RecordObject(s, UndoName);
                s.values = CaptureNow(avatarRoot, s);
                EditorUtility.SetDirty(s);
                MSFx.ClearCache();
            }
            EditorGUILayout.LabelField(MSText.T("按下時變成："), EditorStyles.miniBoldLabel);
            var rows = SnapRows(avatarRoot, s);
            if (rows.Count == 0) { EditorGUILayout.LabelField(MSText.T("還沒有可以切換的東西。"), EditorStyles.miniLabel); return; }
            string[] three = { MSText.T("不變"), MSText.T("開"), MSText.T("關") };
            foreach (var row in rows)
            {
                int at = row.param != null ? s.values.FindIndex(v => v.parameter == row.param) : -1;
                bool included = at >= 0;
                float value = included ? s.values[at].value : 0;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(row.label, GUILayout.MinWidth(80));
                    bool inc = included;
                    float next = value;
                    int picked = -1;
                    float onValue = row.group != null && !row.group[0].automaticValue ? row.group[0].Control.value : 1;
                    if (row.check)
                    {
                        int was = !included ? 0 : Mathf.Approximately(value, 0) ? 2 : 1;
                        int now = GUILayout.Toolbar(was, three, EditorStyles.miniButton, GUILayout.Width(150));
                        inc = now != 0;
                        next = now == 1 ? onValue : 0;
                    }
                    else if (row.slider)
                    {
                        inc = GUILayout.Toolbar(included ? 1 : 0, new[] { three[0], MSText.T("設定") }, EditorStyles.miniButton, GUILayout.Width(100)) == 1;
                        using (new EditorGUI.DisabledScope(!inc))
                            next = EditorGUILayout.Slider(value, 0, 1, GUILayout.Width(140));
                    }
                    else
                    {
                        // popup: "leave" first, then the options
                        var opts = new List<string> { three[0] };
                        opts.AddRange(row.options);
                        int was = included ? IndexOfValue(row.values, value) + 1 : 0;
                        int now = EditorGUILayout.Popup(was, opts.ToArray(), GUILayout.Width(150));
                        inc = now > 0;
                        if (inc)
                        {
                            picked = now - 1;
                            next = row.values[picked];
                            if (now != was && row.group != null && row.group.Count > 1) next = picked + 0.5f;   // marks a change; real value read after numbering
                        }
                    }
                    if (inc != included || (inc && !Mathf.Approximately(next, value)))
                    {
                        Undo.RecordObject(s, UndoName);
                        string param = row.param;
                        if (param == null && row.autoItem != null) param = MSEdit.NameAutomaticParameter(row.autoItem, avatarRoot);
                        if (inc && row.group != null && row.group.Count > 1)
                        {
                            MSEdit.FixGroupValues(row.group);
                            // Values may have just been numbered: take the picked member's value now.
                            if (picked < 0) picked = IndexOfValue(row.values, value);
                            next = picked <= 0 ? 0 : row.group[picked - 1].Control.value;
                        }
                        s.values.RemoveAll(v => v.parameter == param);
                        if (inc) s.values.Add(new MSParamValue { parameter = param, value = next });
                        EditorUtility.SetDirty(s);
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        /// <summary>
        /// The avatar's look in the scene right now, as menu values: a toggle is "on" when what it switches is in its
        /// on-state now (MA toggles: their objects; the avatar's own menu: what its animation sets). Radials keep their
        /// default; when nothing can be compared, the menu's own Default is used.
        /// </summary>
        public static List<MSParamValue> CaptureNow(GameObject avatarRoot, MacaronMenuSnapshot self)
        {
            var avatar = avatarRoot.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            var map = new Dictionary<string, float>();
            var order = new List<string>();
            foreach (var item in avatarRoot.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                if (item == null || item.Control == null || item.Control.type != VRCExpressionsMenu.Control.ControlType.Toggle) continue;
                if (self != null && item.gameObject == self.gameObject) continue;
                if (item.GetComponent<MacaronMenuSnapshot>() != null) continue;
                var c = item.Control;
                string p = c.parameter != null ? c.parameter.name : "";
                if (string.IsNullOrEmpty(p) && HasReaction(item))
                    p = MSEdit.NameAutomaticParameter(item, avatarRoot);   // MA would pick a name only at build time
                if (string.IsNullOrEmpty(p)) continue;
                if (!map.ContainsKey(p)) { FixGroupValuesFor(avatarRoot, p); map[p] = 0; order.Add(p); }
                if (IsOnNow(item, avatar, p)) map[p] = c.value;
            }
            foreach (var r in avatarRoot.GetComponentsInChildren<MacaronMenuRadial>(true))
            {
                if (string.IsNullOrEmpty(r.parameter) || map.ContainsKey(r.parameter)) continue;
                float val = MSPreview.TryGetLiveParam(avatar, r.parameter, out float live)
                    ? Mathf.Clamp01(live)
                    : r.defaultValue;
                map[r.parameter] = val;
                order.Add(r.parameter);
            }
            foreach (var cy in avatarRoot.GetComponentsInChildren<MacaronMenuCycle>(true))
            {
                if (string.IsNullOrEmpty(cy.parameter) || map.ContainsKey(cy.parameter)) continue;
                int maxState = cy.stateNames != null && cy.stateNames.Count > 0 ? cy.stateNames.Count - 1 : 0;
                float val = MSPreview.TryGetLiveParam(avatar, cy.parameter, out float live)
                    ? Mathf.Clamp(Mathf.RoundToInt(live), 0, maxState)
                    : 0f;
                map[cy.parameter] = val;
                order.Add(cy.parameter);
            }
            var list = new List<MSParamValue>();
            foreach (var p in order) list.Add(new MSParamValue { parameter = p, value = map[p] });
            return list;
        }

        static bool IsOnNow(ModularAvatarMenuItem item, VRC.SDK3.Avatars.Components.VRCAvatarDescriptor avatar, string p)
        {
            // MA object toggles: every listed object is in the state the toggle gives it
            int compared = 0;
            foreach (var ot in item.GetComponentsInChildren<ModularAvatarObjectToggle>(true))
            {
                if (ot.Objects == null) continue;
                foreach (var o in ot.Objects)
                {
                    var go = o.Object != null ? o.Object.Get(ot) : null;
                    if (go == null) continue;
                    compared++;
                    // an inverted component gives its objects the listed state while the item is off
                    if ((go.activeSelf != o.Active) != ot.Inverted) return false;
                }
            }
            if (compared > 0) return true;
            // the avatar's own animation: what this value sets is how the avatar is now
            var state = MSFx.StateFor(avatar, p, item.Control.value);
            foreach (var sv in state)
            {
                if (sv.go != null) { compared++; if (sv.go.activeSelf != sv.value > 0.5f) return false; }
                else if (sv.smr != null && sv.smr.sharedMesh != null)
                {
                    int i = sv.smr.sharedMesh.GetBlendShapeIndex(sv.shape);
                    if (i < 0) continue;
                    compared++;
                    if (Mathf.Abs(sv.smr.GetBlendShapeWeight(i) - sv.value) > 0.5f) return false;
                }
            }
            if (compared > 0) return true;
            return item.isDefault;
        }

        static void FixGroupValuesFor(GameObject avatarRoot, string p)
        {
            var l = new List<ModularAvatarMenuItem>();
            foreach (var it in avatarRoot.GetComponentsInChildren<ModularAvatarMenuItem>(true))
                if (it.Control != null && it.Control.type == VRCExpressionsMenu.Control.ControlType.Toggle && MSEdit.ParamOf(it) == p) l.Add(it);
            if (l.Count > 1) MSEdit.FixGroupValues(l);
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
            float off = EditorGUILayout.Slider(MSText.T("上下微調"), t.voffsetEm, 0, 40);
            int slot = t.slotOverride;
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(t, UndoName);
                t.titleEnabled = en; t.text = text; t.color = color; t.bold = bold; t.size = size; t.voffsetEm = off; t.slotOverride = Mathf.Max(-1, slot);
                EditorUtility.SetDirty(t);
            }
            EditorGUILayout.LabelField(MSText.T("只在 VRChat 裡看得到"), EditorStyles.miniLabel);
        }
    }

    // ---- Inspector editors for the components (same GUI as the window) ----

    [CustomEditor(typeof(MacaronMenuRadial))]
    internal sealed class MacaronMenuRadialEditor : Editor
    {
        float t = -1f;   // not turned yet: the dial starts at the default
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
            MacaronGUI.Banner("lilMCR Menu Studio · Snapshot", MSText.T("快照"));
            ML.LanguagePopup();
            var s = (MacaronMenuSnapshot)target;
            var avatar = s.GetComponentInParent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>(true);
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
