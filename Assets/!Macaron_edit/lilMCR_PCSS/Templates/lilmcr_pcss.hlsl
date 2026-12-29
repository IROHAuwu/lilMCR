#ifndef LILMCR_PCSS_INCLUDED
#define LILMCR_PCSS_INCLUDED
//------------------------------------------------------------------------------------------------------------------------------
// lilMCR PCSS - soft cast shadows from a dedicated spot light, as an extra multiply pass on top of an unmodified Macaron.
//
// Used only by the pass "LILMCR_PCSS_SHADOW" (Templates/lilmcr_pcss_pass.lilblock), which the add-on's generator inserts
// into copies of Macaron's shaders (lilCustomShaderDatas.lilblock: InsertPassPost / InsertUsePassPost). Macaron's own
// source files are untouched; generated ShadowCaster passes also receive the optional depth-packing hook.
//
//   - LightMode ForwardAdd, Blend DstColor Zero (multiply): it only darkens what Macaron already drew, so the shadow
//     follows any world's lighting, and when the light is missing (VRChat Safety, Shadows off) nothing changes.
//   - Backlight Transmission (optional) changes the destination factor from Zero to SrcAlpha: dst * (rgb + a), at most
//     twice as bright. Alpha is 0 everywhere else, which equals Zero.
//   - It draws only for this avatar's dedicated light; for every other light the vertex shader collapses the mesh
//     (no pixels, almost no cost).
//   - Independent of lilToon's "ForwardAdd shadows" setting (own multi_compile_fwdadd_fullshadows).
//
// Dedicated light check (per-draw values, done in the vertex shader):
//   1. brightest channel of _LightColor0 <= _lilMCRPCSS_MaxLevel (the light is black),
//   2. the light's cookie carries the lilMCR signature and this avatar's light ID (_lilMCRPCSS_LightId),
//   3. the light is within _lilMCRPCSS_Reach meters of this renderer's object origin.
//
// Shadow: blocker search + variable-size filter (PCSS, Fernando 2005); a dense texel-integrated filter as the smallest kernel.
//------------------------------------------------------------------------------------------------------------------------------

#include "lilmcr_pcss_depth.hlsl"
#include "lilmcr_pcss_depth_math.hlsl"
#if defined(LMP_WORLD_CAPTURE)
    #include "mcr_world_capture_match.hlsl"
#endif
#if defined(LMP_LOCAL_ONLY)
    #include "mcr_local_only.hlsl"
#endif
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE)
    #include "mcr_indent.hlsl"
#endif
// _lilMCRPCSS_* are declared by lilToon (LIL_CUSTOM_PROPERTIES <- LMP_PCSS_PROPERTIES, lilmcr_pcss_depth.hlsl).
// Fragment-only variants: in buffers of their own, never in $Globals (reason: see Offset Rim in lilMCR/custom.hlsl).
#if defined(_LMP_PATTERN_ON)
CBUFFER_START(LMPPattern)
    float _lilMCRPCSS_Pattern;
    float _lilMCRPCSS_PatternKind;
    float _lilMCRPCSS_PatternDensity;
    float _lilMCRPCSS_PatternStrength;
    float _lilMCRPCSS_PatternSize;
    float _lilMCRPCSS_PatternAngle;
    float4 _lilMCRPCSS_PatternOffset;
    float4 _lilMCRPCSS_PatternScroll;
    float _lilMCRPCSS_PatternArea;
CBUFFER_END
#endif
#if defined(_LMP_TRANS_ON)
CBUFFER_START(LMPTransmission)
    float _lilMCRPCSS_Trans;
    float4 _lilMCRPCSS_TransColor;
    float _lilMCRPCSS_TransStrength;
    float _lilMCRPCSS_TransDepth;
    float _lilMCRPCSS_TransMaskAmount;
CBUFFER_END
#endif
#if defined(_LMP_HALFTONE_ON)
CBUFFER_START(LMPHalftone)
    float _lilMCRPCSS_Halftone;
CBUFFER_END
#endif

#define LMP_EPS                 0.000001
#define LMP_TINY                0.0001
#define LMP_MAX_UV              0.12

// On/off: the material is set up (_lilMCRPCSS_Enable, written by Setup), and Macaron's master switch and menu switch
// are on and Local Only allows it here (LMP_MASTER_SWITCH / LMP_MENU_SWITCH / LMP_LOCAL_ONLY, defined by the generator when Macaron has those properties).
float LMP_Weight()
{
    float on = _lilMCRPCSS_Enable;
#if defined(LMP_MASTER_SWITCH)
    on = min(on, LMP_MASTER_SWITCH);
#endif
#if defined(LMP_MENU_SWITCH)
    on = min(on, LMP_MENU_SWITCH);
#endif
#if defined(LMP_LOCAL_ONLY)
    // Macaron's Local Only: no shadow on another player's client.
    if(!Macaron_LocalVisible()) on = 0.0;
#endif
    return on > 0.5 ? saturate(_lilMCRPCSS_Strength) : 0.0;
}

#if defined(SPOT) && defined(SHADOWS_DEPTH) && defined(SHADOWS_NATIVE)
    #define LMP_ACTIVE

// Cookie of the dedicated light (must match LilMCRPcssSetup.cs): 32x32, 4x4 texel blocks in the four corners.
//   bottom-left = signature 0.25, bottom-right / top-left / top-right = ID digits d (0..7) stored as (d + 0.5) / 8.
#define LMP_UV_SIG              float2(0.0625, 0.0625)
#define LMP_UV_D2               float2(0.9375, 0.0625)
#define LMP_UV_D1               float2(0.0625, 0.9375)
#define LMP_UV_D0               float2(0.9375, 0.9375)
#define LMP_SIGNATURE           0.25
#define LMP_SIG_TOL             0.04
#define LMP_DIGIT_TOL           0.3

float LMP_IGN(float2 coord)
{
    coord = floor(coord);
    return frac(52.9829189 * frac(dot(coord, float2(0.06711056, 0.00583715))));
}

// Screen pixel of the fragment being shaded, set by the pass before LMP_ShadowAmount. The jitter is keyed to it, not to
// the shadow-map texel: close up one texel covers several screen pixels, and texel-keyed noise grew into texel-sized grain.
static float2 lmpScreenPx = float2(0.0, 0.0);

// In VR stereo, project the right eye's surface point into the left eye's screen pixels so both eyes share the same
// blue-noise jitter on PCSS penumbrae instead of seeing uncorrelated per-eye grain.
float2 LMP_StereoNoisePixel(float2 positionCS, float3 positionWS)
{
#if defined(USING_STEREO_MATRICES)
    if(unity_StereoEyeIndex != 0)
    {
        float4 clipL = mul(unity_StereoMatrixVP[0], float4(positionWS, 1.0));
        if(clipL.w > LMP_TINY)
        {
            float2 ndc = clipL.xy / clipL.w;
            #if UNITY_UV_STARTS_AT_TOP
                ndc.y = -ndc.y;
            #endif
            return (ndc * 0.5 + 0.5) * max(_ScreenParams.xy, float2(1.0, 1.0));
        }
    }
#endif
    return positionCS;
}

// Per-pixel jitter 0..1. Blue noise set on the material by lilMCR (shifted off the occlusion's lookup): the blocker
// search reads R, the filter G, so the two rotations are independent. Gradient noise without it (shifted offset for the filter).
float LMP_Jitter(float2 coord, bool filterStage)
{
    coord = floor(coord);
    float result;
#if defined(SHADER_API_D3D11)
    [branch]
    if(_MCR_BlueNoiseReady > 0.5)
    {
        float2 bn = _MCR_BlueNoise.Load(int3((int2(coord) + int2(16, 48)) & 63, 0)).rg;
        result = filterStage ? bn.y : bn.x;
    }
    else
#endif
    {
        result = LMP_IGN(filterStage ? coord + float2(17.0, 31.0) : coord);
    }
    return result;
}

// One ID digit of the cookie; -100 when the texel is not on a digit level.
float LMP_Digit(float2 uv)
{
    float v = tex2Dlod(_LightTexture0, float4(uv, 0.0, 0.0)).w * 8.0 - 0.5;
    float d = round(v);
    return abs(v - d) < LMP_DIGIT_TOL ? d : -100.0;
}

bool LMP_IsKeyLight()
{
    if(LMP_Weight() <= 0.0) return false;

    float level = max(_LightColor0.r, max(_LightColor0.g, _LightColor0.b));
    if(level > _lilMCRPCSS_MaxLevel) return false;

    // Reject distant lights before the four vertex-stage cookie reads; scale Reach upward for scaled avatars while
    // flooring at 1.0 so existing materials on sub-meshes with scale < 1 remain valid.
    float3 origin = float3(LIL_MATRIX_M._m03, LIL_MATRIX_M._m13, LIL_MATRIX_M._m23);
    float3 toLight = _WorldSpaceLightPos0.xyz - origin;
    float scaleSq = max(dot(LIL_MATRIX_M._m00_m10_m20, LIL_MATRIX_M._m00_m10_m20), 1.0);
    if(dot(toLight, toLight) > _lilMCRPCSS_Reach * _lilMCRPCSS_Reach * scaleSq) return false;

    float sig = tex2Dlod(_LightTexture0, float4(LMP_UV_SIG, 0.0, 0.0)).w;
    if(abs(sig - LMP_SIGNATURE) > LMP_SIG_TOL) return false;

    float id = LMP_Digit(LMP_UV_D2) * 64.0 + LMP_Digit(LMP_UV_D1) * 8.0 + LMP_Digit(LMP_UV_D0);
    if(abs(id - _lilMCRPCSS_LightId) > 0.5) return false;

    return true;
}

// Linear form of the spot shadow projection, read from the matrix rows:
//   depth = A + B / w, w = proportional to the distance in front of the light (k = w per meter),
//   S = shadow-map uv per meter of world size at w = 1.
struct LMPProjection
{
    float A;
    float B;
    float k;
    float S;
};

LMPProjection LMP_GetProjection()
{
    float4 r0 = unity_WorldToShadow[0][0];
    float4 r2 = unity_WorldToShadow[0][2];
    float4 r3 = unity_WorldToShadow[0][3];
    LMPProjection p;
    float ww = max(dot(r3.xyz, r3.xyz), LMP_EPS);
    p.A = dot(r2.xyz, r3.xyz) / ww;
    p.B = r2.w - p.A * r3.w;
    p.k = sqrt(ww);
    p.S = length(r0.xyz - 0.5 * r3.xyz);
    return p;
}

// Unnormalized Vogel points; scale and rotation are computed once per kernel.
// Largest quality budget is 64 taps. Keep this table in sync with LMP_SampleCounts.
static const float2 LMP_VOGEL_POINTS[64] =
{
    float2(0.707106781, 0.000000000),
    float2(-0.903088752, 0.827303274),
    float2(0.138232208, -1.575084714),
    float2(1.138284879, 1.484691057),
    float2(-2.088892749, -0.369495715),
    float2(1.978781566, -1.258738858),
    float2(-0.661863708, 2.462100004),
    float2(-1.262245872, -2.430377617),
    float2(2.738568646, 1.000120877),
    float2(-2.849024345, 1.176035834),
    float2(1.373417995, -2.934914481),
    float2(1.014920964, 3.235727961),
    float2(-3.058983568, -1.772743504),
    float2(3.588535934, -0.788929559),
    float2(-2.190027619, 3.115088927),
    float2(-0.505947092, -3.904358787),
    float2(3.106018903, 2.617756019),
    float2(-4.179727820, 0.172844868),
    float2(3.048790590, -3.033953845),
    float2(-0.203975902, 4.411166947),
    float2(-2.900934035, -3.476288499),
    float2(4.595399818, 0.618304546),
    float2(-3.893672972, 2.709116238),
    float2(1.063975413, -4.729477383),
    float2(2.460919777, 4.294633145),
    float2(-4.810862704, -1.534796417),
    float2(4.673140878, -2.159109615),
    float2(-2.024521395, 4.837490374),
    float2(-1.806840736, -5.023477536),
    float2(4.807809276, 2.526849811),
    float2(-5.340266400, 1.407677085),
    float2(3.035444278, -4.720813281),
    float2(0.965592747, 5.618507867),
    float2(-4.576062462, -3.543959980),
    float2(5.853615441, -0.484960074),
    float2(-4.046082171, 4.373696270),
    float2(0.029472224, -6.041451100),
    float2(4.114439562, 4.535569103),
    float2(-6.178358927, -0.572608917),
    float2(5.006298463, -3.799602045),
    float2(-1.139044548, 6.261196173),
    float2(-3.431071528, -5.452315854),
    float2(6.287361064, 1.723105002),
    float2(-5.867884170, 3.011301275),
    float2(2.318893409, -6.254816812),
    float2(2.543291751, 6.247532878),
    float2(-6.162111385, -2.920339582),
    float2(6.586106412, -2.030566998),
    float2(-3.521252242, 6.008392684),
    float2(-1.477145921, -6.878810939),
    float2(5.793418848, 4.115373379),
    float2(-7.121258889, 0.887508781),
    float2(4.696434097, -5.517563481),
    float2(0.266559197, 7.309510667),
    float2(-5.181815656, -5.258211341),
    float2(7.440113047, 0.380417982),
    float2(-5.794584909, 4.787774612),
    float2(1.047802581, -7.510133804),
    float2(4.337639122, 6.299594181),
    float2(-7.517192175, -1.729688354),
    float2(6.767494003, -3.834191561),
    float2(-2.419935178, 7.459484817),
    float2(-3.280776754, -7.192809179),
    float2(7.335806942, 3.112223724)
};

