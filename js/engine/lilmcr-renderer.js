// lilMCR WebGL2 Real-Time Multi-Pass Rendering Engine
// Orchestrates:
// 1. Camera Depth Prepass FBO (Float32 depth for GTAO / Ray March / SSAO / Soft SSAO / Contact Shadow / Depth Rim / World Shadow)
// 2. PCSS Dedicated Spot Shadow FBO (Float32 depth + 64-tap Vogel Blocker Search & Dual-Tone Penumbra)
// 3. World Shadow Orthographic Capture FBO + Stencil-Excluded Floor/Wall Receiver Pass (Stencil Bit 128)
// 4. 5-Stage Hardware Stencil Sheer Hair Pipeline (Face 200 -> Mask 24+L -> FakeShadow 72 -> Opaque !24 -> HairDepth -> Sheer Copies)
// 5. Interactive Contact Indent (C2 Skin Press + Bulge + Pressure Blush + Autonomous Cheek Demo + Pinning)
// 6. Hardware gl.scissor Split-Screen (Vanilla lilToon vs lilMCR Full Stack) & 60 FPS Auto-Governor
// 7. Unity-Chan FBX + WAIT00 Animation Loader & Local Client-Side .vrm / .glb Avatar Loader

import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { FBXLoader } from 'three/addons/loaders/FBXLoader.js';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

import {
  ensureGeometryTangents,
  bakeUnifiedSmoothNormalsUV6,
  bakeHeadForwardAttribute,
  classifyAvatarSlot,
  splitMultiMaterialMeshes,
  analyzeAvatarStructure,
  extractEyeBandProxyIfNeeded
} from './geometry-prep.js';
import { LIGHTING_SCENES, DEFAULT_PARAMS, getChapterCameraPose } from './sh-presets.js';
import {
  DEPTH_CASTER_VERT,
  DEPTH_CASTER_FRAG,
  OUTLINE_VERT,
  OUTLINE_FRAG,
  HAIR_MASK_VERT,
  HAIR_MASK_FRAG,
  HAIR_DEPTH_VERT,
  HAIR_DEPTH_FRAG,
  HAIR_FAKE_SHADOW_VERT,
  HAIR_FAKE_SHADOW_FRAG,
  STUDIO_BACKDROP_VERT,
  STUDIO_BACKDROP_FRAG,
  WORLD_SHADOW_VERT,
  WORLD_SHADOW_FRAG
} from '../shaders/studio-glsl.js';
import { LILMCR_MAIN_VERT, LILMCR_MAIN_FRAG } from '../shaders/lilmcr-glsl.js';

const LAYER_MAIN = 0;
const LAYER_AVATAR_DEPTH = 1;
const LAYER_STUDIO_DEPTH = 2;

const STENCIL_WORLD_SHADOW = 128;
const STENCIL_FACE = 64;
const STENCIL_SHADED = 32;
const STENCIL_SEE = 16;
const STENCIL_MARKER = 8;

const SHADOW_BIAS_MAT = new THREE.Matrix4().set(
  0.5, 0.0, 0.0, 0.5,
  0.0, 0.5, 0.0, 0.5,
  0.0, 0.0, 0.5, 0.5,
  0.0, 0.0, 0.0, 1.0
);
const LIGHT_SCALE_MAT = new THREE.Matrix4().makeScale(0.5, 0.5, 0.5);

function srgbToLinearVec3(r, g, b) {
  const c = new THREE.Color().setRGB(r, g, b, THREE.SRGBColorSpace);
  return new THREE.Vector3(c.r, c.g, c.b);
}

function createSolidTexture(r, g, b, a = 255, srgb = false) {
  const data = new Uint8Array([r, g, b, a]);
  const tex = new THREE.DataTexture(data, 1, 1, THREE.RGBAFormat);
  tex.colorSpace = srgb ? THREE.SRGBColorSpace : THREE.NoColorSpace;
  tex.needsUpdate = true;
  return tex;
}

/**
 * Builds the seamless curved studio cyclorama mesh (floor + sweeping cove + vertical backdrop).
 */
function buildCycloramaGeometry() {
  const width = 9.0;
  const segX = 28;
  const profile = [];

  // Front floor edge -> cove start
  const zFront = 3.6;
  const zCoveStart = -0.95;
  const floorSteps = 14;
  for (let i = 0; i <= floorSteps; i++) {
    const t = i / floorSteps;
    profile.push([zFront + (zCoveStart - zFront) * t, 0.0]);
  }
  // Quarter-circle studio cove radius = 1.15m
  const coveR = 1.15;
  const coveSteps = 12;
  for (let i = 1; i <= coveSteps; i++) {
    const ang = (i / coveSteps) * (Math.PI * 0.5);
    const z = zCoveStart - Math.sin(ang) * coveR;
    const y = coveR - Math.cos(ang) * coveR;
    profile.push([z, y]);
  }
  // Vertical back wall up to 4.2m
  const zBack = zCoveStart - coveR;
  const wallSteps = 8;
  for (let i = 1; i <= wallSteps; i++) {
    const t = i / wallSteps;
    profile.push([zBack, coveR + (4.2 - coveR) * t]);
  }

  const rows = profile.length;
  const cols = segX + 1;
  const positions = new Float32Array(rows * cols * 3);
  const uvs = new Float32Array(rows * cols * 2);
  const indices = [];

  for (let r = 0; r < rows; r++) {
    const [pz, py] = profile[r];
    for (let c = 0; c < cols; c++) {
      const u = c / segX;
      const px = (u - 0.5) * width;
      const idx = r * cols + c;
      positions[idx * 3 + 0] = px;
      positions[idx * 3 + 1] = py;
      positions[idx * 3 + 2] = pz;
      uvs[idx * 2 + 0] = u;
      uvs[idx * 2 + 1] = r / (rows - 1);
    }
  }

  for (let r = 0; r < rows - 1; r++) {
    for (let c = 0; c < segX; c++) {
      const a = r * cols + c;
      const b = a + 1;
      const d = (r + 1) * cols + c;
      const e = d + 1;
      indices.push(a, b, d, b, e, d);
    }
  }

  const geom = new THREE.BufferGeometry();
  geom.setAttribute('position', new THREE.BufferAttribute(positions, 3));
  geom.setAttribute('uv', new THREE.BufferAttribute(uvs, 2));
  geom.setIndex(indices);
  geom.computeVertexNormals();
  return geom;
}

export class LilMCRLabRenderer {
  constructor({ canvas, onFpsUpdate, onLoadState, onQualityAutoStep }) {
    this.canvas = canvas;
    this.onFpsUpdate = onFpsUpdate;
    this.onLoadState = onLoadState;
    this.onQualityAutoStep = onQualityAutoStep;

    this.renderer = new THREE.WebGLRenderer({
      canvas,
      antialias: true,
      alpha: false,
      stencil: true,
      powerPreference: 'high-performance'
    });
    this.renderer.autoClear = false;
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    window.__mcrShaderErrors = [];
    this.renderer.debug.onShaderError = (gl, program, vs, fs) => {
      const msg = {
        vs: gl.getShaderInfoLog(vs),
        fs: gl.getShaderInfoLog(fs),
        prog: gl.getProgramInfoLog(program)
      };
      window.__mcrShaderErrors.push(msg);
      console.error('WebGL2 Shader Error:', msg);
    };

    this.scene = new THREE.Scene();
    this.camera = new THREE.PerspectiveCamera(32, 16 / 9, 0.04, 30.0);
    this.camera.position.set(0.32, 1.05, 1.65);
    this.camera.layers.set(LAYER_MAIN);

    this.controls = new OrbitControls(this.camera, canvas);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.085;
    this.controls.target.set(0, 0.96, 0);
    this.controls.minDistance = 0.24;
    this.controls.maxDistance = 4.5;
    this.controls.maxPolarAngle = Math.PI * 0.515;
    this.controls.minPolarAngle = Math.PI * 0.08;
    this.controls.panSpeed = 0.65;

    // Dedicated depth & shadow cameras
    this.depthPrepassCam = new THREE.PerspectiveCamera();
    this.depthPrepassCam.layers.disableAll();
    this.depthPrepassCam.layers.enable(LAYER_AVATAR_DEPTH);
    this.depthPrepassCam.layers.enable(LAYER_STUDIO_DEPTH);

    this.pcssCam = new THREE.PerspectiveCamera(35, 1.0, 0.15, 6.0);
    this.pcssCam.layers.set(LAYER_AVATAR_DEPTH);

    this.wsCam = new THREE.OrthographicCamera(-1.5, 1.5, 1.5, -1.5, 0.02, 8.0);
    this.wsCam.layers.set(LAYER_AVATAR_DEPTH);

    // State
    this.params = { ...DEFAULT_PARAMS };
    this.envId = 'studio';
    this.sunAzimuthDeg = LIGHTING_SCENES.studio.azimuthDeg;
    this.sunElevationDeg = LIGHTING_SCENES.studio.elevationDeg;
    this.sunDirWS = new THREE.Vector3(0.4, 0.55, 0.72).normalize();

    this.splitEnabled = true;
    this.splitRatio = 0.28;
    this.poseMode = 'idle';
    this.indentInteractiveMode = false;
    this.pinMode = false;

    // Performance governor state ('auto' | 'ultra' | 'balanced' | 'saver')
    this.perfSetting = 'auto';
    this.activeTier = 2; // 3: ultra, 2: balanced, 1: light, 0: saver
    this.emaFrameMs = 16.6;
    this.fpsAccumFrames = 0;
    this.fpsAccumTime = 0;
    this.governorCooldown = 0;

    // Camera choreography tween
    this.camTween = null;
    this.userInteractingCamera = false;
    this.controls.addEventListener('start', () => {
      this.userInteractingCamera = true;
      this.camTween = null;
    });
    this.controls.addEventListener('end', () => {
      this.userInteractingCamera = false;
    });

    // Fallback & shared textures
    this.texLoader = new THREE.TextureLoader();
    this.whiteTex = createSolidTexture(255, 255, 255, 255, true);
    this.flatNormalTex = createSolidTexture(128, 128, 255, 255, false);
    this.blueNoiseTex = createSolidTexture(128, 128, 128, 255, false);
    this.blueNoiseReady = 0.0;
    this.detailTextures = new Map(); // skinKind -> Texture

    // Shared uniform blocks updated in-place each frame
    this.indentPosRad = Array.from({ length: 8 }, () => new THREE.Vector4(0, -100, 0, 0));
    this.indentAxisSeg = Array.from({ length: 8 }, () => new THREE.Vector4(0, 1, 0, 0));
    this.pinnedContacts = []; // { localPos, localNormal, mesh }
    this.activeHoverHit = null;
    this.isPressingAvatar = false;
    this.userTouchedIndent = false;
    this.pointerNDC = new THREE.Vector2(-10, -10);
    this.pointerDirty = false;
    this.raycaster = new THREE.Raycaster();

    // Render targets
    this.camDepthRT = null;
    this.pcssShadowRT = null;
    this.wsShadowRT = null;
    this.allocateRenderTargets(true);

    // Scene collections
    this.avatarContainer = new THREE.Group();
    this.scene.add(this.avatarContainer);
    this.mixer = null;
    this.idleAction = null;
    this.blinkTargets = []; // [{ mesh, idx }]
    this.blinkTimer = 1.8;

    this.avatarMaterials = [];     // Main forward + translucent hair materials
    this.outlineMaterials = [];
    this.sheerMaskMeshes = [];     // { mesh, mat, level }
    this.sheerDepthMeshes = [];
    this.sheerFakeShadowMeshes = [];
    this.sheerTransMeshes = [];    // { mesh, mat, level }
    this.frontHairMainMats = [];   // Opaque front bangs materials (toggle stencil !24)
    this.frontHairOutlineMats = [];
    this.raycastMeshes = [];       // { mesh, box }
    this.disposableAvatarResources = [];
    this.avatarMetrics = {
      box: new THREE.Box3(new THREE.Vector3(-0.4, 0, -0.4), new THREE.Vector3(0.4, 1.52, 0.4)),
      size: new THREE.Vector3(0.8, 1.52, 0.8),
      center: new THREE.Vector3(0, 0.76, 0),
      headPos: new THREE.Vector3(0, 1.28, 0),
      headBone: null
    };
    this.currentVrm = null;

    this.buildStudioStage();
    this.buildContactGizmo();
    this.bindCanvasPointer();
    this.loadSharedDetailTextures();
    this.updateSunVector();
    this.applyLightingEnvironment('studio', false);

    this.clock = new THREE.Clock();
    this.disposed = false;
    this.rafId = 0;

    this.resizeObserver = new ResizeObserver(() => this.handleResize());
    this.resizeObserver.observe(this.canvas);
    this.handleResize();
    this.startLoop();
  }

