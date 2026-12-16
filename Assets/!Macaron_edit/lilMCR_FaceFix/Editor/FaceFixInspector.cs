using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.FaceFix
{
    [CustomEditor(typeof(MacaronFaceFix))]
    internal sealed class FaceFixInspector : Editor
    {
        bool showModifiers;
        bool showTargets;
        bool showPermanentBake;
        bool showAdvanced;
        static GUIStyle s_previewButton;
        string searchQuery = "";
        Vector2 modScroll;
        Vector2 tgtScroll;

        [MenuItem(MacaronCore.MenuRoot + "Face Fix 顔のシェイプ修正", false, 52)]
        static void AddToSelectedAvatar()
        {
            GameObject avatar = FindAvatarRoot(Selection.activeGameObject);
            if (avatar == null)
            {
                EditorUtility.DisplayDialog("lilMCR", FaceFixText.T("請先在 Hierarchy 選擇角色。"), "OK");
                return;
            }
            MacaronFaceFix existing = avatar.GetComponentInChildren<MacaronFaceFix>(true);
            if (existing != null)
            {
                Selection.activeObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing);
                return;
            }

            Transform root = MacaronContainer.EnsureRoot(avatar);
            var go = new GameObject(MacaronFaceFix.ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "lilMCR Face Fix");
            Undo.SetTransformParent(go.transform, root, false, "lilMCR Face Fix");
            var comp = Undo.AddComponent<MacaronFaceFix>(go);
            comp.faceRenderer = GuessFace(avatar);
            Selection.activeObject = go;
        }

        [MenuItem(MacaronCore.MenuRoot + "Face Fix 顔のシェイプ修正", true)]
        static bool AddToSelectedAvatarValidate() =>
            Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject);

        internal static GameObject FindAvatarRoot(GameObject go)
        {
            if (go == null) return null;
            for (Transform t = go.transform; t != null; t = t.parent)
                foreach (Component c in t.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") return t.gameObject;
            var anim = go.GetComponentInParent<Animator>();
            return anim != null ? anim.gameObject : go.transform.root.gameObject;
        }

        internal static SkinnedMeshRenderer GuessFace(GameObject avatar)
        {
            SkinnedMeshRenderer best = null;
            int bestScore = -1;
            foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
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

        void OnEnable()
        {
            FaceFixPreviewState.InspectorShown();
        }

        void OnDisable()
        {
            var c = target as MacaronFaceFix;
            if (c != null) FaceFixPreviewState.ClearTestFor(c);
            FaceFixPreviewState.InspectorHidden();
        }

        FaceFixAnalysis GetAnalysis(MacaronFaceFix c)
        {
            Mesh m = c.IsPermanentBakeActive && c.originalMeshBackup != null
                ? c.originalMeshBackup
                : (c.faceRenderer != null ? c.faceRenderer.sharedMesh : null);
            GameObject avatarRoot = FindAvatarRoot(c.gameObject);
            return FaceFixAnalyzer.Analyze(avatarRoot, c, c.faceRenderer, m);
        }

        // Same look as the other lilMCR components (Eye AO Guard). Kept short: pick the face and it previews. Only the
        // required step is numbered and only problems that need the user show up front; optional parts are folded.
        public override void OnInspectorGUI()
        {
            var c = (MacaronFaceFix)target;
            serializedObject.Update();

            MacaronGUI.Banner("lilMCR Face Fix · " + FaceFixText.T("臉部形態修正"), FaceFixText.T("修正臉部改編造成的閉眼與口型破圖。"));
            ML.LanguagePopup();
#if !LILMCR_NDMF
            EditorGUILayout.HelpBox(FaceFixText.T("這個元件需要 NDMF 才會在非破壞模式套用；若未安裝 NDMF，可使用下方的「永久燒入」。"), MessageType.Warning);
#endif
            GUILayout.Space(4f);

            FaceFixAnalysis a = null;

            // 1. Face
            MacaronGUI.Step(1, FaceFixText.T("臉部"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("faceRenderer"), new GUIContent(FaceFixText.T("臉部 Renderer")));
                if (c.faceRenderer == null && GUILayout.Button(FaceFixText.T("自動尋找臉部")))
                {
                    GameObject avatar = FindAvatarRoot(c.gameObject);
                    if (avatar != null)
                    {
                        Undo.RecordObject(c, "lilMCR Face Fix");
                        c.faceRenderer = GuessFace(avatar);
                        serializedObject.Update();
                    }
                }
                if (c.faceRenderer != null)
                {
                    GameObject root = FindAvatarRoot(c.gameObject);
                    if (root != null)
                    {
                        foreach (MacaronFaceFix other in root.GetComponentsInChildren<MacaronFaceFix>(true))
                        {
                            if (other == c) break;
                            if (other.faceRenderer == c.faceRenderer && other.enabled && other.gameObject.activeInHierarchy)
                            {
                                EditorGUILayout.HelpBox(FaceFixText.F("{0} 已經有另一個 Face Fix，這個元件不會重複套用。", c.faceRenderer.name), MessageType.Warning);
                                break;
                            }
                        }
                    }
                }

                // Applied before the analysis, so a renderer picked this frame is the one analyzed and warned about.
                serializedObject.ApplyModifiedProperties();
                if (c.faceRenderer != null && c.faceRenderer.sharedMesh != null)
                {
                    a = GetAnalysis(c);
                    DrawProblems(c, a);
                }
            }
            if (a == null)
            {
                EditorGUILayout.HelpBox(FaceFixText.T("請指定臉部的 Skinned Mesh Renderer。"), MessageType.Info);
                return;
            }
            GUILayout.Space(8f);

#if LILMCR_NDMF
            // Preview: one big button (on by default), the test pose right under it.
            DrawPreviewTester(c, a);
            GUILayout.Space(8f);
#endif

            showAdvanced = MacaronGUI.InsetFoldout(showAdvanced, FaceFixText.T("進階設定"));
            if (showAdvanced)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(FaceFixText.T("修正方式"), EditorStyles.boldLabel);
                    serializedObject.Update();
                    var modeProp = serializedObject.FindProperty("applyMode");
                    modeProp.enumValueIndex = EditorGUILayout.Popup(
                        new GUIContent(FaceFixText.T("運作模式")),
                        modeProp.enumValueIndex,
                        new[]
                        {
                            new GUIContent(FaceFixText.T("非破壞 (NDMF 建置時抵銷)")),
                            new GUIContent(FaceFixText.T("燒入基準 (NDMF 建置時將改編寫入基礎網格)"))
                        });

                    EditorGUILayout.PropertyField(serializedObject.FindProperty("fixEyes"), new GUIContent(FaceFixText.T("修正眨眼／閉眼表情")));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("fixMouth"), new GUIContent(FaceFixText.T("同時修正口型／Viseme")));

                    serializedObject.ApplyModifiedProperties();
                    DrawBlinkAnchorPopup(c, a);

                    GUILayout.Space(6f);
                    EditorGUILayout.LabelField(FaceFixText.T("偵測結果"), EditorStyles.boldLabel);
                    EditorGUILayout.HelpBox(
                        FaceFixText.F("偵測到：{0} 個改編鍵、{1} 個待修目標（自動排除 {2} 個眼球／高光頂點）。",
                            a.selectedModifierCount, a.selectedTargetCount, a.eyeballVertexCount),
                        MessageType.Info);
                    DrawFtCompatibilityUI(c, a, true, false);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        searchQuery = EditorGUILayout.TextField(FaceFixText.T("搜尋 Shape Key"), searchQuery);
                        if (GUILayout.Button(FaceFixText.T("重新掃描"), GUILayout.Width(86)))
                        {
                            FaceFixAnalyzer.InvalidateCache();
                            GUIUtility.ExitGUI();
                        }
                        bool hasOverrides = c.forcedModifiers.Count > 0 || c.excludedModifiers.Count > 0
                            || c.forcedTargets.Count > 0 || c.excludedTargets.Count > 0;
                        using (new EditorGUI.DisabledScope(!hasOverrides))
                        {
                            if (GUILayout.Button(FaceFixText.T("重設手動調整"), GUILayout.Width(108)))
                            {
                                Undo.RecordObject(c, "lilMCR Face Fix Reset Overrides");
                                c.forcedModifiers.Clear();
                                c.excludedModifiers.Clear();
                                c.forcedTargets.Clear();
                                c.excludedTargets.Clear();
                                EditorUtility.SetDirty(c);
                            }
                        }
                    }

                    showModifiers = EditorGUILayout.Foldout(showModifiers, FaceFixText.F("改編鍵清單 ({0} 已選)", a.selectedModifierCount), true);
                    if (showModifiers) DrawModifiersList(c, a);

                    showTargets = EditorGUILayout.Foldout(showTargets, FaceFixText.F("修復目標清單 ({0} 已選)", a.selectedTargetCount), true);
                    if (showTargets) DrawTargetsList(c, a);


                    GUILayout.Space(6f);
                    EditorGUILayout.LabelField(FaceFixText.T("幾何與防呆設定"), EditorStyles.boldLabel);
                    serializedObject.Update();
                    EditorGUILayout.IntSlider(serializedObject.FindProperty("maskSmoothRings"), 0, 4, new GUIContent(FaceFixText.T("軟遮罩柔邊圈數")));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("eyeballPenetrationGuard"), new GUIContent(FaceFixText.T("眼球球面防穿模")));
                    using (new EditorGUI.DisabledScope(!c.eyeballPenetrationGuard))
                        EditorGUILayout.Slider(serializedObject.FindProperty("eyeballMargin"), 0f, 0.004f, new GUIContent(FaceFixText.T("眼球安全間距 (m)")));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("includeLowConfidenceTargets"), new GUIContent(FaceFixText.T("包含低信心度目標（半睜眼／特殊表情）")));
                    if (a.cache.hasTriturboFt)
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("excludeTriturboManagedShapes"), new GUIContent(FaceFixText.T("自動避開 Triturbo FTF 已管理的改編鍵（防雙重抵銷）")));
                    serializedObject.ApplyModifiedProperties();

                    EditorGUILayout.HelpBox(
                        FaceFixText.T("與 Eye AO Guard／Sheer Hair 相容：本工具會在建置前段優先完成 BlendShape 修復，後續防眼白 AO 與瀏海透視可無縫承接。"),
                        MessageType.None);
                }
            }

            showPermanentBake = MacaronGUI.InsetFoldout(showPermanentBake, FaceFixText.T("永久燒入（選用／無 NDMF 環境）"));
            if (showPermanentBake)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawPermanentBakeUI(c, a);
            }
        }

        // Only what the user has to act on: wrong anchor weight, modifiers animation would reset, nothing to repair.
        void DrawProblems(MacaronFaceFix c, FaceFixAnalysis a)
        {
            if (a.hasBlinkAnchorWarning)
            {
                EditorGUILayout.HelpBox(
                    FaceFixText.F("場景上的基準眨眼鍵「{0}」目前權重為 {1:0.#}%（非 0）。系統已將其排除於改編鍵之外；請確認是否為誤留預覽值。",
                        a.blinkAnchorName, a.blinkAnchorSceneWeight),
                    MessageType.Warning);
            }

            if (a.anyBakeConflict && c.applyMode == MacaronFaceFix.ApplyMode.NonDestructive && !a.cache.hasTriturboFt)
            {
                EditorGUILayout.HelpBox(
                    FaceFixText.F("偵測到 {0} 個改編鍵會被動畫歸零，或數值超出 0–100。建議切換為「燒入基準」，否則表情動畫會蓋掉您的臉部改編。", a.conflictModifierCount),
                    MessageType.Warning);
                if (GUILayout.Button(FaceFixText.T("改用燒入基準"), GUILayout.Height(22)))
                {
                    Undo.RecordObject(c, "lilMCR Face Fix Mode");
                    c.applyMode = MacaronFaceFix.ApplyMode.BakeBase;
                    EditorUtility.SetDirty(c);
                }
            }
            if (a.selectedTargetCount == 0 && a.selectedModifierCount > 0 && !c.includeLowConfidenceTargets)
                EditorGUILayout.HelpBox(FaceFixText.T("有改編鍵但沒有找到修復目標。若眨眼鍵本身只閉一半，請在「進階設定」開啟「包含低信心度目標」，或在修復目標清單手動指定。"), MessageType.Warning);

            DrawFtCompatibilityUI(c, a, false, true);
        }

        void DrawBlinkAnchorPopup(MacaronFaceFix c, FaceFixAnalysis a)
        {
            Mesh mesh = a.mesh;
            int sc = mesh.blendShapeCount;
            var labels = new string[sc + 1];
            labels[0] = string.IsNullOrEmpty(a.blinkAnchorName)
                ? FaceFixText.T("自動偵測")
                : $"{FaceFixText.T("自動偵測")} ({a.blinkAnchorName})";
            int cur = 0;
            for (int i = 0; i < sc; i++)
            {
                string sn = mesh.GetBlendShapeName(i);
                labels[i + 1] = sn;
                if (!string.IsNullOrEmpty(c.blinkAnchorOverride) && string.Equals(sn, c.blinkAnchorOverride, StringComparison.Ordinal))
                    cur = i + 1;
            }
            int next = EditorGUILayout.Popup(FaceFixText.T("眨眼基準鍵"), cur, labels);
            if (next != cur)
            {
                Undo.RecordObject(c, "lilMCR Face Fix Anchor");
                c.blinkAnchorOverride = next == 0 ? "" : labels[next];
                EditorUtility.SetDirty(c);
            }
        }

        void DrawPreviewTester(MacaronFaceFix c, FaceFixAnalysis a)
        {
#if LILMCR_NDMF
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool prevOn = FaceFixPreviewState.UserWantsPreview;
                if (s_previewButton == null)
                    s_previewButton = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fontSize = 13 };
                Color oldBg = GUI.backgroundColor;
                GUI.backgroundColor = prevOn ? MacaronGUI.AccentDark : MacaronGUI.Accent;
                string label = prevOn ? "■  " + FaceFixText.T("停止預覽") : "▶  " + FaceFixText.T("Scene 預覽");
                if (GUILayout.Button(label, s_previewButton, GUILayout.Height(30f))) FaceFixPreviewState.SetPreviewEnabled(!prevOn);
                GUI.backgroundColor = oldBg;
                bool nextOn = FaceFixPreviewState.UserWantsPreview;
                EditorGUILayout.LabelField(FaceFixText.T("離開此元件時自動關閉，回來時自動開啟。"), EditorStyles.centeredGreyMiniLabel);

                if (nextOn && !c.IsPermanentBakeActive)
                {
                    var targetNames = new List<string> { "(None)" };
                    for (int i = 0; i < a.targets.Count; i++)
                        if (a.targets[i].effectiveTarget) targetNames.Add(a.targets[i].name);

                    string curName = FaceFixPreviewState.TargetComponentId == c.GetInstanceID()
                        ? FaceFixPreviewState.TestShapeName : "";
                    int idx = string.IsNullOrEmpty(curName) ? 0 : targetNames.IndexOf(curName);
                    if (idx < 0) idx = 0;

                    int nextIdx = EditorGUILayout.Popup(FaceFixText.T("測試目標"), idx, targetNames.ToArray());
                    float curW = FaceFixPreviewState.TargetComponentId == c.GetInstanceID() ? FaceFixPreviewState.TestWeight : 0f;
                    float nextW = EditorGUILayout.Slider(FaceFixText.T("預覽權重 (%)"), curW, 0f, 100f);

                    string chosenName = nextIdx <= 0 ? "" : targetNames[nextIdx];
                    if (nextIdx != idx && nextIdx > 0 && Mathf.Approximately(nextW, 0f)) nextW = 100f;
                    if (nextIdx == 0) nextW = 0f;
                    FaceFixPreviewState.SetTestState(c, chosenName, nextW);
                }
            }
