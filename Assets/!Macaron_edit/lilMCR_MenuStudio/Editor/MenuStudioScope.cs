using liltoon_MCR;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    internal static class MSScope
    {
        /// <summary>True when a control counts for the parameters. In the editor an avatar that is hidden in the scene
        /// still shows the cost of its upload; a build follows the objects it generates the controls from.</summary>
        public static bool Counts(Behaviour control, bool building)
        {
            if (control == null || !control.enabled) return false;
            if (control.gameObject.activeInHierarchy) return true;
            return !building && MacaronCore.IsActiveInAvatar(control.transform, MacaronCore.FindAvatarRoot(control.transform));
        }
    }
}
