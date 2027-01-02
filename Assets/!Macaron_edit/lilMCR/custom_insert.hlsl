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

// Only an alpha that depends on the view distance reads the world position in the ShadowCaster pass: the Distance Fade of
// Main 2nd / 3rd (kept here) and lilToon's own Distance Fade (lilToon then adds the position itself). Opaque has none.
#if defined(LIL_PASS_SHADOWCASTER) && (LIL_RENDER == 0 || (!defined(LIL_FEATURE_MAIN2ND) && !defined(LIL_FEATURE_MAIN3RD)))
    #undef LIL_V2F_FORCE_POSITION_WS
#endif

#include "mcr_world_capture_match.hlsl"
#if defined(LIL_TESSELLATION) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS)
    #define LIL_TESSELLATION_INCLUDED
#endif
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
#if (defined(LIL_PASS_SHADOWCASTER) || defined(LIL_PASS_DEPTHONLY) || defined(LIL_PASS_DEPTHNORMALS)) && !defined(_MCR_NO_CASTER_MASK)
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
    float3 camPos = unity_StereoWorldSpaceCameraPos[unity_StereoEyeIndex];
#else
    float3 camPos = _WorldSpaceCameraPos;
#endif
    float3 d = viewPos - camPos;
    // 1 cm, and from 10 km away from the origin on, what float precision takes from the view matrix there (about 0.7 mm per km).
    return abs(LIL_MATRIX_P._m33) < 0.5 && dot(d, d) < max(0.0001, dot(camPos, camPos) * 1e-12);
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

// Contact Indent fragment inputs (original world pos + hand tag, baked smooth normal): only on color passes executing BEFORE_ANISOTROPY.
#if defined(_MCR_INDENT_ON) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)) && !defined(LIL_LITE) && !defined(LIL_FUR) && !defined(LIL_FAKESHADOW) && !defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_DEPTHONLY) && !defined(LIL_PASS_DEPTHNORMALS) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS) && !defined(LIL_PASS_SCENESELECTION) && !defined(LIL_GEM_PRE) && !defined(LIL_REFRACTION_BLUR2) && !defined(LILMCR_PCSS_PASS) && !defined(MCR_WORLD_CAPTURE_PASS)
    #define MCR_INDENT_FS_COMPILED 1
    static float4 mcrIndentPosHandVS = float4(0.0, 0.0, 0.0, 0.0);
    static float3 mcrIndentSmoothWSVS = float3(0.0, 1.0, 0.0);
    #define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) \
        float4 mcrIndentPosHand : TEXCOORD##id0; \
        float3 mcrIndentSmoothWS : TEXCOORD##id1;
    #define LIL_CUSTOM_VERT_COPY \
        LIL_V2F_OUT_BASE.mcrIndentPosHand = mcrIndentPosHandVS; \
        LIL_V2F_OUT_BASE.mcrIndentSmoothWS = mcrIndentSmoothWSVS; \
        MCR_INDENT_STEP_CS(LIL_V2F_OUT_BASE.positionCS, vertexInput.positionWS, input.uv6)
    #define MCR_INDENT_INPUT_POS_HAND input.mcrIndentPosHand
    #define MCR_INDENT_INPUT_SMOOTH input.mcrIndentSmoothWS
#else
    #define MCR_INDENT_FS_COMPILED 0
    #if defined(_MCR_INDENT_ON) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)) && !defined(LIL_LITE) && !defined(LIL_FUR) && !defined(LIL_FAKESHADOW)
        #define LIL_CUSTOM_VERT_COPY MCR_INDENT_STEP_CS(LIL_V2F_OUT_BASE.positionCS, vertexInput.positionWS, input.uv6)
    #endif
    #define MCR_INDENT_INPUT_POS_HAND float4(0.0, 0.0, 0.0, 0.0)
    #define MCR_INDENT_INPUT_SMOOTH float3(0.0, 1.0, 0.0)
#endif

// Uzumore (see Macaron_UzumoreOS below). Compiled into the color passes only: not the whole Fur SubShader (the shells
// would stick out of a pushed surface), FakeShadow, Meta, nor the ShadowCaster / depth passes. The ShadowCaster vertex
// program with Uzumore crashed Unity's d3d11 shader compiler (UnityShaderCompiler.exe "disappeared"), so the shadow
// maps and the camera depth texture keep the real mesh; Macaron_UzumoreFS fades Macaron's occlusion out close to the
// camera, where that depth texture does not match the pushed surface.
#if !defined(LIL_FUR) && !defined(MCR_FUR_CONTAINER) && !defined(LIL_FAKESHADOW) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS) \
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
    #if MCR_INDENT_FS_COMPILED || defined(LIL_PASS_SHADOWCASTER) || defined(LIL_PASS_DEPTHONLY) || defined(LIL_PASS_SCENESELECTION) || defined(LIL_GEM_PRE)
        #define MCR_INDENT_UPDATE_NORMALS false
    #else
        #define MCR_INDENT_UPDATE_NORMALS true
    #endif
    #if MCR_INDENT_FS_COMPILED
        #define MCR_INDENT_OS_CALL MCR_INDENT_UV6_NOW(input.uv6) { float mcrIndS = 0.0; float4 mcrIndPH = 0.0; float3 mcrIndN = float3(0.0, 1.0, 0.0); Macaron_IndentOS_Ex(positionOS, input.normalOS, input.tangentOS, input.uv6, uvMain, MCR_INDENT_UPDATE_NORMALS, mcrIndS, mcrIndPH, mcrIndN); mcrIndentPosHandVS = mcrIndPH; mcrIndentSmoothWSVS = mcrIndN; }
    #else
        #define MCR_INDENT_OS_CALL MCR_INDENT_UV6_NOW(input.uv6) { float mcrIndS = 0.0; Macaron_IndentOS(positionOS, input.normalOS, input.tangentOS, input.uv6, uvMain, MCR_INDENT_UPDATE_NORMALS, mcrIndS); }
    #endif
#else
    #define MCR_INDENT_OS_CALL
#endif

// Fur draws its skin with a vertex shader of its own, which does not step back: its depth must not either.
#if defined(_MCR_INDENT_ON) && defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_LITE) && !defined(LIL_FAKESHADOW) && !defined(LIL_FUR)
    #define MCR_INDENT_DEPTH_STEP(positionOS) MCR_INDENT_STEP_OS(positionOS, input.uv6)
#else
    #define MCR_INDENT_DEPTH_STEP(positionOS)
#endif

// Unified LIL_CUSTOM_VERTEX_OS order: Contact Indent -> ShadowCaster Outline snapshot -> Uzumore.
#if defined(LIL_OUTLINE) && defined(LIL_PASS_SHADOWCASTER)
    #define LIL_CUSTOM_VERTEX_OS MCR_INDENT_OS_CALL mcrMeshPositionOS = positionOS; MCR_INDENT_DEPTH_STEP(mcrMeshPositionOS)
#elif MCR_UZU_COMPILED
    #define LIL_CUSTOM_VERTEX_OS MCR_INDENT_OS_CALL Macaron_UzumoreOS(uvMain, positionOS);
#elif defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && !defined(LIL_FAKESHADOW) && !defined(LIL_PASS_META) && !defined(LIL_PASS_MOTIONVECTORS)
    #define LIL_CUSTOM_VERTEX_OS MCR_INDENT_OS_CALL MCR_INDENT_DEPTH_STEP(positionOS)
#endif

