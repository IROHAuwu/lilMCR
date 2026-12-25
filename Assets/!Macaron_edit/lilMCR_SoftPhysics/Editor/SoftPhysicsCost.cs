#if LILMCR_VRCSDK_AVATARS
using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Dynamics.Constraint;
using VRC.SDK3.Dynamics.Contact;
using VRC.SDK3.Dynamics.PhysBone;
using VRC.SDKBase.Validation.Performance;
using VRC.SDKBase.Validation.Performance.Scanners;
using VRC.SDKBase.Validation.Performance.Stats;

namespace lilMCR.SoftPhysics
{
    /// <summary>The numbers of VRChat's performance rank that the rig changes. The SDK itself counts them and says where a rank ends.</summary>
    internal struct SoftCost
    {
        public int physBones, transforms, colliders, checks, contacts, constraints, depth;

        /// <param name="only">Leaves out everything else. Null counts all.</param>
        public static SoftCost Of(GameObject avatar, Component only = null)
        {
            var stats = new AvatarPerformanceStats(Mobile);
            AvatarPerformance.IgnoreDelegate skip = c => only != null ? c != only : EditorOnly(c, avatar.transform);
            foreach (AbstractPerformanceScanner s in new AbstractPerformanceScanner[] { new PhysBonePerformanceScanner(), new ContactPerformanceScanner(), new ConstraintsPerformanceScanner() })
                s.RunPerformanceScan(avatar, stats, skip);
            AvatarPerformanceStats.PhysBoneStats bones = stats.physBone.GetValueOrDefault();
            return new SoftCost
            {
                physBones = bones.componentCount, transforms = bones.transformCount, colliders = bones.colliderCount, checks = bones.collisionCheckCount,
                contacts = stats.contactCount.GetValueOrDefault(), constraints = stats.constraintsCount.GetValueOrDefault(), depth = stats.constraintDepth.GetValueOrDefault(),
            };
        }

        // A phone's ranks end much earlier. Which ones count is decided by the platform the avatar is built for.
        static bool Mobile { get { return EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android || EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS; } }

        // A folder above the avatar may be marked as well. That says nothing about the avatar itself.
        internal static bool EditorOnly(Component c, Transform avatar)
        {
            for (Transform t = c.transform; t != null && t != avatar; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        static SoftCost Limit(PerformanceRating rating)
        {
            AvatarPerformanceStatsLevel l = AvatarPerformanceStats.GetStatLevelForRating(rating, Mobile);
            return new SoftCost
            {
                physBones = l.physBone.componentCount, transforms = l.physBone.transformCount, colliders = l.physBone.colliderCount, checks = l.physBone.collisionCheckCount,
                contacts = l.contactCount, constraints = l.constraintsCount, depth = l.constraintDepth,
            };
        }

        /// <summary>
        /// The avatar stays within "Medium", or within the rank it already has below that. Taking things away from an avatar
        /// that is past the last limit would cost quality and gain nothing.
        /// </summary>
        public bool Fits(SoftCost add)
        {
            SoftCost medium = Limit(PerformanceRating.Medium), poor = Limit(PerformanceRating.Poor);
            return Fits(physBones, add.physBones, medium.physBones, poor.physBones) && Fits(transforms, add.transforms, medium.transforms, poor.transforms)
                && Fits(colliders, add.colliders, medium.colliders, poor.colliders) && Fits(checks, add.checks, medium.checks, poor.checks)
                && Fits(contacts, add.contacts, medium.contacts, poor.contacts)
                && Fits(constraints, add.constraints, medium.constraints, poor.constraints) && Fits(depth, add.depth, medium.depth, poor.depth);
        }

        internal static bool Fits(int now, int add, int medium, int poor)
        {
            return now > poor || now + add <= (now <= medium ? medium : poor);
        }
    }
}
#endif
