using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace liltoon_MCR.ColorChanger
{
    /// <summary>
    /// Synchronizes serialized <see cref="MacaronColorChanger"/> part-group island references and refreshes
    /// open Color Changer windows whenever lilMCR Mesh Editor edits a mesh. Material categories set by hand follow when a
    /// tool replaces a material.
    /// </summary>
    [InitializeOnLoad]
    internal static class CCMeshEditSync
    {
        static CCMeshEditSync()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            MacaronMeshEditEvents.MeshEdited += OnMeshEdited;
            MacaronMaterialEvents.MaterialsReplaced -= OnMaterialsReplaced;
            MacaronMaterialEvents.MaterialsReplaced += OnMaterialsReplaced;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        }

        private static void OnBeforeAssemblyReload()
        {
            MacaronMeshEditEvents.MeshEdited -= OnMeshEdited;
            MacaronMaterialEvents.MaterialsReplaced -= OnMaterialsReplaced;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
        }

        private static void OnMaterialsReplaced(Transform root, IReadOnlyCollection<KeyValuePair<Material, Material>> replaced)
        {
            foreach (MacaronColorChanger comp in root.GetComponentsInChildren<MacaronColorChanger>(true))
                if (!EditorUtility.IsPersistent(comp)) KeepCategories(comp, comp.Scope, replaced);

            foreach (CCWindow window in Resources.FindObjectsOfTypeAll<CCWindow>())
            {
                GameObject target = window.Target;
                if (target == null || !target.transform.IsChildOf(root) && !root.IsChildOf(target.transform)) continue;
                if (window.IsDraftWindow && window.WorkingComponent != null) KeepCategories(window.WorkingComponent, target, replaced);
            }
        }

        // The rule of the old material stays: other slots, Undo and Restore still need it.
        private static void KeepCategories(MacaronColorChanger comp, GameObject scope, IReadOnlyCollection<KeyValuePair<Material, Material>> replaced)
        {
            if (scope == null || comp.materialRules == null || comp.materialRules.Length == 0) return;
            HashSet<Material> worn = null;
            var rules = new List<CCMaterialRule>(comp.materialRules);
            foreach (KeyValuePair<Material, Material> pair in replaced)
            {
                if (pair.Key == null || pair.Value == null) continue;
                var known = new CCSession.RuleSet(rules);
                if (!known.TryGet(pair.Key, out CCCategory category)) continue;
                if (known.TryGet(pair.Value, out CCCategory next) && next == category) continue;
                string key = CCMaterials.Key(pair.Value);
                if (rules.Exists(r => r != null && r.key == key)) continue;
                if (worn == null)
                {
                    worn = new HashSet<Material>();
                    foreach (Renderer r in scope.GetComponentsInChildren<Renderer>(true))
                        foreach (Material m in r.sharedMaterials) worn.Add(MacaronCore.UnwrapPreviewMaterial(m));
                }
                if (!worn.Contains(pair.Value)) continue;
                // Without a name: the rule is for this file only.
                rules.Add(new CCMaterialRule { key = key, category = category });
            }
            if (rules.Count == comp.materialRules.Length) return;
            Undo.RecordObject(comp, "lilMCR Material Sync Color Changer");
            comp.materialRules = rules.ToArray();
            if (PrefabUtility.IsPartOfPrefabInstance(comp)) PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
            EditorUtility.SetDirty(comp);
        }

        private static void OnMeshEdited(MacaronMeshEditEvent evt)
        {
            if (evt == null) return;

            // Always flush cached geometry/baked positions so no stale mesh data survives.
            CCMesh.FlushCache();

            if (evt.SourceRenderer == null) return;

            var islandCache = new EventIslandCache(evt);

            List<MacaronColorChanger> components = CollectCandidateComponents(evt);
            for (int i = 0; i < components.Count; i++)
            {
                MacaronColorChanger comp = components[i];
                SyncComponent(comp, comp.Scope, evt, islandCache, isDraft: false);
            }

            RefreshOpenWindows(evt, islandCache);
        }

        private static List<MacaronColorChanger> CollectCandidateComponents(MacaronMeshEditEvent evt)
        {
            var result = new List<MacaronColorChanger>();
            var seen = new HashSet<MacaronColorChanger>();
            Transform sourceTransform = evt.SourceRenderer.transform;

            Scene scene = evt.SourceRenderer.gameObject.scene;
            if (scene.IsValid() && scene.isLoaded)
            {
                GameObject[] roots = scene.GetRootGameObjects();
                for (int r = 0; r < roots.Length; r++)
                {
                    AddMatchingFromHierarchy(roots[r].transform, sourceTransform, seen, result);
                }
            }

            Transform fallbackRoot = evt.AvatarRoot != null ? evt.AvatarRoot : sourceTransform.root;
            if (fallbackRoot != null)
            {
                AddMatchingFromHierarchy(fallbackRoot, sourceTransform, seen, result);
            }

            return result;
        }

        private static void AddMatchingFromHierarchy(
            Transform root,
            Transform sourceTransform,
            HashSet<MacaronColorChanger> seen,
            List<MacaronColorChanger> result)
        {
            MacaronColorChanger[] found = root.GetComponentsInChildren<MacaronColorChanger>(true);
            for (int i = 0; i < found.Length; i++)
            {
                MacaronColorChanger comp = found[i];
                if (comp == null || EditorUtility.IsPersistent(comp)) continue;
                GameObject scope = comp.Scope;
                if (scope == null || !sourceTransform.IsChildOf(scope.transform)) continue;
                if (seen.Add(comp)) result.Add(comp);
            }
        }

        private static void RefreshOpenWindows(MacaronMeshEditEvent evt, EventIslandCache islandCache)
        {
            CCWindow[] windows = Resources.FindObjectsOfTypeAll<CCWindow>();
            if (windows == null || windows.Length == 0) return;

            Transform sourceTransform = evt.SourceRenderer.transform;
            Transform createdTransform = evt.CreatedRenderer != null ? evt.CreatedRenderer.transform : null;

            for (int i = 0; i < windows.Length; i++)
            {
                CCWindow window = windows[i];
                if (window == null) continue;

                GameObject target = window.Target;
                if (target == null) continue;

                bool sourceInTarget = sourceTransform.IsChildOf(target.transform);
                bool createdInTarget = createdTransform != null && createdTransform.IsChildOf(target.transform);
                if (!sourceInTarget && !createdInTarget) continue;

                if (window.IsDraftWindow && window.WorkingComponent != null && sourceInTarget)
                {
                    SyncComponent(window.WorkingComponent, target, evt, islandCache, isDraft: true);
                }

                window.RefreshAfterMeshEdit();
            }
        }

        private static void SyncComponent(
            MacaronColorChanger comp,
            GameObject scope,
            MacaronMeshEditEvent evt,
            EventIslandCache islandCache,
            bool isDraft)
        {
            if (comp == null || scope == null) return;

            string sourcePath = CCMesh.PathFrom(scope.transform, evt.SourceRenderer.transform);
            string createdPath = null;
            if (evt.CreatedRenderer != null &&
                evt.CreatedMesh != null &&
                evt.OldToCreatedTriangles != null &&
                IsRendererOwnedByScope(scope, evt.CreatedRenderer))
            {
                createdPath = CCMesh.PathFrom(scope.transform, evt.CreatedRenderer.transform);
            }

            bool hasPartGroups = evt.PreviousMesh != null && comp.partGroups != null && comp.partGroups.Count > 0;
            bool addKeptPart = createdPath != null &&
                               comp.outfit != null &&
                               comp.outfit.keptParts != null &&
                               comp.outfit.keptParts.Contains(sourcePath) &&
                               !comp.outfit.keptParts.Contains(createdPath);

            if (!hasPartGroups && !addKeptPart) return;

            List<GroupUpdate> groupUpdates = null;
            int droppedRefs = 0;

            if (hasPartGroups)
            {
                for (int gi = 0; gi < comp.partGroups.Count; gi++)
                {
                    CCPartGroup g = comp.partGroups[gi];
                    if (g == null || g.parts == null || g.parts.Count == 0) continue;
                    if (!ContainsPath(g.parts, sourcePath)) continue;

                    List<CCPartRef> updated = RemapGroupParts(g.parts, sourcePath, createdPath, evt, islandCache, ref droppedRefs);
                    if (!PartRefListsEqual(g.parts, updated))
                    {
                        if (groupUpdates == null) groupUpdates = new List<GroupUpdate>();
                        groupUpdates.Add(new GroupUpdate { Group = g, UpdatedParts = updated });
                    }
                }
            }

            bool anyPartGroupChanged = groupUpdates != null && groupUpdates.Count > 0;
            if (!anyPartGroupChanged && !addKeptPart) return;

            // Record inside Mesh Editor's active Undo group (do not start or collapse Undo groups here).
            Undo.RecordObject(comp, "lilMCR Mesh Edit Sync Color Changer");

            if (anyPartGroupChanged)
            {
                for (int i = 0; i < groupUpdates.Count; i++)
                {
                    groupUpdates[i].Group.parts = groupUpdates[i].UpdatedParts;
                }
            }

            if (addKeptPart)
            {
                comp.outfit.keptParts.Add(createdPath);
            }

            if (!isDraft && PrefabUtility.IsPartOfPrefabInstance(comp))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
            }

            EditorUtility.SetDirty(comp);

            if (droppedRefs > 0)
            {
                Debug.LogWarning(
                    "[lilMCR Color Changer] Mesh edit (" + evt.Operation + ") on '" + evt.SourceRenderer.name +
                    "' removed " + droppedRefs + " part reference(s) from '" + comp.name +
                    "' because their triangles were deleted, moved outside scope, or no longer exist on the mesh.");
            }
        }

        private static List<CCPartRef> RemapGroupParts(
            List<CCPartRef> oldParts,
            string sourcePath,
            string createdPath,
            MacaronMeshEditEvent evt,
            EventIslandCache islandCache,
            ref int droppedRefs)
        {
            var updated = new List<CCPartRef>(oldParts.Count);
            var seen = new HashSet<PartRefKey>();

            for (int i = 0; i < oldParts.Count; i++)
            {
                CCPartRef pr = oldParts[i];
                if (pr == null) continue;

                string prPath = pr.path ?? "";
                if (!string.Equals(prPath, sourcePath, StringComparison.Ordinal))
                {
                    if (seen.Add(new PartRefKey(prPath, pr.submesh, pr.part)))
                        updated.Add(pr);
                    continue;
                }

                // Non-edited submeshes keep exact triangle indices on non-Restore operations.
                if (evt.Operation != MacaronMeshEditOperation.Restore && pr.submesh != evt.EditedSlot)
                {
                    if (seen.Add(new PartRefKey(prPath, pr.submesh, pr.part)))
                        updated.Add(pr);
                    continue;
                }

                IslandMap prevIslands = islandCache.GetPrevious(pr.submesh);
                IReadOnlyList<int> oldIslandTris = prevIslands != null ? prevIslands.GetTrianglesForIsland(pr.part) : null;

                if (!evt.SourceMeshChanged)
                {
                    if (seen.Add(new PartRefKey(prPath, pr.submesh, pr.part)))
                        updated.Add(pr);

                    if (createdPath != null && pr.submesh == evt.EditedSlot && oldIslandTris != null && oldIslandTris.Count > 0)
                    {
                        EmitCreatedIslands(oldIslandTris, createdPath, evt, islandCache, seen, updated);
                    }
                    continue;
                }

                // SourceMeshChanged == true: drop refs that were already invalid on PreviousMesh.
                if (oldIslandTris == null || oldIslandTris.Count == 0)
                {
                    droppedRefs++;
                    continue;
                }

                bool anyEmittedForRef = false;

                int[] newTris = evt.RemapTrianglesForSubMesh(pr.submesh, oldIslandTris, out _);
                if (newTris.Length > 0)
                {
                    IslandMap newIslands = islandCache.GetNew(pr.submesh);
                    if (newIslands != null)
                    {
                        for (int k = 0; k < newTris.Length; k++)
                        {
                            int newId = newIslands.GetIslandIdForTriangle(newTris[k]);
                            if (newId < 0) continue;
                            anyEmittedForRef = true;
                            if (seen.Add(new PartRefKey(sourcePath, pr.submesh, newId)))
                                updated.Add(new CCPartRef { path = sourcePath, submesh = pr.submesh, part = newId });
                        }
                    }
                }

                if (createdPath != null && pr.submesh == evt.EditedSlot)
                {
                    if (EmitCreatedIslands(oldIslandTris, createdPath, evt, islandCache, seen, updated))
                        anyEmittedForRef = true;
                }

                if (!anyEmittedForRef)
                    droppedRefs++;
            }

            return updated;
        }

        private static bool EmitCreatedIslands(
            IReadOnlyList<int> oldIslandTris,
            string createdPath,
            MacaronMeshEditEvent evt,
            EventIslandCache islandCache,
            HashSet<PartRefKey> seen,
            List<CCPartRef> updated)
        {
            int[] createdTris = evt.RemapCreatedTriangles(oldIslandTris);
            if (createdTris.Length == 0) return false;

            IslandMap createdIslands = islandCache.GetCreated();
            if (createdIslands == null) return false;

            bool emitted = false;
            for (int k = 0; k < createdTris.Length; k++)
            {
                int createdId = createdIslands.GetIslandIdForTriangle(createdTris[k]);
                if (createdId < 0) continue;
                emitted = true;
                if (seen.Add(new PartRefKey(createdPath, 0, createdId)))
                    updated.Add(new CCPartRef { path = createdPath, submesh = 0, part = createdId });
            }
            return emitted;
        }

        private static bool IsRendererOwnedByScope(GameObject scope, Renderer renderer)
        {
            if (scope == null || renderer == null) return false;
            if (!(renderer is SkinnedMeshRenderer) && !(renderer is MeshRenderer)) return false;
            if (!renderer.transform.IsChildOf(scope.transform)) return false;
            if (CCMesh.IsEditorOnly(renderer, scope.transform)) return false;

            // Mirror CCMesh.CollectSlots scope isolation when nested MacaronColorChanger components exist.
            MacaronColorChanger[] nested = scope.GetComponentsInChildren<MacaronColorChanger>(true);
            HashSet<Transform> otherScopes = null;
            for (int i = 0; i < nested.Length; i++)
            {
                MacaronColorChanger c = nested[i];
                if (c == null) continue;
                GameObject s = c.Scope;
                if (s != null && s != scope)
                {
                    if (otherScopes == null) otherScopes = new HashSet<Transform>();
                    otherScopes.Add(s.transform);
                }
            }

            if (otherScopes != null)
            {
                for (Transform t = renderer.transform; t != null && t != scope.transform; t = t.parent)
                {
                    if (otherScopes.Contains(t)) return false;
                }
            }

            return true;
        }

        private static bool ContainsPath(List<CCPartRef> parts, string path)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                CCPartRef pr = parts[i];
                if (pr != null && string.Equals(pr.path ?? "", path, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool PartRefListsEqual(List<CCPartRef> a, List<CCPartRef> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                CCPartRef pa = a[i];
                CCPartRef pb = b[i];
                if (pa == null || pb == null)
                {
                    if (pa != pb) return false;
                    continue;
                }
                if (!string.Equals(pa.path ?? "", pb.path ?? "", StringComparison.Ordinal) ||
                    pa.submesh != pb.submesh ||
                    pa.part != pb.part)
                {
                    return false;
                }
            }
            return true;
        }

        private struct GroupUpdate
        {
            public CCPartGroup Group;
            public List<CCPartRef> UpdatedParts;
        }

        private readonly struct PartRefKey : IEquatable<PartRefKey>
        {
            private readonly string _path;
            private readonly int _submesh;
            private readonly int _part;

            public PartRefKey(string path, int submesh, int part)
            {
                _path = path ?? "";
                _submesh = submesh;
                _part = part;
            }

            public bool Equals(PartRefKey other)
            {
                return _submesh == other._submesh &&
                       _part == other._part &&
                       string.Equals(_path, other._path, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is PartRefKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = StringComparer.Ordinal.GetHashCode(_path);
                    h = (h * 397) ^ _submesh;
                    h = (h * 397) ^ _part;
                    return h;
                }
            }
        }

        internal readonly struct VertexIslandKey : IEquatable<VertexIslandKey>
        {
            private readonly int _ux, _uy, _px, _py, _pz;

            public VertexIslandKey(Vector2 uv, Vector3 pos)
            {
                _ux = Mathf.RoundToInt(uv.x * 65536f);
                _uy = Mathf.RoundToInt(uv.y * 65536f);
                _px = Mathf.RoundToInt(pos.x * 20000f);
                _py = Mathf.RoundToInt(pos.y * 20000f);
                _pz = Mathf.RoundToInt(pos.z * 20000f);
            }

            public bool Equals(VertexIslandKey other)
            {
                return _ux == other._ux &&
                       _uy == other._uy &&
                       _px == other._px &&
                       _py == other._py &&
                       _pz == other._pz;
            }

            public override bool Equals(object obj) => obj is VertexIslandKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = _ux;
                    h = (h * 397) ^ _uy;
                    h = (h * 397) ^ _px;
                    h = (h * 397) ^ _py;
                    h = (h * 397) ^ _pz;
                    return h;
                }
            }
        }

        private sealed class IslandMap
        {
            private readonly int[] _triToIslandId;
            private Dictionary<int, List<int>> _islandToTris;

            public IslandMap(int[] triToIslandId)
            {
                _triToIslandId = triToIslandId;
            }

            public int GetIslandIdForTriangle(int tri)
            {
                return (uint)tri < (uint)_triToIslandId.Length ? _triToIslandId[tri] : -1;
            }

            public IReadOnlyList<int> GetTrianglesForIsland(int islandId)
            {
                if (islandId < 0 || islandId >= _triToIslandId.Length) return null;
                if (_islandToTris == null)
                {
                    _islandToTris = new Dictionary<int, List<int>>();
                    for (int t = 0; t < _triToIslandId.Length; t++)
                    {
                        int id = _triToIslandId[t];
                        if (!_islandToTris.TryGetValue(id, out List<int> list))
                        {
                            list = new List<int>();
                            _islandToTris[id] = list;
                        }
                        list.Add(t);
                    }
                }
                return _islandToTris.TryGetValue(islandId, out List<int> tris) ? tris : null;
            }
        }

        /// <summary>
        /// Lazily caches baked vertex positions, UV0, and per-submesh island maps across all components
        /// processed during a single <see cref="MacaronMeshEditEvent"/> dispatch.
        /// </summary>
        private sealed class EventIslandCache
        {
            private sealed class MeshGeo
            {
                public Vector3[] Positions;
                public Vector2[] Uvs;
                public bool Loaded;
                public readonly Dictionary<int, IslandMap> Submeshes = new Dictionary<int, IslandMap>();
            }

            private readonly MacaronMeshEditEvent _evt;
            private MeshGeo _prevGeo;
            private MeshGeo _newGeo;
            private MeshGeo _createdGeo;

            public EventIslandCache(MacaronMeshEditEvent evt)
            {
                _evt = evt;
            }

            public IslandMap GetPrevious(int subMesh)
            {
                if (_evt.PreviousMesh == null) return null;
                if (!_evt.SourceMeshChanged && _evt.NewMesh == _evt.PreviousMesh)
                    return GetNew(subMesh);
                if (_prevGeo == null) _prevGeo = new MeshGeo();
                return GetOrBuild(_prevGeo, _evt.SourceRenderer, _evt.PreviousMesh, subMesh);
            }

            public IslandMap GetNew(int subMesh)
            {
                Mesh mesh = _evt.NewMesh != null ? _evt.NewMesh : _evt.PreviousMesh;
                if (mesh == null) return null;
                if (_newGeo == null) _newGeo = new MeshGeo();
                return GetOrBuild(_newGeo, _evt.SourceRenderer, mesh, subMesh);
            }

            public IslandMap GetCreated()
            {
                if (_evt.CreatedMesh == null) return null;
                if (_createdGeo == null) _createdGeo = new MeshGeo();
                return GetOrBuild(_createdGeo, _evt.CreatedRenderer, _evt.CreatedMesh, 0);
            }

            private static IslandMap GetOrBuild(MeshGeo geo, Renderer renderer, Mesh mesh, int subMesh)
            {
                if (geo.Submeshes.TryGetValue(subMesh, out IslandMap cached))
                    return cached;

                if (!geo.Loaded)
                {
                    geo.Loaded = true;
                    LoadMeshGeo(renderer, mesh, out geo.Positions, out geo.Uvs);
                }

                IslandMap built = BuildIslandMap(mesh, subMesh, geo.Positions, geo.Uvs);
                geo.Submeshes[subMesh] = built;
                return built;
            }

            private static void LoadMeshGeo(Renderer renderer, Mesh mesh, out Vector3[] positions, out Vector2[] uvs)
            {
                positions = null;
                uvs = null;
                if (mesh == null || mesh.vertexCount <= 0) return;

                var uvList = new List<Vector2>(mesh.vertexCount);
                mesh.GetUVs(0, uvList);
                if (uvList.Count != mesh.vertexCount) return;

                Vector3[] pos = ComputeWorldPositions(renderer, mesh);
                if (pos == null || pos.Length != mesh.vertexCount) return;

                positions = pos;
                uvs = uvList.ToArray();
            }

            // Matches CCMesh.Baked(renderer) exactly so island IDs are guaranteed identical to CCMesh.PartOf.
            private static Vector3[] ComputeWorldPositions(Renderer renderer, Mesh mesh)
            {
                if (renderer == null) return mesh.vertices;

                var smr = renderer as SkinnedMeshRenderer;
                if (CCMesh.SharedMesh(renderer) == mesh)
                {
                    if (smr != null)
                    {
                        var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                        Vector3[] pos;
                        try
                        {
                            smr.BakeMesh(baked);
                            pos = baked.vertices;
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(baked);
                        }
                        if (pos == null || pos.Length != mesh.vertexCount) return null;
                        Matrix4x4 m = Matrix4x4.TRS(renderer.transform.position, renderer.transform.rotation, Vector3.one);
                        for (int i = 0; i < pos.Length; i++) pos[i] = m.MultiplyPoint3x4(pos[i]);
                        return pos;
                    }
                    else
                    {
                        Vector3[] pos = mesh.vertices;
                        if (pos == null || pos.Length != mesh.vertexCount) return null;
                        Matrix4x4 m = renderer.transform.localToWorldMatrix;
                        for (int i = 0; i < pos.Length; i++) pos[i] = m.MultiplyPoint3x4(pos[i]);
                        return pos;
                    }
                }

                // PreviousMesh is no longer assigned to SourceRenderer: compute world positions without mutating renderer.
                Vector3[] localVerts = mesh.vertices;
                if (localVerts == null || localVerts.Length != mesh.vertexCount) return null;

                if (smr != null)
                {
                    ApplyActiveBlendShapes(mesh, smr, localVerts);
                    return SkinVertices(mesh, smr, localVerts);
                }

                Matrix4x4 l2w = renderer.transform.localToWorldMatrix;
                for (int i = 0; i < localVerts.Length; i++) localVerts[i] = l2w.MultiplyPoint3x4(localVerts[i]);
                return localVerts;
            }

            private static void ApplyActiveBlendShapes(Mesh prevMesh, SkinnedMeshRenderer smr, Vector3[] localVerts)
            {
                int prevBsCount = prevMesh.blendShapeCount;
                if (prevBsCount <= 0) return;

                Mesh curMesh = smr.sharedMesh;
                if (curMesh == null || curMesh.blendShapeCount <= 0) return;

                int vertCount = localVerts.Length;
                Vector3[] dvA = null;
                Vector3[] dvB = null;

                for (int bi = 0; bi < prevBsCount; bi++)
                {
                    string shapeName = prevMesh.GetBlendShapeName(bi);
                    int curIdx = curMesh.GetBlendShapeIndex(shapeName);
                    if (curIdx < 0) continue;

                    float weight = smr.GetBlendShapeWeight(curIdx);
                    if (Mathf.Abs(weight) <= 1e-5f) continue;

                    int frameCount = prevMesh.GetBlendShapeFrameCount(bi);
                    if (frameCount <= 0) continue;

                    if (dvA == null) dvA = new Vector3[vertCount];

                    if (frameCount == 1)
                    {
                        float fw = prevMesh.GetBlendShapeFrameWeight(bi, 0);
                        if (Mathf.Abs(fw) <= 1e-6f) continue;
                        float scale = weight / fw;
                        prevMesh.GetBlendShapeFrameVertices(bi, 0, dvA, null, null);
                        for (int v = 0; v < vertCount; v++) localVerts[v] += dvA[v] * scale;
                        continue;
                    }

                    float firstW = prevMesh.GetBlendShapeFrameWeight(bi, 0);
                    if (weight <= firstW)
                    {
                        if (Mathf.Abs(firstW) <= 1e-6f) continue;
                        float scale = weight / firstW;
                        prevMesh.GetBlendShapeFrameVertices(bi, 0, dvA, null, null);
                        for (int v = 0; v < vertCount; v++) localVerts[v] += dvA[v] * scale;
                        continue;
                    }

                    int lastIdx = frameCount - 1;
                    float lastW = prevMesh.GetBlendShapeFrameWeight(bi, lastIdx);
                    if (weight >= lastW)
                    {
                        if (Mathf.Abs(lastW) <= 1e-6f) continue;
                        float scale = weight / lastW;
                        prevMesh.GetBlendShapeFrameVertices(bi, lastIdx, dvA, null, null);
                        for (int v = 0; v < vertCount; v++) localVerts[v] += dvA[v] * scale;
                        continue;
                    }

                    int upper = 1;
                    while (upper < lastIdx && prevMesh.GetBlendShapeFrameWeight(bi, upper) < weight) upper++;
                    int lower = upper - 1;
                    float fwA = prevMesh.GetBlendShapeFrameWeight(bi, lower);
                    float fwB = prevMesh.GetBlendShapeFrameWeight(bi, upper);

                    // Respect Unity's implicit zero frame when weights cross 0.
                    if (fwA < 0f && fwB > 0f)
                    {
                        if (weight > 0f)
                        {
                            float scale = weight / fwB;
                            prevMesh.GetBlendShapeFrameVertices(bi, upper, dvA, null, null);
                            for (int v = 0; v < vertCount; v++) localVerts[v] += dvA[v] * scale;
                        }
                        else
                        {
                            float scale = weight / fwA;
                            prevMesh.GetBlendShapeFrameVertices(bi, lower, dvA, null, null);
                            for (int v = 0; v < vertCount; v++) localVerts[v] += dvA[v] * scale;
                        }
                        continue;
                    }

                    float span = fwB - fwA;
                    if (Mathf.Abs(span) <= 1e-6f)
                    {
                        prevMesh.GetBlendShapeFrameVertices(bi, upper, dvA, null, null);
                        for (int v = 0; v < vertCount; v++) localVerts[v] += dvA[v];
                        continue;
                    }

                    float t = (weight - fwA) / span;
                    if (dvB == null) dvB = new Vector3[vertCount];
                    prevMesh.GetBlendShapeFrameVertices(bi, lower, dvA, null, null);
                    prevMesh.GetBlendShapeFrameVertices(bi, upper, dvB, null, null);
                    for (int v = 0; v < vertCount; v++)
                    {
                        localVerts[v] += dvA[v] + (dvB[v] - dvA[v]) * t;
                    }
                }
            }

            private static Vector3[] SkinVertices(Mesh prevMesh, SkinnedMeshRenderer smr, Vector3[] localVerts)
            {
                int vertCount = localVerts.Length;
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                Matrix4x4[] bindposes = prevMesh.bindposes;
                Transform[] bones = smr.bones;

                if (bindposes == null || bindposes.Length == 0 || bones == null || bones.Length == 0)
                {
                    var unskinned = new Vector3[vertCount];
                    for (int v = 0; v < vertCount; v++) unskinned[v] = l2w.MultiplyPoint3x4(localVerts[v]);
                    return unskinned;
                }

                int boneCount = bindposes.Length;
                var skinMats = new Matrix4x4[boneCount];
                for (int b = 0; b < boneCount; b++)
                {
                    Transform bone = b < bones.Length ? bones[b] : null;
                    skinMats[b] = bone != null ? bone.localToWorldMatrix * bindposes[b] : l2w;
                }

                var result = new Vector3[vertCount];
                // GetBonesPerVertex / GetAllBoneWeights return non-owning views (Allocator.None); do not Dispose.
                NativeArray<byte> counts = prevMesh.GetBonesPerVertex();
                NativeArray<BoneWeight1> weights = prevMesh.GetAllBoneWeights();
                if (counts.IsCreated && counts.Length == vertCount && weights.IsCreated && weights.Length > 0)
                {
                    int cursor = 0;
                    int totalWeights = weights.Length;
                    for (int v = 0; v < vertCount; v++)
                    {
                        int c = counts[v];
                        Vector3 lv = localVerts[v];
                        Vector3 acc = Vector3.zero;
                        float wSum = 0f;
                        for (int k = 0; k < c && cursor < totalWeights; k++, cursor++)
                        {
                            BoneWeight1 bw = weights[cursor];
                            if (bw.weight <= 0f) continue;
                            int bi = bw.boneIndex;
                            if ((uint)bi >= (uint)boneCount) continue;
                            acc += skinMats[bi].MultiplyPoint3x4(lv) * bw.weight;
                            wSum += bw.weight;
                        }
                        if (wSum > 1e-6f)
                            result[v] = Mathf.Abs(wSum - 1f) > 1e-4f ? acc / wSum : acc;
                        else
                            result[v] = l2w.MultiplyPoint3x4(lv);
                    }
                    return result;
                }

                BoneWeight[] bw4 = prevMesh.boneWeights;
                if (bw4 != null && bw4.Length == vertCount)
                {
                    for (int v = 0; v < vertCount; v++)
                    {
                        BoneWeight bw = bw4[v];
                        Vector3 lv = localVerts[v];
                        Vector3 acc = Vector3.zero;
                        float wSum = 0f;
                        if (bw.weight0 > 0f && (uint)bw.boneIndex0 < (uint)boneCount) { acc += skinMats[bw.boneIndex0].MultiplyPoint3x4(lv) * bw.weight0; wSum += bw.weight0; }
                        if (bw.weight1 > 0f && (uint)bw.boneIndex1 < (uint)boneCount) { acc += skinMats[bw.boneIndex1].MultiplyPoint3x4(lv) * bw.weight1; wSum += bw.weight1; }
                        if (bw.weight2 > 0f && (uint)bw.boneIndex2 < (uint)boneCount) { acc += skinMats[bw.boneIndex2].MultiplyPoint3x4(lv) * bw.weight2; wSum += bw.weight2; }
                        if (bw.weight3 > 0f && (uint)bw.boneIndex3 < (uint)boneCount) { acc += skinMats[bw.boneIndex3].MultiplyPoint3x4(lv) * bw.weight3; wSum += bw.weight3; }
                        if (wSum > 1e-6f)
                            result[v] = Mathf.Abs(wSum - 1f) > 1e-4f ? acc / wSum : acc;
                        else
                            result[v] = l2w.MultiplyPoint3x4(lv);
                    }
                    return result;
                }

                for (int v = 0; v < vertCount; v++) result[v] = l2w.MultiplyPoint3x4(localVerts[v]);
                return result;
            }

            // Uses the exact same (uv * 65536, pos * 20000) Union-Find logic as CCMesh.IslandCount.
            private static IslandMap BuildIslandMap(Mesh mesh, int subMesh, Vector3[] positions, Vector2[] uvs)
            {
                if (mesh == null || positions == null || uvs == null) return null;
                if (subMesh < 0 || subMesh >= mesh.subMeshCount) return null;
                if (mesh.GetTopology(subMesh) != MeshTopology.Triangles) return null;
                if (mesh.GetIndexCount(subMesh) < 3) return new IslandMap(Array.Empty<int>());

                int[] tris = mesh.GetTriangles(subMesh);
                int nt = tris != null ? tris.Length / 3 : 0;
                if (nt == 0) return new IslandMap(Array.Empty<int>());

                var parent = new int[nt];
                for (int i = 0; i < nt; i++) parent[i] = i;

                var owner = new Dictionary<VertexIslandKey, int>(nt * 2);
                int vertCount = positions.Length;
                for (int t = 0; t < nt; t++)
                {
                    int baseIdx = t * 3;
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = tris[baseIdx + k];
                        if ((uint)vi >= (uint)vertCount || (uint)vi >= (uint)uvs.Length) continue;
                        var key = new VertexIslandKey(uvs[vi], positions[vi]);
                        if (owner.TryGetValue(key, out int o))
                        {
                            int a = Find(parent, o);
                            int b = Find(parent, t);
                            if (a != b)
                            {
                                if (a < b) parent[b] = a;
                                else parent[a] = b;
                            }
                        }
                        else
                        {
                            owner[key] = t;
                        }
                    }
                }

                var triToIslandId = new int[nt];
                for (int t = 0; t < nt; t++)
                {
                    triToIslandId[t] = Find(parent, t);
                }

                return new IslandMap(triToIslandId);
            }

            private static int Find(int[] parent, int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }
                return x;
            }
        }
    }
}
