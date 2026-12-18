using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace Macaron.Hair
{
    /// <summary>
    /// Synchronizes <see cref="MacaronSheerHair"/> serialized triangle selections, shadow receiver slots,
    /// and hair target renderers when lilMCR Mesh Editor modifies a mesh on the same avatar.
    /// Executes inside Mesh Editor's active Undo group so a single Ctrl+Z reverts both mesh and Sheer Hair state.
    /// </summary>
    [InitializeOnLoad]
    internal static class HairMeshEditSync
    {
        private const string UndoLabel = "lilMCR Mesh Edit Sync Sheer Hair";
        private const string LogPrefix = "[lilMCR Sheer Hair] ";

        static HairMeshEditSync()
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

        internal static void OnMeshEdited(MacaronMeshEditEvent evt)
        {
            if (evt == null || evt.SourceRenderer == null) return;

            Transform root = evt.AvatarRoot != null ? evt.AvatarRoot : evt.SourceRenderer.transform.root;
            if (root == null) return;

            MacaronSheerHair[] comps = root.GetComponentsInChildren<MacaronSheerHair>(true);
            if (comps == null || comps.Length == 0) return;

            for (int i = 0; i < comps.Length; i++)
            {
                MacaronSheerHair comp = comps[i];
                if (comp == null) continue;
                SyncComponent(comp, evt);
            }

            // HairSourceWatch polls sharedMesh InstanceID automatically for NDMF preview;
            // repaint open UV selection UI and Scene views immediately.
            HairUvWindow.RepaintIfOpen();
            SceneView.RepaintAll();
        }

        private static void SyncComponent(MacaronSheerHair comp, MacaronMeshEditEvent evt)
        {
            bool selectionChanged = false;
            List<FaceSelection> newSelection = null;
            bool hadSelectionBefore = false;
            int remainingTriangles = 0;
            List<int> clearedSubMeshes = null;

            bool receiverSlotsChanged = false;
            int newReceiverSlots = comp.receiverSlots;

            // Case A: Face mesh edited on this component.
            if (comp.face == evt.SourceRenderer && evt.SourceMeshChanged)
            {
                if (comp.selection != null && comp.selection.Count > 0)
                {
                    hadSelectionBefore = comp.SelectedTriangleCount() > 0;
                    newSelection = new List<FaceSelection>(comp.selection.Count);
                    bool isRestore = evt.Operation == MacaronMeshEditOperation.Restore;

                    for (int i = 0; i < comp.selection.Count; i++)
                    {
                        FaceSelection sel = comp.selection[i];
                        if (sel == null)
                        {
                            selectionChanged = true;
                            continue;
                        }

                        bool hadTris = sel.triangles != null && sel.triangles.Length > 0;

                        if (isRestore || sel.subMesh == evt.EditedSlot)
                        {
                            int[] remapped = evt.RemapTrianglesForSubMesh(sel.subMesh, sel.triangles, out int newTriCount);
                            if (remapped.Length == 0)
                            {
                                selectionChanged = true;
                                if (hadTris)
                                {
                                    if (clearedSubMeshes == null) clearedSubMeshes = new List<int>(2);
                                    if (!clearedSubMeshes.Contains(sel.subMesh)) clearedSubMeshes.Add(sel.subMesh);
                                }
                                continue;
                            }

                            remainingTriangles += remapped.Length;
                            if (sel.triangleCount != newTriCount || !IntArraysEqual(sel.triangles, remapped))
                            {
                                selectionChanged = true;
                                newSelection.Add(new FaceSelection
                                {
                                    subMesh = sel.subMesh,
                                    triangleCount = newTriCount,
                                    triangles = remapped,
                                });
                            }
                            else
                            {
                                newSelection.Add(sel);
                            }
                        }
                        else
                        {
                            if (!IsValidTriangleSubMesh(evt.NewMesh, sel.subMesh))
                            {
                                selectionChanged = true;
                                if (hadTris)
                                {
                                    if (clearedSubMeshes == null) clearedSubMeshes = new List<int>(2);
                                    if (!clearedSubMeshes.Contains(sel.subMesh)) clearedSubMeshes.Add(sel.subMesh);
                                }
                                continue;
                            }

                            if (hadTris) remainingTriangles += sel.triangles.Length;
                            newSelection.Add(sel);
                        }
                    }
                }

                if (evt.NewMesh != null && comp.receiverSlots != 0)
                {
                    for (int sm = 0; sm < 32; sm++)
                    {
                        int bit = 1 << sm;
                        if ((newReceiverSlots & bit) == 0) continue;
                        if (!IsValidTriangleSubMesh(evt.NewMesh, sm))
                            newReceiverSlots &= ~bit;
                    }
                    receiverSlotsChanged = newReceiverSlots != comp.receiverSlots;
                }
            }

            // Case B: Hair targets referencing the edited renderer.
            bool hairChanged = false;
            List<HairTarget> newHair = null;
            int removedHairTargets = 0;

            if (comp.hair != null && comp.hair.Count > 0)
            {
                bool hasSourceEntry = false;
                bool sourceMatchesEditedSlot = false;
                bool createdAlreadyPresent = evt.CreatedRenderer == null;

                for (int i = 0; i < comp.hair.Count; i++)
                {
                    HairTarget target = comp.hair[i];
                    if (target == null) continue;
                    if (evt.CreatedRenderer != null && target.renderer == evt.CreatedRenderer)
                        createdAlreadyPresent = true;
                    if (target.renderer == evt.SourceRenderer)
                    {
                        hasSourceEntry = true;
                        if (target.Has(evt.EditedSlot))
                            sourceMatchesEditedSlot = true;
                    }
                }

                bool shouldAddCreated = sourceMatchesEditedSlot &&
                                        evt.CreatedRenderer != null &&
                                        evt.CreatedRenderer != comp.face &&
                                        !createdAlreadyPresent;
                bool shouldCheckPrune = hasSourceEntry && evt.SourceMeshChanged && evt.NewMesh != null;

                if (shouldAddCreated || shouldCheckPrune)
                {
                    newHair = new List<HairTarget>(comp.hair.Count + (shouldAddCreated ? 1 : 0));
                    for (int i = 0; i < comp.hair.Count; i++)
                    {
                        HairTarget target = comp.hair[i];
                        if (shouldCheckPrune &&
                            target != null &&
                            target.renderer == evt.SourceRenderer &&
                            !HasAnyValidTriangleSlot(evt.NewMesh, target.slots))
                        {
                            hairChanged = true;
                            removedHairTargets++;
                            continue;
                        }
                        newHair.Add(target);
                    }

                    if (shouldAddCreated)
                    {
                        newHair.Add(new HairTarget { renderer = evt.CreatedRenderer, slots = -1 });
                        hairChanged = true;
                    }
                }
            }

            if (!selectionChanged && !receiverSlotsChanged && !hairChanged)
                return;

            Undo.RecordObject(comp, UndoLabel);

            if (selectionChanged)
                comp.selection = newSelection;
            if (receiverSlotsChanged)
                comp.receiverSlots = newReceiverSlots;
            if (hairChanged)
                comp.hair = newHair;

            if (PrefabUtility.IsPartOfPrefabInstance(comp))
                PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
            EditorUtility.SetDirty(comp);

            if (selectionChanged)
            {
                if (hadSelectionBefore && remainingTriangles == 0)
                {
                    Debug.LogWarning(
                        LogPrefix + "'" + comp.name + "': all selected sheer-area triangles on '" +
                        evt.SourceRenderer.name + "' were removed or invalidated by " + evt.Operation +
                        "; sheer selection is now empty and must be re-selected.",
                        comp);
                }
                else if (clearedSubMeshes != null && clearedSubMeshes.Count > 0)
                {
                    Debug.LogWarning(
                        LogPrefix + "'" + comp.name + "': sheer-area selection on '" +
                        evt.SourceRenderer.name + "' submesh(es) [" + string.Join(", ", clearedSubMeshes) +
                        "] became empty or invalid after " + evt.Operation + " and was removed.",
                        comp);
                }
            }

            if (receiverSlotsChanged && newReceiverSlots == 0 && comp.castShadow)
            {
                Debug.LogWarning(
                    LogPrefix + "'" + comp.name + "': all fake-shadow receiver slots on '" +
                    evt.SourceRenderer.name + "' became empty or invalid after " + evt.Operation +
                    " while Cast Shadow is enabled; please re-select receiver face materials.",
                    comp);
            }

            if (removedHairTargets > 0)
            {
                Debug.LogWarning(
                    LogPrefix + "'" + comp.name + "': removed hair target '" + evt.SourceRenderer.name +
                    "' after " + evt.Operation +
                    " because none of its enabled material slots contain valid triangles.",
                    comp);
            }
        }

        private static bool IsValidTriangleSubMesh(Mesh mesh, int subMesh)
        {
            return mesh != null &&
                   subMesh >= 0 &&
                   subMesh < mesh.subMeshCount &&
                   mesh.GetTopology(subMesh) == MeshTopology.Triangles &&
                   mesh.GetIndexCount(subMesh) >= 3;
        }

        private static bool HasAnyValidTriangleSlot(Mesh mesh, int slotMask)
        {
            if (mesh == null || slotMask == 0) return false;
            int smLimit = Mathf.Min(32, mesh.subMeshCount);
            for (int sm = 0; sm < smLimit; sm++)
            {
                if ((slotMask & (1 << sm)) != 0 &&
                    mesh.GetTopology(sm) == MeshTopology.Triangles &&
                    mesh.GetIndexCount(sm) >= 3)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IntArraysEqual(int[] a, int[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }
    }
}
