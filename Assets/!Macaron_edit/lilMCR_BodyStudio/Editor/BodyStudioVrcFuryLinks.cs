using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Finds what VRCFury Armature Link will attach to the avatar. VRCFury does so after all NDMF passes, so these bones still
    /// stand where the outfit put them when Body Studio has already moved the bones of the avatar.
    /// </summary>
    internal sealed class BodyStudioVrcFuryLinks
    {
        private const float MovedDistance = 0.0005f;

        // Bone of the outfit -> bone of the avatar that it follows once it is attached.
        private readonly Dictionary<Transform, Transform> _targets = new Dictionary<Transform, Transform>();

        /// <summary>The components with a link that can be resolved.</summary>
        public readonly List<Component> Components = new List<Component>();

        public BodyStudioVrcFuryLinks(GameObject avatarRoot, BodyBoneMap map)
        {
            Type type = BodyStudioBoneResolver.FindType("VF.Component.VRCFuryComponent") ?? BodyStudioBoneResolver.FindType("VF.Model.VRCFury");
            if (type == null || !typeof(Component).IsAssignableFrom(type)) return;

            foreach (Component c in avatarRoot.GetComponentsInChildren(type, true))
            {
                if (c == null || BodyStudioBoneResolver.IsEditorOnly(c.transform, avatarRoot.transform)) continue;
                using (var so = new SerializedObject(c))
                {
                    SerializedProperty p = so.GetIterator();
                    bool enter = true;
                    while (p.Next(enter))
                    {
                        enter = p.propertyType == SerializedPropertyType.Generic;
                        if (p.propertyType == SerializedPropertyType.ManagedReference
                            && p.managedReferenceFullTypename.EndsWith(".ArmatureLink", StringComparison.Ordinal)
                            && AddLink(p, avatarRoot.transform, map)
                            && !Components.Contains(c))
                            Components.Add(c);
                    }
                }
            }
        }

        private bool AddLink(SerializedProperty link, Transform avatarRoot, BodyBoneMap map)
        {
            var prop = link.FindPropertyRelative("propBone")?.objectReferenceValue as GameObject;
            SerializedProperty linkTo = link.FindPropertyRelative("linkTo");
            if (prop == null || linkTo == null || !linkTo.isArray || !prop.transform.IsChildOf(avatarRoot)) return false;

            Transform target = null;
            for (int i = 0; i < linkTo.arraySize && target == null; i++)
                target = ResolveTarget(linkTo.GetArrayElementAtIndex(i), avatarRoot, map);
            if (target == null || target.IsChildOf(prop.transform)) return false;

            string suffix = link.FindPropertyRelative("removeBoneSuffix")?.stringValue;
            if (string.IsNullOrWhiteSpace(suffix))
                suffix = prop.name != target.name && target.name.Length > 0 && prop.name.Contains(target.name) ? prop.name.Replace(target.name, "") : null;
            AddBones(prop.transform, target, link.FindPropertyRelative("recursive")?.boolValue ?? false, suffix);
            return true;
        }

        private static Transform ResolveTarget(SerializedProperty to, Transform avatarRoot, BodyBoneMap map)
        {
            string offset = to.FindPropertyRelative("offset")?.stringValue;
            bool hasOffset = !string.IsNullOrWhiteSpace(offset);
            Transform target = avatarRoot;
            if (to.FindPropertyRelative("useBone")?.boolValue ?? false)
            {
                int bone = to.FindPropertyRelative("bone")?.intValue ?? -1;
                target = null;
                if (map != null && map.IsHumanoid && map.Animator != null)
                {
                    // A bone that the avatar does not have falls back to the one above it.
                    for (; target == null && bone >= 0 && bone < (int)HumanBodyBones.LastBone; bone = hasOffset ? -1 : HumanTrait.GetParentBone(bone))
                        target = map.Animator.GetBoneTransform((HumanBodyBones)bone);
                }
            }
            else if (to.FindPropertyRelative("useObj")?.boolValue ?? false)
            {
                var obj = to.FindPropertyRelative("obj")?.objectReferenceValue as GameObject;
                target = obj != null ? obj.transform : null;
            }
            if (target != null && hasOffset) target = target.Find(offset);
            return target != null && target.IsChildOf(avatarRoot) ? target : null;
        }

        // Children without a counterpart follow the bone above them.
        private void AddBones(Transform bone, Transform target, bool matchChildren, string suffix)
        {
            _targets[bone] = target;
            for (int i = 0; i < bone.childCount; i++)
            {
                Transform child = bone.GetChild(i), match = null;
                if (matchChildren)
                {
                    string name = string.IsNullOrWhiteSpace(suffix) ? child.name : child.name.Replace(suffix, "");
                    if (name.Length > 0) match = target.Find(name);
                }
                AddBones(child, match != null ? match : target, match != null, suffix);
            }
        }

        /// <summary>The attached bones that move this renderer, with the avatar bones they will follow. Null when there are none.</summary>
        public List<(Transform bone, Transform target)> BonesOf(Renderer renderer)
        {
            if (_targets.Count == 0 || renderer == null) return null;
            List<(Transform, Transform)> found = null;
            void Add(Transform bone)
            {
                if (bone == null || !_targets.TryGetValue(bone, out Transform target)) return;
                if (found == null) found = new List<(Transform, Transform)>();
                found.Add((bone, target));
            }

            var smr = renderer as SkinnedMeshRenderer;
            Transform[] bones = smr != null && smr.sharedMesh != null ? smr.bones : null;
            if (bones == null || bones.Length == 0)
            {
                Add(renderer.transform);
                return found;
            }
            // Outfit meshes often list the whole skeleton, although only a part of it carries weight.
            var used = new bool[bones.Length];
            NativeArray<BoneWeight1> weights = smr.sharedMesh.GetAllBoneWeights();
            for (int i = 0; i < weights.Length; i++)
                if (weights[i].weight > 0f && weights[i].boneIndex < used.Length) used[weights[i].boneIndex] = true;
            for (int i = 0; i < bones.Length; i++)
                if (used[i]) Add(bones[i]);
            return found;
        }

        /// <summary>True when the avatar bones have moved and the clothes that will be attached to them have not.</summary>
        public static bool LeftBehind(
            List<(Transform bone, Transform target)> bones,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            IReadOnlyDictionary<Transform, Matrix4x4> postWorld)
        {
            if (bones == null) return false;
            for (int i = 0; i < bones.Count; i++)
                if (Moved(bones[i].target, preWorld, postWorld) && !Moved(bones[i].bone, preWorld, postWorld)) return true;
            return false;
        }

        // Only the place counts: a bone that just gets thicker keeps it, and the clothes on it still fit.
        private static bool Moved(Transform bone, IReadOnlyDictionary<Transform, Matrix4x4> preWorld, IReadOnlyDictionary<Transform, Matrix4x4> postWorld)
        {
            return BodyStudioMeshEval.ResolveBoneWorldMatrix(bone, preWorld, out Matrix4x4 pre)
                && BodyStudioMeshEval.ResolveBoneWorldMatrix(bone, postWorld, out Matrix4x4 post)
                && (post.GetColumn(3) - pre.GetColumn(3)).sqrMagnitude > MovedDistance * MovedDistance;
        }
    }
}
