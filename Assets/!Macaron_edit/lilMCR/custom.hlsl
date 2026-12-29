//----------------------------------------------------------------------------------------------------------------------
// Macaron
// Built on the official lilToon custom shader template (lilToon, MIT License, see LICENSE_lilToon.txt).
// Installed next to lilToon as a separate shader; no file of the lilToon package is modified.
//
// NOTE:
// This file is included from the HLSLINCLUDE block of every pass, i.e. BEFORE lilToon writes
// "#define LIL_PASS_xxx" / "#define LIL_OUTLINE". Any pass filtering written here with #if is
// evaluated too early, so pass filtering is done inside custom_insert.hlsl instead.
//----------------------------------------------------------------------------------------------------------------------

#define MCR_INDENT_TESS_SUPPORTED 1

// Breast profile of Skin Press: declared only in its own variants.
#if defined(_MCR_INDENT_BREAST_ON)
    #define MCR_BREAST_CUSTOM_PROPERTIES \
        float _MCR_IndentBreastMode; \
        float _MCR_IndentBreastDepth; \
        float _MCR_IndentBreastSoftness; \
        float _MCR_IndentBreastBulge; \
        float _MCR_IndentBreastPress; \
        float4 _MCR_IndentBreastTint; \
        float4 _MCR_IndentBreastCrease; \
        float4 _MCR_IndentBreastShadow; \
        float4 _MCR_IndentBreastLook; \
        float4 _MCR_IndentBreastFrame; \
        float4 _MCR_IndentSwitched0; \
        float4 _MCR_IndentSwitched1; \
        float4 _MCR_IndentSwitched2; \
        float4 _MCR_IndentSwitched3; \
        float4 _MCR_IndentSwitched4; \
        float4 _MCR_IndentSwitched5;
    #define MCR_BREAST_CUSTOM_UNIFORMS \
        TEXTURE2D(_MCR_IndentBreastShape); \
        uniform float4x4 _VRChatContact_Transforms_MCR_SoftPair[9]; \
        uniform float4 _VRChatContact_Data_MCR_SoftPair[9];
#else
    #define MCR_BREAST_CUSTOM_PROPERTIES
    #define MCR_BREAST_CUSTOM_UNIFORMS
#endif

#if defined(_MCR_INDENT_ON)
    #define MCR_INDENT_CUSTOM_PROPERTIES \
        float _MCR_IndentEnable; \
        float _MCR_IndentAmount; \
        float _MCR_IndentMaxDepth; \
        float _MCR_IndentSoftness; \
        float _MCR_IndentSharpness; \
        float _MCR_IndentBulge; \
        float _MCR_IndentSideSquish; \
        float _MCR_IndentNormalStrength; \
        float _MCR_IndentBackFade; \
        float _MCR_IndentTintStrength; \
        float4 _MCR_IndentTintColor; \
        float _MCR_IndentTintBlend; \
        float _MCR_IndentTintFalloff; \
        float _MCR_IndentCreaseStrength; \
        float4 _MCR_IndentCreaseColor; \
        float _MCR_IndentRadiusScale; \
        float _MCR_IndentPalmScale; \
        float _MCR_IndentCustomRadius; \
        float _MCR_IndentCustomHeight; \
        float _MCR_IndentExcludeOwnHands; \
        float _MCR_IndentShadowIntensity; \
        float4 _MCR_IndentShadowColor; \
        float _MCR_IndentShadowAlbedoTint; \
        float _MCR_IndentShadowSoftness; \
        float _MCR_IndentShadowFalloff; \
        float _MCR_IndentMaskAmount; \
        float _MCR_IndentMaskSource; \
        float _MCR_IndentSoftMask; \
        float _MCR_IndentSoftMin; \
        float _MCR_IndentAdjActive; \
        float _MCR_IndentUV6Ready; \
        float _MCR_IndentTessEnable; \
        float _MCR_IndentTessMaxFactor; \
        float _MCR_IndentTessTargetEdge; \
        float _MCR_IndentTessMode; \
        MCR_BREAST_CUSTOM_PROPERTIES
    #define MCR_INDENT_CUSTOM_TEXTURES \
        TEXTURE2D(_MCR_IndentMask); \
        uniform float4x4 _VRChatContact_Transforms_MCR_Indent[9]; \
        uniform float4 _VRChatContact_Data_MCR_Indent[9]; \
        MCR_BREAST_CUSTOM_UNIFORMS
#else
    #define MCR_INDENT_CUSTOM_PROPERTIES
    #define MCR_INDENT_CUSTOM_TEXTURES
#endif

