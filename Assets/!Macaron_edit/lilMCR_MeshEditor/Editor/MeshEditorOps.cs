using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using liltoon_MCR;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if LILMCR_VRCSDK_AVATARS
using VRC.Dynamics;
using VRC.SDK3.Dynamics.PhysBone.Components;
#endif

namespace liltoon_MCR.MeshEditor
{
    internal enum VertexTransformKind
    {
        Original = 0,
        FlipNormal = 1,
        Mirror = 2,
        Rotate = 3,
    }

    internal struct MeshOpResult
    {
        public bool Ok;
        public string Message;
        public string SavedAssetPath;
        public GameObject CreatedObject;
        public int RemappedBones;
        public int CreatedBones;
        public int MirroredPhysBones;
        public int LinkedPhysBones;
        public int CopiedBones;
        public int CopiedPhysBones;
    }

    /// <summary>
    /// Mesh editing operations (Delete, Detach, Flip Normals, Mirror L↔R) with full preservation of
    /// 8 UV channels, multi-frame BlendShapes, BoneWeight1 skinning, and VRCPhysBone chains.
    /// </summary>
    internal static class MeshEditorOps
    {
        public const string MeshOutputRoot = "Assets/lilMCR/MeshEditor";

        private const string OriginUserDataPrefix = "LILMCR_MESH_ORIGIN:";

        [Serializable]
        private sealed class MeshOriginRecord
        {
            public int version = 1;
            public string meshGuid;
            public long meshLocalId;
            public string meshName;
            public string[] matGuids;
            public long[] matLocalIds;
        }

        private struct EmittedTri
        {
            public int Submesh;
            public int I0;
            public int I1;
            public int I2;
        }

        private struct EmittedVert
        {
            public int SourceVertIndex;
            public VertexTransformKind Kind;
        }

        private sealed class MeshSpec
        {
            public Mesh SourceMesh;
            public List<Vector3> Vertices = new List<Vector3>();
            public List<Vector3> Normals = new List<Vector3>();
            public List<Vector4> Tangents = new List<Vector4>();
            public List<Color32> Colors = new List<Color32>();
            public List<Color> ColorsF = new List<Color>();
            public bool FloatColors;
            public bool HasNormals;
            public bool HasTangents;
            public bool HasColors;
            public int[] UvDims = new int[8];
            public List<Vector4>[] Uvs = new List<Vector4>[8];
            public byte[] BonesPerVertex;
            public BoneWeight1[] BoneWeights;
            public Transform[] Bones;
            public Matrix4x4[] Bindposes;
            public List<int[]> Submeshes = new List<int[]>();
            public List<MeshTopology> SubmeshTopologies = new List<MeshTopology>();
            public Dictionary<int, int[]> NonTriangleSubmeshIndices;
            public List<Material> Materials = new List<Material>();
            public List<Material> ExtraMaterials = new List<Material>();
            public Matrix4x4 MirrorLocalMatrix = Matrix4x4.identity;
            public Matrix4x4 RotateLocalMatrix = Matrix4x4.identity;
            // Compacts bone indices of every emitted vertex (used when the output gets its own, shorter bone list).
            public Dictionary<int, int> BoneIndexRemap;
        }

        private static readonly (HumanBodyBones L, HumanBodyBones R)[] HumanoidMirrorPairs =
        {
            (HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.LeftHand, HumanBodyBones.RightHand),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot),
            (HumanBodyBones.LeftToes, HumanBodyBones.RightToes),
            (HumanBodyBones.LeftEye, HumanBodyBones.RightEye),
            (HumanBodyBones.LeftThumbProximal, HumanBodyBones.RightThumbProximal),
            (HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.RightThumbIntermediate),
            (HumanBodyBones.LeftThumbDistal, HumanBodyBones.RightThumbDistal),
            (HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal),
            (HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.RightIndexIntermediate),
            (HumanBodyBones.LeftIndexDistal, HumanBodyBones.RightIndexDistal),
            (HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal),
            (HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.RightMiddleIntermediate),
            (HumanBodyBones.LeftMiddleDistal, HumanBodyBones.RightMiddleDistal),
            (HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal),
            (HumanBodyBones.LeftRingIntermediate, HumanBodyBones.RightRingIntermediate),
            (HumanBodyBones.LeftRingDistal, HumanBodyBones.RightRingDistal),
            (HumanBodyBones.LeftLittleProximal, HumanBodyBones.RightLittleProximal),
            (HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.RightLittleIntermediate),
            (HumanBodyBones.LeftLittleDistal, HumanBodyBones.RightLittleDistal),
        };

