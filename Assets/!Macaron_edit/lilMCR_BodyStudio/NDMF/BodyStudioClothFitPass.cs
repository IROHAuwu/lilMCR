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
        private const int PcgParallelThreshold = 4096;
        private const int BvhParallelThreshold = 1024;
        private const float DistantLayerCutoffMeters = 0.08f;
        private const float StackedLinkDistance = 0.003f;
        private const float MinLayerGap = 0.0002f;
        private const float LayerContactTolerance = 0.0003f;
        private const int MaxLayerRounds = 2;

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
                ctx.AvatarRootObject, studio);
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
            var links = new BodyStudioVrcFuryLinks(ctx.AvatarRootObject, boneResult.BoneMap);

            var boundsCache = new Dictionary<SkinnedMeshRenderer, (Bounds origBounds, float maxDisp)>();

            if (!toggleEnabled)
            {
                RestPose rest = BuildRestPose(classification.BodyRenderers, activeTargets, links, boneResult.PreWorldMatrices, settings, respectShapes);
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
                RestPose rest = BuildRestPose(classification.BodyRenderers, activeTargets, links, boneResult.PreWorldMatrices, settings, respectShapes);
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
                    {
                        rest = BuildRestPose(classification.BodyRenderers, activeTargets, links, presetPre, settings, respectShapes);
                        bool manyPoses = false;
                        for (int later = p + 1; later < presetCount && !manyPoses; later++)
                        {
                            BodyTogglePresetEntry other = studio.toggle.presets[later];
                            manyPoses = other != null && !(other.main.IsDefault() && other.fine.IsDefault());
                        }
                        foreach (RestTarget t in rest.Targets)
                            t.ManyPoses = manyPoses;
                    }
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
            public readonly bool[] IgnoredVerts;    // parts that lie on top of the garment being solved, or null
            public readonly LayerRestHit[] RestHits;    // per weld of the garment on top, kept for the next pose, or null
            public StackedLayerBvh(BodySurfaceBvh restBvh, BodySurfaceBvh postBvh, bool[] ignoredVerts, LayerRestHit[] restHits)
            {
                RestBvh = restBvh;
                PostBvh = postBvh;
                IgnoredVerts = ignoredVerts;
                RestHits = restHits;
            }
        }

        // The surface of a layer below a weld before the change.
        private struct LayerRestHit
        {
            public bool Known;
            public bool Hit;
            public float Dist;
            public Vector3 Normal;
            public Vector3 Point;
        }

        // The avatar before Body Studio changes it. The pre matrices are the live bone transforms, so this is the same for
        // every preset: it is built once per Execute and only read after that.
        private sealed class RestPose
        {
            public IReadOnlyDictionary<Transform, Matrix4x4> PreWorld;
            public BodySurfaceBvh BodyBvh;
            public readonly List<RestTarget> Targets = new List<RestTarget>();
            public readonly List<RestBody> Bodies = new List<RestBody>();
        }

        private sealed class RestBody
        {
            public Renderer Renderer;
            public Mesh Mesh;
            public Vector3[] RestPos;
            public Vector3[] RestWorldPos;
            public int[] ActiveTris;
        }

        private sealed class RestTarget
        {
            public BodyClothingTarget Target;
            public Mesh SourceMesh;
            public Vector3[] RestPos;
            public Vector3[] RestWorldPos;
            public int[] AllTris;
            public int[] NonCollapsedTris;
            public float[] OrigClearance;
            public BodySurfaceAnchor[] OrigBodyAnchor;    // invalid where no body surface is near
            public float MeanPositiveClearance;
            public float[] WeldOrigDist;                  // per weld, filled by the first FindContacts and shared by all poses
            public Vector3[] WeldRestPos;
            public BodyClothGraph Graph;
            public Matrix4x4[] PreBlendedMats;
            public BodySurfaceBvh LayerBvh;
            public List<(Transform bone, Transform target)> LinkedBones;    // attached by VRCFury later, or null
            public readonly Dictionary<RestTarget, int[]> WeldsOver = new Dictionary<RestTarget, int[]>();
            public bool ManyPoses;                        // worth keeping LayerHits
            public readonly Dictionary<(RestTarget layer, bool all), LayerRestHit[]> LayerHits = new Dictionary<(RestTarget layer, bool all), LayerRestHit[]>();
        }

        private sealed class PreparedTarget
        {
            public RestTarget Rest;
            public Vector3[] PostWorldPos;
            public Matrix4x4[] PostBlendedMats;
            public Vector3 PostMin;
            public Vector3 PostMax;

            // One value per weld, filled by FindContacts.
            public Vector3[] WeldPostPos;
            public Vector3[] ContactNormal;
            public float[] ContactGap;
            public int Violations;

            public Vector3[] Solved;
            public bool UsedFallback;
            public string Warning;
            public int ActiveSetIterations;
            public int PcgIterations;
            public bool CanStack;
            public BodySurfaceBvh SolvedBvh;    // only while it pushes the garments around it
        }

        private static RestPose BuildRestPose(
            IReadOnlyList<Renderer> bodyRenderers,
            IReadOnlyList<BodyClothingTarget> targets,
            BodyStudioVrcFuryLinks links,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            BodyClothSettings settings,
            bool respectShapes)
        {
            var rest = new RestPose { PreWorld = preWorld };
            var surfaces = new List<(Vector3[] verts, int[] tris)>(bodyRenderers.Count);
            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                Renderer br = bodyRenderers[i];
                Mesh bm = BodyStudioClothingDetector.GetSharedMesh(br);
                if (br == null || bm == null || bm.vertexCount == 0) continue;
                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(br, bm, respectShapes, out Vector3[] bRestPos, out _);
                int[] bActiveTris = BodySurfaceBvh.FilterNonCollapsedTriangles(br, bm, bRestPos, respectShapes);
                if (bActiveTris.Length < 3) continue;
                Vector3[] bRestWorld = BodyStudioMeshEval.EvaluateWorldPositionsFromRest(br, bm, bRestPos, preWorld);
                surfaces.Add((bRestWorld, bActiveTris));
                rest.Bodies.Add(new RestBody { Renderer = br, Mesh = bm, RestPos = bRestPos, RestWorldPos = bRestWorld, ActiveTris = bActiveTris });
            }
            rest.BodyBvh = BodySurfaceBvh.BuildFromWorldSurfaces(surfaces);
            if (rest.BodyBvh.TriangleCount == 0) return rest;

            for (int i = 0; i < targets.Count; i++)
            {
                BodyClothingTarget target = targets[i];
                Mesh srcMesh = BodyStudioClothingDetector.GetSharedMesh(target.Renderer);
                if (srcMesh == null || srcMesh.vertexCount == 0) continue;

                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(
                    target.Renderer, srcMesh, respectShapes,
                    out Vector3[] restPos, out _);

                int vc = restPos.Length;
                var restWorldPos = new Vector3[vc];
                var preBlendedMats = new Matrix4x4[vc];
                Matrix4x4[] preSkinMats = BodyStudioMeshEval.BuildSkinningMatrices(target.Renderer, srcMesh, preWorld);
                BodyStudioMeshEval.ResolveBoneWorldMatrix(target.Renderer.transform, preWorld, out Matrix4x4 fallbackPre);
                EvaluatePositions(restPos, srcMesh, preSkinMats, in fallbackPre, restWorldPos, preBlendedMats);

                var origClearance = new float[vc];
                var origBodyAnchor = new BodySurfaceAnchor[vc];
                EvaluateOrigClearanceParallel(restWorldPos, rest.BodyBvh, settings.epsilonMin, settings.dCap, origClearance, origBodyAnchor, out float meanPos);

                int[] allTris = BodyStudioMeshEval.CollectAllTriangles(srcMesh);
                int[] activeTris = BodySurfaceBvh.FilterNonCollapsedTriangles(target.Renderer, srcMesh, restPos, respectShapes, precollectedTris: allTris);
                BodySurfaceBvh layerBvh = BodySurfaceBvh.BuildFromWorldSurface(restWorldPos, activeTris);
                rest.Targets.Add(new RestTarget
                {
                    Target = target,
                    SourceMesh = srcMesh,
                    RestPos = restPos,
                    RestWorldPos = restWorldPos,
                    AllTris = allTris,
                    NonCollapsedTris = activeTris,
                    OrigClearance = origClearance,
                    OrigBodyAnchor = origBodyAnchor,
                    MeanPositiveClearance = meanPos,
                    Graph = LinkStackedSurfaces(BodyClothGraph.Build(target.Renderer, srcMesh, restPos, settings), restWorldPos, activeTris, layerBvh),
                    PreBlendedMats = preBlendedMats,
                    LayerBvh = layerBvh,
                    LinkedBones = links.BonesOf(target.Renderer),
                });
            }
            return rest;
        }

        // Bows, trims, collars and linings are often loose pieces, or far apart along the mesh, although they lie on each other.
        // Joining them lets the solver move such a stack as one, so one layer does not pass through the other.
        private static BodyClothGraph LinkStackedSurfaces(BodyClothGraph graph, Vector3[] worldPos, int[] tris, BodySurfaceBvh bvh)
        {
            int wc = graph.WeldCount;
            if (wc < 4 || bvh.TriangleCount == 0) return graph;

            var normals = new Vector3[wc];
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                Vector3 a = worldPos[tris[t]];
                Vector3 n = Vector3.Cross(worldPos[tris[t + 1]] - a, worldPos[tris[t + 2]] - a);
                normals[graph.VertToWeld[tris[t]]] += n;
                normals[graph.VertToWeld[tris[t + 1]]] += n;
                normals[graph.VertToWeld[tris[t + 2]]] += n;
            }

            int[] bvhTris = bvh.Triangles;
            var found = new int[wc];
            var ranges = Partitioner.Create(0, wc, Math.Max(512, wc / (Environment.ProcessorCount * 2)));
            Parallel.ForEach(ranges, range =>
            {
                var stack = new int[64];
                var ringMark = new int[wc];
                for (int w = range.Item1; w < range.Item2; w++)
                {
                    found[w] = -1;
                    float mag = normals[w].magnitude;
                    if (mag <= 1e-12f) continue;
                    int id = w + 1;
                    ringMark[w] = id;
                    for (int e = graph.AdjOffsets[w]; e < graph.AdjOffsets[w + 1]; e++)
                    {
                        int near = graph.AdjNeighbors[e];
                        ringMark[near] = id;
                        for (int k = graph.AdjOffsets[near]; k < graph.AdjOffsets[near + 1]; k++) ringMark[graph.AdjNeighbors[k]] = id;
                    }
                    found[w] = bvh.QueryStackedTriangle(
                        worldPos[graph.WeldToVerts[w][0]], normals[w] / mag, StackedLinkDistance, graph.VertToWeld, ringMark, id, stack);
                }
            });

            var links = new List<(int a, int b)>();
            var seen = new HashSet<long>();
            for (int w = 0; w < wc; w++)
            {
                if (found[w] < 0) continue;
                for (int c = 0; c < 3; c++)
                {
                    int other = graph.VertToWeld[bvhTris[found[w] * 3 + c]];
                    long key = w < other ? ((long)w << 32) | (uint)other : ((long)other << 32) | (uint)w;
                    if (seen.Add(key)) links.Add((w, other));
                }
            }
            return graph.WithLinks(links);
        }

        private static void EvaluatePositions(
            Vector3[] restPos,
            Mesh mesh,
            Matrix4x4[] skinMats,
            in Matrix4x4 fallback,
            Vector3[] worldPos,
            Matrix4x4[] blendedMats)
        {
            if (skinMats != null)
            {
                BodyStudioMeshEval.EvaluateSkinned(restPos, mesh, skinMats, fallback, worldPos, blendedMats);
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
                // VRCFury moves these clothes to the body later. A fit for the place where they are now would dent them.
                if (BodyStudioVrcFuryLinks.LeftBehind(rt.LinkedBones, rest.PreWorld, postWorld)) continue;
                Renderer renderer = rt.Target.Renderer;
                int vc = rt.RestPos.Length;
                var postWorldPos = new Vector3[vc];
                var postBlendedMats = new Matrix4x4[vc];
                Matrix4x4[] skinMats = BodyStudioMeshEval.BuildSkinningMatrices(renderer, rt.SourceMesh, postWorld);
                BodyStudioMeshEval.ResolveBoneWorldMatrix(renderer.transform, postWorld, out Matrix4x4 fallbackPost);
                EvaluatePositions(rt.RestPos, rt.SourceMesh, skinMats, in fallbackPost, postWorldPos, postBlendedMats);

                ComputeAabb(postWorldPos, out Vector3 postMin, out Vector3 postMax);
                prepared.Add(new PreparedTarget
                {
                    Rest = rt,
                    PostWorldPos = postWorldPos,
                    PostBlendedMats = postBlendedMats,
                    PostMin = postMin,
                    PostMax = postMax,
                    // Only active, close layers push the ones around them.
                    CanStack = settings.multiLayerOrdering
                        && renderer.gameObject.activeInHierarchy
                        && renderer.enabled
                        && !rt.Target.IsDirectBoneParented
                        && rt.MeanPositiveClearance < DistantLayerCutoffMeters,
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
                Vector3[] bWorld = BodyStudioMeshEval.EvaluateWorldPositionsFromRest(body.Renderer, body.Mesh, body.RestPos, postWorld);
                BodySurfaceBvh bvh = BodySurfaceBvh.BuildFromWorldSurface(bWorld, body.ActiveTris);
                if (bvh.TriangleCount == 0) continue;
                bvh.AttachRestSurface(body.RestWorldPos);
                bodyBvhs.Add(bvh);
            }
            if (bodyBvhs.Count == 0) return;

            SolveLayers(prepared, bodyBvhs, settings);

            for (int layerIdx = 0; layerIdx < prepared.Count; layerIdx++)
            {
                PreparedTarget item = prepared[layerIdx];
                Renderer renderer = item.Rest.Target.Renderer;
                if (!string.IsNullOrEmpty(item.Warning))
                    Debug.LogWarning("[lilMCR Body Studio] " + renderer.name + ": " + item.Warning, renderer);

                int vc = item.Solved.Length;
                BodyStudioDiagnosticsExporter.RecordClothFitLayerTelemetry(
                    ctx != null ? ctx.AvatarRootObject : null,
                    new BodyStudioClothLayerTelemetryDiag
                    {
                        rendererName = renderer.name,
                        vertexCount = vc,
                        weldedVertexCount = item.Rest.Graph.WeldCount,
                        activeSetIterations = item.ActiveSetIterations,
                        pcgIterations = item.PcgIterations,
                        converged = !item.UsedFallback,
                        usedFallback = item.UsedFallback,
                    });

                int movedCount = 0;
                for (int v = 0; v < vc; v++)
                {
                    if (item.Solved[v].sqrMagnitude > 1e-12f) movedCount++;
                }
                if (movedCount == 0) continue;

                // Map solved world displacement back to object space.
                var objDisp = new Vector3[vc];
                for (int v = 0; v < vc; v++)
                {
                    Vector3 wd = item.Solved[v];
                    objDisp[v] = wd.sqrMagnitude > 1e-14f
                        ? InvertAffineVector(in item.PostBlendedMats[v], wd)
                        : Vector3.zero;
                }

                ApplyDisplacementToTargetMesh(
                    ctx,
                    renderer,
                    item.Rest.SourceMesh,
                    item.Rest.AllTris,
                    objDisp,
                    exportAsBlendShape,
                    blendShapeName,
                    presetIndex,
                    clonedMeshCache,
                    boundsCache,
                    results);
            }
        }

        // Solves the garments from the inside out and leaves the displacement in each PreparedTarget.
        private static void SolveLayers(List<PreparedTarget> prepared, IReadOnlyList<BodySurfaceBvh> bodyBvhs, BodyClothSettings settings)
        {
            var innerLayers = new List<StackedLayerBvh>(prepared.Count);
            var interlocked = new List<(PreparedTarget garment, int[] welds)>(prepared.Count);
            float pad = settings.dCap + 0.12f;
            Vector3 padVec = new Vector3(pad, pad, pad);

            for (int layerIdx = 0; layerIdx < prepared.Count; layerIdx++)
            {
                PreparedTarget item = prepared[layerIdx];

                // The order holds for whole garments. The bow of a shirt can still lie on top of the sweater over that shirt:
                // it does not push the sweater, the sweater pushes it.
                innerLayers.Clear();
                interlocked.Clear();
                for (int i = 0; i < layerIdx; i++)
                {
                    PreparedTarget inner = prepared[i];
                    if (inner.SolvedBvh == null
                        || !BodySurfaceBvh.AabbOverlaps(item.PostMin - padVec, item.PostMax + padVec, inner.SolvedBvh.RootMin, inner.SolvedBvh.RootMax))
                        continue;
                    int[] over = WeldsOver(inner.Rest, item.Rest, settings.dCap);
                    innerLayers.Add(new StackedLayerBvh(
                        inner.Rest.LayerBvh, inner.SolvedBvh, VertexMask(inner.Rest.Graph, over), LayerHits(item.Rest, inner.Rest, over.Length == 0)));
                    if (over.Length > 0) interlocked.Add((inner, over));
                }

                FindContacts(item, bodyBvhs, innerLayers, settings);
                item.Solved = SolveClothLayer(item, settings);

                if (!item.CanStack) continue;
                bool coversLater = OverlapsLaterLayer(prepared, layerIdx, padVec);
                if (interlocked.Count == 0 && !coversLater) continue;

                BodySurfaceBvh solvedBvh = BuildSolvedBvh(item);
                if (solvedBvh.TriangleCount == 0 || item.Rest.LayerBvh.TriangleCount == 0) continue;
                if (coversLater) item.SolvedBvh = solvedBvh;

                for (int i = 0; i < interlocked.Count; i++)
                {
                    (PreparedTarget inner, int[] over) = interlocked[i];
                    var layer = new StackedLayerBvh(item.Rest.LayerBvh, solvedBvh, null, LayerHits(inner.Rest, item.Rest, true));
                    bool moved = false;
                    for (int round = 0; round < MaxLayerRounds && AddContactsOver(inner, over, in layer, settings); round++)
                    {
                        inner.Solved = SolveClothLayer(inner, settings);
                        moved = true;
                    }
                    if (moved) inner.SolvedBvh = BuildSolvedBvh(inner);
                }
            }
        }

        // all: no part of the layer is ignored.
        private static LayerRestHit[] LayerHits(RestTarget upper, RestTarget layer, bool all)
        {
            if (!upper.ManyPoses) return null;
            if (!upper.LayerHits.TryGetValue((layer, all), out LayerRestHit[] hits))
                upper.LayerHits.Add((layer, all), hits = new LayerRestHit[upper.Graph.WeldCount]);
            return hits;
        }

        private static bool[] VertexMask(BodyClothGraph graph, int[] welds)
        {
            if (welds.Length == 0) return null;
            var mask = new bool[graph.VertToWeld.Length];
            for (int i = 0; i < welds.Length; i++)
            {
                foreach (int v in graph.WeldToVerts[welds[i]]) mask[v] = true;
            }
            return mask;
        }

        private static BodySurfaceBvh BuildSolvedBvh(PreparedTarget item)
        {
            var solvedWorldPos = new Vector3[item.Solved.Length];
            for (int v = 0; v < solvedWorldPos.Length; v++) solvedWorldPos[v] = item.PostWorldPos[v] + item.Solved[v];
            BodySurfaceBvh bvh = BodySurfaceBvh.BuildFromWorldSurface(solvedWorldPos, item.Rest.NonCollapsedTris);
            if (bvh.TriangleCount > 0) bvh.AttachRestSurface(item.Rest.RestWorldPos);
            return bvh;
        }

        private static bool OverlapsLaterLayer(List<PreparedTarget> prepared, int layerIdx, Vector3 pad)
        {
            PreparedTarget item = prepared[layerIdx];
            ComputeAabb(item.PostWorldPos, item.Solved, out Vector3 min, out Vector3 max);
            for (int j = layerIdx + 1; j < prepared.Count; j++)
            {
                if (BodySurfaceBvh.AabbOverlaps(min - pad, max + pad, prepared[j].PostMin, prepared[j].PostMax)) return true;
            }
            return false;
        }

        // Welds of a garment that lay on top of another one before the change, although the garment as a whole goes under it.
        // A shirt between the lining and the front of a jacket has a part of the jacket below it too, but stays inside.
        private static int[] WeldsOver(RestTarget upper, RestTarget lower, float dCap)
        {
            if (upper.WeldsOver.TryGetValue(lower, out int[] known)) return known;

            BodyClothGraph graph = upper.Graph;
            BodySurfaceBvh bvh = lower.LayerBvh;
            var over = new bool[graph.WeldCount];
            if (bvh.TriangleCount > 0)
            {
                float reach = LayerReach(dCap);
                Parallel.ForEach(Partitioner.Create(0, graph.WeldCount, Math.Max(512, graph.WeldCount / (Environment.ProcessorCount * 2))), range =>
                {
                    var stack = new int[64];
                    for (int w = range.Item1; w < range.Item2; w++)
                    {
                        int v = graph.WeldToVerts[w][0];
                        if (!upper.OrigBodyAnchor[v].IsValid || upper.OrigClearance[v] <= 0f) continue;
                        float maxDist = Mathf.Min(reach, upper.OrigClearance[v]);
                        Vector3 p = upper.RestWorldPos[v];
                        Vector3 up = upper.OrigBodyAnchor[v].Normal;
                        over[w] = bvh.QueryBelow(p, up, maxDist * maxDist, null, out float dist, out _, out _, stack)
                            && dist > MinLayerGap
                            && !bvh.Covers(p, up, reach, stack);
                    }
                });
            }

            var welds = new List<int>();
            for (int w = 0; w < over.Length; w++) if (over[w]) welds.Add(w);
            known = welds.ToArray();
            upper.WeldsOver.Add(lower, known);
            return known;
        }

        // Looks for welds that are still too low above the outer garment and raises what the solver asks of them.
        private static bool AddContactsOver(PreparedTarget upper, int[] over, in StackedLayerBvh layer, BodyClothSettings settings)
        {
            var stack = new int[64];
            bool changed = false;
            RestTarget rest = upper.Rest;
            for (int i = 0; i < over.Length; i++)
            {
                int w = over[i];
                int v = rest.Graph.WeldToVerts[w][0];
                Vector3 u = upper.Solved[v];
                float missing = LayerContactTolerance;
                if (!EvaluateLayerContact(
                    w, in layer, rest.WeldOrigDist[w], in rest.OrigBodyAnchor[v], rest.WeldRestPos[w], upper.WeldPostPos[w] + u,
                    in rest.PreBlendedMats[v], in upper.PostBlendedMats[v], settings.epsilonMin, settings.dCap,
                    ContactQueryDistSq(settings.dCap), stack, ref missing, out Vector3 normal))
                    continue;
                upper.ContactNormal[w] = normal;
                upper.ContactGap[w] = missing + Vector3.Dot(u, normal);
                upper.Violations++;
                changed = true;
            }
            return changed;
        }

        private static float LayerReach(float dCap) => Mathf.Max(dCap * 1.5f, 0.035f);

        private static float ContactQueryDistSq(float dCap)
        {
            float dist = Mathf.Max(0.12f, dCap * 3.0f);
            return dist * dist;
        }

        private static void ComputeAabb(Vector3[] points, Vector3[] offsets, out Vector3 min, out Vector3 max)
        {
            min = max = points.Length > 0 ? points[0] + offsets[0] : Vector3.zero;
            for (int i = 1; i < points.Length; i++)
            {
                Vector3 p = points[i] + offsets[i];
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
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
            BodySurfaceAnchor[] origBodyAnchor,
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
                    bool hit = restBodyBvh.QueryClosest(p, cutoffSq, out float d, out Vector3 n, out Vector3 q, stack);
                    origClearance[v] = hit ? d : openHoleFallback;
                    if (hit) origBodyAnchor[v] = new BodySurfaceAnchor(q, n, d);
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
                        bool hit = restBodyBvh.QueryClosest(p, cutoffSq, out float d, out Vector3 n, out Vector3 q, stack);
                        origClearance[v] = hit ? d : openHoleFallback;
                        if (hit) origBodyAnchor[v] = new BodySurfaceAnchor(q, n, d);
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

        private static void AggregateRestWelds(RestTarget rest)
        {
            int[][] weldToVerts = rest.Graph.WeldToVerts;
            var origDist = new float[weldToVerts.Length];
            var restPos = new Vector3[weldToVerts.Length];
            for (int w = 0; w < weldToVerts.Length; w++)
            {
                int[] members = weldToVerts[w];
                float min = rest.OrigClearance[members[0]];
                for (int m = 1; m < members.Length; m++) min = Mathf.Min(min, rest.OrigClearance[members[m]]);
                origDist[w] = min;
                restPos[w] = rest.RestWorldPos[members[0]];
            }
            rest.WeldOrigDist = origDist;
            rest.WeldRestPos = restPos;
        }

        private static void FindContacts(
            PreparedTarget item,
            IReadOnlyList<BodySurfaceBvh> bodyBvhs,
            IReadOnlyList<StackedLayerBvh> stackedLayers,
            BodyClothSettings settings)
        {
            BodyClothGraph graph = item.Rest.Graph;
            Vector3[] postWorldPos = item.PostWorldPos;
            int wc = graph.WeldCount;

            if (item.Rest.WeldRestPos == null) AggregateRestWelds(item.Rest);
            float[] weldOrigDist = item.Rest.WeldOrigDist;
            Vector3[] weldRestPos = item.Rest.WeldRestPos;
            var weldPostPos = new Vector3[wc];
            for (int w = 0; w < wc; w++) weldPostPos[w] = postWorldPos[graph.WeldToVerts[w][0]];

            var weldNormal = new Vector3[wc];
            var signedGap = new float[wc];
            int initialViolations = 0;

            float epsMin = settings.epsilonMin;
            float dCap = settings.dCap;
            float queryMaxDistSq = ContactQueryDistSq(dCap);

            if (wc < BvhParallelThreshold)
            {
                var stack = new int[64];
                for (int w = 0; w < wc; w++)
                {
                    int repVert = graph.WeldToVerts[w][0];
                    if (EvaluateWeldedClearanceAt(
                        w, repVert, bodyBvhs, stackedLayers, weldOrigDist, item.Rest.OrigBodyAnchor, weldRestPos, weldPostPos,
                        item.Rest.PreBlendedMats, item.PostBlendedMats,
                        epsMin, dCap, queryMaxDistSq, stack,
                        weldNormal, signedGap))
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
                            w, repVert, bodyBvhs, stackedLayers, weldOrigDist, item.Rest.OrigBodyAnchor, weldRestPos, weldPostPos,
                            item.Rest.PreBlendedMats, item.PostBlendedMats,
                            epsMin, dCap, queryMaxDistSq, stack,
                            weldNormal, signedGap))
                        {
                            localViolations++;
                        }
                    }
                    if (localViolations > 0) Interlocked.Add(ref initialViolations, localViolations);
                });
            }

            item.WeldPostPos = weldPostPos;
            item.ContactNormal = weldNormal;
            item.ContactGap = signedGap;
            item.Violations = initialViolations;
        }

        private static Vector3[] SolveClothLayer(
            PreparedTarget item,
            BodyClothSettings settings)
        {
            item.UsedFallback = false;
            item.Warning = null;
            item.ActiveSetIterations = 0;
            item.PcgIterations = 0;

            BodyClothGraph graph = item.Rest.Graph;
            int vc = item.Rest.RestPos.Length;
            int wc = graph.WeldCount;
            float[] weldOrigDist = item.Rest.WeldOrigDist;
            Vector3[] weldRestPos = item.Rest.WeldRestPos;
            Vector3[] weldPostPos = item.WeldPostPos;
            Vector3[] weldNormal = item.ContactNormal;
            float[] signedGap = item.ContactGap;

            var outWorldDisp = new Vector3[vc];
            if (item.Violations == 0)
                return outWorldDisp;

            // Precompute welded edge stiffness row sums for SPD system & Jacobi preconditioner.
            float wLap = Mathf.Max(0.01f, settings.laplacianStiffness);
            var lapWeights = new float[graph.AdjEdgeWeights.Length];
            for (int e = 0; e < lapWeights.Length; e++) lapWeights[e] = wLap * graph.AdjEdgeWeights[e];
            var rowEdgeSum = new float[wc];
            for (int w = 0; w < wc; w++)
            {
                int start = graph.AdjOffsets[w];
                int end = graph.AdjOffsets[w + 1];
                float s = 0f;
                for (int e = start; e < end; e++) s += graph.AdjEdgeWeights[e];
                rowEdgeSum[w] = s;
            }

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
                    if (weldNormal[w] != Vector3.zero)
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

                item.ActiveSetIterations++;
                if (!SolvePcgSystem(
                    graph, lapWeights, wContact, wTan, alphaDiag, active, weldNormal, b, u, r, z, p, q, ref item.PcgIterations))
                {
                    pcgFailed = true;
                    break;
                }
            }

            if (pcgFailed || HasInvalidVectors(u))
            {
                item.UsedFallback = true;
                item.Warning = "PCG solver did not converge cleanly; fell back to damped normal-only push.";
                ComputeSafeNormalFallback(graph, signedGap, weldNormal, settings.laplacianStiffness, u);
                BodyClothGuard.ApplyDisplacementSlopeGuard(graph, item.Rest.AllTris, weldPostPos, signedGap, weldNormal, settings.maxEdgeStrain, u);
            }
            else
            {
                // Enforce exact normal lower bound on penetrating vertices.
                for (int w = 0; w < wc; w++)
                {
                    if (graph.IsWeldRigid[w]) continue;
                    float need = signedGap[w] - Vector3.Dot(u[w], weldNormal[w]);
                    if (need > 0f) u[w] += weldNormal[w] * need;
                }

                BodyClothGuard.KeepInOnePiece(graph, item.Rest.AllTris, weldRestPos, weldPostPos, weldOrigDist, signedGap, weldNormal, settings, u);

                if (HasInvalidVectors(u))
                {
                    item.UsedFallback = true;
                    item.Warning = "Post-solve guard detected invalid displacement; fell back to safe normal push.";
                    ComputeSafeNormalFallback(graph, signedGap, weldNormal, settings.laplacianStiffness, u);
                    BodyClothGuard.ApplyDisplacementSlopeGuard(graph, item.Rest.AllTris, weldPostPos, signedGap, weldNormal, settings.maxEdgeStrain, u);
                }
            }

            // Vertices without a contact move with the cloth around them.
            for (int v = 0; v < vc; v++) outWorldDisp[v] = u[graph.VertToWeld[v]];
            return outWorldDisp;
        }

        private static bool EvaluateWeldedClearanceAt(
            int w,
            int repVert,
            IReadOnlyList<BodySurfaceBvh> bodyBvhs,
            IReadOnlyList<StackedLayerBvh> stackedLayers,
            float[] weldOrigDist,
            BodySurfaceAnchor[] origBodyAnchor,
            Vector3[] weldRestPos,
            Vector3[] weldPostPos,
            Matrix4x4[] preBlendedMats,
            Matrix4x4[] postBlendedMats,
            float epsMin,
            float dCap,
            float queryMaxDistSq,
            int[] stack,
            Vector3[] weldNormal,
            float[] signedGap)
        {
            // No contact: a zero normal keeps this vertex out of every later step.
            weldNormal[w] = Vector3.zero;
            signedGap[w] = 0f;

            // Cloth that already sat slightly in the skin may stay there, but not sink deeper than it was.
            float dOrigBody = weldOrigDist[w];
            if (dOrigBody < -BodyClothGuard.MaxKeptDepth) return false;

            float bestGap = float.NegativeInfinity;
            Vector3 bestNormal = Vector3.zero;

            // Step A: Body reference BVHs compared strictly against rest clearance to body.
            // Only the skin this vertex lay over counts: with thicker thighs the nearest surface can be the other leg.
            bool hasBodyAnchor = origBodyAnchor[repVert].IsValid;
            float bodyReach = Mathf.Max(0.06f, dCap * 2.3f);    // a contact farther away than this asks for nothing
            if (hasBodyAnchor && BodySurfaceBvh.QueryMultiBvhNear(
                bodyBvhs, weldPostPos[w], Mathf.Min(queryMaxDistSq, bodyReach * bodyReach), in origBodyAnchor[repVert],
                out float dNewB, out Vector3 nOutB, out Vector3 qPostB, stack))
            {
                float nScaleB = ComputeShrinkScaleAlongNormal(in preBlendedMats[repVert], in postBlendedMats[repVert], nOutB);
                float effEpsB = epsMin * nScaleB;
                float effCapB = dCap * nScaleB;
                float dPreserveB = dOrigBody > 0f ? Mathf.Min(dOrigBody * nScaleB, effCapB) : dOrigBody;
                float gapB = ContactGap(dNewB, dPreserveB, effEpsB, 1e-5f);
                // Guard against open-rim false-inside hits and teleported / animated BoneProxy props.
                float maxFalseInsideDepth = Mathf.Max(0.055f * nScaleB, effCapB * 2.2f);
                float distantRestThresh = Mathf.Max(0.08f, dCap * 3.0f);
                if (!ExceedsSurfaceShift(gapB, in origBodyAnchor[repVert], qPostB, weldRestPos[w], weldPostPos[w], in preBlendedMats[repVert], in postBlendedMats[repVert])
                    && !(dNewB < -maxFalseInsideDepth || gapB > Mathf.Max(0.08f * nScaleB, effCapB * 3.0f) || (dOrigBody > distantRestThresh && gapB > 0f)))
                {
                    bestGap = gapB;
                    bestNormal = nOutB;

                    // Skin on the other side can come closer, like a breast that grows into the fold below it. Step away from
                    // it only as far as there is room above the own skin; two legs that overlap leave none.
                    if (gapB < 0f && dOrigBody > 0f
                        && BodySurfaceBvh.QueryMultiBvh(bodyBvhs, weldPostPos[w], dNewB * dNewB, out float dOther, out Vector3 nOther, out _, stack)
                        && dOther < 0f && dOther > -maxFalseInsideDepth)
                    {
                        float gapOther = Mathf.Min(dPreserveB, effEpsB) - dOther;
                        float opposing = -Vector3.Dot(nOther, nOutB);
                        if (opposing > 0f) gapOther = Mathf.Min(gapOther, -gapB / opposing);
                        if (gapOther > 1e-5f)
                        {
                            bestGap = gapOther;
                            bestNormal = nOther;
                        }
                    }
                }
            }

            // Step B: Stacked inner cloth layers compared strictly against each layer's own rest BVH.
            if (dOrigBody > 0f && stackedLayers != null && stackedLayers.Count > 0)
            {
                for (int i = 0; i < stackedLayers.Count; i++)
                {
                    StackedLayerBvh layer = stackedLayers[i];
                    if (EvaluateLayerContact(
                        w, in layer, dOrigBody, in origBodyAnchor[repVert], weldRestPos[w], weldPostPos[w], in preBlendedMats[repVert], in postBlendedMats[repVert],
                        epsMin, dCap, queryMaxDistSq, stack, ref bestGap, out Vector3 normalL))
                        bestNormal = normalL;
                }
            }

            if (float.IsNegativeInfinity(bestGap)) return false;
            weldNormal[w] = bestNormal;
            signedGap[w] = bestGap;
            return bestGap > 1e-6f;
        }

        // Contact with the part of a layer that lay under this vertex. Returns whether it asks for more than bestGap.
        private static bool EvaluateLayerContact(
            int w,
            in StackedLayerBvh layer,
            float dOrigBody,
            in BodySurfaceAnchor bodyAnchor,
            Vector3 pRest,
            Vector3 pPost,
            in Matrix4x4 preMat,
            in Matrix4x4 postMat,
            float epsMin,
            float dCap,
            float queryMaxDistSq,
            int[] stack,
            ref float bestGap,
            out Vector3 normal)
        {
            normal = Vector3.zero;

            // Only look as far as a hit can still pass the checks below.
            float postReach = LayerReach(dCap) + epsMin + Mathf.Max(0f, float.IsNegativeInfinity(bestGap) ? float.PositiveInfinity : -bestGap);
            float postQueryMaxDistSq = Mathf.Min(queryMaxDistSq, postReach * postReach);
            if (BodySurfaceBvh.AabbDistSq(pPost, layer.PostBvh.RootMin, layer.PostBvh.RootMax) >= postQueryMaxDistSq)
                return false;

            // The layer is not below this vertex when the skin is closer: the hit is on its hem, off to the side.
            float restReach = bodyAnchor.IsValid ? dOrigBody + 0.002f : float.PositiveInfinity;
            float restQueryMaxDistSq = Mathf.Min(Mathf.Max(queryMaxDistSq, 0.04f), restReach * restReach);
            LayerRestHit rest = layer.RestHits != null ? layer.RestHits[w] : default;
            if (!rest.Known)
            {
                rest.Known = true;
                rest.Hit = layer.RestBvh.QueryBelow(
                    pRest, bodyAnchor.Normal, restQueryMaxDistSq, layer.IgnoredVerts, out rest.Dist, out rest.Normal, out rest.Point, stack);
                if (layer.RestHits != null) layer.RestHits[w] = rest;
            }
            float dOrigL = rest.Dist;
            if (!rest.Hit || dOrigL <= MinLayerGap) return false;

            // Only the part of the layer this vertex lay over counts: no back faces, no jumps across folds.
            var anchorL = new BodySurfaceAnchor(rest.Point, rest.Normal, dOrigL);
            if (!layer.PostBvh.QueryClosestUnder(
                pPost, postQueryMaxDistSq, in anchorL, pRest, layer.IgnoredVerts, out float dNewL, out Vector3 nPostL, out Vector3 qPostL, stack))
                return false;

            float nScaleL = ComputeShrinkScaleAlongNormal(in preMat, in postMat, nPostL);
            float effCapL = dCap * nScaleL;
            if (dNewL < -Mathf.Max(0.035f * nScaleL, effCapL * 1.5f)) return false;

            float gapL = ContactGap(dNewL, Mathf.Min(dOrigL * nScaleL, effCapL), epsMin * nScaleL, 1e-4f);
            if (gapL <= bestGap
                || gapL > Mathf.Max(0.05f * nScaleL, effCapL * 2.0f)
                || ExceedsSurfaceShift(gapL, in anchorL, qPostL, pRest, pPost, in preMat, in postMat))
                return false;

            bestGap = gapL;
            normal = nPostL;
            return true;
        }

        // How far the vertex has to move along the surface normal. Positive: the clearance it had shrank and is given back.
        // Negative: it still has room, and may be dragged towards the surface by this much before it would sink in.
        private static float ContactGap(float dNew, float dPreserve, float eps, float tolerance)
        {
            if (dNew >= dPreserve - tolerance) return Mathf.Min(0f, Mathf.Min(dPreserve, eps) - dNew);
            if (dPreserve <= 0f) return dPreserve - dNew;
            float lossFrac = Mathf.Clamp01((dPreserve - dNew) / Mathf.Max(dPreserve, 1e-4f));
            return Mathf.Lerp(dPreserve, Mathf.Max(eps, dPreserve), lossFrac) - dNew;
        }

        // Clearance cannot shrink by more than the surface moved relative to the vertex. A larger gap comes from a hit whose
        // inside / outside sign cannot be trusted, such as at the open end of an arm or on the rim of an open cloth shell.
        private static bool ExceedsSurfaceShift(
            float gap, in BodySurfaceAnchor anchor, Vector3 postPoint, Vector3 restPos, Vector3 postPos,
            in Matrix4x4 preMat, in Matrix4x4 postMat)
        {
            if (gap <= 0.002f || !anchor.IsValid) return false;
            Vector3 toAnchor = postMat.MultiplyVector(InvertAffineVector(in preMat, anchor.Point - restPos));
            float allowed = (gap - 0.002f) / 1.25f;
            return (postPoint - (postPos + toAnchor)).sqrMagnitude < allowed * allowed;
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
            float[] lapWeights,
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
            int[] offsets = graph.AdjOffsets;
            int[] neighbors = graph.AdjNeighbors;

            // Compute initial residual r = b - H * u, preconditioned z = M^-1 * r.
            double bb = 0.0;
            double rz = 0.0;

            if (wc < PcgParallelThreshold)
            {
                for (int w = 0; w < wc; w++)
                {
                    Vector3 hu = ComputeRowMatVec(offsets, neighbors, lapWeights, wContact, wTan, alphaDiag, active, weldNormal, u, w);
                    Vector3 rw = b[w] - hu;
                    r[w] = rw;
                    ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], in weldNormal[w], in rw, out Vector3 zw);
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
                        Vector3 hu = ComputeRowMatVec(offsets, neighbors, lapWeights, wContact, wTan, alphaDiag, active, weldNormal, u, w);
                        Vector3 rw = b[w] - hu;
                        r[w] = rw;
                        ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], in weldNormal[w], in rw, out Vector3 zw);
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
                        Vector3 qv = ComputeRowMatVec(offsets, neighbors, lapWeights, wContact, wTan, alphaDiag, active, weldNormal, p, w);
                        q[w] = qv;
                        pq += Dot(in p[w], in qv);
                    }
                }
                else
                {
                    Parallel.ForEach(pcgPart, range =>
                    {
                        double localPq = 0.0;
                        for (int w = range.Item1; w < range.Item2; w++)
                        {
                            Vector3 qv = ComputeRowMatVec(offsets, neighbors, lapWeights, wContact, wTan, alphaDiag, active, weldNormal, p, w);
                            q[w] = qv;
                            localPq += Dot(in p[w], in qv);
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
                        AdvanceRow(alpha, in p[w], in q[w], ref u[w], ref r[w]);
                        ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], in weldNormal[w], in r[w], out z[w]);
                        rr += Dot(in r[w], in r[w]);
                        rzNext += Dot(in r[w], in z[w]);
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
                            AdvanceRow(alpha, in p[w], in q[w], ref u[w], ref r[w]);
                            ApplyShermanMorrisonPrecond(alphaDiag[w], wContact, wTan, active[w], in weldNormal[w], in r[w], out z[w]);
                            localRr += Dot(in r[w], in r[w]);
                            localRz += Dot(in r[w], in z[w]);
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
                        NextDirection(in z[w], beta, ref p[w]);
                }
                else
                {
                    Parallel.ForEach(pcgPart, range =>
                    {
                        for (int w = range.Item1; w < range.Item2; w++)
                            NextDirection(in z[w], beta, ref p[w]);
                    });
                }
            }

            return true;
        }

        private static Vector3 ComputeRowMatVec(
            int[] offsets,
            int[] neighbors,
            float[] lapWeights,
            float wContact,
            float wTan,
            float[] alphaDiag,
            bool[] active,
            Vector3[] weldNormal,
            Vector3[] vec,
            int w)
        {
            // Written out per axis: this is the innermost loop of the build, and Mono does not inline the vector operators.
            ref readonly Vector3 v = ref vec[w];
            float diag = alphaDiag[w];
            float x = v.x * diag, y = v.y * diag, z = v.z * diag;
            int end = offsets[w + 1];
            for (int e = offsets[w]; e < end; e++)
            {
                ref readonly Vector3 n = ref vec[neighbors[e]];
                float weight = lapWeights[e];
                x -= n.x * weight;
                y -= n.y * weight;
                z -= n.z * weight;
            }
            if (active[w])
            {
                Vector3 n = weldNormal[w];
                float along = (wContact - wTan) * (n.x * v.x + n.y * v.y + n.z * v.z);
                x += v.x * wTan + n.x * along;
                y += v.y * wTan + n.y * along;
                z += v.z * wTan + n.z * along;
            }
            return new Vector3(x, y, z);
        }

        // Per axis like ComputeRowMatVec. The casts round where the vector operators do, so the result stays the same to the bit.
        private static float Dot(in Vector3 a, in Vector3 b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        private static void AdvanceRow(float alpha, in Vector3 p, in Vector3 q, ref Vector3 u, ref Vector3 r)
        {
            u.x += (float)(p.x * alpha);
            u.y += (float)(p.y * alpha);
            u.z += (float)(p.z * alpha);
            r.x -= (float)(q.x * alpha);
            r.y -= (float)(q.y * alpha);
            r.z -= (float)(q.z * alpha);
        }

        private static void NextDirection(in Vector3 z, float beta, ref Vector3 p)
        {
            p.x = z.x + (float)(p.x * beta);
            p.y = z.y + (float)(p.y * beta);
            p.z = z.z + (float)(p.z * beta);
        }

        private static void ApplyShermanMorrisonPrecond(
            float alpha,
            float wContact,
            float wTan,
            bool isActive,
            in Vector3 n,
            in Vector3 r,
            out Vector3 z)
        {
            float x = r.x, y = r.y, zz = r.z;
            float alphaEff = Mathf.Max(1e-8f, isActive ? alpha + wTan : alpha);
            if (isActive)
            {
                float wNormal = wContact - wTan;
                float along = (float)(wNormal / (alphaEff + wNormal)) * Dot(in n, in r);
                x -= (float)(n.x * along);
                y -= (float)(n.y * along);
                zz -= (float)(n.z * along);
            }
            float inv = 1f / alphaEff;
            z.x = x * inv;
            z.y = y * inv;
            z.z = zz * inv;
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
            float[] signedGap,
            Vector3[] weldNormal,
            float lapStiff,
            Vector3[] u)
        {
            int wc = graph.WeldCount;
            for (int w = 0; w < wc; w++)
                u[w] = weldNormal[w] * Mathf.Clamp(signedGap[w], 0f, 0.10f);

            var next = new Vector3[wc];
            float alpha = Mathf.Clamp(lapStiff * 0.5f, 0.1f, 0.6f);
            for (int it = 0; it < 3; it++)
            {
                for (int w = 0; w < wc; w++)
                {
                    int start = graph.AdjOffsets[w];
                    int end = graph.AdjOffsets[w + 1];
                    Vector3 sum = Vector3.zero;
                    float wSum = 0f;
                    for (int e = start; e < end; e++)
                    {
                        float ew = graph.AdjSmoothWeights[e];
                        sum += u[graph.AdjNeighbors[e]] * ew;
                        wSum += ew;
                    }
                    Vector3 val = wSum > 1e-8f ? Vector3.Lerp(u[w], sum / wSum, alpha) : u[w];
                    float need = signedGap[w] - Vector3.Dot(val, weldNormal[w]);
                    if (need > 0f) val += weldNormal[w] * need;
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
