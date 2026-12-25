using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Finds the meshes that hang from the head: hair of any length, hats, ears. They follow their bones only, the clothes
    /// solver must not touch them. Goes by the weights, because hair often brings a full-body armature of its own and lists
    /// bones that carry nothing.
    /// </summary>
    internal sealed class BodyStudioHeadMeshes
    {
        // A hood that is worn up hangs from the head as well, so a garment has to do so completely.
        private const float HairShare = 0.5f;
        private const float GarmentShare = 0.95f;
        private const float MaxLimbShare = 0.02f;
        private const int MaxSteps = 1024;

        private enum Part { Other, Head, Limb }

        private readonly Transform _root;
        private readonly Transform _head;
        private readonly HashSet<Transform> _limbs = new HashSet<Transform>();
        private readonly Dictionary<Transform, Transform> _mergedInto;
        private readonly Dictionary<Transform, Part> _parts = new Dictionary<Transform, Part>();

        public BodyStudioHeadMeshes(GameObject avatarRoot)
        {
            BodyBoneMap map = BodyStudioBoneResolver.Resolve(avatarRoot);
            _root = avatarRoot.transform;
            _head = map.Head;
            _mergedInto = BodyStudioBoneResolver.ModularAvatarTargets(avatarRoot, map);
            foreach (Transform limb in new[] { map.LeftUpperArm, map.RightUpperArm, map.LeftUpperLeg, map.RightUpperLeg })
            {
                if (limb != null) _limbs.Add(limb);
            }
        }

        public bool Contains(Renderer r, bool namedLikeGarment)
        {
            if (_head == null || r == null) return false;

            var smr = r as SkinnedMeshRenderer;
            Transform[] bones = smr != null ? smr.bones : null;
            if (bones == null || bones.Length == 0) return PartOf(r.transform) == Part.Head;

            var parts = new Part[bones.Length];
            int head = 0, valid = 0;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                valid++;
                parts[i] = PartOf(bones[i]);
                if (parts[i] == Part.Head) head++;
            }
            if (head == 0) return false;
            if (head == valid) return true;

            Mesh mesh = smr.sharedMesh;
            if (mesh == null || !mesh.isReadable) return false;
            // Borrowed views owned by the mesh, not to be disposed.
            NativeArray<BoneWeight1> weights = mesh.GetAllBoneWeights();
            double total = 0.0, onHead = 0.0, onLimbs = 0.0;
            for (int i = 0; i < weights.Length; i++)
            {
                BoneWeight1 bw = weights[i];
                if (bw.weight <= 0f || (uint)bw.boneIndex >= (uint)parts.Length) continue;
                total += bw.weight;
                if (parts[bw.boneIndex] == Part.Head) onHead += bw.weight;
                else if (parts[bw.boneIndex] == Part.Limb) onLimbs += bw.weight;
            }
            if (total <= 0.0) return false;
            // A whole body with a detailed face can have most of its vertices on the head.
            return onHead >= total * (namedLikeGarment ? GarmentShare : HairShare) && onLimbs <= total * MaxLimbShare;
        }

        // Walks up from a bone, and over to the bone it gets merged into, until it meets a part of the avatar.
        private Part PartOf(Transform bone)
        {
            if (_parts.TryGetValue(bone, out Part known)) return known;

            Part part = Part.Other;
            Transform cur = bone;
            for (int step = 0; step < MaxSteps && cur != null && cur != _root; step++)
            {
                if (cur == _head)
                {
                    part = Part.Head;
                    break;
                }
                if (_limbs.Contains(cur))
                {
                    part = Part.Limb;
                    break;
                }
                if (_mergedInto.TryGetValue(cur, out Transform target) && target != null && target != cur)
                {
                    cur = target;
                    continue;
                }
                if (IsForeignHead(cur))
                {
                    part = Part.Head;
                    break;
                }
                cur = cur.parent;
            }
            _parts[bone] = part;
            return part;
        }

        // The head of an armature that nothing links to the avatar yet, or that another tool will link.
        private bool IsForeignHead(Transform bone)
        {
            if (string.Equals(bone.name, _head.name, StringComparison.OrdinalIgnoreCase)) return true;
            return bone.parent != null
                && BodyStudioClothingDetector.HasWord(bone.name, "head")
                && BodyStudioClothingDetector.HasWord(bone.parent.name, "neck");
        }
    }
}
