// Lighting Spherical Harmonics (Unity ShadeSH9 L2 layout), Look Presets, Default Shader State & Camera Keyframes
import * as THREE from 'three';

/**
 * Helper to build physically coherent Unity L2 Spherical Harmonics (`unity_SHAr/g/b`, `unity_SHBr/g/b`, `unity_SHC`)
 * from sky zenith, horizon, ground bounce, and a soft directional ambient lobe.
 */
function buildSH9({ sky, ground, keyDir, keyFill }) {
  const [sx, sy, sz] = sky;
  const [gx, gy, gz] = ground;
  const [kx, ky, kz] = keyFill;
  const len = Math.hypot(keyDir[0], keyDir[1], keyDir[2]) || 1;
  const dx = keyDir[0] / len, dy = keyDir[1] / len, dz = keyDir[2] / len;

  // Constant L0 (w lane of SHAr/g/b) + Linear L1 (xyz lanes of SHAr/g/b)
  const l0r = (sx + gx) * 0.5 + kx * 0.22;
  const l0g = (sy + gy) * 0.5 + ky * 0.22;
  const l0b = (sz + gz) * 0.5 + kz * 0.22;

  const hemiR = (sx - gx) * 0.32;
  const hemiG = (sy - gy) * 0.32;
  const hemiB = (sz - gz) * 0.32;

  return {
    shAr: new THREE.Vector4(dx * kx * 0.28, hemiR + dy * kx * 0.28, dz * kx * 0.28, l0r),
    shAg: new THREE.Vector4(dx * ky * 0.28, hemiG + dy * ky * 0.28, dz * ky * 0.28, l0g),
    shAb: new THREE.Vector4(dx * kz * 0.28, hemiB + dy * kz * 0.28, dz * kz * 0.28, l0b),
    // Subtle L2 vertical curvature for soft studio wrap
    shBr: new THREE.Vector4(0, 0, hemiR * 0.14, 0),
    shBg: new THREE.Vector4(0, 0, hemiG * 0.14, 0),
    shBb: new THREE.Vector4(0, 0, hemiB * 0.14, 0),
    shC: new THREE.Vector4(kx * 0.04, ky * 0.04, kz * 0.04, 1.0)
  };
}

export const LIGHTING_SCENES = {
  studio: {
    id: 'studio',
    azimuthDeg: 28,
    elevationDeg: 34,
    lightColor: [1.02, 0.99, 0.97],
    backdropTop: [0.135, 0.132, 0.185],
    backdropHorizon: [0.095, 0.094, 0.132],
    floorColor: [0.165, 0.162, 0.215],
    gridColor: [0.25, 0.24, 0.33],
    worldShadowTint: [0.38, 0.39, 0.46],
    sh: buildSH9({
      sky: [0.66, 0.67, 0.74],
      ground: [0.36, 0.34, 0.39],
      keyDir: [0.42, 0.56, 0.71],
      keyFill: [0.35, 0.34, 0.36]
    })
  },

  sunset: {
    id: 'sunset',
    azimuthDeg: -138,
    elevationDeg: 22,
    lightColor: [1.28, 0.76, 0.50],
    backdropTop: [0.16, 0.095, 0.165],
    backdropHorizon: [0.24, 0.125, 0.135],
    floorColor: [0.19, 0.135, 0.16],
    gridColor: [0.34, 0.21, 0.23],
    worldShadowTint: [0.34, 0.28, 0.40],
    sh: buildSH9({
      sky: [0.58, 0.44, 0.62],
      ground: [0.34, 0.22, 0.24],
      keyDir: [-0.62, 0.37, -0.69],
      keyFill: [0.62, 0.35, 0.22]
    })
  },

  neon: {
    id: 'neon',
    azimuthDeg: -42,
    elevationDeg: 28,
    lightColor: [0.92, 0.44, 1.32],
    backdropTop: [0.055, 0.06, 0.13],
    backdropHorizon: [0.09, 0.055, 0.16],
    floorColor: [0.095, 0.088, 0.155],
    gridColor: [0.24, 0.18, 0.42],
    worldShadowTint: [0.24, 0.22, 0.38],
    sh: buildSH9({
      sky: [0.28, 0.42, 0.76],
      ground: [0.42, 0.16, 0.48],
      keyDir: [-0.58, 0.47, 0.66],
      keyFill: [0.36, 0.52, 0.85]
    })
  },

  noon: {
    id: 'noon',
    azimuthDeg: 18,
    elevationDeg: 58,
    lightColor: [1.22, 1.19, 1.14],
    backdropTop: [0.14, 0.165, 0.22],
    backdropHorizon: [0.115, 0.125, 0.165],
    floorColor: [0.21, 0.215, 0.255],
    gridColor: [0.30, 0.31, 0.38],
    worldShadowTint: [0.31, 0.34, 0.42],
    sh: buildSH9({
      sky: [0.74, 0.78, 0.88],
      ground: [0.42, 0.41, 0.44],
      keyDir: [0.16, 0.85, 0.50],
      keyFill: [0.45, 0.44, 0.42]
    })
  }
};

