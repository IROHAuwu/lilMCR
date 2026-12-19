// Shared WebGL2 (GLSL ES 3.00) Vertex Deformation (Skinning + Morph + Contact Indent)
// and Multi-Pass Studio Shaders:
// - Camera Depth Prepass (with Bayer 8x8 dithered transparency & alpha cutout)
// - PCSS & World Shadow Casters
// - lilToon Backface Outline Pass
// - 5-Stage Stencil Sheer Hair Passes (MacaronHairMask, MacaronHairDepth, MacaronHairFakeShadow)
// - Studio Cyclorama Backdrop & MacaronWorldShadow Receiver Pass

export const MCR_GLSL_HELPERS = /* glsl */ `
#define MCR_PI 3.14159265359
#define MCR_TWO_PI 6.28318530718
#define MCR_HALF_PI 1.57079632679
#define MCR_GOLDEN_RATIO 0.61803398875
#define MCR_EPS 0.000001
#define MCR_TINY 0.0001

#ifndef saturate
#define saturate(x) clamp((x), 0.0, 1.0)
#endif
vec2 saturate2(vec2 x) { return clamp(x, vec2(0.0), vec2(1.0)); }
vec3 saturate3(vec3 x) { return clamp(x, vec3(0.0), vec3(1.0)); }
vec4 saturate4(vec4 x) { return clamp(x, vec4(0.0), vec4(1.0)); }

float mcrIgn(vec2 coord) {
  vec2 p = floor(coord);
  return fract(52.9829189 * fract(dot(p, vec2(0.06711056, 0.00583715))));
}

float mcrBayer4(vec2 p) {
  uvec2 q = uvec2(max(p, vec2(0.0))) & 3u;
  uint idx = q.x + q.y * 4u;
  const float m[16] = float[16](
    0.0,  8.0,  2.0, 10.0,
   12.0,  4.0, 14.0,  6.0,
    3.0, 11.0,  1.0,  9.0,
   15.0,  7.0, 13.0,  5.0
  );
  return (m[idx] + 0.5) / 16.0;
}

float mcrBayer8(vec2 p) {
  uvec2 c = uvec2(max(p, vec2(0.0))) & 7u;
  uvec2 b0 = c & 1u;
  uvec2 b1 = (c >> 1u) & 1u;
  uvec2 b2 = (c >> 2u) & 1u;
  uint d = ((b0.x ^ b0.y) << 5u) | (b0.y << 4u)
         | ((b1.x ^ b1.y) << 3u) | (b1.y << 2u)
         | ((b2.x ^ b2.y) << 1u) |  b2.y;
  return (float(d) + 0.5) * (1.0 / 64.0);
}

vec3 mcrOctDecodeTS(vec2 e) {
  vec3 n = vec3(e.x, e.y, 1.0 - abs(e.x) - abs(e.y));
  float t = saturate(-n.z);
  n.x += (n.x >= 0.0) ? -t : t;
  n.y += (n.y >= 0.0) ? -t : t;
  float len2 = dot(n, n);
  return len2 > 1e-12 ? n * inversesqrt(len2) : vec3(0.0, 0.0, 1.0);
}

vec3 mcrLinearToSRGB(vec3 c) {
  c = max(c, vec3(0.0));
  vec3 lo = c * 12.92;
  vec3 hi = 1.055 * pow(max(c, vec3(1e-7)), vec3(1.0 / 2.4)) - 0.055;
  return mix(lo, hi, vec3(greaterThanEqual(c, vec3(0.0031308))));
}

vec3 mcrGt7PQ(vec3 v) {
  vec3 p = pow(max(v, vec3(0.0)) * 0.01, vec3(0.1593017578125));
  return pow((vec3(0.8359375) + 18.8515625 * p) / (vec3(1.0) + 18.6875 * p), vec3(78.84375));
}

vec3 mcrGt7UnPQ(vec3 n) {
  vec3 p = pow(clamp(n, vec3(1e-7), vec3(1.0)), vec3(1.0 / 78.84375));
  vec3 r = max(p - vec3(0.8359375), vec3(0.0)) / max(vec3(18.8515625) - 18.6875 * p, vec3(1e-6));
  return 100.0 * pow(max(r, vec3(1e-9)), vec3(1.0 / 0.1593017578125));
}

vec3 mcrGt7LmsPQ(vec3 rgb2020) {
  // HLSL row-major mul(M, v) == GLSL v * mat3(row0, row1, row2)
  const mat3 rgbToLms = mat3(
    1688.0, 2146.0,  262.0,
     683.0, 2951.0,  462.0,
      99.0,  309.0, 3688.0
  ) * (1.0 / 4096.0);
  return mcrGt7PQ(rgb2020 * rgbToLms);
}

vec3 mcrGt7CurveV2(vec3 x) {
  const float start = 2.5 * 0.444;
  const float span = 2.5 * (1.0 - 0.444) / (1.0 - 0.25);
  vec3 low = min(x, vec3(0.538));
  vec3 toe = 0.538 * pow(max(low / 0.538, vec3(1e-7)), vec3(1.28));
  vec3 body = mix(toe, min(x, vec3(start)), smoothstep(vec3(0.0), vec3(0.538), low));
  vec3 shoulder = vec3(start) + span * (vec3(1.0) - exp((vec3(start) - x) / span));
  return mix(body, shoulder, step(vec3(start), x));
}

// SIGGRAPH 2025 Polyphony Digital GT7 SDR ICtCp Tone Mapping (1:1 port of mcr_gt7_tone.hlsl)
vec3 mcrGt7Tone(vec3 linear709) {
  const mat3 to2020 = mat3(
    0.627403896, 0.329283038, 0.043313066,
    0.069097289, 0.919540395, 0.011362316,
    0.016391439, 0.088013308, 0.895595253
  );
  const mat3 to709 = mat3(
     1.660491002, -0.587641139, -0.072849863,
    -0.124550475,  1.132899897, -0.008349423,
    -0.018150763, -0.100578898,  1.118729661
  );
  const mat3 toICtCp = mat3(
     2048.0,   2048.0,    0.0,
     6610.0, -13613.0, 7003.0,
    17933.0, -17390.0, -543.0
  ) * (1.0 / 4096.0);
  const mat3 toLmsPQ = mat3(
    1.0,  0.00860904,  0.111030,
    1.0, -0.00860904, -0.111030,
    1.0,  0.56003100, -0.320627
  );
  const mat3 fromLms = mat3(
     3.43661,   -2.50645,    0.0698454,
    -0.79133,    1.98360,   -0.1922710,
    -0.0259499, -0.0989137,  1.1248600
  );

  vec3 rgb = clamp(linear709, vec3(0.0), vec3(65504.0)) * to2020;
  vec3 source = mcrGt7LmsPQ(rgb) * toICtCp;
  vec3 skewed = mcrGt7CurveV2(rgb);
  vec2 lm = mcrGt7LmsPQ(skewed).xy;
  float fade = 1.0 - smoothstep(0.98, 1.16, source.x / 0.602559155);
  vec3 corrected = vec3(0.5 * (lm.x + lm.y), source.yz * fade);
  vec3 scaled = max(mcrGt7UnPQ(corrected * toLmsPQ) * fromLms, vec3(0.0));
  vec3 sdr2020 = 0.4 * min(mix(skewed, scaled, 0.6), vec3(2.5));
  return saturate3(sdr2020 * to709);
}
`;

