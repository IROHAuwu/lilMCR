#ifndef MACARON_CUSTOM_INSERT_INCLUDED
#define MACARON_CUSTOM_INSERT_INCLUDED
// Macaron
//
// Screen-space occlusion (SSAO / Ray March) and a contact shadow toward a fixed light direction for lilToon,
// applied right before fog (Macaron_Apply). The Light Adjuster (Macaron_Adjust) changes lilToon's light color,
// the base color saturation and the main light direction from the avatar menu.
//
// VR: every screen position is converted to an eye-local pixel first, so double-wide Single Pass Stereo and
// Single Pass Instanced depth textures are both read at the right place.


// lilToon 2.4.1 uses LIL_GET_SUBTEX only for Main 2nd/3rd here. Keep the original
// sampler, decal UVs and alpha, and correct the sampled RGB before tint/blending.
// Based on lil_common_macro.hlsl (lilToon, MIT; see LICENSE_lilToon.txt).
#include "mcr_layer_tone.hlsl"
#if (defined(LIL_FEATURE_MAIN2ND) || defined(LIL_FEATURE_MAIN3RD)) && !defined(LIL_LITE) && defined(LIL_GET_SUBTEX)
    #undef LIL_GET_SUBTEX
    #if defined(LIL_WITHOUT_ANIMATION)
        #define MCR_SAMPLE_LAYER(tex,uv) lilGetSubTexWithoutAnimation(tex, tex##_ST, tex##_ScrollRotate, tex##Angle, uv, 1, tex##IsDecal, tex##IsLeftOnly, tex##IsRightOnly, tex##ShouldCopy, tex##ShouldFlipMirror, tex##ShouldFlipCopy, tex##IsMSDF, fd.isRightHand, tex##DecalAnimation, tex##DecalSubParam LIL_SAMP_IN(sampler##tex))
    #else
        #define MCR_SAMPLE_LAYER(tex,uv) lilGetSubTex(tex, tex##_ST, tex##_ScrollRotate, tex##Angle, uv, fd.nv, tex##IsDecal, tex##IsLeftOnly, tex##IsRightOnly, tex##ShouldCopy, tex##ShouldFlipMirror, tex##ShouldFlipCopy, tex##IsMSDF, fd.isRightHand, tex##DecalAnimation, tex##DecalSubParam LIL_SAMP_IN(sampler##tex))
    #endif
    #define LIL_GET_SUBTEX(tex,uv) McrApplyLayerTone(MCR_SAMPLE_LAYER(tex,uv), _MCR##tex##HSVG)
#endif

#include "mcr_world_capture_match.hlsl"
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && !defined(LIL_FAKESHADOW) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS)
    #include "mcr_indent.hlsl"
#endif

// Main texture UV (tiling / offset, scroll and rotation), the space the Mask Generator and the capture pass use.
float2 Macaron_MainUV(float2 uv0)
{
// FakeShadow has the main texture but no scroll / rotation property.
#if (defined(LIL_FEATURE_ANIMATE_MAIN_UV) || defined(LIL_LITE)) && !defined(LIL_FAKESHADOW)
    return lilCalcUV(uv0, _MainTex_ST, _MainTex_ScrollRotate);
#else
    return uv0 * _MainTex_ST.xy + _MainTex_ST.zw;
#endif
}

// Caster mask, independent of the receiver / effect masks. It clips the shadow / depth passes; orthographic world capture
// uses its own dedicated pass (mcr_world_capture.hlsl). uv = main texture UV (Macaron_MainUV).
void Macaron_CasterMask(float2 uv)
{
#if defined(LIL_PASS_SHADOWCASTER) || defined(LIL_PASS_DEPTHONLY) || defined(LIL_PASS_DEPTHNORMALS)
    if(!Macaron_LocalVisible()) return;
    if(_MCR_CasterMaskAmount > 0.0)
    {
        float mask = LIL_SAMPLE_2D(_MCR_CasterMask, lil_sampler_linear_repeat,
            uv * _MCR_CasterMask_ST.xy + _MCR_CasterMask_ST.zw).r;
        clip(lerp(1.0, mask, saturate(_MCR_CasterMaskAmount)) - 0.5);
    }
#endif
}
// Outline materials and the camera depth texture
//
// An outline material has a single ShadowCaster pass, the outline one, which pushes the whole mesh out by the outline
// width. BRP renders the camera depth texture with it, so SSAO / GTAO / Ray March and the contact shadow would see a
// shell a few millimeters in front of the real surface (dark rims along every silhouette). For the camera depth texture
// only, the mesh is written at its real position (the shell is undone); light shadow maps keep lilToon's outline.
//   The camera depth render is the only ShadowCaster render whose view sits at the camera (light shadow maps look from
//   the light). Under stereo matrices, compare against the active eye position so large avatar scaling works too.
#if defined(LIL_PASS_SHADOWCASTER)
bool Macaron_IsCameraDepthView()
{
    float3x3 rot = (float3x3)LIL_MATRIX_V;
    float3 viewPos = -mul(transpose(rot), LIL_MATRIX_V._m03_m13_m23);
#if defined(USING_STEREO_MATRICES)
    float3 d = viewPos - unity_StereoWorldSpaceCameraPos[unity_StereoEyeIndex];
#else
    float3 d = viewPos - _WorldSpaceCameraPos;
#endif
    return abs(LIL_MATRIX_P._m33) < 0.5 && dot(d, d) < 0.0001;
}
#endif

#if defined(LIL_OUTLINE) && defined(LIL_PASS_SHADOWCASTER)
static float4 mcrMeshPositionOS = 0.0;

// After optional Contact Indent and before lilToon's outline offset: remember the base position.
// After it: put it back for the camera depth texture, in the input too, since the shadow caster clip position is built from it.
#define LIL_CUSTOM_VERTEX_WS if(Macaron_IsCameraDepthView()) { input.positionOS = mcrMeshPositionOS; vertexInput = lilGetVertexPositionInputs(mcrMeshPositionOS); }
#endif

// Semi-transparent materials and the camera depth texture
//
// lilToon's Transparent shaders carry RenderType = TransparentCutout so they can still cast shadows; BRP therefore
// renders them into _CameraDepthTexture via ShadowCaster, where perspective views skip lilToon's dither and fall back
// to a hard binary clip at _SubpassCutoff (default 0.5).
//   For the camera depth texture only, remap alpha above _MCR_AlphaShadowCutoff into coverage 0..1 and apply 8x8 Bayer
// ordered dithering (64 levels): smooth gradient with uniform dot spacing (no white-noise needles).
// Because 8x8 Bayer is recursive, every (x % 4 == 0, y % 4 == 3) slot holds 60..63/64 (>= 0.945) and every
// (x % 4 == 2, y % 4 == 1) slot holds 56..59/64 (>= 0.883), matching MCR_ReadOpaqueDepth directly.
#if (defined(LIL_PASS_SHADOWCASTER) || defined(LIL_PASS_DEPTHONLY) || defined(LIL_PASS_DEPTHNORMALS)) && defined(LIL_RENDER) && LIL_RENDER == 2
float Macaron_Bayer8x8(float2 posCS)
{
    uint2 p = (uint2)floor(posCS) & 7u;
    uint d = p.x ^ p.y;
    uint b = ((d & 1u) << 5) | ((p.y & 1u) << 4)
           | ((d & 2u) << 2) | ((p.y & 2u) << 1)
           | ((d & 4u) >> 1) | ((p.y & 4u) >> 2);
    return ((float)b + 0.5) * 0.015625;
}

void Macaron_TransparentDepthDither(inout float alpha, float2 posCS)
{
    if(!Macaron_LocalVisible()) return;
#if defined(LIL_PASS_SHADOWCASTER)
    if(!Macaron_IsCameraDepthView()) return;
#endif
    clip(alpha - _Cutoff);
    float threshold = saturate(_MCR_AlphaShadowCutoff);
    float coverage = threshold >= 0.999
        ? (alpha >= 0.999 ? 1.0 : 0.0)
        : saturate((alpha - threshold) / (1.0 - threshold));
    clip(coverage - Macaron_Bayer8x8(posCS));
    alpha = 1.0;
}
#undef BEFORE_DITHER
#define BEFORE_DITHER Macaron_TransparentDepthDither(fd.col.a, input.positionCS.xy);
#endif

// Contact Indent fragment inputs (original world pos + hand tag, baked smooth normal): only on full forward color passes.
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && !defined(LIL_FUR) && !defined(LIL_FAKESHADOW) && !defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_DEPTHONLY) && !defined(LIL_PASS_DEPTHNORMALS) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS) && !defined(LIL_GEM_PRE) && !defined(LIL_REFRACTION_BLUR2)
    #define MCR_INDENT_FS_COMPILED 1
    static float4 mcrIndentPosHandVS = float4(0.0, 0.0, 0.0, 0.0);
    static float3 mcrIndentSmoothWSVS = float3(0.0, 1.0, 0.0);
    #define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) \
        float4 mcrIndentPosHand : TEXCOORD##id0; \
        float3 mcrIndentSmoothWS : TEXCOORD##id1;
    #define LIL_CUSTOM_VERT_COPY \
        LIL_V2F_OUT_BASE.mcrIndentPosHand = mcrIndentPosHandVS; \
        LIL_V2F_OUT_BASE.mcrIndentSmoothWS = mcrIndentSmoothWSVS;
    #define MCR_INDENT_INPUT_POS_HAND input.mcrIndentPosHand
    #define MCR_INDENT_INPUT_SMOOTH input.mcrIndentSmoothWS
#else
    #define MCR_INDENT_FS_COMPILED 0
    #define MCR_INDENT_INPUT_POS_HAND float4(0.0, 0.0, 0.0, 0.0)
    #define MCR_INDENT_INPUT_SMOOTH float3(0.0, 1.0, 0.0)
#endif

// Uzumore (see Macaron_UzumoreOS below). Compiled into the color passes only: not the whole Fur SubShader (the shells
// would stick out of a pushed surface), FakeShadow, Meta, nor the ShadowCaster / depth passes. The ShadowCaster vertex
// program with Uzumore crashed Unity's d3d11 shader compiler (UnityShaderCompiler.exe "disappeared"), so the shadow
// maps and the camera depth texture keep the real mesh; Macaron_UzumoreFS fades Macaron's occlusion out close to the
// camera, where that depth texture does not match the pushed surface.
#if !defined(LIL_FUR) && !defined(LIL_FAKESHADOW) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS) \
    && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_DEPTHONLY) && !defined(LIL_PASS_DEPTHNORMALS)
    #define MCR_UZU_COMPILED 1
#else
    #define MCR_UZU_COMPILED 0
#endif

// Contact Indent vertex displacement (excluded from Lite, FakeShadow, Meta, and MotionVectors/LIL_MODIFY_PREVPOS).
// Requests appdata TANGENT + TEXCOORD6 only in _MCR_INDENT_ON variants so inactive materials pay zero vertex/skinning cost.
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && !defined(LIL_FAKESHADOW) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS)
    #define LIL_REQUIRE_APP_TEXCOORD6
    #define LIL_REQUIRE_APP_TANGENT
    #if defined(LIL_PASS_SHADOWCASTER) || defined(LIL_PASS_DEPTHONLY)
        #define MCR_INDENT_UPDATE_NORMALS false
    #else
        #define MCR_INDENT_UPDATE_NORMALS true
    #endif
    #if MCR_INDENT_FS_COMPILED
        #define MCR_INDENT_OS_CALL { float mcrIndS = 0.0; float4 mcrIndPH = 0.0; float3 mcrIndN = float3(0.0, 1.0, 0.0); Macaron_IndentOS_Ex(positionOS, input.normalOS, input.tangentOS, input.uv6, uvMain, MCR_INDENT_UPDATE_NORMALS, mcrIndS, mcrIndPH, mcrIndN); mcrIndentPosHandVS = mcrIndPH; mcrIndentSmoothWSVS = mcrIndN; }
    #else
        #define MCR_INDENT_OS_CALL { float mcrIndS = 0.0; Macaron_IndentOS(positionOS, input.normalOS, input.tangentOS, input.uv6, uvMain, MCR_INDENT_UPDATE_NORMALS, mcrIndS); }
    #endif
#else
    #define MCR_INDENT_OS_CALL
#endif

// Unified LIL_CUSTOM_VERTEX_OS order: Contact Indent -> ShadowCaster Outline snapshot -> Uzumore.
#if defined(LIL_OUTLINE) && defined(LIL_PASS_SHADOWCASTER)
    #define LIL_CUSTOM_VERTEX_OS MCR_INDENT_OS_CALL mcrMeshPositionOS = positionOS;
#elif MCR_UZU_COMPILED
    #define LIL_CUSTOM_VERTEX_OS MCR_INDENT_OS_CALL Macaron_UzumoreOS(input.normalOS, uvMain, positionOS);
#elif defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && !defined(LIL_FAKESHADOW) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS)
    #define LIL_CUSTOM_VERTEX_OS MCR_INDENT_OS_CALL
#endif

// Black pixel light (the lilMCR PCSS light, or any light whose color is exactly 0) in lilToon's ForwardAdd pass
//
// The pass would add exactly nothing, but still rasterizes and shades every pixel.
// The mesh is collapsed to one point in the vertex shader, so no pixel is drawn. Draw call, vertex work and the light's
// shadow map stay. Only done where skipping the draw provably leaves the frame unchanged:
//   - the light color is exactly 0 (lilToon's ForwardAdd output is then black),
//   - color blending keeps the target for a black source on enabled channels (_ColorMask):
//     RGB (bits 2..14) requires destination factor One and BlendOp Add / RevSub / Max;
//     Alpha (bit 1) allows _BlendOpAlphaFA Add / RevSub (0 / 2, under lilToon's fixed "Zero One" alpha factors),
//     or Max (4, which ignores blend factors on D3D11/Vulkan) only when Base Pass (_ZTest LEqual/Always, Stencil Always/Disabled)
//     already wrote >= srcAlpha monotonically across all fragments (no One Zero overwrite, no Transparent Distance Fade scaling Base alpha below ForwardAdd alpha),
//   - stencil cannot modify the buffer (Comp Disabled, WriteMask 0, or Pass/Fail/ZFail all Keep),
//     OR Base already wrote the exact same constant stencil value to every pixel ForwardAdd (ZTest LEqual) can pass
//     (Comp Always, ZFail Keep, Pass Keep/Zero/Replace, Base ZTest LEqual/Always — preserves World Shadow fast path),
//   - a plain ForwardAdd pass: outline, one-pass outline, fur, tessellation, gem, refraction and fake shadow are left as
//     they are. lilMCR PCSS's own multiply pass is a separate pass and is not affected.
#if defined(LIL_PASS_FORWARDADD) && !defined(LIL_OUTLINE) && !defined(LIL_ONEPASS_OUTLINE) && !defined(LIL_FUR) && !defined(LIL_TESSELLATION) && !defined(LIL_GEM) && !defined(LIL_REFRACTION) && !defined(LIL_FAKESHADOW)
bool Macaron_SkipBlackForwardAdd()
{
    if(any(_LightColor0.rgb != 0.0)) return false;
    int colorMask = (int)round(_ColorMask);
    if((colorMask & 14) != 0)
    {
        int dst = (int)round(_DstBlendFA);
        int op = (int)round(_BlendOpFA);
        if(dst != 1 || !(op == 0 || op == 2 || op == 4)) return false;
    }
    int zTest = (int)round(_ZTest);
    int comp = (int)round(_StencilComp);
    if((colorMask & 1) != 0)
    {
        int alphaOp = (int)round(_BlendOpAlphaFA);
        if(alphaOp == 4)
        {
            #if defined(LIL_FEATURE_DISTANCE_FADE) && !defined(LIL_LITE) && defined(LIL_RENDER) && LIL_RENDER == 2
                if(_DistanceFade.z != 0.0 && _DistanceFadeColor.a != 1.0) return false;
            #endif
            int baseAlphaOp = (int)round(_BlendOpAlpha);
            int baseSrcA = (int)round(_SrcBlendAlpha);
            int baseDstA = (int)round(_DstBlendAlpha);
            bool baseWroteAlpha = (zTest == 4 || zTest == 8)
                && (comp == 8 || comp == 0)
                && (baseAlphaOp == 4 || (baseAlphaOp == 0 && baseSrcA == 1 && (baseDstA == 1 || baseDstA == 10)));
            if(!baseWroteAlpha) return false;
        }
        else if(!(alphaOp == 0 || alphaOp == 2))
        {
            return false;
        }
    }
    int writeMask = (int)round(_StencilWriteMask);
    int passOp = (int)round(_StencilPass);
    int failOp = (int)round(_StencilFail);
    int zfailOp = (int)round(_StencilZFail);
    if(comp == 0 || writeMask == 0 || (passOp == 0 && failOp == 0 && zfailOp == 0)) return true;
    if(comp == 8 && zfailOp == 0 && passOp <= 2 && (zTest == 4 || zTest == 8)) return true;
    return false;
}
#define LIL_CUSTOM_VERTEX_WS if(Macaron_SkipBlackForwardAdd() || Macaron_IsWorldCapture()) { vertexInput.positionWS = LIL_MATRIX_M._m03_m13_m23; }
#elif defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE) && !defined(LIL_ONEPASS_OUTLINE) && !defined(LIL_FUR) && !defined(LIL_TESSELLATION) && !defined(LIL_GEM) && !defined(LIL_REFRACTION) && !defined(LIL_FAKESHADOW)
#define LIL_CUSTOM_VERTEX_WS if(Macaron_IsWorldCapture()) { vertexInput.positionWS = LIL_MATRIX_M._m03_m13_m23; }
#endif

#if defined(LIL_PASS_SHADOWCASTER) || defined(LIL_PASS_DEPTHONLY) || defined(LIL_PASS_DEPTHNORMALS)
#undef BEFORE_UNPACK_V2F
// The UV member differs per pass (uv01 packed / uv0). LIL_UNPACK_TEXCOORD0 is expanded inside each frag,
// after lilToon has chosen the right member for that pass, so one definition works everywhere.
#define BEFORE_UNPACK_V2F LIL_UNPACK_TEXCOORD0(input,fd); Macaron_CasterMask(Macaron_MainUV(fd.uv0));
#endif

// Set only by the fur shell pass (lil_pass_forward_fur.hlsl): in the forward passes BEFORE_FUR exists only there.
// Kept for compatibility; dedicated MCR_WORLD_CAPTURE handles world shadow capture.
static bool mcrFurShell = false;
#undef BEFORE_FUR
#define BEFORE_FUR mcrFurShell = true;

// Dedicated MCR_WORLD_CAPTURE writes packed depth/owner to the capture RT; forward passes skip it completely
// so no forward/transparent/FakeShadow/Overlay pass can double-shade or pollute the capture RT.
#if defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)
#undef BEFORE_OUTPUT
#define BEFORE_OUTPUT if(Macaron_IsWorldCapture()) { clip(-1); }
#endif

// FakeShadow has its own vert/frag without BEFORE_OUTPUT or LIL_CUSTOM_VERTEX_WS; reject World Capture at both
// vertex and fragment stages while keeping normal camera rendering unchanged.
#if defined(LIL_FAKESHADOW)
#undef LIL_VERTEX_POSITION_INPUTS
#define LIL_VERTEX_POSITION_INPUTS(positionOS,o) if(Macaron_IsWorldCapture()) { output.positionCS = float4(0,0,0,1); return output; } lilVertexPositionInputs o = lilGetVertexPositionInputs(positionOS.xyz)
#undef LIL_HDRP_DEEXPOSURE
#if defined(LIL_HDRP) && !LIL_SRP_VERSION_LOWER(11, 0)
#define LIL_HDRP_DEEXPOSURE(col) if(Macaron_IsWorldCapture()) { clip(-1); } col.rgb *= _DeExposureMultiplier
#else
#define LIL_HDRP_DEEXPOSURE(col) if(Macaron_IsWorldCapture()) { clip(-1); }
#endif
#endif

#define MCR_PI 3.14159265359
#define MCR_TWO_PI 6.28318530718
#define MCR_GOLDEN_RATIO 0.61803398875
#define MCR_EPS 0.000001
#define MCR_TINY 0.0001

// SSAO "px" parameters are sized for a 1080 px tall, 60 deg view at 1.5 m.
#define MCR_REF_FOCAL_PX 935.3
#define MCR_REF_DEPTH 1.5
#define MCR_MAX_RADIUS_PX 128.0

// Interleaved gradient noise (Jimenez 2014)
float MCR_IGN(float2 coord)
{
    coord = floor(coord);
    return frac(52.9829189 * frac(dot(coord, float2(0.06711056, 0.00583715))));
}

// Orthonormal basis around a unit vector (branchless form of Duff et al. 2017).
void MCR_OrthoBasis(float3 n, out float3 t, out float3 b)
{
    float sgn = n.z >= 0.0 ? 1.0 : -1.0;
    float a = -1.0 / (sgn + n.z);
    float c = n.x * n.y * a;
    t = float3(1.0 + sgn * n.x * n.x * a, sgn * c, -sgn * n.x);
    b = float3(c, sgn + n.y * n.y * a, -n.y);
}

//------------------------------------------------------------------------------------------------------------------------------
// Eye-local screen space and depth texture access
//
// Every screen position below is an EYE-LOCAL pixel (0..eye width, 0..eye height) in SV_Position orientation.

struct MCRDepthInfo
{
    float2 screenSize;      // pixels of one eye (_ScreenParams)
    float2 invScreenSize;   // rcp(screenSize)
    float2 depthSize;       // pixels of _CameraDepthTexture
    float2 invDepthSize;    // rcp(depthSize)
    float4 eyeST;           // rectangle of this eye in a double-wide target (scale xy, offset zw)
    float2 tLo;             // inclusive minimum integer texel of current eye
    float2 tHi;             // inclusive maximum integer texel of current eye
    float2 rayScale;        // eyePx -> view ray xy scale
    float2 rayBias;         // eyePx -> view ray xy bias
    bool sideBySide;        // the depth texture stores both eyes next to each other
    bool depthFlipY;        // cached MCR_DepthFlipY()
    float focalPx;          // pixels per meter at 1 m
    bool present;
};

#if !defined(LIL_HDRP)
// The BRP depth texture is stored upside down relative to SV_Position on some setups.
bool MCR_DepthFlipY()
{
#if defined(LIL_BRP)
#if UNITY_UV_STARTS_AT_TOP
    return _ProjectionParams.x > 0;
#else
    return _ProjectionParams.x < 0;
#endif
#else
    return false;
#endif
}

// Exclusive integer texel bounds [tLo, tHi] for the current eye (exact non-overlapping partition on odd-width double-wide SPS).
void MCR_EyeDepthBounds(MCRDepthInfo di, out float2 tLo, out float2 tHi)
{
    tLo = float2(0.0, 0.0);
    tHi = max(di.depthSize - 1.0, 0.0.xx);
#if defined(UNITY_SINGLE_PASS_STEREO)
    if(di.sideBySide)
    {
        float maxX = max(di.depthSize.x - 1.0, 0.0);
        tLo.x = clamp(floor(di.eyeST.z * di.depthSize.x), 0.0, maxX);
        tHi.x = clamp(floor((di.eyeST.z + di.eyeST.x) * di.depthSize.x) - 1.0, tLo.x, maxX);
    }
#endif
}
#endif

MCRDepthInfo MCR_GetDepthInfo()
{
    MCRDepthInfo di;
    di.screenSize = max(LIL_SCREENPARAMS.xy, float2(1.0, 1.0));
    di.invScreenSize = rcp(di.screenSize);
    di.eyeST = float4(1.0, 1.0, 0.0, 0.0);
    di.sideBySide = false;
    #if defined(UNITY_SINGLE_PASS_STEREO)
        di.eyeST = unity_StereoScaleOffset[unity_StereoEyeIndex];
    #endif
    #if defined(LIL_HDRP)
        di.depthSize = di.screenSize;
        di.invDepthSize = di.invScreenSize;
        di.present = LIL_ENABLED_DEPTH_TEX;
        di.tLo = float2(0.0, 0.0);
        di.tHi = max(di.depthSize - 1.0, 0.0.xx);
        di.depthFlipY = false;
    #else
        // Texture2DArray (one slice per eye) in Single Pass Instanced, Texture2D otherwise.
        di.depthSize = max(lilGetWidthAndHeight(_CameraDepthTexture), float2(1.0, 1.0));
        di.invDepthSize = rcp(di.depthSize);
        di.present = min(di.depthSize.x, di.depthSize.y) > 16.0;
        #if defined(UNITY_SINGLE_PASS_STEREO)
            // Double-wide target: a depth texture about twice as wide as one eye holds both eyes.
            di.sideBySide = di.depthSize.x > di.screenSize.x * 1.5;
        #endif
        di.depthFlipY = MCR_DepthFlipY();
        MCR_EyeDepthBounds(di, di.tLo, di.tHi);
    #endif
    float flipSign = 1.0;
    #if UNITY_UV_STARTS_AT_TOP
        flipSign = -1.0;
    #endif
    float invP00 = rcp(abs(LIL_MATRIX_P._m00) > MCR_EPS ? LIL_MATRIX_P._m00 : 1.0);
    float invP11 = rcp(abs(LIL_MATRIX_P._m11) > MCR_EPS ? LIL_MATRIX_P._m11 : 1.0);
    di.rayScale = float2(2.0 * di.invScreenSize.x * invP00, 2.0 * flipSign * di.invScreenSize.y * invP11);
    di.rayBias = float2((-1.0 + LIL_MATRIX_P._m02) * invP00, (-flipSign + LIL_MATRIX_P._m12) * invP11);
    di.focalPx = 0.5 * di.screenSize.y * abs(LIL_MATRIX_P._m11);
    return di;
}

// SV_Position.xy -> eye-local pixel.
float2 MCR_EyePixel(float2 positionCS, MCRDepthInfo di)
{
    #if defined(UNITY_SINGLE_PASS_STEREO)
        // SV_Position addresses the double-wide target (two eye widths).
        float2 targetUV = positionCS * di.invScreenSize * float2(0.5, 1.0);
        return (targetUV - di.eyeST.zw) / max(di.eyeST.xy, float2(MCR_TINY, MCR_TINY)) * di.screenSize;
    #else
        return positionCS;
    #endif
}

// Raw value of an empty depth texel (far plane).
float MCR_EmptyRawDepth()
{
    #if UNITY_REVERSED_Z
        return 0.0;
    #else
        return 1.0;
    #endif
}

#if !defined(LIL_HDRP)
// Nearest integer texel with (coord % 4 == phase) strictly inside [tLo, tHi].
float2 MCR_SnapBayerTexel(float2 texel, float2 phase, float2 tLo, float2 tHi)
{
    float2 kMin = ceil((tLo - phase) * 0.25);
    float2 kMax = floor((tHi - phase) * 0.25);
    float2 k = clamp(round((texel - phase) * 0.25), kMin, max(kMin, kMax));
    return clamp(k * 4.0 + phase, tLo, tHi);
}

