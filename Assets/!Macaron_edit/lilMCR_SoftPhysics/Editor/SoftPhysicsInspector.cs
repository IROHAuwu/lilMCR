using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    [CustomEditor(typeof(MacaronSoftPhysics))]
    internal sealed class SoftPhysicsInspector : Editor
    {
        const string MenuPath = "Macaron/Soft Physics 胸物理";
        static bool advanced;

        /// <summary>Set by the NDMF assembly: the preview needs a real build.</summary>
        internal static System.Action<MacaronSoftPhysics> OpenPreview;
        /// <summary>Set when NDMF is installed: synced bits the avatar will have without the menu made here, -1 when unknown.</summary>
        internal static System.Func<GameObject, int> SyncedBits;

#if LILMCR_VRCSDK_AVATARS
        SoftPlan plan;
#endif
#pragma warning disable 0414 // only read when the avatar SDK is installed
        bool dirty = true;
#pragma warning restore 0414

#if LILMCR_MA
        static MacaronSoftPhysics countedFor;
        static double countedAt;
        static int counted;

        static bool changed = true;

        [InitializeOnLoadMethod]
        static void Watch() { ObjectChangeEvents.changesPublished += (ref ObjectChangeEventStream _) => changed = true; }

        // Reading every tool's parameters takes too long for each redraw, and the preview redraws all the time.
        static int Used(MacaronSoftPhysics c)
        {
            double now = EditorApplication.timeSinceStartup;
            if (c == countedFor && (!changed || now - countedAt < 3.0 || GUIUtility.hotControl != 0)) return counted;
            changed = false;
            Transform root = c != null && SyncedBits != null ? MacaronCore.FindAvatarRoot(c.transform) : null;
            counted = root != null ? SyncedBits(root.gameObject) : -1;
            countedFor = c;
            countedAt = now;
            return counted;
        }
#endif

        [MenuItem(MenuPath, false, 54)]
        static void AddToSelectedAvatar()
        {
            Transform root = Selection.activeGameObject != null ? MacaronCore.FindAvatarRoot(Selection.activeGameObject.transform) : null;
            if (root == null)
            {
                EditorUtility.DisplayDialog("lilMCR", SoftText.T("請先在 Hierarchy 選擇角色。"), "OK");
                return;
            }
            var existing = root.GetComponentInChildren<MacaronSoftPhysics>(true);
            if (existing == null)
            {
                Transform parent = MacaronContainer.EnsureRoot(root.gameObject);
                var go = new GameObject(MacaronSoftPhysics.ObjectName);
                Undo.RegisterCreatedObjectUndo(go, "lilMCR Soft Physics");
                Undo.SetTransformParent(go.transform, parent, false, "lilMCR Soft Physics");
                existing = Undo.AddComponent<MacaronSoftPhysics>(go);
            }
            Selection.activeObject = existing.gameObject;
            EditorGUIUtility.PingObject(existing);
        }

        [MenuItem(MenuPath, true)]
        static bool AddToSelectedAvatarValidate()
        {
            return Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject);
        }

        void OnEnable()
        {
            dirty = true;
            EditorApplication.hierarchyChanged += MarkDirty;
            MacaronUndoHelper.Subscribe(MarkDirty);
        }

        void OnDisable()
        {
            EditorApplication.hierarchyChanged -= MarkDirty;
            MacaronUndoHelper.Unsubscribe(MarkDirty);
        }

        void MarkDirty()
        {
            dirty = true;
            Repaint();
        }

        public override void OnInspectorGUI()
        {
            var c = (MacaronSoftPhysics)target;
            MacaronGUI.Banner("lilMCR · " + SoftText.T("Soft Physics 柔體物理"), SoftText.T("上傳時才套用到複本，場景中的角色不會被修改。"));
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                ML.LanguagePopup();
            }

            serializedObject.Update();
            EditorGUI.BeginChangeCheck();
            EditorGUIUtility.labelWidth = MacaronGUI.WideLabels;
            DrawSettings(serializedObject);

            advanced = MacaronGUI.InsetFoldout(advanced, SoftText.T("骨骼與網格"));
            if (advanced)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("leftBone"), new GUIContent(SoftText.T("左側骨骼（空白 = 自動）")));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("rightBone"), new GUIContent(SoftText.T("右側骨骼（空白 = 自動）")));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("bodyRenderer"), new GUIContent(SoftText.T("身體網格（空白 = 自動）")));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("excludedRenderers"), new GUIContent(SoftText.T("不要變形的網格"), SoftText.T("排除的衣服不會跟著身體變形，可能穿模。")), true);
            }
            EditorGUIUtility.labelWidth = 0f;
            if (EditorGUI.EndChangeCheck()) dirty = true;
            serializedObject.ApplyModifiedProperties();

            GUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(OpenPreview == null || EditorUtility.IsPersistent(c)))
                if (PreviewButton(SoftText.T("開啟預覽（不用進 Play Mode）"))) OpenPreview(c);
            GUILayout.Space(4f);
            DrawPlan(c);
            DrawButtons(c);
        }

        static GUIStyle previewStyle;

        // The dark skin turns every tinted button grey, so this one is drawn in the purple of the banner.
        static bool PreviewButton(string text)
        {
            if (previewStyle == null)
            {
                previewStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 15, wordWrap = true };
                foreach (GUIStyleState state in new[] { previewStyle.normal, previewStyle.hover, previewStyle.active, previewStyle.focused }) state.textColor = Color.white;
            }
            var content = new GUIContent(text);
            Rect r = GUILayoutUtility.GetRect(content, previewStyle, GUILayout.Height(48f), GUILayout.ExpandWidth(true));
            r.xMin += 3f;
            r.xMax -= 3f;
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            if (Event.current.type == EventType.Repaint)
            {
                bool over = GUI.enabled && r.Contains(Event.current.mousePosition);
                Color fill = Color.Lerp(MacaronGUI.AccentDark, MacaronGUI.Accent, over ? 0.45f : 0.2f), edge = MacaronGUI.Accent;
                if (!GUI.enabled) fill.a = edge.a = 0.4f;
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, fill, 0f, 6f);
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, edge, 1f, 6f);
            }
            return GUI.Button(r, content, previewStyle);
        }

        /// <summary>The settings themselves, shared with the preview window. The caller updates and applies the object.</summary>
        internal static void DrawSettings(SerializedObject so)
        {
            Popup(so, "quality", SoftText.T("品質"), SoftText.Qualities());
            Popup(so, "feel", SoftText.T("手感"), SoftText.Feels());
            EditorGUILayout.HelpBox(SoftText.QualityHelp((SoftQuality)so.FindProperty("quality").intValue), MessageType.None);

            SerializedProperty s = so.FindProperty("sliders");
            Percent(s, "bounce", SoftText.T("彈跳"), SoftText.T("越高晃動越慢、越大。"));
            Percent(s, "swing", SoftText.T("擺動範圍"), SoftText.T("大幅晃動時可以擺多遠。擺得越大阻力越大，不會突然停住。"));
            Percent(s, "sideways", SoftText.T("左右晃動"), SoftText.T("往左右擺的幅度。擺得越大阻力越大，不會突然停住。"));
            Percent(s, "aftershock", SoftText.T("餘震"), SoftText.T("停下後繼續晃動的時間。"));
            Percent(s, "support", SoftText.T("托高"), SoftText.T("像穿著內衣一樣支撐，越高越穩。"));
            int q = so.FindProperty("quality").intValue;
            using (new EditorGUI.DisabledScope(q == (int)SoftQuality.Low))
                Percent(s, "squash", SoftText.T("壓扁與拉伸"), SoftText.T("晃動或被推擠時的變形量。需要「中」以上。"));
            using (new EditorGUI.DisabledScope(q == (int)SoftQuality.Low || q == (int)SoftQuality.Medium))
            {
                Percent(s, "flow", SoftText.T("重力流向"), SoftText.T("側身、倒立時順著重力偏過去的量。需要「高」以上。"));
                Percent(s, "flatten", SoftText.T("重力壓扁"), SoftText.T("仰躺時被重力壓扁的量。需要「高」以上。"));
                Percent(s, "spread", SoftText.T("躺下左右偏移"), SoftText.T("只影響仰躺：沿著身體的弧線往左右兩側偏移的量，0% 是留在正上方。站立時的左右晃動不受影響。需要「高」以上。"));
                Percent(s, "lengthen", SoftText.T("重力拉長"), SoftText.T("趴下、前傾、側躺時被重力往下拉長的量。需要「高」以上。"));
            }

            using (new EditorGUI.DisabledScope(q != (int)SoftQuality.Ultra && q != (int)SoftQuality.Auto))
                EditorGUILayout.PropertyField(so.FindProperty("skinPress"), new GUIContent(SoftText.T("柔軟按壓（Skin Press）"),
                    SoftText.T("手和手臂壓到胸部時會軟軟凹陷，左右互相擠壓時會貼平。只改胸部，其他部位維持原樣。需要「最高」。")));
            using (new EditorGUI.DisabledScope((q != (int)SoftQuality.Ultra && q != (int)SoftQuality.Auto) || !so.FindProperty("skinPress").boolValue))
            using (new EditorGUI.IndentLevelScope())
                EditorGUILayout.PropertyField(so.FindProperty("divide"), new GUIContent(SoftText.T("接觸細分"),
                    SoftText.T("在被碰到的地方把網格切細（目標邊長 2 mm），凹陷的輪廓更平滑。只在 PC 版生效；材質或 Skin Press 元件已經設定過接觸細分時，沿用那邊的數值。")));

            using (new EditorGUI.DisabledScope(q != (int)SoftQuality.Ultra && q != (int)SoftQuality.Auto))
            {
                Percent(s, "arms", SoftText.T("手臂粗細"), SoftText.T("會推到胸部的手臂有多粗。100% 是依模型量出來的粗細，0% 是手臂不推胸部。袖子很蓬或手臂穿進胸部時可以調高。需要「最高」。"));
                Percent(s, "dent", SoftText.T("凹陷深度"), SoftText.T("手和手臂先壓出多深的凹陷，才把胸部推開。需要「最高」與「柔軟按壓」。"));
                Percent(s, "meet", SoftText.T("互相擠壓"), SoftText.T("左右兩側靠攏時互相壓平的量，0% 是只碰到表面。需要「最高」與「柔軟按壓」。"));
            }
            DrawLook(so, (q == (int)SoftQuality.Ultra || q == (int)SoftQuality.Auto) && so.FindProperty("skinPress").boolValue);

            Popup(so, "menu", SoftText.T("遊戲內選單"), SoftText.Menus());
            var menu = (SoftMenu)so.FindProperty("menu").intValue;
            if (menu != SoftMenu.None)
            {
#if LILMCR_MA
                int add = SoftText.MenuBits(menu, q == (int)SoftQuality.Low), used = Used(so.targetObject as MacaronSoftPhysics);
                string text = SoftText.F("在遊戲選單加入「柔體物理」，使用 {0} bit 同步參數。", add);
                int left = MacaronParamNotice.SyncedBitLimit - used - add;
                if (used >= 0) text += SoftText.F(left >= 0 ? "角色其他部分約用了 {0} / {1} bit，加入後還剩 {2} bit。" : "角色其他部分約用了 {0} / {1} bit，加入後會超過上限 {2} bit，無法上傳。請改成「不加入」，或使用 lilMCR 的參數壓縮。",
                    used, MacaronParamNotice.SyncedBitLimit, Mathf.Abs(left));
                EditorGUILayout.HelpBox(text, used >= 0 && left < 0 ? MessageType.Warning : MessageType.None);
#else
                EditorGUILayout.HelpBox(SoftText.T("遊戲內選單需要 Modular Avatar 1.10 以上，目前不會產生。"), MessageType.Warning);
#endif
            }
        }

        /// <summary>For the preview window. The caller applies the object, so this can be undone like any slider.</summary>
        internal static void DrawReset(SerializedObject so)
        {
            if (!GUILayout.Button(SoftText.T("滑桿重設"))) return;
            GUI.FocusControl(null);
            Reset(so.FindProperty("sliders"), SoftSliders.Default());
            Reset(so.FindProperty("look"), SoftPressLook.Default());
        }

        static void Reset(SerializedProperty p, object values)
        {
            foreach (System.Reflection.FieldInfo f in values.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
                if (f.FieldType == typeof(Color)) p.FindPropertyRelative(f.Name).colorValue = (Color)f.GetValue(values);
                else p.FindPropertyRelative(f.Name).floatValue = (float)f.GetValue(values);
        }

        static bool showLook = true;

        static void DrawLook(SerializedObject so, bool usable)
        {
            showLook = MacaronGUI.InsetFoldout(showLook, SoftText.T("凹陷外觀"));
            if (!showLook) return;
            SerializedProperty l = so.FindProperty("look");
            using (new EditorGUI.DisabledScope(!usable))
            using (new EditorGUI.IndentLevelScope())
            {
                Number(l, "softness", SoftText.T("邊緣柔和度"), SoftText.T("凹陷往外擴散多遠。1 是依胸部大小決定的寬度。"), 0.25f, 2f);
                Number(l, "bulge", SoftText.T("周圍隆起"), SoftText.T("凹陷周圍被擠起來的量。"), 0f, 0.5f);
                Number(l, "relief", SoftText.T("立體感"), SoftText.T("凹陷處明暗變化的強弱。"), 0f, 2f);
                Tone(l, "blush", SoftText.T("按壓泛紅"), SoftText.T("被壓住的皮膚變色的強度與顏色。"));
                Tone(l, "crease", SoftText.T("凹陷陰影"), SoftText.T("凹陷內側變暗的強度與顏色。"));
                Tone(l, "shadow", SoftText.T("接觸陰影"), SoftText.T("手和手臂靠近時落在皮膚上的陰影強度與顏色。"));
                Number(l, "shadowRange", SoftText.T("接觸陰影範圍"), SoftText.T("手和手臂離多遠就開始有陰影。"), 0.5f, 3f);
                Number(l, "shadowSoftness", SoftText.T("接觸陰影柔和度"), SoftText.T("越高陰影邊緣越淡。"), 0.3f, 2.5f);
                EditorGUILayout.LabelField(SoftText.T("只影響胸部。材質本身已開啟肌膚按壓時，沒有改過的項目沿用材質的設定。"), EditorStyles.wordWrappedMiniLabel);
            }
        }

        static void Number(SerializedProperty look, string field, string label, string tooltip, float least, float most)
        {
            EditorGUILayout.Slider(look.FindPropertyRelative(field), least, most, new GUIContent(label, tooltip));
        }

        static void Tone(SerializedProperty look, string field, string label, string tooltip)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.Slider(look.FindPropertyRelative(field), 0f, 1f, new GUIContent(label, tooltip));
                int indent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                SerializedProperty c = look.FindPropertyRelative(field + "Color");
                Rect r = GUILayoutUtility.GetRect(46f, EditorGUIUtility.singleLineHeight, GUILayout.Width(46f));
                using (new EditorGUI.PropertyScope(r, GUIContent.none, c))
                {
                    EditorGUI.BeginChangeCheck();
                    Color v = EditorGUI.ColorField(r, GUIContent.none, c.colorValue, true, false, false);
                    if (EditorGUI.EndChangeCheck()) c.colorValue = v;
                }
                EditorGUI.indentLevel = indent;
            }
        }

        static void Popup(SerializedObject so, string property, string label, string[] options)
        {
            SerializedProperty p = so.FindProperty(property);
            Rect r = EditorGUILayout.GetControlRect();
            using (var scope = new EditorGUI.PropertyScope(r, new GUIContent(label), p))
            {
                EditorGUI.BeginChangeCheck();
                int v = EditorGUI.Popup(r, scope.content.text, p.intValue, options);
                if (EditorGUI.EndChangeCheck()) p.intValue = v;
            }
        }

        static void Percent(SerializedProperty sliders, string field, string label, string tooltip)
        {
            SerializedProperty p = sliders.FindPropertyRelative(field);
            Rect r = EditorGUILayout.GetControlRect();
            using (var scope = new EditorGUI.PropertyScope(r, new GUIContent(label + " (%)", tooltip), p))
            {
                EditorGUI.BeginChangeCheck();
                float v = EditorGUI.Slider(r, scope.content, Mathf.Round(p.floatValue * 100f), 0f, 200f);
                if (EditorGUI.EndChangeCheck()) p.floatValue = Mathf.Round(v) / 100f;
            }
        }

        /// <summary>An avatar that is put away in the scene as a whole can still be uploaded.</summary>
        internal static bool Off(MacaronSoftPhysics c, Transform avatar)
        {
            for (Transform t = c.transform; t != null && t != avatar; t = t.parent)
                if (!t.gameObject.activeSelf) return true;
            return !c.enabled;
        }

        void DrawPlan(MacaronSoftPhysics c)
        {
#if !LILMCR_VRCSDK_AVATARS
            EditorGUILayout.HelpBox(SoftText.T("需要 VRChat Avatars SDK 3.7.0 以上。"), MessageType.Error);
#else
#if !LILMCR_NDMF_ANIMATOR
            EditorGUILayout.HelpBox(SoftText.T("需要 NDMF 1.8.0 以上才會套用（更新 Modular Avatar 時會一起更新）。"), MessageType.Error);
#endif
            Transform root = MacaronCore.FindAvatarRoot(c.transform);
            if (root == null || EditorUtility.IsPersistent(c))
            {
                EditorGUILayout.HelpBox(SoftText.T("請把這個元件放在角色底下。"), MessageType.Warning);
                return;
            }
            if (root.GetComponentsInChildren<MacaronSoftPhysics>(true).Length > 1)
                EditorGUILayout.HelpBox(SoftText.T("這個角色有多個 Soft Physics，只會套用第一個啟用的。"), MessageType.Warning);
            if (Off(c, root))
            {
                EditorGUILayout.HelpBox(SoftText.T("元件是關閉的，上傳時不會套用。"), MessageType.Warning);
                return;
            }
            // The analysis reads whole meshes; redo it after a change, not on every repaint.
            if (plan == null || (dirty && Event.current.type == EventType.Layout && GUIUtility.hotControl == 0))
            {
                plan = SoftPlan.Create(root.gameObject, c);
                plan.skins.Clear();
                dirty = false;
            }
            if (!plan.Ok)
            {
                EditorGUILayout.HelpBox(SoftText.F("無法套用，上傳時角色會維持原樣：{0}", SoftText.Issue(plan)), MessageType.Warning);
                return;
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(SoftText.T("上傳時的結果"), EditorStyles.boldLabel);
                Line(SoftText.F("品質：{0}", SoftText.Qualities()[(int)plan.quality]));
                Line(SoftText.F("骨骼：{0}、{1}", plan.left.main.name, plan.right.main.name));
                Line(SoftText.F("身體網格：{0}", plan.body.name));
                Line(plan.left.own.Count + plan.right.own.Count + plan.both.Count > 0
                    ? SoftText.T("沿用角色原本的 PhysBone，只在複本上改數值。")
                    : SoftText.T("角色沒有胸部 PhysBone，會在複本上新增。"));
                if (plan.Wakes)
                    Line(SoftText.T("角色原本的胸部 PhysBone 是關閉的，會在複本上打開；同一邊有好幾條、由選單挑選的則維持原樣。"));
                Line(SoftText.F("新增：PhysBone {0}、碰撞體 {1}、Contact {2}，同步參數 {3} bit", plan.add.physBones, plan.add.colliders, plan.add.contacts,
                    SoftText.MenuBits(c.menu, plan.quality == SoftQuality.Low)));
                if (plan.zoneSet != null)
                    Line(SoftText.F("左右各分成中心與下緣、內側、外側四區，外圍會稍晚跟上（最多 {0:0.#} 度）。", plan.zoneSet.Left.angle));
                else if (plan.quality >= SoftQuality.High)
                    Line(SoftText.T("沒有使用四區權重：網格的骨骼權重已滿，或「自動偵測評級」為了留在上限內而省略。"));
                if (plan.ArmsPush && plan.arms.Count > 0)
                    Line(SoftText.F("手臂：上臂半徑約 {0:0.0} cm、前臂約 {1:0.0} cm，沿用角色原有的碰撞體 {2} 個。", 100f * plan.arms[0].Radius,
                        100f * plan.arms[Mathf.Min(1, plan.arms.Count - 1)].Radius, plan.arms.FindAll(a => a.own != null).Count));
                if (plan.walls.Count > 0)
                    Line(SoftText.F("有 {0} 個碰撞體裝在身體上，會卡住胸部，所以胸部不使用它們（其他部位照常）。", plan.walls.Count));
                if (plan.skinPress)
                {
                    Line(SoftText.T(plan.designedPress > 0f ? "柔軟按壓：胸部材質會套用，左右靠攏時會互相貼平。"
                        : "柔軟按壓：胸部材質會套用。有衣服的材質不支援（不是 lilToon 或 lilMCR），那些衣服不會凹陷，左右也不會互相貼平。"));
                    var plain = new HashSet<Material>();
                    foreach (KeyValuePair<Renderer, int> s in plan.pressSlots)
                    {
                        if (s.Key == null) continue;
                        Material[] materials = s.Key.sharedMaterials;
                        // Material slots can go without any event that would have renewed the plan.
                        if (s.Value >= materials.Length) dirty = true;
                        else if (!MacaronCore.IsMacaronMaterial(materials[s.Value])) plain.Add(materials[s.Value]);
                    }
                    if (plain.Count > 0) Line(SoftText.F("使用原版 lilToon 的胸部材質（{0} 個）會在複本上換成 lilMCR 版本來產生凹陷，外觀不變，原本的材質不會被修改。", plain.Count));
                }
                else if (plan.quality >= SoftQuality.Ultra || c.quality == SoftQuality.Auto) Line(SoftText.NoDents(plan));
                if (plan.field != null && plan.quality >= SoftQuality.High) Line(SoftText.Gravity(plan.field));
                if (plan.field != null && plan.field.Limiter < 0.995f)
                    Line(SoftText.T("部分變形量已自動降低，避免衣服與身體互相穿過。"));
            }
#endif
        }

        static void Line(string text)
        {
            // No-break space: a long line without spaces (Chinese, Japanese) would leave the dot alone on its line.
            EditorGUILayout.LabelField("•\u00A0" + text, EditorStyles.wordWrappedLabel);
        }