export const MCR_INDENT_SHARED_GLSL = /* glsl */ `
#define MCR_INDENT_MAX_TARGETS 8

uniform float uVanillaMode;
uniform float uIndentEnable;
uniform int uIndentCount;
uniform vec4 uIndentPosRad[MCR_INDENT_MAX_TARGETS];
uniform vec4 uIndentAxisSeg[MCR_INDENT_MAX_TARGETS];
uniform vec4 uIndentParams;      // x: maxDepth(m), y: softness(m), z: bulge(0..1), w: sharpness(0.25..2.5)
uniform vec4 uIndentShadeParams; // x: blushStrength, y: blushMode, z: proxShadow, w: creaseStrength

float mcrIndentProfileWeight(float tLat, float funnelR, out float gradLatScalar) {
  float t = saturate(tLat);
  float u = 1.0 - t;
  float wBase = u * u * u * (u * (6.0 * u - 15.0) + 10.0);
  float denom = max(funnelR * funnelR, 1e-10);
  float gBase = (-30.0 * u * u * t) / denom;

  float sharp = clamp(uIndentParams.w, 0.25, 2.5);
  if (sharp < 0.999) {
    float s = saturate((1.0 - sharp) / 0.75);
    float wSoft = u * u * (3.0 - 2.0 * u);
    float gSoft = (-6.0 * u) / denom;
    gradLatScalar = mix(gBase, gSoft, s);
    return mix(wBase, wSoft, s);
  }
  if (sharp > 1.001) {
    float s = saturate((sharp - 1.0) / 1.5);
    float wSharp = wBase * wBase;
    float gSharp = 2.0 * wBase * gBase;
    gradLatScalar = mix(gBase, gSharp, s);
    return mix(wBase, wSharp, s);
  }
  gradLatScalar = gBase;
  return wBase;
}

bool mcrIndentContactTerms(
  int index,
  vec3 origPosWS,
  vec3 smoothWS,
  float softMargin,
  float maxDepth,
  out float radius,
  out float h,
  out float dAxis,
  out vec3 latVec,
  out float penSoft,
  out float funnelR,
  out float tLat,
  out float frontGate,
  out float reach3D,
  out float u_i,
  out float gLatScalar
) {
  vec4 pr = uIndentPosRad[index];
  vec4 ax = uIndentAxisSeg[index];
  radius = pr.w;
  h = 0.0;
  dAxis = 1e6;
  latVec = vec3(0.0);
  penSoft = 0.0;
  funnelR = MCR_TINY;
  tLat = 2.0;
  frontGate = 0.0;
  reach3D = 0.0;
  u_i = 0.0;
  gLatScalar = 0.0;

  if (radius <= 0.0001) return false;

  vec3 delta = origPosWS - pr.xyz;
  vec3 axis = ax.xyz;
  float halfSeg = ax.w;
  float proj = dot(delta, axis);
  vec3 vFromAxis = delta - axis * clamp(proj, -halfSeg, halfSeg);
  dAxis = sqrt(max(dot(vFromAxis, vFromAxis), 0.0));

  h = -dot(vFromAxis, smoothWS);
  latVec = vFromAxis + smoothWS * h;
  float rho = sqrt(max(dot(latVec, latVec), 0.0));

  float backAllow = mix(radius * 2.5 + maxDepth, max(0.55 * radius, 0.55 * maxDepth), 0.75);
  frontGate = smoothstep(-backAllow - 0.35 * radius, 0.12 * radius, h);

  float rawPen = max(0.0, radius - h);
  if (rawPen <= 0.0 || frontGate <= 0.0001) return false;

  float maxD = max(maxDepth, MCR_TINY);
  float ratio = rawPen / maxD;
  penSoft = rawPen * inversesqrt(1.0 + ratio * ratio);

  float penC = min(rawPen, radius);
  float patchR = sqrt(max(penC * (2.0 * radius - penC), 0.0));
  float touchFrac = saturate(rawPen / max(radius, MCR_TINY));
  funnelR = max(patchR + softMargin * touchFrac, MCR_TINY);
  tLat = rho / funnelR;

  float dSurf = max(0.0, dAxis - radius);
  reach3D = 1.0 - smoothstep(softMargin * 0.45, softMargin * 1.15, dSurf);
  if (tLat >= 1.0 || reach3D <= 0.0001) return false;

  float wLat = mcrIndentProfileWeight(tLat, funnelR, gLatScalar);
  u_i = saturate((penSoft / maxD) * frontGate * wLat * reach3D);
  return true;
}

void mcrApplyIndentWS(
  inout vec3 posWS,
  inout vec3 normalWS,
  inout vec3 tangentWS,
  vec3 smoothWS,
  bool updateNormals
) {
  if (uVanillaMode > 0.5 || uIndentEnable < 0.5 || uIndentCount <= 0) return;

  float maxDepth = max(uIndentParams.x, 0.0);
  float softMargin = max(uIndentParams.y, 0.001);
  if (maxDepth <= 1e-6) return;

  float bulgeParam = saturate(uIndentParams.z);
  bool useBulge = bulgeParam > 0.0001;
  float sideSquish = 0.22;

  float wArr[MCR_INDENT_MAX_TARGETS];
  vec3 gArr[MCR_INDENT_MAX_TARGETS];
  for (int k = 0; k < MCR_INDENT_MAX_TARGETS; k++) {
    wArr[k] = 0.0;
    gArr[k] = vec3(0.0);
  }

  vec3 origPosWS = posWS;
  float prod = 1.0;
  float bulgeSum = 0.0;
  vec3 bulgeGradWS = vec3(0.0);
  vec3 sidePushWS = vec3(0.0);

  for (int i = 0; i < MCR_INDENT_MAX_TARGETS; i++) {
    if (i >= uIndentCount) break;

    float radius, h, dAxis, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar;
    vec3 latVec;
    bool inside = mcrIndentContactTerms(
      i, origPosWS, smoothWS, softMargin, maxDepth,
      radius, h, dAxis, latVec, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar
    );

    if (inside && u_i > 0.0) {
      wArr[i] = u_i;
      prod *= (1.0 - clamp(u_i, 0.0, 0.9999));

      if (updateNormals) {
        float depthRatio = penSoft / max(maxDepth, MCR_TINY);
        gArr[i] = latVec * (gLatScalar * depthRatio * frontGate * reach3D);
      }

      float rho2 = dot(latVec, latVec);
      if (rho2 > 1e-10) {
        vec3 latDir = latVec * inversesqrt(rho2);
        float uLat = 1.0 - tLat;
        float sideBell = 16.0 * tLat * tLat * uLat * uLat;
        sidePushWS += latDir * (penSoft * frontGate * reach3D * sideSquish * 0.45 * sideBell);
      }
    }

    if (useBulge && penSoft > 0.0 && frontGate > 0.0001 && reach3D > 0.0001 && tLat > 0.65 && tLat < 1.35) {
      float tB = saturate((tLat - 0.65) / 0.7);
      float omt = 1.0 - tB;
      float depthFrac = penSoft / max(maxDepth, MCR_TINY);
      float b = 16.0 * tB * tB * omt * omt * depthFrac * frontGate * reach3D;
      if (b > bulgeSum) {
        bulgeSum = b;
        if (updateNormals) {
          float dbdt = 32.0 * tB * omt * (1.0 - 2.0 * tB);
          float dbdtLat = dbdt / 0.7;
          float divF = max(funnelR * funnelR * max(tLat, MCR_EPS), 1e-10);
          bulgeGradWS = latVec * ((dbdtLat * depthFrac * frontGate * reach3D) / divF);
        }
      }
    }
  }

  float W = saturate(1.0 - prod);
  float indentDepth = maxDepth * W;
  float bulgeHeight = 0.0;
  if (useBulge && bulgeSum > 0.0) {
    float bulgeCoeff = min(bulgeParam * 0.3638, 0.25);
    bulgeHeight = maxDepth * bulgeCoeff * bulgeSum * (1.0 - W);
  }

  float sideLen2 = dot(sidePushWS, sidePushWS);
  float maxSide = maxDepth * 0.55;
  if (sideLen2 > maxSide * maxSide && sideLen2 > 1e-14) {
    sidePushWS *= maxSide * inversesqrt(sideLen2);
  }

  float netDisp = indentDepth - bulgeHeight;
  if (abs(netDisp) > 1e-7 || sideLen2 > 1e-14) {
    posWS = origPosWS - smoothWS * netDisp + sidePushWS;
  }

  if (updateNormals && (W > 0.0001 || bulgeHeight > 0.0)) {
    vec3 gradW_WS = vec3(0.0);
    float pref[MCR_INDENT_MAX_TARGETS];
    float pRun = 1.0;
    for (int p = 0; p < MCR_INDENT_MAX_TARGETS; p++) {
      pref[p] = pRun;
      if (p < uIndentCount) pRun *= (1.0 - clamp(wArr[p], 0.0, 0.9999));
    }
    float suffix = 1.0;
    for (int j = MCR_INDENT_MAX_TARGETS - 1; j >= 0; j--) {
      if (j >= uIndentCount) continue;
      gradW_WS += (pref[j] * suffix) * gArr[j];
      suffix *= (1.0 - clamp(wArr[j], 0.0, 0.9999));
    }

    vec3 gradD_WS = maxDepth * gradW_WS;
    if (useBulge && bulgeHeight > 0.0) {
      float bulgeCoeff = min(bulgeParam * 0.3638, 0.25);
      gradD_WS -= (maxDepth * bulgeCoeff * (1.0 - W)) * bulgeGradWS;
    }

    vec3 gradTanWS = gradD_WS - smoothWS * dot(gradD_WS, smoothWS);
    float g2 = dot(gradTanWS, gradTanWS);
    if (g2 > 1e-12) {
      gradTanWS *= inversesqrt(1.0 + g2 / 0.4225);
    }

    vec3 perturbedWS = smoothWS + gradTanWS;
    float pLen2 = dot(perturbedWS, perturbedWS);
    if (pLen2 > 1e-12) {
      normalWS = perturbedWS * inversesqrt(pLen2);
      vec3 tOrtho = tangentWS - normalWS * dot(normalWS, tangentWS);
      float toLen2 = dot(tOrtho, tOrtho);
      if (toLen2 > 1e-12) tangentWS = tOrtho * inversesqrt(toLen2);
    }
  }
}
`;

