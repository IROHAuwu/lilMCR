using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Resolves Humanoid and JP/VRChat auxiliary bones (breast chains, hip/butt bones),
    /// computes axis-agnostic bone deformation targets and pre/post world matrices,
    /// estimates body metrics, and runs Doctor compatibility diagnostics.
    /// </summary>
    public static partial class BodyStudioBoneResolver
    {
        private sealed class CacheEntry
        {
            public GameObject AvatarRoot;
            public Animator Animator;
            public int TransformCount;
            public BodyBoneMap Map;
        }

        private struct HeadVisualBounds
        {
            public bool IsValid;
            public Vector3 ChinLocalToHead;
            public Vector3 VisualTopLocalToHead;
        }

        private struct MaBoneBinding
        {
            public Transform SourceBone;
            public Transform TargetBone;
            public bool UseSkinMatrix;
            // The bone itself is put under TargetBone, not one above it.
            public bool IsRoot;
            public Component Owner;
        }

        private struct VisemeCacheEntry
        {
            public int TransformCount;
            public SkinnedMeshRenderer Smr;
            public int MeshId;
            public bool IsUnifiedBody;
        }

        private sealed class FootVertCacheEntry
        {
            public int VertexCount;
            public int BlendShapeHash;
            public int FootBonesHash;
            public int BoneLen;
            public Matrix4x4[] Bindposes;
            public Vector3[] Positions;
            public int[] Offsets;
            public int[] Counts;
            public int[] BoneIndices;
            public float[] Weights;
        }

        private static readonly Dictionary<int, CacheEntry> s_cache = new Dictionary<int, CacheEntry>();
        private static readonly Dictionary<int, (int tfCount, BodyBaselineProfile profile)> s_baselineCache = new Dictionary<int, (int, BodyBaselineProfile)>();
        private static readonly Dictionary<int, (int sig, HeadVisualBounds bounds)> s_headBoundsCache = new Dictionary<int, (int, HeadVisualBounds)>();
        private static readonly Dictionary<int, (int tfCount, List<MaBoneBinding> bindings)> s_maBindingCache = new Dictionary<int, (int, List<MaBoneBinding>)>();
        private static readonly Dictionary<int, VisemeCacheEntry> s_visemeCache = new Dictionary<int, VisemeCacheEntry>();
        private static readonly Dictionary<long, FootVertCacheEntry> s_footVertCache = new Dictionary<long, FootVertCacheEntry>();

        private static Type s_cachedMaMergeType;
        private static System.Reflection.FieldInfo s_maMergeTargetField;
        private static System.Reflection.FieldInfo s_maMergePrefixField;
        private static System.Reflection.FieldInfo s_maMergeSuffixField;
        private static System.Reflection.MethodInfo s_maObjRefGetMethod;
        private static System.Reflection.FieldInfo s_maObjRefPathField;

        private static Type s_cachedMaProxyType;
        private static System.Reflection.PropertyInfo s_maProxyTargetProp;
        private static System.Reflection.FieldInfo s_maProxyBoneRefField;
        private static System.Reflection.FieldInfo s_maProxySubPathField;

        private static readonly string[] HeadCrownExcludeTokens =
        {
            "ahoge", "ear", "kemono", "neko", "cat", "fox", "wolf", "bunny", "rabbit",
            "horn", "halo", "wing", "hat", "cap", "beret", "crown", "tiara",
            "headdress", "headband", "ribbon", "bow", "pin", "clip", "star", "flower",
            "acc", "glass", "goggle", "headphone", "mask", "toast", "jam", "tail",
            "twin", "ponytail", "odango", "choker", "collar", "dress", "top",
            "botom", "bottom", "shirt", "skirt", "shoe", "sock", "apron", "belt",
            "strap", "bag", "receipt", "\u7fbd", "\u8033", "\u89d2", "\u8f2a", "\u5e3d",
            "\u30a2\u30db\u6bdb"
        };

        private static readonly string[] ExcludeAuxTokens =
        {
            "hair", "kami", "ahoge", "bang", "tail", "shippo", "ear", "mimi",
            "wing", "hane", "ribbon", "skirt", "cloth", "sleeve", "cape",
            "collider", "col_", "_col", "eye", "jaw", "tongue", "tear", "cheek_face",
            "accessory", "acc_", "necklace", "choker", "collar_"
        };

        private static readonly string[] BreastIncludeTokens =
        {
            "breast", "oppai", "mune", "bust", "boob", "chichi", "munamoto", "pectoral"
        };

        private static readonly string[] BreastJapaneseTokens =
        {
            "\u4e73", "\u80f8"
        };

        private static readonly string[] HipAuxIncludeTokens =
        {
            "butt", "shiri", "oshiri", "glute", "hip_", "hips_", "hip.", "hips.", "hip-", "hips-", "pelvis_"
        };

        private static readonly string[] HipAuxJapaneseTokens =
        {
            "\u5c3b", "\u304a\u5c3b"
        };

        private static readonly string[] LimbAuxIncludeTokens =
        {
            "twist", "roll", "supplement", "supple", "helper", "support",
            "hiza", "hiji", "tekubi", "ashikubi", "ulna", "radius", "patella",
            "\u88dc\u52a9", "\u306d\u3058\u308a", "\u637b\u308a"
        };

        private static readonly string[] LimbAuxWordTokens =
        {
            "knee", "elbow", "wrist", "ankle", "sub"
        };

        private static readonly string[] LimbAuxRejectTokens =
        {
            "skirt", "sleeve", "cuff", "frill", "ribbon", "armor", "pad", "guard",
            "holster", "weapon", "prop", "ring", "bracelet", "watch", "bangle",
            "garter", "sock", "stocking", "boot", "shoe", "lace", "strap", "belt", "bag"
        };

        private static readonly HumanBodyBones[] LeftFingerBones =
        {
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
        };

        private static readonly HumanBodyBones[] RightFingerBones =
        {
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
        };

        private static readonly Dictionary<int, int> s_avatarInvalidateRev = new Dictionary<int, int>();
        private static int s_globalInvalidateRev = 1;

        private static int GetAvatarCacheToken(GameObject avatarRoot)
        {
            if (avatarRoot == null) return 0;
            int id = avatarRoot.GetInstanceID();
            int localRev = s_avatarInvalidateRev.TryGetValue(id, out int r) ? r : 0;
            int rootChildren = avatarRoot.transform.childCount;
            return unchecked(((s_globalInvalidateRev * 397) ^ (localRev * 31)) ^ rootChildren);
        }

        public static void InvalidateCache(GameObject avatarRoot = null)
        {
            if (avatarRoot == null)
            {
                s_globalInvalidateRev++;
                s_avatarInvalidateRev.Clear();
                s_cache.Clear();
                s_baselineCache.Clear();
                s_headBoundsCache.Clear();
                s_maBindingCache.Clear();
                s_attachmentCache.Clear();
                s_visemeCache.Clear();
                s_footVertCache.Clear();
                return;
            }
            int id = avatarRoot.GetInstanceID();
            s_avatarInvalidateRev[id] = (s_avatarInvalidateRev.TryGetValue(id, out int r) ? r : 0) + 1;
            s_cache.Remove(id);
            s_baselineCache.Remove(id);
            s_headBoundsCache.Remove(id);
            s_maBindingCache.Remove(id);
            s_attachmentCache.Remove(id);
            s_visemeCache.Remove(id);
            s_footVertCache.Clear();
        }

        public static BodyBoneMap Resolve(GameObject avatarRoot)
        {
            if (avatarRoot == null) return new BodyBoneMap();

            int id = avatarRoot.GetInstanceID();
            Animator anim = FindAnimator(avatarRoot);
            int cacheToken = GetAvatarCacheToken(avatarRoot);

            if (s_cache.TryGetValue(id, out CacheEntry cached)
                && cached.AvatarRoot == avatarRoot
                && cached.Animator == anim
                && cached.TransformCount == cacheToken
                && IsMapAlive(cached.Map))
            {
                return cached.Map;
            }

            BodyBoneMap map = BuildBoneMap(avatarRoot, anim);
            s_cache[id] = new CacheEntry
            {
                AvatarRoot = avatarRoot,
                Animator = anim,
                TransformCount = cacheToken,
                Map = map,
            };
            return map;
        }

        private static bool IsMapAlive(BodyBoneMap map)
        {
            if (map == null || map.AvatarRoot == null) return false;
            if (map.IsHumanoid && map.Hips == null) return false;
            return true;
        }

        private static Animator FindAnimator(GameObject avatarRoot)
        {
            Animator anim = avatarRoot.GetComponent<Animator>();
            if (anim != null && anim.isHuman) return anim;
            foreach (Animator a in avatarRoot.GetComponentsInChildren<Animator>(true))
            {
                if (a != null && a.isHuman) return a;
            }
            return anim;
        }

        private static BodyBoneMap BuildBoneMap(GameObject avatarRoot, Animator anim)
        {
            var map = new BodyBoneMap
            {
                AvatarRoot = avatarRoot,
                Animator = anim,
                IsHumanoid = anim != null && anim.isHuman,
            };

            if (map.IsHumanoid)
            {
                map.Hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                map.Spine = anim.GetBoneTransform(HumanBodyBones.Spine);
                map.Chest = anim.GetBoneTransform(HumanBodyBones.Chest);
                map.UpperChest = anim.GetBoneTransform(HumanBodyBones.UpperChest);
                map.Neck = anim.GetBoneTransform(HumanBodyBones.Neck);
                map.Head = anim.GetBoneTransform(HumanBodyBones.Head);

                map.LeftShoulder = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                map.LeftUpperArm = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                map.LeftLowerArm = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                map.LeftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);

                map.RightShoulder = anim.GetBoneTransform(HumanBodyBones.RightShoulder);
                map.RightUpperArm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                map.RightLowerArm = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                map.RightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

                map.LeftUpperLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                map.LeftLowerLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                map.LeftFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                map.LeftToes = anim.GetBoneTransform(HumanBodyBones.LeftToes);

                map.RightUpperLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                map.RightLowerLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                map.RightFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                map.RightToes = anim.GetBoneTransform(HumanBodyBones.RightToes);

                foreach (HumanBodyBones hb in LeftFingerBones)
                {
                    Transform t = anim.GetBoneTransform(hb);
                    if (t != null) map.LeftFingers.Add(t);
                }
                foreach (HumanBodyBones hb in RightFingerBones)
                {
                    Transform t = anim.GetBoneTransform(hb);
                    if (t != null) map.RightFingers.Add(t);
                }
            }
            else
            {
                ResolveFallbackHumanoidByName(avatarRoot.transform, map);
            }

            var humanoidSet = CollectHumanoidSet(map);
            float leftSign = ComputeLeftSignX(avatarRoot.transform, map);

            DetectBreastChains(avatarRoot.transform, map, humanoidSet, leftSign);
            DetectHipAuxBones(avatarRoot.transform, map, humanoidSet, leftSign);

            return map;
        }

        private static void ResolveFallbackHumanoidByName(Transform root, BodyBoneMap map)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == root) continue;
                string n = t.name.ToLowerInvariant();
                if (map.Hips == null && (n == "hips" || n == "hip" || n == "pelvis")) map.Hips = t;
                else if (map.Spine == null && n == "spine") map.Spine = t;
                else if (map.Chest == null && n == "chest") map.Chest = t;
                else if (map.UpperChest == null && (n == "upperchest" || n == "upper_chest" || n == "upper chest")) map.UpperChest = t;
                else if (map.Neck == null && n == "neck") map.Neck = t;
                else if (map.Head == null && n == "head") map.Head = t;
            }
        }

        private static HashSet<Transform> CollectHumanoidSet(BodyBoneMap map)
        {
            var set = new HashSet<Transform>();
            Transform[] core =
            {
                map.Hips, map.Spine, map.Chest, map.UpperChest, map.Neck, map.Head,
                map.LeftShoulder, map.LeftUpperArm, map.LeftLowerArm, map.LeftHand,
                map.RightShoulder, map.RightUpperArm, map.RightLowerArm, map.RightHand,
                map.LeftUpperLeg, map.LeftLowerLeg, map.LeftFoot, map.LeftToes,
                map.RightUpperLeg, map.RightLowerLeg, map.RightFoot, map.RightToes,
            };
            foreach (Transform t in core) if (t != null) set.Add(t);
            foreach (Transform t in map.LeftFingers) if (t != null) set.Add(t);
            foreach (Transform t in map.RightFingers) if (t != null) set.Add(t);
            return set;
        }

        /// <summary>
        /// Returns the sign (+1 or -1) of avatar-local X that corresponds to the character's anatomical LEFT side.
        /// Derived dynamically from Left/Right limb bones so arbitrary root rotations stay accurate.
        /// </summary>
        private static float ComputeLeftSignX(Transform avatarRoot, BodyBoneMap map)
        {
            Transform l = map.LeftUpperArm ?? map.LeftShoulder ?? map.LeftUpperLeg ?? map.LeftFoot;
            Transform r = map.RightUpperArm ?? map.RightShoulder ?? map.RightUpperLeg ?? map.RightFoot;
            if (l != null && r != null && avatarRoot != null)
            {
                float lx = avatarRoot.InverseTransformPoint(l.position).x;
                float rx = avatarRoot.InverseTransformPoint(r.position).x;
                if (Mathf.Abs(lx - rx) > 1e-4f)
                    return lx > rx ? 1f : -1f;
            }
            return -1f;
        }

        private static Vector3 ComputeLeftOutwardDir(Transform avatarRoot, BodyBoneMap map)
        {
            return avatarRoot.right * ComputeLeftSignX(avatarRoot, map);
        }

        private static void DetectBreastChains(Transform avatarRoot, BodyBoneMap map, HashSet<Transform> humanoidSet, float leftSign)
        {
            Transform searchRoot = map.UpperChest ?? map.Chest ?? map.Spine;
            if (searchRoot == null) return;

            var excludedSubtrees = new HashSet<Transform>();
            if (map.Neck != null) excludedSubtrees.Add(map.Neck);
            if (map.Head != null) excludedSubtrees.Add(map.Head);
            if (map.LeftShoulder != null) excludedSubtrees.Add(map.LeftShoulder);
            if (map.RightShoulder != null) excludedSubtrees.Add(map.RightShoulder);
            if (map.LeftUpperArm != null) excludedSubtrees.Add(map.LeftUpperArm);
            if (map.RightUpperArm != null) excludedSubtrees.Add(map.RightUpperArm);

            var roots = new List<Transform>();
            CollectMatchingRoots(searchRoot, excludedSubtrees, humanoidSet, IsBreastBoneName, roots);

            // A centre bone ("Breast_Root") adds the bones below it to the end of the list.
            for (int i = 0; i < roots.Count; i++)
            {
                Transform rootBone = roots[i];
                int side = ClassifySide(avatarRoot, rootBone, map.UpperChest ?? map.Chest ?? map.Hips, leftSign);
                if (side == 0)
                {
                    CollectMatchingRoots(rootBone, excludedSubtrees, humanoidSet, IsBreastBoneName, roots);
                    continue;
                }
                var targetList = side > 0 ? map.LeftBreastChain : map.RightBreastChain;
                CollectBoneChain(rootBone, humanoidSet, targetList);
            }
        }

        private static void DetectHipAuxBones(Transform avatarRoot, BodyBoneMap map, HashSet<Transform> humanoidSet, float leftSign)
        {
            if (map.Hips == null) return;

            var excludedSubtrees = new HashSet<Transform>();
            if (map.Spine != null) excludedSubtrees.Add(map.Spine);
            if (map.LeftUpperLeg != null) excludedSubtrees.Add(map.LeftUpperLeg);
            if (map.RightUpperLeg != null) excludedSubtrees.Add(map.RightUpperLeg);

            var roots = new List<Transform>();
            CollectMatchingRoots(map.Hips, excludedSubtrees, humanoidSet, IsHipAuxBoneName, roots);

            // A centre bone ("Butt") adds the bones below it to the end of the list.
            for (int i = 0; i < roots.Count; i++)
            {
                Transform rootBone = roots[i];
                int side = ClassifySide(avatarRoot, rootBone, map.Hips, leftSign);
                if (side == 0)
                {
                    CollectMatchingRoots(rootBone, excludedSubtrees, humanoidSet, IsHipAuxBoneName, roots);
                    continue;
                }
                var targetList = side > 0 ? map.LeftHipAuxBones : map.RightHipAuxBones;
                CollectBoneChain(rootBone, humanoidSet, targetList);
            }
        }

        private static void CollectMatchingRoots(
            Transform current,
            HashSet<Transform> excludedSubtrees,
            HashSet<Transform> humanoidSet,
            Func<string, bool> namePredicate,
            List<Transform> results)
        {
            if (current == null || excludedSubtrees.Contains(current)) return;

            foreach (Transform child in ChildBones(current))
            {
                if (child == null || excludedSubtrees.Contains(child)) continue;
                if (HasExcludedToken(child.name)) continue;

                if (!humanoidSet.Contains(child) && namePredicate(child.name))
                {
                    results.Add(child);
                    continue;
                }

                CollectMatchingRoots(child, excludedSubtrees, humanoidSet, namePredicate, results);
            }
        }

        private static void CollectBoneChain(Transform rootBone, HashSet<Transform> humanoidSet, List<Transform> list)
        {
            if (rootBone == null || list.Contains(rootBone)) return;
            list.Add(rootBone);
            foreach (Transform child in ChildBones(rootBone))
            {
                if (child == null || humanoidSet.Contains(child) || HasExcludedToken(child.name)) continue;
                CollectBoneChain(child, humanoidSet, list);
            }
        }

        private static bool HasExcludedToken(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            string low = name.ToLowerInvariant();
            low = BlankWord(low, name, "forearm", null, false);
            low = BlankWord(low, name, "swing");
            low = BlankWord(low, name, "rear");
            for (int i = 0; i < ExcludeAuxTokens.Length; i++)
            {
                if (low.Contains(ExcludeAuxTokens[i])) return true;
            }
            return false;
        }

        /// <summary>
        /// Blanks a harmless word that only contains a token ("Forearm" contains "ear") in low, the lower-case copy of name.
        /// The word counts where it starts one ("Rear", not "InnerEar"), or anywhere except after notAfter when that is given.
        /// wholeCase: a capital inside it means two words ("BrowNormal" is not "Brown").
        /// </summary>
        internal static string BlankWord(string low, string name, string word, string notAfter = "", bool wholeCase = true)
        {
            if (low.Length != name.Length) return low;
            for (int i = low.IndexOf(word, StringComparison.Ordinal); i >= 0; i = low.IndexOf(word, i + 1, StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(notAfter))
                {
                    if (notAfter != null && i > 0 && char.IsLetter(name[i - 1]) && !(char.IsLower(name[i - 1]) && char.IsUpper(name[i]))) continue;
                }
                else if (i >= notAfter.Length && string.CompareOrdinal(low, i - notAfter.Length, notAfter, 0, notAfter.Length) == 0) continue;

                bool twoWords = false;
                for (int k = i + 1; wholeCase && k < i + word.Length; k++)
                    twoWords |= char.IsLower(name[k - 1]) && char.IsUpper(name[k]);
                if (twoWords) continue;
                low = low.Substring(0, i) + new string(' ', word.Length) + low.Substring(i + word.Length);
            }
            return low;
        }

        private static bool IsBreastBoneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string low = name.ToLowerInvariant();
            for (int i = 0; i < BreastIncludeTokens.Length; i++)
            {
                if (low.Contains(BreastIncludeTokens[i])) return true;
            }
            for (int i = 0; i < BreastJapaneseTokens.Length; i++)
            {
                if (name.Contains(BreastJapaneseTokens[i])) return true;
            }
            if (low.Contains("chest") && DetectNameSide(name) != 0)
                return true;
            return false;
        }

        private static bool IsHipAuxBoneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string low = name.ToLowerInvariant();
            for (int i = 0; i < HipAuxIncludeTokens.Length; i++)
            {
                if (low.Contains(HipAuxIncludeTokens[i])) return true;
            }
            for (int i = 0; i < HipAuxJapaneseTokens.Length; i++)
            {
                if (name.Contains(HipAuxJapaneseTokens[i])) return true;
            }
            return false;
        }

        /// <summary>Returns +1 for Left, -1 for Right, 0 for center/ambiguous.</summary>
        private static int ClassifySide(Transform avatarRoot, Transform bone, Transform centerRef, float leftSign)
        {
            int byName = DetectNameSide(bone.name);
            if (byName != 0) return byName;

            if (avatarRoot != null)
            {
                float bx = avatarRoot.InverseTransformPoint(bone.position).x;
                float cx = centerRef != null ? avatarRoot.InverseTransformPoint(centerRef.position).x : 0f;
                float dx = bx - cx;
                if (Mathf.Abs(dx) > 0.004f)
                    return (dx * leftSign) > 0f ? 1 : -1;
            }
            return 0;
        }

        private static int DetectNameSide(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            if (name.Contains("\u5de6")) return 1;
            if (name.Contains("\u53f3")) return -1;

            string low = name.ToLowerInvariant();
            if (HasSideToken(low, "left") || HasDelimitedSide(low, 'l')) return 1;
            if (HasSideToken(low, "right") || HasDelimitedSide(low, 'r')) return -1;
            return 0;
        }

        private static bool HasSideToken(string low, string token)
        {
            int idx = low.IndexOf(token, StringComparison.Ordinal);
            while (idx >= 0)
            {
                bool leftOk = idx == 0 || !char.IsLetter(low[idx - 1]);
                int end = idx + token.Length;
                bool rightOk = end == low.Length || !char.IsLetter(low[end]);
                if (leftOk && rightOk) return true;
                idx = low.IndexOf(token, idx + 1, StringComparison.Ordinal);
            }
            return false;
        }

        private static bool HasDelimitedSide(string low, char ch)
        {
            for (int i = 0; i < low.Length; i++)
            {
                if (low[i] != ch) continue;
                bool prevSep = i == 0 || low[i - 1] == '_' || low[i - 1] == '.' || low[i - 1] == '-' || low[i - 1] == ' ';
                bool nextSep = i == low.Length - 1 || low[i + 1] == '_' || low[i + 1] == '.' || low[i + 1] == '-' || low[i + 1] == ' ' || char.IsDigit(low[i + 1]);
                if (prevSep && nextSep && (i > 0 || (i + 1 < low.Length && (low[i + 1] == '_' || low[i + 1] == '.' || low[i + 1] == '-'))))
                    return true;
            }
            return false;
        }

        public static List<BodyBoneTransformTarget> ComputeBoneTargets(GameObject avatarRoot, BodyBoneMap map, MacaronBodyStudio studio)
        {
            return ComputeBoneTargets(avatarRoot, map, studio, null);
        }

        internal static List<BodyBoneTransformTarget> ComputeBoneTargets(
            GameObject avatarRoot,
            BodyBoneMap map,
            MacaronBodyStudio studio,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            if (studio == null)
                return ComputeBoneTargets(avatarRoot, map, BodyMainParams.Default(), BodyFineParams.Default(), BodyProtectionSettings.Default(), preMaBoneMap);

            BodyMainParams main = studio.main;
            BodyFineParams fine = studio.fine;
            BodyProtectionSettings prot = studio.protection ?? BodyProtectionSettings.Default();
            main.Clamp();
            fine.Clamp();
            bool allowOblique = IsStaticObliqueAllowed(avatarRoot, prot, studio);
            return ComputeBoneTargetsCore(avatarRoot, map, in main, in fine, allowOblique, preMaBoneMap);
        }

        public static List<BodyBoneTransformTarget> ComputeBoneTargets(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            in BodyProtectionSettings protection)
        {
            return ComputeBoneTargets(avatarRoot, map, in main, in fine, in protection, null);
        }

        internal static List<BodyBoneTransformTarget> ComputeBoneTargets(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            in BodyProtectionSettings protection,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            bool allowOblique = IsStaticObliqueAllowed(avatarRoot, protection, null);
            return ComputeBoneTargetsCore(avatarRoot, map, in main, in fine, allowOblique, preMaBoneMap);
        }

        internal static List<BodyBoneTransformTarget> ComputeBoneTargets(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            bool allowOblique)
        {
            return ComputeBoneTargetsCore(avatarRoot, map, in main, in fine, allowOblique, null);
        }

        private static List<BodyBoneTransformTarget> ComputeBoneTargetsCore(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            bool allowOblique,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            var targets = new List<BodyBoneTransformTarget>(64);
            if (avatarRoot == null) return targets;
            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);

            BodyMainParams m = main;
            BodyFineParams f = fine;
            m.Clamp();
            f.Clamp();

            var mapByBone = new Dictionary<Transform, BodyBoneTransformTarget>();
            Transform rootTf = avatarRoot.transform;
            HashSet<Transform> skinnedBoneSet = CollectSkinnedBoneAncestors(rootTf, out HashSet<Transform> directSkinnedBones);
            HashSet<Transform> humanoidSet = CollectHumanoidSet(map);
            HashSet<Transform> physBoneSet = CollectPhysBoneSubtrees(rootTf);
            Vector3 leftOutward = ComputeLeftOutwardDir(rootTf, map);
            Vector3 rightOutward = -leftOutward;

            // 1. Overall height (Armature if present and renderer-free, else Hips)
            if (!Mathf.Approximately(m.overallHeight, 1f))
            {
                Transform armature = (map.Hips != null && map.Hips.parent != null && map.Hips.parent != rootTf
                    && map.Hips.parent.GetComponent<Renderer>() == null)
                    ? map.Hips.parent
                    : null;

                if (armature != null)
                {
                    MergeTarget(mapByBone, armature, Vector3.one * m.overallHeight, Vector3.zero, false, false, -1);
                }
                else if (map.Hips != null)
                {
                    Vector3 posDelta = map.Hips.localPosition * (m.overallHeight - 1f);
                    MergeTarget(mapByBone, map.Hips, Vector3.one * m.overallHeight, posDelta, false, false, -1);
                }
            }

            // 2. Hips (isolated scale)
            if (map.Hips != null)
            {
                MatchAvatarAxes(rootTf, map.Hips, out int rx, out _, out int fz);
                Vector3 s = Vector3.one;
                s[rx] = m.hipWidth;
                s[fz] = m.hipDepth;
                MergeTarget(mapByBone, map.Hips, s, Vector3.zero, true, false, -1);
            }

            // 3. Spine / Chest / UpperChest (isolated scale + torso length propagation + posture)
            ApplyTorsoChain(rootTf, map, m, f, allowOblique, mapByBone, skinnedBoneSet, preMaBoneMap);

            // 4. Neck (isolated scale + offset + length propagation to Head)
            if (map.Neck != null)
            {
                int neckLenAxis = ResolveLengthAxis(rootTf, map.Neck, map.Head, 1);
                float nW = m.neckWidth > 0f ? m.neckWidth : 1f;
                float nD = m.neckDepth > 0f ? m.neckDepth : 1f;
                float neckWidthScale = m.neckThickness * nW;
                float neckDepthScale = m.neckThickness * nD;
                Vector3 neckWorldOffset = rootTf.up * f.neckOffsetY + rootTf.forward * f.neckOffsetZ;
                Vector3 neckLocalDelta = WorldDeltaToParentLocal(map.Neck, neckWorldOffset);

                if (allowOblique && TryResolveObliqueDirection(map.Neck, map.Head, out Vector3 neckUHat))
                {
                    BuildObliqueWidthDepthFrame(rootTf, map.Neck, neckUHat, m.neckLength, neckWidthScale, neckDepthScale, out Quaternion neckObRot, out Vector3 neckObScale);
                    bool useOb = (neckObScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, map.Neck, neckObScale, neckLocalDelta, true, false, -1, useOb, neckObRot);
                    PropagateLengthToChild(mapByBone, map.Neck, map.Head, neckLenAxis, m.neckLength, skinnedBoneSet, preMaBoneMap, neckUHat);
                }
                else
                {
                    GetCrossAxesForLengthAxis(rootTf, map.Neck, neckLenAxis, out int neckWidthAxis, out int neckDepthAxis);
                    Vector3 ns = Vector3.one;
                    ns[neckLenAxis] = m.neckLength;
                    ns[neckWidthAxis] = neckWidthScale;
                    ns[neckDepthAxis] = neckDepthScale;
                    MergeTarget(mapByBone, map.Neck, ns, neckLocalDelta, true, false, -1);
                    PropagateLengthToChild(mapByBone, map.Neck, map.Head, neckLenAxis, m.neckLength, skinnedBoneSet, preMaBoneMap);
                }
            }

            // 5. Head (propagating scale, non-uniform XYZ override)
            if (map.Head != null)
            {
                Vector3 avatarHeadScale = f.headScaleXYZ * m.headSize;
                Vector3 headLocalScale = MapAvatarVectorToBoneLocalScale(rootTf, map.Head, avatarHeadScale);
                MergeTarget(mapByBone, map.Head, headLocalScale, Vector3.zero, false, false, -1);
            }

            // 6. Shoulders / Collarbone & Breasts & Hip Aux (Left & Right)
            ApplySideShoulderAndChest(rootTf, map, m, f, true, leftOutward, allowOblique, mapByBone, skinnedBoneSet, preMaBoneMap);
            ApplySideShoulderAndChest(rootTf, map, m, f, false, rightOutward, allowOblique, mapByBone, skinnedBoneSet, preMaBoneMap);

            // 7. Arms, Hands & Fingers
            ApplySideArmAndHand(rootTf, map, m, f, true, allowOblique, mapByBone, skinnedBoneSet, directSkinnedBones, humanoidSet, physBoneSet, preMaBoneMap);
            ApplySideArmAndHand(rootTf, map, m, f, false, allowOblique, mapByBone, skinnedBoneSet, directSkinnedBones, humanoidSet, physBoneSet, preMaBoneMap);

            // 8. Legs & Feet
            ApplySideLegAndFoot(rootTf, map, m, f, true, leftOutward, allowOblique, mapByBone, skinnedBoneSet, directSkinnedBones, humanoidSet, physBoneSet, preMaBoneMap);
            ApplySideLegAndFoot(rootTf, map, m, f, false, rightOutward, allowOblique, mapByBone, skinnedBoneSet, directSkinnedBones, humanoidSet, physBoneSet, preMaBoneMap);

            // Emit in strict hierarchy top-down order
            EmitTopDown(rootTf, mapByBone, targets);
            return targets;
        }

        private static HashSet<Transform> CollectSkinnedBoneAncestors(Transform avatarRoot, out HashSet<Transform> directSkinned)
        {
            var set = new HashSet<Transform>();
            directSkinned = new HashSet<Transform>();
            if (avatarRoot == null) return set;
            foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null) continue;
                Transform[] bones = smr.bones;
                if (bones == null) continue;
                for (int i = 0; i < bones.Length; i++)
                {
                    Transform cur = bones[i];
                    if (cur != null && directSkinned.Add(cur) && IsVirtualScaleTransformName(cur.name))
                    {
                        // After Modular Avatar the mesh of a bone with a Scale Adjuster is on a child of that bone.
                        Transform scaled = ParentBone(cur);
                        while (scaled != null && IsVirtualScaleTransformName(scaled.name)) scaled = ParentBone(scaled);
                        if (scaled != null) directSkinned.Add(scaled);
                    }
                    while (cur != null && cur != avatarRoot)
                    {
                        if (!set.Add(cur)) break;
                        cur = cur.parent;
                    }
                }
            }
            return set;
        }

        private static bool physBoneResolved;
        private static Type physBoneType;
        private static System.Reflection.FieldInfo physBoneRoot, physBoneIgnore;

        private static HashSet<Transform> s_passThrough;

        /// <summary>
        /// Set only while the build deforms the skeleton: objects between a bone of the avatar and outfit bones that are there because
        /// Modular Avatar switches the outfit on and off. What hangs on them counts as hanging on the bone above, as without the switch.
        /// </summary>
        internal static void SetPassThrough(HashSet<Transform> objects)
        {
            s_passThrough = objects != null && objects.Count > 0 ? objects : null;
        }

        internal static bool IsPassThrough(Transform t) => s_passThrough != null && t != null && s_passThrough.Contains(t);

        internal static IEnumerable<Transform> ChildBones(Transform parent)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (!IsPassThrough(c)) yield return c;
                else foreach (Transform below in ChildBones(c)) yield return below;
            }
        }

        internal static Transform ParentBone(Transform t)
        {
            Transform p = t.parent;
            while (IsPassThrough(p)) p = p.parent;
            return p;
        }

        private static Vector3 PlaceIn(Transform bone, Transform child)
        {
            return child.parent == bone ? child.localPosition : bone.InverseTransformPoint(child.position);
        }

        /// <summary>An offset in the space of bone as an offset for child.localPosition.</summary>
        private static Vector3 ToOwnParent(Transform bone, Transform child, Vector3 offset)
        {
            return child.parent == bone ? offset : child.parent.InverseTransformVector(bone.TransformVector(offset));
        }

        private static HashSet<Transform> CollectPhysBoneSubtrees(Transform avatarRoot)
        {
            var set = new HashSet<Transform>();
            if (avatarRoot == null) return set;
            const System.Reflection.BindingFlags bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            if (!physBoneResolved)
            {
                physBoneType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
                physBoneRoot = physBoneType?.GetField("rootTransform", bf);
                physBoneIgnore = physBoneType?.GetField("ignoreTransforms", bf);
                physBoneResolved = true;
            }
            var components = physBoneType != null
                ? avatarRoot.GetComponentsInChildren(physBoneType, true)
                : avatarRoot.GetComponentsInChildren<MonoBehaviour>(true);
            foreach (Component comp in components)
            {
                if (comp == null) continue;
                var type = comp.GetType();
                if (type != physBoneType && type.Name != "VRCPhysBone") continue;
                Transform root = comp.transform;
                var rtField = type == physBoneType ? physBoneRoot : type.GetField("rootTransform", bf);
                if (rtField != null && rtField.GetValue(comp) is Transform rt && rt != null)
                    root = rt;

                HashSet<Transform> ignored = null;
                var igField = type == physBoneType ? physBoneIgnore : type.GetField("ignoreTransforms", bf);
                if (igField != null && igField.GetValue(comp) is List<Transform> igList && igList.Count > 0)
                    ignored = new HashSet<Transform>(igList);

                AddSubtreeExcluding(root, ignored, set);
            }
            return set;
        }

        private static void AddSubtreeExcluding(Transform cur, HashSet<Transform> ignored, HashSet<Transform> output)
        {
            if (cur == null || (ignored != null && ignored.Contains(cur))) return;
            output.Add(cur);
            for (int i = 0; i < cur.childCount; i++)
                AddSubtreeExcluding(cur.GetChild(i), ignored, output);
        }

        private static bool IsLimbAuxBoneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (IsVirtualScaleTransformName(name) || name == "lilMCR" || name.StartsWith("$", StringComparison.Ordinal))
                return false;
            if (HasExcludedToken(name)) return false;

            string low = name.ToLowerInvariant();
            for (int i = 0; i < LimbAuxRejectTokens.Length; i++)
            {
                if (low.Contains(LimbAuxRejectTokens[i])) return false;
            }
            for (int i = 0; i < LimbAuxIncludeTokens.Length; i++)
            {
                if (low.Contains(LimbAuxIncludeTokens[i]) || name.Contains(LimbAuxIncludeTokens[i]))
                    return true;
            }
            for (int i = 0; i < LimbAuxWordTokens.Length; i++)
            {
                if (HasSideToken(low, LimbAuxWordTokens[i]))
                    return true;
            }
            return false;
        }

        internal static Vector3 MapScaleToChildDirectional(Quaternion childRotInParent, Vector3 parentScale)
        {
            Vector3 dx = childRotInParent * Vector3.right;
            Vector3 dy = childRotInParent * Vector3.up;
            Vector3 dz = childRotInParent * Vector3.forward;
            return new Vector3(
                Vector3.Scale(parentScale, dx).magnitude,
                Vector3.Scale(parentScale, dy).magnitude,
                Vector3.Scale(parentScale, dz).magnitude);
        }

        private static bool IsMergedDuplicateChild(
            Transform candidate,
            Transform parentBone,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            if (candidate == null) return false;
            if (preMaBoneMap != null && preMaBoneMap.ContainsKey(candidate)) return true;

            string name = candidate.name;
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith("$", StringComparison.Ordinal)) return true;

            if (parentBone != null && !string.IsNullOrEmpty(parentBone.name))
            {
                string pName = parentBone.name;
                if (name.Length > pName.Length + 1
                    && name.StartsWith(pName, StringComparison.OrdinalIgnoreCase)
                    && name[pName.Length] == '$')
                {
                    return true;
                }
                if (string.Equals(name, pName, StringComparison.OrdinalIgnoreCase)
                    && PlaceIn(parentBone, candidate).sqrMagnitude <= 1e-6f)
                {
                    return true;
                }
            }
            return false;
        }

        private static void ApplyLimbAuxiliaryBones(
            Transform parentLimb,
            Transform nextLimb,
            Vector3 parentLocalScale,
            int parentLenAxis,
            float parentLenScale,
            HashSet<Transform> directSkinnedBones,
            HashSet<Transform> humanoidSet,
            HashSet<Transform> physBoneSet,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap,
            Quaternion? obliqueRot = null,
            Vector3? obliqueDir = null)
        {
            if (parentLimb == null || directSkinnedBones == null || (parentLocalScale - Vector3.one).sqrMagnitude <= 1e-8f)
                return;
            NoteLimb(mapByBone, parentLimb, parentLimb);

            foreach (Transform c in ChildBones(parentLimb))
            {
                if (c == null || humanoidSet.Contains(c) || physBoneSet.Contains(c)) continue;
                if (IsMergedDuplicateChild(c, parentLimb, preMaBoneMap)) continue;
                if (!IsLimbAuxBoneName(c.name)) continue;

                if (directSkinnedBones.Contains(c))
                {
                    Quaternion inLimb = c.parent == parentLimb ? c.localRotation : Quaternion.Inverse(parentLimb.rotation) * c.rotation;
                    if (obliqueRot.HasValue)
                    {
                        Quaternion cObRot = Quaternion.Inverse(inLimb) * obliqueRot.Value;
                        bool useCOb = Quaternion.Angle(cObRot, Quaternion.identity) > 1e-3f;
                        MergeTarget(mapByBone, c, parentLocalScale, Vector3.zero, true, false, -1, useCOb, cObRot);
                    }
                    else
                    {
                        Vector3 auxScale = MapScaleToChildDirectional(inLimb, parentLocalScale);
                        MergeTarget(mapByBone, c, auxScale, Vector3.zero, true, false, -1);
                    }
                    NoteLimb(mapByBone, c, parentLimb);
                }

                // Handle chained twist/helper children (e.g. twist1 -> twist2) without compounding scale.
                ApplyChainedLimbAuxChildren(
                    parentLimb, parentLocalScale, parentLenAxis, parentLenScale,
                    c, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap, obliqueRot, obliqueDir);
            }

            PropagateLengthThroughLimbHelpers(
                parentLimb, nextLimb, parentLenAxis, parentLenScale,
                directSkinnedBones, physBoneSet, mapByBone, preMaBoneMap, obliqueDir);
        }

        /// <summary>
        /// With helper bones between two limb bones (UpperArm / Twist / LowerArm), PropagateLengthToChild moves only the first
        /// one. Adds the length of every following section whose mesh is stretched, so the next limb bone stays at the end of it.
        /// </summary>
        private static void PropagateLengthThroughLimbHelpers(
            Transform parentLimb,
            Transform nextLimb,
            int lenAxis,
            float lenScale,
            HashSet<Transform> directSkinnedBones,
            HashSet<Transform> physBoneSet,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap,
            Vector3? obliqueDir)
        {
            if (nextLimb == null || nextLimb.parent == parentLimb || Mathf.Approximately(lenScale, 1f)
                || !nextLimb.IsChildOf(parentLimb)) return;

            var path = new List<Transform>(4);
            for (Transform t = nextLimb; t != null && t != parentLimb; t = t.parent) path.Add(t);

            bool IsScaledHelper(Transform t) => !physBoneSet.Contains(t)
                && !IsMergedDuplicateChild(t, t.parent, preMaBoneMap) && IsLimbAuxBoneName(t.name);

            bool helperChain = true;
            for (int i = path.Count - 1; i > 0; i--)
            {
                Transform from = path[i];
                Transform to = path[i - 1];
                helperChain = helperChain && IsScaledHelper(from);
                // The mesh of any other skinned bone keeps its length, so what follows keeps its distance as well.
                if (!helperChain && directSkinnedBones.Contains(from)) continue;
                // ApplyChainedLimbAuxChildren has moved it already.
                if (helperChain && i > 1 && IsScaledHelper(to)) continue;

                Vector3 dir = Vector3.zero;
                if (obliqueDir.HasValue) dir = obliqueDir.Value;
                else dir[lenAxis] = 1f;
                Vector3 section = parentLimb.InverseTransformPoint(to.position) - parentLimb.InverseTransformPoint(from.position);
                float offset = Vector3.Dot(section, dir) * (lenScale - 1f);
                if (Mathf.Abs(offset) <= 1e-7f) continue;
                MergeTarget(mapByBone, to, Vector3.one, from.InverseTransformVector(parentLimb.TransformVector(dir * offset)), false, false, -1);
            }
        }

        private static void ApplyChainedLimbAuxChildren(
            Transform rootLimb,
            Vector3 rootLimbScale,
            int rootLenAxis,
            float rootLenScale,
            Transform currentAux,
            HashSet<Transform> directSkinnedBones,
            HashSet<Transform> humanoidSet,
            HashSet<Transform> physBoneSet,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap,
            Quaternion? obliqueRot = null,
            Vector3? obliqueDir = null)
        {
            Quaternion limbIsoWorldRot = obliqueRot.HasValue
                ? (rootLimb.rotation * obliqueRot.Value)
                : rootLimb.rotation;
            Quaternion invLimbRot = Quaternion.Inverse(limbIsoWorldRot);
            foreach (Transform gc in ChildBones(currentAux))
            {
                if (gc == null || humanoidSet.Contains(gc) || physBoneSet.Contains(gc)) continue;
                if (IsMergedDuplicateChild(gc, currentAux, preMaBoneMap)) continue;
                if (!IsLimbAuxBoneName(gc.name)) continue;

                Vector3 gcPosDelta = Vector3.zero;
                if (!Mathf.Approximately(rootLenScale, 1f))
                {
                    Vector3 relInLimb = rootLimb.InverseTransformPoint(gc.position) - rootLimb.InverseTransformPoint(currentAux.position);
                    if (obliqueDir.HasValue)
                    {
                        Vector3 u = obliqueDir.Value;
                        float lenOffset = Vector3.Dot(relInLimb, u) * (rootLenScale - 1f);
                        if (Mathf.Abs(lenOffset) > 1e-7f)
                            gcPosDelta = gc.parent.InverseTransformVector(rootLimb.TransformVector(u * lenOffset));
                    }
                    else
                    {
                        float lenOffset = relInLimb[rootLenAxis] * (rootLenScale - 1f);
                        if (Mathf.Abs(lenOffset) > 1e-7f)
                        {
                            Vector3 limbDelta = Vector3.zero;
                            limbDelta[rootLenAxis] = lenOffset;
                            gcPosDelta = gc.parent.InverseTransformVector(rootLimb.TransformVector(limbDelta));
                        }
                    }
                }

                if (directSkinnedBones.Contains(gc))
                {
                    if (obliqueRot.HasValue)
                    {
                        Quaternion gcObRot = Quaternion.Inverse(gc.rotation) * limbIsoWorldRot;
                        bool useGcOb = Quaternion.Angle(gcObRot, Quaternion.identity) > 1e-3f;
                        MergeTarget(mapByBone, gc, rootLimbScale, gcPosDelta, true, false, -1, useGcOb, gcObRot);
                    }
                    else
                    {
                        Vector3 gcScale = MapScaleToChildDirectional(invLimbRot * gc.rotation, rootLimbScale);
                        MergeTarget(mapByBone, gc, gcScale, gcPosDelta, true, false, -1);
                    }
                    NoteLimb(mapByBone, gc, rootLimb);
                }
                else if (gcPosDelta.sqrMagnitude > 1e-12f)
                {
                    MergeTarget(mapByBone, gc, Vector3.one, gcPosDelta, false, false, -1);
                }

                ApplyChainedLimbAuxChildren(
                    rootLimb, rootLimbScale, rootLenAxis, rootLenScale,
                    gc, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap, obliqueRot, obliqueDir);
            }
        }

        private static void ApplyTorsoChain(
            Transform rootTf,
            BodyBoneMap map,
            in BodyMainParams m,
            in BodyFineParams f,
            bool allowOblique,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            HashSet<Transform> skinnedBoneSet,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            float spineLen = m.torsoLength * (f.spineLength > 0f ? f.spineLength : 1f);
            float chestLen = m.torsoLength * (f.chestLength > 0f ? f.chestLength : 1f);

            if (map.Spine != null)
            {
                Transform spineChild = map.Chest ?? map.UpperChest ?? map.Neck;
                int lenAxis = ResolveLengthAxis(rootTf, map.Spine, spineChild, 1);
                Vector3 postureDelta = WorldDeltaToParentLocal(map.Spine, rootTf.forward * f.torsoPostureZ);
                if (allowOblique && TryResolveObliqueDirection(map.Spine, spineChild, out Vector3 spUHat))
                {
                    BuildObliqueWidthDepthFrame(rootTf, map.Spine, spUHat, spineLen, m.torsoWaistWidth, m.torsoWaistDepth, out Quaternion spRot, out Vector3 spScale);
                    bool useOb = (spScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, map.Spine, spScale, postureDelta, true, false, -1, useOb, spRot);
                    PropagateLengthToTorsoChildren(mapByBone, map.Spine, map, lenAxis, spineLen, skinnedBoneSet, preMaBoneMap, spUHat);
                }
                else
                {
                    GetCrossAxesForLengthAxis(rootTf, map.Spine, lenAxis, out int widthAxis, out int depthAxis);
                    Vector3 ss = Vector3.one;
                    ss[lenAxis] = spineLen;
                    ss[widthAxis] = m.torsoWaistWidth;
                    ss[depthAxis] = m.torsoWaistDepth;
                    MergeTarget(mapByBone, map.Spine, ss, postureDelta, true, false, -1);
                    PropagateLengthToTorsoChildren(mapByBone, map.Spine, map, lenAxis, spineLen, skinnedBoneSet, preMaBoneMap);
                }
            }

            if (map.Chest != null)
            {
                float blend = map.UpperChest != null ? 0.55f : 0.35f;
                Transform chestChild = map.UpperChest ?? map.Neck ?? map.Head;
                int lenAxis = ResolveLengthAxis(rootTf, map.Chest, chestChild, 1);
                float cw = Mathf.Lerp(1f, m.torsoWaistWidth, blend);
                float cd = Mathf.Lerp(1f, m.torsoWaistDepth, blend);
                if (allowOblique && TryResolveObliqueDirection(map.Chest, chestChild, out Vector3 chUHat))
                {
                    BuildObliqueWidthDepthFrame(rootTf, map.Chest, chUHat, chestLen, cw, cd, out Quaternion chRot, out Vector3 chScale);
                    bool useOb = (chScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, map.Chest, chScale, Vector3.zero, true, false, -1, useOb, chRot);
                    PropagateLengthToTorsoChildren(mapByBone, map.Chest, map, lenAxis, chestLen, skinnedBoneSet, preMaBoneMap, chUHat);
                }
                else
                {
                    GetCrossAxesForLengthAxis(rootTf, map.Chest, lenAxis, out int widthAxis, out int depthAxis);
                    Vector3 cs = Vector3.one;
                    cs[lenAxis] = chestLen;
                    cs[widthAxis] = cw;
                    cs[depthAxis] = cd;
                    MergeTarget(mapByBone, map.Chest, cs, Vector3.zero, true, false, -1);
                    PropagateLengthToTorsoChildren(mapByBone, map.Chest, map, lenAxis, chestLen, skinnedBoneSet, preMaBoneMap);
                }
            }

            if (map.UpperChest != null)
            {
                Transform ucChild = map.Neck ?? map.Head;
                int lenAxis = ResolveLengthAxis(rootTf, map.UpperChest, ucChild, 1);
                float ucw = Mathf.Lerp(1f, m.torsoWaistWidth, 0.25f);
                float ucd = Mathf.Lerp(1f, m.torsoWaistDepth, 0.25f);
                if (allowOblique && TryResolveObliqueDirection(map.UpperChest, ucChild, out Vector3 ucUHat))
                {
                    BuildObliqueWidthDepthFrame(rootTf, map.UpperChest, ucUHat, chestLen, ucw, ucd, out Quaternion ucRot, out Vector3 ucScale);
                    bool useOb = (ucScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, map.UpperChest, ucScale, Vector3.zero, true, false, -1, useOb, ucRot);
                    PropagateLengthToTorsoChildren(mapByBone, map.UpperChest, map, lenAxis, chestLen, skinnedBoneSet, preMaBoneMap, ucUHat);
                }
                else
                {
                    GetCrossAxesForLengthAxis(rootTf, map.UpperChest, lenAxis, out int widthAxis, out int depthAxis);
                    Vector3 ucs = Vector3.one;
                    ucs[lenAxis] = chestLen;
                    ucs[widthAxis] = ucw;
                    ucs[depthAxis] = ucd;
                    MergeTarget(mapByBone, map.UpperChest, ucs, Vector3.zero, true, false, -1);
                    PropagateLengthToTorsoChildren(mapByBone, map.UpperChest, map, lenAxis, chestLen, skinnedBoneSet, preMaBoneMap);
                }
            }
        }

        private static void PropagateLengthToTorsoChildren(
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            Transform parentBone,
            BodyBoneMap map,
            int lenAxis,
            float lengthScale,
            HashSet<Transform> skinnedBoneSet = null,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap = null,
            Vector3? obliqueDir = null)
        {
            if (parentBone == null || Mathf.Approximately(lengthScale, 1f)) return;
            NoteLength(mapByBone, parentBone, lenAxis, lengthScale, obliqueDir);

            Transform[] followers =
            {
                map.Chest, map.UpperChest, map.Neck, map.Head,
                map.LeftShoulder, map.RightShoulder,
                map.LeftUpperArm, map.RightUpperArm,
                map.LeftBreastChain.Count > 0 ? map.LeftBreastChain[0] : null,
                map.RightBreastChain.Count > 0 ? map.RightBreastChain[0] : null,
            };

            var handledDirectChildren = new HashSet<Transform>();
            for (int i = 0; i < followers.Length; i++)
            {
                Transform f = followers[i];
                if (f == null || f == parentBone || !f.IsChildOf(parentBone)) continue;

                Transform direct = f, above = ParentBone(f);
                while (above != null && above != parentBone)
                {
                    direct = above;
                    above = ParentBone(direct);
                }

                if (above != parentBone || !handledDirectChildren.Add(direct)) continue;

                Vector3 delta = Vector3.zero;
                if (obliqueDir.HasValue)
                {
                    Vector3 u = obliqueDir.Value;
                    delta = u * (Vector3.Dot(PlaceIn(parentBone, direct), u) * (lengthScale - 1f));
                }
                else
                {
                    delta[lenAxis] = PlaceIn(parentBone, direct)[lenAxis] * (lengthScale - 1f);
                }
                MergeTarget(mapByBone, direct, Vector3.one, ToOwnParent(parentBone, direct, delta), false, false, -1);
            }

            // Also propagate torso length to any auxiliary skinned bone directly under parentBone
            // (e.g. twist/helper/rib/back strap bones), skipping virtual scale proxies and non-skinned rigid accessories.
            if (skinnedBoneSet != null)
            {
                foreach (Transform c in ChildBones(parentBone))
                {
                    if (c == null || handledDirectChildren.Contains(c)) continue;
                    if (IsVirtualScaleTransformName(c.name) || c.name == "lilMCR" || IsMergedDuplicateChild(c, parentBone, preMaBoneMap)) continue;
                    if (!skinnedBoneSet.Contains(c)) continue;
                    if (obliqueDir.HasValue)
                    {
                        Vector3 u = obliqueDir.Value;
                        float offset = Vector3.Dot(PlaceIn(parentBone, c), u) * (lengthScale - 1f);
                        if (Mathf.Abs(offset) <= 1e-7f) continue;
                        MergeTarget(mapByBone, c, Vector3.one, ToOwnParent(parentBone, c, u * offset), false, false, -1);
                    }
                    else
                    {
                        float offset = PlaceIn(parentBone, c)[lenAxis] * (lengthScale - 1f);
                        if (Mathf.Abs(offset) <= 1e-7f) continue;
                        Vector3 delta = Vector3.zero;
                        delta[lenAxis] = offset;
                        MergeTarget(mapByBone, c, Vector3.one, ToOwnParent(parentBone, c, delta), false, false, -1);
                    }
                }
            }
        }

        private static void ApplySideShoulderAndChest(
            Transform rootTf,
            BodyBoneMap map,
            in BodyMainParams m,
            in BodyFineParams f,
            bool isLeft,
            Vector3 outwardDir,
            bool allowOblique,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            HashSet<Transform> skinnedBoneSet,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            Transform shoulder = isLeft ? map.LeftShoulder : map.RightShoulder;
            Transform upperArm = isLeft ? map.LeftUpperArm : map.RightUpperArm;

            Vector3 shoulderWorldOffset = outwardDir * m.shoulderWidth.Get(isLeft)
                + rootTf.up * f.shoulderHeight.Get(isLeft)
                + rootTf.forward * f.shoulderPosture.Get(isLeft);

            float clavLen = f.collarboneLength.Get(isLeft);
            if (shoulder != null)
            {
                int clavLenAxis = ResolveLengthAxis(rootTf, shoulder, upperArm, 0);
                Vector3 localDelta = WorldDeltaToParentLocal(shoulder, shoulderWorldOffset);
                if (allowOblique && TryResolveObliqueDirection(shoulder, upperArm, out Vector3 clavUHat))
                {
                    BuildObliqueWidthDepthFrame(rootTf, shoulder, clavUHat, clavLen, 1f, 1f, out Quaternion clavRot, out Vector3 clavScale);
                    bool useOb = (clavScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, shoulder, clavScale, localDelta, true, false, -1, useOb, clavRot);
                    PropagateLengthToChild(mapByBone, shoulder, upperArm, clavLenAxis, clavLen, skinnedBoneSet, preMaBoneMap, clavUHat);
                }
                else
                {
                    Vector3 cs = BuildAxisScale(clavLenAxis, clavLen, 1f, 1f);
                    MergeTarget(mapByBone, shoulder, cs, localDelta, true, false, -1);
                    PropagateLengthToChild(mapByBone, shoulder, upperArm, clavLenAxis, clavLen, skinnedBoneSet, preMaBoneMap);
                }
            }
            else if (upperArm != null)
            {
                Vector3 localDelta = WorldDeltaToParentLocal(upperArm, shoulderWorldOffset);
                MergeTarget(mapByBone, upperArm, Vector3.one, localDelta, false, false, -1);
            }

            // Breast root bone (propagating scale so child mid/tip inherit once without compounding)
            List<Transform> breastChain = isLeft ? map.LeftBreastChain : map.RightBreastChain;
            if (breastChain.Count > 0 && breastChain[0] != null)
            {
                Transform bRoot = breastChain[0];
                float bSize = m.breastSize.Get(isLeft);
                float bWidth = m.breastWidthScale.Get(isLeft);
                float bHeight = m.breastHeightScale.Get(isLeft);
                float bProj = m.breastProjection.Get(isLeft);
                if (bWidth <= 0f) bWidth = 1f;
                if (bHeight <= 0f) bHeight = 1f;
                Vector3 avatarBreastScale = new Vector3(bSize * bWidth, bSize * bHeight, bSize * bProj);
                Vector3 localBreastScale = MapAvatarVectorToBoneLocalScale(rootTf, bRoot, avatarBreastScale);

                Vector3 bWorldOffset = rootTf.up * m.breastHeight.Get(isLeft)
                    + outwardDir * m.breastSpacing.Get(isLeft);
                Vector3 bLocalDelta = WorldDeltaToParentLocal(bRoot, bWorldOffset);
                MergeTarget(mapByBone, bRoot, localBreastScale, bLocalDelta, false, false, -1);
            }

            // Hip auxiliary meat bones (root-most only so chains don't compound)
            List<Transform> hipAux = isLeft ? map.LeftHipAuxBones : map.RightHipAuxBones;
            if (hipAux.Count > 0)
            {
                var hipSet = new HashSet<Transform>(hipAux);
                float hSize = f.hipMeatSize.Get(isLeft);
                float hWidth = f.hipMeatWidth.Get(isLeft);
                float hDepth = f.hipMeatDepth.Get(isLeft);
                float hHeight = f.hipMeatHeight.Get(isLeft);
                Vector3 avatarHipScale = new Vector3(hSize * hWidth, hSize, hSize * hDepth);
                Vector3 hWorldOffset = rootTf.up * hHeight;

                for (int i = 0; i < hipAux.Count; i++)
                {
                    Transform hb = hipAux[i];
                    Transform above = hb != null ? ParentBone(hb) : null;
                    if (hb == null || (above != null && hipSet.Contains(above))) continue;
                    Vector3 hLocalScale = MapAvatarVectorToBoneLocalScale(rootTf, hb, avatarHipScale);
                    Vector3 hLocalDelta = WorldDeltaToParentLocal(hb, hWorldOffset);
                    MergeTarget(mapByBone, hb, hLocalScale, hLocalDelta, false, false, -1);
                }
            }
        }

        private static void ApplySideArmAndHand(
            Transform rootTf,
            BodyBoneMap map,
            in BodyMainParams m,
            in BodyFineParams f,
            bool isLeft,
            bool allowOblique,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            HashSet<Transform> skinnedBoneSet,
            HashSet<Transform> directSkinnedBones,
            HashSet<Transform> humanoidSet,
            HashSet<Transform> physBoneSet,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            Transform upperArm = isLeft ? map.LeftUpperArm : map.RightUpperArm;
            Transform lowerArm = isLeft ? map.LeftLowerArm : map.RightLowerArm;
            Transform hand = isLeft ? map.LeftHand : map.RightHand;

            float armLen = m.armLength.Get(isLeft);
            float armThick = m.armThickness.Get(isLeft);
            float armThickY = m.armThicknessY.Get(isLeft);
            float armThickZ = m.armThicknessZ.Get(isLeft);
            if (armThickY <= 0f) armThickY = 1f;
            if (armThickZ <= 0f) armThickZ = 1f;

            if (upperArm != null)
            {
                float uLen = armLen * f.upperArmLength.Get(isLeft);
                float uThick = armThick * f.upperArmThickness.Get(isLeft);
                float uSegY = f.upperArmThicknessY.Get(isLeft);
                float uSegZ = f.upperArmThicknessZ.Get(isLeft);
                if (uSegY <= 0f) uSegY = 1f;
                if (uSegZ <= 0f) uSegZ = 1f;
                float uUpScale = uThick * armThickY * uSegY;
                float uDepthScale = uThick * armThickZ * uSegZ;
                int lenAxis = ResolveLengthAxis(rootTf, upperArm, lowerArm, 0);
                if (allowOblique && TryResolveObliqueDirection(upperArm, lowerArm, out Vector3 uaUHat))
                {
                    BuildObliqueUpDepthFrame(rootTf, upperArm, uaUHat, uLen, uUpScale, uDepthScale, out Quaternion uaRot, out Vector3 uaScale);
                    bool useOb = (uaScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, upperArm, uaScale, Vector3.zero, true, false, -1, useOb, uaRot);
                    PropagateLengthToChild(mapByBone, upperArm, lowerArm, lenAxis, uLen, skinnedBoneSet, preMaBoneMap, uaUHat);
                    ApplyLimbAuxiliaryBones(upperArm, lowerArm, uaScale, lenAxis, uLen, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap, useOb ? (Quaternion?)uaRot : null, uaUHat);
                }
                else
                {
                    GetUpDepthCrossAxesForLengthAxis(rootTf, upperArm, lenAxis, out int upAxis, out int depthAxis);
                    Vector3 us = Vector3.one;
                    us[lenAxis] = uLen;
                    us[upAxis] = uUpScale;
                    us[depthAxis] = uDepthScale;
                    MergeTarget(mapByBone, upperArm, us, Vector3.zero, true, false, -1);
                    PropagateLengthToChild(mapByBone, upperArm, lowerArm, lenAxis, uLen, skinnedBoneSet, preMaBoneMap);
                    ApplyLimbAuxiliaryBones(upperArm, lowerArm, us, lenAxis, uLen, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap);
                }
            }

            if (lowerArm != null)
            {
                float lLen = armLen * f.lowerArmLength.Get(isLeft);
                float lThick = armThick * f.lowerArmThickness.Get(isLeft);
                float lSegY = f.lowerArmThicknessY.Get(isLeft);
                float lSegZ = f.lowerArmThicknessZ.Get(isLeft);
                if (lSegY <= 0f) lSegY = 1f;
                if (lSegZ <= 0f) lSegZ = 1f;
                float lUpScale = lThick * armThickY * lSegY;
                float lDepthScale = lThick * armThickZ * lSegZ;
                int lenAxis = ResolveLengthAxis(rootTf, lowerArm, hand, 0);
                if (allowOblique && TryResolveObliqueDirection(lowerArm, hand, out Vector3 laUHat))
                {
                    BuildObliqueUpDepthFrame(rootTf, lowerArm, laUHat, lLen, lUpScale, lDepthScale, out Quaternion laRot, out Vector3 laScale);
                    bool useOb = (laScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, lowerArm, laScale, Vector3.zero, true, false, -1, useOb, laRot);
                    PropagateLengthToChild(mapByBone, lowerArm, hand, lenAxis, lLen, skinnedBoneSet, preMaBoneMap, laUHat);
                    ApplyLimbAuxiliaryBones(lowerArm, hand, laScale, lenAxis, lLen, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap, useOb ? (Quaternion?)laRot : null, laUHat);
                }
                else
                {
                    GetUpDepthCrossAxesForLengthAxis(rootTf, lowerArm, lenAxis, out int upAxis, out int depthAxis);
                    Vector3 ls = Vector3.one;
                    ls[lenAxis] = lLen;
                    ls[upAxis] = lUpScale;
                    ls[depthAxis] = lDepthScale;
                    MergeTarget(mapByBone, lowerArm, ls, Vector3.zero, true, false, -1);
                    PropagateLengthToChild(mapByBone, lowerArm, hand, lenAxis, lLen, skinnedBoneSet, preMaBoneMap);
                    ApplyLimbAuxiliaryBones(lowerArm, hand, ls, lenAxis, lLen, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap);
                }
            }

            if (hand != null)
            {
                float hs = f.handSize.Get(isLeft);
                MergeTarget(mapByBone, hand, Vector3.one * hs, Vector3.zero, false, false, -1);
            }

            // Dynamic Axis-Agnostic Fingers
            List<Transform> fingers = isLeft ? map.LeftFingers : map.RightFingers;
            if (fingers.Count > 0)
            {
                float fLen = f.fingerLength.Get(isLeft);
                float fThick = f.fingerThickness.Get(isLeft);
                float fThickY = f.fingerThicknessY.Get(isLeft);
                float fThickZ = f.fingerThicknessZ.Get(isLeft);
                if (fThickY <= 0f) fThickY = 1f;
                if (fThickZ <= 0f) fThickZ = 1f;
                float fUpScale = fThick * fThickY;
                float fDepthScale = fThick * fThickZ;
                var fingerSet = new HashSet<Transform>(fingers);
                var axisByFinger = new Dictionary<Transform, int>(fingers.Count);
                Dictionary<Transform, Vector3> obliqueDirByFinger = allowOblique ? new Dictionary<Transform, Vector3>(fingers.Count) : null;

                // First pass: resolve dynamic axis per phalanx (terminal inherits parent phalanx axis)
                for (int i = 0; i < fingers.Count; i++)
                {
                    Transform fb = fingers[i];
                    if (fb == null) continue;
                    Transform nextChild = FindDirectChildInSet(fb, fingerSet) ?? FindNonColliderChild(fb);
                    int axis;
                    if (nextChild != null)
                    {
                        Vector3 v = fb.InverseTransformPoint(nextChild.position);
                        axis = v.sqrMagnitude > 1e-10f ? ArgMaxAbs(v) : (axisByFinger.TryGetValue(fb.parent, out int pa) ? pa : 1);
                        if (allowOblique && TryResolveObliqueDirection(fb, nextChild, out Vector3 fbU))
                            obliqueDirByFinger[fb] = fbU;
                    }
                    else
                    {
                        axis = (fb.parent != null && axisByFinger.TryGetValue(fb.parent, out int pa)) ? pa : 1;
                    }
                    axisByFinger[fb] = axis;
                }

                // Second pass: emit targets without l^3 compounding
                for (int i = 0; i < fingers.Count; i++)
                {
                    Transform fb = fingers[i];
                    if (fb == null) continue;
                    int axis = axisByFinger[fb];
                    bool parentIsFinger = fb.parent != null && fingerSet.Contains(fb.parent);
                    Transform childFinger = FindDirectChildInSet(fb, fingerSet);
                    Transform fingerRoot = parentIsFinger ? FindFingerRoot(fb, fingerSet) : fb;
                    bool chainHasOblique = allowOblique && FingerChainHasOblique(fingerRoot, fingerSet, obliqueDirByFinger);

                    if (!parentIsFinger)
                    {
                        bool chainAligned = !chainHasOblique && IsFingerChainAxisAligned(fb, childFinger, axisByFinger, fingerSet);
                        if (chainAligned)
                        {
                            GetUpDepthCrossAxesForLengthAxis(rootTf, fb, axis, out int fUpAxis, out int fDepthAxis);
                            Vector3 fs = Vector3.one;
                            fs[axis] = fLen;
                            fs[fUpAxis] = fUpScale;
                            fs[fDepthAxis] = fDepthScale;
                            // Propagating scale on proximal scales entire aligned finger cleanly once
                            MergeTarget(mapByBone, fb, fs, Vector3.zero, false, true, axis);
                        }
                        else if (allowOblique && obliqueDirByFinger != null && obliqueDirByFinger.TryGetValue(fb, out Vector3 fbUHat))
                        {
                            BuildObliqueUpDepthFrame(rootTf, fb, fbUHat, fLen, fUpScale, fDepthScale, out Quaternion fbRot, out Vector3 fbScale);
                            bool useOb = (fbScale - Vector3.one).sqrMagnitude > 1e-8f;
                            MergeTarget(mapByBone, fb, fbScale, Vector3.zero, childFinger != null || useOb, true, axis, useOb, fbRot);
                            if (childFinger != null)
                                PropagateLengthToChild(mapByBone, fb, childFinger, axis, fLen, skinnedBoneSet, preMaBoneMap, fbUHat);
                        }
                        else
                        {
                            GetUpDepthCrossAxesForLengthAxis(rootTf, fb, axis, out int fUpAxis, out int fDepthAxis);
                            Vector3 fs = Vector3.one;
                            fs[axis] = fLen;
                            fs[fUpAxis] = fUpScale;
                            fs[fDepthAxis] = fDepthScale;
                            // Rotated thumb/phalanx: isolate parent phalanges so each scales along its own axis without shear
                            MergeTarget(mapByBone, fb, fs, Vector3.zero, childFinger != null, true, axis);
                            if (childFinger != null)
                                PropagateLengthToChild(mapByBone, fb, childFinger, axis, fLen, skinnedBoneSet, preMaBoneMap);
                        }
                    }
                    else
                    {
                        bool parentAligned = !chainHasOblique && IsFingerChainAxisAligned(fingerRoot, FindDirectChildInSet(fingerRoot, fingerSet), axisByFinger, fingerSet);
                        if (parentAligned)
                        {
                            MergeTarget(mapByBone, fb, Vector3.one, Vector3.zero, false, true, axis);
                        }
                        else if (allowOblique && obliqueDirByFinger != null && obliqueDirByFinger.TryGetValue(fb, out Vector3 fbUHat))
                        {
                            BuildObliqueUpDepthFrame(rootTf, fb, fbUHat, fLen, fUpScale, fDepthScale, out Quaternion fbRot, out Vector3 fbScale);
                            bool useOb = (fbScale - Vector3.one).sqrMagnitude > 1e-8f;
                            MergeTarget(mapByBone, fb, fbScale, Vector3.zero, childFinger != null || useOb, true, axis, useOb, fbRot);
                            if (childFinger != null)
                                PropagateLengthToChild(mapByBone, fb, childFinger, axis, fLen, skinnedBoneSet, preMaBoneMap, fbUHat);
                        }
                        else
                        {
                            GetUpDepthCrossAxesForLengthAxis(rootTf, fb, axis, out int fUpAxis, out int fDepthAxis);
                            Vector3 fs = Vector3.one;
                            fs[axis] = fLen;
                            fs[fUpAxis] = fUpScale;
                            fs[fDepthAxis] = fDepthScale;
                            MergeTarget(mapByBone, fb, fs, Vector3.zero, childFinger != null, true, axis);
                            if (childFinger != null)
                                PropagateLengthToChild(mapByBone, fb, childFinger, axis, fLen, skinnedBoneSet, preMaBoneMap);
                        }
                    }
                }
            }
        }

        private static bool FingerChainHasOblique(
            Transform rootPhalanx,
            HashSet<Transform> fingerSet,
            Dictionary<Transform, Vector3> obliqueDirByFinger)
        {
            if (rootPhalanx == null || obliqueDirByFinger == null || obliqueDirByFinger.Count == 0)
                return false;
            Transform cur = rootPhalanx;
            while (cur != null)
            {
                if (obliqueDirByFinger.ContainsKey(cur))
                    return true;
                cur = FindDirectChildInSet(cur, fingerSet);
            }
            return false;
        }

        private static Transform FindFingerRoot(Transform fb, HashSet<Transform> fingerSet)
        {
            Transform cur = fb;
            while (cur != null && cur.parent != null && fingerSet.Contains(cur.parent))
                cur = cur.parent;
            return cur;
        }

        private static Transform FindDirectChildInSet(Transform parent, HashSet<Transform> set)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c != null && set.Contains(c)) return c;
            }
            return null;
        }

        private static Transform FindNonColliderChild(Transform parent)
        {
            if (parent == null) return null;
            foreach (Transform c in ChildBones(parent))
            {
                if (c != null && !HasExcludedToken(c.name)) return c;
            }
            return null;
        }

        private static bool IsFingerChainAxisAligned(
            Transform rootPhalanx,
            Transform nextPhalanx,
            Dictionary<Transform, int> axisByFinger,
            HashSet<Transform> fingerSet)
        {
            if (rootPhalanx == null || nextPhalanx == null) return true;
            if (!axisByFinger.TryGetValue(rootPhalanx, out int rootAxis)) return true;
            Vector3 rootDir = LocalAxisWorldDir(rootPhalanx, rootAxis);

            Transform cur = nextPhalanx;
            while (cur != null)
            {
                if (axisByFinger.TryGetValue(cur, out int curAxis))
                {
                    Vector3 curDir = LocalAxisWorldDir(cur, curAxis);
                    if (Mathf.Abs(Vector3.Dot(rootDir, curDir)) < 0.90f)
                        return false;
                }
                cur = FindDirectChildInSet(cur, fingerSet);
            }
            return true;
        }

        private static void ApplySideLegAndFoot(
            Transform rootTf,
            BodyBoneMap map,
            in BodyMainParams m,
            in BodyFineParams f,
            bool isLeft,
            Vector3 outwardDir,
            bool allowOblique,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            HashSet<Transform> skinnedBoneSet,
            HashSet<Transform> directSkinnedBones,
            HashSet<Transform> humanoidSet,
            HashSet<Transform> physBoneSet,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap)
        {
            Transform upperLeg = isLeft ? map.LeftUpperLeg : map.RightUpperLeg;
            Transform lowerLeg = isLeft ? map.LeftLowerLeg : map.RightLowerLeg;
            Transform foot = isLeft ? map.LeftFoot : map.RightFoot;
            Transform toes = isLeft ? map.LeftToes : map.RightToes;

            float legLen = m.legLength.Get(isLeft);
            float ratio = f.calfLengthRatio.Get(isLeft);

            float lu = (upperLeg != null && lowerLeg != null) ? Vector3.Distance(upperLeg.position, lowerLeg.position) : 0.35f;
            float ll = (lowerLeg != null && foot != null) ? Vector3.Distance(lowerLeg.position, foot.position) : 0.35f;
            float lTotal = Mathf.Max(0.05f, lu + ll);
            float scaleU = (lTotal * legLen) / Mathf.Max(0.05f, lu + ll * ratio);
            float scaleL = ratio * scaleU;
            float subU = f.upperLegLength.Get(isLeft);
            float subL = f.lowerLegLength.Get(isLeft);
            float finalScaleU = scaleU * (subU > 0f ? subU : 1f);
            float finalScaleL = scaleL * (subL > 0f ? subL : 1f);

            if (upperLeg != null)
            {
                int lenAxis = ResolveLengthAxis(rootTf, upperLeg, lowerLeg, 1);
                float tThick = m.thighThickness.Get(isLeft);
                float tWidth = f.thighWidth.Get(isLeft);
                float tDepth = f.thighDepth.Get(isLeft);
                if (tWidth <= 0f) tWidth = 1f;
                if (tDepth <= 0f) tDepth = 1f;
                float uWidthScale = tThick * tWidth;
                float uDepthScale = tThick * tDepth;
                Vector3 gapDelta = WorldDeltaToParentLocal(upperLeg, outwardDir * f.thighGap.Get(isLeft));

                if (allowOblique && TryResolveObliqueDirection(upperLeg, lowerLeg, out Vector3 ulUHat))
                {
                    BuildObliqueWidthDepthFrame(rootTf, upperLeg, ulUHat, finalScaleU, uWidthScale, uDepthScale, out Quaternion ulRot, out Vector3 ulScale);
                    bool useOb = (ulScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, upperLeg, ulScale, gapDelta, true, false, -1, useOb, ulRot);
                    PropagateLengthToChild(mapByBone, upperLeg, lowerLeg, lenAxis, finalScaleU, skinnedBoneSet, preMaBoneMap, ulUHat);
                    ApplyLimbAuxiliaryBones(upperLeg, lowerLeg, ulScale, lenAxis, finalScaleU, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap, useOb ? (Quaternion?)ulRot : null, ulUHat);
                }
                else
                {
                    GetCrossAxesForLengthAxis(rootTf, upperLeg, lenAxis, out int widthAxis, out int depthAxis);
                    Vector3 us = Vector3.one;
                    us[lenAxis] = finalScaleU;
                    us[widthAxis] = uWidthScale;
                    us[depthAxis] = uDepthScale;
                    MergeTarget(mapByBone, upperLeg, us, gapDelta, true, false, -1);
                    PropagateLengthToChild(mapByBone, upperLeg, lowerLeg, lenAxis, finalScaleU, skinnedBoneSet, preMaBoneMap);
                    ApplyLimbAuxiliaryBones(upperLeg, lowerLeg, us, lenAxis, finalScaleU, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap);
                }
            }

            if (lowerLeg != null)
            {
                int lenAxis = ResolveLengthAxis(rootTf, lowerLeg, foot, 1);
                float cThick = m.calfThickness.Get(isLeft);
                float cWidth = m.calfWidth.Get(isLeft);
                float cDepth = m.calfDepth.Get(isLeft);
                float aThick = f.ankleThickness.Get(isLeft);
                float aWidth = f.ankleWidth.Get(isLeft);
                float aDepth = f.ankleDepth.Get(isLeft);
                if (cWidth <= 0f) cWidth = 1f;
                if (cDepth <= 0f) cDepth = 1f;
                if (aWidth <= 0f) aWidth = 1f;
                if (aDepth <= 0f) aDepth = 1f;
                float ankleBlendW = Mathf.Lerp(1f, aThick * aWidth, 0.45f);
                float ankleBlendD = Mathf.Lerp(1f, aThick * aDepth, 0.45f);
                float lWidthScale = cThick * cWidth * ankleBlendW;
                float lDepthScale = cThick * cDepth * ankleBlendD;

                if (allowOblique && TryResolveObliqueDirection(lowerLeg, foot, out Vector3 llUHat))
                {
                    BuildObliqueWidthDepthFrame(rootTf, lowerLeg, llUHat, finalScaleL, lWidthScale, lDepthScale, out Quaternion llRot, out Vector3 llScale);
                    bool useOb = (llScale - Vector3.one).sqrMagnitude > 1e-8f;
                    MergeTarget(mapByBone, lowerLeg, llScale, Vector3.zero, true, false, -1, useOb, llRot);
                    PropagateLengthToChild(mapByBone, lowerLeg, foot, lenAxis, finalScaleL, skinnedBoneSet, preMaBoneMap, llUHat);
                    ApplyLimbAuxiliaryBones(lowerLeg, foot, llScale, lenAxis, finalScaleL, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap, useOb ? (Quaternion?)llRot : null, llUHat);
                }
                else
                {
                    GetCrossAxesForLengthAxis(rootTf, lowerLeg, lenAxis, out int widthAxis, out int depthAxis);
                    Vector3 ls = Vector3.one;
                    ls[lenAxis] = finalScaleL;
                    ls[widthAxis] = lWidthScale;
                    ls[depthAxis] = lDepthScale;
                    MergeTarget(mapByBone, lowerLeg, ls, Vector3.zero, true, false, -1);
                    PropagateLengthToChild(mapByBone, lowerLeg, foot, lenAxis, finalScaleL, skinnedBoneSet, preMaBoneMap);
                    ApplyLimbAuxiliaryBones(lowerLeg, foot, ls, lenAxis, finalScaleL, directSkinnedBones, humanoidSet, physBoneSet, mapByBone, preMaBoneMap);
                }
            }

            if (foot != null)
            {
                float fSize = f.footSize.Get(isLeft);
                float fWidth = f.footWidth.Get(isLeft);
                float fHeight = f.footHeight.Get(isLeft);
                float fLen = f.footLength.Get(isLeft);
                if (fWidth <= 0f) fWidth = 1f;
                if (fHeight <= 0f) fHeight = 1f;
                Vector3 avatarFootScale = new Vector3(fSize * fWidth, fSize * fHeight, fSize * fLen);
                Vector3 localFootScale = MapAvatarVectorToBoneLocalScale(rootTf, foot, avatarFootScale);
                MergeTarget(mapByBone, foot, localFootScale, Vector3.zero, false, false, -1);
                if (toes != null && toes.parent == foot)
                {
                    // Foot propagating scale already scales toes automatically
                }
            }
        }

        private static void PropagateLengthToChild(
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            Transform parentBone,
            Transform childBone,
            int parentLenAxis,
            float parentLengthScale,
            HashSet<Transform> skinnedBoneSet = null,
            IReadOnlyDictionary<Transform, Transform> preMaBoneMap = null,
            Vector3? obliqueDir = null)
        {
            if (parentBone == null || Mathf.Approximately(parentLengthScale, 1f)) return;
            NoteLength(mapByBone, parentBone, parentLenAxis, parentLengthScale, obliqueDir);
            Transform handledChild = null;
            if (childBone != null)
            {
                if (childBone.parent == parentBone)
                {
                    handledChild = childBone;
                    Vector3 delta = Vector3.zero;
                    if (obliqueDir.HasValue)
                    {
                        Vector3 u = obliqueDir.Value;
                        delta = u * (Vector3.Dot(childBone.localPosition, u) * (parentLengthScale - 1f));
                    }
                    else
                    {
                        delta[parentLenAxis] = childBone.localPosition[parentLenAxis] * (parentLengthScale - 1f);
                    }
                    MergeTarget(mapByBone, childBone, Vector3.one, delta, false, false, -1);
                }
                else if (childBone.IsChildOf(parentBone))
                {
                    // Walk up from childBone until direct child of parentBone
                    Transform direct = childBone;
                    while (direct.parent != null && direct.parent != parentBone)
                        direct = direct.parent;
                    if (direct.parent == parentBone)
                    {
                        handledChild = direct;
                        Vector3 delta = Vector3.zero;
                        if (obliqueDir.HasValue)
                        {
                            Vector3 u = obliqueDir.Value;
                            delta = u * (Vector3.Dot(direct.localPosition, u) * (parentLengthScale - 1f));
                        }
                        else
                        {
                            delta[parentLenAxis] = direct.localPosition[parentLenAxis] * (parentLengthScale - 1f);
                        }
                        MergeTarget(mapByBone, direct, Vector3.one, delta, false, false, -1);
                    }
                }
            }

            // Also shift auxiliary skinned bones directly under parentBone (e.g. twist, knee helper, stocking/garter bones)
            // so isolated limb scaling never leaves them anchored at the unscaled 1.0x position.
            if (skinnedBoneSet != null)
            {
                foreach (Transform c in ChildBones(parentBone))
                {
                    if (c == null || c == handledChild) continue;
                    if (IsVirtualScaleTransformName(c.name) || c.name == "lilMCR" || IsMergedDuplicateChild(c, parentBone, preMaBoneMap)) continue;
                    if (!skinnedBoneSet.Contains(c)) continue;
                    if (obliqueDir.HasValue)
                    {
                        Vector3 u = obliqueDir.Value;
                        float offset = Vector3.Dot(PlaceIn(parentBone, c), u) * (parentLengthScale - 1f);
                        if (Mathf.Abs(offset) <= 1e-7f) continue;
                        MergeTarget(mapByBone, c, Vector3.one, ToOwnParent(parentBone, c, u * offset), false, false, -1);
                    }
                    else
                    {
                        float offset = PlaceIn(parentBone, c)[parentLenAxis] * (parentLengthScale - 1f);
                        if (Mathf.Abs(offset) <= 1e-7f) continue;
                        Vector3 delta = Vector3.zero;
                        delta[parentLenAxis] = offset;
                        MergeTarget(mapByBone, c, Vector3.one, ToOwnParent(parentBone, c, delta), false, false, -1);
                    }
                }
            }
        }

        private static void MergeTarget(
            Dictionary<Transform, BodyBoneTransformTarget> dict,
            Transform bone,
            Vector3 scaleMult,
            Vector3 localPosDelta,
            bool isIsolated,
            bool isFinger,
            int fingerAxis,
            bool hasObliqueRot = false,
            Quaternion obliqueRot = default)
        {
            if (bone == null) return;
            if (dict.TryGetValue(bone, out BodyBoneTransformTarget existing))
            {
                if (existing.IsIsolatedScale == isIsolated)
                {
                    existing.ScaleMultiplier = Vector3.Scale(existing.ScaleMultiplier, scaleMult);
                }
                else if (isIsolated)
                {
                    // Preserve any prior propagated scale (e.g., overallHeight on Hips when no Armature container exists).
                    Vector3 prevProp = existing.ScaleMultiplier;
                    bool keepProp = (prevProp - Vector3.one).sqrMagnitude > 1e-8f;
                    existing.HasPropagatedScale = keepProp;
                    existing.PropagatedScaleMultiplier = keepProp ? prevProp : Vector3.one;
                    existing.ScaleMultiplier = scaleMult;
                    existing.IsIsolatedScale = true;
                }
                else
                {
                    if ((scaleMult - Vector3.one).sqrMagnitude > 1e-8f)
                    {
                        existing.PropagatedScaleMultiplier = existing.HasPropagatedScale
                            ? Vector3.Scale(existing.PropagatedScaleMultiplier, scaleMult)
                            : scaleMult;
                        existing.HasPropagatedScale = true;
                    }
                }
                if (isIsolated && hasObliqueRot)
                {
                    existing.HasObliqueScaleRotation = true;
                    existing.ObliqueScaleRotation = obliqueRot;
                }
                existing.LocalPositionDelta += localPosDelta;
                existing.IsFingerBone |= isFinger;
                if (fingerAxis >= 0) existing.FingerLengthAxis = fingerAxis;
                dict[bone] = existing;
            }
            else
            {
                dict[bone] = new BodyBoneTransformTarget
                {
                    Bone = bone,
                    ScaleMultiplier = scaleMult,
                    LocalPositionDelta = localPosDelta,
                    IsIsolatedScale = isIsolated,
                    IsFingerBone = isFinger,
                    FingerLengthAxis = fingerAxis,
                    HasPropagatedScale = false,
                    PropagatedScaleMultiplier = Vector3.one,
                    HasObliqueScaleRotation = isIsolated && hasObliqueRot,
                    ObliqueScaleRotation = isIsolated && hasObliqueRot ? obliqueRot : Quaternion.identity,
                };
            }
        }

        private static void EmitTopDown(
            Transform current,
            Dictionary<Transform, BodyBoneTransformTarget> mapByBone,
            List<BodyBoneTransformTarget> output)
        {
            if (current == null) return;
            if (mapByBone.TryGetValue(current, out BodyBoneTransformTarget target))
            {
                output.Add(target);
            }
            for (int i = 0; i < current.childCount; i++)
            {
                EmitTopDown(current.GetChild(i), mapByBone, output);
            }
        }

        public static void ComputePrePostBoneMatrices(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            in BodyProtectionSettings protection,
            out Dictionary<Transform, Matrix4x4> preWorld,
            out Dictionary<Transform, Matrix4x4> postWorld)
        {
            ComputePrePostBoneMatricesInternal(
                avatarRoot,
                map,
                in main,
                in fine,
                in protection,
                out preWorld,
                out postWorld,
                out _,
                out _);
        }

        internal static Component[] FloorMarkers(GameObject avatarRoot)
        {
            Type type = BodyStudioMenuIntegrator.MAType("ModularAvatarFloorAdjuster");
            return type == null ? Array.Empty<Component>() : avatarRoot.GetComponentsInChildren(type, true);
        }

        /// <summary>True for objects below avatarRoot that NDMF removes before any other pass.</summary>
        internal static bool IsEditorOnly(Transform t, Transform avatarRoot)
        {
            for (; t != null && t != avatarRoot; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        // Match MA's GetComponentsInChildren(false): it checks the GameObject,
        // not Behaviour.enabled. Two active markers cause MA to skip the pass.
        // sceneRoot: the avatar while it is still in the scene, where EditorOnly objects have not been removed yet.
        internal static Component SingleActiveFloor(Component[] markers, out bool conflict, GameObject sceneRoot = null)
        {
            conflict = false;
            Component active = null;
            if (markers == null) return null;
            foreach (Component marker in markers)
            {
                if (marker == null || !marker.gameObject.activeInHierarchy) continue;
                if (sceneRoot != null && IsEditorOnly(marker.transform, sceneRoot.transform)) continue;
                if (active != null)
                {
                    conflict = true;
                    return null;
                }
                active = marker;
            }
            return active;
        }

        // Filter Body Studio's own correction once, before adding any user MA offset.
        internal const float BodyFloorEpsilon = 1e-4f;
        internal const float FloorShiftEpsilon = 1e-6f;

        internal static float BodyFloorDelta(BodyProtectionSettings protection, float before, float after)
        {
            if (protection == null) return 0f;
            float delta = (protection.floorProtection ? after - before : 0f) + protection.floorOffsetY;
            return Mathf.Abs(delta) > BodyFloorEpsilon ? delta : 0f;
        }

        internal readonly struct FloorPreview
        {
            // World-space offset from the root, before Body Studio changes the bones.
            internal readonly Vector3 MarkerOffset;
            internal readonly float MarkerHeight;
            internal readonly bool Conflict;
            // Shoes that Modular Avatar will put on the feet, null when there are none.
            internal readonly MaFeet Feet;
            internal string HeightKey => Conflict ? "conflict" : MarkerHeight.ToString("R");

            internal FloorPreview(Vector3 offset, float height, bool conflict, MaFeet feet)
            {
                MarkerOffset = offset;
                MarkerHeight = height;
                Conflict = conflict;
                Feet = feet;
            }

            private float BodyDeltaY(BodyProtectionSettings protection, float before, float after)
            {
                // Both PrepareMAFloor and MA skip the entire correction with multiple active markers.
                return Conflict ? 0f : BodyFloorDelta(protection, before, after);
            }

            // Body Studio adds world up, so it contributes its full amount in either space.
            internal float FloorDeltaY(BodyProtectionSettings protection, float before, float after)
                => MarkerHeight + BodyDeltaY(protection, before, after);

            internal Vector3 TargetOffset(BodyProtectionSettings protection, float before, float after)
                => MarkerOffset + Vector3.up * BodyDeltaY(protection, before, after);

            internal static Vector3 EyeAdjustment(Transform root, Vector3 targetOffset)
            {
                // MA keeps only root-local Y. NDMF's VRChat provider converts it back
                // to a vector in world units, which can include X and Z on a tilted root.
                return root.TransformVector(Vector3.up * root.InverseTransformVector(targetOffset).y);
            }
        }

        internal static FloorPreview PreviewFloor(GameObject avatarRoot, Component[] markers)
        {
            Component marker = SingleActiveFloor(markers, out bool conflict, avatarRoot);
            MaFeet feet = MergedFeet(avatarRoot);
            if (marker == null) return new FloorPreview(Vector3.zero, 0f, conflict, feet);
            var restWorld = BodyStudioPosePreview.ActiveAvatar == avatarRoot
                ? BodyStudioPosePreview.RestWorldMatrices : null;
            Vector3 offset = marker.transform.position - avatarRoot.transform.position;
            if (restWorld != null && restWorld.TryGetValue(marker.transform, out Matrix4x4 rest)
                && restWorld.TryGetValue(avatarRoot.transform, out Matrix4x4 root))
                offset = rest.GetColumn(3) - root.GetColumn(3);

            // MA projects the offset onto world up in the hips parent's space.
            // The projection coefficient is the resulting vertical distance in world units.
            Transform hips = Resolve(avatarRoot).Hips;
            Transform parent = hips != null ? hips.parent : null;
            float height = offset.y;
            if (parent != null)
            {
                Matrix4x4 toLocal = restWorld != null && restWorld.TryGetValue(parent, out Matrix4x4 parentRest)
                    ? parentRest.inverse : parent.worldToLocalMatrix;
                Vector3 up = toLocal.MultiplyVector(Vector3.up);
                float lengthSquared = up.sqrMagnitude;
                if (lengthSquared > Mathf.Epsilon)
                    height = Vector3.Dot(toLocal.MultiplyVector(offset), up) / lengthSquared;
            }
            return new FloorPreview(offset, height, false, feet);
        }

        internal static void ComputePrePostBoneMatricesInternal(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            in BodyProtectionSettings protection,
            out Dictionary<Transform, Matrix4x4> preWorld,
            out Dictionary<Transform, Matrix4x4> postWorld,
            out float yBefore,
            out float yAfter,
            FloorPreview previewFloor = default,
            List<BodyBoneTransformTarget> precomputedTargets = null)
        {
            preWorld = new Dictionary<Transform, Matrix4x4>(128);
            postWorld = new Dictionary<Transform, Matrix4x4>(128);
            yBefore = 0f;
            yAfter = 0f;
            if (avatarRoot == null) return;

            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);
            var targets = precomputedTargets ?? ComputeBoneTargets(avatarRoot, map, in main, in fine, in protection);
            var targetByBone = TargetsByBone(targets);

            // Capture preWorld and evaluate postWorld without floor offset first
            var propagatingWorld = new Dictionary<Transform, Matrix4x4>(128);
            BuildHierarchyMatrices(avatarRoot.transform, avatarRoot.transform.localToWorldMatrix, true, targetByBone, preWorld, propagatingWorld, postWorld);

            Component[] adjusters = ScaleAdjusters(avatarRoot);
            // The shoes have to be on the feet before their soles are measured.
            if (previewFloor.Feet != null)
                PropagateModularAvatarBindings(avatarRoot, map, preWorld, propagatingWorld, postWorld, targets);
            yBefore = MeasureFootReferenceY(avatarRoot, map, preWorld, ScaleAdjusterSkins(adjusters, null, preWorld), previewFloor.Feet);
            yAfter = MeasureFootReferenceY(avatarRoot, map, postWorld, ScaleAdjusterSkins(adjusters, targets, postWorld), previewFloor.Feet);

            // Combine automatic floor protection and manual Y offset once so deltaY is never subtracted twice.
            float effectiveDeltaY = previewFloor.FloorDeltaY(protection, yBefore, yAfter);
            if (Mathf.Abs(effectiveDeltaY) > FloorShiftEpsilon)
            {
                Transform floorPivot = FindFloorShiftPivot(avatarRoot, map);
                if (floorPivot != null)
                {
                    Matrix4x4 shift = Matrix4x4.Translate(new Vector3(0f, -effectiveDeltaY, 0f));
                    ShiftSubtreeMatrices(floorPivot, shift, postWorld);
                    ShiftSubtreeMatrices(floorPivot, shift, propagatingWorld);
                }
            }

            PropagateModularAvatarBindings(avatarRoot, map, preWorld, propagatingWorld, postWorld, targets);
        }

        private static Dictionary<Transform, BodyBoneTransformTarget> TargetsByBone(List<BodyBoneTransformTarget> targets)
        {
            var byBone = new Dictionary<Transform, BodyBoneTransformTarget>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
                byBone[targets[i].Bone] = targets[i];
            return byBone;
        }

        private static Matrix4x4 IsolatedScaleMatrix(in BodyBoneTransformTarget t)
        {
            return t.HasObliqueScaleRotation
                ? Matrix4x4.Rotate(t.ObliqueScaleRotation) * Matrix4x4.Scale(t.ScaleMultiplier) * Matrix4x4.Rotate(Quaternion.Inverse(t.ObliqueScaleRotation))
                : Matrix4x4.Scale(t.ScaleMultiplier);
        }

        internal static Component[] ScaleAdjusters(GameObject avatarRoot)
        {
            Type type = BodyStudioMenuIntegrator.MAType("ModularAvatarScaleAdjuster");
            return type == null ? Array.Empty<Component>() : avatarRoot.GetComponentsInChildren(type, true);
        }

        private static Func<Component, Vector3> s_readAdjusterScale;

        internal static Vector3 ScaleAdjusterScale(Component adjuster)
        {
            if (s_readAdjusterScale == null)
            {
                var property = adjuster.GetType().GetProperty("Scale");
                if (property != null && property.PropertyType == typeof(Vector3))
                {
                    var component = System.Linq.Expressions.Expression.Parameter(typeof(Component));
                    s_readAdjusterScale = System.Linq.Expressions.Expression.Lambda<Func<Component, Vector3>>(
                        System.Linq.Expressions.Expression.Property(
                            System.Linq.Expressions.Expression.Convert(component, adjuster.GetType()), property), component).Compile();
                }
                else s_readAdjusterScale = c => BodyStudioMenuIntegrator.GetMember(c, "m_Scale") is Vector3 v ? v : Vector3.one;
            }
            return s_readAdjusterScale(adjuster);
        }

        /// <summary>
        /// Matrices that skin the mesh on bones with an MA Scale Adjuster: MA binds it to a child of the bone that carries the
        /// scale. targets: the deformation that is part of world, null for the rest pose. Null when the avatar has no adjuster.
        /// </summary>
        internal static Dictionary<Transform, Matrix4x4> ScaleAdjusterSkins(
            Component[] adjusters,
            List<BodyBoneTransformTarget> targets,
            IReadOnlyDictionary<Transform, Matrix4x4> world)
        {
            if (adjusters.Length == 0) return null;
            var targetByBone = targets != null ? TargetsByBone(targets) : null;
            var skins = new Dictionary<Transform, Matrix4x4>(adjusters.Length);
            for (int i = 0; i < adjusters.Length; i++)
            {
                if (adjusters[i] == null || !world.TryGetValue(adjusters[i].transform, out Matrix4x4 m)) continue;
                Matrix4x4 scale = Matrix4x4.Scale(ScaleAdjusterScale(adjusters[i]));
                // The build inserts a rotated scale below MA's.
                if (targetByBone != null && targetByBone.TryGetValue(adjusters[i].transform, out BodyBoneTransformTarget t)
                    && t.IsIsolatedScale && t.HasObliqueScaleRotation)
                {
                    Matrix4x4 isolated = IsolatedScaleMatrix(in t);
                    scale = isolated.inverse * scale * isolated;
                }
                skins[adjusters[i].transform] = m * scale;
            }
            return skins;
        }

        internal static Dictionary<Transform, Transform> CapturePreMaSkinBoneMap(GameObject avatarRoot, BodyBoneMap map)
        {
            var dict = new Dictionary<Transform, Transform>();
            if (avatarRoot == null) return dict;
            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);
            List<MaBoneBinding> bindings = ResolveModularAvatarBindings(avatarRoot, map);
            if (bindings == null) return dict;
            for (int i = 0; i < bindings.Count; i++)
            {
                MaBoneBinding b = bindings[i];
                if (b.UseSkinMatrix && b.SourceBone != null && b.TargetBone != null && b.SourceBone != b.TargetBone)
                    dict[b.SourceBone] = b.TargetBone;
            }
            return dict;
        }

        /// <summary>The bone that each bone below a Merge Armature or Bone Proxy ends up on or under.</summary>
        internal static Dictionary<Transform, Transform> ModularAvatarTargets(GameObject avatarRoot, BodyBoneMap map)
        {
            var targets = new Dictionary<Transform, Transform>();
            List<MaBoneBinding> bindings = ResolveModularAvatarBindings(avatarRoot, map);
            if (bindings == null) return targets;
            for (int i = 0; i < bindings.Count; i++)
            {
                MaBoneBinding b = bindings[i];
                if (b.SourceBone != null && b.TargetBone != null) targets[b.SourceBone] = b.TargetBone;
            }
            return targets;
        }

        internal static List<Transform> CollectModularAvatarSourceBones(GameObject avatarRoot, BodyBoneMap map)
        {
            var result = new List<Transform>();
            List<MaBoneBinding> bindings = ResolveModularAvatarBindings(avatarRoot, map);
            if (bindings == null || bindings.Count == 0) return result;
            var seen = new HashSet<Transform>();
            for (int i = 0; i < bindings.Count; i++)
            {
                Transform src = bindings[i].SourceBone;
                if (src != null && seen.Add(src)) result.Add(src);
            }
            return result;
        }

        /// <summary>targets: see AddAttachedTargets. isolatedScales: false when postWorld is a live pose, which does not contain them.</summary>
        internal static void PropagateModularAvatarBindings(
            GameObject avatarRoot,
            BodyBoneMap map,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> propagatingWorld,
            Dictionary<Transform, Matrix4x4> postWorld,
            List<BodyBoneTransformTarget> targets,
            bool isolatedScales = true)
        {
            List<MaBoneBinding> bindings = ResolveModularAvatarBindings(avatarRoot, map);
            if (bindings == null || bindings.Count == 0) return;
            var attached = AttachedTargets(targets);
            var moved = attached != null ? new HashSet<Transform>() : null;

            for (int i = 0; i < bindings.Count; i++)
            {
                MaBoneBinding b = bindings[i];
                if (b.SourceBone == null || b.TargetBone == null) continue;
                if (!preWorld.TryGetValue(b.SourceBone, out Matrix4x4 srcPre)) continue;
                if (!preWorld.TryGetValue(b.TargetBone, out Matrix4x4 dstPre)) continue;
                if (!propagatingWorld.TryGetValue(b.TargetBone, out Matrix4x4 dstProp)) continue;

                if (attached != null && !b.UseSkinMatrix
                    && TryPlaceAttached(b, srcPre, attached, moved, preWorld, propagatingWorld, out Matrix4x4 prop, out Matrix4x4 isolated))
                {
                    propagatingWorld[b.SourceBone] = prop;
                    postWorld[b.SourceBone] = isolatedScales ? prop * isolated : prop;
                    continue;
                }

                Matrix4x4 dstPreInv = dstPre.inverse;
                Matrix4x4 propDelta = dstProp * dstPreInv;
                propagatingWorld[b.SourceBone] = propDelta * srcPre;

                if (b.UseSkinMatrix && postWorld.TryGetValue(b.TargetBone, out Matrix4x4 dstPost))
                    postWorld[b.SourceBone] = (dstPost * dstPreInv) * srcPre;
                else
                    postWorld[b.SourceBone] = propDelta * srcPre;
            }
        }

        private static List<MaBoneBinding> ResolveModularAvatarBindings(GameObject avatarRoot, BodyBoneMap map)
        {
            if (avatarRoot == null) return null;

            int id = avatarRoot.GetInstanceID();
            int tfCount = GetAvatarCacheToken(avatarRoot);
            if (s_maBindingCache.TryGetValue(id, out var cached) && cached.tfCount == tfCount && cached.bindings != null)
                return cached.bindings;

            var bindings = new List<MaBoneBinding>();
            Type tMerge = FindType("nadena.dev.modular_avatar.core.ModularAvatarMergeArmature");
            Type tProxy = FindType("nadena.dev.modular_avatar.core.ModularAvatarBoneProxy");

            if (tMerge == null && tProxy == null)
            {
                s_maBindingCache[id] = (tfCount, bindings);
                return bindings;
            }

            if (tMerge != null && s_cachedMaMergeType != tMerge)
            {
                s_cachedMaMergeType = tMerge;
                const System.Reflection.BindingFlags bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                s_maMergeTargetField = tMerge.GetField("mergeTarget", bf);
                s_maMergePrefixField = tMerge.GetField("prefix", bf);
                s_maMergeSuffixField = tMerge.GetField("suffix", bf);
                if (s_maMergeTargetField != null)
                {
                    Type refType = s_maMergeTargetField.FieldType;
                    s_maObjRefGetMethod = refType.GetMethod("Get", new[] { typeof(Component) });
                    s_maObjRefPathField = refType.GetField("referencePath", bf);
                }
            }

            if (tProxy != null && s_cachedMaProxyType != tProxy)
            {
                s_cachedMaProxyType = tProxy;
                const System.Reflection.BindingFlags bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                s_maProxyTargetProp = tProxy.GetProperty("target", bf);
                s_maProxyBoneRefField = tProxy.GetField("boneReference", bf);
                s_maProxySubPathField = tProxy.GetField("subPath", bf);
            }

            var followers = new List<MaFollower>();
            foreach (Component ma in SortedByDepth(avatarRoot, tMerge))
            {
                GameObject targetGo = ResolveMergeTargetGameObject(ma, avatarRoot, map);
                if (targetGo != null)
                    followers.Add(new MaFollower { Component = ma, Target = targetGo.transform, IsMerge = true });
            }
            foreach (Component bp in SortedByDepth(avatarRoot, tProxy))
                followers.Add(new MaFollower { Component = bp, Target = ResolveBoneProxyTarget(bp, map) });
            followers.RemoveAll(f => f.Target == null || f.Target.IsChildOf(f.Component.transform));

            // The bindings are applied in list order: whatever moves the target of a component has to come first,
            // and an outer component before one inside its own bones, which overrides it there.
            var emitted = new bool[followers.Count];
            void Emit(int i)
            {
                if (emitted[i]) return;
                emitted[i] = true;
                Component ma = followers[i].Component;
                Transform target = followers[i].Target;
                for (int k = 0; k < followers.Count; k++)
                {
                    Transform other = followers[k].Component.transform;
                    if (!emitted[k] && (target.IsChildOf(other) || (other != ma.transform && ma.transform.IsChildOf(other)))) Emit(k);
                }

                if (!followers[i].IsMerge)
                {
                    CollectSubtreeBindings(ma.transform, target, bindings, ma);
                    return;
                }

                string prefix = (s_maMergePrefixField != null ? s_maMergePrefixField.GetValue(ma) as string : null) ?? "";
                string suffix = (s_maMergeSuffixField != null ? s_maMergeSuffixField.GetValue(ma) as string : null) ?? "";
                bindings.Add(new MaBoneBinding { SourceBone = ma.transform, TargetBone = target, UseSkinMatrix = true });
                CollectMergeArmatureBindingsRecursive(ma, ma.transform, target, prefix, suffix, map, bindings);
            }
            for (int i = 0; i < followers.Count; i++) Emit(i);

            s_maBindingCache[id] = (tfCount, bindings);
            return bindings;
        }

        private struct MaFollower
        {
            public Component Component;
            public Transform Target;
            public bool IsMerge;
        }

        private static List<Component> SortedByDepth(GameObject avatarRoot, Type type)
        {
            var active = new List<(Component comp, int depth)>();
            if (type != null)
            {
                foreach (Component c in avatarRoot.GetComponentsInChildren(type, true))
                {
                    if (c == null || (c is Behaviour beh && !beh.enabled)) continue;
                    active.Add((c, GetHierarchyDepth(c.transform, avatarRoot.transform)));
                }
            }
            active.Sort((a, b) => a.depth.CompareTo(b.depth));
            return active.ConvertAll(a => a.comp);
        }

        private static int GetHierarchyDepth(Transform t, Transform root)
        {
            int d = 0;
            for (Transform cur = t; cur != null && cur != root; cur = cur.parent)
                d++;
            return d;
        }

        private static GameObject ResolveMergeTargetGameObject(Component ma, GameObject avatarRoot, BodyBoneMap map)
        {
            object refObj = s_maMergeTargetField != null ? s_maMergeTargetField.GetValue(ma) : null;
            if (refObj != null)
            {
                if (s_maObjRefGetMethod != null)
                {
                    var go = s_maObjRefGetMethod.Invoke(refObj, new object[] { ma }) as GameObject;
                    if (go != null) return go;
                }
                if (s_maObjRefPathField != null)
                {
                    string path = s_maObjRefPathField.GetValue(refObj) as string;
                    if (!string.IsNullOrEmpty(path))
                    {
                        Transform found = avatarRoot.transform.Find(path);
                        if (found != null) return found.gameObject;
                    }
                }
            }
            if (string.Equals(ma.name, "Armature", StringComparison.OrdinalIgnoreCase) && map != null && map.Hips != null && map.Hips.parent != null)
                return map.Hips.parent.gameObject;
            return null;
        }

        private static Transform ResolveBoneProxyTarget(Component bp, BodyBoneMap map)
        {
            if (s_maProxyTargetProp != null)
            {
                var target = s_maProxyTargetProp.GetValue(bp, null) as Transform;
                if (target != null) return target;
            }

            if (s_maProxyBoneRefField != null && map != null && map.Animator != null && map.Animator.isHuman)
            {
                object rawBone = s_maProxyBoneRefField.GetValue(bp);
                if (rawBone is HumanBodyBones hbb && hbb != HumanBodyBones.LastBone)
                {
                    Transform boneTf = map.Animator.GetBoneTransform(hbb);
                    if (boneTf != null)
                    {
                        string subPath = s_maProxySubPathField != null ? s_maProxySubPathField.GetValue(bp) as string : null;
                        if (!string.IsNullOrEmpty(subPath))
                        {
                            Transform sub = boneTf.Find(subPath);
                            if (sub != null) return sub;
                        }
                        return boneTf;
                    }
                }
            }
            return null;
        }

        private static void CollectMergeArmatureBindingsRecursive(
            Component owner,
            Transform srcBone,
            Transform dstBone,
            string prefix,
            string suffix,
            BodyBoneMap map,
            List<MaBoneBinding> bindings)
        {
            for (int c = 0; c < srcBone.childCount; c++)
            {
                Transform sc = srcBone.GetChild(c);
                string stripped = StripPrefixSuffix(sc.name, prefix, suffix);
                Transform dc = FindMatchingChildBone(dstBone, stripped, sc.name, srcBone, map);
                if (dc != null)
                {
                    bindings.Add(new MaBoneBinding
                    {
                        SourceBone = sc,
                        TargetBone = dc,
                        UseSkinMatrix = true,
                    });
                    CollectMergeArmatureBindingsRecursive(owner, sc, dc, prefix, suffix, map, bindings);
                }
                else if (IsOptionalTorsoBridgeName(stripped) && sc.childCount > 0)
                {
                    // Reverse bridge: outfit has UpperChest while base lacks it; expand children against dstBone.
                    bindings.Add(new MaBoneBinding
                    {
                        SourceBone = sc,
                        TargetBone = dstBone,
                        UseSkinMatrix = true,
                    });
                    CollectMergeArmatureBindingsRecursive(owner, sc, dstBone, prefix, suffix, map, bindings);
                }
                else
                {
                    CollectSubtreeBindings(sc, dstBone, bindings, owner);
                }
            }
        }

        private static string StripPrefixSuffix(string rawName, string prefix, string suffix)
        {
            if (string.IsNullOrEmpty(rawName)) return rawName;
            string s = rawName;
            if (!string.IsNullOrEmpty(prefix) && s.Length > prefix.Length && s.StartsWith(prefix, StringComparison.Ordinal))
                s = s.Substring(prefix.Length);
            if (!string.IsNullOrEmpty(suffix) && s.Length > suffix.Length && s.EndsWith(suffix, StringComparison.Ordinal))
                s = s.Substring(0, s.Length - suffix.Length);
            return s;
        }

        private static Transform FindMatchingChildBone(
            Transform dstParent,
            string strippedName,
            string rawName,
            Transform srcParent = null,
            BodyBoneMap map = null)
        {
            Transform direct = FindDirectMatchingChildBone(dstParent, strippedName, rawName);
            if (direct != null) return direct;
            if (dstParent == null) return null;

            // Bridge optional single-level intermediate torso bones (e.g. outfit has Chest -> Neck while base has Chest -> UpperChest -> Neck).
            if (map != null && dstParent == map.Chest && map.UpperChest != null && map.UpperChest.parent == dstParent)
            {
                if (srcParent == null || FindDirectMatchingChildBone(srcParent, map.UpperChest.name, map.UpperChest.name) == null)
                {
                    Transform bridged = FindDirectMatchingChildBone(map.UpperChest, strippedName, rawName);
                    if (bridged != null) return bridged;
                }
            }
            else
            {
                for (int i = 0; i < dstParent.childCount; i++)
                {
                    Transform ch = dstParent.GetChild(i);
                    if (ch == null || !IsOptionalTorsoBridgeName(ch.name)) continue;
                    if (srcParent != null && FindDirectMatchingChildBone(srcParent, ch.name, ch.name) != null) continue;
                    Transform bridged = FindDirectMatchingChildBone(ch, strippedName, rawName);
                    if (bridged != null) return bridged;
                }
            }
            return null;
        }

        private static bool IsOptionalTorsoBridgeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string low = name.ToLowerInvariant();
            return low == "upperchest" || low == "upper_chest" || low == "upper chest" || low == "chest2" || low == "spine2";
        }

        private static Transform FindDirectMatchingChildBone(Transform dstParent, string strippedName, string rawName)
        {
            if (dstParent == null) return null;
            for (int i = 0; i < dstParent.childCount; i++)
            {
                Transform ch = dstParent.GetChild(i);
                if (string.Equals(ch.name, strippedName, StringComparison.Ordinal)) return ch;
            }
            if (!string.Equals(strippedName, rawName, StringComparison.Ordinal))
            {
                for (int i = 0; i < dstParent.childCount; i++)
                {
                    Transform ch = dstParent.GetChild(i);
                    if (string.Equals(ch.name, rawName, StringComparison.Ordinal)) return ch;
                }
            }
            for (int i = 0; i < dstParent.childCount; i++)
            {
                Transform ch = dstParent.GetChild(i);
                if (string.Equals(ch.name, strippedName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ch.name, rawName, StringComparison.OrdinalIgnoreCase))
                    return ch;
            }
            return null;
        }

        private static void CollectSubtreeBindings(Transform rootBone, Transform targetBone, List<MaBoneBinding> bindings, Component owner, bool isRoot = true)
        {
            bindings.Add(new MaBoneBinding
            {
                SourceBone = rootBone,
                TargetBone = targetBone,
                UseSkinMatrix = false,
                IsRoot = isRoot,
                Owner = owner,
            });
            for (int c = 0; c < rootBone.childCount; c++)
                CollectSubtreeBindings(rootBone.GetChild(c), targetBone, bindings, owner, false);
        }

        private static void BuildHierarchyMatrices(
            Transform current,
            Matrix4x4 parentPropagatingWorld,
            bool isRoot,
            Dictionary<Transform, BodyBoneTransformTarget> targetByBone,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> propagatingWorld,
            Dictionary<Transform, Matrix4x4> postWorld)
        {
            if (current == null) return;
            preWorld[current] = current.localToWorldMatrix;

            Matrix4x4 propWorld;
            Matrix4x4 skinWorld;
            if (isRoot)
            {
                propWorld = current.localToWorldMatrix;
                skinWorld = propWorld;
            }
            else
            {
                Vector3 localPos = current.localPosition;
                Vector3 localScale = current.localScale;
                Vector3 isolatedScale = Vector3.one;
                bool hasObliqueRot = false;
                Quaternion obliqueRot = Quaternion.identity;

                if (targetByBone.TryGetValue(current, out BodyBoneTransformTarget t))
                {
                    localPos += t.LocalPositionDelta;
                    if (t.IsIsolatedScale)
                    {
                        isolatedScale = t.ScaleMultiplier;
                        if (t.HasObliqueScaleRotation)
                        {
                            hasObliqueRot = true;
                            obliqueRot = t.ObliqueScaleRotation;
                        }
                        if (t.HasPropagatedScale)
                            localScale = Vector3.Scale(localScale, t.PropagatedScaleMultiplier);
                    }
                    else
                    {
                        localScale = Vector3.Scale(localScale, t.ScaleMultiplier);
                    }
                }

                Matrix4x4 localMat = Matrix4x4.TRS(localPos, current.localRotation, localScale);
                propWorld = parentPropagatingWorld * localMat;
                if (hasObliqueRot)
                {
                    Matrix4x4 rMat = Matrix4x4.Rotate(obliqueRot);
                    Matrix4x4 rInv = Matrix4x4.Rotate(Quaternion.Inverse(obliqueRot));
                    skinWorld = propWorld * (rMat * Matrix4x4.Scale(isolatedScale) * rInv);
                }
                else
                {
                    skinWorld = propWorld * Matrix4x4.Scale(isolatedScale);
                }
            }

            propagatingWorld[current] = propWorld;
            postWorld[current] = skinWorld;

            for (int i = 0; i < current.childCount; i++)
            {
                BuildHierarchyMatrices(current.GetChild(i), propWorld, false, targetByBone, preWorld, propagatingWorld, postWorld);
            }
        }

        private static void ShiftSubtreeMatrices(Transform current, Matrix4x4 worldShift, Dictionary<Transform, Matrix4x4> matrices)
        {
            if (current == null) return;
            if (matrices.TryGetValue(current, out Matrix4x4 m))
                matrices[current] = worldShift * m;
            for (int i = 0; i < current.childCount; i++)
                ShiftSubtreeMatrices(current.GetChild(i), worldShift, matrices);
        }

        internal static Transform FindFloorShiftPivot(GameObject avatarRoot, BodyBoneMap map)
        {
            if (avatarRoot == null || map == null) return null;
            if (map.Hips != null)
            {
                // MA's FloorAdjusterPass moves the hips and nothing beside them.
                if (map.Hips.parent != null && map.Hips.parent != avatarRoot.transform
                    && BodyStudioMenuIntegrator.MAType("ModularAvatarFloorAdjuster") == null)
                    return map.Hips.parent;
                return map.Hips;
            }
            return null;
        }

        /// <summary>
        /// Measures the lowest foot/shoe world Y across Foot/Toes bones and skinned mesh vertices weighted to Foot/Toes.
        /// Accounts for active BlendShapes on high-heel/foot meshes without allocating temporary Mesh objects.
        /// </summary>
        public static float MeasureFootReferenceY(
            GameObject avatarRoot,
            BodyBoneMap map,
            Dictionary<Transform, Matrix4x4> boneWorldMatrices,
            Dictionary<Transform, Matrix4x4> scaleAdjusterSkins = null)
        {
            return MeasureFootReferenceY(avatarRoot, map, boneWorldMatrices, scaleAdjusterSkins, null);
        }

        internal static float MeasureFootReferenceY(
            GameObject avatarRoot,
            BodyBoneMap map,
            Dictionary<Transform, Matrix4x4> boneWorldMatrices,
            Dictionary<Transform, Matrix4x4> scaleAdjusterSkins,
            MaFeet mergedFeet)
        {
            if (avatarRoot == null || boneWorldMatrices == null) return 0f;
            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);

            var footBones = new HashSet<Transform>();
            if (map.LeftFoot != null) CollectFootSubBones(map.LeftFoot, footBones);
            if (map.RightFoot != null) CollectFootSubBones(map.RightFoot, footBones);
            if (map.LeftToes != null) CollectFootSubBones(map.LeftToes, footBones);
            if (map.RightToes != null) CollectFootSubBones(map.RightToes, footBones);
            if (mergedFeet != null) footBones.UnionWith(mergedFeet.Attached);

            // A floor marker below a foot is a user setting, not the sole of a shoe.
            // Keep actual foot/toe bones and all skinned geometry in the measurement.
            Type floorType = BodyStudioMenuIntegrator.MAType("ModularAvatarFloorAdjuster");
            float minY = float.PositiveInfinity;
            foreach (Transform fb in footBones)
            {
                if (fb != null && boneWorldMatrices.TryGetValue(fb, out Matrix4x4 m))
                {
                    if (floorType != null && fb != map.LeftFoot && fb != map.RightFoot
                        && fb != map.LeftToes && fb != map.RightToes && fb.GetComponent(floorType) != null) continue;
                    float y = m.GetColumn(3).y;
                    if (y < minY) minY = y;
                }
            }

            if (mergedFeet != null) footBones.UnionWith(mergedFeet.Merged);

            if (footBones.Count > 0)
            {
                GetCachedVisemeInfo(avatarRoot, map, out SkinnedMeshRenderer visemeSmr, out bool visemeIsUnifiedBody);

                foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null) continue;
                    if (IsEditorOnly(smr.transform, avatarRoot.transform)) continue;
                    if (ShouldSkipForReferenceMeasurement(smr, visemeSmr, visemeIsUnifiedBody)) continue;

                    Transform[] bones = smr.bones;
                    if (bones == null || bones.Length == 0) continue;

                    bool hasFootBone = false;
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (bones[b] != null && footBones.Contains(bones[b]))
                        {
                            hasFootBone = true;
                            break;
                        }
                    }
                    if (!hasFootBone) continue;

                    float meshMinY = EvaluateSkinnedFootMinY(smr, bones, footBones, boneWorldMatrices, scaleAdjusterSkins);
                    if (meshMinY < minY) minY = meshMinY;
                }
            }

            return float.IsPositiveInfinity(minY) ? avatarRoot.transform.position.y : minY;
        }

        private static void CollectFootSubBones(Transform root, HashSet<Transform> set)
        {
            if (root == null || !set.Add(root)) return;
            foreach (Transform c in ChildBones(root))
            {
                if (c != null && !HasExcludedToken(c.name))
                    CollectFootSubBones(c, set);
            }
        }

        private static bool ShouldSkipForReferenceMeasurement(
            SkinnedMeshRenderer smr,
            SkinnedMeshRenderer visemeSmr,
            bool visemeIsUnifiedBody)
        {
            if (smr.name == "lilMCR_EyeAOGuard_Lid") return true;
            foreach (Component comp in smr.GetComponents<Component>())
            {
                if (comp != null && comp.GetType().Name == "MacaronHair") return true;
            }
            if (visemeSmr != null && ReferenceEquals(visemeSmr, smr))
                return !visemeIsUnifiedBody;
            return false;
        }

        internal static SkinnedMeshRenderer FindVisemeSkinnedMesh(GameObject avatarRoot)
        {
            if (avatarRoot == null) return null;
            const System.Reflection.BindingFlags bf =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

            foreach (Component comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                Type t = comp.GetType();
                var f = t.GetField("VisemeSkinnedMesh", bf);
                if (f != null && f.GetValue(comp) is SkinnedMeshRenderer fSmr) return fSmr;

                var p = t.GetProperty("VisemeSkinnedMesh", bf);
                if (p != null && p.CanRead && p.GetValue(comp, null) is SkinnedMeshRenderer pSmr) return pSmr;
            }
            return null;
        }

        internal static Transform UnwrapVirtualScaleBone(Transform bone)
        {
            while (bone != null && bone.parent != null && IsVirtualScaleTransformName(bone.name))
                bone = bone.parent;
            return bone;
        }

        private static bool IsVirtualScaleTransformName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name == "ScaleProxy"
                || name.Contains("ScaleProxy")
                || name.Contains("ScaleAdjuster")
                || name.EndsWith("_BodyStudioScale", StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns true when the given VisemeSkinnedMesh is a unified Body+Face mesh (e.g. VRoid or merged BOOTH body)
        /// with active vertex weights on non-head humanoid torso, hips, limb, or foot bones, rather than a pure head/face mesh.
        /// Degrades safely to false on avatars without a valid Humanoid Animator.
        /// </summary>
        public static bool IsUnifiedBodyVisemeMesh(GameObject avatarRoot, SkinnedMeshRenderer smr)
        {
            return IsUnifiedBodyVisemeMesh(avatarRoot, smr, null);
        }

        internal static bool IsUnifiedBodyVisemeMesh(GameObject avatarRoot, SkinnedMeshRenderer smr, BodyBoneMap map)
        {
            if (avatarRoot == null || smr == null) return false;
            Mesh mesh = smr.sharedMesh;
            if (mesh == null || mesh.vertexCount == 0) return false;

            Transform[] bones = smr.bones;
            if (bones == null || bones.Length == 0) return false;

            if (map == null || map.AvatarRoot != avatarRoot)
                map = Resolve(avatarRoot);
            if (map == null || !map.IsHumanoid)
                return false;

            var coreBodyBones = new HashSet<Transform>();
            var strongLowerOrLimbBones = new HashSet<Transform>();
            CollectNonHeadBodyBones(map, coreBodyBones, strongLowerOrLimbBones);
            if (coreBodyBones.Count == 0)
                return false;

            int boneLen = bones.Length;
            var unwrappedCoreBone = new Transform[boneLen];
            var isStrongBoneIdx = new bool[boneLen];
            var matchedCoreBones = new HashSet<Transform>();
            bool hasAnyCoreBone = false;

            for (int i = 0; i < boneLen; i++)
            {
                Transform b = UnwrapVirtualScaleBone(bones[i]);
                if (b == null) continue;
                if (coreBodyBones.Contains(b))
                {
                    unwrappedCoreBone[i] = b;
                    hasAnyCoreBone = true;
                    matchedCoreBones.Add(b);
                    if (strongLowerOrLimbBones.Contains(b))
                        isStrongBoneIdx[i] = true;
                }
            }

            if (!hasAnyCoreBone)
                return false;

            // Inspect per-vertex bone weights so a pure Face mesh exported with the full armature in smr.bones
            // is not misclassified as a unified Body+Face mesh.
            if (mesh.isReadable)
            {
                var bonesPerVert = mesh.GetBonesPerVertex();
                var allWeights = mesh.GetAllBoneWeights();
                if (bonesPerVert.Length > 0 && allWeights.Length > 0)
                {
                    int vertCount = Mathf.Min(mesh.vertexCount, bonesPerVert.Length);
                    var activeCoreBones = new HashSet<Transform>();
                    int coreWeightedVerts = 0;
                    int strongWeightedVerts = 0;
                    int offset = 0;

                    for (int v = 0; v < vertCount; v++)
                    {
                        int count = bonesPerVert[v];
                        float coreWeightSum = 0f;
                        float strongWeightSum = 0f;

                        for (int k = 0; k < count; k++)
                        {
                            int idx = offset + k;
                            if (idx >= allWeights.Length) break;
                            BoneWeight1 bw = allWeights[idx];
                            int bi = bw.boneIndex;
                            if (bi >= 0 && bi < boneLen && bw.weight > 0.05f && unwrappedCoreBone[bi] != null)
                            {
                                coreWeightSum += bw.weight;
                                if (bw.weight > 0.15f)
                                    activeCoreBones.Add(unwrappedCoreBone[bi]);
                                if (isStrongBoneIdx[bi])
                                    strongWeightSum += bw.weight;
                            }
                        }

                        if (coreWeightSum > 0.25f)
                            coreWeightedVerts++;
                        if (strongWeightSum > 0.25f)
                            strongWeightedVerts++;

                        offset += count;
                    }

                    if (coreWeightedVerts == 0)
                        return false;

                    float coreFraction = (float)coreWeightedVerts / vertCount;
                    if (strongWeightedVerts > 0 && (activeCoreBones.Count >= 2 || coreFraction >= 0.10f || strongWeightedVerts >= 16))
                        return true;
                    if (activeCoreBones.Count >= 2 && coreFraction >= 0.05f)
                        return true;
                    return false;
                }
            }

            // Fallback when the mesh is not readable: require multiple non-head body bones in smr.bones
            // and world bounds extending down into the torso/hips region below the head.
            if (matchedCoreBones.Count >= 3 && map.Head != null && map.Hips != null)
            {
                float headY = map.Head.position.y;
                float hipsY = map.Hips.position.y;
                if (headY > hipsY + 0.10f)
                {
                    Bounds bounds = smr.bounds;
                    if (bounds.size.sqrMagnitude > 1e-6f && bounds.min.y <= hipsY + (headY - hipsY) * 0.25f)
                        return true;
                }
            }

            return false;
        }

        private static void CollectNonHeadBodyBones(
            BodyBoneMap map,
            HashSet<Transform> coreBodyBones,
            HashSet<Transform> strongLowerOrLimbBones)
        {
            Transform[] strongBones =
            {
                map.Hips, map.Spine,
                map.LeftUpperLeg, map.LeftLowerLeg, map.LeftFoot, map.LeftToes,
                map.RightUpperLeg, map.RightLowerLeg, map.RightFoot, map.RightToes,
                map.LeftShoulder, map.LeftUpperArm, map.LeftLowerArm, map.LeftHand,
                map.RightShoulder, map.RightUpperArm, map.RightLowerArm, map.RightHand,
            };
            for (int i = 0; i < strongBones.Length; i++)
            {
                Transform b = strongBones[i];
                if (b != null)
                {
                    coreBodyBones.Add(b);
                    strongLowerOrLimbBones.Add(b);
                }
            }

            if (map.LeftFingers != null)
            {
                for (int i = 0; i < map.LeftFingers.Count; i++)
                {
                    Transform b = map.LeftFingers[i];
                    if (b != null) { coreBodyBones.Add(b); strongLowerOrLimbBones.Add(b); }
                }
            }
            if (map.RightFingers != null)
            {
                for (int i = 0; i < map.RightFingers.Count; i++)
                {
                    Transform b = map.RightFingers[i];
                    if (b != null) { coreBodyBones.Add(b); strongLowerOrLimbBones.Add(b); }
                }
            }
            if (map.LeftHipAuxBones != null)
            {
                for (int i = 0; i < map.LeftHipAuxBones.Count; i++)
                {
                    Transform b = map.LeftHipAuxBones[i];
                    if (b != null) { coreBodyBones.Add(b); strongLowerOrLimbBones.Add(b); }
                }
            }
            if (map.RightHipAuxBones != null)
            {
                for (int i = 0; i < map.RightHipAuxBones.Count; i++)
                {
                    Transform b = map.RightHipAuxBones[i];
                    if (b != null) { coreBodyBones.Add(b); strongLowerOrLimbBones.Add(b); }
                }
            }

            // Chest / UpperChest / Breast bones are core body bones, kept separate from strongLowerOrLimbBones
            // so a pure Face mesh with a minor neck-collar weight overlap on UpperChest stays excluded.
            if (map.Chest != null) coreBodyBones.Add(map.Chest);
            if (map.UpperChest != null) coreBodyBones.Add(map.UpperChest);
            if (map.LeftBreastChain != null)
            {
                for (int i = 0; i < map.LeftBreastChain.Count; i++)
                {
                    if (map.LeftBreastChain[i] != null) coreBodyBones.Add(map.LeftBreastChain[i]);
                }
            }
            if (map.RightBreastChain != null)
            {
                for (int i = 0; i < map.RightBreastChain.Count; i++)
                {
                    if (map.RightBreastChain[i] != null) coreBodyBones.Add(map.RightBreastChain[i]);
                }
            }
        }

        private static void GetCachedVisemeInfo(
            GameObject avatarRoot,
            BodyBoneMap map,
            out SkinnedMeshRenderer visemeSmr,
            out bool visemeIsUnifiedBody)
        {
            int id = avatarRoot.GetInstanceID();
            int tfCount = GetAvatarCacheToken(avatarRoot);
            if (s_visemeCache.TryGetValue(id, out VisemeCacheEntry cached) && cached.TransformCount == tfCount)
            {
                int curMeshId = (cached.Smr != null && cached.Smr.sharedMesh != null) ? cached.Smr.sharedMesh.GetInstanceID() : 0;
                if (cached.MeshId == curMeshId)
                {
                    visemeSmr = cached.Smr;
                    visemeIsUnifiedBody = cached.IsUnifiedBody;
                    return;
                }
            }

            visemeSmr = FindVisemeSkinnedMesh(avatarRoot);
            visemeIsUnifiedBody = visemeSmr != null && IsUnifiedBodyVisemeMesh(avatarRoot, visemeSmr, map);
            s_visemeCache[id] = new VisemeCacheEntry
            {
                TransformCount = tfCount,
                Smr = visemeSmr,
                MeshId = (visemeSmr != null && visemeSmr.sharedMesh != null) ? visemeSmr.sharedMesh.GetInstanceID() : 0,
                IsUnifiedBody = visemeIsUnifiedBody,
            };
        }

        private static int ComputeActiveBlendShapeHash(SkinnedMeshRenderer smr, Mesh mesh)
        {
            int shapeCount = mesh.blendShapeCount;
            if (shapeCount == 0) return 0;
            unchecked
            {
                int h = 17;
                for (int s = 0; s < shapeCount; s++)
                {
                    float w = smr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(w) <= 1e-3f) continue;
                    h = (h * 31 ^ s) * 31 ^ Mathf.RoundToInt(w * 100f);
                }
                return h;
            }
        }

        private static FootVertCacheEntry GetOrBuildFootVertCache(
            SkinnedMeshRenderer smr,
            Mesh mesh,
            Transform[] bones,
            HashSet<Transform> footBones)
        {
            int bsHash = ComputeActiveBlendShapeHash(smr, mesh);
            int footHash = 17;
            int boneLen = Mathf.Min(bones.Length, mesh.bindposeCount);
            unchecked
            {
                for (int i = 0; i < boneLen; i++)
                {
                    Transform b = bones[i];
                    if (b != null && footBones.Contains(b))
                        footHash = footHash * 31 ^ b.GetInstanceID() ^ i;
                }
            }

            long key = ((long)(uint)smr.GetInstanceID() << 32) | (uint)mesh.GetInstanceID();
            if (s_footVertCache.TryGetValue(key, out FootVertCacheEntry cached)
                && cached.VertexCount == mesh.vertexCount
                && cached.BlendShapeHash == bsHash
                && cached.FootBonesHash == footHash
                && cached.BoneLen == boneLen)
            {
                return cached;
            }

            Matrix4x4[] bindposes = mesh.bindposes;
            var isFootBoneIdx = new bool[boneLen];
            for (int i = 0; i < boneLen; i++)
            {
                Transform b = bones[i];
                if (b != null && footBones.Contains(b))
                    isFootBoneIdx[i] = true;
            }

            int vertCount = mesh.vertexCount;
            Vector3[] verts = mesh.vertices;
            int shapeCount = mesh.blendShapeCount;
            if (shapeCount > 0)
            {
                Vector3[] dv0 = null, dv1 = null;
                for (int s = 0; s < shapeCount; s++)
                {
                    float weight = smr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(weight) <= 1e-3f) continue;
                    int frameCount = mesh.GetBlendShapeFrameCount(s);
                    if (frameCount <= 0) continue;
                    if (dv0 == null) dv0 = new Vector3[vertCount];

                    if (frameCount == 1)
                    {
                        float fw = mesh.GetBlendShapeFrameWeight(s, 0);
                        if (Mathf.Abs(fw) < 1e-6f) continue;
                        float factor = weight / fw;
                        mesh.GetBlendShapeFrameVertices(s, 0, dv0, null, null);
                        for (int v = 0; v < vertCount; v++)
                            verts[v] += dv0[v] * factor;
                        continue;
                    }

                    int upper = 0;
                    while (upper < frameCount && mesh.GetBlendShapeFrameWeight(s, upper) < weight)
                        upper++;

                    if (upper == 0)
                    {
                        float fw = mesh.GetBlendShapeFrameWeight(s, 0);
                        if (Mathf.Abs(fw) < 1e-6f) continue;
                        float factor = weight / fw;
                        mesh.GetBlendShapeFrameVertices(s, 0, dv0, null, null);
                        for (int v = 0; v < vertCount; v++)
                            verts[v] += dv0[v] * factor;
                    }
                    else if (upper >= frameCount)
                    {
                        float fw = mesh.GetBlendShapeFrameWeight(s, frameCount - 1);
                        if (Mathf.Abs(fw) < 1e-6f) continue;
                        float factor = weight / fw;
                        mesh.GetBlendShapeFrameVertices(s, frameCount - 1, dv0, null, null);
                        for (int v = 0; v < vertCount; v++)
                            verts[v] += dv0[v] * factor;
                    }
                    else
                    {
                        if (dv1 == null) dv1 = new Vector3[vertCount];
                        float w0 = mesh.GetBlendShapeFrameWeight(s, upper - 1);
                        float w1 = mesh.GetBlendShapeFrameWeight(s, upper);
                        float span = w1 - w0;
                        float t = Mathf.Abs(span) > 1e-6f ? (weight - w0) / span : 1f;
                        mesh.GetBlendShapeFrameVertices(s, upper - 1, dv0, null, null);
                        mesh.GetBlendShapeFrameVertices(s, upper, dv1, null, null);
                        for (int v = 0; v < vertCount; v++)
                            verts[v] += Vector3.LerpUnclamped(dv0[v], dv1[v], t);
                    }
                }
            }

            var posList = new List<Vector3>(256);
            var offsetList = new List<int>(256);
            var countList = new List<int>(256);
            var idxList = new List<int>(1024);
            var wtList = new List<float>(1024);

            var bonesPerVert = mesh.GetBonesPerVertex();
            var allWeights = mesh.GetAllBoneWeights();
            int offset = 0;
            for (int v = 0; v < vertCount && v < bonesPerVert.Length; v++)
            {
                int count = bonesPerVert[v];
                float footWeightSum = 0f;
                for (int k = 0; k < count; k++)
                {
                    BoneWeight1 bw = allWeights[offset + k];
                    if (bw.boneIndex >= 0 && bw.boneIndex < boneLen && isFootBoneIdx[bw.boneIndex])
                        footWeightSum += bw.weight;
                }

                if (footWeightSum > 0.25f)
                {
                    posList.Add(verts[v]);
                    offsetList.Add(idxList.Count);
                    int added = 0;
                    for (int k = 0; k < count; k++)
                    {
                        BoneWeight1 bw = allWeights[offset + k];
                        if (bw.boneIndex < 0 || bw.boneIndex >= boneLen || bw.weight <= 0f) continue;
                        idxList.Add(bw.boneIndex);
                        wtList.Add(bw.weight);
                        added++;
                    }
                    countList.Add(added);
                }
                offset += count;
            }

            var entry = new FootVertCacheEntry
            {
                VertexCount = vertCount,
                BlendShapeHash = bsHash,
                FootBonesHash = footHash,
                BoneLen = boneLen,
                Bindposes = bindposes,
                Positions = posList.ToArray(),
                Offsets = offsetList.ToArray(),
                Counts = countList.ToArray(),
                BoneIndices = idxList.ToArray(),
                Weights = wtList.ToArray(),
            };
            s_footVertCache[key] = entry;
            return entry;
        }

        private static float EvaluateSkinnedFootMinY(
            SkinnedMeshRenderer smr,
            Transform[] bones,
            HashSet<Transform> footBones,
            Dictionary<Transform, Matrix4x4> boneWorldMatrices,
            Dictionary<Transform, Matrix4x4> scaleAdjusterSkins)
        {
            Mesh mesh = smr.sharedMesh;
            if (!mesh.isReadable) return float.PositiveInfinity;
            int vertCount = mesh.vertexCount;
            if (vertCount == 0) return float.PositiveInfinity;

            FootVertCacheEntry cache = GetOrBuildFootVertCache(smr, mesh, bones, footBones);
            int footVertCount = cache.Positions.Length;
            if (footVertCount == 0 || cache.BoneLen == 0) return float.PositiveInfinity;

            int boneLen = cache.BoneLen;
            var skinMats = new Matrix4x4[boneLen];
            for (int i = 0; i < boneLen; i++)
            {
                Transform b = bones[i];
                if (b != null)
                {
                    if (scaleAdjusterSkins == null || !scaleAdjusterSkins.TryGetValue(b, out Matrix4x4 w))
                        w = boneWorldMatrices.TryGetValue(b, out Matrix4x4 bm) ? bm : b.localToWorldMatrix;
                    skinMats[i] = w * cache.Bindposes[i];
                }
                else
                {
                    skinMats[i] = Matrix4x4.identity;
                }
            }

            float minY = float.PositiveInfinity;
            Vector3[] positions = cache.Positions;
            int[] offsets = cache.Offsets;
            int[] counts = cache.Counts;
            int[] boneIndices = cache.BoneIndices;
            float[] weights = cache.Weights;
            for (int i = 0; i < footVertCount; i++)
            {
                Vector3 p = positions[i];
                int start = offsets[i];
                int count = counts[i];
                float wy = 0f;
                for (int k = 0; k < count; k++)
                {
                    Matrix4x4 sm = skinMats[boneIndices[start + k]];
                    wy += (sm.m10 * p.x + sm.m11 * p.y + sm.m12 * p.z + sm.m13) * weights[start + k];
                }
                if (wy < minY) minY = wy;
            }

            return minY;
        }

        public static BodyEstimatedMetrics EstimateMetrics(GameObject avatarRoot, BodyBoneMap map, MacaronBodyStudio studio)
        {
            BodyMainParams main = studio != null ? studio.main : BodyMainParams.Default();
            BodyFineParams fine = studio != null ? studio.fine : BodyFineParams.Default();
            BodyProtectionSettings prot = studio != null && studio.protection != null
                ? studio.protection
                : BodyProtectionSettings.Default();
            return EstimateMetrics(avatarRoot, map, in main, in fine, in prot);
        }

        public static BodyEstimatedMetrics EstimateMetrics(
            GameObject avatarRoot,
            BodyBoneMap map,
            in BodyMainParams main,
            in BodyFineParams fine,
            in BodyProtectionSettings protection)
        {
            var metrics = new BodyEstimatedMetrics { IsValid = false };
            if (avatarRoot == null) return metrics;
            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);
            if (!map.IsHumanoid || map.Head == null || (map.LeftFoot == null && map.RightFoot == null))
                return metrics;

            // Measure pre and post without floor shift so height delta reflects actual height change
            var noFloor = new BodyProtectionSettings { floorProtection = false };
            ComputePrePostBoneMatricesInternal(avatarRoot, map, in main, in fine, in noFloor,
                out Dictionary<Transform, Matrix4x4> preWorld,
                out Dictionary<Transform, Matrix4x4> postWorld,
                out float footYPre,
                out float footYPost);

            HeadVisualBounds headBounds = MeasureHeadVisualBounds(avatarRoot, map);
            Matrix4x4 headPreMat = preWorld.TryGetValue(map.Head, out Matrix4x4 mPre) ? mPre : map.Head.localToWorldMatrix;
            Matrix4x4 headPostMat = postWorld.TryGetValue(map.Head, out Matrix4x4 mPost) ? mPost : map.Head.localToWorldMatrix;

            float headTopYPre = headPreMat.MultiplyPoint3x4(headBounds.VisualTopLocalToHead).y;
            float headTopYPost = headPostMat.MultiplyPoint3x4(headBounds.VisualTopLocalToHead).y;

            float origH = Mathf.Max(0.20f, headTopYPre - footYPre);
            float defH = Mathf.Max(0.20f, headTopYPost - footYPost);

            float chinYPre = headPreMat.MultiplyPoint3x4(headBounds.ChinLocalToHead).y;
            float chinYPost = headPostMat.MultiplyPoint3x4(headBounds.ChinLocalToHead).y;

            float headHPre = Mathf.Max(0.05f, headTopYPre - chinYPre);
            float headHPost = Mathf.Max(0.05f, headTopYPost - chinYPost);

            Transform legTopRef = map.Hips ?? map.LeftUpperLeg ?? map.RightUpperLeg;
            float legTopPre = legTopRef != null ? GetPos(preWorld, legTopRef).y : footYPre + origH * 0.5f;
            float legTopPost = legTopRef != null ? GetPos(postWorld, legTopRef).y : footYPost + defH * 0.5f;

            float shoulderPre = (map.LeftUpperArm != null && map.RightUpperArm != null)
                ? Vector3.Distance(GetPos(preWorld, map.LeftUpperArm), GetPos(preWorld, map.RightUpperArm))
                : 0f;
            float shoulderPost = (map.LeftUpperArm != null && map.RightUpperArm != null)
                ? Vector3.Distance(GetPos(postWorld, map.LeftUpperArm), GetPos(postWorld, map.RightUpperArm))
                : 0f;

            metrics.OriginalHeightMeters = origH;
            metrics.DeformedHeightMeters = defH;
            metrics.OriginalHeadRatio = origH / headHPre;
            metrics.DeformedHeadRatio = defH / headHPost;
            metrics.OriginalLegRatio = Mathf.Clamp01((legTopPre - footYPre) / origH);
            metrics.DeformedLegRatio = Mathf.Clamp01((legTopPost - footYPost) / defH);
            metrics.ShoulderWidthDeltaMeters = shoulderPost - shoulderPre;
            metrics.IsValid = true;
            return metrics;
        }

        /// <summary>
        /// Measures the avatar's baseline anthropometric dimensions (skeleton height, head/limb ratios,
        /// shoulder span, and trimmed waist/hip/thigh mesh widths) with per-avatar caching.
        /// </summary>
        public static BodyBaselineProfile MeasureBaselineProfile(GameObject avatarRoot, BodyBoneMap map = null)
        {
            var profile = new BodyBaselineProfile { IsValid = false };
            if (avatarRoot == null) return profile;

            int id = avatarRoot.GetInstanceID();
            int tfCount = GetAvatarCacheToken(avatarRoot);
            if (s_baselineCache.TryGetValue(id, out var cached) && cached.tfCount == tfCount && cached.profile.IsValid)
                return cached.profile;

            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);
            if (!map.IsHumanoid || map.Head == null || (map.LeftFoot == null && map.RightFoot == null))
                return profile;

            BodyMainParams defMain = BodyMainParams.Default();
            BodyFineParams defFine = BodyFineParams.Default();
            var noFloor = new BodyProtectionSettings { floorProtection = false };

            ComputePrePostBoneMatricesInternal(
                avatarRoot,
                map,
                in defMain,
                in defFine,
                in noFloor,
                out Dictionary<Transform, Matrix4x4> preWorld,
                out _,
                out float footYPre,
                out _);

            BodyEstimatedMetrics baseMetrics = EstimateMetrics(avatarRoot, map, in defMain, in defFine, in noFloor);
            if (!baseMetrics.IsValid || baseMetrics.OriginalHeightMeters < 0.25f)
                return profile;

            float height = baseMetrics.OriginalHeightMeters;
            float headRatio = Mathf.Max(1.0f, baseMetrics.OriginalHeadRatio);
            float legRatio = Mathf.Clamp(baseMetrics.OriginalLegRatio, 0.20f, 0.75f);

            float hipsY = map.Hips != null ? GetPos(preWorld, map.Hips).y : footYPre + legRatio * height;
            float neckY = map.Neck != null ? GetPos(preWorld, map.Neck).y : GetPos(preWorld, map.Head).y - 0.05f;
            float torsoLen = Mathf.Max(height * 0.14f, neckY - hipsY);

            float shoulderSpan = (map.LeftUpperArm != null && map.RightUpperArm != null)
                ? Vector3.Distance(GetPos(preWorld, map.LeftUpperArm), GetPos(preWorld, map.RightUpperArm))
                : height * 0.21f;

            float armLenL = MeasureArmChainLength(preWorld, map.LeftUpperArm, map.LeftLowerArm, map.LeftHand);
            float armLenR = MeasureArmChainLength(preWorld, map.RightUpperArm, map.RightLowerArm, map.RightHand);
            float armLen = (armLenL > 0f && armLenR > 0f) ? 0.5f * (armLenL + armLenR) : Mathf.Max(armLenL, armLenR);

            profile.IsValid = true;
            profile.HeightMeters = height;
            profile.HeadHeightMeters = height / headRatio;
            profile.HeadRatio = headRatio;
            profile.LegLengthMeters = legRatio * height;
            profile.LegRatio = legRatio;
            profile.TorsoLengthMeters = torsoLen;
            profile.TorsoRatio = torsoLen / height;
            profile.ArmLengthMeters = armLen;
            profile.ShoulderSpanMeters = shoulderSpan;
            profile.ShoulderToHeightRatio = shoulderSpan / height;

            MeasureBodyMeshWidths(avatarRoot, map, preWorld, height, hipsY, torsoLen, shoulderSpan, ref profile);

            s_baselineCache[id] = (tfCount, profile);
            return profile;
        }

        private static float MeasureArmChainLength(
            Dictionary<Transform, Matrix4x4> worldMats,
            Transform upper,
            Transform lower,
            Transform hand)
        {
            if (upper == null || lower == null) return 0f;
            float len = Vector3.Distance(GetPos(worldMats, upper), GetPos(worldMats, lower));
            if (hand != null) len += Vector3.Distance(GetPos(worldMats, lower), GetPos(worldMats, hand));
            return len;
        }

        private static void MeasureBodyMeshWidths(
            GameObject avatarRoot,
            BodyBoneMap map,
            Dictionary<Transform, Matrix4x4> preWorld,
            float height,
            float hipsY,
            float torsoLen,
            float shoulderSpan,
            ref BodyBaselineProfile profile)
        {
            BodyClothingClassification cls = BodyStudioClothingDetector.Detect(avatarRoot, (BodyClothSettings)null, false);
            List<Renderer> bodyRenderers = cls.BodyRenderers;
            if (bodyRenderers == null || bodyRenderers.Count == 0)
            {
                SkinnedMeshRenderer best = null;
                int maxVerts = 0;
                foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null) continue;
                    if (IsEditorOnly(smr.transform, avatarRoot.transform)) continue;
                    if (smr.sharedMesh.vertexCount > maxVerts)
                    {
                        maxVerts = smr.sharedMesh.vertexCount;
                        best = smr;
                    }
                }
                if (best != null) bodyRenderers = new List<Renderer> { best };
            }

            if (bodyRenderers == null || bodyRenderers.Count == 0) return;

            Vector3 fwd = avatarRoot.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd.normalized).normalized;

            float centerX = map.Hips != null ? Vector3.Dot(GetPos(preWorld, map.Hips), right) : Vector3.Dot(avatarRoot.transform.position, right);
            float halfSh = 0.5f * Mathf.Max(0.08f, shoulderSpan);

            float waistMinY = hipsY + 0.25f * torsoLen;
            float waistMaxY = hipsY + 0.62f * torsoLen;
            float hipMinY = hipsY - 0.06f * height;
            float hipMaxY = hipsY + 0.06f * height;

            float midThighY = (map.LeftUpperLeg != null && map.LeftLowerLeg != null)
                ? 0.5f * (GetPos(preWorld, map.LeftUpperLeg).y + GetPos(preWorld, map.LeftLowerLeg).y)
                : (hipsY - 0.18f * height);
            float thighMinY = midThighY - 0.04f * height;
            float thighMaxY = midThighY + 0.04f * height;

            var waistXs = new List<float>(256);
            var hipXs = new List<float>(256);
            var thighLeftXs = new List<float>(128);
            var thighRightXs = new List<float>(128);

            for (int rIdx = 0; rIdx < bodyRenderers.Count; rIdx++)
            {
                Renderer r = bodyRenderers[rIdx];
                if (r == null) continue;
                Mesh m = BodyStudioClothingDetector.GetSharedMesh(r);
                if (m == null || m.vertexCount == 0 || !m.isReadable) continue;

                Vector3[] worldPos = BodyStudioMeshEval.EvaluateRestWorldPositions(r, m, true, preWorld, out _);
                int step = Mathf.Max(1, worldPos.Length / 15000);
                for (int i = 0; i < worldPos.Length; i += step)
                {
                    Vector3 p = worldPos[i];
                    float y = p.y;
                    float dx = Vector3.Dot(p, right) - centerX;
                    float absDx = Mathf.Abs(dx);

                    if (y >= waistMinY && y <= waistMaxY && absDx <= halfSh * 0.78f)
                        waistXs.Add(dx);
                    if (y >= hipMinY && y <= hipMaxY && absDx <= halfSh * 0.96f)
                        hipXs.Add(dx);
                    if (y >= thighMinY && y <= thighMaxY && absDx <= halfSh * 0.90f)
                    {
                        if (dx < 0f) thighLeftXs.Add(dx);
                        else thighRightXs.Add(dx);
                    }
                }
            }

            float waistW = ComputeTrimmedSpan(waistXs);
            float hipW = ComputeTrimmedSpan(hipXs);
            float thighLW = ComputeTrimmedSpan(thighLeftXs);
            float thighRW = ComputeTrimmedSpan(thighRightXs);
            float thighW = (thighLW > 0.03f && thighRW > 0.03f) ? 0.5f * (thighLW + thighRW) : Mathf.Max(thighLW, thighRW);

            if (waistW >= 0.06f && hipW >= 0.08f && thighW >= 0.03f)
            {
                profile.HasMeasuredBodyWidths = true;
                profile.WaistWidthMeters = waistW;
                profile.WaistToHeightRatio = waistW / height;
                profile.HipWidthMeters = hipW;
                profile.HipToHeightRatio = hipW / height;
                profile.ThighWidthMeters = thighW;
                profile.ThighToHeightRatio = thighW / height;
            }
        }

        private static float ComputeTrimmedSpan(List<float> vals)
        {
            if (vals == null || vals.Count < 8) return 0f;
            vals.Sort();
            int lo = Mathf.Clamp(Mathf.FloorToInt(vals.Count * 0.05f), 0, vals.Count - 1);
            int hi = Mathf.Clamp(Mathf.FloorToInt(vals.Count * 0.95f), lo, vals.Count - 1);
            return Mathf.Max(0f, vals[hi] - vals[lo]);
        }

        /// <summary>
        /// Solves an adaptive preset (head-to-body ratio or anime archetype) from the avatar's measured
        /// baseline dimensions so wildly different base models converge cleanly to target proportions.
        /// </summary>
        public static BodyStudioPresetData SolveAdaptivePreset(
            GameObject avatarRoot,
            BodyBoneMap map,
            BodyStudioPresetData template)
        {
            if (template == null) return null;
            BodyStudioPresetData solved = template.Clone();
            BodyTargetProfile t = template.targets;
            if (!t.useAdaptiveTargets && template.targetHeadRatio <= 0.1f) return solved;
            if (avatarRoot == null) return solved;

            if (map == null || map.AvatarRoot != avatarRoot) map = Resolve(avatarRoot);
            BodyBaselineProfile bp = MeasureBaselineProfile(avatarRoot, map);
            if (!bp.IsValid) return solved;

            float targetHeadR = t.targetHeadRatio > 0.1f ? t.targetHeadRatio : template.targetHeadRatio;
            if (targetHeadR <= 0.1f) targetHeadR = bp.HeadRatio;

            float kRatio = Mathf.Clamp(targetHeadR / Mathf.Max(1.0f, bp.HeadRatio), 0.35f, 2.25f);
            float logK = Mathf.Clamp(Mathf.Log(kRatio), -0.85f, 0.85f);

            BodyMainParams m = template.main;
            BodyFineParams f = template.fine;
            BodyProtectionSettings defProt = BodyProtectionSettings.Default();

            // 1. Limb & torso ratios relative to avatar's own baseline leg ratio
            float legMult;
            if (t.targetLegRatio > 0.1f && bp.LegRatio > 0.15f)
            {
                float ratioRatio = t.targetLegRatio / bp.LegRatio;
                legMult = Mathf.Clamp(Mathf.Pow(ratioRatio, 0.92f), 0.65f, 1.42f);
            }
            else
            {
                legMult = Mathf.Clamp(Mathf.Pow(kRatio, 0.30f), 0.65f, 1.38f);
            }

            float torsoMult = Mathf.Clamp(1.0f + (1.0f - legMult) * 0.18f + (kRatio - 1.0f) * 0.08f, 0.78f, 1.24f);
            float armMult = Mathf.Clamp(0.62f * legMult + 0.38f * torsoMult, 0.72f, 1.34f);

            m.legLength = SymmetricFloat.Create(legMult);
            m.torsoLength = torsoMult;
            m.armLength = SymmetricFloat.Create(armMult);
            m.neckLength = Mathf.Clamp(Mathf.Pow(kRatio, 0.12f), 0.84f, 1.18f);

            // 2. Shoulder span delta calibrated against baseline shoulder-to-height ratio
            if (t.targetShoulderToHeight > 0.05f && bp.ShoulderToHeightRatio > 0.05f)
            {
                float spanDelta = (t.targetShoulderToHeight - bp.ShoulderToHeightRatio) * bp.HeightMeters;
                m.shoulderWidth = SymmetricFloat.Create(Mathf.Clamp(spanDelta * 0.5f, -0.055f, 0.055f));
            }
            else if (template.category == BodyStudioPresetCategory.HeadRatio)
            {
                m.shoulderWidth = SymmetricFloat.Create(Mathf.Clamp(logK * 0.012f, -0.015f, 0.015f));
            }

            // 3. Width multipliers calibrated against measured waist, hip, and thigh mesh bands
            if (bp.HasMeasuredBodyWidths)
            {
                if (t.targetWaistToHeight > 0.04f && bp.WaistToHeightRatio > 0.04f)
                {
                    float wMult = Mathf.Clamp(Mathf.Pow(t.targetWaistToHeight / bp.WaistToHeightRatio, 0.82f), 0.72f, 1.35f);
                    float depthRatio = m.torsoWaistDepth / Mathf.Max(0.2f, m.torsoWaistWidth);
                    m.torsoWaistWidth = wMult;
                    m.torsoWaistDepth = Mathf.Clamp(wMult * depthRatio, 0.72f, 1.35f);
                }

                if (t.targetHipToHeight > 0.05f && bp.HipToHeightRatio > 0.05f)
                {
                    float hMult = Mathf.Clamp(Mathf.Pow(t.targetHipToHeight / bp.HipToHeightRatio, 0.82f), 0.74f, 1.38f);
                    float depthRatio = m.hipDepth / Mathf.Max(0.2f, m.hipWidth);
                    m.hipWidth = hMult;
                    m.hipDepth = Mathf.Clamp(hMult * depthRatio, 0.74f, 1.38f);
                }

                if (t.targetThighToHeight > 0.02f && bp.ThighToHeightRatio > 0.02f)
                {
                    float thMult = Mathf.Clamp(Mathf.Pow(t.targetThighToHeight / bp.ThighToHeightRatio, 0.75f), 0.76f, 1.35f);
                    m.thighThickness = SymmetricFloat.Create(thMult);
                }
            }

            if (template.category == BodyStudioPresetCategory.HeadRatio)
            {
                f.handSize = SymmetricFloat.Create(Mathf.Clamp(1f - logK * 0.05f, 0.90f, 1.10f));
                f.footSize = SymmetricFloat.Create(Mathf.Clamp(1f - logK * 0.05f, 0.90f, 1.10f));
            }

            // 4. Binary-search headSize at neutral overallHeight so DeformedHeadRatio hits targetHeadR closely
            m.overallHeight = 1.0f;
            float lo = 0.50f;
            float hi = 1.80f;
            float bestHead = Mathf.Clamp(Mathf.Pow(kRatio, -0.62f), lo, hi);
            float bestErr = float.MaxValue;

            for (int iter = 0; iter < 12; iter++)
            {
                float mid = iter == 0 ? bestHead : 0.5f * (lo + hi);
                m.headSize = mid;
                BodyEstimatedMetrics test = EstimateMetrics(avatarRoot, map, in m, in f, in defProt);
                if (!test.IsValid) break;

                float err = Mathf.Abs(test.DeformedHeadRatio - targetHeadR);
                if (err < bestErr)
                {
                    bestErr = err;
                    bestHead = mid;
                }

                if (test.DeformedHeadRatio > targetHeadR)
                    lo = mid;
                else
                    hi = mid;

                if (err < 0.01f) break;
            }
            m.headSize = bestHead;

            // 5. Solve overallHeight from target real-world meters if specified (archetype presets)
            if (t.targetHeightMeters > 0.30f)
            {
                BodyEstimatedMetrics preH = EstimateMetrics(avatarRoot, map, in m, in f, in defProt);
                if (preH.IsValid && preH.DeformedHeightMeters > 0.20f)
                {
                    m.overallHeight = Mathf.Clamp(t.targetHeightMeters / preH.DeformedHeightMeters, 0.55f, 1.65f);
                }
            }
            else
            {
                m.overallHeight = Mathf.Clamp(Mathf.Pow(kRatio, 0.12f), 0.78f, 1.18f);
            }

            m.Clamp();
            f.Clamp();
            solved.main = m;
            solved.fine = f;
            return solved;
        }

        /// <summary>
        /// Backwards-compatible wrapper that delegates to SolveAdaptivePreset.
        /// </summary>
        public static BodyStudioPresetData SolveAdaptiveHeadRatioPreset(
            GameObject avatarRoot,
            BodyBoneMap map,
            BodyStudioPresetData template)
        {
            return SolveAdaptivePreset(avatarRoot, map, template);
        }

        private static bool ContainsAnyToken(string rawName, string[] tokens)
        {
            if (string.IsNullOrEmpty(rawName) || tokens == null) return false;
            string lowerName = rawName.ToLowerInvariant();
            bool sameLen = rawName.Length == lowerName.Length;
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i];
                if (string.IsNullOrEmpty(tok)) continue;
                bool isAscii = tok[0] < 128;
                if (!isAscii || tok.Length >= 5 || !sameLen)
                {
                    if (lowerName.Contains(tok)) return true;
                    continue;
                }
                int idx = lowerName.IndexOf(tok, StringComparison.Ordinal);
                while (idx >= 0)
                {
                    bool leftBoundary = idx == 0
                        || !char.IsLetter(rawName[idx - 1])
                        || (char.IsLower(rawName[idx - 1]) && char.IsUpper(rawName[idx]));
                    int end = idx + tok.Length;
                    bool rightBoundary = end >= rawName.Length
                        || !char.IsLetter(rawName[end])
                        || (char.IsLower(rawName[end - 1]) && char.IsUpper(rawName[end]));
                    if (!rightBoundary && end < rawName.Length && lowerName[end] == 's')
                    {
                        int afterS = end + 1;
                        rightBoundary = afterS >= rawName.Length
                            || !char.IsLetter(rawName[afterS])
                            || (char.IsLower(rawName[end]) && char.IsUpper(rawName[afterS]));
                    }
                    if (leftBoundary && rightBoundary) return true;
                    idx = lowerName.IndexOf(tok, idx + 1, StringComparison.Ordinal);
                }
            }
            return false;
        }

        private static bool ShouldSkipHeadMeasurementRenderer(Renderer r, Transform mcrContainer, Transform avatarRoot)
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) return true;
            if (mcrContainer != null && r.transform.IsChildOf(mcrContainer)) return true;
            if (string.Equals(r.gameObject.name, "lilMCR_EyeAOGuard_Lid", StringComparison.Ordinal)) return true;
            if (IsEditorOnly(r.transform, avatarRoot)) return true;
            return false;
        }

        private static bool HasMacaronHairComponent(Component comp)
        {
            if (comp == null) return false;
            foreach (Component c in comp.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "MacaronHair") return true;
            }
            return false;
        }

        private static int ComputeHeadRendererSignature(GameObject avatarRoot, BodyBoneMap map)
        {
            unchecked
            {
                int hash = GetAvatarCacheToken(avatarRoot) * 397;
                if (map != null && map.Head != null)
                {
                    Vector3 hs = map.Head.lossyScale;
                    hash = (hash * 31) ^ Mathf.RoundToInt(hs.x * 1000f);
                    hash = (hash * 31) ^ Mathf.RoundToInt(hs.y * 1000f);
                    hash = (hash * 31) ^ Mathf.RoundToInt(hs.z * 1000f);
                    Quaternion hr = map.Head.rotation;
                    hash = (hash * 31) ^ Mathf.RoundToInt(hr.x * 1000f);
                    hash = (hash * 31) ^ Mathf.RoundToInt(hr.y * 1000f);
                    hash = (hash * 31) ^ Mathf.RoundToInt(hr.z * 1000f);
                    hash = (hash * 31) ^ Mathf.RoundToInt(hr.w * 1000f);
                }
                if (map != null && map.Neck != null)
                {
                    Vector3 np = map.Neck.position;
                    hash = (hash * 31) ^ Mathf.RoundToInt(np.x * 1000f);
                    hash = (hash * 31) ^ Mathf.RoundToInt(np.y * 1000f);
                    hash = (hash * 31) ^ Mathf.RoundToInt(np.z * 1000f);
                }
                Transform mcrContainer = liltoon_MCR.MacaronContainer.FindRoot(avatarRoot);
                foreach (SkinnedMeshRenderer smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (ShouldSkipHeadMeasurementRenderer(smr, mcrContainer, avatarRoot.transform) || smr.sharedMesh == null) continue;
                    hash = (hash * 31) ^ smr.GetInstanceID();
                    hash = (hash * 31) ^ smr.sharedMesh.GetInstanceID();
                }
                if (map != null && map.Head != null)
                {
                    foreach (MeshRenderer mr in map.Head.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (ShouldSkipHeadMeasurementRenderer(mr, mcrContainer, avatarRoot.transform)) continue;
                        MeshFilter mf = mr.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        hash = (hash * 31) ^ mr.GetInstanceID();
                        hash = (hash * 31) ^ mf.sharedMesh.GetInstanceID();
                    }
                }
                return hash;
            }
        }

        private static HeadVisualBounds MeasureHeadVisualBounds(GameObject avatarRoot, BodyBoneMap map)
        {
            var result = new HeadVisualBounds { IsValid = false };
            if (avatarRoot == null || map == null || map.Head == null) return result;

            int id = avatarRoot.GetInstanceID();
            int sig = ComputeHeadRendererSignature(avatarRoot, map);
            if (s_headBoundsCache.TryGetValue(id, out var cached) && cached.sig == sig && cached.bounds.IsValid)
                return cached.bounds;

            Transform head = map.Head;
            Vector3 headPos = head.position;
            Vector3 neckPos = map.Neck != null ? map.Neck.position : headPos - Vector3.up * 0.04f;
            float headScaleY = Mathf.Max(0.01f, Mathf.Abs(head.lossyScale.y));
            float rootScaleY = Mathf.Max(0.01f, Mathf.Abs(avatarRoot.transform.lossyScale.y));

            Vector3 fwd = avatarRoot.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            Transform mcrContainer = liltoon_MCR.MacaronContainer.FindRoot(avatarRoot);
            SkinnedMeshRenderer[] allSmrs = avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            // Step A: Measure bald skull top from strongly Head-weighted vertices, and chin from front-face
            // vertices including the Head+Neck blend zone so blended jaw/chin vertices are never dropped.
            var skullYs = new List<float>(512);
            var chinYs = new List<float>(256);
            float centerlineHalfX = 0.09f * rootScaleY;
            for (int s = 0; s < allSmrs.Length; s++)
            {
                SkinnedMeshRenderer smr = allSmrs[s];
                if (ShouldSkipHeadMeasurementRenderer(smr, mcrContainer, avatarRoot.transform) || smr.sharedMesh == null) continue;
                Mesh mesh = smr.sharedMesh;
                if (!mesh.isReadable) continue;

                string rawName = smr.name;
                string nm = rawName.ToLowerInvariant();
                if (HasMacaronHairComponent(smr) || nm.Contains("hair") || nm.Contains("bang") || ContainsAnyToken(rawName, HeadCrownExcludeTokens))
                    continue;

                Transform[] bones = smr.bones;
                int headIdx = -1;
                int neckIdx = -1;
                if (bones != null)
                {
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform unwrapped = UnwrapVirtualScaleBone(bones[bi]);
                        if (headIdx < 0 && unwrapped == head) headIdx = bi;
                        if (neckIdx < 0 && map.Neck != null && unwrapped == map.Neck) neckIdx = bi;
                    }
                }
                if (headIdx < 0) continue;

                Matrix4x4[] bindposes = mesh.bindposes;
                if (bindposes == null || headIdx >= bindposes.Length) continue;

                Matrix4x4 headSkinMat = bones[headIdx].localToWorldMatrix * bindposes[headIdx];
                Matrix4x4 neckSkinMat = (neckIdx >= 0 && neckIdx < bindposes.Length)
                    ? bones[neckIdx].localToWorldMatrix * bindposes[neckIdx]
                    : Matrix4x4.zero;
                Vector3[] verts = mesh.vertices;
                var bpv = mesh.GetBonesPerVertex();
                var weights = mesh.GetAllBoneWeights();
                int offset = 0;
                for (int v = 0; v < verts.Length && v < bpv.Length; v++)
                {
                    int cnt = bpv[v];
                    float hw = 0f;
                    float nw = 0f;
                    for (int k = 0; k < cnt; k++)
                    {
                        BoneWeight1 bw = weights[offset + k];
                        if (bw.boneIndex == headIdx) hw += bw.weight;
                        else if (neckIdx >= 0 && bw.boneIndex == neckIdx) nw += bw.weight;
                    }
                    if (hw > 0.65f)
                    {
                        Vector3 wp = headSkinMat.MultiplyPoint3x4(verts[v]);
                        if (Mathf.Abs(Vector3.Dot(wp - headPos, right)) <= centerlineHalfX)
                        {
                            skullYs.Add(wp.y);
                            if (Vector3.Dot(wp - headPos, fwd) >= -0.02f * headScaleY)
                                chinYs.Add(wp.y);
                        }
                    }
                    else if (hw > 0.25f && (hw + nw) > 0.70f && neckIdx >= 0 && neckIdx < bindposes.Length)
                    {
                        float sumW = hw + nw;
                        Vector3 wp = (headSkinMat.MultiplyPoint3x4(verts[v]) * hw + neckSkinMat.MultiplyPoint3x4(verts[v]) * nw) / sumW;
                        if (Mathf.Abs(Vector3.Dot(wp - headPos, right)) <= centerlineHalfX
                            && Vector3.Dot(wp - headPos, fwd) >= 0f
                            && wp.y >= neckPos.y - 0.025f * headScaleY
                            && wp.y <= headPos.y + 0.03f * headScaleY)
                        {
                            chinYs.Add(wp.y);
                        }
                    }
                    offset += cnt;
                }
            }

            if (skullYs.Count < 20)
            {
                float yMinBound = neckPos.y - 0.02f;
                float yMaxBound = headPos.y + 0.30f * headScaleY;
                for (int s = 0; s < allSmrs.Length; s++)
                {
                    SkinnedMeshRenderer smr = allSmrs[s];
                    if (ShouldSkipHeadMeasurementRenderer(smr, mcrContainer, avatarRoot.transform) || smr.sharedMesh == null || smr.sharedMesh.vertexCount == 0)
                        continue;
                    string rawName = smr.name;
                    string nm = rawName.ToLowerInvariant();
                    if (!(nm.Contains("body") || nm.Contains("face") || nm.Contains("head"))) continue;
                    if (ContainsAnyToken(rawName, HeadCrownExcludeTokens) || nm.Contains("hair") || nm.Contains("bang")) continue;

                    var baked = new Mesh();
                    try
                    {
                        smr.BakeMesh(baked, false);
                        Vector3[] bverts = baked.vertices;
                        Matrix4x4 mTrs = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                        for (int v = 0; v < bverts.Length; v++)
                        {
                            Vector3 wp = mTrs.MultiplyPoint3x4(bverts[v]);
                            if (wp.y < yMinBound || wp.y > yMaxBound) continue;
                            if (Mathf.Abs(Vector3.Dot(wp - headPos, right)) <= centerlineHalfX)
                                skullYs.Add(wp.y);
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(baked);
                    }
                }
            }

            float chinY;
            float skullTopY;
            if (skullYs.Count >= 20)
            {
                skullYs.Sort();
                float rawChin;
                if (chinYs.Count >= 10)
                {
                    chinYs.Sort();
                    rawChin = chinYs[Mathf.Clamp(Mathf.FloorToInt(chinYs.Count * 0.005f), 0, chinYs.Count - 1)];
                }
                else
                {
                    rawChin = skullYs[Mathf.Clamp(Mathf.FloorToInt(skullYs.Count * 0.005f), 0, skullYs.Count - 1)];
                }
                chinY = Mathf.Clamp(rawChin, neckPos.y - 0.03f * headScaleY, headPos.y + 0.03f * headScaleY);
                skullTopY = skullYs[Mathf.Clamp(Mathf.FloorToInt(skullYs.Count * 0.995f), 0, skullYs.Count - 1)];
            }
            else
            {
                chinY = Mathf.Lerp(neckPos.y, headPos.y, 0.30f);
                skullTopY = headPos.y + 0.14f * headScaleY;
            }
            float skullH = Mathf.Max(0.06f, skullTopY - chinY);

            // Step B: Visual hair crown dome via 16-bin X-envelope (captures hair volume while rejecting ahoge & side ears)
            const int binCount = 16;
            float[] binMax = new float[binCount];
            for (int b = 0; b < binCount; b++) binMax[b] = float.NegativeInfinity;

            float halfW = skullH * 0.36f;
            float invSpanW = 1f / Mathf.Max(1e-4f, 2f * halfW);
            float maxZ = skullH * 0.75f;
            float minCapY = skullTopY - skullH * 0.15f;
            float maxCapY = skullTopY + skullH * 0.45f;

            for (int s = 0; s < allSmrs.Length; s++)
            {
                SkinnedMeshRenderer smr = allSmrs[s];
                if (ShouldSkipHeadMeasurementRenderer(smr, mcrContainer, avatarRoot.transform) || smr.sharedMesh == null || smr.sharedMesh.vertexCount == 0)
                    continue;
                if (smr.bounds.max.y < minCapY) continue;

                if (ContainsAnyToken(smr.name, HeadCrownExcludeTokens)) continue;

                var baked = new Mesh();
                try
                {
                    smr.BakeMesh(baked, false);
                    Vector3[] bverts = baked.vertices;
                    Matrix4x4 mTrs = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    for (int v = 0; v < bverts.Length; v++)
                    {
                        Vector3 wp = mTrs.MultiplyPoint3x4(bverts[v]);
                        if (wp.y < minCapY || wp.y > maxCapY) continue;
                        float dx = Vector3.Dot(wp - headPos, right);
                        if (Mathf.Abs(dx) > halfW) continue;
                        float dz = Vector3.Dot(wp - headPos, fwd);
                        if (Mathf.Abs(dz) > maxZ) continue;
                        int bi = Mathf.Clamp(Mathf.FloorToInt((dx + halfW) * invSpanW * binCount), 0, binCount - 1);
                        if (wp.y > binMax[bi]) binMax[bi] = wp.y;
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(baked);
                }
            }

            foreach (MeshRenderer mr in head.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (ShouldSkipHeadMeasurementRenderer(mr, mcrContainer, avatarRoot.transform)) continue;
                if (mr.bounds.max.y < minCapY) continue;
                if (ContainsAnyToken(mr.name, HeadCrownExcludeTokens)) continue;

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;

                Vector3[] verts = mf.sharedMesh.vertices;
                Matrix4x4 mWorld = mr.transform.localToWorldMatrix;
                for (int v = 0; v < verts.Length; v++)
                {
                    Vector3 wp = mWorld.MultiplyPoint3x4(verts[v]);
                    if (wp.y < minCapY || wp.y > maxCapY) continue;
                    float dx = Vector3.Dot(wp - headPos, right);
                    if (Mathf.Abs(dx) > halfW) continue;
                    float dz = Vector3.Dot(wp - headPos, fwd);
                    if (Mathf.Abs(dz) > maxZ) continue;
                    int bi = Mathf.Clamp(Mathf.FloorToInt((dx + halfW) * invSpanW * binCount), 0, binCount - 1);
                    if (wp.y > binMax[bi]) binMax[bi] = wp.y;
                }
            }

            var validBins = new List<float>(binCount);
            for (int b = 0; b < binCount; b++)
            {
                if (!float.IsNegativeInfinity(binMax[b]))
                    validBins.Add(binMax[b]);
            }

            float envTopY = skullTopY;
            if (validBins.Count >= 4)
            {
                validBins.Sort();
                envTopY = validBins[Mathf.Clamp(Mathf.FloorToInt((validBins.Count - 1) * 0.80f), 0, validBins.Count - 1)];
            }
            float visualTopY = Mathf.Max(skullTopY, envTopY);

            Matrix4x4 invHead = head.worldToLocalMatrix;
            result.IsValid = true;
            result.ChinLocalToHead = invHead.MultiplyPoint3x4(new Vector3(headPos.x, chinY, headPos.z));
            result.VisualTopLocalToHead = invHead.MultiplyPoint3x4(new Vector3(headPos.x, visualTopY, headPos.z));

            s_headBoundsCache[id] = (sig, result);
            return result;
        }

        private static Vector3 GetPos(Dictionary<Transform, Matrix4x4> mats, Transform t)
        {
            if (t == null) return Vector3.zero;
            return mats.TryGetValue(t, out Matrix4x4 m) ? (Vector3)m.GetColumn(3) : t.position;
        }

        public static List<BodyDoctorWarning> RunDoctorChecks(GameObject avatarRoot, MacaronBodyStudio studio)
        {
            var list = new List<BodyDoctorWarning>();
            if (avatarRoot == null) return list;

            MacaronBodyStudio[] studios = avatarRoot.GetComponentsInChildren<MacaronBodyStudio>(true);
            if (studios.Length > 1)
            {
                list.Add(new BodyDoctorWarning
                {
                    Level = BodyDoctorSeverity.Warning,
                    Code = "BS_DUPLICATE_COMPONENT",
                    MessageKey = "偵測到多個 lilMCR Body Studio 元件，建置時僅會套用一個啟用中的元件：優先使用 lilMCR 容器內的元件，否則使用階層中的第一個。",
                    Context = studios[1],
                });
            }

            BodyBoneMap map = Resolve(avatarRoot);
            if (!map.IsHumanoid)
            {
                list.Add(new BodyDoctorWarning
                {
                    Level = BodyDoctorSeverity.Error,
                    Code = "BS_NOT_HUMANOID",
                    MessageKey = "找不到有效的 Humanoid Animator，無法解析角色骨架。",
                    Context = avatarRoot,
                });
                return list;
            }

            if (studio != null && studio.fine.HasNonUniformHeadScale)
            {
                list.Add(new BodyDoctorWarning
                {
                    Level = BodyDoctorSeverity.Warning,
                    Code = "BS_HEAD_NON_UNIFORM",
                    MessageKey = BodyFineParams.HeadNonUniformWarningKey,
                    Context = studio,
                });
            }

            Type tScaleAdj = FindType("nadena.dev.modular_avatar.core.ModularAvatarScaleAdjuster");
            if (tScaleAdj != null)
            {
                Component[] existingAdjs = avatarRoot.GetComponentsInChildren(tScaleAdj, true);
                if (existingAdjs != null && existingAdjs.Length > 0)
                {
                    list.Add(new BodyDoctorWarning
                    {
                        Level = BodyDoctorSeverity.Info,
                        Code = "BS_MA_SCALE_STACK",
                        MessageKey = "偵測到現有的 Modular Avatar Scale Adjuster，將以乘法無損疊加而不會覆寫原設定。",
                        Context = existingAdjs[0],
                    });
                }

                if (HasAnimatedScaleAdjusterCurves(avatarRoot, tScaleAdj))
                {
                    list.Add(new BodyDoctorWarning
                    {
                        Level = BodyDoctorSeverity.Warning,
                        Code = "BS_ANIMATED_SCALE_ADJUSTER",
                        MessageKey = "偵測到動畫控制器中有控制 MA Scale Adjuster (m_Scale) 的曲線，建置時將自動等比縮放該關鍵影格以保持相容。",
                        Context = avatarRoot,
                    });
                }
            }

            Component[] floorAdjs = FloorMarkers(avatarRoot);
            Component floor = SingleActiveFloor(floorAdjs, out bool conflict, avatarRoot);
            if (floor != null || conflict)
            {
                list.Add(new BodyDoctorWarning
                {
                    Level = conflict ? BodyDoctorSeverity.Warning : BodyDoctorSeverity.Info,
                    Code = conflict ? "BS_MA_FLOOR_CONFLICT" : "BS_MA_FLOOR_STACK",
                    MessageKey = conflict
                        ? "多個 MA Floor Adjuster 同時啟用，MA 會略過地板調整。請只保留一個啟用中的地板物件。"
                        : "偵測到現有的 Modular Avatar Floor Adjuster，地面保護將累加腳底高度差以保留高跟鞋設定。",
                    Context = floor != null ? floor : avatarRoot.transform,
                });
            }

            var links = new BodyStudioVrcFuryLinks(avatarRoot, map);
            if (links.Components.Count > 0
                && Array.Exists(avatarRoot.GetComponentsInChildren<Renderer>(true), r => links.BonesOf(r) != null))
            {
                list.Add(new BodyDoctorWarning
                {
                    Level = BodyDoctorSeverity.Warning,
                    Code = "BS_VRCFURY_LINK",
                    MessageKey = "部分衣服或配件使用 VRCFury Armature Link 連接。這些衣服不會跟著變粗或變細，移動骨骼時也不會套用防穿模，預覽中會停在原位。請改用 Modular Avatar 的 Merge Armature。",
                    Context = links.Components[0],
                });
            }

            if (studio != null && studio.toggle != null && studio.toggle.enabled)
            {
                if (!BodyStudioMenuIntegrator.IsModularAvatarAvailable)
                {
                    list.Add(new BodyDoctorWarning
                    {
                        Level = BodyDoctorSeverity.Warning,
                        Code = "BS_NO_MA_FOR_TOGGLE",
                        MessageKey = "未安裝 Modular Avatar：無法建立遊戲內體型切換選單與同步參數。",
                        Context = studio,
                    });
                }
                else if (!liltoon_MCR.MacaronContainer.CanRestructure(avatarRoot))
                {
                    list.Add(new BodyDoctorWarning
                    {
                        Level = BodyDoctorSeverity.Warning,
                        Code = "BS_PREFAB_STAGE",
                        MessageKey = "角色目前為外部 Prefab 實例，部分選單階層重整需在 Prefab Stage 內進行。",
                        Context = avatarRoot,
                    });
                }
            }

            return list;
        }

        private static bool HasAnimatedScaleAdjusterCurves(GameObject avatarRoot, Type tScaleAdj)
        {
            List<AnimationClip> clips = liltoon_MCR.MacaronCore.CollectAvatarAnimationClips(avatarRoot);
            for (int c = 0; c < clips.Count; c++)
            {
                AnimationClip clip = clips[c];
                if (clip == null) continue;
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                for (int i = 0; i < bindings.Length; i++)
                {
                    if (bindings[i].type == tScaleAdj && bindings[i].propertyName != null && bindings[i].propertyName.Contains("Scale"))
                        return true;
                }
            }
            return false;
        }

        private const float ObliqueAxisMaxCardinalDot = 0.85f;

        /// <summary>The component that is previewed and built: the one in the lilMCR container, else the first active one.</summary>
        internal static MacaronBodyStudio FindActiveStudio(GameObject avatarRoot)
        {
            if (avatarRoot == null) return null;
            Transform t = liltoon_MCR.MacaronContainer.FindBodyStudio(avatarRoot);
            MacaronBodyStudio named = t != null ? t.GetComponent<MacaronBodyStudio>() : null;
            if (named != null && named.enabled && named.gameObject.activeInHierarchy) return named;
            foreach (MacaronBodyStudio comp in avatarRoot.GetComponentsInChildren<MacaronBodyStudio>(true))
            {
                if (comp != null && comp.enabled && comp.gameObject.activeInHierarchy) return comp;
            }
            return null;
        }

        internal static bool IsStaticObliqueAllowed(
            GameObject avatarRoot,
            BodyProtectionSettings protection,
            MacaronBodyStudio explicitStudio = null)
        {
            return protection != null && protection.enableObliqueBoneScale && avatarRoot != null
                && !HasInGameToggle(avatarRoot, explicitStudio);
        }

        internal static bool HasInGameToggle(GameObject avatarRoot, MacaronBodyStudio explicitStudio = null)
        {
            if (!BodyStudioMenuIntegrator.IsModularAvatarAvailable) return false;
            if (explicitStudio == null)
            {
                BodyStudioDraft draft = BodyStudioPreviewState.GetDraftOverrideFor(avatarRoot);
                if (draft != null) return draft.toggle != null && draft.toggle.enabled;
                explicitStudio = FindActiveStudio(avatarRoot);
                if (explicitStudio == null) explicitStudio = avatarRoot.GetComponentInChildren<MacaronBodyStudio>(true);
            }
            return explicitStudio != null && explicitStudio.toggle != null && explicitStudio.toggle.enabled;
        }

        internal static bool TryResolveObliqueDirection(Transform bone, Transform childBone, out Vector3 uHat)
        {
            uHat = Vector3.zero;
            if (bone == null || childBone == null) return false;
            Vector3 v = bone.InverseTransformPoint(childBone.position);
            float sq = v.sqrMagnitude;
            if (sq <= 1e-6f) return false;
            uHat = v * (1f / Mathf.Sqrt(sq));
            float maxAbs = Mathf.Max(Mathf.Abs(uHat.x), Mathf.Max(Mathf.Abs(uHat.y), Mathf.Abs(uHat.z)));
            return maxAbs < ObliqueAxisMaxCardinalDot;
        }

        internal static void BuildObliqueWidthDepthFrame(
            Transform avatarRoot,
            Transform bone,
            Vector3 uHat,
            float lengthScale,
            float widthScale,
            float depthScale,
            out Quaternion localRot,
            out Vector3 alignedScale)
        {
            Vector3 fwdInBone = (avatarRoot != null && bone != null)
                ? bone.InverseTransformDirection(avatarRoot.forward)
                : Vector3.forward;
            Vector3 yCand = fwdInBone - Vector3.Dot(fwdInBone, uHat) * uHat;
            if (yCand.sqrMagnitude >= 1e-4f)
            {
                Vector3 yAxis = yCand.normalized;
                localRot = Quaternion.LookRotation(uHat, yAxis);
                alignedScale = new Vector3(widthScale, depthScale, lengthScale);
                return;
            }

            Vector3 rightInBone = (avatarRoot != null && bone != null)
                ? bone.InverseTransformDirection(avatarRoot.right)
                : Vector3.right;
            yCand = rightInBone - Vector3.Dot(rightInBone, uHat) * uHat;
            if (yCand.sqrMagnitude < 1e-4f)
            {
                Vector3 fallback = LeastAlignedCardinalAxis(uHat);
                yCand = fallback - Vector3.Dot(fallback, uHat) * uHat;
            }
            localRot = Quaternion.LookRotation(uHat, yCand.normalized);
            alignedScale = new Vector3(depthScale, widthScale, lengthScale);
        }

        internal static void BuildObliqueUpDepthFrame(
            Transform avatarRoot,
            Transform bone,
            Vector3 uHat,
            float lengthScale,
            float upScale,
            float depthScale,
            out Quaternion localRot,
            out Vector3 alignedScale)
        {
            Vector3 upInBone = (avatarRoot != null && bone != null)
                ? bone.InverseTransformDirection(avatarRoot.up)
                : Vector3.up;
            Vector3 yCand = upInBone - Vector3.Dot(upInBone, uHat) * uHat;
            if (yCand.sqrMagnitude >= 1e-4f)
            {
                Vector3 yAxis = yCand.normalized;
                localRot = Quaternion.LookRotation(uHat, yAxis);
                alignedScale = new Vector3(depthScale, upScale, lengthScale);
                return;
            }

            Vector3 fwdInBone = (avatarRoot != null && bone != null)
                ? bone.InverseTransformDirection(avatarRoot.forward)
                : Vector3.forward;
            yCand = fwdInBone - Vector3.Dot(fwdInBone, uHat) * uHat;
            if (yCand.sqrMagnitude < 1e-4f)
            {
                Vector3 fallback = LeastAlignedCardinalAxis(uHat);
                yCand = fallback - Vector3.Dot(fallback, uHat) * uHat;
            }
            localRot = Quaternion.LookRotation(uHat, yCand.normalized);
            alignedScale = new Vector3(upScale, depthScale, lengthScale);
        }

        private static Vector3 LeastAlignedCardinalAxis(Vector3 uHat)
        {
            float ax = Mathf.Abs(uHat.x);
            float ay = Mathf.Abs(uHat.y);
            float az = Mathf.Abs(uHat.z);
            if (ax <= ay && ax <= az) return Vector3.right;
            if (ay <= ax && ay <= az) return Vector3.up;
            return Vector3.forward;
        }

        internal static int ResolveLengthAxis(Transform avatarRoot, Transform bone, Transform childBone, int fallbackAxis)
        {
            if (bone != null && childBone != null)
            {
                Vector3 v = bone.InverseTransformPoint(childBone.position);
                if (v.sqrMagnitude > 1e-8f)
                    return ArgMaxAbs(v);
            }
            if (bone != null && avatarRoot != null)
            {
                MatchAvatarAxes(avatarRoot, bone, out _, out int upAxis, out _);
                return upAxis;
            }
            return fallbackAxis;
        }

        internal static int ArgMaxAbs(Vector3 v)
        {
            float ax = Mathf.Abs(v.x);
            float ay = Mathf.Abs(v.y);
            float az = Mathf.Abs(v.z);
            if (ax >= ay && ax >= az) return 0;
            if (ay >= ax && ay >= az) return 1;
            return 2;
        }

        internal static Vector3 BuildAxisScale(int lengthAxis, float lengthScale, float thickA, float thickB)
        {
            Vector3 s = Vector3.one;
            if (lengthAxis == 0) { s.x = lengthScale; s.y = thickA; s.z = thickB; }
            else if (lengthAxis == 1) { s.x = thickA; s.y = lengthScale; s.z = thickB; }
            else { s.x = thickA; s.y = thickB; s.z = lengthScale; }
            return s;
        }

        private static readonly int[][] Permutations3 =
        {
            new[] { 0, 1, 2 },
            new[] { 0, 2, 1 },
            new[] { 1, 0, 2 },
            new[] { 1, 2, 0 },
            new[] { 2, 0, 1 },
            new[] { 2, 1, 0 },
        };

        /// <summary>
        /// Finds the optimal 1-to-1 permutation mapping avatar (Right=0, Up=1, Forward=2) to bone local axes (0=X,1=Y,2=Z).
        /// </summary>
        internal static void MatchAvatarAxes(Transform avatarRoot, Transform bone, out int rightAxis, out int upAxis, out int forwardAxis)
        {
            if (avatarRoot == null || bone == null)
            {
                rightAxis = 0; upAxis = 1; forwardAxis = 2;
                return;
            }

            Vector3[] localDirsInAvatar =
            {
                avatarRoot.InverseTransformDirection(bone.right).normalized,
                avatarRoot.InverseTransformDirection(bone.up).normalized,
                avatarRoot.InverseTransformDirection(bone.forward).normalized,
            };

            float bestScore = -1f;
            int[] best = Permutations3[0];
            for (int p = 0; p < Permutations3.Length; p++)
            {
                int[] perm = Permutations3[p];
                // perm[0] = local axis for avatar Right, perm[1] = Up, perm[2] = Forward
                float score = Mathf.Abs(localDirsInAvatar[perm[0]].x)
                            + Mathf.Abs(localDirsInAvatar[perm[1]].y)
                            + Mathf.Abs(localDirsInAvatar[perm[2]].z);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = perm;
                }
            }

            rightAxis = best[0];
            upAxis = best[1];
            forwardAxis = best[2];
        }

        internal static void GetCrossAxesForLengthAxis(Transform avatarRoot, Transform bone, int lenAxis, out int widthAxis, out int depthAxis)
        {
            int a = (lenAxis + 1) % 3;
            int b = (lenAxis + 2) % 3;
            if (avatarRoot == null || bone == null)
            {
                widthAxis = a;
                depthAxis = b;
                return;
            }

            Vector3 dirA = avatarRoot.InverseTransformDirection(LocalAxisWorldDir(bone, a)).normalized;
            Vector3 dirB = avatarRoot.InverseTransformDirection(LocalAxisWorldDir(bone, b)).normalized;
            if (Mathf.Abs(dirA.x) >= Mathf.Abs(dirB.x))
            {
                widthAxis = a;
                depthAxis = b;
            }
            else
            {
                widthAxis = b;
                depthAxis = a;
            }
        }

        /// <summary>
        /// Maps the two cross axes perpendicular to a horizontal limb/finger bone to avatar Up (Y) and Forward (Z).
        /// </summary>
        internal static void GetUpDepthCrossAxesForLengthAxis(Transform avatarRoot, Transform bone, int lenAxis, out int upAxis, out int depthAxis)
        {
            int a = (lenAxis + 1) % 3;
            int b = (lenAxis + 2) % 3;
            if (avatarRoot == null || bone == null)
            {
                upAxis = a;
                depthAxis = b;
                return;
            }

            Vector3 dirA = avatarRoot.InverseTransformDirection(LocalAxisWorldDir(bone, a)).normalized;
            Vector3 dirB = avatarRoot.InverseTransformDirection(LocalAxisWorldDir(bone, b)).normalized;
            if (Mathf.Abs(dirA.y) >= Mathf.Abs(dirB.y))
            {
                upAxis = a;
                depthAxis = b;
            }
            else
            {
                upAxis = b;
                depthAxis = a;
            }
        }

        internal static Vector3 MapAvatarVectorToBoneLocalScale(Transform avatarRoot, Transform bone, Vector3 avatarScale)
        {
            MatchAvatarAxes(avatarRoot, bone, out int rx, out int uy, out int fz);
            Vector3 local = Vector3.one;
            local[rx] = avatarScale.x;
            local[uy] = avatarScale.y;
            local[fz] = avatarScale.z;
            return local;
        }

        internal static Vector3 LocalAxisWorldDir(Transform t, int axis)
        {
            if (axis == 0) return t.right;
            if (axis == 1) return t.up;
            return t.forward;
        }

        internal static Vector3 WorldDeltaToParentLocal(Transform bone, Vector3 worldDelta)
        {
            if (bone == null || worldDelta.sqrMagnitude <= 1e-12f) return Vector3.zero;
            if (bone.parent == null) return worldDelta;
            return bone.parent.InverseTransformVector(worldDelta);
        }

        private static readonly Dictionary<string, Type> s_typeCache = new Dictionary<string, Type>(StringComparer.Ordinal);

        internal static Type FindType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            if (s_typeCache.TryGetValue(fullName, out Type cached)) return cached;

            Type found = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type t = asm.GetType(fullName, false);
                    if (t != null) { found = t; break; }
                }
                catch { }
            }
            s_typeCache[fullName] = found;
            return found;
        }
    }
}
