using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using liltoon_MCR;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
#if LILMCR_MA
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.ScriptableObjects;
#endif

[assembly: ExportsPlugin(typeof(lilMCR.EyeAOCap.EyeCapPlugin))]

namespace lilMCR.EyeAOCap
{
    public sealed class EyeCapPlugin : Plugin<EyeCapPlugin>
    {
        public override string QualifiedName => "macaron.lilmcr-eye-ao-guard";
        public override string DisplayName => "lilMCR Eye AO Guard";

        public const string LidObjectName = "lilMCR_EyeAOGuard_Lid";
        public const string MenuParameter = "Macaron/EyeAOGuard";

        protected override void Configure()
        {
            // Before Modular Avatar: the Blendshape Sync / Menu Item / Object Toggle added here are processed by MA.
            InPhase(BuildPhase.Transforming)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Eye AO Guard (eye lid in the depth texture)", ctx => Apply(ctx))
                .PreviewingWith(new EyeCapPreviewFilter());
        }

        static void Apply(BuildContext ctx)
        {
            var avatar = ctx.AvatarRootObject;
            var done = new HashSet<SkinnedMeshRenderer>();      // one lid per face: a second component on it is skipped
            foreach (var c in avatar.GetComponentsInChildren<MacaronEyeAOCap>(true))
            {
                try
                {
                    if (c.enabled && c.gameObject.activeInHierarchy && c.sourceRenderer != null)
                    {
                        if (done.Add(c.sourceRenderer)) Process(ctx, c);
                        else Debug.LogWarning("[lilMCR Eye AO Guard] " + EyeCapText.F("{0} 已經有另一個 Eye AO Guard，這個不會套用。", c.sourceRenderer.name), c);
                    }
                }
                catch (Exception e) { Debug.LogError("[lilMCR Eye AO Guard] " + e, c); }
                var go = c.gameObject;
                Object.DestroyImmediate(c);
                if (go != avatar && go.name != MacaronContainer.RootName && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 1)
                    Object.DestroyImmediate(go);
            }
        }

