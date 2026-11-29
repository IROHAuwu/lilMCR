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

        [MenuItem("Macaron/lilMCR PCSS/Setup 設定", false, 40)]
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
                    List<Material> matsCheck = LilMCRPcssSetup.AvatarMaterials(avatar);
                    int pcssCheck = 0;
                    foreach(Material m in matsCheck) if(LilMCRPcssSetup.IsPcss(m)) pcssCheck++;
                    GUILayout.Space(4f);
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        MacaronGUI.Chip(PcssText.F("Macaron {0}", matsCheck.Count), MacaronGUI.Neutral, 96f);
                        MacaronGUI.Chip(PcssText.F("PCSS {0}", pcssCheck), pcssCheck > 0 ? MacaronGUI.Mint : MacaronGUI.Neutral, 84f);
                        GUILayout.FlexibleSpace();
                    }
                    if(matsCheck.Count == 0)
                    {
                        EditorGUILayout.HelpBox(PcssText.S("這個角色沒有 Macaron 材質。請先用 Macaron 的轉換工具轉換。"), MessageType.Warning);
                    }
                    else
                    {
                        GUILayout.Space(4f);
                        LilMCRPcssSetup.PreviewButton(avatar);
                    }
                }
            }

            if(avatar == null)
            {
                GUILayout.Space(8f);
                DrawMaintenance(false, false);
                EditorGUILayout.EndScrollView();
                return;
            }

            List<Material> mats = LilMCRPcssSetup.AvatarMaterials(avatar);
            int pcssCount = 0;
            foreach(Material m in mats) if(LilMCRPcssSetup.IsPcss(m)) pcssCount++;
            if(mats.Count == 0)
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
                selfOnly = LilMCRPcssSharedShadow.Draw(avatar, selfOnly);
                GUILayout.Space(4f);
                string applyTip = PcssText.S("加入專用聚光燈（極弱的光，對其他物體和玩家看不出來）並把材質切換成 PCSS 版本。增加 1 盞燈（Performance Rank）。")
                    + "\n" + PcssText.S("注意：重新執行 Macaron 的轉換後，材質會回到原本的 Macaron 著色器，請再按一次套用。");
                if(MacaronGUI.BigButton(new GUIContent(PcssText.S("套用"), applyTip), 36f)) RunApply();
                if(LilMCRPcssSetup.FindLight(avatar) != null)
                {
                    GUILayout.Space(4f);
                    if(GUILayout.Button(PcssText.S("開啟統一調整"), GUILayout.Height(26f))) LilMCRPcssBatch.Open(avatar);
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
                            PcssText.S("材質切回原本的 Macaron，並刪除專用光源。可用 Ctrl+Z 復原。"));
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
                EditorGUILayout.LabelField(PcssText.F("Macaron 來源：{0}", src ?? "-"), EditorStyles.wordWrappedMiniLabel);
                if(!string.IsNullOrEmpty(LilMCRPcssGenerator.LastMessage))
                    EditorGUILayout.LabelField(LilMCRPcssGenerator.LastMessage, EditorStyles.wordWrappedMiniLabel);
                GUIContent regenBtn = new GUIContent(
                    PcssText.S("重新產生著色器"),
                    PcssText.S("通常不需要按：匯入新版 lilMCR 時會自動重新產生 PCSS 版著色器。只有更新後影子消失、材質變成粉紅色，或 Console 出現 lilMCR PCSS 的警告時才需要手動按一次。"));
                if(GUILayout.Button(regenBtn, EditorStyles.miniButton)) LilMCRPcssGenerator.Regenerate(true);
            }
        }

        private void RunApply()
        {
            if(!LilMCRPcssGenerator.LastOk) LilMCRPcssGenerator.Regenerate(false);
            LilMCRPcssSetup.Result r = LilMCRPcssSetup.Apply(avatar, selfOnly);
            message = PcssText.F("已套用 lilMCR PCSS：{0} 個材質，光源 ID {1}。", r.Materials, r.LightId);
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
            message = PcssText.F("已移除 lilMCR PCSS：{0} 個材質切回 Macaron。", n);
            messageType = MessageType.Info;
        }
    }
}
#endif
