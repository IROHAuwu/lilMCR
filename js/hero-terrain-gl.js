// Lightweight Pure WebGL2 Panoramic Dark Mountain Valley Hero (vladprozapas-inspired)
// Zero external dependencies (no Three.js / FBX download on homepage open).
// Features:
//   - Slightly elevated oblique vista with lowered left ridge for open valley sightlines
//   - Exact 1:1 ray-unprojection cursor tracking (light orb sits sub-pixel dead-center on pointer)
//   - Dynamically projected twilight blue-purple horizon band locked to the 3D camera horizon
//   - Scroll-linked parallax drift (camera gently tilts as the user scrolls past the hero)
//   - Auto-pauses when scrolled offscreen, tab hidden, or #lab is open (0% wasted GPU)

const TERRAIN_GLSL_HEIGHT = /* glsl */ `
float hash21(vec2 p) {
  p = fract(p * vec2(127.1, 311.7));
  p += dot(p, p + 34.23);
  return fract(p.x * p.y);
}

float vnoise(vec2 p) {
  vec2 i = floor(p);
  vec2 f = fract(p);
  vec2 u = f * f * (3.0 - 2.0 * f);
  float a = hash21(i);
  float b = hash21(i + vec2(1.0, 0.0));
  float c = hash21(i + vec2(0.0, 1.0));
  float d = hash21(i + vec2(1.0, 1.0));
  return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float ridgedOct(vec2 p) {
  float n = vnoise(p);
  float r = 1.0 - abs(n * 2.0 - 1.0);
  return r * r;
}

const mat2 OCT_ROT = mat2(0.80, -0.60, 0.60, 0.80);

float valleyHeight(vec2 xz, float t) {
  vec2 p = xz * 0.155 + vec2(0.0, -t * 0.004);
  vec2 warp = vec2(
    vnoise(p * 0.80 + vec2(1.7, 9.2)),
    vnoise(p * 0.80 + vec2(8.3, 2.8))
  );
  p += (warp - 0.5) * 0.78;

  float sum = 0.0;
  float amp = 1.38;
  float weight = 1.0;
  for (int i = 0; i < 4; i++) {
    float r = ridgedOct(p);
    r *= weight;
    weight = clamp(r * 1.50, 0.25, 1.0);
    sum += r * amp;
    p = OCT_ROT * p * 2.02 + vec2(3.1, -1.9);
    amp *= 0.50;
  }

  // Elevated oblique valley silhouette:
  // - Lowered, calm left foreground so the vista opens wide across the whole valley floor
  // - Sculpted sweeping right mountain massif with multi-tiered ridges (no sky clipping)
  // - Layered distant range tucked beneath the locked twilight horizon band
  float rightFlank = smoothstep(-3.8, 6.2, xz.x + sin(xz.y * 0.15) * 1.9) * smoothstep(-14.5, 4.2, xz.y);
  float rightPeak  = exp(-pow((xz.x - 7.4) / 7.6, 2.0) - pow((xz.y + 1.8) / 9.2, 2.0)) * 1.48;
  float leftFore   = smoothstep(0.6, -7.8, xz.x + cos(xz.y * 0.18) * 1.1) * smoothstep(-2.0, 9.0, xz.y) * 0.42;
  float midRidge   = exp(-pow((xz.x + 0.8) / 5.6, 2.0) - pow((xz.y + 5.2) / 5.4, 2.0)) * 0.62;
  float farRange   = smoothstep(-5.8, -17.5, xz.y) * (0.85 + 0.48 * sin(xz.x * 0.24 + 0.7));
  float centerDip  = 1.0 - 0.48 * exp(-pow((xz.x + 2.0) / 4.8, 2.0) - pow((xz.y - 1.0) / 7.0, 2.0));

  return (sum * (0.58 + 0.68 * rightFlank + 0.30 * farRange) * centerDip) + rightFlank * 1.14 + rightPeak + leftFore + midRidge - 1.56;
}

float valleyHeightFast(vec2 xz, float t) {
  vec2 p = xz * 0.155 + vec2(0.0, -t * 0.004);
  vec2 warp = vec2(
    vnoise(p * 0.80 + vec2(1.7, 9.2)),
    vnoise(p * 0.80 + vec2(8.3, 2.8))
  );
  p += (warp - 0.5) * 0.78;

  float sum = 0.0;
  float amp = 1.38;
  float weight = 1.0;
  for (int i = 0; i < 3; i++) {
    float r = ridgedOct(p);
    r *= weight;
    weight = clamp(r * 1.50, 0.25, 1.0);
    sum += r * amp;
    p = OCT_ROT * p * 2.02 + vec2(3.1, -1.9);
    amp *= 0.50;
  }

  float rightFlank = smoothstep(-3.8, 6.2, xz.x + sin(xz.y * 0.15) * 1.9) * smoothstep(-14.5, 4.2, xz.y);
  float rightPeak  = exp(-pow((xz.x - 7.4) / 7.6, 2.0) - pow((xz.y + 1.8) / 9.2, 2.0)) * 1.48;
  float leftFore   = smoothstep(0.6, -7.8, xz.x + cos(xz.y * 0.18) * 1.1) * smoothstep(-2.0, 9.0, xz.y) * 0.42;
  float midRidge   = exp(-pow((xz.x + 0.8) / 5.6, 2.0) - pow((xz.y + 5.2) / 5.4, 2.0)) * 0.62;
  float farRange   = smoothstep(-5.8, -17.5, xz.y) * (0.85 + 0.48 * sin(xz.x * 0.24 + 0.7));
  float centerDip  = 1.0 - 0.48 * exp(-pow((xz.x + 2.0) / 4.8, 2.0) - pow((xz.y - 1.0) / 7.0, 2.0));

  return (sum * (0.58 + 0.68 * rightFlank + 0.30 * farRange) * centerDip) + rightFlank * 1.14 + rightPeak + leftFore + midRidge - 1.56;
}
`;

