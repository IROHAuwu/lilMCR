// Lightweight Pure WebGL2 Aerial Top-Down Stratified Basalt Terrain
// Zero external dependencies (no Three.js / FBX download on homepage open).
// Features:
// - Wide aerial-oblique 3D terrain grid filling 100% of the hero frame
// - Organic domain-warped geological strata ledges (terraced basalt shelves + crevice AO)
// - Exact cursor ray-plane projection so the hovering 3D moonlight follows the mouse directly
// - Dark, mysterious low-key exposure with raymarched shelf self-shadows & rim glints
// - Auto-pauses when scrolled offscreen, tab hidden, or #lab is open (0% wasted GPU)

const VERT_SRC = /* glsl */ `#version 300 es
precision highp float;

in vec2 aPos;

uniform mat4 uViewProj;
uniform float uTime;
uniform vec2 uTerrainScale;

out vec3 vWorldPos;
out vec2 vGridUv;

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

const mat2 OCT_ROT = mat2(0.80, -0.60, 0.60, 0.80);

float fbmBase(vec2 xz) {
  vec2 p = xz * 0.14 + vec2(0.0, -uTime * 0.005);
  vec2 w = vec2(
    vnoise(p * 1.1 + vec2(2.3, 7.1)),
    vnoise(p * 1.1 + vec2(8.7, 1.9))
  );
  p += (w - 0.5) * 1.25;

  float sum = 0.0;
  float amp = 0.62;
  for (int i = 0; i < 4; i++) {
    sum += vnoise(p) * amp;
    p = OCT_ROT * p * 2.02 + vec2(3.4, -2.1);
    amp *= 0.48;
  }
  return sum;
}

float strataHeight(vec2 xz) {
  float b = fbmBase(xz);
  // Wide diagonal canyon sweeping toward the far horizon for cinematic oblique depth
  float canyon = smoothstep(0.0, 11.5, abs((xz.x + 1.2) * 0.78 + sin(xz.y * 0.16) * 2.8));
  float backLift = smoothstep(6.0, -18.0, xz.y) * 1.15;
  float macro = b * 2.75 + canyon * 0.65 + backLift - 1.65;

  // Soft-stepped vertex terracing (crisp carved strata shelves refined in fragment shader)
  float scale = 3.25;
  float layers = macro * scale;
  float idx = floor(layers);
  float f = fract(layers);
  float stepped = idx + smoothstep(0.50, 0.90, f);
  return stepped / scale;
}

void main() {
  vec2 xz = aPos * uTerrainScale + vec2(0.0, -3.5);
  float h = strataHeight(xz);
  vec3 worldPos = vec3(xz.x, h, xz.y);

  vWorldPos = worldPos;
  vGridUv = aPos * 0.5 + 0.5;
  gl_Position = uViewProj * vec4(worldPos, 1.0);
}
`;

