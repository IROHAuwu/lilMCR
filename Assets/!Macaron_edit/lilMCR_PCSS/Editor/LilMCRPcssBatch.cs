#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using liltoon_MCR;

namespace lilMCR.PCSS
{
    /// <summary>
    /// Macaron > lilMCR PCSS > Batch Settings: one place to adjust every lilMCR PCSS material of an avatar,
    /// the shadow color and the light direction. Changes are written at once (Undo).
    /// </summary>
    public class LilMCRPcssBatch : EditorWindow
    {
        private enum Kind { Color, Slider, IntSlider, Type }

        private struct Row
        {
            public string Prop;    // property name without the prefix
            public string Label;   // zh (key of PcssText)
            public string Help;    // zh, may be null
            public Kind Kind;
        }

        private struct Section
        {
            public string Title;
            public Row[] Rows;
        }

        private const string Prefix = "_lilMCRPCSS_";

        private static readonly List<Material> propertyTargets = new List<Material>();
        private static readonly Section[] Sections =
        {
            new Section { Title = "影子", Rows = new[]
            {
                new Row { Prop = "ShadowColor", Label = "影子顏色", Help = "落影處乘上的顏色（亮度與色調）。越暗影子越深。", Kind = Kind.Color },
                new Row { Prop = "AlbedoTint", Label = "沿用底色", Help = "影子帶上材質本身的顏色（色相），不會變成灰色。0 = 只用影子顏色。", Kind = Kind.Slider },
                new Row { Prop = "ShadowSaturation", Label = "影子飽和度", Help = "影子顏色的飽和度。0 = 中性（只變暗，保留原本的顏色），1 = 沿用的顏色本身，越大越鮮豔。", Kind = Kind.Slider },
                new Row { Prop = "Strength", Label = "影子強度", Kind = Kind.Slider },
                new Row { Prop = "PenumbraTint", Label = "半影著色", Help = "影子邊緣（亮面與影子之間的過渡帶）染上半影顏色的程度。0 = 關閉。過渡帶越寬（柔和度越大、離遮擋物越遠）越明顯。", Kind = Kind.Slider },
                new Row { Prop = "PenumbraAlbedo", Label = "半影沿用底色", Help = "半影的顏色來源。1 = 只用材質本身的底色，0 = 只用下面兩個自選顏色，中間 = 兩者混合。", Kind = Kind.Slider },
                new Row { Prop = "PenumbraSaturation", Label = "半影飽和度", Help = "半影顏色的飽和度。0 = 中性（不染色），1 = 顏色本身，越大越鮮豔。只用底色時調高這個值，邊緣的色調才會明顯。", Kind = Kind.Slider },
                new Row { Prop = "PenumbraColor", Label = "半影顏色（亮側）", Help = "影子邊緣靠近亮面那一側的色調。只取色相，不會讓畫面變亮。", Kind = Kind.Color },
                new Row { Prop = "PenumbraColor2", Label = "半影顏色（影側）", Help = "影子邊緣靠近影子那一側的色調。只取色相，不會讓畫面變亮。", Kind = Kind.Color },
                new Row { Prop = "BackShadow", Label = "背光面的影子", Help = "背對專用光源的面也加上影子。1 = 背光面也有影子，0 = 只在受光面顯示落影。", Kind = Kind.Slider },
                new Row { Prop = "Mode", Label = "影子類型", Help = "PCSS：離遮擋物越遠越柔和。PCF：整體同一個柔和度，較省效能。兩種共用同一張陰影貼圖和下面的拉桿。", Kind = Kind.Type },
                new Row { Prop = "LightSize", Label = "柔和度（光源大小）", Help = "越小影子越銳利、越接近遮擋物的形狀；越大離遮擋物越遠的地方越模糊。", Kind = Kind.Slider },
                new Row { Prop = "BlockerRange", Label = "遮擋物搜尋範圍", Kind = Kind.Slider },
                new Row { Prop = "Quality", Label = "品質", Kind = Kind.IntSlider },
                new Row { Prop = "MinBlur", Label = "最小模糊", Help = "貼近遮擋物處的最小模糊（陰影貼圖像素）。0 = 最銳利（邊緣仍會平滑處理）。", Kind = Kind.Slider },
            } },
            new Section { Title = "進階", Rows = new[]
            {
                new Row { Prop = "NormalBias", Label = "法線偏移", Kind = Kind.Slider },
                new Row { Prop = "DepthBias", Label = "深度偏移", Help = "基礎偏移為 0.002 m；此值為額外偏移，0 即使用基礎值。條紋出現時調高，影子分離時調低。", Kind = Kind.Slider },
                new Row { Prop = "ConeEdge", Label = "光錐邊緣柔和度", Kind = Kind.Slider },
            } },
        };

