using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// lilMCR Soft Physics settings, attached under &lt;AvatarRoot&gt;/lilMCR/lilMCR_SoftPhysics.
    /// NDMF applies everything to the build copy; the scene avatar, its meshes and its FX controller are never modified.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Soft Physics")]
    public sealed class MacaronSoftPhysics : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const string ObjectName = "lilMCR_SoftPhysics";

        public SoftQuality quality = SoftQuality.Ultra;
        public SoftFeel feel = SoftFeel.Natural;
        public SoftSliders sliders = SoftSliders.Default();
        public bool skinPress = true;       // Ultra only: hands dent the breasts more softly, and the two sides press each other flat
        public bool divide = true;          // with it: contact tessellation of Skin Press on the same materials, PC only
        public SoftPressLook look = SoftPressLook.Default();
        public SoftMenu menu = SoftMenu.None;      // synced bits are the user's to spend

        [Tooltip("Empty = detect automatically.")]
        public Transform leftBone;
        public Transform rightBone;
        public SkinnedMeshRenderer bodyRenderer;
        public List<Renderer> excludedRenderers = new List<Renderer>();

        /// <summary>Set on the preview's copy: the shape keys are made for the largest amounts, so every slider shows at once.</summary>
        [NonSerialized] public bool wholeRange;
    }
}
