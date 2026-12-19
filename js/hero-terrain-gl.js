// Lightweight Pure WebGL2 Real-Time 3D Nocturnal Basalt Ridge Terrain
// Zero external dependencies (no Three.js / FBX download on homepage open).
// Features:
// - Real 3D displaced ridged-multifractal terrain mesh with subtle camera parallax
// - Real-time mouse-driven 3D hovering moonlight source with raymarched ridge self-shadows
// - Per-pixel analytic heightfield normals + fine volcanic stone micro-grain + cavity AO
// - Exponential slate fog, volumetric cursor mist, IGN anti-banding dithering
// - Auto-pauses when scrolled offscreen, tab hidden, or #lab is open (0% wasted GPU)

const VERT_SRC = /* glsl */ `#version 300 es
precision highp float;

in vec2 aPos;

uniform mat4 uViewProj;
uniform float uTime;
uniform vec2 uTerrainScale;

out vec3 vWorldPos;
out float vHeight;
out vec2 vGridUv;

// Fast deterministic hash for vertex-side terrain elevation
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

float ridgedOctave(vec2 p) {
  float n = vnoise(p);
  float r = 1.0 - abs(n * 2.0 - 1.0);
  return r * r;
}

const mat2 OCT_ROT = mat2(0.80, -0.60, 0.60, 0.80);

float terrainHeight(vec2 xz) {
  // Subtle ultra-slow atmospheric breathing drift so ridges feel subtly alive
  vec2 p = xz * 0.245 + vec2(0.0, -uTime * 0.008);
  vec2 warp = vec2(vnoise(p * 0.85 + vec2(1.7, 9.2)), vnoise(p * 0.85 + vec2(8.3, 2.8)));
  p += (warp - 0.5) * 0.68;

  float sum = 0.0;
  float amp = 1.15;
  float weight = 1.0;

  for (int i = 0; i < 4; i++) {
    float r = ridgedOctave(p);
    r *= weight;
    weight = clamp(r * 1.45, 0.22, 1.0);
    sum += r * amp;
    p = OCT_ROT * p * 2.06 + vec2(3.1, -1.9);
    amp *= 0.48;
  }

  // Sculpt dramatic side flanks & deeper central valley for effortless hero typography legibility
  float centerBowl = smoothstep(0.0, 6.2, length(xz * vec2(0.75, 0.95) - vec2(0.0, -0.5)));
  float flankLift = mix(0.46, 1.18, centerBowl);
  float backSlope = smoothstep(-10.0, 7.0, -xz.y) * 0.72;
  return (sum - 0.88) * flankLift + backSlope;
}

void main() {
  vec2 xz = aPos * uTerrainScale;
  float h = terrainHeight(xz);
  vec3 worldPos = vec3(xz.x, h, xz.y);

  vWorldPos = worldPos;
  vHeight = h;
  vGridUv = aPos * 0.5 + 0.5;
  gl_Position = uViewProj * vec4(worldPos, 1.0);
}
`;

