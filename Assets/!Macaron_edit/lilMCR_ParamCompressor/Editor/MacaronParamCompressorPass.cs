// lilMCR Param Compressor - build pass.
// Ported from ND Parameter Compressor (https://github.com/sakuraimikoto33/ParamCompressor, MIT, (c) 2025 sakuraimikoto33),
// which is based on Laura's Param Compressor (MIT, (c) 2025 Laura). See THIRD_PARTY_NOTICES.txt.
//
// Differences from the original:
//  - Runs only when the merged avatar is over VRChat's synced parameter limit; otherwise nothing is changed.
//  - Picks the fewest sync steps (and the smallest set: Bools only / numbers only / both) that fits within the limit.
//  - Never writes to the user's assets: the Expression Parameters are cloned, and an FX controller that is still the
//    original asset is copied into NDMF's temporary folder before a layer is added.
//  - No parameter list to maintain: everything synced is a candidate except VRChat / face tracking parameters and the
//    filters of the component.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using nadena.dev.ndmf;
using nadena.dev.ndmf.localization;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;

[assembly: ExportsPlugin(typeof(liltoon_MCR.MacaronParamCompressorPlugin))]

namespace liltoon_MCR
{
    [InitializeOnLoad]
    public class MacaronParamCompressorPlugin : Plugin<MacaronParamCompressorPlugin>
    {
        static MacaronParamCompressorPlugin()
        {
            MacaronCore.NdmfBuildKeywordSyncActive = true;
        }

        public override string QualifiedName => "liltoon_MCR.param-compressor";
        public override string DisplayName => "lilMCR Param Compressor";

        protected override void Configure()
        {
            // Keep lilMCR material keywords, occlusion blue noise, and world shadow capture passes valid in Play Mode
            // (Av3Emulator / Gesture Manager) and NDMF builds without mutating disk .mat assets.
            // After Color Changer, whose material copies replace the renderer materials this scan reads.
            InPhase(BuildPhase.Resolving)
                .AfterPlugin("liltoon_MCR.color-changer")
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR: sync material keywords & capture pass", ctx => MacaronParamCompressorPass.SyncAnimatedDepthKeywords(ctx));
            // The settings are read and the component removed first, so Avatar Optimizer never meets an unknown
            // component ("unknown component" warning, and less optimization around it).
            InPhase(BuildPhase.Resolving)
                .Run("lilMCR Param Compressor: read settings", ctx => MacaronParamCompressorPass.TakeSettings(ctx));
            // Remap material-swap animation clips to any cloned build materials created during Resolving.
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("liltoon_MCR.color-changer")
                .BeforePlugin("macaron.lilmcr-hair")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR: remap material sync clips", ctx => MacaronParamCompressorPass.RemapMaterialSyncClips(ctx));
            // After Modular Avatar / Avatar Optimizer / VRCFury / lilycalInventory have finished, so the merged parameters are final.
            InPhase(BuildPhase.Optimizing)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("com.anatawa12.avatar-optimizer")
                .AfterPlugin("com.vrcfury.vrcfury")
                .AfterPlugin("jp.lilxyzw.lilycalinventory")
                .Run("lilMCR Param Compressor", ctx => MacaronParamCompressorPass.Execute(ctx));
        }
    }

    public static class MacaronParamCompressorPass
    {
        public const string LogPrefix = "[lilMCR Param Compressor]";

        private sealed class MaterialSyncRemapState
        {
            public readonly Dictionary<Material, Material> Remap = new Dictionary<Material, Material>();
        }

        /// <summary>
        /// Syncs local shader keywords, occlusion blue noise, and world shadow capture passes for every lilMCR material
        /// on the avatar (including animated depth, Skin Press, occlusion method, and skin switches) on NDMF build clones
        /// without mutating disk .mat assets.
        /// </summary>
        public static void SyncAnimatedDepthKeywords(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            List<Material> avatarMaterials = MacaronCore.CollectAvatarMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedDepth = MacaronCore.CollectAnimatedDepthMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedIndent = MacaronCore.CollectAnimatedIndentMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedOcc = MacaronCore.CollectAnimatedOccMethodMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedSkin = MacaronCore.CollectAnimatedSkinMaterials(ctx.AvatarRootObject);

            var candidates = new List<Material>(avatarMaterials.Count);
            var seen = new HashSet<Material>();
            for(int i = 0; i < avatarMaterials.Count; i++)
            {
                Material m = avatarMaterials[i];
                if(m != null && seen.Add(m)) candidates.Add(m);
            }
            foreach(Material m in animatedDepth) if(m != null && seen.Add(m)) candidates.Add(m);
            foreach(Material m in animatedIndent) if(m != null && seen.Add(m)) candidates.Add(m);
            foreach(Material m in animatedOcc) if(m != null && seen.Add(m)) candidates.Add(m);
            foreach(Material m in animatedSkin) if(m != null && seen.Add(m)) candidates.Add(m);
            if(candidates.Count == 0) return;

            var remap = new Dictionary<Material, Material>();
            for(int i = 0; i < candidates.Count; i++)
            {
                Material m = candidates[i];
                if(m == null || !MacaronCore.IsMacaronMaterial(m)) continue;
                bool allowDepth = animatedDepth.Contains(m);
                bool allowIndent = animatedIndent.Contains(m);
                bool allowOcc = animatedOcc.Contains(m);
                bool allowSkin = animatedSkin.Contains(m);
                if(!MacaronCore.NeedsBuildMaterialSync(m, allowDepth, allowIndent, allowOcc, allowSkin)) continue;

                if(AssetDatabase.Contains(m))
                {
                    Material clone = CloneStandaloneForBuild(m);
                    if(clone == null) continue;
                    MacaronCore.SyncShaderKeywordsForBuild(clone, allowDepth, allowIndent, allowOcc, allowSkin);
                    MacaronCore.SyncCapturePass(clone);
                    SaveAsset(ctx, clone);
                    remap[m] = clone;
                    MacaronBuildMaterialMap.RecordClone(ctx.AvatarRootObject, m, clone);
                }
                else
                {
                    MacaronCore.SyncShaderKeywordsForBuild(m, allowDepth, allowIndent, allowOcc, allowSkin);
                    MacaronCore.SyncCapturePass(m);
                }
            }
            if(remap.Count == 0) return;

            foreach(Renderer r in ctx.AvatarRootObject.GetComponentsInChildren<Renderer>(true))
            {
                if(r == null) continue;
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for(int i = 0; i < mats.Length; i++)
                {
                    Material repl;
                    if(mats[i] != null && remap.TryGetValue(mats[i], out repl))
                    {
                        mats[i] = repl;
                        changed = true;
                    }
                }
                if(changed) r.sharedMaterials = mats;
            }

            MaterialSyncRemapState state = ctx.GetState<MaterialSyncRemapState>();
            foreach(KeyValuePair<Material, Material> kv in remap)
            {
                state.Remap[kv.Key] = kv.Value;
            }
        }

