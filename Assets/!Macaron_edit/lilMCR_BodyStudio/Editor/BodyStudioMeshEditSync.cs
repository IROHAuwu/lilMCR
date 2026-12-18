using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Synchronizes lilMCR Body Studio serialized cloth renderer/submesh references, cached bone/metric bounds,
    /// open BodyStudioWindow drafts, and NDMF live preview state whenever Mesh Editor modifies an avatar mesh.
    /// Participates directly in Mesh Editor's active Undo group without starting or collapsing Undo groups.
    /// </summary>
    [InitializeOnLoad]
    internal static class BodyStudioMeshEditSync
    {
        internal const string UndoLabel = "lilMCR Mesh Edit Sync Body Studio";

        internal struct ClothSyncPlan
        {
            public bool AddExcluded;
            public bool AddBodyReference;
            public List<RigidSubMeshLock> LocksToAdd;
            public List<int> StaleLockIndices;

            public bool HasChanges =>
                AddExcluded
                || AddBodyReference
                || (LocksToAdd != null && LocksToAdd.Count > 0)
                || (StaleLockIndices != null && StaleLockIndices.Count > 0);
        }

        static BodyStudioMeshEditSync()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            MacaronMeshEditEvents.MeshEdited += OnMeshEdited;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        }

        private static void OnBeforeAssemblyReload()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
        }

        private static void OnMeshEdited(MacaronMeshEditEvent evt)
        {
            if (evt == null) return;

            GameObject avatarGo = evt.AvatarRoot != null
                ? evt.AvatarRoot.gameObject
                : (evt.SourceRenderer != null
                    ? evt.SourceRenderer.transform.root.gameObject
                    : (evt.CreatedRenderer != null ? evt.CreatedRenderer.transform.root.gameObject : null));
            if (avatarGo == null) return;

            // Always invalidate cached foot/head bounds, bone maps, and anthropometric metrics for this avatar.
            BodyStudioBoneResolver.InvalidateCache(avatarGo);

            MacaronBodyStudio[] studios = avatarGo.GetComponentsInChildren<MacaronBodyStudio>(true);
            HashSet<MacaronBodyStudio> modifiedStudios = null;
            bool loggedWarningInScene = false;

            for (int i = 0; i < studios.Length; i++)
            {
                MacaronBodyStudio studio = studios[i];
                if (studio == null || studio.cloth == null) continue;

                ClothSyncPlan plan = ComputeClothSyncPlan(studio.cloth, evt);
                if (!plan.HasChanges) continue;

                Undo.RecordObject(studio, UndoLabel);
                if (ApplyClothSyncPlan(studio.cloth, evt, in plan, studio, logWarnings: true))
                {
                    loggedWarningInScene = true;
                }
                if (PrefabUtility.IsPartOfPrefabInstance(studio))
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(studio);
                }
                EditorUtility.SetDirty(studio);

                if (modifiedStudios == null) modifiedStudios = new HashSet<MacaronBodyStudio>();
                modifiedStudios.Add(studio);
            }

            bool previewNotified = false;
            BodyStudioWindow[] windows = Resources.FindObjectsOfTypeAll<BodyStudioWindow>();
            for (int i = 0; i < windows.Length; i++)
            {
                BodyStudioWindow win = windows[i];
                if (win == null || !win.IsTargetingAvatar(avatarGo)) continue;
                if (win.HandleMeshEdited(evt, modifiedStudios, loggedWarningInScene))
                {
                    previewNotified = true;
                }
            }

            if (!previewNotified && BodyStudioPreviewState.LivePreviewEnabled)
            {
                bool avatarHasPreview = studios.Length > 0 || BodyStudioPreviewState.DraftAvatarRoot == avatarGo;
                if (avatarHasPreview)
                {
                    BodyStudioPreviewState.RequestRefresh();
                }
            }
        }

        internal static ClothSyncPlan ComputeClothSyncPlan(BodyClothSettings cloth, MacaronMeshEditEvent evt)
        {
            var plan = new ClothSyncPlan();
            if (cloth == null || evt == null) return plan;

            Renderer src = evt.SourceRenderer;
            Renderer created = evt.CreatedRenderer;

            // 1. Created renderer inheritance (computed before stale pruning so detached slots transfer cleanly).
            if (created != null && src != null && created != src)
            {
                if (cloth.excludedRenderers != null
                    && cloth.excludedRenderers.Contains(src)
                    && !cloth.excludedRenderers.Contains(created))
                {
                    plan.AddExcluded = true;
                }

                if (cloth.bodyReferenceRenderers != null
                    && cloth.bodyReferenceRenderers.Contains(src)
                    && !cloth.bodyReferenceRenderers.Contains(created))
                {
                    plan.AddBodyReference = true;
                }

                if (cloth.rigidSubMeshLocks != null && cloth.rigidSubMeshLocks.Count > 0)
                {
                    bool createdSlot0Valid = evt.CreatedMesh == null || IsSubMeshValid(evt.CreatedMesh, 0);
                    for (int i = 0; i < cloth.rigidSubMeshLocks.Count; i++)
                    {
                        RigidSubMeshLock entry = cloth.rigidSubMeshLocks[i];
                        if (entry == null || entry.renderer != src) continue;

                        bool matchesSlot = entry.subMeshIndex < 0
                            || (evt.EditedSlot >= 0 && entry.subMeshIndex == evt.EditedSlot);
                        if (!matchesSlot) continue;

                        int targetSubMesh = entry.subMeshIndex < 0 ? -1 : 0;
                        if (targetSubMesh == 0 && !createdSlot0Valid) continue;

                        if (HasRigidLock(cloth.rigidSubMeshLocks, plan.LocksToAdd, created, targetSubMesh, entry.material))
                            continue;

                        if (plan.LocksToAdd == null) plan.LocksToAdd = new List<RigidSubMeshLock>(2);
                        plan.LocksToAdd.Add(new RigidSubMeshLock
                        {
                            renderer = created,
                            subMeshIndex = targetSubMesh,
                            material = entry.material,
                            isRigid = entry.isRigid,
                        });
                    }
                }
            }

            // 2. Stale RigidSubMeshLock pruning when SourceRenderer's mesh changed.
            if (evt.SourceMeshChanged && evt.NewMesh != null && src != null && cloth.rigidSubMeshLocks != null)
            {
                for (int i = 0; i < cloth.rigidSubMeshLocks.Count; i++)
                {
                    RigidSubMeshLock entry = cloth.rigidSubMeshLocks[i];
                    if (entry == null || entry.renderer != src || entry.subMeshIndex < 0) continue;

                    if (!IsSubMeshValid(evt.NewMesh, entry.subMeshIndex))
                    {
                        if (plan.StaleLockIndices == null) plan.StaleLockIndices = new List<int>(2);
                        plan.StaleLockIndices.Add(i);
                    }
                }
            }

            return plan;
        }

        /// <summary>
        /// Applies a precomputed <see cref="ClothSyncPlan"/> to <paramref name="cloth"/>.
        /// Returns true if any stale lock warning was logged.
        /// </summary>
        internal static bool ApplyClothSyncPlan(
            BodyClothSettings cloth,
            MacaronMeshEditEvent evt,
            in ClothSyncPlan plan,
            UnityEngine.Object logContext,
            bool logWarnings)
        {
            if (cloth == null || evt == null) return false;
            bool loggedWarning = false;

            if (plan.AddExcluded && evt.CreatedRenderer != null)
            {
                if (cloth.excludedRenderers == null) cloth.excludedRenderers = new List<Renderer>();
                if (!cloth.excludedRenderers.Contains(evt.CreatedRenderer))
                    cloth.excludedRenderers.Add(evt.CreatedRenderer);
            }

            if (plan.AddBodyReference && evt.CreatedRenderer != null)
            {
                if (cloth.bodyReferenceRenderers == null) cloth.bodyReferenceRenderers = new List<Renderer>();
                if (!cloth.bodyReferenceRenderers.Contains(evt.CreatedRenderer))
                    cloth.bodyReferenceRenderers.Add(evt.CreatedRenderer);
            }

            if (plan.StaleLockIndices != null && plan.StaleLockIndices.Count > 0 && cloth.rigidSubMeshLocks != null)
            {
                // Remove in descending index order so earlier indices remain valid.
                for (int i = plan.StaleLockIndices.Count - 1; i >= 0; i--)
                {
                    int idx = plan.StaleLockIndices[i];
                    if (idx < 0 || idx >= cloth.rigidSubMeshLocks.Count) continue;

                    RigidSubMeshLock removed = cloth.rigidSubMeshLocks[idx];
                    cloth.rigidSubMeshLocks.RemoveAt(idx);

                    if (logWarnings)
                    {
                        string rendName = evt.SourceRenderer != null ? evt.SourceRenderer.name : "<null>";
                        string meshName = evt.NewMesh != null ? evt.NewMesh.name : "<null>";
                        int subCount = evt.NewMesh != null ? evt.NewMesh.subMeshCount : 0;
                        int removedSub = removed != null ? removed.subMeshIndex : -1;
                        Debug.LogWarning(
                            "[lilMCR Body Studio] Removed stale RigidSubMeshLock on '" + rendName
                            + "' subMesh " + removedSub + " after mesh edit (" + evt.Operation
                            + "): new mesh '" + meshName + "' (subMeshCount=" + subCount
                            + ") has no valid triangle geometry at that subMesh.",
                            logContext);
                        loggedWarning = true;
                    }
                }
            }

            if (plan.LocksToAdd != null && plan.LocksToAdd.Count > 0)
            {
                if (cloth.rigidSubMeshLocks == null) cloth.rigidSubMeshLocks = new List<RigidSubMeshLock>();
                for (int i = 0; i < plan.LocksToAdd.Count; i++)
                {
                    RigidSubMeshLock add = plan.LocksToAdd[i];
                    if (add == null) continue;
                    if (!HasRigidLock(cloth.rigidSubMeshLocks, null, add.renderer, add.subMeshIndex, add.material))
                    {
                        cloth.rigidSubMeshLocks.Add(add);
                    }
                }
            }

            return loggedWarning;
        }

        private static bool IsSubMeshValid(Mesh mesh, int subMeshIndex)
        {
            if (mesh == null || subMeshIndex < 0 || subMeshIndex >= mesh.subMeshCount)
                return false;
            if (mesh.GetTopology(subMeshIndex) != MeshTopology.Triangles)
                return false;
            return mesh.GetIndexCount(subMeshIndex) >= 3;
        }

        private static bool HasRigidLock(
            List<RigidSubMeshLock> existing,
            List<RigidSubMeshLock> pending,
            Renderer renderer,
            int subMeshIndex,
            Material material)
        {
            if (existing != null)
            {
                for (int i = 0; i < existing.Count; i++)
                {
                    RigidSubMeshLock entry = existing[i];
                    if (entry != null
                        && entry.renderer == renderer
                        && entry.subMeshIndex == subMeshIndex
                        && entry.material == material)
                    {
                        return true;
                    }
                }
            }

            if (pending != null)
            {
                for (int i = 0; i < pending.Count; i++)
                {
                    RigidSubMeshLock entry = pending[i];
                    if (entry != null
                        && entry.renderer == renderer
                        && entry.subMeshIndex == subMeshIndex
                        && entry.material == material)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
