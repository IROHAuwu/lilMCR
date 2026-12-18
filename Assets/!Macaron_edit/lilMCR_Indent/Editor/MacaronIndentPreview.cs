using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
#if LILMCR_VRCSDK_AVATARS
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDKBase.Editor.BuildPipeline;
#endif

namespace liltoon_MCR.Indent
{
    public enum PreviewShapeMode
    {
        Finger = 0,
        Hand = 1,
        Custom = 2,
    }

    public enum PreviewSenderIdentity
    {
        Other = 0,
        SelfLeft = 1,
        SelfRight = 2,
    }

    public enum PreviewHandleTool
    {
        Move = 0,
        Rotate = 1,
    }

    /// <summary>
    /// Non-destructive Scene View fake-hand MPB preview, Play Mode test-hand spawner,
    /// and VRCSDK build-guard cleanup for lilMCR Contact Indent.
    /// </summary>
    [InitializeOnLoad]
    public static class MacaronIndentPreview
    {
        public const int BufferSize = 9;
        public const int MaxContacts = 8;
        public const int SelfIndex = 8;

        public const float FingerRadius = 0.006f;
        public const float HandRadius = 0.014f;
        public const float HandHeight = 0.056f;
        public const float DefaultCustomRadius = 0.02f;
        public const float DefaultCustomHeight = 0.05f;

        public const uint TagBitFinger = 1u << 0;
        public const uint TagBitHand = 1u << 1;
        public const uint TagBitFingerLittle = 1u << 2;
        public const uint TagBitCustom = 1u << 3;
        public const uint TagBitHandL = 1u << 4;
        public const uint TagBitHandR = 1u << 5;
        public const uint TagBitFingerL = 1u << 6;
        public const uint TagBitFingerR = 1u << 7;

        public struct ContactSpec
        {
            public Matrix4x4 Transform;
            public int PlayerId;
            public uint TagMask;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct BitCast32
        {
            [FieldOffset(0)] public int IntValue;
            [FieldOffset(0)] public uint UIntValue;
            [FieldOffset(0)] public float FloatValue;
        }

        public const string SceneTestHandName = "lilMCR_TestHand";

        private static readonly int TransformsPropId = Shader.PropertyToID("_VRChatContact_Transforms_MCR_Indent");
        private static readonly int DataPropId = Shader.PropertyToID("_VRChatContact_Data_MCR_Indent");

        private static readonly Matrix4x4[] TransformsBuffer = new Matrix4x4[BufferSize];
        private static readonly Vector4[] DataBuffer = new Vector4[BufferSize];
        private static readonly MaterialPropertyBlock SharedBlock = new MaterialPropertyBlock();
        private static readonly HashSet<Renderer> TrackedRenderers = new HashSet<Renderer>();


        public const string CoordinatorId = "lilMCR.Indent";
        private const int MpbPriority = 0;
        private static bool suspendedByCoordinator;

        private sealed class SlotPreview
        {
            public Material Source;
            public Material Temporary;
            public bool Enabled;
            public int SourceRevision;
            public int Version;
        }
        private static readonly Dictionary<(Renderer, int), SlotPreview> SlotPreviews =
            new Dictionary<(Renderer, int), SlotPreview>();

        // Preview materials are never assigned to a saved renderer: Unity's Undo snapshots
        // otherwise retain the temporary object ID when an avatar is deleted.
        public static event Action<Renderer[]> ScopedPreviewTargetsChanged;
        public static event Action ScopedPreviewStateChanged;
        private static readonly HashSet<Renderer> PublishedPreviewTargets = new HashSet<Renderer>();
        private static readonly List<Material> ProxyMaterialsScratch = new List<Material>();
        private static readonly HashSet<Renderer> CurrentPreviewTargets = new HashSet<Renderer>();
        private static readonly HashSet<ScopedProxySession> ActiveProxySessions = new HashSet<ScopedProxySession>();
        private static readonly List<ScopedProxySession> SessionScratch = new List<ScopedProxySession>();
        private static readonly List<int> SlotRemoveScratch = new List<int>();
        private static readonly List<Renderer> ProxyDisposeScratch = new List<Renderer>();
        private static readonly HashSet<Renderer> KeepProxyScratch = new HashSet<Renderer>();
        private static readonly Dictionary<Material, Material> OwnedCloneUpstream = new Dictionary<Material, Material>();
        private static ScopedProxySession defaultProxySession;

        public static Renderer[] GetScopedPreviewTargets()
        {
            var targets = new Renderer[PublishedPreviewTargets.Count];
            PublishedPreviewTargets.CopyTo(targets);
            return targets;
        }

        private static void NotifyScopedPreviewStateChanged()
        {
            ScopedPreviewStateChanged?.Invoke();
        }

        private static void PublishPreviewTargets()
        {
            CurrentPreviewTargets.Clear();
            foreach (var key in SlotPreviews.Keys)
                if (key.Item1 != null) CurrentPreviewTargets.Add(key.Item1);
            if (PublishedPreviewTargets.SetEquals(CurrentPreviewTargets)) return;
            PublishedPreviewTargets.Clear();
            PublishedPreviewTargets.UnionWith(CurrentPreviewTargets);
            var targets = new Renderer[PublishedPreviewTargets.Count];
            PublishedPreviewTargets.CopyTo(targets);
            ScopedPreviewTargetsChanged?.Invoke(targets);
        }

        /// <summary>
        /// Tracks per-node scoped preview material overrides applied to ephemeral NDMF preview proxies.
        /// Reuses SlotPreview.Temporary when the proxy slot still holds Source; clones the upstream proxy
        /// material otherwise so chained preview filters (e.g. Sheer Hair / Color Changer) compose safely.
        /// Only clones created by this session are destroyed on release or Dispose().
        /// </summary>
        public sealed class ScopedProxySession : IDisposable
        {
            private sealed class SlotOverride
            {
                public Renderer Original;
                public Material SourceTemp;
                public Material UpstreamBase;
                public Material Applied;
                public bool OwnsApplied;
                public int AppliedVersion;
            }

            private readonly Dictionary<Renderer, Dictionary<int, SlotOverride>> overridesByProxy =
                new Dictionary<Renderer, Dictionary<int, SlotOverride>>();
            private bool disposed;

            public ScopedProxySession()
            {
                ActiveProxySessions.Add(this);
            }

            public void Apply(Renderer original, Renderer proxy)
            {
                if (disposed || original == null || proxy == null || original == proxy ||
                    (proxy.gameObject.hideFlags & HideFlags.DontSaveInEditor) == 0) return;

                proxy.GetSharedMaterials(ProxyMaterialsScratch);
                Material[] writableMats = null;
                overridesByProxy.TryGetValue(proxy, out Dictionary<int, SlotOverride> proxyOverrides);

                for (int slot = 0; slot < ProxyMaterialsScratch.Count; slot++)
                {
                    Material currentMat = ProxyMaterialsScratch[slot];
                    SlotOverride existing = null;
                    bool hasExisting = proxyOverrides != null && proxyOverrides.TryGetValue(slot, out existing);
                    bool hasPreview = SlotPreviews.TryGetValue((original, slot), out SlotPreview p) && p.Temporary != null;

                    if (!hasPreview)
                    {
                        if (hasExisting)
                        {
                            if (currentMat == existing.Applied)
                            {
                                if (writableMats == null) writableMats = proxy.sharedMaterials;
                                if (slot < writableMats.Length && writableMats[slot] == existing.Applied && existing.UpstreamBase != null)
                                    writableMats[slot] = existing.UpstreamBase;
                            }
                            DestroyOverrideIfOwned(existing);
                            proxyOverrides.Remove(slot);
                        }
                        continue;
                    }

                    if (hasExisting && currentMat == existing.Applied)
                    {
                        if (existing.SourceTemp == p.Temporary && existing.Original == original)
                        {
                            if (existing.OwnsApplied && existing.AppliedVersion != p.Version && existing.Applied != null)
                            {
                                CopyIndentProperties(p.Temporary, existing.Applied);
                                existing.Applied.SetFloat("_MCR_IndentEnable", p.Enabled ? 1f : 0f);
                                MacaronCore.SyncShaderKeywords(existing.Applied);
                                existing.AppliedVersion = p.Version;
                            }
                            continue;
                        }

                        // SlotPreview was recreated; unwrap back to UpstreamBase before re-applying.
                        currentMat = existing.UpstreamBase;
                        DestroyOverrideIfOwned(existing);
                        proxyOverrides.Remove(slot);
                        hasExisting = false;
                    }
                    else if (hasExisting)
                    {
                        // Upstream filter replaced the slot material; drop stale override safely.
                        DestroyOverrideIfOwned(existing);
                        proxyOverrides.Remove(slot);
                        hasExisting = false;
                    }

                    if (currentMat == null) continue;

                    Material applied;
                    bool ownsApplied;
                    if (currentMat == p.Source)
                    {
                        applied = p.Temporary;
                        ownsApplied = false;
                    }
                    else
                    {
                        if (!currentMat.HasProperty("_MCR_IndentEnable")) continue;
                        applied = new Material(currentMat)
                        {
                            name = currentMat.name + MacaronIndent.PreviewMaterialSuffix,
                            hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave,
                        };
                        CopyIndentProperties(p.Temporary, applied);
                        applied.SetFloat("_MCR_IndentEnable", p.Enabled ? 1f : 0f);
                        MacaronCore.SyncShaderKeywords(applied);
                        OwnedCloneUpstream[applied] = currentMat;
                        ownsApplied = true;
                    }

                    if (proxyOverrides == null)
                    {
                        proxyOverrides = new Dictionary<int, SlotOverride>();
                        overridesByProxy.Add(proxy, proxyOverrides);
                    }
                    proxyOverrides[slot] = new SlotOverride
                    {
                        Original = original,
                        SourceTemp = p.Temporary,
                        UpstreamBase = currentMat,
                        Applied = applied,
                        OwnsApplied = ownsApplied,
                        AppliedVersion = p.Version,
                    };

                    if (writableMats == null) writableMats = proxy.sharedMaterials;
                    if (slot < writableMats.Length) writableMats[slot] = applied;
                }

                // Release any recorded slot index beyond the proxy's current material count.
                if (proxyOverrides != null)
                {
                    SlotRemoveScratch.Clear();
                    foreach (var kv in proxyOverrides)
                    {
                        if (kv.Key >= ProxyMaterialsScratch.Count)
                        {
                            DestroyOverrideIfOwned(kv.Value);
                            SlotRemoveScratch.Add(kv.Key);
                        }
                    }
                    for (int i = 0; i < SlotRemoveScratch.Count; i++) proxyOverrides.Remove(SlotRemoveScratch[i]);
                    SlotRemoveScratch.Clear();
                    if (proxyOverrides.Count == 0) overridesByProxy.Remove(proxy);
                }

                if (writableMats != null) proxy.sharedMaterials = writableMats;
                CopyScopedContacts(original, proxy);
            }