float2 LMP_Vogel(int i, float scale, float2 rotation)
{
    float2 p = LMP_VOGEL_POINTS[i] * scale;
    return float2(p.x * rotation.x - p.y * rotation.y,
                  p.x * rotation.y + p.y * rotation.x);
}

// Adaptive Screen Quality: a shadow-map texel at least this many screen pixels wide uses one filter level less.
#define LMP_NEAR_TEXEL_PX 2.0

void LMP_SampleCounts(out int blockers, out int filters)
{
    int q = (int)clamp(round(_lilMCRPCSS_Quality), 0.0, 3.0);
    blockers = q == 0 ? 9 : (q == 1 ? 13 : (q == 2 ? 21 : 33));
    filters  = q == 0 ? 16 : (q == 1 ? 32 : (q == 2 ? 48 : 64));
}

// Cone falloff of the spot (0 outside, smooth edge), without Unity's distance falloff.
float LMP_Cone(float3 positionWS)
{
    float4 lc = mul(unity_WorldToLight, float4(positionWS, 1.0));
    if(lc.w <= 0.0) return 0.0;
    float r = length(lc.xy / lc.w) * 2.0;      // 1 = edge of the spot circle
    return 1.0 - smoothstep(1.0 - saturate(_lilMCRPCSS_ConeEdge), 1.0, r);
}

// Projective-dual closed-form receiver depth gradient with respect to shadow UV.
// Uses the smooth vertex-normal plane directly (no arbitrary tangent basis or matrix inverse).
float2 LMP_ReceiverGradient(float4 sc, float2 uv, float3 N, float storedB)
{
    if(abs(sc.w) <= LMP_TINY) return 0.0;
    float3 r0 = unity_WorldToShadow[0][0].xyz;
    float3 r1 = unity_WorldToShadow[0][1].xyz;
    float3 r3 = unity_WorldToShadow[0][3].xyz;
    float3 c0 = cross(r1, r3);
    float3 c1 = cross(r3, r0);
    float3 c2 = cross(r0, r1);
    float3 ray = c2 + uv.x * c0 + uv.y * c1;
    float det = dot(N, ray);
    if(det * det <= max(dot(ray, ray) * 1e-10, 1e-24)) return 0.0;
    return float2(dot(N, c0), dot(N, c1)) * (storedB / (sc.w * det));
}

// Only compensate a local texel footprint. A smooth tangent plane cannot be
// extrapolated across an entire blur disc on disconnected hair cards.
float LMP_LocalPlaneDeltaPx(float2 offsetPx, float2 gradientPx, float zDir, float maxRadiusPx, float maxZDelta)
{
    // Radial, differentiable limit: no axis-aligned kink, bounded in physical depth.
    float r2 = maxRadiusPx * maxRadiusPx;
    float2 localOffset = offsetPx * rsqrt(1.0 + dot(offsetPx, offsetPx) / r2);
    return zDir * min(max(0.0, zDir * dot(gradientPx, localOffset)), maxZDelta);
}

// Compare each stored texel at its own receiver depth, then interpolate the
// visibility. Hardware PCF cannot do this: its four texels share one threshold,
// and choosing the nearest corner makes that threshold jump at texel boundaries.
float LMP_CompareDepth(float depth, int2 px, float2 centerPx, float zCompare, float2 gradientPx, float2 size, float zDir, float depthWidth, float maxZDelta)
{
    if(any(px < 0) || any(float2(px) >= size)) return 1.0;
    float correction = LMP_LocalPlaneDeltaPx((float2(px) + 0.5) - centerPx, gradientPx, zDir, 1.5, maxZDelta);

    float gap = (depth - zCompare - correction) * zDir;
    // Approximate coverage only near the depth threshold; fully lit/occluded
    // texels remain 1/0. The caller bounds the width by the existing depth bias.
    if(depthWidth <= 1e-12) return gap > 0.0 ? 0.0 : 1.0;
    return 1.0 - smoothstep(-depthWidth, depthWidth, gap);
}

// Ordering everywhere below: (0,0), (1,0), (0,1), (1,1).
// GatherRed returns (0,1),(1,1),(1,0),(0,0) on D3D11: reorder .wzxy.
#if defined(SHADER_API_D3D11) && SHADER_TARGET >= 45 && !defined(LMP_DISABLE_GATHER)
    #define LMP_USE_GATHER 1
    SamplerState lmp_sampler_point_clamp;
#endif
float LMP_LoadDepth(int2 px, float2 size)
{
    if(any(px < 0) || any(float2(px) >= size)) return 0.0;
    return _ShadowMapTexture.Load(int3(px,0)).r;
}
float4 LMP_LoadDepth4(int2 base, float2 size)
{
    float4 result = 0.0;
#if defined(LMP_USE_GATHER)
    // Never let clamping change border behavior. Border tiles use bounded Load.
    if(all(base >= 0) && all(float2(base + 1) < size))
        result = _ShadowMapTexture.GatherRed(lmp_sampler_point_clamp, (float2(base)+1.0)/size).wzxy;
    else
#endif
        result = float4(LMP_LoadDepth(base,size), LMP_LoadDepth(base+int2(1,0),size),
            LMP_LoadDepth(base+int2(0,1),size), LMP_LoadDepth(base+int2(1,1),size));
    return result;
}
float4 LMP_Compare4(int2 base, float2 centerPx, float z, float2 gradientPx,
    float2 size, float zDir, float depthWidth, float maxZDelta)
{
    float4 d = LMP_LoadDepth4(base,size);
    return float4(
        LMP_CompareDepth(d.x,base,centerPx,z,gradientPx,size,zDir,depthWidth,maxZDelta),
        LMP_CompareDepth(d.y,base+int2(1,0),centerPx,z,gradientPx,size,zDir,depthWidth,maxZDelta),
        LMP_CompareDepth(d.z,base+int2(0,1),centerPx,z,gradientPx,size,zDir,depthWidth,maxZDelta),
        LMP_CompareDepth(d.w,base+int2(1,1),centerPx,z,gradientPx,size,zDir,depthWidth,maxZDelta));
}
// Wide-penumbra filter: evaluates one plane correction at the bilinear centroid and compares all 4 corners in SIMD.
float LMP_PlaneFilter(float2 tapUV, float2 centerPx, float zCompare, float2 gradientPx, float2 size, float zDir, float depthWidth, float maxZDelta)
{
    float2 coord = tapUV * size - 0.5;
    int2 base = (int2)floor(coord);
    float2 f = frac(coord);
    float4 d = LMP_LoadDepth4(base, size);
    float correction = LMP_LocalPlaneDeltaPx(tapUV * size - centerPx, gradientPx, zDir, 1.5, maxZDelta);
    float4 gap = (d - zCompare - correction) * zDir;
    float4 lit = depthWidth <= 1e-12 ? step(gap, 0.0) : (1.0 - smoothstep(-depthWidth, depthWidth, gap));
    if(any(base < 0) || any(float2(base + 1) >= size))
    {
        if(base.x < 0 || base.y < 0 || (float)base.x >= size.x || (float)base.y >= size.y) lit.x = 1.0;
        if(base.x + 1 < 0 || base.y < 0 || (float)(base.x + 1) >= size.x || (float)base.y >= size.y) lit.y = 1.0;
        if(base.x < 0 || base.y + 1 < 0 || (float)base.x >= size.x || (float)(base.y + 1) >= size.y) lit.z = 1.0;
        if(base.x + 1 < 0 || base.y + 1 < 0 || (float)(base.x + 1) >= size.x || (float)(base.y + 1) >= size.y) lit.w = 1.0;
    }
    return lerp(lerp(lit.x, lit.y, f.x), lerp(lit.z, lit.w, f.x), f.y);
}

// Integrate the bilinear reconstruction basis over a box footprint.
// This visits every contributing texel at small radii: no gaps between disc taps.
float LMP_TentIntegral(float x)
{
    float a = saturate(x + 1.0);
    float b = saturate(x);
    return 0.5 * a * a + b - 0.5 * b * b;
}
float LMP_DenseFilter(float2 uv, float2 centerPx, float radius, float zCompare, float2 gradientPx,
    float2 size, float zDir, float depthWidth, float maxZDelta)
{
    float2 coord = uv * size - 0.5;
    int2 base = (int2)floor(coord);
    float2 f = frac(coord);
    int reach = (int)ceil(radius);
    float sum = 0.0;
    // Radius is clamped to at least one by the caller. The full tent footprint integrates to 4 * radius^2.
    // The footprint has 2*reach+2 texels per axis, so every tile is a full 2x2.
    [loop] for(int y = -reach; y <= reach + 1; y += 2)
    {
        float wy0 = LMP_TentIntegral(radius-abs(y-f.y));
        float wy1 = LMP_TentIntegral(radius-abs(y+1-f.y));
        [loop] for(int x = -reach; x <= reach + 1; x += 2)
        {
            float wx0 = LMP_TentIntegral(radius-abs(x-f.x));
            float wx1 = LMP_TentIntegral(radius-abs(x+1-f.x));
            float4 weight = float4(wx0*wy0,wx1*wy0,wx0*wy1,wx1*wy1);
            if(all(weight <= 0.0)) continue;
            float4 lit = LMP_Compare4(base+int2(x,y),centerPx,zCompare,gradientPx,size,zDir,depthWidth,maxZDelta);
            sum += dot(weight,lit);
        }
    }
    return sum * (0.25 / (radius * radius));
}
//------------------------------------------------------------------------------------------------------------------------------
// Hardware comparison filter (where Gather is available): one SampleCmp = 4 depth compares + bilinear, instead of
// GatherRed + 4 compares in ALU. The dense filter keeps its exact separable texel weights (Castano 2013: a 2x2 tile with
// weights wx0,wx1 x wy0,wy1 is one bilinear compare tap at wx1/(wx0+wx1), wy1/(wy0+wy1) with weight (wx0+wx1)(wy0+wy1)).
// Receiver-plane correction once per tile and a hard compare (no depthWidth smoothing): the result differs from the
// ALU filter by about 0.15% (PSNR 62 dB), in a few hundred texels at grazing hair. Tiles touching the map border keep
// the ALU path (their outside texels count as lit). About 1.9x faster at the default quality, together with the
// vectorized blocker search and the no-blocker early out below.
#if defined(LMP_USE_GATHER)
    #define LMP_HW_CMP 1
#endif

#if defined(LMP_HW_CMP)
float LMP_CmpTap(float2 uv, float ref)
{
    return _ShadowMapTexture.SampleCmpLevelZero(sampler_ShadowMapTexture, uv, ref);
}

// Bilinear compare tap: same result as LMP_PlaneFilter with depthWidth 0, for tiles fully inside the map.
float LMP_PlaneFilterHW(float2 tapUV, float2 centerPx, float zCompare, float2 gradientPx, float2 size, float zDir, float depthWidth, float maxZDelta)
{
    float2 coord = tapUV * size - 0.5;
    int2 base = (int2)floor(coord);
    float lit;
    [branch]
    if(any(base < 0) || any(float2(base + 1) >= size))
        lit = LMP_PlaneFilter(tapUV, centerPx, zCompare, gradientPx, size, zDir, depthWidth, maxZDelta);
    else
        lit = LMP_CmpTap(tapUV, zCompare + LMP_LocalPlaneDeltaPx(tapUV * size - centerPx, gradientPx, zDir, 1.5, maxZDelta));
    return lit;
}

