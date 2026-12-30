#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    /// <summary>
    /// Macaron > Batch Settings
    /// Change Macaron settings on many converted materials at once.
    /// 1. Pick the targets (an avatar / a folder / the whole project).
    /// 2. Change a value: it is written to every target material immediately (one Undo step per change).
    ///    The rows show the first target's values; rows where the targets differ are drawn as "mixed" (—).
    /// </summary>
    public class MacaronBatchEditor : EditorWindow
    {
        private enum Source { Avatar, Folder, Project }
        private static readonly string[] SourceLabels = { "角色", "資料夾", "整個專案" };

        private Source source = Source.Avatar;
        private GameObject avatar;
        private DefaultAsset folder;

        private readonly List<Material> targets = new List<Material>();
        private readonly MacaronSwitchedMaterials switchedMaterials = new MacaronSwitchedMaterials();
        private List<KeyValuePair<Material, Renderer>> switched = new List<KeyValuePair<Material, Renderer>>();     // the targets no renderer wears
        private readonly HashSet<Material> excluded = new HashSet<Material>();
        private List<Material> excludedSaved = new List<Material>();     // survives a script reload like avatar; a HashSet does not
        private bool targetsDirty = true;
        private bool showTargets;

        // Values being edited live on a hidden material, so every type uses the same code path.
        // It always mirrors the first active target (reloaded whenever the target list changes).
        private Material work;
        private List<Material> activeCache = new List<Material>();
        private readonly Dictionary<string, bool> sectionOpen = new Dictionary<string, bool>();
        private readonly Dictionary<string, bool> sectionAdvanced = new Dictionary<string, bool>();
        private Material loadFrom;
        private bool showCopyFrom;
        private Vector2 scroll;
        private string status;
        // IsMixed results of the current Layout / Repaint pair (rebuilt on every Layout event).
        private readonly Dictionary<string, bool> mixedCache = new Dictionary<string, bool>();

        // "lilToon 標準設定": lilToon's own settings, on the Macaron targets above and (optionally) on the plain lilToon
        // materials of the same source (lilTargets = lilToon materials that are not Macaron).
        private readonly List<Material> lilTargets = new List<Material>();
        private List<Material> lilCache = new List<Material>();
        private bool lilOpen;
        private bool includePlainLil = true;
        private bool drawingLil;          // true while the lilToon rows are drawn / applied
        private DepthSourceStatus currentDepthStatus;
        private bool currentDepthLocked;
        private bool depthLightUnused;    // changes only on Layout

        [MenuItem("Macaron/lilMCR/Batch Settings 一括設定", false, 1)]
        public static void Open()
        {
            MacaronBatchEditor w = GetWindow<MacaronBatchEditor>();
            w.titleContent = new GUIContent(ML.T("lilMCR 批次設定"));
            w.minSize = new Vector2(420f, 560f);
            if(w.avatar == null && Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject))
            {
                Transform root = MacaronCore.FindAvatarRoot(Selection.activeGameObject.transform);
                if(root != null) w.avatar = root.gameObject;
            }
            w.targetsDirty = true;
        }

        public static void OpenFor(GameObject avatar)
        {
            Open();
            MacaronBatchEditor w = GetWindow<MacaronBatchEditor>();
            w.source = Source.Avatar;
            w.avatar = avatar;
            w.targetsDirty = true;
        }

        public static void OpenForSection(GameObject avatar, string sectionId)
        {
            OpenFor(avatar);
            MacaronBatchEditor w = GetWindow<MacaronBatchEditor>();
            if(!string.IsNullOrEmpty(sectionId)) w.sectionOpen[sectionId] = true;
            w.Repaint();
        }

        private void OnEnable()
        {
            targetsDirty = true;
            UndoHook(true);
            switchedMaterials.Watch(() => { if(source == Source.Avatar) { targetsDirty = true; Repaint(); } });
            foreach(Material m in excludedSaved) if(m != null) excluded.Add(m);
        }
        // lilMCR listens on Undo.undoRedoEvent (Unity 2022.2+), not Undo.undoRedoPerformed: one throwing handler there
        // (the VRChat SDK's Expressions Menu editor after its menu is closed) stops every handler after it.
#if UNITY_2022_2_OR_NEWER
        void UndoHook(bool on) { Undo.undoRedoEvent -= UndoEvent; if (on) Undo.undoRedoEvent += UndoEvent; }
        void UndoEvent(in UndoRedoInfo info) { OnUndo(); }
#else
        void UndoHook(bool on) { Undo.undoRedoPerformed -= OnUndo; if (on) Undo.undoRedoPerformed += OnUndo; }
