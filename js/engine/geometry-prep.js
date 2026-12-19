// Geometry preparation for lilMCR WebGL2 Lab:
// 1. Tangent-space generation (aMcrTangent) guaranteed on all meshes
// 2. Unified welded smooth normal baking into octahedral UV6 (aMcrUv6), matching SmoothNormalBaker.cs
// 3. Head-forward tangent-frame attribute (aMcrHeadFwd), matching HairBuilder.cs (TEXCOORD7)
// 4. Semantic submesh classification & fallback eye/bangs extraction for Unity-Chan FBX and user .vrm / .glb models

import * as THREE from 'three';

const _v0 = new THREE.Vector3();
const _v1 = new THREE.Vector3();
const _v2 = new THREE.Vector3();
const _e1 = new THREE.Vector3();
const _e2 = new THREE.Vector3();
const _fn = new THREE.Vector3();
const _n = new THREE.Vector3();
const _t = new THREE.Vector3();
const _b = new THREE.Vector3();
const _mat3 = new THREE.Matrix3();
const _mat4 = new THREE.Matrix4();

function octEncodeTS(nx, ny, nz) {
  const l1 = Math.abs(nx) + Math.abs(ny) + Math.abs(nz);
  if (l1 < 1e-9) return [0, 0];
  let ox = nx / l1;
  let oy = ny / l1;
  if (nz < 0) {
    const tx = (1.0 - Math.abs(oy)) * (ox >= 0.0 ? 1.0 : -1.0);
    const ty = (1.0 - Math.abs(ox)) * (oy >= 0.0 ? 1.0 : -1.0);
    ox = tx;
    oy = ty;
  }
  return [Math.max(-1, Math.min(1, ox)), Math.max(-1, Math.min(1, oy))];
}

function cornerAngle(ax, ay, az, bx, by, bz) {
  const la = Math.hypot(ax, ay, az);
  const lb = Math.hypot(bx, by, bz);
  if (la < 1e-10 || lb < 1e-10) return 0.0;
  const c = Math.max(-1.0, Math.min(1.0, (ax * bx + ay * by + az * bz) / (la * lb)));
  return Math.acos(c);
}

/**
 * Ensures geometry has normals, UVs, and a valid 4-component `aMcrTangent` attribute.
 */