// Shared address calculation for depth reads.
float2 MCR_DepthTexel(float2 uv, MCRDepthInfo di)
{
#if defined(UNITY_SINGLE_PASS_STEREO)
    if(di.sideBySide) uv = uv * di.eyeST.xy + di.eyeST.zw;
#endif
    if(di.depthFlipY) uv.y = 1.0 - uv.y;
    return clamp(floor(uv * di.depthSize), di.tLo, di.tHi);
}
#endif

// Eye-local pixel of the CENTER of the depth texel that holds eyePx (inverse of MCR_DepthTexel).
// The depth texture stores the surface depth at its texel centers. A point rebuilt from that depth must use the texel
// center too: rebuilt at an off-center position, a surface seen edge-on (the side of a face) gets a depth error of up to
// half a texel x its depth slope, which reads as small bumps above the surface in a pixel / polygon grid pattern.
#if !defined(LIL_HDRP)
// Eye-local pixel of the center of a known depth texel (the texel comes from MCR_DepthTexel).
float2 MCR_DepthTexelToEyeCenter(float2 texel, MCRDepthInfo di)
{
    float2 c = (texel + 0.5) * di.invDepthSize;
    if(di.depthFlipY) c.y = 1.0 - c.y;
#if defined(UNITY_SINGLE_PASS_STEREO)
    if(di.sideBySide) c = (c - di.eyeST.zw) / max(di.eyeST.xy, float2(MCR_TINY, MCR_TINY));
#endif
    return c * di.screenSize;
}
#endif

float2 MCR_DepthTexelCenter(float2 eyePx, MCRDepthInfo di)
{
#if defined(LIL_HDRP)
    return floor(eyePx) + 0.5;
#else
    return MCR_DepthTexelToEyeCenter(MCR_DepthTexel(eyePx * di.invScreenSize, di), di);
#endif
}

// Raw depth texture value at an eye-local pixel (empty outside the eye).
float MCR_RawDepthAt(float2 eyePx, MCRDepthInfo di)
{
    float2 uv = eyePx * di.invScreenSize;
    if(any(uv < 0.0) || any(uv >= 1.0)) return MCR_EmptyRawDepth();
#if defined(LIL_HDRP)
    return LIL_GET_DEPTH_TEX_CS(eyePx);
#else
    return LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, MCR_DepthTexel(uv,di)).r;
#endif
}

#if !defined(LIL_HDRP)
// Direct read for outward walks. A snapped center may cross an odd-width stereo boundary.
// Keep the eye test and use eyePx for the oblique projection in mirrors.
float MCR_ReadDepthTexel(float2 texel, float2 eyePx, MCRDepthInfo di)
{
    float2 uv = eyePx * di.invScreenSize;
    float raw = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, texel).r;
    return any(uv < 0.0) || any(uv >= 1.0) || abs(raw - MCR_EmptyRawDepth()) < 0.000001
        ? 1e6 : LIL_TO_LINEARDEPTH(raw, eyePx);
}
#endif

// Linear view depth of the depth texture at an eye-local pixel (1e6 where nothing was drawn).
// Uses lilToon's linearization (also correct for the oblique projection of VRChat mirrors).
float MCR_ReadDepth(float2 eyePx, MCRDepthInfo di)
{
    float raw = MCR_RawDepthAt(eyePx, di);
    if(abs(raw - MCR_EmptyRawDepth()) < 0.000001) return 1e6;
    return LIL_TO_LINEARDEPTH(raw, eyePx);
}

// A clamped texel is safe to load in either eye. The eye bounds check in
// MCR_ReadDepthTexel still discards off-screen samples, and a point behind
// the near clip cannot contribute. HDRP keeps its own depth addressing.
float MCR_ReadSpiralDepth(float2 px, float clipW, MCRDepthInfo di, bool standardProjection)
{
#if defined(LIL_HDRP)
    if(clipW <= 0.01) return 1e6;
    return MCR_ReadDepth(px, di);
#else
    float2 uv = px * di.invScreenSize;
    float2 texel = MCR_DepthTexel(uv, di);
#if defined(LIL_BRP)
    // A non-oblique BRP camera has no screen-dependent depth correction.
    // Keep the original projection-aware path for oblique mirrors.
    if(standardProjection)
    {
        float raw = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, texel).r;
        return clipW <= 0.01 || any(uv < 0.0) || any(uv >= 1.0) || abs(raw - MCR_EmptyRawDepth()) < 0.000001
            ? 1e6 : lilLinearEyeDepth(raw);
    }
#endif
    float depth = MCR_ReadDepthTexel(texel, px, di);
    return clipW > 0.01 ? depth : 1e6;
#endif
}

// Like MCR_ReadDepth, but ignores 8x8 Bayer-dithered semi-transparent geometry in front of surfaceDepth - tol.
// In Macaron_Bayer8x8, every (x % 4 == 0, y % 4 == 3) slot holds 60..63/64 (>= 0.945) and diagonally opposite
// (x % 4 == 2, y % 4 == 1) holds 56..59/64 (>= 0.883) in depth RT texel space. Snapping in depthSize integer
// texel space stays exact under Y-flip, dynamic resolution, and odd-width double-wide SPS.
float MCR_ReadOpaqueDepth(float2 eyePx, float surfaceDepth, float tol, MCRDepthInfo di, float centerScene)
{
    // Keep the original linear center depth separate from the Bayer fallback.
    float d = centerScene;
    [branch]
    if(surfaceDepth - d > tol)
    {
#if defined(LIL_HDRP)
        float2 lo = 0.5.xx;
        float2 hi = di.screenSize - 0.5;
        float2 r1 = clamp(round((eyePx - float2(0.5, 3.5)) * 0.25) * 4.0 + float2(0.5, 3.5), lo, hi);
        d = max(d, MCR_ReadDepth(r1, di));
        [branch]
        if(surfaceDepth - d > tol)
        {
            float2 r2 = clamp(round((eyePx - float2(2.5, 1.5)) * 0.25) * 4.0 + float2(2.5, 1.5), lo, hi);
            d = max(d, MCR_ReadDepth(r2, di));
        }
#else
        float2 uv = eyePx * di.invScreenSize;
        if(all(uv >= 0.0) && all(uv < 1.0))
        {
            float2 texel = MCR_DepthTexel(uv, di);
            float2 r1 = MCR_SnapBayerTexel(texel, float2(0.0, 3.0), di.tLo, di.tHi);
            float raw1 = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, r1).r;
            float d1 = abs(raw1 - MCR_EmptyRawDepth()) < 0.000001 ? 1e6 : LIL_TO_LINEARDEPTH(raw1, MCR_DepthTexelToEyeCenter(r1, di));
            d = max(d, d1);
            [branch]
            if(surfaceDepth - d > tol)
            {
                float2 r2 = MCR_SnapBayerTexel(texel, float2(2.0, 1.0), di.tLo, di.tHi);
                float raw2 = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, r2).r;
                float d2 = abs(raw2 - MCR_EmptyRawDepth()) < 0.000001 ? 1e6 : LIL_TO_LINEARDEPTH(raw2, MCR_DepthTexelToEyeCenter(r2, di));
                d = max(d, d2);
            }
        }
#endif
    }
    return d;
}

bool MCR_InsideEye(float2 eyePx, MCRDepthInfo di)
{
    return all(eyePx >= 0.0) && all(eyePx <= di.screenSize);
}

// "px" parameter -> pixels on the current eye. Keeps its world size at any distance, FOV and resolution.
float MCR_ProjectPx(float px, float viewDepth, MCRDepthInfo di)
{
    float worldSize = px * (MCR_REF_DEPTH / MCR_REF_FOCAL_PX);
    return worldSize * di.focalPx / max(viewDepth, 0.05);
}

// Eye-local pixel <-> NDC xy (y follows the platform's SV_Position orientation).
float2 MCR_PixelToNDC(float2 eyePx, MCRDepthInfo di)
{
    float2 ndc = eyePx * di.invScreenSize * 2.0 - 1.0;
    #if UNITY_UV_STARTS_AT_TOP
        ndc.y = -ndc.y;
    #endif
    return ndc;
}

float2 MCR_NDCToPixel(float2 ndc, MCRDepthInfo di)
{
    #if UNITY_UV_STARTS_AT_TOP
        ndc.y = -ndc.y;
    #endif
    return (ndc * 0.5 + 0.5) * di.screenSize;
}

// View-space point at z = -1 seen through an eye-local pixel (inverts the projection's x / y rows, so the
// off-center VR frustum and flipped projections are handled).
float3 MCR_ViewRay(float2 eyePx, MCRDepthInfo di)
{
    return float3(eyePx * di.rayScale + di.rayBias, -1.0);
}

// Clip position -> eye-local pixel.
float2 MCR_ClipToEyePixel(float4 clip, MCRDepthInfo di)
{
    return MCR_NDCToPixel(clip.xy / max(clip.w, MCR_TINY), di);
}

// View-space position -> eye-local pixel.
float2 MCR_ViewToEyePixel(float3 positionVS, MCRDepthInfo di)
{
    return MCR_ClipToEyePixel(mul(LIL_MATRIX_P, float4(positionVS, 1.0)), di);
}

// A point marched along a straight view-space ray is linear in clip space: project the start and the direction once,
// then each step is one multiply-add instead of a matrix multiply. clip.w = view depth of the point.
struct MCRClipRay
{
    float4 origin;
    float4 dir;
};

MCRClipRay MCR_MakeClipRay(float3 originVS, float3 dirVS)
{
    MCRClipRay r;
    r.origin = mul(LIL_MATRIX_P, float4(originVS, 1.0));
    r.dir = mul(LIL_MATRIX_P, float4(dirVS, 0.0));
    return r;
}

//------------------------------------------------------------------------------------------------------------------------------
// Smooth surface (tangent plane of the interpolated vertex normal)

struct MCRSurface
{
    float2 centerCS;    // eye-local pixel
    float depth;        // linear depth of this fragment (same scale as MCR_ReadDepth)
    float viewDepth;    // positionCS.w
    float3 positionVS;  // this fragment in view space
    float3 nView;       // smooth normal in view space, facing the camera
    float3 nLight;      // smooth normal in view space as the mesh has it (see MCR_GetSurface)
    float3 nFacet;      // normal of the triangle itself in view space (the surface the depth texture holds), facing the camera
    float smoothing;    // 0..1
};

MCRSurface MCR_GetSurface(lilFragData fd, MCRDepthInfo di, out float coverDepth)
{
    MCRSurface s;
    s.centerCS = MCR_EyePixel(fd.positionCS.xy, di);
    s.depth = max(LIL_TO_LINEARDEPTH(fd.positionCS.z, s.centerCS), MCR_EPS);
    s.viewDepth = max(fd.positionCS.w, MCR_TINY);   // SV_Position.w = view depth
    float3 centerRay = MCR_ViewRay(s.centerCS, di);

    // Depth-only covers (the eye lid of Eye AO Guard) sit in the depth texture in front of a surface that is still
    // drawn: the eye white behind them. Measured from its own depth that surface is buried under the cover and every
    // sample around it occludes (black eyes, shadowed eye corners). When the depth texture is clearly closer here and
    // at four texels around (a solid cover, not the silhouette of something in front or dithered transparency), the
    // occlusion is measured from the cover instead, as the screen-space AO of the world sees it. One depth read; the
    // four around only where the center is covered.
    coverDepth = MCR_ReadDepth(s.centerCS, di);
    float coverGap = s.depth - coverDepth;
    float coverTol = 0.0005 + s.depth * 0.003;
    [branch]
    // Below the 1 cm + 1% under which the hidden-fragment skip counts a surface as visible, so that skip is unchanged.
    if(coverGap > coverTol && coverGap < 0.01 + 0.01 * s.depth)
    {
        float2 o = float2(2.0, 0.0);
        float d1 = MCR_ReadDepth(s.centerCS + o.xy, di);
        float d2 = MCR_ReadDepth(s.centerCS - o.xy, di);
        float d3 = MCR_ReadDepth(s.centerCS + o.yx, di);
        float d4 = MCR_ReadDepth(s.centerCS - o.yx, di);
        if(max(max(d1, d2), max(d3, d4)) < s.depth - coverTol) s.depth = coverDepth;
    }
    s.positionVS = centerRay * s.depth;

    // Interpolated vertex normal, not the normal-mapped one: smooth over polygons. The Lite pass has no origN.
    float3 nWS = dot(fd.origN, fd.origN) > 0.25 ? fd.origN : fd.N;
    float3 n = mul((float3x3)LIL_MATRIX_V, nWS);
    n *= rsqrt(max(dot(n, n), MCR_EPS));
    // Back faces / double-sided cloth: use the side that faces the camera.
    s.nView = dot(n, centerRay) > 0.0 ? -n : n;
    // For "which way does the surface face the light": the vertex normal as the mesh has it. Only the back face of a
    // double-sided mesh is turned round. On a front face an edited normal (the underside of a jaw, the top of a neck)
    // can point slightly away from the camera when seen at a flat angle; turned round it was mirrored, and the back
    // shade flipped between lit and shaded along a hard, stepped line that moved with the view.
    s.nLight = fd.facing < 0.0 ? s.nView : n;
    s.nFacet = s.nView;     // replaced by MCR_SetFacetNormal when the triangle normal is known
    s.smoothing = saturate(_MCR_NormalSmooth);
    return s;
}

// The vertex normal can differ a lot from the triangle it is on: on strongly curved low-poly spots (the tip of the
// nose) and on faces with edited normals (flat anime shading). facetWS = cross of the screen derivatives of the
// world position, i.e. the plane of the triangle. Degenerate derivatives keep the smooth normal.
void MCR_SetFacetNormal(inout MCRSurface s, float3 facetWS)
{
    float3 n = mul((float3x3)LIL_MATRIX_V, facetWS);
    float len2 = dot(n, n);
    if(len2 < 1e-20) return;
    n *= rsqrt(len2);
    s.nFacet = dot(n, s.positionVS) > 0.0 ? -n : n;
}

// Self-occlusion filter shared by Ray March / Contact Shadow: a depth texture point only occludes when it rises
// above the smooth tangent plane by more than the polygon / curvature error, which grows with its distance.
float MCR_AboveSurface(float3 pointVS, MCRSurface s, float baseTolerance)
{
    float3 toPoint = pointVS - s.positionVS;
    float height = dot(toPoint, s.nView);
    float above = 0.0;
    [branch]
    if(height > baseTolerance)
    {
        float tolerance = baseTolerance + length(toPoint) * 0.08;
        above = smoothstep(tolerance, tolerance * 2.0, height);
    }
    return lerp(1.0, above, s.smoothing);
}

//------------------------------------------------------------------------------------------------------------------------------
// Common

// Visibility left after the Fade Distance (x = where the fade begins, y = where the effect is gone, meters).
// A range that is empty or reversed means "never fade". The falloff (1-t)^2 (1+2t) is the mirrored Hermite
// curve, written in factored form: 2 multiplies and 2 multiply-adds, exactly 0 at the far end.
float MCR_FadeOut(float depth)
{
    float2 range = max(_MCR_FadeDistance.xy, 0.0);
    float span = range.y - range.x;
    if(!(span > MCR_EPS)) return 1.0;
    float t = saturate((depth - range.x) / span);
    float u = 1.0 - t;
    return u * u * (1.0 + t + t);
}

// Weight for an effect whose on-screen size is given in pixels: below half a pixel it can only shimmer, so it is
// faded out, fully kept from 1.5 px up.
float MCR_SubPixelFade(float sizeOnScreenPx)
{
    return smoothstep(0.5, 1.5, sizeOnScreenPx);
}

//------------------------------------------------------------------------------------------------------------------------------
// Shared occlusion controls

// Stored setting: 0 Light / 1 Standard / 2 Fine / 3 Best / 4 Standard without the 2x2 quad share.
int MCR_OccQualitySetting()
{
    return (int)clamp(round(_MCR_OccQuality), 0.0, 4.0);
}

// Sample budget level 0..3: Standard without the quad share uses the Standard budget.
// Mirrors: the avatar is drawn once more per eye there, so the mirror image uses the Light budget and the Low contact
// shadow. LIL_IS_MIRROR is uniform per draw.
bool MCR_MirrorLowest()
{
    return LIL_IS_MIRROR;
}

// VR: stereo rendering shades two high-resolution eyes, so one quality level is dropped there (occlusion down to Light,
// contact shadow down to Low). Compile time: the desktop variants are unchanged, and so are non-stereo cameras in VR
// (handheld / stream camera).
#if defined(USING_STEREO_MATRICES)
    #define MCR_VR_LEVELS 1
#else
    #define MCR_VR_LEVELS 0
#endif

// VR only: very close to the camera the whole effect fades out, gone at START and full from END (m). A surface that
// close fills most of both eyes, where every pixel would pay the full cost. Desktop and non-stereo cameras: no fade.
#define MCR_NEAR_FADE_START 0.12
#define MCR_NEAR_FADE_END 0.20
float MCR_NearFade(float viewDepth)
{
#if defined(USING_STEREO_MATRICES)
    return smoothstep(MCR_NEAR_FADE_START, MCR_NEAR_FADE_END, viewDepth);
#else
    return 1.0;
#endif
}

int MCR_OccQualityLevel()
{
    if(MCR_MirrorLowest()) return 0;
    int q = MCR_OccQualitySetting();
    return max((q == 4 ? 1 : q) - MCR_VR_LEVELS, 0);
}

// Adaptive Screen Quality of the occlusion (material toggle, uniform per draw).
bool MCR_OccAdaptive()
{
    return _MCR_OccScreenLOD > 0.5;
}

// Soft cap of an on-screen size: px / (1 + (px / cap)^4)^(1/4), returned as a scale factor.
// ~1 below half the cap, 0.84 at the cap, the result never exceeds the cap.
float MCR_SoftCapScale(float px, float capPx)
{
    float r = px / max(capPx, MCR_EPS);
    float r2 = r * r;
    return rsqrt(sqrt(1.0 + r2 * r2));
}

//------------------------------------------------------------------------------------------------------------------------------
// 2x2 quad share (Ray March, by Quality: Standard = each pixel 1/2 of the rays, Light = 1/4,
// Standard (no 2x2) / Fine / Best = off)
//
// The 4 pixels of a 2x2 quad each march a quarter of the directions and add their sums together through fine
// screen derivatives. Needs fine derivatives (ddx_fine / ddy_fine, Shader Model 5): lilCustomShaderDatas.lilblock
// raises lilToon's "#pragma target 3.5" to 4.5 on Direct3D 11 only. Other APIs / targets keep the normal path.
//
// A pixel only shares when all 3 neighbors are valid partners (MCR_QuadPartner): they march, are really visible
// (depth texture agrees, which also rejects helper lanes outside the triangle), sit at a close depth, face a similar
// way (no mixing across creases) and use the same set size. Otherwise it marches the whole set itself (fallback).
//
// Both exchanges must run in uniform control flow: Macaron_Apply has no per-pixel return before them in this build,
// and they are not inside any per-pixel branch.
#if defined(SHADER_API_D3D11) && (SHADER_TARGET >= 45)
    #define MCR_QUAD_SHARE 1
#else
    #define MCR_QUAD_SHARE 0
#endif

// Partner test thresholds: depth difference (m) = base + relative x depth, minimum cosine between the normals.
#define MCR_QUAD_DEPTH_BASE 0.002
#define MCR_QUAD_DEPTH_REL 0.01
#define MCR_QUAD_NORMAL_COS 0.8
// "Really visible" test of the pixel itself (opaque / cutout): depth texture vs own depth.
#define MCR_QUAD_VISIBLE_BASE 0.002
#define MCR_QUAD_VISIBLE_REL 0.01

// Position inside the 2x2 quad from SV_Position (quads start at even pixels): 0..3 and the derivative signs.
int MCR_QuadIndex(float2 positionCS, out float2 sgn)
{
    uint2 p = (uint2)positionCS & 1u;
    sgn = float2(p.x != 0u ? -1.0 : 1.0, p.y != 0u ? -1.0 : 1.0);
    return (int)(p.x + p.y * 2u);
}

#if MCR_QUAD_SHARE
// Values of the horizontal, vertical and diagonal neighbor.
void MCR_QuadExchange(float4 v, float2 sgn, out float4 nx, out float4 ny, out float4 nd)
{
    nx = v + ddx_fine(v) * sgn.x;
    ny = v + ddy_fine(v) * sgn.y;
    nd = nx + ddy_fine(nx) * sgn.y;     // the vertical neighbor's horizontal neighbor
}

// geo = (view normal xyz, depth or -1 when the pixel is not a partner), size = ray set size.
// Symmetric for both pixels (the tolerance uses the smaller depth), so two pixels agree on being partners.
// NaN from a helper lane fails every compare.
bool MCR_QuadPartner(float4 geo, float size, float4 meGeo, float meSize)
{
    float tolerance = MCR_QUAD_DEPTH_BASE + MCR_QUAD_DEPTH_REL * min(geo.w, meGeo.w);
    return geo.w > 0.0 && abs(geo.w - meGeo.w) < tolerance
        && dot(geo.xyz, meGeo.xyz) > MCR_QUAD_NORMAL_COS
        && abs(size - meSize) < 0.5;
}
#endif

// Per-pixel noise: x = rotation, y = step offset (-0.5..0.5).
// Uses decorrelated IGN + R2 quasi-random sequence to prevent diagonal banding.
float2 MCR_OccNoiseValues(float2 centerCS)
{
    float amount = saturate(_MCR_OccNoise);
    float2 p = floor(centerCS);
    float n1 = MCR_IGN(p);
    float n2 = frac(dot(p, float2(0.75487767, 0.56984029))) - 0.5;
    return float2(n1, n2) * amount;
}

// Occlusion Contrast (-1..1, 0 = unchanged). Below 0 a rational bias curve brings up faint occlusion; above 0
// a gain curve around 0.5 makes faint occlusion fainter and strong occlusion stronger.
float MCR_OccContrastMap(float x)
{
    x = saturate(x);
    float c = clamp(_MCR_OccContrast, -1.0, 1.0);
    if(c == 0.0 || x == 0.0 || x == 1.0) return x;
    if(c < 0.0)
    {
        float k = exp2(c * 2.0);                     // 1 .. 0.25
        return x / max(x + (1.0 - x) * k, MCR_EPS);
    }
    float a = exp2(c * 1.6);                         // 1 .. ~3
    bool lower = x < 0.5;
    float v = lower ? 2.0 * x : 2.0 - 2.0 * x;
    float shaped = 0.5 * pow(max(v, MCR_EPS), a);
    return lower ? shaped : 1.0 - shaped;
}

//------------------------------------------------------------------------------------------------------------------------------
// SSAO: points of a hemisphere around the smooth normal, each compared with the depth texture
//
// Every sample is a point in view space, inside a hemisphere of radius Reach above this surface. It is projected to
// the screen; when the depth texture there is closer to the camera than the point, something covers it. The coverage
// ramps up over one Reach of depth, so an overlapping strand of hair or a fold a few millimeters in front already
// counts fully, and it fades out past Range x Reach, so an object far in front (a hand held before the face) does not.
//   Spread : 0 = points close to the tangent plane (contours, creases), 1 = points lifted along the normal
//            (broader, cast-shadow-like darkening under overhangs).
// Convex shapes (the tip of the nose) fall away below the hemisphere and never cover their own points.
//   Facet floor: the hemisphere follows the smooth normal, but the depth texture holds the triangles. Where the two
//   disagree, points near the tangent plane (low Spread) would sink into the real surface and darken it. Every point is
//   kept at least MCR_SSAO_FACET_LIFT x its distance above the plane of the triangle, so only real occluders count.

#define MCR_SSAO_MAX_SAMPLES 24
// Minimum rise above the triangle plane per unit of sample distance (about 11 degrees).
#define MCR_SSAO_FACET_LIFT 0.2
// Occlusion at Occlusion Amount 1 for the average coverage.
#define MCR_SSAO_GAIN 1.5

float MCR_CalcSSAO(MCRSurface s, MCRDepthInfo di)
{
    // Not an oblique mirror projection: the plain depth linearization is exact (same as Soft SSAO).
    bool ssaoStdProj = false;
#if defined(LIL_BRP)
    ssaoStdProj = LIL_MATRIX_P._m20 == 0.0 && LIL_MATRIX_P._m21 == 0.0;
#endif
    float radiusFullPx = MCR_ProjectPx(_MCR_SSAOReach, s.viewDepth, di);
    float radiusPx = min(radiusFullPx, MCR_MAX_RADIUS_PX);
    float pixelWeight = MCR_SubPixelFade(radiusPx);
    int q = MCR_OccQualityLevel();
    int samples = q == 0 ? 6 : (q == 1 ? 12 : (q == 2 ? 18 : 24));
    // Sub-pixel radius: no samples (the loop ends at once). One exit point only: an early return here made the d3d11
    // compiler warn about a potentially uninitialized return value.
    if(pixelWeight <= 0.0) samples = 0;

    // Reach on screen -> meters at this depth (also after the on-screen cap).
    float reach = radiusPx * s.viewDepth / max(di.focalPx, MCR_EPS);
    float invReach = 1.0 / max(reach, MCR_TINY);
    // Front Distance (as GTAO): how far in front of a sample point an occluder still counts (hair slightly off the
    // face, a hand off the chest); farther ones (a hand held before the face) do not. Reach sets how wide the
    // darkening spreads sideways, this only the depth. It shrinks with Reach's on-screen cap and is never shorter
    // than Reach.
    float range = max(_MCR_SSAODepthReach * (radiusPx / max(radiusFullPx, MCR_EPS)), reach);
    // Depth texture precision drops with distance: the self-occlusion tolerance follows it.
    float bias = max(_MCR_SSAOBias, 0.0) + s.depth * 0.0003;
    float spread = saturate(_MCR_SSAOSpread);
    float rotate = MCR_IGN(s.centerCS) * saturate(_MCR_OccNoise) * MCR_TWO_PI;

    // Hemisphere frame in clip space: a sample is origin + T*a + B*b + N*c (3 multiply-adds, no matrix per sample).
    // Pre-scale T, B, N and facetH by the constant Spread normalization factor outside the loop.
    float invDirLen = rsqrt(max((1.0 - spread) * (1.0 - spread) + spread * spread, MCR_EPS));
    float sideScale = (1.0 - spread) * invDirLen;
    float normScale = spread * invDirLen;
    float3 axisT;
    float3 axisB;
    MCR_OrthoBasis(s.nView, axisT, axisB);
    float4 clipO = mul(LIL_MATRIX_P, float4(s.positionVS, 1.0));
    float4 clipT = mul(LIL_MATRIX_P, float4(axisT * (reach * sideScale), 0.0));
    float4 clipB = mul(LIL_MATRIX_P, float4(axisB * (reach * sideScale), 0.0));
    float4 clipN = mul(LIL_MATRIX_P, float4(s.nView * (reach * normScale), 0.0));
    // Facet floor: height of the frame axes above the triangle plane, and the clip-space step along its normal.
    float3 facetH = float3(dot(axisT, s.nFacet) * sideScale, dot(axisB, s.nFacet) * sideScale, dot(s.nView, s.nFacet) * normScale);
    float4 clipF = mul(LIL_MATRIX_P, float4(s.nFacet * reach, 0.0));
    // Projection of this surface can differ from SV_Position by a fraction of a pixel.
    float2 pxFix = s.centerCS - MCR_ClipToEyePixel(clipO, di);

    float occ = 0.0;
    float invSamples = rcp((float)max(samples, 1));
    const float kGoldCos = -0.73736888;
    const float kGoldSin = 0.67549029;
    float2 rot;
    sincos(rotate, rot.y, rot.x);
    // All quality levels use an even count. Keep both taps in their original order.
    [loop]
    for(int first = 0; first < MCR_SSAO_MAX_SAMPLES; first += 2)
    {
        if(first >= samples) break;
        [unroll]
        for(int lane = 0; lane < 2; lane++)
        {
            int i = first + lane;
            // Even coverage of the disc: radius sqrt((i + 0.5) / n), golden-angle turns rotated incrementally per sample.
            float r = sqrt(((float)i + 0.5) * invSamples);
            float3 d = float3(rot.x, rot.y, 1.0) * r;
            rot = float2(rot.x * kGoldCos - rot.y * kGoldSin, rot.x * kGoldSin + rot.y * kGoldCos);
            float lift = max(r * MCR_SSAO_FACET_LIFT - dot(d, facetH), 0.0);
            float4 clip = clipO + clipT * d.x + clipB * d.y + clipN * d.z + clipF * lift;
            float2 px = MCR_ClipToEyePixel(clip, di) + pxFix;
            float sceneDepth = MCR_ReadSpiralDepth(px, clip.w, di, ssaoStdProj);
            // > 0: the depth texture is in front of the sample point (clip.w = its view depth).
            float delta = clip.w - sceneDepth - bias;
            // Nonpositive gaps already have zero coverage after saturation.
            float cover = saturate(delta * invReach);
            cover *= 1.0 - smoothstep(range - reach * 0.5, range + reach * 0.5, delta);
            occ += cover;
        }
    }
    occ /= (float)max(samples, 1);

    // Edge Rejection: surfaces seen nearly edge-on (the silhouette) have unreliable neighbors in the depth texture.
    float3 viewDir = -s.positionVS * rsqrt(max(dot(s.positionVS, s.positionVS), MCR_EPS));
    float facing = saturate(dot(s.nView, viewDir));
    occ *= lerp(1.0, smoothstep(0.0, 0.35, facing), saturate(_MCR_SSAOEdgeReject));

    float ao = saturate(occ * MCR_SSAO_GAIN * max(_MCR_OccAmount, 0.0));
    return MCR_OccContrastMap(ao) * pixelWeight;
}