        static void Process(BuildContext ctx, MacaronEyeAOCap c)
        {
            var face = c.sourceRenderer;
            bool separate = c.outputMode == MacaronEyeAOCap.OutputMode.SeparateRenderer;
            bool extraPasses = face.sharedMesh != null && face.sharedMaterials.Length > face.sharedMesh.subMeshCount;
            // Extra materials redraw the last face submesh. Never send those passes to the lid.
#if LILMCR_MA
            separate |= extraPasses;
#else
            if (extraPasses)
            {
                Debug.LogWarning("[lilMCR Eye AO Guard] " + EyeCapText.T("臉部有額外的材質欄位，又沒有 Modular Avatar，無法加入蓋子。"), c);
                return;
            }
            if (separate) Debug.LogWarning("[lilMCR Eye AO Guard] " + EyeCapText.T("沒有 Modular Avatar，無法同步表情，改用臉部子網格輸出。"), c);
            separate = false;
#endif
            var shader = Shader.Find(EyeCapInspector.ShaderName);
            if (shader == null) { Debug.LogError("[lilMCR Eye AO Guard] " + EyeCapText.T("找不到眼白 AO 防止的 Shader，請重新匯入套件。"), c); return; }
            var anim = ctx.AvatarRootObject.GetComponent<Animator>();
            Transform l = null, r = null, h = null;
            if (anim != null && anim.isHuman)
            {
                l = anim.GetBoneTransform(HumanBodyBones.LeftEye);
                r = anim.GetBoneTransform(HumanBodyBones.RightEye);
                h = anim.GetBoneTransform(HumanBodyBones.Head);
            }
            var analysis = EyeCapBuilder.Analyze(face, c, l, r, h);
            var result = EyeCapBuilder.Build(face, c, analysis);
            foreach (var w in result.warnings) Debug.LogWarning("[lilMCR Eye AO Guard] " + w, c);
            if (result.cap == null) return;

            var mat = new Material(shader) { name = "lilMCR_EyeAOGuard" };
            ctx.AssetSaver.SaveAsset(mat);


            if (!separate)
            {
                var origFaceMesh = face.sharedMesh;
                var combined = EyeCapBuilder.CombineWithFace(origFaceMesh, result.cap);
                ctx.AssetSaver.SaveAsset(combined);
                MacaronBuildMaterialMap.RegisterObjectReplacement(ctx.AvatarRootObject, origFaceMesh, combined);
                var mats = face.sharedMaterials.ToList();
                while (mats.Count < origFaceMesh.subMeshCount) mats.Add(mats.Count > 0 ? mats[mats.Count - 1] : null);
                mats.Add(mat);
                face.sharedMesh = combined;
                face.sharedMaterials = mats.ToArray();
                result.Destroy();
                return;
            }
#if LILMCR_MA
            ctx.AssetSaver.SaveAsset(result.cap);
            var lid = new GameObject(LidObjectName);
            lid.transform.SetParent(face.transform.parent, false);
            lid.transform.localPosition = face.transform.localPosition;
            lid.transform.localRotation = face.transform.localRotation;
            lid.transform.localScale = face.transform.localScale;
            var smr = lid.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = result.cap;
            smr.bones = face.bones;
            smr.rootBone = face.rootBone;
            smr.localBounds = face.localBounds;
            smr.quality = face.quality;
            smr.updateWhenOffscreen = face.updateWhenOffscreen;
            smr.sharedMaterial = mat;
            smr.shadowCastingMode = ShadowCastingMode.Off;
            smr.receiveShadows = false;
            smr.lightProbeUsage = LightProbeUsage.Off;
            smr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            smr.skinnedMotionVectors = false;
            smr.allowOcclusionWhenDynamic = face.allowOcclusionWhenDynamic;
            var faceMesh = face.sharedMesh;
            for (int i = 0; i < result.cap.blendShapeCount; i++)
            {
                int fi = faceMesh.GetBlendShapeIndex(result.cap.GetBlendShapeName(i));
                if (fi >= 0) smr.SetBlendShapeWeight(i, face.GetBlendShapeWeight(fi));
            }

            // Shape keys follow the face through Modular Avatar (its FX / MMD-free animations included).
            var sync = lid.AddComponent<ModularAvatarBlendshapeSync>();
            sync.Bindings = new List<BlendshapeBinding>();
            foreach (var name in result.shapeNames)
                sync.Bindings.Add(new BlendshapeBinding { ReferenceMesh = new AvatarObjectReference(face.gameObject), Blendshape = name, LocalBlendshape = name });

            if (c.menuToggle)
            {
                // Base state off; the toggle turns the lid on (default value = defaultOn).
                lid.SetActive(false);
                // MA shows the menu item's object name when no label is set.
                var menu = new GameObject(EyeCapText.T("眼白 AO 防止"));
                Transform mcrRoot = MacaronContainer.FindRoot(ctx.AvatarRootObject);
                ModularAvatarMenuItem rootMenuItem = mcrRoot != null && mcrRoot.gameObject.activeInHierarchy
                    ? mcrRoot.GetComponent<ModularAvatarMenuItem>()
                    : null;
                bool nestUnderMcrRoot = rootMenuItem != null
                    && rootMenuItem.enabled
                    && rootMenuItem.Control != null
                    && rootMenuItem.Control.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                    && rootMenuItem.MenuSource == SubmenuSource.Children;
                if (nestUnderMcrRoot)
                {
                    menu.transform.SetParent(mcrRoot, false);
                }
                else
                {
                    menu.transform.SetParent(ctx.AvatarRootObject.transform, false);
                    menu.AddComponent<ModularAvatarMenuInstaller>();
                }
                var item = menu.AddComponent<ModularAvatarMenuItem>();
                item.Control = new VRCExpressionsMenu.Control
                {
                    name = EyeCapText.T("眼白 AO 防止"),
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    // A fixed ASCII name: an automatic parameter would be named after the label, which follows the lilMCR
                    // language, so switching the language would rename the parameter and drop the saved state.
                    parameter = new VRCExpressionsMenu.Control.Parameter { name = MenuParameter },
                    value = 1,
                    subParameters = new VRCExpressionsMenu.Control.Parameter[0],
                    labels = new VRCExpressionsMenu.Control.Label[0],
                };
                item.isSynced = true;
                item.isSaved = true;
                item.isDefault = c.defaultOn;
                item.automaticValue = true;
                item.label = EyeCapText.T("眼白 AO 防止");
                var toggle = menu.AddComponent<ModularAvatarObjectToggle>();
                toggle.Objects = new List<ToggledObject> { new ToggledObject { Object = new AvatarObjectReference(lid), Active = true } };
            }
#endif
        }
    }

