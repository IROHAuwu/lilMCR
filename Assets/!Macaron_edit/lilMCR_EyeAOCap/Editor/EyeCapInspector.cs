using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.EyeAOCap
{
    [CustomEditor(typeof(MacaronEyeAOCap))]
    internal sealed class EyeCapInspector : Editor
    {
        public const string ShaderName = "Hidden/Macaron/EyeAOCapDepth";

        CapAnalysis analysis;
        string analysisKey;

        [MenuItem("Macaron/Eye AO Guard 白目のAO対策", false, 48)]
        static void AddToSelectedAvatar()
        {
            var avatar = FindAvatarRoot(Selection.activeGameObject);
            if (avatar == null)
            {
                EditorUtility.DisplayDialog("lilMCR", EyeCapText.T("請先在 Hierarchy 選擇角色。"), "OK");
                return;
            }
            var existing = avatar.GetComponentInChildren<MacaronEyeAOCap>(true);
            if (existing != null) { Selection.activeObject = existing.gameObject; EditorGUIUtility.PingObject(existing); return; }

            Transform root = MacaronContainer.EnsureRoot(avatar);
            var go = new GameObject(MacaronEyeAOCap.ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "lilMCR Eye AO Guard");
            Undo.SetTransformParent(go.transform, root, false, "lilMCR Eye AO Guard");
            var c = Undo.AddComponent<MacaronEyeAOCap>(go);
            c.sourceRenderer = GuessFace(avatar);
            if (c.sourceRenderer != null) c.blinkShapeName = GuessBlink(avatar, c.sourceRenderer);
            Selection.activeObject = go;
        }

        [MenuItem("Macaron/Eye AO Guard 白目のAO対策", true)]
        static bool AddToSelectedAvatarValidate() { return Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject); }

        internal static GameObject FindAvatarRoot(GameObject go)
        {
            if (go == null) return null;
            for (var t = go.transform; t != null; t = t.parent)
                foreach (var c in t.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") return t.gameObject;
            var anim = go.GetComponentInParent<Animator>();
            return anim != null ? anim.gameObject : go.transform.root.gameObject;
        }

        /// <summary>The face: the renderer whose mesh has vertices nearest the eyes and the most shape keys.</summary>
        internal static SkinnedMeshRenderer GuessFace(GameObject avatar)
        {
            SkinnedMeshRenderer best = null; int bestScore = -1;
            foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null) continue;
                string n = r.name.ToLowerInvariant();
                int score = r.sharedMesh.blendShapeCount;
                if (n == "body" || n.Contains("face") || n.Contains("head")) score += 1000;
                if (n.Contains("hair") || n.Contains("cloth")) score -= 1000;
                if (score > bestScore) { bestScore = score; best = r; }
            }
            return best;
        }

        internal static string GuessBlink(GameObject avatar, SkinnedMeshRenderer face)
        {
            var mesh = face.sharedMesh;
            // The descriptor's eyelid blink shape, when set.
            foreach (var c in avatar.GetComponents<Component>())
            {
                if (c == null || c.GetType().Name != "VRCAvatarDescriptor") continue;
                var so = new SerializedObject(c);
                var ids = so.FindProperty("customEyeLookSettings.eyelidsBlendshapes");
                var mesh2 = so.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh");
                if (ids != null && ids.isArray && ids.arraySize > 0 && mesh2 != null && mesh2.objectReferenceValue == face)
                {
                    int i = ids.GetArrayElementAtIndex(0).intValue;
                    if (i >= 0 && i < mesh.blendShapeCount) return mesh.GetBlendShapeName(i);
                }
            }
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                string n = mesh.GetBlendShapeName(i).ToLowerInvariant();
                if (n == "blink" || n.Contains("blink") || n.Contains("まばたき") || n == "eye_close") return mesh.GetBlendShapeName(i);
            }
            return "";
        }

        internal static void EyeBones(MacaronEyeAOCap c, out Transform left, out Transform right, out Transform head)
        {
            left = right = head = null;
            var avatar = FindAvatarRoot(c.gameObject);
            var anim = avatar != null ? avatar.GetComponent<Animator>() : null;
            if (anim == null || !anim.isHuman) return;
            left = anim.GetBoneTransform(HumanBodyBones.LeftEye);
            right = anim.GetBoneTransform(HumanBodyBones.RightEye);
            head = anim.GetBoneTransform(HumanBodyBones.Head);
        }

        CapAnalysis GetAnalysis(MacaronEyeAOCap c)
        {
            string key = c.sourceRenderer ? c.sourceRenderer.GetInstanceID() + "|" + (c.sourceRenderer.sharedMesh ? c.sourceRenderer.sharedMesh.GetInstanceID() : 0) : "0";
            key += "|" + (int)c.rimMode + "|" + c.blinkShapeName + "|" + c.weldEpsilon.ToString("R");
            foreach (var t in c.manualHoles) key += "," + t;
            if (analysis != null && key == analysisKey) return analysis;
            EyeBones(c, out var l, out var r, out var h);
            try { analysis = EyeCapBuilder.Analyze(c.sourceRenderer, c, l, r, h); }
            catch (Exception e) { analysis = new CapAnalysis(); analysis.warnings.Add(e.Message); }
            analysisKey = key;
            SceneView.RepaintAll();
            return analysis;
        }

        public override void OnInspectorGUI()
        {
            var c = (MacaronEyeAOCap)target;
            serializedObject.Update();
            ML.LanguagePopup();

            EditorGUILayout.LabelField(EyeCapText.T("眼白 AO 防止"), EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(EyeCapText.T("在眼洞上產生一片只寫入深度貼圖的隱形蓋子，世界的 AO（後處理）不會再把眼白壓暗。蓋子跟著眨眼與所有表情變形，不改變外觀。"), MessageType.None);
#if !LILMCR_NDMF
            EditorGUILayout.HelpBox(EyeCapText.T("這個元件需要 NDMF 才會在預覽與上傳時套用（安裝 Modular Avatar 等工具時會一起裝好）。"), MessageType.Warning);
#endif
            if (Shader.Find(ShaderName) == null)
                EditorGUILayout.HelpBox(EyeCapText.T("找不到眼白 AO 防止的 Shader，請重新匯入套件。"), MessageType.Error);

            EditorGUILayout.PropertyField(serializedObject.FindProperty("sourceRenderer"), new GUIContent(EyeCapText.T("臉部 Renderer")));
            if (c.sourceRenderer == null && GUILayout.Button(EyeCapText.T("自動尋找臉部")))
            {
                var avatar = FindAvatarRoot(c.gameObject);
                if (avatar != null)
                {
                    Undo.RecordObject(c, "lilMCR Eye AO Guard");
                    c.sourceRenderer = GuessFace(avatar);
                    if (c.sourceRenderer != null && string.IsNullOrEmpty(c.blinkShapeName)) c.blinkShapeName = GuessBlink(avatar, c.sourceRenderer);
                    serializedObject.Update();
                }
            }

            var mode = serializedObject.FindProperty("rimMode");
            mode.enumValueIndex = EditorGUILayout.Popup(new GUIContent(EyeCapText.T("眼洞的找法"), EyeCapText.T("自動：臉部網格在眼睛骨骼附近的開口。眨眼區域：眨眼 Shape Key 會移動的範圍。手動：在 UV 選取視窗中點選眼洞。")),
                mode.enumValueIndex, new[] { new GUIContent(EyeCapText.T("自動")), new GUIContent(EyeCapText.T("眨眼區域")), new GUIContent(EyeCapText.T("手動")) });
            if (c.rimMode == MacaronEyeAOCap.RimMode.BlinkRegion) DrawBlinkPopup(c);

            EditorGUILayout.Slider(serializedObject.FindProperty("inset"), 0f, 0.005f, new GUIContent(EyeCapText.T("往內退 (m)"), EyeCapText.T("整片蓋子往眼睛內側退的距離，保留眼瞼邊緣的深度（睫毛與眼瞼的接觸陰影）。")));
            EditorGUILayout.Slider(serializedObject.FindProperty("domeHeight"), 0f, 0.01f, new GUIContent(EyeCapText.T("中央隆起 (m)"), EyeCapText.T("蓋子中央往外隆起的高度，讓蓋子接上臉的弧度，眼睛邊緣的 AO 殘留會更少。建議 3–6 mm；0 = 平的蓋子。")));

            var output = serializedObject.FindProperty("outputMode");
            output.enumValueIndex = EditorGUILayout.Popup(new GUIContent(EyeCapText.T("輸出方式"), EyeCapText.T("獨立 Renderer：不投影，用 Modular Avatar 同步 Shape Key（建議）。子網格：加在臉部網格上，任何臉部動畫都會同步，但會跟臉一起投影。")),
                output.enumValueIndex, new[] { new GUIContent(EyeCapText.T("獨立 Renderer（建議）")), new GUIContent(EyeCapText.T("臉部子網格")) });
            if (c.outputMode == MacaronEyeAOCap.OutputMode.SeparateRenderer)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("menuToggle"), new GUIContent(EyeCapText.T("加入選單開關")));
                using (new EditorGUI.DisabledScope(!c.menuToggle))
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("defaultOn"), new GUIContent(EyeCapText.T("預設開啟")));
            }
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("weldEpsilon"), new GUIContent(EyeCapText.T("頂點合併距離 (m)")));
            serializedObject.ApplyModifiedProperties();

            GUILayout.Space(6);
            if (c.sourceRenderer != null)
            {
                var root = FindAvatarRoot(c.gameObject);
                // The build applies the first one in hierarchy order (enabled or not is checked there, not here).
                foreach (var other in root.GetComponentsInChildren<MacaronEyeAOCap>(true))
                {
                    if (other == c) break;
                    if (other.sourceRenderer == c.sourceRenderer && other.enabled && other.gameObject.activeInHierarchy)
                    {
                        EditorGUILayout.HelpBox(EyeCapText.F("{0} 已經有另一個 Eye AO Guard，這個不會套用。", c.sourceRenderer.name), MessageType.Warning);
                        break;
                    }
                }
            }
            DrawPreviewToggle(c.sourceRenderer);
            var a = GetAnalysis(c);
            DrawAnalysis(c, a);
        }

        /// <summary>
        /// The NDMF Scene preview builds the lid on every change and is heavy, so it runs only after the user turns it
        /// on here and only while this Inspector is showing the component: it is switched off again when the
        /// Inspector goes away (another object selected, window closed, scripts reloaded). The switch lives in the
        /// NDMF assembly and is reached by name so this Inspector works without NDMF too.
        /// </summary>
        static System.Reflection.PropertyInfo PreviewSwitch(out object owner)
        {
            owner = null;
            var type = Type.GetType("lilMCR.EyeAOCap.EyeCapPreviewFilter, lilMCR.EyeAOCap.NDMF");
            var node = type?.GetField("Toggle", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(null);
            owner = node?.GetType().GetProperty("IsEnabled")?.GetValue(node);
            return owner?.GetType().GetProperty("Value");
        }

        static void SetPreview(bool on)
        {
            object owner;
            var prop = PreviewSwitch(out owner);
            if (prop == null || (bool)prop.GetValue(owner) == on) return;
            prop.SetValue(owner, on);
            SceneView.RepaintAll();
        }

        void OnEnable() { SetPreview(false); }    // a value left on from an earlier session never starts by itself
        void OnDisable() { SetPreview(false); }

        static void DrawPreviewToggle(SkinnedMeshRenderer face)
        {
            object owner;
            var prop = PreviewSwitch(out owner);
            if (prop == null) return;
            bool on = (bool)prop.GetValue(owner);
            if (face != null && face.sharedMesh != null && face.sharedMaterials.Length > face.sharedMesh.subMeshCount)
            {
                if (on) SetPreview(false);
                EditorGUILayout.HelpBox(EyeCapText.T("臉部有額外材質欄位，為保留原本的額外 Pass，此處不顯示合併預覽。"), MessageType.Info);
                return;
            }
            var label = on ? EyeCapText.T("停止 Scene 預覽") : EyeCapText.T("在 Scene 中預覽蓋子");
            if (GUILayout.Button(label, GUILayout.Height(24))) SetPreview(!on);
            EditorGUILayout.LabelField(on ? EyeCapText.T("選擇其他物件時預覽會自動關閉。") : EyeCapText.T("預覽預設關閉（計算較重）。上傳時一定會套用。"), EditorStyles.wordWrappedMiniLabel);
        }

        void DrawBlinkPopup(MacaronEyeAOCap c)
        {
            var mesh = c.sourceRenderer ? c.sourceRenderer.sharedMesh : null;
            if (mesh == null) return;
            var names = new string[mesh.blendShapeCount];
            for (int i = 0; i < names.Length; i++) names[i] = mesh.GetBlendShapeName(i);
            int cur = Array.IndexOf(names, c.blinkShapeName);
            int next = EditorGUILayout.Popup(EyeCapText.T("眨眼 Shape Key"), cur, names);
            if (next != cur && next >= 0)
            {
                Undo.RecordObject(c, "lilMCR Eye AO Guard");
                c.blinkShapeName = names[next];
                serializedObject.Update();
            }
        }

        void DrawAnalysis(MacaronEyeAOCap c, CapAnalysis a)
        {
            foreach (var w in a.warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            foreach (var w in a.notes) EditorGUILayout.HelpBox(w, MessageType.Info);
            if (a.mesh == null) return;
            int lids = EyeCapBuilder.UsesLidPatch(a, c) ? a.LidCount : EyeCapBuilder.ChosenOutlines(a, c).Count;
            if (lids > 0)
                EditorGUILayout.HelpBox(EyeCapText.F("會在 {0} 個眼洞加上蓋子（Scene 中以綠色顯示）。", lids), MessageType.Info);

            if (c.rimMode != MacaronEyeAOCap.RimMode.Manual) return;
            EditorGUILayout.HelpBox(EyeCapText.T("在 UV 選取視窗中點選皮膚 UV 上的眼洞，洞的外框就是蓋子的形狀。"), MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(EyeCapText.T("開啟 UV 選取視窗"), GUILayout.Height(26))) EyeCapUvWindow.Open(c);
                EditorGUILayout.LabelField(EyeCapText.F("已選 {0} 個眼洞", c.manualHoles.Count), GUILayout.Width(140));
            }
        }

        void OnSceneGUI()
        {
            var c = (MacaronEyeAOCap)target;
            if (c.sourceRenderer == null) return;
            var a = GetAnalysis(c);
            if (a.mesh == null || a.world == null) return;
            var chosen = new HashSet<int[]>(EyeCapBuilder.ChosenOutlines(a, c));
            Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
            Handles.color = Color.green;
            foreach (var o in chosen) DrawLoop(a, o, 4f);
            if (EyeCapBuilder.UsesLidPatch(a, c) && a.lidTriangles.Count > 0)
            {
                // Outline of the eyelid patch (its open edges).
                var count = new Dictionary<long, int>();
                for (int i = 0; i + 2 < a.lidTriangles.Count; i += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int p = a.lidTriangles[i + k], q = a.lidTriangles[i + (k + 1) % 3];
                        long key = p < q ? ((long)p << 32) | (uint)q : ((long)q << 32) | (uint)p;
                        count.TryGetValue(key, out int m); count[key] = m + 1;
                    }
                foreach (var pair in count)
                {
                    if (pair.Value != 1) continue;
                    int p = (int)(pair.Key >> 32), q = (int)(pair.Key & 0xffffffff);
                    Handles.DrawAAPolyLine(3f, a.world[p], a.world[q]);
                }
            }
        }

        static void DrawLoop(CapAnalysis a, int[] loop, float width)
        {
            var pts = new Vector3[loop.Length + 1];
            for (int i = 0; i < loop.Length; i++) pts[i] = a.world[loop[i]];
            pts[loop.Length] = pts[0];
            Handles.DrawAAPolyLine(width, pts);
        }
    }
}
