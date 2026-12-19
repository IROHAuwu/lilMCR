// Lighting Spherical Harmonics (Unity ShadeSH9 L2 layout), Look Presets, Default Shader State & Camera Keyframes
import * as THREE from 'three';

function buildSH9({ sky, ground, keyDir, keyFill }) {
  const [sx, sy, sz] = sky;
  const [gx, gy, gz] = ground;
  const [kx, ky, kz] = keyFill;
  const len = Math.hypot(keyDir[0], keyDir[1], keyDir[2]) || 1;
  const dx = keyDir[0] / len, dy = keyDir[1] / len, dz = keyDir[2] / len;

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
  // Core (lilMCR — Soft SSAO + Contact Shadow + Depth Rim + Skin/Fabric + GT7)
  occEnable: true,
  occAmount: 1.0,        // 0 .. 2.0
  occRadius: 0.024,      // Soft SSAO Radius (m)
  contactEnable: true,
  contactIntensity: 0.65,
  contactLength: 0.065,
  contactWarmth: 0.65,
  skinEnable: true,
  skinKind: 0,           // 0..8
  skinSpecular: 0.65,
  skinScatter: 0.52,
  skinCoat: 0.12,
  skinSheer: 0.18,
  depthRim: 0.85,        // Depth Rim Intensity (0 .. 2.5)
  lightTemp: 0.0,
  fixedBright: 0.0,
  gt7Tone: 0.75,

  // PCSS
  pcssEnable: true,
  pcssMode: 0,
  pcssStrength: 0.78,
  pcssLightSize: 0.075,
  pcssPenumbra: 0.72,
  pcssBlocker: 0.32,
  pcssMinBlur: 1.35,
  pcssQuality: 2,

  // World Shadow
  wsEnable: true,
  wsStrength: 0.55,
  wsSoftness: 2.4,
  wsTintWarm: 0.38,
  wsRes: 1024,

  // Sheer Hair (no side-angle fade per user spec)
  shEnable: true,
  shOpacity: 0.42,
  shFakeShadow: true,
  shShadowOffset: 2.6,   // mm

  // Contact Indent (Skin Press)
  indEnable: true,
  indShape: 0,           // 0 Finger, 1 Palm, 2 Wide sphere
  indDepth: 14.0,        // mm
  indSoftness: 18.0,     // mm
  indBulge: 0.42,
  indBlush: 0.68,
  indBlushMode: 0,
  indProxShadow: 0.42
};

export const LOOK_PRESETS = {
  balanced: { ...DEFAULT_PARAMS },

  porcelain: {
    ...DEFAULT_PARAMS,
    occAmount: 0.90,
    skinEnable: true,
    skinKind: 0,
    skinSpecular: 0.95,
    skinScatter: 0.80,
    skinCoat: 0.48,
    depthRim: 1.15,
    pcssLightSize: 0.095,
    pcssPenumbra: 0.88,
    gt7Tone: 0.85
  },

  nylon: {
    ...DEFAULT_PARAMS,
    occAmount: 1.15,
    skinEnable: true,
    skinKind: 3,
    skinSpecular: 0.85,
    skinSheer: 0.78,
    skinCoat: 0.22,
    depthRim: 1.05,
    gt7Tone: 0.80
  },

  warmPcss: {
    ...DEFAULT_PARAMS,
    occAmount: 0.95,
    contactWarmth: 0.92,
    lightTemp: 0.24,
    pcssEnable: true,
    pcssStrength: 0.86,
    pcssLightSize: 0.115,
    pcssPenumbra: 1.0,
    wsStrength: 0.65,
    wsSoftness: 3.2
  },

  crispCel: {
    ...DEFAULT_PARAMS,
    occAmount: 0.65,
    contactIntensity: 0.78,
    skinSpecular: 0.35,
    skinCoat: 0.0,
    depthRim: 1.35,
    pcssLightSize: 0.022,
    pcssMinBlur: 0.8,
    pcssPenumbra: 0.45,
    wsSoftness: 0.9
  }
};

export function getChapterCameraPose(chapterId, metrics) {
  const h = Math.max(metrics?.size?.y || 1.52, 0.5);
  const cx = metrics?.center?.x || 0;
  const cz = metrics?.center?.z || 0;
  const floorY = metrics?.box?.min?.y || 0;
  const head = metrics?.headPos || new THREE.Vector3(cx, floorY + h * 0.84, cz);

  switch (chapterId) {
    case 'pcss':
      return {
        target: new THREE.Vector3(head.x, head.y - h * 0.09, head.z),
        position: new THREE.Vector3(head.x + h * 0.18, head.y - h * 0.02, head.z + h * 0.72),
        fov: 30
      };

    case 'world':
      return {
        target: new THREE.Vector3(cx, floorY + h * 0.46, cz - h * 0.06),
        position: new THREE.Vector3(cx + h * 0.62, floorY + h * 0.68, cz + h * 1.52),
        fov: 35
      };

    case 'sheer':
      return {
        target: new THREE.Vector3(head.x, head.y + h * 0.005, head.z),
        position: new THREE.Vector3(head.x + h * 0.05, head.y + h * 0.02, head.z + h * 0.45),
        fov: 27
      };

    case 'indent':
      return {
        target: new THREE.Vector3(head.x - h * 0.015, head.y - h * 0.035, head.z),
        position: new THREE.Vector3(head.x - h * 0.11, head.y - h * 0.01, head.z + h * 0.50),
        fov: 28
      };

    case 'core':
    default:
      return {
        target: new THREE.Vector3(cx, floorY + h * 0.53, cz),
        position: new THREE.Vector3(cx + h * 0.18, floorY + h * 0.61, cz + h * 1.46),
        fov: 32
      };
  }
}