export function ensureGeometryTangents(geometry) {
  if (!geometry.attributes.position) return;
  const vCount = geometry.attributes.position.count;

  if (!geometry.attributes.normal) {
    geometry.computeVertexNormals();
  }
  if (!geometry.attributes.uv) {
    const uvArr = new Float32Array(vCount * 2);
    geometry.setAttribute('uv', new THREE.BufferAttribute(uvArr, 2));
  }

  if (geometry.attributes.aMcrTangent && geometry.attributes.aMcrTangent.count === vCount) {
    return;
  }

  if (geometry.attributes.tangent && geometry.attributes.tangent.count === vCount) {
    const src = geometry.attributes.tangent;
    const dst = new Float32Array(vCount * 4);
    for (let i = 0; i < vCount; i++) {
      dst[i * 4 + 0] = src.getX(i);
      dst[i * 4 + 1] = src.getY(i);
      dst[i * 4 + 2] = src.getZ(i);
      dst[i * 4 + 3] = src.itemSize >= 4 ? src.getW(i) : 1.0;
    }
    geometry.setAttribute('aMcrTangent', new THREE.BufferAttribute(dst, 4));
    return;
  }

  // Lengyel tangent space accumulation supporting both indexed and non-indexed geometries
  const pos = geometry.attributes.position;
  const nrm = geometry.attributes.normal;
  const uv = geometry.attributes.uv;
  const index = geometry.index;

  const tan1 = new Float32Array(vCount * 3);
  const tan2 = new Float32Array(vCount * 3);
  const triCount = index ? Math.floor(index.count / 3) : Math.floor(vCount / 3);

  for (let t = 0; t < triCount; t++) {
    const i0 = index ? index.getX(t * 3 + 0) : t * 3 + 0;
    const i1 = index ? index.getX(t * 3 + 1) : t * 3 + 1;
    const i2 = index ? index.getX(t * 3 + 2) : t * 3 + 2;

    const x1 = pos.getX(i1) - pos.getX(i0);
    const y1 = pos.getY(i1) - pos.getY(i0);
    const z1 = pos.getZ(i1) - pos.getZ(i0);
    const x2 = pos.getX(i2) - pos.getX(i0);
    const y2 = pos.getY(i2) - pos.getY(i0);
    const z2 = pos.getZ(i2) - pos.getZ(i0);

    const s1 = uv.getX(i1) - uv.getX(i0);
    const t1 = uv.getY(i1) - uv.getY(i0);
    const s2 = uv.getX(i2) - uv.getX(i0);
    const t2 = uv.getY(i2) - uv.getY(i0);

    const det = s1 * t2 - s2 * t1;
    if (Math.abs(det) < 1e-10) continue;
    const r = 1.0 / det;

    const sx = (t2 * x1 - t1 * x2) * r;
    const sy = (t2 * y1 - t1 * y2) * r;
    const sz = (t2 * z1 - t1 * z2) * r;

    const tx = (s1 * x2 - s2 * x1) * r;
    const ty = (s1 * y2 - s2 * y1) * r;
    const tz = (s1 * z2 - s2 * z1) * r;

    for (const iv of [i0, i1, i2]) {
      tan1[iv * 3 + 0] += sx;
      tan1[iv * 3 + 1] += sy;
      tan1[iv * 3 + 2] += sz;
      tan2[iv * 3 + 0] += tx;
      tan2[iv * 3 + 1] += ty;
      tan2[iv * 3 + 2] += tz;
    }
  }

  const outTan = new Float32Array(vCount * 4);
  for (let i = 0; i < vCount; i++) {
    _n.set(nrm.getX(i), nrm.getY(i), nrm.getZ(i));
    if (_n.lengthSq() < 1e-12) _n.set(0, 1, 0);
    else _n.normalize();

    _t.set(tan1[i * 3], tan1[i * 3 + 1], tan1[i * 3 + 2]);
    // Gram-Schmidt orthogonalize
    _t.addScaledVector(_n, -_n.dot(_t));
    if (_t.lengthSq() < 1e-10) {
      // Fallback orthogonal tangent for degenerate UV vertices
      if (Math.abs(_n.y) < 0.95) _t.set(0, 1, 0).cross(_n).normalize();
      else _t.set(1, 0, 0).cross(_n).normalize();
    } else {
      _t.normalize();
    }

    _b.crossVectors(_n, _t);
    const t2x = tan2[i * 3], t2y = tan2[i * 3 + 1], t2z = tan2[i * 3 + 2];
    const w = (_b.x * t2x + _b.y * t2y + _b.z * t2z) < 0.0 ? -1.0 : 1.0;

    outTan[i * 4 + 0] = _t.x;
    outTan[i * 4 + 1] = _t.y;
    outTan[i * 4 + 2] = _t.z;
    outTan[i * 4 + 3] = w;
  }

  geometry.setAttribute('aMcrTangent', new THREE.BufferAttribute(outTan, 4));
}

/**
 * Unified welded smooth normal baker matching `SmoothNormalBaker.cs` (lilMCR_Indent).
 * Welds coincidental bind-pose / root-space vertices across a group of meshes (e.g. split face + neck submeshes)
 * using 0.1 mm quantization (`10000`), accumulates area * corner-angle face normals, and encodes into tangent-space octahedral `aMcrUv6`.
 */
