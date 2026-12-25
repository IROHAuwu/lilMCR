using System;
using System.Collections.Generic;
using System.IO;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Dedicated Presets tab UI: user saved preset library, adaptive head-to-body ratio presets (2.5-8 heads),
    /// common anime archetype presets, and JSON import/export utilities.
    /// </summary>
    internal sealed class BodyStudioPresetView
    {
        private enum FilterTab
        {
            All = 0,
            User = 1,
            HeadRatio = 2,
            Anime = 3,
        }

        private FilterTab filter = FilterTab.All;
        private string searchQuery = "";
        private string saveNameInput = "";
        private string saveDescInput = "";

        private string editingPresetId;
        private string renameNameInput = "";
        private string renameDescInput = "";

        private bool showUserSection = true;
        private bool showHeadRatioSection = true;
        private bool showAnimeSection = true;

        private List<BodyStudioPresetData> cachedHeadPresets;
        private List<BodyStudioPresetData> cachedAnimePresets;

        private GUIStyle cardTitleStyle;
        private GUIStyle cardDescStyle;
        private GUIStyle statPillStyle;
        private GUIStyle summaryStyle;

        public void SyncDefaultSaveName(GameObject avatar)
        {
            if (string.IsNullOrWhiteSpace(saveNameInput) && avatar != null)
            {
                saveNameInput = avatar.name + "_Custom";
            }
        }

        public void Draw(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            BodyEstimatedMetrics baseMetrics,
            BodyBaselineProfile baselineProfile,
            float availableWidth,
            Action<BodyStudioPresetData> applyPreset,
            Action<string> setActiveName,
            Action<string, MessageType> setBanner)
        {
            InitStyles();
            SyncDefaultSaveName(avatarRoot);

            if (cachedHeadPresets == null) cachedHeadPresets = BodyStudioPreset.GetHeadRatioPresets();
            if (cachedAnimePresets == null) cachedAnimePresets = BodyStudioPreset.GetAnimeArchetypePresets();
            IReadOnlyList<BodyStudioPresetData> userPresets = BodyStudioUserPresetStore.LoadAll();

            DrawQuickSaveCard(draft, availableWidth, applyPreset, setActiveName, setBanner);
            GUILayout.Space(4f);
            DrawBaselineProfileBanner(baselineProfile);
            GUILayout.Space(4f);
            DrawFilterBar(availableWidth, userPresets.Count, cachedHeadPresets.Count, cachedAnimePresets.Count);
            GUILayout.Space(6f);

            bool showUser = filter == FilterTab.All || filter == FilterTab.User;
            bool showHead = filter == FilterTab.All || filter == FilterTab.HeadRatio;
            bool showAnime = filter == FilterTab.All || filter == FilterTab.Anime;

            if (showUser)
            {
                DrawUserPresetsSection(userPresets, draft, availableWidth, applyPreset, setActiveName, setBanner);
                GUILayout.Space(6f);
            }

            if (showHead)
            {
                DrawHeadRatioSection(avatarRoot, boneMap, draft, baseMetrics, availableWidth, applyPreset);
                GUILayout.Space(6f);
            }

            if (showAnime)
            {
                DrawAnimeArchetypeSection(avatarRoot, boneMap, draft, availableWidth, applyPreset);
            }
        }

        private void DrawBaselineProfileBanner(BodyBaselineProfile bp)
        {
            if (!bp.IsValid) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string summary = bp.HasMeasuredBodyWidths
                    ? BodyStudioLocalization.F(
                        "模型基準量測：身高 {0:0.0}cm · {1:0.0}頭身 · 肩寬 {2:0.0}cm · 腰寬 {3:0.0}cm · 臀寬 {4:0.0}cm",
                        bp.HeightMeters * 100f,
                        bp.HeadRatio,
                        bp.ShoulderSpanMeters * 100f,
                        bp.WaistWidthMeters * 100f,
                        bp.HipWidthMeters * 100f)
                    : BodyStudioLocalization.F(
                        "模型基準量測：身高 {0:0.0}cm · {1:0.0}頭身 · 肩寬 {2:0.0}cm（預設將依原模型自動換算）",
                        bp.HeightMeters * 100f,
                        bp.HeadRatio,
                        bp.ShoulderSpanMeters * 100f);
                EditorGUILayout.LabelField(summary, EditorStyles.wordWrappedMiniLabel);
            }
        }

        // One button of a row that breaks into the next line instead of making the whole window wider.
        // used: width of the buttons that are already on this line. usual: fixed width, 0 = share the line.
        private static bool FlowButton(string key, ref float used, float availableWidth, float usual = 0f)
        {
            string text = BodyStudioLocalization.T(key);
            float width = Mathf.Max(usual, Mathf.Ceil(EditorStyles.miniButton.CalcSize(new GUIContent(text)).x));
            if (used > 0f && used + width > availableWidth - 40f)
            {
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                used = 0f;
            }
            used += width + 4f;
            return GUILayout.Button(text, EditorStyles.miniButton, usual > 0f ? GUILayout.Width(width) : GUILayout.ExpandWidth(true));
        }

        private void DrawQuickSaveCard(
            BodyStudioDraft draft,
            float availableWidth,
            Action<BodyStudioPresetData> applyPreset,
            Action<string> setActiveName,
            Action<string, MessageType> setBanner)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("儲存目前比例為我的預設"), EditorStyles.boldLabel);
                float nameWidth = Mathf.Max(64f, Mathf.Ceil(EditorStyles.label.CalcSize(new GUIContent(BodyStudioLocalization.T("預設名稱"))).x) + 2f);

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(BodyStudioLocalization.T("預設名稱"), GUILayout.Width(nameWidth));
                    saveNameInput = EditorGUILayout.TextField(saveNameInput);

                    Color prevBg = GUI.backgroundColor;
                    GUI.backgroundColor = MacaronGUI.Mint;
                    if (GUILayout.Button(BodyStudioLocalization.T("＋ 儲存新預設"), MacaronGUI.FitWidth(BodyStudioLocalization.T("＋ 儲存新預設"), GUI.skin.button, 104f), GUILayout.Height(19f)))
                    {
                        string chosenName = string.IsNullOrWhiteSpace(saveNameInput)
                            ? "Custom_" + DateTime.Now.ToString("MMdd_HHmm")
                            : saveNameInput.Trim();
                        BodyStudioPresetData saved = BodyStudioUserPresetStore.SaveNew(chosenName, saveDescInput, draft);
                        if (saved != null)
                        {
                            setActiveName?.Invoke(saved.name);
                            saveDescInput = "";
                            setBanner?.Invoke(BodyStudioLocalization.F("已儲存自訂預設：{0}", saved.name), MessageType.Info);
                        }
                        else
                        {
                            setBanner?.Invoke(BodyStudioLocalization.T("儲存失敗，請確認檔案權限或路徑是否唯讀。"), MessageType.Error);
                        }
                    }
                    GUI.backgroundColor = prevBg;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(BodyStudioLocalization.T("備註說明"), GUILayout.Width(nameWidth));
                    saveDescInput = EditorGUILayout.TextField(saveDescInput);
                }

                GUILayout.Space(2f);

                using (new EditorGUILayout.HorizontalScope())
                {
                    float used = 0f;
                    if (FlowButton("從剪貼簿匯入", ref used, availableWidth))
                    {
                        if (BodyStudioPreset.TryFromJson(EditorGUIUtility.systemCopyBuffer, out BodyStudioPresetData data, out string err))
                        {
                            BodyStudioPresetData imported = BodyStudioUserPresetStore.ImportPreset(data);
                            if (imported != null)
                            {
                                applyPreset?.Invoke(imported);
                                setBanner?.Invoke(BodyStudioLocalization.F("已匯入並套用預設：{0}", imported.name), MessageType.Info);
                            }
                            else
                            {
                                setBanner?.Invoke(BodyStudioLocalization.T("儲存失敗，請確認檔案權限或路徑是否唯讀。"), MessageType.Error);
                            }
                        }
                        else
                        {
                            setBanner?.Invoke(BodyStudioLocalization.F("無法解析剪貼簿中的 JSON：{0}", BodyStudioLocalization.T(err)), MessageType.Warning);
                        }
                    }

                    if (FlowButton("匯入 JSON 檔…", ref used, availableWidth))
                    {
                        EditorApplication.delayCall += () =>
                        {
                            string path = EditorUtility.OpenFilePanel(
                                BodyStudioLocalization.T("開啟 JSON 檔案…"),
                                BodyStudioUserPresetStore.GetExistingInitialDirectory(),
                                "json");
                            if (string.IsNullOrEmpty(path)) return;
                            try
                            {
                                string json = File.ReadAllText(path);
                                if (BodyStudioPreset.TryFromJson(json, out BodyStudioPresetData data, out string err))
                                {
                                    BodyStudioPresetData imported = BodyStudioUserPresetStore.ImportPreset(data);
                                    if (imported != null)
                                    {
                                        applyPreset?.Invoke(imported);
                                        setBanner?.Invoke(BodyStudioLocalization.F("已載入預設檔案：{0}", Path.GetFileName(path)), MessageType.Info);
                                    }
                                    else
                                    {
                                        setBanner?.Invoke(BodyStudioLocalization.T("儲存失敗，請確認檔案權限或路徑是否唯讀。"), MessageType.Error);
                                    }
                                }
                                else
                                {
                                    setBanner?.Invoke(BodyStudioLocalization.F("無法載入預設檔案：{0}", BodyStudioLocalization.T(err)), MessageType.Warning);
                                }
                            }
                            catch (Exception ex)
                            {
                                setBanner?.Invoke(BodyStudioLocalization.F("無法載入預設檔案：{0}", ex.Message), MessageType.Warning);
                            }
                        };
                    }

                    if (FlowButton("複製 JSON", ref used, availableWidth))
                    {
                        EditorGUIUtility.systemCopyBuffer = BodyStudioPreset.ToJson(draft, saveNameInput);
                        setBanner?.Invoke(BodyStudioLocalization.T("已匯出預設 JSON 至剪貼簿。"), MessageType.Info);
                    }

                    if (FlowButton("另存檔案…", ref used, availableWidth))
                    {
                        string saveNameCopy = saveNameInput;
                        string defaultName = (string.IsNullOrWhiteSpace(saveNameCopy) ? "BodyStudio_Preset" : saveNameCopy.Trim()) + ".json";
                        BodyStudioDraft draftSnapshot = draft != null ? draft.Clone() : BodyStudioDraft.Default();
                        EditorApplication.delayCall += () =>
                        {
                            string path = EditorUtility.SaveFilePanel(
                                BodyStudioLocalization.T("另存 JSON 檔案…"),
                                BodyStudioUserPresetStore.GetExistingInitialDirectory(),
                                defaultName,
                                "json");
                            if (string.IsNullOrEmpty(path)) return;
                            string json = BodyStudioPreset.ToJson(draftSnapshot, saveNameCopy).Replace("\r\n", "\n").Replace("\r", "\n");
                            if (!json.EndsWith("\n", StringComparison.Ordinal)) json += "\n";
                            File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
                            string assetPath = BodyStudioUserPresetStore.ToAssetPath(path);
                            if (!string.IsNullOrEmpty(assetPath))
                                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                            BodyStudioUserPresetStore.InvalidateCache();
                            setBanner?.Invoke(BodyStudioLocalization.F("已儲存預設檔案：{0}", Path.GetFileName(path)), MessageType.Info);
                        };
                    }

                    if (FlowButton("開啟資料夾", ref used, availableWidth))
                    {
                        EditorApplication.delayCall += () => BodyStudioUserPresetStore.RevealInUnityProject();
                    }
                }
            }
        }

        private void DrawFilterBar(float availableWidth, int userCount, int headCount, int animeCount)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string[] labels =
                {
                    BodyStudioLocalization.T("全部"),
                    BodyStudioLocalization.F("我的預設 ({0})", userCount),
                    BodyStudioLocalization.F("頭身比例 ({0})", headCount),
                    BodyStudioLocalization.F("動漫體型 ({0})", animeCount),
                };
                filter = (FilterTab)MacaronGUI.Toolbar((int)filter, labels, EditorGUIUtility.currentViewWidth - availableWidth, 21f);
            }

            GUILayout.Space(3f);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("搜尋"), MacaronGUI.FitWidth(BodyStudioLocalization.T("搜尋"), EditorStyles.label, 36f));
                searchQuery = EditorGUILayout.TextField(searchQuery);
                if (!string.IsNullOrEmpty(searchQuery) && GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22f)))
                {
                    searchQuery = "";
                    GUI.FocusControl(null);
                }
            }
        }

        private void DrawUserPresetsSection(
            IReadOnlyList<BodyStudioPresetData> userPresets,
            BodyStudioDraft draft,
            float availableWidth,
            Action<BodyStudioPresetData> applyPreset,
            Action<string> setActiveName,
            Action<string, MessageType> setBanner)
        {
            showUserSection = MacaronGUI.ParentFoldout(
                BodyStudioLocalization.F("我的自訂預設 ({0})", userPresets.Count),
                showUserSection);
            if (!showUserSection) return;

            if (userPresets.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    BodyStudioLocalization.T("尚未儲存任何自訂預設。調整好比例後，可於上方輸入名稱並點擊「＋ 儲存新預設」，預設會儲存在 Unity 專案內（Assets/!Macaron_edit/UserPresets/BodyStudio）。"),
                    MessageType.Info);
                return;
            }

            int shown = 0;
            for (int i = 0; i < userPresets.Count; i++)
            {
                BodyStudioPresetData p = userPresets[i];
                if (!MatchesSearch(p.name, p.description)) continue;
                shown++;

                bool isActive = draft != null && string.Equals(draft.activePresetName, p.name, StringComparison.Ordinal);
                bool isEditing = string.Equals(editingPresetId, p.id, StringComparison.Ordinal);

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    if (isEditing)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            renameNameInput = EditorGUILayout.TextField(renameNameInput);
                            if (GUILayout.Button(BodyStudioLocalization.T("儲存"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("儲存"), EditorStyles.miniButton, 48f)))
                            {
                                if (BodyStudioUserPresetStore.Rename(p.id, renameNameInput, renameDescInput))
                                {
                                    if (isActive) setActiveName?.Invoke(renameNameInput.Trim());
                                    editingPresetId = null;
                                }
                            }
                            if (GUILayout.Button(BodyStudioLocalization.T("取消"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("取消"), EditorStyles.miniButton, 48f)))
                            {
                                editingPresetId = null;
                            }
                        }
                        renameDescInput = EditorGUILayout.TextField(renameDescInput);
                    }
                    else
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            string title = isActive ? "★ " + p.name : p.name;
                            EditorGUILayout.LabelField(title, cardTitleStyle);
                            GUILayout.FlexibleSpace();
                            if (!string.IsNullOrEmpty(p.savedAtUtc))
                            {
                                GUILayout.Label(p.savedAtUtc, statPillStyle);
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(p.description))
                        {
                            EditorGUILayout.LabelField(p.description, cardDescStyle);
                        }

                        EditorGUILayout.LabelField(FormatPresetSummary(p), summaryStyle);

                        GUILayout.Space(2f);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            float used = 0f;
                            Color prev = GUI.backgroundColor;
                            if (isActive) GUI.backgroundColor = MacaronGUI.Mint;
                            if (FlowButton("預覽套用", ref used, availableWidth, 68f))
                            {
                                applyPreset?.Invoke(p.Clone());
                            }
                            GUI.backgroundColor = prev;

                            if (FlowButton("覆蓋目前", ref used, availableWidth, 68f))
                            {
                                string presetId = p.id;
                                string presetName = p.name;
                                string presetDesc = p.description;
                                BodyStudioDraft draftSnapshot = draft != null ? draft.Clone() : BodyStudioDraft.Default();
                                EditorApplication.delayCall += () =>
                                {
                                    if (EditorUtility.DisplayDialog(
                                        BodyStudioLocalization.T("覆蓋預設確認"),
                                        BodyStudioLocalization.F("確定要以目前的體型比例覆蓋「{0}」嗎？", presetName),
                                        BodyStudioLocalization.T("確定覆蓋"),
                                        BodyStudioLocalization.T("取消")))
                                    {
                                        bool ok = BodyStudioUserPresetStore.Overwrite(presetId, presetName, presetDesc, draftSnapshot);
                                        if (ok)
                                            setBanner?.Invoke(BodyStudioLocalization.F("已更新自訂預設：{0}", presetName), MessageType.Info);
                                        else
                                            setBanner?.Invoke(BodyStudioLocalization.T("儲存失敗，請確認檔案權限或路徑是否唯讀。"), MessageType.Error);
                                    }
                                };
                            }

                            if (FlowButton("重命名", ref used, availableWidth, 54f))
                            {
                                editingPresetId = p.id;
                                renameNameInput = p.name;
                                renameDescInput = p.description ?? "";
                            }

                            if (FlowButton("複製 JSON", ref used, availableWidth, 68f))
                            {
                                EditorGUIUtility.systemCopyBuffer = BodyStudioPreset.ToJson(p.main, p.fine, p.name);
                                setBanner?.Invoke(BodyStudioLocalization.T("已匯出預設 JSON 至剪貼簿。"), MessageType.Info);
                            }

                            GUILayout.FlexibleSpace();

                            if (GUILayout.Button(BodyStudioLocalization.T("刪除"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("刪除"), EditorStyles.miniButton, 46f)))
                            {
                                string presetId = p.id;
                                string presetName = p.name;
                                EditorApplication.delayCall += () =>
                                {
                                    if (EditorUtility.DisplayDialog(
                                        BodyStudioLocalization.T("刪除預設確認"),
                                        BodyStudioLocalization.F("確定要刪除自訂預設「{0}」嗎？此操作無法復原。", presetName),
                                        BodyStudioLocalization.T("刪除"),
                                        BodyStudioLocalization.T("取消")))
                                    {
                                        if (BodyStudioUserPresetStore.Delete(presetId))
                                            setBanner?.Invoke(BodyStudioLocalization.F("已刪除自訂預設：{0}", presetName), MessageType.Info);
                                    }
                                };
                            }
                        }
                    }
                }
            }

            if (shown == 0)
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("找不到符合搜尋條件的自訂預設。"), EditorStyles.miniLabel);
            }
        }

        private void DrawHeadRatioSection(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            BodyEstimatedMetrics baseMetrics,
            float availableWidth,
            Action<BodyStudioPresetData> applyPreset)
        {
            showHeadRatioSection = MacaronGUI.ParentFoldout(
                BodyStudioLocalization.T("常見頭身比例預設（自動換算目前角色）"),
                showHeadRatioSection);
            if (!showHeadRatioSection) return;

            if (baseMetrics.IsValid)
            {
                EditorGUILayout.LabelField(
                    BodyStudioLocalization.F("角色原始基準：{0:0.0} 頭身（點擊卡片將依目前骨架自動求解目標頭身比）", baseMetrics.OriginalHeadRatio),
                    EditorStyles.wordWrappedMiniLabel);
            }

            DrawPresetCardGrid(cachedHeadPresets, draft, availableWidth, preset =>
            {
                BodyStudioPresetData solved = SolveFromRestPose(avatarRoot, boneMap, preset);
                solved.name = BodyStudioLocalization.T(preset.name);
                applyPreset?.Invoke(solved);
            });
        }

        private void DrawAnimeArchetypeSection(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            float availableWidth,
            Action<BodyStudioPresetData> applyPreset)
        {
            showAnimeSection = MacaronGUI.ParentFoldout(
                BodyStudioLocalization.T("常見動漫人物體型預設（依目前模型自動換算）"),
                showAnimeSection);
            if (!showAnimeSection) return;

            DrawPresetCardGrid(cachedAnimePresets, draft, availableWidth, preset =>
            {
                BodyStudioPresetData solved = preset.targets.useAdaptiveTargets
                    ? SolveFromRestPose(avatarRoot, boneMap, preset)
                    : preset.Clone();
                solved.name = BodyStudioLocalization.T(preset.name);
                applyPreset?.Invoke(solved);
            });
        }

        // The solver measures the skeleton as it stands in the scene.
        private static BodyStudioPresetData SolveFromRestPose(GameObject avatarRoot, BodyBoneMap boneMap, BodyStudioPresetData preset)
        {
            BodyStudioPosePreview.Stop();
            return BodyStudioBoneResolver.SolveAdaptivePreset(avatarRoot, boneMap, preset);
        }

        private void DrawPresetCardGrid(
            List<BodyStudioPresetData> presets,
            BodyStudioDraft draft,
            float availableWidth,
            Action<BodyStudioPresetData> onClick)
        {
            var filtered = new List<BodyStudioPresetData>(presets.Count);
            for (int i = 0; i < presets.Count; i++)
            {
                BodyStudioPresetData p = presets[i];
                string locName = BodyStudioLocalization.T(p.name);
                string locDesc = BodyStudioLocalization.T(p.description);
                if (MatchesSearch(p.name, p.description) || MatchesSearch(locName, locDesc))
                    filtered.Add(p);
            }

            if (filtered.Count == 0)
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("找不到符合搜尋條件的預設。"), EditorStyles.miniLabel);
                return;
            }

            int cols = availableWidth >= 410f ? 2 : 1;
            float colWidth = cols == 2 ? Mathf.Max(140f, (availableWidth - 28f) * 0.5f) : 0f;
            for (int i = 0; i < filtered.Count; i += cols)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int c = 0; c < cols; c++)
                    {
                        int idx = i + c;
                        if (idx >= filtered.Count)
                        {
                            if (cols == 2) GUILayout.Space(colWidth);
                            continue;
                        }

                        DrawBuiltInPresetCard(filtered[idx], draft, colWidth, onClick);
                    }
                }
            }
        }

        private void DrawBuiltInPresetCard(
            BodyStudioPresetData preset,
            BodyStudioDraft draft,
            float fixedWidth,
            Action<BodyStudioPresetData> onClick)
        {
            string locName = BodyStudioLocalization.T(preset.name);
            string locDesc = BodyStudioLocalization.T(preset.description);
            bool isActive = draft != null && (
                string.Equals(draft.activePresetName, locName, StringComparison.Ordinal) ||
                string.Equals(draft.activePresetName, preset.name, StringComparison.Ordinal));

            Color prevBg = GUI.backgroundColor;
            if (isActive) GUI.backgroundColor = new Color(0.75f, 0.96f, 0.88f, 1f);

            GUILayoutOption widthOpt = fixedWidth > 1f ? GUILayout.Width(fixedWidth) : GUILayout.ExpandWidth(true);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, widthOpt, GUILayout.MinHeight(66f)))
            {
                GUI.backgroundColor = prevBg;

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField((isActive ? "✓ " : "") + locName, cardTitleStyle, GUILayout.MinWidth(60f));
                    if (preset.targetHeadRatio > 0.1f)
                    {
                        GUILayout.Label(preset.targetHeadRatio.ToString("0.#") + "H", statPillStyle, GUILayout.Width(34f));
                    }
                }

                if (!string.IsNullOrEmpty(locDesc))
                {
                    EditorGUILayout.LabelField(locDesc, cardDescStyle);
                }

                EditorGUILayout.LabelField(FormatPresetSummary(preset), summaryStyle);

                GUILayout.Space(2f);
                if (GUILayout.Button(BodyStudioLocalization.T("預覽套用"), EditorStyles.miniButton))
                {
                    onClick?.Invoke(preset);
                }
            }
        }

        private bool MatchesSearch(string name, string desc)
        {
            if (string.IsNullOrWhiteSpace(searchQuery)) return true;
            string q = searchQuery.Trim();
            if (!string.IsNullOrEmpty(name) && name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(desc) && desc.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static string FormatPresetSummary(BodyStudioPresetData p)
        {
            if (p.targets.useAdaptiveTargets)
            {
                if (p.targets.targetHeightMeters > 0.30f)
                {
                    return BodyStudioLocalization.F(
                        "目標 {0:0}cm · {1:0.#}頭身 · 腿長比 {2:0}% · 胸 {3:0}%",
                        p.targets.targetHeightMeters * 100f,
                        p.targets.targetHeadRatio,
                        p.targets.targetLegRatio * 100f,
                        p.main.breastSize.EffectiveLeft * 100f);
                }
                if (p.targets.targetHeadRatio > 0.1f)
                {
                    return BodyStudioLocalization.F(
                        "目標 {0:0.#}頭身 · 腿長比 {1:0}%（自動求解目前模型）",
                        p.targets.targetHeadRatio,
                        p.targets.targetLegRatio * 100f);
                }
            }

            return BodyStudioLocalization.F(
                "身高 {0:0}% · 頭 {1:0}% · 胸 {2:0}% · 腰 {3:0}% · 腿 {4:0}%",
                p.main.overallHeight * 100f,
                p.main.headSize * 100f,
                p.main.breastSize.EffectiveLeft * 100f,
                p.main.torsoWaistWidth * 100f,
                p.main.legLength.EffectiveLeft * 100f);
        }

        private void InitStyles()
        {
            if (cardTitleStyle == null)
            {
                cardTitleStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    wordWrap = true,
                };
            }
            if (cardDescStyle == null)
            {
                cardDescStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            }
            if (statPillStyle == null)
            {
                statPillStyle = new GUIStyle(EditorStyles.miniLabel);
                statPillStyle.normal.textColor = EditorGUIUtility.isProSkin
                    ? new Color(0.68f, 0.78f, 0.88f, 1f)
                    : new Color(0.25f, 0.32f, 0.48f, 1f);
                summaryStyle = new GUIStyle(statPillStyle) { wordWrap = true };
            }
        }
    }
}
