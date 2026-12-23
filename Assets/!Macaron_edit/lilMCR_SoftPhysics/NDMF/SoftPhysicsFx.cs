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
        static readonly float[] Leans = { -1f, -0.97f, -0.93f, -0.87f, -0.75f, -0.5f, 0f };

        public static void Build(AnimatorServicesContext services, SoftRigResult rig, Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets,
            string shapeParameter, string motionParameter, Action<string, bool> clash)
        {
            void AddFloat(VirtualAnimatorController c, string name, float value) { SoftParameters.Float(c, name, value, clash); }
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
                Add(shapes, Axis(services, targets, SoftSensor.ParamZ, SoftShape.FlowBack, SoftShape.FlowFront, rest, rig.lying, SoftShape.SlideBack));
            }
            Length(services, AddFloat, fx, shapes, targets, rig.leftParameter, SoftShape.SquashLeft, SoftShape.StretchLeft, rig, rest);
            Length(services, AddFloat, fx, shapes, targets, rig.rightParameter, SoftShape.SquashRight, SoftShape.StretchRight, rig, rest);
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

        static void Add(VirtualBlendTree root, VirtualMotion motion, string weight = SoftSensor.ParamOne)
        {
            if (motion == null) return;
            root.Children = root.Children.Add(new VirtualBlendTree.VirtualChildMotion { Motion = motion, DirectBlendParameter = weight, TimeScale = 1f });
        }

        // Receiver value -> shape strength, and for the negative direction the weight of the given constraints. Zero means the sensor has no reading yet and gives the standing shape.
        static VirtualMotion Axis(AnimatorServicesContext services, Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets,
            string parameter, SoftShape? negative, SoftShape positive, VirtualClip rest, List<VRCConstraintBase> lying, SoftShape? alsoNegative = null)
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
                        s => s == positive ? SoftField.Weight(u) : s == negative || s == alsoNegative ? SoftField.Weight(-u) : 0f);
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

        static void Length(AnimatorServicesContext services, Action<VirtualAnimatorController, string, float> addFloat, VirtualAnimatorController fx, VirtualBlendTree root,
            Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets, string parameter, SoftShape squash, SoftShape stretch, SoftRigResult rig, VirtualClip rest)
        {
            if (string.IsNullOrEmpty(parameter) || !(rig.lengthUnit > 0f)) return;
            if (targets.ContainsKey(squash))
            {
                addFloat(fx, parameter + "_Squish", 0f);
                VirtualBlendTree Standing(float sag) { return Change(services, targets, parameter + "_Squish", squash, rig.lengthUnit, sag, rest); }
                VirtualBlendTree tree = Standing(0f);
                if (rig.sensor && rig.sag > 0f)
                {
                    // Flat on the back gravity pushes the weight in. The shape for that pose already shows it, so only what goes
                    // beyond it is a squash. It is left out here and not taken away by a branch of its own: with the motion
                    // switched off, or the breast pulled up by a hand, that would leave less than nothing.
                    VirtualBlendTree lean = Tree(SoftSensor.ParamZ);
                    float low = SoftSensor.Proximity(-1f);
                    var children = new List<VirtualBlendTree.VirtualChildMotion> { Child(tree, 0f), Child(tree, 0.6f * low) };
                    foreach (float u in Leans)
                        children.Add(Child(u < 0f ? Standing(rig.sag * SoftSwing.Lying(-u)) : tree, SoftSensor.Proximity(u)));
                    lean.Children = children.ToImmutableList();
                    tree = lean;
                }
                Add(root, tree);
            }
            if (targets.ContainsKey(stretch))
            {
                addFloat(fx, parameter + "_Stretch", 0f);
                // The PhysBone reports a share of its own limit.
                Add(root, Change(services, targets, parameter + "_Stretch", stretch, rig.lengthUnit / SoftSwing.MaxStretch, 0f, rest));
            }
        }

        // Length change -> shape strength, less what is left out.
        static VirtualBlendTree Change(AnimatorServicesContext services, Dictionary<SoftShape, List<SkinnedMeshRenderer>> targets,
            string parameter, SoftShape shape, float full, float without, VirtualClip rest)
        {
            VirtualBlendTree tree = Tree(parameter);
            var children = new List<VirtualBlendTree.VirtualChildMotion> { Child(rest, 0f) };
            float from = SoftSwing.Taken(without);
            if (from > 0f && from * full < 1f) children.Add(Child(rest, from * full));
            foreach (float u in Changes)
            {
                if (u <= from) continue;
                float at = Mathf.Min(1f, u * full);
                if (at <= from * full) break;
                children.Add(Child(Clip(services, targets, shape + u.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + (without > 0f ? without.ToString("-0.00", System.Globalization.CultureInfo.InvariantCulture) : ""),
                    s => s == shape ? Mathf.Max(0f, SoftSwing.Give(at / full) - without) : 0f), at));
                if (at >= 1f) break;
            }
            tree.Children = children.ToImmutableList();
            return tree;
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