// Offset Rim, Halftone and Droplets: declared only in the variants that use them, so a material without them compiles to
// the same shader as before. Their keywords exist in the fragment stage only, so they must not be part of $Globals (that
// is, of LIL_CUSTOM_PROPERTIES): Unity takes two constant buffers with the same name and the same size for one buffer. A
// few added floats can make the fragment $Globals as large as the vertex one, whose layout differs, and then one of the
// two stages reads wrong values (for example a black light color). A buffer of their own per look rules that out.
#if defined(_MCR_OFFSET_RIM_ON)
    #define MCR_OFFSET_RIM_CUSTOM_UNIFORMS \
        CBUFFER_START(MCROffsetRim) \
        float4 _MCR_OffsetRimColor; \
        float _MCR_OffsetRimIntensity; \
        float _MCR_OffsetRimSpace; \
        float4 _MCR_OffsetRimDirection; \
        float _MCR_OffsetRimWidth; \
        float _MCR_OffsetRimSoftness; \
        float _MCR_OffsetRimThreshold; \
        float _MCR_OffsetRimAlbedoTint; \
        float _MCR_OffsetRimDual; \
        float4 _MCR_OffsetRimColor2; \
        float _MCR_OffsetRimIntensity2; \
        float4 _MCR_OffsetRimDirection2; \
        float _MCR_OffsetRimBlend; \
        float _MCR_OffsetRimBlendWidth; \
        float _MCR_OffsetRimFollow; \
        float _MCR_OffsetRimGradient; \
        float4 _MCR_OffsetRimGradientRange; \
        float4 _MCR_OffsetRimBody; \
        float _MCR_OffsetRimScale; \
        CBUFFER_END
#else
    #define MCR_OFFSET_RIM_CUSTOM_UNIFORMS
#endif
// _LMP_HALFTONE_ON: the lilMCR PCSS pass draws its shadow with the same halftone.
#if defined(_MCR_HALFTONE_ON) || defined(_LMP_HALFTONE_ON)
    #define MCR_HALFTONE_CUSTOM_UNIFORMS \
        CBUFFER_START(MCRHalftone) \
        float _MCR_HalftoneEnable; \
        float _MCR_HalftoneKind; \
        float4 _MCR_HalftoneColor; \
        float _MCR_HalftoneSize; \
        float _MCR_HalftoneDensity; \
        float _MCR_HalftoneAngle; \
        float _MCR_HalftoneStrength; \
        float _MCR_HalftoneFlat; \
        float _MCR_HalftoneUV; \
        float _MCR_HalftoneLess; \
        float _MCR_HalftoneSoft; \
        float _VRChatMirrorMode; \
        float3 _VRChatMirrorCameraPos; \
        CBUFFER_END
#else
    #define MCR_HALFTONE_CUSTOM_UNIFORMS
#endif
#if defined(_MCR_DROPLET_ON)
    #define MCR_DROPLET_CUSTOM_UNIFORMS \
        CBUFFER_START(MCRDroplet) \
        float _MCR_DropletEnable; \
        float _MCR_DropletBeads; \
        float _MCR_DropletFlow; \
        float _MCR_DropletSize; \
        float _MCR_DropletSpeed; \
        float _MCR_DropletShine; \
        float _MCR_DropletReflect; \
        float _MCR_DropletMaskAmount; \
        CBUFFER_END
#else
    #define MCR_DROPLET_CUSTOM_UNIFORMS
#endif
#if defined(_MCR_DROPLET_ON) && defined(_MCR_MASKS_ON)
    #define MCR_DROPLET_CUSTOM_TEXTURES TEXTURE2D(_MCR_DropletMask);
#else
    #define MCR_DROPLET_CUSTOM_TEXTURES
#endif

