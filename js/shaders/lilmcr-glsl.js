// Authentic WebGL2 (GLSL ES 3.00) 1:1 Port of:
// - lilToon Base Cel Shading + Normal Map + Specular + MatCap + Rim + Unity ShadeSH9
// - lilMCR Core (`custom_insert.hlsl`): 4 Screen-Space AO Engines (SSAO, Ray March, GTAO, Soft SSAO),
//   3D Contact Shadow with binary entry refinement & warm penumbra band, 6-tap Hex Depth Rim,
//   9-Kind Micro-Surface Skin/Fabric BRDF + Subsurface Scatter + Sheer Denier + Clearcoat Wetness,
//   Light Adjuster (Temperature, Fixed Brightness), and GT7 ICtCp SDR Tone Mapping
// - lilMCR PCSS (`lilmcr_pcss.hlsl`): 64-tap Vogel Blocker Search, Tent-Integrated Dense Filter,
//   Disc Filter, Albedo-Harmonized Shadow Multiplier, and Dual-Color Hand-Drawn Penumbra Tint
// - lilMCR Contact Indent (`mcr_indent.hlsl`): Per-pixel Pressure Blush, Concave Crease & Hand Shadow

import {
  MCR_GLSL_HELPERS,
  MCR_INDENT_SHARED_GLSL,
  MCR_SKIN_VERT_PARS,
  MCR_EVAL_SKINNED_FRAME
} from './studio-glsl.js';

export const LILMCR_MAIN_VERT = /* glsl */ `
${MCR_SKIN_VERT_PARS}
${MCR_GLSL_HELPERS}
${MCR_INDENT_SHARED_GLSL}

out vec2 vUv;
out vec3 vOrigPosWS;
out vec3 vPosWS;
out vec3 vPosVS;
out vec3 vNormalWS;
out vec3 vTangentWS;
out float vBitanSign;
out vec3 vSmoothWS;
out vec3 vSmoothVS;

void main() {
  ${MCR_EVAL_SKINNED_FRAME}

  // Save undeformed world position & welded smooth normal for per-pixel Contact Indent blush/shadow
  vOrigPosWS = origPosWS;
  vec3 baseSmoothWS = smoothWS;

  mcrApplyIndentWS(posWS, normalWS, tangentWS, smoothWS, true);

  vec4 vp = viewMatrix * vec4(posWS, 1.0);
  vUv = uv;
  vPosWS = posWS;
  vPosVS = vp.xyz;
  vNormalWS = normalWS;
  vTangentWS = tangentWS;
  vBitanSign = bitanSign;
  vSmoothWS = baseSmoothWS;
  vSmoothVS = normalize(mat3(viewMatrix) * normalWS);

  gl_Position = projectionMatrix * vp;
}
`;