//------------------------------------------------------------------------------------------------------------------------------
// Ray March: rays marched in 3D view space over the hemisphere of the smooth normal, hits tested against the depth texture.
// It weighs an occluder by its distance (Reach, Focus) and returns partial sums (occlusion, occluder distance, rays) so
// that the 2x2 quad share can add the pixels of a quad together before MCR_RayFinalize turns them into
// (occlusion, mean distance 0..1); the tint goes from the near color to the far color with the mean distance.

#define MCR_OCC_MAX_STEPS 18
#define MCR_MARCH_GAIN 1.4
// Occluders more than Thickness behind the visible surface count this much less (may be free space).
#define MCR_OCC_BEHIND_REJECT 0.5

// Ray March rays and march steps for quality 0..3.
int MCR_DistanceLOD(float viewDepth)
{
    return (viewDepth >= 2.0 ? 1 : 0) + (viewDepth >= 4.0 ? 1 : 0) + (viewDepth >= 8.0 ? 1 : 0);
}
// qualityDrop: extra levels removed by Adaptive Screen Quality (near cap without the quad share).
void MCR_OccBudget(float viewDepth, float reachPx, int qualityDrop, out int rays, out int steps)
{
    int q = max(0, MCR_OccQualityLevel() - MCR_DistanceLOD(viewDepth) - qualityDrop);
    rays = q == 0 ? 3 : (q == 1 ? 4 : (q == 2 ? 6 : 8));
    steps = q == 0 ? 6 : (q == 1 ? 8 : (q == 2 ? 12 : 18));
    // Caps by effect radius in eye-local screen pixels; never above the quality setting or the distance LOD.
    if(MCR_OccAdaptive())
    {
        int capRays = reachPx < 3.0 ? 2 : (reachPx < 6.0 ? 3 : (reachPx < 12.0 ? 4 : (reachPx < 24.0 ? 6 : 8)));
        int capSteps = reachPx < 3.0 ? 4 : (reachPx < 6.0 ? 6 : (reachPx < 12.0 ? 8 : (reachPx < 24.0 ? 12 : 18)));
        rays = min(rays,capRays);
        steps = min(steps,capSteps);
    }
}

#if MCR_VR_LEVELS
// VR step compensation (stereo variants only)
//
// The VR level drop marches fewer steps along each direction, and fewer steps find fewer occluders (the thin ones
// fall between two steps): the occlusion gets fainter than on desktop. It is multiplied by
//     (steps without the VR drop / steps actually used) ^ MCR_VR_STEP_COMP
// which costs no depth read. Where the screen size of Reach limits the steps anyway, both counts are equal and
// nothing changes. Higher = darker in VR. Fewer directions only add noise and are not compensated.
#define MCR_VR_STEP_COMP 1.0
// Quality level 0..3 as on desktop: without the VR drop. qualityDrop as in MCR_OccBudget.
int MCR_OccLevelNoVR(float viewDepth, int qualityDrop)
{
    if(MCR_MirrorLowest()) return 0;
    int q = MCR_OccQualitySetting();
    q = q == 4 ? 1 : q;
    return max(0, q - MCR_DistanceLOD(viewDepth) - qualityDrop);
}
float MCR_VRStepComp(int refSteps, int steps)
{
    return pow(clamp((float)max(refSteps, 1) / (float)max(steps, 1), 1.0, 4.0), MCR_VR_STEP_COMP);
}
// Ray March: for the steps MCR_OccBudget returned.
float MCR_OccVRComp(float viewDepth, float reachPx, int qualityDrop, int steps)
{
    int q = MCR_OccLevelNoVR(viewDepth, qualityDrop);
    int refSteps = q == 0 ? 6 : (q == 1 ? 8 : (q == 2 ? 12 : 18));
    if(MCR_OccAdaptive())
    {
        int capSteps = reachPx < 3.0 ? 4 : (reachPx < 6.0 ? 6 : (reachPx < 12.0 ? 8 : (reachPx < 24.0 ? 12 : 18)));
        refSteps = min(refSteps, capSteps);
    }
    return MCR_VRStepComp(refSteps, steps);
}
#endif

// Reach in meters. Screen mode: the value is set for a 60 deg view and follows the zoom (same size on screen).
float MCR_ScaledReach(float meters)
{
    float reach = max(meters, MCR_TINY * 0.1);
    if(_MCR_OccScaleMode > 0.5) reach *= 1.7320508 / max(abs(LIL_MATRIX_P._m11), MCR_TINY);
    return reach;
}

// Ray March Reach.
float MCR_OccReachMeters()
{
    return MCR_ScaledReach(_MCR_OccReach);
}

// GTAO has its own Reach (_MCR_GTAOReach): its horizon search shades wider than Ray March's distance-weighted hits at
// the same value, so it uses a smaller range of values.
float MCR_GTAOReachMeters()
{
    return MCR_ScaledReach(_MCR_GTAOReach);
}

// Near-camera reach cap (Adaptive Screen Quality). Close up, a Reach of a few centimeters spans hundreds of pixels:
// every step then lands on a different, distant depth texel, so the texture cache misses on almost every read and
// the cost per pixel climbs while the avatar also fills more of the screen. The reach on screen is limited to a
// fraction of the eye height (clamped in pixels) with a soft knee, so the world-space reach is unchanged at normal
// distances and only shrinks smoothly once the camera gets very close.
#define MCR_OCC_REACH_CAP_FRAC 0.08
// Adaptive: below this view depth (m) GTAO marches 3/4 of its steps.
#define MCR_OCC_NEAR_DROP_DEPTH 0.25
#define MCR_OCC_REACH_CAP_MIN_PX 64.0
#define MCR_OCC_REACH_CAP_MAX_PX 160.0
float MCR_OccCapReach(float reach, float viewDepth, MCRDepthInfo di)
{
    float scale = 1.0;
    [branch]
    if(MCR_OccAdaptive())
    {
        float reachPx = reach * di.focalPx / max(viewDepth, 0.05);
        float capPx = clamp(di.screenSize.y * MCR_OCC_REACH_CAP_FRAC, MCR_OCC_REACH_CAP_MIN_PX, MCR_OCC_REACH_CAP_MAX_PX);
        scale = MCR_SoftCapScale(reachPx, capPx);
    }
    return reach * scale;
}

//------------------------------------------------------------------------------------------------------------------------------
// Soft SSAO: a fixed spiral of points in meters, lifted off the surface (wide, smooth gradients without grain)
//
// The points lie on a golden-angle spiral that runs from this pixel out to Radius (meters), each lifted off the surface
// plane along the smooth normal by Lift (the same lift as Spread of the SSAO above). A point is covered when the depth
// texture is in front of it. The coverage rises smoothly over one Radius of depth, which is what makes the gradient
// wide and soft, and fades out again for occluders farther in front than Front Distance.
//   The kernel is the same for every pixel and only turned by Noise: at Noise 0 neighboring pixels test the same
//   points and the result is smooth without any grain; a little Noise hides the kernel pattern.
//   Focus  : how much the points gather near this pixel (as Focus of the other methods: 0 = the whole Radius counts,
//            1 = mostly the nearest crevices). It is the exponent of the spiral's radius: 0.5 (even over the disc) .. 2.
//   Lift   : 0 = points in the surface plane (curved surfaces shade themselves), 1 = only along the normal.
//   Clean  : how much of lilMCR's self-occlusion removal is applied (slope tolerance and depth calibration of the
//            contact shadow, facet floor of the SSAO above). 0 = none: surfaces turning away from the camera get a
//            light, even shade of their own; 1 = only real occluders count.

#define MCR_SOFT_MAX_SAMPLES 32
// Occlusion at Occlusion Amount 1 for the average coverage.
#define MCR_SOFT_GAIN 2.5

float MCR_CalcSoftAO(MCRSurface s, MCRDepthInfo di, float centerScene, bool standardProjection)
{
    float radius = MCR_OccCapReach(max(_MCR_SoftRadius, 0.0005), s.viewDepth, di);
    float pixelWeight = MCR_SubPixelFade(radius * di.focalPx / s.viewDepth);
    int q = MCR_OccQualityLevel();
    int samples = q == 0 ? 8 : (q == 1 ? 12 : (q == 2 ? 20 : 32));
    // One exit point only (see MCR_CalcSSAO).
    if(pixelWeight <= 0.0) samples = 0;

    float clean = saturate(_MCR_SoftClean);
    float bias = max(_MCR_SoftBias, 0.0);
    float depthBias = 0.0;
    [branch]
    if(clean > 0.0)
    {
        // Depth texture precision drops with distance, and a depth texel read at its center differs from the sample
        // point by up to ~0.7 px of the surface's depth slope (see MCR_CalcContactShadow).
        float3 viewRay = MCR_ViewRay(s.centerCS, di);
        float facingRay = abs(dot(s.nView, viewRay)) * rsqrt(max(dot(viewRay, viewRay), MCR_EPS));
        float slopePx = s.depth * length(s.nView.xy) / (max(di.focalPx, MCR_EPS) * max(facingRay, 0.05));
        bias += (s.depth * 0.0003 + min(slopePx, 0.02)) * clean;
        // The depth texture can hold this surface slightly closer to the camera than this pass draws it.
        float offset = s.depth - centerScene;
        depthBias = offset > 0.0 && offset < 0.01 ? offset * clean : 0.0;
    }
    float invRadius = 1.0 / radius;
    // Front Distance (as the SSAO above): occluders farther in front do not count; they fade out over its outer 3/4.
    // Never shorter than the Radius, so the coverage can reach its full value.
    float rangeEnd = max(_MCR_SoftDepthReach, radius * 1.25);
    float rangeStart = max(rangeEnd * 0.25, radius);
    float spiralPower = lerp(0.5, 2.0, saturate(_MCR_SoftFocus));
    float liftAmount = saturate(_MCR_SoftLift);
    float rotate = MCR_IGN(s.centerCS) * saturate(_MCR_OccNoise) * MCR_TWO_PI;

    // Sample frame in clip space: pre-scale T, B, N and facetH outside the loop.
    float invDirLen = rsqrt(max((1.0 - liftAmount) * (1.0 - liftAmount) + liftAmount * liftAmount, MCR_EPS));
    float sideScale = (1.0 - liftAmount) * invDirLen;
    float normScale = liftAmount * invDirLen;
    float3 axisT;
    float3 axisB;
    MCR_OrthoBasis(s.nView, axisT, axisB);
    float4 clipO = mul(LIL_MATRIX_P, float4(s.positionVS, 1.0));
    float4 clipT = mul(LIL_MATRIX_P, float4(axisT * (radius * sideScale), 0.0));
    float4 clipB = mul(LIL_MATRIX_P, float4(axisB * (radius * sideScale), 0.0));
    float4 clipN = mul(LIL_MATRIX_P, float4(s.nView * (radius * normScale), 0.0));
    float2 pxFix = s.centerCS - MCR_ClipToEyePixel(clipO, di);
    // Facet floor (as MCR_CalcSSAO): the points follow the smooth normal, the depth texture holds the triangles.
    float3 facetH = float3(dot(axisT, s.nFacet) * sideScale, dot(axisB, s.nFacet) * sideScale, dot(s.nView, s.nFacet) * normScale);
    float4 clipF = mul(LIL_MATRIX_P, float4(s.nFacet * radius, 0.0));

    float occ = 0.0;
    float invSamples = rcp((float)max(samples, 1));
    const float kGoldCos = -0.73736888;
    const float kGoldSin = 0.67549029;
    float2 rot;
    sincos(rotate, rot.y, rot.x);
    // All quality levels use an even count. Keep both taps in their original order.
    [loop]
    for(int first = 0; first < MCR_SOFT_MAX_SAMPLES; first += 2)
    {
        if(first >= samples) break;
        [unroll]
        for(int lane = 0; lane < 2; lane++)
        {
            int i = first + lane;
            float u = ((float)i + 0.5) * invSamples;
            // Golden-angle spiral (as MCR_CalcSSAO). Radius exponent 0.5 spreads the points evenly over the disc; a larger
            // one gathers them near this pixel.
            float len = pow(max(u, 0.0), spiralPower);
            float3 d = float3(rot.x, rot.y, 1.0) * len;
            rot = float2(rot.x * kGoldCos - rot.y * kGoldSin, rot.x * kGoldSin + rot.y * kGoldCos);
            float lift = max(len * MCR_SSAO_FACET_LIFT - dot(d, facetH), 0.0) * clean;
            float4 clip = clipO + clipT * d.x + clipB * d.y + clipN * d.z + clipF * lift;
            float2 px = MCR_ClipToEyePixel(clip, di) + pxFix;
            float sceneDepth = MCR_ReadSpiralDepth(px, clip.w, di, standardProjection);
            // > 0: the depth texture is in front of the sample point (clip.w = its view depth).
            float delta = clip.w - sceneDepth - depthBias - bias;
            // Nonpositive gaps already have zero coverage after saturation.
            occ += smoothstep(0.0, 1.0, delta * invRadius) * (1.0 - smoothstep(rangeStart, rangeEnd, delta));
        }
    }
    occ /= (float)max(samples, 1);

    // Edge Rejection: surfaces seen nearly edge-on (the silhouette) have unreliable neighbors in the depth texture.
    float3 viewDir = -s.positionVS * rsqrt(max(dot(s.positionVS, s.positionVS), MCR_EPS));
    float facing = saturate(dot(s.nView, viewDir));
    occ *= lerp(1.0, smoothstep(0.0, 0.35, facing), saturate(_MCR_SSAOEdgeReject));

    float ao = saturate(occ * MCR_SOFT_GAIN * max(_MCR_OccAmount, 0.0));
    return MCR_OccContrastMap(ao) * pixelWeight;
}

// Focus 0 = far occluders count almost as much as near ones, 1 = only the nearest crevices.
float MCR_OccFocusPower()
{
    return lerp(0.5, 6.0, saturate(_MCR_OccFocus));
}

float MCR_OccFalloff(float x, float k)
{
    return pow(saturate(1.0 - x), k);
}

// Per-pixel constants of the hit test.
struct MCRHitParams
{
    float2 pxFix;       // projection of this surface vs SV_Position (sub-pixel)
    float bias;         // gap that still counts as "on the surface"
    float edge;         // width of the soft hit edge (Softness)
    float thickness;    // occluders deeper than this behind the visible surface count less
    float farLimit;     // occluders this far in front are something else (another player, a hand)
    float tolerance;    // self-occlusion tolerance of the tangent plane
};

// How much the depth texture hides the ray point at this clip position (0..1).
float MCR_RTHitAt(float4 clip, MCRSurface s, MCRDepthInfo di, MCRHitParams hp, out bool onScreen)
{
    float2 px = MCR_ClipToEyePixel(clip, di) + hp.pxFix;
    onScreen = clip.w > 0.01 && MCR_InsideEye(px, di);
    if(!onScreen) return 0.0;

#if defined(LIL_HDRP)
    float sceneDepth = MCR_ReadDepth(px, di);
#else
    // The texel is computed once: this read (at px) and the center rebuild below share it.
    float2 texel = MCR_DepthTexel(px * di.invScreenSize, di);
    float sceneDepth = MCR_ReadDepthTexel(texel, px, di);
#endif
    float gap = clip.w - sceneDepth - hp.bias;               // > 0: the point is hidden
    [branch]
    if(gap <= 0.0 || gap >= hp.farLimit * 2.0) return 0.0;   // visible, or far in front: no occluder
    float hit = smoothstep(0.0, hp.edge, gap);
    hit *= 1.0 - smoothstep(hp.thickness, hp.thickness * 2.0, gap) * MCR_OCC_BEHIND_REJECT;
    hit *= 1.0 - smoothstep(hp.farLimit, hp.farLimit * 2.0, gap);
    [branch]
    if(s.smoothing <= 0.0) return hit;
    // Rebuilt at the depth texel center, where the depth was stored (see MCR_DepthTexelCenter).
#if defined(LIL_HDRP)
    return hit * MCR_AboveSurface(MCR_ViewRay(MCR_DepthTexelCenter(px, di), di) * sceneDepth, s, hp.tolerance);
#else
    return hit * MCR_AboveSurface(MCR_ViewRay(MCR_DepthTexelToEyeCenter(texel, di), di) * sceneDepth, s, hp.tolerance);
#endif
}

// Which rays this pixel marches.
//  Normal    : all rays of the budget, rotated per pixel.
//  Quad set  : (2x2 quad share on) a set of 4 x m directions, rotated once per quad; direction j belongs to the pixel
//              with quadIndex == j % 4. m = rays / 2 (Balanced: the quad holds twice the budget) or rays / 4 (Max).
//              share    = this pixel marches only its own m directions; the quad exchange adds the other three.
//              fallback = (share off: silhouette, depth step, crease, a neighbor that does not march) this pixel
//                         still marches its own m directions for the neighbors (so a sharing neighbor never gets a
//                         different direction distribution), and for itself the whole set when that is not more
//                         than budget + m rays, otherwise its own m plus an independent set of the normal budget.
#define MCR_OCC_MAX_SET 16
struct MCRRaySet
{
    bool quadSet;
    bool share;
    int quadDiv;            // 2 Balanced / 4 Max: share of the budget each pixel marches
    int quadIndex;          // 0..3 position inside the 2x2 quad
    float quadRotation;     // 0..1 rotation shared by the quad (already scaled by Noise)
    int rays;               // budget (MCR_OccBudget)
    int steps;
};

// Own directions per pixel in the quad set.
int MCR_RayOwnCount(MCRRaySet set)
{
    // quadDiv is 2 or 4, selected once per material.
    return set.quadDiv == 4 ? ((set.rays + 3) >> 2) : ((set.rays + 1) >> 1);
}

// Directions in the whole set (also exchanged so that partners agree on it).
int MCR_RaySetSize(MCRRaySet set)
{
    return set.quadSet ? MCR_RayOwnCount(set) * 4 : set.rays;
}

// Returns the sums of every ray this pixel marched for itself: (occlusion sum, occluder distance sum, rays). The
// distance sum is weighted by occlusion. ownSums: the same, only for this pixel's own directions of the quad set.
// bentSum: ray directions weighted by how much of each ray got through (least occluded direction, unnormalized).
float3 MCR_RayMarchSums(MCRSurface s, MCRDepthInfo di, float reach, MCRRaySet set, out float3 ownSums, out float3 bentSum)
{
    bentSum = 0.0;
    int steps = set.steps;
    float k = MCR_OccFocusPower();
    float2 noise = MCR_OccNoiseValues(s.centerCS);

    // Phase A: directions of the quad set (j = firstA + n * strideA, azimuths of setSize).
    // Phase B: an independent normal set (j = 0..rays-1, azimuths of rays), only without the quad set or in the
    //          large fallback.
    int setSize = MCR_RaySetSize(set);
    int countA = 0;
    int firstA = 0;
    int strideA = 1;
    int countB = set.rays;
    if(set.quadSet)
    {
        noise.x = set.quadRotation;
        int own = MCR_RayOwnCount(set);
        countB = 0;
        if(set.share)
        {
            countA = own;
            firstA = set.quadIndex;
            strideA = 4;
        }
        else if(setSize <= set.rays + own)
        {
            countA = setSize;
        }
        else
        {
            countA = own;
            firstA = set.quadIndex;
            strideA = 4;
            countB = set.rays;
        }
    }
    int total = countA + countB;

    // Soft: a hit lets part of the ray through (averages several steps, less noise). Softness 0: the first hit decides.
    // The partial opacity is per step, scaled so that the quality level (step count) does not change the level.
    float opacity = lerp(1.0, 1.0 - pow(0.45, 7.0 / (float)steps), saturate(_MCR_OccSoftness * 4.0));
    float sinMax = sin(radians(clamp(_MCR_OccAngle, 10.0, 90.0)));

    float3 axisA;
    float3 axisB;
    MCR_OrthoBasis(s.nView, axisA, axisB);
    float3 origin = s.positionVS + s.nView * (s.depth * 0.0004);
    // All rays share the projected origin and step denominator.
    float4 clipOrigin = mul(LIL_MATRIX_P, float4(origin, 1.0));
    float invSteps = 1.0 / (float)steps;
    float azimuthA = MCR_TWO_PI / (float)max(setSize, 1);
    float azimuthB = MCR_TWO_PI / (float)max(set.rays, 1);
    MCRHitParams hp;
    hp.pxFix = s.centerCS - MCR_ViewToEyePixel(s.positionVS, di);
    hp.bias = 0.005 * reach;
    hp.thickness = max(_MCR_OccThickness, MCR_TINY);
    hp.edge = max(s.depth * 0.0003, hp.thickness * lerp(0.05, 0.35, saturate(_MCR_OccSoftness)));
    hp.farLimit = max(hp.thickness * 3.0, reach * 2.0);
    hp.tolerance = s.depth * 0.0004;

    float3 sums = float3(0.0, 0.0, 0.0);
    ownSums = float3(0.0, 0.0, 0.0);
    [loop]
    for(int n = 0; n < min(MCR_OCC_MAX_SET, total); n++)
    {
        bool phaseA = n < countA;
        int j = phaseA ? firstA + n * strideA : n - countA;
        float ray = (float)j;
        // Cosine-weighted directions inside the Angle cone: evenly spaced azimuths (rotated per pixel / quad),
        // elevations from a golden-ratio sequence so that the few rays do not all lean the same way.
        // Phase B is offset by half a step so that it does not repeat phase A's directions.
        float u = frac(ray * MCR_GOLDEN_RATIO + (phaseA ? 0.5 : 0.25) + noise.x * 0.5);
        float sinTheta = sqrt(u) * sinMax;
        float cosTheta = sqrt(max(1.0 - sinTheta * sinTheta, 0.0));
        float phi = phaseA ? (ray + noise.x) * azimuthA : (ray + noise.x + 0.5) * azimuthB;
        float sp;
        float cp;
        sincos(phi, sp, cp);
        float3 dir = (axisA * cp + axisB * sp) * sinTheta + s.nView * cosTheta;
        // Facet floor (as MCR_CalcSSAO): the directions follow the smooth normal, but the depth texture holds the
        // triangles. Where the two disagree (edited normals, a vertex normal that points away from the camera), part of
        // the rays would start out below the triangle itself and hit it a few millimeters on: a shade over the whole
        // surface, in one band per triangle. Every direction is kept at least MCR_SSAO_FACET_LIFT above the triangle.
        float below = MCR_SSAO_FACET_LIFT - dot(dir, s.nFacet);
        if(below > 0.0) dir = normalize(dir + s.nFacet * below);
        MCRClipRay cr;
        cr.origin = clipOrigin;
        cr.dir = mul(LIL_MATRIX_P, float4(dir, 0.0));

        float visible = 1.0;
        float rayOcc = 0.0;
        float rayDist = 0.0;
        // Ray budgets and adaptive caps are even. Keep visibility and distance updates in ray order.
        [loop]
        for(int first = 0; first < min(MCR_OCC_MAX_STEPS, steps); first += 2)
        {
            bool stop = false;
            [unroll]
            for(int lane = 0; lane < 2; lane++)
            {
                int i = first + lane;
                float f = saturate(((float)i + 0.75 + noise.y) * invSteps);
                float x = f * f;
                float dist = reach * x;             // denser close to the surface
                bool onScreen;
                float hit = MCR_RTHitAt(cr.origin + cr.dir * dist, s, di, hp, onScreen);
                stop = stop || !onScreen || f >= 1.0;
                if(stop) hit = 0.0;
                // Misses have zero weight. Keep the scalar accumulation in the same order.
                // x is already the normalized squared step distance.
                float w = hit * opacity * MCR_OccFalloff(x, k);
                rayOcc += visible * w;
                rayDist += visible * w * x;
                visible *= 1.0 - w;
                stop = stop || visible < 0.02;
            }
            if(stop) break;
        }
        float3 r = float3(rayOcc, rayDist, 1.0);
        sums += r;
        bentSum += dir * saturate(1.0 - rayOcc);
        if(phaseA && set.quadSet && (j & 3) == set.quadIndex) ownSums += r;
    }
    return sums;
}

// Partial sums -> (occlusion 0..1 after Amount / Contrast, mean occluder distance 0..1 for the tint).
// weight = mask x sub-pixel fade of this pixel.
float2 MCR_RayFinalize(float3 sums, float weight)
{
    float occ = saturate(sums.x / max(sums.z, MCR_EPS)) * MCR_MARCH_GAIN;
    float meanDistance = sums.y / max(sums.x, MCR_EPS);
    // Remove the faint noise floor; a reach smaller than about a pixel only flickers.
    occ = max(occ - 0.01, 0.0) * weight;
    return float2(MCR_OccContrastMap(occ * max(_MCR_OccAmount, 0.0)), saturate(meanDistance));
}