#define LIL_CUSTOM_PROPERTIES \
    float _MCR_Active; \
    float4 _MCR_Main2ndTexHSVG; \
    float4 _MCR_Main3rdTexHSVG; \
    float _MCR_FinishGT7; \
    float _MCR_Amount; \
    float4 _MCR_CasterMask_ST; \
    float _MCR_CasterMaskAmount; \
    float4 _MCR_WorldCapture; \
    float4 _MCR_GlobalMask_ST; \
    float _MCR_GlobalMaskAmount; \
    float _MCR_NormalSmooth; \
    float _MCR_FloorBrightness; \
    float4 _MCR_FadeDistance; \
    float _MCR_AlphaAware; \
    float _MCR_AlphaShadowCutoff; \
    float _MCR_OccEnable; \
    float _MCR_OccMethod; \
    float _MCR_OccQuality; \
    float _MCR_OccScreenLOD; \
    float _MCR_OccAmount; \
    float _MCR_OccContrast; \
    float _MCR_OccNoise; \
    float _MCR_BlueNoiseReady; \
    float4 _MCR_OccTintNear; \
    float4 _MCR_OccTintFar; \
    float _MCR_OccAlbedoTint; \
    float _MCR_OccReflection; \
    float _MCR_OccBlend; \
    float _MCR_OccMaskAmount; \
    float _MCR_OccMaskFlip; \
    float _MCR_SSAOReach; \
    float _MCR_SSAODepthReach; \
    float _MCR_SSAOBias; \
    float _MCR_SSAOSpread; \
    float _MCR_SSAOEdgeReject; \
    float _MCR_SoftRadius; \
    float _MCR_SoftFocus; \
    float _MCR_SoftLift; \
    float _MCR_SoftBias; \
    float _MCR_SoftDepthReach; \
    float _MCR_SoftClean; \
    float _MCR_OccReach; \
    float _MCR_OccFocus; \
    float _MCR_OccThickness; \
    float _MCR_OccSoftness; \
    float _MCR_OccAngle; \
    float _MCR_OccScaleMode; \
    float _MCR_GTAOReach; \
    float _MCR_GTAOWideReach; \
    float _MCR_GTAODepthReach; \
    float _MCR_GTAOWideAmount; \
    float _MCR_GTAOSoftness; \
    float _MCR_GTAOFullSteps; \
    float _MCR_ShadowEnable; \
    float _MCR_ShadowIntensity; \
    float4 _MCR_ShadowColor; \
    float _MCR_ShadowAlbedoTint; \
    float _MCR_ShadowEdgeWarmth; \
    float _MCR_ShadowSpace; \
    float4 _MCR_ShadowDirection; \
    float4 _MCR_AvatarBasisX; \
    float4 _MCR_AvatarBasisY; \
    float4 _MCR_AvatarBasisZ; \
    float _MCR_ShadowLength; \
    float _MCR_ShadowQuality; \
    float _MCR_ShadowScreenLOD; \
    float _MCR_ShadowSoftness; \
    float _MCR_ShadowThickness; \
    float4 _MCR_ShadowOffset; \
    float _MCR_ShadowReject; \
    float _MCR_ShadowNormalReject; \
    float _MCR_ShadowBackShade; \
    float _MCR_ShadowJitter; \
    float _MCR_ShadowMaskAmount; \
    float _MCR_AdjActive; \
    float _MCR_AdjLocalOnly; \
    float _MCR_AdjBrightness; \
    float _MCR_AdjFixedBrightness; \
    float _MCR_AdjLightColorInfluence; \
    float _MCR_AdjTemperature; \
    float _MCR_AdjSaturation; \
    float _MCR_AdjLightStrength; \
    float _MCR_AdjLightYaw; \
    float _MCR_AdjLightPitch; \
    float _MCR_AdjShadowStrength; \
    float _MCR_AdjShadowYaw; \
    float _MCR_AdjShadowPitch; \
    float _MCR_AdjShadowLock; \
    float _MCR_AdjShadowLockX; \
    float _MCR_AdjShadowLockZ; \
    float _SrcBlendAlpha; \
    float _DstBlendAlpha; \
    float _BlendOpAlpha; \
    float _DstBlendFA; \
    float _BlendOpFA; \
    float _BlendOpAlphaFA; \
    float _ColorMask; \
    float _ZTest; \
    float _StencilComp; \
    float _StencilWriteMask; \
    float _StencilPass; \
    float _StencilFail; \
    float _StencilZFail; \
    float _MCR_UzuEnable; \
    float _MCR_UzuAmount; \
    float _MCR_UzuBias; \
    float _MCR_UzuBrightness; \
    float _MCR_UzuBackReject; \
    float _MCR_UzuSelf; \
    float _MCR_UzuMaskAmount; \
    float _MCR_UzuIsLocal; \
    float _MCR_LocalOnly; \
    float _MCR_SkinEnable; \
    float _MCR_SkinTiling; \
    float _MCR_SkinDetail; \
    float _MCR_SkinSpecular; \
    float _MCR_SkinSmoothness; \
    float _MCR_SkinSheen; \
    float _MCR_SkinScatter; \
    float4 _MCR_SkinScatterColor; \
    float _MCR_SkinMottle; \
    float4 _MCR_SkinMottleColor; \
    float _MCR_SkinMaskAmount; \
    float _MCR_SkinLilNormal; \
    float _MCR_SkinEven; \
    float _MCR_SkinWide; \
    float _MCR_SkinKind; \
    float _MCR_SkinSize; \
    float _MCR_SkinAniso; \
    float _MCR_SkinSpecTint; \
    float _MCR_DepthRimEnable; \
    float4 _MCR_DepthRimColor; \
    float _MCR_DepthRimIntensity; \
    float _MCR_DepthRimDirection; \
    float _MCR_DepthRimWidth; \
    float _MCR_DepthRimThreshold; \
    float _MCR_DepthRimPower; \
    float _MCR_DepthRimAlbedoTint; \
    float _MCR_DepthRimMaskAmount; \
    float _MCR_SkinCoat; \
    float _MCR_SkinCoatSmoothness; \
    float _MCR_SkinCoatWetDarken; \
    float _MCR_SkinSheer; \
    float4 _MCR_SkinSheerColor; \
    float _MCR_SkinSheerPower; \
    MCR_INDENT_CUSTOM_PROPERTIES

