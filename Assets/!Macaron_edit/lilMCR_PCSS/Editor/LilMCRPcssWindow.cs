#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using liltoon_MCR;

namespace lilMCR.PCSS
{
    /// <summary>Macaron > lilMCR PCSS > Setup</summary>
    public class LilMCRPcssWindow : EditorWindow
    {
        private GameObject avatar;
        private bool deleteFiles;
        private bool selfOnly = true;
        private bool showMaintenance;
        private string message = "";
        private MessageType messageType = MessageType.Info;
        private Vector2 scroll;

        [MenuItem("Macaron/lilMCR PCSS/Setup 設定", false, 5)]
        public static void Open()
        {
            LilMCRPcssWindow w = GetWindow<LilMCRPcssWindow>();
            w.titleContent = new GUIContent("lilMCR PCSS");
            w.minSize = new Vector2(360f, 380f);
            w.PickSelection();
            w.Show();
        }

        private void OnSelectionChange()
        {
            if(avatar == null) { PickSelection(); Repaint(); }
        }

        private void PickSelection()
        {
            GameObject a = LilMCRPcssSetup.SelectedAvatar();
            if(a != null) SetAvatar(a);
        }

        // Closing the window turns the editor preview off (the light must not reach the Default layer when uploading).
        private void OnDestroy() { PreviewOff(avatar); }

        private static void PreviewOff(GameObject a)
        {
            if(a != null && LilMCRPcssSetup.IsEditorPreview(a)) LilMCRPcssSetup.SetEditorPreview(a, false);
        }

        private void SetAvatar(GameObject a)
        {
            if(avatar != null && avatar != a) PreviewOff(avatar);
            avatar = a;
            selfOnly = LilMCRPcssSharedShadow.Get(a);
            message = "";
        }

        private void OnGUI()
        {
            titleContent.text = "lilMCR PCSS";
            MacaronGUI.Banner("lilMCR PCSS", PcssText.S("專用光源的柔和落影。選擇角色，按一下就完成。"));
            PcssText.LanguagePopup();

            scroll = EditorGUILayout.BeginScrollView(scroll);

            // 1. Avatar
            MacaronGUI.Step(1, PcssText.S("選擇角色"));
            List<Material> mats = null;
            int pcssCount = 0;
            bool hasLilToon = false;
            DepthSourceStatus depthStatus = DepthSourceStatus.Unknown;
            bool anyDepthEnabled = false;
            int legacyCount = 0;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                GameObject a = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true, GUILayout.Height(20f));
                if(EditorGUI.EndChangeCheck())
                {
                    if(a != null && EditorUtility.IsPersistent(a)) a = null;
                    if(a != null) a = LilMCRPcssSetup.FindAvatarRoot(a.transform).gameObject;
                    SetAvatar(a);
                }
                if(avatar == null)
                {
                    EditorGUILayout.LabelField(PcssText.S("請選擇場景中的角色。"), EditorStyles.wordWrappedMiniLabel);
                }
                else
                {
                    mats = LilMCRPcssSetup.AvatarMaterials(avatar);
                    foreach(Material m in mats) if(LilMCRPcssSetup.IsPcss(m)) pcssCount++;
                    hasLilToon = mats.Count == 0 && LilMCRPcssSetup.HasConvertibleLilToonMaterials(avatar);
                    depthStatus = MacaronPrereqCache.GetDepthStatus(avatar);
                    anyDepthEnabled = MacaronPrereqCache.HasAnyDepthFeatureEnabled(mats);
                    legacyCount = MacaronContainer.FindLegacyRootObjects(avatar).Count;

                    GUILayout.Space(4f);
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        MacaronGUI.Chip(PcssText.F("lilMCR {0}", mats.Count), MacaronGUI.Neutral, 96f);
                        MacaronGUI.Chip(PcssText.F("PCSS {0}", pcssCount), pcssCount > 0 ? MacaronGUI.Mint : MacaronGUI.Neutral, 84f);
                        if(pcssCount > 0 && MacaronPrereqCache.IsDepthLocked(depthStatus) && !anyDepthEnabled)
                            MacaronGUI.Chip(PcssText.S("純 PCSS（1 燈）"), MacaronGUI.Mint, 112f);
                        else if(depthStatus == DepthSourceStatus.Ready)
                            MacaronGUI.Chip(PcssText.S("深度光源：就緒"), MacaronGUI.Neutral, 108f);
                        else if(depthStatus == DepthSourceStatus.Disabled)
                            MacaronGUI.Chip(PcssText.S("深度光源：停用"), MacaronGUI.Lemon, 108f);
                        GUILayout.FlexibleSpace();
                    }

