#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace lilMCR.PCSS
{
    // Editor-only synchronization; shader values remain serialized on each material.
    public static class LilMCRPcssSharedShadow
    {
        public const string Property = "_lilMCRPCSS_SelfOnly";
        public static List<Material> Materials(GameObject avatar)
        {
            return Switchable(LilMCRPcssSetup.AvatarPcssMaterials(avatar));
        }
        private static List<Material> Switchable(List<Material> materials)
        {
            return materials.FindAll(m => LilMCRPcssSetup.IsPcss(m) && m.HasProperty(Property));
        }
        public static bool Get(GameObject avatar)
        {
            var materials = Switchable(LilMCRPcssSetup.AvatarMaterials(avatar));
            return materials.Count == 0 || materials[0].GetFloat(Property) > 0.5f;
        }
        public static void Set(IEnumerable<Material> seeds, bool enabled)
        {
            var seedSet = new HashSet<Material>(seeds.Where(m => m != null && m.HasProperty(Property)));
            if(seedSet.Count == 0) return;

            var matchedRoots = new HashSet<GameObject>();
            foreach(var renderer in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if(EditorUtility.IsPersistent(renderer) || !renderer.gameObject.scene.IsValid()) continue;
                if(!renderer.sharedMaterials.Any(seedSet.Contains)) continue;
                if(liltoon_MCR.MacaronCore.IsNdmfPreviewObject(renderer.gameObject)) continue;
                // The dedicated rig identifies the configured root even without the SDK.
                Transform root = null;
                for(var t = renderer.transform; t != null; t = t.parent)
                    if(LilMCRPcssSetup.FindLight(t.gameObject) != null) { root = t; break; }
                if(root == null) root = LilMCRPcssSetup.FindAvatarRoot(renderer.transform);
                if(root != null) matchedRoots.Add(root.gameObject);
            }

            if(matchedRoots.Count == 1)
            {
                var owner = matchedRoots.First();
                var ownerMaterials = new HashSet<Material>(Materials(owner));
                if(seedSet.All(ownerMaterials.Contains))
                {
                    var seedPaths = new HashSet<string>(
                        seedSet.Select(AssetDatabase.GetAssetPath).Where(p => !string.IsNullOrEmpty(p)),
                        System.StringComparer.Ordinal);
                    if(seedPaths.Count == 0 || liltoon_MCR.MacaronCore.FindExternallyReferencedAssets(owner, seedPaths).Count == 0)
                    {
                        SetForAvatar(owner, enabled);
                        return;
                    }
                }
            }

            float want = enabled ? 1f : 0f;
            var edits = seedSet.Where(m => m.GetFloat(Property) != want).ToArray();
            if(edits.Length == 0) return;
            Undo.RecordObjects(edits, "lilMCR PCSS Shared Self Shadow");
            foreach(var material in edits)
            {
                material.SetFloat(Property, want);
                EditorUtility.SetDirty(material);
            }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
        public static void SetForAvatar(GameObject avatar, bool enabled)
        {
            if(avatar == null) return;
            var materials = Materials(avatar);
            if(materials.Count == 0) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR PCSS Shared Self Shadow");
            int group = Undo.GetCurrentGroup();

            var targets = LilMCRPcssSetup.IsolateSharedMaterials(avatar, materials, "lilMCR PCSS Shared Self Shadow");
            float want = enabled ? 1f : 0f;
            var edits = targets.Where(m => m != null && m.HasProperty(Property) && m.GetFloat(Property) != want).ToArray();
            if(edits.Length > 0)
            {
                Undo.RecordObjects(edits, "lilMCR PCSS Shared Self Shadow");
                foreach(var material in edits)
                {
                    material.SetFloat(Property, want);
                    EditorUtility.SetDirty(material);
                }
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
            Undo.CollapseUndoOperations(group);
        }
        /// <param name="worn">LilMCRPcssSetup.AvatarMaterials of the avatar, which the windows already have.</param>
        public static bool Draw(GameObject avatar, bool fallback, List<Material> worn)
        {
            var materials = Switchable(worn);
            bool value = materials.Count == 0 ? fallback : materials[0].GetFloat(Property) > 0.5f;
            EditorGUI.showMixedValue = materials.Any(m => (m.GetFloat(Property) > 0.5f) != value);
            EditorGUI.BeginChangeCheck();
            GUIContent label = new GUIContent(PcssText.S("僅自身陰影"), PcssText.S("角色共用：修改此項會同步所有 PCSS 材質。"));
            bool next = EditorGUILayout.Toggle(label, value);
            bool changed = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = false;
            if(changed) SetForAvatar(avatar, next);
            return next;
        }
    }
}
#endif