//------------------------------------------------------------------------------------------------------------------------------
// GTAO: ground-truth based ambient occlusion
//
// The hemisphere is cut into slices that contain the view direction. In each slice the depth texture is walked in both
// screen directions to find the highest occluder angle (horizon) inside Reach, and the visible arc between the two
// horizons is integrated in closed form, weighted by the cosine to the normal projected into the slice. Unlike counting
// hits, the result is the real occluded fraction of the cosine-weighted hemisphere: a narrow gap darkens strongly and a
// gentle slope only a little, at any distance and Reach.
//   Front Distance: the walk covers Reach along the surface (how far shading spreads sideways), but an occluder found
//               there may sit up to Front Distance away from the point (in front of / above the surface): hair, a chin
//               or a hand a few centimeters off the skin still shades it without the shading growing wider. It follows
//               Reach's scaling (screen mode, near-camera cap) and is never shorter than Reach.
//   Focus     : where the distance falloff starts. An occluder keeps its full angle up to that point and fades out
//               linearly to Front Distance (0 = almost to the end, 1 = from about a fifth of it on). The falloff blends the
//               horizon angle itself, so it is kept flat near the surface: a steep curve would erase most of the result.
//   Thickness : occluders are assumed to be about this thick. Only when the depth texture jumps more than Thickness
//               behind the occluder that set the horizon (the walk has passed a strand or a finger and sees what lies
//               behind it) does the horizon relax back toward the surface. A continuous overhang (hair over the face,
//               the chin over the neck) keeps its horizon even though its angle naturally drops with distance.
//   Tint      : the near / far tint follows where the horizon occluder sits in the falloff: inside the full-weight zone
//               it is "near", toward Reach it moves to "far" (where its occlusion is also fading).
//   Wide Reach: optional second, wider band of steps whose occluders count with Wide Amount (large soft shading).
//   Triangle floor: the slice uses the smooth normal for its cosine weight, but the depth texture holds the triangles.
//   Where they disagree (curved low-poly spots, faces with edited normals) the neighboring triangles rise above the
//   smooth tangent plane and a flat-shaded face would darken all over. In each slice the lowest horizon is therefore
//   the higher of the smooth and the triangle tangent, and the visibility is measured against what that floor alone
//   leaves open, so an open surface is fully visible whatever its normals are.
//   The cosine-weighted visibility is raised to a power before it becomes occlusion: the raw value of a mostly open
//   surface stays close to 1 and would read as a faint veil, the power gives creases and overlaps their usual depth.

#define MCR_GTAO_MAX_SLICES 6
#define MCR_GTAO_MAX_STEPS 12
#define MCR_HALF_PI 1.57079632679
// Visibility -> occlusion curve (occlusion = 1 - visibility^power).
#define MCR_GTAO_POWER 2.2
// Horizon relax per step once the walk is behind a thin occluder.
#define MCR_GTAO_THIN_RELAX 0.25
// Rise above the triangle plane per unit of distance that is still treated as the surface itself (about 4.6 degrees,
// the same slope as the Ray March / Contact Shadow self-occlusion tolerance).
#define MCR_GTAO_POLY_TOLERANCE 0.08

// Visible arc between the view direction and horizon angle h, in a slice with projected normal angle n.
float MCR_GTAOArc(float h, float n, float cosN, float sinN)
{
    return (cosN + 2.0 * h * sinN - cos(2.0 * h - n)) * 0.25;
}

// Edge Gradient: sideways fade of an occluder by where it sits in its band (f = 0 at the start of the band, 1 at its
// end: Reach for the inner band, Wide Reach for the wide one). The distance falloff above is measured against Front
// Distance, which is usually several times Reach, so without this every occluder inside Reach counts fully and the
// shading stops with a hard edge where the walk ends. soft = 0 keeps that hard edge.
// Two parts, both growing with soft:
//   edge  : smooth fade over the outer soft x 100 % of the band (no visible end of the walk),
//   curve : (1 - f)^(2.5 soft), a weight that already drops from the center on, so the shading is darkest right at the
//           occluder and thins out over the whole band instead of staying flat and fading only at the rim.
// A farther occluder only lowers its own weight: a nearer one still sets the horizon, so the shading darkens toward
// the occluder and fades out smoothly away from it.
#define MCR_GTAO_GRADIENT_POWER 2.5
float MCR_GTAOEdgeFade(float f, float invSoft, float exponent)
{
    float s = saturate((1.0 - f) * invSoft);
    // Avoid pow(0,0) at the outer edge with zero softness.
    return s * s * (3.0 - 2.0 * s) * pow(max(1.0 - f, 0.00001), exponent);
}

// Steps per side for quality 0..3 before the adaptive cap (_MCR_GTAOFullSteps: the earlier full count).
int MCR_GTAOBaseSteps(int q)
{
    if(_MCR_GTAOFullSteps > 0.5) return q == 0 ? 4 : (q == 1 ? 6 : (q == 2 ? 8 : 12));
    return q == 0 ? 3 : (q == 1 ? 4 : (q == 2 ? 6 : 8));
}

// Slices and steps per side for quality 0..3, lowered by the distance LOD and optional near-cap drop.
void MCR_GTAOBudget(float viewDepth, float reachPx, int qualityDrop, out int slices, out int steps)
{
    int q = max(0, MCR_OccQualityLevel() - MCR_DistanceLOD(viewDepth) - qualityDrop);
    slices = q == 0 ? 2 : (q == 1 ? 3 : (q == 2 ? 4 : 6));
    // Steps per side: 3 / 4 / 6 / 8, or the earlier 4 / 6 / 8 / 12 with Full Steps. The grain comes from the number of
    // slices, and the per-pixel step jitter hides the coarser steps: about 1.3-1.5x faster, same grain.
    steps = MCR_GTAOBaseSteps(q);
    if(MCR_OccAdaptive())
    {
        // A few pixels of Reach cannot hold more distinct steps than pixels.
        steps = min(steps, (int)clamp(ceil(reachPx * 0.75), 2.0, (float)MCR_GTAO_MAX_STEPS));
        // Very close: 3/4 of the steps per side, slices kept (the grain comes from the slices; the per-pixel step
        // jitter hides the longer steps).
        if(viewDepth < MCR_OCC_NEAR_DROP_DEPTH) steps = max(2, (steps * 3 + 3) / 4);
    }
}

#if MCR_VR_LEVELS
// VR step compensation of GTAO for the steps MCR_GTAOBudget returned (see MCR_VR_STEP_COMP).
float MCR_GTAOVRComp(float viewDepth, float reachPx, int qualityDrop, int steps)
{
    int q = MCR_OccLevelNoVR(viewDepth, qualityDrop);
    int refSteps = MCR_GTAOBaseSteps(q);     // same table as MCR_GTAOBudget
    if(MCR_OccAdaptive())
    {
        refSteps = min(refSteps, (int)clamp(ceil(reachPx * 0.75), 2.0, (float)MCR_GTAO_MAX_STEPS));
        if(viewDepth < MCR_OCC_NEAR_DROP_DEPTH) refSteps = max(2, (refSteps * 3 + 3) / 4);   // not compensated
    }
    return MCR_VRStepComp(refSteps, steps);
}
#endif

// Specialize the two bands separately so the inner loop uses only squared spacing.
// False means the walk left this eye and the next band must not resume it.
bool MCR_GTAOTraceBand(MCRSurface s, MCRDepthInfo di, float3 origin, float2 stepPx, float3 viewDir,
    float reach, float lowCos, int count, bool wide, bool useOuterFade,
    float wideReach, float jitter, float focus, float decay, float edgeSoft, float reachLenPx,
    inout float horizonCos, inout float distOut, inout float occluderDepth, float rawLen, inout float rawCos)
{
    float thickness = max(_MCR_OccThickness, MCR_TINY);
    float farDist = max(_MCR_GTAODepthReach * reach / max(_MCR_GTAOReach, MCR_TINY), reach);
    float wideScale = reach / max(wideReach, reach);
    // At full wide strength the inner pass uses the outer fade. Keep the original
    // inner radius boundary for the tint transition, even when the weight extends beyond it.
    float innerFadeScale = !useOuterFade && _MCR_GTAOWideAmount >= 1.0 ? wideScale : 1.0;
    float invCount = rcp((float)max(count, 1));
    float wideAmount = saturate(_MCR_GTAOWideAmount);
    float wideTintWeight = smoothstep(0.0, 0.01, wideAmount);
    float wideRatio = wideReach / reach;
    float invReachLen = rcp(max(reachLenPx, 0.5));
    float maxInnerDistPx = max(1.0, invReachLen);
    float invFarDist = rcp(farDist);
    float invWideFarDist = rcp(max(wideReach, farDist));
    float invFalloffSpan = rcp(max(1.0 - lerp(0.9, 0.2, focus), 0.05));
    float invEdgeSoft = rcp(max(min(edgeSoft, 1.0), 0.001));
    float edgeGradPow = MCR_GTAO_GRADIENT_POWER * edgeSoft;
    [loop]
    for(int i = 0; i < min(MCR_GTAO_MAX_STEPS, count); i++)
    {
        float t = saturate(((float)i + 0.5 + jitter) * invCount);
        float distPx = wide ? lerp(1.0, wideRatio, pow(t, 1.35)) : t * t;
        // Advance the inner samples by at least one pixel per step until the reach limit.
        // A subpixel inner band can still have a visible outer band.
        if(!wide) distPx = min(max(distPx, ((float)i + 1.0) * invReachLen), maxInnerDistPx);
        float2 px = s.centerCS + stepPx * distPx;
        if(!MCR_InsideEye(px, di)) return false;
        // GTAO walks outward. Load directly to avoid a loop-carried cache dependency.
#if defined(LIL_HDRP)
        px = MCR_DepthTexelCenter(px, di);
        float sceneDepth = MCR_ReadDepth(px, di);
#else
        float2 texel = MCR_DepthTexel(px * di.invScreenSize, di);
        px = MCR_DepthTexelToEyeCenter(texel, di);
        float sceneDepth = MCR_ReadDepthTexel(texel, px, di);
#endif
        float3 v = MCR_ViewRay(px, di) * sceneDepth - origin;
        float dist = length(v);
        // Polygon tolerance (same idea as MCR_AboveSurface of Ray March / Contact Shadow): the depth texture holds flat
        // triangles, and a neighboring triangle of a low-poly concave spot rises a few degrees above this triangle's
        // plane. That rise is not an occluder; only what rises more than MCR_GTAO_POLY_TOLERANCE x distance counts.
        float rise = dot(v, s.nFacet);
        v -= s.nFacet * clamp(rise, 0.0, dist * MCR_GTAO_POLY_TOLERANCE * s.smoothing);
        float sampleCos = dot(v, viewDir) * rsqrt(max(dot(v, v), 1e-12));
        // Shadow from GTAO: the plain highest occluder within the contact shadow length (no falloff).
        if(rawLen > 0.0 && dist <= rawLen) rawCos = max(rawCos, sampleCos);
        // Influence of this occluder by its distance (Focus) and by its sideways place (Edge Gradient).
        // When the wide band is on, both bands share one continuous envelope out to Wide Reach so there is no seam at Reach.
        float x = dist * (wide ? invWideFarDist : invFarDist);
        float primaryFade = wide ? 0.0 : MCR_GTAOEdgeFade(distPx * innerFadeScale, invEdgeSoft, edgeGradPow);
        float bandFade = primaryFade;
        if(useOuterFade)
        {
            float wf = saturate(distPx * wideScale);
            bandFade = max(bandFade, wideAmount * MCR_GTAOEdgeFade(wf, invEdgeSoft, edgeGradPow));
        }
        float w = saturate((1.0 - x) * invFalloffSpan) * bandFade;
        float candidate = lerp(lowCos, sampleCos, w);
        [flatten]
        if(candidate > horizonCos)
        {
            horizonCos = candidate;
            // Each side supplies half the slice tint, even if only the opposite
            // side casts a strong shadow. Ease in a wide-only tint over the first 1%.
            float tintDist = wide ? 1.0 : 1.0 - w;
            distOut = primaryFade > 0.0 && (useOuterFade || distPx < 1.0) ? tintDist : lerp(distOut, tintDist, wideTintWeight);
            occluderDepth = sceneDepth;
        }
        else if(occluderDepth > 0.0 && sceneDepth > occluderDepth + thickness)
        {
            // Behind a thin occluder: let the horizon sink back a little toward what this sample sees.
            horizonCos = lerp(horizonCos, max(candidate, lowCos), decay);
        }
    }
    return true;
}

// cos of the highest occluder seen from this pixel along one screen direction.
//   lowCos : cos of the tangent plane in this slice (no occluder)
//   distOut: distance of the occluder that set the horizon, relative to Reach (for the near / far tint)
//   origin : this surface lifted by the depth precision, so the surface itself stays below the tangent plane
float MCR_GTAOHorizon(MCRSurface s, MCRDepthInfo di, float3 origin, float2 stepPx, float3 viewDir, float reach, float lowCos,
    int steps, float wideSteps, float wideReach, float jitter, float focus, float decay, float edgeSoft, out float distOut,
    float rawLen, inout float rawCos)
{
    float horizonCos = lowCos;
    distOut = 0.0;
    float occluderDepth = -1.0;     // depth of the occluder that set the horizon (-1 = none yet)
    // Reach of this slice on screen (pixels). Every inner step moves at least one new pixel, so the inner band holds at
    // most that many steps: otherwise step i would be pushed out to i + 1 pixels, past Reach, and a small Reach could
    // never shade smaller than the step count in pixels.
    float reachLenPx = length(stepPx);
    int inner = reachLenPx < 0.5 ? 0 : min(steps, (int)max(1.0, floor(reachLenPx)));
    // A single fade is enough at both endpoints. At full strength the outer
    // envelope dominates because its normalized radius never exceeds the inner one.
    float wideAmount = saturate(_MCR_GTAOWideAmount);
    bool inside;
    [branch]
    if(wideAmount > 0.0 && wideAmount < 1.0)
        inside = MCR_GTAOTraceBand(s, di, origin, stepPx, viewDir, reach, lowCos, inner, false, true,
            wideReach, jitter, focus, decay, edgeSoft, reachLenPx, horizonCos, distOut, occluderDepth, rawLen, rawCos);
    else
        inside = MCR_GTAOTraceBand(s, di, origin, stepPx, viewDir, reach, lowCos, inner, false, false,
            wideReach, jitter, focus, decay, edgeSoft, reachLenPx, horizonCos, distOut, occluderDepth, rawLen, rawCos);
    [branch]
    if(inside && wideSteps > 0.0)
    {
        float2 innerResult = float2(horizonCos, distOut);
        MCR_GTAOTraceBand(s, di, origin, stepPx, viewDir, reach, lowCos, (int)wideSteps, true, true,
            wideReach, jitter, focus, decay, edgeSoft, reachLenPx, horizonCos, distOut, occluderDepth, 0.0, rawCos);
        if(horizonCos < innerResult.x)
        {
            horizonCos = innerResult.x;
            distOut = innerResult.y;
        }
    }
    return horizonCos;
}

//------------------------------------------------------------------------------------------------------------------------------
// GTAO Visibility Bitmask (option, _MCR_GTAOBitmask)
//
// Instead of one highest horizon per side, each slice keeps 32 angular sectors and marks the ones an occluder really
// covers: from the angle of its front surface to the angle of the same depth texel pushed back by Thickness (after
// Therrien et al. 2023, "Screen Space Indirect Lighting with Visibility Bitmask"). Light that passes behind a thin
// occluder (a strand of hair, a finger, a cloth edge) is therefore kept instead of being shut off up to the floor,
// so thin objects no longer leave a dark halo on what lies behind them. Same samples and depth reads as the horizon
// search plus one view-ray multiply per sample; the distance falloff and Edge Gradient shrink a sector toward the
// floor exactly as they lower the horizon there. Sectors are spaced by sin(angle - normal), i.e. cosine-weighted.
#define MCR_GTAO_SECTORS 32

uint MCR_SectorBits(float u0, float u1)
{
    float lo = saturate(min(u0, u1)) * MCR_GTAO_SECTORS;
    float hi = saturate(max(u0, u1)) * MCR_GTAO_SECTORS;
    uint a = (uint)clamp(floor(lo), 0.0, (float)MCR_GTAO_SECTORS);
    uint b = (uint)clamp(ceil(hi), 0.0, (float)MCR_GTAO_SECTORS);
    if(b <= a) return 0u;
    uint maskHi = b >= 32u ? 0xFFFFFFFFu : ((1u << b) - 1u);
    uint maskLo = a >= 32u ? 0xFFFFFFFFu : ((1u << a) - 1u);
    return maskHi & ~maskLo;
}

// Population count without the SM5 intrinsic (lilToon builds SM3.5 on non-D3D11 targets).
uint MCR_PopCount(uint v)
{
    v = v - ((v >> 1) & 0x55555555u);
    v = (v & 0x33333333u) + ((v >> 2) & 0x33333333u);
    v = (v + (v >> 4)) & 0x0F0F0F0Fu;
    return (v * 0x01010101u) >> 24;
}

// Angle from the view direction (signed toward +orthoDir) -> sector coordinate 0..1 of the slice hemisphere.
float MCR_SectorU(float angle, float n)
{
    return saturate(0.5 + 0.5 * sin(clamp(angle - n, -MCR_HALF_PI, MCR_HALF_PI)));
}

// One band of one side. Same sample positions, falloff and Edge Gradient as MCR_GTAOTraceBand.
bool MCR_GTAOMaskBand(MCRSurface s, MCRDepthInfo di, float3 origin, float2 stepPx, float3 viewDir, float sideSign,
    float n, float floorAngle, float reach, int count, bool wide, bool useOuterFade,
    float wideReach, float jitter, float focus, float edgeSoft, float reachLenPx,
    inout uint occMask, inout float bestW, inout float distOut)
{
    float thickness = max(_MCR_OccThickness, MCR_TINY);
    float farDist = max(_MCR_GTAODepthReach * reach / max(_MCR_GTAOReach, MCR_TINY), reach);
    float wideScale = reach / max(wideReach, reach);
    float innerFadeScale = !useOuterFade && _MCR_GTAOWideAmount >= 1.0 ? wideScale : 1.0;
    float invCount = rcp((float)max(count, 1));
    float wideAmount = saturate(_MCR_GTAOWideAmount);
    float wideRatio = wideReach / reach;
    float invReachLen = rcp(max(reachLenPx, 0.5));
    float maxInnerDistPx = max(1.0, invReachLen);
    float invFarDist = rcp(farDist);
    float invWideFarDist = rcp(max(wideReach, farDist));
    float invFalloffSpan = rcp(max(1.0 - lerp(0.9, 0.2, focus), 0.05));
    float invEdgeSoft = rcp(max(min(edgeSoft, 1.0), 0.001));
    float edgeGradPow = MCR_GTAO_GRADIENT_POWER * edgeSoft;
    [loop]
    for(int i = 0; i < min(MCR_GTAO_MAX_STEPS, count); i++)
    {
        float t = saturate(((float)i + 0.5 + jitter) * invCount);
        float distPx = wide ? lerp(1.0, wideRatio, pow(t, 1.35)) : t * t;
        if(!wide) distPx = min(max(distPx, ((float)i + 1.0) * invReachLen), maxInnerDistPx);
        float2 px = s.centerCS + stepPx * distPx;
        if(!MCR_InsideEye(px, di)) return false;
#if defined(LIL_HDRP)
        px = MCR_DepthTexelCenter(px, di);
        float sceneDepth = MCR_ReadDepth(px, di);
#else
        float2 texel = MCR_DepthTexel(px * di.invScreenSize, di);
        px = MCR_DepthTexelToEyeCenter(texel, di);
        float sceneDepth = MCR_ReadDepthTexel(texel, px, di);
#endif
        float3 ray = MCR_ViewRay(px, di);
        float3 v = ray * sceneDepth - origin;
        float dist = length(v);
        float rise = dot(v, s.nFacet);
        float3 lift = s.nFacet * clamp(rise, 0.0, dist * MCR_GTAO_POLY_TOLERANCE * s.smoothing);
        v -= lift;
        // Back of the occluder: the same texel Thickness farther from the camera.
        float3 vb = ray * (sceneDepth + thickness) - origin - lift;
        float frontAngle = sideSign * acos(clamp(dot(v, viewDir) * rsqrt(max(dot(v, v), 1e-12)), -1.0, 1.0));
        float backAngle = sideSign * acos(clamp(dot(vb, viewDir) * rsqrt(max(dot(vb, vb), 1e-12)), -1.0, 1.0));
        float x = dist * (wide ? invWideFarDist : invFarDist);
        float primaryFade = wide ? 0.0 : MCR_GTAOEdgeFade(distPx * innerFadeScale, invEdgeSoft, edgeGradPow);
        float bandFade = primaryFade;
        if(useOuterFade)
        {
            float wf = saturate(distPx * wideScale);
            bandFade = max(bandFade, wideAmount * MCR_GTAOEdgeFade(wf, invEdgeSoft, edgeGradPow));
        }
        float w = saturate((1.0 - x) * invFalloffSpan) * bandFade;
        [branch]
        if(w > 0.0)
        {
            // Falloff: the covered sector shrinks toward the floor (where it covers nothing).
            float a0 = lerp(floorAngle, frontAngle, w);
            float a1 = lerp(floorAngle, backAngle, w);
            occMask |= MCR_SectorBits(MCR_SectorU(a0, n), MCR_SectorU(a1, n));
            if(w > bestW)
            {
                bestW = w;
                distOut = wide ? 1.0 : 1.0 - w;
            }
        }
    }
    return true;
}

// Both bands of one side (as MCR_GTAOHorizon).
void MCR_GTAOMaskSide(MCRSurface s, MCRDepthInfo di, float3 origin, float2 stepPx, float3 viewDir, float sideSign,
    float n, float floorAngle, float reach, int steps, float wideSteps, float wideReach, float jitter, float focus,
    float edgeSoft, inout uint occMask, out float distOut)
{
    distOut = 0.0;
    float bestW = 0.0;
    float reachLenPx = length(stepPx);
    int inner = reachLenPx < 0.5 ? 0 : min(steps, (int)max(1.0, floor(reachLenPx)));
    float wideAmount = saturate(_MCR_GTAOWideAmount);
    bool inside;
    [branch]
    if(wideAmount > 0.0 && wideAmount < 1.0)
        inside = MCR_GTAOMaskBand(s, di, origin, stepPx, viewDir, sideSign, n, floorAngle, reach, inner, false, true,
            wideReach, jitter, focus, edgeSoft, reachLenPx, occMask, bestW, distOut);
    else
        inside = MCR_GTAOMaskBand(s, di, origin, stepPx, viewDir, sideSign, n, floorAngle, reach, inner, false, false,
            wideReach, jitter, focus, edgeSoft, reachLenPx, occMask, bestW, distOut);
    [branch]
    if(inside && wideSteps > 0.0)
        MCR_GTAOMaskBand(s, di, origin, stepPx, viewDir, sideSign, n, floorAngle, reach, (int)wideSteps, true, true,
            wideReach, jitter, focus, edgeSoft, reachLenPx, occMask, bestW, distOut);
}

