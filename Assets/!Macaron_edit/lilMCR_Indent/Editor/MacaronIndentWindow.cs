using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Unified Skin Press setup &amp; live test-hand window under Macaron > Skin Press.
    /// </summary>
    public sealed class MacaronIndentWindow : EditorWindow
    {
        [SerializeField] private GameObject avatar;
        private Vector2 scroll;
        private string statusMessage;

        [MenuItem(MacaronCore.MenuRoot + "Skin Press 肌のへこみ", false, 11)]
        public static void Open()
        {
            var window = GetWindow<MacaronIndentWindow>();
            window.minSize = new Vector2(440f, 520f);
            window.TryResolveFromSelection();
            window.Show();
            window.Focus();
        }

        public static void OpenFor(GameObject target)
        {
            var window = GetWindow<MacaronIndentWindow>();
            window.minSize = new Vector2(440f, 520f);
            window.SetAvatar(target);
            window.Show();
            window.Focus();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("lilMCR · " + IT.T("皮膚凹陷設定"));
            // Also runs on every script reload and Play Mode change: the avatar the window is already on stays.
            if (avatar == null) TryResolveFromSelection();
            if (avatar != null) MacaronIndentPreview.SetAvatar(avatar);
            MacaronUndoHelper.Subscribe(OnUndoRedo);
        }

        private void OnUndoRedo()
        {
            statusMessage = null;
            Repaint();
        }

        private void OnDisable()
        {
            MacaronUndoHelper.Unsubscribe(OnUndoRedo);
            if (MacaronIndentPreview.FindSceneTestHand() == null)
            {
                MacaronIndentPreview.StopPreview();
            }
        }

        private void OnSelectionChange()
        {
            if (avatar == null && TryResolveFromSelection()) Repaint();
        }

        private bool TryResolveFromSelection()
        {
            GameObject selected = Selection.activeGameObject;
            if (!IsSceneObject(selected)) return false;
            Transform root = MacaronCore.FindAvatarRoot(selected.transform);
            if (root == null || root.gameObject == MacaronIndentPreview.FindSceneTestHand()) return false;
            SetAvatar(root.gameObject);
            return true;
        }

        private void SetAvatar(GameObject target)
        {
            GameObject resolved = null;
            if (IsSceneObject(target))
            {
                Transform root = MacaronCore.FindAvatarRoot(target.transform);
                resolved = root != null ? root.gameObject : target;
            }
            if (avatar == resolved) return;
            avatar = resolved;
            statusMessage = null;
            MacaronIndentPreview.SetAvatar(avatar);
        }

        private static bool IsSceneObject(GameObject go)
        {
            return go != null && go.scene.IsValid() && !EditorUtility.IsPersistent(go);
        }

        private void OnGUI()
        {
            titleContent.text = "lilMCR · " + IT.T("皮膚凹陷設定");
            MacaronGUI.Banner(
                "lilMCR · " + IT.T("皮膚凹陷設定"),
                IT.T("透過 VRChat Contacts 即時偵測手指與手掌接觸，在皮膚或布料表面產生平滑凹陷與接觸暗影。"));
            ML.LanguagePopup();

            if (IsSceneObject(avatar))
            {
                if (MacaronGUI.BigButton(IT.T("在 lilMCR 統一設定中編輯（含視覺圖與測試手）"), 26f))
                {
                    MacaronBatchEditor.OpenForSection(avatar, "indent");
                }
                GUILayout.Space(4f);
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);

            MacaronIndent indent = DrawStepAvatar();
            DrawStepSettings(indent);

            EditorGUILayout.EndScrollView();
        }

        private MacaronIndent DrawStepAvatar()
        {
            MacaronIndent indent = null;
            MacaronGUI.Step(1, ML.T("選擇角色"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                var picked = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck()) SetAvatar(picked);

                if (!IsSceneObject(avatar))
                {
                    EditorGUILayout.HelpBox(IT.T("請在場景中選取角色。"), MessageType.Info);
                }
                else
                {
                    indent = avatar.GetComponentInChildren<MacaronIndent>(true);
                    if (indent == null)
                    {
                        if (GUILayout.Button(IT.T("加入 Skin Press"), GUILayout.Height(24f)))
                        {
                            indent = AddOrUpdateIndentOnAvatar(avatar, out statusMessage, false);
                        }
                    }
                    else
                    {
                        if (GUILayout.Button(IT.T("從角色移除 Skin Press"), GUILayout.Height(22f)))
                        {
                            statusMessage = RemoveIndent(avatar, indent, out bool asked);
                            // A dialog in the middle of the layout pass breaks it: end this pass, the next one redraws.
                            if (asked) GUIUtility.ExitGUI();
                            indent = avatar.GetComponentInChildren<MacaronIndent>(true);
                        }
                    }
                }

                if (!string.IsNullOrEmpty(statusMessage))
                {
                    EditorGUILayout.HelpBox(statusMessage, MessageType.Info);
                }

#if !LILMCR_NDMF
                EditorGUILayout.HelpBox(IT.T("此角色尚未安裝 NDMF；建置時不會自動烘焙平滑法線或產生 Contact Receiver。"), MessageType.Warning);
#endif
            }
            GUILayout.Space(6f);
            return indent;
        }

        private void DrawStepSettings(MacaronIndent indent)
        {
            MacaronGUI.Step(2, IT.T("接觸接收設定"));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (!IsSceneObject(avatar))
                {
                    EditorGUILayout.HelpBox(IT.T("請在場景中選取角色。"), MessageType.None);
                }
                else if (indent == null)
                {
                    EditorGUILayout.HelpBox(IT.T("請先點擊上方「加入 Skin Press」。"), MessageType.None);
                }
                else
                {
                    MacaronIndentInspector.DrawUnifiedSkinPressBody(avatar, indent, null, false);
                }
            }
        }

        // An Add Component on the avatar, a mesh, or a user object is not ownership of that object.
        // A holder with children, missing scripts or additional components is also user-managed.
        private static bool IsDedicatedHolder(GameObject avatarRoot, MacaronIndent comp)
        {
            if (comp == null || comp.gameObject == avatarRoot || comp.transform.childCount != 0) return false;
            if (comp.name != MacaronIndent.ObjectName && comp.name != MacaronIndent.LegacyObjectName) return false;
            Transform parent = comp.transform.parent;
            if (parent == null || (parent != avatarRoot.transform && parent != MacaronContainer.FindRoot(avatarRoot))) return false;
            foreach (Component other in comp.GetComponents<Component>())
                if (other == null || (!(other is Transform) && other != comp)) return false;
            return true;
        }

        internal static MacaronIndent AddOrUpdateIndentOnAvatar(GameObject avatarRoot, out string message, bool selectObject = false)
        {
            message = null;
            if (!IsSceneObject(avatarRoot)) return null;

            MacaronIndent existing = avatarRoot.GetComponentInChildren<MacaronIndent>(true);
            if (existing != null && !IsDedicatedHolder(avatarRoot, existing))
            {
                // InstallIndentMenu strips legacy MA components from its argument. Never give it a user object.
                message = IT.T("已保留自訂物件上的 Skin Press；未移動物件或變更選單。");
                if (selectObject) Selection.activeGameObject = existing.gameObject;
                return existing;
            }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add or Update lilMCR Skin Press");

            Transform container = MacaronContainer.EnsureRoot(avatarRoot);
            MacaronIndent comp = existing;
            if (comp == null)
            {
                var go = new GameObject(MacaronIndent.ObjectName);
                Undo.RegisterCreatedObjectUndo(go, "Add lilMCR Skin Press");
                Undo.SetTransformParent(go.transform, container != null ? container : avatarRoot.transform, false, "Add lilMCR Skin Press");
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
                comp = Undo.AddComponent<MacaronIndent>(go);
                comp.autoDetectRenderers = false;
            }
            else
            {
                if (comp.gameObject.name == MacaronIndent.LegacyObjectName && MacaronContainer.CanRestructure(comp.gameObject))
                {
                    Undo.RecordObject(comp.gameObject, "Rename to lilMCR_SkinPress");
                    comp.gameObject.name = MacaronIndent.ObjectName;
                }
                if (container != null && comp.transform.parent != container && MacaronContainer.CanRestructure(comp.gameObject))
                {
                    Undo.SetTransformParent(comp.transform, container, false, "Move lilMCR Skin Press");
                    comp.transform.localPosition = Vector3.zero;
                    comp.transform.localRotation = Quaternion.identity;
                    comp.transform.localScale = Vector3.one;
                }
            }

            Undo.RecordObject(comp, "Link lilMCR Master Switch");
            comp.installMenu = true;
            EditorUtility.SetDirty(comp);

            message = MacaronLightAdjuster.InstallIndentMenu(
                avatarRoot,
                comp.gameObject,
                MacaronIndentInspector.GeneratedFolderFor(avatarRoot));

            Undo.CollapseUndoOperations(group);
            if (selectObject)
            {
                Selection.activeGameObject = comp.gameObject;
                EditorGUIUtility.PingObject(comp.gameObject);
            }
            return comp;
        }

        internal static string RemoveIndentFromAvatar(GameObject avatarRoot, MacaronIndent comp) =>
            RemoveIndent(avatarRoot, comp, out _);

        /// <summary>asked: a dialog was shown (the caller's GUI pass should end).</summary>
        internal static string RemoveIndent(GameObject avatarRoot, MacaronIndent comp, out bool asked)
        {
            asked = false;
            if (!IsSceneObject(avatarRoot) || comp == null || !comp.transform.IsChildOf(avatarRoot.transform)) return null;
            GameObject go = comp.gameObject;
            bool canMove = MacaronContainer.CanRestructure(go);
            if (!canMove && !PrefabUtility.IsAddedComponentOverride(comp))
            {
                return IT.T("此物件屬於 Prefab 內部結構，無法在場景直接移除，請開啟 Prefab 模式（Prefab Stage）操作。");
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Remove lilMCR Skin Press");
            asked = DisableIndentOnTargetMaterials(avatarRoot, comp);
            if (canMove && IsDedicatedHolder(avatarRoot, comp))
            {
                MacaronLightAdjuster.RemoveIndentMenu(avatarRoot, go);
                Undo.DestroyObjectImmediate(go);
                MacaronContainer.CleanupEmptyRoot(avatarRoot);
            }
            else
            {
                Undo.DestroyObjectImmediate(comp);
            }
            MacaronIndentPreview.RefreshActivePreview();
            Undo.CollapseUndoOperations(group);
            return null;
        }

        // Removing Skin Press also turns it off on its target materials, so none keeps _MCR_INDENT_ON without a receiver.
        // A material another avatar also uses is changed only when the user confirms. True when that dialog was shown.
        private static bool DisableIndentOnTargetMaterials(GameObject avatarRoot, MacaronIndent comp)
        {
            IEnumerable<Renderer> renderers = comp.autoDetectRenderers
                ? (IEnumerable<Renderer>)avatarRoot.GetComponentsInChildren<Renderer>(true)
                : comp.targetRenderers;
            var mats = new List<Material>();
            if (renderers != null)
            {
                foreach (Renderer r in renderers)
                {
                    if (r == null || !r.transform.IsChildOf(avatarRoot.transform)) continue;
                    foreach (Material rawMat in r.sharedMaterials)
                    {
                        Material m = MacaronCore.UnwrapPreviewMaterial(rawMat);
                        if (m == null || mats.Contains(m) || !m.HasProperty("_MCR_IndentEnable")) continue;
                        if (m.GetFloat("_MCR_IndentEnable") > 0.5f || m.IsKeywordEnabled(MacaronCore.KeywordIndent)) mats.Add(m);
                    }
                }
            }
            if (mats.Count == 0) return false;

            var paths = new List<string>();
            foreach (Material m in mats)
            {
                string p = AssetDatabase.GetAssetPath(m);
                if (!string.IsNullOrEmpty(p)) paths.Add(p);
            }
            HashSet<string> shared = paths.Count > 0 ? MacaronCore.FindExternallyReferencedAssets(avatarRoot, paths) : new HashSet<string>();
            bool changeShared = false;
            if (shared.Count > 0)
            {
                var names = new List<string>();
                foreach (Material m in mats) if (shared.Contains(AssetDatabase.GetAssetPath(m))) names.Add(m.name);
                changeShared = EditorUtility.DisplayDialog(
                    IT.T("從角色移除 Skin Press"),
                    IT.F("以下材質也被其他角色使用：\n{0}\n\n要一併關閉這些材質的 Skin Press 嗎？", string.Join("\n", names.ToArray())),
                    IT.T("一併關閉"),
                    IT.T("保留"));
            }

            foreach (Material m in mats)
            {
                if (!changeShared && shared.Contains(AssetDatabase.GetAssetPath(m))) continue;
                Undo.RecordObject(m, "Remove lilMCR Skin Press");
                m.SetFloat("_MCR_IndentEnable", 0f);
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
                MacaronIndentMaterialSync.Acknowledge(m);
            }
            return shared.Count > 0;
        }
    }
}