float LMP_DenseFilterHW(float2 uv, float2 centerPx, float radius, float zCompare, float2 gradientPx,
    float2 size, float zDir, float depthWidth, float maxZDelta)
{
    float2 coord = uv * size - 0.5;
    int2 base = (int2)floor(coord);
    float2 f = frac(coord);
    int reach = (int)ceil(radius);
    float sum = 0.0;
    // The same full tent footprint is used at map borders; outside texels remain lit.
    bool inside = all(base - reach >= 0) && all(float2(base + reach + 2) < size);
    [loop] for(int y = -reach; y <= reach + 1; y += 2)
    {
        float wy0 = LMP_TentIntegral(radius-abs(y-f.y));
        float wy1 = LMP_TentIntegral(radius-abs(y+1-f.y));
        float wyS = wy0 + wy1;
        [loop] for(int x = -reach; x <= reach + 1; x += 2)
        {
            float wx0 = LMP_TentIntegral(radius-abs(x-f.x));
            float wx1 = LMP_TentIntegral(radius-abs(x+1-f.x));
            float wxS = wx0 + wx1;
            float w = wxS * wyS;
            if(w <= 0.0) continue;
            int2 tile = base + int2(x, y);
            float lit;
            [branch]
            if(inside)
            {
                float2 t = float2(wx1 / wxS, wy1 / wyS);
                float2 tapPx = float2(tile) + 0.5 + t;
                float correction = LMP_LocalPlaneDeltaPx(tapPx - centerPx, gradientPx, zDir, 2.25, maxZDelta);
                lit = LMP_CmpTap(tapPx / size, zCompare + correction);
            }
            else
            {
                float4 weight = float4(wx0*wy0, wx1*wy0, wx0*wy1, wx1*wy1);
                lit = dot(weight, LMP_Compare4(tile, centerPx, zCompare, gradientPx, size, zDir, depthWidth, maxZDelta)) / w;
            }
            sum += lit * w;
        }
    }
    return sum * (0.25 / (radius * radius));
}
#endif

// PCF: the distance between occluder and surface (m) that its one filter width stands for.
#define LMP_PCF_REFERENCE 0.1

void LMP_AccumulateTile(float2 sf, float4 depths, float tileDelta, float2 stored, float zDir,
    float zCompare, float depthWidth, float wSign, float wR, inout float distanceSum,
    inout float blockerCount, inout float totalWeight, inout float fullHitWeight)
{
    // Tile inside the map: the 4 texels in float4, one plane correction per tile (same result).
    float4 bw = float4((1.0-sf.x)*(1.0-sf.y), sf.x*(1.0-sf.y), (1.0-sf.x)*sf.y, sf.x*sf.y);
    totalWeight += 1.0;
    float4 gap4 = (depths - zCompare - tileDelta) * zDir;
    float4 hit4 = depthWidth > 1e-12 ? smoothstep(-depthWidth, depthWidth, gap4) : (float4)(gap4 > 0.0);
    float4 den4 = depths - stored.x;
    // An invalid denominator selects the opposite sign of stored.y * wSign,
    // giving a nonpositive distance that fails the usual distance test.
    float4 safeDen = abs(den4) > 1e-10 ? den4 : -zDir;
    float4 dist4 = stored.y / safeDen * wSign;
    // mass4 already includes hit4, and a full hit necessarily has positive coverage.
    float4 valid = (dist4 > 0.0) * (dist4 < wR);
    float4 mass4 = bw * hit4 * valid;
    distanceSum += dot(dist4, mass4);
    blockerCount += dot(mass4, 1.0.xxxx);
    fullHitWeight += dot(bw, (hit4 > 0.99) * valid);
}

// Specialize the interior of the shadow map. At the map border keep the original per-texel weights and plane corrections.
void LMP_SearchBlockers(bool interior, int nBlocker, float2 uv, float2 centerPx, float2 size, float2 gradientPx,
    float2 stored, float zDir, float zCompare, float depthWidth, float maxZDelta, float wSign, float wR, float searchUV,
    float outerScale, float localRadius, float2 bRot, out float distanceSum, out float blockerCount,
    out float totalWeight, out float fullHitWeight, out bool allInside)
{
    distanceSum = 0.0;
    blockerCount = 0.0;
    totalWeight = 0.0;
    fullHitWeight = 0.0;
    allInside = true;
#if defined(LMP_USE_GATHER)
    if(interior)
    {
        // Center, two local axis pairs, then opposite Vogel points. Accumulate in the original tap order.
        [loop]
        for(int group = 0; group <= (nBlocker >> 1); group++)
        {
            float2 offset = 0.0;
            if(group > 2) offset = LMP_Vogel(group - 3, outerScale, bRot) * searchUV;
            else if(group > 0) offset = group == 1 ? float2(localRadius, 0.0) : float2(0.0, localRadius);
            [unroll]
            for(int side = 0; side < 2; side++)
            {
                if(side == 1 && group == 0) break;
                float2 suv = uv + (side == 0 ? offset : -offset);
                float2 coord = suv * size - 0.5;
                int2 base = (int2)floor(coord);
                float4 d = _ShadowMapTexture.GatherRed(lmp_sampler_point_clamp, (float2(base) + 1.0) / size).wzxy;
                float plane = LMP_LocalPlaneDeltaPx(suv * size - centerPx, gradientPx, zDir, 1.5, maxZDelta);
                LMP_AccumulateTile(frac(coord), d, plane, stored, zDir, zCompare, depthWidth, wSign, wR,
                    distanceSum, blockerCount, totalWeight, fullHitWeight);
            }
        }
        return;
    }
#endif
    [loop]
    for(int i = 0; i < nBlocker; i++)
    {
        float2 offset = 0.0;
        if(i > 0 && i < 5)
        {
            float2 axis = i <= 2 ? float2(1.0,0.0) : float2(0.0,1.0);
            offset = axis * ((i & 1) != 0 ? 1.0 : -1.0) * localRadius;
        }
        else if(i >= 5)
        {
            int pair = (i - 5) >> 1;
            offset = LMP_Vogel(pair, outerScale, bRot) * searchUV;
            if(((i - 5) & 1) != 0) offset = -offset;
        }
        float2 suv = uv + offset;
        // Do not repeat border occluders across the light frustum.
        if(any(suv < 0.0) || any(suv >= 1.0)) { allInside = false; continue; }
        float2 sampleCoord = suv * size - 0.5;
        int2 sampleBase = (int2)floor(sampleCoord);
        float2 sf = frac(sampleCoord);
        float4 depths = LMP_LoadDepth4(sampleBase,size);
        float tileDelta = LMP_LocalPlaneDeltaPx(suv * size - centerPx, gradientPx, zDir, 1.5, maxZDelta);
        [branch]
        if(all(sampleBase >= 0) && all(float2(sampleBase + 1) < size))
        {
            LMP_AccumulateTile(sf, depths, tileDelta, stored, zDir, zCompare, depthWidth, wSign, wR,
                distanceSum, blockerCount, totalWeight, fullHitWeight);
            continue;
        }
        // Bilinear blocker coverage makes the search continuous across texel
        // boundaries instead of changing the entire penumbra in one step.
        [unroll] for(int by = 0; by < 2; by++)
        [unroll] for(int bx = 0; bx < 2; bx++)
        {
            int2 px = sampleBase + int2(bx,by);
            if(any(px < 0) || any(float2(px) >= size)) { allInside = false; continue; }
            float weight = (bx == 0 ? 1.0-sf.x : sf.x) * (by == 0 ? 1.0-sf.y : sf.y);
            totalWeight += weight;
            float d = depths[by*2+bx];
            float delta = LMP_LocalPlaneDeltaPx((float2(px)+0.5)-centerPx, gradientPx, zDir, 1.5, maxZDelta);
            float gap = (d-zCompare-delta)*zDir;
            float hit = depthWidth > 1e-12 ? smoothstep(-depthWidth,depthWidth,gap) : (gap > 0.0 ? 1.0 : 0.0);
            float denominator = d-stored.x;
            if(hit > 0.0 && abs(denominator) > 1e-10)
            {
                float distance = stored.y / denominator * wSign;
                if(distance > 0.0 && distance < wR)
                {
                    float mass = weight * hit;
                    distanceSum += distance * mass;
                    blockerCount += mass;
                    if(hit > 0.99) fullHitWeight += weight;
                }
            }
        }
    }
}

// Return the weighted disc sum and weight separately so both paths normalize in the same place.
float2 LMP_DiscFilter(bool interiorHW, bool useHW, float2 uv, float2 centerPx, float2 size, float filterUV,
    float zCompare, float2 gradientPx, float zDir, float depthWidth, float maxZDelta, int pairCount, float filterScale, float2 filterRotation)
{
    float disc = 0.0;
    float weightSum = 0.0;
    [loop]
    for(int pair = 0; pair < pairCount; pair++)
    {
        float2 o = LMP_Vogel(pair, filterScale, filterRotation);
        // Smoothly taper the disc instead of giving its outer ring half weight.
        float radialWeight = 1.0 - 0.75 * ((float)pair + 0.5) / (float)pairCount;
        float wgt = radialWeight * radialWeight;
#if defined(LMP_HW_CMP)
        // LMP_LocalPlaneDeltaPx for both taps of the pair: opposite offsets only change the sign.
        float2 pairPx = o * filterUV * size;
        float pairDelta = zDir * dot(gradientPx, pairPx * rsqrt(1.0 + dot(pairPx, pairPx) / (2.25 * 2.25)));
#endif
        [unroll]
        for(int side = 0; side < 2; side++)
        {
            weightSum += wgt;
            float2 tapOffsetUV = (side == 0 ? o : -o) * filterUV;
            float2 tapUV = uv + tapOffsetUV;
            float tapLit;
#if defined(LMP_HW_CMP)
            [branch]
            if(interiorHW)
            {
                float correction = zDir * min(max(0.0, side == 0 ? pairDelta : -pairDelta), maxZDelta);
                tapLit = LMP_CmpTap(tapUV, zCompare + correction);
            }
            else if(useHW)
                tapLit = LMP_PlaneFilterHW(tapUV, centerPx, zCompare, gradientPx, size, zDir, depthWidth, maxZDelta);
            else
#endif
            tapLit = LMP_PlaneFilter(tapUV, centerPx, zCompare, gradientPx, size, zDir, depthWidth, maxZDelta);
            disc += tapLit * wgt;
        }
    }
    return float2(disc, weightSum);
}

#if defined(_LMP_TRANS_ON)
// Light left after crossing the part in front of this point, per color channel: written by LMP_Shadow from the blocker
// distance it already has, so the thickness costs no extra shadow-map read.
static float3 lmpThrough = float3(0.0, 0.0, 0.0);

// thickness in meters (negative = nothing in front of this point), covered = part of the search area that is covered.
float3 LMP_Through(float thickness, float covered)
{
    // Red light goes deeper than green and blue (skin, hair, thin cloth).
    float3 sigma = float3(1.0, 2.78, 4.55) / max(_lilMCRPCSS_TransDepth * 0.01, 0.0005);
    return lerp(float3(1.0, 1.0, 1.0), exp(-max(thickness, 0.0) * sigma), saturate(covered));
}
#endif

// Soft shadow: 1 = lit, 0 = shadowed.
float LMP_Shadow(float3 positionWS, float3 N, float ndl)
{
    uint wi = 1, hi = 1;
    _ShadowMapTexture.GetDimensions(wi, hi);
    float2 size = max(float2((float)wi, (float)hi), 1.0);
    float texel = 1.0 / max(size.x, size.y);

    LMPProjection p = LMP_GetProjection();

    // Normal offset of about one shadow-map texel at this distance, larger at grazing angles (where acne appears).
    // The projection is linear in the position, so the offset is added in shadow space.
    float4 sc = mul(unity_WorldToShadow[0], float4(positionWS, 1.0));
    float texelMeters = texel * abs(sc.w) / max(p.S, LMP_EPS);
#if defined(_LMP_TRANS_ON)
    float wSurface = abs(sc.w);     // without the normal offset, which would add to the thickness
#endif
    sc += mul(unity_WorldToShadow[0], float4(N * (texelMeters * _lilMCRPCSS_NormalBias * (0.5 + saturate(1.0 - max(ndl, 0.0)))), 0.0));

    if(abs(sc.w) <= LMP_TINY) return 1.0;
    // w grows with the distance in front of the light; its sign depends on the platform's matrix convention.
    float wSign = sc.w >= 0.0 ? 1.0 : -1.0;
    float wR = abs(sc.w);
    float2 uv = sc.xy / sc.w;
    if(!(all(uv >= 0.0) && all(uv <= 1.0))) return 1.0;

    // Receiver depth with the depth bias, in the shadow map's own depth encoding.
    float2 stored = LMP_StoredProjection(p.A, p.B, LMP_DepthNear(), 1.0 - LMP_DepthNear());
    // The control adds to the 2 mm baseline: UI 0 means 0.002 m.
    float depthBiasMeters = 0.002 + max(_lilMCRPCSS_DepthBias, 0.0);
    float wBiased = max(wR - depthBiasMeters * p.k, LMP_TINY);

    float zCompare = stored.x + stored.y / (wBiased * wSign);

    int nBlocker = 9, nFilter = 16;
    LMP_SampleCounts(nBlocker, nFilter);
    // Adaptive Screen Quality: close up, one shadow-map texel covers several screen pixels and neighboring pixels
    // read nearly the same texels, so the wide-penumbra disc uses one level fewer taps. Only the disc: the blocker
    // search (and its fully-shadowed shortcut) and the dense filter of narrow penumbrae are unchanged, and nothing
    // is shared between pixels or blurred.
    [branch]
    if(_lilMCRPCSS_ScreenLOD > 0.5 && nFilter > 16)
    {
    #if defined(USING_STEREO_MATRICES)
        float3 stereoMidCam = 0.5 * (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]);
        float viewZ = length(positionWS - stereoMidCam);
        float projY = abs(unity_StereoMatrixP[0]._m11);
    #else
        float viewZ = abs(mul(LIL_MATRIX_V, float4(positionWS, 1.0)).z);
        float projY = abs(LIL_MATRIX_P._m11);
    #endif
        float pixelMeters = viewZ * 2.0 / max(projY * _ScreenParams.y, LMP_EPS);
        if(texelMeters >= LMP_NEAR_TEXEL_PX * pixelMeters) nFilter -= 16;
    }
    float lightSize = max(_lilMCRPCSS_LightSize, 0.0);

    // Comparison direction follows the stored depth mapping, independently of
    // search range. Light size zero uses fixed-width PCF and skips blocker search.
    float zDir = stored.y * wSign >= 0.0 ? 1.0 : -1.0;
