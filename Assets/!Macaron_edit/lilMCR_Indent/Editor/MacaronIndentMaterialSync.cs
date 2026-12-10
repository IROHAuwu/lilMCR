using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Keeps a Skin Press component's target mesh list and the Skin Press checkbox of its avatar's materials in step,
    /// whichever side is changed:
    ///   - a material turned on (material inspector, Batch Settings, anything): every mesh of that avatar that uses it
    ///     joins the target list;
    ///   - a material turned off: a target mesh that has no Skin Press material left leaves the list;
    ///   - a mesh that newly appears on the avatar with a checked material (an outfit added later) joins the list.
    /// Only these changes add a mesh. A mesh the user removed from the panel stays out while its material stays checked
    /// for the other meshes that share it; the list is never "completed" on every look.
    /// The component's own panel changes both sides itself and tells this class (Acknowledge / ReleaseRenderer), so a
    /// mesh added there with its materials still unchecked stays in the list.
    /// The scene is searched for components only after the hierarchy changed (hierarchy / structure change events, Undo,
    /// a scene or Prefab Stage opened or closed, a script reload); with no Skin Press in the open scenes the poll does
    /// nothing. Avatars whose component uses "auto detect" are left alone: they have no list.
    /// The list change is not an Undo step of its own: it always follows the checkboxes, so one Ctrl+Z on a checkbox
    /// brings the list back with it (a separate step would make the first Ctrl+Z only revert the list).
    /// </summary>
    [InitializeOnLoad]
    internal static class MacaronIndentMaterialSync
    {
        const string EnableProperty = "_MCR_IndentEnable";
        const double Interval = 0.3;
        static double nextCheck;
        // Last seen checkbox state of every material on an avatar with Skin Press. A change from this state is what
        // counts as "turned on / off"; a material seen for the first time is only recorded.
        static readonly Dictionary<Material, bool> Known = new Dictionary<Material, bool>();
        static readonly HashSet<Material> TurnedOn = new HashSet<Material>();
        static readonly HashSet<Material> TurnedOff = new HashSet<Material>();
        // Meshes each component has already seen on its avatar. A mesh not in here is new to the avatar.
        static readonly Dictionary<MacaronIndent, HashSet<Renderer>> SeenRenderers = new Dictionary<MacaronIndent, HashSet<Renderer>>();
        // Components in the open scenes, searched again only after the hierarchy changed (no idle scene scan).
        static readonly List<MacaronIndent> Components = new List<MacaronIndent>();
        static bool componentsDirty = true;

        static MacaronIndentMaterialSync()
        {
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
            EditorApplication.hierarchyChanged -= MarkComponentsDirty;
            EditorApplication.hierarchyChanged += MarkComponentsDirty;
            ObjectChangeEvents.changesPublished -= OnChangesPublished;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened -= OnSceneOpened;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += OnSceneOpened;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed -= OnSceneClosed;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += OnSceneClosed;
            UnityEditor.SceneManagement.PrefabStage.prefabStageOpened -= OnPrefabStage;
            UnityEditor.SceneManagement.PrefabStage.prefabStageOpened += OnPrefabStage;
            UnityEditor.SceneManagement.PrefabStage.prefabStageClosing -= OnPrefabStage;
            UnityEditor.SceneManagement.PrefabStage.prefabStageClosing += OnPrefabStage;
            // Undo / Redo of a checkbox: the list follows on the next update instead of 0.3 s later.
            UndoHook(true);
        }

        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        static void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        static void UndoEvent(in UndoRedoInfo info) { OnUndoRedo(); }
#else
        static void UndoHook(bool on) { Undo.undoRedoPerformed -= OnUndoRedo; if (on) Undo.undoRedoPerformed += OnUndoRedo; }
#endif

        static void OnUndoRedo() { nextCheck = 0; componentsDirty = true; }

        static void MarkComponentsDirty() { componentsDirty = true; }
        static void OnSceneOpened(UnityEngine.SceneManagement.Scene scene, UnityEditor.SceneManagement.OpenSceneMode mode) { componentsDirty = true; }
        static void OnSceneClosed(UnityEngine.SceneManagement.Scene scene) { componentsDirty = true; }
        static void OnPrefabStage(UnityEditor.SceneManagement.PrefabStage stage) { componentsDirty = true; }

        // Adding or removing a component is a structure change; hierarchyChanged alone is not raised for it everywhere.
        static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            for (int i = 0; i < stream.length; i++)
            {
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeGameObjectStructure:
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                    case ObjectChangeKind.ChangeScene:
                        componentsDirty = true;
                        return;
                }
            }
        }

        static void RefreshComponents()
        {
            componentsDirty = false;
            Components.Clear();
            foreach (Object o in Object.FindObjectsOfType(typeof(MacaronIndent), true))
            {
                var indent = o as MacaronIndent;
                if (indent != null && !EditorUtility.IsPersistent(indent)) Components.Add(indent);
            }
        }

        internal static bool IsOn(Material m)
        {
            return m != null && m.HasProperty(EnableProperty) && m.GetFloat(EnableProperty) > 0.5f;
        }

        /// <summary>The component panel changed this material's checkbox itself: do not treat it as a material-side change.</summary>
        internal static void Acknowledge(Material m)
        {
            if (m != null) Known[m] = IsOn(m);
        }

        /// <summary>
        /// A mesh leaves the target list from the component panel (removed or replaced): its Skin Press materials that no
        /// other target mesh of this component uses are turned off, so none keeps _MCR_INDENT_ON without a receiver.
        /// A material another avatar, scene or Prefab also uses is turned off only when the user confirms, as when Skin
        /// Press is removed from the avatar. Kept on, it does not bring the mesh back: only a material that is turned on
        /// adds meshes. Returns true when a dialog was shown (the caller's GUI pass should end).
        /// </summary>
        internal static bool ReleaseRenderer(MacaronIndent indent, Renderer removed)
        {
            if (indent == null || removed == null) return false;
            var stillUsed = new HashSet<Material>();
            if (indent.targetRenderers != null)
            {
                foreach (Renderer r in indent.targetRenderers)
                {
                    if (r == null || r == removed) continue;
                    foreach (Material m in r.sharedMaterials) if (m != null) stillUsed.Add(m);
                }
            }
            var mats = new List<Material>();
            foreach (Material m in removed.sharedMaterials)
            {
                if (m == null || stillUsed.Contains(m) || !IsOn(m) || mats.Contains(m)) continue;
                mats.Add(m);
            }
            if (mats.Count == 0) return false;

            var paths = new List<string>();
            foreach (Material m in mats)
            {
                string p = AssetDatabase.GetAssetPath(m);
                if (!string.IsNullOrEmpty(p)) paths.Add(p);
            }
            Transform root = MacaronCore.FindAvatarRoot(indent.transform);
            GameObject avatar = root != null ? root.gameObject : indent.transform.root.gameObject;
            HashSet<string> shared = paths.Count > 0 ? MacaronCore.FindExternallyReferencedAssets(avatar, paths) : new HashSet<string>();
            bool dialogShown = false, changeShared = false;
            if (shared.Count > 0)
            {
                var names = new List<string>();
                foreach (Material m in mats) if (shared.Contains(AssetDatabase.GetAssetPath(m))) names.Add(m.name);
                changeShared = EditorUtility.DisplayDialog(
                    IT.T("移除目標網格"),
                    IT.F("以下材質也被其他角色使用：\n{0}\n\n要一併關閉這些材質的 Skin Press 嗎？", string.Join("\n", names.ToArray())),
                    IT.T("一併關閉"),
                    IT.T("保留"));
                dialogShown = true;
            }
            foreach (Material m in mats)
            {
                if (!changeShared && shared.Contains(AssetDatabase.GetAssetPath(m))) continue;
                Undo.RecordObject(m, "Remove Target Mesh");
                m.SetFloat(EnableProperty, 0f);
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
                Acknowledge(m);
            }
            return dialogShown;
        }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < nextCheck) return;
            nextCheck = EditorApplication.timeSinceStartup + Interval;
            if (EditorApplication.isPlayingOrWillChangePlaymode || AnimationMode.InAnimationMode()) return;

            if (componentsDirty) RefreshComponents();
            if (Components.Count == 0)
            {
                if (SeenRenderers.Count > 0) SeenRenderers.Clear();
                return;
            }

            // Gather every avatar first, then read the checkboxes once: a material shared by two avatars must count as
            // "turned on" for both, not only for the one looked at first.
            var work = new List<KeyValuePair<MacaronIndent, GameObject>>();
            var renderersOf = new List<List<Renderer>>();
            foreach (MacaronIndent indent in Components)
            {
                if (indent == null || indent.autoDetectRenderers) continue;
                Transform root = MacaronCore.FindAvatarRoot(indent.transform);
                if (root == null) continue;
                work.Add(new KeyValuePair<MacaronIndent, GameObject>(indent, root.gameObject));
                renderersOf.Add(MacaronCore.AvatarRenderers(root.gameObject));
            }
            ReadCheckboxes(renderersOf);

            bool changed = false;
            for (int i = 0; i < work.Count; i++)
            {
                if (SyncAvatar(work[i].Key, work[i].Value, renderersOf[i])) changed = true;
            }
            // Forget components that were destroyed.
            if (SeenRenderers.Count > 0)
            {
                var gone = new List<MacaronIndent>();
                foreach (MacaronIndent k in SeenRenderers.Keys) if (k == null) gone.Add(k);
                foreach (MacaronIndent k in gone) SeenRenderers.Remove(k);
            }
            // Forget materials that were destroyed.
            if (Known.Count > 0)
            {
                var dead = new List<Material>();
                foreach (Material m in Known.Keys) if (m == null) dead.Add(m);
                foreach (Material m in dead) Known.Remove(m);
            }
            if (changed)
            {
                MacaronIndentPreview.RefreshActivePreview();
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
        }

        // Checkbox changes since the last look, over all avatars at once.
        static void ReadCheckboxes(List<List<Renderer>> renderersOf)
        {
            TurnedOn.Clear();
            TurnedOff.Clear();
            var seen = new HashSet<Material>();
            foreach (List<Renderer> renderers in renderersOf)
            {
                foreach (Renderer r in renderers)
                {
                    if (r == null) continue;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || !seen.Add(m) || !m.HasProperty(EnableProperty)) continue;
                        bool on = IsOn(m);
                        bool before;
                        if (Known.TryGetValue(m, out before))
                        {
                            if (before && !on) TurnedOff.Add(m);
                            else if (!before && on) TurnedOn.Add(m);
                        }
                        Known[m] = on;
                    }
                }
            }
        }

        static bool SyncAvatar(MacaronIndent indent, GameObject avatar, List<Renderer> renderers)
        {
            if (indent.targetRenderers == null) indent.targetRenderers = new List<Renderer>();

            // The first look at a component (after a script reload, or a scene just opened) only records its meshes.
            HashSet<Renderer> seenBefore;
            bool firstLook = !SeenRenderers.TryGetValue(indent, out seenBefore);
            if (firstLook) { seenBefore = new HashSet<Renderer>(); SeenRenderers[indent] = seenBefore; }

            var add = new List<Renderer>();
            var remove = new List<Renderer>();
            // A mesh joins when one of its materials was just checked, or when it is new to the avatar and already has a
            // checked material. A mesh the user took out of the list is neither, so it is not taken back.
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                bool isNew = seenBefore.Add(r) && !firstLook;
                if (indent.targetRenderers.Contains(r) || !r.transform.IsChildOf(avatar.transform)) continue;
                if (!MacaronIndentPreview.HasMacaronMaterial(r)) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || !IsOn(m)) continue;
                    if (isNew || TurnedOn.Contains(m)) { add.Add(r); break; }
                }
            }
            // A target mesh whose material was just unchecked leaves when none of its materials is checked any more.
            if (TurnedOff.Count > 0)
            {
                foreach (Renderer r in indent.targetRenderers)
                {
                    if (r == null) continue;
                    bool touched = false, anyOn = false;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        if (TurnedOff.Contains(m)) touched = true;
                        if (IsOn(m)) anyOn = true;
                    }
                    if (touched && !anyOn) remove.Add(r);
                }
            }
            if (add.Count == 0 && remove.Count == 0) return false;

            foreach (Renderer r in remove) indent.targetRenderers.Remove(r);
            foreach (Renderer r in add) indent.targetRenderers.Add(r);
            EditorUtility.SetDirty(indent);
            if (indent.gameObject.scene.IsValid()) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(indent.gameObject.scene);
            return true;
        }
    }
}
