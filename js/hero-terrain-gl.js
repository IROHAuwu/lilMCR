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

const TERRAIN_GLSL_RIPPLES = /* glsl */ `
uniform vec4 uRipples[6];

vec2 rippleSample(vec2 xz) {
  float disp = 0.0;
  float glow = 0.0;
  for (int i = 0; i < 6; i++) {
    vec4 rp = uRipples[i];
    float age = rp.z;
    float str = rp.w;
    if (age <= 0.0 || age > 4.8 || str <= 0.001) continue;
    float d = length(xz - rp.xy);
    float front = age * 2.85;
    float fade = exp(-age * 0.62) * str;
    // Serene elastic Skin Press depression at click center
    float indent = -0.34 * exp(-d * d * 0.62) * exp(-age * 1.45) * str;
    // Slow, velvety traveling concentric wave crest
    float band = exp(-pow((d - front) * 0.72, 2.0));
    float wave = 0.14 * sin((d - front) * 2.35) * band * fade;
    disp += indent + wave;
    glow += (exp(-pow((d - front) * 1.25, 2.0)) * 0.72 + exp(-d * d * 1.15) * exp(-age * 1.85) * 0.55) * fade;
  }
  return vec2(disp, clamp(glow, 0.0, 2.2));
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
uniform float uTime;
uniform float uAuroraAmt;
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

  // Quiet aurora moon surge sweeping behind the peaks once all 4 shader sparks awaken
  if (uAuroraAmt > 0.001) {
    float wave1 = sin(vUv.x * 5.2 + uTime * 0.38) * 0.045 + sin(vUv.x * 11.4 - uTime * 0.27) * 0.018;
    float curtain = exp(-pow((vUv.y - (horY + 0.11 + wave1)) * 7.8, 2.0));
    float rays = 0.62 + 0.38 * sin(vUv.x * 28.0 + uTime * 0.62 + wave1 * 18.0);
    vec3 aurCol = mix(vec3(0.045, 0.036, 0.135), vec3(0.028, 0.072, 0.140), clamp((vUv.y - horY) * 3.8, 0.0, 1.0));
    col += aurCol * curtain * rays * uAuroraAmt * bloom * 0.88;
  }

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
uniform float uProgressBoost;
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
  vec3 monoRest = mix(vec3(0.068, 0.066, 0.145), vec3(0.24, 0.23, 0.44), litAmt) * (1.0 + uProgressBoost * 0.65);
  vec3 monoCenter = vec3(0.58, 0.56, 0.86);
  vec3 monoLinear = mix(monoCenter, monoRest, restBlend);
  vec3 col = mix(monoLinear, hazeLinear, mistLayer * 0.52);

  // Subtle atmospheric halo tint (soft lavender aura at center -> distant blue-violet scatter at horizon)
  col += mix(vec3(0.18, 0.16, 0.34), vec3(0.048, 0.044, 0.11) * (1.0 + uProgressBoost * 0.9), restBlend) * halo * (0.45 + 0.55 * litAmt);

  // Match SKY_FRAG / TERRAIN_FRAG filmic shoulder & gamma encoding
  col = col / (col + vec3(0.88));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));
  col += (ign(gl_FragCoord.xy) - 0.5) / 255.0;

  // Seamless alpha transition: luminous center hero -> subtle atmospheric monolith behind peaks
  float vFade = mix(1.0, smoothstep(-1.1, 1.9, vWorldPos.y), restBlend);
  float restAlpha = (core * 0.48 + halo * 0.14) * (0.28 + 0.72 * vFade) * (0.72 + 0.28 * litAmt) * (1.0 + uProgressBoost * 0.32);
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

// Pass 0 (One-Time Init): Seamless 512x512 Volcanic Basalt PBR Texture Baker
// Generates tileable Albedo, Sobel Tangent-Space Normal, and ORM (AO / Roughness / Height)
const PBR_BAKE_VERT = /* glsl */ `#version 300 es
precision highp float;
out vec2 vUv;
void main() {
  vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
  vUv = p;
  gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}
`;

const PBR_BAKE_HEIGHT_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec2 vUv;
out vec4 fragColor;

vec2 hash2P(vec2 p, float period) {
  p = mod(p + period, period);
  p = vec2(dot(p, vec2(127.1, 311.7)), dot(p, vec2(269.5, 183.3)));
  return fract(sin(p) * 43758.5453123);
}

float vnoiseP(vec2 uv, float period) {
  vec2 p = uv * period;
  vec2 i = floor(p);
  vec2 f = fract(p);
  vec2 u = f * f * (3.0 - 2.0 * f);
  float a = hash2P(i, period).x;
  float b = hash2P(i + vec2(1.0, 0.0), period).x;
  float c = hash2P(i + vec2(0.0, 1.0), period).x;
  float d = hash2P(i + vec2(1.0, 1.0), period).x;
  return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float fbmP(vec2 uv, float basePeriod) {
  float sum = 0.0;
  float amp = 0.52;
  float p = basePeriod;
  for (int i = 0; i < 4; i++) {
    sum += vnoiseP(uv, p) * amp;
    p *= 2.0;
    amp *= 0.50;
  }
  return sum;
}

float ridgedFbmP(vec2 uv, float basePeriod) {
  float sum = 0.0;
  float amp = 0.55;
  float p = basePeriod;
  for (int i = 0; i < 4; i++) {
    float n = vnoiseP(uv, p);
    float r = 1.0 - abs(n * 2.0 - 1.0);
    sum += r * r * amp;
    p *= 2.0;
    amp *= 0.48;
  }
  return sum;
}

vec3 worleyP(vec2 uv, float period) {
  vec2 p = uv * period;
  vec2 n = floor(p);
  vec2 f = fract(p);
  float f1 = 8.0;
  float f2 = 8.0;
  float id = 0.0;
  for (int y = -1; y <= 1; y++) {
    for (int x = -1; x <= 1; x++) {
      vec2 g = vec2(float(x), float(y));
      vec2 h = hash2P(n + g, period);
      vec2 o = 0.14 + 0.72 * h;
      vec2 r = g + o - f;
      float d = dot(r, r);
      if (d < f1) {
        f2 = f1;
        f1 = d;
        id = h.x;
      } else if (d < f2) {
        f2 = d;
      }
    }
  }
  return vec3(sqrt(max(f2, 0.0)) - sqrt(max(f1, 0.0)), id, sqrt(max(f1, 0.0)));
}

void main() {
  // Multi-scale organic domain warp for fractured volcanic slate (zero mud-polygon look)
  vec2 w1 = vec2(
    fbmP(vUv + vec2(0.13, 0.37), 4.0) - 0.5,
    fbmP(vUv + vec2(0.61, 0.19), 4.0) - 0.5
  ) * 0.16;
  vec2 w2 = vec2(
    fbmP(vUv * vec2(1.0, 1.0) + w1 + vec2(0.47, 0.83), 8.0) - 0.5,
    fbmP(vUv * vec2(1.0, 1.0) + w1 + vec2(0.19, 0.53), 8.0) - 0.5
  ) * 0.055;
  vec2 wUv = vUv + w1 + w2;

  // Anisotropic ridged rock cleavage & jagged sedimentary strata bands
  float ridgeMacro = ridgedFbmP(wUv, 6.0);
  float ridgeMid   = ridgedFbmP(vUv + w1 * 0.7 + vec2(0.31, 0.67), 12.0);
  float strata = ridgedFbmP(vec2(vUv.x * 1.0 + w1.x * 0.45, vUv.y * 2.0 + w1.y * 0.9), 6.0);
  float pores = fbmP(vUv, 24.0);
  float microGrit = ridgedFbmP(vUv, 32.0);

  // Broken intermittent rock fissures masked organically so no closed Voronoi polygons form
  vec3 faults = worleyP(wUv + vec2(0.23, 0.71), 5.0);
  float crackMaskNoise = smoothstep(0.42, 0.78, fbmP(vUv + vec2(0.55, 0.11), 4.0));
  float mainFissure = (1.0 - smoothstep(0.004, 0.042, faults.x)) * crackMaskNoise;
  float hairline = (1.0 - smoothstep(0.003, 0.022, ridgedFbmP(wUv + vec2(0.14, 0.88), 16.0))) * 0.55;
  float crackMask = clamp(mainFissure * 0.78 + hairline * 0.42, 0.0, 1.0);

  float h = 0.50
    + (ridgeMacro - 0.46) * 0.46
    + (ridgeMid - 0.46) * 0.28
    + (strata - 0.45) * 0.22
    + (pores - 0.5) * 0.14
    + (microGrit - 0.45) * 0.10;
  h -= mainFissure * 0.28 + hairline * 0.12;
  h = clamp(h, 0.0, 1.0);

  vec3 specks = worleyP(vUv + vec2(0.73, 0.11), 40.0);
  float mica = smoothstep(0.18, 0.03, specks.z) * step(0.74, specks.y) * (1.0 - crackMask);

  fragColor = vec4(h, crackMask, mica, clamp(ridgeMacro * 0.6 + strata * 0.4, 0.0, 1.0));
}
`;

