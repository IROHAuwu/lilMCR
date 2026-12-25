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

            // VRCFury converts links of its older versions only in its own build step, which comes later. Until then the
            // newer fields hold their initial values. A new link has no version before it is saved for the first time.
            int version = link.FindPropertyRelative("version")?.intValue ?? -1;
            bool oldTarget = version >= 0 && version < 6, oldMode = version >= 0 && version < 7;

            Transform target = null;
            if (oldTarget) target = ResolveOldTarget(link, avatarRoot, map);
            for (int i = 0; !oldTarget && i < linkTo.arraySize && target == null; i++)
                target = ResolveTarget(linkTo.GetArrayElementAtIndex(i), avatarRoot, map);
            if (target == null || target.IsChildOf(prop.transform)) return false;

            string suffix = link.FindPropertyRelative("removeBoneSuffix")?.stringValue;
            if (string.IsNullOrWhiteSpace(suffix))
                suffix = prop.name != target.name && target.name.Length > 0 && prop.name.Contains(target.name) ? prop.name.Replace(target.name, "") : null;
            bool recursive = oldMode
                ? OldModeMerges(link, version, prop.transform, avatarRoot)
                : link.FindPropertyRelative("recursive")?.boolValue ?? false;
            AddBones(prop.transform, target, recursive, suffix);
            return true;
        }

        private static Transform ResolveOldTarget(SerializedProperty link, Transform avatarRoot, BodyBoneMap map)
        {
            string path = link.FindPropertyRelative("bonePathOnAvatar")?.stringValue;
            if (!string.IsNullOrWhiteSpace(path)) return avatarRoot.Find(path);

            int bone = link.FindPropertyRelative("boneOnAvatar")?.intValue ?? 0;
            Transform target = HumanBone(map, bone, false);
            SerializedProperty fallbacks = link.FindPropertyRelative("fallbackBones");
            for (int i = 0; target == null && fallbacks != null && i < fallbacks.arraySize; i++)
                target = HumanBone(map, fallbacks.GetArrayElementAtIndex(i).intValue, false);
            if (target == null) target = HumanBone(map, bone, true);
            return target != null && target.IsChildOf(avatarRoot) ? target : null;
        }

        // ArmatureLinkMode: 0 SkinRewrite, 1 MergeAsChildren, 2 ParentConstraint, 3 ReparentRoot, 4 Auto.
        private static bool OldModeMerges(SerializedProperty link, int version, Transform prop, Transform avatarRoot)
        {
            int mode = version < 1 ? 0 : link.FindPropertyRelative("linkMode")?.intValue ?? 4;
            if (mode != 4) return mode != 3;
            foreach (SkinnedMeshRenderer skin in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin == null || skin.transform.IsChildOf(prop)) continue;
                if (skin.rootBone != null && skin.rootBone.IsChildOf(prop)) return true;
                if (Array.Exists(skin.bones, b => b != null && b.IsChildOf(prop))) return true;
            }
            return false;
        }

        /// <summary>orAbove: a bone that the avatar does not have falls back to the one above it.</summary>
        private static Transform HumanBone(BodyBoneMap map, int bone, bool orAbove)
        {
            Transform target = null;
            if (map == null || !map.IsHumanoid || map.Animator == null) return null;
            for (; target == null && bone >= 0 && bone < (int)HumanBodyBones.LastBone; bone = orAbove ? HumanTrait.GetParentBone(bone) : -1)
                target = map.Animator.GetBoneTransform((HumanBodyBones)bone);
            return target;
        }

        private static Transform ResolveTarget(SerializedProperty to, Transform avatarRoot, BodyBoneMap map)
        {
            string offset = to.FindPropertyRelative("offset")?.stringValue;
            bool hasOffset = !string.IsNullOrWhiteSpace(offset);
            Transform target = avatarRoot;
            if (to.FindPropertyRelative("useBone")?.boolValue ?? false)
            {
                int bone = to.FindPropertyRelative("bone")?.intValue ?? -1;
                target = HumanBone(map, bone, !hasOffset);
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
