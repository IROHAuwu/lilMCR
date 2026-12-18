using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// Synchronizes lilMCR Skin Press (<see cref="MacaronIndent"/>) renderer and material slot settings
    /// whenever lilMCR Mesh Editor edits, detaches, mirrors, or restores an avatar mesh.
    /// Runs inside Mesh Editor's active Undo group so a single Ctrl+Z reverts mesh and Skin Press state atomically.
    /// </summary>
    [InitializeOnLoad]
    internal static class MacaronIndentMeshEditSync
    {
        private const string UndoLabel = "lilMCR Mesh Edit Sync Skin Press";

        static MacaronIndentMeshEditSync()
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
            if (evt == null || evt.SourceRenderer == null) return;

            Transform root = evt.AvatarRoot != null ? evt.AvatarRoot : evt.SourceRenderer.transform.root;
            if (root == null) return;

            MacaronIndent[] components = root.GetComponentsInChildren<MacaronIndent>(true);
            if (components != null && components.Length > 0)
            {
                Renderer createdRenderer = evt.CreatedRenderer != null && evt.CreatedRenderer != evt.SourceRenderer
                    ? evt.CreatedRenderer
                    : null;
                Material createdMat0 = createdRenderer != null ? ResolveCreatedMaterial0(createdRenderer) : null;

                for (int i = 0; i < components.Length; i++)
                {
                    MacaronIndent comp = components[i];
                    if (comp == null || EditorUtility.IsPersistent(comp)) continue;
                    SyncComponent(comp, evt, createdRenderer, createdMat0);
                }
            }

            RepaintWindows();
            if (MacaronIndentPreview.Enabled)
            {
                MacaronIndentPreview.RefreshActivePreview();
            }
        }

        private static void SyncComponent(
            MacaronIndent comp,
            MacaronMeshEditEvent evt,
            Renderer createdRenderer,
            Material createdMat0)
        {
            bool addTargetRenderer = false;
            MacaronIndent.MaterialSlotSetting inheritedSlot = null;
            List<(int index, int slot, string reason)> staleSlots = null;

            // 1. Compute created renderer inheritance before pruning source slots
            // (a full-slot detach with removal empties the source slot in the same event).
            if (createdRenderer != null)
            {
                if (!comp.autoDetectRenderers &&
                    comp.targetRenderers != null &&
                    comp.targetRenderers.Contains(evt.SourceRenderer) &&
                    !comp.targetRenderers.Contains(createdRenderer))
                {
                    addTargetRenderer = true;
                }

                if (evt.EditedSlot >= 0 && comp.materialSlots != null && comp.materialSlots.Count > 0)
                {
                    bool hasCreatedSlot0 = false;
                    MacaronIndent.MaterialSlotSetting matchedSourceEntry = null;

                    for (int i = 0; i < comp.materialSlots.Count; i++)
                    {
                        MacaronIndent.MaterialSlotSetting entry = comp.materialSlots[i];
                        if (entry == null) continue;

                        if (entry.renderer == createdRenderer && entry.slot == 0)
                        {
                            hasCreatedSlot0 = true;
                            break;
                        }

                        if (entry.renderer == evt.SourceRenderer && entry.slot == evt.EditedSlot)
                        {
                            if (matchedSourceEntry == null || (createdMat0 != null && entry.source == createdMat0))
                            {
                                matchedSourceEntry = entry;
                            }
                        }
                    }

                    if (!hasCreatedSlot0 && matchedSourceEntry != null)
                    {
                        Material slotSource = createdMat0 != null ? createdMat0 : matchedSourceEntry.source;
                        inheritedSlot = new MacaronIndent.MaterialSlotSetting
                        {
                            renderer = createdRenderer,
                            slot = 0,
                            source = slotSource,
                            enabled = matchedSourceEntry.enabled,
                        };
                    }
                }
            }

            // 2. Compute stale materialSlots on SourceRenderer when its mesh changed.
            if (evt.SourceMeshChanged && evt.NewMesh != null && comp.materialSlots != null && comp.materialSlots.Count > 0)
            {
                for (int i = 0; i < comp.materialSlots.Count; i++)
                {
                    MacaronIndent.MaterialSlotSetting entry = comp.materialSlots[i];
                    if (entry == null || entry.renderer != evt.SourceRenderer) continue;

                    if (TryGetStaleReason(evt.NewMesh, entry.slot, out string reason))
                    {
                        if (staleSlots == null) staleSlots = new List<(int, int, string)>();
                        staleSlots.Add((i, entry.slot, reason));
                    }
                }
            }

            if (!addTargetRenderer && inheritedSlot == null && (staleSlots == null || staleSlots.Count == 0))
            {
                return;
            }

            // Record Undo on comp inside Mesh Editor's active Undo group.
            Undo.RecordObject(comp, UndoLabel);

            if (addTargetRenderer)
            {
                comp.targetRenderers.Add(createdRenderer);
            }

            if (staleSlots != null)
            {
                for (int i = staleSlots.Count - 1; i >= 0; i--)
                {
                    comp.materialSlots.RemoveAt(staleSlots[i].index);
                }

                for (int i = 0; i < staleSlots.Count; i++)
                {
                    var stale = staleSlots[i];
                    Debug.LogWarning(
                        $"[lilMCR Skin Press] Removed stale material slot setting for '{evt.SourceRenderer.name}' slot {stale.slot} on '{comp.name}' after mesh {evt.Operation} ({stale.reason}).",
                        comp);
                }
            }

            if (inheritedSlot != null)
            {
                comp.materialSlots.Add(inheritedSlot);
            }

            if (PrefabUtility.IsPartOfPrefabInstance(comp))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
            }
            EditorUtility.SetDirty(comp);
        }

        private static Material ResolveCreatedMaterial0(Renderer createdRenderer)
        {
            if (createdRenderer == null) return null;
            Material[] mats = createdRenderer.sharedMaterials;
            if (mats == null || mats.Length == 0) return null;
            Material raw = mats[0];
            if (raw == null) return null;
            Material unwrapped = MacaronIndentPreview.SourceMaterial(createdRenderer, 0, raw);
            unwrapped = MacaronIndentPreview.ResolvePreviewSource(unwrapped);
            if (unwrapped != null && (unwrapped.hideFlags & HideFlags.DontSaveInEditor) != 0) return null;
            return unwrapped;
        }

        private static bool TryGetStaleReason(Mesh mesh, int slot, out string reason)
        {
            if (slot < 0 || slot >= mesh.subMeshCount)
            {
                reason = $"submesh index out of range (subMeshCount={mesh.subMeshCount})";
                return true;
            }

            MeshTopology topology = mesh.GetTopology(slot);
            if (topology != MeshTopology.Triangles)
            {
                reason = $"non-triangle topology {topology}";
                return true;
            }

            uint indexCount = mesh.GetIndexCount(slot);
            if (indexCount < 3u)
            {
                reason = $"empty submesh (indexCount={indexCount})";
                return true;
            }

            reason = null;
            return false;
        }

        private static void RepaintWindows()
        {
            MacaronIndentWindow[] windows = Resources.FindObjectsOfTypeAll<MacaronIndentWindow>();
            if (windows == null) return;
            for (int i = 0; i < windows.Length; i++)
            {
                if (windows[i] != null) windows[i].Repaint();
            }
        }
    }
}