// Textures only (plus optional Skin Press mask and Contact arrays when _MCR_INDENT_ON is compiled).
// Sampled with lilToon's shared sampler (lil_sampler_linear_repeat), so no sampler is added.
// 64x64 blue noise for the occlusion jitter, read with Load (no sampler). D3D11 only: other APIs keep the hash noise
// and do not spend a texture unit on it.
#if defined(SHADER_API_D3D11)
    #define MCR_BLUENOISE_TEXTURE TEXTURE2D(_MCR_BlueNoise);
#else
    #define MCR_BLUENOISE_TEXTURE
#endif

#define LIL_CUSTOM_TEXTURES \
    MCR_BLUENOISE_TEXTURE \
    TEXTURE2D(_MCR_CasterMask); \
    TEXTURE2D(_MCR_GlobalMask); \
    TEXTURE2D(_MCR_OccMask); \
    TEXTURE2D(_MCR_ShadowMask); \
    TEXTURE2D(_MCR_UzuMask); \
    TEXTURE2D(_MCR_SkinTex); \
    TEXTURE2D(_MCR_SkinMask); \
    MCR_OFFSET_RIM_CUSTOM_UNIFORMS \
    MCR_HALFTONE_CUSTOM_UNIFORMS \
    MCR_DROPLET_CUSTOM_UNIFORMS \
    MCR_DROPLET_CUSTOM_TEXTURES \
    MCR_INDENT_CUSTOM_TEXTURES

// Uzumore (vertex stage of the color passes): main UV for its mask and the object-space normal for the facing test.
// Skin Press adds TEXCOORD6 / TANGENT conditionally inside custom_insert.hlsl only when _MCR_INDENT_ON is enabled.
#define LIL_REQUIRE_APP_POSITION
#define LIL_REQUIRE_APP_TEXCOORD0
#define LIL_REQUIRE_APP_NORMAL

// The forward passes need the interpolated vertex normal (fd.origN, Normal Smoothing).
#define LIL_V2F_FORCE_TEXCOORD0
#define LIL_V2F_FORCE_POSITION_WS
#define LIL_V2F_FORCE_NORMAL

// Applied right before fog, so fog is not darkened.
// BEFORE_FOG only exists in the forward passes (normal / lite / fur / gem), never in ShadowCaster / Meta.
// Uzumore first: it darkens what is close to the camera and fades Macaron_Apply's occlusion out there.
#define BEFORE_FOG Macaron_UzumoreFS(fd); Macaron_Apply(fd); Macaron_IndentFS(fd, MCR_INDENT_INPUT_POS_HAND, MCR_INDENT_INPUT_SMOOTH); Macaron_LookFS(fd); Macaron_FinishLook(fd);

// Analytical per-pixel Skin Press normal perturbation and TBN rotation (Plan C):
// Runs after alpha/cutout/dissolve/dither discard and normal maps, and before anisotropy, toon shadow, Skin Detail, reflection, MatCap, and rim.
#define BEFORE_ANISOTROPY Macaron_IndentNormalFS(fd, MCR_INDENT_INPUT_POS_HAND, MCR_INDENT_INPUT_SMOOTH);

// Occlusion on Reflections: remembers the color right before reflection / MatCap and right before emission, so the
// part added in between (reflection, MatCap, rim light, glitter, the Skin highlight) can be occluded separately.
#define BEFORE_REFLECTION Macaron_SkinBegin(fd); Macaron_MarkSpecStart(fd);
#define BEFORE_MATCAP Macaron_MarkSpecStart(fd);
#define BEFORE_EMISSION_1ST Macaron_SkinEnd(fd); Macaron_MarkSpecEnd(fd);

// Light Adjuster (animated by the Macaron Light Adjuster menu; neutral defaults = no change).
// BEFORE_SHADOW: right before lilToon's lighting in the normal / lite / fur forward passes (not Gem).
// BEFORE_OUTLINE_COLOR: the outline, which uses fd.lightColor later.
#define BEFORE_SHADOW Macaron_Adjust(fd);
#define BEFORE_OUTLINE_COLOR Macaron_AdjustLightColor(fd);