  // ---------------------------------------------------------------------------
  // Render Targets & Studio Stage Setup
  // ---------------------------------------------------------------------------
  createDepthRT(w, h) {
    const depthTexture = new THREE.DepthTexture(w, h, THREE.FloatType);
    depthTexture.minFilter = THREE.NearestFilter;
    depthTexture.magFilter = THREE.NearestFilter;
    depthTexture.generateMipmaps = false;

    return new THREE.WebGLRenderTarget(w, h, {
      minFilter: THREE.NearestFilter,
      magFilter: THREE.NearestFilter,
      format: THREE.RGBAFormat,
      type: THREE.UnsignedByteType,
      depthBuffer: true,
      stencilBuffer: false,
      depthTexture
    });
  }

  allocateRenderTargets(force = false) {
    const dprCap = this.activeTier >= 3 ? 2.0 : (this.activeTier >= 2 ? 1.65 : (this.activeTier === 1 ? 1.25 : 1.0));
    const dpr = Math.min(window.devicePixelRatio || 1, dprCap);
    this.renderer.setPixelRatio(dpr);

    const cssW = Math.max(1, this.canvas.clientWidth || 800);
    const cssH = Math.max(1, this.canvas.clientHeight || 600);
    this.renderer.setSize(cssW, cssH, false);

    const bufW = Math.max(1, Math.floor(cssW * dpr));
    const bufH = Math.max(1, Math.floor(cssH * dpr));

    if (force || !this.camDepthRT || this.camDepthRT.width !== bufW || this.camDepthRT.height !== bufH) {
      if (this.camDepthRT) {
        this.camDepthRT.depthTexture?.dispose();
        this.camDepthRT.dispose();
      }
      this.camDepthRT = this.createDepthRT(bufW, bufH);
    }

    const pcssRes = this.activeTier >= 3 ? 2048 : (this.activeTier >= 2 ? 1024 : 512);
    if (force || !this.pcssShadowRT || this.pcssShadowRT.width !== pcssRes) {
      if (this.pcssShadowRT) {
        this.pcssShadowRT.depthTexture?.dispose();
        this.pcssShadowRT.dispose();
      }
      this.pcssShadowRT = this.createDepthRT(pcssRes, pcssRes);
    }

    const reqWs = Number(this.params.wsRes) || 1024;
    const wsCap = this.activeTier >= 3 ? 2048 : (this.activeTier >= 2 ? 1024 : 512);
    const wsRes = Math.min(reqWs, wsCap);
    if (force || !this.wsShadowRT || this.wsShadowRT.width !== wsRes) {
      if (this.wsShadowRT) {
        this.wsShadowRT.depthTexture?.dispose();
        this.wsShadowRT.dispose();
      }
      this.wsShadowRT = this.createDepthRT(wsRes, wsRes);
    }
  }

  handleResize() {
    const cssW = Math.max(1, this.canvas.clientWidth || 800);
    const cssH = Math.max(1, this.canvas.clientHeight || 600);
    this.camera.aspect = cssW / cssH;
    this.camera.updateProjectionMatrix();
    this.allocateRenderTargets(false);
  }

  buildStudioStage() {
    const cycGeom = buildCycloramaGeometry();

    // Main Forward Studio Cyclorama (Stencil = 0 so WorldShadow multiplies onto it!)
    this.studioMat = new THREE.ShaderMaterial({
      glslVersion: THREE.GLSL3,
      vertexShader: STUDIO_BACKDROP_VERT,
      fragmentShader: STUDIO_BACKDROP_FRAG,
      uniforms: {
        uFloorColor: { value: new THREE.Vector3(0.16, 0.16, 0.21) },
        uHorizonColor: { value: new THREE.Vector3(0.09, 0.09, 0.13) },
        uTopColor: { value: new THREE.Vector3(0.13, 0.13, 0.18) },
        uGridColor: { value: new THREE.Vector3(0.25, 0.24, 0.33) },
        uLightDirWS: { value: this.sunDirWS.clone() },
        uLightColor: { value: new THREE.Vector3(1, 1, 1) },
        uGt7Tone: { value: this.params.gt7Tone }
      },
      depthWrite: true,
      depthTest: true,
      stencilWrite: false
    });
    this.studioMesh = new THREE.Mesh(cycGeom, this.studioMat);
    this.studioMesh.layers.set(LAYER_MAIN);
    this.studioMesh.renderOrder = 0;
    this.scene.add(this.studioMesh);

    // Studio Depth Prepass Proxy (writes floor/wall depth into camDepthRT so WorldShadow reconstructs floor/wall 3D pos!)
    this.studioDepthMat = new THREE.ShaderMaterial({
      glslVersion: THREE.GLSL3,
      vertexShader: /* glsl */ `
        void main() {
          gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
        }
      `,
      fragmentShader: /* glsl */ `
        precision highp float;
        layout(location = 0) out vec4 fragColor;
        void main() { fragColor = vec4(1.0); }
      `
    });
    this.studioDepthMesh = new THREE.Mesh(cycGeom, this.studioDepthMat);
    this.studioDepthMesh.layers.set(LAYER_STUDIO_DEPTH);
    this.scene.add(this.studioDepthMesh);

    // WorldShadow Receiver Full-Screen Projection Pass (Stencil NotEqual 128, Multiplicative Blend)
    const quadGeom = new THREE.PlaneGeometry(2, 2);
    this.worldShadowMat = new THREE.ShaderMaterial({
      glslVersion: THREE.GLSL3,
      vertexShader: WORLD_SHADOW_VERT,
      fragmentShader: WORLD_SHADOW_FRAG,
      uniforms: {
        uCameraDepthTex: { value: this.camDepthRT.depthTexture },
        uWsDepthTex: { value: this.wsShadowRT.depthTexture },
        uCamProj: { value: new THREE.Matrix4() },
        uCamInvView: { value: new THREE.Matrix4() },
        uWsView: { value: new THREE.Matrix4() },
        uWsTexelStep: { value: new THREE.Vector2(1 / 1024, 1 / 1024) },
        uWsExtent: { value: 1.5 },
        uWsNear: { value: 0.02 },
        uWsFar: { value: 8.0 },
        uWsBias: { value: 0.015 },
        uWsStrength: { value: this.params.wsStrength },
        uWsSoftness: { value: this.params.wsSoftness },
        uWsTint: { value: new THREE.Vector3(0.36, 0.38, 0.45) },
        uWsEdgeFade: { value: 0.09 }
      },
      depthTest: false,
      depthWrite: false,
      transparent: true,
      blending: THREE.CustomBlending,
      blendEquation: THREE.AddEquation,
      blendSrc: THREE.DstColorFactor,
      blendDst: THREE.ZeroFactor,
      stencilWrite: true,
      stencilFunc: THREE.NotEqualStencilFunc,
      stencilRef: STENCIL_WORLD_SHADOW,
      stencilFuncMask: STENCIL_WORLD_SHADOW,
      stencilWriteMask: 0,
      stencilFail: THREE.KeepStencilOp,
      stencilZFail: THREE.KeepStencilOp,
      stencilZPass: THREE.KeepStencilOp
    });
    this.worldShadowMesh = new THREE.Mesh(quadGeom, this.worldShadowMat);
    this.worldShadowMesh.frustumCulled = false;
    this.worldShadowMesh.layers.set(LAYER_MAIN);
    this.worldShadowMesh.renderOrder = 45;
    this.scene.add(this.worldShadowMesh);
  }

  buildContactGizmo() {
    const ringGeom = new THREE.RingGeometry(0.008, 0.0105, 32);
    const ringMat = new THREE.MeshBasicMaterial({
      color: 0xf8a5c2,
      transparent: true,
      opacity: 0.72,
      side: THREE.DoubleSide,
      depthTest: false,
      depthWrite: false
    });
    this.contactRing = new THREE.Mesh(ringGeom, ringMat);
    this.contactRing.visible = false;
    this.contactRing.renderOrder = 60;
    this.contactRing.layers.set(LAYER_MAIN);
    this.scene.add(this.contactRing);
  }

  async loadTexAsync(url, srgb = false, repeat = false) {
    return new Promise((resolve) => {
      this.texLoader.load(
        url,
        (tex) => {
          tex.colorSpace = srgb ? THREE.SRGBColorSpace : THREE.NoColorSpace;
          if (repeat) {
            tex.wrapS = THREE.RepeatWrapping;
            tex.wrapT = THREE.RepeatWrapping;
          }
          resolve(tex);
        },
        undefined,
        () => resolve(null)
      );
    });
  }

  async loadSharedDetailTextures() {
    const bn = await this.loadTexAsync('assets/textures/MCR_BlueNoise.png', false, true);
    if (bn) {
      bn.minFilter = THREE.NearestFilter;
      bn.magFilter = THREE.NearestFilter;
      bn.generateMipmaps = false;
      this.blueNoiseTex = bn;
      this.blueNoiseReady = 1.0;
    }

    const detailMapFiles = [
      [0, 'MCR_SkinDetail.png'],
      [1, 'MCR_ClothDetail.png'],
      [3, 'MCR_StockingDetail.png'],
      [4, 'MCR_SilkDetail.png'],
      [5, 'MCR_KnitDetail.png'],
      [6, 'MCR_LeatherDetail.png'],
      [7, 'MCR_BrushedMetalDetail.png'],
      [8, 'MCR_HairDetail.png']
    ];

    await Promise.all(
      detailMapFiles.map(async ([kind, file]) => {
        const tex = await this.loadTexAsync(`assets/textures/${file}`, false, true);
        if (tex) {
          tex.anisotropy = 4;
          this.detailTextures.set(kind, tex);
        }
      })
    );
    this.syncAvatarUniforms();
  }

  getDetailTextureForKind(kind) {
    if (kind === 2) return this.flatNormalTex;
    return this.detailTextures.get(kind) || this.detailTextures.get(0) || this.flatNormalTex;
  }

  // ---------------------------------------------------------------------------
  // Avatar Material & Multi-Pass Stencil Construction
  // ---------------------------------------------------------------------------
  disposeCurrentAvatar() {
    this.pinnedContacts = [];
    this.activeHoverHit = null;
    this.blinkTargets = [];

    if (this.mixer) {
      this.mixer.stopAllAction();
      this.mixer = null;
      this.idleAction = null;
    }
    this.currentVrm = null;

    while (this.avatarContainer.children.length > 0) {
      this.avatarContainer.remove(this.avatarContainer.children[0]);
    }

    for (const res of this.disposableAvatarResources) {
      if (res && typeof res.dispose === 'function') {
        res.dispose();
      }
    }

    this.disposableAvatarResources = [];
    this.avatarMaterials = [];
    this.outlineMaterials = [];
    this.sheerMaskMeshes = [];
    this.sheerDepthMeshes = [];
    this.sheerFakeShadowMeshes = [];
    this.sheerTransMeshes = [];
    this.frontHairMainMats = [];
    this.frontHairOutlineMats = [];
    this.raycastMeshes = [];
  }

  spawnAuxPassMesh(srcMesh, material, layer, renderOrder, geomOverride = null) {
    const geom = geomOverride || srcMesh.geometry;
    let aux;
    if (srcMesh.isSkinnedMesh) {
      aux = new THREE.SkinnedMesh(geom, material);
      aux.bind(srcMesh.skeleton, srcMesh.bindMatrix);
      if (srcMesh.morphTargetInfluences) {
        aux.morphTargetInfluences = srcMesh.morphTargetInfluences;
        aux.morphTargetDictionary = srcMesh.morphTargetDictionary;
      }
      aux.position.copy(srcMesh.position);
      aux.quaternion.copy(srcMesh.quaternion);
      aux.scale.copy(srcMesh.scale);
      aux.frustumCulled = false;
      (srcMesh.parent || this.avatarContainer).add(aux);
    } else {
      aux = new THREE.Mesh(geom, material);
      aux.frustumCulled = false;
      srcMesh.add(aux);
    }
    aux.layers.set(layer);
    aux.renderOrder = renderOrder;
    return aux;
  }