const FRAG_SRC = /* glsl */ `#version 300 es
precision highp float;

in vec3 vWorldPos;
in vec2 vGridUv;

uniform vec3 uCamPos;
uniform vec3 uLightPos;
uniform vec3 uLightTarget;
uniform float uTime;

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

const mat2 OCT_ROT = mat2(0.80, -0.60, 0.60, 0.80);

float fbmBase(vec2 xz) {
  vec2 p = xz * 0.14 + vec2(0.0, -uTime * 0.005);
  vec2 w = vec2(
    vnoise(p * 1.1 + vec2(2.3, 7.1)),
    vnoise(p * 1.1 + vec2(8.7, 1.9))
  );
  p += (w - 0.5) * 1.25;

  float sum = 0.0;
  float amp = 0.62;
  for (int i = 0; i < 4; i++) {
    sum += vnoise(p) * amp;
    p = OCT_ROT * p * 2.02 + vec2(3.4, -2.1);
    amp *= 0.48;
  }
  return sum;
}

// Detailed geological strata heightfield (layered flat slate shelves + crisp carved risers)
float strataHeightFull(vec2 xz, out float outFrac, out float outLayerIdx) {
  float b = fbmBase(xz);
  float canyon = smoothstep(0.0, 11.5, abs((xz.x + 1.2) * 0.78 + sin(xz.y * 0.16) * 2.8));
  float backLift = smoothstep(6.0, -18.0, xz.y) * 1.15;
  // Fine irregular edge fracture wobble so contour lines feel like real volcanic rock strata
  float wobble = (vnoise(xz * 1.05 + vec2(0.0, -uTime * 0.005 * 7.5)) - 0.5) * 0.058;
  float macro = b * 2.75 + canyon * 0.65 + backLift - 1.65 + wobble;

  float scale = 3.25;
  float layers = macro * scale;
  outLayerIdx = floor(layers);
  outFrac = fract(layers);
  float stepped = outLayerIdx + smoothstep(0.52, 0.89, outFrac);
  return stepped / scale;
}

float strataHeightFast(vec2 xz) {
  float pScale = 0.14;
  vec2 p = xz * pScale + vec2(0.0, -uTime * 0.005);
  vec2 w = vec2(
    vnoise(p * 1.1 + vec2(2.3, 7.1)),
    vnoise(p * 1.1 + vec2(8.7, 1.9))
  );
  p += (w - 0.5) * 1.25;

  float sum = 0.0;
  float amp = 0.62;
  for (int i = 0; i < 3; i++) {
    sum += vnoise(p) * amp;
    p = OCT_ROT * p * 2.02 + vec2(3.4, -2.1);
    amp *= 0.48;
  }
  float canyon = smoothstep(0.0, 11.5, abs((xz.x + 1.2) * 0.78 + sin(xz.y * 0.16) * 2.8));
  float backLift = smoothstep(6.0, -18.0, xz.y) * 1.15;
  float macro = sum * 2.75 + canyon * 0.65 + backLift - 1.65;
  float scale = 3.25;
  float layers = macro * scale;
  return (floor(layers) + smoothstep(0.52, 0.89, fract(layers))) / scale;
}

// Fine volcanic basalt mineral grain perturbation
float mineralGrain(vec2 xz) {
  vec2 mp = xz * 2.35 + vec2(0.0, -uTime * 0.005 * 16.8);
  return vnoise(mp) * 0.55 + vnoise(mp * 3.8) * 0.30 + vnoise(mp * 9.2) * 0.15;
}

// Raymarched self-shadowing across stacked basalt ledges toward the mouse moonlight source
float calcStrataShadow(vec3 ro, vec3 lp) {
  vec3 toL = lp - ro;
  float maxD = length(toL);
  vec3 rd = toL / max(maxD, 0.001);
  float shadow = 1.0;
  float t = 0.16;
  for (int i = 0; i < 6; i++) {
    vec3 p = ro + rd * t;
    float th = strataHeightFast(p.xz);
    float diff = p.y - th;
    shadow = min(shadow, clamp(diff * 2.65 + 0.03, 0.0, 1.0));
    t += 0.28 + float(i) * 0.19;
    if (t >= maxD || shadow <= 0.01) break;
  }
  return smoothstep(0.0, 1.0, shadow);
}

// Interleaved Gradient Noise for banding-free deep midnight gradients
float ign(vec2 fragCoord) {
  return fract(52.9829189 * fract(dot(fragCoord, vec2(0.06711056, 0.00583715))));
}

void main() {
  vec2 xz = vWorldPos.xz;
  float eps = 0.055;
  float fracC, layerC, tmpF, tmpL;
  float hc = strataHeightFull(xz, fracC, layerC);
  float hx = strataHeightFull(xz + vec2(eps, 0.0), tmpF, tmpL);
  float hz = strataHeightFull(xz + vec2(0.0, eps), tmpF, tmpL);

  // Fine mineral grain normal
  float me = 0.035;
  float g0 = mineralGrain(xz);
  float gx = mineralGrain(xz + vec2(me, 0.0)) - g0;
  float gz = mineralGrain(xz + vec2(0.0, me)) - g0;

  vec3 N = normalize(vec3((hc - hx) - gx * 0.042, eps, (hc - hz) - gz * 0.042));
  vec3 V = normalize(uCamPos - vWorldPos);

  // Dramatic carved strata occlusion: deep shadow tucked under each riser lip
  float seamAO = mix(0.20, 1.0, smoothstep(0.46, 0.72, fracC));
  float riserLip = smoothstep(0.80, 0.94, fracC) * (1.0 - smoothstep(0.95, 1.0, fracC));
  float shelfVar = 0.80 + 0.20 * hash21(vec2(layerC, 17.3));
  float elevationAO = smoothstep(-1.15, 1.35, hc);
  float ao = clamp((0.20 + 0.62 * elevationAO) * mix(0.55, 1.0, seamAO), 0.08, 1.0);

  // Deep matte obsidian-basalt albedo (low saturation slate charcoal)
  vec3 baseDark = vec3(0.015, 0.016, 0.026);
  vec3 baseMid  = vec3(0.040, 0.043, 0.068);
  vec3 albedo = mix(baseDark, baseMid, g0 * 0.52 + elevationAO * 0.30) * shelfVar;

  // 1. Ultra-dim nocturnal ambient (keeps the overall scene dark & mysterious!)
  vec3 moonDir = normalize(vec3(0.42, 0.45, -0.78));
  float moonNdl = clamp(dot(N, moonDir), 0.0, 1.0);
  vec3 moonCol = vec3(0.28, 0.27, 0.56);
  vec3 col = albedo * vec3(0.065, 0.072, 0.14) * ao;
  col += albedo * moonCol * moonNdl * 0.18 * ao;
  // Whisper-faint moonlight rim on distant unlit strata lips so mysterious texture reads everywhere
  col += moonCol * riserLip * 0.0085 * (0.3 + 0.7 * elevationAO);

  // 2. Focused Mouse 3D Moonlight Lantern + Real-Time Self-Shadows
  vec3 toLight = uLightPos - vWorldPos;
  float dist = length(toLight);
  vec3 L = toLight / max(dist, 0.001);
  vec3 H = normalize(L + V);

  // Focused mysterious pool around cursor rather than flooding the whole terrain
  float radial = exp(-dist * dist * 0.046);
  float falloff = 1.0 / (1.0 + dist * dist * 0.075);
  vec3 spotAxis = normalize(uLightTarget - uLightPos);
  float cone = smoothstep(0.18, 0.88, dot(-L, spotAxis));
  float lightGain = falloff * (0.25 + 0.75 * cone) * (0.18 + 0.82 * radial);

  float wrapNdl = clamp((dot(N, L) + 0.12) / 1.12, 0.0, 1.0);
  float spec = pow(clamp(dot(N, H), 0.0, 1.0), 34.0);
  float lipSpec = riserLip * (0.38 + 0.62 * wrapNdl);
  float sh = calcStrataShadow(vWorldPos, uLightPos);

  // Desaturated official lilMCR blue-purple moonlight
  vec3 tintViolet = vec3(0.46, 0.43, 0.92);
  vec3 tintIce    = vec3(0.70, 0.68, 0.98);

  vec3 lit = vec3(0.0);
  lit += albedo * tintViolet * wrapNdl * (0.04 + 2.9 * sh) * ao * 3.4;
  lit += tintIce * spec * (0.04 + 0.56 * sh) * (0.4 + 0.6 * elevationAO) * 0.20;
  // Crisp thin moonlight edge catching each carved rock stratum lip under the cursor
  lit += tintIce * lipSpec * (0.08 + 0.92 * sh) * 0.115;
  col += lit * lightGain * 1.48;

  // Faint moody blue-purple atmospheric mist halo tightly around cursor light
  col += vec3(0.022, 0.020, 0.062) * exp(-dist * dist * 0.075) * 0.55;

  // 3. Midnight distance fog blending seamlessly into #090a10
  float camDist = length(uCamPos - vWorldPos);
  float fogAmt = 1.0 - exp(-camDist * camDist * 0.00145);
  vec3 fogColor = vec3(0.00048, 0.00058, 0.00160);
  col = mix(col, fogColor, clamp(fogAmt, 0.0, 1.0));

  // Soft outer fade on top/bottom/sides to prevent any hard mesh silhouette
  float edgeFade = smoothstep(0.0, 0.10, vGridUv.x)
                 * smoothstep(1.0, 0.90, vGridUv.x)
                 * smoothstep(0.0, 0.12, vGridUv.y)
                 * smoothstep(1.0, 0.85, vGridUv.y);
  col = mix(fogColor, col, edgeFade);

  // Dark mysterious filmic curve (prevents bright washouts)
  col = col / (col + vec3(0.78));
  col = pow(max(col, 0.0), vec3(1.0 / 2.2));

  // Anti-banding IGN dither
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

// Intersect cursor NDC ray directly with horizontal plane y = planeY so light tracks mouse precisely
function projectNdcToPlane(ndcX, ndcY, fovRad, aspect, eye, target, planeY) {
  let fx = target[0] - eye[0];
  let fy = target[1] - eye[1];
  let fz = target[2] - eye[2];
  let fl = Math.hypot(fx, fy, fz) || 1;
  fx /= fl; fy /= fl; fz /= fl;

  // right = normalize(forward x (0, 1, 0)) = (-fz, 0, fx)
  let rx = -fz;
  let ry = 0;
  let rz = fx;
  let rl = Math.hypot(rx, ry, rz) || 1;
  rx /= rl; rz /= rl;

  // camUp = right x forward
  const ux = ry * fz - rz * fy;
  const uy = rz * fx - rx * fz;
  const uz = rx * fy - ry * fx;

  const tanHalf = Math.tan(fovRad * 0.5);
  const px = ndcX * aspect * tanHalf;
  const py = ndcY * tanHalf;

  let dx = fx + rx * px + ux * py;
  let dy = fy + ry * px + uy * py;
  let dz = fz + rz * px + uz * py;
  const dl = Math.hypot(dx, dy, dz) || 1;
  dx /= dl; dy /= dl; dz /= dl;

  if (dy >= -0.04) {
    return [eye[0] + dx * 22.0, planeY, eye[2] + dz * 22.0];
  }
  const t = Math.min(34.0, Math.max(2.0, (planeY - eye[1]) / dy));
  return [eye[0] + dx * t, planeY, eye[2] + dz * t];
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

  // Expansive dense aerial grid filling the entire hero screen edge-to-edge
  const isNarrow = window.innerWidth < 760;
  const segX = isNarrow ? 96 : 168;
  const segY = isNarrow ? 76 : 128;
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

  let targetNdcX = 0.25;
  let targetNdcY = 0.10;
  let curNdcX = 0.25;
  let curNdcY = 0.10;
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
  const fovRad = (42 * Math.PI) / 180;

  const drawFrame = (now) => {
    const dt = Math.min(0.05, Math.max(0.001, (now - lastFrame) * 0.001));
    lastFrame = now;
    const elapsed = (now - startAt) * 0.001;

    const idleLong = userMovedPointer && (now - lastPointerMoveAt > 6500);
    if (!reducedMotion && (!userMovedPointer || idleLong)) {
      targetNdcX = Math.sin(elapsed * 0.22) * 0.52;
      targetNdcY = Math.cos(elapsed * 0.17) * 0.36;
    }

    const smooth = 1.0 - Math.exp(-dt * (userMovedPointer && !idleLong ? 8.0 : 1.5));
    curNdcX += (targetNdcX - curNdcX) * smooth;
    curNdcY += (targetNdcY - curNdcY) * smooth;

  // Diagonal panoramic 3/4 oblique camera (~24° pitch) sweeping across vast layered basalt land
  const camPos = [-1.55 + curNdcX * 1.15, 5.75 + curNdcY * 0.28, 10.8];
  const camTarget = [0.65 + curNdcX * 0.42, -0.35, -3.4];
  const aspect = width / Math.max(1, height);
  const vpMat = mulMat4(
    perspectiveMat4(fovRad, aspect, 0.2, 70.0),
    lookAtMat4(camPos, camTarget, [0, 1, 0])
  );

  // Exact ray-plane hit so the light pool glides directly under the mouse cursor across the vista
  const hit = projectNdcToPlane(curNdcX, curNdcY, fovRad, aspect, camPos, camTarget, 0.0);
  const lightPos = [hit[0] + curNdcX * 0.65 - 0.5, 2.35, hit[2] + 0.85];
  const lightTarget = [hit[0], -0.45, hit[2]];

  gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
  gl.useProgram(prog);
  gl.bindVertexArray(vao);

  gl.uniformMatrix4fv(uViewProj, false, vpMat);
  gl.uniform1f(uTime, reducedMotion ? 0.0 : elapsed);
  gl.uniform2f(uTerrainScale, 28.0, 26.0);
    gl.uniform3f(uCamPos, camPos[0], camPos[1], camPos[2]);
    gl.uniform3f(uLightPos, lightPos[0], lightPos[1], lightPos[2]);
    gl.uniform3f(uLightTarget, lightTarget[0], lightTarget[1], lightTarget[2]);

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
