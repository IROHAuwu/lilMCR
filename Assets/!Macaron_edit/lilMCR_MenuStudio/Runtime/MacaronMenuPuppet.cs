using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>
    /// 2D stick made by Menu Studio (VRChat Two Axis Puppet). Each drive holds five keys: rest, up, right, down, left.
    /// At build a 2D Freeform Cartesian blend tree mixes them by the two parameters (-1..1).
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/Menu Studio/lilMCR Menu Puppet")]
    public sealed class MacaronMenuPuppet : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const int Rest = 0, Up = 1, Right = 2, Down = 3, Left = 4;

        public string parameterX = "";
        public string parameterY = "";
        public bool saved = true;
        public List<MSDrive> drives = new List<MSDrive>();
    }
}