#if LILMCR_VRCSDK_AVATARS
        // What touches: the arms, and the size of the breasts for them. Drawn on the avatar while the component is selected.
        void OnSceneGUI()
        {
            if (plan == null || !plan.Ok || dirty || !plan.ArmsPush || Event.current.type != EventType.Repaint) return;
            Handles.color = new Color(0.45f, 0.75f, 1f, 0.9f);
            foreach (SoftArm arm in plan.arms)
            {
                if (arm.bone == null) continue;
                arm.Now(out Vector3 from, out Vector3 to, out float scale);
                Vector3 along = (to - from).normalized, u = Vector3.Cross(along, Mathf.Abs(along.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Handles.DrawWireDisc(from, along, arm.fromRadius * scale);
                Handles.DrawWireDisc(to, along, arm.toRadius * scale);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 d = Quaternion.AngleAxis(90f * i, along) * u;
                    Handles.DrawLine(from + d * arm.fromRadius * scale, to + d * arm.toRadius * scale);
                }
            }
            Handles.color = new Color(1f, 0.6f, 0.8f, 0.9f);
            foreach (SoftSidePlan side in new[] { plan.left, plan.right })
            {
                if (side.main == null) continue;
                Vector3 middle = side.main.TransformPoint(side.middleLocal);
                float r = plan.BallOf(side);
                foreach (Vector3 n in new[] { Vector3.right, Vector3.up, Vector3.forward }) Handles.DrawWireDisc(middle, side.main.rotation * n, r);
            }
        }
#endif

        void DrawButtons(MacaronSoftPhysics c)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(SoftText.T("複製設定碼"))) EditorGUIUtility.systemCopyBuffer = SoftShareCode.Encode(c);
                if (GUILayout.Button(SoftText.T("貼上設定碼")))
                {
                    if (SoftShareCode.TryDecode(EditorGUIUtility.systemCopyBuffer, out SoftQuality q, out SoftFeel f, out SoftSliders s, out SoftPressLook l))
                        Change(c, "lilMCR Soft Physics Paste", () => { c.quality = q; c.feel = f; c.sliders = s; c.look = l; });
                    else
                        EditorUtility.DisplayDialog("lilMCR", SoftText.T("剪貼簿裡沒有 Soft Physics 設定碼。"), "OK");
                }
                if (GUILayout.Button(SoftText.T("滑桿重設")))
                    Change(c, "lilMCR Soft Physics Reset", () => { c.sliders = SoftSliders.Default(); c.look = SoftPressLook.Default(); });
            }
        }

        void Change(MacaronSoftPhysics c, string undo, System.Action edit)
        {
            Undo.RecordObject(c, undo);
            edit();
            EditorUtility.SetDirty(c);
            if (PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            serializedObject.Update();
            MarkDirty();
        }
    }
}
