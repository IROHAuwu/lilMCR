using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    [CustomEditor(typeof(MacaronSoftPhysics))]
    internal sealed class SoftPhysicsInspector : Editor
    {
        const string MenuPath = "Macaron/Soft Physics 揺れと柔らかさ";
        static bool advanced;

#if LILMCR_VRCSDK_AVATARS
        SoftPlan plan;
#endif
        bool dirty = true;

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
            Popup("quality", SoftText.T("品質"), SoftText.Qualities());
            Popup("feel", SoftText.T("手感"), SoftText.Feels());
            EditorGUILayout.HelpBox(SoftText.QualityHelp((SoftQuality)serializedObject.FindProperty("quality").intValue), MessageType.None);

            SerializedProperty s = serializedObject.FindProperty("sliders");
            Percent(s, "bounce", SoftText.T("彈跳"), SoftText.T("越高晃動越慢、越大。"));
            Percent(s, "swing", SoftText.T("擺動範圍"), SoftText.T("可以偏離原位的最大角度。"));
            Percent(s, "sideways", SoftText.T("左右晃動"), SoftText.T("往左右偏的角度。往內側會自動停在胸口中線之前。"));
            Percent(s, "aftershock", SoftText.T("餘震"), SoftText.T("停下後繼續晃動的時間。"));
            Percent(s, "support", SoftText.T("托高"), SoftText.T("像穿著內衣一樣支撐，越高越穩。"));
            int q = serializedObject.FindProperty("quality").intValue;
            using (new EditorGUI.DisabledScope(q == (int)SoftQuality.Low))
                Percent(s, "squash", SoftText.T("壓扁與拉伸"), SoftText.T("晃動或被推擠時的變形量。需要「中」以上。"));
            using (new EditorGUI.DisabledScope(q == (int)SoftQuality.Low || q == (int)SoftQuality.Medium))
                Percent(s, "flow", SoftText.T("重力流向"), SoftText.T("躺下、側身、前傾時順著重力流動的量。需要「高」以上。"));

            advanced = MacaronGUI.InsetFoldout(advanced, SoftText.T("骨骼與網格"));
            if (advanced)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("leftBone"), new GUIContent(SoftText.T("左側骨骼（空白 = 自動）")));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("rightBone"), new GUIContent(SoftText.T("右側骨骼（空白 = 自動）")));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("bodyRenderer"), new GUIContent(SoftText.T("身體網格（空白 = 自動）")));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("excludedRenderers"), new GUIContent(SoftText.T("不要變形的網格"), SoftText.T("排除的衣服不會跟著身體變形，可能穿模。")), true);
            }
            if (EditorGUI.EndChangeCheck()) dirty = true;
            serializedObject.ApplyModifiedProperties();

            GUILayout.Space(4f);
            DrawPlan(c);
            DrawButtons(c);
        }

        void Popup(string property, string label, string[] options)
        {
            SerializedProperty p = serializedObject.FindProperty(property);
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
            // The analysis reads whole meshes; redo it after a change, not on every repaint.
            if (plan == null || (dirty && Event.current.type == EventType.Layout))
            {
                plan = SoftPlan.Create(root.gameObject, c);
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
                if (SoftPlan.Asleep(plan.left.own) || SoftPlan.Asleep(plan.right.own) || SoftPlan.Asleep(plan.both))
                    Line(SoftText.T("角色原本的胸部 PhysBone 是關閉的，會在複本上打開；由選單或動畫開關的則維持原樣。"));
                Line(SoftText.F("新增：PhysBone {0}、碰撞體 {1}、Contact {2}，同步參數 0", plan.addPhysBones, plan.addColliders, plan.addContacts));
                if (plan.field != null && plan.field.Limiter < 0.995f)
                    Line(SoftText.F("變形量已自動降到 {0:0}%，避免衣服與身體互相穿過。", plan.field.Limiter * 100f));
            }
#endif
        }

        static void Line(string text)
        {
            EditorGUILayout.LabelField("• " + text, EditorStyles.wordWrappedLabel);
        }

        void DrawButtons(MacaronSoftPhysics c)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(SoftText.T("複製設定碼"))) EditorGUIUtility.systemCopyBuffer = SoftShareCode.Encode(c);
                if (GUILayout.Button(SoftText.T("貼上設定碼")))
                {
                    if (SoftShareCode.TryDecode(EditorGUIUtility.systemCopyBuffer, out SoftQuality q, out SoftFeel f, out SoftSliders s))
                        Change(c, "lilMCR Soft Physics Paste", () => { c.quality = q; c.feel = f; c.sliders = s; });
                    else
                        EditorUtility.DisplayDialog("lilMCR", SoftText.T("剪貼簿裡沒有 Soft Physics 設定碼。"), "OK");
                }
                if (GUILayout.Button(SoftText.T("滑桿重設")))
                    Change(c, "lilMCR Soft Physics Reset", () => c.sliders = SoftSliders.Default());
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
