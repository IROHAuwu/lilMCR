using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.EdgeFade
{
    /// <summary>
    /// Keeps Edge Fade applied material metadata (importer.userData) and any open EdgeFadeWindow
    /// selection synchronized when lilMCR Mesh Editor replaces a renderer's mesh.
    /// Runs inside Mesh Editor's active Undo group so a single Ctrl+Z reverts the mesh edit,
    /// applied .mat metadata (via EdgeFadeFileUndo), and open window selection atomically.
    /// </summary>
    [InitializeOnLoad]
    internal static class EdgeFadeMeshEditSync
    {
        struct SlotCandidate
        {
            public int Slot;
            public Material Material;
            public string Path;
            public EdgeFadeApply.AppliedInfo Info;
        }

        static EdgeFadeMeshEditSync()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            MacaronMeshEditEvents.MeshEdited += OnMeshEdited;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        }

        static void OnBeforeAssemblyReload()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
        }

        static void OnMeshEdited(MacaronMeshEditEvent evt)
        {
            if (evt == null || evt.SourceRenderer == null || !evt.SourceMeshChanged || evt.NewMesh == null)
                return;

            // Sync open EdgeFadeWindow instances first so any hidden Scene preview renderer
            // is destroyed before FindExternallyReferencedAssets scans the scene.
            SyncOpenWindows(evt);
            SyncAppliedMaterials(evt);
        }

        static void SyncOpenWindows(MacaronMeshEditEvent evt)
        {
            var windows = Resources.FindObjectsOfTypeAll<EdgeFadeWindow>();
            for (int i = 0; i < windows.Length; i++)
            {
                var win = windows[i];
                if (win == null || win.TargetRenderer != evt.SourceRenderer) continue;
                bool slotAffected = evt.Operation == MacaronMeshEditOperation.Restore || win.Slot == evt.EditedSlot;
                if (slotAffected) win.SyncSelectionAfterMeshEdit(evt);
                else win.RefreshAfterMeshEdit();
            }
        }

        static void SyncAppliedMaterials(MacaronMeshEditEvent evt)
        {
            var mats = evt.SourceRenderer.sharedMaterials;
            if (mats == null || mats.Length == 0 || evt.NewMesh.subMeshCount <= 0) return;

            int slotStart;
            int slotEnd;
            if (evt.Operation == MacaronMeshEditOperation.Restore)
            {
                slotStart = 0;
                slotEnd = Math.Min(mats.Length, evt.NewMesh.subMeshCount) - 1;
            }
            else
            {
                if (evt.EditedSlot < 0 || evt.EditedSlot >= mats.Length || evt.EditedSlot >= evt.NewMesh.subMeshCount)
                    return;
                slotStart = evt.EditedSlot;
                slotEnd = evt.EditedSlot;
            }

            var candidates = new List<SlotCandidate>();
            var candidatePaths = new HashSet<string>(StringComparer.Ordinal);
            for (int sm = slotStart; sm <= slotEnd; sm++)
            {
                Material mat = mats[sm];
                if (mat == null) continue;
                string matPath = AssetDatabase.GetAssetPath(mat);
                if (!EdgeFadeApply.IsOutput(matPath)) continue;
                EdgeFadeApply.AppliedInfo info = EdgeFadeApply.ReadInfo(mat);
                if (info == null) continue;
                candidates.Add(new SlotCandidate
                {
                    Slot = sm,
                    Material = mat,
                    Path = matPath,
                    Info = info,
                });
                candidatePaths.Add(matPath);
            }
            if (candidates.Count == 0) return;

            GameObject avatarGo = evt.AvatarRoot != null
                ? evt.AvatarRoot.gameObject
                : EdgeFadeApply.FindAvatarRoot(evt.SourceRenderer.gameObject);
            HashSet<string> externalPaths = MacaronCore.FindExternallyReferencedAssets(avatarGo, candidatePaths);
            var processedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < candidates.Count; i++)
            {
                SlotCandidate c = candidates[i];
                if (externalPaths.Contains(c.Path))
                {
                    Debug.LogWarning(
                        "[lilMCR Edge Fade] Skipped metadata sync for '" + c.Path + "' on '" +
                        evt.SourceRenderer.name + "' slot " + c.Slot +
                        " because the material is referenced outside this avatar.");
                    continue;
                }

                if (processedPaths.Contains(c.Path))
                {
                    Debug.LogWarning(
                        "[lilMCR Edge Fade] Skipped duplicate metadata sync for '" + c.Path + "' on '" +
                        evt.SourceRenderer.name + "' slot " + c.Slot +
                        " because the same material is assigned to multiple slots.");
                    continue;
                }

                if (evt.Operation == MacaronMeshEditOperation.Restore &&
                    (!evt.NewMesh.isReadable || (evt.PreviousMesh != null && !evt.PreviousMesh.isReadable)))
                {
                    Debug.LogWarning(
                        "[lilMCR Edge Fade] Skipped metadata sync for '" + c.Path + "' on '" +
                        evt.SourceRenderer.name + "' slot " + c.Slot +
                        " because Restore geometry matching requires readable meshes.");
                    continue;
                }

                int prevSubTriCount = GetPreviousSubMeshTriCount(evt, c.Slot);
                if (prevSubTriCount >= 0)
                {
                    if (c.Info.triangleCount != prevSubTriCount)
                    {
                        Debug.LogWarning(
                            "[lilMCR Edge Fade] Skipped metadata sync for '" + c.Path + "' on '" +
                            evt.SourceRenderer.name + "' slot " + c.Slot +
                            ": stored triangleCount (" + c.Info.triangleCount +
                            ") did not match previous submesh triangle count (" + prevSubTriCount + ").");
                        continue;
                    }
                }
                else
                {
                    int newSubTriCount = GetSubMeshTriCount(evt.NewMesh, c.Slot);
                    if (c.Info.triangleCount > 0 && newSubTriCount >= 0 && c.Info.triangleCount != newSubTriCount)
                    {
                        Debug.LogWarning(
                            "[lilMCR Edge Fade] Skipped metadata sync for '" + c.Path + "' on '" +
                            evt.SourceRenderer.name + "' slot " + c.Slot +
                            ": previous mesh lacked submesh " + c.Slot +
                            " and stored triangleCount (" + c.Info.triangleCount +
                            ") did not match new submesh triangle count (" + newSubTriCount + ").");
                        continue;
                    }
                }

                bool hadTriangles = c.Info.triangles != null && c.Info.triangles.Length > 0;
                int[] remappedTris = evt.RemapTrianglesForSubMesh(c.Slot, c.Info.triangles, out int newTriCount);
                int[] remappedEdge = remappedTris.Length > 0
                    ? IntersectSortedSubset(
                        evt.RemapTrianglesForSubMesh(c.Slot, c.Info.edgeTriangles, out _), remappedTris)
                    : Array.Empty<int>();

                c.Info.triangleCount = newTriCount;
                c.Info.triangles = remappedTris;
                c.Info.edgeTriangles = remappedEdge;

                if (hadTriangles && remappedTris.Length == 0)
                {
                    Debug.LogWarning(
                        "[lilMCR Edge Fade] All selected Edge Fade triangles on '" +
                        evt.SourceRenderer.name + "' slot " + c.Slot + " ('" + c.Path +
                        "') were removed by " + evt.Operation +
                        ". Saved selection was cleared; open Edge Fade and re-select if needed.");
                }

                processedPaths.Add(c.Path);
                EdgeFadeApply.UpdateAppliedInfoWithUndo(c.Material, c.Info);
            }
        }

        internal static int GetPreviousSubMeshTriCount(MacaronMeshEditEvent evt, int subMesh)
        {
            if (evt == null) return -1;
            if (evt.Operation != MacaronMeshEditOperation.Restore &&
                subMesh == evt.EditedSlot && evt.PreviousSlotTriCount >= 0)
            {
                return evt.PreviousSlotTriCount;
            }
            return GetSubMeshTriCount(evt.PreviousMesh, subMesh);
        }

        internal static int GetSubMeshTriCount(Mesh mesh, int subMesh)
        {
            if (mesh == null || subMesh < 0 || subMesh >= mesh.subMeshCount) return -1;
            if (mesh.GetTopology(subMesh) != MeshTopology.Triangles) return -1;
            return (int)(mesh.GetIndexCount(subMesh) / 3);
        }

        internal static int[] IntersectSortedSubset(int[] candidates, int[] allowed)
        {
            if (candidates == null || candidates.Length == 0 || allowed == null || allowed.Length == 0)
                return Array.Empty<int>();
            var allowedSet = new HashSet<int>(allowed);
            var kept = new List<int>(candidates.Length);
            for (int i = 0; i < candidates.Length; i++)
            {
                if (allowedSet.Contains(candidates[i])) kept.Add(candidates[i]);
            }
            return kept.Count > 0 ? kept.ToArray() : Array.Empty<int>();
        }
    }
}
