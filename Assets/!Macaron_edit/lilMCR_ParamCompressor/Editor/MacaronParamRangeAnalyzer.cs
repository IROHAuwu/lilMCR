using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRC.SDKBase;

namespace liltoon_MCR
{
    /// <summary>
    /// Soundness-first static range analyzer and native variable bit width planner for VRChat SDK 3.10.6+.
    /// Shared by both NDMF build passes (MacaronParamCompressorPass) and Editor previews (MacaronParamEstimate).
    ///
    /// Core guarantees:
    ///  - Phase A-0 (100% lossless Unsigned Int) runs first and stops immediately if total cost &lt;= 256 (0 Float edits).
    ///  - Phase A-1 (safe [0, 1] Float -&gt; Unsigned 7-bit) &amp; Phase A-2 (progressive 1-bit step-down) enforce exact
    ///    dual-rounding quantization parity (protecting 0.5f &gt; 0.5 transitions), BlendTree 1D spacing, stepped
    ///    Motion Time key spacing, and AnimationClip-driven Float precision floors, stopping as soon as &lt;= 256.
    ///  - AAO EntryExitToBlendTree compatibility via Pre-AAO Transforming snapshot + Post-AAO __AAO_tmp_ / Int-&gt;Float
    ///    recognition so AAO-optimized Ints (including MacaronMenuCycle) are shrunk reliably at both Estimate and Build.
    ///  - Never writes to useCustomLerpDuration or customLerpDuration.
    /// </summary>
    internal static class MacaronParamRangeAnalyzer
    {
        public struct FloatConditionInfo
        {
            public bool IsGreater;
            public float Threshold;

            public bool Evaluate(float v)
            {
                return IsGreater ? v > Threshold : v < Threshold;
            }
        }

        public sealed class ParamSpec
        {
            public string Name;
            public VRCExpressionParameters.ValueType ValueType;
            public int OriginalBitWidth;
            public int RawBitWidth;
            public bool OriginalSigned;
            public float DefaultValue;
            public bool HasCustomLerp;
            public int DuplicateCount = 1;
        }

        public sealed class ParamObservation
        {
            public bool HasStaticWriter;
            public bool HasContinuousRadialWriter;
            public bool HasDynamicWriter;
            public bool HasNegativeEvidence;
            public bool HasOverOneFloatEvidence;
            public bool HasNonIntegerIntEvidence;
            public bool HasOutOfByteIntEvidence;
            public bool HasTypeConflict;
            public bool HasPuppetIntBinding;
            public bool HasSpeedOrCycleOffsetBinding;
            public bool HasAnimClipCurveWriter;
            public bool HasAutoValueMenuItem;
            public int ObservedIntMax;
            public readonly List<float> StaticFloatWrites = new List<float>();
            public readonly List<FloatConditionInfo> FloatConditions = new List<FloatConditionInfo>();
            public readonly List<float> BlendTree1DThresholds = new List<float>();
            public readonly List<float> SteppedMotionTimeKeys = new List<float>();

            public void MergeFrom(ParamObservation other)
            {
                if(other == null) return;
                HasStaticWriter |= other.HasStaticWriter;
                HasContinuousRadialWriter |= other.HasContinuousRadialWriter;
                HasDynamicWriter |= other.HasDynamicWriter;
                HasNegativeEvidence |= other.HasNegativeEvidence;
                HasOverOneFloatEvidence |= other.HasOverOneFloatEvidence;
                HasNonIntegerIntEvidence |= other.HasNonIntegerIntEvidence;
                HasOutOfByteIntEvidence |= other.HasOutOfByteIntEvidence;
                HasTypeConflict |= other.HasTypeConflict;
                HasPuppetIntBinding |= other.HasPuppetIntBinding;
                HasSpeedOrCycleOffsetBinding |= other.HasSpeedOrCycleOffsetBinding;
                HasAnimClipCurveWriter |= other.HasAnimClipCurveWriter;
                HasAutoValueMenuItem |= other.HasAutoValueMenuItem;
                if(other.ObservedIntMax > ObservedIntMax) ObservedIntMax = other.ObservedIntMax;
                for(int i = 0; i < other.StaticFloatWrites.Count; i++) AddUniqueFloat(StaticFloatWrites, other.StaticFloatWrites[i]);
                for(int i = 0; i < other.FloatConditions.Count; i++) FloatConditions.Add(other.FloatConditions[i]);
                for(int i = 0; i < other.BlendTree1DThresholds.Count; i++) AddUniqueFloat(BlendTree1DThresholds, other.BlendTree1DThresholds[i]);
                for(int i = 0; i < other.SteppedMotionTimeKeys.Count; i++) AddUniqueFloat(SteppedMotionTimeKeys, other.SteppedMotionTimeKeys[i]);
            }

            public static void AddUniqueFloat(List<float> list, float v)
            {
                if(!IsFinite(v)) return;
                for(int i = 0; i < list.Count; i++)
                {
                    if(Math.Abs(list[i] - v) <= 1e-6f) return;
                }
                list.Add(v);
            }
        }

        public sealed class ParamDecision
        {
            public string Name;
            public VRCExpressionParameters.ValueType ValueType;
            public int OriginalBitWidth;
            public int TargetBitWidth;
            public bool OriginalSigned;
            public bool TargetSigned;
            public int DuplicateCount = 1;
            public bool Optimized;
            public bool Skipped;
            public string Reason;

        }

        public sealed class NativePlan
        {
            public int AfterNativeBits;
            public int OptimizedIntCount;
            public int OptimizedFloatCount;
            public readonly List<ParamDecision> Decisions = new List<ParamDecision>();
            public readonly Dictionary<string, ParamDecision> DecisionByName = new Dictionary<string, ParamDecision>(StringComparer.Ordinal);
        }

        public sealed class NativePlanOptions
        {
            public int Limit = 256;
            public int MinBitWidth = 2;
            public int MaxBitWidth = 8;
            public bool OptimizeFloatBitWidth = true;
            public int MinFloatBitWidth = 6;
            public bool ExcludeInts;
            public bool ExcludeFloats;
        }

        public sealed class PreAaoSnapshot
        {
            public readonly Dictionary<string, AnimatorControllerParameterType> AnimatorTypes =
                new Dictionary<string, AnimatorControllerParameterType>(StringComparer.Ordinal);
            public readonly Dictionary<string, ParamObservation> Observations =
                new Dictionary<string, ParamObservation>(StringComparer.Ordinal);
        }

        // Exact ContactReceiver.AdvancedParameter suffixes (verified from VRC.Dynamics.dll)
        private static readonly string[] ContactAdvancedSuffixes =
        {
            "_SenderType",
            "_SenderLocalPositionX", "_SenderLocalPositionY", "_SenderLocalPositionZ",
            "_SenderLossyScaleX", "_SenderLossyScaleY", "_SenderLossyScaleZ",
            "_SenderVelocityX", "_SenderVelocityY", "_SenderVelocityZ", "_SenderVelocityMagnitude",
            "_PointSeparation",
            "_ProximitySpeed"
        };

        // Exact VRCPhysBoneBase parameter suffixes (verified from VRC.Dynamics.dll)
        private static readonly string[] PhysBoneSuffixes =
        {
            "_IsGrabbed", "_IsPosed", "_Angle", "_Stretch", "_Squish"
        };

        private static readonly string[] TrackASkipPrefixes =
        {
            "OSC/", "VRCOSC/", "VF/", "VF_", "FT/", "v2/", "FT/v2/", "lilMCR/ParamSync/"
        };

        private static readonly string[] ThirdPartyCompressorLayerMarkers =
        {
            "ParamCompressor", "ParameterCompressor", "CompressedParams", "d4rk", "UnlimitedParam"
        };

        private static readonly string[] ThirdPartyCompressorParamPrefixes =
        {
            "d4rk/", "ParamCompressor/", "ParameterCompressor/", "Oktnet/Sync/"
        };

        // lilMCR's own 0..1 Radial Float parameters are authored as lossless 7-bit Unsigned by default
        // (MacaronLightAdjuster.cs). When total avatar bits still exceed 256, ParamCompressor may step
        // these specific default 7-bit Unsigned parameters down to options.MinFloatBitWidth (default 6b),
        // while still protecting any other manual bitWidth (or user-overridden non-7b / Signed values).
        private static readonly HashSet<string> LilMcrDefault7BitUnsignedFloats = new HashSet<string>(StringComparer.Ordinal)
        {
            "Macaron/Brightness",
            "Macaron/FixedBrightness",
            "Macaron/LightColorInfluence",
            "Macaron/ColorTemperature",
            "Macaron/Saturation",
            "Macaron/LightFix",
            "Macaron/LightYaw",
            "Macaron/LightPitch",
            "Macaron/ShadowFix",
            "Macaron/ShadowYaw",
            "Macaron/ShadowPitch",
            "Macaron/WorldShadowStrength",
            "Macaron/WorldShadowSoftness",
            "Macaron/WorldShadowYawV2",
            "Macaron/WorldShadowPitchV2",
        };

        //------------------------------------------------------------------------------------------
        // Pure Math & Quantization Safety (Zero Unity Runtime dependency for offline verification)

        public static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>Exact integer bit-width required for unsigned integers 0..maxVal (no floating-point log2).</summary>
        public static int ComputeIntMinBits(int maxVal, int minBitWidth = 2, int maxBitWidth = 8)
        {
            if(minBitWidth < 2) minBitWidth = 2;
            if(maxBitWidth < minBitWidth) maxBitWidth = minBitWidth;
            if(maxVal <= 0) return minBitWidth;
            int bits = minBitWidth;
            while(bits < maxBitWidth && ((1 << bits) - 1) < maxVal) bits++;
            return bits;
        }

        /// <summary>VRChat SDK 3.10.6+ Float quantization interval count is (2^b - 2).</summary>
        public static double FloatStepSize(int bits, bool signed)
        {
            if(bits < 2) bits = 2;
            int intervals = (1 << bits) - 2;
            double range = signed ? 2.0 : 1.0;
            return range / intervals;
        }

        public static float QuantizeFloat(float val, int bits, bool signed, MidpointRounding rounding)
        {
            if(bits < 2) bits = 2;
            double min = signed ? -1.0 : 0.0;
            double clamped = val < min ? min : (val > 1.0 ? 1.0 : val);
            int stepsPerUnit = ((1 << (bits - 1)) - 1) * (signed ? 1 : 2);
            return (float)(Math.Round(clamped * stepsPerUnit, rounding) / stepsPerUnit);
        }