// Black pixel light (the lilMCR PCSS light, or any light whose color is exactly 0) in lilToon's ForwardAdd pass
//
// The pass would add exactly nothing, but still rasterizes and shades every pixel.
// The vertex shader returns the empty output (every vertex on one point, as lilToon's Invisible does) before Skin Press,
// Uzumore and the transforms, so no pixel is drawn. Draw call, skinning and the light's shadow map stay.
// Only done where skipping the draw provably leaves the frame unchanged:
//   - the light color is exactly 0 (lilToon's ForwardAdd output is then black),
//   - color blending keeps the target for a black source on enabled channels (_ColorMask):
//     RGB (bits 2..14) requires destination factor One and BlendOp Add / RevSub / Max;
//     Alpha (bit 1) allows _BlendOpAlphaFA Add / RevSub (0 / 2, under lilToon's fixed "Zero One" alpha factors),
//     or Max (4, which ignores blend factors on D3D11/Vulkan) only when Base Pass (_ZTest LEqual/Always, Stencil Always/Disabled)
//     already wrote >= srcAlpha monotonically across all fragments (no One Zero overwrite, no Transparent Distance Fade scaling Base alpha below ForwardAdd alpha),
//   - stencil cannot modify the buffer (Comp Disabled, WriteMask 0, or Pass/Fail/ZFail all Keep),
//     OR Base already wrote the exact same constant stencil value to every pixel ForwardAdd (ZTest LEqual) can pass
//     (Comp Always, ZFail Keep, Pass Keep/Zero/Replace, Base ZTest LEqual/Always — preserves World Shadow fast path),
//   - the plain and fur (body and shells) passes. One-pass outline, tessellation, gem, refraction and fake shadow are left as
//     they are, and the outline pass too: leaving it out was measured and is not faster.
//     lilMCR PCSS's own multiply pass is a separate pass and is not affected.
#if defined(LIL_PASS_FORWARDADD) && !defined(LIL_OUTLINE) && !defined(LIL_ONEPASS_OUTLINE) && !defined(LIL_GEM) && !defined(LIL_REFRACTION) && !defined(LIL_FAKESHADOW)
#define MCR_HAS_SKIP_BLACK_FORWARDADD 1
// Render states of the fur shells. Declared here and not in LIL_CUSTOM_PROPERTIES: only these passes read them,
// and every stage of a pass sees the same list.
#if defined(LIL_FUR)
float _FurColorMask, _FurZTest, _FurDstBlendFA, _FurBlendOpFA, _FurBlendOpAlphaFA, _FurBlendOpAlpha, _FurSrcBlendAlpha, _FurDstBlendAlpha;
float _FurStencilComp, _FurStencilWriteMask, _FurStencilPass, _FurStencilFail, _FurStencilZFail;
#endif
// colorState: ColorMask, ZTest, DstBlendFA, BlendOpFA. alphaState: BlendOpAlphaFA, BlendOpAlpha, SrcBlendAlpha, DstBlendAlpha.
// stencilState: Comp, WriteMask, Pass, Fail.
bool Macaron_BlackDrawAddsNothing(float4 colorState, float4 alphaState, float4 stencilState, float stencilZFail)
{
    int colorMask = (int)round(colorState.x);
    if((colorMask & 14) != 0)
    {
        int dst = (int)round(colorState.z);
        int op = (int)round(colorState.w);
        if(dst != 1 || !(op == 0 || op == 2 || op == 4)) return false;
    }
    int zTest = (int)round(colorState.y);
    int comp = (int)round(stencilState.x);
    if((colorMask & 1) != 0)
    {
        int alphaOp = (int)round(alphaState.x);
        if(alphaOp == 4)
        {
            #if defined(LIL_FEATURE_DISTANCE_FADE) && !defined(LIL_LITE) && defined(LIL_RENDER) && LIL_RENDER == 2
                if(_DistanceFade.z != 0.0 && _DistanceFadeColor.a != 1.0) return false;
            #endif
            int baseAlphaOp = (int)round(alphaState.y);
            int baseSrcA = (int)round(alphaState.z);
            int baseDstA = (int)round(alphaState.w);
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
    int writeMask = (int)round(stencilState.y);
    int passOp = (int)round(stencilState.z);
    int failOp = (int)round(stencilState.w);
    int zfailOp = (int)round(stencilZFail);
    if(comp == 0 || writeMask == 0 || (passOp == 0 && failOp == 0 && zfailOp == 0)) return true;
    if(comp == 8 && zfailOp == 0 && passOp <= 2 && (zTest == 4 || zTest == 8)) return true;
    return false;
}
bool Macaron_SkipBlackForwardAdd()
{
    if(any(_LightColor0.rgb != 0.0)) return false;
    bool addsNothing = Macaron_BlackDrawAddsNothing(
        float4(_ColorMask, _ZTest, _DstBlendFA, _BlendOpFA),
        float4(_BlendOpAlphaFA, _BlendOpAlpha, _SrcBlendAlpha, _DstBlendAlpha),
        float4(_StencilComp, _StencilWriteMask, _StencilPass, _StencilFail), _StencilZFail);
    #if defined(LIL_FUR)
        // The body and the shell pass share this code and nothing tells them apart: both sets of states have to allow it.
        // A missing property reads 0: a color mask of 0 is not trusted here.
        if(_FurColorMask < 0.5) return false;
        addsNothing = addsNothing && Macaron_BlackDrawAddsNothing(
            float4(_FurColorMask, _FurZTest, _FurDstBlendFA, _FurBlendOpFA),
            float4(_FurBlendOpAlphaFA, _FurBlendOpAlpha, _FurSrcBlendAlpha, _FurDstBlendAlpha),
            float4(_FurStencilComp, _FurStencilWriteMask, _FurStencilPass, _FurStencilFail), _FurStencilZFail);
    #endif
    return addsNothing;
}
#if !defined(LIL_TESSELLATION)
// lilToon's vert() uses this macro once: right after its Invisible return, with the output already set to zero.
#undef LIL_INITIALIZE_VERTEX_OUTPUT_STEREO
#define LIL_INITIALIZE_VERTEX_OUTPUT_STEREO(o) UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); [branch] if(Macaron_SkipBlackForwardAdd() || Macaron_IsWorldCapture()) return o
#define MCR_VERTEX_EARLY_RETURN
#if defined(LIL_FUR)
// The geometry shader of the fur shells adds noise to the fur direction: empty vertices would still give slivers. It uses this
// macro before the first vertex is appended.
#undef LIL_TRANSFER_VERTEX_OUTPUT_STEREO
#define LIL_TRANSFER_VERTEX_OUTPUT_STEREO(i,o) UNITY_TRANSFER_VERTEX_OUTPUT_STEREO(i,o); [branch] if(Macaron_SkipBlackForwardAdd() || Macaron_IsWorldCapture()) return
#endif
#endif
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
// Standard Forward/ForwardAdd passes already drop the mesh in the vertex shader above; keeping clip(-1)
// only for passes without vertex collapse avoids emitting a discard instruction that disables hardware Early-Z/Hi-Z.
#if (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)) && !defined(LIL_CUSTOM_VERTEX_WS) && !defined(MCR_VERTEX_EARLY_RETURN) && !defined(LIL_TESSELLATION)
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

// Per-pixel jitter 0..1: blue noise (R) when lilMCR set it on the material, else the gradient noise above. shift moves
// the lookup across the 64x64 tile so effects that run on the same pixel (occlusion, contact shadow) do not line up.
float MCR_JitterNoise(float2 coord, int2 shift)
{
    coord = floor(coord);
    // One result variable instead of an early return inside the branch (FXC warned "potentially uninitialized").
    float n;
#if defined(SHADER_API_D3D11)
    [branch]
    if(_MCR_BlueNoiseReady > 0.5)
        n = _MCR_BlueNoise.Load(int3((int2(coord) + shift) & 63, 0)).r;
    else
#endif
        n = MCR_IGN(coord);
    return n;
}

// Per-pixel 2D jitter 0..1 (RG) in one fetch: blue noise when available, else decorrelated IGN pair.
float2 MCR_JitterNoise2(float2 coord, int2 shift)
{
    coord = floor(coord);
    float2 n;
#if defined(SHADER_API_D3D11)
    [branch]
    if(_MCR_BlueNoiseReady > 0.5)
        n = _MCR_BlueNoise.Load(int3((int2(coord) + shift) & 63, 0)).rg;
    else
#endif
        n = float2(MCR_IGN(coord), MCR_IGN(coord + float2(17.0, 31.0)));
    return n;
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
// The screen walk has already checked MCR_InsideEye. The far edge is inclusive;
// clamp it (including flipped y=0), and retain per-eye bounds for double-wide SPS.
float2 MCR_WalkTexel(float2 uv, MCRDepthInfo di)
{
#if defined(SHADER_API_D3D11) && !defined(UNITY_SINGLE_PASS_STEREO)
    // At the inclusive edge, reciprocal rounding can make uv.y just larger than 1.
    if(di.depthFlipY) uv.y = saturate(1.0 - uv.y);
    return min(floor(uv * di.depthSize), di.tHi);
#else
    return MCR_DepthTexel(uv, di);
#endif
}

// Direct read for outward walks. A snapped center may cross an odd-width stereo boundary.
// Keep the eye test and use eyePx for the oblique projection in mirrors.
float MCR_ReadDepthTexelChecked(float2 texel, float2 eyePx, MCRDepthInfo di, bool nonNegative)
{
    float2 uv = eyePx * di.invScreenSize;
    float raw = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, texel).r;
    return (!nonNegative && any(uv < 0.0)) || any(uv >= 1.0) || abs(raw - MCR_EmptyRawDepth()) < 0.000001
        ? 1e6 : LIL_TO_LINEARDEPTH(raw, eyePx);
}

float MCR_ReadDepthTexel(float2 texel, float2 eyePx, MCRDepthInfo di)
{
    return MCR_ReadDepthTexelChecked(texel, eyePx, di, false);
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
    float result = 1e6;
#if defined(LIL_HDRP)
    if(clipW > 0.01) result = MCR_ReadDepth(px, di);
#else
    float2 uv = px * di.invScreenSize;
#if defined(LIL_BRP)
    if(standardProjection)
    {
#if defined(SHADER_API_D3D11) && !defined(UNITY_SINGLE_PASS_STEREO)
        // Full-eye texture or array layer: tLo is zero, and valid UVs are nonnegative.
        // Unsigned truncation gives floor. Clamp the high end for y=0 when flipped.
        float2 address = uv;
        if(di.depthFlipY) address.y = 1.0 - address.y;
        uint2 texel = min((uint2)(address * di.depthSize), (uint2)di.tHi);
#else
        float2 texel = MCR_DepthTexel(uv, di);
#endif
        float raw = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, texel).r;
        result = clipW <= 0.01 || any(uv < 0.0) || any(uv >= 1.0) || abs(raw - MCR_EmptyRawDepth()) < 0.000001
            ? 1e6 : lilLinearEyeDepth(raw);
    }
    else
#endif
    {
        // Preserve the original eye bounds and oblique projection correction for mirrors.
        float depth = MCR_ReadDepthTexel(MCR_DepthTexel(uv, di), px, di);
        if(clipW > 0.01) result = depth;
    }
#endif
    return result;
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

// NDC xy to eye-local pixel (y follows the platform's SV_Position orientation).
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

// Noise lookup pixel: in VR stereo, project the right eye's surface point into the left eye's screen pixels so both
// eyes read the same blue-noise sample for the same surface point and the grain fuses onto the surface depth
// instead of floating as binocular rivalry. Desktop and the left eye keep centerCS unchanged (zero extra cost).
float2 MCR_StereoNoisePixel(float2 centerCS, float3 positionWS, MCRDepthInfo di)
{
#if defined(USING_STEREO_MATRICES)
    if(unity_StereoEyeIndex != 0)
    {
        float4 clipL = mul(unity_StereoMatrixVP[0], float4(positionWS, 1.0));
        if(clipL.w > MCR_TINY) return MCR_ClipToEyePixel(clipL, di);
    }
#endif
    return centerCS;
}

// Sparse projection to clip (x, y, w), skipping unused clip.z while preserving _m03/_m13/_m33
// for asymmetric VR frustums and oblique mirror projections (oblique only modifies row 2).
float3 MCR_ProjectPointXYW(float3 pVS)
{
    return mul(LIL_MATRIX_P, float4(pVS, 1.0)).xyw;
}

float3 MCR_ProjectDirXYW(float3 dVS)
{
    return mul(LIL_MATRIX_P, float4(dVS, 0.0)).xyw;
}

// Clip (x, y, w) -> eye-local pixel (.z stores clip.w).
float2 MCR_ClipXYWToEyePixel(float3 clipXYW, MCRDepthInfo di)
{
    return MCR_NDCToPixel(clipXYW.xy / max(clipXYW.z, MCR_TINY), di);
}

// View-space position -> eye-local pixel.
float2 MCR_ViewToEyePixel(float3 positionVS, MCRDepthInfo di)
{
    return MCR_ClipXYWToEyePixel(MCR_ProjectPointXYW(positionVS), di);
}

// A point marched along a straight view-space ray is linear in clip space: project the start and the direction once,
// then each step is one multiply-add instead of a matrix multiply. .xy = clip.xy, .z = clip.w (view depth).
struct MCRClipRay
{
    float3 origin;      // (clip.x, clip.y, clip.w)
    float3 dir;         // (dClip.x, dClip.y, dClip.w)
};

MCRClipRay MCR_MakeClipRay(float3 originVS, float3 dirVS)
{
    MCRClipRay r;
    r.origin = MCR_ProjectPointXYW(originVS);
    r.dir = MCR_ProjectDirXYW(dirVS);
    return r;
}

//------------------------------------------------------------------------------------------------------------------------------
// Smooth surface (tangent plane of the interpolated vertex normal)

struct MCRSurface
{
    float2 centerCS;    // eye-local pixel
#if defined(USING_STEREO_MATRICES)
    float2 noiseCS;     // reference-eye (left eye) pixel for stereo-coherent blue noise / dither
    float lodDepth;     // stereo-midpoint camera distance so both eyes share LOD thresholds
#endif
    float depth;        // linear depth of this fragment (same scale as MCR_ReadDepth)
    float viewDepth;    // positionCS.w
    float3 positionVS;  // this fragment in view space
    float3 nView;       // smooth normal in view space, facing the camera
    float3 nLight;      // smooth normal in view space as the mesh has it (see MCR_GetSurface)
    float3 nFacet;      // normal of the triangle itself in view space (the surface the depth texture holds), facing the camera
    float smoothing;    // 0..1
};

float2 MCR_SurfaceNoiseCS(MCRSurface s)
{
#if defined(USING_STEREO_MATRICES)
    return s.noiseCS;
#else
    return s.centerCS;
#endif
}

float MCR_SurfaceLODDepth(MCRSurface s)
{
#if defined(USING_STEREO_MATRICES)
    return s.lodDepth;
#else
    return s.viewDepth;
#endif
}

float2 MCR_AONoiseCS(MCRSurface s, MCRDepthInfo di)
{
    // Both eyes use the left eye projection. Project the root at camera height:
    // projecting a foot-level origin directly amplifies pitch and forward motion.
    // A fixed vertical scale targets close-ups at one third of a world unit.
    // Rounding the translation preserves the blue-noise pixel grid.
    float4 pivot = float4(LIL_MATRIX_M._m03_m13_m23, 1.0);
#if defined(USING_STEREO_MATRICES)
    float3 anchorCam = unity_StereoWorldSpaceCameraPos[0];
#else
    float3 anchorCam = _WorldSpaceCameraPos;
#endif
    float vertical = pivot.y - anchorCam.y;
    pivot.y = anchorCam.y;
#if defined(USING_STEREO_MATRICES)
    float4 pivotCS = mul(unity_StereoMatrixVP[0], pivot);
    float focalY = unity_StereoMatrixP[0]._m11;
#else
    float4 pivotCS = mul(UNITY_MATRIX_VP, pivot);
    float focalY = LIL_MATRIX_P._m11;
#endif
    float2 projected = pivotCS.xy / max(pivotCS.w, 0.05);
    projected.y += vertical * focalY / max(pivotCS.w, 0.33);
#if UNITY_UV_STARTS_AT_TOP
    projected.y = -projected.y;
#endif
    float offsetFade = smoothstep(0.05, 0.33, pivotCS.w);
    float2 offset = round(projected * (0.5 * di.screenSize) * offsetFade);
    return MCR_SurfaceNoiseCS(s) - offset;
}

MCRSurface MCR_GetSurface(lilFragData fd, MCRDepthInfo di, out float coverDepth)
{
    MCRSurface s;
    s.centerCS = MCR_EyePixel(fd.positionCS.xy, di);
#if defined(USING_STEREO_MATRICES)
    s.noiseCS = MCR_StereoNoisePixel(s.centerCS, fd.positionWS, di);
    s.lodDepth = length(fd.positionWS - 0.5 * (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]));
#endif
    s.depth = max(LIL_TO_LINEARDEPTH(fd.positionCS.z, s.centerCS), MCR_EPS);
    s.viewDepth = max(fd.positionCS.w, MCR_TINY);   // SV_Position.w = view depth
#if defined(MCR_INDENT_INCLUDED)
    MCR_INDENT_STEP_DEPTH(s.depth, s.viewDepth)
#endif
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

// Stored setting: 0 Light / 1 Standard / 2 Fine / 3 Best / 5 Photo (legacy 4 maps to Standard).
int MCR_OccQualitySetting()
{
    return (int)clamp(round(_MCR_OccQuality), 0.0, 5.0);
}

// Internal base quality level 0..4 before VR drop (0 Light / 1 Standard / 2 Fine / 3 Best / 4 Photo).
int MCR_OccQualityBaseLevel()
{
    int q = MCR_OccQualitySetting();
    if(q == 4) return 1;
    return q == 5 ? 4 : q;
}

// Sample budget level 0..3: legacy 4 maps to the Standard budget.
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
    return max(MCR_OccQualityBaseLevel() - MCR_VR_LEVELS, 0);
}

bool MCR_OccIsPhoto()
{
    return MCR_OccQualityLevel() >= 4;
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

// R rotates azimuth, G offsets march steps, B selects elevation.
// At zero noise the elevation phase stays at 0.25. GTAO uses only xy.
float3 MCR_OccNoiseValues(float2 centerCS)
{
    float amount = saturate(_MCR_OccNoise);
    float2 p = floor(centerCS);
    float3 n;
#if defined(SHADER_API_D3D11)
    [branch]
    if(_MCR_BlueNoiseReady > 0.5)
    {
        float3 bn = _MCR_BlueNoise.Load(int3(int2(p) & 63, 0)).rgb;
        // The new tile stores B in 1..254. Older RG tiles have B = 0.
        float elevation = bn.b > 0.0 ? bn.b : bn.g;
        n = float3(bn.r, bn.g - 0.5, elevation - 0.25);
    }
    else
#endif
    {
        float rotation = MCR_IGN(p);
        float stepNoise = frac(dot(p, float2(0.75487767, 0.56984029)));
        float elevation = MCR_IGN(p.yx + float2(17.0, 41.0));
        n = float3(rotation, stepNoise - 0.5, elevation - 0.25);
    }
    return n * amount;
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

#define MCR_SSAO_MAX_SAMPLES 48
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
    int samples = q == 0 ? 6 : (q == 1 ? 12 : (q == 2 ? 18 : (q == 3 ? 24 : 48)));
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
    float rangeLo = range - reach * 0.5;
    // Depth texture precision drops with distance: the self-occlusion tolerance follows it.
    float bias = max(_MCR_SSAOBias, 0.0) + s.depth * 0.0003;
    float spread = saturate(_MCR_SSAOSpread);
    float occNoise = saturate(_MCR_OccNoise);
    float2 aoNoise = MCR_JitterNoise2(MCR_AONoiseCS(s, di), int2(0, 0));
    float rotate = aoNoise.x * occNoise * MCR_TWO_PI;
    float radialPhase = lerp(0.5, aoNoise.y, occNoise);

    // Hemisphere frame in sparse clip (x, y, w): a sample is origin + T*a + B*b + N*c (3 multiply-adds, no matrix per sample).
    // Pre-scale T, B, N and facetH by the constant Spread normalization factor outside the loop.
    float invDirLen = rsqrt(max((1.0 - spread) * (1.0 - spread) + spread * spread, MCR_EPS));
    float sideScale = (1.0 - spread) * invDirLen;
    float normScale = spread * invDirLen;
    float3 axisT;
    float3 axisB;
    MCR_OrthoBasis(s.nView, axisT, axisB);
    float3 clipO = MCR_ProjectPointXYW(s.positionVS);
    float3 clipT = MCR_ProjectDirXYW(axisT * (reach * sideScale));
    float3 clipB = MCR_ProjectDirXYW(axisB * (reach * sideScale));
    float3 clipN = MCR_ProjectDirXYW(s.nView * (reach * normScale));
    // Facet floor: height of the frame axes above the triangle plane, and the clip-space step along its normal.
    float3 facetH = float3(dot(axisT, s.nFacet) * sideScale, dot(axisB, s.nFacet) * sideScale, dot(s.nView, s.nFacet) * normScale);
    float3 clipF = MCR_ProjectDirXYW(s.nFacet * reach);
    // Projection of this surface can differ from SV_Position by a fraction of a pixel.
    float2 pxFix = s.centerCS - MCR_ClipXYWToEyePixel(clipO, di);

    float occ = 0.0;
    float invSamples = rcp((float)max(samples, 1));
    float u = radialPhase * invSamples;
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
            // Even coverage of the disc: 2D dual-stratified radius sqrt((i + radialPhase) / n), golden-angle turns rotated incrementally per sample.
            float r = sqrt(u);
            u += invSamples;
            float3 d = float3(rot.x, rot.y, 1.0) * r;
            rot = float2(rot.x * kGoldCos - rot.y * kGoldSin, rot.x * kGoldSin + rot.y * kGoldCos);
            float lift = max(r * MCR_SSAO_FACET_LIFT - dot(d, facetH), 0.0);
            float3 clip = clipO + clipT * d.x + clipB * d.y + clipN * d.z + clipF * lift;
            float2 px = MCR_ClipXYWToEyePixel(clip, di) + pxFix;
            float sceneDepth = MCR_ReadSpiralDepth(px, clip.z, di, ssaoStdProj);
            // > 0: the depth texture is in front of the sample point (clip.z = clip.w = its view depth).
            float delta = clip.z - sceneDepth - bias;
            // Nonpositive gaps already have zero coverage after saturation.
            float cover = saturate(delta * invReach);
            float rt = saturate((delta - rangeLo) * invReach);
            cover *= 1.0 - rt * rt * (3.0 - 2.0 * rt);
            occ += cover;
        }
    }
    occ *= invSamples;

    // Edge Rejection: surfaces seen nearly edge-on (the silhouette) have unreliable neighbors in the depth texture.
    float3 viewDir = -s.positionVS * rsqrt(max(dot(s.positionVS, s.positionVS), MCR_EPS));
    float facing = saturate(dot(s.nView, viewDir));
    occ *= lerp(1.0, smoothstep(0.0, 0.35, facing), saturate(_MCR_SSAOEdgeReject));

    float ao = saturate(occ * MCR_SSAO_GAIN * max(_MCR_OccAmount, 0.0));
    return MCR_OccContrastMap(ao) * pixelWeight;
}

//------------------------------------------------------------------------------------------------------------------------------
// Ray March: rays marched in 3D view space over the hemisphere of the smooth normal, hits tested against the depth texture.
// It weighs an occluder by its distance (Reach, Focus) and returns sums (occlusion, occluder distance, rays) before
// MCR_RayFinalize turns them into (occlusion, mean distance 0..1); the tint goes from near to far color.

#define MCR_OCC_MAX_STEPS 24
#define MCR_MARCH_GAIN 1.4
// Occluders more than Thickness behind the visible surface count this much less (may be free space).
#define MCR_OCC_BEHIND_REJECT 0.5