#if defined(LMP_HW_CMP)
    // The comparison sampler is set for Unity's own depth direction; use it only when this map compares the same way.
    #if defined(UNITY_REVERSED_Z)
        bool useHW = zDir > 0.0;
    #else
        bool useHW = zDir < 0.0;
    #endif
#endif

    // A geometric (ddx/ddy) plane changes at every triangle edge. With wide
    // kernels those changes become visible as a mesh. Use the interpolated
    // vertex-normal tangent plane, continuous across smooth-shaded edges.
    float planeFacing = abs(ndl);
    float2 gradient = 0.0;
    [branch]
    if(planeFacing > 0.05)
        gradient = LMP_ReceiverGradient(sc, uv, N, stored.y)
            * smoothstep(0.05, 0.2, planeFacing);
    float2 centerPx = uv * size;
    float2 gradientPx = gradient / size;

    // Analytic shadow-texel depth footprint. Limit to half the current depth
    // bias to avoid turning thin foreground blockers into broad translucent bands.
    float unbiasedDepth = stored.x + stored.y / (wR * wSign);
    float depthWidth = min(0.25 * dot(abs(gradientPx), 1.0.xx),
        0.5 * abs(zCompare - unbiasedDepth));
    // Physical receiver-plane depth cap (at most 3 texels or 10 mm) to prevent thin-hair bleed-through.
    float maxZDelta = abs(stored.y) * min(texelMeters * 3.0, 0.010) * p.k / max(wR * wR, LMP_EPS);
    // Shadow type. Both share the shadow map, the depth comparison and every slider:
    //   0 PCSS : blocker search, then a filter as wide as the penumbra (softer with distance).
    //   1 PCF  : no blocker search; one filter width everywhere, the width PCSS gives an occluder
    //            LMP_PCF_REFERENCE (0.1 m) away, so switching keeps a similar softness. Blocker Search Range is not
    //            used. The cheaper one: in a close-up it took a bit less than half the time of the PCSS pass.
    bool fixedWidth = _lilMCRPCSS_Mode > 0.5;
    float minFilterUV = min(texel * max(_lilMCRPCSS_MinBlur, 0.0), LMP_MAX_UV);
    float filterUV = minFilterUV;
    [branch]
    if(fixedWidth && lightSize > 0.0)
    {
        float wRef = max(wR - LMP_PCF_REFERENCE * p.k, wR * 0.1);
        filterUV = clamp(lightSize * (wR - wRef) / wRef * p.S / wR, minFilterUV, LMP_MAX_UV);
    }
    [branch]
    if(lightSize > 0.0 && !fixedWidth)
    {
        float wMin = max(wR - max(_lilMCRPCSS_BlockerRange, 0.0) * p.k, wR * 0.1);
        float searchUV = clamp(lightSize * p.S * (wR - wMin) / max(wR * wMin, LMP_EPS), texel * 1.5, LMP_MAX_UV);
        // Keep a center tap and four local taps as the search expands. Otherwise
        // every Vogel tap moves away and a thin central hair blocker disappears.
        // A wide search spreads the outer taps far apart and the per-pixel rotation turns the blocker distance (and with
        // it the penumbra width) into a pattern on the skin: a wide search uses at least 21 blocker taps.
        float searchPx = searchUV / texel;
        int outerPairs = max((nBlocker - 5) >> 1, searchPx > 6.0 ? 8 : 0);
        nBlocker = 5 + outerPairs * 2;
        float outerScale = rsqrt((float)outerPairs);
        float localRadius = min(searchUV, texel * 1.5);
        float bJitterScale = smoothstep(2.5, 5.0, searchPx);
        float2 bRot = float2(1.0, 0.0);
        if(bJitterScale > 0.0)
        {
            float bJitter = (LMP_Jitter(lmpScreenPx, false) - 0.5) * (6.2831853 / max((float)((nBlocker - 5) >> 1), 1.0)) * 0.25 * bJitterScale;
            sincos(bJitter, bRot.y, bRot.x);
        }
        float distanceSum, blockerCount, totalWeight, fullHitWeight;
        bool allInside;
#if defined(LMP_USE_GATHER)
        // All Vogel points fit in searchUV. Leave one texel for the bilinear footprint and rounding.
        [branch]
        if(all(min(uv, 1.0 - uv) > searchUV + 1.0 / size))
            LMP_SearchBlockers(true, nBlocker, uv, centerPx, size, gradientPx, stored, zDir, zCompare, depthWidth, maxZDelta, wSign, wR,
                searchUV, outerScale, localRadius, bRot, distanceSum, blockerCount, totalWeight, fullHitWeight, allInside);
        else
#endif
            LMP_SearchBlockers(false, nBlocker, uv, centerPx, size, gradientPx, stored, zDir, zCompare, depthWidth, maxZDelta, wSign, wR,
                searchUV, outerScale, localRadius, bRot, distanceSum, blockerCount, totalWeight, fullHitWeight, allInside);
#if defined(_LMP_TRANS_ON)
        lmpThrough = LMP_Through(blockerCount > LMP_EPS ? (wSurface - distanceSum / blockerCount) / p.k : 0.0,
            blockerCount / max(totalWeight, LMP_EPS));
#endif
        if(blockerCount > LMP_EPS)
        {
            float wB = max(distanceSum / blockerCount, LMP_TINY);
            float penumbra = clamp(lightSize * max(wR-wB,0.0)/wB*p.S/wR, minFilterUV, LMP_MAX_UV);
            float blockerRatio = blockerCount / max(totalWeight, LMP_EPS);
            filterUV = lerp(minFilterUV, penumbra, smoothstep(0.0, 0.18, blockerRatio));
            if(allInside && nBlocker >= 13 && totalWeight > 0.0 && fullHitWeight >= totalWeight - LMP_EPS
                && filterUV <= searchUV && filterUV > texel * 2.0 && all(uv > filterUV) && all(uv < 1.0 - filterUV))
                return 0.0;
        }
        // Preserve the fully lit shortcut even when a tiny source has a wider minimum filter.
        if(blockerCount <= LMP_EPS && allInside) return 1.0;
    }

#if defined(_LMP_TRANS_ON)
    // Light Size 0 has no blocker search: read the one depth in front of this point.
    [branch]
    if(lightSize <= 0.0 && !fixedWidth)
    {
        float denominator = LMP_LoadDepth((int2)centerPx, size) - stored.x;
        float wB = abs(denominator) > 1e-10 ? stored.y / denominator * wSign : wSurface;
        lmpThrough = LMP_Through((wSurface - (wB > 0.0 ? wB : wSurface)) / p.k, 1.0);
    }
#endif

    // Filter.
    //    Small radii integrate all contributing texels. Close to the occluder the shadow follows
    //    the occluder's shape with smooth texel edges instead of blocky texels, without noise.
    //    Wider penumbra: bilinearly reconstructed taps over the penumbra disc, center weighted, blended in smoothly.
    float radiusPx = filterUV / texel;
    float dense = 0.0;
    float denseBlend = smoothstep(2.0, 3.0, radiusPx);
    if(denseBlend < 1.0)
    {
#if defined(LMP_HW_CMP)
        [branch]
        if(useHW)
            dense = LMP_DenseFilterHW(uv, centerPx, max(radiusPx, 1.0), zCompare, gradientPx, size, zDir, depthWidth, maxZDelta);
        else
#endif
        dense = LMP_DenseFilter(uv, centerPx, max(radiusPx, 1.0), zCompare, gradientPx, size, zDir, depthWidth, maxZDelta);
        if(radiusPx <= 2.0) return dense;
    }
    // Only radius > 2 reaches here.
    // Equal-weight opposite pairs have exactly zero centroid at every quality.
    int pairCount = nFilter >> 1;
    float filterScale = rsqrt((float)pairCount);
    float2 filterRotation = float2(0.267498829, 0.963558185);   // cos(1.3), sin(1.3)
    float tapSpacing = radiusPx * rsqrt((float)nFilter);
    float jitterMix = smoothstep(1.6, 3.5, tapSpacing);
    if(jitterMix > 0.0)
    {
        float ang = 1.3 + jitterMix * (LMP_Jitter(lmpScreenPx, true) - 0.5) * (6.2831853 / sqrt((float)nFilter));
        sincos(ang, filterRotation.y, filterRotation.x);
    }
    float2 sums;
#if defined(LMP_HW_CMP)
    // All Vogel offsets fit in the disc. Leave one texel for bilinear filtering and rounding.
    [branch]
    if(useHW && all(min(uv, 1.0 - uv) > filterUV + 1.0 / size))
        sums = LMP_DiscFilter(true, true, uv, centerPx, size, filterUV, zCompare, gradientPx,
            zDir, depthWidth, maxZDelta, pairCount, filterScale, filterRotation);
    else
#else
    const bool useHW = false;
#endif
        sums = LMP_DiscFilter(false, useHW, uv, centerPx, size, filterUV, zCompare, gradientPx,
            zDir, depthWidth, maxZDelta, pairCount, filterScale, filterRotation);
    float lit = sums.x / max(sums.y, LMP_EPS);
    return lerp(dense, lit, denseBlend);
}

// Shadow amount 0..1 (1 = fully in the cast shadow) at a surface point.
//   cast : the shadow map's own answer (0 lit .. 1 shadowed), before the fades. Only its in-between values are a
//          penumbra.
//   fade : the cone edge and back-face fades (0..1). The returned amount is cast * fade.
#if defined(_LMP_PATTERN_ON) || defined(_LMP_TRANS_ON) || defined(_LMP_HALFTONE_ON)
static float lmpNdl = 0.0;      // N.L toward the dedicated light
static float lmpCone = 0.0;     // cone edge fade alone
#endif
float LMP_ShadowAmount(float3 positionWS, float3 normalWS, out float cast, out float fade)
{
    cast = 0.0;
    fade = 0.0;
    float result = 0.0;
    float cone = LMP_Cone(positionWS);
    [branch]
    if(cone > 0.0)
    {
        float3 N = normalWS * rsqrt(max(dot(normalWS, normalWS), LMP_EPS));
        float3 toLight = _WorldSpaceLightPos0.xyz - positionWS;
        toLight *= rsqrt(max(dot(toLight, toLight), LMP_EPS));
        float ndl = dot(N, toLight);
        float facing = lerp(saturate(ndl * 6.0 + 0.3), 1.0, saturate(_lilMCRPCSS_BackShadow));
#if defined(_LMP_PATTERN_ON) || defined(_LMP_TRANS_ON) || defined(_LMP_HALFTONE_ON)
        lmpNdl = ndl;
        lmpCone = cone;
#endif
        bool needMap = facing > 0.0;
#if defined(_LMP_TRANS_ON)
        needMap = needMap || ndl < 0.3;     // the side the light has to come through
#endif
        [branch]
        if(needMap)
        {
            float lit = LMP_Shadow(positionWS, N, ndl);
            cast = 1.0 - lit;
            fade = cone * facing;
            result = cast * fade;
        }
    }
    return result;
}

#endif

//------------------------------------------------------------------------------------------------------------------------------
// Pass "LILMCR_PCSS_SHADOW"
#if defined(LILMCR_PCSS_PASS)

// PCSS-only mask. Only this pass samples it, so it is declared here (a texture is not part of the per-material CBUFFER;
// the amount is, in LMP_PCSS_PROPERTIES). Sampled with lilToon's shared sampler, so no sampler is added.
TEXTURE2D(_lilMCRPCSS_Mask);
#if defined(_LMP_PATTERN_ON)
TEXTURE2D(_lilMCRPCSS_PatternTex);
#endif
#if defined(_LMP_TRANS_ON)
TEXTURE2D(_lilMCRPCSS_TransMask);
#endif
#if defined(_LMP_HALFTONE_ON)
    #include "mcr_look.hlsl"
#endif
#include "mcr_hidden_parts.hlsl"

// The pass multiplies a color that already has the fog in it. The shadow fades out by the same factor, so that it darkens the
// surface and not the fog in front of it. In a variant without fog nothing of this is compiled.
#if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
    #define LMP_FOG
#endif

struct lmpAppdata
{
    float4 positionOS   : POSITION;
    float3 normalOS     : NORMAL;
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE)
    float4 tangentOS    : TANGENT;