export const MCR_SKIN_VERT_PARS = /* glsl */ `
#include <common>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>

in vec4 aMcrTangent;
in vec2 aMcrUv6;
in vec3 aMcrHeadFwd;
`;

export const MCR_EVAL_SKINNED_FRAME = /* glsl */ `
  vec3 objectNormal = vec3(normal);
  #include <morphnormal_vertex>
  #include <skinbase_vertex>
  #include <skinnormal_vertex>

  vec3 transformed = vec3(position);
  #include <morphtarget_vertex>
  #include <skinning_vertex>

  vec3 mcrTanOS = aMcrTangent.xyz;
  #ifdef USE_SKINNING
    mcrTanOS = (skinMatrix * vec4(mcrTanOS, 0.0)).xyz;
  #endif

  vec3 nOS = length(objectNormal) > 1e-6 ? normalize(objectNormal) : vec3(0.0, 1.0, 0.0);
  vec3 tOS = mcrTanOS - nOS * dot(nOS, mcrTanOS);
  tOS = length(tOS) > 1e-6 ? normalize(tOS) : vec3(1.0, 0.0, 0.0);
  float bitanSign = aMcrTangent.w >= 0.0 ? 1.0 : -1.0;
  vec3 bOS = cross(nOS, tOS) * bitanSign;

  vec2 octUv = clamp(aMcrUv6, vec2(-1.0), vec2(1.0));
  vec3 smoothTS = (dot(octUv, octUv) > 1e-10) ? mcrOctDecodeTS(octUv) : vec3(0.0, 0.0, 1.0);
  vec3 smoothOS = normalize(tOS * smoothTS.x + bOS * smoothTS.y + nOS * smoothTS.z);
  vec3 headFwdOS = (dot(aMcrHeadFwd, aMcrHeadFwd) > 1e-8)
    ? normalize(tOS * aMcrHeadFwd.x + bOS * aMcrHeadFwd.y + nOS * aMcrHeadFwd.z)
    : vec3(0.0, 0.0, 1.0);

  mat3 worldRot = mat3(modelMatrix);
  vec3 origPosWS = (modelMatrix * vec4(transformed, 1.0)).xyz;
  vec3 posWS = origPosWS;
  vec3 normalWS = normalize(worldRot * nOS);
  vec3 tangentWS = normalize(worldRot * tOS);
  vec3 smoothWS = normalize(worldRot * smoothOS);
  vec3 headFwdWS = normalize(worldRot * headFwdOS);
`;

