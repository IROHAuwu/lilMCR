#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    /// <summary>
    /// Macaron > 角色轉換
    /// Drop an avatar, pick the shadow direction, press one button.
    ///  - lilToon (all variants, incl. transparent / fur / gem) -> same Macaron variant (copy)
    ///  - Already Macaron -> settings reset to the defaults in place
    ///  - Original materials are never modified.
    /// </summary>
    public class MacaronConverter : EditorWindow
    {
        public enum ConversionMode { Full = 0, PcssOnly = 1 }

        public struct PcssOnlyConvertResult
        {
            public int Converted;
            public int Reset;
            public int Skipped;
            public int Failed;
            public int LeftAlone;
            public bool PcssApplied;
            public string Message;
        }

        // Exclude: chosen by the user (the list below the plan). Neither converted nor reset, left exactly as it is.
        private enum Job { Convert, Reset, Skip, Exclude }

        private class Entry
        {
            public Material Material;
            public Renderer Renderer;
            public Job Action;
            public string Target;
            public string Note;
        }

        private GameObject avatar;
        private int space = 0;
        private Vector3 direction;
        private bool directionInit;

        private List<Entry> plan = new List<Entry>();
        private List<MacaronContainer.LegacyObjectInfo> legacyRootObjects = new List<MacaronContainer.LegacyObjectInfo>();
        private bool planDirty = true;
        private bool depthLightUnused;      // changes only on Layout
        private bool showList;
        // Materials the user excluded: kept in the project's user settings (asset GUIDs), so running the Converter
        // again after adding clothes does not ask for them again.
        [SerializeField] private List<Material> excluded = new List<Material>();
        private bool excludedLoaded;
        private bool showExcluded;
        private bool showMask;
        private bool showRestore;
        private string excludeMessage;
        private const string ConfigExcluded = "Macaron.Converter.Excluded";
        // The avatar the list was made for: putting another avatar in empties the list.
        private const string ConfigExcludedOwner = "Macaron.Converter.ExcludedOwner";
        private GameObject excludedOwnerChecked;
        private const string PrefAddAdjuster = "Macaron.Converter.AddLightAdjuster";
        // Quality tier of the converted materials: 0 Lightest .. 4 Overkill.
        private const string PrefTier = "Macaron.Converter.Tier5";
        private const string PrefRestoreCleanup = "Macaron.Converter.RestoreCleanup";
        private const string PrefMode = "Macaron.Converter.Mode";
        private const string PrefAutoPcss = "Macaron.Converter.AutoApplyPcss";
        // Stored in the .meta (importer userData) of every converted material: "MacaronSource:<guid>:<local id>".
        public const string SourceTag = "MacaronSource:";
        private Dictionary<Material, Material> restoreMap = new Dictionary<Material, Material>();
        // FindSource results (its name fallback searches the project). Cleared when the project changes.
        private readonly Dictionary<Material, Material> sourceCache = new Dictionary<Material, Material>();
        private int restoreMissing;
        private Vector2 scroll;
        private string resultMessage;
        private MessageType resultType = MessageType.Info;

        // Optional lilMCR_PCSS reflection bridge (zero asmdef dependency).
        private static bool pcssBridgeChecked;
        private static System.Reflection.MethodInfo pcssApplyMethod;
        private static System.Reflection.MethodInfo pcssApplyConvertedMethod;
        private static System.Reflection.MethodInfo pcssWindowOpenMethod;

        private static bool IsPcssInstalled()
        {
            if(!pcssBridgeChecked)
            {
                pcssBridgeChecked = true;
                Type setupType = Type.GetType("lilMCR.PCSS.LilMCRPcssSetup, lilMCR.PCSS.Editor");
                if(setupType != null)
                {
                    pcssApplyMethod = setupType.GetMethod("Apply", new[] { typeof(GameObject), typeof(bool?) });
                    pcssApplyConvertedMethod = setupType.GetMethod("ApplyConverted", new[] { typeof(GameObject), typeof(ICollection<Material>) });
                }
                Type winType = Type.GetType("lilMCR.PCSS.LilMCRPcssWindow, lilMCR.PCSS.Editor");
                if(winType != null) pcssWindowOpenMethod = winType.GetMethod("Open", Type.EmptyTypes);
            }
            return pcssApplyMethod != null;
        }

        private static bool TryApplyPcss(GameObject targetAvatar, ICollection<Material> converted, bool allowWholeAvatar)
        {
            if(targetAvatar == null || converted.Count == 0 || !IsPcssInstalled()) return false;
            try
            {
                if(pcssApplyConvertedMethod != null)
                    return (bool)pcssApplyConvertedMethod.Invoke(null, new object[] { targetAvatar, converted });
                // Older optional PCSS packages only know how to write to the entire avatar.
                if(!allowWholeAvatar)
                {
                    Debug.LogWarning("[lilMCR] Automatic PCSS skipped to protect untouched materials. Update lilMCR_PCSS for scoped conversion.", targetAvatar);
                    return false;
                }
                pcssApplyMethod.Invoke(null, new object[] { targetAvatar, null });
                return true;
            }
            catch(Exception ex)
            {
                Debug.LogException(ex);
                return false;
            }
        }

        private static void OpenPcssWindow()
        {
            if(IsPcssInstalled() && pcssWindowOpenMethod != null) pcssWindowOpenMethod.Invoke(null, null);
        }

        //------------------------------------------------------------------------------------------
        // lilToon 2.x shader name -> Macaron variant of the same kind.
        private static readonly Dictionary<string, string> LilToonToMacaron = BuildMap();

        private static Dictionary<string, string> BuildMap()
        {
            string r = MacaronCore.ShaderRoot;
            string h = "Hidden/" + r;
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "lilToon",                                             r + "/lilToon" },
                { "Hidden/lilToonCutout",                                h + "/Cutout" },
                { "Hidden/lilToonTransparent",                           h + "/Transparent" },
                { "Hidden/lilToonOnePassTransparent",                    h + "/OnePassTransparent" },
                { "Hidden/lilToonTwoPassTransparent",                    h + "/TwoPassTransparent" },
                { "Hidden/lilToonOutline",                               h + "/OpaqueOutline" },
                { "Hidden/lilToonCutoutOutline",                         h + "/CutoutOutline" },
                { "Hidden/lilToonTransparentOutline",                    h + "/TransparentOutline" },
                { "Hidden/lilToonOnePassTransparentOutline",             h + "/OnePassTransparentOutline" },
                { "Hidden/lilToonTwoPassTransparentOutline",             h + "/TwoPassTransparentOutline" },
                { "Hidden/lilToonTessellation",                          h + "/Tessellation/Opaque" },
                { "Hidden/lilToonTessellationCutout",                    h + "/Tessellation/Cutout" },
                { "Hidden/lilToonTessellationTransparent",               h + "/Tessellation/Transparent" },
                { "Hidden/lilToonTessellationOnePassTransparent",        h + "/Tessellation/OnePassTransparent" },
                { "Hidden/lilToonTessellationTwoPassTransparent",        h + "/Tessellation/TwoPassTransparent" },
                { "Hidden/lilToonTessellationOutline",                   h + "/Tessellation/OpaqueOutline" },
                { "Hidden/lilToonTessellationCutoutOutline",             h + "/Tessellation/CutoutOutline" },
                { "Hidden/lilToonTessellationTransparentOutline",        h + "/Tessellation/TransparentOutline" },
                { "Hidden/lilToonTessellationOnePassTransparentOutline", h + "/Tessellation/OnePassTransparentOutline" },
                { "Hidden/lilToonTessellationTwoPassTransparentOutline", h + "/Tessellation/TwoPassTransparentOutline" },
                { "Hidden/lilToonLite",                                  r + "/lilToonLite" },
                { "Hidden/lilToonLiteCutout",                            h + "/Lite/Cutout" },
                { "Hidden/lilToonLiteTransparent",                       h + "/Lite/Transparent" },
                { "Hidden/lilToonLiteOnePassTransparent",                h + "/Lite/OnePassTransparent" },
                { "Hidden/lilToonLiteTwoPassTransparent",                h + "/Lite/TwoPassTransparent" },
                { "Hidden/lilToonLiteOutline",                           h + "/Lite/OpaqueOutline" },
                { "Hidden/lilToonLiteCutoutOutline",                     h + "/Lite/CutoutOutline" },
                { "Hidden/lilToonLiteTransparentOutline",                h + "/Lite/TransparentOutline" },
                { "Hidden/lilToonLiteOnePassTransparentOutline",         h + "/Lite/OnePassTransparentOutline" },
                { "Hidden/lilToonLiteTwoPassTransparentOutline",         h + "/Lite/TwoPassTransparentOutline" },
                { "Hidden/lilToonRefraction",                            h + "/Refraction" },
                { "Hidden/lilToonRefractionBlur",                        h + "/RefractionBlur" },
                { "Hidden/lilToonFur",                                   h + "/Fur" },
                { "Hidden/lilToonFurCutout",                             h + "/FurCutout" },
                { "Hidden/lilToonFurTwoPass",                            h + "/FurTwoPass" },
                { "Hidden/lilToonGem",                                   h + "/Gem" },
                { "_lil/lilToonMulti",                                   r + "/lilToonMulti" },
                { "Hidden/lilToonMultiOutline",                          h + "/MultiOutline" },
                { "Hidden/lilToonMultiRefraction",                       h + "/MultiRefraction" },
                { "Hidden/lilToonMultiFur",                              h + "/MultiFur" },
                { "Hidden/lilToonMultiGem",                              h + "/MultiGem" },
            };
        }

        [MenuItem("Macaron/lilMCR/Avatar Converter 変換", false, 0)]
        public static void Open()
        {
            MacaronConverter w = GetWindow<MacaronConverter>();
            w.titleContent = new GUIContent(ML.T("lilMCR 角色轉換"));
            w.minSize = new Vector2(400f, 560f);
            if(Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject) && w.avatar == null)
            {
                Transform root = MacaronCore.FindAvatarRoot(Selection.activeGameObject.transform);
                w.avatar = root != null ? root.gameObject : null;
                w.planDirty = true;
            }
        }

        private void OnHierarchyChange() { planDirty = true; Repaint(); }
        private void OnProjectChange() { sourceCache.Clear(); planDirty = true; Repaint(); }
        private void OnFocus() { planDirty = true; MacaronPrereqCache.MarkDepthUseDirty(); }

        //------------------------------------------------------------------------------------------
        // GUI

        private void OnGUI()
        {
            if(!directionInit)
            {
                direction = MacaronCore.DefaultDirection();
                space = MacaronCore.DefaultSpace();
                directionInit = true;
            }

            titleContent.text = ML.T("lilMCR 角色轉換");
            MacaronGUI.Banner("lilMCR", ML.T("把角色拖進來，選好模式與影子方向，按一下就完成。"));
            if(ML.LanguagePopup()) planDirty = true;   // the notes in the plan are written in the current language

            if(MacaronCore.MainShader == null)
            {
                EditorGUILayout.HelpBox(ML.F("找不到 lilMCR 著色器（{0}）。\n請確認 lilToon 已安裝，且著色器資料夾裡的 .lilcontainer 檔案完整。", MacaronCore.ShaderMain), MessageType.Error);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);

            // 1. Avatar
            MacaronGUI.Step(1, ML.T("選擇角色"));
            bool isPrefab = false;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                avatar = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true, GUILayout.Height(20f));
                if(EditorGUI.EndChangeCheck())
                {
                    planDirty = true;
                    resultMessage = null;
                }

                if(avatar != null && EditorUtility.IsPersistent(avatar))
                {
                    EditorGUILayout.HelpBox(ML.T("請放入場景（Hierarchy）中的角色，而不是 Project 裡的 Prefab。"), MessageType.Error);
                    isPrefab = true;
                }
                else if(avatar == null)
                {
                    EditorGUILayout.LabelField(ML.T("從 Hierarchy 拖曳角色到上方欄位。"), EditorStyles.wordWrappedMiniLabel);
                }
                else
                {
                    if(planDirty) BuildPlan();
                    DrawPlanSummary();
                    DrawAvatarHealthAndMigration();
                    DrawExcluded();
                }
            }
            if(isPrefab)
            {
                EditorGUILayout.EndScrollView();
                return;
            }

            GUILayout.Space(8f);

            ConversionMode mode = (ConversionMode)Mathf.Clamp(EditorPrefs.GetInt(PrefMode, 0), 0, 1);
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(ML.T("轉換模式"), EditorStyles.boldLabel);
                GUIContent[] modeBtns =
                {
                    new GUIContent(ML.T("完整模式（AO / 接觸影 / 深度光）"), ML.T("啟用完整 lilMCR 深度功能並建立 lilMCR_DepthSource（使用深度貼圖）。")),
                    new GUIContent(ML.T("僅 PCSS（零深度・1 燈 Poor）"), ML.T("僅使用 PCSS 柔影，關閉所有深度功能（_MCR_NO_DEPTH_FX）且不建立深度光源，維持 1 盞燈（Poor）與零深度貼圖負擔。")),
                };
                int nextMode = MacaronGUI.Toolbar((int)mode, modeBtns, 0f, 24f);
                if(nextMode != (int)mode)
                {
                    mode = (ConversionMode)nextMode;
                    EditorPrefs.SetInt(PrefMode, nextMode);
                }
            }

            GUILayout.Space(8f);

            // 2. Shadow direction (Full mode)
            if(mode == ConversionMode.Full)
            {
                MacaronGUI.Step(2, ML.T("影子方向"), ML.T(MacaronCore.SpaceHelp[space]));
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    GUIContent[] spaceBtns = new GUIContent[MacaronCore.SpaceLabels.Length];
                    for(int i = 0; i < MacaronCore.SpaceLabels.Length; i++)
                    {
                        spaceBtns[i] = new GUIContent(ML.T(MacaronCore.SpaceLabels[i]), ML.T(MacaronCore.SpaceHelp[i]));
                    }
                    space = MacaronGUI.Toolbar(space, spaceBtns);
                    GUILayout.Space(4f);
                    MacaronGUI.DirectionPad(ref direction, space, false);
                }

                GUILayout.Space(8f);
            }

            // 3. Quality, options and Convert (every input above the Convert button)
            MacaronGUI.Step(mode == ConversionMode.Full ? 3 : 2, ML.T(mode == ConversionMode.Full ? "品質與轉換" : "僅 PCSS 轉換"));
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if(mode == ConversionMode.Full)
                {
                    // Quality tier written to every converted / reset material.
                    EditorGUILayout.LabelField(ML.T("品質檔次"), EditorStyles.boldLabel);
                    int tier = Mathf.Clamp(EditorPrefs.GetInt(PrefTier, MacaronCore.TierStandard), 0, MacaronCore.TierMax);
                    int picked = MacaronGUI.TierButtons(tier);
                    if(picked >= 0) EditorPrefs.SetInt(PrefTier, picked);
                }
                else
                {
                    EditorGUILayout.HelpBox(ML.T("僅 PCSS 模式會關閉 AO、接觸陰影、深度輪廓光與埋入並啟用零深度變體（零 _CameraDepthTexture 負擔），不建立深度光源，讓角色僅保留 1 盞 PCSS 專用燈（維持 Poor 等級）。"), MessageType.Info);
                    bool pcssInstalled = IsPcssInstalled();
                    if(pcssInstalled)
                    {
                        bool autoPcss = EditorPrefs.GetBool(PrefAutoPcss, true);
                        bool nextAutoPcss = EditorGUILayout.ToggleLeft(ML.T("轉換後自動套用 lilMCR PCSS（建立專用聚光燈並切換 PCSS 著色器）"), autoPcss);
                        if(nextAutoPcss != autoPcss) EditorPrefs.SetBool(PrefAutoPcss, nextAutoPcss);
                    }
                    else
                    {
                        EditorGUILayout.HelpBox(ML.T("尚未偵測到 lilMCR_PCSS 資料夾。仍可轉換為零深度 lilMCR 材質，匯入 lilMCR_PCSS 後再套用即可。"), MessageType.Warning);
                    }
                }

                GUILayout.Space(6f);
                using(new EditorGUI.DisabledScope(!MacaronLightAdjuster.Available))
                {
                    bool add = EditorPrefs.GetBool(PrefAddAdjuster, true);
                    string adjTip = ML.T("埋入（鏡頭穿入）預設開啟，自己的視角預設不推回（需要光照調節器）。推回範圍依角色身高、圖層間距依網格自動設定。可在批次設定中開關。");
                    bool now = EditorGUILayout.ToggleLeft(new GUIContent(ML.T("加入光照調節器（Modular Avatar 選單）"), adjTip), add && MacaronLightAdjuster.Available);
                    if(MacaronLightAdjuster.Available && now != add) EditorPrefs.SetBool(PrefAddAdjuster, now);
                    if(now && MacaronLightAdjuster.Available)
                    {
                        EditorGUI.indentLevel++;
                        for(int i = 0; i < MacaronLightAdjuster.ItemCount; i++)
                        {
                            bool on = MacaronLightAdjuster.ItemEnabled(i);
                            bool next = EditorGUILayout.ToggleLeft(MacaronLightAdjuster.ItemLabel(i), on);
                            if(next != on) MacaronLightAdjuster.SetItemEnabled(i, next);
                        }
                        EditorGUI.indentLevel--;
                        if(!MacaronLightAdjuster.AnyItemEnabled)
                        {
                            EditorGUILayout.LabelField(ML.T("沒有選擇任何光照項目：只加入埋入用的圖層（自己的視角不推回），不加入選單。"), EditorStyles.wordWrappedMiniLabel);
                        }
                        DrawMenuOnlyButton();
                    }
                }
                if(!MacaronLightAdjuster.Available)
                {
                    EditorGUILayout.LabelField(ML.T("需要 Modular Avatar 才能使用光照調節器。"), EditorStyles.wordWrappedMiniLabel);
                }

                GUILayout.Space(8f);
                int work = CountWork();
                string convertTip = mode == ConversionMode.Full
                    ? ML.F("轉換後的材質存放在 {0}/<角色名稱>，原本的材質不會被修改。可用 Ctrl+Z 復原。", MacaronCore.ConvertedMaterialsDir)
                        + "\n" + ML.T("同時會在角色底下建立 lilMCR/lilMCR_DepthSource（讓 Unity 產生深度貼圖用的光源，已經有就不會重複建立）。")
                        + "\n" + ML.T("轉換時統一最低亮度 0.06、最高亮度 1；Fur 材質關閉 AO 與接觸陰影。")
                    : ML.F("轉換後的材質存放在 {0}/<角色名稱>，原本的材質不會被修改。可用 Ctrl+Z 復原。", MacaronCore.ConvertedMaterialsDir)
                        + "\n" + ML.T("僅 PCSS 模式不建立深度光源，深度功能全關並啟用零深度變體。");
                using(new EditorGUI.DisabledScope(avatar == null || work == 0))
                {
                    string ctaLabel = mode == ConversionMode.Full
                        ? (work > 0 ? ML.F("開始轉換（{0} 個材質）", work) : ML.T("開始轉換"))
                        : (work > 0 ? ML.F("開始僅 PCSS 轉換（{0} 個材質）", work) : ML.T("開始僅 PCSS 轉換"));
                    if(MacaronGUI.BigButton(new GUIContent(ctaLabel, convertTip), 38f))
                    {
                        if(mode == ConversionMode.Full) Run();
                        else RunPcssOnly();
                    }
                }

                if(!string.IsNullOrEmpty(resultMessage))
                {
                    GUILayout.Space(6f);
                    EditorGUILayout.HelpBox(resultMessage, resultType);
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        if(GUILayout.Button(ML.T("開啟批次設定（一次調整全部材質）"), GUILayout.Height(26f)))
                        {
                            MacaronBatchEditor.OpenFor(avatar);
                        }
                        if(mode == ConversionMode.PcssOnly && IsPcssInstalled() && GUILayout.Button(ML.T("開啟 lilMCR PCSS 設定"), GUILayout.Height(26f)))
                        {
                            OpenPcssWindow();
                        }
                    }
                }
            }

            // Optional tools and Restore (folded by default)
            GUILayout.Space(8f);
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                showMask = MacaronGUI.InsetFoldout(showMask, ML.T("遮罩生成器（選用）"));
                if(showMask)
                {
                    GUILayout.Space(2f);
                    MacaronMaskLauncher.Draw(avatar);
                }
            }

            if(avatar != null) DrawRestore();

            EditorGUILayout.EndScrollView();
        }

        // Secondary action: applies the item list above to the avatar's menu without converting materials.
        private void DrawMenuOnlyButton()
        {
            GUILayout.Space(4f);
            bool blocked = avatar == null || EditorUtility.IsPersistent(avatar) || !MacaronLightAdjuster.Available;
            using(new EditorGUI.DisabledScope(blocked))
            {
                string label = !blocked && MacaronContainer.FindLightAdjuster(avatar) != null
                    ? ML.T("僅更新選單（不重新轉換材質）")
                    : ML.T("僅加入選單（不轉換材質）");
                string tip = ML.T("僅依上方勾選項目建立或更新所選角色的 Modular Avatar 選單，不會修改或重新轉換材質（支援 Ctrl+Z 復原）。");
                if(GUILayout.Button(new GUIContent(label, tip), GUILayout.Height(24f))) RunMenuOnly();
            }
        }

        private void DrawAvatarHealthAndMigration()
        {
            if(avatar == null || EditorUtility.IsPersistent(avatar)) return;

            bool hasLilMcrMats = false;
            for(int i = 0; i < plan.Count; i++)
            {
                if(plan[i].Material != null && MacaronCore.IsMacaronMaterial(plan[i].Material))
                {
                    hasLilMcrMats = true;
                    break;
                }
            }

            if(hasLilMcrMats)
            {
                DepthSourceStatus depthStatus = MacaronPrereqCache.GetDepthStatus(avatar);
                if(Event.current.type == EventType.Layout) depthLightUnused = MacaronPrereqCache.IsDepthLightUnused(avatar);
                GUILayout.Space(4f);
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(depthStatus == DepthSourceStatus.Ready)
                    {
                        MacaronGUI.Chip(ML.T("深度光源：已就緒"), MacaronGUI.Mint, 128f);
                    }
                    else if(depthStatus == DepthSourceStatus.Disabled)
                    {
                        MacaronGUI.Chip(ML.T("深度光源：已停用"), MacaronGUI.Lemon, 128f);
                        if(GUILayout.Button(ML.T("重新啟用深度光源"), EditorStyles.miniButton, GUILayout.Height(20f)))
                        {
                            MacaronDepthSource.InstallAndSync(avatar);
                            planDirty = true;
                        }
                    }
                    else if(depthStatus == DepthSourceStatus.Missing)
                    {
                        MacaronGUI.Chip(ML.T("深度光源：未安裝"), MacaronGUI.Neutral, 128f);
                        if(GUILayout.Button(ML.T("安裝深度光源"), EditorStyles.miniButton, GUILayout.Height(20f)))
                        {
                            MacaronDepthSource.InstallAndSync(avatar);
                            planDirty = true;
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
                if(depthLightUnused && MacaronDepthSource.DrawUnusedNotice(avatar)) planDirty = true;
            }

            if(legacyRootObjects.Count > 0)
            {
                GUILayout.Space(4f);
                EditorGUILayout.HelpBox(ML.F("偵測到 {0} 個舊版根目錄物件，可整合至單一 lilMCR/ 資料夾（不影響既有功能）。", legacyRootObjects.Count), MessageType.Info);
                if(GUILayout.Button(ML.T("整理舊版物件至 lilMCR/ 資料夾"), EditorStyles.miniButton, GUILayout.Height(22f)))
                {
                    MacaronContainer.MigrationResult mr = MacaronContainer.MigrateLegacyObjects(avatar, true);
                    if(!mr.Cancelled && !string.IsNullOrEmpty(mr.Summary))
                    {
                        resultMessage = mr.Summary;
                        resultType = mr.SkippedPrefabCount > 0 ? MessageType.Warning : MessageType.Info;
                        planDirty = true;
                    }
                }
            }
        }

        private void DrawRestore()
        {
            GUILayout.Space(4f);
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                showRestore = MacaronGUI.InsetFoldout(showRestore, ML.T("還原原本的材質"));
                if(!showRestore) return;

                GUILayout.Space(2f);
                bool cleanup = EditorPrefs.GetBool(PrefRestoreCleanup, true);
                bool nextCleanup = EditorGUILayout.ToggleLeft(ML.T("同時移除 lilMCR_DepthSource、光照調節器和世界落影"), cleanup);
                if(nextCleanup != cleanup) EditorPrefs.SetBool(PrefRestoreCleanup, nextCleanup);

                GUILayout.Space(2f);
                using(new EditorGUI.DisabledScope(restoreMap.Count == 0))
                {
                    string label = restoreMap.Count > 0 ? ML.F("換回原本的材質（{0} 個）", restoreMap.Count) : ML.T("換回原本的材質");
                    GUIContent btn = new GUIContent(label, ML.T("只會換回角色上的材質，轉換產生的材質檔不會刪除。可用 Ctrl+Z 復原。"));
                    if(GUILayout.Button(btn, GUILayout.Height(24f)))
                    {
                        Restore();
                    }
                }
                if(restoreMissing > 0)
                {
                    EditorGUILayout.HelpBox(ML.F("有 {0} 個 lilMCR 材質找不到原本的材質（原本的材質已被刪除或改名，或本來就是 lilMCR 材質），會保持不變。", restoreMissing), MessageType.Warning);
                }
            }
        }

        private int CountWork()
        {
            int n = 0;
            foreach(Entry e in plan) if(e.Action == Job.Convert || e.Action == Job.Reset) n++;
            return n;
        }

        private void DrawPlanSummary()
        {
            int convert = 0, reset = 0, skip = 0, exclude = 0;
            foreach(Entry e in plan)
            {
                switch(e.Action)
                {
                    case Job.Convert: convert++; break;
                    case Job.Reset: reset++; break;
                    case Job.Exclude: exclude++; break;
                    default: skip++; break;
                }
            }

            GUILayout.Space(4f);
            EditorGUILayout.BeginHorizontal();
            MacaronGUI.Chip(ML.F("轉換 {0}", convert), MacaronGUI.Mint, 84f);
            MacaronGUI.Chip(ML.F("重置 {0}", reset), MacaronGUI.Lemon, 84f,
                reset > 0 ? ML.T("「重置」= 已經是 lilMCR 的材質，設定會恢復成預設值並套用下面的影子方向（遮罩貼圖會保留）。") : null);
            MacaronGUI.Chip(ML.F("不支援 {0}", skip), MacaronGUI.Neutral, 96f);
            if(exclude > 0) MacaronGUI.Chip(ML.F("除外 {0}", exclude), MacaronGUI.Neutral, 84f);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(2f);
            showList = MacaronGUI.InsetFoldout(showList, ML.F("材質清單（{0}）", plan.Count));
            if(!showList) return;

            Material toggle = null;
            foreach(Entry e in plan)
            {
                EditorGUILayout.BeginHorizontal();
                string tag;
                switch(e.Action)
                {
                    case Job.Convert: tag = ML.T("轉換"); break;
                    case Job.Reset: tag = ML.T("重置"); break;
                    case Job.Exclude: tag = ML.T("除外"); break;
                    default: tag = ML.T("略過"); break;
                }
                EditorGUILayout.LabelField(tag, EditorStyles.miniBoldLabel, GUILayout.Width(64f));
                using(new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField(e.Material, typeof(Material), false);
                }
                // Skip = nothing would be done to it anyway.
                if(e.Action == Job.Exclude)
                {
                    if(GUILayout.Button(ML.T("取消除外"), EditorStyles.miniButton, GUILayout.Width(72f))) toggle = e.Material;
                }
                else if(e.Action != Job.Skip)
                {
                    if(GUILayout.Button(ML.T("設為除外"), EditorStyles.miniButton, GUILayout.Width(72f))) toggle = e.Material;
                }
                EditorGUILayout.EndHorizontal();
                if(!string.IsNullOrEmpty(e.Note))
                {
                    EditorGUI.indentLevel++;
                    EditorGUILayout.LabelField(e.Note, EditorStyles.wordWrappedMiniLabel);
                    EditorGUI.indentLevel--;
                }
            }
            // After the loop: the plan is rebuilt when the list changes.
            if(toggle != null)
            {
                if(excluded.Contains(toggle)) excluded.Remove(toggle); else excluded.Add(toggle);
                ExcludedChanged();
            }
        }

        //------------------------------------------------------------------------------------------
        // Excluded materials

        private void LoadExcluded()
        {
            if(excludedLoaded) return;
            excludedLoaded = true;
            string stored = EditorUserSettings.GetConfigValue(ConfigExcluded);
            if(string.IsNullOrEmpty(stored)) return;
            foreach(string entry in stored.Split(';'))
            {
                if(entry.Length == 0) continue;
                // "guid:localId": the local id tells the materials inside one file apart (materials embedded in a model).
                string[] parts = entry.Split(':');
                string path = AssetDatabase.GUIDToAssetPath(parts[0]);
                if(string.IsNullOrEmpty(path)) continue;
                long wantedId = 0;
                bool hasId = parts.Length > 1 && long.TryParse(parts[1], out wantedId);
                foreach(UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    Material m = o as Material;
                    if(m == null) continue;
                    string g;
                    long id;
                    if(hasId && !(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out g, out id) && id == wantedId)) continue;
                    if(!excluded.Contains(m)) excluded.Add(m);
                    break;
                }
            }
        }

        // The exclude list belongs to one avatar. A different avatar in the field starts with an empty list;
        // the same avatar (also after the window was closed) keeps it.
        private void CheckExcludedOwner()
        {
            if(avatar == null || avatar == excludedOwnerChecked) return;
            excludedOwnerChecked = avatar;
            // "<global id>|<instance id>". An object that is not saved in a scene yet has no global id (target 0):
            // it is recognized by its instance id, which lasts for this editor session.
            GlobalObjectId gid = GlobalObjectId.GetGlobalObjectIdSlow(avatar);
            string real = gid.targetObjectId != 0 ? gid.ToString() : string.Empty;
            string instance = avatar.GetInstanceID().ToString();
            string id = real + "|" + instance;
            string owner = EditorUserSettings.GetConfigValue(ConfigExcludedOwner);
            bool known = !string.IsNullOrEmpty(owner);
            bool same = false;
            if(known)
            {
                int bar = owner.LastIndexOf('|');
                string ownerReal = bar >= 0 ? owner.Substring(0, bar) : owner;
                string ownerInstance = bar >= 0 ? owner.Substring(bar + 1) : string.Empty;
                same = ownerReal.Length > 0 && real.Length > 0 ? ownerReal == real : ownerInstance == instance;
            }
            // A list stored before the owner was recorded is taken over by the first avatar.
            if(known && !same && excluded.Count > 0)
            {
                excluded.Clear();
                excludeMessage = null;
                EditorUserSettings.SetConfigValue(ConfigExcluded, string.Empty);
            }
            if(owner == id) return;
            EditorUserSettings.SetConfigValue(ConfigExcludedOwner, id);
        }

        private void ExcludedChanged()
        {
            excluded.RemoveAll(m => m == null);
            StringBuilder sb = new StringBuilder();
            foreach(Material m in excluded)
            {
                // Only material assets can be remembered; a material that lives in the scene stays for this window.
                string guid;
                long localId;
                if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out guid, out localId)) continue;
                if(sb.Length > 0) sb.Append(';');
                sb.Append(guid).Append(':').Append(localId);
            }
            EditorUserSettings.SetConfigValue(ConfigExcluded, sb.ToString());
            planDirty = true;
            resultMessage = null;
            Repaint();
        }

        /// <summary>Every material in the dropped / selected objects: a material itself, the materials of a renderer,
        /// or of all renderers under a GameObject (a whole parent, inactive children included).</summary>
        private static void CollectMaterials(UnityEngine.Object[] objects, List<Material> into)
        {
            if(objects == null) return;
            foreach(UnityEngine.Object o in objects)
            {
                if(o == null) continue;
                Material material = o as Material;
                if(material != null) { if(!into.Contains(material)) into.Add(material); continue; }
                Renderer[] renderers = null;
                GameObject go = o as GameObject;
                Component component = o as Component;
                if(go != null) renderers = go.GetComponentsInChildren<Renderer>(true);
                else if(component != null) renderers = component.GetComponentsInChildren<Renderer>(true);
                if(renderers == null) continue;
                foreach(Renderer r in renderers)
                    foreach(Material m in r.sharedMaterials)
                        if(m != null && !into.Contains(m)) into.Add(m);
            }
        }

        private void AddExcluded(UnityEngine.Object[] objects)
        {
            List<Material> found = new List<Material>();
            CollectMaterials(objects, found);
            int added = 0;
            foreach(Material m in found)
            {
                if(excluded.Contains(m)) continue;
                excluded.Add(m);
                added++;
            }
            excludeMessage = found.Count == 0 ? ML.T("找不到材質。請拖入材質，或底下有 Renderer 的物件。")
                : ML.F("找到 {0} 個材質，新加入 {1} 個。", found.Count, added);
            if(added > 0) ExcludedChanged();
        }

        private void DrawExcluded()
        {
            LoadExcluded();
            excluded.RemoveAll(m => m == null);
            showExcluded = MacaronGUI.InsetFoldout(showExcluded, ML.F("除外的材質（{0}）", excluded.Count));
            if(!showExcluded) return;

            // Drop area: materials, or objects (a whole parent) whose materials are collected.
            Rect drop = GUILayoutUtility.GetRect(0f, 36f, GUILayout.ExpandWidth(true));
            GUIStyle box = new GUIStyle(EditorStyles.helpBox) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            GUI.Box(drop, new GUIContent(
                ML.T("把材質拖到這裡，或直接拖入物件（可以是整個母級）：底下用到的材質會全部加入"),
                ML.T("除外的材質不會被轉換，也不會被重置或改動，維持現在的樣子。換成另一個角色時清單會清空。")), box);
            Event ev = Event.current;
            if((ev.type == EventType.DragUpdated || ev.type == EventType.DragPerform) && drop.Contains(ev.mousePosition))
            {
                List<Material> probe = new List<Material>();
                CollectMaterials(DragAndDrop.objectReferences, probe);
                DragAndDrop.visualMode = probe.Count > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                if(ev.type == EventType.DragPerform && probe.Count > 0)
                {
                    DragAndDrop.AcceptDrag();
                    AddExcluded(DragAndDrop.objectReferences);
                }
                ev.Use();
            }

            EditorGUILayout.BeginHorizontal();
            using(new EditorGUI.DisabledScope(Selection.objects == null || Selection.objects.Length == 0))
            {
                if(GUILayout.Button(ML.T("加入目前選取的物件"), EditorStyles.miniButton)) AddExcluded(Selection.objects);
            }
            using(new EditorGUI.DisabledScope(excluded.Count == 0))
            {
                if(GUILayout.Button(ML.T("全部取消"), EditorStyles.miniButton, GUILayout.Width(80f)))
                {
                    excluded.Clear();
                    excludeMessage = null;
                    ExcludedChanged();
                }
            }
            EditorGUILayout.EndHorizontal();
            if(!string.IsNullOrEmpty(excludeMessage)) EditorGUILayout.LabelField(excludeMessage, EditorStyles.wordWrappedMiniLabel);

            HashSet<Material> used = new HashSet<Material>();
            foreach(Entry e in plan) used.Add(e.Material);
            Material remove = null;
            foreach(Material m in excluded)
            {
                EditorGUILayout.BeginHorizontal();
                using(new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField(m, typeof(Material), false);
                }
                if(!used.Contains(m)) EditorGUILayout.LabelField(ML.T("這個角色沒有使用"), EditorStyles.miniLabel, GUILayout.Width(110f));
                if(GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f))) remove = m;
                EditorGUILayout.EndHorizontal();
            }
            if(remove != null)
            {
                excluded.Remove(remove);
                ExcludedChanged();
            }
        }

        //------------------------------------------------------------------------------------------
        // Plan

        private void BuildPlan()
        {
            planDirty = false;
            LoadExcluded();
            CheckExcludedOwner();
            plan.Clear();
            legacyRootObjects.Clear();
            restoreMap.Clear();
            restoreMissing = 0;
            if(avatar == null) return;

            legacyRootObjects = MacaronContainer.FindLegacyRootObjects(avatar);
            foreach(Entry e in CollectAvatarEntries(avatar, excluded))
            {
                plan.Add(e);
                Material m = e.Material;
                // Restore covers every material the tools put on the avatar: the converted ones, and the World
                // Shadow receiver copies of materials that were never converted (FakeShadow, Overlay, FurOnly...).
                if(!MacaronCore.IsMacaronShader(m.shader) && !MacaronWorldShadowReceivers.IsReceiverCopy(m)) continue;
                // Excluded = left exactly as it is: not swapped back by Restore either.
                if(excluded.Contains(m)) continue;
                Material source;
                if(!sourceCache.TryGetValue(m, out source)) sourceCache[m] = source = FindOriginal(m);
                if(source != null) restoreMap[m] = source;
                else restoreMissing++;
            }
        }

        private static Entry Classify(Material m, Renderer r)
        {
            Entry e = new Entry { Material = m, Renderer = r, Action = Job.Skip };
            string shaderName = m.shader ? m.shader.name : string.Empty;

            if(MacaronCore.IsMacaronShader(m.shader))
            {
                e.Action = Job.Reset;
                return e;
            }

            string mapped;
            if(LilToonToMacaron.TryGetValue(shaderName, out mapped))
            {
                if(Shader.Find(mapped) == null)
                {
                    e.Note = ML.F("找不到轉換目標：{0}（.lilcontainer 可能被刪除）", mapped);
                    return e;
                }
                e.Action = Job.Convert;
                e.Target = mapped;
                return e;
            }

            e.Note = NameHas(shaderName, "liltoon")
                ? ML.F("沒有對應版本的 lilToon 著色器（[Optional] 系列或其他客製著色器）：{0}", shaderName)
                : ML.F("不支援的著色器：{0}", shaderName);
            return e;
        }

        // Case-insensitive substring test without allocating a lower-case copy of the name.
        private static bool NameHas(string name, string part)
        {
            return name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        //------------------------------------------------------------------------------------------
        // Run

        private void Run()
        {
            BuildPlan();
            if(avatar == null) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Avatar Convert");
            int undoGroup = Undo.GetCurrentGroup();

            bool depthSourceAdded = EnsureDepthSource();
            int tier = Mathf.Clamp(EditorPrefs.GetInt(PrefTier, MacaronCore.TierStandard), 0, MacaronCore.TierMax);

            Dictionary<Material, Material> result = new Dictionary<Material, Material>(plan.Count);
            string folder = MacaronCore.ConvertedMaterialsDir + "/" + MacaronCore.SafeFileName(avatar.name);
            string generatedFolder = MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(avatar.name);
            MacaronCore.EnsureFolder(folder);
            int converted = 0, reset = 0, skipped = 0, failed = 0, left = 0;
            List<Material> leftAlone = new List<Material>();
            StringBuilder log = new StringBuilder();

            // Reset changes the lilMCR material in place. A material another avatar also uses (open scenes, unloaded
            // Prefabs/Scenes, animations, Material Variants that inherit from it) gets a copy for this avatar instead,
            // so the other avatar keeps its settings. Avatar-exclusive materials keep their GUID.
            HashSet<string> sharedResetPaths = SharedResetMaterials(avatar, plan);
            var isolatedSources = new List<KeyValuePair<Material, Material>>();

            foreach(Entry e in plan)
            {
                Material output = null;
                switch(e.Action)
                {
                    case Job.Convert:
                        // One material that cannot be copied (a broken asset) must not stop the whole avatar:
                        // it keeps its original material and the rest is converted.
                        try { output = ConvertLilToon(e.Material, Shader.Find(e.Target), folder); }
                        catch(Exception ex) { output = null; Debug.LogException(ex, e.Material); }
                        if(output == null)
                        {
                            failed++;
                            log.AppendLine(ML.F("失敗  {0} : 無法複製這個材質（材質資產可能已損壞，例如找不到父材質的 Material Variant），保持原樣。", e.Material.name));
                            break;
                        }
                        converted++;
                        log.AppendLine(ML.F("轉換  {0} : {1} → {2}", e.Material.name, e.Material.shader.name, e.Target));
                        break;
                    case Job.Reset:
                    {
                        Material target = e.Material;
                        bool shared = sharedResetPaths.Contains(AssetDatabase.GetAssetPath(e.Material));
                        if(shared)
                        {
                            try { target = IsolateForReset(e.Material, folder); }
                            catch(Exception ex) { target = null; Debug.LogException(ex, e.Material); }
                            if(target == null)
                            {
                                failed++;
                                log.AppendLine(ML.F("失敗  {0} : 其他角色也在使用這個材質，但無法為這個角色建立副本，保持原樣。", e.Material.name));
                                break;
                            }
                            MacaronCore.MarkAssetExclusiveForAvatar(AssetDatabase.GetAssetPath(target), avatar);
                            isolatedSources.Add(new KeyValuePair<Material, Material>(target, e.Material));
                        }
                        else
                        {
                            Undo.RecordObject(target, "lilMCR Reset");
                        }
                        // Values only: the mask textures stay (as the quality tiers leave them), so running the
                        // Converter again after adding clothes does not throw away the Mask Generator's work.
                        MacaronCore.ResetToDefaults(target, false);
                        if(MacaronCore.SyncCapturePass(target)) EditorUtility.SetDirty(target);
                        if(MacaronCore.SyncShaderKeywords(target)) EditorUtility.SetDirty(target);
                        output = target;
                        reset++;
                        log.AppendLine(shared
                            ? ML.F("重置  {0} : 其他角色也在使用，已為這個角色建立副本（原材質未變更）", e.Material.name)
                            : ML.F("重置  {0}", e.Material.name));
                        break;
                    }
                    case Job.Exclude:
                        left++;
                        leftAlone.Add(e.Material);
                        log.AppendLine(ML.F("除外  {0} : 未變更", e.Material.name));
                        break;
                    default:
                        skipped++;
                        log.AppendLine(ML.F("略過  {0} : {1}", e.Material.name, e.Note));
                        break;
                }
                if(output == null) continue;

                MacaronCore.ApplyTier(output, tier);
                ApplyConversionPolicy(output);
                MacaronCore.ApplyDirection(output, space, direction);
                MacaronCore.SetConvertedDirection(output, space, direction);
                MacaronCore.WriteAvatarBasis(output, e.Renderer, avatar.transform);
                MacaronCore.SyncShaderKeywords(output);
                EditorUtility.SetDirty(output);
                result[e.Material] = output;
            }

            // Swap the converted materials in on every renderer that uses one of the sources.
            SwapAvatarMaterials(avatar, result);

            // Outfit toggles, FaceEmo expressions, and other material swaps in the avatar's clips follow converted/reset materials.
            foreach(Entry e in RemapConvertedClipMaterials(avatar, plan, result, isolatedSources, log))
            {
                if(e.Action == Job.Convert) converted--; else reset--;
                skipped++;
            }

            WarnSharedAxis(avatar, result, log);
            // Per-avatar part of the tier: Uzumore per-avatar values (Reach / Layer Offset) and lilMCR PCSS light
            // resolution (when that add-on and its light exist).
            string uzumoreMessage;
            MacaronCore.ApplyTierToAvatar(avatar, tier, leftAlone, out uzumoreMessage);

            // Light Adjuster: after the new materials are assigned (it targets renderers with lilMCR materials).
            string adjusterMessage = null;
            if(MacaronLightAdjuster.Available && EditorPrefs.GetBool(PrefAddAdjuster, true))
            {
                MacaronLightAdjuster.Result ar = MacaronLightAdjuster.Generate(avatar, generatedFolder);
                adjusterMessage = MacaronLightAdjuster.ResultMessage(ar);
                log.AppendLine(adjusterMessage);
            }
            else
            {
                MacaronLightAdjuster.SyncShadowDirectionDefaults(avatar, true);
            }

            if(!string.IsNullOrEmpty(uzumoreMessage)) log.AppendLine(uzumoreMessage);

            Undo.CollapseUndoOperations(undoGroup);
            AssetDatabase.SaveAssets();
            RecordSources(plan, result, isolatedSources);
            sourceCache.Clear();
            MacaronPrereqCache.Invalidate();

            Debug.Log("[lilMCR] " + avatar.name + "\n" + log);
            resultType = failed > 0 ? MessageType.Warning : MessageType.Info;
            resultMessage = ML.F("完成！轉換 {0}、重置 {1}、略過 {2}。", converted, reset, skipped) +
                            (left > 0 ? "\n" + ML.F("除外的 {0} 個材質沒有變更。", left) : string.Empty) +
                            (failed > 0 ? "\n" + ML.F("有 {0} 個材質無法複製，已保持原樣（材質資產可能已損壞，例如找不到父材質的 Material Variant）。", failed) : string.Empty) +
                            (depthSourceAdded ? "\n" + ML.T("已把 lilMCR_DepthSource（產生深度貼圖用的光源）加到角色底下。") : string.Empty) +
                            (adjusterMessage != null ? "\n" + adjusterMessage : string.Empty) +
                            (string.IsNullOrEmpty(uzumoreMessage) ? string.Empty : "\n" + uzumoreMessage) +
                            "\n" + ML.T("詳細內容已輸出到 Console。");
            planDirty = true;
        }

        /// <summary>Adds or updates only the Light Adjuster. Materials and the Depth Source are left as they are.</summary>
        private void RunMenuOnly()
        {
            if(avatar == null || EditorUtility.IsPersistent(avatar) || !MacaronLightAdjuster.Available) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Update Light Adjuster Menu");
            int undoGroup = Undo.GetCurrentGroup();

            MacaronLightAdjuster.Result r = MacaronLightAdjuster.Generate(avatar);
            bool applied = r == MacaronLightAdjuster.Result.Added || r == MacaronLightAdjuster.Result.Updated;
            if(applied)
            {
                MacaronLightAdjuster.SyncShadowDirectionDefaults(avatar, true);
                MacaronLightAdjuster.SyncManagedLights(avatar);
            }

            Undo.CollapseUndoOperations(undoGroup);

            resultType = applied ? MessageType.Info : MessageType.Warning;
            resultMessage = MacaronLightAdjuster.ResultMessage(r);
            Repaint();
        }

        private void RunPcssOnly()
        {
            BuildPlan();
            if(avatar == null) return;
            bool autoPcss = IsPcssInstalled() && EditorPrefs.GetBool(PrefAutoPcss, true);
            bool addAdjuster = MacaronLightAdjuster.Available && EditorPrefs.GetBool(PrefAddAdjuster, true);
            PcssOnlyConvertResult r = ConvertAvatarForPcssOnly(avatar, excluded, autoPcss, addAdjuster);
            sourceCache.Clear();
            resultType = r.Failed > 0 ? MessageType.Warning : MessageType.Info;
            resultMessage = r.Message;
            planDirty = true;
        }

        /// <summary>
        /// Reusable PCSS-Only conversion API shared by Avatar Converter and lilMCR PCSS Setup:
        /// converts lilToon materials (and resets lilMCR materials) using all 41 shader mappings, Variant unlinking,
        /// RenderQueue preservation, MacaronSource: metadata, and WriteAvatarBasis, while setting _MCR_Active = 1,
        /// disabling all depth features (Occ/Shadow/DepthRim/Uzu/Skin = 0 -> _MCR_NO_DEPTH_FX), skipping DepthSource
        /// and Uzumore setup, and optionally invoking lilMCR PCSS Setup.
        /// </summary>
        public static PcssOnlyConvertResult ConvertAvatarForPcssOnly(GameObject targetAvatar, bool alsoSetupPcss = false)
        {
            return ConvertAvatarForPcssOnly(targetAvatar, null, alsoSetupPcss, false);
        }

        public static PcssOnlyConvertResult ConvertAvatarForPcssOnly(GameObject targetAvatar, ICollection<Material> exclude, bool alsoSetupPcss, bool addLightAdjuster)
        {
            var summary = new PcssOnlyConvertResult();
            if(targetAvatar == null || EditorUtility.IsPersistent(targetAvatar)) return summary;

            List<Entry> entries = CollectAvatarEntries(targetAvatar, exclude);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR PCSS-Only Convert");
            int undoGroup = Undo.GetCurrentGroup();

            Dictionary<Material, Material> result = new Dictionary<Material, Material>(entries.Count);
            string folder = MacaronCore.ConvertedMaterialsDir + "/" + MacaronCore.SafeFileName(targetAvatar.name);
            string generatedFolder = MacaronCore.GeneratedDir + "/" + MacaronCore.SafeFileName(targetAvatar.name);
            MacaronCore.EnsureFolder(folder);
            StringBuilder log = new StringBuilder();

            HashSet<string> sharedResetPaths = SharedResetMaterials(targetAvatar, entries);
            var isolatedSources = new List<KeyValuePair<Material, Material>>();

            foreach(Entry e in entries)
            {
                Material output = null;
                switch(e.Action)
                {
                    case Job.Convert:
                        try { output = ConvertLilToon(e.Material, Shader.Find(e.Target), folder); }
                        catch(Exception ex) { output = null; Debug.LogException(ex, e.Material); }
                        if(output == null)
                        {
                            summary.Failed++;
                            log.AppendLine(ML.F("失敗  {0} : 無法複製這個材質（材質資產可能已損壞，例如找不到父材質的 Material Variant），保持原樣。", e.Material.name));
                            break;
                        }
                        summary.Converted++;
                        MacaronCore.MarkAssetExclusiveForAvatar(AssetDatabase.GetAssetPath(output), targetAvatar);
                        log.AppendLine(ML.F("轉換  {0} : {1} → {2}", e.Material.name, e.Material.shader.name, e.Target));
                        break;
                    case Job.Reset:
                    {
                        Material target = e.Material;
                        bool shared = sharedResetPaths.Contains(AssetDatabase.GetAssetPath(e.Material));
                        if(shared)
                        {
                            try { target = IsolateForReset(e.Material, folder); }
                            catch(Exception ex) { target = null; Debug.LogException(ex, e.Material); }
                            if(target == null)
                            {
                                summary.Failed++;
                                log.AppendLine(ML.F("失敗  {0} : 其他角色也在使用這個材質，但無法為這個角色建立副本，保持原樣。", e.Material.name));
                                break;
                            }
                            MacaronCore.MarkAssetExclusiveForAvatar(AssetDatabase.GetAssetPath(target), targetAvatar);
                            isolatedSources.Add(new KeyValuePair<Material, Material>(target, e.Material));
                        }
                        else
                        {
                            Undo.RecordObject(target, "lilMCR PCSS-Only Reset");
                        }
                        MacaronCore.ResetToDefaults(target, false);
                        output = target;
                        summary.Reset++;
                        log.AppendLine(shared
                            ? ML.F("重置  {0} : 其他角色也在使用，已為這個角色建立副本（原材質未變更）", e.Material.name)
                            : ML.F("重置  {0}", e.Material.name));
                        break;
                    }
                    case Job.Exclude:
                        summary.LeftAlone++;
                        log.AppendLine(ML.F("除外  {0} : 未變更", e.Material.name));
                        break;
                    default:
                        summary.Skipped++;
                        log.AppendLine(ML.F("略過  {0} : {1}", e.Material.name, e.Note));
                        break;
                }
                if(output == null) continue;

                ApplyConversionPolicy(output);
                ApplyPcssOnlyPolicy(output);
                MacaronCore.WriteAvatarBasis(output, e.Renderer, targetAvatar.transform);
                MacaronCore.SyncCapturePass(output);
                MacaronCore.SyncShaderKeywords(output);
                EditorUtility.SetDirty(output);
                result[e.Material] = output;
            }

            SwapAvatarMaterials(targetAvatar, result);

            foreach(Entry e in RemapConvertedClipMaterials(targetAvatar, entries, result, isolatedSources, log))
            {
                if(e.Action == Job.Convert) summary.Converted--; else summary.Reset--;
                summary.Skipped++;
            }

            // Excluded or skipped materials, animated swaps and World Shadow can still need this lamp.
            if(!MacaronDepthSource.NeedsDepthSource(targetAvatar))
            {
                MacaronDepthSource.Remove(targetAvatar);
            }

            WarnSharedAxis(targetAvatar, result, log);

            string adjusterMessage = null;
            if(addLightAdjuster && MacaronLightAdjuster.Available)
            {
                MacaronLightAdjuster.Result ar = MacaronLightAdjuster.Generate(targetAvatar, generatedFolder);
                adjusterMessage = MacaronLightAdjuster.ResultMessage(ar);
                log.AppendLine(adjusterMessage);
            }
            else
            {
                MacaronLightAdjuster.SyncManagedLights(targetAvatar);
            }

            if(alsoSetupPcss && TryApplyPcss(targetAvatar, result.Values, result.Count == entries.Count))
            {
                summary.PcssApplied = true;
            }

            Undo.CollapseUndoOperations(undoGroup);
            AssetDatabase.SaveAssets();
            RecordSources(entries, result, isolatedSources);
            MacaronPrereqCache.Invalidate();

            Debug.Log("[lilMCR] " + targetAvatar.name + " (PCSS-Only)\n" + log);
            summary.Message = ML.F("僅 PCSS 轉換完成！轉換 {0}、重置 {1}、略過 {2}（未建立深度光源，已啟用零深度變體）。", summary.Converted, summary.Reset, summary.Skipped)
                + (summary.LeftAlone > 0 ? "\n" + ML.F("除外的 {0} 個材質沒有變更。", summary.LeftAlone) : string.Empty)
                + (summary.Failed > 0 ? "\n" + ML.F("有 {0} 個材質無法複製，已保持原樣（材質資產可能已損壞，例如找不到父材質的 Material Variant）。", summary.Failed) : string.Empty)
                + (summary.PcssApplied ? "\n" + ML.T("已自動套用 lilMCR PCSS。") : string.Empty)
                + (adjusterMessage != null ? "\n" + adjusterMessage : string.Empty)
                + "\n" + ML.T("詳細內容已輸出到 Console。");
            return summary;
        }

        private static void ApplyPcssOnlyPolicy(Material material)
        {
            if(material == null) return;
            if(material.HasProperty("_MCR_Active")) material.SetFloat("_MCR_Active", 1f);
            if(material.HasProperty("_MCR_OccEnable")) material.SetFloat("_MCR_OccEnable", 0f);
            if(material.HasProperty("_MCR_ShadowEnable")) material.SetFloat("_MCR_ShadowEnable", 0f);
            if(material.HasProperty("_MCR_DepthRimEnable")) material.SetFloat("_MCR_DepthRimEnable", 0f);
            if(material.HasProperty("_MCR_UzuEnable")) material.SetFloat("_MCR_UzuEnable", 0f);
            if(material.HasProperty("_MCR_SkinEnable")) material.SetFloat("_MCR_SkinEnable", 0f);
        }

        private static void SwapAvatarMaterials(GameObject targetAvatar, Dictionary<Material, Material> result)
        {
            foreach(Renderer r in targetAvatar.GetComponentsInChildren<Renderer>(true))
            {
                Material[] current = r.sharedMaterials;
                Material[] swapped = current.Select(x => x != null && result.ContainsKey(x) ? result[x] : x).ToArray();
                if(current.SequenceEqual(swapped)) continue;
                Undo.RecordObject(r, "lilMCR Assign Materials");
                r.sharedMaterials = swapped;
                EditorUtility.SetDirty(r);
                if(PrefabUtility.IsPartOfPrefabInstance(r)) PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }
        }

        // lilMCR materials the Reset step would change that are also referenced outside the avatar.
        private static HashSet<string> SharedResetMaterials(GameObject owner, List<Entry> entries)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach(Entry e in entries)
            {
                if(e.Action != Job.Reset || e.Material == null) continue;
                string p = AssetDatabase.GetAssetPath(e.Material);
                if(!string.IsNullOrEmpty(p)) paths.Add(p);
            }
            if(paths.Count == 0) return paths;
            return MacaronCore.FindExternallyReferencedAssets(owner, paths);
        }

        // An ordinary (not variant) copy of a shared lilMCR material in the avatar's converted folder, with every value
        // the original shows (inherited ones included) and its render queue. Null when it cannot be copied.
        private static Material IsolateForReset(Material source, string folder)
        {
            if(source == null || source.shader == null) return null;
            bool keepQueue = source.renderQueue != source.shader.renderQueue;
            int queue = source.renderQueue;
            Material copy = Duplicate(source, source.shader);
            if(copy == null) return null;
            copy.name = source.name.Replace(" (Instance)", string.Empty).TrimEnd();
            copy.renderQueue = keepQueue ? queue : -1;
            return Save(copy, folder);
        }

        // The copy's Restore source: the original's own recorded source when it has one (so Restore still returns to the
        // lilToon material), otherwise the shared original itself (FindOriginal follows it further when it can).
        private static void RecordIsolatedSource(Material copy, Material original)
        {
            string originalPath = AssetDatabase.GetAssetPath(original);
            AssetImporter srcImporter = string.IsNullOrEmpty(originalPath) ? null : AssetImporter.GetAtPath(originalPath);
            string data = srcImporter != null ? srcImporter.userData : null;
            if(string.IsNullOrEmpty(data) || !data.StartsWith(SourceTag, StringComparison.Ordinal))
            {
                string guid;
                long localId;
                if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(original, out guid, out localId)) return;
                data = SourceTag + guid + ":" + localId;
            }
            WriteSourceData(copy, data);
        }

        // Used for both new conversions and re-converting/resetting existing lilMCR materials.
        private static void ApplyConversionPolicy(Material material)
        {
            if(material.HasProperty("_LightMinLimit")) material.SetFloat("_LightMinLimit", 0.06f);
            if(material.HasProperty("_LightMaxLimit")) material.SetFloat("_LightMaxLimit", 1.0f);
            if(material.shader != null && material.shader.name.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if(material.HasProperty("_MCR_OccEnable")) material.SetFloat("_MCR_OccEnable", 0.0f);
                if(material.HasProperty("_MCR_ShadowEnable")) material.SetFloat("_MCR_ShadowEnable", 0.0f);
            }
        }

        private static Material ConvertLilToon(Material source, Shader target, string folder)
        {
            Material copy = CopyOnShader(source, target);
            return copy != null ? Save(copy, folder) : null;
        }

        /// <summary>The lilMCR shader for a lilToon material, null when there is none.</summary>
        public static Shader ShaderForLilToon(Material source)
        {
            string mapped;
            return source != null && source.shader != null && LilToonToMacaron.TryGetValue(source.shader.name, out mapped) ? Shader.Find(mapped) : null;
        }

        /// <summary>Build time: a lilToon material on the lilMCR shader with every lilMCR effect off, so that it looks the
        /// same and one effect can be added. Not saved. Null when the material has no lilMCR version.</summary>
        public static Material PlainCopy(Material source)
        {
            Shader target = ShaderForLilToon(source);
            Material copy = target != null ? CopyOnShader(source, target) : null;
            if(copy == null) return null;
            ApplyPcssOnlyPolicy(copy);
            MacaronCore.SyncShaderKeywordsForBuild(copy, false, false);
            return copy;
        }

        private static Material CopyOnShader(Material source, Shader target)
        {
            // Assigning a shader resets the render queue to that shader's default: remember a custom one first.
            bool keepQueue = source.shader == null || source.renderQueue != source.shader.renderQueue;
            int queue = source.renderQueue;

            Material copy = Duplicate(source, target);
            if(copy == null) return null;
            copy.name = ConvertedName(source.name);
            copy.renderQueue = keepQueue ? queue : -1;
            // The source may have used Macaron before and still store _MCR_ values: start from the defaults.
            MacaronCore.ResetToDefaults(copy, true);
            // A converted material has no world shadow capture until World Shadow is created: clear a capture key
            // copied from the source and turn the capture pass off.
            if(copy.HasProperty("_MCR_WorldCapture")) copy.SetVector("_MCR_WorldCapture", Vector4.zero);
            MacaronCore.SyncCapturePass(copy);
            MacaronCore.SyncShaderKeywords(copy);
            return copy;
        }

        // A copy of the source on the target shader, as an ordinary material, or null when the source cannot be copied.
        //   Material Variants need care (Unity 2022):
        //   - a copy of a variant is a variant too, and Unity refuses to change the shader of a variant ("Trying to
        //     set shader on a Material Variant"): the copy would be saved with its lilToon shader. The copy is cut
        //     loose from its parent first; it keeps every value, inherited ones included.
        //   - a variant whose parent material is gone (deleted, or never imported) cannot be copied at all:
        //     "new Material(source)" logs "has a missing parent" and returns a dead object. What such a material
        //     still holds (its own overrides) is copied into a new material instead.
        private static Material Duplicate(Material source, Shader target)
        {
            if(source == null || target == null) return null;
            Material copy = null;
            bool orphan = source.isVariant && source.parent == null;
            if(!orphan)
            {
                try { copy = new Material(source); }
                catch(Exception) { copy = null; }
                if(copy != null && copy.isVariant) copy.parent = null;
                if(copy != null && copy.isVariant)
                {
                    UnityEngine.Object.DestroyImmediate(copy);
                    copy = null;
                }
                if(copy != null) copy.shader = target;
            }
            if(copy == null)
            {
                try
                {
                    copy = new Material(target);
                    copy.CopyPropertiesFromMaterial(source);
                    if(copy.isVariant) copy.parent = null;
                }
                catch(Exception) { copy = null; }
            }
            if(copy != null && copy.shader != target)
            {
                UnityEngine.Object.DestroyImmediate(copy);
                copy = null;
            }
            return copy;
        }

        // CreateAsset turns the object itself into the asset, so the same instance is returned (no reload).
        // A name already taken in the folder gets Unity's " 1", " 2"... numbering.
        private static Material Save(Material m, string folder)
        {
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + MacaronCore.SafeFileName(m.name) + ".mat"));
            return m;
        }

        // Output name = the source name with every Unity " (Instance)" tag and any earlier Macaron suffix removed,
        // plus one Macaron suffix. Converting a converted material therefore never stacks "_MCR_MCR".
        private static string ConvertedName(string name)
        {
            string core = name.Replace(" (Instance)", string.Empty).TrimEnd();
            string suffix = MacaronCore.ConvertedSuffix;
            while(core.Length > suffix.Length && core.EndsWith(suffix, StringComparison.Ordinal)) core = core.Substring(0, core.Length - suffix.Length);
            return core + suffix;
        }

        //------------------------------------------------------------------------------------------
        // Restore

        // All .meta files of one conversion, imported together at the end.
        private static void RecordSources(List<Entry> entries, Dictionary<Material, Material> result, List<KeyValuePair<Material, Material>> isolatedSources)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach(Entry e in entries)
                {
                    Material output;
                    if(e.Action == Job.Convert && result.TryGetValue(e.Material, out output)) RecordSource(output, e.Material);
                }
                foreach(KeyValuePair<Material, Material> kv in isolatedSources) RecordIsolatedSource(kv.Key, kv.Value);
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        // Remembers which material a converted one was made from. Written to the converted material's .meta after the
        // asset is saved, so the material itself is not reimported while it is still being edited.
        private static void RecordSource(Material converted, Material source)
        {
            string guid;
            long localId;
            if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out guid, out localId)) return;   // not an asset
            WriteSourceData(converted, SourceTag + guid + ":" + localId);
        }

        private static void WriteSourceData(Material converted, string data)
        {
            string path = AssetDatabase.GetAssetPath(converted);
            AssetImporter importer = string.IsNullOrEmpty(path) ? null : AssetImporter.GetAtPath(path);
            if(importer == null || importer.userData == data) return;
            importer.userData = data;
            // Called after AssetDatabase.SaveAssets(), when the material is no longer edited. A reimport writes the .meta
            // and keeps the asset database in step with the file (writing only the .meta can leave an older timestamp
            // in the database, and Unity then logs "Import Error Code:(4)" whenever the material is drawn).
            AssetDatabase.SaveAssetIfDirty(converted);
            importer.SaveAndReimport();
        }

        // The material a converted one was made from, or null. Materials converted before the source was recorded are
        // matched by name (the converted name minus the Macaron suffix), only when exactly one non-Macaron material
        // outside the converted folder has that name.
        // FindSource, followed through a receiver copy of a converted material down to the material the avatar had
        // before the tools touched it.
        private static Material FindOriginal(Material m)
        {
            Material source = FindSource(m);
            for(int i = 0; i < 4 && source != null; i++)
            {
                if(!MacaronCore.IsMacaronShader(source.shader) && !MacaronWorldShadowReceivers.IsReceiverCopy(source)) break;
                Material next = FindSource(source);
                if(next == null || next == source) break;
                source = next;
            }
            return source;
        }

        /// <summary>The material that a converted, isolated or World Shadow receiver copy was made from, or null.</summary>
        public static Material FindSource(Material converted)
        {
            string path = AssetDatabase.GetAssetPath(converted);
            if(string.IsNullOrEmpty(path)) return null;

            AssetImporter importer = AssetImporter.GetAtPath(path);
            string data = importer != null ? importer.userData : null;
            if(!string.IsNullOrEmpty(data) && data.StartsWith(SourceTag, StringComparison.Ordinal))
            {
                string[] parts = data.Substring(SourceTag.Length).Split(':');
                string sourcePath = AssetDatabase.GUIDToAssetPath(parts[0]);
                long wantedId = 0;
                bool hasId = parts.Length > 1 && long.TryParse(parts[1], out wantedId);
                if(!string.IsNullOrEmpty(sourcePath))
                {
                    foreach(UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(sourcePath))
                    {
                        Material m = o as Material;
                        if(m == null || m == converted) continue;
                        string g;
                        long id;
                        if(!hasId || (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out g, out id) && id == wantedId)) return m;
                    }
                }
                return null;   // recorded source was deleted
            }

            string suffix = MacaronCore.ConvertedSuffix;
            if(!MacaronCore.IsConvertedMaterialsPath(path)) return null;
            if(!converted.name.EndsWith(suffix, StringComparison.Ordinal)) return null;
            string core = converted.name.Substring(0, converted.name.Length - suffix.Length);
            if(core.Length == 0) return null;

            Material found = null;
            foreach(string guid in AssetDatabase.FindAssets(core + " t:Material"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if(MacaronCore.IsConvertedMaterialsPath(p)) continue;
                Material m = AssetDatabase.LoadAssetAtPath<Material>(p);
                if(m == null || m.name != core || MacaronCore.IsMacaronShader(m.shader)) continue;
                if(found != null && found != m) return null;   // more than one candidate: do not guess
                found = m;
            }
            return found;
        }

        private void Restore()
        {
            BuildPlan();
            if(avatar == null || restoreMap.Count == 0) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR Restore Materials");
            int undoGroup = Undo.GetCurrentGroup();

            int restored = restoreMap.Count;
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                Material[] current = r.sharedMaterials;
                Material[] swapped = current.Select(x => x != null && restoreMap.ContainsKey(x) ? restoreMap[x] : x).ToArray();
                if(current.SequenceEqual(swapped)) continue;
                Undo.RecordObject(r, "lilMCR Restore Materials");
                r.sharedMaterials = swapped;
                EditorUtility.SetDirty(r);
                if(PrefabUtility.IsPartOfPrefabInstance(r)) PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }

            StringBuilder message = new StringBuilder(ML.F("已換回 {0} 個原本的材質。", restored));
            if(restoreMap.Count > 0)
            {
                foreach(string kept in MacaronCore.RemapAvatarClipMaterials(avatar, restoreMap, "lilMCR Restore Materials"))
                    message.Append('\n').Append(ML.F("注意  {0} : 這個動畫也被其他角色使用（或是唯讀），仍會切換回轉換後的材質。", kept));
            }
            int prefabProtected = 0;
            if(EditorPrefs.GetBool(PrefRestoreCleanup, true))
            {
                // World Shadow first: the restored materials are not excluded from its projection.
                Transform worldShadow = MacaronContainer.FindWorldShadow(avatar);
                if(worldShadow != null)
                {
                    if(MacaronContainer.CanRestructure(worldShadow.gameObject))
                    {
                        Undo.DestroyObjectImmediate(worldShadow.gameObject);
                        message.Append("\n").Append(ML.T("已移除世界落影。"));
                    }
                    else prefabProtected++;
                }
                Transform depth = MacaronContainer.FindDepthSource(avatar);
                if(depth != null && MacaronContainer.FindWorldShadow(avatar) == null)
                {
                    if(MacaronContainer.CanRestructure(depth.gameObject))
                    {
                        Undo.DestroyObjectImmediate(depth.gameObject);
                        message.Append("\n").Append(ML.T("已移除 lilMCR_DepthSource。"));
                    }
                    else prefabProtected++;
                }
                Transform adjuster = MacaronContainer.FindLightAdjuster(avatar);
                if(adjuster != null)
                {
                    if(MacaronContainer.CanRestructure(adjuster.gameObject))
                    {
                        Undo.DestroyObjectImmediate(adjuster.gameObject);
                        message.Append("\n").Append(ML.T("已移除光照調節器。"));
                    }
                    else prefabProtected++;
                }
                Transform pcssLight = MacaronContainer.FindPcssRig(avatar);
                if(pcssLight != null)
                {
                    if(MacaronContainer.CanRestructure(pcssLight.gameObject))
                    {
                        Undo.DestroyObjectImmediate(pcssLight.gameObject);
                        message.Append("\n").Append(ML.T("已移除 lilMCR_PCSS_Light。"));
                    }
                    else prefabProtected++;
                }
                MacaronLightAdjuster.CleanupRootMenuIfEmpty(avatar);
                if(prefabProtected > 0)
                {
                    message.Append("\n").Append(ML.F("有 {0} 個模組屬於 Prefab 內部結構無法直接移除（如需移除請在 Prefab 模式操作）。", prefabProtected));
                }
            }

            Undo.CollapseUndoOperations(undoGroup);
            MacaronPrereqCache.Invalidate();
            resultType = prefabProtected > 0 ? MessageType.Warning : MessageType.Info;
            resultMessage = message.ToString();
            planDirty = true;
        }

        // One material used by renderers with different object spaces (e.g. body + a hat on the head bone)
        // can only store one avatar axis. Report it so the user can split the material if needed.
        private static void WarnSharedAxis(GameObject targetAvatar, Dictionary<Material, Material> result, StringBuilder log)
        {
            Dictionary<Material, Transform> first = new Dictionary<Material, Transform>();
            HashSet<Material> warned = new HashSet<Material>();
            foreach(Renderer r in MacaronCore.AvatarRenderers(targetAvatar))
            {
                Transform os = MacaronCore.ObjectSpaceTransform(r);
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || !result.ContainsValue(m)) continue;
                    Transform prev;
                    if(!first.TryGetValue(m, out prev)) { first[m] = os; continue; }
                    if(prev == os || warned.Contains(m)) continue;
                    if(Quaternion.Angle(prev.rotation, os.rotation) > 1f)
                    {
                        warned.Add(m);
                        log.AppendLine(ML.F("注意  {0} 被多個不同骨骼空間的 Renderer 共用（{1} / {2}），「跟隨角色」方向以 {1} 為準。", m.name, prev.name, os.name));
                    }
                }
            }
        }

        //------------------------------------------------------------------------------------------
        // Depth source

        // Occlusion and Contact Shadow read the camera depth texture, which Unity only renders while a directional light
        // with shadows is active. The converter adds one under the avatar root that lights nothing visible: black,
        // almost zero intensity, per-vertex ("Not Important", no extra pixel-light pass) and limited to the VRChat
        // layers StereoLeft / MirrorReflection. An existing MCR_DepthSource keeps its object but gets these light settings.
        // Returns true when a new object was created.
        private bool EnsureDepthSource() { return MacaronDepthSource.Ensure(avatar); }

        private static List<Entry> CollectAvatarEntries(GameObject targetAvatar, IEnumerable<Material> excludeList)
        {
            var entries = new List<Entry>();
            if(targetAvatar == null) return entries;
            HashSet<Material> excludeSet = excludeList != null ? new HashSet<Material>(excludeList) : null;
            var seen = new HashSet<Material>();
            foreach(Renderer r in MacaronCore.AvatarRenderers(targetAvatar))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    Material unwrapped = MacaronCore.UnwrapPreviewMaterial(m);
                    if(unwrapped == null || !seen.Add(unwrapped)) continue;
                    bool isExcl = excludeSet != null && excludeSet.Contains(unwrapped);
                    entries.Add(isExcl ? new Entry { Material = unwrapped, Renderer = r, Action = Job.Exclude } : Classify(unwrapped, r));
                }
            }
            foreach(MacaronCore.ScopedAnimationClip scoped in MacaronCore.CollectAvatarScopedAnimationClips(targetAvatar))
            {
                AnimationClip clip = scoped.Clip;
                Transform pathRoot = scoped.PathRoot;
                if(clip == null || pathRoot == null) continue;
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    if(!typeof(Renderer).IsAssignableFrom(b.type) ||
                        !b.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    Transform t = string.IsNullOrEmpty(b.path) ? pathRoot : pathRoot.Find(b.path);
                    Renderer r = t != null ? t.GetComponent(b.type) as Renderer : null;
                    if(r == null || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                    foreach(ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(clip, b))
                    {
                        Material m = k.value as Material;
                        if(m == null || !seen.Add(m)) continue;
                        bool isExcl = excludeSet != null && excludeSet.Contains(m);
                        entries.Add(isExcl ? new Entry { Material = m, Renderer = r, Action = Job.Exclude } : Classify(m, r));
                    }
                }
            }
            foreach(KeyValuePair<Material, Renderer> kv in MacaronCore.CollectSwitchedMaterials(targetAvatar))
            {
                if(!seen.Add(kv.Key)) continue;
                bool isExcl = excludeSet != null && excludeSet.Contains(kv.Key);
                entries.Add(isExcl ? new Entry { Material = kv.Key, Renderer = kv.Value, Action = Job.Exclude } : Classify(kv.Key, kv.Value));
            }
            return entries;
        }

        // Returns the entries that keep their original because only clips that could not be changed use them. Their
        // copies are deleted and taken out of result and isolatedSources.
        private static List<Entry> RemapConvertedClipMaterials(
            GameObject targetAvatar,
            List<Entry> entries,
            Dictionary<Material, Material> result,
            List<KeyValuePair<Material, Material>> isolatedSources,
            StringBuilder log)
        {
            var clipRemap = new Dictionary<Material, Material>();
            if(result != null)
            {
                foreach(KeyValuePair<Material, Material> kv in result)
                {
                    if(kv.Key != null && kv.Value != null && kv.Value != kv.Key)
                        clipRemap[kv.Key] = kv.Value;
                }
            }
            if(isolatedSources != null)
            {
                foreach(KeyValuePair<Material, Material> kv in isolatedSources)
                {
                    if(kv.Key != null && kv.Value != null && kv.Value != kv.Key)
                        clipRemap[kv.Value] = kv.Key;
                }
            }
            var dropped = new List<Entry>();
            if(clipRemap.Count == 0) return dropped;
            List<string> keptClips = MacaronCore.RemapAvatarClipMaterials(targetAvatar, clipRemap, "lilMCR Assign Materials");
            foreach(string kept in keptClips)
            {
                if(log != null)
                    log.AppendLine(ML.F("注意  {0} : 這個動畫也被其他角色使用（或是唯讀），仍會切換回共用的原材質。", kept));
            }
            if(keptClips.Count == 0) return dropped;

            HashSet<Material> unused = MacaronCore.DeleteUnusedCopies(targetAvatar, clipRemap.Values);
            foreach(Entry e in entries)
            {
                Material copy;
                if(result.TryGetValue(e.Material, out copy) && unused.Contains(copy) && result.Remove(e.Material)) dropped.Add(e);
            }
            isolatedSources.RemoveAll(kv => unused.Contains(kv.Key));
            return dropped;
        }
    }

    /// <summary>
    /// Shared non-destructive AnimationClip cloning and AnimatorController/BlendTree/OverrideController
    /// rebinding helper for NDMF build passes. Persistent disk assets are never mutated.
    /// </summary>
    public static class MacaronBuildClipUtility
    {
        public sealed class BuildClipSession
        {
            private readonly GameObject avatar;
            private readonly Func<UnityEngine.Object, bool> isTemporary;
            private readonly Action<UnityEngine.Object> saveAsset;
            private readonly Dictionary<AnimationClip, AnimationClip> globalClipMap = new Dictionary<AnimationClip, AnimationClip>();
            private readonly Dictionary<AnimationClip, AnimationClip> rootClipMap = new Dictionary<AnimationClip, AnimationClip>();
            private readonly Dictionary<(AnimationClip, Transform), AnimationClip> scopedClipMap = new Dictionary<(AnimationClip, Transform), AnimationClip>();

            public BuildClipSession(
                GameObject avatar,
                Func<UnityEngine.Object, bool> isTemporary,
                Action<UnityEngine.Object> saveAsset)
            {
                this.avatar = avatar;
                this.isTemporary = isTemporary ?? (o => o == null || !EditorUtility.IsPersistent(o));
                this.saveAsset = saveAsset;
            }

            public AnimationClip GetWritableClip(AnimationClip clip)
            {
                if(clip == null) return null;
                AnimationClip existing;
                if(globalClipMap.TryGetValue(clip, out existing)) return existing;
                AnimationClip clone = UnityEngine.Object.Instantiate(clip);
                clone.name = clip.name;
                if(saveAsset != null) saveAsset(clone);
                if(avatar != null) MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, clip, clone);
                globalClipMap[clip] = clone;
                return clone;
            }

            public AnimationClip GetWritableClip(AnimationClip clip, Transform pathRoot)
            {
                if(clip == null) return null;
                bool isScoped = pathRoot != null && (avatar == null || pathRoot != avatar.transform);
                AnimationClip existing;
                if(!isScoped)
                {
                    if(rootClipMap.TryGetValue(clip, out existing)) return existing;
                    // Always clone so sibling pathRoots sharing a temporary clip never observe mutated curves.
                    AnimationClip clone = UnityEngine.Object.Instantiate(clip);
                    clone.name = clip.name;
                    if(saveAsset != null) saveAsset(clone);
                    if(avatar != null) MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, clip, clone);
                    rootClipMap[clip] = clone;
                    return clone;
                }
                else
                {
                    var key = (clip, pathRoot);
                    if(scopedClipMap.TryGetValue(key, out existing)) return existing;
                    AnimationClip clone = UnityEngine.Object.Instantiate(clip);
                    clone.name = clip.name;
                    if(saveAsset != null) saveAsset(clone);
                    if(avatar != null) MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, clip, clone);
                    scopedClipMap[key] = clone;
                    return clone;
                }
            }

            public void CommitRebindings()
            {
                if(avatar == null) return;
                // Scoped rebindings MUST run before rootClipMap/globalClipMap so child Animator / MA MergeAnimator
                // controllers receive their own pathRoot-specific clone, rootClipMap only rebinds root-scoped
                // Animators / MergeAnimators without touching unselected child Animators, and globalClipMap
                // preserves avatar-wide rebinding for legacy 1-arg callers.
                if(scopedClipMap.Count > 0)
                    RebindScopedAvatarClips(avatar, scopedClipMap, isTemporary, saveAsset);
                if(rootClipMap.Count > 0)
                    RebindAvatarClips(avatar, rootClipMap, isTemporary, saveAsset, rootScopeOnly: true);
                if(globalClipMap.Count > 0)
                    RebindAvatarClips(avatar, globalClipMap, isTemporary, saveAsset, rootScopeOnly: false);
            }
        }

        public static void RebindScopedAvatarClips(
            GameObject avatar,
            Dictionary<(AnimationClip, Transform), AnimationClip> scopedClipMap,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset)
        {
            if(avatar == null || scopedClipMap == null || scopedClipMap.Count == 0) return;
            if(isTemporary == null) isTemporary = o => o == null || !EditorUtility.IsPersistent(o);

            var byRoot = new Dictionary<Transform, Dictionary<AnimationClip, AnimationClip>>();
            foreach(var kv in scopedClipMap)
            {
                if(kv.Key.Item1 == null || kv.Key.Item2 == null || kv.Value == null) continue;
                if(!byRoot.TryGetValue(kv.Key.Item2, out var localMap))
                {
                    localMap = new Dictionary<AnimationClip, AnimationClip>();
                    byRoot[kv.Key.Item2] = localMap;
                }
                localMap[kv.Key.Item1] = kv.Value;
            }
            if(byRoot.Count == 0) return;

            foreach(Animator anim in avatar.GetComponentsInChildren<Animator>(true))
            {
                if(anim == null || anim.runtimeAnimatorController == null) continue;
                if(!byRoot.TryGetValue(anim.transform, out var localMap)) continue;
                var cMap = new Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>();
                var btMap = new Dictionary<BlendTree, BlendTree>();
                RuntimeAnimatorController rebound = RebindController(avatar, anim.runtimeAnimatorController, localMap, cMap, btMap, isTemporary, saveAsset);
                if(rebound != null && rebound != anim.runtimeAnimatorController)
                    anim.runtimeAnimatorController = rebound;
            }

            Type mergeType = MacaronLightAdjuster.MAType("ModularAvatarMergeAnimator");
            if(mergeType != null)
            {
                const BindingFlags mFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                FieldInfo fAnim = mergeType.GetField("animator", mFlags);
                PropertyInfo pAnim = fAnim == null ? mergeType.GetProperty("animator", mFlags) : null;
                foreach(Component merge in avatar.GetComponentsInChildren(mergeType, true))
                {
                    if(merge == null) continue;
                    Transform pr = MacaronCore.ResolveMergeAnimatorPathRoot(merge, avatar.transform);
                    if(pr == null || !byRoot.TryGetValue(pr, out var localMap)) continue;
                    var ctrl = (fAnim != null ? fAnim.GetValue(merge) : pAnim != null ? pAnim.GetValue(merge, null) : null) as RuntimeAnimatorController;
                    if(ctrl == null) continue;
                    var cMap = new Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>();
                    var btMap = new Dictionary<BlendTree, BlendTree>();
                    RuntimeAnimatorController rebound = RebindController(avatar, ctrl, localMap, cMap, btMap, isTemporary, saveAsset);
                    if(rebound != null && rebound != ctrl)
                    {
                        if(fAnim != null) fAnim.SetValue(merge, rebound);
                        else if(pAnim != null) pAnim.SetValue(merge, rebound, null);
                    }
                }
            }

            foreach(Component merge in MacaronCore.MergeMotions(avatar))
            {
                Transform pr = MacaronCore.ResolveMergeAnimatorPathRoot(merge, avatar.transform);
                if(pr != null && byRoot.TryGetValue(pr, out var localMap)) RebindMergeMotion(merge, localMap, saveAsset);
            }
        }

        private static void RebindMergeMotion(Component merge, Dictionary<AnimationClip, AnimationClip> clipMap, Action<UnityEngine.Object> saveAsset)
        {
            Motion motion = MacaronCore.ReadMergeMotion(merge);
            Motion rebound = RebindOneMotion(motion, clipMap, saveAsset);
            if(rebound != null && rebound != motion) MacaronCore.WriteMergeMotion(merge, rebound);
        }

        /// <summary>A motion with the clips of clipMap swapped in. A BlendTree that holds one of them is always copied:
        /// components with other path roots may share it.</summary>
        public static Motion RebindOneMotion(Motion motion, Dictionary<AnimationClip, AnimationClip> clipMap, Action<UnityEngine.Object> saveAsset)
        {
            var tree = motion as BlendTree;
            if(tree != null && !BlendTreeContainsClip(tree, clipMap, new HashSet<BlendTree>())) return motion;
            return ReplaceMotionClips(motion, clipMap, new Dictionary<BlendTree, BlendTree>(), _ => true, saveAsset, true);
        }

        public static bool TryParseMaterialSlotIndex(string propertyName, out int slotIndex)
        {
            const string prefix = "m_Materials.Array.data[";
            slotIndex = -1;
            if(string.IsNullOrEmpty(propertyName) ||
                !propertyName.StartsWith(prefix, StringComparison.Ordinal) ||
                !propertyName.EndsWith("]", StringComparison.Ordinal))
                return false;
            string num = propertyName.Substring(prefix.Length, propertyName.Length - prefix.Length - 1);
            return int.TryParse(num, out slotIndex) && slotIndex >= 0;
        }

        public static void RebindAvatarClips(
            GameObject avatar,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset,
            bool rootScopeOnly = false)
        {
            if(avatar == null || clipMap == null || clipMap.Count == 0) return;
            if(isTemporary == null) isTemporary = o => o == null || !EditorUtility.IsPersistent(o);

            var controllerMap = new Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>();
            var blendTreeMap = new Dictionary<BlendTree, BlendTree>();

            foreach(Animator anim in avatar.GetComponentsInChildren<Animator>(true))
            {
                if(anim == null || anim.runtimeAnimatorController == null) continue;
                if(rootScopeOnly && anim.transform != avatar.transform) continue;
                RuntimeAnimatorController rebound = RebindController(avatar, anim.runtimeAnimatorController, clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
                if(rebound != null && rebound != anim.runtimeAnimatorController)
                    anim.runtimeAnimatorController = rebound;
            }

#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
            foreach(VRCAvatarDescriptor desc in avatar.GetComponentsInChildren<VRCAvatarDescriptor>(true))
            {
                if(desc == null) continue;
                RebindVrcLayers(avatar, desc.baseAnimationLayers, clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
                RebindVrcLayers(avatar, desc.specialAnimationLayers, clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
            }
#else
            foreach(Component comp in avatar.GetComponentsInChildren<Component>(true))
            {
                if(comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                RebindVrcLayersReflect(avatar, comp, "baseAnimationLayers", clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
                RebindVrcLayersReflect(avatar, comp, "specialAnimationLayers", clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
            }
#endif
            Type mergeType = MacaronLightAdjuster.MAType("ModularAvatarMergeAnimator");
            if(mergeType != null)
            {
                const BindingFlags mFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                FieldInfo fAnim = mergeType.GetField("animator", mFlags);
                PropertyInfo pAnim = fAnim == null ? mergeType.GetProperty("animator", mFlags) : null;
                foreach(Component merge in avatar.GetComponentsInChildren(mergeType, true))
                {
                    if(merge == null) continue;
                    if(rootScopeOnly && MacaronCore.ResolveMergeAnimatorPathRoot(merge, avatar.transform) != avatar.transform) continue;
                    var ctrl = (fAnim != null ? fAnim.GetValue(merge) : pAnim != null ? pAnim.GetValue(merge, null) : null) as RuntimeAnimatorController;
                    if(ctrl == null) continue;
                    RuntimeAnimatorController rebound = RebindController(avatar, ctrl, clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
                    if(rebound != null && rebound != ctrl)
                    {
                        if(fAnim != null) fAnim.SetValue(merge, rebound);
                        else if(pAnim != null) pAnim.SetValue(merge, rebound, null);
                    }
                }
            }

            foreach(Component merge in MacaronCore.MergeMotions(avatar))
            {
                if(rootScopeOnly && MacaronCore.ResolveMergeAnimatorPathRoot(merge, avatar.transform) != avatar.transform) continue;
                RebindMergeMotion(merge, clipMap, saveAsset);
            }
        }

#if VRC_SDK_VRCSDK3 || LILMCR_VRCSDK_AVATARS
        private static void RebindVrcLayers(
            GameObject avatar,
            VRCAvatarDescriptor.CustomAnimLayer[] layers,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Dictionary<RuntimeAnimatorController, RuntimeAnimatorController> controllerMap,
            Dictionary<BlendTree, BlendTree> blendTreeMap,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset)
        {
            if(layers == null) return;
            for(int i = 0; i < layers.Length; i++)
            {
                if(layers[i].isDefault || layers[i].animatorController == null) continue;
                RuntimeAnimatorController rebound = RebindController(avatar, layers[i].animatorController, clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
                if(rebound != null && rebound != layers[i].animatorController)
                    layers[i].animatorController = rebound;
            }
        }
#else
        private static void RebindVrcLayersReflect(
            GameObject avatar,
            Component desc,
            string fieldName,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Dictionary<RuntimeAnimatorController, RuntimeAnimatorController> controllerMap,
            Dictionary<BlendTree, BlendTree> blendTreeMap,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo f = desc.GetType().GetField(fieldName, flags);
            Array layers = f != null ? f.GetValue(desc) as Array : null;
            if(layers == null) return;
            Type elemType = layers.GetType().GetElementType();
            FieldInfo isDefField = elemType != null ? elemType.GetField("isDefault", flags) : null;
            FieldInfo ctrlField = elemType != null ? elemType.GetField("animatorController", flags) : null;
            if(ctrlField == null) return;
            for(int i = 0; i < layers.Length; i++)
            {
                object elem = layers.GetValue(i);
                if(elem == null) continue;
                if(isDefField != null && (bool)isDefField.GetValue(elem)) continue;
                var ctrl = ctrlField.GetValue(elem) as RuntimeAnimatorController;
                if(ctrl == null) continue;
                RuntimeAnimatorController rebound = RebindController(avatar, ctrl, clipMap, controllerMap, blendTreeMap, isTemporary, saveAsset);
                if(rebound != null && rebound != ctrl)
                {
                    ctrlField.SetValue(elem, rebound);
                    layers.SetValue(elem, i);
                }
            }
        }
#endif

        /// <summary>Clones a persistent AnimatorController cleanly into temporary build assets without mutating disk assets.</summary>
        public static AnimatorController CloneControllerStandalone(AnimatorController src, GameObject avatar, Action<UnityEngine.Object> saveAsset)
        {
            if(src == null) return null;
            AnimatorController cloned = CloneControllerForBuild(src, new Dictionary<AnimationClip, AnimationClip>(), new Dictionary<BlendTree, BlendTree>(), saveAsset);
            if(avatar != null && cloned != null) MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, src, cloned);
            return cloned;
        }

        /// <summary>One controller with the clips of clipMap swapped in (a persistent controller is cloned for the build).</summary>
        public static RuntimeAnimatorController RebindOneController(
            RuntimeAnimatorController rc,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset,
            GameObject avatar = null)
        {
            if(rc == null || clipMap == null || clipMap.Count == 0) return rc;
            if(isTemporary == null) isTemporary = o => o == null || !EditorUtility.IsPersistent(o);
            return RebindController(avatar, rc, clipMap, new Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>(),
                new Dictionary<BlendTree, BlendTree>(), isTemporary, saveAsset);
        }

        private static RuntimeAnimatorController RebindController(
            GameObject avatar,
            RuntimeAnimatorController rc,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Dictionary<RuntimeAnimatorController, RuntimeAnimatorController> controllerMap,
            Dictionary<BlendTree, BlendTree> blendTreeMap,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset)
        {
            if(rc == null) return null;
            RuntimeAnimatorController cached;
            if(controllerMap.TryGetValue(rc, out cached)) return cached;

            var aoc = rc as AnimatorOverrideController;
            if(aoc != null)
            {
                var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>(aoc.overridesCount);
                aoc.GetOverrides(overrides);
                bool needsChange = false;
                for(int i = 0; i < overrides.Count; i++)
                {
                    AnimationClip key = overrides[i].Key;
                    AnimationClip val = overrides[i].Value;
                    if((val != null && clipMap.ContainsKey(val)) ||
                        (val == null && key != null && clipMap.ContainsKey(key)))
                    {
                        needsChange = true;
                        break;
                    }
                }
                if(!needsChange)
                {
                    controllerMap[rc] = rc;
                    return rc;
                }
                // Always clone so sibling pathRoots sharing a temporary override controller never mutate each other.
                AnimatorOverrideController dst = CloneOverrideController(aoc, avatar, saveAsset);
                for(int i = 0; i < overrides.Count; i++)
                {
                    AnimationClip key = overrides[i].Key;
                    AnimationClip val = overrides[i].Value;
                    AnimationClip rep;
                    if(val != null && clipMap.TryGetValue(val, out rep))
                        overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, rep);
                    else if(val == null && key != null && clipMap.TryGetValue(key, out rep))
                        overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, rep);
                }
                dst.ApplyOverrides(overrides);
                controllerMap[rc] = dst;
                return dst;
            }

            var ac = rc as AnimatorController;
            if(ac == null)
            {
                controllerMap[rc] = rc;
                return rc;
            }

            bool anyHit = false;
            foreach(AnimationClip c in MacaronCore.CollectControllerClips(ac))
            {
                if(c != null && clipMap.ContainsKey(c)) { anyHit = true; break; }
            }
            if(!anyHit)
            {
                controllerMap[rc] = rc;
                return rc;
            }

            // Always clone so sibling pathRoots sharing a temporary AnimatorController never mutate each other.
            AnimatorController cloned = CloneControllerForBuild(ac, clipMap, blendTreeMap, saveAsset);
            if(avatar != null && cloned != null) MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, ac, cloned);
            controllerMap[rc] = cloned;
            return cloned;
        }

        private static AnimatorOverrideController CloneOverrideController(AnimatorOverrideController src, GameObject avatar, Action<UnityEngine.Object> saveAsset)
        {
            var dst = UnityEngine.Object.Instantiate(src);
            dst.name = src.name;
            if(saveAsset != null) saveAsset(dst);
            if(avatar != null) MacaronBuildMaterialMap.RegisterObjectReplacement(avatar, src, dst);
            return dst;
        }

        private static void CollectStates(AnimatorStateMachine sm, List<AnimatorState> states, HashSet<AnimatorStateMachine> visited)
        {
            if(sm == null || !visited.Add(sm)) return;
            foreach(ChildAnimatorState cs in sm.states)
            {
                if(cs.state != null) states.Add(cs.state);
            }
            foreach(ChildAnimatorStateMachine sub in sm.stateMachines)
                CollectStates(sub.stateMachine, states, visited);
        }

        private static bool BlendTreeContainsClip(BlendTree bt, Dictionary<AnimationClip, AnimationClip> clipMap, HashSet<BlendTree> visited)
        {
            if(bt == null || !visited.Add(bt)) return false;
            foreach(ChildMotion cm in bt.children)
            {
                var clip = cm.motion as AnimationClip;
                if(clip != null && clipMap.ContainsKey(clip)) return true;
                var childBt = cm.motion as BlendTree;
                if(childBt != null && BlendTreeContainsClip(childBt, clipMap, visited)) return true;
            }
            return false;
        }

        private static Motion ReplaceMotionClips(
            Motion motion,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Dictionary<BlendTree, BlendTree> blendTreeMap,
            Func<UnityEngine.Object, bool> isTemporary,
            Action<UnityEngine.Object> saveAsset,
            bool forceCloneBlendTree)
        {
            if(motion == null) return null;
            var clip = motion as AnimationClip;
            if(clip != null)
            {
                AnimationClip rep;
                return clipMap.TryGetValue(clip, out rep) ? rep : clip;
            }
            var bt = motion as BlendTree;
            if(bt == null) return motion;

            BlendTree cachedBt;
            if(blendTreeMap.TryGetValue(bt, out cachedBt)) return cachedBt;

            bool needsReplace = BlendTreeContainsClip(bt, clipMap, new HashSet<BlendTree>());
            if(!forceCloneBlendTree && !needsReplace)
            {
                blendTreeMap[bt] = bt;
                return bt;
            }

            bool mustClone = forceCloneBlendTree || (!isTemporary(bt) && EditorUtility.IsPersistent(bt));
            BlendTree target = mustClone ? CloneBlendTreeShallow(bt) : bt;
            if(mustClone)
            {
                if(saveAsset != null) saveAsset(target);
            }
            blendTreeMap[bt] = target;

            ChildMotion[] children = target.children;
            bool changed = mustClone;
            for(int i = 0; i < children.Length; i++)
            {
                Motion rep = ReplaceMotionClips(children[i].motion, clipMap, blendTreeMap, isTemporary, saveAsset, forceCloneBlendTree);
                if(rep != children[i].motion)
                {
                    children[i].motion = rep;
                    changed = true;
                }
            }
            if(changed) target.children = children;
            return target;
        }

        // Shallow manual BlendTree copy avoiding Object.Instantiate<BlendTree>, which triggers Unity's native C++
        // Assertion failed on expression: '(metaFlags & kStrongPPtrMask) == 0' on serialized ChildMotion PPtrs.
        private static BlendTree CloneBlendTreeShallow(BlendTree src)
        {
            var dst = new BlendTree
            {
                name = src.name,
                hideFlags = src.hideFlags,
                blendType = src.blendType,
                blendParameter = src.blendParameter,
                blendParameterY = src.blendParameterY,
                useAutomaticThresholds = false
            };
            // The range has to be set before the children: a changed range makes Unity spread the thresholds of the children
            // it finds evenly over it. That broke uneven trees, and collapsed trees that store no range (VRCFury) to 0.
            dst.minThreshold = src.minThreshold;
            dst.maxThreshold = src.maxThreshold;
            ChildMotion[] srcChildren = src.children;
            if(srcChildren != null && srcChildren.Length > 0)
            {
                var dstChildren = new ChildMotion[srcChildren.Length];
                for(int i = 0; i < srcChildren.Length; i++)
                {
                    dstChildren[i] = new ChildMotion
                    {
                        motion = srcChildren[i].motion,
                        threshold = srcChildren[i].threshold,
                        position = srcChildren[i].position,
                        timeScale = srcChildren[i].timeScale,
                        cycleOffset = srcChildren[i].cycleOffset,
                        directBlendParameter = srcChildren[i].directBlendParameter,
                        mirror = srcChildren[i].mirror
                    };
                }
                dst.children = dstChildren;
            }
            dst.useAutomaticThresholds = src.useAutomaticThresholds;
            if(src.blendType == BlendTreeType.Direct)
            {
                using(var srcSo = new SerializedObject(src))
                using(var dstSo = new SerializedObject(dst))
                {
                    SerializedProperty srcNorm = srcSo.FindProperty("m_NormalizedBlendValues");
                    SerializedProperty dstNorm = dstSo.FindProperty("m_NormalizedBlendValues");
                    if(srcNorm != null && dstNorm != null)
                    {
                        dstNorm.boolValue = srcNorm.boolValue;
                        dstSo.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
            }
            return dst;
        }

        private static AnimatorController CloneControllerForBuild(
            AnimatorController src,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Dictionary<BlendTree, BlendTree> blendTreeMap,
            Action<UnityEngine.Object> saveAsset)
        {
            var dst = new AnimatorController { name = src.name };
            if(saveAsset != null) saveAsset(dst);
            dst.parameters = src.parameters;

            AnimatorControllerLayer[] srcLayers = src.layers;
            if(srcLayers == null || srcLayers.Length == 0) return dst;

            var smMap = new Dictionary<AnimatorStateMachine, AnimatorStateMachine>();
            var stateMap = new Dictionary<AnimatorState, AnimatorState>();
            var dstLayers = new AnimatorControllerLayer[srcLayers.Length];

            for(int i = 0; i < srcLayers.Length; i++)
            {
                AnimatorControllerLayer sl = srcLayers[i];
                AnimatorStateMachine clonedSm = sl.stateMachine != null
                    ? CloneStateMachineTree(sl.stateMachine, smMap, stateMap, clipMap, blendTreeMap, saveAsset)
                    : null;
                dstLayers[i] = new AnimatorControllerLayer
                {
                    name = sl.name,
                    stateMachine = clonedSm,
                    avatarMask = sl.avatarMask,
                    blendingMode = sl.blendingMode,
                    defaultWeight = sl.defaultWeight,
                    syncedLayerIndex = sl.syncedLayerIndex,
                    syncedLayerAffectsTiming = sl.syncedLayerAffectsTiming,
                    iKPass = sl.iKPass
                };
            }

            foreach(KeyValuePair<AnimatorStateMachine, AnimatorStateMachine> kv in smMap)
                CloneStateMachineTransitions(kv.Key, kv.Value, smMap, stateMap, saveAsset);

            for(int i = 0; i < srcLayers.Length; i++)
            {
                int syncIdx = srcLayers[i].syncedLayerIndex;
                if(syncIdx < 0 || syncIdx >= srcLayers.Length || srcLayers[syncIdx].stateMachine == null) continue;
                var srcStates = new List<AnimatorState>();
                CollectStates(srcLayers[syncIdx].stateMachine, srcStates, new HashSet<AnimatorStateMachine>());
                foreach(AnimatorState ss in srcStates)
                {
                    AnimatorState ds;
                    if(!stateMap.TryGetValue(ss, out ds)) continue;
                    Motion ovr = srcLayers[i].GetOverrideMotion(ss);
                    if(ovr != null)
                        dstLayers[i].SetOverrideMotion(ds, ReplaceMotionClips(ovr, clipMap, blendTreeMap, _ => true, saveAsset, true));
                    StateMachineBehaviour[] behs = srcLayers[i].GetOverrideBehaviours(ss);
                    if(behs != null && behs.Length > 0)
                        dstLayers[i].SetOverrideBehaviours(ds, CloneBehaviours(behs, saveAsset));
                }
            }

            dst.layers = dstLayers;
            return dst;
        }

        private static AnimatorStateMachine CloneStateMachineTree(
            AnimatorStateMachine srcSm,
            Dictionary<AnimatorStateMachine, AnimatorStateMachine> smMap,
            Dictionary<AnimatorState, AnimatorState> stateMap,
            Dictionary<AnimationClip, AnimationClip> clipMap,
            Dictionary<BlendTree, BlendTree> blendTreeMap,
            Action<UnityEngine.Object> saveAsset)
        {
            AnimatorStateMachine existing;
            if(smMap.TryGetValue(srcSm, out existing)) return existing;

            var dstSm = new AnimatorStateMachine
            {
                name = srcSm.name,
                anyStatePosition = srcSm.anyStatePosition,
                entryPosition = srcSm.entryPosition,
                exitPosition = srcSm.exitPosition,
                parentStateMachinePosition = srcSm.parentStateMachinePosition
            };
            if(saveAsset != null) saveAsset(dstSm);
            smMap[srcSm] = dstSm;

            dstSm.behaviours = CloneBehaviours(srcSm.behaviours, saveAsset);

            ChildAnimatorState[] srcStates = srcSm.states;
            for(int i = 0; i < srcStates.Length; i++)
            {
                AnimatorState ss = srcStates[i].state;
                if(ss == null) continue;
                AnimatorState ds = dstSm.AddState(ss.name, srcStates[i].position);
                if(saveAsset != null) saveAsset(ds);
                stateMap[ss] = ds;

                ds.tag = ss.tag;
                ds.speed = ss.speed;
                ds.cycleOffset = ss.cycleOffset;
                ds.iKOnFeet = ss.iKOnFeet;
                ds.mirror = ss.mirror;
                ds.writeDefaultValues = ss.writeDefaultValues;
                ds.speedParameter = ss.speedParameter;
                ds.speedParameterActive = ss.speedParameterActive;
                ds.cycleOffsetParameter = ss.cycleOffsetParameter;
                ds.cycleOffsetParameterActive = ss.cycleOffsetParameterActive;
                ds.mirrorParameter = ss.mirrorParameter;
                ds.mirrorParameterActive = ss.mirrorParameterActive;
                ds.timeParameter = ss.timeParameter;
                ds.timeParameterActive = ss.timeParameterActive;
                ds.motion = ReplaceMotionClips(ss.motion, clipMap, blendTreeMap, _ => true, saveAsset, true);
                ds.behaviours = CloneBehaviours(ss.behaviours, saveAsset);
            }

            ChildAnimatorStateMachine[] subSms = srcSm.stateMachines;
            for(int i = 0; i < subSms.Length; i++)
            {
                AnimatorStateMachine sSub = subSms[i].stateMachine;
                if(sSub == null) continue;
                AnimatorStateMachine dSub = CloneStateMachineTree(sSub, smMap, stateMap, clipMap, blendTreeMap, saveAsset);
                dstSm.AddStateMachine(dSub, subSms[i].position);
            }

            if(srcSm.defaultState != null && stateMap.TryGetValue(srcSm.defaultState, out AnimatorState dDef))
                dstSm.defaultState = dDef;

            return dstSm;
        }

        private static StateMachineBehaviour[] CloneBehaviours(StateMachineBehaviour[] src, Action<UnityEngine.Object> saveAsset)
        {
            if(src == null || src.Length == 0) return Array.Empty<StateMachineBehaviour>();
            var dst = new StateMachineBehaviour[src.Length];
            for(int i = 0; i < src.Length; i++)
            {
                if(src[i] == null) continue;
                dst[i] = UnityEngine.Object.Instantiate(src[i]);
                dst[i].name = src[i].name;
                if(saveAsset != null) saveAsset(dst[i]);
            }
            return dst;
        }

        private static void CloneStateMachineTransitions(
            AnimatorStateMachine srcSm,
            AnimatorStateMachine dstSm,
            Dictionary<AnimatorStateMachine, AnimatorStateMachine> smMap,
            Dictionary<AnimatorState, AnimatorState> stateMap,
            Action<UnityEngine.Object> saveAsset)
        {
            foreach(AnimatorStateTransition st in srcSm.anyStateTransitions)
            {
                if(st == null) continue;
                AnimatorStateTransition dt = null;
                if(st.destinationState != null && stateMap.TryGetValue(st.destinationState, out AnimatorState ds))
                    dt = dstSm.AddAnyStateTransition(ds);
                else if(st.destinationStateMachine != null && smMap.TryGetValue(st.destinationStateMachine, out AnimatorStateMachine dsm))
                    dt = dstSm.AddAnyStateTransition(dsm);
                if(dt != null) CopyStateTransitionProps(st, dt, saveAsset);
            }

            foreach(AnimatorTransition et in srcSm.entryTransitions)
            {
                if(et == null) continue;
                AnimatorTransition dt = null;
                if(et.destinationState != null && stateMap.TryGetValue(et.destinationState, out AnimatorState ds))
                    dt = dstSm.AddEntryTransition(ds);
                else if(et.destinationStateMachine != null && smMap.TryGetValue(et.destinationStateMachine, out AnimatorStateMachine dsm))
                    dt = dstSm.AddEntryTransition(dsm);
                if(dt != null) CopyTransitionBaseProps(et, dt, saveAsset);
            }

            foreach(ChildAnimatorStateMachine sub in srcSm.stateMachines)
            {
                if(sub.stateMachine == null || !smMap.TryGetValue(sub.stateMachine, out AnimatorStateMachine dSub)) continue;
                foreach(AnimatorTransition mt in srcSm.GetStateMachineTransitions(sub.stateMachine))
                {
                    if(mt == null) continue;
                    AnimatorTransition dt = null;
                    if(mt.isExit)
                        dt = dstSm.AddStateMachineExitTransition(dSub);
                    else if(mt.destinationState != null && stateMap.TryGetValue(mt.destinationState, out AnimatorState ds))
                        dt = dstSm.AddStateMachineTransition(dSub, ds);
                    else if(mt.destinationStateMachine != null && smMap.TryGetValue(mt.destinationStateMachine, out AnimatorStateMachine dsm))
                        dt = dstSm.AddStateMachineTransition(dSub, dsm);
                    if(dt != null) CopyTransitionBaseProps(mt, dt, saveAsset);
                }
            }

            foreach(ChildAnimatorState cs in srcSm.states)
            {
                if(cs.state == null || !stateMap.TryGetValue(cs.state, out AnimatorState dState)) continue;
                foreach(AnimatorStateTransition st in cs.state.transitions)
                {
                    if(st == null) continue;
                    AnimatorStateTransition dt = null;
                    if(st.isExit)
                        dt = dState.AddExitTransition();
                    else if(st.destinationState != null && stateMap.TryGetValue(st.destinationState, out AnimatorState ds))
                        dt = dState.AddTransition(ds);
                    else if(st.destinationStateMachine != null && smMap.TryGetValue(st.destinationStateMachine, out AnimatorStateMachine dsm))
                        dt = dState.AddTransition(dsm);
                    if(dt != null) CopyStateTransitionProps(st, dt, saveAsset);
                }
            }
        }

        private static void CopyStateTransitionProps(AnimatorStateTransition src, AnimatorStateTransition dst, Action<UnityEngine.Object> saveAsset)
        {
            dst.hasExitTime = src.hasExitTime;
            dst.exitTime = src.exitTime;
            dst.hasFixedDuration = src.hasFixedDuration;
            dst.duration = src.duration;
            dst.offset = src.offset;
            dst.interruptionSource = src.interruptionSource;
            dst.orderedInterruption = src.orderedInterruption;
            dst.canTransitionToSelf = src.canTransitionToSelf;
            CopyTransitionBaseProps(src, dst, saveAsset);
        }

        private static void CopyTransitionBaseProps(AnimatorTransitionBase src, AnimatorTransitionBase dst, Action<UnityEngine.Object> saveAsset)
        {
            dst.name = src.name;
            dst.mute = src.mute;
            dst.solo = src.solo;
            foreach(AnimatorCondition c in src.conditions)
                dst.AddCondition(c.mode, c.threshold, c.parameter);
            if(saveAsset != null) saveAsset(dst);
        }
    }
}
#endif
