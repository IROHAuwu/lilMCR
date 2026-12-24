using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace liltoon_MCR
{
    /// <summary>
    /// Three-stage estimate of synced parameter cost (Original -&gt; Native Variable Bit Width -&gt; Optional Turn-taking)
    /// and Inspector bar chart with per-parameter optimization breakdown.
    /// Reads the avatar's Expression Parameters plus NDMF ParameterInfo (Modular Avatar / MenuStudio / other NDMF plugins),
    /// applying MA parameter remappings and advanced overrides via pure reflection.
    /// </summary>
    public static class MacaronParamEstimate
    {
        public enum LastMode
        {
            None = 0,
            Native = 1,
            NativeOver = 2,
            TimeDivision = 3,
            Hybrid = 4
        }

        public sealed class Result
        {
            public int Limit;
            public int Before, AfterNative, After;
            public int NumberBits, BoolBits, UnnamedBits;       // before
            public int NativeNumberBits, NativeSavedBits;       // after native
            public int OptimizedInts, OptimizedFloats;
            public int CompressedNumbers, CompressedBools;      // parameters that take turns
            public int CompressedNumberBits;
            public int Steps, AddedBits;
            public int PreviewFallbackAfter, PreviewFallbackSteps;
            public bool NativeSupported;
            public bool NativeEnabled;
            public bool FallbackEnabled;
            public bool HasVrcFury;
            public bool HasOtherVrcFury;
            public int VrcFuryFullControllers;
            public bool FromTools;                              // NDMF parameter info was read
            internal readonly List<MacaronParamRangeAnalyzer.ParamDecision> Decisions =
                new List<MacaronParamRangeAnalyzer.ParamDecision>();
            internal readonly Dictionary<string, string> ParamSources =
                new Dictionary<string, string>(StringComparer.Ordinal);

            public bool Over { get { return Before > Limit; } }
            public bool NativeOver { get { return AfterNative > Limit; } }
            public bool Compresses { get { return Steps > 0; } }
        }

        private sealed class SyncedEntry
        {
            public VRCExpressionParameters.ValueType ValueType;
            public int BitWidth;
            public int RawBitWidth;
            public bool Signed;
            public float DefaultValue;
            public bool HasCustomLerp;
            public int DuplicateCount = 1;
            public string Source = "Avatar";
        }

        //------------------------------------------------------------------------------------------
        // Estimate

        public static Result Estimate(GameObject avatar, MacaronParamCompressor settings)
        {
            var r = new Result
            {
                Limit = VRCExpressionParameters.MAX_PARAMETER_COST,
                NativeSupported = VrcParamApi.SupportsNativeVariableWidth,
                NativeEnabled = settings == null || settings.useNativeVariableWidth,
                FallbackEnabled = settings == null || settings.allowTimeDivisionFallback
            };
            if(avatar == null) return r;

            r.HasVrcFury = VrcParamApi.HasActiveVrcFuryComponent(avatar);

            var synced = new Dictionary<string, SyncedEntry>(StringComparer.Ordinal);
            VRCAvatarDescriptor descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            VRCExpressionParameters own = descriptor != null ? descriptor.expressionParameters : null;
            // Modular Avatar starts from the SDK's default asset when the avatar has none; its parameters count too.
            if(own == null && VrcParamApi.MaMergeAnimatorType != null)
                own = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(AssetDatabase.GUIDToAssetPath("03a6d797deb62f0429471c4e17ea99a7"));
            if(own != null && own.parameters != null)
            {
                for(int i = 0; i < own.parameters.Length; i++)
                {
                    VRCExpressionParameters.Parameter p = own.parameters[i];
                    if(p == null || !p.networkSynced) continue;
                    int bw = VrcParamApi.ReadBitWidth(p);
                    if(string.IsNullOrEmpty(p.name))
                    {
                        r.UnnamedBits += bw;
                        continue;
                    }
                    SyncedEntry existing;
                    if(synced.TryGetValue(p.name, out existing))
                    {
                        if(existing.ValueType == p.valueType) existing.DuplicateCount++;
                        else r.UnnamedBits += bw; // unmatched duplicate still counted by CalcTotalCost()
                        continue;
                    }
                    synced[p.name] = new SyncedEntry
                    {
                        ValueType = p.valueType,
                        BitWidth = bw,
                        RawBitWidth = VrcParamApi.ReadRawBitWidth(p),
                        Signed = VrcParamApi.IsSigned(p),
                        DefaultValue = p.defaultValue,
                        HasCustomLerp = VrcParamApi.HasCustomLerp(p),
                        DuplicateCount = 1
                    };
                }
            }

            r.FromTools = AddToolParameters(avatar, synced);

            int vfFcCount;
            bool vfOther;
            VrcParamApi.CollectVrcFuryFullControllerParams(avatar,
                (pName, vt, bw, rawBw, signed, defVal, customLerp) =>
                {
                    if(string.IsNullOrEmpty(pName) || synced.ContainsKey(pName)) return;
                    synced[pName] = new SyncedEntry
                    {
                        ValueType = vt,
                        BitWidth = bw,
                        RawBitWidth = rawBw,
                        Signed = signed,
                        DefaultValue = defVal,
                        HasCustomLerp = customLerp,
                        DuplicateCount = 1,
                        Source = "VF"
                    };
                },
                out vfFcCount, out vfOther);
            r.VrcFuryFullControllers = vfFcCount;
            r.HasOtherVrcFury = vfOther;
            if(vfFcCount > 0 || vfOther) r.HasVrcFury = true;

            foreach(KeyValuePair<string, SyncedEntry> kv in synced)
            {
                SyncedEntry e = kv.Value;
                r.ParamSources[kv.Key] = e.Source;
                int totalEntryBits = e.BitWidth * Math.Max(1, e.DuplicateCount);
                if(e.ValueType == VRCExpressionParameters.ValueType.Bool) r.BoolBits += totalEntryBits;
                else r.NumberBits += totalEntryBits;
            }

            r.Before = r.NumberBits + r.BoolBits + r.UnnamedBits;
            r.AfterNative = r.Before;
            r.After = r.Before;
            r.NativeNumberBits = r.NumberBits;
            if(r.Before <= r.Limit) return r;

            MacaronParamCompressorPass.Settings filter = MacaronParamCompressorPass.Settings.From(settings);
            int maxSteps = filter != null ? filter.maxSyncSteps : 8;

            // Stage 2: Native variable bit width simulation (SDK >= 3.10.6 & enabled)
            Dictionary<string, MacaronParamRangeAnalyzer.ParamDecision> decisionMap = null;
            if(r.NativeSupported && r.NativeEnabled)
            {
                var specs = new List<MacaronParamRangeAnalyzer.ParamSpec>(synced.Count);
                foreach(KeyValuePair<string, SyncedEntry> kv in synced)
                {
                    SyncedEntry e = kv.Value;
                    specs.Add(new MacaronParamRangeAnalyzer.ParamSpec
                    {
                        Name = kv.Key,
                        ValueType = e.ValueType,
                        OriginalBitWidth = e.BitWidth,
                        RawBitWidth = e.RawBitWidth,
                        OriginalSigned = e.Signed,
                        DefaultValue = e.DefaultValue,
                        HasCustomLerp = e.HasCustomLerp,
                        DuplicateCount = e.DuplicateCount
                    });
                }

                var remapCache = new Dictionary<GameObject, Dictionary<(string, bool), string>>();
                MacaronParamRangeAnalyzer.NativePlan nativePlan = MacaronParamRangeAnalyzer.AnalyzeAndPlan(
                    avatar,
                    descriptor,
                    r.Before,
                    specs,
                    filter,
                    null,
                    true,
                    (go, rawName, isPrefix) => RemapParameterName(go, rawName, isPrefix, remapCache));

                r.AfterNative = nativePlan.AfterNativeBits;
                r.NativeSavedBits = Math.Max(0, r.Before - nativePlan.AfterNativeBits);
                r.NativeNumberBits = Math.Max(0, r.NumberBits - r.NativeSavedBits);
                r.OptimizedInts = nativePlan.OptimizedIntCount;
                r.OptimizedFloats = nativePlan.OptimizedFloatCount;
                r.Decisions.AddRange(nativePlan.Decisions);
                decisionMap = nativePlan.DecisionByName;
                r.After = r.AfterNative;
                if(r.AfterNative <= r.Limit) return r;
            }

            // Stage 3: Time-division simulation (active when < 3.10.6, native disabled+fallback, or fallback enabled;
            // also computed as a preview estimate when SDK >= 3.10.6 native is still over limit with fallback off).
            bool tdmActive = !r.NativeSupported || r.FallbackEnabled;
            var numbers = new List<VRCExpressionParameters.Parameter>();
            var bools = new List<VRCExpressionParameters.Parameter>();
            foreach(KeyValuePair<string, SyncedEntry> kv in synced)
            {
                SyncedEntry e = kv.Value;
                int effBits = e.BitWidth;
                bool effSigned = e.Signed;
                MacaronParamRangeAnalyzer.ParamDecision dec;
                if(decisionMap != null && decisionMap.TryGetValue(kv.Key, out dec) && dec.Optimized)
                {
                    effBits = dec.TargetBitWidth;
                    effSigned = dec.TargetSigned;
                }
                if((e.ValueType == VRCExpressionParameters.ValueType.Int && effSigned)
                    || MacaronParamCompressorPass.IsExcluded(kv.Key, e.ValueType, filter)) continue;
                VRCExpressionParameters.Parameter p = MacaronParamCompressorPass.CreateEstimateParam(kv.Key, e.ValueType, effBits, effSigned);
                if(e.ValueType == VRCExpressionParameters.ValueType.Bool) bools.Add(p);
                else numbers.Add(p);
            }

            MacaronParamCompressorPass.Plan tdmPlan = MacaronParamCompressorPass.ChoosePlan(numbers, bools, r.AfterNative, r.Limit, maxSteps);
            if(tdmPlan == null) return r;

            if(tdmActive)
            {
                r.CompressedNumbers = tdmPlan.Numbers.Count;
                r.CompressedBools = tdmPlan.Bools.Count;
                int compNumBits = 0;
                for(int i = 0; i < tdmPlan.Numbers.Count; i++) compNumBits += MacaronParamCompressorPass.ParamBitCost(tdmPlan.Numbers[i]);
                r.CompressedNumberBits = compNumBits;
                r.Steps = tdmPlan.StateCount;
                r.AddedBits = tdmPlan.Added;
                r.After = r.AfterNative - tdmPlan.Saved;
            }
            else
            {
                r.PreviewFallbackAfter = r.AfterNative - tdmPlan.Saved;
                r.PreviewFallbackSteps = tdmPlan.StateCount;
            }
            return r;
        }

        //------------------------------------------------------------------------------------------
        // NDMF ParameterInfo Reflection (supports GetParametersForObject + GetParameterRemappingsAt)

        private static bool infoLookedUp;
        private static object infoForUI;
        private static MethodInfo infoForObject;
        private static MethodInfo infoRemappingsAt;

        private static void EnsureNdmfInfo()
        {
            if(infoLookedUp) return;
            infoLookedUp = true;
            try
            {
                Type t = null;
                foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    t = a.GetType("nadena.dev.ndmf.ParameterInfo", false);
                    if(t != null) break;
                }
                if(t == null) return;

                FieldInfo forUIField = t.GetField("ForUI", BindingFlags.Public | BindingFlags.Static);
                PropertyInfo forUIProp = forUIField == null ? t.GetProperty("ForUI", BindingFlags.Public | BindingFlags.Static) : null;
                infoForUI = forUIField != null ? forUIField.GetValue(null) : forUIProp != null ? forUIProp.GetValue(null) : null;

                foreach(MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    System.Reflection.ParameterInfo[] ps = m.GetParameters();
                    if(m.Name == "GetParametersForObject" && infoForObject == null && ps.Length >= 1 && ps[0].ParameterType == typeof(GameObject))
                    {
                        infoForObject = m;
                    }
                    else if(m.Name == "GetParameterRemappingsAt" && infoRemappingsAt == null && ps.Length == 1 && ps[0].ParameterType == typeof(GameObject))
                    {
                        infoRemappingsAt = m;
                    }
                }
            }
            catch(Exception)
            {
                infoForUI = null;
                infoForObject = null;
                infoRemappingsAt = null;
            }
        }

        private static string RemapParameterName(
            GameObject contextGo,
            string rawName,
            bool isPhysBonePrefix,
            Dictionary<GameObject, Dictionary<(string, bool), string>> cache)
        {
            if(contextGo == null || string.IsNullOrEmpty(rawName)) return rawName;
            EnsureNdmfInfo();
            if(infoForUI == null || infoRemappingsAt == null) return rawName;

            Dictionary<(string, bool), string> map;
            if(!cache.TryGetValue(contextGo, out map))
            {
                map = new Dictionary<(string, bool), string>();
                cache[contextGo] = map;
                try
                {
                    var dict = infoRemappingsAt.Invoke(infoForUI, new object[] { contextGo }) as IDictionary;
                    if(dict != null)
                    {
                        foreach(DictionaryEntry entry in dict)
                        {
                            if(entry.Key == null || entry.Value == null) continue;
                            object nsObj = Member(entry.Key, "Item1");
                            string orig = Member(entry.Key, "Item2") as string;
                            string mapped = Member(entry.Value, "ParameterName") as string;
                            if(string.IsNullOrEmpty(orig) || string.IsNullOrEmpty(mapped)) continue;
                            bool prefixNs = nsObj != null && string.Equals(nsObj.ToString(), "PhysBonesPrefix", StringComparison.Ordinal);
                            map[(orig, prefixNs)] = mapped;
                        }
                    }
                }
                catch(Exception) { }
            }

            string result;
            if(map.TryGetValue((rawName, isPhysBonePrefix), out result)) return result;
            return rawName;
        }

        private static bool AddToolParameters(GameObject avatar, Dictionary<string, SyncedEntry> synced)
        {
            EnsureNdmfInfo();
            if(infoForUI == null || infoForObject == null) return false;

            try
            {
                object[] args = new object[infoForObject.GetParameters().Length];
                args[0] = avatar;
                IEnumerable list = infoForObject.Invoke(infoForUI, args) as IEnumerable;
                if(list == null) return false;
                foreach(object p in list)
                {
                    if(p == null) continue;
                    object ns = Member(p, "Namespace");
                    if(ns != null && ns.ToString() != "Animator") continue;
                    if(Member(p, "IsPrefix") is bool prefix && prefix) continue;
                    if(Member(p, "IsAnimatorOnly") is bool animatorOnly && animatorOnly) continue;
                    if(!(Member(p, "WantSynced") is bool want) || !want) continue;
                    string name = Member(p, "EffectiveName") as string;
                    if(string.IsNullOrEmpty(name)) continue;
                    object type = Member(p, "ParameterType");
                    if(type == null) continue;
                    VRCExpressionParameters.ValueType vt;
                    switch(type.ToString())
                    {
                        case "Bool": vt = VRCExpressionParameters.ValueType.Bool; break;
                        case "Int": vt = VRCExpressionParameters.ValueType.Int; break;
                        case "Float": vt = VRCExpressionParameters.ValueType.Float; break;
                        default: continue;
                    }

                    int? providedBitWidth = null;
                    if(vt != VRCExpressionParameters.ValueType.Bool)
                    {
                        object bwObj = Member(p, "NumericBitWidth");
                        if(bwObj is int bw && bw > 0) providedBitWidth = Mathf.Clamp(bw, VrcParamApi.MinBitWidth, VrcParamApi.MaxBitWidth);
                    }
                    bool? providedSigned = null;
                    if(vt != VRCExpressionParameters.ValueType.Bool)
                    {
                        object signObj = Member(p, "Signedness");
                        if(signObj != null) providedSigned = string.Equals(signObj.ToString(), "Signed", StringComparison.Ordinal);
                    }
                    bool providedCustomLerp = Member(p, "LerpDuration") != null;
                    object defObj = Member(p, "DefaultValue");
                    float? providedDefault = defObj is float df ? (float?)df : null;

                    SyncedEntry existing;
                    if(synced.TryGetValue(name, out existing))
                    {
                        // Reflect Modular Avatar overrides on existing Expression Parameters (RenameParametersHook.ResolveParameter).
                        if(existing.ValueType == vt && vt != VRCExpressionParameters.ValueType.Bool)
                        {
                            if(providedBitWidth.HasValue && providedBitWidth.Value != VrcParamApi.DefaultNumericBitWidth)
                            {
                                existing.BitWidth = providedBitWidth.Value;
                                existing.RawBitWidth = providedBitWidth.Value;
                            }
                            if(providedSigned.HasValue)
                            {
                                bool typeDefaultSigned = vt == VRCExpressionParameters.ValueType.Float;
                                if(providedSigned.Value != typeDefaultSigned) existing.Signed = providedSigned.Value;
                            }
                            if(providedCustomLerp) existing.HasCustomLerp = true;
                        }
                    }
                    else
                    {
                        int bitWidth = vt == VRCExpressionParameters.ValueType.Bool ? 1
                            : (providedBitWidth ?? VrcParamApi.DefaultNumericBitWidth);
                        bool defaultSigned = vt == VRCExpressionParameters.ValueType.Float;
                        bool signed = vt == VRCExpressionParameters.ValueType.Bool ? false : (providedSigned ?? defaultSigned);
                        synced[name] = new SyncedEntry
                        {
                            ValueType = vt,
                            BitWidth = bitWidth,
                            RawBitWidth = bitWidth,
                            Signed = signed,
                            DefaultValue = providedDefault ?? 0f,
                            HasCustomLerp = providedCustomLerp,
                            DuplicateCount = 1,
                            Source = "MA"
                        };
                    }
                }
                return true;
            }
            catch(Exception)
            {
                return false;
            }
        }

        private static object Member(object o, string name)
        {
            Type t = o.GetType();
            PropertyInfo prop = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if(prop != null) return prop.GetValue(o);
            FieldInfo field = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            return field != null ? field.GetValue(o) : null;
        }

        //------------------------------------------------------------------------------------------
        // Result of the last upload (written by the build pass, per avatar name)

        private const string LastKey = "lilMCR.ParamCompressor.Last/";

        public static void RecordLast(string avatarName, int before, int after)
        {
            RecordLast(avatarName, before, before, after, before == after ? LastMode.None : LastMode.TimeDivision);
        }

        public static void RecordLast(string avatarName, int before, int afterNative, int afterFinal, LastMode mode)
        {
            if(string.IsNullOrEmpty(avatarName)) return;
            EditorPrefs.SetString(LastKey + CleanName(avatarName), before + "," + afterNative + "," + afterFinal + "," + (int)mode);
        }

        public static bool TryGetLast(GameObject avatar, out int before, out int after)
        {
            int afterNative;
            LastMode mode;
            return TryGetLast(avatar, out before, out afterNative, out after, out mode);
        }

        public static bool TryGetLast(GameObject avatar, out int before, out int afterNative, out int afterFinal, out LastMode mode)
        {
            before = afterNative = afterFinal = 0;
            mode = LastMode.None;
            if(avatar == null) return false;
            string s = EditorPrefs.GetString(LastKey + CleanName(avatar.name), "");
            if(string.IsNullOrEmpty(s)) return false;
            string[] parts = s.Split(',');
            if(parts.Length == 4
                && int.TryParse(parts[0], out before)
                && int.TryParse(parts[1], out afterNative)
                && int.TryParse(parts[2], out afterFinal)
                && int.TryParse(parts[3], out int m))
            {
                mode = Enum.IsDefined(typeof(LastMode), m) ? (LastMode)m : LastMode.None;
                return true;
            }
            // Backward compatibility with legacy 2-field format "before,after"
            if(parts.Length == 2 && int.TryParse(parts[0], out before) && int.TryParse(parts[1], out afterFinal))
            {
                afterNative = before;
                mode = before == afterFinal ? LastMode.None : LastMode.TimeDivision;
                return true;
            }
            return false;
        }

        private static string CleanName(string name)
        {
            const string clone = "(Clone)";
            name = name.Trim();
            while(name.EndsWith(clone, StringComparison.Ordinal)) name = name.Substring(0, name.Length - clone.Length).TrimEnd();
            return name;
        }

        //------------------------------------------------------------------------------------------
        // Chart (Three-Stage Bar Visualization + Collapsible Parameter Breakdown)

        private static readonly Color NumberColor = new Color(0.33f, 0.60f, 0.90f);
        private static readonly Color BoolColor = new Color(0.98f, 0.70f, 0.30f);
        private static readonly Color NativeSavedColor = new Color(0.28f, 0.74f, 0.48f, 0.65f);
        private static readonly Color SyncColor = new Color(0.62f, 0.48f, 0.86f);
        private static readonly Color LimitColor = new Color(0.90f, 0.25f, 0.25f);

        private static GameObject cachedAvatar;
        private static int cachedFingerprint;
        private static Result cached;
        private static bool showDetails;

        private static int ComputeSettingsFingerprint(MacaronParamCompressor s)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (VrcParamApi.SupportsNativeVariableWidth ? 1 : 0);
                if(s == null) return h * 31;
                h = h * 31 + (s.useNativeVariableWidth ? 1 : 0);
                h = h * 31 + (s.optimizeFloatBitWidth ? 1 : 0);
                h = h * 31 + s.minFloatBitWidth;
                h = h * 31 + (s.allowTimeDivisionFallback ? 1 : 0);
                h = h * 31 + s.maxSyncSteps;
                h = h * 31 + (s.excludeBools ? 1 : 0);
                h = h * 31 + (s.excludeInts ? 1 : 0);
                h = h * 31 + (s.excludeFloats ? 1 : 0);
                h = HashStringArray(h, s.excludedNames);
                h = HashStringArray(h, s.excludedPrefixes);
                h = HashStringArray(h, s.excludedSuffixes);
                return h;
            }
        }

        private static int HashStringArray(int h, string[] arr)
        {
            unchecked
            {
                if(arr == null) return h * 31;
                h = h * 31 + arr.Length;
                for(int i = 0; i < arr.Length; i++)
                {
                    h = h * 31 + (arr[i] != null ? StringComparer.Ordinal.GetHashCode(arr[i]) : 0);
                }
                return h;
            }
        }

        /// <summary>The avatar may have changed since the last estimate: the next Cached call calculates it again.</summary>
        internal static void Invalidate()
        {
            cached = null;
        }

        public static Result Cached(GameObject avatar, MacaronParamCompressor settings, bool refresh)
        {
            int fp = ComputeSettingsFingerprint(settings);
            bool stale = cached == null || cachedAvatar != avatar || cachedFingerprint != fp;
            if(!refresh && stale && cached != null && cachedAvatar == avatar && EditorGUIUtility.editingTextField)
                return cached;
            if(refresh || stale)
            {
                cachedAvatar = avatar;
                cachedFingerprint = fp;
                cached = Estimate(avatar, settings);
            }
            return cached;
        }

        /// <summary>Draws the three-stage estimate chart with recalculate button. Returns true when refresh requested.</summary>
        public static bool DrawChart(GameObject avatar, Result r)
        {
            return DrawChart(avatar, r, null);
        }

        /// <summary>Draws the three-stage estimate chart with recalculate button and optional per-parameter quick exclude.</summary>
        public static bool DrawChart(GameObject avatar, Result r, MacaronParamCompressor compressor)
        {
            bool refresh = false;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(ML.T("參數使用量（預估）"), EditorStyles.boldLabel);
                    if(GUILayout.Button(ML.T("重新計算"), EditorStyles.miniButton, GUILayout.Width(90f))) refresh = true;
                }

                float scale = Mathf.Max(Mathf.Max(r.Before, Math.Max(r.AfterNative, r.After)), r.Limit) * 1.08f;

                if(r.NativeSupported)
                {
                    // Row 1: Original
                    Bar(ML.T("原始"), r.Before, r.Limit, scale, r.NumberBits + r.UnnamedBits, r.BoolBits, 0, 0);

                    // Row 2: Native variable bit width (0 latency)
                    if(r.NativeEnabled)
                    {
                        Bar(ML.T("原生位元 (0延遲)"), r.AfterNative, r.Limit, scale, r.NativeNumberBits + r.UnnamedBits, r.BoolBits, 0, r.NativeSavedBits);
                    }
                    else
                    {
                        InfoRow(ML.T("原生位元 (0延遲)"), ML.T("（已停用）"));
                    }

                    // Row 3: Optional time-division fallback
                    if(!r.Over)
                    {
                        InfoRow(ML.T("時分壓縮 (選用)"), ML.T("（未啟用：參數未超過上限）"));
                    }
                    else if(r.NativeEnabled && !r.NativeOver)
                    {
                        InfoRow(ML.T("時分壓縮 (選用)"), ML.T("（未啟用：原生最佳化已符合 256 bit 上限）"));
                    }
                    else if(r.FallbackEnabled && r.Compresses)
                    {
                        int afterNumbers = Math.Max(0, r.NativeNumberBits + r.UnnamedBits - r.CompressedNumberBits);
                        int afterBools = Math.Max(0, r.BoolBits - r.CompressedBools);
                        Bar(ML.T("時分壓縮 (選用)"), r.After, r.Limit, scale, afterNumbers, afterBools, r.AddedBits, 0);
                    }
                    else if(!r.FallbackEnabled)
                    {
                        string offText = r.PreviewFallbackSteps > 0
                            ? ML.F("（已停用；若啟用預估 ~{0} bit / {1} 次輪流）", r.PreviewFallbackAfter, r.PreviewFallbackSteps)
                            : ML.T("（已停用：需勾選退回時分壓縮）");
                        InfoRow(ML.T("時分壓縮 (選用)"), offText);
                    }
                    else
                    {
                        int afterNumbers = Math.Max(0, r.NativeNumberBits + r.UnnamedBits - r.CompressedNumberBits);
                        int afterBools = Math.Max(0, r.BoolBits - r.CompressedBools);
                        Bar(ML.T("時分壓縮 (選用)"), r.After, r.Limit, scale, afterNumbers, afterBools, r.Compresses ? r.AddedBits : 0, 0);
                    }
                }
                else
                {
                    // Legacy SDK < 3.10.6: two-row bar
                    int afterNumbers = Math.Max(0, r.NumberBits + r.UnnamedBits - r.CompressedNumberBits);
                    int afterBools = Math.Max(0, r.BoolBits - r.CompressedBools);
                    Bar(ML.T("壓縮前"), r.Before, r.Limit, scale, r.NumberBits + r.UnnamedBits, r.BoolBits, 0, 0);
                    Bar(ML.T("壓縮後"), r.After, r.Limit, scale, afterNumbers, afterBools, r.Compresses ? r.AddedBits : 0, 0);
                }

                using(new EditorGUILayout.HorizontalScope())
                {
                    Legend(NumberColor, "Int / Float");
                    Legend(BoolColor, "Bool");
                    if(r.NativeSupported) Legend(NativeSavedColor, ML.T("原生省下"));
                    if(EditorGUIUtility.currentViewWidth < 420f)
                    {
                        // Too wide for one line in some languages.
                        GUILayout.EndHorizontal();
                        GUILayout.BeginHorizontal();
                    }
                    Legend(SyncColor, ML.T("輪流同步用"));
                    Legend(LimitColor, ML.T("上限") + " " + r.Limit);
                    GUILayout.FlexibleSpace();
                }

                EditorGUILayout.LabelField(BuildSummaryMessage(r), EditorStyles.wordWrappedLabel);

                int lastBefore, lastNative, lastFinal;
                LastMode lastMode;
                if(TryGetLast(avatar, out lastBefore, out lastNative, out lastFinal, out lastMode))
                {
                    string lastText;
                    if(lastMode == LastMode.Native || lastMode == LastMode.NativeOver)
                        lastText = ML.F("上次上傳：{0} → 原生 {1} bit", lastBefore, lastFinal);
                    else if(lastMode == LastMode.Hybrid)
                        lastText = ML.F("上次上傳：{0} → 原生 {1} → 時分 {2} bit", lastBefore, lastNative, lastFinal);
                    else
                        lastText = ML.F("上次上傳：{0} → {1} bit", lastBefore, lastFinal);
                    EditorGUILayout.LabelField(lastText, EditorStyles.miniLabel);
                }

                EditorGUILayout.LabelField(ML.T(r.FromTools
                    ? "預估值：依角色的 Expression Parameters 與 Modular Avatar 等工具提供的參數計算，實際以上傳時為準。"
                    : "預估值：只計算角色的 Expression Parameters 檔案（無法讀取其他工具的參數），實際以上傳時為準。"), EditorStyles.wordWrappedMiniLabel);

                if(r.HasVrcFury)
                {
                    string vfNote = r.VrcFuryFullControllers > 0 && !r.HasOtherVrcFury
                        ? ML.T("偵測到 VRCFury Full Controller：已於預估中納入其參數檔，最終結果以上傳時為準。")
                        : ML.T("偵測到 VRCFury 元件：Full Controller 參數已納入預估，其餘動態產生的 Toggle／SPS 參數將於實際上傳時自動納入處理。");
                    EditorGUILayout.LabelField(vfNote, EditorStyles.wordWrappedMiniLabel);
                }

                if(r.NativeSupported && r.Decisions.Count > 0)
                {
                    if(DrawDetailsFoldout(r, compressor)) refresh = true;
                }
            }
            return refresh;
        }

        private static string BuildSummaryMessage(Result r)
        {
            if(!r.Over) return ML.T("沒有超過上限：上傳時不會壓縮。");

            if(r.NativeSupported)
            {
                if(r.NativeEnabled && !r.NativeOver)
                {
                    return ML.F("官方原生可變位元已將 {0} 個 Int、{1} 個 Float 最佳化（省 {2} bit，0 延遲）。",
                        r.OptimizedInts, r.OptimizedFloats, r.NativeSavedBits);
                }
                if(r.NativeEnabled && r.NativeOver && !r.FallbackEnabled)
                {
                    int over = r.AfterNative - r.Limit;
                    if(r.PreviewFallbackSteps > 0)
                    {
                        return ML.F("原生最佳化後仍超出 {0} bit；若要對剩餘量補壓，可勾選下方「超標時允許退回時分壓縮」（預估可壓至 ~{1} bit / {2} 次輪流），並請先閱讀警語。",
                            over, r.PreviewFallbackAfter, r.PreviewFallbackSteps);
                    }
                    return ML.F("原生可變位元已最佳化至 {0} / {1} bit（仍超出 {2} bit）。目前已停用退回時分壓縮；請刪減參數、調低 Float 最低位元，或重新勾選「超標時允許退回時分壓縮」。",
                        r.AfterNative, r.Limit, over);
                }
                if(!r.NativeEnabled && !r.FallbackEnabled)
                {
                    return ML.T("官方原生可變位元與退回時分壓縮皆已停用：上傳時不會壓縮。");
                }
                if(r.After > r.Limit)
                {
                    return ML.T("壓縮後仍超過上限，請刪減一些選單或開關，或調高「最多輪流次數」。");
                }
                if(r.NativeEnabled && r.NativeSavedBits > 0)
                {
                    return ML.F("官方原生先省下 {0} bit，再將剩餘 {1} 個 Int/Float、{2} 個 Bool 分 {3} 次輪流同步。",
                        r.NativeSavedBits, r.CompressedNumbers, r.CompressedBools, r.Steps);
                }
                return ML.F("{0} 個 Int/Float、{1} 個 Bool 會分 {2} 次輪流同步。", r.CompressedNumbers, r.CompressedBools, r.Steps);
            }

            if(r.After > r.Limit) return ML.T("壓縮後仍超過上限，請刪減一些選單或開關，或調高「最多輪流次數」。");
            return ML.F("{0} 個 Int/Float、{1} 個 Bool 會分 {2} 次輪流同步。", r.CompressedNumbers, r.CompressedBools, r.Steps);
        }

        private static bool DrawDetailsFoldout(Result r, MacaronParamCompressor compressor)
        {
            int optCount = 0;
            int skipCount = 0;
            for(int i = 0; i < r.Decisions.Count; i++)
            {
                MacaronParamRangeAnalyzer.ParamDecision d = r.Decisions[i];
                if(d.Optimized) optCount++;
                else if(d.ValueType != VRCExpressionParameters.ValueType.Bool) skipCount++;
            }
            if(optCount == 0 && skipCount == 0) return false;

            showDetails = EditorGUILayout.Foldout(showDetails, ML.F("參數最佳化明細（已縮減 {0}、保留 {1}）", optCount, skipCount), true);
            if(!showDetails) return false;

            bool changed = false;
            bool editable = compressor != null && !EditorUtility.IsPersistent(compressor);
            EditorGUI.indentLevel++;
            for(int i = 0; i < r.Decisions.Count; i++)
            {
                MacaronParamRangeAnalyzer.ParamDecision d = r.Decisions[i];
                if(!d.Optimized) continue;
                if(DrawDetailRow(r, d, compressor, editable, true)) changed = true;
            }
            for(int i = 0; i < r.Decisions.Count; i++)
            {
                MacaronParamRangeAnalyzer.ParamDecision d = r.Decisions[i];
                if(d.Optimized || d.ValueType == VRCExpressionParameters.ValueType.Bool) continue;
                if(DrawDetailRow(r, d, compressor, editable, false)) changed = true;
            }
            EditorGUI.indentLevel--;
            return changed;
        }

        private static bool DrawDetailRow(
            Result r,
            MacaronParamRangeAnalyzer.ParamDecision d,
            MacaronParamCompressor compressor,
            bool editable,
            bool optimized)
        {
            string src;
            if(!r.ParamSources.TryGetValue(d.Name, out src) || string.IsNullOrEmpty(src)) src = "Avatar";
            bool isSyntheticVf = d.Name.StartsWith("VF_fc/", StringComparison.Ordinal);
            string displayName = isSyntheticVf ? d.Name.Substring(d.Name.LastIndexOf('/') + 1) + " (VF local)" : d.Name;
            string line = optimized
                ? "✓ [" + src + "] " + displayName + "  (" + d.Reason + ")"
                : "– [" + src + "] " + displayName + "  [" + d.OriginalBitWidth + "b] " + d.Reason;

            bool manuallyExcluded = editable && ContainsExactName(compressor.excludedNames, d.Name);
            bool canToggle = editable && !isSyntheticVf && (optimized || manuallyExcluded);
            if(!canToggle)
            {
                EditorGUILayout.LabelField(line, EditorStyles.miniLabel);
                return false;
            }

            bool clicked = false;
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(line, EditorStyles.miniLabel);
                if(GUILayout.Button(ML.T(manuallyExcluded ? "恢復" : "排除"), EditorStyles.miniButton, GUILayout.Width(48f)))
                {
                    ToggleExcludedName(compressor, d.Name, !manuallyExcluded);
                    clicked = true;
                }
            }
            return clicked;
        }

        private static bool ContainsExactName(string[] arr, string name)
        {
            if(arr == null || string.IsNullOrEmpty(name)) return false;
            for(int i = 0; i < arr.Length; i++)
            {
                if(string.Equals(arr[i], name, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void ToggleExcludedName(MacaronParamCompressor compressor, string name, bool add)
        {
            if(compressor == null || string.IsNullOrEmpty(name)) return;
            Undo.RecordObject(compressor, add ? "Exclude Parameter" : "Restore Parameter");
            var list = new List<string>();
            if(compressor.excludedNames != null)
            {
                for(int i = 0; i < compressor.excludedNames.Length; i++)
                {
                    string existing = compressor.excludedNames[i];
                    if(string.IsNullOrEmpty(existing)) continue;
                    if(string.Equals(existing, name, StringComparison.Ordinal)) continue;
                    list.Add(existing);
                }
            }
            if(add) list.Add(name);
            compressor.excludedNames = list.ToArray();
            EditorUtility.SetDirty(compressor);
        }

        private static void InfoRow(string label, string text)
        {
            Rect row = EditorGUILayout.GetControlRect(false, 18f);
            const float labelW = 122f;
            GUI.Label(new Rect(row.x, row.y, labelW, row.height), label);
            GUI.Label(new Rect(row.x + labelW + 4f, row.y, Mathf.Max(row.width - labelW - 4f, 10f), row.height), text, EditorStyles.miniLabel);
        }

        private static void Bar(string label, int total, int limit, float scale, int numbers, int bools, int sync, int nativeSavedGhost)
        {
            Rect row = EditorGUILayout.GetControlRect(false, 20f);
            const float labelW = 122f;
            Rect labelRect = new Rect(row.x, row.y, labelW, row.height);
            Rect bar = new Rect(row.x + labelW + 4f, row.y + 2f, Mathf.Max(row.width - labelW - 4f, 10f), row.height - 4f);
            GUI.Label(labelRect, label);

            bool dark = EditorGUIUtility.isProSkin;
            EditorGUI.DrawRect(bar, dark ? new Color(0.16f, 0.16f, 0.16f) : new Color(0.78f, 0.78f, 0.78f));
            float x = bar.x;
            x = Segment(bar, x, numbers, scale, NumberColor);
            x = Segment(bar, x, bools, scale, BoolColor);
            x = Segment(bar, x, sync, scale, SyncColor);
            Segment(bar, x, nativeSavedGhost, scale, NativeSavedColor);

            float limitX = bar.x + bar.width * Mathf.Clamp01(limit / scale);
            EditorGUI.DrawRect(new Rect(limitX - 1f, row.y, 2f, row.height), LimitColor);

            // On a dark plate, or the numbers cannot be read on the colored parts of the bar.
            var style = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = total > limit ? new Color(1f, 0.62f, 0.58f) : Color.white;
            string text = total + " / " + limit + " bit";
            float textW = Mathf.Min(style.CalcSize(new GUIContent(text)).x + 4f, bar.width);
            var plate = new Rect(bar.xMax - textW, bar.y, textW, bar.height);
            EditorGUI.DrawRect(plate, new Color(0f, 0f, 0f, 0.72f));
            GUI.Label(plate, text, style);
        }

        private static float Segment(Rect bar, float x, int bits, float scale, Color color)
        {
            if(bits <= 0 || scale <= 0f) return x;
            float w = bar.width * bits / scale;
            EditorGUI.DrawRect(new Rect(x, bar.y, Mathf.Min(w, bar.xMax - x), bar.height), color);
            return x + w;
        }

        private static void Legend(Color color, string text)
        {
            Rect r = GUILayoutUtility.GetRect(10f, 14f, GUILayout.Width(10f));
            r.y += 3f;
            r.height = 8f;
            EditorGUI.DrawRect(r, color);
            GUILayout.Label(text, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);
        }
    }
}