        public static Mesh GetSharedMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer)
            {
                var mf = r.GetComponent<MeshFilter>();
                return mf != null ? mf.sharedMesh : null;
            }
            return null;
        }

        public static void SetSharedMesh(Renderer r, Mesh m)
        {
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = m;
            else if (r is MeshRenderer)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = m;
            }
        }

        public static bool TryFindOriginalMesh(
            Renderer source,
            out Mesh origMesh,
            out string origAssetPath,
            out Material[] origMaterials)
        {
            origMesh = null;
            origAssetPath = null;
            origMaterials = null;
            if (source == null) return false;

            Mesh currentMesh = GetSharedMesh(source);

            // Layer 1: Persistent AssetImporter.userData embedded on lilMCR_MeshEditor generated meshes
            if (currentMesh != null && TryReadOriginRecord(currentMesh, out MeshOriginRecord rec))
            {
                Mesh resolved = ResolveMeshFromRecord(rec, out string path);
                if (resolved != null && resolved != currentMesh)
                {
                    origMesh = resolved;
                    origAssetPath = path;
                    origMaterials = ResolveMaterialsFromRecord(rec);
                    return true;
                }
            }

            // Layer 2: Prefab / FBX model instance fallback when no userData record exists
            if (PrefabUtility.IsPartOfPrefabInstance(source))
            {
                Mesh prefabMesh = FindPrefabOriginalMesh(source, out Renderer origRenderer);
                if (prefabMesh != null && prefabMesh != currentMesh)
                {
                    origMesh = prefabMesh;
                    origAssetPath = AssetDatabase.GetAssetPath(prefabMesh);
                    origMaterials = origRenderer != null ? origRenderer.sharedMaterials : null;
                    return true;
                }
            }

            return false;
        }

        public static MeshOpResult RestoreOriginalMesh(Renderer source)
        {
            if (source == null)
                return Fail(MT.T("找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。"));

            if (!TryFindOriginalMesh(source, out Mesh origMesh, out string origAssetPath, out Material[] origMaterials) || origMesh == null)
                return Fail(MT.T("目前已經是原版網格，或找不到原版網格資產紀錄。"));

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Restore Original Mesh");

            var previousMesh = GetSharedMesh(source);
            bool sameLayout = previousMesh != null && previousMesh.subMeshCount == origMesh.subMeshCount;
            Undo.RecordObject(source, "lilMCR Restore Original Mesh");
            if (source is SkinnedMeshRenderer smr)
            {
                smr.sharedMesh = origMesh;
                int origBoneCount = origMesh.bindposeCount;
                if (origBoneCount > 0 && smr.bones != null && smr.bones.Length > origBoneCount)
                {
                    var trimmed = new Transform[origBoneCount];
                    Array.Copy(smr.bones, trimmed, origBoneCount);
                    smr.bones = trimmed;
                }
            }
            else if (source is MeshRenderer)
            {
                var mf = source.GetComponent<MeshFilter>();
                if (mf != null)
                {
                    Undo.RecordObject(mf, "lilMCR Restore Original Mesh");
                    mf.sharedMesh = origMesh;
                    if (PrefabUtility.IsPartOfPrefabInstance(mf)) PrefabUtility.RecordPrefabInstancePropertyModifications(mf);
                    EditorUtility.SetDirty(mf);
                }
            }

            // Extra slots render the last submesh again. The mesh layout, not the number of
            // materials, determines whether a restore needs to rebuild the slot array.
            int targetSlots = Mathf.Max(1, origMesh.subMeshCount, origMaterials?.Length ?? 0);
            Material[] currentMats = source.sharedMaterials;
            if (!sameLayout && (currentMats == null || currentMats.Length != targetSlots))
            {
                var nextMats = new Material[targetSlots];
                for (int i = 0; i < targetSlots; i++)
                {
                    Material m = (origMaterials != null && i < origMaterials.Length) ? origMaterials[i] : null;
                    if (m == null && currentMats != null && i < currentMats.Length) m = MacaronCore.UnwrapPreviewMaterial(currentMats[i]);
                    nextMats[i] = m;
                }
                source.sharedMaterials = nextMats;
            }

            if (PrefabUtility.IsPartOfPrefabInstance(source)) PrefabUtility.RecordPrefabInstancePropertyModifications(source);
            EditorUtility.SetDirty(source);
            DispatchMeshEdit(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Restore,
                AvatarRoot = ResolveEventAvatarRoot(source),
                SourceRenderer = source,
                PreviousMesh = previousMesh,
                NewMesh = origMesh,
                EditedSlot = -1,
                SourceMeshChanged = true,
            });
            Undo.CollapseUndoOperations(group);
            MeshAssetJanitor.AfterOperation();

            return new MeshOpResult
            {
                Ok = true,
                SavedAssetPath = origAssetPath,
                Message = MT.F("已一鍵換回原版網格「{0}」（{1}）。（可用 Ctrl+Z 復原）", origMesh.name, origAssetPath),
            };
        }

        public static void InspectSelectionRig(
            Renderer source,
            int slot,
            bool[] selectedTris,
            out int weightedBoneCount,
            out int linkedPhysBoneCount)
        {
            weightedBoneCount = 0;
            linkedPhysBoneCount = 0;
            if (source == null || selectedTris == null) return;
            var smr = source as SkinnedMeshRenderer;
            if (smr == null || smr.sharedMesh == null) return;

            Mesh mesh = smr.sharedMesh;
            if (slot < 0 || slot >= mesh.subMeshCount) return;
            int[] tris = mesh.GetTriangles(slot);
            if (tris == null || tris.Length / 3 != selectedTris.Length) return;

            var verts = new HashSet<int>();
            for (int t = 0; t < selectedTris.Length; t++)
            {
                if (!selectedTris[t]) continue;
                verts.Add(tris[t * 3]);
                verts.Add(tris[t * 3 + 1]);
                verts.Add(tris[t * 3 + 2]);
            }
            if (verts.Count == 0) return;

            HashSet<int> bones = CollectWeightedBoneIndices(mesh, verts);
            weightedBoneCount = bones.Count;
            linkedPhysBoneCount = CountLinkedPhysBones(source, smr.bones, bones);
        }

        public static MeshOpResult DeleteSelected(Renderer source, int slot, bool[] selectedTris)
        {
            if (!ValidateInputs(source, slot, selectedTris, out Mesh mesh, out int selCount, out string err, allowMixedTopology: true))
                return Fail(err);

            int totalTrisAll = CountAllTriangles(mesh);
            if (selCount >= totalTrisAll)
                return Fail(MT.T("無法刪除整個網格（請至少保留 1 個未選取的三角面，或直接停用 Renderer）。"));

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Delete Mesh Selection");

            MeshSpec spec = ReadSpec(source, mesh);
            var outTris = new List<EmittedTri>(totalTrisAll - selCount);
            var outVerts = new List<EmittedVert>(spec.Vertices.Count);
            var vertMap = new Dictionary<int, int>(spec.Vertices.Count);
            int oldSlotTriCount = mesh.GetTriangles(slot).Length / 3;
            var oldToNew = new List<int>[oldSlotTriCount];
            int newSlotTriCount = 0;

            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                MeshTopology topo = mesh.GetTopology(sm);
                if (topo != MeshTopology.Triangles)
                {
                    int[] rawIdx = mesh.GetIndices(sm);
                    var remapped = new int[rawIdx.Length];
                    for (int k = 0; k < rawIdx.Length; k++)
                        remapped[k] = MapVert(rawIdx[k], VertexTransformKind.Original, vertMap, outVerts);
                    if (spec.NonTriangleSubmeshIndices == null)
                        spec.NonTriangleSubmeshIndices = new Dictionary<int, int[]>();
                    spec.NonTriangleSubmeshIndices[sm] = remapped;
                    continue;
                }
                int[] tris = mesh.GetTriangles(sm);
                int triCount = tris.Length / 3;
                for (int t = 0; t < triCount; t++)
                {
                    if (sm == slot && selectedTris[t]) continue;
                    int v0 = MapVert(tris[t * 3], VertexTransformKind.Original, vertMap, outVerts);
                    int v1 = MapVert(tris[t * 3 + 1], VertexTransformKind.Original, vertMap, outVerts);
                    int v2 = MapVert(tris[t * 3 + 2], VertexTransformKind.Original, vertMap, outVerts);
                    if (sm == slot)
                    {
                        var list = oldToNew[t] ?? (oldToNew[t] = new List<int>(1));
                        list.Add(newSlotTriCount++);
                    }
                    outTris.Add(new EmittedTri { Submesh = sm, I0 = v0, I1 = v1, I2 = v2 });
                }
            }

            Mesh newMesh = BuildMeshAsset(source, spec, outVerts, outTris, null, "Deleted", out List<Material> keptMaterials, out string assetPath, recordOrigin: true);
            ApplyMeshAndMaterialsWithUndo(source, newMesh, keptMaterials);
            DispatchMeshEdit(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Delete,
                AvatarRoot = ResolveEventAvatarRoot(source),
                SourceRenderer = source,
                PreviousMesh = mesh,
                NewMesh = newMesh,
                EditedSlot = slot,
                SourceMeshChanged = true,
                PreviousSlotTriCount = oldSlotTriCount,
                NewSlotTriCount = newSlotTriCount,
                OldToNewTriangles = oldToNew,
                OldToNewVertices = BuildOldToNewVertices(spec.Vertices.Count, outVerts),
            });
            Undo.CollapseUndoOperations(group);
            MeshAssetJanitor.AfterOperation();

            int remainTris = totalTrisAll - selCount;
            int linkedPb = CountLinkedPhysBones(source, GetBones(source), CollectAllWeightedBones(newMesh));
            return new MeshOpResult
            {
                Ok = true,
                SavedAssetPath = assetPath,
                LinkedPhysBones = linkedPb,
                Message = MT.F("已刪除 {0} 個三角面，剩餘 {1} 個；骨骼與 {2} 個 PhysBone 綁定保持完整。（可用 Ctrl+Z 復原）", selCount, remainTris, linkedPb),
            };
        }

        public static MeshOpResult DetachSelected(Renderer source, int slot, bool[] selectedTris, bool removeFromOriginal)
        {
            if (!ValidateInputs(source, slot, selectedTris, out Mesh mesh, out int selCount, out string err))
                return Fail(err);

            int totalTrisAll = CountAllTriangles(mesh);
            if (removeFromOriginal && selCount >= totalTrisAll)
                return Fail(MT.T("無法刪除整個網格（請至少保留 1 個未選取的三角面，或直接停用 Renderer）。"));

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Detach Mesh Selection");

            MeshSpec spec = ReadSpec(source, mesh);

            // 1. Build detached mesh (selected triangles only, compacted, submesh 0)
            int[] slotTris = mesh.GetTriangles(slot);
            var detTris = new List<EmittedTri>(selCount);
            var detVerts = new List<EmittedVert>(selCount * 2);
            var detMap = new Dictionary<int, int>(selCount * 2);
            int[] oldToCreatedTris = CreateFilledIntArray(selectedTris.Length, -1);

            for (int t = 0; t < selectedTris.Length; t++)
            {
                if (!selectedTris[t]) continue;
                int v0 = MapVert(slotTris[t * 3], VertexTransformKind.Original, detMap, detVerts);
                int v1 = MapVert(slotTris[t * 3 + 1], VertexTransformKind.Original, detMap, detVerts);
                int v2 = MapVert(slotTris[t * 3 + 2], VertexTransformKind.Original, detMap, detVerts);
                oldToCreatedTris[t] = detTris.Count;
                detTris.Add(new EmittedTri { Submesh = 0, I0 = v0, I1 = v1, I2 = v2 });
            }

            Material slotMat = slot < spec.Materials.Count ? spec.Materials[slot] : null;
            var detSpec = CloneSpecForSingleSubmesh(spec, slotMat);
            Mesh detMesh = BuildMeshAsset(source, detSpec, detVerts, detTris, null, "Detached", out List<Material> detMats, out string detAssetPath);
            GameObject detachedGo = CreateSiblingRendererObject(source, "_Detached", detMesh, detMats, GetBones(source));

            // 2. Optionally remove selected triangles from source renderer
            int remainTris = totalTrisAll;
            Mesh remMesh = null;
            List<int>[] oldToNew = null;
            IReadOnlyList<int>[] oldToNewVerts = null;
            int remSlotTriCount = 0;
            if (removeFromOriginal)
            {
                var remTris = new List<EmittedTri>(totalTrisAll - selCount);
                var remVerts = new List<EmittedVert>(spec.Vertices.Count);
                var remMap = new Dictionary<int, int>(spec.Vertices.Count);
                oldToNew = new List<int>[selectedTris.Length];
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    int[] tris = mesh.GetTriangles(sm);
                    int triCount = tris.Length / 3;
                    for (int t = 0; t < triCount; t++)
                    {
                        if (sm == slot && selectedTris[t]) continue;
                        int v0 = MapVert(tris[t * 3], VertexTransformKind.Original, remMap, remVerts);
                        int v1 = MapVert(tris[t * 3 + 1], VertexTransformKind.Original, remMap, remVerts);
                        int v2 = MapVert(tris[t * 3 + 2], VertexTransformKind.Original, remMap, remVerts);
                        if (sm == slot)
                        {
                            var list = oldToNew[t] ?? (oldToNew[t] = new List<int>(1));
                            list.Add(remSlotTriCount++);
                        }
                        remTris.Add(new EmittedTri { Submesh = sm, I0 = v0, I1 = v1, I2 = v2 });
                    }
                }
                remMesh = BuildMeshAsset(source, spec, remVerts, remTris, null, "Remaining", out List<Material> remMats, out _, recordOrigin: true);
                ApplyMeshAndMaterialsWithUndo(source, remMesh, remMats);
                oldToNewVerts = BuildOldToNewVertices(spec.Vertices.Count, remVerts);
                remainTris = totalTrisAll - selCount;
            }

            DispatchMeshEdit(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Detach,
                AvatarRoot = ResolveEventAvatarRoot(source),
                SourceRenderer = source,
                PreviousMesh = mesh,
                NewMesh = removeFromOriginal ? remMesh : mesh,
                CreatedRenderer = detachedGo.GetComponent<Renderer>(),
                CreatedMesh = detMesh,
                EditedSlot = slot,
                SourceMeshChanged = removeFromOriginal,
                RemovedFromSource = removeFromOriginal,
                IsIndependentDetach = false,
                PreviousSlotTriCount = selectedTris.Length,
                NewSlotTriCount = removeFromOriginal ? remSlotTriCount : selectedTris.Length,
                OldToNewTriangles = oldToNew,
                OldToCreatedTriangles = oldToCreatedTris,
                OldToNewVertices = oldToNewVerts,
                OldToCreatedVertices = BuildOldToCreatedVertices(spec.Vertices.Count, detVerts),
            });
            Undo.CollapseUndoOperations(group);
            MeshAssetJanitor.AfterOperation();

            int linkedPb = CountLinkedPhysBones(source, GetBones(source), CollectAllWeightedBones(detMesh));
            return new MeshOpResult
            {
                Ok = true,
                SavedAssetPath = detAssetPath,
                CreatedObject = detachedGo,
                LinkedPhysBones = linkedPb,
                Message = MT.F("已獨立 {0} 個三角面至「{1}」，原物件保留 {2} 個；骨骼與 {3} 個 PhysBone 連動完整。（可用 Ctrl+Z 復原）",
                    selCount, detachedGo.name, remainTris, linkedPb),
            };
        }

        public static MeshOpResult FlipNormalsSelected(Renderer source, int slot, bool[] selectedTris, bool keepFrontDoubleSided)
        {
            if (!ValidateInputs(source, slot, selectedTris, out Mesh mesh, out int selCount, out string err))
                return Fail(err);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Flip Normals");

            MeshSpec spec = ReadSpec(source, mesh);
            var outTris = new List<EmittedTri>(CountAllTriangles(mesh) + (keepFrontDoubleSided ? selCount : 0));
            var outVerts = new List<EmittedVert>(spec.Vertices.Count + selCount * 3);
            var origVertMap = new Dictionary<int, int>(spec.Vertices.Count);
            var flipVertMap = new Dictionary<int, int>(selCount * 2);
            var oldToNew = new List<int>[selectedTris.Length];
            int newSlotTriCount = 0;

            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                int[] tris = mesh.GetTriangles(sm);
                int triCount = tris.Length / 3;
                for (int t = 0; t < triCount; t++)
                {
                    bool isSel = sm == slot && selectedTris[t];
                    int raw0 = tris[t * 3], raw1 = tris[t * 3 + 1], raw2 = tris[t * 3 + 2];
                    if (!isSel || keepFrontDoubleSided)
                    {
                        int v0 = MapVert(raw0, VertexTransformKind.Original, origVertMap, outVerts);
                        int v1 = MapVert(raw1, VertexTransformKind.Original, origVertMap, outVerts);
                        int v2 = MapVert(raw2, VertexTransformKind.Original, origVertMap, outVerts);
                        if (sm == slot)
                        {
                            var list = oldToNew[t] ?? (oldToNew[t] = new List<int>(keepFrontDoubleSided ? 2 : 1));
                            list.Add(newSlotTriCount++);
                        }
                        outTris.Add(new EmittedTri { Submesh = sm, I0 = v0, I1 = v1, I2 = v2 });
                    }
                    if (isSel)
                    {
                        // Separate duplicated boundary vertices with FlipNormal so unselected neighbors stay untouched.
                        int f0 = MapVert(raw0, VertexTransformKind.FlipNormal, flipVertMap, outVerts);
                        int f1 = MapVert(raw1, VertexTransformKind.FlipNormal, flipVertMap, outVerts);
                        int f2 = MapVert(raw2, VertexTransformKind.FlipNormal, flipVertMap, outVerts);
                        if (sm == slot)
                        {
                            var list = oldToNew[t] ?? (oldToNew[t] = new List<int>(1));
                            list.Add(newSlotTriCount++);
                        }
                        outTris.Add(new EmittedTri { Submesh = sm, I0 = f0, I1 = f2, I2 = f1 });
                    }
                }
            }

            Mesh newMesh = BuildMeshAsset(source, spec, outVerts, outTris, null, "Flipped", out List<Material> keptMaterials, out string assetPath, recordOrigin: true);
            ApplyMeshAndMaterialsWithUndo(source, newMesh, keptMaterials);
            DispatchMeshEdit(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Flip,
                AvatarRoot = ResolveEventAvatarRoot(source),
                SourceRenderer = source,
                PreviousMesh = mesh,
                NewMesh = newMesh,
                EditedSlot = slot,
                SourceMeshChanged = true,
                IsDoubleSided = keepFrontDoubleSided,
                PreviousSlotTriCount = selectedTris.Length,
                NewSlotTriCount = newSlotTriCount,
                OldToNewTriangles = oldToNew,
                OldToNewVertices = BuildOldToNewVertices(spec.Vertices.Count, outVerts),
            });
            Undo.CollapseUndoOperations(group);
            MeshAssetJanitor.AfterOperation();

            int linkedPb = CountLinkedPhysBones(source, GetBones(source), CollectAllWeightedBones(newMesh));
            string modeStr = MT.T(keepFrontDoubleSided ? "雙面模式" : "單面翻轉");
            return new MeshOpResult
            {
                Ok = true,
                SavedAssetPath = assetPath,
                LinkedPhysBones = linkedPb,
                Message = MT.F("已翻轉 {0} 個三角面法線（邊界頂點已自動拆離、{1}；骨骼／形態鍵／{2} 個 PhysBone 完整保留）。",
                    selCount, modeStr, linkedPb),
            };
        }

        public static MeshOpResult FlipUpsideDownSelected(Renderer source, int slot, bool[] selectedTris)
        {
            if (!ValidateInputs(source, slot, selectedTris, out Mesh mesh, out int selCount, out string err))
                return Fail(err);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Flip Upside Down");

            MeshSpec spec = ReadSpec(source, mesh);
            int[] slotTris = mesh.GetTriangles(slot);

            // Pivot: centre of the selected vertices' bounds (mesh space).
            bool any = false;
            Bounds b = new Bounds();
            for (int t = 0; t < selectedTris.Length; t++)
            {
                if (!selectedTris[t]) continue;
                for (int k = 0; k < 3; k++)
                {
                    Vector3 p = spec.Vertices[slotTris[t * 3 + k]];
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }

            // Half turn around the avatar's forward axis through the pivot, so the part stays facing the same way.
            Transform avatarRoot = MacaronCore.FindAvatarRoot(source.transform);
            if (avatarRoot == null) avatarRoot = source.transform.root;
            Vector3 pivotWS = source.transform.localToWorldMatrix.MultiplyPoint3x4(b.center);
            Matrix4x4 rotateWS = Matrix4x4.Translate(pivotWS)
                * Matrix4x4.Rotate(Quaternion.AngleAxis(180f, avatarRoot.forward))
                * Matrix4x4.Translate(-pivotWS);
            spec.RotateLocalMatrix = source.transform.worldToLocalMatrix * rotateWS * source.transform.localToWorldMatrix;

            // Selected triangles get their own rotated vertex copies, so shared seams with unselected faces stay put.
            var outTris = new List<EmittedTri>(CountAllTriangles(mesh));
            var outVerts = new List<EmittedVert>(spec.Vertices.Count);
            var origMap = new Dictionary<int, int>(spec.Vertices.Count);
            var rotMap = new Dictionary<int, int>(selCount * 2);
            var oldToNew = new List<int>[selectedTris.Length];
            int newSlotTriCount = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                int[] tris = mesh.GetTriangles(sm);
                int triCount = tris.Length / 3;
                for (int t = 0; t < triCount; t++)
                {
                    bool sel = sm == slot && selectedTris[t];
                    VertexTransformKind kind = sel ? VertexTransformKind.Rotate : VertexTransformKind.Original;
                    Dictionary<int, int> map = sel ? rotMap : origMap;
                    int v0 = MapVert(tris[t * 3], kind, map, outVerts);
                    int v1 = MapVert(tris[t * 3 + 1], kind, map, outVerts);
                    int v2 = MapVert(tris[t * 3 + 2], kind, map, outVerts);
                    if (sm == slot)
                    {
                        var list = oldToNew[t] ?? (oldToNew[t] = new List<int>(1));
                        list.Add(newSlotTriCount++);
                    }
                    outTris.Add(new EmittedTri { Submesh = sm, I0 = v0, I1 = v1, I2 = v2 });
                }
            }

            Mesh flipped = BuildMeshAsset(source, spec, outVerts, outTris, null, "Flipped", out List<Material> mats, out string assetPath, recordOrigin: true);
            ApplyMeshAndMaterialsWithUndo(source, flipped, mats);
            if (source is SkinnedMeshRenderer flippedSmr) GrowLocalBounds(flippedSmr);
            DispatchMeshEdit(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Flip,
                AvatarRoot = avatarRoot,
                SourceRenderer = source,
                PreviousMesh = mesh,
                NewMesh = flipped,
                EditedSlot = slot,
                SourceMeshChanged = true,
                IsUpsideDown = true,
                PreviousSlotTriCount = selectedTris.Length,
                NewSlotTriCount = newSlotTriCount,
                OldToNewTriangles = oldToNew,
                OldToNewVertices = BuildOldToNewVertices(spec.Vertices.Count, outVerts),
            });
            Undo.CollapseUndoOperations(group);
            MeshAssetJanitor.AfterOperation();

            return new MeshOpResult
            {
                Ok = true,
                SavedAssetPath = assetPath,
                Message = MT.F("已將 {0} 個三角面原地上下翻轉 180°。（可用 Ctrl+Z 復原）", selCount),
            };
        }

        public static MeshOpResult DetachIndependent(Renderer source, int slot, bool[] selectedTris, bool removeFromOriginal)
        {
            if (!ValidateInputs(source, slot, selectedTris, out Mesh mesh, out int selCount, out string err))
                return Fail(err);
            var srcSmr = source as SkinnedMeshRenderer;
            if (srcSmr == null || srcSmr.bones == null || srcSmr.bones.Length == 0)
                return Fail(MT.T("完全獨立只支援有骨骼的 SkinnedMeshRenderer。"));
            // Only a real avatar (VRC Avatar Descriptor): MA Merge Armature needs one, and the scene root is no avatar.
            Transform avatarRoot = FindDescriptorRoot(source.transform);
            if (avatarRoot == null)
                return Fail(MT.T("找不到角色根物件（VRC Avatar Descriptor），無法建立獨立骨架。"));

            int totalTrisAll = CountAllTriangles(mesh);
            if (removeFromOriginal && selCount >= totalTrisAll)
                return Fail(MT.T("無法刪除整個網格（請至少保留 1 個未選取的三角面，或直接停用 Renderer）。"));

            MeshSpec spec = ReadSpec(source, mesh);
            Transform[] bones = spec.Bones;

            // 1. Selected triangles only.
            int[] slotTris = mesh.GetTriangles(slot);
            var detTris = new List<EmittedTri>(selCount);
            var detVerts = new List<EmittedVert>(selCount * 2);
            var detMap = new Dictionary<int, int>(selCount * 2);
            int[] oldToCreatedTris = CreateFilledIntArray(selectedTris.Length, -1);
            for (int t = 0; t < selectedTris.Length; t++)
            {
                if (!selectedTris[t]) continue;
                int v0 = MapVert(slotTris[t * 3], VertexTransformKind.Original, detMap, detVerts);
                int v1 = MapVert(slotTris[t * 3 + 1], VertexTransformKind.Original, detMap, detVerts);
                int v2 = MapVert(slotTris[t * 3 + 2], VertexTransformKind.Original, detMap, detVerts);
                oldToCreatedTris[t] = detTris.Count;
                detTris.Add(new EmittedTri { Submesh = 0, I0 = v0, I1 = v1, I2 = v2 });
            }

            // 2. Bones the selection is actually weighted to.
            var usedIdx = new SortedSet<int>();
            if (spec.BonesPerVertex != null && spec.BoneWeights != null)
            {
                var start = new int[spec.Vertices.Count];
                int cursor = 0;
                for (int v = 0; v < start.Length; v++) { start[v] = cursor; cursor += spec.BonesPerVertex[v]; }
                foreach (int v in detMap.Keys)
                {
                    for (int k = 0; k < spec.BonesPerVertex[v]; k++)
                    {
                        BoneWeight1 bw = spec.BoneWeights[start[v] + k];
                        if (bw.weight > 0f && (uint)bw.boneIndex < (uint)bones.Length && bones[bw.boneIndex] != null) usedIdx.Add(bw.boneIndex);
                    }
                }
            }
            if (usedIdx.Count == 0)
                return Fail(MT.T("選取的面沒有骨骼權重，無法建立獨立骨架；請改用「獨立為新物件」。"));

            // 3. Kept bones: weighted bones plus every ancestor up to the avatar root (the main skeleton path).
            // Step 7 adds the ends of PhysBone chains.
            var keep = new HashSet<Transform>();
            Action<Transform> keepChain = tf =>
            {
                for (Transform c = tf; c != null && c != avatarRoot && c.IsChildOf(avatarRoot); c = c.parent) keep.Add(c);
            };
            foreach (int i in usedIdx) keepChain(bones[i]);
            if (srcSmr.rootBone != null) keepChain(srcSmr.rootBone);
            if (keep.Count == 0)
                return Fail(MT.T("骨骼不在角色底下，無法建立獨立骨架。"));

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Detach Independent");

            // 4. Container + copied skeleton (same names and world poses, so the original bindposes stay valid).
            var container = new GameObject(source.gameObject.name + "_Independent");
            Undo.RegisterCreatedObjectUndo(container, "lilMCR Detach Independent");
            Undo.SetTransformParent(container.transform, source.transform.parent, false, "lilMCR Detach Independent");
            Undo.SetSiblingIndex(container.transform, source.transform.GetSiblingIndex() + 1, "lilMCR Detach Independent");
            container.layer = source.gameObject.layer;

            var ordered = new List<Transform>(keep);
            ordered.Sort((x, y) => Depth(x).CompareTo(Depth(y)));
            var map = new Dictionary<Transform, Transform>();
            var tops = new List<Transform>();
            foreach (Transform srcTf in ordered)
            {
                var copy = new GameObject(srcTf.name);
                Undo.RegisterCreatedObjectUndo(copy, "lilMCR Detach Independent");
                copy.layer = srcTf.gameObject.layer;
                if (map.TryGetValue(srcTf.parent, out Transform parentCopy))
                {
                    copy.transform.SetParent(parentCopy, false);
                    copy.transform.localPosition = srcTf.localPosition;
                    copy.transform.localRotation = srcTf.localRotation;
                    copy.transform.localScale = srcTf.localScale;
                }
                else
                {
                    copy.transform.SetParent(container.transform, false);
                    copy.transform.SetPositionAndRotation(srcTf.position, srcTf.rotation);
                    Vector3 ps = container.transform.lossyScale, ls = srcTf.lossyScale;
                    copy.transform.localScale = new Vector3(
                        Mathf.Abs(ps.x) > 1e-8f ? ls.x / ps.x : ls.x,
                        Mathf.Abs(ps.y) > 1e-8f ? ls.y / ps.y : ls.y,
                        Mathf.Abs(ps.z) > 1e-8f ? ls.z / ps.z : ls.z);
                    tops.Add(srcTf);
                }
                map.Add(srcTf, copy.transform);
            }

            // 5. Compact bone list: only the weighted bones, pointing at the copies.
            var newBones = new List<Transform>(usedIdx.Count);
            var newBind = new List<Matrix4x4>(usedIdx.Count);
            var remap = new Dictionary<int, int>(usedIdx.Count);
            foreach (int i in usedIdx)
            {
                remap.Add(i, newBones.Count);
                newBones.Add(map.TryGetValue(bones[i], out Transform c) ? c : bones[i]);
                newBind.Add(i < spec.Bindposes.Length ? spec.Bindposes[i] : Matrix4x4.identity);
            }

            Material slotMat = slot < spec.Materials.Count ? spec.Materials[slot] : null;
            MeshSpec detSpec = CloneSpecForSingleSubmesh(spec, slotMat);
            detSpec.Bones = newBones.ToArray();
            detSpec.Bindposes = newBind.ToArray();
            detSpec.BoneIndexRemap = remap;
            Mesh detMesh = BuildMeshAsset(source, detSpec, detVerts, detTris, null, "Independent", out List<Material> detMats, out string detAssetPath);
            GameObject meshGo = CreateSiblingRendererObject(source, string.Empty, detMesh, detMats, detSpec.Bones);
            Undo.SetTransformParent(meshGo.transform, container.transform, false, "lilMCR Detach Independent");
            Undo.SetSiblingIndex(meshGo.transform, 0, "lilMCR Detach Independent");
            var dstSmr = meshGo.GetComponent<SkinnedMeshRenderer>();
            if (dstSmr != null)
            {
                Undo.RecordObject(dstSmr, "lilMCR Detach Independent");
                // Without a root bone the bounds belong to the renderer itself: the copy stays without one too.
                if (srcSmr.rootBone != null && map.TryGetValue(srcSmr.rootBone, out Transform rb)) dstSmr.rootBone = rb;
                if (srcSmr.probeAnchor != null && map.TryGetValue(srcSmr.probeAnchor, out Transform pa)) dstSmr.probeAnchor = pa;
                dstSmr.localBounds = srcSmr.localBounds;
            }

            // 6. Merge the copied skeleton back into the avatar at build time (Modular Avatar), when installed.
            bool merged = AddMergeArmature(avatarRoot, tops, map);

            // 7. Copy the PhysBones that drive kept (non-humanoid) bones onto the copies.
            int copiedPb = CopyPhysBonesToIndependent(avatarRoot, container.transform, map);

            // 8. Optionally remove the selection from the source renderer.
            int remainTris = totalTrisAll;
            Mesh remMesh = null;
            List<int>[] oldToNew = null;
            IReadOnlyList<int>[] oldToNewVerts = null;
            int remSlotTriCount = 0;
            if (removeFromOriginal)
            {
                var remTris = new List<EmittedTri>(totalTrisAll - selCount);
                var remVerts = new List<EmittedVert>(spec.Vertices.Count);
                var remMap = new Dictionary<int, int>(spec.Vertices.Count);
                oldToNew = new List<int>[selectedTris.Length];
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    int[] tris = mesh.GetTriangles(sm);
                    int triCount = tris.Length / 3;
                    for (int t = 0; t < triCount; t++)
                    {
                        if (sm == slot && selectedTris[t]) continue;
                        int v0 = MapVert(tris[t * 3], VertexTransformKind.Original, remMap, remVerts);
                        int v1 = MapVert(tris[t * 3 + 1], VertexTransformKind.Original, remMap, remVerts);
                        int v2 = MapVert(tris[t * 3 + 2], VertexTransformKind.Original, remMap, remVerts);
                        if (sm == slot)
                        {
                            var list = oldToNew[t] ?? (oldToNew[t] = new List<int>(1));
                            list.Add(remSlotTriCount++);
                        }
                        remTris.Add(new EmittedTri { Submesh = sm, I0 = v0, I1 = v1, I2 = v2 });
                    }
                }
                remMesh = BuildMeshAsset(source, spec, remVerts, remTris, null, "Remaining", out List<Material> remMats, out _, recordOrigin: true);
                ApplyMeshAndMaterialsWithUndo(source, remMesh, remMats);
                oldToNewVerts = BuildOldToNewVertices(spec.Vertices.Count, remVerts);
                remainTris = totalTrisAll - selCount;
            }

            DispatchMeshEdit(new MacaronMeshEditEvent
            {
                Operation = MacaronMeshEditOperation.Detach,
                AvatarRoot = avatarRoot,
                SourceRenderer = source,
                PreviousMesh = mesh,
                NewMesh = removeFromOriginal ? remMesh : mesh,
                CreatedRenderer = dstSmr,
                CreatedMesh = detMesh,
                EditedSlot = slot,
                SourceMeshChanged = removeFromOriginal,
                RemovedFromSource = removeFromOriginal,
                IsIndependentDetach = true,
                PreviousSlotTriCount = selectedTris.Length,
                NewSlotTriCount = removeFromOriginal ? remSlotTriCount : selectedTris.Length,
                OldToNewTriangles = oldToNew,
                OldToCreatedTriangles = oldToCreatedTris,
                OldToNewVertices = oldToNewVerts,
                OldToCreatedVertices = BuildOldToCreatedVertices(spec.Vertices.Count, detVerts),
            });
            Undo.CollapseUndoOperations(group);
            MeshAssetJanitor.AfterOperation();

            string msg = merged
                ? MT.F("已將 {0} 個三角面完全獨立至「{1}」：複製 {2} 根骨骼、{3} 個 PhysBone，並以 MA Merge Armature 在建置時合併回角色骨架。原物件保留 {4} 個三角面。（可用 Ctrl+Z 復原）",
                    selCount, container.name, map.Count, copiedPb, remainTris)
                : MT.F("已將 {0} 個三角面完全獨立至「{1}」：複製 {2} 根骨骼、{3} 個 PhysBone。未安裝 Modular Avatar，新骨架不會跟著角色動作。原物件保留 {4} 個三角面。（可用 Ctrl+Z 復原）",
                    selCount, container.name, map.Count, copiedPb, remainTris);
            return new MeshOpResult
            {
                Ok = true,
                SavedAssetPath = detAssetPath,
                CreatedObject = container,
                CopiedBones = map.Count,
                CopiedPhysBones = copiedPb,
                Message = msg,
            };
        }

        private static Transform FindDescriptorRoot(Transform t)
        {
            for (Transform cur = t; cur != null; cur = cur.parent)
                foreach (Component c in cur.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") return cur;
            return null;
        }

        private static int Depth(Transform t)
        {
            int d = 0;
            for (Transform c = t; c != null; c = c.parent) d++;
            return d;
        }

        private static string RelativePath(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (Transform c = t; c != null && c != root; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        // Modular Avatar is optional: looked up by name so the Mesh Editor still compiles without it.
        private static bool AddMergeArmature(Transform avatarRoot, List<Transform> tops, Dictionary<Transform, Transform> map)
        {
            Type maType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                maType = asm.GetType("nadena.dev.modular_avatar.core.ModularAvatarMergeArmature", false);
                if (maType != null) break;
            }
            if (maType == null) return false;
            // A kept bone that an outfit merges into the avatar needs its own component too. Modular Avatar then takes the
            // copy first; otherwise the original may have left its parent before the copy looks for it there.
            var targets = new List<Transform>(tops);
            foreach (Transform kept in map.Keys)
                if (kept.GetComponent(maType) != null && !tops.Contains(kept)) targets.Add(kept);
            foreach (Transform top in targets)
            {
                Component c = Undo.AddComponent(map[top].gameObject, maType);
                var so = new SerializedObject(c);
                SerializedProperty path = so.FindProperty("mergeTarget.referencePath");
                if (path != null) path.stringValue = RelativePath(avatarRoot, top);
                SerializedProperty target = so.FindProperty("mergeTarget.targetObject");
                if (target != null) target.objectReferenceValue = top.gameObject;
                so.ApplyModifiedProperties();
            }
            return true;
        }

#if LILMCR_VRCSDK_AVATARS
        private static bool MayBeMoved(Transform bone)
        {
            foreach (Component c in bone.GetComponents<Component>())
                if (c != null && !(c is Transform || c is VRCPhysBoneBase || c is VRCPhysBoneColliderBase || c is ContactBase || c is Renderer || c is MeshFilter)) return true;
            return false;
        }

        // A PhysBone turns a bone towards its children: without any the bone is stiff, with fewer it may turn differently.
        // Creates the children the copied chain lacks (they carry no weights, so nothing else copies them). Branches
        // beside a copied one get their first bone only.
        private static void CompletePhysBoneChain(
            VRCPhysBone pb, Transform src, Transform dst, HashSet<Transform> pbRoots, Dictionary<Transform, Transform> map,
            Func<Transform, bool> isCopy, Func<Transform, Transform, Transform> create)
        {
            var children = new List<Transform>();
            bool ends = true;
            foreach (Transform child in src)
            {
                if (pb.ignoreTransforms != null && pb.ignoreTransforms.Contains(child)) continue;
                if (pb.ignoreOtherPhysBones && pbRoots.Contains(child)) continue;
                children.Add(child);
                if (map.ContainsKey(child)) ends = false;
            }
            foreach (Transform child in children)
            {
                bool known = map.TryGetValue(child, out Transform copy);
                if (!known)
                {
                    if (!isCopy(dst)) continue;
                    copy = create(child, dst);
                }
                if (known || ends) CompletePhysBoneChain(pb, child, copy, pbRoots, map, isCopy, create);
                // Multi Child Type "First" depends on the order.
                if (copy.parent == dst && isCopy(copy)) copy.SetAsLastSibling();
            }
        }
#endif

        private static int CopyPhysBonesToIndependent(Transform avatarRoot, Transform container, Dictionary<Transform, Transform> map)
        {
#if LILMCR_VRCSDK_AVATARS
            // Humanoid bones are merged into the avatar's own bones, so a PhysBone rooted there must not be duplicated.
            var humanoid = new HashSet<Transform>();
            var animator = avatarRoot.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
            {
                for (int h = 0; h < (int)HumanBodyBones.LastBone; h++)
                {
                    Transform hb = animator.GetBoneTransform((HumanBodyBones)h);
                    if (hb != null) humanoid.Add(hb);
                }
            }

            var chains = new List<(VRCPhysBone pb, Transform src, Transform dst)>();
            var pbRoots = new HashSet<Transform>();
            foreach (VRCPhysBone srcPb in avatarRoot.GetComponentsInChildren<VRCPhysBone>(true))
            {
                if (srcPb == null || srcPb.transform.IsChildOf(container)) continue;
                Transform srcRoot = srcPb.rootTransform != null ? srcPb.rootTransform : srcPb.transform;
                pbRoots.Add(srcRoot);
                if (!humanoid.Contains(srcRoot) && map.TryGetValue(srcRoot, out Transform dstRoot)) chains.Add((srcPb, srcRoot, dstRoot));
            }

            int copied = 0;
            foreach (var (srcPb, srcRoot, dstRoot) in chains)
            {
                // Modular Avatar joins bones of the same name with the originals and drops the PhysBone of the copy.
                // Another name keeps the copied chain apart. Where something else moves the original bones (animation,
                // a constraint, a component of another tool) the copy has to stay joined, or it would not follow.
                bool ownChain = dstRoot.parent != container && !srcPb.isAnimated;
                foreach (Transform h in humanoid) if (h.IsChildOf(srcRoot)) ownChain = false;
                foreach (Transform kept in map.Keys) if (ownChain && kept.IsChildOf(srcRoot) && MayBeMoved(kept)) ownChain = false;
                if (ownChain)
                {
                    if (dstRoot.name == srcRoot.name) dstRoot.name = srcRoot.name + "_Independent";
                    CompletePhysBoneChain(srcPb, srcRoot, dstRoot, pbRoots, map, _ => true, (src, parent) =>
                    {
                        var end = new GameObject(src.name);
                        Undo.RegisterCreatedObjectUndo(end, "lilMCR Detach Independent");
                        end.layer = src.gameObject.layer;
                        end.transform.SetParent(parent, false);
                        end.transform.localPosition = src.localPosition;
                        end.transform.localRotation = src.localRotation;
                        end.transform.localScale = src.localScale;
                        map.Add(src, end.transform);
                        return end.transform;
                    });
                }

                VRCPhysBone dstPb;
                if (srcPb.transform == srcRoot)
                {
                    dstPb = Undo.AddComponent<VRCPhysBone>(dstRoot.gameObject);
                }
                else
                {
                    var holder = new GameObject(srcPb.gameObject.name);
                    Undo.RegisterCreatedObjectUndo(holder, "lilMCR Detach Independent");
                    holder.transform.SetParent(container, false);
                    holder.transform.SetPositionAndRotation(srcPb.transform.position, srcPb.transform.rotation);
                    dstPb = Undo.AddComponent<VRCPhysBone>(holder);
                }
                EditorUtility.CopySerialized(srcPb, dstPb);
                dstPb.rootTransform = dstRoot;
                // Two PhysBones must not drive the same animator parameter; the copy starts without one.
                dstPb.parameter = string.Empty;
                if (dstPb.ignoreTransforms != null && dstPb.ignoreTransforms.Count > 0)
                {
                    var nextIgnore = new List<Transform>(dstPb.ignoreTransforms.Count);
                    foreach (Transform ig in dstPb.ignoreTransforms)
                        if (ig != null && map.TryGetValue(ig, out Transform mig)) nextIgnore.Add(mig);   // bones not copied do not exist here
                    dstPb.ignoreTransforms = nextIgnore;
                }
                EditorUtility.SetDirty(dstPb);
                copied++;
            }
            return copied;
#else
            return 0;
#endif
        }

        public static MeshOpResult MirrorSelected(
            Renderer source,
            int slot,
            bool[] selectedTris,
            bool detachAsNewObject,
            bool autoCloneMissingBonesAndPhysBones)
        {
            if (!ValidateInputs(source, slot, selectedTris, out Mesh mesh, out int selCount, out string err))
                return Fail(err);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Mirror L-R");

            Transform avatarRoot = MacaronCore.FindAvatarRoot(source.transform);
            if (avatarRoot == null) avatarRoot = source.transform.root;

            Matrix4x4 avatarMirrorWS = avatarRoot.localToWorldMatrix
                * Matrix4x4.Scale(new Vector3(-1f, 1f, 1f))
                * avatarRoot.worldToLocalMatrix;
            Matrix4x4 mirrorLocal = source.transform.worldToLocalMatrix
                * avatarMirrorWS
                * source.transform.localToWorldMatrix;

            MeshSpec spec = ReadSpec(source, mesh);
            spec.MirrorLocalMatrix = mirrorLocal;

            // Collect source vertices referenced by selected triangles
            int[] slotTris = mesh.GetTriangles(slot);
            var selectedVertSet = new HashSet<int>();
            for (int t = 0; t < selectedTris.Length; t++)
            {
                if (!selectedTris[t]) continue;
                selectedVertSet.Add(slotTris[t * 3]);
                selectedVertSet.Add(slotTris[t * 3 + 1]);
                selectedVertSet.Add(slotTris[t * 3 + 2]);
            }

            Dictionary<int, int> boneRemap = null;
            int remappedBoneCount = 0;
            int createdBoneCount = 0;
            int mirroredPhysBoneCount = 0;

            var smr = source as SkinnedMeshRenderer;
            if (smr != null && spec.Bones != null && spec.Bones.Length > 0)
            {
                HashSet<int> usedBoneIndices = CollectWeightedBoneIndices(mesh, selectedVertSet);
                var mutableBones = new List<Transform>(spec.Bones);
                var mutableBindposes = new List<Matrix4x4>(spec.Bindposes);
                boneRemap = BuildSymmetryBoneRemap(
                    avatarRoot,
                    source.transform,
                    avatarMirrorWS,
                    usedBoneIndices,
                    mutableBones,
                    mutableBindposes,
                    autoCloneMissingBonesAndPhysBones,
                    out remappedBoneCount,
                    out createdBoneCount,
                    out mirroredPhysBoneCount);
                spec.Bones = mutableBones.ToArray();
                spec.Bindposes = mutableBindposes.ToArray();
            }

            if (detachAsNewObject)
            {
                var mirTris = new List<EmittedTri>(selCount);
                var mirVerts = new List<EmittedVert>(selectedVertSet.Count);
                var mirMap = new Dictionary<int, int>(selectedVertSet.Count);
                int[] oldToCreatedTris = CreateFilledIntArray(selectedTris.Length, -1);
                for (int t = 0; t < selectedTris.Length; t++)
                {
                    if (!selectedTris[t]) continue;
                    int m0 = MapVert(slotTris[t * 3], VertexTransformKind.Mirror, mirMap, mirVerts);
                    int m1 = MapVert(slotTris[t * 3 + 1], VertexTransformKind.Mirror, mirMap, mirVerts);
                    int m2 = MapVert(slotTris[t * 3 + 2], VertexTransformKind.Mirror, mirMap, mirVerts);
                    oldToCreatedTris[t] = mirTris.Count;
                    mirTris.Add(new EmittedTri { Submesh = 0, I0 = m0, I1 = m2, I2 = m1 });
                }

                Material slotMat = slot < spec.Materials.Count ? spec.Materials[slot] : null;
                MeshSpec mirSpec = CloneSpecForSingleSubmesh(spec, slotMat);
                Mesh mirMesh = BuildMeshAsset(source, mirSpec, mirVerts, mirTris, boneRemap, "Mirrored", out List<Material> mirMats, out string assetPath);
                GameObject createdGo = CreateSiblingRendererObject(source, "_Mirrored", mirMesh, mirMats, spec.Bones);
                DispatchMeshEdit(new MacaronMeshEditEvent
                {
                    Operation = MacaronMeshEditOperation.Mirror,
                    AvatarRoot = avatarRoot,
                    SourceRenderer = source,
                    PreviousMesh = mesh,
                    NewMesh = mesh,
                    CreatedRenderer = createdGo.GetComponent<Renderer>(),
                    CreatedMesh = mirMesh,
                    EditedSlot = slot,
                    SourceMeshChanged = false,
                    PreviousSlotTriCount = selectedTris.Length,
                    NewSlotTriCount = selectedTris.Length,
                    OldToCreatedTriangles = oldToCreatedTris,
                    OldToCreatedVertices = BuildOldToCreatedVertices(spec.Vertices.Count, mirVerts),
                });
                Undo.CollapseUndoOperations(group);
                MeshAssetJanitor.AfterOperation();

                return new MeshOpResult
                {
                    Ok = true,
                    SavedAssetPath = assetPath,
                    CreatedObject = createdGo,
                    RemappedBones = remappedBoneCount,
                    CreatedBones = createdBoneCount,
                    MirroredPhysBones = mirroredPhysBoneCount,
                    Message = MT.F("已左右鏡像 {0} 個三角面（對應 {1} 根骨骼、新建 {2} 根對稱骨骼、鏡像 {3} 個 PhysBone）。",
                        selCount, remappedBoneCount, createdBoneCount, mirroredPhysBoneCount),
                };
            }
            else
            {
                // Merge mirrored geometry alongside existing triangles in the same renderer
                var outTris = new List<EmittedTri>(CountAllTriangles(mesh) + selCount);
                var outVerts = new List<EmittedVert>(spec.Vertices.Count + selectedVertSet.Count);
                var origMap = new Dictionary<int, int>(spec.Vertices.Count);
                var mirMap = new Dictionary<int, int>(selectedVertSet.Count);
                var oldToNew = new List<int>[selectedTris.Length];
                int newSlotTriCount = 0;

                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    int[] tris = mesh.GetTriangles(sm);
                    int triCount = tris.Length / 3;
                    for (int t = 0; t < triCount; t++)
                    {
                        int v0 = MapVert(tris[t * 3], VertexTransformKind.Original, origMap, outVerts);
                        int v1 = MapVert(tris[t * 3 + 1], VertexTransformKind.Original, origMap, outVerts);
                        int v2 = MapVert(tris[t * 3 + 2], VertexTransformKind.Original, origMap, outVerts);
                        if (sm == slot)
                        {
                            var list = oldToNew[t] ?? (oldToNew[t] = new List<int>(selectedTris[t] ? 2 : 1));
                            list.Add(newSlotTriCount++);
                        }
                        outTris.Add(new EmittedTri { Submesh = sm, I0 = v0, I1 = v1, I2 = v2 });
                        if (sm == slot && selectedTris[t])
                        {
                            int m0 = MapVert(tris[t * 3], VertexTransformKind.Mirror, mirMap, outVerts);
                            int m1 = MapVert(tris[t * 3 + 1], VertexTransformKind.Mirror, mirMap, outVerts);
                            int m2 = MapVert(tris[t * 3 + 2], VertexTransformKind.Mirror, mirMap, outVerts);
                            oldToNew[t].Add(newSlotTriCount++);
                            outTris.Add(new EmittedTri { Submesh = sm, I0 = m0, I1 = m2, I2 = m1 });
                        }
                    }
                }

                Mesh mergedMesh = BuildMeshAsset(source, spec, outVerts, outTris, boneRemap, "MirroredMerged", out List<Material> keptMats, out string assetPath, recordOrigin: true);
                if (smr != null)
                {
                    Undo.RecordObject(smr, "lilMCR Mirror L-R");
                    smr.bones = spec.Bones;
                }
                ApplyMeshAndMaterialsWithUndo(source, mergedMesh, keptMats);
                if (smr != null) GrowLocalBounds(smr);
                DispatchMeshEdit(new MacaronMeshEditEvent
                {
                    Operation = MacaronMeshEditOperation.Mirror,
                    AvatarRoot = avatarRoot,
                    SourceRenderer = source,
                    PreviousMesh = mesh,
                    NewMesh = mergedMesh,
                    EditedSlot = slot,
                    SourceMeshChanged = true,
                    PreviousSlotTriCount = selectedTris.Length,
                    NewSlotTriCount = newSlotTriCount,
                    OldToNewTriangles = oldToNew,
                    OldToNewVertices = BuildOldToNewVertices(spec.Vertices.Count, outVerts),
                });
                Undo.CollapseUndoOperations(group);
                MeshAssetJanitor.AfterOperation();

                return new MeshOpResult
                {
                    Ok = true,
                    SavedAssetPath = assetPath,
                    RemappedBones = remappedBoneCount,
                    CreatedBones = createdBoneCount,
                    MirroredPhysBones = mirroredPhysBoneCount,
                    Message = MT.F("已左右鏡像 {0} 個三角面（對應 {1} 根骨骼、新建 {2} 根對稱骨骼、鏡像 {3} 個 PhysBone）。",
                        selCount, remappedBoneCount, createdBoneCount, mirroredPhysBoneCount),
                };
            }
        }

        //------------------------------------------------------------------------------------------
        // Mesh Spec Reading & Compacted Output Builder

        private static bool ValidateInputs(Renderer source, int slot, bool[] selectedTris, out Mesh mesh, out int selCount, out string error, bool allowMixedTopology = false)
        {
            mesh = source != null ? GetSharedMesh(source) : null;
            selCount = 0;
            error = null;
            if (source == null || mesh == null) { error = MT.T("找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。"); return false; }
            if (slot < 0 || slot >= mesh.subMeshCount) { error = MT.T("材質槽沒有對應的 Submesh。"); return false; }
            if (mesh.GetTopology(slot) != MeshTopology.Triangles) { error = MT.T("所選 Submesh 不是三角形拓撲，無法執行此操作。"); return false; }
            if (!allowMixedTopology)
            {
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    if (mesh.GetTopology(sm) != MeshTopology.Triangles)
                    {
                        error = MT.T("此網格包含非三角形（Lines/Points/Quads）Submesh；為避免損壞未編輯拓撲，此操作不支援混合拓撲網格。");
                        return false;
                    }
                }
            }
            if (selectedTris == null || selectedTris.Length == 0) { error = MT.T("此槽沒有三角面或尚未載入。"); return false; }
            if (selectedTris.Length != (int)(mesh.GetIndexCount(slot) / 3)) { error = MT.T("選取資料與目前的網格不一致（網格可能已在視窗外被更換），請重新選取。"); return false; }
            for (int i = 0; i < selectedTris.Length; i++) if (selectedTris[i]) selCount++;
            if (selCount == 0) { error = MT.T("目前未選取任何三角面。"); return false; }
            return true;
        }

        private static MeshOpResult Fail(string msg)
        {
            return new MeshOpResult { Ok = false, Message = msg };
        }

        private static int CountAllTriangles(Mesh mesh)
        {
            int total = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                if (mesh.GetTopology(sm) != MeshTopology.Triangles) continue;
                int[] tris = mesh.GetTriangles(sm);
                if (tris != null) total += tris.Length / 3;
            }
            return total;
        }

        private static int MapVert(int srcIdx, VertexTransformKind kind, Dictionary<int, int> map, List<EmittedVert> verts)
        {
            if (map.TryGetValue(srcIdx, out int existing)) return existing;
            int idx = verts.Count;
            verts.Add(new EmittedVert { SourceVertIndex = srcIdx, Kind = kind });
            map.Add(srcIdx, idx);
            return idx;
        }

        private static Transform[] GetBones(Renderer r)
        {
            return r is SkinnedMeshRenderer smr ? smr.bones : null;
        }

        private static MeshSpec ReadSpec(Renderer source, Mesh mesh)
        {
            var spec = new MeshSpec { SourceMesh = mesh };
            mesh.GetVertices(spec.Vertices);
            mesh.GetNormals(spec.Normals);
            spec.HasNormals = spec.Normals.Count == spec.Vertices.Count;
            mesh.GetTangents(spec.Tangents);
            spec.HasTangents = spec.Tangents.Count == spec.Vertices.Count;
            // Keep float / HDR vertex colors as floats; only 8-bit colors go through Color32.
            spec.FloatColors = mesh.HasVertexAttribute(VertexAttribute.Color)
                && mesh.GetVertexAttributeFormat(VertexAttribute.Color) != VertexAttributeFormat.UNorm8;
            if (spec.FloatColors)
            {
                mesh.GetColors(spec.ColorsF);
                spec.HasColors = spec.ColorsF.Count == spec.Vertices.Count;
            }
            else
            {
                mesh.GetColors(spec.Colors);
                spec.HasColors = spec.Colors.Count == spec.Vertices.Count;
            }

            for (int ch = 0; ch < 8; ch++)
            {
                VertexAttribute attr = VertexAttribute.TexCoord0 + ch;
                if (!mesh.HasVertexAttribute(attr)) continue;
                int dim = Mathf.Clamp(mesh.GetVertexAttributeDimension(attr), 2, 4);
                spec.UvDims[ch] = dim;
                var list = new List<Vector4>(spec.Vertices.Count);
                mesh.GetUVs(ch, list);
                if (list.Count == spec.Vertices.Count) spec.Uvs[ch] = list;
                else spec.UvDims[ch] = 0;
            }

            if (source is SkinnedMeshRenderer smr)
            {
                spec.Bones = smr.bones != null ? (Transform[])smr.bones.Clone() : Array.Empty<Transform>();
                Matrix4x4[] bp = mesh.bindposes;
                if (bp != null && bp.Length == spec.Bones.Length)
                {
                    spec.Bindposes = (Matrix4x4[])bp.Clone();
                }
                else
                {
                    spec.Bindposes = new Matrix4x4[spec.Bones.Length];
                    for (int i = 0; i < spec.Bones.Length; i++)
                        spec.Bindposes[i] = spec.Bones[i] != null ? spec.Bones[i].worldToLocalMatrix * source.transform.localToWorldMatrix : Matrix4x4.identity;
                }

                NativeArray<byte> counts = mesh.GetBonesPerVertex();
                NativeArray<BoneWeight1> weights = mesh.GetAllBoneWeights();
                // Mesh owns these views; copy the data before editing the mesh.
                if (counts.IsCreated && counts.Length == spec.Vertices.Count && weights.IsCreated)
                {
                    spec.BonesPerVertex = counts.ToArray();
                    spec.BoneWeights = weights.ToArray();
                }
                else
                {
                    BoneWeight[] bw4 = mesh.boneWeights;
                    if (bw4 != null && bw4.Length == spec.Vertices.Count)
                    {
                        spec.BonesPerVertex = new byte[bw4.Length];
                        var wList = new List<BoneWeight1>(bw4.Length * 4);
                        for (int i = 0; i < bw4.Length; i++)
                        {
                            byte cnt = 0;
                            BoneWeight b = bw4[i];
                            if (b.weight0 > 0f) { wList.Add(new BoneWeight1 { boneIndex = b.boneIndex0, weight = b.weight0 }); cnt++; }
                            if (b.weight1 > 0f) { wList.Add(new BoneWeight1 { boneIndex = b.boneIndex1, weight = b.weight1 }); cnt++; }
                            if (b.weight2 > 0f) { wList.Add(new BoneWeight1 { boneIndex = b.boneIndex2, weight = b.weight2 }); cnt++; }
                            if (b.weight3 > 0f) { wList.Add(new BoneWeight1 { boneIndex = b.boneIndex3, weight = b.weight3 }); cnt++; }
                            if (cnt == 0) { wList.Add(new BoneWeight1 { boneIndex = 0, weight = 0f }); cnt = 1; }
                            spec.BonesPerVertex[i] = cnt;
                        }
                        spec.BoneWeights = wList.ToArray();
                    }
                }
            }

            Material[] mats = source.sharedMaterials;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                MeshTopology topo = mesh.GetTopology(sm);
                spec.SubmeshTopologies.Add(topo);
                spec.Submeshes.Add(topo == MeshTopology.Triangles ? mesh.GetTriangles(sm) : mesh.GetIndices(sm));
                // Unity does not draw a submesh without a slot: such a part stays without one.
                if (mats != null && sm < mats.Length) spec.Materials.Add(MacaronCore.UnwrapPreviewMaterial(mats[sm]));
            }
            // Material slots past the last submesh (extra passes) are kept as they are.
            if (mats != null)
                for (int i = mesh.subMeshCount; i < mats.Length; i++) spec.ExtraMaterials.Add(MacaronCore.UnwrapPreviewMaterial(mats[i]));
            return spec;
        }

        private static MeshSpec CloneSpecForSingleSubmesh(MeshSpec src, Material mat)
        {
            var copy = new MeshSpec
            {
                SourceMesh = src.SourceMesh,
                Vertices = src.Vertices,
                Normals = src.Normals,
                Tangents = src.Tangents,
                Colors = src.Colors,
                ColorsF = src.ColorsF,
                FloatColors = src.FloatColors,
                HasNormals = src.HasNormals,
                HasTangents = src.HasTangents,
                HasColors = src.HasColors,
                UvDims = src.UvDims,
                Uvs = src.Uvs,
                BonesPerVertex = src.BonesPerVertex,
                BoneWeights = src.BoneWeights,
                Bones = src.Bones,
                Bindposes = src.Bindposes,
                MirrorLocalMatrix = src.MirrorLocalMatrix,
                RotateLocalMatrix = src.RotateLocalMatrix,
            };
            copy.Materials.Add(mat);
            return copy;
        }

        // A mesh edited again would otherwise collect one tag per edit, until its path is too long for Windows.
        private static readonly Regex OwnTags = new Regex(@"(_(Deleted|Detached|Independent|Remaining|Flipped|Mirrored|MirroredMerged)( \d+)?)+$");

        private static Mesh BuildMeshAsset(
            Renderer source,
            MeshSpec spec,
            List<EmittedVert> outVerts,
            List<EmittedTri> outTris,
            Dictionary<int, int> mirrorBoneRemap,
            string tag,
            out List<Material> outMaterials,
            out string savedPath,
            bool recordOrigin = false)
        {
            MeshOriginRecord origin = recordOrigin ? CaptureOriginRecord(source, spec.SourceMesh) : null;
            int vc = outVerts.Count;
            var dst = new Mesh
            {
                name = OwnTags.Replace(spec.SourceMesh.name, "") + "_" + tag,
                indexFormat = vc > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
            };

            var verts = new Vector3[vc];
            Vector3[] norms = spec.HasNormals ? new Vector3[vc] : null;
            Vector4[] tans = spec.HasTangents ? new Vector4[vc] : null;
            Color32[] cols = spec.HasColors && !spec.FloatColors ? new Color32[vc] : null;
            Color[] colsF = spec.HasColors && spec.FloatColors ? new Color[vc] : null;
            // A reflection conjugated into a non-uniformly scaled mesh is not orthogonal.
            // Transform normals as covectors; positions and tangent vectors still use the original matrix.
            var mirrorNormals = spec.MirrorLocalMatrix.inverse.transpose;
            var rotateNormals = spec.RotateLocalMatrix.inverse.transpose;

            for (int i = 0; i < vc; i++)
            {
                EmittedVert ev = outVerts[i];
                int s = ev.SourceVertIndex;
                Vector3 p = spec.Vertices[s];
                Vector3 n = spec.HasNormals ? spec.Normals[s] : Vector3.up;
                Vector4 t = spec.HasTangents ? spec.Tangents[s] : new Vector4(1f, 0f, 0f, 1f);

                if (ev.Kind == VertexTransformKind.Mirror)
                {
                    p = spec.MirrorLocalMatrix.MultiplyPoint3x4(p);
                    if (norms != null)
                    {
                        Vector3 mn = mirrorNormals.MultiplyVector(n);
                        float lenSq = mn.sqrMagnitude;
                        n = lenSq > 1e-12f ? mn * (1f / Mathf.Sqrt(lenSq)) : n;
                    }
                    if (tans != null)
                    {
                        Vector3 mt = spec.MirrorLocalMatrix.MultiplyVector(new Vector3(t.x, t.y, t.z));
                        float lenSq = mt.sqrMagnitude;
                        if (lenSq > 1e-12f) mt *= (1f / Mathf.Sqrt(lenSq));
                        t = new Vector4(mt.x, mt.y, mt.z, -t.w);
                    }
                }
                else if (ev.Kind == VertexTransformKind.Rotate)
                {
                    // Proper rotation: handedness and winding stay as they are.
                    // Use inverse-transpose for normals so non-uniform parent scale stays orthogonal to tangents.
                    p = spec.RotateLocalMatrix.MultiplyPoint3x4(p);
                    if (norms != null)
                    {
                        Vector3 rn = rotateNormals.MultiplyVector(n);
                        float lenSq = rn.sqrMagnitude;
                        n = lenSq > 1e-12f ? rn * (1f / Mathf.Sqrt(lenSq)) : n;
                    }
                    if (tans != null)
                    {
                        Vector3 rt = spec.RotateLocalMatrix.MultiplyVector(new Vector3(t.x, t.y, t.z));
                        float lenSq = rt.sqrMagnitude;
                        if (lenSq > 1e-12f) rt *= (1f / Mathf.Sqrt(lenSq));
                        t = new Vector4(rt.x, rt.y, rt.z, t.w);
                    }
                }
                else if (ev.Kind == VertexTransformKind.FlipNormal)
                {
                    if (norms != null) n = -n;
                    if (tans != null) t.w = -t.w;
                }

                verts[i] = p;
                if (norms != null) norms[i] = n;
                if (tans != null) tans[i] = t;
                if (cols != null) cols[i] = spec.Colors[s];
                if (colsF != null) colsF[i] = spec.ColorsF[s];
            }

            dst.vertices = verts;
            if (norms != null) dst.normals = norms;
            if (tans != null) dst.tangents = tans;
            if (cols != null) dst.colors32 = cols;
            if (colsF != null) dst.colors = colsF;

            for (int ch = 0; ch < 8; ch++)
            {
                int dim = spec.UvDims[ch];
                if (dim == 0 || spec.Uvs[ch] == null) continue;
                List<Vector4> srcUv = spec.Uvs[ch];
                if (dim == 2)
                {
                    var u2 = new Vector2[vc];
                    for (int i = 0; i < vc; i++)
                    {
                        Vector4 v = srcUv[outVerts[i].SourceVertIndex];
                        u2[i] = new Vector2(v.x, v.y);
                    }
                    dst.SetUVs(ch, u2);
                }
                else if (dim == 3)
                {
                    var u3 = new Vector3[vc];
                    for (int i = 0; i < vc; i++)
                    {
                        Vector4 v = srcUv[outVerts[i].SourceVertIndex];
                        u3[i] = new Vector3(v.x, v.y, v.z);
                    }
                    dst.SetUVs(ch, u3);
                }
                else
                {
                    var u4 = new Vector4[vc];
                    for (int i = 0; i < vc; i++) u4[i] = srcUv[outVerts[i].SourceVertIndex];
                    dst.SetUVs(ch, u4);
                }
            }

            // Keep every source submesh, even one left with 0 indices, so later material slots do not shift
            // (slot animations and per-slot settings stay valid).
            int maxSm = 0;
            for (int i = 0; i < outTris.Count; i++) if (outTris[i].Submesh > maxSm) maxSm = outTris[i].Submesh;
            var perSm = new List<int>[Math.Max(maxSm + 1, spec.Submeshes.Count)];
            for (int i = 0; i < perSm.Length; i++) perSm[i] = new List<int>();
            for (int i = 0; i < outTris.Count; i++)
            {
                EmittedTri tri = outTris[i];
                perSm[tri.Submesh].Add(tri.I0);
                perSm[tri.Submesh].Add(tri.I1);
                perSm[tri.Submesh].Add(tri.I2);
            }

            outMaterials = new List<Material>();
            dst.subMeshCount = perSm.Length;
            for (int sm = 0; sm < perSm.Length; sm++)
            {
                if (spec.NonTriangleSubmeshIndices != null && spec.NonTriangleSubmeshIndices.TryGetValue(sm, out int[] nonTriIdx))
                {
                    MeshTopology topo = sm < spec.SubmeshTopologies.Count ? spec.SubmeshTopologies[sm] : MeshTopology.Triangles;
                    dst.SetIndices(nonTriIdx, topo, sm, false);
                }
                else
                {
                    dst.SetTriangles(perSm[sm].ToArray(), sm, false);
                }
                if (sm < spec.Materials.Count) outMaterials.Add(spec.Materials[sm]);
            }
            outMaterials.AddRange(spec.ExtraMaterials);

            // Variable-count bone weights + bindposes
            if (spec.BonesPerVertex != null && spec.BoneWeights != null && spec.Bones != null && spec.Bones.Length > 0)
            {
                int srcVertCount = spec.Vertices.Count;
                var startOfSrcVert = new int[srcVertCount];
                int cursor = 0;
                for (int v = 0; v < srcVertCount; v++)
                {
                    startOfSrcVert[v] = cursor;
                    cursor += spec.BonesPerVertex[v];
                }

                var newCounts = new byte[vc];
                var newWeightsList = new List<BoneWeight1>(vc * 4);
                for (int i = 0; i < vc; i++)
                {
                    EmittedVert ev = outVerts[i];
                    int s = ev.SourceVertIndex;
                    byte c = spec.BonesPerVertex[s];
                    newCounts[i] = c;
                    int baseIdx = startOfSrcVert[s];
                    for (int k = 0; k < c; k++)
                    {
                        BoneWeight1 bw = spec.BoneWeights[baseIdx + k];
                        if (ev.Kind == VertexTransformKind.Mirror && mirrorBoneRemap != null && mirrorBoneRemap.TryGetValue(bw.boneIndex, out int mapped))
                            bw.boneIndex = mapped;
                        if (spec.BoneIndexRemap != null)
                        {
                            if (spec.BoneIndexRemap.TryGetValue(bw.boneIndex, out int compact)) bw.boneIndex = compact;
                            else { bw.boneIndex = 0; bw.weight = 0f; }   // zero-weight entry of a bone that was not kept
                        }
                        newWeightsList.Add(bw);
                    }
                }

                dst.bindposes = spec.Bindposes;
                MacaronMeshWeights.Write(dst, newCounts, newWeightsList.ToArray());
            }

            // Preserve all multi-frame BlendShapes cleanly
            Mesh srcMesh = spec.SourceMesh;
            int bsCount = srcMesh.blendShapeCount;
            if (bsCount > 0)
            {
                int srcVc = spec.Vertices.Count;
                var srcDv = new Vector3[srcVc];
                var srcDn = new Vector3[srcVc];
                var srcDt = new Vector3[srcVc];

                var dstDv = new Vector3[vc];
                var dstDn = new Vector3[vc];
                var dstDt = new Vector3[vc];

                for (int sIdx = 0; sIdx < bsCount; sIdx++)
                {
                    string shapeName = srcMesh.GetBlendShapeName(sIdx);
                    int frameCount = srcMesh.GetBlendShapeFrameCount(sIdx);
                    for (int f = 0; f < frameCount; f++)
                    {
                        float weight = srcMesh.GetBlendShapeFrameWeight(sIdx, f);
                        srcMesh.GetBlendShapeFrameVertices(sIdx, f, srcDv, srcDn, srcDt);
                        for (int i = 0; i < vc; i++)
                        {
                            EmittedVert ev = outVerts[i];
                            int sv = ev.SourceVertIndex;
                            Vector3 dv = srcDv[sv];
                            Vector3 dn = srcDn[sv];
                            Vector3 dt = srcDt[sv];
                            if (ev.Kind == VertexTransformKind.Mirror)
                            {
                                dv = spec.MirrorLocalMatrix.MultiplyVector(dv);
                                if (dn.sqrMagnitude > 0f)
                                {
                                    dn = mirrorNormals.MultiplyVector(dn);
                                    // Apply the same scale as the normalized base normal, not a
                                    // per-delta normalization (which would change the shape's strength).
                                    if (spec.HasNormals)
                                    {
                                        float sq = mirrorNormals.MultiplyVector(spec.Normals[sv]).sqrMagnitude;
                                        if (sq > 1e-12f) dn *= 1f / Mathf.Sqrt(sq);
                                    }
                                }
                                dt = spec.MirrorLocalMatrix.MultiplyVector(dt);
                            }
                            else if (ev.Kind == VertexTransformKind.Rotate)
                            {
                                dv = spec.RotateLocalMatrix.MultiplyVector(dv);
                                if (dn.sqrMagnitude > 0f)
                                {
                                    dn = rotateNormals.MultiplyVector(dn);
                                    if (spec.HasNormals)
                                    {
                                        float sq = rotateNormals.MultiplyVector(spec.Normals[sv]).sqrMagnitude;
                                        if (sq > 1e-12f) dn *= 1f / Mathf.Sqrt(sq);
                                    }
                                }
                                dt = spec.RotateLocalMatrix.MultiplyVector(dt);
                            }
                            else if (ev.Kind == VertexTransformKind.FlipNormal)
                            {
                                dn = -dn;
                            }
                            dstDv[i] = dv;
                            dstDn[i] = dn;
                            dstDt[i] = dt;
                        }
                        dst.AddBlendShapeFrame(shapeName, weight, dstDv, dstDn, dstDt);
                    }
                }
            }

            dst.RecalculateBounds();
            savedPath = SaveMeshAsset(source, dst, origin, out Mesh persistedAsset);
            return persistedAsset ?? dst;
        }

        private static string SaveMeshAsset(Renderer source, Mesh mesh, MeshOriginRecord originRecord, out Mesh savedAsset)
        {
            Transform root = MacaronCore.FindAvatarRoot(source.transform);
            string groupName = root != null ? MacaronCore.SafeFileName(root.name) : MacaronCore.SafeFileName(source.name);
            string folder = MeshOutputRoot + "/" + groupName;
            MacaronCore.EnsureFolder(folder);
            string safeFile = MacaronCore.SafeFileName(mesh.name) + ".asset";
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + safeFile);
            AssetDatabase.CreateAsset(mesh, path);
            MeshAssetJanitor.Register(path);
            AssetDatabase.SaveAssets();

            if (originRecord != null)
            {
                AssetImporter importer = AssetImporter.GetAtPath(path);
                if (importer != null)
                {
                    importer.userData = OriginUserDataPrefix + JsonUtility.ToJson(originRecord);
                    EditorUtility.SetDirty(importer);
                    importer.SaveAndReimport();
                }
            }

            savedAsset = AssetDatabase.LoadAssetAtPath<Mesh>(path) ?? mesh;
            return path;
        }

        private static bool TryGetObjectGlobalId(UnityEngine.Object obj, out string guid, out long localId)
        {
            guid = null;
            localId = 0;
            if (obj == null) return false;
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string g, out long lid) && !string.IsNullOrEmpty(g))
            {
                guid = g;
                localId = lid;
                return true;
            }
            string ap = AssetDatabase.GetAssetPath(obj);
            if (!string.IsNullOrEmpty(ap))
            {
                guid = AssetDatabase.AssetPathToGUID(ap);
                return !string.IsNullOrEmpty(guid);
            }
            return false;
        }

        private static T FindSubAssetById<T>(string guid, long localId, string fallbackName = null) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(guid)) return null;
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(assetPath)) return null;

            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (all == null || all.Length == 0) return AssetDatabase.LoadAssetAtPath<T>(assetPath);

            T byName = null;
            T firstMatch = null;
            int matchCount = 0;
            for (int i = 0; i < all.Length; i++)
            {
                var typed = all[i] as T;
                if (typed == null) continue;
                matchCount++;
                if (firstMatch == null) firstMatch = typed;
                if (localId != 0 && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(typed, out _, out long lid) && lid == localId)
                    return typed;
                if (byName == null && !string.IsNullOrEmpty(fallbackName) && typed.name == fallbackName)
                    byName = typed;
            }

            if (byName != null) return byName;
            return matchCount == 1 ? firstMatch : AssetDatabase.LoadAssetAtPath<T>(assetPath);
        }

        private static bool TryReadOriginRecord(Mesh mesh, out MeshOriginRecord record)
        {
            record = null;
            if (mesh == null) return false;
            string path = AssetDatabase.GetAssetPath(mesh);
            if (string.IsNullOrEmpty(path)) return false;
            AssetImporter importer = AssetImporter.GetAtPath(path);
            if (importer == null || string.IsNullOrEmpty(importer.userData)) return false;
            if (!importer.userData.StartsWith(OriginUserDataPrefix, StringComparison.Ordinal)) return false;

            string json = importer.userData.Substring(OriginUserDataPrefix.Length);
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                record = JsonUtility.FromJson<MeshOriginRecord>(json);
                return record != null && !string.IsNullOrEmpty(record.meshGuid);
            }
            catch
            {
                record = null;
                return false;
            }
        }

        private static Mesh ResolveMeshFromRecord(MeshOriginRecord rec, out string assetPath)
        {
            assetPath = null;
            if (rec == null || string.IsNullOrEmpty(rec.meshGuid)) return null;
            assetPath = AssetDatabase.GUIDToAssetPath(rec.meshGuid);
            if (string.IsNullOrEmpty(assetPath)) return null;
            return FindSubAssetById<Mesh>(rec.meshGuid, rec.meshLocalId, rec.meshName);
        }

        private static Material[] ResolveMaterialsFromRecord(MeshOriginRecord rec)
        {
            if (rec == null || rec.matGuids == null || rec.matGuids.Length == 0) return null;
            var mats = new Material[rec.matGuids.Length];
            for (int i = 0; i < rec.matGuids.Length; i++)
            {
                long lid = rec.matLocalIds != null && i < rec.matLocalIds.Length ? rec.matLocalIds[i] : 0;
                mats[i] = FindSubAssetById<Material>(rec.matGuids[i], lid);
            }
            return mats;
        }

        private static MeshOriginRecord CaptureOriginRecord(Renderer source, Mesh currentMesh)
        {
            if (TryReadOriginRecord(currentMesh, out MeshOriginRecord existing) && ResolveMeshFromRecord(existing, out _) != null)
                return existing;

            Mesh originSource = currentMesh;
            Material[] originMats = source != null ? source.sharedMaterials : null;

            // If currentMesh is an unrecorded in-memory/temp mesh on a Prefab instance, capture the Prefab's original mesh.
            if (originSource != null && !EditorUtility.IsPersistent(originSource) && source != null && PrefabUtility.IsPartOfPrefabInstance(source))
            {
                Mesh prefabMesh = FindPrefabOriginalMesh(source, out Renderer origRenderer);
                if (prefabMesh != null)
                {
                    originSource = prefabMesh;
                    if (origRenderer != null && origRenderer.sharedMaterials != null && origRenderer.sharedMaterials.Length > 0)
                        originMats = origRenderer.sharedMaterials;
                }
            }

            if (originSource == null || !TryGetObjectGlobalId(originSource, out string meshGuid, out long meshLid))
                return null;

            int matCount = originMats != null ? originMats.Length : 0;
            var matGuids = new string[matCount];
            var matLocalIds = new long[matCount];
            for (int i = 0; i < matCount; i++)
            {
                Material originMat = MacaronCore.UnwrapPreviewMaterial(originMats[i]);
                if (originMat != null && TryGetObjectGlobalId(originMat, out string mg, out long mlid))
                {
                    matGuids[i] = mg;
                    matLocalIds[i] = mlid;
                }
            }

            return new MeshOriginRecord
            {
                version = 1,
                meshGuid = meshGuid,
                meshLocalId = meshLid,
                meshName = originSource.name,
                matGuids = matGuids,
                matLocalIds = matLocalIds,
            };
        }

        private static Mesh FindPrefabOriginalMesh(Renderer source, out Renderer origRenderer)
        {
            origRenderer = PrefabUtility.GetCorrespondingObjectFromOriginalSource(source);
            if (origRenderer is SkinnedMeshRenderer origSmr && origSmr.sharedMesh != null)
                return origSmr.sharedMesh;

            var mf = source.GetComponent<MeshFilter>();
            if (mf != null)
            {
                var origMf = PrefabUtility.GetCorrespondingObjectFromOriginalSource(mf);
                if (origMf != null && origMf.sharedMesh != null)
                    return origMf.sharedMesh;
            }
            return null;
        }

        private static void ApplyMeshAndMaterialsWithUndo(Renderer target, Mesh mesh, List<Material> mats)
        {
            Undo.RecordObject(target, "lilMCR Mesh Edit");
            if (target is SkinnedMeshRenderer smr)
            {
                smr.sharedMesh = mesh;
            }
            else if (target is MeshRenderer)
            {
                var mf = target.GetComponent<MeshFilter>();
                if (mf != null)
                {
                    Undo.RecordObject(mf, "lilMCR Mesh Edit");
                    mf.sharedMesh = mesh;
                    if (PrefabUtility.IsPartOfPrefabInstance(mf)) PrefabUtility.RecordPrefabInstancePropertyModifications(mf);
                    EditorUtility.SetDirty(mf);
                }
            }
            target.sharedMaterials = mats.ToArray();
            if (PrefabUtility.IsPartOfPrefabInstance(target)) PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            EditorUtility.SetDirty(target);
        }

        // Unity keeps the bounds of the previous mesh: a part mirrored or flipped out of them would be culled too early.
        private static void GrowLocalBounds(SkinnedMeshRenderer smr)
        {
            var baked = new Mesh();
            smr.BakeMesh(baked, true);
            Transform root = smr.rootBone != null ? smr.rootBone : smr.transform;
            Matrix4x4 toRoot = root.worldToLocalMatrix * smr.transform.localToWorldMatrix;
            Bounds bounds = smr.localBounds;
            foreach (Vector3 v in baked.vertices) bounds.Encapsulate(toRoot.MultiplyPoint3x4(v));
            UnityEngine.Object.DestroyImmediate(baked);
            if (bounds == smr.localBounds) return;
            smr.localBounds = bounds;
            if (PrefabUtility.IsPartOfPrefabInstance(smr)) PrefabUtility.RecordPrefabInstancePropertyModifications(smr);
        }

        private static GameObject CreateSiblingRendererObject(
            Renderer source,
            string suffix,
            Mesh mesh,
            List<Material> mats,
            Transform[] bones)
        {
            var go = new GameObject(source.gameObject.name + suffix);
            Undo.RegisterCreatedObjectUndo(go, "lilMCR Create Mesh Object");
            Undo.SetTransformParent(go.transform, source.transform.parent, false, "lilMCR Create Mesh Object");
            Undo.SetSiblingIndex(go.transform, source.transform.GetSiblingIndex() + 1, "lilMCR Create Mesh Object");
            go.transform.localPosition = source.transform.localPosition;
            go.transform.localRotation = source.transform.localRotation;
            go.transform.localScale = source.transform.localScale;
            go.layer = source.gameObject.layer;

            if (source is SkinnedMeshRenderer srcSmr)
            {
                // Undo.AddComponent and RecordObject: redo loses the component or its values otherwise.
                var dstSmr = Undo.AddComponent<SkinnedMeshRenderer>(go);
                Undo.RecordObject(dstSmr, "lilMCR Create Mesh Object");
                dstSmr.sharedMesh = mesh;
                dstSmr.bones = bones ?? srcSmr.bones;
                dstSmr.rootBone = srcSmr.rootBone;
                // The new mesh alone gives tight bounds: keep the size the avatar author set, or the part is culled too early.
                Bounds bounds = srcSmr.localBounds;
                bounds.Encapsulate(dstSmr.localBounds);
                dstSmr.localBounds = bounds;
                dstSmr.sharedMaterials = mats.ToArray();
                dstSmr.updateWhenOffscreen = srcSmr.updateWhenOffscreen;
                dstSmr.quality = srcSmr.quality;
                dstSmr.shadowCastingMode = srcSmr.shadowCastingMode;
                dstSmr.receiveShadows = srcSmr.receiveShadows;
                dstSmr.lightProbeUsage = srcSmr.lightProbeUsage;
                dstSmr.reflectionProbeUsage = srcSmr.reflectionProbeUsage;
                dstSmr.probeAnchor = srcSmr.probeAnchor;

                Mesh srcMesh = srcSmr.sharedMesh;
                int bsCount = srcMesh != null ? srcMesh.blendShapeCount : 0;
                for (int i = 0; i < bsCount && i < mesh.blendShapeCount; i++)
                    dstSmr.SetBlendShapeWeight(i, srcSmr.GetBlendShapeWeight(i));
            }
            else
            {
                var mf = Undo.AddComponent<MeshFilter>(go);
                Undo.RecordObject(mf, "lilMCR Create Mesh Object");
                mf.sharedMesh = mesh;
                var mr = Undo.AddComponent<MeshRenderer>(go);
                Undo.RecordObject(mr, "lilMCR Create Mesh Object");
                mr.sharedMaterials = mats.ToArray();
                mr.shadowCastingMode = source.shadowCastingMode;
                mr.receiveShadows = source.receiveShadows;
                mr.lightProbeUsage = source.lightProbeUsage;
                mr.reflectionProbeUsage = source.reflectionProbeUsage;
                mr.probeAnchor = source.probeAnchor;
            }

            EditorUtility.SetDirty(go);
            return go;
        }

        //------------------------------------------------------------------------------------------
        // Bone & VRCPhysBone Analysis and L↔R Mirroring

        private static HashSet<int> CollectWeightedBoneIndices(Mesh mesh, HashSet<int> vertexIndices, bool allVertices = false)
        {
            var used = new HashSet<int>();
            if (mesh == null || (!allVertices && (vertexIndices == null || vertexIndices.Count == 0))) return used;

            // Both arrays borrow mesh-owned memory. Finish using them before modifying the mesh.
            NativeArray<byte> counts = mesh.GetBonesPerVertex();
            NativeArray<BoneWeight1> weights = mesh.GetAllBoneWeights();
            if (counts.IsCreated && counts.Length == mesh.vertexCount && weights.IsCreated)
            {
                int cursor = 0;
                for (int v = 0; v < counts.Length; v++)
                {
                    byte c = counts[v];
                    if (allVertices || vertexIndices.Contains(v))
                    {
                        for (int k = 0; k < c && cursor + k < weights.Length; k++)
                        {
                            BoneWeight1 bw = weights[cursor + k];
                            if (bw.weight > 0.001f) used.Add(bw.boneIndex);
                        }
                    }
                    cursor += c;
                }
                return used;
            }

            BoneWeight[] bw4 = mesh.boneWeights;
            if (bw4 != null && bw4.Length == mesh.vertexCount)
            {
                if (allVertices)
                {
                    foreach (BoneWeight b in bw4) AddBoneWeight(used, b);
                }
                else
                {
                    foreach (int v in vertexIndices) AddBoneWeight(used, bw4[v]);
                }
            }
            return used;
        }

        private static void AddBoneWeight(HashSet<int> used, BoneWeight b)
        {
            if (b.weight0 > 0.001f) used.Add(b.boneIndex0);
            if (b.weight1 > 0.001f) used.Add(b.boneIndex1);
            if (b.weight2 > 0.001f) used.Add(b.boneIndex2);
            if (b.weight3 > 0.001f) used.Add(b.boneIndex3);
        }

        private static HashSet<int> CollectAllWeightedBones(Mesh mesh)
        {
            return CollectWeightedBoneIndices(mesh, null, allVertices: true);
        }

        public static int CountLinkedPhysBones(Renderer source, Transform[] bones, HashSet<int> usedBoneIndices)
        {
#if LILMCR_VRCSDK_AVATARS
            if (source == null || bones == null || usedBoneIndices == null || usedBoneIndices.Count == 0) return 0;
            Transform root = MacaronCore.FindAvatarRoot(source.transform);
            if (root == null) root = source.transform.root;

            var usedSet = new HashSet<Transform>();
            foreach (int idx in usedBoneIndices)
            {
                if ((uint)idx < (uint)bones.Length && bones[idx] != null) usedSet.Add(bones[idx]);
            }
            if (usedSet.Count == 0) return 0;

            VRCPhysBone[] pbs = root.GetComponentsInChildren<VRCPhysBone>(true);
            int count = 0;
            for (int i = 0; i < pbs.Length; i++)
            {
                VRCPhysBone pb = pbs[i];
                if (pb == null) continue;
                Transform pbRoot = pb.rootTransform != null ? pb.rootTransform : pb.transform;
                bool touches = false;
                foreach (Transform b in usedSet)
                {
                    if (!b.IsChildOf(pbRoot)) continue;
                    if (pb.ignoreTransforms != null && IsIgnoredByAncestor(b, pbRoot, pb.ignoreTransforms)) continue;
                    touches = true;
                    break;
                }
                if (touches) count++;
            }
            return count;
#else
            return 0;
#endif
        }

        private static bool IsIgnoredByAncestor(Transform t, Transform stopAt, List<Transform> ignored)
        {
            Transform cur = t;
            while (cur != null)
            {
                if (ignored.Contains(cur)) return true;
                if (cur == stopAt) break;
                cur = cur.parent;
            }
            return false;
        }

        private static Dictionary<int, int> BuildSymmetryBoneRemap(
            Transform avatarRoot,
            Transform rendererTransform,
            Matrix4x4 avatarMirrorWS,
            HashSet<int> usedIndices,
            List<Transform> bones,
            List<Matrix4x4> bindposes,
            bool autoCloneMissing,
            out int remappedCount,
            out int createdBoneCount,
            out int mirroredPhysBoneCount)
        {
            remappedCount = 0;
            createdBoneCount = 0;
            mirroredPhysBoneCount = 0;
            var remap = new Dictionary<int, int>(usedIndices.Count);
            var tfMap = new Dictionary<Transform, Transform>();
            // Created bones, and whether the parent they hang on is posed as a mirror image.
            var created = new Dictionary<Transform, bool>();

            // Build lookup of existing bones in skeleton
            Animator anim = avatarRoot.GetComponent<Animator>();
            if (anim == null) anim = avatarRoot.GetComponentInChildren<Animator>(true);

            // Restrict mirror target resolution to the renderer's own skeleton (plus direct siblings and
            // Humanoid pairs) so asymmetric outfit bones never bind to same-named bones on another outfit.

            if (anim != null && anim.isHuman)
            {
                foreach (var pair in HumanoidMirrorPairs)
                {
                    Transform l = anim.GetBoneTransform(pair.L);
                    Transform r = anim.GetBoneTransform(pair.R);
                    if (l != null && r != null)
                    {
                        tfMap[l] = r;
                        tfMap[r] = l;
                    }
                }
            }

            var boneToIndex = new Dictionary<Transform, int>();
            var rendererBonesByName = new Dictionary<string, Transform>(StringComparer.Ordinal);
            for (int i = 0; i < bones.Count; i++)
            {
                if (bones[i] != null)
                {
                    if (!boneToIndex.ContainsKey(bones[i])) boneToIndex.Add(bones[i], i);
                    if (!rendererBonesByName.ContainsKey(bones[i].name)) rendererBonesByName.Add(bones[i].name, bones[i]);
                }
            }

            // Local helper: resolve or clone mirror transform recursively along parent chain
            Transform ResolveMirrorTransform(Transform src, ref int clonedCounter)
            {
                if (src == null) return null;
                if (tfMap.TryGetValue(src, out Transform cached)) return cached;

                // 1. Name symmetry check (renderer's own rig first, then direct sibling; never avatar-wide)
                string mirrorName = SwapSideToken(src.name);
                if (!string.IsNullOrEmpty(mirrorName))
                {
                    Transform namedTarget = null;
                    if (!rendererBonesByName.TryGetValue(mirrorName, out namedTarget))
                    {
                        if (src.parent != null) namedTarget = src.parent.Find(mirrorName);
                    }
                    if (namedTarget != null)
                    {
                        tfMap[src] = namedTarget;
                        tfMap[namedTarget] = src;
                        return namedTarget;
                    }
                }

                // 2. Center bone check (near avatar X=0 without side token)
                float localX = Mathf.Abs(avatarRoot.InverseTransformPoint(src.position).x);
                if (string.IsNullOrEmpty(mirrorName) && localX < 0.003f)
                {
                    tfMap[src] = src;
                    return src;
                }

                // 3. Spatial mirror search restricted to the renderer's own skeleton
                Vector3 mirroredPosWS = avatarMirrorWS.MultiplyPoint3x4(src.position);
                Transform spatialBest = null;
                float bestDist = 0.015f;
                for (int i = 0; i < bones.Count; i++)
                {
                    Transform cand = bones[i];
                    if (cand == null || cand == src) continue;
                    float d = Vector3.Distance(cand.position, mirroredPosWS);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        spatialBest = cand;
                    }
                }
                if (spatialBest != null)
                {
                    tfMap[src] = spatialBest;
                    tfMap[spatialBest] = src;
                    return spatialBest;
                }

                // 4. Not found: if auto-clone is disabled or src is avatarRoot itself, keep self
                if (!autoCloneMissing || src == avatarRoot || src.parent == null)
                {
                    tfMap[src] = src;
                    return src;
                }

                // Recursively resolve mirrored parent first, then clone asymmetric bone
                Transform mirroredParent = ResolveMirrorTransform(src.parent, ref clonedCounter);
                if (mirroredParent == null) mirroredParent = src.parent;

                string newName = !string.IsNullOrEmpty(mirrorName) ? mirrorName : (src.name + "_Mirrored");
                if (mirroredParent.Find(newName) != null)
                {
                    Transform existingChild = mirroredParent.Find(newName);
                    tfMap[src] = existingChild;
                    return existingChild;
                }

                Transform clone = CreateMirroredBone(src, mirroredParent, newName, avatarMirrorWS);
                created.Add(clone, created.TryGetValue(mirroredParent, out bool posed) ? posed : IsMirroredPose(src.parent, mirroredParent, avatarMirrorWS));
                tfMap[src] = clone;
                tfMap[clone] = src;
                rendererBonesByName[newName] = clone;
                clonedCounter++;
                return clone;
            }

            foreach (int srcIdx in usedIndices)
            {
                if ((uint)srcIdx >= (uint)bones.Count || bones[srcIdx] == null)
                {
                    remap[srcIdx] = srcIdx;
                    continue;
                }
                Transform srcBone = bones[srcIdx];
                Transform dstBone = ResolveMirrorTransform(srcBone, ref createdBoneCount);
                if (!boneToIndex.TryGetValue(dstBone, out int dstIdx))
                {
                    dstIdx = bones.Count;
                    bones.Add(dstBone);
                    // The mirrored part belongs where the source part is seen mirrored, also when the skeleton is not in its
                    // bind pose (fitted outfit, posed avatar). With the two sides posed differently that place would be wrong
                    // for the other side: there the renderer's own space stands for the bind pose.
                    bool mirrored = created.TryGetValue(dstBone, out bool parentPosed) ? parentPosed : IsMirroredPose(srcBone, dstBone, avatarMirrorWS);
                    Matrix4x4 rendererL2W = rendererTransform.localToWorldMatrix;
                    bindposes.Add(mirrored
                        ? dstBone.worldToLocalMatrix * avatarMirrorWS * srcBone.localToWorldMatrix * bindposes[srcIdx]
                            * rendererTransform.worldToLocalMatrix * avatarMirrorWS * rendererL2W
                        : dstBone.worldToLocalMatrix * rendererL2W);
                    boneToIndex.Add(dstBone, dstIdx);
                }
                remap[srcIdx] = dstIdx;
                remappedCount++;
            }

