#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    // Cross-avatar asset ownership. Part of MacaronCore (see MacaronCore.cs).
    public static partial class MacaronCore
    {
        //------------------------------------------------------------------------------------------
        // Cross-avatar asset ownership (unloaded Prefabs, Scenes, AnimatorControllers, AnimationClips)

        private const double OwnershipCacheTtlSeconds = 2.0;
        private static int s_ownershipCacheAvatarId;
        private static double s_ownershipCacheExpiresAt;
        private static readonly Dictionary<string, bool> s_ownershipDiskCache = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_ownershipProtectedPaths = new HashSet<string>(StringComparer.Ordinal);
        private static readonly int[] HexNibbleLut = CreateHexNibbleLut();

        private sealed class GuidNeedle
        {
            public byte[] Bytes;
            public List<string> CandidatePaths;
        }

        private static int[] CreateHexNibbleLut()
        {
            var lut = new int[256];
            for(int i = 0; i < lut.Length; i++) lut[i] = -1;
            for(int c = '0'; c <= '9'; c++) lut[c] = c - '0';
            for(int c = 'a'; c <= 'f'; c++) lut[c] = 10 + c - 'a';
            return lut;
        }

        /// <summary>Clears cached cross-avatar disk scan results after asset topology changes.</summary>
        public static void InvalidateOwnershipCache()
        {
            s_ownershipCacheExpiresAt = 0.0;
            s_ownershipDiskCache.Clear();
            s_ownershipProtectedPaths.Clear();
            s_variantChildren = null;
        }

        // Material Variant tree of the project: parent .mat path -> child variant .mat paths (direct children only).
        // Built from the "m_Parent:" line of each .mat (text) or its direct dependencies (binary), cached until an
        // asset import/move/delete invalidates the ownership cache, or for VariantMapTtlSeconds at most.
        private const double VariantMapTtlSeconds = 30.0;
        private static Dictionary<string, List<string>> s_variantChildren;
        private static double s_variantChildrenExpiresAt;

        private static Dictionary<string, List<string>> MaterialVariantChildren()
        {
            double now = EditorApplication.timeSinceStartup;
            if(s_variantChildren != null && now < s_variantChildrenExpiresAt) return s_variantChildren;

            var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            var matPaths = new List<string>(guids.Length);
            for(int i = 0; i < guids.Length; i++)
            {
                string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                if(!string.IsNullOrEmpty(p) && p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) matPaths.Add(p);
            }

            // child path -> parent GUID (text files, read in parallel); binary files resolved on the main thread.
            var parentGuidOf = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            var binary = new ConcurrentBag<string>();
            // Only the head of each file is read: Unity writes m_Parent right after m_Name / m_Shader of the material, so a
            // project with thousands of materials is not read in full every time (files without it are not variants).
            Parallel.ForEach(matPaths, () => new byte[4096], (p, loopState, buf) =>
            {
                try
                {
                    int read;
                    using(var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
                        read = fs.Read(buf, 0, buf.Length);
                    string text = Encoding.UTF8.GetString(buf, 0, Math.Max(read, 0));
                    if(!text.StartsWith("%YAML", StringComparison.Ordinal)) { binary.Add(p); return buf; }
                    int at = text.IndexOf("m_Parent: {fileID: ", StringComparison.Ordinal);
                    if(at < 0) return buf;
                    int g = text.IndexOf("guid: ", at, Math.Min(96, text.Length - at), StringComparison.Ordinal);
                    if(g < 0 || g + 6 + 32 > text.Length) return buf;   // "m_Parent: {fileID: 0}" = not a variant
                    string guid = text.Substring(g + 6, 32);
                    parentGuidOf[p] = guid;
                }
                catch(Exception) { binary.Add(p); }
                return buf;
            }, _ => { });

            foreach(var kv in parentGuidOf)
            {
                string parentPath = AssetDatabase.GUIDToAssetPath(kv.Value);
                if(string.IsNullOrEmpty(parentPath)) continue;
                AddVariantEdge(map, parentPath, kv.Key);
            }
            foreach(string p in binary)
            {
                foreach(string dep in AssetDatabase.GetDependencies(p, false))
                {
                    if(dep != p && dep.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) AddVariantEdge(map, dep, p);
                }
            }

            s_variantChildren = map;
            s_variantChildrenExpiresAt = now + VariantMapTtlSeconds;
            return map;
        }

        private static void AddVariantEdge(Dictionary<string, List<string>> map, string parentPath, string childPath)
        {
            List<string> list;
            if(!map.TryGetValue(parentPath, out list))
            {
                list = new List<string>(1);
                map.Add(parentPath, list);
            }
            if(!list.Contains(childPath)) list.Add(childPath);
        }

        // Every Material Variant that inherits (directly or through other variants) from a candidate material, mapped
        // to the candidates it inherits from. A change to a candidate shows up in all of them, so a reference to any of
        // them outside the avatar counts as a reference to the candidate. Null when no candidate is a .mat.
        private static Dictionary<string, List<string>> CollectVariantDescendants(HashSet<string> candidates)
        {
            bool anyMaterial = false;
            foreach(string cp in candidates)
            {
                if(cp.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) { anyMaterial = true; break; }
            }
            if(!anyMaterial) return null;

            Dictionary<string, List<string>> children = MaterialVariantChildren();
            if(children.Count == 0) return null;
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach(string cp in candidates)
            {
                if(!cp.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;
                var visited = new HashSet<string>(StringComparer.Ordinal) { cp };
                var queue = new Queue<string>();
                queue.Enqueue(cp);
                while(queue.Count > 0)
                {
                    List<string> kids;
                    if(!children.TryGetValue(queue.Dequeue(), out kids)) continue;
                    foreach(string kid in kids)
                    {
                        if(!visited.Add(kid)) continue;   // also guards against a broken parent cycle
                        queue.Enqueue(kid);
                        AddVariantEdge(result, kid, cp);
                    }
                }
            }
            return result.Count > 0 ? result : null;
        }

        public static void MarkAssetExclusiveForAvatar(string assetPath, GameObject avatar)
        {
            if(string.IsNullOrEmpty(assetPath)) return;
            int avatarId = avatar != null ? avatar.GetInstanceID() : 0;
            double now = EditorApplication.timeSinceStartup;
            if(s_ownershipCacheAvatarId != avatarId || now >= s_ownershipCacheExpiresAt)
            {
                s_ownershipDiskCache.Clear();
                s_ownershipProtectedPaths.Clear();
                s_ownershipCacheAvatarId = avatarId;
            }
            s_ownershipDiskCache[assetPath] = false;
            s_ownershipProtectedPaths.Add(assetPath);
            s_ownershipCacheExpiresAt = now + OwnershipCacheTtlSeconds;
        }

        internal static bool ShouldInvalidateOwnershipCache(string[] importedAssets, string[] deletedAssets, string[] movedAssets)
        {
            if((deletedAssets != null && deletedAssets.Length > 0) || (movedAssets != null && movedAssets.Length > 0))
                return true;
            if(importedAssets == null || importedAssets.Length == 0) return false;
            for(int i = 0; i < importedAssets.Length; i++)
            {
                string p = importedAssets[i];
                if(string.IsNullOrEmpty(p) || s_ownershipProtectedPaths.Contains(p)) continue;
                string ext = System.IO.Path.GetExtension(p);
                if(string.Equals(ext, ".prefab", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".unity", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".controller", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".overrideController", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".anim", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".mat", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>True when assetPath is referenced by any Renderer, Animator/MA MergeAnimator, Prefab, unloaded Scene, or unattached animation asset outside avatar.</summary>
        public static bool IsAssetReferencedOutsideAvatar(string assetPath, GameObject avatar)
        {
            if(string.IsNullOrEmpty(assetPath)) return false;
            return FindExternallyReferencedAssets(avatar, new[] { assetPath }).Contains(assetPath);
        }

        /// <summary>
        /// True when the saved file of an open scene references the asset, whatever the loaded scene holds now: closing
        /// without saving, or a crash, brings that file back.
        /// </summary>
        public static bool IsReferencedBySavedOpenScene(string assetPath)
        {
            for(int i = 0; i < SceneManager.sceneCount; i++)
            {
                string scenePath = SceneManager.GetSceneAt(i).path;
                if(!string.IsNullOrEmpty(scenePath) && Array.IndexOf(AssetDatabase.GetDependencies(scenePath, false), assetPath) >= 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Returns the subset of candidateAssetPaths referenced outside avatar (in open scenes, other Prefabs/Variants,
        /// unloaded Scenes, or standalone AnimatorControllers/AnimationClips not owned by avatar).
        /// Excludes avatar's own live references, own Prefab asset, and own animator dependency tree so repeated updates preserve GUIDs.
        /// </summary>
        public static HashSet<string> FindExternallyReferencedAssets(GameObject avatar, IEnumerable<string> candidateAssetPaths)
        {
            var external = new HashSet<string>(StringComparer.Ordinal);
            if(candidateAssetPaths == null) return external;

            var candidates = new HashSet<string>(StringComparer.Ordinal);
            foreach(string p in candidateAssetPaths)
            {
                if(!string.IsNullOrEmpty(p)) candidates.Add(p);
            }
            if(candidates.Count == 0) return external;

            Type mergeType = FindReflectionType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator", "ModularAvatarMergeAnimator");

            // Material Variants inheriting from a candidate: a reference to one of them is a reference to the candidate.
            Dictionary<string, List<string>> variantOf = CollectVariantDescendants(candidates);
            Action<string> hit = p =>
            {
                if(string.IsNullOrEmpty(p)) return;
                if(candidates.Contains(p)) external.Add(p);
                List<string> ancestors;
                if(variantOf != null && variantOf.TryGetValue(p, out ancestors))
                {
                    for(int i = 0; i < ancestors.Count; i++) external.Add(ancestors[i]);
                }
            };

            // 1. Live objects in open scenes outside avatar (captures unsaved edits in loaded scenes, < 1 ms).
            foreach(Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
            {
                if(r == null || EditorUtility.IsPersistent(r)) continue;
                if(avatar != null && r.transform.IsChildOf(avatar.transform)) continue;
                if(MacaronCore.IsNdmfPreviewObject(r.gameObject)) continue;
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null) continue;
                    hit(AssetDatabase.GetAssetPath(m));
                    // In-memory parent chain too (covers a variant that is not saved yet, or not a .mat file).
                    Material parent = m.isVariant ? m.parent : null;
                    for(int depth = 0; parent != null && depth < 16; depth++)
                    {
                        string pp = AssetDatabase.GetAssetPath(parent);
                        if(!string.IsNullOrEmpty(pp) && candidates.Contains(pp)) external.Add(pp);
                        parent = parent.isVariant ? parent.parent : null;
                    }
                }
            }

            bool allControllers = true;
            foreach(string cp in candidates)
            {
                if(!IsControllerAssetPath(cp)) { allControllers = false; break; }
            }

            var checkedExternalAnimAssets = new HashSet<string>(StringComparer.Ordinal);
            Action<UnityEngine.Object> checkExternalAnimAsset = obj =>
            {
                if(obj == null) return;
                string p = AssetDatabase.GetAssetPath(obj);
                if(!string.IsNullOrEmpty(p) && checkedExternalAnimAssets.Add(p))
                {
                    hit(p);
                    if(!allControllers)
                    {
                        foreach(string dep in AssetDatabase.GetDependencies(p, false)) hit(dep);
                    }
                }
                if(allControllers)
                {
                    var ov = obj as AnimatorOverrideController;
                    if(ov != null && ov.runtimeAnimatorController != null)
                    {
                        string bp = AssetDatabase.GetAssetPath(ov.runtimeAnimatorController);
                        if(!string.IsNullOrEmpty(bp) && candidates.Contains(bp)) external.Add(bp);
                    }
                    return;
                }
                var rc = obj as RuntimeAnimatorController;
                foreach(AnimationClip clip in rc != null ? CollectControllerClips(rc) : CollectMotionClips(obj as Motion))
                {
                    if(clip == null) continue;
                    string cp = AssetDatabase.GetAssetPath(clip);
                    if(string.IsNullOrEmpty(cp) || !checkedExternalAnimAssets.Add(cp)) continue;
                    hit(cp);
                    foreach(string dep in AssetDatabase.GetDependencies(cp, false)) hit(dep);
                }
            };

            foreach(Animator anim in UnityEngine.Object.FindObjectsOfType<Animator>(true))
            {
                if(anim == null || EditorUtility.IsPersistent(anim)) continue;
                if(avatar != null && anim.transform.IsChildOf(avatar.transform)) continue;
                if(anim.runtimeAnimatorController == null) continue;
                if(MacaronCore.IsNdmfPreviewObject(anim.gameObject)) continue;
                checkExternalAnimAsset(anim.runtimeAnimatorController);
            }
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
            foreach(VRCAvatarDescriptor desc in UnityEngine.Object.FindObjectsOfType<VRCAvatarDescriptor>(true))
            {
                if(desc == null || EditorUtility.IsPersistent(desc)) continue;
                if(avatar != null && desc.transform.IsChildOf(avatar.transform)) continue;
                if(MacaronCore.IsNdmfPreviewObject(desc.gameObject)) continue;
                CollectVrcDescriptorControllers(desc, checkExternalAnimAsset);
            }
#endif
            if(mergeType != null)
            {
                foreach(UnityEngine.Object obj in UnityEngine.Object.FindObjectsOfType(mergeType, true))
                {
                    Component c = obj as Component;
                    if(c == null || EditorUtility.IsPersistent(c)) continue;
                    if(avatar != null && c.transform.IsChildOf(avatar.transform)) continue;
                    if(MacaronCore.IsNdmfPreviewObject(c.gameObject)) continue;
                    UnityEngine.Object ctrl = ReadObjectMember(c, "animator");
                    if(ctrl != null) checkExternalAnimAsset(ctrl);
                }
            }
            Type mergeMotionType = MacaronLightAdjuster.MAType(MergeMotionType);
            if(mergeMotionType != null)
            {
                foreach(UnityEngine.Object obj in UnityEngine.Object.FindObjectsOfType(mergeMotionType, true))
                {
                    Component c = obj as Component;
                    if(c == null || EditorUtility.IsPersistent(c)) continue;
                    if(avatar != null && c.transform.IsChildOf(avatar.transform)) continue;
                    if(MacaronCore.IsNdmfPreviewObject(c.gameObject)) continue;
                    checkExternalAnimAsset(ReadMergeMotion(c));
                }
            }

            // Another avatar's MA Material Setter / Swap may be the only user of a material.
            if(!allControllers)
            {
                foreach(string name in MaterialSwitchTypes)
                {
                    Type type = FindReflectionType("nadena.dev.modular_avatar.core." + name, name);
                    if(type == null) continue;
                    foreach(UnityEngine.Object obj in UnityEngine.Object.FindObjectsOfType(type, true))
                    {
                        Component c = obj as Component;
                        if(c == null || EditorUtility.IsPersistent(c)) continue;
                        if(avatar != null && c.transform.IsChildOf(avatar.transform)) continue;
                        if(MacaronCore.IsNdmfPreviewObject(c.gameObject)) continue;
                        foreach(SerializedProperty p in SwitchMaterialProperties(new SerializedObject(c)))
                            if(p.objectReferenceValue != null) hit(AssetDatabase.GetAssetPath(p.objectReferenceValue));
                    }
                }
            }

            string selfPrefabPath = null;
            if(avatar != null)
            {
#if UNITY_2021_2_OR_NEWER
                var stage = PrefabStageUtility.GetPrefabStage(avatar);
                if(stage != null && !string.IsNullOrEmpty(stage.assetPath) && avatar.transform == stage.prefabContentsRoot.transform)
                    selfPrefabPath = stage.assetPath;
#endif
                if(string.IsNullOrEmpty(selfPrefabPath) && PrefabUtility.GetNearestPrefabInstanceRoot(avatar) == avatar)
                    selfPrefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(avatar);
            }

            var nestedSelfPrefabPaths = CollectNestedPrefabPaths(avatar, selfPrefabPath);
            if(nestedSelfPrefabPaths.Count > 0)
            {
                foreach(Transform tr in UnityEngine.Object.FindObjectsOfType<Transform>(true))
                {
                    if(tr == null || EditorUtility.IsPersistent(tr)) continue;
                    if(avatar != null && tr.IsChildOf(avatar.transform)) continue;
                    GameObject go = tr.gameObject;
                    if(!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                    string extPrefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                    if(string.IsNullOrEmpty(extPrefabPath) || !nestedSelfPrefabPaths.Contains(extPrefabPath)) continue;
                    if(MacaronCore.IsNdmfPreviewObject(go)) continue;
                    nestedSelfPrefabPaths.Remove(extPrefabPath);
                    foreach(string dep in AssetDatabase.GetDependencies(extPrefabPath, true)) hit(dep);
                }
            }
            if(external.Count == candidates.Count) return external;

            int avatarId = avatar != null ? avatar.GetInstanceID() : 0;
            double now = EditorApplication.timeSinceStartup;
            bool cacheValid = s_ownershipCacheAvatarId == avatarId && now < s_ownershipCacheExpiresAt;
            if(!cacheValid)
            {
                s_ownershipDiskCache.Clear();
                s_ownershipProtectedPaths.Clear();
                s_ownershipCacheAvatarId = avatarId;
            }

            var diskQuery = new HashSet<string>(StringComparer.Ordinal);
            foreach(string cp in candidates)
            {
                if(external.Contains(cp)) continue;
                bool cachedDiskExt;
                if(cacheValid && s_ownershipDiskCache.TryGetValue(cp, out cachedDiskExt))
                {
                    if(cachedDiskExt) external.Add(cp);
                }
                else
                {
                    diskQuery.Add(cp);
                }
            }
            if(diskQuery.Count == 0) return external;

            var openScenePaths = new HashSet<string>(StringComparer.Ordinal);
            for(int i = 0; i < SceneManager.sceneCount; i++)
            {
                string sp = SceneManager.GetSceneAt(i).path;
                if(!string.IsNullOrEmpty(sp)) openScenePaths.Add(sp);
            }

            // Collect animation assets / controllers owned directly by avatar with shallow direct dependencies (fast).
            var selfOwnedAnimAssets = new HashSet<string>(StringComparer.Ordinal);
            if(avatar != null)
            {
                var pendingSelf = new Queue<string>();
                Action<string> enqueueSelf = path =>
                {
                    if(!string.IsNullOrEmpty(path) && selfOwnedAnimAssets.Add(path))
                        pendingSelf.Enqueue(path);
                };
                CollectComponentAnimatorPaths(avatar.transform, mergeType, enqueueSelf);
                while(pendingSelf.Count > 0)
                {
                    string sp = pendingSelf.Dequeue();
                    foreach(string dep in AssetDatabase.GetDependencies(sp, false))
                    {
                        if(IsAnimationAssetPath(dep)) enqueueSelf(dep);
                    }
                }
            }

            HashSet<string> diskExternal = EditorSettings.serializationMode == SerializationMode.ForceText
                ? FindDiskExternalReferencesFast(diskQuery, candidates, selfPrefabPath, nestedSelfPrefabPaths, openScenePaths, selfOwnedAnimAssets, variantOf)
                : FindDiskExternalReferencesFallback(diskQuery, candidates, selfPrefabPath, nestedSelfPrefabPaths, openScenePaths, selfOwnedAnimAssets, variantOf);

            double expiresAt = EditorApplication.timeSinceStartup + OwnershipCacheTtlSeconds;
            s_ownershipCacheAvatarId = avatarId;
            s_ownershipCacheExpiresAt = expiresAt;
            foreach(string cp in diskQuery)
            {
                bool isExt = diskExternal.Contains(cp);
                s_ownershipDiskCache[cp] = isExt;
                if(isExt) external.Add(cp);
            }
            return external;
        }

        private static HashSet<string> CollectNestedPrefabPaths(GameObject avatar, string selfPrefabPath)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if(avatar == null) return result;
            foreach(Transform tr in avatar.GetComponentsInChildren<Transform>(true))
            {
                if(tr == null) continue;
                GameObject go = tr.gameObject;
                if(!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                string p = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                if(!string.IsNullOrEmpty(p) && p != selfPrefabPath) result.Add(p);
            }
            return result;
        }

        private static bool IsControllerAssetPath(string path)
        {
            return path.EndsWith(".controller", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".overrideController", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAnimationAssetPath(string path)
        {
            return IsControllerAssetPath(path) || path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)
                || AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(BlendTree);
        }

        // Blend trees saved as an asset of their own have no fixed file extension.
        private static IEnumerable<string> BlendTreeAssetPaths()
        {
            foreach(string guid in AssetDatabase.FindAssets("t:BlendTree", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(!string.IsNullOrEmpty(path) && AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(BlendTree)) yield return path;
            }
        }

        private static HashSet<string> FindDiskExternalReferencesFast(
            HashSet<string> diskQuery,
            HashSet<string> allCandidates,
            string selfPrefabPath,
            HashSet<string> nestedSelfPrefabPaths,
            HashSet<string> openScenePaths,
            HashSet<string> selfOwnedAnimAssets,
            Dictionary<string, List<string>> variantOf)
        {
            var foundExternal = new HashSet<string>(StringComparer.Ordinal);
            var guidMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var fallbackNeedles = new HashSet<string>(StringComparer.Ordinal);
            bool controllersOnly = true;

            Action<string, string> addGuidMapping = (guid, targetCandidate) =>
            {
                if(string.IsNullOrEmpty(guid) || guid.Length != 32) return;
                guid = guid.ToLowerInvariant();
                for(int i = 0; i < 32; i++)
                {
                    if(HexNibbleLut[guid[i]] < 0) return;
                }
                List<string> list;
                if(!guidMap.TryGetValue(guid, out list))
                {
                    list = new List<string>(1);
                    guidMap.Add(guid, list);
                }
                if(!list.Contains(targetCandidate)) list.Add(targetCandidate);
            };

            foreach(string cp in diskQuery)
            {
                if(!IsControllerAssetPath(cp)) controllersOnly = false;
                string g = AssetDatabase.AssetPathToGUID(cp);
                if(!string.IsNullOrEmpty(g) && g.Length == 32) addGuidMapping(g, cp);
                else fallbackNeedles.Add(cp);
            }

            // A Prefab/Scene/clip that references a Material Variant of a candidate (B -> V -> M) is caught through V's GUID.
            // The variants themselves are not skipped by the scan below, but .mat files are not scanned (the variant tree
            // already covers material-to-material references).
            Func<string, List<string>> diskTargetsOf = path =>
            {
                List<string> targets = null;
                if(diskQuery.Contains(path)) targets = new List<string> { path };
                List<string> ancestors;
                if(variantOf != null && variantOf.TryGetValue(path, out ancestors))
                {
                    for(int i = 0; i < ancestors.Count; i++)
                    {
                        if(!diskQuery.Contains(ancestors[i])) continue;
                        if(targets == null) targets = new List<string>(1);
                        if(!targets.Contains(ancestors[i])) targets.Add(ancestors[i]);
                    }
                }
                return targets;
            };
            if(variantOf != null)
            {
                foreach(var kv in variantOf)
                {
                    List<string> targets = diskTargetsOf(kv.Key);
                    if(targets == null) continue;
                    string vg = AssetDatabase.AssetPathToGUID(kv.Key);
                    if(string.IsNullOrEmpty(vg) || vg.Length != 32) continue;
                    for(int i = 0; i < targets.Count; i++) addGuidMapping(vg, targets[i]);
                }
            }

            // Catch unloaded Prefab Variants / Scenes that reference candidates indirectly via selfPrefabPath.
            if(!string.IsNullOrEmpty(selfPrefabPath))
            {
                string selfPrefabGuid = AssetDatabase.AssetPathToGUID(selfPrefabPath);
                if(!string.IsNullOrEmpty(selfPrefabGuid) && selfPrefabGuid.Length == 32)
                {
                    foreach(string dep in AssetDatabase.GetDependencies(selfPrefabPath, true))
                    {
                        if(diskQuery.Contains(dep)) addGuidMapping(selfPrefabGuid, dep);
                    }
                }
            }

            // Exclude nested child prefabs inside avatar from direct scan, but catch unloaded Prefabs / Scenes that mount them.
            if(nestedSelfPrefabPaths != null)
            {
                foreach(string np in nestedSelfPrefabPaths)
                {
                    string npGuid = AssetDatabase.AssetPathToGUID(np);
                    if(string.IsNullOrEmpty(npGuid) || npGuid.Length != 32) continue;
                    foreach(string dep in AssetDatabase.GetDependencies(np, true))
                    {
                        List<string> dTargets = diskTargetsOf(dep);
                        if(dTargets == null) continue;
                        for(int t = 0; t < dTargets.Count; t++) addGuidMapping(npGuid, dTargets[t]);
                    }
                }
            }

            // Propagate references through avatar's own controllers/clips so shared clips used by external prefabs are still caught.
            if(selfOwnedAnimAssets.Count > 0)
            {
                var directDepsCache = new Dictionary<string, string[]>(StringComparer.Ordinal);
                var selfToCandidates = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var reverseSelfEdges = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var bfs = new Queue<string>();

                foreach(string selfPath in selfOwnedAnimAssets)
                {
                    if(allCandidates.Contains(selfPath)) continue;
                    string[] deps = AssetDatabase.GetDependencies(selfPath, false);
                    directDepsCache[selfPath] = deps;
                    for(int i = 0; i < deps.Length; i++)
                    {
                        string d = deps[i];
                        List<string> dTargets = diskTargetsOf(d);
                        if(dTargets != null)
                        {
                            List<string> mapped;
                            if(!selfToCandidates.TryGetValue(selfPath, out mapped))
                            {
                                mapped = new List<string>(1);
                                selfToCandidates.Add(selfPath, mapped);
                                bfs.Enqueue(selfPath);
                            }
                            for(int t = 0; t < dTargets.Count; t++)
                            {
                                if(!mapped.Contains(dTargets[t])) mapped.Add(dTargets[t]);
                            }
                        }
                        if(selfOwnedAnimAssets.Contains(d) && !string.Equals(d, selfPath, StringComparison.Ordinal))
                        {
                            List<string> parents;
                            if(!reverseSelfEdges.TryGetValue(d, out parents))
                            {
                                parents = new List<string>(1);
                                reverseSelfEdges.Add(d, parents);
                            }
                            if(!parents.Contains(selfPath)) parents.Add(selfPath);
                        }
                    }
                }

                while(bfs.Count > 0)
                {
                    string child = bfs.Dequeue();
                    List<string> childTargets = selfToCandidates[child];
                    List<string> parents;
                    if(!reverseSelfEdges.TryGetValue(child, out parents)) continue;
                    for(int i = 0; i < parents.Count; i++)
                    {
                        string parent = parents[i];
                        List<string> pTargets;
                        if(!selfToCandidates.TryGetValue(parent, out pTargets))
                        {
                            pTargets = new List<string>(childTargets.Count);
                            selfToCandidates.Add(parent, pTargets);
                        }
                        // Again for every new target: the parent's own parents need it as well.
                        bool added = false;
                        for(int j = 0; j < childTargets.Count; j++)
                        {
                            if(pTargets.Contains(childTargets[j])) continue;
                            pTargets.Add(childTargets[j]);
                            added = true;
                        }
                        if(added) bfs.Enqueue(parent);
                    }
                }

                foreach(var kv in selfToCandidates)
                {
                    string sg = AssetDatabase.AssetPathToGUID(kv.Key);
                    if(string.IsNullOrEmpty(sg) || sg.Length != 32) continue;
                    for(int i = 0; i < kv.Value.Count; i++) addGuidMapping(sg, kv.Value[i]);
                }
            }

            if(guidMap.Count > 0 && fallbackNeedles.Count == 0)
            {
                var buckets = new List<GuidNeedle>[256];
                foreach(var kv in guidMap)
                {
                    int b0 = HexNibbleLut[kv.Key[0]];
                    int b1 = HexNibbleLut[kv.Key[1]];
                    int idx = (b0 << 4) | b1;
                    if(buckets[idx] == null) buckets[idx] = new List<GuidNeedle>(1);
                    buckets[idx].Add(new GuidNeedle
                    {
                        Bytes = Encoding.ASCII.GetBytes(kv.Key),
                        CandidatePaths = kv.Value
                    });
                }
                var bucketArrays = new GuidNeedle[256][];
                for(int i = 0; i < 256; i++)
                {
                    if(buckets[i] != null) bucketArrays[i] = buckets[i].ToArray();
                }

                string dataDir = System.IO.Path.GetFullPath(Application.dataPath);
                string projectRoot = System.IO.Path.GetDirectoryName(dataDir);
                var skipFullPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Action<string> addSkipAssetPath = ap =>
                {
                    if(string.IsNullOrEmpty(ap)) return;
                    try
                    {
                        skipFullPaths.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(projectRoot, ap)));
                    }
                    catch(Exception) { }
                };
                addSkipAssetPath(selfPrefabPath);
                if(nestedSelfPrefabPaths != null) foreach(string np in nestedSelfPrefabPaths) addSkipAssetPath(np);
                foreach(string sp in openScenePaths) addSkipAssetPath(sp);
                foreach(string cp in allCandidates) addSkipAssetPath(cp);
                foreach(string sa in selfOwnedAnimAssets) addSkipAssetPath(sa);

                var filesToScan = new List<string>();
                foreach(string full in Directory.EnumerateFiles(dataDir, "*", SearchOption.AllDirectories))
                {
                    string ext = System.IO.Path.GetExtension(full);
                    bool match = string.Equals(ext, ".prefab", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ext, ".unity", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ext, ".overrideController", StringComparison.OrdinalIgnoreCase);
                    if(!match && !controllersOnly)
                    {
                        match = string.Equals(ext, ".controller", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(ext, ".anim", StringComparison.OrdinalIgnoreCase);
                    }
                    if(match && !skipFullPaths.Contains(full)) filesToScan.Add(full);
                }
                if(!controllersOnly)
                {
                    foreach(string tree in BlendTreeAssetPaths())
                    {
                        string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(projectRoot, tree));
                        if(!skipFullPaths.Contains(full)) filesToScan.Add(full);
                    }
                }

                var nonYamlFiles = new ConcurrentBag<string>();
                object hitLock = new object();
                int targetCount = diskQuery.Count;
                bool allFound = false;

                Parallel.ForEach(filesToScan, () => new byte[65536], (file, loopState, buf) =>
                {
                    if(loopState.ShouldExitCurrentIteration || System.Threading.Volatile.Read(ref allFound)) return buf;
                    try
                    {
                        using(var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan))
                        {
                            int read = fs.Read(buf, 0, buf.Length);
                            if(read <= 0) return buf;
                            int headerOffset = (read >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) ? 3 : 0;
                            bool isYaml = read >= headerOffset + 5
                                && buf[headerOffset] == (byte)'%'
                                && buf[headerOffset + 1] == (byte)'Y'
                                && buf[headerOffset + 2] == (byte)'A'
                                && buf[headerOffset + 3] == (byte)'M'
                                && buf[headerOffset + 4] == (byte)'L';
                            if(!isYaml)
                            {
                                nonYamlFiles.Add(file);
                                return buf;
                            }

                            int carry = 0;
                            bool firstChunk = true;
                            while(true)
                            {
                                if(!firstChunk)
                                {
                                    read = fs.Read(buf, carry, buf.Length - carry);
                                    if(read <= 0) break;
                                }
                                firstChunk = false;
                                int total = carry + read;
                                int limit = total - 38;
                                for(int i = 0; i <= limit; i++)
                                {
                                    if(buf[i] == (byte)'g' && buf[i + 5] == (byte)' '
                                        && buf[i + 1] == (byte)'u' && buf[i + 2] == (byte)'i'
                                        && buf[i + 3] == (byte)'d' && buf[i + 4] == (byte)':')
                                    {
                                        int h0 = HexNibbleLut[buf[i + 6]];
                                        int h1 = HexNibbleLut[buf[i + 7]];
                                        if(h0 >= 0 && h1 >= 0)
                                        {
                                            GuidNeedle[] bucket = bucketArrays[(h0 << 4) | h1];
                                            if(bucket != null)
                                            {
                                                for(int b = 0; b < bucket.Length; b++)
                                                {
                                                    byte[] nb = bucket[b].Bytes;
                                                    bool eq = true;
                                                    for(int j = 2; j < 32; j++)
                                                    {
                                                        if(buf[i + 6 + j] != nb[j]) { eq = false; break; }
                                                    }
                                                    if(eq)
                                                    {
                                                        lock(hitLock)
                                                        {
                                                            List<string> cands = bucket[b].CandidatePaths;
                                                            for(int c = 0; c < cands.Count; c++) foundExternal.Add(cands[c]);
                                                            if(foundExternal.Count >= targetCount)
                                                            {
                                                                System.Threading.Volatile.Write(ref allFound, true);
                                                                loopState.Stop();
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                        i += 37;
                                    }
                                }
                                if(loopState.ShouldExitCurrentIteration || System.Threading.Volatile.Read(ref allFound)) break;
                                carry = total < 37 ? total : 37;
                                Buffer.BlockCopy(buf, total - carry, buf, 0, carry);
                            }
                        }
                    }
                    catch(Exception)
                    {
                        nonYamlFiles.Add(file);
                    }
                    return buf;
                }, _ => { });

                if(foundExternal.Count < targetCount && !nonYamlFiles.IsEmpty)
                {
                    int projPrefixLen = projectRoot.TrimEnd('\\', '/').Length + 1;
                    foreach(string nyFull in nonYamlFiles)
                    {
                        if(foundExternal.Count >= targetCount) break;
                        if(nyFull.Length <= projPrefixLen) continue;
                        string assetPath = nyFull.Substring(projPrefixLen).Replace('\\', '/');
                        foreach(string dep in AssetDatabase.GetDependencies(assetPath, true)) AddDiskHit(dep, diskQuery, variantOf, foundExternal);
                    }
                }
                return foundExternal;
            }

            return FindDiskExternalReferencesFallback(diskQuery, allCandidates, selfPrefabPath, nestedSelfPrefabPaths, openScenePaths, selfOwnedAnimAssets, variantOf);
        }

        private static HashSet<string> FindDiskExternalReferencesFallback(
            HashSet<string> diskQuery,
            HashSet<string> allCandidates,
            string selfPrefabPath,
            HashSet<string> nestedSelfPrefabPaths,
            HashSet<string> openScenePaths,
            HashSet<string> selfOwnedAnimAssets,
            Dictionary<string, List<string>> variantOf)
        {
            var external = new HashSet<string>(StringComparer.Ordinal);

            // 2. All Prefabs (including Prefab Variants) and unloaded Scenes on disk.
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab t:Scene", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(string.IsNullOrEmpty(path)) continue;
                if(path == selfPrefabPath || (nestedSelfPrefabPaths != null && nestedSelfPrefabPaths.Contains(path)) || openScenePaths.Contains(path)) continue;
                foreach(string dep in AssetDatabase.GetDependencies(path, true)) AddDiskHit(dep, diskQuery, variantOf, external);
                if(external.Count == diskQuery.Count) return external;
            }

            // 3. Standalone / unattached AnimatorControllers & AnimationClips not owned by avatar.
            foreach(string guid in AssetDatabase.FindAssets("t:AnimatorController t:AnimatorOverrideController t:AnimationClip", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(string.IsNullOrEmpty(path)) continue;
                if(allCandidates.Contains(path) || selfOwnedAnimAssets.Contains(path)) continue;
                foreach(string dep in AssetDatabase.GetDependencies(path, true)) AddDiskHit(dep, diskQuery, variantOf, external);
                if(external.Count == diskQuery.Count) return external;
            }
            foreach(string path in BlendTreeAssetPaths())
            {
                if(allCandidates.Contains(path) || selfOwnedAnimAssets.Contains(path)) continue;
                foreach(string dep in AssetDatabase.GetDependencies(path, true)) AddDiskHit(dep, diskQuery, variantOf, external);
            }

            return external;
        }

        // dep is a candidate, or a Material Variant inheriting from candidates: record the candidates still queried.
        private static void AddDiskHit(string dep, HashSet<string> diskQuery, Dictionary<string, List<string>> variantOf, HashSet<string> external)
        {
            if(diskQuery.Contains(dep)) external.Add(dep);
            List<string> ancestors;
            if(variantOf == null || !variantOf.TryGetValue(dep, out ancestors)) return;
            for(int i = 0; i < ancestors.Count; i++)
            {
                if(diskQuery.Contains(ancestors[i])) external.Add(ancestors[i]);
            }
        }

        // Material-swap keys (outfit toggles...) in the avatar's own clips that still point at an isolated original are
        // rebound to the copy. Only clips nothing outside the avatar uses are edited; a shared or read-only clip is kept
        // as it is and returned ("name (path)"): it still puts the original material back when it plays.
        // Call it after the renderer slots were written: MA's material toggles and the other modules follow here as well.
        public static List<string> RemapAvatarClipMaterials(GameObject avatar, Dictionary<Material, Material> remap, string undoName)
        {
            var kept = new List<string>();
            if(avatar == null || remap == null || remap.Count == 0) return kept;
            RemapMaterialSwitches(avatar, remap);
            MacaronMaterialEvents.Notify(avatar.transform, remap);
            var affected = new List<AnimationClip>();
            foreach(AnimationClip clip in CollectAvatarAnimationClips(avatar))
            {
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    bool uses = false;
                    foreach(ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(clip, b))
                    {
                        Material km = k.value as Material;
                        if(km != null && remap.ContainsKey(km)) { uses = true; break; }
                    }
                    if(uses) { affected.Add(clip); break; }
                }
            }
            if(affected.Count == 0) return kept;

            var clipPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach(AnimationClip clip in affected)
            {
                string p = AssetDatabase.GetAssetPath(clip);
                if(!string.IsNullOrEmpty(p)) clipPaths.Add(p);
            }
            HashSet<string> sharedClipPaths = clipPaths.Count > 0
                ? FindExternallyReferencedAssets(avatar, clipPaths)
                : new HashSet<string>(StringComparer.Ordinal);

            foreach(AnimationClip clip in affected)
            {
                string p = AssetDatabase.GetAssetPath(clip);
                bool editable = !string.IsNullOrEmpty(p) && p.StartsWith("Assets/", StringComparison.Ordinal)
                    && (p.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".controller", StringComparison.OrdinalIgnoreCase))
                    && !sharedClipPaths.Contains(p);
                if(!editable)
                {
                    kept.Add(clip.name + (string.IsNullOrEmpty(p) ? "" : " (" + p + ")"));
                    continue;
                }
                Undo.RecordObject(clip, undoName);
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                    bool changed = false;
                    for(int i = 0; i < keys.Length; i++)
                    {
                        Material km = keys[i].value as Material;
                        Material replacement;
                        if(km != null && remap.TryGetValue(km, out replacement))
                        {
                            keys[i].value = replacement;
                            changed = true;
                        }
                    }
                    if(changed) AnimationUtility.SetObjectReferenceCurve(clip, b, keys);
                }
                EditorUtility.SetDirty(clip);
                MarkAssetExclusiveForAvatar(p, avatar);
            }
            return kept;
        }

        /// <summary>
        /// After RemapAvatarClipMaterials: a clip that could not be changed keeps the original, so the copy made for it is
        /// used by nothing. Deletes such copies and returns them (destroyed: only good for comparing references).
        /// </summary>
        internal static HashSet<Material> DeleteUnusedCopies(GameObject avatar, IEnumerable<Material> copies)
        {
            var unused = new HashSet<Material>(copies);
            unused.ExceptWith(CollectAvatarMaterials(avatar));
            foreach(Material copy in new List<Material>(unused)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(copy));
            return unused;
        }

        /// <summary>Materials the avatar's animation clips put on its renderers, with the renderer that gets them (each pair once).</summary>
        public static List<KeyValuePair<Material, Renderer>> CollectClipMaterials(GameObject avatar)
        {
            var result = new List<KeyValuePair<Material, Renderer>>();
            var seen = new HashSet<(Material, Renderer)>();
            foreach(ScopedAnimationClip scoped in CollectAvatarScopedAnimationClips(avatar))
            {
                if(scoped.PathRoot == null) continue;
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(scoped.Clip))
                {
                    if(!typeof(Renderer).IsAssignableFrom(b.type) || !b.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    Transform t = string.IsNullOrEmpty(b.path) ? scoped.PathRoot : scoped.PathRoot.Find(b.path);
                    Renderer r = t != null ? t.GetComponent(b.type) as Renderer : null;
                    if(r == null) continue;
                    foreach(ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(scoped.Clip, b))
                    {
                        Material m = k.value as Material;
                        if(m != null && seen.Add((m, r))) result.Add(new KeyValuePair<Material, Renderer>(m, r));
                    }
                }
            }
            return result;
        }

        // Modular Avatar's own material toggles (MA Material Setter / MA Material Swap) store materials, not clips. The Swap
        // works only on renderers that still use its "From" material, so it stops working when the tools replace that one.
        private static readonly string[] MaterialSwitchTypes = { "ModularAvatarMaterialSetter", "ModularAvatarMaterialSwap" };

        private static IEnumerable<Component> MaterialSwitches(GameObject avatar)
        {
            foreach(string name in MaterialSwitchTypes)
            {
                Type type = FindReflectionType("nadena.dev.modular_avatar.core." + name, name);
                if(type == null) continue;
                foreach(Component c in avatar.GetComponentsInChildren(type, true)) if(c != null) yield return c;
            }
        }

        /// <summary>Materials the avatar's MA Material Setter / Swap components switch to, with the renderer that gets them.</summary>
        public static List<KeyValuePair<Material, Renderer>> CollectSwitchedMaterials(GameObject avatar)
        {
            var result = new List<KeyValuePair<Material, Renderer>>();
            if(avatar == null) return result;
            Renderer[] renderers = null;
            foreach(Component c in MaterialSwitches(avatar))
            {
                var entries = (MacaronLightAdjuster.GetMember(c, "Objects") ?? MacaronLightAdjuster.GetMember(c, "Swaps")) as System.Collections.IEnumerable;
                if(entries == null) continue;
                GameObject swapRoot = ResolveAvatarReference(MacaronLightAdjuster.GetMember(c, "Root"), c);
                foreach(object entry in entries)
                {
                    if(entry == null) continue;
                    var to = MacaronLightAdjuster.GetMember(entry, "To") as Material;
                    if(to != null)
                    {
                        var from = MacaronLightAdjuster.GetMember(entry, "From") as Material;
                        if(from == null) continue;
                        if(renderers == null) renderers = AvatarRenderers(avatar).ToArray();
                        foreach(Renderer r in renderers)
                        {
                            if(swapRoot != null && !r.transform.IsChildOf(swapRoot.transform)) continue;
                            // During a build the renderer may already have a copy of the "From" material, which MA still recognizes.
                            if(Array.Exists(r.sharedMaterials, m => MacaronBuildMaterialMap.IsDerivedFrom(avatar, UnwrapPreviewMaterial(m), from))) result.Add(new KeyValuePair<Material, Renderer>(to, r));
                        }
                        continue;
                    }
                    var material = MacaronLightAdjuster.GetMember(entry, "Material") as Material;
                    GameObject target = material != null ? ResolveAvatarReference(MacaronLightAdjuster.GetMember(entry, "Object"), c) : null;
                    Renderer targetRenderer = target != null ? target.GetComponent<Renderer>() : null;
                    if(targetRenderer is MeshRenderer || targetRenderer is SkinnedMeshRenderer) result.Add(new KeyValuePair<Material, Renderer>(material, targetRenderer));
                }
            }
            return result;
        }

        // The object an AvatarObjectReference of Modular Avatar points at.
        private static GameObject ResolveAvatarReference(object reference, Component owner)
        {
            MethodInfo get = reference != null ? reference.GetType().GetMethod("Get", new[] { typeof(Component) }) : null;
            return get != null ? get.Invoke(reference, new object[] { owner }) as GameObject : null;
        }

        /// <summary>Points the avatar's MA Material Setter / Swap components at the replaced materials (with Undo).</summary>
        public static void RemapMaterialSwitches(GameObject avatar, Dictionary<Material, Material> remap)
        {
            if(avatar == null || remap == null || remap.Count == 0) return;
            foreach(Component c in MaterialSwitches(avatar))
            {
                var so = new SerializedObject(c);
                foreach(SerializedProperty p in SwitchMaterialProperties(so))
                {
                    var current = p.objectReferenceValue as Material;
                    Material replacement;
                    if(current != null && remap.TryGetValue(current, out replacement) && replacement != current) p.objectReferenceValue = replacement;
                }
                so.ApplyModifiedProperties();
            }
        }

        // Every material field of an MA Material Setter / Swap.
        private static IEnumerable<SerializedProperty> SwitchMaterialProperties(SerializedObject component)
        {
            SerializedProperty entries = component.FindProperty("m_objects") ?? component.FindProperty("m_swaps");
            if(entries == null || !entries.isArray) yield break;
            for(int i = 0; i < entries.arraySize; i++)
            {
                SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                foreach(string field in new[] { "Material", "From", "To" })
                {
                    SerializedProperty p = entry.FindPropertyRelative(field);
                    if(p != null) yield return p;
                }
            }
        }

        public struct ScopedAnimationClip
        {
            public AnimationClip Clip;
            public Transform PathRoot;
            public UnityEngine.Object Controller;
        }

        /// <summary>
        /// Collects every AnimationClip referenced by <paramref name="rc"/> by walking its layers, state machines,
        /// synced-layer overrides, and BlendTrees directly without invoking <c>rc.animationClips</c> (which triggers
        /// Unity's native <c>AnimatorController::ValidateController()</c> C++ errors on MA unresolved parameters or
        /// mismatched condition types).
        /// </summary>
        public static List<AnimationClip> CollectControllerClips(RuntimeAnimatorController rc)
        {
            var result = new List<AnimationClip>();
            if(rc == null) return result;
            CollectControllerClips(rc, result, new HashSet<AnimationClip>());
            return result;
        }

        public static void CollectControllerClips(RuntimeAnimatorController rc, ICollection<AnimationClip> dest, HashSet<AnimationClip> seen = null)
        {
            if(rc == null || dest == null) return;
            if(seen == null) seen = new HashSet<AnimationClip>();

            var aoc = rc as AnimatorOverrideController;
            if(aoc != null)
            {
                var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>(aoc.overridesCount);
                aoc.GetOverrides(overrides);
                var overrideMap = new Dictionary<AnimationClip, AnimationClip>();
                for(int i = 0; i < overrides.Count; i++)
                {
                    if(overrides[i].Key != null && overrides[i].Value != null)
                        overrideMap[overrides[i].Key] = overrides[i].Value;
                }
                RuntimeAnimatorController baseCtrl = aoc.runtimeAnimatorController;
                if(baseCtrl != null)
                {
                    var baseClips = new List<AnimationClip>();
                    CollectControllerClips(baseCtrl, baseClips, new HashSet<AnimationClip>());
                    for(int i = 0; i < baseClips.Count; i++)
                    {
                        AnimationClip bc = baseClips[i];
                        if(bc == null) continue;
                        AnimationClip ov;
                        AnimationClip effective = overrideMap.TryGetValue(bc, out ov) && ov != null ? ov : bc;
                        if(effective != null && seen.Add(effective)) dest.Add(effective);
                    }
                }
                for(int i = 0; i < overrides.Count; i++)
                {
                    AnimationClip eff = overrides[i].Value != null ? overrides[i].Value : overrides[i].Key;
                    if(eff != null && seen.Add(eff)) dest.Add(eff);
                }
                return;
            }

            var ac = rc as AnimatorController;
            if(ac != null)
            {
                AnimatorControllerLayer[] layers = ac.layers;
                if(layers == null || layers.Length == 0) return;
                var visitedSm = new HashSet<AnimatorStateMachine>();
                var visitedBt = new HashSet<BlendTree>();
                var stateLists = new List<AnimatorState>[layers.Length];
                for(int i = 0; i < layers.Length; i++)
                {
                    AnimatorStateMachine sm = layers[i].stateMachine;
                    if(sm != null) CollectStateMachineClips(sm, dest, seen, visitedSm, visitedBt);
                }
                for(int i = 0; i < layers.Length; i++)
                {
                    int syncIdx = layers[i].syncedLayerIndex;
                    if(syncIdx < 0 || syncIdx >= layers.Length || layers[syncIdx].stateMachine == null) continue;
                    if(stateLists[syncIdx] == null)
                    {
                        stateLists[syncIdx] = new List<AnimatorState>();
                        CollectStateMachineStates(layers[syncIdx].stateMachine, stateLists[syncIdx], new HashSet<AnimatorStateMachine>());
                    }
                    List<AnimatorState> syncStates = stateLists[syncIdx];
                    for(int s = 0; s < syncStates.Count; s++)
                    {
                        Motion ovr = layers[i].GetOverrideMotion(syncStates[s]);
                        if(ovr != null) CollectMotionClips(ovr, dest, seen, visitedBt);
                    }
                }
                return;
            }

            foreach(AnimationClip clip in rc.animationClips)
            {
                if(clip != null && seen.Add(clip)) dest.Add(clip);
            }
        }

        private static void CollectStateMachineStates(AnimatorStateMachine sm, List<AnimatorState> states, HashSet<AnimatorStateMachine> visited)
        {
            if(sm == null || !visited.Add(sm)) return;
            ChildAnimatorState[] cs = sm.states;
            for(int i = 0; i < cs.Length; i++)
            {
                if(cs[i].state != null) states.Add(cs[i].state);
            }
            ChildAnimatorStateMachine[] subs = sm.stateMachines;
            for(int i = 0; i < subs.Length; i++)
            {
                if(subs[i].stateMachine != null) CollectStateMachineStates(subs[i].stateMachine, states, visited);
            }
        }

        private static void CollectStateMachineClips(
            AnimatorStateMachine sm,
            ICollection<AnimationClip> dest,
            HashSet<AnimationClip> seen,
            HashSet<AnimatorStateMachine> visitedSm,
            HashSet<BlendTree> visitedBt)
        {
            if(sm == null || !visitedSm.Add(sm)) return;
            ChildAnimatorState[] states = sm.states;
            for(int i = 0; i < states.Length; i++)
            {
                AnimatorState st = states[i].state;
                if(st != null && st.motion != null)
                    CollectMotionClips(st.motion, dest, seen, visitedBt);
            }
            ChildAnimatorStateMachine[] subs = sm.stateMachines;
            for(int i = 0; i < subs.Length; i++)
            {
                if(subs[i].stateMachine != null)
                    CollectStateMachineClips(subs[i].stateMachine, dest, seen, visitedSm, visitedBt);
            }
        }

        /// <summary>Every AnimationClip of a motion: the clip itself, or all clips of a BlendTree.</summary>
        public static List<AnimationClip> CollectMotionClips(Motion motion)
        {
            var result = new List<AnimationClip>();
            CollectMotionClips(motion, result, new HashSet<AnimationClip>(), new HashSet<BlendTree>());
            return result;
        }

        private static void CollectMotionClips(
            Motion motion,
            ICollection<AnimationClip> dest,
            HashSet<AnimationClip> seen,
            HashSet<BlendTree> visitedBt)
        {
            if(motion == null) return;
            var clip = motion as AnimationClip;
            if(clip != null)
            {
                if(seen.Add(clip)) dest.Add(clip);
                return;
            }
            var bt = motion as BlendTree;
            if(bt == null || !visitedBt.Add(bt)) return;
            ChildMotion[] children = bt.children;
            if(children == null) return;
            for(int i = 0; i < children.Length; i++)
            {
                if(children[i].motion != null)
                    CollectMotionClips(children[i].motion, dest, seen, visitedBt);
            }
        }

        private const string MergeMotionType = "ModularAvatarMergeBlendTree";

        /// <summary>The MA Merge Motion (Blend Tree) components of an avatar. Modular Avatar merges inactive ones too.</summary>
        public static Component[] MergeMotions(GameObject avatar)
        {
            Type type = avatar != null ? MacaronLightAdjuster.MAType(MergeMotionType) : null;
            return type != null ? avatar.GetComponentsInChildren(type, true) : Array.Empty<Component>();
        }

        /// <summary>The blend tree (or clip) of an MA Merge Motion.</summary>
        public static Motion ReadMergeMotion(Component mergeMotion)
        {
            // Modular Avatar 2 replaces the field BlendTree by the property Motion.
            return (MacaronLightAdjuster.GetMember(mergeMotion, "BlendTree") ?? MacaronLightAdjuster.GetMember(mergeMotion, "Motion")) as Motion;
        }

        public static void WriteMergeMotion(Component mergeMotion, Motion motion)
        {
            if(!MacaronLightAdjuster.SetMember(mergeMotion, "BlendTree", motion, false)) MacaronLightAdjuster.SetMember(mergeMotion, "Motion", motion, true);
        }

        /// <summary>The object the curve paths of an MA Merge Animator or MA Merge Motion start at.</summary>
        public static Transform ResolveMergeAnimatorPathRoot(Component mergeAnimator, Transform avatarRoot)
        {
            if(mergeAnimator == null) return avatarRoot;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = mergeAnimator.GetType();
            object modeVal = null;
            FieldInfo fMode = t.GetField("pathMode", flags) ?? t.GetField("PathMode", flags);
            if(fMode != null) modeVal = fMode.GetValue(mergeAnimator);
            else
            {
                PropertyInfo pMode = t.GetProperty("pathMode", flags);
                if(pMode != null) modeVal = pMode.GetValue(mergeAnimator, null);
            }
            // MergeAnimatorPathMode.Relative == 0, Absolute == 1
            if(modeVal != null && Convert.ToInt32(modeVal) == 0)
            {
                Transform basis = mergeAnimator.transform;
                FieldInfo fRel = t.GetField("relativePathRoot", flags) ?? t.GetField("RelativePathRoot", flags);
                object refObj = fRel != null ? fRel.GetValue(mergeAnimator) : null;
                if(refObj != null)
                {
                    MethodInfo getM = refObj.GetType().GetMethod("Get", new[] { typeof(Component) });
                    if(getM != null)
                    {
                        try
                        {
                            var go = getM.Invoke(refObj, new object[] { mergeAnimator }) as GameObject;
                            if(go != null) basis = go.transform;
                        }
                        catch { }
                    }
                }
                return basis;
            }
            return avatarRoot;
        }

        /// <summary>
        /// Collects every AnimationClip on <paramref name="avatar"/> paired with its curve path basis Transform
        /// (handling Animator sub-roots and the Relative vs Absolute path mode of MA Merge Animator / Merge Motion).
        /// </summary>
        public static List<ScopedAnimationClip> CollectAvatarScopedAnimationClips(GameObject avatar)
        {
            var result = new List<ScopedAnimationClip>();
            if(avatar == null) return result;
            var seenPairs = new HashSet<(AnimationClip, Transform)>();
            var scratch = new List<AnimationClip>();
            Type mergeType = FindReflectionType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator", "ModularAvatarMergeAnimator");

            void AddFromController(UnityEngine.Object ctrlObj, Transform pathRoot)
            {
                var rc = ctrlObj as RuntimeAnimatorController;
                if(rc == null || pathRoot == null) return;
                scratch.Clear();
                CollectControllerClips(rc, scratch, new HashSet<AnimationClip>());
                AddScratch(ctrlObj, pathRoot);
            }

            void AddScratch(UnityEngine.Object source, Transform pathRoot)
            {
                for(int i = 0; i < scratch.Count; i++)
                {
                    AnimationClip clip = scratch[i];
                    if(clip != null && seenPairs.Add((clip, pathRoot)))
                        result.Add(new ScopedAnimationClip { Clip = clip, PathRoot = pathRoot, Controller = source });
                }
            }

            foreach(Animator anim in avatar.GetComponentsInChildren<Animator>(true))
            {
                if(anim != null && anim.runtimeAnimatorController != null)
                    AddFromController(anim.runtimeAnimatorController, anim.transform);
            }
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
            foreach(VRCAvatarDescriptor desc in avatar.GetComponentsInChildren<VRCAvatarDescriptor>(true))
            {
                if(desc != null) CollectVrcDescriptorControllers(desc, ctrl => AddFromController(ctrl, desc.transform));
            }
#endif
            if(mergeType != null)
            {
                foreach(Component c in avatar.GetComponentsInChildren(mergeType, true))
                {
                    if(c == null) continue;
                    UnityEngine.Object ctrl = ReadObjectMember(c, "animator");
                    if(ctrl != null) AddFromController(ctrl, ResolveMergeAnimatorPathRoot(c, avatar.transform));
                }
            }
            foreach(Component c in MergeMotions(avatar))
            {
                Motion motion = ReadMergeMotion(c);
                if(motion == null) continue;
                scratch.Clear();
                CollectMotionClips(motion, scratch, new HashSet<AnimationClip>(), new HashSet<BlendTree>());
                AddScratch(motion, ResolveMergeAnimatorPathRoot(c, avatar.transform));
            }
            return result;
        }

        /// <summary>Animation clips on avatar (Animators, VRC descriptor layers, MA Merge Animator, MA Merge Motion),
        /// each once. Clips of an AnimatorOverrideController are the overriding ones.</summary>
        public static List<AnimationClip> CollectAvatarAnimationClips(GameObject avatar)
        {
            var result = new List<AnimationClip>();
            if(avatar == null) return result;
            var seen = new HashSet<AnimationClip>();
            Type mergeType = FindReflectionType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator", "ModularAvatarMergeAnimator");
            Action<UnityEngine.Object> visit = obj =>
            {
                var rc = obj as RuntimeAnimatorController;
                if(rc == null) return;
                CollectControllerClips(rc, result, seen);
            };
            foreach(Animator anim in avatar.GetComponentsInChildren<Animator>(true))
            {
                if(anim != null && anim.runtimeAnimatorController != null) visit(anim.runtimeAnimatorController);
            }
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
            foreach(VRCAvatarDescriptor desc in avatar.GetComponentsInChildren<VRCAvatarDescriptor>(true))
            {
                if(desc != null) CollectVrcDescriptorControllers(desc, visit);
            }
#endif
            if(mergeType != null)
            {
                foreach(Component c in avatar.GetComponentsInChildren(mergeType, true))
                {
                    if(c == null) continue;
                    UnityEngine.Object ctrl = ReadObjectMember(c, "animator");
                    if(ctrl != null) visit(ctrl);
                }
            }
            foreach(Component c in MergeMotions(avatar))
                CollectMotionClips(ReadMergeMotion(c), result, seen, new HashSet<BlendTree>());
            return result;
        }

        private static void CollectComponentAnimatorPaths(Transform root, Type mergeType, Action<string> onPath)
        {
            Action<UnityEngine.Object> visitController = obj =>
            {
                if(obj == null) return;
                string p = AssetDatabase.GetAssetPath(obj);
                if(!string.IsNullOrEmpty(p)) onPath(p);
                var rc = obj as RuntimeAnimatorController;
                foreach(AnimationClip clip in rc != null ? CollectControllerClips(rc) : CollectMotionClips(obj as Motion))
                {
                    if(clip == null) continue;
                    string cp = AssetDatabase.GetAssetPath(clip);
                    if(!string.IsNullOrEmpty(cp)) onPath(cp);
                }
            };

            foreach(Animator anim in root.GetComponentsInChildren<Animator>(true))
            {
                if(anim != null && anim.runtimeAnimatorController != null)
                    visitController(anim.runtimeAnimatorController);
            }
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
            foreach(VRCAvatarDescriptor desc in root.GetComponentsInChildren<VRCAvatarDescriptor>(true))
            {
                if(desc != null) CollectVrcDescriptorControllers(desc, visitController);
            }
#endif
            if(mergeType != null)
            {
                foreach(Component c in root.GetComponentsInChildren(mergeType, true))
                {
                    if(c == null) continue;
                    UnityEngine.Object ctrl = ReadObjectMember(c, "animator");
                    if(ctrl != null) visitController(ctrl);
                }
            }
            foreach(Component c in MergeMotions(root.gameObject)) visitController(ReadMergeMotion(c));
        }

#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
        private static void CollectVrcDescriptorControllers(VRCAvatarDescriptor desc, Action<UnityEngine.Object> onController)
        {
            CollectAnimLayers(desc.baseAnimationLayers, onController);
            CollectAnimLayers(desc.specialAnimationLayers, onController);
        }

        private static void CollectAnimLayers(VRCAvatarDescriptor.CustomAnimLayer[] layers, Action<UnityEngine.Object> onController)
        {
            if(layers == null) return;
            for(int i = 0; i < layers.Length; i++)
            {
                if(layers[i].isDefault || layers[i].animatorController == null) continue;
                onController(layers[i].animatorController);
            }
        }
#endif

        private static readonly Dictionary<(string, string), Type> reflectionTypes = new Dictionary<(string, string), Type>();

        private static Type FindReflectionType(string fullName, string shortName)
        {
            var key = (fullName, shortName);
            if(!reflectionTypes.TryGetValue(key, out Type type))
                reflectionTypes[key] = type = ResolveReflectionType(fullName, shortName);
            return type;
        }

        private static Type ResolveReflectionType(string fullName, string shortName)
        {
            foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType(fullName, false);
                if(t != null) return t;
            }
            foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach(Type t in a.GetTypes())
                    {
                        if(t.Name == shortName) return t;
                    }
                }
                catch(ReflectionTypeLoadException) { }
            }
            return null;
        }

        private static readonly Dictionary<(Type type, string name), MemberInfo> objectMembers =
            new Dictionary<(Type type, string name), MemberInfo>();

        private static UnityEngine.Object ReadObjectMember(object obj, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type type = obj.GetType();
            var key = (type, name);
            MemberInfo member;
            lock (objectMembers)
            {
                if (!objectMembers.TryGetValue(key, out member))
                {
                    member = (MemberInfo)type.GetProperty(name, flags) ?? type.GetField(name, flags);
                    objectMembers.Add(key, member);
                }
            }
            if (member is PropertyInfo property) return property.GetValue(obj, null) as UnityEngine.Object;
            if (member is FieldInfo field) return field.GetValue(obj) as UnityEngine.Object;
            return null;
        }
    }
}
#endif
