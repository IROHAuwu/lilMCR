using System;
using System.Collections.Generic;
using UnityEngine;

namespace Macaron.Hair
{
    /// <summary>One hair renderer and the material slots of it that count as hair (bit i = slot i).</summary>
    [Serializable]
    public sealed class HairTarget
    {
        public Renderer renderer;
        public int slots = -1;

        public bool Has(int slot) { return slot >= 0 && slot < 32 && (slots & (1 << slot)) != 0; }
    }

    /// <summary>Selected triangles (triangle numbers inside the sub mesh) of one face sub mesh.</summary>
    [Serializable]
    public sealed class FaceSelection
    {
        public int subMesh;
        public int triangleCount;               // sub mesh size when the selection was made (mesh change check)
        public int[] triangles = Array.Empty<int>();
    }

    /// <summary>
    /// lilMCR Sheer Hair: eyes / brows seen through the bangs, and a fake hair shadow on the face that is never drawn
    /// over the hair. Lives on its own child object of the avatar ("lilMCR_SheerHair"). Everything is applied by NDMF at
    /// build time (and shown live by NDMF preview); the scene avatar is never modified.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Sheer Hair")]
    public sealed class MacaronSheerHair : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const string ObjectName = "lilMCR_SheerHair";

        public Renderer face;
        public List<HairTarget> hair = new List<HairTarget>();

        // Sheer
        public bool sheerBangs = true;
        public List<FaceSelection> selection = new List<FaceSelection>();
        [Range(0f, 1f)] public float hairOpacity = 0.5f;
        public bool angleFade = true;
        [Range(0f, 89f)] public float fadeStart = 30f;
        [Range(1f, 90f)] public float fadeEnd = 60f;
        // The bangs turn opaque again where the eye / brow material itself is transparent. Off in components saved before this setting existed.
        public bool followFade;
        public bool areaOcclusionOff = true;    // lilMCR: no occlusion / contact shadow inside the sheer area

        // Fake shadow
        public bool castShadow;                  // off by default: the hair's own lilToon FakeShadow, if any, is kept
        public int receiverSlots = 1;
        // Default shadow: soft pink tone, pushed slightly down / forward.
        public Color shadowTint = new Color(0.906f, 0.812f, 0.871f, 1f);
        public Texture shadowTexture;
        public Vector3 shadowDirection = new Vector3(-0.11f, 0f, 0.6f);
        [Range(0f, 0.03f)] public float shadowOffset = 0.002f;
        public bool shadowUseHairAlpha = true;
        public bool receiverContactShadowOff;   // lilMCR: contact shadow off on the receiving face materials

        void Reset() { followFade = true; }

        public bool IsReceiver(int slot) { return slot >= 0 && slot < 32 && (receiverSlots & (1 << slot)) != 0; }

        public int SelectedTriangleCount()
        {
            int n = 0;
            if (selection != null) foreach (var s in selection) if (s != null && s.triangles != null) n += s.triangles.Length;
            return n;
        }
    }
}