            public void PruneRemovedProxies(IReadOnlyList<(Renderer original, Renderer proxy)> currentPairs)
            {
                if (overridesByProxy.Count == 0) return;
                KeepProxyScratch.Clear();
                if (currentPairs != null)
                {
                    for (int i = 0; i < currentPairs.Count; i++)
                    {
                        if (currentPairs[i].proxy != null) KeepProxyScratch.Add(currentPairs[i].proxy);
                    }
                }
                ProxyDisposeScratch.Clear();
                foreach (Renderer proxy in overridesByProxy.Keys)
                {
                    if (proxy == null || !KeepProxyScratch.Contains(proxy)) ProxyDisposeScratch.Add(proxy);
                }
                for (int i = 0; i < ProxyDisposeScratch.Count; i++)
                {
                    ReleaseProxy(ProxyDisposeScratch[i]);
                }
                ProxyDisposeScratch.Clear();
                KeepProxyScratch.Clear();
            }

            internal void ReleaseTemporary(Material temporary)
            {
                if (overridesByProxy.Count == 0 || temporary == null) return;
                ProxyDisposeScratch.Clear();
                foreach (var pair in overridesByProxy)
                {
                    Renderer proxy = pair.Key;
                    if (proxy == null)
                    {
                        foreach (SlotOverride ov in pair.Value.Values) DestroyOverrideIfOwned(ov);
                        ProxyDisposeScratch.Add(proxy);
                        continue;
                    }
                    Material[] mats = null;
                    SlotRemoveScratch.Clear();
                    foreach (var slotPair in pair.Value)
                    {
                        SlotOverride ov = slotPair.Value;
                        if (ov.SourceTemp != temporary && ov.Applied != temporary) continue;
                        if (mats == null) mats = proxy.sharedMaterials;
                        if (slotPair.Key < mats.Length && mats[slotPair.Key] == ov.Applied && ov.UpstreamBase != null)
                            mats[slotPair.Key] = ov.UpstreamBase;
                        DestroyOverrideIfOwned(ov);
                        SlotRemoveScratch.Add(slotPair.Key);
                    }
                    if (mats != null) proxy.sharedMaterials = mats;
                    for (int i = 0; i < SlotRemoveScratch.Count; i++) pair.Value.Remove(SlotRemoveScratch[i]);
                    SlotRemoveScratch.Clear();
                    if (pair.Value.Count == 0) ProxyDisposeScratch.Add(proxy);
                }
                for (int i = 0; i < ProxyDisposeScratch.Count; i++) overridesByProxy.Remove(ProxyDisposeScratch[i]);
                ProxyDisposeScratch.Clear();
            }

            private void ReleaseProxy(Renderer proxy)
            {
                if (!overridesByProxy.TryGetValue(proxy, out Dictionary<int, SlotOverride> proxyOverrides)) return;
                if (proxy != null)
                {
                    Material[] mats = proxy.sharedMaterials;
                    bool changed = false;
                    foreach (var slotPair in proxyOverrides)
                    {
                        SlotOverride ov = slotPair.Value;
                        if (slotPair.Key < mats.Length && mats[slotPair.Key] == ov.Applied && ov.UpstreamBase != null)
                        {
                            mats[slotPair.Key] = ov.UpstreamBase;
                            changed = true;
                        }
                        DestroyOverrideIfOwned(ov);
                    }
                    if (changed) proxy.sharedMaterials = mats;
                }
                else
                {
                    foreach (SlotOverride ov in proxyOverrides.Values) DestroyOverrideIfOwned(ov);
                }
                overridesByProxy.Remove(proxy);
            }

            private static void DestroyOverrideIfOwned(SlotOverride ov)
            {
                if (ov == null || !ov.OwnsApplied || ov.Applied == null) return;
                OwnedCloneUpstream.Remove(ov.Applied);
                UnityEngine.Object.DestroyImmediate(ov.Applied);
                ov.Applied = null;
                ov.OwnsApplied = false;
            }

            internal void ReleaseAll()
            {
                if (overridesByProxy.Count == 0) return;
                ProxyDisposeScratch.Clear();
                foreach (Renderer proxy in overridesByProxy.Keys) ProxyDisposeScratch.Add(proxy);
                for (int i = 0; i < ProxyDisposeScratch.Count; i++) ReleaseProxy(ProxyDisposeScratch[i]);
                ProxyDisposeScratch.Clear();
                overridesByProxy.Clear();
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                ActiveProxySessions.Remove(this);
                ReleaseAll();
            }
        }

        private static void CopyIndentProperties(Material src, Material dst)
        {
            if (src == null || dst == null || src.shader == null || dst.shader == null) return;
            Shader shader = src.shader;
            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                if (!name.StartsWith("_MCR_Indent", StringComparison.Ordinal)) continue;
                if (!dst.HasProperty(name)) continue;
                var type = shader.GetPropertyType(i);
                switch (type)
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        dst.SetColor(name, src.GetColor(name));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        dst.SetVector(name, src.GetVector(name));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range:
                        dst.SetFloat(name, src.GetFloat(name));
                        break;
#if UNITY_2021_1_OR_NEWER
                    case UnityEngine.Rendering.ShaderPropertyType.Int:
                        dst.SetInteger(name, src.GetInteger(name));
                        break;
#else
                    case UnityEngine.Rendering.ShaderPropertyType.Int:
                        dst.SetInt(name, src.GetInt(name));
                        break;
#endif
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        dst.SetTexture(name, src.GetTexture(name));
                        dst.SetTextureScale(name, src.GetTextureScale(name));
                        dst.SetTextureOffset(name, src.GetTextureOffset(name));
                        break;
                }
            }
        }

        public static void ApplyScopedPreviewProxy(Renderer original, Renderer proxy)
        {
            if (defaultProxySession == null) defaultProxySession = new ScopedProxySession();
            defaultProxySession.Apply(original, proxy);
        }

        private static void CopyScopedContacts(Renderer original, Renderer proxy)
        {
            ProxyBlock.Clear();
            original.GetPropertyBlock(ProxyBlock);
            ProxyBlock.GetMatrixArray(TransformsPropId, ProxyTransformScratch);
            ProxyBlock.GetVectorArray(DataPropId, ProxyDataScratch);
            if (ProxyTransformScratch.Count != BufferSize || ProxyDataScratch.Count != BufferSize) return;
            ProxyBlock.Clear();
            proxy.GetPropertyBlock(ProxyBlock);
            ProxyBlock.SetMatrixArray(TransformsPropId, ProxyTransformScratch);
            ProxyBlock.SetVectorArray(DataPropId, ProxyDataScratch);
            proxy.SetPropertyBlock(ProxyBlock);
        }

        private static void RestoreProxyMaterial(Material temporary)
        {
            if (ActiveProxySessions.Count == 0 || temporary == null) return;
            SessionScratch.Clear();
            SessionScratch.AddRange(ActiveProxySessions);
            for (int i = 0; i < SessionScratch.Count; i++)
            {
                SessionScratch[i].ReleaseTemporary(temporary);
            }
            SessionScratch.Clear();
        }

        private static void ReleaseAllProxySessions()
        {
            if (ActiveProxySessions.Count > 0)
            {
                SessionScratch.Clear();
                SessionScratch.AddRange(ActiveProxySessions);
                for (int i = 0; i < SessionScratch.Count; i++)
                {
                    SessionScratch[i].ReleaseAll();
                }
                SessionScratch.Clear();
            }
            OwnedCloneUpstream.Clear();
        }

        private static void DisposeAllProxySessions()
        {
            if (ActiveProxySessions.Count > 0)
            {
                SessionScratch.Clear();
                SessionScratch.AddRange(ActiveProxySessions);
                for (int i = 0; i < SessionScratch.Count; i++)
                {
                    SessionScratch[i].Dispose();
                }
                SessionScratch.Clear();
            }
            defaultProxySession = null;
            OwnedCloneUpstream.Clear();
        }

