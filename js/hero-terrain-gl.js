// Lightweight Pure WebGL2 Panoramic Dark Mountain Valley Hero (vladprozapas-inspired)
// Zero external dependencies (no Three.js / FBX download on homepage open).
// 4 ultra-fast passes:
//   1. Midnight sky + whisper-soft blue-purple atmospheric horizon band
//   2. Sculpted 3D ridged-multifractal volcanic mountain valley with mouse moonlight & self-shadows
//   3. Glistening micro-dust point grid sitting on the terrain, revealed by the mouse light
//   4. Tiny crisp floating cursor-light orb gliding smoothly across the valley
// Auto-pauses when scrolled offscreen, tab hidden, or #lab is open (0% wasted GPU).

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
  float amp = 1.42;
  float weight = 1.0;
  for (int i = 0; i < 4; i++) {
    float r = ridgedOct(p);
    r *= weight;
    weight = clamp(r * 1.52, 0.25, 1.0);
    sum += r * amp;
    p = OCT_ROT * p * 2.02 + vec2(3.1, -1.9);
    amp *= 0.50;
  }

  // Sculpt a sweeping panoramic valley matching the reference composition:
  // - Broad cascading right mountain massif spanning from center-right across the right frame
  // - Sculpted dark foreground-left ridge anchoring the bottom-left typography
  // - Open dark valley corridor plunging diagonally into center-left
  // - Layered distant silhouette range under the razor-thin twilight horizon band
  float rightFlank = smoothstep(-4.8, 5.4, xz.x + sin(xz.y * 0.15) * 1.9) * smoothstep(-14.5, 4.2, xz.y);
  float rightPeak  = exp(-pow((xz.x - 6.8) / 7.2, 2.0) - pow((xz.y + 1.8) / 9.2, 2.0)) * 2.35;
  float leftFore   = smoothstep(2.4, -5.8, xz.x + cos(xz.y * 0.18) * 1.2) * smoothstep(-1.5, 8.8, xz.y) * 1.58;
  float midRidge   = exp(-pow((xz.x + 1.2) / 5.4, 2.0) - pow((xz.y + 4.8) / 5.2, 2.0)) * 0.85;
  float farRange   = smoothstep(-5.8, -17.5, xz.y) * (0.95 + 0.55 * sin(xz.x * 0.24 + 0.7));
  float centerDip  = 1.0 - 0.50 * exp(-pow((xz.x + 1.6) / 4.2, 2.0) - pow((xz.y - 1.2) / 6.4, 2.0));

  return (sum * (0.64 + 0.72 * rightFlank + 0.34 * farRange) * centerDip) + rightFlank * 1.42 + rightPeak + leftFore + midRidge - 1.62;
}

