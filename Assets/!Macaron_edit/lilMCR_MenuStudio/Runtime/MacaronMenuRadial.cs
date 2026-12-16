using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// Radial control made by Menu Studio. Sits on the MA Menu Item (Radial Puppet) that drives it. At build a one-state
    /// FX layer plays the drives with Motion Time = the parameter, merged by MA Merge Animator.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/Menu Studio/lilMCR Menu Radial")]
    public sealed class MacaronMenuRadial : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public string parameter = "";
        [Range(0f, 1f)] public float defaultValue = 0f;
        public bool saved = true;
        public List<MSDrive> drives = new List<MSDrive>();
    }
}