  createBaseUniforms(cfg) {
    const env = LIGHTING_SCENES[this.envId] || LIGHTING_SCENES.studio;
    const detailKind = cfg.defaultSkinKind ?? 0;
    const detailTex = this.getDetailTextureForKind(detailKind);

    return {
      uVanillaMode: { value: 0.0 },
      uMainTex: { value: cfg.mainTex || this.whiteTex },
      uBumpMap: { value: cfg.bumpMap || this.flatNormalTex },
      uSpecMap: { value: cfg.specMap || this.whiteTex },
      uEnvMap: { value: cfg.envMap || this.whiteTex },
      uHasBump: { value: cfg.bumpMap ? 1.0 : 0.0 },
      uHasSpec: { value: cfg.specMap ? 1.0 : 0.0 },
      uHasEnv: { value: cfg.envMap ? 1.0 : 0.0 },

      uBaseColor: { value: cfg.baseColor || new THREE.Vector4(1, 1, 1, 1) },
      uOpacity: { value: cfg.opacity ?? 1.0 },
      uAlphaMode: { value: cfg.alphaMode ?? 0 },
      uCutoff: { value: cfg.cutoff ?? 0.5 },

      uShade1Color: { value: cfg.shade1 || new THREE.Vector3(0.88, 0.80, 0.82) },
      uShade2Color: { value: cfg.shade2 || new THREE.Vector3(0.74, 0.65, 0.70) },
      uShadeParams: { value: cfg.shadeParams || new THREE.Vector4(0.56, 0.14, 0.28, 0.12) },
      uRimColorPower: { value: cfg.rimColorPower || new THREE.Vector4(0.85, 0.78, 0.82, 0.28) },
      uRimParams: { value: cfg.rimParams || new THREE.Vector2(1.0, 0.15) },
      uHighColorPower: { value: cfg.highColorPower || new THREE.Vector4(0, 0, 0, 0) },
      uMatCapWeight: { value: cfg.matCapWeight ?? 0.0 },
      uIsFace: { value: cfg.isFace ?? 0.0 },

      uLightDirWS: { value: this.sunDirWS.clone() },
      uLightColor: { value: new THREE.Vector3(...env.lightColor) },
      uSHAr: { value: env.sh.shAr.clone() },
      uSHAg: { value: env.sh.shAg.clone() },
      uSHAb: { value: env.sh.shAb.clone() },
      uSHBr: { value: env.sh.shBr.clone() },
      uSHBg: { value: env.sh.shBg.clone() },
      uSHBb: { value: env.sh.shBb.clone() },
      uSHC: { value: env.sh.shC.clone() },

      uCameraDepthTex: { value: this.camDepthRT.depthTexture },
      uBlueNoiseTex: { value: this.blueNoiseTex },
      uBlueNoiseReady: { value: this.blueNoiseReady },
      uScreenSize: { value: new THREE.Vector2(this.camDepthRT.width, this.camDepthRT.height) },
      uCamProj: { value: new THREE.Matrix4() },
      uCamView: { value: new THREE.Matrix4() },

      uOccEnable: { value: this.params.occEnable ? 1.0 : 0.0 },
      uOccAmount: { value: this.params.occAmount },
      uOccRadius: { value: this.params.occRadius ?? 0.024 },
      uOccQuality: { value: 2 },

      uContactEnable: { value: this.params.contactEnable ? 1.0 : 0.0 },
      uContactIntensity: { value: this.params.contactIntensity },
      uContactLength: { value: this.params.contactLength },
      uContactWarmth: { value: this.params.contactWarmth },

      uSkinDetailTex: { value: detailTex },
      uSkinTexSize: { value: new THREE.Vector2(512, 512) },
      uSkinEnable: { value: this.params.skinEnable ? 1.0 : 0.0 },
      uSkinKind: { value: detailKind },
      uSkinTiling: { value: cfg.skinTiling ?? 26.0 },
      uSkinDetail: { value: cfg.skinDetail ?? 0.55 },
      uSkinSpecular: { value: this.params.skinSpecular },
      uSkinScatter: { value: this.params.skinScatter },
      uSkinCoat: { value: this.params.skinCoat },
      uSkinSheer: { value: this.params.skinSheer },

      uDepthRim: { value: this.params.depthRim },
      uLightTemp: { value: this.params.lightTemp },
      uFixedBright: { value: this.params.fixedBright },
      uGt7Tone: { value: this.params.gt7Tone },

      uPcssDepthTex: { value: this.pcssShadowRT.depthTexture },
      uPcssMapSize: { value: new THREE.Vector2(this.pcssShadowRT.width, this.pcssShadowRT.height) },
      uWorldToShadow: { value: new THREE.Matrix4() },
      uWorldToLight: { value: new THREE.Matrix4() },
      uPcssSpotPosWS: { value: new THREE.Vector3(0, 2, 2) },
      uPcssEnable: { value: this.params.pcssEnable ? 1.0 : 0.0 },
      uPcssMode: { value: this.params.pcssMode },
      uPcssStrength: { value: this.params.pcssStrength },
      uPcssLightSize: { value: this.params.pcssLightSize },
      uPcssPenumbra: { value: this.params.pcssPenumbra },
      uPcssBlocker: { value: this.params.pcssBlocker },
      uPcssMinBlur: { value: this.params.pcssMinBlur },
      uPcssQuality: { value: this.params.pcssQuality },
      uPcssShadowColor: { value: srgbToLinearVec3(0.68, 0.58, 0.64) },
      uPcssPenColor1: { value: srgbToLinearVec3(1.0, 0.66, 0.50) },
      uPcssPenColor2: { value: srgbToLinearVec3(0.84, 0.52, 0.66) },

      uIndentEnable: { value: this.params.indEnable ? 1.0 : 0.0 },
      uIndentCount: { value: 0 },
      uIndentPosRad: { value: this.indentPosRad },
      uIndentAxisSeg: { value: this.indentAxisSeg },
      uIndentParams: {
        value: new THREE.Vector4(
          this.params.indDepth * 0.001,
          this.params.indSoftness * 0.001,
          this.params.indBulge,
          1.0
        )
      },
      uIndentShadeParams: {
        value: new THREE.Vector4(
          this.params.indBlush,
          this.params.indBlushMode,
          this.params.indProxShadow,
          0.42
        )
      }
    };
  }

  createIndentUniformSubset(mainTex, baseColor, alphaMode, cutoff) {
    return {
      uVanillaMode: { value: 0.0 },
      uMainTex: { value: mainTex || this.whiteTex },
      uBaseColor: { value: baseColor || new THREE.Vector4(1, 1, 1, 1) },
      uAlphaMode: { value: alphaMode ?? 0 },
      uCutoff: { value: cutoff ?? 0.5 },
      uIndentEnable: { value: this.params.indEnable ? 1.0 : 0.0 },
      uIndentCount: { value: 0 },
      uIndentPosRad: { value: this.indentPosRad },
      uIndentAxisSeg: { value: this.indentAxisSeg },
      uIndentParams: {
        value: new THREE.Vector4(
          this.params.indDepth * 0.001,
          this.params.indSoftness * 0.001,
          this.params.indBulge,
          1.0
        )
      },
      uIndentShadeParams: { value: new THREE.Vector4(0, 0, 0, 0) }
    };
  }