float valleyHeightFast(vec2 xz, float t) {
  vec2 p = xz * 0.155 + vec2(0.0, -t * 0.004);
  vec2 warp = vec2(
    vnoise(p * 0.80 + vec2(1.7, 9.2)),
    vnoise(p * 0.80 + vec2(8.3, 2.8))
  );
  p += (warp - 0.5) * 0.78;

  float sum = 0.0;
  float amp = 1.42;
  float weight = 1.0;
  for (int i = 0; i < 3; i++) {
    float r = ridgedOct(p);
    r *= weight;
    weight = clamp(r * 1.52, 0.25, 1.0);
    sum += r * amp;
    p = OCT_ROT * p * 2.02 + vec2(3.1, -1.9);
    amp *= 0.50;
  }

  float rightFlank = smoothstep(-4.8, 5.4, xz.x + sin(xz.y * 0.15) * 1.9) * smoothstep(-14.5, 4.2, xz.y);
  float rightPeak  = exp(-pow((xz.x - 6.8) / 7.2, 2.0) - pow((xz.y + 1.8) / 9.2, 2.0)) * 2.35;
  float leftFore   = smoothstep(2.4, -5.8, xz.x + cos(xz.y * 0.18) * 1.2) * smoothstep(-1.5, 8.8, xz.y) * 1.58;
  float midRidge   = exp(-pow((xz.x + 1.2) / 5.4, 2.0) - pow((xz.y + 4.8) / 5.2, 2.0)) * 0.85;
  float farRange   = smoothstep(-5.8, -17.5, xz.y) * (0.95 + 0.55 * sin(xz.x * 0.24 + 0.7));
  float centerDip  = 1.0 - 0.50 * exp(-pow((xz.x + 1.6) / 4.2, 2.0) - pow((xz.y - 1.2) / 6.4, 2.0));

  return (sum * (0.64 + 0.72 * rightFlank + 0.34 * farRange) * centerDip) + rightFlank * 1.42 + rightPeak + leftFore + midRidge - 1.62;
}
`;

// Pass 1: Fullscreen Midnight Sky + Subtle Blue-Purple Atmospheric Horizon Glow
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
out vec4 fragColor;

float ign(vec2 fc) {
  return fract(52.9829189 * fract(dot(fc, vec2(0.06711056, 0.00583715))));
}

void main() {
  // Narrow, hushed blue-purple horizon band behind distant ridges (deep black zenith)
  float horY = 0.625;
  float band = exp(-pow((vUv.y - horY) * 16.0, 2.0));
  float upperMist = smoothstep(0.86, 0.58, vUv.y) * 0.10;
  float horizShift = 0.68 + 0.32 * exp(-pow((vUv.x - (0.5 + uLightNdcX * 0.22)) * 2.2, 2.0));

  vec3 skyTop = vec3(0.00018, 0.00020, 0.00048);
  vec3 horTint = vec3(0.015, 0.013, 0.042);
  vec3 col = skyTop + horTint * (band * 0.82 + upperMist * 0.18) * horizShift;

  // Delicate linear horizon haze core
  col += vec3(0.026, 0.022, 0.064) * exp(-pow((vUv.y - (horY - 0.006)) * 48.0, 2.0)) * horizShift * 0.72;

  col = col / (col + vec3(0.88));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));
  col += (ign(gl_FragCoord.xy) - 0.5) / 255.0;
  fragColor = vec4(col, 1.0);
}
`;

