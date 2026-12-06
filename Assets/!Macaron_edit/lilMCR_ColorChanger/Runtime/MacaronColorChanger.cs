using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Color Changer")]
    public class MacaronColorChanger : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const int CurrentVersion = 1;
        [HideInInspector] public int version = CurrentVersion;

        public const string HolderName = "lilMCR_ColorChanger";

        [Tooltip("The avatar or outfit to recolor. Empty = this object.")]
        public Transform scope;

        public GameObject Scope { get { return scope != null ? scope.gameObject : gameObject; } }

        public static MacaronColorChanger FindFor(GameObject go)
        {
            if(go == null) return null;
            var own = go.GetComponent<MacaronColorChanger>();
            if(own != null && own.scope == null) return own;
            foreach(var c in go.GetComponentsInChildren<MacaronColorChanger>(true))
                if(c.Scope == go) return c;
            return null;
        }

        public CCMaterialRule[] materialRules = new CCMaterialRule[0];
        public CCOutfitSettings outfit = new CCOutfitSettings();
        public CCHairSettings hair = new CCHairSettings();
        public CCEyeSettings eyes = new CCEyeSettings();
        public List<CCPartGroup> partGroups = new List<CCPartGroup>();
    }

    [Serializable]
    public class CCPartRef
    {
        public string path;
        public int submesh;
        public int part;
    }

    [Serializable]
    public class CCPartGroup : CCMeshColor
    {
        public bool hair;
        public bool onTop;
        public List<CCPartRef> parts = new List<CCPartRef>();
    }

    [Serializable]
    public class CCMeshColor
    {
        public bool enabled = true;
        public Color color = new Color(0.95f, 0.55f, 0.70f, 1f);
        public bool gradient;
        public Color colorB = new Color(0.55f, 0.60f, 0.95f, 1f);
        [Range(0f, 1f)] public float start = 0.2f;
        [Range(0f, 1f)] public float end = 0.8f;
        public bool perMesh;
        [Range(0f, 1f)] public float lightness = 0.85f;
        [Range(0f, 2f)] public float shading = 1f;
        public bool keepWhite;
        public string label;
    }

    public enum CCCategory
    {
        Outfit = 0,
        Hair = 1,
        EarTail = 2,
        Eye = 3,
        Lash = 4,
        Brow = 5,
        Skip = 6,
    }

    [Serializable]
    public class CCMaterialRule
    {
        public string key;
        public string displayName;
        public CCCategory category;
    }

    // Palette slot a color family is recolored to. Values are stored in saved overrides; keep them stable.
    public enum CCRole
    {
        Auto = -1,
        Base = 0,
        Pair = 1,
        Pop = 2,
        Detail = 3,
        Lock = 4,
    }

    [Serializable]
    public class CCFamilyOverride
    {
        public string key;
        public CCRole role = CCRole.Auto;
        public bool useColor;
        public Color color = Color.white;
    }

    [Serializable]
    public class CCOutfitSettings
    {
        public bool enabled;
        public string paletteName = "";
        public Color baseColor = new Color(0.55f, 0.62f, 0.86f, 1f);
        public Color pair = new Color(0.92f, 0.93f, 0.97f, 1f);
        public Color pop = new Color(0.86f, 0.55f, 0.72f, 1f);
        public Color detail = new Color(0.30f, 0.32f, 0.45f, 1f);

        [Range(0f, 1f)] public float lightness = 0.85f;
        [Range(-0.5f, 0.5f)] public float brightness;
        [Range(0f, 2f)] public float contrast = 1f;
        [Range(0f, 2f)] public float saturation = 1f;
        [Range(0f, 1f)] public float neutralTint = 0.5f;
        // 0 = small fittings follow their part, 1 = pop color, 2 = detail color, 3 = unchanged.
        public int ornamentMode = 1;
        public bool protectMetal = true;
        public bool protectSkin;
        // When one color covers most of what is visible, give some of its smaller garments the Pair / Pop color.
        public bool balanceParts = true;
        // Set for hair recolored by its color layout with automatic streaks: small strands may take an accent
        // even when they are white or silver.
        [NonSerialized] public bool streaks;
        // How readily black / white / grey areas take a palette color: 0 never, 1 always.
        [Range(0f, 1f)] public float neutralUse = 0.5f;
        [Range(0f, 1f)] public float dyeLight;
        public bool linkColorProperties = true;

        public bool customized;

        public List<CCFamilyOverride> overrides = new List<CCFamilyOverride>();
        public List<string> keptParts = new List<string>();

        public Color Get(int role)
        {
            switch(role)
            {
                case 0: return baseColor;
                case 1: return pair;
                case 2: return pop;
                default: return detail;
            }
        }

        public void Set(int role, Color c)
        {
            switch(role)
            {
                case 0: baseColor = c; break;
                case 1: pair = c; break;
                case 2: pop = c; break;
                default: detail = c; break;
            }
        }
    }

    public enum CCGradientKind
    {
        Tips = 0,
        Hem = 1,
        LeftRight = 2,
        FrontBack = 3,
    }

    [Serializable]
    public class CCGradient
    {
        public bool enabled = true;
        public CCGradientKind kind = CCGradientKind.Tips;
        public bool keepA = true;
        public Color colorA = Color.white;
        public bool keepB;
        public Color colorB = new Color(0.95f, 0.6f, 0.75f, 1f);
        [Range(0f, 1f)] public float start = 0.4f;
        [Range(0f, 1f)] public float end = 0.95f;
        [Range(0f, 1f)] public float strength = 1f;
        public bool includeEarTail;
        public bool perMesh;
    }

    [Serializable]
    public class CCHairSettings
    {
        public bool enabled;
        public bool recolor = true;
        public Color color = new Color(0.62f, 0.56f, 0.86f, 1f);
        [Range(0f, 2f)] public float shading = 1f;
        [Range(0f, 1f)] public float lightness = 1f;
        [Range(-0.5f, 0.5f)] public float brightness;
        [Range(0f, 2f)] public float contrast = 1f;
        [Range(0f, 2f)] public float saturation = 1f;
        public int earTailMode;
        public Color earTailColor = new Color(0.62f, 0.56f, 0.86f, 1f);

        public bool inner;
        public Color innerColor = new Color(0.40f, 0.78f, 0.86f, 1f);
        [Range(0f, 1f)] public float innerSoftness = 0.5f;
        [Range(-1f, 1f)] public float innerRange;

        public List<CCGradient> gradients = new List<CCGradient>();
        public const int MaxGradients = 8;

        public int mode;
        // Automatic streaks: a few thin strands, in mirrored pairs, take the Pop / Pair color.
        public bool autoStreaks;
        public List<CCFamilyOverride> colorOverrides = new List<CCFamilyOverride>();

        public Color pop = new Color(0.96f, 0.68f, 0.80f, 1f);
        public string paletteName;
    }

    [Serializable]
    public class CCEyeSettings
    {
        public bool recolor;
        public Color top = new Color(0.45f, 0.70f, 0.95f, 1f);
        public bool twoTone;
        public Color bottom = new Color(0.80f, 0.55f, 0.90f, 1f);
        public bool oddEye;
        public Color rightTop = new Color(0.95f, 0.70f, 0.35f, 1f);
        public Color rightBottom = new Color(0.95f, 0.45f, 0.40f, 1f);
        [Range(0f, 1f)] public float lightness = 0.85f;
        [Range(0f, 2f)] public float shading = 1f;
        [Range(-0.5f, 0.5f)] public float brightness;
        [Range(0f, 2f)] public float contrast = 1f;
        [Range(0f, 2f)] public float saturation = 1f;

        public int lashMode;
        public Color lashColor = new Color(0.25f, 0.20f, 0.30f, 1f);
        public int browMode;
        public Color browColor = new Color(0.35f, 0.28f, 0.35f, 1f);
    }
}
