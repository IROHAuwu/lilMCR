using System;
using System.Collections.Generic;
using liltoon_MCR;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Pass 1 (Transforming, after nadena.dev.modular-avatar, before nadena.dev.modular-avatar.late-transform-stages):
    /// Executes on the unified post-MergeArmature / post-ScaleAdjusterPass skeleton prior to FloorAdjusterPass.
    /// Applies isolated scaling onto existing MA ScaleProxy children (and _BodyStudioScale virtual children for
    /// direct bone refs such as MA MergeArmature clothes), propagating Transform.localScale, dynamic axis-agnostic
    /// finger scaling, metric offsets, animated ScaleProxy/ScaleAdjuster curve stacking (V11), direct bone-parented
    /// accessory compensation (V13), ViewPosition sync, VRCPhysBone sync (V3), and MA Floor Adjuster prep (V12).
    /// </summary>
    public static class BodyStudioBonePass
    {
        private struct ProxySnapshot
        {
            public Component Proxy;
            public Transform Target;
            public Vector3 WorldPos;
            public int AttachmentMode;
        }

        public static BodyBonePassResult Execute(BuildContext ctx, MacaronBodyStudio studio)
        {
            var result = new BodyBonePassResult();
            if (ctx == null || ctx.AvatarRootObject == null || studio == null)
                return result;

            GameObject avatarRoot = ctx.AvatarRootObject;
            BodyBoneMap map = BodyStudioBoneResolver.Resolve(avatarRoot);
            result.BoneMap = map;

            if (!map.IsHumanoid)
            {
                Debug.LogWarning("[lilMCR Body Studio] Humanoid Animator not found; skipping skeleton pass.", studio);
                return result;
            }

            bool toggleEnabled = studio.toggle != null
                && studio.toggle.enabled
                && BodyStudioMenuIntegrator.IsModularAvatarAvailable;

            if (toggleEnabled)
            {
                return ExecuteForToggleMode(avatarRoot, studio, map, result);
            }

            BodyProtectionSettings prot = studio.protection ?? BodyProtectionSettings.Default();
            prot.Clamp();
            bool hasManualPlacement = Mathf.Abs(prot.floorOffsetY) > 1e-4f
                || prot.viewPositionOffset.sqrMagnitude > 1e-10f;
            if (studio.IsDefault() && !hasManualPlacement)
            {
                CaptureAllMatrices(avatarRoot.transform, result.PreWorldMatrices);
                foreach (var kv in result.PreWorldMatrices)
                    result.PostWorldMatrices[kv.Key] = kv.Value;
                return result;
            }

            Type tScaleAdj = BodyStudioMenuIntegrator.MAType("ModularAvatarScaleAdjuster");
            Type tFloorAdj = BodyStudioMenuIntegrator.MAType("ModularAvatarFloorAdjuster");
            Type tBoneProxy = BodyStudioMenuIntegrator.MAType("ModularAvatarBoneProxy");

            // 1. Snapshot pre-deformation state on the unified post-MA skeleton (ScaleProxy already reflects existing MA Scale Adjuster)
            var rawPreWorld = new Dictionary<Transform, Matrix4x4>(128);
            CaptureAllMatrices(avatarRoot.transform, rawPreWorld);
            foreach (var kv in rawPreWorld)
                result.PreWorldMatrices[kv.Key] = kv.Value;

            float yBefore = BodyStudioBoneResolver.MeasureFootReferenceY(avatarRoot, map, result.PreWorldMatrices);

            Vector3 viewInHead = Vector3.zero;
            bool hasViewPos = false;
            Component vrcDesc = FindVrcAvatarDescriptor(avatarRoot);
            if (prot.syncViewPosition && vrcDesc != null && map.Head != null && rawPreWorld.TryGetValue(map.Head, out Matrix4x4 headPre))
            {
                if (TryReadViewPosition(vrcDesc, out Vector3 viewLocal))
                {
                    Vector3 viewWorld = avatarRoot.transform.TransformPoint(viewLocal);
                    viewInHead = headPre.inverse.MultiplyPoint3x4(viewWorld);
                    hasViewPos = true;
                }
            }

            List<ProxySnapshot> proxySnapshots = prot.compensateBoneProxies
                ? CaptureBoneProxies(avatarRoot, tBoneProxy)
                : null;

            HashSet<Transform> skeletonSet = prot.handleDirectBoneParentedAccessories
                ? CollectSkeletonTransformSet(avatarRoot.transform, map)
                : null;

            // 2. Compute and apply bone targets top-down
            List<BodyBoneTransformTarget> targets = BodyStudioBoneResolver.ComputeBoneTargets(avatarRoot, map, studio);
            var targetBoneSet = new HashSet<Transform>();
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Bone != null) targetBoneSet.Add(targets[i].Bone);
            }
            var directRebindTargets = new Dictionary<Transform, Vector3>();
            var isolatedDeltas = new Dictionary<Transform, Vector3>();
            var mergedDupsByBone = new Dictionary<Transform, List<Transform>>();
            var processedPosDups = new HashSet<Transform>();

            for (int i = 0; i < targets.Count; i++)
            {
                BodyBoneTransformTarget t = targets[i];
                if (t.Bone == null) continue;

                bool hasPosDelta = t.LocalPositionDelta.sqrMagnitude > 1e-12f;
                bool hasScaleDelta = (t.ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f;

                if (hasPosDelta)
                {
                    t.Bone.localPosition += t.LocalPositionDelta;
                }

                if (hasScaleDelta)
                {
                    result.AppliedScaleMultipliers[t.Bone] = t.ScaleMultiplier;

                    if (t.IsIsolatedScale)
                    {
                        isolatedDeltas[t.Bone] = t.ScaleMultiplier;
                        Transform scaleProxy = FindDirectScaleProxy(t.Bone);
                        if (scaleProxy != null)
                        {
                            // Pre-existing MA Scale Adjuster already ran ScaleAdjusterPass: stack multiplicatively on ScaleProxy,
                            // and also rebind any remaining direct bone refs (e.g. MA MergeArmature clothes) onto _BodyStudioScale.
                            Vector3 stacked = Vector3.Scale(scaleProxy.localScale, t.ScaleMultiplier);
                            scaleProxy.localScale = stacked;
                            result.IsolatedBoneScales[t.Bone] = stacked;
                            directRebindTargets[t.Bone] = t.ScaleMultiplier;
                        }
                        else
                        {
                            // No pre-existing ScaleProxy: create _BodyStudioScale virtual child and rebind all SMR refs to t.Bone.
                            directRebindTargets[t.Bone] = t.ScaleMultiplier;
                            result.IsolatedBoneScales[t.Bone] = t.ScaleMultiplier;
                        }
                    }
                    else
                    {
                        t.Bone.localScale = Vector3.Scale(t.Bone.localScale, t.ScaleMultiplier);
                    }
                }

                if (hasPosDelta || (t.IsIsolatedScale && hasScaleDelta))
                {
                    List<Transform> mergedDups = CollectMergedDuplicateBones(
                        t.Bone, avatarRoot.transform, targetBoneSet, mergedDupsByBone);
                    if (mergedDups != null)
                    {
                        mergedDupsByBone[t.Bone] = mergedDups;
                        var mergedDupSet = new HashSet<Transform>(mergedDups);
                        for (int d = 0; d < mergedDups.Count; d++)
                        {
                            Transform dup = mergedDups[d];
                            if (dup == null) continue;

                            // Skip direct/nested descendants under t.Bone or another matched duplicate to avoid double-shifting.
                            if (hasPosDelta && dup.parent != null && t.Bone.parent != null
                                && dup.parent != t.Bone && !mergedDupSet.Contains(dup.parent)
                                && processedPosDups.Add(dup))
                            {
                                Vector3 worldDelta = t.Bone.parent.TransformVector(t.LocalPositionDelta);
                                dup.localPosition += dup.parent.InverseTransformVector(worldDelta);
                            }

                            if (t.IsIsolatedScale && hasScaleDelta && !isolatedDeltas.ContainsKey(dup))
                            {
                                Quaternion relativeRot = dup.parent == t.Bone
                                    ? dup.localRotation
                                    : Quaternion.Inverse(t.Bone.rotation) * dup.rotation;
                                Vector3 dupDelta = MapDeltaScaleToChildWithoutShear(relativeRot, t.ScaleMultiplier);
                                if ((dupDelta - Vector3.one).sqrMagnitude > 1e-8f)
                                {
                                    isolatedDeltas[dup] = dupDelta;
                                    result.AppliedScaleMultipliers[dup] = dupDelta;
                                    if (skeletonSet != null) skeletonSet.Add(dup);

                                    Transform dupScaleProxy = FindDirectScaleProxy(dup);
                                    if (dupScaleProxy != null)
                                    {
                                        Vector3 stacked = Vector3.Scale(dupScaleProxy.localScale, dupDelta);
                                        dupScaleProxy.localScale = stacked;
                                        result.IsolatedBoneScales[dup] = stacked;
                                        directRebindTargets[dup] = dupDelta;
                                    }
                                    else
                                    {
                                        directRebindTargets[dup] = dupDelta;
                                        result.IsolatedBoneScales[dup] = dupDelta;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (directRebindTargets.Count > 0)
            {
                RebindDirectBoneRefsToVirtualScale(avatarRoot, directRebindTargets);
            }

            // 3. Stack multiplicatively onto any existing animated ScaleProxy / MA Scale Adjuster curves (V11)
            if (result.AppliedScaleMultipliers.Count > 0)
            {
                ScaleExistingAnimatedScaleAdjusters(ctx, avatarRoot, tScaleAdj, result.AppliedScaleMultipliers);
            }

            // 4. Direct bone-parented non-bone accessories under isolated-scale bones (V13)
            if (prot.handleDirectBoneParentedAccessories && skeletonSet != null)
            {
                AdjustDirectBoneParentedAccessories(result.AppliedScaleMultipliers, result.IsolatedBoneScales, skeletonSet);
            }

            // 5. Evaluate post-deform matrices before floor shift & apply mandatory floor protection (V12)
            var propWorldNoFloor = new Dictionary<Transform, Matrix4x4>(128);
            var postWorldNoFloor = new Dictionary<Transform, Matrix4x4>(128);
            CapturePostMatrices(avatarRoot.transform, isolatedDeltas, propWorldNoFloor, postWorldNoFloor);

            float yAfter = BodyStudioBoneResolver.MeasureFootReferenceY(avatarRoot, map, postWorldNoFloor);
            float deltaYFoot = yAfter - yBefore;
            float manualFloorOffset = prot.floorOffsetY;
            // Combine automatic floorProtection and manual floorOffsetY once so deltaYFoot is never applied twice.
            float effectiveDeltaY = (prot.floorProtection ? deltaYFoot : 0f) + manualFloorOffset;
            float targetFloorY = (prot.floorProtection ? yAfter : avatarRoot.transform.position.y) + manualFloorOffset;
            result.FloorDeltaY = effectiveDeltaY;
            result.DeformedFootY = targetFloorY;

            bool hasMAFloor = tFloorAdj != null;
            if (Mathf.Abs(effectiveDeltaY) > 1e-4f)
            {
                result.FloorAdjusted = true;
                if (hasMAFloor)
                {
                    ApplyMAFloorProtection(avatarRoot, studio, tFloorAdj, effectiveDeltaY, targetFloorY);
                }
                else
                {
                    Transform pivot = BodyStudioBoneResolver.FindFloorShiftPivot(avatarRoot, map);
                    if (pivot != null)
                    {
                        pivot.position += new Vector3(0f, -effectiveDeltaY, 0f);
                    }
                }
            }

            // Populate PostWorldMatrices from live transforms (RefreshMatricesAfterFloor in Pass 2 will refresh after FloorAdjusterPass)
            CaptureAllMatrices(avatarRoot.transform, result.PostWorldMatrices);

            // Sync Animator.avatar HumanDescription skeleton positions/scales with the deformed bones BEFORE MA FloorAdjusterPass
            // runs in late-transform-stages, so VRChat Humanoid IK/retargeting matches the deformed leg/torso/arm lengths
            // (preventing calf compression/knee folding and floating feet after upload) while keeping MA's Hips floor shift intact.
            RebuildHumanoidAvatarSkeleton(ctx, avatarRoot, map);

            // 6. ViewPosition sync (+ optional manual user offset)
            if (hasViewPos && map.Head != null)
            {
                // With MA Floor Adjuster, late-transform-stages shifts both Armature and ViewPosition by -effectiveDeltaY.
                // Without MA, pivot was already shifted by -effectiveDeltaY so result.PostWorldMatrices[Head] already includes it.
                var headMatMap = (hasMAFloor && result.FloorAdjusted) ? propWorldNoFloor : result.PostWorldMatrices;
                if (headMatMap.TryGetValue(map.Head, out Matrix4x4 headPost))
                {
                    Vector3 newViewWorld = headPost.MultiplyPoint3x4(viewInHead);
                    Vector3 newViewLocal = avatarRoot.transform.InverseTransformPoint(newViewWorld) + prot.viewPositionOffset;
                    WriteViewPosition(vrcDesc, newViewLocal);
                }
            }
            else if (vrcDesc != null && prot.viewPositionOffset.sqrMagnitude > 1e-10f && TryReadViewPosition(vrcDesc, out Vector3 curView))
            {
                WriteViewPosition(vrcDesc, curView + prot.viewPositionOffset);
            }

            // 7. MA Bone Proxy similarity compensation (fallback if any unmerged BoneProxy remains)
            if (proxySnapshots != null && proxySnapshots.Count > 0)
            {
                CompensateBoneProxies(proxySnapshots, rawPreWorld, postWorldNoFloor);
            }

            // 8. VRCPhysBone & VRCPhysBoneCollider sync (no double-scaling, V3)
            if (prot.syncPhysBones)
            {
                SyncPhysBonesAndColliders(avatarRoot, rawPreWorld, propWorldNoFloor, postWorldNoFloor, result.AppliedScaleMultipliers, result.IsolatedBoneScales);
            }

            return result;
        }

        private static BodyBonePassResult ExecuteForToggleMode(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyBoneMap map,
            BodyBonePassResult result)
        {
            // Rebind any SMRs still pointing directly to an isolated bone (e.g. MA MergeArmature outfits merged after ScaleAdjusterPass)
            // onto the bone's ScaleProxy child so merged clothes also follow the in-game toggle.
            RebindMergedClothesToExistingScaleProxy(avatarRoot, map, studio);

            // Capture PreWorldMatrices on the unified post-MA skeleton (ScaleProxy already reflects existing MA Scale Adjuster)
            CaptureAllMatrices(avatarRoot.transform, result.PreWorldMatrices);
            float yBefore = BodyStudioBoneResolver.MeasureFootReferenceY(avatarRoot, map, result.PreWorldMatrices);

            // Compute target deformed PostWorldMatrices for BodyStudioClothFitPass (Custom params)
            BodyMainParams targetMain = studio.main;
            BodyFineParams targetFine = studio.fine;
            BodyProtectionSettings prot = studio.protection ?? BodyProtectionSettings.Default();
            prot.Clamp();
            var customNoFloorProt = new BodyProtectionSettings
            {
                floorProtection = false,
                floorOffsetY = 0f,
                syncViewPosition = prot.syncViewPosition,
                viewPositionOffset = prot.viewPositionOffset,
                syncPhysBones = prot.syncPhysBones,
                compensateBoneProxies = prot.compensateBoneProxies,
                handleDirectBoneParentedAccessories = prot.handleDirectBoneParentedAccessories,
            };
            BodyStudioBoneResolver.ComputePrePostBoneMatricesInternal(
                avatarRoot,
                map,
                in targetMain,
                in targetFine,
                in customNoFloorProt,
                out _,
                out Dictionary<Transform, Matrix4x4> customPostWorld,
                out _,
                out float customYAfter);

            PropagateCustomIsolatedScalesToScaleProxies(avatarRoot.transform, customPostWorld);
            foreach (var kv in customPostWorld)
                result.PostWorldMatrices[kv.Key] = kv.Value;

            // Evaluate upload-time Floor / ViewPosition at user's chosen default active toggle state
            BodyMainParams defaultMain = BodyMainParams.Default();
            BodyFineParams defaultFine = BodyFineParams.Default();
            bool hasNonDefaultStart = false;
            if (studio.toggle.mode == BodyToggleMode.Binary)
            {
                if (studio.toggle.defaultToCustom && !studio.IsDefault())
                {
                    defaultMain = studio.main;
                    defaultFine = studio.fine;
                    hasNonDefaultStart = true;
                }
            }
            else if (studio.toggle.presets != null && studio.toggle.presets.Count > 0)
            {
                int defIdx = Mathf.Clamp(studio.toggle.defaultPresetIndex, 0, studio.toggle.presets.Count - 1);
                defaultMain = studio.toggle.presets[defIdx].main;
                defaultFine = studio.toggle.presets[defIdx].fine;
                hasNonDefaultStart = !defaultMain.IsDefault() || !defaultFine.IsDefault();
            }

            Type tFloorAdj = BodyStudioMenuIntegrator.MAType("ModularAvatarFloorAdjuster");
            if ((hasNonDefaultStart && (prot.floorProtection || prot.syncViewPosition)) || Mathf.Abs(prot.floorOffsetY) > 1e-4f || prot.viewPositionOffset.sqrMagnitude > 1e-10f)
            {
                BodyStudioBoneResolver.ComputePrePostBoneMatricesInternal(
                    avatarRoot, map, in defaultMain, in defaultFine, in prot,
                    out _, out Dictionary<Transform, Matrix4x4> defPost, out _, out float defYAfter);
                PropagateCustomIsolatedScalesToScaleProxies(avatarRoot.transform, defPost);

                // Use the unshifted defYAfter returned by ComputePrePostBoneMatricesInternal (defPost is already floor-shifted).
                float defDeltaY = (prot.floorProtection ? (defYAfter - yBefore) : 0f) + prot.floorOffsetY;
                float defTargetFloorY = (prot.floorProtection ? defYAfter : avatarRoot.transform.position.y) + prot.floorOffsetY;
                result.FloorDeltaY = defDeltaY;
                result.DeformedFootY = defTargetFloorY;
                if (tFloorAdj != null && Mathf.Abs(defDeltaY) > 1e-4f)
                {
                    result.FloorAdjusted = true;
                    ApplyMAFloorProtection(avatarRoot, studio, tFloorAdj, defDeltaY, defTargetFloorY);
                }

                Component vrcDesc = FindVrcAvatarDescriptor(avatarRoot);
                if (prot.syncViewPosition && vrcDesc != null && map.Head != null
                    && result.PreWorldMatrices.TryGetValue(map.Head, out Matrix4x4 hPre)
                    && defPost.TryGetValue(map.Head, out Matrix4x4 hPost)
                    && TryReadViewPosition(vrcDesc, out Vector3 viewLocal))
                {
                    Vector3 viewInHead = hPre.inverse.MultiplyPoint3x4(avatarRoot.transform.TransformPoint(viewLocal));
                    Matrix4x4 hPostBeforeMA = result.FloorAdjusted
                        ? Matrix4x4.Translate(new Vector3(0f, defDeltaY, 0f)) * hPost
                        : hPost;
                    Vector3 newViewLocal = avatarRoot.transform.InverseTransformPoint(hPostBeforeMA.MultiplyPoint3x4(viewInHead)) + prot.viewPositionOffset;
                    WriteViewPosition(vrcDesc, newViewLocal);
                }
                else if (vrcDesc != null && prot.viewPositionOffset.sqrMagnitude > 1e-10f && TryReadViewPosition(vrcDesc, out Vector3 curView))
                {
                    WriteViewPosition(vrcDesc, curView + prot.viewPositionOffset);
                }
            }
            else
            {
                result.FloorDeltaY = customYAfter - yBefore;
                result.DeformedFootY = customYAfter;
            }

            return result;
        }

        private static void RebindMergedClothesToExistingScaleProxy(GameObject avatarRoot, BodyBoneMap map, MacaronBodyStudio studio)
        {
            var animatedIsolatedBones = CollectAnimatedIsolatedBones(avatarRoot, map, studio);
            if (animatedIsolatedBones.Count == 0) return;

            var sortedBones = new List<Transform>(animatedIsolatedBones);
            sortedBones.Sort((a, b) => GetTransformDepth(a).CompareTo(GetTransformDepth(b)));

            var proxyMap = new Dictionary<Transform, Transform>();
            var mergedDupsByBone = new Dictionary<Transform, List<Transform>>();
            for (int i = 0; i < sortedBones.Count; i++)
            {
                Transform bone = sortedBones[i];
                if (bone == null) continue;
                Transform sp = FindDirectScaleProxy(bone);
                if (sp == null) continue;
                proxyMap[bone] = sp;

                List<Transform> mergedDups = CollectMergedDuplicateBones(
                    bone, avatarRoot.transform, animatedIsolatedBones, mergedDupsByBone);
                if (mergedDups == null) continue;
                mergedDupsByBone[bone] = mergedDups;

                for (int d = 0; d < mergedDups.Count; d++)
                {
                    Transform dup = mergedDups[d];
                    if (dup == null || proxyMap.ContainsKey(dup) || animatedIsolatedBones.Contains(dup)) continue;
                    if (FindDirectScaleProxy(dup) != null) continue;
                    if ((dup.position - bone.position).sqrMagnitude <= 1e-6f
                        && Quaternion.Angle(dup.rotation, bone.rotation) <= 1f
                        && (dup.lossyScale - bone.lossyScale).sqrMagnitude <= 1e-6f)
                    {
                        proxyMap[dup] = sp;
                    }
                }
            }
            if (proxyMap.Count == 0) return;

            foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null) continue;
                Transform[] bones = smr.bones;
                if (bones == null || bones.Length == 0) continue;
                bool changed = false;
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] != null && proxyMap.TryGetValue(bones[i], out Transform sp))
                    {
                        bones[i] = sp;
                        changed = true;
                    }
                }
                if (changed) smr.bones = bones;
            }
        }

        private static int GetTransformDepth(Transform tf)
        {
            int depth = 0;
            for (Transform cur = tf; cur != null; cur = cur.parent) depth++;
            return depth;
        }

        private static bool IsMergedDuplicateOfBone(Transform candidate, string baseName)
        {
            if (candidate == null || string.IsNullOrEmpty(baseName)) return false;
            if (BodyStudioPlugin.IsVirtualScaleBone(candidate)) return false;

            string name = candidate.name;
            if (name.Length <= baseName.Length + 1) return false;
            if (!name.StartsWith(baseName, StringComparison.Ordinal)) return false;
            if (name[baseName.Length] != '$') return false;

            for (int i = baseName.Length + 1; i < name.Length; i++)
            {
                char ch = name[i];
                if (ch == '_' || ch == '.' || char.IsWhiteSpace(ch))
                    return false;
            }
            return true;
        }

        private static List<Transform> CollectMergedDuplicateBones(
            Transform bone,
            Transform avatarRoot,
            HashSet<Transform> excludedBones,
            Dictionary<Transform, List<Transform>> mergedDupsByBone)
        {
            if (bone == null || string.IsNullOrEmpty(bone.name)) return null;

            string baseName = bone.name;
            List<Transform> found = null;
            HashSet<Transform> visited = null;
            Queue<Transform> queue = null;

            void TryAdd(Transform c)
            {
                if (c == null || c == bone || (excludedBones != null && excludedBones.Contains(c))) return;
                if (!IsMergedDuplicateOfBone(c, baseName)) return;
                if (visited == null) visited = new HashSet<Transform>();
                if (!visited.Add(c)) return;
                if (found == null) found = new List<Transform>(2);
                if (queue == null) queue = new Queue<Transform>(2);
                found.Add(c);
                queue.Enqueue(c);
            }

            for (int i = 0; i < bone.childCount; i++)
                TryAdd(bone.GetChild(i));

            Transform parent = bone.parent;
            if (parent != null)
            {
                for (int i = 0; i < parent.childCount; i++)
                    TryAdd(parent.GetChild(i));

                if (mergedDupsByBone != null && mergedDupsByBone.TryGetValue(parent, out List<Transform> parentDups))
                {
                    for (int p = 0; p < parentDups.Count; p++)
                    {
                        Transform pDup = parentDups[p];
                        if (pDup == null) continue;
                        for (int i = 0; i < pDup.childCount; i++)
                            TryAdd(pDup.GetChild(i));
                    }
                }
                else if (parent != avatarRoot && !string.IsNullOrEmpty(parent.name))
                {
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        Transform pChild = parent.GetChild(i);
                        if (!IsMergedDuplicateOfBone(pChild, parent.name)) continue;
                        for (int j = 0; j < pChild.childCount; j++)
                            TryAdd(pChild.GetChild(j));
                    }
                    Transform grandParent = parent.parent;
                    if (grandParent != null)
                    {
                        for (int i = 0; i < grandParent.childCount; i++)
                        {
                            Transform gpChild = grandParent.GetChild(i);
                            if (!IsMergedDuplicateOfBone(gpChild, parent.name)) continue;
                            for (int j = 0; j < gpChild.childCount; j++)
                                TryAdd(gpChild.GetChild(j));
                        }
                    }
                }
            }

            while (queue != null && queue.Count > 0)
            {
                Transform cur = queue.Dequeue();
                for (int i = 0; i < cur.childCount; i++)
                    TryAdd(cur.GetChild(i));
            }

            return found;
        }

        internal static void PropagateCustomIsolatedScalesToScaleProxies(Transform current, Dictionary<Transform, Matrix4x4> postWorld)
        {
            if (current == null || postWorld == null) return;
            if (BodyStudioPlugin.IsVirtualScaleBone(current) && current.parent != null
                && postWorld.TryGetValue(current.parent, out Matrix4x4 parentPost))
            {
                postWorld[current] = parentPost * Matrix4x4.Scale(current.localScale);
            }
            for (int i = 0; i < current.childCount; i++)
                PropagateCustomIsolatedScalesToScaleProxies(current.GetChild(i), postWorld);
        }

        private static HashSet<Transform> CollectAnimatedIsolatedBones(GameObject avatarRoot, BodyBoneMap map, MacaronBodyStudio studio)
        {
            var set = new HashSet<Transform>();
            var prot = studio.protection ?? BodyProtectionSettings.Default();

            Action<BodyMainParams, BodyFineParams> collectFrom = (m, f) =>
            {
                var list = BodyStudioBoneResolver.ComputeBoneTargets(avatarRoot, map, in m, in f, in prot);
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Bone != null && list[i].IsIsolatedScale
                        && (list[i].ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f)
                    {
                        set.Add(list[i].Bone);
                    }
                }
            };

            if (studio.toggle.mode == BodyToggleMode.Binary)
            {
                collectFrom(studio.main, studio.fine);
            }
            else if (studio.toggle.presets != null)
            {
                int count = Mathf.Min(BodyToggleSettings.MaxPresets, studio.toggle.presets.Count);
                for (int i = 0; i < count; i++)
                {
                    var p = studio.toggle.presets[i];
                    if (p != null) collectFrom(p.main, p.fine);
                }
            }
            return set;
        }

        private static Transform FindDirectScaleProxy(Transform bone)
        {
            if (bone == null) return null;
            for (int i = 0; i < bone.childCount; i++)
            {
                Transform c = bone.GetChild(i);
                if (c != null && BodyStudioPlugin.IsVirtualScaleBone(c)
                    && !c.name.EndsWith("_BodyStudioScale", StringComparison.Ordinal))
                {
                    return c;
                }
            }
            return null;
        }

        private static void CaptureAllMatrices(Transform current, Dictionary<Transform, Matrix4x4> output)
        {
            if (current == null) return;
            output[current] = current.localToWorldMatrix;
            for (int i = 0; i < current.childCount; i++)
                CaptureAllMatrices(current.GetChild(i), output);
        }

        private static void CapturePostMatrices(
            Transform current,
            Dictionary<Transform, Vector3> isolatedDeltas,
            Dictionary<Transform, Matrix4x4> propWorld,
            Dictionary<Transform, Matrix4x4> postWorld)
        {
            if (current == null) return;
            Matrix4x4 w = current.localToWorldMatrix;
            propWorld[current] = w;

            // For isolated-scale bones, reflect deltaScale in postWorld[bone] for PhysBone/BoneProxy compensation;
            // cloth skinning uses live hierarchy matrices (RefreshMatricesAfterFloor in Pass 2).
            if (isolatedDeltas.TryGetValue(current, out Vector3 delta))
                postWorld[current] = w * Matrix4x4.Scale(delta);
            else
                postWorld[current] = w;

            for (int i = 0; i < current.childCount; i++)
                CapturePostMatrices(current.GetChild(i), isolatedDeltas, propWorld, postWorld);
        }

        private static void RebindDirectBoneRefsToVirtualScale(GameObject avatarRoot, Dictionary<Transform, Vector3> isoTargets)
        {
            // Collect only bones that still have direct SkinnedMeshRenderer.bones references
            var neededBones = new HashSet<Transform>();
            var smrs = avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int s = 0; s < smrs.Length; s++)
            {
                SkinnedMeshRenderer smr = smrs[s];
                if (smr == null) continue;
                Transform[] bones = smr.bones;
                if (bones == null) continue;
                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b] != null && isoTargets.ContainsKey(bones[b]))
                        neededBones.Add(bones[b]);
                }
            }
            if (neededBones.Count == 0) return;

            var virtualMap = new Dictionary<Transform, Transform>(neededBones.Count);
            foreach (Transform bone in neededBones)
            {
                Vector3 delta = isoTargets[bone];
                string vName = bone.name + "_BodyStudioScale";
                Transform existing = bone.Find(vName);
                if (existing != null)
                {
                    existing.localScale = Vector3.Scale(existing.localScale, delta);
                    virtualMap[bone] = existing;
                }
                else
                {
                    var vGo = new GameObject(vName);
                    Transform vt = vGo.transform;
                    vt.SetParent(bone, false);
                    vt.localPosition = Vector3.zero;
                    vt.localRotation = Quaternion.identity;
                    vt.localScale = delta;
                    Type pbBlocker = BodyStudioMenuIntegrator.MAType("ModularAvatarPBBlocker");
                    if (pbBlocker != null) vGo.AddComponent(pbBlocker);
                    virtualMap[bone] = vt;
                }
            }

            for (int s = 0; s < smrs.Length; s++)
            {
                SkinnedMeshRenderer smr = smrs[s];
                if (smr == null) continue;
                Transform[] bones = smr.bones;
                if (bones == null || bones.Length == 0) continue;
                bool changed = false;
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] != null && virtualMap.TryGetValue(bones[i], out Transform vt))
                    {
                        bones[i] = vt;
                        changed = true;
                    }
                }
                if (changed) smr.bones = bones;
            }
        }

        private static void ScaleExistingAnimatedScaleAdjusters(
            BuildContext ctx,
            GameObject avatarRoot,
            Type tScaleAdj,
            Dictionary<Transform, Vector3> appliedScales)
        {
            var session = new MacaronBuildClipUtility.BuildClipSession(
                avatarRoot,
                o => ctx.IsTemporaryAsset(o),
                o => ctx.AssetSaver.SaveAsset(o));

            var scaledBindings = new HashSet<string>(StringComparer.Ordinal);
            var warnedClips = new HashSet<string>();
            var clonedClips = new Dictionary<AnimationClip, AnimationClip>();

            void ProcessController(RuntimeAnimatorController rc, Transform basis)
            {
                if (rc == null || basis == null) return;
                foreach (AnimationClip clip in rc.animationClips)
                {
                    if (clip == null) continue;
                    EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                    if (bindings == null || bindings.Length == 0) continue;

                    AnimationClip writable = null;
                    for (int i = 0; i < bindings.Length; i++)
                    {
                        EditorCurveBinding b = bindings[i];
                        if (string.IsNullOrEmpty(b.propertyName)) continue;

                        Transform targetBone = null;
                        int axis = -1;

                        if (tScaleAdj != null && b.type == tScaleAdj)
                        {
                            axis = ParseScaleAxis(b.propertyName);
                            if (axis >= 0)
                            {
                                Transform t = string.IsNullOrEmpty(b.path) ? basis : basis.Find(b.path);
                                if (t != null && appliedScales.ContainsKey(t)) targetBone = t;
                            }
                        }
                        else if (b.type == typeof(Transform))
                        {
                            axis = ParseTransformLocalScaleAxis(b.propertyName);
                            if (axis >= 0)
                            {
                                Transform t = string.IsNullOrEmpty(b.path) ? basis : basis.Find(b.path);
                                if (t != null && BodyStudioPlugin.IsVirtualScaleBone(t)
                                    && !t.name.EndsWith("_BodyStudioScale", StringComparison.Ordinal)
                                    && t.parent != null && appliedScales.ContainsKey(t.parent))
                                {
                                    targetBone = t.parent;
                                }
                            }
                        }

                        if (targetBone == null || axis < 0) continue;
                        float factor = appliedScales[targetBone][axis];
                        if (Mathf.Approximately(factor, 1f)) continue;

                        string bindingKey = clip.GetInstanceID() + "|" + b.path + "|" + b.type.FullName + "|" + b.propertyName;
                        if (!scaledBindings.Add(bindingKey)) continue;

                        AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve == null || curve.length == 0) continue;

                        if (writable == null) writable = session.GetWritableClip(clip);
                        if (writable == null) continue;
                        if (writable != clip) clonedClips[clip] = writable;

                        Keyframe[] keys = curve.keys;
                        for (int k = 0; k < keys.Length; k++)
                        {
                            keys[k].value *= factor;
                            keys[k].inTangent *= factor;
                            keys[k].outTangent *= factor;
                        }
                        AnimationUtility.SetEditorCurve(writable, b, new AnimationCurve(keys));

                        string warnKey = clip.name + "|" + targetBone.name;
                        if (warnedClips.Add(warnKey))
                        {
                            Debug.LogWarning("[lilMCR Body Studio] Scaled existing MA Scale Adjuster animation curve in clip '"
                                + clip.name + "' for bone '" + targetBone.name + "' to maintain additive compatibility.");
                        }
                    }
                }
            }

            foreach (Animator anim in avatarRoot.GetComponentsInChildren<Animator>(true))
            {
                if (anim != null && anim.runtimeAnimatorController != null)
                    ProcessController(anim.runtimeAnimatorController, anim.transform);
            }

            Component vrcDesc = FindVrcAvatarDescriptor(avatarRoot);
            if (vrcDesc != null)
            {
                using (var so = new SerializedObject(vrcDesc))
                {
                    foreach (string field in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                    {
                        SerializedProperty layers = so.FindProperty(field);
                        if (layers == null || !layers.isArray) continue;
                        for (int i = 0; i < layers.arraySize; i++)
                        {
                            SerializedProperty elem = layers.GetArrayElementAtIndex(i);
                            SerializedProperty isDef = elem.FindPropertyRelative("isDefault");
                            if (isDef != null && isDef.boolValue) continue;
                            var rc = elem.FindPropertyRelative("animatorController")?.objectReferenceValue as RuntimeAnimatorController;
                            if (rc != null) ProcessController(rc, avatarRoot.transform);
                        }
                    }
                }
            }

            var mergeTargets = new List<(Component merge, RuntimeAnimatorController rc)>();
            Type tMerge = BodyStudioMenuIntegrator.MAType("ModularAvatarMergeAnimator");
            if (tMerge != null)
            {
                foreach (Component merge in avatarRoot.GetComponentsInChildren(tMerge, true))
                {
                    if (merge == null || !merge.gameObject.activeInHierarchy) continue;
                    var rc = BodyStudioMenuIntegrator.GetMember(merge, "animator") as RuntimeAnimatorController;
                    if (rc == null) continue;
                    Transform basis = avatarRoot.transform;
                    object mode = BodyStudioMenuIntegrator.GetMember(merge, "pathMode");
                    if (mode != null && Convert.ToInt32(mode) == 0)
                    {
                        basis = merge.transform;
                        object refObj = BodyStudioMenuIntegrator.GetMember(merge, "relativePathRoot");
                        var getMethod = refObj != null ? refObj.GetType().GetMethod("Get", new[] { typeof(Component) }) : null;
                        var go = getMethod != null ? getMethod.Invoke(refObj, new object[] { merge }) as GameObject : null;
                        if (go != null) basis = go.transform;
                    }
                    ProcessController(rc, basis);
                    mergeTargets.Add((merge, rc));
                }
            }

            session.CommitRebindings();

            if (clonedClips.Count > 0 && mergeTargets.Count > 0)
            {
                var reboundMergeControllers = new Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>();
                for (int i = 0; i < mergeTargets.Count; i++)
                {
                    var entry = mergeTargets[i];
                    if (!reboundMergeControllers.TryGetValue(entry.rc, out RuntimeAnimatorController rebound))
                    {
                        rebound = MacaronBuildClipUtility.RebindOneController(
                            entry.rc,
                            clonedClips,
                            o => ctx.IsTemporaryAsset(o),
                            o => ctx.AssetSaver.SaveAsset(o));
                        reboundMergeControllers[entry.rc] = rebound;
                    }
                    if (rebound != null && rebound != entry.rc)
                    {
                        BodyStudioMenuIntegrator.SetMember(entry.merge, "animator", rebound, true);
                    }
                }
            }
        }

        private static int ParseScaleAxis(string propertyName)
        {
            if (propertyName == "m_Scale.x" || propertyName == "Scale.x") return 0;
            if (propertyName == "m_Scale.y" || propertyName == "Scale.y") return 1;
            if (propertyName == "m_Scale.z" || propertyName == "Scale.z") return 2;
            return -1;
        }

        private static int ParseTransformLocalScaleAxis(string propertyName)
        {
            if (propertyName == "m_LocalScale.x") return 0;
            if (propertyName == "m_LocalScale.y") return 1;
            if (propertyName == "m_LocalScale.z") return 2;
            return -1;
        }

        private static void AdjustDirectBoneParentedAccessories(
            Dictionary<Transform, Vector3> appliedScales,
            Dictionary<Transform, Vector3> isolatedScales,
            HashSet<Transform> skeletonSet)
        {
            foreach (var kv in isolatedScales)
            {
                Transform bone = kv.Key;
                if (bone == null) continue;
                if (!appliedScales.TryGetValue(bone, out Vector3 deltaScale)) continue;
                if ((deltaScale - Vector3.one).sqrMagnitude <= 1e-8f) continue;

                for (int i = 0; i < bone.childCount; i++)
                {
                    Transform child = bone.GetChild(i);
                    if (child == null || skeletonSet.Contains(child)) continue;
                    if (child.name == MacaronContainer.RootName
                        || child.name.StartsWith("$", StringComparison.Ordinal)
                        || BodyStudioPlugin.IsVirtualScaleBone(child)) continue;
                    if (ContainsAnyTransform(child, skeletonSet)) continue;

                    if (!HasRigidOrNonBoneDrivenRenderer(child, bone)) continue;

                    // Preserve exact Transform path (never reparent) so m_IsActive / material animations stay valid.
                    child.localPosition = Vector3.Scale(child.localPosition, deltaScale);
                    Vector3 compScale = MapDeltaScaleToChildWithoutShear(child.localRotation, deltaScale);
                    child.localScale = Vector3.Scale(child.localScale, compScale);
                }
            }
        }

        private static bool ContainsAnyTransform(Transform root, HashSet<Transform> set)
        {
            if (root == null) return false;
            if (set.Contains(root)) return true;
            for (int i = 0; i < root.childCount; i++)
                if (ContainsAnyTransform(root.GetChild(i), set)) return true;
            return false;
        }

        private static bool HasRigidOrNonBoneDrivenRenderer(Transform subtree, Transform parentBone)
        {
            foreach (Renderer r in subtree.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (r is MeshRenderer) return true;
                if (r is SkinnedMeshRenderer smr)
                {
                    Transform[] bones = smr.bones;
                    if (bones == null || bones.Length == 0) return true;
                    bool drivenByParentBone = Array.IndexOf(bones, parentBone) >= 0;
                    if (!drivenByParentBone) return true;
                }
            }
            return false;
        }

        private static Vector3 MapDeltaScaleToChildWithoutShear(Quaternion childLocalRot, Vector3 parentDeltaScale)
        {
            Vector3[] axes =
            {
                childLocalRot * Vector3.right,
                childLocalRot * Vector3.up,
                childLocalRot * Vector3.forward,
            };

            bool axisAligned = true;
            var mapped = Vector3.one;
            var used = new bool[3];
            for (int i = 0; i < 3; i++)
            {
                int best = BodyStudioBoneResolver.ArgMaxAbs(axes[i]);
                if (Mathf.Abs(axes[i][best]) < 0.96f || used[best])
                {
                    axisAligned = false;
                    break;
                }
                used[best] = true;
                mapped[i] = parentDeltaScale[best];
            }

            if (axisAligned) return mapped;

            float gm = Mathf.Pow(Mathf.Max(1e-6f, parentDeltaScale.x * parentDeltaScale.y * parentDeltaScale.z), 1f / 3f);
            return Vector3.one * gm;
        }

        private static HashSet<Transform> CollectSkeletonTransformSet(Transform avatarRoot, BodyBoneMap map)
        {
            var set = new HashSet<Transform>();
            void AddWithAncestors(Transform t)
            {
                while (t != null && t != avatarRoot)
                {
                    if (!set.Add(t)) break;
                    t = t.parent;
                }
            }

            Transform[] core =
            {
                map.Hips, map.Spine, map.Chest, map.UpperChest, map.Neck, map.Head,
                map.LeftShoulder, map.LeftUpperArm, map.LeftLowerArm, map.LeftHand,
                map.RightShoulder, map.RightUpperArm, map.RightLowerArm, map.RightHand,
                map.LeftUpperLeg, map.LeftLowerLeg, map.LeftFoot, map.LeftToes,
                map.RightUpperLeg, map.RightLowerLeg, map.RightFoot, map.RightToes,
            };
            foreach (Transform t in core) AddWithAncestors(t);
            foreach (Transform t in map.LeftFingers) AddWithAncestors(t);
            foreach (Transform t in map.RightFingers) AddWithAncestors(t);
            foreach (Transform t in map.LeftBreastChain) AddWithAncestors(t);
            foreach (Transform t in map.RightBreastChain) AddWithAncestors(t);
            foreach (Transform t in map.LeftHipAuxBones) AddWithAncestors(t);
            foreach (Transform t in map.RightHipAuxBones) AddWithAncestors(t);

            foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.bones == null) continue;
                foreach (Transform b in smr.bones) AddWithAncestors(b);
            }
            return set;
        }

        private static void ApplyMAFloorProtection(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            Type tFloorAdj,
            float deltaYFoot,
            float deformedFootY)
        {
            Component[] existing = avatarRoot.GetComponentsInChildren(tFloorAdj, true);
            if (existing != null && existing.Length > 0)
            {
                // IRON RULE: Preserve existing ModularAvatarFloorAdjuster (high heels, custom floor); shift additively.
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] == null) continue;
                    Vector3 p = existing[i].transform.position;
                    p.y += deltaYFoot;
                    existing[i].transform.position = p;
                }
                return;
            }

            // Never mutate <AvatarRoot>/lilMCR Transform; create child under lilMCR_BodyStudio.
            var floorGo = new GameObject("lilMCR_BodyStudio_Floor");
            floorGo.transform.SetParent(studio.transform, false);
            floorGo.transform.position = new Vector3(avatarRoot.transform.position.x, deformedFootY, avatarRoot.transform.position.z);
            floorGo.AddComponent(tFloorAdj);
        }

        private static List<ProxySnapshot> CaptureBoneProxies(GameObject avatarRoot, Type tBoneProxy)
        {
            var list = new List<ProxySnapshot>();
            if (tBoneProxy == null) return list;

            foreach (Component p in avatarRoot.GetComponentsInChildren(tBoneProxy, true))
            {
                if (p == null) continue;
                var target = BodyStudioMenuIntegrator.GetMember(p, "target") as Transform;
                if (target == null) continue;
                object modeObj = BodyStudioMenuIntegrator.GetMember(p, "attachmentMode");
                int mode = modeObj != null ? Convert.ToInt32(modeObj) : 0;
                list.Add(new ProxySnapshot
                {
                    Proxy = p,
                    Target = target,
                    WorldPos = p.transform.position,
                    AttachmentMode = mode,
                });
            }
            return list;
        }

        private static void CompensateBoneProxies(
            List<ProxySnapshot> proxies,
            Dictionary<Transform, Matrix4x4> rawPreWorld,
            Dictionary<Transform, Matrix4x4> postWorldNoFloor)
        {
            for (int i = 0; i < proxies.Count; i++)
            {
                ProxySnapshot snap = proxies[i];
                if (snap.Proxy == null || snap.Target == null) continue;
                if (!rawPreWorld.TryGetValue(snap.Target, out Matrix4x4 preT)
                    || !postWorldNoFloor.TryGetValue(snap.Target, out Matrix4x4 postT))
                    continue;

                bool keepPos = snap.AttachmentMode == 2 || snap.AttachmentMode == 3;
                if (keepPos && !snap.Proxy.transform.IsChildOf(snap.Target))
                {
                    Vector3 localInTarget = preT.inverse.MultiplyPoint3x4(snap.WorldPos);
                    snap.Proxy.transform.position = postT.MultiplyPoint3x4(localInTarget);
                }

                float targetRatio = GeomMeanScale(postT) / Mathf.Max(1e-6f, GeomMeanScale(preT));
                float parentRatio = 1f;
                Transform parent = snap.Proxy.transform.parent;
                if (parent != null && rawPreWorld.TryGetValue(parent, out Matrix4x4 preP) && postWorldNoFloor.TryGetValue(parent, out Matrix4x4 postP))
                {
                    parentRatio = GeomMeanScale(postP) / Mathf.Max(1e-6f, GeomMeanScale(preP));
                }

                float compScale = targetRatio / Mathf.Max(1e-6f, parentRatio);
                if (Mathf.Abs(compScale - 1f) > 1e-4f)
                {
                    snap.Proxy.transform.localScale *= compScale;
                }
            }
        }

        private static void SyncPhysBonesAndColliders(
            GameObject avatarRoot,
            Dictionary<Transform, Matrix4x4> rawPreWorld,
            Dictionary<Transform, Matrix4x4> propWorldNoFloor,
            Dictionary<Transform, Matrix4x4> postWorldNoFloor,
            Dictionary<Transform, Vector3> appliedScales,
            Dictionary<Transform, Vector3> isolatedScales)
        {
            foreach (Component comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null) continue;
                string tn = comp.GetType().Name;
                if (tn == "VRCPhysBone")
                {
                    using (var so = new SerializedObject(comp))
                    {
                        SerializedProperty rootProp = so.FindProperty("rootTransform");
                        SerializedProperty radProp = so.FindProperty("radius");
                        if (radProp == null) continue;

                        Transform effectiveTarget = (rootProp != null && rootProp.objectReferenceValue is Transform rt)
                            ? rt
                            : comp.transform;

                        if (!rawPreWorld.TryGetValue(effectiveTarget, out Matrix4x4 preT)
                            || !propWorldNoFloor.TryGetValue(effectiveTarget, out Matrix4x4 propT)
                            || !postWorldNoFloor.TryGetValue(effectiveTarget, out Matrix4x4 postT))
                            continue;

                        float sTarget = GeomMeanScale(postT) / Mathf.Max(1e-6f, GeomMeanScale(preT));
                        float sInherited = GeomMeanScale(propT) / Mathf.Max(1e-6f, GeomMeanScale(preT));
                        float ratio = sTarget / Mathf.Max(1e-6f, sInherited);
                        if (Mathf.Abs(ratio - 1f) > 1e-4f)
                        {
                            radProp.floatValue *= ratio;
                            so.ApplyModifiedPropertiesWithoutUndo();
                        }
                    }
                }
                else if (tn == "VRCPhysBoneCollider")
                {
                    using (var so = new SerializedObject(comp))
                    {
                        SerializedProperty rootProp = so.FindProperty("rootTransform");
                        SerializedProperty radProp = so.FindProperty("radius");
                        SerializedProperty heightProp = so.FindProperty("height");
                        SerializedProperty posProp = so.FindProperty("position");
                        if (radProp == null) continue;

                        Transform effectiveTarget = (rootProp != null && rootProp.objectReferenceValue is Transform rt)
                            ? rt
                            : comp.transform;

                        if (!rawPreWorld.TryGetValue(effectiveTarget, out Matrix4x4 preT)
                            || !propWorldNoFloor.TryGetValue(effectiveTarget, out Matrix4x4 propT)
                            || !postWorldNoFloor.TryGetValue(effectiveTarget, out Matrix4x4 postT))
                            continue;

                        float sInherited = GeomMeanScale(propT) / Mathf.Max(1e-6f, GeomMeanScale(preT));
                        float sTarget = GeomMeanScale(postT) / Mathf.Max(1e-6f, GeomMeanScale(preT));
                        float ratio = sTarget / Mathf.Max(1e-6f, sInherited);

                        if (Mathf.Abs(ratio - 1f) > 1e-4f)
                        {
                            radProp.floatValue *= ratio;
                            if (heightProp != null) heightProp.floatValue *= ratio;
                            if (posProp != null
                                && isolatedScales.ContainsKey(effectiveTarget)
                                && appliedScales.TryGetValue(effectiveTarget, out Vector3 isoDelta))
                            {
                                posProp.vector3Value = Vector3.Scale(posProp.vector3Value, isoDelta);
                            }
                            so.ApplyModifiedPropertiesWithoutUndo();
                        }
                    }
                }
            }
        }

        private static float GeomMeanScale(Matrix4x4 m)
        {
            float sx = new Vector3(m.m00, m.m10, m.m20).magnitude;
            float sy = new Vector3(m.m01, m.m11, m.m21).magnitude;
            float sz = new Vector3(m.m02, m.m12, m.m22).magnitude;
            return Mathf.Pow(Mathf.Max(1e-12f, sx * sy * sz), 1f / 3f);
        }

        private static Component FindVrcAvatarDescriptor(GameObject avatarRoot)
        {
            foreach (Component c in avatarRoot.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "VRCAvatarDescriptor") return c;
            }
            return null;
        }

        private static bool TryReadViewPosition(Component vrcDesc, out Vector3 viewPos)
        {
            using (var so = new SerializedObject(vrcDesc))
            {
                SerializedProperty p = so.FindProperty("ViewPosition");
                if (p != null)
                {
                    viewPos = p.vector3Value;
                    return true;
                }
            }
            viewPos = Vector3.zero;
            return false;
        }

        private static void WriteViewPosition(Component vrcDesc, Vector3 viewPos)
        {
            using (var so = new SerializedObject(vrcDesc))
            {
                SerializedProperty p = so.FindProperty("ViewPosition");
                if (p != null)
                {
                    p.vector3Value = viewPos;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        private static void RebuildHumanoidAvatarSkeleton(BuildContext ctx, GameObject avatarRoot, BodyBoneMap map)
        {
            Animator anim = map != null && map.Animator != null ? map.Animator : avatarRoot.GetComponent<Animator>();
            if (anim == null || !anim.isHuman || anim.avatar == null) return;

            Avatar srcAvatar = anim.avatar;
            HumanDescription desc = srcAvatar.humanDescription;
            if (desc.skeleton == null || desc.skeleton.Length == 0 || desc.human == null || desc.human.Length == 0)
                return;

            System.Reflection.FieldInfo parentNameField = typeof(SkeletonBone).GetField(
                "parentName",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

            var byName = new Dictionary<string, int>(StringComparer.Ordinal);
            var mappedLive = new Transform[desc.skeleton.Length];
            var usedLive = new HashSet<Transform>();
            var skeletonIndicesByName = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            mappedLive[0] = avatarRoot.transform;
            usedLive.Add(avatarRoot.transform);
            byName[desc.skeleton[0].name] = 0;

            for (int i = 1; i < desc.skeleton.Length; i++)
            {
                string sn = desc.skeleton[i].name;
                if (string.IsNullOrEmpty(sn)) continue;
                if (!skeletonIndicesByName.TryGetValue(sn, out List<int> list))
                {
                    list = new List<int>(1);
                    skeletonIndicesByName[sn] = list;
                }
                list.Add(i);
            }

            // Pass A: map Humanoid bones via HumanDescription.human + Animator.GetBoneTransform first so
            // duplicate sibling "Armature" / outfit bones can never claim the avatar skeleton slots.
            var humanByBoneName = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var mappedHumanTransforms = new List<Transform>(desc.human.Length);
            string[] traitNames = HumanTrait.BoneName;
            var humanEnumByName = new Dictionary<string, HumanBodyBones>(traitNames.Length, StringComparer.Ordinal);
            for (int h = 0; h < traitNames.Length && h < (int)HumanBodyBones.LastBone; h++)
            {
                humanEnumByName[traitNames[h]] = (HumanBodyBones)h;
            }
            for (int h = 0; h < desc.human.Length; h++)
            {
                HumanBone hb = desc.human[h];
                if (string.IsNullOrEmpty(hb.boneName) || string.IsNullOrEmpty(hb.humanName)) continue;
                if (!humanEnumByName.TryGetValue(hb.humanName, out HumanBodyBones boneEnum)) continue;
                Transform bt = anim.GetBoneTransform(boneEnum);
                if (bt != null && bt != avatarRoot.transform)
                {
                    humanByBoneName[hb.boneName] = bt;
                    mappedHumanTransforms.Add(bt);
                }
            }

            for (int i = 1; i < desc.skeleton.Length; i++)
            {
                string boneName = desc.skeleton[i].name;
                if (!string.IsNullOrEmpty(boneName)
                    && humanByBoneName.TryGetValue(boneName, out Transform ht)
                    && ht != null
                    && usedLive.Add(ht))
                {
                    mappedLive[i] = ht;
                }
            }

            // Pass A2: walk upward from every mapped Humanoid bone to avatarRoot to recover the true
            // ancestor chain (e.g. the real "Armature" or intermediate bones) before any name-based Find.
            for (int m = 0; m < mappedHumanTransforms.Count; m++)
            {
                Transform cur = mappedHumanTransforms[m].parent;
                while (cur != null && cur != avatarRoot.transform)
                {
                    if (!usedLive.Contains(cur) && skeletonIndicesByName.TryGetValue(cur.name, out List<int> candidates))
                    {
                        for (int c = 0; c < candidates.Count; c++)
                        {
                            int idx = candidates[c];
                            if (mappedLive[idx] == null && usedLive.Add(cur))
                            {
                                mappedLive[idx] = cur;
                                break;
                            }
                        }
                    }
                    cur = cur.parent;
                }
            }

            // Pass B: resolve remaining non-humanoid entries via parentName + direct child Find.
            bool anyUnmapped = false;
            for (int i = 1; i < desc.skeleton.Length; i++)
            {
                SkeletonBone sb = desc.skeleton[i];
                if (mappedLive[i] == null && parentNameField != null)
                {
                    string parentName = parentNameField.GetValue(sb) as string;
                    if (!string.IsNullOrEmpty(parentName) && byName.TryGetValue(parentName, out int parentIdx) && mappedLive[parentIdx] != null)
                    {
                        Transform found = mappedLive[parentIdx].Find(sb.name);
                        if (found != null && usedLive.Add(found))
                            mappedLive[i] = found;
                    }
                }
                if (mappedLive[i] == null) anyUnmapped = true;
                if (mappedLive[i] != null || !byName.ContainsKey(sb.name))
                    byName[sb.name] = i;
            }

            // Pass C: unique BFS name match under avatarRoot as final fallback (skip ambiguous duplicate names).
            if (anyUnmapped)
            {
                var bfsByName = new Dictionary<string, Transform>(StringComparer.Ordinal);
                var ambiguousNames = new HashSet<string>(StringComparer.Ordinal);
                var queue = new Queue<Transform>();
                queue.Enqueue(avatarRoot.transform);
                while (queue.Count > 0)
                {
                    Transform cur = queue.Dequeue();
                    for (int c = 0; c < cur.childCount; c++)
                    {
                        Transform child = cur.GetChild(c);
                        if (child == null) continue;
                        queue.Enqueue(child);
                        if (ambiguousNames.Contains(child.name)) continue;
                        if (bfsByName.ContainsKey(child.name))
                        {
                            bfsByName.Remove(child.name);
                            ambiguousNames.Add(child.name);
                        }
                        else
                        {
                            bfsByName[child.name] = child;
                        }
                    }
                }

                for (int i = 1; i < desc.skeleton.Length; i++)
                {
                    if (mappedLive[i] != null) continue;
                    string boneName = desc.skeleton[i].name;
                    if (!string.IsNullOrEmpty(boneName)
                        && bfsByName.TryGetValue(boneName, out Transform bt)
                        && bt != null
                        && usedLive.Add(bt))
                    {
                        mappedLive[i] = bt;
                    }
                }
            }

            // Skip rebuild if no skeleton bone changed meaningfully relative to the existing avatar description.
            // Preserve the FBX-calibrated T-Pose rotation (sb.rotation); only update position and scale.
            bool anyChanged = false;
            var skeletonCopy = (SkeletonBone[])desc.skeleton.Clone();
            for (int i = 1; i < skeletonCopy.Length; i++)
            {
                Transform live = mappedLive[i];
                if (live == null) continue;
                SkeletonBone sb = skeletonCopy[i];
                if ((sb.position - live.localPosition).sqrMagnitude > 1e-10f
                    || (sb.scale - live.localScale).sqrMagnitude > 1e-8f)
                {
                    sb.position = live.localPosition;
                    sb.scale = live.localScale;
                    skeletonCopy[i] = sb;
                    anyChanged = true;
                }
            }
            if (!anyChanged) return;

            var poseBackup = new List<(Transform tf, Vector3 pos, Quaternion rot, Vector3 scale)>(skeletonCopy.Length);
            GameObject proxyRoot = null;
            try
            {
                var proxyByLive = new Dictionary<Transform, Transform>(skeletonCopy.Length);
                var validNames = new HashSet<string>(StringComparer.Ordinal);
                var keptSkeleton = new List<SkeletonBone>(skeletonCopy.Length);
                SkeletonBone rootSb = skeletonCopy[0];
                rootSb.position = Vector3.zero;
                rootSb.rotation = Quaternion.identity;
                rootSb.scale = Vector3.one;
                skeletonCopy[0] = rootSb;
                keptSkeleton.Add(rootSb);
                proxyRoot = new GameObject(rootSb.name);
                proxyRoot.transform.localPosition = Vector3.zero;
                proxyRoot.transform.localRotation = Quaternion.identity;
                proxyRoot.transform.localScale = Vector3.one;
                proxyByLive[avatarRoot.transform] = proxyRoot.transform;

                // Order mapped bones by hierarchy depth from avatarRoot so parents are always built before children
                // even when desc.skeleton is not strictly topologically sorted.
                var orderedIndices = new List<(int idx, int depth)>(skeletonCopy.Length);
                for (int i = 1; i < skeletonCopy.Length; i++)
                {
                    Transform live = mappedLive[i];
                    if (live == null || live.parent == null) continue;
                    int depth = 0;
                    Transform cur = live;
                    while (cur != null && cur != avatarRoot.transform)
                    {
                        depth++;
                        cur = cur.parent;
                    }
                    if (cur == avatarRoot.transform)
                        orderedIndices.Add((i, depth));
                }
                orderedIndices.Sort((a, b) => a.depth != b.depth ? a.depth.CompareTo(b.depth) : a.idx.CompareTo(b.idx));

                for (int k = 0; k < orderedIndices.Count; k++)
                {
                    int idx = orderedIndices[k].idx;
                    Transform live = mappedLive[idx];
                    if (!proxyByLive.TryGetValue(live.parent, out Transform proxyParent)) continue;
                    SkeletonBone sb = skeletonCopy[idx];
                    string boneName = string.IsNullOrEmpty(sb.name) ? live.name : sb.name;
                    var go = new GameObject(boneName);
                    Transform pt = go.transform;
                    pt.SetParent(proxyParent, false);
                    // Preserve calibrated T-Pose rotation from skeletonCopy (never inject scene A-Pose live.localRotation).
                    pt.localPosition = sb.position;
                    pt.localRotation = sb.rotation;
                    pt.localScale = sb.scale;
                    proxyByLive[live] = pt;
                    validNames.Add(boneName);
                    keptSkeleton.Add(sb);
                    poseBackup.Add((live, live.localPosition, live.localRotation, live.localScale));
                }

                // Keep only valid human bone & skeleton entries while preserving all muscle limits & twist/stretch settings.
                var keptHuman = new List<HumanBone>(desc.human.Length);
                for (int i = 0; i < desc.human.Length; i++)
                {
                    if (validNames.Contains(desc.human[i].boneName))
                        keptHuman.Add(desc.human[i]);
                }
                desc.human = keptHuman.ToArray();
                desc.skeleton = keptSkeleton.ToArray();

                Avatar rebuilt = AvatarBuilder.BuildHumanAvatar(proxyRoot, desc);
                if (rebuilt == null || !rebuilt.isValid || !rebuilt.isHuman)
                {
                    if (rebuilt != null) UnityEngine.Object.DestroyImmediate(rebuilt);
                    Debug.LogWarning("[lilMCR Body Studio] Failed to rebuild Humanoid Avatar skeleton; keeping original avatar.");
                    return;
                }

                rebuilt.name = srcAvatar.name + "_BodyStudio";
                ctx.AssetSaver.SaveAsset(rebuilt);
                anim.avatar = null;
                anim.avatar = rebuilt;

                // Restore live deformed bone transforms in case assigning anim.avatar rebinds rest pose in edit mode.
                for (int i = 0; i < poseBackup.Count; i++)
                {
                    var snap = poseBackup[i];
                    if (snap.tf == null) continue;
                    snap.tf.localPosition = snap.pos;
                    snap.tf.localRotation = snap.rot;
                    snap.tf.localScale = snap.scale;
                }

#if LILMCR_BODYSTUDIO_DIAG
                LogLegDiag("Pass1-AfterRebuild", anim, map);
#endif
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[lilMCR Body Studio] RebuildHumanoidAvatarSkeleton failed: " + ex.Message);
            }
            finally
            {
                if (proxyRoot != null) UnityEngine.Object.DestroyImmediate(proxyRoot);
            }
        }

#if LILMCR_BODYSTUDIO_DIAG
        internal static void LogLegDiag(string stage, Animator anim, BodyBoneMap map)
        {
            if (anim == null || map == null) return;
            Avatar av = anim.avatar;
            string lUp = FormatLegBone(map.LeftUpperLeg);
            string lLo = FormatLegBone(map.LeftLowerLeg);
            string lFt = FormatLegBone(map.LeftFoot);
            string skInfo = "no-avatar";
            if (av != null && av.humanDescription.skeleton != null)
            {
                var sk = av.humanDescription.skeleton;
                string FindSk(Transform tf)
                {
                    if (tf == null) return "null";
                    for (int i = 0; i < sk.Length; i++)
                        if (sk[i].name == tf.name)
                            return $"{sk[i].name} pos={sk[i].position:F4} scl={sk[i].scale:F4}";
                    return $"{tf.name}:missing";
                }
                skInfo = $"root={sk[0].name}, {FindSk(map.LeftUpperLeg)}, {FindSk(map.LeftLowerLeg)}, {FindSk(map.LeftFoot)}, transDoF={av.humanDescription.hasTranslationDoF}";
            }
            Debug.Log($"[lilMCR Body Studio Diag][{stage}] avatar={(av != null ? av.name : "null")} valid={(av != null && av.isValid)} human={(av != null && av.isHuman)} | live: {lUp}; {lLo}; {lFt} | skel: {skInfo}");
        }

        private static string FormatLegBone(Transform tf)
        {
            if (tf == null) return "null";
            Transform bs = tf.Find(tf.name + "_BodyStudioScale");
            string bsStr = bs != null ? $" bsScale={bs.localScale:F4}" : "";
            return $"{tf.name} pos={tf.localPosition:F4} scl={tf.localScale:F4}{bsStr}";
        }
#endif

        internal static Vector3 ReadMAScale(Component scaleAdj)
        {
            object val = BodyStudioMenuIntegrator.GetMember(scaleAdj, "Scale")
                ?? BodyStudioMenuIntegrator.GetMember(scaleAdj, "m_Scale");
            return val is Vector3 v ? v : Vector3.one;
        }

        internal static void WriteMAScale(Component scaleAdj, Vector3 scale)
        {
            if (!BodyStudioMenuIntegrator.SetMember(scaleAdj, "Scale", scale, false))
                BodyStudioMenuIntegrator.SetMember(scaleAdj, "m_Scale", scale, true);
        }
    }
}
