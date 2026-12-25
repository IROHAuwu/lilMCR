using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using liltoon_MCR;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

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
            if (EyeCapMaBridge.IsAvailable)
            {
                separate |= extraPasses;
            }
            else
            {
                if (extraPasses)
                {
                    Debug.LogWarning("[lilMCR Eye AO Guard] " + EyeCapText.T("臉部有額外的材質欄位，又沒有 Modular Avatar，無法加入蓋子。"), c);
                    return;
                }
                if (separate) Debug.LogWarning("[lilMCR Eye AO Guard] " + EyeCapText.T("沒有 Modular Avatar，無法同步表情，改用臉部子網格輸出。"), c);
                separate = false;
            }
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
                var mats = face.sharedMaterials.ToList();
                var combined = EyeCapBuilder.CombineWithFace(origFaceMesh, result.cap, mats.Count);
                ctx.AssetSaver.SaveAsset(combined);
                MacaronBuildMaterialMap.RegisterObjectReplacement(ctx.AvatarRootObject, origFaceMesh, combined);
                while (mats.Count < origFaceMesh.subMeshCount) mats.Add(mat);
                mats.Add(mat);
                face.sharedMesh = combined;
                face.sharedMaterials = mats.ToArray();
                result.Destroy();
                return;
            }
            ctx.AssetSaver.SaveAsset(result.cap);
            var lid = new GameObject(LidObjectName);
            lid.transform.SetParent(face.transform, false);
            lid.transform.localPosition = Vector3.zero;
            lid.transform.localRotation = Quaternion.identity;
            lid.transform.localScale = Vector3.one;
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
            smr.enabled = face.enabled;
            var faceMesh = face.sharedMesh;
            for (int i = 0; i < result.cap.blendShapeCount; i++)
            {
                int fi = faceMesh.GetBlendShapeIndex(result.cap.GetBlendShapeName(i));
                if (fi >= 0) smr.SetBlendShapeWeight(i, face.GetBlendShapeWeight(fi));
            }

            // Shape keys follow the face through Modular Avatar (its FX / MMD-free animations included).
            EyeCapMaBridge.AttachBlendshapeSync(lid, face.gameObject, result.shapeNames);

            // Mirror any face Renderer m_Enabled animation curves onto the lid so hiding the face
            // renderer without deactivating its GameObject also hides the depth-writing Eye AO Cap.
            MirrorFaceRendererEnabledCurves(ctx, ctx.AvatarRootObject, face, lid);

            if (c.menuToggle && EyeCapMaBridge.CreateMenuToggle(ctx.AvatarRootObject, lid, EyeCapText.T("眼白 AO 防止"), MenuParameter, c.defaultOn))
            {
                // Base state off; the toggle turns the lid on (default value = defaultOn).
                lid.SetActive(false);
            }
        }

        static void MirrorFaceRendererEnabledCurves(BuildContext ctx, GameObject avatar, SkinnedMeshRenderer face, GameObject lid)
        {
            if (ctx == null || avatar == null || face == null || lid == null) return;

            var session = new MacaronBuildClipUtility.BuildClipSession(
                avatar,
                o => ctx.IsTemporaryAsset(o),
                o => ctx.AssetSaver.SaveAsset(o));
            bool anyMirrored = false;
            var processed = new HashSet<(AnimationClip, Transform)>();

            foreach (MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                AnimationClip rawClip = scoped.Clip;
                Transform pathRoot = scoped.PathRoot != null ? scoped.PathRoot : avatar.transform;
                if (rawClip == null || pathRoot == null || !processed.Add((rawClip, pathRoot))) continue;
                if (!face.transform.IsChildOf(pathRoot) && face.transform != pathRoot) continue;
                string facePath = AnimationUtility.CalculateTransformPath(face.transform, pathRoot);
                string lidPath = AnimationUtility.CalculateTransformPath(lid.transform, pathRoot);
                if (string.IsNullOrEmpty(lidPath)) continue;

                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(rawClip);
                if (bindings == null || bindings.Length == 0) continue;
                AnimationClip writable = null;
                for (int i = 0; i < bindings.Length; i++)
                {
                    EditorCurveBinding b = bindings[i];
                    if (b.path != facePath || b.propertyName != "m_Enabled") continue;
                    if (!typeof(Renderer).IsAssignableFrom(b.type)) continue;
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(rawClip, b);
                    if (curve == null || curve.length == 0) continue;
                    if (writable == null) writable = session.GetWritableClip(rawClip, pathRoot);
                    if (writable == null) break;
                    var lidBinding = EditorCurveBinding.FloatCurve(lidPath, typeof(SkinnedMeshRenderer), "m_Enabled");
                    AnimationUtility.SetEditorCurve(writable, lidBinding, new AnimationCurve(curve.keys));
                    anyMirrored = true;
                }
            }

            if (anyMirrored) session.CommitRebindings();
        }

        // Reflection bridge avoids a hard asmdef dependency on Modular Avatar when only NDMF is installed.
        private static class EyeCapMaBridge
        {
            private const string MANamespace = "nadena.dev.modular_avatar.core.";
            private const BindingFlags MemberFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private static readonly Dictionary<string, Type> s_types = new Dictionary<string, Type>();

            public static bool IsAvailable =>
                MAType("ModularAvatarBlendshapeSync") != null
                && MAType("BlendshapeBinding") != null
                && MAType("AvatarObjectReference") != null;

            public static void AttachBlendshapeSync(GameObject lid, GameObject faceGo, List<string> shapeNames)
            {
                Type tSync = MAType("ModularAvatarBlendshapeSync");
                Type tBinding = MAType("BlendshapeBinding");
                Type tRef = MAType("AvatarObjectReference");
                if (tSync == null || tBinding == null || tRef == null) return;

                Component sync = lid.AddComponent(tSync);
                IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tBinding));
                if (shapeNames != null)
                {
                    foreach (string name in shapeNames)
                    {
                        object binding = Activator.CreateInstance(tBinding);
                        SetMember(binding, "ReferenceMesh", CreateObjectRef(tRef, faceGo));
                        SetMember(binding, "Blendshape", name);
                        SetMember(binding, "LocalBlendshape", name);
                        list.Add(binding);
                    }
                }
                SetMember(sync, "Bindings", list);
            }

            public static bool CreateMenuToggle(GameObject avatarRoot, GameObject lid, string label, string parameterName, bool defaultOn)
            {
                Type tItem = MAType("ModularAvatarMenuItem");
                Type tInstaller = MAType("ModularAvatarMenuInstaller");
                Type tToggle = MAType("ModularAvatarObjectToggle");
                Type tToggled = MAType("ToggledObject");
                Type tRef = MAType("AvatarObjectReference");
                if (tItem == null || tInstaller == null || tToggle == null || tToggled == null || tRef == null) return false;
                if (FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu+Control") == null) return false;

                // MA shows the menu item's object name when no label is set.
                var menu = new GameObject(label);
                Transform mcrRoot = MacaronContainer.FindRoot(avatarRoot);
                Component rootMenuItem = mcrRoot != null && mcrRoot.gameObject.activeInHierarchy
                    ? mcrRoot.GetComponent(tItem)
                    : null;
                bool nestUnderMcrRoot = false;
                if (rootMenuItem is Behaviour rootBeh && rootBeh.enabled)
                {
                    object rootCtrl = GetMember(rootMenuItem, "Control");
                    object rootCtrlType = rootCtrl != null ? GetMember(rootCtrl, "type") : null;
                    object rootMenuSource = GetMember(rootMenuItem, "MenuSource");
                    nestUnderMcrRoot = rootCtrlType != null && rootCtrlType.ToString() == "SubMenu"
                        && rootMenuSource != null && rootMenuSource.ToString() == "Children";
                }
                if (nestUnderMcrRoot)
                {
                    menu.transform.SetParent(mcrRoot, false);
                }
                else
                {
                    menu.transform.SetParent(avatarRoot.transform, false);
                    menu.AddComponent(tInstaller);
                }

                Component item = menu.AddComponent(tItem);
                object ctrl = CreateVrcMenuControl(label, "Toggle", parameterName, 1f);
                if (ctrl != null) SetMember(item, "Control", ctrl);
                SetMember(item, "isSynced", true);
                SetMember(item, "isSaved", true);
                SetMember(item, "isDefault", defaultOn);
                // Two faces share the parameter: with automatic values MA would give each toggle a value of its own.
                SetMember(item, "automaticValue", false);
                SetMember(item, "label", label);

                Component toggle = menu.AddComponent(tToggle);
                IList objs = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tToggled));
                object entry = Activator.CreateInstance(tToggled);
                SetMember(entry, "Object", CreateObjectRef(tRef, lid));
                SetMember(entry, "Active", true);
                objs.Add(entry);
                SetMember(toggle, "Objects", objs);
                return true;
            }

            private static object CreateObjectRef(Type tRef, GameObject go)
            {
                ConstructorInfo ctor = tRef.GetConstructor(new[] { typeof(GameObject) });
                if (ctor != null) return ctor.Invoke(new object[] { go });
                object obj = Activator.CreateInstance(tRef);
                MethodInfo set = tRef.GetMethod("Set", new[] { typeof(GameObject) });
                if (set != null) set.Invoke(obj, new object[] { go });
                return obj;
            }

            private static object CreateVrcMenuControl(string name, string controlTypeName, string paramName, float value)
            {
                Type ctrlType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu+Control");
                if (ctrlType == null) return null;

                object ctrl = Activator.CreateInstance(ctrlType);
                SetMember(ctrl, "name", name);
                SetEnum(ctrl, "type", controlTypeName);
                // A fixed ASCII name: an automatic parameter would be named after the label, which follows the lilMCR
                // language, so switching the language would rename the parameter and drop the saved state.
                SetMember(ctrl, "value", value);

                Type paramType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu+Control+Parameter");
                if (paramType != null)
                {
                    object paramObj = Activator.CreateInstance(paramType);
                    SetMember(paramObj, "name", paramName ?? "");
                    SetMember(ctrl, "parameter", paramObj);
                    SetMember(ctrl, "subParameters", Array.CreateInstance(paramType, 0));
                }

                Type labelType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu+Control+Label");
                if (labelType != null)
                    SetMember(ctrl, "labels", Array.CreateInstance(labelType, 0));

                return ctrl;
            }

            private static Type MAType(string shortName) => FindType(MANamespace + shortName);

            private static Type FindType(string fullName)
            {
                if (s_types.TryGetValue(fullName, out Type cached)) return cached;
                Type found = null;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { found = asm.GetType(fullName, false); }
                    catch { found = null; }
                    if (found != null) break;
                }
                s_types[fullName] = found;
                return found;
            }

            private static object GetMember(object target, string name)
            {
                if (target == null) return null;
                Type t = target.GetType();
                FieldInfo f = t.GetField(name, MemberFlags);
                if (f != null) return f.GetValue(target);
                PropertyInfo p = t.GetProperty(name, MemberFlags);
                return p != null && p.CanRead ? p.GetValue(target, null) : null;
            }

            private static void SetMember(object target, string name, object value)
            {
                if (target == null) return;
                Type t = target.GetType();
                FieldInfo f = t.GetField(name, MemberFlags);
                if (f != null) { f.SetValue(target, value); return; }
                PropertyInfo p = t.GetProperty(name, MemberFlags);
                if (p != null && p.CanWrite) p.SetValue(target, value, null);
            }

            private static void SetEnum(object target, string name, string enumValueName)
            {
                if (target == null) return;
                Type t = target.GetType();
                FieldInfo f = t.GetField(name, MemberFlags);
                PropertyInfo p = f == null ? t.GetProperty(name, MemberFlags) : null;
                Type et = f != null ? f.FieldType : (p != null ? p.PropertyType : null);
                if (et == null || !et.IsEnum) return;
                SetMember(target, name, Enum.Parse(et, enumValueName));
            }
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
#if LILMCR_NDMF_GROUP_EQUALITY
                groups.Add(RenderGroup.For(face).WithData(c, (a, b) => a == b));
#else
                groups.Add(RenderGroup.For(face).WithData(c));
#endif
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
                    combined = EyeCapBuilder.CombineWithFace(srcMesh, result.cap, proxySmr.sharedMaterials.Length);
                    combined.hideFlags = HideFlags.HideAndDontSave;
                    mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                    int sub = combined.subMeshCount;
                    var mats = proxySmr.sharedMaterials;
                    if (mats.Length <= sub - 1)
                    {
                        proxySmr.sharedMesh = combined;
                        var list = new List<Material>(mats);
                        while (list.Count < sub - 1) list.Add(mat);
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
            if (smr.sharedMesh != mesh)
            {
                int sub = mesh.subMeshCount;
                var mats = smr.sharedMaterials;
                // Other preview nodes may change the proxy after this node is constructed.
                // Preserve the current mesh and extra passes when a combined lid is unsafe.
                if (mats.Length > sub - 1) return;
                smr.sharedMesh = mesh;
                var list = new List<Material>(mats);
                while (list.Count < sub - 1) list.Add(mat);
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
