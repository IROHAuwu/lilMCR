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
        sealed class AvatarCacheEntry
        {
            public MacaronIndent indent;
            public GameObject avatarRoot;
            public Renderer[] renderers;
            public ulong lastMaterialSig;
            public bool hasMaterialSig;
        }

        struct MatRange
        {
            public int start;
            public int count;
            public MatRange(int start, int count) { this.start = start; this.count = count; }
        }

        // Components in the open scenes, searched again only after the hierarchy changed (no idle scene scan).
        static readonly List<MacaronIndent> Components = new List<MacaronIndent>();
        static readonly Dictionary<MacaronIndent, AvatarCacheEntry> AvatarCache = new Dictionary<MacaronIndent, AvatarCacheEntry>();
        static readonly List<AvatarCacheEntry> s_work = new List<AvatarCacheEntry>();
        static readonly List<ulong> s_roundSigs = new List<ulong>();
        static readonly List<Material> s_matScratch = new List<Material>();
        static readonly List<Material> s_roundMats = new List<Material>();
        static readonly Dictionary<Renderer, MatRange> s_roundMatMap = new Dictionary<Renderer, MatRange>();
        static readonly Dictionary<Material, bool> s_roundOn = new Dictionary<Material, bool>();
        static readonly List<Renderer> s_add = new List<Renderer>();
        static readonly List<Renderer> s_remove = new List<Renderer>();
        static readonly List<MacaronIndent> s_gone = new List<MacaronIndent>();
        static readonly List<Material> s_dead = new List<Material>();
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
            AvatarCache.Clear();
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
            // A slot turned on for this mesh alone would keep _MCR_INDENT_ON in the build without a receiver. Slots
            // turned off stay off: their material can still be on for other meshes.
            if (indent.materialSlots != null)
                indent.materialSlots.RemoveAll(e => e != null && e.enabled && e.renderer == removed);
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

        static ulong HashStep(ulong hash, int value)
        {
            unchecked
            {
                hash ^= (uint)value;
                return hash * 1099511628211UL;
            }
        }

        static AvatarCacheEntry GetOrBuildCache(MacaronIndent indent)
        {
            AvatarCacheEntry entry;
            if (AvatarCache.TryGetValue(indent, out entry) && entry.avatarRoot != null)
                return entry;

            Transform root = MacaronCore.FindAvatarRoot(indent.transform);
            if (root == null)
            {
                AvatarCache.Remove(indent);
                return null;
            }

            if (entry == null) entry = new AvatarCacheEntry();
            entry.indent = indent;
            entry.avatarRoot = root.gameObject;
            entry.renderers = MacaronCore.AvatarRenderers(entry.avatarRoot).ToArray();
            entry.lastMaterialSig = 0;
            entry.hasMaterialSig = false;
            AvatarCache[indent] = entry;
            return entry;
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
            s_work.Clear();
            for (int i = 0; i < Components.Count; i++)
            {
                MacaronIndent indent = Components[i];
                if (indent == null) continue;
                if (indent.autoDetectRenderers)
                {
                    AvatarCacheEntry cached;
                    if (AvatarCache.TryGetValue(indent, out cached)) cached.hasMaterialSig = false;
                    continue;
                }
                AvatarCacheEntry entry = GetOrBuildCache(indent);
                if (entry == null) continue;
                s_work.Add(entry);
            }
            if (s_work.Count == 0) return;

            bool changed = false;
            try
            {
                ReadCheckboxes(s_work);

                bool anyCheckboxChanged = TurnedOn.Count > 0 || TurnedOff.Count > 0;
                for (int i = 0; i < s_work.Count; i++)
                {
                    AvatarCacheEntry entry = s_work[i];
                    ulong sig = s_roundSigs[i];
                    bool sigChanged = !entry.hasMaterialSig || entry.lastMaterialSig != sig;
                    bool needsSync = sigChanged || anyCheckboxChanged || !SeenRenderers.ContainsKey(entry.indent);
                    entry.lastMaterialSig = sig;
                    entry.hasMaterialSig = true;
                    if (needsSync && SyncAvatar(entry.indent, entry.avatarRoot, entry.renderers)) changed = true;
                }
                // Forget components that were destroyed.
                if (SeenRenderers.Count > 0)
                {
                    s_gone.Clear();
                    foreach (MacaronIndent k in SeenRenderers.Keys) if (k == null) s_gone.Add(k);
                    for (int i = 0; i < s_gone.Count; i++)
                    {
                        SeenRenderers.Remove(s_gone[i]);
                        AvatarCache.Remove(s_gone[i]);
                    }
                    s_gone.Clear();
                }
                // Forget materials that were destroyed.
                if (Known.Count > 0)
                {
                    s_dead.Clear();
                    foreach (Material m in Known.Keys) if (m == null) s_dead.Add(m);
                    for (int i = 0; i < s_dead.Count; i++) Known.Remove(s_dead[i]);
                    s_dead.Clear();
                }
            }
            finally
            {
                s_work.Clear();
                s_roundSigs.Clear();
                s_matScratch.Clear();
                s_roundMats.Clear();
                s_roundMatMap.Clear();
                s_roundOn.Clear();
                s_add.Clear();
                s_remove.Clear();
            }
            if (changed)
            {
                MacaronIndentPreview.RefreshActivePreview();
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
        }

        // Checkbox changes since the last look, over all avatars at once.
        static void ReadCheckboxes(List<AvatarCacheEntry> work)
        {
            TurnedOn.Clear();
            TurnedOff.Clear();
            s_roundSigs.Clear();
            s_roundMats.Clear();
            s_roundMatMap.Clear();
            s_roundOn.Clear();

            for (int w = 0; w < work.Count; w++)
            {
                Renderer[] renderers = work[w].renderers;
                ulong sig = 14695981039346656037UL;
                for (int ri = 0; ri < renderers.Length; ri++)
                {
                    Renderer r = renderers[ri];
                    if (r == null) continue;
                    sig = HashStep(sig, r.GetInstanceID());

                    MatRange range;
                    if (!s_roundMatMap.TryGetValue(r, out range))
                    {
                        s_matScratch.Clear();
                        r.GetSharedMaterials(s_matScratch);
                        int start = s_roundMats.Count;
                        int count = s_matScratch.Count;
                        for (int mi = 0; mi < count; mi++) s_roundMats.Add(s_matScratch[mi]);
                        range = new MatRange(start, count);
                        s_roundMatMap[r] = range;
                    }

                    sig = HashStep(sig, range.count);
                    int end = range.start + range.count;
                    for (int mi = range.start; mi < end; mi++)
                    {
                        Material m = s_roundMats[mi];
                        if (m == null)
                        {
                            sig = HashStep(sig, 0);
                            continue;
                        }
                        sig = HashStep(sig, m.GetInstanceID());

                        bool on;
                        if (!s_roundOn.TryGetValue(m, out on))
                        {
                            if (m.HasProperty(EnableProperty))
                            {
                                on = m.GetFloat(EnableProperty) > 0.5f;
                                bool before;
                                if (Known.TryGetValue(m, out before))
                                {
                                    if (before && !on) TurnedOff.Add(m);
                                    else if (!before && on) TurnedOn.Add(m);
                                }
                                Known[m] = on;
                            }
                            else
                            {
                                on = false;
                            }
                            s_roundOn[m] = on;
                        }
                        sig = HashStep(sig, on ? 1 : 0);
                    }
                }
                s_roundSigs.Add(sig);
            }
        }

        static bool IsOnCached(Material m)
        {
            if (m == null) return false;
            bool on;
            if (s_roundOn.TryGetValue(m, out on)) return on;
            return IsOn(m);
        }

        // Turned on for this mesh alone on the component panel: the build enables it whatever the material's checkbox says.
        static bool IsSlotOn(MacaronIndent indent, Renderer r, int slot, Material m)
        {
            bool on;
            return indent.TryGetMaterialSlot(r, slot, m, out on) && on;
        }

        static bool SyncAvatar(MacaronIndent indent, GameObject avatar, Renderer[] renderers)
        {
            if (indent.targetRenderers == null) indent.targetRenderers = new List<Renderer>();

            // The first look at a component (after a script reload, or a scene just opened) only records its meshes.
            HashSet<Renderer> seenBefore;
            bool firstLook = !SeenRenderers.TryGetValue(indent, out seenBefore);
            if (firstLook) { seenBefore = new HashSet<Renderer>(); SeenRenderers[indent] = seenBefore; }

            s_add.Clear();
            s_remove.Clear();
            // A mesh joins when one of its materials was just checked, or when it is new to the avatar and already has a
            // checked material. A mesh the user took out of the list is neither, so it is not taken back.
            for (int ri = 0; ri < renderers.Length; ri++)
            {
                Renderer r = renderers[ri];
                if (r == null) continue;
                bool isNew = seenBefore.Add(r) && !firstLook;
                if (indent.targetRenderers.Contains(r) || !r.transform.IsChildOf(avatar.transform)) continue;

                MatRange range;
                if (!s_roundMatMap.TryGetValue(r, out range) || range.count == 0) continue;
                int end = range.start + range.count;
                bool hasMacaron = false;
                bool shouldAdd = false;
                for (int mi = range.start; mi < end; mi++)
                {
                    Material m = s_roundMats[mi];
                    if (m == null) continue;
                    if (!hasMacaron && MacaronCore.IsMacaronMaterial(m)) hasMacaron = true;
                    if (!shouldAdd && IsOnCached(m) && (isNew || TurnedOn.Contains(m))) shouldAdd = true;
                    if (hasMacaron && shouldAdd) break;
                }
                if (hasMacaron && shouldAdd) s_add.Add(r);
            }
            // A target mesh whose material was just unchecked leaves when none of its materials is checked any more.
            if (TurnedOff.Count > 0)
            {
                for (int ti = 0; ti < indent.targetRenderers.Count; ti++)
                {
                    Renderer r = indent.targetRenderers[ti];
                    if (r == null) continue;
                    bool touched = false, anyOn = false;
                    MatRange range;
                    if (s_roundMatMap.TryGetValue(r, out range))
                    {
                        int end = range.start + range.count;
                        for (int mi = range.start; mi < end; mi++)
                        {
                            Material m = s_roundMats[mi];
                            if (m == null) continue;
                            if (TurnedOff.Contains(m)) touched = true;
                            if (IsOnCached(m) || IsSlotOn(indent, r, mi - range.start, m)) anyOn = true;
                        }
                    }
                    else
                    {
                        s_matScratch.Clear();
                        r.GetSharedMaterials(s_matScratch);
                        for (int mi = 0; mi < s_matScratch.Count; mi++)
                        {
                            Material m = s_matScratch[mi];
                            if (m == null) continue;
                            if (TurnedOff.Contains(m)) touched = true;
                            if (IsOnCached(m) || IsSlotOn(indent, r, mi, m)) anyOn = true;
                        }
                    }
                    if (touched && !anyOn) s_remove.Add(r);
                }
            }
            if (s_add.Count == 0 && s_remove.Count == 0) return false;

            for (int i = 0; i < s_remove.Count; i++) indent.targetRenderers.Remove(s_remove[i]);
            for (int i = 0; i < s_add.Count; i++) indent.targetRenderers.Add(s_add[i]);
            EditorUtility.SetDirty(indent);
            // Without an Undo record a prefab instance does not store the change as an override and loses it on reload.
            if (PrefabUtility.IsPartOfPrefabInstance(indent)) PrefabUtility.RecordPrefabInstancePropertyModifications(indent);
            if (indent.gameObject.scene.IsValid()) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(indent.gameObject.scene);
            return true;
        }
    }
}