// Ray March / GTAO / Contact Shadow distance LOD (0..3) at 2 m / 4 m / 8 m.
// Callers pass MCR_SurfaceLODDepth(s): stereo-midpoint distance under USING_STEREO_MATRICES,
// viewDepth on desktop/non-stereo for zero visual change.
int MCR_DistanceLOD(float lodDepth)
{
    return (lodDepth >= 2.0 ? 1 : 0) + (lodDepth >= 4.0 ? 1 : 0) + (lodDepth >= 8.0 ? 1 : 0);
}
// qualityDrop: extra levels removed by Adaptive Screen Quality (near cap).
void MCR_OccBudget(float lodDepth, float reachPx, int qualityDrop, out int rays, out int steps)
{
    bool isPhoto = MCR_OccIsPhoto();
    int q = isPhoto ? 4 : max(0, MCR_OccQualityLevel() - MCR_DistanceLOD(lodDepth) - qualityDrop);
    rays = q == 0 ? 3 : (q == 1 ? 4 : (q == 2 ? 6 : (q == 3 ? 8 : 16)));
    steps = q == 0 ? 6 : (q == 1 ? 8 : (q == 2 ? 12 : (q == 3 ? 18 : 24)));
    // Caps by effect radius in eye-local screen pixels; never above the quality setting or the distance LOD.
    if(!isPhoto && MCR_OccAdaptive())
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
// Quality level 0..4 as on desktop: without the VR drop. qualityDrop as in MCR_OccBudget.
int MCR_OccLevelNoVR(float lodDepth, int qualityDrop)
{
    if(MCR_MirrorLowest()) return 0;
    int base = MCR_OccQualityBaseLevel();
    if(base >= 4) return 4;
    return max(0, base - MCR_DistanceLOD(lodDepth) - qualityDrop);
}
float MCR_VRStepComp(int refSteps, int steps)
{
    return pow(clamp((float)max(refSteps, 1) / (float)max(steps, 1), 1.0, 4.0), MCR_VR_STEP_COMP);
}
// Ray March: for the steps MCR_OccBudget returned.
float MCR_OccVRComp(float lodDepth, float reachPx, int qualityDrop, int steps)
{
    int q = MCR_OccLevelNoVR(lodDepth, qualityDrop);
    int refSteps = q == 0 ? 6 : (q == 1 ? 8 : (q == 2 ? 12 : (q == 3 ? 18 : 24)));
    if(q < 4 && MCR_OccAdaptive())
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
#define MCR_OCC_REACH_CAP_MIN_PX 64.0
#define MCR_OCC_REACH_CAP_MAX_PX 160.0
float MCR_OccCapReach(float reach, float viewDepth, MCRDepthInfo di)
{
    float scale = 1.0;
    [branch]
    if(!MCR_OccIsPhoto() && MCR_OccAdaptive())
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

#define MCR_SOFT_MAX_SAMPLES 64
// Occlusion at Occlusion Amount 1 for the average coverage.
#define MCR_SOFT_GAIN 2.5

float MCR_CalcSoftAO(MCRSurface s, MCRDepthInfo di, float centerScene, bool standardProjection)
{
    float radius = MCR_OccCapReach(max(_MCR_SoftRadius, 0.0005), s.viewDepth, di);
    float pixelWeight = MCR_SubPixelFade(radius * di.focalPx / s.viewDepth);
    int q = MCR_OccQualityLevel();
    int samples = q == 0 ? 8 : (q == 1 ? 12 : (q == 2 ? 20 : (q == 3 ? 32 : 64)));
    // One exit point only (see MCR_CalcSSAO).
    if(pixelWeight <= 0.0) samples = 0;

    float clean = saturate(_MCR_SoftClean);
    float bias = max(_MCR_SoftBias, 0.0);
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
        bias += offset > 0.0 && offset < 0.01 ? offset * clean : 0.0;
    }
    float invRadius = 1.0 / radius;
    // Front Distance (as the SSAO above): occluders farther in front do not count; they fade out over its outer 3/4.
    // Never shorter than the Radius, so the coverage can reach its full value.
    float rangeEnd = max(_MCR_SoftDepthReach, radius * 1.25);
    float rangeStart = max(rangeEnd * 0.25, radius);
    float spiralPower = lerp(0.5, 2.0, saturate(_MCR_SoftFocus));
    float liftAmount = saturate(_MCR_SoftLift);
    float occNoise = saturate(_MCR_OccNoise);
    float2 aoNoise = MCR_JitterNoise2(MCR_AONoiseCS(s, di), int2(0, 0));
    float rotate = aoNoise.x * occNoise * MCR_TWO_PI;
    float radialPhase = lerp(0.5, max(aoNoise.y, 1e-5), occNoise);

    // Sample frame in sparse clip (x, y, w): pre-scale T, B, N and facetH outside the loop.
    float invDirLen = rsqrt(max((1.0 - liftAmount) * (1.0 - liftAmount) + liftAmount * liftAmount, MCR_EPS));
    float sideScale = (1.0 - liftAmount) * invDirLen;
    float normScale = liftAmount * invDirLen;
    float3 axisT;
    float3 axisB;
    MCR_OrthoBasis(s.nView, axisT, axisB);
    float3 clipO = MCR_ProjectPointXYW(s.positionVS);
    float3 clipT = MCR_ProjectDirXYW(axisT * (radius * sideScale));
    float3 clipB = MCR_ProjectDirXYW(axisB * (radius * sideScale));
    float3 clipN = MCR_ProjectDirXYW(s.nView * (radius * normScale));
    float2 pxFix = s.centerCS - MCR_ClipXYWToEyePixel(clipO, di);
    // Facet floor (as MCR_CalcSSAO): the points follow the smooth normal, the depth texture holds the triangles.
    float3 facetH = float3(dot(axisT, s.nFacet) * sideScale, dot(axisB, s.nFacet) * sideScale, dot(s.nView, s.nFacet) * normScale);
    float3 clipF = MCR_ProjectDirXYW(s.nFacet * (radius * clean));

    float occ = 0.0;
    float invSamples = rcp((float)max(samples, 1));
    float u = radialPhase * invSamples;
    const float kGoldCos = -0.73736888;
    const float kGoldSin = 0.67549029;
    float2 rot;
    sincos(rotate, rot.y, rot.x);
    // All quality levels use an even count. Keep both taps in their original order.
    [loop]
    for(int first = 0; first < min(samples, MCR_SOFT_MAX_SAMPLES); first += 2)
    {
        [unroll]
        for(int lane = 0; lane < 2; lane++)
        {
            // Golden-angle spiral (as MCR_CalcSSAO). Radius exponent 0.5 spreads the points evenly over the disc; a larger
            // one gathers them near this pixel.
            float len = pow(u, spiralPower);
            u += invSamples;
            float3 d = float3(rot.x, rot.y, 1.0) * len;
            rot = float2(rot.x * kGoldCos - rot.y * kGoldSin, rot.x * kGoldSin + rot.y * kGoldCos);
            float lift = max(len * MCR_SSAO_FACET_LIFT - dot(d, facetH), 0.0);
            float3 clip = clipO + clipT * d.x + clipB * d.y + clipN * d.z + clipF * lift;
            float2 px = MCR_ClipXYWToEyePixel(clip, di) + pxFix;
            float sceneDepth = MCR_ReadSpiralDepth(px, clip.z, di, standardProjection);
            // > 0: the depth texture is in front of the sample point (clip.z = clip.w = its view depth).
            float delta = clip.z - sceneDepth - bias;
            // Nonpositive gaps already have zero coverage after saturation.
            occ += smoothstep(0.0, 1.0, delta * invRadius) * (1.0 - smoothstep(rangeStart, rangeEnd, delta));
        }
    }
    occ *= invSamples;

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

//------------------------------------------------------------------------------------------------------------------------------
// Contact Shadow toward a fixed light direction (3D screen-space ray march)

// Direction TOWARD the light in view space.
//  Space 0 Avatar : x = right as seen from the front, y = up, z = toward the front of the avatar.
//                   _MCR_AvatarBasisX/Y/Z are those axes in object space (written by the Macaron tools).
//  Space 1 Camera : x = screen right, y = screen up, z = toward the viewer.
//  Space 2 World  : world axes.
//  locked         : Space 0 for the front the avatar had when the menu's world lock was turned on. _MCR_AdjShadowLockX/Z
//                   are the world X/Z of that front (MacaronShadowLock.cs); without a valid reading it is world +Z.
float3 MCR_LightDirViewLocked(float3 d, int space, bool locked)
{
    if(dot(d, d) < MCR_EPS) d = float3(0.0, 1.0, 0.0);
    float3 dirVS;
    if(space == 1)
    {
        dirVS = d;
    }
    else
    {
        float3 dirWS = d;
        if(space == 0 && locked)
        {
            float2 front = float2(_MCR_AdjShadowLockX, _MCR_AdjShadowLockZ);
            float lenSq = dot(front, front);
            front = abs(lenSq - 1.0) < 0.25 ? front * rsqrt(lenSq) : float2(0.0, 1.0);
            dirWS = float3(front.x * d.z - front.y * d.x, d.y, front.y * d.z + front.x * d.x);
        }
        else if(space == 0)
        {
            float3 dirOS = _MCR_AvatarBasisX.xyz * d.x + _MCR_AvatarBasisY.xyz * d.y + _MCR_AvatarBasisZ.xyz * d.z;
            if(dot(dirOS, dirOS) < MCR_EPS) dirOS = d;
            dirWS = mul((float3x3)LIL_MATRIX_M, dirOS);
        }
        dirVS = mul((float3x3)LIL_MATRIX_V, dirWS);
    }
    return dirVS / max(length(dirVS), MCR_EPS);
}

// The light menu's world lock: 0 off, 1 on, 2 on without a PCSS light (MacaronShadowLock.cs). The build sets the keyword
// only on materials whose lock is animated, so nobody else pays for it.
float MCR_ShadowLock()
{
#if defined(_MCR_SHADOW_LOCK_ON)
    return _MCR_AdjShadowLock;
#else
    return 0.0;
#endif
}

float3 MCR_ShadowLightDirView()
{
    bool visible = Macaron_LocalVisible();
    bool locked = visible && MCR_ShadowLock() > 0.5;
    int space = (int)round(_MCR_ShadowSpace);
    float3 baseDirVS = MCR_LightDirViewLocked(_MCR_ShadowDirection.xyz, space, locked);
    float3 result = baseDirVS;
    [branch]
    if(visible)
    {
        float s = saturate(_MCR_AdjShadowStrength);
        [branch]
        if(s > 0.0001)
        {
            float yaw = radians(_MCR_AdjShadowYaw);
            float pitch = radians(clamp(_MCR_AdjShadowPitch, -89.0, 89.0));
            float cp = cos(pitch);
            float3 d = float3(sin(yaw) * cp, sin(pitch), cos(yaw) * cp);
            // World space: the angles are on the world axes, also while locked (2). Locked together with a PCSS light (1)
            // they are on the frozen front, as the light's own angles are.
            bool worldAxes = space == 2 && abs(MCR_ShadowLock() - 1.0) > 0.5;
            float3 targetDirVS = MCR_LightDirViewLocked(d, worldAxes ? 2 : 0, locked);
            if(s >= 0.9999)
            {
                result = targetDirVS;
            }
            else
            {
                float cosAng = clamp(dot(baseDirVS, targetDirVS), -1.0, 1.0);
                // Continuous great-circle slerp for all non-trivial angles avoids any jump between
                // nlerp and slerp (e.g. 177.43 deg vs 177.44 deg at s = 0.25 stay continuous).
                if(cosAng > 0.9995)
                {
                    float3 mixed = lerp(baseDirVS, targetDirVS, s);
                    result = dot(mixed, mixed) > MCR_EPS ? normalize(mixed) : targetDirVS;
                }
                else
                {
                    float ang = acos(cosAng) * s;
                    float3 perp = targetDirVS - baseDirVS * cosAng;
                    float perpLenSq = dot(perp, perp);
                    float3 ortho;
                    if(perpLenSq > 1e-8)
                    {
                        ortho = perp * rsqrt(perpLenSq);
                    }
                    else
                    {
                        float3 refAxis = abs(baseDirVS.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
                        ortho = normalize(cross(baseDirVS, refAxis));
                    }
                    result = normalize(baseDirVS * cos(ang) + ortho * sin(ang));
                }
            }
        }
    }
    return result;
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

float MCR_ShadowBlock(bool regular, MCRShadowRay r, MCRSurface s, MCRDepthInfo di, float t, bool fastMode, out bool valid)
{
    float3 clip = r.clip.origin + r.clip.dir * t;
    float2 samplePx = MCR_ClipXYWToEyePixel(clip, di) + r.pxCorrection;
    valid = clip.z >= 0.01 && MCR_InsideEye(samplePx, di);
    if(!valid) return 0.0;

    // Moved back by this pixel's own depth texture offset, so the receiver's own surface reads where it really is.
#if defined(LIL_HDRP)
    float sceneDepth = MCR_ReadDepth(samplePx, di) + r.depthBias;
#elif defined(SHADER_API_D3D11) && defined(LIL_BRP) && !defined(UNITY_SINGLE_PASS_STEREO)
    float2 sampleTexel;
    float sceneDepth;
    if(regular)
    {
        // Same address and depth as below, without the flip and the oblique projection terms.
        float2 uv = samplePx * di.invScreenSize;
        uint2 address = min((uint2)(uv * di.depthSize), (uint2)di.tHi);
        float raw = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, address).r;
        sceneDepth = any(uv >= 1.0) || abs(raw - MCR_EmptyRawDepth()) < 0.000001 ? 1e6 : lilLinearEyeDepth(raw);
        sampleTexel = (float2)address;
    }
    else
    {
        sampleTexel = MCR_WalkTexel(samplePx * di.invScreenSize, di);
        sceneDepth = MCR_ReadDepthTexelChecked(sampleTexel, samplePx, di, true);
    }
    sceneDepth += r.depthBias;
#else
    // Share the texel address between the direct read and the center rebuild below.
    float2 sampleTexel = MCR_WalkTexel(samplePx * di.invScreenSize, di);
    // valid already excludes negative pixels. Keep the exclusive upper UV limit and mirror correction.
    float sceneDepth = MCR_ReadDepthTexelChecked(sampleTexel, samplePx, di, true) + r.depthBias;
#endif
    // > 0: the depth texture has something in front of the ray point (clip.z = clip.w).
    float diff = clip.z - sceneDepth - _MCR_ShadowOffset.x;
    [branch]
    if(diff <= r.thickness * 0.5 || diff >= r.rejectDist) return 0.0;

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

    float h = smoothstep(r.thickness * 0.5, r.thickness * 0.5 + r.edge, diff);
    // Far in front = other player / object between camera and avatar -> not an occluder.
    h *= 1.0 - smoothstep(r.rejectDist * 0.7, r.rejectDist, diff);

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

// Weighted occlusion. Reject misses before evaluating the power falloff.
float MCR_RTWeightAt(bool regular, float3 clip, MCRSurface s, MCRDepthInfo di, MCRHitParams hp,
    float x, float k, float opacity, out bool onScreen)
{
    float2 px = MCR_ClipXYWToEyePixel(clip, di) + hp.pxFix;
    onScreen = clip.z > 0.01 && MCR_InsideEye(px, di);
    float weight = 0.0;
    if(onScreen)
    {
#if defined(LIL_HDRP)
        float sceneDepth = MCR_ReadDepth(px, di);
#elif defined(SHADER_API_D3D11) && defined(LIL_BRP) && !defined(UNITY_SINGLE_PASS_STEREO)
        // InsideEye accepts the far edge. Test the original UV even if Y was flipped for the load.
        float2 uv = px * di.invScreenSize;
        float2 address = uv;
        if(!regular && di.depthFlipY) address.y = saturate(1.0 - address.y);
        uint2 texel = min((uint2)(address * di.depthSize), (uint2)di.tHi);
        float raw = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, texel).r;
        float sceneDepth = any(uv >= 1.0) || abs(raw - MCR_EmptyRawDepth()) < 0.000001 ? 1e6 :
            (regular ? lilLinearEyeDepth(raw) : LIL_TO_LINEARDEPTH(raw, px));
#else
        // The texel is computed once: this read (at px) and the center rebuild below share it.
        float2 texel = MCR_WalkTexel(px * di.invScreenSize, di);
        // MCR_InsideEye guarantees px >= 0. Keep uv >= 1 since the far edge is inclusive.
        float sceneDepth = MCR_ReadDepthTexelChecked(texel, px, di, true);
#endif
        float gap = clip.z - sceneDepth - hp.bias;               // > 0: the point is hidden (clip.z = clip.w)
        if(!(gap <= 0.0 || gap >= hp.farLimit * 2.0))
        {
            float hit = smoothstep(0.0, hp.edge, gap);
            hit *= 1.0 - smoothstep(hp.thickness, hp.thickness * 2.0, gap) * MCR_OCC_BEHIND_REJECT;
            hit *= 1.0 - smoothstep(hp.farLimit, hp.farLimit * 2.0, gap);
            if(s.smoothing > 0.0)
            {
                // Rebuilt at the depth texel center, where the depth was stored (see MCR_DepthTexelCenter).
#if defined(LIL_HDRP)
                hit *= MCR_AboveSurface(MCR_ViewRay(MCR_DepthTexelCenter(px, di), di) * sceneDepth, s, hp.tolerance);
#else
                hit *= MCR_AboveSurface(MCR_ViewRay(MCR_DepthTexelToEyeCenter((float2)texel, di), di) * sceneDepth, s, hp.tolerance);
#endif
            }
            weight = hit * opacity * MCR_OccFalloff(x, k);
        }
    }
    return weight;
}

// Returns the sums of every ray this pixel marched: (occlusion sum, occluder distance sum, rays).
// The distance sum is weighted by occlusion.
#define MCR_OCC_MAX_RAYS 16
float3 MCR_RayKernel(bool regular, MCRSurface s, MCRDepthInfo di, float reach, int rays, int steps)
{
    float k = MCR_OccFocusPower();
    float3 noise = MCR_OccNoiseValues(MCR_AONoiseCS(s, di));

    // Soft: a hit lets part of the ray through (averages several steps, less noise). Softness 0: the first hit decides.
    // The partial opacity is per step, scaled so that the quality level (step count) does not change the level.
    float opacity = lerp(1.0, 1.0 - pow(0.45, 7.0 / (float)steps), saturate(_MCR_OccSoftness * 4.0));
    float sinMax = sin(radians(clamp(_MCR_OccAngle, 10.0, 90.0)));

    float3 axisA;
    float3 axisB;
    MCR_OrthoBasis(s.nView, axisA, axisB);
    float3 origin = s.positionVS + s.nView * (s.depth * 0.0004);
    // All rays share the projected sparse clip (x, y, w) origin and step denominator.
    float3 clipOrigin = MCR_ProjectPointXYW(origin);
    float invSteps = 1.0 / (float)steps;
    // One cosine-weighted elevation band per ray. Read the packed
    // permutations from the low nibble up, in order around the cone.
    // Separate outer rays instead of clustering them on one side.
    uint2 bands = rays == 16 ? uint2(0xB4C387F0u, 0x5A2D691Eu) : // 0 15 7 8 3 12 4 11 | 14 1 9 6 13 2 10 5
                  rays == 8  ? uint2(0x46152370u, 0u) :          // 0 7 3 2 5 1 6 4
                  rays == 6  ? uint2(0x00324051u, 0u) :          // 1 5 0 4 2 3
                  rays == 4  ? uint2(0x00003120u, 0u) :          // 0 2 1 3
                  rays == 3  ? uint2(0x00000021u, 0u) :          // 1 2 0
                               uint2(0x00000010u, 0u);           // 0 1
    float amount = saturate(_MCR_OccNoise);
    float invRays = rcp((float)max(rays, 1));
    float azimuthStep = MCR_TWO_PI * invRays;
    float bandScale = amount * invRays;
    // Jitter within the central quarter of each band. noise.z = (B - 0.25) * amount.
    float bandOffset = (0.4375 * amount + 0.25 * noise.z) * invRays;
    float rotation = noise.x * (float)rays;
    noise.y *= 0.625;
    MCRHitParams hp;
    hp.pxFix = s.centerCS - MCR_ViewToEyePixel(s.positionVS, di);
    hp.bias = 0.005 * reach;
    hp.thickness = max(_MCR_OccThickness, MCR_TINY);
    hp.edge = max(s.depth * 0.0003, hp.thickness * lerp(0.05, 0.35, saturate(_MCR_OccSoftness)));
    hp.farLimit = max(hp.thickness * 3.0, reach * 2.0);
    hp.tolerance = s.depth * 0.0004;

    float3 sums = float3(0.0, 0.0, 0.0);
    [loop]
    for(int n = 0; n < min(MCR_OCC_MAX_RAYS, rays); n++)
    {
        float ray = (float)n;
        // Keep the original deterministic pattern when Noise is zero.
        float band = (float)(((n < 8 ? bands.x : bands.y) >> (((uint)n & 7u) * 4u)) & 15u);
        float fixedU = frac(ray * MCR_GOLDEN_RATIO + 0.25);
        float u = fixedU * (1.0 - amount) + band * bandScale + bandOffset;
        float sinTheta = sqrt(u) * sinMax;
        float cosTheta = sqrt(max(1.0 - sinTheta * sinTheta, 0.0));
        float phi = (ray + rotation + 0.5) * azimuthStep;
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
        cr.dir = MCR_ProjectDirXYW(dir);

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
                float w = MCR_RTWeightAt(regular, cr.origin + cr.dir * dist, s, di, hp, x, k, opacity, onScreen);
                stop = stop || !onScreen || f >= 1.0;
                if(stop) w = 0.0;
                rayOcc += visible * w;
                rayDist += visible * w * x;
                visible *= 1.0 - w;
                stop = stop || visible < 0.02;
            }
            if(stop) break;
        }
        sums += float3(rayOcc, rayDist, 1.0);
    }
    return sums;
}

float3 MCR_RayMarchSums(MCRSurface s, MCRDepthInfo di, float reach, int rays, int steps)
{
    // Select once per projection. Mirrors and flipped targets keep the full depth conversion.
    float3 result;
#if defined(SHADER_API_D3D11) && defined(LIL_BRP) && !defined(UNITY_SINGLE_PASS_STEREO)
    [branch] if(!di.depthFlipY && LIL_MATRIX_P._m20 == 0.0 && LIL_MATRIX_P._m21 == 0.0)
        result = MCR_RayKernel(true, s, di, reach, rays, steps);
    else
#endif
        result = MCR_RayKernel(false, s, di, reach, rays, steps);
    return result;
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

// Set by the sync when Wide Amount is 0 and not animated (MacaronCore.Look.cs): the wide kernels take half of FXC's time.
#if defined(_MCR_GTAO_NO_WIDE)
    #define MCR_GTAO_WIDE_AMOUNT 0.0
#else
    #define MCR_GTAO_WIDE_AMOUNT _MCR_GTAOWideAmount
#endif
#define MCR_GTAO_MAX_SLICES 12
#define MCR_GTAO_MAX_STEPS 16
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

// Steps per side for quality 0..4 before the adaptive cap (_MCR_GTAOFullSteps: the earlier full count).
int MCR_GTAOBaseSteps(int q)
{
    if(q >= 4) return _MCR_GTAOFullSteps > 0.5 ? 16 : 12;
    if(_MCR_GTAOFullSteps > 0.5) return q == 0 ? 4 : (q == 1 ? 6 : (q == 2 ? 8 : 12));
    return q == 0 ? 3 : (q == 1 ? 4 : (q == 2 ? 6 : 8));
}

// Slices and steps per side for quality 0..4, lowered by the distance LOD and optional near-cap drop.
void MCR_GTAOBudget(float lodDepth, float reachPx, int qualityDrop, out int slices, out int steps)
{
    bool isPhoto = MCR_OccIsPhoto();
    int q = isPhoto ? 4 : max(0, MCR_OccQualityLevel() - MCR_DistanceLOD(lodDepth) - qualityDrop);
    slices = q == 0 ? 2 : (q == 1 ? 3 : (q == 2 ? 4 : (q == 3 ? 6 : 12)));
    // Steps per side: 3 / 4 / 6 / 8 / 12, or the earlier 4 / 6 / 8 / 12 / 16 with Full Steps. The grain comes from the
    // number of slices, and the per-pixel step jitter hides the coarser steps: about 1.3-1.5x faster, same grain.
    steps = MCR_GTAOBaseSteps(q);
    if(!isPhoto && MCR_OccAdaptive())
    {
        // A few pixels of Reach cannot hold more distinct steps than pixels.
        steps = min(steps, (int)clamp(ceil(reachPx * 0.75), 2.0, (float)MCR_GTAO_MAX_STEPS));
    }
}

#if MCR_VR_LEVELS
// VR step compensation of GTAO for the steps MCR_GTAOBudget returned (see MCR_VR_STEP_COMP).
float MCR_GTAOVRComp(float lodDepth, float reachPx, int qualityDrop, int steps)
{
    int q = MCR_OccLevelNoVR(lodDepth, qualityDrop);
    int refSteps = MCR_GTAOBaseSteps(q);     // same table as MCR_GTAOBudget
    if(q < 4 && MCR_OccAdaptive())
    {
        refSteps = min(refSteps, (int)clamp(ceil(reachPx * 0.75), 2.0, (float)MCR_GTAO_MAX_STEPS));
    }
    return MCR_VRStepComp(refSteps, steps);
}
#endif

// Specialize the two bands separately so the inner loop uses only squared spacing.
// False means the walk left this eye and the next band must not resume it.
bool MCR_GTAOTraceBand(bool skipFade, bool regular, MCRSurface s, MCRDepthInfo di, float3 origin, float2 stepPx, float3 viewDir,
    float reach, float lowCos, int count, bool wide, bool useOuterFade,
    float wideReach, float jitter, float focus, float decay, float edgeSoft, float reachLenPx,
    inout float horizonCos, inout float distOut, inout float occluderDepth)
{
    float thickness = max(_MCR_OccThickness, MCR_TINY);
    float farDist = max(_MCR_GTAODepthReach * reach / max(_MCR_GTAOReach, MCR_TINY), reach);
    float wideScale = reach / max(wideReach, reach);
    // At full wide strength the inner pass uses the outer fade. Keep the original
    // inner radius boundary for the tint transition, even when the weight extends beyond it.
    float innerFadeScale = !useOuterFade && MCR_GTAO_WIDE_AMOUNT >= 1.0 ? wideScale : 1.0;
    float invCount = rcp((float)max(count, 1));
    float wideAmount = saturate(MCR_GTAO_WIDE_AMOUNT);
    float wideTintWeight = smoothstep(0.0, 0.01, wideAmount);
    float wideRatio = wideReach / reach;
    float invReachLen = rcp(max(reachLenPx, 0.5));
    float maxInnerDistPx = max(1.0, invReachLen);
    float invFarDist = rcp(farDist);
    float invWideFarDist = rcp(max(wideReach, farDist));
    float invFalloffSpan = rcp(max(1.0 - lerp(0.9, 0.2, focus), 0.05));
    float invEdgeSoft = rcp(max(min(edgeSoft, 1.0), 0.001));
    float edgeGradPow = MCR_GTAO_GRADIENT_POWER * edgeSoft;
    bool inside = true;
    [loop]
    for(int i = 0; i < min(MCR_GTAO_MAX_STEPS, count); i++)
    {
        float t = saturate(((float)i + 0.5 + jitter) * invCount);
        float distPx = wide ? lerp(1.0, wideRatio, pow(t, 1.35)) : t * t;
        // Advance the inner samples by at least one pixel per step until the reach limit.
        // A subpixel inner band can still have a visible outer band.
        if(!wide) distPx = min(max(distPx, ((float)i + 1.0) * invReachLen), maxInnerDistPx);
        float2 px = s.centerCS + stepPx * distPx;
        if(!MCR_InsideEye(px, di)) { inside = false; break; }
        // GTAO walks outward. Load directly to avoid a loop-carried cache dependency.
#if defined(LIL_HDRP)
        px = MCR_DepthTexelCenter(px, di);
        float sceneDepth = MCR_ReadDepth(px, di);
#elif defined(SHADER_API_D3D11) && !defined(UNITY_SINGLE_PASS_STEREO)
        // MCR_InsideEye guarantees nonnegative coordinates. Clamp flipped Y against
        // rounding at the inclusive edge, then truncate directly to a depth address.
        float2 address = px * di.invScreenSize;
        if(!regular && di.depthFlipY) address.y = saturate(1.0 - address.y);
        uint2 texel = min((uint2)(address * di.depthSize), (uint2)di.tHi);
        // Reconstruct at the texel center even for oblique mirror projections.
        float2 center = ((float2)texel + 0.5) * di.invDepthSize;
        if(!regular && di.depthFlipY) center.y = 1.0 - center.y;
        px = center * di.screenSize;
        float raw = LIL_SAMPLE_SCREEN_CS(_CameraDepthTexture, texel).r;
#if defined(LIL_BRP)
        float sceneDepth = abs(raw - MCR_EmptyRawDepth()) < 0.000001 ? 1e6 :
            (regular ? lilLinearEyeDepth(raw) : LIL_TO_LINEARDEPTH(raw, px));
#else
        float sceneDepth = abs(raw - MCR_EmptyRawDepth()) < 0.000001 ? 1e6 : LIL_TO_LINEARDEPTH(raw, px);
#endif
#else
        // In double-wide stereo, a snapped center can cross the eye boundary.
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
        [branch] if(skipFade && sampleCos <= horizonCos && !(occluderDepth > 0.0 && sceneDepth > occluderDepth + thickness)) continue;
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
            // Without an outer fade a winning sample already has primaryFade > 0.
            bool primary = useOuterFade ? primaryFade > 0.0 : distPx < 1.0;
            distOut = primary ? tintDist : lerp(distOut, tintDist, wideTintWeight);
            occluderDepth = sceneDepth;
        }
        else if(occluderDepth > 0.0 && sceneDepth > occluderDepth + thickness)
        {
            // Behind a thin occluder: let the horizon sink back a little toward what this sample sees.
            horizonCos = lerp(horizonCos, max(candidate, lowCos), decay);
        }
    }
    return inside;
}

// The normal projection selects the fade once per material. Other projections
// share a dynamic path to avoid duplicating the oblique depth reconstruction.
#define MCR_BAND_INNER   0
#define MCR_BAND_BLEND   1
#define MCR_BAND_FULL    2
#define MCR_BAND_DYNAMIC 3

// cos of the highest occluder seen from this pixel along one screen direction.
//   lowCos : cos of the tangent plane in this slice (no occluder)
//   distOut: distance of the occluder that set the horizon, relative to Reach (for the near / far tint)
//   origin : this surface lifted by the depth precision, so the surface itself stays below the tangent plane
float MCR_GTAOHorizon(int bandMode, bool regular, MCRSurface s, MCRDepthInfo di, float3 origin, float2 stepPx, float3 viewDir, float reach, float lowCos,
    float reachLenPx, int steps, float wideSteps, float wideReach, float jitter, float focus, float decay, float edgeSoft, out float distOut)
{
    float horizonCos = lowCos;
    distOut = 0.0;
    float occluderDepth = -1.0;     // depth of the occluder that set the horizon (-1 = none yet)
    // Reach of this slice on screen (pixels). Every inner step moves at least one new pixel, so the inner band holds at
    // most that many steps: otherwise step i would be pushed out to i + 1 pixels, past Reach, and a small Reach could
    // never shade smaller than the step count in pixels.
    int inner = reachLenPx < 0.5 ? 0 : min(steps, (int)max(1.0, floor(reachLenPx)));
    // A single fade is enough at both endpoints. At full strength the outer
    // envelope dominates because its normalized radius never exceeds the inner one.
    float wideAmount = saturate(MCR_GTAO_WIDE_AMOUNT);
    bool inside;
    [branch]
    if(bandMode == MCR_BAND_BLEND || (bandMode == MCR_BAND_DYNAMIC && wideAmount > 0.0 && wideAmount < 1.0))
        inside = MCR_GTAOTraceBand(false, regular, s, di, origin, stepPx, viewDir, reach, lowCos, inner, false, true,
            wideReach, jitter, focus, decay, edgeSoft, reachLenPx, horizonCos, distOut, occluderDepth);
    else
        inside = MCR_GTAOTraceBand(bandMode == MCR_BAND_INNER, regular, s, di, origin, stepPx, viewDir, reach, lowCos, inner, false, false,
            wideReach, jitter, focus, decay, edgeSoft, reachLenPx, horizonCos, distOut, occluderDepth);
    [branch]
    if(bandMode != MCR_BAND_INNER && inside && wideSteps > 0.0)
    {
        float2 innerResult = float2(horizonCos, distOut);
        MCR_GTAOTraceBand(false, regular, s, di, origin, stepPx, viewDir, reach, lowCos, (int)wideSteps, true, true,
            wideReach, jitter, focus, decay, edgeSoft, reachLenPx, horizonCos, distOut, occluderDepth);
        if(horizonCos < innerResult.x)
        {
            horizonCos = innerResult.x;
            distOut = innerResult.y;
        }
    }
    return horizonCos;
}

// Returns (occlusion 0..1 after Amount / Contrast, mean occluder distance 0..1).
float2 MCR_GTAOKernel(int bandMode, bool regular, MCRSurface s, MCRDepthInfo di, float reach, float weight, int qualityDrop)
{
    float reachPx = reach * di.focalPx / max(s.viewDepth, 0.05);
    int slices;
    int steps;
    float lodDepth = MCR_SurfaceLODDepth(s);
    MCR_GTAOBudget(lodDepth, reachPx, qualityDrop, slices, steps);
    #if MCR_VR_LEVELS
        weight *= MCR_GTAOVRComp(lodDepth, reachPx, qualityDrop, steps);
    #endif

    // Both bands share zoom and the near cap. MCR_ScaledReach and the cap keep reach positive.
    // Do not clamp the scaled denominator to MCR_TINY here or in the trace: at narrow FOVs
    // that would shrink the outer band relative to the subpixel test in Macaron_Apply.
    float reachScale = reach / max(_MCR_GTAOReach, MCR_TINY);
    float wideReach = max(_MCR_GTAOWideReach * reachScale, reach);
    float wideSteps = 0.0;
    if(bandMode != MCR_BAND_INNER && MCR_GTAO_WIDE_AMOUNT > 0.0 && wideReach > reach * 1.05)
    {
        float wideRatioSpan = (wideReach - reach) / reach;
        wideSteps = clamp(ceil((float)steps * min(wideRatioSpan, 1.0)), 2.0, (float)max(steps, 4));
    }
    float occNoise = saturate(_MCR_OccNoise);
    // Keep the rotation centered on half a slice and decorrelate per-slice step jitter via golden ratio.
    // Zero noise still gives zero offsets. Limit radial jitter without changing the step count or its midpoint.
    float2 aoNoise = MCR_JitterNoise2(MCR_AONoiseCS(s, di), int2(0, 0));
    float sliceRotate = 0.5 * occNoise + (aoNoise.x * occNoise - 0.5 * occNoise) * 0.8;
    float rawNoiseY = aoNoise.y;
    float focus = saturate(_MCR_OccFocus);
    float extent = wideSteps > 0.0 ? wideReach / reach : 1.0;
    float decay = MCR_GTAO_THIN_RELAX;
    float edgeSoft = max(_MCR_GTAOSoftness, 0.0);

    float3 viewDir = -s.positionVS * rsqrt(max(dot(s.positionVS, s.positionVS), MCR_EPS));
    float3 origin = s.positionVS + s.nFacet * (0.0005 + s.depth * 0.0004);
    float visibility = 0.0;
    float openSum = 0.0;        // the same integral with only the floor horizons (fully open surface)
    float distSum = 0.0;
    float distWeight = 0.0;

    float sliceStep = MCR_PI / (float)slices;
    [loop]
    for(int slice = 0; slice < min(MCR_GTAO_MAX_SLICES, slices); slice++)
    {
        float phi = ((float)slice + sliceRotate) * sliceStep;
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
            continue;
        }

        // Run both directions through the same trace. Jitter and tint stay local to each side.
        float reachLenPx = length(stepPx); // identical for +stepPx and -stepPx
        float cos0 = lowCos0;
        float cos1 = lowCos1;
        float d0 = 0.0;
        float d1 = 0.0;
        float sideJitter = (frac(rawNoiseY + (float)slice * MCR_GOLDEN_RATIO) - 0.5) * (0.55 * occNoise);
        [loop]
        for(int side = 0; side < 2; side++)
        {
            float d;
            float h = MCR_GTAOHorizon(bandMode, regular, s, di, origin, side == 0 ? stepPx : -stepPx, viewDir, reach,
                side == 0 ? lowCos0 : lowCos1, reachLenPx, steps, wideSteps, wideReach,
                side == 0 ? sideJitter : -sideJitter, focus, decay, edgeSoft, d);
            if(side == 0) { cos0 = h; d0 = d; }
            else          { cos1 = h; d1 = d; }
        }

        // Horizon angles measured from the view direction, kept inside the hemisphere of the projected normal.
        float h0 = n + clamp(acos(clamp(cos0, -1.0, 1.0)) - n, -MCR_HALF_PI, MCR_HALF_PI);
        float h1 = n + clamp(-acos(clamp(cos1, -1.0, 1.0)) - n, -MCR_HALF_PI, MCR_HALF_PI);
        float arc = MCR_GTAOArc(h0, n, cosN, sinN) + MCR_GTAOArc(h1, n, cosN, sinN);
        // Weighted by the projected normal length (the cosine weight of the slice).
        visibility += projLen * arc;

        float sliceOcc = saturate(1.0 - arc / max(openArc, MCR_EPS));
        distSum += (d0 + d1) * 0.5 * sliceOcc;
        distWeight += sliceOcc;
    }

    float openVisibility = openSum > MCR_EPS ? saturate(visibility / openSum) : 1.0;
    float occ = 1.0 - pow(openVisibility, MCR_GTAO_POWER);
    // Remove the faint floor left by polygon edges (scaled with the power curve above).
    occ = max(occ - 0.025, 0.0) * (1.0 / 0.975) * weight;
    return float2(MCR_OccContrastMap(occ * max(_MCR_OccAmount, 0.0)), saturate(distSum / max(distWeight, MCR_EPS)));
}

float2 MCR_CalcGTAO(MCRSurface s, MCRDepthInfo di, float reach, float weight, int qualityDrop)
{
    float2 result;
#if defined(LIL_BRP) && defined(SHADER_API_D3D11) && !defined(UNITY_SINGLE_PASS_STEREO)
    // With Wide off, remove the outer walk. Partial and full Wide need different fades.
    // Positive Wide amounts still affect the inner fade even with zero wide steps.
    [branch] if(!di.depthFlipY && LIL_MATRIX_P._m20 == 0.0 && LIL_MATRIX_P._m21 == 0.0)
    {
        [branch] if(MCR_GTAO_WIDE_AMOUNT <= 0.0)
            result = MCR_GTAOKernel(MCR_BAND_INNER, true, s, di, reach, weight, qualityDrop);
        else if(MCR_GTAO_WIDE_AMOUNT < 1.0)
            result = MCR_GTAOKernel(MCR_BAND_BLEND, true, s, di, reach, weight, qualityDrop);
        else
            result = MCR_GTAOKernel(MCR_BAND_FULL, true, s, di, reach, weight, qualityDrop);
    }
    else
#endif
        result = MCR_GTAOKernel(MCR_BAND_DYNAMIC, false, s, di, reach, weight, qualityDrop);
    return result;
}

// Returns the cast shadow (0..1). backShade: side facing away from the fixed light (0..1).
float MCR_ContactShadowKernel(bool regular, MCRSurface s, MCRDepthInfo di, float centerScene, out float backShade)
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
    int quality = max(min(setting, 0), setting - MCR_DistanceLOD(MCR_SurfaceLODDepth(s)));
    int rayCount = max(quality, 0) + 1;                  // 1 / 1 / 2 / 3 / 4
    // A zero cone makes every ray identical, including the step jitter.
    if(_MCR_ShadowSoftness <= 0.0) rayCount = 1;
    // Lowest: 5 steps that never grow with the length, and fast hit-and-stop path.
    bool fastShadow = quality < 0;
    int baseSteps = quality >= 3 ? 24 : (quality == 2 ? 16 : (quality == 1 ? 12 : (quality == 0 ? 8 : 5)));
    int maxSteps = fastShadow ? baseSteps : baseSteps * 2;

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
    if(rayCount > 1) stepCount = max(4, (stepCount + 1) >> 1);   // stepCount > 0: a shift instead of a signed divide
    // Steps still longer than ~3 px: offset them per pixel so thin occluders do not repeat as layers.
    float stepPx = lengthPx / (float)stepCount;
    float jitterAmount = max(saturate(_MCR_ShadowJitter), saturate((stepPx - 3.0) / 6.0) * 0.6);
    float noise = MCR_JitterNoise(MCR_SurfaceNoiseCS(s), int2(32, 32));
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
            float h = MCR_ShadowBlock(regular, r, s, di, t, fastShadow, valid);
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
                    // This branch excludes fast shadows. An invalid midpoint always returns zero.
                    [loop]
                    for(int k = 0; k < 3; k++)
                    {
                        float mid = (lo + hi) * 0.5;
                        bool midValid;
                        if(MCR_ShadowBlock(regular, r, s, di, mid, false, midValid) > 0.5) hi = mid;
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

float MCR_CalcContactShadow(MCRSurface s, MCRDepthInfo di, float centerScene, out float backShade)
{
    // Select once per projection. Mirrors and flipped targets keep the full depth conversion.
    float result;
#if defined(SHADER_API_D3D11) && defined(LIL_BRP) && !defined(UNITY_SINGLE_PASS_STEREO)
    [branch] if(!di.depthFlipY && LIL_MATRIX_P._m20 == 0.0 && LIL_MATRIX_P._m21 == 0.0)
    {
        di.depthFlipY = false;      // known here: the texel center rebuild drops its flip too
        result = MCR_ContactShadowKernel(true, s, di, centerScene, backShade);
    }
    else
#endif
        result = MCR_ContactShadowKernel(false, s, di, centerScene, backShade);
    return result;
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

// Darkness (1 - luminance) of the default occlusion tint (0.37 gray): Albedo Tint is fully applied from here on.
#define MCR_TINT_REF_DARK 0.63

// Hue of the base color at luminance 1 (saturation raised), used to color the occlusion like light bounced
// inside a crease of the same material. Very dark colors smoothly relax to neutral white to avoid fluorescent noise.
float3 MCR_AlbedoChroma(float3 albedo)
{
    const float3 lumW = float3(0.2126, 0.7152, 0.0722);
    float lum = dot(max(albedo, 0.0), lumW);
    float3 c = max(lerp(lum.xxx, albedo, 1.6), 0.0);
    c /= max(dot(c, lumW), 0.02);
    return lerp(1.0.xxx, clamp(c, 0.0, 2.0), smoothstep(0.01, 0.08, lum));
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

// Offset Rim: the camera depth is read a fixed distance away toward the light; where the scene behind is much farther,
// this pixel is within that distance of an edge facing the light. One clean band of constant width (meters), 2 depth
// reads instead of a ring of 6. With a second light it stays one band: its direction turns from one light to the other
// around the shape, and its color is picked by the side the surface faces.
#if defined(_MCR_OFFSET_RIM_ON)
#define MCR_OFFSET_RIM_CAP_FRAC 0.03    // widest band, as a part of the screen height (camera close to the avatar)

// Part s (0..1) of the way from one direction to another along the great circle, as in MCR_ShadowLightDirView.
float3 MCR_SlerpDir(float3 a, float3 b, float s)
{
    float cosAng = clamp(dot(a, b), -1.0, 1.0);
    float3 ortho = b - a * cosAng;
    if(dot(ortho, ortho) < 1e-8)
    {
        if(cosAng > 0.0) return b;
        ortho = cross(a, abs(a.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0));     // opposite: any way round
    }
    float ang = acos(cosAng) * s;
    return normalize(a * cos(ang) + normalize(ortho) * sin(ang));
}

// Turns both lights toward the angles of a menu direction (yaw / pitch as in MCR_ShadowLightDirView). The second light
// turns with the main one like one rig, so the two colors keep their arrangement.
void MCR_OffsetRimTurn(float yawDeg, float pitchDeg, int space, bool locked, float s, bool dual, inout float3 mainVS, inout float3 secondVS)
{
    float sy, cy, sp, cp;
    sincos(radians(yawDeg), sy, cy);
    sincos(radians(clamp(pitchDeg, -89.0, 89.0)), sp, cp);
    float3 front = float3(sy * cp, sp, cy * cp);
    mainVS = MCR_SlerpDir(mainVS, MCR_LightDirViewLocked(front, space, locked), s);
    [branch]
    if(dual)
    {
        // The second light in the frame of the main one (front = the main light, right level, up), then in the new frame.
        float3 f = _MCR_OffsetRimDirection.xyz;
        f = dot(f, f) < MCR_EPS ? float3(0.0, 1.0, 0.0) : normalize(f);
        float flatLen = length(f.xz);
        float3 right = flatLen > 0.001 ? float3(f.z, 0.0, -f.x) / flatLen : float3(1.0, 0.0, 0.0);
        float3 d = _MCR_OffsetRimDirection2.xyz;
        d = float3(dot(d, right), dot(d, cross(f, right)), dot(d, f));
        right = float3(cy, 0.0, -sy);
        d = right * d.x + cross(front, right) * d.y + front * d.z;
        secondVS = MCR_SlerpDir(secondVS, MCR_LightDirViewLocked(d, space, locked), s);
    }
}

// Directions toward the two lights in view space: the material's own, turned by the light menu. Light Direction wins over
// Shadow Direction where both are in use, as this is light and not shadow.
void MCR_OffsetRimLights(bool dual, out float3 mainVS, out float3 secondVS)
{
    bool follow = _MCR_OffsetRimFollow > 0.5;
    bool locked = follow && MCR_ShadowLock() > 0.5;
    int space = (int)round(_MCR_OffsetRimSpace);
    mainVS = MCR_LightDirViewLocked(_MCR_OffsetRimDirection.xyz, space, locked);
    secondVS = MCR_LightDirViewLocked(_MCR_OffsetRimDirection2.xyz, space, locked);
    [branch]
    if(follow)
    {
        float s = saturate(_MCR_AdjShadowStrength);
        [branch]
        if(s > 0.0001)
        {
            bool worldAxes = space == 2 && abs(MCR_ShadowLock() - 1.0) > 0.5;     // as in MCR_ShadowLightDirView
            MCR_OffsetRimTurn(_MCR_AdjShadowYaw, _MCR_AdjShadowPitch, worldAxes ? 2 : 0, locked, s, dual, mainVS, secondVS);
        }
        s = saturate(_MCR_AdjLightStrength);
        [branch]
        if(s > 0.0001)
        {
            MCR_OffsetRimTurn(_MCR_AdjLightYaw, _MCR_AdjLightPitch, 0, false, s, dual, mainVS, secondVS);
        }
    }
}

// Where the avatar's body is around this mesh. _MCR_OffsetRimBody (MacaronCore, WriteAvatarBasis): x = 1 / body height,
// y = height of the mesh origin (0 floor .. 1 top). The object matrix of a skinned mesh carries no scale:
// _MCR_OffsetRimScale is the avatar scale there (build pass). Measured along the avatar's up axis from the mesh origin, so
// it stays on the body in every pose.
void MCR_OffsetRimBody(out float3 upWS, out float3 originWS, out float originHeight, out float bodyHeight)
{
    float2 body = _MCR_OffsetRimBody.x > 0.0 ? _MCR_OffsetRimBody.xy : float2(0.7, 0.55);
    upWS = mul((float3x3)LIL_MATRIX_M, _MCR_AvatarBasisY.xyz);
    float len = length(upWS);
    if(len < MCR_EPS) { upWS = float3(0.0, 1.0, 0.0); len = 1.0; }
    upWS /= len;
    originWS = float3(LIL_MATRIX_M._m03, LIL_MATRIX_M._m13, LIL_MATRIX_M._m23);
    originHeight = body.y;
    bodyHeight = len * max(_MCR_OffsetRimScale, 0.001) / body.x;
}

// Height gradient: 0 (no light) .. 1 (full light) along the height of the avatar.
float MCR_OffsetRimGradientAt(float3 positionWS)
{
    float3 upWS, originWS;
    float originHeight, bodyHeight;
    MCR_OffsetRimBody(upWS, originWS, originHeight, bodyHeight);
    float height = originHeight + dot(positionWS - originWS, upWS) / bodyHeight;
    float low = _MCR_OffsetRimGradientRange.x;
    float t = smoothstep(low, max(_MCR_OffsetRimGradientRange.y, low + 0.001), height);
    return _MCR_OffsetRimGradient > 1.5 ? t : 1.0 - t;
}

// Two colors: which side of the avatar a point is on (-0.8 second light .. 0.8 main light). Added to the side its surface
// faces, it keeps surfaces that face neither light (the top of an arm between two side lights) in one color.
float MCR_OffsetRimBodySide(float3 positionWS, float3 apartVS)
{
    float3 upWS, originWS;
    float originHeight, bodyHeight;
    MCR_OffsetRimBody(upWS, originWS, originHeight, bodyHeight);
    float3 centerWS = originWS + upWS * ((0.5 - originHeight) * bodyHeight);
    float q = dot(mul((float3x3)LIL_MATRIX_V, positionWS - centerWS), apartVS) / bodyHeight;
    return 0.8 * q / (abs(q) + 0.1);
}

float2 MCR_ProjectedDir(float2 xy)
{
    float2 dir = float2(xy.x * LIL_MATRIX_P._m00, xy.y * LIL_MATRIX_P._m11);
    #if UNITY_UV_STARTS_AT_TOP
        dir.y = -dir.y;
    #endif
    return dir * rsqrt(max(dot(dir, dir), MCR_TINY));
}

// Pixel direction toward a light. A light (almost) straight behind or in front of the subject has no direction on screen:
// each side then lights up along its own normal (outward).
float2 MCR_OffsetRimScreenDir(float3 lightVS, float2 outward)
{
    return lerp(outward, MCR_ProjectedDir(lightVS.xy), smoothstep(0.05, 0.25, length(lightVS.xy)));
}

float MCR_CalcOffsetRim(MCRSurface s, MCRDepthInfo di, float2 dir, float facing)
{
    float len2 = dot(dir, dir);
    if(facing <= MCR_EPS || len2 <= MCR_EPS) return 0.0;       // turned away from the light: no depth read
    dir *= rsqrt(len2);

    float width = max(_MCR_OffsetRimWidth, 0.0) * 0.01;
    float widthPx = min(width * di.focalPx / max(s.viewDepth, 0.05), di.screenSize.y * MCR_OFFSET_RIM_CAP_FRAC);
    float strength = facing * MCR_SubPixelFade(widthPx);
    if(strength <= MCR_EPS) return 0.0;

    // The second read is at least one pixel closer: it anti-aliases the inner border, and widens it with Softness.
    float soft = saturate(_MCR_OffsetRimSoftness);
    float2 farPx = s.centerCS + dir * widthPx;
    float2 nearPx = s.centerCS + dir * (widthPx * (1.0 - max(soft * 0.5, saturate(1.0 / widthPx))));
    float2 behind = float2(
        MCR_InsideEye(farPx, di) ? MCR_ReadDepth(farPx, di) - s.depth : 0.0,
        MCR_InsideEye(nearPx, di) ? MCR_ReadDepth(nearPx, di) - s.depth : 0.0);
    float threshold = max(_MCR_OffsetRimThreshold, 0.001) + width + s.viewDepth * 0.002;
    float2 hit = smoothstep(threshold, threshold * 1.5, behind);

    float3 V = -s.positionVS * rsqrt(max(dot(s.positionVS, s.positionVS), MCR_EPS));
    float grazing = 1.0 - saturate(dot(s.nView, V));
    return 0.5 * (hit.x + hit.y) * strength * lerp(1.0, smoothstep(0.0, 0.85, grazing), soft);
}

// Light added by the rim; amount = its strength without the color.
float3 MCR_OffsetRimLight(MCRSurface s, MCRDepthInfo di, float3 positionWS, bool dual, out float amount)
{
    float3 mainVS, secondVS;
    MCR_OffsetRimLights(dual, mainVS, secondVS);
    float2 outward = MCR_ProjectedDir(s.nView.xy);
    float2 dir = MCR_OffsetRimScreenDir(mainVS, outward);
    float ndl = dot(s.nView, mainVS);
    float facing = smoothstep(-0.15, 0.35, ndl);
    float3 color = _MCR_OffsetRimColor.rgb * (_MCR_OffsetRimIntensity * saturate(_MCR_OffsetRimColor.a));
    [branch]
    if(dual)
    {
        float ndl2 = dot(s.nView, secondVS);
        float side = ndl - ndl2;                            // > 0: faces the main light more
        float t = smoothstep(-0.5, 0.5, side);
        float between = 4.0 * t * (1.0 - t);                // 1 where the two colors meet
        // Between the lights the band follows the outline and keeps its strength, so the colors meet instead of thinning out.
        dir = lerp(MCR_OffsetRimScreenDir(secondVS, outward), dir, t) + outward * between;
        float nearest = max(ndl, ndl2);
        facing = lerp(smoothstep(-0.15, 0.35, nearest), smoothstep(-0.35, 0.0, nearest), between);
        // Border: a blend over a part of the outline, or a line. The line is about one pixel wide on a shape of 8 cm radius.
        float3 apart = mainVS - secondVS;
        float border = _MCR_OffsetRimBlend > 0.5 ? _MCR_OffsetRimBlendWidth : 0.0;
        border = max(border, clamp(length(apart) * s.viewDepth / (0.08 * max(di.focalPx, 1.0)), 0.002, 0.1));
        float3 color2 = _MCR_OffsetRimColor2.rgb * (_MCR_OffsetRimIntensity2 * saturate(_MCR_OffsetRimColor2.a));
        color = lerp(color2, color, smoothstep(-border, border, side + MCR_OffsetRimBodySide(positionWS, apart)));
    }
    amount = MCR_CalcOffsetRim(s, di, dir, facing);
    return color * amount;
}
#define MCR_RIM_ALBEDO_TINT _MCR_OffsetRimAlbedoTint
#else
#define MCR_RIM_ALBEDO_TINT _MCR_DepthRimAlbedoTint
#endif

//------------------------------------------------------------------------------------------------------------------------------
// Uzumore: when a camera goes inside the mesh (a face buried in hair or a chest, a hand through the head), the surface it
// went through is pushed back in front of that camera, so the viewer sees the surface instead of the inside of the mesh.
// Same idea as UzumoreShader by sigmal00 (MIT); this implementation is Macaron's own:
//   - Move along each eye's forward axis. A coarse triangle can straddle the end of compression while a finer
//     surface underneath has vertices entirely inside it. Rasterization then interpolates different depths even
//     when the vertex mapping is monotone. Keep the near region affine and ease out later for inner layers.
//   - The band starts past lilToon's Clipping Canceller range (near x 1.01), which would otherwise snap any vertex in
//     (0, near x 1.01) to z_ndc = 0.999 and draw it over pushed surfaces. Vertices beyond Reach stay untouched behind
//     the camera so far walls never cover the view and never enter the Clipping Canceller range.
//   - Back Side Reject is evaluated per draw from camera forward vs. _MCR_AvatarBasisZ (uniform across the mesh, so it
//     never tears side-facing geometry).
//   - Preserve ordinary depth testing and Early-Z. This cannot resolve arbitrary intersecting surfaces or
//     translucent layers without depth writes.
//   - Outline passes drop every vertex closer than joinEnd + outline margin (regardless of normal direction, including
//     Cull Front back-facing triangles) so extruded outlines never float across the near plane.
//   - Local Only (mcr_local_only.hlsl): other players' clients never push anything back.
//   - Own view: _MCR_UzuIsLocal is 1 only on the wearer's client, set by an IsLocal layer of the Macaron Light Adjuster.
//     Unless "In Own View" (_MCR_UzuSelf) is on, nothing is pushed for the wearer's own camera (no neck in the bottom of
//     the view when looking down). Without the Light Adjuster the property stays 0 and every camera is handled alike.
//   - Only the color passes are changed (see MCR_UZU_COMPILED): shadow maps, the camera depth texture, the lilMCR PCSS
//     pass, orthographic cameras (World Shadow capture, UI) and mirrors keep the real mesh.
//   - Fragments close to the camera are darkened by Brightness and Macaron's occlusion / contact shadow fades out there
//     (per-pixel view depth, see Macaron_UzumoreFS).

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

// Width of the landing band, scaled with the camera near plane (0.0016 m at near=0.01, 0.008 m at near=0.05, cap 0.012 m)
// so depth separation stays far above Z-buffer precision while unpushed geometry past landNear shifts minimally.
float MCR_UzuBandWidth()
{
    return min(_ProjectionParams.y * 0.16, 0.012);
}

// Effective Layer Offset inside the band: keeps the 1 : 1.5 : 2 ratio (Outer/Middle/Inner) at small near planes and
// clamps strictly below half the band so bandNear < bandEnd always holds.
float MCR_UzuBiasEff(float bandWidth)
{
    float scale = bandWidth < 0.008 ? bandWidth / 0.008 : 1.0;
    return min(max(_MCR_UzuBias, 0.0) * 0.5 * scale, bandWidth * 0.45);
}

float MCR_UzuMaxShoulder(float reach)
{
    return min(0.032, reach * 0.25);
}

// Half-width of the quadratic join to untouched geometry. The converter's 1 / 1.5 / 2 mm offsets
// give outer / clothing / body joins of 0 / 16 / 32 mm. Cap artist overrides and short reaches.
float MCR_UzuShoulder(float reach)
{
    return saturate(_MCR_UzuBias * 1000.0 - 1.0) * MCR_UzuMaxShoulder(reach);
}

float3 MCR_UzuCamForwardWS()
{
    float3 forward = -LIL_MATRIX_V._m20_m21_m22;
    return forward * rsqrt(max(dot(forward, forward), MCR_EPS));
}

// Uniform per-draw Back Side Reject factor (never varies per vertex, avoiding mesh tearing and depth inversion).
float MCR_UzuBackWeight(float3 forward)
{
    float3 frontOS = _MCR_AvatarBasisZ.xyz;
    float frontLen2 = dot(frontOS, frontOS);
    if(frontLen2 <= MCR_EPS || _MCR_UzuBackReject <= 0.0) return 1.0;
    float3 frontWS = mul((float3x3)LIL_MATRIX_M, frontOS);
    float fwsLen2 = dot(frontWS, frontWS);
    if(fwsLen2 <= MCR_EPS) return 1.0;
    frontWS *= rsqrt(fwsLen2);
    // > 0 when viewer stands behind the avatar looking in the same direction the avatar faces.
    float behind = smoothstep(0.2, 0.7, dot(forward, frontWS));
    return 1.0 - behind * saturate(_MCR_UzuBackReject);
}

void Macaron_UzumoreOS(float2 uvMain, inout float4 positionOS)
{
#if MCR_UZU_COMPILED
    [branch]
    if(!MCR_UzuActive()) return;

    float3 forward = MCR_UzuCamForwardWS();
    float reach = max(_MCR_UzuAmount, 0.0) * MCR_UzuBackWeight(forward);
    [branch]
    if(reach <= MCR_TINY) return;

    float3 positionWS = lilTransformOStoWS(positionOS.xyz);
    // View depth (= SV_Position.w) along the camera's forward axis (per eye in VR).
    float depth = -mul(LIL_MATRIX_V, float4(positionWS, 1.0)).z;

    float landNear = MCR_UzuLandNear();
    float bandWidth = MCR_UzuBandWidth();
    float bandEnd = landNear + bandWidth;
    float guard = min(0.010, reach * 0.1);
    float shoulder = MCR_UzuShoulder(reach);
    float joinEnd = bandEnd + guard + 2.0 * shoulder;

#if defined(_MCR_MASKS_ON) || defined(LIL_LITE) || defined(LIL_PASS_FORWARDADD) || defined(LIL_OUTLINE)
    // Mask (main UV, like every Macaron mask). Not read when its amount is 0 (uniform).
    // Binary threshold avoids partial-reach depth inversion along soft mask edges.
    if(_MCR_UzuMaskAmount > 0.0)
    {
        float maskVal = MCR_MaskFactor(LIL_SAMPLE_2D_LOD(_MCR_UzuMask, lil_sampler_linear_repeat, uvMain, 0).r, _MCR_UzuMaskAmount);
        if(maskVal < 0.5) return;
    }
#endif

#if defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER)
    // Outline runs AFTER this hook (extruding along outline normal and pulling toward the camera by _OutlineZBias)
    // and uses Cull Front (back-facing triangles seen from inside). Drop every vertex close enough to intrude on the
    // band regardless of normal direction so no outline band or polygon floats in front of the pushed surface.
    #if (!defined(LIL_MULTI) || defined(LIL_MULTI_INPUTS_OUTLINE)) && !defined(LIL_FUR) && !defined(LIL_REFRACTION) && !defined(LIL_GEM)
        float sx2 = dot(LIL_MATRIX_M._m00_m10_m20, LIL_MATRIX_M._m00_m10_m20);
        float sy2 = dot(LIL_MATRIX_M._m01_m11_m21, LIL_MATRIX_M._m01_m11_m21);
        float sz2 = dot(LIL_MATRIX_M._m02_m12_m22, LIL_MATRIX_M._m02_m12_m22);
        float objScale = sqrt(max(max(sx2, sy2), sz2));
        float outlineMargin = (max(_OutlineWidth, 0.0) * 0.01 + max(_OutlineZBias, 0.0)) * objScale + 0.002;
    #else
        float outlineMargin = 0.01;
    #endif
    if(depth < joinEnd + outlineMargin)
    {
        // NaN removes every triangle that uses this vertex.
        positionOS = asfloat(0x7fc00000u).xxxx;
    }
    return;
#endif

    [branch]
    if(depth >= joinEnd) return;

    // Extending the front of the curve must not make a wall behind the observer enter Reach.
    float need = bandEnd - depth;
    float span = max(reach, bandWidth + 0.001);
    if(need > span)
    {
        // Beyond Reach: leave vertices behind the camera alone so far walls never cover the view and never get moved
        // into (0, near * 1.01). Still rescue vertices sitting in front of the camera inside Clipping Canceller's zone.
        if(!(depth > 0.0 && depth < _ProjectionParams.y * 1.015)) return;
    }

    // For x <= 0 the displacement is linear in depth. For 0 < x < 2h the quadratic
    // (2h-x)^2/(4h) matches both value and slope at either end. h=0 uses the linear part only.
    float x = -(need + guard);
    float slope = (span - bandWidth + MCR_UzuBiasEff(bandWidth)) / (span + guard + shoulder);
    float u = max(x, 0.0);
    float move = (shoulder - x + u * u / max(4.0 * shoulder, 1e-7)) * slope;
    move = max(move, landNear - depth);
    // Beyond the clothing layer the join extends farther into view. Using only the outer band as
    // the projection distance magnifies the moving lining past folds already at rest. Account for
    // the extra join length only as the vertex leaves the camera's immediate vicinity. Keep the
    // original projection behind the camera and through the guard on both sides of its front edge.
    // The outer and middle presets have no extension. Retain the short near-plane zoom cap.
    float3 lateral = (positionWS - _WorldSpaceCameraPos) - forward * depth;
    float innerExtension = max(0.0, min(depth - 2.0 * guard, 2.0 * shoulder - MCR_UzuMaxShoulder(reach)));
    float zoom = min(move, shoulder) / max(bandEnd + innerExtension, 0.5 * shoulder);
    positionOS.xyz = lilTransformWStoOS(positionWS + forward * move + lateral * zoom);
#endif
}

// Per-pixel, by the view depth only (smooth on screen: anything per vertex or per triangle showed the mesh as steps):
//   Darkening: full on the band right past the near plane, fading out over 2 cm behind it (Brightness).
//   Occlusion: the camera depth texture holds the real mesh, not the pushed one, so Macaron's occlusion / contact shadow
//   is faded out from the band to 5 cm behind it.
// A surface that close to the camera without being pushed is darkened the same way, like being buried in it.
// Note: intentionally no clip()/discard here so Opaque ForwardBase/ForwardAdd shaders keep hardware Early-Z / Hi-Z.
#define MCR_UZU_DARK_RANGE 0.02
#define MCR_UZU_OCC_RANGE 0.05
void Macaron_UzumoreFS(inout lilFragData fd)
{
#if MCR_UZU_COMPILED && !defined(LIL_OUTLINE)
    mcrUzuFade = 0.0;
    [branch]
    if(!MCR_UzuActive()) return;
    float reach = max(_MCR_UzuAmount, 0.0) * MCR_UzuBackWeight(MCR_UzuCamForwardWS());
    [branch]
    if(reach <= MCR_TINY) return;
    float bandEnd = MCR_UzuLandNear() + MCR_UzuBandWidth() + min(0.010, reach * 0.1) + MCR_UzuShoulder(reach);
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

static float3 mcrSpecData = 0.0; // state 1: start color, state 2: max(end - start, 0)
static int mcrSpecState = 0;     // 0 not reached, 1 inside, 2 done

void Macaron_MarkSpecStart(inout lilFragData fd)
{
#if !defined(_MCR_NO_DEPTH_FX) && !defined(LIL_LITE) && !defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_META)
    if(mcrSpecState == 0)
    {
        mcrSpecData = fd.col.rgb;
        mcrSpecState = 1;
    }
#endif
}

void Macaron_MarkSpecEnd(inout lilFragData fd)
{
#if !defined(_MCR_NO_DEPTH_FX) && !defined(LIL_LITE) && !defined(LIL_OUTLINE) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_META)
    if(mcrSpecState == 1)
    {
        mcrSpecData = max(fd.col.rgb - mcrSpecData, 0.0);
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

    // Detail at 0 (only the coat, sheer or highlight is wanted): the slopes and the cavity are multiplied by 0 below, so
    // only the color variation still needs a read.
    bool useRelief = !emptyNormalMap && _MCR_SkinDetail > 0.0;
    float4 wide = float4(0.5, 0.5, 0.0, 0.5);
    if((useRelief && _MCR_SkinWide > 0.0) || (_MCR_SkinMottle > 0.0 && !isCustomNormal))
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
    if(useRelief)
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
    float3 anisoB = cross(Nd, anisoT);
    if(brdf.tangentShift > 0.0)
    {
        float3 strandAxis = aniso <= 0.0 ? anisoB : anisoT;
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
// Fine derivatives need SM5 on D3D11. Lower targets (including BRP Lite)
// keep the independent per-pixel AO result.
#if defined(SHADER_API_D3D11) && SHADER_TARGET >= 45 && (!defined(LIL_RENDER) || LIL_RENDER != 2) && !defined(_MCR_NO_DEPTH_FX) && !defined(LIL_OUTLINE) && !defined(LIL_FUR) && !defined(LIL_MULTI) && !defined(LIL_GEM) && !defined(LIL_REFRACTION) && !defined(LIL_FAKESHADOW) && !defined(LIL_PASS_SHADOWCASTER) && !defined(LIL_PASS_META) && !defined(LIL_PASS_DEPTHONLY) && !defined(LIL_PASS_DEPTHNORMALS) && !defined(LIL_PASS_MOTIONVECTORS) && !defined(LIL_PASS_FORWARDADD)
    #define MCR_FILTER_AO 1
// Work on the two axial differences directly. No diagonal or second derivative.
// The center keeps at least 65% of its own AO. Invalid partners get zero weight.
float MCR_FilterAO(float2 pixel, MCRSurface s, float centerDepth, bool eligible, float occ)
{
    bool valid = eligible;
    float z = valid ? min(s.depth, centerDepth) : -1.0;
    float2 dz = abs(float2(ddx_fine(z), ddy_fine(z)));
    float3 nx = ddx_fine(s.nView);
    float3 ny = ddy_fine(s.nView);
    float2 dn = float2(dot(nx, nx), dot(ny, ny));
    float2 w = saturate(1.0 - dz * rcp(max(0.002, 0.01 * s.depth)) - 5.0 * dn);
    float2 signXY = 1.0 - 2.0 * (float2)((uint2)pixel & 1u);
    float2 delta = float2(ddx_fine(occ), ddy_fine(occ));
    return valid ? occ + dot(signXY * w, delta) * (0.175 * saturate(_MCR_OccNoise)) : occ;
}
#else
    #define MCR_FILTER_AO 0
#endif

// Entry point (called from BEFORE_FOG, see custom.hlsl)

#if defined(_MCR_HALFTONE_ON) || defined(_MCR_DROPLET_ON)
static bool mcrHidden = false;      // something closer will be drawn over this pixel (Macaron_LookFS skips it)
#endif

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
    bool useShadow = amount > 0.0 && _MCR_ShadowEnable > 0.5 && _MCR_ShadowIntensity > 0.0;
#if defined(_MCR_OFFSET_RIM_ON)
    // Offset Rim replaces the depth rim: only one of the two is ever compiled.
    bool useRim2 = _MCR_OffsetRimDual > 0.5 && _MCR_OffsetRimIntensity2 > 0.0;
    bool useRim = amount > 0.0 && _MCR_DepthRimEnable > 0.5 && (_MCR_OffsetRimIntensity > 0.0 || useRim2);
#else
    bool useRim = amount > 0.0 && _MCR_DepthRimEnable > 0.5 && _MCR_DepthRimIntensity > 0.0;
#endif
    [branch]
    if(!(useOcc || useShadow || useRim)) return;
#if !MCR_OCC_SPECIALIZED
    int method = (int)round(_MCR_OccMethod);   // 0 SSAO, 1 Ray March, 2 GTAO, 3 Soft SSAO
#endif

#if MCR_FILTER_AO
    bool filterAO = useOcc && _MCR_OccNoise > 0.001 && !MCR_OccIsPhoto();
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
#if MCR_FILTER_AO
    // Inactive lanes only stay past this point when filterAO needs quad reconvergence.
    [branch]
    if(!filterAO && !(useOcc || useShadow || useRim)) return;
    bool computedAO = false;
#else
    [branch]
    if(!(useOcc || useShadow || useRim)) return;
#endif

    float occ = 0.0;
    float occDistance = 0.0;     // 0 = near tint, 1 = far tint
    float castShadow = 0.0;
    float backShade = 0.0;
    float visibleFactor = 1.0;

    //--------------------------------------------------------------------------------------------------------------------------
    // 1. Per-pixel setup (cheap): depth texture info, surface, Alpha Aware, Ray March reach / weight / budget.
    // Deferred inside the active branch so far/masked lanes skip resinfo (GetDimensions) even when reconverging for filterAO.
    // No depth texture -> effect off (no fake darkening that could turn the avatar black).
    MCRDepthInfo di = (MCRDepthInfo)0;
    bool active = false;
    MCRSurface s = (MCRSurface)0;
    bool covered = true;
    float centerScene = 1e6;
    [branch]
    if(useOcc || useShadow || useRim)
    {
        di = MCR_GetDepthInfo();
        active = di.present;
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
                #if defined(_MCR_HALFTONE_ON) || defined(_MCR_DROPLET_ON)
                mcrHidden = covered;
                #endif
            #endif
        }
    }

#if MCR_HAS_RAY
    [branch]
    if(active && useOcc && !covered
    #if !MCR_OCC_SPECIALIZED
        && method == 1
    #endif
    )
    {
        float reachFull = MCR_OccReachMeters();
        float reach = MCR_OccCapReach(reachFull, s.viewDepth, di);
        float rayWeight = MCR_SubPixelFade(reach * di.focalPx / s.viewDepth) * occMask;
        [branch]
        if(rayWeight > 0.0)
        {
            float reachPx = reach * di.focalPx / max(s.viewDepth, 0.05);
            // A reach shrunk by the near cap drops one quality level: the effect is large and soft there.
            int qualityDrop = reach < reachFull * 0.9 ? 1 : 0;
            int rays;
            int steps;
            float lodDepth = MCR_SurfaceLODDepth(s);
            MCR_OccBudget(lodDepth, reachPx, qualityDrop, rays, steps);
            float rayVRComp = 1.0;
            #if MCR_VR_LEVELS
                rayVRComp = MCR_OccVRComp(lodDepth, reachPx, qualityDrop, steps);
            #endif
            float2 r = MCR_RayFinalize(MCR_RayMarchSums(s, di, reach, rays, steps), rayWeight * rayVRComp);
            occ = r.x;
            occDistance = r.y;
#if MCR_FILTER_AO
            computedAO = true;
#endif
        }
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
#if MCR_FILTER_AO
        computedAO = true;
#endif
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
#if MCR_FILTER_AO
        computedAO = true;
#endif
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
        if(MCR_GTAO_WIDE_AMOUNT > 0.0 && wideRatio > 1.05)
            pixelFade = max(pixelFade, saturate(MCR_GTAO_WIDE_AMOUNT) * MCR_SubPixelFade(reachPx * wideRatio));
        float gtaoWeight = pixelFade * occMask;
        [branch]
        if(gtaoWeight > 0.0)
        {
            int gtaoQualityDrop = gtaoReach < gtaoReachFull * 0.9 ? 1 : 0;
            float2 g = MCR_CalcGTAO(s, di, gtaoReach, gtaoWeight, gtaoQualityDrop);
            occ = g.x;
            occDistance = g.y;
#if MCR_FILTER_AO
            computedAO = true;
#endif
        }
    }
#endif

#if MCR_FILTER_AO
    [branch]
    if(filterAO)
    {
        bool eligible = computedAO && occMask >= 0.999;
    #if defined(LIL_RENDER) && LIL_RENDER == 1
        eligible = eligible && fd.col.a >= _Cutoff;
    #endif
        occ = MCR_FilterAO(fd.positionCS.xy, s, centerScene, eligible, occ);
    }
    [branch]
    if(!(useOcc || useShadow || useRim)) return;
#endif

    [branch]
    if(active && useShadow && !covered)
    {
        castShadow = MCR_CalcContactShadow(s, di, centerScene, backShade);
    }

    float depthRim = 0.0;
#if defined(_MCR_OFFSET_RIM_ON)
    float3 offsetRim = 0.0;
#endif
    [branch]
    if(active && useRim && !covered)
    {
    #if defined(_MCR_OFFSET_RIM_ON)
        float rimAmount = rimMask;
        if(_MCR_OffsetRimGradient > 0.5) rimAmount *= MCR_OffsetRimGradientAt(fd.positionWS);
        [branch]
        if(rimAmount > MCR_EPS)
        {
            offsetRim = MCR_OffsetRimLight(s, di, fd.positionWS, useRim2, depthRim) * rimAmount;
            depthRim *= rimAmount;
        }
    #else
        depthRim = MCR_CalcDepthRim(s, di, rimMask);
    #endif
    }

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
    bool needAlbedoChroma = chromaWeight > 0.0 || shadowAlbedoTint > 0.0 || (useRim && depthRim > 0.0 && MCR_RIM_ALBEDO_TINT > 0.0);
    float3 albedoChroma = needAlbedoChroma ? MCR_AlbedoChroma(fd.albedo) : 1.0.xxx;
    tint.rgb = min(chromaWeight > 0.0 ? tint.rgb * lerp(1.0.xxx, albedoChroma, chromaWeight) : tint.rgb, 1.0);
    if(shadowAlbedoTint > 0.0)
    {
        float shadowDark = saturate((1.0 - dot(shadowTint, float3(0.2126, 0.7152, 0.0722))) / MCR_TINT_REF_DARK);
        shadowTint = min(shadowTint * lerp(1.0.xxx, albedoChroma, shadowAlbedoTint * shadowDark), 1.0);
    }
    occ *= weight;
    shadow *= weight;
    if(occ > 0.001 || shadow > 0.001)
    {
        float2 dp = floor(MCR_SurfaceNoiseCS(s));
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
    if(mcrSpecState != 0 && reflectionAmount > 0.0)
    {
        float3 spec = mcrSpecState == 2 ? mcrSpecData : max(baseCol - mcrSpecData, 0.0);
        float3 darken = col / max(baseCol, 0.0001.xxx);
        col = max(col - spec * darken * reflectionAmount, 0.0);
    }
    // Floor Brightness: never darker than this fraction of the original color (after every darkening step).
    col = max(col, baseCol * saturate(_MCR_FloorBrightness));

    // Depth-Rim Light: applied after darkening & floor clamp so silhouette separation stays crisp.
    if(useRim && depthRim > 0.0)
    {
    #if defined(_MCR_OFFSET_RIM_ON)
        col += offsetRim * lerp(1.0.xxx, albedoChroma, saturate(MCR_RIM_ALBEDO_TINT)) * weight;
    #else
        float3 rimCol = lerp(_MCR_DepthRimColor.rgb, albedoChroma * _MCR_DepthRimColor.rgb, saturate(_MCR_DepthRimAlbedoTint));
        col += rimCol * (saturate(_MCR_DepthRimColor.a) * depthRim * weight);
    #endif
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
        // Avatar space as in MCR_LightDirViewLocked: x = right seen from the front, y = up, z = toward the front.
        float strength = saturate(_MCR_AdjLightStrength);
        [branch]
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
void Macaron_IndentNormalFS(inout lilFragData fd, float4 indentPosHand, float3 indentSmoothWS)
{
    if(Macaron_IsWorldCapture())
    {
        mcrIndentCachedFS = float3(0.0, 0.0, 0.0);
        mcrIndentHasCachedFS = true;
        return;
    }
    MCR_IndentEvalFS_Full(fd, indentPosHand, indentSmoothWS);
}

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

    float pressFactor = 0.0;
    float slopeFactor = 0.0;
    float shadowFactor = 0.0;
    if(mcrIndentHasCachedFS)
    {
        pressFactor = mcrIndentCachedFS.x;
        slopeFactor = mcrIndentCachedFS.y;
        shadowFactor = mcrIndentCachedFS.z;
    }
    else
    {
        int count = MCR_IndentTargetCount();
        [branch]
        if(MCR_INDENT_NO_CONTACT(count)) return;

        int vertexHand = (indentPosHand.w > 0.5) ? 1 : ((indentPosHand.w < -0.5) ? -1 : 0);
        MCR_INDENT_SHARE_FS(indentPosHand.w)
        float sLen2 = dot(indentSmoothWS, indentSmoothWS);
        float oLen2 = dot(fd.origN, fd.origN);
        float3 fallbackN = oLen2 > 1e-12 ? fd.origN * rsqrt(oLen2) : float3(0.0, 1.0, 0.0);
        float3 smoothWS = sLen2 > 1e-12 ? indentSmoothWS * rsqrt(sLen2) : fallbackN;
        MCR_IndentEvalFS(indentPosHand.xyz, smoothWS, vertexHand, fd.uvMain, pressFactor, slopeFactor, shadowFactor);
    }

    [branch]
    if(pressFactor <= 0.0001 && shadowFactor <= 0.0001) return;

    float shAmt = saturate(
        pow(max(shadowFactor, 0.0), max(MCR_INDENT_SHADOW_FALLOFF, 0.3))
        * MCR_INDENT_SHADOW_STRENGTH);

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
    float tintStr = MCR_INDENT_TINT_STRENGTH;
    if(tintStr > 0.0001 && pressFactor > 0.0001)
    {
        float falloffExp = 1.0 / max(_MCR_IndentTintFalloff, 0.25);
        float tTint = saturate(pow(saturate(pressFactor), falloffExp) * tintStr);
        float3 tintCol = saturate(MCR_INDENT_TINT.rgb);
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
    float creaseStr = MCR_INDENT_CREASE_STRENGTH;
    if(creaseStr > 0.0001 && pressFactor > 0.0001)
    {
        float cAmt = saturate((0.65 * pressFactor + 0.35 * slopeFactor) * creaseStr);
        float3 creaseTint = MCR_IndentHarmonizeColor(saturate(MCR_INDENT_CREASE.rgb), albedoChroma, albedoTint);
        col *= lerp(1.0.xxx, creaseTint, cAmt);
    }

    // 3. Soft proximity hand shadow
    if(shAmt > 0.0001)
    {
        float3 shadowTint = MCR_IndentHarmonizeColor(saturate(MCR_INDENT_SHADOW.rgb), albedoChroma, albedoTint);
        col *= lerp(1.0.xxx, shadowTint, shAmt);
    }

    fd.col.rgb = max(col, baseCol * saturate(_MCR_FloorBrightness));
#endif
}
#else
#define Macaron_IndentNormalFS(fd, p, n)
#define Macaron_IndentFS(fd, p, n)
#endif

//------------------------------------------------------------------------------------------------------------------------------
// Halftone and water droplets ("Other" section), after every light and shadow of the forward pass and before GT7.
// The same materials as GT7: opaque, cutout and regular transparent (with their outline / tessellation versions).

#if defined(_MCR_HALFTONE_ON) || defined(_MCR_DROPLET_ON)
#include "mcr_look.hlsl"
#define MCR_LOOK_LUM float3(0.2126, 0.7152, 0.0722)

#if defined(_MCR_DROPLET_ON)
// What the world looks like in this direction: the reflection probe around the avatar, or the skybox where there is none.
// Read with a sampler lilToon already has. A world without any reflection gets a plain sky-to-ground ramp of the light, and
// half of that is the least there is: many worlds have a black probe, and the drops would get black rims there.
float3 MCR_WorldReflection(float3 dir, float3 positionWS, float lod, float3 light)
{
    float3 plain = light * lerp(0.15, 0.8, smoothstep(-0.4, 0.6, dir.y));
    float3 col = plain;
#if defined(LIL_BRP)
    [branch]
    if(unity_SpecCube0_HDR.x > 0.0)
    {
        float3 d0 = dir;
        #if defined(UNITY_SPECCUBE_BOX_PROJECTION)
            [branch] if(unity_SpecCube0_ProbePosition.w > 0.0) d0 = BoxProjectedCubemapDirection(dir, positionWS, unity_SpecCube0_ProbePosition, unity_SpecCube0_BoxMin, unity_SpecCube0_BoxMax);
        #endif
        col = DecodeHDR(LIL_SAMPLE_CUBE_LOD(unity_SpecCube0, lil_sampler_linear_repeat, d0, lod), unity_SpecCube0_HDR);
        #if defined(UNITY_SPECCUBE_BLENDING)
            [branch]
            if(unity_SpecCube0_BoxMin.w < 0.99999)
            {
                float3 d1 = dir;
                #if defined(UNITY_SPECCUBE_BOX_PROJECTION)
                    [branch] if(unity_SpecCube1_ProbePosition.w > 0.0) d1 = BoxProjectedCubemapDirection(dir, positionWS, unity_SpecCube1_ProbePosition, unity_SpecCube1_BoxMin, unity_SpecCube1_BoxMax);
                #endif
                col = lerp(DecodeHDR(LIL_SAMPLE_CUBE_LOD(unity_SpecCube1, lil_sampler_linear_repeat, d1, lod), unity_SpecCube1_HDR), col, unity_SpecCube0_BoxMin.w);
            }
        #endif
        col = max(col, plain * 0.5);
    }
#endif
    return col;
}
#endif

#if defined(_MCR_HALFTONE_ON)
// How deep this pixel lies in lilToon's first shade: 0 at its edge, 1 opposite the light. The shade itself is mostly a
// hard step (fd.shadowmix), so the value before the step is built again from the same inputs as in lilGetShading:
// normal strength, face SDF, received shadow and the shadow border mask.
float Macaron_ShadeDepth(lilFragData fd)
{
#if defined(LIL_FEATURE_SHADOW) && !defined(LIL_LITE) && !defined(LIL_GEM)
    float3 N = fd.N;
    #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
        N = lerp(fd.origN, fd.N, _ShadowNormalStrength);
    #endif
    float ln = saturate(dot(fd.L, N) * 0.5 + 0.5);
    #if defined(LIL_FEATURE_ShadowStrengthMask)
        [branch]
        if(_ShadowMaskType == 2)
        {
            float4 sdfMask = LIL_SAMPLE_2D_GRAD(_ShadowStrengthMask, lil_sampler_linear_repeat, fd.uvMain, max(fd.ddxMain, _ShadowStrengthMaskLOD), max(fd.ddyMain, _ShadowStrengthMaskLOD));
            float3 faceR = mul((float3x3)LIL_MATRIX_M, float3(-1.0, 0.0, 0.0));
            float3 faceF = mul((float3x3)LIL_MATRIX_M, float3(0.0, 0.0, 1.0)) * float3(1.0, _ShadowFlatBlur, 1.0);
            float3 faceL = fd.L * float3(1.0, _ShadowFlatBlur, 1.0);
            float sdf = dot(fd.L.xz, faceR.xz) < 0.0 ? sdfMask.g : sdfMask.r;
            float lnSDF = dot(faceL, faceF) * rsqrt(max(dot(faceL, faceL) * dot(faceF, faceF), 1e-8));
            ln = lerp(saturate(lnSDF * 0.5 + sdf * 0.5 + 0.25), ln, sdfMask.b);
        }
    #endif
    #if (defined(LIL_USE_SHADOW) || defined(LIL_LIGHTMODE_SHADOWMASK)) && defined(LIL_FEATURE_RECEIVE_SHADOW)
        ln *= lerp(1.0, saturate(fd.attenuation + distance(fd.L, fd.origL)), _ShadowReceive);
    #endif
    #if defined(LIL_FEATURE_ShadowBorderMask)
        float ao = LIL_SAMPLE_2D_GRAD(_ShadowBorderMask, lil_sampler_linear_repeat, fd.uvMain, max(fd.ddxMain, _ShadowBorderMaskLOD), max(fd.ddyMain, _ShadowBorderMaskLOD)).r;
        ln *= saturate(ao * _ShadowAOShift.x + _ShadowAOShift.y);
    #endif
    ln *= fd.facing < 0.0 ? 1.0 - _BackfaceForceShadow : 1.0;
    return 1.0 - saturate(ln / max(_ShadowBorder + _ShadowBlur * 0.5, 0.01));
#else
    return 1.0;
#endif
}
#endif

void Macaron_LookFS(inout lilFragData fd)
{
    // Uniform per draw: the derivatives and the mask read below stay valid.
    if(!(_MCR_Active > 0.5 && MCR_MenuActive() && Macaron_LocalVisible())) return;
    if(Macaron_IsWorldCapture()) return;

    // uv0 has no tiling, scroll or rotation of the main texture: the pattern does not move with an animated texture.
    float3 dpx = ddx(fd.positionWS);
    float3 dpy = ddy(fd.positionWS);
    float2 dux = ddx(fd.uv0);
    float2 duy = ddy(fd.uv0);
    float amount = saturate(_MCR_Amount) * MCR_FadeOut(fd.positionCS.w);
    #if defined(LIL_RENDER) && LIL_RENDER == 2
        float alpha = saturate(fd.col.a);       // the transparent forward output is already multiplied by it
    #else
        const float alpha = 1.0;
    #endif

#if defined(_MCR_DROPLET_ON)
    float dropMask = 1.0;
    #if defined(_MCR_MASKS_ON)
    if(_MCR_DropletMaskAmount > 0.0)
        dropMask = MCR_MaskFactor(LIL_SAMPLE_2D(_MCR_DropletMask, lil_sampler_linear_repeat, fd.uvMain).r, _MCR_DropletMaskAmount);
    #endif
#endif
    [branch]
    if(amount * alpha <= 0.0 || mcrHidden) return;
#if defined(_MCR_DROPLET_ON)
    float meter = MCR_LookMeter(dpx, dpy, dux, duy);
#endif

#if defined(_MCR_HALFTONE_ON)
    [branch]
    if(_MCR_HalftoneEnable > 0.5)
    {
        float3 lit = fd.albedo * fd.lightColor * alpha;
        // Darkness of this pixel compared with the fully lit surface: lilToon's own shadow, and whatever lilMCR added
        // (occlusion, contact shadow). A ratio, so it does not depend on the brightness of the world.
        float ratio = dot(fd.col.rgb, MCR_LOOK_LUM) / max(dot(lit, MCR_LOOK_LUM), 1e-4);
        float dark = saturate((1.0 - saturate(fd.shadowmix)) * 0.62 + saturate(1.0 - ratio));
        float flatten = saturate(_MCR_HalftoneFlat);
        float paper = 0.92;
        [branch]
        if(_MCR_HalftoneLess + _MCR_HalftoneSoft > 0.0 && dark > 0.0)
        {
            // Shade of lilToon: from its edge inward. Everything else (occlusion, contact shadow) has its own soft edge
            // and only gets lighter with Less Shadow.
            float left = lerp(1.0 - _MCR_HalftoneLess, MCR_ToneFade(Macaron_ShadeDepth(fd), _MCR_HalftoneLess, _MCR_HalftoneSoft), saturate(4.0 - 4.0 * fd.shadowmix));
            dark *= left;
            flatten = lerp(1.0, flatten, left);     // the plain shade below the dots goes with them
            paper = lerp(1.0, paper, left);
        }
        float3 col = lerp(fd.col.rgb, max(fd.col.rgb, lit * paper), flatten * amount);
        float ink = smoothstep(0.03, 0.15, dark) * saturate(_MCR_HalftoneStrength) * saturate(_MCR_HalftoneColor.a) * amount;
        [branch]
        if(ink > 0.0)
        {
            int kind = (int)round(_MCR_HalftoneKind);
            float density = clamp(_MCR_HalftoneDensity, 0.25, 4.0);
            float cell = max(_MCR_HalftoneSize, 0.02) * 0.01 / density;
            float tonePixel;
            float2 tonePos;
            float toneMeter = cell;
            [branch]
            if(_MCR_HalftoneUV > 0.5)
            {
                tonePos = fd.uv0;
                tonePixel = max(length(dux), length(duy));
                toneMeter = MCR_LookMeter(dpx, dpy, dux, duy);
            }
            else
            {
                tonePos = MCR_ToneView(fd.positionWS, LIL_MATRIX_M._m03_m13_m23, dpx, dpy, _VRChatMirrorMode, _VRChatMirrorCameraPos, tonePixel) / cell;
                tonePixel /= cell;
            }
            ink *= MCR_Halftone(kind, tonePos, radians(_MCR_HalftoneAngle), toneMeter, cell, MCR_ToneShade(kind, dark, density), tonePixel);
            col *= lerp(1.0.xxx, _MCR_HalftoneColor.rgb, ink);
        }
        fd.col.rgb = col;
    }
#endif

#if defined(_MCR_DROPLET_ON)
    // A drop smaller than about a pixel would only flicker.
    float size = max(_MCR_DropletSize, 0.05) * 0.01;
    float pixel = max(max(length(dpx), length(dpy)), 1e-6);
    float wet = dropMask * amount * smoothstep(1.0, 3.0, size / pixel);
    [branch]
    if(_MCR_DropletEnable > 0.5 && wet > 0.0)
    {
        float3 N = MCR_SafeNormalize(fd.facing < 0.0 ? -fd.origN : fd.origN, fd.N);
        float4 drop = float4(0.0, 0.0, 0.0, 0.0);
        [branch]
        if(_MCR_DropletBeads > 0.0)
        {
            drop = MCR_DropBeads(fd.uv0, dpx, dpy, dux, duy, meter, size, clamp(_MCR_DropletBeads, 0.0, 2.0), pixel);
        }
        [branch]
        if(_MCR_DropletFlow > 0.0)
        {
            // World down decides where drops run. Position from the object's origin and side axis from the avatar, so walking
            // or turning does not slide them over the body.
            // The side axis is dropped for the front one only while the avatar lies on its side.
            float3x3 toWorld = (float3x3)LIL_MATRIX_M;
            float2 axis = float2(dot(toWorld[0], _MCR_AvatarBasisX.xyz), dot(toWorld[2], _MCR_AvatarBasisX.xyz));
            float2 front = float2(dot(toWorld[0], _MCR_AvatarBasisZ.xyz), dot(toWorld[2], _MCR_AvatarBasisZ.xyz));
            float axisLen2 = dot(axis, axis);
            float frontLen2 = dot(front, front);
            if(axisLen2 < frontLen2 * 0.1) { axis = front; axisLen2 = frontLen2; }
            axis = axisLen2 > 1e-10 ? axis * rsqrt(axisLen2) : float2(1.0, 0.0);
            float4 flow = MCR_DropFlow(fd.positionWS - LIL_MATRIX_M._m03_m13_m23, N, axis,
                size, clamp(_MCR_DropletFlow, 0.0, 2.0), LIL_TIME * max(_MCR_DropletSpeed, 0.0) * 0.01, pixel);
            if(flow.w > drop.w) drop = flow;
        }
        float cover = drop.w * wet;
        [branch]
        if(cover > 0.0)
        {
            // Clear water, nothing of its own color. The surface below shows through, a little deeper in color because it is
            // wet. The drop is a small lens: next to its rim it gathers the light on the side away from the light source and
            // leaves the near side dark; the middle stays clear. On top of it the water mirrors the world: weakly from the
            // front, strongly at the steep rim (a dome that meets the surface at about 75 degrees).
            float slope2 = saturate(dot(drop.xyz, drop.xyz));
            float3 dropN = MCR_SafeNormalize(N * sqrt(1.07 - slope2) + drop.xyz, N);
            float nv = saturate(dot(dropN, fd.V));
            float lit = lerp(0.35, 1.0, saturate(fd.shadowmix));
            float gather = -dot(drop.xyz, fd.L);
            gather *= abs(gather) * 0.85;
            float peak = max(max(fd.col.r, fd.col.g), max(fd.col.b, 1e-4));
            float3 below = fd.col.rgb * lerp(1.0.xxx, fd.col.rgb / peak, 0.35);
            below *= (1.0 + gather * lit) * (1.0 - 0.4 * slope2 * slope2 * slope2);

            float footprint = pixel / (size * 0.3);                 // pixel in radii of a usual drop
            float fresnel = 0.04 + 0.96 * pow(1.0 - nv, 5.0);
            float mirror = min(fresnel * max(_MCR_DropletReflect, 0.0), 0.7);
            float3 world = MCR_WorldReflection(reflect(-fd.V, dropN), fd.positionWS, clamp(log2(64.0 * footprint), 0.0, 6.0), fd.lightColor);

            // The light source itself: small and sharp, as wide as a pixel at least.
            float3 H = MCR_SafeNormalize(fd.L + fd.V, fd.V);
            float power = clamp(1.5 / (footprint * footprint), 40.0, 700.0);
            float spec = pow(saturate(dot(dropN, H)), power) * lerp(0.8, 3.0, saturate(power / 700.0)) * lit * max(_MCR_DropletShine, 0.0);

            fd.col.rgb = lerp(fd.col.rgb, lerp(below, world * alpha, mirror) + fd.lightColor * (spec * alpha), cover);
        }
    }
#endif
}
#else
#define Macaron_LookFS(fd)
#endif

// PC forward base only. No extra texture binding, framebuffer copy, or pass.
#if defined(LIL_BRP) && defined(SHADER_API_D3D11) && !defined(UNITY_COLORSPACE_GAMMA) && defined(LIL_PASS_FORWARD) && !defined(LIL_PASS_FORWARDADD) && !defined(LIL_OUTLINE) && !defined(LIL_ONEPASS_OUTLINE) && !defined(LIL_FUR) && !defined(LIL_GEM) && !defined(LIL_REFRACTION) && !defined(LIL_FAKESHADOW) && !defined(LIL_LITE) && !defined(LIL_MULTI) && defined(LIL_RENDER) && LIL_RENDER <= 2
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