export function bakeUnifiedSmoothNormalsUV6(meshes, avatarRoot) {
  if (!meshes || !meshes.length) return;
  avatarRoot.updateMatrixWorld(true);
  const invRoot = _mat4.copy(avatarRoot.matrixWorld).invert();

  const entries = [];
  const weldedAccum = new Map();
  const QUANT = 10000;

  for (const mesh of meshes) {
    const geom = mesh.geometry;
    if (!geom || !geom.attributes.position) continue;
    ensureGeometryTangents(geom);

    // Transform from geometry object space into avatar root space
    const meshToRoot = new THREE.Matrix4().multiplyMatrices(invRoot, mesh.matrixWorld);
    const rootToMeshDir = new THREE.Matrix3().getNormalMatrix(meshToRoot).invert();
    const pos = geom.attributes.position;
    const vCount = pos.count;
    const keys = new Array(vCount);
    const rootPos = new Float32Array(vCount * 3);

    for (let i = 0; i < vCount; i++) {
      _v0.set(pos.getX(i), pos.getY(i), pos.getZ(i)).applyMatrix4(meshToRoot);
      rootPos[i * 3 + 0] = _v0.x;
      rootPos[i * 3 + 1] = _v0.y;
      rootPos[i * 3 + 2] = _v0.z;
      const kx = Math.round(_v0.x * QUANT);
      const ky = Math.round(_v0.y * QUANT);
      const kz = Math.round(_v0.z * QUANT);
      const key = `${kx}_${ky}_${kz}`;
      keys[i] = key;
      if (!weldedAccum.has(key)) weldedAccum.set(key, [0, 0, 0]);
    }

    const index = geom.index;
    const triCount = index ? Math.floor(index.count / 3) : Math.floor(vCount / 3);
    for (let t = 0; t < triCount; t++) {
      const i0 = index ? index.getX(t * 3 + 0) : t * 3 + 0;
      const i1 = index ? index.getX(t * 3 + 1) : t * 3 + 1;
      const i2 = index ? index.getX(t * 3 + 2) : t * 3 + 2;

      _v0.set(rootPos[i0 * 3], rootPos[i0 * 3 + 1], rootPos[i0 * 3 + 2]);
      _v1.set(rootPos[i1 * 3], rootPos[i1 * 3 + 1], rootPos[i1 * 3 + 2]);
      _v2.set(rootPos[i2 * 3], rootPos[i2 * 3 + 1], rootPos[i2 * 3 + 2]);

      _e1.subVectors(_v1, _v0);
      _e2.subVectors(_v2, _v0);
      _fn.crossVectors(_e1, _e2); // length is 2 * triangle area (area-weighted!)
      const fnLen2 = _fn.lengthSq();
      if (fnLen2 < 1e-18) continue;

      const a0 = cornerAngle(_v1.x - _v0.x, _v1.y - _v0.y, _v1.z - _v0.z, _v2.x - _v0.x, _v2.y - _v0.y, _v2.z - _v0.z);
      const a1 = cornerAngle(_v2.x - _v1.x, _v2.y - _v1.y, _v2.z - _v1.z, _v0.x - _v1.x, _v0.y - _v1.y, _v0.z - _v1.z);
      const a2 = cornerAngle(_v0.x - _v2.x, _v0.y - _v2.y, _v0.z - _v2.z, _v1.x - _v2.x, _v1.y - _v2.y, _v1.z - _v2.z);

      const acc0 = weldedAccum.get(keys[i0]);
      acc0[0] += _fn.x * a0; acc0[1] += _fn.y * a0; acc0[2] += _fn.z * a0;

      const acc1 = weldedAccum.get(keys[i1]);
      acc1[0] += _fn.x * a1; acc1[1] += _fn.y * a1; acc1[2] += _fn.z * a1;

      const acc2 = weldedAccum.get(keys[i2]);
      acc2[0] += _fn.x * a2; acc2[1] += _fn.y * a2; acc2[2] += _fn.z * a2;
    }

    entries.push({ geom, keys, rootToMeshDir });
  }

  // Encode welded smooth normals into each vertex's tangent frame (aMcrUv6)
  const processedGeoms = new Set();
  for (const { geom, keys, rootToMeshDir } of entries) {
    if (processedGeoms.has(geom)) continue;
    processedGeoms.add(geom);

    const nrm = geom.attributes.normal;
    const tan = geom.attributes.aMcrTangent;
    const vCount = nrm.count;
    const uv6 = new Float32Array(vCount * 2);

    for (let i = 0; i < vCount; i++) {
      _n.set(nrm.getX(i), nrm.getY(i), nrm.getZ(i));
      if (_n.lengthSq() < 1e-12) _n.set(0, 1, 0);
      else _n.normalize();

      _t.set(tan.getX(i), tan.getY(i), tan.getZ(i));
      _t.addScaledVector(_n, -_n.dot(_t));
      if (_t.lengthSq() < 1e-12) {
        uv6[i * 2] = 0;
        uv6[i * 2 + 1] = 0;
        continue;
      }
      _t.normalize();
      const tw = tan.getW(i) >= 0.0 ? 1.0 : -1.0;
      _b.crossVectors(_n, _t).multiplyScalar(tw);

      const acc = weldedAccum.get(keys[i]);
      if (acc && (acc[0] * acc[0] + acc[1] * acc[1] + acc[2] * acc[2]) > 1e-16) {
        _fn.set(acc[0], acc[1], acc[2]).applyMatrix3(rootToMeshDir);
        if (_fn.lengthSq() > 1e-12) _fn.normalize();
        else _fn.copy(_n);
      } else {
        _fn.copy(_n);
      }

      const sx = _fn.dot(_t);
      const sy = _fn.dot(_b);
      const sz = _fn.dot(_n);
      const [ox, oy] = octEncodeTS(sx, sy, sz);
      uv6[i * 2 + 0] = ox;
      uv6[i * 2 + 1] = oy;
    }

    geom.setAttribute('aMcrUv6', new THREE.BufferAttribute(uv6, 2));
  }
}