#endif
    float2 uv0          : TEXCOORD0;
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE)
    float2 uv6          : TEXCOORD6;
#endif
    MCR_HIDDEN_APPDATA
    LIL_VERTEX_INPUT_INSTANCE_ID
};

struct lmpV2F
{
    float4 positionCS   : SV_POSITION;
    float3 positionWS   : TEXCOORD0;
    float3 normalWS     : TEXCOORD1;
    float2 uv0          : TEXCOORD2;
#if defined(MCR_HIDE_UDIM)
    float2 udimUV       : TEXCOORD3;
#endif
#if defined(LMP_FOG)
    float fog           : TEXCOORD4;
#endif
    LIL_VERTEX_OUTPUT_STEREO
};

#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && defined(MCR_INDENT_TESS_SUPPORTED)
    #define LMP_INDENT_TESS_AVAILABLE 1
#else
    #define LMP_INDENT_TESS_AVAILABLE 0
#endif

#if defined(LIL_TESSELLATION) && defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && !defined(_MCR_INDENT_BREAST_ON)
// Without the breast profile only, lmpVertImpl calls the main function otherwise.
// Evaluates single-pass Skin Press displacement and analytical surface normal perturbation from predecoded (smoothOS, vertexHand)
// so tessellated domain vertices never decode interpolated octahedral UV6 across wrist/tangent seams and never double-displace,
// without coupling to any internal static symbol in mcr_indent.hlsl.
void LMP_IndentOS_Predecoded(
    inout float4 positionOS,
    inout float3 normalOS,
    float3 smoothOS,
    int vertexHand,
    float2 uvMain)
{
    [branch]
    if(!MCR_IndentActive()) return;

    int count = MCR_IndentTargetCount();
    [branch]
    if(MCR_INDENT_NO_CONTACT(count)) return;

    float3 origPosWS = lilTransformOStoWS(positionOS.xyz);
    float3 smoothWS = lilTransformNormalOStoWS(smoothOS, true);

    float mask = MCR_IndentSampleMask(uvMain);
    [branch]
    if(mask <= 0.0001) return;

    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float selfScale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    MCR_INDENT_LOCAL(origPosWS)
    float softMargin = max(MCR_IndentSoftnessAt(uvMain, MCR_INDENT_SOFTNESS), 0.001) * selfScale;
    float maxDepth = max(MCR_INDENT_DEPTH, 0.0) * selfScale;
    int selfPid = asint(_VRChatContact_Data_MCR_Indent[MCR_INDENT_SELF_INDEX].x);
    bool excludeOwn = _MCR_IndentExcludeOwnHands > 0.5;
    float sideSquish = saturate(_MCR_IndentSideSquish);
    bool useBulge = MCR_INDENT_BULGE > 0.0001;

    float prod = 1.0;
    float3 gradW_WS = float3(0.0, 0.0, 0.0);
    float bulgeProd = 1.0;
    float3 bulgeGradWS = float3(0.0, 0.0, 0.0);
    float3 sidePushWS = float3(0.0, 0.0, 0.0);

    for(int i = 0; i < MCR_INDENT_MAX_TARGETS; i++)
    {
        if(i >= count) break;

        uint tags = asuint(_VRChatContact_Data_MCR_Indent[i].y);
        int pid = asint(_VRChatContact_Data_MCR_Indent[i].x);
        if(MCR_IndentShouldSkipSelf(tags, pid, selfPid, vertexHand, excludeOwn)) continue;

        float radius, h, dAxis, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar;
        float3 latVec;
        bool inside = MCR_IndentContactTerms(
            i, origPosWS, smoothWS, softMargin, maxDepth,
            radius, h, dAxis, latVec, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar);

        if(inside && u_i > 0.0)
        {
            float oneMinusU = 1.0 - clamp(u_i, 0.0, 0.9999);
            float depthRatio = penSoft / max(maxDepth, MCR_TINY);
            float3 g_i = latVec * (gLatScalar * depthRatio * frontGate * reach3D);
            gradW_WS = gradW_WS * oneMinusU + prod * g_i;
            prod *= oneMinusU;

            if(sideSquish > 0.0001)
            {
                float rho2 = dot(latVec, latVec);
                if(rho2 > 1e-10)
                {
                    float3 latDir = latVec * rsqrt(rho2);
                    float uLat = 1.0 - tLat;
                    float sideBell = 16.0 * tLat * tLat * uLat * uLat;
                    sidePushWS += latDir * (penSoft * frontGate * reach3D * sideSquish * 0.45 * sideBell);
                }
            }
        }

        if(useBulge && penSoft > 0.0 && frontGate > 0.0001 && reach3D > 0.0001 && tLat > 0.65 && tLat < 1.35)
        {
            float tB = saturate((tLat - 0.65) / 0.7);
            float omt = 1.0 - tB;
            float depthFrac = penSoft / max(maxDepth, MCR_TINY);
            float b = clamp(16.0 * tB * tB * omt * omt * depthFrac * frontGate * reach3D, 0.0, 0.9999);
            float dbdt = 32.0 * tB * omt * (1.0 - 2.0 * tB);
            float dbdtLat = dbdt / 0.7;
            float divF = max(funnelR * funnelR * max(tLat, MCR_EPS), 1e-10);
            float3 gB = latVec * ((dbdtLat * depthFrac * frontGate * reach3D) / divF);
            bulgeGradWS = bulgeGradWS * (1.0 - b) + bulgeProd * gB;
            bulgeProd *= (1.0 - b);
        }
    }

    float bulgeSum = saturate(1.0 - bulgeProd);
    float W = saturate(1.0 - prod);
    float amt = saturate(MCR_INDENT_AMOUNT) * mask;

    float indentDepth = maxDepth * amt * W;
    float bulgeHeight = 0.0;
    if(useBulge && bulgeSum > 0.0)
    {
        float bulgeCoeff = min(saturate(MCR_INDENT_BULGE) * 0.3638, 0.25);
        bulgeHeight = maxDepth * amt * bulgeCoeff * bulgeSum * (1.0 - W);
    }

    sidePushWS *= amt;
    float sideLen2 = dot(sidePushWS, sidePushWS);
    float maxSide = maxDepth * amt * 0.55;
    if(sideLen2 > maxSide * maxSide && sideLen2 > 1e-14)
    {
        sidePushWS *= maxSide * rsqrt(sideLen2);
    }

    float netDisp = indentDepth - bulgeHeight;
    if(abs(netDisp) > 1e-7 || sideLen2 > 1e-14)
    {
        float3 displacedWS = origPosWS - smoothWS * netDisp + sidePushWS;
        positionOS.xyz = lilTransformWStoOS(displacedWS);
    }

    if(W > 0.0001 || bulgeHeight > 0.0)
    {
        float3 gradD_WS = (maxDepth * amt) * gradW_WS;
        if(useBulge && bulgeHeight > 0.0)
        {
            float bulgeCoeff = min(saturate(MCR_INDENT_BULGE) * 0.3638, 0.25);
            gradD_WS -= (maxDepth * amt * bulgeCoeff) * ((1.0 - W) * bulgeGradWS - bulgeSum * gradW_WS);
        }
        gradD_WS *= max(_MCR_IndentNormalStrength, 0.0);

        float3 gradTanWS = gradD_WS - smoothWS * dot(gradD_WS, smoothWS);
        float g2 = dot(gradTanWS, gradTanWS);
        if(g2 > 1e-12)
        {
            gradTanWS *= rsqrt(1.0 + g2 / 0.4225);
        }

        float3 perturbedWS = smoothWS + gradTanWS;
        float pLen2 = dot(perturbedWS, perturbedWS);
        if(pLen2 > 1e-12)
        {
            perturbedWS *= rsqrt(pLen2);
            float3 newNormalOS = mul(perturbedWS, (float3x3)LIL_MATRIX_M);
            float nnLen2 = dot(newNormalOS, newNormalOS);
            if(nnLen2 > 1e-12)
            {
                normalOS = newNormalOS * rsqrt(nnLen2);
            }
        }
    }
}
#endif

lmpV2F lmpVertImpl(lmpAppdata input, bool fromDomain, float3 preSmoothOS, int preHand)
{
    lmpV2F o = (lmpV2F)0;
    LIL_SETUP_INSTANCE_ID(input);
    LIL_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.positionCS = float4(0, 0, 0, 1);
#if defined(LMP_ACTIVE)
    // Hidden by lilToon's Invisible switch or inside World Capture: collapsed.
    // When invoked from lmpDomain, lmpHullConst has already verified activeDraw and culled inactive patches.
    bool activeDraw = fromDomain;
    if(!fromDomain)
    {
        activeDraw = !_Invisible && LMP_IsKeyLight();
    #if defined(LMP_WORLD_CAPTURE)
        if(Macaron_IsWorldCapture()) activeDraw = false;
    #endif
    #if defined(MCR_HIDE_UDIM) || defined(MCR_HIDE_ID)
        if(activeDraw && MCR_VERTEX_HIDDEN(input)) { o.positionCS = 0.0/0.0; return o; }
    #endif
    }
    if(activeDraw)
    {
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE)
        MCR_INDENT_UV6_NOW(input.uv6)
        float2 uvMain = input.uv0 * _MainTex_ST.xy + _MainTex_ST.zw;
        #if defined(LIL_FEATURE_ANIMATE_MAIN_UV)
            uvMain = lilCalcUV(input.uv0, _MainTex_ST, _MainTex_ScrollRotate);
        #endif
    #if defined(LIL_TESSELLATION)
        if(fromDomain)
        {
        #if defined(_MCR_INDENT_BREAST_ON)
            // The arms and layers of the breast profile: the same function as the passes this one has to line up with.
            float unusedShadow = 0.0;
            mcrTessSmoothOS = preSmoothOS;
            mcrTessHand = (float)preHand;
            mcrTessHasPredecoded = true;
            Macaron_IndentOS(input.positionOS, input.normalOS, input.tangentOS, input.uv6, uvMain, true, unusedShadow);
            mcrTessHasPredecoded = false;
        #else
            LMP_IndentOS_Predecoded(input.positionOS, input.normalOS, preSmoothOS, preHand, uvMain);
        #endif
        }
        else
    #endif
        {
            float unusedShadow = 0.0;
            Macaron_IndentOS(input.positionOS, input.normalOS, input.tangentOS, input.uv6, uvMain, true, unusedShadow);
        }
#endif
        lilVertexPositionInputs p = lilGetVertexPositionInputs(input.positionOS);   // same transform as lilToon's passes
        o.positionCS = p.positionCS;
        o.positionWS = p.positionWS;
    #if defined(LMP_FOG)
        o.fog = lilCalcFogFactor(p.positionCS.z);   // same place and depth as in lilToon's passes
    #endif
    #if defined(_MCR_INDENT_ON) && !defined(LIL_LITE) && !defined(LIL_FUR)
        MCR_INDENT_STEP_CS(o.positionCS, p.positionWS, input.uv6)
    #endif
        o.normalWS = lilTransformNormalOStoWS(input.normalOS, true);
        o.uv0 = input.uv0;
    #if defined(MCR_HIDE_UDIM)
        o.udimUV = Macaron_UdimUV(input.uv0, input.uv1, input.uv2, input.uv3);
    #endif
    }
#endif
    return o;   // not this avatar's light: collapsed, nothing is drawn
}

lmpV2F lmpVert(lmpAppdata input)
{
    return lmpVertImpl(input, false, float3(0.0, 1.0, 0.0), 0);
}

#if defined(LIL_TESSELLATION)

struct lmpTessellationFactors
{
    float edge[3] : SV_TessFactor;
    float inside  : SV_InsideTessFactor;
};

#if LMP_INDENT_TESS_AVAILABLE && !defined(MCR_INDENT_HAS_PATCH_HELPER)
float LMP_SegmentCapsuleAxisDist(float3 pA, float3 pB, float3 origin, float3 u1, float halfSeg)
{
    float3 u = pB - pA;
    float3 w0 = pA - origin;
    float a = dot(u, u);
    float s = 0.0;
    float t = 0.0;
    if(a <= 1e-12)
    {
        t = clamp(dot(u1, w0), -halfSeg, halfSeg);
    }
    else if(halfSeg <= 1e-6)
    {
        s = saturate(-dot(u, w0) / a);
    }
    else
    {
        float b = dot(u, u1);
        float d = dot(u, w0);
        float e = dot(u1, w0);
        float denom = a - b * b;
        s = denom > 1e-12 * a ? saturate((b * e - d) / denom) : 0.0;
        t = b * s + e;
        if(t < -halfSeg)
        {
            t = -halfSeg;
            s = saturate((-b * halfSeg - d) / a);
        }
        else if(t > halfSeg)
        {
            t = halfSeg;
            s = saturate((b * halfSeg - d) / a);
        }
    }
    float3 diff = w0 + u * s - u1 * t;
    return sqrt(max(dot(diff, diff), 0.0));
}