        /// <summary>
        /// Remaps Renderer material-swap ObjectReference curves in avatar animation clips so keyframes pointing to
        /// original disk .mat assets use the synced build clones created during Resolving without mutating disk clips.
        /// </summary>
        public static void RemapMaterialSyncClips(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            MaterialSyncRemapState state = ctx.GetState<MaterialSyncRemapState>();
            if(state == null || state.Remap.Count == 0) return;

            var session = new MacaronBuildClipUtility.BuildClipSession(
                ctx.AvatarRootObject,
                o => ctx.IsTemporaryAsset(o),
                o => SaveAsset(ctx, o));
            foreach(AnimationClip rawClip in MacaronCore.CollectAvatarAnimationClips(ctx.AvatarRootObject))
            {
                if(rawClip == null) continue;
                EditorCurveBinding[] bindings = AnimationUtility.GetObjectReferenceCurveBindings(rawClip);
                if(bindings == null || bindings.Length == 0) continue;
                AnimationClip writableClip = null;
                for(int b = 0; b < bindings.Length; b++)
                {
                    EditorCurveBinding binding = bindings[b];
                    if(!typeof(Renderer).IsAssignableFrom(binding.type)) continue;
                    int slotIndex;
                    if(!MacaronBuildClipUtility.TryParseMaterialSlotIndex(binding.propertyName, out slotIndex)) continue;

                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(rawClip, binding);
                    if(keys == null || keys.Length == 0) continue;
                    bool changed = false;
                    for(int i = 0; i < keys.Length; i++)
                    {
                        Material src = keys[i].value as Material;
                        Material replacement;
                        if(src != null && state.Remap.TryGetValue(src, out replacement) && replacement != null && replacement != src)
                        {
                            keys[i].value = replacement;
                            changed = true;
                        }
                    }
                    if(changed)
                    {
                        if(writableClip == null) writableClip = session.GetWritableClip(rawClip);
                        if(writableClip != null) AnimationUtility.SetObjectReferenceCurve(writableClip, binding, keys);
                    }
                }
            }
            session.CommitRebindings();
        }

        private static Material CloneStandaloneForBuild(Material source)
        {
            if(source == null || source.shader == null) return null;
            Material copy = null;
            bool orphan = source.isVariant && source.parent == null;
            if(!orphan)
            {
                try { copy = new Material(source); } catch(Exception) { copy = null; }
                if(copy != null && copy.isVariant) copy.parent = null;
            }
            if(copy == null || copy.isVariant)
            {
                if(copy != null) UnityEngine.Object.DestroyImmediate(copy);
                try
                {
                    copy = new Material(source.shader) { name = source.name };
                    copy.CopyPropertiesFromMaterial(source);
                    if(copy.isVariant) copy.parent = null;
                }
                catch(Exception) { copy = null; }
            }
            if(copy != null && source.renderQueue != source.shader.renderQueue) copy.renderQueue = source.renderQueue;
            return copy;
        }

        // Parameter names of the sync layer (kept out of the candidates).
        private const string Root = "lilMCR/ParamSync/";
        private const string IsLocalName = "IsLocal";
        private const string PointerName = Root + "Ptr";
        private const string TrueName = Root + "True";
        private const string DataNumName = Root + "Num";
        private const string DataBoolName = Root + "Bool";

        private const int MaxNumbersPerState = 8;
        private const int MaxBoolsPerState = 64;
        private const float StateExitTime = 0.1f;

        private static readonly HashSet<string> VRChatParams = new HashSet<string>
        {
            IsLocalName, "PreviewMode", "Viseme", "Voice", "GestureLeft", "GestureRight", "GestureLeftWeight",
            "GestureRightWeight", "AngularY", "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude",
            "Upright", "Grounded", "Seated", "AFK", "TrackingType", "VRMode", "MuteSelf", "InStation",
            "Earmuffs", "IsOnFriendsList", "AvatarVersion", "IsAnimatorEnabled", "ScaleModified", "ScaleFactor",
            "ScaleFactorInverse", "EyeHeightAsMeters", "EyeHeightAsPercent", "VRCEmote", "VRCFaceBlendH", "VRCFaceBlendV"
        };