export const LILMCR_MAIN_FRAG = /* glsl */ `
precision highp float;
${MCR_GLSL_HELPERS}
${MCR_INDENT_SHARED_GLSL}

// --- Material & lilToon Base Uniforms ---
uniform sampler2D uMainTex;
uniform sampler2D uBumpMap;
uniform sampler2D uSpecMap;
uniform sampler2D uEnvMap;
uniform float uHasBump;
uniform float uHasSpec;
uniform float uHasEnv;

uniform vec4 uBaseColor;
uniform float uOpacity;
uniform int uAlphaMode;        // 0: opaque, 1: cutout, 2: transparent
uniform float uCutoff;

uniform vec3 uShade1Color;
uniform vec3 uShade2Color;
uniform vec4 uShadeParams;     // x: step1, y: feather1, z: step2, w: feather2
uniform vec4 uRimColorPower;   // rgb: rimColor, w: rimPower
uniform vec2 uRimParams;       // x: rimEnable, y: rimInsideMask
uniform vec4 uHighColorPower;  // rgb: highColor, w: highPower
uniform float uMatCapWeight;
uniform float uIsFace;         // 1.0 on face/eye for softened normal lighting

// --- Scene & Spherical Harmonics Lighting ---
uniform vec3 uLightDirWS;
uniform vec3 uLightColor;
uniform vec4 uSHAr;
uniform vec4 uSHAg;
uniform vec4 uSHAb;
uniform vec4 uSHBr;
uniform vec4 uSHBg;
uniform vec4 uSHBb;
uniform vec4 uSHC;

// --- Screen-Space Depth & Noise ---
uniform sampler2D uCameraDepthTex;
uniform sampler2D uBlueNoiseTex;
uniform float uBlueNoiseReady;
uniform vec2 uScreenSize;
uniform mat4 uCamProj;
uniform mat4 uCamView;

// --- lilMCR Core Parameters ---
uniform float uOccEnable;
uniform int uOccMethod;        // 0: SSAO, 1: Ray March, 2: GTAO, 3: Soft SSAO
uniform float uOccAmount;
uniform int uOccQuality;       // 0..3 (governed by FPS guard)

uniform float uContactEnable;
uniform float uContactIntensity;
uniform float uContactLength;
uniform float uContactWarmth;

uniform sampler2D uSkinDetailTex;
uniform vec2 uSkinTexSize;
uniform float uSkinEnable;
uniform int uSkinKind;         // 0..8
uniform float uSkinTiling;
uniform float uSkinDetail;
uniform float uSkinSpecular;
uniform float uSkinScatter;
uniform float uSkinCoat;
uniform float uSkinSheer;

uniform float uDepthRim;
uniform float uLightTemp;
uniform float uFixedBright;
uniform float uGt7Tone;

// --- lilMCR PCSS Parameters ---
uniform sampler2D uPcssDepthTex;
uniform vec2 uPcssMapSize;
uniform mat4 uWorldToShadow;
uniform mat4 uWorldToLight;
uniform vec3 uPcssSpotPosWS;
uniform float uPcssEnable;
uniform int uPcssMode;         // 0: PCSS, 1: PCF
uniform float uPcssStrength;
uniform float uPcssLightSize;
uniform float uPcssPenumbra;
uniform float uPcssBlocker;
uniform float uPcssMinBlur;
uniform int uPcssQuality;      // 0..3
uniform vec3 uPcssShadowColor;
uniform vec3 uPcssPenColor1;
uniform vec3 uPcssPenColor2;

in vec2 vUv;
in vec3 vOrigPosWS;
in vec3 vPosWS;
in vec3 vPosVS;
in vec3 vNormalWS;
in vec3 vTangentWS;
in float vBitanSign;
in vec3 vSmoothWS;
in vec3 vSmoothVS;

layout(location = 0) out vec4 fragColor;

// -----------------------------------------------------------------------------
// Unity ShadeSH9 (Exact L2 Spherical Harmonics evaluation)
// -----------------------------------------------------------------------------
vec3 mcrShadeSH9(vec3 n) {
  vec4 vN = vec4(n, 1.0);
  vec3 x1;
  x1.r = dot(uSHAr, vN);
  x1.g = dot(uSHAg, vN);
  x1.b = dot(uSHAb, vN);

  vec4 vB = vN.xyzz * vN.yzzx;
  vec3 x2;
  x2.r = dot(uSHBr, vB);
  x2.g = dot(uSHBg, vB);
  x2.b = dot(uSHBb, vB);

  float vC = vN.x * vN.x - vN.y * vN.y;
  vec3 x3 = uSHC.rgb * vC;
  return max(x1 + x2 + x3, vec3(0.0));
}

vec3 mcrTemperatureTint(float t) {
  t = clamp(t, -1.0, 1.0);
  vec3 warm = vec3(1.0, 0.71, 0.42);
  vec3 cool = vec3(0.79, 0.86, 1.0);
  vec3 tint = mix(vec3(1.0), warm, saturate(t)) * mix(vec3(1.0), cool, saturate(-t));
  return tint / max(dot(tint, vec3(0.2126, 0.7152, 0.0722)), MCR_EPS);
}

vec3 mcrSafeNorm(vec3 v, vec3 fb) {
  float l2 = dot(v, v);
  return l2 > MCR_EPS ? v * inversesqrt(l2) : fb;
}

void mcrOrthoBasis(vec3 n, out vec3 b1, out vec3 b2) {
  if (n.z < -0.999999) {
    b1 = vec3(0.0, -1.0, 0.0);
    b2 = vec3(-1.0, 0.0, 0.0);
  } else {
    float a = 1.0 / (1.0 + n.z);
    float b = -n.x * n.y * a;
    b1 = vec3(1.0 - n.x * n.x * a, b, -n.x);
    b2 = vec3(b, 1.0 - n.y * n.y * a, -n.y);
  }
}

vec3 mcrAlbedoChroma(vec3 albedo) {
  const vec3 lumW = vec3(0.2126, 0.7152, 0.0722);
  float lum = dot(albedo, lumW);
  vec3 c = max(mix(vec3(lum), albedo, 1.6), vec3(0.0));
  c /= max(dot(c, lumW), 0.02);
  return clamp(c, vec3(0.0), vec3(2.0));
}

// -----------------------------------------------------------------------------
// Screen-Space Depth Reconstruction & Blue-Noise Jitter Helpers
// -----------------------------------------------------------------------------
float mcrLinearEyeDepth(float raw) {
  if (raw >= 0.999999) return 1e6;
  float ndcZ = raw * 2.0 - 1.0;
  float denom = ndcZ + uCamProj[2][2];
  return abs(denom) > 1e-6 ? (-uCamProj[3][2] / denom) : 1e6;
}

bool mcrInsideScreen(vec2 px) {
  return px.x >= 0.0 && px.y >= 0.0 && px.x < uScreenSize.x && px.y < uScreenSize.y;
}

float mcrReadSceneDepthPx(vec2 px) {
  ivec2 ipx = clamp(ivec2(px), ivec2(0), ivec2(max(uScreenSize - 1.0, vec2(0.0))));
  float raw = texelFetch(uCameraDepthTex, ipx, 0).r;
  return mcrLinearEyeDepth(raw);
}

vec3 mcrViewRay(vec2 px) {
  vec2 ndc = (px / max(uScreenSize, vec2(1.0))) * 2.0 - 1.0;
  return vec3(
    (ndc.x + uCamProj[2][0]) / uCamProj[0][0],
    (ndc.y + uCamProj[2][1]) / uCamProj[1][1],
    -1.0
  );
}

vec2 mcrClipToPixel(vec4 clip) {
  vec2 ndc = clip.xy / max(abs(clip.w), 1e-6);
  return (ndc * 0.5 + 0.5) * uScreenSize;
}

vec3 mcrOccNoise(vec2 fragPx) {
  ivec2 ip = ivec2(floor(fragPx)) & 63;
  if (uBlueNoiseReady > 0.5) {
    vec3 bn = texelFetch(uBlueNoiseTex, ip, 0).rgb;
    float elev = bn.b > 0.0 ? bn.b : bn.g;
    return vec3(bn.r, bn.g - 0.5, elev - 0.25) * 0.65;
  }
  vec2 p = floor(fragPx);
  return vec3(
    mcrIgn(p),
    fract(dot(p, vec2(0.75487767, 0.56984029))) - 0.5,
    mcrIgn(p.yx + vec2(17.0, 41.0)) - 0.25
  ) * 0.65;
}

// -----------------------------------------------------------------------------
// 4 Authentic Screen-Space Occlusion Engines (custom_insert.hlsl)
// 0: SSAO, 1: Ray March, 2: GTAO, 3: Soft SSAO
// -----------------------------------------------------------------------------
float mcrCalcSSAO(vec3 posVS, vec3 nView, vec3 nFacet, vec2 centerPx, float focalPx) {
  float viewDepth = max(-posVS.z, 0.05);
  float reach = 0.065;
  float radiusPx = min(reach * focalPx / viewDepth, 96.0);
  if (radiusPx < 1.0) return 0.0;
  float reachCap = radiusPx * viewDepth / max(focalPx, 1.0);
  float invReach = 1.0 / max(reachCap, MCR_TINY);
  float range = max(0.16, reachCap * 1.5);
  float bias = 0.002 + viewDepth * 0.0003;
  float spread = 0.45;

  int samples = uOccQuality == 0 ? 6 : (uOccQuality == 1 ? 12 : (uOccQuality == 2 ? 18 : 24));
  float rotate = mcrOccNoise(centerPx).x * MCR_TWO_PI;
  float invDirLen = inversesqrt(max((1.0 - spread) * (1.0 - spread) + spread * spread, MCR_EPS));
  float sideScale = (1.0 - spread) * invDirLen;
  float normScale = spread * invDirLen;

  vec3 axisT, axisB;
  mcrOrthoBasis(nView, axisT, axisB);
  vec4 clipO = uCamProj * vec4(posVS, 1.0);
  vec4 clipT = uCamProj * vec4(axisT * (reachCap * sideScale), 0.0);
  vec4 clipB = uCamProj * vec4(axisB * (reachCap * sideScale), 0.0);
  vec4 clipN = uCamProj * vec4(nView * (reachCap * normScale), 0.0);
  vec3 facetH = vec3(dot(axisT, nFacet) * sideScale, dot(axisB, nFacet) * sideScale, dot(nView, nFacet) * normScale);
  vec4 clipF = uCamProj * vec4(nFacet * reachCap, 0.0);
  vec2 pxFix = centerPx - mcrClipToPixel(clipO);

  float occ = 0.0;
  float invSamples = 1.0 / float(samples);
  const float kGoldCos = -0.73736888;
  const float kGoldSin = 0.67549029;
  vec2 rot = vec2(cos(rotate), sin(rotate));

  for (int i = 0; i < 24; i++) {
    if (i >= samples) break;
    float r = sqrt((float(i) + 0.5) * invSamples);
    vec3 d = vec3(rot.x, rot.y, 1.0) * r;
    rot = vec2(rot.x * kGoldCos - rot.y * kGoldSin, rot.x * kGoldSin + rot.y * kGoldCos);
    float lift = max(r * 0.2 - dot(d, facetH), 0.0);
    vec4 clip = clipO + clipT * d.x + clipB * d.y + clipN * d.z + clipF * lift;
    vec2 px = mcrClipToPixel(clip) + pxFix;
    if (!mcrInsideScreen(px) || clip.w <= 0.02) continue;
    float sceneDepth = mcrReadSceneDepthPx(px);
    float delta = clip.w - sceneDepth - bias;
    float cover = saturate(delta * invReach);
    cover *= 1.0 - smoothstep(range - reachCap * 0.5, range + reachCap * 0.5, delta);
    occ += cover;
  }
  occ /= float(samples);
  vec3 viewDir = normalize(-posVS);
  occ *= mix(1.0, smoothstep(0.0, 0.35, saturate(dot(nView, viewDir))), 0.65);
  return saturate(occ * 1.5 * uOccAmount);
}

float mcrCalcSoftAO(vec3 posVS, vec3 nView, vec3 nFacet, vec2 centerPx, float focalPx, float centerScene) {
  float viewDepth = max(-posVS.z, 0.05);
  float radius = min(0.075, 110.0 * viewDepth / max(focalPx, 1.0));
  float pxRad = radius * focalPx / viewDepth;
  if (pxRad < 1.0) return 0.0;

  int samples = uOccQuality == 0 ? 8 : (uOccQuality == 1 ? 12 : (uOccQuality == 2 ? 20 : 32));
  vec3 viewRay = mcrViewRay(centerPx);
  float facingRay = abs(dot(nView, viewRay)) * inversesqrt(max(dot(viewRay, viewRay), MCR_EPS));
  float slopePx = viewDepth * length(nView.xy) / (max(focalPx, 1.0) * max(facingRay, 0.05));
  float bias = 0.0015 + viewDepth * 0.0003 + min(slopePx, 0.02) * 0.85;
  float offset = viewDepth - centerScene;
  float depthBias = (offset > 0.0 && offset < 0.01) ? offset * 0.85 : 0.0;

  float invRadius = 1.0 / max(radius, MCR_TINY);
  float rangeEnd = max(0.18, radius * 1.25);
  float rangeStart = max(rangeEnd * 0.25, radius);
  float liftAmount = 0.52;
  float invDirLen = inversesqrt((1.0 - liftAmount) * (1.0 - liftAmount) + liftAmount * liftAmount);
  float sideScale = (1.0 - liftAmount) * invDirLen;
  float normScale = liftAmount * invDirLen;

  vec3 axisT, axisB;
  mcrOrthoBasis(nView, axisT, axisB);
  vec4 clipO = uCamProj * vec4(posVS, 1.0);
  vec4 clipT = uCamProj * vec4(axisT * (radius * sideScale), 0.0);
  vec4 clipB = uCamProj * vec4(axisB * (radius * sideScale), 0.0);
  vec4 clipN = uCamProj * vec4(nView * (radius * normScale), 0.0);
  vec3 facetH = vec3(dot(axisT, nFacet) * sideScale, dot(axisB, nFacet) * sideScale, dot(nView, nFacet) * normScale);
  vec4 clipF = uCamProj * vec4(nFacet * radius, 0.0);
  vec2 pxFix = centerPx - mcrClipToPixel(clipO);

  float rotate = mcrOccNoise(centerPx).x * MCR_TWO_PI;
  vec2 rot = vec2(cos(rotate), sin(rotate));
  const float kGoldCos = -0.73736888;
  const float kGoldSin = 0.67549029;
  float occ = 0.0;
  float invSamples = 1.0 / float(samples);

  for (int i = 0; i < 32; i++) {
    if (i >= samples) break;
    float u = (float(i) + 0.5) * invSamples;
    float len = pow(max(u, 1e-5), 0.95);
    vec3 d = vec3(rot.x, rot.y, 1.0) * len;
    rot = vec2(rot.x * kGoldCos - rot.y * kGoldSin, rot.x * kGoldSin + rot.y * kGoldCos);
    float lift = max(len * 0.2 - dot(d, facetH), 0.0) * 0.85;
    vec4 clip = clipO + clipT * d.x + clipB * d.y + clipN * d.z + clipF * lift;
    vec2 px = mcrClipToPixel(clip) + pxFix;
    if (!mcrInsideScreen(px) || clip.w <= 0.02) continue;
    float sceneDepth = mcrReadSceneDepthPx(px);
    float delta = clip.w - sceneDepth - depthBias - bias;
    occ += smoothstep(0.0, 1.0, delta * invRadius) * (1.0 - smoothstep(rangeStart, rangeEnd, delta));
  }
  occ /= float(samples);
  vec3 viewDir = normalize(-posVS);
  occ *= mix(1.0, smoothstep(0.0, 0.35, saturate(dot(nView, viewDir))), 0.65);
  return saturate(occ * 2.4 * uOccAmount);
}

float mcrCalcRayMarchAO(vec3 posVS, vec3 nView, vec3 nFacet, vec2 centerPx, float focalPx) {
  float viewDepth = max(-posVS.z, 0.05);
  float reach = min(0.095, 120.0 * viewDepth / max(focalPx, 1.0));
  if (reach * focalPx / viewDepth < 1.0) return 0.0;

  int rays = uOccQuality == 0 ? 3 : (uOccQuality == 1 ? 4 : (uOccQuality == 2 ? 6 : 8));
  int steps = uOccQuality == 0 ? 6 : (uOccQuality == 1 ? 8 : (uOccQuality == 2 ? 10 : 14));

  vec3 noise = mcrOccNoise(centerPx);
  vec3 axisA, axisB;
  mcrOrthoBasis(nView, axisA, axisB);
  vec3 origin = posVS + nView * (viewDepth * 0.0005);
  vec4 clipO = uCamProj * vec4(origin, 1.0);
  vec2 pxFix = centerPx - mcrClipToPixel(uCamProj * vec4(posVS, 1.0));

  float invSteps = 1.0 / float(steps);
  float azimuthStep = MCR_TWO_PI / float(rays);
  float opacity = 1.0 - pow(0.45, 7.0 / float(steps));
  float thickness = 0.065;
  float farLimit = max(thickness * 3.0, reach * 2.2);
  float bias = 0.005 * reach;
  float edge = max(viewDepth * 0.0003, thickness * 0.18);
  float occSum = 0.0;

  for (int n = 0; n < 8; n++) {
    if (n >= rays) break;
    float u = fract(float(n) * MCR_GOLDEN_RATIO + 0.25 + noise.z * 0.35);
    float sinT = sqrt(saturate(u)) * 0.92;
    float cosT = sqrt(max(1.0 - sinT * sinT, 0.0));
    float phi = (float(n) + noise.x * float(rays) + 0.5) * azimuthStep;
    vec3 dir = (axisA * cos(phi) + axisB * sin(phi)) * sinT + nView * cosT;
    float below = 0.2 - dot(dir, nFacet);
    if (below > 0.0) dir = normalize(dir + nFacet * below);
    vec4 clipDir = uCamProj * vec4(dir, 0.0);

    float visible = 1.0;
    float rayOcc = 0.0;
    for (int i = 0; i < 14; i++) {
      if (i >= steps) break;
      float f = saturate((float(i) + 0.75 + noise.y * 0.6) * invSteps);
      float x = f * f;
      float dist = reach * x;
      vec4 clip = clipO + clipDir * dist;
      vec2 px = mcrClipToPixel(clip) + pxFix;
      if (clip.w <= 0.01 || !mcrInsideScreen(px)) break;
      float sceneDepth = mcrReadSceneDepthPx(px);
      float gap = clip.w - sceneDepth - bias;
      if (gap > 0.0 && gap < farLimit * 2.0) {
        float hit = smoothstep(0.0, edge, gap);
        hit *= 1.0 - smoothstep(thickness, thickness * 2.0, gap) * 0.5;
        hit *= 1.0 - smoothstep(farLimit, farLimit * 2.0, gap);
        vec3 occVS = mcrViewRay(px) * sceneDepth - posVS;
        float hPlane = dot(occVS, nView);
        hit *= smoothstep(0.0004 * viewDepth, 0.0008 * viewDepth + length(occVS) * 0.08, hPlane);
        float w = hit * opacity * pow(saturate(1.0 - x), 1.8);
        rayOcc += visible * w;
        visible *= (1.0 - w);
        if (visible < 0.03) break;
      }
    }
    occSum += rayOcc;
  }
  return saturate((occSum / float(rays)) * 1.45 * uOccAmount);
}

float mcrGtaoArc(float h, float n, float cosN, float sinN) {
  return (cosN + 2.0 * h * sinN - cos(2.0 * h - n)) * 0.25;
}

float mcrCalcGTAO(vec3 posVS, vec3 nView, vec3 nFacet, vec2 centerPx, float focalPx) {
  float viewDepth = max(-posVS.z, 0.05);
  float reach = min(0.058, 110.0 * viewDepth / max(focalPx, 1.0));
  float reachPx = reach * focalPx / viewDepth;
  if (reachPx < 1.0) return 0.0;

  int slices = uOccQuality == 0 ? 2 : (uOccQuality == 1 ? 3 : (uOccQuality == 2 ? 4 : 6));
  int steps = uOccQuality == 0 ? 3 : (uOccQuality == 1 ? 4 : (uOccQuality == 2 ? 6 : 8));
  steps = min(steps, int(clamp(ceil(reachPx * 0.75), 2.0, 8.0)));

  vec2 noise = mcrOccNoise(centerPx).xy;
  vec3 viewDir = normalize(-posVS);
  vec3 origin = posVS + nFacet * (0.0005 + viewDepth * 0.0004);
  float farDist = max(0.18, reach * 2.5);
  float visibility = 0.0;
  float openSum = 0.0;

  for (int sl = 0; sl < 6; sl++) {
    if (sl >= slices) break;
    float phi = (float(sl) + 0.5 * 0.65 + (noise.x - 0.325) * 0.8) * (MCR_PI / float(slices));
    vec3 dir = vec3(cos(phi), sin(phi), 0.0);
    vec3 orthoDir = dir - dot(dir, viewDir) * viewDir;
    float invOrtho = inversesqrt(max(dot(orthoDir, orthoDir), MCR_EPS));
    orthoDir *= invOrtho;
    vec3 axis = cross(dir, viewDir) * invOrtho;

    vec3 projN = nView - axis * dot(nView, axis);
    float projLen = length(projN);
    if (projLen < 0.001) continue;
    float cosN = clamp(dot(projN, viewDir) / projLen, -1.0, 1.0);
    float n = (dot(orthoDir, projN) >= 0.0 ? 1.0 : -1.0) * acos(clamp(saturate(cosN), -1.0, 1.0));
    float sinN = sin(n);

    vec3 projF = nFacet - axis * dot(nFacet, axis);
    float projFLen = length(projF);
    float cosNf = projFLen > 0.001 ? saturate(dot(projF, viewDir) / projFLen) : saturate(cosN);
    float nf = projFLen > 0.001 ? ((dot(orthoDir, projF) >= 0.0 ? 1.0 : -1.0) * acos(clamp(cosNf, -1.0, 1.0))) : n;

    float lowCos0 = max(-sinN, -sin(nf));
    float lowCos1 = max(sinN, sin(nf));
    float h0Open = clamp(min(n, nf) + MCR_HALF_PI, n - MCR_HALF_PI, n + MCR_HALF_PI);
    float h1Open = clamp(max(n, nf) - MCR_HALF_PI, n - MCR_HALF_PI, n + MCR_HALF_PI);
    float sliceOpen = mcrGtaoArc(h0Open, n, saturate(cosN), sinN) + mcrGtaoArc(h1Open, n, saturate(cosN), sinN);
    openSum += projLen * sliceOpen;

    vec2 baseStepPx = mcrClipToPixel(uCamProj * vec4(posVS + orthoDir * reach, 1.0)) - centerPx;
    float sliceReachPx = length(baseStepPx);
    if (sliceReachPx < 0.5) {
      visibility += projLen * sliceOpen;
      continue;
    }

    float hCos0 = lowCos0;
    float hCos1 = lowCos1;
    float invSteps = 1.0 / float(steps);
    float jitter = ((sl & 1) == 0 ? noise.y : -noise.y) * 0.55;

    for (int side = 0; side < 2; side++) {
      float sgn = side == 0 ? 1.0 : -1.0;
      vec2 stepPx = baseStepPx * sgn;
      float lowC = side == 0 ? lowCos0 : lowCos1;
      float hC = lowC;
      float oDepth = -1.0;

      for (int i = 0; i < 8; i++) {
        if (i >= steps) break;
        float t = saturate((float(i) + 0.5 + jitter) * invSteps);
        float distFrac = min(max(t * t, float(i + 1) / max(sliceReachPx, 1.0)), 1.0);
        vec2 px = centerPx + stepPx * distFrac;
        if (!mcrInsideScreen(px)) break;
        float sceneDepth = mcrReadSceneDepthPx(px);
        vec3 v = mcrViewRay(floor(px) + 0.5) * sceneDepth - origin;
        float dist = length(v);
        float rise = dot(v, nFacet);
        v -= nFacet * clamp(rise, 0.0, dist * 0.08);
        float sampleCos = dot(v, viewDir) * inversesqrt(max(dot(v, v), 1e-12));

        float w = saturate((1.0 - dist / farDist) * 1.6) * (1.0 - smoothstep(0.55, 1.0, distFrac));
        float cand = mix(lowC, sampleCos, w);
        if (cand > hC) {
          hC = cand;
          oDepth = sceneDepth;
        } else if (oDepth > 0.0 && sceneDepth > oDepth + 0.055) {
          hC = mix(hC, max(cand, lowC), 0.25);
        }
      }
      if (side == 0) hCos0 = hC;
      else hCos1 = hC;
    }

    float h0 = clamp(acos(clamp(hCos0, -1.0, 1.0)), n - MCR_HALF_PI, n + MCR_HALF_PI);
    float h1 = clamp(-acos(clamp(hCos1, -1.0, 1.0)), n - MCR_HALF_PI, n + MCR_HALF_PI);
    float sliceArc = mcrGtaoArc(h0, n, saturate(cosN), sinN) + mcrGtaoArc(h1, n, saturate(cosN), sinN);
    visibility += projLen * sliceArc;
  }

  if (openSum <= 1e-5) return 0.0;
  float vis = clamp(visibility / openSum, 0.0, 1.0);
  float rawAo = 1.0 - pow(max(vis, 1e-5), 2.2);
  return saturate(rawAo * uOccAmount);
}

// -----------------------------------------------------------------------------
// 3D Screen-Space Contact Shadow with 3-Step Binary Entry Refinement (custom_insert.hlsl)
// -----------------------------------------------------------------------------
float mcrShadowRayStep(
  vec4 clipO, vec4 clipDir, vec2 pxFix, vec3 posVS, vec3 nView,
  float thickness, float edge, float rejectDist, float depthBias, float t, out bool valid
) {
  vec4 clip = clipO + clipDir * t;
  vec2 px = mcrClipToPixel(clip) + pxFix;
  valid = clip.w >= 0.01 && mcrInsideScreen(px);
  if (!valid) return 0.0;

  float sceneDepth = mcrReadSceneDepthPx(px) + depthBias;
  float diff = clip.w - sceneDepth - 0.001;
  if (diff <= thickness * 0.5 || diff >= rejectDist) return 0.0;

  float h = smoothstep(thickness * 0.5, thickness * 0.5 + edge, diff);
  h *= 1.0 - smoothstep(rejectDist * 0.7, rejectDist, diff);

  vec3 occVS = mcrViewRay(floor(px) + 0.5) * sceneDepth - posVS;
  float occHeight = dot(occVS, nView);
  if (occHeight <= thickness) return 0.0;

  float occLen = length(occVS);
  float tol = thickness + occLen * 0.10;
  return h * smoothstep(tol, tol * 2.0, occHeight);
}

float mcrCalcContactShadow(vec3 posVS, vec3 nView, vec3 lightVS, vec2 centerPx, float focalPx, float centerScene) {
  float viewDepth = max(-posVS.z, 0.05);
  float maxDist = max(uContactLength, 0.005);
  float lengthPx = min(maxDist * focalPx / viewDepth, 220.0);
  if (lengthPx < 1.2) return 0.0;
  maxDist = lengthPx * viewDepth / max(focalPx, 1.0);

  float ndl = dot(nView, lightVS);
  float normalWeight = smoothstep(-0.25, 0.15, ndl);
  if (normalWeight <= 0.001) return 0.0;

  int stepCount = uOccQuality == 0 ? 8 : (uOccQuality == 1 ? 12 : (uOccQuality == 2 ? 16 : 22));
  stepCount = int(clamp(ceil(lengthPx / 4.0), 6.0, float(stepCount)));

  float offset = viewDepth - centerScene;
  float depthBias = (offset > 0.0 && offset < 0.01) ? offset : 0.0;
  float thickness = 0.0035 + viewDepth * 0.001;
  float edge = thickness + maxDist * 0.15;
  float rejectDist = max(maxDist * 2.4, 0.18);

  vec3 originVS = posVS + nView * (0.0012 + viewDepth * 0.0005);
  vec4 clipO = uCamProj * vec4(originVS, 1.0);
  vec4 clipDir = uCamProj * vec4(lightVS * maxDist, 0.0);
  vec2 pxFix = centerPx - mcrClipToPixel(uCamProj * vec4(posVS, 1.0));

  float jitter = (mcrOccNoise(centerPx + vec2(32.0)).x - 0.325) * 0.75;
  float hit = 0.0;
  float prevT = 0.0;
  float entry = -1.0;

  for (int i = 0; i < 24; i++) {
    if (i >= stepCount) break;
    float t = saturate((float(i) + 0.5 + jitter) / float(stepCount));
    bool valid;
    float h = mcrShadowRayStep(clipO, clipDir, pxFix, posVS, nView, thickness, edge, rejectDist, depthBias, t, valid);
    if (!valid) break;

    if (h > 0.5 && entry < 0.0) {
      float hi = t;
      if (t > 0.65) {
        float lo = prevT;
        for (int k = 0; k < 3; k++) {
          float mid = (lo + hi) * 0.5;
          bool mv;
          if (mcrShadowRayStep(clipO, clipDir, pxFix, posVS, nView, thickness, edge, rejectDist, depthBias, mid, mv) > 0.5) hi = mid;
          else lo = mid;
        }
      }
      entry = hi;
    }

    hit = max(hit, h * (1.0 - smoothstep(0.65, 1.0, entry >= 0.0 ? entry : t)));
    if (h > 0.98) break;
    prevT = t;
  }

  return saturate(hit * normalWeight);
}

// -----------------------------------------------------------------------------
// 6-Tap Hexagonal Depth Rim (MCR_CalcDepthRim from custom_insert.hlsl)
// -----------------------------------------------------------------------------
float mcrCalcDepthRim(vec3 posVS, vec3 nView, vec3 lightVS, vec2 centerPx) {
  if (uDepthRim <= MCR_EPS) return 0.0;
  float viewDepth = max(-posVS.z, 0.05);
  vec3 V = normalize(-posVS);
  float graz = saturate(1.0 - saturate(dot(nView, V)));
  if (graz <= 1e-4) return 0.0;
  float fresnel = pow(graz, 2.6);
  if (fresnel * uDepthRim < 0.003) return 0.0;

  float dirSurfaceWeight = smoothstep(-0.35, 0.45, dot(nView, lightVS));
  vec2 light2D = vec2(lightVS.x * uCamProj[0][0], lightVS.y * uCamProj[1][1]);
  float l2Len2 = dot(light2D, light2D);
  vec2 L2D = l2Len2 > 0.0025 ? light2D * inversesqrt(l2Len2) : vec2(0.0, 1.0);

  float resScale = max(uScreenSize.y / 1080.0, 1.0);
  float wPx = 2.8 * resScale;
  float thresh = 0.025 * (1.0 + viewDepth * 0.05);
  float planeD = dot(posVS, nView);

  const vec2 kHex[6] = vec2[6](
    vec2( 1.0,  0.0),
    vec2( 0.5,  0.8660254),
    vec2(-0.5,  0.8660254),
    vec2(-1.0,  0.0),
    vec2(-0.5, -0.8660254),
    vec2( 0.5, -0.8660254)
  );

  float rimSum = 0.0;
  for (int i = 0; i < 6; i++) {
    vec2 dir2D = kHex[i];
    float tapW = l2Len2 > 0.0025 ? smoothstep(-0.2, 0.65, dot(dir2D, L2D)) : 1.0;
    if (tapW <= 0.0) continue;
    vec2 spx = centerPx + dir2D * wPx;
    if (!mcrInsideScreen(spx)) continue;
    float sDepth = mcrReadSceneDepthPx(spx);
    vec3 ray = mcrViewRay(spx);
    float rayDotN = dot(ray, nView);
    float expectedDepth = rayDotN < -0.08 ? min(planeD / rayDotN, viewDepth * 1.25) : (viewDepth * 1.15);
    float stepBehind = sDepth - max(viewDepth, expectedDepth);
    rimSum += smoothstep(thresh * 0.5, thresh * 1.5, stepBehind) * tapW;
  }

  return saturate(rimSum / 2.2) * fresnel * dirSurfaceWeight * uDepthRim;
}

// -----------------------------------------------------------------------------
// lilMCR PCSS Soft Shadow Engine (lilmcr_pcss.hlsl)
// -----------------------------------------------------------------------------
const vec2 LMP_VOGEL_POINTS[64] = vec2[64](
  vec2(0.707106781, 0.000000000), vec2(-0.903088752, 0.827303274),
  vec2(0.138232208, -1.575084714), vec2(1.138284879, 1.484691057),
  vec2(-2.088892749, -0.369495715), vec2(1.978781566, -1.258738858),
  vec2(-0.661863708, 2.462100004), vec2(-1.262245872, -2.430377617),
  vec2(2.738568646, 1.000120877), vec2(-2.849024345, 1.176035834),
  vec2(1.373417995, -2.934914481), vec2(1.014920964, 3.235727961),
  vec2(-3.058983568, -1.772743504), vec2(3.588535934, -0.788929559),
  vec2(-2.190027619, 3.115088927), vec2(-0.505947092, -3.904358787),
  vec2(3.106018903, 2.617756019), vec2(-4.179727820, 0.172844868),
  vec2(3.048790590, -3.033953845), vec2(-0.203975902, 4.411166947),
  vec2(-2.900934035, -3.476288499), vec2(4.595399818, 0.618304546),
  vec2(-3.893672972, 2.709116238), vec2(1.063975413, -4.729477383),
  vec2(2.460919777, 4.294633145), vec2(-4.810862704, -1.534796417),
  vec2(4.673140878, -2.159109615), vec2(-2.024521395, 4.837490374),
  vec2(-1.806840736, -5.023477536), vec2(4.807809276, 2.526849811),
  vec2(-5.340266400, 1.407677085), vec2(3.035444278, -4.720813281),
  vec2(0.965592747, 5.618507867), vec2(-4.576062462, -3.543959980),
  vec2(5.853615441, -0.484960074), vec2(-4.046082171, 4.373696270),
  vec2(0.029472224, -6.041451100), vec2(4.114439562, 4.535569103),
  vec2(-6.178358927, -0.572608917), vec2(5.006298463, -3.799602045),
  vec2(-1.139044548, 6.261196173), vec2(-3.431071528, -5.452315854),
  vec2(6.287361064, 1.723105002), vec2(-5.867884170, 3.011301275),
  vec2(2.318893409, -6.254816812), vec2(2.543291751, 6.247532878),
  vec2(-6.162111385, -2.920339582), vec2(6.586106412, -2.030566998),
  vec2(-3.521252242, 6.008392684), vec2(-1.477145921, -6.878810939),
  vec2(5.793418848, 4.115373379), vec2(-7.121258889, 0.887508781),
  vec2(4.696434097, -5.517563481), vec2(0.266559197, 7.309510667),
  vec2(-5.181815656, -5.258211341), vec2(7.440113047, 0.380417982),
  vec2(-5.794584909, 4.787774612), vec2(1.047802581, -7.510133804),
  vec2(4.337639122, 6.299594181), vec2(-7.517192175, -1.729688354),
  vec2(6.767494003, -3.834191561), vec2(-2.419935178, 7.459484817),
  vec2(-3.280776754, -7.192809179), vec2(7.335806942, 3.112223724)
);

vec2 lmpVogel(int i, float scale, vec2 rot) {
  vec2 p = LMP_VOGEL_POINTS[i] * scale;
  return vec2(p.x * rot.x - p.y * rot.y, p.x * rot.y + p.y * rot.x);
}

float lmpJitter(vec2 fragPx, bool filterStage) {
  ivec2 ip = (ivec2(floor(fragPx)) + ivec2(16, 48)) & 63;
  if (uBlueNoiseReady > 0.5) {
    vec2 bn = texelFetch(uBlueNoiseTex, ip, 0).rg;
    return filterStage ? bn.y : bn.x;
  }
  return mcrIgn(fragPx);
}

float lmpLoadDepth(ivec2 px, ivec2 iSize) {
  if (px.x < 0 || px.y < 0 || px.x >= iSize.x || px.y >= iSize.y) return 1.0;
  return texelFetch(uPcssDepthTex, px, 0).r;
}

vec4 lmpLoadDepth4(ivec2 base, ivec2 iSize) {
  return vec4(
    lmpLoadDepth(base, iSize),
    lmpLoadDepth(base + ivec2(1, 0), iSize),
    lmpLoadDepth(base + ivec2(0, 1), iSize),
    lmpLoadDepth(base + ivec2(1, 1), iSize)
  );
}

float lmpLocalPlaneDeltaPx(vec2 offsetPx, vec2 gradientPx, float zDir) {
  vec2 localOffset = offsetPx * inversesqrt(1.0 + dot(offsetPx, offsetPx) / 2.25);
  return zDir * max(0.0, zDir * dot(gradientPx, localOffset));
}

float lmpCompareDepth(float depth, ivec2 px, vec2 centerPx, float zCompare, vec2 gradientPx, ivec2 iSize, float zDir, float depthWidth) {
  if (px.x < 0 || px.y < 0 || px.x >= iSize.x || px.y >= iSize.y) return 1.0;
  float corr = lmpLocalPlaneDeltaPx((vec2(px) + 0.5) - centerPx, gradientPx, zDir);
  float gap = (depth - zCompare - corr) * zDir;
  if (depthWidth <= 1e-12) return gap > 0.0 ? 0.0 : 1.0;
  return 1.0 - smoothstep(-depthWidth, depthWidth, gap);
}

float lmpPlaneFilter(vec2 tapUV, vec2 centerPx, float zCompare, vec2 gradientPx, vec2 size, ivec2 iSize, float zDir, float depthWidth) {
  vec2 coord = tapUV * size - 0.5;
  ivec2 base = ivec2(floor(coord));
  vec2 f = fract(coord);
  vec4 d = lmpLoadDepth4(base, iSize);
  float corr = lmpLocalPlaneDeltaPx((vec2(base) + 1.0) - centerPx, gradientPx, zDir);
  vec4 gap = (d - vec4(zCompare + corr)) * zDir;
  vec4 lit = depthWidth <= 1e-12 ? step(gap, vec4(0.0)) : (vec4(1.0) - smoothstep(vec4(-depthWidth), vec4(depthWidth), gap));
  if (base.x < 0 || base.y < 0 || base.x + 1 >= iSize.x || base.y + 1 >= iSize.y) {
    if (base.x < 0 || base.y < 0 || base.x >= iSize.x || base.y >= iSize.y) lit.x = 1.0;
    if (base.x + 1 < 0 || base.y < 0 || base.x + 1 >= iSize.x || base.y >= iSize.y) lit.y = 1.0;
    if (base.x < 0 || base.y + 1 < 0 || base.x >= iSize.x || base.y + 1 >= iSize.y) lit.z = 1.0;
    if (base.x + 1 < 0 || base.y + 1 < 0 || base.x + 1 >= iSize.x || base.y + 1 >= iSize.y) lit.w = 1.0;
  }
  return mix(mix(lit.x, lit.y, f.x), mix(lit.z, lit.w, f.x), f.y);
}

float lmpTentIntegral(float x) {
  float a = saturate(x + 1.0);
  float b = saturate(x);
  return 0.5 * a * a + b - 0.5 * b * b;
}

float lmpDenseFilter(vec2 uv, vec2 centerPx, float radius, float zCompare, vec2 gradientPx, vec2 size, ivec2 iSize, float zDir, float depthWidth) {
  vec2 coord = uv * size - 0.5;
  ivec2 base = ivec2(floor(coord));
  vec2 f = fract(coord);
  int reach = min(int(ceil(radius)), 3);
  float sum = 0.0;
  float weightSum = 0.0;
  for (int y = -3; y <= 4; y += 2) {
    if (y < -reach || y > reach + 1) continue;
    float wy0 = lmpTentIntegral(float(y) - f.y + radius) - lmpTentIntegral(float(y) - f.y - radius);
    float wy1 = lmpTentIntegral(float(y + 1) - f.y + radius) - lmpTentIntegral(float(y + 1) - f.y - radius);
    for (int x = -3; x <= 4; x += 2) {
      if (x < -reach || x > reach + 1) continue;
      float wx0 = lmpTentIntegral(float(x) - f.x + radius) - lmpTentIntegral(float(x) - f.x - radius);
      float wx1 = lmpTentIntegral(float(x + 1) - f.x + radius) - lmpTentIntegral(float(x + 1) - f.x - radius);
      vec4 w = vec4(wx0 * wy0, wx1 * wy0, wx0 * wy1, wx1 * wy1);
      if (w.x <= 0.0 && w.y <= 0.0 && w.z <= 0.0 && w.w <= 0.0) continue;
      ivec2 tile = base + ivec2(x, y);
      vec4 d = lmpLoadDepth4(tile, iSize);
      vec4 lit = vec4(
        lmpCompareDepth(d.x, tile, centerPx, zCompare, gradientPx, iSize, zDir, depthWidth),
        lmpCompareDepth(d.y, tile + ivec2(1, 0), centerPx, zCompare, gradientPx, iSize, zDir, depthWidth),
        lmpCompareDepth(d.z, tile + ivec2(0, 1), centerPx, zCompare, gradientPx, iSize, zDir, depthWidth),
        lmpCompareDepth(d.w, tile + ivec2(1, 1), centerPx, zCompare, gradientPx, iSize, depthWidth > 0.0 ? zDir : zDir, depthWidth)
      );
      sum += dot(w, lit);
      weightSum += dot(w, vec4(1.0));
    }
  }
  return sum / max(weightSum, MCR_EPS);
}

vec2 lmpReceiverGradient(vec4 sc, vec3 dxWS, vec3 dyWS, float storedB) {
  if (abs(sc.w) <= MCR_TINY) return vec2(0.0);
  vec4 sx = uWorldToShadow * vec4(dxWS, 0.0);
  vec4 sy = uWorldToShadow * vec4(dyWS, 0.0);
  float invW = 1.0 / sc.w;
  vec2 uv = sc.xy * invW;
  vec2 dx = (sx.xy - uv * sx.w) * invW;
  vec2 dy = (sy.xy - uv * sy.w) * invW;
  float zx = -storedB * sx.w * invW * invW;
  float zy = -storedB * sy.w * invW * invW;
  float det = dx.x * dy.y - dx.y * dy.x;
  float scale = max(length(dx) * length(dy), 1e-20);
  if (abs(det) <= scale * 1e-5) return vec2(0.0);
  return vec2(dy.y * zx - dx.y * zy, dx.x * zy - dy.x * zx) / det;
}

float lmpEvalShadow(vec3 posWS, vec3 N, float ndl, vec2 fragPx) {
  vec2 size = max(uPcssMapSize, vec2(1.0));
  ivec2 iSize = ivec2(size);
  float texel = 1.0 / max(size.x, size.y);

  // Extract row vectors r0, r2, r3 of column-major uWorldToShadow
  vec4 r0 = vec4(uWorldToShadow[0][0], uWorldToShadow[1][0], uWorldToShadow[2][0], uWorldToShadow[3][0]);
  vec4 r2 = vec4(uWorldToShadow[0][2], uWorldToShadow[1][2], uWorldToShadow[2][2], uWorldToShadow[3][2]);
  vec4 r3 = vec4(uWorldToShadow[0][3], uWorldToShadow[1][3], uWorldToShadow[2][3], uWorldToShadow[3][3]);
  float ww = max(dot(r3.xyz, r3.xyz), MCR_EPS);
  float projA = dot(r2.xyz, r3.xyz) / ww;
  float projB = r2.w - projA * r3.w;
  float projK = sqrt(ww);
  float projS = length(r0.xyz - 0.5 * r3.xyz);

  vec4 sc = uWorldToShadow * vec4(posWS, 1.0);
  float texelMeters = texel * abs(sc.w) / max(projS, MCR_EPS);
  sc += uWorldToShadow * vec4(N * (texelMeters * 1.15 * (0.5 + saturate(1.0 - max(ndl, 0.0)))), 0.0);

  if (abs(sc.w) <= MCR_TINY) return 1.0;
  float wSign = sc.w >= 0.0 ? 1.0 : -1.0;
  float wR = abs(sc.w);
  vec2 uv = sc.xy / sc.w;
  if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) return 1.0;

  vec2 stored = vec2(projA, projB);
  float depthBiasMeters = 0.0025;
  float wBiased = max(wR - depthBiasMeters * projK, MCR_TINY);
  float zCompare = stored.x + stored.y / (wBiased * wSign);
  float zDir = stored.y * wSign >= 0.0 ? 1.0 : -1.0;

  int q = clamp(uPcssQuality, 0, 3);
  int nBlocker = q == 0 ? 9 : (q == 1 ? 13 : (q == 2 ? 21 : 33));
  int nFilter  = q == 0 ? 16 : (q == 1 ? 32 : (q == 2 ? 48 : 64));

  vec3 refAxis = abs(N.z) < 0.9 ? vec3(0.0, 0.0, 1.0) : vec3(0.0, 1.0, 0.0);
  vec3 tanP = normalize(cross(refAxis, N));
  vec3 bitanP = cross(N, tanP);
  float planeFacing = abs(ndl);
  vec2 gradient = planeFacing > 0.05
    ? lmpReceiverGradient(sc, tanP, bitanP, stored.y) * smoothstep(0.05, 0.2, planeFacing)
    : vec2(0.0);
  vec2 centerPx = uv * size;
  vec2 gradientPx = gradient / size;

  float unbiasedDepth = stored.x + stored.y / (wR * wSign);
  float depthWidth = min(0.25 * (abs(gradientPx.x) + abs(gradientPx.y)), 0.5 * abs(zCompare - unbiasedDepth));

  float lightSize = max(uPcssLightSize, 0.0);
  float minFilterUV = min(texel * max(uPcssMinBlur, 0.0), 0.12);
  float filterUV = minFilterUV;

  if (uPcssMode == 1 && lightSize > 0.0) {
    float wRef = max(wR - 0.1 * projK, wR * 0.1);
    filterUV = clamp(lightSize * (wR - wRef) / wRef * projS / wR, minFilterUV, 0.12);
  } else if (lightSize > 0.0) {
    float wMin = max(wR - max(uPcssBlocker, 0.01) * projK, wR * 0.1);
    float searchUV = clamp(lightSize * projS * (wR - wMin) / max(wR * wMin, MCR_EPS), texel * 1.5, 0.12);
    float searchPx = searchUV / texel;
    int outerPairs = max((nBlocker - 5) >> 1, searchPx > 6.0 ? 8 : 0);
    nBlocker = 5 + outerPairs * 2;
    float outerScale = outerPairs > 0 ? inversesqrt(float(outerPairs)) : 1.0;
    float localRadius = min(searchUV, texel * 1.5);
    float bJitter = (lmpJitter(fragPx, false) - 0.5) * (MCR_TWO_PI / max(float((nBlocker - 5) >> 1), 1.0)) * 0.25;
    vec2 bRot = vec2(cos(bJitter), sin(bJitter));

    float distanceSum = 0.0;
    float blockerCount = 0.0;
    bool allInside = true;

    for (int i = 0; i < 33; i++) {
      if (i >= nBlocker) break;
      vec2 offset = vec2(0.0);
      if (i > 0 && i < 5) {
        vec2 axis = i <= 2 ? vec2(1.0, 0.0) : vec2(0.0, 1.0);
        offset = axis * (((i & 1) != 0) ? 1.0 : -1.0) * localRadius;
      } else if (i >= 5) {
        int pair = (i - 5) >> 1;
        offset = lmpVogel(pair, outerScale, bRot) * searchUV;
        if (((i - 5) & 1) != 0) offset = -offset;
      }
      vec2 suv = uv + offset;
      if (suv.x < 0.0 || suv.y < 0.0 || suv.x >= 1.0 || suv.y >= 1.0) {
        allInside = false;
        continue;
      }
      vec2 sCoord = suv * size - 0.5;
      ivec2 sBase = ivec2(floor(sCoord));
      vec2 sf = fract(sCoord);
      vec4 depths = lmpLoadDepth4(sBase, iSize);
      float tileDelta = lmpLocalPlaneDeltaPx((vec2(sBase) + 1.0) - centerPx, gradientPx, zDir);

      vec4 bw = vec4((1.0 - sf.x) * (1.0 - sf.y), sf.x * (1.0 - sf.y), (1.0 - sf.x) * sf.y, sf.x * sf.y);
      vec4 gap4 = (depths - vec4(zCompare + tileDelta)) * zDir;
      vec4 hit4 = depthWidth > 1e-12 ? smoothstep(vec4(-depthWidth), vec4(depthWidth), gap4) : step(vec4(0.0), gap4);
      vec4 den4 = depths - vec4(stored.x);
      vec4 safeDen = vec4(
        abs(den4.x) > 1e-10 ? den4.x : -zDir,
        abs(den4.y) > 1e-10 ? den4.y : -zDir,
        abs(den4.z) > 1e-10 ? den4.z : -zDir,
        abs(den4.w) > 1e-10 ? den4.w : -zDir
      );
      vec4 dist4 = (stored.y / safeDen) * wSign;
      vec4 valid4 = step(vec4(1e-5), dist4) * step(dist4, vec4(wR - 1e-5));
      vec4 mass4 = bw * hit4 * valid4;
      distanceSum += dot(dist4, mass4);
      blockerCount += dot(mass4, vec4(1.0));
    }

    if (blockerCount > MCR_EPS) {
      float wB = max(distanceSum / blockerCount, MCR_TINY);
      float penumbra = clamp(lightSize * max(wR - wB, 0.0) / wB * projS / wR, minFilterUV, 0.12);
      filterUV = mix(minFilterUV, penumbra, smoothstep(0.0, 1.0, blockerCount));
    } else if (allInside) {
      return 1.0;
    }
  }

  float radiusPx = filterUV / texel;
  float dense = 0.0;
  float denseBlend = smoothstep(2.0, 3.0, radiusPx);
  if (denseBlend < 1.0) {
    dense = lmpDenseFilter(uv, centerPx, max(radiusPx, 1.0), zCompare, gradientPx, size, iSize, zDir, depthWidth);
    if (radiusPx <= 2.0) return dense;
  }

  int pairCount = nFilter >> 1;
  float filterScale = inversesqrt(float(pairCount));
  vec2 filterRot = vec2(0.267498829, 0.963558185);
  float tapSpacing = radiusPx * inversesqrt(float(nFilter));
  float jitterMix = smoothstep(1.6, 3.5, tapSpacing);
  if (jitterMix > 0.0) {
    float ang = 1.3 + jitterMix * (lmpJitter(fragPx, true) - 0.5) * (MCR_TWO_PI / sqrt(float(nFilter)));
    filterRot = vec2(cos(ang), sin(ang));
  }

  float disc = 0.0;
  float weightSum = 0.0;
  for (int pair = 0; pair < 32; pair++) {
    if (pair >= pairCount) break;
    vec2 o = lmpVogel(pair, filterScale, filterRot);
    float rw = 1.0 - 0.75 * (float(pair) + 0.5) / float(pairCount);
    float wgt = rw * rw;
    for (int side = 0; side < 2; side++) {
      weightSum += wgt;
      vec2 tapUV = uv + (side == 0 ? o : -o) * filterUV;
      disc += lmpPlaneFilter(tapUV, centerPx, zCompare, gradientPx, size, iSize, zDir, depthWidth) * wgt;
    }
  }
  float lit = disc / max(weightSum, MCR_EPS);
  return mix(dense, lit, denseBlend);
}

// -----------------------------------------------------------------------------
// 9-Kind Micro-Surface Skin & Fabric BRDF (Macaron_SkinBegin / Macaron_SkinEnd)
// -----------------------------------------------------------------------------
struct McrSkinBrdf {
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

McrSkinBrdf mcrGetSkinBrdf(int kind) {
  McrSkinBrdf b = McrSkinBrdf(0.42, 0.80, 0.028, 0.30, 0.10, 0.20, 4.0, 0.0, false);
  if (kind == 1)      b = McrSkinBrdf(0.56, 0.94, 0.022, 0.25, 0.12, 0.30, 2.8, 0.0, false);
  else if (kind == 2) b = McrSkinBrdf(0.22, 0.82, 0.040, 0.00, 0.00, 0.22, 3.5, 0.0, false);
  else if (kind == 3) b = McrSkinBrdf(0.28, 0.74, 0.036, 0.20, 0.08, 0.42, 2.4, 0.0, false);
  else if (kind == 4) b = McrSkinBrdf(0.18, 0.62, 0.045, 0.18, 0.06, 0.34, 3.0, 0.0, false);
  else if (kind == 5) b = McrSkinBrdf(0.60, 0.96, 0.018, 0.35, 0.16, 0.40, 2.2, 0.0, false);
  else if (kind == 6) b = McrSkinBrdf(0.20, 0.72, 0.048, 0.35, 0.14, 0.22, 4.0, 0.0, false);
  else if (kind == 7) b = McrSkinBrdf(0.12, 0.54, 0.220, 0.25, 0.10, 0.25, 4.0, 0.0, true);
  else if (kind == 8) b = McrSkinBrdf(0.18, 0.58, 0.055, 0.20, 0.08, 0.24, 3.2, 0.16, false);
  return b;
}

// -----------------------------------------------------------------------------
// Main Fragment Entry Point
// -----------------------------------------------------------------------------
void main() {
  // 1. Evaluate all screen-space derivatives in UNIFORM control flow (strict ANGLE/D3D11 compliance)
  vec3 dpxWS = dFdx(vPosWS);
  vec3 dpyWS = dFdy(vPosWS);
  vec3 dpxVS = dFdx(vPosVS);
  vec3 dpyVS = dFdy(vPosVS);
  vec2 dux = dFdx(vUv);
  vec2 duy = dFdy(vUv);

  float faceSign = gl_FrontFacing ? 1.0 : -1.0;
  vec3 geomN = normalize(vNormalWS) * faceSign;
  vec3 dNdx = dFdx(geomN);
  vec3 dNdy = dFdy(geomN);
  float geoVar = min(2.0 * (dot(dNdx, dNdx) + dot(dNdy, dNdy)), 0.18);

  vec4 baseSample = texture(uMainTex, vUv) * uBaseColor;
  float alpha = (uAlphaMode == 0 ? 1.0 : baseSample.a) * uOpacity;
  if (uAlphaMode == 1 && baseSample.a < uCutoff) discard;
  if (uAlphaMode == 2 && alpha < 0.005) discard;

  vec3 albedo = baseSample.rgb;
  vec3 T_ws = mcrSafeNorm(vTangentWS - geomN * dot(geomN, vTangentWS), vec3(1.0, 0.0, 0.0));
  vec3 B_ws = cross(geomN, T_ws) * vBitanSign * faceSign;

  vec3 N = geomN;
  if (uHasBump > 0.5) {
    vec3 nTex = textureGrad(uBumpMap, vUv, dux, duy).xyz * 2.0 - 1.0;
    N = mcrSafeNorm(T_ws * (nTex.x * 0.38) + B_ws * (nTex.y * 0.38) + geomN * max(nTex.z, 0.1), geomN);
  }

  vec3 L = mcrSafeNorm(uLightDirWS, vec3(0.0, 0.7, 0.7));
  vec3 V = mcrSafeNorm(cameraPosition - vPosWS, vec3(0.0, 0.0, 1.0));

  // --- Light Adjuster (Macaron_Adjust) ---
  vec3 dirLightCol = uLightColor;
  vec3 indLightCol = mcrShadeSH9(mix(N, vec3(0.0, 1.0, 0.0), uIsFace * 0.45));
  if (uVanillaMode < 0.5) {
    float fixedAmt = saturate(uFixedBright);
    if (fixedAmt > 0.0) {
      dirLightCol = mix(dirLightCol, vec3(0.85), fixedAmt);
      indLightCol = mix(indLightCol, vec3(0.35), fixedAmt);
    }
    if (abs(uLightTemp) > 1e-4) {
      vec3 tempTint = mcrTemperatureTint(uLightTemp);
      dirLightCol *= tempTint;
      indLightCol *= tempTint;
    }
  }

  // --- lilToon 3-Tier Cel Shading ---
  // Face uses softened normal to prevent harsh nose/cheek polygon shadows (matching lilToon Face Shadow smoothing)
  vec3 shadeN = uIsFace > 0.5 ? mcrSafeNorm(mix(N, normalize(vec3(N.x * 0.55, N.y * 0.35 + 0.15, max(N.z, 0.35))), 0.45), N) : N;
  float ln = dot(shadeN, L) * 0.5 + 0.5;
  float s1 = smoothstep(uShadeParams.x - uShadeParams.y, uShadeParams.x + uShadeParams.y, ln);
  float s2 = smoothstep(uShadeParams.z - uShadeParams.w, uShadeParams.z + uShadeParams.w, ln);

  vec3 c2 = albedo * uShade2Color;
  vec3 c1 = albedo * uShade1Color;
  vec3 celAlbedo = mix(mix(c2, c1, s2), albedo, s1);

  vec3 totalLight = clamp(dirLightCol * 0.78 + indLightCol * 0.62, vec3(0.14), vec3(1.55));
  vec3 col = celAlbedo * totalLight;
  float shadowmix = s1;

  // --- Macaron_SkinBegin (9-Kind Micro-Surface Detail, Capillaries, Wetness, Scatter, Sheer Denier) ---
  bool skinOn = (uVanillaMode < 0.5) && (uSkinEnable > 0.5) && (uIsFace < 0.85 || uSkinKind == 0);
  vec3 skinDetailN = N;
  vec3 skinAnisoT = T_ws;
  vec3 skinAnisoB = B_ws;
  float skinCavity = 0.0;
  float skinSpecVar = geoVar;

  if (skinOn) {
    int kind = clamp(uSkinKind, 0, 8);
    McrSkinBrdf brdf = mcrGetSkinBrdf(kind);
    float tiling = max(uSkinTiling, 1.0);
    vec2 uvFine = vUv * tiling;

    vec3 px = cross(dpyWS, N);
    vec3 py = cross(N, dpxWS);
    vec3 dT = px * dux.x + py * duy.x;
    vec3 dB = px * dux.y + py * duy.y;
    float frameSign = dot(cross(dpxWS, dpyWS), N) < 0.0 ? -1.0 : 1.0;
    float fScale = frameSign * inversesqrt(max(max(dot(dT, dT), dot(dB, dB)), 1e-20));
    dT *= fScale;
    dB *= fScale;

    vec2 uvWide = vec2(uvFine.x * 0.8 - uvFine.y * 0.6, uvFine.x * 0.6 + uvFine.y * 0.8) * 0.31 + 0.37;
    vec2 duWide = vec2(dux.x * 0.8 - dux.y * 0.6, dux.x * 0.6 + dux.y * 0.8) * (tiling * 0.31);
    vec2 dvWide = vec2(duy.x * 0.8 - duy.y * 0.6, duy.x * 0.6 + duy.y * 0.8) * (tiling * 0.31);

    vec4 wide = kind == 2 ? vec4(0.5, 0.5, 0.0, 0.5) : textureGrad(uSkinDetailTex, uvWide, duWide, dvWide);
    vec4 tFine = textureGrad(uSkinDetailTex, uvFine, dux * tiling, duy * tiling);
    if (kind == 2) tFine = vec4(tFine.r * tFine.a, tFine.g, 0.0, 0.5);

    vec3 fine = vec3(tFine.xy * 2.0 - 1.0, tFine.b);
    vec2 wSlope = wide.xy * 2.0 - 1.0;
    vec2 slope = fine.xy + vec2(wSlope.x * 0.8 + wSlope.y * 0.6, wSlope.y * 0.8 - wSlope.x * 0.6) * 0.35;

    float detailAmt = uSkinDetail * (uIsFace > 0.5 ? 0.45 : 1.0);
    vec3 bend = (dT * slope.x + dB * slope.y) * detailAmt;
    skinDetailN = mcrSafeNorm(N + bend, N);
    vec3 fbT = abs(skinDetailN.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    skinAnisoT = mcrSafeNorm(dT - skinDetailN * dot(dT, skinDetailN), mcrSafeNorm(cross(fbT, skinDetailN), vec3(1.0, 0.0, 0.0)));
    skinAnisoB = cross(skinDetailN, skinAnisoT);

    vec2 txX = dux * tiling * max(uSkinTexSize, vec2(64.0));
    vec2 txY = duy * tiling * max(uSkinTexSize, vec2(64.0));
    float texelsPerPx = sqrt(max(max(dot(txX, txX), dot(txY, txY)), 0.0));
    skinSpecVar = saturate(geoVar + saturate(dot(slope, slope) * detailAmt * detailAmt * 0.25) * smoothstep(0.5, 4.0, texelsPerPx));
    skinCavity = fine.z * min(detailAmt, 2.5);

    float variation = wide.a * 2.0 - 1.0;
    float mottle = saturate(-variation);
    float vessel = saturate(variation);
    float varAmt = uIsFace > 0.5 ? 0.14 : 0.28;
    col *= mix(vec3(1.0), vec3(0.92, 0.86, 0.84), mottle * varAmt);
    if (kind == 0) {
      col *= mix(vec3(1.0), vec3(1.0, 0.55, 0.55), vessel * varAmt * 0.55);
    }
    col *= max(1.0 - skinCavity * brdf.cavityDark, 0.25);
    col *= clamp(1.0 + (dot(skinDetailN, L) - dot(N, L)) * (0.9 * mix(0.25, 1.0, shadowmix)), 0.65, 1.35);

    // Clearcoat wetness darkening
    float wet = saturate(uSkinCoat * 0.55);
    if (wet > 0.001) {
      vec3 satC = saturate3(col);
      vec3 wetCol = pow(max(satC, vec3(1e-4)), vec3(1.45)) * 0.82 + max(col - vec3(1.0), vec3(0.0)) * 0.82;
      col = mix(col, min(col, wetCol), wet);
    }

    // Subsurface scatter along terminator & thin backlit rims
    float scatter = saturate(uSkinScatter) * (kind == 0 ? 1.0 : 0.35);
    if (scatter > 0.001) {
      float edgeS = dot(N, L) + 0.08;
      float bandS = exp(-(edgeS * edgeS) / (0.38 * 0.38));
      float vlBack = saturate(dot(V, -L));
      float nvInv = 1.0 - saturate(dot(N, V));
      float through = (vlBack * vlBack * vlBack) * (nvInv * nvInv);
      col += albedo * vec3(1.0, 0.46, 0.36) * dirLightCol * (bandS * 0.35 + through * 0.6) * scatter * 0.55;
    }

    // Sheer / Denier Fresnel (Stocking / Fabric yarn density)
    float sheer = saturate(uSkinSheer) * (kind == 3 || kind == 1 || kind == 4 ? 1.0 : 0.25);
    if (sheer > 0.001) {
      float grazSheer = saturate(1.0 - saturate(dot(N, V)));
      float edgeW = pow(max(grazSheer, 1e-4), 2.3);
      float baseLuma = max(dot(max(albedo, vec3(0.0)), vec3(0.299, 0.587, 0.114)), 0.04);
      float colLuma = dot(max(col, vec3(0.0)), vec3(0.299, 0.587, 0.114));
      float illum = clamp(colLuma / baseLuma, 0.05, 2.0);
      vec3 colRatio = clamp(col / max(albedo, vec3(0.04)), vec3(0.0), vec3(2.0));
      vec3 sheerShade = vec3(0.18, 0.15, 0.20) * mix(vec3(illum), colRatio, 0.35);
      col = mix(col, sheerShade, saturate(edgeW * sheer));
    }
  }

  // --- lilToon Specular, MatCap & Rim Light (Bracketed for Occlusion-on-Reflections) ---
  vec3 specStart = col;

  if (uHighColorPower.w > 0.001) {
    vec3 H = mcrSafeNorm(L + V, N);
    float specMask = uHasSpec > 0.5 ? textureGrad(uSpecMap, vUv, dux, duy).r : 1.0;
    float nh = pow(max(dot(skinDetailN, H), 1e-5), 24.0);
    col += uHighColorPower.rgb * dirLightCol * (nh * specMask * uHighColorPower.w * mix(0.25, 1.0, shadowmix));
  }

  if (uHasEnv > 0.5 && uMatCapWeight > 0.001) {
    vec3 nVS = normalize(mat3(uCamView) * skinDetailN);
    vec2 mcUv = nVS.xy * 0.49 + 0.5;
    vec3 mc = textureLod(uEnvMap, mcUv, 0.0).rgb;
    col += mc * uMatCapWeight * mix(0.35, 1.0, shadowmix);
  }

  if (uRimParams.x > 0.5) {
    float rimFres = pow(saturate(1.0 - saturate(dot(skinDetailN, V))), max(uRimColorPower.w * 8.0, 1.2));
    float rimStep = smoothstep(uRimParams.y, min(uRimParams.y + 0.35, 1.0), rimFres);
    col += uRimColorPower.rgb * dirLightCol * rimStep * 0.42;
  }

  // --- Macaron_SkinEnd (9-Kind Micro Highlight + Clearcoat GGX) ---
  if (skinOn) {
    int kind = clamp(uSkinKind, 0, 8);
    McrSkinBrdf brdf = mcrGetSkinBrdf(kind);
    vec3 H = mcrSafeNorm(L + V, N);
    float aniso = (kind == 4 || kind == 7) ? 0.68 : (kind == 8 ? -0.68 : 0.0);
    vec3 NdSpec = skinDetailN;
    vec3 aT = skinAnisoT;
    vec3 aB = skinAnisoB;
    if (brdf.tangentShift > 0.0) {
      vec3 strandAxis = aniso <= 0.0 ? aB : aT;
      NdSpec = mcrSafeNorm(skinDetailN + strandAxis * (brdf.tangentShift * (0.65 - skinCavity * 0.5)), skinDetailN);
      aT = mcrSafeNorm(skinAnisoT - NdSpec * dot(skinAnisoT, NdSpec), skinAnisoT);
      aB = cross(NdSpec, aT);
    }

    float nh = saturate(dot(NdSpec, H));
    float lh = max(saturate(dot(L, H)), 0.32);
    float nlD = saturate(dot(skinDetailN, L));
    float nvD = saturate(dot(skinDetailN, V));
    float rough = saturate(mix(brdf.roughMax, brdf.roughMin, 0.58) + skinCavity * brdf.cavityRough);
    float a = rough * rough;
    float lobe;
    if (abs(aniso) < 0.001) {
      float a2 = saturate(a * a + skinSpecVar);
      float d = nh * nh * (a2 - 1.0) + 1.0;
      lobe = a2 / (max(d * d, MCR_EPS) * (lh * lh) * (a * 4.0 + 2.0));
    } else {
      float aspect = sqrt(max(1.0 - 0.9 * abs(aniso), 0.1));
      float aTv = max(sqrt(saturate((aniso >= 0.0 ? a / aspect : a * aspect) * (aniso >= 0.0 ? a / aspect : a * aspect) + skinSpecVar)), 0.04);
      float aBv = max(sqrt(saturate((aniso >= 0.0 ? a * aspect : a / aspect) * (aniso >= 0.0 ? a * aspect : a / aspect) + skinSpecVar)), 0.04);
      float th = dot(aT, H) / aTv;
      float bh = dot(aB, H) / aBv;
      float dAniso = th * th + bh * bh + nh * nh;
      lobe = 1.0 / (max(aTv * aBv * dAniso * dAniso, MCR_EPS) * (lh * lh) * (a * 4.0 + 2.0));
    }

    float lit = mix(0.15, 1.0, shadowmix);
    vec3 specCol = brdf.isMetal ? max(saturate3(albedo), vec3(0.15)) : mix(vec3(1.0), saturate3(mcrAlbedoChroma(albedo) * 0.5 + 0.5), 0.25);
    vec3 highlight = dirLightCol * specCol * (min(lobe, 14.0) * brdf.f0 * nlD * lit * max(uSkinSpecular, 0.0) * 1.4);
    float nv1 = max(1.0 - nvD, 1e-4);
    highlight += dirLightCol * specCol * (pow(nv1, brdf.sheenPow) * 0.45 * brdf.sheenScale * mix(0.4, 1.0, ln));

    vec3 coatAdd = vec3(0.0);
    float coat = saturate(uSkinCoat);
    if (coat > 0.001) {
      float coatAlpha2 = saturate(0.018 + skinSpecVar * 0.35);
      float nhC = saturate(dot(N, H));
      float nvC = saturate(dot(N, V));
      float nlC = saturate(dot(N, L));
      float dDen = nhC * nhC * (coatAlpha2 - 1.0) + 1.0;
      float coatD = coatAlpha2 / max(MCR_PI * dDen * dDen, 1e-5);
      float hvC = max(dot(H, V), 0.05);
      float omh = saturate(1.0 - hvC);
      float fCoatH = 0.04 + 0.96 * (omh * omh * omh * omh * omh);
      float omv = saturate(1.0 - nvC);
      float fCoatV = 0.04 + 0.96 * (omv * omv * omv * omv * omv);
      coatAdd = dirLightCol * (min(coatD * (0.25 / (hvC * hvC)) * fCoatH, 20.0) * nlC * lit * coat)
              + max(dirLightCol * 0.25, col * 0.35) * (fCoatV * coat * 0.65);
      float atten = 1.0 - fCoatV * coat;
      highlight *= atten;
      col *= mix(1.0, atten, 0.35);
    }
    col += highlight * saturate(1.0 - skinCavity * 0.5) + coatAdd;
  }

  vec3 specAdded = max(col - specStart, vec3(0.0));

  // --- lilMCR Screen-Space AO, Contact Shadow, Specular Occlusion & Depth Rim ---
  if (uVanillaMode < 0.5 && uAlphaMode != 2) {
    vec2 centerPx = gl_FragCoord.xy;
    float focalPx = 0.5 * abs(uCamProj[1][1]) * uScreenSize.y;
    vec3 nView = mcrSafeNorm(vSmoothVS * faceSign, vec3(0.0, 0.0, 1.0));
    vec3 nFacet = mcrSafeNorm(cross(dpxVS, dpyVS), nView);
    if (dot(nFacet, nView) < 0.0) nFacet = -nFacet;

    float centerScene = mcrReadSceneDepthPx(centerPx);
    vec3 lightVS = mcrSafeNorm(mat3(uCamView) * L, vec3(0.0, 0.6, 0.8));
    vec3 albedoChroma = mcrAlbedoChroma(albedo);
    vec3 baseColBeforeOcc = col;

    // 1. Ambient Occlusion (4 switchable algorithms)
    float occ = 0.0;
    if (uOccEnable > 0.5 && uOccAmount > 0.001) {
      if (uOccMethod == 0) occ = mcrCalcSSAO(vPosVS, nView, nFacet, centerPx, focalPx);
      else if (uOccMethod == 1) occ = mcrCalcRayMarchAO(vPosVS, nView, nFacet, centerPx, focalPx);
      else if (uOccMethod == 3) occ = mcrCalcSoftAO(vPosVS, nView, nFacet, centerPx, focalPx, centerScene);
      else occ = mcrCalcGTAO(vPosVS, nView, nFacet, centerPx, focalPx);
    }

    // 2. 3D Contact Shadow + Penumbra Saturation Warmth Band
    float cShadowCast = 0.0;
    if (uContactEnable > 0.5 && uContactIntensity > 0.001) {
      cShadowCast = mcrCalcContactShadow(vPosVS, nView, lightVS, centerPx, focalPx, centerScene);
    }

    // Remove reflection/specular inside deep creases (Occlusion on Reflections)
    float specOcc = saturate(max(occ * 0.85, cShadowCast * uContactIntensity * 0.75));
    col -= specAdded * specOcc;

    if (occ > 0.001) {
      vec3 occTint = min(vec3(0.42, 0.37, 0.44) * mix(vec3(1.0), albedoChroma, 0.65), vec3(1.0));
      col = mix(col, col * occTint, saturate(occ));
    }

    if (cShadowCast > 0.001) {
      float csAmt = saturate(cShadowCast * uContactIntensity);
      vec3 csTint = min(vec3(0.48, 0.40, 0.45) * mix(vec3(1.0), albedoChroma, 0.72), vec3(1.0));
      // Warm saturated penumbra band (4 * cast * (1 - cast) from custom_insert.hlsl)
      float warmBand = 4.0 * cShadowCast * (1.0 - cShadowCast) * saturate(uContactWarmth);
      vec3 warmHue = saturate3(mix(vec3(1.0, 0.56, 0.42), albedoChroma, 0.45));
      float hMax = max(max(warmHue.r, warmHue.g), warmHue.b);
      warmHue = hMax > 1e-4 ? warmHue / hMax : vec3(1.0);
      vec3 fullCs = col * mix(vec3(1.0), csTint, csAmt);
      col = max(fullCs * mix(vec3(1.0), warmHue, warmBand * 0.55), fullCs * 0.92);
    }

    // Floor brightness guard (never crushes skin/cloth to pure black)
    col = max(col, baseColBeforeOcc * 0.22);

    // 3. 6-Tap Silhouette Depth-Rim Light
    if (uDepthRim > 0.001) {
      float dr = mcrCalcDepthRim(vPosVS, nView, lightVS, centerPx);
      vec3 drCol = mix(vec3(1.0, 0.96, 0.98), albedoChroma, 0.35);
      col += drCol * dr * 0.85;
    }
  }

  // --- lilMCR PCSS Soft Shadows + Dual-Color Hand-Drawn Penumbra Tint (lilmcr_pcss.hlsl) ---
  if (uVanillaMode < 0.5 && uPcssEnable > 0.5 && uPcssStrength > 0.001) {
    vec4 lc = uWorldToLight * vec4(vPosWS, 1.0);
    if (lc.w > 0.0) {
      float coneR = length(lc.xy / lc.w) * 2.0;
      float cone = 1.0 - smoothstep(0.82, 1.0, coneR);
      if (cone > 0.0) {
        vec3 toSpot = mcrSafeNorm(uPcssSpotPosWS - vPosWS, L);
        float ndlSpot = dot(geomN, toSpot);
        float facing = mix(saturate(ndlSpot * 6.0 + 0.3), 1.0, 0.25);
        if (facing > 0.0) {
          float lit = lmpEvalShadow(vPosWS, geomN, ndlSpot, gl_FragCoord.xy);
          float castAmt = 1.0 - lit;
          float fade = cone * facing;
          float pcssAmount = castAmt * fade * saturate(uPcssStrength);
          if (pcssAmount > 0.0005) {
            const vec3 lumW = vec3(0.2126, 0.7152, 0.0722);
            vec3 sc = saturate3(uPcssShadowColor);
            float scL = dot(sc, lumW);
            float aL = dot(albedo, lumW);
            vec3 fromBase = aL > MCR_TINY ? albedo * (scL / aL) : sc;
            vec3 tint = mix(sc, fromBase, 0.72);
            float tL = dot(tint, lumW);
            vec3 shadowMul = saturate3(mix(vec3(tL), tint, 1.28));

            vec3 pcssMul = mix(vec3(1.0), shadowMul, pcssAmount);
            float penTint = saturate(uPcssPenumbra);
            if (penTint > 0.001) {
              vec3 chosen = mix(saturate3(uPcssPenColor1), saturate3(uPcssPenColor2), smoothstep(0.25, 0.75, castAmt));
              vec3 hue = mix(chosen, saturate3(albedo), 0.42);
              float hueL = dot(hue, lumW);
              hue = max(mix(vec3(hueL), hue, 1.55), vec3(0.0));
              float hueMax = max(max(hue.r, hue.g), hue.b);
              hue = hueMax > 1e-4 ? hue / hueMax : vec3(1.0);
              float band = 4.0 * castAmt * (1.0 - castAmt) * fade;
              vec3 full = min(pcssMul, mix(vec3(1.0), shadowMul, fade * saturate(uPcssStrength)));
              pcssMul = max(pcssMul * mix(vec3(1.0), hue, band * penTint * saturate(uPcssStrength)), full);
            }
            col *= pcssMul;
          }
        }
      }
    }
  }

  // --- lilMCR Contact Indent Per-Pixel Blush, Crease & Hand Proximity Shadow (Macaron_IndentFS) ---
  if (uVanillaMode < 0.5 && uIndentEnable > 0.5 && uIndentCount > 0) {
    float maxDepth = max(uIndentParams.x, 0.0);
    float softMargin = max(uIndentParams.y, 0.001);
    vec3 smWS = mcrSafeNorm(vSmoothWS * faceSign, geomN);
    float pressProd = 1.0;
    float slopeMax = 0.0;
    float shadowProd = 1.0;

    for (int i = 0; i < MCR_INDENT_MAX_TARGETS; i++) {
      if (i >= uIndentCount) break;
      float radius, h, dAxis, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar;
      vec3 latVec;
      bool inside = mcrIndentContactTerms(
        i, vOrigPosWS, smWS, softMargin, maxDepth,
        radius, h, dAxis, latVec, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar
      );
      if (dAxis < 1e5) {
        float shadowFront = smoothstep(-0.45 * radius, 0.20 * radius, h);
        float rShadow = max((radius + softMargin) * 1.65, MCR_TINY);
        float rs = saturate(dAxis / rShadow);
        float us = 1.0 - rs;
        float ws = us * us * (3.0 - 2.0 * us) * shadowFront;
        shadowProd *= (1.0 - ws);
      }
      if (inside && u_i > 0.0) {
        pressProd *= (1.0 - clamp(u_i, 0.0, 0.9999));
        float slopeCue = saturate(3.2 * u_i * (1.0 - u_i) * (1.0 - tLat) + 0.55 * u_i);
        slopeMax = max(slopeMax, slopeCue);
      }
    }

    float pressFactor = saturate(1.0 - pressProd);
    float shadowFactor = saturate(1.0 - shadowProd);

    if (pressFactor > 0.0001 || shadowFactor > 0.0001) {
      vec3 baseInd = col;
      float blushStr = saturate(uIndentShadeParams.x);
      if (blushStr > 0.0001 && pressFactor > 0.0001) {
        float tTint = saturate(pow(pressFactor, 0.85) * blushStr);
        vec3 tintCol = vec3(0.98, 0.42, 0.52);
        int bMode = int(round(uIndentShadeParams.y));
        if (bMode == 1) {
          col *= mix(vec3(1.0), tintCol, tTint);
        } else if (bMode == 2) {
          float colLum = dot(col, vec3(0.2126, 0.7152, 0.0722));
          col = mix(col, col * (0.55 + 0.45 * tintCol) + tintCol * (colLum * 0.22), tTint);
        } else {
          float lumAlb = max(dot(albedo, vec3(0.2126, 0.7152, 0.0722)), 0.05);
          float lumCol = max(dot(max(col, vec3(0.0)), vec3(0.2126, 0.7152, 0.0722)), 0.0);
          vec3 lightCh = clamp(col / max(albedo, vec3(0.05)), vec3(0.0), vec3(3.0));
          vec3 lightEst = mix(vec3(lumCol / lumAlb), lightCh, 0.5);
          col = mix(col, tintCol * lightEst, tTint);
        }
      }

      float creaseStr = saturate(uIndentShadeParams.w);
      if (creaseStr > 0.0001 && pressFactor > 0.0001) {
        float cAmt = saturate((0.65 * pressFactor + 0.35 * slopeMax) * creaseStr);
        col *= mix(vec3(1.0), vec3(0.76, 0.58, 0.62), cAmt);
      }

      float shAmt = saturate(pow(max(shadowFactor, 1e-5), 1.15) * saturate(uIndentShadeParams.z));
      if (shAmt > 0.0001) {
        col *= mix(vec3(1.0), vec3(0.72, 0.64, 0.70), shAmt);
      }
      col = max(col, baseInd * 0.25);
    }
  }

  // --- SIGGRAPH 2025 GT7 SDR Tone Mapping (Macaron_FinishLook) ---
  if (uVanillaMode < 0.5 && uGt7Tone > 0.001) {
    col = mix(col, mcrGt7Tone(2.5 * col), saturate(uGt7Tone));
  }

  fragColor = vec4(mcrLinearToSRGB(col), saturate(alpha));
}
`;