  /**
   * Wires an avatar hierarchy (Unity-Chan FBX or dropped VRM/GLB) into the full lilMCR multi-pass pipeline.
   */
  assembleAvatarPipeline(avatarRoot, materialResolver) {
    const splitGeoms = splitMultiMaterialMeshes(avatarRoot);
    for (const sg of splitGeoms) this.disposableAvatarResources.push(sg);

    const metrics = analyzeAvatarStructure(avatarRoot);
    this.avatarMetrics = metrics;

    // Detect avatar forward axis (+Z for UnityChan / VRM1, -Z if face normals point -Z in VRM0)
    const forwardWS = new THREE.Vector3(0, 0, 1);
    let faceNormalZ = 0;
    let faceSamples = 0;
    const faceSkinGroup = [];
    const otherSolidGroup = [];
    const classifiedMeshes = [];

    for (const mesh of metrics.meshes) {
      const origMat = Array.isArray(mesh.material) ? mesh.material[0] : mesh.material;
      const role = classifyAvatarSlot(mesh.name, origMat?.name || '');
      if (role === 'hidden') {
        mesh.visible = false;
        continue;
      }

      // Flatten multi-material groups if needed or resolve primary slot
      ensureGeometryTangents(mesh.geometry);
      classifiedMeshes.push({ mesh, origMat, role });

      if (role === 'face' || role === 'skin') {
        faceSkinGroup.push(mesh);
        if (role === 'face' && mesh.geometry.attributes.normal) {
          const nAttr = mesh.geometry.attributes.normal;
          const step = Math.max(1, Math.floor(nAttr.count / 40));
          const v = new THREE.Vector3();
          for (let i = 0; i < nAttr.count; i += step) {
            v.set(nAttr.getX(i), nAttr.getY(i), nAttr.getZ(i)).transformDirection(mesh.matrixWorld);
            faceNormalZ += v.z;
            faceSamples++;
          }
        }
      } else if (role !== 'cheek') {
        otherSolidGroup.push(mesh);
      }

      // Collect blink morph targets (`EYE_DEF_C`, `blink`, `Fcl_EYE_Close`, etc.)
      if (mesh.morphTargetDictionary && mesh.morphTargetInfluences) {
        for (const [k, idx] of Object.entries(mesh.morphTargetDictionary)) {
          if (/eye_def_c|blink|wink_both|fcl_eye_close|^close$/i.test(k) && !/left|right|_l$|_r$/i.test(k)) {
            this.blinkTargets.push({ mesh, idx });
          }
        }
      }
    }

    if (faceSamples > 0 && faceNormalZ / faceSamples < -0.15) {
      // Rotate VRM 0.x (-Z forward) 180 deg so avatar faces the studio camera (+Z) cleanly!
      avatarRoot.rotation.y += Math.PI;
      avatarRoot.updateMatrixWorld(true);
      Object.assign(this.avatarMetrics, analyzeAvatarStructure(avatarRoot));
    }

    // 1. Unified welded smooth normal baking (`SmoothNormalBaker.cs`) across face + skin seams!
    bakeUnifiedSmoothNormalsUV6(faceSkinGroup, avatarRoot);
    for (const m of otherSolidGroup) {
      bakeUnifiedSmoothNormalsUV6([m], avatarRoot);
    }
    // Ensure cheek / eye / brow meshes also have valid zero/smooth aMcrUv6
    for (const { mesh } of classifiedMeshes) {
      if (!mesh.geometry.attributes.aMcrUv6) {
        bakeUnifiedSmoothNormalsUV6([mesh], avatarRoot);
      }
      bakeHeadForwardAttribute([mesh], forwardWS);
    }

    // Reclassify generic single-mesh hair if no explicit hairFront was found
    const hasExplicitFrontHair = classifiedMeshes.some(c => c.role === 'hairFront');
    if (!hasExplicitFrontHair) {
      for (const c of classifiedMeshes) {
        if (c.role === 'hairGeneric') c.role = 'hairFront';
      }
    } else {
      for (const c of classifiedMeshes) {
        if (c.role === 'hairGeneric') c.role = 'hairBack';
      }
    }

    const eyeBrowEntries = [];
    const faceEntries = [];

    for (const entry of classifiedMeshes) {
      const { mesh, origMat, role } = entry;
      mesh.frustumCulled = false;
      mesh.layers.set(LAYER_MAIN);

      const cfg = materialResolver(mesh, origMat, role);
      const uniforms = this.createBaseUniforms(cfg);

      const isCheek = role === 'cheek';
      const isFace = role === 'face';
      const isEyeOrBrow = role === 'eye' || role === 'brow';
      const isFrontHair = role === 'hairFront';

      const mainMat = new THREE.ShaderMaterial({
        glslVersion: THREE.GLSL3,
        vertexShader: LILMCR_MAIN_VERT,
        fragmentShader: LILMCR_MAIN_FRAG,
        uniforms,
        side: cfg.cull ?? THREE.FrontSide,
        transparent: isCheek || cfg.alphaMode === 2,
        depthWrite: !isCheek && cfg.alphaMode !== 2,
        depthTest: true,
        stencilWrite: !isCheek
      });

      mainMat.userData = {
        role,
        defaultSkinKind: cfg.defaultSkinKind ?? 0,
        isLegMesh: (mesh.name || '').toLowerCase() === 'leg'
      };

      if (isFace) {
        // Face writes BitMarker (8) | BitFace (64) | BitWorldShadow (128) = 200
        mesh.renderOrder = 10;
        mainMat.stencilFunc = THREE.AlwaysStencilFunc;
        mainMat.stencilRef = STENCIL_MARKER | STENCIL_FACE | STENCIL_WORLD_SHADOW;
        mainMat.stencilFuncMask = 0xff;
        mainMat.stencilWriteMask = 0xff;
        mainMat.stencilZPass = THREE.ReplaceStencilOp;
        faceEntries.push(entry);
      } else if (isEyeOrBrow) {
        mesh.renderOrder = 12;
        mainMat.stencilFunc = THREE.AlwaysStencilFunc;
        mainMat.stencilRef = STENCIL_WORLD_SHADOW;
        mainMat.stencilFuncMask = 0xff;
        mainMat.stencilWriteMask = STENCIL_WORLD_SHADOW | STENCIL_FACE;
        mainMat.stencilZPass = THREE.ReplaceStencilOp;
        eyeBrowEntries.push({ mesh, cfg });
      } else if (isCheek) {
        mesh.renderOrder = 14;
      } else if (isFrontHair) {
        mesh.renderOrder = 20;
        // Opaque front bangs skip Stencil (BitMarker | BitSee = 24) when Sheer Hair is enabled,
        // and write WS=1 (128) while clearing Face=0 (64) so HairFakeShadow (order 28) never draws on hair!
        mainMat.stencilFunc = THREE.NotEqualStencilFunc;
        mainMat.stencilRef = STENCIL_WORLD_SHADOW | STENCIL_MARKER | STENCIL_SEE;
        mainMat.stencilFuncMask = STENCIL_MARKER | STENCIL_SEE;
        mainMat.stencilWriteMask = STENCIL_WORLD_SHADOW | STENCIL_FACE;
        mainMat.stencilZPass = THREE.ReplaceStencilOp;
        this.frontHairMainMats.push(mainMat);
      } else {
        mesh.renderOrder = 16;
        mainMat.stencilFunc = THREE.AlwaysStencilFunc;
        mainMat.stencilRef = STENCIL_WORLD_SHADOW;
        mainMat.stencilFuncMask = 0xff;
        mainMat.stencilWriteMask = STENCIL_WORLD_SHADOW | STENCIL_FACE;
        mainMat.stencilZPass = THREE.ReplaceStencilOp;
      }

      mesh.material = mainMat;
      this.avatarMaterials.push(mainMat);
      this.disposableAvatarResources.push(mainMat);

      if (!isCheek) {
        this.raycastMeshes.push({ mesh, box: new THREE.Box3() });

        // Depth Prepass + PCSS/WorldShadow Caster Proxy on LAYER_AVATAR_DEPTH
        const depthMat = new THREE.ShaderMaterial({
          glslVersion: THREE.GLSL3,
          vertexShader: DEPTH_CASTER_VERT,
          fragmentShader: DEPTH_CASTER_FRAG,
          uniforms: this.createIndentUniformSubset(cfg.mainTex, cfg.baseColor, cfg.alphaMode, cfg.cutoff),
          side: cfg.cull ?? THREE.FrontSide
        });
        this.spawnAuxPassMesh(mesh, depthMat, LAYER_AVATAR_DEPTH, 0);
        this.disposableAvatarResources.push(depthMat);
        this.outlineMaterials.push(depthMat); // Tracked for indent uniform updates
      }

      // Outline Pass (`Cull Front` -> THREE.BackSide)
      if (cfg.outlineWidth > 0 && !isCheek && !isEyeOrBrow) {
        const outUniforms = {
          ...this.createIndentUniformSubset(cfg.mainTex, cfg.baseColor, cfg.alphaMode, cfg.cutoff),
          uOutlineWidth: { value: cfg.outlineWidth },
          uOutlineColor: { value: cfg.outlineColor || new THREE.Vector3(0.35, 0.28, 0.25) },
          uLightColor: { value: new THREE.Vector3(1, 1, 1) },
          uFixedBright: { value: this.params.fixedBright },
          uLightTemp: { value: this.params.lightTemp },
          uGt7Tone: { value: this.params.gt7Tone }
        };
        const outMat = new THREE.ShaderMaterial({
          glslVersion: THREE.GLSL3,
          vertexShader: OUTLINE_VERT,
          fragmentShader: OUTLINE_FRAG,
          uniforms: outUniforms,
          side: THREE.BackSide,
          depthWrite: true,
          depthTest: true,
          stencilWrite: true,
          stencilFunc: isFrontHair ? THREE.NotEqualStencilFunc : THREE.AlwaysStencilFunc,
          stencilRef: isFrontHair ? (STENCIL_WORLD_SHADOW | STENCIL_MARKER | STENCIL_SEE) : STENCIL_WORLD_SHADOW,
          stencilFuncMask: isFrontHair ? (STENCIL_MARKER | STENCIL_SEE) : 0xff,
          stencilWriteMask: STENCIL_WORLD_SHADOW | STENCIL_FACE,
          stencilZPass: THREE.ReplaceStencilOp
        });
        this.spawnAuxPassMesh(mesh, outMat, LAYER_MAIN, 22);
        this.outlineMaterials.push(outMat);
        this.disposableAvatarResources.push(outMat);
        if (isFrontHair) this.frontHairOutlineMats.push(outMat);
      }

      // Sheer Hair Auxiliary Passes on Front Bangs (`HairDepth` 24 -> `Translucent` 26 -> `FakeShadow` 28)
      if (isFrontHair) {
        // Nearest-layer HairDepth over M|S stencil window
        const hdMat = new THREE.ShaderMaterial({
          glslVersion: THREE.GLSL3,
          vertexShader: HAIR_DEPTH_VERT,
          fragmentShader: HAIR_DEPTH_FRAG,
          uniforms: this.createIndentUniformSubset(cfg.mainTex, cfg.baseColor, cfg.alphaMode, cfg.cutoff),
          side: cfg.cull ?? THREE.DoubleSide,
          colorWrite: false,
          depthWrite: true,
          depthTest: true,
          polygonOffset: true,
          polygonOffsetFactor: 1,
          polygonOffsetUnits: 1,
          stencilWrite: true,
          stencilFunc: THREE.EqualStencilFunc,
          stencilRef: STENCIL_MARKER | STENCIL_SEE,
          stencilFuncMask: STENCIL_MARKER | STENCIL_SEE,
          stencilWriteMask: 0,
          stencilZPass: THREE.KeepStencilOp
        });
        const hdMesh = this.spawnAuxPassMesh(mesh, hdMat, LAYER_MAIN, 24);
        this.sheerDepthMeshes.push({ mesh: hdMesh, mat: hdMat });
        this.outlineMaterials.push(hdMat);
        this.disposableAvatarResources.push(hdMat);

        // Single Translucent Bangs Pass (no side-angle fade per user spec)
        const transUniforms = this.createBaseUniforms({
          ...cfg,
          alphaMode: cfg.alphaMode === 1 ? 1 : 0,
          opacity: this.params.shOpacity
        });
        const transMat = new THREE.ShaderMaterial({
          glslVersion: THREE.GLSL3,
          vertexShader: LILMCR_MAIN_VERT,
          fragmentShader: LILMCR_MAIN_FRAG,
          uniforms: transUniforms,
          side: cfg.cull ?? THREE.DoubleSide,
          transparent: true,
          depthWrite: false,
          depthTest: true,
          depthFunc: THREE.LessEqualDepth,
          stencilWrite: true,
          stencilFunc: THREE.EqualStencilFunc,
          stencilRef: STENCIL_MARKER | STENCIL_SEE,
          stencilFuncMask: STENCIL_MARKER | STENCIL_SEE,
          stencilWriteMask: STENCIL_SEE,
          stencilFail: THREE.KeepStencilOp,
          stencilZFail: THREE.KeepStencilOp,
          stencilZPass: THREE.InvertStencilOp
        });
        transMat.userData = {
          role: 'hairFrontTrans',
          defaultSkinKind: cfg.defaultSkinKind ?? 8,
          isSheerTrans: true
        };
        const transMesh = this.spawnAuxPassMesh(mesh, transMat, LAYER_MAIN, 26);
        this.sheerTransMeshes.push({ mesh: transMesh, mat: transMat });
        this.avatarMaterials.push(transMat);
        this.disposableAvatarResources.push(transMat);

        // MacaronHairFakeShadow drawn AFTER all hair & outlines (renderOrder 28)!
        // Because all hair passes cleared STENCIL_FACE (64), Stencil Equal 72 (Marker|Face) guarantees
        // fake shadow ONLY casts onto uncovered face skin and NEVER Z-fights on top of hair!
        const fsMat = new THREE.ShaderMaterial({
          glslVersion: THREE.GLSL3,
          vertexShader: HAIR_FAKE_SHADOW_VERT,
          fragmentShader: HAIR_FAKE_SHADOW_FRAG,
          uniforms: {
            ...this.createIndentUniformSubset(cfg.mainTex, cfg.baseColor, cfg.alphaMode, cfg.cutoff),
            uLightDirWS: { value: this.sunDirWS.clone() },
            uShadowOffset: { value: this.params.shShadowOffset * 0.001 },
            uShadowTint: { value: new THREE.Vector4(0.86, 0.74, 0.80, 0.62) }
          },
          side: cfg.cull ?? THREE.DoubleSide,
          depthWrite: false,
          depthTest: true,
          transparent: true,
          blending: THREE.CustomBlending,
          blendEquation: THREE.AddEquation,
          blendSrc: THREE.DstColorFactor,
          blendDst: THREE.ZeroFactor,
          stencilWrite: true,
          stencilFunc: THREE.EqualStencilFunc,
          stencilRef: STENCIL_MARKER | STENCIL_FACE,
          stencilFuncMask: STENCIL_MARKER | STENCIL_SHADED | STENCIL_FACE,
          stencilWriteMask: STENCIL_SHADED,
          stencilFail: THREE.KeepStencilOp,
          stencilZFail: THREE.KeepStencilOp,
          stencilZPass: THREE.InvertStencilOp
        });
        const fsMesh = this.spawnAuxPassMesh(mesh, fsMat, LAYER_MAIN, 28);
        this.sheerFakeShadowMeshes.push({ mesh: fsMesh, mat: fsMat });
        this.outlineMaterials.push(fsMat);
        this.disposableAvatarResources.push(fsMat);
      }
    }

    // Fallback Eye-Band Proxy if a dropped .glb/.vrm merged eyes into the face mesh
    if (eyeBrowEntries.length === 0 && faceEntries.length > 0) {
      const proxy = extractEyeBandProxyIfNeeded(
        faceEntries.map(f => f.mesh),
        this.avatarMetrics.headPos,
        forwardWS
      );
      if (proxy) {
        this.disposableAvatarResources.push(proxy.geometry);
        eyeBrowEntries.push({
          mesh: proxy.sourceMesh,
          geomOverride: proxy.geometry,
          cfg: { mainTex: this.whiteTex, alphaMode: 0, cutoff: 0.5, cull: THREE.FrontSide }
        });
      }
    }

    // Single MacaronHairMask Pass on Eye/Brow Meshes (sets WS|Marker|See = 152, clears Face = 0)
    for (const eb of eyeBrowEntries) {
      const maskMat = new THREE.ShaderMaterial({
        glslVersion: THREE.GLSL3,
        vertexShader: HAIR_MASK_VERT,
        fragmentShader: HAIR_MASK_FRAG,
        uniforms: this.createIndentUniformSubset(eb.cfg.mainTex, eb.cfg.baseColor, eb.cfg.alphaMode, eb.cfg.cutoff),
        side: eb.cfg.cull ?? THREE.FrontSide,
        colorWrite: false,
        depthWrite: false,
        depthTest: true,
        polygonOffset: true,
        polygonOffsetFactor: -1,
        polygonOffsetUnits: -1,
        stencilWrite: true,
        stencilFunc: THREE.AlwaysStencilFunc,
        stencilRef: STENCIL_WORLD_SHADOW | STENCIL_MARKER | STENCIL_SEE,
        stencilFuncMask: 0xff,
        stencilWriteMask: STENCIL_WORLD_SHADOW | STENCIL_FACE | STENCIL_MARKER | STENCIL_SEE,
        stencilZPass: THREE.ReplaceStencilOp
      });
      const maskMesh = this.spawnAuxPassMesh(eb.mesh, maskMat, LAYER_MAIN, 15, eb.geomOverride || null);
      this.sheerMaskMeshes.push({ mesh: maskMesh, mat: maskMat });
      this.outlineMaterials.push(maskMat);
      this.disposableAvatarResources.push(maskMat);
    }

    this.syncAvatarUniforms();
    this.updateShadowCameras();
  }