        private GameObject avatar;
        private readonly HashSet<Material> excluded = new HashSet<Material>();
        private List<Material> excludedSaved = new List<Material>();     // survives a script reload like avatar; a HashSet does not
        private bool showMaterials;
        private Vector2 scroll;

        // Light direction (avatar space, as Macaron's direction pad), cached: computing it walks the renderers.
        private bool hasDirection;
        private Vector3 direction = Vector3.forward;
        private bool directionSyncPending;
        private bool dragIsolated;

        [MenuItem("Macaron/lilMCR PCSS/Batch Settings 一括設定", false, 6)]
        public static void Open()
        {
            LilMCRPcssBatch w = GetWindow<LilMCRPcssBatch>();
            w.titleContent = new GUIContent("lilMCR PCSS Batch");
            w.minSize = new Vector2(380f, 460f);
            w.PickSelection();
            w.Show();
        }

        public static void Open(GameObject avatar)
        {
            LilMCRPcssBatch w = GetWindow<LilMCRPcssBatch>();
            w.titleContent = new GUIContent("lilMCR PCSS Batch");
            w.minSize = new Vector2(380f, 460f);
            if(avatar != null) w.SetAvatar(avatar); else w.PickSelection();
            w.Show();
        }

        private void OnEnable()
        {
            UndoHook(true);
            switchedMaterials.Watch(() => { InvalidateBatchCache(); Repaint(); });
            InvalidateBatchCache();
            foreach(Material m in excludedSaved) if(m != null) excluded.Add(m);
        }
        private void OnDisable() { FlushPendingDirectionSync(); UndoHook(false); switchedMaterials.Stop(); }
        private void OnFocus() { InvalidateBatchCache(); }
        private void OnHierarchyChange() { InvalidateBatchCache(); Repaint(); }
        private void OnProjectChange() { switchedMaterials.MarkOutdated(); InvalidateBatchCache(); Repaint(); }

        private List<Material> cachedPcssMaterials;     // the worn ones first
        private readonly MacaronSwitchedMaterials switchedMaterials = new MacaronSwitchedMaterials();
        private List<KeyValuePair<Material, Renderer>> switched = new List<KeyValuePair<Material, Renderer>>();     // PCSS materials no renderer wears
        private Light cachedPcssLight;
        private int cachedLegacyCount;
        private bool batchCacheValid;

        private void InvalidateBatchCache()
        {
            batchCacheValid = false;
            cachedPcssMaterials = null;
            cachedPcssLight = null;
        }

        // Closing the window turns the editor preview off (the light must not reach the Default layer when uploading).
        private void OnDestroy() { FlushPendingDirectionSync(); PreviewOff(avatar); }

        private void FlushPendingDirectionSync()
        {
            LilMCRPcssSetup.EndDirectionDrag();
            if(!directionSyncPending) return;
            directionSyncPending = false;
            if(avatar != null) MacaronLightAdjuster.SyncManagedLights(avatar);
        }

