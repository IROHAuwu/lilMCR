using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Cycle button made by Menu Studio: each press moves an Int parameter to the next state (wrapping), and each state
    /// shows its own values of the drives (one key per state). Takes one slot and one Int.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/Menu Studio/lilMCR Menu Cycle")]
    public sealed class MacaronMenuCycle : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        /// <summary>Int parameter holding the current state (synced, saved).</summary>
        public string parameter = "";
        public bool saved = true;
        public List<string> stateNames = new List<string> { "A", "B" };
        public List<MSDrive> drives = new List<MSDrive>();

        /// <summary>The Button control's own parameter (local, pressed = 1).</summary>
        public string PressParameter { get { return parameter + "_Next"; } }
    }
}