#if LILMCR_VRCSDK_AVATARS
            if (autoCloneMissing)
            {
                mirroredPhysBoneCount = MirrorLinkedPhysBones(avatarRoot, avatarMirrorWS, usedIndices, bones, tfMap, created, ref createdBoneCount);
            }
#endif
            return remap;
        }

        // Exact rigid right-handed X-mirror pose across avatarRoot (X' = -M X, Y' = M Y, Z' = M Z)
        private static Transform CreateMirroredBone(Transform src, Transform parent, string name, Matrix4x4 avatarMirrorWS)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "lilMCR Mirror Bone");
            go.transform.SetParent(parent, false);
            go.layer = src.gameObject.layer;

            Vector3 worldPos = avatarMirrorWS.MultiplyPoint3x4(src.position);
            Vector3 mFwd = avatarMirrorWS.MultiplyVector(src.forward);
            Vector3 mUp = avatarMirrorWS.MultiplyVector(src.up);
            Quaternion worldRot = (mFwd.sqrMagnitude > 1e-8f && mUp.sqrMagnitude > 1e-8f)
                ? Quaternion.LookRotation(mFwd.normalized, mUp.normalized)
                : src.rotation;

            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.transform.localScale = src.localScale;
            EditorUtility.SetDirty(go);
            return go.transform;
        }

        // Same place, and every axis of the mirrored bone along an axis of the other one (rigs differ in which).
        private static bool IsMirroredPose(Transform src, Transform dst, Matrix4x4 avatarMirrorWS)
        {
            if (Vector3.Distance(avatarMirrorWS.MultiplyPoint3x4(src.position), dst.position) > 0.015f) return false;
            foreach (Vector3 axis in new[] { src.right, src.up, src.forward })
            {
                Vector3 d = Quaternion.Inverse(dst.rotation) * avatarMirrorWS.MultiplyVector(axis).normalized;
                if (Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y), Mathf.Abs(d.z)) < 0.9994f) return false;   // 2 degrees
            }
            return true;
        }