void LMP_SortEdgeEndpointsWS(float3 w0, float3 w1, out float3 pA, out float3 pB)
{
    bool swapEnds = (w1.x < w0.x) || (w1.x == w0.x && (w1.y < w0.y || (w1.y == w0.y && w1.z < w0.z)));
    pA = swapEnds ? w1 : w0;
    pB = swapEnds ? w0 : w1;
}

float3 LMP_CalcPatchEdgeFactors(float3 posWS0, float3 posWS1, float3 posWS2, float2 uv6_0, float2 uv6_1, float2 uv6_2)
{
    if(_MCR_IndentTessEnable <= 0.5 || !MCR_IndentActive() || _MCR_IndentMaxDepth <= 0.0)
        return float3(1.0, 1.0, 1.0);

    int count = MCR_IndentTargetCount();
    if(count <= 0)
        return float3(1.0, 1.0, 1.0);

    int hand0 = (_MCR_IndentUV6Ready >= 0.5) ? ((uv6_0.x > 2.0) ? 1 : ((uv6_0.x < -2.0) ? -1 : 0)) : 0;
    int hand1 = (_MCR_IndentUV6Ready >= 0.5) ? ((uv6_1.x > 2.0) ? 1 : ((uv6_1.x < -2.0) ? -1 : 0)) : 0;
    int hand2 = (_MCR_IndentUV6Ready >= 0.5) ? ((uv6_2.x > 2.0) ? 1 : ((uv6_2.x < -2.0) ? -1 : 0)) : 0;

    float3 e0A, e0B, e1A, e1B, e2A, e2B;
    LMP_SortEdgeEndpointsWS(posWS1, posWS2, e0A, e0B);
    LMP_SortEdgeEndpointsWS(posWS2, posWS0, e1A, e1B);
    LMP_SortEdgeEndpointsWS(posWS0, posWS1, e2A, e2B);

    float len0 = length(e0B - e0A);
    float len1 = length(e1B - e1A);
    float len2 = length(e2B - e2A);

    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float selfScale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    float mSoft = max(MCR_INDENT_EDGE_SOFTNESS, 0.001) * selfScale;
    int selfPid = asint(_VRChatContact_Data_MCR_Indent[MCR_INDENT_SELF_INDEX].x);
    bool excludeOwn = _MCR_IndentExcludeOwnHands > 0.5;

    float3 pMax = float3(0.0, 0.0, 0.0);
    for(int i = 0; i < MCR_INDENT_MAX_TARGETS; i++)
    {
        if(i >= count) break;

        uint tags = asuint(_VRChatContact_Data_MCR_Indent[i].y);
        int pid = asint(_VRChatContact_Data_MCR_Indent[i].x);
        bool skip0 = MCR_IndentShouldSkipSelf(tags, pid, selfPid, hand0, excludeOwn);
        bool skip1 = MCR_IndentShouldSkipSelf(tags, pid, selfPid, hand1, excludeOwn);
        bool skip2 = MCR_IndentShouldSkipSelf(tags, pid, selfPid, hand2, excludeOwn);
        if(skip0 && skip1 && skip2) continue;

        float4x4 m = _VRChatContact_Transforms_MCR_Indent[i];
        float3 c0 = m._m00_m10_m20;
        float3 c1 = m._m01_m11_m21;
        float3 c2 = m._m02_m12_m22;
        float ax0 = sqrt(max(dot(c0, c0), MCR_EPS));
        float ax1 = sqrt(max(dot(c1, c1), MCR_EPS));
        float ax2 = sqrt(max(dot(c2, c2), MCR_EPS));
        float maxScale = max(ax0, max(ax1, ax2));
        if(maxScale <= 0.0001) continue;

        float3 u1 = c1 / ax1;
        float3 origin = m._m03_m13_m23;
        float r_i = 0.0;
        float halfSeg = 0.0;
        MCR_IndentTargetShape(tags, maxScale, float3(ax0, ax1, ax2), r_i, halfSeg);

        float rInner = r_i + 1.4 * mSoft;
        if(!(skip1 && skip2))
        {
            float rOuter0 = rInner + max(0.8 * mSoft, 0.5 * len0);
            float d0 = LMP_SegmentCapsuleAxisDist(e0A, e0B, origin, u1, halfSeg);
            pMax.x = max(pMax.x, 1.0 - smoothstep(rInner, rOuter0, d0));
        }
        if(!(skip2 && skip0))
        {
            float rOuter1 = rInner + max(0.8 * mSoft, 0.5 * len1);
            float d1 = LMP_SegmentCapsuleAxisDist(e1A, e1B, origin, u1, halfSeg);
            pMax.y = max(pMax.y, 1.0 - smoothstep(rInner, rOuter1, d1));
        }
        if(!(skip0 && skip1))
        {
            float rOuter2 = rInner + max(0.8 * mSoft, 0.5 * len2);
            float d2 = LMP_SegmentCapsuleAxisDist(e2A, e2B, origin, u1, halfSeg);
            pMax.z = max(pMax.z, 1.0 - smoothstep(rInner, rOuter2, d2));
        }
    }

    float maxFactor = clamp(_MCR_IndentTessMaxFactor, 1.0, 16.0);
    float targetEdge = max(_MCR_IndentTessTargetEdge, 0.002);
    float3 fullFactors = clamp(float3(len0, len1, len2) / targetEdge, 1.0, maxFactor);
    return float3(
        pMax.x < 1e-4 ? 1.0 : lerp(1.0, fullFactors.x, pMax.x),
        pMax.y < 1e-4 ? 1.0 : lerp(1.0, fullFactors.y, pMax.y),
        pMax.z < 1e-4 ? 1.0 : lerp(1.0, fullFactors.z, pMax.z));
}
#endif

struct lmpTessAppdata
{
    float4 positionOS   : POSITION;
    float3 normalOS     : NORMAL;
    float2 uv0          : TEXCOORD0;
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE)
    float2 uv6          : TEXCOORD1;
    float4 smoothHand   : TEXCOORD2;
#endif
#if defined(MCR_HIDE_UDIM) || defined(MCR_HIDE_ID)
    float hidden        : TEXCOORD3;
#endif
#if defined(MCR_HIDE_UDIM)
    float2 udimUV       : TEXCOORD4;
#endif
    LIL_VERTEX_INPUT_INSTANCE_ID
};

lmpTessAppdata lmpVertTess(lmpAppdata input)
{
    lmpTessAppdata o = (lmpTessAppdata)0;
    LIL_SETUP_INSTANCE_ID(input);
    LIL_TRANSFER_INSTANCE_ID(input, o);
    o.positionOS = input.positionOS;
    o.normalOS   = input.normalOS;
    o.uv0        = input.uv0;
#if defined(MCR_HIDE_UDIM) || defined(MCR_HIDE_ID)
    o.hidden     = MCR_VERTEX_HIDDEN(input) ? 1.0 : 0.0;
#endif
#if defined(MCR_HIDE_UDIM)
    o.udimUV     = Macaron_UdimUV(input.uv0, input.uv1, input.uv2, input.uv3);
#endif
#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE)
    MCR_INDENT_UV6_NOW(input.uv6)
    o.uv6        = input.uv6;
    #if defined(LMP_ACTIVE)
        [branch]
        if(MCR_IndentActive())
        {
            int hand = 0;
            float3 smoothOS = MCR_IndentDecodeUV6(input.uv6, input.normalOS, input.tangentOS, hand);
            o.smoothHand = float4(smoothOS, (float)hand);
        }
    #endif
#endif
    return o;
}

[domain("tri")]
#if LMP_INDENT_TESS_AVAILABLE
[partitioning("fractional_odd")]
#else
[partitioning("integer")]
#endif
[outputtopology("triangle_cw")]
[patchconstantfunc("lmpHullConst")]
[outputcontrolpoints(3)]
lmpTessAppdata lmpHull(InputPatch<lmpTessAppdata, 3> input, uint id : SV_OutputControlPointID)
{
    return input[id];
}

lmpTessellationFactors lmpHullConst(InputPatch<lmpTessAppdata, 3> input)
{
    lmpTessellationFactors output = (lmpTessellationFactors)0;
    LIL_SETUP_INSTANCE_ID(input[0]);

#if defined(LMP_ACTIVE)
    if(_Invisible) return output;
    #if defined(LMP_WORLD_CAPTURE)
        if(Macaron_IsWorldCapture()) return output;
    #endif
    if(!LMP_IsKeyLight()) return output;
    #if defined(MCR_HIDE_UDIM) || defined(MCR_HIDE_ID)
        if(input[0].hidden + input[1].hidden + input[2].hidden > 0.0) return output;
    #endif

    LIL_VERTEX_POSITION_INPUTS(input[0].positionOS, vertexInput_0);
    LIL_VERTEX_POSITION_INPUTS(input[1].positionOS, vertexInput_1);
    LIL_VERTEX_POSITION_INPUTS(input[2].positionOS, vertexInput_2);

    #if LMP_INDENT_TESS_AVAILABLE
        if(vertexInput_0.positionCS.w > 0.0 && vertexInput_1.positionCS.w > 0.0 && vertexInput_2.positionCS.w > 0.0)
        {
            float lim0 = vertexInput_0.positionCS.w * 1.25;
            float lim1 = vertexInput_1.positionCS.w * 1.25;
            float lim2 = vertexInput_2.positionCS.w * 1.25;
            bool outOfScreen =
                (vertexInput_0.positionCS.x >  lim0 && vertexInput_1.positionCS.x >  lim1 && vertexInput_2.positionCS.x >  lim2) ||
                (vertexInput_0.positionCS.x < -lim0 && vertexInput_1.positionCS.x < -lim1 && vertexInput_2.positionCS.x < -lim2) ||
                (vertexInput_0.positionCS.y >  lim0 && vertexInput_1.positionCS.y >  lim1 && vertexInput_2.positionCS.y >  lim2) ||
                (vertexInput_0.positionCS.y < -lim0 && vertexInput_1.positionCS.y < -lim1 && vertexInput_2.positionCS.y < -lim2);
            if(outOfScreen)
            {
                output.edge[0] = 0.0;
                output.edge[1] = 0.0;
                output.edge[2] = 0.0;
                output.inside  = 0.0;
                return output;
            }
        }
    #endif

    float4 tessFactor = float4(1.0, 1.0, 1.0, 1.0);
    bool useRim = true;
    #if LMP_INDENT_TESS_AVAILABLE
        useRim = (_MCR_IndentTessMode <= 0.5);
    #endif

    if(useRim)
    {
        LIL_VERTEX_NORMAL_INPUTS(input[0].normalOS, vertexNormalInput_0);
        LIL_VERTEX_NORMAL_INPUTS(input[1].normalOS, vertexNormalInput_1);
        LIL_VERTEX_NORMAL_INPUTS(input[2].normalOS, vertexNormalInput_2);

        tessFactor.x = lilCalcEdgeTessFactor(vertexInput_1.positionWS, vertexInput_2.positionWS, _TessEdge);
        tessFactor.y = lilCalcEdgeTessFactor(vertexInput_2.positionWS, vertexInput_0.positionWS, _TessEdge);
        tessFactor.z = lilCalcEdgeTessFactor(vertexInput_0.positionWS, vertexInput_1.positionWS, _TessEdge);
        tessFactor.xyz = min(tessFactor.xyz, _TessFactorMax);

        float3 nv = float3(
            abs(dot(vertexNormalInput_0.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_0.positionWS))))),
            abs(dot(vertexNormalInput_1.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_1.positionWS))))),
            abs(dot(vertexNormalInput_2.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_2.positionWS))))));
        nv = saturate(1.0 - float3(nv.y + nv.z, nv.z + nv.x, nv.x + nv.y) * 0.5);
        tessFactor.xyz = max(tessFactor.xyz * nv * nv, 1.0);
    }

    #if LMP_INDENT_TESS_AVAILABLE
        #if defined(MCR_INDENT_HAS_PATCH_HELPER)
            float3 indentFactors = MCR_IndentCalcPatchEdgeFactors(
                vertexInput_0.positionWS, vertexInput_1.positionWS, vertexInput_2.positionWS,
                input[0].uv6, input[1].uv6, input[2].uv6);
        #else
            float3 indentFactors = LMP_CalcPatchEdgeFactors(
                vertexInput_0.positionWS, vertexInput_1.positionWS, vertexInput_2.positionWS,
                input[0].uv6, input[1].uv6, input[2].uv6);
        #endif
        tessFactor.xyz = useRim ? max(tessFactor.xyz, indentFactors) : indentFactors;
        tessFactor.w = (tessFactor.x <= 1.0 && tessFactor.y <= 1.0 && tessFactor.z <= 1.0)
            ? 1.0
            : (tessFactor.x + tessFactor.y + tessFactor.z) / 3.0;
    #else
        tessFactor.w = (tessFactor.x + tessFactor.y + tessFactor.z) / 3.0;
        float4 pos[3] = {vertexInput_0.positionCS, vertexInput_1.positionCS, vertexInput_2.positionCS};
        pos[0].xy = pos[0].xy / abs(pos[0].w);
        pos[1].xy = pos[1].xy / abs(pos[1].w);
        pos[2].xy = pos[2].xy / abs(pos[2].w);
        tessFactor = (pos[0].x >  1.01 && pos[1].x >  1.01 && pos[2].x >  1.01) ||
                     (pos[0].x < -1.01 && pos[1].x < -1.01 && pos[2].x < -1.01) ||
                     (pos[0].y >  1.01 && pos[1].y >  1.01 && pos[2].y >  1.01) ||
                     (pos[0].y < -1.01 && pos[1].y < -1.01 && pos[2].y < -1.01) ? 0.0 : tessFactor;
    #endif

    output.edge[0] = tessFactor.x;
    output.edge[1] = tessFactor.y;
    output.edge[2] = tessFactor.z;
    output.inside  = tessFactor.w;