// Returns (occlusion 0..1 after Amount / Contrast, mean occluder distance 0..1).
// bentVS: the least occluded direction (view space, unit). Per slice it points to the middle of the visible arc,
// weighted like the visibility itself; only a few ALU per slice, no extra depth reads.
// visibleFrac: cosine-weighted visible fraction before the power curve (1 = fully open).
// Shadow from GTAO (shadowLen > 0): the slice nearest to the contact shadow's light is turned onto the light, and its
// light-side walk also keeps the plain highest occluder within shadowLen. The light is shadowed where it lies below
// that horizon (soft over the Softness cone). lightValid = false when the slice could not answer (light toward / away
// from the camera, Reach shorter than the shadow, slice skipped): the caller then marches the contact shadow as usual.
float2 MCR_CalcGTAO(MCRSurface s, MCRDepthInfo di, float reach, float weight, int qualityDrop, out float3 bentVS, out float visibleFrac,
    float shadowLen, float3 lightVS, out float lightShadow, out bool lightValid)
{
    lightShadow = 0.0;
    lightValid = false;
    float reachPx = reach * di.focalPx / max(s.viewDepth, 0.05);
    int slices;
    int steps;
    MCR_GTAOBudget(s.viewDepth, reachPx, qualityDrop, slices, steps);
    #if MCR_VR_LEVELS
        weight *= MCR_GTAOVRComp(s.viewDepth, reachPx, qualityDrop, steps);
    #endif

    // Both bands share zoom and the near cap. MCR_ScaledReach and the cap keep reach positive.
    // Do not clamp the scaled denominator to MCR_TINY here or in the trace: at narrow FOVs
    // that would shrink the outer band relative to the subpixel test in Macaron_Apply.
    float reachScale = reach / max(_MCR_GTAOReach, MCR_TINY);
    float wideReach = max(_MCR_GTAOWideReach * reachScale, reach);
    float wideSteps = 0.0;
    if(_MCR_GTAOWideAmount > 0.0 && wideReach > reach * 1.05)
    {
        float wideRatioSpan = (wideReach - reach) / reach;
        wideSteps = clamp(ceil((float)steps * min(wideRatioSpan, 1.0)), 2.0, (float)max(steps, 4));
    }
    float2 noise = MCR_OccNoiseValues(s.centerCS);
    float focus = saturate(_MCR_OccFocus);
    float extent = wideSteps > 0.0 ? wideReach / reach : 1.0;
    float decay = MCR_GTAO_THIN_RELAX;
    float edgeSoft = max(_MCR_GTAOSoftness, 0.0);

    float3 viewDir = -s.positionVS * rsqrt(max(dot(s.positionVS, s.positionVS), MCR_EPS));
    float3 origin = s.positionVS + s.nFacet * (0.0005 + s.depth * 0.0004);

    // Light slice: the screen direction dir (z = 0) whose slice plane (viewDir, dir) contains the light exactly.
    int lightSliceIndex = -1;
    float lightPhi = 0.0;
    [branch]
    if(shadowLen > 0.0 && shadowLen <= reach && abs(viewDir.z) > 0.05)
    {
        float3 lPerp = lightVS - dot(lightVS, viewDir) * viewDir;
        float2 lDir = (lPerp - viewDir * (lPerp.z / viewDir.z)).xy;
        if(dot(lDir, lDir) > 1e-6)
        {
            lightPhi = atan2(lDir.y, lDir.x);
            if(lightPhi < 0.0) lightPhi += MCR_PI;          // a slice covers both sides: phi in [0, pi)
            float sliceStep = MCR_PI / (float)slices;
            int k = (int)round(lightPhi / sliceStep - noise.x);
            lightSliceIndex = ((k % slices) + slices) % slices;
        }
    }
    float visibility = 0.0;
    float openSum = 0.0;        // the same integral with only the floor horizons (fully open surface)
    float distSum = 0.0;
    float distWeight = 0.0;
    float3 bentSum = 0.0;

    [loop]
    for(int slice = 0; slice < min(MCR_GTAO_MAX_SLICES, slices); slice++)
    {
        float phi = ((float)slice + noise.x) * (MCR_PI / (float)slices);
        bool isLightSlice = slice == lightSliceIndex;
        if(isLightSlice) phi = lightPhi;        // at most half a slice spacing away from its own angle
        float3 dir;
        sincos(phi, dir.y, dir.x);
        dir.z = 0.0;

        // Slice plane: view direction and dir. Both orthoDir and axis have the exact same pre-normalized length |dir x viewDir|.
        float3 orthoDir = dir - dot(dir, viewDir) * viewDir;
        float invOrtho = rsqrt(max(dot(orthoDir, orthoDir), MCR_EPS));
        orthoDir *= invOrtho;
        float3 axis = cross(dir, viewDir) * invOrtho;
        float3 projN = s.nView - axis * dot(s.nView, axis);
        float projLen = length(projN);
        [branch]
        if(projLen < 0.001) continue;
        float cosN = saturate(dot(projN, viewDir) / projLen);
        float n = (dot(orthoDir, projN) >= 0.0 ? 1.0 : -1.0) * acos(cosN);
        float sinN = sin(n);

        // Triangle tangent in this slice (falls back to the smooth one when the triangle is edge-on to the slice).
        float3 projF = s.nFacet - axis * dot(s.nFacet, axis);
        float projFLen = length(projF);
        float cosNf = projFLen > 0.001 ? saturate(dot(projF, viewDir) / projFLen) : cosN;
        float signNf = dot(orthoDir, projF) >= 0.0 ? 1.0 : -1.0;
        float sinNf = projFLen > 0.001 ? signNf * sqrt(max(1.0 - cosNf * cosNf, 0.0)) : sinN;
        float nf = projFLen > 0.001 ? signNf * acos(cosNf) : n;
        // Floor horizons: cos(a + pi/2) = -sin(a), cos(a - pi/2) = +sin(a).
        float lowCos0 = max(-sinN, -sinNf);
        float lowCos1 = max(sinN, sinNf);
        float h0Open = clamp(min(n, nf) + MCR_HALF_PI, n - MCR_HALF_PI, n + MCR_HALF_PI);
        float h1Open = clamp(max(n, nf) - MCR_HALF_PI, n - MCR_HALF_PI, n + MCR_HALF_PI);
        float openArc = MCR_GTAOArc(h0Open, n, cosN, sinN) + MCR_GTAOArc(h1Open, n, cosN, sinN);
        openSum += projLen * openArc;

        // Screen extent of Reach along this slice (projected, so flipped / off-center projections stay correct).
        float2 stepPx = MCR_ViewToEyePixel(s.positionVS + orthoDir * reach, di) - s.centerCS;
        [branch]
        if(dot(stepPx, stepPx) * extent * extent < 0.25)
        {
            // Reach under half a pixel in this slice: nothing to find, the slice is open.
            visibility += projLen * openArc;
            bentSum += (viewDir * cos(n) + orthoDir * sin(n)) * (projLen * openArc);
            continue;
        }

        [branch]
        if(_MCR_GTAOBitmask > 0.5)
        {
            // Visibility Bitmask: covered sectors of both sides in one mask, measured against what the floor leaves open.
            uint occMask = 0u;
            float md0 = 0.0;
            float md1 = 0.0;
            MCR_GTAOMaskSide(s, di, origin, stepPx, viewDir, 1.0, n, h0Open, reach, steps, wideSteps, wideReach,
                noise.y, focus, edgeSoft, occMask, md0);
            MCR_GTAOMaskSide(s, di, origin, -stepPx, viewDir, -1.0, n, h1Open, reach, steps, wideSteps, wideReach,
                -noise.y, focus, edgeSoft, occMask, md1);
            uint allowed = MCR_SectorBits(MCR_SectorU(h1Open, n), MCR_SectorU(h0Open, n));
            uint freeBits = allowed & ~occMask;
            float allowedCount = (float)MCR_PopCount(allowed);
            float visFrac = allowedCount > 0.0 ? (float)MCR_PopCount(freeBits) / allowedCount : 1.0;
            visibility += projLen * openArc * visFrac;
            // Least occluded direction: centroid of the free sectors (4 groups of 8).
            float cSum = 0.0;
            float cW = 0.0;
            [unroll]
            for(int g = 0; g < 4; g++)
            {
                float c = (float)MCR_PopCount((freeBits >> (uint)(g * 8)) & 0xFFu);
                cSum += c * (((float)g + 0.5) * 0.25);
                cW += c;
            }
            float bentU = cW > 0.0 ? cSum / cW : 0.5;
            float bentAngleM = n + asin(clamp(bentU * 2.0 - 1.0, -1.0, 1.0));
            bentSum += (viewDir * cos(bentAngleM) + orthoDir * sin(bentAngleM)) * (projLen * openArc * visFrac);
            float sliceOccM = saturate(1.0 - visFrac);
            distSum += (md0 + md1) * 0.5 * sliceOccM;
            distWeight += sliceOccM;
            continue;
        }

        // Run both directions through the same trace. Jitter and tint stay local to each side.
        float cos0 = lowCos0;
        float cos1 = lowCos1;
        float d0 = 0.0;
        float d1 = 0.0;
        int lightSide = dot(orthoDir, lightVS) >= 0.0 ? 0 : 1;
        float rawCos = -2.0;
        [loop]
        for(int side = 0; side < 2; side++)
        {
            float d;
            float rawLen = isLightSlice && side == lightSide ? shadowLen : 0.0;
            float h = MCR_GTAOHorizon(s, di, origin, side == 0 ? stepPx : -stepPx, viewDir, reach,
                side == 0 ? lowCos0 : lowCos1, steps, wideSteps, wideReach,
                side == 0 ? noise.y : -noise.y, focus, decay, edgeSoft, d, rawLen, rawCos);
            if(side == 0) { cos0 = h; d0 = d; }
            else          { cos1 = h; d1 = d; }
        }
        [branch]
        if(isLightSlice)
        {
            // Angle of the light from the view direction in this slice, against the plain horizon on its side.
            float3 lp = lightVS - axis * dot(lightVS, axis);
            float lightAngle = acos(clamp(dot(lp, viewDir) * rsqrt(max(dot(lp, lp), 1e-12)), -1.0, 1.0));
            float horizonAngle = rawCos > -1.5 ? acos(clamp(rawCos, -1.0, 1.0)) : MCR_PI;
            float edge = max(radians(clamp(_MCR_ShadowSoftness, 0.0, 30.0)), 0.03);
            lightShadow = smoothstep(-edge, edge, lightAngle - horizonAngle);
            lightValid = true;
        }

        // Horizon angles measured from the view direction, kept inside the hemisphere of the projected normal.
        float h0 = n + clamp(acos(clamp(cos0, -1.0, 1.0)) - n, -MCR_HALF_PI, MCR_HALF_PI);
        float h1 = n + clamp(-acos(clamp(cos1, -1.0, 1.0)) - n, -MCR_HALF_PI, MCR_HALF_PI);
        float arc = MCR_GTAOArc(h0, n, cosN, sinN) + MCR_GTAOArc(h1, n, cosN, sinN);
        // Weighted by the projected normal length (the cosine weight of the slice).
        visibility += projLen * arc;
        // Middle of the visible arc (h0 on the +orthoDir side, h1 on the other).
        float bentAngle = (h0 + h1) * 0.5;
        bentSum += (viewDir * cos(bentAngle) + orthoDir * sin(bentAngle)) * (projLen * max(arc, 0.0));

        float sliceOcc = saturate(1.0 - arc / max(openArc, MCR_EPS));
        distSum += (d0 + d1) * 0.5 * sliceOcc;
        distWeight += sliceOcc;
    }

    float openVisibility = openSum > MCR_EPS ? saturate(visibility / openSum) : 1.0;
    float bentLen2 = dot(bentSum, bentSum);
    bentVS = bentLen2 > 1e-10 ? bentSum * rsqrt(bentLen2) : s.nView;
    visibleFrac = openVisibility;
    float occ = 1.0 - pow(openVisibility, MCR_GTAO_POWER);
    // Remove the faint floor left by polygon edges (scaled with the power curve above).
    occ = max(occ - 0.025, 0.0) * (1.0 / 0.975) * weight;
    return float2(MCR_OccContrastMap(occ * max(_MCR_OccAmount, 0.0)), saturate(distSum / max(distWeight, MCR_EPS)));
}

//------------------------------------------------------------------------------------------------------------------------------
// Contact Shadow toward a fixed light direction (3D screen-space ray march)

// Direction TOWARD the light in view space.
//  Space 0 Avatar : x = right as seen from the front, y = up, z = toward the front of the avatar.
//                   _MCR_AvatarBasisX/Y/Z are those axes in object space (written by the Macaron tools).
//  Space 1 Camera : x = screen right, y = screen up, z = toward the viewer.
//  Space 2 World  : world axes.
float3 MCR_LightDirView(float3 d, float spaceValue)
{
    if(dot(d, d) < MCR_EPS) d = float3(0.0, 1.0, 0.0);
    int space = (int)round(spaceValue);
    float3 dirVS;
    if(space == 1)
    {
        dirVS = d;
    }
    else
    {
        float3 dirWS = d;
        if(space == 0)
        {
            float3 dirOS = _MCR_AvatarBasisX.xyz * d.x + _MCR_AvatarBasisY.xyz * d.y + _MCR_AvatarBasisZ.xyz * d.z;
            if(dot(dirOS, dirOS) < MCR_EPS) dirOS = d;
            dirWS = mul((float3x3)LIL_MATRIX_M, dirOS);
        }
        dirVS = mul((float3x3)LIL_MATRIX_V, dirWS);
    }
    return dirVS / max(length(dirVS), MCR_EPS);
}

float3 MCR_ShadowLightDirView()
{
    return MCR_LightDirView(_MCR_ShadowDirection.xyz, _MCR_ShadowSpace);
}

// -1 Lowest / 0 Low / 1 Medium / 2 High / 3 Ultra
int MCR_ShadowQuality()
{
    return (int)clamp(round(_MCR_ShadowQuality), -1.0, 3.0);
}

// Adaptive Screen Quality of the contact shadow (material toggle, uniform per draw).
bool MCR_ShadowAdaptive()
{
    return _MCR_ShadowScreenLOD > 0.5;
}

// Near-camera length cap (Adaptive): like the occlusion reach, a long shadow seen up close spans hundreds of pixels,
// each step reads a distant depth texel and the step count doubles. The on-screen length is limited with the same
// soft knee; the cap is wider than the occlusion's because the shadow length is easy to see.
#define MCR_SHADOW_LENGTH_CAP_FRAC 0.2
#define MCR_SHADOW_LENGTH_CAP_MIN_PX 128.0
#define MCR_SHADOW_LENGTH_CAP_MAX_PX 320.0

// One point of the shadow ray: how strongly the depth texture blocks it (0..1, no length fade).
struct MCRShadowRay
{
    float3 originVS;     // ray start (surface pushed off along the normal)
    float3 surfaceVS;    // this surface
    float3 dirVS;        // toward the light
    MCRClipRay clip;     // origin / (dir * maxDist) in clip space
    float2 pxCorrection;
    float maxDist;
    float thickness;     // base thickness + slope tolerance (see MCR_CalcContactShadow)
    float edge;          // depth behind the occluder over which the hit rises to full
    float rejectDist;
    float turnedAway;    // 0..1: surface turning away from the light, the triangle plane test is lifted
    float liftNear;      // occluders nearer than this never get the lifted test
    float depthBias;     // how far the depth texture sits in front of this surface at this pixel (>= 0)
};

// Gradual hit: the hit rises to full over this fraction of the shadow length behind the occluder (plus the thickness).
#define MCR_SHADOW_EDGE_FRAC 0.15
#define MCR_SHADOW_FADE_START 0.65
// tan of the bend between the smooth tangent plane and a neighboring triangle that still counts as one surface (surface
// plane test in MCR_ShadowBlock, ~7 deg), and the soft ramp above it. The smooth plane lies between the triangles, so it
// needs less than the triangle plane did (0.18 / x2.5): with that, hair lying close over a concave spot (where the neck
// meets the shoulder) was taken for the surface and left a light streak in its shadow.
#define MCR_FACET_BEND 0.12
#define MCR_FACET_RAMP 2.0

float MCR_ShadowBlock(MCRShadowRay r, MCRSurface s, MCRDepthInfo di, float t, bool fastMode, out bool valid)
{
    float4 clip = r.clip.origin + r.clip.dir * t;
    float2 samplePx = MCR_ClipToEyePixel(clip, di) + r.pxCorrection;
    valid = clip.w >= 0.01 && MCR_InsideEye(samplePx, di);
    if(!valid) return 0.0;

    // Moved back by this pixel's own depth texture offset, so the receiver's own surface reads where it really is.
#if defined(LIL_HDRP)
    float sceneDepth = MCR_ReadDepth(samplePx, di) + r.depthBias;
#else
    // Share the texel address between the direct read and the center rebuild below.
    float2 sampleTexel = MCR_DepthTexel(samplePx * di.invScreenSize, di);
    float sceneDepth = MCR_ReadDepthTexel(sampleTexel, samplePx, di) + r.depthBias;
#endif
    // > 0: the depth texture has something in front of the ray point.
    float diff = clip.w - sceneDepth - _MCR_ShadowOffset.x;
    [branch]
    if(diff <= r.thickness * 0.5 || diff >= r.rejectDist) return 0.0;
    float h = smoothstep(r.thickness * 0.5, r.thickness * 0.5 + r.edge, diff);
    // Far in front = other player / object between camera and avatar -> not an occluder.
    h *= 1.0 - smoothstep(r.rejectDist * 0.7, r.rejectDist, diff);

    // Self-shadow tests in 3D, on the point the depth texture holds (rebuilt at the depth texel center, where the
    // depth was stored, see MCR_DepthTexelCenter).
#if defined(LIL_HDRP)
    float3 occluderVS = MCR_ViewRay(MCR_DepthTexelCenter(samplePx, di), di) * sceneDepth;
#else
    float3 occluderVS = MCR_ViewRay(MCR_DepthTexelToEyeCenter(sampleTexel, di), di) * sceneDepth;
#endif
    float3 toOccluder = occluderVS - s.positionVS;
    float occHeight = dot(toOccluder, s.nView);
    [branch]
    if(occHeight <= r.thickness) return 0.0;

    float occLen = length(toOccluder);
    float surfaceTol = r.thickness + occLen * 0.08;
    if(fastMode)
    {
        return h * lerp(1.0, smoothstep(surfaceTol, 2.0 * surfaceTol, occHeight), s.smoothing);
    }

    float facetTolerance = r.thickness + occLen * MCR_FACET_BEND;
    float lifted = 0.0;
    if(r.turnedAway > 0.0)
    {
        lifted = r.turnedAway * smoothstep(r.liftNear, r.liftNear * 2.0, occLen)
               * smoothstep(0.5, 1.0, occHeight / surfaceTol - 1.0);
    }
    h *= max(smoothstep(facetTolerance, facetTolerance * MCR_FACET_RAMP, occHeight), lifted);
    // Smooth tangent plane: the occluder must also rise above it by more than the polygon / curvature error.
    // MCR_AboveSurface would reconstruct the same offset, length and height.
    return h * lerp(1.0, smoothstep(surfaceTol, 2.0 * surfaceTol, occHeight), s.smoothing);
}

// Returns the cast shadow (0..1). backShade: side facing away from the fixed light (0..1).
float MCR_CalcContactShadow(MCRSurface s, MCRDepthInfo di, float centerScene, out float backShade)
{
    float3 lightVS = MCR_ShadowLightDirView();
    float ndl = dot(s.nLight, lightVS);
    backShade = 1.0 - smoothstep(-0.12, 0.28, ndl);

    float normalWeight = lerp(1.0, smoothstep(-0.05, 0.25, ndl), saturate(_MCR_ShadowNormalReject));

    bool adaptive = MCR_ShadowAdaptive();
    // Mirror / VR / distance LOD lower the level down to Low; only the Lowest setting itself goes below.
    int setting = MCR_ShadowQuality();
    if(MCR_MirrorLowest()) setting = min(setting, 0);
    setting = max(min(setting, 0), setting - MCR_VR_LEVELS);
    int quality = max(min(setting, 0), setting - MCR_DistanceLOD(s.viewDepth));
    int rayCount = max(quality, 0) + 1;                  // 1 / 1 / 2 / 3 / 4
    // A zero cone makes every ray identical, including the step jitter.
    if(_MCR_ShadowSoftness <= 0.0) rayCount = 1;
    // Lowest: 5 steps that never grow with the length, and fast hit-and-stop path.
    bool fastShadow = quality < 0;
    int baseSteps = quality >= 3 ? 24 : (quality == 2 ? 16 : (quality == 1 ? 12 : (quality == 0 ? 8 : 5)));
    int maxSteps = fastShadow ? baseSteps : baseSteps * 2;
    int refineSteps = fastShadow ? 0 : 3;

    MCRShadowRay r;
    r.maxDist = max(_MCR_ShadowLength, 0.001);
    r.thickness = max(_MCR_ShadowThickness, 0.0001) + s.depth * 0.0008;  // depth precision grows with distance
    // Slope tolerance: how much the depth of the surface changes over one pixel on screen. Seen at a grazing angle, a
    // depth texel read at its center differs from the ray by up to ~0.7 px of that slope. From the smooth normal, not
    // the triangle's: a per-triangle value made the leftover bands stop at triangle edges (sharp-edged patches).
    // Capped, so a nearly edge-on surface does not swallow every occluder.
    float3 viewRay = MCR_ViewRay(s.centerCS, di);
    float facing = abs(dot(s.nView, viewRay)) * rsqrt(max(dot(viewRay, viewRay), MCR_EPS));
    {
        float slopePx = s.depth * length(s.nView.xy) / (max(di.focalPx, MCR_EPS) * max(facing, 0.05));
        r.thickness += min(slopePx * 0.75, 0.04);
    }
    // Nearly edge-on (extreme angles): the depth texture cannot resolve the surface at all there, so the shadow fades
    // out instead of showing leftover bands. Such a surface covers only a thin strip of the screen.
    float grazingWeight = smoothstep(0.05, 0.18, facing);
    r.rejectDist = max(_MCR_ShadowReject, r.thickness * 2.0);
    // Toward the side facing away from the light the ray leaves the surface at a flat angle, and the triangle plane
    // test answered per triangle: one triangle still passed the occluder, its neighbor did not (a light gap with
    // triangle-shaped edges between the cast shadow and the back shade). There the surface is about to be in its own
    // shade anyway, so the test is lifted gradually by the smooth normal, which has no steps between triangles.
    // Only in the band where the back shade fades in, and only with Back Side Shade in use: further round the back
    // shade covers the surface by itself, and without it the far side stays as clean as before.
    r.turnedAway = (1.0 - smoothstep(0.3, 0.6, ndl)) * smoothstep(-0.3, -0.1, ndl) * saturate(_MCR_ShadowBackShade * 4.0);
    // Not where the triangle and the smooth normal disagree (faces with edited normals, a nose tip): the smooth
    // normal does not tell there which way the surface really turns.
    r.turnedAway *= smoothstep(0.7, 0.85, dot(s.nFacet, s.nView));
    r.liftNear = 0.006 + r.thickness * 3.0;
    // Self calibration: the depth texture does not always hold this surface exactly where this pass draws it (shadow
    // caster bias of the depth render, depth precision, a slightly different vertex result). An offset of a few
    // millimeters toward the camera made the receiver shadow itself in patches with layered bands at any thickness
    // below that offset. It is measured at this pixel and taken off every read of the ray. Only small offsets in
    // front count: a larger difference is another surface (transparent materials, something in front).
    {
        float bias = s.depth - centerScene;
        r.depthBias = bias > 0.0 && bias < 0.01 ? bias : 0.0;
    }

    // Long shadows: more steps (up to x2) so one step stays a few pixels on screen.
    float lengthPx = r.maxDist * di.focalPx / max(s.viewDepth, 0.05);
    if(adaptive)
    {
        float capPx = clamp(di.screenSize.y * MCR_SHADOW_LENGTH_CAP_FRAC, MCR_SHADOW_LENGTH_CAP_MIN_PX, MCR_SHADOW_LENGTH_CAP_MAX_PX);
        float lengthScale = MCR_SoftCapScale(lengthPx, capPx);
        r.maxDist *= lengthScale;
        lengthPx *= lengthScale;
    }
    float pixelWeight = MCR_SubPixelFade(lengthPx);
    // Set the budget to zero instead of returning early so backShade remains available.
    // The maximum cast contribution cannot exceed these three weights. When the
    // back shade already covers it, only the optional penumbra tint can still use it.
    float backCover = backShade * saturate(_MCR_ShadowBackShade);
    float maxCast = saturate(normalWeight * grazingWeight) * pixelWeight;
    if(maxCast <= 0.0 || (backCover >= maxCast && (_MCR_ShadowEdgeWarmth <= 0.0 || backCover >= 1.0))) rayCount = 0;
    // Gradual hit: a ray that only just passes behind an occluder (the rim of the shadow) is shaded a little, one that
    // goes deeper behind it fully. The depth over which it rises grows with the shadow length, so a long shadow gets
    // a soft rim instead of a hard, stepped one; never narrower than the thickness.
    r.edge = r.thickness + r.maxDist * MCR_SHADOW_EDGE_FRAC;
    // With Adaptive Screen Quality on, do not march more than ~1 step per 2 px (minimum 4 steps) on short shadows.
    int minSteps = adaptive ? min(baseSteps, max(4, (int)ceil(lengthPx * 0.5))) : baseSteps;
    // Near (Adaptive): a shadow that already spans ~100-200 px on screen keeps 1.25x the base steps instead of 2x.
    // The per-pixel jitter hides the longer steps there, and close up the avatar fills the screen.
    if(adaptive && !fastShadow)
        maxSteps = (int)round(lerp((float)maxSteps, (float)baseSteps * 1.25, smoothstep(96.0, 192.0, lengthPx)));
    int stepCount = (int)clamp(ceil(lengthPx / 4.0), (float)minSteps, (float)maxSteps);
    // Several rays: each takes half the steps, offset so the rays together cover the full step density.
    if(rayCount > 1) stepCount = max(4, (stepCount + 1) / 2);
    // Steps still longer than ~3 px: offset them per pixel so thin occluders do not repeat as layers.
    float stepPx = lengthPx / (float)stepCount;
    float jitterAmount = max(saturate(_MCR_ShadowJitter), saturate((stepPx - 3.0) / 6.0) * 0.6);
    float noise = MCR_IGN(s.centerCS);
    float stepShift = mad(noise, jitterAmount, -0.5 * jitterAmount);   // -0.5..0.5 of the jitter amount

    // Ray origin: this surface, pushed off along the smooth normal (removes self shadowing on polygon edges).
    r.surfaceVS = s.positionVS;
    r.originVS = r.surfaceVS + s.nView * (_MCR_ShadowOffset.y + s.depth * 0.0005);
    // Projection of the origin can differ by a fraction of a pixel from SV_Position; correct it.
    r.pxCorrection = s.centerCS - MCR_ViewToEyePixel(r.surfaceVS, di);

    float3 tangent;
    float3 bitangent;
    MCR_OrthoBasis(lightVS, tangent, bitangent);
    float coneTan = tan(radians(clamp(_MCR_ShadowSoftness, 0.0, 30.0)));

    float total = 0.0;
    [loop]
    for(int ray = 0; ray < min(4, rayCount); ray++)
    {
        // Soft shadow: with more than one ray the directions sit on a ring inside the light cone, rotated per pixel.
        float2 ring = 0.0;
        if(rayCount > 1)
        {
            sincos(((float)ray + noise) * (MCR_TWO_PI / (float)rayCount), ring.y, ring.x);
            ring *= coneTan * (0.55 + 0.35 * frac((float)ray * MCR_GOLDEN_RATIO + stepShift));
        }
        r.dirVS = normalize(lightVS + tangent * ring.x + bitangent * ring.y);
        float rayShift = stepShift + (rayCount > 1 ? (float)ray / (float)rayCount - 0.5 * (1.0 - 1.0 / (float)rayCount) : 0.0);
        r.clip = MCR_MakeClipRay(r.originVS, r.dirVS * r.maxDist);

        float hit = 0.0;
        float prevT = 0.0;
        float entry = -1.0;     // where the ray enters the nearest occluder (< 0: not found yet)
        [loop]
        for(int i = 0; i < min(48, stepCount); i++)
        {
            float t = saturate(((float)i + 0.5 + rayShift) / (float)stepCount);
            bool valid;
            float h = MCR_ShadowBlock(r, s, di, t, fastShadow, valid);
            if(!valid) break;

            [branch]
            if(h > 0.5 && entry < 0.0)
            {
                // First solid hit = nearest occluder. Find where the ray enters it (3 halvings) so the length fade
                // is continuous instead of jumping from step to step (the layered look of long shadows).
                float hi = t;
                // Before the fade starts every possible entry has the same weight.
                // Keep entry = t even when skipping refinement, so later hits cannot replace it.
                [branch]
                if(!fastShadow && t > MCR_SHADOW_FADE_START)
                {
                    float lo = prevT;
                    [loop]
                    for(int k = 0; k < min(3, refineSteps); k++)
                    {
                        float mid = (lo + hi) * 0.5;
                        bool midValid;
                        if(MCR_ShadowBlock(r, s, di, mid, fastShadow, midValid) > 0.5 && midValid) hi = mid;
                        else lo = mid;
                    }
                }
                entry = hi;
            }
            // Fade at the end of the ray, measured where the occluder begins once that is known.
            hit = max(hit, h * (1.0 - smoothstep(MCR_SHADOW_FADE_START, 1.0, entry >= 0.0 ? entry : t)));
            // Fully behind the occluder (or fast hit-and-stop): nothing darker can follow.
            if(h > 0.98 || (fastShadow && h > 0.5)) break;
            prevT = t;
        }
        total += hit;
    }

    float shadow = total / (float)max(rayCount, 1);
    // Surfaces facing away from the light are already in the back shade.
    shadow *= normalWeight * grazingWeight;
    // Shadow shorter than ~1px only flickers.
    return saturate(shadow) * pixelWeight;
}

//------------------------------------------------------------------------------------------------------------------------------
// Helpers

// Mask texture value -> multiplier. amount 0 ignores the mask (always 1), amount 1 uses the texel as is.
// One multiply-add: value * amount + (1 - amount).
float MCR_MaskFactor(float value, float amount)
{
    float a = saturate(amount);
    return mad(saturate(value), a, 1.0 - a);
}

// Darkening layer. mode 0 scales the color by shade (keeps the hue of the base, default); any other mode takes
// away what shade is missing from white (also darkens very bright / saturated colors evenly). amount moves the
// base toward the fully applied color. The mode is a material constant, so the select costs no divergence.
float3 MCR_Composite(float3 base, float3 shade, float amount, float mode)
{
    float3 full = mode < 0.5 ? base * shade : base + shade - 1.0;
    return max(lerp(base, full, saturate(amount)), 0.0);
}

// Directional Reflection Occlusion: half angle (radians) of the reflection lobe tested against the visible cone.
#define MCR_SPEC_OCC_LOBE 0.35

// Darkness (1 - luminance) of the default occlusion tint (0.37 gray): Albedo Tint is fully applied from here on.
#define MCR_TINT_REF_DARK 0.63