#if LILMCR_VRCSDK_AVATARS
        private static int MirrorLinkedPhysBones(
            Transform avatarRoot,
            Matrix4x4 avatarMirrorWS,
            HashSet<int> usedIndices,
            List<Transform> bones,
            Dictionary<Transform, Transform> tfMap,
            Dictionary<Transform, bool> created,
            ref int createdBoneCount)
        {
            var usedSrcSet = new HashSet<Transform>();
            foreach (int idx in usedIndices)
                if ((uint)idx < (uint)bones.Count && bones[idx] != null) usedSrcSet.Add(bones[idx]);

            VRCPhysBone[] allPbs = avatarRoot.GetComponentsInChildren<VRCPhysBone>(true);
            VRCPhysBoneCollider[] allCols = avatarRoot.GetComponentsInChildren<VRCPhysBoneCollider>(true);

            // Track which mirrored root transforms already have a VRCPhysBone
            var pbRoots = new HashSet<Transform>();
            for (int i = 0; i < allPbs.Length; i++)
            {
                if (allPbs[i] != null)
                {
                    Transform rt = allPbs[i].rootTransform != null ? allPbs[i].rootTransform : allPbs[i].transform;
                    pbRoots.Add(rt);
                }
            }

            int ends = 0;
            void CompleteChain(VRCPhysBone pb, Transform chain, Transform copy) =>
                CompletePhysBoneChain(pb, chain, copy, pbRoots, tfMap, created.ContainsKey, (src, parent) =>
                {
                    string endName = SwapSideToken(src.name);
                    Transform end = CreateMirroredBone(src, parent, string.IsNullOrEmpty(endName) ? src.name + "_Mirrored" : endName, avatarMirrorWS);
                    created.Add(end, created[parent]);
                    tfMap[src] = end;
                    tfMap[end] = src;
                    ends++;
                    return end;
                });

            int mirroredCount = 0;
            for (int i = 0; i < allPbs.Length; i++)
            {
                VRCPhysBone srcPb = allPbs[i];
                if (srcPb == null) continue;
                Transform srcRoot = srcPb.rootTransform != null ? srcPb.rootTransform : srcPb.transform;

                bool touchesSelected = false;
                foreach (Transform b in usedSrcSet)
                {
                    if (b.IsChildOf(srcRoot)) { touchesSelected = true; break; }
                }
                if (!touchesSelected) continue;

                if (!tfMap.TryGetValue(srcRoot, out Transform dstRoot) || dstRoot == null || dstRoot == srcRoot || pbRoots.Contains(dstRoot))
                {
                    // No copy of this PhysBone: the new bones hang below it (centre bone) or below the one of the other side.
                    foreach (var pair in new List<KeyValuePair<Transform, Transform>>(tfMap))
                        if (created.ContainsKey(pair.Value) && !created.ContainsKey(pair.Value.parent) && MovesBelowRoot(srcPb, srcRoot, pair.Key, pbRoots))
                            CompleteChain(srcPb, pair.Key, pair.Value);
                    continue;
                }

                CompleteChain(srcPb, srcRoot, dstRoot);

                VRCPhysBone dstPb;
                if (srcPb.transform == srcRoot)
                {
                    dstPb = Undo.AddComponent<VRCPhysBone>(dstRoot.gameObject);
                }
                else
                {
                    string holderName = SwapSideToken(srcPb.gameObject.name);
                    if (string.IsNullOrEmpty(holderName)) holderName = srcPb.gameObject.name + "_Mirrored";
                    var holder = new GameObject(holderName);
                    Undo.RegisterCreatedObjectUndo(holder, "lilMCR Mirror PhysBone");
                    Transform holderParent = srcPb.transform.parent != null && tfMap.TryGetValue(srcPb.transform.parent, out Transform mp) && mp != null
                        ? mp
                        : srcPb.transform.parent;
                    holder.transform.SetParent(holderParent, false);
                    holder.transform.SetPositionAndRotation(
                        avatarMirrorWS.MultiplyPoint3x4(srcPb.transform.position),
                        srcPb.transform.rotation);
                    holder.transform.localScale = srcPb.transform.localScale;
                    dstPb = Undo.AddComponent<VRCPhysBone>(holder);
                }

                EditorUtility.CopySerialized(srcPb, dstPb);
                dstPb.rootTransform = dstRoot;
                // Two PhysBones must not drive the same animator parameter; the mirrored one starts without one.
                dstPb.parameter = string.Empty;

                if (dstPb.ignoreTransforms != null && dstPb.ignoreTransforms.Count > 0)
                {
                    var nextIgnore = new List<Transform>(dstPb.ignoreTransforms.Count);
                    for (int j = 0; j < dstPb.ignoreTransforms.Count; j++)
                    {
                        Transform ig = dstPb.ignoreTransforms[j];
                        nextIgnore.Add(ig != null && tfMap.TryGetValue(ig, out Transform mig) && mig != null ? mig : ig);
                    }
                    dstPb.ignoreTransforms = nextIgnore;
                }

                if (dstPb.colliders != null && dstPb.colliders.Count > 0)
                {
                    var nextCols = new List<VRCPhysBoneColliderBase>(dstPb.colliders.Count);
                    for (int j = 0; j < dstPb.colliders.Count; j++)
                    {
                        VRCPhysBoneColliderBase col = dstPb.colliders[j];
                        if (col == null) { nextCols.Add(null); continue; }
                        Transform colTf = col.transform;
                        Transform mirColTf = null;
                        if (tfMap.TryGetValue(colTf, out Transform mt) && mt != null)
                            mirColTf = mt;
                        else
                        {
                            string sw = SwapSideToken(colTf.name);
                            if (!string.IsNullOrEmpty(sw))
                            {
                                for (int c = 0; c < allCols.Length; c++)
                                {
                                    if (allCols[c] != null && allCols[c].gameObject.name == sw) { mirColTf = allCols[c].transform; break; }
                                }
                            }
                        }
                        VRCPhysBoneColliderBase replacement = mirColTf != null ? mirColTf.GetComponent<VRCPhysBoneColliderBase>() : null;
                        nextCols.Add(replacement != null ? replacement : col);
                    }
                    dstPb.colliders = nextCols;
                }

                dstPb.endpointPosition = new Vector3(-srcPb.endpointPosition.x, srcPb.endpointPosition.y, srcPb.endpointPosition.z);
                dstPb.limitRotation = new Vector3(srcPb.limitRotation.x, -srcPb.limitRotation.y, -srcPb.limitRotation.z);

                EditorUtility.SetDirty(dstPb);
                pbRoots.Add(dstRoot);
                mirroredCount++;
            }
            createdBoneCount += ends;
            return mirroredCount;
        }

        private static bool MovesBelowRoot(VRCPhysBone pb, Transform root, Transform bone, HashSet<Transform> pbRoots)
        {
            if (bone == root) return false;
            for (Transform t = bone; t != null; t = t.parent)
            {
                if (t == root) return true;
                if (pb.ignoreTransforms != null && pb.ignoreTransforms.Contains(t)) return false;
                if (pb.ignoreOtherPhysBones && pbRoots.Contains(t)) return false;
            }
            return false;
        }
