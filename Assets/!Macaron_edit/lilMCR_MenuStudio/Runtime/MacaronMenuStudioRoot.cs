using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Marks the object that holds the avatar's own menu as MA Menu Items (made by Menu Studio, or an MA "Extract menu"
    /// object adopted by it). Menu Studio edits this tree; everything else in the menu comes from accessories.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/Menu Studio/lilMCR Menu Studio Root")]
    public sealed class MacaronMenuStudioRoot : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
    }
}
