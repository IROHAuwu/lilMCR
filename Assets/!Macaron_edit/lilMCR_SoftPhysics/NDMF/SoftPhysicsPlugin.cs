using System;
using System.Collections.Generic;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.localization;
using UnityEditor;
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

        const string KeySkipped = "macaron.lilmcr-soft-physics.skipped";
        const string KeyAnimated = "macaron.lilmcr-soft-physics.animated";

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
            return null;
        }

        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("nadena.dev.modular-avatar.late-transform-stages")
                .AfterPlugin("macaron.lilmcr-body-studio")
                .BeforePlugin("macaron.lilmcr-hair")
                .BeforePlugin("liltoon_MCR.indent")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .WithRequiredExtension(typeof(AnimatorServicesContext), s => s.Run("lilMCR Soft Physics", Execute));
        }

        static void Execute(BuildContext ctx)
        {
            GameObject avatar = ctx.AvatarRootObject;
            MacaronSoftPhysics[] all = avatar.GetComponentsInChildren<MacaronSoftPhysics>(true);
            if (all.Length == 0) return;
            MacaronSoftPhysics active = Array.Find(all, c => c.enabled && c.gameObject.activeInHierarchy);
            if (active != null) Apply(ctx, avatar, active);
            foreach (MacaronSoftPhysics c in all) Strip(avatar, c);
        }

        static void Apply(BuildContext ctx, GameObject avatar, MacaronSoftPhysics settings)
        {
            SoftPlan plan = SoftPlan.Create(avatar, settings);
            if (!plan.Ok)
            {
                ErrorReport.ReportError(Messages, ErrorSeverity.NonFatal, KeySkipped, SoftText.Issue(plan));
                return;
            }
            var services = ctx.Extension<AnimatorServicesContext>();
            foreach (SoftSidePlan side in new[] { plan.left, plan.right })
                foreach (VRCPhysBoneBase pb in side.own)
                    if (Animated(services, pb, false)) ErrorReport.ReportError(Messages, ErrorSeverity.Information, KeyAnimated, pb.name);

            // Read every mesh before the rig adds objects below the chest.
            Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets = AddShapes(ctx, avatar, settings, plan);
            SoftRigResult rig = SoftRig.Apply(plan, c => Animated(services, c, true), c => Switched(services, c, avatar.transform));
            SoftFx.Build(services, rig, targets);
            Debug.Log($"[lilMCR Soft Physics] {plan.quality}: PhysBones +{rig.physBonesAdded}, colliders +{rig.collidersAdded}, contacts +{rig.contactsAdded}, "
                + $"shape strength {(plan.field != null ? plan.field.Limiter : 0f):P0}, inward limit L {rig.leftInward:0.0} / R {rig.rightInward:0.0} deg");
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

        static Dictionary<SoftShape, List<SkinnedMeshRenderer>> AddShapes(BuildContext ctx, GameObject avatar, MacaronSoftPhysics settings, SoftPlan plan)
        {
            var targets = new Dictionary<SoftShape, List<SkinnedMeshRenderer>>();
            if (plan.field == null) return targets;
            var shapes = new List<SoftShape>();
            for (int i = 0; i < SoftField.ShapeCount; i++)
            {
                var s = (SoftShape)i;
                bool flow = s <= SoftShape.FlowUp;
                if (flow ? plan.quality >= SoftQuality.High && plan.tuning.flow > 0f : plan.tuning.squash > 0f) shapes.Add(s);
            }
            var added = new List<SoftShape>();
            foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (settings.excludedRenderers != null && settings.excludedRenderers.Contains(r)) continue;
                SoftSkin skin = SoftSkin.Read(r, plan.torso, plan.left.bones, plan.right.bones);
                if (skin == null) continue;
                Mesh source = r.sharedMesh;
                Mesh mesh = SoftShapeBuilder.Build(r, skin, plan.frame, plan.field, shapes, added);
                if (mesh == null) continue;
                ctx.AssetSaver.SaveAsset(mesh);
                ObjectRegistry.RegisterReplacedObject(source, mesh);
                r.sharedMesh = mesh;
                foreach (SoftShape s in added)
                {
                    if (!targets.TryGetValue(s, out List<SkinnedMeshRenderer> list)) targets[s] = list = new List<SkinnedMeshRenderer>();
                    list.Add(r);
                }
            }
            return targets;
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
