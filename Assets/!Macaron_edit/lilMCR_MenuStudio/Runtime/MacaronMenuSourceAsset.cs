using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Marks a menu Menu Studio turned into objects with the menu asset it came from, so a submenu that links back to
    /// it is not converted again (a loop). Editor-only like the other Menu Studio markers.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class MacaronMenuSourceAsset : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public ScriptableObject asset;   // the VRCExpressionsMenu
    }
}