        private static readonly HashSet<string> VRCFTv4Params = new HashSet<string>
        {
            "EyesX", "EyesY", "LeftEyeLid", "RightEyeLid", "CombinedEyeLid", "EyesWiden", "EyesDilation", "EyesPupilDiameter",
            "EyesSqueeze", "LeftEyeX", "LeftEyeY", "RightEyeX", "RightEyeY", "LeftEyeWiden", "RightEyeWiden", "LeftEyeSqueeze",
            "RightEyeSqueeze", "LeftEyeLidExpanded", "RightEyeLidExpanded", "CombinedEyeLidExpanded", "LeftEyeLidExpandedSqueeze",
            "RightEyeLidExpandedSqueeze", "CombinedEyeLidExpandedSqueeze", "JawRight", "JawLeft", "JawForward", "JawOpen",
            "MouthApeShape", "MouthUpperRight", "MouthUpperLeft", "MouthLowerRight", "MouthLowerLeft", "MouthUpperOverturn",
            "MouthLowerOverturn", "MouthPout", "MouthSmileRight", "MouthSmileLeft", "MouthSadRight", "MouthSadLeft",
            "CheekPuffRight", "CheekPuffLeft", "CheekSuck", "MouthUpperUpRight", "MouthUpperUpLeft", "MouthLowerDownRight",
            "MouthLowerDownLeft", "MouthUpperInside", "MouthLowerInside", "MouthLowerOverlay", "TongueLongStep1", "TongueLongStep2",
            "TongueDown", "TongueUp", "TongueRight", "TongueLeft", "TongueRoll", "TongueUpLeftMorph", "TongueUpRightMorph",
            "TongueDownLeftMorph", "TongueDownRightMorph", "JawX", "MouthUpper", "MouthLower", "MouthX", "MouthUpperInsideOverturn",
            "MouthLowerInsideOverturn", "SmileSadRight", "SmileSadLeft", "SmileSad", "TongueY", "TongueX", "TongueSteps",
            "PuffSuckRight", "PuffSuckLeft", "PuffSuck", "JawOpenApe", "JawOpenPuff", "JawOpenPuffRight", "JawOpenPuffLeft",
            "JawOpenSuck", "JawOpenForward", "JawOpenOverlay", "MouthUpperUpRightUpperInside", "MouthUpperUpRightPuffRight",
            "MouthUpperUpRightApe", "MouthUpperUpRightPout", "MouthUpperUpRightOverlay", "MouthUpperUpRightSuck",
            "MouthUpperUpLeftUpperInside", "MouthUpperUpLeftPuffLeft", "MouthUpperUpLeftApe", "MouthUpperUpLeftPout",
            "MouthUpperUpLeftOverlay", "MouthUpperUpLeftSuck", "MouthUpperUpUpperInside", "MouthUpperUpInside", "MouthUpperUpPuff",
            "MouthUpperUpPuffLeft", "MouthUpperUpPuffRight", "MouthUpperUpApe", "MouthUpperUpPout", "MouthUpperUpOverlay",
            "MouthUpperUpSuck", "MouthLowerDownRightLowerInside", "MouthLowerDownRightPuffRight", "MouthLowerDownRightApe",
            "MouthLowerDownRightPout", "MouthLowerDownRightOverlay", "MouthLowerDownRightSuck", "MouthLowerDownLeftLowerInside",
            "MouthLowerDownLeftPuffLeft", "MouthLowerDownLeftApe", "MouthLowerDownLeftPout", "MouthLowerDownLeftOverlay",
            "MouthLowerDownLeftSuck", "MouthLowerDownLowerInside", "MouthLowerDownInside", "MouthLowerDownPuff",
            "MouthLowerDownPuffLeft", "MouthLowerDownPuffRight", "MouthLowerDownApe", "MouthLowerDownPout", "MouthLowerDownOverlay",
            "MouthLowerDownSuck", "SmileRightUpperOverturn", "SmileRightLowerOverturn", "SmileRightOverturn", "SmileRightApe",
            "SmileRightOverlay", "SmileRightPout", "SmileLeftUpperOverturn", "SmileLeftLowerOverturn", "SmileLeftOverturn",
            "SmileLeftApe", "SmileLeftOverlay", "SmileLeftPout", "SmileUpperOverturn", "SmileLowerOverturn", "SmileApe", "SmileOverlay",
            "SmilePout", "PuffRightUpperOverturn", "PuffRightLowerOverturn", "PuffRightOverturn", "PuffLeftUpperOverturn",
            "PuffLeftLowerOverturn", "PuffLeftOverturn", "PuffUpperOverturn", "PuffLowerOverturn", "PuffOverturn"
        };

        private static readonly string[] VRCFTv5Prefixes = { "v2/", "FT/v2/" };

        private const string FaceEmoPrefix = "FaceEmo_";
        private static readonly HashSet<string> FaceEmoCoreParams = new HashSet<string>(StringComparer.Ordinal)
        {
            "SYNC_EM_EMOTE",
            "EM_EMOTE_PATTERN",
            "SYNC_CN_EMOTE_OVERRIDE_ENABLE",
            "SYNC_CN_WAIT_FACE_EMOTE_BY_VOICE"
        };

        internal static bool IsFaceEmoCoreParam(string name)
        {
            if(string.IsNullOrEmpty(name)) return false;
            string bare = name.StartsWith(FaceEmoPrefix, StringComparison.Ordinal) ? name.Substring(FaceEmoPrefix.Length) : name;
            return FaceEmoCoreParams.Contains(bare);
        }