#endif
    return output;
}

[domain("tri")]
lmpV2F lmpDomain(lmpTessellationFactors hsConst, const OutputPatch<lmpTessAppdata, 3> input, float3 bary : SV_DomainLocation)
{
    lmpAppdata output = (lmpAppdata)0;
    LIL_TRANSFER_INSTANCE_ID(input[0], output);

    LIL_TRI_INTERPOLATION(input, output, bary, positionOS);
    LIL_TRI_INTERPOLATION(input, output, bary, normalOS);
    LIL_TRI_INTERPOLATION(input, output, bary, uv0);
#if defined(MCR_HIDE_UDIM)
    output.uv1 = output.uv2 = output.uv3 = bary.x * input[0].udimUV + bary.y * input[1].udimUV + bary.z * input[2].udimUV;
#endif

    float nLen2 = dot(output.normalOS, output.normalOS);
    output.normalOS = nLen2 > 1e-12 ? output.normalOS * rsqrt(nLen2) : float3(0.0, 1.0, 0.0);

#if LMP_INDENT_TESS_AVAILABLE
    if(_MCR_IndentTessMode <= 0.5)
#endif
    {
        float3 pt0 = input[0].normalOS * (dot(input[0].positionOS.xyz, input[0].normalOS) - dot(output.positionOS.xyz, input[0].normalOS) - _TessShrink * 0.01);
        float3 pt1 = input[1].normalOS * (dot(input[1].positionOS.xyz, input[1].normalOS) - dot(output.positionOS.xyz, input[1].normalOS) - _TessShrink * 0.01);
        float3 pt2 = input[2].normalOS * (dot(input[2].positionOS.xyz, input[2].normalOS) - dot(output.positionOS.xyz, input[2].normalOS) - _TessShrink * 0.01);
        output.positionOS.xyz += (pt0 * bary.x + pt1 * bary.y + pt2 * bary.z) * _TessStrength;
    }

#if defined(_MCR_INDENT_ON) && !defined(LIL_LITE)
    float3 interpSmoothOS = input[0].smoothHand.xyz * bary.x + input[1].smoothHand.xyz * bary.y + input[2].smoothHand.xyz * bary.z;
    float sLen2 = dot(interpSmoothOS, interpSmoothOS);
    interpSmoothOS = sLen2 > 1e-12 ? interpSmoothOS * rsqrt(sLen2) : output.normalOS;
    float interpHandF = input[0].smoothHand.w * bary.x + input[1].smoothHand.w * bary.y + input[2].smoothHand.w * bary.z;
    int interpHand = (interpHandF > 0.5) ? 1 : ((interpHandF < -0.5) ? -1 : 0);
    #if defined(_MCR_INDENT_BREAST_ON)
        LIL_TRI_INTERPOLATION(input, output, bary, uv6);
        MCR_INDENT_UV6_TRI(output.uv6.y, input[0].uv6, input[1].uv6, input[2].uv6, bary)
    #endif
    return lmpVertImpl(output, true, interpSmoothOS, interpHand);
#else
    return lmpVertImpl(output, true, float3(0.0, 1.0, 0.0), 0);
#endif
}

#endif // LIL_TESSELLATION

// Shadow factor (multiplied into what Macaron drew).
//   Shadow Color  : brightness and tone of the shadow.
//   Use Base Color: the shadow takes the surface's own hue: the tint becomes the base color normalized to the Shadow
//                   Color's brightness, so a skin turns into a deeper skin tone instead of gray.
//   Saturation    : saturation of that tint at the same brightness. 0 = neutral (plain darkening, the surface keeps its
//                   own color), 1 = the tint as is, above 1 = more vivid.
// The tint is multiplied as is. An earlier version divided a target color by the base color, which overshot into the
// complementary hue (pink / red surfaces turned green) wherever the drawn color was paler than the base texture.
// Every channel stays at or below 1: a shadow never brightens a channel.
float3 LMP_ShadowMultiplier(float3 albedo)
{
    const float3 lumW = float3(0.2126, 0.7152, 0.0722);
    float3 sc = saturate(_lilMCRPCSS_ShadowColor.rgb);
    float scL = dot(sc, lumW);
    float aL = dot(albedo, lumW);
    float3 fromBase = aL > LMP_TINY ? albedo * (scL / aL) : sc;
    float3 tint = lerp(sc, fromBase, saturate(_lilMCRPCSS_AlbedoTint));
    float tL = dot(tint, lumW);
    tint = lerp(tL.xxx, tint, max(_lilMCRPCSS_ShadowSaturation, 0.0));
    return saturate(tint);
}

#if defined(_LMP_PATTERN_ON) && defined(LMP_ACTIVE)
#define LMP_PATTERN_REPEAT 2.0      // tiles per unit of tan(angle from the light axis) at Size 1

// Where the ray from the light through this point meets the pattern. Measured as an angle from the light axis (not as a
// part of the cone), so a wider cone shows more of the pattern instead of stretching it.
float2 LMP_PatternUV(float3 positionWS)
{
    float4 sc = mul(unity_WorldToShadow[0], float4(positionWS, 1.0));
    LMPProjection p = LMP_GetProjection();
    float w = abs(sc.w) > LMP_TINY ? sc.w : LMP_TINY;
    float2 ray = (sc.xy / w - 0.5) * (p.k / max(p.S, LMP_EPS));
    float cs, sn;
    sincos(radians(_lilMCRPCSS_PatternAngle), sn, cs);
    // Leaves: one tile holds whole boughs, so it is drawn at half the size to show them on an avatar.
    float repeat = _lilMCRPCSS_PatternKind < 0.5 ? LMP_PATTERN_REPEAT * 2.0 : LMP_PATTERN_REPEAT;
    ray = float2(ray.x * cs - ray.y * sn, ray.x * sn + ray.y * cs) * (repeat / max(_lilMCRPCSS_PatternSize, 0.05));
    return ray + _lilMCRPCSS_PatternOffset.xy + frac(_lilMCRPCSS_PatternScroll.xy * _Time.y);
}

// Shadow of the pattern (0..1) at the chosen density. The density changes how many figures there are, not their size,
// with one texture read. Bundled textures: R = the figures, G = density / 2.25 at which the figure at this place appears
// (bars: at which the bar is this wide); Leaves has four groups of branches, one per channel, fading in one after another.
// Water and the user's own texture have no such order: the brightness decides. Density 1 shows the user's texture as it is.
// Too small on the screen, the order is only an average and can no longer be compared: the average coverage takes over.
float LMP_PatternShade(float4 t, float2 dx, float2 dy)
{
    int kind = (int)round(_lilMCRPCSS_PatternKind);
    float density = clamp(_lilMCRPCSS_PatternDensity, 0.0, 2.0);
    bool graded = kind == 3 || kind > 6;
    float4 group = t * saturate(density * 2.0 - float4(0.0, 1.0, 2.0, 3.0));
    float figure = graded ? saturate(t.r * max(density, 1.0)) : t.r;
    float a = length(dx), b = length(dy);
    float blur = graded ? 0.0 : saturate(max(min(a, b), max(a, b) * 0.125) * 16.0 - 0.5);
    figure *= lerp(saturate((density - (graded ? 1.0 - t.r : t.g * 2.25)) * 8.0 + 1.0), density * 0.5, blur);
    figure = kind == 0 ? max(max(group.x, group.y), max(group.z, group.w)) : figure;
    return kind >= 3 && kind <= 5 ? 1.0 - figure : figure;      // Water, Stars, Sakura: figures of light
}

// Shadow left in the light gaps of a pattern that lies on the shadow: below this a shadow no longer reads as one.
#define LMP_PATTERN_GAP 0.75

// Pattern Area 0, the lit part: the pattern is one more occluder in front of the light. Overlapping it with the real shadow
// is a union, never twice as dark, and from the terminator on it turns into the plain back shade this material already has,
// so there is no line between the patterned front and the plain back.
// Pattern Area 1, the shadow: the shadow keeps its shape and light comes through the gaps of the pattern. 2, both: the same
// figures run on across the edge of the shadow, dark on the lit part and bright gaps in the shadow.
// Without PCSS shadow on back faces there is nothing to open on the side turned away: the figures are drawn there instead.
float LMP_MergePattern(float shadow, float pattern, float strength)
{
    float open = lmpCone * saturate(lmpNdl * 6.0 + 0.3);
    float backShadow = saturate(_lilMCRPCSS_BackShadow);
    float back = lmpCone * backShadow;
    float shade = pattern * strength;
    float front = max(open, back);
    if(_lilMCRPCSS_PatternArea > 0.5)
    {
        float drawn = (1.0 - backShadow) * (lmpCone - open);
        drawn += _lilMCRPCSS_PatternArea > 1.5 ? front * (1.0 - shadow) : 0.0;
        return saturate(shadow * (1.0 - LMP_PATTERN_GAP * strength * (1.0 - pattern)) + shade * drawn);
    }
    float merged = 1.0 - (1.0 - shadow) * (1.0 - shade * front);
    return lerp(merged, max(shadow, back), 1.0 - smoothstep(-0.02, 0.35, lmpNdl));
}
#endif

// Alpha of a pixel that adds no light. With the transmission compiled in, the destination factor may be SrcAlpha: alpha
// must be 0. Without it the factor is Zero and alpha is not used (ColorMask RGB): unchanged output.
#if defined(_LMP_TRANS_ON)
    #define LMP_NO_LIGHT 0.0
#else
    #define LMP_NO_LIGHT 1.0
#endif