                    if(mats.Count == 0)
                    {
                        if(hasLilToon)
                        {
                            EditorGUILayout.HelpBox(PcssText.S("偵測到原版 lilToon 材質：可直接在下方一鍵啟用「僅 PCSS 模式」（不建立深度光源、零深度負擔、維持 1 盞燈 Poor 等級）。"), MessageType.Info);
                        }
                        else
                        {
                            EditorGUILayout.HelpBox(PcssText.S("這個角色沒有 lilMCR 或 lilToon 材質。請先使用 lilMCR 角色轉換器轉換。"), MessageType.Warning);
                        }
                    }
                    else
                    {
                        GUILayout.Space(4f);
                        LilMCRPcssSetup.PreviewButton(avatar);
                    }

                    if(mats.Count > 0 && MacaronPrereqCache.IsDepthLocked(depthStatus) && anyDepthEnabled)
                    {
                        GUILayout.Space(4f);
                        EditorGUILayout.HelpBox(
                            PcssText.S(depthStatus == DepthSourceStatus.Disabled
                                ? "偵測到深度光源已停用，但角色材質仍開啟了 AO／接觸陰影／深度輪廓光。PCSS 不受影響；若要使用深度功能請重新啟用深度光源，或切換為純 PCSS。"
                                : "角色沒有深度光源，但材質仍開啟了 AO／接觸陰影／深度輪廓光。PCSS 不受影響；若要使用深度功能請安裝深度光源，或切換為純 PCSS。"),
                            MessageType.Warning);
                        using(new EditorGUILayout.HorizontalScope())
                        {
                            string fixLabel = PcssText.S(depthStatus == DepthSourceStatus.Disabled ? "重新啟用深度光源" : "安裝深度光源");
                            if(GUILayout.Button(fixLabel, GUILayout.Height(24f)))
                            {
                                MacaronDepthSource.InstallAndSync(avatar);
                                Repaint();
                            }
                            if(GUILayout.Button(PcssText.S("切換為僅 PCSS"), GUILayout.Height(24f)))
                            {
                                int count = MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar);
                                message = PcssText.F("已切換為僅 PCSS 模式（{0} 個材質已關閉深度功能並啟用零深度變體）。", count);
                                messageType = MessageType.Info;
                                Repaint();
                            }
                        }
                    }