// Hue of the base color at luminance 1 (saturation raised), used to color the occlusion like light bounced
// inside a crease of the same material.
float3 MCR_AlbedoChroma(float3 albedo)
{
    float3 lumW = float3(0.2126, 0.7152, 0.0722);
    float lum = dot(albedo, lumW);
    float3 c = max(lerp(lum.xxx, albedo, 1.6), 0.0);
    c /= max(dot(c, lumW), 0.02);
    return clamp(c, 0.0, 2.0);
}

// Screen-space depth-rim light: detects real silhouette depth discontinuities using tangent-plane slope prediction
// so slanted flat polygons do not false-trigger and viewport borders never invent artificial halos.
float MCR_CalcDepthRim(MCRSurface s, MCRDepthInfo di, float mask)
{
    float intensity = max(_MCR_DepthRimIntensity, 0.0) * mask;
    if(intensity <= MCR_EPS || !di.present) return 0.0;

    float vLen2 = dot(s.positionVS, s.positionVS);
    float3 V = vLen2 > MCR_EPS ? (-s.positionVS * rsqrt(vLen2)) : float3(0.0, 0.0, 1.0);
    float ndv = saturate(dot(s.nView, V));
    float graz = saturate(1.0 - ndv);
    if(graz <= 1e-4) return 0.0;
    float fresnel = pow(graz, clamp(_MCR_DepthRimPower, 0.5, 8.0));
    if(fresnel * intensity < 0.003) return 0.0;

    int dirMode = (int)round(_MCR_DepthRimDirection);
    float dirSurfaceWeight = 1.0;
    float2 L2D = float2(0.0, 1.0);
    float hasLight2D = 0.0;
    if(dirMode != 0)
    {
        float3 lightVS = MCR_ShadowLightDirView();
        if(dirMode == 1)
        {
            dirSurfaceWeight = smoothstep(-0.35, 0.45, dot(s.nView, lightVS));
            float2 light2D = float2(lightVS.x * LIL_MATRIX_P._m00, lightVS.y * LIL_MATRIX_P._m11);
            #if UNITY_UV_STARTS_AT_TOP
                light2D.y = -light2D.y;
            #endif
            float l2Len2 = dot(light2D, light2D);
            if(l2Len2 > 0.0025)
            {
                hasLight2D = 1.0;
                L2D = light2D * rsqrt(l2Len2);
            }
        }
        else if(dirMode == 2)
        {
            dirSurfaceWeight = smoothstep(-0.2, 0.6, dot(V, -lightVS));
        }
        if(dirSurfaceWeight <= MCR_EPS || fresnel * intensity * dirSurfaceWeight < 0.003) return 0.0;
    }

    float resScale = max(di.screenSize.y * (1.0 / 1080.0), 1.0);
    float wPx = clamp(_MCR_DepthRimWidth, 0.5, 8.0) * resScale;
    float subPxFade = MCR_SubPixelFade(wPx);
    if(subPxFade <= MCR_EPS) return 0.0;

    float thresh = max(_MCR_DepthRimThreshold, 0.002) * (1.0 + s.viewDepth * 0.05);
    float planeD = dot(s.positionVS, s.nView);

    static const float2 kHex[6] = {
        float2( 1.0,  0.0),
        float2( 0.5,  0.8660254),
        float2(-0.5,  0.8660254),
        float2(-1.0,  0.0),
        float2(-0.5, -0.8660254),
        float2( 0.5, -0.8660254)
    };

    float rimSum = 0.0;
    [loop]
    for(int i = 0; i < 6; i++)
    {
        float2 dir2D = kHex[i];
        float tapW = 1.0;
        if(dirMode == 1 && hasLight2D > 0.5)
        {
            tapW = smoothstep(-0.2, 0.65, dot(dir2D, L2D));
            if(tapW <= 0.0) continue;
        }

        float2 samplePx = s.centerCS + dir2D * wPx;
        if(!MCR_InsideEye(samplePx, di)) continue;

        float sampleDepth = MCR_ReadDepth(samplePx, di);
        float3 ray = MCR_ViewRay(samplePx, di);
        float rayDotN = dot(ray, s.nView);
        float expectedDepth = rayDotN < -0.08 ? min(planeD / rayDotN, s.depth * 1.25) : (s.depth * 1.15);
        float stepBehind = sampleDepth - max(s.depth, expectedDepth);
        float edgeHit = smoothstep(thresh * 0.5, thresh * 1.5, stepBehind);
        rimSum += edgeHit * tapW;
    }

    float rimEdge = saturate(rimSum / 2.2);
    return rimEdge * fresnel * dirSurfaceWeight * subPxFade * intensity;
}

//------------------------------------------------------------------------------------------------------------------------------
// Uzumore: when a camera goes inside the mesh (a face buried in hair or a chest, a hand through the head), the surface it
// went through is pushed back in front of that camera, so the viewer sees the surface instead of the inside of the mesh.
// Same idea as UzumoreShader by sigmal00 (MIT); this implementation is Macaron's own:
//   - Per camera, in the vertex stage: a vertex that faces the camera and lies closer than the landing plane is moved
//     along the camera's forward axis. Within Reach it lands on a thin band right past the near plane; the farther the
//     camera went past it, the closer it lands, so nested layers (clothes over skin) keep their order. Layer Offset adds a
//     per-material gap on top (outer layers small, inner layers larger). Beyond Reach a vertex only moves by Reach and
//     stays behind the camera, so the far side of the body never covers the view.
//   - The band starts past lilToon's Clipping Canceller range (near x 1.01), which would otherwise squash the depths of
//     every layer together (Z-fighting).
//   - Back Side Reject uses the avatar axis written by the Macaron tools (_MCR_AvatarBasisZ = front in object space): the
//     back of the body is not pushed into the view of a player standing right behind the avatar.
//   - Local Only (mcr_local_only.hlsl): other players' clients never push anything back.
//   - Own view: _MCR_UzuIsLocal is 1 only on the wearer's client, set by an IsLocal layer of the Macaron Light Adjuster.
//     Unless "In Own View" (_MCR_UzuSelf) is on, nothing is pushed for the wearer's own camera (no neck in the bottom of
//     the view when looking down). Without the Light Adjuster the property stays 0 and every camera is handled alike.
//   - Only the color passes are changed (see MCR_UZU_COMPILED): shadow maps, the camera depth texture, the lilMCR PCSS
//     pass, orthographic cameras (World Shadow capture, UI) and mirrors keep the real mesh.
//   - Outline passes drop the triangles of pushed vertices (NaN position): a pushed outline shell would stick out toward
//     the camera. Fragments close to the camera are darkened by Brightness and Macaron's occlusion / contact shadow fades
//     out there (per-pixel view depth, see Macaron_UzumoreFS).

static float mcrUzuFade = 0.0;      // fragment stage: 0..1, how much Macaron's occlusion is faded out here

// Lightweight switch of the avatar menu (Light Adjuster, 1 = on). Off turns off every lilMCR rendering feature
// (occlusion, contact shadow, uzumore and any later feature). The light adjustments (brightness, fixed brightness,
// light color, temperature, saturation, light direction) are cheap and stay active.
bool MCR_MenuActive()
{
    return _MCR_AdjActive > 0.5;
}

// Uniform per draw and camera.
bool MCR_UzuActive()
{
    if(_MCR_UzuEnable < 0.5 || _MCR_UzuAmount <= 0.0) return false;
    if(!MCR_MenuActive()) return false;
    if(!Macaron_LocalVisible()) return false;                       // Local Only: another player's client
    if(_MCR_UzuIsLocal > 0.5 && _MCR_UzuSelf < 0.5) return false;   // the wearer's own view (Light Adjuster IsLocal layer)
    if(abs(LIL_MATRIX_P._m33) > 0.5) return false;     // orthographic
    if(LIL_IS_MIRROR) return false;
    return true;
}

// Start of the landing band: past the Clipping Canceller range of lilToon (near x 1.01).
float MCR_UzuLandNear()
{
    return _ProjectionParams.y * 1.02;
}

void Macaron_UzumoreOS(float3 normalOS, float2 uvMain, inout float4 positionOS)
{
#if MCR_UZU_COMPILED
    [branch]
    if(!MCR_UzuActive()) return;

    float3 positionWS = lilTransformOStoWS(positionOS.xyz);
    // View depth (= SV_Position.w) and the camera's forward axis in world space (per eye in VR).
    float depth = -mul(LIL_MATRIX_V, float4(positionWS, 1.0)).z;
    float3 forward = -LIL_MATRIX_V._m20_m21_m22;
    forward *= rsqrt(max(dot(forward, forward), MCR_EPS));

    float landNear = MCR_UzuLandNear();
    float bias = max(_MCR_UzuBias, 0.0);
    float need = landNear + bias - depth;       // > 0: closer than the landing band (or behind the camera)
    [branch]
    if(need <= 0.0) return;

    // Only the side that faces the camera: the surface the camera went through, not the inside of the far wall.
    float3 normalWS = lilTransformDirOStoWS(normalOS, true);
    float weight = smoothstep(0.1, 0.3, -dot(normalWS, forward));
    // Back Side Reject: normals pointing to the back of the avatar.
    float3 front = _MCR_AvatarBasisZ.xyz;
    float frontLen2 = dot(front, front);
    float normalLen2 = dot(normalOS, normalOS);
    if(frontLen2 > MCR_EPS && normalLen2 > MCR_EPS)
    {
        float back = dot(normalOS, front) * rsqrt(frontLen2 * normalLen2);
        weight *= lerp(1.0, smoothstep(-0.7, -0.2, back), saturate(_MCR_UzuBackReject));
    }
#if defined(_MCR_MASKS_ON) || defined(LIL_LITE) || defined(LIL_PASS_FORWARDADD) || defined(LIL_OUTLINE)
    // Mask (main UV, like every Macaron mask). Not read at all when its amount is 0 (uniform).
    if(_MCR_UzuMaskAmount > 0.0)
    {
        weight *= MCR_MaskFactor(LIL_SAMPLE_2D_LOD(_MCR_UzuMask, lil_sampler_linear_repeat, uvMain, 0).r, _MCR_UzuMaskAmount);
    }
#endif

    float reach = max(_MCR_UzuAmount, 0.0) * weight;
    [branch]
    if(reach <= MCR_TINY) return;

    // Within Reach: land between landNear (went deepest) and landNear + bias (barely touched).
    // Beyond Reach: move by Reach only (continuous at need == reach), the vertex stays behind the camera.
    float landed = need <= reach ? landNear + bias * (1.0 - need / reach) : depth + reach - bias;
    float move = max(landed - depth, 0.0);
    [branch]
    if(move <= 0.0) return;
    positionOS.xyz = lilTransformWStoOS(positionWS + forward * move);

    #if defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER)
        // NaN removes every triangle that uses this vertex.
        positionOS = asfloat(0x7fc00000u).xxxx;
    #endif
#endif
}

// Per-pixel, by the view depth only (smooth on screen: anything per vertex or per triangle showed the mesh as steps):
//   Darkening: full on the band right past the near plane, fading out over 2 cm behind it (Brightness).
//   Occlusion: the camera depth texture holds the real mesh, not the pushed one, so Macaron's occlusion / contact shadow
//   is faded out from the band to 5 cm behind it.
// A surface that close to the camera without being pushed is darkened the same way, like being buried in it.
#define MCR_UZU_DARK_RANGE 0.02
#define MCR_UZU_OCC_RANGE 0.05
void Macaron_UzumoreFS(inout lilFragData fd)
{
#if MCR_UZU_COMPILED && !defined(LIL_OUTLINE)
    mcrUzuFade = 0.0;
    [branch]
    if(!MCR_UzuActive()) return;
    float bandEnd = MCR_UzuLandNear() + max(_MCR_UzuBias, 0.0);
    float depth = fd.positionCS.w;
    float dark = 1.0 - smoothstep(bandEnd, bandEnd + MCR_UZU_DARK_RANGE, depth);
    mcrUzuFade = 1.0 - smoothstep(bandEnd, bandEnd + MCR_UZU_OCC_RANGE, depth);
    fd.col.rgb *= lerp(1.0, saturate(_MCR_UzuBrightness), dark);
#endif
}

//------------------------------------------------------------------------------------------------------------------------------
// Reflection range: lilToon adds reflection, MatCap, rim light and glitter between BEFORE_REFLECTION / BEFORE_MATCAP
// and BEFORE_EMISSION_1ST. The color before and after that range gives the added light, which Occlusion on
// Reflections removes inside occluded areas (a crease does not see the environment either).

static float3 mcrSpecStart = 0.0;
static float3 mcrSpecEnd = 0.0;
static int mcrSpecState = 0;     // 0 not reached, 1 inside, 2 done

void Macaron_MarkSpecStart(inout lilFragData fd)
{
#if !defined(_MCR_NO_DEPTH_FX) && !defined(LIL_LITE) && !defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_META)
    if(mcrSpecState == 0)
    {
        mcrSpecStart = fd.col.rgb;
        mcrSpecState = 1;
    }
#endif
}

void Macaron_MarkSpecEnd(inout lilFragData fd)
{
#if !defined(_MCR_NO_DEPTH_FX) && !defined(LIL_LITE) && !defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_META)
    if(mcrSpecState == 1)
    {
        mcrSpecEnd = fd.col.rgb;
        mcrSpecState = 2;
    }
#endif
}

//------------------------------------------------------------------------------------------------------------------------------
// Skin: fine surface detail, a soft highlight and a warm glow along the shadow edge, drawn by lilMCR on top of lilToon's
// result. No lilToon texture slot is used and no lilToon setting is changed.
// Two steps (see custom.hlsl):
// - Macaron_SkinBegin, at BEFORE_REFLECTION (after lilToon's lighting): reads the detail, applies the surface color
//   part, and hands the detail normal to lilToon, so lilToon's own reflection, MatCap and rim light follow the skin
//   lines and pores too (Detail on lilToon).
// - Macaron_SkinEnd, at BEFORE_EMISSION_1ST: adds the highlight, inside the reflection range, so Occlusion on
//   Reflections also removes it inside creases; gives lilToon its own normal back for everything after it.
//
// _MCR_SkinTex: RG = tangent-space normal (x, y), B = cavity (1 = skin line / pore), A = color variation around 0.5
// (below: mottling, darker; above: capillaries, redder).
// It is read twice: once at Tiling for the fine detail and once wider and turned, which hides the repetition of the
// fine read and carries the color variation.

// Wide read: scale and a fixed turn (cos, sin) relative to the fine read.
#define MCR_SKIN_WIDE_SCALE 0.31
#define MCR_SKIN_WIDE_COS 0.8
#define MCR_SKIN_WIDE_SIN 0.6
// Reflectance of skin at normal incidence.
#define MCR_SKIN_F0 0.028
// Capillaries: what is left of the base color where one runs (a red tint).
#define MCR_SKIN_VESSEL_TINT float3(1.0, 0.55, 0.55)
// Width of the glow along the shadow edge, as a range of N.L around 0.
#define MCR_SKIN_EDGE_WIDTH 0.38

#if defined(_MCR_SKIN_ON) && !defined(LIL_LITE) && !defined(LIL_GEM) && !defined(LIL_FUR) && !defined(LIL_FAKESHADOW) && !defined(LIL_OUTLINE) && !defined(LIL_PASS_FORWARDADD) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_META) && !defined(LIL_PASS_DEPTHONLY) && !defined(LIL_PASS_DEPTHNORMALS) && !defined(LIL_PASS_MOTIONVECTORS)
#define MCR_SKIN_COMPILED 1
#else
#define MCR_SKIN_COMPILED 0
#endif

// Handed from Macaron_SkinBegin to Macaron_SkinEnd.
static bool mcrSkinActive = false;
static int mcrSkinKind = 0;
static float3 mcrSkinBaseN = 0.0;      // lilToon's normal before the detail
static float3 mcrSkinDetailN = 0.0;
static float3 mcrSkinT = float3(1.0, 0.0, 0.0);
static float3 mcrSkinB = float3(0.0, 1.0, 0.0);
static float mcrSkinCavity = 0.0;
static float mcrSkinMask = 0.0;
static float mcrSkinSpecVar = 0.0;

float3 MCR_SafeNormalize(float3 v, float3 fallback)
{
    float len2 = dot(v, v);
    return len2 > MCR_EPS ? v * rsqrt(len2) : fallback;
}

int MCR_SkinKindId()
{
    return (int)floor(_MCR_SkinKind + 0.5);
}

// Per-kind shading parameters (IDs 0, 1, 2 fixed for backward compatibility):
// 0 Skin, 1 Cloth Fiber, 2 Your Own Normal Map, 3 Stocking, 4 Silk, 5 Knit, 6 Leather, 7 Brushed Metal, 8 Hair Strand.
struct MCRSkinBrdf
{
    float roughMin;
    float roughMax;
    float f0;
    float cavityRough;
    float cavityDark;
    float sheenScale;
    float sheenPow;
    float tangentShift;
    bool isMetal;
};

MCRSkinBrdf MCR_GetSkinBrdf(int kind)
{
    MCRSkinBrdf b;
    // Default: Kind 0 (Skin) — exact match to original skin shading when _MCR_SkinAniso == 0 and _MCR_SkinSpecTint == 0.
    b.roughMin = 0.42; b.roughMax = 0.80; b.f0 = MCR_SKIN_F0; b.cavityRough = 0.30; b.cavityDark = 0.10;
    b.sheenScale = 0.20; b.sheenPow = 4.0; b.tangentShift = 0.0; b.isMetal = false;
    if(kind == 1)      // Cloth Fiber: matte woven fabric, soft grazing sheen, no glossy skin highlight
    { b.roughMin = 0.56; b.roughMax = 0.94; b.f0 = 0.022; b.cavityRough = 0.25; b.cavityDark = 0.12; b.sheenScale = 0.30; b.sheenPow = 2.8; }
    else if(kind == 2) // Your Own Normal Map: versatile dielectric range
    { b.roughMin = 0.22; b.roughMax = 0.82; b.f0 = 0.040; b.cavityRough = 0.00; b.cavityDark = 0.00; b.sheenScale = 0.22; b.sheenPow = 3.5; }
    else if(kind == 3) // Stocking: fine nylon with pronounced denier grazing contour sheen
    { b.roughMin = 0.28; b.roughMax = 0.74; b.f0 = 0.036; b.cavityRough = 0.20; b.cavityDark = 0.08; b.sheenScale = 0.42; b.sheenPow = 2.4; }
    else if(kind == 4) // Silk / Satin: sharp lustrous anisotropic ribbon highlight
    { b.roughMin = 0.18; b.roughMax = 0.62; b.f0 = 0.045; b.cavityRough = 0.18; b.cavityDark = 0.06; b.sheenScale = 0.34; b.sheenPow = 3.0; }
    else if(kind == 5) // Knit / Wool: cozy matte wool with deep stitch cavity & wide velvety sheen
    { b.roughMin = 0.60; b.roughMax = 0.96; b.f0 = 0.018; b.cavityRough = 0.35; b.cavityDark = 0.16; b.sheenScale = 0.40; b.sheenPow = 2.2; }
    else if(kind == 6) // Leather: crisp semi-gloss dielectric highlight & deeper pebble creases
    { b.roughMin = 0.20; b.roughMax = 0.72; b.f0 = 0.048; b.cavityRough = 0.35; b.cavityDark = 0.14; b.sheenScale = 0.22; b.sheenPow = 4.0; }
    else if(kind == 7) // Brushed Metal: sharp conductor anisotropic streak tinted by metallic albedo
    { b.roughMin = 0.12; b.roughMax = 0.54; b.f0 = 0.220; b.cavityRough = 0.25; b.cavityDark = 0.10; b.sheenScale = 0.25; b.sheenPow = 4.0; b.isMetal = true; }
    else if(kind == 8) // Hair Strand: shifted-tangent anisotropic hair sheen band (angel ring)
    { b.roughMin = 0.18; b.roughMax = 0.58; b.f0 = 0.055; b.cavityRough = 0.20; b.cavityDark = 0.08; b.sheenScale = 0.24; b.sheenPow = 3.2; b.tangentShift = 0.16; }
    return b;
}

// One read of the detail texture in the layout the rest works with: xy = normal xy (0..1), z = cavity, w = color
// variation (0.5 = none). Kind 2 = a normal map of the user's own as Unity imports it (x in A for DXT5nm, in R
// otherwise, so R * A covers both): only the normal is taken, a normal map has no cavity or color variation.
float4 Macaron_SkinTexel(float4 t, bool isCustomNormal)
{
    if(isCustomNormal) return float4(t.r * t.a, t.g, 0.0, 0.5);
    return t;
}