/**
 * Encodes the avatar's head-forward world vector into each vertex's tangent frame (`aMcrHeadFwd`),
 * matching `HairBuilder.cs` (`TEXCOORD7`) so `MacaronHairMask` side-angle fade turns with the animated head.
 */
export function bakeHeadForwardAttribute(meshes, forwardWS) {
  const fwd = forwardWS.clone().normalize();
  const invDir = new THREE.Matrix3();
  const processed = new Set();

  for (const mesh of meshes) {
    const geom = mesh.geometry;
    if (!geom || processed.has(geom)) continue;
    processed.add(geom);
    ensureGeometryTangents(geom);

    mesh.updateMatrixWorld(true);
    invDir.setFromMatrix4(mesh.matrixWorld).invert();
    const fwdOS = _fn.copy(fwd).applyMatrix3(invDir).normalize();

    const nrm = geom.attributes.normal;
    const tan = geom.attributes.aMcrTangent;
    const vCount = nrm.count;
    const out = new Float32Array(vCount * 3);

    for (let i = 0; i < vCount; i++) {
      _n.set(nrm.getX(i), nrm.getY(i), nrm.getZ(i)).normalize();
      _t.set(tan.getX(i), tan.getY(i), tan.getZ(i));
      _t.addScaledVector(_n, -_n.dot(_t));
      if (_t.lengthSq() > 1e-12) _t.normalize();
      else _t.set(1, 0, 0);
      const tw = tan.getW(i) >= 0.0 ? 1.0 : -1.0;
      _b.crossVectors(_n, _t).multiplyScalar(tw);

      out[i * 3 + 0] = fwdOS.dot(_t);
      out[i * 3 + 1] = fwdOS.dot(_b);
      out[i * 3 + 2] = fwdOS.dot(_n);
    }

    geom.setAttribute('aMcrHeadFwd', new THREE.BufferAttribute(out, 3));
  }
}

/**
 * Classifies a mesh + material slot into lilMCR semantic categories.
 */
export function classifyAvatarSlot(meshName, matName) {
  const m = (meshName || '').toLowerCase();
  const mt = (matName || '').toLowerCase();

  // Helper / locator / invisible meshes
  if (mt === 'left' || mt === 'right' || m === 'lookpos' || m === 'lookatpos' || m === 'jumppos' || m === 'frontpos' || m === 'campos') {
    return 'hidden';
  }

  // Transparent cheek blush overlay
  if (m === 'cheek' || mt.includes('cheek') || mt.includes('blush')) {
    return 'cheek';
  }

  // Dedicated Eye Sclera / Iris / Highlight
  if (
    m === 'eye_base_old' || m === 'eye_l_old' || m === 'eye_r_old' ||
    mt === 'eyebase' || mt.startsWith('eye_l') || mt.startsWith('eye_r') ||
    mt.includes('iris') || mt.includes('sclera') || mt.includes('eye_highlight') ||
    (/(^|[_\s.-])eye([_\s.-]|$)/.test(mt) && !mt.includes('lash') && !mt.includes('line') && !mt.includes('brow'))
  ) {
    return 'eye';
  }

  // Eyelashes & Eyebrows (receive SheerHair stencil mask!)
  if (
    m === 'el_def' || m === 'blw_def' ||
    mt === 'eyeline' || mt.includes('eyelash') || mt.includes('eyebrow') ||
    mt.includes('brow') || mt.includes('matsuge') || mt.includes('mayu')
  ) {
    return 'brow';
  }

  // Face skin (writes BitFace | BitMarker | BitWorldShadow)
  if (
    m === 'mth_def' || m === 'eye_def' || m === 'head_back' ||
    mt.startsWith('face') || mt.includes('kao')
  ) {
    return 'face';
  }

  // Body skin (neck, arms — note: in Unity-Chan, 'Leg' uses body.mat for stockings & shoes!)
  if (
    m === 'skin' ||
    mt.startsWith('skin') || mt.includes('karada') || mt.includes('hada')
  ) {
    return 'skin';
  }

  // Hair: distinguish Front Bangs (SheerHair target) vs Back / Twin-tails (stay opaque!)
  if (mt.includes('hair') || mt.includes('kami') || m.includes('hair') || m === 'tail' || m === 'tail_bottom') {
    // Accessories sharing hair/body material
    if (m === 'hairband' || m === 'hair_accce') return 'cloth';
    if (
      m === 'tail' || m === 'tail_bottom' ||
      m.includes('back') || m.includes('ponytail') || m.includes('twintail') || m.includes('ahoge') ||
      mt.includes('back') || mt.includes('tail')
    ) {
      return 'hairBack';
    }
    if (
      m === 'hair_front' || m === 'hair_frontside' ||
      m.includes('front') || m.includes('bang') || m.includes('mae') || m.includes('side')
    ) {
      return 'hairFront';
    }
    // Generic single-mesh hair (e.g. VRM): treated as hairCandidate and split/classified spatially
    return 'hairGeneric';
  }

  return 'cloth';
}

