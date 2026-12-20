using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Compact Inspector for MacaronBodyStudio with status summary and prominent Open Body Studio button.
    /// </summary>
    [CustomEditor(typeof(MacaronBodyStudio))]
    internal sealed class BodyStudioInspector : Editor
    {
        private static readonly BodyStudioRegionId[] AllRegions =
        {
            BodyStudioRegionId.OverallHeight,
            BodyStudioRegionId.Head,
            BodyStudioRegionId.Neck,
            BodyStudioRegionId.Shoulders,
            BodyStudioRegionId.Chest,
            BodyStudioRegionId.TorsoWaist,
            BodyStudioRegionId.Hips,
            BodyStudioRegionId.UpperArm,
            BodyStudioRegionId.LowerArm,
            BodyStudioRegionId.Hand,
            BodyStudioRegionId.UpperLeg,
            BodyStudioRegionId.LowerLeg,
            BodyStudioRegionId.Foot,
        };

        private bool cacheInitialized;
        private bool cacheDirty = true;
        private GameObject cachedAvatarRoot;
        private int cachedStudioId;
        private string cachedStateKey;
        private int cachedClothCount;
        private int cachedWarningCount;

        private void OnEnable()
        {
            cacheDirty = true;
            EditorApplication.hierarchyChanged += MarkCacheDirty;
            liltoon_MCR.MacaronUndoHelper.Subscribe(MarkCacheDirty);
        }

        private void OnDisable()
        {
            EditorApplication.hierarchyChanged -= MarkCacheDirty;
            liltoon_MCR.MacaronUndoHelper.Unsubscribe(MarkCacheDirty);
        }

        private void MarkCacheDirty()
        {
            cacheDirty = true;
        }

        private static string BuildInspectorStateKey(MacaronBodyStudio studio)
        {
            unchecked
            {
                int excludedHash = 17;
                if (studio.cloth != null && studio.cloth.excludedRenderers != null)
                {
                    for (int i = 0; i < studio.cloth.excludedRenderers.Count; i++)
                    {
                        Renderer r = studio.cloth.excludedRenderers[i];
                        excludedHash = excludedHash * 31 + (r != null ? r.GetInstanceID() : 0);
                    }
                }
                int bodyRefHash = 17;
                if (studio.cloth != null && studio.cloth.bodyReferenceRenderers != null)
                {
                    for (int i = 0; i < studio.cloth.bodyReferenceRenderers.Count; i++)
                    {
                        Renderer r = studio.cloth.bodyReferenceRenderers[i];
                        bodyRefHash = bodyRefHash * 31 + (r != null ? r.GetInstanceID() : 0);
                    }
                }
                bool clothOn = studio.cloth != null && studio.cloth.enabled;
                bool toggleOn = studio.toggle != null && studio.toggle.enabled;
                int toggleMode = studio.toggle != null ? (int)studio.toggle.mode : 0;
                BodyProtectionSettings prot = studio.protection;
                bool syncCC = prot != null && prot.syncConstraintsAndContacts;
                bool syncSps = prot != null && prot.syncSpsContactRadius;
                bool obScale = prot != null && prot.enableObliqueBoneScale;
                return (clothOn ? "1|" : "0|")
                    + excludedHash + "|"
                    + bodyRefHash + "|"
                    + (toggleOn ? "1|" : "0|")
                    + toggleMode + "|"
                    + (syncCC ? "1|" : "0|")
                    + (syncSps ? "1|" : "0|")
                    + (obScale ? "1|" : "0|")
                    + (studio.fine.HasNonUniformHeadScale ? "1|" : "0|")
                    + (studio.IsDefault() ? "1" : "0");
            }
        }

        private void RefreshInspectorCache(MacaronBodyStudio studio, GameObject avatarRoot, string stateKey)
        {
            cachedClothCount = 0;
            cachedWarningCount = 0;

            if (avatarRoot != null && !EditorUtility.IsPersistent(avatarRoot))
            {
                if (studio.cloth != null && studio.cloth.enabled)
                {
                    BodyClothingClassification cls = BodyStudioClothingDetector.Detect(avatarRoot, studio, estimateClearance: false);
                    if (cls != null && cls.ClothingTargets != null)
                    {
                        for (int i = 0; i < cls.ClothingTargets.Count; i++)
                        {
                            if (!cls.ClothingTargets[i].IsExcludedByUser) cachedClothCount++;
                        }
                    }
                }

                List<BodyDoctorWarning> warnings = BodyStudioBoneResolver.RunDoctorChecks(avatarRoot, studio);
                cachedWarningCount = warnings != null ? warnings.Count : 0;
            }

            cachedAvatarRoot = avatarRoot;
            cachedStudioId = studio.GetInstanceID();
            cachedStateKey = stateKey;
            cacheInitialized = true;
            cacheDirty = false;
        }

        public override void OnInspectorGUI()
        {
            var studio = (MacaronBodyStudio)target;
            if (studio == null) return;

            MacaronGUI.Banner(
                "lilMCR · " + BodyStudioLocalization.T("Body Studio 體型調整"),
                BodyStudioLocalization.T("非破壞性即時預覽骨架比例、衣服防穿模與選配遊戲內體型切換。"));

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                ML.LanguagePopup();
            }

            Transform avatarRootTf = MacaronCore.FindAvatarRoot(studio.transform);
            GameObject avatarRoot = avatarRootTf != null ? avatarRootTf.gameObject : null;

            string stateKey = BuildInspectorStateKey(studio);
            bool needRefresh = !cacheInitialized
                || cacheDirty
                || cachedAvatarRoot != avatarRoot
                || cachedStudioId != studio.GetInstanceID()
                || !string.Equals(cachedStateKey, stateKey, StringComparison.Ordinal);

            if (needRefresh && (!cacheInitialized || Event.current == null || Event.current.type == EventType.Layout))
            {
                RefreshInspectorCache(studio, avatarRoot, stateKey);
            }

            if (MacaronGUI.BigButton(BodyStudioLocalization.T("開啟 Body Studio 視窗"), 34f))
            {
                BodyStudioWindow.OpenFor(avatarRoot != null ? avatarRoot : studio.gameObject);
            }

            GUILayout.Space(6f);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("目前狀態"), EditorStyles.boldLabel);

                int modifiedRegions = CountModifiedRegions(studio);
                string regionSummary = modifiedRegions > 0
                    ? BodyStudioLocalization.F("已調整 {0} 個部位", modifiedRegions)
                    : BodyStudioLocalization.T("全部為預設比例");
                EditorGUILayout.LabelField("• " + regionSummary, EditorStyles.label);

                if (!string.IsNullOrWhiteSpace(studio.activePresetName))
                {
                    EditorGUILayout.LabelField(
                        "• " + BodyStudioLocalization.F("目前預設：{0}", BodyStudioLocalization.T(studio.activePresetName)),
                        EditorStyles.label);
                }

                string previewText = BodyStudioPreviewState.LivePreviewEnabled
                    ? BodyStudioLocalization.T("即時預覽已開啟")
                    : BodyStudioLocalization.T("即時預覽已關閉");
                EditorGUILayout.LabelField("• " + previewText, EditorStyles.label);

                bool clothEnabled = studio.cloth != null && studio.cloth.enabled;
                string clothSummary = clothEnabled
                    ? BodyStudioLocalization.F("防穿模：已啟用（{0} 件衣物）", cachedClothCount)
                    : BodyStudioLocalization.T("防穿模：已關閉");
                EditorGUILayout.LabelField("• " + clothSummary, EditorStyles.label);

                string toggleSummary;
                if (studio.toggle == null || !studio.toggle.enabled)
                    toggleSummary = BodyStudioLocalization.T("遊戲內切換：已關閉（0 bits）");
                else if (studio.toggle.mode == BodyToggleMode.Binary)
                    toggleSummary = BodyStudioLocalization.T("遊戲內切換：二元模式");
                else
                    toggleSummary = BodyStudioLocalization.F("遊戲內切換：多預設（{0} 組）", studio.toggle.presets != null ? studio.toggle.presets.Count : 0);
                EditorGUILayout.LabelField("• " + toggleSummary, EditorStyles.label);
            }

            GUILayout.Space(4f);
            DrawStaticProtectionSection(studio, avatarRoot);

            if (avatarRoot != null && !EditorUtility.IsPersistent(avatarRoot) && cachedWarningCount > 0)
            {
                EditorGUILayout.HelpBox(
                    BodyStudioLocalization.F("偵測到 {0} 項相容性提醒，請在 Body Studio 視窗檢視。", cachedWarningCount),
                    MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(studio.IsDefault()))
                {
                    if (GUILayout.Button(BodyStudioLocalization.T("全部重設"), GUILayout.Width(100f)))
                    {
                        EditorApplication.delayCall += () =>
                        {
                            if (this == null || studio == null) return;
                            if (EditorUtility.DisplayDialog(
                                BodyStudioLocalization.T("重設確認"),
                                BodyStudioLocalization.T("確定要將所有主部位與細小部位數值恢復為預設嗎？（可用 Ctrl+Z 復原）"),
                                BodyStudioLocalization.T("確定重設"),
                                BodyStudioLocalization.T("取消")))
                            {
                                Undo.RecordObject(studio, "lilMCR Body Studio Reset All");
                                studio.ResetAll();
                                EditorUtility.SetDirty(studio);
                                if (PrefabUtility.IsPartOfPrefabInstance(studio))
                                    PrefabUtility.RecordPrefabInstancePropertyModifications(studio);
                                MarkCacheDirty();
                                BodyStudioPreviewState.RequestRefresh();
                                Repaint();
                            }
                        };
                    }
                }
            }
        }

        private void DrawStaticProtectionSection(MacaronBodyStudio studio, GameObject avatarRoot)
        {
            if (studio.protection == null)
                studio.protection = BodyProtectionSettings.Default();

            BodyProtectionSettings prot = studio.protection;
            bool toggleModeActive = studio.toggle != null && studio.toggle.enabled;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    Tr(
                        "靜態建置保護（選配）",
                        "Static Build Guards (Opt-In)",
                        "静的ビルド保護（任意）",
                        "정적 빌드 보호 (선택)"),
                    EditorStyles.boldLabel);

                if (toggleModeActive)
                {
                    EditorGUILayout.LabelField(
                        Tr(
                            "遊戲內體型切換啟用時自動略過以下靜態專用項目。",
                            "Automatically skipped while In-Game Toggle Mode is enabled.",
                            "ゲーム内体型切替が有効な間は自動的にスキップされます。",
                            "게임 내 체형 전환이 활성화된 동안 자동으로 건너뜁니다."),
                        EditorStyles.miniLabel);
                }

                using (new EditorGUI.DisabledScope(toggleModeActive))
                {
                    EditorGUI.BeginChangeCheck();
                    bool nextSyncCC = EditorGUILayout.ToggleLeft(
                        new GUIContent(
                            Tr(
                                "同步靜態 Constraint 與 Contact 偏移",
                                "Sync Static Constraints & Contacts",
                                "静的 Constraint / Contact オフセットを同期",
                                "정적 Constraint 및 Contact 오프셋 동기화"),
                            Tr(
                                "建置時同步已鎖定且未被動畫控制的 VRCConstraint / Unity Constraint 偏移，以及受獨立縮放影響的 VRCContact 位置與半徑。",
                                "Updates locked, non-animated VRCConstraint / Unity Constraint offsets and isolated-scale VRCContact positions/radii during static builds.",
                                "静的ビルド時にロック済み・非アニメーションの VRCConstraint / Unity Constraint オフセットと独立スケールの VRCContact 位置・半径を同期します。",
                                "정적 빌드 시 잠금 상태의 비애니메이션 VRCConstraint / Unity Constraint 오프셋과 독립 스케일 VRCContact 위치/반경을 동기화합니다.")),
                        prot.syncConstraintsAndContacts);

                    bool nextSyncSps = prot.syncSpsContactRadius;
                    using (new EditorGUI.DisabledScope(!nextSyncCC))
                    using (new EditorGUI.IndentLevelScope())
                    {
                        nextSyncSps = EditorGUILayout.ToggleLeft(
                            new GUIContent(
                                Tr(
                                    "同步 SPS Contact 半徑與高度（預設僅同步位置）",
                                    "Sync SPS Contact Radius & Height (Position-Only When Off)",
                                    "SPS Contact の半径・高さも同期（オフ時は位置のみ）",
                                    "SPS Contact 반경 및 높이 동기화 (꺼짐 시 위치만)"),
                                Tr(
                                    "關閉時偵測到 SPS 標記的 Contact 僅更新位置偏移，保留原始半徑與靈敏度曲線。",
                                    "When off, SPS-tagged contacts only sync position offsets and keep original radius/height sensitivity.",
                                    "オフの場合、SPS タグ付き Contact は位置のみ補正し、半径・高さ感度を維持します。",
                                    "꺼져 있으면 SPS 태그가 있는 Contact는 위치 오프셋만 보정하고 반경/높이 감도를 유지합니다.")),
                            prot.syncSpsContactRadius);
                    }

                    bool nextOblique = EditorGUILayout.ToggleLeft(
                        new GUIContent(
                            Tr(
                                "斜向骨骼對齊縮放保護（A-Pose 鎖骨／上臂防剪力）",
                                "Oblique Bone Axis Scale Protection (A-Pose Anti-Shear)",
                                "斜めボーン軸整列スケール保護（A-Pose せん断防止）",
                                "사선 본 축 정렬 스케일 보호 (A-Pose 전단 방지)"),
                            Tr(
                                "靜態模式下對偏離主軸的骨骼（如 A-Pose 鎖骨或上臂）對齊子骨骼方向建立虛擬縮放節點並更新 Bindposes，消除斜向非等比縮放剪力。",
                                "Aligns virtual scale child axes with oblique child bone directions and updates Mesh.bindposes in static mode to prevent non-uniform scale shear.",
                                "静的モードで主軸から傾いたボーンの仮想スケール軸を子ボーン方向に整列し Bindposes を補正してせん断変形を防ぎます。",
                                "정적 모드에서 주축에서 벗어난 본의 가상 스케일 축을 자식 본 방향에 정렬하고 Bindposes를 보정하여 전단 변형을 방지합니다.")),
                        prot.enableObliqueBoneScale);

                    if (EditorGUI.EndChangeCheck())
                    {
                        bool obliqueChanged = nextOblique != prot.enableObliqueBoneScale;
                        Undo.RecordObject(studio, "lilMCR Body Studio Static Guards");
                        prot.syncConstraintsAndContacts = nextSyncCC;
                        prot.syncSpsContactRadius = nextSyncSps;
                        prot.enableObliqueBoneScale = nextOblique;
                        EditorUtility.SetDirty(studio);
                        if (PrefabUtility.IsPartOfPrefabInstance(studio))
                            PrefabUtility.RecordPrefabInstancePropertyModifications(studio);

                        BodyStudioDraft liveDraft = BodyStudioPreviewState.GetDraftOverrideFor(avatarRoot);
                        if (liveDraft != null)
                        {
                            if (liveDraft.protection == null)
                                liveDraft.protection = BodyProtectionSettings.Default();
                            liveDraft.protection.syncConstraintsAndContacts = nextSyncCC;
                            liveDraft.protection.syncSpsContactRadius = nextSyncSps;
                            liveDraft.protection.enableObliqueBoneScale = nextOblique;
                        }

                        if (obliqueChanged)
                        {
                            BodyStudioBoneResolver.InvalidateCache(avatarRoot);
                            BodyStudioPreviewState.NotifyTopologyChanged();
                        }
                        MarkCacheDirty();
                        BodyStudioPreviewState.RequestRefresh();
                    }
                }
            }
        }

        private static string Tr(string zh, string en, string ja, string ko)
        {
            switch (ML.Current)
            {
                case ML.Language.ChineseTraditional: return zh;
                case ML.Language.Japanese: return ja;
                case ML.Language.Korean: return ko;
                default: return en;
            }
        }

        private static int CountModifiedRegions(MacaronBodyStudio studio)
        {
            int count = 0;
            for (int i = 0; i < AllRegions.Length; i++)
            {
                BodyStudioRegionId r = AllRegions[i];
                if (studio.IsRegionModified(r, BodyStudioTab.Main) || studio.IsRegionModified(r, BodyStudioTab.Fine))
                    count++;
            }
            return count;
        }
    }
}
