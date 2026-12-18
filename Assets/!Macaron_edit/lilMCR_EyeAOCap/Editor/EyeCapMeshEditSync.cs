using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.EyeAOCap
{
    /// <summary>
    /// Synchronizes MacaronEyeAOCap manual hole selections and invalidates open Eye AO Guard caches/views
    /// when lilMCR Mesh Editor modifies a target renderer's sharedMesh.
    /// </summary>
    [InitializeOnLoad]
    internal static class EyeCapMeshEditSync
    {
        static EyeCapMeshEditSync()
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
            if (evt == null || evt.SourceRenderer == null || !evt.SourceMeshChanged || evt.NewMesh == null)
                return;

            Transform searchRoot = evt.AvatarRoot != null ? evt.AvatarRoot : evt.SourceRenderer.transform.root;
            MacaronEyeAOCap[] comps = searchRoot != null
                ? searchRoot.GetComponentsInChildren<MacaronEyeAOCap>(true)
                : Array.Empty<MacaronEyeAOCap>();

            Dictionary<int, List<EyeCapBuilder.UvHole>> newHolesBySub = null;
            Dictionary<int, Dictionary<int, List<int>>> newVertToHolesBySub = null;
            Dictionary<int, List<EyeCapBuilder.UvHole>> prevHolesBySub = null;

            bool anyMatched = false;
            for (int i = 0; i < comps.Length; i++)
            {
                MacaronEyeAOCap comp = comps[i];
                if (comp == null || comp.sourceRenderer != evt.SourceRenderer) continue;
                anyMatched = true;

                if (comp.manualHoles != null && comp.manualHoles.Count > 0)
                {
                    if (newHolesBySub == null)
                    {
                        newHolesBySub = new Dictionary<int, List<EyeCapBuilder.UvHole>>();
                        newVertToHolesBySub = new Dictionary<int, Dictionary<int, List<int>>>();
                        prevHolesBySub = new Dictionary<int, List<EyeCapBuilder.UvHole>>();
                    }
                    SyncManualHoles(evt, comp, newHolesBySub, newVertToHolesBySub, prevHolesBySub);
                }
            }

            bool invalidatedViews = InvalidateOpenViews(evt.SourceRenderer);
            if (anyMatched || invalidatedViews)
            {
                SceneView.RepaintAll();
            }
        }

        private static void SyncManualHoles(
            MacaronMeshEditEvent evt,
            MacaronEyeAOCap comp,
            Dictionary<int, List<EyeCapBuilder.UvHole>> newHolesBySub,
            Dictionary<int, Dictionary<int, List<int>>> newVertToHolesBySub,
            Dictionary<int, List<EyeCapBuilder.UvHole>> prevHolesBySub)
        {
            Mesh newMesh = evt.NewMesh;
            Mesh prevMesh = evt.PreviousMesh;
            int oldCount = comp.manualHoles.Count;
            var remapped = new List<int>(oldCount);
            var matchedHoles = new HashSet<long>();

            bool prevCountMismatch = prevMesh != null
                && comp.manualVertexCount > 0
                && comp.manualVertexCount != prevMesh.vertexCount;
            bool directMatchOnRestore = prevCountMismatch
                && evt.Operation == MacaronMeshEditOperation.Restore
                && comp.manualVertexCount == newMesh.vertexCount;

            if (!prevCountMismatch || directMatchOnRestore)
            {
                var candidateOldVerts = new HashSet<int>();
                var totalHitsByHole = new Dictionary<int, HashSet<int>>();
                var primaryHitsByHole = new Dictionary<int, HashSet<int>>();

                for (int k = 0; k < oldCount; k++)
                {
                    int key = comp.manualHoles[k];
                    int sub = key >> 24;
                    int oldVert = key & 0xFFFFFF;

                    if (sub < 0 || sub >= newMesh.subMeshCount || newMesh.GetTopology(sub) != MeshTopology.Triangles)
                        continue;

                    List<EyeCapBuilder.UvHole> newHoles = GetCachedHoles(newMesh, sub, newHolesBySub);
                    if (newHoles.Count == 0) continue;

                    Dictionary<int, List<int>> newVertToHoles = GetNewVertLookup(sub, newHoles, newVertToHolesBySub);

                    int bestHoleIdx = -1;
                    if (directMatchOnRestore)
                    {
                        if (newVertToHoles.TryGetValue(oldVert, out List<int> directHoles) && directHoles.Count > 0)
                            bestHoleIdx = directHoles[0];
                    }
                    else
                    {
                        candidateOldVerts.Clear();
                        candidateOldVerts.Add(oldVert);

                        if (prevMesh != null && sub < prevMesh.subMeshCount && prevMesh.GetTopology(sub) == MeshTopology.Triangles)
                        {
                            List<EyeCapBuilder.UvHole> prevHoles = GetCachedHoles(prevMesh, sub, prevHolesBySub);
                            for (int ph = 0; ph < prevHoles.Count; ph++)
                            {
                                int[] prevVerts = prevHoles[ph].vertices;
                                if (prevVerts != null && Array.IndexOf(prevVerts, oldVert) >= 0)
                                {
                                    for (int vi = 0; vi < prevVerts.Length; vi++)
                                        candidateOldVerts.Add(prevVerts[vi]);
                                    break;
                                }
                            }
                        }

                        totalHitsByHole.Clear();
                        primaryHitsByHole.Clear();

                        foreach (int v in candidateOldVerts)
                        {
                            IReadOnlyList<int> mappedVerts = evt.RemapVertexCandidates(v);
                            if (mappedVerts == null || mappedVerts.Count == 0) continue;

                            for (int m = 0; m < mappedVerts.Count; m++)
                            {
                                int newVert = mappedVerts[m];
                                if (!newVertToHoles.TryGetValue(newVert, out List<int> holeIndices)) continue;

                                for (int hi = 0; hi < holeIndices.Count; hi++)
                                {
                                    int holeIdx = holeIndices[hi];
                                    if (!totalHitsByHole.TryGetValue(holeIdx, out HashSet<int> hitSet))
                                    {
                                        hitSet = new HashSet<int>();
                                        totalHitsByHole[holeIdx] = hitSet;
                                    }
                                    hitSet.Add(newVert);

                                    if (m == 0)
                                    {
                                        if (!primaryHitsByHole.TryGetValue(holeIdx, out HashSet<int> primarySet))
                                        {
                                            primarySet = new HashSet<int>();
                                            primaryHitsByHole[holeIdx] = primarySet;
                                        }
                                        primarySet.Add(newVert);
                                    }
                                }
                            }
                        }

                        int bestTotal = 0;
                        int bestPrimary = -1;
                        foreach (KeyValuePair<int, HashSet<int>> pair in totalHitsByHole)
                        {
                            int holeIdx = pair.Key;
                            int total = pair.Value.Count;
                            int primary = primaryHitsByHole.TryGetValue(holeIdx, out HashSet<int> pSet) ? pSet.Count : 0;
                            if (total > bestTotal
                                || (total == bestTotal && primary > bestPrimary)
                                || (total == bestTotal && primary == bestPrimary && (bestHoleIdx < 0 || holeIdx < bestHoleIdx)))
                            {
                                bestTotal = total;
                                bestPrimary = primary;
                                bestHoleIdx = holeIdx;
                            }
                        }
                    }

                    if (bestHoleIdx < 0) continue;

                    long holeId = ((long)sub << 32) | (uint)bestHoleIdx;
                    if (!matchedHoles.Add(holeId)) continue;

                    int[] matchedVerts = newHoles[bestHoleIdx].vertices;
                    if (matchedVerts == null || matchedVerts.Length == 0) continue;

                    remapped.Add(EyeCapBuilder.HoleKey(sub, matchedVerts[0]));
                }
            }

            int newVertexCount = remapped.Count > 0 ? newMesh.vertexCount : 0;
            bool changed = comp.manualVertexCount != newVertexCount || !ListsEqual(comp.manualHoles, remapped);
            if (changed)
            {
                Undo.RecordObject(comp, "lilMCR Mesh Edit Sync Eye AO Guard");
                comp.manualHoles = remapped;
                comp.manualVertexCount = newVertexCount;
                if (PrefabUtility.IsPartOfPrefabInstance(comp))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
                EditorUtility.SetDirty(comp);
            }

            int lostCount = oldCount - remapped.Count;
            if (lostCount > 0)
            {
                Debug.LogWarning(
                    "[lilMCR Eye AO Guard] " + lostCount + " of " + oldCount +
                    " manual eye hole(s) on '" + comp.sourceRenderer.name +
                    "' were invalidated by the mesh edit (" + evt.Operation +
                    "). Please re-pick eye openings in the UV selection window if needed.",
                    comp);
            }
        }

        private static List<EyeCapBuilder.UvHole> GetCachedHoles(
            Mesh mesh,
            int sub,
            Dictionary<int, List<EyeCapBuilder.UvHole>> cache)
        {
            if (!cache.TryGetValue(sub, out List<EyeCapBuilder.UvHole> holes))
            {
                holes = EyeCapBuilder.UvHoles(mesh, sub);
                cache[sub] = holes;
            }
            return holes;
        }

        private static Dictionary<int, List<int>> GetNewVertLookup(
            int sub,
            List<EyeCapBuilder.UvHole> holes,
            Dictionary<int, Dictionary<int, List<int>>> cache)
        {
            if (cache.TryGetValue(sub, out Dictionary<int, List<int>> lookup))
                return lookup;

            lookup = new Dictionary<int, List<int>>();
            for (int hi = 0; hi < holes.Count; hi++)
            {
                int[] verts = holes[hi].vertices;
                if (verts == null) continue;
                for (int vi = 0; vi < verts.Length; vi++)
                {
                    int v = verts[vi];
                    if (!lookup.TryGetValue(v, out List<int> list))
                    {
                        list = new List<int>(1);
                        lookup[v] = list;
                    }
                    if (!list.Contains(hi))
                        list.Add(hi);
                }
            }
            cache[sub] = lookup;
            return lookup;
        }

        private static bool ListsEqual(List<int> a, List<int> b)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        private static bool InvalidateOpenViews(Renderer sourceRenderer)
        {
            bool any = false;

            EyeCapUvWindow[] uvWindows = Resources.FindObjectsOfTypeAll<EyeCapUvWindow>();
            for (int i = 0; i < uvWindows.Length; i++)
            {
                EyeCapUvWindow win = uvWindows[i];
                if (win != null && win.InvalidateCacheFor(sourceRenderer))
                    any = true;
            }

            if (EyeCapInspector.InvalidateCacheFor(sourceRenderer))
                any = true;

            return any;
        }
    }
}