/**
 * 1. Camera Depth Prepass & Shadow Caster Shader
 * Supports opaque, alpha cutout, and Bayer 8x8 dithered transparency (`uAlphaMode`: 0 opaque, 1 cutout, 2 dithered trans).
 */
export const DEPTH_CASTER_VERT = /* glsl */ `
${MCR_SKIN_VERT_PARS}
${MCR_GLSL_HELPERS}
${MCR_INDENT_SHARED_GLSL}

out vec2 vUv;

void main() {
  ${MCR_EVAL_SKINNED_FRAME}
  mcrApplyIndentWS(posWS, normalWS, tangentWS, smoothWS, false);
  vUv = uv;
  gl_Position = projectionMatrix * viewMatrix * vec4(posWS, 1.0);
}
`;

export const DEPTH_CASTER_FRAG = /* glsl */ `
precision highp float;
${MCR_GLSL_HELPERS}

uniform sampler2D uMainTex;
uniform vec4 uBaseColor;
uniform int uAlphaMode;   // 0: opaque, 1: cutout, 2: transparent dither
uniform float uCutoff;

in vec2 vUv;
layout(location = 0) out vec4 fragColor;

void main() {
  vec4 baseSample = texture(uMainTex, vUv);
  if (uAlphaMode > 0) {
    float a = baseSample.a * uBaseColor.a;
    if (uAlphaMode == 1) {
      if (a < uCutoff) discard;
    } else {
      if (a < 0.02 || a < mcrBayer8(gl_FragCoord.xy)) discard;
    }
  }
  fragColor = vec4(1.0);
}
`;