        private static readonly FieldInfo ParamBitWidthField = typeof(VRCExpressionParameters.Parameter).GetField("bitWidth", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo ParamBitWidthProp = typeof(VRCExpressionParameters.Parameter).GetProperty("bitWidth", BindingFlags.Public | BindingFlags.Instance);
        private static readonly FieldInfo ParamFlippedRepField = typeof(VRCExpressionParameters.Parameter).GetField("flippedRepresentation", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo ParamFlippedRepProp = typeof(VRCExpressionParameters.Parameter).GetProperty("flippedRepresentation", BindingFlags.Public | BindingFlags.Instance);

        internal static int ParamBitCost(VRCExpressionParameters.Parameter p)
        {
            if(p == null) return 0;
            if(p.valueType == VRCExpressionParameters.ValueType.Bool) return 1;
            object raw = ParamBitWidthField != null ? ParamBitWidthField.GetValue(p)
                : ParamBitWidthProp != null ? ParamBitWidthProp.GetValue(p) : null;
            if(raw != null)
            {
                try
                {
                    int bw = Convert.ToInt32(raw);
                    if(bw > 0) return Mathf.Clamp(bw, 1, 8);
                }
                catch(Exception) { }
            }
            return 8;
        }

        internal static bool IsSignedInt(VRCExpressionParameters.Parameter p)
        {
            if(p == null || p.valueType != VRCExpressionParameters.ValueType.Int) return false;
            object raw = ParamFlippedRepField != null ? ParamFlippedRepField.GetValue(p)
                : ParamFlippedRepProp != null ? ParamFlippedRepProp.GetValue(p) : null;
            return raw is bool b && b;
        }

        internal static VRCExpressionParameters.Parameter CreateEstimateParam(string name, VRCExpressionParameters.ValueType type, int bitWidth, bool signed)
        {
            var p = new VRCExpressionParameters.Parameter { name = name, valueType = type, networkSynced = true };
            if(type != VRCExpressionParameters.ValueType.Bool && bitWidth > 0)
            {
                byte bw = (byte)Mathf.Clamp(bitWidth, 1, 8);
                if(ParamBitWidthField != null)
                {
                    try { ParamBitWidthField.SetValue(p, Convert.ChangeType(bw, ParamBitWidthField.FieldType)); } catch(Exception) { }
                }
                else if(ParamBitWidthProp != null && ParamBitWidthProp.CanWrite)
                {
                    try { ParamBitWidthProp.SetValue(p, Convert.ChangeType(bw, ParamBitWidthProp.PropertyType)); } catch(Exception) { }
                }
            }
            if(type == VRCExpressionParameters.ValueType.Int && signed)
            {
                if(ParamFlippedRepField != null && ParamFlippedRepField.FieldType == typeof(bool))
                {
                    try { ParamFlippedRepField.SetValue(p, true); } catch(Exception) { }
                }
                else if(ParamFlippedRepProp != null && ParamFlippedRepProp.CanWrite && ParamFlippedRepProp.PropertyType == typeof(bool))
                {
                    try { ParamFlippedRepProp.SetValue(p, true); } catch(Exception) { }
                }
            }
            return p;
        }

        private const string KeyCannotCompress = "liltoon_MCR.param-compressor.cannot-compress";
        private const string KeyStillOverLimit = "liltoon_MCR.param-compressor.still-over-limit";

        private static readonly Localizer ReportLocalizer = new Localizer("en-us", () => new List<(string, Func<string, string>)>
        {
            ("zh-hant", key => ReportText(key, 0)),
            ("en-us", key => ReportText(key, 1)),
            ("ja-jp", key => ReportText(key, 2)),
            ("ko-kr", key => ReportText(key, 3)),
        });

        private static string ReportText(string key, int column)
        {
            if(key == KeyCannotCompress)
            {
                switch(column)
                {
                    case 0: return "lilMCR Param Compressor：角色「{0}」的同步參數超過上限（{1} / {2} bit），但找不到可安全壓縮的方案。請刪減選單或同步參數，或調整排除設定。";
                    case 2: return "lilMCR Param Compressor：アバター「{0}」の同期パラメータが上限（{1} / {2} bit）を超えていますが、安全に圧縮できるプランがありません。メニュー項目や同期パラメータを減らすか、除外設定を見直してください。";
                    case 3: return "lilMCR Param Compressor: 아바타 '{0}'의 동기화 파라미터가 한도({1} / {2} bit)를 초과했지만 안전한 압축 계획이 없습니다. 메뉴 항목이나 동기화 파라미터를 줄이거나 제외 설정을 조정하세요.";
                    default: return "lilMCR Param Compressor: Avatar '{0}' is over the synced parameter limit ({1} / {2} bits), but no safe compression plan is available. Remove some menu items/synced parameters or adjust exclusion settings.";
                }
            }
            if(key == KeyStillOverLimit)
            {
                switch(column)
                {
                    case 0: return "lilMCR Param Compressor：角色「{0}」已將參數從 {1} 壓縮至 {2} / {3} bit，但仍超過 VRChat 上限。請刪減選單或同步參數，或調高「最多輪流次數」。";
                    case 2: return "lilMCR Param Compressor：アバター「{0}」を {1} → {2} / {3} bit に圧縮しましたが、依然として VRChat の上限を超えています。メニュー項目や同期パラメータを減らすか、最大ステップ数を増やしてください。";
                    case 3: return "lilMCR Param Compressor: 아바타 '{0}'의 파라미터를 {1} → {2} / {3} bit로 압축했지만 여전히 VRChat 한도를 초과합니다. 메뉴 항목/동기화 파라미터를 줄이거나 최대 단계 수를 늘리세요.";
                    default: return "lilMCR Param Compressor: Avatar '{0}' compressed {1} -> {2} / {3} bits, which is still over VRChat's synced parameter limit. Remove some menu items/synced parameters or increase Max Sync Steps.";
                }
            }
            return null;
        }

        //------------------------------------------------------------------------------------------
        // Plan

        internal sealed class Plan
        {
            public List<VRCExpressionParameters.Parameter> Numbers = new List<VRCExpressionParameters.Parameter>();
            public List<VRCExpressionParameters.Parameter> Bools = new List<VRCExpressionParameters.Parameter>();
            public int NumbersPerState, BoolsPerState, StateCount, PointerBits, Added, Removed;
            public int Saved { get { return Removed - Added; } }
        }

        // Pointer value 0 is reserved for Remote Idle (before the wearer's first sync packet arrives);
        // active batch indices use 1 .. stateCount.
        public static int PointerBitsFor(int stateCount)
        {
            if(stateCount <= 1) return 1;
            int bits = 0;
            for(int v = stateCount; v > 0; v >>= 1) bits++;
            return bits;
        }

        private static Plan MakePlan(List<VRCExpressionParameters.Parameter> numbers, List<VRCExpressionParameters.Parameter> bools, int steps)
        {
            var plan = new Plan();
            int nps = Mathf.Clamp(Mathf.CeilToInt((float)numbers.Count / steps), 1, MaxNumbersPerState);
            int bps = Mathf.Clamp(Mathf.CeilToInt((float)bools.Count / steps), 1, MaxBoolsPerState);
            // Sharing one slot with a single value saves nothing.
            if(numbers.Count > nps) { plan.Numbers.AddRange(numbers); plan.NumbersPerState = nps; }
            if(bools.Count > bps) { plan.Bools.AddRange(bools); plan.BoolsPerState = bps; }
            plan.StateCount = Math.Max(
                plan.Numbers.Count > 0 ? Mathf.CeilToInt((float)plan.Numbers.Count / nps) : 0,
                plan.Bools.Count > 0 ? Mathf.CeilToInt((float)plan.Bools.Count / bps) : 0);
            if(plan.StateCount == 0) return plan;
            plan.PointerBits = PointerBitsFor(plan.StateCount);
            plan.Added = plan.PointerBits + 8 * plan.NumbersPerState + plan.BoolsPerState;
            int removed = 0;
            for(int i = 0; i < plan.Numbers.Count; i++) removed += ParamBitCost(plan.Numbers[i]);
            for(int i = 0; i < plan.Bools.Count; i++) removed += ParamBitCost(plan.Bools[i]);
            plan.Removed = removed;
            return plan;
        }

        // Fewest actual states first (least delay), then fewest compressed parameters, then most bits saved.
        internal static Plan ChoosePlan(List<VRCExpressionParameters.Parameter> numbers, List<VRCExpressionParameters.Parameter> bools,
            int cost, int limit, int maxSteps)
        {
            var none = new List<VRCExpressionParameters.Parameter>();
            Plan bestFit = null;
            Plan bestOverflow = null;
            for(int steps = 2; steps <= maxSteps; steps++)
            {
                Plan[] variants = { MakePlan(none, bools, steps), MakePlan(numbers, none, steps), MakePlan(numbers, bools, steps) };
                foreach(Plan p in variants)
                {
                    // Per-state caps (MaxNumbersPerState / MaxBoolsPerState) can need more steps than allowed.
                    if(p.StateCount == 0 || p.StateCount > maxSteps || p.Saved <= 0) continue;
                    if(cost - p.Saved <= limit)
                    {
                        if(bestFit == null || IsBetterFit(p, bestFit)) bestFit = p;
                    }
                    else if(bestOverflow == null || p.Saved > bestOverflow.Saved)
                    {
                        bestOverflow = p;
                    }
                }
            }
            return bestFit ?? bestOverflow;       // overflow: the most that can be saved (the SDK will still report the error)
        }

        private static bool IsBetterFit(Plan candidate, Plan current)
        {
            if(candidate.StateCount != current.StateCount) return candidate.StateCount < current.StateCount;
            int candCount = candidate.Numbers.Count + candidate.Bools.Count;
            int curCount = current.Numbers.Count + current.Bools.Count;
            if(candCount != curCount) return candCount < curCount;
            return candidate.Saved > current.Saved;
        }

        //------------------------------------------------------------------------------------------

        // The component's values, kept for the Optimizing pass after the component itself is gone.
        internal sealed class Settings
        {
            public int maxSyncSteps = 8;
            public bool excludeBools, excludeInts, excludeFloats;
            public string[] excludedPrefixes, excludedSuffixes;

            public static Settings From(MacaronParamCompressor c)
            {
                if(c == null) return null;
                return new Settings
                {
                    maxSyncSteps = c.maxSyncSteps,
                    excludeBools = c.excludeBools,
                    excludeInts = c.excludeInts,
                    excludeFloats = c.excludeFloats,
                    excludedPrefixes = c.excludedPrefixes != null ? (string[])c.excludedPrefixes.Clone() : null,
                    excludedSuffixes = c.excludedSuffixes != null ? (string[])c.excludedSuffixes.Clone() : null,
                };
            }
        }

        private sealed class BuildState
        {
            public Settings Settings;
        }

        private static MacaronParamCompressor FirstActive(MacaronParamCompressor[] comps)
        {
            for(int i = 0; i < comps.Length; i++)
            {
                MacaronParamCompressor c = comps[i];
                if(c != null && c.enabled && c.gameObject.activeInHierarchy) return c;
            }
            return null;
        }

        // Resolving: remember the settings and remove every component.
        public static void TakeSettings(BuildContext ctx)
        {
            MacaronParamCompressor[] all = ctx.AvatarRootObject.GetComponentsInChildren<MacaronParamCompressor>(true);
            if(all.Length == 0) return;
            BuildState state = ctx.GetState<BuildState>();
            MacaronParamCompressor active = FirstActive(all);
            if(state.Settings == null && active != null) state.Settings = Settings.From(active);
            for(int i = 0; i < all.Length; i++) RemoveSettings(all[i], ctx.AvatarRootObject);
        }

        public static void Execute(BuildContext ctx)
        {
            BuildState state = ctx.GetState<BuildState>();
            // A component that reached the avatar after Resolving (added by another tool) still counts.
            MacaronParamCompressor[] late = ctx.AvatarRootObject.GetComponentsInChildren<MacaronParamCompressor>(true);
            MacaronParamCompressor active = FirstActive(late);
            if(state.Settings == null && active != null) state.Settings = Settings.From(active);
            for(int i = 0; i < late.Length; i++) RemoveSettings(late[i], ctx.AvatarRootObject);
            if(state.Settings == null) return;
            Run(ctx, state.Settings);
        }

        private static void Run(BuildContext ctx, Settings settings)
        {
            VRCAvatarDescriptor descriptor = ctx.AvatarRootObject.GetComponent<VRCAvatarDescriptor>();
            VRCExpressionParameters source = descriptor != null ? descriptor.expressionParameters : null;
            if(source == null || source.parameters == null) return;

            int limit = VRCExpressionParameters.MAX_PARAMETER_COST;
            int cost = source.CalcTotalCost();
            if(cost <= limit)
            {
                Debug.Log(LogPrefix + " " + ctx.AvatarRootObject.name + ": " + cost + " / " + limit + " bits, within the limit. Nothing is compressed.");
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, cost, cost);
                return;
            }

            // Candidates (deduplicated by parameter name, matching MacaronParamEstimate)
            var byName = new Dictionary<string, VRCExpressionParameters.Parameter>(StringComparer.Ordinal);
            foreach(VRCExpressionParameters.Parameter p in source.parameters)
            {
                if(p == null || string.IsNullOrEmpty(p.name) || !p.networkSynced) continue;
                byName[p.name] = p;
            }
            var numbers = new List<VRCExpressionParameters.Parameter>();
            var bools = new List<VRCExpressionParameters.Parameter>();
            foreach(VRCExpressionParameters.Parameter p in byName.Values)
            {
                if(IsExcluded(p.name, p.valueType, settings) || IsSignedInt(p)) continue;
                if(p.valueType == VRCExpressionParameters.ValueType.Bool) bools.Add(p);
                else numbers.Add(p);
            }

            Plan plan = ChoosePlan(numbers, bools, cost, limit, Mathf.Clamp(settings.maxSyncSteps, 2, 32));
            if(plan == null)
            {
                Debug.LogWarning(LogPrefix + " " + ctx.AvatarRootObject.name + ": over the synced parameter limit (" + cost + " / " + limit + " bits), but there is nothing that compression can save. Remove some menu items.");
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, cost, cost);
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyCannotCompress,
                    ctx.AvatarRootObject.name, cost.ToString(), limit.ToString());
                return;
            }