        private static readonly HashSet<Material> EditedPreviewSources = new HashSet<Material>();

        public static Material UnwrapMaterial(Material material)
        {
            if (material == null || (material.hideFlags & HideFlags.DontSaveInEditor) == 0) return material;
            if (OwnedCloneUpstream.TryGetValue(material, out Material upstream) && upstream != null) return upstream;
            foreach (var preview in SlotPreviews.Values)
                if (preview.Temporary == material && preview.Source != null) return preview.Source;
            return material;
        }

        internal static Material ResolvePreviewSource(Material material)
        {
            return UnwrapMaterial(material);
        }

        internal static void SyncEditablePreviewSources()
        {
            bool changed = false;
            foreach (var preview in SlotPreviews.Values)
            {
                if (preview.Source == null || preview.Temporary == null) continue;
                int revision = EditorUtility.GetDirtyCount(preview.Source);
                if (revision == preview.SourceRevision) continue;
                preview.SourceRevision = revision;
                if (preview.Temporary.shader != preview.Source.shader)
                    preview.Temporary.shader = preview.Source.shader;
                preview.Temporary.CopyPropertiesFromMaterial(preview.Source);
                if (preview.Temporary.HasProperty("_MCR_IndentEnable"))
                {
                    preview.Temporary.SetFloat("_MCR_IndentEnable", preview.Enabled ? 1f : 0f);
                    MacaronCore.SyncShaderKeywords(preview.Temporary);
                }
                preview.Version++;
                if (EditorUtility.IsPersistent(preview.Source) && EditorUtility.IsDirty(preview.Source))
                    EditedPreviewSources.Add(preview.Source);
                changed = true;
            }
            if (changed) SceneView.RepaintAll();
        }

        private static void SaveEditedPreviewSources()
        {
            foreach (Material source in EditedPreviewSources)
                if (source != null) AssetDatabase.SaveAssetIfDirty(source);
            EditedPreviewSources.Clear();
        }

        internal static Material SourceMaterial(Renderer renderer, int slot, Material current)
        {
            return renderer != null && SlotPreviews.TryGetValue((renderer, slot), out SlotPreview p) &&
                current == p.Temporary ? p.Source : current;
        }

        internal static void SchedulePreviewUpdate()
        {
            testHandPreviewDirty = true;
            if (FindSceneTestHand() != null) SceneView.RepaintAll();
        }

        private static bool RestoreSlotPreviews(HashSet<(Renderer, int)> keep = null)
        {
            if (SlotPreviews.Count == 0)
            {
                if (keep == null) ReleaseAllProxySessions();
                return false;
            }
            var remove = new List<(Renderer, int)>();
            foreach (var pair in SlotPreviews)
            {
                if (keep != null && keep.Contains(pair.Key)) continue;
                if (pair.Value.Temporary != null)
                {
                    RestoreProxyMaterial(pair.Value.Temporary);
                    UnityEngine.Object.DestroyImmediate(pair.Value.Temporary);
                }
                remove.Add(pair.Key);
            }
            foreach (var key in remove) SlotPreviews.Remove(key);
            if (keep == null) ReleaseAllProxySessions();
            PublishPreviewTargets();
            return remove.Count > 0;
        }

        private static void UpdateSlotPreviews(GameObject avatar)
        {
            var keep = new HashSet<(Renderer, int)>();
            bool stateChanged = false;
            foreach (var c in avatar.GetComponentsInChildren<MacaronIndent>(true))
            {
                if (!c.enabled || !c.gameObject.activeInHierarchy || c.materialSlots == null) continue;
                foreach (var entry in c.materialSlots)
                {
                    if (entry == null || entry.renderer == null || entry.source == null || entry.slot < 0 ||
                        !entry.source.HasProperty("_MCR_IndentEnable") ||
                        MacaronIndentMaterialSync.IsOn(entry.source) == entry.enabled) continue;
                    var renderer = entry.renderer;
                    var slots = renderer.sharedMaterials;
                    if (entry.slot >= slots.Length || MacaronCore.UnwrapPreviewMaterial(slots[entry.slot]) != entry.source)
                        continue;

                    var key = (renderer, entry.slot);
                    if (SlotPreviews.TryGetValue(key, out SlotPreview existing) && existing.Source == entry.source)
                    {
                        if (existing.Enabled != entry.enabled)
                        {
                            existing.Enabled = entry.enabled;
                            existing.Temporary.SetFloat("_MCR_IndentEnable", entry.enabled ? 1f : 0f);
                            MacaronCore.SyncShaderKeywords(existing.Temporary);
                            existing.Version++;
                            stateChanged = true;
                        }
                    }
                    else
                    {
                        if (existing != null && existing.Temporary != null)
                        {
                            RestoreProxyMaterial(existing.Temporary);
                            UnityEngine.Object.DestroyImmediate(existing.Temporary);
                        }
                        var copy = new Material(entry.source)
                        {
                            name = entry.source.name + MacaronIndent.PreviewMaterialSuffix,
                            hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave,
                        };
                        copy.SetFloat("_MCR_IndentEnable", entry.enabled ? 1f : 0f);
                        MacaronCore.SyncShaderKeywords(copy);
                        SlotPreviews[key] = new SlotPreview
                        {
                            Source = entry.source,
                            Temporary = copy,
                            Enabled = entry.enabled,
                            SourceRevision = EditorUtility.GetDirtyCount(entry.source),
                            Version = 1,
                        };
                        stateChanged = true;
                    }
                    keep.Add(key);
                }
            }
            bool removedAny = RestoreSlotPreviews(keep);
            if (stateChanged || removedAny) NotifyScopedPreviewStateChanged();
        }

        private static void Suspend()
        {
            if (suspendedByCoordinator) return;
            suspendedByCoordinator = true;
            hasCachedTestHandState = false;
            testHandPreviewDirty = true;
            ClearAllTrackedPreviewMPB();
            SceneView.RepaintAll();
        }

        private static void Resume()
        {
            if (!suspendedByCoordinator) return;
            suspendedByCoordinator = false;
            hasCachedTestHandState = false;
            testHandPreviewDirty = true;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (FindSceneTestHand() != null || (previewEnabled && activeAvatar != null))
            {
                RefreshActivePreview();
            }
        }

        private static GameObject activeAvatar;
        private static bool previewEnabled;
        private static PreviewShapeMode shapeMode = PreviewShapeMode.Finger;
        private static PreviewSenderIdentity senderIdentity = PreviewSenderIdentity.Other;
        private static PreviewHandleTool handleTool = PreviewHandleTool.Move;
        private static Vector3 handPosition;
        private static Quaternion handRotation = Quaternion.identity;
        private static float handScale = 1f;
        private static float customPreviewRadius = DefaultCustomRadius;
        private static float customPreviewHeight = DefaultCustomHeight;
        private static bool hasInitializedPose;
        private static GameObject sceneTestHandGo;
        private static Material testHandVisualMat;

        private static readonly string[] ContactNodeNames = { "Palm", "Thumb", "Index", "Middle", "Ring", "Little" };
        private static readonly uint[] ContactNodeTagMasks =
        {
            TagBitHand,
            TagBitFinger,
            TagBitFinger,
            TagBitFinger,
            TagBitFinger,
            TagBitFinger | TagBitFingerLittle,
        };
        private static readonly Matrix4x4[] CachedContactMatrices = new Matrix4x4[6];
        private static bool hasCachedTestHandState;
        private static bool testHandPreviewDirty;
        private static bool sceneHandLookupDirty = true;
        private static GameObject lastVisualCheckedHand;

        public static GameObject ActiveAvatar { get { return activeAvatar; } }
        public static bool Enabled { get { return previewEnabled || FindSceneTestHand() != null; } }
        public static PreviewShapeMode ShapeMode { get { return shapeMode; } set { shapeMode = value; RefreshActivePreview(); } }
        public static PreviewSenderIdentity SenderIdentity { get { return senderIdentity; } set { senderIdentity = value; RefreshActivePreview(); } }
        public static PreviewHandleTool HandleTool { get { return handleTool; } set { handleTool = value; SceneView.RepaintAll(); } }
        public static float HandScale { get { return handScale; } set { handScale = Mathf.Clamp(value, 0.25f, 4f); RefreshActivePreview(); } }
        public static float CustomPreviewRadius { get { return customPreviewRadius; } set { customPreviewRadius = Mathf.Clamp(value, 0.001f, 0.5f); SceneView.RepaintAll(); } }
        public static float CustomPreviewHeight { get { return customPreviewHeight; } set { customPreviewHeight = Mathf.Clamp(value, 0f, 1f); SceneView.RepaintAll(); } }
        public static bool HasPlayModeTestHand { get { return FindSceneTestHand() != null; } }
        public static GameObject PlayModeTestHandObject { get { return FindSceneTestHand(); } }
        public static Vector3 CurrentHandPosition { get { return handPosition; } }
        public static Quaternion CurrentHandRotation { get { return handRotation; } }

