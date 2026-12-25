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
            // Also sync Light Adjuster ShadowDirection defaults (and PCSS Inactive clips if rotated in Scene View)
            // strictly on the build clone before Modular Avatar merges parameters and FX layers.
            // After Color Changer, whose material copies replace the renderer materials this scan reads.
            InPhase(BuildPhase.Resolving)
                .AfterPlugin("liltoon_MCR.color-changer")
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR: sync material keywords & capture pass", ctx => MacaronParamCompressorPass.SyncAnimatedDepthKeywords(ctx))
                .Then.Run("lilMCR: sync shadow direction defaults", ctx => MacaronParamCompressorPass.SyncShadowDirectionDefaultsForBuild(ctx))
                .Then.Run("lilMCR: sync Local Only lights", ctx => MacaronParamCompressorPass.SyncLocalOnlyLightsForBuild(ctx));
            // The settings are read and the component removed first, so Avatar Optimizer never meets an unknown
            // component ("unknown component" warning, and less optimization around it).
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR Param Compressor: read settings", ctx => MacaronParamCompressorPass.TakeSettings(ctx));
            InPhase(BuildPhase.Generating)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("lilMCR: one menu", ctx => MacaronLightAdjuster.PlaceModulesInRootMenu(ctx.AvatarRootObject));
            // Remap material-swap animation clips to any cloned build materials created during Resolving, then
            // capture a pre-AAO animator range snapshot (after MA has merged everything, before AAO's
            // EntryExitToBlendTree converts Int layers to Float BlendTrees and wraps Set drivers in __AAO_tmp_).
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("liltoon_MCR.color-changer")
                .BeforePlugin("macaron.lilmcr-hair")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("lilMCR: remap material sync clips", ctx => MacaronParamCompressorPass.RemapMaterialSyncClips(ctx))
                .Then.Run("lilMCR Param Compressor: capture pre-AAO snapshot", ctx => MacaronParamCompressorPass.CapturePreAaoSnapshot(ctx));
            // After Modular Avatar / Avatar Optimizer / VRCFury / lilycalInventory have finished, so the merged parameters are final.
            InPhase(BuildPhase.Optimizing)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("com.anatawa12.avatar-optimizer")
                .AfterPlugin("com.vrcfury.vrcfury")
                .AfterPlugin("jp.lilxyzw.lilycalinventory")
                .Run("lilMCR: Offset Rim height gradient", ctx => MacaronRimGradientPass.Execute(ctx))
                .Then.Run("lilMCR: textures of unused features", ctx => MacaronParamCompressorPass.ClearUnusedTextures(ctx))
                .Then.Run("lilMCR Param Compressor", ctx => MacaronParamCompressorPass.Execute(ctx));
        }
    }

    public static class MacaronParamCompressorPass
    {
        public const string LogPrefix = "[lilMCR Param Compressor]";

        private sealed class MaterialSyncRemapState
        {
            public readonly Dictionary<Material, Material> Remap = new Dictionary<Material, Material>();
            public bool UnusedTextures;     // a clone holds textures of a feature that is off
        }

        /// <summary>
        /// Syncs local shader keywords, occlusion blue noise, and world shadow capture passes for every lilMCR material
        /// on the avatar (including animated depth, Skin Press, occlusion method, skin, and look switches) on NDMF build clones
        /// without mutating disk .mat assets.
        /// </summary>
        public static void SyncAnimatedDepthKeywords(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            List<Material> avatarMaterials = MacaronCore.CollectAvatarMaterials(ctx.AvatarRootObject);
            // The list covers what clips and components refer to, so the scan below can only name materials that are in it.
            if(!avatarMaterials.Exists(MacaronCore.IsMacaronMaterial)) return;
            MacaronCore.AnimatedMaterials animated = MacaronCore.CollectAnimatedMaterials(ctx.AvatarRootObject);
            HashSet<Material> animatedDepth = animated.Depth, animatedIndent = animated.Indent, animatedOcc = animated.OccMethod, animatedSkin = animated.Skin;
            Dictionary<Material, MacaronLook> animatedLook = animated.Look;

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
            foreach(Material m in animatedLook.Keys) if(m != null && seen.Add(m)) candidates.Add(m);
            if(candidates.Count == 0) return;

            var remap = new Dictionary<Material, Material>();
            bool unusedTextures = false;
            for(int i = 0; i < candidates.Count; i++)
            {
                Material m = candidates[i];
                if(m == null || !MacaronCore.IsMacaronMaterial(m)) continue;
                bool allowDepth = animatedDepth.Contains(m);
                bool allowIndent = animatedIndent.Contains(m);
                bool allowOcc = animatedOcc.Contains(m);
                bool allowSkin = animatedSkin.Contains(m);
                MacaronLook keepLook;
                animatedLook.TryGetValue(m, out keepLook);
                if(!MacaronCore.NeedsBuildMaterialSync(m, allowDepth, allowIndent, allowOcc, allowSkin, keepLook)
                    && !MacaronCore.ClearUnusedTextures(m, false)) continue;

                if(AssetDatabase.Contains(m))
                {
                    Material clone = CloneStandaloneForBuild(m);
                    if(clone == null) continue;
                    MacaronCore.SyncShaderKeywordsForBuild(clone, allowDepth, allowIndent, allowOcc, allowSkin, keepLook);
                    MacaronCore.SyncCapturePass(clone);
                    unusedTextures |= MacaronCore.ClearUnusedTextures(clone, false);
                    SaveAsset(ctx, clone);
                    remap[m] = clone;
                    MacaronBuildMaterialMap.RecordClone(ctx.AvatarRootObject, m, clone);
                }
                else
                {
                    MacaronCore.SyncShaderKeywordsForBuild(m, allowDepth, allowIndent, allowOcc, allowSkin, keepLook);
                    MacaronCore.SyncCapturePass(m);
                }
            }
            if(remap.Count == 0) return;

            ReplaceRendererMaterials(ctx.AvatarRootObject, remap);
            ReplaceVrcFuryMaterials(ctx.AvatarRootObject, remap);

            MaterialSyncRemapState state = ctx.GetState<MaterialSyncRemapState>();
            state.UnusedTextures = unusedTextures;
            foreach(KeyValuePair<Material, Material> kv in remap)
            {
                state.Remap[kv.Key] = kv.Value;
            }
        }

        /// <summary>Empties the texture slots of features that the finished build copies have compiled out. No animation can
        /// change a keyword, so from here on nothing can read them.</summary>
        public static void ClearUnusedTextures(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null || !ctx.GetState<MaterialSyncRemapState>().UnusedTextures) return;
            var materials = new HashSet<Material>(MacaronCore.CollectAvatarMaterials(ctx.AvatarRootObject));
            // Unity does not list what a controller refers to that exists only in memory, as after Avatar Optimizer.
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(ctx.AvatarRootObject))
                foreach(EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(scoped.Clip))
                    foreach(ObjectReferenceKeyframe key in AnimationUtility.GetObjectReferenceCurve(scoped.Clip, binding))
                        if(key.value is Material swapped && swapped != null) materials.Add(swapped);
            foreach(Material m in materials)
            {
                // IsTemporaryAsset is also true for a material that lives in the user's scene. Other plugins (Avatar Optimizer
                // copies every material) report their copies to NDMF only.
                bool ownCopy = EditorUtility.IsPersistent(m) || MacaronBuildMaterialMap.ResolveOriginal(ctx.AvatarRootObject, m) != m
                    || ObjectRegistry.GetReference(m).Object != m;
                if(!ownCopy || !ctx.IsTemporaryAsset(m)) continue;
                if(MacaronCore.ClearUnusedTextures(m, true)) EditorUtility.SetDirty(m);
            }
        }

        private static void ReplaceRendererMaterials(GameObject avatar, Dictionary<Material, Material> remap)
        {
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(r == null) continue;
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for(int i = 0; i < mats.Length; i++)
                {
                    Material repl;
                    if(mats[i] != null && remap.TryGetValue(mats[i], out repl) && repl != null)
                    {
                        mats[i] = repl;
                        changed = true;
                    }
                }
                if(changed) r.sharedMaterials = mats;
            }
        }

        // VRCFury makes the clips of its "Material Swap" actions after NDMF has finished, from the materials its components
        // reference. Any material reference in its serialized data is handled, so it depends on no version of VRCFury.
        private static void ReplaceVrcFuryMaterials(GameObject avatar, Dictionary<Material, Material> remap)
        {
            Type type = VrcParamApi.VrcFuryComponentType;
            if(type == null) return;
            foreach(Component c in avatar.GetComponentsInChildren(type, true))
            {
                if(c == null || EditorUtility.IsPersistent(c)) continue;
                using(var so = new SerializedObject(c))
                {
                    // [SerializeReference] data can point back at itself.
                    var seenReferences = new HashSet<long>();
                    bool changed = false, enter = true;
                    SerializedProperty p = so.GetIterator();
                    while(p.Next(enter))
                    {
                        enter = p.propertyType == SerializedPropertyType.Generic
                            || (p.propertyType == SerializedPropertyType.ManagedReference && seenReferences.Add(p.managedReferenceId));
                        if(p.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var current = p.objectReferenceValue as Material;
                        Material replacement;
                        if(current == null || !remap.TryGetValue(current, out replacement) || replacement == null) continue;
                        p.objectReferenceValue = replacement;
                        changed = true;
                    }
                    if(changed) so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        /// <summary>
        /// Syncs Light Adjuster's ShadowDirection default parameters (and PCSS Inactive clips when the PCSS rig was
        /// rotated in Scene View) on the NDMF build copy before Modular Avatar merges parameters and FX controllers.
        /// Never mutates disk assets or Undo.
        /// </summary>
        public static void SyncShadowDirectionDefaultsForBuild(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            try
            {
                MacaronLightAdjuster.SyncShadowDirectionForBuild(
                    ctx.AvatarRootObject,
                    o => ctx.IsTemporaryAsset(o),
                    o => SaveAsset(ctx, o));
            }
            catch(Exception e)
            {
                Debug.LogWarning("[lilMCR] Failed to sync ShadowDirection defaults for build: " + e.Message);
            }
        }

        /// <summary>
        /// Lets the depth light and the PCSS light run for other players when a material they can see needs them, although the
        /// Light Adjuster was made while every material was Local Only. Never mutates disk assets or Undo.
        /// </summary>
        public static void SyncLocalOnlyLightsForBuild(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            try
            {
                MacaronLightAdjuster.SyncLocalOnlyLightsForBuild(
                    ctx.AvatarRootObject,
                    o => ctx.IsTemporaryAsset(o),
                    o => SaveAsset(ctx, o));
            }
            catch(Exception e)
            {
                Debug.LogWarning("[lilMCR] Failed to sync the Local Only lights for build: " + e.Message);
            }
        }

        /// <summary>
        /// Remaps Renderer material-swap ObjectReference curves in avatar animation clips so keyframes pointing to
        /// original disk .mat assets use the synced build clones created during Resolving without mutating disk clips.
        /// Renderer slots too: Modular Avatar applies a Material Setter / Swap that is always on directly, without a clip.
        /// </summary>
        public static void RemapMaterialSyncClips(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            MaterialSyncRemapState state = ctx.GetState<MaterialSyncRemapState>();
            if(state == null || state.Remap.Count == 0) return;

            ReplaceRendererMaterials(ctx.AvatarRootObject, state.Remap);

            var session = new MacaronBuildClipUtility.BuildClipSession(
                ctx.AvatarRootObject,
                o => ctx.IsTemporaryAsset(o),
                o => SaveAsset(ctx, o));
            var processedClips = new HashSet<(AnimationClip, Transform)>();
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(ctx.AvatarRootObject))
            {
                AnimationClip rawClip = scoped.Clip;
                Transform pathRoot = scoped.PathRoot != null ? scoped.PathRoot : ctx.AvatarRootTransform;
                if(rawClip == null || pathRoot == null || !processedClips.Add((rawClip, pathRoot))) continue;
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
                        if(writableClip == null) writableClip = session.GetWritableClip(rawClip, pathRoot);
                        if(writableClip != null) AnimationUtility.SetObjectReferenceCurve(writableClip, binding, keys);
                    }
                }
            }
            session.CommitRebindings();
        }

        internal static Material CloneStandaloneForBuild(Material source)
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

        internal static int ParamBitCost(VRCExpressionParameters.Parameter p)
        {
            return VrcParamApi.ReadBitWidth(p);
        }

        internal static bool IsSignedInt(VRCExpressionParameters.Parameter p)
        {
            return p != null && p.valueType == VRCExpressionParameters.ValueType.Int && VrcParamApi.IsSigned(p);
        }

        internal static VRCExpressionParameters.Parameter CreateEstimateParam(string name, VRCExpressionParameters.ValueType type, int bitWidth, bool signed)
        {
            var p = new VRCExpressionParameters.Parameter { name = name, valueType = type, networkSynced = true };
            if(type != VRCExpressionParameters.ValueType.Bool)
            {
                if(bitWidth > 0) VrcParamApi.WriteBitWidth(p, bitWidth);
                VrcParamApi.SetSigned(p, signed);
            }
            return p;
        }

        private const string KeyCannotCompress = "liltoon_MCR.param-compressor.cannot-compress";
        private const string KeyStillOverLimit = "liltoon_MCR.param-compressor.still-over-limit";
        private const string KeyNativeStillOverLimit = "liltoon_MCR.param-compressor.native-still-over-limit";
        private const string KeyThirdPartyConflict = "liltoon_MCR.param-compressor.third-party-conflict";
        private const string KeyBothModesDisabled = "liltoon_MCR.param-compressor.both-modes-disabled";
        private const string KeySyncParamSequenceWarn = "liltoon_MCR.param-compressor.sync-param-sequence-warn";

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
            if(key == KeyNativeStillOverLimit)
            {
                switch(column)
                {
                    case 0: return "lilMCR Param Compressor：角色「{0}」已透過官方原生可變位元從 {1} 最佳化至 {2} / {3} bit（仍超出 {4} bit）。目前已停用「超標時允許退回時分壓縮」，因此未建立時分圖層；請刪減參數、調低 Float 最低位元，或重新勾選退回時分壓縮。";
                    case 2: return "lilMCR Param Compressor：アバター「{0}」を公式の可変ビット幅で {1} → {2} / {3} bit まで最適化しましたが、まだ {4} bit 超過しています。「上限超過時は順番同期へフォールバック」が無効のため順番同期レイヤーは追加されていません。パラメーターを減らすか、Float 最小ビット幅を下げるか、フォールバックを有効にしてください。";
                    case 3: return "lilMCR Param Compressor: 아바타 '{0}'을(를) 공식 가변 비트 폭으로 {1} → {2} / {3} bit까지 최적화했지만 여전히 {4} bit 초과합니다. '초과 시 교대 압축 폴백 허용'이 꺼져 있어 교대 레이어를 생성하지 않았습니다. 파라미터를 줄이거나 Float 최소 비트 폭을 낮추거나 폴백을 켜세요.";
                    default: return "lilMCR Param Compressor: Avatar '{0}' was optimized with native variable bit widths from {1} to {2} / {3} bits ({4} bits still over). Time-division fallback is disabled, so no turn-taking layer was added. Remove parameters, lower Min Float Bit Width, or enable time-division fallback.";
                }
            }
            if(key == KeyThirdPartyConflict)
            {
                switch(column)
                {
                    case 0: return "lilMCR Param Compressor：角色「{0}」偵測到已啟用其他時分壓縮器（{1}）。為避免重複疊加第二套輪流狀態機導致同步錯亂與倍增延遲，已中止時分壓縮。";
                    case 2: return "lilMCR Param Compressor：アバター「{0}」で別の順番同期圧縮ツール（{1}）が検出されました。二重の順番同期による競合や遅延倍増を防ぐため、時分割圧縮を中止しました。";
                    case 3: return "lilMCR Param Compressor: 아바타 '{0}'에서 다른 교대 동기화 압축 도구({1})가 감지되었습니다. 이중 상태 머신 충돌과 지연 증가를 막기 위해 교대 압축을 중단했습니다.";
                    default: return "lilMCR Param Compressor: Avatar '{0}' already has another time-division parameter compressor active ({1}). Time-division compression was aborted to avoid stacking two competing turn-taking layers.";
                }
            }
            if(key == KeyBothModesDisabled)
            {
                switch(column)
                {
                    case 0: return "lilMCR Param Compressor：角色「{0}」同步參數超標（{1} / {2} bit），但「官方原生可變位元」與「退回時分壓縮」皆已停用，本次不執行任何壓縮。";
                    case 2: return "lilMCR Param Compressor：アバター「{0}」は上限超過（{1} / {2} bit）ですが、公式可変ビット幅と順番同期フォールバックの両方が無効のため圧縮を行いませんでした。";
                    case 3: return "lilMCR Param Compressor: 아바타 '{0}'의 파라미터가 한도를 초과({1} / {2} bit)했지만 공식 가변 비트 폭과 교대 압축 폴백이 모두 꺼져 있어 압축을 건너뛰었습니다.";
                    default: return "lilMCR Param Compressor: Avatar '{0}' is over the limit ({1} / {2} bits), but both native variable bit width and time-division fallback are disabled. Nothing was compressed.";
                }
            }
            if(key == KeySyncParamSequenceWarn)
            {
                switch(column)
                {
                    case 0: return "lilMCR Param Compressor：角色「{0}」掛有 Modular Avatar「Sync Parameter Sequence」，且本次建置修改了同步參數的位元配置。為避免 PC 與 Quest 跨平台位元流錯位，請確認兩平台的選單／動畫參數一致，或於 MA Parameters 手動固定位元寬度。";
                    case 2: return "lilMCR Param Compressor：アバター「{0}」に Modular Avatar の Sync Parameter Sequence が付いており、今回のビルドで同期パラメーターのビット構成を変更しました。PC／Quest 間のビット列ずれを防ぐため、両プラットフォームのメニュー・アニメーター構成を揃えるか、MA Parameters でビット幅を手動固定してください。";
                    case 3: return "lilMCR Param Compressor: 아바타 '{0}'에 Modular Avatar Sync Parameter Sequence가 있으며 이번 빌드에서 동기화 파라미터 비트 구성이 변경되었습니다. PC와 Quest 간 비트스트림 불일치를 막기 위해 양쪽 플랫폼의 메뉴/애니메이터 구성을 동일하게 유지하거나 MA Parameters에서 비트 폭을 고정하세요.";
                    default: return "lilMCR Param Compressor: Avatar '{0}' uses Modular Avatar Sync Parameter Sequence and its synced parameter bit layout was modified during build. To prevent PC/Quest bitstream misalignment, keep PC and Quest menus/animators identical or pin bit widths explicitly in MA Parameters.";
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

        private static Plan MakePlan(List<VRCExpressionParameters.Parameter> numbers, List<VRCExpressionParameters.Parameter> bools, int steps,
            Dictionary<VRCExpressionParameters.Parameter, int> bitCosts)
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
            int removed = plan.Bools.Count;     // 1 bit each
            for(int i = 0; i < plan.Numbers.Count; i++) removed += bitCosts[plan.Numbers[i]];
            plan.Removed = removed;
            return plan;
        }

        // Fewest actual states first (least delay), then fewest compressed parameters, then most bits saved.
        // Filters out low-bit parameters where ParamBitCost(p) * steps <= 8 (net zero or negative savings in 8-bit
        // TDM slots) and searches high-cost prefixes so Track A's 2-4 bit Ints stay zero-latency whenever possible.
        internal static Plan ChoosePlan(List<VRCExpressionParameters.Parameter> numbers, List<VRCExpressionParameters.Parameter> bools,
            int cost, int limit, int maxSteps)
        {
            var none = new List<VRCExpressionParameters.Parameter>();
            Plan bestFit = null;
            Plan bestOverflow = null;

            // ParamBitCost is a reflection call and there are thousands of candidate plans.
            var bitCosts = new Dictionary<VRCExpressionParameters.Parameter, int>(numbers.Count);
            for(int i = 0; i < numbers.Count; i++) bitCosts[numbers[i]] = ParamBitCost(numbers[i]);

            var sortedNumbers = new List<VRCExpressionParameters.Parameter>(numbers);
            sortedNumbers.Sort((a, b) =>
            {
                int cmp = bitCosts[b].CompareTo(bitCosts[a]);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.name, b.name);
            });

            var sortedBools = new List<VRCExpressionParameters.Parameter>(bools);
            sortedBools.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            for(int steps = 2; steps <= maxSteps; steps++)
            {
                var worthwhile = new List<VRCExpressionParameters.Parameter>();
                var narrow = new List<VRCExpressionParameters.Parameter>();
                for(int i = 0; i < sortedNumbers.Count; i++)
                {
                    if(bitCosts[sortedNumbers[i]] * steps > 8) worthwhile.Add(sortedNumbers[i]);
                    else narrow.Add(sortedNumbers[i]);
                }

                // Collect feasible Bool subsets (full list when within capacity, plus max-capacity
                // and per-bps prefix subsets so large Bool counts don't miss valid plans within maxSteps: BUG-007).
                var boolCandidates = new List<List<VRCExpressionParameters.Parameter>>();
                if(sortedBools.Count > 0)
                {
                    int maxBoolsAtSteps = MaxBoolsPerState * steps;
                    if(sortedBools.Count <= maxBoolsAtSteps)
                        boolCandidates.Add(sortedBools);
                    else
                        boolCandidates.Add(sortedBools.GetRange(0, maxBoolsAtSteps));

                    for(int bps = 1; bps <= MaxBoolsPerState; bps++)
                    {
                        int bCap = bps * steps;
                        if(bCap >= sortedBools.Count) break;
                        if(bCap <= bps) continue;
                        if(bCap == maxBoolsAtSteps) continue;
                        boolCandidates.Add(sortedBools.GetRange(0, bCap));
                    }
                }

                for(int bi = 0; bi < boolCandidates.Count; bi++)
                    EvaluateCandidate(MakePlan(none, boolCandidates[bi], steps, bitCosts), cost, limit, maxSteps, ref bestFit, ref bestOverflow);

                if(worthwhile.Count > 0)
                {
                    EvaluateCandidate(MakePlan(worthwhile, none, steps, bitCosts), cost, limit, maxSteps, ref bestFit, ref bestOverflow);
                    for(int bi = 0; bi < boolCandidates.Count; bi++)
                        EvaluateCandidate(MakePlan(worthwhile, boolCandidates[bi], steps, bitCosts), cost, limit, maxSteps, ref bestFit, ref bestOverflow);

                    // Fill any already-paid free slots in the last state with highest-cost narrow numbers (0 extra slot cost).
                    if(narrow.Count > 0)
                    {
                        int npsAll = Mathf.Clamp(Mathf.CeilToInt((float)worthwhile.Count / steps), 1, MaxNumbersPerState);
                        int freeSlots = npsAll * steps - worthwhile.Count;
                        if(freeSlots > 0)
                        {
                            int take = Math.Min(freeSlots, narrow.Count);
                            var filled = new List<VRCExpressionParameters.Parameter>(worthwhile.Count + take);
                            filled.AddRange(worthwhile);
                            for(int k = 0; k < take; k++) filled.Add(narrow[k]);
                            EvaluateCandidate(MakePlan(filled, none, steps, bitCosts), cost, limit, maxSteps, ref bestFit, ref bestOverflow);
                            for(int bi = 0; bi < boolCandidates.Count; bi++)
                                EvaluateCandidate(MakePlan(filled, boolCandidates[bi], steps, bitCosts), cost, limit, maxSteps, ref bestFit, ref bestOverflow);
                        }
                    }

                    for(int nps = 1; nps <= MaxNumbersPerState; nps++)
                    {
                        int cap = nps * steps;
                        if(cap >= worthwhile.Count) break;
                        if(cap <= nps) continue;
                        List<VRCExpressionParameters.Parameter> prefix = worthwhile.GetRange(0, cap);
                        EvaluateCandidate(MakePlan(prefix, none, steps, bitCosts), cost, limit, maxSteps, ref bestFit, ref bestOverflow);
                        for(int bi = 0; bi < boolCandidates.Count; bi++)
                            EvaluateCandidate(MakePlan(prefix, boolCandidates[bi], steps, bitCosts), cost, limit, maxSteps, ref bestFit, ref bestOverflow);
                    }
                }
            }
            return bestFit ?? bestOverflow;       // overflow: the most that can be saved (the SDK will still report the error)
        }

        private static void EvaluateCandidate(Plan p, int cost, int limit, int maxSteps, ref Plan bestFit, ref Plan bestOverflow)
        {
            // Per-state caps (MaxNumbersPerState / MaxBoolsPerState) can need more steps than allowed.
            if(p == null || p.StateCount == 0 || p.StateCount > maxSteps || p.Saved <= 0) return;
            if(cost - p.Saved <= limit)
            {
                if(bestFit == null || IsBetterFit(p, bestFit)) bestFit = p;
            }
            else if(bestOverflow == null || p.Saved > bestOverflow.Saved)
            {
                bestOverflow = p;
            }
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
            public string[] excludedNames, excludedPrefixes, excludedSuffixes;
            public bool useNativeVariableWidth = true;
            public bool optimizeFloatBitWidth = true;
            public int minFloatBitWidth = 6;
            public bool allowTimeDivisionFallback = true;

            public static Settings From(MacaronParamCompressor c)
            {
                if(c == null) return null;
                return new Settings
                {
                    maxSyncSteps = Mathf.Clamp(c.maxSyncSteps, 2, 32),
                    excludeBools = c.excludeBools,
                    excludeInts = c.excludeInts,
                    excludeFloats = c.excludeFloats,
                    excludedNames = c.excludedNames != null ? (string[])c.excludedNames.Clone() : null,
                    excludedPrefixes = c.excludedPrefixes != null ? (string[])c.excludedPrefixes.Clone() : null,
                    excludedSuffixes = c.excludedSuffixes != null ? (string[])c.excludedSuffixes.Clone() : null,
                    useNativeVariableWidth = c.useNativeVariableWidth,
                    optimizeFloatBitWidth = c.optimizeFloatBitWidth,
                    minFloatBitWidth = c.minFloatBitWidth <= 0 ? 6 : Mathf.Clamp(c.minFloatBitWidth, 4, 8),
                    allowTimeDivisionFallback = c.allowTimeDivisionFallback,
                };
            }
        }

        private sealed class BuildState
        {
            public Settings Settings;
            public bool HasVrcFuryCompressor;
            public bool HasSyncParameterSequence;
            public MacaronParamRangeAnalyzer.PreAaoSnapshot PreAaoSnapshot;
        }

        internal static MacaronParamCompressor FirstActive(MacaronParamCompressor[] comps)
        {
            for(int i = 0; i < comps.Length; i++)
            {
                MacaronParamCompressor c = comps[i];
                if(c != null && c.enabled && c.gameObject.activeInHierarchy) return c;
            }
            return null;
        }

        // Resolving: remember the settings, detect ecosystem components, and remove every component.
        public static void TakeSettings(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            BuildState state = ctx.GetState<BuildState>();
            if(!state.HasVrcFuryCompressor) state.HasVrcFuryCompressor = VrcParamApi.HasActiveVrcFuryCompressor(ctx.AvatarRootObject);
            if(!state.HasSyncParameterSequence) state.HasSyncParameterSequence = VrcParamApi.HasActiveSyncParameterSequence(ctx.AvatarRootObject);

            MacaronParamCompressor[] all = ctx.AvatarRootObject.GetComponentsInChildren<MacaronParamCompressor>(true);
            if(all.Length == 0) return;
            MacaronParamCompressor active = FirstActive(all);
            if(state.Settings == null && active != null) state.Settings = Settings.From(active);
            for(int i = 0; i < all.Length; i++) RemoveSettings(all[i], ctx.AvatarRootObject);
        }

        // Transforming (After MA, Before AAO): capture pre-AAO animator range snapshot when compressor is active.
        public static void CapturePreAaoSnapshot(BuildContext ctx)
        {
            if(ctx == null || ctx.AvatarRootObject == null) return;
            BuildState state = ctx.GetState<BuildState>();
            if(state == null) return;
            if(!state.HasVrcFuryCompressor) state.HasVrcFuryCompressor = VrcParamApi.HasActiveVrcFuryCompressor(ctx.AvatarRootObject);
            if(!state.HasSyncParameterSequence) state.HasSyncParameterSequence = VrcParamApi.HasActiveSyncParameterSequence(ctx.AvatarRootObject);

            bool hasActive = state.Settings != null || FirstActive(ctx.AvatarRootObject.GetComponentsInChildren<MacaronParamCompressor>(true)) != null;
            if(!hasActive || !VrcParamApi.SupportsNativeVariableWidth) return;
            state.PreAaoSnapshot = MacaronParamRangeAnalyzer.CapturePreAaoSnapshot(ctx.AvatarRootObject);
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
            Run(ctx, state);
        }

        private static void Run(BuildContext ctx, BuildState state)
        {
            Settings settings = state.Settings;
            VRCAvatarDescriptor descriptor = ctx.AvatarRootObject.GetComponent<VRCAvatarDescriptor>();
            VRCExpressionParameters source = descriptor != null ? descriptor.expressionParameters : null;
            if(source == null || source.parameters == null) return;

            int limit = VRCExpressionParameters.MAX_PARAMETER_COST;
            int originalCost = VrcParamApi.CalcCostSafe(source);
            if(originalCost <= limit)
            {
                Debug.Log(LogPrefix + " " + ctx.AvatarRootObject.name + ": " + originalCost + " / " + limit + " bits, within the limit. Nothing is changed.");
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, originalCost, originalCost, originalCost, MacaronParamEstimate.LastMode.None);
                return;
            }

            bool nativeSupported = VrcParamApi.SupportsNativeVariableWidth;

            // Track B legacy auto-compatibility (VRChat SDK < 3.10.6): ignores allowTimeDivisionFallback.
            if(!nativeSupported)
            {
                Debug.Log(LogPrefix + " " + ctx.AvatarRootObject.name + ": VRChat SDK < 3.10.6 detected; using legacy turn-taking compression. Upgrade to SDK 3.10.6+ for zero-latency native variable bit width optimization.");
                RunTimeDivision(ctx, descriptor, source, state, originalCost, originalCost, limit, false);
                return;
            }

            // Track A priority (VRChat SDK >= 3.10.6)
            if(!settings.useNativeVariableWidth && !settings.allowTimeDivisionFallback)
            {
                Debug.LogWarning(LogPrefix + " " + ctx.AvatarRootObject.name + ": over limit (" + originalCost + " / " + limit + " bits), but both native optimization and time-division fallback are disabled.");
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, originalCost, originalCost, originalCost, MacaronParamEstimate.LastMode.None);
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyBothModesDisabled,
                    ctx.AvatarRootObject.name, originalCost.ToString(), limit.ToString());
                return;
            }

            if(!settings.useNativeVariableWidth)
            {
                RunTimeDivision(ctx, descriptor, source, state, originalCost, originalCost, limit, false);
                return;
            }

            // Always deep-clone Expression Parameters before mutating any field (never mutate disk .asset).
            // Notice: WritableFx is NOT called here so Track A works even when FX is default and never clones FX.
            VRCExpressionParameters exprParams = VrcParamApi.CloneExpressionParameters(source);
            SaveAsset(ctx, exprParams);
            descriptor.expressionParameters = exprParams;

            List<MacaronParamRangeAnalyzer.ParamSpec> specs = BuildParamSpecs(exprParams);
            MacaronParamRangeAnalyzer.NativePlan nativePlan = MacaronParamRangeAnalyzer.AnalyzeAndPlan(
                ctx.AvatarRootObject,
                descriptor,
                originalCost,
                specs,
                settings,
                state.PreAaoSnapshot,
                false,
                null);

            bool modifiedNative = ApplyNativePlan(exprParams, nativePlan);
            if(modifiedNative) EditorUtility.SetDirty(exprParams);

            int costAfterNative = VrcParamApi.CalcCostSafe(exprParams);
            LogNativeDecisions(ctx.AvatarRootObject.name, originalCost, costAfterNative, limit, nativePlan);

            if(costAfterNative <= limit)
            {
                if(modifiedNative && state.HasSyncParameterSequence) WarnSyncParameterSequence(ctx.AvatarRootObject.name);
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, originalCost, costAfterNative, costAfterNative, MacaronParamEstimate.LastMode.Native);
                return;
            }

            // Still > 256 bits after safe native reduction
            if(!settings.allowTimeDivisionFallback)
            {
                int remaining = costAfterNative - limit;
                Debug.LogWarning(LogPrefix + " " + ctx.AvatarRootObject.name + ": native variable bit width reduced "
                    + originalCost + " -> " + costAfterNative + " / " + limit + " bits (still " + remaining
                    + " bits over). Time-division fallback is disabled; no FX layer was added.");
                if(modifiedNative && state.HasSyncParameterSequence) WarnSyncParameterSequence(ctx.AvatarRootObject.name);
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, originalCost, costAfterNative, costAfterNative, MacaronParamEstimate.LastMode.NativeOver);
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyNativeStillOverLimit,
                    ctx.AvatarRootObject.name, originalCost.ToString(), costAfterNative.ToString(), limit.ToString(), remaining.ToString());
                return;
            }

            // Opt-in hybrid fallback: compress remaining overflow on the already-cloned exprParams.
            RunTimeDivision(ctx, descriptor, exprParams, state, originalCost, costAfterNative, limit, true);
        }

        private static List<MacaronParamRangeAnalyzer.ParamSpec> BuildParamSpecs(VRCExpressionParameters exprParams)
        {
            var specs = new List<MacaronParamRangeAnalyzer.ParamSpec>();
            var byName = new Dictionary<string, MacaronParamRangeAnalyzer.ParamSpec>(StringComparer.Ordinal);
            if(exprParams == null || exprParams.parameters == null) return specs;

            for(int i = 0; i < exprParams.parameters.Length; i++)
            {
                VRCExpressionParameters.Parameter p = exprParams.parameters[i];
                if(p == null || string.IsNullOrEmpty(p.name) || !p.networkSynced) continue;

                MacaronParamRangeAnalyzer.ParamSpec existing;
                if(byName.TryGetValue(p.name, out existing))
                {
                    // Same name & type duplicated in asset: track multiplicity for accurate bit-saving accounting.
                    if(existing.ValueType == p.valueType) existing.DuplicateCount++;
                    continue;
                }
                var spec = new MacaronParamRangeAnalyzer.ParamSpec
                {
                    Name = p.name,
                    ValueType = p.valueType,
                    OriginalBitWidth = VrcParamApi.ReadBitWidth(p),
                    RawBitWidth = VrcParamApi.ReadRawBitWidth(p),
                    OriginalSigned = VrcParamApi.IsSigned(p),
                    DefaultValue = p.defaultValue,
                    HasCustomLerp = VrcParamApi.HasCustomLerp(p),
                    DuplicateCount = 1
                };
                byName[p.name] = spec;
                specs.Add(spec);
            }
            return specs;
        }

        private static bool ApplyNativePlan(VRCExpressionParameters exprParams, MacaronParamRangeAnalyzer.NativePlan plan)
        {
            if(exprParams == null || exprParams.parameters == null || plan == null || plan.DecisionByName.Count == 0) return false;
            bool any = false;
            for(int i = 0; i < exprParams.parameters.Length; i++)
            {
                VRCExpressionParameters.Parameter p = exprParams.parameters[i];
                if(p == null || string.IsNullOrEmpty(p.name) || !p.networkSynced) continue;

                MacaronParamRangeAnalyzer.ParamDecision dec;
                if(!plan.DecisionByName.TryGetValue(p.name, out dec) || !dec.Optimized) continue;
                // Guard against malformed duplicate entries with mismatched ValueType.
                if(p.valueType != dec.ValueType) continue;

                // Belt-and-suspenders invariant: defaultValue must remain within target representable range.
                if(p.valueType == VRCExpressionParameters.ValueType.Int)
                {
                    int maxVal = (1 << dec.TargetBitWidth) - 1;
                    if(p.defaultValue < -1e-4f || p.defaultValue > maxVal + 1e-4f) continue;
                }
                else if(p.valueType == VRCExpressionParameters.ValueType.Float && !dec.TargetSigned)
                {
                    if(p.defaultValue < -1e-5f || p.defaultValue > 1.0001f) continue;
                }

                bool wroteBw = VrcParamApi.WriteBitWidth(p, dec.TargetBitWidth);
                bool wroteSign = dec.TargetSigned == dec.OriginalSigned || VrcParamApi.SetSigned(p, dec.TargetSigned);
                if(wroteBw || wroteSign) any = true;
            }
            return any;
        }

        private static void LogNativeDecisions(string avatarName, int before, int after, int limit, MacaronParamRangeAnalyzer.NativePlan plan)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(LogPrefix).Append(' ').Append(avatarName)
                .Append(": native variable bit width ").Append(before).Append(" -> ").Append(after)
                .Append(" / ").Append(limit).Append(" bits (")
                .Append(plan.OptimizedIntCount).Append(" Int, ").Append(plan.OptimizedFloatCount).Append(" Float optimized, 0 ms latency).");

            int skipped = 0;
            for(int i = 0; i < plan.Decisions.Count; i++)
            {
                MacaronParamRangeAnalyzer.ParamDecision d = plan.Decisions[i];
                if(d.Optimized)
                {
                    sb.Append("\n  [OPT] ").Append(d.Name).Append(" (").Append(d.ValueType).Append("): ").Append(d.Reason);
                }
                else if(d.ValueType != VRCExpressionParameters.ValueType.Bool)
                {
                    skipped++;
                    sb.Append("\n  [SKIP] ").Append(d.Name).Append(" (").Append(d.ValueType).Append(" ")
                        .Append(d.OriginalBitWidth).Append("b): ").Append(d.Reason);
                }
            }
            if(skipped > 0) sb.Append("\n  (").Append(skipped).Append(" numeric parameter(s) kept untouched for safety.)");
            Debug.Log(sb.ToString());
        }

        private static void WarnSyncParameterSequence(string avatarName)
        {
            Debug.LogWarning(LogPrefix + " " + avatarName + ": ModularAvatarSyncParameterSequence detected while synced parameter layout changed. Keep PC & Quest menus/animators identical or pin bit widths in MA Parameters.");
            ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeySyncParamSequenceWarn, avatarName);
        }

        private static void RunTimeDivision(
            BuildContext ctx,
            VRCAvatarDescriptor descriptor,
            VRCExpressionParameters sourceOrClone,
            BuildState state,
            int originalCost,
            int costBeforeTdm,
            int limit,
            bool alreadyCloned)
        {
            Settings settings = state.Settings;

            string conflictReason;
            if(MacaronParamRangeAnalyzer.HasThirdPartyTimeDivisionCompressor(
                ctx.AvatarRootObject, descriptor, sourceOrClone, state.HasVrcFuryCompressor, out conflictReason))
            {
                Debug.LogWarning(LogPrefix + " " + ctx.AvatarRootObject.name + ": detected third-party time-division compressor (" + conflictReason + "). Aborting Track B.");
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, originalCost, costBeforeTdm, costBeforeTdm,
                    alreadyCloned ? MacaronParamEstimate.LastMode.NativeOver : MacaronParamEstimate.LastMode.None);
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyThirdPartyConflict,
                    ctx.AvatarRootObject.name, conflictReason);
                return;
            }

            // Candidates (deduplicated by parameter name, matching MacaronParamEstimate)
            var byName = new Dictionary<string, VRCExpressionParameters.Parameter>(StringComparer.Ordinal);
            foreach(VRCExpressionParameters.Parameter p in sourceOrClone.parameters)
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

            Plan plan = ChoosePlan(numbers, bools, costBeforeTdm, limit, Mathf.Clamp(settings.maxSyncSteps, 2, 32));
            if(plan == null)
            {
                Debug.LogWarning(LogPrefix + " " + ctx.AvatarRootObject.name + ": over the synced parameter limit (" + costBeforeTdm + " / " + limit + " bits), but there is nothing that compression can save. Remove some menu items.");
                MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, originalCost, costBeforeTdm, costBeforeTdm,
                    alreadyCloned ? MacaronParamEstimate.LastMode.NativeOver : MacaronParamEstimate.LastMode.None);
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyCannotCompress,
                    ctx.AvatarRootObject.name, costBeforeTdm.ToString(), limit.ToString());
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
            VRCExpressionParameters exprParams = sourceOrClone;
            if(!alreadyCloned)
            {
                exprParams = VrcParamApi.CloneExpressionParameters(sourceOrClone);
                SaveAsset(ctx, exprParams);
                descriptor.expressionParameters = exprParams;
            }

            var compressed = new HashSet<string>(plan.Numbers.Select(p => p.name).Concat(plan.Bools.Select(p => p.name)));
            foreach(VRCExpressionParameters.Parameter p in exprParams.parameters)
            {
                if(p != null && compressed.Contains(p.name)) p.networkSynced = false;
            }

            Build(ctx, fx, exprParams, plan);
            EditorUtility.SetDirty(exprParams);

            if(state.HasSyncParameterSequence) WarnSyncParameterSequence(ctx.AvatarRootObject.name);

            int after = VrcParamApi.CalcCostSafe(exprParams);
            MacaronParamEstimate.LastMode mode = alreadyCloned
                ? MacaronParamEstimate.LastMode.Hybrid
                : MacaronParamEstimate.LastMode.TimeDivision;
            MacaronParamEstimate.RecordLast(ctx.AvatarRootObject.name, originalCost, costBeforeTdm, after, mode);

            string summary = ctx.AvatarRootObject.name + ": " + originalCost + " -> " + after + " / " + limit + " bits (" + plan.Numbers.Count + " Int/Float, "
                + plan.Bools.Count + " Bool parameters take turns in " + plan.StateCount + " steps).";
            if(after <= limit)
            {
                Debug.Log(LogPrefix + " " + summary);
            }
            else
            {
                Debug.LogWarning(LogPrefix + " " + summary + " Still over the limit: remove some menu items.");
                ErrorReport.ReportError(ReportLocalizer, ErrorSeverity.NonFatal, KeyStillOverLimit,
                    ctx.AvatarRootObject.name, originalCost.ToString(), after.ToString(), limit.ToString());
            }
        }

        internal static void SaveAsset(BuildContext ctx, UnityEngine.Object obj)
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
            if(s.excludedNames != null)
                foreach(string exact in s.excludedNames) if(!string.IsNullOrEmpty(exact) && string.Equals(name, exact, StringComparison.Ordinal)) return true;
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

        internal static AnimatorController WritableFx(BuildContext ctx, VRCAvatarDescriptor descriptor)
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

        internal static void CountWriteDefaults(AnimatorStateMachine sm, ref int on, ref int off)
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
            // On VRChat SDK 3.10.6+, encode the batch pointer as a single variable-bit-width Unsigned Int (same 2..6 bit
            // footprint, atomic single-parameter compare/set, 0 still reserved for Remote Idle). Fall back to multi-Bool on < 3.10.6.
            bool useIntPointer = VrcParamApi.SupportsNativeVariableWidth
                && plan.PointerBits >= VrcParamApi.MinBitWidth
                && plan.PointerBits <= VrcParamApi.MaxBitWidth;
            if(useIntPointer)
            {
                VRCExpressionParameters.Parameter ptrParam = AddSynced(fx, added, PointerName, VRCExpressionParameters.ValueType.Int);
                if(!VrcParamApi.WriteBitWidth(ptrParam, plan.PointerBits) || !VrcParamApi.SetSigned(ptrParam, false))
                {
                    added.Remove(ptrParam);
                    useIntPointer = false;
                }
            }
            if(!useIntPointer)
            {
                for(int i = 0; i < plan.PointerBits; i++) AddSynced(fx, added, PointerName + i, VRCExpressionParameters.ValueType.Bool);
            }
            for(int i = 0; i < plan.NumbersPerState && plan.Numbers.Count > 0; i++)
            {
                VRCExpressionParameters.Parameter numSlot = AddSynced(fx, added, DataNumName + i, VRCExpressionParameters.ValueType.Int);
                if(VrcParamApi.SupportsNativeVariableWidth)
                {
                    VrcParamApi.WriteBitWidth(numSlot, 8);
                    VrcParamApi.SetSigned(numSlot, false);
                }
            }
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
                if(useIntPointer)
                {
                    setDriver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Set, name = PointerName, value = ptr
                    });
                }
                else
                {
                    for(int bit = 0; bit < plan.PointerBits; bit++)
                    {
                        setDriver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                        {
                            type = VRC_AvatarParameterDriver.ChangeType.Set, name = PointerName + bit, value = ((ptr >> bit) & 1) == 1 ? 1f : 0f
                        });
                    }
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
                if(useIntPointer)
                {
                    entryTr.AddCondition(AnimatorConditionMode.Equals, ptr, PointerName);
                }
                else
                {
                    for(int bit = 0; bit < plan.PointerBits; bit++)
                    {
                        entryTr.AddCondition(((ptr >> bit) & 1) == 1 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, PointerName + bit);
                    }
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
                    else CopyFloat(fx, setDriver, getDriver, p.name, DataNumName + k, p.defaultValue, VrcParamApi.IsSigned(p));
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

        private static VRCExpressionParameters.Parameter AddSynced(AnimatorController fx, List<VRCExpressionParameters.Parameter> list, string name, VRCExpressionParameters.ValueType type)
        {
            if(!fx.parameters.Any(x => x.name == name))
            {
                fx.AddParameter(name, type == VRCExpressionParameters.ValueType.Bool ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Int);
            }
            var p = new VRCExpressionParameters.Parameter { name = name, valueType = type, saved = false, defaultValue = 0f, networkSynced = true };
            list.Add(p);
            return p;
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

        internal static void EnsureParam(AnimatorController fx, string name, AnimatorControllerParameterType type, float defaultValue)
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

        private static void CopyFloat(AnimatorController fx, VRCAvatarParameterDriver set, VRCAvatarParameterDriver get, string param, string sync, float defaultValue, bool isSigned)
        {
            EnsureParam(fx, param, AnimatorControllerParameterType.Float, defaultValue);
            float min = isSigned ? -1f : 0f;
            set.parameters.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Copy, name = sync, source = param,
                convertRange = true, sourceMin = min, sourceMax = 1f, destMin = 0f, destMax = 254f
            });
            get.parameters.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Copy, name = param, source = sync,
                convertRange = true, sourceMin = 0f, sourceMax = 254f, destMin = min, destMax = 1f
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