  // ---------------------------------------------------------------------------
  // Default Unity-Chan FBX + WAIT00 Loader & Custom .vrm / .glb Loader
  // ---------------------------------------------------------------------------
  async loadDefaultUnityChan() {
    if (this.onLoadState) this.onLoadState(true);
    try {
      // Intercept embedded .psd / .tga texture references inside unitychan.fbx so they never cause HTTP 404s;
      // we bind our lossless pre-decoded PNG textures explicitly below.
      const dummyPng = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==';
      const fbxManager = new THREE.LoadingManager();
      fbxManager.setURLModifier((url) => {
        if (/\.(psd|tga)$/i.test(url)) return dummyPng;
        return url;
      });
      const fbxLoader = new FBXLoader(fbxManager);
      const texBase = 'assets/unitychan/textures/';

      const [
        fbxModel,
        waitAnimFbx,
        tFace,
        tSkin,
        tBody,
        tBodyNrm,
        tBodySpec,
        tHair,
        tHairNrm,
        tHairSpec,
        tEyeline,
        tEyeL,
        tEyeR,
        tCheek,
        tEnv
      ] = await Promise.all([
        fbxLoader.loadAsync('assets/unitychan/unitychan.fbx'),
        fbxLoader.loadAsync('assets/unitychan/unitychan_WAIT00.fbx').catch(() => null),
        this.loadTexAsync(texBase + 'face_00.png', true),
        this.loadTexAsync(texBase + 'skin_01.png', true),
        this.loadTexAsync(texBase + 'body_01.png', true),
        this.loadTexAsync(texBase + 'body_01_NRM.png', false),
        this.loadTexAsync(texBase + 'body_01_SPEC.png', false),
        this.loadTexAsync(texBase + 'hair_01.png', true),
        this.loadTexAsync(texBase + 'hair_01_NRM.png', false),
        this.loadTexAsync(texBase + 'hair_01_SPEC.png', false),
        this.loadTexAsync(texBase + 'eyeline_00.png', true),
        this.loadTexAsync(texBase + 'eye_iris_L_00.png', true),
        this.loadTexAsync(texBase + 'eye_iris_R_00.png', true),
        this.loadTexAsync(texBase + 'cheek_00.png', true),
        this.loadTexAsync(texBase + 'ENV2.png', true)
      ]);

      this.disposeCurrentAvatar();

      for (const tex of [tFace, tSkin, tBody, tBodyNrm, tBodySpec, tHair, tHairNrm, tHairSpec, tEyeline, tEyeL, tEyeR, tCheek, tEnv]) {
        if (tex) {
          tex.anisotropy = 4;
          this.disposableAvatarResources.push(tex);
        }
      }

      // Scale centimeter FBX (`~150` units) to physical meters (`~1.50` m) and ground on studio floor
      this.avatarContainer.add(fbxModel);
      const rawStats = analyzeAvatarStructure(fbxModel);
      if (rawStats.size.y > 8.0) {
        fbxModel.scale.setScalar(0.01);
      }
      fbxModel.updateMatrixWorld(true);
      const scaledStats = analyzeAvatarStructure(fbxModel);
      fbxModel.position.y -= scaledStats.box.min.y;
      fbxModel.position.x -= scaledStats.center.x;
      fbxModel.position.z -= scaledStats.center.z;
      fbxModel.updateMatrixWorld(true);

      // Bind authentic Unity-Chan `.mat` render states & textures
      this.assembleAvatarPipeline(fbxModel, (mesh, origMat, role) => {
        const mt = (origMat?.name || '').toLowerCase();
        const mn = (mesh.name || '').toLowerCase();

        if (role === 'cheek') {
          return {
            mainTex: tCheek || this.whiteTex,
            alphaMode: 2,
            opacity: 0.92,
            shade1: srgbToLinearVec3(1.0, 0.86, 0.78),
            shade2: srgbToLinearVec3(0.95, 0.78, 0.72),
            shadeParams: new THREE.Vector4(0.5, 0.2, 0.2, 0.15),
            rimParams: new THREE.Vector2(0.0, 0.2),
            cull: THREE.FrontSide,
            isFace: 1.0,
            outlineWidth: 0,
            defaultSkinKind: 0
          };
        }

        if (mt.startsWith('eye_l') || mn === 'eye_l_old') {
          return {
            mainTex: tEyeL || this.whiteTex,
            alphaMode: 1,
            cutoff: 0.35,
            shade1: srgbToLinearVec3(0.96, 0.92, 0.95),
            shade2: srgbToLinearVec3(0.88, 0.84, 0.90),
            shadeParams: new THREE.Vector4(0.35, 0.25, 0.1, 0.1),
            rimParams: new THREE.Vector2(0.0, 0.2),
            cull: THREE.FrontSide,
            isFace: 1.0,
            outlineWidth: 0,
            defaultSkinKind: 0
          };
        }

        if (mt.startsWith('eye_r') || mn === 'eye_r_old') {
          return {
            mainTex: tEyeR || this.whiteTex,
            alphaMode: 1,
            cutoff: 0.35,
            shade1: srgbToLinearVec3(0.96, 0.92, 0.95),
            shade2: srgbToLinearVec3(0.88, 0.84, 0.90),
            shadeParams: new THREE.Vector4(0.35, 0.25, 0.1, 0.1),
            rimParams: new THREE.Vector2(0.0, 0.2),
            cull: THREE.FrontSide,
            isFace: 1.0,
            outlineWidth: 0,
            defaultSkinKind: 0
          };
        }

        if (role === 'eye' || role === 'brow') {
          return {
            mainTex: tEyeline || this.whiteTex,
            alphaMode: 0,
            shade1: srgbToLinearVec3(0.94, 0.86, 0.84),
            shade2: srgbToLinearVec3(0.86, 0.78, 0.82),
            shadeParams: new THREE.Vector4(0.45, 0.2, 0.15, 0.1),
            rimParams: new THREE.Vector2(0.0, 0.2),
            cull: THREE.FrontSide,
            isFace: 1.0,
            outlineWidth: 0,
            defaultSkinKind: 0
          };
        }

        if (role === 'face') {
          return {
            mainTex: tFace || this.whiteTex,
            alphaMode: 0,
            shade1: srgbToLinearVec3(1.0, 0.859, 0.780),
            shade2: srgbToLinearVec3(0.934, 0.761, 0.665),
            shadeParams: new THREE.Vector4(0.55, 0.22, 0.28, 0.15),
            rimColorPower: new THREE.Vector4(...srgbToLinearVec3(0.839, 0.714, 0.631).toArray(), 0.28),
            rimParams: new THREE.Vector2(1.0, 0.18),
            cull: THREE.FrontSide,
            isFace: 1.0,
            outlineWidth: 0.00105,
            outlineColor: srgbToLinearVec3(0.725, 0.584, 0.427),
            defaultSkinKind: 0,
            skinTiling: 32.0,
            skinDetail: 0.36
          };
        }

        if (role === 'skin') {
          return {
            mainTex: tSkin || this.whiteTex,
            alphaMode: 0,
            shade1: srgbToLinearVec3(1.0, 0.859, 0.780),
            shade2: srgbToLinearVec3(0.933, 0.761, 0.667),
            shadeParams: new THREE.Vector4(0.58, 0.16, 0.32, 0.14),
            rimColorPower: new THREE.Vector4(...srgbToLinearVec3(0.84, 0.715, 0.63).toArray(), 0.30),
            rimParams: new THREE.Vector2(1.0, 0.18),
            cull: THREE.FrontSide,
            isFace: 0.0,
            outlineWidth: 0.00125,
            outlineColor: srgbToLinearVec3(0.726, 0.583, 0.428),
            defaultSkinKind: 0,
            skinTiling: 28.0,
            skinDetail: 0.52
          };
        }

        if (role === 'hairFront' || role === 'hairBack' || mt.includes('hair')) {
          return {
            mainTex: tHair || this.whiteTex,
            bumpMap: tHairNrm,
            specMap: tHairSpec,
            envMap: tEnv,
            matCapWeight: 0.14,
            alphaMode: 0,
            shade1: srgbToLinearVec3(0.896, 0.814, 0.748),
            shade2: srgbToLinearVec3(0.76, 0.68, 0.74),
            shadeParams: new THREE.Vector4(0.56, 0.22, 0.28, 0.12),
            highColorPower: new THREE.Vector4(...srgbToLinearVec3(0.914, 0.689, 0.290).toArray(), 0.48),
            rimParams: new THREE.Vector2(0.0, 0.2),
            cull: THREE.DoubleSide,
            isFace: 0.0,
            outlineWidth: 0.00125,
            outlineColor: srgbToLinearVec3(0.623, 0.389, 0.214),
            defaultSkinKind: 8,
            skinTiling: 22.0,
            skinDetail: 0.48
          };
        }

        // Default: `body.mat` (jacket, shirt, skirt, ribbon, buttons, hairband)
        return {
          mainTex: tBody || this.whiteTex,
          bumpMap: tBodyNrm,
          specMap: tBodySpec,
          envMap: tEnv,
          matCapWeight: 0.14,
          alphaMode: 0,
          shade1: srgbToLinearVec3(0.816, 0.816, 1.0),
          shade2: srgbToLinearVec3(0.580, 0.580, 1.0),
          shadeParams: new THREE.Vector4(0.58, 0.16, 0.30, 0.14),
          highColorPower: new THREE.Vector4(0.32, 0.32, 0.38, 0.32),
          rimColorPower: new THREE.Vector4(0.92, 0.92, 1.0, 0.32),
          rimParams: new THREE.Vector2(1.0, 0.18),
          cull: THREE.DoubleSide,
          isFace: 0.0,
          outlineWidth: 0.00135,
          outlineColor: srgbToLinearVec3(0.45, 0.43, 0.50),
          defaultSkinKind: 1,
          skinTiling: 30.0,
          skinDetail: 0.34
        };
      });

      // Bind WAIT00 natural breathing idle animation
      const clips = waitAnimFbx?.animations?.length ? waitAnimFbx.animations : fbxModel.animations;
      if (clips && clips.length > 0) {
        this.mixer = new THREE.AnimationMixer(fbxModel);
        // Filter out root-motion translation on Character1_Reference / Hips XZ so she stays centered on stage
        const srcClip = clips[0].clone();
        srcClip.tracks = srcClip.tracks.filter((tr) => {
          if (tr.name.endsWith('.position') && /reference/i.test(tr.name)) return false;
          return true;
        });
        this.idleAction = this.mixer.clipAction(srcClip);
        this.idleAction.play();
        if (this.poseMode === 'static') {
          this.mixer.setTime(0.4);
          this.idleAction.paused = true;
        } else {
          this.mixer.update(0.05);
        }
        fbxModel.updateMatrixWorld(true);
        this.avatarMetrics = analyzeAvatarStructure(fbxModel);
      }

      this.focusChapterCamera('core', true);
    } catch (err) {
      console.error('Failed to load Unity-Chan FBX, building fallback:', err);
      this.buildProceduralFallbackAvatar();
    } finally {
      if (this.onLoadState) this.onLoadState(false);
    }
  }

