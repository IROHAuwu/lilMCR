#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace liltoon_MCR
{
    /// <summary>Registration descriptor for a live (non-NDMF) editor preview managed by <see cref="MacaronPreviewCoordinator"/>.</summary>
    public sealed class MacaronLivePreviewRegistration
    {
        public string Id;
        public string OwnerWindowTypeName;
        public Func<bool> IsActive;
        public Action Suspend;
        public Action Resume;
        public Func<Material, Material> UnwrapMaterial;
        public Func<GameObject, int> RestoreCloneForBuild;
        public Func<GameObject, bool> IsOwnedPreviewObject;
    }

    /// <summary>
    /// Central coordinator for lilMCR live editor previews:
    /// 1) Single canonical material/mesh tool whitelist and focus/lock suspension.
    /// 2) Chained preview-material unwrapping for converters, batch tools, and builders.
    /// 3) Idempotent build-clone restoration shared by VRCSDK preprocess guards and NDMF Manual Bake.
    /// 4) Deterministic layered MaterialPropertyBlock overlays so previews never clobber one another.
    /// 5) Refcounted per-avatar NDMF default-preview exclusions.
    /// </summary>
    [InitializeOnLoad]
    public static class MacaronPreviewCoordinator
    {
        // Single canonical whitelist of EditorWindow type names that read, mutate, or bake avatar materials/meshes.
        private static readonly HashSet<string> s_materialToolWindows = new HashSet<string>(StringComparer.Ordinal)
        {
            "MacaronConverter",
            "MacaronBatchEditor",
            "MacaronWorldShadow",
            "LilMCRPcssWindow",
            "LilMCRPcssBatch",
            "UvMaskWindow",
            "MacaronNeckWindow",
            "CCWindow",
            "MeshEditorWindow",
            "EdgeFadeWindow",
            "PhotoCraft",
            "MacaronIndentWindow",
        };

        private static readonly Dictionary<string, MacaronLivePreviewRegistration> s_registrations =
            new Dictionary<string, MacaronLivePreviewRegistration>(StringComparer.Ordinal);
        private static readonly List<MacaronLivePreviewRegistration> s_registrationList =
            new List<MacaronLivePreviewRegistration>();
        private static readonly HashSet<string> s_suspendedForTool = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<object> s_toolLocks = new HashSet<object>();
        private static bool s_suspendedBySave;

        // Layered MaterialPropertyBlock state (slot < 0 means whole-renderer MPB).
        private readonly struct MpbKey : IEquatable<MpbKey>
        {
            public readonly Renderer Renderer;
            public readonly int Slot;

            public MpbKey(Renderer renderer, int slot)
            {
                Renderer = renderer;
                Slot = slot;
            }

            public bool Equals(MpbKey other)
            {
                return ReferenceEquals(Renderer, other.Renderer) && Slot == other.Slot;
            }

            public override bool Equals(object obj)
            {
                return obj is MpbKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                int h = ReferenceEquals(Renderer, null) ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Renderer);
                return unchecked((h * 397) ^ Slot);
            }
        }

        private sealed class MpbLayer
        {
            public string Id;
            public int Priority;
            public Action<MaterialPropertyBlock> Apply;
        }

        private sealed class MpbTargetState
        {
            public Renderer Renderer;
            public int Slot;
            public MaterialPropertyBlock Baseline;
            public bool BaselineWasEmpty;
            public bool LastCompositedNonEmpty;
            public readonly List<MpbLayer> Layers = new List<MpbLayer>();
            public readonly List<(Renderer Proxy, int Slot)> SyncedProxies = new List<(Renderer Proxy, int Slot)>();
        }

        private static readonly Dictionary<MpbKey, MpbTargetState> s_mpbStates = new Dictionary<MpbKey, MpbTargetState>();
        private static readonly MaterialPropertyBlock s_mpbScratch = new MaterialPropertyBlock();
        private static readonly MaterialPropertyBlock s_mpbCheckScratch = new MaterialPropertyBlock();
        private static readonly List<MpbKey> s_mpbKeyScratch = new List<MpbKey>();
        private static readonly List<Renderer> s_mpbProxyScratch = new List<Renderer>(4);
        private static readonly List<MpbTargetState> s_mpbResyncScratch = new List<MpbTargetState>(8);
        private static bool s_mpbBeforeRenderHooked;

        // Refcounted NDMF default-preview exclusions keyed by resolved avatar root.
        private sealed class ExclusionGroup
        {
            public IDisposable Token;
            public readonly HashSet<object> Owners = new HashSet<object>();
        }

        private static readonly Dictionary<object, GameObject> s_ownerToExcludedAvatar = new Dictionary<object, GameObject>();
        private static readonly Dictionary<GameObject, ExclusionGroup> s_exclusionsByAvatar = new Dictionary<GameObject, ExclusionGroup>();
        private static bool s_ndmfExclusionBound;
        private static MethodInfo s_excludeAvatarMethod;
        private static MethodInfo s_isExcludedAvatarMethod;

        static MacaronPreviewCoordinator()
        {
            EditorApplication.update += WatchToolFocus;
            EditorSceneManager.sceneSaving += OnBeforeSave;
            EditorSceneManager.sceneSaved += OnAfterSave;
            PrefabStage.prefabSaving += OnBeforePrefabSave;
            PrefabStage.prefabSaved += OnAfterPrefabSave;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReloadOrQuit;
            EditorApplication.quitting += OnBeforeReloadOrQuit;
        }

        //------------------------------------------------------------------------------------------
        // Registration & tool-focus coordination

        public static void RegisterLivePreview(MacaronLivePreviewRegistration registration)
        {
            if(registration == null || string.IsNullOrEmpty(registration.Id)) return;
            UnregisterLivePreview(registration.Id);
            s_registrations[registration.Id] = registration;
            s_registrationList.Add(registration);
        }

        public static void RegisterLivePreview(
            string id,
            Func<bool> isActive,
            Action suspend,
            Action resume,
            Func<Material, Material> unwrapMaterial,
            Func<GameObject, int> restoreCloneForBuild,
            string ownerWindowTypeName = null)
        {
            RegisterLivePreview(new MacaronLivePreviewRegistration
            {
                Id = id,
                OwnerWindowTypeName = ownerWindowTypeName,
                IsActive = isActive,
                Suspend = suspend,
                Resume = resume,
                UnwrapMaterial = unwrapMaterial,
                RestoreCloneForBuild = restoreCloneForBuild,
            });
        }

        public static void UnregisterLivePreview(string id)
        {
            if(string.IsNullOrEmpty(id)) return;
            if(!s_registrations.TryGetValue(id, out MacaronLivePreviewRegistration existing)) return;
            s_registrations.Remove(id);
            s_registrationList.Remove(existing);
            s_suspendedForTool.Remove(id);
        }

        /// <summary>Explicitly suspends other live previews while <paramref name="owner"/> edits materials or meshes.</summary>
        public static void AcquireMaterialToolLock(object owner)
        {
            if(owner == null) return;
            if(s_toolLocks.Add(owner)) WatchToolFocus();
        }

        public static void ReleaseMaterialToolLock(object owner)
        {
            if(owner == null) return;
            if(s_toolLocks.Remove(owner)) WatchToolFocus();
        }

        /// <summary>Registers an additional tool window type name in the shared whitelist.</summary>
        public static void RegisterMaterialToolWindow(string typeName)
        {
            if(!string.IsNullOrEmpty(typeName)) s_materialToolWindows.Add(typeName);
        }

        /// <summary>Returns true when a registered material/mesh editing window has focus or an explicit tool lock is held.</summary>
        public static bool IsMaterialToolFocused(string selfWindowTypeName = null)
        {
            PruneDeadLocks();
            if(s_toolLocks.Count > 0) return true;
            EditorWindow focused = EditorWindow.focusedWindow;
            if(focused == null) return false;
            string name = focused.GetType().Name;
            if(!string.IsNullOrEmpty(selfWindowTypeName) && string.Equals(name, selfWindowTypeName, StringComparison.Ordinal))
                return false;
            return s_materialToolWindows.Contains(name);
        }

        private static bool AllLocksOwnedByWindowType(string windowTypeName)
        {
            if(s_toolLocks.Count == 0 || string.IsNullOrEmpty(windowTypeName)) return false;
            foreach(object owner in s_toolLocks)
            {
                if(owner == null || !string.Equals(owner.GetType().Name, windowTypeName, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private static void PruneDeadLocks()
        {
            if(s_toolLocks.Count == 0) return;
            List<object> dead = null;
            foreach(object owner in s_toolLocks)
            {
                if(owner == null || (owner is UnityEngine.Object uo && uo == null))
                {
                    if(dead == null) dead = new List<object>();
                    dead.Add(owner);
                }
            }
            if(dead == null) return;
            for(int i = 0; i < dead.Count; i++) s_toolLocks.Remove(dead[i]);
        }

        private static void WatchToolFocus()
        {
            if(s_mpbStates.Count > 0) PruneDeadMpbTargets();
            if(s_registrationList.Count == 0) return;

            PruneDeadLocks();
            bool hasAnyActive = false;
            for(int i = 0; i < s_registrationList.Count; i++)
            {
                if(SafeIsActive(s_registrationList[i])) { hasAnyActive = true; break; }
            }
            if(!hasAnyActive)
            {
                if(s_suspendedForTool.Count > 0) s_suspendedForTool.Clear();
                return;
            }

            bool hasExplicitLock = s_toolLocks.Count > 0;
            EditorWindow focused = EditorWindow.focusedWindow;
            string focusedName = focused != null ? focused.GetType().Name : null;
            bool focusedIsTool = focusedName != null && s_materialToolWindows.Contains(focusedName);

            List<MacaronLivePreviewRegistration> toSuspend = null;
            List<MacaronLivePreviewRegistration> toResume = null;

            for(int i = 0; i < s_registrationList.Count; i++)
            {
                MacaronLivePreviewRegistration reg = s_registrationList[i];
                bool isOwnWindowFocused = focusedName != null
                    && !string.IsNullOrEmpty(reg.OwnerWindowTypeName)
                    && string.Equals(focusedName, reg.OwnerWindowTypeName, StringComparison.Ordinal);
                bool ownsAllExplicitLocks = hasExplicitLock
                    && !string.IsNullOrEmpty(reg.OwnerWindowTypeName)
                    && AllLocksOwnedByWindowType(reg.OwnerWindowTypeName);
                bool shouldSuspend = (hasExplicitLock ? !ownsAllExplicitLocks : (focusedIsTool && !isOwnWindowFocused))
                    && SafeIsActive(reg);

                if(shouldSuspend)
                {
                    if(s_suspendedForTool.Add(reg.Id))
                    {
                        if(toSuspend == null) toSuspend = new List<MacaronLivePreviewRegistration>();
                        toSuspend.Add(reg);
                    }
                }
                else if(s_suspendedForTool.Remove(reg.Id) && !s_suspendedBySave)
                {
                    if(toResume == null) toResume = new List<MacaronLivePreviewRegistration>();
                    toResume.Add(reg);
                }
            }

            // Suspend all conflicting previews before resuming the newly focused tool's own preview.
            if(toSuspend != null)
            {
                for(int i = 0; i < toSuspend.Count; i++)
                    SafeInvoke(toSuspend[i].Id, "Suspend", toSuspend[i].Suspend);
            }
            if(toResume != null)
            {
                for(int i = 0; i < toResume.Count; i++)
                    SafeInvoke(toResume[i].Id, "Resume", toResume[i].Resume);
            }
        }

        public static void SuspendAll()
        {
            for(int i = 0; i < s_registrationList.Count; i++)
            {
                MacaronLivePreviewRegistration reg = s_registrationList[i];
                if(SafeIsActive(reg)) SafeInvoke(reg.Id, "Suspend", reg.Suspend);
            }
        }

        public static void ResumeAll()
        {
            for(int i = 0; i < s_registrationList.Count; i++)
            {
                MacaronLivePreviewRegistration reg = s_registrationList[i];
                if(s_suspendedForTool.Contains(reg.Id)) continue;
                SafeInvoke(reg.Id, "Resume", reg.Resume);
            }
        }

        private static void OnBeforeSave(Scene scene, string path)
        {
            s_suspendedBySave = true;
            SuspendAll();
        }

        private static void OnAfterSave(Scene scene)
        {
            s_suspendedBySave = false;
            ResumeAll();
        }

        private static void OnBeforePrefabSave(GameObject go)
        {
            s_suspendedBySave = true;
            SuspendAll();
        }

        private static void OnAfterPrefabSave(GameObject go)
        {
            s_suspendedBySave = false;
            ResumeAll();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if(state != PlayModeStateChange.ExitingEditMode) return;
            s_suspendedForTool.Clear();
            s_suspendedBySave = false;
            s_toolLocks.Clear();
            ClearAllPropertyBlockLayers();
            ReleaseAllNdmfAvatarExclusions();
        }

        private static void OnBeforeReloadOrQuit()
        {
            s_suspendedForTool.Clear();
            s_suspendedBySave = false;
            s_toolLocks.Clear();
            ClearAllPropertyBlockLayers();
            ReleaseAllNdmfAvatarExclusions();
        }

        private static bool SafeIsActive(MacaronLivePreviewRegistration reg)
        {
            if(reg == null || reg.IsActive == null) return false;
            try { return reg.IsActive(); }
            catch(Exception ex)
            {
                Debug.LogWarning("[lilMCR Preview Coordinator] " + reg.Id + " IsActive failed: " + ex.Message);
                return false;
            }
        }

        private static void SafeInvoke(string id, string op, Action action)
        {
            if(action == null) return;
            try { action(); }
            catch(Exception ex)
            {
                Debug.LogWarning("[lilMCR Preview Coordinator] " + id + " " + op + " failed: " + ex.Message);
            }
        }

        //------------------------------------------------------------------------------------------
        // Material unwrapping & build-clone restoration

        /// <summary>
        /// Unwraps any temporary live-preview material back to its original source asset material.
        /// Iterates safely to handle chained previews (e.g. Indent over Color Changer).
        /// </summary>
        public static Material UnwrapMaterial(Material material)
        {
            if(material == null || s_registrationList.Count == 0) return material;
            Material current = material;
            for(int pass = 0; pass < 8; pass++)
            {
                Material next = current;
                for(int i = 0; i < s_registrationList.Count; i++)
                {
                    MacaronLivePreviewRegistration reg = s_registrationList[i];
                    if(reg.UnwrapMaterial == null) continue;
                    try
                    {
                        Material candidate = reg.UnwrapMaterial(next);
                        if(candidate != null) next = candidate;
                    }
                    catch(Exception ex)
                    {
                        Debug.LogWarning("[lilMCR Preview Coordinator] " + reg.Id + " UnwrapMaterial failed: " + ex.Message);
                    }
                }
                if(next == current) break;
                current = next;
            }
            return current;
        }

        /// <summary>Returns a new array containing unwrapped source materials for <paramref name="renderer"/>.</summary>
        public static Material[] UnwrapRendererMaterials(Renderer renderer)
        {
            if(renderer == null) return Array.Empty<Material>();
            Material[] mats = renderer.sharedMaterials;
            if(mats == null || mats.Length == 0) return Array.Empty<Material>();
            Material[] result = new Material[mats.Length];
            for(int i = 0; i < mats.Length; i++) result[i] = UnwrapMaterial(mats[i]);
            return result;
        }

        /// <summary>Returns true when <paramref name="obj"/> is owned by a registered preview system or NDMF preview scene.</summary>
        public static bool IsOwnedPreviewObject(GameObject obj)
        {
            if(obj == null) return false;
            if(MacaronCore.IsNdmfPreviewObject(obj)) return true;
            for(int i = 0; i < s_registrationList.Count; i++)
            {
                MacaronLivePreviewRegistration reg = s_registrationList[i];
                if(reg.IsOwnedPreviewObject == null) continue;
                try { if(reg.IsOwnedPreviewObject(obj)) return true; }
                catch(Exception ex)
                {
                    Debug.LogWarning("[lilMCR Preview Coordinator] " + reg.Id + " IsOwnedPreviewObject failed: " + ex.Message);
                }
            }
            return false;
        }

        /// <summary>
        /// Idempotently restores every registered live preview's edits on a build clone (used by both
        /// VRCSDK preprocess callbacks at -13000 and NDMF Resolving for Manual Bake).
        /// </summary>
        public static int RestoreCloneForBuild(GameObject avatarRoot)
        {
            if(avatarRoot == null || s_registrationList.Count == 0) return 0;
            int total = 0;
            for(int i = 0; i < s_registrationList.Count; i++)
            {
                MacaronLivePreviewRegistration reg = s_registrationList[i];
                if(reg.RestoreCloneForBuild == null) continue;
                try { total += Mathf.Max(0, reg.RestoreCloneForBuild(avatarRoot)); }
                catch(Exception ex)
                {
                    Debug.LogWarning("[lilMCR Preview Coordinator] " + reg.Id + " RestoreCloneForBuild failed: " + ex.Message);
                }
            }
            return total;
        }

        //------------------------------------------------------------------------------------------
        // Layered MaterialPropertyBlock overlays (slot < 0 = whole-renderer, slot >= 0 = per-slot)

        /// <summary>
        /// Sets or updates a named overlay layer on (<paramref name="renderer"/>, <paramref name="slot"/>).
        /// Snapshots the untouched baseline once and recomposites all layers in ascending <paramref name="priority"/>.
        /// Whole-renderer layers (slot &lt; 0) are also folded into active per-slot layers on the same renderer
        /// because Unity's per-slot MPB overrides the whole-renderer MPB during draw binding.
        /// </summary>
        public static void SetPropertyBlockLayer(
            Renderer renderer,
            int slot,
            string layerId,
            Action<MaterialPropertyBlock> applyLayer,
            int priority = 0)
        {
            if(renderer == null || string.IsNullOrEmpty(layerId) || applyLayer == null) return;
            if(slot < -1) slot = -1;
            var key = new MpbKey(renderer, slot);
            if(!s_mpbStates.TryGetValue(key, out MpbTargetState state))
            {
                var baseline = new MaterialPropertyBlock();
                ReadBlock(renderer, slot, baseline);
                state = new MpbTargetState
                {
                    Renderer = renderer,
                    Slot = slot,
                    Baseline = baseline,
                    BaselineWasEmpty = baseline.isEmpty,
                };
                s_mpbStates[key] = state;
            }

            MpbLayer existing = FindLayer(state.Layers, layerId);
            if(existing != null)
            {
                existing.Priority = priority;
                existing.Apply = applyLayer;
            }
            else
            {
                state.Layers.Add(new MpbLayer { Id = layerId, Priority = priority, Apply = applyLayer });
            }
            SortLayers(state.Layers);
            Recomposite(state);

            if(slot < 0) RecompositeDependentSlots(renderer);
        }

        /// <summary>Removes a named overlay layer from (<paramref name="renderer"/>, <paramref name="slot"/>).</summary>
        public static void RemovePropertyBlockLayer(Renderer renderer, int slot, string layerId)
        {
            if(renderer == null || string.IsNullOrEmpty(layerId)) return;
            if(slot < -1) slot = -1;
            var key = new MpbKey(renderer, slot);
            if(!s_mpbStates.TryGetValue(key, out MpbTargetState state)) return;
            if(!RemoveLayer(state.Layers, layerId)) return;

            if(state.Layers.Count == 0)
            {
                RestoreBaseline(state);
                s_mpbStates.Remove(key);
                UpdateMpbBeforeRenderHook();
            }
            else
            {
                Recomposite(state);
            }

            if(slot < 0) RecompositeDependentSlots(renderer);
        }

        /// <summary>Removes a named overlay layer from all slots of <paramref name="renderer"/>.</summary>
        public static void RemovePropertyBlockLayer(Renderer renderer, string layerId)
        {
            if(renderer == null || string.IsNullOrEmpty(layerId) || s_mpbStates.Count == 0) return;
            s_mpbKeyScratch.Clear();
            foreach(var kv in s_mpbStates)
            {
                if(ReferenceEquals(kv.Key.Renderer, renderer)) s_mpbKeyScratch.Add(kv.Key);
            }
            bool wholeChanged = false;
            for(int i = 0; i < s_mpbKeyScratch.Count; i++)
            {
                MpbKey key = s_mpbKeyScratch[i];
                if(!s_mpbStates.TryGetValue(key, out MpbTargetState state)) continue;
                if(!RemoveLayer(state.Layers, layerId)) continue;
                if(state.Layers.Count == 0)
                {
                    RestoreBaseline(state);
                    s_mpbStates.Remove(key);
                }
                else
                {
                    Recomposite(state);
                }
                if(key.Slot < 0) wholeChanged = true;
            }
            s_mpbKeyScratch.Clear();
            UpdateMpbBeforeRenderHook();
            if(wholeChanged) RecompositeDependentSlots(renderer);
        }

        /// <summary>Removes a named overlay layer from every tracked renderer in the editor.</summary>
        public static void ClearPropertyBlockLayer(string layerId)
        {
            if(string.IsNullOrEmpty(layerId) || s_mpbStates.Count == 0) return;
            ClearPropertyBlockLayerInternal(null, layerId);
        }

        /// <summary>Removes a named overlay layer from renderers under <paramref name="avatarRoot"/>.</summary>
        public static void ClearPropertyBlockLayer(GameObject avatarRoot, string layerId)
        {
            if(avatarRoot == null || string.IsNullOrEmpty(layerId) || s_mpbStates.Count == 0) return;
            ClearPropertyBlockLayerInternal(avatarRoot.transform, layerId);
        }

        public static void ClearAllPropertyBlockLayers()
        {
            if(s_mpbStates.Count == 0) return;
            foreach(MpbTargetState state in s_mpbStates.Values)
            {
                RestoreBaseline(state);
            }
            s_mpbStates.Clear();
            s_mpbScratch.Clear();
            s_mpbCheckScratch.Clear();
            UpdateMpbBeforeRenderHook();
        }

        private static void ClearPropertyBlockLayerInternal(Transform rootFilter, string layerId)
        {
            s_mpbKeyScratch.Clear();
            foreach(MpbKey key in s_mpbStates.Keys) s_mpbKeyScratch.Add(key);

            HashSet<Renderer> changedWhole = null;
            for(int i = 0; i < s_mpbKeyScratch.Count; i++)
            {
                MpbKey key = s_mpbKeyScratch[i];
                if(!s_mpbStates.TryGetValue(key, out MpbTargetState state)) continue;
                if(state.Renderer == null)
                {
                    s_mpbStates.Remove(key);
                    continue;
                }
                if(rootFilter != null && !state.Renderer.transform.IsChildOf(rootFilter)) continue;
                if(!RemoveLayer(state.Layers, layerId)) continue;
                if(state.Layers.Count == 0)
                {
                    RestoreBaseline(state);
                    s_mpbStates.Remove(key);
                }
                else
                {
                    Recomposite(state);
                }
                if(key.Slot < 0)
                {
                    if(changedWhole == null) changedWhole = new HashSet<Renderer>();
                    changedWhole.Add(state.Renderer);
                }
            }
            s_mpbKeyScratch.Clear();
            UpdateMpbBeforeRenderHook();

            if(changedWhole != null)
            {
                foreach(Renderer r in changedWhole)
                {
                    if(r != null) RecompositeDependentSlots(r);
                }
            }
        }

        private static void PruneDeadMpbTargets()
        {
            s_mpbKeyScratch.Clear();
            foreach(var kv in s_mpbStates)
            {
                if(kv.Value.Renderer == null) s_mpbKeyScratch.Add(kv.Key);
            }
            for(int i = 0; i < s_mpbKeyScratch.Count; i++)
            {
                if(s_mpbStates.TryGetValue(s_mpbKeyScratch[i], out MpbTargetState deadState))
                    ClearSyncedProxies(deadState);
                s_mpbStates.Remove(s_mpbKeyScratch[i]);
            }
            s_mpbKeyScratch.Clear();
            UpdateMpbBeforeRenderHook();
        }

        private static void RecompositeDependentSlots(Renderer renderer)
        {
            if(renderer == null || s_mpbStates.Count == 0) return;
            s_mpbKeyScratch.Clear();
            foreach(var kv in s_mpbStates)
            {
                if(kv.Key.Slot >= 0 && ReferenceEquals(kv.Key.Renderer, renderer))
                    s_mpbKeyScratch.Add(kv.Key);
            }
            for(int i = 0; i < s_mpbKeyScratch.Count; i++)
            {
                if(s_mpbStates.TryGetValue(s_mpbKeyScratch[i], out MpbTargetState slotState))
                    Recomposite(slotState);
            }
            s_mpbKeyScratch.Clear();
        }

        private static void Recomposite(MpbTargetState state)
        {
            Renderer r = state.Renderer;
            if(r == null) return;
            ClearSyncedProxies(state);
            RestoreBaselineOnRenderer(state);
            s_mpbScratch.Clear();
            ReadBlock(r, state.Slot, s_mpbScratch);

            if(state.Slot >= 0)
            {
                if(s_mpbStates.TryGetValue(new MpbKey(r, -1), out MpbTargetState wholeState))
                    ApplyLayers(wholeState.Layers, s_mpbScratch);
            }
            ApplyLayers(state.Layers, s_mpbScratch);
            state.LastCompositedNonEmpty = !s_mpbScratch.isEmpty;
            WriteBlock(r, state.Slot, s_mpbScratch);
            SyncProxiesWithBlock(state, s_mpbScratch);
            s_mpbScratch.Clear();
            UpdateMpbBeforeRenderHook();
        }

        private static void SyncProxiesWithBlock(MpbTargetState state, MaterialPropertyBlock block)
        {
            Renderer orig = state.Renderer;
            if(orig == null) return;
            int proxyCount = MacaronCore.ResolvePreviewRenderers(orig, s_mpbProxyScratch);
            if(proxyCount <= 0)
            {
                s_mpbProxyScratch.Clear();
                return;
            }

            Material[] origMats = state.Slot >= 0 ? orig.sharedMaterials : null;
            Material origSlotMat = (origMats != null && state.Slot < origMats.Length)
                ? UnwrapMaterial(origMats[state.Slot])
                : null;

            for(int i = 0; i < proxyCount; i++)
            {
                Renderer proxy = s_mpbProxyScratch[i];
                if(proxy == null || ReferenceEquals(proxy, orig)) continue;
                int proxySlot = ResolveProxySlot(state.Slot, origSlotMat, proxy);
                if(state.Slot >= 0 && proxySlot < 0) continue;
                WriteBlock(proxy, proxySlot, block);
                state.SyncedProxies.Add((proxy, proxySlot));
            }
            s_mpbProxyScratch.Clear();
        }

        private static int ResolveProxySlot(int origSlot, Material origSlotMat, Renderer proxy)
        {
            if(origSlot < 0) return -1;
            Material[] proxyMats = proxy.sharedMaterials;
            if(proxyMats == null || proxyMats.Length == 0) return -1;

            if(origSlot < proxyMats.Length)
            {
                if(origSlotMat == null) return origSlot;
                Material pm = UnwrapMaterial(proxyMats[origSlot]);
                if(pm == origSlotMat || (pm != null && pm.name.StartsWith(origSlotMat.name, StringComparison.Ordinal)))
                    return origSlot;
            }

            if(origSlotMat != null)
            {
                for(int s = 0; s < proxyMats.Length; s++)
                {
                    Material pm = UnwrapMaterial(proxyMats[s]);
                    if(pm == origSlotMat || (pm != null && pm.name.StartsWith(origSlotMat.name, StringComparison.Ordinal)))
                        return s;
                }
            }

            return origSlot < proxyMats.Length ? origSlot : -1;
        }

        private static void ClearSyncedProxies(MpbTargetState state)
        {
            if(state == null || state.SyncedProxies.Count == 0) return;
            for(int i = 0; i < state.SyncedProxies.Count; i++)
            {
                var entry = state.SyncedProxies[i];
                if(entry.Proxy != null)
                    WriteBlock(entry.Proxy, entry.Slot, null);
            }
            state.SyncedProxies.Clear();
        }

        private static void UpdateMpbBeforeRenderHook()
        {
            bool wantHook = s_mpbStates.Count > 0 && !EditorApplication.isPlayingOrWillChangePlaymode;
            if(wantHook == s_mpbBeforeRenderHooked) return;
            s_mpbBeforeRenderHooked = wantHook;
            Application.onBeforeRender -= OnBeforeRenderSyncMpbProxies;
            if(wantHook) Application.onBeforeRender += OnBeforeRenderSyncMpbProxies;
        }

        private static void OnBeforeRenderSyncMpbProxies()
        {
            if(s_mpbStates.Count == 0 || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                UpdateMpbBeforeRenderHook();
                return;
            }

            s_mpbResyncScratch.Clear();
            foreach(MpbTargetState state in s_mpbStates.Values)
            {
                Renderer orig = state.Renderer;
                if(orig == null) continue;
                int count = MacaronCore.ResolvePreviewRenderers(orig, s_mpbProxyScratch);
                if(!AreSyncedProxiesCurrent(state, s_mpbProxyScratch, count))
                {
                    s_mpbResyncScratch.Add(state);
                }
                s_mpbProxyScratch.Clear();
            }

            if(s_mpbResyncScratch.Count > 0)
            {
                for(int i = 0; i < s_mpbResyncScratch.Count; i++)
                    Recomposite(s_mpbResyncScratch[i]);
                s_mpbResyncScratch.Clear();
            }
        }

        private static bool AreSyncedProxiesCurrent(MpbTargetState state, List<Renderer> resolved, int count)
        {
            int validCount = 0;
            for(int i = 0; i < count; i++)
            {
                if(resolved[i] != null && !ReferenceEquals(resolved[i], state.Renderer))
                    validCount++;
            }
            if(validCount != state.SyncedProxies.Count) return false;
            if(validCount == 0) return true;

            int idx = 0;
            for(int i = 0; i < count; i++)
            {
                Renderer p = resolved[i];
                if(p == null || ReferenceEquals(p, state.Renderer)) continue;
                var synced = state.SyncedProxies[idx++];
                if(!ReferenceEquals(synced.Proxy, p)) return false;
                if(state.LastCompositedNonEmpty)
                {
                    s_mpbCheckScratch.Clear();
                    ReadBlock(p, synced.Slot, s_mpbCheckScratch);
                    bool empty = s_mpbCheckScratch.isEmpty;
                    s_mpbCheckScratch.Clear();
                    if(empty) return false;
                }
            }
            return true;
        }

        private static void ApplyLayers(List<MpbLayer> layers, MaterialPropertyBlock block)
        {
            for(int i = 0; i < layers.Count; i++)
            {
                MpbLayer layer = layers[i];
                if(layer.Apply == null) continue;
                try { layer.Apply(block); }
                catch(Exception ex)
                {
                    Debug.LogWarning("[lilMCR Preview Coordinator] MPB layer '" + layer.Id + "' failed: " + ex.Message);
                }
            }
        }

        private static void RestoreBaselineOnRenderer(MpbTargetState state)
        {
            if(state.Renderer == null) return;
            WriteBlock(state.Renderer, state.Slot, state.BaselineWasEmpty ? null : state.Baseline);
        }

        private static void RestoreBaseline(MpbTargetState state)
        {
            ClearSyncedProxies(state);
            RestoreBaselineOnRenderer(state);
        }

        private static void ReadBlock(Renderer r, int slot, MaterialPropertyBlock target)
        {
            if(slot < 0) r.GetPropertyBlock(target);
            else r.GetPropertyBlock(target, slot);
        }

        private static void WriteBlock(Renderer r, int slot, MaterialPropertyBlock value)
        {
            if(slot < 0) r.SetPropertyBlock(value);
            else if(r.sharedMaterials == null || slot < r.sharedMaterials.Length) r.SetPropertyBlock(value, slot);
        }

        private static MpbLayer FindLayer(List<MpbLayer> layers, string id)
        {
            for(int i = 0; i < layers.Count; i++)
            {
                if(string.Equals(layers[i].Id, id, StringComparison.Ordinal)) return layers[i];
            }
            return null;
        }

        private static bool RemoveLayer(List<MpbLayer> layers, string id)
        {
            for(int i = 0; i < layers.Count; i++)
            {
                if(string.Equals(layers[i].Id, id, StringComparison.Ordinal))
                {
                    layers.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        private static void SortLayers(List<MpbLayer> layers)
        {
            layers.Sort((a, b) =>
            {
                int p = a.Priority.CompareTo(b.Priority);
                return p != 0 ? p : string.CompareOrdinal(a.Id, b.Id);
            });
        }

        //------------------------------------------------------------------------------------------
        // Refcounted per-avatar NDMF default-preview exclusion

        private static void EnsureNdmfExclusionBinding()
        {
            if(s_ndmfExclusionBound) return;
            s_ndmfExclusionBound = true;
            try
            {
                Type ndmfPreviewType = Type.GetType("nadena.dev.ndmf.preview.NDMFPreview, nadena.dev.ndmf");
                if(ndmfPreviewType == null)
                {
                    foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if(string.Equals(a.GetName().Name, "nadena.dev.ndmf", StringComparison.Ordinal))
                        {
                            ndmfPreviewType = a.GetType("nadena.dev.ndmf.preview.NDMFPreview");
                            break;
                        }
                    }
                }
                if(ndmfPreviewType == null) return;
                const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                s_excludeAvatarMethod = ndmfPreviewType.GetMethod("ExcludeAvatarFromDefaultPreview", flags);
                s_isExcludedAvatarMethod = ndmfPreviewType.GetMethod("IsExcludedFromDefaultPreview", flags);
            }
            catch
            {
                s_excludeAvatarMethod = null;
                s_isExcludedAvatarMethod = null;
            }
        }

        /// <summary>
        /// Excludes the resolved avatar root containing <paramref name="targetOrAvatar"/> from NDMF's default
        /// preview using reference counting so overlapping tools never dispose each other's exclusion.
        /// Never toggles NDMF's global EnablePreviewsUI switch.
        /// </summary>
        public static bool AcquireNdmfAvatarExclusion(object owner, GameObject targetOrAvatar, out string error)
        {
            error = null;
            if(owner == null || targetOrAvatar == null || EditorApplication.isPlayingOrWillChangePlaymode) return true;

            Transform rootTf = MacaronCore.FindAvatarRoot(targetOrAvatar.transform);
            GameObject avatarRoot = rootTf != null ? rootTf.gameObject : targetOrAvatar.transform.root.gameObject;
            if(avatarRoot == null) return true;

            if(s_ownerToExcludedAvatar.TryGetValue(owner, out GameObject prevAvatar))
            {
                if(prevAvatar == avatarRoot) return true;
                ReleaseNdmfAvatarExclusion(owner);
            }

            EnsureNdmfExclusionBinding();
            if(s_excludeAvatarMethod == null || s_isExcludedAvatarMethod == null) return true;

            if(!s_exclusionsByAvatar.TryGetValue(avatarRoot, out ExclusionGroup group))
            {
                try
                {
                    object[] args = { avatarRoot };
                    IDisposable token = null;
                    if(!(bool)s_isExcludedAvatarMethod.Invoke(null, args))
                    {
                        token = s_excludeAvatarMethod.Invoke(null, args) as IDisposable;
                    }
                    group = new ExclusionGroup { Token = token };
                    s_exclusionsByAvatar[avatarRoot] = group;
                }
                catch(Exception ex)
                {
                    error = ex.GetBaseException().Message;
                    return false;
                }
            }

            group.Owners.Add(owner);
            s_ownerToExcludedAvatar[owner] = avatarRoot;
            MacaronCore.InvalidatePreviewProxyCache();
            return true;
        }

        /// <summary>Releases any NDMF default-preview exclusion held by <paramref name="owner"/>.</summary>
        public static void ReleaseNdmfAvatarExclusion(object owner)
        {
            if(owner == null || !s_ownerToExcludedAvatar.TryGetValue(owner, out GameObject avatarRoot)) return;
            s_ownerToExcludedAvatar.Remove(owner);
            if(avatarRoot == null || !s_exclusionsByAvatar.TryGetValue(avatarRoot, out ExclusionGroup group)) return;
            group.Owners.Remove(owner);
            if(group.Owners.Count > 0) return;

            s_exclusionsByAvatar.Remove(avatarRoot);
            if(group.Token != null)
            {
                try { group.Token.Dispose(); }
                catch(Exception ex)
                {
                    Debug.LogWarning("[lilMCR Preview Coordinator] Failed to release NDMF avatar exclusion: " + ex.GetBaseException().Message);
                }
            }
            MacaronCore.InvalidatePreviewProxyCache();
        }

        private static void ReleaseAllNdmfAvatarExclusions()
        {
            s_ownerToExcludedAvatar.Clear();
            foreach(ExclusionGroup group in s_exclusionsByAvatar.Values)
            {
                if(group.Token == null) continue;
                try { group.Token.Dispose(); }
                catch(Exception ex)
                {
                    Debug.LogWarning("[lilMCR Preview Coordinator] Failed to release NDMF avatar exclusion: " + ex.GetBaseException().Message);
                }
            }
            s_exclusionsByAvatar.Clear();
        }
    }
}
#endif
