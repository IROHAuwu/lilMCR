#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace liltoon_MCR
{
    /// <summary>Mesh editing operation reported by lilMCR Mesh Editor.</summary>
    public enum MacaronMeshEditOperation
    {
        Delete = 0,
        Detach = 1,
        Flip = 2,
        Mirror = 3,
        Restore = 4,
    }

    /// <summary>
    /// Standardized payload raised inside Mesh Editor's active Undo group (before Undo.CollapseUndoOperations)
    /// so all downstream lilMCR modules can synchronize serialized triangle, vertex, submesh, and renderer
    /// references atomically with a single Ctrl+Z.
    /// </summary>
    public sealed class MacaronMeshEditEvent
    {
        public MacaronMeshEditOperation Operation;
        public Transform AvatarRoot;
        public Renderer SourceRenderer;
        public Mesh PreviousMesh;
        public Mesh NewMesh;
        public Renderer CreatedRenderer;
        public Mesh CreatedMesh;

        /// <summary>Edited submesh/slot index on SourceRenderer, or -1 for whole-mesh Restore.</summary>
        public int EditedSlot = -1;

        /// <summary>True when SourceRenderer's sharedMesh was replaced by NewMesh.</summary>
        public bool SourceMeshChanged;

        /// <summary>True on Detach when selected triangles were also removed from SourceRenderer.</summary>
        public bool RemovedFromSource;

        /// <summary>True on DetachIndependent (copied skeleton + MA Merge Armature).</summary>
        public bool IsIndependentDetach;

        /// <summary>True on FlipNormals double-sided mode.</summary>
        public bool IsDoubleSided;

        /// <summary>True on FlipUpsideDown 180-degree rotation.</summary>
        public bool IsUpsideDown;

        /// <summary>Triangle count of EditedSlot on PreviousMesh before the edit (-1 when N/A).</summary>
        public int PreviousSlotTriCount = -1;

        /// <summary>Triangle count of EditedSlot on NewMesh after the edit (-1 when N/A).</summary>
        public int NewSlotTriCount = -1;

        /// <summary>
        /// Per-old-triangle mapping for EditedSlot on SourceRenderer: oldTriIndex -&gt; newTriIndices in NewMesh.
        /// Null when SourceMeshChanged is false or on Restore (use geometry matching helpers).
        /// </summary>
        public IReadOnlyList<int>[] OldToNewTriangles;

        /// <summary>
        /// Per-old-triangle mapping for EditedSlot to CreatedMesh submesh 0:
        /// oldTriIndex -&gt; createdTriIndex (or -1 if not emitted). Null when CreatedRenderer is null.
        /// </summary>
        public int[] OldToCreatedTriangles;

        /// <summary>
        /// Per-old-vertex mapping across all submeshes of SourceRenderer: oldVertIndex -&gt; newVertIndices in NewMesh.
        /// Null when SourceMeshChanged is false or on Restore (use RemapVertex / RemapVertexCandidates).
        /// </summary>
        public IReadOnlyList<int>[] OldToNewVertices;

        /// <summary>
        /// Per-old-vertex mapping to CreatedMesh: oldVertIndex -&gt; createdVertIndex (or -1).
        /// Null when CreatedRenderer is null.
        /// </summary>
        public int[] OldToCreatedVertices;

        // Lazily cached geometry-matching lookup tables (shared across all listeners during one event dispatch).
        private Vector3[] _prevVerts;
        private Vector2[] _prevUvs;
        private Vector3[] _newVerts;
        private Vector2[] _newUvs;
        private bool _geoVertsLoaded;
        private float _geoGrid;
        private Dictionary<GeoUvVertKey, List<int>> _newVertByGeo;
        private Dictionary<int, Dictionary<TriGeoKey, List<int>>> _newTriByGeoPerSubmesh;
        private Dictionary<int, int[]> _prevTrisPerSubmesh;
        private Dictionary<int, int> _newTriCountPerSubmesh;

        private readonly struct GeoUvVertKey : IComparable<GeoUvVertKey>, IEquatable<GeoUvVertKey>
        {
            private readonly int px, py, pz, ux, uy;

            public GeoUvVertKey(Vector3 p, Vector2 uv, float grid)
            {
                px = Mathf.RoundToInt(p.x * grid);
                py = Mathf.RoundToInt(p.y * grid);
                pz = Mathf.RoundToInt(p.z * grid);
                ux = Mathf.RoundToInt(uv.x * 65536f);
                uy = Mathf.RoundToInt(uv.y * 65536f);
            }

            public int CompareTo(GeoUvVertKey o)
            {
                int c = px.CompareTo(o.px); if (c != 0) return c;
                c = py.CompareTo(o.py); if (c != 0) return c;
                c = pz.CompareTo(o.pz); if (c != 0) return c;
                c = ux.CompareTo(o.ux); if (c != 0) return c;
                return uy.CompareTo(o.uy);
            }

            public bool Equals(GeoUvVertKey o) => px == o.px && py == o.py && pz == o.pz && ux == o.ux && uy == o.uy;
            public override bool Equals(object obj) => obj is GeoUvVertKey o && Equals(o);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = px;
                    h = h * 397 ^ py;
                    h = h * 397 ^ pz;
                    h = h * 397 ^ ux;
                    h = h * 397 ^ uy;
                    return h;
                }
            }
        }

        private readonly struct TriGeoKey : IEquatable<TriGeoKey>
        {
            private readonly GeoUvVertKey a, b, c;

            public TriGeoKey(GeoUvVertKey v0, GeoUvVertKey v1, GeoUvVertKey v2)
            {
                if (v0.CompareTo(v1) > 0) { var tmp = v0; v0 = v1; v1 = tmp; }
                if (v1.CompareTo(v2) > 0) { var tmp = v1; v1 = v2; v2 = tmp; }
                if (v0.CompareTo(v1) > 0) { var tmp = v0; v0 = v1; v1 = tmp; }
                a = v0; b = v1; c = v2;
            }

            public bool Equals(TriGeoKey o) => a.Equals(o.a) && b.Equals(o.b) && c.Equals(o.c);
            public override bool Equals(object obj) => obj is TriGeoKey o && Equals(o);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = a.GetHashCode();
                    h = h * 397 ^ b.GetHashCode();
                    h = h * 397 ^ c.GetHashCode();
                    return h;
                }
            }
        }

        private TriGeoKey MakeTriGeoKey(Vector3[] verts, Vector2[] uvs, int i0, int i1, int i2)
        {
            Vector2 u0 = uvs != null && i0 < uvs.Length ? uvs[i0] : Vector2.zero;
            Vector2 u1 = uvs != null && i1 < uvs.Length ? uvs[i1] : Vector2.zero;
            Vector2 u2 = uvs != null && i2 < uvs.Length ? uvs[i2] : Vector2.zero;
            return new TriGeoKey(
                new GeoUvVertKey(verts[i0], u0, _geoGrid),
                new GeoUvVertKey(verts[i1], u1, _geoGrid),
                new GeoUvVertKey(verts[i2], u2, _geoGrid));
        }

        private void EnsureGeoVerts()
        {
            if (_geoVertsLoaded) return;
            _geoVertsLoaded = true;
            if (PreviousMesh != null && PreviousMesh.isReadable)
            {
                _prevVerts = PreviousMesh.vertices;
                _prevUvs = PreviousMesh.uv;
            }
            if (NewMesh != null && NewMesh.isReadable)
            {
                _newVerts = NewMesh.vertices;
                _newUvs = NewMesh.uv;
            }
            _geoGrid = MacaronMeshEditEvents.GridPerUnit(20000f, _prevVerts, _newVerts);
        }

        /// <summary>
        /// Remaps old triangle indices within <see cref="EditedSlot"/> using <see cref="OldToNewTriangles"/>,
        /// returning sorted unique surviving indices in <see cref="NewMesh"/>.
        /// </summary>
        public int[] RemapSlotTriangles(IReadOnlyList<int> oldTriangles)
        {
            if (oldTriangles == null || oldTriangles.Count == 0 || OldToNewTriangles == null || NewSlotTriCount <= 0)
                return Array.Empty<int>();
            var remapped = new SortedSet<int>();
            for (int k = 0; k < oldTriangles.Count; k++)
            {
                int oldT = oldTriangles[k];
                if ((uint)oldT >= (uint)OldToNewTriangles.Length) continue;
                IReadOnlyList<int> mapped = OldToNewTriangles[oldT];
                if (mapped == null) continue;
                for (int m = 0; m < mapped.Count; m++)
                {
                    int nt = mapped[m];
                    if ((uint)nt < (uint)NewSlotTriCount) remapped.Add(nt);
                }
            }
            if (remapped.Count == 0) return Array.Empty<int>();
            var result = new int[remapped.Count];
            remapped.CopyTo(result);
            return result;
        }

        /// <summary>
        /// Remaps old triangle indices within <see cref="EditedSlot"/> to submesh 0 of <see cref="CreatedMesh"/>,
        /// returning sorted unique indices that were emitted to the created renderer.
        /// </summary>
        public int[] RemapCreatedTriangles(IReadOnlyList<int> oldTriangles)
        {
            if (oldTriangles == null || oldTriangles.Count == 0 || OldToCreatedTriangles == null || CreatedMesh == null)
                return Array.Empty<int>();
            if (CreatedMesh.subMeshCount <= 0 || CreatedMesh.GetTopology(0) != MeshTopology.Triangles)
                return Array.Empty<int>();
            int createdTriCount = (int)(CreatedMesh.GetIndexCount(0) / 3);
            if (createdTriCount <= 0) return Array.Empty<int>();

            var remapped = new SortedSet<int>();
            for (int k = 0; k < oldTriangles.Count; k++)
            {
                int oldT = oldTriangles[k];
                if ((uint)oldT >= (uint)OldToCreatedTriangles.Length) continue;
                int ct = OldToCreatedTriangles[oldT];
                if ((uint)ct < (uint)createdTriCount) remapped.Add(ct);
            }
            if (remapped.Count == 0) return Array.Empty<int>();
            var result = new int[remapped.Count];
            remapped.CopyTo(result);
            return result;
        }

        /// <summary>
        /// Remaps triangle indices for any submesh <paramref name="subMesh"/> of <see cref="SourceRenderer"/>:
        /// uses exact <see cref="OldToNewTriangles"/> for <see cref="EditedSlot"/>, preserves unaffected submeshes
        /// on non-Restore edits, and falls back to position+UV0 geometry matching on <see cref="MacaronMeshEditOperation.Restore"/>.
        /// </summary>
        public int[] RemapTrianglesForSubMesh(int subMesh, IReadOnlyList<int> oldTriangles, out int newSubMeshTriCount)
        {
            newSubMeshTriCount = 0;
            Mesh dstMesh = SourceMeshChanged ? NewMesh : (NewMesh ?? PreviousMesh);
            if (dstMesh == null || subMesh < 0 || subMesh >= dstMesh.subMeshCount ||
                dstMesh.GetTopology(subMesh) != MeshTopology.Triangles)
            {
                return Array.Empty<int>();
            }

            newSubMeshTriCount = (int)(dstMesh.GetIndexCount(subMesh) / 3);
            if (oldTriangles == null || oldTriangles.Count == 0 || newSubMeshTriCount <= 0)
                return Array.Empty<int>();

            if (!SourceMeshChanged)
                return FilterValidSorted(oldTriangles, newSubMeshTriCount);

            if (Operation != MacaronMeshEditOperation.Restore)
            {
                if (subMesh == EditedSlot && OldToNewTriangles != null)
                {
                    newSubMeshTriCount = NewSlotTriCount >= 0 ? NewSlotTriCount : newSubMeshTriCount;
                    return RemapSlotTriangles(oldTriangles);
                }
                if (subMesh != EditedSlot)
                    return FilterValidSorted(oldTriangles, newSubMeshTriCount);
            }

            return RemapTrianglesByGeometry(subMesh, oldTriangles, out newSubMeshTriCount);
        }

        /// <summary>
        /// Matches triangles between <see cref="PreviousMesh"/> and <see cref="NewMesh"/> on <paramref name="subMesh"/>
        /// using quantized vertex position + UV0 keys (lazily cached per submesh).
        /// </summary>
        public int[] RemapTrianglesByGeometry(int subMesh, IReadOnlyList<int> oldTriangles, out int newSubMeshTriCount)
        {
            newSubMeshTriCount = 0;
            if (NewMesh == null || subMesh < 0 || subMesh >= NewMesh.subMeshCount ||
                NewMesh.GetTopology(subMesh) != MeshTopology.Triangles)
            {
                return Array.Empty<int>();
            }

            EnsureGeoVerts();
            if (_newVerts == null)
            {
                newSubMeshTriCount = (int)(NewMesh.GetIndexCount(subMesh) / 3);
                return Array.Empty<int>();
            }

            if (_newTriByGeoPerSubmesh == null) _newTriByGeoPerSubmesh = new Dictionary<int, Dictionary<TriGeoKey, List<int>>>();
            if (_newTriCountPerSubmesh == null) _newTriCountPerSubmesh = new Dictionary<int, int>();

            Dictionary<TriGeoKey, List<int>> dstMap;
            if (!_newTriByGeoPerSubmesh.TryGetValue(subMesh, out dstMap))
            {
                int[] dstTris = NewMesh.GetTriangles(subMesh);
                int dstTriCount = dstTris != null ? dstTris.Length / 3 : 0;
                _newTriCountPerSubmesh[subMesh] = dstTriCount;
                dstMap = new Dictionary<TriGeoKey, List<int>>(dstTriCount);
                for (int dt = 0; dt < dstTriCount; dt++)
                {
                    TriGeoKey key = MakeTriGeoKey(_newVerts, _newUvs, dstTris[dt * 3], dstTris[dt * 3 + 1], dstTris[dt * 3 + 2]);
                    if (!dstMap.TryGetValue(key, out List<int> list))
                    {
                        list = new List<int>(1);
                        dstMap[key] = list;
                    }
                    list.Add(dt);
                }
                _newTriByGeoPerSubmesh[subMesh] = dstMap;
            }
            newSubMeshTriCount = _newTriCountPerSubmesh[subMesh];

            if (oldTriangles == null || oldTriangles.Count == 0 || newSubMeshTriCount <= 0)
                return Array.Empty<int>();

            if (PreviousMesh != null && _prevVerts != null && subMesh < PreviousMesh.subMeshCount &&
                PreviousMesh.GetTopology(subMesh) == MeshTopology.Triangles)
            {
                if (_prevTrisPerSubmesh == null) _prevTrisPerSubmesh = new Dictionary<int, int[]>();
                if (!_prevTrisPerSubmesh.TryGetValue(subMesh, out int[] prevTris))
                {
                    prevTris = PreviousMesh.GetTriangles(subMesh);
                    _prevTrisPerSubmesh[subMesh] = prevTris;
                }
                int prevTriCount = prevTris != null ? prevTris.Length / 3 : 0;
                var remapped = new SortedSet<int>();
                for (int k = 0; k < oldTriangles.Count; k++)
                {
                    int oldT = oldTriangles[k];
                    if ((uint)oldT >= (uint)prevTriCount) continue;
                    TriGeoKey key = MakeTriGeoKey(_prevVerts, _prevUvs, prevTris[oldT * 3], prevTris[oldT * 3 + 1], prevTris[oldT * 3 + 2]);
                    if (dstMap.TryGetValue(key, out List<int> matches))
                    {
                        for (int m = 0; m < matches.Count; m++) remapped.Add(matches[m]);
                    }
                }
                if (remapped.Count == 0) return Array.Empty<int>();
                var result = new int[remapped.Count];
                remapped.CopyTo(result);
                return result;
            }

            return FilterValidSorted(oldTriangles, newSubMeshTriCount);
        }

        /// <summary>
        /// Returns all surviving vertex indices on <see cref="NewMesh"/> corresponding to <paramref name="oldVertexIndex"/>
        /// on <see cref="PreviousMesh"/> (via <see cref="OldToNewVertices"/> when available, or position+UV0 match on Restore).
        /// </summary>
        public IReadOnlyList<int> RemapVertexCandidates(int oldVertexIndex)
        {
            if (oldVertexIndex < 0) return Array.Empty<int>();
            if (!SourceMeshChanged)
            {
                Mesh m = NewMesh ?? PreviousMesh;
                return m != null && oldVertexIndex < m.vertexCount ? new[] { oldVertexIndex } : Array.Empty<int>();
            }
            if (OldToNewVertices != null)
            {
                if ((uint)oldVertexIndex >= (uint)OldToNewVertices.Length) return Array.Empty<int>();
                return OldToNewVertices[oldVertexIndex] ?? (IReadOnlyList<int>)Array.Empty<int>();
            }

            EnsureGeoVerts();
            if (_prevVerts == null || _newVerts == null || (uint)oldVertexIndex >= (uint)_prevVerts.Length)
                return Array.Empty<int>();

            if (_newVertByGeo == null)
            {
                _newVertByGeo = new Dictionary<GeoUvVertKey, List<int>>(_newVerts.Length);
                for (int i = 0; i < _newVerts.Length; i++)
                {
                    Vector2 uv = _newUvs != null && i < _newUvs.Length ? _newUvs[i] : Vector2.zero;
                    var key = new GeoUvVertKey(_newVerts[i], uv, _geoGrid);
                    if (!_newVertByGeo.TryGetValue(key, out List<int> list))
                    {
                        list = new List<int>(1);
                        _newVertByGeo[key] = list;
                    }
                    list.Add(i);
                }
            }

            Vector2 prevUv = _prevUvs != null && oldVertexIndex < _prevUvs.Length ? _prevUvs[oldVertexIndex] : Vector2.zero;
            var prevKey = new GeoUvVertKey(_prevVerts[oldVertexIndex], prevUv, _geoGrid);
            return _newVertByGeo.TryGetValue(prevKey, out List<int> found)
                ? (IReadOnlyList<int>)found
                : Array.Empty<int>();
        }

        /// <summary>Returns the primary surviving vertex index on <see cref="NewMesh"/>, or -1 if removed/unmatched.</summary>
        public int RemapVertex(int oldVertexIndex)
        {
            IReadOnlyList<int> candidates = RemapVertexCandidates(oldVertexIndex);
            return candidates != null && candidates.Count > 0 ? candidates[0] : -1;
        }

        private static int[] FilterValidSorted(IReadOnlyList<int> indices, int triCount)
        {
            var set = new SortedSet<int>();
            for (int k = 0; k < indices.Count; k++)
            {
                int t = indices[k];
                if ((uint)t < (uint)triCount) set.Add(t);
            }
            if (set.Count == 0) return Array.Empty<int>();
            var arr = new int[set.Count];
            set.CopyTo(arr);
            return arr;
        }
    }

    /// <summary>
    /// Central event bus published by lilMCR Mesh Editor so downstream modules synchronize serialized
    /// mesh/triangle/vertex/slot/renderer references without asmdef cycles or reflection.
    /// </summary>
    public static class MacaronMeshEditEvents
    {
        /// <summary>
        /// Raised inside Mesh Editor's active Undo group immediately after a mesh edit is applied
        /// and before Undo.CollapseUndoOperations. Subscribers must record Undo via Undo.RecordObject +
        /// PrefabUtility.RecordPrefabInstancePropertyModifications without starting or collapsing a new Undo group.
        /// </summary>
        public static event Action<MacaronMeshEditEvent> MeshEdited;

        /// <summary>Dispatches <paramref name="evt"/> to every subscriber with per-subscriber exception isolation.</summary>
        public static void Notify(MacaronMeshEditEvent evt)
        {
            if (evt == null) return;
            Action<MacaronMeshEditEvent> handler = MeshEdited;
            if (handler == null) return;
            Delegate[] listeners = handler.GetInvocationList();
            for (int i = 0; i < listeners.Length; i++)
            {
                try
                {
                    ((Action<MacaronMeshEditEvent>)listeners[i])(evt);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        /// <summary>
        /// Grid steps per mesh unit for matching vertex positions: <paramref name="perUnit"/> on meshes of one unit or more,
        /// finer in proportion on smaller ones (many models store 1/100 of their size and scale it up in the transform).
        /// </summary>
        public static float GridPerUnit(float perUnit, params Vector3[][] positions)
        {
            float reach = 0f;
            foreach (Vector3[] list in positions)
                if (list != null)
                    foreach (Vector3 p in list) reach = Mathf.Max(reach, Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z)));
            return perUnit / Mathf.Clamp(reach, 1e-6f, 1f);
        }
    }

    /// <summary>
    /// Material slots of a preview mesh whose material is a changed copy of another slot's (the sheer area of the face, the
    /// layers of see-through hair). A later preview that has other settings for that slot makes the copy again from them.
    /// </summary>
    public static class MacaronPreviewSlots
    {
        public sealed class Copy
        {
            /// <summary>Slot of the scene renderer the copy belongs to.</summary>
            public int Origin;
            /// <summary>The material the copy was made of.</summary>
            public Material Source;
            /// <summary>Makes such a copy of a material. The caller owns it.</summary>
            public Func<Material, Material> Make;
        }

        private static readonly Dictionary<Mesh, Dictionary<int, Copy>> Meshes = new Dictionary<Mesh, Dictionary<int, Copy>>();

        /// <summary>The mesh has to be given to <see cref="Remove"/> before it is destroyed.</summary>
        public static void Add(Mesh mesh, int slot, int origin, Material source, Func<Material, Material> make)
        {
            if (!Meshes.TryGetValue(mesh, out Dictionary<int, Copy> slots)) Meshes.Add(mesh, slots = new Dictionary<int, Copy>());
            slots[slot] = new Copy { Origin = origin, Source = source, Make = make };
        }

        public static void Remove(Mesh mesh)
        {
            Meshes.Remove(mesh);
        }

        /// <summary>The copies on the mesh a preview renderer shows, by slot. Null when there are none.</summary>
        public static IReadOnlyDictionary<int, Copy> On(Renderer renderer)
        {
            if (Meshes.Count == 0) return null;
            Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh
                : renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            return mesh != null && Meshes.TryGetValue(mesh, out Dictionary<int, Copy> slots) ? slots : null;
        }
    }

    /// <summary>Writes bone weights to a mesh whose vertices need not all have some.</summary>
    public static class MacaronMeshWeights
    {
        /// <summary>
        /// Mesh.SetBoneWeights refuses the weights of the whole mesh when one vertex has none. Mesh.boneWeights takes such a
        /// vertex, with the same empty weights as in the source mesh.
        /// </summary>
        public static void Write(Mesh mesh, byte[] counts, BoneWeight1[] weights)
        {
            int empty = 0, most = 0;
            foreach (byte c in counts) { if (c == 0) empty++; most = Math.Max(most, c); }
            if (empty > 0 && most <= 4)
            {
                var four = new BoneWeight[counts.Length];
                for (int v = 0, at = 0; v < counts.Length; at += counts[v++])
                {
                    var b = new BoneWeight();
                    if (counts[v] > 0) { b.boneIndex0 = weights[at].boneIndex; b.weight0 = weights[at].weight; }
                    if (counts[v] > 1) { b.boneIndex1 = weights[at + 1].boneIndex; b.weight1 = weights[at + 1].weight; }
                    if (counts[v] > 2) { b.boneIndex2 = weights[at + 2].boneIndex; b.weight2 = weights[at + 2].weight; }
                    if (counts[v] > 3) { b.boneIndex3 = weights[at + 3].boneIndex; b.weight3 = weights[at + 3].weight; }
                    four[v] = b;
                }
                mesh.boneWeights = four;
                return;
            }
            if (empty > 0)
            {
                // More than 4 bones on some vertex: only SetBoneWeights keeps them. The empty vertex gets one entry, which Unity counts as the first bone.
                var filled = new byte[counts.Length];
                var all = new List<BoneWeight1>(weights.Length + empty);
                for (int v = 0, at = 0; v < counts.Length; v++)
                {
                    filled[v] = (byte)Math.Max((int)counts[v], 1);
                    if (counts[v] == 0) all.Add(new BoneWeight1());
                    for (int c = counts[v]; c > 0; c--) all.Add(weights[at++]);
                }
                counts = filled;
                weights = all.ToArray();
            }
            using (var c = new NativeArray<byte>(counts, Allocator.Temp))
            using (var w = new NativeArray<BoneWeight1>(weights, Allocator.Temp))
                mesh.SetBoneWeights(c, w);
        }
    }
}
#endif
