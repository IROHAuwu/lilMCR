using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Marks a menu-only ModularAvatarMenuItem proxy object created by Menu Studio for a lilycalInventory item,
    /// so user-owned empty MA Menu Item objects are never misidentified or destroyed.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class MacaronMenuProxyMarker : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
    }
}