export const DEFAULT_PARAMS = {
  // Core (lilMCR)
  occEnable: true,
  occMethod: 2,          // 0 SSAO, 1 Ray March, 2 GTAO (default), 3 Soft SSAO
  occAmount: 0.82,
  contactEnable: true,
  contactIntensity: 0.68,
  contactLength: 0.085,
  contactWarmth: 0.65,
  skinEnable: true,
  skinKind: 0,           // 0 Skin .. 8 Hair Strand (override mode: 0 uses natural per-part kind, >0 showcases chosen fabric on outfit)
  skinSpecular: 0.65,
  skinScatter: 0.52,
  skinCoat: 0.12,
  skinSheer: 0.18,
  depthRim: 0.42,
  lightTemp: 0.0,
  fixedBright: 0.0,
  gt7Tone: 0.75,

  // PCSS
  pcssEnable: true,
  pcssMode: 0,           // 0 PCSS, 1 PCF
  pcssStrength: 0.78,
  pcssLightSize: 0.075,
  pcssPenumbra: 0.72,
  pcssBlocker: 0.32,
  pcssMinBlur: 1.35,
  pcssQuality: 2,        // 0..3

  // World Shadow
  wsEnable: true,
  wsStrength: 0.52,
  wsSoftness: 2.4,
  wsTintWarm: 0.38,
  wsRes: 1024,

  // Sheer Hair
  shEnable: true,
  shOpacity: 0.42,
  shAngleFade: true,
  shFadeEnd: 46,
  shFakeShadow: true,
  shShadowOffset: 2.4,   // mm

  // Contact Indent (Skin Press)
  indEnable: true,
  indShape: 0,           // 0 Finger (6mm), 1 Palm capsule, 2 Wide sphere
  indDepth: 14.0,        // mm
  indSoftness: 18.0,     // mm
  indBulge: 0.42,
  indBlush: 0.68,
  indBlushMode: 0,       // 0 Soft blush, 1 Multiply, 2 Warm scatter
  indProxShadow: 0.42
};

export const LOOK_PRESETS = {
  balanced: { ...DEFAULT_PARAMS },

  porcelain: {
    ...DEFAULT_PARAMS,
    occMethod: 3,        // Soft SSAO
    occAmount: 0.72,
    skinEnable: true,
    skinKind: 0,
    skinSpecular: 0.92,
    skinScatter: 0.78,
    skinCoat: 0.48,
    depthRim: 0.56,
    pcssLightSize: 0.095,
    pcssPenumbra: 0.88,
    gt7Tone: 0.85
  },

  nylon: {
    ...DEFAULT_PARAMS,
    occMethod: 2,
    occAmount: 0.88,
    skinEnable: true,
    skinKind: 3,         // Stocking / Sheer showcase on cloth & legs
    skinSpecular: 0.84,
    skinSheer: 0.78,
    skinCoat: 0.22,
    depthRim: 0.52,
    gt7Tone: 0.80
  },

  warmPcss: {
    ...DEFAULT_PARAMS,
    occMethod: 2,
    occAmount: 0.76,
    contactWarmth: 0.92,
    lightTemp: 0.26,
    pcssEnable: true,
    pcssMode: 0,
    pcssStrength: 0.86,
    pcssLightSize: 0.115,
    pcssPenumbra: 1.0,
    pcssBlocker: 0.42,
    wsStrength: 0.62,
    wsSoftness: 3.2
  },

  crispCel: {
    ...DEFAULT_PARAMS,
    occMethod: 0,
    occAmount: 0.52,
    contactIntensity: 0.78,
    contactLength: 0.055,
    skinSpecular: 0.35,
    skinCoat: 0.0,
    depthRim: 0.68,
    pcssMode: 0,
    pcssLightSize: 0.022,
    pcssMinBlur: 0.8,
    pcssPenumbra: 0.45,
    wsSoftness: 0.9
  }
};

/**
 * Computes responsive camera position & OrbitControls target for each of the 5 Scrollytelling chapters,
 * scaled to the active avatar's real bounding height and head position.
 */
export function getChapterCameraPose(chapterId, metrics) {
  const h = Math.max(metrics?.size?.y || 1.52, 0.5);
  const cx = metrics?.center?.x || 0;
  const cz = metrics?.center?.z || 0;
  const floorY = metrics?.box?.min?.y || 0;
  const head = metrics?.headPos || new THREE.Vector3(cx, floorY + h * 0.84, cz);

  switch (chapterId) {
    case 'pcss':
      // Bust & shoulders framing where hair-tip shadows harden near the cheek and soften onto shoulders
      return {
        target: new THREE.Vector3(head.x, head.y - h * 0.09, head.z),
        position: new THREE.Vector3(head.x + h * 0.18, head.y - h * 0.02, head.z + h * 0.68),
        fov: 30
      };

    case 'world':
      // Full-body three-quarter view revealing grounded silhouette across the studio floor and curved wall
      return {
        target: new THREE.Vector3(cx, floorY + h * 0.46, cz - h * 0.06),
        position: new THREE.Vector3(cx + h * 0.62, floorY + h * 0.68, cz + h * 1.48),
        fov: 35
      };

    case 'sheer':
      // Intimate eye & bangs portrait close-up showing 5-pass stencil eye reveal and fake hair strand shadow
      return {
        target: new THREE.Vector3(head.x, head.y + h * 0.005, head.z),
        position: new THREE.Vector3(head.x + h * 0.05, head.y + h * 0.02, head.z + h * 0.43),
        fov: 27
      };

    case 'indent':
      // Cheek & shoulder tactile close-up ready for direct left-click skin pressing
      return {
        target: new THREE.Vector3(head.x - h * 0.015, head.y - h * 0.035, head.z),
        position: new THREE.Vector3(head.x - h * 0.11, head.y - h * 0.01, head.z + h * 0.48),
        fov: 28
      };

    case 'core':
    default:
      // Hero three-quarter framing giving breathing room above hairband & HUD while showcasing face, outfit & legs
      return {
        target: new THREE.Vector3(cx, floorY + h * 0.53, cz),
        position: new THREE.Vector3(cx + h * 0.20, floorY + h * 0.61, cz + h * 1.44),
        fov: 32
      };
  }
}