const FRAG_SRC = /* glsl */ `#version 300 es
precision highp float;

in vec3 vWorldPos;
in float vHeight;
in vec2 vGridUv;

uniform vec3 uCamPos;
uniform vec3 uLightPos;
uniform vec3 uLightTarget;
uniform float uTime;
uniform float uLightPresence;

out vec4 fragColor;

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

float ridgedOctave(vec2 p) {
  float n = vnoise(p);
  float r = 1.0 - abs(n * 2.0 - 1.0);
  return r * r;
}

const mat2 OCT_ROT = mat2(0.80, -0.60, 0.60, 0.80);

// Exact matching heightfield + fine mineral ridge detail for crisp fragment-level shading
float heightBase(vec2 xz) {
  vec2 p = xz * 0.245 + vec2(0.0, -uTime * 0.008);
  vec2 warp = vec2(vnoise(p * 0.85 + vec2(1.7, 9.2)), vnoise(p * 0.85 + vec2(8.3, 2.8)));
  p += (warp - 0.5) * 0.68;

  float sum = 0.0;
  float amp = 1.15;
  float weight = 1.0;

  for (int i = 0; i < 4; i++) {
    float r = ridgedOctave(p);
    r *= weight;
    weight = clamp(r * 1.45, 0.22, 1.0);
    sum += r * amp;
    p = OCT_ROT * p * 2.06 + vec2(3.1, -1.9);
    amp *= 0.48;
  }

  float centerBowl = smoothstep(0.0, 6.2, length(xz * vec2(0.75, 0.95) - vec2(0.0, -0.5)));
  float flankLift = mix(0.46, 1.18, centerBowl);
  float backSlope = smoothstep(-10.0, 7.0, -xz.y) * 0.72;
  return (sum - 0.88) * flankLift + backSlope;
}

float heightMicro(vec2 xz) {
  vec2 mp = xz * 1.55 + vec2(0.0, -uTime * 0.008 * 6.3);
  float m = ridgedOctave(mp) * 0.088;
  m += (vnoise(mp * 4.1) - 0.5) * 0.036;
  return m;
}

// Lighter 3-octave heightfield for fast raymarched soft shadows on mobile & laptop GPUs
float heightShadow(vec2 xz) {
  vec2 p = xz * 0.245 + vec2(0.0, -uTime * 0.008);
  vec2 warp = vec2(vnoise(p * 0.85 + vec2(1.7, 9.2)), vnoise(p * 0.85 + vec2(8.3, 2.8)));
  p += (warp - 0.5) * 0.68;

  float sum = 0.0;
  float amp = 1.15;
  float weight = 1.0;

  for (int i = 0; i < 3; i++) {
    float r = ridgedOctave(p);
    r *= weight;
    weight = clamp(r * 1.45, 0.22, 1.0);
    sum += r * amp;
    p = OCT_ROT * p * 2.06 + vec2(3.1, -1.9);
    amp *= 0.48;
  }

  float centerBowl = smoothstep(0.0, 6.2, length(xz * vec2(0.75, 0.95) - vec2(0.0, -0.5)));
  float flankLift = mix(0.46, 1.18, centerBowl);
  float backSlope = smoothstep(-10.0, 7.0, -xz.y) * 0.72;
  return (sum - 0.88) * flankLift + backSlope;
}

// Fast soft ridge self-shadow march toward the mouse light source
float calcMouseShadow(vec3 ro, vec3 lp) {
  vec3 toL = lp - ro;
  float maxD = length(toL);
  vec3 rd = toL / max(maxD, 0.001);
  float shadow = 1.0;
  float t = 0.22;
  for (int i = 0; i < 5; i++) {
    vec3 p = ro + rd * t;
    float th = heightShadow(p.xz);
    float diff = p.y - th;
    shadow = min(shadow, clamp(diff * 2.1 + 0.04, 0.0, 1.0));
    t += 0.48 + float(i) * 0.28;
    if (t >= maxD || shadow <= 0.01) break;
  }
  return smoothstep(0.0, 1.0, shadow);
}

// Interleaved Gradient Noise to remove 8-bit dark gradient banding
float ign(vec2 fragCoord) {
  return fract(52.9829189 * fract(dot(fragCoord, vec2(0.06711056, 0.00583715))));
}

void main() {
  vec2 xz = vWorldPos.xz;
  float eps = 0.085;
  float hc = heightBase(xz);
  float hx = heightBase(xz + vec2(eps, 0.0));
  float hz = heightBase(xz + vec2(0.0, eps));

  // Fine mineral grain normal
  float me = 0.036;
  float m0 = heightMicro(xz);
  float mcx = heightMicro(xz + vec2(me, 0.0)) - m0;
  float mcz = heightMicro(xz + vec2(0.0, me)) - m0;

  vec3 N = normalize(vec3((hc - hx) - mcx * 1.45, eps, (hc - hz) - mcz * 1.45));
  vec3 V = normalize(uCamPos - vWorldPos);

  // Curvature-based cavity AO (deep crevices darken to velvety midnight slate)
  float avgNeighbor = 0.5 * (hx + hz);
  float ridgeCurv = clamp((hc - avgNeighbor) * 8.5, -1.0, 1.0);
  float ao = clamp(0.28 + 0.48 * smoothstep(-0.75, 1.35, hc) + ridgeCurv * 0.28, 0.12, 1.0);

  // Matte volcanic basalt base albedo (linear space dark charcoal slate-gray)
  float grain = vnoise(xz * 8.5) * 0.5 + vnoise(xz * 23.0) * 0.5;
  vec3 albedo = mix(vec3(0.022, 0.024, 0.038), vec3(0.056, 0.060, 0.090), grain * 0.58 + smoothstep(-0.2, 1.5, hc) * 0.42);

  // 1. Ultra-dim Ambient Moonlight Horizon Rim (mysterious silhouette at rest)
  vec3 moonDir = normalize(vec3(0.58, 0.24, -0.78));
  float moonNdl = clamp(dot(N, moonDir), 0.0, 1.0);
  float moonRim = pow(1.0 - clamp(dot(N, V), 0.0, 1.0), 3.6) * smoothstep(-0.1, 0.85, ridgeCurv + 0.28);
  vec3 moonCol = vec3(0.32, 0.30, 0.62);
  vec3 col = albedo * vec3(0.11, 0.12, 0.22) * ao;
  col += albedo * moonCol * moonNdl * 0.32 * ao;
  col += moonCol * moonRim * 0.045 * (0.4 + 0.6 * ao);

  // 2. Real-Time Mouse-Driven 3D Point Light + Directional Focus Cone + Soft Ridge Shadows
  vec3 toLight = uLightPos - vWorldPos;
  float dist = length(toLight);
  vec3 L = toLight / max(dist, 0.001);
  vec3 H = normalize(L + V);

  float atten = 1.0 / (1.0 + dist * dist * 0.095);
  vec3 spotAxis = normalize(uLightTarget - uLightPos);
  float cone = smoothstep(0.06, 0.72, dot(-L, spotAxis));
  float lightGain = atten * mix(0.32, 1.0, cone) * uLightPresence;

  float wrapNdl = clamp((dot(N, L) + 0.14) / 1.14, 0.0, 1.0);
  float spec = pow(clamp(dot(N, H), 0.0, 1.0), 28.0);
  float crestSpec = pow(clamp(dot(N, H), 0.0, 1.0), 10.0) * smoothstep(-0.08, 0.8, ridgeCurv);
  float grazingRim = pow(1.0 - clamp(dot(N, V), 0.0, 1.0), 2.8) * pow(clamp(dot(L, -V) * 0.5 + 0.5, 0.0, 1.0), 1.4);

  float sh = calcMouseShadow(vWorldPos, uLightPos);
  // Official lilMCR desaturated periwinkle blue-purple moonlight
  vec3 mouseTint = vec3(0.46, 0.43, 0.92);
  vec3 mouseCore = vec3(0.68, 0.66, 0.98);

  vec3 lit = vec3(0.0);
  lit += albedo * mouseTint * wrapNdl * (0.08 + 2.45 * sh) * ao * 3.1;
  lit += mouseCore * spec * (0.05 + 0.42 * sh) * mix(0.3, 1.0, smoothstep(-0.3, 1.1, hc)) * 0.22;
  lit += mouseTint * crestSpec * (0.12 + 0.88 * sh) * 0.18;
  lit += mouseTint * grazingRim * (0.12 + 0.88 * sh) * 0.14;
  col += lit * lightGain * 1.35;

  // 3. Subtle atmospheric scatter around cursor light
  float glowProx = exp(-dist * dist * 0.085) * uLightPresence;
  col += vec3(0.030, 0.028, 0.082) * glowProx * 0.82;

  // Fine crest grazing rim sparkle when mouse light sweeps across sharp ridges
  float crestEdge = smoothstep(0.04, 0.68, ridgeCurv);
  col += mouseCore * crestEdge * lightGain * (0.14 + 0.86 * sh) * 0.14;

  // 4. Exact linear-space midnight slate fog matching #090a10 seamlessly after gamma
  float camDist = length(uCamPos - vWorldPos);
  float fogAmt = 1.0 - exp(-camDist * camDist * 0.0085);
  vec3 fogColor = vec3(0.00052, 0.00065, 0.00175);
  col = mix(col, fogColor, clamp(fogAmt, 0.0, 1.0));

  // Soft outer grid fade so mesh edges never clip
  float edgeFade = smoothstep(0.0, 0.16, vGridUv.x)
                 * smoothstep(1.0, 0.84, vGridUv.x)
                 * smoothstep(0.0, 0.12, vGridUv.y)
                 * smoothstep(1.0, 0.78, vGridUv.y);
  col = mix(fogColor, col, edgeFade);

  // Gentle Filmic shoulder (keeps shadows deep & mysterious, never blows out white)
  col = col / (col + vec3(0.82));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));

  // Subtle IGN anti-banding dither in dark midnight shadows
  col += (ign(gl_FragCoord.xy) - 0.5) / 255.0;

  fragColor = vec4(col, 1.0);
}
`;