/**
 * 2. lilToon Smooth-Normal Extruded Backface Outline Shader
 */
export const OUTLINE_VERT = /* glsl */ `
${MCR_SKIN_VERT_PARS}
${MCR_GLSL_HELPERS}
${MCR_INDENT_SHARED_GLSL}

uniform float uOutlineWidth;

out vec2 vUv;

void main() {
  ${MCR_EVAL_SKINNED_FRAME}
  mcrApplyIndentWS(posWS, normalWS, tangentWS, smoothWS, true);

  float camDist = length(cameraPosition - posWS);
  // Distance-adaptive outline width matching lilToon screen/world balance
  float distScale = clamp(camDist * 0.85, 0.32, 1.85);
  vec3 extrudeDir = smoothWS;
  posWS += extrudeDir * (uOutlineWidth * distScale);

  vUv = uv;
  gl_Position = projectionMatrix * viewMatrix * vec4(posWS, 1.0);
  // Subtle Z push to avoid coplanar hair/cloth z-fighting
  gl_Position.z += 0.00015 * gl_Position.w;
}
`;

export const OUTLINE_FRAG = /* glsl */ `
precision highp float;
${MCR_GLSL_HELPERS}

uniform sampler2D uMainTex;
uniform vec4 uBaseColor;
uniform vec3 uOutlineColor;
uniform vec3 uLightColor;
uniform float uFixedBright;
uniform float uLightTemp;
uniform float uGt7Tone;
uniform float uVanillaMode;
uniform int uAlphaMode;
uniform float uCutoff;

in vec2 vUv;
layout(location = 0) out vec4 fragColor;

vec3 mcrTempTintOut(float t) {
  t = clamp(t, -1.0, 1.0);
  vec3 warm = vec3(1.0, 0.71, 0.42);
  vec3 cool = vec3(0.79, 0.86, 1.0);
  vec3 tint = mix(vec3(1.0), warm, saturate(t)) * mix(vec3(1.0), cool, saturate(-t));
  return tint / max(dot(tint, vec3(0.2126, 0.7152, 0.0722)), MCR_EPS);
}

void main() {
  vec4 tex = texture(uMainTex, vUv) * uBaseColor;
  if (uAlphaMode > 0 && tex.a < uCutoff) discard;

  vec3 lCol = uLightColor;
  if (uVanillaMode < 0.5) {
    lCol = mix(lCol, vec3(1.0), saturate(uFixedBright));
    lCol *= mcrTempTintOut(uLightTemp);
  }
  vec3 col = mix(uOutlineColor, tex.rgb * uOutlineColor * 1.35, 0.65) * clamp(lCol, vec3(0.25), vec3(1.25));
  if (uVanillaMode < 0.5 && uGt7Tone > 0.001) {
    col = mix(col, mcrGt7Tone(2.5 * col), saturate(uGt7Tone));
  }
  fragColor = vec4(mcrLinearToSRGB(col), 1.0);
}
`;