void Macaron_SkinBegin(inout lilFragData fd)
{
#if MCR_SKIN_COMPILED
    // Uniform per draw (material values, pass): returning here keeps the implicit-gradient texture reads below valid.
    if(!(_MCR_SkinEnable > 0.5 && _MCR_Active > 0.5 && MCR_MenuActive() && Macaron_LocalVisible())) return;
    if(Macaron_IsWorldCapture()) return;

    float mask = 1.0;
    if(_MCR_SkinMaskAmount > 0.0)
    {
        mask = MCR_MaskFactor(LIL_SAMPLE_2D(_MCR_SkinMask, lil_sampler_linear_repeat, fd.uvMain).r, _MCR_SkinMaskAmount);
    }

    // Surface frame derivatives + geometric normal variance must run in uniform control flow before per-pixel early out.
    float3 N = fd.N;
    float3 dpx = ddx(fd.positionWS);
    float3 dpy = ddy(fd.positionWS);
    float2 dux = ddx(fd.uvMain);
    float2 duy = ddy(fd.uvMain);
    float3 dNdx = ddx(N);
    float3 dNdy = ddy(N);
    float geoVar = min(2.0 * (dot(dNdx, dNdx) + dot(dNdy, dNdy)), 0.18);

    #if defined(LIL_RENDER) && LIL_RENDER == 2
        mask *= saturate(fd.col.a);
    #endif
    // Fades with the rest of lilMCR (Fade Distance, total Amount).
    mask *= MCR_FadeOut(fd.positionCS.w) * saturate(_MCR_Amount);
    [branch]
    if(mask <= 0.0) return;

    int kind = MCR_SkinKindId();
    bool isCustomNormal = (kind == 2);
    MCRSkinBrdf brdf = MCR_GetSkinBrdf(kind);

    // Kind 2 ("Your Own Normal Map") with an empty slot falls back to Unity's 4x4 "gray" texture (R * A = 0.25,
    // which would tilt the whole surface normal sideways). Treat a <= 4 px texture as flat and skip the detail reads.
    float2 skinTexSize = lilGetWidthAndHeight(_MCR_SkinTex);
    bool emptyNormalMap = isCustomNormal && min(skinTexSize.x, skinTexSize.y) <= 4.0;
    float tiling = max(_MCR_SkinTiling, 0.25);
    float2 uvFine = fd.uvMain * tiling;

    float3 px = cross(dpy, N);
    float3 py = cross(N, dpx);
    float3 T = px * dux.x + py * duy.x;
    float3 B = px * dux.y + py * duy.y;
    // The frame above comes out as (+U, +V) or (-U, -V) depending on the platform's screen orientation, on mirrored
    // UVs and on the face side. The triangle's own winding on screen (against the shading normal) tells which, so
    // a groove of the texture is always a groove on the surface.
    float frameSign = dot(cross(dpx, dpy), N) < 0.0 ? -1.0 : 1.0;
    if(_MCR_SkinEven > 0.5 || isCustomNormal)
    {
        T *= frameSign * rsqrt(max(dot(T, T), 1e-20));
        B *= frameSign * rsqrt(max(dot(B, B), 1e-20));
    }
    else
    {
        float frameScale = frameSign * rsqrt(max(max(dot(T, T), dot(B, B)), 1e-20));
        T *= frameScale;
        B *= frameScale;
    }

    float4 wide = float4(0.5, 0.5, 0.0, 0.5);
    if(!emptyNormalMap && (_MCR_SkinWide > 0.0 || (_MCR_SkinMottle > 0.0 && !isCustomNormal)))
    {
        float2 uvWide = float2(uvFine.x * MCR_SKIN_WIDE_COS - uvFine.y * MCR_SKIN_WIDE_SIN, uvFine.x * MCR_SKIN_WIDE_SIN + uvFine.y * MCR_SKIN_WIDE_COS) * MCR_SKIN_WIDE_SCALE + 0.37;
        float2 duWide = float2(dux.x * MCR_SKIN_WIDE_COS - dux.y * MCR_SKIN_WIDE_SIN, dux.x * MCR_SKIN_WIDE_SIN + dux.y * MCR_SKIN_WIDE_COS) * (tiling * MCR_SKIN_WIDE_SCALE);
        float2 dvWide = float2(duy.x * MCR_SKIN_WIDE_COS - duy.y * MCR_SKIN_WIDE_SIN, duy.x * MCR_SKIN_WIDE_SIN + duy.y * MCR_SKIN_WIDE_COS) * (tiling * MCR_SKIN_WIDE_SCALE);
        wide = Macaron_SkinTexel(LIL_SAMPLE_2D_GRAD(_MCR_SkinTex, lil_sampler_linear_repeat, uvWide, duWide, dvWide), isCustomNormal);
    }

    // Fine read (explicit gradients, so it can sit inside a branch): x, y = slope, z = cavity.
    float3 fine = 0.0;
    float2 effScale = tiling.xx;
    [branch]
    if(!emptyNormalMap)
    {
        [branch]
        if(_MCR_SkinEven > 0.5)
        {
            // Even Density: the main UV is stretched differently from place to place (and by blend shapes), which would
            // stretch the skin lines with it. How many meters one UV unit covers along U and along V is known from the
            // derivatives, so each axis gets the tiling that draws one tile per Size meters there. Tilings are powers of
            // two (the texture stays seamless); the two nearest ones are blended on each axis, 4 reads in all.
            float det = dux.x * duy.y - dux.y * duy.x;
            float absDet = max(abs(det), 1e-12);
            float2 uvMeter = float2(length(dpx * duy.y - dpy * dux.y), length(dpy * dux.x - dpx * duy.x)) / absDet;
            float2 level = clamp(log2(max(uvMeter / max(_MCR_SkinSize, 0.001), 1e-6)), -5.0, 12.0);
            effScale = exp2(level);
            float2 lower = floor(level);
            float2 f = level - lower;
            float2 scaleLow = exp2(lower);
            // A tiling coarser than wanted draws the detail larger, so its slopes are shallower by the same factor
            // (and steeper for the finer one).
            float2 slopeLow = exp2(-f);
            for(int i = 0; i < 4; i++)
            {
                float2 pick = float2(i & 1, i >> 1);
                float2 scale = scaleLow * (1.0 + pick);
                float2 wgt2 = lerp(1.0 - f, f, pick);
                float4 t = Macaron_SkinTexel(LIL_SAMPLE_2D_GRAD(_MCR_SkinTex, lil_sampler_linear_repeat, fd.uvMain * scale, dux * scale, duy * scale), isCustomNormal);
                fine += float3((t.xy * 2.0 - 1.0) * slopeLow * (1.0 + pick), t.b) * (wgt2.x * wgt2.y);
            }
        }
        else
        {
            float4 t = Macaron_SkinTexel(LIL_SAMPLE_2D_GRAD(_MCR_SkinTex, lil_sampler_linear_repeat, uvFine, dux * tiling, duy * tiling), isCustomNormal);
            fine = float3(t.xy * 2.0 - 1.0, t.b);
        }
    }

    // Detail normal: the fine read plus a part of the wide one (turned back into the fine read's frame).
    float2 w = wide.xy * 2.0 - 1.0;
    float2 slope = fine.xy + float2(w.x * MCR_SKIN_WIDE_COS + w.y * MCR_SKIN_WIDE_SIN, w.y * MCR_SKIN_WIDE_COS - w.x * MCR_SKIN_WIDE_SIN) * _MCR_SkinWide;
    float detail = max(_MCR_SkinDetail, 0.0) * mask;
    float3 bend = (T * slope.x + B * slope.y) * detail;
    float3 Nd = MCR_SafeNormalize(N + bend, N);
    float3 fallbackT = abs(Nd.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
    float3 anisoT = MCR_SafeNormalize(T - Nd * dot(T, Nd), MCR_SafeNormalize(cross(fallbackT, Nd), float3(1.0, 0.0, 0.0)));
    float3 anisoB = cross(Nd, anisoT);
    float2 txX = dux * effScale * skinTexSize;
    float2 txY = duy * effScale * skinTexSize;
    float texelsPerPx = sqrt(max(max(dot(txX, txX), dot(txY, txY)), 0.0));
    float detailVar = saturate(dot(slope, slope) * detail * detail * 0.25) * smoothstep(0.5, 4.0, texelsPerPx);
    mcrSkinSpecVar = saturate(geoVar + detailVar);

    float cavity = fine.z * min(detail, 2.5);
    float variation = wide.a * 2.0 - 1.0;
    float mottle = saturate(-variation);
    float vessel = saturate(variation);

    float3 L = fd.L;
    float3 V = fd.V;
    float nl = dot(N, L);
    float3 light = max(fd.lightColor, 0.0);
    float3 col = fd.col.rgb;

    // 1. Surface color: mottling, skin-only capillaries, darker cavity lines, and the relief of the detail normal against the light.
    float variationAmount = saturate(_MCR_SkinMottle) * mask;
    col *= lerp(1.0.xxx, _MCR_SkinMottleColor.rgb, saturate(mottle * _MCR_SkinMottleColor.a) * variationAmount);
    if(kind == 0)
        col *= lerp(1.0.xxx, MCR_SKIN_VESSEL_TINT, vessel * variationAmount);
    col *= max(1.0 - cavity * brdf.cavityDark, 0.25);
    col *= clamp(1.0 + (dot(Nd, L) - nl) * (0.9 * lerp(0.25, 1.0, saturate(fd.shadowmix))), 0.6, 1.4);

    // Wetness darkening: absorbed internal reflections deepen midtone saturation under a liquid/lacquer clearcoat.
    float coatMaskBegin = saturate(_MCR_SkinCoat) * mask;
    float wet = saturate(_MCR_SkinCoatWetDarken) * coatMaskBegin;
    if(wet > 0.001)
    {
        float3 satC = saturate(col);
        float3 wetCol = pow(max(satC, 1e-4.xxx), 1.45) * 0.82 + max(col - 1.0, 0.0) * 0.82;
        col = lerp(col, min(col, wetCol), wet);
    }

    // 2. Light passing through the surface: a warm band along the shadow edge, and a glow on thin edges seen against
    //    the light. Both use the base color, so they stay inside the material's own palette.
    float scatter = saturate(_MCR_SkinScatter) * saturate(_MCR_SkinScatterColor.a) * mask;
    float edge = nl + 0.08;
    float band = exp(-(edge * edge) / (MCR_SKIN_EDGE_WIDTH * MCR_SKIN_EDGE_WIDTH));
    float vlBack = saturate(dot(V, -L));
    float nvInv = 1.0 - saturate(dot(N, V));
    float through = (vlBack * vlBack * vlBack) * (nvInv * nvInv);
    col += fd.albedo * _MCR_SkinScatterColor.rgb * light * (band * 0.35 + through * 0.6) * scatter;

    // 3. Sheer / Denier Fresnel: head-on view reveals base/skin albedo, grazing view blends toward tinted yarn density
    //    scaled by scene lighting ratio so fabrics/stockings obey shadows and world brightness naturally.
    float sheer = saturate(_MCR_SkinSheer) * saturate(_MCR_SkinSheerColor.a) * mask;
    if(sheer > 0.001)
    {
        float grazSheer = saturate(1.0 - saturate(dot(N, V)));
        float edgeWeight = grazSheer > 1e-4 ? pow(grazSheer, clamp(_MCR_SkinSheerPower, 0.5, 6.0)) : 0.0;
        float baseLuma = max(dot(max(fd.albedo, 0.0), float3(0.299, 0.587, 0.114)), 0.04);
        float colLuma = dot(max(col, 0.0), float3(0.299, 0.587, 0.114));
        float illum = clamp(colLuma / baseLuma, 0.05, 2.0);
        float3 colRatio = clamp(col / max(max(fd.albedo, 0.04.xxx), 0.04.xxx), 0.0, 2.0);
        float3 sheerShade = _MCR_SkinSheerColor.rgb * lerp(illum.xxx, colRatio, 0.35);
        col = lerp(col, sheerShade, saturate(edgeWeight * sheer));
    }
    fd.col.rgb = col;

    mcrSkinActive = true;
    mcrSkinKind = kind;
    mcrSkinBaseN = N;
    mcrSkinDetailN = Nd;
    mcrSkinT = anisoT;
    mcrSkinB = anisoB;
    mcrSkinCavity = cavity;
    mcrSkinMask = mask;

    // 3. Detail on lilToon: the normals lilToon uses from here on (reflection, MatCap, rim light) get the same bend,
    //    attenuated past Nyquist so sub-pixel texels do not shimmer in VR / MSAA.
    float onLil = saturate(_MCR_SkinLilNormal);
    if(onLil > 0.0)
    {
        float3 lilBend = bend * (onLil * (1.0 - smoothstep(1.5, 4.0, texelsPerPx)));
        fd.N = MCR_SafeNormalize(N + lilBend, N);
        fd.reflectionN = MCR_SafeNormalize(fd.reflectionN + lilBend, fd.reflectionN);
        fd.matcapN = MCR_SafeNormalize(fd.matcapN + lilBend, fd.matcapN);
        fd.matcap2ndN = MCR_SafeNormalize(fd.matcap2ndN + lilBend, fd.matcap2ndN);
        fd.nv = saturate(dot(fd.N, V));
        fd.nvabs = abs(dot(fd.N, V));
        fd.uvRim = float2(fd.nvabs, fd.nvabs);
    }
#endif
}

void Macaron_SkinEnd(inout lilFragData fd)
{
#if MCR_SKIN_COMPILED
    [branch]
    if(!mcrSkinActive) return;
    // lilToon's own normal back: what follows (emission, lilMCR's occlusion and contact shadow) uses the smooth surface.
    float3 N = mcrSkinBaseN;
    float3 V = fd.V;
    fd.N = N;
    fd.nv = saturate(dot(N, V));
    fd.nvabs = abs(dot(N, V));
    fd.uvRim = float2(fd.nvabs, fd.nvabs);

    // Highlight: per-kind isotropic or anisotropic GGX lobe on the detail normal, plus grazing sheen.
    MCRSkinBrdf brdf = MCR_GetSkinBrdf(mcrSkinKind);
    float3 Nd = mcrSkinDetailN;
    float cavity = mcrSkinCavity;
    float3 L = fd.L;
    float3 light = max(fd.lightColor, 0.0);
    float3 hv = L + V;
    float3 H = hv * rsqrt(max(dot(hv, hv), MCR_EPS));
    float aniso = clamp(_MCR_SkinAniso, -0.9, 0.9);
    float3 NdSpec = Nd;
    float3 anisoT = mcrSkinT;
    float3 anisoB = mcrSkinB;
    if(brdf.tangentShift > 0.0)
    {
        float3 strandAxis = aniso <= 0.0 ? mcrSkinB : mcrSkinT;
        float shift = brdf.tangentShift * (0.65 - cavity * 0.5);
        NdSpec = MCR_SafeNormalize(Nd + strandAxis * shift, Nd);
        anisoT = MCR_SafeNormalize(mcrSkinT - NdSpec * dot(mcrSkinT, NdSpec), mcrSkinT);
        anisoB = cross(NdSpec, anisoT);
    }
    float nh = saturate(dot(NdSpec, H));
    float lh = saturate(dot(L, H));
    float nlD = saturate(dot(Nd, L));
    float nvD = saturate(dot(Nd, V));
    float rough = saturate(lerp(brdf.roughMax, brdf.roughMin, saturate(_MCR_SkinSmoothness)) + cavity * brdf.cavityRough);
    float a = rough * rough;
    float lobe;
    if(abs(aniso) < 0.001)
    {
        float a2 = saturate(a * a + mcrSkinSpecVar);
        float d = nh * nh * (a2 - 1.0) + 1.0;
        lobe = a2 / (max(d * d, MCR_EPS) * max(lh * lh, 0.1) * (a * 4.0 + 2.0));
    }
    else
    {
        float aspect = sqrt(max(1.0 - 0.9 * abs(aniso), 0.1));
        float aT = aniso >= 0.0 ? a / aspect : a * aspect;
        float aB = aniso >= 0.0 ? a * aspect : a / aspect;
        aT = max(sqrt(saturate(aT * aT + mcrSkinSpecVar)), 0.04);
        aB = max(sqrt(saturate(aB * aB + mcrSkinSpecVar)), 0.04);
        float th = dot(anisoT, H);
        float bh = dot(anisoB, H);
        float invAT = 1.0 / aT;
        float invAB = 1.0 / aB;
        float dAniso = (th * invAT) * (th * invAT) + (bh * invAB) * (bh * invAB) + nh * nh;
        lobe = 1.0 / (max(aT * aB * dAniso * dAniso, MCR_EPS) * max(lh * lh, 0.1) * (a * 4.0 + 2.0));
    }
    // In lilToon's shadow the main light does not reach the surface (shadowmix: 1 lit, 0 shadow).
    float lit = lerp(0.15, 1.0, saturate(fd.shadowmix));
    float specTintAmt = saturate(_MCR_SkinSpecTint);
    float3 specColor = 1.0.xxx;
    if(specTintAmt > 0.0)
    {
        if(brdf.isMetal)
            specColor = lerp(1.0.xxx, max(saturate(fd.albedo), 0.12.xxx), specTintAmt);
        else
            specColor = lerp(1.0.xxx, saturate(MCR_AlbedoChroma(fd.albedo) * 0.5 + 0.5), specTintAmt);
    }
    float3 highlight = light * specColor * (min(lobe, 16.0) * brdf.f0 * nlD * lit * max(_MCR_SkinSpecular, 0.0));
    float nv1 = 1.0 - nvD;
    float fresnel;
    if(brdf.sheenPow == 4.0)
    {
        float nv2 = nv1 * nv1;
        fresnel = nv2 * nv2;
    }
    else
    {
        fresnel = nv1 > 1e-4 ? pow(nv1, brdf.sheenPow) : 0.0;
    }
    highlight += light * specColor * (fresnel * saturate(_MCR_SkinSheen) * brdf.sheenScale * lerp(0.4, 1.0, saturate(dot(N, L) * 0.5 + 0.5)));

    // Dual-lobe dielectric clearcoat over the smooth base normal N (energy-conserving F0 = 0.04 Fresnel + GGX lobe).
    float3 coatAdd = 0.0;
    float coat = saturate(_MCR_SkinCoat) * mcrSkinMask;
    if(coat > 0.001)
    {
        float coatSmooth = clamp(_MCR_SkinCoatSmoothness, 0.5, 0.995);
        float coatRough = saturate((1.0 - coatSmooth) * 1.45 + 0.04);
        float coatAlpha = max(coatRough * coatRough, 0.002);
        float coatAlpha2 = saturate(coatAlpha * coatAlpha + mcrSkinSpecVar * 0.35);
        float nhCoat = saturate(dot(N, H));
        float nvCoat = saturate(dot(N, V));
        float nlCoat = saturate(dot(N, L));

        float dDenom = nhCoat * nhCoat * (coatAlpha2 - 1.0) + 1.0;
        float coatD = coatAlpha2 / max(3.14159265 * dDenom * dDenom, 1e-5);
        float hvCoat = max(dot(H, V), 0.05);
        float coatV = 0.25 / (hvCoat * hvCoat);

        float omh = saturate(1.0 - hvCoat);
        float omh2 = omh * omh;
        float fCoatH = 0.04 + 0.96 * (omh2 * omh2 * omh);

        float omv = saturate(1.0 - nvCoat);
        float omv2 = omv * omv;
        float fCoatV = 0.04 + 0.96 * (omv2 * omv2 * omv);

        float3 coatSpec = light * (min(coatD * coatV * fCoatH, 24.0) * nlCoat * lit * coat);
        float3 envFill = max(light * 0.25, max(fd.col.rgb, 0.0) * 0.35);
        float3 coatEnv = envFill * (fCoatV * coat * lerp(0.15, 0.85, coatSmooth));

        float atten = 1.0 - fCoatV * coat;
        highlight *= atten;
        fd.col.rgb *= lerp(1.0, atten, 0.35);
        coatAdd = coatSpec + coatEnv;
    }

    fd.col.rgb += highlight * saturate(1.0 - cavity * 0.5) * mcrSkinMask + coatAdd;
#endif
}

//------------------------------------------------------------------------------------------------------------------------------
// Entry point (called from BEFORE_FOG, see custom.hlsl)

void Macaron_Apply(inout lilFragData fd)
{
#if defined(_MCR_NO_DEPTH_FX) || defined(LIL_OUTLINE) || defined(LIL_FUR) || defined(LIL_PASS_SHADOWCASTER) || defined(LIL_PASS_META) || defined(LIL_PASS_DEPTHONLY) || defined(LIL_PASS_DEPTHNORMALS) || defined(LIL_PASS_MOTIONVECTORS) || defined(LIL_PASS_FORWARDADD)
    // _MCR_NO_DEPTH_FX: Occlusion, Contact Shadow and Depth Rim are all off; compile out depth sampling and VGPR footprint.
    // Outline: lilToon does not compute the normal data in the outline pass, and the outline shell is
    // not in the depth texture. Skipped.
    // Fur (whole Fur SubShader: body pass and shells): occlusion and contact shadow are not compiled at all, to keep
    // fur materials cheap. The Light Adjuster still applies.
    // Pixel light pass (BRP ForwardAdd): BEFORE_FOG runs again for every pixel light, which would compute the whole
    // occlusion / contact shadow once more per light, only to darken the light that light adds. Skipped: the base pass
    // carries the effect.
#else
    #if defined(_MCR_OCC_SSAO) || defined(_MCR_OCC_RAY) || defined(_MCR_OCC_GTAO) || defined(_MCR_OCC_SOFT)
        #define MCR_OCC_SPECIALIZED 1
    #else
        #define MCR_OCC_SPECIALIZED 0
    #endif
    #if !MCR_OCC_SPECIALIZED || defined(_MCR_OCC_SSAO)
        #define MCR_HAS_SSAO 1
    #else
        #define MCR_HAS_SSAO 0
    #endif
    #if !MCR_OCC_SPECIALIZED || defined(_MCR_OCC_RAY)
        #define MCR_HAS_RAY 1
    #else
        #define MCR_HAS_RAY 0
    #endif
    #if !MCR_OCC_SPECIALIZED || defined(_MCR_OCC_GTAO)
        #define MCR_HAS_GTAO 1
    #else
        #define MCR_HAS_GTAO 0
    #endif
    #if !MCR_OCC_SPECIALIZED || defined(_MCR_OCC_SOFT)
        #define MCR_HAS_SOFT 1
    #else
        #define MCR_HAS_SOFT 0
    #endif
    // Ray March 2x2 quad share: removed from the product (the merged results looked blotchy). Every pixel marches its
    // whole ray set; Light / Standard keep their own budgets. The share code below stays compiled out.
    #define MCR_USE_QUAD_SHARE 0

    // Capture writes packed data, so AO/contact shading is unnecessary.
    if(Macaron_IsWorldCapture()) return;
    // Orthographic cameras (UI / photo tools): the screen-space depth math assumes a perspective projection.
    if(abs(LIL_MATRIX_P._m33) > 0.5) return;
    // Early outs on material values and on the pass are uniform per draw call: they do not break the
    // implicit-gradient texture sampling below. Per-pixel early outs come only after the sampling.
    // Material switches and the avatar menu's lightweight switch (Light Adjuster, 1 = on). Off skips the whole effect.
    // The switches are also folded into useOcc / useShadow, which guard the depth reads and the sampling loops with
    // real branches, so nothing heavy runs even if the early return were flattened.
    // Local Only (mcr_local_only.hlsl): nothing on another player's client.
    float amount = MCR_MenuActive() && _MCR_Active > 0.5 && Macaron_LocalVisible() ? saturate(_MCR_Amount) : 0.0;
    bool useOcc = amount > 0.0 && _MCR_OccEnable > 0.5 && _MCR_OccAmount > 0.0;
#if MCR_HAS_RAY
    bool occUniform = useOcc;
#endif
    bool useShadow = amount > 0.0 && _MCR_ShadowEnable > 0.5 && _MCR_ShadowIntensity > 0.0;
    bool useRim = amount > 0.0 && _MCR_DepthRimEnable > 0.5 && _MCR_DepthRimIntensity > 0.0;
    [branch]
    if(!(useOcc || useShadow || useRim)) return;
#if !MCR_OCC_SPECIALIZED
    int method = (int)round(_MCR_OccMethod);   // 0 SSAO, 1 Ray March, 2 GTAO, 3 Soft SSAO
#endif

    // Masks are sampled before any per-pixel early return (implicit gradients), and only for the features in use
    // (a mask with amount 0 is not read at all; the condition is per material, so it is uniform).
    float globalMask = 1.0;
    float occMask = 1.0;
    float shadowMask = 1.0;
    float rimMask = 1.0;
#if defined(_MCR_MASKS_ON) || defined(LIL_LITE)
    if(_MCR_GlobalMaskAmount > 0.0)
    {
        float2 globalUV = fd.uvMain * _MCR_GlobalMask_ST.xy + _MCR_GlobalMask_ST.zw;
        globalMask = MCR_MaskFactor(LIL_SAMPLE_2D(_MCR_GlobalMask, lil_sampler_linear_repeat, globalUV).r, _MCR_GlobalMaskAmount);
    }
    if((useOcc && _MCR_OccMaskAmount > 0.0) || (useRim && _MCR_DepthRimMaskAmount > 0.0))
    {
        float m = LIL_SAMPLE_2D(_MCR_OccMask, lil_sampler_linear_repeat, fd.uvMain).r;
        if(useOcc && _MCR_OccMaskAmount > 0.0)
            occMask = MCR_MaskFactor(_MCR_OccMaskFlip > 0.5 ? 1.0 - m : m, _MCR_OccMaskAmount);
        if(useRim && _MCR_DepthRimMaskAmount > 0.0)
            rimMask = MCR_MaskFactor(m, _MCR_DepthRimMaskAmount);
    }
    if(useShadow && _MCR_ShadowMaskAmount > 0.0)
    {
        shadowMask = MCR_MaskFactor(LIL_SAMPLE_2D(_MCR_ShadowMask, lil_sampler_linear_repeat, fd.uvMain).r, _MCR_ShadowMaskAmount);
    }
#else
    if(useOcc && _MCR_OccMaskAmount > 0.0 && _MCR_OccMaskFlip > 0.5)
    {
        occMask = MCR_MaskFactor(0.0, _MCR_OccMaskAmount);
    }
#endif

    // Triangle plane for the SSAO facet floor: screen derivatives, taken here while the control flow is still uniform.
    float3 facetWS = cross(ddy(fd.positionWS), ddx(fd.positionWS));

    // Everything past the far end of Fade Distance or fully masked out is skipped (MCR_FadeOut is exactly 0
    // there). The view depth of a visible fragment is SV_Position.w.
    // Uzumore (Macaron_UzumoreFS): faded out close to the camera, the depth texture there is not the pushed surface.
    float visibility = MCR_FadeOut(fd.positionCS.w) * MCR_NearFade(fd.positionCS.w) * globalMask * amount * (1.0 - mcrUzuFade);
    bool alive = visibility > 0.0;
#if defined(LIL_RENDER) && LIL_RENDER == 2
    // Masks have already been sampled, preserving their derivatives.
    alive = alive && fd.col.a > 0.0;
#endif
    // All implicit-gradient mask reads are complete before these per-pixel branches.
    useOcc = useOcc && occMask > 0.0 && alive;
    useShadow = useShadow && shadowMask > 0.0 && alive;
    useRim = useRim && rimMask > 0.0 && alive;
#if !MCR_USE_QUAD_SHARE
    [branch]
    if(!(useOcc || useShadow || useRim)) return;
#endif
    // Quad share build: no per-pixel return until the quad exchange below. Pixels with nothing to do skip the heavy
    // work through the branches and only take part in the exchange.

    MCRDepthInfo di = MCR_GetDepthInfo();

    float occ = 0.0;
    float occDistance = 0.0;     // 0 = near tint, 1 = far tint
    // Least occluded direction and open fraction (GTAO, or Ray March without the 2x2 share; hasBent false = not available).
    float3 occBent = float3(0.0, 0.0, 1.0);
    float occOpen = 1.0;
    bool hasBent = false;
    // Contact shadow answered by the GTAO light slice (Shadow from GTAO).
    float gtaoShadow = 0.0;
    bool gtaoShadowValid = false;
    float castShadow = 0.0;
    float backShade = 0.0;
    float visibleFactor = 1.0;

#if MCR_HAS_RAY
#if MCR_OCC_SPECIALIZED
    bool rayMethod = true;
#else
    bool rayMethod = method == 1;
#endif
    float2 quadSign;
    MCRRaySet raySet;
    raySet.quadIndex = MCR_QuadIndex(fd.positionCS.xy, quadSign);
    // Uniform per draw: the quad share build, Ray March and the material's Quality setting (not the per-pixel
    // distance LOD, so the 4 pixels of a quad always agree). Best / Fine / Standard (no 2x2): off, Standard: 1/2, Light: 1/4.
    int quadQuality = MCR_OccQualitySetting();
    // Only draw-uniform values may guard derivatives. Never use masked useOcc here.
    raySet.quadSet = MCR_USE_QUAD_SHARE && occUniform && rayMethod && quadQuality <= 1;
    raySet.quadDiv = quadQuality == 0 ? 4 : 2;
    raySet.share = false;
    raySet.quadRotation = MCR_IGN(floor(fd.positionCS.xy * 0.5)) * saturate(_MCR_OccNoise);
    raySet.rays = 0;
    raySet.steps = 0;
    float reach = 0.0;
    float rayWeight = 0.0;       // mask x sub-pixel fade; > 0 = this pixel marches
    float rayVRComp = 1.0;       // VR step compensation of this pixel's Ray March budget (1 on desktop)
    bool partner = false;        // quad set: this pixel is really visible (may share with its neighbors)
#endif

    //--------------------------------------------------------------------------------------------------------------------------
    // 1. Per-pixel setup (cheap): surface, Alpha Aware, Ray March reach / weight / budget.
    // No depth texture -> effect off (no fake darkening that could turn the avatar black).
    bool active = di.present && (useOcc || useShadow || useRim);
    MCRSurface s = (MCRSurface)0;
    bool covered = true;
    float centerScene = 1e6;
    [branch]
    if(active)
    {
        s = MCR_GetSurface(fd, di, centerScene);
        MCR_SetFacetNormal(s, facetWS);

        // Alpha Aware (transparent only): a transparent surface is not written to the depth texture, which instead
        // holds whatever opaque geometry is there. Where that geometry is closer to the camera than this surface,
        // the effect is faded out over a few millimeters instead of switching off at one depth.
        #if defined(LIL_RENDER) && LIL_RENDER == 2
            if(_MCR_AlphaAware > 0.5)
            {
                float3 aaRay = MCR_ViewRay(s.centerCS, di);
                float aaFacing = abs(dot(s.nView, aaRay)) * rsqrt(max(dot(aaRay, aaRay), MCR_EPS));
                float aaSlope = s.depth * length(s.nView.xy) / (max(di.focalPx, MCR_EPS) * max(aaFacing, 0.05));
                float tolerance = 0.001 + s.depth * 0.001 + min(aaSlope * 0.5, 0.008);
                visibleFactor = 1.0 - smoothstep(tolerance, tolerance * 3.0, s.depth - MCR_ReadOpaqueDepth(s.centerCS, s.depth, tolerance, di, centerScene));
            }
        #endif
        covered = visibleFactor <= 0.0;
        // Hidden fragment (opaque / cutout): something closer is already in the depth texture at this pixel, so this
        // fragment will be drawn over (or was only shaded because it came before its occluder in the draw order).
        // Reuse the surface depth read and skip occlusion / contact shadow if hidden.
        // Tolerance: the depth texture can hold this very surface a few millimeters closer than this pass draws it
        // (see the self calibration of the contact shadow, which accepts up to 1 cm). Anything within 1 cm + 1% of the
        // depth counts as this surface, so a visible surface is never skipped; layers closer together than that
        // are simply not skipped.
        // A material that is not in the depth texture reads what is behind it and is never skipped.
        #if !(defined(LIL_RENDER) && LIL_RENDER == 2)
            float selfTol = 0.01 + 0.01 * s.depth;
            float opaqueScene = MCR_ReadOpaqueDepth(s.centerCS, s.depth, selfTol, di, centerScene);
            bool selfVisible = s.depth - opaqueScene < selfTol;
            covered = covered || !selfVisible;
        #endif

#if MCR_HAS_RAY
        [branch]
        if(useOcc && !covered && rayMethod)
        {
            float reachFull = MCR_OccReachMeters();
            reach = MCR_OccCapReach(reachFull, s.viewDepth, di);
            rayWeight = MCR_SubPixelFade(reach * di.focalPx / s.viewDepth) * occMask;
            int qualityDrop = 0;
            // Without the quad share, a reach shrunk by the near cap also drops one quality level: the effect is
            // large and soft on screen there, so fewer rays are hard to see.
            if(!raySet.quadSet && reach < reachFull * 0.9) qualityDrop = max(qualityDrop, 1);
            MCR_OccBudget(s.viewDepth, reach * di.focalPx / max(s.viewDepth, 0.05), qualityDrop, raySet.rays, raySet.steps);
            #if MCR_VR_LEVELS
                rayVRComp = MCR_OccVRComp(s.viewDepth, reach * di.focalPx / max(s.viewDepth, 0.05), qualityDrop, raySet.steps);
            #endif
            partner = raySet.quadSet && rayWeight > 0.0;
            #if !(defined(LIL_RENDER) && LIL_RENDER == 2)
                // Opaque / cutout write their own depth: a pixel whose depth texture disagrees is not what the
                // neighbors see (helper lane outside the triangle, another surface in front).
                [branch]
                if(partner)
                {
                    partner = abs(opaqueScene - s.depth) < MCR_QUAD_VISIBLE_BASE + MCR_QUAD_VISIBLE_REL * s.depth;
                }
            #endif
        }
#endif
    }

#if MCR_USE_QUAD_SHARE
    //--------------------------------------------------------------------------------------------------------------------------
    // 2. Partner exchange (uniform control flow): share only when all 3 neighbors are partners.
    // raySet.quadSet depends only on material constants (uniform per draw); skip both exchanges when no quad set is used.
    float3 quadW = float3(0.5, 0.5, 0.25);
    [branch] if(raySet.quadSet)
    {
        float4 meGeo = float4(s.nView, partner ? s.depth : -1.0);
        float meSize = (float)MCR_RaySetSize(raySet);
        float4 gx, gy, gd;
        MCR_QuadExchange(meGeo, quadSign, gx, gy, gd);
        float4 sx, sy, sd;
        MCR_QuadExchange(float4(meSize, 0.0, 0.0, 0.0), quadSign, sx, sy, sd);
        float dotX = dot(gx.xyz, meGeo.xyz);
        float dotY = dot(gy.xyz, meGeo.xyz);
        float dotD = dot(gd.xyz, meGeo.xyz);
        raySet.share = partner
            && MCR_QuadPartner(gx, sx.x, meGeo, meSize)
            && MCR_QuadPartner(gy, sy.x, meGeo, meSize)
            && MCR_QuadPartner(gd, sd.x, meGeo, meSize);
        quadW *= smoothstep(MCR_QUAD_NORMAL_COS, 0.94, float3(dotX, dotY, dotD));
    }
#endif

    //--------------------------------------------------------------------------------------------------------------------------
    // 3. Heavy work, per pixel.
#if MCR_HAS_RAY
    float3 raySums = float3(0.0, 0.0, 0.0);      // everything this pixel marched
    float3 ownSums = float3(0.0, 0.0, 0.0);      // only its own directions of the quad set
    float3 rayBent = float3(0.0, 0.0, 0.0);
    [branch]
    if(rayWeight > 0.0)
    {
        raySums = MCR_RayMarchSums(s, di, reach, raySet, ownSums, rayBent);
    }
#endif

#if MCR_HAS_SSAO
    [branch]
    if(active && useOcc && !covered
    #if !MCR_OCC_SPECIALIZED
        && method == 0
    #endif
    )
    {
        occ = MCR_CalcSSAO(s, di) * occMask;
    }
#endif

#if MCR_HAS_SOFT
    [branch]
    if(active && useOcc && !covered
    #if !MCR_OCC_SPECIALIZED
        && method == 3
    #endif
    )
    {
#if defined(LIL_BRP)
        [branch]
        if(LIL_MATRIX_P._m20 == 0.0 && LIL_MATRIX_P._m21 == 0.0)
            occ = MCR_CalcSoftAO(s, di, centerScene, true) * occMask;
        else
#endif
            occ = MCR_CalcSoftAO(s, di, centerScene, false) * occMask;
    }
#endif

#if MCR_HAS_GTAO
    [branch]
    if(active && useOcc && !covered
    #if !MCR_OCC_SPECIALIZED
        && method == 2
    #endif
    )
    {
        float gtaoReachFull = MCR_GTAOReachMeters();
        float gtaoReach = MCR_OccCapReach(gtaoReachFull, s.viewDepth, di);
        // Match the band ratio used by MCR_CalcGTAO, including the near cap.
        // Do not cull a visible outer band when the narrow one is subpixel.
        float reachPx = gtaoReach * di.focalPx / s.viewDepth;
        float wideRatio = _MCR_GTAOWideReach / max(_MCR_GTAOReach, MCR_TINY);
        float pixelFade = MCR_SubPixelFade(reachPx);
        if(_MCR_GTAOWideAmount > 0.0 && wideRatio > 1.05)
            pixelFade = max(pixelFade, saturate(_MCR_GTAOWideAmount) * MCR_SubPixelFade(reachPx * wideRatio));
        float gtaoWeight = pixelFade * occMask;
        [branch]
        if(gtaoWeight > 0.0)
        {
            int gtaoQualityDrop = gtaoReach < gtaoReachFull * 0.9 ? 1 : 0;
            float gtaoShadowLen = useShadow && _MCR_ShadowFromGTAO > 0.5 ? max(_MCR_ShadowLength, 0.001) : 0.0;
            float2 g = MCR_CalcGTAO(s, di, gtaoReach, gtaoWeight, gtaoQualityDrop, occBent, occOpen,
                gtaoShadowLen, MCR_ShadowLightDirView(), gtaoShadow, gtaoShadowValid);
            hasBent = true;
            occ = g.x;
            occDistance = g.y;
        }
    }
#endif

    [branch]
    if(active && useShadow && !covered)
    {
        [branch]
        if(gtaoShadowValid)
        {
            // Same back shade and normal weight as MCR_CalcContactShadow; the march itself is replaced.
            float3 lightVS = MCR_ShadowLightDirView();
            float ndl = dot(s.nLight, lightVS);
            backShade = 1.0 - smoothstep(-0.12, 0.28, ndl);
            float normalWeight = lerp(1.0, smoothstep(-0.05, 0.25, ndl), saturate(_MCR_ShadowNormalReject));
            castShadow = saturate(gtaoShadow * normalWeight);
        }
        else
        {
            castShadow = MCR_CalcContactShadow(s, di, centerScene, backShade);
        }
    }

    float depthRim = 0.0;
    [branch]
    if(active && useRim && !covered)
    {
        depthRim = MCR_CalcDepthRim(s, di, rimMask);
    }

#if MCR_USE_QUAD_SHARE
    //--------------------------------------------------------------------------------------------------------------------------
    // 4. Sum exchange (uniform control flow). A sharing pixel adds the own directions of its 3 partners with tent
    //    weights (itself 1, side neighbors 1/2, diagonal 1/4) softened by normal similarity.
    [branch] if(raySet.quadSet)
    {
        float4 ox, oy, od;
        MCR_QuadExchange(float4(ownSums, 0.0), quadSign, ox, oy, od);
        if(raySet.share) raySums = ownSums + ox.xyz * quadW.x + oy.xyz * quadW.y + od.xyz * quadW.z;
    }
    [branch]
    if(!(useOcc || useShadow || useRim)) return;
#endif
#if MCR_HAS_RAY
    if(rayWeight > 0.0)
    {
        float2 r = MCR_RayFinalize(raySums, rayWeight * rayVRComp);
        occ = r.x;
        occDistance = r.y;
        // Least occluded direction for the directional reflection / light-side tint. Only when this pixel marched every
        // direction itself (no 2x2 share): the shared sums would mix in the partners' directions.
        float rayBentLen2 = dot(rayBent, rayBent);
        if(!raySet.quadSet && rayBentLen2 > 1e-8)
        {
            occBent = rayBent * rsqrt(rayBentLen2);
            occOpen = 1.0 - saturate(raySums.x / max(raySums.z, MCR_EPS));
            hasBent = true;
        }
    }
#endif

    float shadow = saturate(max(castShadow, backShade * saturate(_MCR_ShadowBackShade)) * _MCR_ShadowIntensity) * shadowMask;
    if(!useShadow) shadow = 0.0;

    // visibility already holds Fade Distance x Global Mask x Amount; add the Alpha Aware cover term and, on
    // transparent materials, the surface alpha (a half transparent surface receives half the darkening).
    float weight = visibility * visibleFactor;
    #if defined(LIL_RENDER) && LIL_RENDER == 2
        weight *= saturate(fd.col.a);
    #endif

    // Near / far tint and its alpha interpolated together as one float4.
    float4 tint = lerp(_MCR_OccTintNear, _MCR_OccTintFar, occDistance);
    // Albedo Tint follows how dark the tint is: full at the default gray (0.37) and darker, none at white, so a
    // white tint really means "no darkening" instead of the saturated base hue. Never brighter than the base.
    float tintDark = saturate((1.0 - dot(tint.rgb, float3(0.2126, 0.7152, 0.0722))) / MCR_TINT_REF_DARK);
    float chromaWeight = saturate(_MCR_OccAlbedoTint) * tintDark;
    float3 shadowTint = _MCR_ShadowColor.rgb;
    float shadowAlbedoTint = saturate(_MCR_ShadowAlbedoTint);
    bool needAlbedoChroma = chromaWeight > 0.0 || shadowAlbedoTint > 0.0 || (useRim && depthRim > 0.0 && _MCR_DepthRimAlbedoTint > 0.0);
    float3 albedoChroma = needAlbedoChroma ? MCR_AlbedoChroma(fd.albedo) : 1.0.xxx;
    tint.rgb = min(chromaWeight > 0.0 ? tint.rgb * lerp(1.0.xxx, albedoChroma, chromaWeight) : tint.rgb, 1.0);
    if(shadowAlbedoTint > 0.0)
    {
        float shadowDark = saturate((1.0 - dot(shadowTint, float3(0.2126, 0.7152, 0.0722))) / MCR_TINT_REF_DARK);
        shadowTint = min(shadowTint * lerp(1.0.xxx, albedoChroma, shadowAlbedoTint * shadowDark), 1.0);
    }
    // Light-side Occlusion Tint (GTAO / Ray March): occlusion whose occluders sit toward the contact shadow's light direction reads
    // as a shadow, so its color moves toward the Shadow Color; occlusion from the other directions keeps the AO tint.
    // The blocked direction is the normal minus the least occluded direction (no extra depth reads).
    float lightTintAmt = saturate(_MCR_OccLightTint);
    [branch]
    if(hasBent && lightTintAmt > 0.0 && occ > 0.001)
    {
        float3 blocked = s.nView - occBent;
        float blockedLen = length(blocked);
        if(blockedLen > 1e-3)
        {
            float toward = saturate(dot(blocked / blockedLen, MCR_ShadowLightDirView()));
            tint.rgb = lerp(tint.rgb, shadowTint, lightTintAmt * toward * saturate(blockedLen * 4.0));
        }
    }
    occ *= weight;
    shadow *= weight;
    if(occ > 0.001 || shadow > 0.001)
    {
        float2 dp = floor(s.centerCS);
        float dither = (MCR_IGN(dp) + frac(dot(dp, float2(0.75487767, 0.56984029))) - 1.0) * (0.5 / 255.0);
        if(occ > 0.001) occ = max(occ + dither, 0.0);
        if(shadow > 0.001) shadow = saturate(shadow + dither);
    }

    float3 baseCol = fd.col.rgb;
    float3 colBeforeShadow = MCR_Composite(baseCol, tint.rgb, occ * saturate(tint.a), _MCR_OccBlend);
    float shadowAlpha = saturate(_MCR_ShadowColor.a);
    float3 col = MCR_Composite(colBeforeShadow, shadowTint, shadow * shadowAlpha, 0.0);
    float edgeStrength = max(_MCR_ShadowEdgeWarmth, 0.0);
    [branch]
    if(useShadow && edgeStrength > 0.0 && shadow > 0.001)
    {
        // Saturated albedo band along the cast shadow penumbra edge (strongest at castShadow = 0.5, zero in full light or full cast shadow).
        float backCover = saturate(backShade * saturate(_MCR_ShadowBackShade));
        float edgeBand = 4.0 * castShadow * (1.0 - castShadow) * (1.0 - backCover);
        float bandAmt = saturate(edgeBand * saturate(_MCR_ShadowIntensity * 2.0) * shadowMask * weight * shadowAlpha * edgeStrength);
        if(bandAmt > 0.0)
        {
            // Pure receiver albedo with strength-scaled saturation, normalized so brightest channel = 1 (never brightens any
            // channel, never darker than the full shadow floor, and matches the surface color wherever the shadow lands).
            float3 edgeAlb = saturate(fd.albedo);
            float edgeLum = dot(edgeAlb, float3(0.2126, 0.7152, 0.0722));
            float satBoost = 1.0 + 3.0 * edgeStrength;
            float3 edgeHue = max(lerp(edgeLum.xxx, edgeAlb, satBoost), 0.0);
            float edgeMax = max(max(edgeHue.r, edgeHue.g), edgeHue.b);
            edgeHue = edgeMax > 1e-4 ? edgeHue / edgeMax : 1.0.xxx;
            float fullWeight = saturate(saturate(_MCR_ShadowIntensity) * shadowMask * weight * shadowAlpha);
            float floorWeight = saturate(fullWeight * max(1.0, edgeStrength));
            float3 fullFloor = min(col, MCR_Composite(colBeforeShadow, shadowTint, floorWeight, 0.0));
            col = max(col * lerp(1.0.xxx, edgeHue, bandAmt), fullFloor);
        }
    }

    // Occlusion on Reflections: the darkening above already scales the reflected light like everything else;
    // this removes more of it in occluded areas, up to all of it at half occlusion.
    float reflectionAmount = saturate(_MCR_OccReflection) * saturate(occ * 2.0);
    [branch]
    if(hasBent && _MCR_OccSpecDirectional > 0.5)
    {
        // Directional Reflection Occlusion (GTAO / Ray March): a reflection is removed where its direction leaves the visible cone
        // around the least occluded direction (cone overlap, as in Jimenez et al. 2016), so an open reflection keeps
        // its light right next to an occluder and one facing into a crease loses it. Cone half angle from the open
        // fraction (cosine-weighted: open = 1 - cos^2); the reflection lobe is a fixed ~20 degrees.
        float3 viewV = -s.positionVS * rsqrt(max(dot(s.positionVS, s.positionVS), MCR_EPS));
        float3 reflR = reflect(-viewV, s.nView);
        float coneA = acos(sqrt(saturate(1.0 - occOpen)));
        float lobeB = MCR_SPEC_OCC_LOBE;
        float specD = acos(clamp(dot(reflR, occBent), -1.0, 1.0));
        float specVisible = saturate((coneA + lobeB - specD) / (2.0 * lobeB));
        reflectionAmount = saturate(_MCR_OccReflection) * (1.0 - specVisible) * saturate(_MCR_OccAmount) * saturate(weight);
    }
    if(mcrSpecState == 1) mcrSpecEnd = baseCol;
    if(mcrSpecState != 0 && reflectionAmount > 0.0)
    {
        float3 spec = max(mcrSpecEnd - mcrSpecStart, 0.0);
        float3 darken = col / max(baseCol, 0.0001.xxx);
        col = max(col - spec * darken * reflectionAmount, 0.0);
    }
    // Floor Brightness: never darker than this fraction of the original color (after every darkening step).
    col = max(col, baseCol * saturate(_MCR_FloorBrightness));

    // Depth-Rim Light: applied after darkening & floor clamp so silhouette separation stays crisp.
    if(useRim && depthRim > 0.0)
    {
        float3 rimCol = lerp(_MCR_DepthRimColor.rgb, albedoChroma * _MCR_DepthRimColor.rgb, saturate(_MCR_DepthRimAlbedoTint));
        col += rimCol * (saturate(_MCR_DepthRimColor.a) * depthRim * weight);
    }
    fd.col.rgb = col;
#endif
}

//------------------------------------------------------------------------------------------------------------------------------
// Light Adjuster

// Light tint for a color temperature control: -1 = cool (about 10000K), 0 = neutral, +1 = warm (about 3000K).
// Normalized to luminance 1 so the control changes the hue of the light, not its brightness.
float3 MCR_TemperatureTint(float t)
{
    t = clamp(t, -1.0, 1.0);
    float3 warm = float3(1.0, 0.71, 0.42);
    float3 cool = float3(0.79, 0.86, 1.0);
    float3 tint = lerp(1.0.xxx, warm, saturate(t)) * lerp(1.0.xxx, cool, saturate(-t));
    return tint / max(dot(tint, float3(0.2126, 0.7152, 0.0722)), MCR_EPS);
}

// Light color influence, fixed brightness, brightness and color temperature: every light color lilToon uses for
// this fragment. Light color influence below 1 removes the hue of the world's lights (luminance is kept).
// Fixed brightness blends the world's lighting toward plain white light (1.0), so the avatar keeps the same
// brightness in dark and bright worlds; point / spot lights fade out with it. Brightness and color temperature
// are applied on top.
void Macaron_AdjustLightColor(inout lilFragData fd)
{
    // Local Only: another player's client keeps lilToon's own light colors.
    if(!Macaron_LocalVisible()) return;
    float colorAmount = saturate(_MCR_AdjLightColorInfluence);
    if(colorAmount < 1.0)
    {
        const float3 lumW = float3(0.2126, 0.7152, 0.0722);
        fd.lightColor = lerp(dot(fd.lightColor, lumW).xxx, fd.lightColor, colorAmount);
    #if !defined(LIL_PASS_FORWARDADD)
        fd.indLightColor = lerp(dot(fd.indLightColor, lumW).xxx, fd.indLightColor, colorAmount);
        fd.addLightColor = lerp(dot(fd.addLightColor, lumW).xxx, fd.addLightColor, colorAmount);
    #endif
    }

    float fixedAmount = saturate(_MCR_AdjFixedBrightness);
    if(fixedAmount > 0.0)
    {
    #if defined(LIL_PASS_FORWARDADD)
        fd.lightColor *= 1.0 - fixedAmount;
    #else
        fd.lightColor = lerp(fd.lightColor, 1.0.xxx, fixedAmount);
        fd.indLightColor = lerp(fd.indLightColor, 1.0.xxx, fixedAmount);
        fd.addLightColor *= 1.0 - fixedAmount;
    #endif
    }

    [branch]
    if(abs(_MCR_AdjTemperature) > 1e-4 || abs(_MCR_AdjBrightness - 1.0) > 1e-4)
    {
        float3 k = MCR_TemperatureTint(_MCR_AdjTemperature) * max(_MCR_AdjBrightness, 0.0);
        fd.lightColor *= k;
        fd.indLightColor *= k;
        fd.addLightColor *= k;
    }
}

void Macaron_Adjust(inout lilFragData fd)
{
#if !defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_META)
    // Local Only: another player's client keeps lilToon's own color, lighting and light direction.
    if(!Macaron_LocalVisible()) return;
    // Saturation of the base color (before lighting, emission is not affected). fd.albedo == fd.col.rgb here.
    [branch]
    if(abs(_MCR_AdjSaturation - 1.0) > 1e-4)
    {
        float sat = max(_MCR_AdjSaturation, 0.0);
        float lumA = dot(fd.albedo, float3(0.2126, 0.7152, 0.0722));
        float lumC = dot(fd.col.rgb, float3(0.2126, 0.7152, 0.0722));
        float3 satA = max(lerp(lumA.xxx, fd.albedo, sat), 0.0);
        float3 satC = max(lerp(lumC.xxx, fd.col.rgb, sat), 0.0);
        if(sat > 1.0)
        {
            satA = min(satA, max(fd.albedo, 1.0.xxx));
            satC = min(satC, max(fd.col.rgb, 1.0.xxx));
        }
        fd.albedo = satA;
        fd.col.rgb = satC;
    }

    Macaron_AdjustLightColor(fd);

    #if !defined(LIL_PASS_FORWARDADD)
        // Fixed light direction for lilToon's shading (main light only; point / spot lights keep their own direction).
        // Avatar space as in MCR_LightDirView: x = right seen from the front, y = up, z = toward the front.
        float strength = saturate(_MCR_AdjLightStrength);
        if(strength > 0.0001)
        {
            float yaw = radians(_MCR_AdjLightYaw);
            float pitch = radians(clamp(_MCR_AdjLightPitch, -89.0, 89.0));
            float3 d = float3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch));
            float3 dirOS = _MCR_AvatarBasisX.xyz * d.x + _MCR_AvatarBasisY.xyz * d.y + _MCR_AvatarBasisZ.xyz * d.z;
            if(dot(dirOS, dirOS) < MCR_EPS) dirOS = d;
            float3 dirWS = mul((float3x3)LIL_MATRIX_M, dirOS);
            dirWS = dirWS / max(length(dirWS), MCR_EPS);
            float3 L = lerp(fd.L, dirWS, strength);
            fd.L = dot(L, L) > MCR_EPS ? normalize(L) : dirWS;
            fd.ln = dot(fd.L, fd.N);
            // Terms lilToon derived from the light direction before this point (backlight uses hl).
            #if defined(LIL_V2F_POSITION_WS)
                fd.vl = dot(fd.V, fd.L);
                fd.hl = dot(fd.headV, fd.L);
            #endif
            // lilToon only lets the realtime shadow map through where fd.L is close to the real light (fd.origL).
            // With a fixed direction that closeness changes with the menu, so low-resolution shadow map texels
            // would appear and vanish in patches. The shadow map is faded out with the fixed direction instead.
            fd.attenuation = lerp(fd.attenuation, 1.0, saturate(strength * 4.0));
        }
    #endif
