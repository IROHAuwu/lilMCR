using System;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.FaceFix
{
    /// <summary>
    /// Synchronizes <see cref="MacaronFaceFix"/> permanent-bake state, analysis cache, and preview
    /// when lilMCR Mesh Editor or Neck Seam replaces the target face mesh.
    /// </summary>
    [InitializeOnLoad]
    internal static class FaceFixMeshEditSync
    {
        private const string UndoLabel = "lilMCR Mesh Edit Sync Face Fix";

        static FaceFixMeshEditSync()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            MacaronMeshEditEvents.MeshEdited += OnMeshEdited;
            AssemblyReloadEvents.beforeAssemblyReload -= Unsubscribe;
            AssemblyReloadEvents.beforeAssemblyReload += Unsubscribe;
        }

        private static void Unsubscribe()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            AssemblyReloadEvents.beforeAssemblyReload -= Unsubscribe;
        }

        private static void OnMeshEdited(MacaronMeshEditEvent evt)
        {
            if (evt == null || evt.SourceRenderer == null || !evt.SourceMeshChanged) return;

            Transform root = evt.AvatarRoot != null ? evt.AvatarRoot : evt.SourceRenderer.transform.root;
            if (root == null) return;

            MacaronFaceFix[] components = root.GetComponentsInChildren<MacaronFaceFix>(true);
            if (components == null || components.Length == 0) return;

            bool matchedAny = false;
            for (int i = 0; i < components.Length; i++)
            {
                MacaronFaceFix comp = components[i];
                if (comp == null || comp.faceRenderer != evt.SourceRenderer) continue;

                matchedAny = true;
                SyncPermanentBakeState(comp, evt);
            }

            if (!matchedAny) return;

            FaceFixAnalyzer.InvalidateCache();
            FaceFixPreviewState.RequestRefresh();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private static void SyncPermanentBakeState(MacaronFaceFix comp, MacaronMeshEditEvent evt)
        {
            if (comp.permanentBakedMesh == null || evt.PreviousMesh != comp.permanentBakedMesh)
                return;

            if (evt.Operation == MacaronMeshEditOperation.Restore)
            {
                // If Mesh Editor edited a permanent-baked mesh and Restore stepped back to the underlying
                // Face Fix baked asset (rather than the unbaked original), keep permanent bake active so
                // NDMF build will not double-apply Face Fix and saved weights remain available for full restore.
                if (evt.NewMesh != null
                    && evt.NewMesh != comp.originalMeshBackup
                    && IsOwnedPermanentBakeAsset(evt.NewMesh))
                {
                    Undo.RecordObject(comp, UndoLabel);
                    comp.permanentBakedMesh = evt.NewMesh;
                    RecordAndMarkDirty(comp);
                    Debug.LogWarning(
                        $"[lilMCR Face Fix] Mesh Editor restored '{comp.faceRenderer.name}' back to Face Fix permanent-baked mesh '{evt.NewMesh.name}'. " +
                        "Updated permanentBakedMesh to keep permanent bake active and prevent double-application on build. " +
                        "Use Face Fix 'Restore Original Mesh' to revert to the unbaked original mesh.",
                        comp);
                    return;
                }

                Undo.RecordObject(comp, UndoLabel);

                // Not only for originalMeshBackup: Mesh Editor may step back further, to the mesh of the prefab or FBX.
                bool restoredWeights = false;
                if (evt.NewMesh != null
                    && comp.originalBakedWeights != null
                    && comp.originalBakedWeights.Count > 0)
                {
                    SkinnedMeshRenderer smr = comp.faceRenderer;
                    Undo.RecordObject(smr, UndoLabel);
                    Mesh currentMesh = smr.sharedMesh;
                    int shapeCount = currentMesh != null
                        ? Mathf.Min(evt.NewMesh.blendShapeCount, currentMesh.blendShapeCount)
                        : 0;
                    for (int w = 0; w < comp.originalBakedWeights.Count; w++)
                    {
                        MacaronFaceFix.SavedWeight sw = comp.originalBakedWeights[w];
                        if (string.IsNullOrEmpty(sw.name)) continue;
                        int idx = evt.NewMesh.GetBlendShapeIndex(sw.name);
                        if (idx >= 0 && idx < shapeCount)
                        {
                            smr.SetBlendShapeWeight(idx, sw.weight);
                            restoredWeights = true;
                        }
                    }
                    RecordAndMarkDirty(smr);
                }

                comp.permanentBakedMesh = null;
                if (comp.originalBakedWeights != null) comp.originalBakedWeights.Clear();
                RecordAndMarkDirty(comp);

                string weightNote = restoredWeights
                    ? " Saved original BlendShape weights were restored."
                    : string.Empty;
                Debug.LogWarning(
                    $"[lilMCR Face Fix] Permanent bake state on '{comp.faceRenderer.name}' was cleared because the face mesh was restored via Mesh Editor.{weightNote}",
                    comp);
                return;
            }

            if (evt.NewMesh != null && evt.NewMesh != comp.permanentBakedMesh)
            {
                Undo.RecordObject(comp, UndoLabel);
                comp.permanentBakedMesh = evt.NewMesh;
                RecordAndMarkDirty(comp);
                Debug.LogWarning(
                    $"[lilMCR Face Fix] Permanently baked face mesh on '{comp.faceRenderer.name}' was changed by another lilMCR tool. " +
                    $"Updated permanentBakedMesh to '{evt.NewMesh.name}' to keep permanent bake active and prevent double-application on build. " +
                    "Re-bake from the original mesh if expression edits are needed.",
                    comp);
            }
        }

        private static bool IsOwnedPermanentBakeAsset(Mesh mesh)
        {
            if (mesh == null) return false;
            string path = AssetDatabase.GetAssetPath(mesh);
            if (string.IsNullOrEmpty(path)) return false;
            return path.StartsWith(FaceFixBuilder.PermanentBakeFolder + "/", StringComparison.Ordinal)
                && path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)
                && AssetDatabase.LoadMainAssetAtPath(path) == mesh;
        }

        private static void RecordAndMarkDirty(UnityEngine.Object target)
        {
            if (target == null) return;
            if (PrefabUtility.IsPartOfPrefabInstance(target))
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            EditorUtility.SetDirty(target);
        }
    }
}