        /// <summary>
        /// Verifies that changing a Float parameter from (origBits, origSigned) to (targetBits, targetSigned)
        /// preserves every Animator transition condition under BOTH Banker's and Half-Away-From-Zero rounding,
        /// protects exact threshold parity (e.g. 0.5f with Greater 0.5), and preserves BlendTree 1D and stepped
        /// Motion Time keyframe separation.
        /// </summary>
        public static bool IsFloatTargetSafe(ParamObservation obs, int origBits, bool origSigned, int targetBits, bool targetSigned)
        {
            if(obs == null) return false;
            if(!targetSigned && (obs.HasNegativeEvidence || obs.HasSpeedOrCycleOffsetBinding)) return false;
            if(obs.HasOverOneFloatEvidence) return false;
            // Continuous radial/puppet sliders can take arbitrary values near an Animator condition
            // threshold or stepped Motion Time keyframe (e.g. 0.5025 vs 0.501). Changing bit width or
            // quantization parity (127 -> 126) shifts the decision boundary and can flip the result.
            if(obs.HasContinuousRadialWriter && (obs.FloatConditions.Count > 0 || obs.SteppedMotionTimeKeys.Count > 0)) return false;

            double delta = FloatStepSize(targetBits, targetSigned);
            const double eps = 1e-4;

            // 1. Transition conditions vs static writes (exact boundary parity + dual rounding + margin)
            for(int ci = 0; ci < obs.FloatConditions.Count; ci++)
            {
                FloatConditionInfo cond = obs.FloatConditions[ci];
                for(int wi = 0; wi < obs.StaticFloatWrites.Count; wi++)
                {
                    float v = obs.StaticFloatWrites[wi];
                    double dist = Math.Abs((double)v - (double)cond.Threshold);
                    // Exact equality on a strict > / < threshold: changing quantization grid parity can flip it!
                    if(dist <= eps) return false;
                    if(dist <= delta * 0.5 + eps) return false;

                    bool rawRes = cond.Evaluate(v);
                    bool origEven = cond.Evaluate(QuantizeFloat(v, origBits, origSigned, MidpointRounding.ToEven));
                    bool origAway = cond.Evaluate(QuantizeFloat(v, origBits, origSigned, MidpointRounding.AwayFromZero));
                    bool newEven = cond.Evaluate(QuantizeFloat(v, targetBits, targetSigned, MidpointRounding.ToEven));
                    bool newAway = cond.Evaluate(QuantizeFloat(v, targetBits, targetSigned, MidpointRounding.AwayFromZero));
                    if(newEven != rawRes || newAway != rawRes || newEven != origEven || newAway != origAway) return false;
                }
            }

            // Distinct transition thresholds, dense BlendTrees, and stepped time keys
            // all use the same exact distance test.
            double unsafeLimit = 2.0 * delta + eps;
            if (HasUnsafeGap(obs.FloatConditions, c => c.Threshold, eps, unsafeLimit)) return false;
            if (HasUnsafeGap(obs.BlendTree1DThresholds, v => v, eps, unsafeLimit)) return false;
            if (HasUnsafeGap(obs.SteppedMotionTimeKeys, v => v, eps, unsafeLimit)) return false;
            return true;
        }

        private static bool HasUnsafeGap<T>(List<T> values, Func<T, float> read, double eps, double upper)
        {
            // For small sets the original pair scan avoids allocations. Preserve the original
            // comparison semantics if a caller ever supplies a non-finite upper bound.
            if (values.Count <= 32 || double.IsNaN(upper) || double.IsInfinity(upper))
            {
                for (int i = 0; i < values.Count; i++)
                    for (int j = i + 1; j < values.Count; j++)
                    {
                        double gap = Math.Abs((double)read(values[i]) - read(values[j]));
                        if (gap > eps && gap <= upper) return true;
                    }
                return false;
            }

            // With a finite upper bound, a pair containing NaN or infinity never passes.
            var sorted = new double[values.Count];
            int count = 0;
            foreach (T item in values)
            {
                float value = read(item);
                if (!float.IsNaN(value) && !float.IsInfinity(value)) sorted[count++] = value;
            }
            Array.Sort(sorted, 0, count);
            int next = 1;
            for (int i = 0; i < count; i++)
            {
                next = Math.Max(next, i + 1);
                while (next < count && sorted[next] - sorted[i] <= eps) next++;
                if (next < count && sorted[next] - sorted[i] <= upper) return true;
            }
            return false;
        }

