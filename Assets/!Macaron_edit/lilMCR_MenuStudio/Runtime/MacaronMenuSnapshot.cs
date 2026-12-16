using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Snapshot button made by Menu Studio: one press sets many menu parameters at once (an outfit, or everything back to
    /// its default). Built as a VRC Avatar Parameter Driver, so it also switches parameters of other MA accessories.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/Menu Studio/lilMCR Menu Snapshot")]
    public sealed class MacaronMenuSnapshot : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        /// <summary>The Button control's own parameter (local, pressed = 1).</summary>
        public string pressParameter = "";
        public List<MSParamValue> values = new List<MSParamValue>();
    }
}