                    if(legacyCount > 0)
                    {
                        GUILayout.Space(4f);
                        EditorGUILayout.HelpBox(PcssText.F("偵測到 {0} 個舊版根目錄 lilMCR 物件（可維持現狀正常運作，或一鍵整理進 lilMCR/ 資料夾）。", legacyCount), MessageType.Info);
                        if(GUILayout.Button(PcssText.S("一鍵整理至 lilMCR/ 資料夾"), GUILayout.Height(24f)))
                        {
                            MacaronContainer.MigrationResult mr = MacaronContainer.MigrateLegacyObjects(avatar, true);
                            if(!mr.Cancelled && !string.IsNullOrEmpty(mr.Summary))
                            {
                                message = mr.Summary;
                                messageType = mr.SkippedPrefabCount > 0 ? MessageType.Warning : MessageType.Info;
                            }
                            Repaint();
                        }
                    }
                }
            }

            if(avatar == null || mats == null)
            {
                GUILayout.Space(8f);
                DrawMaintenance(false, false);
                EditorGUILayout.EndScrollView();
                return;
            }

            if(mats.Count == 0 && !hasLilToon)
            {
                GUILayout.Space(8f);
                DrawMaintenance(false, false);
                EditorGUILayout.EndScrollView();
                return;
            }

            GUILayout.Space(8f);

            // 2. Apply
            MacaronGUI.Step(2, PcssText.S("套用"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if(mats.Count == 0 && hasLilToon)
                {
                    selfOnly = EditorGUILayout.Toggle(
                        new GUIContent(PcssText.S("僅自身陰影"), PcssText.S("角色共用：修改此項會同步所有 PCSS 材質。")),
                        selfOnly);
                    GUILayout.Space(4f);
                    string pcssOnlyTip = PcssText.S("將原版 lilToon 材質複製轉換為 lilMCR PCSS（原材質不修改，可用角色轉換器還原），關閉 AO／接觸影／輪廓光／埋入且不建立深度光源，僅新增 1 盞專用聚光燈（零深度負擔）。");
                    if(MacaronGUI.BigButton(new GUIContent(PcssText.S("一鍵僅啟用 PCSS（零深度負擔・1 盞燈）"), pcssOnlyTip), 36f))
                        RunConvertAndApplyPcssOnly();
                    GUILayout.Space(4f);
                    if(GUILayout.Button(PcssText.S("開啟角色轉換器（使用完整 AO／接觸影／埋入）"), GUILayout.Height(24f)))
                        MacaronConverter.Open();
                }
                else
                {
                    selfOnly = LilMCRPcssSharedShadow.Draw(avatar, selfOnly, mats);
                    GUILayout.Space(4f);
                    string applyTip = PcssText.S("加入專用聚光燈（極弱的光，對其他物體和玩家看不出來）並把材質切換成 PCSS 版本。增加 1 盞燈（Performance Rank）。");
                    if(MacaronGUI.BigButton(new GUIContent(PcssText.S("套用"), applyTip), 36f)) RunApply();

                    bool hasDepthSource = MacaronContainer.FindDepthSource(avatar) != null;
                    if(anyDepthEnabled || hasDepthSource)
                    {
                        GUILayout.Space(4f);
                        string switchTip = PcssText.S("套用 PCSS 同時關閉 AO／接觸陰影／深度輪廓光並移除深度光源（有世界落影時保留深度光源），省下深度貼圖成本並維持 1 盞燈。");
                        if(GUILayout.Button(new GUIContent(PcssText.S("套用並切換為僅 PCSS（零深度負擔・1 盞燈）"), switchTip), GUILayout.Height(26f)))
                            RunApplyPcssOnly();
                    }

                    // Shown, not only a tooltip: the PCSS shadows disappear after a reconversion until Apply is pressed again.
                    EditorGUILayout.LabelField(PcssText.S("注意：重新執行 lilMCR 的轉換後，材質會回到原本的 lilMCR 著色器，請再按一次套用。"), EditorStyles.wordWrappedMiniLabel);
                    if(LilMCRPcssSetup.FindLight(avatar) != null)
                    {
                        GUILayout.Space(4f);
                        if(GUILayout.Button(PcssText.S("開啟統一調整"), GUILayout.Height(26f))) LilMCRPcssBatch.Open(avatar);
                    }
                }
                if(!string.IsNullOrEmpty(message))
                {
                    GUILayout.Space(4f);
                    EditorGUILayout.HelpBox(message, messageType);
                }
            }

            GUILayout.Space(8f);
            bool installed = pcssCount > 0 || LilMCRPcssSetup.FindLight(avatar) != null;
            DrawMaintenance(true, installed);
            EditorGUILayout.EndScrollView();
        }

        private void DrawMaintenance(bool hasAvatar, bool installed)
        {
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                showMaintenance = MacaronGUI.InsetFoldout(showMaintenance, PcssText.S("進階與移除"));
                if(!showMaintenance) return;

                if(hasAvatar)
                {
                    GUILayout.Space(2f);
                    EditorGUILayout.LabelField(PcssText.S("移除（還原）"), EditorStyles.miniBoldLabel);
                    deleteFiles = EditorGUILayout.ToggleLeft(PcssText.S("同時刪除這個角色產生的檔案（cookie 等，無法復原）"), deleteFiles);
                    using(new EditorGUI.DisabledScope(!installed))
                    {
                        GUIContent rmBtn = new GUIContent(
                            PcssText.S("移除 lilMCR PCSS"),
                            PcssText.S("材質切回原本的 lilMCR，並刪除專用光源。可用 Ctrl+Z 復原。"));
                        if(GUILayout.Button(rmBtn, GUILayout.Height(24f))
                        && EditorUtility.DisplayDialog("lilMCR PCSS", PcssText.F("從「{0}」移除 lilMCR PCSS？", avatar.name), PcssText.S("移除"), PcssText.S("取消")))
                        {
                            RunRemove();
                        }
                    }
                    GUILayout.Space(6f);
                }

                EditorGUILayout.LabelField(PcssText.S("著色器"), EditorStyles.miniBoldLabel);
                string src = LilMCRPcssGenerator.SourceFolder;
                EditorGUILayout.LabelField(PcssText.F("lilMCR 來源：{0}", src ?? "-"), EditorStyles.wordWrappedMiniLabel);
                if(!string.IsNullOrEmpty(LilMCRPcssGenerator.LastMessage))
                    EditorGUILayout.LabelField(LilMCRPcssGenerator.LastMessage, EditorStyles.wordWrappedMiniLabel);
                GUIContent regenBtn = new GUIContent(
                    PcssText.S("重新產生著色器"),
                    PcssText.S("通常不需要按：匯入新版 lilMCR 時會自動重新產生 PCSS 版著色器。只有更新後影子消失、材質變成粉紅色，或 Console 出現 lilMCR PCSS 的警告時才需要手動按一次。"));
                if(GUILayout.Button(regenBtn, EditorStyles.miniButton)) LilMCRPcssGenerator.Regenerate(true);
            }
        }

        private void RunConvertAndApplyPcssOnly()
        {
            if(!LilMCRPcssGenerator.LastOk) LilMCRPcssGenerator.Regenerate(false);
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR PCSS-Only Setup");
            int group = Undo.GetCurrentGroup();
            MacaronConverter.PcssOnlyConvertResult cr = MacaronConverter.ConvertAvatarForPcssOnly(avatar, null, false, false);
            if(cr.Converted + cr.Reset == 0)
            {
                Undo.CollapseUndoOperations(group);
                message = string.IsNullOrEmpty(cr.Message)
                    ? PcssText.S("找不到可轉換的 lilToon 材質。")
                    : cr.Message;
                messageType = MessageType.Warning;
                return;
            }
            LilMCRPcssSetup.Result r = LilMCRPcssSetup.Apply(avatar, selfOnly);
            Undo.CollapseUndoOperations(group);
            BuildApplyMessage(r, true);
        }

        private void RunApplyPcssOnly()
        {
            if(!LilMCRPcssGenerator.LastOk) LilMCRPcssGenerator.Regenerate(false);
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR PCSS-Only Apply");
            int group = Undo.GetCurrentGroup();
            LilMCRPcssSetup.Result r = LilMCRPcssSetup.Apply(avatar, selfOnly);
            MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar);
            Undo.CollapseUndoOperations(group);
            BuildApplyMessage(r, true);
        }

        private void RunApply()
        {
            if(!LilMCRPcssGenerator.LastOk) LilMCRPcssGenerator.Regenerate(false);
            LilMCRPcssSetup.Result r = LilMCRPcssSetup.Apply(avatar, selfOnly);
            BuildApplyMessage(r, false);
        }

        private void BuildApplyMessage(LilMCRPcssSetup.Result r, bool pcssOnly)
        {
            message = pcssOnly
                ? PcssText.F("已套用僅 PCSS 模式：{0} 個材質，光源 ID {1}（未建立深度光源，零深度負擔）。", r.Materials, r.LightId)
                : PcssText.F("已套用 lilMCR PCSS：{0} 個材質，光源 ID {1}。", r.Materials, r.LightId);
            messageType = MessageType.Info;
            if(r.Missing.Count > 0)
            {
                message += "\n" + PcssText.F("找不到 PCSS 版本的著色器：{0}。請按「重新產生著色器」。", string.Join(", ", r.Missing.ToArray()));
                messageType = MessageType.Warning;
            }
            if(r.SharedWith.Count > 0)
            {
                message += "\n" + PcssText.F("這些材質也被其他物件使用，它們會一起變成 PCSS 版本：{0}。若只想改這個角色，請先讓它使用自己的材質副本。", string.Join(", ", r.SharedWith.ToArray()));
                messageType = MessageType.Warning;
            }
        }

        private void RunRemove()
        {
            int n = LilMCRPcssSetup.Remove(avatar, deleteFiles);
            message = PcssText.F("已移除 lilMCR PCSS：{0} 個材質切回 lilMCR。", n);
            messageType = MessageType.Info;
        }
    }
}
#endif
