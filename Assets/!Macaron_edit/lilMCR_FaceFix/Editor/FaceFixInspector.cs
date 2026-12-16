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
            // Rescan once when the component is opened (replaces the global hierarchy-change flush).
            FaceFixAnalyzer.InvalidateCache();
            FaceFixPreviewState.InspectorShown(target as MacaronFaceFix);
            Undo.undoRedoPerformed += OnUndo;
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndo;
            var c = target as MacaronFaceFix;
            if (c != null) FaceFixPreviewState.ClearTestFor(c);
            FaceFixPreviewState.InspectorHidden(c);
        }

        void OnUndo()
        {
            FaceFixAnalyzer.InvalidateCache();
            Repaint();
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
            EditorGUILayout.HelpBox(FaceFixText.T("需要 NDMF。未安裝時請使用「永久燒入」。"), MessageType.Warning);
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
                    int mode = EditorGUILayout.Popup(
                        new GUIContent(FaceFixText.T("運作模式"), FaceFixText.T("非破壞：建置時抵銷改編。燒入基準：建置時把改編寫入網格，表情動畫不會蓋掉改編。")),
                        modeProp.enumValueIndex,
                        new[] { new GUIContent(FaceFixText.T("非破壞")), new GUIContent(FaceFixText.T("燒入基準")) });
                    if (mode != modeProp.enumValueIndex) modeProp.enumValueIndex = mode;

                    EditorGUILayout.PropertyField(serializedObject.FindProperty("fixEyes"), new GUIContent(FaceFixText.T("修正閉眼")));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("fixMouth"), new GUIContent(FaceFixText.T("修正嘴巴")));

                    serializedObject.ApplyModifiedProperties();
                    DrawBlinkAnchorPopup(c, a);

                    GUILayout.Space(6f);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        searchQuery = EditorGUILayout.TextField(searchQuery, EditorStyles.toolbarSearchField);
                        if (GUILayout.Button(FaceFixText.T("重新掃描"), GUILayout.Width(80)))
                        {
                            FaceFixAnalyzer.InvalidateCache();
                            GUIUtility.ExitGUI();
                        }
                        bool hasOverrides = c.forcedModifiers.Count > 0 || c.excludedModifiers.Count > 0
                            || c.forcedTargets.Count > 0 || c.excludedTargets.Count > 0;
                        using (new EditorGUI.DisabledScope(!hasOverrides))
                        {
                            if (GUILayout.Button(FaceFixText.T("重設"), GUILayout.Width(56)))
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

                    showModifiers = EditorGUILayout.Foldout(showModifiers, FaceFixText.F("改編鍵（{0}）", a.selectedModifierCount), true);
                    if (showModifiers) DrawModifiersList(c, a);

                    showTargets = EditorGUILayout.Foldout(showTargets, FaceFixText.F("修正目標（{0}）", a.selectedTargetCount), true);
                    if (showTargets) DrawTargetsList(c, a);


                    GUILayout.Space(6f);
                    serializedObject.Update();
                    EditorGUILayout.IntSlider(serializedObject.FindProperty("maskSmoothRings"), 0, 4, new GUIContent(FaceFixText.T("遮罩柔邊")));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("eyeballPenetrationGuard"), new GUIContent(FaceFixText.T("防眼球穿模")));
                    using (new EditorGUI.DisabledScope(!c.eyeballPenetrationGuard))
                        EditorGUILayout.Slider(serializedObject.FindProperty("eyeballMargin"), 0f, 0.004f, new GUIContent(FaceFixText.T("眼球間距 (m)")));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("includeLowConfidenceTargets"), new GUIContent(FaceFixText.T("包含低信心目標")));
                    if (a.cache.hasTriturboFt)
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("excludeTriturboManagedShapes"), new GUIContent(FaceFixText.T("避開 Triturbo FTF 管理的鍵")));
                    serializedObject.ApplyModifiedProperties();
                }
            }

            showPermanentBake = MacaronGUI.InsetFoldout(showPermanentBake, FaceFixText.T("永久燒入"));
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
                EditorGUILayout.HelpBox(FaceFixText.F("眨眼基準鍵「{0}」權重為 {1:0.#}%，請歸零。", a.blinkAnchorName, a.blinkAnchorSceneWeight), MessageType.Warning);
            }

            if (a.anyBakeConflict && c.applyMode == MacaronFaceFix.ApplyMode.NonDestructive && !a.cache.hasTriturboFt)
            {
                // say only the reason that applies (a key at 100 is not "out of range")
                string why = a.animZeroModifierCount > 0 && a.overdrivenModifierCount > 0
                    ? FaceFixText.F("{0} 個改編鍵會被表情動畫歸零、{1} 個超出 0–100，建議改用燒入基準。", a.animZeroModifierCount, a.overdrivenModifierCount)
                    : a.overdrivenModifierCount > 0
                        ? FaceFixText.F("{0} 個改編鍵超出 0–100，建議改用燒入基準。", a.overdrivenModifierCount)
                        : FaceFixText.F("{0} 個改編鍵會被表情動畫歸零，建議改用燒入基準。", a.animZeroModifierCount);
                EditorGUILayout.HelpBox(why, MessageType.Warning);
                if (GUILayout.Button(FaceFixText.T("改用燒入基準"), GUILayout.Height(22)))
                {
                    Undo.RecordObject(c, "lilMCR Face Fix Mode");
                    c.applyMode = MacaronFaceFix.ApplyMode.BakeBase;
                    EditorUtility.SetDirty(c);
                }
            }
            if (a.selectedTargetCount == 0 && a.selectedModifierCount > 0 && !c.includeLowConfidenceTargets)
                EditorGUILayout.HelpBox(FaceFixText.T("找不到要修正的鍵。眨眼只閉一半時，在「進階設定」開啟「包含低信心目標」。"), MessageType.Warning);

            DrawFtWarnings(c, a);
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
                EditorGUILayout.LabelField(FaceFixText.T("離開此元件時自動關閉。"), EditorStyles.centeredGreyMiniLabel);
                if (c.IsPermanentBakeActive)
                    EditorGUILayout.LabelField(FaceFixText.T("已永久燒入，Scene 顯示的就是結果。"), EditorStyles.wordWrappedMiniLabel);

                if (nextOn && !c.IsPermanentBakeActive)
                {
                    var targetNames = new List<string> { FaceFixText.T("（無）") };
                    for (int i = 0; i < a.targets.Count; i++)
                        if (a.targets[i].effectiveTarget) targetNames.Add(a.targets[i].name);

                    string curName = FaceFixPreviewState.TargetComponentId == c.GetInstanceID()
                        ? FaceFixPreviewState.TestShapeName : "";
                    int idx = string.IsNullOrEmpty(curName) ? 0 : targetNames.IndexOf(curName);
                    if (idx < 0) idx = 0;

                    int nextIdx = EditorGUILayout.Popup(FaceFixText.T("測試目標"), idx, targetNames.ToArray());
                    float curW = FaceFixPreviewState.TargetComponentId == c.GetInstanceID() ? FaceFixPreviewState.TestWeight : 0f;
                    float nextW = EditorGUILayout.Slider(FaceFixText.T("權重 (%)"), curW, 0f, 100f);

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
                    EditorGUILayout.LabelField(FaceFixText.T("沒有改編鍵。"), EditorStyles.miniLabel);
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

        // Face tracking / MMD: only the cases that need an action (detection reports are not shown).
        void DrawFtWarnings(MacaronFaceFix c, FaceFixAnalysis a)
        {
            bool nonDestructive = c.applyMode == MacaronFaceFix.ApplyMode.NonDestructive;
            if (nonDestructive && !a.cache.hasTriturboFt && !a.anyBakeConflict && a.mmdConflictModifierCount > 0)
            {
                EditorGUILayout.HelpBox(FaceFixText.F("{0} 個改編鍵使用 MMD 共通名稱，在 MMD 世界可能被歸零。", a.mmdConflictModifierCount), MessageType.Warning);
                if (GUILayout.Button(FaceFixText.T("改用燒入基準"), GUILayout.Height(22)))
                {
                    Undo.RecordObject(c, "lilMCR Face Fix Mode");
                    c.applyMode = MacaronFaceFix.ApplyMode.BakeBase;
                    EditorUtility.SetDirty(c);
                }
            }
            if (a.cache.hasTriturboFt && a.hasTriturboBakeConflict)
                EditorGUILayout.HelpBox(FaceFixText.T("使用 Triturbo FTF 時請選「非破壞」。"), MessageType.Warning);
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
                    EditorGUILayout.HelpBox(FaceFixText.T("使用 FermataFT 時請勿永久燒入。"), MessageType.Warning);
                }
                if (c.IsPermanentBakeActive)
                {
                    EditorGUILayout.LabelField(FaceFixText.T("已套用永久燒入。"), EditorStyles.miniBoldLabel);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(FaceFixText.T("永久燒入"), GUILayout.Height(24)))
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
