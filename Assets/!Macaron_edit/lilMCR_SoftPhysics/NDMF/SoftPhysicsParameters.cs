using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace lilMCR.SoftPhysics
{
    /// <summary>Animator parameters that may already be there with another type, and what the avatar syncs.</summary>
    internal static class SoftParameters
    {
        internal const string Reserved = "MCR_Soft/";

        [InitializeOnLoadMethod]
        static void Register() { SoftPhysicsInspector.SyncedBits = SyncedBits; }

        /// <summary>Synced bits of the avatar with everything Modular Avatar and other tools will add, -1 when that cannot be told.</summary>
        static int SyncedBits(GameObject avatar)
        {
            try
            {
                var seen = new HashSet<string>();
                int bits = 0;
                foreach (ProvidedParameter p in ParameterInfo.ForUI.GetParametersForObject(avatar))
                    if (p != null && p.Namespace == ParameterNamespace.Animator && p.WantSynced && !p.IsAnimatorOnly && p.ParameterType != null
                        && !string.IsNullOrEmpty(p.EffectiveName) && seen.Add(p.EffectiveName)) bits += p.BitUsage;
                return bits;
            }
            catch (Exception) { return -1; }        // another tool's parameters could not be read; only the hint is missing then
        }

        /// <summary>
        /// Makes the parameter a Float, which blend trees need. VRChat fills a Float from a synced Bool just as well, so the menu's
        /// Bool is no problem. Conditions of other layers that read it as Bool or Int are rewritten to mean the same.
        /// </summary>
        /// <param name="clash">Told about a parameter that the avatar's own layers use: its name, and true when the name is one of ours.</param>
        public static void Float(VirtualAnimatorController fx, string name, float value, Action<string, bool> clash)
        {
            bool ours = name.StartsWith(Reserved, StringComparison.Ordinal);
            bool there = fx.Parameters.TryGetValue(name, out AnimatorControllerParameter p);
            bool isFloat = there && p.type == AnimatorControllerParameterType.Float;
            // The PhysBone's own Float is what we want to read.
            if (isFloat && (!ours || p.defaultFloat == value)) return;
            if (there && Uses(fx, name))
            {
                if (!isFloat) Convert(fx, name);
                clash?.Invoke(name, ours);
            }
            if (there && !ours) value = p.type == AnimatorControllerParameterType.Int ? p.defaultInt : p.defaultBool ? 1f : 0f;
            fx.Parameters = fx.Parameters.SetItem(name, new AnimatorControllerParameter { name = name, type = AnimatorControllerParameterType.Float, defaultFloat = value });
        }

        static bool Uses(VirtualAnimatorController fx, string name)
        {
            bool found = false;
            Visit(fx, m =>
            {
                bool Read(VirtualTransitionBase t) { return t.Conditions.Exists(c => c.parameter == name); }
                found = found || m.AnyStateTransitions.Exists(Read) || m.EntryTransitions.Exists(Read);
                foreach (ImmutableList<VirtualTransition> list in m.StateMachineTransitions.Values) found = found || list.Exists(Read);
                foreach (VirtualStateMachine.VirtualChildState s in m.States)
                    found = found || s.State.Transitions.Exists(Read) || s.State.SpeedParameter == name || s.State.TimeParameter == name
                        || s.State.CycleOffsetParameter == name || s.State.MirrorParameter == name || Reads(s.State.Motion, name);
            });
            return found;
        }

        static bool Reads(VirtualMotion motion, string name)
        {
            if (!(motion is VirtualBlendTree tree)) return false;
            if (tree.BlendParameter == name && tree.BlendType != BlendTreeType.Direct) return true;
            if (tree.BlendParameterY == name && tree.BlendType != BlendTreeType.Direct && tree.BlendType != BlendTreeType.Simple1D) return true;
            foreach (VirtualBlendTree.VirtualChildMotion c in tree.Children)
                if ((tree.BlendType == BlendTreeType.Direct && c.DirectBlendParameter == name) || Reads(c.Motion, name)) return true;
            return false;
        }

        static void Visit(VirtualAnimatorController fx, Action<VirtualStateMachine> each)
        {
            var seen = new HashSet<VirtualStateMachine>();
            void Down(VirtualStateMachine m)
            {
                if (m == null || !seen.Add(m)) return;
                each(m);
                foreach (VirtualStateMachine.VirtualChildStateMachine c in m.StateMachines) Down(c.StateMachine);
            }
            foreach (VirtualLayer layer in fx.Layers) Down(layer.StateMachine);
        }

        static void Convert(VirtualAnimatorController fx, string name)
        {
            Visit(fx, m =>
            {
                m.AnyStateTransitions = Convert(m.AnyStateTransitions, name, Twin);
                m.EntryTransitions = Convert(m.EntryTransitions, name, Twin);
                foreach (KeyValuePair<VirtualStateMachine, ImmutableList<VirtualTransition>> e in m.StateMachineTransitions)
                    m.StateMachineTransitions = m.StateMachineTransitions.SetItem(e.Key, Convert(e.Value, name, Twin));
                foreach (VirtualStateMachine.VirtualChildState s in m.States) s.State.Transitions = Convert(s.State.Transitions, name, Twin);
            });
        }

        // "Not equal" is one of two things for a Float, so such a transition is there twice.
        static ImmutableList<T> Convert<T>(ImmutableList<T> list, string name, Func<T, T> twin) where T : VirtualTransitionBase
        {
            if (!list.Exists(t => t.Conditions.Exists(c => c.parameter == name))) return list;
            var made = new List<T>();
            foreach (T t in list)
            {
                List<List<AnimatorCondition>> ways = Ways(t.Conditions, name);
                for (int i = 0; i < ways.Count; i++)
                {
                    T one = i == 0 ? t : twin(t);
                    if (i > 0 || t.Conditions.Exists(c => c.parameter == name)) one.Conditions = ways[i].ToImmutableList();
                    made.Add(one);
                }
            }
            return made.ToImmutableList();
        }

        internal static List<List<AnimatorCondition>> Ways(IEnumerable<AnimatorCondition> conditions, string name)
        {
            var ways = new List<List<AnimatorCondition>> { new List<AnimatorCondition>() };
            foreach (AnimatorCondition c in conditions)
            {
                AnimatorCondition Of(AnimatorConditionMode mode, float threshold) { return new AnimatorCondition { parameter = c.parameter, mode = mode, threshold = threshold }; }
                AnimatorCondition above = c, below = c;
                bool both = false, either = false;
                if (c.parameter == name)
                    switch (c.mode)
                    {
                        case AnimatorConditionMode.If: above = Of(AnimatorConditionMode.Greater, 0.5f); break;
                        case AnimatorConditionMode.IfNot: above = Of(AnimatorConditionMode.Less, 0.5f); break;
                        case AnimatorConditionMode.Greater: above = Of(AnimatorConditionMode.Greater, c.threshold + 0.5f); break;
                        case AnimatorConditionMode.Less: above = Of(AnimatorConditionMode.Less, c.threshold - 0.5f); break;
                        case AnimatorConditionMode.Equals:
                            above = Of(AnimatorConditionMode.Greater, c.threshold - 0.5f);
                            below = Of(AnimatorConditionMode.Less, c.threshold + 0.5f);
                            both = true;
                            break;
                        case AnimatorConditionMode.NotEqual:
                            above = Of(AnimatorConditionMode.Greater, c.threshold + 0.5f);
                            below = Of(AnimatorConditionMode.Less, c.threshold - 0.5f);
                            either = true;
                            break;
                    }
                int before = ways.Count;
                for (int i = 0; i < before; i++)
                {
                    if (either) ways.Add(new List<AnimatorCondition>(ways[i]) { below });
                    ways[i].Add(above);
                    if (both) ways[i].Add(below);
                }
            }
            return ways;
        }

        static VirtualStateTransition Twin(VirtualStateTransition t)
        {
            VirtualStateTransition n = VirtualStateTransition.Create();
            n.CanTransitionToSelf = t.CanTransitionToSelf;
            n.Duration = t.Duration;
            n.ExitTime = t.ExitTime;
            n.HasFixedDuration = t.HasFixedDuration;
            n.InterruptionSource = t.InterruptionSource;
            n.Offset = t.Offset;
            n.OrderedInterruption = t.OrderedInterruption;
            return Same(n, t);
        }

        static VirtualTransition Twin(VirtualTransition t) { return Same(VirtualTransition.Create(), t); }

        static T Same<T>(T n, T t) where T : VirtualTransitionBase
        {
            n.Name = t.Name;
            n.Mute = t.Mute;
            n.Solo = t.Solo;
            if (t.IsExit) n.SetExitDestination();
            else if (t.DestinationState != null) n.SetDestination(t.DestinationState);
            else if (t.DestinationStateMachine != null) n.SetDestination(t.DestinationStateMachine);
            return n;
        }
    }
}
