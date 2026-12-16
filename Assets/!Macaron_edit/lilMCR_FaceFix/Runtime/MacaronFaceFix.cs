using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.FaceFix
{
    /// <summary>
    /// lilMCR Face Fix: preset-free geometric eyelid and mouth BlendShape repair.
    /// Non-destructive via NDMF by default, with optional BakeBase build mode or permanent disk bake.
    /// Zero runtime overhead: stripped by VRChat SDK via IEditorOnly and removed by NDMF on build.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Face Fix")]
    public sealed class MacaronFaceFix : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const string ObjectName = "lilMCR_FaceFix";

        public enum ApplyMode
        {
            NonDestructive = 0,
            BakeBase = 1,
        }

        [Serializable]
        public struct SavedWeight
        {
            public string name;
            public float weight;
        }

        public SkinnedMeshRenderer faceRenderer;
        public ApplyMode applyMode = ApplyMode.NonDestructive;
        public bool fixEyes = true;
        public bool fixMouth = false;
        public string blinkAnchorOverride = "";
        [Range(0, 4)] public int maskSmoothRings = 2;
        public bool eyeballPenetrationGuard = true;
        [Range(0f, 0.004f)] public float eyeballMargin = 0.0005f;
        public bool includeLowConfidenceTargets = false;
        public bool excludeTriturboManagedShapes = true;

        public List<string> forcedTargets = new List<string>();
        public List<string> excludedTargets = new List<string>();
        public List<string> forcedModifiers = new List<string>();
        public List<string> excludedModifiers = new List<string>();

        // Optional permanent disk-bake state (non-NDMF / manual bake & restore)
        public Mesh permanentBakedMesh;
        public Mesh originalMeshBackup;
        public List<SavedWeight> originalBakedWeights = new List<SavedWeight>();

        public bool IsPermanentBakeActive =>
            permanentBakedMesh != null && faceRenderer != null && faceRenderer.sharedMesh == permanentBakedMesh;
    }
}
