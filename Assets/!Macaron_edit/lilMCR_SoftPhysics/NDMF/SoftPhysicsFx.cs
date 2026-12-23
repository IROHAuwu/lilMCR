using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// One FX layer with one Direct blend tree. Every branch is a lookup from a contact or PhysBone value to shape keys,
    /// so nothing is synced: each client computes it from its own simulation.
    /// </summary>
    internal static class SoftFx
    {
        const string LayerName = "lilMCR Soft Physics";
        static readonly float[] Steps = { -1f, -0.9f, -0.75f, -0.5f, -0.25f, 0f, 0.25f, 0.5f, 0.75f, 1f };
        static readonly float[] Changes = { 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2.5f, 6f };

        public static void Build(AnimatorServicesContext services, SoftRigResult rig, Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets,
            string shapeParameter, string motionParameter)
        {
            bool motion = motionParameter != null && rig.switchable.Count > 0;
            if (targets.Count == 0 && !motion && rig.lying.Count == 0) return;
            VirtualAnimatorController fx = Controller(services);
            AddFloat(fx, SoftSensor.ParamOne, 1f);

            VirtualBlendTree root = Direct(LayerName);
            // With a menu, one weight scales every shape.
            VirtualBlendTree shapes = shapeParameter != null ? Direct("MCR_Soft Shapes") : root;
            VirtualClip rest = Clip(services, targets, "Rest", _ => 0f);

            if (rig.sensor)
            {
                AddFloat(fx, SoftSensor.ParamX, SoftSensor.Proximity(0f));
                AddFloat(fx, SoftSensor.ParamY, SoftSensor.Proximity(-1f));
                AddFloat(fx, SoftSensor.ParamZ, SoftSensor.Proximity(0f));
                Add(shapes, Axis(services, targets, SoftSensor.ParamX, SoftShape.FlowLeft, SoftShape.FlowRight, rest, null));
                Add(shapes, Axis(services, targets, SoftSensor.ParamY, null, SoftShape.FlowUp, rest, null));
                Add(shapes, Axis(services, targets, SoftSensor.ParamZ, SoftShape.FlowBack, SoftShape.FlowFront, rest, rig.lying, rig.sag, SoftShape.SlideBack));
            }
            Length(services, fx, shapes, targets, rig.leftParameter, SoftShape.SquashLeft, SoftShape.StretchLeft, rig.lengthUnit, rest);
            Length(services, fx, shapes, targets, rig.rightParameter, SoftShape.SquashRight, SoftShape.StretchRight, rig.lengthUnit, rest);
            if (shapes != root && shapes.Children.Count > 0)
            {
                AddFloat(fx, shapeParameter, 1f);
                Add(root, shapes, shapeParameter);
            }
            if (motion)
            {
                AddFloat(fx, motionParameter, 1f);
                VirtualBlendTree tree = Tree(motionParameter);
                tree.Children = ImmutableList.Create(Child(Enabled(services, rig.switchable, false), 0f), Child(Enabled(services, rig.switchable, true), 1f));
                Add(root, tree);
            }
            if (root.Children.Count == 0) return;

            VirtualLayer layer = fx.AddLayer(LayerPriority.Default, LayerName);
            layer.DefaultWeight = 1f;
            VirtualState state = layer.StateMachine.AddState("Soft", root);
            // A Direct tree adds its branches on top of the default value, which only works with Write Defaults on.
            state.WriteDefaultValues = true;
            layer.StateMachine.DefaultState = state;
        }

        static VirtualAnimatorController Controller(AnimatorServicesContext services)
        {
            object key = VRCAvatarDescriptor.AnimLayerType.FX;
            IDictionary<object, VirtualAnimatorController> all = services.ControllerContext.Controllers;
            if (all.TryGetValue(key, out VirtualAnimatorController fx) && fx != null) return fx;
            fx = VirtualAnimatorController.Create(services.ControllerContext.CloneContext, "FX");
            all[key] = fx;
            return fx;
        }

        static void AddFloat(VirtualAnimatorController fx, string name, float value)
        {
            if (fx.Parameters.TryGetValue(name, out AnimatorControllerParameter p) && p.type == AnimatorControllerParameterType.Float) return;
            fx.Parameters = fx.Parameters.SetItem(name, new AnimatorControllerParameter
            {
                name = name, type = AnimatorControllerParameterType.Float, defaultFloat = value,
            });
        }

        static void Add(VirtualBlendTree root, VirtualMotion motion, string weight = SoftSensor.ParamOne)
        {
            if (motion == null) return;
            root.Children = root.Children.Add(new VirtualBlendTree.VirtualChildMotion { Motion = motion, DirectBlendParameter = weight, TimeScale = 1f });
        }

        // Receiver value -> shape strength, and for the negative direction the weight of the given constraints. Zero means the sensor has no reading yet and gives the standing shape.
        // Sag is taken back from the squash shapes: flat on the back, only the shape for that pose counts.
        static VirtualMotion Axis(AnimatorServicesContext services, Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets,
            string parameter, SoftShape? negative, SoftShape positive, VirtualClip rest, List<VRCConstraintBase> lying, float sag = 0f, SoftShape? alsoNegative = null)
        {
            bool moves = lying != null && lying.Count > 0;
            if (!moves && !targets.ContainsKey(positive) && !Has(targets, negative) && !Has(targets, alsoNegative)) return null;
            VirtualBlendTree tree = Tree(parameter);
            float low = SoftSensor.Proximity(-1f);
            var children = new List<VirtualBlendTree.VirtualChildMotion> { Child(rest, 0f), Child(rest, 0.6f * low) };
            foreach (float u in Steps)
            {
                VirtualClip clip = Mathf.Approximately(u, 0f) || (u < 0f && negative == null) ? rest
                    : Clip(services, targets, parameter + u.ToString("+0.00;-0.00", System.Globalization.CultureInfo.InvariantCulture),
                        s => s == positive ? SoftField.Weight(u) : s == negative || s == alsoNegative ? SoftField.Weight(-u)
                            : s == SoftShape.SquashLeft || s == SoftShape.SquashRight ? -sag * SoftSwing.Lying(-u) : 0f);
                if (moves && u < 0f)
                    foreach (VRCConstraintBase c in lying)
                        clip.SetFloatCurve(services.ObjectPathRemapper.GetVirtualPathForObject(c.transform), c.GetType(), nameof(VRCConstraintBase.GlobalWeight),
                            AnimationCurve.Constant(0f, 1f / 60f, SoftField.Weight(-u)));
                children.Add(Child(clip, SoftSensor.Proximity(u)));
            }
            tree.Children = children.ToImmutableList();
            return tree;
        }

        static bool Has(Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets, SoftShape? shape) { return shape.HasValue && targets.ContainsKey(shape.Value); }

        static void Length(AnimatorServicesContext services, VirtualAnimatorController fx, VirtualBlendTree root,
            Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets, string parameter, SoftShape squash, SoftShape stretch, float unit, VirtualClip rest)
        {
            if (string.IsNullOrEmpty(parameter)) return;
            foreach ((string suffix, SoftShape shape) in new[] { ("_Squish", squash), ("_Stretch", stretch) })
            {
                if (!targets.ContainsKey(shape) || !(unit > 0f)) continue;
                AddFloat(fx, parameter + suffix, 0f);
                VirtualBlendTree tree = Tree(parameter + suffix);
                float full = shape == squash ? unit : unit / SoftSwing.MaxStretch;     // the PhysBone reports a share of its own limit
                var children = new List<VirtualBlendTree.VirtualChildMotion> { Child(rest, 0f) };
                foreach (float u in Changes)
                {
                    float at = Mathf.Min(1f, u * full);
                    children.Add(Child(Clip(services, targets, shape + u.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                        s => s == shape ? SoftSwing.Give(at / full) : 0f), at));
                    if (at >= 1f) break;
                }
                tree.Children = children.ToImmutableList();
                Add(root, tree);
            }
        }

        static VirtualBlendTree Direct(string name)
        {
            VirtualBlendTree tree = VirtualBlendTree.Create(name);
            tree.BlendType = BlendTreeType.Direct;
            tree.NormalizedBlendValues = false;
            return tree;
        }

        static VirtualClip Enabled(AnimatorServicesContext services, List<VRCPhysBoneBase> bones, bool on)
        {
            VirtualClip clip = VirtualClip.Create(on ? "MCR_Soft Motion On" : "MCR_Soft Motion Off");
            foreach (VRCPhysBoneBase pb in bones)
                clip.SetFloatCurve(services.ObjectPathRemapper.GetVirtualPathForObject(pb.transform), pb.GetType(), "m_Enabled",
                    AnimationCurve.Constant(0f, 1f / 60f, on ? 1f : 0f));
            return clip;
        }

        static VirtualBlendTree Tree(string parameter)
        {
            VirtualBlendTree tree = VirtualBlendTree.Create(parameter);
            tree.BlendType = BlendTreeType.Simple1D;
            tree.BlendParameter = parameter;
            tree.UseAutomaticThresholds = false;
            return tree;
        }

        static VirtualBlendTree.VirtualChildMotion Child(VirtualMotion motion, float threshold)
        {
            return new VirtualBlendTree.VirtualChildMotion { Motion = motion, Threshold = threshold, TimeScale = 1f };
        }

        // Only the shapes with a value are written: a Direct tree would otherwise count the zeros of its other branches.
        static VirtualClip Clip(AnimatorServicesContext services, Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets, string name, Func<SoftShape, float> value)
        {
            VirtualClip clip = VirtualClip.Create("MCR_Soft " + name);
            foreach (KeyValuePair<SoftShape, List<SkinnedMeshRenderer>> e in targets)
            {
                float v = value(e.Key);
                if (v == 0f) continue;
                foreach (SkinnedMeshRenderer r in e.Value)
                    clip.SetFloatCurve(services.ObjectPathRemapper.GetVirtualPathForObject(r.transform), typeof(SkinnedMeshRenderer),
                        "blendShape." + SoftField.Name(e.Key), AnimationCurve.Constant(0f, 1f / 60f, 100f * v));
            }
            return clip;
        }
    }
}
