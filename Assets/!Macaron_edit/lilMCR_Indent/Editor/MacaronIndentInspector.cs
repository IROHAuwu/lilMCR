using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    [CustomEditor(typeof(MacaronIndent))]
    internal sealed class MacaronIndentInspector : Editor
    {
        private static bool sharedShowAdvanced;
        private static bool latchedShowTessControls;
        private static bool latchedNonPcPlatform;
        private static string sharedTagDraft = string.Empty;
        private static (int avatarId, int indentId) cachedAaoKey;
        private static double cachedAaoUntil = -1.0;
        private static MacaronIndentAaoHelper.Analysis cachedAaoAnalysis;

        private static void InvalidateAaoCache()
        {
            cachedAaoUntil = -1.0;
            cachedAaoAnalysis = null;
        }

        private static MacaronIndentAaoHelper.Analysis GetCachedAaoAnalysis(GameObject avatar, MacaronIndent indent)
        {
            var key = (avatar.GetInstanceID(), indent.GetInstanceID());
            double now = EditorApplication.timeSinceStartup;
            if (cachedAaoAnalysis != null && now < cachedAaoUntil && cachedAaoKey == key) return cachedAaoAnalysis;
            cachedAaoAnalysis = MacaronIndentAaoHelper.Analyze(avatar);
            cachedAaoKey = key;
            cachedAaoUntil = now + 1.0;
            return cachedAaoAnalysis;
        }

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
                (c.enabled && c.gameObject.activeInHierarchy) && (c.autoDetectRenderers ||
                    (c.targetRenderers != null && c.targetRenderers.Contains(renderer))));
        }


        private static bool GetMaterialSlotEnabled(MacaronIndent[] components, Renderer renderer, int slot, Material material)
        {
            material = MacaronIndentPreview.SourceMaterial(renderer, slot, material);
            foreach (var c in components)
                if ((c.enabled && c.gameObject.activeInHierarchy) && c.TryGetMaterialSlot(renderer, slot, material, out bool enabled))
                    return enabled;
            return MacaronIndentMaterialSync.IsOn(material);
        }

        internal static bool GetMaterialSlotEnabled(GameObject avatar, Renderer renderer, int slot, Material material)
        {
            return GetMaterialSlotEnabled(AvatarComponents(avatar), renderer, slot, material);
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
            var comp = Array.Find(components, c => (c.enabled && c.gameObject.activeInHierarchy) &&
                (c.autoDetectRenderers || (c.targetRenderers != null && c.targetRenderers.Contains(renderer))));
            if(comp == null) comp = Array.Find(components, c => (c.enabled && c.gameObject.activeInHierarchy));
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
            DrawSafeguardWarnings(avatar, indent);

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
                if (showRemoveButton && GUILayout.Button(IT.T("移除"), EditorStyles.miniButton, GUILayout.Height(18f), MacaronGUI.FitWidth(IT.T("移除"), EditorStyles.miniButton, 48f)))
                {
                    MacaronIndentWindow.RemoveIndent(avatar, indent, out bool asked);
                    onMaterialsChanged?.Invoke();
                    // A dialog in the middle of the layout pass breaks it: end this pass, the next one redraws.
                    if (asked) GUIUtility.ExitGUI();
                    return;
                }
            }

            GUILayout.Space(4f);

            // 2. Manual Mesh + Per-Mesh Material Picker (no auto-enable)
            DrawMeshAndMaterialPicker(avatar, indent, onMaterialsChanged);

            GUILayout.Space(4f);

            // 3. Auto-Tessellation (PC silhouette subdivision; default OFF, non-destructive)
            DrawAutoTessellationSection(avatar, indent, onMaterialsChanged);

            GUILayout.Space(4f);

            // 4. Test Hand (3 buttons only: Create / Delete / Reset Position)
            DrawTestHandButtons(avatar);

            GUILayout.Space(2f);

            // 5. Collapsed advanced technical settings
            sharedShowAdvanced = MacaronGUI.InsetFoldout(sharedShowAdvanced, IT.T("元件進階設定"));
            if (sharedShowAdvanced)
            {
                EditorGUI.indentLevel++;
                DrawAdvancedComponentSettings(indent, ref sharedTagDraft);
                EditorGUI.indentLevel--;
            }
        }

        private static void DrawAutoTessellationSection(GameObject avatar, MacaronIndent indent, Action onMaterialsChanged)
        {
            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                latchedShowTessControls = indent.autoTessellation;
                latchedNonPcPlatform = !MacaronIndentTessellation.IsPcDesktopBuildTarget(EditorUserBuildSettings.activeBuildTarget);
            }

            float currentMaxFactor = indent.GetEffectiveTessMaxFactor();
            float currentTargetEdgeMm = indent.GetEffectiveTessTargetEdge() * 1000f;
            bool isModifiedFromDefault = !Mathf.Approximately(currentMaxFactor, MacaronIndent.DefaultTessMaxFactor)
                || !Mathf.Approximately(currentTargetEdgeMm, MacaronIndent.DefaultTessTargetEdge * 1000f);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool resetClicked = false;
                EditorGUI.BeginChangeCheck();
                bool nextAutoTess;
                using (new EditorGUILayout.HorizontalScope())
                {
                    nextAutoTess = EditorGUILayout.ToggleLeft(
                        IT.T("PC 自動接觸細分（平滑輪廓）"),
                        indent.autoTessellation,
                        EditorStyles.boldLabel);
                    if (latchedShowTessControls)
                    {
                        using (new EditorGUI.DisabledScope(!isModifiedFromDefault))
                        {
                            if (GUILayout.Button(IT.T("重設"), EditorStyles.miniButton, GUILayout.Height(18f), MacaronGUI.FitWidth(IT.T("重設"), EditorStyles.miniButton, 48f)))
                            {
                                resetClicked = true;
                            }
                        }
                    }
                }

                EditorGUILayout.LabelField(
                    IT.T("逐像素平滑法線已常駐啟用；開啟後僅於 PC 建置與預覽時自動細分接觸處外輪廓，不修改專案材質資產（Quest／Android 與特殊著色器自動維持平滑法線）。"),
                    EditorStyles.wordWrappedMiniLabel);

                float nextMaxFactor = currentMaxFactor;
                float nextTargetEdgeMm = currentTargetEdgeMm;
                if (latchedShowTessControls)
                {
                    GUILayout.Space(2f);
                    if (latchedNonPcPlatform)
                    {
                        EditorGUILayout.HelpBox(
                            IT.T("目前建置目標非 PC 桌機平台，上傳時將自動略過硬體細分並維持逐像素平滑法線（切換回 Windows／Linux 即可自動生效）。"),
                            MessageType.Info);
                    }

                    var maxFactorLabel = new GUIContent(
                        IT.T("最大細分倍率"),
                        IT.T("接觸處三角形的最大細分上限（1～16，預設 6）。數值越高輪廓越圓潤，GPU 頂點負擔略增。"));
                    var targetEdgeLabel = new GUIContent(
                        IT.T("目標邊長 (mm)"),
                        IT.T("細分後的目標三角形邊長（2～20 mm，預設 2 mm）。數值越小網格越細密；原本已夠細的網格不會多餘細分。"));

                    nextMaxFactor = EditorGUILayout.Slider(
                        maxFactorLabel,
                        currentMaxFactor,
                        MacaronIndent.MinTessMaxFactor,
                        MacaronIndent.MaxTessMaxFactor);
                    nextTargetEdgeMm = EditorGUILayout.Slider(
                        targetEdgeLabel,
                        currentTargetEdgeMm,
                        MacaronIndent.MinTessTargetEdge * 1000f,
                        MacaronIndent.MaxTessTargetEdge * 1000f);
                }

                bool changed = EditorGUI.EndChangeCheck();
                if (resetClicked)
                {
                    GUI.FocusControl(null);
                    Undo.RecordObject(indent, "Reset lilMCR Skin Press Tessellation");
                    indent.tessellationMaxFactor = MacaronIndent.DefaultTessMaxFactor;
                    indent.tessellationTargetEdge = MacaronIndent.DefaultTessTargetEdge;
                    if (PrefabUtility.IsPartOfPrefabInstance(indent))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(indent);
                    EditorUtility.SetDirty(indent);
                    if (avatar.scene.IsValid())
                        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatar.scene);
                    MacaronIndentPreview.RefreshActivePreview();
                    onMaterialsChanged?.Invoke();
                }
                else if (changed)
                {
                    Undo.RecordObject(indent, "Edit lilMCR Skin Press Tessellation");
                    indent.autoTessellation = nextAutoTess;
                    if (latchedShowTessControls)
                    {
                        indent.tessellationMaxFactor = Mathf.Clamp(
                            nextMaxFactor,
                            MacaronIndent.MinTessMaxFactor,
                            MacaronIndent.MaxTessMaxFactor);
                        indent.tessellationTargetEdge = Mathf.Clamp(
                            nextTargetEdgeMm * 0.001f,
                            MacaronIndent.MinTessTargetEdge,
                            MacaronIndent.MaxTessTargetEdge);
                    }
                    if (PrefabUtility.IsPartOfPrefabInstance(indent))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(indent);
                    EditorUtility.SetDirty(indent);
                    if (avatar.scene.IsValid())
                        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatar.scene);
                    MacaronIndentPreview.RefreshActivePreview();
                    onMaterialsChanged?.Invoke();
                }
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
            int enabledSlotCount = 0;
            MacaronIndent[] avatarComponents = AvatarComponents(avatar);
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
                            bool asked = ReplaceTargetRenderer(avatar, indent, i, edited);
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
                            bool on = GetMaterialSlotEnabled(avatarComponents, r, slot, current);
                            bool next = EditorGUILayout.ToggleLeft($"{source.name} [{slot + 1}]", on);
                            if (next) enabledSlotCount++;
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
                Renderer removed = indent.targetRenderers[removeIdx];
                bool asked = MacaronIndentMaterialSync.ReleaseRenderer(indent, removed);
                indent.targetRenderers.RemoveAll(x => x == removed);
                EditorUtility.SetDirty(indent);
                InvalidateAaoCache();
                MacaronIndentPreview.RefreshActivePreview();
                if (asked) GUIUtility.ExitGUI();
            }

            if (validCount == 0)
            {
                EditorGUILayout.LabelField(IT.T("請拖曳或選擇要套用凹陷的網格，再勾選要啟用的材質球。"), EditorStyles.wordWrappedMiniLabel);
            }
            else if (enabledSlotCount == 0)
            {
                EditorGUILayout.HelpBox(IT.T("已加入目標網格，但尚未勾選任何材質球；請勾選下方材質球以啟用 Skin Press。"), MessageType.Warning);
            }
        }

        private static void DrawSafeguardWarnings(GameObject avatar, MacaronIndent indent)
        {
            if (!indent.allowOthers && !indent.allowSelf)
            {
                EditorGUILayout.HelpBox(IT.T("「接收他人的手」與「接收自己的手」皆已關閉，建置後不會觸發任何凹陷。"), MessageType.Warning);
            }

            var checkedTargets = new List<Renderer>();
            var checkedSet = new HashSet<Renderer>();
            if (!indent.autoDetectRenderers)
            {
                if (indent.targetRenderers != null)
                {
                    for (int i = 0; i < indent.targetRenderers.Count; i++)
                    {
                        Renderer r = indent.targetRenderers[i];
                        if (r != null && r.transform.IsChildOf(avatar.transform) && checkedSet.Add(r))
                            checkedTargets.Add(r);
                    }
                }
            }
            else
            {
                MacaronIndent[] avatarComponents = AvatarComponents(avatar);
                List<Renderer> all = MacaronCore.AvatarRenderers(avatar);
                for (int i = 0; i < all.Count; i++)
                {
                    Renderer r = all[i];
                    if (r == null) continue;
                    Material[] slots = r.sharedMaterials;
                    if (slots == null) continue;
                    for (int slot = 0; slot < slots.Length; slot++)
                    {
                        Material current = slots[slot];
                        Material source = MacaronIndentPreview.SourceMaterial(r, slot, current);
                        if (MacaronCore.IsMacaronMaterial(source) && source.HasProperty("_MCR_IndentEnable")
                            && GetMaterialSlotEnabled(avatarComponents, r, slot, current) && checkedSet.Add(r))
                        {
                            checkedTargets.Add(r);
                            break;
                        }
                    }
                }
            }

            if (checkedTargets.Count == 0) return;

            MacaronIndentAaoHelper.Analysis aao = GetCachedAaoAnalysis(avatar, indent);
            var brokenSources = new List<string>();
            var mergedGroups = new Dictionary<Renderer, List<string>>();
            var mergedOrder = new List<Renderer>();

            for (int i = 0; i < checkedTargets.Count; i++)
            {
                Renderer r = checkedTargets[i];
                if (!aao.TryResolveMergeTarget(r, out Renderer finalDest)) continue;
                if (finalDest == null)
                {
                    brokenSources.Add(r.name);
                }
                else
                {
                    if (!mergedGroups.TryGetValue(finalDest, out List<string> names))
                    {
                        names = new List<string>();
                        mergedGroups.Add(finalDest, names);
                        mergedOrder.Add(finalDest);
                    }
                    names.Add(r.name);
                }
            }

            if (brokenSources.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    IT.F("偵測到 AAO Merge Skinned Mesh 會合併目標網格（{0}），但該元件所在物件缺少 SkinnedMeshRenderer，建置時可能導致凹陷失效。",
                        string.Join(", ", brokenSources)),
                    MessageType.Error);
            }

            for (int i = 0; i < mergedOrder.Count; i++)
            {
                Renderer finalDest = mergedOrder[i];
                string joinedSources = string.Join(", ", mergedGroups[finalDest]);
                bool destInManualList = indent.targetRenderers != null && indent.targetRenderers.Contains(finalDest);
                if (indent.autoDetectRenderers)
                {
                    EditorGUILayout.HelpBox(
                        IT.F("偵測到 AAO Merge Skinned Mesh 會將目標網格（{0}）合併到「{1}」，建置時會自動偵測並套用到合併後的網格。",
                            joinedSources, finalDest.name),
                        MessageType.Info);
                }
                else if (destInManualList)
                {
                    EditorGUILayout.HelpBox(
                        IT.F("偵測到 AAO Merge Skinned Mesh 會將目標網格（{0}）合併到「{1}」（已在目標清單中），建置時會自動套用到合併後的網格。",
                            joinedSources, finalDest.name),
                        MessageType.Info);
                }
                else
                {
                    EditorGUILayout.HelpBox(
                        IT.F("偵測到 AAO Merge Skinned Mesh 會將目標網格（{0}）合併到「{1}」。建置時會自動追蹤到合併後的網格；若合併後材質被改動或仍無凹陷，請將「{1}」加入目標網格或取消合併該網格。",
                            joinedSources, finalDest.name),
                        MessageType.Warning);
                }
            }

            if (aao.HasTraceAndOptimizeAutoMerge && !aao.HasAaoApiBridge && !indent.autoDetectRenderers)
            {
                EditorGUILayout.HelpBox(
                    IT.T("偵測到舊版 Avatar Optimizer（AAO < 1.9.0）的 Trace and Optimize 已啟用自動合併網格；舊版 AAO 可能無法自動追蹤 Skin Press 的目標網格，建議更新至 AAO 1.9.0 以上，或在 AAO 中關閉自動合併網格。"),
                    MessageType.Warning);
            }
        }

        /// <summary>
        /// Another mesh in this row of the target list (null = none). A mesh of another avatar and one that is already
        /// listed are ignored. Returns true when a dialog was shown.
        /// </summary>
        internal static bool ReplaceTargetRenderer(GameObject avatar, MacaronIndent indent, int row, Renderer edited)
        {
            if (edited != null && (!edited.transform.IsChildOf(avatar.transform) || indent.targetRenderers.Contains(edited))) return false;
            Renderer old = indent.targetRenderers[row];
            Undo.RecordObject(indent, "Change Target Mesh");
            indent.autoDetectRenderers = false;
            // The new mesh first: materials it shares with the old one stay on.
            indent.targetRenderers[row] = edited;
            bool asked = !indent.targetRenderers.Contains(old) && MacaronIndentMaterialSync.ReleaseRenderer(indent, old);
            EditorUtility.SetDirty(indent);
            InvalidateAaoCache();
            MacaronIndentPreview.RefreshActivePreview();
            return asked;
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
            InvalidateAaoCache();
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

    /// <summary>
    /// Soft-reflection reader for Avatar Optimizer (AAO) MergeSkinnedMesh and TraceAndOptimize components so
    /// lilMCR.Indent.Editor stays decoupled from AAO assemblies and works across AAO versions.
    /// </summary>
    internal static class MacaronIndentAaoHelper
    {
        private const string MergeSkinnedMeshTypeName = "Anatawa12.AvatarOptimizer.MergeSkinnedMesh";
        private const string TraceAndOptimizeTypeName = "Anatawa12.AvatarOptimizer.TraceAndOptimize";
        private const string AaoBridgeTypeName = "liltoon_MCR.Indent.MacaronIndentAaoInformation, lilMCR.Indent.AAO";

        internal sealed class Analysis
        {
            public readonly Dictionary<Renderer, Renderer> DirectMergeTarget = new Dictionary<Renderer, Renderer>();
            public bool HasTraceAndOptimizeAutoMerge;
            public bool HasAaoApiBridge;

            public bool TryResolveMergeTarget(Renderer source, out Renderer finalDestination)
            {
                finalDestination = null;
                if (source == null || !DirectMergeTarget.TryGetValue(source, out Renderer next)) return false;

                var visited = new HashSet<Renderer> { source };
                Renderer current = next;
                for (int hop = 0; hop < 16 && current != null; hop++)
                {
                    if (!visited.Add(current)) break;
                    if (!DirectMergeTarget.TryGetValue(current, out Renderer further)) break;
                    current = further;
                }
                finalDestination = current;
                return true;
            }
        }

        public static Analysis Analyze(GameObject avatarRoot)
        {
            var analysis = new Analysis
            {
                HasAaoApiBridge = Type.GetType(AaoBridgeTypeName) != null,
            };
            if (avatarRoot == null) return analysis;

            Component[] components = avatarRoot.GetComponentsInChildren<Component>(true);
            Transform rootTransform = avatarRoot.transform;
            for (int i = 0; i < components.Length; i++)
            {
                Component c = components[i];
                if (c == null) continue;
                if (c is Behaviour beh && (!beh.enabled || !IsActiveRelativeToRoot(beh.transform, rootTransform))) continue;

                Type t = c.GetType();
                string fullName = t.FullName;
                if (fullName == MergeSkinnedMeshTypeName)
                {
                    Renderer dest = c.GetComponent<SkinnedMeshRenderer>();
                    RecordSourcesFromMember(c, t, "SourceSkinnedMeshRenderers", "renderersSet", dest, analysis.DirectMergeTarget);
                    RecordSourcesFromMember(c, t, "SourceStaticMeshRenderers", "staticRenderersSet", dest, analysis.DirectMergeTarget);
                }
                else if (fullName == TraceAndOptimizeTypeName)
                {
                    if (ReadBoolMember(c, t, "mergeSkinnedMesh", "MergeSkinnedMesh"))
                        analysis.HasTraceAndOptimizeAutoMerge = true;
                }
            }
            return analysis;
        }

        private static void RecordSourcesFromMember(
            Component comp,
            Type type,
            string propName,
            string fieldName,
            Renderer dest,
            Dictionary<Renderer, Renderer> map)
        {
            IEnumerable items = ReadEnumerable(comp, type, propName, fieldName);
            if (items == null) return;
            foreach (object obj in items)
            {
                var src = obj as Renderer;
                if (src == null || src == dest) continue;
                if (!map.TryGetValue(src, out Renderer existing) || (existing == null && dest != null))
                    map[src] = dest;
            }
        }

        private static IEnumerable ReadEnumerable(Component comp, Type type, string propName, string fieldName)
        {
            try
            {
                PropertyInfo prop = type.GetProperty(propName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (prop != null && prop.GetValue(comp) is IEnumerable enumerable) return enumerable;
            }
            catch { }

            try
            {
                FieldInfo field = type.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                object raw = field != null ? field.GetValue(comp) : null;
                if (raw == null) return null;
                if (raw is IEnumerable enumerable) return enumerable;
                MethodInfo getAsSet = raw.GetType().GetMethod("GetAsSet", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (getAsSet != null && getAsSet.Invoke(raw, null) is IEnumerable setEnumerable) return setEnumerable;
                FieldInfo innerSet = raw.GetType().GetField("set", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (innerSet != null && innerSet.GetValue(raw) is IEnumerable innerEnumerable) return innerEnumerable;
            }
            catch { }

            return null;
        }

        private static bool ReadBoolMember(Component comp, Type type, string fieldName, string propName)
        {
            try
            {
                FieldInfo field = type.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (field != null && field.GetValue(comp) is bool b) return b;
            }
            catch { }

            try
            {
                PropertyInfo prop = type.GetProperty(propName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (prop != null && prop.GetValue(comp) is bool b) return b;
            }
            catch { }

            return false;
        }

        private static bool IsActiveRelativeToRoot(Transform t, Transform root)
        {
            for (Transform cur = t; cur != null && cur != root; cur = cur.parent)
            {
                if (!cur.gameObject.activeSelf) return false;
            }
            return true;
        }
    }
}
