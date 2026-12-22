#ifndef LMP_DEPTH_INCLUDED
#define LMP_DEPTH_INCLUDED
// Affine shadow-depth packing for the dedicated light. One light, unchanged UV/w.
//
// Material variables of the add-on. The generator puts LMP_PCSS_PROPERTIES at the front of Macaron's
// LIL_CUSTOM_PROPERTIES, so lilToon declares them inside its per-material CBUFFER (official custom shader rule).
// The macro is expanded later, inside lil_common_input.hlsl, so defining it after custom.hlsl's macro is fine.
// Shadow Pattern, Transmission and Halftone variables exist only in the variants that use them.
#if defined(_LMP_PATTERN_ON)
    #define LMP_PATTERN_PROPERTIES \
        float _lilMCRPCSS_Pattern; \
        float _lilMCRPCSS_PatternKind; \
        float _lilMCRPCSS_PatternDensity; \
        float _lilMCRPCSS_PatternStrength; \
        float _lilMCRPCSS_PatternSize; \
        float _lilMCRPCSS_PatternAngle; \
        float4 _lilMCRPCSS_PatternOffset; \
        float4 _lilMCRPCSS_PatternScroll; \
        float _lilMCRPCSS_PatternBackPlain;
#else
    #define LMP_PATTERN_PROPERTIES
#endif
#if defined(_LMP_TRANS_ON)
    #define LMP_TRANS_PROPERTIES \
        float _lilMCRPCSS_Trans; \
        float4 _lilMCRPCSS_TransColor; \
        float _lilMCRPCSS_TransStrength; \
        float _lilMCRPCSS_TransDepth; \
        float _lilMCRPCSS_TransMaskAmount;
#else
    #define LMP_TRANS_PROPERTIES
#endif
#if defined(_LMP_HALFTONE_ON)
    #define LMP_HALFTONE_PROPERTIES \
        float _lilMCRPCSS_Halftone;
#else
    #define LMP_HALFTONE_PROPERTIES
#endif
#define LMP_PCSS_PROPERTIES \
    float _lilMCRPCSS_Enable; \
    float _lilMCRPCSS_LightId; \
    float _lilMCRPCSS_SelfOnly; \
    float4 _lilMCRPCSS_Projection; \
    float4 _lilMCRPCSS_ShadowColor; \
    float _lilMCRPCSS_AlbedoTint; \
    float _lilMCRPCSS_ShadowSaturation; \
    float _lilMCRPCSS_Strength; \
    float4 _lilMCRPCSS_PenumbraColor; \
    float4 _lilMCRPCSS_PenumbraColor2; \
    float _lilMCRPCSS_PenumbraTint; \
    float _lilMCRPCSS_PenumbraAlbedo; \
    float _lilMCRPCSS_PenumbraSaturation; \
    float _lilMCRPCSS_BackShadow; \
    float _lilMCRPCSS_Mode; \
    float _lilMCRPCSS_LightSize; \
    float _lilMCRPCSS_BlockerRange; \
    float _lilMCRPCSS_MinBlur; \
    float _lilMCRPCSS_Quality; \
    float _lilMCRPCSS_ScreenLOD; \
    float _lilMCRPCSS_NormalBias; \
    float _lilMCRPCSS_DepthBias; \
    float _lilMCRPCSS_ConeEdge; \
    float _lilMCRPCSS_Reach; \
    float _lilMCRPCSS_MaxLevel; \
    float _lilMCRPCSS_MaskAmount; \
    float _lilMCRPCSS_CasterMaskAmount; \
    LMP_PATTERN_PROPERTIES \
    LMP_TRANS_PROPERTIES \
    LMP_HALFTONE_PROPERTIES

#endif
