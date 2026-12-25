using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// The build moves the skeleton after Modular Avatar has merged the outfits. Then outfit bones without a counterpart and
    /// rigid accessories stand directly under the bones of the avatar and are moved with them. The preview works on the
    /// avatar before the merge and finds out here where they will be.
    /// </summary>
    public static partial class BodyStudioBoneResolver
    {
        private sealed class MaAttachment
        {
            public Transform Bone;
            // Whose place it has under Bone: its own, or that of the outfit bone above it when Held.
            public Transform Pose;
            // The outfit bone above it stays as an object of its own.
            public bool Kept;
            // The outfit is switched on and off: MA puts an object that carries the switch between Bone and Roots.
            public bool Held;
            public bool Skinned;
            public bool Rigid;
            public readonly List<Transform> Roots = new List<Transform>(1);
        }

        private sealed class MaAttachments
        {
            public readonly Dictionary<Transform, Transform> Merged = new Dictionary<Transform, Transform>();
            public readonly Dictionary<Transform, MaAttachment> ByRoot = new Dictionary<Transform, MaAttachment>();
            public readonly List<MaAttachment> All = new List<MaAttachment>();

            public Transform Final(Transform bone)
            {
                for (int i = 0; i < 32 && bone != null && Merged.TryGetValue(bone, out Transform next); i++) bone = next;
                return bone;
            }
        }

        private static readonly Dictionary<int, (int token, MaAttachments attachments)> s_attachmentCache = new Dictionary<int, (int, MaAttachments)>();

        internal static List<BodyBoneTransformTarget> ComputePreviewTargets(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            BodyProtectionSettings protection)
        {
            List<BodyBoneTransformTarget> targets = ComputeBoneTargets(avatarRoot, map, in main, in fine, in protection);
            AddAttachedTargets(avatarRoot, map, protection, targets);
            return targets;
        }

        /// <summary>
        /// Adds what the build does to outfit bones and accessories on the bones in targets. For an avatar before the merge, never
        /// for the build itself. An in-game toggle animates only the bones of the avatar: then there is nothing to add.
        /// </summary>
        internal static void AddAttachedTargets(
            GameObject avatarRoot,
            BodyBoneMap map,
            BodyProtectionSettings protection,
            List<BodyBoneTransformTarget> targets)
        {
            if (avatarRoot == null || !targets.Exists(t => IsStretched(in t)) || HasInGameToggle(avatarRoot)) return;
            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);

            Dictionary<Transform, BodyBoneTransformTarget> byBone = TargetsByBone(targets);
            MaAttachments ma = ResolveAttachments(avatarRoot, map);
            HashSet<Transform> skeleton = CollectMergedSkeleton(avatarRoot.transform, map, ma);

            var added = new Dictionary<Transform, BodyBoneTransformTarget>();
            HashSet<Transform> directSkinned = null, humanoid = null, physBones = null;
            foreach (MaAttachment a in ma.All)
            {
                if (!a.Skinned || !byBone.TryGetValue(a.Bone, out BodyBoneTransformTarget t) || !IsStretched(in t)) continue;
                Transform root = a.Roots[0];
                // A bone with the name of its parent counts as a second copy of it.
                if (!a.Held && !a.Kept && IsMergedDuplicateChild(root, a.Bone, null)) continue;

                Vector3 place = a.Bone.InverseTransformPoint(a.Pose.position);
                if (a.Kept)
                {
                    // BodyStudioBonePass.CompensateDirectChildrenOfIsolatedDup, which needs the skeleton of one of these options.
                    if (protection == null || protection.handleDirectBoneParentedAccessories || protection.syncConstraintsAndContacts)
                        AttachTargets(added, a, Matrix4x4.Translate(IsolatedScaleMatrix(in t).MultiplyPoint3x4(place) - place));
                    continue;
                }

                Vector3 shift = Vector3.zero;
                if (t.LengthScale > 0f) shift = t.LengthDirection * (Vector3.Dot(place, t.LengthDirection) * (t.LengthScale - 1f));

                if (!a.Held && t.StretchedLimb != null && IsLimbAuxBoneName(root.name) && byBone.TryGetValue(t.StretchedLimb, out BodyBoneTransformTarget limb))
                {
                    if (directSkinned == null)
                    {
                        CollectSkinnedBoneAncestors(avatarRoot.transform, out directSkinned);
                        humanoid = CollectHumanoidSet(map);
                        physBones = CollectPhysBoneSubtrees(avatarRoot.transform);
                    }
                    if (!humanoid.Contains(root) && !physBones.Contains(root))
                    {
                        AttachHelperBone(added, a, in limb, shift, directSkinned, humanoid, physBones);
                        continue;
                    }
                }
                if (shift.sqrMagnitude > 1e-14f) AttachTargets(added, a, Matrix4x4.Translate(shift));
            }

            if (protection == null || protection.handleDirectBoneParentedAccessories)
                AddRigidAccessories(avatarRoot, ma, skeleton, byBone, added);
            targets.AddRange(added.Values);
        }

        private static bool IsStretched(in BodyBoneTransformTarget t)
        {
            return t.IsIsolatedScale && (t.ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f;
        }

        private static void NoteLength(
            Dictionary<Transform, BodyBoneTransformTarget> targets, Transform bone, int lenAxis, float lengthScale, Vector3? obliqueDir)
        {
            if (!targets.TryGetValue(bone, out BodyBoneTransformTarget t)) return;
            t.LengthScale = lengthScale;
            t.LengthDirection = Vector3.zero;
            if (obliqueDir.HasValue) t.LengthDirection = obliqueDir.Value;
            else t.LengthDirection[lenAxis] = 1f;
            targets[bone] = t;
        }

        private static void NoteLimb(Dictionary<Transform, BodyBoneTransformTarget> targets, Transform bone, Transform limb)
        {
            if (!targets.TryGetValue(bone, out BodyBoneTransformTarget t)) return;
            t.StretchedLimb = limb;
            targets[bone] = t;
        }

        private static void AttachTargets(Dictionary<Transform, BodyBoneTransformTarget> added, MaAttachment a, Matrix4x4 offset)
        {
            foreach (Transform root in a.Roots)
                added[root] = new BodyBoneTransformTarget
                {
                    Bone = root,
                    ScaleMultiplier = Vector3.one,
                    FingerLengthAxis = -1,
                    PropagatedScaleMultiplier = Vector3.one,
                    ObliqueScaleRotation = Quaternion.identity,
                    AttachedTo = a.Bone,
                    AttachedOffset = offset,
                };
        }

        // The same as ApplyLimbAuxiliaryBones does for the helper bones of the avatar.
        private static void AttachHelperBone(
            Dictionary<Transform, BodyBoneTransformTarget> added,
            MaAttachment a,
            in BodyBoneTransformTarget limb,
            Vector3 shift,
            HashSet<Transform> directSkinned,
            HashSet<Transform> humanoid,
            HashSet<Transform> physBones)
        {
            Transform root = a.Roots[0], limbBone = limb.Bone;
            float length = limb.LengthScale > 0f ? limb.LengthScale : 1f;
            if (a.Bone != limbBone)
            {
                Vector3 inLimb = limbBone.InverseTransformPoint(root.position) - limbBone.InverseTransformPoint(a.Bone.position);
                Vector3 inLimbShift = limb.LengthDirection * (Vector3.Dot(inLimb, limb.LengthDirection) * (length - 1f));
                shift = a.Bone.InverseTransformVector(limbBone.TransformVector(inLimbShift));
            }
            AttachTargets(added, a, Matrix4x4.Translate(shift));

            Quaternion? oblique = limb.HasObliqueScaleRotation ? limb.ObliqueScaleRotation : (Quaternion?)null;
            if (directSkinned.Contains(root))
            {
                BodyBoneTransformTarget t = added[root];
                Quaternion inRoot = Quaternion.Inverse(root.rotation) * limbBone.rotation;
                t.IsIsolatedScale = true;
                if (oblique.HasValue)
                {
                    t.ScaleMultiplier = limb.ScaleMultiplier;
                    t.ObliqueScaleRotation = inRoot * oblique.Value;
                    t.HasObliqueScaleRotation = Quaternion.Angle(t.ObliqueScaleRotation, Quaternion.identity) > 1e-3f;
                }
                else t.ScaleMultiplier = MapScaleToChildDirectional(Quaternion.Inverse(inRoot), limb.ScaleMultiplier);
                added[root] = t;
            }
            Vector3? direction = limb.LengthScale > 0f ? limb.LengthDirection : (Vector3?)null;
            ApplyChainedLimbAuxChildren(limbBone, limb.ScaleMultiplier, 0, length, root, directSkinned, humanoid, physBones, added, null, oblique, direction);
        }

        // The same as BodyStudioBonePass.AdjustDirectBoneParentedAccessories.
        private static void AddRigidAccessories(
            GameObject avatarRoot,
            MaAttachments ma,
            HashSet<Transform> skeleton,
            Dictionary<Transform, BodyBoneTransformTarget> byBone,
            Dictionary<Transform, BodyBoneTransformTarget> added)
        {
            Transform rootTf = avatarRoot.transform;
            foreach (Renderer r in avatarRoot.GetComponentsInChildren<Renderer>(true))
            {
                var smr = r as SkinnedMeshRenderer;
                if ((smr == null && !(r is MeshRenderer)) || IsEditorOnly(r.transform, rootTf)) continue;

                for (Transform cur = r.transform; cur != null && cur != rootTf;)
                {
                    if (skeleton.Contains(cur) || ma.Merged.ContainsKey(cur) || added.ContainsKey(cur)) break;
                    ma.ByRoot.TryGetValue(cur, out MaAttachment a);
                    if (a != null && (a.Skinned || a.Rigid)) break;

                    Transform bone = a != null ? a.Bone : cur.parent;
                    BodyBoneTransformTarget t = default;
                    if (bone == null || !((byBone.TryGetValue(bone, out t) || added.TryGetValue(bone, out t)) && IsStretched(in t)))
                    {
                        cur = bone;
                        continue;
                    }
                    if ((a == null || !a.Held) && (cur.name == MacaronContainer.RootName || IsVirtualScaleTransformName(cur.name)
                        || cur.name.StartsWith("$", StringComparison.Ordinal)
                        || cur.name.StartsWith(bone.name + "$", StringComparison.OrdinalIgnoreCase))) break;
                    if (smr != null && Array.Exists(smr.bones, b => b != null && ma.Final(UnwrapVirtualScaleBone(b)) == bone)) break;

                    Transform pose = a != null ? a.Pose : cur;
                    Matrix4x4 local = a != null ? bone.worldToLocalMatrix * pose.localToWorldMatrix : Matrix4x4.identity;
                    Vector3 place = a != null ? (Vector3)local.GetColumn(3) : cur.localPosition;
                    Vector3 shift = IsolatedScaleMatrix(in t).MultiplyPoint3x4(place) - place;
                    Quaternion rotation = a != null ? Quaternion.Inverse(bone.rotation) * pose.rotation : cur.localRotation;
                    if (t.HasObliqueScaleRotation) rotation = Quaternion.Inverse(t.ObliqueScaleRotation) * rotation;
                    Vector3 scale = MapScaleToChildDirectional(rotation, t.ScaleMultiplier);
                    if (a == null)
                    {
                        added[cur] = new BodyBoneTransformTarget
                        {
                            Bone = cur,
                            ScaleMultiplier = scale,
                            LocalPositionDelta = shift,
                            FingerLengthAxis = -1,
                            PropagatedScaleMultiplier = Vector3.one,
                            ObliqueScaleRotation = Quaternion.identity,
                        };
                    }
                    else if (local.determinant != 0f)
                    {
                        a.Rigid = true;
                        AttachTargets(added, a, Matrix4x4.Translate(shift) * local * Matrix4x4.Scale(scale) * local.inverse);
                    }
                    break;
                }
            }
        }

        private static Dictionary<Transform, BodyBoneTransformTarget> AttachedTargets(List<BodyBoneTransformTarget> targets)
        {
            return targets != null && targets.Exists(t => t.AttachedTo != null) ? TargetsByBone(targets) : null;
        }

        private static bool TryPlaceAttached(
            in MaBoneBinding b,
            Matrix4x4 srcPre,
            Dictionary<Transform, BodyBoneTransformTarget> targets,
            HashSet<Transform> moved,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> propagatingWorld,
            out Matrix4x4 prop,
            out Matrix4x4 isolated)
        {
            prop = isolated = Matrix4x4.identity;
            bool has = targets.TryGetValue(b.SourceBone, out BodyBoneTransformTarget t);
            Transform parent = b.IsRoot ? (has ? t.AttachedTo : null) : b.SourceBone.parent;
            if (parent == null || (!b.IsRoot && !moved.Contains(parent))
                || !preWorld.TryGetValue(parent, out Matrix4x4 parentPre) || !propagatingWorld.TryGetValue(parent, out Matrix4x4 parentProp))
            {
                moved.Remove(b.SourceBone);
                return false;
            }

            Matrix4x4 local = parentPre.inverse * srcPre;
            if (b.IsRoot) local = t.AttachedOffset * local;
            else if (has)
                local = Matrix4x4.Translate(t.LocalPositionDelta) * local
                    * Matrix4x4.Scale(t.IsIsolatedScale ? (t.HasPropagatedScale ? t.PropagatedScaleMultiplier : Vector3.one) : t.ScaleMultiplier);
            prop = parentProp * local;
            if (has && t.IsIsolatedScale) isolated = IsolatedScaleMatrix(in t);
            moved.Add(b.SourceBone);
            return true;
        }

        /// <summary>Every bone that moves a mesh and all bones above it, as the hierarchy is after the merge.</summary>
        private static HashSet<Transform> CollectMergedSkeleton(Transform avatarRoot, BodyBoneMap map, MaAttachments ma)
        {
            foreach (MaAttachment a in ma.All) a.Skinned = a.Rigid = false;
            var set = new HashSet<Transform>();
            void Add(Transform bone)
            {
                bone = ma.Final(bone);
                while (bone != null && bone != avatarRoot && set.Add(bone))
                {
                    if (ma.ByRoot.TryGetValue(bone, out MaAttachment a))
                    {
                        a.Skinned = true;
                        bone = a.Bone;
                    }
                    else bone = ma.Final(bone.parent);
                }
            }

            foreach (Transform t in CollectHumanoidSet(map)) Add(t);
            foreach (Transform t in map.LeftBreastChain) Add(t);
            foreach (Transform t in map.RightBreastChain) Add(t);
            foreach (Transform t in map.LeftHipAuxBones) Add(t);
            foreach (Transform t in map.RightHipAuxBones) Add(t);
            foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || IsEditorOnly(smr.transform, avatarRoot)) continue;
                foreach (Transform bone in smr.bones) Add(bone);
            }
            return set;
        }

        private static MaAttachments ResolveAttachments(GameObject avatarRoot, BodyBoneMap map)
        {
            int id = avatarRoot.GetInstanceID(), token = GetAvatarCacheToken(avatarRoot);
            if (s_attachmentCache.TryGetValue(id, out var cached) && cached.token == token) return cached.attachments;

            var ma = new MaAttachments();
            var roots = new Dictionary<Transform, MaBoneBinding>();
            // An inner component comes later and overrides the outer one.
            foreach (MaBoneBinding b in ResolveModularAvatarBindings(avatarRoot, map))
            {
                if (b.SourceBone == null || b.TargetBone == null) continue;
                roots.Remove(b.SourceBone);
                ma.Merged.Remove(b.SourceBone);
                if (b.UseSkinMatrix) ma.Merged[b.SourceBone] = b.TargetBone;
                else if (b.IsRoot) roots[b.SourceBone] = b;
            }

            HashSet<Transform> switched = null, referenced = null;
            var groups = new Dictionary<Transform, MaAttachment>();
            foreach (MaBoneBinding b in roots.Values)
            {
                bool merge = b.Owner.GetType() == s_cachedMaMergeType;
                Transform bone = ma.Final(b.TargetBone), above = merge ? b.SourceBone.parent : b.TargetBone;
                bool held = false;
                if (merge)
                {
                    if (switched == null) switched = CollectSwitchedObjects(avatarRoot);
                    for (Transform t = b.Owner.transform; t != null && t != avatarRoot.transform && !held; t = t.parent) held = switched.Contains(t);
                }

                if (!held || !groups.TryGetValue(above, out MaAttachment a))
                {
                    a = new MaAttachment { Bone = bone, Pose = held ? above : b.SourceBone, Held = held };
                    if (ma.Merged.ContainsKey(above))
                    {
                        if (referenced == null) referenced = CollectReferencedBones(avatarRoot, ma);
                        a.Kept = !merge || referenced.Contains(above) || HasOwnComponents(above, bone);
                    }
                    ma.All.Add(a);
                    if (held) groups[above] = a;
                }
                a.Roots.Add(b.SourceBone);
                ma.ByRoot[b.SourceBone] = a;
            }
            s_attachmentCache[id] = (token, ma);
            return ma;
        }

        // Modular Avatar removes a merged bone unless it has components or something other than a mesh refers to it.
        private static bool HasOwnComponents(Transform merged, Transform bone)
        {
            Type tag = FindType("nadena.dev.modular_avatar.core.AvatarTagComponent");
            foreach (Component c in merged.GetComponents<Component>())
            {
                if (c is Transform || (c != null && tag != null && tag.IsInstanceOfType(c))) continue;
                // MA drops the PhysBone of an outfit bone when the bone of the avatar has one.
                if (c != null && c.GetType().Name == "VRCPhysBone" && bone.GetComponent(c.GetType()) != null) continue;
                return true;
            }
            return false;
        }

        private static readonly string[] s_bonesKeptBy =
        {
            "VRC.Dynamics.VRCPhysBoneBase", "VRC.Dynamics.VRCPhysBoneColliderBase", "VRC.Dynamics.ContactBase", "VRC.Dynamics.VRCConstraintBase"
        };

        private static HashSet<Transform> CollectReferencedBones(GameObject avatarRoot, MaAttachments ma)
        {
            var bones = new HashSet<Transform>();
            var components = new List<Component>();
            foreach (string name in s_bonesKeptBy)
            {
                Type type = FindType(name);
                if (type != null) components.AddRange(avatarRoot.GetComponentsInChildren(type, true));
            }
            foreach (UnityEngine.Animations.IConstraint c in avatarRoot.GetComponentsInChildren<UnityEngine.Animations.IConstraint>(true))
                components.Add(c as Component);

            foreach (Component c in components)
            {
                // What a component on the merged bone itself means is decided in HasOwnComponents.
                if (c == null || ma.Merged.ContainsKey(c.transform) || IsEditorOnly(c.transform, avatarRoot.transform)) continue;
                using (var so = new SerializedObject(c))
                {
                    SerializedProperty p = so.GetIterator();
                    for (bool enter = true; p.Next(enter);)
                    {
                        enter = p.propertyType == SerializedPropertyType.Generic;
                        if (p.propertyType != SerializedPropertyType.ObjectReference || p.name == "m_GameObject") continue;
                        if (p.objectReferenceValue is Transform t) bones.Add(t);
                        else if (p.objectReferenceValue is GameObject go) bones.Add(go.transform);
                    }
                }
            }

            foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Transform merged = smr.rootBone;
                if (merged == null || !ma.Merged.ContainsKey(merged)) continue;
                Transform bone = ma.Final(merged);
                Vector3 a = bone.lossyScale, b = merged.lossyScale;
                Vector3 local = Vector3.Scale(bone.localScale, new Vector3(b.x / a.x, b.y / a.y, b.z / a.z));
                if ((bone.position - merged.position).sqrMagnitude > 1e-6f
                    || !(Vector3.Dot(bone.localScale.normalized, local.normalized) >= 0.9999f)) bones.Add(merged);
            }

            foreach (Component proxy in SortedByDepth(avatarRoot, s_cachedMaProxyType))
            {
                Transform target = ResolveBoneProxyTarget(proxy, null);
                if (target != null) bones.Add(target);
            }
            return bones;
        }

        /// <summary>Objects that an animation or an MA Object Toggle switches on and off.</summary>
        private static HashSet<Transform> CollectSwitchedObjects(GameObject avatarRoot)
        {
            var switched = new HashSet<Transform>();
            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatarRoot))
                foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(scoped.Clip))
                {
                    if (binding.type != typeof(GameObject) || binding.propertyName != "m_IsActive") continue;
                    Transform t = scoped.PathRoot.Find(binding.path);
                    if (t != null) switched.Add(t);
                }

            // A toggle without a menu item only sets the initial state, unless it is switched itself.
            Type item = FindType("nadena.dev.modular_avatar.core.ModularAvatarMenuItem");
            var toggles = new List<(Transform toggle, List<Transform> objects)>();
            foreach (var (component, objects) in ObjectToggles(avatarRoot))
                if (!IsEditorOnly(component.transform, avatarRoot.transform)) toggles.Add((component.transform, objects));
            for (bool again = true; again;)
            {
                again = false;
                for (int i = toggles.Count - 1; i >= 0; i--)
                {
                    bool works = false;
                    for (Transform t = toggles[i].toggle; t != null && t != avatarRoot.transform && !works; t = t.parent)
                        works = switched.Contains(t) || (item != null && t.GetComponent(item) != null);
                    if (!works) continue;
                    switched.UnionWith(toggles[i].objects);
                    toggles.RemoveAt(i);
                    again = true;
                }
            }
            return switched;
        }

        internal static IEnumerable<(Component toggle, List<Transform> objects)> ObjectToggles(GameObject avatarRoot)
        {
            Type type = FindType("nadena.dev.modular_avatar.core.ModularAvatarObjectToggle");
            if (type == null) yield break;
            foreach (Component c in avatarRoot.GetComponentsInChildren(type, true))
            {
                var objects = new List<Transform>();
                if (c != null && BodyStudioMenuIntegrator.GetMember(c, "Objects") is System.Collections.IEnumerable entries)
                    foreach (object entry in entries)
                    {
                        object reference = BodyStudioMenuIntegrator.GetMember(entry, "Object");
                        var go = reference?.GetType().GetMethod("Get", new[] { typeof(Component) })?.Invoke(reference, new object[] { c }) as GameObject;
                        if (go != null) objects.Add(go.transform);
                    }
                if (c != null) yield return (c, objects);
            }
        }
    }
}
