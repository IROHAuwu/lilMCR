using UnityEngine;
using VRC.SDKBase;

namespace liltoon_MCR
{
    /// <summary>
    /// lilMCR Param Compressor (non-destructive).
    /// Put on any object under the avatar (the "lilMCR Param Compressor" prefab does this). Nothing happens in the
    /// editor: while uploading, after Modular Avatar has merged everything, the NDMF pass checks the synced parameter
    /// cost and, only when it is over VRChat's limit, optimizes it:
    ///  - On VRChat SDK 3.10.6+: prioritizes zero-latency official variable bit width reduction (never adds an FX layer
    ///    when native reduction fits within 256 bits; optional turn-taking fallback is opt-in).
    ///  - On VRChat SDK &lt; 3.10.6: automatically falls back to legacy turn-taking (time-division) compression.
    /// Avatars that are already within the limit are not changed. Delete the object to undo.
    ///
    /// Based on ND Parameter Compressor (sakuraimikoto33, MIT), itself based on Laura's Param Compressor (MIT).
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Param Compressor")]
    public class MacaronParamCompressor : MonoBehaviour, IEditorOnly
    {
        [Tooltip("Upper limit of sync steps (turns). The fewest steps that fit within the limit are used; more steps = more delay for other players.")]
        [Range(2, 32)]
        public int maxSyncSteps = 8;

        [Tooltip("Never compress Bool parameters (time-division mode only).")]
        public bool excludeBools;
        [Tooltip("Never optimize or compress Int parameters.")]
        public bool excludeInts;
        [Tooltip("Never optimize or compress Float parameters.")]
        public bool excludeFloats;

        [Tooltip("Exact parameter names that are never optimized or compressed.")]
        public string[] excludedNames = new string[0];

        [Tooltip("Parameters whose name starts with one of these are never optimized or compressed.")]
        public string[] excludedPrefixes = new string[0];
        [Tooltip("Parameters whose name ends with one of these are never optimized or compressed.")]
        public string[] excludedSuffixes = new string[0];

        [Tooltip("On VRChat SDK 3.10.6+, prioritize zero-latency native variable bit width optimization before considering time-division compression.")]
        public bool useNativeVariableWidth = true;

        [Tooltip("Allow native optimization of safe [0, 1] Float parameters (unsigned 7-bit) and progressive step-down when still over 256 bits.")]
        public bool optimizeFloatBitWidth = true;

        [Tooltip("Minimum bit width allowed when progressively reducing Float parameters during native optimization.")]
        [Range(4, 8)]
        public int minFloatBitWidth = 6;

        [Tooltip("On VRChat SDK 3.10.6+, if usage still exceeds 256 bits after native optimization, automatically fall back to turn-taking compression for the remaining overflow (adds sync delay and Interest System desync risk). Uncheck for native-only mode. Ignored on SDK < 3.10.6.")]
        public bool allowTimeDivisionFallback = true;

        private void OnValidate()
        {
            maxSyncSteps = Mathf.Clamp(maxSyncSteps, 2, 32);
            minFloatBitWidth = minFloatBitWidth <= 0 ? 6 : Mathf.Clamp(minFloatBitWidth, 4, 8);
        }
    }
}