// Exact JS mirror of valleyHeight() for 1:1 mouse ray-unprojection onto terrain slopes
function fractJS(x) { return x - Math.floor(x); }
function clampJS(x, lo, hi) { return x < lo ? lo : (x > hi ? hi : x); }
function smoothstepJS(e0, e1, x) {
  const t = clampJS((x - e0) / (e1 - e0), 0.0, 1.0);
  return t * t * (3.0 - 2.0 * t);
}
function hash21JS(px, py) {
  let x = fractJS(px * 127.1);
  let y = fractJS(py * 311.7);
  const d = x * (x + 34.23) + y * (y + 34.23);
  x += d; y += d;
  return fractJS(x * y);
}
function vnoiseJS(px, py) {
  const ix = Math.floor(px);
  const iy = Math.floor(py);
  const fx = px - ix;
  const fy = py - iy;
  const ux = fx * fx * (3.0 - 2.0 * fx);
  const uy = fy * fy * (3.0 - 2.0 * fy);
  const a = hash21JS(ix, iy);
  const b = hash21JS(ix + 1.0, iy);
  const c = hash21JS(ix, iy + 1.0);
  const d = hash21JS(ix + 1.0, iy + 1.0);
  const ab = a + (b - a) * ux;
  const cd = c + (d - c) * ux;
  return ab + (cd - ab) * uy;
}
function ridgedOctJS(px, py) {
  const n = vnoiseJS(px, py);
  const r = 1.0 - Math.abs(n * 2.0 - 1.0);
  return r * r;
}
function valleyHeightJS(x, z, t) {
  let px = x * 0.155;
  let py = z * 0.155 - t * 0.004;
  const wx = vnoiseJS(px * 0.80 + 1.7, py * 0.80 + 9.2);
  const wy = vnoiseJS(px * 0.80 + 8.3, py * 0.80 + 2.8);
  px += (wx - 0.5) * 0.78;
  py += (wy - 0.5) * 0.78;

  let sum = 0.0;
  let amp = 1.38;
  let weight = 1.0;
  for (let i = 0; i < 4; i++) {
    let r = ridgedOctJS(px, py) * weight;
    weight = clampJS(r * 1.50, 0.25, 1.0);
    sum += r * amp;
    // GLSL mat2(0.80, -0.60, 0.60, 0.80) is column-major: col0=(0.80,-0.60), col1=(0.60,0.80)
    const nx = (0.80 * px + 0.60 * py) * 2.02 + 3.1;
    const ny = (-0.60 * px + 0.80 * py) * 2.02 - 1.9;
    px = nx;
    py = ny;
    amp *= 0.50;
  }

  const rightFlank = smoothstepJS(-3.8, 6.2, x + Math.sin(z * 0.15) * 1.9) * smoothstepJS(-14.5, 4.2, z);
  const rightPeak  = Math.exp(-Math.pow((x - 7.4) / 7.6, 2.0) - Math.pow((z + 1.8) / 9.2, 2.0)) * 1.48;
  const leftFore   = smoothstepJS(0.6, -7.8, x + Math.cos(z * 0.18) * 1.1) * smoothstepJS(-2.0, 9.0, z) * 0.42;
  const midRidge   = Math.exp(-Math.pow((x + 0.8) / 5.6, 2.0) - Math.pow((z + 5.2) / 5.4, 2.0)) * 0.62;
  const farRange   = smoothstepJS(-5.8, -17.5, z) * (0.85 + 0.48 * Math.sin(x * 0.24 + 0.7));
  const centerDip  = 1.0 - 0.48 * Math.exp(-Math.pow((x + 2.0) / 4.8, 2.0) - Math.pow((z - 1.0) / 7.0, 2.0));

  return (sum * (0.58 + 0.68 * rightFlank + 0.30 * farRange) * centerDip) + rightFlank * 1.14 + rightPeak + leftFore + midRidge - 1.56;
}

// Pass 1: Fullscreen Midnight Sky + Horizon-Locked Blue-Purple Glow Band
const SKY_VERT = /* glsl */ `#version 300 es
precision highp float;
out vec2 vUv;
void main() {
  vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
  vUv = p;
  gl_Position = vec4(p * 2.0 - 1.0, 0.9999, 1.0);
}
`;

const SKY_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec2 vUv;
uniform float uLightNdcX;
uniform float uHorY;
uniform float uIntroP;
out vec4 fragColor;

float ign(vec2 fc) {
  return fract(52.9829189 * fract(dot(fc, vec2(0.06711056, 0.00583715))));
}

void main() {
  // Narrow, hushed blue-purple horizon band locked right behind the distant terrain silhouette
  float horY = clamp(uHorY, 0.48, 0.88);
  float band = exp(-pow((vUv.y - horY) * 14.5, 2.0));
  float upperMist = smoothstep(min(1.0, horY + 0.22), horY - 0.04, vUv.y) * 0.12;
  float horizShift = 0.70 + 0.30 * exp(-pow((vUv.x - (0.5 + uLightNdcX * 0.24)) * 2.2, 2.0));
  float bloom = smoothstep(0.08, 0.78, uIntroP);

  vec3 skyTop = vec3(0.00018, 0.00020, 0.00048);
  vec3 horTint = vec3(0.017, 0.015, 0.046);
  vec3 col = skyTop + horTint * (band * 0.86 + upperMist * 0.18) * horizShift * bloom;

  // Delicate linear horizon haze core hugging the peak line
  col += vec3(0.028, 0.024, 0.068) * exp(-pow((vUv.y - (horY - 0.008)) * 42.0, 2.0)) * horizShift * 0.75 * bloom;

  col = col / (col + vec3(0.88));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));
  col += (ign(gl_FragCoord.xy) - 0.5) / 255.0;
  fragColor = vec4(col, 1.0);
}
`;

// Pass 2.5: True 3D World-Space Monumental "lilMCR" (camera-aligned billboard to remove keystone tilt)
const WORD_VERT = /* glsl */ `#version 300 es
precision highp float;
in vec2 aPos;
uniform mat4 uViewProj;
uniform vec3 uWorldCenter;
uniform vec3 uWorldRight;
uniform vec3 uWorldUp;
uniform vec2 uWorldHalfSize;
out vec2 vUv;
out vec3 vWorldPos;
void main() {
  vec3 wp = uWorldCenter + uWorldRight * (aPos.x * uWorldHalfSize.x) + uWorldUp * (aPos.y * uWorldHalfSize.y);
  vUv = vec2(aPos.x * 0.5 + 0.5, aPos.y * 0.5 + 0.5);
  vWorldPos = wp;
  gl_Position = uViewProj * vec4(wp, 1.0);
}
`;

const WORD_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec2 vUv;
in vec3 vWorldPos;
uniform sampler2D uWordTex;
uniform vec3 uCamPos;
uniform vec3 uLightPos;
uniform float uScrollFade;
uniform float uMoveP;
uniform float uFadeInP;
out vec4 fragColor;

float ign(vec2 fc) {
  return fract(52.9829189 * fract(dot(fc, vec2(0.06711056, 0.00583715))));
}

void main() {
  vec2 uv = vec2(vUv.x, 1.0 - vUv.y);
  // Seamless optical LOD transition: soft glass de-blur in -> razor crisp at center -> distant DoF softness at horizon
  float centerLod = (1.0 - uFadeInP) * 2.85;
  float coreLod = max(centerLod, mix(0.0, 0.95, uMoveP));
  float haloLod = max(centerLod + 1.4, mix(2.2, 2.85, uMoveP));
  float core = texture(uWordTex, uv, coreLod).a;
  float halo = texture(uWordTex, uv, haloLod).a;
  float shape = clamp(core * 0.88 + halo * 0.24, 0.0, 1.0);
  if (shape <= 0.004) discard;

  // Real 3D distance to hovering mouse moonlight orb (matches terrain HDR lighting space)
  float dLight = length(uLightPos.xz - vWorldPos.xz);
  float moon = exp(-dLight * dLight * 0.0018);
  float horizLight = exp(-pow((vWorldPos.x - uLightPos.x * 2.2) * 0.068, 2.0));
  float litAmt = clamp(moon * 0.55 + horizLight * 0.65, 0.0, 1.0);
  float restBlend = smoothstep(0.25, 1.0, uMoveP);

  // Height-based horizon mist wrapping naturally over the base once resting behind ridges
  float mistLayer = smoothstep(4.6, -0.4, vWorldPos.y) * restBlend;
  vec3 hazeLinear = vec3(0.020, 0.018, 0.052);
  vec3 monoRest = mix(vec3(0.068, 0.066, 0.145), vec3(0.24, 0.23, 0.44), litAmt);
  vec3 monoCenter = vec3(0.58, 0.56, 0.86);
  vec3 monoLinear = mix(monoCenter, monoRest, restBlend);
  vec3 col = mix(monoLinear, hazeLinear, mistLayer * 0.52);

  // Subtle atmospheric halo tint (soft lavender aura at center -> distant blue-violet scatter at horizon)
  col += mix(vec3(0.18, 0.16, 0.34), vec3(0.048, 0.044, 0.11), restBlend) * halo * (0.45 + 0.55 * litAmt);

  // Match SKY_FRAG / TERRAIN_FRAG filmic shoulder & gamma encoding
  col = col / (col + vec3(0.88));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));
  col += (ign(gl_FragCoord.xy) - 0.5) / 255.0;

  // Seamless alpha transition: luminous center hero -> subtle atmospheric monolith behind peaks
  float vFade = mix(1.0, smoothstep(-1.1, 1.9, vWorldPos.y), restBlend);
  float restAlpha = (core * 0.48 + halo * 0.14) * (0.28 + 0.72 * vFade) * (0.72 + 0.28 * litAmt);
  float centerAlpha = core * 0.90 + halo * 0.22;
  float alpha = clamp(mix(centerAlpha, restAlpha, restBlend) * uFadeInP * uScrollFade, 0.0, 0.94);
  fragColor = vec4(col, alpha);
}
`;