const PBR_BAKE_NORMAL_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec2 vUv;
uniform sampler2D uHeightTex;
uniform float uTexel;
uniform float uStrength;
out vec4 fragColor;
void main() {
  float tl = texture(uHeightTex, vUv + vec2(-uTexel, -uTexel)).r;
  float tc = texture(uHeightTex, vUv + vec2( 0.0,    -uTexel)).r;
  float tr = texture(uHeightTex, vUv + vec2( uTexel, -uTexel)).r;
  float ml = texture(uHeightTex, vUv + vec2(-uTexel,  0.0)).r;
  float mr = texture(uHeightTex, vUv + vec2( uTexel,  0.0)).r;
  float bl = texture(uHeightTex, vUv + vec2(-uTexel,  uTexel)).r;
  float bc = texture(uHeightTex, vUv + vec2( 0.0,     uTexel)).r;
  float br = texture(uHeightTex, vUv + vec2( uTexel,  uTexel)).r;

  float dx = ((tr + 2.0 * mr + br) - (tl + 2.0 * ml + bl)) * uStrength;
  float dy = ((bl + 2.0 * bc + br) - (tl + 2.0 * tc + tr)) * uStrength;
  vec3 n = normalize(vec3(-dx, -dy, 1.0));
  fragColor = vec4(n * 0.5 + 0.5, 1.0);
}
`;

const PBR_BAKE_ALBEDO_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec2 vUv;
uniform sampler2D uHeightTex;
out vec4 fragColor;
void main() {
  vec4 hd = texture(uHeightTex, vUv);
  float h = hd.r;
  float crack = hd.g;
  float mica = hd.b;
  float slab = hd.a;

  vec3 deepCrack = vec3(0.06, 0.065, 0.105);
  vec3 slateDark = vec3(0.145, 0.152, 0.232);
  vec3 slateMid  = vec3(0.245, 0.252, 0.365);
  vec3 quartzRim = vec3(0.41, 0.39, 0.62);

  vec3 col = mix(slateDark, slateMid, clamp(h * 0.72 + slab * 0.28, 0.0, 1.0));
  col = mix(col, deepCrack, crack * 0.84);
  col = mix(col, quartzRim, smoothstep(0.74, 0.96, h) * (1.0 - crack) * 0.36 + mica * 0.52);
  fragColor = vec4(col, 1.0);
}
`;

const PBR_BAKE_ORM_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec2 vUv;
uniform sampler2D uHeightTex;
out vec4 fragColor;
void main() {
  vec4 hd = texture(uHeightTex, vUv);
  float h = hd.r;
  float crack = hd.g;
  float mica = hd.b;

  float ao = clamp(mix(0.98, 0.24, crack) * (0.64 + 0.42 * h), 0.14, 1.0);
  float rough = mix(0.74, 0.46, smoothstep(0.32, 0.92, h));
  rough = mix(rough, 0.95, crack);
  rough = mix(rough, 0.20, mica * 0.85);
  fragColor = vec4(ao, clamp(rough, 0.16, 0.98), h, 1.0);
}
`;

const PBR_COMMON_GLSL = /* glsl */ `
uniform sampler2D uAlbedoMap;
uniform sampler2D uNormalMap;
uniform sampler2D uOrmMap;

struct PbrSample {
  vec3 albedo;
  vec3 normal;
  float ao;
  float rough;
  float height;
};

PbrSample sampleTriplanarPBR(vec3 wp, vec3 macroN, float scale, float normalStr) {
  vec3 w = pow(max(abs(macroN), 1e-4), vec3(4.0));
  w /= max(dot(w, vec3(1.0)), 1e-5);

  vec2 uvX = wp.zy * scale;
  vec2 uvY = wp.xz * scale;
  vec2 uvZ = wp.xy * scale;

  vec3 albedo = texture(uAlbedoMap, uvX).rgb * w.x
              + texture(uAlbedoMap, uvY).rgb * w.y
              + texture(uAlbedoMap, uvZ).rgb * w.z;

  vec3 orm = texture(uOrmMap, uvX).rgb * w.x
           + texture(uOrmMap, uvY).rgb * w.y
           + texture(uOrmMap, uvZ).rgb * w.z;

  vec3 tX = (texture(uNormalMap, uvX).xyz * 2.0 - 1.0) * vec3(normalStr, normalStr, 1.0);
  vec3 tY = (texture(uNormalMap, uvY).xyz * 2.0 - 1.0) * vec3(normalStr, normalStr, 1.0);
  vec3 tZ = (texture(uNormalMap, uvZ).xyz * 2.0 - 1.0) * vec3(normalStr, normalStr, 1.0);

  vec3 nX = vec3(tX.z * macroN.x, tX.y + macroN.y, tX.x + macroN.z);
  vec3 nY = vec3(tY.x + macroN.x, tY.z * macroN.y, tY.y + macroN.z);
  vec3 nZ = vec3(tZ.x + macroN.x, tZ.y + macroN.y, tZ.z * macroN.z);

  PbrSample s;
  s.albedo = albedo;
  s.normal = normalize(nX * w.x + nY * w.y + nZ * w.z);
  s.ao = orm.r;
  s.rough = orm.g;
  s.height = orm.b;
  return s;
}

float D_GGX(float NoH, float a2) {
  float d = (NoH * NoH) * (a2 - 1.0) + 1.0;
  return a2 / max(3.14159265 * d * d, 1e-5);
}

float G_SmithGGX(float NoV, float NoL, float r) {
  float k = (r + 1.0);
  k = (k * k) * 0.125;
  float gv = NoV / max(NoV * (1.0 - k) + k, 1e-5);
  float gl = NoL / max(NoL * (1.0 - k) + k, 1e-5);
  return gv * gl;
}

