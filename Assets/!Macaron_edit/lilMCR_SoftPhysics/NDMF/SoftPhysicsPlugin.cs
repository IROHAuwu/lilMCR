using System;
using System.Collections.Generic;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.localization;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using liltoon_MCR;
using VRC.Dynamics;
using Object = UnityEngine.Object;

[assembly: ExportsPlugin(typeof(lilMCR.SoftPhysics.SoftPhysicsPlugin))]

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// Runs on the merged and fitted avatar (after Modular Avatar and Body Studio, so merged clothes and the MA Floor
    /// Adjuster height are final) and before Sheer Hair, Skin Press and Avatar Optimizer read the meshes.
    /// </summary>
    public sealed class SoftPhysicsPlugin : Plugin<SoftPhysicsPlugin>
    {
        public override string QualifiedName => "macaron.lilmcr-soft-physics";
        public override string DisplayName => "lilMCR Soft Physics";

        /// <summary>Tells the preview window what was built. The plan's transforms belong to the build copy.</summary>
        internal static event Action<SoftPlan, SoftRigResult> Built;

        const string KeySkipped = "macaron.lilmcr-soft-physics.skipped";
        const string KeyAnimated = "macaron.lilmcr-soft-physics.animated";
        const string KeyConverted = "macaron.lilmcr-soft-physics.converted";
        const string KeyReserved = "macaron.lilmcr-soft-physics.reserved";

        static readonly Localizer Messages = new Localizer("en-us", () => new List<(string, Func<string, string>)>
        {
            ("zh-hant", key => Message(key, 0)),
            ("en-us", key => Message(key, 1)),
            ("ja-jp", key => Message(key, 2)),
            ("ko-kr", key => Message(key, 3)),
        });

        static string Message(string key, int column)
        {
            if (key == KeySkipped) return SoftText.Column("Soft Physics 沒有套用，角色維持原樣：{0}", column);
            if (key == KeyAnimated) return SoftText.Column("「{0}」的 PhysBone 數值由動畫控制，播放該動畫時會蓋過 Soft Physics 的手感。", column);
            if (key == KeyConverted) return SoftText.Column("動畫控制器原本把參數「{0}」當成 Bool 或 Int 使用。PhysBone 的長度是 Float，所以在上傳的複本上換成 Float，相關的條件也換成相同意思的寫法。", column);
            if (key == KeyReserved) return SoftText.Column("參數「{0}」是 Soft Physics 使用的名稱，但角色的其他動畫圖層也用到它，兩邊會互相影響。請把角色原本的參數改名。", column);
            return null;
        }

        protected override void Configure()
        {
            InPhase(BuildPhase.Generating).BeforePlugin("nadena.dev.modular-avatar").Run("lilMCR Soft Physics: menu", SoftMenuBuilder.Create);
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("nadena.dev.modular-avatar.late-transform-stages")
                .AfterPlugin("macaron.lilmcr-body-studio")
                .BeforePlugin("macaron.lilmcr-hair")
                .BeforePlugin("liltoon_MCR.indent")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR Soft Physics: plan and materials", Prepare)
                .Then.Run("lilMCR Soft Physics", Execute);
        }

        internal static MacaronSoftPhysics Active(GameObject avatar)
        {
            return Array.Find(avatar.GetComponentsInChildren<MacaronSoftPhysics>(true), c => c.enabled && c.gameObject.activeInHierarchy);
        }

        sealed class State
        {
            public SoftPlan plan;
        }

        // Materials and the clips that swap them are edited before the next pass turns the controllers into virtual ones.
        static void Prepare(BuildContext ctx)
        {
            GameObject avatar = ctx.AvatarRootObject;
            MacaronSoftPhysics settings = Active(avatar);
            if (settings == null) return;
            SoftPlan plan = ctx.GetState<State>().plan = SoftPlan.Create(avatar, settings);
            if (!plan.Ok || !plan.skinPress) return;
            float scale = Mathf.Max(1e-4f, Mathf.Abs(avatar.transform.lossyScale.x));
            var request = new MacaronBreastPress
            {
                avatar = avatar,
                depth = plan.Deepest / scale,
                look = SoftDents.LookOf(plan, settings.look, scale),
                skin = plan.body,
                divide = settings.divide,
                press = (settings.wholeRange ? plan.designedPress : plan.press) / scale,      // the preview sets it while it runs
                save = o => ctx.AssetSaver.SaveAsset(o),
                isTemporary = o => ctx.IsTemporaryAsset(o),
            };
            request.slots.AddRange(plan.pressSlots);
            plan.press = MacaronIndentBridge.ApplyBreastPress(request) * scale;
            if (plan.press <= 0f && request.press > 0f) plan.designedPress = 0f;
        }

        static void Execute(BuildContext ctx)
        {
            GameObject avatar = ctx.AvatarRootObject;
            MacaronSoftPhysics[] all = avatar.GetComponentsInChildren<MacaronSoftPhysics>(true);
            if (all.Length == 0) return;
            MacaronSoftPhysics active = Active(avatar);
            if (active != null) Apply(ctx, avatar);
            foreach (MacaronSoftPhysics c in all) Strip(avatar, c);
            SoftMenuBuilder.Clean(ctx);
        }

        static void Apply(BuildContext ctx, GameObject avatar)
        {
            SoftPlan plan = ctx.GetState<State>().plan;
            if (!plan.Ok)
            {
                Built?.Invoke(plan, null);
                ErrorReport.ReportError(Messages, ErrorSeverity.NonFatal, KeySkipped, SoftText.Issue(plan));
                if (ctx.GetState<SoftMenuState>().motion != null) SoftMenuBuilder.Remove(ctx, SoftMenuBuilder.Motion, SoftMenuBuilder.Shape);
                return;
            }
            // Turning every animator controller into a virtual one and back takes up to a second on a large avatar. A pass that asks
            // NDMF for it makes every avatar pay, also those without Soft Physics.
            ctx.ActivateExtensionContext<VirtualControllerContext>();
            try
            {
                Apply(ctx, avatar, plan, ctx.ActivateExtensionContext<AnimatorServicesContext>());
            }
            finally
            {
                ctx.DeactivateExtensionContext<AnimatorServicesContext>();
                ctx.DeactivateExtensionContext<VirtualControllerContext>();
            }
        }

        static void Apply(BuildContext ctx, GameObject avatar, SoftPlan plan, AnimatorServicesContext services)
        {
            foreach (SoftSidePlan side in new[] { plan.left, plan.right })
                foreach (VRCPhysBoneBase pb in side.own)
                    if (Animated(services, pb, false)) ErrorReport.ReportError(Messages, ErrorSeverity.Information, KeyAnimated, pb.name);

            var own = new HashSet<Mesh>();      // meshes made here, free to edit again
            // The shapes come first: they need the untouched skin. The zones then share out the weights of the same meshes.
            Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets = AddShapes(ctx, plan, own);
            SoftRigResult rig = SoftRig.Apply(plan, c => Animated(services, c, true), c => Animated(services, c, false), c => Switched(services, c, avatar.transform), c => EnabledAnimated(services, c),
                name => IsRead(ctx, services, name));
            SplitWeights(ctx, plan, own);
            FitClothes(ctx, plan, own);
            var menu = ctx.GetState<SoftMenuState>();
            if (menu.shape != null && targets.Count == 0)
            {
                SoftMenuBuilder.Remove(ctx, SoftMenuBuilder.Shape);
                menu.shape = null;
            }
            if (menu.motion != null) SoftRig.Separate(plan, rig, c => Switched(services, c, avatar.transform));
            SoftFx.Build(services, rig, targets, menu.shape, menu.motion,
                (name, ours) => ErrorReport.ReportError(Messages, ErrorSeverity.NonFatal, ours ? KeyReserved : KeyConverted, name));
            Built?.Invoke(plan, rig);
            Debug.Log($"[lilMCR Soft Physics] {plan.quality}: PhysBones +{rig.physBonesAdded}, colliders +{rig.collidersAdded}, constraints +{rig.constraintsAdded}, contacts +{rig.contactsAdded}, "
                + $"shape strength {(plan.field != null ? plan.field.Limiter : 0f):P0}, zones {(plan.zoneSet != null ? plan.zoneSet.Left.angle : 0f):0.0} deg, swing below {Mathf.Max(plan.tuning.pitch, plan.tuning.yaw):0} deg");
        }

        // Whether an animator, the menu or an app outside of the game can use what a PhysBone with this parameter reports.
        static bool IsRead(BuildContext ctx, AnimatorServicesContext services, string parameter)
        {
            var names = new HashSet<string>(Array.ConvertAll(new[] { "_IsGrabbed", "_IsPosed", "_Angle", "_Stretch", "_Squish" }, end => parameter + end));
            foreach (VirtualAnimatorController c in services.ControllerContext.Controllers.Values)
                if (c != null)
                    foreach (string name in c.Parameters.Keys)
                        if (names.Contains(name)) return true;
            // VRCFury merges its controllers later. They are only references on its components now.
            foreach (MonoBehaviour b in ctx.AvatarRootObject.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (b == null || b.GetType().Namespace == null || !b.GetType().Namespace.StartsWith("VF.", StringComparison.Ordinal)) continue;
                using (var o = new SerializedObject(b))
                    for (SerializedProperty p = o.GetIterator(); p.Next(true);)
                        if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue is RuntimeAnimatorController r)
                        {
                            while (r is AnimatorOverrideController over) r = over.runtimeAnimatorController;
                            if (r is AnimatorController c && Array.Exists(c.parameters, x => names.Contains(x.name))) return true;
                        }
            }
            var d = ctx.AvatarRootObject.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            return d != null && d.expressionParameters != null && d.expressionParameters.parameters != null
                && Array.Exists(d.expressionParameters.parameters, p => p != null && names.Contains(p.name));
        }

        static bool EnabledAnimated(AnimatorServicesContext services, Component c)
        {
            string path = services.ObjectPathRemapper.GetVirtualPathForObject(c.transform);
            foreach (VirtualClip clip in services.AnimationIndex.GetClipsForObjectPath(path))
                foreach (EditorCurveBinding b in clip.GetFloatCurveBindings())
                    if (b.path == path && b.propertyName == "m_Enabled" && typeof(VRCPhysBoneBase).IsAssignableFrom(b.type)) return true;
            return false;
        }

        static bool Animated(AnimatorServicesContext services, Component c, bool enabledToo)
        {
            string path = services.ObjectPathRemapper.GetVirtualPathForObject(c.transform);
            foreach (VirtualClip clip in services.AnimationIndex.GetClipsForObjectPath(path))
                foreach (EditorCurveBinding b in clip.GetFloatCurveBindings())
                    if (b.path == path && typeof(VRCPhysBoneBase).IsAssignableFrom(b.type) && (enabledToo || b.propertyName != "m_Enabled")) return true;
            return false;
        }

        // True when an animation can switch the component or one of the objects above it on.
        static bool Switched(AnimatorServicesContext services, Component c, Transform avatar)
        {
            for (Transform t = c.transform; t != null && t != avatar; t = t.parent)
            {
                string path = services.ObjectPathRemapper.GetVirtualPathForObject(t);
                foreach (VirtualClip clip in services.AnimationIndex.GetClipsForObjectPath(path))
                    foreach (EditorCurveBinding b in clip.GetFloatCurveBindings())
                    {
                        if (b.path != path) continue;
                        if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive") return true;
                        if (t == c.transform && b.propertyName == "m_Enabled" && typeof(VRCPhysBoneBase).IsAssignableFrom(b.type)) return true;
                    }
            }
            return false;
        }

        static Dictionary<SoftShape, List<SkinnedMeshRenderer>> AddShapes(BuildContext ctx, SoftPlan plan, HashSet<Mesh> own)
        {
            var targets = new Dictionary<SoftShape, List<SkinnedMeshRenderer>>();
            if (plan.field == null) return targets;
            var shapes = new List<SoftShape>();
            for (int i = 0; i < SoftField.ShapeCount; i++)
            {
                var s = (SoftShape)i;
                bool gravity = s <= SoftShape.FlowUp || s == SoftShape.SlideBack;
                float amount = plan.range != null && (!gravity || plan.quality >= SoftQuality.High) ? plan.range.Value[s] : plan.field.Amount(s);
                if (amount > 0f) shapes.Add(s);
            }
            var added = new List<SoftShape>();
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in plan.skins)
            {
                SkinnedMeshRenderer r = e.Key;
                Mesh source = r.sharedMesh;
                Mesh mesh = SoftShapeBuilder.Build(r, e.Value, plan.frame, plan.field, shapes, added, plan.range);
                if (mesh == null) continue;
                Replace(ctx, r, source, mesh);
                own.Add(mesh);
                foreach (SoftShape s in added)
                {
                    if (!targets.TryGetValue(s, out List<SkinnedMeshRenderer> list)) targets[s] = list = new List<SkinnedMeshRenderer>();
                    list.Add(r);
                }
            }
            return targets;
        }

        static void SplitWeights(BuildContext ctx, SoftPlan plan, HashSet<Mesh> own)
        {
            if (plan.zoneSet == null || !plan.zoneSet.Ready) return;
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in plan.skins)
            {
                Mesh source = e.Key.sharedMesh;
                Mesh mesh = plan.zoneSet.Split(e.Key, e.Value, source, own.Contains(source));
                if (mesh == null || mesh == source) continue;
                Replace(ctx, e.Key, source, mesh);
                own.Add(mesh);
            }
        }

        // Last, so the clothes take over the zones of the skin as well.
        static void FitClothes(BuildContext ctx, SoftPlan plan, HashSet<Mesh> own)
        {
            SoftFollow skin = SoftFollow.Create(plan);
            if (skin == null) return;
            foreach (KeyValuePair<SkinnedMeshRenderer, SoftSkin> e in plan.skins)
            {
                Mesh source = e.Key.sharedMesh;
                Mesh mesh = skin.Fit(e.Key, e.Value, source, own.Contains(source));
                if (mesh != null && mesh != source) Replace(ctx, e.Key, source, mesh);
            }
        }

        static void Replace(BuildContext ctx, SkinnedMeshRenderer r, Mesh source, Mesh mesh)
        {
            ctx.AssetSaver.SaveAsset(mesh);
            ObjectRegistry.RegisterReplacedObject(source, mesh);
            r.sharedMesh = mesh;
        }

        static void Strip(GameObject avatar, MacaronSoftPhysics c)
        {
            GameObject go = c.gameObject;
            Object.DestroyImmediate(c);
            if (go != avatar && go.name != MacaronContainer.RootName && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 1)
                Object.DestroyImmediate(go);
        }
    }
}
