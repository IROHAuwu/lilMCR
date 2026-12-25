using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Edit-time 4-kernel GPU Compute Shader clothing preview solver with grow-only buffer reuse,
    /// automatic VRAM cleanup on Dispose/AssemblyReload, and throttled CPU fallback.
    /// </summary>
    [InitializeOnLoad]
    public sealed class BodyStudioPreviewGPU : IDisposable
    {
        private const string ComputeShaderGuid = "669be40b23684bb5bc5c63fdcdd5cfda";
        private const string ComputeShaderName = "BodyStudioPreview";
        private const string HeatmapShaderGuid = "a8d8adf1364241f7ac1df3bc8366c13c";
        private const string HeatmapShaderAssetName = "BodyStudioHeatmapPreview";
        public const string HeatmapShaderName = "Hidden/Macaron/BodyStudioHeatmapPreview";
        public const string HeatmapEstimateLabel = "GPU Jacobi Preview Estimate";
        internal const int HeatmapUvChannel = 7;

        public enum HeatmapMode
        {
            Off = 0,
            Clearance = 1,
            Strain = 2,
            Combined = 3,
        }

        public struct HeatmapStats
        {
            public int EvaluatedRendererCount;
            public int EvaluatedVertexCount;
            public int PenetrationVertexCount;
            public int NearContactVertexCount;
            public int HighStrainVertexCount;
            public float MinSignedClearanceMeters;
            public float MaxEdgeStrain;
            public bool UsedCpuFallback;
        }

        private const int HashTableSize = 131072; // 2^17
        private const uint HashMask = HashTableSize - 1u;
        private const int HashNodeStride = 8; // uint triIndex + uint nextNode
        private const int HashCounterLength = 2; // [0] = raw attempted node count, [1] = overflow flag
        private const int MinHashNodes = 4096;
        private const int HashNodeAlign = 4096;
        private const int MaxCellsPerTri = 27; // K1 clamps triangle cell span to at most 3x3x3.
        private const int MinCellsPerTriMultiplier = 12;
        private const double HashNodeSafetyFactor = 1.5;
        private const int MaxSampleTriangles = 1024;
        private const int AbsoluteMaxHashNodes = 16 * 1024 * 1024; // 128 MB at 8 bytes/node
        private const double OverflowCheckIntervalSeconds = 0.5;
        private const int SmoothIterations = 4;
        private const float RigidClearanceOffset = 10f; // real clearances stay within a few centimeters; same value in the compute shader

        private const string HeatmapBufferKeyword = "_MCR_HEATMAP_BUFFER";
        private static readonly HashSet<BodyStudioPreviewGPU> ActiveInstances = new HashSet<BodyStudioPreviewGPU>();
        public static event Action HashPoolExpanded;
        public static event Action HeatmapStateChanged;
        private static readonly Dictionary<int, SkeletonDragCacheEntry> s_skelDragCache = new Dictionary<int, SkeletonDragCacheEntry>();
        private static readonly Dictionary<int, RendererHeatmapCacheEntry> s_rendererHeatmapStats = new Dictionary<int, RendererHeatmapCacheEntry>();
        private static ComputeShader s_cachedShader;
        private static Shader s_cachedHeatmapShader;

        private sealed class RendererHeatmapCacheEntry
        {
            public Vector2[] Samples;
            public int VertexCount;
            public int PenetrationVertexCount;
            public float MinSignedClearanceMeters;
            public float MaxEdgeStrain;
            public bool UsedCpuFallback;
            public float CachedNearContactMeters = -1f;
            public float CachedStrainCritThreshold = -1f;
            public int CachedNearContactVertexCount;
            public int CachedHighStrainVertexCount;
        }

        private static HeatmapMode s_heatmapMode = HeatmapMode.Off;
        private static HeatmapMode s_lastNonOffHeatmapMode = HeatmapMode.Combined;
        private static float s_heatmapNearContactMeters = 0.002f;
        private static float s_heatmapSafeClearanceMeters = 0.006f;
        private static float s_heatmapMaxPenetrationMeters = 0.005f;
        private static float s_heatmapStrainWarnThreshold = 0.10f;
        private static float s_heatmapStrainCritThreshold = 0.35f;
        private static bool s_heatmapDepthBiasEnabled = true;

        private static readonly int PropHeatmapMode = Shader.PropertyToID("_HeatmapMode");
        private static readonly int PropNearContactMeters = Shader.PropertyToID("_NearContactMeters");
        private static readonly int PropSafeClearanceMeters = Shader.PropertyToID("_SafeClearanceMeters");
        private static readonly int PropMaxPenetrationMeters = Shader.PropertyToID("_MaxPenetrationMeters");
        private static readonly int PropStrainWarn = Shader.PropertyToID("_StrainWarn");
        private static readonly int PropStrainCrit = Shader.PropertyToID("_StrainCrit");
        private static readonly int PropDepthBiasEnable = Shader.PropertyToID("_DepthBiasEnable");
        private static readonly int PropUseHeatmapBuffer = Shader.PropertyToID("_UseHeatmapBuffer");
        private static readonly int PropHeatmapBufferCount = Shader.PropertyToID("_HeatmapBufferCount");
        private static readonly int PropHeatmapBuffer = Shader.PropertyToID("_HeatmapBuffer");

        public static HeatmapMode CurrentHeatmapMode
        {
            get => s_heatmapMode;
            set => SetHeatmapMode(value);
        }

        public static bool HeatmapEnabled => s_heatmapMode != HeatmapMode.Off;

        public static float HeatmapNearContactMeters
        {
            get => s_heatmapNearContactMeters;
            set
            {
                float clamped = Mathf.Clamp(value, 0.0002f, 0.05f);
                if (Mathf.Abs(s_heatmapNearContactMeters - clamped) <= 1e-6f) return;
                s_heatmapNearContactMeters = clamped;
                if (s_heatmapSafeClearanceMeters < clamped + 0.0005f)
                    s_heatmapSafeClearanceMeters = clamped + 0.0005f;
                NotifyHeatmapStateChanged();
            }
        }

        public static float HeatmapSafeClearanceMeters
        {
            get => s_heatmapSafeClearanceMeters;
            set
            {
                float clamped = Mathf.Clamp(value, s_heatmapNearContactMeters + 0.0005f, 0.15f);
                if (Mathf.Abs(s_heatmapSafeClearanceMeters - clamped) <= 1e-6f) return;
                s_heatmapSafeClearanceMeters = clamped;
                NotifyHeatmapStateChanged();
            }
        }

        public static float HeatmapMaxPenetrationMeters
        {
            get => s_heatmapMaxPenetrationMeters;
            set
            {
                float clamped = Mathf.Clamp(value, 0.0005f, 0.05f);
                if (Mathf.Abs(s_heatmapMaxPenetrationMeters - clamped) <= 1e-6f) return;
                s_heatmapMaxPenetrationMeters = clamped;
                NotifyHeatmapStateChanged();
            }
        }

        public static float HeatmapStrainWarnThreshold
        {
            get => s_heatmapStrainWarnThreshold;
            set
            {
                float clamped = Mathf.Clamp(value, 0.01f, 2.0f);
                if (Mathf.Abs(s_heatmapStrainWarnThreshold - clamped) <= 1e-6f) return;
                s_heatmapStrainWarnThreshold = clamped;
                if (s_heatmapStrainCritThreshold < clamped + 0.02f)
                    s_heatmapStrainCritThreshold = clamped + 0.02f;
                NotifyHeatmapStateChanged();
            }
        }

        public static float HeatmapStrainCritThreshold
        {
            get => s_heatmapStrainCritThreshold;
            set
            {
                float clamped = Mathf.Clamp(value, s_heatmapStrainWarnThreshold + 0.02f, 3.0f);
                if (Mathf.Abs(s_heatmapStrainCritThreshold - clamped) <= 1e-6f) return;
                s_heatmapStrainCritThreshold = clamped;
                NotifyHeatmapStateChanged();
            }
        }

        public static bool HeatmapDepthBiasEnabled
        {
            get => s_heatmapDepthBiasEnabled;
            set
            {
                if (s_heatmapDepthBiasEnabled == value) return;
                s_heatmapDepthBiasEnabled = value;
                NotifyHeatmapStateChanged();
            }
        }

        // Global combined stats across all cached preview renderers (including NDMF proxies).
        public static HeatmapStats LastHeatmapStats => ComputeCombinedHeatmapStats();

        public static void SetHeatmapMode(HeatmapMode mode)
        {
            if (!Enum.IsDefined(typeof(HeatmapMode), mode))
                mode = HeatmapMode.Off;
            if (s_heatmapMode == mode) return;
            s_heatmapMode = mode;
            if (mode != HeatmapMode.Off)
                s_lastNonOffHeatmapMode = mode;
            else
                s_rendererHeatmapStats.Clear();
            NotifyHeatmapStateChanged();
        }

        public static void SetHeatmapEnabled(bool enabled)
        {
            if (enabled)
            {
                if (s_heatmapMode == HeatmapMode.Off)
                    SetHeatmapMode(s_lastNonOffHeatmapMode != HeatmapMode.Off ? s_lastNonOffHeatmapMode : HeatmapMode.Combined);
            }
            else
            {
                SetHeatmapMode(HeatmapMode.Off);
            }
        }

        public static void ResetHeatmapThresholds()
        {
            s_heatmapNearContactMeters = 0.002f;
            s_heatmapSafeClearanceMeters = 0.006f;
            s_heatmapMaxPenetrationMeters = 0.005f;
            s_heatmapStrainWarnThreshold = 0.10f;
            s_heatmapStrainCritThreshold = 0.35f;
            s_heatmapDepthBiasEnabled = true;
            NotifyHeatmapStateChanged();
        }

        public static void RequestHeatmapRefresh()
        {
            NotifyHeatmapStateChanged();
        }

        public static string GetHeatmapStatusSummary()
        {
            if (!HeatmapEnabled) return string.Empty;
            HeatmapStats stats = ComputeCombinedHeatmapStats();
            if (stats.EvaluatedRendererCount <= 0 || stats.EvaluatedVertexCount <= 0)
                return HeatmapEstimateLabel;

            string minClearMm = (stats.MinSignedClearanceMeters * 1000f).ToString("0.0", CultureInfo.InvariantCulture);
            string maxStrainPct = (stats.MaxEdgeStrain * 100f).ToString("0.0", CultureInfo.InvariantCulture);
            return string.Concat(
                HeatmapEstimateLabel,
                " | Pen: ",
                stats.PenetrationVertexCount.ToString(CultureInfo.InvariantCulture),
                ", Near: ",
                stats.NearContactVertexCount.ToString(CultureInfo.InvariantCulture),
                " (min ",
                minClearMm,
                " mm) | High Strain: ",
                stats.HighStrainVertexCount.ToString(CultureInfo.InvariantCulture),
                " (max ",
                maxStrainPct,
                "%)");
        }

        public static Shader LoadHeatmapShader()
        {
            if (s_cachedHeatmapShader != null) return s_cachedHeatmapShader;

            s_cachedHeatmapShader = Shader.Find(HeatmapShaderName);
            if (s_cachedHeatmapShader != null) return s_cachedHeatmapShader;

            string path = AssetDatabase.GUIDToAssetPath(HeatmapShaderGuid);
            if (!string.IsNullOrEmpty(path))
                s_cachedHeatmapShader = AssetDatabase.LoadAssetAtPath<Shader>(path);

            if (s_cachedHeatmapShader == null)
            {
                string[] guids = AssetDatabase.FindAssets(HeatmapShaderAssetName + " t:Shader");
                for (int i = 0; i < guids.Length; i++)
                {
                    string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (p.EndsWith("/BodyStudioHeatmapPreview.shader", StringComparison.OrdinalIgnoreCase))
                    {
                        s_cachedHeatmapShader = AssetDatabase.LoadAssetAtPath<Shader>(p);
                        if (s_cachedHeatmapShader != null) break;
                    }
                }
            }
            return s_cachedHeatmapShader;
        }

        internal static void SyncHeatmapMaterialProperties(Material mat, ComputeBuffer heatmapBuffer = null, int bufferCount = 0)
        {
            if (mat == null) return;
            mat.SetInt(PropHeatmapMode, (int)s_heatmapMode);
            mat.SetFloat(PropNearContactMeters, s_heatmapNearContactMeters);
            mat.SetFloat(PropSafeClearanceMeters, s_heatmapSafeClearanceMeters);
            mat.SetFloat(PropMaxPenetrationMeters, s_heatmapMaxPenetrationMeters);
            mat.SetFloat(PropStrainWarn, s_heatmapStrainWarnThreshold);
            mat.SetFloat(PropStrainCrit, s_heatmapStrainCritThreshold);
            mat.SetFloat(PropDepthBiasEnable, s_heatmapDepthBiasEnabled ? 1f : 0f);

            if (heatmapBuffer != null && heatmapBuffer.IsValid() && bufferCount > 0)
            {
                mat.EnableKeyword(HeatmapBufferKeyword);
                mat.SetFloat(PropUseHeatmapBuffer, 1f);
                mat.SetInt(PropHeatmapBufferCount, bufferCount);
                mat.SetBuffer(PropHeatmapBuffer, heatmapBuffer);
            }
            else
            {
                mat.DisableKeyword(HeatmapBufferKeyword);
                mat.SetFloat(PropUseHeatmapBuffer, 0f);
                mat.SetInt(PropHeatmapBufferCount, 0);
            }
        }

        internal static void RemoveRendererHeatmapStats(int rendererId)
        {
            if (rendererId != 0)
                s_rendererHeatmapStats.Remove(rendererId);
        }


        private static void RecordRendererHeatmapStats(int rendererId, Vector2[] hmData, int count, bool usedCpuFallback)
        {
            if (rendererId == 0 || hmData == null || count <= 0) return;

            if (s_rendererHeatmapStats.Count > 128 && !s_rendererHeatmapStats.ContainsKey(rendererId))
                s_rendererHeatmapStats.Clear();

            if (!s_rendererHeatmapStats.TryGetValue(rendererId, out RendererHeatmapCacheEntry entry) || entry == null)
            {
                entry = new RendererHeatmapCacheEntry();
                s_rendererHeatmapStats[rendererId] = entry;
            }

            if (entry.Samples == null || entry.Samples.Length < count)
                entry.Samples = new Vector2[count];
            Array.Copy(hmData, 0, entry.Samples, 0, count);

            int penCount = 0;
            int nearCount = 0;
            int highStrainCount = 0;
            float minClear = float.MaxValue;
            float maxStrain = 0f;
            float nearM = s_heatmapNearContactMeters;
            float critS = s_heatmapStrainCritThreshold;

            for (int i = 0; i < count; i++)
            {
                float c = hmData[i].x;
                float s = hmData[i].y;
                if (c < minClear) minClear = c;
                if (s > maxStrain) maxStrain = s;
                if (c < 0f) penCount++;
                else if (c <= nearM) nearCount++;
                if (s >= critS) highStrainCount++;
            }

            entry.VertexCount = count;
            entry.PenetrationVertexCount = penCount;
            entry.MinSignedClearanceMeters = minClear < float.MaxValue ? minClear : 0f;
            entry.MaxEdgeStrain = maxStrain;
            entry.UsedCpuFallback = usedCpuFallback;
            entry.CachedNearContactMeters = nearM;
            entry.CachedStrainCritThreshold = critS;
            entry.CachedNearContactVertexCount = nearCount;
            entry.CachedHighStrainVertexCount = highStrainCount;
        }

        private static void EnsureEntryThresholdCounts(RendererHeatmapCacheEntry entry, float nearM, float critS)
        {
            if (entry == null || entry.Samples == null || entry.VertexCount <= 0) return;
            if (Mathf.Abs(entry.CachedNearContactMeters - nearM) <= 1e-7f
                && Mathf.Abs(entry.CachedStrainCritThreshold - critS) <= 1e-7f)
            {
                return;
            }

            int nearCount = 0;
            int highStrainCount = 0;
            Vector2[] samples = entry.Samples;
            int n = Math.Min(entry.VertexCount, samples.Length);
            for (int i = 0; i < n; i++)
            {
                float c = samples[i].x;
                float s = samples[i].y;
                if (c >= 0f && c <= nearM) nearCount++;
                if (s >= critS) highStrainCount++;
            }

            entry.CachedNearContactMeters = nearM;
            entry.CachedStrainCritThreshold = critS;
            entry.CachedNearContactVertexCount = nearCount;
            entry.CachedHighStrainVertexCount = highStrainCount;
        }

        private static HeatmapStats ComputeCombinedHeatmapStats()
        {
            if (!HeatmapEnabled || s_rendererHeatmapStats.Count == 0)
                return default;

            HeatmapStats total = default;
            float minClear = float.MaxValue;
            float nearM = s_heatmapNearContactMeters;
            float critS = s_heatmapStrainCritThreshold;

            foreach (var kv in s_rendererHeatmapStats)
            {
                RendererHeatmapCacheEntry r = kv.Value;
                if (r == null || r.VertexCount <= 0) continue;
                EnsureEntryThresholdCounts(r, nearM, critS);
                total.EvaluatedRendererCount++;
                total.EvaluatedVertexCount += r.VertexCount;
                total.PenetrationVertexCount += r.PenetrationVertexCount;
                total.NearContactVertexCount += r.CachedNearContactVertexCount;
                total.HighStrainVertexCount += r.CachedHighStrainVertexCount;
                if (r.MinSignedClearanceMeters < minClear)
                    minClear = r.MinSignedClearanceMeters;
                if (r.MaxEdgeStrain > total.MaxEdgeStrain)
                    total.MaxEdgeStrain = r.MaxEdgeStrain;
                if (r.UsedCpuFallback)
                    total.UsedCpuFallback = true;
            }
            total.MinSignedClearanceMeters = minClear < float.MaxValue ? minClear : 0f;
            return total;
        }

        private static void NotifyHeatmapStateChanged()
        {
            HeatmapStateChanged?.Invoke();
            SceneView.RepaintAll();
        }

        private sealed class SkeletonDragCacheEntry
        {
            public int MeshId;
            public int VertCount;
            public int PrePoseHash;
            public int ActiveBsHash;
            public int LastPostPoseHash;
            public Mesh BoundPreviewMesh;
            public Vector3[] SrcPos;
            public Vector3[] SrcNrm;
            public Vector3[] ActiveDeltaPos;
            public Vector3[] ActiveDeltaNrm;
            public Vector4[] BoneIndices;
            public Vector4[] BoneWeights;
            public Matrix4x4[] PreBlended;
            public Vector3[] OutPos;
            public Vector3[] OutNrm;
        }

        static BodyStudioPreviewGPU()
        {
            AssemblyReloadEvents.beforeAssemblyReload += DisposeAllActive;
            EditorApplication.quitting += DisposeAllActive;
        }

        private static void DisposeAllActive()
        {
            s_skelDragCache.Clear();
            s_rendererHeatmapStats.Clear();
            if (ActiveInstances.Count == 0) return;
            var snapshot = new BodyStudioPreviewGPU[ActiveInstances.Count];
            ActiveInstances.CopyTo(snapshot);
            for (int i = 0; i < snapshot.Length; i++)
                snapshot[i]?.Dispose();
            ActiveInstances.Clear();
        }

        public static bool IsComputeSupported =>
            SystemInfo.supportsComputeShaders && LoadComputeShader() != null;

        private static ComputeShader LoadComputeShader()
        {
            if (s_cachedShader != null) return s_cachedShader;

            string path = AssetDatabase.GUIDToAssetPath(ComputeShaderGuid);
            if (!string.IsNullOrEmpty(path))
                s_cachedShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(path);

            if (s_cachedShader == null)
            {
                string[] guids = AssetDatabase.FindAssets(ComputeShaderName + " t:ComputeShader");
                for (int i = 0; i < guids.Length; i++)
                {
                    string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (p.EndsWith("/BodyStudioPreview.compute", StringComparison.OrdinalIgnoreCase))
                    {
                        s_cachedShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(p);
                        if (s_cachedShader != null) break;
                    }
                }
            }
            return s_cachedShader;
        }

        private bool _disposed;

        // Grow-only GPU ComputeBuffers (released cleanly on Dispose/Reload)
        private ComputeBuffer _bodyRestVerts;
        private ComputeBuffer _bodyRestNormals;
        private ComputeBuffer _bodyBoneIndices;
        private ComputeBuffer _bodyBoneWeights;
        private ComputeBuffer _bodyIndices;
        private ComputeBuffer _bodyPostSkinMats;
        private ComputeBuffer _bodyTriWorld;
        private ComputeBuffer _cellHead;
        private ComputeBuffer _hashNodes;
        private ComputeBuffer _hashCounter;

        private ComputeBuffer _clothPreSkinMats;
        private ComputeBuffer _clothPostSkinMats;

        private ComputeBuffer _dispPing;
        private ComputeBuffer _dispPong;
        private ComputeBuffer _pushNormal;
        private ComputeBuffer _clothPostPos;
        private ComputeBuffer _outVerts;
        private ComputeBuffer _outNormals;
        private ComputeBuffer _heatmapOut;
        private ComputeBuffer _dummyHeatmapOut;

        // Readback scratch arrays and async hash-overflow diagnostics
        private Vector3[] _outPosScratch = Array.Empty<Vector3>();
        private Vector3[] _outNrmScratch = Array.Empty<Vector3>();
        private Vector4[] _readVertsScratch = Array.Empty<Vector4>();
        private Vector4[] _dispScratch = Array.Empty<Vector4>();
        private Vector4[] _pushNormalScratch = Array.Empty<Vector4>();
        private Vector4[] _postPosScratch = Array.Empty<Vector4>();
        private Vector4[] _readNormalsScratch = Array.Empty<Vector4>();
        private Vector2[] _readHeatmapScratch = Array.Empty<Vector2>();
        private readonly uint[] _hashCounterReadback = new uint[HashCounterLength];
        private readonly Dictionary<int, int> _overflowMinHashNodesByTris = new Dictionary<int, int>();
        private readonly HashSet<long> _warnedOverflowKeys = new HashSet<long>();
        private AsyncGPUReadbackRequest _pendingReadback;
        private bool _readbackPending;
        private int _lastCheckedBodyTris = -1;
        private int _lastCheckedCapacity = -1;
        private int _lastCheckedCellBucket = -1;
        private double _nextOverflowCheckTime;

        // Rest-pose cache keyed by (clothMeshId, bodySignature) to avoid recomputing d_orig/graph every slider drag.
        private readonly Dictionary<long, RestMeshCacheEntry> _restCache = new Dictionary<long, RestMeshCacheEntry>();
        private readonly Dictionary<long, StaticBodyGeomEntry> _bodyGeomCache = new Dictionary<long, StaticBodyGeomEntry>();
        private long _cachedRestBodyBvhKey;
        private BodySurfaceBvh _cachedRestBodyBvh;

        // Optional per-frame batch state so K clothes share 1 body K0+K1 dispatch per frame
        private bool _inFrameBatch;
        private bool _batchGpuBodyReady;
        private List<BodyRefMeshData> _batchBodyInputs;
        private int _batchTotalBodyTris;
        private int _batchEffectiveMaxHashNodes;
        private int _batchHashNodeCap;
        private float _batchCellSize;
        private float _batchMaxQueryDist;
        private float _batchDCap;
        private int _uploadedBodyStaticSig;

        // Entry identity matters: rebuilding a pose can produce a new entry with the same numeric key.
        // RestMeshCacheEntry is a sealed reference type with default reference equality.
        private const int MaxClothSets = 32;
        private readonly Dictionary<RestMeshCacheEntry, ClothStaticGpuSet> _clothSets =
            new Dictionary<RestMeshCacheEntry, ClothStaticGpuSet>(MaxClothSets);
        private ClothStaticGpuSet _overflowClothSet;
        private long _clothBatch;
        private int _lastClothFrame = -1;

        private sealed class ClothStaticGpuSet
        {
            public ComputeBuffer RestVerts;
            public ComputeBuffer RestNormals;
            public ComputeBuffer RawRestVerts;
            public ComputeBuffer RawRestNormals;
            public ComputeBuffer BoneIndices;
            public ComputeBuffer BoneWeights;
            public ComputeBuffer OrigClearance;
            public ComputeBuffer AdjOffsets;
            public ComputeBuffer AdjNeighbors;
            public ComputeBuffer AdjWeights;
            public ComputeBuffer VertStiff;
            public Vector4[] ClampedIndices;
            public int MaxMat = -1;

            private static bool HasCapacity(ComputeBuffer buffer, int count) =>
                buffer != null && buffer.IsValid() && buffer.count >= count;

            public bool Valid(RestMeshCacheEntry rest)
            {
                int clothVc = rest.ClothVertCount;
                return HasCapacity(RestVerts, clothVc)
                    && HasCapacity(RestNormals, clothVc)
                    && HasCapacity(RawRestVerts, clothVc)
                    && HasCapacity(RawRestNormals, clothVc)
                    && HasCapacity(BoneIndices, clothVc)
                    && HasCapacity(BoneWeights, clothVc)
                    && HasCapacity(OrigClearance, clothVc)
                    && HasCapacity(AdjOffsets, rest.Graph.OrigAdjOffsets.Length)
                    && HasCapacity(AdjNeighbors, Math.Max(1, rest.Graph.OrigAdjNeighbors.Length))
                    && HasCapacity(AdjWeights, Math.Max(1, rest.Graph.OrigAdjSmoothWeights.Length))
                    && HasCapacity(VertStiff, clothVc);
            }

            public void Release()
            {
                ReleaseBuffer(ref RestVerts);
                ReleaseBuffer(ref RestNormals);
                ReleaseBuffer(ref RawRestVerts);
                ReleaseBuffer(ref RawRestNormals);
                ReleaseBuffer(ref BoneIndices);
                ReleaseBuffer(ref BoneWeights);
                ReleaseBuffer(ref OrigClearance);
                ReleaseBuffer(ref AdjOffsets);
                ReleaseBuffer(ref AdjNeighbors);
                ReleaseBuffer(ref AdjWeights);
                ReleaseBuffer(ref VertStiff);
                ClampedIndices = null;
            }
        }

        private static void UploadClothIndices(ClothStaticGpuSet buffers, RestMeshCacheEntry rest, int maxClothMat)
        {
            int clothVc = rest.ClothVertCount;
            if (buffers.ClampedIndices == null || buffers.ClampedIndices.Length < clothVc)
                buffers.ClampedIndices = new Vector4[clothVc];
            var clothBi = buffers.ClampedIndices;
            for (int i = 0; i < clothVc; i++)
            {
                Vector4 bi = rest.BoneIndices[i];
                clothBi[i] = new Vector4(
                    Mathf.Clamp((int)bi.x, 0, maxClothMat),
                    Mathf.Clamp((int)bi.y, 0, maxClothMat),
                    Mathf.Clamp((int)bi.z, 0, maxClothMat),
                    Mathf.Clamp((int)bi.w, 0, maxClothMat));
            }
            buffers.BoneIndices.SetData(clothBi, 0, 0, clothVc);
            buffers.MaxMat = maxClothMat;
        }

        private ClothStaticGpuSet GetClothSet(RestMeshCacheEntry rest, int maxClothMat)
        {
            if (_clothSets.TryGetValue(rest, out var buffers))
            {
                if (buffers.Valid(rest))
                {
                    if (buffers.MaxMat != maxClothMat) UploadClothIndices(buffers, rest, maxClothMat);
                    return buffers;
                }
                ReleaseClothSet(rest);
            }

            // Never evict the next garment in a cyclic scan. Refill one grow-only set
            // for nonresident entries, even when the previous garment had the same size.
            bool overflow = rest.IsOverflow || _clothSets.Count >= MaxClothSets;
            buffers = overflow ? (_overflowClothSet ??= new ClothStaticGpuSet()) : new ClothStaticGpuSet();
            try
            {
                int clothVc = rest.ClothVertCount;
                EnsureBuffer(ref buffers.RestVerts, clothVc, 16);
                EnsureBuffer(ref buffers.RestNormals, clothVc, 16);
                EnsureBuffer(ref buffers.RawRestVerts, clothVc, 16);
                EnsureBuffer(ref buffers.RawRestNormals, clothVc, 16);
                EnsureBuffer(ref buffers.BoneIndices, clothVc, 16);
                EnsureBuffer(ref buffers.BoneWeights, clothVc, 16);
                EnsureBuffer(ref buffers.OrigClearance, clothVc, 4);
                EnsureBuffer(ref buffers.AdjOffsets, rest.Graph.OrigAdjOffsets.Length, 4);
                EnsureBuffer(ref buffers.AdjNeighbors, Math.Max(1, rest.Graph.OrigAdjNeighbors.Length), 4);
                EnsureBuffer(ref buffers.AdjWeights, Math.Max(1, rest.Graph.OrigAdjSmoothWeights.Length), 4);
                EnsureBuffer(ref buffers.VertStiff, clothVc, 4);

                buffers.RestVerts.SetData(rest.ClothVerts4);
                buffers.RestNormals.SetData(rest.ClothNorms4);
                buffers.RawRestVerts.SetData(rest.ClothLiveVerts4);
                buffers.RawRestNormals.SetData(rest.ClothLiveNorms4);
                buffers.BoneWeights.SetData(rest.BoneWeights);
                buffers.OrigClearance.SetData(rest.OrigClearance);
                buffers.AdjOffsets.SetData(rest.Graph.OrigAdjOffsets);
                if (rest.Graph.OrigAdjNeighbors.Length > 0)
                {
                    buffers.AdjNeighbors.SetData(rest.Graph.OrigAdjNeighbors);
                    buffers.AdjWeights.SetData(rest.Graph.OrigAdjSmoothWeights);
                }
                buffers.VertStiff.SetData(rest.Graph.OrigVertStiffness);
                UploadClothIndices(buffers, rest, maxClothMat);
                if (!overflow) _clothSets.Add(rest, buffers);
                return buffers;
            }
            catch
            {
                buffers.Release();
                throw;
            }
        }

        private void ReleaseClothSet(RestMeshCacheEntry entry)
        {
            if (!_clothSets.TryGetValue(entry, out var buffers)) return;
            _clothSets.Remove(entry);
            buffers.Release();
        }

        private void ReleaseAllClothSets()
        {
            foreach (var buffers in _clothSets.Values) buffers.Release();
            _clothSets.Clear();
            _overflowClothSet?.Release();
            _overflowClothSet = null;
        }

        private sealed class StaticBodyGeomEntry
        {
            public Vector3[] RestPos;
            public Vector3[] RestNormals;
            public Vector4[] BoneIndices;
            public Vector4[] BoneWeights;
            public int[] Indices;
            public byte[] TriBoundaryFlags;
        }

        private sealed class RestMeshCacheEntry
        {
            public long LastBatch;
            public bool IsOverflow;
            public int ClothVertCount;
            public int ClothGraphHash;
            public Vector3[] LiveRestPos;
            public Vector3[] LiveRestNormals;
            public Vector3[] ActiveDeltaPos;
            public Vector3[] ActiveDeltaNrm;
            public Vector3[] RestPos;
            public Vector3[] RestNormals;
            public Vector4[] ClothVerts4;
            public Vector4[] ClothNorms4;
            public Vector4[] ClothLiveVerts4;
            public Vector4[] ClothLiveNorms4;
            public Vector4[] BoneIndices;
            public Vector4[] BoneWeights;
            public BodyClothGraph Graph;
            public float[] OrigClearance;    // vertices of rigid pieces carry RigidClearanceOffset
            public Vector3[] WeldRestWorld;
            public int[] Tris;
        }

        public BodyStudioPreviewGPU()
        {
            ActiveInstances.Add(this);
        }

        public void ClearRestCache()
        {
            ReleaseAllClothSets();
            _restCache.Clear();
            _bodyGeomCache.Clear();
            s_skelDragCache.Clear();
            s_rendererHeatmapStats.Clear();
            _cachedRestBodyBvh = null;
            _cachedRestBodyBvhKey = 0;
            _uploadedBodyStaticSig = 0;
            _overflowMinHashNodesByTris.Clear();
        }

        internal void BeginFrameBodyBatch(
            IReadOnlyList<(Renderer renderer, Mesh mesh, Renderer weightSource)> bodyRefs,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            IReadOnlyDictionary<Transform, Matrix4x4> postWorld,
            BodyClothSettings settings)
        {
            EndFrameBodyBatch();
            if (_disposed || bodyRefs == null || bodyRefs.Count == 0) return;

            bool respectShapes = settings == null || settings.respectActiveBlendShapes;
            var inputs = new List<BodyRefMeshData>(bodyRefs.Count);
            for (int i = 0; i < bodyRefs.Count; i++)
            {
                Renderer br = bodyRefs[i].renderer;
                Mesh bm = bodyRefs[i].mesh;
                Renderer ws = bodyRefs[i].weightSource;
                if (br == null || bm == null || bm.vertexCount == 0) continue;
                inputs.Add(BuildRendererBodyInput(br, bm, respectShapes, preWorld, postWorld, ws));
            }
            if (inputs.Count == 0) return;

            _clothBatch++;
            _lastClothFrame = Time.frameCount;
            _inFrameBatch = true;
            _batchBodyInputs = inputs;
            ComputeShader shader = IsComputeSupported ? LoadComputeShader() : null;
            if (shader != null)
            {
                _batchGpuBodyReady = PrepareAndDispatchBodyHash(
                    shader,
                    inputs,
                    settings,
                    out _batchTotalBodyTris,
                    out _batchEffectiveMaxHashNodes,
                    out _batchHashNodeCap,
                    out _batchCellSize,
                    out _batchMaxQueryDist,
                    out _batchDCap);
            }
        }

        internal void EndFrameBodyBatch()
        {
            _inFrameBatch = false;
            _batchGpuBodyReady = false;
            _batchBodyInputs = null;
        }

        /// <summary>
        /// Contract overload accepting raw reference meshes and pre/post skinning matrices for targetSmr.
        /// Reference meshes without bones are treated as already posed in world space.
        /// </summary>
        public Mesh SolvePreviewMesh(
            SkinnedMeshRenderer targetSmr,
            Mesh sourceMesh,
            IReadOnlyList<Mesh> bodyReferenceMeshes,
            IReadOnlyList<Matrix4x4> preBoneMatrices,
            IReadOnlyList<Matrix4x4> postBoneMatrices,
            BodyClothSettings settings,
            out string fallbackWarning)
        {
            fallbackWarning = null;
            if (targetSmr == null || sourceMesh == null || sourceMesh.vertexCount == 0)
                return null;

            Matrix4x4[] preSkins = ToMatrixArray(preBoneMatrices, targetSmr, sourceMesh, null);
            Matrix4x4[] postSkins = ToMatrixArray(postBoneMatrices, targetSmr, sourceMesh, null);

            var bodyInputs = new List<BodyRefMeshData>(bodyReferenceMeshes != null ? bodyReferenceMeshes.Count : 0);
            if (bodyReferenceMeshes != null)
            {
                for (int i = 0; i < bodyReferenceMeshes.Count; i++)
                {
                    Mesh bm = bodyReferenceMeshes[i];
                    if (bm == null || bm.vertexCount == 0) continue;
                    bodyInputs.Add(BuildWorldMeshInput(bm));
                }
            }

            return SolveInternal(
                targetSmr,
                sourceMesh,
                bodyInputs,
                preSkins,
                postSkins,
                targetSmr.transform.localToWorldMatrix,
                targetSmr.transform.localToWorldMatrix,
                settings,
                out fallbackWarning);
        }

        /// <summary>
        /// Full avatar-aware overload used by BodyStudioPreviewFilter with live body reference renderers,
        /// optional un-wiped BlendShape weight sources, and pre/post bone world matrices.
        /// </summary>
        internal Mesh SolvePreviewMesh(
            Renderer targetRenderer,
            Mesh sourceMesh,
            IReadOnlyList<(Renderer renderer, Mesh mesh, Renderer weightSource)> bodyRefs,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            IReadOnlyDictionary<Transform, Matrix4x4> postWorld,
            BodyClothSettings settings,
            out string fallbackWarning,
            Renderer weightSourceRenderer = null,
            Mesh reusePreviewMesh = null,
            bool applyClothDisplacement = true)
        {
            fallbackWarning = null;
            if (targetRenderer == null || sourceMesh == null || sourceMesh.vertexCount == 0)
                return null;

            bool respectShapes = settings == null || settings.respectActiveBlendShapes;

            Matrix4x4[] clothPreSkins = BodyStudioMeshEval.BuildSkinningMatrices(targetRenderer, sourceMesh, preWorld);
            Matrix4x4[] clothPostSkins = BodyStudioMeshEval.BuildSkinningMatrices(targetRenderer, sourceMesh, postWorld);

            BodyStudioMeshEval.ResolveBoneWorldMatrix(targetRenderer.transform, preWorld, out Matrix4x4 clothFallbackPre);
            BodyStudioMeshEval.ResolveBoneWorldMatrix(targetRenderer.transform, postWorld, out Matrix4x4 clothFallbackPost);

            List<BodyRefMeshData> bodyInputs;
            if (_inFrameBatch && _batchBodyInputs != null)
            {
                bodyInputs = _batchBodyInputs;
            }
            else
            {
                bodyInputs = new List<BodyRefMeshData>(bodyRefs != null ? bodyRefs.Count : 0);
                if (bodyRefs != null)
                {
                    for (int i = 0; i < bodyRefs.Count; i++)
                    {
                        Renderer br = bodyRefs[i].renderer;
                        Mesh bm = bodyRefs[i].mesh;
                        Renderer ws = bodyRefs[i].weightSource;
                        if (br == null || bm == null || bm.vertexCount == 0) continue;
                        bodyInputs.Add(BuildRendererBodyInput(br, bm, respectShapes, preWorld, postWorld, ws));
                    }
                }
            }

            return SolveInternal(
                targetRenderer,
                sourceMesh,
                bodyInputs,
                clothPreSkins,
                clothPostSkins,
                clothFallbackPre,
                clothFallbackPost,
                settings,
                out fallbackWarning,
                weightSourceRenderer,
                reusePreviewMesh,
                applyClothDisplacement);
        }

        /// <summary>
        /// Applies skeleton-only LBS preview delta (without cloth collision) for body, face, hair, and excluded meshes.
        /// Evaluates active BlendShapes directly and subtracts their raw object-space deltas so all BlendShapes on
        /// previewMesh stay live without ever cloning or rebuilding unused BlendShape frames (0ms release hitch).
        /// </summary>
        internal static Mesh CreateSkeletonDeltaPreviewMesh(
            Renderer renderer,
            Mesh sourceMesh,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            IReadOnlyDictionary<Transform, Matrix4x4> postWorld,
            Renderer weightSourceRenderer = null,
            bool forceFast = false)
        {
            if (renderer == null || sourceMesh == null || sourceMesh.vertexCount == 0)
                return null;

            Mesh previewMesh = UnityEngine.Object.Instantiate(sourceMesh);
            previewMesh.name = sourceMesh.name + "_MCR_BodyStudioPreview";
            previewMesh.hideFlags = HideFlags.HideAndDontSave;
            previewMesh.MarkDynamic();

            if (!UpdateSkeletonDeltaPreviewMeshInPlace(
                previewMesh, renderer, sourceMesh, preWorld, postWorld, weightSourceRenderer))
            {
                UnityEngine.Object.DestroyImmediate(previewMesh);
                return null;
            }
            return previewMesh;
        }

        /// <summary>
        /// Fast in-place vertex/normal update for an existing preview mesh across both interactive drags and
        /// settled states, using exact active-BlendShape delta compensation so zero BlendShape frames are ever rebuilt.
        /// </summary>
        internal static bool UpdateSkeletonDeltaPreviewMeshInPlace(
            Mesh previewMesh,
            Renderer renderer,
            Mesh sourceMesh,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            IReadOnlyDictionary<Transform, Matrix4x4> postWorld,
            Renderer weightSourceRenderer = null)
        {
            if (previewMesh == null || renderer == null || sourceMesh == null
                || sourceMesh.vertexCount == 0 || previewMesh.vertexCount != sourceMesh.vertexCount)
                return false;

            int vc = sourceMesh.vertexCount;
            Matrix4x4[] preSkins = BodyStudioMeshEval.BuildSkinningMatrices(renderer, sourceMesh, preWorld);
            Matrix4x4[] postSkins = BodyStudioMeshEval.BuildSkinningMatrices(renderer, sourceMesh, postWorld);
            BodyStudioMeshEval.ResolveBoneWorldMatrix(renderer.transform, preWorld, out Matrix4x4 fbPre);
            BodyStudioMeshEval.ResolveBoneWorldMatrix(renderer.transform, postWorld, out Matrix4x4 fbPost);

            int rendId = renderer.GetInstanceID();
            int meshId = sourceMesh.GetInstanceID();
            int preHash = HashSkinMatrices(preSkins, in fbPre);
            int postHash = HashSkinMatrices(postSkins, in fbPost);

            s_skelDragCache.TryGetValue(rendId, out SkeletonDragCacheEntry cache);
            int activeBsHash = (BodyStudioPreviewState.IsInteractiveDrag && cache != null && cache.MeshId == meshId)
                ? cache.ActiveBsHash
                : BodyStudioMeshEval.ComputeActiveBlendShapeHash(renderer, sourceMesh, weightSourceRenderer);

            // A bone moved in the scene changes only the blended pre pose; the rest mesh is still the same.
            bool sameRest = cache != null && cache.MeshId == meshId && cache.VertCount == vc
                && cache.ActiveBsHash == activeBsHash && cache.SrcPos != null;
            if (!sameRest || cache.PrePoseHash != preHash)
            {
                Vector3[] sp, sn, dp, dn;
                if (sameRest)
                {
                    sp = cache.SrcPos;
                    sn = cache.SrcNrm;
                    dp = cache.ActiveDeltaPos;
                    dn = cache.ActiveDeltaNrm;
                }
                else
                {
                    BodyStudioMeshEval.ReadRestMeshWithActiveShapeDeltas(
                        renderer, sourceMesh, true, out sp, out sn, out dp, out dn, weightSourceRenderer);
                }

                Vector4[] bi = cache != null && cache.MeshId == meshId && cache.VertCount == vc ? cache.BoneIndices : null;
                Vector4[] bw = cache != null && cache.MeshId == meshId && cache.VertCount == vc ? cache.BoneWeights : null;
                Matrix4x4[] preB = cache != null && cache.MeshId == meshId && cache.VertCount == vc && cache.PrePoseHash == preHash
                    ? cache.PreBlended
                    : null;

                if (preSkins != null && postSkins != null)
                {
                    if (bi == null || bw == null)
                        BodyStudioMeshEval.PackTop4Weights(sourceMesh, vc, out bi, out bw);
                    if (preB == null)
                    {
                        preB = sameRest && cache.PreBlended != null ? cache.PreBlended : new Matrix4x4[vc];
                        for (int i = 0; i < vc; i++)
                            preB[i] = BlendTop4(bi[i], bw[i], preSkins, fbPre);
                    }
                }

                if (s_skelDragCache.Count >= 64 && !s_skelDragCache.ContainsKey(rendId)) TrimDragCache();
                cache = new SkeletonDragCacheEntry
                {
                    MeshId = meshId,
                    VertCount = vc,
                    PrePoseHash = preHash,
                    ActiveBsHash = activeBsHash,
                    LastPostPoseHash = 0,
                    BoundPreviewMesh = null,
                    SrcPos = sp,
                    SrcNrm = sn,
                    ActiveDeltaPos = dp,
                    ActiveDeltaNrm = dn,
                    BoneIndices = bi,
                    BoneWeights = bw,
                    PreBlended = preB,
                    OutPos = cache != null && cache.OutPos != null && cache.OutPos.Length == vc ? cache.OutPos : new Vector3[vc],
                    OutNrm = cache != null && cache.OutNrm != null && cache.OutNrm.Length == vc ? cache.OutNrm : new Vector3[vc],
                };
                s_skelDragCache[rendId] = cache;
            }
            else if (cache.BoundPreviewMesh == previewMesh && cache.LastPostPoseHash == postHash)
            {
                // Bone skinning matrices and active BlendShapes for this renderer did not move -> 0ms instant skip!
                return true;
            }

            Vector3[] srcPos = cache.SrcPos;
            Vector3[] srcNrm = cache.SrcNrm;
            Vector3[] dPos = cache.ActiveDeltaPos;
            Vector3[] dNrm = cache.ActiveDeltaNrm;
            Vector3[] outPos = cache.OutPos;
            Vector3[] outNrm = cache.OutNrm;

            if (preSkins == null || postSkins == null || cache.PreBlended == null)
            {
                Matrix4x4 delta = ComputeSafeAffineDelta(in fbPre, in fbPost);
                for (int i = 0; i < vc; i++)
                {
                    Vector3 vObj = delta.MultiplyPoint3x4(srcPos[i]);
                    Vector3 nObj = BodyStudioMeshEval.TransformNormalSafe(in delta, srcNrm[i]);
                    if (dPos != null)
                    {
                        vObj -= dPos[i];
                        nObj -= dNrm[i];
                    }
                    outPos[i] = vObj;
                    outNrm[i] = nObj;
                }
            }
            else
            {
                Vector4[] bi = cache.BoneIndices;
                Vector4[] bw = cache.BoneWeights;
                Matrix4x4[] preBlended = cache.PreBlended;
                if (vc >= 2048)
                {
                    System.Threading.Tasks.Parallel.For(0, vc, i =>
                    {
                        Matrix4x4 mPost = BlendTop4(bi[i], bw[i], postSkins, fbPost);
                        Vector3 pW = mPost.MultiplyPoint3x4(srcPos[i]);
                        Vector3 nW = BodyStudioMeshEval.TransformNormalSafe(in mPost, srcNrm[i]);
                        Vector3 vObj = InvertAffinePoint(in preBlended[i], pW);
                        Vector3 nObj = TransformNormalByTranspose(in preBlended[i], nW);
                        if (dPos != null)
                        {
                            vObj -= dPos[i];
                            nObj -= dNrm[i];
                        }
                        outPos[i] = vObj;
                        outNrm[i] = nObj;
                    });
                }
                else
                {
                    for (int i = 0; i < vc; i++)
                    {
                        Matrix4x4 mPost = BlendTop4(bi[i], bw[i], postSkins, fbPost);
                        Vector3 pW = mPost.MultiplyPoint3x4(srcPos[i]);
                        Vector3 nW = BodyStudioMeshEval.TransformNormalSafe(in mPost, srcNrm[i]);
                        Vector3 vObj = InvertAffinePoint(in preBlended[i], pW);
                        Vector3 nObj = TransformNormalByTranspose(in preBlended[i], nW);
                        if (dPos != null)
                        {
                            vObj -= dPos[i];
                            nObj -= dNrm[i];
                        }
                        outPos[i] = vObj;
                        outNrm[i] = nObj;
                    }
                }
            }

            previewMesh.SetVertices(outPos, 0, vc);
            previewMesh.SetNormals(outNrm, 0, vc);
            previewMesh.RecalculateBounds();
            cache.BoundPreviewMesh = previewMesh;
            cache.LastPostPoseHash = postHash;
            return true;
        }

        // Every visible renderer is updated in each slider step: dropping live entries here would make all of them miss again.
        private static void TrimDragCache()
        {
            var dead = new List<int>();
            foreach (var kv in s_skelDragCache)
                if (kv.Value.BoundPreviewMesh == null) dead.Add(kv.Key);
            for (int i = 0; i < dead.Count; i++) s_skelDragCache.Remove(dead[i]);
            if (s_skelDragCache.Count >= 512) s_skelDragCache.Clear();
        }

        private static int HashSkinMatrices(Matrix4x4[] skins, in Matrix4x4 fb)
        {
            unchecked
            {
                int h = HashSingleMatrix(17, in fb);
                if (skins != null)
                {
                    for (int i = 0; i < skins.Length; i++)
                        h = HashSingleMatrix(h, in skins[i]);
                }
                return h == 0 ? 1 : h;
            }
        }

        private static int HashSingleMatrix(int h, in Matrix4x4 m)
        {
            unchecked
            {
                h = h * 31 + Mathf.RoundToInt(m.m00 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m01 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m02 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m03 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m10 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m11 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m12 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m13 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m20 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m21 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m22 * 10000f);
                h = h * 31 + Mathf.RoundToInt(m.m23 * 10000f);
                return h;
            }
        }

        private struct BodyRefMeshData
        {
            public Vector3[] RestPos;
            public Vector3[] RestNormals;
            public Vector4[] BoneIndices;
            public Vector4[] BoneWeights;
            public int[] Indices;
            public byte[] TriBoundaryFlags;
            public Matrix4x4[] PreSkinMats;
            public Matrix4x4[] PostSkinMats;
            public Matrix4x4 FallbackPreWorld;
            public Matrix4x4 FallbackPostWorld;
            public int Signature;
        }

        private static BodyRefMeshData BuildWorldMeshInput(Mesh mesh)
        {
            Vector3[] pos = mesh.vertices;
            Vector3[] nrm = mesh.normals;
            if (nrm == null || nrm.Length != pos.Length)
                nrm = BodyStudioMeshEval.ComputeAreaWeightedNormals(pos, mesh);

            int vc = pos.Length;
            int[] tris = BodySurfaceBvh.CollectActiveNonCollapsedTriangles(null, mesh, false);
            return new BodyRefMeshData
            {
                RestPos = pos,
                RestNormals = nrm,
                BoneIndices = new Vector4[vc],
                BoneWeights = new Vector4[vc],
                Indices = tris,
                TriBoundaryFlags = BodySurfaceBvh.ComputeTriangleBoundaryFlags(pos, tris),
                PreSkinMats = new[] { Matrix4x4.identity },
                PostSkinMats = new[] { Matrix4x4.identity },
                FallbackPreWorld = Matrix4x4.identity,
                FallbackPostWorld = Matrix4x4.identity,
                Signature = mesh.GetInstanceID() ^ (vc * 397),
            };
        }

        private BodyRefMeshData BuildRendererBodyInput(
            Renderer br,
            Mesh bm,
            bool respectActiveBlendShapes,
            IReadOnlyDictionary<Transform, Matrix4x4> preWorld,
            IReadOnlyDictionary<Transform, Matrix4x4> postWorld,
            Renderer weightSource = null)
        {
            int vc = bm.vertexCount;
            int sig = bm.GetInstanceID() ^ (vc * 397) ^ bm.blendShapeCount;
            SkinnedMeshRenderer weightSmr = (weightSource ?? br) as SkinnedMeshRenderer;
            if (respectActiveBlendShapes && weightSmr != null)
            {
                int bsLimit = weightSmr.sharedMesh != null
                    ? Math.Min(bm.blendShapeCount, weightSmr.sharedMesh.blendShapeCount)
                    : bm.blendShapeCount;
                for (int s = 0; s < bsLimit; s++)
                {
                    float w = weightSmr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(w) > 1e-3f)
                        sig = unchecked(sig * 31 + s * 17 + Mathf.RoundToInt(w * 100f));
                }
            }

            long geomKey = ((long)(uint)bm.GetInstanceID() << 32) | (uint)sig;
            if (!_bodyGeomCache.TryGetValue(geomKey, out StaticBodyGeomEntry geom)
                || geom.RestPos == null || geom.RestPos.Length != vc)
            {
                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(br, bm, respectActiveBlendShapes, out Vector3[] pos, out Vector3[] nrm, weightSource);
                BodyStudioMeshEval.PackTop4Weights(bm, pos.Length, out Vector4[] bi, out Vector4[] bw);
                int[] indices = BodySurfaceBvh.FilterNonCollapsedTriangles(br, bm, pos, respectActiveBlendShapes, weightSource: weightSource);
                byte[] triFlags = BodySurfaceBvh.ComputeTriangleBoundaryFlags(pos, indices);
                geom = new StaticBodyGeomEntry
                {
                    RestPos = pos,
                    RestNormals = nrm,
                    BoneIndices = bi,
                    BoneWeights = bw,
                    Indices = indices,
                    TriBoundaryFlags = triFlags,
                };
                if (_bodyGeomCache.Count > 16) _bodyGeomCache.Clear();
                _bodyGeomCache[geomKey] = geom;
            }

            Matrix4x4[] preSkins = BodyStudioMeshEval.BuildSkinningMatrices(br, bm, preWorld);
            Matrix4x4[] postSkins = BodyStudioMeshEval.BuildSkinningMatrices(br, bm, postWorld);
            BodyStudioMeshEval.ResolveBoneWorldMatrix(br.transform, preWorld, out Matrix4x4 fbPre);
            BodyStudioMeshEval.ResolveBoneWorldMatrix(br.transform, postWorld, out Matrix4x4 fbPost);

            if (preSkins == null || preSkins.Length == 0) preSkins = new[] { fbPre };
            if (postSkins == null || postSkins.Length == 0) postSkins = new[] { fbPost };

            return new BodyRefMeshData
            {
                RestPos = geom.RestPos,
                RestNormals = geom.RestNormals,
                BoneIndices = geom.BoneIndices,
                BoneWeights = geom.BoneWeights,
                Indices = geom.Indices,
                TriBoundaryFlags = geom.TriBoundaryFlags,
                PreSkinMats = preSkins,
                PostSkinMats = postSkins,
                FallbackPreWorld = fbPre,
                FallbackPostWorld = fbPost,
                Signature = sig,
            };
        }

        private Mesh SolveInternal(
            Renderer targetRenderer,
            Mesh sourceMesh,
            List<BodyRefMeshData> bodyInputs,
            Matrix4x4[] clothPreSkins,
            Matrix4x4[] clothPostSkins,
            Matrix4x4 clothFallbackPre,
            Matrix4x4 clothFallbackPost,
            BodyClothSettings settings,
            out string fallbackWarning,
            Renderer weightSource = null,
            Mesh reusePreviewMesh = null,
            bool applyClothDisplacement = true)
        {
            fallbackWarning = null;
            if (_disposed) throw new ObjectDisposedException(nameof(BodyStudioPreviewGPU));

            int targetRendererId = targetRenderer != null ? targetRenderer.GetInstanceID() : 0;
            if (targetRendererId != 0)
            {
                // Invalidate skeleton-only in-place cache so turning ClothPreview OFF later restores clean skeleton vertices.
                s_skelDragCache.Remove(targetRendererId);
            }

            bool respectShapes = settings == null || settings.respectActiveBlendShapes;
            RestMeshCacheEntry rest = GetOrBuildRestCache(targetRenderer, sourceMesh, bodyInputs, clothPreSkins, clothFallbackPre, respectShapes, settings, weightSource);

            if (bodyInputs.Count == 0)
            {
                return CreateSkeletonDeltaPreviewMeshInternal(
                    targetRendererId, sourceMesh, rest, clothPreSkins, clothPostSkins, clothFallbackPre, clothFallbackPost, reusePreviewMesh);
            }

            ComputeShader shader = IsComputeSupported ? LoadComputeShader() : null;
            if (shader == null)
            {
                fallbackWarning = "ComputeShader unavailable; using CPU preview fallback.";
                return SolveCpuFallbackPreview(
                    targetRendererId,
                    sourceMesh,
                    rest,
                    bodyInputs,
                    clothPreSkins,
                    clothPostSkins,
                    clothFallbackPre,
                    clothFallbackPost,
                    settings,
                    reusePreviewMesh,
                    applyClothDisplacement);
            }

            try
            {
                return DispatchComputePipeline(
                    shader,
                    targetRendererId,
                    sourceMesh,
                    rest,
                    bodyInputs,
                    clothPreSkins,
                    clothPostSkins,
                    clothFallbackPre,
                    clothFallbackPost,
                    settings,
                    reusePreviewMesh,
                    applyClothDisplacement);
            }
            catch (Exception ex)
            {
                fallbackWarning = "GPU compute preview failed (" + ex.Message + "); using CPU fallback.";
                return SolveCpuFallbackPreview(
                    targetRendererId,
                    sourceMesh,
                    rest,
                    bodyInputs,
                    clothPreSkins,
                    clothPostSkins,
                    clothFallbackPre,
                    clothFallbackPost,
                    settings,
                    reusePreviewMesh,
                    applyClothDisplacement);
            }
        }

        // CPU entries own the GPU cache keys. Only evict garments absent from both
        // this batch and the previous one, so an oversized batch cannot flush the working set.
        private bool TryReserveRestSlot(long key)
        {
            if (_restCache.TryGetValue(key, out var previous))
            {
                ReleaseClothSet(previous);
                return true;
            }
            if (_restCache.Count < MaxClothSets) return true;

            long oldestKey = 0;
            long oldestBatch = _clothBatch - 1;
            foreach (var pair in _restCache)
            {
                if (pair.Value.LastBatch >= oldestBatch) continue;
                oldestBatch = pair.Value.LastBatch;
                oldestKey = pair.Key;
            }
            if (oldestBatch == _clothBatch - 1) return false;
            ReleaseClothSet(_restCache[oldestKey]);
            _restCache.Remove(oldestKey);
            return true;
        }

        private RestMeshCacheEntry GetOrBuildRestCache(
            Renderer targetRenderer,
            Mesh sourceMesh,
            List<BodyRefMeshData> bodyInputs,
            Matrix4x4[] clothPreSkins,
            Matrix4x4 clothFallbackPre,
            bool respectShapes,
            BodyClothSettings settings,
            Renderer weightSource = null)
        {
            int bodySig = 17;
            for (int i = 0; i < bodyInputs.Count; i++)
                bodySig = unchecked(bodySig * 31 + bodyInputs[i].Signature);

            int clothSig = (sourceMesh.GetInstanceID() ^ (sourceMesh.vertexCount * 13)) * 3 + (respectShapes ? 1 : 0);
            SkinnedMeshRenderer weightSmr = (weightSource ?? targetRenderer) as SkinnedMeshRenderer;
            if (weightSmr != null)
            {
                int bsLimit = weightSmr.sharedMesh != null
                    ? Math.Min(sourceMesh.blendShapeCount, weightSmr.sharedMesh.blendShapeCount)
                    : sourceMesh.blendShapeCount;
                for (int s = 0; s < bsLimit; s++)
                {
                    float w = weightSmr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(w) > 1e-3f)
                        clothSig = unchecked(clothSig * 31 + s * 19 + Mathf.RoundToInt(w * 100f));
                }
            }
            int graphSig = 17;
            if (settings != null)
            {
                unchecked
                {
                    graphSig = graphSig * 31 + Mathf.RoundToInt(settings.creaseMinDeg * 100f);
                    graphSig = graphSig * 31 + Mathf.RoundToInt(settings.creaseMaxDeg * 100f);
                    graphSig = graphSig * 31 + (settings.autoDetectRigidIslands ? 1 : 0);
                    graphSig = graphSig * 31 + Mathf.RoundToInt(settings.epsilonMin * 100000f);
                    graphSig = graphSig * 31 + Mathf.RoundToInt(settings.dCap * 100000f);
                    if (settings.rigidSubMeshLocks != null)
                    {
                        for (int i = 0; i < settings.rigidSubMeshLocks.Count; i++)
                        {
                            RigidSubMeshLock lk = settings.rigidSubMeshLocks[i];
                            if (lk == null) continue;
                            graphSig = graphSig * 31 + (lk.renderer != null ? lk.renderer.GetInstanceID() : 0);
                            graphSig = graphSig * 31 + lk.subMeshIndex;
                            graphSig = graphSig * 31 + (lk.material != null ? lk.material.GetInstanceID() : 0);
                            graphSig = graphSig * 31 + (lk.isRigid ? 1 : 0);
                        }
                    }
                }
            }

            int prePoseSig = unchecked(ComputeBodyPrePoseHash(bodyInputs) * 397 ^ ComputeClothPrePoseHash(clothPreSkins, clothFallbackPre));
            long cacheKey = ((long)(uint)targetRenderer.GetInstanceID() << 32) | (uint)unchecked(((clothSig * 397 ^ bodySig) * 397 ^ graphSig) * 397 ^ prePoseSig);
            // Standalone SolvePreviewMesh calls do not have an explicit batch boundary.
            if (!_inFrameBatch && _lastClothFrame != Time.frameCount)
            {
                _lastClothFrame = Time.frameCount;
                _clothBatch++;
            }
            if (_restCache.TryGetValue(cacheKey, out RestMeshCacheEntry cached)
                && cached.ClothVertCount == sourceMesh.vertexCount
                && cached.ClothGraphHash == graphSig)
            {
                cached.LastBatch = _clothBatch;
                return cached;
            }

            BodyStudioMeshEval.ReadRestMeshWithActiveShapeDeltas(
                targetRenderer,
                sourceMesh,
                true,
                out Vector3[] liveRestPos,
                out Vector3[] liveRestNrm,
                out Vector3[] activeDeltaPos,
                out Vector3[] activeDeltaNrm,
                weightSource);

            Vector3[] restPos;
            Vector3[] restNrm;
            if (respectShapes)
            {
                restPos = liveRestPos;
                restNrm = liveRestNrm;
            }
            else
            {
                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(
                    targetRenderer, sourceMesh, false, out restPos, out restNrm, weightSource);
            }
            int vc = restPos.Length;
            BodyStudioMeshEval.PackTop4Weights(sourceMesh, vc, out Vector4[] bi, out Vector4[] bw);
            BodyClothGraph graph = BodyClothGraph.Build(targetRenderer, sourceMesh, restPos, settings);

            var clothRestWorld = new Vector3[vc];
            if (clothPreSkins != null && clothPreSkins.Length > 0)
                EvaluateTop4Skinned(restPos, bi, bw, clothPreSkins, clothFallbackPre, clothRestWorld);
            else
            {
                for (int v = 0; v < vc; v++) clothRestWorld[v] = clothFallbackPre.MultiplyPoint3x4(restPos[v]);
            }
            var weldRestWorld = new Vector3[graph.WeldCount];
            for (int w = 0; w < weldRestWorld.Length; w++) weldRestWorld[w] = clothRestWorld[graph.WeldToVerts[w][0]];

            var origClearance = new float[vc];
            if (bodyInputs.Count > 0)
            {
                long bvhKey = ((long)(uint)bodySig << 32) | (uint)ComputeBodyPrePoseHash(bodyInputs);
                if (_cachedRestBodyBvh == null || _cachedRestBodyBvhKey != bvhKey)
                {
                    var bodyRestSurfaces = new List<(Vector3[] verts, int[] tris)>(bodyInputs.Count);
                    for (int i = 0; i < bodyInputs.Count; i++)
                    {
                        var b = bodyInputs[i];
                        var bWorld = new Vector3[b.RestPos.Length];
                        EvaluateTop4Skinned(b.RestPos, b.BoneIndices, b.BoneWeights, b.PreSkinMats, b.FallbackPreWorld, bWorld);
                        bodyRestSurfaces.Add((bWorld, b.Indices));
                    }
                    _cachedRestBodyBvh = BodySurfaceBvh.BuildFromWorldSurfaces(bodyRestSurfaces);
                    _cachedRestBodyBvhKey = bvhKey;
                }
                BodySurfaceBvh restBvh = _cachedRestBodyBvh;

                float restEps = Mathf.Max(1e-4f, settings != null ? settings.epsilonMin : 0.0015f);
                float maxRestDist = Mathf.Max(0.12f, (settings != null ? settings.dCap : 0.025f) * 3.0f);
                float maxRestDistSq = maxRestDist * maxRestDist;
                int[] stack = new int[64];
                for (int v = 0; v < vc; v++)
                {
                    bool hit = restBvh.QueryClosest(clothRestWorld[v], maxRestDistSq, out float dOrig, out _, out _, stack);
                    origClearance[v] = hit ? dOrig : restEps;
                }
            }
            else
            {
                for (int v = 0; v < vc; v++) origClearance[v] = 1f;
            }

            // Marks the vertices that must move as one piece. They take no part in the smoothing.
            for (int v = 0; v < vc; v++)
            {
                int wid = graph.VertToWeld[v];
                if (graph.IsWeldRigid[wid]) origClearance[v] -= RigidClearanceOffset;
            }

            var clothVerts4 = new Vector4[vc];
            var clothNorms4 = new Vector4[vc];
            var clothLiveVerts4 = new Vector4[vc];
            var clothLiveNorms4 = new Vector4[vc];
            for (int i = 0; i < vc; i++)
            {
                Vector3 p = restPos[i];
                Vector3 n = restNrm[i];
                clothVerts4[i] = new Vector4(p.x, p.y, p.z, 1f);
                clothNorms4[i] = new Vector4(n.x, n.y, n.z, 0f);
                Vector3 lp = liveRestPos[i];
                Vector3 ln = liveRestNrm[i];
                clothLiveVerts4[i] = new Vector4(lp.x, lp.y, lp.z, 1f);
                clothLiveNorms4[i] = new Vector4(ln.x, ln.y, ln.z, 0f);
            }

            var entry = new RestMeshCacheEntry
            {
                ClothVertCount = vc,
                ClothGraphHash = graphSig,
                LiveRestPos = liveRestPos,
                LiveRestNormals = liveRestNrm,
                ActiveDeltaPos = activeDeltaPos,
                ActiveDeltaNrm = activeDeltaNrm,
                RestPos = restPos,
                RestNormals = restNrm,
                ClothVerts4 = clothVerts4,
                ClothNorms4 = clothNorms4,
                ClothLiveVerts4 = clothLiveVerts4,
                ClothLiveNorms4 = clothLiveNorms4,
                BoneIndices = bi,
                BoneWeights = bw,
                Graph = graph,
                OrigClearance = origClearance,
                WeldRestWorld = weldRestWorld,
                Tris = sourceMesh.triangles,
            };
            entry.LastBatch = _clothBatch;
            entry.IsOverflow = !TryReserveRestSlot(cacheKey);
            if (!entry.IsOverflow) _restCache[cacheKey] = entry;
            return entry;
        }

        private static Matrix4x4[] BuildRawRestSkins(SkinnedMeshRenderer smr, Mesh mesh)
        {
            Transform[] bones = smr.bones;
            Matrix4x4[] binds = mesh.bindposes;
            var mats = new Matrix4x4[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                Matrix4x4 bind = binds != null && b < binds.Length ? binds[b] : Matrix4x4.identity;
                mats[b] = bones[b] != null ? bones[b].localToWorldMatrix * bind : smr.transform.localToWorldMatrix * bind;
            }
            return mats;
        }

        private static int HashMatrix(int h, Matrix4x4 m)
        {
            unchecked
            {
                h = h * 31 + Mathf.RoundToInt(m.m00 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m01 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m02 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m03 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m10 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m11 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m12 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m13 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m20 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m21 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m22 * 1000f);
                h = h * 31 + Mathf.RoundToInt(m.m23 * 1000f);
                return h;
            }
        }

        private static int ComputeClothPrePoseHash(Matrix4x4[] clothPreSkins, Matrix4x4 clothFallbackPre)
        {
            unchecked
            {
                int h = HashMatrix(17, clothFallbackPre);
                if (clothPreSkins != null)
                {
                    h = h * 31 + clothPreSkins.Length;
                    for (int i = 0; i < clothPreSkins.Length; i++)
                        h = HashMatrix(h, clothPreSkins[i]);
                }
                return h;
            }
        }

        private static int ComputeBodyPrePoseHash(List<BodyRefMeshData> bodyInputs)
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < bodyInputs.Count; i++)
                {
                    h = HashMatrix(h, bodyInputs[i].FallbackPreWorld);
                    Matrix4x4[] pre = bodyInputs[i].PreSkinMats;
                    if (pre != null)
                    {
                        h = h * 31 + pre.Length;
                        for (int b = 0; b < pre.Length; b++)
                            h = HashMatrix(h, pre[b]);
                    }
                }
                return h;
            }
        }

        private bool PrepareAndDispatchBodyHash(
            ComputeShader shader,
            List<BodyRefMeshData> bodyInputs,
            BodyClothSettings settings,
            out int totalBodyTris,
            out int effectiveMaxHashNodes,
            out int hashNodeCap,
            out float cellSize,
            out float maxQueryDist,
            out float dCap)
        {
            totalBodyTris = 0;
            effectiveMaxHashNodes = 0;
            hashNodeCap = 0;
            cellSize = 0.05f;
            dCap = settings != null ? settings.dCap : 0.025f;
            maxQueryDist = Mathf.Max(dCap * 2.2f, dCap + 0.045f);

            int totalBodyVerts = 0;
            int totalBodyMats = 0;
            int staticSig = 17;
            for (int i = 0; i < bodyInputs.Count; i++)
            {
                totalBodyVerts += bodyInputs[i].RestPos.Length;
                totalBodyTris += bodyInputs[i].Indices.Length / 3;
                totalBodyMats += bodyInputs[i].PostSkinMats.Length + 1;
                staticSig = unchecked(staticSig * 31 + bodyInputs[i].Signature);
                staticSig = unchecked(staticSig * 31 + bodyInputs[i].PostSkinMats.Length);
            }
            if (staticSig == 0) staticSig = 1;
            if (totalBodyVerts == 0 || totalBodyTris == 0) return false;

            bool needStaticUpload = _uploadedBodyStaticSig != staticSig
                || _bodyRestVerts == null || !_bodyRestVerts.IsValid() || _bodyRestVerts.count < totalBodyVerts
                || _bodyRestNormals == null || !_bodyRestNormals.IsValid() || _bodyRestNormals.count < totalBodyVerts
                || _bodyBoneIndices == null || !_bodyBoneIndices.IsValid() || _bodyBoneIndices.count < totalBodyVerts
                || _bodyBoneWeights == null || !_bodyBoneWeights.IsValid() || _bodyBoneWeights.count < totalBodyVerts
                || _bodyIndices == null || !_bodyIndices.IsValid() || _bodyIndices.count < totalBodyTris * 3;

            var bodyPostMats = new Matrix4x4[Math.Max(1, totalBodyMats)];
            Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            Vector4[] bodyVerts4 = needStaticUpload ? new Vector4[totalBodyVerts] : null;
            Vector4[] bodyNorms4 = needStaticUpload ? new Vector4[totalBodyVerts] : null;
            Vector4[] bodyBi = needStaticUpload ? new Vector4[totalBodyVerts] : null;
            Vector4[] bodyBw = needStaticUpload ? new Vector4[totalBodyVerts] : null;
            uint[] bodyTris = needStaticUpload ? new uint[totalBodyTris * 3] : null;

            int vOff = 0, tOff = 0, mOff = 0;
            for (int i = 0; i < bodyInputs.Count; i++)
            {
                BodyRefMeshData b = bodyInputs[i];
                int n = b.RestPos.Length;
                int maxB = b.PostSkinMats.Length - 1;
                int fbIdx = mOff + b.PostSkinMats.Length;

                if (needStaticUpload)
                {
                    for (int v = 0; v < n; v++)
                    {
                        Vector3 p = b.RestPos[v];
                        Vector3 nr = b.RestNormals[v];
                        bodyVerts4[vOff + v] = new Vector4(p.x, p.y, p.z, 1f);
                        bodyNorms4[vOff + v] = new Vector4(nr.x, nr.y, nr.z, 0f);
                        Vector4 bw = b.BoneWeights[v];
                        float wSum = bw.x + bw.y + bw.z + bw.w;
                        if (wSum < 1e-4f || maxB < 0)
                        {
                            bodyBi[vOff + v] = new Vector4(fbIdx, 0f, 0f, 0f);
                            bodyBw[vOff + v] = new Vector4(1f, 0f, 0f, 0f);
                        }
                        else
                        {
                            Vector4 bi = b.BoneIndices[v];
                            bodyBi[vOff + v] = new Vector4(
                                Mathf.Clamp((int)bi.x, 0, maxB) + mOff,
                                Mathf.Clamp((int)bi.y, 0, maxB) + mOff,
                                Mathf.Clamp((int)bi.z, 0, maxB) + mOff,
                                Mathf.Clamp((int)bi.w, 0, maxB) + mOff);
                            bodyBw[vOff + v] = bw;
                        }
                    }
                    int localTriCount = b.Indices.Length / 3;
                    byte[] bFlags = b.TriBoundaryFlags;
                    for (int t = 0; t < localTriCount; t++)
                    {
                        byte fl = bFlags != null && t < bFlags.Length ? bFlags[t] : (byte)0;
                        uint u0 = (uint)(vOff + b.Indices[t * 3 + 0])
                            | (((fl & 1u) != 0u ? 1u : 0u) << 31)
                            | (((fl & 8u) != 0u ? 1u : 0u) << 30);
                        uint u1 = (uint)(vOff + b.Indices[t * 3 + 1])
                            | (((fl & 2u) != 0u ? 1u : 0u) << 31)
                            | (((fl & 16u) != 0u ? 1u : 0u) << 30);
                        uint u2 = (uint)(vOff + b.Indices[t * 3 + 2])
                            | (((fl & 4u) != 0u ? 1u : 0u) << 31)
                            | (((fl & 32u) != 0u ? 1u : 0u) << 30);
                        bodyTris[tOff + t * 3 + 0] = u0;
                        bodyTris[tOff + t * 3 + 1] = u1;
                        bodyTris[tOff + t * 3 + 2] = u2;
                    }
                }

                Array.Copy(b.PostSkinMats, 0, bodyPostMats, mOff, b.PostSkinMats.Length);
                bodyPostMats[fbIdx] = b.FallbackPostWorld;

                for (int v = 0; v < n; v += Math.Max(1, n / 128))
                {
                    Vector4 bw = b.BoneWeights[v];
                    float wSum = bw.x + bw.y + bw.z + bw.w;
                    Matrix4x4 sampleMat = (wSum >= 1e-4f && maxB >= 0)
                        ? b.PostSkinMats[Mathf.Clamp((int)b.BoneIndices[v].x, 0, maxB)]
                        : b.FallbackPostWorld;
                    Vector3 wp = sampleMat.MultiplyPoint3x4(b.RestPos[v]);
                    bMin = Vector3.Min(bMin, wp);
                    bMax = Vector3.Max(bMax, wp);
                }

                vOff += n;
                tOff += b.Indices.Length;
                mOff += b.PostSkinMats.Length + 1;
            }

            float diag = Vector3.Distance(bMin, bMax);
            cellSize = Mathf.Clamp(Mathf.Max(diag / 36f, maxQueryDist * 0.75f), 0.045f, 0.165f);
            int maxHashNodes = ComputeMaxHashNodes(bodyInputs, totalBodyTris, cellSize, out hashNodeCap);

            EnsureBuffer(ref _bodyRestVerts, totalBodyVerts, 16);
            EnsureBuffer(ref _bodyRestNormals, totalBodyVerts, 16);
            EnsureBuffer(ref _bodyBoneIndices, totalBodyVerts, 16);
            EnsureBuffer(ref _bodyBoneWeights, totalBodyVerts, 16);
            EnsureBuffer(ref _bodyIndices, totalBodyTris * 3, 4);
            EnsureBuffer(ref _bodyPostSkinMats, bodyPostMats.Length, 64);
            EnsureBuffer(ref _bodyTriWorld, totalBodyTris, 112);
            EnsureBuffer(ref _cellHead, HashTableSize, 4);
            EnsureBuffer(ref _hashNodes, maxHashNodes, HashNodeStride);
            EnsureBuffer(ref _hashCounter, HashCounterLength, 4);
            effectiveMaxHashNodes = Math.Min(_hashNodes.count, hashNodeCap);

            if (needStaticUpload)
            {
                _bodyRestVerts.SetData(bodyVerts4);
                _bodyRestNormals.SetData(bodyNorms4);
                _bodyBoneIndices.SetData(bodyBi);
                _bodyBoneWeights.SetData(bodyBw);
                _bodyIndices.SetData(bodyTris);
                _uploadedBodyStaticSig = staticSig;
            }
            _bodyPostSkinMats.SetData(bodyPostMats);

            shader.SetInt("_BodyTriCount", totalBodyTris);
            shader.SetInt("_HashMask", (int)HashMask);
            shader.SetInt("_MaxHashNodes", effectiveMaxHashNodes);
            shader.SetFloat("_CellSize", cellSize);
            shader.SetFloat("_MaxQueryDist", maxQueryDist);
            shader.SetFloat("_DCap", dCap);
            shader.SetMatrix("_BodyFallbackWorld", bodyInputs[0].FallbackPostWorld);

            int k0 = shader.FindKernel("K0_ClearHash");
            shader.SetBuffer(k0, "_RWCellHead", _cellHead);
            shader.SetBuffer(k0, "_RWHashCounter", _hashCounter);
            shader.Dispatch(k0, (HashTableSize + 255) / 256, 1, 1);

            int k1 = shader.FindKernel("K1_SkinAndHash");
            shader.SetBuffer(k1, "_BodyRestVerts", _bodyRestVerts);
            shader.SetBuffer(k1, "_BodyRestNormals", _bodyRestNormals);
            shader.SetBuffer(k1, "_BodyBoneIndices", _bodyBoneIndices);
            shader.SetBuffer(k1, "_BodyBoneWeights", _bodyBoneWeights);
            shader.SetBuffer(k1, "_BodyIndices", _bodyIndices);
            shader.SetBuffer(k1, "_BodyPostSkinMats", _bodyPostSkinMats);
            shader.SetBuffer(k1, "_RWBodyTriWorld", _bodyTriWorld);
            shader.SetBuffer(k1, "_RWCellHead", _cellHead);
            shader.SetBuffer(k1, "_RWHashNodes", _hashNodes);
            shader.SetBuffer(k1, "_RWHashCounter", _hashCounter);
            shader.Dispatch(k1, (totalBodyTris + 63) / 64, 1, 1);

            int cellSizeBucket = Mathf.RoundToInt(cellSize * 1000f);
            MaybeScheduleHashOverflowCheck(totalBodyTris, effectiveMaxHashNodes, cellSizeBucket, hashNodeCap);
            return true;
        }

        private Mesh DispatchComputePipeline(
            ComputeShader shader,
            int targetRendererId,
            Mesh sourceMesh,
            RestMeshCacheEntry rest,
            List<BodyRefMeshData> bodyInputs,
            Matrix4x4[] clothPreSkins,
            Matrix4x4[] clothPostSkins,
            Matrix4x4 clothFallbackPre,
            Matrix4x4 clothFallbackPost,
            BodyClothSettings settings,
            Mesh reusePreviewMesh = null,
            bool applyClothDisplacement = true)
        {
            int totalBodyTris;
            int effectiveMaxHashNodes;
            int hashNodeCap;
            float cellSize;
            float maxQueryDist;
            float dCap;

            if (_inFrameBatch && _batchGpuBodyReady)
            {
                totalBodyTris = _batchTotalBodyTris;
                effectiveMaxHashNodes = _batchEffectiveMaxHashNodes;
                hashNodeCap = _batchHashNodeCap;
                cellSize = _batchCellSize;
                maxQueryDist = _batchMaxQueryDist;
                dCap = _batchDCap;
            }
            else if (!PrepareAndDispatchBodyHash(
                shader,
                bodyInputs,
                settings,
                out totalBodyTris,
                out effectiveMaxHashNodes,
                out hashNodeCap,
                out cellSize,
                out maxQueryDist,
                out dCap))
            {
                return CreateSkeletonDeltaPreviewMeshInternal(
                    targetRendererId, sourceMesh, rest, clothPreSkins, clothPostSkins, clothFallbackPre, clothFallbackPost, reusePreviewMesh);
            }

            int clothVc = rest.ClothVertCount;
            Matrix4x4[] cPre = clothPreSkins != null && clothPreSkins.Length > 0 ? clothPreSkins : new[] { clothFallbackPre };
            Matrix4x4[] cPost = clothPostSkins != null && clothPostSkins.Length > 0 ? clothPostSkins : new[] { clothFallbackPost };
            int maxClothMat = Math.Min(cPre.Length, cPost.Length) - 1;

            var buffers = GetClothSet(rest, maxClothMat);
            EnsureBuffer(ref _clothPreSkinMats, cPre.Length, 64);
            EnsureBuffer(ref _clothPostSkinMats, cPost.Length, 64);

            EnsureBuffer(ref _dispPing, clothVc, 16);
            EnsureBuffer(ref _dispPong, clothVc, 16);
            EnsureBuffer(ref _pushNormal, clothVc, 16);
            EnsureBuffer(ref _clothPostPos, clothVc, 16);
            EnsureBuffer(ref _outVerts, clothVc, 16);
            EnsureBuffer(ref _outNormals, clothVc, 16);

            bool writeHeatmap = HeatmapEnabled;
            if (writeHeatmap)
                EnsureBuffer(ref _heatmapOut, clothVc, 8);
            else
                EnsureBuffer(ref _dummyHeatmapOut, 1, 8);

            _clothPreSkinMats.SetData(cPre);
            _clothPostSkinMats.SetData(cPost);

            float epsMin = settings != null ? settings.epsilonMin : 0.0015f;
            float lap = settings != null ? settings.laplacianStiffness : 0.35f;

            shader.SetInt("_BodyTriCount", totalBodyTris);
            shader.SetInt("_ClothVertCount", clothVc);
            shader.SetInt("_HashMask", (int)HashMask);
            shader.SetInt("_MaxHashNodes", effectiveMaxHashNodes);
            shader.SetFloat("_CellSize", cellSize);
            shader.SetFloat("_MaxQueryDist", maxQueryDist);
            shader.SetFloat("_EpsilonMin", epsMin);
            shader.SetFloat("_DCap", dCap);
            shader.SetFloat("_LaplacianStiffness", lap);
            shader.SetFloat("_MaxKeptDepth", BodyClothGuard.MaxKeptDepth);
            shader.SetMatrix("_ClothFallbackPre", clothFallbackPre);
            shader.SetMatrix("_ClothFallbackPost", clothFallbackPost);

            ComputeBuffer finalDisp = _dispPing;
            if (applyClothDisplacement)
            {
                // K2_QueryClearance (3 UAVs)
                int k2 = shader.FindKernel("K2_QueryClearance");
                shader.SetBuffer(k2, "_ClothRestVerts", buffers.RestVerts);
                shader.SetBuffer(k2, "_ClothBoneIndices", buffers.BoneIndices);
                shader.SetBuffer(k2, "_ClothBoneWeights", buffers.BoneWeights);
                shader.SetBuffer(k2, "_ClothPreSkinMats", _clothPreSkinMats);
                shader.SetBuffer(k2, "_ClothPostSkinMats", _clothPostSkinMats);
                shader.SetBuffer(k2, "_ClothOrigClearance", buffers.OrigClearance);
                shader.SetBuffer(k2, "_BodyTriWorld", _bodyTriWorld);
                shader.SetBuffer(k2, "_CellHead", _cellHead);
                shader.SetBuffer(k2, "_HashNodes", _hashNodes);
                shader.SetBuffer(k2, "_RWDispPing", _dispPing);
                shader.SetBuffer(k2, "_RWPushNormal", _pushNormal);
                shader.SetBuffer(k2, "_RWPostPos", _clothPostPos);
                shader.Dispatch(k2, (clothVc + 63) / 64, 1, 1);

                // K3_SmoothField (1 UAV, ping-pong 4 iterations)
                int k3 = shader.FindKernel("K3_SmoothField");
                shader.SetBuffer(k3, "_ClothAdjOffsets", buffers.AdjOffsets);
                shader.SetBuffer(k3, "_ClothAdjNeighbors", buffers.AdjNeighbors);
                shader.SetBuffer(k3, "_ClothAdjWeights", buffers.AdjWeights);
                shader.SetBuffer(k3, "_ClothVertStiff", buffers.VertStiff);
                shader.SetBuffer(k3, "_PushNormal", _pushNormal);

                for (int it = 0; it < SmoothIterations; it++)
                {
                    bool even = (it & 1) == 0;
                    ComputeBuffer src = even ? _dispPing : _dispPong;
                    ComputeBuffer dst = even ? _dispPong : _dispPing;
                    shader.SetBuffer(k3, "_DispIn", src);
                    shader.SetBuffer(k3, "_RWDispOut", dst);
                    shader.Dispatch(k3, (clothVc + 63) / 64, 1, 1);
                    finalDisp = dst;
                }

                if (_dispScratch.Length < clothVc)
                {
                    _dispScratch = new Vector4[clothVc];
                    _pushNormalScratch = new Vector4[clothVc];
                    _postPosScratch = new Vector4[clothVc];
                }
                finalDisp.GetData(_dispScratch, 0, 0, clothVc);
                if (HasContact(_dispScratch, clothVc))
                {
                    _pushNormal.GetData(_pushNormalScratch, 0, 0, clothVc);
                    _clothPostPos.GetData(_postPosScratch, 0, 0, clothVc);
                    KeepClothInOnePiece(rest, settings, _postPosScratch, _pushNormalScratch, _dispScratch);
                    finalDisp.SetData(_dispScratch, 0, 0, clothVc);
                }
            }

            // K4_ApplyPreview (3 UAVs <= 8 D3D11 SM5.0 limit) - always bind all SRVs/UAVs for D3D11/Vulkan safety
            shader.SetInt("_ApplyDisplacement", applyClothDisplacement ? 1 : 0);
            shader.SetInt("_WriteHeatmap", writeHeatmap ? 1 : 0);
            shader.SetInt("_HeatmapOutCount", writeHeatmap ? clothVc : 0);
            shader.SetInt("_ClothAdjOffsetsCount", rest.Graph.OrigAdjOffsets.Length);
            shader.SetInt("_ClothAdjNeighborsCount", rest.Graph.OrigAdjNeighbors.Length);

            int k4 = shader.FindKernel("K4_ApplyPreview");
            shader.SetBuffer(k4, "_ClothRestVerts", buffers.RawRestVerts);
            shader.SetBuffer(k4, "_ClothRestNormals", buffers.RawRestNormals);
            shader.SetBuffer(k4, "_ClothBoneIndices", buffers.BoneIndices);
            shader.SetBuffer(k4, "_ClothBoneWeights", buffers.BoneWeights);
            shader.SetBuffer(k4, "_ClothPreSkinMats", _clothPreSkinMats);
            shader.SetBuffer(k4, "_ClothPostSkinMats", _clothPostSkinMats);
            shader.SetBuffer(k4, "_DispIn", finalDisp);
            shader.SetBuffer(k4, "_BodyTriWorld", _bodyTriWorld);
            shader.SetBuffer(k4, "_CellHead", _cellHead);
            shader.SetBuffer(k4, "_HashNodes", _hashNodes);
            shader.SetBuffer(k4, "_ClothOrigClearance", buffers.OrigClearance);
            shader.SetBuffer(k4, "_ClothAdjOffsets", buffers.AdjOffsets);
            shader.SetBuffer(k4, "_ClothAdjNeighbors", buffers.AdjNeighbors);
            shader.SetBuffer(k4, "_RWOutVerts", _outVerts);
            shader.SetBuffer(k4, "_RWOutNormals", _outNormals);
            shader.SetBuffer(k4, "_RWHeatmapOut", writeHeatmap ? _heatmapOut : _dummyHeatmapOut);
            shader.Dispatch(k4, (clothVc + 63) / 64, 1, 1);

            if (_readVertsScratch.Length < clothVc)
            {
                _readVertsScratch = new Vector4[clothVc];
                _readNormalsScratch = new Vector4[clothVc];
            }
            _outVerts.GetData(_readVertsScratch, 0, 0, clothVc);
            _outNormals.GetData(_readNormalsScratch, 0, 0, clothVc);

            if (writeHeatmap)
            {
                if (_readHeatmapScratch.Length < clothVc)
                    _readHeatmapScratch = new Vector2[clothVc];
                _heatmapOut.GetData(_readHeatmapScratch, 0, 0, clothVc);
                float safeFallbackClearance = maxQueryDist;
                for (int i = 0; i < clothVc; i++)
                {
                    Vector2 hm = _readHeatmapScratch[i];
                    float c = (!float.IsNaN(hm.x) && !float.IsInfinity(hm.x)) ? hm.x : safeFallbackClearance;
                    float s = (!float.IsNaN(hm.y) && !float.IsInfinity(hm.y) && hm.y >= 0f) ? hm.y : 0f;
                    _readHeatmapScratch[i] = new Vector2(c, s);
                }
                RecordRendererHeatmapStats(targetRendererId, _readHeatmapScratch, clothVc, usedCpuFallback: false);
            }

            if (_outPosScratch.Length < clothVc)
            {
                _outPosScratch = new Vector3[clothVc];
                _outNrmScratch = new Vector3[clothVc];
            }
            var outPos = _outPosScratch;
            var outNrm = _outNrmScratch;
            Vector3[] dPos = rest.ActiveDeltaPos;
            Vector3[] dNrm = rest.ActiveDeltaNrm;
            for (int i = 0; i < clothVc; i++)
            {
                Vector4 vp = _readVertsScratch[i];
                Vector4 vn = _readNormalsScratch[i];
                Vector3 p = new Vector3(vp.x, vp.y, vp.z);
                Vector3 n = new Vector3(vn.x, vn.y, vn.z);
                if (!IsFiniteVector(p)) p = rest.LiveRestPos[i];
                if (!IsFiniteVector(n)) n = rest.LiveRestNormals[i];
                if (dPos != null)
                {
                    p -= dPos[i];
                    n -= dNrm[i];
                }
                outPos[i] = p;
                outNrm[i] = n;
            }

            if (reusePreviewMesh != null && reusePreviewMesh.vertexCount == clothVc)
            {
                reusePreviewMesh.SetVertices(outPos, 0, clothVc);
                reusePreviewMesh.SetNormals(outNrm, 0, clothVc);
                if (writeHeatmap)
                    reusePreviewMesh.SetUVs(HeatmapUvChannel, _readHeatmapScratch, 0, clothVc);
                reusePreviewMesh.RecalculateBounds();
                return reusePreviewMesh;
            }

            Mesh previewMesh = UnityEngine.Object.Instantiate(sourceMesh);
            previewMesh.name = sourceMesh.name + "_MCR_BodyStudioPreview";
            previewMesh.hideFlags = HideFlags.HideAndDontSave;
            previewMesh.MarkDynamic();
            previewMesh.SetVertices(outPos, 0, clothVc);
            previewMesh.SetNormals(outNrm, 0, clothVc);
            if (writeHeatmap)
                previewMesh.SetUVs(HeatmapUvChannel, _readHeatmapScratch, 0, clothVc);
            previewMesh.RecalculateBounds();
            return previewMesh;
        }

        private static Mesh CreateSkeletonDeltaPreviewMeshInternal(
            int targetRendererId,
            Mesh sourceMesh,
            RestMeshCacheEntry rest,
            Matrix4x4[] preSkins,
            Matrix4x4[] postSkins,
            Matrix4x4 fbPre,
            Matrix4x4 fbPost,
            Mesh reusePreviewMesh = null)
        {
            int vc = rest.ClothVertCount;
            var outPos = new Vector3[vc];
            var outNrm = new Vector3[vc];
            Vector3[] dPos = rest.ActiveDeltaPos;
            Vector3[] dNrm = rest.ActiveDeltaNrm;
            bool writeHeatmap = HeatmapEnabled;
            Vector3[] preWorldPos = writeHeatmap ? new Vector3[vc] : null;
            Vector3[] postWorldPos = writeHeatmap ? new Vector3[vc] : null;
            Vector2[] hmUv = writeHeatmap ? new Vector2[vc] : null;

            if (preSkins == null || postSkins == null)
            {
                Matrix4x4 delta = ComputeSafeAffineDelta(in fbPre, in fbPost);
                for (int i = 0; i < vc; i++)
                {
                    if (writeHeatmap)
                    {
                        preWorldPos[i] = fbPre.MultiplyPoint3x4(rest.LiveRestPos[i]);
                        postWorldPos[i] = fbPost.MultiplyPoint3x4(rest.LiveRestPos[i]);
                    }
                    Vector3 vObj = delta.MultiplyPoint3x4(rest.LiveRestPos[i]);
                    Vector3 nObj = BodyStudioMeshEval.TransformNormalSafe(in delta, rest.LiveRestNormals[i]);
                    if (dPos != null)
                    {
                        vObj -= dPos[i];
                        nObj -= dNrm[i];
                    }
                    outPos[i] = vObj;
                    outNrm[i] = nObj;
                }
            }
            else
            {
                for (int i = 0; i < vc; i++)
                {
                    Matrix4x4 mPre = BlendTop4(rest.BoneIndices[i], rest.BoneWeights[i], preSkins, fbPre);
                    Matrix4x4 mPost = BlendTop4(rest.BoneIndices[i], rest.BoneWeights[i], postSkins, fbPost);
                    Vector3 pW = mPost.MultiplyPoint3x4(rest.LiveRestPos[i]);
                    if (writeHeatmap)
                    {
                        preWorldPos[i] = mPre.MultiplyPoint3x4(rest.LiveRestPos[i]);
                        postWorldPos[i] = pW;
                    }
                    Vector3 nW = BodyStudioMeshEval.TransformNormalSafe(in mPost, rest.LiveRestNormals[i]);
                    Vector3 vObj = InvertAffinePoint(in mPre, pW);
                    Vector3 nObj = TransformNormalByTranspose(in mPre, nW);
                    if (dPos != null)
                    {
                        vObj -= dPos[i];
                        nObj -= dNrm[i];
                    }
                    outPos[i] = vObj;
                    outNrm[i] = nObj;
                }
            }

            if (writeHeatmap)
            {
                uint[] adjOffsets = rest.Graph.OrigAdjOffsets;
                uint[] adjNeighbors = rest.Graph.OrigAdjNeighbors;
                for (int i = 0; i < vc; i++)
                {
                    float maxStrain = 0f;
                    if (i + 1 < adjOffsets.Length && adjNeighbors.Length > 0)
                    {
                        uint start = adjOffsets[i];
                        uint end = (uint)Math.Min(adjOffsets[i + 1], (uint)adjNeighbors.Length);
                        uint cappedEnd = Math.Min(end, start + 256u);
                        for (uint e = start; e < cappedEnd; e++)
                        {
                            int nbr = (int)adjNeighbors[e];
                            if ((uint)nbr >= (uint)vc || nbr == i) continue;
                            float lRest = Vector3.Distance(preWorldPos[i], preWorldPos[nbr]);
                            float lDef = Vector3.Distance(postWorldPos[i], postWorldPos[nbr]);
                            float strain = Mathf.Abs(lDef - lRest) / Mathf.Max(lRest, 1e-5f);
                            if (strain > maxStrain) maxStrain = strain;
                        }
                    }
                    hmUv[i] = new Vector2(0.1f, maxStrain);
                }
                RecordRendererHeatmapStats(targetRendererId, hmUv, vc, usedCpuFallback: true);
            }

            if (reusePreviewMesh != null && reusePreviewMesh.vertexCount == vc)
            {
                reusePreviewMesh.SetVertices(outPos, 0, vc);
                reusePreviewMesh.SetNormals(outNrm, 0, vc);
                if (writeHeatmap)
                    reusePreviewMesh.SetUVs(HeatmapUvChannel, hmUv, 0, vc);
                reusePreviewMesh.RecalculateBounds();
                return reusePreviewMesh;
            }

            Mesh previewMesh = UnityEngine.Object.Instantiate(sourceMesh);
            previewMesh.name = sourceMesh.name + "_MCR_BodyStudioPreview";
            previewMesh.hideFlags = HideFlags.HideAndDontSave;
            previewMesh.MarkDynamic();
            previewMesh.SetVertices(outPos, 0, vc);
            previewMesh.SetNormals(outNrm, 0, vc);
            if (writeHeatmap)
                previewMesh.SetUVs(HeatmapUvChannel, hmUv, 0, vc);
            previewMesh.RecalculateBounds();
            return previewMesh;
        }

        // disp.w: 0 or less without a contact, else the distance to push out. Rigid pieces store -1 - distance.
        private static bool HasContact(Vector4[] disp, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (disp[i].w > 0f || disp[i].w < -1f) return true;
            }
            return false;
        }

        // The smoothing alone leaves neighbours that disagree torn apart and rigid pieces behind, so the preview ends with
        // the same steps as the build.
        private static void KeepClothInOnePiece(
            RestMeshCacheEntry rest, BodyClothSettings settings, Vector4[] postPos, Vector4[] pushNormal, Vector4[] disp)
        {
            if (settings == null) settings = BodyClothSettings.Default();
            BodyClothGraph graph = rest.Graph;
            int wc = graph.WeldCount;
            var weldPost = new Vector3[wc];
            var weldNormal = new Vector3[wc];
            var weldOrigDist = new float[wc];
            var need = new float[wc];
            var u = new Vector3[wc];
            for (int w = 0; w < wc; w++)
            {
                int v = graph.WeldToVerts[w][0];
                weldPost[w] = postPos[v];
                weldOrigDist[w] = rest.OrigClearance[v] + (graph.IsWeldRigid[w] ? RigidClearanceOffset : 0f);
                Vector3 d = disp[v];
                if (!IsFiniteVector(d) || !IsFiniteVector(weldPost[w])) continue;
                u[w] = d;
                weldNormal[w] = pushNormal[v];
                need[w] = Mathf.Max(0f, graph.IsWeldRigid[w] ? -1f - disp[v].w : disp[v].w);
            }

            BodyClothGuard.ApplyDisplacementSlopeGuard(graph, rest.Tris, weldPost, need, weldNormal, settings.maxEdgeStrain, u);
            BodyClothGuard.ApplyRigidIslandsKabsch(graph, rest.WeldRestWorld, weldPost, weldOrigDist, need, weldNormal, settings.dCap, u);

            for (int v = 0; v < rest.ClothVertCount; v++)
            {
                Vector3 d = u[graph.VertToWeld[v]];
                if (!IsFiniteVector(d)) d = Vector3.zero;
                disp[v] = new Vector4(d.x, d.y, d.z, disp[v].w);
            }
        }

        private static Mesh SolveCpuFallbackPreview(
            int targetRendererId,
            Mesh sourceMesh,
            RestMeshCacheEntry rest,
            List<BodyRefMeshData> bodyInputs,
            Matrix4x4[] clothPreSkins,
            Matrix4x4[] clothPostSkins,
            Matrix4x4 clothFallbackPre,
            Matrix4x4 clothFallbackPost,
            BodyClothSettings settings,
            Mesh reusePreviewMesh = null,
            bool applyClothDisplacement = true)
        {
            var bodySurfaces = new List<(Vector3[] verts, int[] tris)>(bodyInputs.Count);
            for (int i = 0; i < bodyInputs.Count; i++)
            {
                var b = bodyInputs[i];
                var bWorld = new Vector3[b.RestPos.Length];
                EvaluateTop4Skinned(b.RestPos, b.BoneIndices, b.BoneWeights, b.PostSkinMats, b.FallbackPostWorld, bWorld);
                bodySurfaces.Add((bWorld, b.Indices));
            }
            BodySurfaceBvh postBvh = BodySurfaceBvh.BuildFromWorldSurfaces(bodySurfaces);

            int vc = rest.ClothVertCount;
            var disp = new Vector3[vc];
            var pushN = new Vector3[vc];
            var deltaReq = new float[vc];
            var postPos = new Vector3[vc];
            var preMats = new Matrix4x4[vc];
            var postMats = new Matrix4x4[vc];

            float epsMin = settings != null ? settings.epsilonMin : 0.0015f;
            float dCap = settings != null ? settings.dCap : 0.025f;
            float lap = settings != null ? settings.laplacianStiffness : 0.35f;
            float maxQueryDist = Mathf.Max(dCap * 2.2f, dCap + 0.045f);
            int[] stack = new int[64];

            for (int i = 0; i < vc; i++)
            {
                Matrix4x4 mPre = clothPreSkins != null && clothPreSkins.Length > 0
                    ? BlendTop4(rest.BoneIndices[i], rest.BoneWeights[i], clothPreSkins, clothFallbackPre)
                    : clothFallbackPre;
                Matrix4x4 mPost = clothPostSkins != null && clothPostSkins.Length > 0
                    ? BlendTop4(rest.BoneIndices[i], rest.BoneWeights[i], clothPostSkins, clothFallbackPost)
                    : clothFallbackPost;
                preMats[i] = mPre;
                postMats[i] = mPost;
                if (!applyClothDisplacement)
                    continue;

                postPos[i] = mPost.MultiplyPoint3x4(rest.RestPos[i]);

                float dOrig = rest.OrigClearance[i];
                bool rigid = dOrig < -0.5f * RigidClearanceOffset;
                if (rigid)
                {
                    dOrig += RigidClearanceOffset;
                    deltaReq[i] = -1f;
                }
                if (dOrig < -BodyClothGuard.MaxKeptDepth)
                    continue;

                if (!postBvh.QueryClosest(postPos[i], maxQueryDist * maxQueryDist, out float dNew, out Vector3 nOut, out _, stack))
                    continue;

                float nScale = ComputeShrinkScaleAlongNormal(in mPre, in mPost, nOut);
                float effEps = epsMin * nScale;
                float effCap = dCap * nScale;
                float dTarget = dOrig > 0f ? Mathf.Max(effEps, Mathf.Min(dOrig * nScale, effCap)) : dOrig;
                float maxFalseInsideDepth = Mathf.Max(effCap * 2.0f, 0.045f * nScale);
                float distantRestThresh = Mathf.Max(dCap * 3.0f, 0.075f);
                bool falseInside = (dNew < -maxFalseInsideDepth) || (dOrig > distantRestThresh && dNew < -0.02f * nScale);
                if (!falseInside && dNew < dTarget)
                {
                    float maxPush = Mathf.Max(effCap * 1.8f, 0.045f * nScale);
                    float dd = Mathf.Min(dTarget - dNew, maxPush);
                    pushN[i] = nOut;
                    deltaReq[i] = rigid ? -1f - dd : dd;
                    if (!rigid) disp[i] = nOut * dd;
                }
            }

            if (applyClothDisplacement)
            {
                var dispNext = new Vector3[vc];
                for (int it = 0; it < SmoothIterations; it++)
                {
                    for (int i = 0; i < vc; i++)
                    {
                        if (deltaReq[i] < -0.5f) { dispNext[i] = Vector3.zero; continue; }
                        uint start = rest.Graph.OrigAdjOffsets[i];
                        uint end = rest.Graph.OrigAdjOffsets[i + 1];
                        Vector3 sum = Vector3.zero;
                        float wSum = 0f;
                        for (uint e = start; e < end; e++)
                        {
                            uint nb = rest.Graph.OrigAdjNeighbors[e];
                            if (deltaReq[nb] < -0.5f) continue;
                            float w = rest.Graph.OrigAdjSmoothWeights[e];
                            sum += disp[nb] * w;
                            wSum += w;
                        }
                        Vector3 u = disp[i];
                        if (wSum > 1e-8f)
                        {
                            float alpha = Mathf.Clamp(lap * rest.Graph.OrigVertStiffness[i], 0f, 0.85f);
                            u = Vector3.Lerp(u, sum / wSum, alpha);
                        }
                        if (deltaReq[i] > 0f)
                        {
                            float proj = Vector3.Dot(u, pushN[i]);
                            if (proj < deltaReq[i]) u += pushN[i] * (deltaReq[i] - proj);
                        }
                        dispNext[i] = u;
                    }
                    var tmp = disp; disp = dispNext; dispNext = tmp;
                }

                var dispReq = new Vector4[vc];
                for (int i = 0; i < vc; i++) dispReq[i] = new Vector4(disp[i].x, disp[i].y, disp[i].z, deltaReq[i]);
                if (HasContact(dispReq, vc))
                {
                    KeepClothInOnePiece(rest, settings, Array.ConvertAll(postPos, p => (Vector4)p), Array.ConvertAll(pushN, n => (Vector4)n), dispReq);
                    for (int i = 0; i < vc; i++) disp[i] = dispReq[i];
                }
            }

            bool writeHeatmap = HeatmapEnabled;
            Vector3[] finalWorldPos = writeHeatmap ? new Vector3[vc] : null;
            Vector3[] preWorldPos = writeHeatmap ? new Vector3[vc] : null;
            Vector2[] hmUv = writeHeatmap ? new Vector2[vc] : null;

            var outPos = new Vector3[vc];
            var outNrm = new Vector3[vc];
            Vector3[] dPos = rest.ActiveDeltaPos;
            Vector3[] dNrm = rest.ActiveDeltaNrm;
            for (int i = 0; i < vc; i++)
            {
                Vector3 pFinal = postMats[i].MultiplyPoint3x4(rest.LiveRestPos[i]) + disp[i];
                if (writeHeatmap)
                {
                    finalWorldPos[i] = pFinal;
                    preWorldPos[i] = preMats[i].MultiplyPoint3x4(rest.LiveRestPos[i]);
                }
                Vector3 nFinal = BodyStudioMeshEval.TransformNormalSafe(in postMats[i], rest.LiveRestNormals[i]);
                Vector3 vObj = InvertAffinePoint(in preMats[i], pFinal);
                Vector3 nObj = TransformNormalByTranspose(in preMats[i], nFinal);
                if (dPos != null)
                {
                    vObj -= dPos[i];
                    nObj -= dNrm[i];
                }
                outPos[i] = vObj;
                outNrm[i] = nObj;
            }

            if (writeHeatmap)
            {
                float maxQuerySq = maxQueryDist * maxQueryDist;
                float distantRestThresh = Mathf.Max(dCap * 3.0f, 0.075f);
                uint[] adjOffsets = rest.Graph.OrigAdjOffsets;
                uint[] adjNeighbors = rest.Graph.OrigAdjNeighbors;
                for (int i = 0; i < vc; i++)
                {
                    float signedClearance = maxQueryDist;
                    if (postBvh.QueryClosest(finalWorldPos[i], maxQuerySq, out float dHm, out Vector3 nHm, out _, stack))
                    {
                        float nScale = ComputeShrinkScaleAlongNormal(in preMats[i], in postMats[i], nHm);
                        float effCap = dCap * nScale;
                        float dOrig = rest.OrigClearance[i];
                        if (dOrig < -0.5f * RigidClearanceOffset) dOrig += RigidClearanceOffset;
                        float maxFalseInsideDepth = Mathf.Max(effCap * 2.2f, 0.055f * nScale);
                        bool falseInside = (dHm < -maxFalseInsideDepth)
                            || (dOrig > distantRestThresh && dHm < -0.025f * nScale);
                        signedClearance = falseInside ? maxQueryDist : dHm;
                    }

                    float maxStrain = 0f;
                    if (i + 1 < adjOffsets.Length && adjNeighbors.Length > 0)
                    {
                        uint start = adjOffsets[i];
                        uint end = (uint)Math.Min(adjOffsets[i + 1], (uint)adjNeighbors.Length);
                        uint cappedEnd = Math.Min(end, start + 256u);
                        for (uint e = start; e < cappedEnd; e++)
                        {
                            int nbr = (int)adjNeighbors[e];
                            if ((uint)nbr >= (uint)vc || nbr == i) continue;
                            float lRest = Vector3.Distance(preWorldPos[i], preWorldPos[nbr]);
                            float lDef = Vector3.Distance(finalWorldPos[i], finalWorldPos[nbr]);
                            float strain = Mathf.Abs(lDef - lRest) / Mathf.Max(lRest, 1e-5f);
                            if (strain > maxStrain) maxStrain = strain;
                        }
                    }
                    hmUv[i] = new Vector2(signedClearance, maxStrain);
                }
                RecordRendererHeatmapStats(targetRendererId, hmUv, vc, usedCpuFallback: true);
            }

            if (reusePreviewMesh != null && reusePreviewMesh.vertexCount == vc)
            {
                reusePreviewMesh.SetVertices(outPos, 0, vc);
                reusePreviewMesh.SetNormals(outNrm, 0, vc);
                if (writeHeatmap)
                    reusePreviewMesh.SetUVs(HeatmapUvChannel, hmUv, 0, vc);
                reusePreviewMesh.RecalculateBounds();
                return reusePreviewMesh;
            }

            Mesh previewMesh = UnityEngine.Object.Instantiate(sourceMesh);
            previewMesh.name = sourceMesh.name + "_MCR_BodyStudioPreview";
            previewMesh.hideFlags = HideFlags.HideAndDontSave;
            previewMesh.MarkDynamic();
            previewMesh.SetVertices(outPos, 0, vc);
            previewMesh.SetNormals(outNrm, 0, vc);
            if (writeHeatmap)
                previewMesh.SetUVs(HeatmapUvChannel, hmUv, 0, vc);
            previewMesh.RecalculateBounds();
            return previewMesh;
        }

        private static void EvaluateTop4Skinned(
            Vector3[] restPos,
            Vector4[] boneIndices,
            Vector4[] boneWeights,
            Matrix4x4[] mats,
            Matrix4x4 fallbackMat,
            Vector3[] outWorld)
        {
            for (int i = 0; i < restPos.Length; i++)
            {
                Matrix4x4 m = mats != null && mats.Length > 0
                    ? BlendTop4(boneIndices[i], boneWeights[i], mats, fallbackMat)
                    : fallbackMat;
                outWorld[i] = m.MultiplyPoint3x4(restPos[i]);
            }
        }

        private static Matrix4x4 BlendTop4(Vector4 bi, Vector4 bw, Matrix4x4[] mats, Matrix4x4 fallbackMat)
        {
            float sum = bw.x + bw.y + bw.z + bw.w;
            if (sum < 1e-4f) return fallbackMat;
            float inv = 1f / sum;
            Matrix4x4 m = new Matrix4x4();
            Accumulate(ref m, in mats[Mathf.Clamp((int)bi.x, 0, mats.Length - 1)], bw.x * inv);
            if (bw.y > 0f) Accumulate(ref m, in mats[Mathf.Clamp((int)bi.y, 0, mats.Length - 1)], bw.y * inv);
            if (bw.z > 0f) Accumulate(ref m, in mats[Mathf.Clamp((int)bi.z, 0, mats.Length - 1)], bw.z * inv);
            if (bw.w > 0f) Accumulate(ref m, in mats[Mathf.Clamp((int)bi.w, 0, mats.Length - 1)], bw.w * inv);
            return m;
        }

        private static void Accumulate(ref Matrix4x4 dst, in Matrix4x4 src, float w)
        {
            dst.m00 += src.m00 * w; dst.m01 += src.m01 * w; dst.m02 += src.m02 * w; dst.m03 += src.m03 * w;
            dst.m10 += src.m10 * w; dst.m11 += src.m11 * w; dst.m12 += src.m12 * w; dst.m13 += src.m13 * w;
            dst.m20 += src.m20 * w; dst.m21 += src.m21 * w; dst.m22 += src.m22 * w; dst.m23 += src.m23 * w;
            dst.m30 += src.m30 * w; dst.m31 += src.m31 * w; dst.m32 += src.m32 * w; dst.m33 += src.m33 * w;
        }

        private static Matrix4x4[] ToMatrixArray(
            IReadOnlyList<Matrix4x4> list,
            SkinnedMeshRenderer smr,
            Mesh mesh,
            Matrix4x4[] fallback)
        {
            if (list != null && list.Count > 0)
            {
                var arr = new Matrix4x4[list.Count];
                for (int i = 0; i < list.Count; i++) arr[i] = list[i];
                return arr;
            }
            if (fallback != null) return fallback;
            return smr != null && mesh != null ? BuildRawRestSkins(smr, mesh) : null;
        }

        private static bool IsSingular3x3(in Vector3 c0, in Vector3 c1, in Vector3 c2, float det)
        {
            float normSq = c0.sqrMagnitude * c1.sqrMagnitude * c2.sqrMagnitude;
            return Mathf.Abs(det) < 1e-10f || (normSq > 1e-24f && det * det < 1e-12f * normSq);
        }

        private static Matrix4x4 ComputeSafeAffineDelta(in Matrix4x4 pre, in Matrix4x4 post)
        {
            Vector3 c0 = new Vector3(pre.m00, pre.m10, pre.m20);
            Vector3 c1 = new Vector3(pre.m01, pre.m11, pre.m21);
            Vector3 c2 = new Vector3(pre.m02, pre.m12, pre.m22);
            float det = Vector3.Dot(c0, Vector3.Cross(c1, c2));
            if (IsSingular3x3(in c0, in c1, in c2, det))
                return Matrix4x4.identity;
            return pre.inverse * post;
        }

        private static Vector3 InvertAffinePoint(in Matrix4x4 m, Vector3 p)
        {
            Vector3 c0 = new Vector3(m.m00, m.m10, m.m20);
            Vector3 c1 = new Vector3(m.m01, m.m11, m.m21);
            Vector3 c2 = new Vector3(m.m02, m.m12, m.m22);
            Vector3 t = new Vector3(m.m03, m.m13, m.m23);

            Vector3 r0 = Vector3.Cross(c1, c2);
            Vector3 r1 = Vector3.Cross(c2, c0);
            Vector3 r2 = Vector3.Cross(c0, c1);
            float det = Vector3.Dot(c0, r0);
            if (Mathf.Abs(det) < 1e-10f) return p - t;

            float invDet = 1f / det;
            Vector3 d = p - t;
            return new Vector3(Vector3.Dot(r0, d), Vector3.Dot(r1, d), Vector3.Dot(r2, d)) * invDet;
        }

        private static float ComputeShrinkScaleAlongNormal(in Matrix4x4 mPre, in Matrix4x4 mPost, Vector3 worldNormal)
        {
            Vector3 pc0 = new Vector3(mPre.m00, mPre.m10, mPre.m20);
            Vector3 pc1 = new Vector3(mPre.m01, mPre.m11, mPre.m21);
            Vector3 pc2 = new Vector3(mPre.m02, mPre.m12, mPre.m22);
            Vector3 r0 = Vector3.Cross(pc1, pc2);
            Vector3 r1 = Vector3.Cross(pc2, pc0);
            Vector3 r2 = Vector3.Cross(pc0, pc1);
            float det = Vector3.Dot(pc0, r0);
            if (Mathf.Abs(det) < 1e-10f) return 1f;

            float invDet = 1f / det;
            Vector3 vLocal = new Vector3(
                Vector3.Dot(r0, worldNormal),
                Vector3.Dot(r1, worldNormal),
                Vector3.Dot(r2, worldNormal)) * invDet;

            Vector3 qc0 = new Vector3(mPost.m00, mPost.m10, mPost.m20);
            Vector3 qc1 = new Vector3(mPost.m01, mPost.m11, mPost.m21);
            Vector3 qc2 = new Vector3(mPost.m02, mPost.m12, mPost.m22);
            Vector3 vPost = qc0 * vLocal.x + qc1 * vLocal.y + qc2 * vLocal.z;
            return Mathf.Clamp(vPost.magnitude, 0.15f, 1f);
        }

        private static Vector3 TransformNormalByTranspose(in Matrix4x4 m, Vector3 n)
        {
            Vector3 c0 = new Vector3(m.m00, m.m10, m.m20);
            Vector3 c1 = new Vector3(m.m01, m.m11, m.m21);
            Vector3 c2 = new Vector3(m.m02, m.m12, m.m22);
            Vector3 tn = new Vector3(Vector3.Dot(c0, n), Vector3.Dot(c1, n), Vector3.Dot(c2, n));
            float sq = tn.sqrMagnitude;
            return sq > 1e-16f ? tn * (1f / Mathf.Sqrt(sq)) : n;
        }

        private static int ComputeMaxHashNodesCap()
        {
            long cap = AbsoluteMaxHashNodes;
            int vramMB = SystemInfo.graphicsMemorySize;
            if (vramMB > 0)
            {
                // Cap hash pool at ~3.125% of VRAM (e.g., 64 MB on 2 GB GPUs, 128 MB ceiling on 4 GB+ GPUs).
                long vramNodes = ((long)vramMB * 1024L * 1024L / 32L) / HashNodeStride;
                cap = Math.Min(cap, Math.Max(MinHashNodes, vramNodes));
            }
#if UNITY_2021_2_OR_NEWER
            long maxGfxBytes = SystemInfo.maxGraphicsBufferSize;
            if (maxGfxBytes > 0)
            {
                cap = Math.Min(cap, maxGfxBytes / HashNodeStride);
            }
#endif
            cap = (cap / HashNodeAlign) * HashNodeAlign;
            return (int)Math.Max(MinHashNodes, Math.Min(cap, int.MaxValue));
        }

        private int ComputeMaxHashNodes(
            List<BodyRefMeshData> bodyInputs,
            int totalBodyTris,
            float cellSize,
            out int cap)
        {
            cap = ComputeMaxHashNodesCap();
            double avgCells = EstimateAverageCellsPerTriangle(bodyInputs, totalBodyTris, cellSize);
            long expectedMultiplier = (long)Math.Ceiling(avgCells * HashNodeSafetyFactor);
            long multiplier = Math.Max(MinCellsPerTriMultiplier, Math.Min(MaxCellsPerTri, expectedMultiplier));
            long desired = Math.Max(MinHashNodes, (long)totalBodyTris * multiplier);

            if (_overflowMinHashNodesByTris.TryGetValue(totalBodyTris, out int learnedMin) && learnedMin > desired)
                desired = learnedMin;

            long aligned = AlignUp(desired, HashNodeAlign);
            return (int)Math.Min(aligned, cap);
        }

        private static double EstimateAverageCellsPerTriangle(
            List<BodyRefMeshData> bodyInputs,
            int totalBodyTris,
            float cellSize)
        {
            if (totalBodyTris <= 0 || float.IsNaN(cellSize) || float.IsInfinity(cellSize) || cellSize <= 1e-5f)
                return MinCellsPerTriMultiplier;

            int stride = Math.Max(1, totalBodyTris / MaxSampleTriangles);
            double invCell = 1.0 / cellSize;
            double sumCells = 0.0;
            int sampledTris = 0;
            int triCursor = 0;
            int nextSampleTri = 0;

            for (int i = 0; i < bodyInputs.Count; i++)
            {
                BodyRefMeshData b = bodyInputs[i];
                if (b.Indices == null || b.RestPos == null || b.BoneIndices == null || b.PostSkinMats == null || b.PostSkinMats.Length == 0)
                    continue;

                int localTriCount = b.Indices.Length / 3;
                int localStart = nextSampleTri - triCursor;
                if (localStart < localTriCount)
                {
                    int maxMat = b.PostSkinMats.Length - 1;
                    int vertCount = Math.Min(b.RestPos.Length, b.BoneIndices.Length);
                    for (int t = Math.Max(0, localStart); t < localTriCount; t += stride)
                    {
                        int i0 = b.Indices[t * 3];
                        int i1 = b.Indices[t * 3 + 1];
                        int i2 = b.Indices[t * 3 + 2];
                        if ((uint)i0 >= (uint)vertCount || (uint)i1 >= (uint)vertCount || (uint)i2 >= (uint)vertCount)
                            continue;

                        Vector3 p0 = b.PostSkinMats[Mathf.Clamp((int)b.BoneIndices[i0].x, 0, maxMat)].MultiplyPoint3x4(b.RestPos[i0]);
                        Vector3 p1 = b.PostSkinMats[Mathf.Clamp((int)b.BoneIndices[i1].x, 0, maxMat)].MultiplyPoint3x4(b.RestPos[i1]);
                        Vector3 p2 = b.PostSkinMats[Mathf.Clamp((int)b.BoneIndices[i2].x, 0, maxMat)].MultiplyPoint3x4(b.RestPos[i2]);
                        if (!IsFiniteVector(p0) || !IsFiniteVector(p1) || !IsFiniteVector(p2))
                            continue;

                        int sx = EstimateAxisCellCount(p0.x, p1.x, p2.x, invCell);
                        int sy = EstimateAxisCellCount(p0.y, p1.y, p2.y, invCell);
                        int sz = EstimateAxisCellCount(p0.z, p1.z, p2.z, invCell);
                        sumCells += sx * sy * sz;
                        sampledTris++;
                        nextSampleTri = triCursor + t + stride;
                    }
                }
                triCursor += localTriCount;
            }

            return sampledTris > 0 ? sumCells / sampledTris : MinCellsPerTriMultiplier;
        }

        private static int EstimateAxisCellCount(float a, float b, float c, double invCell)
        {
            double minV = Math.Min(a, Math.Min(b, c));
            double maxV = Math.Max(a, Math.Max(b, c));
            double fMin = Math.Floor(minV * invCell);
            double fMax = Math.Floor(maxV * invCell);
            double span = fMax - fMin;
            if (span > 2.0)
            {
                // Matches K1_SkinAndHash 3x3x3 cell-span clamp around the triangle centroid.
                double center = Math.Floor(((double)a + b + c) * (invCell / 3.0));
                double lo = Math.Max(fMin, center - 1.0);
                double hi = Math.Min(fMax, center + 1.0);
                span = Math.Max(0.0, Math.Min(2.0, hi - lo));
            }
            return (int)span + 1;
        }

        private static bool IsFiniteVector(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static long AlignUp(long value, int alignment)
        {
            long rem = value % alignment;
            return rem == 0 ? value : value + (alignment - rem);
        }

        private void MaybeScheduleHashOverflowCheck(int bodyTris, int capacity, int cellSizeBucket, int vramCap)
        {
            if (_disposed || _hashCounter == null || !_hashCounter.IsValid())
                return;

            double now = EditorApplication.timeSinceStartup;
            bool configChanged = bodyTris != _lastCheckedBodyTris
                || capacity != _lastCheckedCapacity
                || cellSizeBucket != _lastCheckedCellBucket;
            if (!configChanged && now < _nextOverflowCheckTime)
                return;

            if (SystemInfo.supportsAsyncGPUReadback)
            {
                if (_readbackPending)
                    return;

                _readbackPending = true;
                _lastCheckedBodyTris = bodyTris;
                _lastCheckedCapacity = capacity;
                _lastCheckedCellBucket = cellSizeBucket;
                _nextOverflowCheckTime = now + OverflowCheckIntervalSeconds;

                int capturedBodyTris = bodyTris;
                int capturedCapacity = capacity;
                int capturedCap = vramCap;
                _pendingReadback = AsyncGPUReadback.Request(_hashCounter, request =>
                {
                    _readbackPending = false;
                    if (_disposed || request.hasError)
                        return;
                    var data = request.GetData<uint>();
                    if (data.Length < HashCounterLength)
                        return;
                    ProcessHashCounterReadback(data[0], data[1], capturedBodyTris, capturedCapacity, capturedCap);
                });
            }
            else if (configChanged)
            {
                // Fallback for environments without AsyncGPUReadback: check once per config change only.
                _lastCheckedBodyTris = bodyTris;
                _lastCheckedCapacity = capacity;
                _lastCheckedCellBucket = cellSizeBucket;
                _nextOverflowCheckTime = now + OverflowCheckIntervalSeconds;

                _hashCounter.GetData(_hashCounterReadback);
                ProcessHashCounterReadback(_hashCounterReadback[0], _hashCounterReadback[1], bodyTris, capacity, vramCap);
            }
        }

        private void ProcessHashCounterReadback(uint attemptedRaw, uint overflowFlag, int bodyTris, int capacity, int vramCap)
        {
            bool overflowed = overflowFlag != 0u || attemptedRaw > (uint)capacity;
            if (!overflowed)
                return;

            bool cappedAtVram = capacity >= vramCap;
            bool wrapped = overflowFlag != 0u && attemptedRaw <= (uint)capacity;
            long attempted = !wrapped ? (long)attemptedRaw : (long)capacity + 1L;
            string attemptedLabel = wrapped ? $"{capacity:N0}+" : $"{attemptedRaw:N0}";
            long warnKey = ((long)(uint)bodyTris << 32)
                | (((long)(uint)capacity & 0x7FFFFFFFL) << 1)
                | (cappedAtVram ? 1L : 0L);

            int nextCapacity = capacity;
            if (!cappedAtVram)
            {
                long target = (long)Math.Ceiling(attempted * 1.25);
                if (target <= capacity)
                    target = Math.Max((long)capacity + HashNodeAlign, (long)Math.Ceiling(capacity * 1.25));
                nextCapacity = (int)Math.Min(AlignUp(target, HashNodeAlign), vramCap);

                if (_overflowMinHashNodesByTris.Count > 32)
                    _overflowMinHashNodesByTris.Clear();
                if (!_overflowMinHashNodesByTris.TryGetValue(bodyTris, out int existing) || nextCapacity > existing)
                {
                    _overflowMinHashNodesByTris[bodyTris] = nextCapacity;
                    HashPoolExpanded?.Invoke();
                }
            }

            if (_warnedOverflowKeys.Count > 64)
                _warnedOverflowKeys.Clear();
            if (!_warnedOverflowKeys.Add(warnKey))
                return;

            if (cappedAtVram)
            {
                Debug.LogWarning(
                    $"[lilMCR BodyStudio] Spatial hash node pool overflowed ({attemptedLabel} / {capacity:N0} nodes for {bodyTris:N0} body triangles) " +
                    $"and reached the VRAM cap ({vramCap:N0} nodes, {(long)vramCap * HashNodeStride / (1024 * 1024)} MB). " +
                    "Clipping preview may miss some triangles on extreme meshes.");
            }
            else
            {
                Debug.LogWarning(
                    $"[lilMCR BodyStudio] Spatial hash node pool overflowed ({attemptedLabel} / {capacity:N0} nodes for {bodyTris:N0} body triangles). " +
                    $"Expanding pool to {nextCapacity:N0} nodes on the next preview update.");
            }
        }

        private static void EnsureBuffer(ref ComputeBuffer buf, int count, int stride)
        {
            int targetCount = Math.Max(1, count);
            if (buf != null && buf.IsValid() && buf.count >= targetCount && buf.stride == stride)
                return;
            if (buf != null)
            {
                buf.Release();
                buf = null;
            }
            buf = new ComputeBuffer(targetCount, stride, ComputeBufferType.Structured);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ActiveInstances.Remove(this);

            if (_readbackPending)
            {
                try
                {
                    if (!_pendingReadback.done)
                        _pendingReadback.WaitForCompletion();
                }
                catch
                {
                    // Ignore backend teardown errors during domain reload or editor quit.
                }
                _readbackPending = false;
            }

            ReleaseBuffer(ref _bodyRestVerts);
            ReleaseBuffer(ref _bodyRestNormals);
            ReleaseBuffer(ref _bodyBoneIndices);
            ReleaseBuffer(ref _bodyBoneWeights);
            ReleaseBuffer(ref _bodyIndices);
            ReleaseBuffer(ref _bodyPostSkinMats);
            ReleaseBuffer(ref _bodyTriWorld);
            ReleaseBuffer(ref _cellHead);
            ReleaseBuffer(ref _hashNodes);
            ReleaseBuffer(ref _hashCounter);

            ReleaseAllClothSets();
            ReleaseBuffer(ref _clothPreSkinMats);
            ReleaseBuffer(ref _clothPostSkinMats);

            ReleaseBuffer(ref _dispPing);
            ReleaseBuffer(ref _dispPong);
            ReleaseBuffer(ref _pushNormal);
            ReleaseBuffer(ref _clothPostPos);
            ReleaseBuffer(ref _outVerts);
            ReleaseBuffer(ref _outNormals);
            ReleaseBuffer(ref _heatmapOut);
            ReleaseBuffer(ref _dummyHeatmapOut);

            _restCache.Clear();
            _bodyGeomCache.Clear();
            if (ActiveInstances.Count == 0)
            {
                s_skelDragCache.Clear();
                s_rendererHeatmapStats.Clear();
            }
            _overflowMinHashNodesByTris.Clear();
            _warnedOverflowKeys.Clear();
            _readVertsScratch = Array.Empty<Vector4>();
            _dispScratch = Array.Empty<Vector4>();
            _pushNormalScratch = Array.Empty<Vector4>();
            _postPosScratch = Array.Empty<Vector4>();
            _outPosScratch = _outNrmScratch = Array.Empty<Vector3>();
            _readNormalsScratch = Array.Empty<Vector4>();
            _readHeatmapScratch = Array.Empty<Vector2>();
            _lastCheckedBodyTris = -1;
            _lastCheckedCapacity = -1;
            _lastCheckedCellBucket = -1;
            _nextOverflowCheckTime = 0.0;
        }

        private static void ReleaseBuffer(ref ComputeBuffer buf)
        {
            if (buf != null)
            {
                buf.Release();
                buf = null;
            }
        }
    }
}