vec3 F_Schlick(float HoV, vec3 f0) {
  return f0 + (1.0 - f0) * pow(clamp(1.0 - HoV, 0.0, 1.0), 5.0);
}
`;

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
${TERRAIN_GLSL_RIPPLES}
void main() {
  vec2 xz = aPos * uTerrainScale + vec2(0.0, -4.5);
  float h = valleyHeight(xz, uTime) + rippleSample(xz).x * smoothstep(0.35, 1.0, uIntroP);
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
uniform vec3 uObPos;
uniform float uObHeight;
uniform float uAuroraAmt;
out vec4 fragColor;
${TERRAIN_GLSL_HEIGHT}
${TERRAIN_GLSL_RIPPLES}
${PBR_COMMON_GLSL}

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

// Analytic chamfered-stele PCSS sundial shadow driven by cursor light XZ
float calcObeliskShadow(vec3 ro, vec3 lp) {
  vec2 obToL = lp.xz - uObPos.xz;
  float dLight = length(obToL);
  if (dLight < 0.25) return 1.0;
  vec2 shDir = -obToL / dLight;
  float shLen = clamp(10.8 / max(dLight, 1.5), 2.2, 5.8);

  vec2 pXZ = ro.xz - uObPos.xz;
  float along = dot(pXZ, shDir);
  if (along < -0.45 || along > shLen + 0.65) return 1.0;
  float tNorm = clamp(along / max(shLen, 0.1), 0.0, 1.0);
  float perp = length(pXZ - shDir * along);
  // Subtle plinth footing widening transitioning into slender slanted monolith shadow
  float plinthBump = exp(-max(along, 0.0) * 3.6) * 0.14;
  float rAtT = mix(0.28, 0.06, tNorm) + plinthBump;
  float pen = 0.05 + tNorm * 0.36;
  float inLen = smoothstep(-0.32, 0.08, along) * smoothstep(shLen + 0.52, shLen - 0.16, along);
  float occ = inLen * (1.0 - smoothstep(rAtT, rAtT + pen, perp));
  return 1.0 - occ * 0.84;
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

  vec3 macroN = normalize(vec3(hc - hx, eps, hc - hz));
  vec3 V = normalize(uCamPos - vWorldPos);

  float avgN = 0.5 * (hx + hz);
  float curv = clamp((hc - avgN) * 6.5, -1.0, 1.0);
  float slope = 1.0 - clamp(macroN.y, 0.0, 1.0);

  PbrSample pbrM = sampleTriplanarPBR(vWorldPos, macroN, 0.24, 1.15 + slope * 0.50);
  vec3 pbrRotPos = vec3(
    vWorldPos.x * 0.80 - vWorldPos.z * 0.60 + 4.3,
    vWorldPos.y * 1.15 + 1.7,
    vWorldPos.x * 0.60 + vWorldPos.z * 0.80 - 2.9
  );
  PbrSample pbrF = sampleTriplanarPBR(pbrRotPos, macroN, 0.78, 0.92);

  vec3 N = normalize(mix(pbrM.normal, pbrF.normal, 0.46));
  float rockAo = mix(pbrM.ao, pbrF.ao, 0.44);
  float ao = clamp((0.28 + 0.52 * smoothstep(-1.2, 2.2, hc) + curv * 0.24) * mix(0.42, 1.0, rockAo), 0.08, 1.0);

  float texH = mix(pbrM.height, pbrF.height, 0.45);
  float rough = clamp(mix(pbrM.rough, pbrF.rough, 0.48) * mix(1.06, 0.78, smoothstep(0.08, 0.46, slope)), 0.18, 0.96);
  vec3 texAlb = mix(pbrM.albedo, pbrF.albedo, 0.46);
  float elevLum = 0.72 + 0.58 * smoothstep(-0.8, 2.3, hc) + slope * 0.16;
  float strata = 0.84 + 0.16 * sin(vWorldPos.y * 6.8 + texH * 2.2);
  vec3 albedo = texAlb * 0.22 * elevLum * mix(1.0, strata, smoothstep(0.10, 0.45, slope));

  vec3 horDir = normalize(vec3(0.24, 0.22, -0.95));
  float horNdl = clamp(dot(N, horDir), 0.0, 1.0);
  float fres = pow(1.0 - clamp(dot(N, V), 0.0, 1.0), 3.0);
  vec3 col = albedo * vec3(0.16, 0.17, 0.34) * ao;
  col += albedo * vec3(0.36, 0.34, 0.68) * horNdl * 0.68 * ao;
  col += vec3(0.38, 0.35, 0.74) * fres * smoothstep(-0.18, 0.88, curv + 0.40) * (1.0 - rough * 0.55) * 0.11 * ao;

  vec3 toL = uLightPos - vWorldPos;
  float dist = length(toL);
  vec3 L = toL / max(dist, 0.001);
  vec3 H = normalize(L + V);

  float atten = 1.0 / (1.0 + dist * dist * 0.026);
  float pool = exp(-dist * dist * 0.011);
  float gain = atten * (0.36 + 0.64 * pool);

  float NoL = clamp(dot(N, L), 0.0, 1.0);
  float wrapNoL = clamp((dot(N, L) + 0.22) / 1.22, 0.0, 1.0);
  float NoV = clamp(dot(N, V), 0.001, 1.0);
  float NoH = clamp(dot(N, H), 0.0, 1.0);
  float HoV = clamp(dot(H, V), 0.0, 1.0);
  float sh = calcShadow(vWorldPos, uLightPos) * calcObeliskShadow(vWorldPos, uLightPos);

  float a = max(rough * rough, 0.04);
  float a2 = a * a;
  vec3 F0 = mix(vec3(0.042, 0.044, 0.062), vec3(0.09, 0.09, 0.14), smoothstep(0.35, 0.18, rough));
  vec3 F = F_Schlick(HoV, F0);
  vec3 brdfSpec = (D_GGX(NoH, a2) * G_SmithGGX(NoV, NoL, rough) * F) / max(4.0 * NoV * NoL, 0.001);

  vec3 moonTint = vec3(0.51, 0.48, 0.96);
  vec3 moonCore = vec3(0.84, 0.82, 1.0);

  vec3 kd = (vec3(1.0) - F) * 0.96;
  vec3 lit = vec3(0.0);
  lit += kd * albedo * moonTint * wrapNoL * (0.12 + 2.85 * sh) * ao * 3.85;
  lit += brdfSpec * moonCore * NoL * (0.08 + 0.92 * sh) * rockAo * 0.42;
  lit += moonTint * pow(NoH, 8.0) * smoothstep(-0.08, 0.78, curv) * (0.18 + 0.82 * sh) * (1.0 - rough * 0.48) * 0.22;
  col += lit * gain * 1.62;

  // Ground Ripple Bioluminescent Crest (Skin Press elastic wave feedback)
  float rGlow = rippleSample(xz).y;
  col += vec3(0.18, 0.17, 0.42) * rGlow * 0.42;

  // Subtle basalt grounding AO where the sculpted stele plinth meets the valley rock
  float dStele = length(xz - uObPos.xz);
  float steleAo = mix(0.56, 1.0, smoothstep(0.32, 1.15, dStele));
  col *= steleAo;

  // Subtle ambient aurora wash across high ridges on 4/4 completion
  if (uAuroraAmt > 0.001) {
    col += vec3(0.038, 0.044, 0.115) * smoothstep(-0.2, 2.2, hc) * uAuroraAmt * (0.55 + 0.45 * sin(xz.x * 0.28 + uTime * 0.45));
  }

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

// Pass 2.2: Sculpted Stratified Basalt Sundial Stele (blended seamlessly into valley rock & fog)
const OBELISK_VERT = /* glsl */ `#version 300 es
precision highp float;
in vec3 aPos;
in vec3 aNorm;
uniform mat4 uViewProj;
uniform vec3 uObPos;
uniform float uIntroP;
out vec3 vWorldPos;
out vec3 vNorm;
out vec3 vLocalPos;
void main() {
  float baseY = mix(-7.5, uObPos.y, smoothstep(0.0, 1.0, uIntroP));
  vec3 wp = vec3(uObPos.x + aPos.x, baseY + aPos.y, uObPos.z + aPos.z);
  vWorldPos = wp;
  vNorm = aNorm;
  vLocalPos = aPos;
  gl_Position = uViewProj * vec4(wp, 1.0);
}
`;

const OBELISK_FRAG = /* glsl */ `#version 300 es
precision highp float;
in vec3 vWorldPos;
in vec3 vNorm;
in vec3 vLocalPos;
uniform vec3 uCamPos;
uniform vec3 uLightPos;
uniform float uObHeight;
uniform float uProgressBoost;
uniform float uIntroP;
out vec4 fragColor;
${TERRAIN_GLSL_HEIGHT}
${PBR_COMMON_GLSL}

float ign(vec2 fc) {
  return fract(52.9829189 * fract(dot(fc, vec2(0.06711056, 0.00583715))));
}

