#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace liltoon_MCR
{
    /// <summary>
    /// Tells the modules that a tool put another material file into renderer slots (converted, isolated, receiver copy,
    /// Edge Fade, ...), so that what they stored about the old material goes on with the new one.
    /// </summary>
    public static class MacaronMaterialEvents
    {
        /// <summary>
        /// Avatar root and the pairs (old material, new material). Raised after the slots were written, inside the Undo group
        /// of the tool: subscribers use Undo.RecordObject + PrefabUtility.RecordPrefabInstancePropertyModifications and do not
        /// start or collapse a group. A pair says nothing about which slots changed: see <see cref="Holds"/>.
        /// </summary>
        public static event Action<Transform, IReadOnlyCollection<KeyValuePair<Material, Material>>> MaterialsReplaced;

        /// <summary>Every subscriber is called, also when one of them throws.</summary>
        public static void Notify(Transform avatarRoot, IReadOnlyCollection<KeyValuePair<Material, Material>> replaced)
        {
            Action<Transform, IReadOnlyCollection<KeyValuePair<Material, Material>>> handler = MaterialsReplaced;
            if (handler == null || avatarRoot == null || replaced == null || replaced.Count == 0) return;
            foreach (Delegate listener in handler.GetInvocationList())
            {
                try { ((Action<Transform, IReadOnlyCollection<KeyValuePair<Material, Material>>>)listener)(avatarRoot, replaced); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        /// <summary>One material of one renderer was replaced.</summary>
        public static void Notify(Renderer renderer, Material previous, Material current)
        {
            if (renderer == null || previous == null || current == null || previous == current) return;
            Notify(MacaronCore.FindAvatarRoot(renderer.transform), new[] { new KeyValuePair<Material, Material>(previous, current) });
        }

        /// <summary>True when the slot holds the material now (or a preview of it).</summary>
        public static bool Holds(Renderer renderer, int slot, Material material)
        {
            if (renderer == null || material == null || slot < 0) return false;
            Material[] materials = renderer.sharedMaterials;
            return slot < materials.Length && MacaronCore.UnwrapPreviewMaterial(materials[slot]) == material;
        }
    }
}
#endif