            // FX controller (copied first when it is still the user's own asset).
            AnimatorController fx = WritableFx(ctx, descriptor);
            if(fx == null)
            {
                Debug.LogWarning(LogPrefix + " " + ctx.AvatarRootObject.name + ": no FX animator controller, nothing is compressed.");
                return;
            }

            // Expression Parameters: always a clone (the original asset is never touched).
            VRCExpressionParameters exprParams = UnityEngine.Object.Instantiate(source);
            exprParams.name = source.name;
            SaveAsset(ctx, exprParams);
            descriptor.expressionParameters = exprParams;

            var compressed = new HashSet<string>(plan.Numbers.Select(p => p.name).Concat(plan.Bools.Select(p => p.name)));
            foreach(VRCExpressionParameters.Parameter p in exprParams.parameters)
            {
                if(p != null && compressed.Contains(p.name)) p.networkSynced = false;
            }

            Build(ctx, fx, exprParams, plan);
            EditorUtility.SetDirty(exprParams);

            int after = exprParams.CalcTotalCost();
            MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, cost, after);
            string summary = ctx.AvatarRootObject.name + ": " + cost + " -> " + after + " / " + limit + " bits (" + plan.Numbers.Count + " Int/Float, "
                + plan.Bools.Count + " Bool parameters take turns in " + plan.StateCount + " steps).";
            if(after <= limit)
            {
                Debug.Log(LogPrefix + " " + summary);
            }
            else
            {
                Debug.LogWarning(LogPrefix + " " + summary + " Still over the limit: remove some menu items.");
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyStillOverLimit,
                    ctx.AvatarRootObject.name, cost.ToString(), after.ToString(), limit.ToString());
            }
        }

        private static void SaveAsset(BuildContext ctx, UnityEngine.Object obj)
        {
            if(ctx == null || obj == null) return;
            if(ctx.AssetSaver != null) ctx.AssetSaver.SaveAsset(obj);
            else if(ctx.AssetContainer != null) AssetDatabase.AddObjectToAsset(obj, ctx.AssetContainer);
        }

        // s may be null (estimate for an avatar without the component: default settings).
        internal static bool IsExcluded(string name, VRCExpressionParameters.ValueType type, Settings s)
        {
            if(string.IsNullOrEmpty(name)) return true;
            if(name.StartsWith(Root, StringComparison.Ordinal)) return true;
            if(VRChatParams.Contains(name) || VRCFTv4Params.Contains(name)) return true;
            foreach(string prefix in VRCFTv5Prefixes) if(name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            if(IsFaceEmoCoreParam(name)) return true;
            if(s == null) return false;

            switch(type)
            {
                case VRCExpressionParameters.ValueType.Bool: if(s.excludeBools) return true; break;
                case VRCExpressionParameters.ValueType.Int: if(s.excludeInts) return true; break;
                case VRCExpressionParameters.ValueType.Float: if(s.excludeFloats) return true; break;
            }
            if(s.excludedPrefixes != null)
                foreach(string prefix in s.excludedPrefixes) if(!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            if(s.excludedSuffixes != null)
                foreach(string suffix in s.excludedSuffixes) if(!string.IsNullOrEmpty(suffix) && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void RemoveSettings(MacaronParamCompressor settings, GameObject avatarRoot)
        {
            if(settings == null) return;
            GameObject go = settings.gameObject;
            // The prefab object holds nothing else: remove it entirely; otherwise only the component.
            // Never destroy the avatar root or the shared lilMCR container GameObject.
            bool onlyThis = go.transform.childCount == 0 && go.GetComponents<Component>().Length == 2;
            if(onlyThis && go != avatarRoot && go.transform.parent != null && go.name != MacaronContainer.RootName)
                UnityEngine.Object.DestroyImmediate(go);
            else
                UnityEngine.Object.DestroyImmediate(settings);
        }

        //------------------------------------------------------------------------------------------
        // FX controller

        private static AnimatorController WritableFx(BuildContext ctx, VRCAvatarDescriptor descriptor)
        {
            VRCAvatarDescriptor.CustomAnimLayer[] layers = descriptor.baseAnimationLayers;
            if(layers == null) return null;
            int fxIndex = Array.FindIndex(layers, l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
            if(fxIndex < 0 || layers[fxIndex].isDefault) return null;
            AnimatorController fx = layers[fxIndex].animatorController as AnimatorController;
            if(fx == null) return null;

            string path = AssetDatabase.GetAssetPath(fx);
            string containerPath = ctx.AssetContainer != null ? AssetDatabase.GetAssetPath(ctx.AssetContainer) : string.Empty;
            if(!ctx.IsTemporaryAsset(fx) && (string.IsNullOrEmpty(path) || !IsTemporary(path, containerPath)))
            {
                // Still the user's controller (no Modular Avatar copy): clone cleanly into NDMF's AssetSaver
                // (works for both disk and in-memory NDMF AssetContainers without stray disk .controller files).
                AnimatorController cloned = MacaronBuildClipUtility.CloneControllerStandalone(fx, ctx.AvatarRootObject, o => SaveAsset(ctx, o));
                if(cloned == null) return null;
                fx = cloned;
                layers[fxIndex].animatorController = fx;
                descriptor.baseAnimationLayers = layers;
            }
            return fx;
        }

        // Assets made during this build: the asset container itself, NDMF's generated folders, or the container's own
        // folder. Never a whole top-level folder such as "Assets", so the user's own assets are not mistaken for it.
        private static bool IsTemporary(string path, string containerPath)
        {
            if(string.IsNullOrEmpty(path)) return false;
            if(path.StartsWith("Assets/ZZZ_GeneratedAssets/", StringComparison.Ordinal) ||
               path.StartsWith("Packages/nadena.dev.ndmf/", StringComparison.Ordinal)) return true;
            if(string.IsNullOrEmpty(containerPath)) return false;
            if(path == containerPath) return true;
            string folder = System.IO.Path.GetDirectoryName(containerPath).Replace('\\', '/');
            if(folder.IndexOf('/') < 0) return false;                     // container directly under Assets / Packages
            return path.StartsWith(folder + "/", StringComparison.Ordinal);
        }

        //------------------------------------------------------------------------------------------
        // Animator

        private static void CountWriteDefaults(AnimatorStateMachine sm, ref int on, ref int off)
        {
            if(sm == null) return;
            foreach(ChildAnimatorState s in sm.states)
            {
                if(s.state == null || s.state.name.StartsWith("Warning from VRCFury", StringComparison.Ordinal)) continue;
                if(s.state.writeDefaultValues) on++; else off++;
            }
            foreach(ChildAnimatorStateMachine sub in sm.stateMachines)
            {
                CountWriteDefaults(sub.stateMachine, ref on, ref off);
            }
        }

        private static void Build(BuildContext ctx, AnimatorController fx, VRCExpressionParameters exprParams, Plan plan)
        {
            // Write Defaults: follow most of the avatar's states (including sub-state machines).
            int on = 0, off = 0;
            foreach(AnimatorControllerLayer l in fx.layers) CountWriteDefaults(l.stateMachine, ref on, ref off);
            bool wd = on > off;
            if(fx.parameters == null)
                throw new InvalidOperationException(LogPrefix + " AnimatorController parameters array is null.");
            if(exprParams.parameters == null) exprParams.parameters = Array.Empty<VRCExpressionParameters.Parameter>();

            // Parameters
            if(!fx.parameters.Any(x => x.name == IsLocalName)) fx.AddParameter(IsLocalName, AnimatorControllerParameterType.Bool);
            if(!fx.parameters.Any(x => x.name == TrueName))
            {
                fx.AddParameter(new AnimatorControllerParameter { name = TrueName, type = AnimatorControllerParameterType.Bool, defaultBool = true });
            }
            var added = new List<VRCExpressionParameters.Parameter>();
            for(int i = 0; i < plan.PointerBits; i++) AddSynced(fx, added, PointerName + i, VRCExpressionParameters.ValueType.Bool);
            for(int i = 0; i < plan.NumbersPerState && plan.Numbers.Count > 0; i++) AddSynced(fx, added, DataNumName + i, VRCExpressionParameters.ValueType.Int);
            for(int i = 0; i < plan.BoolsPerState && plan.Bools.Count > 0; i++) AddSynced(fx, added, DataBoolName + i, VRCExpressionParameters.ValueType.Bool);
            exprParams.parameters = exprParams.parameters.Concat(added).ToArray();

            // Layer
            string layerName = fx.MakeUniqueLayerName("lilMCR Param Sync");
            var machine = new AnimatorStateMachine
            {
                name = layerName,
                hideFlags = HideFlags.HideInHierarchy,
                anyStatePosition = new Vector3(20, -90),
                exitPosition = new Vector3(20, -60),
                entryPosition = new Vector3(20, -30)
            };
            SaveAsset(ctx, machine);
            fx.AddLayer(new AnimatorControllerLayer
            {
                name = layerName, blendingMode = AnimatorLayerBlendingMode.Override, defaultWeight = 1f, stateMachine = machine
            });

            AnimatorState entry = machine.AddState("Entry Selector", new Vector3(0, 60));
            entry.writeDefaultValues = wd;
            entry.motion = DummyClip(ctx, "Entry Selector");
            machine.defaultState = entry;

            AnimatorControllerParameter isLocalParam = fx.parameters.FirstOrDefault(x => x.name == IsLocalName);
            AnimatorControllerParameterType isLocalType = isLocalParam != null ? isLocalParam.type : AnimatorControllerParameterType.Bool;
            AnimatorStateMachine local = SubMachine(machine, entry, false, isLocalType);
            AnimatorStateMachine remote = SubMachine(machine, entry, true, isLocalType);

            // Safe fallback when pointer bits do not match any batch (non-power-of-2 StateCount or packet tearing).
            AnimatorState remoteIdle = remote.AddState("Remote Idle", new Vector3(0, 0));
            remoteIdle.writeDefaultValues = wd;
            remoteIdle.motion = DummyClip(ctx, "Remote Idle");
            AnimatorStateTransition idleExit = remoteIdle.AddExitTransition();
            idleExit.hasExitTime = false;
            idleExit.exitTime = 0f;
            idleExit.hasFixedDuration = true;
            idleExit.duration = 0f;
            idleExit.offset = 0f;
            idleExit.AddCondition(AnimatorConditionMode.If, 0, TrueName);
            remote.defaultState = remoteIdle;

            // States: local "Set" cycles through the batches and copies values into the shared sync parameters,
            // remote "Get" reads the pointer and copies them back.
            int nps = Math.Max(1, plan.NumbersPerState), bps = Math.Max(1, plan.BoolsPerState);
            AnimatorState prevExtra = null;
            Vector3 setPos = new Vector3(0, 60), getPos = new Vector3(0, 60);
            for(int i = 0; i < plan.StateCount; i++)
            {
                int ptr = i + 1;
                AnimatorState set = local.AddState("Local Set #" + i, setPos);
                set.writeDefaultValues = wd;
                set.motion = DummyClip(ctx, set.name);
                VRCAvatarParameterDriver setDriver = set.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                if(setDriver == null)
                    throw new InvalidOperationException(LogPrefix + " Failed to attach VRCAvatarParameterDriver to state '" + set.name + "'. "
                        + "Verify the VRChat SDK assembly is valid and no script conflicts prevent StateMachineBehaviour attachment.");
                setDriver.localOnly = false;
                if(setDriver.parameters == null) setDriver.parameters = new List<VRC_AvatarParameterDriver.Parameter>();
                for(int bit = 0; bit < plan.PointerBits; bit++)
                {
                    setDriver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Set, name = PointerName + bit, value = ((ptr >> bit) & 1) == 1 ? 1f : 0f
                    });
                }

                AnimatorState get = remote.AddState("Remote Get #" + i, getPos);
                get.writeDefaultValues = wd;
                get.motion = DummyClip(ctx, get.name);
                VRCAvatarParameterDriver getDriver = get.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                if(getDriver == null)
                    throw new InvalidOperationException(LogPrefix + " Failed to attach VRCAvatarParameterDriver to state '" + get.name + "'. "
                        + "Verify the VRChat SDK assembly is valid and no script conflicts prevent StateMachineBehaviour attachment.");
                getDriver.localOnly = false;
                if(getDriver.parameters == null) getDriver.parameters = new List<VRC_AvatarParameterDriver.Parameter>();

                bool last = i == plan.StateCount - 1;
                AnimatorState extra = local.AddState("Extra Sync Frame #" + i, setPos + new Vector3(last ? -300 : 300, 0));
                extra.writeDefaultValues = wd;
                extra.motion = DummyClip(ctx, extra.name);
                Transition(set, extra, true);

                AnimatorTransition entryTr = remote.AddEntryTransition(get);
                for(int bit = 0; bit < plan.PointerBits; bit++)
                {
                    entryTr.AddCondition(((ptr >> bit) & 1) == 1 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, PointerName + bit);
                }
                AnimatorStateTransition exit = get.AddExitTransition();
                exit.hasExitTime = false;
                exit.exitTime = 0f;
                exit.hasFixedDuration = true;
                exit.duration = 0f;
                exit.offset = 0f;
                exit.AddCondition(AnimatorConditionMode.If, 0, TrueName);

                if(i == 0)
                {
                    local.defaultState = set;
                    setPos.x += 300;
                }
                else if(prevExtra != null)
                {
                    Transition(prevExtra, set, false).AddCondition(AnimatorConditionMode.If, 0, TrueName);
                }
                if(last) Transition(extra, local.defaultState, false).AddCondition(AnimatorConditionMode.If, 0, TrueName);
                prevExtra = extra;

                for(int k = 0; k < nps; k++)
                {
                    int idx = i * nps + k;
                    if(idx >= plan.Numbers.Count) break;
                    VRCExpressionParameters.Parameter p = plan.Numbers[idx];
                    if(p.valueType == VRCExpressionParameters.ValueType.Int) CopyInt(fx, setDriver, getDriver, p.name, DataNumName + k, p.defaultValue);
                    else CopyFloat(fx, setDriver, getDriver, p.name, DataNumName + k, p.defaultValue);
                }
                for(int k = 0; k < bps; k++)
                {
                    int idx = i * bps + k;
                    if(idx >= plan.Bools.Count) break;
                    VRCExpressionParameters.Parameter bp = plan.Bools[idx];
                    CopyBool(fx, setDriver, getDriver, bp.name, DataBoolName + k, bp.defaultValue);
                }

                setPos.y += 100;
                getPos.y += 60;
            }

            EditorUtility.SetDirty(fx);
        }

        private static void AddSynced(AnimatorController fx, List<VRCExpressionParameters.Parameter> list, string name, VRCExpressionParameters.ValueType type)
        {
            if(!fx.parameters.Any(x => x.name == name))
            {
                fx.AddParameter(name, type == VRCExpressionParameters.ValueType.Bool ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Int);
            }
            list.Add(new VRCExpressionParameters.Parameter { name = name, valueType = type, saved = false, defaultValue = 0f, networkSynced = true });
        }

        private static AnimatorStateMachine SubMachine(AnimatorStateMachine parent, AnimatorState entry, bool remote, AnimatorControllerParameterType isLocalType)
        {
            AnimatorStateMachine m = parent.AddStateMachine(remote ? "Remote User (Get)" : "Local User (Set)", new Vector3(remote ? 200 : -200, 160));
            m.entryPosition = new Vector3(remote ? -260 : 20, -30);
            m.exitPosition = new Vector3(remote ? 300 : 20, remote ? -30 : -60);
            m.anyStatePosition = new Vector3(20, remote ? -30 : -90);
            m.parentStateMachinePosition = new Vector3(0, remote ? -70 : -130);

            AnimatorStateTransition t = entry.AddTransition(m);
            t.hasExitTime = false;
            t.exitTime = 0f;
            t.hasFixedDuration = true;
            t.duration = 0f;
            t.offset = 0f;
            if(isLocalType == AnimatorControllerParameterType.Bool)
                t.AddCondition(remote ? AnimatorConditionMode.IfNot : AnimatorConditionMode.If, 0, IsLocalName);
            else if(isLocalType == AnimatorControllerParameterType.Int)
                t.AddCondition(remote ? AnimatorConditionMode.Less : AnimatorConditionMode.Greater, remote ? 1f : 0f, IsLocalName);
            else
                t.AddCondition(remote ? AnimatorConditionMode.Less : AnimatorConditionMode.Greater, remote ? 0.992f : 0.008f, IsLocalName);
            return m;
        }

        private static AnimatorStateTransition Transition(AnimatorState from, AnimatorState to, bool hasExitTime)
        {
            AnimatorStateTransition t = from.AddTransition(to);
            t.canTransitionToSelf = false;
            t.hasExitTime = hasExitTime;
            t.exitTime = hasExitTime ? StateExitTime : 0f;
            t.hasFixedDuration = true;
            t.offset = 0f;
            t.duration = 0f;
            return t;
        }

        // A state needs a 1-second motion clip so normalized "exit time" (0.1) advances by 0.1 s instead of 1 frame.
        private static AnimationClip DummyClip(BuildContext ctx, string name)
        {
            var clip = new AnimationClip { name = name + "_dummy" };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("_lilMCR_dummy", typeof(GameObject), "m_IsActive"), new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 1f)));
            SaveAsset(ctx, clip);
            return clip;
        }

        private static void EnsureParam(AnimatorController fx, string name, AnimatorControllerParameterType type, float defaultValue)
        {
            AnimatorControllerParameter[] ps = fx.parameters;
            int idx = Array.FindIndex(ps, x => x != null && x.name == name);
            if(idx < 0)
            {
                var p = new AnimatorControllerParameter { name = name, type = type };
                if(type == AnimatorControllerParameterType.Bool) p.defaultBool = defaultValue != 0f;
                else if(type == AnimatorControllerParameterType.Int) p.defaultInt = Mathf.RoundToInt(defaultValue);
                else if(type == AnimatorControllerParameterType.Float) p.defaultFloat = defaultValue;
                fx.AddParameter(p);
                return;
            }

            if(defaultValue == 0f) return;
            AnimatorControllerParameter existing = ps[idx];
            bool changed = false;
            if(existing.type == AnimatorControllerParameterType.Bool && !existing.defaultBool)
            {
                existing.defaultBool = true;
                changed = true;
            }
            else if(existing.type == AnimatorControllerParameterType.Int && existing.defaultInt == 0)
            {
                int v = Mathf.RoundToInt(defaultValue);
                if(v != 0) { existing.defaultInt = v; changed = true; }
            }
            else if(existing.type == AnimatorControllerParameterType.Float && existing.defaultFloat == 0f)
            {
                existing.defaultFloat = defaultValue;
                changed = true;
            }
            if(changed) fx.parameters = ps;
        }

        private static void CopyInt(AnimatorController fx, VRCAvatarParameterDriver set, VRCAvatarParameterDriver get, string param, string sync, float defaultValue)
        {
            EnsureParam(fx, param, AnimatorControllerParameterType.Int, defaultValue);
            set.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Copy, name = sync, source = param });
            get.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Copy, name = param, source = sync });
        }

        private static void CopyFloat(AnimatorController fx, VRCAvatarParameterDriver set, VRCAvatarParameterDriver get, string param, string sync, float defaultValue)
        {
            EnsureParam(fx, param, AnimatorControllerParameterType.Float, defaultValue);
            set.parameters.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Copy, name = sync, source = param,
                convertRange = true, sourceMin = -1, sourceMax = 1, destMin = 0, destMax = 254
            });
            get.parameters.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Copy, name = param, source = sync,
                convertRange = true, sourceMin = 0, sourceMax = 254, destMin = -1, destMax = 1
            });
        }

        private static void CopyBool(AnimatorController fx, VRCAvatarParameterDriver set, VRCAvatarParameterDriver get, string param, string sync, float defaultValue)
        {
            EnsureParam(fx, param, AnimatorControllerParameterType.Bool, defaultValue);
            set.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Copy, name = sync, source = param });
            get.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Copy, name = param, source = sync });
        }
    }
}
