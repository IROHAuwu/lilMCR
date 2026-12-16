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
            var bakeAllV = new Vector3[vCount];
            var bakeAllN = new Vector3[vCount];
            var bakeAllT = new Vector3[vCount];

            var tmpVA = new Vector3[vCount];
            var tmpNA = new Vector3[vCount];
            var tmpTA = new Vector3[vCount];
            var tmpVB = new Vector3[vCount];
            var tmpNB = new Vector3[vCount];
            var tmpTB = new Vector3[vCount];

            bool hasAnyModifier = false;
            for (int i = 0; i < analysis.modifiers.Count; i++)
            {
                ShapeEntryInfo m = analysis.modifiers[i];
                if (!m.effectiveModifier) continue;
                if (Mathf.Approximately(m.sceneWeight, 0f)) continue;

                int fc = src.GetBlendShapeFrameCount(m.index);
                if (fc <= 0) continue;

                bool addEye = comp.fixEyes && (m.autoEyeModifier || m.modifierForced);
                bool addMouth = comp.fixMouth && (m.autoMouthModifier || m.modifierForced);
                if (!addEye && !addMouth) continue;

                SampleBlendShapeAtWeight(src, m.index, m.sceneWeight, tmpVA, tmpNA, tmpTA, tmpVB, tmpNB, tmpTB);
                hasAnyModifier = true;
                result.appliedModifierCount++;
                if (comp.applyMode == MacaronFaceFix.ApplyMode.BakeBase) result.weightsToZero.Add(m.index);

                for (int v = 0; v < vCount; v++)
                {
                    Vector3 dv = tmpVA[v];
                    Vector3 dn = tmpNA[v];
                    Vector3 dt = tmpTA[v];
                    if (addEye) { modEyeV[v] += dv; modEyeN[v] += dn; modEyeT[v] += dt; }
                    if (addMouth) { modMouthV[v] += dv; modMouthN[v] += dn; modMouthT[v] += dt; }
                    bakeAllV[v] += dv; bakeAllN[v] += dn; bakeAllT[v] += dt;
                }
            }

            // Fast path: 0 active modifiers -> skip Mesh clone/rebuild completely
            if (!hasAnyModifier) return result;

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

            // Eye spheres where the eyeballs really are: modifiers that move or scale the eyes (eye height, spacing, size)
            // move the eyeball vertices too, while the analysis measured the spheres on the unmodified mesh.
            EyeSpheres eyes = ShiftEyeSpheres(baseVerts, bakedBase ? bakeAllV : modEyeV, bakedBase, analysis);

            var targetByIndex = new Dictionary<int, ShapeEntryInfo>(analysis.targets.Count);
            for (int i = 0; i < analysis.targets.Count; i++)
            {
                ShapeEntryInfo t = analysis.targets[i];
                if (t.effectiveTarget) targetByIndex[t.index] = t;
            }

            var softMask = new float[vCount];
            var weldMaskA = new float[analysis.weldedCount];
            var weldMaskB = new float[analysis.weldedCount];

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
                    if (useEye && !useMouth && analysis.isEyeball[v]) continue;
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

                BuildPerVertexSoftMask(tmpVB, maxTargetMag, comp, analysis, useEye, useMouth, weldMaskA, weldMaskB, softMask);

                float maxFrameW = src.GetBlendShapeFrameWeight(s, fc - 1);
                if (Mathf.Abs(maxFrameW) <= 1e-4f) maxFrameW = 100f;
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

                        Vector3 compV, compN, compT;
                        if (useEye && !useMouth)
                        {
                            compV = modEyeV[v]; compN = modEyeN[v]; compT = modEyeT[v];
                        }
                        else if (useMouth && !useEye)
                        {
                            compV = modMouthV[v]; compN = modMouthN[v]; compT = modMouthT[v];
                        }
                        else
                        {
                            bool inMouth = analysis.mouthMask[v] > analysis.eyelidMask[v];
                            compV = inMouth ? modMouthV[v] : modEyeV[v];
                            compN = inMouth ? modMouthN[v] : modEyeN[v];
                            compT = inMouth ? modMouthT[v] : modEyeT[v];
                        }

                        float k = m * fScale;
                        tmpVA[v] -= compV * k;
                        tmpNA[v] -= compN * k;
                        tmpTA[v] -= compT * k;
                    }

                    if (useEye && comp.eyeballPenetrationGuard && analysis.hasEyeCenters && fScale > 0.25f)
                    {
                        ApplyEyeballPenetrationGuard(baseVerts, modEyeV, bakedBase, tmpVA, softMask, comp.eyeballMargin, analysis, eyes);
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

        static void BuildPerVertexSoftMask(Vector3[] targetDelta, float maxMag, MacaronFaceFix comp,
            FaceFixAnalysis analysis, bool useEye, bool useMouth, float[] weldA, float[] weldB, float[] outMask)
        {
            float eps0 = Mathf.Max(1e-5f * analysis.localUnitsPerMeter, 0.03f * maxMag);
            float eps1 = Mathf.Max(eps0 + 1e-5f * analysis.localUnitsPerMeter, 0.18f * maxMag);
            float retractThresh = analysis.hasEyeCenters
                ? 0.55f * Mathf.Max(analysis.leftEyeRadius, analysis.rightEyeRadius)
                : (0.008f * analysis.localUnitsPerMeter);

            Array.Clear(weldA, 0, weldA.Length);
            for (int u = 0; u < analysis.weldedCount; u++)
            {
                var vList = analysis.weldToVertices[u];
                float best = 0f;
                for (int j = 0; j < vList.Count; j++)
                {
                    int v = vList[j];
                    if (useEye && !useMouth && analysis.isEyeball[v]) continue;
                    float mag = targetDelta[v].magnitude;
                    float m = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(eps0, eps1, mag));
                    if (useEye)
                    {
                        float fwdProj = Vector3.Dot(targetDelta[v], analysis.headForward);
                        if (fwdProj < -retractThresh)
                        {
                            float damp = 1f - Mathf.Clamp01((-fwdProj - retractThresh) / retractThresh);
                            m *= damp;
                        }
                    }
                    if (m > best) best = m;
                }
                weldA[u] = best;
            }

            int rings = Mathf.Clamp(comp.maskSmoothRings, 0, 4);
            for (int r = 0; r < rings; r++)
            {
                for (int u = 0; u < analysis.weldedCount; u++)
                {
                    if (weldA[u] >= 0.99f) { weldB[u] = 1f; continue; }
                    var nbrs = analysis.weldNeighbors[u];
                    if (nbrs.Count == 0) { weldB[u] = weldA[u]; continue; }
                    float sum = weldA[u];
                    for (int k = 0; k < nbrs.Count; k++) sum += weldA[nbrs[k]];
                    float avg = sum / (nbrs.Count + 1);
                    weldB[u] = Mathf.Max(weldA[u], avg * 0.85f);
                }
                Array.Copy(weldB, weldA, weldA.Length);
            }

            for (int v = 0; v < outMask.Length; v++)
            {
                if (useEye && !useMouth && analysis.isEyeball[v]) outMask[v] = 0f;
                else outMask[v] = weldA[analysis.vertexToWeld[v]];
            }
        }

        struct EyeSpheres
        {
            public Vector3 leftCenter, rightCenter;
            public float leftRadius, rightRadius;
        }

        // Moves each eye sphere by the mean displacement of its eyeball vertices and scales its radius by how much their
        // mean distance from the center changed. disp = the modifier offsets the open pose carries (baked into baseVerts
        // in BakeBase mode, live on the renderer otherwise). Unmoved eyes keep the analysis spheres exactly.
        static EyeSpheres ShiftEyeSpheres(Vector3[] baseVerts, Vector3[] disp, bool dispBaked, FaceFixAnalysis analysis)
        {
            var e = new EyeSpheres
            {
                leftCenter = analysis.leftEyeCenter, rightCenter = analysis.rightEyeCenter,
                leftRadius = analysis.leftEyeRadius, rightRadius = analysis.rightEyeRadius
            };
            if (!analysis.hasEyeCenters || analysis.isEyeball == null) return e;

            Vector3 sumDL = Vector3.zero, sumDR = Vector3.zero;
            int cntL = 0, cntR = 0;
            float moveEps = 1e-6f * analysis.localUnitsPerMeter;
            bool anyMoved = false;
            for (int v = 0; v < baseVerts.Length; v++)
            {
                if (!analysis.isEyeball[v]) continue;
                Vector3 orig = dispBaked ? baseVerts[v] - disp[v] : baseVerts[v];
                bool left = Vector3.SqrMagnitude(orig - e.leftCenter) <= Vector3.SqrMagnitude(orig - e.rightCenter);
                if (left) { sumDL += disp[v]; cntL++; } else { sumDR += disp[v]; cntR++; }
                if (disp[v].sqrMagnitude > moveEps * moveEps) anyMoved = true;
            }
            if (!anyMoved) return e;

            Vector3 newL = cntL > 0 ? e.leftCenter + sumDL / cntL : e.leftCenter;
            Vector3 newR = cntR > 0 ? e.rightCenter + sumDR / cntR : e.rightCenter;
            float oldSumL = 0f, newSumL = 0f, oldSumR = 0f, newSumR = 0f;
            for (int v = 0; v < baseVerts.Length; v++)
            {
                if (!analysis.isEyeball[v]) continue;
                Vector3 orig = dispBaked ? baseVerts[v] - disp[v] : baseVerts[v];
                Vector3 moved = orig + disp[v];
                bool left = Vector3.SqrMagnitude(orig - e.leftCenter) <= Vector3.SqrMagnitude(orig - e.rightCenter);
                if (left) { oldSumL += Vector3.Distance(orig, e.leftCenter); newSumL += Vector3.Distance(moved, newL); }
                else { oldSumR += Vector3.Distance(orig, e.rightCenter); newSumR += Vector3.Distance(moved, newR); }
            }
            // Clamped: a modifier that collapses or blows up the eyeball is not a size change to follow.
            if (oldSumL > 1e-8f) e.leftRadius *= Mathf.Clamp(newSumL / oldSumL, 0.5f, 2f);
            if (oldSumR > 1e-8f) e.rightRadius *= Mathf.Clamp(newSumR / oldSumR, 0.5f, 2f);
            e.leftCenter = newL;
            e.rightCenter = newR;
            return e;
        }

        static void ApplyEyeballPenetrationGuard(Vector3[] baseVerts, Vector3[] modEyeV, bool bakedBase,
            Vector3[] frameV, float[] softMask, float marginMeters, FaceFixAnalysis analysis, EyeSpheres eyes)
        {
            float margin = marginMeters * analysis.localUnitsPerMeter;
            float openGuardPad = 1e-4f * analysis.localUnitsPerMeter;

            for (int v = 0; v < baseVerts.Length; v++)
            {
                if (analysis.isEyeball[v] || softMask[v] <= 0.05f) continue;

                // In NonDestructive mode, active scene modifiers remain live on SMR, so open position includes modEyeV[v].
                Vector3 pOpen = bakedBase ? baseVerts[v] : (baseVerts[v] + modEyeV[v]);
                float dL2 = Vector3.SqrMagnitude(pOpen - eyes.leftCenter);
                float dR2 = Vector3.SqrMagnitude(pOpen - eyes.rightCenter);
                bool useLeft = dL2 <= dR2;
                Vector3 c = useLeft ? eyes.leftCenter : eyes.rightCenter;
                float r = useLeft ? eyes.leftRadius : eyes.rightRadius;

                float openDist = Vector3.Distance(pOpen, c);
                if (openDist > r * 2.5f) continue;

                float safeR = Mathf.Min(r + margin, Mathf.Max(r * 0.85f, openDist - openGuardPad));
                Vector3 pClosed = pOpen + frameV[v];
                Vector3 dir = pClosed - c;
                float dist = dir.magnitude;
                if (dist >= safeR || dist <= 1e-6f * analysis.localUnitsPerMeter) continue;

                if (Vector3.Dot(dir, analysis.headForward) < -0.35f * r) continue;

                Vector3 pushed = c + dir * (safeR / dist);
                frameV[v] = pushed - pOpen;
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