/**
 * 3. Sheer Hair Stencil Mask Pass (1:1 port of MacaronHairMask.shader)
 */
export const HAIR_MASK_VERT = /* glsl */ `
${MCR_SKIN_VERT_PARS}
${MCR_GLSL_HELPERS}
${MCR_INDENT_SHARED_GLSL}

out vec3 vWorldPos;
out vec3 vHeadFwdWS;
out vec2 vUv;

void main() {
  ${MCR_EVAL_SKINNED_FRAME}
  mcrApplyIndentWS(posWS, normalWS, tangentWS, smoothWS, false);
  vWorldPos = posWS;
  vHeadFwdWS = headFwdWS;
  vUv = uv;
  gl_Position = projectionMatrix * viewMatrix * vec4(posWS, 1.0);
}
`;

export const HAIR_MASK_FRAG = /* glsl */ `
precision highp float;
${MCR_GLSL_HELPERS}

uniform sampler2D uMainTex;
uniform int uAlphaMode;
uniform float uCutoff;
uniform vec3 uMhFade;     // x: angleFadeEnable, y: cosStart, z: cosEnd
uniform float uMhLevel;   // 1.0, 2.0, 3.0

in vec3 vWorldPos;
in vec3 vHeadFwdWS;
in vec2 vUv;
layout(location = 0) out vec4 fragColor;

void main() {
  float maskAlpha = texture(uMainTex, vUv).a;
  if (uAlphaMode > 0 && maskAlpha < uCutoff) discard;

  float level = 3.0;
  if (uMhFade.x > 0.5) {
    float len2 = dot(vHeadFwdWS, vHeadFwdWS);
    if (len2 > 1e-8) {
      float c = dot(vHeadFwdWS * inversesqrt(len2), normalize(cameraPosition - vWorldPos));
      float k = saturate((c - uMhFade.z) / max(uMhFade.y - uMhFade.z, 1e-4));
      level = min(floor(k * 3.0 + mcrBayer4(gl_FragCoord.xy)), 3.0);
    }
  }

  if (abs(level - uMhLevel) >= 0.5) discard;
  fragColor = vec4(0.0);
}
`;

/**
 * 4. Sheer Hair Nearest-Layer Depth Pass (1:1 port of MacaronHairDepth.shader)
 */
export const HAIR_DEPTH_VERT = DEPTH_CASTER_VERT;

export const HAIR_DEPTH_FRAG = /* glsl */ `
precision highp float;

uniform sampler2D uMainTex;
uniform vec4 uBaseColor;
uniform float uCutoff;

in vec2 vUv;
layout(location = 0) out vec4 fragColor;

void main() {
  float a = texture(uMainTex, vUv).a * uBaseColor.a;
  if (a < uCutoff) discard;
  fragColor = vec4(0.0);
}
`;

/**
 * 5. Sheer Hair Fake Strand Shadow Pass (1:1 port of MacaronHairFakeShadow.shader)
 */
export const HAIR_FAKE_SHADOW_VERT = /* glsl */ `
${MCR_SKIN_VERT_PARS}
${MCR_GLSL_HELPERS}
${MCR_INDENT_SHARED_GLSL}

uniform vec3 uLightDirWS;
uniform float uShadowOffset; // meters (e.g. 0.0024)

out vec2 vUv;

void main() {
  ${MCR_EVAL_SKINNED_FRAME}
  mcrApplyIndentWS(posWS, normalWS, tangentWS, smoothWS, false);

  vec3 toCamVec = cameraPosition - posWS;
  float toCam2 = dot(toCamVec, toCamVec);
  vec3 toCamera = toCam2 > 1e-10 ? toCamVec * inversesqrt(toCam2) : vec3(0.0, 0.0, 1.0);

  vec3 lightDir = length(uLightDirWS) > 1e-6 ? normalize(uLightDirWS) : vec3(0.0, 1.0, 0.4);
  vec3 across = lightDir - toCamera * dot(lightDir, toCamera);
  float dist = uShadowOffset;
  posWS += toCamera * (dist * 0.25) - across * dist;

  vUv = uv;
  gl_Position = projectionMatrix * viewMatrix * vec4(posWS, 1.0);
}
`;