function compileShader(gl, type, src) {
  const s = gl.createShader(type);
  gl.shaderSource(s, src);
  gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) {
    const info = gl.getShaderInfoLog(s);
    gl.deleteShader(s);
    throw new Error(`Hero terrain shader error: ${info}`);
  }
  return s;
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

  let prog;
  try {
    const vs = compileShader(gl, gl.VERTEX_SHADER, VERT_SRC);
    const fs = compileShader(gl, gl.FRAGMENT_SHADER, FRAG_SRC);
    prog = gl.createProgram();
    gl.attachShader(prog, vs);
    gl.attachShader(prog, fs);
    gl.linkProgram(prog);
    gl.deleteShader(vs);
    gl.deleteShader(fs);
    if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) {
      throw new Error(gl.getProgramInfoLog(prog));
    }
  } catch (err) {
    console.warn('Hero 3D terrain disabled:', err);
    return () => {};
  }

  // Adaptive resolution grid (sharp on desktop, light on mobile)
  const isNarrow = window.innerWidth < 760;
  const segX = isNarrow ? 88 : 148;
  const segY = isNarrow ? 64 : 104;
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

  const vao = gl.createVertexArray();
  gl.bindVertexArray(vao);

  const vbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, vbo);
  gl.bufferData(gl.ARRAY_BUFFER, verts, gl.STATIC_DRAW);

  const aPosLoc = gl.getAttribLocation(prog, 'aPos');
  gl.enableVertexAttribArray(aPosLoc);
  gl.vertexAttribPointer(aPosLoc, 2, gl.FLOAT, false, 0, 0);

  const ebo = gl.createBuffer();
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ebo);
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW);
  gl.bindVertexArray(null);

  const uViewProj = gl.getUniformLocation(prog, 'uViewProj');
  const uTime = gl.getUniformLocation(prog, 'uTime');
  const uTerrainScale = gl.getUniformLocation(prog, 'uTerrainScale');
  const uCamPos = gl.getUniformLocation(prog, 'uCamPos');
  const uLightPos = gl.getUniformLocation(prog, 'uLightPos');
  const uLightTarget = gl.getUniformLocation(prog, 'uLightTarget');
  const uLightPresence = gl.getUniformLocation(prog, 'uLightPresence');

  gl.enable(gl.DEPTH_TEST);
  gl.enable(gl.CULL_FACE);
  gl.cullFace(gl.BACK);
  gl.clearColor(0.035, 0.039, 0.063, 1.0);

  let width = 1;
  let height = 1;
  const resize = () => {
    const rect = heroSection.getBoundingClientRect();
    const dpr = Math.min(window.devicePixelRatio || 1, isNarrow ? 1.25 : 1.5);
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

  // Pointer-driven 3D hovering moonlight lantern state
  let targetNdcX = 0.22;
  let targetNdcY = 0.16;
  let curNdcX = 0.22;
  let curNdcY = 0.16;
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

  const drawFrame = (now) => {
    const dt = Math.min(0.05, Math.max(0.001, (now - lastFrame) * 0.001));
    lastFrame = now;
    const elapsed = (now - startAt) * 0.001;

    // Gentle autonomous moonbeam glide until cursor moves (or after long idle)
    const idleLong = userMovedPointer && (now - lastPointerMoveAt > 6500);
    if (!reducedMotion && (!userMovedPointer || idleLong)) {
      targetNdcX = Math.sin(elapsed * 0.24) * 0.56;
      targetNdcY = 0.08 + Math.cos(elapsed * 0.19) * 0.24;
    }

    const smooth = 1.0 - Math.exp(-dt * (userMovedPointer && !idleLong ? 7.5 : 1.6));
    curNdcX += (targetNdcX - curNdcX) * smooth;
    curNdcY += (targetNdcY - curNdcY) * smooth;

    // Camera with restrained 3D parallax driven by cursor position
    const camPos = [curNdcX * 0.62, 2.38 + curNdcY * 0.22, 7.65];
    const camTarget = [curNdcX * 0.25, 0.22 + curNdcY * 0.16, -2.4];
    const aspect = width / Math.max(1, height);
    const vpMat = mulMat4(
      perspectiveMat4((42 * Math.PI) / 180, aspect, 0.15, 45.0),
      lookAtMat4(camPos, camTarget, [0, 1, 0])
    );

    // Map cursor directly to a hovering 3D point light skimming across the basalt peaks
    const lx = curNdcX * 6.8;
    const lz = -0.8 - curNdcY * 5.2;
    const ly = 1.95 + Math.max(-0.2, curNdcY * 0.85);
    const tx = lx * 0.72;
    const tz = lz - 0.65;

    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    gl.useProgram(prog);
    gl.bindVertexArray(vao);

    gl.uniformMatrix4fv(uViewProj, false, vpMat);
    gl.uniform1f(uTime, reducedMotion ? 0.0 : elapsed);
    gl.uniform2f(uTerrainScale, 12.2, 10.6);
    gl.uniform3f(uCamPos, camPos[0], camPos[1], camPos[2]);
    gl.uniform3f(uLightPos, lx, ly, lz);
    gl.uniform3f(uLightTarget, tx, -0.35, tz);
    gl.uniform1f(uLightPresence, 1.0);

    gl.drawElements(gl.TRIANGLES, indices.length, gl.UNSIGNED_INT, 0);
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

  // Render first frame immediately so transition is instant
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
    gl.deleteBuffer(vbo);
    gl.deleteBuffer(ebo);
    gl.deleteVertexArray(vao);
    gl.deleteProgram(prog);
  };
}
