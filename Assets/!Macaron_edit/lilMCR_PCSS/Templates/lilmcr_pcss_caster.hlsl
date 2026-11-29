#ifndef LMP_CASTER_INCLUDED
#define LMP_CASTER_INCLUDED
#include "lilmcr_pcss_depth_math.hlsl"
// Included after lilToon's pipeline macros, before the shadow vertex entry point.
// Wrap the standard bias result, preserving alpha clipping, geometry and world-space data.
#if defined(LIL_BRP) && defined(UNITY_PASS_SHADOWCASTER) && !defined(SHADOWS_CUBE)
TEXTURE2D(_lilMCRPCSS_CasterMask);

bool LMP_IsPcssLightProjection()
{
    if(_lilMCRPCSS_Enable < 0.5 || _lilMCRPCSS_Projection.x <= 0.0) return false;
    float4 signature = _lilMCRPCSS_Projection;
    float focal = abs(UNITY_MATRIX_P._m11);
    // Reject orthographic, oblique and non-square camera projections.
    return abs(UNITY_MATRIX_P._m33) < 0.000001
        && abs(UNITY_MATRIX_P._m02) + abs(UNITY_MATRIX_P._m12) < 0.000001
        && abs(abs(UNITY_MATRIX_P._m00) - focal) < signature.y
        && abs(focal - signature.x) < signature.y;
}

bool LMP_MatchesCasterProjection()
{
    return LMP_DepthEnabled() && LMP_IsPcssLightProjection();
}

void LMP_CasterMask(float2 uv)
{
    if(_lilMCRPCSS_CasterMaskAmount > 0.0 && LMP_IsPcssLightProjection())
    {
        float mask = LIL_SAMPLE_2D(_lilMCRPCSS_CasterMask, lil_sampler_linear_repeat, uv).r;
        clip(lerp(1.0, mask, saturate(_lilMCRPCSS_CasterMaskAmount)) - 0.5);
    }
}

#undef BEFORE_UNPACK_V2F
#define BEFORE_UNPACK_V2F LIL_UNPACK_TEXCOORD0(input,fd); Macaron_CasterMask(Macaron_MainUV(fd.uv0)); LMP_CasterMask(Macaron_MainUV(fd.uv0));

#if defined(LIL_RENDER) && LIL_RENDER == 2
void LMP_TransparentDither(inout float alpha, float2 posCS)
{
    if(!LMP_IsPcssLightProjection()) return;
    clip(alpha - _Cutoff);
    uint2 p = (uint2)floor(posCS) & 7u;
    uint d = p.x ^ p.y;
    uint b = ((d & 1u) << 5) | ((p.y & 1u) << 4)
           | ((d & 2u) << 2) | ((p.y & 2u) << 1)
           | ((d & 4u) >> 1) | ((p.y & 4u) >> 2);
    clip(alpha - ((float)b + 0.5) * 0.015625);
    alpha = 1.0;
}
#undef BEFORE_DITHER
#if defined(MCR_HAS_TRANS_DEPTH_DITHER)
    #define BEFORE_DITHER Macaron_TransparentDepthDither(fd.col.a, input.positionCS.xy); LMP_TransparentDither(fd.col.a, input.positionCS.xy);
#else
    #define BEFORE_DITHER LMP_TransparentDither(fd.col.a, input.positionCS.xy);
#endif
#endif

float4 LMP_ShadowBiasAndPack(float4 clipPosition)
{
    clipPosition = UnityApplyLinearShadowBias(clipPosition);
    if(LMP_MatchesCasterProjection())
    {
        // Preserve vertices outside the original depth interval: do not pull clipped
        // geometry into the frustum. x, y and w are never modified.
        float nearClip = UNITY_NEAR_CLIP_VALUE * clipPosition.w;
#if defined(UNITY_REVERSED_Z)
        bool inside = clipPosition.z >= 0.0 && clipPosition.z <= nearClip;
#else
        bool inside = clipPosition.z >= nearClip && clipPosition.z <= clipPosition.w;
#endif
        if(inside && clipPosition.w > 0.0)
        {
            float A = UNITY_MATRIX_P._m22 / UNITY_MATRIX_P._m32;
            float B = UNITY_MATRIX_P._m23;
            float nearZ = UNITY_NEAR_CLIP_VALUE;
#if defined(UNITY_REVERSED_Z)
            float farZ = 0.0;
#else
            float farZ = 1.0;
#endif
            float2 stored=LMP_StoredProjection(A,B,nearZ,farZ);
            clipPosition.z=stored.x*clipPosition.w+stored.y;
        }
    }
    return clipPosition;
}
// Function body above resolves Unity's original function before this macro is defined.
#define UnityApplyLinearShadowBias(position) LMP_ShadowBiasAndPack(position)
#endif
#endif
