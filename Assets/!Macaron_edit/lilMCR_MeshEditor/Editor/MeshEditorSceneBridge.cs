using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace liltoon_MCR.MeshEditor
{
    /// <summary>
    /// Handles 3D Scene View raycasting, baked world-space geometry caching, and live 3D highlight overlays
    /// for bidirectional Scene ↔ UV selection synchronization.
    /// </summary>
    internal sealed class MeshEditorSceneBridge : IDisposable
    {
        private Renderer cachedRenderer;
        private Mesh cachedMesh;
        private Vector3[] worldVerts;
        private int[] slotIndices;
        private Bounds worldBounds;
        // Bounds of every 64 triangles in a row, so that a ray only looks at the few it can hit.
        private const int BlockSize = 64;
        private Vector3[] blockMin, blockMax;
        private bool blocksDirty = true;
        private Mesh bakeTempMesh;
        private List<Vector3> bakedVertsScratch;
        private Renderer lastBakeTarget;
        private Mesh lastBakeMesh;
        private int lastPreviewGeomRev = -1;
        private Matrix4x4 lastRendererMatrix;
        private Matrix4x4[] lastBoneSig;
        private float[] lastBlendSig;
        private Material overlayMat;

        public bool HasValidGeometry
        {
            get { return cachedRenderer != null && worldVerts != null && slotIndices != null && slotIndices.Length >= 3; }
        }

        public void Bind(Renderer renderer, Mesh mesh, int[] submeshTris)
        {
            cachedRenderer = renderer;
            cachedMesh = mesh;
            slotIndices = submeshTris;
            lastBakeTarget = null;
            lastBakeMesh = null;
            lastPreviewGeomRev = -1;
            lastRendererMatrix = Matrix4x4.zero;
            lastBoneSig = null;
            lastBlendSig = null;
            RefreshWorldCache(true);
        }

        public void Clear()
        {
            cachedRenderer = null;
            cachedMesh = null;
            worldVerts = null;
            slotIndices = null;
            lastBakeTarget = null;
            lastBakeMesh = null;
            lastPreviewGeomRev = -1;
            lastBoneSig = null;
            lastBlendSig = null;
        }

        public void RefreshWorldCache(bool force = false)
        {
            if (cachedRenderer == null || cachedMesh == null || slotIndices == null || slotIndices.Length == 0)
            {
                worldVerts = null;
                return;
            }

            liltoon_MCR.MacaronCore.TryResolvePreviewVertexGeometry(
                cachedRenderer,
                cachedMesh,
                out Renderer target,
                out Mesh targetMesh,
                allowAppendedVertices: true);
            if (target == null || targetMesh == null)
            {
                target = cachedRenderer;
                targetMesh = cachedMesh;
            }
            int geomRev = liltoon_MCR.MacaronCore.PreviewGeometryRevision;
            if (target != lastBakeTarget || targetMesh != lastBakeMesh || geomRev != lastPreviewGeomRev) force = true;

            if (target is SkinnedMeshRenderer smr)
            {
                // Full bone matrices (rotation and scale too) and BlendShape weights decide whether to re-bake.
                Transform[] bones = smr.bones;
                bool boneChanged = force || lastBoneSig == null || bones == null || lastBoneSig.Length != bones.Length;
                if (!boneChanged && bones != null)
                {
                    for (int i = 0; i < bones.Length; i++)
                    {
                        Matrix4x4 m = bones[i] != null ? bones[i].localToWorldMatrix : Matrix4x4.zero;
                        if (lastBoneSig[i] != m) { boneChanged = true; break; }
                    }
                }
                int bsCount = targetMesh.blendShapeCount;
                if (!boneChanged)
                {
                    if (lastBlendSig == null || lastBlendSig.Length != bsCount) boneChanged = true;
                    else
                    {
                        for (int i = 0; i < bsCount; i++)
                        {
                            if (lastBlendSig[i] != smr.GetBlendShapeWeight(i)) { boneChanged = true; break; }
                        }
                    }
                }
                Matrix4x4 rMat = smr.transform.localToWorldMatrix;
                if (!boneChanged && rMat == lastRendererMatrix && worldVerts != null && worldVerts.Length == targetMesh.vertexCount)
                    return;

                lastBakeTarget = target;
                lastBakeMesh = targetMesh;
                lastPreviewGeomRev = geomRev;
                lastRendererMatrix = rMat;
                if (bones != null)
                {
                    if (lastBoneSig == null || lastBoneSig.Length != bones.Length) lastBoneSig = new Matrix4x4[bones.Length];
                    for (int i = 0; i < bones.Length; i++)
                        lastBoneSig[i] = bones[i] != null ? bones[i].localToWorldMatrix : Matrix4x4.zero;
                }
                if (lastBlendSig == null || lastBlendSig.Length != bsCount) lastBlendSig = new float[bsCount];
                for (int i = 0; i < bsCount; i++) lastBlendSig[i] = smr.GetBlendShapeWeight(i);

                if (bakeTempMesh == null) bakeTempMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                // useScale=false bakes skinned positions with the renderer's lossyScale already applied,
                // so only rotation & translation remain. (useScale=true divides that scale back out and
                // put the overlay at the scale-1 position whenever the avatar or renderer was scaled.)
                smr.BakeMesh(bakeTempMesh, false);
                if (bakedVertsScratch == null) bakedVertsScratch = new List<Vector3>(bakeTempMesh.vertexCount);
                else bakedVertsScratch.Clear();
                bakeTempMesh.GetVertices(bakedVertsScratch);
                int vCount = bakedVertsScratch.Count;
                if (worldVerts == null || worldVerts.Length != vCount) worldVerts = new Vector3[vCount];

                Matrix4x4 tr = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                for (int i = 0; i < vCount; i++) worldVerts[i] = tr.MultiplyPoint3x4(bakedVertsScratch[i]);
            }
            else
            {
                Matrix4x4 l2w = target.transform.localToWorldMatrix;
                if (!force && l2w == lastRendererMatrix && worldVerts != null && worldVerts.Length == targetMesh.vertexCount)
                    return;

                lastBakeTarget = target;
                lastBakeMesh = targetMesh;
                lastPreviewGeomRev = geomRev;
                lastRendererMatrix = l2w;
                if (bakedVertsScratch == null) bakedVertsScratch = new List<Vector3>(targetMesh.vertexCount);
                else bakedVertsScratch.Clear();
                targetMesh.GetVertices(bakedVertsScratch);
                int vCount = bakedVertsScratch.Count;
                if (worldVerts == null || worldVerts.Length != vCount) worldVerts = new Vector3[vCount];
                for (int i = 0; i < vCount; i++) worldVerts[i] = l2w.MultiplyPoint3x4(bakedVertsScratch[i]);
            }

            blocksDirty = true;
            if (worldVerts.Length > 0)
            {
                Bounds b = new Bounds(worldVerts[slotIndices[0]], Vector3.zero);
                for (int i = 1; i < slotIndices.Length; i++)
                {
                    int idx = slotIndices[i];
                    if ((uint)idx < (uint)worldVerts.Length) b.Encapsulate(worldVerts[idx]);
                }
                b.Expand(0.01f);
                worldBounds = b;
            }
        }

        private void BuildBlocks()
        {
            int triCount = slotIndices.Length / 3, blocks = (triCount + BlockSize - 1) / BlockSize;
            if (blockMin == null || blockMin.Length != blocks) { blockMin = new Vector3[blocks]; blockMax = new Vector3[blocks]; }
            for (int b = 0; b < blocks; b++)
            {
                float x0 = float.PositiveInfinity, y0 = x0, z0 = x0, x1 = float.NegativeInfinity, y1 = x1, z1 = x1;
                for (int i = b * BlockSize * 3, end = Math.Min(i + BlockSize * 3, triCount * 3); i < end; i++)
                {
                    int idx = slotIndices[i];
                    if ((uint)idx >= (uint)worldVerts.Length) continue;
                    Vector3 v = worldVerts[idx];
                    if (v.x < x0) x0 = v.x; if (v.x > x1) x1 = v.x;
                    if (v.y < y0) y0 = v.y; if (v.y > y1) y1 = v.y;
                    if (v.z < z0) z0 = v.z; if (v.z > z1) z1 = v.z;
                }
                // The triangle test accepts a hit slightly outside its edges.
                float pad = 1e-3f + 1e-3f * ((x1 - x0) + (y1 - y0) + (z1 - z0));
                blockMin[b] = new Vector3(x0 - pad, y0 - pad, z0 - pad);
                blockMax[b] = new Vector3(x1 + pad, y1 + pad, z1 + pad);
            }
            blocksDirty = false;
        }

        private static bool RayHitsBox(Vector3 o, Vector3 d, Vector3 min, Vector3 max)
        {
            float near = 0f, far = float.PositiveInfinity;
            return ClipAxis(o.x, d.x, min.x, max.x, ref near, ref far)
                && ClipAxis(o.y, d.y, min.y, max.y, ref near, ref far)
                && ClipAxis(o.z, d.z, min.z, max.z, ref near, ref far);
        }

        private static bool ClipAxis(float o, float d, float min, float max, ref float near, ref float far)
        {
            if (Mathf.Abs(d) < 1e-7f) return o >= min && o <= max;
            float a = (min - o) / d, b = (max - o) / d;
            if (a > b) { float swap = a; a = b; b = swap; }
            if (a > near) near = a;
            if (b < far) far = b;
            return near <= far;
        }

        public bool PickTriangle(Ray ray, out int hitTriIndex)
        {
            hitTriIndex = -1;
            RefreshWorldCache();
            if (!HasValidGeometry) return false;
            if (!worldBounds.IntersectRay(ray)) return false;
            if (blocksDirty) BuildBlocks();

            Vector3 origin = ray.origin, direction = ray.direction;
            int triCount = slotIndices.Length / 3;
            float bestFrontDist = float.MaxValue;
            float bestAnyDist = float.MaxValue;
            int bestFrontTri = -1;
            int bestAnyTri = -1;

            for (int t = 0; t < triCount; t++)
            {
                if (t % BlockSize == 0 && !RayHitsBox(origin, direction, blockMin[t / BlockSize], blockMax[t / BlockSize])) { t += BlockSize - 1; continue; }
                int i0 = slotIndices[t * 3];
                int i1 = slotIndices[t * 3 + 1];
                int i2 = slotIndices[t * 3 + 2];
                if ((uint)i0 >= (uint)worldVerts.Length || (uint)i1 >= (uint)worldVerts.Length || (uint)i2 >= (uint)worldVerts.Length)
                    continue;

                Vector3 v0 = worldVerts[i0];
                Vector3 v1 = worldVerts[i1];
                Vector3 v2 = worldVerts[i2];

                if (!RayTriangleIntersect(ray, v0, v1, v2, out float dist, out bool frontFacing)) continue;
                if (frontFacing && dist < bestFrontDist)
                {
                    bestFrontDist = dist;
                    bestFrontTri = t;
                }
                if (dist < bestAnyDist)
                {
                    bestAnyDist = dist;
                    bestAnyTri = t;
                }
            }

            hitTriIndex = bestFrontTri >= 0 ? bestFrontTri : bestAnyTri;
            return hitTriIndex >= 0;
        }

        public bool ComputeSelectionBounds(bool[] selected, out Bounds bounds)
        {
            bounds = default;
            RefreshWorldCache();
            if (!HasValidGeometry || selected == null) return false;

            int triCount = Mathf.Min(selected.Length, slotIndices.Length / 3);
            bool any = false;
            for (int t = 0; t < triCount; t++)
            {
                if (!selected[t]) continue;
                for (int k = 0; k < 3; k++)
                {
                    int idx = slotIndices[t * 3 + k];
                    if ((uint)idx >= (uint)worldVerts.Length) continue;
                    Vector3 p = worldVerts[idx];
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                    else bounds.Encapsulate(p);
                }
            }
            if (any) bounds.Expand(0.02f);
            return any;
        }

        public void DrawSceneOverlay(Camera cam, bool[] selected, HashSet<int> hoveredGroup)
        {
            if (cam == null || !HasValidGeometry) return;
            int triCount = slotIndices.Length / 3;
            bool anySelected = false;
            if (selected != null)
            {
                int limit = Mathf.Min(selected.Length, triCount);
                for (int t = 0; t < limit; t++) { if (selected[t]) { anySelected = true; break; } }
            }
            bool anyHover = hoveredGroup != null && hoveredGroup.Count > 0;
            if (!anySelected && !anyHover) return;

            RefreshWorldCache();
            if (worldVerts == null) return;

            Material mat = GetOverlayMaterial();
            if (mat == null) return;

            // Pull the overlay slightly toward the camera so it doesn't z-fight with the mesh it lies on.
            overlayCamPos = cam.transform.position;
            overlayPullBase = cam.orthographic ? 0f : 0.003f;
            overlayPullOrtho = cam.orthographic ? Mathf.Max(cam.farClipPlane - cam.nearClipPlane, 0.01f) * 0.00002f : 0f;

            mat.SetPass(0);
            GL.PushMatrix();
            GL.LoadProjectionMatrix(cam.projectionMatrix);
            GL.modelview = cam.worldToCameraMatrix;

            if (anySelected)
            {
                int limit = Mathf.Min(selected.Length, triCount);
                GL.Begin(GL.TRIANGLES);
                GL.Color(new Color(1f, 0.52f, 0f, 0.42f));
                for (int t = 0; t < limit; t++)
                {
                    if (!selected[t]) continue;
                    EmitWorldTri(t);
                }
                GL.End();

                GL.Begin(GL.LINES);
                GL.Color(new Color(1f, 0.72f, 0.2f, 0.7f));
                for (int t = 0; t < limit; t++)
                {
                    if (!selected[t]) continue;
                    EmitWorldTriWire(t);
                }
                GL.End();
            }

            if (anyHover)
            {
                GL.Begin(GL.TRIANGLES);
                GL.Color(new Color(0.18f, 0.92f, 1f, 0.52f));
                foreach (int t in hoveredGroup)
                {
                    if ((uint)t >= (uint)triCount) continue;
                    EmitWorldTri(t);
                }
                GL.End();

                GL.Begin(GL.LINES);
                GL.Color(new Color(0.35f, 1f, 1f, 0.9f));
                foreach (int t in hoveredGroup)
                {
                    if ((uint)t >= (uint)triCount) continue;
                    EmitWorldTriWire(t);
                }
                GL.End();
            }

            GL.PopMatrix();
        }

        private Vector3 overlayCamPos;
        private float overlayPullBase;
        private float overlayPullOrtho;

        private Vector3 Pull(Vector3 p)
        {
            Vector3 d = overlayCamPos - p;
            float dist = d.magnitude;
            if (dist < 1e-6f) return p;
            // Perspective: offset grows with distance (depth precision drops with distance); ortho: fixed offset.
            // A small floor keeps close-up views (where the CPU bake and GPU skinning differ slightly) from z-fighting.
            float pull = overlayPullBase > 0f ? Mathf.Min(Mathf.Max(dist * overlayPullBase, 0.0005f), dist * 0.5f) : overlayPullOrtho;
            return p + d * (pull / dist);
        }

        private void EmitWorldTri(int t)
        {
            Vector3 v0 = Pull(worldVerts[slotIndices[t * 3]]);
            Vector3 v1 = Pull(worldVerts[slotIndices[t * 3 + 1]]);
            Vector3 v2 = Pull(worldVerts[slotIndices[t * 3 + 2]]);
            GL.Vertex(v0);
            GL.Vertex(v1);
            GL.Vertex(v2);
        }

        private void EmitWorldTriWire(int t)
        {
            Vector3 v0 = Pull(worldVerts[slotIndices[t * 3]]);
            Vector3 v1 = Pull(worldVerts[slotIndices[t * 3 + 1]]);
            Vector3 v2 = Pull(worldVerts[slotIndices[t * 3 + 2]]);
            GL.Vertex(v0); GL.Vertex(v1);
            GL.Vertex(v1); GL.Vertex(v2);
            GL.Vertex(v2); GL.Vertex(v0);
        }

        internal static bool RayTriangleIntersect(Ray ray, Vector3 v0, Vector3 v1, Vector3 v2, out float t, out bool frontFacing)
        {
            t = 0f;
            frontFacing = false;
            Vector3 e1 = v1 - v0;
            Vector3 e2 = v2 - v0;
            Vector3 pvec = Vector3.Cross(ray.direction, e2);
            float det = Vector3.Dot(e1, pvec);
            // Relative to the edges: dense parts have triangles far below a millimetre.
            if (det * det <= 1e-12f * e1.sqrMagnitude * e2.sqrMagnitude) return false;

            // In Unity's left-handed coordinate space (clockwise front faces), det < 0 or dot(normal, ray.dir) < 0:
            Vector3 geoNormal = Vector3.Cross(e1, e2);
            frontFacing = Vector3.Dot(geoNormal, ray.direction) < 0f;

            float invDet = 1f / det;
            Vector3 tvec = ray.origin - v0;
            float u = Vector3.Dot(tvec, pvec) * invDet;
            if (u < -1e-4f || u > 1.0001f) return false;

            Vector3 qvec = Vector3.Cross(tvec, e1);
            float v = Vector3.Dot(ray.direction, qvec) * invDet;
            if (v < -1e-4f || u + v > 1.0001f) return false;

            t = Vector3.Dot(e2, qvec) * invDet;
            return t > 1e-4f;
        }

        private Material GetOverlayMaterial()
        {
            if (overlayMat == null)
            {
                Shader s = Shader.Find("Hidden/Internal-Colored");
                if (s != null)
                {
                    overlayMat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
                    overlayMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    overlayMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    overlayMat.SetInt("_Cull", (int)CullMode.Off);
                    overlayMat.SetInt("_ZWrite", 0);
                    overlayMat.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                    // Depth offset toward the camera (slope-scaled + units). Measured in a 4x MSAA HDR Scene View:
                    // -10 covers the whole selection without z-fighting while a tight thigh strap still hides it.
                    overlayMat.SetFloat("_ZBias", -10f);
                }
            }
            return overlayMat;
        }

        public void Dispose()
        {
            if (bakeTempMesh != null)
            {
                UnityEngine.Object.DestroyImmediate(bakeTempMesh);
                bakeTempMesh = null;
            }
            if (overlayMat != null)
            {
                UnityEngine.Object.DestroyImmediate(overlayMat);
                overlayMat = null;
            }
        }
    }
}