void main() {
  vec3 macroN = normalize(vNorm);
  vec3 V = normalize(uCamPos - vWorldPos);
  vec3 toL = uLightPos - vWorldPos;
  float dist = length(toL);
  vec3 L = toL / max(dist, 0.001);
  vec3 H = normalize(L + V);

  float hNorm = clamp(vLocalPos.y / max(uObHeight, 0.1), 0.0, 1.0);

  // Sample exact same volcanic basalt PBR quarry maps at tighter architectural scale
  PbrSample pbrM = sampleTriplanarPBR(vLocalPos, macroN, 0.92, 1.05);
  vec3 microPos = vec3(vLocalPos.x * 0.86 - vLocalPos.z * 0.50 + 1.3, vLocalPos.y * 1.15, vLocalPos.x * 0.50 + vLocalPos.z * 0.86);
  PbrSample pbrF = sampleTriplanarPBR(microPos, macroN, 2.35, 0.78);
  vec3 N = normalize(mix(pbrM.normal, pbrF.normal, 0.45));

  float strata = smoothstep(-0.3, 0.7, sin(vLocalPos.y * 13.5 + pbrM.height * 1.8));
  float rockAo = mix(pbrM.ao, pbrF.ao, 0.45);
  float baseAo = mix(0.28, 0.92, smoothstep(-0.22, 0.90, vLocalPos.y)) * mix(0.42, 1.0, rockAo);
  float dressedBoost = smoothstep(0.20, 0.62, hNorm);
  float rough = clamp(mix(pbrM.rough, pbrF.rough, 0.48) * mix(1.06, 0.84, dressedBoost), 0.20, 0.96);
  vec3 texAlb = mix(pbrM.albedo, pbrF.albedo, 0.48);
  vec3 albedo = texAlb * (0.125 + 0.055 * strata + 0.05 * hNorm);

  // 1. Identical midnight ambient + horizon rim light as TERRAIN_FRAG
  vec3 horDir = normalize(vec3(0.24, 0.22, -0.95));
  float horNdl = clamp(dot(N, horDir), 0.0, 1.0);
  float fres = pow(1.0 - clamp(dot(N, V), 0.0, 1.0), 3.4);
  vec3 col = albedo * vec3(0.14, 0.15, 0.30) * baseAo;
  col += albedo * vec3(0.32, 0.30, 0.62) * horNdl * 0.46 * baseAo;
  col += vec3(0.34, 0.32, 0.68) * fres * (0.04 + 0.09 * hNorm) * (1.0 - rough * 0.52) * baseAo;

  // 2. Cook-Torrance GGX PBR moonlight matching TERRAIN_FRAG
  float atten = 1.0 / (1.0 + dist * dist * 0.026);
  float pool = exp(-dist * dist * 0.011);
  float gain = atten * (0.36 + 0.64 * pool);
  float NoL = clamp(dot(N, L), 0.0, 1.0);
  float wrapNoL = clamp((dot(N, L) + 0.20) / 1.20, 0.0, 1.0);
  float NoV = clamp(dot(N, V), 0.001, 1.0);
  float NoH = clamp(dot(N, H), 0.0, 1.0);
  float HoV = clamp(dot(H, V), 0.0, 1.0);
  float a = max(rough * rough, 0.04);
  float a2 = a * a;
  vec3 F0 = mix(vec3(0.042, 0.044, 0.064), vec3(0.095, 0.095, 0.145), smoothstep(0.36, 0.18, rough));
  vec3 F = F_Schlick(HoV, F0);
  vec3 brdfSpec = (D_GGX(NoH, a2) * G_SmithGGX(NoV, NoL, rough) * F) / max(4.0 * NoV * NoL, 0.001);

  vec3 kd = (vec3(1.0) - F) * 0.96;
  vec3 lit = kd * albedo * vec3(0.49, 0.46, 0.94) * wrapNoL * 2.95 * baseAo;
  lit += brdfSpec * vec3(0.80, 0.78, 1.0) * NoL * rockAo * (0.28 + 0.24 * dressedBoost);
  col += lit * gain * 1.48;

  // 3. Minimalist sculptural detail: carved meridian notch + delicate recessed horizontal ring + slanted crest glint
  float horizFace = step(abs(macroN.y), 0.65);
  float meridian = exp(-pow(vLocalPos.x * 34.0, 2.0)) * step(0.0, vLocalPos.z) * smoothstep(0.16, 0.24, hNorm) * smoothstep(0.86, 0.76, hNorm) * horizFace;
  float collarRing = exp(-pow((vLocalPos.y - 0.52) * 32.0, 2.0)) * horizFace;
  float upperRing = exp(-pow((vLocalPos.y - 1.54) * 38.0, 2.0)) * horizFace;
  float crownGlint = smoothstep(0.84, 0.98, hNorm) * smoothstep(0.25, 0.85, N.y) * (0.4 + 0.6 * gain);
  vec3 inlayTint = vec3(0.24, 0.23, 0.54) * (0.42 + 0.72 * gain + uProgressBoost * 0.72);
  // Darken physical groove edges slightly, catch subtle moonlight inside inlay
  col *= 1.0 - (collarRing * 0.36 + upperRing * 0.28 + meridian * 0.46);
  col += inlayTint * (meridian * 0.26 + collarRing * 0.08 + upperRing * 0.13 + crownGlint * 0.11);

  // 4. Atmospheric valley distance fog matching TERRAIN_FRAG
  float camDist = length(uCamPos - vWorldPos);
  float fogAmt = 1.0 - exp(-camDist * camDist * 0.00105);
  vec3 fogColor = vec3(0.0034, 0.0032, 0.0092);
  col = mix(col, fogColor, clamp(fogAmt * 0.88, 0.0, 0.92));

  vec3 skyMatch = vec3(0.00018, 0.00020, 0.00048);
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
${TERRAIN_GLSL_RIPPLES}
void main() {
  vec2 jitter = vec2(
    hash21(aPos * 97.3 + vec2(3.1, 7.7)) - 0.5,
    hash21(aPos * 53.7 + vec2(11.3, 2.9)) - 0.5
  ) * 0.62;
  vec2 xz = aPos * uTerrainScale + vec2(0.0, -4.5) + jitter;
  vec2 rp = rippleSample(xz);
  float h = valleyHeight(xz, uTime) + rp.x * smoothstep(0.35, 1.0, uIntroP);
  float rise = smoothstep(0.0, 1.0, uIntroP);
  vec3 wp = vec3(xz.x, mix(-7.5, h, rise) + 0.035 + rp.y * 0.09, xz.y);
  gl_Position = uViewProj * vec4(wp, 1.0);

  float dist = length(uLightPos - wp);
  float reveal = exp(-dist * dist * 0.0145) + rp.y * 0.65;
  float ridgeAmbient = smoothstep(0.3, 1.9, h) * 0.16;
  float rnd = 0.50 + 0.50 * hash21(floor(xz * 4.2));
  float edge = smoothstep(0.0, 0.12, aPos.x * 0.5 + 0.5) * smoothstep(1.0, 0.88, aPos.x * 0.5 + 0.5);
  vAlpha = clamp((reveal * 0.90 + ridgeAmbient) * rnd * edge, 0.0, 0.95) * smoothstep(0.45, 1.0, uIntroP);
  gl_PointSize = (1.25 + clamp(reveal, 0.0, 1.2) * 1.4) * uDpr;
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

// Pass 3.5: 4 Hidden Shader Sparks (尋星點燈 — sonar-reveal + cursor-glow + click awaken)
const SPARK_VERT = /* glsl */ `#version 300 es
precision highp float;
uniform mat4 uViewProj;
uniform vec3 uSparkPos[4];
uniform float uSparkVis[4];
uniform float uSparkLit[4];
uniform float uDpr;
uniform float uTime;
uniform float uIntroP;
out float vVis;
out float vLit;
void main() {
  int i = gl_VertexID;
  vec3 p = uSparkPos[i];
  p.y += sin(uTime * 1.45 + float(i) * 1.7) * 0.07;
  gl_Position = uViewProj * vec4(p, 1.0);
  vVis = uSparkVis[i] * smoothstep(0.55, 1.0, uIntroP);
  vLit = uSparkLit[i];
  gl_PointSize = (18.0 + vVis * 14.0 + vLit * 10.0) * uDpr;
}
`;

const SPARK_FRAG = /* glsl */ `#version 300 es
precision highp float;
in float vVis;
in float vLit;
out vec4 fragColor;
void main() {
  vec2 c = (gl_PointCoord - 0.5) * 2.0;
  float d = length(c);
  if (d > 1.0) discard;
  float core = smoothstep(0.26, 0.0, d);
  float halo = exp(-d * d * 5.8) * 0.55;
  float starX = exp(-abs(c.y) * 22.0) * exp(-abs(c.x) * 3.6);
  float starY = exp(-abs(c.x) * 22.0) * exp(-abs(c.y) * 3.6);
  float star = (starX + starY) * (0.35 + vLit * 0.65);
  vec3 col = mix(vec3(0.62, 0.58, 0.96), vec3(0.96, 0.96, 1.0), clamp(core + vLit * 0.45, 0.0, 1.0));
  float alpha = clamp((core + halo + star * 0.65) * vVis, 0.0, 1.0);
  fragColor = vec4(col, alpha);
}
`;

// Pass 3.8: Quiet Rising Aurora Shimmer Motes (4/4 finale easter egg)
const AURORA_VERT = /* glsl */ `#version 300 es
precision highp float;
in vec3 aSeed;
uniform mat4 uViewProj;
uniform float uTime;
uniform float uDpr;
uniform float uAuroraAmt;
out float vAlpha;
void main() {
  float cycle = fract(aSeed.y + uTime * (0.045 + aSeed.z * 0.04));
  vec3 wp = vec3(
    (aSeed.x * 2.0 - 1.0) * 16.0 + sin(uTime * 0.4 + aSeed.z * 12.0) * 0.85,
    -1.2 + cycle * 9.5,
    -24.0 + aSeed.z * 26.0
  );
  gl_Position = uViewProj * vec4(wp, 1.0);
  float env = smoothstep(0.0, 0.18, cycle) * smoothstep(1.0, 0.72, cycle);
  vAlpha = env * uAuroraAmt * (0.38 + 0.42 * aSeed.z);
  gl_PointSize = (2.0 + aSeed.z * 2.8) * uDpr;
}
`;

const AURORA_FRAG = /* glsl */ `#version 300 es
precision highp float;
in float vAlpha;
out vec4 fragColor;
void main() {
  float d = length(gl_PointCoord - 0.5);
  if (d > 0.5) discard;
  float soft = smoothstep(0.5, 0.05, d);
  fragColor = vec4(vec3(0.76, 0.80, 1.0), vAlpha * soft);
}
`;

// Build sculpted chamfered-octagonal basalt sundial stele rising from a 2-tier stratified rock plinth
function buildSculptedStele() {
  const pos = [];
  const norm = [];
  const pushTri = (a, b, c) => {
    const ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2];
    const vx = c[0] - a[0], vy = c[1] - a[1], vz = c[2] - a[2];
    let nx = uy * vz - uz * vy;
    let ny = uz * vx - ux * vz;
    let nz = ux * vy - uy * vx;
    const len = Math.hypot(nx, ny, nz) || 1;
    nx /= len; ny /= len; nz /= len;
    pos.push(a[0], a[1], a[2], b[0], b[1], b[2], c[0], c[1], c[2]);
    norm.push(nx, ny, nz, nx, ny, nz, nx, ny, nz);
  };
  const makeOctRing = (rx, rz, y, chamfer, slant = 0) => {
    const c = chamfer;
    const pts = [
      [-rx + c, rz], [rx - c, rz], [rx, rz - c], [rx, -rz + c],
      [rx - c, -rz], [-rx + c, -rz], [-rx, -rz + c], [-rx, rz - c]
    ];
    return pts.map(([x, z]) => [x, y + (z < 0 ? slant : -slant * 0.45), z]);
  };
  const addBand = (r0, r1, closeTop = false) => {
    const n = r0.length;
    for (let i = 0; i < n; i++) {
      const j = (i + 1) % n;
      pushTri(r0[i], r0[j], r1[j]);
      pushTri(r0[i], r1[j], r1[i]);
    }
    if (closeTop) {
      let cx = 0, cy = 0, cz = 0;
      for (const p of r1) { cx += p[0]; cy += p[1]; cz += p[2]; }
      const topCenter = [cx / n, cy / n + 0.035, cz / n];
      for (let i = 0; i < n; i++) {
        pushTri(r1[i], r1[(i + 1) % n], topCenter);
      }
    }
  };
  // Tier 1: Wide buried basalt footing nestled directly into the valley slope
  const t0 = makeOctRing(0.68, 0.62, -0.92, 0.19);
  const t1 = makeOctRing(0.56, 0.50, 0.08, 0.16);
  // Tier 2: Stepped stratified stone plinth
  const t2 = makeOctRing(0.42, 0.36, 0.16, 0.13);
  const t3 = makeOctRing(0.32, 0.27, 0.40, 0.095);
  // Main faceted monolith shaft with sculptural taper & waisted chamfer
  const s0 = makeOctRing(0.26, 0.21, 0.44, 0.075);
  const s1 = makeOctRing(0.21, 0.165, 1.48, 0.062);
  const s2 = makeOctRing(0.165, 0.125, 2.18, 0.048, 0.14);
  // Recessed beveled crown cap with slight directional slant
  const s3 = makeOctRing(0.115, 0.088, 2.34, 0.036, 0.18);

  addBand(t0, t1);
  addBand(t1, t2);
  addBand(t2, t3);
  addBand(t3, s0);
  addBand(s0, s1);
  addBand(s1, s2);
  addBand(s2, s3, true);
  return { verts: new Float32Array(pos), norms: new Float32Array(norm), count: pos.length / 3 };
}

function bakeBasaltPBRMaps(gl, size, emptyVao) {
  const anisoExt = gl.getExtension('EXT_texture_filter_anisotropic')
    || gl.getExtension('WEBKIT_EXT_texture_filter_anisotropic')
    || gl.getExtension('MOZ_EXT_texture_filter_anisotropic');
  const maxAniso = anisoExt ? Math.min(8, gl.getParameter(anisoExt.MAX_TEXTURE_MAX_ANISOTROPY_EXT)) : 0;

  const makeTex = (withMip = true) => {
    const tex = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, size, size, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.REPEAT);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, withMip ? gl.LINEAR_MIPMAP_LINEAR : gl.LINEAR);
    if (withMip && anisoExt && maxAniso > 1) {
      gl.texParameterf(gl.TEXTURE_2D, anisoExt.TEXTURE_MAX_ANISOTROPY_EXT, maxAniso);
    }
    return tex;
  };

  const pHeight = linkProgram(gl, PBR_BAKE_VERT, PBR_BAKE_HEIGHT_FRAG);
  const pNormal = linkProgram(gl, PBR_BAKE_VERT, PBR_BAKE_NORMAL_FRAG);
  const pAlbedo = linkProgram(gl, PBR_BAKE_VERT, PBR_BAKE_ALBEDO_FRAG);
  const pOrm = linkProgram(gl, PBR_BAKE_VERT, PBR_BAKE_ORM_FRAG);

  const heightTex = makeTex(false);
  const albedoTex = makeTex(true);
  const normalTex = makeTex(true);
  const ormTex = makeTex(true);

  const fbo = gl.createFramebuffer();
  gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
  gl.viewport(0, 0, size, size);
  gl.disable(gl.DEPTH_TEST);
  gl.disable(gl.CULL_FACE);
  gl.disable(gl.BLEND);
  gl.bindVertexArray(emptyVao);

  const renderPass = (targetTex, prog, setup) => {
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, targetTex, 0);
    gl.useProgram(prog);
    if (setup) setup(prog);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  };

  renderPass(heightTex, pHeight);

  renderPass(normalTex, pNormal, (p) => {
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, heightTex);
    gl.uniform1i(gl.getUniformLocation(p, 'uHeightTex'), 0);
    gl.uniform1f(gl.getUniformLocation(p, 'uTexel'), 1.0 / size);
    gl.uniform1f(gl.getUniformLocation(p, 'uStrength'), 3.4);
  });

  renderPass(albedoTex, pAlbedo, (p) => {
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, heightTex);
    gl.uniform1i(gl.getUniformLocation(p, 'uHeightTex'), 0);
  });

  renderPass(ormTex, pOrm, (p) => {
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, heightTex);
    gl.uniform1i(gl.getUniformLocation(p, 'uHeightTex'), 0);
  });

  gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  gl.viewport(0, 0, gl.drawingBufferWidth, gl.drawingBufferHeight);
  gl.deleteFramebuffer(fbo);
  gl.deleteTexture(heightTex);
  gl.deleteProgram(pHeight);
  gl.deleteProgram(pNormal);
  gl.deleteProgram(pAlbedo);
  gl.deleteProgram(pOrm);

  for (const t of [albedoTex, normalTex, ormTex]) {
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.generateMipmap(gl.TEXTURE_2D);
  }
  gl.bindTexture(gl.TEXTURE_2D, null);
  gl.bindVertexArray(null);
  gl.enable(gl.CULL_FACE);
  return { albedoTex, normalTex, ormTex };
}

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
  const onGameEvent = typeof opts.onGameEvent === 'function' ? opts.onGameEvent : null;
  const onGameApi = typeof opts.onGameApi === 'function' ? opts.onGameApi : null;

  const gl = canvas.getContext('webgl2', {
    alpha: false,
    antialias: true,
    depth: true,
    powerPreference: 'default',
    stencil: false
  });
  if (!gl) return () => {};

  const reducedMotion = Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);

  let skyProg, wordProg, terProg, obProg, dustProg, orbProg, sparkProg, auroraProg;
  try {
    skyProg = linkProgram(gl, SKY_VERT, SKY_FRAG);
    wordProg = linkProgram(gl, WORD_VERT, WORD_FRAG);
    terProg = linkProgram(gl, TERRAIN_VERT, TERRAIN_FRAG);
    obProg = linkProgram(gl, OBELISK_VERT, OBELISK_FRAG);
    dustProg = linkProgram(gl, DUST_VERT, DUST_FRAG);
    orbProg = linkProgram(gl, ORB_VERT, ORB_FRAG);
    sparkProg = linkProgram(gl, SPARK_VERT, SPARK_FRAG);
    auroraProg = linkProgram(gl, AURORA_VERT, AURORA_FRAG);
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

  // Sculpted Basalt Sundial Stele VAO (visualizes real-time PCSS shadow shifting with pointer)
  const obData = buildSculptedStele();
  const obTotalH = 2.52;
  const obX = -1.65;
  const obZ = -1.95;

  const obVao = gl.createVertexArray();
  gl.bindVertexArray(obVao);
  const obVbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, obVbo);
  gl.bufferData(gl.ARRAY_BUFFER, obData.verts, gl.STATIC_DRAW);
  const obAPos = gl.getAttribLocation(obProg, 'aPos');
  gl.enableVertexAttribArray(obAPos);
  gl.vertexAttribPointer(obAPos, 3, gl.FLOAT, false, 0, 0);
  const obNbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, obNbo);
  gl.bufferData(gl.ARRAY_BUFFER, obData.norms, gl.STATIC_DRAW);
  const obANorm = gl.getAttribLocation(obProg, 'aNorm');
  gl.enableVertexAttribArray(obANorm);
  gl.vertexAttribPointer(obANorm, 3, gl.FLOAT, false, 0, 0);
  gl.bindVertexArray(null);

  // Aurora motes VAO (deterministic pseudo-random seeds)
  const auroraCount = 48;
  const auroraSeeds = new Float32Array(auroraCount * 3);
  for (let i = 0; i < auroraCount; i++) {
    auroraSeeds[i * 3 + 0] = hash21JS(i * 1.37, 2.91);
    auroraSeeds[i * 3 + 1] = hash21JS(i * 3.17, 7.13);
    auroraSeeds[i * 3 + 2] = hash21JS(i * 5.41, 1.83);
  }
  const auroraVao = gl.createVertexArray();
  gl.bindVertexArray(auroraVao);
  const auroraVbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, auroraVbo);
  gl.bufferData(gl.ARRAY_BUFFER, auroraSeeds, gl.STATIC_DRAW);
  const auroraASeed = gl.getAttribLocation(auroraProg, 'aSeed');
  gl.enableVertexAttribArray(auroraASeed);
  gl.vertexAttribPointer(auroraASeed, 3, gl.FLOAT, false, 0, 0);
  gl.bindVertexArray(null);

  const emptyVao = gl.createVertexArray();

  // Bake seamless volcanic basalt PBR maps once on GPU (Albedo / Sobel Normal / ORM)
  const pbrMaps = bakeBasaltPBRMaps(gl, isNarrow ? 256 : 512, emptyVao);

  // Uniform locations
  const skyULightX = gl.getUniformLocation(skyProg, 'uLightNdcX');
  const skyUHorY = gl.getUniformLocation(skyProg, 'uHorY');
  const skyUIntro = gl.getUniformLocation(skyProg, 'uIntroP');
  const skyUTime = gl.getUniformLocation(skyProg, 'uTime');
  const skyUAurora = gl.getUniformLocation(skyProg, 'uAuroraAmt');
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
    fadeInP: gl.getUniformLocation(wordProg, 'uFadeInP'),
    boost: gl.getUniformLocation(wordProg, 'uProgressBoost')
  };
  const terU = {
    vp: gl.getUniformLocation(terProg, 'uViewProj'),
    t: gl.getUniformLocation(terProg, 'uTime'),
    scale: gl.getUniformLocation(terProg, 'uTerrainScale'),
    cam: gl.getUniformLocation(terProg, 'uCamPos'),
    light: gl.getUniformLocation(terProg, 'uLightPos'),
    intro: gl.getUniformLocation(terProg, 'uIntroP'),
    ripples: gl.getUniformLocation(terProg, 'uRipples[0]'),
    obPos: gl.getUniformLocation(terProg, 'uObPos'),
    obH: gl.getUniformLocation(terProg, 'uObHeight'),
    aurora: gl.getUniformLocation(terProg, 'uAuroraAmt'),
    albMap: gl.getUniformLocation(terProg, 'uAlbedoMap'),
    nrmMap: gl.getUniformLocation(terProg, 'uNormalMap'),
    ormMap: gl.getUniformLocation(terProg, 'uOrmMap')
  };
  const obU = {
    vp: gl.getUniformLocation(obProg, 'uViewProj'),
    obPos: gl.getUniformLocation(obProg, 'uObPos'),
    obH: gl.getUniformLocation(obProg, 'uObHeight'),
    cam: gl.getUniformLocation(obProg, 'uCamPos'),
    light: gl.getUniformLocation(obProg, 'uLightPos'),
    boost: gl.getUniformLocation(obProg, 'uProgressBoost'),
    intro: gl.getUniformLocation(obProg, 'uIntroP'),
    albMap: gl.getUniformLocation(obProg, 'uAlbedoMap'),
    nrmMap: gl.getUniformLocation(obProg, 'uNormalMap'),
    ormMap: gl.getUniformLocation(obProg, 'uOrmMap')
  };
  const dustU = {
    vp: gl.getUniformLocation(dustProg, 'uViewProj'),
    t: gl.getUniformLocation(dustProg, 'uTime'),
    dpr: gl.getUniformLocation(dustProg, 'uDpr'),
    scale: gl.getUniformLocation(dustProg, 'uTerrainScale'),
    light: gl.getUniformLocation(dustProg, 'uLightPos'),
    intro: gl.getUniformLocation(dustProg, 'uIntroP'),
    ripples: gl.getUniformLocation(dustProg, 'uRipples[0]')
  };
  const orbU = {
    vp: gl.getUniformLocation(orbProg, 'uViewProj'),
    light: gl.getUniformLocation(orbProg, 'uLightPos'),
    dpr: gl.getUniformLocation(orbProg, 'uDpr'),
    intro: gl.getUniformLocation(orbProg, 'uIntroP')
  };
  const sparkU = {
    vp: gl.getUniformLocation(sparkProg, 'uViewProj'),
    pos: gl.getUniformLocation(sparkProg, 'uSparkPos[0]'),
    vis: gl.getUniformLocation(sparkProg, 'uSparkVis[0]'),
    lit: gl.getUniformLocation(sparkProg, 'uSparkLit[0]'),
    dpr: gl.getUniformLocation(sparkProg, 'uDpr'),
    t: gl.getUniformLocation(sparkProg, 'uTime'),
    intro: gl.getUniformLocation(sparkProg, 'uIntroP')
  };
  const auroraU = {
    vp: gl.getUniformLocation(auroraProg, 'uViewProj'),
    t: gl.getUniformLocation(auroraProg, 'uTime'),
    dpr: gl.getUniformLocation(auroraProg, 'uDpr'),
    amt: gl.getUniformLocation(auroraProg, 'uAuroraAmt')
  };

  gl.enable(gl.CULL_FACE);
  gl.cullFace(gl.BACK);
  gl.clearColor(0.025, 0.026, 0.048, 1.0);

  let width = 1;
  let height = 1;
  let dpr = 1;
  let cachedRect = null;
  const readHeroRect = () => {
    cachedRect = heroSection.getBoundingClientRect();
    return cachedRect;
  };
  const resize = () => {
    const rect = readHeroRect();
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
    const rect = cachedRect || readHeroRect();
    if (rect.width <= 0 || rect.height <= 0) return;
    targetNdcX = clampJS(((clientX - rect.left) / rect.width) * 2.0 - 1.0, -1.0, 1.0);
    targetNdcY = clampJS(1.0 - ((clientY - rect.top) / rect.height) * 2.0, -1.0, 1.0);
    userMovedPointer = true;
    lastPointerMoveAt = performance.now();
  };

  // ---- Valley Mini-Game State: Single-Tap Ripples (cooldown gated) + 4 Shader Sparks ----
  const ripples = Array.from({ length: 6 }, () => ({ x: 0, z: 0, age: 99, str: 0 }));
  const rippleFlat = new Float32Array(24);
  const RIPPLE_COOLDOWN_MS = 680;
  let rippleHead = 0;
  let lastRippleAt = 0;

  const spawnRipple = (x, z, str = 1.0, force = false) => {
    const now = performance.now();
    if (!force && now - lastRippleAt < RIPPLE_COOLDOWN_MS) return false;
    lastRippleAt = now;
    ripples[rippleHead] = { x, z, age: 0.001, str };
    rippleHead = (rippleHead + 1) % ripples.length;
    return true;
  };

  const SPARK_DEFS = [
    { id: 'lilmcr-core', label: 'lilMCR Core', x: -7.2, z: -6.4, pz: -11.2 },
    { id: 'pcss', label: 'PCSS', x: 6.2, z: -4.6, pz: -4.6 },
    { id: 'world-shadow', label: 'World Shadow', x: -1.2, z: -14.2, pz: -14.2 },
    { id: 'skin-press', label: 'Skin Press', x: 2.2, z: 2.8, pz: 2.8 }
  ];
  const getSparkXZ = (sp, aspect) => {
    const spread = clampJS(aspect / 1.34, 0.34, 1.0);
    const pt = clampJS((1.05 - aspect) / 0.55, 0.0, 1.0);
    return [sp.x * spread, sp.z + (sp.pz - sp.z) * pt];
  };
  const sparkLit = [false, false, false, false];
  const sparkFlare = [0, 0, 0, 0];
  const sparkPosFlat = new Float32Array(12);
  const sparkVisFlat = new Float32Array(4);
  const sparkLitFlat = new Float32Array(4);
  let auroraAmt = 0;
  let lastVpMat = null;
  let lastInvVp = null;
  let lastElapsed = 0;
  let lastAspect = 1.6;

  const resetGame = () => {
    for (let i = 0; i < 4; i++) {
      sparkLit[i] = false;
      sparkFlare[i] = 0;
    }
    for (let i = 0; i < ripples.length; i++) ripples[i].age = 99;
    lastRippleAt = 0;
    auroraAmt = 0;
  };
  let externalPaused = false;
  let syncLoopState = () => {};
  const setExternalPaused = (paused) => {
    externalPaused = Boolean(paused);
    syncLoopState();
  };
  if (onGameApi) onGameApi({ resetGame, setPaused: setExternalPaused });

  const projectToClient = (vp, wx, wy, wz) => {
    const cx = vp[0] * wx + vp[4] * wy + vp[8] * wz + vp[12];
    const cy = vp[1] * wx + vp[5] * wy + vp[9] * wz + vp[13];
    const cw = vp[3] * wx + vp[7] * wy + vp[11] * wz + vp[15];
    if (cw <= 0.001) return null;
    const rect = heroSection.getBoundingClientRect();
    return [
      rect.left + ((cx / cw) * 0.5 + 0.5) * rect.width,
      rect.top + (0.5 - (cy / cw) * 0.5) * rect.height
    ];
  };

  const countLitSparks = () => sparkLit.reduce((a, b) => a + (b ? 1 : 0), 0);

  const hitValleyGround = (invVp, ndcX, ndcY, elapsedSec) => {
    const nearP = unprojectPoint(invVp, ndcX, ndcY, -1.0);
    const farP = unprojectPoint(invVp, ndcX, ndcY, 1.0);
    let dx = farP[0] - nearP[0], dy = farP[1] - nearP[1], dz = farP[2] - nearP[2];
    const len = Math.hypot(dx, dy, dz) || 1.0;
    dx /= len; dy /= len; dz /= len;
    let prevT = 2.0;
    let prevDiff = nearP[1] + dy * prevT - valleyHeightJS(nearP[0] + dx * prevT, nearP[2] + dz * prevT, elapsedSec);
    for (let t = 3.0; t <= 44.0; t += 1.2) {
      const px = nearP[0] + dx * t, py = nearP[1] + dy * t, pz = nearP[2] + dz * t;
      const diff = py - valleyHeightJS(px, pz, elapsedSec);
      if (diff <= 0.0 && prevDiff > 0.0) {
        let lo = prevT, hi = t;
        for (let k = 0; k < 4; k++) {
          const mid = (lo + hi) * 0.5;
          const mDiff = nearP[1] + dy * mid - valleyHeightJS(nearP[0] + dx * mid, nearP[2] + dz * mid, elapsedSec);
          if (mDiff > 0.0) lo = mid; else hi = mid;
        }
        const ht = (lo + hi) * 0.5;
        return [nearP[0] + dx * ht, nearP[2] + dz * ht];
      }
      prevT = t; prevDiff = diff;
    }
    return null;
  };

  const isBlockedUiTarget = (el) => Boolean(el && el.closest && el.closest('.topbar, #vpRail, #vpGameHud, button, a, select, input'));

  const onPointerMove = (e) => {
    if (!inView || document.body.classList.contains('is-lab-open')) return;
    updatePointer(e.clientX, e.clientY);
  };
  const onPointerDown = (e) => {
    if (e.button !== undefined && e.button !== 0) return;
    if (!inView || document.body.classList.contains('is-lab-open') || document.body.classList.contains('is-intro-stage')) return;
    if (isBlockedUiTarget(e.target)) return;
    const rect = heroSection.getBoundingClientRect();
    if (e.clientY < rect.top || e.clientY > rect.bottom) return;
    updatePointer(e.clientX, e.clientY);

    // 1. Check tap/click on closest unlit hidden shader spark (larger radius on touch/mobile)
    if (lastVpMat) {
      const isTouchLike = e.pointerType === 'touch' || rect.width < 760;
      const hitRadius = isTouchLike ? 48 : 40;
      let bestIdx = -1;
      let bestDist = hitRadius + 0.001;
      let bestX = 0;
      let bestZ = 0;
      for (let i = 0; i < SPARK_DEFS.length; i++) {
        if (sparkLit[i]) continue;
        const sp = SPARK_DEFS[i];
        const [sx, sz] = getSparkXZ(sp, lastAspect);
        const sy = valleyHeightJS(sx, sz, lastElapsed) + 0.48;
        const sc = projectToClient(lastVpMat, sx, sy, sz);
        if (!sc) continue;
        const dist = Math.hypot(e.clientX - sc[0], e.clientY - sc[1]);
        if (dist < bestDist) {
          bestDist = dist;
          bestIdx = i;
          bestX = sx;
          bestZ = sz;
        }
      }
      if (bestIdx >= 0) {
        const sp = SPARK_DEFS[bestIdx];
        sparkLit[bestIdx] = true;
        sparkFlare[bestIdx] = 1.0;
        spawnRipple(bestX, bestZ, 1.35, true);
        const litCount = countLitSparks();
        const allDone = litCount === SPARK_DEFS.length;
        if (onGameEvent) {
          onGameEvent({ type: 'spark', index: bestIdx, id: sp.id, label: sp.label, count: litCount, total: SPARK_DEFS.length, allDone });
        }
        return;
      }
    }

    // 2. Otherwise trigger exactly one calm ripple (cooldown gated, never repeats while held)
    if (lastInvVp) {
      const hit = hitValleyGround(lastInvVp, targetNdcX, targetNdcY, lastElapsed);
      if (hit) spawnRipple(hit[0], hit[1], 1.0, false);
    }
  };
  const onTouchMove = (e) => {
    if (!inView || document.body.classList.contains('is-lab-open')) return;
    if (e.touches && e.touches[0]) {
      updatePointer(e.touches[0].clientX, e.touches[0].clientY);
    }
  };
  const onScrollInvalidateRect = () => { cachedRect = null; };
  window.addEventListener('pointermove', onPointerMove, { passive: true });
  window.addEventListener('pointerdown', onPointerDown);
  window.addEventListener('scroll', onScrollInvalidateRect, { passive: true });
  heroSection.addEventListener('touchmove', onTouchMove, { passive: true });

  let inView = true;
  let cvSkipped = false;
  let disposed = false;
  let markedReady = false;
  let didSignalUI = false;
  let rafId = 0;

  const shouldRunLoop = () => (
    !disposed &&
    !reducedMotion &&
    !externalPaused &&
    inView &&
    !cvSkipped &&
    !document.hidden &&
    !document.body.classList.contains('is-lab-open')
  );

  syncLoopState = () => {
    if (shouldRunLoop()) {
      if (!rafId) {
        lastFrame = performance.now();
        rafId = requestAnimationFrame(loop);
      }
    } else if (rafId) {
      cancelAnimationFrame(rafId);
      rafId = 0;
    }
  };

  const io = new IntersectionObserver(
    (entries) => {
      inView = entries.some((en) => en.isIntersecting);
      cachedRect = null;
      syncLoopState();
    },
    { threshold: 0.01 }
  );
  io.observe(heroSection);

  const onContentVisibility = (e) => {
    cvSkipped = Boolean(e.skipped);
    syncLoopState();
  };
  heroSection.addEventListener('contentvisibilityautostatechange', onContentVisibility);

  const onVisibilityChange = () => syncLoopState();
  document.addEventListener('visibilitychange', onVisibilityChange);

  // Refresh wordmark texture once Google Font 'Jost' finishes loading
  if (document.fonts && typeof document.fonts.load === 'function') {
    document.fonts.load("700 320px 'Jost'").then(() => {
      if (!disposed) {
        refreshWordTex();
        if (reducedMotion || !rafId) drawFrame(performance.now());
      }
    }).catch(() => {});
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

    // Elevated oblique overview (~22.6° pitch at rest, gentle horizontal parallax on portrait)
    const aspect = width / Math.max(1, height);
    const parScale = 0.28 + (0.85 - 0.28) * clampJS((aspect - 0.46) / 0.88, 0.0, 1.0);
    const camPos = [
      camNdcX * parScale,
      6.95 + camNdcY * 0.24 + scrollSmooth * 1.25,
      12.2 + scrollSmooth * 1.5
    ];
    const camTarget = [
      camNdcX * 0.46 * (parScale / 0.85) + 0.30,
      -0.55 + camNdcY * 0.16 - scrollSmooth * 1.45,
      -5.8
    ];
    const vpMat = mulMat4(
      perspectiveMat4(fovRad, aspect, 0.25, 82.0),
      lookAtMat4(camPos, camTarget, [0, 1, 0])
    );

    const invVp = invertMat4(vpMat);
    const curElapsed = reducedMotion ? 0.0 : elapsed;
    lastVpMat = vpMat;
    lastInvVp = invVp;
    lastElapsed = curElapsed;
    lastAspect = aspect;

    const lightPos = invVp
      ? raycastCursorLight(invVp, orbNdcX, orbNdcY, curElapsed)
      : [orbNdcX * 7.0, 1.8 + orbNdcY * 1.2, -1.0];
    const horY = projectHorizonY(vpMat, camPos);

    // Advance slow ripples + sonar-flare unlit sparks as wave fronts pass over them
    for (let i = 0; i < ripples.length; i++) {
      const rp = ripples[i];
      if (rp.age < 10.0) {
        rp.age += dt;
        const front = rp.age * 2.85;
        for (let s = 0; s < SPARK_DEFS.length; s++) {
          if (sparkLit[s]) continue;
          const [sx, sz] = getSparkXZ(SPARK_DEFS[s], aspect);
          const d = Math.hypot(sx - rp.x, sz - rp.z);
          if (Math.abs(d - front) < 1.35) {
            sparkFlare[s] = Math.max(sparkFlare[s], Math.exp(-rp.age * 0.42) * 0.92);
          }
        }
      }
      rippleFlat[i * 4 + 0] = rp.x;
      rippleFlat[i * 4 + 1] = rp.z;
      rippleFlat[i * 4 + 2] = rp.age;
      rippleFlat[i * 4 + 3] = rp.str;
    }

    const obBaseY = valleyHeightJS(obX, obZ, curElapsed);
    const totalDone = countLitSparks();
    const allComplete = totalDone === SPARK_DEFS.length;
    auroraAmt += ((allComplete ? 1.0 : 0.0) - auroraAmt) * (1.0 - Math.exp(-dt * 1.25));
    const progressBoost = totalDone / SPARK_DEFS.length;

    // Update 4 spark positions & visibility
    for (let i = 0; i < SPARK_DEFS.length; i++) {
      const [sx, sz] = getSparkXZ(SPARK_DEFS[i], aspect);
      const sy = valleyHeightJS(sx, sz, curElapsed) + 0.48;
      sparkPosFlat[i * 3 + 0] = sx;
      sparkPosFlat[i * 3 + 1] = sy;
      sparkPosFlat[i * 3 + 2] = sz;
      sparkFlare[i] = Math.max(0.0, sparkFlare[i] - dt * 0.72);
      const dL = Math.hypot(lightPos[0] - sx, lightPos[2] - sz);
      const nearLight = Math.exp(-dL * dL * 0.095);
      const breath = 0.09 + 0.06 * Math.sin(curElapsed * 1.9 + i * 2.1);
      sparkVisFlat[i] = sparkLit[i] ? 0.96 : Math.min(0.95, Math.max(breath, nearLight * 0.92, sparkFlare[i]));
      sparkLitFlat[i] = sparkLit[i] ? 1.0 : 0.0;
    }

    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);

    // 1. Sky + horizon-locked twilight glow band
    gl.disable(gl.DEPTH_TEST);
    gl.depthMask(false);
    gl.disable(gl.BLEND);
    gl.useProgram(skyProg);
    gl.uniform1f(skyULightX, orbNdcX);
    gl.uniform1f(skyUHorY, horY);
    gl.uniform1f(skyUIntro, skyP);
    gl.uniform1f(skyUTime, curElapsed);
    gl.uniform1f(skyUAurora, auroraAmt);
    gl.bindVertexArray(emptyVao);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    // 2. Mountain Valley Mesh + Obelisk (skip until rise begins so centered intro has zero horizontal seam!)
    gl.enable(gl.DEPTH_TEST);
    gl.depthMask(true);
    if (terrainP > 0.002) {
      gl.activeTexture(gl.TEXTURE1);
      gl.bindTexture(gl.TEXTURE_2D, pbrMaps.albedoTex);
      gl.activeTexture(gl.TEXTURE2);
      gl.bindTexture(gl.TEXTURE_2D, pbrMaps.normalTex);
      gl.activeTexture(gl.TEXTURE3);
      gl.bindTexture(gl.TEXTURE_2D, pbrMaps.ormTex);

      gl.useProgram(terProg);
      gl.bindVertexArray(terVao);
      gl.uniform1i(terU.albMap, 1);
      gl.uniform1i(terU.nrmMap, 2);
      gl.uniform1i(terU.ormMap, 3);
      gl.uniformMatrix4fv(terU.vp, false, vpMat);
      gl.uniform1f(terU.t, curElapsed);
      gl.uniform2f(terU.scale, 32.0, 26.0);
      gl.uniform3f(terU.cam, camPos[0], camPos[1], camPos[2]);
      gl.uniform3f(terU.light, lightPos[0], lightPos[1], lightPos[2]);
      gl.uniform1f(terU.intro, terrainP);
      gl.uniform4fv(terU.ripples, rippleFlat);
      gl.uniform3f(terU.obPos, obX, obBaseY, obZ);
      gl.uniform1f(terU.obH, obTotalH);
      gl.uniform1f(terU.aurora, auroraAmt);
      gl.drawElements(gl.TRIANGLES, meshData.indices.length, gl.UNSIGNED_INT, 0);

      gl.useProgram(obProg);
      gl.bindVertexArray(obVao);
      gl.uniform1i(obU.albMap, 1);
      gl.uniform1i(obU.nrmMap, 2);
      gl.uniform1i(obU.ormMap, 3);
      gl.uniformMatrix4fv(obU.vp, false, vpMat);
      gl.uniform3f(obU.obPos, obX, obBaseY, obZ);
      gl.uniform1f(obU.obH, obTotalH);
      gl.uniform3f(obU.cam, camPos[0], camPos[1], camPos[2]);
      gl.uniform3f(obU.light, lightPos[0], lightPos[1], lightPos[2]);
      gl.uniform1f(obU.boost, progressBoost);
      gl.uniform1f(obU.intro, terrainP);
      gl.drawArrays(gl.TRIANGLES, 0, obData.count);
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
    gl.uniform1f(wordU.boost, progressBoost);
    gl.drawArrays(gl.TRIANGLES, 0, 6);

    // 3. Additive sparkling dust grid revealed where the mouse light & ripples land
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE);
    gl.depthMask(false);
    gl.useProgram(dustProg);
    gl.bindVertexArray(dustVao);
    gl.uniformMatrix4fv(dustU.vp, false, vpMat);
    gl.uniform1f(dustU.t, curElapsed);
    gl.uniform1f(dustU.dpr, dpr);
    gl.uniform2f(dustU.scale, 32.0, 26.0);
    gl.uniform3f(dustU.light, lightPos[0], lightPos[1], lightPos[2]);
    gl.uniform1f(dustU.intro, terrainP);
    gl.uniform4fv(dustU.ripples, rippleFlat);
    gl.drawArrays(gl.POINTS, 0, dustData.verts.length / 2);

    // 3.5 Four Hidden Core Shader Sparks (尋星點燈)
    gl.disable(gl.DEPTH_TEST);
    gl.useProgram(sparkProg);
    gl.bindVertexArray(emptyVao);
    gl.uniformMatrix4fv(sparkU.vp, false, vpMat);
    gl.uniform3fv(sparkU.pos, sparkPosFlat);
    gl.uniform1fv(sparkU.vis, sparkVisFlat);
    gl.uniform1fv(sparkU.lit, sparkLitFlat);
    gl.uniform1f(sparkU.dpr, dpr);
    gl.uniform1f(sparkU.t, curElapsed);
    gl.uniform1f(sparkU.intro, terrainP);
    gl.drawArrays(gl.POINTS, 0, 4);

    // 3.8 Rising Aurora Shimmer Motes (4/4 finale easter egg)
    if (auroraAmt > 0.002) {
      gl.useProgram(auroraProg);
      gl.bindVertexArray(auroraVao);
      gl.uniformMatrix4fv(auroraU.vp, false, vpMat);
      gl.uniform1f(auroraU.t, curElapsed);
      gl.uniform1f(auroraU.dpr, dpr);
      gl.uniform1f(auroraU.amt, auroraAmt);
      gl.drawArrays(gl.POINTS, 0, auroraCount);
    }

    // 4. Tiny crisp floating cursor-light pinpoint orb (exact pixel alignment on ray)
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
    rafId = 0;
    if (!shouldRunLoop()) {
      lastFrame = now;
      return;
    }
    drawFrame(now);
    if (shouldRunLoop()) {
      rafId = requestAnimationFrame(loop);
    }
  };

  drawFrame(startAt);
  syncLoopState();

  return () => {
    disposed = true;
    if (rafId) {
      cancelAnimationFrame(rafId);
      rafId = 0;
    }
    ro.disconnect();
    io.disconnect();
    heroSection.removeEventListener('contentvisibilityautostatechange', onContentVisibility);
    document.removeEventListener('visibilitychange', onVisibilityChange);
    window.removeEventListener('pointermove', onPointerMove);
    window.removeEventListener('pointerdown', onPointerDown);
    window.removeEventListener('scroll', onScrollInvalidateRect);
    heroSection.removeEventListener('touchmove', onTouchMove);
    gl.deleteBuffer(terVbo);
    gl.deleteBuffer(terEbo);
    gl.deleteBuffer(obVbo);
    gl.deleteBuffer(obNbo);
    gl.deleteBuffer(dustVbo);
    gl.deleteBuffer(auroraVbo);
    gl.deleteBuffer(wordVbo);
    gl.deleteTexture(wordTex);
    gl.deleteTexture(pbrMaps.albedoTex);
    gl.deleteTexture(pbrMaps.normalTex);
    gl.deleteTexture(pbrMaps.ormTex);
    gl.deleteVertexArray(terVao);
    gl.deleteVertexArray(obVao);
    gl.deleteVertexArray(dustVao);
    gl.deleteVertexArray(auroraVao);
    gl.deleteVertexArray(wordVao);
    gl.deleteVertexArray(emptyVao);
    gl.deleteProgram(skyProg);
    gl.deleteProgram(wordProg);
    gl.deleteProgram(terProg);
    gl.deleteProgram(obProg);
    gl.deleteProgram(dustProg);
    gl.deleteProgram(orbProg);
    gl.deleteProgram(sparkProg);
    gl.deleteProgram(auroraProg);
  };
}