#endif
        }

        bool MatchesSearch(string name) =>
            string.IsNullOrEmpty(searchQuery) || name.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0;

        void DrawModifiersList(MacaronFaceFix c, FaceFixAnalysis a)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (a.modifiers.Count == 0)
                {
                    EditorGUILayout.LabelField(FaceFixText.T("找不到非零權重的改編鍵（目前臉部維持預設形狀）。"), EditorStyles.miniLabel);
                }
                else
                {
                    modScroll = EditorGUILayout.BeginScrollView(modScroll, GUILayout.MaxHeight(180f));
                    for (int i = 0; i < a.modifiers.Count; i++)
                    {
                        ShapeEntryInfo m = a.modifiers[i];
                        if (!MatchesSearch(m.name)) continue;
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            bool next = EditorGUILayout.ToggleLeft($"{m.name} ({m.sceneWeight:0.#}%)", m.effectiveModifier);
                            if (next != m.effectiveModifier)
                            {
                                Undo.RecordObject(c, "lilMCR Face Fix Toggle Modifier");
                                SetOverride(c.forcedModifiers, c.excludedModifiers, m.name, next, m.autoEyeModifier || m.autoMouthModifier);
                                EditorUtility.SetDirty(c);
                            }
                            if (m.hasAnimZeroConflict)
                                GUILayout.Label(FaceFixText.T("動畫衝突"), EditorStyles.miniBoldLabel, GUILayout.Width(68));
                            else if (m.isMmdWorldConflict)
                                GUILayout.Label(FaceFixText.T("MMD衝突"), EditorStyles.miniBoldLabel, GUILayout.Width(68));
                            if (m.isOverdriven)
                                GUILayout.Label(FaceFixText.T("超限值"), EditorStyles.miniBoldLabel, GUILayout.Width(58));
                        }
                    }
                    EditorGUILayout.EndScrollView();
                }

                DrawAddShapePopup(c, a, forModifier: true);
            }
        }

        void DrawTargetsList(MacaronFaceFix c, FaceFixAnalysis a)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                tgtScroll = EditorGUILayout.BeginScrollView(tgtScroll, GUILayout.MaxHeight(200f));
                for (int i = 0; i < a.targets.Count; i++)
                {
                    ShapeEntryInfo t = a.targets[i];
                    if (!MatchesSearch(t.name)) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool next = EditorGUILayout.ToggleLeft(t.name, t.effectiveTarget);
                        if (next != t.effectiveTarget)
                        {
                            Undo.RecordObject(c, "lilMCR Face Fix Toggle Target");
                            SetOverride(c.forcedTargets, c.excludedTargets, t.name, next, t.autoTarget);
                            EditorUtility.SetDirty(c);
                        }
                        string badge = FormatSideBadge(t);
                        GUILayout.Label(badge, EditorStyles.miniLabel, GUILayout.Width(92));
                    }
                }
                EditorGUILayout.EndScrollView();

                DrawAddShapePopup(c, a, forModifier: false);
            }
        }

        void DrawAddShapePopup(MacaronFaceFix c, FaceFixAnalysis a, bool forModifier)
        {
            var candidates = new List<string> { FaceFixText.T("＋ 手動加入 Shape Key...") };
            var listed = new HashSet<string>(StringComparer.Ordinal);
            var source = forModifier ? a.modifiers : a.targets;
            for (int i = 0; i < source.Count; i++) listed.Add(source[i].name);

            for (int i = 0; i < a.shapes.Count; i++)
            {
                ShapeEntryInfo s = a.shapes[i];
                if (listed.Contains(s.name)) continue;
                if (forModifier && !s.isModifierCandidate) continue;
                if (!forModifier && s.effectiveModifier) continue;
                candidates.Add(s.name);
            }
            if (candidates.Count <= 1) return;

            int picked = EditorGUILayout.Popup(0, candidates.ToArray());
            if (picked > 0)
            {
                string chosen = candidates[picked];
                Undo.RecordObject(c, "lilMCR Face Fix Add Override");
                if (forModifier)
                    SetOverride(c.forcedModifiers, c.excludedModifiers, chosen, true, false);
                else
                    SetOverride(c.forcedTargets, c.excludedTargets, chosen, true, false);
                EditorUtility.SetDirty(c);
            }
        }

        static string FormatSideBadge(ShapeEntryInfo t)
        {
            string ft = (t.isNativeFtShape || t.isStandardFtShape) ? "[FT] "
                : (t.isVrcStandardShape ? "[VRC] "
                : (t.isMmdStandardShape ? "[MMD] " : ""));
            if ((t.side & TargetSide.Mouth) != 0 && (t.side & TargetSide.Both) == 0)
                return ft + FaceFixText.T("口部");
            if ((t.side & TargetSide.Both) == TargetSide.Both)
                return ft + FaceFixText.T("雙眼");
            if ((t.side & TargetSide.Left) != 0)
                return ft + FaceFixText.T("左眼");
            if ((t.side & TargetSide.Right) != 0)
                return ft + FaceFixText.T("右眼");
            return ft + (t.targetForced ? FaceFixText.T("覆寫") : FaceFixText.T("自動"));
        }

        void DrawFtCompatibilityUI(MacaronFaceFix c, FaceFixAnalysis a, bool info, bool warnings)
        {
            if (info && (a.cache.HasAnyFtSystem || a.cache.hasVrcStandardShapes || a.cache.hasMmdStandardShapes))
            {
                var systems = new List<string>(7);
                bool hasFt = a.cache.HasAnyFtSystem;
                if (a.cache.hasVrcNativeFt) systems.Add("VRChat Native FT");
                if (a.cache.hasFermataFt) systems.Add("FermataFT");
                if (a.cache.hasTriturboFt) systems.Add("Triturbo FTF");
                string stdList = FaceFixStandardFt.FormatStandardsList(a.cache.detectedFtStandards);
                if (!string.IsNullOrEmpty(stdList)) systems.Add(stdList);
                if (hasFt && systems.Count == 0 && (a.cache.hasOtherFtPlugin || a.cache.hasFtFxParameters))
                    systems.Add("FX / Plugin FT");
                if (a.cache.hasVrcStandardShapes) systems.Add("VRChat (vrc.*)");
                if (a.cache.hasMmdStandardShapes) systems.Add("MMD");

                if (a.ftProtectedShapeCount > 0)
                {
                    EditorGUILayout.HelpBox(
                        FaceFixText.F("已偵測標準規範 ({0})：保留全部 Shape Key 名稱與索引，並自動保護 {1} 個非閉眼／加成型／組合修正型鍵避免雙重抵銷或誤判。",
                            string.Join(" / ", systems), a.ftProtectedShapeCount),
                        MessageType.Info);
                }
                else
                {
                    EditorGUILayout.HelpBox(
                        FaceFixText.F("已偵測標準規範 ({0})：保留全部 Shape Key 名稱與索引，與眼動、口型及外部動畫完全相容。",
                            string.Join(" / ", systems)),
                        MessageType.Info);
                }
            }
            if (warnings && a.mmdConflictModifierCount > 0 && c.applyMode == MacaronFaceFix.ApplyMode.NonDestructive && !a.cache.hasTriturboFt)
            {
                EditorGUILayout.HelpBox(
                    FaceFixText.F("偵測到 {0} 個改編鍵使用 MMD 共通名稱（如 じと目／笑い／困る／あ 等）：進入 MMD 世界跳舞時可能會被世界動畫歸零。若常去 MMD 世界，建議改用「燒入基準」模式。",
                        a.mmdConflictModifierCount),
                    MessageType.Warning);
                if (!a.anyBakeConflict && GUILayout.Button(FaceFixText.T("改用燒入基準"), GUILayout.Height(22)))
                {
                    Undo.RecordObject(c, "lilMCR Face Fix Mode");
                    c.applyMode = MacaronFaceFix.ApplyMode.BakeBase;
                    EditorUtility.SetDirty(c);
                }
            }
            if (a.cache.hasTriturboFt)
            {
                if (info && a.triturboSkippedModifierCount > 0)
                {
                    EditorGUILayout.HelpBox(
                        FaceFixText.F("偵測到 Triturbo FTF，已自動略過 {0} 個交由其處理的改編鍵。", a.triturboSkippedModifierCount),
                        MessageType.Info);
                }
                if (warnings && a.hasTriturboBakeConflict)
                {
                    EditorGUILayout.HelpBox(
                        FaceFixText.T("偵測到 Triturbo FTF：建議維持「非破壞」模式（Triturbo FTF 在 Generating 階段讀取場景權重，若使用「燒入基準」會比它更晚執行）。"),
                        MessageType.Warning);
                }
            }
        }

        static void SetOverride(List<string> forced, List<string> excluded, string name, bool wantActive, bool autoDefault)
        {
            forced.Remove(name);
            excluded.Remove(name);
            if (wantActive && !autoDefault) forced.Add(name);
            else if (!wantActive && autoDefault) excluded.Add(name);
        }

        void DrawPermanentBakeUI(MacaronFaceFix c, FaceFixAnalysis a)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (a.cache.hasFermataNdmfMeshPatch)
                {
                    EditorGUILayout.HelpBox(
                        FaceFixText.T("偵測到 FermataFT NDMF 網格修補：請勿使用「永久燒入」（會改變原始頂點雜湊並導致 FermataFT 驗證失敗）；請改用上方 NDMF 非破壞模式。"),
                        MessageType.Warning);
                }
                if (c.IsPermanentBakeActive)
                {
                    EditorGUILayout.HelpBox(FaceFixText.T("已套用永久燒入網格；建置時會跳過 NDMF 重複處理。可隨時按下方按鈕還原原始網格。"), MessageType.Info);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(FaceFixText.T("永久燒入為 Mesh 資產"), GUILayout.Height(24)))
                    {
                        if (EditorUtility.DisplayDialog(
                            FaceFixText.T("確定永久燒入"),
                            FaceFixText.T("這會在 Assets/lilMCR/FaceFix/ 建立新 Mesh 資產並指派給角色（原始 FBX 不會被修改，之後也可按還原恢復）。是否繼續？"),
                            FaceFixText.T("繼續"),
                            FaceFixText.T("取消")))
                        {
                            GameObject root = FindAvatarRoot(c.gameObject);
                            if (FaceFixBuilder.BakePermanentAsset(root, c, out string msg))
                                EditorUtility.DisplayDialog("lilMCR Face Fix", FaceFixText.F("已完成永久燒入：{0}", msg), "OK");
                            else
                                EditorUtility.DisplayDialog("lilMCR Face Fix", msg, "OK");
                        }
                    }
                    using (new EditorGUI.DisabledScope(!c.IsPermanentBakeActive && c.originalMeshBackup == null))
                    {
                        if (GUILayout.Button(FaceFixText.T("還原原始 Mesh"), GUILayout.Height(24)))
                        {
                            FaceFixBuilder.RestorePermanentAsset(c);
                            EditorUtility.DisplayDialog("lilMCR Face Fix", FaceFixText.T("已還原原始 Mesh 與權重。"), "OK");
                        }
                    }
                }
            }
        }
    }
}
