#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR
{
    /// <summary>
    /// Tracks build-time material clone provenance per avatar build clone so downstream NDMF passes
    /// (such as Skin Press ApplyMaterialSlots) can trace cloned materials back to their original source material.
    /// Entries are automatically pruned once the temporary build avatar root is destroyed or on assembly reload.
    /// </summary>
    public static class MacaronBuildMaterialMap
    {
        private const int MaxChainDepth = 32;

        private sealed class AvatarEntry
        {
            public GameObject Root;
            public readonly Dictionary<Material, Material> CloneToParent = new Dictionary<Material, Material>();
        }

        private static readonly Dictionary<int, AvatarEntry> s_byAvatarId = new Dictionary<int, AvatarEntry>();
        private static readonly List<int> s_deadIds = new List<int>();
        private static bool s_reloadHooked;

        private static void EnsureReloadHook()
        {
            if(s_reloadHooked) return;
            s_reloadHooked = true;
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
        }

        private static void PruneDeadEntries()
        {
            if(s_byAvatarId.Count == 0) return;
            s_deadIds.Clear();
            foreach(var kv in s_byAvatarId)
            {
                if(kv.Value == null || kv.Value.Root == null)
                    s_deadIds.Add(kv.Key);
            }
            for(int i = 0; i < s_deadIds.Count; i++)
                s_byAvatarId.Remove(s_deadIds[i]);
            s_deadIds.Clear();
        }

        private static AvatarEntry GetOrCreateEntry(GameObject avatarRoot)
        {
            EnsureReloadHook();
            PruneDeadEntries();
            int id = avatarRoot.GetInstanceID();
            AvatarEntry entry;
            if(!s_byAvatarId.TryGetValue(id, out entry) || entry == null || !ReferenceEquals(entry.Root, avatarRoot))
            {
                entry = new AvatarEntry { Root = avatarRoot };
                s_byAvatarId[id] = entry;
            }
            return entry;
        }

        private static bool TryGetEntry(GameObject avatarRoot, out AvatarEntry entry)
        {
            entry = null;
            if(avatarRoot == null || s_byAvatarId.Count == 0) return false;
            int id = avatarRoot.GetInstanceID();
            if(s_byAvatarId.TryGetValue(id, out entry) && entry != null && ReferenceEquals(entry.Root, avatarRoot))
                return true;
            entry = null;
            return false;
        }

        private static bool WouldCreateCycle(Dictionary<Material, Material> cloneToParent, Material source, Material clone)
        {
            Material cur = source;
            for(int depth = 0; cur != null && depth < MaxChainDepth; depth++)
            {
                if(ReferenceEquals(cur, clone)) return true;
                Material parent;
                if(!cloneToParent.TryGetValue(cur, out parent) || ReferenceEquals(parent, cur))
                    break;
                cur = parent;
            }
            return false;
        }

        /// <summary>Records that <paramref name="clone"/> was cloned from <paramref name="source"/> during an avatar build.</summary>
        public static void RecordClone(GameObject avatarRoot, Material source, Material clone)
        {
            if(avatarRoot == null || source == null || clone == null || ReferenceEquals(source, clone)) return;
            AvatarEntry entry = GetOrCreateEntry(avatarRoot);
            if(WouldCreateCycle(entry.CloneToParent, source, clone)) return;
            entry.CloneToParent[clone] = source;
        }

        /// <summary>Records all (source -&gt; clone) pairs produced by a build pass.</summary>
        public static void RecordClones(GameObject avatarRoot, IDictionary<Material, Material> sourceToClone)
        {
            if(avatarRoot == null || sourceToClone == null || sourceToClone.Count == 0) return;
            AvatarEntry entry = GetOrCreateEntry(avatarRoot);
            foreach(var kv in sourceToClone)
            {
                Material src = kv.Key;
                Material copy = kv.Value;
                if(src == null || copy == null || ReferenceEquals(src, copy)) continue;
                if(WouldCreateCycle(entry.CloneToParent, src, copy)) continue;
                entry.CloneToParent[copy] = src;
            }
        }

        /// <summary>
        /// Walks recorded clone links for <paramref name="avatarRoot"/> back to the earliest original material.
        /// Returns <paramref name="material"/> itself if no parent link is recorded.
        /// </summary>
        public static Material ResolveOriginal(GameObject avatarRoot, Material material)
        {
            if(material == null) return null;
            AvatarEntry entry;
            if(!TryGetEntry(avatarRoot, out entry) || entry.CloneToParent.Count == 0) return material;

            Material cur = material;
            HashSet<Material> visited = null;
            for(int depth = 0; depth < MaxChainDepth; depth++)
            {
                Material parent;
                if(!entry.CloneToParent.TryGetValue(cur, out parent) || parent == null || ReferenceEquals(parent, cur))
                    break;
                if(visited == null) visited = new HashSet<Material> { cur };
                if(!visited.Add(parent)) break;
                cur = parent;
            }
            return cur;
        }

        /// <summary>
        /// Returns true if <paramref name="material"/> is <paramref name="expectedOriginal"/> or was cloned
        /// (directly or transitively) from <paramref name="expectedOriginal"/> on <paramref name="avatarRoot"/>.
        /// </summary>
        public static bool IsDerivedFrom(GameObject avatarRoot, Material material, Material expectedOriginal)
        {
            if(material == null || expectedOriginal == null) return false;
            if(material == expectedOriginal) return true;
            AvatarEntry entry;
            if(!TryGetEntry(avatarRoot, out entry) || entry.CloneToParent.Count == 0) return false;

            Material cur = material;
            HashSet<Material> visited = null;
            for(int depth = 0; depth < MaxChainDepth; depth++)
            {
                Material parent;
                if(!entry.CloneToParent.TryGetValue(cur, out parent) || parent == null || ReferenceEquals(parent, cur))
                    break;
                if(parent == expectedOriginal) return true;
                if(visited == null) visited = new HashSet<Material> { cur };
                if(!visited.Add(parent)) break;
                cur = parent;
            }
            return false;
        }

        /// <summary>Removes all recorded clone mappings for a specific build avatar root.</summary>
        public static void Clear(GameObject avatarRoot)
        {
            if(avatarRoot == null) return;
            s_byAvatarId.Remove(avatarRoot.GetInstanceID());
        }

        /// <summary>Clears all recorded clone mappings across all avatar builds.</summary>
        public static void ClearAll()
        {
            s_byAvatarId.Clear();
        }
    }
}
#endif
