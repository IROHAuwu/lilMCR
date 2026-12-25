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

        public static BodyBonePassResult Execute(
            BuildContext ctx,
            MacaronBodyStudio studio,
            Dictionary<Transform, Transform> preMaBoneMap = null,
            HashSet<Transform> outfitSwitches = null)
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
                return ExecuteForToggleMode(ctx, avatarRoot, studio, map, result, preMaBoneMap, outfitSwitches);
            }

            BodyProtectionSettings prot = studio.protection ?? BodyProtectionSettings.Default();
            prot.Clamp();
            bool hasManualPlacement = Mathf.Abs(prot.floorOffsetY) > BodyStudioBoneResolver.BodyFloorEpsilon
                || prot.viewPositionOffset.sqrMagnitude > 1e-10f;
            if (studio.IsDefault() && !hasManualPlacement)
            {
                CaptureAllMatrices(avatarRoot.transform, result.PreWorldMatrices);
                foreach (var kv in result.PreWorldMatrices)
                    result.PostWorldMatrices[kv.Key] = kv.Value;

                // A user MA marker can move Hips even when Body Studio has no deformation.
                // Record eligible constraints without rewriting offsets, contacts or the rig.
                if (prot.syncConstraintsAndContacts && BodyStudioBoneResolver.SingleActiveFloor(
                        BodyStudioBoneResolver.FloorMarkers(avatarRoot), out _) != null)
                {
                    foreach (var kv in result.PreWorldMatrices)
                        result.PropWorldNoFloor[kv.Key] = kv.Value;
                    SyncConstraintsAndContacts(
                        avatarRoot, prot, result.PreWorldMatrices, result.PropWorldNoFloor, result.PostWorldMatrices,
                        null, null, null, result, floorOnly: true);
                }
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
                    // VRCAvatarDescriptor.ViewPosition is a world-unit offset from the avatar root
                    // (matching VRC_AvatarDescriptor.OnDrawGizmosSelected and NDMF VRChatPlatform).
                    Vector3 viewWorld = avatarRoot.transform.position + viewLocal;
                    viewInHead = headPre.inverse.MultiplyPoint3x4(viewWorld);
                    hasViewPos = true;
                }
            }

            List<ProxySnapshot> proxySnapshots = prot.compensateBoneProxies
                ? CaptureBoneProxies(avatarRoot, tBoneProxy)
                : null;

            HashSet<Transform> skeletonSet = (prot.handleDirectBoneParentedAccessories || prot.syncConstraintsAndContacts)
                ? CollectSkeletonTransformSet(avatarRoot.transform, map)
                : null;

            // 2. Compute and apply bone targets top-down
            List<BodyBoneTransformTarget> targets = BodyStudioBoneResolver.ComputeBoneTargets(avatarRoot, map, studio, preMaBoneMap);
            var targetBoneList = new List<Transform>(targets.Count);
            var targetBoneSet = new HashSet<Transform>();
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Bone != null && targetBoneSet.Add(targets[i].Bone))
                    targetBoneList.Add(targets[i].Bone);
            }

            HashSet<Transform> nonStaticBones = CollectNonStaticBones(avatarRoot);
            BuildMergedDuplicatesLookup(
                avatarRoot.transform,
                targetBoneList,
                targetBoneSet,
                preMaBoneMap,
                out Dictionary<Transform, List<Transform>> mergedDupsByBone,
                out Dictionary<Transform, Transform> targetByDup);

            var directRebindTargets = new Dictionary<Transform, Vector3>();
            var rebindDupToIsoBone = new Dictionary<Transform, Transform>();
            var rebindDupToPropBone = new Dictionary<Transform, Transform>();
            var isolatedDeltas = new Dictionary<Transform, Vector3>();
            var obliqueRotations = new Dictionary<Transform, Quaternion>();
            var skipAnimatedScaleAdjusterBones = new HashSet<Transform>();
            var processedPosDups = new HashSet<Transform>();
            var compensatedDupChildren = new HashSet<Transform>();
            var adjustedAccessoryRoots = new HashSet<Transform>();

            for (int i = 0; i < targets.Count; i++)
            {
                BodyBoneTransformTarget t = targets[i];
                if (t.Bone == null) continue;

                bool hasPosDelta = t.LocalPositionDelta.sqrMagnitude > 1e-12f;
                bool hasIsoScale = t.IsIsolatedScale && (t.ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f;
                bool hasOblique = hasIsoScale
                    && prot.enableObliqueBoneScale
                    && t.HasObliqueScaleRotation
                    && Quaternion.Angle(t.ObliqueScaleRotation, Quaternion.identity) > 1e-3f;
                Quaternion targetObliqueRot = hasOblique ? t.ObliqueScaleRotation : Quaternion.identity;
                Vector3 propScale = t.IsIsolatedScale
                    ? (t.HasPropagatedScale ? t.PropagatedScaleMultiplier : Vector3.one)
                    : t.ScaleMultiplier;
                bool hasPropScale = (propScale - Vector3.one).sqrMagnitude > 1e-8f;
                bool hasScaleDelta = hasIsoScale || hasPropScale;

                if (hasPosDelta)
                {
                    t.Bone.localPosition += t.LocalPositionDelta;
                }

                if (hasPropScale)
                {
                    t.Bone.localScale = Vector3.Scale(t.Bone.localScale, propScale);
                }

                if (hasIsoScale)
                {
                    result.AppliedScaleMultipliers[t.Bone] = t.ScaleMultiplier;
                    isolatedDeltas[t.Bone] = t.ScaleMultiplier;
                    if (hasOblique)
                    {
                        obliqueRotations[t.Bone] = targetObliqueRot;
                        result.ObliqueScaleRotations[t.Bone] = targetObliqueRot;
                    }

                    Transform scaleProxy = FindDirectScaleProxy(t.Bone);
                    if (scaleProxy != null)
                    {
                        if (hasOblique)
                        {
                            // Keep pre-existing MA ScaleProxy in t.Bone's unrotated axes (preserving its curves)
                            // and insert an oblique _BodyStudioScale child beneath ScaleProxy and t.Bone.
                            AddObliqueScaleProxies(t.Bone, t.Bone, t.ScaleMultiplier, targetObliqueRot, directRebindTargets, obliqueRotations);
                            directRebindTargets[t.Bone] = t.ScaleMultiplier;
                            result.IsolatedBoneScales[t.Bone] = t.ScaleMultiplier;
                            skipAnimatedScaleAdjusterBones.Add(t.Bone);
                        }
                        else
                        {
                            // Pre-existing MA Scale Adjuster already ran ScaleAdjusterPass: stack multiplicatively on ScaleProxy,
                            // and also rebind any remaining direct bone refs (e.g. MA MergeArmature clothes) onto _BodyStudioScale.
                            StackOnScaleProxies(t.Bone, t.ScaleMultiplier);
                            result.IsolatedBoneScales[t.Bone] = scaleProxy.localScale;
                            directRebindTargets[t.Bone] = t.ScaleMultiplier;
                        }
                    }
                    else
                    {
                        // No pre-existing ScaleProxy: create _BodyStudioScale virtual child and rebind all SMR refs to t.Bone.
                        directRebindTargets[t.Bone] = t.ScaleMultiplier;
                        result.IsolatedBoneScales[t.Bone] = t.ScaleMultiplier;
                    }
                }
                else if (hasPropScale)
                {
                    result.AppliedScaleMultipliers[t.Bone] = propScale;
                }

                if ((hasPosDelta || hasScaleDelta)
                    && mergedDupsByBone.TryGetValue(t.Bone, out List<Transform> mergedDups)
                    && mergedDups != null)
                {
                    var mergedDupSet = new HashSet<Transform>(mergedDups);
                    for (int d = 0; d < mergedDups.Count; d++)
                    {
                        Transform dup = mergedDups[d];
                        if (dup == null) continue;

                        // Skip direct/nested descendants under t.Bone or another duplicate of the same bone to avoid double-shifting.
                        if (hasPosDelta && dup.parent != null && t.Bone.parent != null
                            && !dup.IsChildOf(t.Bone) && !HasAncestorInSet(dup, mergedDupSet)
                            && processedPosDups.Add(dup))
                        {
                            Vector3 worldDelta = t.Bone.parent.TransformVector(t.LocalPositionDelta);
                            dup.localPosition += dup.parent.InverseTransformVector(worldDelta);
                        }

                        bool canRebind = CanRebindDupToTargetProxy(dup, t.Bone, nonStaticBones);

                        if (hasIsoScale)
                        {
                            Quaternion relativeRot = dup.parent == t.Bone
                                ? dup.localRotation
                                : Quaternion.Inverse(t.Bone.rotation) * dup.rotation;
                            if (canRebind)
                            {
                                rebindDupToIsoBone[dup] = t.Bone;
                                if (hasPropScale && !dup.IsChildOf(t.Bone) && !HasAncestorInSet(dup, mergedDupSet))
                                {
                                    Vector3 propDupDelta = MapDeltaScaleToChildWithoutShear(relativeRot, propScale);
                                    if ((propDupDelta - Vector3.one).sqrMagnitude > 1e-8f)
                                        dup.localScale = Vector3.Scale(dup.localScale, propDupDelta);
                                }
                                if (skeletonSet != null) skeletonSet.Add(dup);
                                CompensateDirectChildrenOfIsolatedDup(
                                    dup, t.Bone, t.ScaleMultiplier, targetObliqueRot, rawPreWorld,
                                    targetBoneSet, targetByDup, skeletonSet,
                                    prot.handleDirectBoneParentedAccessories, compensatedDupChildren, adjustedAccessoryRoots);
                            }
                            else if (!isolatedDeltas.ContainsKey(dup))
                            {
                                if (hasPropScale && !dup.IsChildOf(t.Bone) && !HasAncestorInSet(dup, mergedDupSet))
                                {
                                    Vector3 propDupDelta = MapDeltaScaleToChildWithoutShear(relativeRot, propScale);
                                    if ((propDupDelta - Vector3.one).sqrMagnitude > 1e-8f)
                                        dup.localScale = Vector3.Scale(dup.localScale, propDupDelta);
                                }
                                Transform dupScaleProxy = FindDirectScaleProxy(dup);
                                Quaternion isoWorldRot = t.Bone.rotation * targetObliqueRot;
                                Quaternion isoRelRot = Quaternion.Inverse(isoWorldRot) * dup.rotation;
                                bool useDupOblique = hasOblique && dupScaleProxy == null;
                                Vector3 dupDelta = useDupOblique
                                    ? t.ScaleMultiplier
                                    : MapDeltaScaleToChildWithoutShear(isoRelRot, t.ScaleMultiplier);
                                if ((dupDelta - Vector3.one).sqrMagnitude > 1e-8f)
                                {
                                    isolatedDeltas[dup] = dupDelta;
                                    result.AppliedScaleMultipliers[dup] = dupDelta;
                                    if (useDupOblique)
                                    {
                                        Quaternion dupObRot = Quaternion.Inverse(dup.rotation) * isoWorldRot;
                                        obliqueRotations[dup] = dupObRot;
                                        result.ObliqueScaleRotations[dup] = dupObRot;
                                    }
                                    if (skeletonSet != null) skeletonSet.Add(dup);

                                    if (dupScaleProxy != null)
                                    {
                                        StackOnScaleProxies(dup, dupDelta);
                                        result.IsolatedBoneScales[dup] = dupScaleProxy.localScale;
                                        directRebindTargets[dup] = dupDelta;
                                    }
                                    else
                                    {
                                        directRebindTargets[dup] = dupDelta;
                                        result.IsolatedBoneScales[dup] = dupDelta;
                                    }

                                    CompensateDirectChildrenOfIsolatedDup(
                                        dup, t.Bone, t.ScaleMultiplier, targetObliqueRot, rawPreWorld,
                                        targetBoneSet, targetByDup, skeletonSet,
                                        prot.handleDirectBoneParentedAccessories, compensatedDupChildren, adjustedAccessoryRoots);
                                }
                            }
                        }
                        else if ((hasPropScale || hasPosDelta) && BodyStudioBoneResolver.ParentBone(dup) != t.Bone)
                        {
                            if (canRebind)
                            {
                                rebindDupToPropBone[dup] = t.Bone;
                            }
                            if (hasPropScale && !dup.IsChildOf(t.Bone) && !HasAncestorInSet(dup, mergedDupSet))
                            {
                                Quaternion relativeRot = Quaternion.Inverse(t.Bone.rotation) * dup.rotation;
                                Vector3 propDupDelta = MapDeltaScaleToChildWithoutShear(relativeRot, propScale);
                                if ((propDupDelta - Vector3.one).sqrMagnitude > 1e-8f)
                                    dup.localScale = Vector3.Scale(dup.localScale, propDupDelta);
                            }
                            if (skeletonSet != null) skeletonSet.Add(dup);
                        }
                    }
                }
            }

            skeletonSet?.RemoveWhere(BodyStudioBoneResolver.IsPassThrough);

            if (directRebindTargets.Count > 0 || rebindDupToIsoBone.Count > 0 || rebindDupToPropBone.Count > 0)
            {
                RebindDirectBoneRefsToVirtualScale(
                    ctx, avatarRoot, directRebindTargets, obliqueRotations,
                    rebindDupToIsoBone, rebindDupToPropBone, rawPreWorld, result.PreWorldMatrices);
            }

            // 3. Stack multiplicatively onto any existing animated ScaleProxy / MA Scale Adjuster curves (V11)
            if (result.AppliedScaleMultipliers.Count > 0)
            {
                ScaleExistingAnimatedScaleAdjusters(
                    ctx, avatarRoot, tScaleAdj, result.AppliedScaleMultipliers, skipAnimatedScaleAdjusterBones);
            }

            // 4. Direct bone-parented non-bone accessories under isolated-scale bones (V13)
            if (prot.handleDirectBoneParentedAccessories && skeletonSet != null)
            {
                AdjustDirectBoneParentedAccessories(
                    result.AppliedScaleMultipliers, result.IsolatedBoneScales, obliqueRotations,
                    skeletonSet, compensatedDupChildren, targetByDup, adjustedAccessoryRoots);
            }

            // 5. Evaluate post-deform matrices before floor shift & apply mandatory floor protection (V12)
            var propWorldNoFloor = new Dictionary<Transform, Matrix4x4>(128);
            var postWorldNoFloor = new Dictionary<Transform, Matrix4x4>(128);
            CapturePostMatrices(avatarRoot.transform, isolatedDeltas, obliqueRotations, propWorldNoFloor, postWorldNoFloor);
            foreach (var kv in propWorldNoFloor)
                result.PropWorldNoFloor[kv.Key] = kv.Value;

            // Sync Static Mode VRCConstraint / Unity IConstraint & VRCContact before floor shift while live == propWorldNoFloor
            if (prot.syncConstraintsAndContacts)
            {
                SyncConstraintsAndContacts(
                    avatarRoot, prot, rawPreWorld, propWorldNoFloor, postWorldNoFloor,
                    isolatedDeltas, skeletonSet, adjustedAccessoryRoots, result);
            }

            float yAfter = BodyStudioBoneResolver.MeasureFootReferenceY(avatarRoot, map, postWorldNoFloor);
            float effectiveDeltaY = BodyStudioBoneResolver.BodyFloorDelta(prot, yBefore, yAfter);
            bool hasMAFloorType = tFloorAdj != null;
            bool hasFloorShift;
            if (hasMAFloorType)
            {
                hasFloorShift = PrepareMAFloor(avatarRoot, tFloorAdj, rawPreWorld, effectiveDeltaY, result);
            }
            else
            {
                result.FloorDeltaY = effectiveDeltaY;
                result.DeformedFootY = avatarRoot.transform.position.y + effectiveDeltaY;
                Transform pivot = BodyStudioBoneResolver.FindFloorShiftPivot(avatarRoot, map);
                if (pivot != null && effectiveDeltaY != 0f)
                {
                    result.FloorAdjusted = true;
                    pivot.position -= Vector3.up * effectiveDeltaY;
                }
                hasFloorShift = result.FloorAdjusted;
            }

            // Ignore unrelated changes in later passes if there is no floor adjustment.
            // MA runs before Pass 2; the fallback pivot has already moved and can sync now.
            if (!hasFloorShift)
                result.SyncedConstraintState = null;
            else if (prot.syncConstraintsAndContacts && !hasMAFloorType)
            {
                ApplyPostFloorConstraintSync(avatarRoot, result);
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
                // With MA Floor Adjuster, late-transform-stages shifts Hips and ViewPosition by the combined floor offset.
                // Without MA, pivot was already shifted by -effectiveDeltaY so result.PostWorldMatrices[Head] already includes it.
                var headMatMap = (hasMAFloorType && result.FloorAdjusted) ? propWorldNoFloor : result.PostWorldMatrices;
                if (headMatMap.TryGetValue(map.Head, out Matrix4x4 headPost))
                {
                    Vector3 newViewWorld = headPost.MultiplyPoint3x4(viewInHead);
                    Vector3 newViewLocal = (newViewWorld - avatarRoot.transform.position) + prot.viewPositionOffset;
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
                SyncPhysBonesAndColliders(
                    avatarRoot, rawPreWorld, propWorldNoFloor, postWorldNoFloor,
                    result.AppliedScaleMultipliers, result.IsolatedBoneScales, obliqueRotations);
            }

            return result;
        }

        private static BodyBonePassResult ExecuteForToggleMode(
            BuildContext ctx,
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyBoneMap map,
            BodyBonePassResult result,
            Dictionary<Transform, Transform> preMaBoneMap,
            HashSet<Transform> outfitSwitches)
        {
            // Capture PreWorldMatrices on the unified post-MA skeleton (ScaleProxy already reflects existing MA Scale Adjuster)
            CaptureAllMatrices(avatarRoot.transform, result.PreWorldMatrices);

            // Rebind any SMRs pointing directly to an isolated bone or eligible $GUID merged duplicate bone
            // onto the target bone's ScaleProxy child (with exact bindpose compensation) so merged clothes follow toggles cleanly.
            RebindMergedClothesToExistingScaleProxy(
                ctx, avatarRoot, map, studio, preMaBoneMap, outfitSwitches, result.PreWorldMatrices,
                out Dictionary<Transform, Transform> toggleTargetByDup);
            BodyStudioToggleBaker.MoveScaleCurvesToProxies(ctx);
            if (toggleTargetByDup != null)
            {
                foreach (var kv in toggleTargetByDup)
                    result.MergedTargetByDup[kv.Key] = kv.Value;
            }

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
                syncConstraintsAndContacts = false,
                syncSpsContactRadius = false,
                enableObliqueBoneScale = false,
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
                out _);

            PropagateCustomIsolatedScalesToScaleProxies(
                avatarRoot.transform, customPostWorld, result.PreWorldMatrices, toggleTargetByDup);
            foreach (var kv in customPostWorld)
                result.PostWorldMatrices[kv.Key] = kv.Value;

            // Evaluate upload-time Floor / ViewPosition at user's chosen default active toggle state
            BodyMainParams defaultMain = BodyMainParams.Default();
            BodyFineParams defaultFine = BodyFineParams.Default();
            bool hasNonDefaultStart = false;
            bool isBinary = studio.toggle.mode == BodyToggleMode.Binary
                || studio.toggle.presets == null
                || studio.toggle.presets.Count < 2;
            if (isBinary)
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
            if ((hasNonDefaultStart && (prot.floorProtection || prot.syncViewPosition)) ||
                Mathf.Abs(prot.floorOffsetY) > BodyStudioBoneResolver.BodyFloorEpsilon || prot.viewPositionOffset.sqrMagnitude > 1e-10f)
            {
                BodyStudioBoneResolver.ComputePrePostBoneMatricesInternal(
                    avatarRoot, map, in defaultMain, in defaultFine, in customNoFloorProt,
                    out _, out Dictionary<Transform, Matrix4x4> defPost, out _, out _);
                PropagateCustomIsolatedScalesToScaleProxies(
                    avatarRoot.transform, defPost, result.PreWorldMatrices, toggleTargetByDup);

                // The meshes are on the scale proxies, so the soles are measured once those have the scale of their bone.
                float defYAfter = BodyStudioBoneResolver.MeasureFootReferenceY(avatarRoot, map, defPost);
                float defDeltaY = BodyStudioBoneResolver.BodyFloorDelta(prot, yBefore, defYAfter);
                // MA moves the hips inside an armature that gets its scale only in game, by the clip, so its step has to be smaller.
                float hipsScale = 1f;
                if (tFloorAdj != null)
                {
                    Transform armature = map.Hips != null ? map.Hips.parent : null;
                    if (armature != null && result.PreWorldMatrices.TryGetValue(armature, out Matrix4x4 aPre) && defPost.TryGetValue(armature, out Matrix4x4 aPost))
                    {
                        float ratio = aPost.MultiplyVector(aPre.inverse.MultiplyVector(Vector3.up)).y;
                        if (ratio > 1e-3f) hipsScale = ratio;
                    }
                    PrepareMAFloor(avatarRoot, tFloorAdj, result.PreWorldMatrices, defDeltaY, result, hipsScale);
                }
                else
                {
                    result.FloorDeltaY = defDeltaY;
                    result.DeformedFootY = avatarRoot.transform.position.y + defDeltaY;
                }

                Component vrcDesc = FindVrcAvatarDescriptor(avatarRoot);
                if (prot.syncViewPosition && vrcDesc != null && map.Head != null
                    && result.PreWorldMatrices.TryGetValue(map.Head, out Matrix4x4 hPre)
                    && defPost.TryGetValue(map.Head, out Matrix4x4 hPost)
                    && TryReadViewPosition(vrcDesc, out Vector3 viewLocal))
                {
                    Vector3 viewInHead = hPre.inverse.MultiplyPoint3x4(avatarRoot.transform.position + viewLocal);
                    // MA applies the combined floor offset later, or skips it on conflict.
                    Matrix4x4 hPostBeforeMA = tFloorAdj != null
                        ? hPost
                        : Matrix4x4.Translate(new Vector3(0f, -defDeltaY, 0f)) * hPost;
                    Vector3 newViewLocal = (hPostBeforeMA.MultiplyPoint3x4(viewInHead) - avatarRoot.transform.position) + prot.viewPositionOffset;
                    newViewLocal.y += result.FloorDeltaY * (1f - hipsScale);
                    WriteViewPosition(vrcDesc, newViewLocal);
                }
                else if (vrcDesc != null && prot.viewPositionOffset.sqrMagnitude > 1e-10f && TryReadViewPosition(vrcDesc, out Vector3 curView))
                {
                    WriteViewPosition(vrcDesc, curView + prot.viewPositionOffset);
                }
            }
            else
            {
                float customYAfter = BodyStudioBoneResolver.MeasureFootReferenceY(avatarRoot, map, customPostWorld);
                result.FloorDeltaY = customYAfter - yBefore;
                result.DeformedFootY = customYAfter;
            }

            return result;
        }

        private static void RebindMergedClothesToExistingScaleProxy(
            BuildContext ctx,
            GameObject avatarRoot,
            BodyBoneMap map,
            MacaronBodyStudio studio,
            Dictionary<Transform, Transform> preMaBoneMap,
            HashSet<Transform> outfitSwitches,
            Dictionary<Transform, Matrix4x4> preWorld,
            out Dictionary<Transform, Transform> targetByDup)
        {
            CollectAnimatedToggleBones(
                avatarRoot, map, studio, preMaBoneMap,
                out HashSet<Transform> animatedIsolatedBones,
                out HashSet<Transform> animatedPropOrPosBones);

            var allAnimatedSet = new HashSet<Transform>(animatedIsolatedBones);
            foreach (Transform b in animatedPropOrPosBones) allAnimatedSet.Add(b);

            var sortedBones = new List<Transform>(allAnimatedSet);
            sortedBones.Sort((a, b) => GetTransformDepth(a).CompareTo(GetTransformDepth(b)));

            BuildMergedDuplicatesLookup(
                avatarRoot.transform,
                sortedBones,
                allAnimatedSet,
                preMaBoneMap,
                out Dictionary<Transform, List<Transform>> mergedDupsByBone,
                out Dictionary<Transform, Transform> allDups);

            var appliedTargetByDup = new Dictionary<Transform, Transform>();
            targetByDup = appliedTargetByDup;
            if (sortedBones.Count == 0) return;

            HashSet<Transform> nonStaticBones = CollectNonStaticBones(avatarRoot);
            var proxyMap = new Dictionary<Transform, Transform>();
            var scaledBy = new Dictionary<Transform, Transform>();
            var animatedProxies = new HashSet<Transform>();

            for (int i = 0; i < sortedBones.Count; i++)
            {
                Transform bone = sortedBones[i];
                if (bone == null) continue;

                if (animatedIsolatedBones.Contains(bone))
                {
                    Transform sp = AnimatedScaleProxy(bone);
                    if (sp == null) continue;
                    proxyMap[bone] = scaledBy[bone] = sp;
                    animatedProxies.Add(sp);

                    if (mergedDupsByBone.TryGetValue(bone, out List<Transform> mergedDups) && mergedDups != null)
                    {
                        for (int d = 0; d < mergedDups.Count; d++)
                        {
                            Transform dup = mergedDups[d];
                            if (dup == null || proxyMap.ContainsKey(dup) || allAnimatedSet.Contains(dup)) continue;
                            if (!IsStaticBelow(dup, bone, nonStaticBones)) continue;
                            proxyMap[dup] = scaledBy[dup] = sp;
                            appliedTargetByDup[dup] = bone;
                        }
                    }
                }
                else if (animatedPropOrPosBones.Contains(bone))
                {
                    if (mergedDupsByBone.TryGetValue(bone, out List<Transform> mergedDups) && mergedDups != null)
                    {
                        for (int d = 0; d < mergedDups.Count; d++)
                        {
                            Transform dup = mergedDups[d];
                            if (dup == null || dup.parent == bone || proxyMap.ContainsKey(dup) || allAnimatedSet.Contains(dup)) continue;
                            if (!CanRebindDupToTargetProxy(dup, bone, nonStaticBones)) continue;
                            proxyMap[dup] = bone;
                            appliedTargetByDup[dup] = bone;
                        }
                    }
                }
            }

            // Outfit bones with other names keep a scale proxy of their own. Only that of the avatar bone is animated.
            if (animatedProxies.Count > 0)
            {
                Transform ProxyAbove(Transform outfitProxy)
                {
                    for (Transform t = outfitProxy; t != null && !animatedProxies.Contains(t); t = t.parent)
                    {
                        if (scaledBy.TryGetValue(t, out Transform sp)) return sp;
                        if (allDups.ContainsKey(t)) return null;
                        if (!BodyStudioPlugin.IsVirtualScaleBone(t) && (outfitSwitches == null || !outfitSwitches.Contains(t))) return null;
                    }
                    return null;
                }

                foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    foreach (Transform b in smr.bones)
                    {
                        if (b == null || proxyMap.ContainsKey(b) || !BodyStudioPlugin.IsVirtualScaleBone(b)) continue;
                        Transform sp = ProxyAbove(b);
                        if (sp != null) proxyMap[b] = sp;
                    }
                }
            }

            if (proxyMap.Count > 0)
            {
                ApplyBoneRemapWithBindposes(ctx, avatarRoot, proxyMap, preWorld);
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
            if (!name.StartsWith(baseName, StringComparison.OrdinalIgnoreCase)) return false;
            return name[baseName.Length] == '$';
        }

        private static void BuildMergedDuplicatesLookup(
            Transform avatarRoot,
            List<Transform> orderedTargetBones,
            HashSet<Transform> excludedBones,
            Dictionary<Transform, Transform> preMaBoneMap,
            out Dictionary<Transform, List<Transform>> mergedDupsByBone,
            out Dictionary<Transform, Transform> targetByDup)
        {
            mergedDupsByBone = new Dictionary<Transform, List<Transform>>();
            targetByDup = new Dictionary<Transform, Transform>();

            if (preMaBoneMap != null)
            {
                foreach (var kv in preMaBoneMap)
                {
                    Transform dup = kv.Key;
                    Transform target = kv.Value;
                    if (dup == null || target == null || dup == target) continue;
                    if (BodyStudioPlugin.IsVirtualScaleBone(dup)) continue;
                    if (excludedBones != null && excludedBones.Contains(dup)) continue;
                    if (avatarRoot != null && !dup.IsChildOf(avatarRoot)) continue;

                    targetByDup[dup] = target;
                    if (!mergedDupsByBone.TryGetValue(target, out List<Transform> list))
                    {
                        list = new List<Transform>(2);
                        mergedDupsByBone[target] = list;
                    }
                    if (!list.Contains(dup)) list.Add(dup);
                }
            }

            if (orderedTargetBones == null) return;
            for (int i = 0; i < orderedTargetBones.Count; i++)
            {
                Transform bone = orderedTargetBones[i];
                if (bone == null) continue;
                List<Transform> fallbackDups = CollectMergedDuplicateBones(bone, avatarRoot, excludedBones, mergedDupsByBone);
                if (fallbackDups == null || fallbackDups.Count == 0) continue;

                if (!mergedDupsByBone.TryGetValue(bone, out List<Transform> list))
                {
                    list = new List<Transform>(fallbackDups.Count);
                    mergedDupsByBone[bone] = list;
                }
                for (int d = 0; d < fallbackDups.Count; d++)
                {
                    Transform dup = fallbackDups[d];
                    if (dup == null || targetByDup.ContainsKey(dup)) continue;
                    targetByDup[dup] = bone;
                    if (!list.Contains(dup)) list.Add(dup);
                }
            }
        }

        private static HashSet<Transform> CollectNonStaticBones(GameObject avatarRoot)
        {
            var nonStatic = new HashSet<Transform>();
            if (avatarRoot == null) return nonStatic;

            const System.Reflection.BindingFlags bf =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

            foreach (Component comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null) continue;
                Type ct = comp.GetType();
                string tn = ct.Name;

                if (tn == "VRCPhysBone")
                {
                    Transform root = comp.transform;
                    var rtField = ct.GetField("rootTransform", bf);
                    if (rtField != null && rtField.GetValue(comp) is Transform rt && rt != null)
                        root = rt;

                    HashSet<Transform> ignored = null;
                    var igField = ct.GetField("ignoreTransforms", bf);
                    if (igField != null && igField.GetValue(comp) is List<Transform> igList && igList.Count > 0)
                        ignored = new HashSet<Transform>(igList);

                    MarkSubtreeNonStatic(root, ignored, nonStatic);
                }
                else if (IsUnityIConstraint(comp)
                    || tn.IndexOf("Constraint", StringComparison.Ordinal) >= 0)
                {
                    nonStatic.Add(comp.transform);
                    var ttField = ct.GetField("TargetTransform", bf);
                    if (ttField != null && ttField.GetValue(comp) is Transform tt && tt != null)
                        nonStatic.Add(tt);
                }
            }

            List<MacaronCore.ScopedAnimationClip> scopedClips = MacaronCore.CollectAvatarScopedAnimationClips(avatarRoot);
            for (int c = 0; c < scopedClips.Count; c++)
            {
                AnimationClip clip = scopedClips[c].Clip;
                Transform basis = scopedClips[c].PathRoot;
                if (clip == null || basis == null) continue;
                if (!string.IsNullOrEmpty(clip.name) && clip.name.StartsWith("BS_Toggle_State_", StringComparison.Ordinal))
                    continue;

                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                if (bindings == null) continue;
                for (int i = 0; i < bindings.Length; i++)
                {
                    EditorCurveBinding b = bindings[i];
                    if (b.type != typeof(Transform) || string.IsNullOrEmpty(b.path)) continue;
                    Transform tf = basis.Find(b.path);
                    if (tf != null) nonStatic.Add(tf);
                }
            }

            return nonStatic;
        }

        private static void MarkSubtreeNonStatic(Transform cur, HashSet<Transform> ignored, HashSet<Transform> output)
        {
            if (cur == null || (ignored != null && ignored.Contains(cur))) return;
            output.Add(cur);
            for (int i = 0; i < cur.childCount; i++)
                MarkSubtreeNonStatic(cur.GetChild(i), ignored, output);
        }

        private static bool CanRebindDupToTargetProxy(
            Transform dup,
            Transform targetBone,
            HashSet<Transform> nonStaticBones)
        {
            if (dup == null || targetBone == null || dup == targetBone) return false;
            return FindDirectScaleProxy(dup) == null && IsStaticBelow(dup, targetBone, nonStaticBones);
        }

        private static bool IsStaticBelow(Transform dup, Transform targetBone, HashSet<Transform> nonStaticBones)
        {
            if (dup == targetBone) return false;
            if (nonStaticBones == null || nonStaticBones.Count == 0) return true;

            Transform cur = dup;
            while (cur != null && cur != targetBone && !targetBone.IsChildOf(cur))
            {
                if (nonStaticBones.Contains(cur)) return false;
                cur = cur.parent;
            }
            return true;
        }

        private static void CompensateDirectChildrenOfIsolatedDup(
            Transform dup,
            Transform targetBone,
            Vector3 targetDeltaScale,
            Quaternion targetObliqueRot,
            Dictionary<Transform, Matrix4x4> rawPreWorld,
            HashSet<Transform> targetBoneSet,
            Dictionary<Transform, Transform> targetByDup,
            HashSet<Transform> skeletonSet,
            bool handleAccessories,
            HashSet<Transform> compensatedChildren,
            HashSet<Transform> adjustedAccessoryRoots)
        {
            // The children of a bone that is passed through are handled as children of the bone above it.
            if (dup == null || targetBone == null || dup.childCount == 0 || BodyStudioBoneResolver.IsPassThrough(dup)) return;
            if (!rawPreWorld.TryGetValue(targetBone, out Matrix4x4 bonePre)) return;
            Matrix4x4 bonePreInv = bonePre.inverse;
            Matrix4x4 isoLocal = BuildLocalScaleOperator(targetDeltaScale, targetObliqueRot);
            Quaternion isoWorldRot = targetBone.rotation * targetObliqueRot;

            foreach (Transform c in BodyStudioBoneResolver.ChildBones(dup))
            {
                if (c == null || compensatedChildren.Contains(c)) continue;
                if (targetBoneSet.Contains(c) || (targetByDup != null && targetByDup.ContainsKey(c))) continue;
                if (BodyStudioPlugin.IsVirtualScaleBone(c)
                    || c.name == MacaronContainer.RootName
                    || c.name.StartsWith("$", StringComparison.Ordinal))
                    continue;

                bool isSkeletonChild = skeletonSet != null && skeletonSet.Contains(c);
                bool isRigidAccessory = !isSkeletonChild && handleAccessories && HasRigidOrNonBoneDrivenRenderer(c, dup);
                if (!isSkeletonChild && !isRigidAccessory) continue;

                compensatedChildren.Add(c);
                adjustedAccessoryRoots?.Add(c);

                Vector3 cWorldPre = rawPreWorld.TryGetValue(c, out Matrix4x4 cPre) ? (Vector3)cPre.GetColumn(3) : c.position;
                Vector3 relInBone = bonePreInv.MultiplyPoint3x4(cWorldPre);
                Vector3 deltaInBone = isoLocal.MultiplyPoint3x4(relInBone) - relInBone;
                if (deltaInBone.sqrMagnitude > 1e-12f)
                {
                    Vector3 worldShift = targetBone.TransformVector(deltaInBone);
                    c.localPosition += c.parent.InverseTransformVector(worldShift);
                }

                if (isRigidAccessory)
                {
                    Quaternion relRot = Quaternion.Inverse(isoWorldRot) * c.rotation;
                    Vector3 compScale = MapDeltaScaleToChildWithoutShear(relRot, targetDeltaScale);
                    c.localScale = Vector3.Scale(c.localScale, compScale);
                }
            }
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

            void TryAddChildren(Transform t)
            {
                foreach (Transform c in BodyStudioBoneResolver.ChildBones(t)) TryAdd(c);
            }

            TryAddChildren(bone);

            Transform parent = BodyStudioBoneResolver.ParentBone(bone);
            if (parent != null)
            {
                TryAddChildren(parent);

                if (mergedDupsByBone != null && mergedDupsByBone.TryGetValue(parent, out List<Transform> parentDups))
                {
                    for (int p = 0; p < parentDups.Count; p++)
                    {
                        Transform pDup = parentDups[p];
                        if (pDup == null) continue;
                        TryAddChildren(pDup);
                    }
                }
                else if (parent != avatarRoot && !string.IsNullOrEmpty(parent.name))
                {
                    foreach (Transform pChild in BodyStudioBoneResolver.ChildBones(parent))
                        if (IsMergedDuplicateOfBone(pChild, parent.name)) TryAddChildren(pChild);

                    Transform grandParent = BodyStudioBoneResolver.ParentBone(parent);
                    if (grandParent != null)
                    {
                        foreach (Transform gpChild in BodyStudioBoneResolver.ChildBones(grandParent))
                            if (IsMergedDuplicateOfBone(gpChild, parent.name)) TryAddChildren(gpChild);
                    }
                }
            }

            while (queue != null && queue.Count > 0)
            {
                TryAddChildren(queue.Dequeue());
            }

            return found;
        }

        internal static void PropagateCustomIsolatedScalesToScaleProxies(
            Transform current,
            Dictionary<Transform, Matrix4x4> postWorld,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld = null,
            Dictionary<Transform, Transform> targetByDup = null,
            bool belowProxy = false)
        {
            if (current == null || postWorld == null) return;
            // MA puts the scale proxy of an outfit bone below that of the avatar bone, with a switch in between if the outfit has one.
            belowProxy |= BodyStudioPlugin.IsVirtualScaleBone(current);
            if (belowProxy && current.parent != null
                && postWorld.TryGetValue(current.parent, out Matrix4x4 parentPost))
            {
                postWorld[current] = parentPost * Matrix4x4.TRS(current.localPosition, current.localRotation, current.localScale);
            }
            else if (targetByDup != null && preWorld != null
                && targetByDup.TryGetValue(current, out Transform targetBone)
                && targetBone != null
                && preWorld.TryGetValue(current, out Matrix4x4 dupPre)
                && preWorld.TryGetValue(targetBone, out Matrix4x4 targetPre)
                && postWorld.TryGetValue(targetBone, out Matrix4x4 targetPost))
            {
                postWorld[current] = (targetPost * targetPre.inverse) * dupPre;
            }
            for (int i = 0; i < current.childCount; i++)
                PropagateCustomIsolatedScalesToScaleProxies(current.GetChild(i), postWorld, preWorld, targetByDup, belowProxy);
        }

        private static void CollectAnimatedToggleBones(
            GameObject avatarRoot,
            BodyBoneMap map,
            MacaronBodyStudio studio,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap,
            out HashSet<Transform> isolatedSet,
            out HashSet<Transform> propOrPosSet)
        {
            var iso = new HashSet<Transform>();
            var prop = new HashSet<Transform>();
            var srcProt = studio.protection ?? BodyProtectionSettings.Default();
            var prot = new BodyProtectionSettings
            {
                floorProtection = srcProt.floorProtection,
                floorOffsetY = srcProt.floorOffsetY,
                syncViewPosition = srcProt.syncViewPosition,
                viewPositionOffset = srcProt.viewPositionOffset,
                syncPhysBones = srcProt.syncPhysBones,
                compensateBoneProxies = srcProt.compensateBoneProxies,
                handleDirectBoneParentedAccessories = srcProt.handleDirectBoneParentedAccessories,
                syncConstraintsAndContacts = false,
                syncSpsContactRadius = false,
                enableObliqueBoneScale = false,
            };

            Action<BodyMainParams, BodyFineParams> collectFrom = (m, f) =>
            {
                var list = BodyStudioBoneResolver.ComputeBoneTargets(avatarRoot, map, in m, in f, in prot, preMaBoneMap);
                for (int i = 0; i < list.Count; i++)
                {
                    BodyBoneTransformTarget t = list[i];
                    if (t.Bone == null) continue;
                    bool hasIso = t.IsIsolatedScale && (t.ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f;
                    bool hasProp = t.IsIsolatedScale
                        ? (t.HasPropagatedScale && (t.PropagatedScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f)
                        : (t.ScaleMultiplier - Vector3.one).sqrMagnitude > 1e-8f;
                    bool hasPos = t.LocalPositionDelta.sqrMagnitude > 1e-12f;
                    if (hasIso)
                        iso.Add(t.Bone);
                    else if (hasProp || hasPos)
                        prop.Add(t.Bone);
                }
            };

            if (studio.toggle.mode == BodyToggleMode.Binary
                || studio.toggle.presets == null
                || studio.toggle.presets.Count < 2)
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

            prop.ExceptWith(iso);
            isolatedSet = iso;
            propOrPosSet = prop;
        }

        private static Transform FindDirectScaleProxy(Transform bone)
        {
            foreach (Transform proxy in DirectScaleProxies(bone)) return proxy;
            return null;
        }

        /// <summary>
        /// The object that carries the mesh of a bone with an MA Scale Adjuster, which the in-game toggle animates. MA makes it
        /// before it merges outfits, and an animation that names it finds the first one.
        /// </summary>
        internal static Transform AnimatedScaleProxy(Transform bone)
        {
            foreach (Transform proxy in DirectScaleProxies(bone))
                if (proxy.name == "ScaleProxy") return proxy;
            return FindDirectScaleProxy(bone);
        }

        // One for the MA Scale Adjuster of the bone itself, and one for that of each outfit bone that was merged into it.
        private static IEnumerable<Transform> DirectScaleProxies(Transform bone)
        {
            // The scale of a bone that is passed through counts as one of the bone above it.
            if (bone == null || BodyStudioBoneResolver.IsPassThrough(bone)) yield break;
            foreach (Transform c in BodyStudioBoneResolver.ChildBones(bone))
            {
                if (c != null && BodyStudioPlugin.IsVirtualScaleBone(c)
                    && !c.name.EndsWith("_BodyStudioScale", StringComparison.Ordinal))
                {
                    yield return c;
                }
            }
        }

        private static void StackOnScaleProxies(Transform bone, Vector3 scale)
        {
            foreach (Transform proxy in DirectScaleProxies(bone))
            {
                Quaternion turn = AlignScaleProxy(proxy, bone, scale, Quaternion.identity);
                proxy.localScale = Vector3.Scale(proxy.localScale,
                    turn == Quaternion.identity ? scale : MapDeltaScaleToChildWithoutShear(turn, scale));
            }
        }

        private static void AddObliqueScaleProxies(
            Transform parent,
            Transform bone,
            Vector3 scale,
            Quaternion obliqueRot,
            Dictionary<Transform, Vector3> rebindTargets,
            Dictionary<Transform, Quaternion> obliqueRotations)
        {
            foreach (Transform proxy in DirectScaleProxies(parent))
            {
                Quaternion turn = AlignScaleProxy(proxy, bone, scale, obliqueRot);
                rebindTargets[proxy] = scale;
                obliqueRotations[proxy] = turn == Quaternion.identity ? obliqueRot : Quaternion.Inverse(turn) * obliqueRot;
                // MA merges the proxy of an outfit bone into that of the avatar bone and keeps it there when the outfit is switched.
                AddObliqueScaleProxies(proxy, bone, scale, obliqueRot, rebindTargets, obliqueRotations);
            }
        }

        // A proxy from an outfit stays where the outfit bone was, which can be turned and shifted against the bone of the avatar.
        // Moves it with the scale of the bone and returns its rotation in the bone.
        private static Quaternion AlignScaleProxy(Transform proxy, Transform bone, Vector3 scale, Quaternion obliqueRot)
        {
            if ((proxy.position - bone.position).sqrMagnitude > 1e-10f)
                proxy.position = bone.TransformPoint(BuildLocalScaleOperator(scale, obliqueRot).MultiplyPoint3x4(bone.InverseTransformPoint(proxy.position)));
            return Quaternion.Inverse(bone.rotation) * proxy.rotation;
        }

        private static void CaptureAllMatrices(Transform current, Dictionary<Transform, Matrix4x4> output)
        {
            if (current == null) return;
            output[current] = current.localToWorldMatrix;
            for (int i = 0; i < current.childCount; i++)
                CaptureAllMatrices(current.GetChild(i), output);
        }

        private static Matrix4x4 BuildLocalScaleOperator(Vector3 scale, Quaternion obliqueRot)
        {
            if (obliqueRot == Quaternion.identity || Quaternion.Angle(obliqueRot, Quaternion.identity) <= 1e-3f)
                return Matrix4x4.Scale(scale);
            return Matrix4x4.Rotate(obliqueRot) * Matrix4x4.Scale(scale) * Matrix4x4.Rotate(Quaternion.Inverse(obliqueRot));
        }

        private static void CapturePostMatrices(
            Transform current,
            Dictionary<Transform, Vector3> isolatedDeltas,
            Dictionary<Transform, Quaternion> obliqueRotations,
            Dictionary<Transform, Matrix4x4> propWorld,
            Dictionary<Transform, Matrix4x4> postWorld)
        {
            if (current == null) return;
            Matrix4x4 w = current.localToWorldMatrix;
            propWorld[current] = w;

            // For isolated-scale bones, reflect deltaScale in postWorld[bone] for PhysBone/BoneProxy/Constraint/Contact compensation;
            // cloth skinning uses live hierarchy matrices (RefreshMatricesAfterFloor in Pass 2).
            if (isolatedDeltas.TryGetValue(current, out Vector3 delta))
            {
                Quaternion obRot = obliqueRotations != null && obliqueRotations.TryGetValue(current, out Quaternion q)
                    ? q
                    : Quaternion.identity;
                postWorld[current] = w * BuildLocalScaleOperator(delta, obRot);
            }
            else
            {
                postWorld[current] = w;
            }

            for (int i = 0; i < current.childCount; i++)
                CapturePostMatrices(current.GetChild(i), isolatedDeltas, obliqueRotations, propWorld, postWorld);
        }

        private static void RebindDirectBoneRefsToVirtualScale(
            BuildContext ctx,
            GameObject avatarRoot,
            Dictionary<Transform, Vector3> isoTargets,
            Dictionary<Transform, Quaternion> obliqueRotations,
            Dictionary<Transform, Transform> rebindDupToIsoBone,
            Dictionary<Transform, Transform> rebindDupToPropBone,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> resultPreWorld)
        {
            // Collect isolated bones that are referenced either directly or via an eligible $GUID merged duplicate
            var neededIsoBones = new HashSet<Transform>();
            var smrs = avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int s = 0; s < smrs.Length; s++)
            {
                SkinnedMeshRenderer smr = smrs[s];
                if (smr == null) continue;
                Transform[] bones = smr.bones;
                if (bones == null) continue;
                for (int b = 0; b < bones.Length; b++)
                {
                    Transform br = bones[b];
                    if (br == null) continue;
                    if (isoTargets.ContainsKey(br))
                        neededIsoBones.Add(br);
                    else if (rebindDupToIsoBone != null && rebindDupToIsoBone.TryGetValue(br, out Transform isoTarget)
                        && isoTarget != null && isoTargets.ContainsKey(isoTarget))
                        neededIsoBones.Add(isoTarget);
                }
            }

            var boneRemap = new Dictionary<Transform, Transform>(neededIsoBones.Count + (rebindDupToIsoBone?.Count ?? 0) + (rebindDupToPropBone?.Count ?? 0));
            foreach (Transform bone in neededIsoBones)
            {
                Vector3 delta = isoTargets[bone];
                Quaternion obRot = obliqueRotations != null && obliqueRotations.TryGetValue(bone, out Quaternion q)
                    ? q
                    : Quaternion.identity;
                bool hasObRot = Quaternion.Angle(obRot, Quaternion.identity) > 1e-3f;
                string vName = bone.name + "_BodyStudioScale";
                Transform existing = bone.Find(vName);
                Transform vt;
                if (existing != null)
                {
                    existing.localScale = Vector3.Scale(existing.localScale, delta);
                    vt = existing;
                }
                else
                {
                    var vGo = new GameObject(vName);
                    vt = vGo.transform;
                    vt.SetParent(bone, false);
                    vt.localPosition = Vector3.zero;
                    vt.localRotation = hasObRot ? obRot : Quaternion.identity;
                    vt.localScale = delta;
                    Type pbBlocker = BodyStudioMenuIntegrator.MAType("ModularAvatarPBBlocker");
                    if (pbBlocker != null) vGo.AddComponent(pbBlocker);
                }
                boneRemap[bone] = vt;
                if (preWorld != null && !preWorld.ContainsKey(vt) && preWorld.TryGetValue(bone, out Matrix4x4 bonePre))
                {
                    Matrix4x4 vtPre = hasObRot ? (bonePre * Matrix4x4.Rotate(obRot)) : bonePre;
                    preWorld[vt] = vtPre;
                    if (resultPreWorld != null) resultPreWorld[vt] = vtPre;
                }
            }

            if (rebindDupToIsoBone != null)
            {
                foreach (var kv in rebindDupToIsoBone)
                {
                    if (kv.Key != null && kv.Value != null && boneRemap.TryGetValue(kv.Value, out Transform vt))
                        boneRemap[kv.Key] = vt;
                }
            }

            if (rebindDupToPropBone != null)
            {
                foreach (var kv in rebindDupToPropBone)
                {
                    if (kv.Key != null && kv.Value != null && !boneRemap.ContainsKey(kv.Key))
                        boneRemap[kv.Key] = kv.Value;
                }
            }

            if (boneRemap.Count > 0)
            {
                ApplyBoneRemapWithBindposes(ctx, avatarRoot, boneRemap, preWorld);
            }
        }

        private static void ApplyBoneRemapWithBindposes(
            BuildContext ctx,
            GameObject avatarRoot,
            Dictionary<Transform, Transform> boneRemap,
            Dictionary<Transform, Matrix4x4> preWorld)
        {
            if (avatarRoot == null || boneRemap == null || boneRemap.Count == 0) return;

            foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null) continue;
                Transform[] bones = smr.bones;
                if (bones == null || bones.Length == 0) continue;

                Mesh origMesh = smr.sharedMesh;
                Matrix4x4[] origBindposes = origMesh != null ? origMesh.bindposes : null;
                Matrix4x4[] newBindposes = null;
                bool anyBoneChanged = false;
                bool anyBindposeChanged = false;

                for (int i = 0; i < bones.Length; i++)
                {
                    Transform srcB = bones[i];
                    if (srcB == null || !boneRemap.TryGetValue(srcB, out Transform dstB) || dstB == null || dstB == srcB)
                        continue;

                    bones[i] = dstB;
                    anyBoneChanged = true;

                    if (preWorld != null && origBindposes != null && i < origBindposes.Length
                        && preWorld.TryGetValue(srcB, out Matrix4x4 srcPre)
                        && preWorld.TryGetValue(dstB, out Matrix4x4 dstPre))
                    {
                        Matrix4x4 corr;
                        if (dstB.parent == srcB && dstB.localPosition.sqrMagnitude <= 1e-12f)
                        {
                            // Exact orthogonal inverse of pure localRotation (det = +1, zero 100x-scale inversion loss).
                            corr = (dstB.localRotation == Quaternion.identity)
                                ? Matrix4x4.identity
                                : Matrix4x4.Rotate(Quaternion.Inverse(dstB.localRotation));
                            // An outfit does not get the scale that the avatar's own MA Scale Adjuster has there.
                            if (dstB.localScale != Vector3.one && !dstB.name.EndsWith("_BodyStudioScale", StringComparison.Ordinal))
                                corr = Matrix4x4.Scale(Reciprocal(dstB.localScale)) * corr;
                        }
                        else
                        {
                            corr = dstPre.inverse * srcPre;
                        }
                        if (!IsIdentityMatrix(in corr, 1e-6f))
                        {
                            if (newBindposes == null)
                                newBindposes = (Matrix4x4[])origBindposes.Clone();
                            newBindposes[i] = corr * origBindposes[i];
                            anyBindposeChanged = true;
                        }
                    }
                }

                if (!anyBoneChanged) continue;
                smr.bones = bones;

                if (anyBindposeChanged && origMesh != null && newBindposes != null)
                {
                    Mesh clonedMesh = UnityEngine.Object.Instantiate(origMesh);
                    clonedMesh.name = origMesh.name + "_MCR_BodyStudioRig";
                    clonedMesh.bindposes = newBindposes;
                    ctx.AssetSaver.SaveAsset(clonedMesh);
                    MacaronBuildMaterialMap.RegisterObjectReplacement(avatarRoot, origMesh, clonedMesh);
                    smr.sharedMesh = clonedMesh;
                }
            }
        }

        private static Vector3 Reciprocal(Vector3 v)
        {
            return new Vector3(v.x != 0f ? 1f / v.x : 1f, v.y != 0f ? 1f / v.y : 1f, v.z != 0f ? 1f / v.z : 1f);
        }

        private static bool IsIdentityMatrix(in Matrix4x4 m, float tol)
        {
            return Mathf.Abs(m.m00 - 1f) <= tol && Mathf.Abs(m.m01) <= tol && Mathf.Abs(m.m02) <= tol && Mathf.Abs(m.m03) <= tol
                && Mathf.Abs(m.m10) <= tol && Mathf.Abs(m.m11 - 1f) <= tol && Mathf.Abs(m.m12) <= tol && Mathf.Abs(m.m13) <= tol
                && Mathf.Abs(m.m20) <= tol && Mathf.Abs(m.m21) <= tol && Mathf.Abs(m.m22 - 1f) <= tol && Mathf.Abs(m.m23) <= tol;
        }

        private static void ScaleExistingAnimatedScaleAdjusters(
            BuildContext ctx,
            GameObject avatarRoot,
            Type tScaleAdj,
            Dictionary<Transform, Vector3> appliedScales,
            HashSet<Transform> skippedBones = null)
        {
            var session = new MacaronBuildClipUtility.BuildClipSession(
                avatarRoot,
                o => ctx.IsTemporaryAsset(o),
                o => ctx.AssetSaver.SaveAsset(o));

            var scaledBindings = new HashSet<string>(StringComparer.Ordinal);
            var warnedClips = new HashSet<string>();

            void ProcessController(RuntimeAnimatorController rc, Transform basis)
            {
                if (rc == null || basis == null) return;
                foreach (AnimationClip clip in MacaronCore.CollectControllerClips(rc))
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
                                if (t != null && appliedScales.ContainsKey(t) && (skippedBones == null || !skippedBones.Contains(t)))
                                    targetBone = t;
                            }
                        }
                        else if (b.type == typeof(Transform))
                        {
                            axis = ParseTransformLocalScaleAxis(b.propertyName);
                            if (axis >= 0)
                            {
                                Transform t = string.IsNullOrEmpty(b.path) ? basis : basis.Find(b.path);
                                Transform scaled = t != null ? BodyStudioBoneResolver.ParentBone(t) : null;
                                if (scaled != null && BodyStudioPlugin.IsVirtualScaleBone(t)
                                    && !t.name.EndsWith("_BodyStudioScale", StringComparison.Ordinal)
                                    && appliedScales.ContainsKey(scaled)
                                    && (skippedBones == null || !skippedBones.Contains(scaled)))
                                {
                                    targetBone = scaled;
                                }
                            }
                        }

                        if (targetBone == null || axis < 0) continue;
                        float factor = appliedScales[targetBone][axis];
                        if (Mathf.Approximately(factor, 1f)) continue;

                        string bindingKey = basis.GetInstanceID() + "|" + clip.GetInstanceID() + "|" + b.path + "|" + b.type.FullName + "|" + b.propertyName;
                        if (!scaledBindings.Add(bindingKey)) continue;

                        AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve == null || curve.length == 0) continue;

                        if (writable == null) writable = session.GetWritableClip(clip, basis);
                        if (writable == null) continue;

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
                }
            }

            // CommitRebindings clones and registers every Animator, VRC layer, and MA MergeAnimator controller once.
            session.CommitRebindings();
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

        private static bool HasAncestorInSet(Transform node, HashSet<Transform> set)
        {
            if (node == null || set == null || set.Count == 0) return false;
            Transform cur = node.parent;
            while (cur != null)
            {
                if (set.Contains(cur)) return true;
                cur = cur.parent;
            }
            return false;
        }

        private static void AdjustDirectBoneParentedAccessories(
            Dictionary<Transform, Vector3> appliedScales,
            Dictionary<Transform, Vector3> isolatedScales,
            Dictionary<Transform, Quaternion> obliqueRotations,
            HashSet<Transform> skeletonSet,
            HashSet<Transform> compensatedDupChildren,
            Dictionary<Transform, Transform> targetByDup,
            HashSet<Transform> adjustedAccessoryRoots)
        {
            foreach (var kv in isolatedScales)
            {
                Transform bone = kv.Key;
                if (bone == null || BodyStudioBoneResolver.IsPassThrough(bone)) continue;
                if (!appliedScales.TryGetValue(bone, out Vector3 deltaScale)) continue;
                if ((deltaScale - Vector3.one).sqrMagnitude <= 1e-8f) continue;

                Quaternion obRot = obliqueRotations != null && obliqueRotations.TryGetValue(bone, out Quaternion q)
                    ? q
                    : Quaternion.identity;
                Matrix4x4 isoLocal = BuildLocalScaleOperator(deltaScale, obRot);

                foreach (Transform child in BodyStudioBoneResolver.ChildBones(bone))
                {
                    if (child == null || skeletonSet.Contains(child)) continue;
                    if (compensatedDupChildren != null && compensatedDupChildren.Contains(child)) continue;
                    if (targetByDup != null && targetByDup.ContainsKey(child)) continue;
                    if (child.name == MacaronContainer.RootName
                        || child.name.StartsWith("$", StringComparison.Ordinal)
                        || IsMergedDuplicateOfBone(child, bone.name)
                        || BodyStudioPlugin.IsVirtualScaleBone(child)) continue;
                    if (ContainsAnyTransform(child, skeletonSet)) continue;

                    if (!HasRigidOrNonBoneDrivenRenderer(child, bone)) continue;

                    // Preserve exact Transform path (never reparent) so m_IsActive / material animations stay valid.
                    Quaternion rotation = child.localRotation;
                    if (child.parent == bone) child.localPosition = isoLocal.MultiplyPoint3x4(child.localPosition);
                    else
                    {
                        child.position = bone.TransformPoint(isoLocal.MultiplyPoint3x4(bone.InverseTransformPoint(child.position)));
                        rotation = Quaternion.Inverse(bone.rotation) * child.rotation;
                    }
                    Quaternion relRot = Quaternion.Inverse(obRot) * rotation;
                    Vector3 compScale = MapDeltaScaleToChildWithoutShear(relRot, deltaScale);
                    child.localScale = Vector3.Scale(child.localScale, compScale);
                    adjustedAccessoryRoots?.Add(child);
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
                    bool drivenByParentBone = false;
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform b = bones[bi];
                        if (b == null) continue;
                        if (BodyStudioPlugin.IsVirtualScaleBone(b) && b.parent != null)
                            b = BodyStudioBoneResolver.ParentBone(b);
                        if (b == parentBone)
                        {
                            drivenByParentBone = true;
                            break;
                        }
                    }
                    if (!drivenByParentBone) return true;
                }
            }
            return false;
        }

        private static Vector3 MapDeltaScaleToChildWithoutShear(Quaternion childLocalRot, Vector3 parentDeltaScale)
        {
            return BodyStudioBoneResolver.MapScaleToChildDirectional(childLocalRot, parentDeltaScale);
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

        // Pass 1 runs on the NDMF build copy. Never move a user's marker: it may be
        // the avatar root, a bone, or a parent of the shoes. MA reads its world position.
        private static bool PrepareMAFloor(
            GameObject avatarRoot, Type floorType, Dictionary<Transform, Matrix4x4> before,
            float bodyDeltaY, BodyBonePassResult result, float hipsScale = 1f)
        {
            Component[] markers = avatarRoot.GetComponentsInChildren(floorType, true);
            Component active = BodyStudioBoneResolver.SingleActiveFloor(markers, out bool conflict);
            if (conflict) return false; // Keep MA's own multiple-active diagnostic. Never guess which shoe wins.

            Transform root = avatarRoot.transform;
            Vector3 target = root.position;
            if (active != null)
            {
                // Preserve the original root-relative offset even when leg deformation
                // already moved this marker. Re-reading its new Y double-counts the legs.
                target = before.TryGetValue(active.transform, out Matrix4x4 original)
                    ? root.position + ((Vector3)original.GetColumn(3) - (Vector3)before[root].GetColumn(3))
                    : active.transform.position;
            }
            target.y = root.position.y + (target.y + bodyDeltaY - root.position.y) / hipsScale;
            result.DeformedFootY = target.y;
            result.FloorDeltaY = target.y - root.position.y;
            result.FloorAdjusted = Mathf.Abs(result.FloorDeltaY) > BodyStudioBoneResolver.FloorShiftEpsilon;

            if (active == null && !result.FloorAdjusted) return false;
            if (active != null && (active.transform.position - target).sqrMagnitude < 1e-12f) return true;

            // MA 1.20 uses only the transform. Supply a single stable target outside
            // the deformed hierarchy; MA will shift Hips and ViewPosition exactly once.
            var floor = new GameObject("lilMCR_BodyStudio_Floor");
            floor.transform.SetParent(root, false);
            floor.transform.position = target;
            var combined = floor.AddComponent(floorType);
            if (active != null)
            {
                EditorUtility.CopySerialized(active, combined);
                UnityEngine.Object.DestroyImmediate(active);
            }
            else
            {
                // The only markers were on inactive objects. Avoid introducing MA-0020
                // by leaving them beside our generated component on the build copy.
                foreach (Component marker in markers)
                    UnityEngine.Object.DestroyImmediate(marker);
            }
            return true;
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
            Dictionary<Transform, Vector3> isolatedScales,
            Dictionary<Transform, Quaternion> obliqueRotations = null)
        {
            foreach (Component comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || EditorUtility.IsPersistent(comp)) continue;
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

                        bool hasIso = isolatedScales.ContainsKey(effectiveTarget)
                            && appliedScales.TryGetValue(effectiveTarget, out Vector3 isoDelta)
                            && (isoDelta - Vector3.one).sqrMagnitude > 1e-8f;

                        if (hasIso)
                        {
                            Vector3 delta = appliedScales[effectiveTarget];
                            Quaternion obRot = obliqueRotations != null && obliqueRotations.TryGetValue(effectiveTarget, out Quaternion q)
                                ? q
                                : Quaternion.identity;
                            Matrix4x4 isoOp = BuildLocalScaleOperator(delta, obRot);
                            SerializedProperty shapeProp = so.FindProperty("shapeType");
                            SerializedProperty rotProp = so.FindProperty("rotation");
                            int shapeType = shapeProp != null ? shapeProp.intValue : (heightProp != null && heightProp.floatValue > 0f ? 1 : 0);
                            Quaternion colRot = rotProp != null ? rotProp.quaternionValue : Quaternion.identity;

                            if (shapeType == 1) // Capsule (axis = local +Y rotated by colRot)
                            {
                                Vector3 axisX = colRot * Vector3.right;
                                Vector3 axisY = colRot * Vector3.up;
                                Vector3 axisZ = colRot * Vector3.forward;
                                float rx = isoOp.MultiplyVector(axisX).magnitude;
                                float hy = isoOp.MultiplyVector(axisY).magnitude;
                                float rz = isoOp.MultiplyVector(axisZ).magnitude;
                                float radScale = Mathf.Sqrt(Mathf.Max(1e-8f, rx * rz));
                                radProp.floatValue *= radScale;
                                if (heightProp != null) heightProp.floatValue *= hy;
                            }
                            else
                            {
                                radProp.floatValue *= ratio;
                                if (heightProp != null) heightProp.floatValue *= ratio;
                            }

                            if (posProp != null)
                            {
                                posProp.vector3Value = isoOp.MultiplyPoint3x4(posProp.vector3Value);
                            }
                            so.ApplyModifiedPropertiesWithoutUndo();
                        }
                        else if (Mathf.Abs(ratio - 1f) > 1e-4f)
                        {
                            radProp.floatValue *= ratio;
                            if (heightProp != null) heightProp.floatValue *= ratio;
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

                var missingChain = new List<Transform>(4);
                for (int k = 0; k < orderedIndices.Count; k++)
                {
                    int idx = orderedIndices[k].idx;
                    Transform live = mappedLive[idx];
                    if (!proxyByLive.TryGetValue(live.parent, out Transform proxyParent))
                    {
                        // Synthesize intermediate proxy nodes for unmapped container Transforms inserted between avatarRoot and live
                        missingChain.Clear();
                        Transform walk = live.parent;
                        while (walk != null && !proxyByLive.ContainsKey(walk))
                        {
                            missingChain.Add(walk);
                            walk = walk.parent;
                        }
                        if (walk == null || !proxyByLive.TryGetValue(walk, out Transform ancProxy))
                            continue;

                        for (int m = missingChain.Count - 1; m >= 0; m--)
                        {
                            Transform u = missingChain[m];
                            var uGo = new GameObject(u.name);
                            Transform uPt = uGo.transform;
                            uPt.SetParent(ancProxy, false);
                            uPt.localPosition = u.localPosition;
                            uPt.localRotation = u.localRotation;
                            uPt.localScale = u.localScale;
                            proxyByLive[u] = uPt;
                            keptSkeleton.Add(new SkeletonBone
                            {
                                name = u.name,
                                position = u.localPosition,
                                rotation = u.localRotation,
                                scale = u.localScale,
                            });
                            poseBackup.Add((u, u.localPosition, u.localRotation, u.localScale));
                            ancProxy = uPt;
                        }
                        proxyParent = ancProxy;
                    }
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
                MacaronBuildMaterialMap.RegisterObjectReplacement(avatarRoot, srcAvatar, rebuilt);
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

        // =====================================================================
        // BS-A1: Static Mode VRCConstraint / Unity IConstraint & VRCContact Sync
        // =====================================================================

        private enum ConstraintKind
        {
            None = 0,
            VrcParent = 1,
            VrcPosition = 2,
            VrcOther = 3,
            UnityParent = 4,
            UnityPosition = 5,
            UnityOther = 6,
        }

        private enum PositionOffsetSpace
        {
            ParentLocal = 0,
            World = 1,
            SelfRotation = 2,
        }

        [Flags]
        private enum ContactAnimFlags
        {
            None = 0,
            Root = 1 << 0,
            Position = 1 << 1,
            Size = 1 << 2,
        }

        private sealed class SyncedConstraintRecord
        {
            public Component Component;
            public bool IsVrc;
            public bool IsParentConstraint;
            public bool SolveInLocalSpace;
            public Transform TargetTransform;
            public bool AffectsX;
            public bool AffectsY;
            public bool AffectsZ;
            public PositionOffsetSpace PosOffsetSpace;
            public readonly List<(int sourceIndex, Transform sourceTf, float weight)> Sources =
                new List<(int sourceIndex, Transform sourceTf, float weight)>(2);
        }

        private struct SourceEntry
        {
            public int Index;
            public Transform Transform;
            public float Weight;
            public Vector3 OffsetPre;
        }

        private static bool s_constraintReflectionInitialized;
        private static Type s_tIConstraint;
        private static System.Reflection.PropertyInfo s_propIConstraintActive;
        private static System.Reflection.PropertyInfo s_propIConstraintLocked;
        private static bool s_vrcReflectionInitialized;
        private static Type s_tVrcConstraintBase;
        private static Type s_tVrcContactBase;
        private static System.Reflection.MethodInfo s_vrcApplyConfigChanges;

        private static void EnsureConstraintReflection()
        {
            if (!s_constraintReflectionInitialized)
            {
                s_constraintReflectionInitialized = true;
                s_tIConstraint = Type.GetType("UnityEngine.Animations.IConstraint, UnityEngine.AnimationModule", false);
                if (s_tIConstraint != null)
                {
                    const System.Reflection.BindingFlags pubInst =
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public;
                    s_propIConstraintActive = s_tIConstraint.GetProperty("constraintActive", pubInst);
                    s_propIConstraintLocked = s_tIConstraint.GetProperty("locked", pubInst);
                }
            }

            if (!s_vrcReflectionInitialized)
            {
                s_vrcReflectionInitialized = true;
                System.Reflection.Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int a = 0; a < assemblies.Length; a++)
                {
                    System.Reflection.Assembly asm = assemblies[a];
                    if (asm == null) continue;
                    if (s_tVrcConstraintBase == null)
                    {
                        Type tc = asm.GetType("VRC.Dynamics.VRCConstraintBase", false);
                        if (tc != null)
                        {
                            s_tVrcConstraintBase = tc;
                            s_vrcApplyConfigChanges = tc.GetMethod(
                                "ApplyConfigurationChanges",
                                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public,
                                null,
                                Type.EmptyTypes,
                                null);
                        }
                    }
                    if (s_tVrcContactBase == null)
                    {
                        Type tContact = asm.GetType("VRC.Dynamics.ContactBase", false);
                        if (tContact != null) s_tVrcContactBase = tContact;
                    }
                    if (s_tVrcConstraintBase != null && s_tVrcContactBase != null)
                        break;
                }
            }
        }

        private static bool IsUnityIConstraint(Component comp)
        {
            if (comp == null) return false;
            EnsureConstraintReflection();
            Type ct = comp.GetType();
            if (s_tIConstraint != null)
                return s_tIConstraint.IsAssignableFrom(ct);
            string fn = ct.FullName;
            return fn != null && fn.StartsWith("UnityEngine.Animations.", StringComparison.Ordinal)
                && fn.EndsWith("Constraint", StringComparison.Ordinal);
        }

        private static ConstraintKind ClassifyConstraint(Type ct)
        {
            if (ct == null) return ConstraintKind.None;
            EnsureConstraintReflection();

            string tn = ct.Name;
            bool isVrc = (s_tVrcConstraintBase != null && s_tVrcConstraintBase.IsAssignableFrom(ct))
                || tn == "VRCParentConstraint"
                || tn == "VRCPositionConstraint"
                || tn == "VRCRotationConstraint"
                || tn == "VRCAimConstraint"
                || tn == "VRCLookAtConstraint"
                || tn == "VRCScaleConstraint";
            if (isVrc)
            {
                if (tn == "VRCParentConstraint") return ConstraintKind.VrcParent;
                if (tn == "VRCPositionConstraint") return ConstraintKind.VrcPosition;
                return ConstraintKind.VrcOther;
            }

            bool isUnity = (s_tIConstraint != null && s_tIConstraint.IsAssignableFrom(ct))
                || (ct.Namespace == "UnityEngine.Animations" && tn.EndsWith("Constraint", StringComparison.Ordinal));
            if (isUnity)
            {
                if (tn == "ParentConstraint") return ConstraintKind.UnityParent;
                if (tn == "PositionConstraint") return ConstraintKind.UnityPosition;
                return ConstraintKind.UnityOther;
            }

            return ConstraintKind.None;
        }

        private static bool IsVrcContactType(Type ct)
        {
            if (ct == null) return false;
            EnsureConstraintReflection();
            string tn = ct.Name;
            if (tn == "VRCContactSender" || tn == "VRCContactReceiver") return true;
            return s_tVrcContactBase != null && s_tVrcContactBase.IsAssignableFrom(ct)
                && (tn.IndexOf("ContactSender", StringComparison.Ordinal) >= 0
                    || tn.IndexOf("ContactReceiver", StringComparison.Ordinal) >= 0);
        }

        private static bool IsDisqualifyingConstraintProperty(string prop)
        {
            if (string.IsNullOrEmpty(prop)) return false;
            return prop == "m_Enabled"
                || prop == "IsActive" || prop == "m_Active" || prop == "constraintActive"
                || prop == "Locked" || prop == "m_Locked" || prop == "m_IsLocked" || prop == "m_Lock"
                || prop == "FreezeToWorld"
                || prop == "SolveInLocalSpace"
                || prop == "TargetTransform"
                || prop.StartsWith("Sources.", StringComparison.Ordinal)
                || prop.StartsWith("m_Sources.", StringComparison.Ordinal)
                || prop.StartsWith("PositionAtRest", StringComparison.Ordinal)
                || prop.StartsWith("m_TranslationAtRest", StringComparison.Ordinal)
                || prop.IndexOf("ParentPositionOffset", StringComparison.Ordinal) >= 0
                || prop.StartsWith("m_TranslationOffsets", StringComparison.Ordinal)
                || prop.StartsWith("PositionOffset", StringComparison.Ordinal)
                || prop.StartsWith("m_TranslationOffset", StringComparison.Ordinal);
        }

        private static ContactAnimFlags ClassifyContactAnimatedProperty(string prop)
        {
            if (string.IsNullOrEmpty(prop)) return ContactAnimFlags.None;
            if (prop == "rootTransform") return ContactAnimFlags.Root;
            if (prop == "position" || prop.StartsWith("position.", StringComparison.Ordinal))
                return ContactAnimFlags.Position;
            if (prop == "radius" || prop == "height" || prop == "shapeType")
                return ContactAnimFlags.Size;
            return ContactAnimFlags.None;
        }

        private static void CollectAnimationMasksForConstraintsAndContacts(
            GameObject avatarRoot,
            out Dictionary<Transform, List<Type>> animatedConstraintTypesByTf,
            out Dictionary<Transform, List<(Type bindType, ContactAnimFlags flags)>> animatedContactFlagsByTf)
        {
            animatedConstraintTypesByTf = new Dictionary<Transform, List<Type>>();
            animatedContactFlagsByTf = new Dictionary<Transform, List<(Type, ContactAnimFlags)>>();
            if (avatarRoot == null) return;

            var seenClipBasis = new HashSet<(int clipId, int basisId)>();
            var scopedList = new List<(AnimationClip clip, Transform basis)>(64);

            List<MacaronCore.ScopedAnimationClip> coreClips = MacaronCore.CollectAvatarScopedAnimationClips(avatarRoot);
            if (coreClips != null)
            {
                for (int i = 0; i < coreClips.Count; i++)
                {
                    AnimationClip clip = coreClips[i].Clip;
                    Transform basis = coreClips[i].PathRoot;
                    if (clip == null || basis == null) continue;
                    if (seenClipBasis.Add((clip.GetInstanceID(), basis.GetInstanceID())))
                        scopedList.Add((clip, basis));
                }
            }

            void AddControllerClips(RuntimeAnimatorController rc, Transform basis)
            {
                if (rc == null || basis == null) return;
                foreach (AnimationClip clip in MacaronCore.CollectControllerClips(rc))
                {
                    if (clip == null) continue;
                    if (seenClipBasis.Add((clip.GetInstanceID(), basis.GetInstanceID())))
                        scopedList.Add((clip, basis));
                }
            }

            foreach (Animator anim in avatarRoot.GetComponentsInChildren<Animator>(true))
            {
                if (anim != null && anim.runtimeAnimatorController != null)
                    AddControllerClips(anim.runtimeAnimatorController, anim.transform);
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
                            if (rc != null) AddControllerClips(rc, avatarRoot.transform);
                        }
                    }
                }
            }

            Type tMerge = BodyStudioMenuIntegrator.MAType("ModularAvatarMergeAnimator");
            if (tMerge != null)
            {
                foreach (Component merge in avatarRoot.GetComponentsInChildren(tMerge, true))
                {
                    if (merge == null) continue;
                    if (merge is Behaviour mBeh && !mBeh.enabled) continue;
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
                    AddControllerClips(rc, basis);
                }
            }

            if (scopedList.Count == 0) return;

            var constraintTypesTmp = animatedConstraintTypesByTf;
            var contactFlagsTmp = animatedContactFlagsByTf;

            void RecordBinding(Transform basis, EditorCurveBinding b)
            {
                Type bt = b.type;
                if (bt == null || bt == typeof(Transform) || bt == typeof(GameObject) || bt == typeof(SkinnedMeshRenderer))
                    return;

                bool isConstraintBind = ClassifyConstraint(bt) != ConstraintKind.None
                    || bt == s_tVrcConstraintBase
                    || bt == s_tIConstraint;
                bool isContactBind = !isConstraintBind
                    && (IsVrcContactType(bt) || bt == s_tVrcContactBase || bt.Name == "ContactBase");
                if (!isConstraintBind && !isContactBind)
                    return;

                if (isConstraintBind)
                {
                    if (!IsDisqualifyingConstraintProperty(b.propertyName)) return;
                    Transform tf = string.IsNullOrEmpty(b.path) ? basis : basis.Find(b.path);
                    if (tf == null) return;
                    if (!constraintTypesTmp.TryGetValue(tf, out List<Type> list))
                    {
                        list = new List<Type>(1);
                        constraintTypesTmp[tf] = list;
                    }
                    if (!list.Contains(bt)) list.Add(bt);
                }
                else
                {
                    ContactAnimFlags flag = ClassifyContactAnimatedProperty(b.propertyName);
                    if (flag == ContactAnimFlags.None) return;
                    Transform tf = string.IsNullOrEmpty(b.path) ? basis : basis.Find(b.path);
                    if (tf == null) return;
                    if (!contactFlagsTmp.TryGetValue(tf, out List<(Type bindType, ContactAnimFlags flags)> list))
                    {
                        list = new List<(Type, ContactAnimFlags)>(1);
                        contactFlagsTmp[tf] = list;
                    }
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (list[k].bindType == bt)
                        {
                            list[k] = (bt, list[k].flags | flag);
                            return;
                        }
                    }
                    list.Add((bt, flag));
                }
            }

            for (int c = 0; c < scopedList.Count; c++)
            {
                AnimationClip clip = scopedList[c].clip;
                Transform basis = scopedList[c].basis;
                EditorCurveBinding[] floatBindings = AnimationUtility.GetCurveBindings(clip);
                if (floatBindings != null)
                {
                    for (int i = 0; i < floatBindings.Length; i++)
                        RecordBinding(basis, floatBindings[i]);
                }
                EditorCurveBinding[] objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                if (objBindings != null)
                {
                    for (int i = 0; i < objBindings.Length; i++)
                        RecordBinding(basis, objBindings[i]);
                }
            }
        }

        private static bool IsConstraintDisqualifiedByAnimation(
            Component comp,
            Dictionary<Transform, List<Type>> animatedConstraintTypesByTf)
        {
            if (comp == null || animatedConstraintTypesByTf == null || animatedConstraintTypesByTf.Count == 0)
                return false;
            if (!animatedConstraintTypesByTf.TryGetValue(comp.transform, out List<Type> types) || types == null)
                return false;
            Type ct = comp.GetType();
            for (int i = 0; i < types.Count; i++)
            {
                Type bt = types[i];
                if (bt != null && (bt == ct || bt.IsAssignableFrom(ct) || ct.IsAssignableFrom(bt)))
                    return true;
            }
            return false;
        }

        private static ContactAnimFlags GetContactAnimationFlags(
            Component comp,
            Dictionary<Transform, List<(Type bindType, ContactAnimFlags flags)>> animatedContactFlagsByTf)
        {
            if (comp == null || animatedContactFlagsByTf == null || animatedContactFlagsByTf.Count == 0)
                return ContactAnimFlags.None;
            if (!animatedContactFlagsByTf.TryGetValue(comp.transform, out var list) || list == null)
                return ContactAnimFlags.None;
            Type ct = comp.GetType();
            ContactAnimFlags combined = ContactAnimFlags.None;
            for (int i = 0; i < list.Count; i++)
            {
                Type bt = list[i].bindType;
                if (bt != null && (bt == ct || bt.IsAssignableFrom(ct) || ct.IsAssignableFrom(bt)))
                    combined |= list[i].flags;
            }
            return combined;
        }

        private static Matrix4x4 ResolveDeformedSurfaceMatrix(
            Transform tf,
            Transform avatarRoot,
            Dictionary<Transform, Matrix4x4> rawPreWorld,
            Dictionary<Transform, Matrix4x4> propWorldNoFloor,
            Dictionary<Transform, Matrix4x4> postWorldNoFloor,
            Dictionary<Transform, Vector3> isolatedDeltas,
            HashSet<Transform> skeletonSet,
            HashSet<Transform> adjustedAccessoryRoots)
        {
            if (tf == null) return Matrix4x4.identity;
            if (isolatedDeltas != null && isolatedDeltas.ContainsKey(tf)
                && postWorldNoFloor.TryGetValue(tf, out Matrix4x4 directIsoPost))
            {
                return directIsoPost;
            }

            // Walk upward through pure non-skeleton, non-virtual, non-already-adjusted helper containers
            // (e.g. Chest/HolsterAnchor or Hips/SPS/Socket) to inherit an ancestor isolated bone's surface deform.
            Transform cur = tf;
            while (cur != null && cur != avatarRoot)
            {
                if (isolatedDeltas != null && isolatedDeltas.ContainsKey(cur))
                {
                    if (rawPreWorld.TryGetValue(cur, out Matrix4x4 ancPre)
                        && postWorldNoFloor.TryGetValue(cur, out Matrix4x4 ancPost)
                        && rawPreWorld.TryGetValue(tf, out Matrix4x4 tfPre))
                    {
                        return (ancPost * ancPre.inverse) * tfPre;
                    }
                    break;
                }

                if ((skeletonSet != null && skeletonSet.Contains(cur))
                    || BodyStudioPlugin.IsVirtualScaleBone(cur)
                    || (adjustedAccessoryRoots != null && adjustedAccessoryRoots.Contains(cur)))
                {
                    break;
                }

                cur = cur.parent;
            }

            if (postWorldNoFloor.TryGetValue(tf, out Matrix4x4 post))
                return post;
            if (propWorldNoFloor.TryGetValue(tf, out Matrix4x4 prop))
                return prop;
            return tf.localToWorldMatrix;
        }

        private static SerializedProperty GetVrcSourceElement(SerializedProperty sourcesProp, int index)
        {
            if (sourcesProp == null || index < 0) return null;
            if (index < 16)
                return sourcesProp.FindPropertyRelative("source" + index);
            SerializedProperty overflow = sourcesProp.FindPropertyRelative("m_OverflowList")
                ?? sourcesProp.FindPropertyRelative("overflowList");
            int ovIdx = index - 16;
            if (overflow != null && overflow.isArray && ovIdx >= 0 && ovIdx < overflow.arraySize)
                return overflow.GetArrayElementAtIndex(ovIdx);
            return null;
        }

        private static bool ReadBoolProp(SerializedObject so, string name, bool fallback)
        {
            SerializedProperty p = so.FindProperty(name);
            return p != null && p.propertyType == SerializedPropertyType.Boolean ? p.boolValue : fallback;
        }

        private static void SyncConstraintsAndContacts(
            GameObject avatarRoot,
            BodyProtectionSettings prot,
            Dictionary<Transform, Matrix4x4> rawPreWorld,
            Dictionary<Transform, Matrix4x4> propWorldNoFloor,
            Dictionary<Transform, Matrix4x4> postWorldNoFloor,
            Dictionary<Transform, Vector3> isolatedDeltas,
            HashSet<Transform> skeletonSet,
            HashSet<Transform> adjustedAccessoryRoots,
            BodyBonePassResult result,
            bool floorOnly = false)
        {
            if (avatarRoot == null || prot == null || !prot.syncConstraintsAndContacts)
                return;
            if (EditorUtility.IsPersistent(avatarRoot))
                return;

            EnsureConstraintReflection();
            CollectAnimationMasksForConstraintsAndContacts(
                avatarRoot,
                out Dictionary<Transform, List<Type>> animatedConstraintTypesByTf,
                out Dictionary<Transform, List<(Type bindType, ContactAnimFlags flags)>> animatedContactFlagsByTf);

            var syncedRecords = new List<SyncedConstraintRecord>();
            Transform rootTf = avatarRoot.transform;
            Component[] allComponents = avatarRoot.GetComponentsInChildren<Component>(true);

            for (int c = 0; c < allComponents.Length; c++)
            {
                Component comp = allComponents[c];
                if (comp == null || EditorUtility.IsPersistent(comp) || EditorUtility.IsPersistent(comp.gameObject))
                    continue;
                if (comp is Behaviour beh && !beh.enabled)
                    continue;

                Type ct = comp.GetType();
                ConstraintKind cKind = ClassifyConstraint(ct);
                if (cKind != ConstraintKind.None)
                {
                    if (cKind == ConstraintKind.VrcOther || cKind == ConstraintKind.UnityOther)
                        continue;
                    if (IsConstraintDisqualifiedByAnimation(comp, animatedConstraintTypesByTf))
                        continue;

                    SyncSingleTranslationConstraint(
                        comp,
                        cKind,
                        rootTf,
                        rawPreWorld,
                        propWorldNoFloor,
                        postWorldNoFloor,
                        isolatedDeltas,
                        skeletonSet,
                        adjustedAccessoryRoots,
                        syncedRecords, floorOnly);
                }
                else if (!floorOnly && IsVrcContactType(ct))
                {
                    ContactAnimFlags animFlags = GetContactAnimationFlags(comp, animatedContactFlagsByTf);
                    if ((animFlags & ContactAnimFlags.Root) != 0)
                        continue;

                    SyncSingleVrcContact(
                        comp,
                        rootTf,
                        prot.syncSpsContactRadius,
                        animFlags,
                        rawPreWorld,
                        propWorldNoFloor,
                        postWorldNoFloor,
                        isolatedDeltas,
                        skeletonSet,
                        adjustedAccessoryRoots);
                }
            }

            result.SyncedConstraintState = syncedRecords;
        }

        private static void SyncSingleTranslationConstraint(
            Component comp,
            ConstraintKind kind,
            Transform avatarRootTf,
            Dictionary<Transform, Matrix4x4> rawPreWorld,
            Dictionary<Transform, Matrix4x4> propWorldNoFloor,
            Dictionary<Transform, Matrix4x4> postWorldNoFloor,
            Dictionary<Transform, Vector3> isolatedDeltas,
            HashSet<Transform> skeletonSet,
            HashSet<Transform> adjustedAccessoryRoots,
            List<SyncedConstraintRecord> syncedRecords,
            bool floorOnly)
        {
            bool isVrc = kind == ConstraintKind.VrcParent || kind == ConstraintKind.VrcPosition;
            bool isParent = kind == ConstraintKind.VrcParent || kind == ConstraintKind.UnityParent;

            using (var so = new SerializedObject(comp))
            {
                Transform targetTf = comp.transform;
                bool solveLocal = false;
                bool affectsX = true;
                bool affectsY = true;
                bool affectsZ = true;

                if (isVrc)
                {
                    if (ReadBoolProp(so, "FreezeToWorld", false)) return;
                    if (!ReadBoolProp(so, "IsActive", false)) return;
                    if (!ReadBoolProp(so, "Locked", false)) return;

                    SerializedProperty ttProp = so.FindProperty("TargetTransform");
                    if (ttProp != null && ttProp.objectReferenceValue is Transform customTt)
                        targetTf = customTt;

                    solveLocal = ReadBoolProp(so, "SolveInLocalSpace", false);
                    affectsX = ReadBoolProp(so, "AffectsPositionX", true);
                    affectsY = ReadBoolProp(so, "AffectsPositionY", true);
                    affectsZ = ReadBoolProp(so, "AffectsPositionZ", true);
                }
                else
                {
                    bool isActive = s_propIConstraintActive != null
                        ? (bool)s_propIConstraintActive.GetValue(comp, null)
                        : ReadBoolProp(so, "m_Active", false);
                    if (!isActive) return;

                    bool isLocked = s_propIConstraintLocked != null
                        ? (bool)s_propIConstraintLocked.GetValue(comp, null)
                        : ReadBoolProp(so, "m_IsLocked", ReadBoolProp(so, "m_Locked", ReadBoolProp(so, "m_Lock", false)));
                    if (!isLocked) return;

                    affectsX = ReadBoolProp(so, "m_AffectTranslationX", true);
                    affectsY = ReadBoolProp(so, "m_AffectTranslationY", true);
                    affectsZ = ReadBoolProp(so, "m_AffectTranslationZ", true);
                }

                if (targetTf == null || EditorUtility.IsPersistent(targetTf) || !targetTf.IsChildOf(avatarRootTf))
                    return;
                if (!rawPreWorld.TryGetValue(targetTf, out Matrix4x4 preT)
                    || !propWorldNoFloor.TryGetValue(targetTf, out Matrix4x4 liveT))
                    return;

                var sources = new List<SourceEntry>(2);
                SerializedProperty vrcSourcesProp = null;
                SerializedProperty unityOffsetsProp = null;

                if (isVrc)
                {
                    vrcSourcesProp = so.FindProperty("Sources");
                    if (vrcSourcesProp == null) return;
                    SerializedProperty lenProp = vrcSourcesProp.FindPropertyRelative("totalLength")
                        ?? vrcSourcesProp.FindPropertyRelative("m_TotalLength");
                    int count = lenProp != null ? lenProp.intValue : 0;
                    if (count <= 0) return;

                    for (int i = 0; i < count; i++)
                    {
                        SerializedProperty elem = GetVrcSourceElement(vrcSourcesProp, i);
                        if (elem == null) return;
                        Transform srcTf = elem.FindPropertyRelative("SourceTransform")?.objectReferenceValue as Transform;
                        float w = elem.FindPropertyRelative("Weight")?.floatValue ?? 0f;
                        if (srcTf == null)
                        {
                            if (Mathf.Abs(w) > 1e-6f) return;
                            continue;
                        }
                        if (EditorUtility.IsPersistent(srcTf) || !srcTf.IsChildOf(avatarRootTf))
                            return;
                        if (!rawPreWorld.ContainsKey(srcTf) || !propWorldNoFloor.ContainsKey(srcTf))
                            return;
                        if (solveLocal && (targetTf.parent == null || srcTf.parent != targetTf.parent))
                            return;

                        Vector3 offPre = isParent
                            ? (elem.FindPropertyRelative("ParentPositionOffset")?.vector3Value ?? Vector3.zero)
                            : Vector3.zero;
                        sources.Add(new SourceEntry
                        {
                            Index = i,
                            Transform = srcTf,
                            Weight = w,
                            OffsetPre = offPre,
                        });
                    }
                }
                else
                {
                    SerializedProperty mSources = so.FindProperty("m_Sources");
                    if (mSources == null || !mSources.isArray || mSources.arraySize == 0)
                        return;
                    if (isParent)
                    {
                        unityOffsetsProp = so.FindProperty("m_TranslationOffsets");
                        if (unityOffsetsProp == null || !unityOffsetsProp.isArray || unityOffsetsProp.arraySize < mSources.arraySize)
                            return;
                    }

                    for (int i = 0; i < mSources.arraySize; i++)
                    {
                        SerializedProperty elem = mSources.GetArrayElementAtIndex(i);
                        Transform srcTf = elem.FindPropertyRelative("sourceTransform")?.objectReferenceValue as Transform;
                        float w = elem.FindPropertyRelative("weight")?.floatValue ?? 0f;
                        if (srcTf == null)
                        {
                            if (Mathf.Abs(w) > 1e-6f) return;
                            continue;
                        }
                        if (EditorUtility.IsPersistent(srcTf) || !srcTf.IsChildOf(avatarRootTf))
                            return;
                        if (!rawPreWorld.ContainsKey(srcTf) || !propWorldNoFloor.ContainsKey(srcTf))
                            return;

                        Vector3 offPre = isParent
                            ? unityOffsetsProp.GetArrayElementAtIndex(i).vector3Value
                            : Vector3.zero;
                        sources.Add(new SourceEntry
                        {
                            Index = i,
                            Transform = srcTf,
                            Weight = w,
                            OffsetPre = offPre,
                        });
                    }
                }

                if (sources.Count == 0) return;

                SerializedProperty restProp = so.FindProperty(isVrc ? "PositionAtRest" : "m_TranslationAtRest");
                Transform parentTf = targetTf.parent;
                bool hasParentPre = parentTf != null && rawPreWorld.TryGetValue(parentTf, out _);
                Matrix4x4 preParent = hasParentPre ? rawPreWorld[parentTf] : Matrix4x4.identity;
                Matrix4x4 liveParent = (parentTf != null && propWorldNoFloor.TryGetValue(parentTf, out Matrix4x4 lp))
                    ? lp
                    : (parentTf != null ? parentTf.localToWorldMatrix : Matrix4x4.identity);
                Matrix4x4 preParentInv = parentTf != null ? preParent.inverse : Matrix4x4.identity;
                Matrix4x4 liveParentInv = parentTf != null ? liveParent.inverse : Matrix4x4.identity;
                Vector3 localPosPre = parentTf != null
                    ? preParentInv.MultiplyPoint3x4((Vector3)preT.GetColumn(3))
                    : (Vector3)preT.GetColumn(3);

                bool modified = false;
                PositionOffsetSpace resolvedPosSpace = PositionOffsetSpace.ParentLocal;

                if (isParent)
                {
                    float wSum = 0f;
                    Vector3 weightedPreWorld = Vector3.zero;
                    Vector3 weightedPostWorld = Vector3.zero;

                    for (int s = 0; s < sources.Count; s++)
                    {
                        SourceEntry se = sources[s];
                        Transform srcTf = se.Transform;
                        Matrix4x4 srcPre = rawPreWorld[srcTf];
                        Matrix4x4 srcLive = propWorldNoFloor[srcTf];
                        Matrix4x4 srcDef = ResolveDeformedSurfaceMatrix(
                            srcTf, avatarRootTf, rawPreWorld, propWorldNoFloor, postWorldNoFloor,
                            isolatedDeltas, skeletonSet, adjustedAccessoryRoots);

                        Vector3 aPreWorld;
                        Vector3 aPostWorld;
                        Vector3 newOffset;

                        if (solveLocal)
                        {
                            // Sibling SolveInLocalSpace: source & target live in common parentTf local space.
                            Vector3 srcLocalPre = preParentInv.MultiplyPoint3x4((Vector3)srcPre.GetColumn(3));
                            Vector3 srcLocalLive = liveParentInv.MultiplyPoint3x4((Vector3)srcLive.GetColumn(3));
                            Quaternion srcLocalRot = srcTf.localRotation;
                            Vector3 aPreLocal = srcLocalPre + srcLocalRot * se.OffsetPre;
                            aPreWorld = preParent.MultiplyPoint3x4(aPreLocal);
                            Vector3 inSrcPre = srcPre.inverse.MultiplyPoint3x4(aPreWorld);
                            aPostWorld = srcDef.MultiplyPoint3x4(inSrcPre);
                            Vector3 aPostLocal = liveParentInv.MultiplyPoint3x4(aPostWorld);
                            newOffset = Quaternion.Inverse(srcLocalRot) * (aPostLocal - srcLocalLive);
                        }
                        else
                        {
                            Vector3 srcPosPre = (Vector3)srcPre.GetColumn(3);
                            Vector3 srcPosLive = (Vector3)srcLive.GetColumn(3);
                            Quaternion srcWorldRot = srcTf.rotation;
                            aPreWorld = srcPosPre + srcWorldRot * se.OffsetPre;
                            Vector3 inSrcPre = srcPre.inverse.MultiplyPoint3x4(aPreWorld);
                            aPostWorld = srcDef.MultiplyPoint3x4(inSrcPre);
                            newOffset = Quaternion.Inverse(srcWorldRot) * (aPostWorld - srcPosLive);
                        }

                        if ((newOffset - se.OffsetPre).sqrMagnitude > 1e-12f)
                        {
                            if (isVrc)
                            {
                                SerializedProperty offProp = GetVrcSourceElement(vrcSourcesProp, se.Index)?.FindPropertyRelative("ParentPositionOffset");
                                if (offProp != null)
                                {
                                    offProp.vector3Value = newOffset;
                                    modified = true;
                                }
                            }
                            else
                            {
                                unityOffsetsProp.GetArrayElementAtIndex(se.Index).vector3Value = newOffset;
                                modified = true;
                            }
                        }

                        if (se.Weight > 0f)
                        {
                            wSum += se.Weight;
                            weightedPreWorld += aPreWorld * se.Weight;
                            weightedPostWorld += aPostWorld * se.Weight;
                        }
                    }

                    if (restProp != null)
                    {
                        Vector3 restPre = restProp.vector3Value;
                        Vector3 newRest = ComputeUpdatedPositionAtRest(
                            restPre,
                            localPosPre,
                            targetTf.localPosition,
                            wSum > 1e-6f,
                            wSum > 1e-6f ? (weightedPreWorld / wSum) : Vector3.zero,
                            wSum > 1e-6f ? (weightedPostWorld / wSum) : Vector3.zero,
                            parentTf != null,
                            in preParentInv,
                            in liveParentInv,
                            affectsX,
                            affectsY,
                            affectsZ);
                        if ((newRest - restPre).sqrMagnitude > 1e-12f)
                        {
                            restProp.vector3Value = newRest;
                            modified = true;
                        }
                    }
                }
                else
                {
                    SerializedProperty posOffProp = so.FindProperty(isVrc ? "PositionOffset" : "m_TranslationOffset");
                    if (posOffProp == null) return;

                    float wSum = 0f;
                    Vector3 srcAvgPreWorld = Vector3.zero;
                    Vector3 srcAvgLiveWorld = Vector3.zero;
                    for (int s = 0; s < sources.Count; s++)
                    {
                        SourceEntry se = sources[s];
                        if (se.Weight <= 0f) continue;
                        wSum += se.Weight;
                        srcAvgPreWorld += (Vector3)rawPreWorld[se.Transform].GetColumn(3) * se.Weight;
                        srcAvgLiveWorld += (Vector3)propWorldNoFloor[se.Transform].GetColumn(3) * se.Weight;
                    }

                    Vector3 offsetPre = posOffProp.vector3Value;
                    Vector3 targetPosPreWorld = (Vector3)preT.GetColumn(3);
                    Vector3 aPreWorld = targetPosPreWorld;
                    Vector3 aPostWorld = targetPosPreWorld;

                    if (wSum > 1e-6f)
                    {
                        srcAvgPreWorld /= wSum;
                        srcAvgLiveWorld /= wSum;

                        resolvedPosSpace = DetectPositionOffsetSpace(
                            offsetPre,
                            targetPosPreWorld,
                            srcAvgPreWorld,
                            parentTf != null,
                            in preParent,
                            in preParentInv,
                            targetTf.rotation,
                            solveLocal,
                            affectsX,
                            affectsY,
                            affectsZ);

                        Vector3 worldOffsetPre = ConvertOffsetToWorldDelta(
                            offsetPre, resolvedPosSpace, parentTf != null, in preParent, targetTf.rotation);
                        aPreWorld = srcAvgPreWorld + worldOffsetPre;

                        Vector3 accumPost = Vector3.zero;
                        for (int s = 0; s < sources.Count; s++)
                        {
                            SourceEntry se = sources[s];
                            if (se.Weight <= 0f) continue;
                            Transform srcTf = se.Transform;
                            Matrix4x4 srcPre = rawPreWorld[srcTf];
                            Matrix4x4 srcDef = ResolveDeformedSurfaceMatrix(
                                srcTf, avatarRootTf, rawPreWorld, propWorldNoFloor, postWorldNoFloor,
                                isolatedDeltas, skeletonSet, adjustedAccessoryRoots);
                            Vector3 inSrcPre = srcPre.inverse.MultiplyPoint3x4(aPreWorld);
                            accumPost += srcDef.MultiplyPoint3x4(inSrcPre) * se.Weight;
                        }
                        aPostWorld = accumPost / wSum;

                        Vector3 newRawOffset = ConvertWorldDeltaToOffset(
                            aPostWorld - srcAvgLiveWorld,
                            resolvedPosSpace,
                            parentTf != null,
                            in liveParentInv,
                            targetTf.rotation);

                        Vector3 newOffset = new Vector3(
                            affectsX ? newRawOffset.x : offsetPre.x,
                            affectsY ? newRawOffset.y : offsetPre.y,
                            affectsZ ? newRawOffset.z : offsetPre.z);
                        if ((newOffset - offsetPre).sqrMagnitude > 1e-12f)
                        {
                            posOffProp.vector3Value = newOffset;
                            modified = true;
                        }
                    }

                    if (restProp != null)
                    {
                        Vector3 restPre = restProp.vector3Value;
                        Vector3 newRest = ComputeUpdatedPositionAtRest(
                            restPre,
                            localPosPre,
                            targetTf.localPosition,
                            wSum > 1e-6f,
                            aPreWorld,
                            aPostWorld,
                            parentTf != null,
                            in preParentInv,
                            in liveParentInv,
                            affectsX,
                            affectsY,
                            affectsZ);
                        if ((newRest - restPre).sqrMagnitude > 1e-12f)
                        {
                            restProp.vector3Value = newRest;
                            modified = true;
                        }
                    }
                }

                if (modified && !floorOnly)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    if (isVrc && Application.isPlaying && s_vrcApplyConfigChanges != null)
                    {
                        try { s_vrcApplyConfigChanges.Invoke(comp, null); }
                        catch { /* Ignore runtime Burst job refresh errors in headless/editor builds */ }
                    }
                }

                var rec = new SyncedConstraintRecord
                {
                    Component = comp,
                    IsVrc = isVrc,
                    IsParentConstraint = isParent,
                    SolveInLocalSpace = solveLocal,
                    TargetTransform = targetTf,
                    AffectsX = affectsX,
                    AffectsY = affectsY,
                    AffectsZ = affectsZ,
                    PosOffsetSpace = resolvedPosSpace,
                };
                for (int s = 0; s < sources.Count; s++)
                    rec.Sources.Add((sources[s].Index, sources[s].Transform, sources[s].Weight));
                syncedRecords.Add(rec);
            }
        }

        private static Vector3 ComputeUpdatedPositionAtRest(
            Vector3 restPre,
            Vector3 localPosPre,
            Vector3 localPosLive,
            bool hasConstrainedTarget,
            Vector3 constrainedPreWorld,
            Vector3 constrainedPostWorld,
            bool hasParent,
            in Matrix4x4 preParentInv,
            in Matrix4x4 liveParentInv,
            bool affectsX,
            bool affectsY,
            bool affectsZ)
        {
            Vector3 lTargetPre = hasParent ? preParentInv.MultiplyPoint3x4(constrainedPreWorld) : constrainedPreWorld;
            Vector3 lTargetPost = hasParent ? liveParentInv.MultiplyPoint3x4(constrainedPostWorld) : constrainedPostWorld;

            Vector3 newRest = restPre;
            newRest.x = (affectsX && hasConstrainedTarget)
                ? restPre.x + (lTargetPost.x - lTargetPre.x)
                : restPre.x + (localPosLive.x - localPosPre.x);
            newRest.y = (affectsY && hasConstrainedTarget)
                ? restPre.y + (lTargetPost.y - lTargetPre.y)
                : restPre.y + (localPosLive.y - localPosPre.y);
            newRest.z = (affectsZ && hasConstrainedTarget)
                ? restPre.z + (lTargetPost.z - lTargetPre.z)
                : restPre.z + (localPosLive.z - localPosPre.z);
            return newRest;
        }

        private static PositionOffsetSpace DetectPositionOffsetSpace(
            Vector3 offsetPre,
            Vector3 targetPreWorld,
            Vector3 srcAvgPreWorld,
            bool hasParent,
            in Matrix4x4 preParent,
            in Matrix4x4 preParentInv,
            Quaternion targetRot,
            bool solveLocal,
            bool affectsX,
            bool affectsY,
            bool affectsZ)
        {
            if (solveLocal || !hasParent)
                return hasParent ? PositionOffsetSpace.ParentLocal : PositionOffsetSpace.World;
            if (offsetPre.sqrMagnitude <= 1e-10f)
                return PositionOffsetSpace.ParentLocal;

            Vector3 expParent = preParentInv.MultiplyPoint3x4(targetPreWorld) - preParentInv.MultiplyPoint3x4(srcAvgPreWorld);
            Vector3 expWorld = targetPreWorld - srcAvgPreWorld;
            Vector3 expSelfRot = Quaternion.Inverse(targetRot) * expWorld;

            float errParent = MaskedSqrError(offsetPre, expParent, affectsX, affectsY, affectsZ);
            float errWorld = MaskedSqrError(offsetPre, expWorld, affectsX, affectsY, affectsZ);
            float errSelfRot = MaskedSqrError(offsetPre, expSelfRot, affectsX, affectsY, affectsZ);

            if (errParent <= errWorld && errParent <= errSelfRot)
                return PositionOffsetSpace.ParentLocal;
            if (errWorld <= errSelfRot)
                return PositionOffsetSpace.World;
            return PositionOffsetSpace.SelfRotation;
        }

        private static float MaskedSqrError(Vector3 a, Vector3 b, bool ax, bool ay, bool az)
        {
            float dx = ax ? (a.x - b.x) : 0f;
            float dy = ay ? (a.y - b.y) : 0f;
            float dz = az ? (a.z - b.z) : 0f;
            return dx * dx + dy * dy + dz * dz;
        }

        private static Vector3 ConvertOffsetToWorldDelta(
            Vector3 offset,
            PositionOffsetSpace space,
            bool hasParent,
            in Matrix4x4 parentWorld,
            Quaternion targetRot)
        {
            switch (space)
            {
                case PositionOffsetSpace.ParentLocal:
                    return hasParent ? parentWorld.MultiplyVector(offset) : offset;
                case PositionOffsetSpace.SelfRotation:
                    return targetRot * offset;
                default:
                    return offset;
            }
        }

        private static Vector3 ConvertWorldDeltaToOffset(
            Vector3 worldDelta,
            PositionOffsetSpace space,
            bool hasParent,
            in Matrix4x4 parentWorldInv,
            Quaternion targetRot)
        {
            switch (space)
            {
                case PositionOffsetSpace.ParentLocal:
                    return hasParent ? parentWorldInv.MultiplyVector(worldDelta) : worldDelta;
                case PositionOffsetSpace.SelfRotation:
                    return Quaternion.Inverse(targetRot) * worldDelta;
                default:
                    return worldDelta;
            }
        }

        internal static void ApplyPostFloorConstraintSync(GameObject avatarRoot, BodyBonePassResult boneResult)
        {
            if (avatarRoot == null || boneResult == null || boneResult.PostFloorConstraintsSynced)
                return;
            boneResult.PostFloorConstraintsSynced = true;

            if (EditorUtility.IsPersistent(avatarRoot))
                return;
            if (!(boneResult.SyncedConstraintState is List<SyncedConstraintRecord> records) || records.Count == 0)
                return;

            Transform refBone = boneResult.BoneMap?.Hips ?? BodyStudioBoneResolver.FindFloorShiftPivot(avatarRoot, boneResult.BoneMap);
            if (refBone == null || !boneResult.PropWorldNoFloor.TryGetValue(refBone, out Matrix4x4 refPreFloor))
                return;

            // MA projects the marker in the hips parent's space. On tilted, stretched rigs
            // even a marker with zero world Y offset can produce a vertical shift.
            float actualFloorShiftY = refBone.position.y - refPreFloor.GetColumn(3).y;
            if (float.IsNaN(actualFloorShiftY) || float.IsInfinity(actualFloorShiftY) || Mathf.Abs(actualFloorShiftY) <= 1e-5f)
                return;

            Vector3 floorShiftWorld = Vector3.up * actualFloorShiftY;
            float shiftTol = Mathf.Abs(actualFloorShiftY) * 0.25f;

            bool IsFloorShifted(Transform tf)
            {
                if (tf == null || !boneResult.PropWorldNoFloor.TryGetValue(tf, out Matrix4x4 preF))
                    return false;
                float dy = tf.position.y - preF.GetColumn(3).y;
                return Mathf.Abs(dy - actualFloorShiftY) <= shiftTol;
            }

            EnsureConstraintReflection();

            for (int r = 0; r < records.Count; r++)
            {
                SyncedConstraintRecord rec = records[r];
                if (rec == null || rec.Component == null || rec.TargetTransform == null || rec.SolveInLocalSpace)
                    continue;
                if (EditorUtility.IsPersistent(rec.Component) || EditorUtility.IsPersistent(rec.TargetTransform))
                    continue;

                bool tShifted = IsFloorShifted(rec.TargetTransform);
                Transform parentTf = rec.TargetTransform.parent;
                bool pShifted = parentTf != null && IsFloorShifted(parentTf);

                float wSum = 0f;
                float shiftedWSum = 0f;
                float unshiftedWSum = 0f;
                bool anyMismatch = pShifted != tShifted;

                for (int s = 0; s < rec.Sources.Count; s++)
                {
                    var src = rec.Sources[s];
                    if (src.sourceTf == null) continue;
                    bool sShifted = IsFloorShifted(src.sourceTf);
                    if (sShifted != tShifted) anyMismatch = true;
                    if (src.weight > 0f)
                    {
                        wSum += src.weight;
                        if (sShifted) shiftedWSum += src.weight;
                        else unshiftedWSum += src.weight;
                    }
                }

                if (!anyMismatch) continue;

                using (var so = new SerializedObject(rec.Component))
                {
                    bool modified = false;
                    SerializedProperty restProp = so.FindProperty(rec.IsVrc ? "PositionAtRest" : "m_TranslationAtRest");
                    Matrix4x4 parentWorldInv = parentTf != null ? parentTf.worldToLocalMatrix : Matrix4x4.identity;

                    if (rec.IsParentConstraint)
                    {
                        if (tShifted)
                        {
                            SerializedProperty vrcSources = rec.IsVrc ? so.FindProperty("Sources") : null;
                            SerializedProperty unityOffsets = !rec.IsVrc ? so.FindProperty("m_TranslationOffsets") : null;

                            for (int s = 0; s < rec.Sources.Count; s++)
                            {
                                var src = rec.Sources[s];
                                if (src.sourceTf == null || IsFloorShifted(src.sourceTf)) continue;

                                Vector3 addLocal = Quaternion.Inverse(src.sourceTf.rotation) * floorShiftWorld;
                                if (rec.IsVrc)
                                {
                                    SerializedProperty offProp = GetVrcSourceElement(vrcSources, src.sourceIndex)?.FindPropertyRelative("ParentPositionOffset");
                                    if (offProp != null)
                                    {
                                        offProp.vector3Value += addLocal;
                                        modified = true;
                                    }
                                }
                                else if (unityOffsets != null && src.sourceIndex < unityOffsets.arraySize)
                                {
                                    SerializedProperty offProp = unityOffsets.GetArrayElementAtIndex(src.sourceIndex);
                                    offProp.vector3Value += addLocal;
                                    modified = true;
                                }
                            }

                            if (!pShifted && restProp != null)
                            {
                                Vector3 addRest = parentTf != null ? parentWorldInv.MultiplyVector(floorShiftWorld) : floorShiftWorld;
                                modified |= ApplyMaskedRestDelta(restProp, addRest, rec.AffectsX, rec.AffectsY, rec.AffectsZ);
                            }
                        }
                        else if (shiftedWSum > 1e-6f && wSum > 1e-6f && restProp != null)
                        {
                            // Target is outside floor-shifted Armature while source(s) moved with FloorAdjuster:
                            // source ParentPositionOffset already carries the world anchor; update PositionAtRest on active axes only.
                            Vector3 worldDelta = floorShiftWorld * (shiftedWSum / wSum);
                            Vector3 addRest = parentTf != null ? parentWorldInv.MultiplyVector(worldDelta) : worldDelta;
                            modified |= ApplyMaskedRestDelta(restProp, addRest, rec.AffectsX, rec.AffectsY, rec.AffectsZ);
                        }
                    }
                    else
                    {
                        SerializedProperty posOffProp = so.FindProperty(rec.IsVrc ? "PositionOffset" : "m_TranslationOffset");
                        if (tShifted && unshiftedWSum > 1e-6f && wSum > 1e-6f && posOffProp != null)
                        {
                            Vector3 worldDelta = floorShiftWorld * (unshiftedWSum / wSum);
                            Vector3 rawAdd = ConvertWorldDeltaToOffset(
                                worldDelta,
                                rec.PosOffsetSpace,
                                parentTf != null,
                                in parentWorldInv,
                                rec.TargetTransform.rotation);
                            Vector3 cur = posOffProp.vector3Value;
                            Vector3 next = new Vector3(
                                rec.AffectsX ? cur.x + rawAdd.x : cur.x,
                                rec.AffectsY ? cur.y + rawAdd.y : cur.y,
                                rec.AffectsZ ? cur.z + rawAdd.z : cur.z);
                            if ((next - cur).sqrMagnitude > 1e-12f)
                            {
                                posOffProp.vector3Value = next;
                                modified = true;
                            }

                            if (!pShifted && restProp != null)
                            {
                                Vector3 addRest = parentTf != null ? parentWorldInv.MultiplyVector(floorShiftWorld) : floorShiftWorld;
                                modified |= ApplyMaskedRestDelta(restProp, addRest, rec.AffectsX, rec.AffectsY, rec.AffectsZ);
                            }
                        }
                        else if (!tShifted && shiftedWSum > 1e-6f && wSum > 1e-6f && restProp != null)
                        {
                            Vector3 worldDelta = floorShiftWorld * (shiftedWSum / wSum);
                            Vector3 addRest = parentTf != null ? parentWorldInv.MultiplyVector(worldDelta) : worldDelta;
                            modified |= ApplyMaskedRestDelta(restProp, addRest, rec.AffectsX, rec.AffectsY, rec.AffectsZ);
                        }
                    }

                    if (modified)
                    {
                        so.ApplyModifiedPropertiesWithoutUndo();
                        if (rec.IsVrc && Application.isPlaying && s_vrcApplyConfigChanges != null)
                        {
                            try { s_vrcApplyConfigChanges.Invoke(rec.Component, null); }
                            catch { }
                        }
                    }
                }
            }
        }

        private static bool ApplyMaskedRestDelta(SerializedProperty restProp, Vector3 delta, bool ax, bool ay, bool az)
        {
            Vector3 cur = restProp.vector3Value;
            Vector3 next = new Vector3(
                ax ? cur.x + delta.x : cur.x,
                ay ? cur.y + delta.y : cur.y,
                az ? cur.z + delta.z : cur.z);
            if ((next - cur).sqrMagnitude <= 1e-12f)
                return false;
            restProp.vector3Value = next;
            return true;
        }

        private static void SyncSingleVrcContact(
            Component comp,
            Transform avatarRootTf,
            bool syncSpsContactRadius,
            ContactAnimFlags animFlags,
            Dictionary<Transform, Matrix4x4> rawPreWorld,
            Dictionary<Transform, Matrix4x4> propWorldNoFloor,
            Dictionary<Transform, Matrix4x4> postWorldNoFloor,
            Dictionary<Transform, Vector3> isolatedDeltas,
            HashSet<Transform> skeletonSet,
            HashSet<Transform> adjustedAccessoryRoots)
        {
            using (var so = new SerializedObject(comp))
            {
                SerializedProperty rootProp = so.FindProperty("rootTransform");
                SerializedProperty posProp = so.FindProperty("position");
                SerializedProperty radProp = so.FindProperty("radius");
                SerializedProperty heightProp = so.FindProperty("height");
                if (posProp == null && radProp == null) return;

                Transform effectiveTarget = (rootProp != null && rootProp.objectReferenceValue is Transform rt)
                    ? rt
                    : comp.transform;
                if (effectiveTarget == null || EditorUtility.IsPersistent(effectiveTarget) || !effectiveTarget.IsChildOf(avatarRootTf))
                    return;
                if (!propWorldNoFloor.TryGetValue(effectiveTarget, out Matrix4x4 propT))
                    return;

                Matrix4x4 defT = ResolveDeformedSurfaceMatrix(
                    effectiveTarget, avatarRootTf, rawPreWorld, propWorldNoFloor, postWorldNoFloor,
                    isolatedDeltas, skeletonSet, adjustedAccessoryRoots);

                // VRChat Contacts already scale position, radius, and height by rootTransform.lossyScale (propT).
                // localIso = propT^-1 * defT cancels ALL propagating scale and extracts strictly the isolated deform.
                Matrix4x4 localIso = propT.inverse * defT;
                if (IsIdentityMatrix(in localIso, 1e-5f))
                    return;

                bool isSps = IsSpsContact(comp, so, effectiveTarget, avatarRootTf);
                bool modified = false;

                if (posProp != null && (animFlags & ContactAnimFlags.Position) == 0)
                {
                    Vector3 oldPos = posProp.vector3Value;
                    Vector3 newPos = localIso.MultiplyPoint3x4(oldPos);
                    if ((newPos - oldPos).sqrMagnitude > 1e-12f)
                    {
                        posProp.vector3Value = newPos;
                        modified = true;
                    }
                }

                if ((!isSps || syncSpsContactRadius) && radProp != null && (animFlags & ContactAnimFlags.Size) == 0)
                {
                    SerializedProperty shapeProp = so.FindProperty("shapeType");
                    SerializedProperty rotProp = so.FindProperty("rotation");
                    int shapeType = shapeProp != null ? shapeProp.intValue : (heightProp != null && heightProp.floatValue > 0f ? 1 : 0);
                    Quaternion colRot = rotProp != null ? rotProp.quaternionValue : Quaternion.identity;

                    if (shapeType == 1) // Capsule (local +Y axis rotated by colRot)
                    {
                        Vector3 axisX = colRot * Vector3.right;
                        Vector3 axisY = colRot * Vector3.up;
                        Vector3 axisZ = colRot * Vector3.forward;
                        float rx = localIso.MultiplyVector(axisX).magnitude;
                        float hy = localIso.MultiplyVector(axisY).magnitude;
                        float rz = localIso.MultiplyVector(axisZ).magnitude;
                        float radScale = Mathf.Sqrt(Mathf.Max(1e-8f, rx * rz));
                        if (Mathf.Abs(radScale - 1f) > 1e-4f)
                        {
                            radProp.floatValue *= radScale;
                            modified = true;
                        }
                        if (heightProp != null && Mathf.Abs(hy - 1f) > 1e-4f)
                        {
                            heightProp.floatValue *= hy;
                            modified = true;
                        }
                    }
                    else
                    {
                        float radScale = GeomMeanScale(localIso);
                        if (Mathf.Abs(radScale - 1f) > 1e-4f)
                        {
                            radProp.floatValue *= radScale;
                            if (heightProp != null) heightProp.floatValue *= radScale;
                            modified = true;
                        }
                    }
                }

                if (modified)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        private static bool IsSpsContact(Component comp, SerializedObject so, Transform effectiveTarget, Transform avatarRootTf)
        {
            if (HasSpsHierarchyOrComponentMarker(comp.transform, avatarRootTf))
                return true;
            if (effectiveTarget != comp.transform && HasSpsHierarchyOrComponentMarker(effectiveTarget, avatarRootTf))
                return true;

            SerializedProperty paramProp = so.FindProperty("parameter");
            if (paramProp != null && paramProp.propertyType == SerializedPropertyType.String)
            {
                string param = paramProp.stringValue;
                if (!string.IsNullOrEmpty(param) && ContainsSpsMarkerToken(param, includeTagTokens: true))
                    return true;
            }

            SerializedProperty tagsProp = so.FindProperty("collisionTags");
            if (tagsProp != null && tagsProp.isArray)
            {
                for (int i = 0; i < tagsProp.arraySize; i++)
                {
                    SerializedProperty elem = tagsProp.GetArrayElementAtIndex(i);
                    if (elem != null && elem.propertyType == SerializedPropertyType.String)
                    {
                        string tag = elem.stringValue;
                        if (!string.IsNullOrEmpty(tag) && ContainsSpsMarkerToken(tag, includeTagTokens: true))
                            return true;
                    }
                }
            }

            return false;
        }

        private static bool HasSpsHierarchyOrComponentMarker(Transform leaf, Transform avatarRootTf)
        {
            Transform cur = leaf;
            while (cur != null && cur != avatarRootTf)
            {
                string n = cur.name;
                if (!string.IsNullOrEmpty(n) && ContainsSpsMarkerToken(n, includeTagTokens: false))
                    return true;

                Component[] comps = cur.GetComponents<Component>();
                for (int i = 0; i < comps.Length; i++)
                {
                    Component c = comps[i];
                    if (c == null) continue;
                    string tn = c.GetType().Name;
                    if (ContainsAcronymToken(tn, "SPS")
                        || tn.IndexOf("SuperPlug", StringComparison.OrdinalIgnoreCase) >= 0
                        || tn.IndexOf("Wholesome", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }

                cur = cur.parent;
            }
            return false;
        }

        private static bool ContainsSpsMarkerToken(string text, bool includeTagTokens)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (ContainsAcronymToken(text, "SPS")) return true;
            if (text.IndexOf("SuperPlug", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Super_Plug", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Super Plug", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Wholesome", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (includeTagTokens)
            {
                if (ContainsAcronymToken(text, "PCS")
                    || ContainsAcronymToken(text, "DPS")
                    || text.IndexOf("Orifice", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("Penetrator", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsAcronymToken(string text, string acronymUpper)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(acronymUpper)) return false;
            int len = acronymUpper.Length;
            int idx = 0;
            while ((idx = text.IndexOf(acronymUpper, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                bool prevLetter = idx > 0 && IsAsciiLetter(text[idx - 1]);
                int endIdx = idx + len;
                bool nextLetter = endIdx < text.Length && IsAsciiLetter(text[endIdx]);

                if (!prevLetter && !nextLetter)
                    return true;

                // Allow CamelCase boundaries such as "MySPS" or "SPSSocket" while rejecting words like "clasps"/"wasps".
                bool matchAllUpper = true;
                for (int k = 0; k < len; k++)
                {
                    char ch = text[idx + k];
                    if (ch < 'A' || ch > 'Z') { matchAllUpper = false; break; }
                }
                if (matchAllUpper)
                {
                    bool prevOk = !prevLetter || (text[idx - 1] >= 'a' && text[idx - 1] <= 'z');
                    bool nextOk = !nextLetter
                        || (text[endIdx] >= 'a' && text[endIdx] <= 'z')
                        || (endIdx + 1 < text.Length && text[endIdx] >= 'A' && text[endIdx] <= 'Z'
                            && text[endIdx + 1] >= 'a' && text[endIdx + 1] <= 'z');
                    if (prevOk && nextOk)
                        return true;
                }

                idx++;
            }
            return false;
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }
    }
}
