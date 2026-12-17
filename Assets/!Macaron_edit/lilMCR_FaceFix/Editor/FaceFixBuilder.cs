using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.FaceFix
{
    internal sealed class FaceFixBuildResult
    {
        public Mesh mesh;
        public readonly List<int> weightsToZero = new List<int>();
        public int repairedTargetCount;
        public int appliedModifierCount;
        public readonly List<string> warnings = new List<string>();

        public void Destroy()
        {
            if (mesh != null) Object.DestroyImmediate(mesh);
            mesh = null;
        }
    }

    /// <summary>
    /// Rebuilds the face mesh with exact multi-frame BlendShape sampling, per-vertex topological
    /// soft-masked compensation, coordinate-invariant spherical eyeball guard, optional BakeBase,
    /// and optional permanent disk bake.
    /// </summary>
    internal static class FaceFixBuilder
    {
        public static FaceFixBuildResult Build(SkinnedMeshRenderer smr, MacaronFaceFix comp, FaceFixAnalysis analysis, Mesh sourceMeshOverride = null)
        {
            var result = new FaceFixBuildResult();
            if (smr == null || comp == null || analysis == null || analysis.mesh == null) return result;

            Mesh src = sourceMeshOverride != null ? sourceMeshOverride : analysis.mesh;
            int vCount = src.vertexCount;
            if (vCount == 0 || vCount != analysis.vertexCount) return result;

            var modEyeV = new Vector3[vCount];
            var modEyeN = new Vector3[vCount];
            var modEyeT = new Vector3[vCount];
            var modMouthV = new Vector3[vCount];
            var modMouthN = new Vector3[vCount];
            var modMouthT = new Vector3[vCount];
            Vector3[] modTriturboEyeV = null, modTriturboEyeN = null, modTriturboEyeT = null;
            Vector3[] modTriturboMouthV = null, modTriturboMouthN = null, modTriturboMouthT = null;
            var bakeAllV = new Vector3[vCount];
            var bakeAllN = new Vector3[vCount];
            var bakeAllT = new Vector3[vCount];
            var allSceneDispV = new Vector3[vCount];
            Vector3[] triturboSceneDispV = null;
            var rawEyeModMag = new float[vCount];
            var sceneFrozenVert = new bool[vCount];

            var tmpVA = new Vector3[vCount];
            var tmpNA = new Vector3[vCount];
            var tmpTA = new Vector3[vCount];
            var tmpVB = new Vector3[vCount];
            var tmpNB = new Vector3[vCount];
            var tmpTB = new Vector3[vCount];

            int smrShapeCount = smr.sharedMesh != null ? smr.sharedMesh.blendShapeCount : 0;
            int sceneLimit = Mathf.Min(src.blendShapeCount, smrShapeCount);
            var sampledSceneShapes = new bool[src.blendShapeCount];

            float lpm = analysis.localUnitsPerMeter;
            Vector3 headForward = analysis.headForward;
            float toggleMinFwd = 0.010f * lpm;
            float hideMoveSq = (5e-4f * lpm) * (5e-4f * lpm);
            float eyeMinMoveSq = (1e-4f * lpm) * (1e-4f * lpm);
            float sockRadL = analysis.hasEyeCenters ? 2.0f * Mathf.Max(0.005f * lpm, analysis.leftEyeRadius) : 0f;
            float sockRadR = analysis.hasEyeCenters ? 2.0f * Mathf.Max(0.005f * lpm, analysis.rightEyeRadius) : 0f;
            float sockSqL = sockRadL * sockRadL;
            float sockSqR = sockRadR * sockRadR;
            Vector3 headRight = analysis.headRight;
            Vector3 headUp = analysis.headUp;
            Vector3 rawEyeL = analysis.cache.rawLeftEyeCenter;
            Vector3 rawEyeR = analysis.cache.rawRightEyeCenter;
            Vector3[] restVerts = analysis.restVerts;
            bool[] isEyeball = analysis.isEyeball;
            float[] eyelidMask = analysis.eyelidMask;
            List<int> frontCapL = null, frontCapR = null;
            if (analysis.hasEyeCenters && analysis.eyeballVertexCount > 0)
                BuildRestFrontEyeCaps(analysis, out frontCapL, out frontCapR);

            bool hasNormalMods = false;
            bool hasNormalEyeMods = false;
            bool hasTriturboMods = false;
            bool hasTriturboEyeMods = false;
            Vector3 eyeScaleDeltaL = Vector3.zero, eyeScaleDeltaR = Vector3.zero;
            Vector3 tritEyeScaleDeltaL = Vector3.zero, tritEyeScaleDeltaR = Vector3.zero;
            for (int i = 0; i < analysis.modifiers.Count; i++)
            {
                ShapeEntryInfo m = analysis.modifiers[i];
                if (m.index < 0 || m.index >= src.blendShapeCount) continue;
                if (Mathf.Approximately(m.sceneWeight, 0f)) continue;

                int fc = src.GetBlendShapeFrameCount(m.index);
                if (fc <= 0) continue;

                if (m.isHideOrRetract && !m.modifierForced)
                {
                    SampleBlendShapeAtWeight(src, m.index, m.sceneWeight, tmpVA, tmpNA, tmpTA, tmpVB, tmpNB, tmpTB);
                    sampledSceneShapes[m.index] = true;
                    for (int v = 0; v < vCount; v++)
                    {
                        Vector3 dv = tmpVA[v];
                        allSceneDispV[v] += dv;
                        if (dv.sqrMagnitude > hideMoveSq) sceneFrozenVert[v] = true;
                    }
                    continue;
                }
                if (!m.effectiveModifier) continue;

                bool addEye = comp.fixEyes && (m.autoEyeModifier || m.modifierForced || (m.triturboNonFtOnly && m.autoEyeModifier));
                bool addMouth = comp.fixMouth && (m.autoMouthModifier || m.modifierForced || (m.triturboNonFtOnly && m.autoMouthModifier));
                if (!addEye && !addMouth) continue;

                SampleBlendShapeAtWeight(src, m.index, m.sceneWeight, tmpVA, tmpNA, tmpTA, tmpVB, tmpNB, tmpTB);
                sampledSceneShapes[m.index] = true;
                result.appliedModifierCount++;

                EyeAffine affL = default(EyeAffine), affR = default(EyeAffine);
                if (addEye && frontCapL != null && frontCapR != null)
                {
                    ComputeCompositeEyeAffine(m, restVerts, tmpVA, frontCapL, frontCapR, rawEyeL, rawEyeR,
                        headRight, headUp, headForward, lpm, toggleMinFwd, out affL, out affR);
                }

                Vector3[] dstEyeV, dstEyeN, dstEyeT;
                Vector3[] dstMouthV, dstMouthN, dstMouthT;
                bool accumulateBake;
                if (m.triturboNonFtOnly)
                {
                    hasTriturboMods = true;
                    if (triturboSceneDispV == null) triturboSceneDispV = new Vector3[vCount];
                    if (addEye)
                    {
                        hasTriturboEyeMods = true;
                        if (affL.valid && affL.hasScale) tritEyeScaleDeltaL += affL.scale - Vector3.one;
                        if (affR.valid && affR.hasScale) tritEyeScaleDeltaR += affR.scale - Vector3.one;
                        if (modTriturboEyeV == null)
                        {
                            modTriturboEyeV = new Vector3[vCount];
                            modTriturboEyeN = new Vector3[vCount];
                            modTriturboEyeT = new Vector3[vCount];
                        }
                    }
                    if (addMouth && modTriturboMouthV == null)
                    {
                        modTriturboMouthV = new Vector3[vCount];
                        modTriturboMouthN = new Vector3[vCount];
                        modTriturboMouthT = new Vector3[vCount];
                    }
                    dstEyeV = modTriturboEyeV; dstEyeN = modTriturboEyeN; dstEyeT = modTriturboEyeT;
                    dstMouthV = modTriturboMouthV; dstMouthN = modTriturboMouthN; dstMouthT = modTriturboMouthT;
                    accumulateBake = false;
                }
                else
                {
                    hasNormalMods = true;
                    if (addEye)
                    {
                        hasNormalEyeMods = true;
                        if (affL.valid && affL.hasScale) eyeScaleDeltaL += affL.scale - Vector3.one;
                        if (affR.valid && affR.hasScale) eyeScaleDeltaR += affR.scale - Vector3.one;
                    }
                    if (comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase) result.weightsToZero.Add(m.index);
                    dstEyeV = modEyeV; dstEyeN = modEyeN; dstEyeT = modEyeT;
                    dstMouthV = modMouthV; dstMouthN = modMouthN; dstMouthT = modMouthT;
                    accumulateBake = true;
                }

                bool decoupleEyeShift = addEye && (affL.valid || affR.valid);

                for (int v = 0; v < vCount; v++)
                {
                    Vector3 dv = tmpVA[v];
                    Vector3 dn = tmpNA[v];
                    Vector3 dt = tmpTA[v];
                    allSceneDispV[v] += dv;
                    if (m.triturboNonFtOnly) triturboSceneDispV[v] += dv;
                    if (accumulateBake) { bakeAllV[v] += dv; bakeAllN[v] += dn; bakeAllT[v] += dt; }

                    Vector3 eyeDv = dv;
                    bool appliedEyeShift = false;
                    if (addEye && decoupleEyeShift && !isEyeball[v] && dv.sqrMagnitude > eyeMinMoveSq)
                    {
                        Vector3 rv = restVerts[v];
                        float dL2 = Vector3.SqrMagnitude(rv - rawEyeL);
                        float dR2 = Vector3.SqrMagnitude(rv - rawEyeR);
                        bool isLeft = dL2 <= dR2;
                        EyeAffine aff = isLeft ? affL : affR;
                        if (aff.valid)
                        {
                            float distSq = isLeft ? dL2 : dR2;
                            if (aff.hasScale)
                            {
                                float affRad = 4.0f * Mathf.Max(0.012f * lpm, isLeft ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                                if (eyelidMask[v] > 0.02f || !analysis.hasEyeCenters || distSq <= affRad * affRad)
                                {
                                    Vector3 p = rv - (isLeft ? rawEyeL : rawEyeR);
                                    float pR = Vector3.Dot(p, headRight), pU = Vector3.Dot(p, headUp), pF = Vector3.Dot(p, headForward);
                                    float predR = (aff.scale.x - 1f) * pR + aff.trans.x;
                                    float predU = (aff.scale.y - 1f) * pU + aff.trans.y;
                                    float predF = (aff.scale.z - 1f) * pF + aff.trans.z;
                                    float dR = SubtractAffineAxis(Vector3.Dot(dv, headRight), predR);
                                    float dU = SubtractAffineAxis(Vector3.Dot(dv, headUp), predU);
                                    float dF = SubtractAffineAxis(Vector3.Dot(dv, headForward), predF);
                                    eyeDv = headRight * dR + headUp * dU + headForward * dF;
                                    appliedEyeShift = true;
                                }
                            }
                            else
                            {
                                bool inEyeRegion = eyelidMask[v] > 0.05f || !analysis.hasEyeCenters || (isLeft ? distSq <= sockSqL : distSq <= sockSqR);
                                if (inEyeRegion)
                                {
                                    eyeDv -= aff.shift;
                                    appliedEyeShift = true;
                                }
                                else
                                {
                                    float outerRad = 3.0f * Mathf.Max(0.005f * lpm, isLeft ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                                    if (distSq <= outerRad * outerRad)
                                    {
                                        float dR = SubtractAffineAxis(Vector3.Dot(dv, headRight), Vector3.Dot(aff.shift, headRight));
                                        float dU = SubtractAffineAxis(Vector3.Dot(dv, headUp), Vector3.Dot(aff.shift, headUp));
                                        float dF = SubtractAffineAxis(Vector3.Dot(dv, headForward), Vector3.Dot(aff.shift, headForward));
                                        eyeDv = headRight * dR + headUp * dU + headForward * dF;
                                        appliedEyeShift = true;
                                    }
                                }
                            }
                        }
                    }

                    // Per-vertex visibility-toggle guard: keep open/bake pose exact, never invert hidden/popped sub-meshes into targets.
                    if (IsVertexVisibilityToggle(appliedEyeShift ? eyeDv : dv, headForward, toggleMinFwd)) continue;

                    if (addEye)
                    {
                        rawEyeModMag[v] += dv.magnitude;
                        dstEyeV[v] += eyeDv; dstEyeN[v] += dn; dstEyeT[v] += dt;
                    }
                    if (addMouth)
                    {
                        dstMouthV[v] += dv; dstMouthN[v] += dn; dstMouthT[v] += dt;
                    }
                }
            }

            // Fast path: 0 active modifiers -> skip Mesh clone/rebuild completely
            if (!hasNormalMods && !hasTriturboMods) return result;

            for (int s = 0; s < sceneLimit; s++)
            {
                if (sampledSceneShapes[s]) continue;
                float w = smr.GetBlendShapeWeight(s);
                if (Mathf.Abs(w) <= 0.01f) continue;
                if (src.GetBlendShapeFrameCount(s) <= 0) continue;
                SampleBlendShapeAtWeight(src, s, w, tmpVA, tmpNA, tmpTA, tmpVB, tmpNB, tmpTB);
                for (int v = 0; v < vCount; v++) allSceneDispV[v] += tmpVA[v];
            }

            Mesh dst = Object.Instantiate(src);
            dst.name = src.name + "_FaceFix";
            dst.ClearBlendShapes();

            Vector3[] baseVerts = dst.vertices;
            Vector3[] baseNormals = dst.normals;
            Vector4[] baseTangents = dst.tangents;
            bool hasNormals = baseNormals != null && baseNormals.Length == vCount;
            bool hasTangents = baseTangents != null && baseTangents.Length == vCount;
            bool bakedBase = comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase;

            if (bakedBase)
            {
                for (int v = 0; v < vCount; v++)
                {
                    baseVerts[v] += bakeAllV[v];
                    if (hasNormals)
                    {
                        Vector3 n = baseNormals[v] + bakeAllN[v];
                        if (n.sqrMagnitude > 1e-8f) baseNormals[v] = n.normalized;
                    }
                    if (hasTangents)
                    {
                        Vector3 t = new Vector3(baseTangents[v].x, baseTangents[v].y, baseTangents[v].z) + bakeAllT[v];
                        if (t.sqrMagnitude > 1e-8f)
                        {
                            if (hasNormals) t = t - Vector3.Dot(t, baseNormals[v]) * baseNormals[v];
                            if (t.sqrMagnitude > 1e-8f)
                            {
                                t.Normalize();
                                baseTangents[v] = new Vector4(t.x, t.y, t.z, baseTangents[v].w);
                            }
                        }
                    }
                }
                dst.vertices = baseVerts;
                if (hasNormals) dst.normals = baseNormals;
                if (hasTangents) dst.tangents = baseTangents;
            }

            // Fit eyeball spheres at the actual deformed open pose (using all active scene keys, ignoring retracted highlights/pupils).
            EyeSpheres openEyes = new EyeSpheres
            {
                leftCenter = analysis.leftEyeCenter,
                rightCenter = analysis.rightEyeCenter,
                leftRadius = analysis.leftEyeRadius,
                rightRadius = analysis.rightEyeRadius,
            };
            if (analysis.hasEyeCenters && analysis.eyeballVertexCount > 0)
            {
                FaceFixAnalyzer.FitEyeSpheres(analysis.restVerts, allSceneDispV,
                    analysis.cache.rawLeftEyeCenter, analysis.cache.rawRightEyeCenter, analysis.isEyeball,
                    analysis.headRight, analysis.headUp, analysis.headForward, analysis.localUnitsPerMeter,
                    out openEyes.leftCenter, out openEyes.leftRadius, out openEyes.rightCenter, out openEyes.rightRadius);
            }

            MarkSceneCollapsedAndRetractedVerts(src, analysis, allSceneDispV, frontCapL, frontCapR, headForward, toggleMinFwd, sceneFrozenVert);
            for (int v = 0; v < vCount; v++)
            {
                if (!sceneFrozenVert[v]) continue;
                modEyeV[v] = Vector3.zero; modEyeN[v] = Vector3.zero; modEyeT[v] = Vector3.zero;
                modMouthV[v] = Vector3.zero; modMouthN[v] = Vector3.zero; modMouthT[v] = Vector3.zero;
                if (modTriturboEyeV != null) { modTriturboEyeV[v] = Vector3.zero; modTriturboEyeN[v] = Vector3.zero; modTriturboEyeT[v] = Vector3.zero; }
                if (modTriturboMouthV != null) { modTriturboMouthV[v] = Vector3.zero; modTriturboMouthN[v] = Vector3.zero; modTriturboMouthT[v] = Vector3.zero; }
                rawEyeModMag[v] = 0f;
            }

            Vector3[] ftSceneDispV = null;
            EyeSpheres ftOpenEyes = openEyes;
            bool ftEyesComputed = false;

            var targetByIndex = new Dictionary<int, ShapeEntryInfo>(analysis.targets.Count);
            for (int i = 0; i < analysis.targets.Count; i++)
            {
                ShapeEntryInfo t = analysis.targets[i];
                if (t.effectiveTarget) targetByIndex[t.index] = t;
            }

            var softMask = new float[vCount];
            var weldMaskA = new float[analysis.weldedCount];
            var weldMaskB = new float[analysis.weldedCount];
            var baseWeldMask = new float[analysis.weldedCount];
            var extRingDist = new int[analysis.weldedCount];
            var extQueue = new Queue<int>();

            int shapeCount = src.blendShapeCount;
            for (int s = 0; s < shapeCount; s++)
            {
                string sName = src.GetBlendShapeName(s);
                int fc = src.GetBlendShapeFrameCount(s);
                bool isTarget = targetByIndex.TryGetValue(s, out ShapeEntryInfo tInfo);

                if (!isTarget || fc == 0)
                {
                    for (int f = 0; f < fc; f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);
                        dst.AddBlendShapeFrame(sName, src.GetBlendShapeFrameWeight(s, f), tmpVA, tmpNA, tmpTA);
                    }
                    continue;
                }

                bool isFtTarget = tInfo.isStandardFtShape || tInfo.isNativeFtShape;
                bool applyTriturbo = hasTriturboMods && !isFtTarget;
                if ((!applyTriturbo && !hasNormalMods) || fc == 0)
                {
                    for (int f = 0; f < fc; f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);
                        dst.AddBlendShapeFrame(sName, src.GetBlendShapeFrameWeight(s, f), tmpVA, tmpNA, tmpTA);
                    }
                    continue;
                }

                bool useEye = comp.fixEyes && ((tInfo.side & TargetSide.Both) != 0 || tInfo.eyeConfidence >= TargetConfidence.Borderline || (tInfo.targetForced && !comp.fixMouth));
                bool useMouth = comp.fixMouth && ((tInfo.side & TargetSide.Mouth) != 0 || tInfo.mouthConfidence >= TargetConfidence.Borderline);
                if (!useEye && !useMouth)
                {
                    useEye = comp.fixEyes;
                    useMouth = comp.fixMouth;
                }

                src.GetBlendShapeFrameVertices(s, fc - 1, tmpVB, tmpNB, tmpTB);
                float maxTargetMag = 0f;
                for (int v = 0; v < vCount; v++)
                {
                    if (useEye && analysis.isEyeball[v]) continue;
                    float m = tmpVB[v].magnitude;
                    if (m > maxTargetMag) maxTargetMag = m;
                }

                if (maxTargetMag <= 1e-6f * analysis.localUnitsPerMeter)
                {
                    for (int f = 0; f < fc; f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);
                        dst.AddBlendShapeFrame(sName, src.GetBlendShapeFrameWeight(s, f), tmpVA, tmpNA, tmpTA);
                    }
                    continue;
                }

                bool hasActiveEyeMod = hasNormalEyeMods || (applyTriturbo && hasTriturboEyeMods);
                Vector3[] activeTritEyeV = applyTriturbo ? modTriturboEyeV : null;
                Vector3[] activeTritMouthV = applyTriturbo ? modTriturboMouthV : null;
                BuildPerVertexSoftMask(tmpVB, maxTargetMag, comp, analysis, useEye, useMouth, tInfo,
                    hasActiveEyeMod, modEyeV, activeTritEyeV, modMouthV, activeTritMouthV,
                    rawEyeModMag, sceneFrozenVert,
                    weldMaskA, weldMaskB, baseWeldMask, extRingDist, extQueue, softMask);

                if (!applyTriturbo && triturboSceneDispV != null && !ftEyesComputed)
                {
                    ftSceneDispV = new Vector3[vCount];
                    for (int v = 0; v < vCount; v++) ftSceneDispV[v] = allSceneDispV[v] - triturboSceneDispV[v];
                    if (analysis.hasEyeCenters && analysis.eyeballVertexCount > 0)
                    {
                        FaceFixAnalyzer.FitEyeSpheres(analysis.restVerts, ftSceneDispV,
                            analysis.cache.rawLeftEyeCenter, analysis.cache.rawRightEyeCenter, analysis.isEyeball,
                            analysis.headRight, analysis.headUp, analysis.headForward, analysis.localUnitsPerMeter,
                            out ftOpenEyes.leftCenter, out ftOpenEyes.leftRadius, out ftOpenEyes.rightCenter, out ftOpenEyes.rightRadius);
                    }
                    ftEyesComputed = true;
                }

                float maxFrameW = src.GetBlendShapeFrameWeight(s, fc - 1);
                if (Mathf.Abs(maxFrameW) <= 1e-4f) maxFrameW = 100f;
                Vector3 totScaleDeltaL = eyeScaleDeltaL + (applyTriturbo ? tritEyeScaleDeltaL : Vector3.zero);
                Vector3 totScaleDeltaR = eyeScaleDeltaR + (applyTriturbo ? tritEyeScaleDeltaR : Vector3.zero);
                Vector3 targetScaleL = new Vector3(
                    Mathf.Clamp(1f + totScaleDeltaL.x, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaL.y, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaL.z, 0.50f, 1.65f));
                Vector3 targetScaleR = new Vector3(
                    Mathf.Clamp(1f + totScaleDeltaR.x, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaR.y, 0.50f, 1.65f),
                    Mathf.Clamp(1f + totScaleDeltaR.z, 0.50f, 1.65f));
                bool hasTargetScale = useEye && analysis.hasEyeCenters
                    && ((targetScaleL - Vector3.one).sqrMagnitude > 1e-6f || (targetScaleR - Vector3.one).sqrMagnitude > 1e-6f);
                result.repairedTargetCount++;

                for (int f = 0; f < fc; f++)
                {
                    float fw = src.GetBlendShapeFrameWeight(s, f);
                    float fScale = Mathf.Max(0f, fw / maxFrameW);
                    src.GetBlendShapeFrameVertices(s, f, tmpVA, tmpNA, tmpTA);

                    for (int v = 0; v < vCount; v++)
                    {
                        float m = softMask[v];
                        if (m <= 1e-5f) continue;

                        bool inMouthCombo = false;
                        Vector3 compV, compN, compT;
                        if (useEye && !useMouth)
                        {
                            compV = modEyeV[v]; compN = modEyeN[v]; compT = modEyeT[v];
                            if (applyTriturbo && modTriturboEyeV != null)
                            {
                                compV += modTriturboEyeV[v]; compN += modTriturboEyeN[v]; compT += modTriturboEyeT[v];
                            }
                        }
                        else if (useMouth && !useEye)
                        {
                            inMouthCombo = true;
                            compV = modMouthV[v]; compN = modMouthN[v]; compT = modMouthT[v];
                            if (applyTriturbo && modTriturboMouthV != null)
                            {
                                compV += modTriturboMouthV[v]; compN += modTriturboMouthN[v]; compT += modTriturboMouthT[v];
                            }
                        }
                        else
                        {
                            inMouthCombo = IsMouthRegionForCombo(v, analysis, modEyeV, activeTritEyeV, modMouthV, activeTritMouthV);
                            if (inMouthCombo)
                            {
                                compV = modMouthV[v]; compN = modMouthN[v]; compT = modMouthT[v];
                                if (applyTriturbo && modTriturboMouthV != null)
                                {
                                    compV += modTriturboMouthV[v]; compN += modTriturboMouthN[v]; compT += modTriturboMouthT[v];
                                }
                            }
                            else
                            {
                                compV = modEyeV[v]; compN = modEyeN[v]; compT = modEyeT[v];
                                if (applyTriturbo && modTriturboEyeV != null)
                                {
                                    compV += modTriturboEyeV[v]; compN += modTriturboEyeN[v]; compT += modTriturboEyeT[v];
                                }
                            }
                        }

                        if (hasTargetScale && !inMouthCombo)
                        {
                            bool isLeft = Vector3.SqrMagnitude(restVerts[v] - rawEyeL) <= Vector3.SqrMagnitude(restVerts[v] - rawEyeR);
                            Vector3 effS = Vector3.Lerp(Vector3.one, isLeft ? targetScaleL : targetScaleR, m);
                            tmpVA[v] = ScaleInHeadBasis(tmpVA[v], effS, headRight, headUp, headForward);
                        }

                        float k = m * fScale;
                        tmpVA[v] -= compV * k;
                        tmpNA[v] -= compN * k;
                        tmpTA[v] -= compT * k;
                    }

                    if (useEye && comp.eyeballPenetrationGuard && analysis.hasEyeCenters && fScale > 0.25f)
                    {
                        Vector3[] guardSceneDispV = (!applyTriturbo && ftSceneDispV != null) ? ftSceneDispV : allSceneDispV;
                        EyeSpheres guardOpenEyes = (!applyTriturbo && ftSceneDispV != null) ? ftOpenEyes : openEyes;
                        EyeSpheres closedEyes = ComputeTargetShiftedEyes(guardOpenEyes, tmpVA, guardSceneDispV, frontCapL, frontCapR, sceneFrozenVert, analysis);
                        ApplyEyeballPenetrationGuard(baseVerts, guardSceneDispV, bakeAllV, bakedBase, tmpVA, softMask, sceneFrozenVert, comp.eyeballMargin, analysis, guardOpenEyes, closedEyes);
                    }

                    dst.AddBlendShapeFrame(sName, fw, tmpVA, tmpNA, tmpTA);
                }
            }

            dst.RecalculateBounds();
            result.mesh = dst;
            return result;
        }

        /// <summary>
        /// Evaluates a BlendShape at an arbitrary weight (matching Unity's piecewise-linear
        /// multi-frame interpolation, plus linear extrapolation outside frame bounds).
        /// Output is written into outV/outN/outT.
        /// </summary>
        static void SampleBlendShapeAtWeight(Mesh mesh, int shapeIndex, float weight,
            Vector3[] outV, Vector3[] outN, Vector3[] outT,
            Vector3[] scratchV, Vector3[] scratchN, Vector3[] scratchT)
        {
            int fc = mesh.GetBlendShapeFrameCount(shapeIndex);
            int n = outV.Length;
            if (fc <= 0)
            {
                Array.Clear(outV, 0, n);
                Array.Clear(outN, 0, n);
                Array.Clear(outT, 0, n);
                return;
            }

            if (fc == 1)
            {
                float w0 = mesh.GetBlendShapeFrameWeight(shapeIndex, 0);
                float k = Mathf.Abs(w0) > 1e-4f ? (weight / w0) : (weight * 0.01f);
                mesh.GetBlendShapeFrameVertices(shapeIndex, 0, outV, outN, outT);
                if (!Mathf.Approximately(k, 1f))
                {
                    for (int v = 0; v < n; v++)
                    {
                        outV[v] *= k;
                        outN[v] *= k;
                        outT[v] *= k;
                    }
                }
                return;
            }

            float firstW = mesh.GetBlendShapeFrameWeight(shapeIndex, 0);
            if (weight <= firstW)
            {
                float k = Mathf.Abs(firstW) > 1e-4f ? (weight / firstW) : 0f;
                mesh.GetBlendShapeFrameVertices(shapeIndex, 0, outV, outN, outT);
                if (!Mathf.Approximately(k, 1f))
                {
                    for (int v = 0; v < n; v++)
                    {
                        outV[v] *= k;
                        outN[v] *= k;
                        outT[v] *= k;
                    }
                }
                return;
            }

            for (int f = 0; f < fc - 1; f++)
            {
                float wa = mesh.GetBlendShapeFrameWeight(shapeIndex, f);
                float wb = mesh.GetBlendShapeFrameWeight(shapeIndex, f + 1);
                if (weight <= wb || f == fc - 2)
                {
                    float span = wb - wa;
                    float t = Mathf.Abs(span) > 1e-4f ? (weight - wa) / span : 1f;
                    mesh.GetBlendShapeFrameVertices(shapeIndex, f, outV, outN, outT);
                    mesh.GetBlendShapeFrameVertices(shapeIndex, f + 1, scratchV, scratchN, scratchT);
                    for (int v = 0; v < n; v++)
                    {
                        outV[v] = Vector3.LerpUnclamped(outV[v], scratchV[v], t);
                        outN[v] = Vector3.LerpUnclamped(outN[v], scratchN[v], t);
                        outT[v] = Vector3.LerpUnclamped(outT[v], scratchT[v], t);
                    }
                    return;
                }
            }
        }

        static void MarkSceneCollapsedAndRetractedVerts(Mesh src, FaceFixAnalysis analysis, Vector3[] allSceneDispV,
            List<int> frontCapL, List<int> frontCapR, Vector3 headForward, float toggleMinFwd, bool[] outFrozen)
        {
            int vCount = outFrozen.Length;
            float lpm = analysis.localUnitsPerMeter;
            Vector3[] restVerts = analysis.restVerts;
            var hasNonDegenTri = new bool[vCount];
            var hasLiveSceneTri = new bool[vCount];
            float minBaseArea = 1e-10f * lpm * lpm;
            const float CollapseAreaRatio = 0.02f;

            int[] cachedTris = analysis.triangles;
            float[] cachedAreas = analysis.restTriAreas;
            if (cachedTris != null && cachedAreas != null && src == analysis.mesh && cachedTris.Length == cachedAreas.Length * 3)
            {
                int triCount = cachedAreas.Length;
                for (int t = 0; t < triCount; t++)
                {
                    int b = t * 3;
                    EvalSceneTriCollapse(cachedTris[b], cachedTris[b + 1], cachedTris[b + 2], cachedAreas[t],
                        minBaseArea, CollapseAreaRatio, restVerts, allSceneDispV, hasNonDegenTri, hasLiveSceneTri);
                }
            }
            else
            {
                int subCount = src.subMeshCount;
                for (int sub = 0; sub < subCount; sub++)
                {
                    int[] tris = src.GetTriangles(sub);
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        float baseArea = 0.5f * Vector3.Cross(restVerts[i1] - restVerts[i0], restVerts[i2] - restVerts[i0]).magnitude;
                        EvalSceneTriCollapse(i0, i1, i2, baseArea,
                            minBaseArea, CollapseAreaRatio, restVerts, allSceneDispV, hasNonDegenTri, hasLiveSceneTri);
                    }
                }
            }

            Vector3 rawL = analysis.cache.rawLeftEyeCenter;
            Vector3 rawR = analysis.cache.rawRightEyeCenter;
            float capHideThresh = -0.5f * toggleMinFwd;
            Vector3 shiftL = (analysis.hasEyeCenters && frontCapL != null)
                ? ComputeCapMedianShift(frontCapL, allSceneDispV, allSceneDispV, outFrozen, headForward, capHideThresh)
                : Vector3.zero;
            Vector3 shiftR = (analysis.hasEyeCenters && frontCapR != null)
                ? ComputeCapMedianShift(frontCapR, allSceneDispV, allSceneDispV, outFrozen, headForward, capHideThresh)
                : Vector3.zero;
            bool[] isEyeball = analysis.isEyeball;
            float minMoveSq = (1e-4f * lpm) * (1e-4f * lpm);

            for (int v = 0; v < vCount; v++)
            {
                if (hasNonDegenTri[v] && !hasLiveSceneTri[v])
                {
                    outFrozen[v] = true;
                    continue;
                }
                if (outFrozen[v] || isEyeball[v]) continue;
                if (allSceneDispV[v].sqrMagnitude <= minMoveSq) continue;
                if (Vector3.Dot(allSceneDispV[v], headForward) >= capHideThresh) continue;

                Vector3 refShift = Vector3.zero;
                if (analysis.hasEyeCenters)
                {
                    bool isLeft = Vector3.SqrMagnitude(restVerts[v] - rawL) <= Vector3.SqrMagnitude(restVerts[v] - rawR);
                    refShift = isLeft ? shiftL : shiftR;
                }
                Vector3 relDisp = allSceneDispV[v] - refShift;
                if (Vector3.Dot(relDisp, headForward) < -toggleMinFwd && IsVertexVisibilityToggle(relDisp, headForward, toggleMinFwd))
                    outFrozen[v] = true;
            }
        }

        static void EvalSceneTriCollapse(int i0, int i1, int i2, float baseArea, float minBaseArea, float collapseRatio,
            Vector3[] restVerts, Vector3[] allSceneDispV, bool[] hasNonDegenTri, bool[] hasLiveSceneTri)
        {
            if (baseArea <= minBaseArea) return;
            hasNonDegenTri[i0] = true;
            hasNonDegenTri[i1] = true;
            hasNonDegenTri[i2] = true;

            Vector3 s0 = restVerts[i0] + allSceneDispV[i0];
            Vector3 s1 = restVerts[i1] + allSceneDispV[i1];
            Vector3 s2 = restVerts[i2] + allSceneDispV[i2];
            float sceneArea = 0.5f * Vector3.Cross(s1 - s0, s2 - s0).magnitude;
            if (sceneArea > collapseRatio * baseArea)
            {
                hasLiveSceneTri[i0] = true;
                hasLiveSceneTri[i1] = true;
                hasLiveSceneTri[i2] = true;
            }
        }

        static bool IsVertexVisibilityToggle(Vector3 dv, Vector3 headForward, float minFwd)
        {
            if (dv.sqrMagnitude <= minFwd * minFwd) return false;
            float absFwd = Mathf.Abs(Vector3.Dot(dv, headForward));
            if (absFwd <= minFwd) return false;
            float mag = dv.magnitude;
            return absFwd > 0.48f * mag || absFwd > 1.8f * minFwd;
        }

        static void BuildRestFrontEyeCaps(FaceFixAnalysis analysis, out List<int> frontCapL, out List<int> frontCapR)
        {
            frontCapL = new List<int>();
            frontCapR = new List<int>();
            Vector3[] restVerts = analysis.restVerts;
            bool[] isEyeball = analysis.isEyeball;
            Vector3 rawL = analysis.cache.rawLeftEyeCenter;
            Vector3 rawR = analysis.cache.rawRightEyeCenter;
            Vector3 headForward = analysis.headForward;
            float lpm = analysis.localUnitsPerMeter;

            var sideL = new List<int>();
            var sideR = new List<int>();
            for (int v = 0; v < restVerts.Length; v++)
            {
                if (!isEyeball[v]) continue;
                bool isLeft = Vector3.SqrMagnitude(restVerts[v] - rawL) <= Vector3.SqrMagnitude(restVerts[v] - rawR);
                if (isLeft) sideL.Add(v);
                else sideR.Add(v);
            }

            CollectSideFrontCap(restVerts, sideL, headForward, lpm, analysis.leftEyeRadius, frontCapL);
            CollectSideFrontCap(restVerts, sideR, headForward, lpm, analysis.rightEyeRadius, frontCapR);
        }

        static void CollectSideFrontCap(Vector3[] restVerts, List<int> sideVerts, Vector3 headForward, float lpm, float radius, List<int> outCap)
        {
            if (sideVerts.Count == 0) return;
            var fwds = new List<float>(sideVerts.Count);
            for (int i = 0; i < sideVerts.Count; i++)
                fwds.Add(Vector3.Dot(restVerts[sideVerts[i]], headForward));
            fwds.Sort();
            float frontFwd = fwds[Mathf.Clamp(Mathf.FloorToInt((fwds.Count - 1) * 0.95f), 0, fwds.Count - 1)];
            float capDepth = Mathf.Min(0.020f * lpm, 0.85f * Mathf.Max(0.008f * lpm, radius));
            float minFwd = frontFwd - capDepth;
            for (int i = 0; i < sideVerts.Count; i++)
            {
                int v = sideVerts[i];
                if (Vector3.Dot(restVerts[v], headForward) >= minFwd) outCap.Add(v);
            }
            if (outCap.Count == 0) outCap.AddRange(sideVerts);
        }

        struct EyeAffine
        {
            public bool valid;
            public bool hasScale;
            public Vector3 scale;
            public Vector3 trans;
            public Vector3 shift;
        }

        static float SubtractAffineAxis(float d, float pred)
        {
            if (pred > 0f && d > 0f) return d - Mathf.Min(d, pred);
            if (pred < 0f && d < 0f) return d - Mathf.Max(d, pred);
            return d;
        }

        static Vector3 ScaleInHeadBasis(Vector3 d, Vector3 scale, Vector3 headRight, Vector3 headUp, Vector3 headForward)
        {
            return headRight * (Vector3.Dot(d, headRight) * scale.x)
                + headUp * (Vector3.Dot(d, headUp) * scale.y)
                + headForward * (Vector3.Dot(d, headForward) * scale.z);
        }

        static float FitScaleAxis(double sumP, double sumD, double sumP2, double sumPD, int count, float varMin, out float trans)
        {
            double invN = 1.0 / count;
            double mx = sumP * invN;
            double my = sumD * invN;
            double varx = sumP2 * invN - mx * mx;
            double cov = sumPD * invN - mx * my;
            double slope = varx > varMin ? Mathf.Clamp((float)(cov / varx), -0.55f, 0.85f) : 0.0;
            trans = (float)(my - slope * mx);
            return (float)(1.0 + slope);
        }

        static void ComputeCompositeEyeAffine(ShapeEntryInfo m, Vector3[] restVerts, Vector3[] dispV,
            List<int> frontCapL, List<int> frontCapR, Vector3 pivotL, Vector3 pivotR,
            Vector3 headRight, Vector3 headUp, Vector3 headForward, float lpm, float toggleMinFwd,
            out EyeAffine affL, out EyeAffine affR)
        {
            affL = default(EyeAffine);
            affR = default(EyeAffine);

            // Never decouple genuine blink-like eyelid closure shapes.
            float signedBlinkCos = m.sceneWeight >= 0f
                ? Mathf.Max(m.cosL, m.cosR)
                : Mathf.Max(-m.cosL, -m.cosR);
            if (signedBlinkCos >= 0.75f) return;

            EvalSideEyeAffine(restVerts, dispV, frontCapL, pivotL, headRight, headUp, headForward, lpm, toggleMinFwd, out affL);
            EvalSideEyeAffine(restVerts, dispV, frontCapR, pivotR, headRight, headUp, headForward, lpm, toggleMinFwd, out affR);
        }

        static void EvalSideEyeAffine(Vector3[] restVerts, Vector3[] dispV, List<int> frontCap, Vector3 pivot,
            Vector3 headRight, Vector3 headUp, Vector3 headForward, float lpm, float toggleMinFwd, out EyeAffine aff)
        {
            aff = default(EyeAffine);
            if (frontCap == null || frontCap.Count < 8) return;

            float minMoveSq = (1e-4f * lpm) * (1e-4f * lpm);
            int nonToggleCount = 0;
            int activeCount = 0;
            Vector3 sum = Vector3.zero;
            double sumPR = 0, sumDR = 0, sumP2R = 0, sumPDR = 0;
            double sumPU = 0, sumDU = 0, sumP2U = 0, sumPDU = 0;
            double sumPF = 0, sumDF = 0, sumP2F = 0, sumPDF = 0;

            for (int i = 0; i < frontCap.Count; i++)
            {
                int v = frontCap[i];
                Vector3 dv = dispV[v];
                if (IsVertexVisibilityToggle(dv, headForward, toggleMinFwd)) continue;
                nonToggleCount++;
                if (dv.sqrMagnitude > minMoveSq)
                {
                    sum += dv;
                    activeCount++;
                }

                Vector3 p = restVerts[v] - pivot;
                float pR = Vector3.Dot(p, headRight), dR = Vector3.Dot(dv, headRight);
                float pU = Vector3.Dot(p, headUp), dU = Vector3.Dot(dv, headUp);
                float pF = Vector3.Dot(p, headForward), dF = Vector3.Dot(dv, headForward);
                sumPR += pR; sumDR += dR; sumP2R += pR * pR; sumPDR += pR * dR;
                sumPU += pU; sumDU += dU; sumP2U += pU * pU; sumPDU += pU * dU;
                sumPF += pF; sumDF += dF; sumP2F += pF * pF; sumPDF += pF * dF;
            }

            if (nonToggleCount < 8 || activeCount < 4 || activeCount * 2 < nonToggleCount) return;

            float varMin = (0.002f * lpm) * (0.002f * lpm);
            float sR = FitScaleAxis(sumPR, sumDR, sumP2R, sumPDR, nonToggleCount, varMin, out float tR);
            float sU = FitScaleAxis(sumPU, sumDU, sumP2U, sumPDU, nonToggleCount, varMin, out float tU);
            float sF = FitScaleAxis(sumPF, sumDF, sumP2F, sumPDF, nonToggleCount, varMin, out float tF);

            double errSq = 0.0, refSq = 0.0;
            for (int i = 0; i < frontCap.Count; i++)
            {
                int v = frontCap[i];
                Vector3 dv = dispV[v];
                if (IsVertexVisibilityToggle(dv, headForward, toggleMinFwd)) continue;
                Vector3 p = restVerts[v] - pivot;
                Vector3 pred = headRight * ((sR - 1f) * Vector3.Dot(p, headRight) + tR)
                    + headUp * ((sU - 1f) * Vector3.Dot(p, headUp) + tU)
                    + headForward * ((sF - 1f) * Vector3.Dot(p, headForward) + tF);
                errSq += (dv - pred).sqrMagnitude;
                refSq += dv.sqrMagnitude;
            }

            float r2 = refSq > 1e-12 ? (float)(1.0 - errSq / refSq) : 0f;
            float scaleDev = Mathf.Max(Mathf.Abs(sR - 1f), Mathf.Max(Mathf.Abs(sU - 1f), Mathf.Abs(sF - 1f)));
            float minRefMeanSq = (0.0005f * lpm) * (0.0005f * lpm);
            if (scaleDev >= 0.025f && r2 >= 0.78f && (refSq / nonToggleCount) > minRefMeanSq)
            {
                aff.valid = true;
                aff.hasScale = true;
                aff.scale = new Vector3(sR, sU, sF);
                aff.trans = new Vector3(tR, tU, tF);
                return;
            }

            Vector3 mean = sum / activeCount;
            float shiftMag = mean.magnitude;
            if (shiftMag <= 0.0010f * lpm) return;

            float sumVarSq = 0f;
            for (int i = 0; i < frontCap.Count; i++)
            {
                Vector3 dv = dispV[frontCap[i]];
                if (IsVertexVisibilityToggle(dv, headForward, toggleMinFwd)) continue;
                if (dv.sqrMagnitude <= minMoveSq) continue;
                sumVarSq += (dv - mean).sqrMagnitude;
            }
            float varRms = Mathf.Sqrt(sumVarSq / activeCount);
            if (varRms <= 0.48f * shiftMag)
            {
                aff.valid = true;
                aff.hasScale = false;
                aff.scale = Vector3.one;
                aff.shift = mean;
            }
        }

        static bool IsMouthRegionForCombo(int v, FaceFixAnalysis analysis,
            Vector3[] modEyeV, Vector3[] modTritEyeV, Vector3[] modMouthV, Vector3[] modTritMouthV)
        {
            float mm = analysis.mouthMask[v];
            float em = analysis.eyelidMask[v];
            if (mm > 0f || em > 0f) return mm > em;

            if (analysis.hasEyeCenters)
            {
                Vector3 p = analysis.restVerts[v];
                Vector3 dl = p - analysis.leftEyeCenter;
                Vector3 dr = p - analysis.rightEyeCenter;
                bool useL = dl.sqrMagnitude <= dr.sqrMagnitude;
                Vector3 rel = useL ? dl : dr;
                float r = Mathf.Max(0.005f * analysis.localUnitsPerMeter, useL ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                bool inEyeSocket = rel.sqrMagnitude <= (2.0f * r) * (2.0f * r)
                    && Vector3.Dot(rel, analysis.headUp) >= -1.4f * r;
                return !inEyeSocket;
            }

            Vector3 eyeV = modEyeV != null ? modEyeV[v] : Vector3.zero;
            if (modTritEyeV != null) eyeV += modTritEyeV[v];
            Vector3 mouthV = modMouthV != null ? modMouthV[v] : Vector3.zero;
            if (modTritMouthV != null) mouthV += modTritMouthV[v];
            return mouthV.sqrMagnitude > eyeV.sqrMagnitude;
        }

        static void BuildPerVertexSoftMask(Vector3[] targetDelta, float maxMag, MacaronFaceFix comp,
            FaceFixAnalysis analysis, bool useEye, bool useMouth, ShapeEntryInfo tInfo,
            bool hasActiveEyeMod, Vector3[] modEyeV, Vector3[] modTriturboEyeV,
            Vector3[] modMouthV, Vector3[] modTriturboMouthV,
            float[] rawEyeModMag, bool[] sceneFrozenVert,
            float[] weldA, float[] weldB, float[] baseWeld, int[] ringDist, Queue<int> bfsQueue, float[] outMask)
        {
            float lpm = analysis.localUnitsPerMeter;
            float eps0 = Mathf.Max(1e-5f * lpm, Mathf.Min(0.0008f * lpm, 0.04f * maxMag));
            float eps1 = Mathf.Max(eps0 + 1e-5f * lpm, Mathf.Min(0.0040f * lpm, 0.18f * maxMag));
            float retractThresh = analysis.hasEyeCenters
                ? 0.55f * Mathf.Max(analysis.leftEyeRadius, analysis.rightEyeRadius)
                : (0.008f * lpm);

            Array.Clear(weldA, 0, weldA.Length);
            for (int u = 0; u < analysis.weldedCount; u++)
            {
                var vList = analysis.weldToVertices[u];
                float best = 0f;
                for (int j = 0; j < vList.Count; j++)
                {
                    int v = vList[j];
                    if (sceneFrozenVert[v] || (useEye && analysis.isEyeball[v])) continue;
                    float mag = targetDelta[v].magnitude;
                    float m = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(eps0, eps1, mag));
                    if (useEye && (!useMouth || !IsMouthRegionForCombo(v, analysis, modEyeV, modTriturboEyeV, modMouthV, modTriturboMouthV)))
                    {
                        float fwdProj = Vector3.Dot(targetDelta[v], analysis.headForward);
                        if (fwdProj < -retractThresh && -fwdProj > 0.60f * mag)
                        {
                            float damp = 1f - Mathf.Clamp01((-fwdProj - retractThresh) / retractThresh);
                            m *= damp;
                        }
                    }
                    if (m > best) best = m;
                }
                weldA[u] = best;
            }
            Array.Copy(weldA, baseWeld, analysis.weldedCount);

            int rings = Mathf.Clamp(comp.maskSmoothRings, 0, 4);
            for (int r = 0; r < rings; r++)
            {
                for (int u = 0; u < analysis.weldedCount; u++)
                {
                    if (weldA[u] >= 0.99f) { weldB[u] = 1f; continue; }
                    if (useEye && !useMouth && analysis.hasEyeCenters && baseWeld[u] < 1e-4f)
                    {
                        var vList = analysis.weldToVertices[u];
                        int v0 = vList[0];
                        for (int j = 0; j < vList.Count; j++)
                        {
                            if (!analysis.isEyeball[vList[j]]) { v0 = vList[j]; break; }
                        }
                        Vector3 rv = analysis.restVerts[v0];
                        Vector3 dl = rv - analysis.leftEyeCenter;
                        Vector3 dr = rv - analysis.rightEyeCenter;
                        bool isL = dl.sqrMagnitude <= dr.sqrMagnitude;
                        Vector3 rel = isL ? dl : dr;
                        float sideR = Mathf.Max(0.005f * lpm, isL ? analysis.leftEyeRadius : analysis.rightEyeRadius);
                        bool inSocket = rel.sqrMagnitude <= (2.2f * sideR) * (2.2f * sideR)
                            && Vector3.Dot(rel, analysis.headUp) >= -1.55f * sideR
                            && Vector3.Dot(rel, analysis.headForward) >= -0.35f * sideR;
                        if (!inSocket) { weldB[u] = weldA[u]; continue; }
                    }
                    var nbrs = analysis.weldNeighbors[u];
                    if (nbrs.Count == 0) { weldB[u] = weldA[u]; continue; }
                    float sum = weldA[u];
                    for (int k = 0; k < nbrs.Count; k++) sum += weldA[nbrs[k]];
                    float avg = sum / (nbrs.Count + 1);
                    weldB[u] = Mathf.Max(weldA[u], avg * 0.85f);
                }
                Array.Copy(weldB, weldA, weldA.Length);
            }

            if (useEye && analysis.hasEyeCenters && hasActiveEyeMod
                && (tInfo.eyeConfidence >= TargetConfidence.Borderline || tInfo.targetForced))
            {
                ExtendLowerLidAndCornerMask(targetDelta, maxMag, retractThresh, tInfo.side,
                    modEyeV, modTriturboEyeV, rawEyeModMag, sceneFrozenVert, useMouth, analysis, baseWeld, ringDist, bfsQueue, weldA);
            }

            for (int v = 0; v < outMask.Length; v++)
            {
                if (sceneFrozenVert[v] || (useEye && analysis.isEyeball[v])) outMask[v] = 0f;
                else outMask[v] = weldA[analysis.vertexToWeld[v]];
            }
        }

        static void ExtendLowerLidAndCornerMask(Vector3[] targetDelta, float maxTargetMag, float retractThresh, TargetSide targetSide,
            Vector3[] modEyeV, Vector3[] modTriturboEyeV, float[] rawEyeModMag, bool[] sceneFrozenVert, bool useMouth,
            FaceFixAnalysis analysis, float[] baseWeld, int[] ringDist, Queue<int> bfsQueue, float[] weldA)
        {
            const int MaxExtendRings = 4;
            int wn = analysis.weldedCount;
            if (wn == 0) return;

            bool doLeft = (targetSide & TargetSide.Left) != 0;
            bool doRight = (targetSide & TargetSide.Right) != 0;
            Vector3 leftC = analysis.leftEyeCenter;
            Vector3 rightC = analysis.rightEyeCenter;
            Vector3[] restVerts = analysis.restVerts;
            bool[] isEyeball = analysis.isEyeball;
            float[] mouthMask = analysis.mouthMask;
            Vector3 headUp = analysis.headUp;
            Vector3 headRight = analysis.headRight;
            Vector3 headFwd = analysis.headForward;
            float lpm = analysis.localUnitsPerMeter;

            if (!doLeft && !doRight)
            {
                for (int u = 0; u < wn; u++)
                {
                    if (baseWeld[u] < 0.25f) continue;
                    int rep = FindRepresentativeEyeSkinVertex(u, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                    if (rep < 0) continue;
                    if (Vector3.SqrMagnitude(restVerts[rep] - leftC) <= Vector3.SqrMagnitude(restVerts[rep] - rightC)) doLeft = true;
                    else doRight = true;
                }
            }

            float modEps0 = 0.00025f * lpm;
            float modEps1 = 0.0010f * lpm;
            float coreDownThresh = Mathf.Max(0.0015f * lpm, 0.18f * maxTargetMag);
            var closedUps = new List<float>(128);
            var closedDists = new List<float>(128);
            var closedRights = new List<float>(128);
            var closedFwds = new List<float>(128);

            for (int sideIdx = 0; sideIdx < 2; sideIdx++)
            {
                bool isLeftSide = sideIdx == 0;
                if (isLeftSide ? !doLeft : !doRight) continue;

                Vector3 eyeC = isLeftSide ? leftC : rightC;
                Vector3 otherC = isLeftSide ? rightC : leftC;
                float r = Mathf.Max(0.005f * lpm, isLeftSide ? analysis.leftEyeRadius : analysis.rightEyeRadius);

                for (int u = 0; u < wn; u++) ringDist[u] = -1;
                bfsQueue.Clear();
                closedUps.Clear();
                closedDists.Clear();
                closedRights.Clear();
                closedFwds.Clear();

                int seedCount = 0;
                float blinkMinRight = float.MaxValue, blinkMaxRight = float.MinValue;
                float blinkMinFwd = float.MaxValue, blinkMaxFwd = float.MinValue;
                float seedMaxDistSq = (3.0f * r) * (3.0f * r);

                for (int u = 0; u < wn; u++)
                {
                    if (baseWeld[u] < 0.25f) continue;
                    int rep = FindRepresentativeEyeSkinVertex(u, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                    if (rep < 0) continue;
                    Vector3 rel = restVerts[rep] - eyeC;
                    if (rel.sqrMagnitude > seedMaxDistSq) continue;
                    if (rel.sqrMagnitude > Vector3.SqrMagnitude(restVerts[rep] - otherC)) continue;

                    ringDist[u] = 0;
                    bfsQueue.Enqueue(u);
                    seedCount++;

                    float rr = Vector3.Dot(rel, headRight);
                    float rf = Vector3.Dot(rel, headFwd);
                    if (rr < blinkMinRight) blinkMinRight = rr;
                    if (rr > blinkMaxRight) blinkMaxRight = rr;
                    if (rf < blinkMinFwd) blinkMinFwd = rf;
                    if (rf > blinkMaxFwd) blinkMaxFwd = rf;

                    if (baseWeld[u] >= 0.45f && -Vector3.Dot(targetDelta[rep], headUp) >= coreDownThresh && rf > -0.25f * r)
                    {
                        Vector3 pc = rel + targetDelta[rep];
                        float pcf = Vector3.Dot(pc, headFwd);
                        if (pcf > -0.25f * r)
                        {
                            closedUps.Add(Vector3.Dot(pc, headUp));
                            closedDists.Add(pc.magnitude);
                            closedRights.Add(Vector3.Dot(pc, headRight));
                            closedFwds.Add(pcf);
                        }
                    }
                }

                if (seedCount < 3) continue;

                float closedLowUp = -0.88f * r;
                float closedMaxDist = r;
                float coreMinR = blinkMinRight;
                float coreMaxR = blinkMaxRight;
                float coreMinF = blinkMinFwd;
                float coreMaxF = blinkMaxFwd;
                float effR = r;
                if (closedUps.Count >= 4)
                {
                    closedUps.Sort();
                    closedDists.Sort();
                    closedRights.Sort();
                    closedFwds.Sort();
                    int cn = closedUps.Count;
                    closedLowUp = closedUps[Mathf.FloorToInt((cn - 1) * 0.05f)];
                    closedMaxDist = closedDists[Mathf.FloorToInt((cn - 1) * 0.95f)];
                    coreMinR = closedRights[Mathf.FloorToInt((cn - 1) * 0.02f)];
                    coreMaxR = closedRights[Mathf.FloorToInt((cn - 1) * 0.98f)];
                    coreMinF = closedFwds[Mathf.FloorToInt((cn - 1) * 0.05f)];
                    coreMaxF = closedFwds[Mathf.FloorToInt((cn - 1) * 0.95f)];
                    effR = Mathf.Clamp(Mathf.Max(r, Mathf.Max(0.5f * (coreMaxR - coreMinR), -closedLowUp)), r, 2.0f * r);
                }

                float closedFloor = Mathf.Min(-0.88f * r, closedLowUp);
                float baseClosedDist = Mathf.Max(r, closedMaxDist);

                float connDistFull = Mathf.Max(1.18f * r, baseClosedDist + 0.08f * effR);
                float connDistLimit = Mathf.Max(1.42f * r, baseClosedDist + 0.30f * effR);
                float connUpFull = closedFloor - 0.12f * effR;
                float connUpMin = closedFloor - 0.35f * effR;
                float connUpMax = 0.22f * effR;
                float connRightMin = coreMinR - 0.12f * effR;
                float connRightMax = coreMaxR + 0.12f * effR;
                float connFwdMin = Mathf.Min(-0.10f * effR, coreMinF - 0.22f * effR);
                float connFwdMax = coreMaxF + 0.22f * effR;

                while (bfsQueue.Count > 0)
                {
                    int cur = bfsQueue.Dequeue();
                    int nextRing = ringDist[cur] + 1;
                    if (nextRing > MaxExtendRings) continue;

                    var nbrs = analysis.weldNeighbors[cur];
                    for (int k = 0; k < nbrs.Count; k++)
                    {
                        int nb = nbrs[k];
                        if (ringDist[nb] >= 0) continue;
                        int rep = FindRepresentativeEyeSkinVertex(nb, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                        if (rep < 0) continue;
                        Vector3 rel = restVerts[rep] - eyeC;
                        if (rel.sqrMagnitude > Vector3.SqrMagnitude(restVerts[rep] - otherC)) continue;
                        if (rel.sqrMagnitude > connDistLimit * connDistLimit) continue;

                        float ru = Vector3.Dot(rel, headUp);
                        if (ru < connUpMin || ru > connUpMax) continue;
                        float rr = Vector3.Dot(rel, headRight);
                        if (rr < connRightMin || rr > connRightMax) continue;
                        float rf = Vector3.Dot(rel, headFwd);
                        if (rf < connFwdMin || rf > connFwdMax) continue;

                        ringDist[nb] = nextRing;
                        bfsQueue.Enqueue(nb);
                    }
                }

                float discDistFull = Mathf.Max(1.12f * r, baseClosedDist + 0.04f * effR);
                float discDistLimit = Mathf.Max(1.32f * r, baseClosedDist + 0.20f * effR);
                float discUpFull = closedFloor - 0.10f * effR;
                float discUpMin = closedFloor - 0.25f * effR;
                float discUpMax = 0.15f * effR;
                float discRightMin = coreMinR - 0.08f * effR;
                float discRightMax = coreMaxR + 0.08f * effR;
                float discFwdMin = Mathf.Min(-0.15f * effR, coreMinF - 0.22f * effR);
                float discFwdMax = coreMaxF + 0.22f * effR;

                for (int u = 0; u < wn; u++)
                {
                    if (ringDist[u] == 0 || weldA[u] >= 0.99f) continue;

                    bool isConnected = ringDist[u] > 0;
                    int rep = FindRepresentativeEyeSkinVertex(u, analysis, targetDelta, retractThresh, sceneFrozenVert, useMouth);
                    if (rep < 0) continue;

                    Vector3 rel = restVerts[rep] - eyeC;
                    if (rel.sqrMagnitude > Vector3.SqrMagnitude(restVerts[rep] - otherC)) continue;

                    float distLimit = isConnected ? connDistLimit : discDistLimit;
                    if (rel.sqrMagnitude > distLimit * distLimit) continue;

                    float dist = rel.magnitude;
                    float ru = Vector3.Dot(rel, headUp);
                    float rr = Vector3.Dot(rel, headRight);
                    float rf = Vector3.Dot(rel, headFwd);

                    float upMin = isConnected ? connUpMin : discUpMin;
                    float upMax = isConnected ? connUpMax : discUpMax;
                    if (ru < upMin || ru > upMax) continue;

                    float rightMin = isConnected ? connRightMin : discRightMin;
                    float rightMax = isConnected ? connRightMax : discRightMax;
                    if (rr < rightMin || rr > rightMax) continue;

                    float fwdMin = isConnected ? connFwdMin : discFwdMin;
                    float fwdMax = isConnected ? connFwdMax : discFwdMax;
                    if (rf < fwdMin || rf > fwdMax) continue;

                    float effEyeMag = 0f;
                    var vList = analysis.weldToVertices[u];
                    for (int j = 0; j < vList.Count; j++)
                    {
                        int v = vList[j];
                        if (sceneFrozenVert[v] || isEyeball[v]) continue;
                        if (useMouth && (mouthMask[v] > 0.1f || mouthMask[v] > analysis.eyelidMask[v])) continue;
                        float tMag = targetDelta[v].magnitude;
                        float tFwd = Vector3.Dot(targetDelta[v], headFwd);
                        if (tFwd < -retractThresh && -tFwd > 0.60f * tMag) continue;
                        Vector3 ev = modEyeV != null ? modEyeV[v] : Vector3.zero;
                        if (modTriturboEyeV != null) ev += modTriturboEyeV[v];
                        float em = Mathf.Min(rawEyeModMag[v], ev.magnitude);
                        if (em > effEyeMag) effEyeMag = em;
                    }
                    if (effEyeMag <= modEps0) continue;

                    float modW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(modEps0, modEps1, effEyeMag));
                    float ringW = isConnected ? (ringDist[u] <= 2 ? 1f : (ringDist[u] == 3 ? 0.65f : 0.35f)) : 1f;
                    float upTopW = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f * effR, upMax, ru));
                    float upBotW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(upMin, isConnected ? connUpFull : discUpFull, ru));
                    float distW = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(isConnected ? connDistFull : discDistFull, distLimit, dist));
                    float horizMargin = isConnected ? 0.12f * effR : 0.08f * effR;
                    float horizOut = Mathf.Max(0f, Mathf.Max(coreMinR - rr, rr - coreMaxR));
                    float horizW = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, horizMargin, horizOut));

                    float extW = modW * ringW * upTopW * upBotW * distW * horizW;
                    if (extW > weldA[u]) weldA[u] = extW;
                }
            }
        }

        static int FindRepresentativeEyeSkinVertex(int weldIdx, FaceFixAnalysis analysis, Vector3[] targetDelta,
            float retractThresh, bool[] sceneFrozenVert, bool useMouth)
        {
            var vList = analysis.weldToVertices[weldIdx];
            bool[] isEyeball = analysis.isEyeball;
            float[] mouthMask = analysis.mouthMask;
            Vector3 headFwd = analysis.headForward;
            for (int j = 0; j < vList.Count; j++)
            {
                int v = vList[j];
                if (sceneFrozenVert[v] || isEyeball[v]) continue;
                if (useMouth && (mouthMask[v] > 0.1f || mouthMask[v] > analysis.eyelidMask[v])) continue;
                float tMag = targetDelta[v].magnitude;
                float tFwd = Vector3.Dot(targetDelta[v], headFwd);
                if (tFwd < -retractThresh && -tFwd > 0.60f * tMag) continue;
                return v;
            }
            return -1;
        }

        struct EyeSpheres
        {
            public Vector3 leftCenter, rightCenter;
            public float leftRadius, rightRadius;
        }

        static EyeSpheres ComputeTargetShiftedEyes(EyeSpheres openEyes, Vector3[] frameV, Vector3[] activeSceneDispV,
            List<int> frontCapL, List<int> frontCapR, bool[] sceneFrozenVert, FaceFixAnalysis analysis)
        {
            if (!analysis.hasEyeCenters || analysis.isEyeball == null) return openEyes;
            float hideThresh = -0.008f * analysis.localUnitsPerMeter;
            Vector3 headFwd = analysis.headForward;

            if (frontCapL != null && frontCapL.Count > 0)
                openEyes.leftCenter += ComputeCapMedianShift(frontCapL, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);
            if (frontCapR != null && frontCapR.Count > 0)
                openEyes.rightCenter += ComputeCapMedianShift(frontCapR, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);

            if ((frontCapL == null || frontCapL.Count == 0) && (frontCapR == null || frontCapR.Count == 0))
            {
                Vector3[] restVerts = analysis.restVerts;
                Vector3 rawL = analysis.cache.rawLeftEyeCenter;
                Vector3 rawR = analysis.cache.rawRightEyeCenter;
                var fbL = new List<int>();
                var fbR = new List<int>();
                for (int v = 0; v < restVerts.Length; v++)
                {
                    if (!analysis.isEyeball[v]) continue;
                    if (Vector3.SqrMagnitude(restVerts[v] - rawL) <= Vector3.SqrMagnitude(restVerts[v] - rawR)) fbL.Add(v);
                    else fbR.Add(v);
                }
                openEyes.leftCenter += ComputeCapMedianShift(fbL, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);
                openEyes.rightCenter += ComputeCapMedianShift(fbR, frameV, activeSceneDispV, sceneFrozenVert, headFwd, hideThresh);
            }

            return openEyes;
        }

        static Vector3 ComputeCapMedianShift(List<int> capVerts, Vector3[] frameV, Vector3[] activeSceneDispV,
            bool[] sceneFrozenVert, Vector3 headFwd, float hideThresh)
        {
            if (capVerts == null || capVerts.Count == 0) return Vector3.zero;
            var xs = new List<float>(capVerts.Count);
            var ys = new List<float>(capVerts.Count);
            var zs = new List<float>(capVerts.Count);
            for (int i = 0; i < capVerts.Count; i++)
            {
                int v = capVerts[i];
                if (sceneFrozenVert[v]) continue;
                if (Vector3.Dot(activeSceneDispV[v], headFwd) < hideThresh) continue;
                if (Vector3.Dot(frameV[v], headFwd) < hideThresh) continue;
                Vector3 d = frameV[v];
                xs.Add(d.x);
                ys.Add(d.y);
                zs.Add(d.z);
            }
            if (xs.Count == 0) return Vector3.zero;
            xs.Sort();
            ys.Sort();
            zs.Sort();
            int mid = xs.Count / 2;
            if ((xs.Count & 1) == 1) return new Vector3(xs[mid], ys[mid], zs[mid]);
            return new Vector3(0.5f * (xs[mid - 1] + xs[mid]), 0.5f * (ys[mid - 1] + ys[mid]), 0.5f * (zs[mid - 1] + zs[mid]));
        }

        static void ApplyEyeballPenetrationGuard(Vector3[] baseVerts, Vector3[] activeSceneDispV, Vector3[] bakeAllV, bool bakedBase,
            Vector3[] frameV, float[] softMask, bool[] sceneFrozenVert, float marginMeters, FaceFixAnalysis analysis, EyeSpheres openEyes, EyeSpheres closedEyes)
        {
            float margin = marginMeters * analysis.localUnitsPerMeter;
            float minMove = 1e-4f * analysis.localUnitsPerMeter;
            float minMoveSq = minMove * minMove;

            for (int v = 0; v < baseVerts.Length; v++)
            {
                if (analysis.isEyeball[v] || sceneFrozenVert[v] || softMask[v] <= 0.10f) continue;
                if (frameV[v].sqrMagnitude <= minMoveSq) continue;

                // Exact open-pose vertex position regardless of whether non-FT modifiers were baked.
                Vector3 pOpen = bakedBase
                    ? (baseVerts[v] + activeSceneDispV[v] - bakeAllV[v])
                    : (baseVerts[v] + activeSceneDispV[v]);
                float dL2 = Vector3.SqrMagnitude(pOpen - openEyes.leftCenter);
                float dR2 = Vector3.SqrMagnitude(pOpen - openEyes.rightCenter);
                bool useLeft = dL2 <= dR2;
                Vector3 cOpen = useLeft ? openEyes.leftCenter : openEyes.rightCenter;
                Vector3 cClosed = useLeft ? closedEyes.leftCenter : closedEyes.rightCenter;
                float r = useLeft ? openEyes.leftRadius : openEyes.rightRadius;

                float openDist = Vector3.Distance(pOpen, cOpen);
                if (openDist > r * 2.5f || openDist <= 1e-6f * analysis.localUnitsPerMeter) continue;
                if (Vector3.Dot(pOpen - cOpen, analysis.headForward) <= -0.15f * openDist) continue;

                float safeR = Mathf.Min(r + margin, openDist);
                if (safeR <= 1e-5f * analysis.localUnitsPerMeter) continue;

                Vector3 pClosed = pOpen + frameV[v];
                Vector3 dir = pClosed - cClosed;
                float dist = dir.magnitude;
                if (dist >= safeR || dist <= 1e-6f * analysis.localUnitsPerMeter) continue;

                // Only guard the front eyeball hemisphere so eye-corner wrap around the socket is untouched.
                if (Vector3.Dot(dir, analysis.headForward) <= 0.15f * dist) continue;

                float guardW = Mathf.Clamp01((softMask[v] - 0.10f) / 0.25f);
                Vector3 pushed = cClosed + dir * (safeR / dist);
                frameV[v] = Vector3.Lerp(frameV[v], pushed - pOpen, guardW);
            }
        }

        public static bool BakePermanentAsset(GameObject avatarRoot, MacaronFaceFix comp, out string assetPathOrError)
        {
            assetPathOrError = null;
            if (comp == null || comp.faceRenderer == null || comp.faceRenderer.sharedMesh == null)
            {
                assetPathOrError = FaceFixText.T("無法建立修復後網格，請檢查臉部網格與設定。");
                return false;
            }

            var smr = comp.faceRenderer;
            bool wasBakedActive = comp.IsPermanentBakeActive;
            Mesh sourceMesh = wasBakedActive && comp.originalMeshBackup != null
                ? comp.originalMeshBackup
                : smr.sharedMesh;

            if (!EditorUtility.IsPersistent(sourceMesh))
            {
                assetPathOrError = FaceFixText.T("目前臉部套用的是暫時預覽網格，請先關閉其他工具預覽後再執行永久燒入。");
                return false;
            }

            int sc = sourceMesh.blendShapeCount;
            var snapshotWeights = new float[sc];
            for (int i = 0; i < sc; i++) snapshotWeights[i] = smr.GetBlendShapeWeight(i);

            if (wasBakedActive && comp.originalBakedWeights != null)
            {
                for (int i = 0; i < comp.originalBakedWeights.Count; i++)
                {
                    int idx = sourceMesh.GetBlendShapeIndex(comp.originalBakedWeights[i].name);
                    if (idx >= 0) smr.SetBlendShapeWeight(idx, comp.originalBakedWeights[i].weight);
                }
            }

            FaceFixAnalysis analysis = FaceFixAnalyzer.Analyze(avatarRoot, comp, smr, sourceMesh, bypassCache: true);
            FaceFixBuildResult built = Build(smr, comp, analysis, sourceMesh);
            if (built == null || built.mesh == null || built.appliedModifierCount == 0)
            {
                for (int i = 0; i < sc; i++) smr.SetBlendShapeWeight(i, snapshotWeights[i]);
                bool noModifiers = built != null && built.appliedModifierCount == 0;
                built?.Destroy();
                assetPathOrError = FaceFixText.T(noModifiers
                    ? "沒有已啟用的改編鍵，無需建立永久燒入網格。"
                    : "無法建立修復後網格，請檢查臉部網格與設定。");
                return false;
            }

            string folder = "Assets/lilMCR/FaceFix";
            MacaronCore.EnsureFolder(folder);
            string avName = MacaronCore.SafeFileName(avatarRoot != null ? avatarRoot.name : "Avatar");
            string mName = MacaronCore.SafeFileName(sourceMesh.name);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{avName}_{mName}_FaceFix.asset");

            AssetDatabase.CreateAsset(built.mesh, path);
            AssetDatabase.SaveAssets();

            Undo.RecordObject(comp, "lilMCR Face Fix Permanent Bake");
            Undo.RecordObject(smr, "lilMCR Face Fix Permanent Bake");

            Mesh previousBaked = wasBakedActive ? comp.permanentBakedMesh : null;
            if (!wasBakedActive) comp.originalMeshBackup = sourceMesh;
            comp.permanentBakedMesh = built.mesh;
            comp.originalBakedWeights.Clear();

            smr.sharedMesh = built.mesh;
            if (comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase)
            {
                for (int i = 0; i < built.weightsToZero.Count; i++)
                {
                    int idx = built.weightsToZero[i];
                    string sName = sourceMesh.GetBlendShapeName(idx);
                    comp.originalBakedWeights.Add(new MacaronFaceFix.SavedWeight
                    {
                        name = sName,
                        weight = smr.GetBlendShapeWeight(idx)
                    });
                    smr.SetBlendShapeWeight(idx, 0f);
                }
            }

            EditorUtility.SetDirty(comp);
            EditorUtility.SetDirty(smr);
            DeletePreviousBake(previousBaked, built.mesh, folder, comp, smr);
            assetPathOrError = path;
            return true;
        }

        // Re-bake: the mesh of the previous bake is deleted, so the folder does not fill up with old copies. Only our own
        // files (in the Face Fix folder) that nothing else in the open scenes uses. Its Undo history is cleared with it:
        // an Undo back to the deleted mesh would leave the face without a mesh. "Restore" still goes back to the original.
        static void DeletePreviousBake(Mesh previous, Mesh current, string folder, MacaronFaceFix comp, SkinnedMeshRenderer smr)
        {
            if (previous == null || previous == current) return;
            string oldPath = AssetDatabase.GetAssetPath(previous);
            if (string.IsNullOrEmpty(oldPath) || !oldPath.StartsWith(folder + "/", System.StringComparison.Ordinal)) return;
            if (AssetDatabase.LoadMainAssetAtPath(oldPath) != previous) return;
            for (int si = 0; si < UnityEngine.SceneManagement.SceneManager.sceneCount; si++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(si);
                if (!scene.isLoaded) continue;
                foreach (GameObject go in scene.GetRootGameObjects())
                {
                    foreach (SkinnedMeshRenderer r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (r != smr && r.sharedMesh == previous) return;
                    foreach (MacaronFaceFix f in go.GetComponentsInChildren<MacaronFaceFix>(true))
                        if (f != comp && (f.permanentBakedMesh == previous || f.originalMeshBackup == previous)) return;
                }
            }
            Undo.ClearUndo(comp);
            Undo.ClearUndo(smr);
            AssetDatabase.DeleteAsset(oldPath);
        }

        public static void RestorePermanentAsset(MacaronFaceFix comp)
        {
            if (comp == null || comp.faceRenderer == null) return;
            var smr = comp.faceRenderer;
            Undo.RecordObject(comp, "lilMCR Face Fix Restore Mesh");
            Undo.RecordObject(smr, "lilMCR Face Fix Restore Mesh");

            if (comp.originalMeshBackup != null)
            {
                smr.sharedMesh = comp.originalMeshBackup;
                if (comp.originalBakedWeights != null)
                {
                    for (int i = 0; i < comp.originalBakedWeights.Count; i++)
                    {
                        int idx = comp.originalMeshBackup.GetBlendShapeIndex(comp.originalBakedWeights[i].name);
                        if (idx >= 0) smr.SetBlendShapeWeight(idx, comp.originalBakedWeights[i].weight);
                    }
                }
            }
            comp.permanentBakedMesh = null;
            comp.originalBakedWeights.Clear();
            EditorUtility.SetDirty(comp);
            EditorUtility.SetDirty(smr);
        }
    }
}