// Pass 2: Dramatic Dark Mountain Valley Mesh
const TERRAIN_VERT = /* glsl */ `#version 300 es
precision highp float;
in vec2 aPos;
uniform mat4 uViewProj;
uniform float uTime;
uniform vec2 uTerrainScale;
out vec3 vWorldPos;
out vec2 vGridUv;
${TERRAIN_GLSL_HEIGHT}
void main() {
  vec2 xz = aPos * uTerrainScale + vec2(0.0, -4.5);
  float h = valleyHeight(xz, uTime);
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
  float ao = clamp(0.24 + 0.54 * smoothstep(-1.2, 2.4, hc) + curv * 0.26, 0.10, 1.0);

  // Matte volcanic charcoal-slate albedo
  float grain = vnoise(xz * 9.0) * 0.5 + vnoise(xz * 24.0) * 0.5;
  vec3 albedo = mix(vec3(0.022, 0.023, 0.036), vec3(0.054, 0.055, 0.082), grain * 0.55 + smoothstep(-0.6, 2.4, hc) * 0.45);

  // 1. Hushed midnight ambient + distant horizon rim light
  vec3 horDir = normalize(vec3(0.24, 0.22, -0.95));
  float horNdl = clamp(dot(N, horDir), 0.0, 1.0);
  float fres = pow(1.0 - clamp(dot(N, V), 0.0, 1.0), 3.0);
  vec3 col = albedo * vec3(0.14, 0.15, 0.30) * ao;
  col += albedo * vec3(0.32, 0.30, 0.62) * horNdl * 0.52 * ao;
  col += vec3(0.34, 0.31, 0.68) * fres * smoothstep(-0.2, 0.85, curv + 0.38) * 0.072 * ao;

  // 2. Real-Time Floating Mouse 3D Moonlight Source + Soft Ridge Self-Shadows
  vec3 toL = uLightPos - vWorldPos;
  float dist = length(toL);
  vec3 L = toL / max(dist, 0.001);
  vec3 H = normalize(L + V);

  float atten = 1.0 / (1.0 + dist * dist * 0.022);
  float pool = exp(-dist * dist * 0.0085);
  float gain = atten * (0.38 + 0.62 * pool);

  float wrapNdl = clamp((dot(N, L) + 0.24) / 1.24, 0.0, 1.0);
  float spec = pow(clamp(dot(N, H), 0.0, 1.0), 20.0);
  float ridgeSpec = pow(clamp(dot(N, H), 0.0, 1.0), 7.0) * smoothstep(-0.10, 0.76, curv);
  float sh = calcShadow(vWorldPos, uLightPos);

  vec3 moonTint = vec3(0.48, 0.45, 0.92);
  vec3 moonCore = vec3(0.76, 0.74, 0.99);

  vec3 lit = vec3(0.0);
  lit += albedo * moonTint * wrapNdl * (0.09 + 2.65 * sh) * ao * 3.4;
  lit += moonCore * spec * (0.05 + 0.48 * sh) * 0.24;
  lit += moonTint * ridgeSpec * (0.18 + 0.82 * sh) * 0.18;
  col += lit * gain * 1.52;

  // 3. Soft atmospheric valley haze merging seamlessly into distant blue-purple horizon
  float camDist = length(uCamPos - vWorldPos);
  float fogAmt = 1.0 - exp(-camDist * camDist * 0.00145);
  vec3 fogColor = vec3(0.0034, 0.0032, 0.0092);
  // Subtle lower-left darkness cushion (foreground near camera is vGridUv.y -> 1.0)
  float titleZone = smoothstep(0.54, 0.0, vGridUv.x) * smoothstep(0.58, 0.94, vGridUv.y);
  col *= mix(1.0, 0.36, titleZone * 0.62);

  col = mix(col, fogColor, clamp(fogAmt * 0.92, 0.0, 0.94));

  // Soft side & front edge fade into #07080d
  float edgeFade = smoothstep(0.0, 0.08, vGridUv.x) * smoothstep(1.0, 0.92, vGridUv.x) * smoothstep(0.0, 0.08, vGridUv.y);
  col = mix(vec3(0.00048, 0.00058, 0.00160), col, edgeFade);

  col = col / (col + vec3(0.84));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));
  col += (ign(gl_FragCoord.xy) - 0.5) / 255.0;
  fragColor = vec4(col, 1.0);
}
`;

