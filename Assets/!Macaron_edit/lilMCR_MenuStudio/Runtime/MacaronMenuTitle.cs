using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Center title of one radial page. Put on a MA Menu Item (Sub Menu) object for that submenu, or anywhere else
    /// (no Menu Item on the same object) for the root page. At build the title is written into the name of the control
    /// that ends up straight below the center, pushed up with &lt;voffset&gt;. VRChat shows it; Gesture Manager does not.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/Menu Studio/lilMCR Menu Title")]
    public sealed class MacaronMenuTitle : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public bool titleEnabled = true;
        [Multiline] public string text = "";
        public Color color = Color.white;
        public bool bold = true;
        public int size = 23;
        /// <summary>Vertical offset in em. 24.5 fits size 23 on an 8-control page (VRChat, 2023).</summary>
        public float voffsetEm = 24.5f;
        /// <summary>-1 = automatic (the control nearest straight down). Otherwise the control index on the first page.</summary>
        public int slotOverride = -1;
    }
}
