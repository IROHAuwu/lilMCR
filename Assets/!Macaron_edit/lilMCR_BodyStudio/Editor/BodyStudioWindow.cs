using System;
using System.Collections.Generic;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// lilMCR Body Studio interactive EditorWindow (Macaron > Body Studio 体型調整, priority 53).
    /// Features real-time 2D Front & Side avatar rendering, non-destructive draft editing with explicit
    /// Apply / Cancel & unsaved-changes close protection, Main/Fine sliders, and a dedicated Presets library.
    /// </summary>
    internal sealed class BodyStudioWindow : EditorWindow
    {
        private const float WideBreakpoint = 740f;
        private const float MinLeftPaneWidth = 380f;
        private const float MaxLeftPaneWidth = 540f;

        [SerializeField] private GameObject avatar;
        [SerializeField] private BodyStudioTab activeTab = BodyStudioTab.Main;
        [SerializeField] private BodyStudioViewSide viewSide = BodyStudioViewSide.Both;
        [SerializeField] private BodyStudioRegionId selectedRegion = BodyStudioRegionId.OverallHeight;
        [SerializeField] private bool showAllRegions = true;
        [SerializeField] private bool showClothPanel = false;
        [SerializeField] private bool showHeatmapPanel = false;
        [SerializeField] private bool showTogglePanel = false;
        [SerializeField] private bool showProtectionPanel = false;
        [SerializeField] private bool showCircumferencePanel = true;
        [SerializeField] private bool showDoctorPanel = false;
        [SerializeField] private bool showDoctorTab = false;
        [SerializeField] private bool anonymizeDiagnostics = true;
        [SerializeField] private float[] circumferenceTargetInputs = new float[5];
        [SerializeField] private bool showPlacementGizmos = true;
        private bool editViewPosition;
        [SerializeField] private AnimationClip customPoseClip;
        [SerializeField] private bool expandBodyLengths = false;
        [SerializeField] private bool expandArmLengths = false;
        [SerializeField] private bool expandLegLengths = false;
        [SerializeField] private int expandedRegionsInitMask = 0;
        [SerializeField] private int expandedRegionsOpenMask = 0;

        [SerializeField] private BodyStudioDraft workingDraft;
        [SerializeField] private BodyStudioDraft baselineDraft;
        [SerializeField] private bool draftInitialized;
        // When the working draft was last changed / the avatar was chosen (ticks). Undo takes the first one back together
        // with the values, so a step that belongs to an earlier avatar shows itself: Undo.ClearUndo does not remove it.
        [SerializeField] private long draftStamp;
        [SerializeField] private long avatarStamp;

        private BodyStudioSilhouetteView previewView;
        private readonly BodyStudioPresetView presetView = new BodyStudioPresetView();
        private readonly Dictionary<BodyStudioRegionId, bool> regionExpanded = new Dictionary<BodyStudioRegionId, bool>();
        private readonly Dictionary<BodyStudioRegionId, Rect> regionHeaderRects = new Dictionary<BodyStudioRegionId, Rect>();

        private Vector2 rightScroll;
        private Vector2 narrowScroll;
        private BodyStudioRegionId pendingScrollRegion = BodyStudioRegionId.None;

        private bool layoutStateInitialized;
        private BodyStudioTab layoutActiveTab = BodyStudioTab.Main;
        private BodyStudioRegionId layoutSelectedRegion = BodyStudioRegionId.OverallHeight;
        private bool layoutShowAllRegions = true;
        private bool layoutDoctorTab;
        private int layoutCircumferenceValidMask;
        private bool layoutPoseProgressVisible;
        private bool layoutFineHeadNonUniformWarning;
        private bool layoutLivePreviewEnabled = true;
        private bool layoutToggleEnabled;
        private BodyStudioPreviewGPU.HeatmapMode layoutHeatmapMode;
        private BodyStudioPreviewGPU.HeatmapStats layoutHeatmapStats;
        private BodyStudioPreviewGPU.HeatmapStats lastObservedHeatmapStats;
        private string layoutAlertBanner;
        private MessageType layoutAlertType = MessageType.Info;
        private bool pendingClearBanner;
        private bool pendingClearInfoBanner;

        private MacaronBodyStudio cachedStudio;
        private BodyBoneMap cachedBoneMap;
        private BodyEstimatedMetrics cachedMetrics;
        private BodyEstimatedMetrics cachedBaseMetrics;
        private BodyBaselineProfile cachedBaselineProfile;
        private BodyCircumferenceReport cachedCircumferences;
        private double nextCircumferenceDragEvalTime;
        private List<BodyDoctorWarning> cachedDoctorWarnings = new List<BodyDoctorWarning>();
        private BodyClothingClassification cachedClothing;

        private bool cachesDirty = true;
        private double nextAutoRefreshTime;
        private int lastAvatarTransformCount = -1;
        private int lastAvatarRendererCount = -1;
        private int lastActiveRendererHash;
        private int lastStudioInstanceId;
        private int lastObservedTopoRev = -1;
        private string statusBanner;
        private MessageType statusBannerType = MessageType.Info;
        private bool hairPauseHeld;

        private GUIStyle headerCardStyle;
        private GUIStyle resetButtonStyle;
        private GUIStyle dirtyBadgeStyle;

        private static Type s_cachedVrcDescType;
        private static System.Reflection.FieldInfo s_cachedViewPosField;

        private Component cachedVrcDesc;
        private int cachedVrcDescAvatarId;
        private Component[] cachedFloorMarkers;
        private int cachedFloorAdjAvatarId;
        private int cachedFloorAdjTopoRev = -1;

        private bool placementCacheValid;
        private bool placementCacheResult;
        private Vector3 placementCacheViewAnchor;
        private float placementCacheFootWorldY;
        private int placementCacheAvatarId;
        private int placementCacheTopoRev = -1;
        private int placementCachePreviewRev = -1;
        private Matrix4x4 placementCacheRootMatrix;
        private int placementCacheVrcDescId;
        private bool placementCacheHasBaseViewPos;
        private Vector3 placementCacheBaseViewPos;
        private bool placementCacheHasMAFloorType;
        private BodyStudioBoneResolver.FloorPreview placementCacheFloor;
        private string placementCacheDraftHash;

        private bool wasInteractiveDrag;
        private bool pendingMetrics;
        private double nextMetricsTime;
        private bool pendingPreviewPush;
        private double nextPreviewPushTime;
        private double lastDragEventTime;
        private int cachedBaseMetricsAvatarId;
        private int cachedBaseMetricsTopoRev = -1;
        private int cachedHeavyAvatarId;
        private int cachedHeavyTopoRev = -1;
        private int cachedHeavyStudioId = -1;
        private string cachedMetricsHash;
        private bool draftDirtyCacheValid;
        private bool cachedDraftDirty;

        [MenuItem(MacaronCore.MenuRoot + "Body Studio 体型調整", false, 53)]
        public static void Open()
        {
            BodyStudioWindow w = GetWindow<BodyStudioWindow>();
            ApplyWindowSizeBounds(w);
            w.TryResolveFromSelection();
            w.Show();
            w.Focus();
        }

        public static void OpenFor(GameObject targetAvatar)
        {
            BodyStudioWindow w = GetWindow<BodyStudioWindow>();
            ApplyWindowSizeBounds(w);
            if (targetAvatar != null) w.SetAvatar(targetAvatar);
            else w.TryResolveFromSelection();
            w.Show();
            w.Focus();
        }

        private static void ApplyWindowSizeBounds(BodyStudioWindow w)
        {
            w.minSize = new Vector2(460f, 560f);
            if (w.position.width < 920f || w.position.height < 640f)
            {
                Rect r = w.position;
                r.width = Mathf.Max(r.width, 1060f);
                r.height = Mathf.Max(r.height, 720f);
                w.position = r;
            }
        }

        private float GetLeftPaneWidth()
        {
            return Mathf.Clamp(Mathf.Floor(position.width * 0.48f), MinLeftPaneWidth, MaxLeftPaneWidth);
        }

        private void Update()
        {
            if (wasInteractiveDrag)
            {
                double now = EditorApplication.timeSinceStartup;
                if (pendingMetrics && now >= nextMetricsTime)
                {
                    nextMetricsTime = now + 0.05;
                    RecomputeMetricsNow();
                    Repaint();
                }
                if (pendingPreviewPush && now >= nextPreviewPushTime)
                {
                    pendingPreviewPush = false;
                    nextPreviewPushTime = now + 0.05;
                    PushDraftToPreviewState();
                }
                // Run the final full-quality BlendShape polish pass once mouse release settles.
                if ((GUIUtility.hotControl == 0 && now - lastDragEventTime > 0.16)
                    || now - lastDragEventTime > 1.5)
                {
                    EndInteractiveDrag();
                }
            }
            else if (pendingPreviewPush && EditorApplication.timeSinceStartup >= nextPreviewPushTime)
            {
                pendingPreviewPush = false;
                nextPreviewPushTime = EditorApplication.timeSinceStartup + 0.05;
                PushDraftToPreviewState();
            }

            if (previewView != null && previewView.ProcessPendingRender())
            {
                Repaint();
            }

            if (BodyStudioPreviewGPU.HeatmapEnabled)
            {
                BodyStudioPreviewGPU.HeatmapStats curHm = BodyStudioPreviewGPU.LastHeatmapStats;
                if (!HeatmapStatsEqual(in curHm, in lastObservedHeatmapStats))
                {
                    lastObservedHeatmapStats = curHm;
                    Repaint();
                }
            }
        }

        private static bool HeatmapStatsEqual(
            in BodyStudioPreviewGPU.HeatmapStats a,
            in BodyStudioPreviewGPU.HeatmapStats b)
        {
            return a.EvaluatedRendererCount == b.EvaluatedRendererCount
                && a.EvaluatedVertexCount == b.EvaluatedVertexCount
                && a.PenetrationVertexCount == b.PenetrationVertexCount
                && a.NearContactVertexCount == b.NearContactVertexCount
                && a.HighStrainVertexCount == b.HighStrainVertexCount
                && a.UsedCpuFallback == b.UsedCpuFallback
                && Mathf.Abs(a.MinSignedClearanceMeters - b.MinSignedClearanceMeters) <= 1e-6f
                && Mathf.Abs(a.MaxEdgeStrain - b.MaxEdgeStrain) <= 1e-6f;
        }

        private void EndInteractiveDrag()
        {
            wasInteractiveDrag = false;
            pendingMetrics = false;
            nextMetricsTime = 0;
            if (pendingPreviewPush)
            {
                pendingPreviewPush = false;
                BodyStudioPreviewState.SetInteractiveDrag(false, notify: false);
                PushDraftToPreviewState();
            }
            else
            {
                BodyStudioPreviewState.SetInteractiveDrag(false, notify: true);
            }
            RecomputeMetricsNow(forceCircumferences: true);
            UpdateHairPreviewPause();
            SceneView.RepaintAll();
            Repaint();
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            titleContent = new GUIContent("lilMCR · Body Studio");
            if (previewView == null) previewView = new BodyStudioSilhouetteView();
            if (workingDraft == null) workingDraft = BodyStudioDraft.Default();
            if (baselineDraft == null) baselineDraft = BodyStudioDraft.Default();
            if (circumferenceTargetInputs == null || circumferenceTargetInputs.Length != 5)
                circumferenceTargetInputs = new float[5];

            // After a script reload the window keeps the avatar it was editing.
            if (!IsSceneObject(avatar)) TryResolveFromSelection();
            cachesDirty = true;
            UndoHook(true);
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            Selection.selectionChanged += OnSelectionChanged;
            BodyStudioPreviewState.StateChanged += OnPreviewStateChanged;
            BodyStudioPreviewGPU.HeatmapStateChanged -= OnHeatmapStateChanged;
            BodyStudioPreviewGPU.HeatmapStateChanged += OnHeatmapStateChanged;
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;

            if (IsSceneObject(avatar))
            {
                if (!draftInitialized) LoadDraftFromScene();
                else PushDraftToPreviewState();
            }
            UpdatePreviewBinding();
        }

        private void OnDisable()
        {
            UndoHook(false);
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            Selection.selectionChanged -= OnSelectionChanged;
            BodyStudioPreviewState.StateChanged -= OnPreviewStateChanged;
            BodyStudioPreviewGPU.HeatmapStateChanged -= OnHeatmapStateChanged;
            SceneView.duringSceneGui -= OnSceneGUI;
            BodyStudioPosePreview.Stop();
            BodyStudioPreviewState.SetInteractiveDrag(false);
            pendingPreviewPush = false;
            wasInteractiveDrag = false;
            pendingMetrics = false;
            nextMetricsTime = 0;
            ReleaseHairPreviewPause();
            BodyStudioPreviewState.ClearDraftOverride();
            BodyStudioPreviewState.SetActiveStudio(null);
            if (previewView != null)
            {
                previewView.Dispose();
                previewView = null;
            }
        }

        private void OnDestroy()
        {
            BodyStudioPreviewGPU.HeatmapStateChanged -= OnHeatmapStateChanged;
            BodyStudioPreviewGPU.SetHeatmapEnabled(false);
            SceneView.duringSceneGui -= OnSceneGUI;
            BodyStudioPosePreview.Stop();
            BodyStudioPreviewState.SetInteractiveDrag(false);
            pendingPreviewPush = false;
            wasInteractiveDrag = false;
            pendingMetrics = false;
            nextMetricsTime = 0;
            ReleaseHairPreviewPause();
            BodyStudioPreviewState.ClearDraftOverride();
            BodyStudioPreviewState.SetActiveStudio(null);
            if (previewView != null)
            {
                previewView.Dispose();
                previewView = null;
            }
        }

        public override void SaveChanges()
        {
            if (ApplyDraft())
                base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            RevertDraftToBaseline();
            BodyStudioPreviewState.ClearDraftOverride();
            base.DiscardChanges();
        }

#if UNITY_2022_2_OR_NEWER
        private void UndoHook(bool on) { Undo.undoRedoEvent -= OnUndoEvent; if (on) Undo.undoRedoEvent += OnUndoEvent; }
        private void OnUndoEvent(in UndoRedoInfo info) { HandleUndoRedo(); }
#else
        private void UndoHook(bool on) { Undo.undoRedoPerformed -= HandleUndoRedo; if (on) Undo.undoRedoPerformed += HandleUndoRedo; }
#endif

        private void StampDraft() { draftStamp = Math.Max(DateTime.UtcNow.Ticks, draftStamp + 1); }

        private void HandleUndoRedo()
        {
            BodyStudioPosePreview.Stop();   // measures again below
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            regionExpanded.Clear();
            if (draftStamp < avatarStamp)
            {
                draftStamp = avatarStamp;
                LoadDraftFromScene();
            }
            if (workingDraft == null) workingDraft = BodyStudioDraft.Default();
            workingDraft.Clamp();
            SyncDraftWithComponent();
            cachesDirty = true;
            draftDirtyCacheValid = false;
            InvalidatePlacementCache();
            BodyStudioBoneResolver.InvalidateCache(avatar);
            BodyStudioCircumference.InvalidateCache(avatar);
            previewView?.InvalidateRender();
            PushDraftToPreviewState();
            BodyStudioPreviewState.NotifyTopologyChanged();
            RecomputeMetricsNow(forceCircumferences: true);
            SyncTargetInputsFromMeasured();
            SyncUnsavedState();
            Repaint();
        }

        internal bool IsTargetingAvatar(GameObject targetAvatar)
        {
            if (targetAvatar == null || !IsSceneObject(avatar)) return false;
            if (avatar == targetAvatar) return true;
            Transform winRoot = MacaronCore.FindAvatarRoot(avatar.transform);
            Transform evtRoot = MacaronCore.FindAvatarRoot(targetAvatar.transform);
            return winRoot != null && winRoot == evtRoot;
        }

        internal bool HandleMeshEdited(
            MacaronMeshEditEvent evt,
            HashSet<MacaronBodyStudio> modifiedStudios,
            bool loggedWarningInScene)
        {
            if (!IsSceneObject(avatar)) return false;

            cachedStudio = FindStudioOnAvatar(avatar);
            bool wasDirty = IsDraftDirty();

            if (draftInitialized)
            {
                bool studioWasModified = cachedStudio != null
                    && modifiedStudios != null
                    && modifiedStudios.Contains(cachedStudio);

                if (!wasDirty && studioWasModified)
                {
                    BodyStudioDraft synced = BodyStudioDraft.FromComponent(cachedStudio);
                    Undo.RecordObject(this, BodyStudioMeshEditSync.UndoLabel);
                    StampDraft();
                    baselineDraft = synced;
                    workingDraft = synced.Clone();
                }
                else
                {
                    BodyStudioMeshEditSync.ClothSyncPlan basePlan = studioWasModified && baselineDraft != null
                        ? BodyStudioMeshEditSync.ComputeClothSyncPlan(baselineDraft.cloth, evt)
                        : default;
                    BodyStudioMeshEditSync.ClothSyncPlan workPlan = workingDraft != null
                        ? BodyStudioMeshEditSync.ComputeClothSyncPlan(workingDraft.cloth, evt)
                        : default;

                    if (basePlan.HasChanges || workPlan.HasChanges)
                    {
                        Undo.RecordObject(this, BodyStudioMeshEditSync.UndoLabel);
                        StampDraft();
                        if (basePlan.HasChanges)
                        {
                            BodyStudioMeshEditSync.ApplyClothSyncPlan(
                                baselineDraft.cloth, evt, in basePlan, null, logWarnings: false);
                            baselineDraft.Clamp();
                        }
                        if (workPlan.HasChanges)
                        {
                            BodyStudioMeshEditSync.ApplyClothSyncPlan(
                                workingDraft.cloth, evt, in workPlan, this, logWarnings: !loggedWarningInScene);
                            workingDraft.Clamp();
                        }
                    }
                }
            }

            cachedBoneMap = null;
            cachesDirty = true;
            draftDirtyCacheValid = false;
            InvalidatePlacementCache();
            lastAvatarTransformCount = -1;
            BodyStudioBoneResolver.InvalidateCache(avatar);
            BodyStudioCircumference.InvalidateCache(avatar);
            previewView?.Preview2D?.ClearAvatarCache();
            previewView?.InvalidateRender();

            bool previewNotified = false;
            if (workingDraft != null)
            {
                PushDraftToPreviewState();
                previewNotified = true;
            }

            SyncUnsavedState();
            Repaint();
            return previewNotified;
        }

        // Reuse storage only. Always count live components, including inactive children,
        // and release references immediately so closing a scene cannot pin its hierarchy.
        private readonly List<Transform> hierarchyTransforms = new List<Transform>();
        private readonly List<Renderer> hierarchyRenderers = new List<Renderer>();

        private static int CountChildren<T>(GameObject root, List<T> scratch) where T : Component
        {
            root.GetComponentsInChildren(true, scratch);
            int count = scratch.Count;
            scratch.Clear();
            return count;
        }

        private int CountRenderers(GameObject root, out int activeHash)
        {
            root.GetComponentsInChildren(true, hierarchyRenderers);
            activeHash = 17;
            for (int i = 0; i < hierarchyRenderers.Count; i++)
            {
                Renderer r = hierarchyRenderers[i];
                bool counts = r.gameObject.activeInHierarchy && !BodyStudioBoneResolver.IsEditorOnly(r.transform, root.transform);
                activeHash = unchecked(activeHash * 31 + (counts ? r.GetInstanceID() : 0));
            }
            int count = hierarchyRenderers.Count;
            hierarchyRenderers.Clear();
            return count;
        }

        private void OnHierarchyChanged()
        {
            if (!IsSceneObject(avatar)) return;
            // Ignore hierarchy churn while AnimationMode pose preview is active.
            if (BodyStudioPosePreview.IsActive) return;
            int tfCount = CountChildren(avatar, hierarchyTransforms);
            int rendCount = CountRenderers(avatar, out int activeHash);
            MacaronBodyStudio st = FindStudioOnAvatar(avatar);
            int stId = st != null ? st.GetInstanceID() : 0;
            if (tfCount == lastAvatarTransformCount && rendCount == lastAvatarRendererCount
                && activeHash == lastActiveRendererHash && stId == lastStudioInstanceId)
            {
                // Ignore NDMF background preview proxy hierarchy churn to prevent 2D/UI flicker
                return;
            }
            lastAvatarTransformCount = tfCount;
            lastAvatarRendererCount = rendCount;
            lastActiveRendererHash = activeHash;
            lastStudioInstanceId = stId;
            cachesDirty = true;
            draftDirtyCacheValid = false;
            InvalidatePlacementCache();
            BodyStudioBoneResolver.InvalidateCache(avatar);
            BodyStudioCircumference.InvalidateCache(avatar);
            previewView?.Preview2D?.ClearAvatarCache();
            previewView?.MarkDraftDirty();
            // Let BodyStudioPreviewFilter's single debounced delayCall trigger NotifyTopologyChanged() once
            // so dropping an outfit does not trigger two back-to-back full NDMF proxy rebuilds.
            Repaint();
        }

        private void OnSelectionChanged()
        {
            if (avatar == null && TryResolveFromSelection())
            {
                Repaint();
            }
        }

        private void OnHeatmapStateChanged()
        {
            lastObservedHeatmapStats = BodyStudioPreviewGPU.HeatmapEnabled
                ? BodyStudioPreviewGPU.LastHeatmapStats
                : default;
            Repaint();
        }

        private void OnPreviewStateChanged()
        {
            int topoRev = BodyStudioPreviewState.TopologyRevision;
            if (topoRev != lastObservedTopoRev)
            {
                lastObservedTopoRev = topoRev;
                if (IsSceneObject(avatar))
                {
                    lastAvatarTransformCount = CountChildren(avatar, hierarchyTransforms);
                    lastAvatarRendererCount = CountRenderers(avatar, out lastActiveRendererHash);
                    cachesDirty = true;
                    InvalidatePlacementCache();
                    BodyStudioBoneResolver.InvalidateCache(avatar);
                    BodyStudioCircumference.InvalidateCache(avatar);
                    previewView?.Preview2D?.ClearAvatarCache();
                    previewView?.MarkDraftDirty();
                }
            }
            UpdateHairPreviewPause();
            Repaint();
        }

        private bool TryResolveFromSelection()
        {
            GameObject sel = Selection.activeGameObject;
            if (!IsSceneObject(sel)) return false;
            Transform root = MacaronCore.FindAvatarRoot(sel.transform);
            if (root == null) return false;
            SetAvatar(root.gameObject);
            return true;
        }

        private void SetAvatar(GameObject target)
        {
            GameObject resolved = null;
            if (IsSceneObject(target))
            {
                Transform root = MacaronCore.FindAvatarRoot(target.transform);
                resolved = root != null ? root.gameObject : target;
            }
            if (avatar == resolved) return;
            BodyStudioPosePreview.Stop();

            if (draftInitialized && IsSceneObject(avatar) && IsDraftDirty())
            {
                int choice = EditorUtility.DisplayDialogComplex(
                    BodyStudioLocalization.T("尚未套用變更"),
                    BodyStudioLocalization.T("切換角色前有尚未套用的體型調整，要套用還是放棄變更？"),
                    BodyStudioLocalization.T("套用並切換"),
                    BodyStudioLocalization.T("取消切換"),
                    BodyStudioLocalization.T("放棄並切換"));

                if (choice == 1) return;
                if (choice == 0)
                {
                    if (!ApplyDraft()) return;
                }
                else RevertDraftToBaseline();
            }

            // The steps recorded so far belong to the draft of the old avatar.
            Undo.FlushUndoRecordObjects();
            StampDraft();
            avatarStamp = draftStamp;
            avatar = resolved;
            editViewPosition = false;
            statusBanner = null;
            pendingClearBanner = false;
            pendingClearInfoBanner = false;
            layoutAlertBanner = null;
            ClearRegionExpandedState();
            if (circumferenceTargetInputs == null || circumferenceTargetInputs.Length != 5)
                circumferenceTargetInputs = new float[5];
            else
                Array.Clear(circumferenceTargetInputs, 0, circumferenceTargetInputs.Length);
            cachesDirty = true;
            draftDirtyCacheValid = false;
            InvalidatePlacementCache();
            draftInitialized = false;
            BodyStudioBoneResolver.InvalidateCache(avatar);
            BodyStudioCircumference.InvalidateCache(avatar);
            previewView?.InvalidateRender();
            RefreshCachesNow();
            LoadDraftFromScene();
            SyncTargetInputsFromMeasured();
            UpdatePreviewBinding();
        }

        private static bool IsSceneObject(GameObject go)
        {
            return go != null && go.scene.IsValid() && !EditorUtility.IsPersistent(go);
        }

        private void LoadDraftFromScene()
        {
            cachedStudio = IsSceneObject(avatar) ? FindStudioOnAvatar(avatar) : null;
            baselineDraft = BodyStudioDraft.FromComponent(cachedStudio);
            workingDraft = baselineDraft.Clone();
            draftDirtyCacheValid = false;
            draftInitialized = IsSceneObject(avatar);
            InvalidatePlacementCache();

            if (IsSceneObject(avatar))
            {
                PushDraftToPreviewState();
                RecomputeMetricsNow(forceCircumferences: true);
                SyncTargetInputsFromMeasured();
            }
            else
            {
                BodyStudioPreviewState.ClearDraftOverride();
            }
            SyncUnsavedState();
        }

        private void RevertDraftToBaseline()
        {
            bool prevOblique = workingDraft?.protection != null && workingDraft.protection.enableObliqueBoneScale;
            bool prevToggle = workingDraft?.toggle != null && workingDraft.toggle.enabled;
            workingDraft = (baselineDraft ?? BodyStudioDraft.Default()).Clone();
            bool nextOblique = workingDraft.protection != null && workingDraft.protection.enableObliqueBoneScale;
            bool nextToggle = workingDraft.toggle != null && workingDraft.toggle.enabled;
            draftDirtyCacheValid = false;
            InvalidatePlacementCache();
            previewView?.MarkDraftDirty();
            if (IsSceneObject(avatar))
            {
                PushDraftToPreviewState();
                if (prevOblique != nextOblique || ((prevOblique || nextOblique) && prevToggle != nextToggle))
                {
                    BodyStudioBoneResolver.InvalidateCache(avatar);
                    BodyStudioCircumference.InvalidateCache(avatar);
                    BodyStudioPreviewState.NotifyTopologyChanged();
                }
                RecomputeMetricsNow(forceCircumferences: true);
                SyncTargetInputsFromMeasured();
            }
            SyncUnsavedState();
            SceneView.RepaintAll();
            statusBanner = BodyStudioLocalization.T("已還原為尚未套用前的狀態。");
            statusBannerType = MessageType.Info;
            pendingClearBanner = false;
            pendingClearInfoBanner = false;
            Repaint();
        }

        private bool IsDraftDirty()
        {
            if (!draftInitialized || !IsSceneObject(avatar)) return false;
            if (workingDraft == null || baselineDraft == null) return false;
            if (!draftDirtyCacheValid)
            {
                cachedDraftDirty = !workingDraft.ContentEquals(baselineDraft);
                draftDirtyCacheValid = true;
            }
            return cachedDraftDirty;
        }

        // The component also changes outside this window: Undo of an Apply from an earlier window, the Inspector,
        // a prefab revert, deletion. Follow it, but keep edits that are not applied yet. True if the draft changed.
        private bool SyncDraftWithComponent()
        {
            if (!draftInitialized || !IsSceneObject(avatar) || workingDraft == null || baselineDraft == null) return false;
            BodyStudioDraft current = BodyStudioDraft.FromComponent(FindStudioOnAvatar(avatar));
            if (current.ContentEquals(baselineDraft)) return false;
            bool edited = !workingDraft.ContentEquals(baselineDraft);
            baselineDraft = current;
            draftDirtyCacheValid = false;
            if (edited) return false;
            workingDraft = current.Clone();
            return true;
        }

        private void SyncUnsavedState()
        {
            bool dirty = IsDraftDirty();
            hasUnsavedChanges = dirty;
            saveChangesMessage = BodyStudioLocalization.T("體型調整尚未套用，確定要關閉嗎？（直接關閉或選「捨棄」將會取消本次變更）");
        }

        private void PushDraftToPreviewState()
        {
            if (IsSceneObject(avatar) && workingDraft != null)
            {
                BodyStudioPreviewState.SetDraftOverride(avatar, workingDraft);
            }
            else
            {
                BodyStudioPreviewState.ClearDraftOverride();
            }
            UpdateHairPreviewPause();
        }

        private void RefreshCachesIfNeeded()
        {
            if (Event.current.type != EventType.Layout) return;
            if (GUIUtility.hotControl != 0) return;
            if (CachesAreStale) RefreshCachesNow();
        }

        // An edit that changes the clothing list drops it.
        private bool CachesAreStale => cachesDirty
            || EditorApplication.timeSinceStartup >= nextAutoRefreshTime
            || (cachedClothing == null && IsSceneObject(avatar));

        private void RefreshCachesNow()
        {
            bool wasDirty = cachesDirty;
            // Everything is measured again below, from the skeleton as it stands in the scene: not from a posed one.
            if (wasDirty) BodyStudioPosePreview.Stop();
            cachesDirty = false;
            nextAutoRefreshTime = EditorApplication.timeSinceStartup + 2.0;

            if (!IsSceneObject(avatar))
            {
                cachedStudio = null;
                cachedBoneMap = null;
                cachedMetrics = default;
                cachedBaseMetrics = default;
                cachedBaselineProfile = default;
                cachedCircumferences = default;
                lastAvatarTransformCount = -1;
                lastStudioInstanceId = 0;
                cachedHeavyAvatarId = 0;
                cachedHeavyTopoRev = -1;
                cachedHeavyStudioId = -1;
                cachedDoctorWarnings.Clear();
                cachedClothing = null;
                cachedVrcDesc = null;
                cachedVrcDescAvatarId = 0;
                cachedFloorMarkers = null;
                cachedFloorAdjAvatarId = 0;
                cachedFloorAdjTopoRev = -1;
                InvalidatePlacementCache();
                UpdatePreviewBinding();
                return;
            }

            cachedStudio = FindStudioOnAvatar(avatar);
            int curTopoRev = BodyStudioPreviewState.TopologyRevision;
            int avatarId = avatar.GetInstanceID();
            RefreshPlacementComponents(avatar, curTopoRev);
            lastStudioInstanceId = cachedStudio != null ? cachedStudio.GetInstanceID() : 0;
            if (!draftInitialized)
            {
                baselineDraft = BodyStudioDraft.FromComponent(cachedStudio);
                workingDraft = baselineDraft.Clone();
                draftDirtyCacheValid = false;
                draftInitialized = true;
                PushDraftToPreviewState();
            }
            else if (SyncDraftWithComponent())
            {
                BodyStudioPosePreview.Stop();
                cachedClothing = null;
                InvalidatePlacementCache();
                previewView?.MarkDraftDirty();
                PushDraftToPreviewState();
                BodyStudioPreviewState.NotifyTopologyChanged();
            }

            bool needHeavyRefresh = wasDirty
                || cachedHeavyAvatarId != avatarId
                || cachedHeavyTopoRev != curTopoRev
                || cachedHeavyStudioId != lastStudioInstanceId;
            if (needHeavyRefresh) BodyStudioPosePreview.Stop();

            cachedBoneMap = BodyStudioBoneResolver.Resolve(avatar);
            string curHash = workingDraft != null ? workingDraft.ComputeGeometryHash() : "";
            if (wasDirty || !string.Equals(curHash, cachedMetricsHash, StringComparison.Ordinal))
            {
                RecomputeMetricsNow();
            }

            if (needHeavyRefresh)
            {
                lastAvatarTransformCount = CountChildren(avatar, hierarchyTransforms);
                lastAvatarRendererCount = CountRenderers(avatar, out lastActiveRendererHash);
                cachedBaselineProfile = BodyStudioBoneResolver.MeasureBaselineProfile(avatar, cachedBoneMap);
                cachedDoctorWarnings = BodyStudioBoneResolver.RunDoctorChecks(avatar, cachedStudio) ?? new List<BodyDoctorWarning>();
                cachedClothing = BodyStudioClothingDetector.Detect(avatar, workingDraft != null ? workingDraft.cloth : null, false);
                cachedHeavyAvatarId = avatarId;
                cachedHeavyTopoRev = curTopoRev;
                cachedHeavyStudioId = lastStudioInstanceId;
            }
            else if (cachedClothing == null)
            {
                cachedClothing = BodyStudioClothingDetector.Detect(avatar, workingDraft != null ? workingDraft.cloth : null, false);
            }
            UpdatePreviewBinding();
            SyncUnsavedState();
        }

        private void RecomputeMetricsNow(bool forceCircumferences = false)
        {
            pendingMetrics = false;
            if (!IsSceneObject(avatar))
            {
                cachedMetrics = default;
                cachedBaseMetrics = default;
                cachedCircumferences = default;
                return;
            }
            if (cachedBoneMap == null || cachedBoneMap.AvatarRoot != avatar)
                cachedBoneMap = BodyStudioBoneResolver.Resolve(avatar);

            BodyMainParams defMain = BodyMainParams.Default();
            BodyFineParams defFine = BodyFineParams.Default();
            BodyProtectionSettings defProt = BodyProtectionSettings.Default();
            int avatarId = avatar.GetInstanceID();
            int topoRev = BodyStudioPreviewState.TopologyRevision;
            if (cachedBaseMetricsAvatarId != avatarId || cachedBaseMetricsTopoRev != topoRev)
            {
                cachedBaseMetrics = BodyStudioBoneResolver.EstimateMetrics(avatar, cachedBoneMap, in defMain, in defFine, in defProt);
                cachedBaseMetricsAvatarId = avatarId;
                cachedBaseMetricsTopoRev = topoRev;
            }

            double now = EditorApplication.timeSinceStartup;
            bool evalCirc = forceCircumferences
                || !cachedCircumferences.IsValid
                || !BodyStudioPreviewState.IsInteractiveDrag
                || now >= nextCircumferenceDragEvalTime;

            if (workingDraft != null)
            {
                BodyProtectionSettings p = workingDraft.protection ?? defProt;
                cachedMetrics = BodyStudioBoneResolver.EstimateMetrics(avatar, cachedBoneMap, in workingDraft.main, in workingDraft.fine, in p);
                if (evalCirc)
                {
                    cachedCircumferences = BodyStudioCircumference.Measure(avatar, cachedBoneMap, workingDraft);
                    nextCircumferenceDragEvalTime = now + 0.06;
                    SyncTargetInputsFromMeasured();
                }
                cachedMetricsHash = workingDraft.ComputeGeometryHash();
            }
            else
            {
                cachedMetrics = cachedBaseMetrics;
                if (evalCirc)
                {
                    cachedCircumferences = BodyStudioCircumference.MeasureBaseline(avatar, cachedBoneMap, null);
                    nextCircumferenceDragEvalTime = now + 0.06;
                }
                cachedMetricsHash = "";
            }
        }

        private void SyncTargetInputsFromMeasured()
        {
            if (circumferenceTargetInputs == null || circumferenceTargetInputs.Length != 5)
                circumferenceTargetInputs = new float[5];
            if (!cachedCircumferences.IsValid || EditorGUIUtility.editingTextField)
                return;

            for (int k = 0; k < 5; k++)
            {
                BodyCircumferenceSlice s = cachedCircumferences.Get((BodyCircumferenceKind)k);
                if (s.IsValid)
                    circumferenceTargetInputs[k] = (float)Math.Round(s.PerimeterCm, 1);
            }
        }

        private static MacaronBodyStudio FindStudioOnAvatar(GameObject avatarRoot)
        {
            if (avatarRoot == null) return null;
            Transform t = MacaronContainer.FindBodyStudio(avatarRoot);
            if (t != null)
            {
                MacaronBodyStudio comp = t.GetComponent<MacaronBodyStudio>();
                if (comp != null) return comp;
            }
            return avatarRoot.GetComponentInChildren<MacaronBodyStudio>(true);
        }

        private void UpdatePreviewBinding()
        {
            BodyStudioPreviewState.SetActiveStudio(cachedStudio);
            UpdateHairPreviewPause();
        }

        private void UpdateHairPreviewPause()
        {
            // Keep Sheer Hair NDMF preview paused steadily while Body Studio is open with Live Preview
            // (matching Color Changer and Photo Craft) so slider touches/releases never toggle NDMF PreviewPrefs
            // or trigger full proxy pipeline teardowns that snap the avatar back to its unscaled shape.
            bool wantPause = BodyStudioPreviewState.LivePreviewEnabled && IsSceneObject(avatar);
            if (wantPause && !hairPauseHeld)
            {
                MacaronHairPreviewPause.Acquire(this, out _);
                hairPauseHeld = true;
            }
            else if (!wantPause && hairPauseHeld)
            {
                MacaronHairPreviewPause.Release(this, out _);
                hairPauseHeld = false;
            }
        }

        private void ReleaseHairPreviewPause()
        {
            if (!hairPauseHeld) return;
            MacaronHairPreviewPause.Release(this, out _);
            hairPauseHeld = false;
        }

        //------------------------------------------------------------------------------------------
        // Main OnGUI

        private void OnGUI()
        {
            InitStyles();
            titleContent.text = "lilMCR · " + BodyStudioLocalization.T("Body Studio 體型調整");
            SyncUnsavedState();

            if (!layoutStateInitialized || Event.current.type == EventType.Layout)
            {
                if (GUIUtility.hotControl == 0)
                {
                    if (pendingClearBanner)
                    {
                        statusBanner = null;
                        pendingClearBanner = false;
                        pendingClearInfoBanner = false;
                    }
                    else if (pendingClearInfoBanner)
                    {
                        if (statusBannerType == MessageType.Info)
                            statusBanner = null;
                        pendingClearInfoBanner = false;
                    }

                    layoutAlertBanner = (!string.IsNullOrEmpty(statusBanner) && statusBannerType != MessageType.Info)
                        ? statusBanner
                        : null;
                    layoutAlertType = statusBannerType;
                    layoutPoseProgressVisible = BodyStudioPosePreview.IsActive
                        && BodyStudioPosePreview.ActiveClip != null
                        && BodyStudioPosePreview.ActiveClip.length > 0.001f;
                    layoutFineHeadNonUniformWarning = workingDraft != null && workingDraft.fine.HasNonUniformHeadScale;
                }

                layoutActiveTab = activeTab;
                layoutSelectedRegion = selectedRegion;
                layoutShowAllRegions = showAllRegions;
                layoutDoctorTab = showDoctorTab;
                layoutCircumferenceValidMask = BuildCircumferenceValidMask(cachedCircumferences);
                layoutLivePreviewEnabled = BodyStudioPreviewState.LivePreviewEnabled;
                layoutToggleEnabled = workingDraft != null && workingDraft.toggle != null && workingDraft.toggle.enabled;
                layoutHeatmapMode = BodyStudioPreviewGPU.CurrentHeatmapMode;
                layoutHeatmapStats = layoutHeatmapMode != BodyStudioPreviewGPU.HeatmapMode.Off
                    ? BodyStudioPreviewGPU.LastHeatmapStats
                    : default;
                lastObservedHeatmapStats = layoutHeatmapStats;
                layoutStateInitialized = true;
            }

            RefreshCachesIfNeeded();

            MacaronGUI.Banner(
                "lilMCR · " + BodyStudioLocalization.T("Body Studio 體型調整"),
                BodyStudioLocalization.T("非破壞性即時預覽骨架比例、衣服防穿模與選配遊戲內體型切換。"));

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                ML.LanguagePopup();
            }

            DrawTopBar();
            DrawDoctorBanners();

            if (!IsSceneObject(avatar))
            {
                EditorGUILayout.HelpBox(
                    BodyStudioLocalization.T("請先在 Hierarchy 選擇角色，或於上方欄位指定場景中的角色物件。"),
                    MessageType.Info);
                return;
            }

            if (workingDraft == null)
            {
                LoadDraftFromScene();
            }

            bool isWide = position.width >= WideBreakpoint;
            if (isWide)
                DrawWideDualPane();
            else
                DrawNarrowStackedPane();

            DrawBottomAlertBanner();
            DrawBottomActionBar();

            // Repaint smoothly while hovering 2D avatar preview
            if (Event.current.type == EventType.MouseMove && previewView != null && previewView.HoveredRegion != BodyStudioRegionId.None)
            {
                Repaint();
            }
        }

        private void DrawTopBar()
        {
            bool narrow = position.width < WideBreakpoint;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(BodyStudioLocalization.T("角色"), GUILayout.Width(42f));
                    EditorGUI.BeginChangeCheck();
                    var picked = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true);
                    if (EditorGUI.EndChangeCheck())
                    {
                        // SetAvatar can open a dialog, which breaks the layout groups that are open here.
                        EditorApplication.delayCall += () =>
                        {
                            if (this == null) return;
                            SetAvatar(picked);
                            Repaint();
                        };
                    }

                    if (GUILayout.Button(BodyStudioLocalization.T("自動偵測角色"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("自動偵測角色"), EditorStyles.miniButton, narrow ? 96f : 112f)))
                    {
                        EditorApplication.delayCall += () =>
                        {
                            if (this != null && TryResolveFromSelection()) Repaint();
                        };
                    }
                }

                if (IsSceneObject(avatar) && workingDraft != null)
                {
                    GUILayout.Space(3f);

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool live = BodyStudioPreviewState.LivePreviewEnabled;
                        Color prevBg = GUI.backgroundColor;
                        GUI.backgroundColor = live ? MacaronGUI.Mint : prevBg;
                        if (GUILayout.Toggle(live, BodyStudioLocalization.T("即時預覽"), "Button", GUILayout.Height(21f)) != live)
                        {
                            BodyStudioPreviewState.SetLivePreviewEnabled(!live);
                            UpdateHairPreviewPause();
                        }

                        bool clothPrev = BodyStudioPreviewState.ClothPreviewEnabled;
                        using (new EditorGUI.DisabledScope(!BodyStudioPreviewState.LivePreviewEnabled))
                        {
                            GUI.backgroundColor = clothPrev ? MacaronGUI.Accent : prevBg;
                            if (GUILayout.Toggle(clothPrev, BodyStudioLocalization.T("衣服防穿模預覽"), "Button", GUILayout.Height(21f)) != clothPrev)
                            {
                                BodyStudioPreviewState.SetClothPreviewEnabled(!clothPrev);
                            }

                            bool hmActive = BodyStudioPreviewGPU.HeatmapEnabled;
                            GUI.backgroundColor = hmActive ? MacaronGUI.Accent : prevBg;
                            if (GUILayout.Toggle(hmActive, BodyStudioLocalization.T("熱力圖"), "Button", GUILayout.Height(21f)) != hmActive)
                            {
                                bool nextHm = !hmActive;
                                BodyStudioPreviewGPU.SetHeatmapEnabled(nextHm);
                                if (nextHm)
                                {
                                    showDoctorTab = false;
                                    if (activeTab == BodyStudioTab.Presets)
                                        SwitchToMainTab();
                                    showHeatmapPanel = true;
                                }
                            }
                        }
                        GUI.backgroundColor = prevBg;

                        // Too narrow for one line in most languages.
                        if (narrow)
                        {
                            GUILayout.EndHorizontal();
                            GUILayout.BeginHorizontal();
                        }
                        GUILayout.FlexibleSpace();

                        if (GUILayout.Button(BodyStudioLocalization.T("預設庫"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("預設庫"), EditorStyles.miniButton, 74f), GUILayout.Height(21f)))
                        {
                            showDoctorTab = false;
                            activeTab = BodyStudioTab.Presets;
                        }

                        GUI.backgroundColor = showDoctorTab ? MacaronGUI.Accent : prevBg;
                        if (GUILayout.Toggle(showDoctorTab, BodyStudioLocalization.T("相容性檢查"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("相容性檢查"), EditorStyles.miniButton, narrow ? 74f : 86f), GUILayout.Height(21f)) != showDoctorTab)
                        {
                            showDoctorTab = !showDoctorTab;
                            if (showDoctorTab && IsSceneObject(avatar))
                            {
                                cachedDoctorWarnings = BodyStudioBoneResolver.RunDoctorChecks(avatar, cachedStudio) ?? new List<BodyDoctorWarning>();
                            }
                            Repaint();
                        }
                        GUI.backgroundColor = prevBg;

                        if (GUILayout.Button(BodyStudioLocalization.T("全部重設"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("全部重設"), EditorStyles.miniButton, 78f), GUILayout.Height(21f)))
                        {
                            if (workingDraft.IsDefault())
                            {
                                MutateDraft("lilMCR Body Studio Reset All", d => d.ResetAll());
                            }
                            else
                            {
                                EditorApplication.delayCall += () =>
                                {
                                    if (this == null || workingDraft == null) return;
                                    if (EditorUtility.DisplayDialog(
                                        BodyStudioLocalization.T("重設確認"),
                                        BodyStudioLocalization.T("確定要將所有主部位與細小部位數值恢復為預設嗎？（需點擊「套用」才會寫入角色）"),
                                        BodyStudioLocalization.T("確定重設"),
                                        BodyStudioLocalization.T("取消")))
                                    {
                                        MutateDraft("lilMCR Body Studio Reset All", d => d.ResetAll());
                                    }
                                };
                            }
                        }
                    }
                }
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox(
                    BodyStudioLocalization.T("目前處於 Play Mode，請先離開 Play Mode 再將 Body Studio 變更套用至場景。"),
                    MessageType.Warning);
            }
        }

        private void DrawDoctorBanners()
        {
#if !LILMCR_NDMF
            EditorGUILayout.HelpBox(
                BodyStudioLocalization.T("此角色尚未安裝 NDMF，即時預覽與建置套用需要 NDMF。"),
                MessageType.Warning);
#endif
            if (layoutDoctorTab || cachedDoctorWarnings == null || cachedDoctorWarnings.Count == 0) return;

            for (int i = 0; i < cachedDoctorWarnings.Count; i++)
            {
                BodyDoctorWarning w = cachedDoctorWarnings[i];
                MessageType mt = w.Level == BodyDoctorSeverity.Error
                    ? MessageType.Error
                    : (w.Level == BodyDoctorSeverity.Warning ? MessageType.Warning : MessageType.Info);

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox(BodyStudioLocalization.T(w.MessageKey), mt);
                    if (w.Context != null && GUILayout.Button(BodyStudioLocalization.T("選取"), MacaronGUI.FitWidth(BodyStudioLocalization.T("選取"), GUI.skin.button, 52f), GUILayout.Height(36f)))
                    {
                        Selection.activeObject = w.Context;
                        EditorGUIUtility.PingObject(w.Context);
                    }
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Responsive Dual-Pane & Narrow Stacked Layouts

        private void DrawWideDualPane()
        {
            float leftWidth = GetLeftPaneWidth();
            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
            {
                // Left Pane: Real-time 2D Front & Side orthographic render
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(leftWidth), GUILayout.ExpandHeight(true)))
                {
                    bool hasHumanoid = cachedBoneMap != null && cachedBoneMap.IsHumanoid;
                    if (previewView == null) previewView = new BodyStudioSilhouetteView();
                    previewView.Draw(
                        avatar,
                        cachedBoneMap,
                        workingDraft,
                        cachedMetrics,
                        hasHumanoid,
                        ref activeTab,
                        ref viewSide,
                        ref selectedRegion,
                        0f,
                        out bool tabChanged,
                        out bool regionClicked);

                    if (regionClicked)
                    {
                        showDoctorTab = false;
                        if (activeTab == BodyStudioTab.Presets)
                            SwitchToMainTab();
                        SetRegionExpanded(selectedRegion, true);
                        pendingScrollRegion = selectedRegion;
                        Repaint();
                    }
                    else if (tabChanged)
                    {
                        showDoctorTab = false;
                        Repaint();
                    }
                    DrawPosePreviewBar();
                }

                GUILayout.Space(6f);

                // Right Pane
                float rightWidth = Mathf.Max(260f, position.width - leftWidth - 28f);
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    rightScroll = EditorGUILayout.BeginScrollView(rightScroll);
                    DrawRightPaneContents(rightWidth);
                    EditorGUILayout.EndScrollView();
                }
            }

            ApplyPendingScroll();
        }

        private void DrawNarrowStackedPane()
        {
            narrowScroll = EditorGUILayout.BeginScrollView(narrowScroll);

            bool hasHumanoid = cachedBoneMap != null && cachedBoneMap.IsHumanoid;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (previewView == null) previewView = new BodyStudioSilhouetteView();
                previewView.Draw(
                    avatar,
                    cachedBoneMap,
                    workingDraft,
                    cachedMetrics,
                    hasHumanoid,
                    ref activeTab,
                    ref viewSide,
                    ref selectedRegion,
                    360f,
                    out bool tabChanged,
                    out bool regionClicked);

                if (regionClicked)
                {
                    showDoctorTab = false;
                    if (activeTab == BodyStudioTab.Presets)
                        SwitchToMainTab();
                    SetRegionExpanded(selectedRegion, true);
                    Repaint();
                }
                else if (tabChanged)
                {
                    showDoctorTab = false;
                    Repaint();
                }
                DrawPosePreviewBar();
            }

            GUILayout.Space(6f);
            DrawRightPaneContents(Mathf.Max(260f, position.width - 28f));

            EditorGUILayout.EndScrollView();
        }

        private void ApplyPendingScroll()
        {
            if (pendingScrollRegion == BodyStudioRegionId.None || Event.current.type != EventType.Repaint) return;
            if (regionHeaderRects.TryGetValue(pendingScrollRegion, out Rect r))
            {
                rightScroll.y = Mathf.Max(0f, r.y - 6f);
                pendingScrollRegion = BodyStudioRegionId.None;
                Repaint();
            }
        }

        //------------------------------------------------------------------------------------------
        // Right Pane: Parameters / Presets Library + Cloth + Toggle + Protection

        private void DrawRightPaneContents(float availableWidth)
        {
            if (layoutDoctorTab)
            {
                DrawDoctorTabView();
                GUILayout.Space(8f);
                return;
            }

            if (layoutActiveTab == BodyStudioTab.Presets)
            {
                presetView.Draw(
                    avatar,
                    cachedBoneMap,
                    workingDraft,
                    cachedBaseMetrics,
                    cachedBaselineProfile,
                    availableWidth,
                    preset =>
                    {
                        MutateDraft("Preview Body Studio Preset", d => BodyStudioPreset.ApplyTo(preset, d));
                        statusBanner = BodyStudioLocalization.F("已載入預設預覽：{0}（請點擊「套用」寫入角色）", workingDraft.activePresetName);
                        statusBannerType = MessageType.Info;
                        pendingClearBanner = false;
                        pendingClearInfoBanner = false;
                    },
                    SetActivePresetName,
                    (msg, type) =>
                    {
                        statusBanner = msg;
                        statusBannerType = type;
                        pendingClearBanner = false;
                        pendingClearInfoBanner = false;
                        Repaint();
                    });
                GUILayout.Space(8f);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                string selTitle = BodyStudioSilhouetteView.GetRegionDisplayName(layoutSelectedRegion, layoutActiveTab);
                EditorGUILayout.LabelField(selTitle, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                bool nextAll = GUILayout.Toggle(
                    showAllRegions,
                    BodyStudioLocalization.T(showAllRegions ? "全部展開" : "僅顯示選取部位"),
                    EditorStyles.miniButton,
                    GUILayout.Width(116f));
                if (nextAll != showAllRegions)
                {
                    showAllRegions = nextAll;
                    Repaint();
                }
            }

            GUILayout.Space(4f);

            if (layoutActiveTab == BodyStudioTab.Main)
                DrawMainTabRegions();
            else
                DrawFineTabRegions();

            GUILayout.Space(8f);
            DrawCircumferenceSolverPanel();
            GUILayout.Space(4f);
            DrawClothAntiClippingPanel();
            GUILayout.Space(4f);
            DrawHeatmapPreviewPanel();
            GUILayout.Space(4f);
            DrawInGameTogglePanel();
            GUILayout.Space(4f);
            DrawProtectionPanel();
            GUILayout.Space(4f);
            DrawDoctorFoldoutPanel();
            GUILayout.Space(8f);
        }

        private void DrawMainTabRegions()
        {
            BodyStudioRegionId[] order =
            {
                BodyStudioRegionId.OverallHeight,
                BodyStudioRegionId.Head,
                BodyStudioRegionId.Neck,
                BodyStudioRegionId.Shoulders,
                BodyStudioRegionId.Chest,
                BodyStudioRegionId.TorsoWaist,
                BodyStudioRegionId.Hips,
                BodyStudioRegionId.UpperArm,
                BodyStudioRegionId.UpperLeg,
                BodyStudioRegionId.LowerLeg,
            };

            if (layoutSelectedRegion == BodyStudioRegionId.Hand || layoutSelectedRegion == BodyStudioRegionId.Foot)
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(
                        BodyStudioSilhouetteView.GetRegionDisplayName(layoutSelectedRegion, BodyStudioTab.Fine)
                        + " — " + BodyStudioLocalization.T("此部位屬於「細小部位」分頁"),
                        EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button(BodyStudioLocalization.T("切換至細小部位"), MacaronGUI.FitWidth(BodyStudioLocalization.T("切換至細小部位"), GUI.skin.button, 130f)))
                    {
                        activeTab = BodyStudioTab.Fine;
                        SetRegionExpanded(selectedRegion, true);
                        pendingScrollRegion = selectedRegion;
                        Repaint();
                    }
                }
                GUILayout.Space(4f);
            }

            for (int i = 0; i < order.Length; i++)
            {
                BodyStudioRegionId r = order[i];
                if (!layoutShowAllRegions && r != layoutSelectedRegion) continue;
                DrawRegionCard(r, BodyStudioTab.Main);
            }
        }

        private void DrawFineTabRegions()
        {
            BodyStudioRegionId[] order =
            {
                BodyStudioRegionId.Head,
                BodyStudioRegionId.Neck,
                BodyStudioRegionId.Shoulders,
                BodyStudioRegionId.TorsoWaist,
                BodyStudioRegionId.Hips,
                BodyStudioRegionId.UpperArm,
                BodyStudioRegionId.LowerArm,
                BodyStudioRegionId.Hand,
                BodyStudioRegionId.UpperLeg,
                BodyStudioRegionId.LowerLeg,
                BodyStudioRegionId.Foot,
            };

            if (layoutSelectedRegion == BodyStudioRegionId.OverallHeight || layoutSelectedRegion == BodyStudioRegionId.Chest)
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(
                        BodyStudioSilhouetteView.GetRegionDisplayName(layoutSelectedRegion, BodyStudioTab.Main)
                        + " — " + BodyStudioLocalization.T("此部位屬於「主部位」分頁"),
                        EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button(BodyStudioLocalization.T("切換至主部位"), MacaronGUI.FitWidth(BodyStudioLocalization.T("切換至主部位"), GUI.skin.button, 130f)))
                    {
                        activeTab = BodyStudioTab.Main;
                        SetRegionExpanded(selectedRegion, true);
                        pendingScrollRegion = selectedRegion;
                        Repaint();
                    }
                }
                GUILayout.Space(4f);
            }

            for (int i = 0; i < order.Length; i++)
            {
                BodyStudioRegionId r = order[i];
                if (!layoutShowAllRegions && r != layoutSelectedRegion) continue;
                DrawRegionCard(r, BodyStudioTab.Fine);
            }
        }

        private bool TryGetRegionExpanded(BodyStudioRegionId region, out bool open)
        {
            int idx = (int)region;
            if (idx < 0 || idx >= 31)
            {
                open = false;
                return false;
            }
            int bit = 1 << idx;
            if ((expandedRegionsInitMask & bit) != 0)
            {
                open = (expandedRegionsOpenMask & bit) != 0;
                regionExpanded[region] = open;
                return true;
            }
            if (regionExpanded.TryGetValue(region, out open))
            {
                expandedRegionsInitMask |= bit;
                if (open) expandedRegionsOpenMask |= bit;
                else expandedRegionsOpenMask &= ~bit;
                return true;
            }
            open = false;
            return false;
        }

        private void SetRegionExpanded(BodyStudioRegionId region, bool open)
        {
            regionExpanded[region] = open;
            int idx = (int)region;
            if (idx >= 0 && idx < 31)
            {
                int bit = 1 << idx;
                expandedRegionsInitMask |= bit;
                if (open) expandedRegionsOpenMask |= bit;
                else expandedRegionsOpenMask &= ~bit;
            }
        }

        private void ClearRegionExpandedState()
        {
            regionExpanded.Clear();
            expandedRegionsInitMask = 0;
            expandedRegionsOpenMask = 0;
        }

        private void DrawRegionCard(BodyStudioRegionId region, BodyStudioTab tab)
        {
            bool isSelected = region == layoutSelectedRegion;
            bool isModified = workingDraft.IsRegionModified(region, tab);

            if (!TryGetRegionExpanded(region, out bool open))
            {
                open = isSelected || isModified;
                SetRegionExpanded(region, open);
            }
            if (!layoutShowAllRegions && isSelected) open = true;

            string resetLabel = BodyStudioLocalization.T("重設此部位");
            float resetW = Mathf.Max(52f, EditorStyles.miniButton.CalcSize(new GUIContent(resetLabel)).x + 10f);

            Rect headerRect = GUILayoutUtility.GetRect(10f, 22f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                regionHeaderRects[region] = headerRect;
                bool pro = EditorGUIUtility.isProSkin;
                Color bg = isSelected
                    ? new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, pro ? 0.25f : 0.30f)
                    : (pro ? new Color(0.20f, 0.20f, 0.25f, 1f) : new Color(0.86f, 0.86f, 0.92f, 1f));
                GUI.DrawTexture(headerRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, bg, 0f, 4f);

                if (isSelected)
                {
                    EditorGUI.DrawRect(new Rect(headerRect.x, headerRect.y + 2f, 3f, headerRect.height - 4f), MacaronGUI.Accent);
                }

                if (isModified)
                {
                    Rect dot = new Rect(headerRect.xMax - resetW - 16f, headerRect.center.y - 3.5f, 7f, 7f);
                    GUI.DrawTexture(dot, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, MacaronGUI.Mint, 0f, 3.5f);
                }
            }

            Rect foldRect = new Rect(headerRect.x + 6f, headerRect.y, Mathf.Max(40f, headerRect.width - resetW - 24f), headerRect.height);
            string title = BodyStudioSilhouetteView.GetRegionDisplayName(region, tab);
            bool nextOpen = EditorGUI.Foldout(foldRect, open, title, true, headerCardStyle);
            if (nextOpen != open)
            {
                SetRegionExpanded(region, nextOpen);
                if (nextOpen) selectedRegion = region;
                Repaint();
            }

            using (new EditorGUI.DisabledScope(!isModified))
            {
                Rect resetRect = new Rect(headerRect.xMax - resetW - 4f, headerRect.y + 2f, resetW, headerRect.height - 4f);
                if (GUI.Button(resetRect, resetLabel, EditorStyles.miniButton))
                {
                    MutateDraft("lilMCR Reset Region", d => d.ResetRegion(region));
                }
            }

            if (!open)
            {
                GUILayout.Space(2f);
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (tab == BodyStudioTab.Main)
                    DrawMainRegionBody(region);
                else
                    DrawFineRegionBody(region);
            }
            GUILayout.Space(4f);
        }

        private void DrawMainRegionBody(BodyStudioRegionId region)
        {
            switch (region)
            {
                case BodyStudioRegionId.OverallHeight:
                    DrawScaleSlider(BodyStudioLocalization.T("整體身高比例"), workingDraft.main.overallHeight, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Overall Height", d => d.main.overallHeight = v));
                    EditorGUILayout.Space(2f);
                    DrawUnifiedBodyLengthGroup();
                    DrawUnifiedArmLengthGroup();
                    DrawUnifiedLegLengthGroup();
                    break;

                case BodyStudioRegionId.Head:
                    DrawScaleSlider(BodyStudioLocalization.T("頭部大小"), workingDraft.main.headSize, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Head Size", d => d.main.headSize = v));
                    break;

                case BodyStudioRegionId.Neck:
                    DrawScaleSlider(BodyStudioLocalization.T("頸部長度"), workingDraft.main.neckLength, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Neck Length", d => d.main.neckLength = v));
                    DrawScaleSlider(BodyStudioLocalization.T("頸部粗細"), workingDraft.main.neckThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Neck Thickness", d => d.main.neckThickness = v));
                    DrawScaleSlider(BodyStudioLocalization.T("頸部左右粗細"), workingDraft.main.neckWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Neck Width", d => d.main.neckWidth = v));
                    DrawScaleSlider(BodyStudioLocalization.T("頸部前後粗細"), workingDraft.main.neckDepth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Neck Depth", d => d.main.neckDepth = v));
                    break;

                case BodyStudioRegionId.Shoulders:
                    DrawSymmetricCmSlider(BodyStudioLocalization.T("肩寬位移 (cm)"), workingDraft.main.shoulderWidth, -10f, 10f, 0f,
                        v => MutateDraft("Shoulder Width", d => d.main.shoulderWidth = v));
                    break;

                case BodyStudioRegionId.Chest:
                    if (cachedBoneMap != null && !cachedBoneMap.HasBreastBones)
                    {
                        EditorGUILayout.HelpBox(
                            BodyStudioLocalization.T("此模型未偵測到胸部輔助骨骼（Breast），胸部參數僅於存在相關骨骼時生效。"),
                            MessageType.Info);
                    }
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("胸部大小"), workingDraft.main.breastSize, 0.4f, 2.2f, 1f,
                        v => MutateDraft("Breast Size", d => d.main.breastSize = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("胸部左右大小（寬度）"), workingDraft.main.breastWidthScale, 0.4f, 2.2f, 1f,
                        v => MutateDraft("Breast Width Scale", d => d.main.breastWidthScale = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("胸部上下大小（高度）"), workingDraft.main.breastHeightScale, 0.4f, 2.2f, 1f,
                        v => MutateDraft("Breast Height Scale", d => d.main.breastHeightScale = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("胸部前凸度"), workingDraft.main.breastProjection, 0.4f, 2.2f, 1f,
                        v => MutateDraft("Breast Projection", d => d.main.breastProjection = v));
                    DrawSymmetricCmSlider(BodyStudioLocalization.T("胸部高度 (cm)"), workingDraft.main.breastHeight, -8f, 8f, 0f,
                        v => MutateDraft("Breast Height", d => d.main.breastHeight = v));
                    DrawSymmetricCmSlider(BodyStudioLocalization.T("胸部間距 (cm)"), workingDraft.main.breastSpacing, -6f, 6f, 0f,
                        v => MutateDraft("Breast Spacing", d => d.main.breastSpacing = v));
                    DrawInlineCircumferenceTargetRow(BodyCircumferenceKind.Bust);
                    DrawInlineCircumferenceTargetRow(BodyCircumferenceKind.Underbust);
                    break;

                case BodyStudioRegionId.TorsoWaist:
                    DrawScaleSlider(BodyStudioLocalization.T("腰部寬度"), workingDraft.main.torsoWaistWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Waist Width", d => d.main.torsoWaistWidth = v));
                    DrawScaleSlider(BodyStudioLocalization.T("腰部厚度"), workingDraft.main.torsoWaistDepth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Waist Depth", d => d.main.torsoWaistDepth = v));
                    DrawInlineCircumferenceTargetRow(BodyCircumferenceKind.Waist);
                    DrawUnifiedBodyLengthGroup();
                    break;

                case BodyStudioRegionId.Hips:
                    DrawScaleSlider(BodyStudioLocalization.T("臀部寬度"), workingDraft.main.hipWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Hip Width", d => d.main.hipWidth = v));
                    DrawScaleSlider(BodyStudioLocalization.T("臀部厚度"), workingDraft.main.hipDepth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Hip Depth", d => d.main.hipDepth = v));
                    DrawInlineCircumferenceTargetRow(BodyCircumferenceKind.Hip);
                    break;

                case BodyStudioRegionId.UpperArm:
                    DrawUnifiedArmLengthGroup();
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手臂粗細"), workingDraft.main.armThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Arm Thickness", d => d.main.armThickness = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手臂上下粗細"), workingDraft.main.armThicknessY, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Arm Thickness Y", d => d.main.armThicknessY = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手臂前後粗細"), workingDraft.main.armThicknessZ, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Arm Thickness Z", d => d.main.armThicknessZ = v));
                    break;

                case BodyStudioRegionId.UpperLeg:
                    DrawUnifiedLegLengthGroup();
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("大腿粗細"), workingDraft.main.thighThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Thigh Thickness", d => d.main.thighThickness = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("大腿左右粗細"), workingDraft.fine.thighWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Thigh Width", d => d.fine.thighWidth = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("大腿前後厚度"), workingDraft.fine.thighDepth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Thigh Depth", d => d.fine.thighDepth = v));
                    DrawInlineCircumferenceTargetRow(BodyCircumferenceKind.Thigh);
                    break;

                case BodyStudioRegionId.LowerLeg:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("小腿粗細"), workingDraft.main.calfThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Calf Thickness", d => d.main.calfThickness = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("小腿左右粗細"), workingDraft.main.calfWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Calf Width", d => d.main.calfWidth = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("小腿前後粗細"), workingDraft.main.calfDepth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Calf Depth", d => d.main.calfDepth = v));
                    break;
            }
        }

        private void DrawUnifiedBodyLengthGroup()
        {
            DrawScaleSlider(BodyStudioLocalization.T("身體長度"), workingDraft.main.torsoLength, 0.6f, 1.6f, 1f,
                v => MutateDraft("Body Length", d => d.main.torsoLength = v));
            bool subModified = Mathf.Abs(workingDraft.fine.spineLength - 1f) > 1e-4f
                || Mathf.Abs(workingDraft.fine.chestLength - 1f) > 1e-4f
                || Mathf.Abs(workingDraft.main.neckLength - 1f) > 1e-4f;
            DrawLengthSubgroupToggle(ref expandBodyLengths, BodyStudioLocalization.T("細部軀幹與頸部長度"), subModified, () =>
            {
                DrawScaleSlider(BodyStudioLocalization.T("腰腹長度（下軀幹）"), workingDraft.fine.spineLength, 0.6f, 1.6f, 1f,
                    v => MutateDraft("Spine Length", d => d.fine.spineLength = v));
                DrawScaleSlider(BodyStudioLocalization.T("胸廓長度（上軀幹）"), workingDraft.fine.chestLength, 0.6f, 1.6f, 1f,
                    v => MutateDraft("Chest Length", d => d.fine.chestLength = v));
                DrawScaleSlider(BodyStudioLocalization.T("頸部長度"), workingDraft.main.neckLength, 0.5f, 1.8f, 1f,
                    v => MutateDraft("Neck Length", d => d.main.neckLength = v));
            });
        }

        private void DrawUnifiedArmLengthGroup()
        {
            DrawSymmetricScaleSlider(BodyStudioLocalization.T("手臂長度"), workingDraft.main.armLength, 0.5f, 1.6f, 1f,
                v => MutateDraft("Arm Length", d => d.main.armLength = v));
            bool subModified = workingDraft.fine.upperArmLength.IsModified(1f)
                || workingDraft.fine.lowerArmLength.IsModified(1f);
            DrawLengthSubgroupToggle(ref expandArmLengths, BodyStudioLocalization.T("細部上下臂長度"), subModified, () =>
            {
                DrawSymmetricScaleSlider(BodyStudioLocalization.T("上臂長度"), workingDraft.fine.upperArmLength, 0.5f, 1.6f, 1f,
                    v => MutateDraft("Upper Arm Length", d => d.fine.upperArmLength = v));
                DrawSymmetricScaleSlider(BodyStudioLocalization.T("前臂長度"), workingDraft.fine.lowerArmLength, 0.5f, 1.6f, 1f,
                    v => MutateDraft("Lower Arm Length", d => d.fine.lowerArmLength = v));
            });
        }

        private void DrawUnifiedLegLengthGroup()
        {
            DrawSymmetricScaleSlider(BodyStudioLocalization.T("腿部總長"), workingDraft.main.legLength, 0.5f, 1.6f, 1f,
                v => MutateDraft("Leg Length", d => d.main.legLength = v));
            bool subModified = workingDraft.fine.upperLegLength.IsModified(1f)
                || workingDraft.fine.lowerLegLength.IsModified(1f);
            DrawLengthSubgroupToggle(ref expandLegLengths, BodyStudioLocalization.T("細部大小腿長度"), subModified, () =>
            {
                DrawSymmetricScaleSlider(BodyStudioLocalization.T("大腿長度"), workingDraft.fine.upperLegLength, 0.5f, 1.6f, 1f,
                    v => MutateDraft("Upper Leg Length", d => d.fine.upperLegLength = v));
                DrawSymmetricScaleSlider(BodyStudioLocalization.T("小腿長度"), workingDraft.fine.lowerLegLength, 0.5f, 1.6f, 1f,
                    v => MutateDraft("Lower Leg Length", d => d.fine.lowerLegLength = v));
            });
        }

        private void DrawLengthSubgroupToggle(ref bool expanded, string label, bool subModified, Action drawChildren)
        {
            bool wasExpanded = expanded;
            EditorGUI.indentLevel++;
            string foldLabel = subModified ? label + " *" : label;
            bool nextExpanded = EditorGUILayout.Foldout(wasExpanded, foldLabel, true);
            if (nextExpanded != wasExpanded)
            {
                expanded = nextExpanded;
                Repaint();
            }
            if (wasExpanded)
            {
                EditorGUI.indentLevel++;
                drawChildren?.Invoke();
                EditorGUI.indentLevel--;
            }
            EditorGUI.indentLevel--;
        }

        private void DrawFineRegionBody(BodyStudioRegionId region)
        {
            switch (region)
            {
                case BodyStudioRegionId.Head:
                    DrawScaleSlider(BodyStudioLocalization.T("頭部 X 寬度"), workingDraft.fine.headScaleXYZ.x, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Head Scale X", d => d.fine.headScaleXYZ.x = v));
                    DrawScaleSlider(BodyStudioLocalization.T("頭部 Y 高度"), workingDraft.fine.headScaleXYZ.y, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Head Scale Y", d => d.fine.headScaleXYZ.y = v));
                    DrawScaleSlider(BodyStudioLocalization.T("頭部 Z 深度"), workingDraft.fine.headScaleXYZ.z, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Head Scale Z", d => d.fine.headScaleXYZ.z = v));
                    if (layoutFineHeadNonUniformWarning)
                    {
                        EditorGUILayout.HelpBox(
                            BodyStudioLocalization.T(BodyFineParams.HeadNonUniformWarningKey),
                            MessageType.Warning);
                    }
                    break;

                case BodyStudioRegionId.Neck:
                    DrawCmSlider(BodyStudioLocalization.T("頸部垂直偏移 (cm)"), workingDraft.fine.neckOffsetY, -6f, 6f, 0f,
                        v => MutateDraft("Neck Offset Y", d => d.fine.neckOffsetY = v));
                    DrawCmSlider(BodyStudioLocalization.T("頸部前後偏移 (cm)"), workingDraft.fine.neckOffsetZ, -6f, 6f, 0f,
                        v => MutateDraft("Neck Offset Z", d => d.fine.neckOffsetZ = v));
                    break;

                case BodyStudioRegionId.Shoulders:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("鎖骨長度"), workingDraft.fine.collarboneLength, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Collarbone Length", d => d.fine.collarboneLength = v));
                    DrawSymmetricCmSlider(BodyStudioLocalization.T("肩膀高度 (cm)"), workingDraft.fine.shoulderHeight, -8f, 8f, 0f,
                        v => MutateDraft("Shoulder Height", d => d.fine.shoulderHeight = v));
                    DrawSymmetricCmSlider(BodyStudioLocalization.T("肩膀前後姿態 (cm)"), workingDraft.fine.shoulderPosture, -8f, 8f, 0f,
                        v => MutateDraft("Shoulder Posture", d => d.fine.shoulderPosture = v));
                    break;

                case BodyStudioRegionId.TorsoWaist:
                    DrawScaleSlider(BodyStudioLocalization.T("腰腹長度（下軀幹）"), workingDraft.fine.spineLength, 0.6f, 1.6f, 1f,
                        v => MutateDraft("Spine Length", d => d.fine.spineLength = v));
                    DrawScaleSlider(BodyStudioLocalization.T("胸廓長度（上軀幹）"), workingDraft.fine.chestLength, 0.6f, 1.6f, 1f,
                        v => MutateDraft("Chest Length", d => d.fine.chestLength = v));
                    DrawCmSlider(BodyStudioLocalization.T("軀幹姿態前後 (cm)"), workingDraft.fine.torsoPostureZ, -8f, 8f, 0f,
                        v => MutateDraft("Torso Posture Z", d => d.fine.torsoPostureZ = v));
                    break;

                case BodyStudioRegionId.Hips:
                    if (cachedBoneMap != null && cachedBoneMap.HasHipAuxBones)
                    {
                        DrawSymmetricScaleSlider(BodyStudioLocalization.T("臀肉整體大小"), workingDraft.fine.hipMeatSize, 0.4f, 2.2f, 1f,
                            v => MutateDraft("Hip Meat Size", d => d.fine.hipMeatSize = v));
                        DrawSymmetricScaleSlider(BodyStudioLocalization.T("臀肉寬度"), workingDraft.fine.hipMeatWidth, 0.4f, 2.2f, 1f,
                            v => MutateDraft("Hip Meat Width", d => d.fine.hipMeatWidth = v));
                        DrawSymmetricScaleSlider(BodyStudioLocalization.T("臀肉厚度"), workingDraft.fine.hipMeatDepth, 0.4f, 2.2f, 1f,
                            v => MutateDraft("Hip Meat Depth", d => d.fine.hipMeatDepth = v));
                        DrawSymmetricCmSlider(BodyStudioLocalization.T("臀肉高度 (cm)"), workingDraft.fine.hipMeatHeight, -6f, 6f, 0f,
                            v => MutateDraft("Hip Meat Height", d => d.fine.hipMeatHeight = v));
                    }
                    else
                    {
                        EditorGUILayout.HelpBox(
                            BodyStudioLocalization.T("未偵測到臀肉輔助骨骼，骨盆微調於此模型僅套用主部位臀部比例。"),
                            MessageType.Info);
                    }
                    break;

                case BodyStudioRegionId.UpperArm:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("上臂長度"), workingDraft.fine.upperArmLength, 0.5f, 1.6f, 1f,
                        v => MutateDraft("Upper Arm Length", d => d.fine.upperArmLength = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("上臂粗細"), workingDraft.fine.upperArmThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Upper Arm Thickness", d => d.fine.upperArmThickness = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("上臂上下粗細"), workingDraft.fine.upperArmThicknessY, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Upper Arm Thickness Y", d => d.fine.upperArmThicknessY = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("上臂前後粗細"), workingDraft.fine.upperArmThicknessZ, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Upper Arm Thickness Z", d => d.fine.upperArmThicknessZ = v));
                    break;

                case BodyStudioRegionId.LowerArm:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("前臂長度"), workingDraft.fine.lowerArmLength, 0.5f, 1.6f, 1f,
                        v => MutateDraft("Lower Arm Length", d => d.fine.lowerArmLength = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("前臂粗細"), workingDraft.fine.lowerArmThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Lower Arm Thickness", d => d.fine.lowerArmThickness = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("前臂上下粗細"), workingDraft.fine.lowerArmThicknessY, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Lower Arm Thickness Y", d => d.fine.lowerArmThicknessY = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("前臂前後粗細"), workingDraft.fine.lowerArmThicknessZ, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Lower Arm Thickness Z", d => d.fine.lowerArmThicknessZ = v));
                    break;

                case BodyStudioRegionId.Hand:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手掌大小"), workingDraft.fine.handSize, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Hand Size", d => d.fine.handSize = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手指長度"), workingDraft.fine.fingerLength, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Finger Length", d => d.fine.fingerLength = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手指粗細"), workingDraft.fine.fingerThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Finger Thickness", d => d.fine.fingerThickness = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手指上下粗細"), workingDraft.fine.fingerThicknessY, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Finger Thickness Y", d => d.fine.fingerThicknessY = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("手指前後粗細"), workingDraft.fine.fingerThicknessZ, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Finger Thickness Z", d => d.fine.fingerThicknessZ = v));
                    break;

                case BodyStudioRegionId.UpperLeg:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("大腿長度"), workingDraft.fine.upperLegLength, 0.5f, 1.6f, 1f,
                        v => MutateDraft("Upper Leg Length", d => d.fine.upperLegLength = v));
                    DrawSymmetricCmSlider(BodyStudioLocalization.T("大腿內側間距 (cm)"), workingDraft.fine.thighGap, -6f, 8f, 0f,
                        v => MutateDraft("Thigh Gap", d => d.fine.thighGap = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("大腿左右粗細"), workingDraft.fine.thighWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Thigh Width", d => d.fine.thighWidth = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("大腿前後厚度"), workingDraft.fine.thighDepth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Thigh Depth", d => d.fine.thighDepth = v));
                    DrawInlineCircumferenceTargetRow(BodyCircumferenceKind.Thigh);
                    break;

                case BodyStudioRegionId.LowerLeg:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("小腿長度"), workingDraft.fine.lowerLegLength, 0.5f, 1.6f, 1f,
                        v => MutateDraft("Lower Leg Length", d => d.fine.lowerLegLength = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("小腿／大腿比例"), workingDraft.fine.calfLengthRatio, 0.6f, 1.5f, 1f,
                        v => MutateDraft("Calf Length Ratio", d => d.fine.calfLengthRatio = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("腳踝粗細"), workingDraft.fine.ankleThickness, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Ankle Thickness", d => d.fine.ankleThickness = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("腳踝左右粗細"), workingDraft.fine.ankleWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Ankle Width", d => d.fine.ankleWidth = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("腳踝前後粗細"), workingDraft.fine.ankleDepth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Ankle Depth", d => d.fine.ankleDepth = v));
                    break;

                case BodyStudioRegionId.Foot:
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("腳掌整體大小"), workingDraft.fine.footSize, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Foot Size", d => d.fine.footSize = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("腳掌左右寬度"), workingDraft.fine.footWidth, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Foot Width", d => d.fine.footWidth = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("腳掌上下厚度"), workingDraft.fine.footHeight, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Foot Height", d => d.fine.footHeight = v));
                    DrawSymmetricScaleSlider(BodyStudioLocalization.T("腳掌長度"), workingDraft.fine.footLength, 0.5f, 1.8f, 1f,
                        v => MutateDraft("Foot Length", d => d.fine.footLength = v));
                    break;
            }
        }

        //------------------------------------------------------------------------------------------
        // Slider Helpers

        private void DrawScaleSlider(string label, float value, float min, float max, float defaultVal, Action<float> setter)
        {
            DrawRawSlider(label, value, min, max, defaultVal, setter);
        }

        private void DrawCmSlider(string label, float metersValue, float minCm, float maxCm, float defaultCm, Action<float> meterSetter)
        {
            DrawRawSlider(label, metersValue * 100f, minCm, maxCm, defaultCm, cm => meterSetter(cm * 0.01f));
        }

        private void DrawRawSlider(string label, float value, float min, float max, float defaultVal, Action<float> setter)
        {
            bool modified = Mathf.Abs(value - defaultVal) > 1e-4f;
            Rect rowRect = EditorGUILayout.BeginHorizontal();

            EditorGUI.BeginChangeCheck();
            float next = EditorGUILayout.Slider(label, value, min, max);
            if (EditorGUI.EndChangeCheck())
            {
                setter(Mathf.Clamp(next, min, max));
            }

            using (new EditorGUI.DisabledScope(!modified))
            {
                if (GUILayout.Button(new GUIContent("↺", BodyStudioLocalization.T("重設為預設值")), resetButtonStyle, GUILayout.Width(20f), GUILayout.Height(18f)))
                {
                    setter(defaultVal);
                }
            }

            EditorGUILayout.EndHorizontal();

            Event e = Event.current;
            if (e.type == EventType.ContextClick && rowRect.Contains(e.mousePosition))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent(BodyStudioLocalization.T("重設為預設值")), false, () => setter(defaultVal));
                menu.ShowAsContext();
                e.Use();
            }
        }

        private void DrawSymmetricScaleSlider(string label, SymmetricFloat sym, float min, float max, float defaultVal, Action<SymmetricFloat> setter)
        {
            DrawSymmetricRawSlider(label, sym, min, max, defaultVal, 1f, setter);
        }

        private void DrawSymmetricCmSlider(string label, SymmetricFloat sym, float minCm, float maxCm, float defaultCm, Action<SymmetricFloat> setter)
        {
            DrawSymmetricRawSlider(label, sym, minCm, maxCm, defaultCm, 100f, setter);
        }

        private void DrawSymmetricRawSlider(
            string label,
            SymmetricFloat sym,
            float minDisplay,
            float maxDisplay,
            float defaultDisplay,
            float toDisplayScale,
            Action<SymmetricFloat> setter)
        {
            float toStorageScale = 1f / toDisplayScale;
            float defaultStored = defaultDisplay * toStorageScale;
            bool modified = sym.IsModified(defaultStored);

            if (sym.syncLR)
            {
                Rect rowRect = EditorGUILayout.BeginHorizontal();

                EditorGUI.BeginChangeCheck();
                float next = EditorGUILayout.Slider(label, sym.EffectiveLeft * toDisplayScale, minDisplay, maxDisplay);
                if (EditorGUI.EndChangeCheck())
                {
                    SymmetricFloat updated = sym;
                    updated.SetBoth(Mathf.Clamp(next, minDisplay, maxDisplay) * toStorageScale);
                    setter(updated);
                }

                bool nextSync = GUILayout.Toggle(sym.syncLR, new GUIContent("L/R", BodyStudioLocalization.T("左右同步 (L/R)")), EditorStyles.miniButton, GUILayout.Width(36f), GUILayout.Height(18f));
                if (nextSync != sym.syncLR)
                {
                    SymmetricFloat updated = sym;
                    updated.syncLR = nextSync;
                    if (!nextSync) updated.right = updated.left;
                    setter(updated);
                }

                using (new EditorGUI.DisabledScope(!modified))
                {
                    if (GUILayout.Button(new GUIContent("↺", BodyStudioLocalization.T("重設為預設值")), resetButtonStyle, GUILayout.Width(20f), GUILayout.Height(18f)))
                    {
                        SymmetricFloat updated = sym;
                        updated.SetBoth(defaultStored);
                        setter(updated);
                    }
                }

                EditorGUILayout.EndHorizontal();

                Event e = Event.current;
                if (e.type == EventType.ContextClick && rowRect.Contains(e.mousePosition))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent(BodyStudioLocalization.T("重設為預設值")), false, () =>
                    {
                        SymmetricFloat updated = sym;
                        updated.SetBoth(defaultStored);
                        setter(updated);
                    });
                    menu.ShowAsContext();
                    e.Use();
                }
            }
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    bool nextSync = GUILayout.Toggle(sym.syncLR, new GUIContent("L/R", BodyStudioLocalization.T("左右同步 (L/R)")), EditorStyles.miniButton, GUILayout.Width(36f), GUILayout.Height(18f));
                    if (nextSync != sym.syncLR)
                    {
                        SymmetricFloat updated = sym;
                        updated.syncLR = nextSync;
                        if (nextSync) updated.right = updated.left;
                        setter(updated);
                    }

                    using (new EditorGUI.DisabledScope(!modified))
                    {
                        if (GUILayout.Button(new GUIContent("↺", BodyStudioLocalization.T("重設為預設值")), resetButtonStyle, GUILayout.Width(20f), GUILayout.Height(18f)))
                        {
                            SymmetricFloat updated = sym;
                            updated.SetBoth(defaultStored);
                            setter(updated);
                        }
                    }
                }

                using (new EditorGUI.IndentLevelScope())
                {
                    DrawRawSlider(BodyStudioLocalization.T("左 (L)"), sym.left * toDisplayScale, minDisplay, maxDisplay, defaultDisplay, v =>
                    {
                        SymmetricFloat updated = sym;
                        updated.left = v * toStorageScale;
                        setter(updated);
                    });
                    DrawRawSlider(BodyStudioLocalization.T("右 (R)"), sym.right * toDisplayScale, minDisplay, maxDisplay, defaultDisplay, v =>
                    {
                        SymmetricFloat updated = sym;
                        updated.right = v * toStorageScale;
                        setter(updated);
                    });
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Collapsible Tool Panels (edit workingDraft cleanly)

        private void DrawClothAntiClippingPanel()
        {
            bool wasOpen = showClothPanel;
            bool nextOpen = MacaronGUI.ParentFoldout(BodyStudioLocalization.T("衣服防穿模設定"), wasOpen);
            if (nextOpen != wasOpen)
            {
                showClothPanel = nextOpen;
                Repaint();
            }
            if (!wasOpen) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                BodyClothSettings cloth = workingDraft.cloth;

                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("啟用衣服防穿模求解器"), cloth.enabled);
                if (EditorGUI.EndChangeCheck())
                {
                    MutateDraft("Toggle Cloth Solver", d => d.cloth.enabled = enabled);
                }

                using (new EditorGUI.DisabledScope(!cloth.enabled))
                {
                    DrawRawSlider(BodyStudioLocalization.T("最小安全間距 (mm)"), cloth.epsilonMin * 1000f, 0f, 20f, 1.5f,
                        mm => MutateDraft("Cloth Epsilon Min", d => d.cloth.epsilonMin = mm * 0.001f));
                    DrawRawSlider(BodyStudioLocalization.T("追蹤上限距離 (mm)"), cloth.dCap * 1000f, 1f, 100f, 25f,
                        mm => MutateDraft("Cloth Capture Cap", d => d.cloth.dCap = mm * 0.001f));
                    DrawRawSlider(BodyStudioLocalization.T("平滑彈性 (Laplacian)"), cloth.laplacianStiffness, 0.01f, 5f, 0.35f,
                        v => MutateDraft("Cloth Stiffness", d => d.cloth.laplacianStiffness = v));
                    DrawRawSlider(BodyStudioLocalization.T("接觸貼合權重"), cloth.contactWeight, 0.5f, 100f, 10f,
                        v => MutateDraft("Cloth Contact Weight", d => d.cloth.contactWeight = v));
                    DrawRawSlider(BodyStudioLocalization.T("摺痕保護角度下限 (°)"), cloth.creaseMinDeg, 0f, 89f, 20f,
                        v => MutateDraft("Cloth Crease Min", d => d.cloth.creaseMinDeg = v));
                    DrawRawSlider(BodyStudioLocalization.T("摺痕保護角度上限 (°)"), cloth.creaseMaxDeg, 1f, 90f, 40f,
                        v => MutateDraft("Cloth Crease Max", d => d.cloth.creaseMaxDeg = v));
                    DrawRawSlider(BodyStudioLocalization.T("最大邊長拉伸比"), cloth.maxEdgeStrain, 1.05f, 2.5f, 1.35f,
                        v => MutateDraft("Cloth Max Strain", d => d.cloth.maxEdgeStrain = v));

                    EditorGUI.BeginChangeCheck();
                    bool multiLayer = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("多層衣物由內而外求解"), cloth.multiLayerOrdering);
                    bool autoRigid = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("自動偵測剛體配件島 (鈕扣/扣環)"), cloth.autoDetectRigidIslands);
                    bool keepShapes = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("保留啟用中 BlendShape 形變"), cloth.respectActiveBlendShapes);
                    if (EditorGUI.EndChangeCheck())
                    {
                        MutateDraft("Edit Cloth Options", d =>
                        {
                            d.cloth.multiLayerOrdering = multiLayer;
                            d.cloth.autoDetectRigidIslands = autoRigid;
                            d.cloth.respectActiveBlendShapes = keepShapes;
                        });
                    }

                    GUILayout.Space(4f);
                    DrawDetectedClothingList();
                    GUILayout.Space(4f);
                    DrawRigidLocksList();
                }
            }
        }

        private void SwitchToMainTab()
        {
            activeTab = BodyStudioTab.Main;
            selectedRegion = BodyStudioSilhouetteView.NormalizeRegionForTab(selectedRegion, activeTab);
        }

        private void DrawDetectedClothingList()
        {
            // Kept for the whole pass: an edit below drops cachedClothing.
            List<BodyClothingTarget> targets = cachedClothing?.ClothingTargets;
            int count = targets != null ? targets.Count : 0;
            int bodyCount = cachedClothing != null ? cachedClothing.BodyRenderers.Count : 0;

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(BodyStudioLocalization.F("偵測到的衣物網格 ({0})", count), EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label(BodyStudioLocalization.F("身體參考網格 ({0})", bodyCount), EditorStyles.miniLabel);
                if (GUILayout.Button(BodyStudioLocalization.T("重新偵測衣物"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("重新偵測衣物"), EditorStyles.miniButton, 96f)))
                {
                    cachesDirty = true;
                    RefreshCachesNow();
                }
            }

            if (count == 0)
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("未偵測到衣服 SkinnedMeshRenderer。"), EditorStyles.wordWrappedMiniLabel);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                BodyClothingTarget item = targets[i];
                if (item == null || item.Renderer == null) continue;

                bool included = !workingDraft.cloth.IsRendererExcluded(item.Renderer);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    bool nextInc = EditorGUILayout.Toggle(included, GUILayout.Width(18f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Renderer targetR = item.Renderer;
                        MutateDraft("Toggle Clothing Renderer", d =>
                        {
                            if (nextInc) d.cloth.excludedRenderers.Remove(targetR);
                            else if (!d.cloth.excludedRenderers.Contains(targetR)) d.cloth.excludedRenderers.Add(targetR);
                        });
                    }

                    using (new EditorGUI.DisabledScope(true))
                    {
                        EditorGUILayout.ObjectField(item.Renderer, typeof(Renderer), true);
                    }

                    string badge = item.IsDirectBoneParented
                        ? BodyStudioLocalization.T("直接掛在骨骼上")
                        : BodyStudioLocalization.F("{0} 頂點", item.VertexCount);
                    EditorGUILayout.LabelField(badge, EditorStyles.miniLabel, GUILayout.Width(94f));
                }
            }
        }

        private void DrawRigidLocksList()
        {
            List<RigidSubMeshLock> locks = workingDraft.cloth.rigidSubMeshLocks;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(BodyStudioLocalization.T("手動剛體 SubMesh / 材質鎖定"), EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(BodyStudioLocalization.T("＋ 新增剛體鎖定"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("＋ 新增剛體鎖定"), EditorStyles.miniButton, 116f)))
                {
                    MutateDraft("Add Rigid Lock", d => d.cloth.rigidSubMeshLocks.Add(new RigidSubMeshLock { isRigid = true }));
                }
            }

            for (int i = 0; i < locks.Count; i++)
            {
                RigidSubMeshLock entry = locks[i];
                if (entry == null) continue;

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        bool rigid = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("鎖定為剛體"), entry.isRigid, GUILayout.Width(96f));
                        Renderer rend = (Renderer)EditorGUILayout.ObjectField(entry.renderer, typeof(Renderer), true);
                        if (EditorGUI.EndChangeCheck())
                        {
                            int idx = i;
                            MutateDraft("Edit Rigid Lock", d =>
                            {
                                d.cloth.rigidSubMeshLocks[idx].isRigid = rigid;
                                d.cloth.rigidSubMeshLocks[idx].renderer = rend;
                            });
                        }

                        if (GUILayout.Button(BodyStudioLocalization.T("移除"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("移除"), EditorStyles.miniButton, 52f)))
                        {
                            int idx = i;
                            MutateDraft("Remove Rigid Lock", d => d.cloth.rigidSubMeshLocks.RemoveAt(idx));
                            break;
                        }
                    }

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        int subCount = entry.renderer != null ? entry.renderer.sharedMaterials.Length : 0;
                        var subLabels = new string[subCount + 1];
                        subLabels[0] = BodyStudioLocalization.T("全部 SubMesh");
                        for (int sIdx = 0; sIdx < subCount; sIdx++)
                        {
                            Material sm = entry.renderer.sharedMaterials[sIdx];
                            subLabels[sIdx + 1] = BodyStudioLocalization.F("SubMesh {0}", sIdx) + (sm != null ? " (" + sm.name + ")" : "");
                        }

                        int currentPopup = entry.subMeshIndex < 0 ? 0 : Mathf.Clamp(entry.subMeshIndex + 1, 0, subCount);
                        EditorGUI.BeginChangeCheck();
                        int nextPopup = EditorGUILayout.Popup(currentPopup, subLabels);
                        Material mat = (Material)EditorGUILayout.ObjectField(entry.material, typeof(Material), false);
                        if (EditorGUI.EndChangeCheck())
                        {
                            int idx = i;
                            MutateDraft("Edit Rigid Lock SubMesh", d =>
                            {
                                d.cloth.rigidSubMeshLocks[idx].subMeshIndex = nextPopup - 1;
                                d.cloth.rigidSubMeshLocks[idx].material = mat;
                            });
                        }
                    }
                }
            }
        }

        private void DrawHeatmapPreviewPanel()
        {
            bool wasOpen = showHeatmapPanel;
            bool nextOpen = MacaronGUI.ParentFoldout(BodyStudioLocalization.T("防穿模熱力圖預覽"), wasOpen);
            if (nextOpen != wasOpen)
            {
                showHeatmapPanel = nextOpen;
                Repaint();
            }
            if (!wasOpen) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(
                        "• " + BodyStudioLocalization.T("即時預覽估算（GPU Jacobi）"),
                        EditorStyles.miniBoldLabel);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(BodyStudioLocalization.T("重設熱力圖門檻"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("重設熱力圖門檻"), EditorStyles.miniButton, 124f)))
                    {
                        BodyStudioPreviewGPU.ResetHeatmapThresholds();
                    }
                }

                EditorGUILayout.LabelField(
                    BodyStudioLocalization.T("此熱力圖為 Scene View 即時預覽估算（GPU Jacobi 4 次平滑）；實際建置套用時將執行高精度 CPU Active-Set PCG 求解器。"),
                    EditorStyles.wordWrappedMiniLabel);

                GUILayout.Space(2f);

                string[] modeLabels =
                {
                    BodyStudioLocalization.T("熱力圖：關閉"),
                    BodyStudioLocalization.T("穿模間距 (Clearance)"),
                    BodyStudioLocalization.T("邊長拉伸 (Strain)"),
                    BodyStudioLocalization.T("綜合檢視 (Combined)"),
                };
                EditorGUI.BeginChangeCheck();
                int nextModeIdx = EditorGUILayout.Popup(
                    BodyStudioLocalization.T("熱力圖模式"),
                    (int)BodyStudioPreviewGPU.CurrentHeatmapMode,
                    modeLabels);
                if (EditorGUI.EndChangeCheck())
                {
                    BodyStudioPreviewGPU.SetHeatmapMode((BodyStudioPreviewGPU.HeatmapMode)nextModeIdx);
                }

                EditorGUILayout.LabelField(
                    BodyStudioLocalization.T("紅／洋紅：穿模重疊 · 琥珀黃：貼近接觸 · 青／橘紅：網格拉伸"),
                    EditorStyles.wordWrappedMiniLabel);

                if (layoutHeatmapMode == BodyStudioPreviewGPU.HeatmapMode.Off)
                    return;

                GUILayout.Space(3f);

                if (!layoutLivePreviewEnabled)
                {
                    EditorGUILayout.HelpBox(
                        BodyStudioLocalization.T("請先開啟上方「即時預覽」以於 Scene View 檢視衣服熱力圖。"),
                        MessageType.Info);
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(
                        BodyStudioLocalization.T("即時預覽估算（GPU Jacobi · 全域預覽統計）"),
                        EditorStyles.miniBoldLabel);
                    if (layoutHeatmapStats.EvaluatedRendererCount > 0 && layoutHeatmapStats.EvaluatedVertexCount > 0)
                    {
                        EditorGUILayout.LabelField(
                            BodyStudioLocalization.F(
                                "評估網格：{0} 件（{1} 頂點）· 穿模：{2} 頂點 · 貼近：{3} 頂點（最小間距 {4:0.0} mm）",
                                layoutHeatmapStats.EvaluatedRendererCount,
                                layoutHeatmapStats.EvaluatedVertexCount,
                                layoutHeatmapStats.PenetrationVertexCount,
                                layoutHeatmapStats.NearContactVertexCount,
                                layoutHeatmapStats.MinSignedClearanceMeters * 1000f),
                            EditorStyles.wordWrappedMiniLabel);
                        string fallbackSuffix = layoutHeatmapStats.UsedCpuFallback
                            ? BodyStudioLocalization.T("（CPU 備援模式）")
                            : string.Empty;
                        EditorGUILayout.LabelField(
                            BodyStudioLocalization.F(
                                "高拉伸頂點：{0} · 最大邊長應變：{1:0.0}%{2}",
                                layoutHeatmapStats.HighStrainVertexCount,
                                layoutHeatmapStats.MaxEdgeStrain * 100f,
                                fallbackSuffix),
                            EditorStyles.wordWrappedMiniLabel);
                    }
                    else
                    {
                        EditorGUILayout.LabelField(
                            BodyStudioLocalization.T("等待衣物網格預覽評估中（請確認場景中具有衣物網格且 Scene View 已更新）…"),
                            EditorStyles.wordWrappedMiniLabel);
                    }
                }

                GUILayout.Space(2f);

                bool showClearanceControls = layoutHeatmapMode == BodyStudioPreviewGPU.HeatmapMode.Clearance
                    || layoutHeatmapMode == BodyStudioPreviewGPU.HeatmapMode.Combined;
                bool showStrainControls = layoutHeatmapMode == BodyStudioPreviewGPU.HeatmapMode.Strain
                    || layoutHeatmapMode == BodyStudioPreviewGPU.HeatmapMode.Combined;

                using (new EditorGUI.DisabledScope(!showClearanceControls))
                {
                    float nearMm = BodyStudioPreviewGPU.HeatmapNearContactMeters * 1000f;
                    EditorGUI.BeginChangeCheck();
                    float nextNearMm = EditorGUILayout.Slider(
                        BodyStudioLocalization.T("貼近接觸門檻 (mm)"),
                        nearMm,
                        0.2f,
                        20f);
                    if (EditorGUI.EndChangeCheck())
                        BodyStudioPreviewGPU.HeatmapNearContactMeters = nextNearMm * 0.001f;

                    float safeMm = BodyStudioPreviewGPU.HeatmapSafeClearanceMeters * 1000f;
                    EditorGUI.BeginChangeCheck();
                    float nextSafeMm = EditorGUILayout.Slider(
                        BodyStudioLocalization.T("間距顯示上限 (mm)"),
                        safeMm,
                        1.0f,
                        50f);
                    if (EditorGUI.EndChangeCheck())
                        BodyStudioPreviewGPU.HeatmapSafeClearanceMeters = nextSafeMm * 0.001f;

                    float maxPenMm = BodyStudioPreviewGPU.HeatmapMaxPenetrationMeters * 1000f;
                    EditorGUI.BeginChangeCheck();
                    float nextMaxPenMm = EditorGUILayout.Slider(
                        BodyStudioLocalization.T("穿模深度飽和值 (mm)"),
                        maxPenMm,
                        0.5f,
                        30f);
                    if (EditorGUI.EndChangeCheck())
                        BodyStudioPreviewGPU.HeatmapMaxPenetrationMeters = nextMaxPenMm * 0.001f;

                    EditorGUI.BeginChangeCheck();
                    bool nextBias = EditorGUILayout.ToggleLeft(
                        BodyStudioLocalization.T("穿模區域透視浮出 (Depth Bias)"),
                        BodyStudioPreviewGPU.HeatmapDepthBiasEnabled);
                    if (EditorGUI.EndChangeCheck())
                        BodyStudioPreviewGPU.HeatmapDepthBiasEnabled = nextBias;
                }

                using (new EditorGUI.DisabledScope(!showStrainControls))
                {
                    float warnPct = BodyStudioPreviewGPU.HeatmapStrainWarnThreshold * 100f;
                    EditorGUI.BeginChangeCheck();
                    float nextWarnPct = EditorGUILayout.Slider(
                        BodyStudioLocalization.T("拉伸警戒門檻 (%)"),
                        warnPct,
                        1f,
                        100f);
                    if (EditorGUI.EndChangeCheck())
                        BodyStudioPreviewGPU.HeatmapStrainWarnThreshold = nextWarnPct * 0.01f;

                    float critPct = BodyStudioPreviewGPU.HeatmapStrainCritThreshold * 100f;
                    EditorGUI.BeginChangeCheck();
                    float nextCritPct = EditorGUILayout.Slider(
                        BodyStudioLocalization.T("拉伸危險門檻 (%)"),
                        critPct,
                        5f,
                        150f);
                    if (EditorGUI.EndChangeCheck())
                        BodyStudioPreviewGPU.HeatmapStrainCritThreshold = nextCritPct * 0.01f;
                }
            }
        }

        private void DrawInGameTogglePanel()
        {
            bool wasOpen = showTogglePanel;
            bool nextOpen = MacaronGUI.ParentFoldout(BodyStudioLocalization.T("遊戲內一鍵切換體型（選配）"), wasOpen);
            if (nextOpen != wasOpen)
            {
                showTogglePanel = nextOpen;
                Repaint();
            }
            if (!wasOpen) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                BodyToggleSettings toggle = workingDraft.toggle;
                bool wasToggleEnabled = toggle.enabled;
                BodyToggleMode wasToggleMode = toggle.mode;

                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.ToggleLeft(
                    BodyStudioLocalization.T("啟用遊戲內體型切換（預設關閉，關閉時 0 synced bits）"),
                    wasToggleEnabled);
                if (EditorGUI.EndChangeCheck())
                {
                    MutateDraft("Toggle In-Game Body Switch", d => d.toggle.enabled = enabled);
                    if (workingDraft.protection != null && workingDraft.protection.enableObliqueBoneScale)
                    {
                        BodyStudioBoneResolver.InvalidateCache(avatar);
                        BodyStudioCircumference.InvalidateCache(avatar);
                        BodyStudioPreviewState.NotifyTopologyChanged();
                        RecomputeMetricsNow(forceCircumferences: true);
                    }
                }

                EditorGUILayout.HelpBox(
                    BodyStudioLocalization.T("平台限制說明：VRChat 建置後，ViewPosition（視角高度）與 MA Floor Adjuster 會固定在預設建置體型；PhysBone 半徑於遊戲內亦不會隨體型動畫動態縮放。"),
                    MessageType.Info);

                EditorGUILayout.HelpBox(
                    BodyStudioLocalization.T("重要提醒：遊戲內切換模式不支援動態更改非 Hips 骨骼長度（腿長／手長／軀幹長），VRChat 會以原始骨長覆寫 m_LocalPosition 並可能造成膝蓋／手肘折疊破圖。建議改用靜態模式，或僅切換粗細／胸／臀／整體身高。"),
                    MessageType.Warning);

                if (!BodyStudioMenuIntegrator.IsModularAvatarAvailable)
                {
                    EditorGUILayout.HelpBox(
                        BodyStudioLocalization.T("未安裝 Modular Avatar：建置時無法自動產生遊戲內選單與參數。"),
                        MessageType.Warning);
                }

                if (!wasToggleEnabled)
                {
                    if (HasLockedToggleObjects(cachedStudio))
                    {
                        EditorGUILayout.HelpBox(
                            BodyStudioLocalization.T("此物件屬於 Prefab 內部結構，部分選單子物件或元件無法在場景直接移除，請開啟 Prefab Stage 操作。"),
                            MessageType.Warning);
                    }
                    return;
                }

                EditorGUI.BeginChangeCheck();
                string[] modeLabels =
                {
                    BodyStudioLocalization.T("二元切換（預設體型 ⇄ 自訂體型）"),
                    BodyStudioLocalization.T("多段預設切換（最多 8 組）"),
                };
                BodyToggleMode mode = (BodyToggleMode)EditorGUILayout.Popup(
                    BodyStudioLocalization.T("切換模式"),
                    (int)wasToggleMode,
                    modeLabels);
                string menuName = EditorGUILayout.TextField(BodyStudioLocalization.T("選單顯示名稱"), toggle.menuDisplayName);
                string prefix = EditorGUILayout.TextField(BodyStudioLocalization.T("參數前綴"), toggle.parameterPrefix);
                bool saved = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("跨世界保留參數 (Saved)"), toggle.saved);
                if (EditorGUI.EndChangeCheck())
                {
                    MutateDraft("Edit In-Game Toggle Settings", d =>
                    {
                        d.toggle.mode = mode;
                        d.toggle.menuDisplayName = menuName;
                        d.toggle.parameterPrefix = prefix;
                        d.toggle.saved = saved;
                    });
                }

                if (wasToggleMode == BodyToggleMode.Binary)
                {
                    EditorGUI.BeginChangeCheck();
                    bool defCustom = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("進入遊戲時預設套用自訂體型"), toggle.defaultToCustom);
                    if (EditorGUI.EndChangeCheck())
                    {
                        MutateDraft("Toggle Default Custom", d => d.toggle.defaultToCustom = defCustom);
                    }
                }
                else
                {
                    DrawMultiPresetManager(toggle);
                }

                if (HasLockedToggleObjects(cachedStudio))
                {
                    EditorGUILayout.HelpBox(
                        BodyStudioLocalization.T("此物件屬於 Prefab 內部結構，部分選單子物件或元件無法在場景直接移除，請開啟 Prefab Stage 操作。"),
                        MessageType.Warning);
                }
            }
        }

        private void DrawMultiPresetManager(BodyToggleSettings toggle)
        {
            if (toggle.presets.Count > 0)
            {
                var names = new string[toggle.presets.Count];
                for (int i = 0; i < toggle.presets.Count; i++)
                    names[i] = i + ": " + (string.IsNullOrEmpty(toggle.presets[i].name) ? "Preset" : toggle.presets[i].name);

                EditorGUI.BeginChangeCheck();
                int defIdx = EditorGUILayout.Popup(BodyStudioLocalization.T("進入遊戲時預設索引"), toggle.defaultPresetIndex, names);
                if (EditorGUI.EndChangeCheck())
                {
                    MutateDraft("Set Default Preset Index", d => d.toggle.defaultPresetIndex = defIdx);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(toggle.presets.Count >= BodyToggleSettings.MaxPresets))
                {
                    if (GUILayout.Button(BodyStudioLocalization.T("儲存目前比例為新預設"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("儲存目前比例為新預設"), EditorStyles.miniButton, 170f)))
                    {
                        MutateDraft("Add Toggle Preset", d =>
                        {
                            d.toggle.presets.Add(new BodyTogglePresetEntry
                            {
                                name = "Preset " + (d.toggle.presets.Count + 1),
                                main = d.main,
                                fine = d.fine,
                            });
                        });
                    }
                }
            }

            for (int i = 0; i < toggle.presets.Count; i++)
            {
                BodyTogglePresetEntry entry = toggle.presets[i];
                if (entry == null) continue;
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUI.BeginChangeCheck();
                    string nextName = EditorGUILayout.TextField(entry.name, GUILayout.MinWidth(90f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        int idx = i;
                        MutateDraft("Rename Toggle Preset", d => d.toggle.presets[idx].name = nextName);
                    }

                    if (GUILayout.Button(BodyStudioLocalization.T("預覽套用"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("預覽套用"), EditorStyles.miniButton, 64f)))
                    {
                        BodyTogglePresetEntry snap = entry.Clone();
                        MutateDraft("Preview Toggle Preset", d =>
                        {
                            d.main = snap.main;
                            d.fine = snap.fine;
                            d.activePresetName = snap.name;
                        });
                    }

                    if (GUILayout.Button(BodyStudioLocalization.T("更新為目前比例"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("更新為目前比例"), EditorStyles.miniButton, 96f)))
                    {
                        int idx = i;
                        MutateDraft("Overwrite Toggle Preset", d =>
                        {
                            d.toggle.presets[idx].main = d.main;
                            d.toggle.presets[idx].fine = d.fine;
                        });
                    }

                    if (GUILayout.Button(BodyStudioLocalization.T("刪除"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("刪除"), EditorStyles.miniButton, 48f)))
                    {
                        int idx = i;
                        MutateDraft("Delete Toggle Preset", d =>
                        {
                            d.toggle.presets.RemoveAt(idx);
                            if (idx < d.toggle.defaultPresetIndex) d.toggle.defaultPresetIndex--;
                        });
                        break;
                    }
                }
            }
        }

        private void DrawPosePreviewBar()
        {
            if (!IsSceneObject(avatar)) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(BodyStudioLocalization.T("動作預覽"), EditorStyles.miniBoldLabel, MacaronGUI.FitWidth(BodyStudioLocalization.T("動作預覽"), EditorStyles.miniBoldLabel, 62f));
                    BodyStudioPoseKind cur = BodyStudioPosePreview.ActiveKind;

                    GUI.backgroundColor = cur == BodyStudioPoseKind.Rest ? new Color(0.65f, 0.90f, 1f) : Color.white;
                    if (GUILayout.Button(BodyStudioLocalization.T("T/A 原始"), EditorStyles.miniButton, GUILayout.MinWidth(58f)))
                    {
                        BodyStudioPosePreview.Stop();
                        previewView?.InvalidateRender();
                        Repaint();
                    }

                    if (BodyStudioPosePreview.HasBuiltInIdle)
                    {
                        GUI.backgroundColor = cur == BodyStudioPoseKind.Idle ? new Color(0.65f, 0.90f, 1f) : Color.white;
                        if (GUILayout.Button(BodyStudioLocalization.T("站姿 Idle"), EditorStyles.miniButton, GUILayout.MinWidth(60f)))
                        {
                            BodyStudioPosePreview.StartBuiltIn(avatar, BodyStudioPoseKind.Idle);
                            previewView?.InvalidateRender();
                            Repaint();
                        }
                    }
                    if (BodyStudioPosePreview.HasBuiltInCrouch)
                    {
                        GUI.backgroundColor = cur == BodyStudioPoseKind.Crouch ? new Color(0.65f, 0.90f, 1f) : Color.white;
                        if (GUILayout.Button(BodyStudioLocalization.T("蹲姿"), EditorStyles.miniButton, GUILayout.MinWidth(44f)))
                        {
                            BodyStudioPosePreview.StartBuiltIn(avatar, BodyStudioPoseKind.Crouch);
                            previewView?.InvalidateRender();
                            Repaint();
                        }
                    }
                    if (BodyStudioPosePreview.HasBuiltInProne)
                    {
                        GUI.backgroundColor = cur == BodyStudioPoseKind.Prone ? new Color(0.65f, 0.90f, 1f) : Color.white;
                        if (GUILayout.Button(BodyStudioLocalization.T("趴姿"), EditorStyles.miniButton, GUILayout.MinWidth(44f)))
                        {
                            BodyStudioPosePreview.StartBuiltIn(avatar, BodyStudioPoseKind.Prone);
                            previewView?.InvalidateRender();
                            Repaint();
                        }
                    }
                    GUI.backgroundColor = Color.white;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    var picked = (AnimationClip)EditorGUILayout.ObjectField(
                        BodyStudioLocalization.T("自訂動作"),
                        customPoseClip,
                        typeof(AnimationClip),
                        false);
                    if (EditorGUI.EndChangeCheck())
                    {
                        customPoseClip = picked;
                        if (customPoseClip != null) BodyStudioPosePreview.Sample(avatar, BodyStudioPoseKind.Custom, customPoseClip, 0f);
                        else if (BodyStudioPosePreview.ActiveKind == BodyStudioPoseKind.Custom) BodyStudioPosePreview.Stop();
                        previewView?.InvalidateRender();
                        Repaint();
                    }

                    using (new EditorGUI.DisabledScope(customPoseClip == null))
                    {
                        if (GUILayout.Button(BodyStudioLocalization.T("預覽"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("預覽"), EditorStyles.miniButton, 46f)))
                        {
                            BodyStudioPosePreview.Sample(avatar, BodyStudioPoseKind.Custom, customPoseClip, BodyStudioPosePreview.NormalizedTime);
                            previewView?.InvalidateRender();
                            Repaint();
                        }
                    }
                }

                if (layoutPoseProgressVisible)
                {
                    bool poseAlive = BodyStudioPosePreview.IsActive
                        && BodyStudioPosePreview.ActiveClip != null
                        && BodyStudioPosePreview.ActiveClip.length > 0.001f;
                    using (new EditorGUI.DisabledScope(!poseAlive))
                    {
                        EditorGUI.BeginChangeCheck();
                        float nextT = EditorGUILayout.Slider(
                            BodyStudioLocalization.T("動作進度"),
                            BodyStudioPosePreview.NormalizedTime,
                            0f,
                            1f);
                        if (EditorGUI.EndChangeCheck() && poseAlive)
                        {
                            BodyStudioPosePreview.Sample(avatar, BodyStudioPosePreview.ActiveKind, BodyStudioPosePreview.ActiveClip, nextT);
                            previewView?.InvalidateRender();
                            Repaint();
                        }
                    }
                }
            }
        }

        private void MoveViewHandle(Vector3 previewPosition, Vector3 nextWorld)
        {
            // Store only the delta from the automatic result. Subsequent body/floor edits
            // can move the anchor without accumulating the previous drag a second time.
            Vector3 currentOffset = workingDraft.protection?.viewPositionOffset ?? Vector3.zero;
            Vector3 anchor = avatar.transform.position + (previewPosition - currentOffset);
            SetViewOffset(nextWorld - anchor);
        }

        private void SetViewOffset(Vector3 offset, string undoLabel = "Adjust ViewPosition Offset")
        {
            Undo.RecordObject(this, undoLabel);
            StampDraft();
            if (workingDraft.protection == null) workingDraft.protection = BodyProtectionSettings.Default();
            workingDraft.protection.viewPositionOffset = offset;
            workingDraft.protection.Clamp();
            draftDirtyCacheValid = false;
            if (statusBannerType == MessageType.Info && !string.IsNullOrEmpty(statusBanner))
                pendingClearInfoBanner = true;
            SyncUnsavedState();
            Repaint();
            SceneView.RepaintAll();
        }

        private void OnSceneGUI(SceneView sv)
        {
            if (!showPlacementGizmos || !IsSceneObject(avatar) || workingDraft == null) return;
            if (!editViewPosition && Event.current.type != EventType.Repaint) return;
            if (BodyStudioPosePreview.IsActive) return;

            Transform rootTf = avatar.transform;

            // Compute estimated ViewPosition and deformed foot Y strictly from current draft & rest pose.
            if (TryComputePreviewPlacement(out Vector3 viewLocal, out float footWorldY))
            {
                // The VRChat descriptor already expresses ViewPosition in world units from the root.
                Vector3 viewWorld = rootTf.position + viewLocal;
                if (editViewPosition && placementCacheHasBaseViewPos)
                {
                    EditorGUI.BeginChangeCheck();
                    Vector3 moved = Handles.PositionHandle(viewWorld, Quaternion.identity);
                    if (EditorGUI.EndChangeCheck()) MoveViewHandle(viewLocal, moved);
                }
                if (Event.current.type != EventType.Repaint) return;
                using (new Handles.DrawingScope(new Color(0.15f, 0.90f, 1.0f, 0.95f)))
                {
                    Handles.SphereHandleCap(0, viewWorld, Quaternion.identity, 0.032f, EventType.Repaint);
                    Handles.DrawWireDisc(viewWorld, Vector3.up, 0.045f);
                    Handles.DrawWireDisc(viewWorld, rootTf.right, 0.045f);
                }

                // Target floor plane (y = avatar root Y) and current foot marker line (amber).
                float floorY = rootTf.position.y;
                Vector3 floorCenter = new Vector3(rootTf.position.x, floorY, rootTf.position.z);
                using (new Handles.DrawingScope(new Color(0.30f, 0.95f, 0.45f, 0.80f)))
                {
                    Handles.DrawWireDisc(floorCenter, Vector3.up, 0.25f);
                }
                if (Mathf.Abs(footWorldY - floorY) > 1e-4f)
                {
                    Vector3 footCenter = new Vector3(rootTf.position.x, footWorldY, rootTf.position.z);
                    using (new Handles.DrawingScope(new Color(1.0f, 0.65f, 0.15f, 0.95f)))
                    {
                        Handles.DrawWireDisc(footCenter, Vector3.up, 0.20f);
                        Handles.DrawDottedLine(floorCenter, footCenter, 3f);
                    }
                }
            }
        }

        private void InvalidatePlacementCache()
        {
            placementCacheValid = false;
            placementCacheDraftHash = null;
        }

        private void RefreshPlacementComponents(GameObject targetAvatar, int topoRev)
        {
            if (targetAvatar == null)
            {
                cachedVrcDesc = null;
                cachedVrcDescAvatarId = 0;
                cachedFloorMarkers = null;
                cachedFloorAdjAvatarId = 0;
                cachedFloorAdjTopoRev = -1;
                return;
            }

            int avatarId = targetAvatar.GetInstanceID();
            if (cachedVrcDescAvatarId != avatarId || cachedVrcDesc == null || cachedVrcDesc.gameObject != targetAvatar)
            {
                cachedVrcDescAvatarId = avatarId;
                cachedVrcDesc = FindVrcAvatarDescriptor(targetAvatar);
            }

            cachedFloorAdjAvatarId = avatarId;
            cachedFloorAdjTopoRev = topoRev;
            cachedFloorMarkers = BodyStudioBoneResolver.FloorMarkers(targetAvatar);
        }

        private static Component FindVrcAvatarDescriptor(GameObject avatarRoot)
        {
            if (s_cachedVrcDescType != null)
                return avatarRoot.GetComponent(s_cachedVrcDescType);

            foreach (Component c in avatarRoot.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "VRCAvatarDescriptor")
                {
                    s_cachedVrcDescType = c.GetType();
                    s_cachedViewPosField = s_cachedVrcDescType.GetField(
                        "ViewPosition",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    return c;
                }
            }
            return null;
        }

        private static bool TryReadBaseViewPosition(Component vrcDesc, out Vector3 viewPos)
        {
            if (vrcDesc != null)
            {
                if (s_cachedViewPosField != null
                    && s_cachedViewPosField.FieldType == typeof(Vector3)
                    && s_cachedVrcDescType != null
                    && s_cachedVrcDescType.IsInstanceOfType(vrcDesc))
                {
                    viewPos = (Vector3)s_cachedViewPosField.GetValue(vrcDesc);
                    return true;
                }

                using (var so = new SerializedObject(vrcDesc))
                {
                    SerializedProperty vp = so.FindProperty("ViewPosition");
                    if (vp != null)
                    {
                        viewPos = vp.vector3Value;
                        return true;
                    }
                }
            }
            viewPos = Vector3.zero;
            return false;
        }

        private bool TryComputePreviewPlacement(out Vector3 viewLocal, out float footWorldY)
        {
            viewLocal = Vector3.zero;
            footWorldY = avatar != null ? avatar.transform.position.y : 0f;
            if (!IsSceneObject(avatar) || workingDraft == null) return false;

            Transform rootTf = avatar.transform;
            int avatarId = avatar.GetInstanceID();
            int topoRev = BodyStudioPreviewState.TopologyRevision;
            int previewRev = BodyStudioPreviewState.Revision;
            Matrix4x4 rootMatrix = rootTf.localToWorldMatrix;

            if (cachedVrcDescAvatarId != avatarId || cachedFloorAdjAvatarId != avatarId || cachedFloorAdjTopoRev != topoRev)
            {
                RefreshPlacementComponents(avatar, topoRev);
            }

            Type tFloorAdj = BodyStudioMenuIntegrator.MAType("ModularAvatarFloorAdjuster");
            bool hasMAFloorType = tFloorAdj != null;
            var floor = BodyStudioBoneResolver.PreviewFloor(avatar, cachedFloorMarkers);
            int vrcDescId = cachedVrcDesc != null ? cachedVrcDesc.GetInstanceID() : 0;
            bool hasBaseViewPos = TryReadBaseViewPosition(cachedVrcDesc, out Vector3 rawBaseViewPos);
            // Cache only the automatically calculated anchor. A drag can reuse all bone matrices.
            Vector3 offset = hasBaseViewPos && workingDraft.protection != null
                ? workingDraft.protection.viewPositionOffset : Vector3.zero;

            bool geomMatch = placementCacheValid
                && placementCacheAvatarId == avatarId
                && placementCacheRootMatrix == rootMatrix
                && placementCacheVrcDescId == vrcDescId
                && placementCacheHasBaseViewPos == hasBaseViewPos
                && (!hasBaseViewPos || placementCacheBaseViewPos == rawBaseViewPos)
                && placementCacheHasMAFloorType == hasMAFloorType
                && placementCacheFloor.Conflict == floor.Conflict
                && placementCacheFloor.MarkerHeight == floor.MarkerHeight
                && placementCacheFloor.MarkerOffset.Equals(floor.MarkerOffset);

            if (geomMatch && placementCacheTopoRev == topoRev && placementCachePreviewRev == previewRev)
            {
                viewLocal = placementCacheViewAnchor + offset;
                footWorldY = placementCacheFootWorldY;
                return placementCacheResult;
            }

            string draftHash = workingDraft.ComputeGeometryHash();
            if (geomMatch && placementCacheTopoRev == topoRev
                && string.Equals(draftHash, placementCacheDraftHash, StringComparison.Ordinal))
            {
                placementCachePreviewRev = previewRev;
                viewLocal = placementCacheViewAnchor + offset;
                footWorldY = placementCacheFootWorldY;
                return placementCacheResult;
            }

            BodyBoneMap map = cachedBoneMap ?? BodyStudioBoneResolver.Resolve(avatar);
            BodyProtectionSettings p = workingDraft.protection ?? BodyProtectionSettings.Default();
            BodyMainParams main = workingDraft.main;
            BodyFineParams fine = workingDraft.fine;
            List<BodyBoneTransformTarget> targets = BodyStudioBoneResolver.ComputeBoneTargets(avatar, map, in main, in fine, in p);
            BodyStudioBoneResolver.ComputePrePostBoneMatricesInternal(
                avatar, map, in main, in fine, in p,
                out Dictionary<Transform, Matrix4x4> preWorld,
                out Dictionary<Transform, Matrix4x4> postWorld,
                out float yBefore,
                out float yAfter, floor, targets);

            footWorldY = BodyStudioBoneResolver.MeasureFootReferenceY(avatar, map, postWorld,
                BodyStudioBoneResolver.ScaleAdjusterSkins(BodyStudioBoneResolver.ScaleAdjusters(avatar), targets, postWorld), floor.Feet);

            if (hasBaseViewPos)
            {
                Vector3 baseLocal = rawBaseViewPos;
                Vector3 floorTarget = floor.TargetOffset(p, yBefore, yAfter);
                if (p.syncViewPosition && map.Head != null
                    && preWorld.TryGetValue(map.Head, out Matrix4x4 hPre)
                    && postWorld.TryGetValue(map.Head, out Matrix4x4 hPost))
                {
                    // VRCAvatarDescriptor.ViewPosition is a world-unit offset from the avatar root.
                    Vector3 inHead = hPre.inverse.MultiplyPoint3x4(rootTf.position + baseLocal);
                    Vector3 headWorld = hPost.MultiplyPoint3x4(inHead);
                    // Undo the matrix shift before applying MA's EyeAdjustment in world units.
                    if (hasMAFloorType) headWorld.y += floor.FloorDeltaY(p, yBefore, yAfter);
                    baseLocal = headWorld - rootTf.position;
                }
                if (hasMAFloorType) baseLocal -= BodyStudioBoneResolver.FloorPreview.EyeAdjustment(rootTf, floorTarget);
                viewLocal = baseLocal;
            }

            placementCacheValid = true;
            placementCacheResult = true;
            placementCacheViewAnchor = viewLocal;
            viewLocal += offset;
            placementCacheFootWorldY = footWorldY;
            placementCacheAvatarId = avatarId;
            placementCacheTopoRev = topoRev;
            placementCachePreviewRev = previewRev;
            placementCacheRootMatrix = rootMatrix;
            placementCacheVrcDescId = vrcDescId;
            placementCacheHasBaseViewPos = hasBaseViewPos;
            placementCacheBaseViewPos = rawBaseViewPos;
            placementCacheHasMAFloorType = hasMAFloorType;
            placementCacheFloor = floor;
            placementCacheDraftHash = draftHash;
            return true;
        }

        private void DrawProtectionPanel()
        {
            bool wasOpen = showProtectionPanel;
            bool nextOpen = MacaronGUI.ParentFoldout(BodyStudioLocalization.T("相容性與安全保護"), wasOpen);
            if (nextOpen != wasOpen)
            {
                showProtectionPanel = nextOpen;
                if (!nextOpen) editViewPosition = false;
                Repaint();
                SceneView.RepaintAll();
            }
            if (!wasOpen) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                BodyProtectionSettings p = workingDraft.protection;
                EditorGUI.BeginChangeCheck();
                bool floor = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("腳底貼地保護（建議開啟）"), p.floorProtection);
                bool viewPos = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("同步調整 ViewPosition（建議開啟）"), p.syncViewPosition);
                bool physBone = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("同步 PhysBone 比例（避免重複縮放）"), p.syncPhysBones);
                bool boneProxy = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("補償 MA Bone Proxy 配件位置"), p.compensateBoneProxies);
                bool directChild = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("處理直接掛在骨骼底下的配件"), p.handleDirectBoneParentedAccessories);
                if (EditorGUI.EndChangeCheck())
                {
                    MutateDraft("Edit Body Protection Settings", d =>
                    {
                        d.protection.floorProtection = floor;
                        d.protection.syncViewPosition = viewPos;
                        d.protection.syncPhysBones = physBone;
                        d.protection.compensateBoneProxies = boneProxy;
                        d.protection.handleDirectBoneParentedAccessories = directChild;
                    });
                }

                EditorGUILayout.Space(4f);
                EditorGUILayout.LabelField(
                    BodyStudioLocalization.T("靜態建置保護（選配）"),
                    EditorStyles.miniBoldLabel);

                if (layoutToggleEnabled)
                {
                    EditorGUILayout.LabelField(
                        BodyStudioLocalization.T("遊戲內體型切換啟用時自動略過以下靜態專用項目。"),
                        EditorStyles.wordWrappedMiniLabel);
                }

                using (new EditorGUI.DisabledScope(layoutToggleEnabled))
                {
                    EditorGUI.BeginChangeCheck();
                    bool nextSyncCC = EditorGUILayout.ToggleLeft(
                        new GUIContent(
                            BodyStudioLocalization.T("同步靜態 Constraint 與 Contact 偏移"),
                            BodyStudioLocalization.T("建置時同步已鎖定且未被動畫控制的 VRCConstraint / Unity Constraint 偏移，以及受獨立縮放影響的 VRCContact 位置與半徑。")),
                        p.syncConstraintsAndContacts);

                    bool nextSyncSps = p.syncSpsContactRadius;
                    using (new EditorGUI.DisabledScope(!nextSyncCC))
                    using (new EditorGUI.IndentLevelScope())
                    {
                        nextSyncSps = EditorGUILayout.ToggleLeft(
                            new GUIContent(
                                BodyStudioLocalization.T("同步 SPS Contact 半徑與高度（預設僅同步位置）"),
                                BodyStudioLocalization.T("關閉時偵測到 SPS 標記的 Contact 僅更新位置偏移，保留原始半徑與靈敏度曲線。")),
                            p.syncSpsContactRadius);
                    }

                    bool nextOblique = EditorGUILayout.ToggleLeft(
                        new GUIContent(
                            BodyStudioLocalization.T("斜向骨骼對齊縮放保護（A-Pose 鎖骨／上臂防剪力）"),
                            BodyStudioLocalization.T("靜態模式下對偏離主軸的骨骼（如 A-Pose 鎖骨或上臂）對齊子骨骼方向建立虛擬縮放節點並更新 Bindposes，消除斜向非等比縮放剪力。")),
                        p.enableObliqueBoneScale);

                    if (EditorGUI.EndChangeCheck())
                    {
                        bool obliqueChanged = nextOblique != p.enableObliqueBoneScale;
                        MutateDraft("Edit Static Body Protection Guards", d =>
                        {
                            d.protection.syncConstraintsAndContacts = nextSyncCC;
                            d.protection.syncSpsContactRadius = nextSyncSps;
                            d.protection.enableObliqueBoneScale = nextOblique;
                        });
                        if (obliqueChanged)
                        {
                            BodyStudioBoneResolver.InvalidateCache(avatar);
                            BodyStudioCircumference.InvalidateCache(avatar);
                            BodyStudioPreviewState.NotifyTopologyChanged();
                            RecomputeMetricsNow(forceCircumferences: true);
                        }
                    }
                }

                EditorGUILayout.Space(4f);
                EditorGUI.BeginChangeCheck();
                showPlacementGizmos = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("於 SceneView 顯示視角球與地板參考線"), showPlacementGizmos);
                if (EditorGUI.EndChangeCheck())
                {
                    if (!showPlacementGizmos) editViewPosition = false;
                    SceneView.RepaintAll();
                }

                using (new EditorGUI.DisabledScope(BodyStudioPosePreview.IsActive || cachedVrcDesc == null))
                {
                    EditorGUI.BeginChangeCheck();
                    editViewPosition = EditorGUILayout.ToggleLeft(BodyStudioLocalization.T("在 Scene 視窗拖曳視角球"), editViewPosition);
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (editViewPosition) showPlacementGizmos = true;
                        SceneView.RepaintAll();
                    }
                }
                if (editViewPosition)
                {
                    EditorGUILayout.HelpBox(BodyStudioLocalization.T("拖曳視角球可微調位置，每軸最多 ±30 cm。開啟同步後，視角球會跟著體型移動並保留偏移量。按「套用」儲存。"), MessageType.Info);
                }

                Vector3 vpCm = p.viewPositionOffset * 100f;
                EditorGUI.BeginChangeCheck();
                vpCm = EditorGUILayout.Vector3Field(BodyStudioLocalization.T("視角球微調 (cm)"), vpCm);
                if (EditorGUI.EndChangeCheck())
                {
                    Vector3 nextM = new Vector3(
                        Mathf.Clamp(vpCm.x, -30f, 30f) * 0.01f,
                        Mathf.Clamp(vpCm.y, -30f, 30f) * 0.01f,
                        Mathf.Clamp(vpCm.z, -30f, 30f) * 0.01f);
                    SetViewOffset(nextM);
                }

                float floorCm = p.floorOffsetY * 100f;
                EditorGUI.BeginChangeCheck();
                floorCm = EditorGUILayout.Slider(BodyStudioLocalization.T("地板位置微調 (cm)"), floorCm, -30f, 30f);
                if (EditorGUI.EndChangeCheck())
                {
                    float nextFloorM = floorCm * 0.01f;
                    MutateDraft("Adjust Floor Offset", d => d.protection.floorOffsetY = nextFloorM);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(BodyStudioLocalization.T("重設視角球微調"), EditorStyles.miniButton))
                        SetViewOffset(Vector3.zero, "Reset ViewPosition Offset");
                    if (GUILayout.Button(BodyStudioLocalization.T("重設地板微調"), EditorStyles.miniButton))
                        MutateDraft("Reset Floor Offset", d => d.protection.floorOffsetY = 0f);
                }

                if (!BodyStudioPosePreview.IsActive && TryComputePreviewPlacement(out Vector3 previewVp, out float previewFootY))
                {
                    float relFootCm = (previewFootY - avatar.transform.position.y) * 100f;
                    EditorGUILayout.LabelField(
                        BodyStudioLocalization.F("預估結果：視角球 ({0:0.0}, {1:0.0}, {2:0.0}) cm · 腳底離地 {3:+0.0;-0.0;0.0} cm",
                            previewVp.x * 100f, previewVp.y * 100f, previewVp.z * 100f, relFootCm),
                        EditorStyles.miniLabel);
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Real Circumference Measurement & 1-DOF Solver (BS-A4.1)

        private static int BuildCircumferenceValidMask(in BodyCircumferenceReport report)
        {
            if (!report.IsValid) return 0;
            int mask = 0;
            for (int k = 0; k < 5; k++)
            {
                if (report.Get((BodyCircumferenceKind)k).IsValid)
                    mask |= (1 << k);
            }
            return mask;
        }

        private bool IsCircumferenceKindValidInLayout(BodyCircumferenceKind measureKind)
        {
            return (layoutCircumferenceValidMask & (1 << (int)measureKind)) != 0;
        }

        private void DrawInlineCircumferenceTargetRow(BodyCircumferenceKind measureKind)
        {
            if (!IsCircumferenceKindValidInLayout(measureKind)) return;
            GUILayout.Space(2f);
            DrawCircumferenceRow(measureKind, compact: true);
        }

        private void DrawCircumferenceSolverPanel()
        {
            bool wasOpen = showCircumferencePanel;
            bool nextOpen = MacaronGUI.ParentFoldout(BodyStudioLocalization.T("真實圍度量測與反求 (cm)"), wasOpen);
            if (nextOpen != wasOpen)
            {
                showCircumferencePanel = nextOpen;
                Repaint();
            }
            if (!wasOpen) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    BodyStudioLocalization.T("僅量測素體網格（自動排除衣物與手臂權重），輸入目標 cm 將鎖定目前寬厚比自動反求。"),
                    EditorStyles.wordWrappedMiniLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(BodyStudioLocalization.T("重新量測圍度"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("重新量測圍度"), EditorStyles.miniButton, 96f)))
                    {
                        BodyStudioPosePreview.Stop();
                        BodyStudioCircumference.InvalidateCache(avatar);
                        cachedBaseMetricsAvatarId = 0;
                        RecomputeMetricsNow(forceCircumferences: true);
                        previewView?.MarkDraftDirty();
                        Repaint();
                    }
                }

                if (layoutCircumferenceValidMask == 0)
                {
                    EditorGUILayout.HelpBox(
                        BodyStudioLocalization.T("尚未偵測到可量測的素體網格。"),
                        MessageType.Info);
                    return;
                }

                GUILayout.Space(2f);
                DrawCircumferenceRow(BodyCircumferenceKind.Bust, compact: false);
                DrawCircumferenceRow(BodyCircumferenceKind.Underbust, compact: false);
                DrawCircumferenceRow(BodyCircumferenceKind.Waist, compact: false);
                DrawCircumferenceRow(BodyCircumferenceKind.Hip, compact: false);
                DrawCircumferenceRow(BodyCircumferenceKind.Thigh, compact: false);

                if (IsCircumferenceKindValidInLayout(BodyCircumferenceKind.Underbust))
                {
                    EditorGUILayout.LabelField(
                        BodyStudioLocalization.T("註：下胸圍與腰圍共用軀幹寬度／厚度縮放參數。"),
                        EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        private void DrawCircumferenceRow(BodyCircumferenceKind measureKind, bool compact)
        {
            if (!IsCircumferenceKindValidInLayout(measureKind)) return;
            if (circumferenceTargetInputs == null || circumferenceTargetInputs.Length != 5)
                circumferenceTargetInputs = new float[5];

            int idx = (int)measureKind;
            BodyCircumferenceSlice curSlice = cachedCircumferences.Get(measureKind);
            float curCm = curSlice.PerimeterCm;

            if (circumferenceTargetInputs[idx] <= 0.1f && curCm > 0.1f)
                circumferenceTargetInputs[idx] = (float)Math.Round(curCm, 1);

            string label = BodyStudioCircumference.GetDisplayLabel(measureKind);
            string readout = BodyStudioLocalization.F("{0:0.0} cm", curCm);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel, GUILayout.MinWidth(compact ? 105f : 118f));
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField(readout, EditorStyles.miniLabel, GUILayout.Width(58f));

                EditorGUI.BeginChangeCheck();
                float nextTarget = EditorGUILayout.DelayedFloatField(circumferenceTargetInputs[idx], GUILayout.Width(58f));
                if (EditorGUI.EndChangeCheck())
                {
                    circumferenceTargetInputs[idx] = Mathf.Clamp(nextTarget, 5f, 400f);
                    ExecuteCircumferenceInverseSolve(measureKind, circumferenceTargetInputs[idx]);
                }
            }
        }

        private void ExecuteCircumferenceInverseSolve(BodyCircumferenceKind measureKind, float requestedCm)
        {
            if (!IsSceneObject(avatar) || workingDraft == null) return;
            if (float.IsNaN(requestedCm) || float.IsInfinity(requestedCm) || requestedCm <= 2f) return;

            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            BodyStudioPosePreview.Stop();

            BodyCircumferenceSolveResult solveRes = default;
            MutateDraft("lilMCR Body Studio Solve " + measureKind, d =>
            {
                solveRes = BodyStudioCircumference.SolveTargetCircumference(
                    avatar,
                    cachedBoneMap,
                    d,
                    measureKind,
                    requestedCm);
            });

            RecomputeMetricsNow(forceCircumferences: true);
            SyncTargetInputsFromMeasured();

            string kindLabel = BodyStudioCircumference.GetDisplayLabel(measureKind);
            if (solveRes.Succeeded)
            {
                if (solveRes.WasClamped)
                {
                    statusBanner = BodyStudioLocalization.F(
                        "{0} 目標 {1:0.0} cm 超出參數安全範圍，已鉗制至極限（實測 {2:0.0} cm）。",
                        kindLabel,
                        solveRes.TargetCm,
                        solveRes.AchievedCm);
                    statusBannerType = MessageType.Warning;
                }
                else
                {
                    statusBanner = BodyStudioLocalization.F(
                        "已反求 {0}：目標 {1:0.0} cm → 實測 {2:0.0} cm",
                        kindLabel,
                        solveRes.TargetCm,
                        solveRes.AchievedCm);
                    statusBannerType = MessageType.Info;
                }
                pendingClearBanner = false;
                pendingClearInfoBanner = false;
                Repaint();
            }
            else if (solveRes.AchievedCm > 0.1f)
            {
                statusBanner = BodyStudioLocalization.F(
                    "{0} 目標 {1:0.0} cm 未能收斂至允許誤差內（維持 {2:0.0} cm）。",
                    kindLabel,
                    solveRes.TargetCm,
                    solveRes.AchievedCm);
                statusBannerType = MessageType.Warning;
                pendingClearBanner = false;
                pendingClearInfoBanner = false;
                Repaint();
            }
        }

        //------------------------------------------------------------------------------------------
        // Doctor Tab & Anonymized Diagnostics Exporter (BS-A5)

        private void DrawDoctorTabView()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(BodyStudioLocalization.T("相容性與診斷"), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(BodyStudioLocalization.T("重新執行相容性檢查"), EditorStyles.miniButton, MacaronGUI.FitWidth(BodyStudioLocalization.T("重新執行相容性檢查"), EditorStyles.miniButton, 126f)))
                {
                    cachesDirty = true;
                    RefreshCachesNow();
                    Repaint();
                }
            }

            GUILayout.Space(4f);
            DrawDoctorPanelBody(includeIssueList: true);
        }

        private void DrawDoctorFoldoutPanel()
        {
            bool wasOpen = showDoctorPanel;
            bool nextOpen = MacaronGUI.ParentFoldout(BodyStudioLocalization.T("相容性與診斷"), wasOpen);
            if (nextOpen != wasOpen)
            {
                showDoctorPanel = nextOpen;
                Repaint();
            }
            if (!wasOpen) return;

            DrawDoctorPanelBody(includeIssueList: false);
        }

        private void DrawDoctorPanelBody(bool includeIssueList)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (includeIssueList)
                {
                    if (cachedDoctorWarnings == null || cachedDoctorWarnings.Count == 0)
                    {
                        EditorGUILayout.HelpBox(
                            BodyStudioLocalization.T("目前未偵測到相容性警告或錯誤。"),
                            MessageType.Info);
                    }
                    else
                    {
                        for (int i = 0; i < cachedDoctorWarnings.Count; i++)
                        {
                            BodyDoctorWarning w = cachedDoctorWarnings[i];
                            MessageType mt = w.Level == BodyDoctorSeverity.Error
                                ? MessageType.Error
                                : (w.Level == BodyDoctorSeverity.Warning ? MessageType.Warning : MessageType.Info);
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                EditorGUILayout.HelpBox(BodyStudioLocalization.T(w.MessageKey), mt);
                                if (w.Context != null && GUILayout.Button(BodyStudioLocalization.T("選取"), MacaronGUI.FitWidth(BodyStudioLocalization.T("選取"), GUI.skin.button, 52f), GUILayout.Height(36f)))
                                {
                                    Selection.activeObject = w.Context;
                                    EditorGUIUtility.PingObject(w.Context);
                                }
                            }
                        }
                    }
                    GUILayout.Space(4f);
                }

                EditorGUILayout.LabelField(BodyStudioLocalization.T("診斷紀錄匯出（問題回報用）"), EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField(
                    BodyStudioLocalization.T("匯出問題排解所需的 JSON 診斷報告（不含網格、貼圖、FBX 二進位資料或本機路徑）。"),
                    EditorStyles.wordWrappedMiniLabel);

                GUILayout.Space(2f);
                anonymizeDiagnostics = EditorGUILayout.ToggleLeft(
                    BodyStudioLocalization.T("匿名化自訂名稱"),
                    anonymizeDiagnostics);

                GUILayout.Space(2f);
                if (GUILayout.Button(BodyStudioLocalization.T("匯出診斷報告 (.json)"), GUILayout.Height(24f)))
                {
                    GameObject targetAvatar = avatar;
                    MacaronBodyStudio targetStudio = cachedStudio;
                    BodyStudioDraft draftSnap = workingDraft != null ? workingDraft.Clone() : BodyStudioDraft.Default();
                    bool anon = anonymizeDiagnostics;

                    EditorApplication.delayCall += () =>
                    {
                        if (BodyStudioDiagnosticsExporter.PromptAndExport(
                            targetAvatar,
                            targetStudio,
                            draftSnap,
                            anon,
                            out string savedFile,
                            out string err))
                        {
                            if (this != null)
                            {
                                statusBanner = BodyStudioLocalization.F("已匯出診斷報告：{0}", savedFile);
                                statusBannerType = MessageType.Info;
                                pendingClearBanner = false;
                                pendingClearInfoBanner = false;
                                Repaint();
                            }
                        }
                        else if (!string.IsNullOrEmpty(err) && this != null)
                        {
                            statusBanner = BodyStudioLocalization.F("匯出診斷報告失敗：{0}", err);
                            statusBannerType = MessageType.Warning;
                            pendingClearBanner = false;
                            pendingClearInfoBanner = false;
                            Repaint();
                        }
                    };
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Docked Bottom Action Bar: Apply / Revert / Cancel

        private void DrawBottomAlertBanner()
        {
            if (string.IsNullOrEmpty(layoutAlertBanner)) return;

            GUILayout.Space(2f);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.HelpBox(layoutAlertBanner, layoutAlertType);
                if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f), GUILayout.Height(22f)))
                {
                    pendingClearBanner = true;
                    Repaint();
                }
            }
        }

        private void DrawBottomActionBar()
        {
            bool dirty = IsDraftDirty();
            bool hasComp = cachedStudio != null;
            bool pro = EditorGUIUtility.isProSkin;
            bool hasInfoStatus = !string.IsNullOrEmpty(statusBanner)
                && statusBannerType == MessageType.Info
                && !pendingClearInfoBanner
                && !pendingClearBanner;
            float maxLabelW = Mathf.Max(60f, position.width - 284f);

            GUILayout.Space(2f);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox, GUILayout.Height(38f)))
            {
                Color prevColor = dirtyBadgeStyle.normal.textColor;
                string badgeText;
                if (dirty)
                {
                    dirtyBadgeStyle.normal.textColor = pro ? new Color(1.0f, 0.80f, 0.35f) : new Color(0.72f, 0.44f, 0.0f);
                    badgeText = "● " + (hasInfoStatus ? statusBanner : BodyStudioLocalization.T("有尚未套用的變更"));
                }
                else if (!hasComp)
                {
                    dirtyBadgeStyle.normal.textColor = pro ? new Color(0.75f, 0.78f, 0.85f) : new Color(0.32f, 0.35f, 0.44f);
                    badgeText = hasInfoStatus ? statusBanner : BodyStudioLocalization.T("尚未建立元件（按「套用」寫入角色）");
                }
                else
                {
                    dirtyBadgeStyle.normal.textColor = pro ? new Color(0.45f, 0.90f, 0.68f) : new Color(0.10f, 0.52f, 0.32f);
                    badgeText = "✓ " + (hasInfoStatus ? statusBanner : BodyStudioLocalization.T("已套用至角色"));
                }
                GUILayout.Label(
                    new GUIContent(badgeText, badgeText),
                    dirtyBadgeStyle,
                    GUILayout.MaxWidth(maxLabelW),
                    GUILayout.Height(30f));
                dirtyBadgeStyle.normal.textColor = prevColor;

                GUILayout.FlexibleSpace();

                using (new EditorGUI.DisabledScope(!dirty))
                {
                    if (GUILayout.Button(BodyStudioLocalization.T("還原變更"), MacaronGUI.FitWidth(BodyStudioLocalization.T("還原變更"), GUI.skin.button, 84f), GUILayout.Height(24f)))
                    {
                        RevertDraftToBaseline();
                    }
                }

                if (GUILayout.Button(BodyStudioLocalization.T("取消"), MacaronGUI.FitWidth(BodyStudioLocalization.T("取消"), GUI.skin.button, 72f), GUILayout.Height(24f)))
                {
                    EditorApplication.delayCall += () =>
                    {
                        if (this != null) HandleCancelCloseButton();
                    };
                }

                bool canApply = (dirty || !hasComp) && !EditorApplication.isPlayingOrWillChangePlaymode;
                string applyLabel = (!dirty && hasComp)
                    ? ("✓ " + BodyStudioLocalization.T("已套用"))
                    : BodyStudioLocalization.T("套用");
                using (new EditorGUI.DisabledScope(!canApply))
                {
                    Color prevBg = GUI.backgroundColor;
                    if (canApply) GUI.backgroundColor = MacaronGUI.Mint;
                    if (GUILayout.Button(applyLabel, GUILayout.Width(96f), GUILayout.Height(24f)))
                    {
                        ApplyDraft();
                    }
                    GUI.backgroundColor = prevBg;
                }
            }
        }

        private void HandleCancelCloseButton()
        {
            if (!IsDraftDirty())
            {
                Close();
                return;
            }

            int choice = EditorUtility.DisplayDialogComplex(
                BodyStudioLocalization.T("尚未套用變更"),
                BodyStudioLocalization.T("目前的體型調整尚未套用。要套用後關閉，還是取消變更直接關閉？"),
                BodyStudioLocalization.T("套用並關閉"),
                BodyStudioLocalization.T("繼續編輯"),
                BodyStudioLocalization.T("不套用直接關閉"));

            if (choice == 0)
            {
                if (ApplyDraft())
                    Close();
            }
            else if (choice == 2)
            {
                DiscardChanges();
                Close();
            }
        }

        private void ShowPlayModeBlockedBanner()
        {
            statusBanner = BodyStudioLocalization.T("無法在 Play Mode 下套用 Body Studio 變更，請先離開 Play Mode。");
            statusBannerType = MessageType.Warning;
            pendingClearBanner = false;
            pendingClearInfoBanner = false;
            Repaint();
        }

        private MacaronBodyStudio EnsureStudioComponent()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return null;
            if (!IsSceneObject(avatar)) return null;
            MacaronBodyStudio existing = FindStudioOnAvatar(avatar);
            if (existing != null) return existing;

            Transform root = MacaronContainer.EnsureRoot(avatar);
            var go = new GameObject(MacaronBodyStudio.ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "Apply lilMCR Body Studio");
            Undo.SetTransformParent(go.transform, root != null ? root : avatar.transform, false, "Apply lilMCR Body Studio");
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            MacaronBodyStudio comp = Undo.AddComponent<MacaronBodyStudio>(go);
            EditorUtility.SetDirty(go);
            return comp;
        }

        private bool ApplyDraft()
        {
            BodyStudioPosePreview.Stop();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ShowPlayModeBlockedBanner();
                return false;
            }
            if (!IsSceneObject(avatar) || workingDraft == null) return false;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply lilMCR Body Studio");

            bool prevHadStudio = FindStudioOnAvatar(avatar) != null;
            MacaronBodyStudio targetStudio = EnsureStudioComponent();
            if (targetStudio == null) return false;

            Undo.RecordObject(targetStudio, "Apply lilMCR Body Studio");
            workingDraft.CopyTo(targetStudio);
            EditorUtility.SetDirty(targetStudio);
            if (PrefabUtility.IsPartOfPrefabInstance(targetStudio))
                PrefabUtility.RecordPrefabInstancePropertyModifications(targetStudio);

            if (targetStudio.toggle.enabled)
                BodyStudioMenuIntegrator.SyncInGameToggleSetup(avatar, targetStudio);
            else
                BodyStudioMenuIntegrator.CleanupInGameToggleSetup(avatar);

            Undo.RecordObject(this, "Apply lilMCR Body Studio");
            StampDraft();
            cachedStudio = targetStudio;
            baselineDraft = BodyStudioDraft.FromComponent(targetStudio);
            workingDraft = baselineDraft.Clone();
            draftInitialized = true;

            Undo.CollapseUndoOperations(undoGroup);

            cachedDraftDirty = false;
            draftDirtyCacheValid = true;
            wasInteractiveDrag = false;
            pendingMetrics = false;
            nextMetricsTime = 0;
            pendingPreviewPush = false;
            BodyStudioPreviewState.SetInteractiveDrag(false);

            BodyStudioPreviewState.SetActiveStudio(targetStudio);
            PushDraftToPreviewState();
            SyncUnsavedState();
            cachesDirty = true;
            RefreshCachesNow();

            statusBanner = prevHadStudio
                ? BodyStudioLocalization.F("已套用體型設定至 {0}。", avatar.name)
                : BodyStudioLocalization.F("已於 {0}/lilMCR/ 建立並套用 lilMCR_BodyStudio。", avatar.name);
            statusBannerType = MessageType.Info;
            pendingClearBanner = false;
            pendingClearInfoBanner = false;
            Repaint();
            return true;
        }

        private void MutateDraft(string undoLabel, Action<BodyStudioDraft> edit)
        {
            BodyStudioPosePreview.Stop();
            if (workingDraft == null) workingDraft = BodyStudioDraft.Default();
            if (workingDraft.protection == null) workingDraft.protection = BodyProtectionSettings.Default();

            int prevExclCount = workingDraft.cloth?.excludedRenderers != null ? workingDraft.cloth.excludedRenderers.Count : 0;
            int prevBodyRefCount = workingDraft.cloth?.bodyReferenceRenderers != null ? workingDraft.cloth.bodyReferenceRenderers.Count : 0;
            bool prevClothEn = workingDraft.cloth != null && workingDraft.cloth.enabled;

            Undo.RecordObject(this, undoLabel);
            StampDraft();
            edit(workingDraft);
            workingDraft.Clamp();
            workingDraft.protection.Clamp();
            draftDirtyCacheValid = false;
            if (statusBannerType == MessageType.Info && !string.IsNullOrEmpty(statusBanner))
                pendingClearInfoBanner = true;
            InvalidatePlacementCache();

            int nextExclCount = workingDraft.cloth?.excludedRenderers != null ? workingDraft.cloth.excludedRenderers.Count : 0;
            int nextBodyRefCount = workingDraft.cloth?.bodyReferenceRenderers != null ? workingDraft.cloth.bodyReferenceRenderers.Count : 0;
            bool nextClothEn = workingDraft.cloth != null && workingDraft.cloth.enabled;
            if (prevExclCount != nextExclCount || prevBodyRefCount != nextBodyRefCount || prevClothEn != nextClothEn)
            {
                cachedClothing = null;
            }

            previewView?.MarkDraftDirty();
            double now = EditorApplication.timeSinceStartup;
            bool isContinuousDrag = GUIUtility.hotControl != 0 && !EditorGUIUtility.editingTextField;
            if (isContinuousDrag)
            {
                wasInteractiveDrag = true;
                lastDragEventTime = now;
                BodyStudioPreviewState.SetInteractiveDrag(true);
                if (now >= nextPreviewPushTime)
                {
                    nextPreviewPushTime = now + 0.05;
                    pendingPreviewPush = false;
                    PushDraftToPreviewState();
                }
                else
                {
                    pendingPreviewPush = true;
                    UpdateHairPreviewPause();
                }
            }
            else
            {
                if (wasInteractiveDrag)
                {
                    wasInteractiveDrag = false;
                    pendingMetrics = false;
                    nextMetricsTime = 0;
                    BodyStudioPreviewState.SetInteractiveDrag(false, notify: false);
                }
                pendingPreviewPush = false;
                nextPreviewPushTime = now + 0.02;
                PushDraftToPreviewState();
            }
            if (!isContinuousDrag || now >= nextMetricsTime)
            {
                nextMetricsTime = isContinuousDrag ? now + 0.05 : 0;
                RecomputeMetricsNow();
            }
            else pendingMetrics = true;
            SyncUnsavedState();
            Repaint();
        }

        private void SetActivePresetName(string presetName)
        {
            if (workingDraft != null && string.Equals(workingDraft.activePresetName, presetName, StringComparison.Ordinal)) return;
            MutateDraft("Rename Preset", d => d.activePresetName = presetName);
        }

        private static bool HasLockedToggleObjects(MacaronBodyStudio studio)
        {
            if (studio == null) return false;
            Transform t = studio.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c != null && c.name.StartsWith("BS_Preset_", StringComparison.Ordinal) && !MacaronContainer.CanRestructure(c.gameObject))
                    return true;
            }
            if (!MacaronContainer.CanRestructure(studio.gameObject))
            {
                foreach (Component comp in studio.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    string tn = comp.GetType().Name;
                    if (tn == "ModularAvatarMenuItem" || tn == "ModularAvatarMenuInstaller"
                        || tn == "ModularAvatarParameters" || tn == "ModularAvatarMergeAnimator")
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private void InitStyles()
        {
            if (headerCardStyle == null)
            {
                headerCardStyle = new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
            }
            if (resetButtonStyle == null)
            {
                resetButtonStyle = new GUIStyle(EditorStyles.miniButton)
                {
                    padding = new RectOffset(1, 1, 0, 1),
                    alignment = TextAnchor.MiddleCenter,
                };
            }
            if (dirtyBadgeStyle == null)
            {
                dirtyBadgeStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    clipping = TextClipping.Clip,
                    wordWrap = true,
                };
            }
        }
    }
}