export const HAIR_FAKE_SHADOW_FRAG = /* glsl */ `
precision highp float;
${MCR_GLSL_HELPERS}

uniform sampler2D uMainTex;
uniform vec4 uShadowTint; // rgb: multiplicative tint (e.g. 0.88, 0.78, 0.83), a: strength
uniform float uCutoff;

in vec2 vUv;
layout(location = 0) out vec4 fragColor;

void main() {
  float alpha = texture(uMainTex, vUv).a;
  if (alpha < uCutoff) discard;
  vec3 mulCol = mix(vec3(1.0), uShadowTint.rgb, saturate(uShadowTint.a));
  fragColor = vec4(mulCol, 1.0);
}
`;

/**
 * 6. Studio Cyclorama Floor + Curved Wall Shader
 */
export const STUDIO_BACKDROP_VERT = /* glsl */ `
out vec3 vWorldPos;
out vec3 vWorldNormal;

void main() {
  vec4 wp = modelMatrix * vec4(position, 1.0);
  vWorldPos = wp.xyz;
  vWorldNormal = normalize(mat3(modelMatrix) * normal);
  gl_Position = projectionMatrix * viewMatrix * wp;
}
`;

export const STUDIO_BACKDROP_FRAG = /* glsl */ `
precision highp float;
${MCR_GLSL_HELPERS}

uniform vec3 uFloorColor;
uniform vec3 uHorizonColor;
uniform vec3 uTopColor;
uniform vec3 uGridColor;
uniform vec3 uLightDirWS;
uniform vec3 uLightColor;
uniform float uGt7Tone;

in vec3 vWorldPos;
in vec3 vWorldNormal;
layout(location = 0) out vec4 fragColor;

void main() {
  vec3 N = normalize(vWorldNormal);
  vec3 L = normalize(uLightDirWS);
  float ndl = saturate(dot(N, L) * 0.5 + 0.5);

  float hFactor = smoothstep(0.0, 2.8, max(vWorldPos.y, 0.0));
  vec3 base = mix(uFloorColor, mix(uHorizonColor, uTopColor, hFactor), smoothstep(0.0, 0.45, max(vWorldPos.y, 0.0)));

  // Subtle architectural floor radial & meter grid on the horizontal stage
  float flatness = saturate(N.y);
  if (flatness > 0.35) {
    float rDist = length(vWorldPos.xz);
    float fade = (1.0 - smoothstep(0.6, 2.6, rDist)) * flatness;
    vec2 g = abs(fract(vWorldPos.xz * 2.0 - 0.5) - 0.5) / max(fwidth(vWorldPos.xz * 2.0), vec2(1e-4));
    float line = 1.0 - min(min(g.x, g.y), 1.0);
    float ring = 1.0 - smoothstep(0.0, 0.015, abs(rDist - 0.85));
    base = mix(base, uGridColor, saturate(line * 0.24 + ring * 0.35) * fade);
  }

  // Soft studio spotlight pool around avatar center
  float spotPool = exp(-dot(vWorldPos.xz, vWorldPos.xz) * 0.32);
  vec3 lit = base * (0.72 + 0.38 * spotPool * ndl) * mix(vec3(1.0), clamp(uLightColor, vec3(0.4), vec3(1.3)), 0.32);
  if (uGt7Tone > 0.001) {
    lit = mix(lit, mcrGt7Tone(2.5 * lit), saturate(uGt7Tone) * 0.5);
  }
  fragColor = vec4(mcrLinearToSRGB(lit), 1.0);
}
`;

/**
 * 7. MacaronWorldShadow Receiver Projection Pass (1:1 port of MacaronWorldShadow.shader)
 * Reconstructs world position from Camera Depth Texture, projects into Ortho Capture space,
 * and multiplies grounded silhouette onto Studio Floor & Wall (Stencil NotEqual 128).
 */
export const WORLD_SHADOW_VERT = /* glsl */ `
out vec2 vScreenUv;

void main() {
  vScreenUv = position.xy * 0.5 + 0.5;
  gl_Position = vec4(position.xy, 0.0, 1.0);
}
`;

