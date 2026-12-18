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
        private static readonly HashSet<BodyStudioPreviewNode> s_activeNodes = new HashSet<BodyStudioPreviewNode>();
        private static readonly Dictionary<int, int> s_avatarTopoHashes = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> s_avatarBindingRevs = new Dictionary<int, int>();

        internal static void RegisterActiveNode(BodyStudioPreviewNode node)
        {
            if (node != null) s_activeNodes.Add(node);
        }

        internal static void UnregisterActiveNode(BodyStudioPreviewNode node)
        {
            if (node != null) s_activeNodes.Remove(node);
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
                var snapshot = new BodyStudioPreviewNode[s_activeNodes.Count];
                s_activeNodes.CopyTo(snapshot);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    BodyStudioPreviewNode node = snapshot[i];
                    if (node == null || node.IsDisposed) continue;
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

            if (!anyPending && !s_topoCheckPending)
            {
                StopTimerPump();
            }
        }

        static BodyStudioPreviewFilter()
        {
            BodyStudioPreviewState.StateChanged -= OnPreviewStateChanged;
            BodyStudioPreviewState.StateChanged += OnPreviewStateChanged;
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

            if (s_avatarTopoHashes.Count == 0)
            {
                foreach (GameObject avatarRoot in avatars)
                {
                    int id = avatarRoot.GetInstanceID();
                    s_avatarTopoHashes[id] = ComputeAvatarTopologySignature(avatarRoot, tMerge, tProxy);
                }
                return;
            }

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
                if (r is SkinnedMeshRenderer smr)
                {
                    Transform[] bones = smr.bones;
                    hash = unchecked(hash * 31 + (bones != null ? bones.Length : 0));
                    hash = unchecked(hash * 31 + (smr.rootBone != null ? smr.rootBone.GetInstanceID() : 0));
                }
            }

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
                + (BodyStudioPreviewState.ClothPreviewEnabled ? "1|" : "0|")
                + BodyStudioPreviewState.TopologyRevision + "|"
                + draftId;
        }

        private static void OnPreviewStateChanged()
        {
            bool live = BodyStudioPreviewState.LivePreviewEnabled;
            if (PublishedLiveEnabled.Value != live)
                PublishedLiveEnabled.Value = live;

            bool poseActive = BodyStudioPreviewState.IsPosePreviewActive;
            if (poseActive != s_lastPosePreviewActive)
            {
                s_lastPosePreviewActive = poseActive;
                if (s_activeNodes.Count > 0)
                {
                    var snapshot = new BodyStudioPreviewNode[s_activeNodes.Count];
                    s_activeNodes.CopyTo(snapshot);
                    for (int i = 0; i < snapshot.Length; i++)
                    {
                        BodyStudioPreviewNode n = snapshot[i];
                        if (n == null) continue;
                        if (poseActive) n.RestoreBaseMeshesImmediate();
                        else n.OnFrameGroup();
                    }
                }
            }

            string topo = BuildTopologyKey();
            if (!string.Equals(s_lastTopologyKey, topo, StringComparison.Ordinal))
            {
                s_lastTopologyKey = topo;
                PublishedTopologyKey.Value = topo;
            }

            SceneView.RepaintAll();
        }

        private static void DisposeSharedGpu()
        {
            s_topoCheckPending = false;
            s_topoCheckDeadline = 0;
            StopTimerPump();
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
                if (!isActiveDraft)
                {
                    bool isDefault = context.Observe(studio, c => c.IsDefault(), (a, b) => a == b);
                    if (isDefault) continue;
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
                groups.Add(RenderGroup.For(renderers).WithData(avatarRoot, (a, b) => a == b));
            }
        }

        internal static MacaronBodyStudio FindStudioOnAvatar(GameObject avatarRoot)
        {
            if (avatarRoot == null) return null;
            Transform t = MacaronContainer.FindBodyStudio(avatarRoot);
            if (t != null)
            {
                MacaronBodyStudio comp = t.GetComponent<MacaronBodyStudio>();
                if (comp != null && comp.enabled && comp.gameObject.activeInHierarchy) return comp;
            }
            foreach (MacaronBodyStudio comp in avatarRoot.GetComponentsInChildren<MacaronBodyStudio>(true))
            {
                if (comp != null && comp.enabled && comp.gameObject.activeInHierarchy) return comp;
            }
            return null;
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
                Mesh proxyMesh = BodyStudioClothingDetector.GetSharedMesh(proxy);
                if (proxyMesh == null || proxyMesh.vertexCount == 0) continue;

                context.Observe(original, r => BodyStudioClothingDetector.GetSharedMesh(r), (a, b) => a == b);

                pairs.Add((original, proxy));
                baseMeshes[original] = proxyMesh;
            }

            if (pairs.Count == 0)
                return Task.FromResult<IRenderFilterNode>(new BodyStudioPreviewNode(null, null, null));

            var node = new BodyStudioPreviewNode(avatarRoot, pairs, baseMeshes);
            node.RequestFastInitialPass();
            node.OnFrameGroup();
            return Task.FromResult<IRenderFilterNode>(node);
        }

        internal static void AugmentProxyBoneMappings(
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> postWorld)
        {
            for (int i = 0; i < pairs.Count; i++)
            {
                if (!(pairs[i].original is SkinnedMeshRenderer origSmr) || origSmr == null) continue;
                if (!(pairs[i].proxy is SkinnedMeshRenderer proxySmr) || proxySmr == null) continue;

                Transform[] origBones = origSmr.bones;
                Transform[] proxyBones = proxySmr.bones;
                if (origBones == null || proxyBones == null || origBones.Length != proxyBones.Length) continue;

                for (int b = 0; b < proxyBones.Length; b++)
                {
                    Transform pb = proxyBones[b];
                    Transform ob = origBones[b];
                    if (pb == null || ob == null || pb == ob) continue;
                    if (!preWorld.ContainsKey(pb) && preWorld.TryGetValue(ob, out Matrix4x4 preM))
                        preWorld[pb] = preM;
                    if (!postWorld.ContainsKey(pb) && postWorld.TryGetValue(ob, out Matrix4x4 postM))
                        postWorld[pb] = postM;
                }
            }
        }
    }

    internal sealed class BodyStudioPreviewNode : IRenderFilterNode
    {
        private const double ClothBsDebounceSeconds = 0.15;
        private const double InitialRefineDelaySeconds = 0.15;

        private readonly GameObject _avatarRoot;
        private List<(Renderer original, Renderer proxy)> _pairs;
        private readonly Dictionary<Renderer, int> _origToPairIdx = new Dictionary<Renderer, int>();
        private readonly Dictionary<Renderer, Mesh> _baseProxyMeshes;
        private readonly Dictionary<Renderer, Mesh> _outputs = new Dictionary<Renderer, Mesh>();
        private readonly Dictionary<Renderer, string> _appliedRendererHash = new Dictionary<Renderer, string>();
        private readonly List<Mesh> _created = new List<Mesh>();
        private readonly List<Renderer> _cachedBodyRenderers = new List<Renderer>();
        private readonly HashSet<Renderer> _cachedClothTargetSet = new HashSet<Renderer>();
        private string _lastSkeletonHash;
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
                if (_pendingRefinementAt > 0 && _pendingClothBsAt > 0)
                    return Math.Min(_pendingRefinementAt, _pendingClothBsAt);
                return _pendingRefinementAt > 0 ? _pendingRefinementAt : _pendingClothBsAt;
            }
        }

        internal void RequestFastInitialPass()
        {
            _fastInitialPass = true;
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

        internal void RestoreBaseMeshesImmediate()
        {
            if (_pairs == null || _baseProxyMeshes == null) return;
            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                Renderer proxy = _pairs[i].proxy;
                if (orig == null || proxy == null) continue;
                if (_baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) && baseMesh != null)
                    BodyStudioClothingDetector.SetSharedMesh(proxy, baseMesh);
            }
            _appliedRendererHash.Clear();
            _lastSkeletonHash = null;
            _lastAppliedClothBsHash = 0;
            _pendingClothBsAt = 0;
            _pendingRefinementAt = 0;
            _cachedClassificationValid = false;
        }

        public RenderAspects WhatChanged => RenderAspects.Mesh;

        public Task<IRenderFilterNode> Refresh(
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context,
            RenderAspects updatedAspects)
        {
            if ((updatedAspects & RenderAspects.Mesh) != 0 || _pairs == null || _baseProxyMeshes == null || proxyPairs == null)
                return Task.FromResult<IRenderFilterNode>(null);

            var nextPairs = new List<(Renderer original, Renderer proxy)>();
            var nextProxies = new HashSet<Renderer>();
            var nextOrigSet = new HashSet<Renderer>();
            var oldProxyByOrig = new Dictionary<Renderer, Renderer>(_pairs.Count);
            for (int i = 0; i < _pairs.Count; i++)
            {
                if (_pairs[i].original != null) oldProxyByOrig[_pairs[i].original] = _pairs[i].proxy;
            }
            HashSet<Mesh> createdSet = _created.Count > 0 ? new HashSet<Mesh>(_created) : null;

            foreach (var (original, proxy) in proxyPairs)
            {
                if (original == null || proxy == null) continue;
                if (!_baseProxyMeshes.TryGetValue(original, out Mesh baseMesh) || baseMesh == null)
                    return Task.FromResult<IRenderFilterNode>(null);

                Mesh proxyMesh = BodyStudioClothingDetector.GetSharedMesh(proxy);
                if (proxyMesh == null || proxyMesh.vertexCount == 0)
                    return Task.FromResult<IRenderFilterNode>(null);

                if (proxyMesh != baseMesh && (createdSet == null || !createdSet.Contains(proxyMesh)))
                    return Task.FromResult<IRenderFilterNode>(null);

                context?.Observe(original, r => BodyStudioClothingDetector.GetSharedMesh(r), (a, b) => a == b);

                if (oldProxyByOrig.TryGetValue(original, out Renderer prevProxy) && prevProxy != proxy)
                    _appliedRendererHash.Remove(original);

                nextPairs.Add((original, proxy));
                nextProxies.Add(proxy);
                nextOrigSet.Add(original);
            }

            if (nextPairs.Count == 0)
                return Task.FromResult<IRenderFilterNode>(null);

            // Restore any replaced proxy that still references a mesh owned by this node
            // without touching BlendShape weights (preserve upstream nodes such as FaceFix).
            if (createdSet != null)
            {
                for (int i = 0; i < _pairs.Count; i++)
                {
                    Renderer oldOrig = _pairs[i].original;
                    Renderer oldProxy = _pairs[i].proxy;
                    if (oldOrig == null || oldProxy == null || nextProxies.Contains(oldProxy)) continue;
                    Mesh cur = BodyStudioClothingDetector.GetSharedMesh(oldProxy);
                    if (cur != null && createdSet.Contains(cur)
                        && _baseProxyMeshes.TryGetValue(oldOrig, out Mesh oldBase) && oldBase != null)
                    {
                        BodyStudioClothingDetector.SetSharedMesh(oldProxy, oldBase);
                    }
                }
            }

            if (_appliedRendererHash.Count > 0)
            {
                var removed = new List<Renderer>();
                foreach (Renderer key in _appliedRendererHash.Keys)
                    if (key == null || !nextOrigSet.Contains(key)) removed.Add(key);
                for (int i = 0; i < removed.Count; i++)
                    _appliedRendererHash.Remove(removed[i]);
            }

            _pairs = nextPairs;
            RebuildPairIndex();
            return Task.FromResult<IRenderFilterNode>(this);
        }

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (original == null || proxy == null) return;
            if (BodyStudioPreviewState.IsPosePreviewActive)
            {
                if (_baseProxyMeshes != null && _baseProxyMeshes.TryGetValue(original, out Mesh baseMesh) && baseMesh != null)
                    BodyStudioClothingDetector.SetSharedMesh(proxy, baseMesh);
                return;
            }
            if (_outputs.TryGetValue(original, out Mesh mesh) && mesh != null)
            {
                BodyStudioClothingDetector.SetSharedMesh(proxy, mesh);
            }
        }

        public void OnFrameGroup()
        {
            if (_disposed || _avatarRoot == null || _pairs == null || _pairs.Count == 0 || _baseProxyMeshes == null) return;
            // While AnimationMode pose preview is active, swap proxies back to their clean un-baked meshes so the live
            // bone pivots drive posed hands/fingers cleanly with zero pre-baked rest-space stretching or shearing.
            if (BodyStudioPreviewState.IsPosePreviewActive)
            {
                RestoreBaseMeshesImmediate();
                return;
            }

            BodyStudioDraft draft = BodyStudioPreviewState.GetDraftOverrideFor(_avatarRoot);
            MacaronBodyStudio studio = BodyStudioPreviewFilter.FindStudioOnAvatar(_avatarRoot);
            if (draft == null && studio == null) return;

            BodyMainParams activeMain = draft != null ? draft.main : studio.main;
            BodyFineParams activeFine = draft != null ? draft.fine : studio.fine;
            BodyProtectionSettings activeProtection = (draft != null ? draft.protection : studio.protection) ?? BodyProtectionSettings.Default();
            BodyClothSettings activeCloth = (draft != null ? draft.cloth : studio.cloth) ?? BodyClothSettings.Default();
            bool clothPreviewOn = BodyStudioPreviewState.ClothPreviewEnabled && activeCloth.enabled;
            bool respectShapes = clothPreviewOn && activeCloth.respectActiveBlendShapes;

            string skeletonHash = (clothPreviewOn ? "C1|" : "C0|")
                + (BodyStudioPreviewState.IsInteractiveDrag ? "D1|" : "D0|")
                + "B" + BodyStudioPreviewFilter.GetAvatarBindingRevision(_avatarRoot) + "|"
                + (draft != null ? draft.ComputePreviewHash() : studio.ComputePreviewHash());

            double now = EditorApplication.timeSinceStartup;
            bool isFastPass = _fastInitialPass;
            if (isFastPass) _fastInitialPass = false;

            bool skeletonChanged = !string.Equals(_lastSkeletonHash, skeletonHash, StringComparison.Ordinal);
            bool refineDue = _pendingRefinementAt > 0 && now >= _pendingRefinementAt;
            if (refineDue) _pendingRefinementAt = 0;
            if (isFastPass)
            {
                _pendingRefinementAt = now + InitialRefineDelaySeconds;
                BodyStudioPreviewFilter.EnsureTimerPump();
            }
            else if (skeletonChanged && _pendingRefinementAt > 0)
            {
                _pendingRefinementAt = 0;
            }

            bool hasFloorOffset = Mathf.Abs(activeProtection.floorOffsetY) > 1e-4f;
            bool isDefault = (draft != null ? draft.IsDefault() : studio.IsDefault()) && !hasFloorOffset;

            if (isDefault)
            {
                if (!skeletonChanged && !refineDue && _created.Count == 0 && _appliedRendererHash.Count == _pairs.Count)
                    return;

                var oldMeshes = new List<Mesh>(_created);
                _outputs.Clear();
                _appliedRendererHash.Clear();
                _created.Clear();
                _cachedBodyRenderers.Clear();
                _cachedClothTargetSet.Clear();
                _cachedClassificationValid = false;
                _lastSkeletonHash = skeletonHash;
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
                        _appliedRendererHash[orig] = skeletonHash;
                        BodyStudioClothingDetector.SetSharedMesh(proxy, baseMesh);
                    }
                }

                for (int i = 0; i < oldMeshes.Count; i++)
                {
                    if (oldMeshes[i] != null) Object.DestroyImmediate(oldMeshes[i]);
                }
                if (refineDue) SceneView.RepaintAll();
                return;
            }

            if (isFastPass)
            {
                _cachedBodyRenderers.Clear();
                _cachedClothTargetSet.Clear();
                _cachedClassificationValid = false;
            }
            else if (clothPreviewOn && (!_cachedClassificationValid || skeletonChanged))
            {
                RefreshClothingClassification(activeCloth);
            }
            else if (!clothPreviewOn)
            {
                _cachedBodyRenderers.Clear();
                _cachedClothTargetSet.Clear();
                _cachedClassificationValid = true;
            }

            int clothBsHash = 0;
            bool committedClothBs = false;
            if (!isFastPass && respectShapes && _cachedBodyRenderers.Count > 0 && _cachedClothTargetSet.Count > 0)
            {
                clothBsHash = ComputeRelevantBlendShapeHash(
                    _cachedBodyRenderers, _cachedClothTargetSet, _origToPairIdx, _pairs, _baseProxyMeshes);
            }

            int effectiveClothBsHash = _lastAppliedClothBsHash;
            if (skeletonChanged || isFastPass || refineDue || !respectShapes)
            {
                effectiveClothBsHash = clothBsHash;
                _lastAppliedClothBsHash = clothBsHash;
                _pendingClothBsAt = 0;
            }
            else if (clothBsHash != _lastAppliedClothBsHash)
            {
                if (_pendingClothBsAt > 0 && clothBsHash == _pendingClothBsHash && now >= _pendingClothBsAt)
                {
                    effectiveClothBsHash = clothBsHash;
                    _lastAppliedClothBsHash = clothBsHash;
                    _pendingClothBsAt = 0;
                    committedClothBs = true;
                }
                else
                {
                    if (_pendingClothBsAt == 0 || clothBsHash != _pendingClothBsHash)
                    {
                        _pendingClothBsHash = clothBsHash;
                        _pendingClothBsAt = now + ClothBsDebounceSeconds;
                        BodyStudioPreviewFilter.EnsureTimerPump();
                    }
                    effectiveClothBsHash = _lastAppliedClothBsHash;
                }
            }
            else if (_pendingClothBsAt > 0)
            {
                _pendingClothBsAt = 0;
            }

            // Collect only active, enabled renderers whose desired hash changed (lazy per-renderer updates).
            var needUpdate = new List<(int pairIdx, string desiredHash, bool isClothTarget)>();
            bool anyClothNeeded = false;
            bool hasBodyRefs = _cachedBodyRenderers.Count > 0;

            for (int i = 0; i < _pairs.Count; i++)
            {
                Renderer orig = _pairs[i].original;
                Renderer proxy = _pairs[i].proxy;
                if (orig == null || proxy == null) continue;
                if (!orig.gameObject.activeInHierarchy || !orig.enabled) continue;
                if (!_baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) || baseMesh == null) continue;

                bool isClothTarget = !isFastPass && clothPreviewOn && hasBodyRefs && _cachedClothTargetSet.Contains(orig);
                string desiredHash = isFastPass
                    ? skeletonHash + "|FAST"
                    : (isClothTarget ? skeletonHash + "|BS" + effectiveClothBsHash : skeletonHash);

                if (_appliedRendererHash.TryGetValue(orig, out string appliedHash)
                    && string.Equals(appliedHash, desiredHash, StringComparison.Ordinal)
                    && _outputs.TryGetValue(orig, out Mesh existingOut)
                    && existingOut != null)
                {
                    continue;
                }

                needUpdate.Add((i, desiredHash, isClothTarget));
                if (isClothTarget) anyClothNeeded = true;
            }

            if (needUpdate.Count == 0)
            {
                _lastSkeletonHash = skeletonHash;
                return;
            }

            var stagedUpdates = new List<(Renderer orig, Renderer proxy, Mesh mesh, string hash)>(needUpdate.Count);
            var stagedCreated = new List<Mesh>(needUpdate.Count);

            try
            {
                BodyBoneMap boneMap = BodyStudioBoneResolver.Resolve(_avatarRoot);
                BodyStudioBoneResolver.ComputePrePostBoneMatrices(
                    _avatarRoot,
                    boneMap,
                    in activeMain,
                    in activeFine,
                    in activeProtection,
                    out Dictionary<Transform, Matrix4x4> preWorld,
                    out Dictionary<Transform, Matrix4x4> postWorld);

                BodyStudioPreviewFilter.AugmentProxyBoneMappings(_pairs, preWorld, postWorld);

                var bodyRefs = anyClothNeeded ? BuildBodyRefs(_cachedBodyRenderers) : null;
                BodyStudioPreviewGPU gpu = anyClothNeeded && bodyRefs != null && bodyRefs.Count > 0
                    ? BodyStudioPreviewFilter.GetGpuSolver()
                    : null;

                for (int u = 0; u < needUpdate.Count; u++)
                {
                    var item = needUpdate[u];
                    Renderer orig = _pairs[item.pairIdx].original;
                    Renderer proxy = _pairs[item.pairIdx].proxy;
                    Mesh baseMesh = _baseProxyMeshes[orig];
                    Renderer weightSrc = PickWeightSource(orig, proxy, baseMesh);

                    Mesh previewMesh = null;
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
                            weightSrc);

                        if (!string.IsNullOrEmpty(fallbackWarning))
                            BodyStudioPreviewFilter.LogWarningOnce(fallbackWarning, studio);
                    }
                    else if (!isFastPass && BodyStudioPreviewState.IsInteractiveDrag
                        && _outputs.TryGetValue(orig, out Mesh existingMesh)
                        && existingMesh != null
                        && existingMesh != baseMesh
                        && BodyStudioPreviewGPU.UpdateSkeletonDeltaPreviewMeshInPlace(
                            existingMesh, proxy, baseMesh, preWorld, postWorld, weightSrc))
                    {
                        stagedUpdates.Add((orig, proxy, existingMesh, item.desiredHash));
                        continue;
                    }
                    else
                    {
                        previewMesh = BodyStudioPreviewGPU.CreateSkeletonDeltaPreviewMesh(
                            proxy, baseMesh, preWorld, postWorld, weightSrc, forceFast: isFastPass);
                    }

                    if (previewMesh != null)
                    {
                        stagedUpdates.Add((orig, proxy, previewMesh, item.desiredHash));
                        stagedCreated.Add(previewMesh);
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

            for (int i = 0; i < stagedUpdates.Count; i++)
            {
                OnFrame(stagedUpdates[i].orig, stagedUpdates[i].proxy);
            }

            for (int i = 0; i < replacedMeshes.Count; i++)
            {
                if (replacedMeshes[i] != null && !retained.Contains(replacedMeshes[i]))
                    Object.DestroyImmediate(replacedMeshes[i]);
            }

            _lastSkeletonHash = skeletonHash;
            if (refineDue || committedClothBs)
            {
                SceneView.RepaintAll();
            }
        }

        private void RefreshClothingClassification(BodyClothSettings activeCloth)
        {
            _cachedBodyRenderers.Clear();
            _cachedClothTargetSet.Clear();
            BodyClothingClassification classification = BodyStudioClothingDetector.Detect(_avatarRoot, activeCloth, false);
            for (int i = 0; i < classification.ClothingTargets.Count; i++)
            {
                BodyClothingTarget t = classification.ClothingTargets[i];
                if (t != null && !t.IsExcludedByUser && t.Renderer != null)
                    _cachedClothTargetSet.Add(t.Renderer);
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
            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                Renderer br = bodyRenderers[i];
                if (br == null) continue;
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

        private static Renderer PickWeightSource(Renderer orig, Renderer proxy, Mesh baseMesh)
        {
            if (baseMesh != null && proxy is SkinnedMeshRenderer pSmr && pSmr != null && pSmr.sharedMesh != null
                && pSmr.sharedMesh.blendShapeCount == baseMesh.blendShapeCount)
            {
                return proxy;
            }
            return orig;
        }

        private static int ComputeRelevantBlendShapeHash(
            List<Renderer> bodyRenderers,
            HashSet<Renderer> clothTargetSet,
            Dictionary<Renderer, int> origToPairIdx,
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Renderer, Mesh> baseProxyMeshes)
        {
            unchecked
            {
                int hash = 17;
                for (int i = 0; i < bodyRenderers.Count; i++)
                {
                    Renderer br = bodyRenderers[i];
                    if (br == null) continue;
                    hash = AccumulateRendererBlendShapeHash(hash, br, origToPairIdx, pairs, baseProxyMeshes);
                }

                foreach (Renderer cr in clothTargetSet)
                {
                    if (cr == null || !cr.gameObject.activeInHierarchy || !cr.enabled) continue;
                    hash = AccumulateRendererBlendShapeHash(hash, cr, origToPairIdx, pairs, baseProxyMeshes);
                }

                return hash;
            }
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

        public void Dispose()
        {
            _disposed = true;
            _pendingRefinementAt = 0;
            _pendingClothBsAt = 0;
            BodyStudioPreviewFilter.UnregisterActiveNode(this);
            if (_created.Count > 0 && _pairs != null && _baseProxyMeshes != null)
            {
                var createdSet = new HashSet<Mesh>(_created);
                for (int i = 0; i < _pairs.Count; i++)
                {
                    Renderer orig = _pairs[i].original;
                    Renderer proxy = _pairs[i].proxy;
                    if (orig == null || proxy == null) continue;
                    Mesh cur = BodyStudioClothingDetector.GetSharedMesh(proxy);
                    if (cur != null && createdSet.Contains(cur) && _baseProxyMeshes.TryGetValue(orig, out Mesh baseMesh) && baseMesh != null)
                    {
                        // Restore only the base mesh; never overwrite BlendShape weights owned by upstream nodes (e.g. FaceFix).
                        BodyStudioClothingDetector.SetSharedMesh(proxy, baseMesh);
                    }
                }
            }

            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
            _outputs.Clear();
            _appliedRendererHash.Clear();
            _cachedBodyRenderers.Clear();
            _cachedClothTargetSet.Clear();
            _cachedClassificationValid = false;
            _lastSkeletonHash = null;
            _lastAppliedClothBsHash = 0;
        }
    }
}