  /**
   * Loads a user-dropped `.vrm`, `.glb`, or `.gltf` file strictly in local browser memory.
   */
  async loadUserAvatarFile(file) {
    if (!file) return false;
    if (this.onLoadState) this.onLoadState(true);
    const blobUrl = URL.createObjectURL(file);

    try {
      const gltfLoader = new GLTFLoader();
      const isVrm = /\.vrm$/i.test(file.name);
      if (isVrm) {
        try {
          const vrmMod = await import('@pixiv/three-vrm');
          if (vrmMod?.VRMLoaderPlugin) {
            gltfLoader.register((parser) => new vrmMod.VRMLoaderPlugin(parser));
          }
        } catch (e) {
          // Graceful fallback: VRM is valid glTF 2.0 binary even if CDN plugin fails
        }
      }

      const gltf = await gltfLoader.loadAsync(blobUrl);
      this.disposeCurrentAvatar();

      const vrm = gltf.userData?.vrm || null;
      this.currentVrm = vrm;
      const root = vrm ? vrm.scene : gltf.scene;
      this.avatarContainer.add(root);

      // Normalize height into studio range [0.7m .. 2.2m] and ground onto y = 0
      const rawStats = analyzeAvatarStructure(root);
      if (rawStats.size.y > 4.0 || rawStats.size.y < 0.25) {
        const s = 1.52 / Math.max(rawStats.size.y, 1e-4);
        root.scale.multiplyScalar(s);
      }
      root.updateMatrixWorld(true);
      const normStats = analyzeAvatarStructure(root);
      root.position.y -= normStats.box.min.y;
      root.position.x -= normStats.center.x;
      root.position.z -= normStats.center.z;
      root.updateMatrixWorld(true);

      this.assembleAvatarPipeline(root, (mesh, origMat, role) => {
        // Extract base texture, normal map, colors, and alpha cutoff from glTF / MToon / PBR material
        const mainTex = origMat?.map || origMat?.uniforms?.map?.value || this.whiteTex;
        if (mainTex && mainTex !== this.whiteTex) {
          mainTex.colorSpace = THREE.SRGBColorSpace;
          this.disposableAvatarResources.push(mainTex);
        }
        const bumpMap = origMat?.normalMap || origMat?.uniforms?.normalMap?.value || null;
        if (bumpMap) {
          bumpMap.colorSpace = THREE.NoColorSpace;
          this.disposableAvatarResources.push(bumpMap);
        }

        const col = origMat?.color || new THREE.Color(1, 1, 1);
        const opacity = origMat?.opacity ?? 1.0;
        const isCutout = origMat?.alphaTest > 0;
        const isTrans = Boolean(origMat?.transparent && !isCutout && opacity < 0.98);
        const alphaMode = isCutout ? 1 : (isTrans ? 2 : 0);

        const isSkinLike = role === 'face' || role === 'skin';
        const isHair = role === 'hairFront' || role === 'hairBack';

        return {
          mainTex,
          bumpMap,
          baseColor: new THREE.Vector4(col.r, col.g, col.b, 1.0),
          opacity,
          alphaMode,
          cutoff: origMat?.alphaTest || 0.45,
          shade1: isSkinLike ? srgbToLinearVec3(1.0, 0.86, 0.79) : srgbToLinearVec3(0.84, 0.82, 0.94),
          shade2: isSkinLike ? srgbToLinearVec3(0.93, 0.76, 0.68) : srgbToLinearVec3(0.68, 0.66, 0.84),
          shadeParams: new THREE.Vector4(0.55, 0.18, 0.28, 0.14),
          rimParams: new THREE.Vector2(role === 'eye' || role === 'brow' ? 0.0 : 1.0, 0.18),
          cull: origMat?.side ?? (isHair ? THREE.DoubleSide : THREE.FrontSide),
          isFace: role === 'face' || role === 'eye' || role === 'brow' ? 1.0 : 0.0,
          outlineWidth: (role === 'eye' || role === 'brow' || isTrans) ? 0.0 : 0.0012,
          outlineColor: isSkinLike ? srgbToLinearVec3(0.68, 0.52, 0.42) : srgbToLinearVec3(0.38, 0.35, 0.42),
          defaultSkinKind: isSkinLike ? 0 : (isHair ? 8 : 1),
          skinTiling: 28.0,
          skinDetail: isSkinLike ? 0.42 : 0.52
        };
      });

      if (gltf.animations && gltf.animations.length > 0) {
        this.mixer = new THREE.AnimationMixer(root);
        this.idleAction = this.mixer.clipAction(gltf.animations[0]);
        this.idleAction.play();
        this.idleAction.paused = this.poseMode === 'static';
      }

      this.focusChapterCamera('core', false);
      return true;
    } catch (err) {
      console.error('Failed to load dropped avatar file:', err);
      return false;
    } finally {
      URL.revokeObjectURL(blobUrl);
      if (this.onLoadState) this.onLoadState(false);
    }
  }

  buildProceduralFallbackAvatar() {
    this.disposeCurrentAvatar();
    const group = new THREE.Group();
    const bodyGeom = new THREE.CapsuleGeometry(0.18, 0.72, 16, 32);
    const bodyMesh = new THREE.Mesh(bodyGeom);
    bodyMesh.name = 'skin';
    bodyMesh.position.set(0, 0.68, 0);

    const headGeom = new THREE.SphereGeometry(0.14, 32, 32);
    const headMesh = new THREE.Mesh(headGeom);
    headMesh.name = 'MTH_DEF';
    headMesh.position.set(0, 1.28, 0);

    group.add(bodyMesh, headMesh);
    this.avatarContainer.add(group);
    this.disposableAvatarResources.push(bodyGeom, headGeom);

    this.assembleAvatarPipeline(group, () => ({
      mainTex: this.whiteTex,
      baseColor: new THREE.Vector4(0.98, 0.89, 0.85, 1.0),
      shade1: srgbToLinearVec3(1.0, 0.85, 0.78),
      shade2: srgbToLinearVec3(0.92, 0.75, 0.68),
      cull: THREE.FrontSide,
      isFace: 0.5,
      outlineWidth: 0.0012,
      defaultSkinKind: 0
    }));
    this.focusChapterCamera('core', true);
  }

  // ---------------------------------------------------------------------------
  // State, Lighting, Camera Choreography & Uniform Synchronization
  // ---------------------------------------------------------------------------
  setParams(partial) {
    const prevWsRes = this.params.wsRes;
    Object.assign(this.params, partial);
    if (partial.wsRes !== undefined && partial.wsRes !== prevWsRes) {
      this.allocateRenderTargets(false);
    }
    this.syncAvatarUniforms();
  }

  getParams() {
    return { ...this.params };
  }

  setPerformanceMode(mode) {
    this.perfSetting = mode;
    if (mode === 'ultra') this.activeTier = 3;
    else if (mode === 'balanced') this.activeTier = 2;
    else if (mode === 'saver') this.activeTier = 0;
    else this.activeTier = 2;
    this.allocateRenderTargets(false);
    this.syncAvatarUniforms();
  }

  setSplitScreen(enabled, ratio) {
    if (typeof enabled === 'boolean') this.splitEnabled = enabled;
    if (typeof ratio === 'number') this.splitRatio = Math.max(0.02, Math.min(0.98, ratio));
  }

  setPoseMode(mode) {
    this.poseMode = mode === 'static' ? 'static' : 'idle';
    if (this.idleAction) {
      this.idleAction.paused = this.poseMode === 'static';
    }
  }

  setIndentInteractiveMode(active) {
    this.indentInteractiveMode = Boolean(active);
    if (!active) {
      this.activeHoverHit = null;
      this.contactRing.visible = false;
    }
  }

  setSunAngles(azimuthDeg, elevationDeg) {
    this.sunAzimuthDeg = azimuthDeg;
    this.sunElevationDeg = THREE.MathUtils.clamp(elevationDeg, 6, 82);
    this.updateSunVector();
    this.syncAvatarUniforms();
  }

  getSunAngles() {
    return { azimuthDeg: this.sunAzimuthDeg, elevationDeg: this.sunElevationDeg };
  }

  updateSunVector() {
    const az = THREE.MathUtils.degToRad(this.sunAzimuthDeg);
    const el = THREE.MathUtils.degToRad(this.sunElevationDeg);
    this.sunDirWS.set(
      Math.sin(az) * Math.cos(el),
      Math.sin(el),
      Math.cos(az) * Math.cos(el)
    ).normalize();
  }

  applyLightingEnvironment(envId, keepSunAngles = false) {
    const env = LIGHTING_SCENES[envId] || LIGHTING_SCENES.studio;
    this.envId = env.id;
    if (!keepSunAngles) {
      this.sunAzimuthDeg = env.azimuthDeg;
      this.sunElevationDeg = env.elevationDeg;
      this.updateSunVector();
    }

    this.studioMat.uniforms.uFloorColor.value.set(...env.floorColor);
    this.studioMat.uniforms.uHorizonColor.value.set(...env.backdropHorizon);
    this.studioMat.uniforms.uTopColor.value.set(...env.backdropTop);
    this.studioMat.uniforms.uGridColor.value.set(...env.gridColor);
    this.studioMat.uniforms.uLightColor.value.set(...env.lightColor);
    this.syncAvatarUniforms();
  }

  focusChapterCamera(chapterId, instant = false) {
    const pose = getChapterCameraPose(chapterId, this.avatarMetrics);
    if (instant) {
      this.camera.position.copy(pose.position);
      this.camera.fov = pose.fov;
      this.camera.updateProjectionMatrix();
      this.controls.target.copy(pose.target);
      this.controls.update();
      this.camTween = null;
      return;
    }
    this.camTween = {
      startPos: this.camera.position.clone(),
      endPos: pose.position,
      startTarget: this.controls.target.clone(),
      endTarget: pose.target,
      startFov: this.camera.fov,
      endFov: pose.fov,
      elapsed: 0,
      duration: 0.72
    };
  }

  syncAvatarUniforms() {
    const env = LIGHTING_SCENES[this.envId] || LIGHTING_SCENES.studio;
    const occQ = this.activeTier >= 3 ? 3 : (this.activeTier === 2 ? 2 : (this.activeTier === 1 ? 1 : 0));
    const pcssQ = Math.min(this.params.pcssQuality, this.activeTier >= 3 ? 3 : (this.activeTier === 2 ? 2 : 1));
    const userSkinKind = Number(this.params.skinKind) || 0;

    // World shadow uniforms
    this.studioMat.uniforms.uLightDirWS.value.copy(this.sunDirWS);
    this.studioMat.uniforms.uGt7Tone.value = this.params.gt7Tone;

    const wsLumScale = THREE.MathUtils.clamp(this.params.wsTintWarm / 0.38, 0.25, 2.2);
    this.worldShadowMat.uniforms.uCameraDepthTex.value = this.camDepthRT.depthTexture;
    this.worldShadowMat.uniforms.uWsDepthTex.value = this.wsShadowRT.depthTexture;
    this.worldShadowMat.uniforms.uWsTexelStep.value.set(1 / this.wsShadowRT.width, 1 / this.wsShadowRT.height);
    this.worldShadowMat.uniforms.uWsStrength.value = this.params.wsStrength;
    this.worldShadowMat.uniforms.uWsSoftness.value = this.params.wsSoftness;
    this.worldShadowMat.uniforms.uWsTint.value.set(
      Math.min(0.95, env.worldShadowTint[0] * wsLumScale),
      Math.min(0.95, env.worldShadowTint[1] * wsLumScale),
      Math.min(0.95, env.worldShadowTint[2] * wsLumScale)
    );

    const indVec = new THREE.Vector4(
      this.params.indDepth * 0.001,
      this.params.indSoftness * 0.001,
      this.params.indBulge,
      1.0
    );
    const indShadeVec = new THREE.Vector4(
      this.params.indBlush,
      this.params.indBlushMode,
      this.params.indProxShadow,
      0.42
    );

    for (const m of this.avatarMaterials) {
      const u = m.uniforms;
      const defaultKind = m.userData.defaultSkinKind ?? 0;
      const isLeg = m.userData.isLegMesh;
      // When user selects a specific fabric/surface showcase (>0), apply it to cloth (and stockings on legs when kind=3)
      let activeKind = defaultKind;
      if (userSkinKind > 0) {
        if (m.userData.role === 'cloth' || (userSkinKind === 3 && isLeg)) {
          activeKind = userSkinKind;
        }
      }
      const detTex = this.getDetailTextureForKind(activeKind);

      u.uLightDirWS.value.copy(this.sunDirWS);
      u.uLightColor.value.set(...env.lightColor);
      u.uSHAr.value.copy(env.sh.shAr);
      u.uSHAg.value.copy(env.sh.shAg);
      u.uSHAb.value.copy(env.sh.shAb);
      u.uSHBr.value.copy(env.sh.shBr);
      u.uSHBg.value.copy(env.sh.shBg);
      u.uSHBb.value.copy(env.sh.shBb);
      u.uSHC.value.copy(env.sh.shC);

      u.uCameraDepthTex.value = this.camDepthRT.depthTexture;
      u.uBlueNoiseTex.value = this.blueNoiseTex;
      u.uBlueNoiseReady.value = this.blueNoiseReady;
      u.uScreenSize.value.set(this.camDepthRT.width, this.camDepthRT.height);

      u.uOccEnable.value = (this.params.occEnable && this.activeTier > 0) ? 1.0 : 0.0;
      u.uOccAmount.value = this.params.occAmount;
      u.uOccRadius.value = this.params.occRadius ?? 0.024;
      u.uOccQuality.value = occQ;

      u.uContactEnable.value = (this.params.contactEnable && this.activeTier > 0) ? 1.0 : 0.0;
      u.uContactIntensity.value = this.params.contactIntensity;
      u.uContactLength.value = this.params.contactLength;
      u.uContactWarmth.value = this.params.contactWarmth;

      u.uSkinDetailTex.value = detTex;
      u.uSkinEnable.value = this.params.skinEnable ? 1.0 : 0.0;
      u.uSkinKind.value = activeKind;
      u.uSkinSpecular.value = this.params.skinSpecular;
      u.uSkinScatter.value = this.params.skinScatter;
      u.uSkinCoat.value = this.params.skinCoat;
      u.uSkinSheer.value = this.params.skinSheer;

      u.uDepthRim.value = this.params.depthRim;
      u.uLightTemp.value = this.params.lightTemp;
      u.uFixedBright.value = this.params.fixedBright;
      u.uGt7Tone.value = this.params.gt7Tone;

      u.uPcssDepthTex.value = this.pcssShadowRT.depthTexture;
      u.uPcssMapSize.value.set(this.pcssShadowRT.width, this.pcssShadowRT.height);
      u.uPcssEnable.value = this.params.pcssEnable ? 1.0 : 0.0;
      u.uPcssMode.value = this.params.pcssMode;
      u.uPcssStrength.value = this.params.pcssStrength;
      u.uPcssLightSize.value = this.params.pcssLightSize;
      u.uPcssPenumbra.value = this.params.pcssPenumbra;
      u.uPcssBlocker.value = this.params.pcssBlocker;
      u.uPcssMinBlur.value = this.params.pcssMinBlur;
      u.uPcssQuality.value = pcssQ;

      u.uIndentEnable.value = this.params.indEnable ? 1.0 : 0.0;
      u.uIndentParams.value.copy(indVec);
      u.uIndentShadeParams.value.copy(indShadeVec);

      if (m.userData.isSheerTrans) {
        u.uOpacity.value = this.params.shOpacity;
      }
    }

    for (const m of this.outlineMaterials) {
      const u = m.uniforms;
      if (u.uIndentEnable) u.uIndentEnable.value = this.params.indEnable ? 1.0 : 0.0;
      if (u.uIndentParams) u.uIndentParams.value.copy(indVec);
      if (u.uLightColor) u.uLightColor.value.set(...env.lightColor);
      if (u.uFixedBright) u.uFixedBright.value = this.params.fixedBright;
      if (u.uLightTemp) u.uLightTemp.value = this.params.lightTemp;
      if (u.uGt7Tone) u.uGt7Tone.value = this.params.gt7Tone;
      if (u.uLightDirWS) u.uLightDirWS.value.copy(this.sunDirWS);
      if (u.uShadowOffset) u.uShadowOffset.value = this.params.shShadowOffset * 0.001;
    }
  }