#endif
}

#if MCR_INDENT_FS_COMPILED
float3 MCR_IndentHarmonizeColor(float3 tintRgb, float3 albedoChroma, float albedoTint)
{
    if(albedoTint <= 0.0) return tintRgb;
    float tintLum = dot(tintRgb, float3(0.2126, 0.7152, 0.0722));
    float shadowDark = saturate((1.0 - tintLum) / 0.65);
    return min(tintRgb * lerp(1.0.xxx, albedoChroma, albedoTint * shadowDark), 1.0);
}

void Macaron_IndentFS(inout lilFragData fd, float4 indentPosHand, float3 indentSmoothWS)
{
    [branch]
    if(!MCR_IndentActive()) return;
    if(Macaron_IsWorldCapture()) return;
    int count = MCR_IndentTargetCount();
    [branch]
    if(count <= 0) return;

    int vertexHand = (indentPosHand.w > 0.5) ? 1 : ((indentPosHand.w < -0.5) ? -1 : 0);
    float sLen2 = dot(indentSmoothWS, indentSmoothWS);
    float3 smoothWS = sLen2 > 1e-12 ? indentSmoothWS * rsqrt(sLen2) : normalize(fd.origN);

    float pressFactor = 0.0;
    float slopeFactor = 0.0;
    float shadowFactor = 0.0;
    MCR_IndentEvalFS(indentPosHand.xyz, smoothWS, vertexHand, fd.uvMain, pressFactor, slopeFactor, shadowFactor);

    [branch]
    if(pressFactor <= 0.0001 && shadowFactor <= 0.0001) return;

    float shAmt = saturate(
        pow(max(shadowFactor, 0.0), max(_MCR_IndentShadowFalloff, 0.3))
        * saturate(_MCR_IndentShadowIntensity)
        * saturate(_MCR_IndentShadowColor.a));

#if defined(LIL_PASS_FORWARDADD)
    fd.col.rgb *= (1.0 - shAmt);
#else
    float3 baseCol = fd.col.rgb;
    float3 col = baseCol;

    float3 alb = max(fd.albedo, 0.0);
    float maxAlb = max(max(alb.r, alb.g), max(alb.b, 1e-4));
    float3 albedoChroma = alb / maxAlb;
    float albedoTint = saturate(_MCR_IndentShadowAlbedoTint);

    // 1. Pressure blush / indentation color tint
    float tintStr = saturate(_MCR_IndentTintStrength) * saturate(_MCR_IndentTintColor.a);
    if(tintStr > 0.0001 && pressFactor > 0.0001)
    {
        float falloffExp = 1.0 / max(_MCR_IndentTintFalloff, 0.25);
        float tTint = saturate(pow(saturate(pressFactor), falloffExp) * tintStr);
        float3 tintCol = saturate(_MCR_IndentTintColor.rgb);
        int blendMode = (int)round(_MCR_IndentTintBlend);
        if(blendMode == 1)
        {
            col *= lerp(1.0.xxx, tintCol, tTint);
        }
        else if(blendMode == 2)
        {
            float colLum = dot(col, float3(0.2126, 0.7152, 0.0722));
            col = lerp(col, col * (0.55 + 0.45 * tintCol) + tintCol * (colLum * 0.22), tTint);
        }
        else
        {
            float lumAlb = max(dot(alb, float3(0.2126, 0.7152, 0.0722)), 0.05);
            float lumCol = max(dot(max(col, 0.0), float3(0.2126, 0.7152, 0.0722)), 0.0);
            float3 lightCh = clamp(col / max(fd.albedo, 0.05.xxx), 0.0, 3.0);
            float3 lightEst = lerp((lumCol / lumAlb).xxx, lightCh, 0.5);
            col = lerp(col, tintCol * lightEst, tTint);
        }
    }

    // 2. Concave crease / slope shading inside the dented bowl
    float creaseStr = saturate(_MCR_IndentCreaseStrength) * saturate(_MCR_IndentCreaseColor.a);
    if(creaseStr > 0.0001 && pressFactor > 0.0001)
    {
        float cAmt = saturate((0.65 * pressFactor + 0.35 * slopeFactor) * creaseStr);
        float3 creaseTint = MCR_IndentHarmonizeColor(saturate(_MCR_IndentCreaseColor.rgb), albedoChroma, albedoTint);
        col *= lerp(1.0.xxx, creaseTint, cAmt);
    }

    // 3. Soft proximity hand shadow
    if(shAmt > 0.0001)
    {
        float3 shadowTint = MCR_IndentHarmonizeColor(saturate(_MCR_IndentShadowColor.rgb), albedoChroma, albedoTint);
        col *= lerp(1.0.xxx, shadowTint, shAmt);
    }

    fd.col.rgb = max(col, baseCol * saturate(_MCR_FloorBrightness));
#endif
}
#else
#define Macaron_IndentFS(fd, p, n)
#endif


// PC forward base only. No extra texture binding, framebuffer copy, or pass.
#if defined(LIL_BRP) && defined(SHADER_API_D3D11) && !defined(UNITY_COLORSPACE_GAMMA) && defined(LIL_PASS_FORWARD) && !defined(LIL_PASS_FORWARDADD) && !defined(LIL_OUTLINE) && !defined(LIL_ONEPASS_OUTLINE) && !defined(LIL_FUR) && !defined(LIL_TESSELLATION) && !defined(LIL_GEM) && !defined(LIL_REFRACTION) && !defined(LIL_FAKESHADOW) && !defined(LIL_LITE) && !defined(LIL_MULTI) && defined(LIL_RENDER) && LIL_RENDER <= 2
#include "mcr_gt7_tone.hlsl"

// Material SDR GT7; the transparent forward base output is already premultiplied.
void Macaron_FinishLook(inout lilFragData fd)
{
    [branch] if(_MCR_FinishGT7 <= 0.0 || _MCR_Active <= 0.5 || _MCR_Amount <= 0.0) return;
    [branch] if(!MCR_MenuActive() || !Macaron_LocalVisible() || Macaron_IsWorldCapture()) return;
    float3 before = fd.col.rgb;
    float tone = saturate(_MCR_FinishGT7) * saturate(_MCR_Amount);
    #if LIL_RENDER == 2
        float a = saturate(fd.col.a);
        [branch] if(a > 0.003)
            fd.col.rgb = lerp(before, a * MCR_GT7Tone(2.5 * before / a),
                              tone * smoothstep(0.003, 0.06, a));
    #else
        fd.col.rgb = lerp(before, MCR_GT7Tone(2.5 * before), tone);
    #endif
}
#else
#define Macaron_FinishLook(fd)
#endif

#endif
