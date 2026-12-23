using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using liltoon_MCR;
using nadena.dev.ndmf;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Build-time high-precision Layer 2 CPU clothing anti-clipping solver (NDMF Pass 2, after Modular Avatar).
    /// Performs multi-layer inside-out ordering, Jacobi-PCG active-set energy minimization with normal-only contact,
    /// resolution-independent Laplacian, dihedral crease preservation, Kabsch rigid island preservation,
    /// incremental normal updates, and post-solve strain/flip/NaN safety guards.
    /// Zero temporary .asset files are written to disk.
    /// </summary>
    public static class BodyStudioClothFitPass
    {
        private const int MaxActiveSetIters = 4;
        private const int MaxPcgIters = 50;
        private const float PcgRelTol = 5e-4f;
        private const int XpbdStrainIters = 8;
        private const int FlipRollbackPasses = 4;
        private const int PcgParallelThreshold = 4096;
        private const int BvhParallelThreshold = 1024;
        private const float DistantLayerCutoffMeters = 0.08f;

        public static List<ClothFitBlendShapeResult> Execute(
            BuildContext ctx,
            MacaronBodyStudio studio,
            BodyBonePassResult boneResult)
        {
            var results = new List<ClothFitBlendShapeResult>();
            if (ctx == null || ctx.AvatarRootObject == null || studio == null || boneResult == null)
                return results;

            BodyClothSettings settings = studio.cloth ?? BodyClothSettings.Default();
            if (!settings.enabled) return results;

            bool toggleEnabled = studio.toggle != null
                && studio.toggle.enabled
                && BodyStudioMenuIntegrator.IsModularAvatarAvailable;
            if (!toggleEnabled && studio.IsDefault())
                return results;

            BodyClothingClassification classification = BodyStudioClothingDetector.Detect(
                ctx.AvatarRootObject, studio, estimateClearance: false);
            if (classification.BodyRenderers.Count == 0 || classification.ClothingTargets.Count == 0)
                return results;

            var activeTargets = new List<BodyClothingTarget>(classification.ClothingTargets.Count);
            for (int i = 0; i < classification.ClothingTargets.Count; i++)
            {
                BodyClothingTarget t = classification.ClothingTargets[i];
                if (t != null && !t.IsExcludedByUser && t.Renderer != null)
                    activeTargets.Add(t);
            }
            if (activeTargets.Count == 0) return results;

            bool respectShapes = settings.respectActiveBlendShapes;

            var boundsCache = new Dictionary<SkinnedMeshRenderer, (Bounds origBounds, float maxDisp)>();

            if (!toggleEnabled)
            {
                RestPose rest = BuildRestPose(classification.BodyRenderers, activeTargets, boneResult.PreWorldMatrices, settings, respectShapes);
                SolvePoseAndApply(
                    ctx,
                    rest,
                    boneResult.PostWorldMatrices,
                    settings,
                    exportAsBlendShape: false,
                    blendShapeName: null,
                    presetIndex: -1,
                    clonedMeshCache: null,
                    boundsCache: boundsCache,
                    results: results);
                return results;
            }

            // Layer 3 In-Game Toggle: keep base mesh at Original and bake fit BlendShapes on SMRs.
            var clonedMeshCache = new Dictionary<Renderer, Mesh>();
            bool isBinary = studio.toggle.mode == BodyToggleMode.Binary
                || studio.toggle.presets == null
                || studio.toggle.presets.Count < 2;
            if (isBinary)
            {
                string shapeName = MacaronBodyStudio.FitBlendShapePrefix + "Custom";
                RestPose rest = BuildRestPose(classification.BodyRenderers, activeTargets, boneResult.PreWorldMatrices, settings, respectShapes);
                SolvePoseAndApply(
                    ctx,
                    rest,
                    boneResult.PostWorldMatrices,
                    settings,
                    exportAsBlendShape: true,
                    blendShapeName: shapeName,
                    presetIndex: 0,
                    clonedMeshCache: clonedMeshCache,
                    boundsCache: boundsCache,
                    results: results);
            }
            else if (studio.toggle.presets != null)
            {
                // In Pass 2, MA FloorAdjusterPass has already shifted the live skeleton to the default upload-time
                // floor height, and in-game FX toggle clips do not animate per-preset floor shifts. Disable virtual
                // floor shifting here so presetPre and presetPost match the exact live post-MA / in-game pose.
                BodyProtectionSettings srcProt = studio.protection ?? BodyProtectionSettings.Default();
                var presetProt = new BodyProtectionSettings
                {
                    floorProtection = false,
                    syncViewPosition = srcProt.syncViewPosition,
                    syncPhysBones = srcProt.syncPhysBones,
                    compensateBoneProxies = srcProt.compensateBoneProxies,
                    handleDirectBoneParentedAccessories = srcProt.handleDirectBoneParentedAccessories,
                };

                RestPose rest = null;
                int presetCount = Mathf.Min(BodyToggleSettings.MaxPresets, studio.toggle.presets.Count);
                for (int p = 0; p < presetCount; p++)
                {
                    BodyTogglePresetEntry preset = studio.toggle.presets[p];
                    if (preset == null) continue;
                    if (preset.main.IsDefault() && preset.fine.IsDefault()) continue;

                    BodyStudioBoneResolver.ComputePrePostBoneMatrices(
                        ctx.AvatarRootObject,
                        boneResult.BoneMap,
                        in preset.main,
                        in preset.fine,
                        in presetProt,
                        out Dictionary<Transform, Matrix4x4> presetPre,
                        out Dictionary<Transform, Matrix4x4> presetPost);

                    BodyStudioBonePass.PropagateCustomIsolatedScalesToScaleProxies(
                        ctx.AvatarRootTransform, presetPost, presetPre, boneResult.MergedTargetByDup);

                    string shapeName = MacaronBodyStudio.FitBlendShapePrefix + p;
                    if (rest == null)
                        rest = BuildRestPose(classification.BodyRenderers, activeTargets, presetPre, settings, respectShapes);
                    SolvePoseAndApply(
                        ctx,
                        rest,
                        presetPost,
                        settings,
                        exportAsBlendShape: true,
                        blendShapeName: shapeName,
                        presetIndex: p,
                        clonedMeshCache: clonedMeshCache,
                        boundsCache: boundsCache,
                        results: results);
                }
            }

            return results;
        }

        private readonly struct StackedLayerBvh
        {
            public readonly BodySurfaceBvh RestBvh;
            public readonly BodySurfaceBvh PostBvh;
            public StackedLayerBvh(BodySurfaceBvh restBvh, BodySurfaceBvh postBvh)
            {
                RestBvh = restBvh;
                PostBvh = postBvh;
            }
        }

        // The avatar before Body Studio changes it. The pre matrices are the live bone transforms, so this is the same for
        // every preset: it is built once per Execute and only read after that.
        private sealed class RestPose
        {
            public BodySurfaceBvh BodyBvh;
            public readonly List<RestTarget> Targets = new List<RestTarget>();
            public readonly List<RestBody> Bodies = new List<RestBody>();
        }

        private sealed class RestBody
        {
            public Renderer Renderer;
            public Mesh Mesh;
            public Vector3[] RestPos;
            public Vector3[] RestNormals;
            public int[] ActiveTris;
        }

        private sealed class RestTarget
        {
            public BodyClothingTarget Target;
            public Mesh SourceMesh;
            public Vector3[] RestPos;
            public Vector3[] RestNormals;
            public Vector3[] RestWorldPos;
            public int[] AllTris;
            public int[] NonCollapsedTris;
            public float[] OrigClearance;
            public float MeanPositiveClearance;
            public BodyClothGraph Graph;
            public Matrix4x4[] PreBlendedMats;
            public BodySurfaceBvh LayerBvh;     // built the first time an outer layer needs it
        }

        private sealed class PreparedTarget
        {
            public RestTarget Rest;
            public Vector3[] PostWorldPos;
            public Matrix4x4[] PostBlendedMats;
            public Vector3 PostMin;
            public Vector3 PostMax;
        }

        private static RestPose BuildRestPose(
            IReadOnlyList<Renderer> bodyRenderers,
            IReadOnlyList<BodyClothingTarget> targets,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            BodyClothSettings settings,
            bool respectShapes)
        {
            var rest = new RestPose { BodyBvh = BodySurfaceBvh.BuildFromRenderers(bodyRenderers, respectShapes, preWorld) };
            if (rest.BodyBvh.TriangleCount == 0) return rest;

            for (int i = 0; i < targets.Count; i++)
            {
                BodyClothingTarget target = targets[i];
                Mesh srcMesh = BodyStudioClothingDetector.GetSharedMesh(target.Renderer);
                if (srcMesh == null || srcMesh.vertexCount == 0) continue;

                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(
                    target.Renderer, srcMesh, respectShapes,
                    out Vector3[] restPos, out Vector3[] restNrm);

                int vc = restPos.Length;
                var restWorldPos = new Vector3[vc];
                var preBlendedMats = new Matrix4x4[vc];
                Matrix4x4[] preSkinMats = BodyStudioMeshEval.BuildSkinningMatrices(target.Renderer, srcMesh, preWorld);
                BodyStudioMeshEval.ResolveBoneWorldMatrix(target.Renderer.transform, preWorld, out Matrix4x4 fallbackPre);
                EvaluatePositions(restPos, restNrm, srcMesh, preSkinMats, in fallbackPre, restWorldPos, preBlendedMats);

                var origClearance = new float[vc];
                EvaluateOrigClearanceParallel(restWorldPos, rest.BodyBvh, settings.epsilonMin, settings.dCap, origClearance, out float meanPos);

                int[] allTris = BodyStudioMeshEval.CollectAllTriangles(srcMesh);
                rest.Targets.Add(new RestTarget
                {
                    Target = target,
                    SourceMesh = srcMesh,
                    RestPos = restPos,
                    RestNormals = restNrm,
                    RestWorldPos = restWorldPos,
                    AllTris = allTris,
                    NonCollapsedTris = BodySurfaceBvh.FilterNonCollapsedTriangles(target.Renderer, srcMesh, restPos, respectShapes, precollectedTris: allTris),
                    OrigClearance = origClearance,
                    MeanPositiveClearance = meanPos,
                    Graph = BodyClothGraph.Build(target.Renderer, srcMesh, restPos, settings),
                    PreBlendedMats = preBlendedMats,
                });
            }
            if (rest.Targets.Count == 0) return rest;

            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                Renderer br = bodyRenderers[i];
                Mesh bm = BodyStudioClothingDetector.GetSharedMesh(br);
                if (br == null || bm == null || bm.vertexCount == 0) continue;
                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(br, bm, respectShapes, out Vector3[] bRestPos, out Vector3[] bRestNrm);
                int[] bActiveTris = BodySurfaceBvh.FilterNonCollapsedTriangles(br, bm, bRestPos, respectShapes);
                if (bActiveTris.Length < 3) continue;
                rest.Bodies.Add(new RestBody { Renderer = br, Mesh = bm, RestPos = bRestPos, RestNormals = bRestNrm, ActiveTris = bActiveTris });
            }
            return rest;
        }

        private static void EvaluatePositions(
            Vector3[] restPos,
            Vector3[] restNrm,
            Mesh mesh,
            Matrix4x4[] skinMats,
            in Matrix4x4 fallback,
            Vector3[] worldPos,
            Matrix4x4[] blendedMats)
        {
            if (skinMats != null)
            {
                BodyStudioMeshEval.EvaluateSkinned(restPos, restNrm, mesh, skinMats, fallback, worldPos, null, blendedMats);
                return;
            }
            for (int v = 0; v < restPos.Length; v++)
            {
                blendedMats[v] = fallback;
                worldPos[v] = fallback.MultiplyPoint3x4(restPos[v]);
            }
        }

        private static void SolvePoseAndApply(
            BuildContext ctx,
            RestPose rest,
            IReadOnlyDictionary<Transform, Matrix4x4> postWorld,
            BodyClothSettings settings,
            bool exportAsBlendShape,
            string blendShapeName,
            int presetIndex,
            Dictionary<Renderer, Mesh> clonedMeshCache,
            Dictionary<SkinnedMeshRenderer, (Bounds origBounds, float maxDisp)> boundsCache,
            List<ClothFitBlendShapeResult> results)
        {
            var prepared = new List<PreparedTarget>(rest.Targets.Count);
            for (int i = 0; i < rest.Targets.Count; i++)
            {
                RestTarget rt = rest.Targets[i];
                Renderer renderer = rt.Target.Renderer;
                int vc = rt.RestPos.Length;
                var postWorldPos = new Vector3[vc];
                var postBlendedMats = new Matrix4x4[vc];
                Matrix4x4[] skinMats = BodyStudioMeshEval.BuildSkinningMatrices(renderer, rt.SourceMesh, postWorld);
                BodyStudioMeshEval.ResolveBoneWorldMatrix(renderer.transform, postWorld, out Matrix4x4 fallbackPost);
                EvaluatePositions(rt.RestPos, rt.RestNormals, rt.SourceMesh, skinMats, in fallbackPost, postWorldPos, postBlendedMats);

                ComputeAabb(postWorldPos, out Vector3 postMin, out Vector3 postMax);
                prepared.Add(new PreparedTarget
                {
                    Rest = rt,
                    PostWorldPos = postWorldPos,
                    PostBlendedMats = postBlendedMats,
                    PostMin = postMin,
                    PostMax = postMax,
                });
            }

            if (prepared.Count == 0) return;

            // Inside-out multi-layer ordering by ascending rest-pose clearance.
            if (settings.multiLayerOrdering && prepared.Count > 1)
            {
                prepared.Sort((a, b) =>
                {
                    int cmp = a.Rest.MeanPositiveClearance.CompareTo(b.Rest.MeanPositiveClearance);
                    return cmp != 0 ? cmp : a.Rest.RestPos.Length.CompareTo(b.Rest.RestPos.Length);
                });
            }

            // Build one persistent BVH per body reference renderer (never rebuilt across layers).
            var bodyBvhs = new List<BodySurfaceBvh>(rest.Bodies.Count);
            for (int i = 0; i < rest.Bodies.Count; i++)
            {
                RestBody body = rest.Bodies[i];
                Vector3[] bWorld = BodyStudioMeshEval.EvaluateWorldPositionsFromRest(body.Renderer, body.Mesh, body.RestPos, body.RestNormals, postWorld, out _);
                BodySurfaceBvh bvh = BodySurfaceBvh.BuildFromWorldSurface(bWorld, body.ActiveTris);
                if (bvh.TriangleCount > 0) bodyBvhs.Add(bvh);
            }
            if (bodyBvhs.Count == 0) return;

            var stackedLayers = new List<StackedLayerBvh>(prepared.Count);
            var filteredLayers = new List<StackedLayerBvh>(prepared.Count);
            float pad = settings.dCap + 0.12f;
            Vector3 padVec = new Vector3(pad, pad, pad);

            for (int layerIdx = 0; layerIdx < prepared.Count; layerIdx++)
            {
                PreparedTarget item = prepared[layerIdx];
                int vc = item.Rest.RestPos.Length;

                // Keep body BVHs separate from stacked inner cloth layers (each paired with its rest BVH).
                filteredLayers.Clear();
                Vector3 qMin = item.PostMin - padVec;
                Vector3 qMax = item.PostMax + padVec;
                for (int b = 0; b < stackedLayers.Count; b++)
                {
                    StackedLayerBvh innerLayer = stackedLayers[b];
                    if (BodySurfaceBvh.AabbOverlaps(qMin, qMax, innerLayer.PostBvh.RootMin, innerLayer.PostBvh.RootMax))
                        filteredLayers.Add(innerLayer);
                }

                Vector3[] solvedWorldDisp = SolveClothLayer(
                    item,
                    bodyBvhs,
                    filteredLayers,
                    settings,
                    out bool usedFallback,
                    out string warningMessage,
                    out int weldedVertexCount,
                    out int activeSetIterations,
                    out int pcgIterations);

                if (!string.IsNullOrEmpty(warningMessage))
                    Debug.LogWarning("[lilMCR Body Studio] " + item.Rest.Target.Renderer.name + ": " + warningMessage, item.Rest.Target.Renderer);

                BodyStudioDiagnosticsExporter.RecordClothFitLayerTelemetry(
                    ctx != null ? ctx.AvatarRootObject : null,
                    new BodyStudioClothLayerTelemetryDiag
                    {
                        rendererName = item.Rest.Target != null && item.Rest.Target.Renderer != null ? item.Rest.Target.Renderer.name : "Cloth",
                        vertexCount = vc,
                        weldedVertexCount = weldedVertexCount,
                        activeSetIterations = activeSetIterations,
                        pcgIterations = pcgIterations,
                        converged = !usedFallback,
                        usedFallback = usedFallback,
                    });

                int movedCount = 0;
                for (int v = 0; v < vc; v++)
                {
                    if (solvedWorldDisp[v].sqrMagnitude > 1e-12f) movedCount++;
                }

                // Only build a per-layer BVH for active, close inner layers that overlap at least one outer layer.
                bool canStackLayer = settings.multiLayerOrdering
                    && (layerIdx + 1 < prepared.Count)
                    && item.Rest.Target.Renderer.gameObject.activeInHierarchy
                    && item.Rest.Target.Renderer.enabled
                    && !item.Rest.Target.IsDirectBoneParented
                    && item.Rest.MeanPositiveClearance < DistantLayerCutoffMeters;

                if (canStackLayer)
                {
                    var solvedWorldPos = new Vector3[vc];
                    for (int v = 0; v < vc; v++)
                        solvedWorldPos[v] = item.PostWorldPos[v] + solvedWorldDisp[v];

                    ComputeAabb(solvedWorldPos, out Vector3 solvedMin, out Vector3 solvedMax);
                    Vector3 sMinPad = solvedMin - padVec;
                    Vector3 sMaxPad = solvedMax + padVec;

                    bool hasOverlappingOuter = false;
                    for (int j = layerIdx + 1; j < prepared.Count; j++)
                    {
                        if (BodySurfaceBvh.AabbOverlaps(sMinPad, sMaxPad, prepared[j].PostMin, prepared[j].PostMax))
                        {
                            hasOverlappingOuter = true;
                            break;
                        }
                    }

                    if (hasOverlappingOuter)
                    {
                        BodySurfaceBvh postLayerBvh = BodySurfaceBvh.BuildFromWorldSurface(solvedWorldPos, item.Rest.NonCollapsedTris);
                        BodySurfaceBvh restLayerBvh = item.Rest.LayerBvh
                            ?? (item.Rest.LayerBvh = BodySurfaceBvh.BuildFromWorldSurface(item.Rest.RestWorldPos, item.Rest.NonCollapsedTris));
                        if (postLayerBvh.TriangleCount > 0 && restLayerBvh.TriangleCount > 0)
                            stackedLayers.Add(new StackedLayerBvh(restLayerBvh, postLayerBvh));
                    }
                }

                if (movedCount == 0)
                    continue;

                // Map solved world displacement back to object space.
                var objDisp = new Vector3[vc];
                for (int v = 0; v < vc; v++)
                {
                    Vector3 wd = solvedWorldDisp[v];
                    objDisp[v] = wd.sqrMagnitude > 1e-14f
                        ? InvertAffineVector(in item.PostBlendedMats[v], wd)
                        : Vector3.zero;
                }

                ApplyDisplacementToTargetMesh(
                    ctx,
                    item.Rest.Target.Renderer,
                    item.Rest.SourceMesh,
                    item.Rest.AllTris,
                    objDisp,
                    exportAsBlendShape,
                    blendShapeName,
                    presetIndex,
                    movedCount,
                    usedFallback,
                    clonedMeshCache,
                    boundsCache,
                    results);
            }
        }

        private static void ComputeAabb(Vector3[] points, out Vector3 min, out Vector3 max)
        {
            if (points == null || points.Length == 0)
            {
                min = Vector3.zero;
                max = Vector3.zero;
                return;
            }
            min = points[0];
            max = points[0];
            for (int i = 1; i < points.Length; i++)
            {
                min = Vector3.Min(min, points[i]);
                max = Vector3.Max(max, points[i]);
            }
        }

        private static void EvaluateOrigClearanceParallel(
            Vector3[] restWorldPos,
            BodySurfaceBvh restBodyBvh,
            float epsMin,
            float dCap,
            float[] origClearance,
            out float meanPositive)
        {
            int vc = restWorldPos.Length;
            Vector3 rootMin = restBodyBvh.RootMin;
            Vector3 rootMax = restBodyBvh.RootMax;
            float cutoff = Mathf.Max(0.12f, dCap * 3.0f);
            float cutoffSq = cutoff * cutoff;
            float openHoleFallback = Mathf.Max(1e-4f, epsMin);

            if (vc < BvhParallelThreshold)
            {
                var stack = new int[64];
                for (int v = 0; v < vc; v++)
                {
                    Vector3 p = restWorldPos[v];
                    float aabbDistSq = BodySurfaceBvh.AabbDistSq(p, rootMin, rootMax);
                    if (aabbDistSq > cutoffSq)
                    {
                        origClearance[v] = openHoleFallback;
                        continue;
                    }
                    bool hit = restBodyBvh.QueryClosest(p, cutoffSq, out float d, out _, out _, stack);
                    origClearance[v] = hit ? d : openHoleFallback;
                }
            }
            else
            {
                var rangePart = Partitioner.Create(0, vc, Math.Max(512, vc / (Environment.ProcessorCount * 2)));
                Parallel.ForEach(rangePart, range =>
                {
                    var stack = new int[64];
                    for (int v = range.Item1; v < range.Item2; v++)
                    {
                        Vector3 p = restWorldPos[v];
                        float aabbDistSq = BodySurfaceBvh.AabbDistSq(p, rootMin, rootMax);
                        if (aabbDistSq > cutoffSq)
                        {
                            origClearance[v] = openHoleFallback;
                            continue;
                        }
                        bool hit = restBodyBvh.QueryClosest(p, cutoffSq, out float d, out _, out _, stack);
                        origClearance[v] = hit ? d : openHoleFallback;
                    }
                });
            }

            double sum = 0.0;
            int count = 0;
            for (int v = 0; v < vc; v++)
            {
                if (origClearance[v] > 0f)
                {
                    sum += origClearance[v];
                    count++;
                }
            }
            meanPositive = count > 0 ? (float)(sum / count) : 0f;
        }

        private static Vector3[] SolveClothLayer(
            PreparedTarget item,
            IReadOnlyList<BodySurfaceBvh> bodyBvhs,
            IReadOnlyList<StackedLayerBvh> stackedLayers,
            BodyClothSettings settings,
            out bool usedFallback,
            out string warningMessage,
            out int weldedVertexCount,
            out int activeSetIterations,
            out int pcgIterations)
        {
            usedFallback = false;
            warningMessage = null;
            activeSetIterations = 0;
            pcgIterations = 0;

            BodyClothGraph graph = item.Rest.Graph;
            Vector3[] postWorldPos = item.PostWorldPos;
            int vc = item.Rest.RestPos.Length;
            int wc = graph.WeldCount;
            weldedVertexCount = wc;

            // Aggregate per-vertex d_orig, rest positions, and post-deform positions to welded super-vertices.
            var weldOrigDist = new float[wc];
            var weldRestPos = new Vector3[wc];
            var weldPostPos = new Vector3[wc];
            for (int w = 0; w < wc; w++)
            {
                int[] members = graph.WeldToVerts[w];
                float minD = item.Rest.OrigClearance[members[0]];
                for (int m = 1; m < members.Length; m++)
                {
                    float d = item.Rest.OrigClearance[members[m]];
                    if (d < minD) minD = d;
                }
                weldOrigDist[w] = minD;
                weldRestPos[w] = item.Rest.RestWorldPos[members[0]];
                weldPostPos[w] = postWorldPos[members[0]];
            }

            var weldNewDist = new float[wc];
            var weldNormal = new Vector3[wc];
            var signedGap = new float[wc];
            int initialViolations = 0;

            float epsMin = settings.epsilonMin;
            float dCap = settings.dCap;
            float maxQueryDist = Mathf.Max(0.12f, dCap * 3.0f);
            float queryMaxDistSq = maxQueryDist * maxQueryDist;

            if (wc < BvhParallelThreshold)
            {
                var stack = new int[64];
                for (int w = 0; w < wc; w++)
                {
                    int repVert = graph.WeldToVerts[w][0];
                    if (EvaluateWeldedClearanceAt(
                        w, repVert, bodyBvhs, stackedLayers, weldOrigDist, weldRestPos, weldPostPos,
                        item.Rest.PreBlendedMats, item.PostBlendedMats,
                        epsMin, dCap, queryMaxDistSq, stack,
                        weldNewDist, weldNormal, signedGap))
                    {
                        initialViolations++;
                    }
                }
            }
            else
            {
                var rangePart = Partitioner.Create(0, wc, Math.Max(512, wc / (Environment.ProcessorCount * 2)));
                Parallel.ForEach(rangePart, range =>
                {
                    var stack = new int[64];
                    int localViolations = 0;
                    for (int w = range.Item1; w < range.Item2; w++)
                    {
                        int repVert = graph.WeldToVerts[w][0];
                        if (EvaluateWeldedClearanceAt(
                            w, repVert, bodyBvhs, stackedLayers, weldOrigDist, weldRestPos, weldPostPos,
                            item.Rest.PreBlendedMats, item.PostBlendedMats,
                            epsMin, dCap, queryMaxDistSq, stack,
                            weldNewDist, weldNormal, signedGap))
                        {
                            localViolations++;
                        }
                    }
                    if (localViolations > 0) Interlocked.Add(ref initialViolations, localViolations);
                });
            }

            var outWorldDisp = new Vector3[vc];
            if (initialViolations == 0)
                return outWorldDisp;

            // Precompute welded edge stiffness row sums for SPD system & Jacobi preconditioner.
            var rowEdgeSum = new float[wc];
            for (int w = 0; w < wc; w++)
            {
                int start = graph.AdjOffsets[w];
                int end = graph.AdjOffsets[w + 1];
                float s = 0f;
                for (int e = start; e < end; e++) s += graph.AdjEdgeWeights[e];
                rowEdgeSum[w] = s;
            }

            float wLap = Mathf.Max(0.01f, settings.laplacianStiffness);
            float wAnchor = 0.005f * wLap;
            float wContact = Mathf.Max(0.5f, settings.contactWeight) * 20f;
            float wTan = 0.08f * wContact;

            var u = new Vector3[wc];
            var active = new bool[wc];
            bool pcgFailed = false;

            // Reusable PCG buffers (zero inner-loop allocations)
            var b = new Vector3[wc];
            var r = new Vector3[wc];
            var z = new Vector3[wc];
            var p = new Vector3[wc];
            var q = new Vector3[wc];
            var alphaDiag = new float[wc];

            for (int w = 0; w < wc; w++)
                alphaDiag[w] = wAnchor + wLap * rowEdgeSum[w];

            for (int outer = 0; outer < MaxActiveSetIters; outer++)
            {
                bool activeChanged = false;
                for (int w = 0; w < wc; w++)
                {
                    bool nextActive = false;
                    if (weldOrigDist[w] > 0f)
                    {
                        float gap = signedGap[w];
                        if (outer == 0)
                            nextActive = gap > 1e-6f;
                        else
                            nextActive = Vector3.Dot(u[w], weldNormal[w]) < gap - 1e-5f;
                    }
                    if (nextActive != active[w])
                    {
                        active[w] = nextActive;
                        activeChanged = true;
                    }
                    b[w] = nextActive ? weldNormal[w] * (wContact * signedGap[w]) : Vector3.zero;
                }

                if (outer > 0 && !activeChanged) break;

                activeSetIterations++;
                if (!SolvePcgSystem(
                    graph, wLap, wContact, wTan, alphaDiag, active, weldNormal, b, u, r, z, p, q, ref pcgIterations))
                {
                    pcgFailed = true;
                    break;
                }
            }

            if (pcgFailed || HasInvalidVectors(u))
            {
                usedFallback = true;
                warningMessage = "PCG solver did not converge cleanly; fell back to damped normal-only push.";
                ComputeSafeNormalFallback(graph, weldOrigDist, signedGap, weldNormal, settings.laplacianStiffness, u);
            }
            else
            {
                // Enforce exact normal lower bound on penetrating vertices.
                for (int w = 0; w < wc; w++)
                {
                    if (weldOrigDist[w] <= 0f || graph.IsWeldRigid[w]) continue;
                    float gap = signedGap[w];
                    if (gap <= 0f) continue;
                    Vector3 n = weldNormal[w];
                    float proj = Vector3.Dot(u[w], n);
                    if (proj < gap) u[w] += n * (gap - proj);
                }

                // Rigid island Kabsch-Procrustes projection (proper rotation det(R) = +1) with host-cloth tethering.
                ApplyRigidIslandsKabsch(graph, weldRestPos, weldPostPos, weldOrigDist, signedGap, weldNormal, settings.dCap, u);

                // XPBD distance strain projection guard (> maxEdgeStrain).
                ApplyXpbdStrainGuard(graph, weldPostPos, weldOrigDist, signedGap, weldNormal, settings.maxEdgeStrain, u);

                // Flipped triangle damped rollback guard.
                ApplyFlippedTriangleGuard(graph, item.Rest.AllTris, weldPostPos, weldOrigDist, signedGap, weldNormal, u);

                if (HasInvalidVectors(u))
                {
                    usedFallback = true;
                    warningMessage = "Post-solve guard detected invalid displacement; fell back to safe normal push.";
                    ComputeSafeNormalFallback(graph, weldOrigDist, signedGap, weldNormal, settings.laplacianStiffness, u);
                }
            }

            for (int v = 0; v < vc; v++)
            {
                int w = graph.VertToWeld[v];
                outWorldDisp[v] = (weldOrigDist[w] > 0f || graph.IsWeldRigid[w]) ? u[w] : Vector3.zero;
            }
            return outWorldDisp;
        }

        private static bool EvaluateWeldedClearanceAt(
            int w,
            int repVert,
            IReadOnlyList<BodySurfaceBvh> bodyBvhs,
            IReadOnlyList<StackedLayerBvh> stackedLayers,
            float[] weldOrigDist,
            Vector3[] weldRestPos,
            Vector3[] weldPostPos,
            Matrix4x4[] preBlendedMats,
            Matrix4x4[] postBlendedMats,
            float epsMin,
            float dCap,
            float queryMaxDistSq,
            int[] stack,
            float[] weldNewDist,
            Vector3[] weldNormal,
            float[] signedGap)
        {
            float dOrigBody = weldOrigDist[w];
            if (dOrigBody <= 0f)
            {
                weldNewDist[w] = 1f;
                weldNormal[w] = Vector3.up;
                signedGap[w] = 0f;
                return false;
            }

            bool hasMats = preBlendedMats != null && postBlendedMats != null && (uint)repVert < (uint)preBlendedMats.Length;
            float bestGap = 0f;
            float bestDist = 1f;
            Vector3 bestNormal = Vector3.up;

            // Step A: Body reference BVHs compared strictly against rest clearance to body.
            if (BodySurfaceBvh.QueryMultiBvh(
                bodyBvhs, weldPostPos[w], queryMaxDistSq,
                out float dNewB, out Vector3 nOutB, out _, stack))
            {
                float nScaleB = hasMats
                    ? ComputeShrinkScaleAlongNormal(in preBlendedMats[repVert], in postBlendedMats[repVert], nOutB)
                    : 1f;
                float effEpsB = epsMin * nScaleB;
                float effCapB = dCap * nScaleB;
                float dPreserveB = Mathf.Min(dOrigBody * nScaleB, effCapB);
                if (dNewB < dPreserveB - 1e-5f)
                {
                    float lossFrac = Mathf.Clamp01((dPreserveB - dNewB) / Mathf.Max(dPreserveB, 1e-4f));
                    float dTargetB = Mathf.Lerp(dPreserveB, Mathf.Max(effEpsB, dPreserveB), lossFrac);
                    float gapB = dTargetB - dNewB;
                    // Guard against open-rim false-inside hits and teleported / animated BoneProxy props.
                    float maxFalseInsideDepth = Mathf.Max(0.055f * nScaleB, effCapB * 2.2f);
                    float distantRestThresh = Mathf.Max(0.08f, dCap * 3.0f);
                    if (dNewB < -maxFalseInsideDepth || gapB > Mathf.Max(0.08f * nScaleB, effCapB * 3.0f) || (dOrigBody > distantRestThresh && dNewB < -0.025f * nScaleB))
                        gapB = 0f;
                    if (gapB > bestGap)
                    {
                        bestGap = gapB;
                        bestDist = dNewB;
                        bestNormal = nOutB;
                    }
                }
            }

            // Step B: Stacked inner cloth layers compared strictly against each layer's own rest BVH.
            if (stackedLayers != null && stackedLayers.Count > 0)
            {
                float restQueryMaxDistSq = Mathf.Max(queryMaxDistSq, 0.04f);
                Vector3 pPost = weldPostPos[w];
                Vector3 pRest = weldRestPos[w];
                for (int i = 0; i < stackedLayers.Count; i++)
                {
                    StackedLayerBvh layer = stackedLayers[i];
                    if (BodySurfaceBvh.AabbDistSq(pPost, layer.PostBvh.RootMin, layer.PostBvh.RootMax) >= queryMaxDistSq)
                        continue;

                    if (!layer.PostBvh.QueryClosest(pPost, queryMaxDistSq, out float dNewL, out Vector3 nPostL, out _, stack))
                        continue;

                    if (!layer.RestBvh.QueryClosest(pRest, restQueryMaxDistSq, out float dOrigL, out Vector3 nRestL, out _, stack))
                        continue;

                    // Open-shell rest-side gate: skip vertices not strictly outside this inner layer at rest.
                    if (dOrigL <= 0.0002f)
                        continue;

                    // Normal orientation consistency gate: reject back-face flips and cross-fold jumps.
                    Vector3 nExpected = hasMats
                        ? BodyStudioMeshEval.TransformNormalSafe(in postBlendedMats[repVert], MultiplyTransposeLinear(in preBlendedMats[repVert], nRestL))
                        : nRestL;
                    if (Vector3.Dot(nExpected, nPostL) < 0.35f)
                        continue;

                    float nScaleL = hasMats
                        ? ComputeShrinkScaleAlongNormal(in preBlendedMats[repVert], in postBlendedMats[repVert], nPostL)
                        : 1f;
                    float effEpsL = epsMin * nScaleL;
                    float effCapL = dCap * nScaleL;
                    float dPreserveL = Mathf.Min(dOrigL * nScaleL, effCapL);
                    if (dNewL >= dPreserveL - 1e-4f)
                        continue;

                    float maxInnerFalseDepth = Mathf.Max(0.035f * nScaleL, effCapL * 1.5f);
                    if (dNewL < -maxInnerFalseDepth)
                        continue;

                    float lossFracL = Mathf.Clamp01((dPreserveL - dNewL) / Mathf.Max(dPreserveL, 1e-4f));
                    float dTargetL = Mathf.Lerp(dPreserveL, Mathf.Max(effEpsL, dPreserveL), lossFracL);
                    float gapL = dTargetL - dNewL;
                    if (gapL > Mathf.Max(0.05f * nScaleL, effCapL * 2.0f))
                        continue;

                    if (gapL > bestGap)
                    {
                        bestGap = gapL;
                        bestDist = dNewL;
                        bestNormal = nPostL;
                    }
                }
            }

            weldNewDist[w] = bestDist;
            weldNormal[w] = bestNormal;
            signedGap[w] = bestGap;
            return bestGap > 1e-6f;
        }

        private static Vector3 MultiplyTransposeLinear(in Matrix4x4 m, Vector3 v)
        {
            return new Vector3(
                m.m00 * v.x + m.m10 * v.y + m.m20 * v.z,
                m.m01 * v.x + m.m11 * v.y + m.m21 * v.z,
                m.m02 * v.x + m.m12 * v.y + m.m22 * v.z);
        }

        private static float ComputeShrinkScaleAlongNormal(in Matrix4x4 mPre, in Matrix4x4 mPost, Vector3 worldNormal)
        {
            Vector3 vLocal = InvertAffineVector(in mPre, worldNormal);
            Vector3 qc0 = new Vector3(mPost.m00, mPost.m10, mPost.m20);
            Vector3 qc1 = new Vector3(mPost.m01, mPost.m11, mPost.m21);
            Vector3 qc2 = new Vector3(mPost.m02, mPost.m12, mPost.m22);
            Vector3 vPost = qc0 * vLocal.x + qc1 * vLocal.y + qc2 * vLocal.z;
            return Mathf.Clamp(vPost.magnitude, 0.15f, 1f);
        }

        private static bool SolvePcgSystem(
            BodyClothGraph graph,
            float wLap,
            float wContact,
            float wTan,
            float[] alphaDiag,
            bool[] active,
            Vector3[] weldNormal,
            Vector3[] b,
            Vector3[] u,
            Vector3[] r,
            Vector3[] z,
            Vector3[] p,
            Vector3[] q,
            ref int totalPcgIters)
        {
            int wc = graph.WeldCount;

            // Compute initial residual r = b - H * u, preconditioned z = M^-1 * r.
            double bb = 0.0;
            double rz = 0.0;

            if (wc < PcgParallelThreshold)
            {
                for (int w = 0; w < wc; w++)
                {
                    Vector3 hu = ComputeRowMatVec(graph, wLap, wContact, wTan, alphaDiag, active, weldNormal, u, w);
                    Vector3 rw = b[w] - hu;
                    r[w] = rw;
                    Vector3 zw = ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], weldNormal[w], rw);
                    z[w] = zw;
                    p[w] = zw;
                    bb += Vector3.Dot(b[w], b[w]);
                    rz += Vector3.Dot(rw, zw);
                }
            }
            else
            {
                var rangePart = Partitioner.Create(0, wc, Math.Max(1024, wc / (Environment.ProcessorCount * 2)));
                object lockObj = new object();
                Parallel.ForEach(rangePart, range =>
                {
                    double localBb = 0.0;
                    double localRz = 0.0;
                    for (int w = range.Item1; w < range.Item2; w++)
                    {
                        Vector3 hu = ComputeRowMatVec(graph, wLap, wContact, wTan, alphaDiag, active, weldNormal, u, w);
                        Vector3 rw = b[w] - hu;
                        r[w] = rw;
                        Vector3 zw = ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], weldNormal[w], rw);
                        z[w] = zw;
                        p[w] = zw;
                        localBb += Vector3.Dot(b[w], b[w]);
                        localRz += Vector3.Dot(rw, zw);
                    }
                    lock (lockObj)
                    {
                        bb += localBb;
                        rz += localRz;
                    }
                });
            }

            if (bb <= 1e-18) return true;
            if (double.IsNaN(rz) || double.IsInfinity(rz) || rz < 0.0) return false;
            if (rz <= 1e-20) return true;

            double initRz = rz;
            OrderablePartitioner<Tuple<int, int>> pcgPart = wc >= PcgParallelThreshold
                ? Partitioner.Create(0, wc, Math.Max(1024, wc / (Environment.ProcessorCount * 2)))
                : null;
            object dotLock = pcgPart != null ? new object() : null;

            for (int it = 0; it < MaxPcgIters; it++)
            {
                totalPcgIters++;
                double pq = 0.0;
                if (pcgPart == null)
                {
                    for (int w = 0; w < wc; w++)
                    {
                        Vector3 qv = ComputeRowMatVec(graph, wLap, wContact, wTan, alphaDiag, active, weldNormal, p, w);
                        q[w] = qv;
                        pq += Vector3.Dot(p[w], qv);
                    }
                }
                else
                {
                    Parallel.ForEach(pcgPart, range =>
                    {
                        double localPq = 0.0;
                        for (int w = range.Item1; w < range.Item2; w++)
                        {
                            Vector3 qv = ComputeRowMatVec(graph, wLap, wContact, wTan, alphaDiag, active, weldNormal, p, w);
                            q[w] = qv;
                            localPq += Vector3.Dot(p[w], qv);
                        }
                        lock (dotLock) pq += localPq;
                    });
                }

                if (double.IsNaN(pq) || double.IsInfinity(pq)) return false;
                if (pq <= 1e-20) break;

                float alpha = (float)(rz / pq);
                if (float.IsNaN(alpha) || float.IsInfinity(alpha)) return false;

                double rzNext = 0.0;
                double rr = 0.0;

                if (pcgPart == null)
                {
                    for (int w = 0; w < wc; w++)
                    {
                        u[w] += alpha * p[w];
                        Vector3 rw = r[w] - alpha * q[w];
                        r[w] = rw;
                        Vector3 zw = ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], weldNormal[w], rw);
                        z[w] = zw;
                        rr += Vector3.Dot(rw, rw);
                        rzNext += Vector3.Dot(rw, zw);
                    }
                }
                else
                {
                    Parallel.ForEach(pcgPart, range =>
                    {
                        double localRr = 0.0;
                        double localRz = 0.0;
                        for (int w = range.Item1; w < range.Item2; w++)
                        {
                            u[w] += alpha * p[w];
                            Vector3 rw = r[w] - alpha * q[w];
                            r[w] = rw;
                            Vector3 zw = ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], weldNormal[w], rw);
                            z[w] = zw;
                            localRr += Vector3.Dot(rw, rw);
                            localRz += Vector3.Dot(rw, zw);
                        }
                        lock (dotLock)
                        {
                            rr += localRr;
                            rzNext += localRz;
                        }
                    });
                }

                if (double.IsNaN(rzNext) || double.IsInfinity(rzNext) || rzNext < 0.0) return false;
                if (rr <= (PcgRelTol * PcgRelTol) * bb || rzNext <= 1e-12 * initRz) break;

                float beta = (float)(rzNext / rz);
                rz = rzNext;

                if (pcgPart == null)
                {
                    for (int w = 0; w < wc; w++)
                        p[w] = z[w] + beta * p[w];
                }
                else
                {
                    Parallel.ForEach(pcgPart, range =>
                    {
                        for (int w = range.Item1; w < range.Item2; w++)
                            p[w] = z[w] + beta * p[w];
                    });
                }
            }

            return true;
        }

        private static Vector3 ComputeRowMatVec(
            BodyClothGraph graph,
            float wLap,
            float wContact,
            float wTan,
            float[] alphaDiag,
            bool[] active,
            Vector3[] weldNormal,
            Vector3[] vec,
            int w)
        {
            Vector3 val = vec[w] * alphaDiag[w];
            int start = graph.AdjOffsets[w];
            int end = graph.AdjOffsets[w + 1];
            for (int e = start; e < end; e++)
            {
                val -= vec[graph.AdjNeighbors[e]] * (wLap * graph.AdjEdgeWeights[e]);
            }
            if (active[w])
            {
                Vector3 n = weldNormal[w];
                val += vec[w] * wTan + n * ((wContact - wTan) * Vector3.Dot(n, vec[w]));
            }
            return val;
        }

        private static Vector3 ApplyShermanMorrisonPrecond(
            float alpha,
            float wContact,
            float wTan,
            bool isActive,
            Vector3 n,
            Vector3 r)
        {
            if (!isActive) return r * (1f / Mathf.Max(1e-8f, alpha));
            float alphaEff = Mathf.Max(1e-8f, alpha + wTan);
            float wNormal = wContact - wTan;
            float factor = wNormal / (alphaEff + wNormal);
            return (r - n * (factor * Vector3.Dot(n, r))) * (1f / alphaEff);
        }

        private static void ApplyRigidIslandsKabsch(
            BodyClothGraph graph,
            Vector3[] weldRestPos,
            Vector3[] weldPostPos,
            float[] weldOrigDist,
            float[] signedGap,
            Vector3[] weldNormal,
            float dCap,
            Vector3[] u)
        {
            if (graph.RigidIslands.Count == 0) return;

            var nonRigidWelds = new List<int>(graph.WeldCount);
            for (int w = 0; w < graph.WeldCount; w++)
            {
                if (!graph.IsWeldRigid[w]) nonRigidWelds.Add(w);
            }

            for (int idx = 0; idx < graph.RigidIslands.Count; idx++)
            {
                int[] island = graph.RigidIslands[idx];
                if (island == null || island.Length < 2) continue;

                Vector3 cRest = Vector3.zero;
                float maxIslandGap = 0f;
                for (int k = 0; k < island.Length; k++)
                {
                    int w = island[k];
                    cRest += weldRestPos[w];
                    if (weldOrigDist[w] > 0f && signedGap[w] > maxIslandGap)
                        maxIslandGap = signedGap[w];
                }
                cRest /= island.Length;

                float rIslSq = 0f;
                for (int k = 0; k < island.Length; k++)
                {
                    float dSq = (weldRestPos[island[k]] - cRest).sqrMagnitude;
                    if (dSq > rIslSq) rIslSq = dSq;
                }
                float rIsl = Mathf.Sqrt(rIslSq);

                // Case 1: Small rigid accessory (button/buckle/stud) tethered to its host cloth patch.
                if (nonRigidWelds.Count >= 3 && island.Length <= 500 && rIsl <= 0.08f)
                {
                    int anchorW = -1;
                    float anchorDistSq = float.MaxValue;
                    for (int i = 0; i < nonRigidWelds.Count; i++)
                    {
                        int nw = nonRigidWelds[i];
                        float dSq = (weldRestPos[nw] - cRest).sqrMagnitude;
                        if (dSq < anchorDistSq)
                        {
                            anchorDistSq = dSq;
                            anchorW = nw;
                        }
                    }

                    float attachThresh = Mathf.Max(rIsl + 0.025f, 0.04f);
                    if (anchorW >= 0 && anchorDistSq <= attachThresh * attachThresh)
                    {
                        Vector3 anchorRest = weldRestPos[anchorW];
                        float patchRadius = Mathf.Max(rIsl * 1.8f, 0.025f);
                        float patchRadiusSq = patchRadius * patchRadius;
                        float sigma = 0.5f * patchRadius;
                        float inv2SigmaSq = 1f / Mathf.Max(1e-8f, 2f * sigma * sigma);

                        Vector3 pHostBar = Vector3.zero;
                        Vector3 qHostBar = Vector3.zero;
                        float wHostSum = 0f;
                        float maxHostDispSq = 0f;
                        int patchCount = 0;
                        var patchWelds = new List<int>(64);
                        var patchWeights = new List<float>(64);

                        for (int i = 0; i < nonRigidWelds.Count; i++)
                        {
                            int hw = nonRigidWelds[i];
                            float dSq = (weldRestPos[hw] - anchorRest).sqrMagnitude;
                            if (dSq > patchRadiusSq) continue;
                            float wt = Mathf.Exp(-dSq * inv2SigmaSq);
                            Vector3 p = weldPostPos[hw];
                            Vector3 d = u[hw];
                            if (d.sqrMagnitude > maxHostDispSq) maxHostDispSq = d.sqrMagnitude;
                            pHostBar += p * wt;
                            qHostBar += (p + d) * wt;
                            wHostSum += wt;
                            patchCount++;
                            patchWelds.Add(hw);
                            patchWeights.Add(wt);
                        }

                        if (maxHostDispSq <= 1e-12f && maxIslandGap <= 1e-6f)
                        {
                            for (int k = 0; k < island.Length; k++) u[island[k]] = Vector3.zero;
                            continue;
                        }

                        if (wHostSum > 1e-8f)
                        {
                            pHostBar /= wHostSum;
                            qHostBar /= wHostSum;

                            Quaternion rotHost = Quaternion.identity;
                            if (patchCount >= 3)
                            {
                                Matrix4x4 H = new Matrix4x4();
                                for (int i = 0; i < patchWelds.Count; i++)
                                {
                                    int hw = patchWelds[i];
                                    float wt = patchWeights[i];
                                    Vector3 dp = weldPostPos[hw] - pHostBar;
                                    Vector3 dq = (weldPostPos[hw] + u[hw]) - qHostBar;
                                    H.m00 += wt * dq.x * dp.x; H.m01 += wt * dq.x * dp.y; H.m02 += wt * dq.x * dp.z;
                                    H.m10 += wt * dq.y * dp.x; H.m11 += wt * dq.y * dp.y; H.m12 += wt * dq.y * dp.z;
                                    H.m20 += wt * dq.z * dp.x; H.m21 += wt * dq.z * dp.y; H.m22 += wt * dq.z * dp.z;
                                }
                                float hNormSq =
                                    H.m00 * H.m00 + H.m01 * H.m01 + H.m02 * H.m02 +
                                    H.m10 * H.m10 + H.m11 * H.m11 + H.m12 * H.m12 +
                                    H.m20 * H.m20 + H.m21 * H.m21 + H.m22 * H.m22;
                                if (hNormSq > 1e-16f && !float.IsNaN(hNormSq) && !float.IsInfinity(hNormSq))
                                    rotHost = ClampRotationAngle(SolveOptimalProperRotationHorn(in H), 30f);
                            }

                            Vector3 avgPushDir = Vector3.zero;
                            float maxNeed = 0f;
                            for (int k = 0; k < island.Length; k++)
                            {
                                int w = island[k];
                                Vector3 qRigid = rotHost * (weldPostPos[w] - pHostBar) + qHostBar;
                                Vector3 dispRigid = qRigid - weldPostPos[w];
                                u[w] = dispRigid;

                                if (weldOrigDist[w] > 0f && signedGap[w] > 0f)
                                {
                                    float remain = signedGap[w] - Vector3.Dot(dispRigid, weldNormal[w]);
                                    if (remain > 0f)
                                    {
                                        avgPushDir += weldNormal[w] * remain;
                                        if (remain > maxNeed) maxNeed = remain;
                                    }
                                }
                            }

                            if (maxNeed > 1e-5f && avgPushDir.sqrMagnitude > 1e-8f)
                            {
                                Vector3 extraShift = avgPushDir.normalized * Mathf.Min(maxNeed, Mathf.Min(dCap, 0.006f));
                                for (int k = 0; k < island.Length; k++)
                                    u[island[k]] += extraShift;
                            }
                            continue;
                        }
                    }
                }

                // Case 2: Standalone rigid island or large manually-locked submesh.
                if (maxIslandGap <= 1e-6f)
                {
                    bool anyMoved = false;
                    for (int k = 0; k < island.Length; k++)
                    {
                        if (u[island[k]].sqrMagnitude > 1e-12f) { anyMoved = true; break; }
                    }
                    if (!anyMoved)
                    {
                        for (int k = 0; k < island.Length; k++) u[island[k]] = Vector3.zero;
                        continue;
                    }
                }

                Vector3 pBar = Vector3.zero;
                Vector3 qBar = Vector3.zero;
                float totalW = 0f;

                for (int k = 0; k < island.Length; k++)
                {
                    int w = island[k];
                    Vector3 p = weldPostPos[w];
                    Vector3 disp = u[w];
                    if (weldOrigDist[w] > 0f && signedGap[w] > 0f)
                    {
                        float proj = Vector3.Dot(disp, weldNormal[w]);
                        if (proj < signedGap[w])
                            disp += weldNormal[w] * (signedGap[w] - proj);
                    }
                    float weight = (weldOrigDist[w] > 0f && signedGap[w] > 0f) ? 2f : 1f;
                    pBar += p * weight;
                    qBar += (p + disp) * weight;
                    totalW += weight;
                }

                if (totalW <= 1e-6f) continue;
                pBar /= totalW;
                qBar /= totalW;

                // Cross-covariance H = sum w_i (q_i - qBar)(p_i - pBar)^T
                Matrix4x4 HStand = new Matrix4x4();
                for (int k = 0; k < island.Length; k++)
                {
                    int w = island[k];
                    Vector3 dp = weldPostPos[w] - pBar;
                    Vector3 disp = u[w];
                    if (weldOrigDist[w] > 0f && signedGap[w] > 0f)
                    {
                        float proj = Vector3.Dot(disp, weldNormal[w]);
                        if (proj < signedGap[w])
                            disp += weldNormal[w] * (signedGap[w] - proj);
                    }
                    Vector3 dq = (weldPostPos[w] + disp) - qBar;
                    float weight = (weldOrigDist[w] > 0f && signedGap[w] > 0f) ? 2f : 1f;

                    HStand.m00 += weight * dq.x * dp.x; HStand.m01 += weight * dq.x * dp.y; HStand.m02 += weight * dq.x * dp.z;
                    HStand.m10 += weight * dq.y * dp.x; HStand.m11 += weight * dq.y * dp.y; HStand.m12 += weight * dq.y * dp.z;
                    HStand.m20 += weight * dq.z * dp.x; HStand.m21 += weight * dq.z * dp.y; HStand.m22 += weight * dq.z * dp.z;
                }

                // Horn's (1987) Unit Quaternion method guarantees proper rotation det(R) = +1 (no reflections).
                Quaternion rot = ClampRotationAngle(SolveOptimalProperRotationHorn(in HStand), 25f);
                Vector3 trans = qBar - pBar;
                float maxTrans = Mathf.Min(0.08f, Mathf.Max(maxIslandGap * 1.5f, 0.005f));
                float transMag = trans.magnitude;
                if (transMag > maxTrans && transMag > 1e-6f)
                    trans *= maxTrans / transMag;
                Vector3 clampedQBar = pBar + trans;

                // Apply bounded rigid motion and check if island still needs averaged clearance shift.
                Vector3 standPushDir = Vector3.zero;
                float standMaxNeed = 0f;

                for (int k = 0; k < island.Length; k++)
                {
                    int w = island[k];
                    Vector3 qRigid = rot * (weldPostPos[w] - pBar) + clampedQBar;
                    Vector3 dispRigid = qRigid - weldPostPos[w];
                    u[w] = dispRigid;

                    if (weldOrigDist[w] > 0f && signedGap[w] > 0f)
                    {
                        float remain = signedGap[w] - Vector3.Dot(dispRigid, weldNormal[w]);
                        if (remain > 0f)
                        {
                            standPushDir += weldNormal[w] * remain;
                            if (remain > standMaxNeed) standMaxNeed = remain;
                        }
                    }
                }

                if (standMaxNeed > 1e-5f && standPushDir.sqrMagnitude > 1e-8f)
                {
                    Vector3 extraShift = standPushDir.normalized * Mathf.Min(standMaxNeed, Mathf.Min(dCap, 0.02f));
                    for (int k = 0; k < island.Length; k++)
                        u[island[k]] += extraShift;
                }
            }
        }

        private static Quaternion ClampRotationAngle(Quaternion q, float maxDeg)
        {
            if (q.w < 0f)
            {
                q.x = -q.x;
                q.y = -q.y;
                q.z = -q.z;
                q.w = -q.w;
            }
            float angle = 2f * Mathf.Acos(Mathf.Clamp(q.w, -1f, 1f)) * Mathf.Rad2Deg;
            if (angle <= maxDeg || angle < 1e-4f) return q;
            return Quaternion.Slerp(Quaternion.identity, q, maxDeg / angle);
        }

        // Horn's 4x4 symmetric Davenport K-matrix solved by Jacobi eigendecomposition.
        // Always produces a unit quaternion corresponding to det(R) = +1.
        private static Quaternion SolveOptimalProperRotationHorn(in Matrix4x4 H)
        {
            double Sxx = H.m00, Sxy = H.m01, Sxz = H.m02;
            double Syx = H.m10, Syy = H.m11, Syz = H.m12;
            double Szx = H.m20, Szy = H.m21, Szz = H.m22;

            //Wait: H = sum dq * dp^T, Horn maps trace(R * H) -> symmetric 4x4 N matrix
            // Note: trace(R * sum dq dp^T) = sum dq^T R dp, so N uses transpose(H) entries:
            double[,] N = new double[4, 4];
            N[0, 0] = Sxx + Syy + Szz;
            N[0, 1] = N[1, 0] = Szy - Syz;
            N[0, 2] = N[2, 0] = Sxz - Szx;
            N[0, 3] = N[3, 0] = Syx - Sxy;

            N[1, 1] = Sxx - Syy - Szz;
            N[1, 2] = N[2, 1] = Sxy + Syx;
            N[1, 3] = N[3, 1] = Szx + Sxz;

            N[2, 2] = -Sxx + Syy - Szz;
            N[2, 3] = N[3, 2] = Syz + Szy;

            N[3, 3] = -Sxx - Syy + Szz;

            double[,] V = new double[4, 4];
            for (int i = 0; i < 4; i++) V[i, i] = 1.0;

            for (int sweep = 0; sweep < 16; sweep++)
            {
                double offDiag = 0.0;
                for (int r = 0; r < 4; r++)
                    for (int c = r + 1; c < 4; c++)
                        offDiag += N[r, c] * N[r, c];
                if (offDiag < 1e-24) break;

                for (int p = 0; p < 3; p++)
                {
                    for (int q = p + 1; q < 4; q++)
                    {
                        double apq = N[p, q];
                        if (Math.Abs(apq) < 1e-16) continue;
                        double tau = (N[q, q] - N[p, p]) / (2.0 * apq);
                        double t = tau >= 0.0
                            ? 1.0 / (tau + Math.Sqrt(1.0 + tau * tau))
                            : -1.0 / (-tau + Math.Sqrt(1.0 + tau * tau));
                        double c = 1.0 / Math.Sqrt(1.0 + t * t);
                        double s = t * c;

                        double app = N[p, p];
                        double aqq = N[q, q];
                        N[p, p] = app - t * apq;
                        N[q, q] = aqq + t * apq;
                        N[p, q] = N[q, p] = 0.0;

                        for (int r = 0; r < 4; r++)
                        {
                            if (r == p || r == q) continue;
                            double arp = N[r, p];
                            double arq = N[r, q];
                            N[r, p] = N[p, r] = c * arp - s * arq;
                            N[r, q] = N[q, r] = s * arp + c * arq;
                        }

                        for (int r = 0; r < 4; r++)
                        {
                            double vrp = V[r, p];
                            double vrq = V[r, q];
                            V[r, p] = c * vrp - s * vrq;
                            V[r, q] = s * vrp + c * vrq;
                        }
                    }
                }
            }

            int bestCol = 0;
            double bestVal = N[0, 0];
            for (int i = 1; i < 4; i++)
            {
                if (N[i, i] > bestVal)
                {
                    bestVal = N[i, i];
                    bestCol = i;
                }
            }

            float qw = (float)V[0, bestCol];
            float qx = (float)V[1, bestCol];
            float qy = (float)V[2, bestCol];
            float qz = (float)V[3, bestCol];
            float lenSq = qw * qw + qx * qx + qy * qy + qz * qz;
            if (lenSq < 1e-12f || float.IsNaN(lenSq)) return Quaternion.identity;
            float inv = 1f / Mathf.Sqrt(lenSq);
            return new Quaternion(qx * inv, qy * inv, qz * inv, qw * inv);
        }

        private static void ApplyXpbdStrainGuard(
            BodyClothGraph graph,
            Vector3[] weldPostPos,
            float[] weldOrigDist,
            float[] signedGap,
            Vector3[] weldNormal,
            float maxEdgeStrain,
            Vector3[] u)
        {
            int wc = graph.WeldCount;
            float maxStrain = Mathf.Max(1.05f, maxEdgeStrain);

            // Check if any edge exceeds strain limit before running XPBD iterations.
            bool hasExcessiveStrain = false;
            for (int a = 0; a < wc && !hasExcessiveStrain; a++)
            {
                int start = graph.AdjOffsets[a];
                int end = graph.AdjOffsets[a + 1];
                Vector3 pa = weldPostPos[a];
                Vector3 xa = pa + u[a];
                for (int e = start; e < end; e++)
                {
                    int b = graph.AdjNeighbors[e];
                    if (b <= a) continue;
                    float restLen = Vector3.Distance(pa, weldPostPos[b]);
                    if (restLen < 1e-5f) continue;
                    float curLen = Vector3.Distance(xa, weldPostPos[b] + u[b]);
                    if (curLen > restLen * maxStrain)
                    {
                        hasExcessiveStrain = true;
                        break;
                    }
                }
            }
            if (!hasExcessiveStrain) return;

            for (int it = 0; it < XpbdStrainIters; it++)
            {
                for (int a = 0; a < wc; a++)
                {
                    float invMa = (weldOrigDist[a] <= 0f || graph.IsWeldRigid[a]) ? 0f : 1f;
                    int start = graph.AdjOffsets[a];
                    int end = graph.AdjOffsets[a + 1];
                    for (int e = start; e < end; e++)
                    {
                        int b = graph.AdjNeighbors[e];
                        if (b <= a) continue;
                        float invMb = (weldOrigDist[b] <= 0f || graph.IsWeldRigid[b]) ? 0f : 1f;
                        float wSum = invMa + invMb;
                        if (wSum <= 0f) continue;

                        float restLen = Vector3.Distance(weldPostPos[a], weldPostPos[b]);
                        if (restLen < 1e-5f) continue;
                        float maxAllowed = restLen * maxStrain;

                        Vector3 xa = weldPostPos[a] + u[a];
                        Vector3 xb = weldPostPos[b] + u[b];
                        Vector3 diff = xb - xa;
                        float curLen = diff.magnitude;
                        if (curLen <= maxAllowed || curLen < 1e-7f) continue;

                        Vector3 corr = diff * ((curLen - maxAllowed) / (curLen * wSum));
                        if (invMa > 0f) u[a] += corr * invMa;
                        if (invMb > 0f) u[b] -= corr * invMb;
                    }
                }

                // Re-enforce contact lower bound so XPBD never pushes back into body.
                for (int w = 0; w < wc; w++)
                {
                    if (weldOrigDist[w] <= 0f || graph.IsWeldRigid[w] || signedGap[w] <= 0f) continue;
                    float proj = Vector3.Dot(u[w], weldNormal[w]);
                    if (proj < signedGap[w])
                        u[w] += weldNormal[w] * (signedGap[w] - proj);
                }
            }
        }

        private static void ApplyFlippedTriangleGuard(
            BodyClothGraph graph,
            int[] allTris,
            Vector3[] weldPostPos,
            float[] weldOrigDist,
            float[] signedGap,
            Vector3[] weldNormal,
            Vector3[] u)
        {
            int wc = graph.WeldCount;
            var dampMark = new bool[wc];

            for (int pass = 0; pass < FlipRollbackPasses; pass++)
            {
                Array.Clear(dampMark, 0, wc);
                bool anyFlipped = false;

                for (int t = 0; t + 2 < allTris.Length; t += 3)
                {
                    int wa = graph.VertToWeld[allTris[t]];
                    int wb = graph.VertToWeld[allTris[t + 1]];
                    int wcIdx = graph.VertToWeld[allTris[t + 2]];
                    if (wa == wb || wb == wcIdx || wcIdx == wa) continue;

                    Vector3 pa = weldPostPos[wa], pb = weldPostPos[wb], pc = weldPostPos[wcIdx];
                    Vector3 nBefore = Vector3.Cross(pb - pa, pc - pa);
                    float sqBefore = nBefore.sqrMagnitude;
                    if (sqBefore <= 1e-16f) continue;

                    Vector3 qa = pa + u[wa], qb = pb + u[wb], qc = pc + u[wcIdx];
                    Vector3 nAfter = Vector3.Cross(qb - qa, qc - qa);
                    float sqAfter = nAfter.sqrMagnitude;
                    if (sqAfter <= 1e-16f || Vector3.Dot(nBefore, nAfter) < 0f)
                    {
                        anyFlipped = true;
                        dampMark[wa] = true;
                        dampMark[wb] = true;
                        dampMark[wcIdx] = true;
                    }
                }

                if (!anyFlipped) break;

                for (int w = 0; w < wc; w++)
                {
                    if (!dampMark[w] || graph.IsWeldRigid[w]) continue;
                    u[w] *= 0.5f;
                    if (weldOrigDist[w] > 0f && signedGap[w] > 0f)
                    {
                        float proj = Vector3.Dot(u[w], weldNormal[w]);
                        if (proj < signedGap[w] * 0.5f)
                            u[w] += weldNormal[w] * (signedGap[w] * 0.5f - proj);
                    }
                }
            }
        }

        private static bool HasInvalidVectors(Vector3[] arr)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                Vector3 v = arr[i];
                if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z)
                    || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z)
                    || v.sqrMagnitude > 0.1225f)
                    return true;
            }
            return false;
        }

        private static void ComputeSafeNormalFallback(
            BodyClothGraph graph,
            float[] weldOrigDist,
            float[] signedGap,
            Vector3[] weldNormal,
            float lapStiff,
            Vector3[] u)
        {
            int wc = graph.WeldCount;
            for (int w = 0; w < wc; w++)
            {
                u[w] = (weldOrigDist[w] > 0f && signedGap[w] > 0f)
                    ? weldNormal[w] * Mathf.Min(signedGap[w], 0.10f)
                    : Vector3.zero;
            }

            var next = new Vector3[wc];
            float alpha = Mathf.Clamp(lapStiff * 0.5f, 0.1f, 0.6f);
            for (int it = 0; it < 3; it++)
            {
                for (int w = 0; w < wc; w++)
                {
                    if (weldOrigDist[w] <= 0f) { next[w] = Vector3.zero; continue; }
                    int start = graph.AdjOffsets[w];
                    int end = graph.AdjOffsets[w + 1];
                    Vector3 sum = Vector3.zero;
                    float wSum = 0f;
                    for (int e = start; e < end; e++)
                    {
                        int nb = graph.AdjNeighbors[e];
                        if (weldOrigDist[nb] <= 0f) continue;
                        float ew = graph.AdjSmoothWeights[e];
                        sum += u[nb] * ew;
                        wSum += ew;
                    }
                    Vector3 val = wSum > 1e-8f ? Vector3.Lerp(u[w], sum / wSum, alpha) : u[w];
                    if (signedGap[w] > 0f)
                    {
                        float proj = Vector3.Dot(val, weldNormal[w]);
                        if (proj < signedGap[w]) val += weldNormal[w] * (signedGap[w] - proj);
                    }
                    next[w] = val;
                }
                Array.Copy(next, u, wc);
            }
        }

        private static void ApplyDisplacementToTargetMesh(
            BuildContext ctx,
            Renderer renderer,
            Mesh sourceMesh,
            int[] allTris,
            Vector3[] objDisp,
            bool exportAsBlendShape,
            string blendShapeName,
            int presetIndex,
            int movedCount,
            bool usedFallback,
            Dictionary<Renderer, Mesh> clonedMeshCache,
            Dictionary<SkinnedMeshRenderer, (Bounds origBounds, float maxDisp)> boundsCache,
            List<ClothFitBlendShapeResult> results)
        {
            if (exportAsBlendShape && !(renderer is SkinnedMeshRenderer))
                return;

            Mesh targetMesh = null;
            if (clonedMeshCache != null && clonedMeshCache.TryGetValue(renderer, out Mesh existingClone))
            {
                targetMesh = existingClone;
            }
            else
            {
                targetMesh = Object.Instantiate(sourceMesh);
                targetMesh.name = sourceMesh.name + "_MCR_BodyStudioFit";
                ctx.AssetSaver.SaveAsset(targetMesh);
                MacaronBuildMaterialMap.RegisterObjectReplacement(ctx.AvatarRootObject, sourceMesh, targetMesh);
                BodyStudioClothingDetector.SetSharedMesh(renderer, targetMesh);
                if (clonedMeshCache != null) clonedMeshCache[renderer] = targetMesh;
            }

            int vc = targetMesh.vertexCount;
            Vector3[] baseVerts = targetMesh.vertices;
            Vector3[] baseNormals = targetMesh.normals;
            bool hasNormals = baseNormals != null && baseNormals.Length == vc;

            Vector3[] newNormals = hasNormals
                ? ComputeIncrementalNormals(baseVerts, baseNormals, allTris, objDisp)
                : null;

            if (!exportAsBlendShape)
            {
                for (int v = 0; v < vc; v++) baseVerts[v] += objDisp[v];
                targetMesh.vertices = baseVerts;
                if (newNormals != null) targetMesh.normals = newNormals;
                targetMesh.RecalculateBounds();
                ExpandSmrLocalBounds(renderer as SkinnedMeshRenderer, targetMesh, objDisp, boundsCache);
                return;
            }

            string finalShapeName = blendShapeName;
            if (targetMesh.GetBlendShapeIndex(finalShapeName) >= 0)
                finalShapeName = blendShapeName + "_" + targetMesh.blendShapeCount;

            var deltaNormals = new Vector3[vc];
            if (newNormals != null)
            {
                for (int v = 0; v < vc; v++)
                    deltaNormals[v] = newNormals[v] - baseNormals[v];
            }
            var zeroTangents = new Vector3[vc];
            targetMesh.AddBlendShapeFrame(finalShapeName, 100f, objDisp, deltaNormals, zeroTangents);
            ExpandSmrLocalBounds(renderer as SkinnedMeshRenderer, targetMesh, objDisp, boundsCache);

            if (renderer is SkinnedMeshRenderer smr)
            {
                results.Add(new ClothFitBlendShapeResult
                {
                    TargetRenderer = smr,
                    BlendShapeName = finalShapeName,
                    PresetIndex = presetIndex,
                    ModifiedVertexCount = movedCount,
                    UsedFallback = usedFallback,
                });
            }
        }

        private static Vector3[] ComputeIncrementalNormals(
            Vector3[] baseVerts,
            Vector3[] baseNormals,
            int[] allTris,
            Vector3[] objDisp)
        {
            int vc = baseVerts.Length;
            var outNormals = new Vector3[vc];
            Array.Copy(baseNormals, outNormals, vc);

            var rotAcc = new Vector3[vc];
            var wAcc = new float[vc];

            for (int t = 0; t + 2 < allTris.Length; t += 3)
            {
                int a = allTris[t], b = allTris[t + 1], c = allTris[t + 2];
                if ((uint)a >= (uint)vc || (uint)b >= (uint)vc || (uint)c >= (uint)vc) continue;
                if (objDisp[a].sqrMagnitude <= 1e-14f && objDisp[b].sqrMagnitude <= 1e-14f && objDisp[c].sqrMagnitude <= 1e-14f)
                    continue;

                Vector3 pa = baseVerts[a], pb = baseVerts[b], pc = baseVerts[c];
                Vector3 n0 = Vector3.Cross(pb - pa, pc - pa);
                float area2 = n0.magnitude;
                if (area2 <= 1e-12f) continue;

                Vector3 qa = pa + objDisp[a], qb = pb + objDisp[b], qc = pc + objDisp[c];
                Vector3 n1 = Vector3.Cross(qb - qa, qc - qa);
                float area2After = n1.magnitude;
                if (area2After <= 1e-12f) continue;

                Vector3 u0 = n0 / area2;
                Vector3 u1 = n1 / area2After;
                Vector3 axis = Vector3.Cross(u0, u1);
                float sinA = axis.magnitude;
                if (sinA <= 1e-6f) continue;
                float cosA = Mathf.Clamp(Vector3.Dot(u0, u1), -1f, 1f);
                float ang = Mathf.Atan2(sinA, cosA);
                Vector3 rotVec = (axis / sinA) * (ang * area2);

                rotAcc[a] += rotVec; wAcc[a] += area2;
                rotAcc[b] += rotVec; wAcc[b] += area2;
                rotAcc[c] += rotVec; wAcc[c] += area2;
            }

            for (int v = 0; v < vc; v++)
            {
                if (wAcc[v] <= 1e-12f || objDisp[v].sqrMagnitude <= 1e-14f) continue;
                Vector3 avgRot = rotAcc[v] / wAcc[v];
                float ang = avgRot.magnitude;
                if (ang <= 1e-6f) continue;
                Quaternion q = Quaternion.AngleAxis(ang * Mathf.Rad2Deg, avgRot / ang);
                outNormals[v] = (q * baseNormals[v]).normalized;
            }

            return outNormals;
        }

        private static void ExpandSmrLocalBounds(
            SkinnedMeshRenderer smr,
            Mesh mesh,
            Vector3[] objDisp,
            Dictionary<SkinnedMeshRenderer, (Bounds origBounds, float maxDisp)> boundsCache)
        {
            if (smr == null) return;
            // Compute max displacement magnitude and expand non-cumulatively from original localBounds.
            float maxDisp = 0f;
            for (int i = 0; i < objDisp.Length; i++)
            {
                float d = objDisp[i].magnitude;
                if (d > maxDisp) maxDisp = d;
            }
            if (maxDisp <= 1e-5f) return;

            Bounds baseBounds;
            float prevMax = 0f;
            if (boundsCache != null && boundsCache.TryGetValue(smr, out var cached))
            {
                baseBounds = cached.origBounds;
                prevMax = cached.maxDisp;
            }
            else
            {
                baseBounds = smr.localBounds;
                if (baseBounds.size.sqrMagnitude <= 1e-8f && mesh != null)
                    baseBounds = mesh.bounds;
            }

            float effectiveMax = Mathf.Max(prevMax, maxDisp);
            if (boundsCache != null) boundsCache[smr] = (baseBounds, effectiveMax);

            Bounds expanded = baseBounds;
            expanded.Expand(effectiveMax * 2f);
            smr.localBounds = expanded;
        }

        private static Vector3 InvertAffineVector(in Matrix4x4 m, Vector3 v)
        {
            Vector3 c0 = new Vector3(m.m00, m.m10, m.m20);
            Vector3 c1 = new Vector3(m.m01, m.m11, m.m21);
            Vector3 c2 = new Vector3(m.m02, m.m12, m.m22);

            Vector3 r0 = Vector3.Cross(c1, c2);
            Vector3 r1 = Vector3.Cross(c2, c0);
            Vector3 r2 = Vector3.Cross(c0, c1);
            float det = Vector3.Dot(c0, r0);
            if (Mathf.Abs(det) < 1e-10f) return v;

            float invDet = 1f / det;
            return new Vector3(Vector3.Dot(r0, v), Vector3.Dot(r1, v), Vector3.Dot(r2, v)) * invDet;
        }
    }
}
