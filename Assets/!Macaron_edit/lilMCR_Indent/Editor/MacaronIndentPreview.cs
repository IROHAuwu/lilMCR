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
            public Shader OriginalShader;
            public int OriginalRenderQueue;
            public float OriginalTessMode;
            public float OriginalTessEnable;
            public float OriginalTessMaxFactor;
            public float OriginalTessTargetEdge;
            public bool Enabled;
            public bool WantTessRequest;
            public bool WantTess;
            public bool OverrideTessParams;
            public float TessMaxFactor;
            public float TessTargetEdge;
            public int SourceRevision;
            public int Version;
        }
        private static readonly Dictionary<(Renderer, int), SlotPreview> SlotPreviews =
            new Dictionary<(Renderer, int), SlotPreview>();
        private static BuildTarget? activePreviewBuildTargetOverride;
        private static Func<string, Shader> activePreviewShaderResolver;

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
                public Shader UpstreamShader;
                public int UpstreamRenderQueue;
                public float UpstreamTessMode;
                public float UpstreamTessEnable;
                public float UpstreamTessMaxFactor;
                public float UpstreamTessTargetEdge;
                public Material Applied;
                public bool OwnsApplied;
                public bool OwnSettings;    // another material asset shown in the slot: only auto tessellation is added to it
                public int AppliedVersion;
            }

            private readonly Dictionary<Renderer, Dictionary<int, SlotOverride>> overridesByProxy =
                new Dictionary<Renderer, Dictionary<int, SlotOverride>>();
            private readonly BuildTarget? buildTargetOverride;
            private readonly Func<string, Shader> shaderResolver;
            private bool disposed;

            public ScopedProxySession()
            {
                ActiveProxySessions.Add(this);
            }

            internal ScopedProxySession(BuildTarget buildTarget, Func<string, Shader> customShaderResolver)
            {
                buildTargetOverride = buildTarget;
                shaderResolver = customShaderResolver;
                ActiveProxySessions.Add(this);
            }

            private void ApplySlotPreviewToOverride(SlotOverride ov, SlotPreview p)
            {
                if (ov == null || ov.Applied == null || p == null || p.Temporary == null) return;
                Material dst = ov.Applied;
                BuildTarget target = buildTargetOverride ?? activePreviewBuildTargetOverride ?? EditorUserBuildSettings.activeBuildTarget;
                Func<string, Shader> resolver = shaderResolver ?? activePreviewShaderResolver;

                if (MacaronIndentTessellation.CanUpgradeOrConfigureTessellation(
                    target,
                    ov.OwnSettings ? MacaronIndentMaterialSync.IsOn(ov.UpstreamBase) : p.Enabled,
                    ov.OwnSettings ? p.OverrideTessParams : p.WantTessRequest,
                    ov.UpstreamShader,
                    resolver,
                    out Shader targetShader,
                    out bool alreadyTess))
                {
                    MacaronIndentTessellation.ApplyTessellationToClone(
                        dst,
                        targetShader,
                        alreadyTess,
                        true,
                        p.OverrideTessParams,
                        p.OverrideTessParams ? p.TessMaxFactor : ov.UpstreamTessMaxFactor,
                        p.OverrideTessParams ? p.TessTargetEdge : ov.UpstreamTessTargetEdge,
                        ov.UpstreamRenderQueue);
                }
                else
                {
                    MacaronIndentTessellation.RestoreTessellationOnClone(
                        dst,
                        ov.UpstreamShader,
                        ov.UpstreamRenderQueue,
                        ov.UpstreamTessMode,
                        ov.UpstreamTessEnable,
                        ov.UpstreamTessMaxFactor,
                        ov.UpstreamTessTargetEdge);
                }
                if (!ov.OwnSettings)
                {
                    CopyNonTessIndentProperties(p.Temporary, dst);
                    dst.SetFloat("_MCR_IndentEnable", p.Enabled ? 1f : 0f);
                }

                MacaronCore.SyncCapturePass(dst);
                MacaronCore.SyncShaderKeywords(dst);
            }

            public void Apply(Renderer original, Renderer proxy)
            {
                if (disposed || original == null || proxy == null || original == proxy ||
                    (proxy.gameObject.hideFlags & HideFlags.DontSaveInEditor) == 0) return;

                proxy.GetSharedMaterials(ProxyMaterialsScratch);
                Material[] writableMats = null;
                overridesByProxy.TryGetValue(proxy, out Dictionary<int, SlotOverride> proxyOverrides);
                IReadOnlyDictionary<int, MacaronPreviewSlots.Copy> copies = MacaronPreviewSlots.On(proxy);

                for (int slot = 0; slot < ProxyMaterialsScratch.Count; slot++)
                {
                    Material currentMat = ProxyMaterialsScratch[slot];
                    SlotOverride existing = null;
                    bool hasExisting = proxyOverrides != null && proxyOverrides.TryGetValue(slot, out existing);
                    MacaronPreviewSlots.Copy copy = null;
                    if (copies != null && copies.TryGetValue(slot, out copy) && copy.Source == null) copy = null;
                    bool hasPreview = SlotPreviews.TryGetValue((original, copy != null ? copy.Origin : slot), out SlotPreview p) && p.Temporary != null;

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
                        if (existing.SourceTemp == p.Temporary && existing.Original == original &&
                            (copy == null || existing.AppliedVersion == p.Version))
                        {
                            if (existing.OwnsApplied && existing.AppliedVersion != p.Version && existing.Applied != null)
                            {
                                ApplySlotPreviewToOverride(existing, p);
                                existing.AppliedVersion = p.Version;
                            }
                            else if (!existing.OwnsApplied)
                            {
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
                    else if (hasExisting && copy != null && currentMat == existing.UpstreamBase && existing.Applied != null &&
                        existing.SourceTemp == p.Temporary && existing.Original == original && existing.AppliedVersion == p.Version)
                    {
                        // NDMF puts the upstream materials back every frame. The upstream preview makes a new one when its source changes.
                        if (writableMats == null) writableMats = proxy.sharedMaterials;
                        if (slot < writableMats.Length) writableMats[slot] = existing.Applied;
                        continue;
                    }
                    else if (hasExisting)
                    {
                        // Upstream filter replaced the slot material; drop stale override safely.
                        DestroyOverrideIfOwned(existing);
                        proxyOverrides.Remove(slot);
                        hasExisting = false;
                    }

                    if (currentMat == null) continue;

                    SlotOverride createdOverride;
                    if (copy == null && currentMat == p.Source)
                    {
                        createdOverride = new SlotOverride
                        {
                            Original = original,
                            SourceTemp = p.Temporary,
                            UpstreamBase = currentMat,
                            UpstreamShader = currentMat.shader,
                            UpstreamRenderQueue = currentMat.renderQueue,
                            UpstreamTessMode = MacaronIndentTessellation.GetMaterialTessMode(currentMat),
                            UpstreamTessEnable = MacaronIndentTessellation.GetMaterialTessEnabledFloat(currentMat),
                            UpstreamTessMaxFactor = MacaronIndentTessellation.GetMaterialTessMaxFactor(currentMat),
                            UpstreamTessTargetEdge = MacaronIndentTessellation.GetMaterialTessTargetEdge(currentMat),
                            Applied = p.Temporary,
                            OwnsApplied = false,
                            AppliedVersion = p.Version,
                        };
                    }
                    else
                    {
                        // The settings go into the material a copy was made of, then the copy is made again: what it switches
                        // off depends on whether Skin Press is on.
                        Material basis = copy != null ? copy.Source : currentMat;
                        if (!basis.HasProperty("_MCR_IndentEnable")) continue;
                        // Temporary copies of Source from other previews carry its settings. An asset is another material that a
                        // Material Setter put into the slot: like in the build, the slot's setting does not apply to it.
                        bool ownSettings = basis != p.Source && EditorUtility.IsPersistent(basis);
                        if (ownSettings && !(p.OverrideTessParams && MacaronIndentMaterialSync.IsOn(basis))) continue;
                        Shader origShader = basis.shader;
                        int origRq = basis.renderQueue;
                        float origTessMode = MacaronIndentTessellation.GetMaterialTessMode(basis);
                        float origTessEnable = MacaronIndentTessellation.GetMaterialTessEnabledFloat(basis);
                        float origTessMaxFactor = MacaronIndentTessellation.GetMaterialTessMaxFactor(basis);
                        float origTessTargetEdge = MacaronIndentTessellation.GetMaterialTessTargetEdge(basis);

                        Material applied = new Material(basis)
                        {
                            name = currentMat.name + MacaronIndent.PreviewMaterialSuffix,
                            hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave,
                        };
                        if (applied.isVariant) applied.parent = null;

                        createdOverride = new SlotOverride
                        {
                            Original = original,
                            SourceTemp = p.Temporary,
                            UpstreamBase = currentMat,
                            UpstreamShader = origShader,
                            UpstreamRenderQueue = origRq,
                            UpstreamTessMode = origTessMode,
                            UpstreamTessEnable = origTessEnable,
                            UpstreamTessMaxFactor = origTessMaxFactor,
                            UpstreamTessTargetEdge = origTessTargetEdge,
                            Applied = applied,
                            OwnsApplied = true,
                            OwnSettings = ownSettings,
                            AppliedVersion = p.Version,
                        };
                        ApplySlotPreviewToOverride(createdOverride, p);
                        if (copy != null)
                        {
                            Material made = copy.Make(applied);
                            made.name = applied.name;
                            made.hideFlags = applied.hideFlags;
                            UnityEngine.Object.DestroyImmediate(applied);
                            createdOverride.Applied = applied = made;
                        }
                        OwnedCloneUpstream[applied] = currentMat;
                    }

                    if (proxyOverrides == null)
                    {
                        proxyOverrides = new Dictionary<int, SlotOverride>();
                        overridesByProxy.Add(proxy, proxyOverrides);
                    }
                    proxyOverrides[slot] = createdOverride;

                    if (writableMats == null) writableMats = proxy.sharedMaterials;
                    if (slot < writableMats.Length) writableMats[slot] = createdOverride.Applied;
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

        // lilMCR shaders have over 1000 properties and few of them belong to Skin Press; this copy can run every frame.
        private struct IndentProperty { public int Index; public int Id; public UnityEngine.Rendering.ShaderPropertyType Type; }
        private static readonly Dictionary<Shader, (int count, List<IndentProperty> list)> IndentPropertyCache =
            new Dictionary<Shader, (int count, List<IndentProperty> list)>();

        private static List<IndentProperty> NonTessIndentProperties(Shader shader)
        {
            int count = shader.GetPropertyCount();
            if (IndentPropertyCache.TryGetValue(shader, out var cached) && cached.count == count)
            {
                // A shader that was imported again keeps its object but may have other properties.
                bool valid = true;
                for (int i = 0; i < cached.list.Count && valid; i++)
                    valid = shader.GetPropertyNameId(cached.list[i].Index) == cached.list[i].Id;
                if (valid) return cached.list;
            }
            var list = new List<IndentProperty>();
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                if (!name.StartsWith("_MCR_Indent", StringComparison.Ordinal)) continue;
                if (name.StartsWith("_MCR_IndentTess", StringComparison.Ordinal)) continue;
                list.Add(new IndentProperty { Index = i, Id = shader.GetPropertyNameId(i), Type = shader.GetPropertyType(i) });
            }
            IndentPropertyCache[shader] = (count, list);
            return list;
        }

        private static void CopyNonTessIndentProperties(Material src, Material dst)
        {
            if (src == null || dst == null || src.shader == null || dst.shader == null) return;
            foreach (IndentProperty property in NonTessIndentProperties(src.shader))
            {
                int id = property.Id;
                if (!dst.HasProperty(id)) continue;
                switch (property.Type)
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        dst.SetColor(id, src.GetColor(id));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        dst.SetVector(id, src.GetVector(id));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range:
                        dst.SetFloat(id, src.GetFloat(id));
                        break;
#if UNITY_2021_1_OR_NEWER
                    case UnityEngine.Rendering.ShaderPropertyType.Int:
                        dst.SetInteger(id, src.GetInteger(id));
                        break;
#else
                    case UnityEngine.Rendering.ShaderPropertyType.Int:
                        dst.SetInt(id, src.GetInt(id));
                        break;
#endif
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        dst.SetTexture(id, src.GetTexture(id));
                        dst.SetTextureScale(id, src.GetTextureScale(id));
                        dst.SetTextureOffset(id, src.GetTextureOffset(id));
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

        private static void CaptureSourceBaseline(SlotPreview preview)
        {
            Material src = preview.Source;
            preview.OriginalShader = src.shader;
            preview.OriginalRenderQueue = src.renderQueue;
            preview.OriginalTessMode = MacaronIndentTessellation.GetMaterialTessMode(src);
            preview.OriginalTessEnable = MacaronIndentTessellation.GetMaterialTessEnabledFloat(src);
            preview.OriginalTessMaxFactor = MacaronIndentTessellation.GetMaterialTessMaxFactor(src);
            preview.OriginalTessTargetEdge = MacaronIndentTessellation.GetMaterialTessTargetEdge(src);
        }

        private static void ApplySlotPreviewMaterialState(
            SlotPreview preview,
            BuildTarget buildTarget,
            Func<string, Shader> shaderResolver)
        {
            Material copy = preview.Temporary;
            if (copy == null || preview.Source == null) return;

            if (MacaronIndentTessellation.CanUpgradeOrConfigureTessellation(
                buildTarget,
                preview.Enabled,
                preview.WantTessRequest,
                preview.OriginalShader,
                shaderResolver,
                out Shader targetShader,
                out bool alreadyTess))
            {
                MacaronIndentTessellation.ApplyTessellationToClone(
                    copy,
                    targetShader,
                    alreadyTess,
                    true,
                    preview.OverrideTessParams,
                    preview.TessMaxFactor,
                    preview.TessTargetEdge,
                    preview.OriginalRenderQueue);
                copy.SetFloat("_MCR_IndentEnable", preview.Enabled ? 1f : 0f);
            }
            else
            {
                MacaronIndentTessellation.RestoreTessellationOnClone(
                    copy,
                    preview.OriginalShader,
                    preview.OriginalRenderQueue,
                    preview.OriginalTessMode,
                    preview.OriginalTessEnable,
                    preview.OriginalTessMaxFactor,
                    preview.OriginalTessTargetEdge);
                copy.SetFloat("_MCR_IndentEnable", preview.Enabled ? 1f : 0f);
            }

            MacaronCore.SyncCapturePass(copy);
            MacaronCore.SyncShaderKeywords(copy);
        }

        internal static void SyncEditablePreviewSources()
        {
            BuildTarget buildTarget = activePreviewBuildTargetOverride ?? EditorUserBuildSettings.activeBuildTarget;
            bool changed = false;
            foreach (var preview in SlotPreviews.Values)
            {
                if (preview.Source == null || preview.Temporary == null) continue;
                int revision = EditorUtility.GetDirtyCount(preview.Source);
                if (revision == preview.SourceRevision) continue;
                preview.SourceRevision = revision;
                CaptureSourceBaseline(preview);
                if (preview.Temporary.shader != preview.OriginalShader)
                    preview.Temporary.shader = preview.OriginalShader;
                preview.Temporary.CopyPropertiesFromMaterial(preview.Source);
                preview.Temporary.renderQueue = preview.OriginalRenderQueue;
                if (!preview.OverrideTessParams)
                {
                    bool matTessOn = preview.Enabled && MacaronIndentTessellation.GetMaterialTessEnabled(preview.Source);
                    preview.WantTessRequest = matTessOn;
                    preview.WantTess = MacaronIndentTessellation.CanUpgradeOrConfigureTessellation(
                        buildTarget,
                        preview.Enabled,
                        matTessOn,
                        preview.OriginalShader,
                        activePreviewShaderResolver,
                        out _,
                        out _);
                    preview.TessMaxFactor = preview.OriginalTessMaxFactor;
                    preview.TessTargetEdge = preview.OriginalTessTargetEdge;
                }
                ApplySlotPreviewMaterialState(preview, buildTarget, activePreviewShaderResolver);
                preview.Version++;
                if (EditorUtility.IsPersistent(preview.Source) && EditorUtility.IsDirty(preview.Source))
                    EditedPreviewSources.Add(preview.Source);
                changed = true;
            }
            if (changed)
            {
                NotifyScopedPreviewStateChanged();
                SceneView.RepaintAll();
            }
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

        internal static void UpdateSlotPreviews(
            GameObject avatar,
            BuildTarget? buildTargetOverride = null,
            Func<string, Shader> shaderResolver = null)
        {
            activePreviewBuildTargetOverride = buildTargetOverride;
            activePreviewShaderResolver = shaderResolver;

            if (avatar == null)
            {
                if (RestoreSlotPreviews()) NotifyScopedPreviewStateChanged();
                return;
            }

            BuildTarget buildTarget = buildTargetOverride ?? EditorUserBuildSettings.activeBuildTarget;
            var keep = new HashSet<(Renderer, int)>();
            bool stateChanged = false;

            MacaronIndent[] allComps = avatar.GetComponentsInChildren<MacaronIndent>(true);
            var activeComps = new List<MacaronIndent>(allComps != null ? allComps.Length : 0);
            if (allComps != null)
            {
                for (int i = 0; i < allComps.Length; i++)
                {
                    MacaronIndent c = allComps[i];
                    if (c != null && c.enabled && c.gameObject.activeInHierarchy)
                        activeComps.Add(c);
                }
            }

            if (activeComps.Count > 0)
            {
                var candidateRenderers = new List<Renderer>();
                var seenRenderers = new HashSet<Renderer>();
                List<Renderer> allAvatarRenderers = null;

                for (int i = 0; i < activeComps.Count; i++)
                {
                    MacaronIndent c = activeComps[i];
                    if (c.materialSlots != null)
                    {
                        for (int s = 0; s < c.materialSlots.Count; s++)
                        {
                            var entry = c.materialSlots[s];
                            if (entry != null && entry.renderer != null && entry.renderer.transform.IsChildOf(avatar.transform) && seenRenderers.Add(entry.renderer))
                                candidateRenderers.Add(entry.renderer);
                        }
                    }

                    if (c.autoDetectRenderers)
                    {
                        if (allAvatarRenderers == null) allAvatarRenderers = MacaronCore.AvatarRenderers(avatar);
                        for (int rIdx = 0; rIdx < allAvatarRenderers.Count; rIdx++)
                        {
                            Renderer r = allAvatarRenderers[rIdx];
                            if (r != null && r.transform.IsChildOf(avatar.transform) && seenRenderers.Add(r))
                                candidateRenderers.Add(r);
                        }
                    }
                    else if (c.targetRenderers != null)
                    {
                        for (int rIdx = 0; rIdx < c.targetRenderers.Count; rIdx++)
                        {
                            Renderer r = c.targetRenderers[rIdx];
                            if (r != null && r.transform.IsChildOf(avatar.transform) && seenRenderers.Add(r))
                                candidateRenderers.Add(r);
                        }
                    }
                }

                for (int rIdx = 0; rIdx < candidateRenderers.Count; rIdx++)
                {
                    Renderer renderer = candidateRenderers[rIdx];
                    if (renderer == null) continue;
                    Material[] slots = renderer.sharedMaterials;
                    if (slots == null || slots.Length == 0) continue;

                    bool isTargetOfAny = false;
                    bool compAutoTess = false;
                    float compMaxFactor = MacaronIndent.DefaultTessMaxFactor;
                    float compTargetEdge = MacaronIndent.DefaultTessTargetEdge;
                    for (int cIdx = 0; cIdx < activeComps.Count; cIdx++)
                    {
                        MacaronIndent c = activeComps[cIdx];
                        bool targetsRenderer = c.autoDetectRenderers || (c.targetRenderers != null && c.targetRenderers.Contains(renderer));
                        if (!targetsRenderer) continue;
                        isTargetOfAny = true;
                        if (c.autoTessellation && !compAutoTess)
                        {
                            compAutoTess = true;
                            compMaxFactor = c.GetEffectiveTessMaxFactor();
                            compTargetEdge = c.GetEffectiveTessTargetEdge();
                        }
                    }

                    for (int slot = 0; slot < slots.Length; slot++)
                    {
                        Material source = SourceMaterial(renderer, slot, slots[slot]);
                        source = MacaronCore.UnwrapPreviewMaterial(source);
                        if (source == null || !MacaronCore.IsMacaronMaterial(source) || !source.HasProperty("_MCR_IndentEnable"))
                            continue;

                        bool hasSlotEntry = false;
                        bool slotEnabled = false;
                        for (int cIdx = 0; cIdx < activeComps.Count; cIdx++)
                        {
                            if (activeComps[cIdx].TryGetMaterialSlot(renderer, slot, source, out bool ovEnabled))
                            {
                                hasSlotEntry = true;
                                slotEnabled = ovEnabled;
                                break;
                            }
                        }

                        bool sourceIndentOn = MacaronIndentMaterialSync.IsOn(source);
                        bool effectiveEnabled = hasSlotEntry ? slotEnabled : sourceIndentOn;
                        bool effectiveActiveOnTarget = effectiveEnabled && (isTargetOfAny || hasSlotEntry);

                        bool wantTessRequest = effectiveActiveOnTarget
                            && (compAutoTess || MacaronIndentTessellation.GetMaterialTessEnabled(source));
                        bool overrideTessParams = compAutoTess;
                        float tessMaxFactor = compAutoTess ? compMaxFactor : MacaronIndentTessellation.GetMaterialTessMaxFactor(source);
                        float tessTargetEdge = compAutoTess ? compTargetEdge : MacaronIndentTessellation.GetMaterialTessTargetEdge(source);

                        bool canTess = MacaronIndentTessellation.CanUpgradeOrConfigureTessellation(
                            buildTarget,
                            effectiveActiveOnTarget,
                            wantTessRequest,
                            source.shader,
                            shaderResolver,
                            out _,
                            out bool alreadyTess);

                        bool needsIndentOverride = effectiveEnabled != sourceIndentOn;
                        bool needsTessOverride = canTess
                            && (!alreadyTess || overrideTessParams || !MacaronIndentTessellation.GetMaterialTessEnabled(source));

                        if (!needsIndentOverride && !needsTessOverride) continue;

                        var key = (renderer, slot);
                        if (SlotPreviews.TryGetValue(key, out SlotPreview existing) && existing.Source == source && existing.Temporary != null)
                        {
                            bool diff = existing.Enabled != effectiveEnabled
                                || existing.WantTessRequest != wantTessRequest
                                || existing.WantTess != canTess
                                || existing.OverrideTessParams != overrideTessParams
                                || !Mathf.Approximately(existing.TessMaxFactor, tessMaxFactor)
                                || !Mathf.Approximately(existing.TessTargetEdge, tessTargetEdge);
                            if (diff)
                            {
                                existing.Enabled = effectiveEnabled;
                                existing.WantTessRequest = wantTessRequest;
                                existing.WantTess = canTess;
                                existing.OverrideTessParams = overrideTessParams;
                                existing.TessMaxFactor = tessMaxFactor;
                                existing.TessTargetEdge = tessTargetEdge;
                                ApplySlotPreviewMaterialState(existing, buildTarget, shaderResolver);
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
                            var copy = new Material(source)
                            {
                                name = source.name + MacaronIndent.PreviewMaterialSuffix,
                                hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave,
                            };
                            if (copy.isVariant) copy.parent = null;
                            var created = new SlotPreview
                            {
                                Source = source,
                                Temporary = copy,
                                Enabled = effectiveEnabled,
                                WantTessRequest = wantTessRequest,
                                WantTess = canTess,
                                OverrideTessParams = overrideTessParams,
                                TessMaxFactor = tessMaxFactor,
                                TessTargetEdge = tessTargetEdge,
                                SourceRevision = EditorUtility.GetDirtyCount(source),
                                Version = 1,
                            };
                            CaptureSourceBaseline(created);
                            ApplySlotPreviewMaterialState(created, buildTarget, shaderResolver);
                            SlotPreviews[key] = created;
                            stateChanged = true;
                        }
                        keep.Add(key);
                    }
                }
            }

            bool removedAny = RestoreSlotPreviews(keep);
            PublishPreviewTargets();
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
        private static readonly Transform[] CachedContactNodes = new Transform[6];
        private static readonly Matrix4x4[] CachedContactMatrices = new Matrix4x4[6];
        private static readonly List<Renderer> StaleTrackedScratch = new List<Renderer>();
        private static readonly List<ContactSpec> ContactSpecsScratch = new List<ContactSpec>(6);
        private static bool hasCachedTestHandState;
        private static bool testHandPreviewDirty;
        private static bool sceneHandLookupDirty = true;
        private static GameObject lastVisualCheckedHand;
        private static MacaronIndent lastTestHandIndent;
        private static readonly List<(MacaronIndent component, bool active)> PreviewedComponents = new List<(MacaronIndent component, bool active)>();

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
            MacaronUndoHelper.Subscribe(OnUndoRedo);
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

        private static void OnUndoRedo()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            testHandPreviewDirty = true;
            SceneView.RepaintAll();
        }

        private static void OnHierarchyChanged()
        {
            if (sceneTestHandGo == null) sceneHandLookupDirty = true;
            else if (activeAvatar == null || lastTestHandIndent == null) testHandPreviewDirty = true;
        }

        private static void OnSceneOpened(UnityEngine.SceneManagement.Scene scene, UnityEditor.SceneManagement.OpenSceneMode mode)
        {
            sceneTestHandGo = null;
            Array.Clear(CachedContactNodes, 0, CachedContactNodes.Length);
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

        private static void ShutdownCleanup()
        {
            previewEnabled = false;
            suspendedByCoordinator = false;
            Array.Clear(CachedContactNodes, 0, CachedContactNodes.Length);
            StaleTrackedScratch.Clear();
            ContactSpecsScratch.Clear();
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorApplication.update -= OnEditorUpdate;
            SceneView.duringSceneGui -= OnSceneGUI;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            EditorApplication.quitting -= OnEditorQuitting;
            MacaronUndoHelper.Unsubscribe(OnUndoRedo);
            ClearAllTrackedPreviewMPB();
            DisposeAllProxySessions();
            DestroyTestHandVisualMaterial();
            MacaronPreviewCoordinator.UnregisterLivePreview(CoordinatorId);
        }

        private static void OnBeforeAssemblyReload()
        {
            ShutdownCleanup();
        }

        private static void OnEditorQuitting()
        {
            ShutdownCleanup();
        }

        public static float IntToFloatBits(int value)
        {
            BitCast32 bits = default;
            bits.IntValue = value;
            return bits.FloatValue;
        }

        public static int FloatToIntBits(float value)
        {
            BitCast32 bits = default;
            bits.FloatValue = value;
            return bits.IntValue;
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

        // The components the build uses.
        private static bool IsActive(MacaronIndent c) => c != null && c.enabled && c.gameObject.activeInHierarchy;

        /// <summary>
        /// Resolves the target renderers for an avatar: those of every active MacaronIndent, none when all of them are
        /// inactive, and all avatar renderers containing at least one lilMCR material when there is no component.
        /// </summary>
        public static List<Renderer> CollectTargetRenderers(GameObject avatar)
        {
            return CollectTargetsOf(avatar, null);
        }

        // wanted limits the components (null = all). Without any component there is nothing to ask.
        private static List<Renderer> CollectTargetsOf(GameObject avatar, Func<MacaronIndent, bool> wanted)
        {
            var result = new List<Renderer>();
            if (avatar == null) return result;

            MacaronIndent[] components = avatar.GetComponentsInChildren<MacaronIndent>(true);
            var seen = new HashSet<Renderer>();
            bool autoDetect = components.Length == 0;
            foreach (MacaronIndent c in components)
            {
                if (!IsActive(c) || (wanted != null && !wanted(c))) continue;
                if (c.autoDetectRenderers) { autoDetect = true; continue; }
                if (c.targetRenderers == null) continue;
                foreach (Renderer r in c.targetRenderers)
                    if (r != null && r.transform.IsChildOf(avatar.transform) && seen.Add(r)) result.Add(r);
            }
            if (!autoDetect) return result;

            foreach (Renderer r in MacaronCore.AvatarRenderers(avatar))
                if (HasMacaronMaterial(r) && seen.Add(r)) result.Add(r);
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
            lastTestHandIndent = null;
            hasInitializedPose = false;
            if (activeAvatar != null) ResetPose(activeAvatar);
            else RefreshActivePreview();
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
                if (!previewEnabled && (hasCachedTestHandState || TrackedRenderers.Count > 0 || SlotPreviews.Count > 0))
                {
                    SyncEditablePreviewSources();
                    ClearAllTrackedPreviewMPB();
                    SaveEditedPreviewSources();
                    hasCachedTestHandState = false;
                    SceneView.RepaintAll();
                }
                return false;
            }

            if (testHand != lastVisualCheckedHand)
            {
                EnsureTestHandVisualMaterial(testHand);
                lastVisualCheckedHand = testHand;
                force = true;
            }

            Transform handTransform = testHand.transform;
            Transform palmNode = handTransform.Find(ContactNodeNames[0]);
            bool isArticulated = palmNode != null;
            bool moved = force || testHandPreviewDirty || !hasCachedTestHandState;

            if (isArticulated)
            {
                CachedContactNodes[0] = palmNode;
                for (int i = 0; i < ContactNodeNames.Length; i++)
                {
                    Transform node = i == 0 ? palmNode : handTransform.Find(ContactNodeNames[i]);
                    CachedContactNodes[i] = node;
                    Matrix4x4 m = node != null ? node.localToWorldMatrix : handTransform.localToWorldMatrix;
                    if (!moved && m != CachedContactMatrices[i]) moved = true;
                    CachedContactMatrices[i] = m;
                }
            }
            else
            {
                Array.Clear(CachedContactNodes, 0, CachedContactNodes.Length);
                Matrix4x4 m = handTransform.localToWorldMatrix;
                if (!moved && m != CachedContactMatrices[0]) moved = true;
                CachedContactMatrices[0] = m;
            }

            // Unity's destroyed component compares equal to null. A hand that started
            // without an Indent component may still use material-only preview.
            bool lostIndent = !ReferenceEquals(lastTestHandIndent, null) && lastTestHandIndent == null;
            bool differentScene = activeAvatar != null && testHand.scene != activeAvatar.scene;
            if (activeAvatar == null || differentScene || lostIndent)
            {
                if (TrackedRenderers.Count > 0 || SlotPreviews.Count > 0)
                {
                    ClearAllTrackedPreviewMPB();
                    SceneView.RepaintAll();
                }
                if (differentScene)
                {
                    hasCachedTestHandState = false;
                    return false;
                }
            }
            for (int i = 0; i < PreviewedComponents.Count && !moved; i++)
                moved = IsActive(PreviewedComponents[i].component) != PreviewedComponents[i].active;
            if (!moved) return false;

            MacaronIndent indent = activeAvatar != null && !EditorUtility.IsPersistent(activeAvatar) && activeAvatar.scene.IsValid()
                ? activeAvatar.GetComponentInChildren<MacaronIndent>(true)
                : null;
            if (indent == null)
            {
                GameObject resolved = FindFirstAvatarWithIndentInScene();
                if (resolved != null)
                {
                    activeAvatar = resolved;
                    indent = activeAvatar.GetComponentInChildren<MacaronIndent>(true);
                }
            }
            if (activeAvatar == null || testHand.scene != activeAvatar.scene || (lostIndent && indent == null))
            {
                ClearAllTrackedPreviewMPB();
                PreviewedComponents.Clear(); // a destroyed one would count as a change on every update
                testHandPreviewDirty = false;
                hasCachedTestHandState = true;
                return false;
            }

            lastTestHandIndent = indent;
            PreviewedComponents.Clear();
            foreach (MacaronIndent c in activeAvatar.GetComponentsInChildren<MacaronIndent>(true)) PreviewedComponents.Add((c, IsActive(c)));
            UpdateSlotPreviews(activeAvatar);
            testHandPreviewDirty = false;
            hasCachedTestHandState = true;

            List<Renderer> renderers = CollectTargetRenderers(activeAvatar);
            if (TrackedRenderers.Count > 0)
            {
                StaleTrackedScratch.Clear();
                foreach (Renderer tr in TrackedRenderers)
                {
                    if (tr == null || !renderers.Contains(tr)) StaleTrackedScratch.Add(tr);
                }
                if (StaleTrackedScratch.Count > 0)
                {
                    ClearPreviewMPB(StaleTrackedScratch);
                    StaleTrackedScratch.Clear();
                }
            }

            if (renderers.Count == 0) return true;

            // The hand counts as somebody else's; a mesh that takes only the wearer's own hands sees it as theirs.
            List<Renderer> fromOthers = CollectTargetsOf(activeAvatar, c => c.allowOthers);
            List<Renderer> fromSelf = CollectTargetsOf(activeAvatar, c => c.allowSelf);
            fromSelf.RemoveAll(fromOthers.Contains);
            renderers.RemoveAll(x => fromOthers.Contains(x) || fromSelf.Contains(x));
            ClearPreviewMPB(renderers);

            const int selfPid = 1;
            if (isArticulated)
            {
                foreach (List<Renderer> group in new[] { fromOthers, fromSelf })
                {
                    if (group.Count == 0) continue;
                    ContactSpecsScratch.Clear();
                    for (int i = 0; i < ContactNodeNames.Length; i++)
                    {
                        Transform node = CachedContactNodes[i];
                        if (node == null || !node.gameObject.activeInHierarchy) continue;
                        ContactSpecsScratch.Add(new ContactSpec
                        {
                            Transform = i == 0 ? node.localToWorldMatrix : FingerContactMatrix(node, (ContactNodeTagMasks[i] & TagBitFingerLittle) != 0u),
                            PlayerId = group == fromOthers ? 2 : selfPid,
                            TagMask = ContactNodeTagMasks[i],
                        });
                    }
                    ApplyPreviewMPB(group, activeAvatar.transform, ContactSpecsScratch, selfPid);
                }
                ContactSpecsScratch.Clear();
            }
            else
            {
                fromOthers.AddRange(fromSelf);
                ApplySinglePreviewContact(fromOthers, activeAvatar.transform, CachedContactMatrices[0], shapeMode, PreviewSenderIdentity.Other);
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

            UpdateSlotPreviews(activeAvatar);
            List<Renderer> renderers = CollectTargetRenderers(activeAvatar);
            if (renderers.Count == 0)
            {
                ClearAllTrackedPreviewMPB();
                return;
            }

            bool isSelf = senderIdentity != PreviewSenderIdentity.Other;
            List<Renderer> allowed = CollectTargetsOf(activeAvatar, c => isSelf ? c.allowSelf : c.allowOthers);
            renderers.RemoveAll(allowed.Contains);
            ClearPreviewMPB(renderers);

            Matrix4x4 trs = Matrix4x4.TRS(handPosition, handRotation, Vector3.one * handScale);
            ApplySinglePreviewContact(allowed, activeAvatar.transform, trs, shapeMode, senderIdentity);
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
                    RefreshActivePreview();
                }
            }
            else
            {
                Vector3 nextPos = Handles.PositionHandle(handPosition, handRotation);
                if (EditorGUI.EndChangeCheck())
                {
                    handPosition = nextPos;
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

            sceneTestHandGo = FindTestHandIn(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount && sceneTestHandGo == null; i++)
                sceneTestHandGo = FindTestHandIn(UnityEngine.SceneManagement.SceneManager.GetSceneAt(i));
            return sceneTestHandGo;
        }

        private static GameObject FindTestHandIn(UnityEngine.SceneManagement.Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            foreach (GameObject root in scene.GetRootGameObjects())
                if (root != null && root.name == SceneTestHandName) return root;
            return null;
        }

        // The preview only touches an avatar in the hand's own scene. Preview scenes (Prefab Mode) take no hand.
        private static void MoveHandToAvatarScene(GameObject hand, bool isNew)
        {
            if (activeAvatar == null || EditorUtility.IsPersistent(activeAvatar)) return;
            UnityEngine.SceneManagement.Scene scene = activeAvatar.scene;
            if (!scene.IsValid() || !scene.isLoaded || scene == hand.scene ||
                UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(scene)) return;
            if (isNew || EditorApplication.isPlaying) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(hand, scene);
            else Undo.MoveGameObjectToScene(hand, scene, "Update lilMCR Test Hand");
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
            if (go.transform.parent == null) MoveHandToAvatarScene(go, false);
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
                MoveHandToAvatarScene(go, true);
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
            if (!isNew) MoveHandToAvatarScene(go, false);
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
            // The nodes of a new hand go with its root; on an old one, undo has to take them away and bring back the old ones.
            bool registerNodes = !isNew && !EditorApplication.isPlaying;
            if (registerNodes) Undo.RegisterCreatedObjectUndo(palmGo, "Update lilMCR Test Hand");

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
                if (registerNodes) Undo.RegisterCreatedObjectUndo(fingerGo, "Update lilMCR Test Hand");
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
            Array.Clear(CachedContactNodes, 0, CachedContactNodes.Length);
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

    internal static class MacaronIndentTessellation
    {
        public static bool IsPcDesktopBuildTarget(BuildTarget target)
        {
            return target == BuildTarget.StandaloneWindows
                || target == BuildTarget.StandaloneWindows64
                || target == BuildTarget.StandaloneLinux64;
        }

        public static bool TryResolveTessellationTarget(
            string shaderName,
            out string targetTessShaderName,
            out bool alreadyTessellation)
        {
            targetTessShaderName = null;
            alreadyTessellation = false;
            if (string.IsNullOrEmpty(shaderName)) return false;

            switch (shaderName)
            {
                // 10 Standard Macaron -> Tessellation mappings
                case "Macaron/lilToon":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/Opaque";
                    return true;
                case "Hidden/Macaron/Cutout":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/Cutout";
                    return true;
                case "Hidden/Macaron/Transparent":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/Transparent";
                    return true;
                case "Hidden/Macaron/OnePassTransparent":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/OnePassTransparent";
                    return true;
                case "Hidden/Macaron/TwoPassTransparent":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/TwoPassTransparent";
                    return true;
                case "Hidden/Macaron/OpaqueOutline":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/OpaqueOutline";
                    return true;
                case "Hidden/Macaron/CutoutOutline":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/CutoutOutline";
                    return true;
                case "Hidden/Macaron/TransparentOutline":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/TransparentOutline";
                    return true;
                case "Hidden/Macaron/OnePassTransparentOutline":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/OnePassTransparentOutline";
                    return true;
                case "Hidden/Macaron/TwoPassTransparentOutline":
                    targetTessShaderName = "Hidden/Macaron/Tessellation/TwoPassTransparentOutline";
                    return true;

                // 10 PCSS Macaron -> PCSS Tessellation mappings
                case "Macaron/PCSS/lilToon":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/Opaque";
                    return true;
                case "Hidden/Macaron/PCSS/Cutout":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/Cutout";
                    return true;
                case "Hidden/Macaron/PCSS/Transparent":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/Transparent";
                    return true;
                case "Hidden/Macaron/PCSS/OnePassTransparent":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/OnePassTransparent";
                    return true;
                case "Hidden/Macaron/PCSS/TwoPassTransparent":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/TwoPassTransparent";
                    return true;
                case "Hidden/Macaron/PCSS/OpaqueOutline":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/OpaqueOutline";
                    return true;
                case "Hidden/Macaron/PCSS/CutoutOutline":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/CutoutOutline";
                    return true;
                case "Hidden/Macaron/PCSS/TransparentOutline":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/TransparentOutline";
                    return true;
                case "Hidden/Macaron/PCSS/OnePassTransparentOutline":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/OnePassTransparentOutline";
                    return true;
                case "Hidden/Macaron/PCSS/TwoPassTransparentOutline":
                    targetTessShaderName = "Hidden/Macaron/PCSS/Tessellation/TwoPassTransparentOutline";
                    return true;

                // 20 Already-Tessellation variants (keep shader and Compat mode = 0)
                case "Hidden/Macaron/Tessellation/Opaque":
                case "Hidden/Macaron/Tessellation/Cutout":
                case "Hidden/Macaron/Tessellation/Transparent":
                case "Hidden/Macaron/Tessellation/OnePassTransparent":
                case "Hidden/Macaron/Tessellation/TwoPassTransparent":
                case "Hidden/Macaron/Tessellation/OpaqueOutline":
                case "Hidden/Macaron/Tessellation/CutoutOutline":
                case "Hidden/Macaron/Tessellation/TransparentOutline":
                case "Hidden/Macaron/Tessellation/OnePassTransparentOutline":
                case "Hidden/Macaron/Tessellation/TwoPassTransparentOutline":
                case "Hidden/Macaron/PCSS/Tessellation/Opaque":
                case "Hidden/Macaron/PCSS/Tessellation/Cutout":
                case "Hidden/Macaron/PCSS/Tessellation/Transparent":
                case "Hidden/Macaron/PCSS/Tessellation/OnePassTransparent":
                case "Hidden/Macaron/PCSS/Tessellation/TwoPassTransparent":
                case "Hidden/Macaron/PCSS/Tessellation/OpaqueOutline":
                case "Hidden/Macaron/PCSS/Tessellation/CutoutOutline":
                case "Hidden/Macaron/PCSS/Tessellation/TransparentOutline":
                case "Hidden/Macaron/PCSS/Tessellation/OnePassTransparentOutline":
                case "Hidden/Macaron/PCSS/Tessellation/TwoPassTransparentOutline":
                    targetTessShaderName = shaderName;
                    alreadyTessellation = true;
                    return true;

                default:
                    return false;
            }
        }

        public static bool CanUpgradeOrConfigureTessellation(
            BuildTarget buildTarget,
            bool hasSkinPress,
            bool wantTess,
            Shader sourceShader,
            Func<string, Shader> shaderResolver,
            out Shader targetShader,
            out bool alreadyTessellation)
        {
            targetShader = null;
            alreadyTessellation = false;
            if (!IsPcDesktopBuildTarget(buildTarget)) return false;
            if (!hasSkinPress || !wantTess || sourceShader == null) return false;
            if (!TryResolveTessellationTarget(sourceShader.name, out string mappedName, out alreadyTessellation))
                return false;

            targetShader = alreadyTessellation
                ? sourceShader
                : (shaderResolver != null ? shaderResolver(mappedName) : Shader.Find(mappedName));
            return targetShader != null
                && targetShader.isSupported
                && targetShader.name != "Hidden/InternalErrorShader";
        }

        public static bool GetMaterialTessEnabled(Material m)
        {
            return m != null && m.HasProperty(MacaronIndent.PropTessEnable) && m.GetFloat(MacaronIndent.PropTessEnable) > 0.5f;
        }

        public static float GetMaterialTessEnabledFloat(Material m)
        {
            return m != null && m.HasProperty(MacaronIndent.PropTessEnable) ? m.GetFloat(MacaronIndent.PropTessEnable) : 0f;
        }

        public static float GetMaterialTessMaxFactor(Material m)
        {
            if (m == null || !m.HasProperty(MacaronIndent.PropTessMaxFactor))
                return MacaronIndent.DefaultTessMaxFactor;
            float val = m.GetFloat(MacaronIndent.PropTessMaxFactor);
            return val <= 0f
                ? MacaronIndent.DefaultTessMaxFactor
                : Mathf.Clamp(val, MacaronIndent.MinTessMaxFactor, MacaronIndent.MaxTessMaxFactor);
        }

        public static float GetMaterialTessTargetEdge(Material m)
        {
            if (m == null || !m.HasProperty(MacaronIndent.PropTessTargetEdge))
                return MacaronIndent.DefaultTessTargetEdge;
            float val = m.GetFloat(MacaronIndent.PropTessTargetEdge);
            return val <= 0f
                ? MacaronIndent.DefaultTessTargetEdge
                : Mathf.Clamp(val, MacaronIndent.MinTessTargetEdge, MacaronIndent.MaxTessTargetEdge);
        }

        public static float GetMaterialTessMode(Material m)
        {
            return m != null && m.HasProperty(MacaronIndent.PropTessMode) ? m.GetFloat(MacaronIndent.PropTessMode) : 0f;
        }

        public static void ApplyTessellationToClone(
            Material copy,
            Shader targetShader,
            bool alreadyTessellation,
            bool forceTessEnable,
            bool overrideTessParams,
            float maxFactor,
            float targetEdge,
            int? explicitRenderQueue = null)
        {
            if (copy == null || targetShader == null) return;
            int rq = explicitRenderQueue ?? copy.renderQueue;
            if (!alreadyTessellation && copy.shader != targetShader)
            {
                copy.shader = targetShader;
            }
            copy.renderQueue = rq;

            if (!alreadyTessellation)
            {
                copy.SetFloat(MacaronIndent.PropTessMode, 1f);
                if (forceTessEnable) copy.SetFloat(MacaronIndent.PropTessEnable, 1f);
                copy.SetFloat(MacaronIndent.PropTessMaxFactor, maxFactor);
                copy.SetFloat(MacaronIndent.PropTessTargetEdge, targetEdge);
            }
            else
            {
                copy.SetFloat(MacaronIndent.PropTessMode, 0f);
                if (forceTessEnable) copy.SetFloat(MacaronIndent.PropTessEnable, 1f);
                if (overrideTessParams)
                {
                    copy.SetFloat(MacaronIndent.PropTessMaxFactor, maxFactor);
                    copy.SetFloat(MacaronIndent.PropTessTargetEdge, targetEdge);
                }
            }
        }

        public static void RestoreTessellationOnClone(
            Material copy,
            Shader origShader,
            int origRenderQueue,
            float origTessMode,
            float origTessEnable,
            float origTessMaxFactor,
            float origTessTargetEdge)
        {
            if (copy == null) return;
            if (origShader != null && copy.shader != origShader)
            {
                copy.shader = origShader;
            }
            copy.renderQueue = origRenderQueue;
            copy.SetFloat(MacaronIndent.PropTessMode, origTessMode);
            copy.SetFloat(MacaronIndent.PropTessEnable, origTessEnable);
            copy.SetFloat(MacaronIndent.PropTessMaxFactor, origTessMaxFactor);
            copy.SetFloat(MacaronIndent.PropTessTargetEdge, origTessTargetEdge);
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
