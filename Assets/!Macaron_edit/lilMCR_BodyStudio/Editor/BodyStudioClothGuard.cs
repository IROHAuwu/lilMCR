using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Last steps of the cloth fit, shared by the build solver and the scene preview so both keep a garment in one piece.
    /// </summary>
    internal static class BodyClothGuard
    {
        public const float MaxKeptDepth = 0.015f;        // cloth that sat deeper in the skin at rest is not held by it
        private const int SlopeGuardIters = 48;
        private const int SlopeGuardExtraIters = 144;    // only spent where a dense mesh has to spread a large difference
        private const float MaxDisplacementSlope = 0.8f;
        private const float ContactInvMass = 0.25f;
        private const int FlipSmoothPasses = 24;
        private const float LinkedLayerSlack = 0.0015f;

        /// <summary>
        /// Turns raw displacements into ones that keep the garment whole: limits them against each other, then moves the rigid
        /// pieces with the cloth they sit on.
        /// </summary>
        public static void KeepInOnePiece(
            BodyClothGraph graph,
            int[] allTris,
            Vector3[] weldRestPos,
            Vector3[] weldPostPos,
            float[] weldOrigDist,
            float[] signedGap,
            Vector3[] weldNormal,
            BodyClothSettings settings,
            Vector3[] u)
        {
            ApplyDisplacementSlopeGuard(graph, allTris, weldPostPos, signedGap, weldNormal, settings.maxEdgeStrain, u);
            ApplyRigidIslandsKabsch(graph, weldRestPos, weldPostPos, weldOrigDist, signedGap, weldNormal, settings.dCap, u);

            // A locked part of a connected garment now stands at its own height, so the cloth sewn to it has to follow.
            if (graph.HasSewnRigidPiece)
                ApplyDisplacementSlopeGuard(graph, allTris, weldPostPos, signedGap, weldNormal, settings.maxEdgeStrain, u);
        }

        /// <summary>What the rigid pieces of a garment need from its rest pose. Valid for one array of rest positions.</summary>
        internal sealed class RigidPieces
        {
            public Vector3[] WeldRestPos;
            public int[][] PatchWelds;        // per island: the cloth it sits on, null for an island without a host
            public float[][] PatchWeights;
        }

        private static RigidPieces CollectRigidPieces(BodyClothGraph graph, Vector3[] weldRestPos)
        {
            RigidPieces pieces = graph.RigidPieces;
            if (pieces != null && pieces.WeldRestPos == weldRestPos) return pieces;

            int islandCount = graph.RigidIslands.Count;
            pieces = new RigidPieces { WeldRestPos = weldRestPos, PatchWelds = new int[islandCount][], PatchWeights = new float[islandCount][] };

            // Soft welds sorted along the longest side, so that each piece only looks at a slice of the garment.
            var soft = new List<int>(graph.WeldCount);
            Vector3 min = Vector3.positiveInfinity;
            Vector3 max = Vector3.negativeInfinity;
            for (int w = 0; w < graph.WeldCount; w++)
            {
                if (graph.IsWeldRigid[w]) continue;
                soft.Add(w);
                min = Vector3.Min(min, weldRestPos[w]);
                max = Vector3.Max(max, weldRestPos[w]);
            }
            if (soft.Count >= 3)
            {
                Vector3 size = max - min;
                int axis = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);
                int[] order = soft.ToArray();
                var along = new float[order.Length];
                for (int i = 0; i < order.Length; i++) along[i] = weldRestPos[order[i]][axis];
                Array.Sort(along, order);

                for (int idx = 0; idx < islandCount; idx++)
                {
                    int[] island = graph.RigidIslands[idx];
                    if (island == null || island.Length < 2) continue;
                    pieces.PatchWelds[idx] = FindHostPatch(island, weldRestPos, order, along, axis, out pieces.PatchWeights[idx]);
                }
            }
            graph.RigidPieces = pieces;
            return pieces;
        }

        // The soft cloth around the point nearest to a small piece (button, buckle, stud), in ascending order. Null: it has none.
        private static int[] FindHostPatch(int[] island, Vector3[] weldRestPos, int[] order, float[] along, int axis, out float[] weights)
        {
            weights = null;
            Vector3 center = Vector3.zero;
            for (int k = 0; k < island.Length; k++) center += weldRestPos[island[k]];
            center /= island.Length;
            float radiusSq = 0f;
            for (int k = 0; k < island.Length; k++) radiusSq = Mathf.Max(radiusSq, (weldRestPos[island[k]] - center).sqrMagnitude);
            float radius = Mathf.Sqrt(radiusSq);
            if (radius > 0.08f) return null;

            const float margin = 1e-5f;    // for rounding
            float reach = Mathf.Max(radius + 0.025f, 0.04f);
            int host = -1;
            float hostDistSq = reach * reach;
            for (int i = LowerBound(along, center[axis] - reach - margin); i < order.Length && along[i] <= center[axis] + reach + margin; i++)
            {
                float dSq = (weldRestPos[order[i]] - center).sqrMagnitude;
                if (dSq > hostDistSq || (dSq == hostDistSq && host >= 0 && order[i] > host)) continue;
                hostDistSq = dSq;
                host = order[i];
            }
            if (host < 0) return null;

            Vector3 hostPos = weldRestPos[host];
            float patchRadius = Mathf.Max(radius * 1.8f, 0.025f);
            var patch = new List<int>(64);
            for (int i = LowerBound(along, hostPos[axis] - patchRadius - margin); i < order.Length && along[i] <= hostPos[axis] + patchRadius + margin; i++)
            {
                if ((weldRestPos[order[i]] - hostPos).sqrMagnitude <= patchRadius * patchRadius) patch.Add(order[i]);
            }
            patch.Sort();

            float sigma = 0.5f * patchRadius;
            float inv2SigmaSq = 1f / Mathf.Max(1e-8f, 2f * sigma * sigma);
            weights = new float[patch.Count];
            for (int i = 0; i < weights.Length; i++) weights[i] = Mathf.Exp(-(weldRestPos[patch[i]] - hostPos).sqrMagnitude * inv2SigmaSq);
            return patch.ToArray();
        }

        private static int LowerBound(float[] sorted, float value)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid] < value) lo = mid + 1;
                else hi = mid;
            }
            return lo;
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
            RigidPieces pieces = CollectRigidPieces(graph, weldRestPos);

            for (int idx = 0; idx < graph.RigidIslands.Count; idx++)
            {
                int[] island = graph.RigidIslands[idx];
                if (island == null || island.Length < 2) continue;

                float maxIslandGap = 0f;
                for (int k = 0; k < island.Length; k++)
                {
                    int w = island[k];
                    if (weldOrigDist[w] > 0f && signedGap[w] > maxIslandGap)
                        maxIslandGap = signedGap[w];
                }

                // Case 1: Small rigid accessory (button/buckle/stud) tethered to its host cloth patch.
                int[] patchWelds = pieces.PatchWelds[idx];
                if (patchWelds != null)
                {
                    float[] patchWeights = pieces.PatchWeights[idx];
                    Vector3 pHostBar = Vector3.zero;
                    Vector3 qHostBar = Vector3.zero;
                    float wHostSum = 0f;
                    float maxHostDispSq = 0f;
                    for (int i = 0; i < patchWelds.Length; i++)
                    {
                        float wt = patchWeights[i];
                        Vector3 p = weldPostPos[patchWelds[i]];
                        Vector3 d = u[patchWelds[i]];
                        if (d.sqrMagnitude > maxHostDispSq) maxHostDispSq = d.sqrMagnitude;
                        pHostBar += p * wt;
                        qHostBar += (p + d) * wt;
                        wHostSum += wt;
                    }

                    if (maxHostDispSq <= 1e-12f && maxIslandGap <= 1e-6f)
                    {
                        for (int k = 0; k < island.Length; k++) u[island[k]] = Vector3.zero;
                        continue;
                    }

                    pHostBar /= wHostSum;
                    qHostBar /= wHostSum;

                    Quaternion rotHost = Quaternion.identity;
                    if (patchWelds.Length >= 3)
                    {
                        Matrix4x4 H = new Matrix4x4();
                        for (int i = 0; i < patchWelds.Length; i++)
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

            // H = sum dq * dp^T and trace(R * H) = sum dq^T R dp, so N is built from the entries of transpose(H).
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

        // Limits how fast the displacement may change along the cloth: |u[a] - u[b]| <= limit * edge length. Bounding the
        // difference instead of the edge length covers stretching, squashing and shearing in one constraint, so contacts that
        // disagree (two legs, both sides of a fold, a skipped neighbour) end in a smooth slope instead of a tear.
        // Contacts are kept while the slopes form and are released towards the end: the shape has the last word.
        public static void ApplyDisplacementSlopeGuard(
            BodyClothGraph graph,
            int[] allTris,
            Vector3[] weldPostPos,
            float[] signedGap,
            Vector3[] weldNormal,
            float maxEdgeStrain,
            Vector3[] u)
        {
            float limit = Mathf.Clamp(maxEdgeStrain - 1f, 0.05f, MaxDisplacementSlope);
            var maxDiff = new float[graph.AdjNeighbors.Length];
            for (int a = 0; a < graph.WeldCount; a++)
            {
                int linkStart = graph.LinkStart != null ? graph.LinkStart[a] : int.MaxValue;
                for (int e = graph.AdjOffsets[a]; e < graph.AdjOffsets[a + 1]; e++)
                {
                    int b = graph.AdjNeighbors[e];
                    float len = Vector3.Distance(weldPostPos[a], weldPostPos[b]);
                    // Layers may slide a little on each other. A rigid piece already follows the cloth it sits on.
                    if (e >= linkStart)
                        len = graph.IsWeldRigid[a] != graph.IsWeldRigid[b] ? float.PositiveInfinity : Mathf.Max(len, LinkedLayerSlack);
                    maxDiff[e] = len * limit;
                }
            }

            // Rows and triangles are looked at again only after one of their corners moved. The outcome is the same as with full sweeps.
            var dirtyRow = new bool[graph.WeldCount];
            var movedCorner = new bool[graph.WeldCount];
            for (int w = 0; w < graph.WeldCount; w++) dirtyRow[w] = movedCorner[w] = true;

            for (int it = 0; it < SlopeGuardIters + SlopeGuardExtraIters; it++)
            {
                if (!LimitSlopes(graph, maxDiff, signedGap, (it & 1) == 0, dirtyRow, movedCorner, u)) break;

                float keep = 1f - 2f * (it + 1) / SlopeGuardIters;
                if (keep <= 0f) continue;
                for (int w = 0; w < graph.WeldCount; w++)
                {
                    if (graph.IsWeldRigid[w]) continue;
                    float need = signedGap[w] - Vector3.Dot(u[w], weldNormal[w]);
                    if (need <= 0f) continue;
                    u[w] += weldNormal[w] * (need * keep);
                    MarkMoved(graph, w, dirtyRow, movedCorner);
                }
            }

            // Slivers can flip within the slope limit. A triangle whose corners move alike cannot, so those corners take the
            // average displacement around them. Scaling them towards zero would tear them off neighbours that keep moving.
            int[] weldTris = CollectWeldTriangles(graph, allTris, weldPostPos);
            var mark = new bool[graph.WeldCount];
            var flippedTri = new bool[weldTris.Length / 3];
            var marked = new List<int>();
            var smoothed = new List<Vector3>();
            for (int pass = 0; pass < FlipSmoothPasses; pass++)
            {
                CollectFlippedCorners(weldTris, weldPostPos, u, movedCorner, flippedTri, mark, marked);
                if (marked.Count == 0) return;

                smoothed.Clear();
                for (int i = 0; i < marked.Count; i++)
                {
                    int w = marked[i];
                    int start = graph.AdjOffsets[w];
                    int end = graph.AdjOffsets[w + 1];
                    Vector3 sum = u[w];
                    for (int e = start; e < end; e++) sum += u[graph.AdjNeighbors[e]];
                    smoothed.Add(sum / (end - start + 1));
                }
                for (int i = 0; i < marked.Count; i++)
                {
                    int w = marked[i];
                    mark[w] = false;
                    if (graph.IsWeldRigid[w]) continue;
                    u[w] = smoothed[i];
                    MarkMoved(graph, w, dirtyRow, movedCorner);
                }
                marked.Clear();
                for (int it = 0; it < 4; it++)
                {
                    if (!LimitSlopes(graph, maxDiff, signedGap, (it & 1) == 0, dirtyRow, movedCorner, u)) break;
                }
            }
        }

        private static void MarkMoved(BodyClothGraph graph, int w, bool[] dirtyRow, bool[] movedCorner)
        {
            movedCorner[w] = true;
            dirtyRow[w] = true;
            int end = graph.AdjOffsets[w + 1];
            for (int e = graph.AdjOffsets[w]; e < end; e++) dirtyRow[graph.AdjNeighbors[e]] = true;
        }

        // One Gauss-Seidel sweep. Returns whether an edge was clearly over its limit.
        private static bool LimitSlopes(
            BodyClothGraph graph, float[] maxDiff, float[] signedGap, bool forward, bool[] dirtyRow, bool[] movedCorner, Vector3[] u)
        {
            int wc = graph.WeldCount;
            int[] offsets = graph.AdjOffsets;
            int[] neighbors = graph.AdjNeighbors;
            bool[] rigid = graph.IsWeldRigid;
            bool exceeded = false;
            for (int i = 0; i < wc; i++)
            {
                int a = forward ? i : wc - 1 - i;
                if (!dirtyRow[a]) continue;
                dirtyRow[a] = false;
                float invMa = rigid[a] ? 0f : (signedGap[a] > 0f ? ContactInvMass : 1f);
                int end = offsets[a + 1];
                Vector3 ua = u[a];
                bool aMoved = false;
                for (int e = offsets[a]; e < end; e++)
                {
                    int b = neighbors[e];
                    if (b <= a) continue;
                    Vector3 ub = u[b];
                    float dx = ub.x - ua.x, dy = ub.y - ua.y, dz = ub.z - ua.z;
                    float sq = dx * dx + dy * dy + dz * dz;
                    float allowed = maxDiff[e];
                    if (sq <= allowed * allowed + 1e-14f) continue;

                    float invMb = rigid[b] ? 0f : (signedGap[b] > 0f ? ContactInvMass : 1f);
                    float invSum = invMa + invMb;
                    if (invSum <= 0f) continue;

                    float mag = Mathf.Sqrt(sq);
                    if (mag > allowed * 1.05f + 1e-6f) exceeded = true;
                    Vector3 corr = new Vector3(dx, dy, dz) * ((mag - allowed) / (mag * invSum));
                    if (invMa > 0f)
                    {
                        ua += corr * invMa;
                        aMoved = true;
                    }
                    if (invMb > 0f)
                    {
                        u[b] = ub - corr * invMb;
                        MarkMoved(graph, b, dirtyRow, movedCorner);
                    }
                }
                if (!aMoved) continue;
                u[a] = ua;
                MarkMoved(graph, a, dirtyRow, movedCorner);
            }
            return exceeded;
        }

        private static int[] CollectWeldTriangles(BodyClothGraph graph, int[] allTris, Vector3[] weldPostPos)
        {
            var kept = new List<int>(allTris.Length);
            for (int t = 0; t + 2 < allTris.Length; t += 3)
            {
                int a = graph.VertToWeld[allTris[t]];
                int b = graph.VertToWeld[allTris[t + 1]];
                int c = graph.VertToWeld[allTris[t + 2]];
                if (a == b || b == c || c == a) continue;
                if (Vector3.Cross(weldPostPos[b] - weldPostPos[a], weldPostPos[c] - weldPostPos[a]).sqrMagnitude <= 1e-16f) continue;
                kept.Add(a);
                kept.Add(b);
                kept.Add(c);
            }
            return kept.ToArray();
        }

        // movedCorner says which triangles need a new look and is cleared; flippedTri keeps the answer of the others.
        private static void CollectFlippedCorners(
            int[] weldTris,
            Vector3[] weldPostPos,
            Vector3[] u,
            bool[] movedCorner,
            bool[] flippedTri,
            bool[] mark,
            List<int> marked)
        {
            for (int t = 0; t < flippedTri.Length; t++)
            {
                int a = weldTris[t * 3], b = weldTris[t * 3 + 1], c = weldTris[t * 3 + 2];
                if (movedCorner[a] || movedCorner[b] || movedCorner[c])
                {
                    Vector3 pa = weldPostPos[a], pb = weldPostPos[b], pc = weldPostPos[c];
                    Vector3 nBefore = Vector3.Cross(pb - pa, pc - pa);
                    Vector3 qa = pa + u[a], qb = pb + u[b], qc = pc + u[c];
                    Vector3 nAfter = Vector3.Cross(qb - qa, qc - qa);
                    flippedTri[t] = nAfter.sqrMagnitude <= 1e-16f || Vector3.Dot(nBefore, nAfter) < 0f;
                }
                if (!flippedTri[t]) continue;

                if (!mark[a]) { mark[a] = true; marked.Add(a); }
                if (!mark[b]) { mark[b] = true; marked.Add(b); }
                if (!mark[c]) { mark[c] = true; marked.Add(c); }
            }
            Array.Clear(movedCorner, 0, movedCorner.Length);
        }
    }
}