        static MacaronIndentPreview()
        {
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened -= OnSceneOpened;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.quitting -= OnEditorQuitting;
            EditorApplication.quitting += OnEditorQuitting;
            UndoHook(true);
            MacaronPreviewCoordinator.RegisterLivePreview(
                CoordinatorId,
                () => suspendedByCoordinator || previewEnabled || TrackedRenderers.Count > 0 || SlotPreviews.Count > 0,
                Suspend,
                Resume,
                UnwrapMaterial,
                RestoreCloneForBuild,
                "MacaronIndentWindow");
            MacaronIndentInspector.RegisterBridge();
            EditorApplication.delayCall += () =>
            {
                GameObject hand = FindSceneTestHand();
                if (hand != null)
                {
                    EnsureTestHandVisualMaterial(hand);
                    testHandPreviewDirty = true;
                }
            };
        }

        // Undo / Redo can change the target list, the hand or the materials: send the contacts again.
        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        static void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        static void UndoEvent(in UndoRedoInfo info) { OnUndoRedo(); }
#else
        static void UndoHook(bool on) { Undo.undoRedoPerformed -= OnUndoRedo; if (on) Undo.undoRedoPerformed += OnUndoRedo; }
#endif

        private static void OnUndoRedo()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            testHandPreviewDirty = true;
            SceneView.RepaintAll();
        }

        private static void OnHierarchyChanged()
        {
            if (sceneTestHandGo == null) sceneHandLookupDirty = true;
        }

        private static void OnSceneOpened(UnityEngine.SceneManagement.Scene scene, UnityEditor.SceneManagement.OpenSceneMode mode)
        {
            sceneTestHandGo = null;
            sceneHandLookupDirty = false;
            lastVisualCheckedHand = null;
            hasCachedTestHandState = false;
            sceneHandLookupDirty = true;
        }

        private static void OnEditorUpdate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (sceneTestHandGo == null && !sceneHandLookupDirty && TrackedRenderers.Count == 0 && SlotPreviews.Count == 0) return;
            if (suspendedByCoordinator) return;
            UpdateTestHandLivePreview(false);
            if (SlotPreviews.Count > 0) SyncEditablePreviewSources();

            // NDMF preview (Modular Avatar, AAO, ...) draws hidden proxy copies of the avatar's renderers instead of the
            // originals, and a proxy does not carry the original's MaterialPropertyBlock. Proxies are rebuilt whenever
            // NDMF re-evaluates, so the preview contacts are copied onto the current proxies a few times per second.
            if (TrackedOriginals.Count > 0 && EditorApplication.timeSinceStartup >= nextProxySyncTime)
            {
                nextProxySyncTime = EditorApplication.timeSinceStartup + ProxySyncInterval;
                SyncNdmfProxies();
            }
        }

        //------------------------------------------------------------------------------------------
        // NDMF preview proxies (delegated to MacaronCore.ResolvePreviewRenderers)

        private const double ProxySyncInterval = 0.2;
        private static double nextProxySyncTime;
        private static readonly HashSet<Renderer> TrackedOriginals = new HashSet<Renderer>();
        private static readonly MaterialPropertyBlock ProxyBlock = new MaterialPropertyBlock();
        private static readonly List<Renderer> ProxyScratch = new List<Renderer>();
        private static readonly List<Matrix4x4> ProxyTransformScratch = new List<Matrix4x4>();
        private static readonly List<Vector4> ProxyDataScratch = new List<Vector4>();
        private static readonly List<Renderer> ProxyStaleScratch = new List<Renderer>();

        // Copies (or clears) the two contact arrays of the original's block onto its proxies, keeping their other keys.
        private static void CopyContactsToProxies(Renderer original, bool clear)
        {
            MacaronCore.ResolvePreviewRenderers(original, ProxyScratch);
            if (ProxyScratch.Count == 0) return;
            if (!clear)
            {
                ProxyBlock.Clear();
                original.GetPropertyBlock(ProxyBlock);
                ProxyBlock.GetMatrixArray(TransformsPropId, ProxyTransformScratch);
                ProxyBlock.GetVectorArray(DataPropId, ProxyDataScratch);
                if (ProxyTransformScratch.Count != BufferSize || ProxyDataScratch.Count != BufferSize) clear = true;
            }
            foreach (Renderer proxy in ProxyScratch)
            {
                if (proxy == null) continue;
                if (clear && !proxy.HasPropertyBlock()) continue;
                ProxyBlock.Clear();
                proxy.GetPropertyBlock(ProxyBlock);
                if (clear)
                {
                    ProxyBlock.GetMatrixArray(TransformsPropId, ProxyTransformScratch);
                    ProxyBlock.GetVectorArray(DataPropId, ProxyDataScratch);
                    if ((ProxyTransformScratch.Count == 0 && ProxyDataScratch.Count == 0) ||
                        IsClearedContactBlock(ProxyTransformScratch, ProxyDataScratch)) continue;
                    PrepareZeroBuffers();
                    ProxyBlock.SetMatrixArray(TransformsPropId, TransformsBuffer);
                    ProxyBlock.SetVectorArray(DataPropId, DataBuffer);
                }
                else
                {
                    ProxyBlock.SetMatrixArray(TransformsPropId, ProxyTransformScratch);
                    ProxyBlock.SetVectorArray(DataPropId, ProxyDataScratch);
                }
                proxy.SetPropertyBlock(ProxyBlock);
            }
        }

        private static void SyncNdmfProxies()
        {
            ProxyStaleScratch.Clear();
            foreach (Renderer r in TrackedOriginals)
            {
                if (r == null) { ProxyStaleScratch.Add(r); continue; }
                CopyContactsToProxies(r, false);
            }
            foreach (Renderer r in ProxyStaleScratch) TrackedOriginals.Remove(r);
            ProxyStaleScratch.Clear();
        }

        private static void DestroyTestHandVisualMaterial()
        {
            if (testHandVisualMat != null)
            {
                UnityEngine.Object.DestroyImmediate(testHandVisualMat);
                testHandVisualMat = null;
            }
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode || state == PlayModeStateChange.ExitingPlayMode)
            {
                previewEnabled = false;
                suspendedByCoordinator = false;
                hasCachedTestHandState = false;
                ClearAllTrackedPreviewMPB();
                if (state == PlayModeStateChange.ExitingEditMode) DestroyTestHandVisualMaterial();
            }
            if (state == PlayModeStateChange.EnteredPlayMode || state == PlayModeStateChange.EnteredEditMode)
            {
                EnsureTestHandVisualMaterial(FindSceneTestHand());
                hasCachedTestHandState = false;
                testHandPreviewDirty = true;
                EditorApplication.delayCall += () =>
                {
                    EnsureTestHandVisualMaterial(FindSceneTestHand());
                    testHandPreviewDirty = true;
                };
            }
        }

        private static void OnBeforeAssemblyReload()
        {
            previewEnabled = false;
            suspendedByCoordinator = false;
            ClearAllTrackedPreviewMPB();
            DisposeAllProxySessions();
            DestroyTestHandVisualMaterial();
            MacaronPreviewCoordinator.UnregisterLivePreview(CoordinatorId);
        }

        private static void OnEditorQuitting()
        {
            previewEnabled = false;
            suspendedByCoordinator = false;
            ClearAllTrackedPreviewMPB();
            DisposeAllProxySessions();
            DestroyTestHandVisualMaterial();
            MacaronPreviewCoordinator.UnregisterLivePreview(CoordinatorId);
        }

        public static float IntToFloatBits(int value)
        {
            BitCast32 bits = default;
            bits.IntValue = value;
            return bits.FloatValue;
        }

        public static float UIntToFloatBits(uint value)
        {
            BitCast32 bits = default;
            bits.UIntValue = value;
            return bits.FloatValue;
        }

        public static uint BuildTagMask(PreviewShapeMode mode, PreviewSenderIdentity identity)
        {
            uint mask;
            switch (mode)
            {
                case PreviewShapeMode.Hand:
                    mask = TagBitHand;
                    if (identity == PreviewSenderIdentity.SelfLeft) mask |= TagBitHandL;
                    else if (identity == PreviewSenderIdentity.SelfRight) mask |= TagBitHandR;
                    break;
                case PreviewShapeMode.Custom:
                    mask = TagBitCustom;
                    break;
                default:
                    mask = TagBitFinger;
                    if (identity == PreviewSenderIdentity.SelfLeft) mask |= TagBitFingerL;
                    else if (identity == PreviewSenderIdentity.SelfRight) mask |= TagBitFingerR;
                    break;
            }
            return mask;
        }

        public static List<string> BuildTagNames(PreviewShapeMode mode, PreviewSenderIdentity identity)
        {
            var list = new List<string>(2);
            switch (mode)
            {
                case PreviewShapeMode.Hand:
                    list.Add("Hand");
                    if (identity == PreviewSenderIdentity.SelfLeft) list.Add("HandL");
                    else if (identity == PreviewSenderIdentity.SelfRight) list.Add("HandR");
                    break;
                case PreviewShapeMode.Custom:
                    list.Add("MCR_Indent");
                    break;
                default:
                    list.Add("Finger");
                    if (identity == PreviewSenderIdentity.SelfLeft) list.Add("FingerL");
                    else if (identity == PreviewSenderIdentity.SelfRight) list.Add("FingerR");
                    break;
            }
            return list;
        }

        /// <summary>
        /// Resolves the target renderers for an avatar (honoring MacaronIndent if attached,
        /// otherwise all avatar renderers containing at least one lilMCR material).
        /// </summary>
        public static List<Renderer> CollectTargetRenderers(GameObject avatar)
        {
            var result = new List<Renderer>();
            if (avatar == null) return result;

            MacaronIndent indent = avatar.GetComponentInChildren<MacaronIndent>(true);
            if (indent != null && !indent.autoDetectRenderers)
            {
                if (indent.targetRenderers != null)
                {
                    var seen = new HashSet<Renderer>();
                    for (int i = 0; i < indent.targetRenderers.Count; i++)
                    {
                        Renderer r = indent.targetRenderers[i];
                        if (r != null && r.transform.IsChildOf(avatar.transform) && seen.Add(r))
                            result.Add(r);
                    }
                }
                return result;
            }

            List<Renderer> all = MacaronCore.AvatarRenderers(avatar);
            for (int i = 0; i < all.Count; i++)
            {
                Renderer r = all[i];
                if (HasMacaronMaterial(r)) result.Add(r);
            }
            return result;
        }

        public static bool HasMacaronMaterial(Renderer renderer)
        {
            if (renderer == null) return false;
            Material[] mats = renderer.sharedMaterials;
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (MacaronCore.IsMacaronMaterial(mats[i])) return true;
            }
            return false;
        }

        public static void SetAvatar(GameObject avatar)
        {
            if (activeAvatar == avatar) return;
            ClearAllTrackedPreviewMPB();
            activeAvatar = avatar;
            hasInitializedPose = false;
            if (activeAvatar != null) ResetPose(activeAvatar);
            RefreshActivePreview();
        }

        public static void SetPreviewEnabled(GameObject avatar, bool enabled)
        {
            if (avatar != activeAvatar) SetAvatar(avatar);
            if (EditorApplication.isPlayingOrWillChangePlaymode) enabled = false;

            previewEnabled = enabled && activeAvatar != null;
            if (previewEnabled)
            {
                if (!hasInitializedPose) ResetPose(activeAvatar);
                RefreshActivePreview();
            }
            else
            {
                ClearAllTrackedPreviewMPB();
                SceneView.RepaintAll();
            }
        }

        public static void StopPreview()
        {
            previewEnabled = false;
            if (FindSceneTestHand() == null)
            {
                ClearAllTrackedPreviewMPB();
                SceneView.RepaintAll();
            }
        }

        private static void ComputeDefaultTestHandPose(GameObject avatar, out Vector3 worldPos, out Quaternion worldRot)
        {
            Bounds combined = default;
            bool hasBounds = false;
            if (avatar != null)
            {
                List<Renderer> renderers = CollectTargetRenderers(avatar);
                if (renderers.Count == 0)
                {
                    List<Renderer> all = MacaronCore.AvatarRenderers(avatar);
                    for (int i = 0; i < all.Count; i++)
                    {
                        if (HasMacaronMaterial(all[i])) renderers.Add(all[i]);
                    }
                }
                for (int i = 0; i < renderers.Count; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    if (!hasBounds)
                    {
                        combined = r.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(r.bounds);
                    }
                }
            }

            if (avatar != null)
            {
                Transform t = avatar.transform;
                Vector3 fwd = t.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 1e-4f) fwd = t.forward;
                fwd.Normalize();
                worldPos = hasBounds
                    ? combined.center + fwd * 0.14f
                    : t.position + Vector3.up * 1.0f + fwd * 0.18f;
                worldRot = Quaternion.LookRotation(-fwd, Vector3.up);
            }
            else if (SceneView.lastActiveSceneView != null)
            {
                worldPos = SceneView.lastActiveSceneView.pivot;
                worldRot = Quaternion.identity;
            }
            else
            {
                worldPos = new Vector3(0f, 1.0f, 0.25f);
                worldRot = Quaternion.identity;
            }
        }

        public static void ResetPose(GameObject avatar)
        {
            if (avatar == null) return;
            ComputeDefaultTestHandPose(avatar, out handPosition, out handRotation);
            hasInitializedPose = true;
            RefreshActivePreview();
        }

        private static GameObject FindFirstAvatarWithIndentInScene()
        {
            MacaronIndent[] all = UnityEngine.Object.FindObjectsOfType<MacaronIndent>(true);
            for (int i = 0; i < all.Length; i++)
            {
                MacaronIndent c = all[i];
                if (c == null || EditorUtility.IsPersistent(c.gameObject) || !c.gameObject.scene.IsValid()) continue;
                Transform root = MacaronCore.FindAvatarRoot(c.transform);
                return root != null ? root.gameObject : c.gameObject;
            }
            return null;
        }

        private static bool UpdateTestHandLivePreview(bool force)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || suspendedByCoordinator) return false;

            GameObject testHand = FindSceneTestHand();
            if (testHand == null || !testHand.activeInHierarchy)
            {
                if (hasCachedTestHandState || TrackedRenderers.Count > 0 || SlotPreviews.Count > 0)
                {
                    SyncEditablePreviewSources();
                    ClearAllTrackedPreviewMPB();
                    SaveEditedPreviewSources();
                    hasCachedTestHandState = false;
                    SceneView.RepaintAll();
                }
                return false;
            }

            if (activeAvatar == null || EditorUtility.IsPersistent(activeAvatar) || !activeAvatar.scene.IsValid() || activeAvatar.GetComponentInChildren<MacaronIndent>(true) == null)
            {
                GameObject resolved = FindFirstAvatarWithIndentInScene();
                if (resolved != null) activeAvatar = resolved;
            }
            if (activeAvatar == null || testHand.scene != activeAvatar.scene)
            {
                ClearAllTrackedPreviewMPB();
                return false;
            }

            if (testHand != lastVisualCheckedHand)
            {
                EnsureTestHandVisualMaterial(testHand);
                lastVisualCheckedHand = testHand;
                force = true;
            }

            bool isArticulated = testHand.transform.Find(ContactNodeNames[0]) != null;
            bool moved = force || testHandPreviewDirty || !hasCachedTestHandState;

            if (isArticulated)
            {
                for (int i = 0; i < ContactNodeNames.Length; i++)
                {
                    Transform node = testHand.transform.Find(ContactNodeNames[i]);
                    Matrix4x4 m = node != null ? node.localToWorldMatrix : testHand.transform.localToWorldMatrix;
                    if (!moved && m != CachedContactMatrices[i]) moved = true;
                    CachedContactMatrices[i] = m;
                }
            }
            else
            {
                Matrix4x4 m = testHand.transform.localToWorldMatrix;
                if (!moved && m != CachedContactMatrices[0]) moved = true;
                CachedContactMatrices[0] = m;
            }

            if (!moved) return false;

            UpdateSlotPreviews(activeAvatar);
            testHandPreviewDirty = false;
            hasCachedTestHandState = true;

            List<Renderer> renderers = CollectTargetRenderers(activeAvatar);
            if (TrackedRenderers.Count > 0)
            {
                var stale = new List<Renderer>();
                foreach (Renderer tr in TrackedRenderers)
                {
                    if (tr == null || !renderers.Contains(tr)) stale.Add(tr);
                }
                if (stale.Count > 0) ClearPreviewMPB(stale);
            }

            if (renderers.Count == 0) return true;

            MacaronIndent indent = activeAvatar.GetComponentInChildren<MacaronIndent>(true);
            bool allowOther = indent == null || indent.allowOthers;
            bool allowSelf = indent != null && indent.allowSelf;
            if (!allowOther && !allowSelf)
            {
                ClearPreviewMPB(renderers);
                SceneView.RepaintAll();
                return true;
            }

            const int selfPid = 1;
            int senderPid = allowOther ? 2 : selfPid;

            if (isArticulated)
            {
                var specs = new List<ContactSpec>(ContactNodeNames.Length);
                for (int i = 0; i < ContactNodeNames.Length; i++)
                {
                    Transform node = testHand.transform.Find(ContactNodeNames[i]);
                    if (node == null || !node.gameObject.activeInHierarchy) continue;
                    specs.Add(new ContactSpec
                    {
                        Transform = i == 0 ? node.localToWorldMatrix : FingerContactMatrix(node, (ContactNodeTagMasks[i] & TagBitFingerLittle) != 0u),
                        PlayerId = senderPid,
                        TagMask = ContactNodeTagMasks[i],
                    });
                }
                ApplyPreviewMPB(renderers, activeAvatar.transform, specs, selfPid);
            }
            else
            {
                ApplySinglePreviewContact(renderers, activeAvatar.transform, CachedContactMatrices[0], shapeMode, PreviewSenderIdentity.Other);
            }

            SceneView.RepaintAll();
            return true;
        }

        public static void RefreshActivePreview()
        {
            testHandPreviewDirty = true;
            if (EditorApplication.isPlayingOrWillChangePlaymode || suspendedByCoordinator) return;

            if (FindSceneTestHand() != null)
            {
                UpdateTestHandLivePreview(true);
                return;
            }

            if (!previewEnabled || activeAvatar == null) return;

            List<Renderer> renderers = CollectTargetRenderers(activeAvatar);
            if (renderers.Count == 0)
            {
                ClearAllTrackedPreviewMPB();
                return;
            }

            bool allowPreview = true;
            MacaronIndent indent = activeAvatar.GetComponentInChildren<MacaronIndent>(true);
            if (indent != null)
            {
                bool isSelf = senderIdentity != PreviewSenderIdentity.Other;
                allowPreview = isSelf ? indent.allowSelf : indent.allowOthers;
            }

            if (!allowPreview)
            {
                ClearPreviewMPB(renderers);
                SceneView.RepaintAll();
                return;
            }

            Matrix4x4 trs = Matrix4x4.TRS(handPosition, handRotation, Vector3.one * handScale);
            ApplySinglePreviewContact(renderers, activeAvatar.transform, trs, shapeMode, senderIdentity);
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Writes a single simulated contact into _VRChatContact_Transforms_MCR_Indent and _VRChatContact_Data_MCR_Indent
        /// while preserving all unrelated MaterialPropertyBlock keys on target renderers.
        /// </summary>
        public static void ApplySinglePreviewContact(
            IReadOnlyList<Renderer> renderers,
            Transform receiverRoot,
            Matrix4x4 contactTransform,
            PreviewShapeMode mode,
            PreviewSenderIdentity identity)
        {
            const int selfPid = 1;
            int senderPid = identity == PreviewSenderIdentity.Other ? 2 : selfPid;
            var specs = new[]
            {
                new ContactSpec
                {
                    Transform = contactTransform,
                    PlayerId = senderPid,
                    TagMask = BuildTagMask(mode, identity),
                }
            };
            ApplyPreviewMPB(renderers, receiverRoot, specs, selfPid);
        }

        /// <summary>
        /// Writes up to 8 contacts into VRChat Material Contact MPB slots while preserving foreign MPB properties.
        /// </summary>
        public static void ApplyPreviewMPB(
            IReadOnlyList<Renderer> renderers,
            Transform receiverRoot,
            IReadOnlyList<ContactSpec> contacts,
            int selfPlayerId = 1)
        {
            if (renderers == null || renderers.Count == 0) return;

            int count = contacts != null ? Mathf.Min(contacts.Count, MaxContacts) : 0;
            for (int i = 0; i < MaxContacts; i++)
            {
                if (i < count)
                {
                    ContactSpec c = contacts[i];
                    TransformsBuffer[i] = c.Transform;
                    DataBuffer[i] = new Vector4(IntToFloatBits(c.PlayerId), UIntToFloatBits(c.TagMask), 0f, 0f);
                }
                else
                {
                    TransformsBuffer[i] = Matrix4x4.identity;
                    DataBuffer[i] = Vector4.zero;
                }
            }

            TransformsBuffer[SelfIndex] = receiverRoot != null ? receiverRoot.localToWorldMatrix : Matrix4x4.identity;
            DataBuffer[SelfIndex] = new Vector4(IntToFloatBits(selfPlayerId), IntToFloatBits(count), 0f, 0f);

            // Capture an immutable snapshot for the layered MPB callback so later updates never mutate earlier layers.
            var snapshotTransforms = (Matrix4x4[])TransformsBuffer.Clone();
            var snapshotData = (Vector4[])DataBuffer.Clone();
            Action<MaterialPropertyBlock> applyLayer = block =>
            {
                block.SetMatrixArray(TransformsPropId, snapshotTransforms);
                block.SetVectorArray(DataPropId, snapshotData);
            };

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                MacaronPreviewCoordinator.SetPropertyBlockLayer(r, -1, CoordinatorId, applyLayer, priority: MpbPriority);
                TrackedRenderers.Add(r);
                TrackedOriginals.Add(r);
                CopyContactsToProxies(r, false);
            }
        }

        /// <summary>
        /// Removes the lilMCR.Indent MPB layer from tracked renderers, or zeroes residual contact arrays
        /// on untracked renderers (such as build clones) while preserving foreign MPB keys.
        /// </summary>
        public static void ClearPreviewMPB(IReadOnlyList<Renderer> renderers)
        {
            if (renderers == null || renderers.Count == 0) return;
            PrepareZeroBuffers();

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                CopyContactsToProxies(r, true);
                bool wasTracked = TrackedRenderers.Remove(r);
                TrackedOriginals.Remove(r);
                MacaronPreviewCoordinator.RemovePropertyBlockLayer(r, -1, CoordinatorId);
                if (wasTracked) continue;

                PrepareZeroBuffers();
                if (r.HasPropertyBlock())
                {
                    SharedBlock.Clear();
                    r.GetPropertyBlock(SharedBlock);
                    SharedBlock.GetMatrixArray(TransformsPropId, ProxyTransformScratch);
                    SharedBlock.GetVectorArray(DataPropId, ProxyDataScratch);
                    if ((ProxyTransformScratch.Count > 0 || ProxyDataScratch.Count > 0) &&
                        !IsClearedContactBlock(ProxyTransformScratch, ProxyDataScratch))
                    {
                        SharedBlock.SetMatrixArray(TransformsPropId, TransformsBuffer);
                        SharedBlock.SetVectorArray(DataPropId, DataBuffer);
                        r.SetPropertyBlock(SharedBlock);
                    }
                }
            }
        }

        /// <summary>
        /// Idempotently removes live preview MPB layers, scrubs residual cloned contact arrays,
        /// and unwraps any temporary Indent preview material on a build clone.
        /// </summary>
        public static int RestoreCloneForBuild(GameObject avatarRoot)
        {
            if (avatarRoot == null) return 0;
            int restored = 0;
            PrepareZeroBuffers();
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                bool changed = false;

                MacaronPreviewCoordinator.RemovePropertyBlockLayer(r, -1, CoordinatorId);
                if (r.HasPropertyBlock())
                {
                    SharedBlock.Clear();
                    r.GetPropertyBlock(SharedBlock);
                    SharedBlock.GetMatrixArray(TransformsPropId, ProxyTransformScratch);
                    SharedBlock.GetVectorArray(DataPropId, ProxyDataScratch);
                    if ((ProxyTransformScratch.Count > 0 || ProxyDataScratch.Count > 0) &&
                        !IsClearedContactBlock(ProxyTransformScratch, ProxyDataScratch))
                    {
                        SharedBlock.SetMatrixArray(TransformsPropId, TransformsBuffer);
                        SharedBlock.SetVectorArray(DataPropId, DataBuffer);
                        r.SetPropertyBlock(SharedBlock);
                        changed = true;
                    }
                }

                Material[] mats = r.sharedMaterials;
                if (mats != null)
                {
                    bool matChanged = false;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        Material cur = mats[s];
                        Material unwrapped = UnwrapMaterial(cur);
                        if (unwrapped != cur)
                        {
                            mats[s] = unwrapped;
                            matChanged = true;
                        }
                    }
                    if (matChanged)
                    {
                        r.sharedMaterials = mats;
                        changed = true;
                    }
                }

                if (TrackedRenderers.Remove(r)) changed = true;
                TrackedOriginals.Remove(r);
                if (changed) restored++;
            }
            return restored;
        }

        private static bool IsClearedContactBlock(List<Matrix4x4> transforms, List<Vector4> data)
        {
            if (transforms.Count != BufferSize || data.Count != BufferSize) return false;
            Vector4 clearedSelf = new Vector4(IntToFloatBits(-1), IntToFloatBits(0), 0f, 0f);
            if (data[SelfIndex] != clearedSelf) return false;
            for (int i = 0; i < BufferSize; i++)
            {
                if (transforms[i] != Matrix4x4.identity) return false;
                if (i != SelfIndex && data[i] != Vector4.zero) return false;
            }
            return true;
        }

        public static void ClearAllTrackedPreviewMPB()
        {
            RestoreSlotPreviews();
            if (TrackedRenderers.Count == 0) return;
            var list = new List<Renderer>(TrackedRenderers);
            ClearPreviewMPB(list);
            TrackedRenderers.Clear();
        }

        private static void PrepareZeroBuffers()
        {
            for (int i = 0; i < BufferSize; i++)
            {
                TransformsBuffer[i] = Matrix4x4.identity;
                DataBuffer[i] = Vector4.zero;
            }
            DataBuffer[SelfIndex] = new Vector4(IntToFloatBits(-1), IntToFloatBits(0), 0f, 0f);
        }

        private static void OnSceneGUI(SceneView sceneView)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || suspendedByCoordinator) return;

            GameObject testHand = FindSceneTestHand();
            if (testHand != null)
            {
                UpdateTestHandLivePreview(false);
                return;
            }

            if (!previewEnabled || activeAvatar == null) return;

            if (testHand != null && testHand.transform.hasChanged)
            {
                handPosition = testHand.transform.position;
                handRotation = testHand.transform.rotation;
                float scl = Mathf.Max(
                    Mathf.Abs(testHand.transform.localScale.x),
                    Mathf.Max(Mathf.Abs(testHand.transform.localScale.y), Mathf.Abs(testHand.transform.localScale.z)));
                handScale = Mathf.Clamp(scl > 1e-4f ? scl : 1f, 0.25f, 4f);
                testHand.transform.hasChanged = false;
                RefreshActivePreview();
            }

            Event e = Event.current;
            if (e != null && e.type == EventType.Repaint)
            {
                DrawFakeHandGizmo();
            }

            EditorGUI.BeginChangeCheck();
            if (handleTool == PreviewHandleTool.Rotate)
            {
                Quaternion nextRot = Handles.RotationHandle(handRotation, handPosition);
                if (EditorGUI.EndChangeCheck())
                {
                    handRotation = nextRot;
                    if (testHand != null)
                    {
                        testHand.transform.rotation = nextRot;
                        testHand.transform.hasChanged = false;
                    }
                    RefreshActivePreview();
                }
            }
            else
            {
                Vector3 nextPos = Handles.PositionHandle(handPosition, handRotation);
                if (EditorGUI.EndChangeCheck())
                {
                    handPosition = nextPos;
                    if (testHand != null)
                    {
                        testHand.transform.position = nextPos;
                        testHand.transform.hasChanged = false;
                    }
                    RefreshActivePreview();
                }
            }
        }

        private static void DrawFakeHandGizmo()
        {
            float radius;
            float height;
            switch (shapeMode)
            {
                case PreviewShapeMode.Hand:
                    radius = HandRadius * handScale;
                    height = HandHeight * handScale;
                    break;
                case PreviewShapeMode.Custom:
                    radius = customPreviewRadius * handScale;
                    height = customPreviewHeight * handScale;
                    break;
                default:
                    radius = FingerRadius * handScale;
                    height = 0f;
                    break;
            }

            Color col = senderIdentity == PreviewSenderIdentity.Other
                ? new Color(MacaronGUI.Accent.r, MacaronGUI.Accent.g, MacaronGUI.Accent.b, 0.95f)
                : (senderIdentity == PreviewSenderIdentity.SelfLeft
                    ? new Color(0.45f, 0.85f, 1.0f, 0.95f)
                    : new Color(1.0f, 0.72f, 0.45f, 0.95f));

            using (new Handles.DrawingScope(col))
            {
                if (height <= 2f * radius)
                {
                    DrawWireSphere(handPosition, handRotation, radius);
                }
                else
                {
                    DrawWireCapsuleY(handPosition, handRotation, radius, height);
                }
            }
        }

        private static void DrawWireSphere(Vector3 center, Quaternion rot, float radius)
        {
            Vector3 rx = rot * Vector3.right;
            Vector3 ry = rot * Vector3.up;
            Vector3 rz = rot * Vector3.forward;
            Handles.DrawWireDisc(center, rx, radius);
            Handles.DrawWireDisc(center, ry, radius);
            Handles.DrawWireDisc(center, rz, radius);
        }

        private static void DrawWireCapsuleY(Vector3 center, Quaternion rot, float radius, float height)
        {
            float halfSeg = Mathf.Max(0f, height * 0.5f - radius);
            Vector3 rx = rot * Vector3.right;
            Vector3 ry = rot * Vector3.up;
            Vector3 rz = rot * Vector3.forward;
            Vector3 top = center + ry * halfSeg;
            Vector3 bot = center - ry * halfSeg;

            Handles.DrawWireDisc(top, ry, radius);
            Handles.DrawWireDisc(bot, ry, radius);
            Handles.DrawWireArc(top, rx, rz, 180f, radius);
            Handles.DrawWireArc(top, rz, -rx, 180f, radius);
            Handles.DrawWireArc(bot, rx, -rz, 180f, radius);
            Handles.DrawWireArc(bot, rz, rx, 180f, radius);

            Handles.DrawLine(top + rx * radius, bot + rx * radius);
            Handles.DrawLine(top - rx * radius, bot - rx * radius);
            Handles.DrawLine(top + rz * radius, bot + rz * radius);
            Handles.DrawLine(top - rz * radius, bot - rz * radius);
        }

        public static GameObject FindSceneTestHand()
        {
            if (sceneTestHandGo != null) return sceneTestHandGo;
            if (!sceneHandLookupDirty) return null;
            sceneHandLookupDirty = false;

            UnityEngine.SceneManagement.Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                GameObject[] roots = scene.GetRootGameObjects();
                for (int i = 0; i < roots.Length; i++)
                {
                    if (roots[i] != null && roots[i].name == SceneTestHandName)
                    {
                        sceneTestHandGo = roots[i];
                        return sceneTestHandGo;
                    }
                }
            }

            return null;
        }

        // Contact transform of a test-hand finger for the shader: the finger's own ellipse ("Visual", a Unity capsule:
        // diameter = scale.x, length = 2 * scale.y) as a finger contact stretched along +Y. Cross-section scale = radius
        // / the shader's finger radius, Y scale = that x half length / radius (mcr_indent.hlsl MCR_IndentTargetShape).
        // An older hand (tip sphere) has a round Visual and stays a sphere of the same size.
        private static Matrix4x4 FingerContactMatrix(Transform node, bool isLittle)
        {
            Transform visual = node.Find("Visual");
            if (visual == null) return node.localToWorldMatrix;
            Vector3 vs = visual.localScale;
            float radius = Mathf.Abs(vs.x) * 0.5f;
            MeshFilter mf = visual.GetComponent<MeshFilter>();
            bool isCapsule = mf != null && mf.sharedMesh != null && mf.sharedMesh.name == "Capsule";
            float halfLength = isCapsule ? Mathf.Max(Mathf.Abs(vs.y), radius) : radius;
            if (radius <= 1e-6f) return node.localToWorldMatrix;
            float crossScale = radius / (isLittle ? 0.0045f : 0.006f);
            float yScale = crossScale * halfLength / radius;
            return node.localToWorldMatrix * Matrix4x4.TRS(visual.localPosition, visual.localRotation, new Vector3(crossScale, yScale, crossScale));
        }

        private struct FingerSpec
        {
            public string Name;
            public Vector3 KnuckleLocalPos;
            public Vector3 TipLocalPos;
            public float Radius;
            public bool IsLittle;
        }

        private static readonly FingerSpec[] FingerSpecs =
        {
            new FingerSpec { Name = "Thumb",  KnuckleLocalPos = new Vector3(-0.026f, -0.006f, 0.006f), TipLocalPos = new Vector3(-0.046f, 0.016f, 0.022f), Radius = 0.0060f, IsLittle = false },
            new FingerSpec { Name = "Index",  KnuckleLocalPos = new Vector3(-0.022f,  0.012f, 0.002f), TipLocalPos = new Vector3(-0.024f, 0.064f, 0.018f), Radius = 0.0060f, IsLittle = false },
            new FingerSpec { Name = "Middle", KnuckleLocalPos = new Vector3(-0.006f,  0.014f, 0.002f), TipLocalPos = new Vector3(-0.006f, 0.072f, 0.022f), Radius = 0.0060f, IsLittle = false },
            new FingerSpec { Name = "Ring",   KnuckleLocalPos = new Vector3( 0.010f,  0.012f, 0.002f), TipLocalPos = new Vector3( 0.011f, 0.066f, 0.018f), Radius = 0.0060f, IsLittle = false },
            new FingerSpec { Name = "Little", KnuckleLocalPos = new Vector3( 0.025f,  0.008f, 0.002f), TipLocalPos = new Vector3( 0.027f, 0.052f, 0.012f), Radius = 0.0045f, IsLittle = true  },
        };

        /// <summary>
        /// Creates (or rebuilds) a unified Palm + 5-Finger scene test hand ready for both immediate Edit-Mode
        /// MPB preview and Play-Mode VRChat Contacts.
        /// </summary>
        public static GameObject CreateTestHand(GameObject avatar)
        {
            if (avatar != null) SetAvatar(avatar);
            GameObject existing = FindSceneTestHand();
            Vector3 pos;
            Quaternion rot;
            if (existing != null)
            {
                pos = existing.transform.position;
                rot = existing.transform.rotation;
            }
            else
            {
                ComputeDefaultTestHandPose(avatar ?? activeAvatar, out pos, out rot);
            }

            GameObject go = BuildArticulatedTestHand(pos, rot);
            if (go != null)
            {
                Selection.activeGameObject = go;
                EditorGUIUtility.PingObject(go);
                if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
                UpdateTestHandLivePreview(true);
            }
            return go;
        }

        /// <summary>
        /// Moves an existing test hand back to the default front pose relative to avatar and refreshes preview.
        /// </summary>
        public static void ResetTestHandPosition(GameObject avatar)
        {
            GameObject go = FindSceneTestHand();
            if (go == null) return;
            if (avatar != null) SetAvatar(avatar);
            ComputeDefaultTestHandPose(avatar ?? activeAvatar, out Vector3 pos, out Quaternion rot);
            if (!EditorApplication.isPlaying)
                Undo.RecordObject(go.transform, "Reset lilMCR Test Hand Position");
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = Vector3.one;
            Selection.activeGameObject = go;
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
            EditorUtility.SetDirty(go);
            UpdateTestHandLivePreview(true);
        }

        private static GameObject BuildArticulatedTestHand(Vector3 worldPos, Quaternion worldRot)
        {
            GameObject go = FindSceneTestHand();
            bool isNew = go == null;
            if (isNew)
            {
                go = new GameObject(SceneTestHandName);
                go.tag = "EditorOnly";
                go.SetActive(false);
                if (!EditorApplication.isPlaying)
                    Undo.RegisterCreatedObjectUndo(go, "Create lilMCR Test Hand");
                sceneTestHandGo = go;
                sceneHandLookupDirty = false;
            }
            else
            {
                if (!EditorApplication.isPlaying)
                    Undo.RecordObject(go.transform, "Update lilMCR Test Hand");
                for (int i = go.transform.childCount - 1; i >= 0; i--)
                {
                    Transform child = go.transform.GetChild(i);
                    if (child == null) continue;
                    if (!EditorApplication.isPlaying) Undo.DestroyObjectImmediate(child.gameObject);
                    else UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
#if LILMCR_VRCSDK_AVATARS
                VRCContactSender legacySender = go.GetComponent<VRCContactSender>();
                if (legacySender != null)
                {
                    if (!EditorApplication.isPlaying) Undo.DestroyObjectImmediate(legacySender);
                    else UnityEngine.Object.DestroyImmediate(legacySender);
                }
#endif
            }

            go.transform.SetParent(null, true);
            go.transform.position = worldPos;
            go.transform.rotation = worldRot;
            go.transform.localScale = Vector3.one;

            // 1. Palm contact node (horizontal capsule matching VRChat CalcPalmCollider baseline r=0.014, h=0.056)
            var palmGo = new GameObject("Palm");
            palmGo.transform.SetParent(go.transform, false);
            palmGo.transform.localPosition = Vector3.zero;
            palmGo.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            palmGo.transform.localScale = Vector3.one;
            AttachHandSender(palmGo, true, HandRadius, HandHeight, false);
            CreateVisualPrimitive(palmGo.transform, "Visual", PrimitiveType.Capsule, Vector3.zero, Quaternion.identity,
                new Vector3(HandRadius * 2f, HandHeight * 0.5f, HandRadius * 2f));

            // 2. Five fingers, knuckle to tip. The finger's ellipse (a capsule) is both what is drawn and what presses:
            //    the node sits at its center with +Y along the finger, the sender is the same capsule, and the preview
            //    sends it as a finger contact stretched along +Y (FingerContactMatrix).
            for (int i = 0; i < FingerSpecs.Length; i++)
            {
                FingerSpec spec = FingerSpecs[i];
                Vector3 delta = spec.TipLocalPos - spec.KnuckleLocalPos;
                float dist = Mathf.Max(delta.magnitude, 1e-4f);
                float fingerR = spec.IsLittle ? 0.0042f : 0.0054f;
                float length = Mathf.Max(dist, fingerR * 2f);
                var fingerGo = new GameObject(spec.Name);
                fingerGo.transform.SetParent(go.transform, false);
                fingerGo.transform.localPosition = (spec.KnuckleLocalPos + spec.TipLocalPos) * 0.5f;
                fingerGo.transform.localRotation = Quaternion.FromToRotation(Vector3.up, delta / dist);
                fingerGo.transform.localScale = Vector3.one;
                AttachHandSender(fingerGo, false, fingerR, length, spec.IsLittle);
                CreateVisualPrimitive(fingerGo.transform, "Visual", PrimitiveType.Capsule, Vector3.zero, Quaternion.identity,
                    new Vector3(fingerR * 2f, length * 0.5f, fingerR * 2f));
            }

            if (!go.activeSelf) go.SetActive(true);
            EnsureTestHandVisualMaterial(go, PreviewSenderIdentity.Other);
            lastVisualCheckedHand = go;
            hasCachedTestHandState = false;
            testHandPreviewDirty = true;

            if (!EditorApplication.isPlaying) EditorUtility.SetDirty(go);
            return go;
        }

        private static void AttachHandSender(GameObject nodeGo, bool isPalm, float radius, float height, bool isLittle)
        {
#if LILMCR_VRCSDK_AVATARS
            VRCContactSender sender = nodeGo.AddComponent<VRCContactSender>();
            sender.shapeType = height > radius * 2f ? ContactBase.ShapeType.Capsule : ContactBase.ShapeType.Sphere;
            sender.radius = radius;
            sender.height = height;
            sender.localOnly = false;
            var tags = new List<string>(2);
            if (isPalm)
            {
                tags.Add("Hand");
            }
            else
            {
                tags.Add("Finger");
                if (isLittle) tags.Add("FingerLittle");
            }
            sender.collisionTags = tags;

            MethodInfo applyMethod = typeof(ContactBase).GetMethod(
                "ApplyConfigurationChanges",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (applyMethod != null)
            {
                try { applyMethod.Invoke(sender, null); } catch (Exception) { }
            }
#endif
        }

        private static void CreateVisualPrimitive(Transform parent, string name, PrimitiveType type, Vector3 localPos, Quaternion localRot, Vector3 localScale)
        {
            GameObject prim = GameObject.CreatePrimitive(type);
            prim.name = name;
            Collider col = prim.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
            prim.transform.SetParent(parent, false);
            prim.transform.localPosition = localPos;
            prim.transform.localRotation = localRot;
            prim.transform.localScale = localScale;
        }

        public static GameObject CreateOrUpdateSceneTestHand(
            Vector3 worldPos,
            Quaternion worldRot,
            PreviewShapeMode mode,
            PreviewSenderIdentity identity,
            float customRadius = DefaultCustomRadius,
            float customHeight = DefaultCustomHeight,
            float scale = 1f)
        {
            GameObject go = BuildArticulatedTestHand(worldPos, worldRot);
            if (go != null)
            {
                go.transform.localScale = Vector3.one * Mathf.Clamp(scale, 0.25f, 4f);
                UpdateTestHandLivePreview(true);
            }
            return go;
        }

        private static Shader ResolveTestHandShader()
        {
            string[] candidates = { "Sprites/Default", "Hidden/Internal-Colored", "Standard" };
            for (int i = 0; i < candidates.Length; i++)
            {
                Shader s = Shader.Find(candidates[i]);
                if (s != null && s.isSupported && s.name != "Hidden/InternalErrorShader")
                    return s;
            }
            return null;
        }

        private const string TestHandVisualMaterialName = "lilMCR_TestHandVisual";

        // The HideAndDontSave material outlives a domain reload but the static field does not: take the surviving one
        // back instead of creating another each reload, and drop any extra copies.
        private static Material AdoptTestHandVisualMaterial()
        {
            Material keep = null;
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.name != TestHandVisualMaterialName || (m.hideFlags & HideFlags.DontSave) == 0) continue;
                if (keep == null && m.shader != null && m.shader.name != "Hidden/InternalErrorShader") keep = m;
                else UnityEngine.Object.DestroyImmediate(m);
            }
            return keep;
        }

        public static void EnsureTestHandVisualMaterial(GameObject testHand, PreviewSenderIdentity? overrideIdentity = null)
        {
            if (testHand == null) return;
            MeshRenderer[] renderers = testHand.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers == null || renderers.Length == 0) return;

            if (testHandVisualMat == null) testHandVisualMat = AdoptTestHandVisualMaterial();
            if (testHandVisualMat == null || testHandVisualMat.shader == null || testHandVisualMat.shader.name == "Hidden/InternalErrorShader")
            {
                if (testHandVisualMat != null)
                {
                    UnityEngine.Object.DestroyImmediate(testHandVisualMat);
                    testHandVisualMat = null;
                }
                Shader sh = ResolveTestHandShader();
                if (sh == null) return;
                testHandVisualMat = new Material(sh) { name = TestHandVisualMaterialName, hideFlags = HideFlags.HideAndDontSave };
                if (sh.name == "Standard")
                {
                    testHandVisualMat.SetFloat("_Mode", 2f);
                    testHandVisualMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    testHandVisualMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    testHandVisualMat.SetInt("_ZWrite", 0);
                    testHandVisualMat.EnableKeyword("_ALPHABLEND_ON");
                    testHandVisualMat.SetFloat("_Glossiness", 0.1f);
                }
                testHandVisualMat.renderQueue = 3100;
            }

            Color c = new Color(1.0f, 0.58f, 0.74f, 0.38f);
            if (testHandVisualMat.HasProperty("_Color")) testHandVisualMat.SetColor("_Color", c);
            testHandVisualMat.color = c;

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                if (mr.sharedMaterial == null || mr.sharedMaterial.shader == null || mr.sharedMaterial.shader.name == "Hidden/InternalErrorShader" || mr.sharedMaterial != testHandVisualMat)
                {
                    mr.sharedMaterial = testHandVisualMat;
                }
            }
        }