function renderWordmarkCanvas(canvasEl) {
  const ctx = canvasEl.getContext('2d');
  if (!ctx) return;
  const w = canvasEl.width;
  const h = canvasEl.height;
  ctx.clearRect(0, 0, w, h);

  const label = 'lilMCR';
  const fontSize = Math.round(h * 0.86);
  ctx.font = `700 ${fontSize}px 'Jost', 'Futura', 'Segoe UI', system-ui, sans-serif`;
  ctx.textBaseline = 'middle';
  ctx.fillStyle = '#ffffff';

  // Wide monumental letter tracking centered inside the 2560x512 canvas
  const tracking = fontSize * 0.24;
  const chars = Array.from(label);
  const widths = chars.map((ch) => ctx.measureText(ch).width);
  const totalW = widths.reduce((acc, cw) => acc + cw, 0) + tracking * (chars.length - 1);
  let cursorX = (w - totalW) * 0.5;
  const centerY = h * 0.54;
  for (let i = 0; i < chars.length; i++) {
    ctx.fillText(chars[i], cursorX, centerY);
    cursorX += widths[i] + tracking;
  }
}

// Pass 2: Dramatic Dark Mountain Valley Mesh
const TERRAIN_VERT = /* glsl */ `#version 300 es
precision highp float;
in vec2 aPos;
uniform mat4 uViewProj;
uniform float uTime;
uniform vec2 uTerrainScale;
uniform float uIntroP;
out vec3 vWorldPos;
out vec2 vGridUv;
${TERRAIN_GLSL_HEIGHT}
void main() {
  vec2 xz = aPos * uTerrainScale + vec2(0.0, -4.5);
  float h = valleyHeight(xz, uTime);
  float rise = smoothstep(0.0, 1.0, uIntroP);
  h = mix(-7.5, h, rise);
  vec3 wp = vec3(xz.x, h, xz.y);
  vWorldPos = wp;
  vGridUv = aPos * 0.5 + 0.5;
  gl_Position = uViewProj * vec4(wp, 1.0);
}
`;

const TERRAIN_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec3 vWorldPos;
in vec2 vGridUv;
uniform vec3 uCamPos;
uniform vec3 uLightPos;
uniform float uTime;
uniform float uIntroP;
out vec4 fragColor;
${TERRAIN_GLSL_HEIGHT}

float calcShadow(vec3 ro, vec3 lp) {
  vec3 toL = lp - ro;
  float maxD = length(toL);
  vec3 rd = toL / max(maxD, 0.001);
  float sh = 1.0;
  float t = 0.24;
  for (int i = 0; i < 6; i++) {
    vec3 p = ro + rd * t;
    float th = valleyHeightFast(p.xz, uTime);
    sh = min(sh, clamp((p.y - th) * 1.95 + 0.04, 0.0, 1.0));
    t += 0.45 + float(i) * 0.28;
    if (t >= maxD || sh <= 0.01) break;
  }
  return smoothstep(0.0, 1.0, sh);
}

float ign(vec2 fc) {
  return fract(52.9829189 * fract(dot(fc, vec2(0.06711056, 0.00583715))));
}