#endif

        private void OnUndo()
        {
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            switchedMaterials.MarkOutdated();
            targetsDirty = true;
            mixedCache.Clear();
            Repaint();
        }
        private bool shadowDirSyncPending;
        private List<Material> shadowDirSyncMats;

        private void FlushPendingShadowDirSync()
        {
            if(!shadowDirSyncPending) return;
            shadowDirSyncPending = false;
            List<Material> pendingMats = shadowDirSyncMats;
            shadowDirSyncMats = null;
            if(source == Source.Avatar && avatar != null)
            {
                MacaronLightAdjuster.SyncShadowDirectionDefaults(avatar, true);
            }
            else if(pendingMats != null && pendingMats.Count > 0)
            {
                MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(pendingMats);
            }
        }

        private void OnDisable()
        {
            FlushPendingShadowDirSync();
            UndoHook(false);
            switchedMaterials.Stop();
            if(work != null) DestroyImmediate(work);
            work = null;
            if(MacaronIndentBridge.OnUnifiedWindowClosed != null) MacaronIndentBridge.OnUnifiedWindowClosed();
        }
        // Only the avatar source depends on the hierarchy; folder / project sources are rescanned on project changes.
        private void OnHierarchyChange() { if(source == Source.Avatar) { targetsDirty = true; Repaint(); } }
        private void OnProjectChange() { switchedMaterials.MarkOutdated(); targetsDirty = true; Repaint(); }
        private void OnFocus() { MacaronPrereqCache.MarkDepthUseDirty(); }

        private bool EnsureWork()
        {
            if(work != null) return true;
            Shader shader = MacaronCore.MainShader;
            if(shader == null) return false;
            work = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, name = "lilMCR Batch (temp)" };
            return true;
        }

        // The PCSS rows of the "Other" section need a shader that has them: work follows the active targets.
        private void MatchWorkShader(List<Material> list)
        {
            Material pcss = list.Find(m => MacaronCore.SupportsFinishProperty(m, MacaronCore.PropPattern));
            Shader shader = pcss == null ? MacaronCore.MainShader : (Shader.Find("Macaron/PCSS/lilToon") ?? pcss.shader);
            if(shader != null && work.shader != shader) work.shader = shader;
        }

        //------------------------------------------------------------------------------------------
        // GUI

        private void OnGUI()
        {
            titleContent.text = ML.T("lilMCR 批次設定");
            MacaronGUI.Banner(ML.T("lilMCR 批次設定"), ML.T("一次修改所有已轉換材質的設定。改動會立刻套用到全部目標材質。"));
            ML.LanguagePopup();

            if(!EnsureWork())
            {
                EditorGUILayout.HelpBox(ML.F("找不到 lilMCR 著色器（{0}）。", MacaronCore.ShaderMain), MessageType.Error);
                return;
            }

            if(targetsDirty) CollectTargets();
            if(Event.current.type == EventType.Layout) mixedCache.Clear();

            currentDepthStatus = (source == Source.Avatar && avatar != null && !EditorUtility.IsPersistent(avatar))
                ? MacaronPrereqCache.GetDepthStatus(avatar)
                : DepthSourceStatus.Unknown;
            currentDepthLocked = MacaronPrereqCache.IsDepthLocked(currentDepthStatus);
            if(Event.current.type == EventType.Layout) depthLightUnused = source == Source.Avatar && MacaronPrereqCache.IsDepthLightUnused(avatar);

            scroll = EditorGUILayout.BeginScrollView(scroll);

            // 1. Targets
            MacaronGUI.Step(1, ML.T("要修改哪些材質"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                source = (Source)MacaronGUI.Toolbar((int)source, ML.TA(SourceLabels));
                switch(source)
                {
                    case Source.Avatar:
                        avatar = (GameObject)EditorGUILayout.ObjectField(ML.T("角色"), avatar, typeof(GameObject), true);
                        break;
                    case Source.Folder:
                        folder = (DefaultAsset)EditorGUILayout.ObjectField(ML.T("資料夾"), folder, typeof(DefaultAsset), false);
                        if(folder == null && GUILayout.Button(ML.F("使用轉換資料夾（{0}）", MacaronCore.ConvertedMaterialsDir), EditorStyles.miniButton))
                        {
                            string pickDir = AssetDatabase.IsValidFolder(MacaronCore.ConvertedMaterialsDir)
                                ? MacaronCore.ConvertedMaterialsDir
                                : MacaronCore.LegacyConvertedMaterialsDir;
                            folder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(pickDir);
                        }
                        break;
                    default:
                        break;
                }
                if(EditorGUI.EndChangeCheck())
                {
                    excluded.Clear();
                    excludedSaved.Clear();
                    CollectTargets();
                }

                int active = activeCache.Count;
                showTargets = MacaronGUI.InsetFoldout(showTargets, ML.F("找到 {0} 個 lilMCR 材質（{1} 個會被修改）", targets.Count, active));
                if(showTargets) DrawTargetList();

            }

            int activeCount = activeCache.Count;
            GUILayout.Space(8f);

            // 2. Values (written immediately)
            MacaronGUI.Step(2, ML.T("修改設定（立即套用）"), ML.T("顯示的是第一個材質的數值；顯示「—」的項目代表各材質的數值不同，修改後會統一。"));
            if(activeCount == 0)
            {
                EditorGUILayout.HelpBox(ML.T("沒有要修改的材質。請先在上面選擇角色、資料夾或整個專案。"), MessageType.Info);
            }
            else
            {
                if(currentDepthLocked && avatar != null)
                {
                    DrawDepthLockBanner(avatar, currentDepthStatus, activeCache);
                }
                else if(depthLightUnused && avatar != null) MacaronDepthSource.DrawUnusedNotice(avatar);
                foreach(Material m in activeCache)
                {
                    if(MacaronCore.Exceeds64TextureBudget(m))
                    {
                        bool indentMaskHint = m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f
                            && m.HasProperty("_MCR_IndentMask") && m.GetTexture("_MCR_IndentMask") != null;
                        string msg = indentMaskHint
                            ? ML.T("此半透明／折射材質同時啟用了「部位細節」、凹陷遮罩與其他遮罩，可能超過 DX11 的 64 張貼圖上限。Refraction 材質建議將凹陷遮罩來源改為「共用整體遮罩 G 通道」（並清除專用凹陷遮罩），或改用 Cutout／關閉部位細節。")
                            : ML.T("此半透明／折射材質同時啟用了「部位細節」與遮罩，可能超過 DX11 的 64 張貼圖上限。建議改用 Cutout、移除遮罩，或關閉部位細節。");
                        EditorGUILayout.HelpBox(msg, MessageType.Warning);
                        break;
                    }
                }
            }
            // One-click quality tiers for every active material.
            using(new EditorGUI.DisabledScope(activeCount == 0))
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(ML.T("一鍵套用品質檔次"), EditorStyles.boldLabel);
                int tier = MacaronGUI.TierButtons();
                if(tier >= 0)
                {
                    ApplyTierWithDepthGuard(tier);
                }
            }

            GUILayout.Space(4f);
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                showCopyFrom = MacaronGUI.InsetFoldout(showCopyFrom, ML.T("從其他材質複製設定"));
                if(showCopyFrom)
                {
                    EditorGUILayout.BeginHorizontal();
                    loadFrom = (Material)EditorGUILayout.ObjectField(loadFrom, typeof(Material), false);
                    using(new EditorGUI.DisabledScope(activeCount == 0 || loadFrom == null || !MacaronCore.IsMacaronMaterial(loadFrom)))
                    {
                        if(GUILayout.Button(ML.T("套用這個材質的全部設定"), EditorStyles.miniButton, MacaronGUI.FitWidth(ML.T("套用這個材質的全部設定"), EditorStyles.miniButton, 170f))) ApplyAllFrom(loadFrom);
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }
            GUILayout.Space(4f);

            float oldLabel = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Min(230f, position.width * 0.48f);
            using(new EditorGUI.DisabledScope(activeCount == 0))
            {
                foreach(MacaronSection section in MacaronCore.Sections) DrawSection(section);
            }

            // Parent: standard lilToon settings (its own targets, so it also works when there is no Macaron material).
            GUILayout.Space(8f);
            DrawLilToonSettings();
            EditorGUIUtility.labelWidth = oldLabel;

            EditorGUILayout.EndScrollView();

            // Tools (fixed at the bottom: safe maintenance left, destructive reset isolated right)
            GUILayout.Space(4f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            using(new EditorGUI.DisabledScope(activeCount == 0))
            {
                using(new EditorGUI.DisabledScope(source != Source.Avatar || avatar == null))
                {
                    if(GUILayout.Button(ML.T("重新偵測角色方向"), EditorStyles.miniButton)) RefreshAxis();
                }
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(ML.T("全部材質重置為預設值"), EditorStyles.miniButton)) ResetTargets();
            }
            EditorGUILayout.EndHorizontal();
            if(!string.IsNullOrEmpty(status)) EditorGUILayout.LabelField(status, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();
        }

        private void DrawTargetList()
        {
            EditorGUI.indentLevel++;
            foreach(Material m in targets)
            {
                EditorGUILayout.BeginHorizontal();
                bool on = !excluded.Contains(m);
                bool now = EditorGUILayout.Toggle(on, GUILayout.Width(30f));
                if(now != on)
                {
                    if(now) excluded.Remove(m); else excluded.Add(m);
                    excludedSaved = new List<Material>(excluded);
                    activeCache = ActiveTargets();
                    lilCache = LilScopeTargets();
                    mixedCache.Clear();
                    LoadFromFirstTarget();
                }
                using(new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField(m, typeof(Material), false);
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUI.indentLevel--;
        }

        private void DrawSection(MacaronSection section)
        {
            bool open;
            if(!sectionOpen.TryGetValue(section.Id, out open)) open = false;     // sections start folded

            bool sectionLocked = !drawingLil && currentDepthLocked && MacaronPrereqCache.IsDepthDependentSection(section.Id);
            string displayTitle = sectionLocked ? section.DisplayTitle + " [" + ML.T("需深度光源") + "]" : section.DisplayTitle;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUIContent header = new GUIContent(displayTitle, section.Help != null ? ML.T(section.Help) : null);
            open = EditorGUILayout.Foldout(open, header, true, EditorStyles.foldoutHeader);
            sectionOpen[section.Id] = open;

            if(open && section.Id == MacaronCore.FinishSection)
            {
                bool any = false;
                foreach(MacaronProp prop in section.Props)
                {
                    if(IsParentOff(prop)) continue;
                    int supported = 0, locked = 0;
                    foreach(Material m in activeCache)
                    {
                        if(!MacaronCore.SupportsFinishProperty(m, prop.Name)) continue;
                        supported++;
                        if(MacaronCore.IsLockedByPcf(m, prop.Name)) locked++;
                    }
                    if(supported == 0) continue;
                    any = true;
                    // Grey only when no target would change (a mixed selection edits the PCSS ones).
                    bool pcfLocked = locked == supported;
                    using(new EditorGUI.DisabledScope(pcfLocked)) DrawRow(prop);
                    if(pcfLocked && prop.ParentToggle == null) MacaronGUI.PcfLockNote();
                }
                if(!any)
                    EditorGUILayout.HelpBox(ML.T("GT7 支援 PC 線性 BRP／D3D11 的不透明、剪裁與一般透明材質。"), MessageType.Info);
            }
            else if(open)
            {
                if(sectionLocked && avatar != null)
                {
                    DrawDepthLockBanner(avatar, currentDepthStatus, activeCache);
                }

                using(new EditorGUI.DisabledScope(sectionLocked))
                {
                    if(!drawingLil && section.Id == "indent" && source == Source.Avatar && avatar != null && !EditorUtility.IsPersistent(avatar) && MacaronIndentBridge.IsAvailable)
                    {
                        bool hasIndent = MacaronIndentBridge.HasIndent != null && MacaronIndentBridge.HasIndent(avatar);
                        if(!hasIndent)
                        {
                            if(MacaronGUI.BigButton(ML.T("加入 Skin Press"), 28f))
                            {
                                status = MacaronIndentBridge.AddOrUpdateIndent(avatar, false);
                                mixedCache.Clear();
                                LoadFromFirstTarget();
                            }
                        }
                        else if(MacaronIndentBridge.DrawEmbeddedAvatarPanel != null)
                        {
                            MacaronIndentBridge.DrawEmbeddedAvatarPanel(avatar, () =>
                            {
                                mixedCache.Clear();
                                LoadFromFirstTarget();
                                Repaint();
                            });
                        }
                        GUILayout.Space(4f);
                    }

                    if(!drawingLil && section.Id == "indent")
                    {
                        bool indentOn = WorkValue("_MCR_IndentEnable") > 0.5f;
                        bool cardMixed = IsMixed("_MCR_IndentMaxDepth") || IsMixed("_MCR_IndentSoftness") || IsMixed("_MCR_IndentBulge");
                        MacaronGUI.IndentPreviewCard(
                            indentOn,
                            WorkValue("_MCR_IndentMaxDepth"),
                            WorkValue("_MCR_IndentSoftness"),
                            WorkValue("_MCR_IndentBulge"),
                            WorkValue("_MCR_IndentSharpness"),
                            WorkValue("_MCR_IndentTintStrength"),
                            work.HasProperty("_MCR_IndentTintColor") ? work.GetColor("_MCR_IndentTintColor") : new Color(0.96f, 0.54f, 0.54f, 1f),
                            WorkValue("_MCR_IndentShadowIntensity"),
                            work.HasProperty("_MCR_IndentShadowColor") ? work.GetColor("_MCR_IndentShadowColor") : new Color(0.68f, 0.56f, 0.58f, 1f),
                            cardMixed);
                        using(new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.LabelField(ML.T("預設風格"), GUILayout.Width(64f));
                            if(GUILayout.Button(ML.T("柔和臉部"), EditorStyles.miniButton)) ApplyIndentPresetToTargets(MacaronIndentPreset.SoftFace, ML.T("柔和臉部"));
                            if(GUILayout.Button(ML.T("彈性肌膚"), EditorStyles.miniButton)) ApplyIndentPresetToTargets(MacaronIndentPreset.SoftSkin, ML.T("彈性肌膚"));
                            if(GUILayout.Button(ML.T("Q彈軟綿"), EditorStyles.miniButton)) ApplyIndentPresetToTargets(MacaronIndentPreset.SquishyCheek, ML.T("Q彈軟綿"));
                            if(GUILayout.Button(ML.T("布料衣物"), EditorStyles.miniButton)) ApplyIndentPresetToTargets(MacaronIndentPreset.Cloth, ML.T("布料衣物"));
                        }
                        GUILayout.Space(2f);
                    }

                    if(section.EnableProp != null) DrawRow(new MacaronProp { Name = section.EnableProp, Label = "啟用", Kind = MacaronPropKind.Toggle });

                    bool hasAdvanced = false;
                    foreach(MacaronProp prop in section.Props)
                    {
                        if(prop.Advanced) { hasAdvanced = true; continue; }
                        DrawRow(prop);
                    }
                    if(hasAdvanced)
                    {
                        bool adv;
                        sectionAdvanced.TryGetValue(section.Id, out adv);
                        adv = MacaronGUI.InsetFoldout(adv, ML.T("進階設定"));
                        sectionAdvanced[section.Id] = adv;
                        if(adv)
                        {
                            EditorGUI.indentLevel++;
                            foreach(MacaronProp prop in section.Props) if(prop.Advanced) DrawRow(prop);
                            EditorGUI.indentLevel--;
                        }
                    }
                }
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawDepthLockBanner(GameObject targetAvatar, DepthSourceStatus depthStatus, List<Material> mats)
        {
            string msg = depthStatus == DepthSourceStatus.Disabled
                ? ML.T("此角色的深度光源（lilMCR_DepthSource）目前已停用，遮蔽、接觸陰影與深度輪廓光無法運作。")
                : ML.T("此角色目前沒有深度光源（僅 PCSS 模式或已移除），遮蔽、接觸陰影與深度輪廓光無法運作。");
            EditorGUILayout.HelpBox(msg, MessageType.Warning);
            using(new EditorGUILayout.HorizontalScope())
            {
                string installLabel = depthStatus == DepthSourceStatus.Disabled
                    ? ML.T("一鍵重新啟用深度光源")
                    : ML.T("一鍵安裝深度光源並解鎖");
                if(GUILayout.Button(installLabel, GUILayout.Height(22f)))
                {
                    MacaronDepthSource.InstallAndSync(targetAvatar);
                    LoadFromFirstTarget();
                }
                if(MacaronPrereqCache.HasAnyDepthFeatureEnabled(mats))
                {
                    if(GUILayout.Button(ML.T("關閉深度功能（切換為純 PCSS）"), GUILayout.Height(22f)))
                    {
                        MacaronDepthSource.DisableDepthFeaturesForPcssOnly(targetAvatar, excluded);
                        mixedCache.Clear();
                        LoadFromFirstTarget();
                    }
                }
            }
            GUILayout.Space(2f);
        }

        private void ApplyTierWithDepthGuard(int tier)
        {
            bool keepPcssOnly = false;
            if(currentDepthLocked && avatar != null)
            {
                int choice = EditorUtility.DisplayDialogComplex(ML.T("lilMCR 批次設定"),
                    ML.T("套用品質檔次會開啟深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。"),
                    ML.T("安裝深度光源並套用"),
                    ML.T("取消"),
                    ML.T("僅套用非深度設定（保持純 PCSS）"));
                if(choice == 1) return;
                if(choice == 0) MacaronDepthSource.InstallAndSync(avatar);
                else keepPcssOnly = true;
            }
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Quality Tier");
            int group = Undo.GetCurrentGroup();
            List<Material> mats = ActiveTargets();
            int n = MacaronCore.ApplyTier(mats, tier);
            if(keepPcssOnly && mats.Count > 0)
            {
                Undo.RecordObjects(mats.ToArray(), "lilMCR Quality Tier");
                foreach(Material m in mats)
                {
                    if(m == null) continue;
                    if(m.HasProperty("_MCR_OccEnable")) m.SetFloat("_MCR_OccEnable", 0f);
                    if(m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
                    if(m.HasProperty("_MCR_DepthRimEnable")) m.SetFloat("_MCR_DepthRimEnable", 0f);
                    MacaronCore.SyncShaderKeywords(m);
                    EditorUtility.SetDirty(m);
                }
            }
            if(source == Source.Avatar) MacaronSwitchedMaterials.ApplyTierToAvatar(avatar, tier, excluded, switched, mats);
            if(source == Source.Avatar && avatar != null) MacaronLightAdjuster.SyncShadowDirectionDefaults(avatar, true);
            else MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(mats);
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
            mixedCache.Clear();
            LoadFromFirstTarget();
            status = ML.F("「{0}」已套用到 {1} 個材質。（可用 Ctrl+Z 復原）", ML.T(MacaronCore.TierLabels[tier]), n);
        }

        private float WorkValue(string name)
        {
            return work != null && work.HasProperty(name) ? work.GetFloat(name) : 0f;
        }

        private bool IsParentOff(MacaronProp prop)
        {
            return prop.ParentToggle != null && IsToggleOff(prop.ParentToggle) && (prop.ParentOther == null || IsToggleOff(prop.ParentOther));
        }

        private bool IsToggleOff(string name)
        {
            return WorkValue(name) <= 0.5f && !IsMixed(name);
        }

        private void DrawRow(MacaronProp prop)
        {
            if(prop.ParentToggle == null) { DrawRowControl(prop); return; }
            if(IsParentOff(prop)) return;
            EditorGUI.indentLevel++;
            DrawRowControl(prop);
            EditorGUI.indentLevel--;
        }

        private void DrawRowControl(MacaronProp prop)
        {
            if(prop.ColorInlineExtra || !prop.IsVisible(WorkValue)) return;
            if(!work.HasProperty(prop.Name)) return;
            if(MacaronCore.IsAvatarDataProp(prop.Name)) return;

            if(prop.SubHeader != null)
            {
                GUILayout.Space(2f);
                EditorGUILayout.LabelField(prop.Text(prop.SubHeader), EditorStyles.miniBoldLabel);
            }

            bool mixed = IsMixed(prop.Name);

            if(Event.current.type == EventType.MouseUp && shadowDirSyncPending)
            {
                FlushPendingShadowDirSync();
            }

            if(prop.Kind == MacaronPropKind.Direction)
            {
                EventType padEv = Event.current.type;
                EditorGUILayout.LabelField(prop.Content);
                Vector4 v = work.GetVector(prop.Name);
                Vector3 dir = new Vector3(v.x, v.y, v.z);
                int padSpace = Mathf.RoundToInt(WorkValue(prop.SpaceProp ?? MacaronCore.PropShadowSpace));
                bool ownDirection = prop.Name != MacaronCore.PropShadowDirection;   // no converter default, no menu that follows it
                Vector3 reset = ownDirection
                    ? (Vector3)MacaronCore.DefaultVector(work.shader, prop.Name)
                    : MacaronCore.DefaultDirectionFor(activeCache.Count > 0 ? activeCache[0] : null, padSpace);
                if(MacaronGUI.DirectionPad(ref dir, padSpace, mixed, reset, !ownDirection))
                {
                    work.SetVector(prop.Name, new Vector4(dir.x, dir.y, dir.z, 0f));
                    ApplyToTargets(prop);
                    if(ownDirection) return;
                    if(padEv == EventType.MouseDrag || padEv == EventType.MouseDown)
                    {
                        shadowDirSyncPending = true;
                        shadowDirSyncMats = new List<Material>(activeCache);
                    }
                    else
                    {
                        shadowDirSyncPending = true;
                        shadowDirSyncMats = new List<Material>(activeCache);
                        FlushPendingShadowDirSync();
                    }
                }
                return;
            }

            GUIContent label = prop.Content;
            EditorGUI.showMixedValue = mixed;
            switch(prop.Kind)
            {
                case MacaronPropKind.Toggle:
                {
                    EditorGUI.BeginChangeCheck();
                    bool b = EditorGUILayout.Toggle(label, work.GetFloat(prop.Name) > 0.5f);
                    if(EditorGUI.EndChangeCheck()) { work.SetFloat(prop.Name, b ? 1f : 0f); ApplyToTargets(prop); }
                    break;
                }
                case MacaronPropKind.Popup:
                {
                    float[] values;
                    GUIContent[] options = prop.Choices(WorkValue, out values);
                    float cur = prop.ShownValue(work.GetFloat(prop.Name), WorkValue);
                    int idx = 0;
                    for(int i = 0; i < values.Length; i++) if(Mathf.Approximately(cur, values[i])) idx = i;
                    EditorGUI.BeginChangeCheck();
                    idx = prop.Tabs ? MacaronGUI.TabRow(label, mixed ? -1 : idx, options) : MacaronGUI.PopupRow(label, idx, options);
                    if(EditorGUI.EndChangeCheck() && idx >= 0) { work.SetFloat(prop.Name, values[idx]); ApplyToTargets(prop); }
                    break;
                }
                case MacaronPropKind.Color:
                {
                    EditorGUI.BeginChangeCheck();
                    Color c = prop.Hdr
                        ? EditorGUILayout.ColorField(label, work.GetColor(prop.Name), true, true, true)
                        : EditorGUILayout.ColorField(label, work.GetColor(prop.Name));
                    if(EditorGUI.EndChangeCheck()) { work.SetColor(prop.Name, c); ApplyToTargets(prop); }
                    break;
                }
                case MacaronPropKind.Range2:
                {
                    Vector4 v = work.GetVector(prop.Name);
                    EditorGUILayout.LabelField(label);
                    EditorGUI.indentLevel++;
                    for(int c = 0; c < 2; c++)
                    {
                        EditorGUI.showMixedValue = IsVectorComponentMixed(prop.Name, c);
                        EditorGUI.BeginChangeCheck();
                        float next = EditorGUILayout.Slider(ML.T(prop.PairLabels[c]), v[c], prop.PairMin, prop.PairMax);
                        if(EditorGUI.EndChangeCheck())
                        {
                            v[c] = next;
                            work.SetVector(prop.Name, v);
                            ApplyVectorComponentToTargets(prop, c, next);
                        }
                    }
                    EditorGUI.showMixedValue = false;
                    EditorGUI.indentLevel--;
                    break;
                }
                case MacaronPropKind.Vec4:
                {
                    Vector4 v = work.GetVector(prop.Name);
                    EditorGUILayout.LabelField(label);
                    EditorGUI.indentLevel++;
                    // 2 to 4 values; without a range they are plain number fields (e.g. lilToon's AO map scale / offset).
                    int count = Mathf.Min(prop.VecLabels.Length, 4);
                    for(int c = 0; c < count; c++)
                    {
                        string vl = prop.Text(prop.VecLabels[c]);
                        EditorGUI.showMixedValue = IsVectorComponentMixed(prop.Name, c);
                        EditorGUI.BeginChangeCheck();
                        float next;
                        if(prop.VecLastToggle && c == count - 1) next = EditorGUILayout.Toggle(vl, v[c] > 0.5f) ? 1f : 0f;
                        else if(prop.VecMin != null && prop.VecMax != null && !float.IsNaN(prop.VecMin[c]) && !float.IsNaN(prop.VecMax[c]))
                            next = EditorGUILayout.Slider(vl, v[c], prop.VecMin[c], prop.VecMax[c]);
                        else next = EditorGUILayout.FloatField(vl, v[c]);
                        if(EditorGUI.EndChangeCheck())
                        {
                            v[c] = next;
                            work.SetVector(prop.Name, v);
                            ApplyVectorComponentToTargets(prop, c, next);
                        }
                    }
                    EditorGUI.showMixedValue = false;
                    EditorGUI.indentLevel--;
                    break;
                }
                case MacaronPropKind.Texture:
                {
                    EditorGUI.BeginChangeCheck();
                    Texture tex = (Texture)EditorGUILayout.ObjectField(label, work.GetTexture(prop.Name), typeof(Texture), false, GUILayout.Height(18f));
                    if(EditorGUI.EndChangeCheck()) { work.SetTexture(prop.Name, tex); ApplyToTargets(prop); }
                    break;
                }
                default:
                {
                    float value = work.GetFloat(prop.Name);
                    EditorGUI.BeginChangeCheck();
                    if(prop.InverseScale)
                    {
                        float uvSize = 1f / Mathf.Max(value, 0.25f);
                        uvSize = EditorGUILayout.Slider(label, uvSize, 0.0125f, 2f);
                        if(EditorGUI.EndChangeCheck()) { work.SetFloat(prop.Name, Mathf.Clamp(1f / Mathf.Max(uvSize, 0.0125f), 0.25f, 80f)); ApplyToTargets(prop); }
                        break;
                    }
                    if(!string.IsNullOrEmpty(prop.ColorExtra) && work.HasProperty(prop.ColorExtra))
                    {
                        using(new EditorGUILayout.HorizontalScope())
                        {
                            Vector2 crange;
                            if(TryGetRange(prop.Name, out crange)) value = EditorGUILayout.Slider(label, value, crange.x, crange.y);
                            else value = EditorGUILayout.FloatField(label, value);
                            if(EditorGUI.EndChangeCheck()) { work.SetFloat(prop.Name, value); ApplyToTargets(prop); }
                            EditorGUI.showMixedValue = IsMixed(prop.ColorExtra);
                            EditorGUI.BeginChangeCheck();
                            Color nextCol = EditorGUILayout.ColorField(GUIContent.none, work.GetColor(prop.ColorExtra), GUILayout.Width(44f));
                            if(EditorGUI.EndChangeCheck())
                            {
                                work.SetColor(prop.ColorExtra, nextCol);
                                ApplyPropByName(prop.ColorExtra, prop.Content.text);
                            }
                        }
                        break;
                    }
                    Vector2 range;
                    if(TryGetRange(prop.Name, out range)) value = EditorGUILayout.Slider(label, value, range.x, range.y);
                    else value = EditorGUILayout.FloatField(label, value);
                    if(EditorGUI.EndChangeCheck()) { work.SetFloat(prop.Name, value); ApplyToTargets(prop); }
                    break;
                }
            }
            EditorGUI.showMixedValue = false;
            if(prop.Name == "_MCR_OccQuality")
            {
                for(int i = 0; i < activeCache.Count; i++)
                {
                    Material t = activeCache[i];
                    if(t != null && t.HasProperty("_MCR_OccQuality") && Mathf.Approximately(t.GetFloat("_MCR_OccQuality"), MacaronCore.OccQualityPhoto))
                    {
                        EditorGUILayout.HelpBox(ML.T(MacaronCore.OccPhotoWarning), MessageType.Warning);
                        break;
                    }
                }
            }
        }

        private bool IsVectorComponentMixed(string name, int component)
        {
            string key = name + "#" + component;
            bool mixed;
            if(mixedCache.TryGetValue(key, out mixed)) return mixed;
            List<Material> scope = drawingLil ? lilCache : activeCache;
            if(!drawingLil && MacaronCore.IsFinishProperty(name)) scope = FinishScope(scope, name);
            mixed = false;
            if(scope.Count >= 2)
            {
                Material first = null;
                foreach(Material m in scope) if(m != null && m.HasProperty(name)) { first = m; break; }
                if(first != null)
                {
                    float fv = first.GetVector(name)[component];
                    for(int k = 0; k < scope.Count; k++)
                    {
                        Material m = scope[k];
                        if(m == null || m == first || !m.HasProperty(name)) continue;
                        if(Mathf.Abs(fv - m.GetVector(name)[component]) > 1e-5f) { mixed = true; break; }
                    }
                }
            }
            mixedCache[key] = mixed;
            return mixed;
        }

        // The targets a row of the "Other" section shows and edits: those that have the look. With PCSS and PCF materials
        // mixed, the looks PCF cannot draw are edited on the PCSS ones only.
        private static List<Material> FinishScope(List<Material> mats, string name)
        {
            List<Material> supported = mats.FindAll(m => MacaronCore.SupportsFinishProperty(m, name));
            List<Material> usable = supported.FindAll(m => !MacaronCore.IsLockedByPcf(m, name));
            return usable.Count > 0 ? usable : supported;
        }

        // FinishScope(mats, name)[0] without asking all of them, null when it is empty.
        private static Material FirstOfFinishScope(List<Material> mats, string name)
        {
            Material first = null;
            foreach(Material m in mats)
            {
                if(!MacaronCore.SupportsFinishProperty(m, name)) continue;
                if(!MacaronCore.IsLockedByPcf(m, name)) return m;
                if(first == null) first = m;
            }
            return first;
        }

        // true when the active targets do not all have the same value for this property.
        private bool IsMixed(string name)
        {
            bool mixed;
            if(mixedCache.TryGetValue(name, out mixed)) return mixed;
            mixed = ComputeMixed(name);
            mixedCache[name] = mixed;
            return mixed;
        }

        private bool ComputeMixed(string name)
        {
            List<Material> scope = drawingLil ? lilCache : activeCache;
            if(!drawingLil && MacaronCore.IsFinishProperty(name)) scope = FinishScope(scope, name);
            if(scope.Count < 2) return false;
            Shader s = work.shader;
            int i = s.FindPropertyIndex(name);
            if(i < 0) return false;
            ShaderPropertyType type = s.GetPropertyType(i);
            Material first = null;
            foreach(Material m in scope) if(m != null && m.HasProperty(name)) { first = m; break; }
            if(first == null) return false;
            for(int k = 0; k < scope.Count; k++)
            {
                Material m = scope[k];
                if(m == first) continue;
                if(m == null || !m.HasProperty(name)) continue;
                switch(type)
                {
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        if(!Mathf.Approximately(first.GetFloat(name), m.GetFloat(name))) return true;
                        break;
                    case ShaderPropertyType.Int:
                        if(first.GetInteger(name) != m.GetInteger(name)) return true;
                        break;
                    case ShaderPropertyType.Color:
                    case ShaderPropertyType.Vector:
                        if((first.GetVector(name) - m.GetVector(name)).sqrMagnitude > 1e-10f) return true;
                        break;
                    case ShaderPropertyType.Texture:
                        if(first.GetTexture(name) != m.GetTexture(name)) return true;
                        break;
                }
            }
            return false;
        }

        private bool TryGetRange(string name, out Vector2 range)
        {
            range = Vector2.zero;
            Shader s = work.shader;
            int i = s.FindPropertyIndex(name);
            if(i < 0 || s.GetPropertyType(i) != ShaderPropertyType.Range) return false;
            range = s.GetPropertyRangeLimits(i);
            return true;
        }

        //------------------------------------------------------------------------------------------
        // Targets

        private List<Material> ActiveTargets()
        {
            List<Material> list = new List<Material>();
            foreach(Material m in targets) if(m != null && !excluded.Contains(m)) list.Add(m);
            return list;
        }

        private void CollectTargets()
        {
            targetsDirty = false;
            CollectTargetsCore();
            activeCache = ActiveTargets();
            lilCache = LilScopeTargets();
            LoadFromFirstTarget();
        }

        private void CollectTargetsCore()
        {
            targets.Clear();
            lilTargets.Clear();
            switched.Clear();
            HashSet<Material> seen = new HashSet<Material>();

            if(source == Source.Avatar)
            {
                if(avatar == null) return;
                foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
                {
                    foreach(Material m in r.sharedMaterials) AddTarget(MacaronCore.UnwrapPreviewMaterial(m), seen);
                }
                // Last: the rows show the values of a worn material.
                switched = switchedMaterials.Read(avatar, seen);
                foreach(KeyValuePair<Material, Renderer> kv in switched) AddTarget(kv.Key);
                return;
            }

            string[] searchIn;
            if(source == Source.Folder)
            {
                if(folder == null) return;
                string path = AssetDatabase.GetAssetPath(folder);
                if(!AssetDatabase.IsValidFolder(path)) return;
                searchIn = new[] { path };
            }
            else
            {
                searchIn = new[] { "Assets" };
            }

            foreach(string guid in AssetDatabase.FindAssets("t:Material", searchIn))
            {
                AddTarget(AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)), seen);
            }
        }

        // Macaron materials -> targets; other lilToon materials -> lilTargets (only used by "lilToon 標準設定").
        private void AddTarget(Material m, HashSet<Material> seen)
        {
            if(m != null && seen.Add(m)) AddTarget(m);
        }

        private void AddTarget(Material m)
        {
            if(MacaronCore.IsMacaronMaterial(m)) targets.Add(m);
            else if(MacaronCore.IsLilToonMaterial(m)) lilTargets.Add(m);
        }

        /// <summary>Materials changed by the lilToon rows: the active Macaron targets, plus the plain lilToon ones when chosen.</summary>
        private List<Material> LilScopeTargets()
        {
            List<Material> list = ActiveTargets();
            if(includePlainLil) foreach(Material m in lilTargets) if(m != null) list.Add(m);
            return list;
        }

        //------------------------------------------------------------------------------------------
        // Actions

        private void LoadFrom(Material m)
        {
            if(m == null || work == null) return;
            foreach(int i in MacaronCore.McrPropertyIndices(work.shader))
            {
                MacaronCore.CopyProperty(m, work, work.shader.GetPropertyName(i));
            }
        }

        private void LoadFromFirstTarget()
        {
            if(work == null) return;
            List<Material> list = ActiveTargets();
            MatchWorkShader(list);
            if(list.Count > 0) LoadFrom(list[0]);
            else MacaronCore.ResetToDefaults(work, true);
            // The "Other" rows show the first target that can use each one.
            foreach(int i in MacaronCore.McrPropertyIndices(work.shader))
            {
                string name = work.shader.GetPropertyName(i);
                if(!MacaronCore.IsFinishProperty(name)) continue;
                Material first = FirstOfFinishScope(list, name);
                if(first != null) MacaronCore.CopyProperty(first, work, name);
                else MacaronCore.ResetPropertyToDefault(work, name);
            }
            LoadLilFromFirstTarget();
        }

        // The lilToon rows show the first lilToon target that has each property.
        private void LoadLilFromFirstTarget()
        {
            if(work == null) return;
            List<Material> list = LilScopeTargets();
            foreach(string name in MacaronCore.LilToonPropertyNames())
            {
                Material from = null;
                foreach(Material m in list) if(m != null && m.HasProperty(name)) { from = m; break; }
                if(from != null) MacaronCore.CopyProperty(from, work, name);
                else MacaronCore.ResetPropertyToDefault(work, name);
            }
        }

        private static bool IsDirectionProp(string name)
        {
            return name == MacaronCore.PropShadowDirection || name == MacaronCore.PropShadowSpace;
        }

        // A texture picker edits the reference only. Full copy/reset still includes tiling and offset.
        private void ApplyRowValue(Material destination, string name)
        {
            int index = work.shader.FindPropertyIndex(name);
            if(index < 0) return;
            if(work.shader.GetPropertyType(index) == ShaderPropertyType.Texture)
            {
                if(destination.HasProperty(name)) destination.SetTexture(name, work.GetTexture(name));
                return;
            }
            MacaronCore.CopyProperty(work, destination, name);
        }

        // One changed row -> every active target, immediately.
        private void ApplyVectorComponentToTargets(MacaronProp prop, int component, float value)
        {
            List<Material> mats = drawingLil
                ? LilScopeTargets().FindAll(m => m != null && m.HasProperty(prop.Name))
                : ActiveTargets();
            if(!drawingLil && MacaronCore.IsFinishProperty(prop.Name)) mats = FinishScope(mats, prop.Name);
            if(mats.Count == 0 || (!drawingLil && MacaronCore.IsAvatarDataProp(prop.Name))) return;

            Undo.RecordObjects(mats.ToArray(), drawingLil ? "lilToon Batch Settings" : "lilMCR Batch Settings");
            foreach(Material m in mats)
            {
                if(m == null || !m.HasProperty(prop.Name)) continue;
                Vector4 mv = m.GetVector(prop.Name);
                mv[component] = value;
                m.SetVector(prop.Name, mv);
                if(drawingLil)
                {
                    if(m.shader != null && m.shader.name.Contains("Multi"))
                    {
                        global::lilToon.lilMaterialUtils.SetupMultiMaterial(m);
                        MacaronCore.SyncShaderKeywords(m);
                    }
                }
                else
                {
                    MacaronCore.SyncShaderKeywords(m);
                }
                EditorUtility.SetDirty(m);
            }
            mixedCache.Clear();
            if(drawingLil) lilCache = LilScopeTargets();
            status = ML.F("「{0}」已套用到 {1} 個材質。（可用 Ctrl+Z 復原）", prop.Content.text, mats.Count);
        }

        private void ApplyToTargets(MacaronProp prop)
        {
            if(drawingLil) { ApplyLilToTargets(prop); return; }
            ApplyPropByName(prop.Name, prop.Content.text);
        }

        private void ApplyPropByName(string propName, string displayLabel)
        {
            List<Material> mats = ActiveTargets();
            bool finish = MacaronCore.IsFinishProperty(propName);
            if(finish) mats = FinishScope(mats, propName);
            if(mats.Count == 0 || MacaronCore.IsAvatarDataProp(propName)) return;

            // Unity merges the records of one drag (slider, color picker, direction pad) into one Undo step.
            Undo.RecordObjects(mats.ToArray(), "lilMCR Batch Settings");
            bool isSwitch = MacaronCore.IsSwitchPopup(propName);
            float switchValue = isSwitch ? work.GetFloat(propName) : 0f;
            bool pressOn = propName == "_MCR_IndentEnable" && work.GetFloat(propName) > 0.5f;
            foreach(Material m in mats)
            {
                if(pressOn) MacaronCore.TickIndentSoftMask(m);
                // Method / Part Detail kind change: each material updates its related settings.
                if(!isSwitch || !MacaronCore.SwitchPopup(m, propName, switchValue)) ApplyRowValue(m, propName);
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
            }
            // A method or Part Detail kind change also updates related settings, a pattern its texture: show them.
            // Skin Press turned on ticks "Softness From Mask" as well.
            if(isSwitch || pressOn || propName == MacaronCore.PropPattern || propName == MacaronCore.PropPatternKind) LoadFromFirstTarget();
            mixedCache.Clear();

            // Uzumore turned on for materials that were never set up (converted before this feature): their per-avatar
            // values (MacaronUzumore.Setup), so the switch alone is enough.
            if(propName == "_MCR_UzuEnable" && work.GetFloat(propName) > 0.5f && source == Source.Avatar && avatar != null
                && !MacaronUzumore.IsSetUp(mats))
            {
                // Worn and switched ones apart: a switched material without the values must not reset those of the worn ones.
                int group = Undo.GetCurrentGroup();
                HashSet<Material> notWorn = MacaronSwitchedMaterials.With(excluded, switched);
                if(!MacaronUzumore.IsSetUp(mats.Where(m => !notWorn.Contains(m))))
                    Debug.Log("[lilMCR] " + avatar.name + "\n" + MacaronUzumore.Setup(avatar, notWorn));
                MacaronUzumore.SetUp(avatar, switched.FindAll(kv => mats.Contains(kv.Key) && !MacaronUzumore.IsSetUp(new[] { kv.Key })));
                Undo.CollapseUndoOperations(group);
                LoadFromFirstTarget();
            }

            // Part Detail turned on or its detail texture changed: fill the bundled texture or auto-detect a normal map.
            if((propName == "_MCR_SkinEnable" && work.GetFloat(propName) > 0.5f) || propName == "_MCR_SkinTex")
            {
                foreach(Material m in mats) { if(MacaronCore.EnsureSkinTexture(m)) EditorUtility.SetDirty(m); }
                LoadFromFirstTarget();
            }

            // Offset Rim: its direction and its height gradient use the avatar's axis and height.
            if(source == Source.Avatar && avatar != null && (propName == MacaronCore.PropRimGradient || propName == "_MCR_OffsetRimSpace"))
                WriteAvatarBasis(mats);

            // Direction changed on an avatar: refresh its axis too.
            if(IsDirectionProp(propName) || propName == "_MCR_ShadowEnable")
            {
                if(source == Source.Avatar && avatar != null)
                {
                    if(IsDirectionProp(propName))
                        WriteAvatarBasis(mats);
                    if(propName != MacaronCore.PropShadowDirection)
                        MacaronLightAdjuster.SyncShadowDirectionDefaults(avatar, true);
                }
                else if(propName != MacaronCore.PropShadowDirection)
                {
                    MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(mats);
                }
            }
            if(!finish) activeCache = mats;
            status = ML.F("「{0}」已套用到 {1} 個材質。（可用 Ctrl+Z 復原）", displayLabel, mats.Count);
        }

        private void ApplyIndentPresetToTargets(MacaronIndentPreset preset, string presetLabel)
        {
            List<Material> mats = ActiveTargets();
            if(mats.Count == 0) return;
            Undo.RecordObjects(mats.ToArray(), "Apply lilMCR Indent Preset");
            foreach(Material m in mats)
            {
                MacaronCore.ApplyIndentPreset(m, preset);
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
            }
            mixedCache.Clear();
            LoadFromFirstTarget();
            status = ML.F("「{0}」已套用到 {1} 個材質。（可用 Ctrl+Z 復原）", presetLabel, mats.Count);
        }

        // lilToon row -> every lilToon target that has the property. lilToonMulti keeps its features in shader keywords,
        // so those materials are set up again the way lilToon's own Inspector does after a change.
        private void ApplyLilToTargets(MacaronProp prop)
        {
            List<Material> mats = new List<Material>();
            foreach(Material m in LilScopeTargets()) if(m != null && m.HasProperty(prop.Name)) mats.Add(m);
            if(mats.Count == 0) return;

            Undo.RecordObjects(mats.ToArray(), "lilToon Batch Settings");
            foreach(Material m in mats)
            {
                ApplyRowValue(m, prop.Name);
                if(m.shader.name.Contains("Multi"))
                {
                    global::lilToon.lilMaterialUtils.SetupMultiMaterial(m);
                    MacaronCore.SyncShaderKeywords(m);
                }
                EditorUtility.SetDirty(m);
            }
            mixedCache.Clear();
            lilCache = LilScopeTargets();
            status = ML.F("「{0}」已套用到 {1} 個材質。（可用 Ctrl+Z 復原）", prop.Content.text, mats.Count);
        }

        //------------------------------------------------------------------------------------------
        // lilToon standard settings (parent section)

        private void DrawLilToonSettings()
        {
            lilOpen = MacaronGUI.ParentFoldout(ML.T("lilToon 標準設定"), lilOpen);
            if(!lilOpen) return;

            EditorGUI.BeginChangeCheck();
            includePlainLil = EditorGUILayout.ToggleLeft(ML.F("也套用到未轉換的 lilToon 材質（{0} 個）", lilTargets.Count), includePlainLil);
            if(EditorGUI.EndChangeCheck())
            {
                lilCache = LilScopeTargets();
                LoadLilFromFirstTarget();
                mixedCache.Clear();
            }

            int count = lilCache.Count;
            if(count == 0)
            {
                EditorGUILayout.HelpBox(ML.T("沒有可修改的 lilToon 材質。請先在上面選擇角色、資料夾或整個專案。"), MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField(ML.F("會修改 {0} 個 lilToon 材質。", count), EditorStyles.miniLabel);

            using(new MacaronGUI.ChildScope())
            {
                drawingLil = true;
                try
                {
                    foreach(MacaronSection section in MacaronCore.LilToonSections) DrawSection(section);
                }
                finally
                {
                    drawingLil = false;
                }
            }
        }

        private void ApplyAllFrom(Material sourceMaterial)
        {
            List<Material> mats = ActiveTargets();
            if(sourceMaterial == null || mats.Count == 0) return;

            bool keepPcssOnly = false;
            if(currentDepthLocked && avatar != null && MacaronCore.UsesDepthFeatures(sourceMaterial))
            {
                int choice = EditorUtility.DisplayDialogComplex(ML.T("lilMCR 批次設定"),
                    ML.T("來源材質包含深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。"),
                    ML.T("安裝深度光源並套用"),
                    ML.T("取消"),
                    ML.T("僅套用非深度設定（保持純 PCSS）"));
                if(choice == 1) return;
                if(choice == 0) MacaronDepthSource.InstallAndSync(avatar);
                else keepPcssOnly = true;
            }
            else if(!EditorUtility.DisplayDialog(ML.T("lilMCR 批次設定"), ML.F("把「{0}」的全部 lilMCR 設定套用到 {1} 個材質？\n（影子方向的角色軸會保留，可用 Ctrl+Z 復原）", sourceMaterial.name, mats.Count), ML.T("套用"), ML.T("取消"))) return;

            LoadFrom(sourceMaterial);
            Undo.RecordObjects(mats.ToArray(), "lilMCR Batch Settings");
            foreach(Material m in mats)
            {
                if(m == sourceMaterial) continue;
                foreach(int i in MacaronCore.McrPropertyIndices(work.shader))
                {
                    string name = work.shader.GetPropertyName(i);
                    if(MacaronCore.IsAvatarDataProp(name) || MacaronCore.IsPerMeshProp(name) || name == "_MCR_IndentAdjActive") continue;
                    if(!sourceMaterial.HasProperty(name)) continue;      // no PCSS on the source: the targets keep theirs
                    if(keepPcssOnly && (name == "_MCR_OccEnable" || name == "_MCR_ShadowEnable" || name == "_MCR_DepthRimEnable")) continue;
                    MacaronCore.CopyProperty(work, m, name);
                }
                if(keepPcssOnly)
                {
                    if(m.HasProperty("_MCR_OccEnable")) m.SetFloat("_MCR_OccEnable", 0f);
                    if(m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
                    if(m.HasProperty("_MCR_DepthRimEnable")) m.SetFloat("_MCR_DepthRimEnable", 0f);
                }
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
            }
            if(source == Source.Avatar && avatar != null)
            {
                WriteAvatarBasis(mats);
                MacaronLightAdjuster.SyncShadowDirectionDefaults(avatar, true);
            }
            else
            {
                MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(mats);
            }
            mixedCache.Clear();
            LoadFromFirstTarget();
            AssetDatabase.SaveAssets();
            status = ML.F("已把「{0}」的設定套用到 {1} 個材質。（可用 Ctrl+Z 復原）", sourceMaterial.name, mats.Count);
        }

        private void ResetTargets()
        {
            List<Material> mats = ActiveTargets();
            if(mats.Count == 0) return;

            bool keepPcssOnly = false;
            if(currentDepthLocked && avatar != null)
            {
                int choice = EditorUtility.DisplayDialogComplex(ML.T("lilMCR 批次設定"),
                    ML.T("重置為預設值會開啟深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。"),
                    ML.T("安裝深度光源並套用"),
                    ML.T("取消"),
                    ML.T("僅套用非深度設定（保持純 PCSS）"));
                if(choice == 1) return;
                if(choice == 0) MacaronDepthSource.InstallAndSync(avatar);
                else keepPcssOnly = true;
            }
            else if(!EditorUtility.DisplayDialog(ML.T("lilMCR 批次設定"), ML.F("{0} 個材質的 lilMCR 設定全部恢復成預設值？\n（影子方向的角色軸會保留，可用 Ctrl+Z 復原）", mats.Count), ML.T("重置"), ML.T("取消"))) return;

            Undo.RecordObjects(mats.ToArray(), "lilMCR Batch Reset");
            foreach(Material m in mats)
            {
                MacaronCore.ResetToDefaults(m, true);
                MacaronCore.TickIndentSoftMask(m);
                if(keepPcssOnly)
                {
                    if(m.HasProperty("_MCR_OccEnable")) m.SetFloat("_MCR_OccEnable", 0f);
                    if(m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
                    if(m.HasProperty("_MCR_DepthRimEnable")) m.SetFloat("_MCR_DepthRimEnable", 0f);
                }
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
            }
            if(source == Source.Avatar && avatar != null) MacaronLightAdjuster.SyncShadowDirectionDefaults(avatar, true);
            else MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(mats);
            AssetDatabase.SaveAssets();
            mixedCache.Clear();
            LoadFromFirstTarget();
            status = ML.F("{0} 個材質已重置為預設值。", mats.Count);
        }

        private int WriteAvatarBasis(List<Material> mats)
        {
            var only = new HashSet<Material>(mats);
            return MacaronCore.WriteAvatarBasisForAvatar(avatar, only) + MacaronSwitchedMaterials.WriteAvatarBasis(avatar, switched.FindAll(kv => only.Contains(kv.Key)));
        }

        private void RefreshAxis()
        {
            List<Material> mats = ActiveTargets();
            if(avatar == null || mats.Count == 0) return;
            Undo.RecordObjects(mats.ToArray(), "lilMCR Refresh Avatar Axis");
            int n = WriteAvatarBasis(mats);
            AssetDatabase.SaveAssets();
            status = ML.F("已重新偵測 {0} 個材質的角色方向。", n);
        }
    }

    /// <summary>
    /// Materials that only an animation clip or an MA Material Setter / Swap puts on an avatar, each with the renderer that
    /// gets it. An instance is the cache of one window: it reads the clips again only when one of them, a controller or a
    /// component that brings them changes.
    /// </summary>
    public sealed class MacaronSwitchedMaterials
    {
        // One material key. The renderer is looked up on every read, so moved, new and deleted objects need no new clip walk.
        private struct Key : IEquatable<Key>
        {
            public Transform Root;
            public string Path;
            public Type Type;
            public Material Material;
            public bool Equals(Key o) { return ReferenceEquals(Root, o.Root) && ReferenceEquals(Material, o.Material) && Type == o.Type && Path == o.Path; }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode() { return (Path.GetHashCode() * 397) ^ RuntimeHelpers.GetHashCode(Material); }
        }

        private static readonly HashSet<string> SourceComponents = new HashSet<string>(StringComparer.Ordinal)
        {
            "Animator", "VRCAvatarDescriptor", "ModularAvatarMergeAnimator", "ModularAvatarMergeBlendTree",
            "ModularAvatarMaterialSetter", "ModularAvatarMaterialSwap",
        };

        private GameObject avatar;
        private bool outdated = true;
        private Action changed;
        private List<UnityEngine.Object> sources = new List<UnityEngine.Object>();
        private readonly HashSet<AnimationClip> clips = new HashSet<AnimationClip>();
        private readonly List<Key> keys = new List<Key>();

        /// <summary>Starts to follow changes (onChanged: the list may be another one now). Call Stop when the window closes.</summary>
        public void Watch(Action onChanged)
        {
            Stop();
            changed = onChanged;
            ObjectChangeEvents.changesPublished += OnChanges;
        }

        public void Stop()
        {
            ObjectChangeEvents.changesPublished -= OnChanges;
            changed = null;
        }

        /// <summary>The next Read reads the clips again (project change, Undo).</summary>
        public void MarkOutdated() { outdated = true; }

        /// <summary>The switched materials that are not in known yet; they are added to it. Pass the materials the renderers wear.</summary>
        public List<KeyValuePair<Material, Renderer>> Read(GameObject target, HashSet<Material> known)
        {
            var result = new List<KeyValuePair<Material, Renderer>>();
            if(target == null) return result;
            List<UnityEngine.Object> current = Sources(target);
            if(outdated || avatar != target || !current.SequenceEqual(sources))
            {
                avatar = target;
                sources = current;
                ReadClips();
                outdated = false;
            }
            foreach(Key key in keys)
            {
                if(key.Material == null || key.Root == null || known.Contains(key.Material)) continue;
                Transform t = key.Path.Length == 0 ? key.Root : key.Root.Find(key.Path);
                Component r = t != null ? t.GetComponent(key.Type) : null;
                if(!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                known.Add(key.Material);
                result.Add(new KeyValuePair<Material, Renderer>(key.Material, (Renderer)r));
            }
            foreach(KeyValuePair<Material, Renderer> kv in MacaronCore.CollectSwitchedMaterials(target))
                if(known.Add(kv.Key)) result.Add(kv);
            return result;
        }

        private void ReadClips()
        {
            clips.Clear();
            keys.Clear();
            var seen = new HashSet<Key>();
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(avatar))
            {
                clips.Add(scoped.Clip);
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(scoped.Clip))
                {
                    if(!typeof(Renderer).IsAssignableFrom(b.type) || !b.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    foreach(ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(scoped.Clip, b))
                    {
                        Material m = k.value as Material;
                        if(m == null) continue;
                        var key = new Key { Root = scoped.PathRoot, Path = b.path ?? string.Empty, Type = b.type, Material = m };
                        if(seen.Add(key)) keys.Add(key);
                    }
                }
            }
        }

        // The controllers and motions CollectAvatarScopedAnimationClips starts from, and the components that hold them: a prefab
        // that is put on again brings the same controller with other objects.
        private static List<UnityEngine.Object> Sources(GameObject target)
        {
            var list = new List<UnityEngine.Object>();
            void Add(Component holder, object o)
            {
                if(!(o is UnityEngine.Object source) || source == null) return;
                list.Add(holder);
                list.Add(source);
            }
            foreach(Animator a in target.GetComponentsInChildren<Animator>(true)) Add(a, a.runtimeAnimatorController);
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
            foreach(VRCAvatarDescriptor d in target.GetComponentsInChildren<VRCAvatarDescriptor>(true))
            {
                if(d.baseAnimationLayers != null) foreach(VRCAvatarDescriptor.CustomAnimLayer layer in d.baseAnimationLayers) Add(d, layer.animatorController);
                if(d.specialAnimationLayers != null) foreach(VRCAvatarDescriptor.CustomAnimLayer layer in d.specialAnimationLayers) Add(d, layer.animatorController);
            }
#endif
            Type merge = MacaronLightAdjuster.MAType("ModularAvatarMergeAnimator");
            if(merge != null) foreach(Component c in target.GetComponentsInChildren(merge, true)) Add(c, MacaronLightAdjuster.GetMember(c, "animator"));
            foreach(Component c in MacaronCore.MergeMotions(target)) Add(c, MacaronCore.ReadMergeMotion(c));
            return list;
        }

        private void OnChanges(ref ObjectChangeEventStream stream)
        {
            if(avatar == null) return;
            for(int i = 0; i < stream.length; i++)
            {
                int id;
                switch(stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        stream.GetChangeAssetObjectPropertiesEvent(i, out ChangeAssetObjectPropertiesEventArgs asset);
                        id = asset.instanceId;
                        break;
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out ChangeGameObjectOrComponentPropertiesEventArgs component);
                        id = component.instanceId;
                        break;
                    default: continue;
                }
                if(!Matters(EditorUtility.InstanceIDToObject(id))) continue;
                outdated = true;
                if(changed != null) changed();
                return;
            }
        }

        private bool Matters(UnityEngine.Object o)
        {
            if(o is AnimationClip clip) return clips.Contains(clip);
            if(o is Motion || o is RuntimeAnimatorController || o is AnimatorStateMachine || o is AnimatorState) return true;
            return o is Component c && SourceComponents.Contains(c.GetType().Name) && c.transform.IsChildOf(avatar.transform);
        }

        //------------------------------------------------------------------------------------------
        // Per-avatar values of switched materials

        /// <summary>MacaronCore.ApplyTierToAvatar after ApplyTier(targets), where targets has materials of switched as well.</summary>
        public static void ApplyTierToAvatar(GameObject avatar, int tier, ICollection<Material> exclude, List<KeyValuePair<Material, Renderer>> switched, ICollection<Material> targets)
        {
            MacaronCore.ApplyTierToAvatar(avatar, tier, With(exclude, switched));
            MacaronUzumore.SetUp(avatar, switched.FindAll(kv => targets.Contains(kv.Key)));
        }

        internal static HashSet<Material> With(IEnumerable<Material> materials, List<KeyValuePair<Material, Renderer>> switched)
        {
            var all = new HashSet<Material>(materials);
            foreach(KeyValuePair<Material, Renderer> kv in switched) all.Add(kv.Key);
            return all;
        }

        /// <summary>MacaronCore.WriteAvatarBasisForAvatar for known pairs. Returns the count.</summary>
        internal static int WriteAvatarBasis(GameObject avatar, ICollection<KeyValuePair<Material, Renderer>> materials)
        {
            if(avatar == null || materials.Count == 0) return 0;
            float bodyHeight = MacaronUzumore.BodyHeight(avatar);
            foreach(KeyValuePair<Material, Renderer> kv in materials)
            {
                MacaronCore.WriteAvatarBasis(kv.Key, kv.Value, avatar.transform, bodyHeight);
                EditorUtility.SetDirty(kv.Key);
            }
            return materials.Count;
        }
    }
}
#endif