  // ---------------------------------------------------------------------------
  // Interactive Raycast Skin Press (`Contact Indent`)
  // ---------------------------------------------------------------------------
  getColliderSpec() {
    const shape = Number(this.params.indShape) || 0;
    if (shape === 1) return { radius: 0.015, halfSeg: 0.016 }; // Palm capsule
    if (shape === 2) return { radius: 0.024, halfSeg: 0.0 };   // Soft wide sphere
    return { radius: 0.0085, halfSeg: 0.0 };                   // Fingertip
  }

  bindCanvasPointer() {
    const updatePointer = (e) => {
      const rect = this.canvas.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return;
      this.pointerNDC.x = ((e.clientX - rect.left) / rect.width) * 2 - 1;
      this.pointerNDC.y = -((e.clientY - rect.top) / rect.height) * 2 + 1;
      this.pointerDirty = true;
    };

    this.canvas.addEventListener('pointermove', (e) => {
      updatePointer(e);
    });

    this.canvas.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      updatePointer(e);
      const wantIndent = this.params.indEnable && (this.indentInteractiveMode || e.shiftKey);
      if (!wantIndent) return;

      const hit = this.performAvatarRaycast();
      if (hit) {
        this.userTouchedIndent = true;
        this.isPressingAvatar = true;
        this.activeHoverHit = hit;
        this.controls.enabled = false;

        if (this.pinMode || e.altKey) {
          this.addPinnedContact(hit);
        }
      }
    });

    const releasePress = () => {
      if (this.isPressingAvatar) {
        this.isPressingAvatar = false;
        this.controls.enabled = true;
      }
    };
    window.addEventListener('pointerup', releasePress);
    window.addEventListener('pointercancel', releasePress);
    this.canvas.addEventListener('pointerleave', () => {
      if (!this.isPressingAvatar) {
        this.activeHoverHit = null;
        this.contactRing.visible = false;
      }
    });
  }

  performAvatarRaycast() {
    if (!this.raycastMeshes.length) return null;
    this.raycaster.setFromCamera(this.pointerNDC, this.camera);

    // Fast coarse avatar AABB test
    const coarseBox = this.avatarMetrics.box.clone().expandByScalar(0.15);
    if (!this.raycaster.ray.intersectsBox(coarseBox)) return null;

    const candidates = [];
    for (const item of this.raycastMeshes) {
      const g = item.mesh.geometry;
      if (!g.boundingBox) g.computeBoundingBox();
      item.box.copy(g.boundingBox).applyMatrix4(item.mesh.matrixWorld).expandByScalar(0.06);
      if (this.raycaster.ray.intersectsBox(item.box)) {
        candidates.push(item.mesh);
      }
    }
    if (!candidates.length) return null;

    const hits = this.raycaster.intersectObjects(candidates, false);
    if (!hits.length) return null;
    const h = hits[0];
    const worldNormal = h.face
      ? h.face.normal.clone().transformDirection(h.object.matrixWorld).normalize()
      : this.camera.position.clone().sub(h.point).normalize();

    // Ensure normal faces toward camera ray
    if (worldNormal.dot(this.raycaster.ray.direction) > 0) {
      worldNormal.negate();
    }
    return { point: h.point, normal: worldNormal, object: h.object };
  }

  addPinnedContact(hit) {
    if (this.pinnedContacts.length >= 7) this.pinnedContacts.shift();
    const invMat = hit.object.matrixWorld.clone().invert();
    const localPos = hit.point.clone().applyMatrix4(invMat);
    const localNormal = hit.normal.clone().transformDirection(invMat).normalize();
    this.pinnedContacts.push({ object: hit.object, localPos, localNormal });
  }

  clearPinnedContacts() {
    this.pinnedContacts = [];
  }

  updateIndentTargets(elapsedTime) {
    if (!this.params.indEnable) {
      this.setIndentCountUniform(0);
      this.contactRing.visible = false;
      return;
    }

    if (this.pointerDirty && (this.indentInteractiveMode || this.isPressingAvatar)) {
      this.pointerDirty = false;
      this.activeHoverHit = this.performAvatarRaycast();
    }

    const { radius, halfSeg } = this.getColliderSpec();
    const maxDepth = this.params.indDepth * 0.001;
    let count = 0;

    // 1. Live cursor hover / press target
    if (this.activeHoverHit && (this.indentInteractiveMode || this.isPressingAvatar)) {
      const { point, normal } = this.activeHoverHit;
      // When hovering: hover 1mm inside radius for subtle proximity cue; when pressing: push deep into skin!
      const offsetAlongNormal = this.isPressingAvatar
        ? (radius - maxDepth * 0.92)
        : (radius * 0.95);

      const center = point.clone().addScaledVector(normal, offsetAlongNormal);
      // Orient palm capsule horizontally across cheek/limb
      const camRight = new THREE.Vector3(1, 0, 0).applyQuaternion(this.camera.quaternion);
      const tangentAxis = camRight.sub(normal.clone().multiplyScalar(camRight.dot(normal))).normalize();

      this.indentPosRad[count].set(center.x, center.y, center.z, radius);
      this.indentAxisSeg[count].set(tangentAxis.x, tangentAxis.y, tangentAxis.z, halfSeg);
      count++;

      // Position tactile 3D ring gizmo on surface
      this.contactRing.visible = true;
      this.contactRing.position.copy(point).addScaledVector(normal, 0.002);
      this.contactRing.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), normal);
      const ringScale = (radius / 0.0085) * (this.isPressingAvatar ? 0.88 : 1.08);
      this.contactRing.scale.setScalar(ringScale);
    } else {
      this.contactRing.visible = false;

      // Autonomous tactile cheek press preview when viewing the Indent chapter before user touches!
      if (this.indentInteractiveMode && !this.userTouchedIndent && this.avatarMetrics.headPos) {
        const pulse = Math.max(0, Math.sin(elapsedTime * 2.4) * 0.65 + 0.35);
        const head = this.avatarMetrics.headPos.clone();
        if (this.avatarMetrics.headBone) {
          this.avatarMetrics.headBone.getWorldPosition(head);
          head.y += this.avatarMetrics.size.y * 0.02;
        } else {
          head.y -= this.avatarMetrics.size.y * 0.025;
        }
        // Left cheek position in front of head
        const cheekPos = new THREE.Vector3(head.x - 0.042, head.y - 0.018, head.z + 0.072);
        const cheekNormal = new THREE.Vector3(-0.42, -0.08, 0.90).normalize();
        const center = cheekPos.addScaledVector(cheekNormal, radius - maxDepth * 0.88 * pulse);
        this.indentPosRad[count].set(center.x, center.y, center.z, radius * 1.15);
        this.indentAxisSeg[count].set(0, 1, 0, 0);
        count++;
      }
    }

    // 2. Pinned contact points (follow animated mesh transform)
    for (const pin of this.pinnedContacts) {
      if (count >= 8) break;
      const wp = pin.localPos.clone().applyMatrix4(pin.object.matrixWorld);
      const wn = pin.localNormal.clone().transformDirection(pin.object.matrixWorld).normalize();
      const center = wp.addScaledVector(wn, radius - maxDepth * 0.88);
      this.indentPosRad[count].set(center.x, center.y, center.z, radius);
      this.indentAxisSeg[count].set(0, 1, 0, halfSeg);
      count++;
    }

    this.setIndentCountUniform(count);
  }

  setIndentCountUniform(count) {
    for (const m of this.avatarMaterials) {
      m.uniforms.uIndentCount.value = count;
    }
    for (const m of this.outlineMaterials) {
      if (m.uniforms.uIndentCount) m.uniforms.uIndentCount.value = count;
    }
  }

  // ---------------------------------------------------------------------------
  // Shadow Camera Updates & Multi-Pass Frame Execution
  // ---------------------------------------------------------------------------
  updateShadowCameras() {
    // Re-evaluate live head/body center when animated
    const focusCenter = this.avatarMetrics.center.clone();
    if (this.avatarMetrics.headBone) {
      const hp = new THREE.Vector3();
      this.avatarMetrics.headBone.getWorldPosition(hp);
      focusCenter.set(hp.x, hp.y * 0.58, hp.z);
    }
    const avatarRadius = Math.max(this.avatarMetrics.size.y * 0.58, 0.55);

    // 1. PCSS Spot Camera (matches LilMCRPcssSetup.cs geometry)
    const spotDist = Math.max(1.35, avatarRadius * 2.35);
    this.pcssCam.position.copy(focusCenter).addScaledVector(this.sunDirWS, spotDist);
    this.pcssCam.lookAt(focusCenter);
    this.pcssCam.fov = THREE.MathUtils.radToDeg(2.0 * Math.atan((avatarRadius * 1.16) / spotDist));
    this.pcssCam.near = Math.max(0.12, spotDist - avatarRadius * 1.45);
    this.pcssCam.far = spotDist + avatarRadius * 1.65;
    this.pcssCam.updateProjectionMatrix();
    this.pcssCam.updateMatrixWorld(true);

    const pcssVP = new THREE.Matrix4().multiplyMatrices(this.pcssCam.projectionMatrix, this.pcssCam.matrixWorldInverse);
    const worldToShadow = new THREE.Matrix4().multiplyMatrices(SHADOW_BIAS_MAT, pcssVP);
    const worldToLight = new THREE.Matrix4().multiplyMatrices(LIGHT_SCALE_MAT, pcssVP);

    for (const m of this.avatarMaterials) {
      m.uniforms.uWorldToShadow.value.copy(worldToShadow);
      m.uniforms.uWorldToLight.value.copy(worldToLight);
      m.uniforms.uPcssSpotPosWS.value.copy(this.pcssCam.position);
    }

    // 2. World Shadow Ortho Capture Camera (matches MacaronWorldShadow.cs)
    const wsExtent = Math.max(avatarRadius * 1.65, 1.35);
    const wsNear = 0.02;
    const wsFar = Math.max(avatarRadius * 7.5, 8.5);
    // Keep elevation at least 14 deg so floor silhouettes don't stretch to infinity
    const wsDir = this.sunDirWS.clone();
    wsDir.y = Math.max(wsDir.y, 0.24);
    wsDir.normalize();

    const wsTarget = new THREE.Vector3(focusCenter.x, this.avatarMetrics.size.y * 0.45, focusCenter.z);
    this.wsCam.left = -wsExtent;
    this.wsCam.right = wsExtent;
    this.wsCam.top = wsExtent;
    this.wsCam.bottom = -wsExtent;
    this.wsCam.near = wsNear;
    this.wsCam.far = wsFar;
    this.wsCam.position.copy(wsTarget).addScaledVector(wsDir, avatarRadius * 2.2);
    this.wsCam.lookAt(wsTarget);
    this.wsCam.updateProjectionMatrix();
    this.wsCam.updateMatrixWorld(true);

    this.worldShadowMat.uniforms.uWsView.value.copy(this.wsCam.matrixWorldInverse);
    this.worldShadowMat.uniforms.uWsExtent.value = wsExtent;
    this.worldShadowMat.uniforms.uWsNear.value = wsNear;
    this.worldShadowMat.uniforms.uWsFar.value = wsFar;
  }

  setPassModeState(isVanilla) {
    const vanillaVal = isVanilla ? 1.0 : 0.0;
    const sheerOn = !isVanilla && Boolean(this.params.shEnable);
    const fakeShadowOn = !isVanilla && Boolean(this.params.shFakeShadow);
    const wsOn = !isVanilla && Boolean(this.params.wsEnable);

    for (const m of this.avatarMaterials) {
      m.uniforms.uVanillaMode.value = vanillaVal;
    }
    for (const m of this.outlineMaterials) {
      if (m.uniforms.uVanillaMode) m.uniforms.uVanillaMode.value = vanillaVal;
    }

    // Toggle front-bangs opaque stencil skip (NotEqual 24 when Sheer Hair is active, Always when off/Vanilla)
    // Keeping STENCIL_WORLD_SHADOW (128) in stencilRef so ReplaceStencilOp sets WS=1 and clears Face=0!
    for (const m of this.frontHairMainMats) {
      m.stencilFunc = sheerOn ? THREE.NotEqualStencilFunc : THREE.AlwaysStencilFunc;
      m.stencilRef = sheerOn ? (STENCIL_WORLD_SHADOW | STENCIL_MARKER | STENCIL_SEE) : STENCIL_WORLD_SHADOW;
      m.stencilFuncMask = sheerOn ? (STENCIL_MARKER | STENCIL_SEE) : 0xff;
    }
    for (const m of this.frontHairOutlineMats) {
      m.stencilFunc = sheerOn ? THREE.NotEqualStencilFunc : THREE.AlwaysStencilFunc;
      m.stencilRef = sheerOn ? (STENCIL_WORLD_SHADOW | STENCIL_MARKER | STENCIL_SEE) : STENCIL_WORLD_SHADOW;
      m.stencilFuncMask = sheerOn ? (STENCIL_MARKER | STENCIL_SEE) : 0xff;
    }

    for (const x of this.sheerMaskMeshes) x.mesh.visible = sheerOn;
    for (const x of this.sheerDepthMeshes) x.mesh.visible = sheerOn;
    for (const x of this.sheerTransMeshes) x.mesh.visible = sheerOn;
    for (const x of this.sheerFakeShadowMeshes) x.mesh.visible = fakeShadowOn;
    this.worldShadowMesh.visible = wsOn;
  }

  updatePerformanceGovernor(dt) {
    const frameMs = dt * 1000;
    this.emaFrameMs = this.emaFrameMs * 0.9 + Math.min(frameMs, 100) * 0.1;
    this.fpsAccumFrames++;
    this.fpsAccumTime += dt;

    if (this.fpsAccumTime >= 0.45) {
      const fps = Math.min(144, Math.round(this.fpsAccumFrames / this.fpsAccumTime));
      if (this.onFpsUpdate) this.onFpsUpdate(fps);
      this.fpsAccumFrames = 0;
      this.fpsAccumTime = 0;
    }

    if (this.perfSetting === 'auto') {
      this.governorCooldown -= dt;
      if (this.governorCooldown <= 0 && this.emaFrameMs > 23.5 && this.activeTier > 0) {
        this.activeTier--;
        this.governorCooldown = 2.5;
        this.allocateRenderTargets(false);
        this.syncAvatarUniforms();
        if (this.onQualityAutoStep) this.onQualityAutoStep(this.activeTier);
      }
    }
  }

  setPaused(paused) {
    this.paused = Boolean(paused);
    if (this.paused) {
      if (this.rafId) {
        cancelAnimationFrame(this.rafId);
        this.rafId = 0;
      }
      this.clock.getDelta();
    } else {
      this.clock.getDelta();
      this.handleResize();
      this.resumeLoop();
    }
  }

  resumeLoop() {
    if (this.disposed || this.paused || document.hidden || this.rafId || !this._tickFn) return;
    this.clock.getDelta();
    this.rafId = requestAnimationFrame(this._tickFn);
  }

  startLoop() {
    const tick = () => {
      this.rafId = 0;
      if (this.disposed || document.hidden || this.paused) {
        this.clock.getDelta();
        return;
      }

      const dt = Math.min(this.clock.getDelta(), 0.1);
      const elapsed = this.clock.elapsedTime;
      this.updatePerformanceGovernor(dt);

      // 1. Update skeletal animation, VRM springbones, and natural blinking
      if (this.mixer && this.poseMode === 'idle') {
        this.mixer.update(dt);
      }
      if (this.currentVrm && typeof this.currentVrm.update === 'function' && this.poseMode === 'idle') {
        this.currentVrm.update(dt);
      }
      if (this.blinkTargets.length > 0 && this.poseMode === 'idle') {
        this.blinkTimer -= dt;
        let blinkWeight = 0;
        if (this.blinkTimer <= 0) {
          const t = -this.blinkTimer;
          if (t < 0.16) {
            blinkWeight = Math.sin((t / 0.16) * Math.PI);
          } else {
            this.blinkTimer = 2.6 + Math.random() * 2.4;
          }
        }
        for (const bt of this.blinkTargets) {
          bt.mesh.morphTargetInfluences[bt.idx] = blinkWeight;
        }
      }

      // 2. Smooth camera tween (Scrollytelling chapter choreography)
      if (this.camTween && !this.userInteractingCamera) {
        this.camTween.elapsed += dt;
        const rawT = Math.min(1, this.camTween.elapsed / this.camTween.duration);
        const ease = 1 - Math.pow(1 - rawT, 3);
        this.camera.position.lerpVectors(this.camTween.startPos, this.camTween.endPos, ease);
        this.controls.target.lerpVectors(this.camTween.startTarget, this.camTween.endTarget, ease);
        this.camera.fov = THREE.MathUtils.lerp(this.camTween.startFov, this.camTween.endFov, ease);
        this.camera.updateProjectionMatrix();
        if (rawT >= 1) this.camTween = null;
      }
      this.controls.update();
      this.scene.updateMatrixWorld(true);

      // 3. Update interactive Contact Indent & Shadow Cameras
      this.updateIndentTargets(elapsed);
      this.updateShadowCameras();

      // Sync camera matrices into main & world-shadow uniforms
      for (const m of this.avatarMaterials) {
        m.uniforms.uCamProj.value.copy(this.camera.projectionMatrix);
        m.uniforms.uCamView.value.copy(this.camera.matrixWorldInverse);
      }
      this.worldShadowMat.uniforms.uCamProj.value.copy(this.camera.projectionMatrix);
      this.worldShadowMat.uniforms.uCamInvView.value.copy(this.camera.matrixWorld);

      // 4. Off-Screen Depth & Shadow Passes (run with lilMCR indent deformation enabled: uVanillaMode = 0)
      for (const m of this.outlineMaterials) {
        if (m.uniforms.uVanillaMode) m.uniforms.uVanillaMode.value = 0.0;
      }

      // Pass A: PCSS Dedicated Spot Shadow FBO
      if (this.params.pcssEnable) {
        this.renderer.setRenderTarget(this.pcssShadowRT);
        this.renderer.clear(true, true, false);
        this.renderer.render(this.scene, this.pcssCam);
      }

      // Pass B: World Shadow Orthographic Capture FBO
      if (this.params.wsEnable) {
        this.renderer.setRenderTarget(this.wsShadowRT);
        this.renderer.clear(true, true, false);
        this.renderer.render(this.scene, this.wsCam);
      }

      // Pass C: Camera Depth Prepass FBO (for GTAO / Ray March / SSAO / Soft SSAO / Contact Shadow / Depth Rim / World Shadow)
      this.depthPrepassCam.position.copy(this.camera.position);
      this.depthPrepassCam.quaternion.copy(this.camera.quaternion);
      this.depthPrepassCam.fov = this.camera.fov;
      this.depthPrepassCam.aspect = this.camera.aspect;
      this.depthPrepassCam.near = this.camera.near;
      this.depthPrepassCam.far = this.camera.far;
      this.depthPrepassCam.updateProjectionMatrix();
      this.depthPrepassCam.updateMatrixWorld(true);

      this.renderer.setRenderTarget(this.camDepthRT);
      this.renderer.clear(true, true, false);
      this.renderer.render(this.scene, this.depthPrepassCam);

      // 5. Main Forward Canvas Pass (Hardware gl.scissor Split-Screen OR Full Stage)
      this.renderer.setRenderTarget(null);
      const cssW = Math.max(1, this.canvas.clientWidth || 800);
      const cssH = Math.max(1, this.canvas.clientHeight || 600);
      this.renderer.setViewport(0, 0, cssW, cssH);

      const env = LIGHTING_SCENES[this.envId] || LIGHTING_SCENES.studio;
      this.renderer.setClearColor(
        new THREE.Color(env.backdropTop[0], env.backdropTop[1], env.backdropTop[2]),
        1.0
      );

      if (this.splitEnabled) {
        const splitX = Math.round(cssW * this.splitRatio);
        this.renderer.setScissorTest(true);

        if (splitX > 0) {
          this.renderer.setScissor(0, 0, splitX, cssH);
          this.renderer.clear(true, true, true);
          this.setPassModeState(true); // Left: Base lilToon
          this.renderer.render(this.scene, this.camera);
        }

        if (cssW - splitX > 0) {
          this.renderer.setScissor(splitX, 0, cssW - splitX, cssH);
          this.renderer.clear(true, true, true);
          this.setPassModeState(false); // Right: lilMCR Full Stack
          this.renderer.render(this.scene, this.camera);
        }

        this.renderer.setScissorTest(false);
      } else {
        this.renderer.setScissorTest(false);
        this.renderer.clear(true, true, true);
        this.setPassModeState(false);
        this.renderer.render(this.scene, this.camera);
      }

      if (!this.disposed && !this.paused && !document.hidden) {
        this.rafId = requestAnimationFrame(tick);
      }
    };

    this._tickFn = tick;
    this._onVisibilityChange = () => {
      if (document.hidden) {
        if (this.rafId) {
          cancelAnimationFrame(this.rafId);
          this.rafId = 0;
        }
      } else {
        this.resumeLoop();
      }
    };
    document.addEventListener('visibilitychange', this._onVisibilityChange);
    this.resumeLoop();
  }

  dispose() {
    this.disposed = true;
    if (this.rafId) {
      cancelAnimationFrame(this.rafId);
      this.rafId = 0;
    }
    if (this._onVisibilityChange) {
      document.removeEventListener('visibilitychange', this._onVisibilityChange);
      this._onVisibilityChange = null;
    }
    this.resizeObserver.disconnect();
    this.disposeCurrentAvatar();
    this.controls.dispose();

    for (const rt of [this.camDepthRT, this.pcssShadowRT, this.wsShadowRT]) {
      if (rt) {
        rt.depthTexture?.dispose();
        rt.dispose();
      }
    }
    for (const tex of this.detailTextures.values()) tex.dispose();
    this.whiteTex.dispose();
    this.flatNormalTex.dispose();
    if (this.blueNoiseTex) this.blueNoiseTex.dispose();
    this.studioMesh.geometry.dispose();
    this.studioMat.dispose();
    this.studioDepthMat.dispose();
    this.worldShadowMesh.geometry.dispose();
    this.worldShadowMat.dispose();
    this.contactRing.geometry.dispose();
    this.contactRing.material.dispose();
    this.renderer.dispose();
  }
}
