using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using liltoon_MCR;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Real-time 2D orthographic Front and Side renderer of the target avatar using PreviewRenderUtility.
    /// Deforms cached rest meshes directly on bone changes (no scene mutation) and projects Humanoid
    /// joints into view space for interactive hover/click region picking.
    /// </summary>
    [InitializeOnLoad]
    internal sealed class BodyStudioAvatarPreview2D : IDisposable
    {
        public readonly struct RegionMarker
        {
            public readonly BodyStudioRegionId Region;
            public readonly Vector2 TopUV;
            public readonly float RadiusPx;

            public RegionMarker(BodyStudioRegionId region, Vector2 topUV, float radiusPx)
            {
                Region = region;
                TopUV = topUV;
                RadiusPx = radiusPx;
            }
        }

        private sealed class CachedRendererEntry
        {
            public Renderer SourceRenderer;
            public Mesh SourceMesh;
            public Mesh DynamicMesh;
            public Material[] Materials;
            public Transform[] Bones;
            public Matrix4x4[] Bindposes;
            public Vector3[] RestPos;
            public Vector3[] RestNrm;
            public Vector3[] OutPos;
            public Vector3[] OutNrm;
            public byte[] BoneCounts;
            public BoneWeight1[] BoneWeights;
            public int[] WeightOffsets;
            public BoneWeight[] FallbackWeights4;
            public bool HasVarWeights;
            public int SubMeshCount;
            public int BlendShapeHash;
        }

        private static readonly HashSet<BodyStudioAvatarPreview2D> ActiveInstances = new HashSet<BodyStudioAvatarPreview2D>();

        static BodyStudioAvatarPreview2D()
        {
            AssemblyReloadEvents.beforeAssemblyReload += DisposeAll;
            EditorApplication.quitting += DisposeAll;
        }

        private static void DisposeAll()
        {
            if (ActiveInstances.Count == 0) return;
            var arr = new BodyStudioAvatarPreview2D[ActiveInstances.Count];
            ActiveInstances.CopyTo(arr);
            for (int i = 0; i < arr.Length; i++)
                arr[i]?.Dispose();
            ActiveInstances.Clear();
        }

        private PreviewRenderUtility _previewUtil;
        private GameObject _camParent;
        private RenderTexture _frontRT;
        private RenderTexture _sideRT;
        private Material _sliceLineMaterial;
        private bool _showSliceGuides;
        private BodyCircumferenceReport _lastCircumferenceReport;
        private bool _disposed;

        private GameObject _cachedAvatar;
        private int _cachedRendererSignature;
        private int _cachedBlendShapeSignature;
        private double _nextExternalPollTime;
        private string _cachedFrontDraftHash;
        private int _cachedFrontPoseKey;
        private bool _cachedFrontProSkin;
        private int _cachedFrontBlendShapeSignature;
        private bool _frontRenderedValid;
        private string _cachedSideDraftHash;
        private int _cachedSidePoseKey;
        private bool _cachedSideProSkin;
        private int _cachedSideBlendShapeSignature;
        private bool _sideRenderedValid;
        private float _lastGuiPixelsPerPoint = 1f;

        private readonly List<CachedRendererEntry> _renderers = new List<CachedRendererEntry>();
        private readonly List<RegionMarker> _frontMarkers = new List<RegionMarker>(24);
        private readonly List<RegionMarker> _sideMarkers = new List<RegionMarker>(24);
        private Dictionary<Transform, Matrix4x4> _lastPostWorld;

        private Bounds _baselineBounds;
        private Bounds _deformedBounds;
        private Vector3 _avatarForward = Vector3.forward;
        private Vector3 _avatarRight = Vector3.right;
        private Vector3 _frontCamCenter;
        private Vector3 _sideCamCenter;
        private float _orthoHalfH = 0.85f;
        private float _spanY = 1.5f;
        private float _frontSpan = 0.8f;
        private float _sideSpan = 0.5f;
        private float _frontBaselineTopV = 0.08f;
        private float _frontBaselineBottomV = 0.92f;
        private float _sideBaselineTopV = 0.08f;
        private float _sideBaselineBottomV = 0.92f;

        private bool _hasPendingRequest;
        private int _lastCheckedPreviewRev = -1;
        private int _lastCheckedTopoRev = -1;
        private int _lastCheckedPoseKey;
        private bool _lastCheckedProSkin;
        private GameObject _lastCheckedAvatar;
        private Rect _lastCheckedFrontRect;
        private Rect _lastCheckedSideRect;
        private bool _lastCheckedRenderFront;
        private bool _lastCheckedRenderSide;
        private GameObject _reqAvatar;
        private BodyBoneMap _reqBoneMap;
        private BodyStudioDraft _reqDraft;
        private Rect _reqFrontRect;
        private Rect _reqSideRect;
        private bool _reqRenderFront;
        private bool _reqRenderSide;

        private int _frontTexW;
        private int _frontTexH;
        private int _sideTexW;
        private int _sideTexH;

        public RenderTexture FrontTexture => _frontRT;
        public RenderTexture SideTexture => _sideRT;
        public IReadOnlyList<RegionMarker> FrontMarkers => _frontMarkers;
        public IReadOnlyList<RegionMarker> SideMarkers => _sideMarkers;
        public float BaselineTopV(bool isFront) => isFront ? _frontBaselineTopV : _sideBaselineTopV;
        public float BaselineBottomV(bool isFront) => isFront ? _frontBaselineBottomV : _sideBaselineBottomV;
        public bool HasValidPreview => (_frontRenderedValid || _sideRenderedValid) && _renderers.Count > 0;

        public bool ShowSliceGuides
        {
            get => _showSliceGuides;
            set
            {
                if (_showSliceGuides == value) return;
                _showSliceGuides = value;
                _lastCheckedPreviewRev = -1;
                MarkDraftDirty();
            }
        }

        public BodyStudioAvatarPreview2D()
        {
            ActiveInstances.Add(this);
        }

        public void MarkDraftDirty()
        {
            _cachedFrontDraftHash = null;
            _cachedSideDraftHash = null;
        }

        public void Invalidate()
        {
            _cachedFrontDraftHash = null;
            _cachedSideDraftHash = null;
            _hasPendingRequest = false;
        }

        public void ClearAvatarCache()
        {
            if (_cachedAvatar != null)
                BodyStudioCircumference.InvalidateCache(_cachedAvatar);
            _lastCircumferenceReport = default;
            for (int i = 0; i < _renderers.Count; i++)
            {
                if (_renderers[i].DynamicMesh != null)
                    Object.DestroyImmediate(_renderers[i].DynamicMesh);
            }
            _renderers.Clear();
            _cachedAvatar = null;
            _cachedRendererSignature = 0;
            _cachedBlendShapeSignature = 0;
            _cachedFrontDraftHash = null;
            _cachedFrontPoseKey = 0;
            _cachedFrontBlendShapeSignature = 0;
            _frontRenderedValid = false;
            _cachedSideDraftHash = null;
            _cachedSidePoseKey = 0;
            _cachedSideBlendShapeSignature = 0;
            _sideRenderedValid = false;
            _hasPendingRequest = false;
            _lastCheckedPreviewRev = -1;
            _lastCheckedTopoRev = -1;
            _lastCheckedAvatar = null;
            _reqAvatar = null;
            _reqBoneMap = null;
            _reqDraft = null;
        }

        /// <summary>
        /// Queues a 2D preview render to be executed outside OnGUI (in EditorWindow.Update).
        /// Calling PreviewRenderUtility / Graphics.Blit during IMGUI Repaint can corrupt IMGUI RT state.
        /// </summary>
        public void RequestRender(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            Rect frontGuiRect,
            Rect sideGuiRect,
            bool renderFront,
            bool renderSide)
        {
            if (_disposed || avatarRoot == null || !avatarRoot.activeInHierarchy)
            {
                _hasPendingRequest = false;
                return;
            }

            int previewRev = BodyStudioPreviewState.Revision;
            int topoRev = BodyStudioPreviewState.TopologyRevision;
            int poseKey = ComputeCurrentPoseKey();
            bool pro = EditorGUIUtility.isProSkin;
            double now = EditorApplication.timeSinceStartup;
            bool pollDue = now >= _nextExternalPollTime;

            // Fast skip on repeated OnGUI Layout/Repaint/MouseMove events when nothing changed.
            if (!pollDue
                && (!renderFront || (_frontRenderedValid && !string.IsNullOrEmpty(_cachedFrontDraftHash)))
                && (!renderSide || (_sideRenderedValid && !string.IsNullOrEmpty(_cachedSideDraftHash)))
                && _cachedAvatar == avatarRoot
                && _lastCheckedAvatar == avatarRoot
                && _lastCheckedPreviewRev == previewRev
                && _lastCheckedTopoRev == topoRev
                && _lastCheckedPoseKey == poseKey
                && _lastCheckedProSkin == pro
                && _lastCheckedRenderFront == renderFront
                && _lastCheckedRenderSide == renderSide
                && Mathf.Abs(_lastCheckedFrontRect.width - frontGuiRect.width) <= 2f
                && Mathf.Abs(_lastCheckedFrontRect.height - frontGuiRect.height) <= 2f
                && Mathf.Abs(_lastCheckedSideRect.width - sideGuiRect.width) <= 2f
                && Mathf.Abs(_lastCheckedSideRect.height - sideGuiRect.height) <= 2f)
            {
                return;
            }
            if (pollDue) _nextExternalPollTime = now + 0.15;

            _lastCheckedAvatar = avatarRoot;
            _lastCheckedPreviewRev = previewRev;
            _lastCheckedTopoRev = topoRev;
            _lastCheckedPoseKey = poseKey;
            _lastCheckedProSkin = pro;
            _lastCheckedRenderFront = renderFront;
            _lastCheckedRenderSide = renderSide;
            _lastCheckedFrontRect = frontGuiRect;
            _lastCheckedSideRect = sideGuiRect;

            BodyStudioDraft snap = draft != null ? draft.Clone() : BodyStudioDraft.Default();
            string draftHash = snap.ComputePreviewHash();
            float ppp = Mathf.Max(1f, EditorGUIUtility.pixelsPerPoint);
            _lastGuiPixelsPerPoint = ppp;
            int targetFrontW = renderFront ? Mathf.Clamp(Mathf.RoundToInt(frontGuiRect.width * ppp), 96, 1200) : Mathf.Max(96, _frontTexW);
            int targetFrontH = renderFront ? Mathf.Clamp(Mathf.RoundToInt(frontGuiRect.height * ppp), 128, 1400) : Mathf.Max(128, _frontTexH);
            int targetSideW = renderSide ? Mathf.Clamp(Mathf.RoundToInt(sideGuiRect.width * ppp), 96, 1200) : Mathf.Max(96, _sideTexW);
            int targetSideH = renderSide ? Mathf.Clamp(Mathf.RoundToInt(sideGuiRect.height * ppp), 128, 1400) : Mathf.Max(128, _sideTexH);

            int sig = ComputeAvatarRendererSignature(avatarRoot);
            int bsSig = ComputeAvatarBlendShapeSignature(avatarRoot);
            bool frontSizeChanged = renderFront && (Mathf.Abs(targetFrontW - _frontTexW) > 4 || Mathf.Abs(targetFrontH - _frontTexH) > 4 || _frontRT == null);
            bool sideSizeChanged = renderSide && (Mathf.Abs(targetSideW - _sideTexW) > 4 || Mathf.Abs(targetSideH - _sideTexH) > 4 || _sideRT == null);

            bool frontUpToDate = !renderFront || (_frontRenderedValid
                && _cachedFrontBlendShapeSignature == bsSig
                && string.Equals(_cachedFrontDraftHash, draftHash, StringComparison.Ordinal)
                && _cachedFrontPoseKey == poseKey
                && _cachedFrontProSkin == pro
                && !frontSizeChanged);
            bool sideUpToDate = !renderSide || (_sideRenderedValid
                && _cachedSideBlendShapeSignature == bsSig
                && string.Equals(_cachedSideDraftHash, draftHash, StringComparison.Ordinal)
                && _cachedSidePoseKey == poseKey
                && _cachedSideProSkin == pro
                && !sideSizeChanged);

            if (_cachedAvatar == avatarRoot
                && _cachedRendererSignature == sig
                && frontUpToDate
                && sideUpToDate)
            {
                return;
            }

            _reqAvatar = avatarRoot;
            _reqBoneMap = boneMap;
            _reqDraft = snap;
            _reqFrontRect = frontGuiRect;
            _reqSideRect = sideGuiRect;
            _reqRenderFront = renderFront;
            _reqRenderSide = renderSide;
            _hasPendingRequest = true;
        }

        /// <summary>
        /// Executes any queued 2D render outside OnGUI and returns true if new textures were produced.
        /// </summary>
        public bool ProcessPendingRender()
        {
            if (!_hasPendingRequest || _disposed) return false;
            _hasPendingRequest = false;
            return EnsureRendered(
                _reqAvatar,
                _reqBoneMap,
                _reqDraft,
                _reqFrontRect,
                _reqSideRect,
                _reqRenderFront,
                _reqRenderSide);
        }

        /// <summary>
        /// Updates CPU-deformed meshes and renders Front/Side orthographic RTs when inputs or target sizes change.
        /// Must run outside IMGUI OnGUI (via ProcessPendingRender in Update) or in standalone tests.
        /// </summary>
        public bool EnsureRendered(
            GameObject avatarRoot,
            BodyBoneMap boneMap,
            BodyStudioDraft draft,
            Rect frontGuiRect,
            Rect sideGuiRect,
            bool renderFront,
            bool renderSide)
        {
            if (_disposed || avatarRoot == null || !avatarRoot.activeInHierarchy)
            {
                _frontRenderedValid = false;
                _sideRenderedValid = false;
                return false;
            }

            if (draft == null) draft = BodyStudioDraft.Default();
            if (boneMap == null || boneMap.AvatarRoot != avatarRoot)
                boneMap = BodyStudioBoneResolver.Resolve(avatarRoot);

            int sig = ComputeAvatarRendererSignature(avatarRoot);
            int bsSig = ComputeAvatarBlendShapeSignature(avatarRoot);
            bool meshCacheRebuilt = false;
            bool bsChangedInPlace = false;
            if (_cachedAvatar != avatarRoot || _cachedRendererSignature != sig)
            {
                RebuildAvatarMeshCache(avatarRoot, sig, bsSig);
                meshCacheRebuilt = true;
            }
            else if (_cachedBlendShapeSignature != bsSig)
            {
                bsChangedInPlace = SyncBlendShapesInPlace(bsSig);
            }

            if (_renderers.Count == 0)
            {
                _frontRenderedValid = false;
                _sideRenderedValid = false;
                return false;
            }

            float ppp = Mathf.Max(1f, _lastGuiPixelsPerPoint);
            int targetFrontW = renderFront ? Mathf.Clamp(Mathf.RoundToInt(frontGuiRect.width * ppp), 96, 1200) : Mathf.Max(96, _frontTexW);
            int targetFrontH = renderFront ? Mathf.Clamp(Mathf.RoundToInt(frontGuiRect.height * ppp), 128, 1400) : Mathf.Max(128, _frontTexH);
            int targetSideW = renderSide ? Mathf.Clamp(Mathf.RoundToInt(sideGuiRect.width * ppp), 96, 1200) : Mathf.Max(96, _sideTexW);
            int targetSideH = renderSide ? Mathf.Clamp(Mathf.RoundToInt(sideGuiRect.height * ppp), 128, 1400) : Mathf.Max(128, _sideTexH);

            string draftHash = draft.ComputePreviewHash();
            int poseKey = ComputeCurrentPoseKey();
            bool pro = EditorGUIUtility.isProSkin;
            bool frontSizeChanged = renderFront && (Mathf.Abs(targetFrontW - _frontTexW) > 4 || Mathf.Abs(targetFrontH - _frontTexH) > 4 || _frontRT == null);
            bool sideSizeChanged = renderSide && (Mathf.Abs(targetSideW - _sideTexW) > 4 || Mathf.Abs(targetSideH - _sideTexH) > 4 || _sideRT == null);

            bool frontNeedDraw = renderFront && (meshCacheRebuilt || bsChangedInPlace || !_frontRenderedValid
                || _cachedFrontBlendShapeSignature != bsSig
                || !string.Equals(_cachedFrontDraftHash, draftHash, StringComparison.Ordinal)
                || _cachedFrontPoseKey != poseKey
                || _cachedFrontProSkin != pro
                || frontSizeChanged);
            bool sideNeedDraw = renderSide && (meshCacheRebuilt || bsChangedInPlace || !_sideRenderedValid
                || _cachedSideBlendShapeSignature != bsSig
                || !string.Equals(_cachedSideDraftHash, draftHash, StringComparison.Ordinal)
                || _cachedSidePoseKey != poseKey
                || _cachedSideProSkin != pro
                || sideSizeChanged);

            if (!frontNeedDraw && !sideNeedDraw)
            {
                return false;
            }

            UpdateDeformedMeshes(avatarRoot, boneMap, draft);
            ComputeFraming(avatarRoot);

            if (frontNeedDraw && frontGuiRect.width > 8f && frontGuiRect.height > 8f)
            {
                EnsureRenderTexture(ref _frontRT, targetFrontW, targetFrontH);
                _frontTexW = targetFrontW;
                _frontTexH = targetFrontH;
                RenderView(frontGuiRect, _frontRT, isFront: true, pro);
                RebuildRegionMarkers(boneMap, frontGuiRect, isFront: true, _frontMarkers);
                _cachedFrontDraftHash = draftHash;
                _cachedFrontPoseKey = poseKey;
                _cachedFrontProSkin = pro;
                _cachedFrontBlendShapeSignature = bsSig;
                _frontRenderedValid = true;
            }

            if (sideNeedDraw && sideGuiRect.width > 8f && sideGuiRect.height > 8f)
            {
                EnsureRenderTexture(ref _sideRT, targetSideW, targetSideH);
                _sideTexW = targetSideW;
                _sideTexH = targetSideH;
                RenderView(sideGuiRect, _sideRT, isFront: false, pro);
                RebuildRegionMarkers(boneMap, sideGuiRect, isFront: false, _sideMarkers);
                _cachedSideDraftHash = draftHash;
                _cachedSidePoseKey = poseKey;
                _cachedSideProSkin = pro;
                _cachedSideBlendShapeSignature = bsSig;
                _sideRenderedValid = true;
            }

            return true;
        }

        private static int ComputeCurrentPoseKey()
        {
            if (!BodyStudioPosePreview.IsActive) return 0;
            unchecked
            {
                AnimationClip clip = BodyStudioPosePreview.ActiveClip;
                int h = 17;
                h = h * 31 + (int)BodyStudioPosePreview.ActiveKind;
                h = h * 31 + (clip != null ? clip.GetInstanceID() : 0);
                h = h * 31 + Mathf.RoundToInt(BodyStudioPosePreview.NormalizedTime * 1000f);
                return h == 0 ? 1 : h;
            }
        }

        private int ComputeAvatarRendererSignature(GameObject avatarRoot)
        {
            unchecked
            {
                int hash = avatarRoot.GetInstanceID() * 397;
                Transform mcrContainer = MacaronContainer.FindRoot(avatarRoot);
                foreach (Renderer r in MacaronCore.AvatarRenderers(avatarRoot))
                {
                    if (r == null) continue;
                    if (mcrContainer != null && r.transform.IsChildOf(mcrContainer)) continue;
                    if (string.Equals(r.gameObject.name, "lilMCR_EyeAOGuard_Lid", StringComparison.Ordinal)) continue;
                    if (string.Equals(r.gameObject.tag, "EditorOnly", StringComparison.Ordinal)) continue;
                    if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                    Mesh m = BodyStudioClothingDetector.GetSharedMesh(r);
                    if (m == null || m.vertexCount == 0) continue;
                    hash = (hash * 31) ^ r.GetInstanceID();
                    hash = (hash * 31) ^ m.GetInstanceID();
                }
                return hash;
            }
        }

        private static int ComputeSingleRendererBlendShapeHash(Renderer r, Mesh m)
        {
            if (!(r is SkinnedMeshRenderer smr) || smr == null || m == null || m.blendShapeCount == 0)
                return 0;
            unchecked
            {
                int hash = 17;
                int bsCount = m.blendShapeCount;
                for (int s = 0; s < bsCount; s++)
                {
                    float w = smr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(w) > 1e-3f)
                        hash = ((hash * 31) ^ s) * 31 ^ Mathf.RoundToInt(w * 100f);
                }
                return hash;
            }
        }

        private int ComputeAvatarBlendShapeSignature(GameObject avatarRoot)
        {
            unchecked
            {
                int hash = 17;
                Transform mcrContainer = MacaronContainer.FindRoot(avatarRoot);
                foreach (Renderer r in MacaronCore.AvatarRenderers(avatarRoot))
                {
                    if (!(r is SkinnedMeshRenderer smr) || smr == null) continue;
                    if (mcrContainer != null && smr.transform.IsChildOf(mcrContainer)) continue;
                    if (string.Equals(smr.gameObject.name, "lilMCR_EyeAOGuard_Lid", StringComparison.Ordinal)) continue;
                    if (string.Equals(smr.gameObject.tag, "EditorOnly", StringComparison.Ordinal)) continue;
                    if (!smr.enabled || !smr.gameObject.activeInHierarchy) continue;
                    Mesh m = smr.sharedMesh;
                    if (m == null || m.blendShapeCount == 0) continue;
                    int rh = ComputeSingleRendererBlendShapeHash(smr, m);
                    if (rh != 0)
                        hash = ((hash * 31) ^ smr.GetInstanceID()) * 31 ^ rh;
                }
                return hash;
            }
        }

        private static Dictionary<Transform, Matrix4x4> BuildRestMatrixSnapshot(GameObject avatarRoot)
        {
            var dict = new Dictionary<Transform, Matrix4x4>();
            if (avatarRoot != null && BodyStudioPosePreview.IsActive && BodyStudioPosePreview.ActiveAvatar == avatarRoot)
            {
                var rest = BodyStudioPosePreview.RestWorldMatrices;
                if (rest != null)
                {
                    foreach (var kv in rest)
                        if (kv.Key != null) dict[kv.Key] = kv.Value;
                }
            }
            return dict;
        }

        private bool SyncBlendShapesInPlace(int nextBsSig)
        {
            _cachedBlendShapeSignature = nextBsSig;
            bool anyChanged = false;
            var restMatrices = BuildRestMatrixSnapshot(_cachedAvatar);
            var baseBounds = new Bounds();
            bool hasBaseBounds = false;

            for (int i = 0; i < _renderers.Count; i++)
            {
                CachedRendererEntry entry = _renderers[i];
                if (entry.SourceRenderer == null || entry.SourceMesh == null) continue;
                int curBs = ComputeSingleRendererBlendShapeHash(entry.SourceRenderer, entry.SourceMesh);
                if (curBs != entry.BlendShapeHash)
                {
                    BodyStudioMeshEval.ReadRestMeshWithBlendShapes(
                        entry.SourceRenderer, entry.SourceMesh, true, out entry.RestPos, out entry.RestNrm);
                    entry.BlendShapeHash = curBs;
                    anyChanged = true;
                }

                SkinEntry(entry, restMatrices);
                Bounds b = ComputePointBounds(entry.OutPos);
                if (b.size.sqrMagnitude > 1e-6f)
                {
                    if (!hasBaseBounds) { baseBounds = b; hasBaseBounds = true; }
                    else baseBounds.Encapsulate(b);
                }
            }

            if (anyChanged && hasBaseBounds && !(BodyStudioPosePreview.IsActive && BodyStudioPosePreview.ActiveAvatar == _cachedAvatar))
                _baselineBounds = baseBounds;

            return anyChanged;
        }

        private void RebuildAvatarMeshCache(GameObject avatarRoot, int sig, int bsSig)
        {
            ClearAvatarCache();
            _cachedAvatar = avatarRoot;
            _cachedRendererSignature = sig;
            _cachedBlendShapeSignature = bsSig;

            Transform mcrContainer = MacaronContainer.FindRoot(avatarRoot);
            var restMatrices = BuildRestMatrixSnapshot(avatarRoot);
            var baseBounds = new Bounds();
            bool hasBaseBounds = false;

            foreach (Renderer r in MacaronCore.AvatarRenderers(avatarRoot))
            {
                if (r == null) continue;
                if (mcrContainer != null && r.transform.IsChildOf(mcrContainer)) continue;
                if (string.Equals(r.gameObject.name, "lilMCR_EyeAOGuard_Lid", StringComparison.Ordinal)) continue;
                if (string.Equals(r.gameObject.tag, "EditorOnly", StringComparison.Ordinal)) continue;
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;

                Mesh srcMesh = BodyStudioClothingDetector.GetSharedMesh(r);
                if (srcMesh == null || srcMesh.vertexCount == 0 || !srcMesh.isReadable) continue;

                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                BodyStudioMeshEval.ReadRestMeshWithBlendShapes(r, srcMesh, true, out Vector3[] restPos, out Vector3[] restNrm);
                int vc = restPos.Length;

                var dynMesh = Object.Instantiate(srcMesh);
                dynMesh.name = srcMesh.name + "_MCR_2DPreview";
                dynMesh.hideFlags = HideFlags.HideAndDontSave;
                CachedRendererEntry entry;
                try
                {
                    dynMesh.ClearBlendShapes();
                    dynMesh.MarkDynamic();

                    entry = new CachedRendererEntry
                    {
                        SourceRenderer = r,
                        SourceMesh = srcMesh,
                        DynamicMesh = dynMesh,
                        Materials = mats,
                        Bones = r is SkinnedMeshRenderer smr ? smr.bones : null,
                        Bindposes = srcMesh.bindposes,
                        RestPos = restPos,
                        RestNrm = restNrm,
                        OutPos = new Vector3[vc],
                        OutNrm = new Vector3[vc],
                        SubMeshCount = Mathf.Min(dynMesh.subMeshCount, mats.Length),
                        BlendShapeHash = ComputeSingleRendererBlendShapeHash(r, srcMesh),
                    };

                    if (entry.Bones != null && entry.Bones.Length > 0)
                    {
                        NativeArray<byte> counts = srcMesh.GetBonesPerVertex();
                        NativeArray<BoneWeight1> weights = srcMesh.GetAllBoneWeights();
                        try
                        {
                            if (counts.IsCreated && counts.Length == vc && weights.IsCreated)
                            {
                                entry.HasVarWeights = true;
                                entry.BoneCounts = counts.ToArray();
                                entry.BoneWeights = weights.ToArray();
                                entry.WeightOffsets = new int[vc];
                                int cursor = 0;
                                for (int v = 0; v < vc; v++)
                                {
                                    entry.WeightOffsets[v] = cursor;
                                    cursor += entry.BoneCounts[v];
                                }
                            }
                        }
                        finally
                        {
                            if (counts.IsCreated) counts.Dispose();
                            if (weights.IsCreated) weights.Dispose();
                        }

                        if (!entry.HasVarWeights)
                        {
                            entry.FallbackWeights4 = srcMesh.boneWeights;
                        }
                    }

                    // Evaluate baseline world bounds once
                    SkinEntry(entry, restMatrices);
                }
                catch
                {
                    Object.DestroyImmediate(dynMesh);
                    throw;
                }
                Bounds b = ComputePointBounds(entry.OutPos);
                if (b.size.sqrMagnitude > 1e-6f)
                {
                    if (!hasBaseBounds)
                    {
                        baseBounds = b;
                        hasBaseBounds = true;
                    }
                    else
                    {
                        baseBounds.Encapsulate(b);
                    }
                }

                _renderers.Add(entry);
            }

            _baselineBounds = hasBaseBounds ? baseBounds : new Bounds(avatarRoot.transform.position + Vector3.up * 0.75f, new Vector3(0.7f, 1.5f, 0.7f));
        }

        private void UpdateDeformedMeshes(GameObject avatarRoot, BodyBoneMap boneMap, BodyStudioDraft draft)
        {
            BodyProtectionSettings prot = draft.protection ?? BodyProtectionSettings.Default();
            Dictionary<Transform, Matrix4x4> postWorld;
            if (BodyStudioPosePreview.IsActive && BodyStudioPosePreview.ActiveAvatar == avatarRoot)
            {
                // Read live posed world matrices from scene transforms, propagate Modular Avatar MergeArmature/BoneProxy
                // bindings from clean T/A rest matrices, and compose Play-Mode-equivalent isolated scale matrices
                // W_posed * (W_deformedRest)^-1 * W_postRest so posed knees/limbs match T-pose & Play Mode with zero stretch.
                IReadOnlyDictionary<Transform, Matrix4x4> restWorld = BodyStudioPosePreview.RestWorldMatrices;
                IReadOnlyDictionary<Transform, Matrix4x4> defRestWorld = BodyStudioPosePreview.DeformedRestWorldMatrices;
                IReadOnlyDictionary<Transform, Matrix4x4> postRestWorld = BodyStudioPosePreview.PostRestWorldMatrices;
                var preWorld = new Dictionary<Transform, Matrix4x4>(128);
                var propWorld = new Dictionary<Transform, Matrix4x4>(128);
                var posedWorld = new Dictionary<Transform, Matrix4x4>(128);
                foreach (Transform tf in avatarRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (tf == null) continue;
                    Matrix4x4 live = tf.localToWorldMatrix;
                    posedWorld[tf] = live;
                    propWorld[tf] = live;
                    preWorld[tf] = (restWorld != null && restWorld.TryGetValue(tf, out Matrix4x4 rw)) ? rw : live;
                }
                for (int i = 0; i < _renderers.Count; i++)
                {
                    Transform[] bones = _renderers[i].Bones;
                    if (bones == null) continue;
                    for (int b = 0; b < bones.Length; b++)
                    {
                        Transform bt = bones[b];
                        if (bt == null || posedWorld.ContainsKey(bt)) continue;
                        Matrix4x4 live = bt.localToWorldMatrix;
                        posedWorld[bt] = live;
                        propWorld[bt] = live;
                        preWorld[bt] = (restWorld != null && restWorld.TryGetValue(bt, out Matrix4x4 rw)) ? rw : live;
                    }
                }
                BodyStudioBoneResolver.PropagateModularAvatarBindings(avatarRoot, boneMap, preWorld, propWorld, posedWorld);

                postWorld = new Dictionary<Transform, Matrix4x4>(posedWorld.Count);
                foreach (var kv in posedWorld)
                {
                    Transform tf = kv.Key;
                    Matrix4x4 wPosed = kv.Value;
                    if (defRestWorld != null && postRestWorld != null
                        && defRestWorld.TryGetValue(tf, out Matrix4x4 wDefRest)
                        && postRestWorld.TryGetValue(tf, out Matrix4x4 wPostRest))
                    {
                        postWorld[tf] = wPosed * wDefRest.inverse * wPostRest;
                    }
                    else
                    {
                        postWorld[tf] = wPosed;
                    }
                }
            }
            else
            {
                BodyStudioBoneResolver.ComputePrePostBoneMatrices(
                    avatarRoot,
                    boneMap,
                    in draft.main,
                    in draft.fine,
                    in prot,
                    out _,
                    out postWorld);
            }

            _lastPostWorld = postWorld;
            var defBounds = new Bounds();
            bool hasDef = false;

            for (int i = 0; i < _renderers.Count; i++)
            {
                CachedRendererEntry e = _renderers[i];
                SkinEntry(e, postWorld);
                e.DynamicMesh.vertices = e.OutPos;
                e.DynamicMesh.normals = e.OutNrm;
                e.DynamicMesh.RecalculateBounds();

                Bounds b = e.DynamicMesh.bounds;
                if (b.size.sqrMagnitude > 1e-6f)
                {
                    if (!hasDef)
                    {
                        defBounds = b;
                        hasDef = true;
                    }
                    else
                    {
                        defBounds.Encapsulate(b);
                    }
                }
            }

            _deformedBounds = hasDef ? defBounds : _baselineBounds;

            if (_showSliceGuides && !(BodyStudioPosePreview.IsActive && BodyStudioPosePreview.ActiveAvatar == avatarRoot))
            {
                _lastCircumferenceReport = BodyStudioCircumference.Measure(avatarRoot, boneMap, draft);
            }
            else
            {
                _lastCircumferenceReport = default;
            }
        }

        private static void SkinEntry(CachedRendererEntry e, IReadOnlyDictionary<Transform, Matrix4x4> postWorld)
        {
            int vc = e.RestPos.Length;
            BodyStudioMeshEval.ResolveBoneWorldMatrix(e.SourceRenderer.transform, postWorld, out Matrix4x4 fallbackWorld);

            Matrix4x4[] skinMats = BuildSkinMatrices(e, postWorld, fallbackWorld);
            if (skinMats == null)
            {
                Matrix4x4 nMat = fallbackWorld.inverse.transpose;
                for (int v = 0; v < vc; v++)
                {
                    e.OutPos[v] = fallbackWorld.MultiplyPoint3x4(e.RestPos[v]);
                    Vector3 n = nMat.MultiplyVector(e.RestNrm[v]);
                    float sq = n.sqrMagnitude;
                    e.OutNrm[v] = sq > 1e-12f ? n * (1f / Mathf.Sqrt(sq)) : Vector3.up;
                }
                return;
            }

            if (e.HasVarWeights)
            {
                if (vc >= 2048)
                {
                    Parallel.ForEach(Partitioner.Create(0, vc), range =>
                    {
                        for (int v = range.Item1; v < range.Item2; v++)
                            SkinVertexVar(e, skinMats, fallbackWorld, v);
                    });
                }
                else
                {
                    for (int v = 0; v < vc; v++)
                        SkinVertexVar(e, skinMats, fallbackWorld, v);
                }
                return;
            }

            BoneWeight[] bw4 = e.FallbackWeights4;
            bool has4 = bw4 != null && bw4.Length == vc;
            if (vc >= 2048)
            {
                Parallel.ForEach(Partitioner.Create(0, vc), range =>
                {
                    for (int v = range.Item1; v < range.Item2; v++)
                        SkinVertex4(e, skinMats, fallbackWorld, bw4, has4, v);
                });
            }
            else
            {
                for (int v = 0; v < vc; v++)
                    SkinVertex4(e, skinMats, fallbackWorld, bw4, has4, v);
            }
        }

        private static Matrix4x4[] BuildSkinMatrices(
            CachedRendererEntry e,
            IReadOnlyDictionary<Transform, Matrix4x4> worldOverrides,
            Matrix4x4 fallbackWorld)
        {
            if (e.Bones == null || e.Bones.Length == 0) return null;
            int count = e.Bones.Length;
            var mats = new Matrix4x4[count];
            Matrix4x4[] binds = e.Bindposes;
            for (int b = 0; b < count; b++)
            {
                Transform bone = e.Bones[b];
                Matrix4x4 bind = binds != null && b < binds.Length ? binds[b] : Matrix4x4.identity;
                if (bone != null && BodyStudioMeshEval.ResolveBoneWorldMatrix(bone, worldOverrides, out Matrix4x4 w))
                    mats[b] = w * bind;
                else
                    mats[b] = fallbackWorld * bind;
            }
            return mats;
        }

        private static void SkinVertexVar(CachedRendererEntry e, Matrix4x4[] skinMats, Matrix4x4 fallbackWorld, int v)
        {
            byte c = e.BoneCounts[v];
            int cursor = e.WeightOffsets[v];
            Matrix4x4 m = new Matrix4x4();
            float wSum = 0f;
            for (int k = 0; k < c; k++)
            {
                BoneWeight1 bw = e.BoneWeights[cursor + k];
                if (bw.weight <= 0f || (uint)bw.boneIndex >= (uint)skinMats.Length) continue;
                AddScaledMatrix(ref m, in skinMats[bw.boneIndex], bw.weight);
                wSum += bw.weight;
            }

            if (wSum < 1e-4f) m = fallbackWorld;
            else if (Mathf.Abs(wSum - 1f) > 1e-4f) ScaleMatrix(ref m, 1f / wSum);

            e.OutPos[v] = m.MultiplyPoint3x4(e.RestPos[v]);
            e.OutNrm[v] = TransformNormalFast(in m, e.RestNrm[v]);
        }

        private static void SkinVertex4(CachedRendererEntry e, Matrix4x4[] skinMats, Matrix4x4 fallbackWorld, BoneWeight[] bw4, bool has4, int v)
        {
            Matrix4x4 m = fallbackWorld;
            if (has4)
            {
                BoneWeight bw = bw4[v];
                Matrix4x4 acc = new Matrix4x4();
                float wSum = 0f;
                AddWeight4(ref acc, ref wSum, skinMats, bw.boneIndex0, bw.weight0);
                AddWeight4(ref acc, ref wSum, skinMats, bw.boneIndex1, bw.weight1);
                AddWeight4(ref acc, ref wSum, skinMats, bw.boneIndex2, bw.weight2);
                AddWeight4(ref acc, ref wSum, skinMats, bw.boneIndex3, bw.weight3);
                if (wSum >= 1e-4f)
                {
                    if (Mathf.Abs(wSum - 1f) > 1e-4f) ScaleMatrix(ref acc, 1f / wSum);
                    m = acc;
                }
            }

            e.OutPos[v] = m.MultiplyPoint3x4(e.RestPos[v]);
            e.OutNrm[v] = TransformNormalFast(in m, e.RestNrm[v]);
        }

        private static void AddWeight4(ref Matrix4x4 acc, ref float wSum, Matrix4x4[] mats, int idx, float w)
        {
            if (w <= 0f || (uint)idx >= (uint)mats.Length) return;
            AddScaledMatrix(ref acc, in mats[idx], w);
            wSum += w;
        }

        private static void AddScaledMatrix(ref Matrix4x4 dst, in Matrix4x4 src, float w)
        {
            dst.m00 += src.m00 * w; dst.m01 += src.m01 * w; dst.m02 += src.m02 * w; dst.m03 += src.m03 * w;
            dst.m10 += src.m10 * w; dst.m11 += src.m11 * w; dst.m12 += src.m12 * w; dst.m13 += src.m13 * w;
            dst.m20 += src.m20 * w; dst.m21 += src.m21 * w; dst.m22 += src.m22 * w; dst.m23 += src.m23 * w;
            dst.m33 += src.m33 * w;
        }

        private static void ScaleMatrix(ref Matrix4x4 m, float s)
        {
            m.m00 *= s; m.m01 *= s; m.m02 *= s; m.m03 *= s;
            m.m10 *= s; m.m11 *= s; m.m12 *= s; m.m13 *= s;
            m.m20 *= s; m.m21 *= s; m.m22 *= s; m.m23 *= s;
            m.m33 = 1f;
        }

        private static Vector3 TransformNormalFast(in Matrix4x4 m, Vector3 n)
        {
            Vector3 v = new Vector3(
                m.m00 * n.x + m.m01 * n.y + m.m02 * n.z,
                m.m10 * n.x + m.m11 * n.y + m.m12 * n.z,
                m.m20 * n.x + m.m21 * n.y + m.m22 * n.z);
            float sq = v.sqrMagnitude;
            return sq > 1e-12f ? v * (1f / Mathf.Sqrt(sq)) : Vector3.up;
        }

        private static Bounds ComputePointBounds(Vector3[] pts)
        {
            if (pts == null || pts.Length == 0) return new Bounds();
            Vector3 min = pts[0];
            Vector3 max = pts[0];
            for (int i = 1; i < pts.Length; i++)
            {
                Vector3 p = pts[i];
                if (p.x < min.x) min.x = p.x; else if (p.x > max.x) max.x = p.x;
                if (p.y < min.y) min.y = p.y; else if (p.y > max.y) max.y = p.y;
                if (p.z < min.z) min.z = p.z; else if (p.z > max.z) max.z = p.z;
            }
            Bounds b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        private void ComputeFraming(GameObject avatarRoot)
        {
            Vector3 fwd = avatarRoot.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            _avatarForward = fwd.normalized;
            _avatarRight = Vector3.Cross(Vector3.up, _avatarForward).normalized;

            Bounds union = _baselineBounds;
            union.Encapsulate(_deformedBounds);

            float minY = Mathf.Min(_baselineBounds.min.y, _deformedBounds.min.y);
            float maxY = Mathf.Max(_baselineBounds.max.y, _deformedBounds.max.y);
            float spanY = Mathf.Max(0.45f, maxY - minY);
            float centerY = 0.5f * (minY + maxY);

            // Compute exact horizontal spans projected onto _avatarRight (Front) and _avatarForward (Side)
            float minRight = float.PositiveInfinity, maxRight = float.NegativeInfinity;
            float minFwd = float.PositiveInfinity, maxFwd = float.NegativeInfinity;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 c = union.min;
                if ((corner & 1) != 0) c.x = union.max.x;
                if ((corner & 2) != 0) c.y = union.max.y;
                if ((corner & 4) != 0) c.z = union.max.z;
                float pr = Vector3.Dot(c, _avatarRight);
                float pf = Vector3.Dot(c, _avatarForward);
                if (pr < minRight) minRight = pr;
                if (pr > maxRight) maxRight = pr;
                if (pf < minFwd) minFwd = pf;
                if (pf > maxFwd) maxFwd = pf;
            }

            _spanY = spanY;
            _frontSpan = Mathf.Max(0.30f, maxRight - minRight);
            _sideSpan = Mathf.Max(0.24f, maxFwd - minFwd);
            _orthoHalfH = Mathf.Max(0.32f, spanY * 0.54f);

            float midRight = 0.5f * (minRight + maxRight);
            float midFwd = 0.5f * (minFwd + maxFwd);
            _frontCamCenter = _avatarRight * midRight + _avatarForward * midFwd + Vector3.up * centerY;
            _sideCamCenter = _frontCamCenter;
        }

        private float ComputeEffectiveOrthoHalfH(float aspect, bool isFront)
        {
            float safeAspect = Mathf.Max(0.20f, aspect);
            if (!isFront)
            {
                float fromSideWidth = (_sideSpan * 0.56f) / safeAspect;
                return Mathf.Max(_orthoHalfH, fromSideWidth);
            }

            // Always fit full T-pose hand span horizontally in Front view with clean padding
            float fromFrontWidth = (_frontSpan * 0.56f) / safeAspect;
            return Mathf.Max(_orthoHalfH, fromFrontWidth);
        }

        private void EnsurePreviewUtil()
        {
            if (_previewUtil != null) return;
            _previewUtil = new PreviewRenderUtility();
            _camParent = new GameObject("lilMCR_BodyStudio_2DCamParent")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            if (_previewUtil.camera != null && _previewUtil.camera.scene.IsValid() && _camParent.scene != _previewUtil.camera.scene)
            {
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_camParent, _previewUtil.camera.scene);
            }
            _camParent.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            _camParent.transform.localScale = Vector3.one;
            _previewUtil.cameraFieldOfView = 30f;
            _previewUtil.camera.allowHDR = false;
            _previewUtil.camera.allowMSAA = true;
            _previewUtil.camera.orthographic = true;
            _previewUtil.camera.nearClipPlane = 0.05f;
            _previewUtil.camera.farClipPlane = 30f;
            _previewUtil.camera.clearFlags = CameraClearFlags.SolidColor;
        }

        private void RenderView(Rect guiRect, RenderTexture targetRT, bool isFront, bool proSkin)
        {
            EnsurePreviewUtil();

            RenderTexture prevActive = RenderTexture.active;
            try
            {
                Camera cam = _previewUtil.camera;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = proSkin
                    ? new Color(0.145f, 0.145f, 0.185f, 1f)
                    : new Color(0.87f, 0.88f, 0.92f, 1f);
                cam.orthographic = true;

                float aspect = Mathf.Max(0.2f, guiRect.width / Mathf.Max(1f, guiRect.height));
                float orthoHalfH = ComputeEffectiveOrthoHalfH(aspect, isFront);
                cam.orthographicSize = orthoHalfH;

                Vector3 camCenter = isFront ? _frontCamCenter : _sideCamCenter;
                float baseTopV = Mathf.Clamp01(0.5f - 0.5f * ((_baselineBounds.max.y - camCenter.y) / orthoHalfH));
                float baseBotV = Mathf.Clamp01(0.5f - 0.5f * ((_baselineBounds.min.y - camCenter.y) / orthoHalfH));
                if (isFront)
                {
                    _frontBaselineTopV = baseTopV;
                    _frontBaselineBottomV = baseBotV;
                }
                else
                {
                    _sideBaselineTopV = baseTopV;
                    _sideBaselineBottomV = baseBotV;
                }

                Vector3 camDir = isFront ? _avatarForward : _avatarRight;
                Vector3 camPos = camCenter + camDir * 6.0f;
                cam.transform.position = camPos;
                cam.transform.LookAt(camCenter, Vector3.up);

                // Balanced key + cool rim lighting suited for lilToon and Standard avatars
                _previewUtil.lights[0].type = LightType.Directional;
                _previewUtil.lights[0].intensity = 1.15f;
                _previewUtil.lights[0].color = Color.white;
                _previewUtil.lights[0].transform.rotation =
                    Quaternion.LookRotation((camCenter - camPos).normalized, Vector3.up) * Quaternion.Euler(22f, -24f, 0f);

                _previewUtil.lights[1].type = LightType.Directional;
                _previewUtil.lights[1].intensity = 0.55f;
                _previewUtil.lights[1].color = new Color(0.88f, 0.92f, 1.0f, 1f);
                _previewUtil.lights[1].transform.rotation =
                    Quaternion.LookRotation((camCenter - camPos).normalized, Vector3.up) * Quaternion.Euler(-16f, 145f, 0f);

                _previewUtil.ambientColor = new Color(0.46f, 0.46f, 0.50f, 1f);

                Rect pixelAlignedRect = new Rect(0f, 0f, guiRect.width, guiRect.height);
                bool previewBegun = false;
                Texture rendered = null;
                try
                {
                    _previewUtil.BeginPreview(pixelAlignedRect, GUIStyle.none);
                    previewBegun = true;

                    for (int i = 0; i < _renderers.Count; i++)
                    {
                        CachedRendererEntry e = _renderers[i];
                        if (e.DynamicMesh == null || e.Materials == null) continue;
                        for (int s = 0; s < e.SubMeshCount; s++)
                        {
                            Material mat = e.Materials[s];
                            if (mat == null) continue;
                            _previewUtil.DrawMesh(e.DynamicMesh, Matrix4x4.identity, mat, s);
                        }
                    }

                    // Temporarily parent the preview camera so NDMF's ProxyManager.ShouldHookCamera ignores this
                    // offscreen 2D render instead of re-running ProxyPipeline.OnFrame twice per 2D update.
                    if (_camParent != null) cam.transform.SetParent(_camParent.transform, true);
                    try
                    {
                        cam.Render();
                    }
                    finally
                    {
                        if (_camParent != null) cam.transform.SetParent(null, true);
                    }
                    rendered = _previewUtil.EndPreview();
                    previewBegun = false;
                }
                finally
                {
                    if (previewBegun) _previewUtil.EndPreview();
                }
                if (rendered != null && targetRT != null)
                {
                    Graphics.Blit(rendered, targetRT);
                    if (_showSliceGuides && _lastCircumferenceReport.IsValid)
                    {
                        DrawSliceGuidesOntoRenderTexture(
                            targetRT,
                            camCenter,
                            camDir,
                            aspect,
                            orthoHalfH);
                    }
                }
            }
            finally
            {
                RenderTexture.active = prevActive;
            }
        }

        private Material EnsureSliceLineMaterial()
        {
            if (_sliceLineMaterial != null) return _sliceLineMaterial;
            Shader sh = Shader.Find("Hidden/Internal-Colored");
            if (sh == null) return null;
            _sliceLineMaterial = new Material(sh)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            _sliceLineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _sliceLineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _sliceLineMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            _sliceLineMaterial.SetInt("_ZWrite", 0);
            _sliceLineMaterial.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            return _sliceLineMaterial;
        }

        private void DrawSliceGuidesOntoRenderTexture(
            RenderTexture targetRT,
            Vector3 camCenter,
            Vector3 camDir,
            float aspect,
            float orthoHalfH)
        {
            Material mat = EnsureSliceLineMaterial();
            if (mat == null || targetRT == null) return;

            float orthoHalfW = Mathf.Max(1e-4f, orthoHalfH * aspect);
            Vector3 lookDir = -camDir;
            Vector3 camRight = Vector3.Cross(Vector3.up, lookDir).normalized;
            Vector3 camUp = Vector3.up;
            float tickDu = 3.5f / Mathf.Max(64f, targetRT.width);
            float tickDv = 3.5f / Mathf.Max(64f, targetRT.height);

            RenderTexture prevActive = RenderTexture.active;
            RenderTexture.active = targetRT;
            GL.PushMatrix();
            try
            {
                mat.SetPass(0);
                GL.LoadOrtho();
                GL.Begin(GL.LINES);

                DrawSingleSliceGuide(in _lastCircumferenceReport.Bust, new Color(1.00f, 0.48f, 0.66f, 0.85f), camCenter, camRight, camUp, orthoHalfW, orthoHalfH, tickDu, tickDv);
                DrawSingleSliceGuide(in _lastCircumferenceReport.Underbust, new Color(1.00f, 0.78f, 0.36f, 0.80f), camCenter, camRight, camUp, orthoHalfW, orthoHalfH, tickDu, tickDv);
                DrawSingleSliceGuide(in _lastCircumferenceReport.Waist, new Color(0.28f, 0.96f, 0.76f, 0.88f), camCenter, camRight, camUp, orthoHalfW, orthoHalfH, tickDu, tickDv);
                DrawSingleSliceGuide(in _lastCircumferenceReport.Hip, new Color(0.66f, 0.62f, 1.00f, 0.85f), camCenter, camRight, camUp, orthoHalfW, orthoHalfH, tickDu, tickDv);
                DrawSingleSliceGuide(in _lastCircumferenceReport.Thigh, new Color(0.38f, 0.84f, 1.00f, 0.85f), camCenter, camRight, camUp, orthoHalfW, orthoHalfH, tickDu, tickDv);

                GL.End();
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = prevActive;
            }
        }

        private static void DrawSingleSliceGuide(
            in BodyCircumferenceSlice slice,
            Color color,
            Vector3 camCenter,
            Vector3 camRight,
            Vector3 camUp,
            float orthoHalfW,
            float orthoHalfH,
            float tickDu,
            float tickDv)
        {
            if (!slice.IsValid || slice.HullWorldPoints == null || slice.HullWorldPoints.Length < 3)
                return;

            Vector3[] pts = slice.HullWorldPoints;
            int n = pts.Length;
            Vector2 minPt = Vector2.zero;
            Vector2 maxPt = Vector2.zero;
            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;

            GL.Color(color);
            for (int i = 0; i < n; i++)
            {
                Vector3 a3 = pts[i] - camCenter;
                Vector3 b3 = pts[(i + 1) % n] - camCenter;
                var a2 = new Vector2(
                    0.5f + 0.5f * (Vector3.Dot(a3, camRight) / orthoHalfW),
                    0.5f + 0.5f * (Vector3.Dot(a3, camUp) / orthoHalfH));
                var b2 = new Vector2(
                    0.5f + 0.5f * (Vector3.Dot(b3, camRight) / orthoHalfW),
                    0.5f + 0.5f * (Vector3.Dot(b3, camUp) / orthoHalfH));

                GL.Vertex3(a2.x, a2.y, 0f);
                GL.Vertex3(b2.x, b2.y, 0f);

                if (a2.x < minX) { minX = a2.x; minPt = a2; }
                if (a2.x > maxX) { maxX = a2.x; maxPt = a2; }
            }

            // Crisp caliper end-ticks at projected lateral extremes
            if (maxX > minX + 1e-4f)
            {
                Vector2 dir = maxPt - minPt;
                Vector2 perp = new Vector2(-dir.y, dir.x);
                float len = perp.magnitude;
                Vector2 tick = len > 1e-5f
                    ? new Vector2((perp.x / len) * tickDu, (perp.y / len) * tickDv)
                    : new Vector2(0f, tickDv);

                GL.Vertex3(minPt.x - tick.x, minPt.y - tick.y, 0f);
                GL.Vertex3(minPt.x + tick.x, minPt.y + tick.y, 0f);
                GL.Vertex3(maxPt.x - tick.x, maxPt.y - tick.y, 0f);
                GL.Vertex3(maxPt.x + tick.x, maxPt.y + tick.y, 0f);
            }
        }

        private void RebuildRegionMarkers(BodyBoneMap map, Rect guiRect, bool isFront, List<RegionMarker> dst)
        {
            dst.Clear();
            if (map == null || !map.IsHumanoid || _lastPostWorld == null) return;

            float aspect = Mathf.Max(0.2f, guiRect.width / Mathf.Max(1f, guiRect.height));
            float orthoHalfH = ComputeEffectiveOrthoHalfH(aspect, isFront);
            float orthoHalfW = orthoHalfH * aspect;

            Vector3 camDir = isFront ? _avatarForward : _avatarRight;
            Vector3 lookDir = -camDir;
            Vector3 camRight = Vector3.Cross(Vector3.up, lookDir).normalized;
            Vector3 camUp = Vector3.up;
            Vector3 camCenter = isFront ? _frontCamCenter : _sideCamCenter;

            // Project bone joints onto normalized view [0..1] top-down coordinates
            AddBoneMarker(dst, BodyStudioRegionId.Head, map.Head, new Vector3(0f, 0.08f, 0f), camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 14f);
            AddBoneMarker(dst, BodyStudioRegionId.Neck, map.Neck, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 10f);

            AddBoneMarker(dst, BodyStudioRegionId.Shoulders, map.LeftShoulder, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 10f);
            AddBoneMarker(dst, BodyStudioRegionId.Shoulders, map.RightShoulder, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 10f);

            if (map.HasBreastBones)
            {
                Transform lb = map.LeftBreastChain.Count > 0 ? map.LeftBreastChain[0] : null;
                Transform rb = map.RightBreastChain.Count > 0 ? map.RightBreastChain[0] : null;
                AddBoneMarker(dst, BodyStudioRegionId.Chest, lb, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 11f);
                AddBoneMarker(dst, BodyStudioRegionId.Chest, rb, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 11f);
            }
            else
            {
                AddBoneMarker(dst, BodyStudioRegionId.Chest, map.UpperChest ?? map.Chest, _avatarForward * 0.04f, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 12f);
            }

            AddBoneMarker(dst, BodyStudioRegionId.TorsoWaist, map.Spine, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 12f);
            AddBoneMarker(dst, BodyStudioRegionId.Hips, map.Hips, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 13f);

            AddBoneMidpointMarker(dst, BodyStudioRegionId.UpperArm, map.LeftUpperArm, map.LeftLowerArm, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 10f);
            AddBoneMidpointMarker(dst, BodyStudioRegionId.UpperArm, map.RightUpperArm, map.RightLowerArm, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 10f);
            AddBoneMidpointMarker(dst, BodyStudioRegionId.LowerArm, map.LeftLowerArm, map.LeftHand, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 9f);
            AddBoneMidpointMarker(dst, BodyStudioRegionId.LowerArm, map.RightLowerArm, map.RightHand, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 9f);

            AddBoneMarker(dst, BodyStudioRegionId.Hand, map.LeftHand, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 9f);
            AddBoneMarker(dst, BodyStudioRegionId.Hand, map.RightHand, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 9f);

            AddBoneMidpointMarker(dst, BodyStudioRegionId.UpperLeg, map.LeftUpperLeg, map.LeftLowerLeg, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 12f);
            AddBoneMidpointMarker(dst, BodyStudioRegionId.UpperLeg, map.RightUpperLeg, map.RightLowerLeg, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 12f);
            AddBoneMidpointMarker(dst, BodyStudioRegionId.LowerLeg, map.LeftLowerLeg, map.LeftFoot, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 11f);
            AddBoneMidpointMarker(dst, BodyStudioRegionId.LowerLeg, map.RightLowerLeg, map.RightFoot, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 11f);

            AddBoneMarker(dst, BodyStudioRegionId.Foot, map.LeftFoot, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 10f);
            AddBoneMarker(dst, BodyStudioRegionId.Foot, map.RightFoot, Vector3.zero, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, 10f);
        }

        private void AddBoneMarker(
            List<RegionMarker> dst,
            BodyStudioRegionId region,
            Transform bone,
            Vector3 worldOffset,
            Vector3 camCenter,
            Vector3 camRight,
            Vector3 camUp,
            float orthoHalfW,
            float orthoHalfH,
            float radiusPx)
        {
            if (!TryGetBoneWorldPos(bone, out Vector3 wp)) return;
            wp += worldOffset;
            if (TryProjectTopUV(wp, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, out Vector2 uv))
            {
                dst.Add(new RegionMarker(region, uv, radiusPx));
            }
        }

        private void AddBoneMidpointMarker(
            List<RegionMarker> dst,
            BodyStudioRegionId region,
            Transform boneA,
            Transform boneB,
            Vector3 camCenter,
            Vector3 camRight,
            Vector3 camUp,
            float orthoHalfW,
            float orthoHalfH,
            float radiusPx)
        {
            if (!TryGetBoneWorldPos(boneA, out Vector3 a)) return;
            Vector3 wp = TryGetBoneWorldPos(boneB, out Vector3 b) ? 0.5f * (a + b) : a;
            if (TryProjectTopUV(wp, camCenter, camRight, camUp, orthoHalfW, orthoHalfH, out Vector2 uv))
            {
                dst.Add(new RegionMarker(region, uv, radiusPx));
            }
        }

        private bool TryGetBoneWorldPos(Transform bone, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (bone == null) return false;
            if (_lastPostWorld != null && _lastPostWorld.TryGetValue(bone, out Matrix4x4 m))
            {
                pos = new Vector3(m.m03, m.m13, m.m23);
                return true;
            }
            pos = bone.position;
            return true;
        }

        private static bool TryProjectTopUV(
            Vector3 worldPos,
            Vector3 camCenter,
            Vector3 camRight,
            Vector3 camUp,
            float orthoHalfW,
            float orthoHalfH,
            out Vector2 topUV)
        {
            Vector3 rel = worldPos - camCenter;
            float nx = Vector3.Dot(rel, camRight) / Mathf.Max(1e-4f, orthoHalfW);
            float ny = Vector3.Dot(rel, camUp) / Mathf.Max(1e-4f, orthoHalfH);
            topUV = new Vector2(0.5f + 0.5f * nx, 0.5f - 0.5f * ny);
            return topUV.x >= -0.05f && topUV.x <= 1.05f && topUV.y >= -0.05f && topUV.y <= 1.05f;
        }

        private static void EnsureRenderTexture(ref RenderTexture rt, int width, int height)
        {
            if (rt != null && rt.width == width && rt.height == height) return;
            if (rt != null)
            {
                if (RenderTexture.active == rt) RenderTexture.active = null;
                rt.Release();
                Object.DestroyImmediate(rt);
                rt = null;
            }

            RenderTextureReadWrite rw = QualitySettings.activeColorSpace == ColorSpace.Linear
                ? RenderTextureReadWrite.sRGB
                : RenderTextureReadWrite.Default;

            rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, rw)
            {
                antiAliasing = 1,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ActiveInstances.Remove(this);

            ClearAvatarCache();

            if (_frontRT != null)
            {
                if (RenderTexture.active == _frontRT) RenderTexture.active = null;
                _frontRT.Release();
                Object.DestroyImmediate(_frontRT);
                _frontRT = null;
            }
            if (_sideRT != null)
            {
                if (RenderTexture.active == _sideRT) RenderTexture.active = null;
                _sideRT.Release();
                Object.DestroyImmediate(_sideRT);
                _sideRT = null;
            }
            if (_previewUtil != null)
            {
                _previewUtil.Cleanup();
                _previewUtil = null;
            }
            if (_camParent != null)
            {
                Object.DestroyImmediate(_camParent);
                _camParent = null;
            }
            if (_sliceLineMaterial != null)
            {
                Object.DestroyImmediate(_sliceLineMaterial);
                _sliceLineMaterial = null;
            }
        }
    }
}