void main() {
  vec2 xz = vWorldPos.xz;
  float eps = 0.085;
  float hc = valleyHeight(xz, uTime);
  float hx = valleyHeight(xz + vec2(eps, 0.0), uTime);
  float hz = valleyHeight(xz + vec2(0.0, eps), uTime);

  // Subtle rock micro-detail normal
  float me = 0.04;
  float m0 = ridgedOct(xz * 1.75);
  float mx = ridgedOct((xz + vec2(me, 0.0)) * 1.75) - m0;
  float mz = ridgedOct((xz + vec2(0.0, me)) * 1.75) - m0;

  vec3 N = normalize(vec3((hc - hx) - mx * 0.045, eps, (hc - hz) - mz * 0.045));
  vec3 V = normalize(uCamPos - vWorldPos);

  float avgN = 0.5 * (hx + hz);
  float curv = clamp((hc - avgN) * 6.5, -1.0, 1.0);
  float ao = clamp(0.26 + 0.52 * smoothstep(-1.2, 2.2, hc) + curv * 0.26, 0.12, 1.0);

  // Matte volcanic charcoal-slate albedo
  float grain = vnoise(xz * 9.0) * 0.5 + vnoise(xz * 24.0) * 0.5;
  vec3 albedo = mix(vec3(0.022, 0.023, 0.036), vec3(0.056, 0.057, 0.086), grain * 0.52 + smoothstep(-0.6, 2.2, hc) * 0.48);

  // 1. Hushed midnight ambient + distant horizon rim light
  vec3 horDir = normalize(vec3(0.24, 0.22, -0.95));
  float horNdl = clamp(dot(N, horDir), 0.0, 1.0);
  float fres = pow(1.0 - clamp(dot(N, V), 0.0, 1.0), 3.0);
  vec3 col = albedo * vec3(0.15, 0.16, 0.32) * ao;
  col += albedo * vec3(0.32, 0.30, 0.62) * horNdl * 0.54 * ao;
  col += vec3(0.35, 0.32, 0.68) * fres * smoothstep(-0.2, 0.85, curv + 0.38) * 0.075 * ao;

  // 2. Exact Cursor-Locked 3D Moonlight Source + Soft Ridge Self-Shadows
  vec3 toL = uLightPos - vWorldPos;
  float dist = length(toL);
  vec3 L = toL / max(dist, 0.001);
  vec3 H = normalize(L + V);

  float atten = 1.0 / (1.0 + dist * dist * 0.026);
  float pool = exp(-dist * dist * 0.011);
  float gain = atten * (0.36 + 0.64 * pool);

  float wrapNdl = clamp((dot(N, L) + 0.24) / 1.24, 0.0, 1.0);
  float spec = pow(clamp(dot(N, H), 0.0, 1.0), 20.0);
  float ridgeSpec = pow(clamp(dot(N, H), 0.0, 1.0), 7.0) * smoothstep(-0.10, 0.76, curv);
  float sh = calcShadow(vWorldPos, uLightPos);

  vec3 moonTint = vec3(0.49, 0.46, 0.94);
  vec3 moonCore = vec3(0.78, 0.76, 0.99);

  vec3 lit = vec3(0.0);
  lit += albedo * moonTint * wrapNdl * (0.10 + 2.65 * sh) * ao * 3.5;
  lit += moonCore * spec * (0.06 + 0.48 * sh) * 0.25;
  lit += moonTint * ridgeSpec * (0.18 + 0.82 * sh) * 0.19;
  col += lit * gain * 1.56;

  // 3. Soft atmospheric valley haze merging seamlessly into distant blue-purple horizon
  float camDist = length(uCamPos - vWorldPos);
  float fogAmt = 1.0 - exp(-camDist * camDist * 0.00105);
  vec3 fogColor = vec3(0.0034, 0.0032, 0.0092);
  // Subtle lower-left darkness cushion (foreground near camera is vGridUv.y -> 1.0)
  float titleZone = smoothstep(0.54, 0.0, vGridUv.x) * smoothstep(0.58, 0.94, vGridUv.y);
  col *= mix(1.0, 0.40, titleZone * 0.54);

  col = mix(col, fogColor, clamp(fogAmt * 0.88, 0.0, 0.92));

  // Soft side & horizon edge fade into deep obsidian (blends seamlessly from SKY_FRAG skyTop during intro)
  float edgeFade = smoothstep(0.0, 0.08, vGridUv.x) * smoothstep(1.0, 0.92, vGridUv.x) * smoothstep(0.0, 0.08, vGridUv.y);
  vec3 skyMatch = vec3(0.00018, 0.00020, 0.00048);
  col = mix(vec3(0.00048, 0.00058, 0.00160), col, edgeFade);
  col = mix(skyMatch, col, smoothstep(0.0, 0.86, uIntroP));

  col = col / (col + vec3(0.84));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));
  col += (ign(gl_FragCoord.xy) - 0.5) / 255.0;
  fragColor = vec4(col, 1.0);
}
`;

// Pass 3: Delicate Lit Micro-Dust Points (organic jittered shimmer on mountain slopes)
const DUST_VERT = /* glsl */ `#version 300 es
precision highp float;
in vec2 aPos;
uniform mat4 uViewProj;
uniform float uTime;
uniform float uDpr;
uniform vec2 uTerrainScale;
uniform vec3 uLightPos;
uniform float uIntroP;
out float vAlpha;
${TERRAIN_GLSL_HEIGHT}
void main() {
  vec2 jitter = vec2(
    hash21(aPos * 97.3 + vec2(3.1, 7.7)) - 0.5,
    hash21(aPos * 53.7 + vec2(11.3, 2.9)) - 0.5
  ) * 0.62;
  vec2 xz = aPos * uTerrainScale + vec2(0.0, -4.5) + jitter;
  float h = valleyHeight(xz, uTime);
  float rise = smoothstep(0.0, 1.0, uIntroP);
  vec3 wp = vec3(xz.x, mix(-7.5, h, rise) + 0.035, xz.y);
  gl_Position = uViewProj * vec4(wp, 1.0);

  float dist = length(uLightPos - wp);
  float reveal = exp(-dist * dist * 0.0145);
  float ridgeAmbient = smoothstep(0.3, 1.9, h) * 0.16;
  float rnd = 0.50 + 0.50 * hash21(floor(xz * 4.2));
  float edge = smoothstep(0.0, 0.12, aPos.x * 0.5 + 0.5) * smoothstep(1.0, 0.88, aPos.x * 0.5 + 0.5);
  vAlpha = clamp((reveal * 0.90 + ridgeAmbient) * rnd * edge, 0.0, 0.88) * smoothstep(0.45, 1.0, uIntroP);
  gl_PointSize = (1.25 + reveal * 1.35) * uDpr;
}
`;

const DUST_FRAG = /* glsl */ `#version 300 es
precision highp float;
in float vAlpha;
out vec4 fragColor;
void main() {
  float d = length(gl_PointCoord - 0.5);
  if (d > 0.5) discard;
  float soft = smoothstep(0.5, 0.08, d);
  fragColor = vec4(vec3(0.80, 0.78, 0.99), vAlpha * soft);
}
`;

// Pass 4: Delicate Floating Cursor Light Orb (exact mouse-ray pinpoint)
const ORB_VERT = /* glsl */ `#version 300 es
precision highp float;
uniform mat4 uViewProj;
uniform vec3 uLightPos;
uniform float uDpr;
void main() {
  gl_Position = uViewProj * vec4(uLightPos, 1.0);
  gl_PointSize = 24.0 * uDpr;
}
`;

const ORB_FRAG = /* glsl */ `#version 300 es
precision highp float;
uniform float uIntroP;
out vec4 fragColor;
void main() {
  float d = length(gl_PointCoord - 0.5) * 2.0;
  if (d > 1.0) discard;
  float core = smoothstep(0.28, 0.0, d);
  float halo = exp(-d * d * 7.2) * 0.42;
  vec3 col = mix(vec3(0.68, 0.66, 0.98), vec3(0.98, 0.98, 1.0), core);
  fragColor = vec4(col, clamp(core + halo, 0.0, 1.0) * smoothstep(0.55, 1.0, uIntroP));
}
`;

function compileShader(gl, type, src) {
  const s = gl.createShader(type);
  gl.shaderSource(s, src);
  gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) {
    const info = gl.getShaderInfoLog(s);
    gl.deleteShader(s);
    throw new Error(`Hero GL shader error: ${info}`);
  }
  return s;
}

function linkProgram(gl, vsSrc, fsSrc) {
  const vs = compileShader(gl, gl.VERTEX_SHADER, vsSrc);
  const fs = compileShader(gl, gl.FRAGMENT_SHADER, fsSrc);
  const p = gl.createProgram();
  gl.attachShader(p, vs);
  gl.attachShader(p, fs);
  gl.linkProgram(p);
  gl.deleteShader(vs);
  gl.deleteShader(fs);
  if (!gl.getProgramParameter(p, gl.LINK_STATUS)) {
    throw new Error(gl.getProgramInfoLog(p));
  }
  return p;
}

function perspectiveMat4(fovRad, aspect, near, far) {
  const f = 1.0 / Math.tan(fovRad * 0.5);
  const nf = 1.0 / (near - far);
  return new Float32Array([
    f / aspect, 0, 0, 0,
    0, f, 0, 0,
    0, 0, (far + near) * nf, -1,
    0, 0, 2 * far * near * nf, 0
  ]);
}

function lookAtMat4(eye, target, up) {
  let zx = eye[0] - target[0];
  let zy = eye[1] - target[1];
  let zz = eye[2] - target[2];
  let len = Math.hypot(zx, zy, zz) || 1;
  zx /= len; zy /= len; zz /= len;

  let xx = up[1] * zz - up[2] * zy;
  let xy = up[2] * zx - up[0] * zz;
  let xz = up[0] * zy - up[1] * zx;
  len = Math.hypot(xx, xy, xz) || 1;
  xx /= len; xy /= len; xz /= len;

  const yx = zy * xz - zz * xy;
  const yy = zz * xx - zx * xz;
  const yz = zx * xy - zy * xx;

  return new Float32Array([
    xx, yx, zx, 0,
    xy, yy, zy, 0,
    xz, yz, zz, 0,
    -(xx * eye[0] + xy * eye[1] + xz * eye[2]),
    -(yx * eye[0] + yy * eye[1] + yz * eye[2]),
    -(zx * eye[0] + zy * eye[1] + zz * eye[2]),
    1
  ]);
}

function mulMat4(a, b) {
  const out = new Float32Array(16);
  for (let c = 0; c < 4; c++) {
    for (let r = 0; r < 4; r++) {
      out[c * 4 + r] =
        a[0 * 4 + r] * b[c * 4 + 0] +
        a[1 * 4 + r] * b[c * 4 + 1] +
        a[2 * 4 + r] * b[c * 4 + 2] +
        a[3 * 4 + r] * b[c * 4 + 3];
    }
  }
  return out;
}

function invertMat4(m) {
  const out = new Float32Array(16);
  const a00 = m[0], a01 = m[1], a02 = m[2], a03 = m[3];
  const a10 = m[4], a11 = m[5], a12 = m[6], a13 = m[7];
  const a20 = m[8], a21 = m[9], a22 = m[10], a23 = m[11];
  const a30 = m[12], a31 = m[13], a32 = m[14], a33 = m[15];

  const b00 = a00 * a11 - a01 * a10;
  const b01 = a00 * a12 - a02 * a10;
  const b02 = a00 * a13 - a03 * a10;
  const b03 = a01 * a12 - a02 * a11;
  const b04 = a01 * a13 - a03 * a11;
  const b05 = a02 * a13 - a03 * a12;
  const b06 = a20 * a31 - a21 * a30;
  const b07 = a20 * a32 - a22 * a30;
  const b08 = a20 * a33 - a23 * a30;
  const b09 = a21 * a32 - a22 * a31;
  const b10 = a21 * a33 - a23 * a31;
  const b11 = a22 * a33 - a23 * a32;

  let det = b00 * b11 - b01 * b10 + b02 * b09 + b03 * b08 - b04 * b07 + b05 * b06;
  if (Math.abs(det) < 1e-8) return null;
  det = 1.0 / det;

  out[0] = (a11 * b11 - a12 * b10 + a13 * b09) * det;
  out[1] = (a02 * b10 - a01 * b11 - a03 * b09) * det;
  out[2] = (a31 * b05 - a32 * b04 + a33 * b03) * det;
  out[3] = (a22 * b04 - a21 * b05 - a23 * b03) * det;
  out[4] = (a12 * b08 - a10 * b11 - a13 * b07) * det;
  out[5] = (a00 * b11 - a02 * b08 + a03 * b07) * det;
  out[6] = (a32 * b02 - a30 * b05 - a33 * b01) * det;
  out[7] = (a20 * b05 - a22 * b02 + a23 * b01) * det;
  out[8] = (a10 * b10 - a11 * b08 + a13 * b06) * det;
  out[9] = (a01 * b08 - a00 * b10 - a03 * b06) * det;
  out[10] = (a30 * b04 - a31 * b02 + a33 * b00) * det;
  out[11] = (a21 * b02 - a20 * b04 - a23 * b00) * det;
  out[12] = (a11 * b07 - a10 * b09 - a12 * b06) * det;
  out[13] = (a00 * b09 - a01 * b07 + a02 * b06) * det;
  out[14] = (a31 * b01 - a30 * b03 - a32 * b00) * det;
  out[15] = (a20 * b03 - a21 * b01 + a22 * b00) * det;
  return out;
}

function unprojectPoint(invVp, ndcX, ndcY, ndcZ) {
  const x = invVp[0] * ndcX + invVp[4] * ndcY + invVp[8] * ndcZ + invVp[12];
  const y = invVp[1] * ndcX + invVp[5] * ndcY + invVp[9] * ndcZ + invVp[13];
  const z = invVp[2] * ndcX + invVp[6] * ndcY + invVp[10] * ndcZ + invVp[14];
  const w = invVp[3] * ndcX + invVp[7] * ndcY + invVp[11] * ndcZ + invVp[15];
  const iw = Math.abs(w) > 1e-6 ? 1.0 / w : 1.0;
  return [x * iw, y * iw, z * iw];
}

function projectHorizonY(vpMat, camPos) {
  // Project directly behind the distant terrain silhouette edge (z = -29.0) so zero gap appears
  const hx = camPos[0];
  const hy = 0.25;
  const hz = -29.0;
  const cy = vpMat[1] * hx + vpMat[5] * hy + vpMat[9] * hz + vpMat[13];
  const cw = vpMat[3] * hx + vpMat[7] * hy + vpMat[11] * hz + vpMat[15];
  if (Math.abs(cw) < 1e-6) return 0.74;
  return clampJS((cy / cw) * 0.5 + 0.5, 0.48, 0.88);
}

// Compute exact world light position lying on the cursor's camera ray just above the terrain slope
function raycastCursorLight(invVp, ndcX, ndcY, elapsed) {
  const nearP = unprojectPoint(invVp, ndcX, ndcY, -1.0);
  const farP = unprojectPoint(invVp, ndcX, ndcY, 1.0);
  let dx = farP[0] - nearP[0];
  let dy = farP[1] - nearP[1];
  let dz = farP[2] - nearP[2];
  const len = Math.hypot(dx, dy, dz) || 1.0;
  dx /= len; dy /= len; dz /= len;

  // Coarse march along ray to hit the terrain ridge under the cursor
  let prevT = 2.0;
  let prevDiff = nearP[1] + dy * prevT - valleyHeightJS(nearP[0] + dx * prevT, nearP[2] + dz * prevT, elapsed);
  let hitT = -1;
  for (let t = 3.2; t <= 44.0; t += 1.35) {
    const px = nearP[0] + dx * t;
    const py = nearP[1] + dy * t;
    const pz = nearP[2] + dz * t;
    const diff = py - valleyHeightJS(px, pz, elapsed);
    if (diff <= 0.0 && prevDiff > 0.0) {
      // Binary refine for sub-unit terrain hug
      let lo = prevT;
      let hi = t;
      for (let k = 0; k < 4; k++) {
        const mid = (lo + hi) * 0.5;
        const mDiff = nearP[1] + dy * mid - valleyHeightJS(nearP[0] + dx * mid, nearP[2] + dz * mid, elapsed);
        if (mDiff > 0.0) lo = mid; else hi = mid;
      }
      hitT = (lo + hi) * 0.5;
      break;
    }
    prevT = t;
    prevDiff = diff;
  }

  // Hover slightly back along the ray (still on the exact same pixel!) so lighting bathes surrounding ridges
  const tLight = hitT > 0 ? clampJS(hitT - 1.25, 4.5, 29.0) : 22.0;
  return [nearP[0] + dx * tLight, nearP[1] + dy * tLight, nearP[2] + dz * tLight];
}

function buildGrid(segX, segY) {
  const verts = new Float32Array((segX + 1) * (segY + 1) * 2);
  let vp = 0;
  for (let iy = 0; iy <= segY; iy++) {
    const v = (iy / segY) * 2 - 1;
    for (let ix = 0; ix <= segX; ix++) {
      const u = (ix / segX) * 2 - 1;
      verts[vp++] = u;
      verts[vp++] = v;
    }
  }
  const indices = new Uint32Array(segX * segY * 6);
  let ip = 0;
  const row = segX + 1;
  for (let iy = 0; iy < segY; iy++) {
    for (let ix = 0; ix < segX; ix++) {
      const a = iy * row + ix;
      const b = a + 1;
      const c = a + row;
      const d = c + 1;
      indices[ip++] = a; indices[ip++] = c; indices[ip++] = b;
      indices[ip++] = b; indices[ip++] = c; indices[ip++] = d;
    }
  }
  return { verts, indices };
}

export function mountHeroTerrainGL(canvas, heroSection, opts = {}) {
  if (!canvas || !heroSection) return () => {};
  const getScrollProgress = typeof opts.getScrollProgress === 'function' ? opts.getScrollProgress : () => 0;
  const playIntro = Boolean(opts.playIntro);
  const onIntroUIReveal = typeof opts.onIntroUIReveal === 'function' ? opts.onIntroUIReveal : null;

  const gl = canvas.getContext('webgl2', {
    alpha: false,
    antialias: true,
    depth: true,
    powerPreference: 'default',
    stencil: false
  });
  if (!gl) return () => {};

  const reducedMotion = Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);

  let skyProg, wordProg, terProg, dustProg, orbProg;
  try {
    skyProg = linkProgram(gl, SKY_VERT, SKY_FRAG);
    wordProg = linkProgram(gl, WORD_VERT, WORD_FRAG);
    terProg = linkProgram(gl, TERRAIN_VERT, TERRAIN_FRAG);
    dustProg = linkProgram(gl, DUST_VERT, DUST_FRAG);
    orbProg = linkProgram(gl, ORB_VERT, ORB_FRAG);
  } catch (err) {
    console.warn('Hero 3D valley disabled:', err);
    return () => {};
  }

  // Offscreen high-res pure wordmark texture (auto-upgrades once Jost font loads)
  const wordCanvas = document.createElement('canvas');
  wordCanvas.width = 2560;
  wordCanvas.height = 512;
  renderWordmarkCanvas(wordCanvas);

  const wordTex = gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D, wordTex);
  gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, wordCanvas);
  gl.generateMipmap(gl.TEXTURE_2D);

  const refreshWordTex = () => {
    if (disposed) return;
    renderWordmarkCanvas(wordCanvas);
    gl.bindTexture(gl.TEXTURE_2D, wordTex);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, wordCanvas);
    gl.generateMipmap(gl.TEXTURE_2D);
    if (reducedMotion) drawFrame(performance.now());
  };

  const wordQuadVerts = new Float32Array([
    -1, -1,  1, -1, -1,  1,
    -1,  1,  1, -1,  1,  1
  ]);
  const wordVao = gl.createVertexArray();
  gl.bindVertexArray(wordVao);
  const wordVbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, wordVbo);
  gl.bufferData(gl.ARRAY_BUFFER, wordQuadVerts, gl.STATIC_DRAW);
  const wordAPos = gl.getAttribLocation(wordProg, 'aPos');
  gl.enableVertexAttribArray(wordAPos);
  gl.vertexAttribPointer(wordAPos, 2, gl.FLOAT, false, 0, 0);
  gl.bindVertexArray(null);

  const isNarrow = window.innerWidth < 760;
  const meshData = buildGrid(isNarrow ? 98 : 176, isNarrow ? 76 : 128);
  const dustData = buildGrid(isNarrow ? 54 : 108, isNarrow ? 42 : 80);

  // Terrain VAO
  const terVao = gl.createVertexArray();
  gl.bindVertexArray(terVao);
  const terVbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, terVbo);
  gl.bufferData(gl.ARRAY_BUFFER, meshData.verts, gl.STATIC_DRAW);
  const terAPos = gl.getAttribLocation(terProg, 'aPos');
  gl.enableVertexAttribArray(terAPos);
  gl.vertexAttribPointer(terAPos, 2, gl.FLOAT, false, 0, 0);
  const terEbo = gl.createBuffer();
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, terEbo);
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, meshData.indices, gl.STATIC_DRAW);
  gl.bindVertexArray(null);

  // Dust points VAO
  const dustVao = gl.createVertexArray();
  gl.bindVertexArray(dustVao);
  const dustVbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, dustVbo);
  gl.bufferData(gl.ARRAY_BUFFER, dustData.verts, gl.STATIC_DRAW);
  const dustAPos = gl.getAttribLocation(dustProg, 'aPos');
  gl.enableVertexAttribArray(dustAPos);
  gl.vertexAttribPointer(dustAPos, 2, gl.FLOAT, false, 0, 0);
  gl.bindVertexArray(null);

  const emptyVao = gl.createVertexArray();

  // Uniform locations
  const skyULightX = gl.getUniformLocation(skyProg, 'uLightNdcX');
  const skyUHorY = gl.getUniformLocation(skyProg, 'uHorY');
  const skyUIntro = gl.getUniformLocation(skyProg, 'uIntroP');
  const wordU = {
    vp: gl.getUniformLocation(wordProg, 'uViewProj'),
    center: gl.getUniformLocation(wordProg, 'uWorldCenter'),
    right: gl.getUniformLocation(wordProg, 'uWorldRight'),
    up: gl.getUniformLocation(wordProg, 'uWorldUp'),
    half: gl.getUniformLocation(wordProg, 'uWorldHalfSize'),
    tex: gl.getUniformLocation(wordProg, 'uWordTex'),
    cam: gl.getUniformLocation(wordProg, 'uCamPos'),
    light: gl.getUniformLocation(wordProg, 'uLightPos'),
    scrollFade: gl.getUniformLocation(wordProg, 'uScrollFade'),
    moveP: gl.getUniformLocation(wordProg, 'uMoveP'),
    fadeInP: gl.getUniformLocation(wordProg, 'uFadeInP')
  };
  const terU = {
    vp: gl.getUniformLocation(terProg, 'uViewProj'),
    t: gl.getUniformLocation(terProg, 'uTime'),
    scale: gl.getUniformLocation(terProg, 'uTerrainScale'),
    cam: gl.getUniformLocation(terProg, 'uCamPos'),
    light: gl.getUniformLocation(terProg, 'uLightPos'),
    intro: gl.getUniformLocation(terProg, 'uIntroP')
  };
  const dustU = {
    vp: gl.getUniformLocation(dustProg, 'uViewProj'),
    t: gl.getUniformLocation(dustProg, 'uTime'),
    dpr: gl.getUniformLocation(dustProg, 'uDpr'),
    scale: gl.getUniformLocation(dustProg, 'uTerrainScale'),
    light: gl.getUniformLocation(dustProg, 'uLightPos'),
    intro: gl.getUniformLocation(dustProg, 'uIntroP')
  };
  const orbU = {
    vp: gl.getUniformLocation(orbProg, 'uViewProj'),
    light: gl.getUniformLocation(orbProg, 'uLightPos'),
    dpr: gl.getUniformLocation(orbProg, 'uDpr'),
    intro: gl.getUniformLocation(orbProg, 'uIntroP')
  };

  gl.enable(gl.CULL_FACE);
  gl.cullFace(gl.BACK);
  gl.clearColor(0.025, 0.026, 0.048, 1.0);

  let width = 1;
  let height = 1;
  let dpr = 1;
  const resize = () => {
    const rect = heroSection.getBoundingClientRect();
    dpr = Math.min(window.devicePixelRatio || 1, isNarrow ? 1.25 : 1.5);
    width = Math.max(1, Math.floor(rect.width * dpr));
    height = Math.max(1, Math.floor(rect.height * dpr));
    if (canvas.width !== width || canvas.height !== height) {
      canvas.width = width;
      canvas.height = height;
    }
    gl.viewport(0, 0, width, height);
  };
  resize();

  const ro = new ResizeObserver(() => resize());
  ro.observe(heroSection);

  // Separate crisp orb cursor state from calm camera parallax state
  let targetNdcX = 0.24;
  let targetNdcY = 0.02;
  let orbNdcX = 0.24;
  let orbNdcY = 0.02;
  let camNdcX = 0.24;
  let camNdcY = 0.02;
  let userMovedPointer = false;
  let lastPointerMoveAt = 0;

  const updatePointer = (clientX, clientY) => {
    const rect = heroSection.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) return;
    targetNdcX = clampJS(((clientX - rect.left) / rect.width) * 2.0 - 1.0, -1.0, 1.0);
    targetNdcY = clampJS(1.0 - ((clientY - rect.top) / rect.height) * 2.0, -1.0, 1.0);
    userMovedPointer = true;
    lastPointerMoveAt = performance.now();
  };

  const onPointerMove = (e) => {
    if (!inView || document.body.classList.contains('is-lab-open')) return;
    updatePointer(e.clientX, e.clientY);
  };
  const onTouchMove = (e) => {
    if (!inView || document.body.classList.contains('is-lab-open')) return;
    if (e.touches && e.touches[0]) {
      updatePointer(e.touches[0].clientX, e.touches[0].clientY);
    }
  };
  window.addEventListener('pointermove', onPointerMove, { passive: true });
  heroSection.addEventListener('touchmove', onTouchMove, { passive: true });

  let inView = true;
  const io = new IntersectionObserver(
    (entries) => {
      inView = entries.some((en) => en.isIntersecting);
    },
    { threshold: 0.01 }
  );
  io.observe(heroSection);

  let disposed = false;
  let markedReady = false;
  let didSignalUI = false;
  let rafId = 0;

  // Refresh wordmark texture once Google Font 'Jost' finishes loading
  if (document.fonts && typeof document.fonts.load === 'function') {
    document.fonts.load("700 320px 'Jost'").then(() => refreshWordTex()).catch(() => {});
  }
  const startAt = performance.now();
  let lastFrame = startAt;
  const fovRad = (46 * Math.PI) / 180;
  let scrollSmooth = 0;

  const drawFrame = (now) => {
    const dt = Math.min(0.05, Math.max(0.001, (now - lastFrame) * 0.001));
    lastFrame = now;
    const elapsed = (now - startAt) * 0.001;

    const idleLong = userMovedPointer && (now - lastPointerMoveAt > 12000);
    if (!reducedMotion && (!userMovedPointer || idleLong)) {
      targetNdcX = 0.22 + Math.sin(elapsed * 0.21) * 0.40;
      targetNdcY = 0.00 + Math.cos(elapsed * 0.16) * 0.16;
    }

    // Crisp near-1:1 orb tracking right under mouse cursor, silky slower camera parallax
    const orbAlpha = userMovedPointer && !idleLong ? (1.0 - Math.exp(-dt * 34.0)) : (1.0 - Math.exp(-dt * 2.2));
    const camAlpha = 1.0 - Math.exp(-dt * 3.8);
    orbNdcX += (targetNdcX - orbNdcX) * orbAlpha;
    orbNdcY += (targetNdcY - orbNdcY) * orbAlpha;
    camNdcX += (targetNdcX - camNdcX) * camAlpha;
    camNdcY += (targetNdcY - camNdcY) * camAlpha;

    const rawScroll = clampJS(getScrollProgress(), 0.0, 1.0);
    scrollSmooth += (rawScroll - scrollSmooth) * (1.0 - Math.exp(-dt * 10.0));

    // Unified 3.4s cinematic intro clock (single 3D lilMCR glides seamlessly from dead-center behind the rising mountains)
    const runIntro = playIntro && !reducedMotion;
    const smooth01 = (t) => t * t * (3.0 - 2.0 * t);
    const easeInOutCubic = (t) => (t < 0.5 ? 4.0 * t * t * t : 1.0 - Math.pow(-2.0 * t + 2.0, 3.0) / 2.0);
    const easeOutCubic = (t) => 1.0 - Math.pow(1.0 - t, 3.0);

    // 0.00 -> 0.85s: lilMCR de-blurs & materializes dead-center
    const fadeInP = runIntro ? easeOutCubic(clampJS(elapsed / 0.85, 0.0, 1.0)) : 1.0;
    // 1.05 -> 2.25s (1.20s smooth glide): lilMCR clears the far ridge (-30.5) BEFORE mountains rise!
    const moveP = runIntro ? easeInOutCubic(clampJS((elapsed - 1.05) / 1.20, 0.0, 1.0)) : 1.0;
    // 1.90 -> 3.60s (1.70s majestic rise): starts gently with easeInOutCubic -> zero collision with moving text
    const terrainP = runIntro ? easeInOutCubic(clampJS((elapsed - 1.90) / 1.70, 0.0, 1.0)) : 1.0;
    // 3.05s: reveal topbar (slides down from top edge) & left rail in frame-locked sync
    if (runIntro && !didSignalUI && elapsed >= 3.05) {
      didSignalUI = true;
      if (onIntroUIReveal) onIntroUIReveal();
    }
    const skyP = runIntro ? smooth01(clampJS((elapsed - 1.65) / 1.60, 0.0, 1.0)) : 1.0;

    // Elevated oblique overview (~22.6° pitch at rest, deepening gently on scroll)
    const camPos = [
      camNdcX * 0.85,
      6.95 + camNdcY * 0.24 + scrollSmooth * 1.25,
      12.2 + scrollSmooth * 1.5
    ];
    const camTarget = [
      camNdcX * 0.46 + 0.30,
      -0.55 + camNdcY * 0.16 - scrollSmooth * 1.45,
      -5.8
    ];
    const aspect = width / Math.max(1, height);
    const vpMat = mulMat4(
      perspectiveMat4(fovRad, aspect, 0.25, 82.0),
      lookAtMat4(camPos, camTarget, [0, 1, 0])
    );

    const invVp = invertMat4(vpMat);
    const lightPos = invVp
      ? raycastCursorLight(invVp, orbNdcX, orbNdcY, reducedMotion ? 0.0 : elapsed)
      : [orbNdcX * 7.0, 1.8 + orbNdcY * 1.2, -1.0];
    const horY = projectHorizonY(vpMat, camPos);

    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);

    // 1. Sky + horizon-locked twilight glow band
    gl.disable(gl.DEPTH_TEST);
    gl.depthMask(false);
    gl.disable(gl.BLEND);
    gl.useProgram(skyProg);
    gl.uniform1f(skyULightX, orbNdcX);
    gl.uniform1f(skyUHorY, horY);
    gl.uniform1f(skyUIntro, skyP);
    gl.bindVertexArray(emptyVao);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    // 2. Mountain Valley Mesh (skip until rise begins so centered intro has zero horizontal seam!)
    gl.enable(gl.DEPTH_TEST);
    gl.depthMask(true);
    if (terrainP > 0.002) {
      gl.useProgram(terProg);
      gl.bindVertexArray(terVao);
      gl.uniformMatrix4fv(terU.vp, false, vpMat);
      gl.uniform1f(terU.t, reducedMotion ? 0.0 : elapsed);
      gl.uniform2f(terU.scale, 32.0, 26.0);
      gl.uniform3f(terU.cam, camPos[0], camPos[1], camPos[2]);
      gl.uniform3f(terU.light, lightPos[0], lightPos[1], lightPos[2]);
      gl.uniform1f(terU.intro, terrainP);
      gl.drawElements(gl.TRIANGLES, meshData.indices.length, gl.UNSIGNED_INT, 0);
    }

    // 2.5 SINGLE Unified 3D World-Space "lilMCR":
    // Starts dead-center on camera optical axis (d=22) -> glides smoothly into resting horizon monolith (0.30, 1.65, -34.2)
    // Zero duplicate HTML text, zero font/size/color handoff jump!
    const aspectScale = clampJS(aspect / 1.05, 0.42, 1.0);
    const texRatio = wordCanvas.width / wordCanvas.height;
    const restHalfH = 4.72 * aspectScale;
    const restY = 1.65 + (1.0 - aspectScale) * 0.85;
    const restX = 0.30;
    const restZ = -34.2;

    let fwdX = camTarget[0] - camPos[0];
    let fwdY = camTarget[1] - camPos[1];
    let fwdZ = camTarget[2] - camPos[2];
    const fwdLen = Math.hypot(fwdX, fwdY, fwdZ) || 1.0;
    fwdX /= fwdLen; fwdY /= fwdLen; fwdZ /= fwdLen;
    // right = normalize(cross(fwd, worldUp(0,1,0))) = (-fwdZ, 0, fwdX)
    let rX = -fwdZ, rY = 0.0, rZ = fwdX;
    const rLen = Math.hypot(rX, rY, rZ) || 1.0;
    rX /= rLen; rZ /= rLen;
    // camUp = cross(right, fwd)
    const uX = rY * fwdZ - rZ * fwdY;
    const uY = rZ * fwdX - rX * fwdZ;
    const uZ = rX * fwdY - rY * fwdX;

    // Dead-center 3D position at rest camera distance d = 22
    const cDist = 22.0;
    const cenX = camPos[0] + fwdX * cDist;
    const cenY = camPos[1] + fwdY * cDist;
    const cenZ = camPos[2] + fwdZ * cDist;
    const cenHalfH = 2.05 * clampJS(aspect / 1.15, 0.45, 1.05) * (0.94 + 0.06 * fadeInP);

    const wX = cenX + (restX - cenX) * moveP;
    const wY = cenY + (restY - cenY) * moveP;
    const wZ = cenZ + (restZ - cenZ) * moveP;
    const wordHalfH = cenHalfH + (restHalfH - cenHalfH) * moveP;
    const wordHalfW = wordHalfH * texRatio;

    gl.enable(gl.BLEND);
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
    gl.depthMask(false);
    gl.useProgram(wordProg);
    gl.bindVertexArray(wordVao);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, wordTex);
    gl.uniform1i(wordU.tex, 0);
    gl.uniformMatrix4fv(wordU.vp, false, vpMat);
    gl.uniform3f(wordU.center, wX, wY, wZ);
    gl.uniform3f(wordU.right, rX, rY, rZ);
    gl.uniform3f(wordU.up, uX, uY, uZ);
    gl.uniform2f(wordU.half, wordHalfW, wordHalfH);
    gl.uniform3f(wordU.cam, camPos[0], camPos[1], camPos[2]);
    gl.uniform3f(wordU.light, lightPos[0], lightPos[1], lightPos[2]);
    gl.uniform1f(wordU.scrollFade, clampJS(1.0 - scrollSmooth * 0.9, 0.0, 1.0));
    gl.uniform1f(wordU.moveP, moveP);
    gl.uniform1f(wordU.fadeInP, fadeInP);
    gl.drawArrays(gl.TRIANGLES, 0, 6);

    // 3. Additive sparkling dust grid revealed where the mouse light lands
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE);
    gl.depthMask(false);
    gl.useProgram(dustProg);
    gl.bindVertexArray(dustVao);
    gl.uniformMatrix4fv(dustU.vp, false, vpMat);
    gl.uniform1f(dustU.t, reducedMotion ? 0.0 : elapsed);
    gl.uniform1f(dustU.dpr, dpr);
    gl.uniform2f(dustU.scale, 32.0, 26.0);
    gl.uniform3f(dustU.light, lightPos[0], lightPos[1], lightPos[2]);
    gl.uniform1f(dustU.intro, terrainP);
    gl.drawArrays(gl.POINTS, 0, dustData.verts.length / 2);

    // 4. Tiny crisp floating cursor-light pinpoint orb (exact pixel alignment on ray)
    gl.disable(gl.DEPTH_TEST);
    gl.useProgram(orbProg);
    gl.bindVertexArray(emptyVao);
    gl.uniformMatrix4fv(orbU.vp, false, vpMat);
    gl.uniform3f(orbU.light, lightPos[0], lightPos[1], lightPos[2]);
    gl.uniform1f(orbU.dpr, dpr);
    gl.uniform1f(orbU.intro, terrainP);
    gl.drawArrays(gl.POINTS, 0, 1);

    gl.depthMask(true);
    gl.disable(gl.BLEND);
    gl.bindVertexArray(null);

    if (!markedReady) {
      markedReady = true;
      canvas.classList.add('is-ready');
    }
  };

  const loop = (now) => {
    if (disposed) return;
    rafId = requestAnimationFrame(loop);
    if (!inView || document.hidden || document.body.classList.contains('is-lab-open')) {
      lastFrame = now;
      return;
    }
    drawFrame(now);
  };

  drawFrame(startAt);
  if (!reducedMotion) {
    rafId = requestAnimationFrame(loop);
  }

  return () => {
    disposed = true;
    cancelAnimationFrame(rafId);
    ro.disconnect();
    io.disconnect();
    window.removeEventListener('pointermove', onPointerMove);
    heroSection.removeEventListener('touchmove', onTouchMove);
    gl.deleteBuffer(terVbo);
    gl.deleteBuffer(terEbo);
    gl.deleteBuffer(dustVbo);
    gl.deleteBuffer(wordVbo);
    gl.deleteTexture(wordTex);
    gl.deleteVertexArray(terVao);
    gl.deleteVertexArray(dustVao);
    gl.deleteVertexArray(wordVao);
    gl.deleteVertexArray(emptyVao);
    gl.deleteProgram(skyProg);
    gl.deleteProgram(wordProg);
    gl.deleteProgram(terProg);
    gl.deleteProgram(dustProg);
    gl.deleteProgram(orbProg);
  };
}
