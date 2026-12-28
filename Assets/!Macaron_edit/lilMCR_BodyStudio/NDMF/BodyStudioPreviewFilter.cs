using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using System.Threading.Tasks;
using liltoon_MCR;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// NDMF IRenderFilter for edit-time Body Studio live preview (runs after Modular Avatar preview).
    /// Separates topology invalidation (Live/Cloth toggles &amp; target avatar) from slider parameter changes:
    /// parameter updates regenerate deformed meshes synchronously in-place during OnFrameGroup()
    /// without tearing down proxy renderers, eliminating slider/preset flicker.
    /// </summary>
    [InitializeOnLoad]
    public sealed class BodyStudioPreviewFilter : IRenderFilter
    {
        internal static readonly TogglablePreviewNode Toggle =
            TogglablePreviewNode.Create(() => "lilMCR Body Studio", "macaron.lilmcr-body-studio/Preview", true);

        private static readonly PublishedValue<bool> PublishedLiveEnabled =
            new PublishedValue<bool>(true, "lilMCR Body Studio Live");

        private static readonly PublishedValue<bool> PublishedHeatmapEnabled =
            new PublishedValue<bool>(false, "lilMCR Body Studio Heatmap");

        private static readonly PublishedValue<string> PublishedTopologyKey =
            new PublishedValue<string>(BuildTopologyKey(), "lilMCR Body Studio Topology");

        private const double TopoCheckDebounceSeconds = 0.15;

        private static BodyStudioPreviewGPU s_gpuSolver;
        private static string s_lastWarnedMsg;
        private static string s_lastTopologyKey = BuildTopologyKey();
        private static bool s_topoCheckPending;
        private static double s_topoCheckDeadline;
        private static bool s_timerPumpRegistered;
        private static bool s_lastPosePreviewActive;
        /// <summary>Avatars whose filters NDMF makes again because the later ones showed old copies.</summary>
        internal static readonly HashSet<GameObject> s_makingCopies = new HashSet<GameObject>();
        private static readonly HashSet<BodyStudioPreviewNode> s_activeNodes = new HashSet<BodyStudioPreviewNode>();
        private static readonly Dictionary<int, int> s_avatarTopoHashes = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> s_avatarBindingRevs = new Dictionary<int, int>();
        private static readonly Dictionary<Mesh, Mesh> s_previewToUpstreamMesh = new Dictionary<Mesh, Mesh>();

        internal static void RegisterPreviewMeshOrigin(Mesh previewMesh, Mesh upstreamBase)
        {
            if (previewMesh != null && upstreamBase != null && previewMesh != upstreamBase)
                s_previewToUpstreamMesh[previewMesh] = upstreamBase;
        }

        internal static void UnregisterPreviewMeshOrigin(Mesh previewMesh)
        {
            if (previewMesh != null)
                s_previewToUpstreamMesh.Remove(previewMesh);
        }

        internal static Mesh UnwrapUpstreamProxyMesh(Renderer original, Renderer proxy)
        {
            Mesh proxyMesh = BodyStudioClothingDetector.GetSharedMesh(proxy);
            if (proxyMesh == null) return null;

            if (s_previewToUpstreamMesh.TryGetValue(proxyMesh, out Mesh upstream))
            {
                Mesh clean = upstream != null ? upstream : BodyStudioClothingDetector.GetSharedMesh(original);
                if (clean != null && clean != proxyMesh)
                {
                    BodyStudioClothingDetector.SetSharedMesh(proxy, clean);
                    return clean;
                }
            }
            else if (proxyMesh.name.EndsWith("_MCR_BodyStudioPreview", StringComparison.Ordinal)
                || proxyMesh.name.EndsWith("_MCR_BodyStudioPoseStatic", StringComparison.Ordinal))
            {
                Mesh clean = BodyStudioClothingDetector.GetSharedMesh(original);
                if (clean != null && clean != proxyMesh)
                {
                    BodyStudioClothingDetector.SetSharedMesh(proxy, clean);
                    return clean;
                }
            }

            return proxyMesh;
        }

        internal static void RecordInitialTopologyBaseline(GameObject avatarRoot)
        {
            if (avatarRoot == null) return;
            int id = avatarRoot.GetInstanceID();
            if (s_avatarTopoHashes.ContainsKey(id)) return;
            Type tMerge = BodyStudioMenuIntegrator.MAType("ModularAvatarMergeArmature");
            Type tProxy = BodyStudioMenuIntegrator.MAType("ModularAvatarBoneProxy");
            s_avatarTopoHashes[id] = ComputeAvatarTopologySignature(avatarRoot, tMerge, tProxy);
        }

        internal static void RegisterActiveNode(BodyStudioPreviewNode node)
        {
            if (node != null) s_activeNodes.Add(node);
        }

        internal static void UnregisterActiveNode(BodyStudioPreviewNode node)
        {
            if (node != null) s_activeNodes.Remove(node);
        }

        private static bool s_gpuPoolRefreshQueued;
        private static readonly List<BodyStudioPreviewNode> s_poolRefreshSnapshot = new List<BodyStudioPreviewNode>(8);
        private static readonly List<BodyStudioPreviewNode> s_pumpSnapshot = new List<BodyStudioPreviewNode>(8);

        internal static void QueueGpuPoolRefresh()
        {
            if (s_gpuPoolRefreshQueued) return;
            s_gpuPoolRefreshQueued = true;
            EditorApplication.delayCall += () =>
            {
                s_gpuPoolRefreshQueued = false;
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (s_activeNodes.Count == 0) return;
                s_poolRefreshSnapshot.Clear();
                foreach (BodyStudioPreviewNode n in s_activeNodes)
                    s_poolRefreshSnapshot.Add(n);
                try
                {
                    for (int i = 0; i < s_poolRefreshSnapshot.Count; i++)
                    {
                        BodyStudioPreviewNode n = s_poolRefreshSnapshot[i];
                        if (n == null || n.IsDisposed) continue;
                        n.InvalidateAppliedHashes();
                    }
                }
                finally
                {
                    s_poolRefreshSnapshot.Clear();
                }
                BodyStudioPreviewState.RequestRefresh();
            };
        }

        internal static void EnsureTimerPump()
        {
            if (s_timerPumpRegistered) return;
            s_timerPumpRegistered = true;
            EditorApplication.update -= PumpPendingCallbacks;
            EditorApplication.update += PumpPendingCallbacks;
        }

        private static void StopTimerPump()
        {
            if (!s_timerPumpRegistered) return;
            s_timerPumpRegistered = false;
            EditorApplication.update -= PumpPendingCallbacks;
        }

        private static void PumpPendingCallbacks()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                s_topoCheckPending = false;
                s_topoCheckDeadline = 0;
                StopTimerPump();
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            bool anyPending = false;

            if (s_topoCheckPending)
            {
                if (now >= s_topoCheckDeadline)
                {
                    s_topoCheckPending = false;
                    s_topoCheckDeadline = 0;
                    RunDelayedTopologyCheck();
                }
                else
                {
                    anyPending = true;
                }
            }

            if (s_activeNodes.Count > 0)
            {
                s_pumpSnapshot.Clear();
                foreach (BodyStudioPreviewNode n in s_activeNodes)
                    s_pumpSnapshot.Add(n);
                try
                {
                    for (int i = 0; i < s_pumpSnapshot.Count; i++)
                    {
                        BodyStudioPreviewNode node = s_pumpSnapshot[i];
                        if (node == null || node.IsDisposed) continue;
                        // First, while the proxies still have the meshes of the last frame.
                        if (node.UpdateStaleCopies(now)) anyPending = true;
                        double nextAt = node.NextPendingTimerAt;
                        if (nextAt <= 0) continue;
                        if (now >= nextAt)
                        {
                            node.OnFrameGroup();
                        }
                        if (!node.IsDisposed && node.NextPendingTimerAt > 0)
                        {
                            anyPending = true;
                        }
                    }
                }
                finally
                {
                    s_pumpSnapshot.Clear();
                }
            }

            if (!anyPending && !s_topoCheckPending)
            {
                StopTimerPump();
            }
        }

        static BodyStudioPreviewFilter()
        {
            BodyStudioPreviewState.StateChanged -= OnPreviewStateChanged;
            BodyStudioPreviewState.StateChanged += OnPreviewStateChanged;
            BodyStudioPreviewGPU.HeatmapStateChanged -= OnHeatmapStateChanged;
            BodyStudioPreviewGPU.HeatmapStateChanged += OnHeatmapStateChanged;
            BodyStudioPreviewGPU.HashPoolExpanded -= QueueGpuPoolRefresh;
            BodyStudioPreviewGPU.HashPoolExpanded += QueueGpuPoolRefresh;
            EditorApplication.hierarchyChanged -= OnEditorHierarchyChanged;
            EditorApplication.hierarchyChanged += OnEditorHierarchyChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= DisposeSharedGpu;
            AssemblyReloadEvents.beforeAssemblyReload += DisposeSharedGpu;
            EditorApplication.quitting -= DisposeSharedGpu;
            EditorApplication.quitting += DisposeSharedGpu;
        }

        internal static int GetAvatarBindingRevision(GameObject avatarRoot)
        {
            if (avatarRoot == null) return 0;
            return s_avatarBindingRevs.TryGetValue(avatarRoot.GetInstanceID(), out int rev) ? rev : 0;
        }

        private static void OnEditorHierarchyChanged()
        {
            if (!BodyStudioPreviewState.LivePreviewEnabled || BodyStudioPreviewState.IsPosePreviewActive) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            // Debounce until after Unity finishes prefab instantiation, Awake/OnEnable, toggling multi-child outfits,
            // and Modular Avatar reference updates (dragging an outfit onto an Avatar fires many hierarchyChanged ticks).
            s_topoCheckPending = true;
            s_topoCheckDeadline = EditorApplication.timeSinceStartup + TopoCheckDebounceSeconds;
            EnsureTimerPump();
        }

        private static void RunDelayedTopologyCheck()
        {
            if (!BodyStudioPreviewState.LivePreviewEnabled || BodyStudioPreviewState.IsPosePreviewActive) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            var avatars = new HashSet<GameObject>();
            GameObject draftRoot = BodyStudioPreviewState.DraftAvatarRoot;
            if (draftRoot != null && draftRoot.activeInHierarchy)
                avatars.Add(draftRoot);

            foreach (MacaronBodyStudio studio in Object.FindObjectsOfType<MacaronBodyStudio>())
            {
                if (studio == null || !studio.enabled || !studio.gameObject.activeInHierarchy) continue;
                Transform rootTf = MacaronCore.FindAvatarRoot(studio.transform);
                GameObject root = rootTf != null ? rootTf.gameObject : studio.transform.root.gameObject;
                if (root != null && root.activeInHierarchy)
                    avatars.Add(root);
            }

            Type tMerge = BodyStudioMenuIntegrator.MAType("ModularAvatarMergeArmature");
            Type tProxy = BodyStudioMenuIntegrator.MAType("ModularAvatarBoneProxy");
            bool anyChanged = false;
            var liveIds = new HashSet<int>();

            foreach (GameObject avatarRoot in avatars)
            {
                int id = avatarRoot.GetInstanceID();
                liveIds.Add(id);
                int sig = ComputeAvatarTopologySignature(avatarRoot, tMerge, tProxy);
                if (!s_avatarTopoHashes.TryGetValue(id, out int prev))
                {
                    // First observation of this avatar (e.g. turned on in scene): record baseline without tearing down other avatars.
                    s_avatarTopoHashes[id] = sig;
                }
                else if (prev != sig)
                {
                    s_avatarTopoHashes[id] = sig;
                    s_avatarBindingRevs[id] = (s_avatarBindingRevs.TryGetValue(id, out int r) ? r : 0) + 1;
                    BodyStudioBoneResolver.InvalidateCache(avatarRoot);
                    anyChanged = true;
                }
            }

            // Only prune destroyed avatars (keep inactive avatars' hashes so toggling A off/on does not fire global topology rebuilds).
            if (s_avatarTopoHashes.Count != liveIds.Count)
            {
                var stale = new List<int>();
                foreach (int k in s_avatarTopoHashes.Keys)
                {
                    if (!liveIds.Contains(k) && EditorUtility.InstanceIDToObject(k) == null)
                        stale.Add(k);
                }
                for (int i = 0; i < stale.Count; i++)
                {
                    s_avatarTopoHashes.Remove(stale[i]);
                    s_avatarBindingRevs.Remove(stale[i]);
                }
            }

            if (anyChanged)
            {
                BodyStudioPreviewState.NotifyTopologyChanged();
            }
        }

        private static int ComputeAvatarTopologySignature(GameObject avatarRoot, Type tMerge, Type tProxy)
        {
            Transform mcrContainer = MacaronContainer.FindRoot(avatarRoot);
            var seenBones = new HashSet<Transform>();
            int hash = 17;

            foreach (Renderer r in MacaronCore.AvatarRenderers(avatarRoot))
            {
                if (r == null) continue;
                if (mcrContainer != null && r.transform.IsChildOf(mcrContainer)) continue;
                if (string.Equals(r.gameObject.name, "lilMCR_EyeAOGuard_Lid", StringComparison.Ordinal)) continue;
                Mesh m = BodyStudioClothingDetector.GetSharedMesh(r);
                hash = unchecked(hash * 31 + r.GetInstanceID());
                hash = unchecked(hash * 31 + (m != null ? m.GetInstanceID() : 0));
                hash = unchecked(hash * 31 + (m != null ? m.vertexCount : 0));
                hash = unchecked(hash * 31 + (BodyStudioBoneResolver.IsEditorOnly(r.transform, avatarRoot.transform) ? 1 : 0));
                if (r is SkinnedMeshRenderer smr)
                {
                    Transform[] bones = smr.bones;
                    hash = unchecked(hash * 31 + (bones != null ? bones.Length : 0));
                    hash = unchecked(hash * 31 + (smr.rootBone != null ? smr.rootBone.GetInstanceID() : 0));
                    // Outfit merging and breast / hip detection go by bone name and parent.
                    for (int i = 0; bones != null && i < bones.Length; i++)
                    {
                        Transform bone = bones[i];
                        // The bone order belongs to each renderer; what follows is the same for every renderer.
                        hash = unchecked(hash * 31 + (bone != null ? bone.GetInstanceID() : 0));
                        if (bone == null || !seenBones.Add(bone)) continue;
                        hash = unchecked(hash * 31 + (bone.parent != null ? bone.parent.GetInstanceID() : 0));
                        hash = unchecked(hash * 31 + StringComparer.Ordinal.GetHashCode(bone.name));
                    }
                }
            }

            foreach (Component floor in BodyStudioBoneResolver.FloorMarkers(avatarRoot))
            {
                hash = unchecked(hash * 31 + floor.GetInstanceID());
                hash = unchecked(hash * 31 + (floor.gameObject.activeInHierarchy ? 1 : 0));
                hash = unchecked(hash * 31 + (BodyStudioBoneResolver.IsEditorOnly(floor.transform, avatarRoot.transform) ? 1 : 0));
            }

            foreach (Component adjuster in BodyStudioBoneResolver.ScaleAdjusters(avatarRoot))
                hash = unchecked(hash * 31 + adjuster.GetInstanceID());

            if (tMerge != null)
            {
                foreach (Component ma in avatarRoot.GetComponentsInChildren(tMerge, true))
                {
                    if (ma == null) continue;
                    bool en = !(ma is Behaviour b) || b.enabled;
                    var targetGo = BodyStudioMenuIntegrator.GetMember(ma, "mergeTargetObject") as GameObject;
                    string prefix = BodyStudioMenuIntegrator.GetMember(ma, "prefix") as string ?? "";
                    string suffix = BodyStudioMenuIntegrator.GetMember(ma, "suffix") as string ?? "";
                    hash = unchecked(hash * 31 + ma.GetInstanceID());
                    hash = unchecked(hash * 31 + (en ? 1 : 0));
                    hash = unchecked(hash * 31 + (targetGo != null ? targetGo.GetInstanceID() : 0));
                    hash = unchecked(hash * 31 + StringComparer.Ordinal.GetHashCode(prefix));
                    hash = unchecked(hash * 31 + StringComparer.Ordinal.GetHashCode(suffix));
                }
            }

            if (tProxy != null)
            {
                foreach (Component bp in avatarRoot.GetComponentsInChildren(tProxy, true))
                {
                    if (bp == null) continue;
                    bool en = !(bp is Behaviour b) || b.enabled;
                    var targetTf = BodyStudioMenuIntegrator.GetMember(bp, "target") as Transform;
                    hash = unchecked(hash * 31 + bp.GetInstanceID());
                    hash = unchecked(hash * 31 + (en ? 1 : 0));
                    hash = unchecked(hash * 31 + (targetTf != null ? targetTf.GetInstanceID() : 0));
                }
            }

            return hash;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
                DisposeSharedGpu();
        }

        private static string BuildTopologyKey()
        {
            int draftId = BodyStudioPreviewState.DraftAvatarRoot != null
                ? BodyStudioPreviewState.DraftAvatarRoot.GetInstanceID()
                : 0;
            return (BodyStudioPreviewState.LivePreviewEnabled ? "1|" : "0|")
                + BodyStudioPreviewState.TopologyRevision + "|"
                + draftId;
        }

        private static void OnPreviewStateChanged()
        {
            bool live = BodyStudioPreviewState.LivePreviewEnabled;
            if (PublishedLiveEnabled.Value != live)
                PublishedLiveEnabled.Value = live;

            bool hm = BodyStudioPreviewGPU.HeatmapEnabled;
            if (PublishedHeatmapEnabled.Value != hm)
                PublishedHeatmapEnabled.Value = hm;

            bool poseActive = BodyStudioPreviewState.IsPosePreviewActive;
            bool handledNodes = false;
            if (poseActive != s_lastPosePreviewActive)
            {
                s_lastPosePreviewActive = poseActive;
                handledNodes = true;
                if (s_activeNodes.Count > 0)
                {
                    var snapshot = new BodyStudioPreviewNode[s_activeNodes.Count];
                    s_activeNodes.CopyTo(snapshot);
                    for (int i = 0; i < snapshot.Length; i++)
                    {
                        BodyStudioPreviewNode n = snapshot[i];
                        if (n == null || n.IsDisposed) continue;
                        n.OnFrameGroup();
                    }
                }
            }

            string topo = BuildTopologyKey();
            if (!string.Equals(s_lastTopologyKey, topo, StringComparison.Ordinal))
            {
                s_lastTopologyKey = topo;
                PublishedTopologyKey.Value = topo;
            }
            else if (live && !handledNodes && s_activeNodes.Count > 0)
            {
                var snapshot = new BodyStudioPreviewNode[s_activeNodes.Count];
                s_activeNodes.CopyTo(snapshot);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    BodyStudioPreviewNode n = snapshot[i];
                    if (n != null && !n.IsDisposed) n.OnFrameGroup();
                }
            }

            SceneView.RepaintAll();
        }

        private static void OnHeatmapStateChanged()
        {
            bool hm = BodyStudioPreviewGPU.HeatmapEnabled;
            if (PublishedHeatmapEnabled.Value != hm)
                PublishedHeatmapEnabled.Value = hm;

            if (BodyStudioPreviewState.LivePreviewEnabled && s_activeNodes.Count > 0)
            {
                var snapshot = new BodyStudioPreviewNode[s_activeNodes.Count];
                s_activeNodes.CopyTo(snapshot);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    BodyStudioPreviewNode n = snapshot[i];
                    if (n != null && !n.IsDisposed) n.OnFrameGroup();
                }
            }

            SceneView.RepaintAll();
        }

        private static void DisposeSharedGpu()
        {
            s_topoCheckPending = false;
            s_topoCheckDeadline = 0;
            StopTimerPump();
            if (s_activeNodes.Count > 0)
            {
                var snapshot = new BodyStudioPreviewNode[s_activeNodes.Count];
                s_activeNodes.CopyTo(snapshot);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    BodyStudioPreviewNode n = snapshot[i];
                    if (n != null && !n.IsDisposed) n.ReleaseHeatmapState();
                }
            }
            if (s_gpuSolver != null)
            {
                s_gpuSolver.Dispose();
                s_gpuSolver = null;
            }
        }

        internal static BodyStudioPreviewGPU GetGpuSolver()
        {
            if (s_gpuSolver == null) s_gpuSolver = new BodyStudioPreviewGPU();
            return s_gpuSolver;
        }

        internal static void LogWarningOnce(string msg, Object ctx = null)
        {
            if (string.IsNullOrEmpty(msg) || msg == s_lastWarnedMsg) return;
            s_lastWarnedMsg = msg;
            if (ctx != null) Debug.LogWarning("[lilMCR Body Studio] " + msg, ctx);
            else Debug.LogWarning("[lilMCR Body Studio] " + msg);
        }

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes()
        {
            yield return Toggle;
        }

        public bool IsEnabled(ComputeContext context)
        {
            bool nodeEnabled = context.Observe(Toggle.IsEnabled);
            bool liveEnabled = context.Observe(PublishedLiveEnabled);
            return nodeEnabled && liveEnabled;
        }

        public bool CanEnableRenderers => false;
        public bool StrictRenderGroup => false;

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            var taken = new HashSet<Renderer>();
            var seenAvatars = new HashSet<GameObject>();
            context.Observe(PublishedTopologyKey);

            if (!BodyStudioPreviewState.LivePreviewEnabled)
                return groups.ToImmutable();

            GameObject draftRoot = BodyStudioPreviewState.DraftAvatarRoot;
            BodyStudioDraft draftOverride = BodyStudioPreviewState.DraftOverride;

            foreach (MacaronBodyStudio studio in context.GetComponentsByType<MacaronBodyStudio>())
            {
                if (studio == null || !context.ActiveAndEnabled(studio)) continue;

                Transform rootTf = MacaronCore.FindAvatarRoot(studio.transform);
                GameObject avatarRoot = rootTf != null ? rootTf.gameObject : studio.transform.root.gameObject;
                if (avatarRoot == null || !seenAvatars.Add(avatarRoot)) continue;

                // Keep active draft avatar in group even at default params so reset doesn't teardown proxies
                bool isActiveDraft = draftRoot != null && avatarRoot == draftRoot && draftOverride != null;
                if (!isActiveDraft && !context.Observe(PublishedHeatmapEnabled))
                {
                    bool isDefault = context.Observe(studio, c =>
                        c.IsDefault() && (c.protection == null || Mathf.Abs(c.protection.floorOffsetY) <= BodyStudioBoneResolver.BodyFloorEpsilon),
                        (a, b) => a == b);
                    if (isDefault && BodyStudioBoneResolver.SingleActiveFloor(
                        BodyStudioBoneResolver.FloorMarkers(avatarRoot), out _, avatarRoot) == null) continue;
                }

                AddAvatarGroup(avatarRoot, taken, groups);
            }

            if (draftRoot != null && draftOverride != null && draftRoot.activeInHierarchy && seenAvatars.Add(draftRoot))
            {
                AddAvatarGroup(draftRoot, taken, groups);
            }

            return groups.ToImmutable();
        }

        private static void AddAvatarGroup(
            GameObject avatarRoot,
            HashSet<Renderer> taken,
            ImmutableList<RenderGroup>.Builder groups)
        {
            Transform mcrContainer = MacaronContainer.FindRoot(avatarRoot);
            var renderers = new List<Renderer>();
            foreach (Renderer r in MacaronCore.AvatarRenderers(avatarRoot))
            {
                if (r == null) continue;
                if (mcrContainer != null && r.transform.IsChildOf(mcrContainer)) continue;
                if (string.Equals(r.gameObject.name, "lilMCR_EyeAOGuard_Lid", StringComparison.Ordinal)) continue;
                Mesh m = BodyStudioClothingDetector.GetSharedMesh(r);
                if (m == null || m.vertexCount == 0) continue;
                if (taken.Add(r)) renderers.Add(r);
            }

            if (renderers.Count > 0)
            {
#if LILMCR_NDMF_GROUP_EQUALITY
                groups.Add(RenderGroup.For(renderers).WithData(avatarRoot, (a, b) => a == b));
#else
                groups.Add(RenderGroup.For(renderers).WithData(avatarRoot));
#endif
            }
        }

        public Task<IRenderFilterNode> Instantiate(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            GameObject avatarRoot = group.GetData<GameObject>();
            if (avatarRoot == null)
                return Task.FromResult<IRenderFilterNode>(new BodyStudioPreviewNode(null, null, null));

            var pairs = new List<(Renderer original, Renderer proxy)>();
            var baseMeshes = new Dictionary<Renderer, Mesh>();

            foreach (var (original, proxy) in proxyPairs)
            {
                if (original == null || proxy == null) continue;
                Mesh proxyMesh = UnwrapUpstreamProxyMesh(original, proxy);
                if (proxyMesh == null || proxyMesh.vertexCount == 0) continue;

                context.Observe(original, r => BodyStudioClothingDetector.GetSharedMesh(r), (a, b) => a == b);

                pairs.Add((original, proxy));
                baseMeshes[original] = proxyMesh;
            }

            if (pairs.Count == 0)
                return Task.FromResult<IRenderFilterNode>(new BodyStudioPreviewNode(null, null, null));

            RecordInitialTopologyBaseline(avatarRoot);
            var node = new BodyStudioPreviewNode(avatarRoot, pairs, baseMeshes);
            // A second step would leave the later filters with a copy of the first one, and NDMF would start again.
            if (!s_makingCopies.Contains(avatarRoot)) node.RequestFastInitialPass();
            node.HandOver(context);
            return Task.FromResult<IRenderFilterNode>(node);
        }

        // MA's preview binds the mesh of a bone with a Scale Adjuster to a child of its shadow bone, which carries the scale.
        private static bool IsScaleAdjusterProxy(Transform proxyBone)
        {
            return proxyBone.name.Contains("Scale Adjuster");
        }

        private static bool TryGetSkin(
            Dictionary<Transform, Matrix4x4> adjusterSkins,
            Dictionary<Transform, Matrix4x4> world,
            Transform bone,
            Transform proxyBone,
            out Matrix4x4 m)
        {
            return (adjusterSkins != null && adjusterSkins.TryGetValue(bone, out m) && IsScaleAdjusterProxy(proxyBone))
                || world.TryGetValue(bone, out m);
        }

        internal static void AugmentProxyBoneMappings(
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> postWorld,
            Dictionary<Transform, Matrix4x4> preAdjusterSkins = null,
            Dictionary<Transform, Matrix4x4> postAdjusterSkins = null)
        {
            Dictionary<string, List<Transform>> origByName = null;

            for (int i = 0; i < pairs.Count; i++)
            {
                Renderer origR = pairs[i].original;
                Renderer proxyR = pairs[i].proxy;
                if (origR != null && proxyR != null && origR.transform != proxyR.transform)
                {
                    Transform ot = origR.transform;
                    Transform pt = proxyR.transform;
                    if (!preWorld.ContainsKey(pt) && preWorld.TryGetValue(ot, out Matrix4x4 otPre))
                        preWorld[pt] = otPre;
                    if (!postWorld.ContainsKey(pt) && postWorld.TryGetValue(ot, out Matrix4x4 otPost))
                        postWorld[pt] = otPost;
                }

                if (!(origR is SkinnedMeshRenderer origSmr) || origSmr == null) continue;
                if (!(proxyR is SkinnedMeshRenderer proxySmr) || proxySmr == null) continue;

                Transform[] origBones = origSmr.bones;
                Transform[] proxyBones = proxySmr.bones;
                if (origBones == null || proxyBones == null || proxyBones.Length == 0) continue;

                if (origBones.Length == proxyBones.Length)
                {
                    for (int b = 0; b < proxyBones.Length; b++)
                    {
                        Transform pb = proxyBones[b];
                        Transform ob = origBones[b];
                        if (pb == null || ob == null || pb == ob) continue;
                        if (!preWorld.ContainsKey(pb) && TryGetSkin(preAdjusterSkins, preWorld, ob, pb, out Matrix4x4 preM))
                            preWorld[pb] = preM;
                        if (!postWorld.ContainsKey(pb) && TryGetSkin(postAdjusterSkins, postWorld, ob, pb, out Matrix4x4 postM))
                            postWorld[pb] = postM;
                    }
                }
                else if (origBones.Length > 0)
                {
                    if (origByName == null) origByName = new Dictionary<string, List<Transform>>(StringComparer.Ordinal);
                    else origByName.Clear();

                    for (int b = 0; b < origBones.Length; b++)
                    {
                        Transform ob = origBones[b];
                        if (ob == null || string.IsNullOrEmpty(ob.name)) continue;
                        if (!origByName.TryGetValue(ob.name, out List<Transform> list))
                        {
                            list = new List<Transform>(1);
                            origByName[ob.name] = list;
                        }
                        list.Add(ob);
                    }

                    for (int b = 0; b < proxyBones.Length; b++)
                    {
                        Transform pb = proxyBones[b];
                        if (pb == null || (preWorld.ContainsKey(pb) && postWorld.ContainsKey(pb))) continue;
                        Transform named = IsScaleAdjusterProxy(pb) && pb.parent != null ? pb.parent : pb;
                        if (!origByName.TryGetValue(named.name, out List<Transform> candidates) || candidates.Count == 0)
                            continue;

                        Transform matched = candidates[0];
                        if (candidates.Count > 1 && named.parent != null)
                        {
                            string pName = named.parent.name;
                            for (int c = 0; c < candidates.Count; c++)
                            {
                                if (candidates[c].parent != null && string.Equals(candidates[c].parent.name, pName, StringComparison.Ordinal))
                                {
                                    matched = candidates[c];
                                    break;
                                }
                            }
                        }
                        if (matched == pb) continue;
                        if (!preWorld.ContainsKey(pb) && TryGetSkin(preAdjusterSkins, preWorld, matched, pb, out Matrix4x4 preM))
                            preWorld[pb] = preM;
                        if (!postWorld.ContainsKey(pb) && TryGetSkin(postAdjusterSkins, postWorld, matched, pb, out Matrix4x4 postM))
                            postWorld[pb] = postM;
                    }
                }
            }
        }

        internal static void AugmentProxySingleMapping(
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Transform, Matrix4x4> worldMap,
            Dictionary<Transform, Matrix4x4> adjusterSkins = null)
        {
            if (pairs == null || worldMap == null) return;
            Dictionary<string, List<Transform>> origByName = null;

            for (int i = 0; i < pairs.Count; i++)
            {
                if (!(pairs[i].original is SkinnedMeshRenderer origSmr) || origSmr == null) continue;
                if (!(pairs[i].proxy is SkinnedMeshRenderer proxySmr) || proxySmr == null) continue;

                Transform[] origBones = origSmr.bones;
                Transform[] proxyBones = proxySmr.bones;
                if (origBones == null || proxyBones == null || proxyBones.Length == 0) continue;

                if (origBones.Length == proxyBones.Length)
                {
                    for (int b = 0; b < proxyBones.Length; b++)
                    {
                        Transform pb = proxyBones[b];
                        Transform ob = origBones[b];
                        if (pb == null || ob == null || pb == ob) continue;
                        if (!worldMap.ContainsKey(pb) && TryGetSkin(adjusterSkins, worldMap, ob, pb, out Matrix4x4 m))
                            worldMap[pb] = m;
                    }
                }
                else if (origBones.Length > 0)
                {
                    if (origByName == null) origByName = new Dictionary<string, List<Transform>>(StringComparer.Ordinal);
                    else origByName.Clear();

                    for (int b = 0; b < origBones.Length; b++)
                    {
                        Transform ob = origBones[b];
                        if (ob == null || string.IsNullOrEmpty(ob.name)) continue;
                        if (!origByName.TryGetValue(ob.name, out List<Transform> list))
                        {
                            list = new List<Transform>(1);
                            origByName[ob.name] = list;
                        }
                        list.Add(ob);
                    }

                    for (int b = 0; b < proxyBones.Length; b++)
                    {
                        Transform pb = proxyBones[b];
                        if (pb == null || worldMap.ContainsKey(pb)) continue;
                        Transform named = IsScaleAdjusterProxy(pb) && pb.parent != null ? pb.parent : pb;
                        if (!origByName.TryGetValue(named.name, out List<Transform> candidates) || candidates.Count == 0)
                            continue;

                        Transform matched = candidates[0];
                        if (candidates.Count > 1 && named.parent != null)
                        {
                            string pName = named.parent.name;
                            for (int c = 0; c < candidates.Count; c++)
                            {
                                if (candidates[c].parent != null && string.Equals(candidates[c].parent.name, pName, StringComparison.Ordinal))
                                {
                                    matched = candidates[c];
                                    break;
                                }
                            }
                        }
                        if (matched == pb) continue;
                        if (TryGetSkin(adjusterSkins, worldMap, matched, pb, out Matrix4x4 m))
                            worldMap[pb] = m;
                    }
                }
            }
        }
    }

    /// <summary>A key made of numbers: the same string instance is returned as long as they do not change.</summary>
    internal sealed class NumberKey
    {
        private int[] _numbers = new int[192];
        private int[] _last = new int[192];
        private int _count;
        private int _lastCount;
        private string _text;

        internal void Begin() { _count = 0; }

        internal void Add(int v)
        {
            if (_count == _numbers.Length) Array.Resize(ref _numbers, _count * 2);
            _numbers[_count++] = v;
        }

        internal void AddRounded(float v) { Add(Mathf.RoundToInt(v * 100000f)); }

        internal void AddRounded(SymmetricFloat s)
        {
            AddRounded(s.EffectiveLeft);
            AddRounded(s.EffectiveRight);
        }

        internal string End()
        {
            bool same = _text != null && _count == _lastCount;
            for (int i = 0; same && i < _count; i++) same = _numbers[i] == _last[i];
            if (same) return _text;

            var sb = new StringBuilder(_count * 4);
            for (int i = 0; i < _count; i++) sb.Append(_numbers[i]).Append('|');
            _text = sb.ToString();
            (_numbers, _last) = (_last, _numbers);
            _lastCount = _count;
            return _text;
        }
    }

    internal sealed class BodyStudioPreviewNode : IRenderFilterNode
    {
        private enum OutputKind { Default, Skeleton, Cloth, ClothHeatmap }

        /// <summary>What the applied mesh of a renderer was made from.</summary>
        private readonly struct OutputKey : IEquatable<OutputKey>
        {
            private readonly OutputKind _kind;
            private readonly string _skeleton;
            private readonly string _cloth;
            private readonly int _shapes;

            internal OutputKey(OutputKind kind, string skeleton, string cloth = null, int shapes = 0)
            {
                _kind = kind;
                _skeleton = skeleton;
                _cloth = cloth;
                _shapes = shapes;
            }

            public bool Equals(OutputKey o)
            {
                return _kind == o._kind && _shapes == o._shapes
                    && string.Equals(_skeleton, o._skeleton, StringComparison.Ordinal)
                    && string.Equals(_cloth, o._cloth, StringComparison.Ordinal);
            }
        }

        /// <summary>Everything the bone matrices depend on.</summary>
        private struct MatrixKey
        {
            internal string Params;
            internal int Pose;
            internal int Objects;
            internal int ActiveMask;
            internal int FootShapes;
            internal float MarkerHeight;
            internal bool MarkerConflict;
            internal bool PosePreview;

            internal bool Same(in MatrixKey o)
            {
                return Pose == o.Pose && Objects == o.Objects && ActiveMask == o.ActiveMask && FootShapes == o.FootShapes
                    && MarkerHeight.Equals(o.MarkerHeight) && MarkerConflict == o.MarkerConflict
                    && PosePreview == o.PosePreview && string.Equals(Params, o.Params, StringComparison.Ordinal);
            }
        }

        private struct LocalPose
        {
            internal Vector3 Position;
            internal Quaternion Rotation;
            internal Vector3 Scale;

            internal static LocalPose Read(Transform t)
            {
                var pose = new LocalPose { Scale = t.localScale };
                t.GetLocalPositionAndRotation(out pose.Position, out pose.Rotation);
                return pose;
            }

            internal bool Same(in LocalPose o)
            {
                return Position.Equals(o.Position) && Rotation.Equals(o.Rotation) && Scale.Equals(o.Scale)
                    || Near(Position - o.Position) && Near(Scale - o.Scale)
                        && Near(new Vector3(Rotation.x - o.Rotation.x, Rotation.y - o.Rotation.y, Rotation.z - o.Rotation.z))
                        && Mathf.Abs(Rotation.w - o.Rotation.w) < Noise;
            }

            // A constraint that runs in edit mode can write a slightly different value in every frame.
            private const float Noise = 1e-6f;

            private static bool Near(Vector3 d)
            {
                return Mathf.Abs(d.x) < Noise && Mathf.Abs(d.y) < Noise && Mathf.Abs(d.z) < Noise;
            }
        }

        private const double CopySettleSeconds = 0.15;

        private const double ClothBsDebounceSeconds = 0.15;
        private const double InitialRefineDelaySeconds = 0.15;

        private readonly GameObject _avatarRoot;
        private List<(Renderer original, Renderer proxy)> _pairs;
        private readonly Dictionary<Renderer, int> _origToPairIdx = new Dictionary<Renderer, int>();
        private readonly Dictionary<Renderer, Mesh> _baseProxyMeshes;
        private readonly Dictionary<Renderer, Mesh> _outputs = new Dictionary<Renderer, Mesh>();
        private readonly Dictionary<Renderer, OutputKey> _appliedRendererHash = new Dictionary<Renderer, OutputKey>();
        private readonly List<Mesh> _created = new List<Mesh>();
        private readonly List<Renderer> _cachedBodyRenderers = new List<Renderer>();
        private readonly HashSet<Renderer> _cachedClothTargetSet = new HashSet<Renderer>();
        private readonly Dictionary<Renderer, List<(Transform bone, Transform target)>> _linkedClothBones
            = new Dictionary<Renderer, List<(Transform bone, Transform target)>>();
        private readonly Dictionary<Renderer, int> _appliedClothBsByOrig = new Dictionary<Renderer, int>();
        private readonly Dictionary<Renderer, int> _appliedNonClothBsByOrig = new Dictionary<Renderer, int>();
        private readonly Dictionary<Renderer, int> _rawClothBsScratch = new Dictionary<Renderer, int>();
        private readonly List<Renderer> _proxyResolveScratch = new List<Renderer>(2);
        private readonly Dictionary<Mesh, int> _poseBindposeAppliedRev = new Dictionary<Mesh, int>();
        private readonly Dictionary<Renderer, Mesh> _poseStaticOutputs = new Dictionary<Renderer, Mesh>();
        private readonly Dictionary<Renderer, int> _poseStaticAppliedRev = new Dictionary<Renderer, int>();
        private readonly Dictionary<Renderer, Material[]> _proxyUpstreamMaterials = new Dictionary<Renderer, Material[]>();
        private readonly HashSet<Renderer> _activeHeatmapOrigSet = new HashSet<Renderer>();
        private readonly HashSet<Mesh> _meshesWithHeatmapUv = new HashSet<Mesh>();
        private readonly List<Material> _matScratch = new List<Material>(8);
        private readonly List<Vector2> _uvRestoreScratch = new List<Vector2>();
        private Material _heatmapMaterial;
        private bool _lastHeatmapEnabled;
        private bool _hadMaterialAspectChange;
        private bool _reportMaterialAspectOnce;
        private Dictionary<Transform, Matrix4x4> _cachedPreWorld;
        private Dictionary<Transform, Matrix4x4> _cachedPostWorld;
        private Dictionary<Transform, Matrix4x4> _cachedDeformedRestWorld;
        private bool _cachedMatricesValid;
        private MatrixKey _cachedMatrixKey;
        private readonly NumberKey _paramKey = new NumberKey();
        private readonly NumberKey _clothKey = new NumberKey();
        private string _skeletonKeyParams;
        private int _skeletonKeyPose;
        private int _skeletonKeyFloor;
        private string _skeletonKey;
        // What the avatar consists of; rebuilt when the pairs, the bone map or the topology change.
        private List<(Renderer original, Renderer proxy)> _structurePairs;
        private BodyBoneMap _structureMap;
        private int _structureTopology;
        private int _structureBinding;
        private readonly HashSet<Renderer> _footRenderers = new HashSet<Renderer>();
        // Renderers that follow their own transform instead of bones.
        private readonly HashSet<Renderer> _rigidRenderers = new HashSet<Renderer>();
        // The bones and their parents come first (_boneCount), then the transforms of the renderers only.
        private Transform[] _posedTransforms = Array.Empty<Transform>();
        private int _boneCount;
        private LocalPose[] _poses = Array.Empty<LocalPose>();
        private Vector3 _rootScale;
        private int _poseRevision;
        private int _objectRevision;
        private Component[] _scaleAdjusters = Array.Empty<Component>();
        private readonly PublishedValue<int> _copyRequest = new PublishedValue<int>(0, "lilMCR Body Studio copies");
        // The meshes changed after the later filters copied them.
        private bool _copiesStale;
        private bool _copySeen;
        private double _copyCheckAt;
        // NDMF makes the later filters right after the next frame group.
        private bool _handingOver;
        private int _cachedFloorKey;
        private Component[] _floorMarkers;
        private int _floorTopology = -1;
        private int _lastActiveMaskHash;
        private string _lastSkeletonHash;
        private string _lastClothConfigHash;
        private int _appliedBodyBsHash;
        private int _lastAppliedClothBsHash;
        private int _pendingClothBsHash;
        private double _pendingClothBsAt;
        private double _pendingRefinementAt;
        private bool _fastInitialPass;
        private bool _cachedClassificationValid;
        private bool _disposed;

        internal bool IsDisposed => _disposed;

        internal double NextPendingTimerAt
        {
            get
            {
                double next = _pendingRefinementAt;
                if (_pendingClothBsAt > 0 && (next <= 0 || _pendingClothBsAt < next)) next = _pendingClothBsAt;
                return next;
            }
        }

        internal void RequestFastInitialPass()
        {
            _fastInitialPass = true;
        }

        internal void HandOver(ComputeContext context)
        {
            context?.Observe(_copyRequest);
            BodyStudioPreviewFilter.s_makingCopies.Remove(_avatarRoot);
            _handingOver = true;
        }

        internal void InvalidateAppliedHashes()
        {
            _appliedRendererHash.Clear();
        }

        public BodyStudioPreviewNode(
            GameObject avatarRoot,
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Renderer, Mesh> baseProxyMeshes)
        {
            _avatarRoot = avatarRoot;
            _pairs = pairs;
            _baseProxyMeshes = baseProxyMeshes;
            RebuildPairIndex();
            BodyStudioPreviewFilter.RegisterActiveNode(this);
        }

        private void RebuildPairIndex()
        {
            _origToPairIdx.Clear();
            if (_pairs == null) return;
            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                if (orig != null) _origToPairIdx[orig] = i;
            }
        }

        public RenderAspects WhatChanged =>
            (BodyStudioPreviewGPU.HeatmapEnabled || _lastHeatmapEnabled || _hadMaterialAspectChange || _reportMaterialAspectOnce)
                ? (RenderAspects.Mesh | RenderAspects.Material)
                : RenderAspects.Mesh;

        public Task<IRenderFilterNode> Refresh(
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context,
            RenderAspects updatedAspects)
        {
            if ((updatedAspects & RenderAspects.Mesh) != 0 || _pairs == null || _baseProxyMeshes == null || proxyPairs == null)
                return Task.FromResult<IRenderFilterNode>(null);

            if (!BodyStudioPreviewGPU.HeatmapEnabled && !_lastHeatmapEnabled)
            {
                _reportMaterialAspectOnce = _hadMaterialAspectChange;
                _hadMaterialAspectChange = false;
            }

            if ((updatedAspects & RenderAspects.Material) != 0 && _proxyUpstreamMaterials.Count > 0)
            {
                RestoreAllProxyHeatmapMaterialsOnly();
            }

            var nextPairs = new List<(Renderer original, Renderer proxy)>();
            var nextProxies = new HashSet<Renderer>();
            var nextOrigSet = new HashSet<Renderer>();
            var oldProxyByOrig = new Dictionary<Renderer, Renderer>(_pairs.Count);
            for (int i = 0; i < _pairs.Count; i++)
            {
                if (_pairs[i].original != null) oldProxyByOrig[_pairs[i].original] = _pairs[i].proxy;
            }
            HashSet<Mesh> createdSet = _created.Count > 0 ? new HashSet<Mesh>(_created) : null;

            HashSet<Mesh> poseStaticSet = _poseStaticOutputs.Count > 0 ? new HashSet<Mesh>(_poseStaticOutputs.Values) : null;
            foreach (var (original, proxy) in proxyPairs)
            {
                if (original == null || proxy == null) continue;
                if (!_baseProxyMeshes.TryGetValue(original, out Mesh baseMesh) || baseMesh == null)
                    return Task.FromResult<IRenderFilterNode>(null);

                Mesh proxyMesh = BodyStudioClothingDetector.GetSharedMesh(proxy);
                bool ownedByNode = proxyMesh != null
                    && ((createdSet != null && createdSet.Contains(proxyMesh))
                        || (poseStaticSet != null && poseStaticSet.Contains(proxyMesh)));
                if (proxyMesh != null && !ownedByNode)
                {
                    proxyMesh = BodyStudioPreviewFilter.UnwrapUpstreamProxyMesh(original, proxy);
                }
                if (proxyMesh == null || proxyMesh.vertexCount == 0)
                    return Task.FromResult<IRenderFilterNode>(null);

                if (proxyMesh != baseMesh && !ownedByNode)
                    return Task.FromResult<IRenderFilterNode>(null);

                context?.Observe(original, r => BodyStudioClothingDetector.GetSharedMesh(r), (a, b) => a == b);

                if (oldProxyByOrig.TryGetValue(original, out Renderer prevProxy) && prevProxy != proxy)
                {
                    RestoreSingleProxyHeatmapMaterial(prevProxy);
                    if (prevProxy != null) BodyStudioPreviewGPU.RemoveRendererHeatmapStats(prevProxy.GetInstanceID());
                    _appliedRendererHash.Remove(original);
                }

                nextPairs.Add((original, proxy));
                nextProxies.Add(proxy);
                nextOrigSet.Add(original);
            }

            if (nextPairs.Count == 0)
                return Task.FromResult<IRenderFilterNode>(null);

            // Restore any replaced proxy that still references a mesh owned by this node
            // without touching BlendShape weights (preserve upstream nodes such as FaceFix).
            if (createdSet != null || poseStaticSet != null)
            {
                for (int i = 0; i < _pairs.Count; i++)
                {
                    Renderer oldOrig = _pairs[i].original;
                    Renderer oldProxy = _pairs[i].proxy;
                    if (oldOrig == null || oldProxy == null || nextProxies.Contains(oldProxy)) continue;
                    RestoreSingleProxyHeatmapMaterial(oldProxy);
                    BodyStudioPreviewGPU.RemoveRendererHeatmapStats(oldProxy.GetInstanceID());
                    Mesh cur = BodyStudioClothingDetector.GetSharedMesh(oldProxy);
                    bool owned = cur != null
                        && ((createdSet != null && createdSet.Contains(cur))
                            || (poseStaticSet != null && poseStaticSet.Contains(cur)));
                    if (owned)
                    {
                        Mesh restore = _baseProxyMeshes.TryGetValue(oldOrig, out Mesh oldBase) && oldBase != null
                            ? oldBase
                            : BodyStudioClothingDetector.GetSharedMesh(oldOrig);
                        if (restore != null)
                            BodyStudioClothingDetector.SetSharedMesh(oldProxy, restore);
                    }
                }
            }

            var staleOrigs = new List<Renderer>();
            foreach (Renderer key in _appliedRendererHash.Keys)
                if (key == null || !nextOrigSet.Contains(key)) staleOrigs.Add(key);
            for (int i = 0; i < staleOrigs.Count; i++)
                _appliedRendererHash.Remove(staleOrigs[i]);

            staleOrigs.Clear();
            foreach (Renderer key in _outputs.Keys)
                if (key == null || !nextOrigSet.Contains(key)) staleOrigs.Add(key);
            for (int i = 0; i < staleOrigs.Count; i++)
                _outputs.Remove(staleOrigs[i]);

            staleOrigs.Clear();
            foreach (Renderer key in _baseProxyMeshes.Keys)
                if (key == null || !nextOrigSet.Contains(key)) staleOrigs.Add(key);
            for (int i = 0; i < staleOrigs.Count; i++)
                _baseProxyMeshes.Remove(staleOrigs[i]);

            if (_created.Count > 0)
            {
                var liveOutputs = new HashSet<Mesh>();
                foreach (var kv in _outputs)
                {
                    if (kv.Value != null) liveOutputs.Add(kv.Value);
                }
                for (int i = _created.Count - 1; i >= 0; i--)
                {
                    Mesh cm = _created[i];
                    if (cm == null)
                    {
                        _created.RemoveAt(i);
                    }
                    else if (!liveOutputs.Contains(cm))
                    {
                        _created.RemoveAt(i);
                        _poseBindposeAppliedRev.Remove(cm);
                        _meshesWithHeatmapUv.Remove(cm);
                        BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(cm);
                        Object.DestroyImmediate(cm);
                    }
                }
            }

            staleOrigs.Clear();
            foreach (Renderer key in _poseStaticOutputs.Keys)
                if (key == null || !nextOrigSet.Contains(key)) staleOrigs.Add(key);
            for (int i = 0; i < staleOrigs.Count; i++)
            {
                Renderer k = staleOrigs[i];
                if (_poseStaticOutputs.TryGetValue(k, out Mesh sm) && sm != null)
                {
                    _meshesWithHeatmapUv.Remove(sm);
                    BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(sm);
                    Object.DestroyImmediate(sm);
                }
                _poseStaticOutputs.Remove(k);
                _poseStaticAppliedRev.Remove(k);
            }

            _cachedMatricesValid = false;
            _pairs = nextPairs;
            RebuildPairIndex();
            HandOver(context);
            return Task.FromResult<IRenderFilterNode>(this);
        }

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (_copiesStale && _copyCheckAt <= 0)
            {
                _copyCheckAt = EditorApplication.timeSinceStartup + CopySettleSeconds;
                BodyStudioPreviewFilter.EnsureTimerPump();
            }
            ShowOutput(original, proxy);
        }

        private void ShowOutput(Renderer original, Renderer proxy)
        {
            if (original == null || proxy == null) return;
            if (_origToPairIdx.TryGetValue(original, out int pIdx) && _pairs[pIdx].proxy != proxy)
            {
                Renderer oldProxy = _pairs[pIdx].proxy;
                RestoreSingleProxyHeatmapMaterial(oldProxy);
                if (oldProxy != null) BodyStudioPreviewGPU.RemoveRendererHeatmapStats(oldProxy.GetInstanceID());
                _pairs[pIdx] = (original, proxy);
            }
            if (BodyStudioPreviewState.IsPosePreviewActive
                && BodyStudioPosePreview.ActiveAvatar == _avatarRoot
                && !(original is SkinnedMeshRenderer))
            {
                if (_poseStaticOutputs.TryGetValue(original, out Mesh staticPoseMesh) && staticPoseMesh != null)
                {
                    BodyStudioClothingDetector.SetSharedMesh(proxy, staticPoseMesh);
                }
                else if (_outputs.TryGetValue(original, out Mesh outPoseMesh) && outPoseMesh != null)
                {
                    BodyStudioClothingDetector.SetSharedMesh(proxy, outPoseMesh);
                }
                else if (_baseProxyMeshes != null && _baseProxyMeshes.TryGetValue(original, out Mesh baseMesh) && baseMesh != null)
                {
                    BodyStudioClothingDetector.SetSharedMesh(proxy, baseMesh);
                }
                SyncProxyHeatmapMaterial(original, proxy);
                return;
            }
            if (_outputs.TryGetValue(original, out Mesh mesh) && mesh != null)
            {
                BodyStudioClothingDetector.SetSharedMesh(proxy, mesh);
            }
            SyncProxyHeatmapMaterial(original, proxy);
        }

        private void SyncLivePrimaryProxies()
        {
            if (_pairs == null) return;
            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                Renderer proxy = _pairs[i].proxy;
                if (orig == null || !orig.enabled || !orig.gameObject.activeInHierarchy) continue;
                if (proxy != null && proxy.enabled && proxy.gameObject.activeInHierarchy) continue;
                int count = MacaronCore.ResolvePreviewRenderers(orig, _proxyResolveScratch);
                if (count == 1 && _proxyResolveScratch[0] != null && _proxyResolveScratch[0] != proxy)
                {
                    RestoreSingleProxyHeatmapMaterial(proxy);
                    if (proxy != null) BodyStudioPreviewGPU.RemoveRendererHeatmapStats(proxy.GetInstanceID());
                    _pairs[i] = (orig, _proxyResolveScratch[0]);
                }
                _proxyResolveScratch.Clear();
            }
        }

        public void OnFrameGroup()
        {
            // Outside a camera frame the proxies still have the meshes of the last one; what follows replaces them.
            if (_copiesStale && !_copySeen && !_disposed) _copySeen = ShowsCopy();
            UpdateMeshes();
            if (_handingOver)
            {
                _handingOver = false;
                ForgetStaleCopies();
            }
        }

        private void UpdateMeshes()
        {
            if (_disposed || _avatarRoot == null || _pairs == null || _pairs.Count == 0 || _baseProxyMeshes == null) return;

            SyncLivePrimaryProxies();
            bool posePreviewForAvatar = BodyStudioPreviewState.IsPosePreviewActive
                && BodyStudioPosePreview.ActiveAvatar == _avatarRoot;
            bool poseChanged = false;
            if (!posePreviewForAvatar && (_poseBindposeAppliedRev.Count > 0 || _poseStaticOutputs.Count > 0))
            {
                poseChanged = RestoreAllPoseBindposes();
            }

            BodyStudioDraft draft = BodyStudioPreviewState.GetDraftOverrideFor(_avatarRoot);
            MacaronBodyStudio studio = draft == null ? BodyStudioBoneResolver.FindActiveStudio(_avatarRoot) : null;
            if (draft == null && studio == null) return;

            BodyMainParams activeMain = draft != null ? draft.main : studio.main;
            BodyFineParams activeFine = draft != null ? draft.fine : studio.fine;
            BodyProtectionSettings activeProtection = (draft != null ? draft.protection : studio.protection) ?? BodyProtectionSettings.Default();
            BodyClothSettings activeCloth = (draft != null ? draft.cloth : studio.cloth) ?? BodyClothSettings.Default();
            bool clothPreviewOn = BodyStudioPreviewState.ClothPreviewEnabled && activeCloth.enabled;
            bool heatmapOn = BodyStudioPreviewGPU.HeatmapEnabled;
            bool needClothEval = clothPreviewOn || heatmapOn;
            bool respectShapes = clothPreviewOn
                ? activeCloth.respectActiveBlendShapes
                : (heatmapOn && activeCloth.respectActiveBlendShapes);

            int activeMaskHash = ComputeActivePairsMaskHash(_pairs);
            if (activeMaskHash != _lastActiveMaskHash)
            {
                _lastActiveMaskHash = activeMaskHash;
                _cachedClassificationValid = false;
            }

            BodyBoneMap boneMap = BodyStudioBoneResolver.Resolve(_avatarRoot);
            bool poseMoved = SyncStructure(boneMap);
            bool allowOblique = BodyStudioBoneResolver.IsStaticObliqueAllowed(_avatarRoot, activeProtection, studio);
            bool inGameToggle = BodyStudioBoneResolver.HasInGameToggle(_avatarRoot, studio);
            string skeletonParamHash = ComputeSkeletonParamHash(in activeMain, in activeFine, activeProtection, allowOblique, inGameToggle);
            string clothConfigHash = clothPreviewOn || heatmapOn ? ComputeClothConfigHash(activeCloth, clothPreviewOn) : "OFF";

            double now = EditorApplication.timeSinceStartup;
            bool isFastPass = _fastInitialPass;
            if (isFastPass) _fastInitialPass = false;

            if (_floorMarkers == null || _floorTopology != BodyStudioPreviewState.TopologyRevision)
            {
                _floorMarkers = BodyStudioBoneResolver.FloorMarkers(_avatarRoot);
                _floorTopology = BodyStudioPreviewState.TopologyRevision;
            }
            var floor = BodyStudioBoneResolver.PreviewFloor(_avatarRoot, _floorMarkers);
            bool hasFloorOffset = !floor.Conflict &&
                (Mathf.Abs(activeProtection.floorOffsetY) > BodyStudioBoneResolver.BodyFloorEpsilon ||
                 Mathf.Abs(floor.MarkerHeight) > BodyStudioBoneResolver.FloorShiftEpsilon);
            bool isDefault = (draft != null ? draft.IsDefault() : studio.IsDefault()) && !hasFloorOffset;

            if (isDefault && !heatmapOn)
            {
                ReleaseHeatmapState();
                ClearHeatmapUvsOnRetainedMeshes();
                ClearNodeRendererHeatmapStats();
                bool defaultChanged = !string.Equals(_lastSkeletonHash, skeletonParamHash, StringComparison.Ordinal);
                bool defaultRefineDue = _pendingRefinementAt > 0 && now >= _pendingRefinementAt;
                if (defaultRefineDue) _pendingRefinementAt = 0;

                if (!defaultChanged && !defaultRefineDue && _created.Count == 0 && _appliedRendererHash.Count == _pairs.Count)
                    return;

                bool hadCustomMeshes = _created.Count > 0;
                var oldMeshes = new List<Mesh>(_created);
                bool anyRestored = RestoreAllPoseBindposes() || poseChanged || hadCustomMeshes;
                _outputs.Clear();
                _appliedRendererHash.Clear();
                _appliedClothBsByOrig.Clear();
                _appliedNonClothBsByOrig.Clear();
                _created.Clear();
                _cachedBodyRenderers.Clear();
                _cachedClothTargetSet.Clear();
                _cachedPreWorld = null;
                _cachedPostWorld = null;
                _cachedDeformedRestWorld = null;
                _cachedMatricesValid = false;
                _cachedClassificationValid = false;
                _lastSkeletonHash = skeletonParamHash;
                _lastClothConfigHash = clothConfigHash;
                _appliedBodyBsHash = 0;
                _lastAppliedClothBsHash = 0;
                _pendingClothBsAt = 0;
                _pendingRefinementAt = 0;

                for (int i = 0; i < _pairs.Count; i++)
                {
                    Renderer orig = _pairs[i].original;
                    Renderer proxy = _pairs[i].proxy;
                    if (orig == null || proxy == null) continue;
                    if (_baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) && baseMesh != null)
                    {
                        _outputs[orig] = baseMesh;
                        _appliedRendererHash[orig] = new OutputKey(OutputKind.Default, skeletonParamHash);
                        if (BodyStudioClothingDetector.GetSharedMesh(proxy) != baseMesh)
                        {
                            BodyStudioClothingDetector.SetSharedMesh(proxy, baseMesh);
                            anyRestored = true;
                        }
                    }
                }
                if (anyRestored) NotifyMeshesChanged();

                for (int i = 0; i < oldMeshes.Count; i++)
                {
                    if (oldMeshes[i] != null)
                    {
                        _meshesWithHeatmapUv.Remove(oldMeshes[i]);
                        BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(oldMeshes[i]);
                        Object.DestroyImmediate(oldMeshes[i]);
                    }
                }
                if (defaultRefineDue) SceneView.RepaintAll();
                return;
            }

            // Evaluate pre/post bone matrices & quantized floor shift key prior to building needUpdate so
            // enabling high-heel/shoe renderers updates Face, Hair, and Body in lockstep (zero head-body detachment).
            var matrixKey = new MatrixKey { Params = skeletonParamHash, ActiveMask = activeMaskHash, PosePreview = posePreviewForAvatar };
            if (posePreviewForAvatar)
            {
                matrixKey.Pose = BodyStudioPosePreview.RestPoseRevision;
                if (_cachedPreWorld == null || _cachedPostWorld == null || _cachedDeformedRestWorld == null
                    || !_cachedMatricesValid || !matrixKey.Same(in _cachedMatrixKey))
                {
                    IReadOnlyDictionary<Transform, Matrix4x4> restSrc = BodyStudioPosePreview.RestWorldMatrices;
                    IReadOnlyDictionary<Transform, Matrix4x4> postSrc = BodyStudioPosePreview.PostRestWorldMatrices;
                    IReadOnlyDictionary<Transform, Matrix4x4> defRestSrc = BodyStudioPosePreview.DeformedRestWorldMatrices;
                    _cachedPreWorld = CopyMatrixDict(restSrc);
                    _cachedPostWorld = CopyMatrixDict(postSrc);
                    _cachedDeformedRestWorld = CopyMatrixDict(defRestSrc);
                    BodyStudioPreviewFilter.AugmentProxyBoneMappings(_pairs, _cachedPreWorld, _cachedPostWorld,
                        BodyStudioBoneResolver.ScaleAdjusterSkins(_scaleAdjusters, null, _cachedPreWorld),
                        BodyStudioBoneResolver.ScaleAdjusterSkins(_scaleAdjusters, BodyStudioPosePreview.BoneTargets, _cachedPostWorld));
                    BodyStudioPreviewFilter.AugmentProxySingleMapping(_pairs, _cachedDeformedRestWorld,
                        BodyStudioBoneResolver.ScaleAdjusterSkins(_scaleAdjusters, null, _cachedDeformedRestWorld));
                    _cachedFloorKey = Mathf.RoundToInt(BodyStudioPosePreview.FloorDeltaY * 10000f);
                    _cachedMatrixKey = matrixKey;
                    _cachedMatricesValid = true;
                }
            }
            else
            {
                poseMoved |= SyncPose();
                matrixKey.Pose = _poseRevision;
                matrixKey.Objects = _objectRevision;
                matrixKey.FootShapes = activeProtection.floorProtection
                    ? ComputeFootRenderersBlendShapeHash(_pairs, _baseProxyMeshes, _footRenderers)
                    : 0;
                matrixKey.MarkerHeight = floor.MarkerHeight;
                matrixKey.MarkerConflict = floor.Conflict;
                if (_cachedPreWorld == null || _cachedPostWorld == null
                    || !_cachedMatricesValid || !matrixKey.Same(in _cachedMatrixKey))
                {
                    List<BodyBoneTransformTarget> targets = BodyStudioBoneResolver.ComputeBoneTargets(
                        _avatarRoot, boneMap, in activeMain, in activeFine, allowOblique);
                    BodyStudioBoneResolver.AddAttachedTargets(_avatarRoot, boneMap, activeProtection, targets);
                    BodyStudioBoneResolver.ComputePrePostBoneMatricesInternal(
                        _avatarRoot,
                        boneMap,
                        in activeMain,
                        in activeFine,
                        in activeProtection,
                        out _cachedPreWorld,
                        out _cachedPostWorld,
                        out float yBefore,
                        out float yAfter, floor, targets);
                    BodyStudioPreviewFilter.AugmentProxyBoneMappings(_pairs, _cachedPreWorld, _cachedPostWorld,
                        BodyStudioBoneResolver.ScaleAdjusterSkins(_scaleAdjusters, null, _cachedPreWorld),
                        BodyStudioBoneResolver.ScaleAdjusterSkins(_scaleAdjusters, targets, _cachedPostWorld));
                    float effectiveFloorDelta = floor.FloorDeltaY(activeProtection, yBefore, yAfter);
                    _cachedFloorKey = Mathf.RoundToInt(effectiveFloorDelta * 10000f);
                    _cachedMatrixKey = matrixKey;
                    _cachedMatricesValid = true;
                }

                if (poseMoved)
                {
                    // While a bone is being dragged, follow it with the skeleton only and do the slow part once it stops.
                    if (needClothEval) isFastPass = true;
                }
            }

            if (_skeletonKey == null || _skeletonKeyPose != _poseRevision || _skeletonKeyFloor != _cachedFloorKey
                || !string.Equals(_skeletonKeyParams, skeletonParamHash, StringComparison.Ordinal))
            {
                _skeletonKeyParams = skeletonParamHash;
                _skeletonKeyPose = _poseRevision;
                _skeletonKeyFloor = _cachedFloorKey;
                _skeletonKey = skeletonParamHash + "P" + _poseRevision + "|F" + _cachedFloorKey;
            }
            string skeletonHash = _skeletonKey;
            bool skeletonChanged = !string.Equals(_lastSkeletonHash, skeletonHash, StringComparison.Ordinal);
            bool clothConfigChanged = !string.Equals(_lastClothConfigHash, clothConfigHash, StringComparison.Ordinal);
            bool refineDue = _pendingRefinementAt > 0 && now >= _pendingRefinementAt;
            if (refineDue) _pendingRefinementAt = 0;
            if (isFastPass && needClothEval)
            {
                _pendingRefinementAt = now + InitialRefineDelaySeconds;
                BodyStudioPreviewFilter.EnsureTimerPump();
            }
            else if (skeletonChanged && _pendingRefinementAt > 0)
            {
                _pendingRefinementAt = 0;
            }

            if (isFastPass)
            {
                _cachedBodyRenderers.Clear();
                _cachedClothTargetSet.Clear();
                _cachedClassificationValid = false;
            }
            else if (needClothEval && (!_cachedClassificationValid || clothConfigChanged))
            {
                RefreshClothingClassification(activeCloth);
            }
            else if (!needClothEval)
            {
                _cachedBodyRenderers.Clear();
                _cachedClothTargetSet.Clear();
                _cachedClassificationValid = true;
            }

            int rawBodyBsHash = 0;
            int combinedBsHash = 0;
            bool committedClothBs = false;
            _rawClothBsScratch.Clear();
            if (!isFastPass && _cachedBodyRenderers.Count > 0 && _cachedClothTargetSet.Count > 0)
            {
                rawBodyBsHash = respectShapes
                    ? ComputeBodyBlendShapeHash(_cachedBodyRenderers, _origToPairIdx, _pairs, _baseProxyMeshes)
                    : 0;
                combinedBsHash = rawBodyBsHash;
                foreach (Renderer cr in _cachedClothTargetSet)
                {
                    if (cr == null || !cr.gameObject.activeInHierarchy || !cr.enabled) continue;
                    int cHash = AccumulateRendererBlendShapeHash(17, cr, _origToPairIdx, _pairs, _baseProxyMeshes);
                    _rawClothBsScratch[cr] = cHash;
                    combinedBsHash = unchecked(combinedBsHash * 31 ^ (cr.GetInstanceID() * 17) ^ cHash);
                }
            }

            if (skeletonChanged || clothConfigChanged || isFastPass || refineDue)
            {
                _appliedBodyBsHash = rawBodyBsHash;
                _appliedClothBsByOrig.Clear();
                foreach (var kv in _rawClothBsScratch) _appliedClothBsByOrig[kv.Key] = kv.Value;
                _lastAppliedClothBsHash = combinedBsHash;
                _pendingClothBsAt = 0;
            }
            else if (combinedBsHash != _lastAppliedClothBsHash)
            {
                if (_pendingClothBsAt > 0 && combinedBsHash == _pendingClothBsHash && now >= _pendingClothBsAt)
                {
                    _appliedBodyBsHash = rawBodyBsHash;
                    _appliedClothBsByOrig.Clear();
                    foreach (var kv in _rawClothBsScratch) _appliedClothBsByOrig[kv.Key] = kv.Value;
                    _lastAppliedClothBsHash = combinedBsHash;
                    _pendingClothBsAt = 0;
                    committedClothBs = true;
                }
                else
                {
                    if (_pendingClothBsAt == 0 || combinedBsHash != _pendingClothBsHash)
                    {
                        _pendingClothBsHash = combinedBsHash;
                        _pendingClothBsAt = now + ClothBsDebounceSeconds;
                        BodyStudioPreviewFilter.EnsureTimerPump();
                    }
                }
            }
            else if (_pendingClothBsAt > 0)
            {
                _pendingClothBsAt = 0;
            }

            // Collect only active, enabled renderers whose desired hash changed (lazy per-renderer updates).
            // Non-cloth renderers (Face, Hair, Body_base) use OutputKind.Skeleton so toggling cloth.enabled or
            // ClothPreviewEnabled NEVER re-instantiates Face/Hair/Body meshes.
            var needUpdate = new List<(int pairIdx, OutputKey desiredHash, bool isClothTarget)>();
            int clothUpdateCount = 0;
            bool hasBodyRefs = _cachedBodyRenderers.Count > 0;

            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                Renderer proxy = _pairs[i].proxy;
                if (orig == null || proxy == null) continue;
                if (!orig.gameObject.activeInHierarchy || !orig.enabled) continue;
                if (!_baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) || baseMesh == null) continue;

                bool isClothTarget = !isFastPass && needClothEval && hasBodyRefs && _cachedClothTargetSet.Contains(orig)
                    && !(_linkedClothBones.TryGetValue(orig, out var linkedBones)
                        && BodyStudioVrcFuryLinks.LeftBehind(linkedBones, _cachedPreWorld, _cachedPostWorld));
                OutputKey desiredHash;
                if (isClothTarget)
                {
                    int perClothBs = _appliedClothBsByOrig.TryGetValue(orig, out int cbs) ? cbs : 0;
                    int targetBs = respectShapes ? unchecked((_appliedBodyBsHash * 397) ^ perClothBs) : perClothBs;
                    if (_rigidRenderers.Contains(orig)) targetBs = unchecked(targetBs * 31 + _objectRevision);
                    desiredHash = new OutputKey(clothPreviewOn ? OutputKind.Cloth : OutputKind.ClothHeatmap, skeletonHash, clothConfigHash, targetBs);
                }
                else
                {
                    int nonClothBs;
                    if (BodyStudioPreviewState.IsInteractiveDrag
                        && _appliedNonClothBsByOrig.TryGetValue(orig, out int cachedBs))
                    {
                        nonClothBs = cachedBs;
                    }
                    else
                    {
                        nonClothBs = AccumulateRendererBlendShapeHash(17, orig, _origToPairIdx, _pairs, _baseProxyMeshes);
                        _appliedNonClothBsByOrig[orig] = nonClothBs;
                    }
                    if (_rigidRenderers.Contains(orig)) nonClothBs = unchecked(nonClothBs * 31 + _objectRevision);
                    desiredHash = new OutputKey(OutputKind.Skeleton, skeletonHash, null, nonClothBs);
                }

                if (_appliedRendererHash.TryGetValue(orig, out OutputKey appliedHash)
                    && appliedHash.Equals(desiredHash)
                    && _outputs.TryGetValue(orig, out Mesh existingOut)
                    && existingOut != null
                    && (!heatmapOn || !isClothTarget || _meshesWithHeatmapUv.Contains(existingOut)))
                {
                    continue;
                }

                needUpdate.Add((i, desiredHash, isClothTarget));
                if (isClothTarget) clothUpdateCount++;
            }

            if (needUpdate.Count == 0)
            {
                _lastSkeletonHash = skeletonHash;
                _lastClothConfigHash = clothConfigHash;
                if (posePreviewForAvatar && SyncPosePreviewBindposesAndStaticMeshes(BodyStudioPosePreview.RestPoseRevision))
                {
                    poseChanged = true;
                }
                SyncAllProxiesHeatmapState(heatmapOn, isFastPass, hasBodyRefs);
                if (poseChanged) NotifyMeshesChanged();
                return;
            }

            var stagedUpdates = new List<(Renderer orig, Renderer proxy, Mesh mesh, OutputKey hash, bool hasHeatmapUv)>(needUpdate.Count);
            var stagedCreated = new List<Mesh>(needUpdate.Count);
            Dictionary<Transform, Matrix4x4> preWorld = _cachedPreWorld;
            Dictionary<Transform, Matrix4x4> postWorld = _cachedPostWorld;
            BodyStudioPreviewGPU gpu = null;

            try
            {
                var bodyRefs = clothUpdateCount > 0 ? BuildBodyRefs(_cachedBodyRenderers) : null;
                gpu = clothUpdateCount > 0 && bodyRefs != null && bodyRefs.Count > 0
                    ? BodyStudioPreviewFilter.GetGpuSolver()
                    : null;

                if (gpu != null)
                {
                    gpu.BeginFrameBodyBatch(bodyRefs, preWorld, postWorld, activeCloth);
                }

                for (int u = 0; u < needUpdate.Count; u++)
                {
                    var item = needUpdate[u];
                    Renderer orig = _pairs[item.pairIdx].original;
                    Renderer proxy = _pairs[item.pairIdx].proxy;
                    Mesh baseMesh = _baseProxyMeshes[orig];
                    Renderer weightSrc = PickWeightSource(orig, proxy, baseMesh);

                    Mesh reuseMesh = null;
                    if (_outputs.TryGetValue(orig, out Mesh curOut)
                        && curOut != null && curOut != baseMesh)
                    {
                        reuseMesh = curOut;
                    }

                    Mesh previewMesh = null;
                    bool wroteHeatmapUv = false;
                    if (gpu != null && item.isClothTarget)
                    {
                        previewMesh = gpu.SolvePreviewMesh(
                            proxy,
                            baseMesh,
                            bodyRefs,
                            preWorld,
                            postWorld,
                            activeCloth,
                            out string fallbackWarning,
                            weightSrc,
                            reuseMesh,
                            applyClothDisplacement: clothPreviewOn);

                        wroteHeatmapUv = heatmapOn && previewMesh != null;
                        if (!string.IsNullOrEmpty(fallbackWarning))
                            BodyStudioPreviewFilter.LogWarningOnce(fallbackWarning, studio != null ? studio : (UnityEngine.Object)_avatarRoot);
                    }
                    else if (reuseMesh != null
                        && BodyStudioPreviewGPU.UpdateSkeletonDeltaPreviewMeshInPlace(
                            reuseMesh, proxy, baseMesh, preWorld, postWorld, weightSrc))
                    {
                        stagedUpdates.Add((orig, proxy, reuseMesh, item.desiredHash, false));
                        continue;
                    }
                    else
                    {
                        previewMesh = BodyStudioPreviewGPU.CreateSkeletonDeltaPreviewMesh(
                            proxy, baseMesh, preWorld, postWorld, weightSrc);
                    }

                    if (previewMesh != null)
                    {
                        stagedUpdates.Add((orig, proxy, previewMesh, item.desiredHash, wroteHeatmapUv));
                        if (previewMesh != reuseMesh) stagedCreated.Add(previewMesh);
                    }
                }
            }
            catch
            {
                for (int i = 0; i < stagedCreated.Count; i++)
                {
                    Mesh m = stagedCreated[i];
                    if (m != null && !_created.Contains(m)) Object.DestroyImmediate(m);
                }
                _lastSkeletonHash = null;
                throw;
            }
            finally
            {
                gpu?.EndFrameBodyBatch();
            }

            // Swap updated outputs onto proxies before destroying any superseded meshes.
            var replacedMeshes = new List<Mesh>(stagedUpdates.Count);
            for (int i = 0; i < stagedUpdates.Count; i++)
            {
                var u = stagedUpdates[i];
                if (_outputs.TryGetValue(u.orig, out Mesh prevMesh)
                    && prevMesh != null
                    && prevMesh != u.mesh
                    && (!_baseProxyMeshes.TryGetValue(u.orig, out Mesh bm) || prevMesh != bm))
                {
                    replacedMeshes.Add(prevMesh);
                }
                if (_baseProxyMeshes.TryGetValue(u.orig, out Mesh srcBase) && srcBase != null && u.mesh != srcBase)
                {
                    BodyStudioPreviewFilter.RegisterPreviewMeshOrigin(u.mesh, srcBase);
                }
                _poseBindposeAppliedRev.Remove(u.mesh);
                if (u.hasHeatmapUv)
                {
                    _meshesWithHeatmapUv.Add(u.mesh);
                }
                else if (_meshesWithHeatmapUv.Remove(u.mesh) && _baseProxyMeshes.TryGetValue(u.orig, out Mesh restoreBase) && restoreBase != null)
                {
                    RestoreMeshHeatmapUvChannel(u.mesh, restoreBase);
                }
                _outputs[u.orig] = u.mesh;
                _appliedRendererHash[u.orig] = u.hash;
            }

            var retained = new HashSet<Mesh>();
            _created.Clear();
            foreach (var kv in _outputs)
            {
                Mesh m = kv.Value;
                if (m == null) continue;
                if (_baseProxyMeshes.TryGetValue(kv.Key, out Mesh bm) && m == bm) continue;
                if (retained.Add(m)) _created.Add(m);
            }

            if (posePreviewForAvatar && SyncPosePreviewBindposesAndStaticMeshes(BodyStudioPosePreview.RestPoseRevision))
            {
                poseChanged = true;
            }

            SyncAllProxiesHeatmapState(heatmapOn, isFastPass, hasBodyRefs);

            for (int i = 0; i < stagedUpdates.Count; i++)
            {
                ShowOutput(stagedUpdates[i].orig, stagedUpdates[i].proxy);
            }
            if (stagedUpdates.Count > 0 || poseChanged)
            {
                NotifyMeshesChanged();
            }

            for (int i = 0; i < replacedMeshes.Count; i++)
            {
                if (replacedMeshes[i] != null && !retained.Contains(replacedMeshes[i]))
                {
                    _poseBindposeAppliedRev.Remove(replacedMeshes[i]);
                    _meshesWithHeatmapUv.Remove(replacedMeshes[i]);
                    BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(replacedMeshes[i]);
                    Object.DestroyImmediate(replacedMeshes[i]);
                }
            }

            _lastSkeletonHash = skeletonHash;
            _lastClothConfigHash = clothConfigHash;

            if (refineDue || committedClothBs)
            {
                SceneView.RepaintAll();
            }
        }

        private void RefreshClothingClassification(BodyClothSettings activeCloth)
        {
            _cachedBodyRenderers.Clear();
            _cachedClothTargetSet.Clear();
            _linkedClothBones.Clear();
            BodyClothingClassification classification = BodyStudioClothingDetector.Detect(_avatarRoot, activeCloth);
            var links = new BodyStudioVrcFuryLinks(_avatarRoot, BodyStudioBoneResolver.Resolve(_avatarRoot));
            for (int i = 0; i < classification.ClothingTargets.Count; i++)
            {
                BodyClothingTarget t = classification.ClothingTargets[i];
                if (t == null || t.IsExcludedByUser || t.Renderer == null) continue;
                _cachedClothTargetSet.Add(t.Renderer);
                var linked = links.BonesOf(t.Renderer);
                if (linked != null) _linkedClothBones[t.Renderer] = linked;
            }
            for (int i = 0; i < classification.BodyRenderers.Count; i++)
            {
                Renderer br = classification.BodyRenderers[i];
                if (br != null) _cachedBodyRenderers.Add(br);
            }
            _cachedClassificationValid = true;
        }

        private List<(Renderer renderer, Mesh mesh, Renderer weightSource)> BuildBodyRefs(List<Renderer> bodyRenderers)
        {
            var bodyRefs = new List<(Renderer renderer, Mesh mesh, Renderer weightSource)>(bodyRenderers.Count);
            bool anyActive = false;
            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                Renderer br = bodyRenderers[i];
                if (br != null && br.enabled && br.gameObject.activeInHierarchy)
                {
                    anyActive = true;
                    break;
                }
            }

            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                Renderer br = bodyRenderers[i];
                if (br == null) continue;
                if (anyActive && (!br.enabled || !br.gameObject.activeInHierarchy)) continue;
                if (_origToPairIdx.TryGetValue(br, out int pIdx) && _baseProxyMeshes.TryGetValue(br, out Mesh pm))
                {
                    Renderer proxyBr = _pairs[pIdx].proxy;
                    if (proxyBr == null) continue;
                    bodyRefs.Add((proxyBr, pm, PickWeightSource(br, proxyBr, pm)));
                }
                else
                {
                    Mesh bm = BodyStudioClothingDetector.GetSharedMesh(br);
                    if (bm != null && bm.vertexCount > 0) bodyRefs.Add((br, bm, br));
                }
            }
            return bodyRefs;
        }

        private static int ComputeActivePairsMaskHash(List<(Renderer original, Renderer proxy)> pairs)
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < pairs.Count; i++)
                {
                    Renderer orig = pairs[i].original;
                    if (orig == null) continue;
                    bool act = orig.enabled && orig.gameObject.activeInHierarchy;
                    h = h * 31 + (act ? 1 : 0);
                }
                return h;
            }
        }

        private void NotifyMeshesChanged()
        {
            MacaronCore.NotifyPreviewGeometryChanged();
            _copiesStale = true;
            _copyCheckAt = 0;
        }

        /// <summary>
        /// Filters that run after this one (Avatar Optimizer's Remove Mesh, Sheer Hair) show a copy of the mesh they were given and do
        /// not see it change. Once the meshes rest, NDMF makes those filters again, if there are any. True while that still has to happen.
        /// </summary>
        internal bool UpdateStaleCopies(double now)
        {
            if (_copyCheckAt <= 0) return false;
            if (now < _copyCheckAt) return true;
            if (BodyStudioPreviewState.IsInteractiveDrag)
            {
                _copyCheckAt = now + CopySettleSeconds;
                return true;
            }
            bool copied = _copySeen || ShowsCopy();
            ForgetStaleCopies();
            if (copied)
            {
                BodyStudioPreviewFilter.s_makingCopies.Add(_avatarRoot);
                _copyRequest.Value++;
            }
            return false;
        }

        private void ForgetStaleCopies()
        {
            _copiesStale = false;
            _copySeen = false;
            _copyCheckAt = 0;
        }

        /// <summary>True when a later filter gave a proxy another mesh in the last frame.</summary>
        private bool ShowsCopy()
        {
            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                Renderer proxy = _pairs[i].proxy;
                if (orig == null || proxy == null || !orig.enabled || !orig.gameObject.activeInHierarchy) continue;
                Mesh shown = BodyStudioClothingDetector.GetSharedMesh(proxy);
                if (shown == null || shown == BodyStudioClothingDetector.GetSharedMesh(orig)) continue;
                if (_outputs.TryGetValue(orig, out Mesh own) && shown == own) continue;
                if (_poseStaticOutputs.TryGetValue(orig, out Mesh posed) && shown == posed) continue;
                if (_baseProxyMeshes.TryGetValue(orig, out Mesh given) && shown == given) continue;
                return true;
            }
            return false;
        }

        /// <summary>Collects foot renderers, Scale Adjusters and the transforms whose pose the deformation depends on.
        /// True when transforms were added, whose earlier pose is unknown.</summary>
        private bool SyncStructure(BodyBoneMap map)
        {
            int binding = BodyStudioPreviewFilter.GetAvatarBindingRevision(_avatarRoot);
            if (ReferenceEquals(_structurePairs, _pairs) && ReferenceEquals(_structureMap, map)
                && _structureTopology == BodyStudioPreviewState.TopologyRevision && _structureBinding == binding) return false;

            bool first = _structurePairs == null;
            _structurePairs = _pairs;
            _structureMap = map;
            _structureTopology = BodyStudioPreviewState.TopologyRevision;
            _structureBinding = binding;
            _scaleAdjusters = BodyStudioBoneResolver.ScaleAdjusters(_avatarRoot);
            _footRenderers.Clear();
            _rigidRenderers.Clear();
            var mergedFeet = BodyStudioBoneResolver.MergedFeet(_avatarRoot);

            Transform rootTf = _avatarRoot.transform;
            var seen = new HashSet<Transform>();
            var posed = new List<Transform>(256);
            void Watch(Transform t)
            {
                if (t == null || !t.IsChildOf(rootTf)) return;
                for (; t != rootTf && seen.Add(t); t = t.parent) posed.Add(t);
            }

            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                if (orig == null) continue;
                Transform[] bones = orig is SkinnedMeshRenderer smr ? smr.bones : null;
                if (bones == null || bones.Length == 0) { _rigidRenderers.Add(orig); continue; }
                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b] == null) _rigidRenderers.Add(orig);
                    Watch(bones[b]);
                    if (IsFootBone(bones[b], map) || (mergedFeet != null && mergedFeet.Contains(bones[b]))) _footRenderers.Add(orig);
                }
            }
            _boneCount = posed.Count;
            for (int i = 0; i < _pairs.Count; i++)
                if (_pairs[i].original != null) Watch(_pairs[i].original.transform);

            var known = new Dictionary<Transform, LocalPose>(_posedTransforms.Length);
            for (int i = 0; i < _posedTransforms.Length; i++)
                if (_posedTransforms[i] != null) known[_posedTransforms[i]] = _poses[i];

            bool added = false;
            _posedTransforms = posed.ToArray();
            _poses = new LocalPose[posed.Count];
            for (int i = 0; i < posed.Count; i++)
            {
                if (known.TryGetValue(posed[i], out _poses[i])) continue;
                _poses[i] = LocalPose.Read(posed[i]);
                added = true;
            }
            if (first) _rootScale = rootTf.localScale;
            if (added) _poseRevision++;
            return added && !first;
        }

        private static bool IsFootBone(Transform t, BodyBoneMap map)
        {
            return t != null && map != null
                && ((map.LeftFoot != null && t.IsChildOf(map.LeftFoot)) || (map.RightFoot != null && t.IsChildOf(map.RightFoot))
                    || t == map.LeftToes || t == map.RightToes);
        }

        /// <summary>True when a bone was moved in the scene since the last call. Local values: moving the whole avatar does not count.</summary>
        private bool SyncPose()
        {
            Vector3 rootScale = _avatarRoot.transform.localScale;
            bool moved = !rootScale.Equals(_rootScale), objects = false;
            _rootScale = rootScale;
            for (int i = 0; i < _posedTransforms.Length; i++)
            {
                if (_posedTransforms[i] == null) continue;
                LocalPose pose = LocalPose.Read(_posedTransforms[i]);
                if (pose.Same(in _poses[i])) continue;
                _poses[i] = pose;
                if (i < _boneCount) moved = true;
                else objects = true;
            }
            if (objects) _objectRevision++;
            if (moved) _poseRevision++;
            return moved;
        }

        private string ComputeSkeletonParamHash(
            in BodyMainParams main,
            in BodyFineParams fine,
            BodyProtectionSettings protection,
            bool allowOblique,
            bool inGameToggle)
        {
            NumberKey sb = _paramKey;
            sb.Begin();
            sb.Add(_structureBinding);
            sb.Add(allowOblique ? 1 : 0);
            sb.Add(inGameToggle ? 1 : 0);
            for (int i = 0; i < _scaleAdjusters.Length; i++)
            {
                if (_scaleAdjusters[i] == null) continue;
                Vector3 scale = BodyStudioBoneResolver.ScaleAdjusterScale(_scaleAdjusters[i]);
                sb.Add(_scaleAdjusters[i].GetInstanceID());
                sb.Add(BitConverter.SingleToInt32Bits(scale.x));
                sb.Add(BitConverter.SingleToInt32Bits(scale.y));
                sb.Add(BitConverter.SingleToInt32Bits(scale.z));
            }
            sb.AddRounded(main.overallHeight);
            sb.AddRounded(main.headSize);
            sb.AddRounded(main.neckLength);
            sb.AddRounded(main.neckThickness);
            sb.AddRounded(main.neckWidth);
            sb.AddRounded(main.neckDepth);
            sb.AddRounded(main.shoulderWidth);
            sb.AddRounded(main.breastSize);
            sb.AddRounded(main.breastWidthScale);
            sb.AddRounded(main.breastHeightScale);
            sb.AddRounded(main.breastProjection);
            sb.AddRounded(main.breastHeight);
            sb.AddRounded(main.breastSpacing);
            sb.AddRounded(main.torsoWaistWidth);
            sb.AddRounded(main.torsoWaistDepth);
            sb.AddRounded(main.torsoLength);
            sb.AddRounded(main.hipWidth);
            sb.AddRounded(main.hipDepth);
            sb.AddRounded(main.armLength);
            sb.AddRounded(main.armThickness);
            sb.AddRounded(main.armThicknessY);
            sb.AddRounded(main.armThicknessZ);
            sb.AddRounded(main.legLength);
            sb.AddRounded(main.thighThickness);
            sb.AddRounded(main.calfThickness);
            sb.AddRounded(main.calfWidth);
            sb.AddRounded(main.calfDepth);

            sb.AddRounded(fine.headScaleXYZ.x);
            sb.AddRounded(fine.headScaleXYZ.y);
            sb.AddRounded(fine.headScaleXYZ.z);
            sb.AddRounded(fine.collarboneLength);
            sb.AddRounded(fine.shoulderHeight);
            sb.AddRounded(fine.shoulderPosture);
            sb.AddRounded(fine.neckOffsetY);
            sb.AddRounded(fine.neckOffsetZ);
            sb.AddRounded(fine.torsoPostureZ);
            sb.AddRounded(fine.spineLength);
            sb.AddRounded(fine.chestLength);
            sb.AddRounded(fine.upperArmLength);
            sb.AddRounded(fine.upperArmThickness);
            sb.AddRounded(fine.upperArmThicknessY);
            sb.AddRounded(fine.upperArmThicknessZ);
            sb.AddRounded(fine.lowerArmLength);
            sb.AddRounded(fine.lowerArmThickness);
            sb.AddRounded(fine.lowerArmThicknessY);
            sb.AddRounded(fine.lowerArmThicknessZ);
            sb.AddRounded(fine.handSize);
            sb.AddRounded(fine.fingerLength);
            sb.AddRounded(fine.fingerThickness);
            sb.AddRounded(fine.fingerThicknessY);
            sb.AddRounded(fine.fingerThicknessZ);
            sb.AddRounded(fine.hipMeatSize);
            sb.AddRounded(fine.hipMeatWidth);
            sb.AddRounded(fine.hipMeatDepth);
            sb.AddRounded(fine.hipMeatHeight);
            sb.AddRounded(fine.upperLegLength);
            sb.AddRounded(fine.lowerLegLength);
            sb.AddRounded(fine.thighGap);
            sb.AddRounded(fine.thighWidth);
            sb.AddRounded(fine.thighDepth);
            sb.AddRounded(fine.calfLengthRatio);
            sb.AddRounded(fine.ankleThickness);
            sb.AddRounded(fine.ankleWidth);
            sb.AddRounded(fine.ankleDepth);
            sb.AddRounded(fine.footSize);
            sb.AddRounded(fine.footWidth);
            sb.AddRounded(fine.footHeight);
            sb.AddRounded(fine.footLength);

            if (protection != null)
            {
                sb.Add(protection.floorProtection ? 1 : 0);
                sb.AddRounded(protection.floorOffsetY);
                sb.Add(protection.handleDirectBoneParentedAccessories ? 1 : 0);
            }
            return sb.End();
        }

        private string ComputeClothConfigHash(BodyClothSettings cloth, bool solve)
        {
            NumberKey key = _clothKey;
            key.Begin();
            key.Add(solve ? 1 : 0);
            key.Add(cloth.respectActiveBlendShapes ? 1 : 0);
            key.Add(cloth.autoDetectRigidIslands ? 1 : 0);
            key.AddRounded(cloth.dCap);
            key.AddRounded(cloth.creaseMinDeg);
            key.AddRounded(cloth.creaseMaxDeg);
            AddRenderers(key, cloth.excludedRenderers);
            AddRenderers(key, cloth.bodyReferenceRenderers);
            if (!solve) return key.End();

            key.AddRounded(cloth.epsilonMin);
            key.AddRounded(cloth.laplacianStiffness);
            key.AddRounded(cloth.maxEdgeStrain);
            int locks = cloth.rigidSubMeshLocks != null ? cloth.rigidSubMeshLocks.Count : 0;
            for (int i = 0; i < locks; i++)
            {
                RigidSubMeshLock l = cloth.rigidSubMeshLocks[i];
                key.Add(l?.renderer ? l.renderer.GetInstanceID() : 0);
                key.Add(l?.subMeshIndex ?? -1);
                key.Add(l?.material ? l.material.GetInstanceID() : 0);
                key.Add(l != null && l.isRigid ? 1 : 0);
            }
            return key.End();
        }

        private static void AddRenderers(NumberKey key, List<Renderer> renderers)
        {
            int count = renderers != null ? renderers.Count : 0;
            key.Add(count);
            for (int i = 0; i < count; i++)
                key.Add(renderers[i] ? renderers[i].GetInstanceID() : 0);
        }

        private Material EnsureHeatmapMaterial()
        {
            if (_heatmapMaterial == null)
            {
                Shader shader = BodyStudioPreviewGPU.LoadHeatmapShader();
                if (shader == null) return null;
                _heatmapMaterial = new Material(shader)
                {
                    name = "MCR_BodyStudioHeatmapPreview_Transient",
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            BodyStudioPreviewGPU.SyncHeatmapMaterialProperties(_heatmapMaterial);
            return _heatmapMaterial;
        }

        private bool ProxyUsesMaterial(Renderer proxy, Material target)
        {
            if (proxy == null || target == null) return false;
            _matScratch.Clear();
            proxy.GetSharedMaterials(_matScratch);
            bool found = false;
            for (int i = 0; i < _matScratch.Count; i++)
            {
                if (_matScratch[i] == target)
                {
                    found = true;
                    break;
                }
            }
            _matScratch.Clear();
            return found;
        }

        private void RestoreSingleProxyHeatmapMaterial(Renderer proxy)
        {
            if (proxy == null || _proxyUpstreamMaterials.Count == 0) return;
            if (_proxyUpstreamMaterials.TryGetValue(proxy, out Material[] saved))
            {
                if (saved != null && !EditorUtility.IsPersistent(proxy) && (_heatmapMaterial == null || ProxyUsesMaterial(proxy, _heatmapMaterial)))
                {
                    proxy.sharedMaterials = saved;
                }
                _proxyUpstreamMaterials.Remove(proxy);
            }
        }

        private void RestoreAllProxyHeatmapMaterialsOnly()
        {
            if (_proxyUpstreamMaterials.Count == 0) return;
            foreach (var kv in _proxyUpstreamMaterials)
            {
                Renderer proxy = kv.Key;
                Material[] saved = kv.Value;
                if (proxy == null || saved == null || EditorUtility.IsPersistent(proxy)) continue;
                if (_heatmapMaterial == null || ProxyUsesMaterial(proxy, _heatmapMaterial))
                {
                    proxy.sharedMaterials = saved;
                }
            }
            _proxyUpstreamMaterials.Clear();
        }

        internal void ReleaseHeatmapState()
        {
            if (_lastHeatmapEnabled || _heatmapMaterial != null || _proxyUpstreamMaterials.Count > 0)
                _hadMaterialAspectChange = true;
            RestoreAllProxyHeatmapMaterialsOnly();
            _activeHeatmapOrigSet.Clear();
            if (_heatmapMaterial != null)
            {
                Object.DestroyImmediate(_heatmapMaterial);
                _heatmapMaterial = null;
            }
            _lastHeatmapEnabled = false;
        }

        private void RestoreMeshHeatmapUvChannel(Mesh targetMesh, Mesh sourceBaseMesh)
        {
            if (targetMesh == null || sourceBaseMesh == null || targetMesh == sourceBaseMesh) return;
            var uvAttr = (UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + BodyStudioPreviewGPU.HeatmapUvChannel);
            int dim = sourceBaseMesh.HasVertexAttribute(uvAttr) ? sourceBaseMesh.GetVertexAttributeDimension(uvAttr) : 0;
            if (dim == 3)
            {
                var uv3 = new List<Vector3>(sourceBaseMesh.vertexCount);
                sourceBaseMesh.GetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, uv3);
                targetMesh.SetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, uv3);
                return;
            }
            if (dim == 4)
            {
                var uv4 = new List<Vector4>(sourceBaseMesh.vertexCount);
                sourceBaseMesh.GetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, uv4);
                targetMesh.SetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, uv4);
                return;
            }
            _uvRestoreScratch.Clear();
            sourceBaseMesh.GetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, _uvRestoreScratch);
            targetMesh.SetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, _uvRestoreScratch);
            _uvRestoreScratch.Clear();
        }

        private void ClearHeatmapUvsOnRetainedMeshes()
        {
            if (_meshesWithHeatmapUv.Count == 0) return;
            if (_baseProxyMeshes != null)
            {
                foreach (var kv in _outputs)
                {
                    Mesh outMesh = kv.Value;
                    if (outMesh == null || !_meshesWithHeatmapUv.Contains(outMesh)) continue;
                    if (_baseProxyMeshes.TryGetValue(kv.Key, out Mesh baseMesh) && baseMesh != null && outMesh != baseMesh)
                    {
                        RestoreMeshHeatmapUvChannel(outMesh, baseMesh);
                    }
                }
                foreach (var kv in _poseStaticOutputs)
                {
                    Mesh staticMesh = kv.Value;
                    if (staticMesh == null || !_meshesWithHeatmapUv.Contains(staticMesh)) continue;
                    if (_baseProxyMeshes.TryGetValue(kv.Key, out Mesh baseMesh) && baseMesh != null && staticMesh != baseMesh)
                    {
                        RestoreMeshHeatmapUvChannel(staticMesh, baseMesh);
                    }
                }
            }
            _meshesWithHeatmapUv.Clear();
        }

        private void ClearNodeRendererHeatmapStats()
        {
            if (_pairs == null) return;
            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer proxy = _pairs[i].proxy;
                if (proxy != null) BodyStudioPreviewGPU.RemoveRendererHeatmapStats(proxy.GetInstanceID());
            }
        }

        private void SyncAllProxiesHeatmapState(bool heatmapOn, bool isFastPass, bool hasBodyRefs)
        {
            if (!heatmapOn)
            {
                if (_lastHeatmapEnabled || _heatmapMaterial != null || _proxyUpstreamMaterials.Count > 0)
                {
                    ReleaseHeatmapState();
                    ClearHeatmapUvsOnRetainedMeshes();
                    ClearNodeRendererHeatmapStats();
                }
                else
                {
                    _reportMaterialAspectOnce = false;
                }
                return;
            }

            _lastHeatmapEnabled = true;
            _hadMaterialAspectChange = true;
            _reportMaterialAspectOnce = false;
            Material hmMat = EnsureHeatmapMaterial();
            _activeHeatmapOrigSet.Clear();

            if (hmMat != null && !isFastPass && hasBodyRefs && _pairs != null)
            {
                for (int i = 0; i < _pairs.Count; i++)
                {
                    Renderer orig = _pairs[i].original;
                    Renderer proxy = _pairs[i].proxy;
                    if (orig == null || proxy == null) continue;
                    if (orig.enabled && orig.gameObject.activeInHierarchy
                        && _cachedClothTargetSet.Contains(orig)
                        && _outputs.TryGetValue(orig, out Mesh outM)
                        && outM != null
                        && _meshesWithHeatmapUv.Contains(outM))
                    {
                        _activeHeatmapOrigSet.Add(orig);
                    }
                    else
                    {
                        BodyStudioPreviewGPU.RemoveRendererHeatmapStats(proxy.GetInstanceID());
                    }
                }
            }

            if (_pairs != null)
            {
                for (int i = 0; i < _pairs.Count; i++)
                {
                    SyncProxyHeatmapMaterial(_pairs[i].original, _pairs[i].proxy);
                }
            }
        }

        private void SyncProxyHeatmapMaterial(Renderer orig, Renderer proxy)
        {
            if (orig == null || proxy == null || orig == proxy) return;
            if (EditorUtility.IsPersistent(proxy) || EditorUtility.IsPersistent(proxy.gameObject)) return;

            bool wantHeatmap = BodyStudioPreviewGPU.HeatmapEnabled
                && _heatmapMaterial != null
                && _activeHeatmapOrigSet.Contains(orig);

            if (!wantHeatmap)
            {
                RestoreSingleProxyHeatmapMaterial(proxy);
                return;
            }

            _matScratch.Clear();
            proxy.GetSharedMaterials(_matScratch);
            int slotCount = _matScratch.Count;
            if (slotCount == 0)
            {
                Mesh m = BodyStudioClothingDetector.GetSharedMesh(proxy);
                slotCount = m != null ? Math.Max(1, m.subMeshCount) : 1;
            }

            bool allAlreadyHeatmap = _matScratch.Count == slotCount;
            bool anyNonHeatmap = false;
            for (int i = 0; i < _matScratch.Count; i++)
            {
                if (_matScratch[i] != _heatmapMaterial)
                {
                    allAlreadyHeatmap = false;
                    anyNonHeatmap = true;
                }
            }

            if (allAlreadyHeatmap && _proxyUpstreamMaterials.ContainsKey(proxy))
            {
                _matScratch.Clear();
                return;
            }

            _proxyUpstreamMaterials.TryGetValue(proxy, out Material[] prevSaved);
            if (anyNonHeatmap || prevSaved == null)
            {
                var upstream = new Material[_matScratch.Count];
                for (int i = 0; i < _matScratch.Count; i++)
                {
                    Material cur = _matScratch[i];
                    if (cur != _heatmapMaterial)
                        upstream[i] = cur;
                    else if (prevSaved != null && i < prevSaved.Length)
                        upstream[i] = prevSaved[i];
                }
                _proxyUpstreamMaterials[proxy] = upstream;
            }
            _matScratch.Clear();

            var overrideMats = new Material[slotCount];
            for (int i = 0; i < slotCount; i++)
                overrideMats[i] = _heatmapMaterial;
            proxy.sharedMaterials = overrideMats;
        }

        private static int ComputeFootRenderersBlendShapeHash(
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Renderer, Mesh> baseProxyMeshes,
            HashSet<Renderer> footRenderers)
        {
            if (footRenderers.Count == 0) return 0;

            unchecked
            {
                int hash = 17;
                for (int i = 0; i < pairs.Count; i++)
                {
                    Renderer orig = pairs[i].original;
                    if (!(orig is SkinnedMeshRenderer origSmr) || origSmr == null) continue;
                    if (!footRenderers.Contains(orig) || !origSmr.enabled || !origSmr.gameObject.activeInHierarchy) continue;

                    baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh);
                    SkinnedMeshRenderer smr = PickWeightSource(orig, pairs[i].proxy, baseMesh) as SkinnedMeshRenderer;
                    if (smr == null || smr.sharedMesh == null || smr.sharedMesh.blendShapeCount == 0) continue;

                    int bsCount = smr.sharedMesh.blendShapeCount;
                    int id = orig.GetInstanceID();
                    for (int s = 0; s < bsCount; s++)
                    {
                        float w = smr.GetBlendShapeWeight(s);
                        if (Mathf.Abs(w) > 1e-3f)
                            hash = (((hash * 31) ^ id) * 31 ^ s) * 31 ^ Mathf.RoundToInt(w * 100f);
                    }
                }
                return hash;
            }
        }

        private static int ComputeBodyBlendShapeHash(
            List<Renderer> bodyRenderers,
            Dictionary<Renderer, int> origToPairIdx,
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Renderer, Mesh> baseProxyMeshes)
        {
            unchecked
            {
                int hash = 17;
                bool anyActive = false;
                for (int i = 0; i < bodyRenderers.Count; i++)
                {
                    Renderer br = bodyRenderers[i];
                    if (br != null && br.enabled && br.gameObject.activeInHierarchy) { anyActive = true; break; }
                }
                for (int i = 0; i < bodyRenderers.Count; i++)
                {
                    Renderer br = bodyRenderers[i];
                    if (br == null) continue;
                    if (anyActive && (!br.enabled || !br.gameObject.activeInHierarchy)) continue;
                    hash = AccumulateRendererBlendShapeHash(hash, br, origToPairIdx, pairs, baseProxyMeshes);
                }
                return hash;
            }
        }

        private static Renderer PickWeightSource(Renderer orig, Renderer proxy, Mesh baseMesh)
        {
            if (baseMesh != null && proxy is SkinnedMeshRenderer pSmr && pSmr != null && pSmr.sharedMesh != null
                && pSmr.sharedMesh.blendShapeCount == baseMesh.blendShapeCount)
            {
                return proxy;
            }
            return orig;
        }

        private static int AccumulateRendererBlendShapeHash(
            int hash,
            Renderer orig,
            Dictionary<Renderer, int> origToPairIdx,
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Renderer, Mesh> baseProxyMeshes)
        {
            SkinnedMeshRenderer smr;
            if (origToPairIdx.TryGetValue(orig, out int pIdx) && pIdx >= 0 && pIdx < pairs.Count)
            {
                baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh);
                smr = PickWeightSource(orig, pairs[pIdx].proxy, baseMesh) as SkinnedMeshRenderer;
            }
            else
            {
                smr = orig as SkinnedMeshRenderer;
            }

            if (smr == null) return hash;
            Mesh m = smr.sharedMesh;
            if (m == null || m.blendShapeCount == 0) return hash;

            int id = orig.GetInstanceID();
            int count = m.blendShapeCount;
            unchecked
            {
                for (int s = 0; s < count; s++)
                {
                    float w = smr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(w) > 1e-3f)
                        hash = (((hash * 31) ^ id) * 31 ^ s) * 31 ^ Mathf.RoundToInt(w * 100f);
                }
            }
            return hash;
        }

        private static Dictionary<Transform, Matrix4x4> CopyMatrixDict(IReadOnlyDictionary<Transform, Matrix4x4> src)
        {
            var dst = new Dictionary<Transform, Matrix4x4>(src != null ? src.Count + 16 : 16);
            if (src != null)
            {
                foreach (var kv in src)
                {
                    if (kv.Key != null) dst[kv.Key] = kv.Value;
                }
            }
            return dst;
        }

        private static bool IsApproxIdentity(in Matrix4x4 m)
        {
            return Mathf.Abs(m.m00 - 1f) < 1e-4f && Mathf.Abs(m.m11 - 1f) < 1e-4f && Mathf.Abs(m.m22 - 1f) < 1e-4f
                && Mathf.Abs(m.m01) < 1e-4f && Mathf.Abs(m.m02) < 1e-4f && Mathf.Abs(m.m03) < 1e-4f
                && Mathf.Abs(m.m10) < 1e-4f && Mathf.Abs(m.m12) < 1e-4f && Mathf.Abs(m.m13) < 1e-4f
                && Mathf.Abs(m.m20) < 1e-4f && Mathf.Abs(m.m21) < 1e-4f && Mathf.Abs(m.m23) < 1e-4f;
        }

        private bool SyncPosePreviewBindposesAndStaticMeshes(int poseRev)
        {
            if (_pairs == null || _baseProxyMeshes == null || _cachedPreWorld == null || _cachedDeformedRestWorld == null)
                return false;

            bool anyChanged = false;
            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                Renderer proxy = _pairs[i].proxy;
                if (orig == null || proxy == null || !orig.enabled || !orig.gameObject.activeInHierarchy) continue;

                if (orig is SkinnedMeshRenderer && proxy is SkinnedMeshRenderer proxySmr)
                {
                    if (!_outputs.TryGetValue(orig, out Mesh outMesh) || outMesh == null) continue;
                    if (!_baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) || baseMesh == null || outMesh == baseMesh) continue;

                    if (!_poseBindposeAppliedRev.TryGetValue(outMesh, out int appliedRev) || appliedRev != poseRev)
                    {
                        Matrix4x4[] origBind = baseMesh.bindposes;
                        Transform[] bones = proxySmr.bones;
                        if (origBind != null && bones != null && origBind.Length == bones.Length && origBind.Length > 0)
                        {
                            var poseBind = new Matrix4x4[origBind.Length];
                            for (int b = 0; b < origBind.Length; b++)
                            {
                                Transform bt = bones[b];
                                if (bt != null
                                    && _cachedPreWorld.TryGetValue(bt, out Matrix4x4 wPre)
                                    && _cachedDeformedRestWorld.TryGetValue(bt, out Matrix4x4 wDefRest))
                                {
                                    poseBind[b] = wDefRest.inverse * wPre * origBind[b];
                                }
                                else
                                {
                                    poseBind[b] = origBind[b];
                                }
                            }
                            outMesh.bindposes = poseBind;
                            _poseBindposeAppliedRev[outMesh] = poseRev;
                            anyChanged = true;
                        }
                    }

                    BodyStudioClothingDetector.SetSharedMesh(proxy, outMesh);
                }
                else
                {
                    if (!_baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) || baseMesh == null) continue;
                    Matrix4x4 localIso = Matrix4x4.identity;
                    if (_cachedPostWorld != null
                        && BodyStudioMeshEval.ResolveBoneWorldMatrix(orig.transform, _cachedDeformedRestWorld, out Matrix4x4 wDef)
                        && BodyStudioMeshEval.ResolveBoneWorldMatrix(orig.transform, _cachedPostWorld, out Matrix4x4 wPost))
                    {
                        localIso = wDef.inverse * wPost;
                    }

                    if (IsApproxIdentity(in localIso))
                    {
                        Mesh targetMesh = _outputs.TryGetValue(orig, out Mesh outIdent) && outIdent != null ? outIdent : baseMesh;
                        if (BodyStudioClothingDetector.GetSharedMesh(proxy) != targetMesh)
                        {
                            BodyStudioClothingDetector.SetSharedMesh(proxy, targetMesh);
                            anyChanged = true;
                        }
                        if (_poseStaticOutputs.TryGetValue(orig, out Mesh prevStatic) && prevStatic != null)
                        {
                            _meshesWithHeatmapUv.Remove(prevStatic);
                            BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(prevStatic);
                            Object.DestroyImmediate(prevStatic);
                            anyChanged = true;
                        }
                        _poseStaticOutputs.Remove(orig);
                        _poseStaticAppliedRev.Remove(orig);
                    }
                    else
                    {
                        Mesh srcPoseMesh = _outputs.TryGetValue(orig, out Mesh outPose) && outPose != null ? outPose : baseMesh;
                        bool hasHmUv = _meshesWithHeatmapUv.Contains(srcPoseMesh);
                        if (!_poseStaticOutputs.TryGetValue(orig, out Mesh staticMesh) || staticMesh == null
                            || !_poseStaticAppliedRev.TryGetValue(orig, out int sRev) || sRev != poseRev)
                        {
                            if (staticMesh == null)
                            {
                                staticMesh = Object.Instantiate(baseMesh);
                                staticMesh.name = baseMesh.name + "_MCR_BodyStudioPoseStatic";
                                staticMesh.hideFlags = HideFlags.HideAndDontSave;
                                BodyStudioPreviewFilter.RegisterPreviewMeshOrigin(staticMesh, baseMesh);
                                _poseStaticOutputs[orig] = staticMesh;
                            }
                            Vector3[] sp = baseMesh.vertices;
                            Vector3[] sn = baseMesh.normals;
                            for (int v = 0; v < sp.Length; v++)
                                sp[v] = localIso.MultiplyPoint3x4(sp[v]);
                            if (sn != null && sn.Length == sp.Length)
                            {
                                for (int v = 0; v < sn.Length; v++)
                                    sn[v] = BodyStudioMeshEval.TransformNormalSafe(in localIso, sn[v]);
                                staticMesh.normals = sn;
                            }
                            staticMesh.vertices = sp;
                            staticMesh.RecalculateBounds();
                            _poseStaticAppliedRev[orig] = poseRev;
                            anyChanged = true;
                        }
                        if (hasHmUv && staticMesh != null && srcPoseMesh.vertexCount == staticMesh.vertexCount)
                        {
                            _uvRestoreScratch.Clear();
                            srcPoseMesh.GetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, _uvRestoreScratch);
                            staticMesh.SetUVs(BodyStudioPreviewGPU.HeatmapUvChannel, _uvRestoreScratch);
                            _uvRestoreScratch.Clear();
                            _meshesWithHeatmapUv.Add(staticMesh);
                        }
                        else if (staticMesh != null && _meshesWithHeatmapUv.Remove(staticMesh))
                        {
                            RestoreMeshHeatmapUvChannel(staticMesh, baseMesh);
                        }
                        BodyStudioClothingDetector.SetSharedMesh(proxy, staticMesh);
                    }
                }
            }
            return anyChanged;
        }

        private bool RestoreAllPoseBindposes()
        {
            bool anyChanged = false;
            if (_poseBindposeAppliedRev.Count > 0 && _baseProxyMeshes != null)
            {
                foreach (var kv in _outputs)
                {
                    Renderer orig = kv.Key;
                    Mesh outMesh = kv.Value;
                    if (orig == null || outMesh == null || !_poseBindposeAppliedRev.ContainsKey(outMesh)) continue;
                    if (_baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) && baseMesh != null && outMesh != baseMesh)
                    {
                        outMesh.bindposes = baseMesh.bindposes;
                        anyChanged = true;
                    }
                }
                _poseBindposeAppliedRev.Clear();
            }

            if (_poseStaticOutputs.Count > 0)
            {
                anyChanged = true;
                foreach (var kv in _poseStaticOutputs)
                {
                    if (kv.Value != null)
                    {
                        _meshesWithHeatmapUv.Remove(kv.Value);
                        BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(kv.Value);
                        Object.DestroyImmediate(kv.Value);
                    }
                }
                _poseStaticOutputs.Clear();
                _poseStaticAppliedRev.Clear();

                if (_pairs != null)
                {
                    for (int i = 0; i < _pairs.Count; i++)
                    {
                        Renderer orig = _pairs[i].original;
                        Renderer proxy = _pairs[i].proxy;
                        if (orig == null || proxy == null || orig is SkinnedMeshRenderer) continue;
                        Mesh restore = _outputs.TryGetValue(orig, out Mesh outMesh) && outMesh != null
                            ? outMesh
                            : (_baseProxyMeshes != null && _baseProxyMeshes.TryGetValue(orig, out Mesh bm) && bm != null
                                ? bm
                                : BodyStudioClothingDetector.GetSharedMesh(orig));
                        if (restore != null)
                            BodyStudioClothingDetector.SetSharedMesh(proxy, restore);
                    }
                }
            }
            return anyChanged;
        }

        public void Dispose()
        {
            _disposed = true;
            _pendingRefinementAt = 0;
            _pendingClothBsAt = 0;
            ForgetStaleCopies();
            BodyStudioPreviewFilter.UnregisterActiveNode(this);
            ReleaseHeatmapState();
            ClearNodeRendererHeatmapStats();
            bool anyRestored = false;
            if ((_created.Count > 0 || _poseStaticOutputs.Count > 0) && _pairs != null)
            {
                var ownedMeshes = new HashSet<Mesh>(_created);
                foreach (var kv in _poseStaticOutputs)
                    if (kv.Value != null) ownedMeshes.Add(kv.Value);
                for (int i = 0; i < _pairs.Count; i++)
                {
                    Renderer orig = _pairs[i].original;
                    Renderer proxy = _pairs[i].proxy;
                    if (orig == null || proxy == null) continue;
                    Mesh cur = BodyStudioClothingDetector.GetSharedMesh(proxy);
                    if (cur != null && ownedMeshes.Contains(cur))
                    {
                        Mesh restore = _baseProxyMeshes != null && _baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) && baseMesh != null
                            ? baseMesh
                            : BodyStudioClothingDetector.GetSharedMesh(orig);
                        if (restore != null)
                        {
                            // Restore only the base mesh; never overwrite BlendShape weights owned by upstream nodes (e.g. FaceFix).
                            BodyStudioClothingDetector.SetSharedMesh(proxy, restore);
                            anyRestored = true;
                        }
                    }
                }
            }
            if (anyRestored) MacaronCore.NotifyPreviewGeometryChanged();

            foreach (var kv in _poseStaticOutputs)
            {
                if (kv.Value != null)
                {
                    _meshesWithHeatmapUv.Remove(kv.Value);
                    BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(kv.Value);
                    Object.DestroyImmediate(kv.Value);
                }
            }
            _poseStaticOutputs.Clear();
            _poseStaticAppliedRev.Clear();
            _poseBindposeAppliedRev.Clear();

            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    BodyStudioPreviewFilter.UnregisterPreviewMeshOrigin(_created[i]);
                    Object.DestroyImmediate(_created[i]);
                }
            }
            _created.Clear();
            _meshesWithHeatmapUv.Clear();
            _outputs.Clear();
            _appliedRendererHash.Clear();
            _appliedClothBsByOrig.Clear();
            _appliedNonClothBsByOrig.Clear();
            _cachedBodyRenderers.Clear();
            _cachedClothTargetSet.Clear();
            _cachedPreWorld = null;
            _cachedPostWorld = null;
            _cachedDeformedRestWorld = null;
            _cachedMatricesValid = false;
            _cachedClassificationValid = false;
            _lastSkeletonHash = null;
            _lastClothConfigHash = null;
            _appliedBodyBsHash = 0;
            _lastAppliedClothBsHash = 0;
            _hadMaterialAspectChange = false;
            _reportMaterialAspectOnce = false;
        }
    }
}