/**
 * Splits multi-material meshes (`Array.isArray(mesh.material)` with `geometry.groups`) into clean
 * single-material sibling `Mesh` / `SkinnedMesh` instances sharing vertex & morph buffers.
 * Essential for VRChat `.vrm` / `.glb` avatars (e.g. VRoid / Booth avatars combining Face + Iris + Brow + Body)
 * and multi-slot FBX meshes so each material slot receives accurate textures and Sheer Hair stencil passes.
 */
export function splitMultiMaterialMeshes(root) {
  const multiMeshes = [];
  root.traverse((obj) => {
    if ((obj.isMesh || obj.isSkinnedMesh) && Array.isArray(obj.material)) {
      multiMeshes.push(obj);
    }
  });

  const createdGeometries = [];

  for (const mesh of multiMeshes) {
    const mats = mesh.material;
    const geom = mesh.geometry;
    if (!geom || !mats || mats.length === 0) continue;

    if (mats.length === 1 || !geom.groups || geom.groups.length <= 1) {
      mesh.material = mats[0];
      continue;
    }

    // Group triangle indices by materialIndex
    const byMat = new Map();
    const indexAttr = geom.index;
    const vCount = geom.attributes.position ? geom.attributes.position.count : 0;
    if (vCount === 0) continue;

    for (const grp of geom.groups) {
      if (grp.count <= 0) continue;
      const mIdx = Math.max(0, Math.min(mats.length - 1, grp.materialIndex || 0));
      if (!byMat.has(mIdx)) byMat.set(mIdx, []);
      const bucket = byMat.get(mIdx);
      const end = grp.start + grp.count;
      if (indexAttr) {
        const maxEnd = Math.min(end, indexAttr.count);
        for (let k = grp.start; k < maxEnd; k++) {
          bucket.push(indexAttr.getX(k));
        }
      } else {
        const maxEnd = Math.min(end, vCount);
        for (let k = grp.start; k < maxEnd; k++) {
          bucket.push(k);
        }
      }
    }

    if (byMat.size <= 1) {
      const onlyIdx = byMat.keys().next().value ?? 0;
      mesh.material = mats[onlyIdx] || mats[0];
      geom.clearGroups();
      continue;
    }

    const parent = mesh.parent;
    if (!parent) continue;

    for (const [mIdx, indices] of byMat.entries()) {
      if (indices.length < 3) continue;
      const subGeom = new THREE.BufferGeometry();
      for (const [attrName, attr] of Object.entries(geom.attributes)) {
        subGeom.setAttribute(attrName, attr);
      }
      if (geom.morphAttributes) {
        for (const [mName, mArr] of Object.entries(geom.morphAttributes)) {
          subGeom.morphAttributes[mName] = mArr;
        }
        subGeom.morphTargetsRelative = geom.morphTargetsRelative;
      }

      const idxArray = vCount > 65535 ? new Uint32Array(indices) : new Uint16Array(indices);
      subGeom.setIndex(new THREE.BufferAttribute(idxArray, 1));
      createdGeometries.push(subGeom);

      const subMat = mats[mIdx] || mats[0];
      let subMesh;
      if (mesh.isSkinnedMesh) {
        subMesh = new THREE.SkinnedMesh(subGeom, subMat);
        subMesh.bind(mesh.skeleton, mesh.bindMatrix);
      } else {
        subMesh = new THREE.Mesh(subGeom, subMat);
      }
      if (mesh.morphTargetInfluences) {
        subMesh.morphTargetInfluences = mesh.morphTargetInfluences;
        subMesh.morphTargetDictionary = mesh.morphTargetDictionary;
      }
      subMesh.name = mesh.name;
      subMesh.position.copy(mesh.position);
      subMesh.quaternion.copy(mesh.quaternion);
      subMesh.scale.copy(mesh.scale);
      parent.add(subMesh);
    }

    parent.remove(mesh);
  }

  return createdGeometries;
}

