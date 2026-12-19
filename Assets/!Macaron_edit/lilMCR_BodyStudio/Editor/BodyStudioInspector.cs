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
                return (clothOn ? "1|" : "0|")
                    + excludedHash + "|"
                    + bodyRefHash + "|"
                    + (toggleOn ? "1|" : "0|")
                    + toggleMode + "|"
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