    /// <summary>NDMF preview: the face shows the lid as an extra depth-only sub mesh (visible to Scene / Game view AO).</summary>
    internal sealed class EyeCapPreviewFilter : IRenderFilter
    {
        internal static readonly TogglablePreviewNode Toggle =
            TogglablePreviewNode.Create(() => "lilMCR Eye AO Guard", "macaron.lilmcr-eye-ao-guard/PreviewOnDemand", false);   // off: building the lid is heavy, the Inspector turns it on

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes() { yield return Toggle; }
        public bool IsEnabled(ComputeContext context) { return context.Observe(Toggle.IsEnabled); }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            var taken = new HashSet<Renderer>();
            foreach (var c in context.GetComponentsByType<MacaronEyeAOCap>())
            {
                if (c == null || !context.ActiveAndEnabled(c)) continue;
                var face = context.Observe(c, x => x.sourceRenderer, (a, b) => a == b);
                if (face == null || !taken.Add(face)) continue;
                groups.Add(RenderGroup.For(face).WithData(c, (a, b) => a == b));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var c = group.GetData<MacaronEyeAOCap>();
            context.Observe(c, x => Snapshot(x), (a, b) => a == b);
            Mesh combined = null; Material mat = null;
            foreach (var (original, proxy) in proxyPairs)
            {
                var face = original as SkinnedMeshRenderer;
                var proxySmr = proxy as SkinnedMeshRenderer;
                if (face == null || proxySmr == null || proxySmr.sharedMesh == null) continue;
                var shader = Shader.Find(EyeCapInspector.ShaderName);
                if (shader == null) break;
                Mesh srcMesh = proxySmr.sharedMesh;
                if (srcMesh.name.EndsWith("_MCR_BodyStudioPreview", System.StringComparison.Ordinal) && face.sharedMesh != null)
                {
                    srcMesh = face.sharedMesh;
                    proxySmr.sharedMesh = srcMesh;
                }
                // Keep exact vertex count match here (do not loosen to IsPrefixVertexCompatible):
                // if an upstream preview filter already appended a lid or extra vertices, we must not double-append.
                if (face.sharedMesh == null || srcMesh.vertexCount != face.sharedMesh.vertexCount) break;
                // This preview filter can only combine meshes, not add a separate Renderer.
                if (proxySmr.sharedMaterials.Length > srcMesh.subMeshCount) break;
                EyeCapInspector.EyeBones(c, out var l, out var r, out var h);
                var analysis = EyeCapBuilder.Analyze(face, c, l, r, h);
                if (EyeCapBuilder.UsesLidPatch(analysis, c) && analysis.blinkShape >= 0)
                {
                    if (srcMesh != face.sharedMesh)
                    {
                        string blinkName = face.sharedMesh.GetBlendShapeName(analysis.blinkShape);
                        int proxyBlink = srcMesh.GetBlendShapeIndex(blinkName);
                        if (proxyBlink < 0) break;
                        analysis.blinkShape = proxyBlink;
                    }
                    else if (analysis.blinkShape >= srcMesh.blendShapeCount)
                    {
                        break;
                    }
                }
                analysis.mesh = srcMesh;
                var result = EyeCapBuilder.Build(face, c, analysis);
                try
                {
                    if (result.cap == null) break;
                    combined = EyeCapBuilder.CombineWithFace(srcMesh, result.cap);
                    combined.hideFlags = HideFlags.HideAndDontSave;
                    mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                    int sub = combined.subMeshCount;
                    var mats = proxySmr.sharedMaterials;
                    if (mats.Length <= sub - 1)
                    {
                        proxySmr.sharedMesh = combined;
                        var list = new List<Material>(mats);
                        while (list.Count < sub - 1) list.Add(list.Count > 0 ? list[list.Count - 1] : null);
                        list.Add(mat);
                        proxySmr.sharedMaterials = list.ToArray();
                    }
                    break;
                }
                catch
                {
                    if (combined != null) { Object.DestroyImmediate(combined); combined = null; }
                    if (mat != null) { Object.DestroyImmediate(mat); mat = null; }
                    throw;
                }
                finally
                {
                    result.Destroy();
                }
            }
            return Task.FromResult<IRenderFilterNode>(new EyeCapPreviewNode(combined, mat));
        }

        static string Snapshot(MacaronEyeAOCap c)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(c.sourceRenderer ? c.sourceRenderer.GetInstanceID() : 0).Append('|').Append((int)c.rimMode).Append('|').Append(c.blinkShapeName)
              .Append('|').Append(c.inset.ToString("R")).Append('|').Append(c.domeHeight.ToString("R")).Append('|').Append(c.weldEpsilon.ToString("R"));
            if (c.manualHoles != null) foreach (var i in c.manualHoles) sb.Append(',').Append(i);
            return sb.ToString();
        }
    }

    internal sealed class EyeCapPreviewNode : IRenderFilterNode
    {
        readonly Mesh mesh;
        readonly Material mat;
        public EyeCapPreviewNode(Mesh mesh, Material mat) { this.mesh = mesh; this.mat = mat; }
        public RenderAspects WhatChanged => RenderAspects.Mesh | RenderAspects.Material;

        public Task<IRenderFilterNode> Refresh(IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context, RenderAspects updatedAspects)
        {
            return Task.FromResult<IRenderFilterNode>(null);
        }

        public void OnFrame(Renderer original, Renderer proxy)
        {
            var smr = proxy as SkinnedMeshRenderer;
            if (mesh == null || mat == null || smr == null) return;
            int sub = mesh.subMeshCount;
            var mats = smr.sharedMaterials;
            if (smr.sharedMesh != mesh)
            {
                // Other preview nodes may change the proxy after this node is constructed.
                // Preserve the current mesh and extra passes when a combined lid is unsafe.
                if (mats.Length > sub - 1) return;
                smr.sharedMesh = mesh;
                var list = new List<Material>(mats);
                while (list.Count < sub - 1) list.Add(list.Count > 0 ? list[list.Count - 1] : null);
                list.Add(mat);
                smr.sharedMaterials = list.ToArray();
            }
        }

        public void OnFrameGroup() { }

        public void Dispose()
        {
            if (mesh != null) Object.DestroyImmediate(mesh);
            if (mat != null) Object.DestroyImmediate(mat);
        }
    }
}
