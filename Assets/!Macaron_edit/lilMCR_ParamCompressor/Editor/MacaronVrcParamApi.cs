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
    /// Pure-Reflection bridge for VRChat SDK 3.10.6+ variable bit width APIs and optional ecosystem components
    /// (VRCRaycast, Native Face Tracking, VRCFury, Modular Avatar, lilMCR Menu Studio).
    /// Zero compile-time dependency on SDK 3.10.6+ symbols, Modular Avatar, or Menu Studio so projects running
    /// VRChat SDK &lt; 3.10.6 compile with 0 errors and 0 warnings without modifying any .asmdef.
    ///
    /// INVARIANT: This class NEVER modifies useCustomLerpDuration or customLerpDuration.
    /// </summary>
    internal static class VrcParamApi
    {
        public const int DefaultNumericBitWidth = 8;

        private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
        private const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;

        // VRCExpressionParameters.Parameter reflection cache (SDK 3.10.6+ members; null on SDK < 3.10.6)
        private static readonly Type ParamType = typeof(VRCExpressionParameters.Parameter);
        private static readonly FieldInfo BitWidthField = ParamType.GetField("bitWidth", PublicInstance);
        private static readonly PropertyInfo BitWidthProp = ParamType.GetProperty("bitWidth", PublicInstance);
        private static readonly FieldInfo FlippedRepField = ParamType.GetField("flippedRepresentation", PublicInstance);
        private static readonly PropertyInfo FlippedRepProp = ParamType.GetProperty("flippedRepresentation", PublicInstance);
        private static readonly FieldInfo UseCustomLerpField = ParamType.GetField("useCustomLerpDuration", PublicInstance);
        private static readonly PropertyInfo UseCustomLerpProp = ParamType.GetProperty("useCustomLerpDuration", PublicInstance);
        private static readonly FieldInfo CustomLerpField = ParamType.GetField("customLerpDuration", PublicInstance);
        private static readonly PropertyInfo CustomLerpProp = ParamType.GetProperty("customLerpDuration", PublicInstance);
        private static readonly MethodInfo GetBitWidthMethod = ParamType.GetMethod("GetBitWidthByType", PublicInstance, null, Type.EmptyTypes, null);
        private static readonly MethodInfo GetRepMethod = ParamType.GetMethod("GetRepresentationByType", PublicInstance, null, Type.EmptyTypes, null);
        private static readonly FieldInfo MinBitWidthField = ParamType.GetField("MinBitWidth", PublicStatic);
        private static readonly FieldInfo MaxBitWidthField = ParamType.GetField("MaxBitWidth", PublicStatic);

        // VRCAvatarDescriptor native Face Tracking fields (SDK 3.10.6+)
        private static readonly Type DescType = typeof(VRCAvatarDescriptor);
        private static readonly FieldInfo EnableFaceTrackingField = DescType.GetField("enableFaceTracking", PublicInstance);
        private static readonly FieldInfo FaceTrackingBehaviorsField = DescType.GetField("faceTrackingParameterBehaviors", PublicInstance);

        private static readonly int s_minBitWidth = ReadConstInt(MinBitWidthField, 2, 1, 8);
        private static readonly int s_maxBitWidth = ReadConstInt(MaxBitWidthField, 8, 2, 32);

        private static bool? s_cachedNativeSupport;

        /// <summary>Test hook to simulate SDK &lt; 3.10.6 or &gt;= 3.10.6 branches. Always null in production.</summary>
        internal static bool? OverrideNativeSupportForTest { get; set; }

        public static int MinBitWidth { get { return s_minBitWidth; } }
        public static int MaxBitWidth { get { return s_maxBitWidth; } }

        //------------------------------------------------------------------------------------------
        // SDK 3.10.6+ Lazy Fail-Closed Probe (NEVER calls CreateInstance inside .cctor)

        public static bool SupportsNativeVariableWidth
        {
            get
            {
                if(OverrideNativeSupportForTest.HasValue) return OverrideNativeSupportForTest.Value;
                if(s_cachedNativeSupport.HasValue) return s_cachedNativeSupport.Value;

                if(!HasWritableBitWidthMember() || !HasWritableFlippedRepMember() || GetBitWidthMethod == null)
                {
                    s_cachedNativeSupport = false;
                    return false;
                }

                VRCExpressionParameters probe = null;
                try
                {
                    probe = ScriptableObject.CreateInstance<VRCExpressionParameters>();
                    if(probe == null) return false;
                    var testParam = new VRCExpressionParameters.Parameter
                    {
                        name = "__lilMCR_probe",
                        valueType = VRCExpressionParameters.ValueType.Int,
                        networkSynced = true
                    };
                    if(!WriteBitWidth(testParam, 3))
                    {
                        s_cachedNativeSupport = false;
                        return false;
                    }
                    probe.parameters = new[] { testParam };
                    int cost = probe.CalcTotalCost();
                    bool ok = cost == 3;
                    s_cachedNativeSupport = ok;
                    return ok;
                }
                catch(UnityException)
                {
                    // Transient Unity lifecycle restriction (e.g. constructor/deserialization/non-main thread):
                    // degrade safely for this call WITHOUT permanently latching false.
                    return false;
                }
                catch(Exception)
                {
                    s_cachedNativeSupport = false;
                    return false;
                }
                finally
                {
                    if(probe != null)
                    {
                        try { UnityEngine.Object.DestroyImmediate(probe); } catch(Exception) { }
                    }
                }
            }
        }

        private static bool HasWritableBitWidthMember()
        {
            if(BitWidthField != null && !BitWidthField.IsInitOnly && IsIntegerType(BitWidthField.FieldType)) return true;
            if(BitWidthProp != null && BitWidthProp.CanRead && BitWidthProp.CanWrite && IsIntegerType(BitWidthProp.PropertyType)) return true;
            return false;
        }

        private static bool HasWritableFlippedRepMember()
        {
            if(FlippedRepField != null && !FlippedRepField.IsInitOnly && FlippedRepField.FieldType == typeof(bool)) return true;
            if(FlippedRepProp != null && FlippedRepProp.CanRead && FlippedRepProp.CanWrite && FlippedRepProp.PropertyType == typeof(bool)) return true;
            return false;
        }

        private static bool IsIntegerType(Type t)
        {
            return t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) || t == typeof(ushort)
                || t == typeof(int) || t == typeof(uint);
        }

        private static int ReadConstInt(FieldInfo fi, int fallback, int min, int max)
        {
            if(fi == null) return fallback;
            try
            {
                object v = fi.GetValue(null);
                if(v != null)
                {
                    int n = Convert.ToInt32(v);
                    if(n >= min && n <= max) return n;
                }
            }
            catch(Exception) { }
            return fallback;
        }

        //------------------------------------------------------------------------------------------
        // Parameter bitWidth / Representation / CustomLerp helpers

        /// <summary>
        /// Effective bit cost matching VRChat SDK CalcTotalCost() / Parameter.GetBitWidthByType().
        /// Bool = 1; Int/Float = SDK GetBitWidthByType() (supports future MaxBitWidth &gt; 8 automatically).
        /// </summary>
        public static int ReadBitWidth(VRCExpressionParameters.Parameter p)
        {
            if(p == null) return 0;
            if(p.valueType == VRCExpressionParameters.ValueType.Bool) return 1;
            if(GetBitWidthMethod != null)
            {
                try
                {
                    object res = GetBitWidthMethod.Invoke(p, null);
                    if(res != null)
                    {
                        int n = Convert.ToInt32(res);
                        if(n > 0) return n;
                    }
                }
                catch(Exception) { }
            }
            int raw = ReadRawBitWidth(p);
            if(raw > 0) return Mathf.Clamp(raw, MinBitWidth, MaxBitWidth);
            return HasWritableBitWidthMember() ? MinBitWidth : DefaultNumericBitWidth;
        }

        /// <summary>Raw serialized bitWidth value (or 8 on SDK &lt; 3.10.6 where the field does not exist).</summary>
        public static int ReadRawBitWidth(VRCExpressionParameters.Parameter p)
        {
            if(p == null) return 0;
            if(p.valueType == VRCExpressionParameters.ValueType.Bool) return 1;
            object raw = GetMemberValue(p, BitWidthField, BitWidthProp);
            if(raw != null)
            {
                try { return Convert.ToInt32(raw); } catch(Exception) { }
            }
            return DefaultNumericBitWidth;
        }

        public static bool WriteBitWidth(VRCExpressionParameters.Parameter p, int bits)
        {
            if(p == null || p.valueType == VRCExpressionParameters.ValueType.Bool) return false;
            int clamped = Mathf.Clamp(bits, MinBitWidth, MaxBitWidth);
            try
            {
                if(BitWidthField != null && !BitWidthField.IsInitOnly && IsIntegerType(BitWidthField.FieldType))
                {
                    BitWidthField.SetValue(p, Convert.ChangeType(clamped, BitWidthField.FieldType));
                    return true;
                }
                if(BitWidthProp != null && BitWidthProp.CanWrite && IsIntegerType(BitWidthProp.PropertyType))
                {
                    BitWidthProp.SetValue(p, Convert.ChangeType(clamped, BitWidthProp.PropertyType), null);
                    return true;
                }
            }
            catch(Exception) { }
            return false;
        }

        /// <summary>
        /// True when the parameter uses Signed representation (Int: flipped==true; Float: flipped==false).
        /// Bool is always Unsigned (false).
        /// </summary>
        public static bool IsSigned(VRCExpressionParameters.Parameter p)
        {
            if(p == null || p.valueType == VRCExpressionParameters.ValueType.Bool) return false;
            if(GetRepMethod != null)
            {
                try
                {
                    object rep = GetRepMethod.Invoke(p, null);
                    if(rep != null) return string.Equals(rep.ToString(), "Signed", StringComparison.Ordinal);
                }
                catch(Exception) { }
            }
            object raw = GetMemberValue(p, FlippedRepField, FlippedRepProp);
            bool flipped = raw is bool b && b;
            return p.valueType == VRCExpressionParameters.ValueType.Float ? !flipped : flipped;
        }

        public static bool SetSigned(VRCExpressionParameters.Parameter p, bool signed)
        {
            if(p == null || p.valueType == VRCExpressionParameters.ValueType.Bool) return false;
            bool flipped = p.valueType == VRCExpressionParameters.ValueType.Float ? !signed : signed;
            try
            {
                if(FlippedRepField != null && !FlippedRepField.IsInitOnly && FlippedRepField.FieldType == typeof(bool))
                {
                    FlippedRepField.SetValue(p, flipped);
                    return true;
                }
                if(FlippedRepProp != null && FlippedRepProp.CanWrite && FlippedRepProp.PropertyType == typeof(bool))
                {
                    FlippedRepProp.SetValue(p, flipped, null);
                    return true;
                }
            }
            catch(Exception) { }
            return false;
        }

        public static bool HasCustomLerp(VRCExpressionParameters.Parameter p)
        {
            if(p == null || p.valueType == VRCExpressionParameters.ValueType.Bool) return false;
            object raw = GetMemberValue(p, UseCustomLerpField, UseCustomLerpProp);
            return raw is bool b && b;
        }

        /// <summary>Matches VRCExpressionParameters.CalcTotalCost() while guarding against null array/elements.</summary>
        public static int CalcCostSafe(VRCExpressionParameters expr)
        {
            if(expr == null || expr.parameters == null) return 0;
            bool hasNull = false;
            for(int i = 0; i < expr.parameters.Length; i++)
            {
                if(expr.parameters[i] == null) { hasNull = true; break; }
            }
            if(!hasNull)
            {
                try { return expr.CalcTotalCost(); } catch(Exception) { }
            }
            int total = 0;
            for(int i = 0; i < expr.parameters.Length; i++)
            {
                VRCExpressionParameters.Parameter p = expr.parameters[i];
                if(p != null && p.networkSynced) total += ReadBitWidth(p);
            }
            return total;
        }

        /// <summary>
        /// Deep-clones a VRCExpressionParameters asset and guarantees no Parameter element shares a reference
        /// with the source disk asset.
        /// </summary>
        public static VRCExpressionParameters CloneExpressionParameters(VRCExpressionParameters source)
        {
            if(source == null) return null;
            VRCExpressionParameters clone = UnityEngine.Object.Instantiate(source);
            clone.name = source.name;
            if(source.parameters != null && clone.parameters != null)
            {
                int len = Math.Min(source.parameters.Length, clone.parameters.Length);
                for(int i = 0; i < len; i++)
                {
                    if(clone.parameters[i] != null && ReferenceEquals(clone.parameters[i], source.parameters[i]))
                    {
                        clone.parameters[i] = CloneParameterElement(source.parameters[i]);
                    }
                }
            }
            return clone;
        }

        public static VRCExpressionParameters.Parameter CloneParameterElement(VRCExpressionParameters.Parameter src)
        {
            if(src == null) return null;
            var copy = new VRCExpressionParameters.Parameter
            {
                name = src.name,
                valueType = src.valueType,
                saved = src.saved,
                defaultValue = src.defaultValue,
                networkSynced = src.networkSynced
            };
            CopyOptionalMember(src, copy, BitWidthField, BitWidthProp);
            CopyOptionalMember(src, copy, FlippedRepField, FlippedRepProp);
            CopyOptionalMember(src, copy, UseCustomLerpField, UseCustomLerpProp);
            CopyOptionalMember(src, copy, CustomLerpField, CustomLerpProp);
            return copy;
        }

        private static void CopyOptionalMember(object src, object dst, FieldInfo fi, PropertyInfo pi)
        {
            try
            {
                if(fi != null && !fi.IsInitOnly) fi.SetValue(dst, fi.GetValue(src));
                else if(pi != null && pi.CanRead && pi.CanWrite) pi.SetValue(dst, pi.GetValue(src, null), null);
            }
            catch(Exception) { }
        }

        private static object GetMemberValue(object target, FieldInfo fi, PropertyInfo pi)
        {
            if(target == null) return null;
            try
            {
                if(fi != null) return fi.GetValue(target);
                if(pi != null && pi.CanRead) return pi.GetValue(target, null);
            }
            catch(Exception) { }
            return null;
        }

        //------------------------------------------------------------------------------------------
        // Optional Ecosystem Reflection Lookups (Zero compile-time dependencies)

        private static bool s_typesResolved;
        private static Type s_vrcRaycastType;
        private static PropertyInfo s_raycastParamProp;
        private static FieldInfo s_raycastParamField;

        private static Type s_vrcFuryType;
        private static Type s_vrcFuryComponentType;     // base class of every VRCFury component
        private static FieldInfo s_vfContentField;
        private static FieldInfo s_vfConfigField;
        private static FieldInfo s_vfConfigFeaturesField;

        private static Type s_maSyncParamSeqType;
        private static Type s_maNativeFtType;
        private static PropertyInfo s_maNativeFtBehaviorsProp;
        private static FieldInfo s_maNativeFtBehaviorsField;

        private static Type s_maMergeAnimatorType;
        private static Type s_maMergeBlendTreeType;
        private static Type s_maMenuInstallerType;
        private static Type s_maMenuItemType;
        private static Type s_msCycleType;
        private static Type s_msRadialType;
        private static Type s_msPuppetType;
        private static Type s_msSnapshotType;

        private static void EnsureTypesResolved()
        {
            if(s_typesResolved) return;
            s_typesResolved = true;
            try
            {
                foreach(Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if(s_vrcRaycastType == null) s_vrcRaycastType = asm.GetType("VRC.SDK3.Avatars.Components.VRCRaycast", false);
                    if(s_vrcFuryType == null) s_vrcFuryType = asm.GetType("VF.Model.VRCFury", false);
                    if(s_vrcFuryComponentType == null) s_vrcFuryComponentType = asm.GetType("VF.Component.VRCFuryComponent", false);
                    if(s_maSyncParamSeqType == null) s_maSyncParamSeqType = asm.GetType("nadena.dev.modular_avatar.core.ModularAvatarSyncParameterSequence", false);
                    if(s_maNativeFtType == null) s_maNativeFtType = asm.GetType("nadena.dev.modular_avatar.core.ModularAvatarNativeFT", false);
                    if(s_maMergeAnimatorType == null) s_maMergeAnimatorType = asm.GetType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator", false);
                    if(s_maMergeBlendTreeType == null) s_maMergeBlendTreeType = asm.GetType("nadena.dev.modular_avatar.core.ModularAvatarMergeBlendTree", false);
                    if(s_maMenuInstallerType == null) s_maMenuInstallerType = asm.GetType("nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller", false);
                    if(s_maMenuItemType == null) s_maMenuItemType = asm.GetType("nadena.dev.modular_avatar.core.ModularAvatarMenuItem", false);
                    if(s_msCycleType == null) s_msCycleType = asm.GetType("lilMCR.MenuStudio.MacaronMenuCycle", false);
                    if(s_msRadialType == null) s_msRadialType = asm.GetType("lilMCR.MenuStudio.MacaronMenuRadial", false);
                    if(s_msPuppetType == null) s_msPuppetType = asm.GetType("lilMCR.MenuStudio.MacaronMenuPuppet", false);
                    if(s_msSnapshotType == null) s_msSnapshotType = asm.GetType("lilMCR.MenuStudio.MacaronMenuSnapshot", false);
                }

                if(s_vrcRaycastType != null)
                {
                    s_raycastParamProp = s_vrcRaycastType.GetProperty("Parameter", PublicInstance);
                    s_raycastParamField = s_vrcRaycastType.GetField("parameter", AnyInstance);
                }
                if(s_vrcFuryType != null)
                {
                    s_vfContentField = s_vrcFuryType.GetField("content", AnyInstance);
                    s_vfConfigField = s_vrcFuryType.GetField("config", AnyInstance);
                    if(s_vfConfigField != null)
                        s_vfConfigFeaturesField = s_vfConfigField.FieldType.GetField("features", AnyInstance);
                }
                if(s_maNativeFtType != null)
                {
                    s_maNativeFtBehaviorsProp = s_maNativeFtType.GetProperty("ParameterBehaviors", PublicInstance);
                    s_maNativeFtBehaviorsField = s_maNativeFtType.GetField("parameterBehaviors", AnyInstance);
                }
            }
            catch(Exception) { }
        }

        public static Type VrcFuryComponentType { get { EnsureTypesResolved(); return s_vrcFuryComponentType ?? s_vrcFuryType; } }
        public static Type MaMergeAnimatorType { get { EnsureTypesResolved(); return s_maMergeAnimatorType; } }
        public static Type MaMergeBlendTreeType { get { EnsureTypesResolved(); return s_maMergeBlendTreeType; } }
        public static Type MaMenuInstallerType { get { EnsureTypesResolved(); return s_maMenuInstallerType; } }
        public static Type MaMenuItemType { get { EnsureTypesResolved(); return s_maMenuItemType; } }
        public static Type MsCycleType { get { EnsureTypesResolved(); return s_msCycleType; } }
        public static Type MsRadialType { get { EnsureTypesResolved(); return s_msRadialType; } }
        public static Type MsPuppetType { get { EnsureTypesResolved(); return s_msPuppetType; } }
        public static Type MsSnapshotType { get { EnsureTypesResolved(); return s_msSnapshotType; } }

        public static bool IsEditorOnly(Transform t, Transform avatarRoot)
        {
            for(Transform cur = t; cur != null; cur = cur.parent)
            {
                if(cur.CompareTag("EditorOnly")) return true;
                if(cur == avatarRoot) break;
            }
            return false;
        }

        public static bool IsBehaviourActive(Component comp, Transform avatarRoot)
        {
            if(comp == null || !MacaronCore.IsActiveInAvatar(comp.transform, avatarRoot)) return false;
            var b = comp as Behaviour;
            return b == null || b.enabled;
        }

        public static bool HasActiveVrcFuryComponent(GameObject avatarRoot)
        {
            EnsureTypesResolved();
            if(avatarRoot == null || s_vrcFuryType == null) return false;
            Transform root = avatarRoot.transform;
            foreach(Component c in avatarRoot.GetComponentsInChildren(s_vrcFuryType, true))
            {
                if(c == null || IsEditorOnly(c.transform, root)) continue;
                var b = c as Behaviour;
                if(b != null && !b.enabled) continue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Detects explicit VRCFury parameter-compression features (UnlimitedParameters / ParamCompress) only.
        /// Ordinary VRCFury Toggles / FullController / SPS return false.
        /// </summary>
        public static bool HasActiveVrcFuryCompressor(GameObject avatarRoot)
        {
            EnsureTypesResolved();
            if(avatarRoot == null || s_vrcFuryType == null) return false;
            Transform root = avatarRoot.transform;
            foreach(Component c in avatarRoot.GetComponentsInChildren(s_vrcFuryType, true))
            {
                if(c == null || IsEditorOnly(c.transform, root)) continue;
                var b = c as Behaviour;
                if(b != null && !b.enabled) continue;
                if(HasCompressorFeature(c)) return true;
            }
            return false;
        }

        private static bool HasCompressorFeature(Component vfComp)
        {
            try
            {
                if(s_vfContentField != null)
                {
                    object content = s_vfContentField.GetValue(vfComp);
                    if(content != null && IsCompressorFeatureTypeName(content.GetType().Name)) return true;
                }
                if(s_vfConfigField != null && s_vfConfigFeaturesField != null)
                {
                    object cfg = s_vfConfigField.GetValue(vfComp);
                    var feats = cfg != null ? s_vfConfigFeaturesField.GetValue(cfg) as IList : null;
                    if(feats != null)
                    {
                        for(int i = 0; i < feats.Count; i++)
                        {
                            object f = feats[i];
                            if(f != null && IsCompressorFeatureTypeName(f.GetType().Name)) return true;
                        }
                    }
                }
            }
            catch(Exception) { }
            return false;
        }

        private static bool IsCompressorFeatureTypeName(string typeName)
        {
            if(string.IsNullOrEmpty(typeName)) return false;
            return typeName.IndexOf("UnlimitedParam", StringComparison.OrdinalIgnoreCase) >= 0
                || typeName.IndexOf("ParamCompress", StringComparison.OrdinalIgnoreCase) >= 0
                || typeName.IndexOf("ParameterCompress", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Collects synced parameters declared in active VRCFury FullController components for Editor estimation
        /// via pure reflection (supports both content and config.features, prms list and legacy parameters field,
        /// and resolves GuidParams via objRef or AssetDatabase GUID fallback).
        /// Non-global FullController parameters are emitted with a synthetic "VF_fc/..." key so they count toward
        /// the 256-bit budget while remaining skipped by Track A's VF_ guard (matching VRCFury upload behavior).
        /// </summary>
        public static void CollectVrcFuryFullControllerParams(
            GameObject avatarRoot,
            Action<string, VRCExpressionParameters.ValueType, int, int, bool, float, bool> onParam,
            out int fullControllerCount,
            out bool hasOtherFeatures)
        {
            fullControllerCount = 0;
            hasOtherFeatures = false;
            EnsureTypesResolved();
            if(avatarRoot == null || s_vrcFuryType == null) return;

            Transform root = avatarRoot.transform;
            var features = new List<object>(4);
            foreach(Component c in avatarRoot.GetComponentsInChildren(s_vrcFuryType, true))
            {
                if(c == null || IsEditorOnly(c.transform, root)) continue;
                var b = c as Behaviour;
                if(b != null && !b.enabled) continue;

                features.Clear();
                try
                {
                    if(s_vfContentField != null)
                    {
                        object content = s_vfContentField.GetValue(c);
                        if(content != null) features.Add(content);
                    }
                    if(s_vfConfigField != null && s_vfConfigFeaturesField != null)
                    {
                        object cfg = s_vfConfigField.GetValue(c);
                        var feats = cfg != null ? s_vfConfigFeaturesField.GetValue(cfg) as IList : null;
                        if(feats != null)
                        {
                            for(int i = 0; i < feats.Count; i++)
                            {
                                if(feats[i] != null) features.Add(feats[i]);
                            }
                        }
                    }
                }
                catch(Exception) { continue; }

                int compId = c.GetInstanceID();
                for(int i = 0; i < features.Count; i++)
                {
                    object feat = features[i];
                    string typeName = feat.GetType().Name;
                    if(!string.Equals(typeName, "FullController", StringComparison.Ordinal))
                    {
                        hasOtherFeatures = true;
                        continue;
                    }

                    fullControllerCount++;
                    if(onParam == null) continue;
                    ExtractFullControllerParams(feat, compId, onParam);
                }
            }
        }

        private static void ExtractFullControllerParams(
            object fullController,
            int compInstanceId,
            Action<string, VRCExpressionParameters.ValueType, int, int, bool, float, bool> onParam)
        {
            try
            {
                var paramAssets = new List<VRCExpressionParameters>();
                IList prmsList = ReadMember(fullController, "prms") as IList;
                if(prmsList != null)
                {
                    for(int i = 0; i < prmsList.Count; i++)
                    {
                        object entry = prmsList[i];
                        if(entry == null) continue;
                        VRCExpressionParameters asset = ResolveVrcFuryGuidParams(ReadMember(entry, "parameters"));
                        if(asset != null && !paramAssets.Contains(asset)) paramAssets.Add(asset);
                    }
                }
                // Legacy single parameters field on FullController
                VRCExpressionParameters legacyAsset = ResolveVrcFuryGuidParams(ReadMember(fullController, "parameters"));
                if(legacyAsset != null && !paramAssets.Contains(legacyAsset)) paramAssets.Add(legacyAsset);
                if(paramAssets.Count == 0) return;

                bool allGlobal = false;
                var globals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                IList globalList = ReadMember(fullController, "globalParams") as IList;
                if(globalList != null)
                {
                    for(int i = 0; i < globalList.Count; i++)
                    {
                        string g = globalList[i] as string;
                        if(string.IsNullOrEmpty(g)) continue;
                        if(g == "*") allGlobal = true;
                        else globals.Add(g);
                    }
                }

                for(int a = 0; a < paramAssets.Count; a++)
                {
                    VRCExpressionParameters expr = paramAssets[a];
                    if(expr == null || expr.parameters == null) continue;
                    for(int pIdx = 0; pIdx < expr.parameters.Length; pIdx++)
                    {
                        VRCExpressionParameters.Parameter p = expr.parameters[pIdx];
                        if(p == null || !p.networkSynced || string.IsNullOrEmpty(p.name)) continue;
                        bool isGlobal = allGlobal || globals.Contains(p.name);
                        string effectiveName = isGlobal ? p.name : ("VF_fc/" + compInstanceId + "/" + p.name);
                        onParam(
                            effectiveName,
                            p.valueType,
                            ReadBitWidth(p),
                            ReadRawBitWidth(p),
                            IsSigned(p),
                            p.defaultValue,
                            HasCustomLerp(p));
                    }
                }
            }
            catch(Exception) { }
        }

        private static VRCExpressionParameters ResolveVrcFuryGuidParams(object wrapper)
        {
            if(wrapper == null) return null;
            var direct = wrapper as VRCExpressionParameters;
            if(direct != null) return direct;
            var objRef = ReadMember(wrapper, "objRef") as VRCExpressionParameters;
            if(objRef != null) return objRef;
            string guid = ReadMember(wrapper, "guid") as string;
            if(!string.IsNullOrEmpty(guid))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(!string.IsNullOrEmpty(path)) return AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path);
            }
            return null;
        }

        public static bool HasActiveSyncParameterSequence(GameObject avatarRoot)
        {
            EnsureTypesResolved();
            if(avatarRoot == null || s_maSyncParamSeqType == null) return false;
            Transform root = avatarRoot.transform;
            foreach(Component c in avatarRoot.GetComponentsInChildren(s_maSyncParamSeqType, true))
            {
                if(c == null || IsEditorOnly(c.transform, root)) continue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Collects SDK 3.10.6+ native Face Tracking parameters forwarded to the Animator (matching VRCSDK
        /// ForwardedParametersPerformanceScanner, including 64-char truncation) plus ModularAvatarNativeFT in Editor Estimate.
        /// </summary>
        public static void CollectNativeFaceTrackingParams(
            VRCAvatarDescriptor descriptor,
            GameObject avatarRoot,
            bool includeEditorComponents,
            Func<GameObject, string, bool, string> remap,
            HashSet<string> output)
        {
            if(output == null) return;
            if(descriptor != null && EnableFaceTrackingField != null && FaceTrackingBehaviorsField != null)
            {
                try
                {
                    bool enabled = EnableFaceTrackingField.GetValue(descriptor) is bool b && b;
                    if(enabled)
                    {
                        var list = FaceTrackingBehaviorsField.GetValue(descriptor) as IEnumerable;
                        if(list != null)
                        {
                            int count = 0;
                            foreach(object behavior in list)
                            {
                                if(count++ >= 128) break;
                                if(behavior == null) continue;
                                object mode = ReadMember(behavior, "targetMode");
                                if(mode == null || !string.Equals(mode.ToString(), "ForwardToAnimator", StringComparison.Ordinal)) continue;
                                string name = ReadMember(behavior, "outputParameterName") as string;
                                if(string.IsNullOrEmpty(name)) continue;
                                if(name.Length > 64) name = name.Substring(0, 64);
                                output.Add(name);
                            }
                        }
                    }
                }
                catch(Exception) { }
            }

            if(includeEditorComponents && avatarRoot != null)
            {
                EnsureTypesResolved();
                if(s_maNativeFtType != null)
                {
                    Transform root = avatarRoot.transform;
                    foreach(Component c in avatarRoot.GetComponentsInChildren(s_maNativeFtType, true))
                    {
                        if(c == null || IsEditorOnly(c.transform, root)) continue;
                        var beh = c as Behaviour;
                        if(beh != null && !beh.enabled) continue;
                        try
                        {
                            IEnumerable list = (s_maNativeFtBehaviorsProp != null ? s_maNativeFtBehaviorsProp.GetValue(c, null)
                                : s_maNativeFtBehaviorsField != null ? s_maNativeFtBehaviorsField.GetValue(c) : null) as IEnumerable;
                            if(list == null) continue;
                            foreach(object b in list)
                            {
                                if(b == null) continue;
                                object hasOut = ReadMember(b, "HasAnimatorOutput");
                                if(hasOut is bool ho && !ho) continue;
                                string pName = ReadMember(b, "AnimatorParameter") as string
                                    ?? ReadMember(b, "outputParameterName") as string;
                                if(string.IsNullOrEmpty(pName)) continue;
                                if(remap != null) pName = remap(c.gameObject, pName, false);
                                if(pName.Length > 64) pName = pName.Substring(0, 64);
                                output.Add(pName);
                            }
                        }
                        catch(Exception) { }
                    }
                }
            }
        }

        /// <summary>Collects SDK 3.10.3+ VRCRaycast parameter names (_Hit, _Ratio, _Distance) via reflection.</summary>
        public static void CollectVRCRaycastParams(
            GameObject avatarRoot,
            bool skipEditorOnly,
            Func<GameObject, string, bool, string> remap,
            HashSet<string> output)
        {
            if(avatarRoot == null || output == null) return;
            EnsureTypesResolved();
            if(s_vrcRaycastType == null) return;
            Transform root = avatarRoot.transform;
            foreach(Component c in avatarRoot.GetComponentsInChildren(s_vrcRaycastType, true))
            {
                if(c == null) continue;
                if(skipEditorOnly && IsEditorOnly(c.transform, root)) continue;
                try
                {
                    string prefix = (s_raycastParamProp != null ? s_raycastParamProp.GetValue(c, null)
                        : s_raycastParamField != null ? s_raycastParamField.GetValue(c) : null) as string;
                    if(string.IsNullOrWhiteSpace(prefix)) continue;
                    if(remap != null) prefix = remap(c.gameObject, prefix, true);
                    if(string.IsNullOrWhiteSpace(prefix)) continue;
                    output.Add(prefix);
                    output.Add(prefix + "_Hit");
                    output.Add(prefix + "_Ratio");
                    output.Add(prefix + "_Distance");
                }
                catch(Exception) { }
            }
        }

        private static readonly Dictionary<(Type type, string name), MemberInfo> readableMembers =
            new Dictionary<(Type type, string name), MemberInfo>();

        public static object ReadMember(object obj, string name)
        {
            if(obj == null || string.IsNullOrEmpty(name)) return null;
            Type type = obj.GetType();
            var key = (type, name);
            MemberInfo member;
            lock (readableMembers)
            {
                if (!readableMembers.TryGetValue(key, out member))
                {
                    PropertyInfo pi = type.GetProperty(name, AnyInstance);
                    member = pi != null && pi.CanRead && pi.GetIndexParameters().Length == 0
                        ? (MemberInfo)pi
                        : type.GetField(name, AnyInstance);
                    readableMembers.Add(key, member);
                }
            }
            if (member is PropertyInfo property)
            {
                try { return property.GetValue(obj, null); } catch(Exception) { return null; }
            }
            if (member is FieldInfo field)
            {
                try { return field.GetValue(obj); } catch(Exception) { return null; }
            }
            return null;
        }
    }
}
