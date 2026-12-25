#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace liltoon_MCR
{
    public enum DepthSourceStatus
    {
        Unknown = 0,
        Ready = 1,
        Missing = 2,
        Disabled = 3,
    }

    /// <summary>
    /// Event-driven, zero-scene-scan prerequisite cache for Depth Source availability in Material Inspectors
    /// and Editor Windows. Never locks standalone Project materials, persistent Prefab assets, or ambiguous multi-avatar selections.
    /// </summary>
    [InitializeOnLoad]
    public static class MacaronPrereqCache
    {
        private const double TtlSeconds = 0.5;
        private const int MaxEntries = 64;

        private struct CachedEntry
        {
            public DepthSourceStatus Status;
            public GameObject FoundObject;
            public bool HasFoundObject;
            public double ExpiresAt;
        }

        private static readonly Dictionary<int, CachedEntry> Cache = new Dictionary<int, CachedEntry>();

        static MacaronPrereqCache()
        {
            EditorApplication.hierarchyChanged -= Invalidate;
            EditorApplication.hierarchyChanged += Invalidate;
            EditorApplication.projectChanged -= MarkDepthUseDirty;
            EditorApplication.projectChanged += MarkDepthUseDirty;
            UndoHook(true);
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.sceneClosed += OnSceneClosed;
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) { Invalidate(); }
        private static void OnSceneClosed(Scene scene) { Invalidate(); }

        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        static void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        static void UndoEvent(in UndoRedoInfo info) { Invalidate(); }
#else
        static void UndoHook(bool on) { Undo.undoRedoPerformed -= Invalidate; if (on) Undo.undoRedoPerformed += Invalidate; }
#endif

        public static void Invalidate()
        {
            Cache.Clear();
            MarkDepthUseDirty();
        }

        // What on an avatar still reads the depth texture. The answer takes a walk over all animation clips, so windows get
        // the last one and the walk runs after OnGUI. The material switches are read each time: they need no walk.
        private sealed class DepthUse
        {
            public bool Dirty = true, Queued;
            public bool Complete;       // false: Materials are only the worn ones, one of which used depth
            public bool Other = true;   // World Shadow, an animation or a menu needs the light
            public double NextWalk;
            public List<Material> Materials = new List<Material>();

            public bool Unused { get { return Complete && !Other && !HasAnyDepthFeatureEnabled(Materials); } }
        }

        private const double DepthWalkInterval = 2.0;
        private static readonly Dictionary<int, DepthUse> DepthUses = new Dictionary<int, DepthUse>();

        /// <summary>Asks for a new check of what uses the Depth Source (a clip or a menu may have been edited).</summary>
        public static void MarkDepthUseDirty()
        {
            foreach(DepthUse use in DepthUses.Values) use.Dirty = true;
        }

        /// <summary>True when avatar has a working lilMCR Depth Source that nothing of lilMCR uses. Made for OnGUI: returns the
        /// last known answer (false until the first check has run) and checks later when something changed.</summary>
        public static bool IsDepthLightUnused(GameObject avatar)
        {
            GameObject found;
            if(GetDepthStatus(avatar, out found) != DepthSourceStatus.Ready) return false;
            Transform own = MacaronContainer.FindDepthSource(avatar);
            if(own == null || found != own.gameObject) return false;

            int id = avatar.GetInstanceID();
            DepthUse use;
            if(!DepthUses.TryGetValue(id, out use))
            {
                if(DepthUses.Count >= MaxEntries) DepthUses.Clear();
                DepthUses[id] = use = new DepthUse();
            }
            bool outdated = use.Dirty && EditorApplication.timeSinceStartup >= use.NextWalk;
            if(!use.Queued && (outdated || (!use.Complete && !HasAnyDepthFeatureEnabled(use.Materials))))
            {
                use.Queued = true;
                EditorApplication.delayCall += () => RefreshDepthUse(avatar, use);
            }
            return use.Unused;
        }

        private static void RefreshDepthUse(GameObject avatar, DepthUse use)
        {
            use.Queued = false;
            if(avatar == null) return;
            bool before = use.Unused;
            use.Dirty = false;
            use.Complete = false;
            use.Materials.Clear();
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true)) use.Materials.AddRange(r.sharedMaterials);
            if(!HasAnyDepthFeatureEnabled(use.Materials))
            {
                use.Complete = true;
                use.Other = true;       // stays when the walk throws
                use.Materials = MacaronCore.CollectAvatarMaterials(avatar);
                use.Other = MacaronDepthSource.NeededWhateverMaterialsUse(avatar);
            }
            use.NextWalk = EditorApplication.timeSinceStartup + DepthWalkInterval;
            if(use.Unused != before) UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        /// <summary>True for lilMCR sections that sample _CameraDepthTexture and require a Depth Source light.</summary>
        public static bool IsDepthDependentSection(string sectionId)
        {
            return sectionId == "occ" || sectionId == "shadow" || sectionId == "rim";
        }

        /// <summary>True when depth-dependent controls should be greyed out (explicit Missing or Disabled on a resolved avatar).</summary>
        public static bool IsDepthLocked(DepthSourceStatus status)
        {
            return status == DepthSourceStatus.Missing || status == DepthSourceStatus.Disabled;
        }

        /// <summary>True when any target material currently has Occlusion, Contact Shadow, or Depth Rim enabled.</summary>
        public static bool HasAnyDepthFeatureEnabled(IEnumerable<Material> materials)
        {
            if(materials == null) return false;
            foreach(Material m in materials)
            {
                if(m != null && MacaronCore.IsMacaronMaterial(m) && MacaronCore.UsesDepthFeatures(m)) return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves the single unambiguous scene / Prefab-Stage avatar root for the currently inspected materials.
        /// Returns null (Unknown -> never lock) for Project-view standalone materials, persistent Prefab assets,
        /// locked Inspectors pointing at unrelated objects, or multi-avatar selections.
        /// </summary>
        public static GameObject ResolveSingleAvatar(UnityEngine.Object[] materialTargets)
        {
            if(materialTargets == null || materialTargets.Length == 0) return null;
            GameObject[] selected = Selection.gameObjects;
            if(selected == null || selected.Length == 0) return null;

            GameObject singleRoot = null;
            for(int i = 0; i < selected.Length; i++)
            {
                GameObject go = selected[i];
                if(go == null || EditorUtility.IsPersistent(go)) continue;

                Renderer[] renderers = go.GetComponents<Renderer>();
                if(renderers == null || renderers.Length == 0) continue;

                if(!RenderersUseAnyTarget(renderers, materialTargets)) continue;

                Transform root = MacaronCore.FindAvatarRoot(go.transform);
                if(root == null) return null;
                if(singleRoot == null) singleRoot = root.gameObject;
                else if(singleRoot != root.gameObject) return null;
            }
            return singleRoot;
        }

        private static bool RenderersUseAnyTarget(Renderer[] renderers, UnityEngine.Object[] materialTargets)
        {
            for(int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if(rend == null) continue;
                Material[] mats = rend.sharedMaterials;
                if(mats == null) continue;
                for(int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if(mat == null) continue;
                    for(int t = 0; t < materialTargets.Length; t++)
                    {
                        if(ReferenceEquals(mat, materialTargets[t]) ||
                            ReferenceEquals(MacaronIndentBridge.GetPreviewSource?.Invoke(mat), materialTargets[t])) return true;
                    }
                }
            }
            return false;
        }

        public static DepthSourceStatus GetDepthStatus(GameObject avatar)
        {
            GameObject unused;
            return GetDepthStatus(avatar, out unused);
        }

        /// <summary>
        /// Cached Depth Source status for an avatar (O(1) dictionary lookup during OnGUI).
        /// Ready if lilMCR depth source is active &amp; enabled Directional shadow light OR any active Directional shadow light exists under avatar.
        /// Disabled if a lilMCR depth source exists on avatar but is inactive, disabled, or has shadows disabled.
        /// Missing if no valid directional shadow light exists on avatar.
        /// </summary>
        public static DepthSourceStatus GetDepthStatus(GameObject avatar, out GameObject foundObject)
        {
            foundObject = null;
            if(avatar == null || EditorUtility.IsPersistent(avatar)) return DepthSourceStatus.Unknown;

            int id = avatar.GetInstanceID();
            double now = EditorApplication.timeSinceStartup;
            CachedEntry entry;
            if(Cache.TryGetValue(id, out entry) && now < entry.ExpiresAt && now >= entry.ExpiresAt - TtlSeconds - 1.0)
            {
                if(!entry.HasFoundObject || entry.FoundObject != null)
                {
                    foundObject = entry.FoundObject;
                    return entry.Status;
                }
            }

            DepthSourceStatus status = EvaluateDepthStatus(avatar, out foundObject);
            if(Cache.Count >= MaxEntries) Cache.Clear();
            Cache[id] = new CachedEntry
            {
                Status = status,
                FoundObject = foundObject,
                HasFoundObject = foundObject != null,
                ExpiresAt = now + TtlSeconds,
            };
            return status;
        }

        private static DepthSourceStatus EvaluateDepthStatus(GameObject avatar, out GameObject foundObject)
        {
            foundObject = null;
            Transform holder = MacaronContainer.FindDepthSource(avatar);
            if(holder != null && HasActiveDirectionalShadowLight(holder, avatar.transform))
            {
                foundObject = holder.gameObject;
                return DepthSourceStatus.Ready;
            }

            // Accept any user-placed active Directional shadow light under the avatar (zero false lock).
            foreach(Light l in avatar.GetComponentsInChildren<Light>(true))
            {
                if(IsActiveDirectionalShadowLight(l, avatar.transform))
                {
                    foundObject = l.gameObject;
                    return DepthSourceStatus.Ready;
                }
            }

            if(holder != null)
            {
                foundObject = holder.gameObject;
                return DepthSourceStatus.Disabled;
            }

            Transform ws = MacaronContainer.FindWorldShadow(avatar);
            Transform wsLegacy = ws != null ? ws.Find("Depth Source") : null;
            if(wsLegacy != null && wsLegacy.GetComponent<Light>() != null)
            {
                foundObject = wsLegacy.gameObject;
                return DepthSourceStatus.Disabled;
            }

            return DepthSourceStatus.Missing;
        }

        private static bool HasActiveDirectionalShadowLight(Transform holder, Transform avatar)
        {
            foreach(Light l in holder.GetComponentsInChildren<Light>(true))
            {
                if(IsActiveDirectionalShadowLight(l, avatar)) return true;
            }
            return false;
        }

        private static bool IsActiveDirectionalShadowLight(Light l, Transform avatar)
        {
            return l != null
                && MacaronCore.IsActiveInAvatar(l.transform, avatar)
                && l.enabled
                && l.type == LightType.Directional
                && l.shadows != LightShadows.None;
        }
    }
}
#endif