        public static bool HasTrackASkipPrefix(string name)
        {
            if(string.IsNullOrEmpty(name)) return true;
            for(int i = 0; i < TrackASkipPrefixes.Length; i++)
            {
                if(name.StartsWith(TrackASkipPrefixes[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Pure planner: executes Phase A-0 (100% lossless Int -&gt; stop if &lt;= limit), then Phase A-1 (safe [0, 1] Float
        /// -&gt; Unsigned 7-bit, stop as soon as &lt;= limit), then Phase A-2 (progressive 1-bit step-down, stop as soon as &lt;= limit).
        /// </summary>
        public static NativePlan PlanNativeOptimization(
            int totalOriginalBits,
            IList<ParamSpec> specs,
            Dictionary<string, ParamObservation> observations,
            HashSet<string> hardSkipNames,
            HashSet<string> hardSkipPrefixes,
            NativePlanOptions options,
            Func<string, VRCExpressionParameters.ValueType, bool> isUserExcluded)
        {
            var plan = new NativePlan
            {
                AfterNativeBits = totalOriginalBits
            };
            if(specs == null || specs.Count == 0 || options == null) return plan;

            int limit = options.Limit;
            int minBit = Math.Max(2, options.MinBitWidth);
            int maxBit = Math.Max(minBit, options.MaxBitWidth);
            int userMinFloat = Math.Max(4, Math.Min(8, options.MinFloatBitWidth <= 0 ? 6 : options.MinFloatBitWidth));
            int signedFloatFloor = Math.Max(minBit, Math.Min(8, Math.Max(userMinFloat + 1, 6)));

            int currentCost = totalOriginalBits;

            var floatCandidates = new List<FloatCandidate>();

            // Build initial decisions & run Phase A-0 (100% lossless Unsigned Int reduction)
            for(int i = 0; i < specs.Count; i++)
            {
                ParamSpec spec = specs[i];
                if(spec == null || string.IsNullOrEmpty(spec.Name)) continue;

                var dec = new ParamDecision
                {
                    Name = spec.Name,
                    ValueType = spec.ValueType,
                    OriginalBitWidth = spec.OriginalBitWidth,
                    TargetBitWidth = spec.OriginalBitWidth,
                    OriginalSigned = spec.OriginalSigned,
                    TargetSigned = spec.OriginalSigned,
                    DuplicateCount = Math.Max(1, spec.DuplicateCount)
                };
                plan.Decisions.Add(dec);
                plan.DecisionByName[spec.Name] = dec;

                if(spec.ValueType == VRCExpressionParameters.ValueType.Bool)
                {
                    dec.Skipped = true;
                    dec.Reason = "Bool (1 bit)";
                    continue;
                }

                // Shared redlines
                if(isUserExcluded != null && isUserExcluded(spec.Name, spec.ValueType))
                {
                    dec.Skipped = true;
                    dec.Reason = "Excluded / Built-in / VRCFT / FaceEmo";
                    continue;
                }
                if(HasTrackASkipPrefix(spec.Name))
                {
                    dec.Skipped = true;
                    dec.Reason = "OSC / VRCFury / System prefix";
                    continue;
                }
                if(IsInHardSkip(spec.Name, hardSkipNames, hardSkipPrefixes))
                {
                    dec.Skipped = true;
                    dec.Reason = "Avatar Dynamics / Native FaceTracking";
                    continue;
                }
                if(spec.HasCustomLerp)
                {
                    dec.Skipped = true;
                    dec.Reason = "Custom Lerp Duration";
                    continue;
                }

                ParamObservation obs;
                if(observations == null || !observations.TryGetValue(spec.Name, out obs) || obs == null)
                {
                    dec.Skipped = true;
                    dec.Reason = "No static writer (possible OSC / external)";
                    continue;
                }
                if(!obs.HasStaticWriter)
                {
                    dec.Skipped = true;
                    dec.Reason = "No static writer (possible OSC / external)";
                    continue;
                }
                if(obs.HasDynamicWriter)
                {
                    dec.Skipped = true;
                    dec.Reason = "Dynamic driver (Add / Random / Copy)";
                    continue;
                }
                if(obs.HasTypeConflict)
                {
                    dec.Skipped = true;
                    dec.Reason = "Animator type conflict";
                    continue;
                }

                if(spec.ValueType == VRCExpressionParameters.ValueType.Int)
                {
                    if(options.ExcludeInts)
                    {
                        dec.Skipped = true;
                        dec.Reason = "Excluded Int";
                        continue;
                    }
                    if(spec.OriginalBitWidth > 8)
                    {
                        dec.Skipped = true;
                        dec.Reason = "Custom wide bitWidth (> 8)";
                        continue;
                    }
                    if(spec.OriginalSigned || obs.HasNegativeEvidence)
                    {
                        dec.Skipped = true;
                        dec.Reason = "Signed / negative Int";
                        continue;
                    }
                    if(obs.HasPuppetIntBinding)
                    {
                        dec.Skipped = true;
                        dec.Reason = "Puppet subParameter Int";
                        continue;
                    }
                    if(obs.HasAutoValueMenuItem)
                    {
                        dec.Skipped = true;
                        dec.Reason = "MA automaticValue Int";
                        continue;
                    }
                    if(obs.HasNonIntegerIntEvidence || obs.HasOutOfByteIntEvidence || obs.ObservedIntMax > 255)
                    {
                        dec.Skipped = true;
                        dec.Reason = "Non-integer or > 255 Int";
                        continue;
                    }
                    int targetBits = ComputeIntMinBits(obs.ObservedIntMax, minBit, Math.Min(8, maxBit));
                    if(targetBits < spec.OriginalBitWidth)
                    {
                        int saved = (spec.OriginalBitWidth - targetBits) * dec.DuplicateCount;
                        dec.TargetBitWidth = targetBits;
                        dec.Optimized = true;
                        dec.Reason = "Int [0.." + obs.ObservedIntMax + "] " + spec.OriginalBitWidth + "->" + targetBits + "b";
                        currentCost -= saved;
                        plan.OptimizedIntCount++;
                    }
                    else
                    {
                        dec.Skipped = true;
                        dec.Reason = "Already minimal Int [0.." + obs.ObservedIntMax + "]";
                    }
                }
                else if(spec.ValueType == VRCExpressionParameters.ValueType.Float)
                {
                    if(options.ExcludeFloats || !options.OptimizeFloatBitWidth)
                    {
                        dec.Skipped = true;
                        dec.Reason = "Float optimization disabled";
                        continue;
                    }
                    // Protect BOTH user-shrunk (< 8) and future user-widened (> 8) custom bitWidth Floats,
                    // except lilMCR's own default lossless 7-bit Unsigned [0..1] sliders (which may still step down to minFloatBitWidth when > 256).
                    bool isLilMcrDefault7b = spec.RawBitWidth == 7
                        && spec.OriginalBitWidth == 7
                        && !spec.OriginalSigned
                        && LilMcrDefault7BitUnsignedFloats.Contains(spec.Name);
                    if(!isLilMcrDefault7b
                        && (spec.RawBitWidth != VrcParamApi.DefaultNumericBitWidth || spec.OriginalBitWidth != VrcParamApi.DefaultNumericBitWidth))
                    {
                        dec.Skipped = true;
                        dec.Reason = "Manual Float bitWidth (" + spec.OriginalBitWidth + "b)";
                        continue;
                    }
                    if(obs.HasOverOneFloatEvidence)
                    {
                        dec.Skipped = true;
                        dec.Reason = "Float > 1.0 observed";
                        continue;
                    }
                    floatCandidates.Add(new FloatCandidate { Spec = spec, Obs = obs, Decision = dec });
                }
            }

            // Phase A-0 stop: lossless Int reduction alone already fits <= 256 -> DO NOT touch any Float!
            if(currentCost <= limit)
            {
                for(int i = 0; i < floatCandidates.Count; i++)
                {
                    floatCandidates[i].Decision.Skipped = true;
                    floatCandidates[i].Decision.Reason = "Within budget after lossless Int reduction";
                }
                plan.AfterNativeBits = currentCost;
                return plan;
            }

            // Phase A-1: Near-lossless [0, 1] Float -> Unsigned 7-bit (stop as soon as <= limit; respect userMinFloat == 8)
            if(userMinFloat <= 7)
            {
                var a1Candidates = new List<FloatCandidate>();
                for(int i = 0; i < floatCandidates.Count; i++)
                {
                    FloatCandidate fc = floatCandidates[i];
                    if(fc.Spec.OriginalSigned && !fc.Obs.HasNegativeEvidence && !fc.Obs.HasSpeedOrCycleOffsetBinding)
                    {
                        if(IsFloatTargetSafe(fc.Obs, fc.Spec.OriginalBitWidth, fc.Spec.OriginalSigned, 7, false))
                        {
                            a1Candidates.Add(fc);
                        }
                    }
                }
                a1Candidates.Sort(CompareFloatRiskAscending);

                for(int i = 0; i < a1Candidates.Count && currentCost > limit; i++)
                {
                    FloatCandidate fc = a1Candidates[i];
                    int saved = (fc.Decision.TargetBitWidth - 7) * fc.Decision.DuplicateCount;
                    if(saved <= 0) continue;
                    fc.Decision.TargetBitWidth = 7;
                    fc.Decision.TargetSigned = false;
                    fc.Decision.Optimized = true;
                    fc.Decision.Reason = "Float [0..1] Unsigned 8->7b";
                    currentCost -= saved;
                }
            }

            // Phase A-2: Progressive 1-bit step-down until <= limit
            if(currentCost > limit)
            {
                // Compute safe minimum bitWidth per Float candidate
                for(int i = 0; i < floatCandidates.Count; i++)
                {
                    FloatCandidate fc = floatCandidates[i];
                    bool targetSigned = fc.Decision.TargetSigned;
                    // If never flipped in A-1 and still safe as Unsigned [0,1], we may consider Unsigned at lower bit if safe
                    if(targetSigned && !fc.Obs.HasNegativeEvidence && !fc.Obs.HasSpeedOrCycleOffsetBinding)
                    {
                        if(IsFloatTargetSafe(fc.Obs, fc.Spec.OriginalBitWidth, fc.Spec.OriginalSigned, 7, false))
                        {
                            targetSigned = false;
                        }
                    }

                    int baseFloor = targetSigned ? signedFloatFloor : userMinFloat;
                    if(fc.Obs.HasAnimClipCurveWriter)
                    {
                        int clipFloor = targetSigned ? 8 : 7;
                        if(baseFloor < clipFloor) baseFloor = clipFloor;
                    }
                    if(baseFloor < minBit) baseFloor = minBit;
                    if(baseFloor > 8) baseFloor = 8;

                    int safeFloor = fc.Decision.TargetBitWidth;
                    for(int b = fc.Decision.TargetBitWidth - 1; b >= baseFloor; b--)
                    {
                        if(IsFloatTargetSafe(fc.Obs, fc.Spec.OriginalBitWidth, fc.Spec.OriginalSigned, b, targetSigned))
                        {
                            safeFloor = b;
                        }
                        else
                        {
                            break;
                        }
                    }
                    fc.StepTargetSigned = targetSigned;
                    fc.EffectiveMinBits = safeFloor;
                }

                // Step down 1 bit at a time across priority tiers (lowest risk first, highest current bitWidth first)
                bool progressed = true;
                while(currentCost > limit && progressed)
                {
                    progressed = false;
                    floatCandidates.Sort(CompareFloatStepOrder);
                    for(int i = 0; i < floatCandidates.Count && currentCost > limit; i++)
                    {
                        FloatCandidate fc = floatCandidates[i];
                        if(fc.Decision.TargetBitWidth <= fc.EffectiveMinBits) continue;
                        int nextBits = fc.Decision.TargetBitWidth - 1;
                        if(!IsFloatTargetSafe(fc.Obs, fc.Spec.OriginalBitWidth, fc.Spec.OriginalSigned, nextBits, fc.StepTargetSigned))
                        {
                            fc.EffectiveMinBits = fc.Decision.TargetBitWidth;
                            continue;
                        }
                        fc.Decision.TargetBitWidth = nextBits;
                        fc.Decision.TargetSigned = fc.StepTargetSigned;
                        fc.Decision.Optimized = true;
                        fc.Decision.Reason = (fc.StepTargetSigned ? "Float [-1..1] Signed " : "Float [0..1] Unsigned ")
                            + fc.Spec.OriginalBitWidth + "->" + nextBits + "b";
                        currentCost -= fc.Decision.DuplicateCount;
                        progressed = true;
                    }
                }
            }

            // Finalize counts & skip reasons for untouched Float candidates
            for(int i = 0; i < floatCandidates.Count; i++)
            {
                FloatCandidate fc = floatCandidates[i];
                if(fc.Decision.Optimized)
                {
                    plan.OptimizedFloatCount++;
                }
                else
                {
                    fc.Decision.Skipped = true;
                    int effectiveMinAllowed = fc.Decision.TargetSigned ? signedFloatFloor : userMinFloat;
                    if(currentCost <= limit) fc.Decision.Reason = "Within budget (kept " + fc.Spec.OriginalBitWidth + "b)";
                    else if(fc.Spec.OriginalBitWidth <= effectiveMinAllowed) fc.Decision.Reason = "At minimum Float bitWidth (" + fc.Spec.OriginalBitWidth + "b)";
                    else if(fc.Obs.HasNegativeEvidence) fc.Decision.Reason = "Negative range / 2D Puppet (kept Signed)";
                    else if(fc.Obs.HasSpeedOrCycleOffsetBinding) fc.Decision.Reason = "Speed / CycleOffset parameter";
                    else if(fc.Obs.HasAnimClipCurveWriter) fc.Decision.Reason = "AnimationClip curve precision floor";
                    else fc.Decision.Reason = "Threshold / BlendTree / MotionTime spacing guard";
                }
            }

            plan.AfterNativeBits = currentCost;
            return plan;
        }

        private sealed class FloatCandidate
        {
            public ParamSpec Spec;
            public ParamObservation Obs;
            public ParamDecision Decision;
            public bool StepTargetSigned;
            public int EffectiveMinBits;

            public int RiskTier
            {
                get
                {
                    // 0 = pure slider / no conditions & no anim clip curves (safest)
                    // 1 = has wide-margin transitions or BlendTree/MotionTime keys (Unsigned)
                    // 2 = Signed Float ([-1, 1] / 2D Puppet)
                    // 3 = AnimationClip-driven Float (highest precision priority)
                    if(Obs.HasAnimClipCurveWriter) return 3;
                    if(Decision.TargetSigned || Obs.HasNegativeEvidence || Obs.HasSpeedOrCycleOffsetBinding) return 2;
                    if(Obs.FloatConditions.Count > 0 || Obs.BlendTree1DThresholds.Count > 0 || Obs.SteppedMotionTimeKeys.Count > 0) return 1;
                    return 0;
                }
            }
        }

        private static int CompareFloatRiskAscending(FloatCandidate a, FloatCandidate b)
        {
            int tier = a.RiskTier.CompareTo(b.RiskTier);
            if(tier != 0) return tier;
            int conds = a.Obs.FloatConditions.Count.CompareTo(b.Obs.FloatConditions.Count);
            if(conds != 0) return conds;
            return string.CompareOrdinal(a.Spec.Name, b.Spec.Name);
        }

        private static int CompareFloatStepOrder(FloatCandidate a, FloatCandidate b)
        {
            // Higher current bitWidth drops first within the same risk tier; lower risk tier drops first overall.
            int tier = a.RiskTier.CompareTo(b.RiskTier);
            if(tier != 0) return tier;
            int bw = b.Decision.TargetBitWidth.CompareTo(a.Decision.TargetBitWidth);
            if(bw != 0) return bw;
            return string.CompareOrdinal(a.Spec.Name, b.Spec.Name);
        }

        private static bool IsInHardSkip(string name, HashSet<string> exactNames, HashSet<string> prefixes)
        {
            if(exactNames != null && exactNames.Contains(name)) return true;
            if(prefixes != null)
            {
                foreach(string prefix in prefixes)
                {
                    if(!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.Ordinal)) return true;
                }
            }
            return false;
        }

        //------------------------------------------------------------------------------------------
        // Third-Party Time-Division Compressor Detection (NEVER triggers on ordinary VF/ Toggles!)

        public static bool HasThirdPartyTimeDivisionCompressor(
            GameObject avatarRoot,
            VRCAvatarDescriptor descriptor,
            VRCExpressionParameters exprParams,
            bool hadVrcFuryCompressorInResolving,
            out string reason)
        {
            reason = null;
            if(hadVrcFuryCompressorInResolving || VrcParamApi.HasActiveVrcFuryCompressor(avatarRoot))
            {
                reason = "VRCFury UnlimitedParameters / ParamCompress";
                return true;
            }

            if(exprParams != null && exprParams.parameters != null)
            {
                for(int i = 0; i < exprParams.parameters.Length; i++)
                {
                    VRCExpressionParameters.Parameter p = exprParams.parameters[i];
                    if(p == null || string.IsNullOrEmpty(p.name)) continue;
                    for(int k = 0; k < ThirdPartyCompressorParamPrefixes.Length; k++)
                    {
                        if(p.name.StartsWith(ThirdPartyCompressorParamPrefixes[k], StringComparison.OrdinalIgnoreCase))
                        {
                            reason = "Third-party sync parameter (" + p.name + ")";
                            return true;
                        }
                    }
                }
            }

            if(descriptor != null && descriptor.baseAnimationLayers != null)
            {
                for(int i = 0; i < descriptor.baseAnimationLayers.Length; i++)
                {
                    VRCAvatarDescriptor.CustomAnimLayer layer = descriptor.baseAnimationLayers[i];
                    if(layer.type != VRCAvatarDescriptor.AnimLayerType.FX || layer.isDefault) continue;
                    AnimatorController fx = UnwrapController(layer.animatorController, null);
                    var fxLayers = fx != null ? fx.layers : null;
                    if(fxLayers == null) continue;
                    for(int li = 0; li < fxLayers.Length; li++)
                    {
                        string layerName = fxLayers[li].name;
                        if(string.IsNullOrEmpty(layerName)) continue;
                        if(layerName.StartsWith("lilMCR Param Sync", StringComparison.Ordinal)) continue;
                        for(int k = 0; k < ThirdPartyCompressorLayerMarkers.Length; k++)
                        {
                            if(layerName.IndexOf(ThirdPartyCompressorLayerMarkers[k], StringComparison.OrdinalIgnoreCase) >= 0
                                && StateMachineHasParameterDriver(fxLayers[li].stateMachine, null))
                            {
                                reason = "Third-party compressor FX layer (" + layerName + ")";
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private static bool StateMachineHasParameterDriver(AnimatorStateMachine sm, HashSet<AnimatorStateMachine> visited)
        {
            if(sm == null) return false;
            if(visited == null) visited = new HashSet<AnimatorStateMachine>();
            if(!visited.Add(sm)) return false;

            var smBeh = sm.behaviours;
            if(smBeh != null)
            {
                for(int i = 0; i < smBeh.Length; i++)
                {
                    if(smBeh[i] is VRCAvatarParameterDriver drv && drv.parameters != null && drv.parameters.Count > 0)
                        return true;
                }
            }
            var smStates = sm.states;
            if(smStates != null)
            {
                for(int i = 0; i < smStates.Length; i++)
                {
                    AnimatorState st = smStates[i].state;
                    var stBeh = st != null ? st.behaviours : null;
                    if(stBeh == null) continue;
                    for(int b = 0; b < stBeh.Length; b++)
                    {
                        if(stBeh[b] is VRCAvatarParameterDriver drv && drv.parameters != null && drv.parameters.Count > 0)
                            return true;
                    }
                }
            }
            var subs = sm.stateMachines;
            if(subs != null)
            {
                for(int i = 0; i < subs.Length; i++)
                {
                    if(StateMachineHasParameterDriver(subs[i].stateMachine, visited))
                        return true;
                }
            }
            return false;
        }

        //------------------------------------------------------------------------------------------
        // Pre-AAO Snapshot (BuildPhase.Transforming, After:MA, Before:AAO)

        public static PreAaoSnapshot CapturePreAaoSnapshot(GameObject avatarRoot)
        {
            var snapshot = new PreAaoSnapshot();
            if(avatarRoot == null) return snapshot;
            VRCAvatarDescriptor descriptor = avatarRoot.GetComponent<VRCAvatarDescriptor>();
            VRCExpressionParameters expr = descriptor != null ? descriptor.expressionParameters : null;
            if(descriptor == null || expr == null || expr.parameters == null) return snapshot;

            var valueTypes = new Dictionary<string, VRCExpressionParameters.ValueType>(StringComparer.Ordinal);
            for(int i = 0; i < expr.parameters.Length; i++)
            {
                VRCExpressionParameters.Parameter p = expr.parameters[i];
                if(p == null || string.IsNullOrEmpty(p.name) || !p.networkSynced) continue;
                valueTypes[p.name] = p.valueType;
            }
            if(valueTypes.Count == 0) return snapshot;

            ScanPlayableLayers(descriptor, valueTypes, snapshot.Observations, snapshot.AnimatorTypes, null, null, null);
            return snapshot;
        }

        //------------------------------------------------------------------------------------------
        // Full Avatar Static Analysis (Build Optimizing & Editor Estimate)

        public static NativePlan AnalyzeAndPlan(
            GameObject avatarRoot,
            VRCAvatarDescriptor descriptor,
            int totalOriginalBits,
            IList<ParamSpec> specs,
            MacaronParamCompressorPass.Settings settings,
            PreAaoSnapshot preAaoSnapshot,
            bool includeEditorComponents,
            Func<GameObject, string, bool, string> editorRemap)
        {
            var valueTypes = new Dictionary<string, VRCExpressionParameters.ValueType>(StringComparer.Ordinal);
            var observations = new Dictionary<string, ParamObservation>(StringComparer.Ordinal);
            for(int i = 0; i < specs.Count; i++)
            {
                ParamSpec s = specs[i];
                if(s == null || string.IsNullOrEmpty(s.Name)) continue;
                valueTypes[s.Name] = s.ValueType;
                ParamObservation obs = GetOrCreate(observations, s.Name);
                ObserveDefaultValue(s.ValueType, s.DefaultValue, obs);
            }

            // Collect hard skip sets (Dynamics, VRCRaycast, Native Face Tracking)
            var hardSkipNames = new HashSet<string>(StringComparer.Ordinal);
            var hardSkipPrefixes = new HashSet<string>(StringComparer.Ordinal);
            CollectDynamicsHardSkips(avatarRoot, descriptor, includeEditorComponents, editorRemap, hardSkipNames, hardSkipPrefixes);

            // Scan VRCExpressionsMenu
            if(descriptor != null && descriptor.expressionsMenu != null)
            {
                var visitedMenus = new HashSet<VRCExpressionsMenu>();
                ScanExpressionsMenu(descriptor.expressionsMenu, valueTypes, observations, visitedMenus, null, null);
            }

            // Scan all 8 Playable Layers (with AAO-aware handling + AnimatorOverrideController overrides)
            if(descriptor != null)
            {
                ScanPlayableLayers(descriptor, valueTypes, observations, null, preAaoSnapshot, null, null);
            }

            // Editor Estimate: scan unmerged MA & MenuStudio components via Reflection (with remappings)
            if(includeEditorComponents && avatarRoot != null)
            {
                ScanUnmergedEditorComponents(avatarRoot, valueTypes, observations, editorRemap);
            }

            // Conservatively merge Pre-AAO snapshot into post-AAO observations
            if(preAaoSnapshot != null)
            {
                foreach(KeyValuePair<string, ParamObservation> kv in preAaoSnapshot.Observations)
                {
                    if(!valueTypes.ContainsKey(kv.Key)) continue;
                    GetOrCreate(observations, kv.Key).MergeFrom(kv.Value);
                }
            }

            var planOpts = new NativePlanOptions
            {
                Limit = VRCExpressionParameters.MAX_PARAMETER_COST,
                MinBitWidth = VrcParamApi.MinBitWidth,
                MaxBitWidth = VrcParamApi.MaxBitWidth,
                OptimizeFloatBitWidth = settings == null || settings.optimizeFloatBitWidth,
                MinFloatBitWidth = settings != null ? settings.minFloatBitWidth : 6,
                ExcludeInts = settings != null && settings.excludeInts,
                ExcludeFloats = settings != null && settings.excludeFloats
            };

            return PlanNativeOptimization(
                totalOriginalBits,
                specs,
                observations,
                hardSkipNames,
                hardSkipPrefixes,
                planOpts,
                (name, type) => MacaronParamCompressorPass.IsExcluded(name, type, settings));
        }

        private static ParamObservation GetOrCreate(Dictionary<string, ParamObservation> map, string name)
        {
            ParamObservation obs;
            if(!map.TryGetValue(name, out obs))
            {
                obs = new ParamObservation();
                map[name] = obs;
            }
            return obs;
        }

        private static void CollectDynamicsHardSkips(
            GameObject avatarRoot,
            VRCAvatarDescriptor descriptor,
            bool skipEditorOnly,
            Func<GameObject, string, bool, string> remap,
            HashSet<string> exactNames,
            HashSet<string> prefixes)
        {
            VrcParamApi.CollectNativeFaceTrackingParams(descriptor, avatarRoot, skipEditorOnly, remap, exactNames);
            if(avatarRoot == null) return;
            Transform root = avatarRoot.transform;

            // VRCContactReceiver (base + 13 AdvancedParameter suffixes + _CollisionTag_*)
            foreach(VRCContactReceiver rx in avatarRoot.GetComponentsInChildren<VRCContactReceiver>(true))
            {
                if(rx == null) continue;
                if(skipEditorOnly && VrcParamApi.IsEditorOnly(rx.transform, root)) continue;
                string p = rx.parameter;
                if(string.IsNullOrWhiteSpace(p)) continue;
                if(remap != null)
                {
                    string remappedPrefix = remap(rx.gameObject, p, true);
                    string remappedAnim = remap(rx.gameObject, p, false);
                    AddContactSkipNames(remappedPrefix, exactNames, prefixes);
                    if(!string.Equals(remappedAnim, remappedPrefix, StringComparison.Ordinal))
                        AddContactSkipNames(remappedAnim, exactNames, prefixes);
                }
                else
                {
                    AddContactSkipNames(p, exactNames, prefixes);
                }
            }

            // VRCPhysBone (base + 5 suffixes)
            foreach(VRCPhysBone pb in avatarRoot.GetComponentsInChildren<VRCPhysBone>(true))
            {
                if(pb == null) continue;
                if(skipEditorOnly && VrcParamApi.IsEditorOnly(pb.transform, root)) continue;
                string p = pb.parameter;
                if(string.IsNullOrWhiteSpace(p)) continue;
                if(remap != null) p = remap(pb.gameObject, p, true);
                if(string.IsNullOrWhiteSpace(p)) continue;
                exactNames.Add(p);
                for(int i = 0; i < PhysBoneSuffixes.Length; i++) exactNames.Add(p + PhysBoneSuffixes[i]);
            }

            // VRCRaycast (SDK 3.10.3+, via Reflection: base + _Hit, _Ratio, _Distance)
            VrcParamApi.CollectVRCRaycastParams(avatarRoot, skipEditorOnly, remap, exactNames);
        }

        private static void AddContactSkipNames(string p, HashSet<string> exactNames, HashSet<string> prefixes)
        {
            if(string.IsNullOrWhiteSpace(p)) return;
            exactNames.Add(p);
            for(int i = 0; i < ContactAdvancedSuffixes.Length; i++) exactNames.Add(p + ContactAdvancedSuffixes[i]);
            prefixes.Add(p + "_CollisionTag_");
        }

        //------------------------------------------------------------------------------------------
        // Value Observation Helpers

        private static void ObserveDefaultValue(VRCExpressionParameters.ValueType vt, float val, ParamObservation obs)
        {
            if(!IsFinite(val))
            {
                if(vt == VRCExpressionParameters.ValueType.Int) obs.HasNonIntegerIntEvidence = true;
                else if(vt == VRCExpressionParameters.ValueType.Float) obs.HasOverOneFloatEvidence = true;
                return;
            }
            if(vt == VRCExpressionParameters.ValueType.Int)
            {
                ObserveIntValue(val, obs);
            }
            else if(vt == VRCExpressionParameters.ValueType.Float)
            {
                ObserveFloatValue(val, obs, true);
            }
        }

        private static void ObserveIntValue(float raw, ParamObservation obs)
        {
            if(!IsFinite(raw))
            {
                obs.HasNonIntegerIntEvidence = true;
                return;
            }
            int rounded = Mathf.RoundToInt(raw);
            if(Mathf.Abs(raw - rounded) > 1e-4f)
            {
                obs.HasNonIntegerIntEvidence = true;
                return;
            }
            if(rounded < 0) { obs.HasNegativeEvidence = true; return; }
            if(rounded > 255) { obs.HasOutOfByteIntEvidence = true; return; }
            if(rounded > obs.ObservedIntMax) obs.ObservedIntMax = rounded;
        }

        private static void ObserveFloatValue(float raw, ParamObservation obs, bool recordStaticWrite)
        {
            if(!IsFinite(raw))
            {
                obs.HasOverOneFloatEvidence = true;
                return;
            }
            if(raw < -1e-5f) obs.HasNegativeEvidence = true;
            if(raw > 1.0001f) obs.HasOverOneFloatEvidence = true;
            if(recordStaticWrite) ParamObservation.AddUniqueFloat(obs.StaticFloatWrites, raw);
        }

        //------------------------------------------------------------------------------------------
        // VRCExpressionsMenu Scanning (ALL 6 ControlTypes including TwoAxis/FourAxis main parameter!)

        private static void ScanExpressionsMenu(
            VRCExpressionsMenu menu,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            HashSet<VRCExpressionsMenu> visited,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(menu == null || menu.controls == null || !visited.Add(menu)) return;
            for(int i = 0; i < menu.controls.Count; i++)
            {
                VRCExpressionsMenu.Control ctrl = menu.controls[i];
                if(ctrl == null) continue;
                ScanMenuControl(ctrl, valueTypes, observations, remapContext, remap);
                if(ctrl.type == VRCExpressionsMenu.Control.ControlType.SubMenu && ctrl.subMenu != null)
                {
                    ScanExpressionsMenu(ctrl.subMenu, valueTypes, observations, visited, remapContext, remap);
                }
            }
        }

        private static void ScanMenuControl(
            VRCExpressionsMenu.Control ctrl,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(ctrl == null) return;

            // Main control.parameter is written by ALL 6 ControlTypes (Button, Toggle, SubMenu, Radial/TwoAxis/FourAxisPuppet)!
            if(ctrl.parameter != null && !string.IsNullOrEmpty(ctrl.parameter.name))
            {
                string pName = remap != null ? remap(remapContext, ctrl.parameter.name, false) : ctrl.parameter.name;
                VRCExpressionParameters.ValueType vt;
                if(valueTypes.TryGetValue(pName, out vt))
                {
                    ParamObservation obs = GetOrCreate(observations, pName);
                    obs.HasStaticWriter = true;
                    if(vt == VRCExpressionParameters.ValueType.Int)
                    {
                        ObserveIntValue(0f, obs);
                        ObserveIntValue(ctrl.value, obs);
                    }
                    else if(vt == VRCExpressionParameters.ValueType.Float)
                    {
                        ObserveFloatValue(0f, obs, true);
                        ObserveFloatValue(ctrl.value, obs, true);
                    }
                }
            }

            if(ctrl.subParameters == null || ctrl.subParameters.Length == 0) return;

            int subCount = 0;
            bool isSignedPuppet = false;
            if(ctrl.type == VRCExpressionsMenu.Control.ControlType.RadialPuppet) subCount = 1;
            else if(ctrl.type == VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet) { subCount = 2; isSignedPuppet = true; }
            else if(ctrl.type == VRCExpressionsMenu.Control.ControlType.FourAxisPuppet) subCount = 4;

            for(int i = 0; i < subCount && i < ctrl.subParameters.Length; i++)
            {
                VRCExpressionsMenu.Control.Parameter sp = ctrl.subParameters[i];
                if(sp == null || string.IsNullOrEmpty(sp.name)) continue;
                string pName = remap != null ? remap(remapContext, sp.name, false) : sp.name;
                VRCExpressionParameters.ValueType vt;
                if(!valueTypes.TryGetValue(pName, out vt)) continue;
                ParamObservation obs = GetOrCreate(observations, pName);
                obs.HasStaticWriter = true;
                if(vt == VRCExpressionParameters.ValueType.Int)
                {
                    obs.HasPuppetIntBinding = true;
                }
                else if(vt == VRCExpressionParameters.ValueType.Float)
                {
                    obs.HasContinuousRadialWriter = true;
                    if(isSignedPuppet)
                    {
                        obs.HasNegativeEvidence = true;
                        ObserveFloatValue(-1f, obs, true);
                        ObserveFloatValue(0f, obs, true);
                        ObserveFloatValue(1f, obs, true);
                    }
                    else
                    {
                        ObserveFloatValue(0f, obs, true);
                        ObserveFloatValue(1f, obs, true);
                    }
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Playable Layers Scanning (All 8 Layers + AnimatorOverrideController Overrides + AAO Support)

        private static void ScanPlayableLayers(
            VRCAvatarDescriptor descriptor,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            Dictionary<string, AnimatorControllerParameterType> outAnimatorTypes,
            PreAaoSnapshot preAaoSnapshot,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            var seenClips = new HashSet<AnimationClip>();
            bool hasCandidateFloat = false;
            foreach(VRCExpressionParameters.ValueType vt in valueTypes.Values)
            {
                if(vt == VRCExpressionParameters.ValueType.Float) { hasCandidateFloat = true; break; }
            }

            ScanLayerArray(descriptor.baseAnimationLayers, valueTypes, observations, outAnimatorTypes, preAaoSnapshot, seenClips, hasCandidateFloat, remapContext, remap);
            ScanLayerArray(descriptor.specialAnimationLayers, valueTypes, observations, outAnimatorTypes, preAaoSnapshot, seenClips, hasCandidateFloat, remapContext, remap);
        }

        private static void ScanLayerArray(
            VRCAvatarDescriptor.CustomAnimLayer[] layers,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            Dictionary<string, AnimatorControllerParameterType> outAnimatorTypes,
            PreAaoSnapshot preAaoSnapshot,
            HashSet<AnimationClip> seenClips,
            bool scanClipCurves,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(layers == null) return;
            for(int i = 0; i < layers.Length; i++)
            {
                if(layers[i].isDefault || layers[i].animatorController == null) continue;
                ScanRuntimeController(layers[i].animatorController, valueTypes, observations, outAnimatorTypes, preAaoSnapshot, seenClips, scanClipCurves, remapContext, remap);
            }
        }

        private static AnimatorController UnwrapController(RuntimeAnimatorController runtime, Dictionary<AnimationClip, AnimationClip> overridesOut)
        {
            if(runtime == null) return null;
            var direct = runtime as AnimatorController;
            if(direct != null) return direct;
            var aoc = runtime as AnimatorOverrideController;
            if(aoc != null)
            {
                if(overridesOut != null)
                {
                    var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                    aoc.GetOverrides(pairs);
                    for(int i = 0; i < pairs.Count; i++)
                    {
                        if(pairs[i].Key != null && pairs[i].Value != null) overridesOut[pairs[i].Key] = pairs[i].Value;
                    }
                }
                return UnwrapController(aoc.runtimeAnimatorController, overridesOut);
            }
            return null;
        }

        private static void ScanRuntimeController(
            RuntimeAnimatorController runtime,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            Dictionary<string, AnimatorControllerParameterType> outAnimatorTypes,
            PreAaoSnapshot preAaoSnapshot,
            HashSet<AnimationClip> seenClips,
            bool scanClipCurves,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            var clipOverrides = new Dictionary<AnimationClip, AnimationClip>();
            AnimatorController ac = UnwrapController(runtime, clipOverrides);
            if(ac == null) return;

            var localAnimTypes = new Dictionary<string, AnimatorControllerParameterType>(StringComparer.Ordinal);
            var acParams = ac.parameters;
            if(acParams != null)
            {
                for(int i = 0; i < acParams.Length; i++)
                {
                    AnimatorControllerParameter ap = acParams[i];
                    if(ap == null || string.IsNullOrEmpty(ap.name)) continue;
                    string pName = remap != null ? remap(remapContext, ap.name, false) : ap.name;
                    localAnimTypes[pName] = ap.type;
                    if(outAnimatorTypes != null) outAnimatorTypes[pName] = ap.type;

                    VRCExpressionParameters.ValueType vt;
                    if(!valueTypes.TryGetValue(pName, out vt)) continue;
                    ParamObservation obs = GetOrCreate(observations, pName);

                    if(vt == VRCExpressionParameters.ValueType.Int)
                    {
                        if(ap.type == AnimatorControllerParameterType.Int)
                        {
                            ObserveIntValue(ap.defaultInt, obs);
                        }
                        else if(ap.type == AnimatorControllerParameterType.Float)
                        {
                            // Valid VRChat AV3 Int->Float cast (used heavily by AAO EntryExitToBlendTree!)
                            ObserveIntValue(ap.defaultFloat, obs);
                        }
                        else
                        {
                            obs.HasTypeConflict = true;
                        }
                    }
                    else if(vt == VRCExpressionParameters.ValueType.Float)
                    {
                        if(ap.type == AnimatorControllerParameterType.Float)
                        {
                            ObserveFloatValue(ap.defaultFloat, obs, true);
                        }
                        else
                        {
                            obs.HasTypeConflict = true;
                        }
                    }
                    else if(vt == VRCExpressionParameters.ValueType.Bool)
                    {
                        if(ap.type != AnimatorControllerParameterType.Bool && ap.type != AnimatorControllerParameterType.Float)
                            obs.HasTypeConflict = true;
                    }
                }
            }

            var acLayers = ac.layers;
            if(acLayers == null) return;
            var visitedSm = new HashSet<AnimatorStateMachine>();
            var visitedTrees = new HashSet<BlendTree>();
            for(int li = 0; li < acLayers.Length; li++)
            {
                AnimatorStateMachine sm = acLayers[li].stateMachine;
                if(sm != null)
                {
                    ScanStateMachine(sm, localAnimTypes, valueTypes, observations, preAaoSnapshot, clipOverrides, visitedSm, visitedTrees, seenClips, scanClipCurves, remapContext, remap);
                }
            }
        }

        private static void ScanStateMachine(
            AnimatorStateMachine sm,
            Dictionary<string, AnimatorControllerParameterType> localAnimTypes,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            PreAaoSnapshot preAaoSnapshot,
            Dictionary<AnimationClip, AnimationClip> clipOverrides,
            HashSet<AnimatorStateMachine> visitedSm,
            HashSet<BlendTree> visitedTrees,
            HashSet<AnimationClip> seenClips,
            bool scanClipCurves,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(sm == null || !visitedSm.Add(sm)) return;

            ScanBehaviours(sm.behaviours, valueTypes, observations, remapContext, remap);
            ScanTransitionList(sm.anyStateTransitions, localAnimTypes, valueTypes, observations, remapContext, remap);
            ScanTransitionList(sm.entryTransitions, localAnimTypes, valueTypes, observations, remapContext, remap);

            ChildAnimatorState[] states = sm.states;
            if(states != null)
            {
                for(int i = 0; i < states.Length; i++)
                {
                    AnimatorState state = states[i].state;
                    if(state == null) continue;
                    ScanTransitionList(state.transitions, localAnimTypes, valueTypes, observations, remapContext, remap);
                    ScanBehaviours(state.behaviours, valueTypes, observations, remapContext, remap);
                    ScanStateParameters(state, valueTypes, observations, clipOverrides, remapContext, remap);
                    if(state.motion != null)
                    {
                        ScanMotion(state.motion, localAnimTypes, valueTypes, observations, preAaoSnapshot, clipOverrides, visitedTrees, seenClips, scanClipCurves, remapContext, remap);
                    }
                }
            }

            ChildAnimatorStateMachine[] subs = sm.stateMachines;
            if(subs != null)
            {
                for(int i = 0; i < subs.Length; i++)
                {
                    AnimatorStateMachine sub = subs[i].stateMachine;
                    if(sub == null) continue;
                    ScanTransitionList(sm.GetStateMachineTransitions(sub), localAnimTypes, valueTypes, observations, remapContext, remap);
                    ScanStateMachine(sub, localAnimTypes, valueTypes, observations, preAaoSnapshot, clipOverrides, visitedSm, visitedTrees, seenClips, scanClipCurves, remapContext, remap);
                }
            }
        }

        private static void ScanTransitionList(
            AnimatorTransitionBase[] transitions,
            Dictionary<string, AnimatorControllerParameterType> localAnimTypes,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(transitions == null) return;
            for(int i = 0; i < transitions.Length; i++)
            {
                AnimatorTransitionBase tr = transitions[i];
                var conds = tr != null ? tr.conditions : null;
                if(conds == null) continue;
                for(int ci = 0; ci < conds.Length; ci++)
                {
                    AnimatorCondition cond = conds[ci];
                    if(string.IsNullOrEmpty(cond.parameter)) continue;
                    string pName = remap != null ? remap(remapContext, cond.parameter, false) : cond.parameter;
                    VRCExpressionParameters.ValueType vt;
                    if(!valueTypes.TryGetValue(pName, out vt)) continue;
                    ParamObservation obs = GetOrCreate(observations, pName);

                    if(!IsFinite(cond.threshold))
                    {
                        if(vt == VRCExpressionParameters.ValueType.Int) obs.HasNonIntegerIntEvidence = true;
                        else if(vt == VRCExpressionParameters.ValueType.Float) obs.HasOverOneFloatEvidence = true;
                        continue;
                    }

                    AnimatorControllerParameterType animType;
                    bool hasAnimType = localAnimTypes.TryGetValue(pName, out animType);

                    if(vt == VRCExpressionParameters.ValueType.Int)
                    {
                        if(hasAnimType && animType == AnimatorControllerParameterType.Float)
                        {
                            // AAO EntryExitToBlendTree converts Int conditions to Float Greater/Less at k +/- 0.5
                            float t = cond.threshold;
                            if(cond.mode == AnimatorConditionMode.Greater)
                            {
                                if(t < -0.501f) obs.HasNegativeEvidence = true;
                                else
                                {
                                    int minSat = Mathf.FloorToInt(t) + 1;
                                    if(minSat > 255) obs.HasOutOfByteIntEvidence = true;
                                    else if(minSat > obs.ObservedIntMax) obs.ObservedIntMax = minSat;
                                }
                            }
                            else if(cond.mode == AnimatorConditionMode.Less)
                            {
                                if(t <= 0f) obs.HasNegativeEvidence = true;
                                else
                                {
                                    int maxSat = Mathf.CeilToInt(t) - 1;
                                    int boundary = Math.Abs(t - Mathf.Round(t)) <= 1e-4f ? Mathf.RoundToInt(t) : maxSat;
                                    int needed = Math.Max(maxSat, boundary);
                                    if(needed > 255) obs.HasOutOfByteIntEvidence = true;
                                    else if(needed > obs.ObservedIntMax) obs.ObservedIntMax = needed;
                                }
                            }
                        }
                        else
                        {
                            int k = Mathf.RoundToInt(cond.threshold);
                            if(Mathf.Abs(cond.threshold - k) > 1e-4f)
                            {
                                obs.HasNonIntegerIntEvidence = true;
                                continue;
                            }
                            if(cond.mode == AnimatorConditionMode.Equals || cond.mode == AnimatorConditionMode.NotEqual)
                            {
                                if(k < 0) obs.HasNegativeEvidence = true;
                                else if(k > 255) obs.HasOutOfByteIntEvidence = true;
                                else if(k > obs.ObservedIntMax) obs.ObservedIntMax = k;
                            }
                            else if(cond.mode == AnimatorConditionMode.Greater)
                            {
                                if(k < 0) obs.HasNegativeEvidence = true;
                                else if(k + 1 > 255) obs.HasOutOfByteIntEvidence = true;
                                else if(k + 1 > obs.ObservedIntMax) obs.ObservedIntMax = k + 1;
                            }
                            else if(cond.mode == AnimatorConditionMode.Less)
                            {
                                if(k <= 0) obs.HasNegativeEvidence = true;
                                else if(k > 255) obs.HasOutOfByteIntEvidence = true;
                                else if(k > obs.ObservedIntMax) obs.ObservedIntMax = k;
                            }
                        }
                    }
                    else if(vt == VRCExpressionParameters.ValueType.Float)
                    {
                        if(cond.mode == AnimatorConditionMode.Greater || cond.mode == AnimatorConditionMode.Less)
                        {
                            float t = cond.threshold;
                            if(t < -1e-5f || (cond.mode == AnimatorConditionMode.Less && t <= 1e-5f))
                                obs.HasNegativeEvidence = true;
                            if(t > 1.0001f)
                                obs.HasOverOneFloatEvidence = true;
                            obs.FloatConditions.Add(new FloatConditionInfo
                            {
                                IsGreater = cond.mode == AnimatorConditionMode.Greater,
                                Threshold = t
                            });
                        }
                    }
                }
            }
        }

        private static void ScanStateParameters(
            AnimatorState state,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            Dictionary<AnimationClip, AnimationClip> clipOverrides,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(state.speedParameterActive && !string.IsNullOrEmpty(state.speedParameter))
            {
                string p = remap != null ? remap(remapContext, state.speedParameter, false) : state.speedParameter;
                if(valueTypes.ContainsKey(p)) GetOrCreate(observations, p).HasSpeedOrCycleOffsetBinding = true;
            }
            if(state.cycleOffsetParameterActive && !string.IsNullOrEmpty(state.cycleOffsetParameter))
            {
                string p = remap != null ? remap(remapContext, state.cycleOffsetParameter, false) : state.cycleOffsetParameter;
                if(valueTypes.ContainsKey(p)) GetOrCreate(observations, p).HasSpeedOrCycleOffsetBinding = true;
            }
            if(state.timeParameterActive && !string.IsNullOrEmpty(state.timeParameter))
            {
                string p = remap != null ? remap(remapContext, state.timeParameter, false) : state.timeParameter;
                VRCExpressionParameters.ValueType vt;
                if(valueTypes.TryGetValue(p, out vt) && vt == VRCExpressionParameters.ValueType.Float)
                {
                    if(state.motion != null) CollectSteppedMotionTimeKeys(state.motion, clipOverrides, new HashSet<Motion>(), GetOrCreate(observations, p));
                }
            }
        }

        // Motion Time drives every clip below a BlendTree with the same normalized time.
        private static void CollectSteppedMotionTimeKeys(Motion motion, Dictionary<AnimationClip, AnimationClip> clipOverrides, HashSet<Motion> visited, ParamObservation obs)
        {
            if(motion == null || !visited.Add(motion)) return;
            var tree = motion as BlendTree;
            if(tree != null)
            {
                ChildMotion[] children = tree.children;
                for(int i = 0; i < children.Length; i++) CollectSteppedMotionTimeKeys(children[i].motion, clipOverrides, visited, obs);
                return;
            }
            var clip = motion as AnimationClip;
            if(clip == null) return;
            AnimationClip over;
            if(clipOverrides != null && clipOverrides.TryGetValue(clip, out over) && over != null) clip = over;
            CollectSteppedMotionTimeKeys(clip, obs);
        }

        /// <summary>
        /// Detects stepped / constant-tangent, GameObject.m_IsActive or object swap (material...) keyframes on a Motion Time clip so dense
        /// discrete radial switches (e.g., 20-step outfit or frame selectors) are protected from low-bit quantization.
        /// </summary>
        private static void CollectSteppedMotionTimeKeys(AnimationClip clip, ParamObservation obs)
        {
            if(clip == null || obs == null) return;
            float len = clip.length;
            if(len <= 1e-5f) return;
            foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                if(keys == null || !Array.Exists(keys, k => k.value != keys[0].value)) continue;     // holds one value all the time
                for(int k = 0; k < keys.Length; k++)
                    ParamObservation.AddUniqueFloat(obs.SteppedMotionTimeKeys, Mathf.Clamp01(keys[k].time / len));
            }

            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            if(bindings == null || bindings.Length == 0) return;

            for(int i = 0; i < bindings.Length; i++)
            {
                EditorCurveBinding b = bindings[i];
                bool isActiveToggle = b.type == typeof(GameObject) && b.propertyName == "m_IsActive";
                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                if(curve == null || curve.length < 2) continue;

                Keyframe[] keys = curve.keys;
                bool hasStepped = isActiveToggle;
                if(!hasStepped)
                {
                    for(int k = 0; k < keys.Length; k++)
                    {
                        if(float.IsInfinity(keys[k].outTangent) || float.IsInfinity(keys[k].inTangent))
                        {
                            hasStepped = true;
                            break;
                        }
                    }
                }
                if(!hasStepped) continue;

                for(int k = 0; k < keys.Length; k++)
                {
                    float normT = Mathf.Clamp01(keys[k].time / len);
                    ParamObservation.AddUniqueFloat(obs.SteppedMotionTimeKeys, normT);
                }
            }
        }

        private static void ScanMotion(
            Motion motion,
            Dictionary<string, AnimatorControllerParameterType> localAnimTypes,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            PreAaoSnapshot preAaoSnapshot,
            Dictionary<AnimationClip, AnimationClip> clipOverrides,
            HashSet<BlendTree> visitedTrees,
            HashSet<AnimationClip> seenClips,
            bool scanClipCurves,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(motion == null) return;

            var clip = motion as AnimationClip;
            if(clip != null)
            {
                AnimationClip over;
                if(clipOverrides != null && clipOverrides.TryGetValue(clip, out over) && over != null) clip = over;
                if(scanClipCurves && seenClips.Add(clip))
                {
                    ScanAnimationClipParameterCurves(clip, valueTypes, observations, remapContext, remap);
                }
                return;
            }

            var tree = motion as BlendTree;
            if(tree == null || !visitedTrees.Add(tree)) return;

            ChildMotion[] children = tree.children;
            if(tree.blendType == BlendTreeType.Simple1D)
            {
                if(!string.IsNullOrEmpty(tree.blendParameter))
                {
                    string pName = remap != null ? remap(remapContext, tree.blendParameter, false) : tree.blendParameter;
                    VRCExpressionParameters.ValueType vt;
                    if(valueTypes.TryGetValue(pName, out vt))
                    {
                        ParamObservation obs = GetOrCreate(observations, pName);
                        bool isAaoConverted = tree.name != null && tree.name.StartsWith("EntryExit to BlendTree by AAO", StringComparison.Ordinal);
                        bool coveredByPreAao = isAaoConverted && preAaoSnapshot != null && preAaoSnapshot.Observations.ContainsKey(pName);

                        if(vt == VRCExpressionParameters.ValueType.Int)
                        {
                            // If already captured accurately in Pre-AAO snapshot, do not inflate from synthetic AAO +/-0.5 thresholds.
                            if(!coveredByPreAao && children != null)
                            {
                                for(int i = 0; i < children.Length; i++)
                                {
                                    float t = children[i].threshold;
                                    if(!IsFinite(t)) { obs.HasNonIntegerIntEvidence = true; continue; }
                                    if(t < -0.501f) obs.HasNegativeEvidence = true;
                                    else if(t > 0f)
                                    {
                                        int upper = Mathf.CeilToInt(t);
                                        if(upper > 255) obs.HasOutOfByteIntEvidence = true;
                                        else if(upper > obs.ObservedIntMax) obs.ObservedIntMax = upper;
                                    }
                                }
                            }
                        }
                        else if(vt == VRCExpressionParameters.ValueType.Float)
                        {
                            if(tree.minThreshold < -1e-5f) obs.HasNegativeEvidence = true;
                            if(tree.maxThreshold > 1.0001f) obs.HasOverOneFloatEvidence = true;
                            if(children != null)
                            {
                                for(int i = 0; i < children.Length; i++)
                                {
                                    float t = children[i].threshold;
                                    if(!IsFinite(t)) { obs.HasOverOneFloatEvidence = true; continue; }
                                    if(t < -1e-5f) obs.HasNegativeEvidence = true;
                                    if(t > 1.0001f) obs.HasOverOneFloatEvidence = true;
                                    ParamObservation.AddUniqueFloat(obs.BlendTree1DThresholds, t);
                                }
                            }
                        }
                    }
                }
            }
            else if(tree.blendType == BlendTreeType.Direct)
            {
                if(children != null)
                {
                    for(int i = 0; i < children.Length; i++)
                    {
                        string dp = children[i].directBlendParameter;
                        if(string.IsNullOrEmpty(dp)) continue;
                        string pName = remap != null ? remap(remapContext, dp, false) : dp;
                        VRCExpressionParameters.ValueType vt;
                        if(valueTypes.TryGetValue(pName, out vt) && vt == VRCExpressionParameters.ValueType.Int)
                        {
                            GetOrCreate(observations, pName).HasDynamicWriter = true;
                        }
                    }
                }
            }
            else
            {
                // 2D BlendTrees (SimpleDirectional2D, FreeformDirectional2D, FreeformCartesian2D)
                Scan2DBlendParam(tree.blendParameter, true, children, valueTypes, observations, remapContext, remap);
                Scan2DBlendParam(tree.blendParameterY, false, children, valueTypes, observations, remapContext, remap);
            }

            if(children != null)
            {
                for(int i = 0; i < children.Length; i++)
                {
                    if(children[i].motion != null)
                    {
                        ScanMotion(children[i].motion, localAnimTypes, valueTypes, observations, preAaoSnapshot, clipOverrides, visitedTrees, seenClips, scanClipCurves, remapContext, remap);
                    }
                }
            }
        }

        private static void Scan2DBlendParam(
            string rawName,
            bool isX,
            ChildMotion[] children,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(string.IsNullOrEmpty(rawName)) return;
            string pName = remap != null ? remap(remapContext, rawName, false) : rawName;
            VRCExpressionParameters.ValueType vt;
            if(!valueTypes.TryGetValue(pName, out vt)) return;
            ParamObservation obs = GetOrCreate(observations, pName);
            if(vt == VRCExpressionParameters.ValueType.Int)
            {
                obs.HasDynamicWriter = true;
                return;
            }
            if(vt == VRCExpressionParameters.ValueType.Float && children != null)
            {
                for(int i = 0; i < children.Length; i++)
                {
                    float coord = isX ? children[i].position.x : children[i].position.y;
                    if(!IsFinite(coord)) { obs.HasOverOneFloatEvidence = true; continue; }
                    if(coord < -1e-5f) obs.HasNegativeEvidence = true;
                    if(coord > 1.0001f) obs.HasOverOneFloatEvidence = true;
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // StateMachineBehaviours (VRCAvatarParameterDriver with AAO __AAO_tmp_ recognition + PlayAudio)

        private static void ScanBehaviours(
            StateMachineBehaviour[] behaviours,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(behaviours == null) return;
            for(int i = 0; i < behaviours.Length; i++)
            {
                StateMachineBehaviour b = behaviours[i];
                if(b == null) continue;

                var driver = b as VRC_AvatarParameterDriver;
                if(driver != null)
                {
                    ScanParameterDriver(driver, valueTypes, observations, remapContext, remap);
                    continue;
                }

                var playAudio = b as VRC_AnimatorPlayAudio;
                if(playAudio != null)
                {
                    ScanPlayAudio(playAudio, valueTypes, observations, remapContext, remap);
                }
            }
        }

        private static void ScanParameterDriver(
            VRC_AvatarParameterDriver driver,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(driver == null || driver.parameters == null || driver.parameters.Count == 0) return;

            List<VRC_AvatarParameterDriver.Parameter> list = driver.parameters;

            // Detect AAO CorrectParameterDrivers idiom (EntryExitToBlendTree.cs:1000-1047):
            //   [k]:   Set  name="__AAO_tmp_<dest>_<id>", value=v
            //   [k+1]: Copy name="<dest>", source="__AAO_tmp_<dest>_<id>", convertRange=false
            // where "__AAO_tmp_..." is not written by any Add/Random/Copy in this driver.
            var consumedIndices = new HashSet<int>();
            for(int i = 0; i + 1 < list.Count; i++)
            {
                VRC_AvatarParameterDriver.Parameter p0 = list[i];
                VRC_AvatarParameterDriver.Parameter p1 = list[i + 1];
                if(p0 == null || p1 == null) continue;
                if(p0.type != VRC_AvatarParameterDriver.ChangeType.Set) continue;
                if(p1.type != VRC_AvatarParameterDriver.ChangeType.Copy || p1.convertRange) continue;
                if(string.IsNullOrEmpty(p0.name) || !p0.name.StartsWith("__AAO_tmp_", StringComparison.Ordinal)) continue;
                if(!string.Equals(p1.source, p0.name, StringComparison.Ordinal)) continue;
                if(string.IsNullOrEmpty(p1.name)) continue;

                // Ensure this temp param isn't touched elsewhere in the same driver
                bool tmpUsedElsewhere = false;
                for(int j = 0; j < list.Count; j++)
                {
                    if(j == i || j == i + 1 || list[j] == null) continue;
                    if(string.Equals(list[j].name, p0.name, StringComparison.Ordinal)
                        || string.Equals(list[j].source, p0.name, StringComparison.Ordinal))
                    {
                        tmpUsedElsewhere = true;
                        break;
                    }
                }
                if(tmpUsedElsewhere) continue;

                consumedIndices.Add(i);
                consumedIndices.Add(i + 1);
                RecordDriverStaticSet(p1.name, p0.value, valueTypes, observations, remapContext, remap);
            }

            for(int i = 0; i < list.Count; i++)
            {
                if(consumedIndices.Contains(i)) continue;
                VRC_AvatarParameterDriver.Parameter dp = list[i];
                if(dp == null) continue;

                if(dp.type == VRC_AvatarParameterDriver.ChangeType.Set)
                {
                    if(!string.IsNullOrEmpty(dp.name))
                        RecordDriverStaticSet(dp.name, dp.value, valueTypes, observations, remapContext, remap);
                }
                else
                {
                    // Add / Random / Copy -> dynamic redline on destination (and source for Copy)
                    if(!string.IsNullOrEmpty(dp.name))
                    {
                        string dest = remap != null ? remap(remapContext, dp.name, false) : dp.name;
                        if(valueTypes.ContainsKey(dest)) GetOrCreate(observations, dest).HasDynamicWriter = true;
                    }
                    if(dp.type == VRC_AvatarParameterDriver.ChangeType.Copy && !string.IsNullOrEmpty(dp.source))
                    {
                        string src = remap != null ? remap(remapContext, dp.source, false) : dp.source;
                        if(valueTypes.ContainsKey(src)) GetOrCreate(observations, src).HasDynamicWriter = true;
                    }
                }
            }
        }

        private static void RecordDriverStaticSet(
            string rawName,
            float val,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            string pName = remap != null ? remap(remapContext, rawName, false) : rawName;
            VRCExpressionParameters.ValueType vt;
            if(!valueTypes.TryGetValue(pName, out vt)) return;
            ParamObservation obs = GetOrCreate(observations, pName);
            obs.HasStaticWriter = true;
            if(vt == VRCExpressionParameters.ValueType.Int) ObserveIntValue(val, obs);
            else if(vt == VRCExpressionParameters.ValueType.Float) ObserveFloatValue(val, obs, true);
        }

        private static void ScanPlayAudio(
            VRC_AnimatorPlayAudio audio,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(audio == null || audio.PlaybackOrder != VRC_AnimatorPlayAudio.Order.Parameter) return;
            if(string.IsNullOrEmpty(audio.ParameterName)) return;
            string pName = remap != null ? remap(remapContext, audio.ParameterName, false) : audio.ParameterName;
            VRCExpressionParameters.ValueType vt;
            if(!valueTypes.TryGetValue(pName, out vt)) return;
            ParamObservation obs = GetOrCreate(observations, pName);
            if(vt != VRCExpressionParameters.ValueType.Int || audio.Clips == null || audio.Clips.Length == 0)
            {
                obs.HasDynamicWriter = true;
                return;
            }
            int maxIdx = audio.Clips.Length - 1;
            if(maxIdx > 255) obs.HasOutOfByteIntEvidence = true;
            else if(maxIdx > obs.ObservedIntMax) obs.ObservedIntMax = maxIdx;
        }

        //------------------------------------------------------------------------------------------
        // AnimationClip Animator Parameter Curves (With Spline Overshoot Sampling!)

        private static void ScanAnimationClipParameterCurves(
            AnimationClip clip,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            GameObject remapContext,
            Func<GameObject, string, bool, string> remap)
        {
            if(clip == null) return;
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            if(bindings == null || bindings.Length == 0) return;

            for(int i = 0; i < bindings.Length; i++)
            {
                EditorCurveBinding b = bindings[i];
                if(b.type != typeof(Animator) || !string.IsNullOrEmpty(b.path) || string.IsNullOrEmpty(b.propertyName)) continue;
                string pName = remap != null ? remap(remapContext, b.propertyName, false) : b.propertyName;
                VRCExpressionParameters.ValueType vt;
                if(!valueTypes.TryGetValue(pName, out vt)) continue;

                ParamObservation obs = GetOrCreate(observations, pName);
                if(vt == VRCExpressionParameters.ValueType.Int)
                {
                    obs.HasDynamicWriter = true;
                    continue;
                }
                if(vt != VRCExpressionParameters.ValueType.Float) continue;

                obs.HasAnimClipCurveWriter = true;
                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                if(curve == null || curve.length == 0) continue;

                Keyframe[] keys = curve.keys;
                for(int k = 0; k < keys.Length; k++)
                {
                    ObserveFloatValue(keys[k].value, obs, false);
                    if(k + 1 < keys.Length)
                    {
                        float t0 = keys[k].time;
                        float t1 = keys[k + 1].time;
                        float span = t1 - t0;
                        if(span > 1e-5f)
                        {
                            // Sample 16 interior points to catch cubic Hermite spline overshoot (< 0 or > 1)
                            const int samples = 16;
                            for(int s = 1; s < samples; s++)
                            {
                                float sampleVal = curve.Evaluate(t0 + span * (s / (float)samples));
                                ObserveFloatValue(sampleVal, obs, false);
                            }
                        }
                    }
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Unmerged Editor Components Scanning (100% Pure Reflection: Modular Avatar & MenuStudio)

        private static void ScanUnmergedEditorComponents(
            GameObject avatarRoot,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            Func<GameObject, string, bool, string> remap)
        {
            Transform root = avatarRoot.transform;
            bool hasCandidateFloat = false;
            foreach(VRCExpressionParameters.ValueType vt in valueTypes.Values)
            {
                if(vt == VRCExpressionParameters.ValueType.Float) { hasCandidateFloat = true; break; }
            }

            // 1. ModularAvatarMergeAnimator
            Type maMergeType = VrcParamApi.MaMergeAnimatorType;
            if(maMergeType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(maMergeType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root)) continue;
                    var beh = c as Behaviour;
                    if(beh != null && !beh.enabled) continue;
                    var anim = VrcParamApi.ReadMember(c, "animator") as RuntimeAnimatorController;
                    if(anim != null)
                    {
                        ScanRuntimeController(anim, valueTypes, observations, null, null,
                        new HashSet<AnimationClip>(), hasCandidateFloat, c.gameObject, remap);
                    }
                }
            }

            // ModularAvatarMergeBlendTree (MA Merge Motion)
            Type maMotionType = VrcParamApi.MaMergeBlendTreeType;
            if(maMotionType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(maMotionType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root)) continue;
                    ScanMotion(VrcParamApi.ReadMember(c, "BlendTree") as Motion, null, valueTypes, observations, null, null,
                        new HashSet<BlendTree>(), new HashSet<AnimationClip>(), hasCandidateFloat, c.gameObject, remap);
                }
            }

            // 2. ModularAvatarMenuInstaller
            Type maInstallType = VrcParamApi.MaMenuInstallerType;
            if(maInstallType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(maInstallType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root)) continue;
                    var beh = c as Behaviour;
                    if(beh != null && !beh.enabled) continue;
                    var menu = VrcParamApi.ReadMember(c, "menuToAppend") as VRCExpressionsMenu;
                    if(menu != null)
                    {
                        var visited = new HashSet<VRCExpressionsMenu>();
                        ScanExpressionsMenu(menu, valueTypes, observations, visited, c.gameObject, remap);
                    }
                }
            }

            // 3. ModularAvatarMenuItem
            Type maItemType = VrcParamApi.MaMenuItemType;
            if(maItemType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(maItemType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root)) continue;
                    var beh = c as Behaviour;
                    if(beh != null && !beh.enabled) continue;
                    var ctrl = VrcParamApi.ReadMember(c, "Control") as VRCExpressionsMenu.Control;
                    if(ctrl == null) continue;
                    ScanMenuControl(ctrl, valueTypes, observations, c.gameObject, remap);
                    // With another source Modular Avatar ignores a menu asset that is still in the field.
                    if(ctrl.type == VRCExpressionsMenu.Control.ControlType.SubMenu && ctrl.subMenu != null
                        && string.Equals(VrcParamApi.ReadMember(c, "MenuSource")?.ToString(), "MenuAsset", StringComparison.Ordinal))
                        ScanExpressionsMenu(ctrl.subMenu, valueTypes, observations, new HashSet<VRCExpressionsMenu>(), c.gameObject, remap);

                    bool autoVal = VrcParamApi.ReadMember(c, "automaticValue") is bool av && av;
                    if(autoVal && ctrl.parameter != null && !string.IsNullOrEmpty(ctrl.parameter.name))
                    {
                        string pName = remap != null ? remap(c.gameObject, ctrl.parameter.name, false) : ctrl.parameter.name;
                        VRCExpressionParameters.ValueType vt;
                        if(valueTypes.TryGetValue(pName, out vt) && vt == VRCExpressionParameters.ValueType.Int)
                        {
                            GetOrCreate(observations, pName).HasAutoValueMenuItem = true;
                        }
                    }
                }
            }

            // 4. lilMCR Menu Studio: MacaronMenuCycle
            Type msCycleType = VrcParamApi.MsCycleType;
            if(msCycleType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(msCycleType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root) || !VrcParamApi.IsBehaviourActive(c, root)) continue;
                    string rawParam = VrcParamApi.ReadMember(c, "parameter") as string;
                    var states = VrcParamApi.ReadMember(c, "stateNames") as IList;
                    if(string.IsNullOrEmpty(rawParam) || states == null || states.Count < 2) continue;
                    string pName = remap != null ? remap(c.gameObject, rawParam, false) : rawParam;
                    VRCExpressionParameters.ValueType vt;
                    if(valueTypes.TryGetValue(pName, out vt) && vt == VRCExpressionParameters.ValueType.Int)
                    {
                        ParamObservation obs = GetOrCreate(observations, pName);
                        obs.HasStaticWriter = true;
                        ObserveIntValue(0f, obs);
                        ObserveIntValue(states.Count - 1, obs);
                    }
                }
            }

            // 5. lilMCR Menu Studio: MacaronMenuRadial
            Type msRadialType = VrcParamApi.MsRadialType;
            if(msRadialType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(msRadialType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root) || !VrcParamApi.IsBehaviourActive(c, root)) continue;
                    string rawParam = VrcParamApi.ReadMember(c, "parameter") as string;
                    if(string.IsNullOrEmpty(rawParam)) continue;
                    string pName = remap != null ? remap(c.gameObject, rawParam, false) : rawParam;
                    VRCExpressionParameters.ValueType vt;
                    if(!valueTypes.TryGetValue(pName, out vt) || vt != VRCExpressionParameters.ValueType.Float) continue;

                    ParamObservation obs = GetOrCreate(observations, pName);
                    obs.HasStaticWriter = true;
                    obs.HasContinuousRadialWriter = true;
                    object defObj = VrcParamApi.ReadMember(c, "defaultValue");
                    if(defObj is float defVal) ObserveFloatValue(defVal, obs, true);
                    ObserveFloatValue(0f, obs, true);
                    ObserveFloatValue(1f, obs, true);

                    // Inspect stepped ObjectActive drives so dense stepped radials are protected in Editor Estimate too
                    var drives = VrcParamApi.ReadMember(c, "drives") as IList;
                    if(drives != null)
                    {
                        for(int di = 0; di < drives.Count; di++)
                        {
                            object d = drives[di];
                            if(d == null) continue;
                            object kindObj = VrcParamApi.ReadMember(d, "kind");
                            if(kindObj == null || !string.Equals(kindObj.ToString(), "ObjectActive", StringComparison.Ordinal)) continue;
                            var keys = VrcParamApi.ReadMember(d, "keys") as IList;
                            if(keys == null || keys.Count < 2) continue;
                            for(int ki = 0; ki < keys.Count; ki++)
                            {
                                object tObj = VrcParamApi.ReadMember(keys[ki], "time");
                                if(tObj is float kt) ParamObservation.AddUniqueFloat(obs.SteppedMotionTimeKeys, Mathf.Clamp01(kt));
                            }
                        }
                    }
                }
            }

            // 6. lilMCR Menu Studio: MacaronMenuPuppet (2D stick -> [-1, 1] negative!)
            Type msPuppetType = VrcParamApi.MsPuppetType;
            if(msPuppetType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(msPuppetType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root) || !VrcParamApi.IsBehaviourActive(c, root)) continue;
                    string px = VrcParamApi.ReadMember(c, "parameterX") as string;
                    string py = VrcParamApi.ReadMember(c, "parameterY") as string;
                    MarkPuppetAxis(px, c.gameObject, valueTypes, observations, remap);
                    MarkPuppetAxis(py, c.gameObject, valueTypes, observations, remap);
                }
            }

            // 7. lilMCR Menu Studio: MacaronMenuSnapshot
            Type msSnapType = VrcParamApi.MsSnapshotType;
            if(msSnapType != null)
            {
                foreach(Component c in avatarRoot.GetComponentsInChildren(msSnapType, true))
                {
                    if(c == null || VrcParamApi.IsEditorOnly(c.transform, root) || !VrcParamApi.IsBehaviourActive(c, root)) continue;
                    var vals = VrcParamApi.ReadMember(c, "values") as IList;
                    if(vals == null) continue;
                    for(int i = 0; i < vals.Count; i++)
                    {
                        object entry = vals[i];
                        if(entry == null) continue;
                        string rawParam = VrcParamApi.ReadMember(entry, "parameter") as string;
                        object valObj = VrcParamApi.ReadMember(entry, "value");
                        if(string.IsNullOrEmpty(rawParam) || !(valObj is float fv)) continue;
                        RecordDriverStaticSet(rawParam, fv, valueTypes, observations, c.gameObject, remap);
                    }
                }
            }
        }

        private static void MarkPuppetAxis(
            string rawParam,
            GameObject contextGo,
            Dictionary<string, VRCExpressionParameters.ValueType> valueTypes,
            Dictionary<string, ParamObservation> observations,
            Func<GameObject, string, bool, string> remap)
        {
            if(string.IsNullOrEmpty(rawParam)) return;
            string pName = remap != null ? remap(contextGo, rawParam, false) : rawParam;
            VRCExpressionParameters.ValueType vt;
            if(!valueTypes.TryGetValue(pName, out vt)) return;
            ParamObservation obs = GetOrCreate(observations, pName);
            obs.HasStaticWriter = true;
            if(vt == VRCExpressionParameters.ValueType.Int) obs.HasPuppetIntBinding = true;
            else if(vt == VRCExpressionParameters.ValueType.Float)
            {
                obs.HasNegativeEvidence = true;
                obs.HasContinuousRadialWriter = true;
            }
        }
    }
}