#if LILMCR_VRCSDK_AVATARS
        public static GameObject SpawnPlayModeTestHand(
            Vector3 worldPos,
            Quaternion worldRot,
            PreviewShapeMode mode,
            PreviewSenderIdentity identity,
            float customRadius = DefaultCustomRadius,
            float customHeight = DefaultCustomHeight,
            float scale = 1f)
        {
            return CreateOrUpdateSceneTestHand(worldPos, worldRot, mode, identity, customRadius, customHeight, scale);
        }
#endif

        public static void DestroySceneTestHand()
        {
            GameObject go = FindSceneTestHand();
            if (go != null)
            {
                if (!EditorApplication.isPlaying)
                    Undo.DestroyObjectImmediate(go);
                else
                    UnityEngine.Object.DestroyImmediate(go);
            }
            sceneTestHandGo = null;
            sceneHandLookupDirty = false;
            lastVisualCheckedHand = null;
            hasCachedTestHandState = false;
            SyncEditablePreviewSources();
            ClearAllTrackedPreviewMPB();
            SaveEditedPreviewSources();
            SceneView.RepaintAll();
        }

        public static void DestroyPlayModeTestHand()
        {
            DestroySceneTestHand();
        }
    }

#if LILMCR_VRCSDK_AVATARS
    /// <summary>
    /// Strips any stale Scene View preview MaterialPropertyBlock data from avatar clones prior to VRChat upload or Play build.
    /// </summary>
    public sealed class MacaronIndentPreviewBuildGuard : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return -13000; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            try
            {
                if (avatarGameObject != null)
                {
                    MacaronIndentPreview.RestoreCloneForBuild(avatarGameObject);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[lilMCR Indent] Preview build guard warning: " + e.Message);
            }
            return true;
        }
    }
#endif
}