export const WORLD_SHADOW_FRAG = /* glsl */ `
precision highp float;
${MCR_GLSL_HELPERS}

uniform sampler2D uCameraDepthTex;
uniform sampler2D uWsDepthTex;
uniform mat4 uCamProj;
uniform mat4 uCamInvView;
uniform mat4 uWsView;
uniform vec2 uWsTexelStep;
uniform float uWsExtent;
uniform float uWsNear;
uniform float uWsFar;
uniform float uWsBias;
uniform float uWsStrength;
uniform float uWsSoftness;
uniform vec3 uWsTint;
uniform float uWsEdgeFade;

in vec2 vScreenUv;
layout(location = 0) out vec4 fragColor;

float sampleWsDepth(vec2 uv, float receiverDist) {
  if (uv.x <= 0.0 || uv.x >= 1.0 || uv.y <= 0.0 || uv.y >= 1.0) return 0.0;
  float depth01 = textureLod(uWsDepthTex, uv, 0.0).r;
  float caster = mix(uWsNear, uWsFar, depth01);
  return (depth01 >= 0.0 && depth01 < 0.99999 && receiverDist > caster + uWsBias) ? 1.0 : 0.0;
}

void main() {
  float raw = textureLod(uCameraDepthTex, vScreenUv, 0.0).r;
  if (raw >= 0.999999) discard;

  vec2 ndc = vScreenUv * 2.0 - 1.0;
  float ndcZ = raw * 2.0 - 1.0;

  // Exact perspective view-space reconstruction matching MacaronWorldShadow.shader
  vec2 ray = (ndc + vec2(uCamProj[2][0], uCamProj[2][1])) / vec2(uCamProj[0][0], uCamProj[1][1]);
  float denom = ndcZ + uCamProj[2][2];
  if (abs(denom) < 1e-6) discard;
  float linearEyeDepth = -uCamProj[3][2] / denom;
  vec3 viewPos = vec3(ray * linearEyeDepth, -linearEyeDepth);
  vec3 worldPos = (uCamInvView * vec4(viewPos, 1.0)).xyz;

  // Transform into Ortho Shadow Camera space (-Z is forward along capture ray)
  vec3 pCam = (uWsView * vec4(worldPos, 1.0)).xyz;
  float receiverDist = -pCam.z;
  vec2 suv = pCam.xy / (2.0 * uWsExtent) + 0.5;
  if (suv.x <= 0.0 || suv.x >= 1.0 || suv.y <= 0.0 || suv.y >= 1.0 || receiverDist <= uWsNear || receiverDist >= uWsFar) {
    discard;
  }

  float edge = min(min(suv.x, suv.y), min(1.0 - suv.x, 1.0 - suv.y));
  float fade = smoothstep(0.0, uWsEdgeFade, edge) * (1.0 - smoothstep(uWsFar * 0.85, uWsFar, receiverDist));

  float shadow = 0.0;
  if (uWsSoftness <= 0.001) {
    shadow = sampleWsDepth(suv, receiverDist);
  } else if (uWsSoftness <= 1.0) {
    vec2 mapSize = 1.0 / max(uWsTexelStep, vec2(1e-6));
    vec2 coord = suv * mapSize - 0.5;
    vec2 baseUV = (floor(coord) + 0.5) * uWsTexelStep;
    vec2 f = fract(coord);
    float s00 = sampleWsDepth(baseUV, receiverDist);
    float s10 = sampleWsDepth(baseUV + vec2(uWsTexelStep.x, 0.0), receiverDist);
    float s01 = sampleWsDepth(baseUV + vec2(0.0, uWsTexelStep.y), receiverDist);
    float s11 = sampleWsDepth(baseUV + uWsTexelStep, receiverDist);
    float bilerp = mix(mix(s00, s10, f.x), mix(s01, s11, f.x), f.y);
    float nearest = f.x < 0.5 ? (f.y < 0.5 ? s00 : s01) : (f.y < 0.5 ? s10 : s11);
    shadow = mix(nearest, bilerp, saturate(uWsSoftness));
  } else {
    const vec2 vogel8[8] = vec2[8](
      vec2( 0.23570226,  0.00000000),
      vec2(-0.30102958,  0.27576776),
      vec2( 0.04607740, -0.52502824),
      vec2( 0.37942829,  0.49489702),
      vec2(-0.69629758, -0.12316524),
      vec2( 0.65959386, -0.41957962),
      vec2(-0.22062124,  0.82070000),
      vec2(-0.42074862, -0.81012587)
    );
    float angle = mcrIgn(floor(pCam.xy * 128.0)) * MCR_TWO_PI;
    vec2 rot = vec2(cos(angle), sin(angle));
    vec2 radius = uWsTexelStep * uWsSoftness;
    shadow = sampleWsDepth(suv, receiverDist);
    for (int k = 0; k < 8; k++) {
      vec2 o = vogel8[k];
      vec2 r = vec2(o.x * rot.x - o.y * rot.y, o.x * rot.y + o.y * rot.x);
      shadow += sampleWsDepth(suv + r * radius, receiverDist);
    }
    shadow *= (1.0 / 9.0);
  }

  shadow *= saturate(uWsStrength) * fade;
  if (shadow <= 0.0005) discard;

  vec3 outCol = mix(vec3(1.0), saturate3(uWsTint), shadow);
  float ign = mcrIgn(gl_FragCoord.xy);
  outCol = saturate3(outCol + vec3((ign - 0.5) / 255.0));
  fragColor = vec4(outCol, 1.0);
}
`;
