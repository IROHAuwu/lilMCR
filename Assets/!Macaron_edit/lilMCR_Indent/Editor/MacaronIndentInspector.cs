using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    [CustomEditor(typeof(MacaronIndent))]
    internal sealed class MacaronIndentInspector : Editor
    {
        private static bool sharedShowAdvanced;
        private static string sharedTagDraft = string.Empty;

        internal static void RegisterBridge()
        {
            MacaronIndentBridge.HasIndent = HasIndentOnAvatar;
            MacaronIndentBridge.AddOrUpdateIndent = AddOrUpdateIndentFromBridge;
            MacaronIndentBridge.RemoveIndent = RemoveIndentFromBridge;
            MacaronIndentBridge.DrawEmbeddedAvatarPanel = DrawEmbeddedAvatarPanel;
            MacaronIndentBridge.OpenSetupWindow = MacaronIndentWindow.OpenFor;
            MacaronIndentBridge.OnUnifiedWindowClosed = OnUnifiedWindowClosed;
        }

        private static bool HasIndentOnAvatar(GameObject avatar)
        {
            return avatar != null && !EditorUtility.IsPersistent(avatar) && avatar.GetComponentInChildren<MacaronIndent>(true) != null;
        }

        private static void OnUnifiedWindowClosed()
        {
            if (Resources.FindObjectsOfTypeAll<MacaronIndentWindow>().Length == 0 && MacaronIndentPreview.FindSceneTestHand() == null)
            {
                MacaronIndentPreview.StopPreview();
            }
        }

        private static string AddOrUpdateIndentFromBridge(GameObject avatarRoot, bool smartEnableSkin)
        {
            if (avatarRoot == null || EditorUtility.IsPersistent(avatarRoot)) return null;
            MacaronIndentWindow.AddOrUpdateIndentOnAvatar(avatarRoot, out string message, false);
            return message;
        }

        private static string RemoveIndentFromBridge(GameObject avatarRoot)
        {
            if (avatarRoot == null || EditorUtility.IsPersistent(avatarRoot)) return null;
            MacaronIndent comp = avatarRoot.GetComponentInChildren<MacaronIndent>(true);
            if (comp == null) return null;
            return MacaronIndentWindow.RemoveIndentFromAvatar(avatarRoot, comp);
        }

        public override void OnInspectorGUI()
        {
            // Intentionally empty: all Skin Press settings live in lilMCR Batch Settings and Macaron/Skin Press.
        }

        internal static string GeneratedFolderFor(GameObject avatar)
        {
            string safe = avatar != null ? MacaronCore.SafeFileName(avatar.name) : "Avatar";
            return MacaronCore.GeneratedDir + "/" + safe;
        }

        internal static void DrawEmbeddedAvatarPanel(GameObject avatar, Action onMaterialsChanged)
        {
            if (avatar == null || EditorUtility.IsPersistent(avatar)) return;
            MacaronIndent indent = avatar.GetComponentInChildren<MacaronIndent>(true);
            if (indent == null) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                DrawUnifiedSkinPressBody(avatar, indent, onMaterialsChanged, true);
            }
        }

        internal static void DrawUnifiedSkinPressBody(
            GameObject avatar,
            MacaronIndent indent,
            Action onMaterialsChanged,
            bool showRemoveButton)
        {
            if (avatar == null || indent == null) return;

            if (!indent.installMenu)
            {
                Undo.RecordObject(indent, "Link lilMCR Master Switch");
                indent.installMenu = true;
                EditorUtility.SetDirty(indent);
            }

            // 1. Contact reception toggles (+ Remove button when embedded)
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                bool allowOthers = EditorGUILayout.ToggleLeft(IT.T("接收他人的手"), indent.allowOthers, GUILayout.MinWidth(116f));
                bool allowSelf = EditorGUILayout.ToggleLeft(IT.T("接收自己的手"), indent.allowSelf, GUILayout.MinWidth(116f));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(indent, "Edit lilMCR Skin Press");
                    indent.allowOthers = allowOthers;
                    indent.allowSelf = allowSelf;
                    EditorUtility.SetDirty(indent);
                    MacaronIndentPreview.RefreshActivePreview();
                }

                GUILayout.FlexibleSpace();
                if (showRemoveButton && GUILayout.Button(IT.T("移除"), EditorStyles.miniButton, GUILayout.Height(18f), GUILayout.Width(48f)))
                {
                    MacaronIndentWindow.RemoveIndentFromAvatar(avatar, indent);
                    onMaterialsChanged?.Invoke();
                    return;
                }
            }

            GUILayout.Space(4f);

            // 2. Manual Mesh + Per-Mesh Material Picker (no auto-enable)
            DrawMeshAndMaterialPicker(avatar, indent, onMaterialsChanged);

            GUILayout.Space(4f);

            // 3. Test Hand (3 buttons only: Create / Delete / Reset Position)
            DrawTestHandButtons(avatar);

            GUILayout.Space(2f);

            // 4. Collapsed advanced technical settings
            sharedShowAdvanced = MacaronGUI.InsetFoldout(sharedShowAdvanced, IT.T("元件進階設定"));
            if (sharedShowAdvanced)
            {
                EditorGUI.indentLevel++;
                DrawAdvancedComponentSettings(indent, ref sharedTagDraft);
                EditorGUI.indentLevel--;
            }
        }

        private static void DrawMeshAndMaterialPicker(GameObject avatar, MacaronIndent indent, Action onMaterialsChanged)
        {
            if (indent.targetRenderers == null) indent.targetRenderers = new List<Renderer>();

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(IT.T("目標網格與材質"), EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("+ " + IT.T("選擇網格"), EditorStyles.miniButton, GUILayout.Height(18f), GUILayout.Width(84f)))
                {
                    ShowAddMeshMenu(avatar, indent, onMaterialsChanged);
                }
            }

            EditorGUI.BeginChangeCheck();
            var dropped = (Renderer)EditorGUILayout.ObjectField(IT.T("放入網格 (Mesh)"), null, typeof(Renderer), true);
            if (EditorGUI.EndChangeCheck() && dropped != null)
            {
                TryAddTargetRenderer(avatar, indent, dropped, onMaterialsChanged);
            }

            int removeIdx = -1;
            int validCount = 0;
            for (int i = 0; i < indent.targetRenderers.Count; i++)
            {
                Renderer r = indent.targetRenderers[i];
                if (r == null || !r.transform.IsChildOf(avatar.transform)) continue;
                validCount++;

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        var edited = (Renderer)EditorGUILayout.ObjectField(r, typeof(Renderer), true);
                        if (EditorGUI.EndChangeCheck())
                        {
                            Undo.RecordObject(indent, "Change Target Mesh");
                            indent.autoDetectRenderers = false;
                            bool asked = MacaronIndentMaterialSync.ReleaseRenderer(indent, r);
                            indent.targetRenderers[i] = edited;
                            EditorUtility.SetDirty(indent);
                            MacaronIndentPreview.RefreshActivePreview();
                            // A dialog in the middle of the layout pass breaks it: end this pass, the next one redraws.
                            if (asked) GUIUtility.ExitGUI();
                        }
                        if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f)))
                        {
                            removeIdx = i;
                        }
                    }

                    List<Material> mcrMats = CollectRendererMacaronMaterials(r);
                    if (mcrMats.Count == 0)
                    {
                        EditorGUILayout.LabelField(IT.T("此網格沒有 lilMCR 材質。"), EditorStyles.wordWrappedMiniLabel);
                    }
                    else
                    {
                        EditorGUI.indentLevel++;
                        for (int mIdx = 0; mIdx < mcrMats.Count; mIdx++)
                        {
                            Material m = mcrMats[mIdx];
                            bool isOn = m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f;
                            EditorGUI.BeginChangeCheck();
                            bool nextOn = EditorGUILayout.ToggleLeft(m.name, isOn);
                            if (EditorGUI.EndChangeCheck())
                            {
                                Undo.RecordObject(m, "Toggle Skin Press Material");
                                if (m.HasProperty("_MCR_IndentEnable")) m.SetFloat("_MCR_IndentEnable", nextOn ? 1f : 0f);
                                MacaronCore.SyncShaderKeywords(m);
                                EditorUtility.SetDirty(m);
                                // Changed from this list: the mesh stays listed even with every material unchecked.
                                MacaronIndentMaterialSync.Acknowledge(m);
                                MacaronIndentPreview.RefreshActivePreview();
                                onMaterialsChanged?.Invoke();
                            }
                        }
                        EditorGUI.indentLevel--;
                    }
                }
            }

            if (removeIdx >= 0)
            {
                Undo.RecordObject(indent, "Remove Target Mesh");
                indent.autoDetectRenderers = false;
                // Its Skin Press materials are turned off too, so none keeps the keyword without a receiver (a material
                // that another avatar shares is asked about first).
                bool asked = MacaronIndentMaterialSync.ReleaseRenderer(indent, indent.targetRenderers[removeIdx]);
                indent.targetRenderers.RemoveAt(removeIdx);
                EditorUtility.SetDirty(indent);
                MacaronIndentPreview.RefreshActivePreview();
                if (asked) GUIUtility.ExitGUI();
            }

            if (validCount == 0)
            {
                EditorGUILayout.LabelField(IT.T("請拖曳或選擇要套用凹陷的網格，再勾選要啟用的材質球。"), EditorStyles.wordWrappedMiniLabel);
            }
        }

        private static void TryAddTargetRenderer(GameObject avatar, MacaronIndent indent, Renderer candidate, Action onChanged)
        {
            if (avatar == null || indent == null || candidate == null) return;
            if (!candidate.transform.IsChildOf(avatar.transform)) return;
            if (indent.targetRenderers == null) indent.targetRenderers = new List<Renderer>();
            if (indent.targetRenderers.Contains(candidate)) return;

            Undo.RecordObject(indent, "Add Target Mesh");
            indent.autoDetectRenderers = false;
            indent.targetRenderers.Add(candidate);
            EditorUtility.SetDirty(indent);
            MacaronIndentPreview.RefreshActivePreview();
            onChanged?.Invoke();
        }

        private static void ShowAddMeshMenu(GameObject avatar, MacaronIndent indent, Action onChanged)
        {
            var menu = new GenericMenu();
            List<Renderer> all = MacaronCore.AvatarRenderers(avatar);
            int addedCount = 0;
            for (int i = 0; i < all.Count; i++)
            {
                Renderer r = all[i];
                if (r == null || (indent.targetRenderers != null && indent.targetRenderers.Contains(r))) continue;
                if (CollectRendererMacaronMaterials(r).Count == 0) continue;

                Renderer picked = r;
                menu.AddItem(new GUIContent(picked.name), false, () => TryAddTargetRenderer(avatar, indent, picked, onChanged));
                addedCount++;
            }

            if (addedCount == 0)
            {
                menu.AddDisabledItem(new GUIContent(IT.T("無可新增的 lilMCR 網格")));
            }
            menu.ShowAsContext();
        }

        private static List<Material> CollectRendererMacaronMaterials(Renderer r)
        {
            var list = new List<Material>();
            if (r == null) return list;
            Material[] mats = r.sharedMaterials;
            if (mats == null) return list;
            var seen = new HashSet<Material>();
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || !MacaronCore.IsMacaronMaterial(m) || !seen.Add(m)) continue;
                list.Add(m);
            }
            return list;
        }

        private static void DrawTestHandButtons(GameObject avatar)
        {
            GameObject existingHand = MacaronIndentPreview.FindSceneTestHand();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(IT.T("製作測試手"), GUILayout.Height(24f)))
                {
                    MacaronIndentPreview.CreateTestHand(avatar);
                }
                using (new EditorGUI.DisabledScope(existingHand == null))
                {
                    if (GUILayout.Button(IT.T("刪除測試手"), GUILayout.Height(24f)))
                    {
                        MacaronIndentPreview.DestroySceneTestHand();
                    }
                    if (GUILayout.Button(IT.T("重設位置"), GUILayout.Height(24f)))
                    {
                        MacaronIndentPreview.ResetTestHandPosition(avatar);
                    }
                }
            }
        }

        private static void DrawAdvancedComponentSettings(MacaronIndent indent, ref string tagDraft)
        {
            EditorGUI.BeginChangeCheck();
            bool excludeOwnHands = indent.excludeOwnHands;
            using (new EditorGUI.DisabledScope(!indent.allowSelf))
            {
                excludeOwnHands = EditorGUILayout.ToggleLeft(IT.T("避免自己的手壓扁自己（需搭配材質勾選）"), indent.excludeOwnHands);
            }
            bool localOnly = EditorGUILayout.ToggleLeft(IT.T("僅自己可見（不計入 Contact 效能等級）"), indent.localOnly);
            bool bakeSmooth = EditorGUILayout.ToggleLeft(IT.T("建置時烘焙平滑法線與手部權重（UV6）"), indent.bakeSmoothNormals);
            bool syncKeywords = EditorGUILayout.ToggleLeft(IT.T("建置前自動同步材質關鍵字"), indent.syncShaderKeywords);

            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(indent, "Edit lilMCR Skin Press Advanced");
                indent.excludeOwnHands = excludeOwnHands;
                indent.localOnly = localOnly;
                indent.bakeSmoothNormals = bakeSmooth;
                indent.syncShaderKeywords = syncKeywords;
                EditorUtility.SetDirty(indent);
                MacaronIndentPreview.RefreshActivePreview();
            }

            GUILayout.Space(4f);
            EditorGUILayout.LabelField(IT.T("額外接收標籤 (Extra Tags)"), EditorStyles.miniBoldLabel);
            if (indent.extraTags == null) indent.extraTags = new List<string>();
            int tagRemoveAt = -1;
            for (int i = 0; i < indent.extraTags.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    string edited = EditorGUILayout.TextField(indent.extraTags[i] ?? string.Empty);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(indent, "Edit Indent Tag");
                        indent.extraTags[i] = edited;
                        EditorUtility.SetDirty(indent);
                    }
                    if (GUILayout.Button("×", GUILayout.Width(22f))) tagRemoveAt = i;
                }
            }
            if (tagRemoveAt >= 0)
            {
                Undo.RecordObject(indent, "Remove Indent Tag");
                indent.extraTags.RemoveAt(tagRemoveAt);
                EditorUtility.SetDirty(indent);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                tagDraft = EditorGUILayout.TextField(IT.T("自訂名稱標籤（選填）"), tagDraft);
                if (GUILayout.Button(IT.T("新增標籤"), GUILayout.Width(84f)))
                {
                    string trimmed = string.IsNullOrWhiteSpace(tagDraft) ? string.Empty : tagDraft.Trim();
                    if (!string.IsNullOrEmpty(trimmed))
                    {
                        Undo.RecordObject(indent, "Add Indent Tag");
                        indent.extraTags.Add(trimmed);
                        EditorUtility.SetDirty(indent);
                        tagDraft = string.Empty;
                    }
                }
            }
        }
    }
}