/**
 * Finds the head bone and computes avatar bounds, center, and head focus target.
 */
export function analyzeAvatarStructure(root) {
  root.updateMatrixWorld(true);
  const box = new THREE.Box3();
  const meshes = [];
  let headBone = null;

  root.traverse((obj) => {
    if ((obj.isBone || obj.isObject3D) && !headBone) {
      const n = (obj.name || '').toLowerCase();
      if (n === 'character1_head' || n === 'head' || n === 'j_bip_c_head' || /(^|[_\s.:])head$/i.test(obj.name || '')) {
        headBone = obj;
      }
    }
    if (obj.isMesh || obj.isSkinnedMesh) {
      meshes.push(obj);
    }
  });

  // Compute world bounding box accurately from vertex positions
  for (const mesh of meshes) {
    const geom = mesh.geometry;
    if (!geom || !geom.attributes.position) continue;
    const n = classifyAvatarSlot(mesh.name, Array.isArray(mesh.material) ? mesh.material[0]?.name : mesh.material?.name);
    if (n === 'hidden') continue;
    geom.computeBoundingBox();
    if (geom.boundingBox) {
      const b = geom.boundingBox.clone().applyMatrix4(mesh.matrixWorld);
      box.union(b);
    }
  }

  if (box.isEmpty()) {
    box.min.set(-0.5, 0, -0.5);
    box.max.set(0.5, 1.55, 0.5);
  }

  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  box.getCenter(center);

  const headPos = new THREE.Vector3(center.x, box.min.y + size.y * 0.84, center.z);
  if (headBone) {
    headBone.getWorldPosition(headPos);
    // Lift slightly from neck/head pivot to eye level
    headPos.y += size.y * 0.045;
  }

  return { box, size, center, headPos, headBone, meshes };
}

/**
 * For dropped .vrm / .glb models where eyes/brows may be merged into the face mesh (no separate eye/brow slots),
 * builds a lightweight stencil proxy geometry around the eye band in front of the head so Sheer Hair still reveals eyes cleanly.
 */
export function extractEyeBandProxyIfNeeded(faceMeshes, headPos, forwardWS) {
  if (!faceMeshes || !faceMeshes.length) return null;
  const srcMesh = faceMeshes[0];
  const geom = srcMesh.geometry;
  if (!geom || !geom.attributes.position) return null;

  srcMesh.updateMatrixWorld(true);
  const pos = geom.attributes.position;
  const nrm = geom.attributes.normal;
  const index = geom.index;
  const triCount = index ? Math.floor(index.count / 3) : Math.floor(pos.count / 3);
  const pickedTris = [];

  for (let t = 0; t < triCount; t++) {
    const i0 = index ? index.getX(t * 3 + 0) : t * 3 + 0;
    const i1 = index ? index.getX(t * 3 + 1) : t * 3 + 1;
    const i2 = index ? index.getX(t * 3 + 2) : t * 3 + 2;

    _v0.set(pos.getX(i0), pos.getY(i0), pos.getZ(i0)).applyMatrix4(srcMesh.matrixWorld);
    _v1.set(pos.getX(i1), pos.getY(i1), pos.getZ(i1)).applyMatrix4(srcMesh.matrixWorld);
    _v2.set(pos.getX(i2), pos.getY(i2), pos.getZ(i2)).applyMatrix4(srcMesh.matrixWorld);

    const cx = (_v0.x + _v1.x + _v2.x) / 3 - headPos.x;
    const cy = (_v0.y + _v1.y + _v2.y) / 3 - headPos.y;
    const cz = (_v0.z + _v1.z + _v2.z) / 3 - headPos.z;
    const fwdDist = cx * forwardWS.x + cy * forwardWS.y + cz * forwardWS.z;

    // Eye & brow horizontal band on the front of the face
    if (fwdDist > 0.025 && Math.abs(cx) > 0.008 && Math.abs(cx) < 0.072 && cy > -0.028 && cy < 0.036) {
      if (nrm) {
        _n.set(nrm.getX(i0), nrm.getY(i0), nrm.getZ(i0)).transformDirection(srcMesh.matrixWorld);
        if (_n.dot(forwardWS) < 0.15) continue;
      }
      pickedTris.push(i0, i1, i2);
    }
  }

  if (pickedTris.length < 12) return null;
  const subGeom = geom.clone();
  subGeom.setIndex(pickedTris);
  subGeom.clearGroups();
  return { sourceMesh: srcMesh, geometry: subGeom };
}
