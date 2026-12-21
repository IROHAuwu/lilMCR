#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace liltoon_MCR
{
    /// <summary>
    /// Centralized management of lilMCR's single root container (&lt;AvatarRoot&gt;/lilMCR/) and backward-compatible
    /// dual-path discovery / migration for legacy v1.6.5 / v1.6.6 / All Tool v1.0.1 avatar hierarchies.
    /// </summary>
    public static class MacaronContainer
    {
        public const string RootName = "lilMCR";

        // Canonical unified child names under <AvatarRoot>/lilMCR/
        public const string DepthSourceName = "lilMCR_DepthSource";
        public const string PcssLightName = "lilMCR_PCSS_Light";
        public const string LightAdjusterName = "lilMCR_LightAdjuster";
        public const string WorldShadowName = "lilMCR_WorldShadow";
        public const string ParamCompressorName = "lilMCR_ParamCompressor";
        public const string ColorChangerName = "lilMCR_ColorChanger";
        public const string SheerHairName = "lilMCR_SheerHair";
        public const string IndentName = "lilMCR_SkinPress";
        public const string LegacyIndentName = "lilMCR_Indent";
        public const string BodyStudioName = "lilMCR_BodyStudio";
        public const string MasterSwitchName = "lilMCR_MasterSwitch";

        // Legacy avatar-root names (v1.6.5 / v1.6.6 / All Tool v1.0.1)
        public const string LegacyDepthSourceName = "MCR_DepthSource";
        public const string LegacyPcssLightName = "lilMCR_PCSS_Light";
        public const string LegacyLightAdjusterName = "Macaron Light Adjuster";
        public const string LegacyWorldShadowName = "Macaron World Shadow";
        public const string LegacyParamCompressorName = "lilMCR Param Compressor";
        public const string LegacyColorChangerName = "lilMCR Color Changer";
        public const string LegacySheerHairName = "Macaron Sheer Hair";

        public sealed class LegacyObjectInfo
        {
            public GameObject Object;
            public string LegacyName;
            public string TargetName;
            public bool CanMove;
            public bool IsWorldShadow;
            public bool IsColorChanger;
            public bool IsLightRig;
        }

        public struct MigrationResult
        {
            public int MovedCount;
            public int SkippedPrefabCount;
            public int RewrittenClipsCount;
            public bool SyncedLightAdjuster;
            public bool Cancelled;
            public List<string> ExternalClipWarnings;
            public string Summary;
        }

        //------------------------------------------------------------------------------------------
        // Container & Dual-Path Discovery

        /// <summary>Returns the direct child named "lilMCR" under avatar, or null.</summary>
        public static Transform FindRoot(GameObject avatar)
        {
            if(avatar == null) return null;
            return FindDirectChild(avatar.transform, RootName);
        }

        /// <summary>
        /// Finds or creates &lt;AvatarRoot&gt;/lilMCR and enforces an active Identity Transform (pos 0, rot identity, scale 1)
        /// so children such as World Shadow (VRCRotationConstraint + inverse scale) and PCSS Light remain mathematically invariant.
        /// </summary>
        public static Transform EnsureRoot(GameObject avatar, bool recordUndo = true)
        {
            if(avatar == null) return null;
            Transform root = FindRoot(avatar);
            if(root == null)
            {
                GameObject go = new GameObject(RootName);
                if(recordUndo)
                {
                    Undo.RegisterCreatedObjectUndo(go, "lilMCR Container");
                    Undo.SetTransformParent(go.transform, avatar.transform, false, "lilMCR Container");
                }
                else
                {
                    go.transform.SetParent(avatar.transform, false);
                }
                root = go.transform;
                root.localPosition = Vector3.zero;
                root.localRotation = Quaternion.identity;
                root.localScale = Vector3.one;
                if(recordUndo) EditorUtility.SetDirty(go);
                return root;
            }

            bool transformDirty = root.localPosition != Vector3.zero
                || root.localRotation != Quaternion.identity
                || root.localScale != Vector3.one;
            if(transformDirty)
            {
                if(recordUndo) Undo.RecordObject(root, "lilMCR Container Transform");
                root.localPosition = Vector3.zero;
                root.localRotation = Quaternion.identity;
                root.localScale = Vector3.one;
                if(recordUndo)
                {
                    EditorUtility.SetDirty(root);
                    if(PrefabUtility.IsPartOfPrefabInstance(root)) PrefabUtility.RecordPrefabInstancePropertyModifications(root);
                }
            }
            if(!root.gameObject.activeSelf)
            {
                if(recordUndo) Undo.RecordObject(root.gameObject, "lilMCR Container Active");
                root.gameObject.SetActive(true);
                if(recordUndo)
                {
                    EditorUtility.SetDirty(root.gameObject);
                    if(PrefabUtility.IsPartOfPrefabInstance(root.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(root.gameObject);
                }
            }
            return root;
        }

        /// <summary>
        /// Dual-path module lookup with deterministic priority:
        /// 1. avatar/lilMCR/&lt;newName&gt;
        /// 2. avatar/&lt;legacyName&gt;
        /// 3. avatar/&lt;newName&gt;
        /// 4. avatar/lilMCR/&lt;legacyName&gt;
        /// </summary>
        public static Transform FindChild(GameObject avatar, string newName, string legacyName)
        {
            if(avatar == null) return null;
            Transform avatarRoot = avatar.transform;
            Transform container = FindDirectChild(avatarRoot, RootName);

            if(container != null && !string.IsNullOrEmpty(newName))
            {
                Transform t = FindDirectChild(container, newName);
                if(t != null) return t;
            }
            if(!string.IsNullOrEmpty(legacyName))
            {
                Transform t = FindDirectChild(avatarRoot, legacyName);
                if(t != null) return t;
            }
            if(!string.IsNullOrEmpty(newName) && !string.Equals(newName, legacyName, StringComparison.Ordinal))
            {
                Transform t = FindDirectChild(avatarRoot, newName);
                if(t != null) return t;
            }
            if(container != null && !string.IsNullOrEmpty(legacyName) && !string.Equals(newName, legacyName, StringComparison.Ordinal))
            {
                Transform t = FindDirectChild(container, legacyName);
                if(t != null) return t;
            }
            return null;
        }

        public static Transform FindDepthSource(GameObject avatar)
        {
            return FindChild(avatar, DepthSourceName, LegacyDepthSourceName);
        }

        public static Transform FindPcssRig(GameObject avatar)
        {
            return FindChild(avatar, PcssLightName, LegacyPcssLightName);
        }

        public static Transform FindLightAdjuster(GameObject avatar)
        {
            return FindChild(avatar, LightAdjusterName, LegacyLightAdjusterName);
        }

        public static Transform FindWorldShadow(GameObject avatar)
        {
            return FindChild(avatar, WorldShadowName, LegacyWorldShadowName);
        }

        public static Transform FindParamCompressor(GameObject avatar)
        {
            Transform named = FindChild(avatar, ParamCompressorName, LegacyParamCompressorName);
            if(named != null) return named;
            return FindByComponentTypeName(avatar, "MacaronParamCompressor");
        }

        public static Transform FindSheerHair(GameObject avatar)
        {
            Transform named = FindChild(avatar, SheerHairName, LegacySheerHairName);
            if(named != null) return named;
            return FindByComponentTypeName(avatar, "MacaronSheerHair");
        }

        public static Transform FindIndent(GameObject avatar)
        {
            Transform named = FindChild(avatar, IndentName, LegacyIndentName);
            if(named != null) return named;
            return FindByComponentTypeName(avatar, "MacaronIndent");
        }

        public static Transform FindBodyStudio(GameObject avatar)
        {
            Transform named = FindChild(avatar, BodyStudioName, null);
            if(named != null) return named;
            return FindByComponentTypeName(avatar, "MacaronBodyStudio");
        }

        public static Transform FindColorChanger(GameObject avatar)
        {
            if(avatar == null) return null;
            Transform named = FindChild(avatar, ColorChangerName, LegacyColorChangerName);
            if(named != null && HasComponentTypeName(named.gameObject, "MacaronColorChanger")) return named;
            foreach(Component c in avatar.GetComponentsInChildren<Component>(true))
            {
                if(c == null || c.GetType().Name != "MacaronColorChanger") continue;
                GameObject scopeObj = ReadColorChangerScope(c);
                if(scopeObj == avatar) return c.transform;
            }
            return null;
        }

        /// <summary>
        /// True when Unity allows reparenting or destroying go in the current editing context.
        /// Non-override children inside an outer Prefab Instance cannot be restructured or destroyed without opening Prefab Stage.
        /// </summary>
        public static bool CanRestructure(GameObject go)
        {
            if(go == null) return false;
            return !PrefabUtility.IsPartOfPrefabInstance(go) || PrefabUtility.IsAddedGameObjectOverride(go);
        }

        /// <summary>
        /// Destroys &lt;AvatarRoot&gt;/lilMCR if it exists, has no remaining module children (ignoring auto-managed
        /// lilMCR_MasterSwitch and generated MA root-menu components), and is restructurable.
        /// </summary>
        public static bool CleanupEmptyRoot(GameObject avatar)
        {
            Transform root = FindRoot(avatar);
            if(root == null) return false;
            Transform masterSwitch = null;
            for(int i = 0; i < root.childCount; i++)
            {
                Transform c = root.GetChild(i);
                if(c != null && c.name == MasterSwitchName) masterSwitch = c;
                else return false;
            }
            if(masterSwitch != null && !CanRestructure(masterSwitch.gameObject)) return false;

            var generatedMenuComps = new List<Component>();
            foreach(Component c in root.GetComponents<Component>())
            {
                if(c == null || c is Transform) continue;
                string tn = c.GetType().Name;
                if(tn == "ModularAvatarMenuInstaller" || tn == "ModularAvatarMenuItem" || tn == "ModularAvatarParameters")
                {
                    generatedMenuComps.Add(c);
                    continue;
                }
                return false;
            }
            if(!CanRestructure(root.gameObject)) return false;
            if(masterSwitch != null) Undo.DestroyObjectImmediate(masterSwitch.gameObject);
            foreach(Component c in generatedMenuComps)
            {
                if(c != null) Undo.DestroyObjectImmediate(c);
            }
            Undo.DestroyObjectImmediate(root.gameObject);
            return true;
        }

        //------------------------------------------------------------------------------------------
        // Legacy Detection & Safe Migration

        /// <summary>
        /// Finds legacy (or ungrouped canonical) lilMCR module GameObjects sitting directly under the avatar root
        /// rather than inside &lt;AvatarRoot&gt;/lilMCR/.
        /// </summary>
        public static List<LegacyObjectInfo> FindLegacyRootObjects(GameObject avatar)
        {
            var result = new List<LegacyObjectInfo>();
            if(avatar == null) return result;
            Transform root = avatar.transform;
            for(int i = 0; i < root.childCount; i++)
            {
                Transform c = root.GetChild(i);
                if(c == null || c.name == RootName) continue;
                LegacyObjectInfo info = ClassifyRootChild(avatar, c);
                if(info != null) result.Add(info);
            }
            return result;
        }

        private static LegacyObjectInfo ClassifyRootChild(GameObject avatar, Transform child)
        {
            string n = child.name;
            if(n == LegacyDepthSourceName || n == DepthSourceName)
                return MakeInfo(child, DepthSourceName, isLightRig: true);
            if(n == LegacyPcssLightName || n == PcssLightName)
                return MakeInfo(child, PcssLightName, isLightRig: true);
            if(n == LegacyLightAdjusterName || n == LightAdjusterName)
                return MakeInfo(child, LightAdjusterName);
            if(n == LegacyWorldShadowName || n == WorldShadowName)
                return MakeInfo(child, WorldShadowName, isWorldShadow: true);
            if(n == LegacyParamCompressorName || n == ParamCompressorName || HasComponentTypeName(child.gameObject, "MacaronParamCompressor"))
                return MakeInfo(child, ParamCompressorName);
            if(n == LegacySheerHairName || n == SheerHairName || HasComponentTypeName(child.gameObject, "MacaronSheerHair"))
                return MakeInfo(child, SheerHairName);
            if(HasComponentTypeName(child.gameObject, "MacaronColorChanger"))
            {
                Component cc = GetComponentByTypeName(child.gameObject, "MacaronColorChanger");
                GameObject scopeObj = ReadColorChangerScope(cc);
                // Only migrate Color Changer holders scoped to the avatar root (or self at root); leave outfit-scoped holders with their outfits.
                if(scopeObj == avatar || scopeObj == child.gameObject)
                    return MakeInfo(child, ColorChangerName, isColorChanger: true);
            }
            else if(n == LegacyColorChangerName || n == ColorChangerName)
            {
                return MakeInfo(child, ColorChangerName, isColorChanger: true);
            }
            return null;
        }

        private static LegacyObjectInfo MakeInfo(Transform child, string targetName, bool isWorldShadow = false, bool isColorChanger = false, bool isLightRig = false)
        {
            return new LegacyObjectInfo
            {
                Object = child.gameObject,
                LegacyName = child.name,
                TargetName = targetName,
                CanMove = CanRestructure(child.gameObject),
                IsWorldShadow = isWorldShadow,
                IsColorChanger = isColorChanger,
                IsLightRig = isLightRig,
            };
        }

        /// <summary>
        /// Scans all AnimationClips on the avatar (excluding lilMCR's own generated Light Adjuster / World Shadow controllers)
        /// for curves that bind to any of the legacy object paths being migrated.
        /// </summary>
        public static List<string> FindUserClipsReferencingLegacyPaths(GameObject avatar, IList<LegacyObjectInfo> legacyObjects)
        {
            var warnings = new List<string>();
            if(avatar == null || legacyObjects == null || legacyObjects.Count == 0) return warnings;

            var prefixes = new List<string>(legacyObjects.Count);
            for(int i = 0; i < legacyObjects.Count; i++)
            {
                if(legacyObjects[i] != null && legacyObjects[i].Object != null)
                {
                    string p = AnimationUtility.CalculateTransformPath(legacyObjects[i].Object.transform, avatar.transform);
                    if(!string.IsNullOrEmpty(p) && !prefixes.Contains(p)) prefixes.Add(p);
                }
            }
            if(prefixes.Count == 0) return warnings;

            HashSet<string> ignoredControllerPaths = CollectGeneratedControllerPaths(avatar);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach(AnimationClip clip in MacaronCore.CollectAvatarAnimationClips(avatar))
            {
                if(clip == null) continue;
                string clipPath = AssetDatabase.GetAssetPath(clip);
                if(!string.IsNullOrEmpty(clipPath) && ignoredControllerPaths.Contains(clipPath)) continue;

                bool hits = BindingsHitAnyPrefix(AnimationUtility.GetCurveBindings(clip), prefixes)
                    || BindingsHitAnyPrefix(AnimationUtility.GetObjectReferenceCurveBindings(clip), prefixes);
                if(hits)
                {
                    string label = clip.name + (string.IsNullOrEmpty(clipPath) ? "" : " (" + clipPath + ")");
                    if(seen.Add(label)) warnings.Add(label);
                }
            }
            return warnings;
        }

        private static bool BindingsHitAnyPrefix(EditorCurveBinding[] bindings, List<string> prefixes)
        {
            if(bindings == null) return false;
            for(int i = 0; i < bindings.Length; i++)
            {
                string bp = bindings[i].path;
                if(string.IsNullOrEmpty(bp)) continue;
                for(int k = 0; k < prefixes.Count; k++)
                {
                    string pre = prefixes[k];
                    if(string.Equals(bp, pre, StringComparison.Ordinal)
                        || (bp.Length > pre.Length && bp[pre.Length] == '/' && bp.StartsWith(pre, StringComparison.Ordinal)))
                        return true;
                }
            }
            return false;
        }

        private static HashSet<string> CollectGeneratedControllerPaths(GameObject avatar)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            Type mergeType = MacaronLightAdjuster.MAType("ModularAvatarMergeAnimator");
            Transform adj = FindLightAdjuster(avatar);
            if(adj != null && mergeType != null)
            {
                Component m = adj.GetComponent(mergeType);
                UnityEngine.Object ctrl = m != null ? MacaronLightAdjuster.GetMember(m, "animator") as UnityEngine.Object : null;
                string p = ctrl != null ? AssetDatabase.GetAssetPath(ctrl) : null;
                if(!string.IsNullOrEmpty(p)) paths.Add(p);
            }
            Transform ws = FindWorldShadow(avatar);
            if(ws != null)
            {
                if(mergeType != null)
                {
                    Component m = ws.GetComponent(mergeType);
                    UnityEngine.Object ctrl = m != null ? MacaronLightAdjuster.GetMember(m, "animator") as UnityEngine.Object : null;
                    string p = ctrl != null ? AssetDatabase.GetAssetPath(ctrl) : null;
                    if(!string.IsNullOrEmpty(p)) paths.Add(p);
                }
                foreach(Animator anim in ws.GetComponentsInChildren<Animator>(true))
                {
                    if(anim == null || anim.runtimeAnimatorController == null) continue;
                    string p = AssetDatabase.GetAssetPath(anim.runtimeAnimatorController);
                    if(!string.IsNullOrEmpty(p)) paths.Add(p);
                    foreach(AnimationClip c in MacaronCore.CollectControllerClips(anim.runtimeAnimatorController))
                    {
                        string cp = c != null ? AssetDatabase.GetAssetPath(c) : null;
                        if(!string.IsNullOrEmpty(cp)) paths.Add(cp);
                    }
                }
            }
            return paths;
        }

        /// <summary>
        /// Safely migrates movable legacy root objects into &lt;AvatarRoot&gt;/lilMCR/ with canonical lilMCR_* names.
        /// Skips non-restructurable Prefab Instance children, warns on user AnimationClips referencing legacy paths,
        /// updates ColorChanger.scope, rewrites all WorldShadow.controller clips (including BlendTree sub-assets),
        /// and syncs Light Adjuster managed lights in a single Undo group.
        /// </summary>
        public static MigrationResult MigrateLegacyObjects(GameObject avatar, bool promptOnExternalClips = true)
        {
            var res = new MigrationResult { ExternalClipWarnings = new List<string>() };
            if(avatar == null || EditorUtility.IsPersistent(avatar)) return res;

            List<LegacyObjectInfo> allLegacy = FindLegacyRootObjects(avatar);
            if(allLegacy.Count == 0)
            {
                res.Summary = ML.T("角色根目錄沒有需要整理的舊版 lilMCR 物件。");
                return res;
            }

            var movable = new List<LegacyObjectInfo>();
            for(int i = 0; i < allLegacy.Count; i++)
            {
                if(allLegacy[i].CanMove) movable.Add(allLegacy[i]);
                else res.SkippedPrefabCount++;
            }

            if(movable.Count == 0)
            {
                res.Summary = ML.F("有 {0} 個舊版物件屬於 Prefab 內部結構，無法在場景直接搬移。請在 Prefab 模式（Prefab Stage）開啟此角色後再執行整理。", res.SkippedPrefabCount);
                return res;
            }

            res.ExternalClipWarnings = FindUserClipsReferencingLegacyPaths(avatar, movable);
            if(promptOnExternalClips && res.ExternalClipWarnings.Count > 0)
            {
                int showMax = Math.Min(res.ExternalClipWarnings.Count, 8);
                var listSb = new StringBuilder();
                for(int i = 0; i < showMax; i++) listSb.Append("・").AppendLine(res.ExternalClipWarnings[i]);
                if(res.ExternalClipWarnings.Count > showMax) listSb.Append("… (+").Append(res.ExternalClipWarnings.Count - showMax).AppendLine(")");
                string warn = ML.F("偵測到下列自訂動畫有引用舊版物件路徑，搬移進 lilMCR/ 後這些動畫路徑可能需要手動更新：\n\n{0}\n是否仍要繼續整理？（可用 Ctrl+Z 復原）", listSb.ToString());
                if(!EditorUtility.DisplayDialog("lilMCR", warn, ML.T("繼續整理"), ML.T("取消")))
                {
                    res.Cancelled = true;
                    return res;
                }
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Migrate Legacy Objects");
            int undoGroup = Undo.GetCurrentGroup();

            Transform container = EnsureRoot(avatar);
            Transform movedWorldShadow = null;
            string oldWsPath = null;
            bool needSyncLights = false;

            for(int i = 0; i < movable.Count; i++)
            {
                LegacyObjectInfo info = movable[i];
                GameObject obj = info.Object;
                if(obj == null) continue;

                // Avoid duplicating if canonical child already exists inside lilMCR/
                Transform existingCanonical = FindDirectChild(container, info.TargetName);
                if(existingCanonical != null && existingCanonical.gameObject != obj) continue;

                string oldPath = AnimationUtility.CalculateTransformPath(obj.transform, avatar.transform);
                if(info.IsColorChanger) EnsureColorChangerScope(obj, avatar.transform);

                Undo.SetTransformParent(obj.transform, container, false, "lilMCR Migrate Legacy Objects");
                if(obj.name != info.TargetName)
                {
                    Undo.RecordObject(obj, "lilMCR Migrate Legacy Objects");
                    obj.name = info.TargetName;
                }
                EditorUtility.SetDirty(obj);
                if(PrefabUtility.IsPartOfPrefabInstance(obj))
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(obj.transform);
                }

                res.MovedCount++;
                if(info.IsWorldShadow)
                {
                    movedWorldShadow = obj.transform;
                    oldWsPath = oldPath;
                }
                if(info.IsLightRig) needSyncLights = true;
            }

            if(movedWorldShadow != null && !string.IsNullOrEmpty(oldWsPath))
            {
                string newWsPath = AnimationUtility.CalculateTransformPath(movedWorldShadow, avatar.transform);
                if(!string.Equals(oldWsPath, newWsPath, StringComparison.Ordinal))
                {
                    res.RewrittenClipsCount = RewriteWorldShadowControllerPaths(avatar, movedWorldShadow.gameObject, oldWsPath, newWsPath);
                }
            }

            if(needSyncLights || FindLightAdjuster(avatar) != null)
            {
                MacaronLightAdjuster.SyncManagedLights(avatar);
                res.SyncedLightAdjuster = true;
            }
            MacaronLightAdjuster.ConsolidateRootMenu(avatar);

            Undo.CollapseUndoOperations(undoGroup);
            MacaronPrereqCache.Invalidate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();

            var summary = new StringBuilder();
            summary.Append(ML.F("已將 {0} 個舊版物件整理至 lilMCR/ 資料夾。", res.MovedCount));
            if(res.RewrittenClipsCount > 0)
                summary.Append(" ").Append(ML.F("已自動更新 {0} 個世界落影動畫片段路徑。", res.RewrittenClipsCount));
            if(res.SkippedPrefabCount > 0)
                summary.Append("\n").Append(ML.F("另有 {0} 個物件屬於 Prefab 內部結構而略過（如需整理請在 Prefab 模式中執行）。", res.SkippedPrefabCount));
            res.Summary = summary.ToString();
            return res;
        }

        // Rewrites ALL AnimationClip sub-assets of WorldShadow.controller (including BlendTree clips like Scale 0 / Scale Max).
        // Respects cross-avatar ownership: clones the controller first if referenced outside this avatar.
        private static int RewriteWorldShadowControllerPaths(GameObject avatar, GameObject worldShadowObj, string oldPrefix, string newPrefix)
        {
            Type mergeType = MacaronLightAdjuster.MAType("ModularAvatarMergeAnimator");
            if(mergeType == null || worldShadowObj == null) return 0;
            Component merge = worldShadowObj.GetComponent(mergeType);
            if(merge == null) return 0;
            AnimatorController ctrl = MacaronLightAdjuster.GetMember(merge, "animator") as AnimatorController;
            if(ctrl == null) return 0;
            string ctrlPath = AssetDatabase.GetAssetPath(ctrl);
            if(string.IsNullOrEmpty(ctrlPath)) return 0;

            if(MacaronCore.IsAssetReferencedOutsideAvatar(ctrlPath, avatar))
            {
                string folder = MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(avatar.name);
                MacaronCore.EnsureFolder(folder);
                string copyPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/WorldShadow.controller");
                if(!AssetDatabase.CopyAsset(ctrlPath, copyPath)) return 0;
                AnimatorController cloned = AssetDatabase.LoadAssetAtPath<AnimatorController>(copyPath);
                if(cloned == null) return 0;
                Undo.RecordObject(merge, "lilMCR Migrate WorldShadow Controller");
                MacaronLightAdjuster.SetMember(merge, "animator", cloned, true);
                EditorUtility.SetDirty(merge);
                if(PrefabUtility.IsPartOfPrefabInstance(merge)) PrefabUtility.RecordPrefabInstancePropertyModifications(merge);
                ctrl = cloned;
                ctrlPath = copyPath;
            }

            int rewrittenClips = 0;
            var seenClips = new HashSet<AnimationClip>();
            UnityEngine.Object[] allSubAssets = AssetDatabase.LoadAllAssetsAtPath(ctrlPath);
            for(int i = 0; i < allSubAssets.Length; i++)
            {
                AnimationClip clip = allSubAssets[i] as AnimationClip;
                if(clip == null || !seenClips.Add(clip)) continue;
                if(RewriteClipPathPrefix(clip, oldPrefix, newPrefix)) rewrittenClips++;
            }

            if(rewrittenClips > 0)
            {
                EditorUtility.SetDirty(ctrl);
                AssetDatabase.SaveAssets();
                MacaronCore.MarkAssetExclusiveForAvatar(ctrlPath, avatar);
            }
            return rewrittenClips;
        }

        private static bool RewriteClipPathPrefix(AnimationClip clip, string oldPrefix, string newPrefix)
        {
            EditorCurveBinding[] floatBindings = AnimationUtility.GetCurveBindings(clip);
            EditorCurveBinding[] objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);

            var floatMoves = new List<KeyValuePair<EditorCurveBinding, KeyValuePair<EditorCurveBinding, AnimationCurve>>>();
            if(floatBindings != null)
            {
                for(int i = 0; i < floatBindings.Length; i++)
                {
                    string mapped;
                    if(!TryRemapPath(floatBindings[i].path, oldPrefix, newPrefix, out mapped)) continue;
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, floatBindings[i]);
                    if(curve == null) continue;
                    EditorCurveBinding next = floatBindings[i];
                    next.path = mapped;
                    floatMoves.Add(new KeyValuePair<EditorCurveBinding, KeyValuePair<EditorCurveBinding, AnimationCurve>>(
                        floatBindings[i], new KeyValuePair<EditorCurveBinding, AnimationCurve>(next, curve)));
                }
            }

            var objMoves = new List<KeyValuePair<EditorCurveBinding, KeyValuePair<EditorCurveBinding, ObjectReferenceKeyframe[]>>>();
            if(objBindings != null)
            {
                for(int i = 0; i < objBindings.Length; i++)
                {
                    string mapped;
                    if(!TryRemapPath(objBindings[i].path, oldPrefix, newPrefix, out mapped)) continue;
                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(clip, objBindings[i]);
                    if(keys == null) continue;
                    EditorCurveBinding next = objBindings[i];
                    next.path = mapped;
                    objMoves.Add(new KeyValuePair<EditorCurveBinding, KeyValuePair<EditorCurveBinding, ObjectReferenceKeyframe[]>>(
                        objBindings[i], new KeyValuePair<EditorCurveBinding, ObjectReferenceKeyframe[]>(next, keys)));
                }
            }

            if(floatMoves.Count == 0 && objMoves.Count == 0) return false;

            Undo.RecordObject(clip, "lilMCR Rewrite Animation Path");
            for(int i = 0; i < floatMoves.Count; i++) AnimationUtility.SetEditorCurve(clip, floatMoves[i].Key, null);
            for(int i = 0; i < floatMoves.Count; i++) AnimationUtility.SetEditorCurve(clip, floatMoves[i].Value.Key, floatMoves[i].Value.Value);
            for(int i = 0; i < objMoves.Count; i++) AnimationUtility.SetObjectReferenceCurve(clip, objMoves[i].Key, null);
            for(int i = 0; i < objMoves.Count; i++) AnimationUtility.SetObjectReferenceCurve(clip, objMoves[i].Value.Key, objMoves[i].Value.Value);
            EditorUtility.SetDirty(clip);
            return true;
        }

        private static bool TryRemapPath(string path, string oldPrefix, string newPrefix, out string mapped)
        {
            mapped = path;
            if(string.IsNullOrEmpty(path)) return false;
            if(string.Equals(path, oldPrefix, StringComparison.Ordinal))
            {
                mapped = newPrefix;
                return true;
            }
            if(path.Length > oldPrefix.Length && path[oldPrefix.Length] == '/' && path.StartsWith(oldPrefix, StringComparison.Ordinal))
            {
                mapped = newPrefix + path.Substring(oldPrefix.Length);
                return true;
            }
            return false;
        }

        //------------------------------------------------------------------------------------------
        // Reflection & Transform Helpers (zero cross-assembly dependency)

        private static Transform FindDirectChild(Transform parent, string name)
        {
            if(parent == null || string.IsNullOrEmpty(name)) return null;
            for(int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if(c != null && string.Equals(c.name, name, StringComparison.Ordinal)) return c;
            }
            return null;
        }

        private static readonly List<MonoBehaviour> typeNameScratch = new List<MonoBehaviour>();
        private static Transform FindByComponentTypeName(GameObject avatar, string typeName)
        {
            if(avatar == null) return null;
            try
            {
                avatar.GetComponentsInChildren(true, typeNameScratch);
                foreach(var c in typeNameScratch)
                    if(c != null && c.GetType().Name == typeName) return c.transform;
                return null;
            }
            finally { typeNameScratch.Clear(); }
        }

        private static bool HasComponentTypeName(GameObject go, string typeName)
        {
            return GetComponentByTypeName(go, typeName) != null;
        }

        private static Component GetComponentByTypeName(GameObject go, string typeName)
        {
            if(go == null) return null;
            foreach(Component c in go.GetComponents<Component>())
            {
                if(c != null && c.GetType().Name == typeName) return c;
            }
            return null;
        }

        private static GameObject ReadColorChangerScope(Component comp)
        {
            if(comp == null) return null;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            PropertyInfo prop = comp.GetType().GetProperty("Scope", flags);
            if(prop != null) return prop.GetValue(comp, null) as GameObject;
            FieldInfo field = comp.GetType().GetField("scope", flags);
            Transform t = field != null ? field.GetValue(comp) as Transform : null;
            return t != null ? t.gameObject : comp.gameObject;
        }

        private static void EnsureColorChangerScope(GameObject holder, Transform avatarRoot)
        {
            Component comp = GetComponentByTypeName(holder, "MacaronColorChanger");
            if(comp == null || avatarRoot == null) return;
            FieldInfo field = comp.GetType().GetField("scope", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if(field == null || field.FieldType != typeof(Transform)) return;
            Transform current = field.GetValue(comp) as Transform;
            if(current == avatarRoot) return;
            Undo.RecordObject(comp, "lilMCR Set ColorChanger Scope");
            field.SetValue(comp, avatarRoot);
            EditorUtility.SetDirty(comp);
            if(PrefabUtility.IsPartOfPrefabInstance(comp)) PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
        }
    }
}
#endif