// Pass 3: Delicate Lit Micro-Dust Points (vladprozapas dot shimmer on mountain slopes)
const DUST_VERT = /* glsl */ `#version 300 es
precision highp float;
in vec2 aPos;
uniform mat4 uViewProj;
uniform float uTime;
uniform float uDpr;
uniform vec2 uTerrainScale;
uniform vec3 uLightPos;
out float vAlpha;
${TERRAIN_GLSL_HEIGHT}
void main() {
  vec2 xz = aPos * uTerrainScale + vec2(0.0, -4.5);
  float h = valleyHeight(xz, uTime);
  vec3 wp = vec3(xz.x, h + 0.035, xz.y);
  gl_Position = uViewProj * vec4(wp, 1.0);

  float dist = length(uLightPos - wp);
  float reveal = exp(-dist * dist * 0.0145);
  float ridgeAmbient = smoothstep(0.4, 2.3, h) * 0.16;
  float rnd = 0.52 + 0.48 * hash21(floor(xz * 4.2));
  float edge = smoothstep(0.0, 0.12, aPos.x * 0.5 + 0.5) * smoothstep(1.0, 0.88, aPos.x * 0.5 + 0.5);
  vAlpha = clamp((reveal * 0.86 + ridgeAmbient) * rnd * edge, 0.0, 0.85);
  gl_PointSize = (1.35 + reveal * 1.25) * uDpr;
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

// Pass 4: Delicate Floating Cursor Light Orb (matches reference tiny luminous pinpoint)
const ORB_VERT = /* glsl */ `#version 300 es
precision highp float;
uniform mat4 uViewProj;
uniform vec3 uLightPos;
uniform float uDpr;
void main() {
  gl_Position = uViewProj * vec4(uLightPos, 1.0);
  gl_PointSize = 26.0 * uDpr;
}
`;

const ORB_FRAG = /* glsl */ `#version 300 es
precision highp float;
out vec4 fragColor;
void main() {
  float d = length(gl_PointCoord - 0.5) * 2.0;
  if (d > 1.0) discard;
  float core = smoothstep(0.26, 0.0, d);
  float halo = exp(-d * d * 7.5) * 0.38;
  vec3 col = mix(vec3(0.68, 0.66, 0.98), vec3(0.97, 0.97, 1.0), core);
  fragColor = vec4(col, clamp(core + halo, 0.0, 1.0));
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

export function mountHeroTerrainGL(canvas, heroSection) {
  if (!canvas || !heroSection) return () => {};

  const gl = canvas.getContext('webgl2', {
    alpha: false,
    antialias: true,
    depth: true,
    powerPreference: 'default',
    stencil: false
  });
  if (!gl) return () => {};

  const reducedMotion = Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);

  let skyProg, terProg, dustProg, orbProg;
  try {
    skyProg = linkProgram(gl, SKY_VERT, SKY_FRAG);
    terProg = linkProgram(gl, TERRAIN_VERT, TERRAIN_FRAG);
    dustProg = linkProgram(gl, DUST_VERT, DUST_FRAG);
    orbProg = linkProgram(gl, ORB_VERT, ORB_FRAG);
  } catch (err) {
    console.warn('Hero 3D valley disabled:', err);
    return () => {};
  }

  const isNarrow = window.innerWidth < 760;
  const meshData = buildGrid(isNarrow ? 92 : 164, isNarrow ? 72 : 120);
  const dustData = buildGrid(isNarrow ? 50 : 98, isNarrow ? 38 : 72);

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
  const terU = {
    vp: gl.getUniformLocation(terProg, 'uViewProj'),
    t: gl.getUniformLocation(terProg, 'uTime'),
    scale: gl.getUniformLocation(terProg, 'uTerrainScale'),
    cam: gl.getUniformLocation(terProg, 'uCamPos'),
    light: gl.getUniformLocation(terProg, 'uLightPos')
  };
  const dustU = {
    vp: gl.getUniformLocation(dustProg, 'uViewProj'),
    t: gl.getUniformLocation(dustProg, 'uTime'),
    dpr: gl.getUniformLocation(dustProg, 'uDpr'),
    scale: gl.getUniformLocation(dustProg, 'uTerrainScale'),
    light: gl.getUniformLocation(dustProg, 'uLightPos')
  };
  const orbU = {
    vp: gl.getUniformLocation(orbProg, 'uViewProj'),
    light: gl.getUniformLocation(orbProg, 'uLightPos'),
    dpr: gl.getUniformLocation(orbProg, 'uDpr')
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

  let targetNdcX = 0.24;
  let targetNdcY = 0.06;
  let curNdcX = 0.24;
  let curNdcY = 0.06;
  let userMovedPointer = false;
  let lastPointerMoveAt = 0;

  const updatePointer = (clientX, clientY) => {
    const rect = heroSection.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) return;
    targetNdcX = Math.max(-1, Math.min(1, ((clientX - rect.left) / rect.width) * 2 - 1));
    targetNdcY = Math.max(-1, Math.min(1, 1 - ((clientY - rect.top) / rect.height) * 2));
    userMovedPointer = true;
    lastPointerMoveAt = performance.now();
  };

  const onPointerMove = (e) => updatePointer(e.clientX, e.clientY);
  const onTouchMove = (e) => {
    if (e.touches && e.touches[0]) {
      updatePointer(e.touches[0].clientX, e.touches[0].clientY);
    }
  };
  heroSection.addEventListener('pointermove', onPointerMove, { passive: true });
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
  let rafId = 0;
  const startAt = performance.now();
  let lastFrame = startAt;
  const fovRad = (44 * Math.PI) / 180;

  const drawFrame = (now) => {
    const dt = Math.min(0.05, Math.max(0.001, (now - lastFrame) * 0.001));
    lastFrame = now;
    const elapsed = (now - startAt) * 0.001;

    const idleLong = userMovedPointer && (now - lastPointerMoveAt > 6500);
    if (!reducedMotion && (!userMovedPointer || idleLong)) {
      targetNdcX = 0.22 + Math.sin(elapsed * 0.21) * 0.42;
      targetNdcY = 0.02 + Math.cos(elapsed * 0.16) * 0.18;
    }

    const smooth = 1.0 - Math.exp(-dt * (userMovedPointer && !idleLong ? 7.0 : 1.4));
    curNdcX += (targetNdcX - curNdcX) * smooth;
    curNdcY += (targetNdcY - curNdcY) * smooth;

    // Horizon-gazing panoramic valley camera (vladprozapas composition)
    const camPos = [curNdcX * 0.85, 3.25 + curNdcY * 0.25, 11.8];
    const camTarget = [curNdcX * 0.52 + 0.45, 0.85 + curNdcY * 0.18, -7.2];
    const aspect = width / Math.max(1, height);
    const vpMat = mulMat4(
      perspectiveMat4(fovRad, aspect, 0.25, 65.0),
      lookAtMat4(camPos, camTarget, [0, 1, 0])
    );

    // Hovering 3D light gliding smoothly inside the valley (lights right/left ridges dynamically)
    const lightPos = [
      curNdcX * 7.8,
      2.1 + curNdcY * 1.35,
      -0.4 - curNdcY * 3.4
    ];

    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);

    // 1. Sky + subtle blue-purple horizon haze
    gl.disable(gl.DEPTH_TEST);
    gl.depthMask(false);
    gl.disable(gl.BLEND);
    gl.useProgram(skyProg);
    gl.uniform1f(skyULightX, curNdcX);
    gl.bindVertexArray(emptyVao);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    // 2. Mountain Valley Mesh
    gl.enable(gl.DEPTH_TEST);
    gl.depthMask(true);
    gl.useProgram(terProg);
    gl.bindVertexArray(terVao);
    gl.uniformMatrix4fv(terU.vp, false, vpMat);
    gl.uniform1f(terU.t, reducedMotion ? 0.0 : elapsed);
    gl.uniform2f(terU.scale, 26.0, 22.0);
    gl.uniform3f(terU.cam, camPos[0], camPos[1], camPos[2]);
    gl.uniform3f(terU.light, lightPos[0], lightPos[1], lightPos[2]);
    gl.drawElements(gl.TRIANGLES, meshData.indices.length, gl.UNSIGNED_INT, 0);

    // 3. Additive sparkling dust grid revealed where the mouse light lands
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE);
    gl.depthMask(false);
    gl.useProgram(dustProg);
    gl.bindVertexArray(dustVao);
    gl.uniformMatrix4fv(dustU.vp, false, vpMat);
    gl.uniform1f(dustU.t, reducedMotion ? 0.0 : elapsed);
    gl.uniform1f(dustU.dpr, dpr);
    gl.uniform2f(dustU.scale, 26.0, 22.0);
    gl.uniform3f(dustU.light, lightPos[0], lightPos[1], lightPos[2]);
    gl.drawArrays(gl.POINTS, 0, dustData.verts.length / 2);

    // 4. Tiny delicate hovering cursor-light pinpoint orb
    gl.disable(gl.DEPTH_TEST);
    gl.useProgram(orbProg);
    gl.bindVertexArray(emptyVao);
    gl.uniformMatrix4fv(orbU.vp, false, vpMat);
    gl.uniform3f(orbU.light, lightPos[0], lightPos[1], lightPos[2]);
    gl.uniform1f(orbU.dpr, dpr);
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
    heroSection.removeEventListener('pointermove', onPointerMove);
    heroSection.removeEventListener('touchmove', onTouchMove);
    gl.deleteBuffer(terVbo);
    gl.deleteBuffer(terEbo);
    gl.deleteBuffer(dustVbo);
    gl.deleteVertexArray(terVao);
    gl.deleteVertexArray(dustVao);
    gl.deleteVertexArray(emptyVao);
    gl.deleteProgram(skyProg);
    gl.deleteProgram(terProg);
    gl.deleteProgram(dustProg);
    gl.deleteProgram(orbProg);
  };
}