// Limits: only the main texture alpha, the alpha mask, UDIM Discard, ID Mask, Macaron's global mask, the PCSS mask, Tessellation (on ltspass_tess_*),
// and Skin Press vertex displacement are evaluated. lilToon's Dissolve, Parallax and other custom vertex displacements are not reproduced.
float4 lmpFrag(lmpV2F input LIL_VFACE(facing)) : SV_Target
{
    LIL_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
#if defined(LMP_WORLD_CAPTURE)
    // Do not multiply signed owner/depth data in the dedicated capture camera.
    if(Macaron_IsWorldCapture()) discard;
#endif
#if defined(MCR_HIDE_UDIM)
    Macaron_ClipUdim(input.udimUV);
#endif
    // Main texture UV with lilToon's scroll / rotation, like Macaron's own passes.
#if defined(LIL_FEATURE_ANIMATE_MAIN_UV) || defined(LIL_LITE)
    float2 uvMain = lilCalcUV(input.uv0, _MainTex_ST, _MainTex_ScrollRotate);
#else
    float2 uvMain = input.uv0 * _MainTex_ST.xy + _MainTex_ST.zw;
#endif
#if LIL_RENDER == 0 || (!defined(LIL_LITE) && defined(LIL_FEATURE_MAIN_TONE_CORRECTION) && defined(LIL_FEATURE_MainColorAdjustMask))
    // Capture screen-space gradients in uniform control flow for deferred SampleGrad reads.
    float2 dMainX = ddx(uvMain);
    float2 dMainY = ddy(uvMain);
#endif
#if LIL_RENDER != 0
    float4 texColor = LIL_SAMPLE_2D(_MainTex, sampler_MainTex, uvMain);
#endif
    // Where the shadow appears: Macaron's global mask (red channel, its own tiling and amount), when present.
    float mask = 1.0;
#if defined(LMP_GLOBAL_MASK)
    float maskAmount = saturate(LMP_GLOBAL_MASK_AMOUNT);
    // Material-uniform branch keeps implicit texture derivatives valid.
    [branch]
    if(maskAmount > 0.0)
    {
        float maskValue = LIL_SAMPLE_2D(LMP_GLOBAL_MASK, lil_sampler_linear_repeat, uvMain * LMP_GLOBAL_MASK_ST.xy + LMP_GLOBAL_MASK_ST.zw).r;
        mask = lerp(1.0, saturate(maskValue), maskAmount);
    }
#endif
    // PCSS-only mask (red channel, main UV like Macaron's other masks): where this add-on's shadow appears.
    float pcssMaskAmount = saturate(_lilMCRPCSS_MaskAmount);
    [branch]
    if(pcssMaskAmount > 0.0)
    {
        float pcssMask = LIL_SAMPLE_2D(_lilMCRPCSS_Mask, lil_sampler_linear_repeat, uvMain).r;
        mask *= lerp(1.0, saturate(pcssMask), pcssMaskAmount);
    }
#if defined(_LMP_TRANS_ON)
    float through = saturate(_lilMCRPCSS_TransStrength);
    [branch]
    if(_lilMCRPCSS_TransMaskAmount > 0.0)
        through *= lerp(1.0, saturate(LIL_SAMPLE_2D(_lilMCRPCSS_TransMask, lil_sampler_linear_repeat, uvMain).r), saturate(_lilMCRPCSS_TransMaskAmount));
    // Uniform per draw. The PCF type has no blocker distance, so there is no thickness to read.
    if(_lilMCRPCSS_Trans <= 0.5 || _lilMCRPCSS_Mode > 0.5) through = 0.0;
#endif
#if defined(_LMP_PATTERN_ON) && defined(LMP_ACTIVE)
    // Gradients in uniform control flow; the texture itself is read later, only where it can show.
    float2 patternUV = LMP_PatternUV(input.positionWS);
    float2 patternDX = ddx(patternUV);
    float2 patternDY = ddy(patternUV);
#endif
#if defined(_LMP_HALFTONE_ON)
    float3 toneDpx = ddx(input.positionWS);
    float3 toneDpy = ddy(input.positionWS);
    float2 toneDux = ddx(input.uv0);
    float2 toneDuy = ddy(input.uv0);
#endif
    float alpha = 1.0;
#if LIL_RENDER != 0
    float baseAlpha = texColor.a * _Color.a;
// _AlphaMaskMode / _AlphaMaskScale / _AlphaMaskValue / _AlphaMask_ST exist only with LIL_FEATURE_ALPHAMASK. lilToon's
// upload optimization turns that feature off when no material of the avatar uses an alpha mask; using them without
// this guard broke the whole transparent / cutout shader after upload (Unity fell back to Unlit/Texture).
#if !defined(LIL_LITE) && defined(LIL_FEATURE_ALPHAMASK)
    // lilToon's alpha mask, handled like the World Shadow capture pass.
    if(_AlphaMaskMode > 0)
    {
        float alphaMask = 1.0;
#if defined(LIL_FEATURE_AlphaMask)
        alphaMask = LIL_SAMPLE_2D(_AlphaMask, sampler_MainTex, uvMain * _AlphaMask_ST.xy + _AlphaMask_ST.zw).r;
#endif
        alphaMask = saturate(alphaMask * _AlphaMaskScale + _AlphaMaskValue);
        if(_AlphaMaskMode == 1) baseAlpha = alphaMask;
        else if(_AlphaMaskMode == 2) baseAlpha *= alphaMask;
        else if(_AlphaMaskMode == 3) baseAlpha = saturate(baseAlpha + alphaMask);
        else if(_AlphaMaskMode == 4) baseAlpha = saturate(baseAlpha - alphaMask);
    }
#endif
#if LIL_RENDER == 1
    clip(baseAlpha - _Cutoff);
#else
#if !defined(LIL_REFRACTION)
    clip(baseAlpha - _Cutoff);
#endif
    alpha = saturate(baseAlpha);
#endif
#endif
    // No implicit-gradient texture reads occur after this per-pixel early out.
    float weight = LMP_Weight() * alpha * mask;
#if defined(LMP_FOG)
    if(input.fog <= 0.0) weight = 0.0;
#endif
    [branch]
    if(weight <= 0.0) return float4(1.0, 1.0, 1.0, LMP_NO_LIGHT);
    float shadow = 0.0, cast = 0.0, fade = 0.0;
#if defined(LMP_ACTIVE)
    float vface = 1.0;
    LIL_COPY_VFACE(vface);
    float3 orientedNormalWS = vface < 0.0 ? -input.normalWS : input.normalWS;
    lmpScreenPx = LMP_StereoNoisePixel(input.positionCS.xy, input.positionWS);
    shadow = LMP_ShadowAmount(input.positionWS, orientedNormalWS, cast, fade);
    #if defined(_LMP_PATTERN_ON)
    [branch]
    if(_lilMCRPCSS_Pattern > 0.5 && _lilMCRPCSS_Mode < 0.5 && lmpCone > 0.0)
    {
        float pattern = LMP_PatternShade(LIL_SAMPLE_2D_GRAD(_lilMCRPCSS_PatternTex, lil_sampler_linear_repeat, patternUV, patternDX, patternDY), patternDX, patternDY);
        shadow = LMP_MergePattern(shadow, saturate(pattern), saturate(_lilMCRPCSS_PatternStrength));
    }
    #endif
#endif
#if defined(_LMP_HALFTONE_ON) && defined(LMP_ACTIVE)
    [branch]
    if(_lilMCRPCSS_Halftone > 0.5 && _MCR_HalftoneLess + _MCR_HalftoneSoft > 0.0)
    {
        // Less Shadow / Edge Gradient, like the shaded parts of the main pass. The side turned away starts at the terminator;
        // a cast shadow on the lit side has its penumbra as the gradient, gets lighter and thins out toward the terminator,
        // so there is no line between the two.
        float less = saturate(_MCR_HalftoneLess);
        float lead = 0.25 * saturate(4.0 * (less + _MCR_HalftoneSoft));
        shadow *= lmpNdl < 0.0 ? MCR_ToneFade(-lmpNdl, less, _MCR_HalftoneSoft) : (1.0 - less) * smoothstep(0.0, lead, lmpNdl);
    }
#endif
    float amount = shadow * weight;
#if defined(_LMP_TRANS_ON) && defined(LMP_ACTIVE)
    // Only the side turned away from the light: up to 100% on top of what is drawn there.
    float3 glow = lmpThrough * saturate(_lilMCRPCSS_TransColor.rgb) * (through * weight * lmpCone * saturate(0.3 - lmpNdl));
    bool glows = max(glow.r, max(glow.g, glow.b)) > 0.002;
#else
    const bool glows = false;
#endif
    [branch]
    if(amount <= 0.0 && !glows) return float4(1.0, 1.0, 1.0, LMP_NO_LIGHT);
    float3 baseRgb = _Color.rgb;
    bool needAlbedo = _lilMCRPCSS_AlbedoTint > 0.0
                   || (_lilMCRPCSS_PenumbraTint > 0.0 && _lilMCRPCSS_PenumbraAlbedo > 0.0);
    [branch]
    if(needAlbedo)
    {
    #if LIL_RENDER == 0
        float3 texRgb = LIL_SAMPLE_2D_GRAD(_MainTex, sampler_MainTex, uvMain, dMainX, dMainY).rgb;
    #else
        float3 texRgb = texColor.rgb;
    #endif
    #if !defined(LIL_LITE) && defined(LIL_FEATURE_MAIN_TONE_CORRECTION)
        [branch]
        if(any(_MainTexHSVG != float4(0.0, 1.0, 1.0, 1.0)))
        {
            float3 toned = lilToneCorrection(texRgb, _MainTexHSVG);
        #if defined(LIL_FEATURE_MainColorAdjustMask)
            float adjustMask = LIL_SAMPLE_2D_GRAD(_MainColorAdjustMask, sampler_MainTex, uvMain, dMainX, dMainY).r;
            texRgb = lerp(texRgb, toned, adjustMask);
        #else
            texRgb = toned;
        #endif
        }
    #endif
        baseRgb = texRgb * _Color.rgb;
    }
    float3 shadowMul = LMP_ShadowMultiplier(saturate(baseRgb));
    float3 result = lerp(1.0.xxx, shadowMul, amount);
    // Penumbra tint: the edge of a shadow is not a plain fade but a band of two colors, as in hand-drawn animation:
    // Penumbra Color on the side of the light, Penumbra Color 2 on the side of the shadow.
    //   The band is strongest where the shadow is half way and gone in full light and full shadow, so it is exactly
    //   as wide as the penumbra: thin next to the occluder, wide far from it. It reuses the shadow amount: no extra
    //   shadow map read, a few multiplications, skipped entirely at 0.
    //   "Half way" is read from the shadow map's own answer (cast), not from the final amount: the cone edge and the
    //   back-face fade also give in-between amounts, and a pixel fully in shadow there is no penumbra. The band is
    //   then faded like the shadow itself.
    //   Where the color comes from is a blend, every step of it a slider (no switch):
    //     Use Base Color : 0 = the two chosen colors, 1 = the surface's own base color, in between = a mix of both.
    //     Saturation     : saturation of that result. 0 = neutral (no tint), 1 = as is, above 1 = more vivid: a pale
    //                      skin gives a clearly warm edge from its own color alone.
    //   The result is used as a hue (brightest channel = 1) and multiplied: no channel gets brighter, and none gets
    //   darker than the full shadow.
    float penumbraTint = saturate(_lilMCRPCSS_PenumbraTint);
    [branch]
    if(penumbraTint > 0.0 && cast != 1.0)
    {
        float3 albedo = saturate(baseRgb);
        float3 chosen = lerp(saturate(_lilMCRPCSS_PenumbraColor.rgb), saturate(_lilMCRPCSS_PenumbraColor2.rgb), smoothstep(0.25, 0.75, cast));
        float3 hue = lerp(chosen, albedo, saturate(_lilMCRPCSS_PenumbraAlbedo));
        float hueL = dot(hue, float3(0.2126, 0.7152, 0.0722));
        hue = max(lerp(hueL.xxx, hue, max(_lilMCRPCSS_PenumbraSaturation, 0.0)), 0.0);
        float hueMax = max(max(hue.r, hue.g), hue.b);
        // A black surface has no hue to give: no tint there.
        hue = hueMax > 1e-4 ? hue / hueMax : 1.0.xxx;
        float band = 4.0 * cast * (1.0 - cast) * fade;
        // The band never gets darker than the shadow itself: on a vivid base color the hue has channels near 0, and
        // multiplying by it would draw a dark outline around the shadow. Each channel stops at the value this pixel
        // has in full shadow (and never rises above the untinted result).
        float3 full = min(result, lerp(1.0.xxx, shadowMul, fade * weight));
        result = max(result * lerp(1.0.xxx, hue, band * penumbraTint * weight), full);
    }
#if defined(_LMP_HALFTONE_ON)
    [branch]
    if(_lilMCRPCSS_Halftone > 0.5 && amount > 0.0)
    {
        // The shadow drawn as the same screen as the shaded parts. The dots are as much darker as the gaps between them are
        // brighter, so the average, and with it the look from far away, stays that of the plain shadow.
        int kind = (int)round(_MCR_HalftoneKind);
        float density = clamp(_MCR_HalftoneDensity, 0.25, 4.0);
        float dark = MCR_ToneShade(kind, amount * 0.62, density);
        float cell = max(_MCR_HalftoneSize, 0.02) * 0.01 / density;
        float tonePixel;
        float2 tonePos;
        float toneMeter = cell;
        [branch]
        if(_MCR_HalftoneUV > 0.5)
        {
            tonePos = input.uv0;
            tonePixel = max(length(toneDux), length(toneDuy));
            toneMeter = MCR_LookMeter(toneDpx, toneDpy, toneDux, toneDuy);
        }
        else
        {
            tonePos = MCR_ToneView(input.positionWS, LIL_MATRIX_M._m03_m13_m23, toneDpx, toneDpy, _VRChatMirrorMode, _VRChatMirrorCameraPos, tonePixel) / cell;
            tonePixel /= cell;
        }
        float tone = MCR_Halftone(kind, tonePos, radians(_MCR_HalftoneAngle), toneMeter, cell, dark, tonePixel);
        // At most 60% darker, all channels by the same factor: clipping a single channel turned the dots of a tinted
        // shadow edge pure red or blue.
        float3 darker = 1.0 - result;
        // Below LMP_TINY the second limit is always the smaller one, so the clamp only keeps a shade of 0 out of the division.
        float gain = min(1.0 / max(dark, LMP_TINY), 0.6 / max(max(darker.r, max(darker.g, darker.b)), LMP_TINY));
        result = lerp(result, saturate(1.0 - darker * (tone * gain)), saturate(_MCR_HalftoneStrength));
    }
#endif
#if defined(_LMP_TRANS_ON) && defined(LMP_ACTIVE)
    // Blend DstColor SrcAlpha: the pixel becomes dst * (rgb + a). What does not fit into rgb goes into a.
    float3 factor = result * (1.0 + glow);
    #if defined(LMP_FOG)
        factor = lerp(1.0.xxx, factor, saturate(input.fog));
    #endif
    float over = saturate(max(factor.r, max(factor.g, factor.b)) - 1.0);
    return float4(saturate(factor - over), over);
#else
    #if defined(LMP_FOG)
        result = lerp(1.0.xxx, result, saturate(input.fog));
    #endif
    return float4(result, LMP_NO_LIGHT);
#endif
}

#endif

#endif
