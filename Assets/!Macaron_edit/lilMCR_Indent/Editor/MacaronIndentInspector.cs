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
            MacaronIndentBridge.HasTarget = HasMaterialTarget;
            MacaronIndentBridge.GetSlotEnabled = GetMaterialSlotEnabled;
            MacaronIndentBridge.GetPreviewSource = MacaronIndentPreview.ResolvePreviewSource;
            MacaronIndentBridge.SyncPreviewSourceEdits = MacaronIndentPreview.SyncEditablePreviewSources;
            MacaronIndentBridge.SetMaterialSlot = SetMaterialSlot;
            MacaronIndentBridge.AddOrUpdateIndent = AddOrUpdateIndentFromBridge;
            MacaronIndentBridge.RemoveIndent = RemoveIndentFromBridge;
            MacaronIndentBridge.DrawEmbeddedAvatarPanel = DrawEmbeddedAvatarPanel;
            MacaronIndentBridge.OpenSetupWindow = MacaronIndentWindow.OpenFor;
            MacaronIndentBridge.OnUnifiedWindowClosed = OnUnifiedWindowClosed;
        }


        private static MacaronIndent[] AvatarComponents(GameObject avatar)
        {
            if(avatar == null) return Array.Empty<MacaronIndent>();
            return Array.FindAll(avatar.GetComponentsInChildren<MacaronIndent>(true),
                c => c != null && MacaronCore.FindAvatarRoot(c.transform) == avatar.transform);
        }

        internal static bool HasMaterialTarget(GameObject avatar, Renderer renderer)
        {
            return renderer != null && Array.Exists(AvatarComponents(avatar), c =>
                c.isActiveAndEnabled && (c.autoDetectRenderers ||
                    (c.targetRenderers != null && c.targetRenderers.Contains(renderer))));
        }


        internal static bool GetMaterialSlotEnabled(GameObject avatar, Renderer renderer, int slot, Material material)
        {
            material = MacaronIndentPreview.SourceMaterial(renderer, slot, material);
            foreach(var c in AvatarComponents(avatar))
                if(c.isActiveAndEnabled && c.TryGetMaterialSlot(renderer, slot, material, out bool enabled))
                    return enabled;
            return MacaronIndentMaterialSync.IsOn(material);
        }

        private static Transform CreateUndoChild(Transform parent, string name, string action)
        {
            var go = new GameObject(name);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, action);
            Undo.SetTransformParent(go.transform, parent, false, action);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        internal static string SetMaterialSlot(GameObject avatar, Renderer renderer, int slot,
            Material expectedMaterial, bool enabled)
        {
            const string action = "Set lilMCR Skin Press Material Slot";
            const string property = "_MCR_IndentEnable";
            if(EditorApplication.isPlayingOrWillChangePlaymode || AnimationMode.InAnimationMode() ||
                avatar == null || renderer == null || EditorUtility.IsPersistent(avatar) ||
                EditorUtility.IsPersistent(renderer) || !avatar.scene.IsValid() || !avatar.scene.isLoaded ||
                MacaronCore.FindAvatarRoot(renderer.transform) != avatar.transform)
                return "lilMCR Skin Press: Select an editable avatar mesh outside Play or Animation preview.";
            var slots = renderer.sharedMaterials;
            if(slot < 0 || slot >= slots.Length || slots[slot] == null || slots[slot] != expectedMaterial ||
                !expectedMaterial.HasProperty(property) || !MacaronCore.IsMacaronMaterial(expectedMaterial))
                return "lilMCR Skin Press: The material slot changed. Select the mesh again.";

            expectedMaterial = MacaronIndentPreview.SourceMaterial(renderer, slot, expectedMaterial);
            var components = AvatarComponents(avatar);
            var comp = Array.Find(components, c => c.isActiveAndEnabled &&
                (c.autoDetectRenderers || (c.targetRenderers != null && c.targetRenderers.Contains(renderer))));
            if(comp == null) comp = Array.Find(components, c => c.isActiveAndEnabled);
            if(comp == null && components.Length > 0)
                return "lilMCR Skin Press: Enable the existing Skin Press component first.";
            if(comp == null && !avatar.activeInHierarchy)
                return "lilMCR Skin Press: Enable the avatar before setting up Skin Press.";
            if(comp == null && !enabled && !MacaronIndentMaterialSync.IsOn(expectedMaterial)) return null;
            var container = MacaronContainer.FindRoot(avatar);
            if(comp == null && container != null && !container.gameObject.activeInHierarchy)
                return "lilMCR Skin Press: Enable the existing lilMCR container first.";

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(action);
            try
            {
                if(comp == null)
                {
                    if(container == null) container = CreateUndoChild(avatar.transform, MacaronContainer.RootName, action);
                    comp = Undo.AddComponent<MacaronIndent>(CreateUndoChild(container, MacaronIndent.ObjectName, action).gameObject);
                }
                Undo.RegisterCompleteObjectUndo(comp, action);
                if(enabled && !comp.autoDetectRenderers)
                {
                    if(comp.targetRenderers == null) comp.targetRenderers = new List<Renderer>();
                    if(!comp.targetRenderers.Contains(renderer)) comp.targetRenderers.Add(renderer);
                }
                comp.SetMaterialSlot(renderer, slot, expectedMaterial, enabled);
                EditorUtility.SetDirty(comp);
                PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatar.scene);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
            }
            catch(Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                return "lilMCR Skin Press: " + e.Message;
            }
            MacaronIndentPreview.SchedulePreviewUpdate();
            return null;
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
#if LILMCR_VRCSDK_ANY && !LILMCR_VRCSDK_AVATARS
            // Older SDK: the build plugin is compiled out, so Skin Press would be left out of the upload without a word.
            EditorGUILayout.HelpBox(IT.T("Skin Press 需要 VRChat SDK 3.10.6 以上。目前的 SDK 較舊，上傳時不會套用，請更新 VRChat SDK。"), MessageType.Error);
#endif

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

                    if (r != null)
                    {
                        EditorGUI.indentLevel++;
                        var slots = r.sharedMaterials;
                        for (int slot = 0; slot < slots.Length; slot++)
                        {
                            var current = slots[slot];
                            var source = MacaronIndentPreview.SourceMaterial(r, slot, current);
                            if (!MacaronCore.IsMacaronMaterial(source) || !source.HasProperty("_MCR_IndentEnable")) continue;
                            bool on = GetMaterialSlotEnabled(avatar, r, slot, current);
                            bool next = EditorGUILayout.ToggleLeft($"{source.name} [{slot + 1}]", on);
                            if (next != on)
                            {
                                var error = SetMaterialSlot(avatar, r, slot, current, next);
                                if (error != null) Debug.LogWarning(error, avatar);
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