#endif

        internal static string SwapSideToken(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            // Suffix patterns: _L/_R, .L/.R, -L/-R, Left/Right, 左/右
            var rules = new (string pattern, string a, string b)[]
            {
                (@"([_\.\-])([LR])$", "L", "R"),
                (@"([_\.\-])([lr])$", "l", "r"),
                (@"([_\.\-])([LR])([_\.\-0-9].*)$", "L", "R"),
                (@"^(L|R)([_\.\-])", "L", "R"),
            };

            foreach (var r in rules)
            {
                Match m = Regex.Match(name, r.pattern);
                if (!m.Success) continue;
                if (m.Groups.Count == 3 && (m.Groups[1].Value == r.a || m.Groups[1].Value == r.b))
                {
                    string swapped = m.Groups[1].Value == r.a ? r.b : r.a;
                    return swapped + name.Substring(m.Groups[1].Length);
                }
                string tok = m.Groups[2].Value;
                string rep = tok == r.a ? r.b : r.a;
                int start = m.Groups[2].Index;
                return name.Substring(0, start) + rep + name.Substring(start + tok.Length);
            }

            if (name.Contains("Left")) return name.Replace("Left", "Right");
            if (name.Contains("Right")) return name.Replace("Right", "Left");
            if (name.Contains("left")) return name.Replace("left", "right");
            if (name.Contains("right")) return name.Replace("right", "left");
            if (name.Contains("左")) return name.Replace("左", "右");
            if (name.Contains("右")) return name.Replace("右", "左");
            return null;
        }

        //------------------------------------------------------------------------------------------
        // Downstream Event Dispatch (MacaronMeshEditEvents)

        private static Transform ResolveEventAvatarRoot(Renderer source)
        {
            if (source == null) return null;
            return MacaronCore.FindAvatarRoot(source.transform) ?? source.transform.root;
        }

        private static int[] CreateFilledIntArray(int length, int value)
        {
            var arr = new int[length];
            for (int i = 0; i < length; i++) arr[i] = value;
            return arr;
        }

        private static IReadOnlyList<int>[] BuildOldToNewVertices(int srcVertCount, List<EmittedVert> outVerts)
        {
            if (srcVertCount <= 0 || outVerts == null) return null;
            var map = new List<int>[srcVertCount];
            for (int newIdx = 0; newIdx < outVerts.Count; newIdx++)
            {
                int oldIdx = outVerts[newIdx].SourceVertIndex;
                if ((uint)oldIdx >= (uint)srcVertCount) continue;
                List<int> list = map[oldIdx];
                if (list == null)
                {
                    list = new List<int>(1) { newIdx };
                    map[oldIdx] = list;
                }
                else if (outVerts[newIdx].Kind == VertexTransformKind.Original)
                {
                    // Prefer the unmodified vertex as index 0 when boundary vertices are split for Flip/Mirror/Rotate.
                    list.Insert(0, newIdx);
                }
                else
                {
                    list.Add(newIdx);
                }
            }
            return map;
        }

        private static int[] BuildOldToCreatedVertices(int srcVertCount, List<EmittedVert> createdVerts)
        {
            if (srcVertCount <= 0 || createdVerts == null) return null;
            int[] map = CreateFilledIntArray(srcVertCount, -1);
            for (int newIdx = 0; newIdx < createdVerts.Count; newIdx++)
            {
                int oldIdx = createdVerts[newIdx].SourceVertIndex;
                if ((uint)oldIdx < (uint)srcVertCount && map[oldIdx] < 0)
                    map[oldIdx] = newIdx;
            }
            return map;
        }

        private static void DispatchMeshEdit(MacaronMeshEditEvent evt)
        {
            if (evt == null) return;
            if (evt.Operation == MacaronMeshEditOperation.Restore)
                SyncSheerHairAfterRestore(evt);
            else
                SyncSheerHairAfterEdit(evt);
            SceneView.RepaintAll();
        }

        private static void SyncSheerHairAfterEdit(MacaronMeshEditEvent evt)
        {
            MacaronMeshEditEvents.Notify(evt);
        }

        private static void SyncSheerHairAfterRestore(MacaronMeshEditEvent evt)
        {
            MacaronMeshEditEvents.Notify(evt);
        }
    }

    /// <summary>
    /// Moves mesh assets this tool created to the OS trash once Ctrl+Z has undone the edit that created them and they
    /// can no longer be redone. Only an undo of that edit marks an asset, and only if it leaves every renderer without
    /// it; the next Mesh Editor operation (which clears Unity's redo stack) removes it, unless a Prefab or a scene that
    /// is not open still references it. A mesh that is merely out of use (its scene was closed, its object deleted, a
    /// later edit replaced it) is never marked.
    /// </summary>
    [InitializeOnLoad]
    internal static class MeshAssetJanitor
    {
        private const string StateKey = "lilMCR.MeshEditor.CreatedMeshAssets";

        [Serializable]
        private sealed class Entry
        {
            public string path;
            public string guid;
            public int undoGroup;   // undo group of the edit that created the asset
            public bool inUse;
            public bool undone;
        }

        [Serializable]
        private sealed class State
        {
            public List<Entry> entries = new List<Entry>();
        }

        static MeshAssetJanitor()
        {
            Undo.undoRedoEvent -= OnUndoRedo;
            Undo.undoRedoEvent += OnUndoRedo;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.newSceneCreated -= OnNewSceneCreated;
            EditorSceneManager.newSceneCreated += OnNewSceneCreated;
        }

        private static void OnSceneClosed(Scene scene) { RefreshUsage(); }
        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) { RefreshUsage(); }
        private static void OnNewSceneCreated(Scene scene, NewSceneSetup setup, NewSceneMode mode) { RefreshUsage(); }

        // SessionState survives script reloads, like the undo history it follows.
        private static State Load()
        {
            string json = SessionState.GetString(StateKey, string.Empty);
            State s = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<State>(json);
            return s ?? new State();
        }

        private static void Save(State s)
        {
            SessionState.SetString(StateKey, JsonUtility.ToJson(s));
        }

        // Call inside the undo group of the edit that creates the asset.
        internal static void Register(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid)) return;
            State s = Load();
            foreach (Entry e in s.entries)
            {
                if (e.path == path)
                {
                    if (!string.Equals(e.guid, guid, StringComparison.OrdinalIgnoreCase))
                    {
                        e.guid = guid;
                        e.undoGroup = Undo.GetCurrentGroup();
                        e.inUse = false;
                        e.undone = false;
                        Save(s);
                    }
                    return;
                }
            }
            s.entries.Add(new Entry { path = path, guid = guid, undoGroup = Undo.GetCurrentGroup() });
            Save(s);
        }

        private static bool MatchesTrackedGuid(Entry e)
        {
            if (e == null || string.IsNullOrEmpty(e.path) || string.IsNullOrEmpty(e.guid)) return false;
            string currentGuid = AssetDatabase.AssetPathToGUID(e.path);
            return !string.IsNullOrEmpty(currentGuid)
                && string.Equals(currentGuid, e.guid, StringComparison.OrdinalIgnoreCase);
        }

        internal static void AfterOperation()
        {
            State s = Load();
            if (s.entries.Count == 0) return;
            HashSet<string> used = CollectUsedMeshPaths();
            var deletable = new List<string>();
            for (int i = s.entries.Count - 1; i >= 0; i--)
            {
                Entry e = s.entries[i];
                if (!MatchesTrackedGuid(e) || AssetDatabase.LoadAssetAtPath<Mesh>(e.path) == null)
                {
                    s.entries.RemoveAt(i);
                    continue;
                }
                bool inUse = used.Contains(e.path);
                if (e.undone && !inUse && e.path.StartsWith(MeshEditorOps.MeshOutputRoot + "/", StringComparison.Ordinal))
                {
                    // Still tracked: it goes once the scene has been saved without it.
                    if (MacaronCore.IsReferencedBySavedOpenScene(e.path)) continue;
                    deletable.Add(e.path);
                    s.entries.RemoveAt(i);
                    continue;
                }
                e.inUse = inUse;
                e.undone = false;
            }
            if (deletable.Count > 0)
            {
                // Only loaded objects were checked above. A Prefab, or a scene that is not open, may still use the
                // mesh (saved there before that scene was closed): such a mesh is kept and no longer tracked.
                HashSet<string> external = MacaronCore.FindExternallyReferencedAssets(null, deletable);
                foreach (string path in deletable)
                {
                    if (external.Contains(path)) continue;
                    AssetDatabase.MoveAssetToTrash(path);
                }
            }
            Save(s);
        }

        private static void OnUndoRedo(in UndoRedoInfo info)
        {
            State s = Load();
            if (s.entries.Count == 0) return;
            HashSet<string> used = CollectUsedMeshPaths();
            for (int i = s.entries.Count - 1; i >= 0; i--)
            {
                Entry e = s.entries[i];
                if (!MatchesTrackedGuid(e))
                {
                    s.entries.RemoveAt(i);
                    continue;
                }
                bool inUse = used.Contains(e.path);
                if (inUse || (info.isRedo && info.undoGroup == e.undoGroup)) e.undone = false;
                else if (!info.isRedo && e.inUse && info.undoGroup == e.undoGroup) e.undone = true;
                e.inUse = inUse;
            }
            Save(s);
        }

        // Meshes leave and enter use with their scene. The next undo must not take that change for its own.
        private static void RefreshUsage()
        {
            State s = Load();
            if (s.entries.Count == 0) return;
            HashSet<string> used = CollectUsedMeshPaths();
            foreach (Entry e in s.entries)
            {
                e.inUse = used.Contains(e.path);
                if (e.inUse) e.undone = false;
            }
            Save(s);
        }

        // Preview copies (NDMF, Edge Fade) still hold the old mesh while the undo event is raised.
        private static bool IsPreviewCopy(Component c)
        {
            return (c.gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0;
        }

        private static HashSet<string> CollectUsedMeshPaths()
        {
            var used = new HashSet<string>();
            foreach (SkinnedMeshRenderer r in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
                AddPath(used, r != null && !IsPreviewCopy(r) ? r.sharedMesh : null);
            foreach (MeshFilter f in Resources.FindObjectsOfTypeAll<MeshFilter>())
                AddPath(used, f != null && !IsPreviewCopy(f) ? f.sharedMesh : null);
            return used;
        }

        private static void AddPath(HashSet<string> used, Mesh mesh)
        {
            if (mesh == null) return;
            string p = AssetDatabase.GetAssetPath(mesh);
            if (!string.IsNullOrEmpty(p)) used.Add(p);
        }
    }
}