        private static void PreviewOff(GameObject a)
        {
            if(a != null && LilMCRPcssSetup.IsEditorPreview(a)) LilMCRPcssSetup.SetEditorPreview(a, false);
        }
        // Same as Macaron's Batch Settings: drop the field being edited so every row shows the restored value.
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
            LilMCRPcssSetup.SaveCoverageAfterUndo();
            switchedMaterials.MarkOutdated();
            InvalidateBatchCache();
            ReadDirection();
            Repaint();
        }

        private void OnSelectionChange()
        {
            if(avatar == null) { PickSelection(); Repaint(); }
        }

        private void PickSelection()
        {
            GameObject a = LilMCRPcssSetup.SelectedAvatar();
            if(a != null) SetAvatar(a);
        }

        private void SetAvatar(GameObject a)
        {
            if(avatar != null && avatar != a)
            {
                FlushPendingDirectionSync();
                PreviewOff(avatar);
            }
            avatar = a;
            excluded.Clear();
            excludedSaved.Clear();
            InvalidateBatchCache();
            ReadDirection();
        }

        private void ReadDirection()
        {
            Vector3 d = Vector3.forward;
            hasDirection = avatar != null && LilMCRPcssSetup.CurrentDirection(avatar, out d);
            if(hasDirection) direction = d;
        }

        private List<Material> CollectMaterials()
        {
            List<Material> worn = LilMCRPcssSetup.AvatarMaterials(avatar);
            switched = switchedMaterials.Read(avatar, new HashSet<Material>(worn)).FindAll(kv => LilMCRPcssSetup.IsPcss(kv.Key));
            return worn.Where(LilMCRPcssSetup.IsPcss).Concat(switched.Select(kv => kv.Key)).ToList();
        }

        private List<Material> Targets(List<Material> all)
        {
            return all.Where(m => !excluded.Contains(m)).ToList();
        }

        //------------------------------------------------------------------------------------------

