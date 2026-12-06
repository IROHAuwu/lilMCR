using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    [CreateAssetMenu(menuName = "lilMCR/Color Set", fileName = "Palette")]
    public class MacaronColorSet : ScriptableObject
    {
        public string displayName = "";
        public Color baseColor = Color.white;
        public Color pair = Color.white;
        public Color pop = Color.white;
        public Color detail = Color.white;
    }
}