        private void OnGUI()
        {
            titleContent.text = PcssText.S("lilMCR PCSS 統一調整");
            MacaronGUI.Banner(PcssText.S("lilMCR PCSS 統一調整"), PcssText.S("一次調整角色所有 lilMCR PCSS 材質的設定，也可以調整影子顏色與光源方向。"));
            PcssText.LanguagePopup();

            scroll = EditorGUILayout.BeginScrollView(scroll);

            // 1. Avatar and materials
            MacaronGUI.Step(1, PcssText.S("選擇角色"));
            List<Material> all = null;
            bool pcssReady = false;
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                GameObject a = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true, GUILayout.Height(20f));
                if(EditorGUI.EndChangeCheck())
                {
                    if(a != null && EditorUtility.IsPersistent(a)) a = null;
                    if(a != null) a = LilMCRPcssSetup.FindAvatarRoot(a.transform).gameObject;
                    SetAvatar(a);
                }
                if(avatar == null)
                {
                    EditorGUILayout.LabelField(PcssText.S("請選擇場景中的角色。"), EditorStyles.wordWrappedMiniLabel);
                }
                else
                {
                    if(!batchCacheValid || cachedPcssMaterials == null)
                    {
                        cachedPcssMaterials = CollectMaterials();
                        cachedPcssLight = LilMCRPcssSetup.FindLight(avatar);
                        cachedLegacyCount = MacaronContainer.FindLegacyRootObjects(avatar).Count;
                        batchCacheValid = true;
                    }
                    all = cachedPcssMaterials;
                    if(all.Count == 0 || cachedPcssLight == null)
                    {
                        EditorGUILayout.HelpBox(PcssText.S("這個角色還沒有套用 lilMCR PCSS。請先在 Setup 按「套用」。"), MessageType.Warning);
                        if(MacaronGUI.BigButton(PcssText.S("開啟 Setup"), 28f)) LilMCRPcssWindow.Open();
                    }
                    else
                    {
                        pcssReady = true;
                        GUILayout.Space(4f);
                        LilMCRPcssSetup.PreviewButton(avatar);
                        int legacyCount = cachedLegacyCount;
                        if(legacyCount > 0)
                        {
                            GUILayout.Space(4f);
                            EditorGUILayout.HelpBox(PcssText.F("偵測到 {0} 個舊版根目錄 lilMCR 物件（可維持現狀正常運作，或一鍵整理進 lilMCR/ 資料夾）。", legacyCount), MessageType.Info);
                            if(GUILayout.Button(PcssText.S("一鍵整理至 lilMCR/ 資料夾"), GUILayout.Height(22f)))
                            {
                                MacaronContainer.MigrateLegacyObjects(avatar, true);
                                InvalidateBatchCache();
                                Repaint();
                            }
                        }
                        DrawMaterials(all);
                    }
                }
            }
            if(!pcssReady)
            {
                EditorGUILayout.EndScrollView();
                return;
            }

            List<Material> targets = Targets(all);

            GUILayout.Space(8f);

            // 2. Light direction
            MacaronGUI.Step(2, PcssText.S("光源方向"));
            DrawDirection();

            GUILayout.Space(8f);

            // 3. lilMCR features that overlap with PCSS
            MacaronGUI.Step(3, PcssText.S("lilMCR 功能"));
            DepthSourceStatus depthStatus = MacaronPrereqCache.GetDepthStatus(avatar);
            bool depthLocked = MacaronPrereqCache.IsDepthLocked(depthStatus);
            bool anyDepthEnabled = MacaronPrereqCache.HasAnyDepthFeatureEnabled(targets);
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                // Always draw warning and 1-click unlock/switch actions OUTSIDE DisabledScope (IMGUI DisabledScope cannot unlock an outer disabled group).
                if(depthLocked)
                {
                    EditorGUILayout.HelpBox(
                        PcssText.S(depthStatus == DepthSourceStatus.Disabled
                            ? "深度光源已停用：AO、接觸陰影與深度輪廓光已鎖定（PCSS 與埋入不受影響）。"
                            : "缺少深度光源（目前為純 PCSS 模式）：AO、接觸陰影與深度輪廓光已鎖定，PCSS 與埋入不受影響。"),
                        MessageType.Warning);
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        string unlockLabel = PcssText.S(depthStatus == DepthSourceStatus.Disabled ? "一鍵重新啟用深度光源並解鎖" : "一鍵安裝深度光源並解鎖");
                        if(GUILayout.Button(unlockLabel, GUILayout.Height(24f)))
                        {
                            MacaronDepthSource.InstallAndSync(avatar);
                            Repaint();
                        }
                        if(anyDepthEnabled)
                        {
                            if(GUILayout.Button(PcssText.S("關閉深度功能（切換為純 PCSS）"), GUILayout.Height(24f)))
                            {
                                MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar, excluded);
                                Repaint();
                            }
                        }
                    }
                    GUILayout.Space(4f);
                }
                else if(depthStatus == DepthSourceStatus.Ready && (anyDepthEnabled || MacaronContainer.FindDepthSource(avatar) != null))
                {
                    if(GUILayout.Button(new GUIContent(
                        PcssText.S("切換為僅 PCSS（移除深度光源）"),
                        PcssText.S("關閉 AO／接觸陰影／深度輪廓光並移除深度光源（有世界落影時保留深度光源），省下深度貼圖成本並維持 1 盞燈。")), GUILayout.Height(24f)))
                    {
                        MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar, excluded);
                        Repaint();
                    }
                    GUILayout.Space(4f);
                }

                using(new EditorGUI.DisabledScope(targets.Count == 0))
                {
                    using(new EditorGUI.DisabledScope(depthLocked))
                    {
                        DrawToggle(targets, MacaronContactShadow, PcssText.S("接觸陰影"), PcssText.S("效能消耗非常高，且和 PCSS 的功能相近，建議關閉。"));
                        DrawToggle(targets, MacaronOcclusion, PcssText.S("全體 AO（環境光遮蔽）"), PcssText.S("可依喜好開或關。"));
                        DrawToggle(targets, MacaronDepthRim, PcssText.S("深度輪廓光"), PcssText.S("利用深度偵測前後景邊界的輪廓光（需要深度光源）。"));
                    }
                    DrawToggle(targets, MacaronUzumore, PcssText.S("埋入（鏡頭穿入）"), PcssText.S("鏡頭穿入網格時將表面推回前方（不需要深度光源）。"));

                    GUILayout.Space(4f);
                    // lilMCR quality tiers: lilMCR and lilMCR PCSS values of these materials and the light's shadow map resolution.
                    EditorGUILayout.LabelField(PcssText.S("一鍵套用品質檔次"), EditorStyles.boldLabel);
                    int tier = MacaronGUI.TierButtons();
                    if(tier >= 0)
                    {
                        ApplyTierGuarded(targets, tier, depthLocked);
                    }
                }
            }
            GUILayout.Space(8f);

            // 4. Shadow / 5. Advanced
            using(new EditorGUI.DisabledScope(targets.Count == 0))
            {
                int step = 4;
                for(int si = 0; si < Sections.Length; si++)
                {
                    Section s = Sections[si];
                    MacaronGUI.Step(step++, PcssText.S(s.Title));
                    DrawSection(s, targets, si == 0);
                    GUILayout.Space(8f);
                }
            }

            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button(PcssText.S("開啟 Setup"))) LilMCRPcssWindow.Open();
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(PcssText.S("全部恢復預設值")) && targets.Count > 0
                && EditorUtility.DisplayDialog("lilMCR PCSS", PcssText.F("把 {0} 個材質的 lilMCR PCSS 設定恢復成預設值？（可用 Ctrl+Z 復原）", targets.Count), "OK", PcssText.S("取消")))
                {
                    ResetAll(targets);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        // lilMCR's own switches (property names only; rows are hidden when lilMCR has no such property).
        private const string MacaronContactShadow = "_MCR_ShadowEnable";
        private const string MacaronOcclusion = "_MCR_OccEnable";
        private const string MacaronDepthRim = "_MCR_DepthRimEnable";
        private const string MacaronUzumore = "_MCR_UzuEnable";

        private void ApplyTierGuarded(List<Material> targets, int tier, bool depthLocked)
        {
            if(!depthLocked)
            {
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("lilMCR PCSS Quality Tier");
                int g = Undo.GetCurrentGroup();
                MacaronCore.ApplyTier(targets, tier);
                MacaronSwitchedMaterials.ApplyTierToAvatar(avatar, tier, excluded, switched, targets);
                Undo.CollapseUndoOperations(g);
                AssetDatabase.SaveAssets();
                return;
            }

            int choice = EditorUtility.DisplayDialogComplex(
                "lilMCR PCSS",
                PcssText.S("此品質檔次會開啟 AO 與接觸陰影等深度功能，但目前角色尚未啟用深度光源。\n要安裝深度光源並套用完整檔次，還是只套用 PCSS 品質與解析度（維持純 PCSS 零深度模式）？"),
                PcssText.S("安裝深度光源並套用"),
                PcssText.S("取消"),
                PcssText.S("僅套用 PCSS 與非深度設定（保持純 PCSS）"));

            if(choice == 1) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("lilMCR PCSS Quality Tier");
            int group = Undo.GetCurrentGroup();
            if(choice == 0)
            {
                MacaronDepthSource.Ensure(avatar);
                MacaronCore.ApplyTier(targets, tier);
                MacaronSwitchedMaterials.ApplyTierToAvatar(avatar, tier, excluded, switched, targets);
                MacaronLightAdjuster.SyncManagedLights(avatar);
                MacaronPrereqCache.Invalidate();
            }
            else if(choice == 2)
            {
                Undo.RecordObjects(targets.ToArray(), "lilMCR PCSS Quality Tier");
                foreach(Material m in targets)
                {
                    if(m == null) continue;
                    MacaronCore.ApplyTierValues(m, tier, Prefix);
                    MacaronCore.SyncShaderKeywords(m);
                    EditorUtility.SetDirty(m);
                }
                LilMCRPcssSetup.SetShadowResolution(avatar, LilMCRPcssSetup.TierShadowResolution(tier));
            }
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private static bool ReadToggleValue(Material m, string prop)
        {
            int idx = m.shader != null ? m.shader.FindPropertyIndex(prop) : -1;
#if UNITY_2021_1_OR_NEWER
            if(idx >= 0 && m.shader.GetPropertyType(idx) == UnityEngine.Rendering.ShaderPropertyType.Int)
                return m.GetInt(prop) != 0;
#endif
            return m.GetFloat(prop) > 0.5f;
        }

        private static void WriteToggleValue(Material m, string prop, bool value)
        {
            int idx = m.shader != null ? m.shader.FindPropertyIndex(prop) : -1;
#if UNITY_2021_1_OR_NEWER
            if(idx >= 0 && m.shader.GetPropertyType(idx) == UnityEngine.Rendering.ShaderPropertyType.Int)
            {
                m.SetInt(prop, value ? 1 : 0);
                return;
            }
#endif
            m.SetFloat(prop, value ? 1f : 0f);
        }

        private static void DrawToggle(List<Material> targets, string prop, string label, string tooltip = null)
        {
            List<Material> ms = propertyTargets;
            ms.Clear();
            foreach(Material m in targets) if(m != null && m.HasProperty(prop)) ms.Add(m);
            if(ms.Count == 0) return;
            bool on = ReadToggleValue(ms[0], prop);
            EditorGUI.showMixedValue = ms.Any(m => ReadToggleValue(m, prop) != on);
            EditorGUI.BeginChangeCheck();
            bool next = EditorGUILayout.ToggleLeft(tooltip == null ? new GUIContent(label) : new GUIContent(label, tooltip), on, EditorStyles.boldLabel);
            EditorGUI.showMixedValue = false;
            if(EditorGUI.EndChangeCheck())
            {
                Undo.RecordObjects(ms.ToArray(), "lilMCR PCSS Batch");
                foreach(Material m in ms)
                {
                    WriteToggleValue(m, prop, next);
                    MacaronCore.SyncShaderKeywords(m);
                    EditorUtility.SetDirty(m);
                }
                MacaronPrereqCache.Invalidate();
            }
        }

        private void DrawMaterials(List<Material> all)
        {
            int on = all.Count(m => !excluded.Contains(m));
            showMaterials = MacaronGUI.InsetFoldout(showMaterials, PcssText.F("調整對象：{0} / {1} 個材質", on, all.Count));
            if(!showMaterials) return;
            EditorGUI.indentLevel++;
            foreach(Material m in all)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    bool inc = !excluded.Contains(m);
                    bool next = EditorGUILayout.ToggleLeft(m.name, inc);
                    if(next != inc)
                    {
                        if(next) excluded.Remove(m); else excluded.Add(m);
                        excludedSaved = excluded.ToList();
                    }
                    if(GUILayout.Button("→", EditorStyles.miniButton, GUILayout.Width(24f))) EditorGUIUtility.PingObject(m);
                }
            }
            EditorGUI.indentLevel--;
        }

        private void DrawSection(Section s, List<Material> targets, bool includeSharedShadow = false)
        {
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                float lw = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = Mathf.Min(230f, position.width * 0.48f);
                if(includeSharedShadow) LilMCRPcssSharedShadow.Draw(avatar, true, cachedPcssMaterials);
                foreach(Row r in s.Rows) DrawRow(r, targets);
                EditorGUIUtility.labelWidth = lw;
            }
        }

        private static void DrawRow(Row r, List<Material> targets)
        {
            string prop = Prefix + r.Prop;
            List<Material> ms = propertyTargets;
            ms.Clear();
            foreach(Material m in targets) if(m != null && m.HasProperty(prop)) ms.Add(m);
            if(ms.Count == 0) return;
            Shader shader = ms[0].shader;
            int idx = shader.FindPropertyIndex(prop);
            string helpTip = r.Help != null ? PcssText.S(r.Help) : null;
            if(r.Kind == Kind.Type)
            {
                string modeNote = PcssText.S("PCSS：柔和度為 0 時只使用最小模糊；大於 0 時離遮擋物越遠越柔。PCF：柔和度是整體固定的寬度（相當於 PCSS 在遮擋物距離 0.1 m 時），不使用遮擋物搜尋範圍。最小模糊以陰影貼圖像素計算。");
                helpTip = string.IsNullOrEmpty(helpTip) ? modeNote : helpTip + "\n" + modeNote;
            }
            GUIContent label = new GUIContent(PcssText.S(r.Label), helpTip);

            if(r.Kind == Kind.Type)
            {
                int v = Mathf.Clamp(Mathf.RoundToInt(ms[0].GetFloat(prop)), 0, 1);
                bool mixed = ms.Any(m => Mathf.RoundToInt(m.GetFloat(prop)) != v);
                EditorGUI.BeginChangeCheck();
                int n = MacaronGUI.TabRow(label, mixed ? -1 : v, new[] { new GUIContent("PCSS"), new GUIContent(PcssText.S("PCF（輕量）")) });
                bool changed = EditorGUI.EndChangeCheck();
                if(changed && n >= 0)
                {
                    Undo.RecordObjects(ms.ToArray(), "lilMCR PCSS Batch");
                    foreach(Material m in ms)
                    {
                        m.SetFloat(prop, n);
                        MacaronCore.SyncShaderKeywords(m);      // shadow pattern and transmission are PCSS only
                        EditorUtility.SetDirty(m);
                    }
                }
            }
            else if(r.Kind == Kind.Color)
            {
                Color c = ms[0].GetColor(prop);
                EditorGUI.showMixedValue = ms.Any(m => m.GetColor(prop) != c);
                EditorGUI.BeginChangeCheck();
                Color n = EditorGUILayout.ColorField(label, c, true, false, false);
                EditorGUI.showMixedValue = false;
                if(EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObjects(ms.ToArray(), "lilMCR PCSS Batch");
                    foreach(Material m in ms) { m.SetColor(prop, n); EditorUtility.SetDirty(m); }
                }
            }
            else
            {
                Vector2 lim = new Vector2(0f, 1f);
                if(idx >= 0 && shader.GetPropertyType(idx) == UnityEngine.Rendering.ShaderPropertyType.Range) lim = shader.GetPropertyRangeLimits(idx);
                float v = ms[0].GetFloat(prop);
                EditorGUI.showMixedValue = ms.Any(m => !Mathf.Approximately(m.GetFloat(prop), v));
                // PCF has no blocker search: the range is not used when every target is PCF.
                bool unused = r.Prop == "BlockerRange" && ms.All(m => m.HasProperty(Prefix + "Mode") && m.GetFloat(Prefix + "Mode") > 0.5f);
                EditorGUI.BeginDisabledGroup(unused);
                EditorGUI.BeginChangeCheck();
                float n = r.Kind == Kind.IntSlider
                    ? EditorGUILayout.IntSlider(label, Mathf.RoundToInt(v), Mathf.RoundToInt(lim.x), Mathf.RoundToInt(lim.y))
                    : EditorGUILayout.Slider(label, v, lim.x, lim.y);
                bool edited = EditorGUI.EndChangeCheck();
                EditorGUI.EndDisabledGroup();
                EditorGUI.showMixedValue = false;
                if(edited)
                {
                    Undo.RecordObjects(ms.ToArray(), "lilMCR PCSS Batch");
                    foreach(Material m in ms) { m.SetFloat(prop, n); EditorUtility.SetDirty(m); }
                }
            }
        }

        private void DrawDirection()
        {
            // Read before the pad and the slider use the event: while dragging, only the first change does the shared-material
            // check (repeating it froze the drag every few seconds). That is the mouse down, or the first move when the
            // slider was taken by its knob.
            EventType evType = Event.current.type;
            bool dragging = evType == EventType.MouseDrag;
            if(evType == EventType.MouseDown)
            {
                LilMCRPcssSetup.EndDirectionDrag();
                dragIsolated = false;
            }
            if(evType == EventType.MouseUp && directionSyncPending)
            {
                FlushPendingDirectionSync();
            }
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if(!hasDirection) ReadDirection();
                Vector3 d = direction;
                // "恢復預設方向" goes back to the add-on's default light direction (LilMCRPcssSetup.DefaultDirection).
                if(MacaronGUI.DirectionPad(ref d, 0, false, LilMCRPcssSetup.ConvertedDirection(avatar)))
                {
                    direction = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
                    LilMCRPcssSetup.SetDirection(avatar, direction, !dragging || !dragIsolated);
                    dragIsolated = true;
                    if(dragging || evType == EventType.MouseDown) directionSyncPending = true;
                    else MacaronLightAdjuster.SyncManagedLights(avatar);
                }

                GUILayout.Space(6f);
                float lw = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = Mathf.Min(230f, position.width * 0.48f);

                int res = LilMCRPcssSetup.GetShadowResolution(avatar);
                int[] values = LilMCRPcssSetup.ShadowResolutions;
                GUIContent[] labels = values.Select(v => new GUIContent(v.ToString())).ToArray();
                int sel = System.Array.IndexOf(values, res);
                EditorGUI.BeginChangeCheck();
                GUIContent resLabel = new GUIContent(
                    PcssText.S("陰影貼圖解析度"),
                    PcssText.S("解析度越高，影子越接近遮擋物的形狀；但看到你的每個人都要多用顯示記憶體與效能。"));
                int nsel = EditorGUILayout.Popup(resLabel, sel < 0 ? System.Array.IndexOf(values, LilMCRPcssSetup.DefaultShadowResolution) : sel, labels);
                if(EditorGUI.EndChangeCheck()) LilMCRPcssSetup.SetShadowResolution(avatar, values[nsel]);

                EditorGUI.BeginChangeCheck();
                float cov = EditorGUILayout.Slider(new GUIContent(PcssText.S("照射範圍"), PcssText.S("光錐涵蓋角色的範圍。越小，同樣的解析度下影子越細緻；太小時手腳、頭頂、尾巴等會超出範圍而沒有影子。")),
                    LilMCRPcssSetup.GetCoverage(avatar), 0.5f, 2f);
                if(EditorGUI.EndChangeCheck())
                {
                    LilMCRPcssSetup.SetCoverage(avatar, cov);
                    LilMCRPcssSetup.SetDirection(avatar, direction, !dragging || !dragIsolated);
                    dragIsolated = true;
                }
                using(new EditorGUILayout.HorizontalScope())
                {
                    MacaronGUI.Chip(PcssText.F("目前精度：約 {0:0.00} mm / 像素", LilMCRPcssSetup.TexelSizeMM(avatar)), MacaronGUI.Mint, 220f);
                    GUILayout.FlexibleSpace();
                }

                EditorGUIUtility.labelWidth = lw;
            }
        }

        private static void ResetAll(List<Material> targets)
        {
            Undo.RecordObjects(targets.ToArray(), "lilMCR PCSS Reset");
            foreach(Material m in targets)
            {
                Shader s = m.shader;
                foreach(Section sec in Sections)
                {
                    foreach(Row r in sec.Rows)
                    {
                        int i = s.FindPropertyIndex(Prefix + r.Prop);
                        if(i < 0) continue;
                        if(r.Kind == Kind.Color) m.SetColor(Prefix + r.Prop, (Color)s.GetPropertyDefaultVectorValue(i));
                        else m.SetFloat(Prefix + r.Prop, s.GetPropertyDefaultFloatValue(i));
                    }
                }
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
            }
        }
    }
}
#endif
