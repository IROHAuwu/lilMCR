#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using liltoon_MCR;

namespace lilToon
{
    // Macaron material Inspector, drawn after lilToon's own settings.
    // The rows are generated from MacaronCore.Sections (shared with the Batch Settings window), so this class only
    // knows how to draw a row kind, not which properties exist.
    public class MacaronInspector : lilToonInspector
    {
        private const string shaderName = MacaronCore.ShaderRoot;

        // Foldout state per section id ("main" = the whole Macaron block), kept for the editor session.
        // Foldouts that differ from their default (the Macaron block starts open, every section starts folded).
        private static readonly HashSet<string> toggledSections = new HashSet<string>();
        private static readonly HashSet<string> openAdvanced = new HashSet<string>();

        // Snapshot of the material copied with "Copy settings" (per-avatar data is skipped when pasting).
        private static Material copiedSettings;

        // Per-material housekeeping cache to skip redundant SyncCapturePass / EnsureSkinTexture on steady Layout frames.
        private static readonly int PropIdWorldCapture = Shader.PropertyToID("_MCR_WorldCapture");
        private static readonly int PropIdSkinTex = Shader.PropertyToID("_MCR_SkinTex");
        private static readonly int PropIdSkinEnable = Shader.PropertyToID("_MCR_SkinEnable");
        private static readonly int PropIdSkinKind = Shader.PropertyToID(MacaronCore.PropSkinKind);
        private static readonly Dictionary<int, MaterialHousekeepingState> housekeepingCache = new Dictionary<int, MaterialHousekeepingState>();

        private struct MaterialHousekeepingState : IEquatable<MaterialHousekeepingState>
        {
            public int ShaderId;
            public int SkinTexId;
            public int SkinKind;
            public bool SkinEnabled;
            public bool CaptureActive;
            public bool CapturePassEnabled;

            public bool Equals(MaterialHousekeepingState other)
            {
                return ShaderId == other.ShaderId
                    && SkinTexId == other.SkinTexId
                    && SkinKind == other.SkinKind
                    && SkinEnabled == other.SkinEnabled
                    && CaptureActive == other.CaptureActive
                    && CapturePassEnabled == other.CapturePassEnabled;
            }
        }

        private static MaterialHousekeepingState CaptureHousekeepingState(Material m)
        {
            MaterialHousekeepingState state = default;
            state.ShaderId = m.shader != null ? m.shader.GetInstanceID() : 0;
            if(m.HasProperty(PropIdWorldCapture))
            {
                state.CaptureActive = m.GetVector(PropIdWorldCapture).w > 0.5f;
                state.CapturePassEnabled = m.GetShaderPassEnabled(MacaronCore.CaptureLightMode);
            }
            if(m.HasProperty(PropIdSkinTex))
            {
                Texture skinTex = m.GetTexture(PropIdSkinTex);
                state.SkinTexId = skinTex != null ? skinTex.GetInstanceID() : 0;
            }
            else
            {
                state.SkinTexId = -1;
            }
            state.SkinEnabled = m.HasProperty(PropIdSkinEnable) && m.GetFloat(PropIdSkinEnable) > 0.5f;
            state.SkinKind = m.HasProperty(PropIdSkinKind) ? Mathf.RoundToInt(m.GetFloat(PropIdSkinKind)) : -1;
            return state;
        }

        private readonly Dictionary<string, MaterialProperty> props = new Dictionary<string, MaterialProperty>();
        private Material activeMaterial;
        private GameObject currentAvatar;
        private DepthSourceStatus currentDepthStatus;
        private bool currentDepthLocked;

        private UnityEditor.Editor previewSourceEditor;
        private MacaronLayerToneBake layerToneBake;

        internal static UnityEngine.Object[] PreviewEditTargets(UnityEngine.Object[] targets)
        {
            var resolve = MacaronIndentBridge.GetPreviewSource;
            if(resolve == null || targets == null) return null;
            bool redirected = false;
            var originals = new List<UnityEngine.Object>(targets.Length);
            foreach(var target in targets)
            {
                var material = target as Material;
                var source = material == null ? null : resolve(material);
                redirected |= source != null && source != material;
                var mapped = source != null ? (UnityEngine.Object)source : target;
                if(mapped != null && !originals.Contains(mapped)) originals.Add(mapped);
            }
            return redirected && originals.Count > 0 ? originals.ToArray() : null;
        }

        private void ReleasePreviewSourceEditor()
        {
            if(previewSourceEditor != null) UnityEngine.Object.DestroyImmediate(previewSourceEditor);
            previewSourceEditor = null;
        }

        public override void OnClosed(Material material)
        {
            ReleasePreviewSourceEditor();
            base.OnClosed(material);
        }

        //------------------------------------------------------------------------------------------
        // lilToon hooks

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            var editTargets = PreviewEditTargets(materialEditor != null ? materialEditor.targets : null);
            if(editTargets != null)
            {
                UnityEditor.Editor.CreateCachedEditor(editTargets, typeof(MaterialEditor), ref previewSourceEditor);
                var sourceEditor = previewSourceEditor as MaterialEditor;
                if(sourceEditor != null)
                {
                    materialEditor = sourceEditor;
                    properties = MaterialEditor.GetMaterialProperties(editTargets);
                }
            }
            else ReleasePreviewSourceEditor();

            EventType preEvent = Event.current != null ? Event.current.type : EventType.Ignore;
            try
            {
                base.OnGUI(materialEditor, properties);
                layerToneBake?.ResetBakedLayers();
            }
            finally
            {
                layerToneBake?.Dispose();
                layerToneBake = null;
                // lilToonInspector.DrawAllGUI calls lilMaterialUtils.RemoveShaderKeywords(material) on every
                // EndChangeCheck(), stripping _MCR_SKIN_ON and _MCR_MASKS_ON while dragging any slider.
                // Re-syncing immediately after base.OnGUI restores them before Scene View renders (no flicker).
                // Skip only when the pre-GUI event was Repaint (MouseDrag may become EventType.Used inside base.OnGUI).
                if(preEvent != EventType.Repaint && materialEditor != null && materialEditor.targets != null)
                {
                    foreach(UnityEngine.Object obj in materialEditor.targets)
                    {
                        Material m = obj as Material;
                        if(m != null && MacaronCore.SyncShaderKeywords(m)) EditorUtility.SetDirty(m);
                    }
                }
                if(editTargets != null) MacaronIndentBridge.SyncPreviewSourceEdits?.Invoke();
            }
        }

        protected override void LoadCustomProperties(MaterialProperty[] properties, Material material)
        {
            isCustomShader = true;
            ReplaceToCustomShaders();
            layerToneBake = MacaronLayerToneBake.Begin(material);
            isShowRenderMode = !material.shader.name.Contains("Optional");

            props.Clear();
            for(int i = 0; i < properties.Length; i++)
            {
                MaterialProperty p = properties[i];
                if(p != null && (p.name.StartsWith(MacaronCore.PropPrefix, StringComparison.Ordinal)
                    || MacaronCore.IsPcssLookProperty(p.name) || p.name == MacaronCore.PropPcssMode)) props[p.name] = p;
            }
        }

        protected override void DrawCustomProperties(Material material)
        {
            activeMaterial = material;
            // Derived state (capture key -> capture pass), also fixes materials made before this setting existed.
            Material[] targets = Targets();
            if(Event.current != null && Event.current.type == EventType.Layout)
            {
                foreach(Material m in targets)
                {
                    if(m == null) continue;
                    int matId = m.GetInstanceID();
                    MaterialHousekeepingState current = CaptureHousekeepingState(m);
                    MaterialHousekeepingState cached;
                    if(housekeepingCache.TryGetValue(matId, out cached) && cached.Equals(current)) continue;

                    bool dirty = false;
                    if(MacaronCore.SyncCapturePass(m)) dirty = true;
                    if(MacaronCore.EnsureSkinTexture(m)) dirty = true;
                    if(dirty)
                    {
                        EditorUtility.SetDirty(m);
                        current = CaptureHousekeepingState(m);
                    }
                    if(housekeepingCache.Count >= 512 && !housekeepingCache.ContainsKey(matId)) housekeepingCache.Clear();
                    housekeepingCache[matId] = current;
                }
            }

            if(!SectionFoldout("main", "lilMCR", true, true)) return;

            currentAvatar = MacaronPrereqCache.ResolveSingleAvatar(targets);
            currentDepthStatus = currentAvatar != null ? MacaronPrereqCache.GetDepthStatus(currentAvatar) : DepthSourceStatus.Unknown;
            currentDepthLocked = MacaronPrereqCache.IsDepthLocked(currentDepthStatus);

            foreach(Material m in targets)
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

            ML.LanguagePopup();
            if(currentDepthLocked && currentAvatar != null)
            {
                DrawDepthLockBanner(currentAvatar, currentDepthStatus, targets);
            }
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = MacaronGUI.WideLabels;
            EditorGUI.BeginChangeCheck();
            try
            {
                foreach(MacaronSection section in MacaronCore.Sections) DrawSection(section);
                // Sections of add-ons (lilMCR PCSS ...) stay inside the Macaron block, below Macaron's own sections.
                DrawChildSections(material);
            }
            finally
            {
                bool changed = EditorGUI.EndChangeCheck();
                EditorGUIUtility.labelWidth = labelWidth;
                if(changed)
                {
                    foreach(Material m in targets)
                    {
                        if(m == null) continue;
                        if(MacaronCore.EnsureSkinTexture(m)) EditorUtility.SetDirty(m);
                        if(MacaronCore.SyncShaderKeywords(m)) EditorUtility.SetDirty(m);
                        housekeepingCache.Remove(m.GetInstanceID());
                    }
                }
            }
        }

        /// <summary>
        /// Extra child sections drawn inside the Macaron block, after the built-in ones. Inspectors that extend Macaron
        /// (lilMCR PCSS) override this instead of DrawCustomProperties, so their sections stay under the Macaron header.
        /// Draw each one with <see cref="ChildSectionFoldout"/> followed by a lilEditorGUI.boxOuter box.
        /// </summary>
        protected virtual void DrawChildSections(Material material)
        {
        }

        //------------------------------------------------------------------------------------------
        // Layout helpers

        private MaterialProperty Find(string name)
        {
            MaterialProperty p;
            return name != null && props.TryGetValue(name, out p) ? p : null;
        }

        private float ValueOf(string name)
        {
            MaterialProperty p = Find(name);
            return p != null ? p.floatValue : 0f;
        }

        // Foldout with an open state remembered per id. The main block also gets the menu button on its right.
        private bool SectionFoldout(string id, string title, bool withMenu, bool openByDefault = false)
        {
            bool open = lilEditorGUI.Foldout(title, toggledSections.Contains(id) != openByDefault);
            if(withMenu) MenuButton(GUILayoutUtility.GetLastRect());
            return RememberOpen(id, open, openByDefault);
        }

        /// <summary>Child section header inside the Macaron block (smaller and narrower than the Macaron header).
        /// Starts folded; the open state is remembered per id for the editor session.</summary>
        protected bool ChildSectionFoldout(string id, string title)
        {
            bool open = MacaronGUI.ChildFoldout(title, toggledSections.Contains(id));
            return RememberOpen(id, open, false);
        }

        private static bool RememberOpen(string id, bool open, bool openByDefault)
        {
            if(open != openByDefault) toggledSections.Add(id);
            else toggledSections.Remove(id);
            return open;
        }

        // Toggle bound to a float property (0 / 1), mixed-value aware.
        private static void ToggleProperty(MaterialProperty p, Func<bool, bool> draw)
        {
            EditorGUI.showMixedValue = p.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            bool value = draw(p.floatValue > 0.5f);
            if(EditorGUI.EndChangeCheck())
            {
                p.floatValue = value ? 1f : 0f;
                // Enabling Contact Shadow changes which material supplies the menu defaults.
                if(p.name == "_MCR_ShadowEnable")
                    MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(p.targets.OfType<Material>());
            }
            EditorGUI.showMixedValue = false;
        }

        //------------------------------------------------------------------------------------------
        // Sections

        private void DrawSection(MacaronSection section)
        {
            string title = section.DisplayTitle;
            bool sectionLocked = currentDepthLocked && MacaronPrereqCache.IsDepthDependentSection(section.Id);
            string headerTitle = sectionLocked ? title + " [" + ML.T("需深度光源") + "]" : title;
            // The child header and the box under it both use lilToon's child box margins (boxOuter).
            if(ChildSectionFoldout(section.Id, headerTitle)) DrawSectionBody(section, title, sectionLocked);
        }


        private static string SkinPressText(string zh, string en, string ja, string ko)
        {
            switch(ML.Current)
            {
                case ML.Language.ChineseTraditional: return zh;
                case ML.Language.Japanese: return ja;
                case ML.Language.Korean: return ko;
                default: return en;
            }
        }

        internal static List<(Renderer Renderer, int Slot, Material Material)> SkinPressSlots(
            GameObject[] selection, Material[] materials, GameObject avatar)
        {
            var result = new List<(Renderer, int, Material)>();
            if(avatar == null || selection == null || materials == null) return result;
            var seen = new HashSet<Renderer>();
            foreach(GameObject go in selection)
            {
                if(go == null || EditorUtility.IsPersistent(go) ||
                    MacaronCore.FindAvatarRoot(go.transform) != avatar.transform) continue;
                foreach(Renderer renderer in go.GetComponents<Renderer>())
                {
                    if(!seen.Add(renderer) || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
                    var slots = renderer.sharedMaterials;
                    for(int i = 0; i < slots.Length; i++)
                    {
                        var m = slots[i];
                        var source = m != null ? (MacaronIndentBridge.GetPreviewSource?.Invoke(m) ?? m) : null;
                        if(source != null && (Array.IndexOf(materials, m) >= 0 || Array.IndexOf(materials, source) >= 0)
                            && source.HasProperty("_MCR_IndentEnable"))
                            result.Add((renderer, i, m));
                    }
                }
            }
            return result;
        }

        private void DrawSkinPressToggle(MaterialProperty enable, GUIContent title)
        {
            var slots = SkinPressSlots(Selection.gameObjects, Targets(), currentAvatar);
            if(slots.Count == 0)
            {
                bool prevMixed = EditorGUI.showMixedValue;
                EditorGUI.showMixedValue = enable.hasMixedValue;
                using(new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ToggleLeft(title, enable.floatValue > 0.5f, customToggleFont);
                EditorGUI.showMixedValue = prevMixed;
                return;
            }

            using(new EditorGUILayout.VerticalScope())
            foreach(var entry in slots)
            {
                var label = slots.Count == 1 ? title :
                    new GUIContent($"{title.text} · {entry.Renderer.name} [{entry.Slot + 1}]", title.tooltip);
                bool on = MacaronIndentBridge.GetSlotEnabled?.Invoke(currentAvatar, entry.Renderer, entry.Slot, entry.Material)
                    ?? (entry.Material.GetFloat("_MCR_IndentEnable") > 0.5f);
                bool next = EditorGUILayout.ToggleLeft(label, on, customToggleFont);
                bool needsSetup = on && (MacaronIndentBridge.HasTarget == null ||
                    !MacaronIndentBridge.HasTarget(currentAvatar, entry.Renderer));
                if(next != on || (needsSetup && GUILayout.Button(SkinPressText("補齊 Skin Press 設定",
                    "Finish Skin Press setup", "Skin Press の設定を完了", "Skin Press 설정 완료"), EditorStyles.miniButton)))
                {
                    var avatar = currentAvatar;
                    // Complete IMGUI first; readiness banners and the hierarchy must not change during the click event.
                    EditorApplication.delayCall += () =>
                    {
                        var setter = MacaronIndentBridge.SetMaterialSlot;
                        if(setter == null || avatar == null || entry.Renderer == null) return;
                        string error = setter(avatar, entry.Renderer, entry.Slot, entry.Material, next);
                        if(error != null) Debug.LogWarning(error, avatar);
                    };
                }
            }
        }

        private void DrawSkinPressReadiness()
        {
            var materials = Targets();
            var slots = SkinPressSlots(Selection.gameObjects, materials, currentAvatar);
            if(slots.Count == 0)
            {
                EditorGUILayout.HelpBox(SkinPressText(
                    "請從階層選取角色的網格，再在該網格的材質上勾選 Skin Press。從 Project 開啟的共用材質不會自動改動角色。",
                    "Select the avatar mesh in the Hierarchy and enable Skin Press on its material slot. A shared material opened from Project will not change an avatar automatically.",
                    "Hierarchy でアバターのメッシュを選び、そのマテリアルスロットで Skin Press をオンにしてください。Project の共有マテリアルからは自動設定しません。",
                    "Hierarchy에서 아바타 메시를 선택한 뒤 해당 머티리얼 슬롯에서 Skin Press를 켜세요. Project에서 연 공유 머티리얼은 아바타를 자동으로 변경하지 않습니다."), MessageType.Info);
                return;
            }
            if(slots.Any(slot => MacaronIndentBridge.GetPreviewSource?.Invoke(slot.Material) != slot.Material))
                EditorGUILayout.HelpBox(SkinPressText("試手預覽中。數值會編輯並保留在原材質。",
                    "Test hand active. Edits are kept on the original material.",
                    "テストハンドでプレビュー中。変更は元のマテリアルに保存されます。",
                    "테스트 손 미리보기 중입니다. 변경 사항은 원본 머티리얼에 저장됩니다."), MessageType.Info);
            foreach(var slot in slots)
            {
                if(!(MacaronIndentBridge.GetSlotEnabled?.Invoke(currentAvatar, slot.Renderer, slot.Slot, slot.Material)
                        ?? (slot.Material.GetFloat("_MCR_IndentEnable") > 0.5f)) ||
                    (MacaronIndentBridge.HasTarget != null && MacaronIndentBridge.HasTarget(currentAvatar, slot.Renderer))) continue;
                EditorGUILayout.HelpBox($"{slot.Renderer.name} / {slot.Material.name}: " + SkinPressText(
                    "未設定 Skin Press 目標。試手預覽有反應，不代表建置後也有效。",
                    "No Skin Press target is configured. Test-hand preview alone does not mean the build will work.",
                    "Skin Press の対象が未設定です。テストハンドのプレビューだけではビルド後の動作は保証されません。",
                    "Skin Press 대상이 설정되지 않았습니다. 테스트 손 미리보기가 동작해도 빌드 후 효과는 보장되지 않습니다."), MessageType.Warning);
            }
        }

        private void DrawSectionBody(MacaronSection section, string title, bool sectionLocked)
        {
            if(section.Id == MacaronCore.FinishSection && !section.Props.Any(p => IsSupported(p.Name)))
            {
                EditorGUILayout.HelpBox(ML.T("GT7 支援 PC 線性 BRP／D3D11 的不透明、剪裁與一般透明材質。"), MessageType.Info);
                return;
            }
            MaterialProperty enable = Find(section.EnableProp);
            bool disabled = enable != null && !enable.hasMixedValue && enable.floatValue <= 0.5f;
            if(section.Id == "indent" && MacaronIndentBridge.GetSlotEnabled != null)
            {
                var slots = SkinPressSlots(Selection.gameObjects, Targets(), currentAvatar);
                if(slots.Count > 0) disabled = !slots.Any(s =>
                    MacaronIndentBridge.GetSlotEnabled(currentAvatar, s.Renderer, s.Slot, s.Material));
            }

            GUIContent titleContent = new GUIContent(title, section.Help != null ? ML.T(section.Help) : null);
            using(new EditorGUILayout.VerticalScope(boxOuter))
            {
                if(sectionLocked && currentAvatar != null)
                {
                    DrawDepthLockBanner(currentAvatar, currentDepthStatus, Targets());
                }
                else if(section.Id == "indent" && MacaronIndentBridge.OpenSetupWindow != null)
                {
                    if(GUILayout.Button(SkinPressText("開啟 Skin Press 設定", "Open Skin Press settings",
                        "Skin Press 設定を開く", "Skin Press 설정 열기"), GUILayout.Height(24f)))
                    {
                        var avatar = currentAvatar;
                        EditorApplication.delayCall += () => MacaronIndentBridge.OpenSetupWindow?.Invoke(avatar);
                    }
                    GUILayout.Space(2f);
                }
                else if(section.Id == "indent" && MacaronIndentBridge.SetMaterialSlot == null)
                {
                    if(currentAvatar != null && MacaronIndentBridge.IsAvailable)
                    {
                        if(!MacaronIndentBridge.HasIndent(currentAvatar))
                        {
                            if(GUILayout.Button(ML.T("加入 Skin Press"), GUILayout.Height(24f)))
                            {
                                MacaronIndentBridge.AddOrUpdateIndent(currentAvatar, false);
                            }
                        }
                        else
                        {
                            if(GUILayout.Button(ML.T("在 lilMCR 統一設定中調整…"), GUILayout.Height(22f)))
                            {
                                MacaronBatchEditor.OpenForSection(currentAvatar, "indent");
                            }
                        }
                    }
                    else
                    {
                        if(GUILayout.Button(ML.T("在 lilMCR 統一設定中調整…"), GUILayout.Height(22f)))
                        {
                            if(currentAvatar != null) MacaronBatchEditor.OpenForSection(currentAvatar, "indent");
                            else MacaronBatchEditor.Open();
                        }
                    }
                    GUILayout.Space(2f);
                }

                using(new EditorGUI.DisabledScope(sectionLocked))
                {
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        if(enable != null && section.Id == "indent" && MacaronIndentBridge.SetMaterialSlot != null)
                            DrawSkinPressToggle(enable, titleContent);
                        else if(enable != null) ToggleProperty(enable, on => EditorGUILayout.ToggleLeft(titleContent, on, customToggleFont));
                        else EditorGUILayout.LabelField(titleContent, customToggleFont);

                        GUIContent reset = new GUIContent(ML.T("重置"), ML.T("把這個區塊恢復成預設值"));
                        if(GUILayout.Button(reset, EditorStyles.miniButton, GUILayout.Width(64f))) ResetSection(section);
                    }

                    using(new EditorGUILayout.VerticalScope(boxInner))
                    {
                        if(section.Id == "indent")
                        {
                            if(MacaronIndentBridge.SetMaterialSlot != null) DrawSkinPressReadiness();
                            DrawIndentPreviewCard(!disabled);
                        }
                        using(new EditorGUI.DisabledScope(disabled))
                        {
                            if(section.Id == "indent")
                        {
                            bool narrow = EditorGUIUtility.currentViewWidth < 410f;
                            if(narrow) EditorGUILayout.LabelField(ML.T("預設風格"));
                            using(new EditorGUILayout.HorizontalScope())
                            {
                                if(!narrow) EditorGUILayout.LabelField(ML.T("預設風格"), GUILayout.Width(64f));
                                if(GUILayout.Button(ML.T("柔和臉部"), EditorStyles.miniButton)) EditTargets("Apply lilMCR Indent Preset", m => MacaronCore.ApplyIndentPreset(m, MacaronIndentPreset.SoftFace));
                                if(GUILayout.Button(ML.T("彈性肌膚"), EditorStyles.miniButton)) EditTargets("Apply lilMCR Indent Preset", m => MacaronCore.ApplyIndentPreset(m, MacaronIndentPreset.SoftSkin));
                                if(GUILayout.Button(ML.T("Q彈軟綿"), EditorStyles.miniButton)) EditTargets("Apply lilMCR Indent Preset", m => MacaronCore.ApplyIndentPreset(m, MacaronIndentPreset.SquishyCheek));
                                if(GUILayout.Button(ML.T("布料衣物"), EditorStyles.miniButton)) EditTargets("Apply lilMCR Indent Preset", m => MacaronCore.ApplyIndentPreset(m, MacaronIndentPreset.Cloth));
                            }
                            GUILayout.Space(2f);
                        }
                        bool hasAdvanced = false;
                        foreach(MacaronProp prop in section.Props)
                        {
                            if(prop.Advanced) hasAdvanced = true;
                            else DrawRow(prop);
                        }

                        if(hasAdvanced)
                        {
                            bool showAdvanced = MacaronGUI.InsetFoldout(openAdvanced.Contains(section.Id), ML.T("進階設定"));
                            if(showAdvanced) openAdvanced.Add(section.Id);
                            else openAdvanced.Remove(section.Id);
                            if(showAdvanced)
                            {
                                EditorGUI.indentLevel++;
                                foreach(MacaronProp prop in section.Props) if(prop.Advanced) DrawRow(prop);
                                EditorGUI.indentLevel--;
                            }
                        }
                        }
                    }
                }
            }
        }

        private static void DrawDepthLockBanner(GameObject avatar, DepthSourceStatus status, Material[] targets)
        {
            string msg = status == DepthSourceStatus.Disabled
                ? ML.T("此角色的深度光源（lilMCR_DepthSource）目前已停用，遮蔽、接觸陰影與深度輪廓光無法運作。")
                : ML.T("此角色目前沒有深度光源（僅 PCSS 模式或已移除），遮蔽、接觸陰影與深度輪廓光無法運作。");
            EditorGUILayout.HelpBox(msg, MessageType.Warning);
            using(new EditorGUILayout.HorizontalScope())
            {
                string installLabel = status == DepthSourceStatus.Disabled
                    ? ML.T("一鍵重新啟用深度光源")
                    : ML.T("一鍵安裝深度光源並解鎖");
                if(GUILayout.Button(installLabel, GUILayout.Height(22f)))
                {
                    MacaronDepthSource.InstallAndSync(avatar);
                }
                if(MacaronPrereqCache.HasAnyDepthFeatureEnabled(targets))
                {
                    if(GUILayout.Button(ML.T("關閉深度功能（切換為純 PCSS）"), GUILayout.Height(22f)))
                    {
                        MacaronDepthSource.DisableDepthFeaturesForPcssOnly(avatar);
                    }
                }
            }
            GUILayout.Space(2f);
        }

        private void DrawIndentPreviewCard(bool enabled)
        {
            MaterialProperty pDepth = Find("_MCR_IndentMaxDepth");
            MaterialProperty pSoft = Find("_MCR_IndentSoftness");
            MaterialProperty pBulge = Find("_MCR_IndentBulge");
            MaterialProperty pSharp = Find("_MCR_IndentSharpness");
            MaterialProperty pTint = Find("_MCR_IndentTintStrength");
            MaterialProperty pTintCol = Find("_MCR_IndentTintColor");
            MaterialProperty pShadow = Find("_MCR_IndentShadowIntensity");
            MaterialProperty pShadowCol = Find("_MCR_IndentShadowColor");

            bool mixed = (pDepth != null && pDepth.hasMixedValue)
                || (pSoft != null && pSoft.hasMixedValue)
                || (pBulge != null && pBulge.hasMixedValue);

            MacaronGUI.IndentPreviewCard(
                enabled,
                pDepth != null ? pDepth.floatValue : 0.006f,
                pSoft != null ? pSoft.floatValue : 0.012f,
                pBulge != null ? pBulge.floatValue : 0.15f,
                pSharp != null ? pSharp.floatValue : 1.0f,
                pTint != null ? pTint.floatValue : 0.26f,
                pTintCol != null ? pTintCol.colorValue : new Color(0.96f, 0.54f, 0.54f, 1f),
                pShadow != null ? pShadow.floatValue : 0.35f,
                pShadowCol != null ? pShadowCol.colorValue : new Color(0.68f, 0.56f, 0.58f, 1f),
                mixed);
        }

        // Rows of the "Other" section: each one exists only for the materials that can use it.
        private bool IsSupported(string name)
        {
            return !MacaronCore.IsFinishProperty(name) || Targets().All(m => MacaronCore.SupportsFinishProperty(m, name));
        }

        private bool IsParentOff(MacaronProp prop)
        {
            MaterialProperty parent = Find(prop.ParentToggle);
            if(parent == null || parent.hasMixedValue || parent.floatValue > 0.5f) return false;
            MaterialProperty other = prop.ParentOther != null ? Find(prop.ParentOther) : null;
            return other == null || (!other.hasMixedValue && other.floatValue <= 0.5f);
        }

        private void DrawRow(MacaronProp prop)
        {
            if(prop.InlineExtra || prop.ColorInlineExtra || !prop.IsVisible(ValueOf) || IsParentOff(prop)) return;
            if(!IsSupported(prop.Name)) return;
            MaterialProperty p = Find(prop.Name);
            if(p == null) return;

            bool pcfLocked = MacaronCore.IsFinishProperty(prop.Name) && Targets().All(m => MacaronCore.IsLockedByPcf(m, prop.Name));
            if(prop.ParentToggle != null) EditorGUI.indentLevel++;
            using(new EditorGUI.DisabledScope(pcfLocked)) DrawRowControl(p, prop);
            if(prop.ParentToggle != null) EditorGUI.indentLevel--;
            if(pcfLocked && prop.ParentToggle == null) MacaronGUI.PcfLockNote();
        }

        private void DrawRowControl(MaterialProperty p, MacaronProp prop)
        {
            if(prop.SubHeader != null)
            {
                GUILayout.Space(2f);
                EditorGUILayout.LabelField(prop.Text(prop.SubHeader), EditorStyles.miniBoldLabel);
            }

            if(prop.Kind == MacaronPropKind.Toggle) ToggleProperty(p, on => EditorGUILayout.Toggle(prop.Content, on));
            else if(prop.Kind == MacaronPropKind.Popup) DrawChoice(p, prop, ValueOf);
            else if(prop.Kind == MacaronPropKind.Texture) DrawTexture(p, prop);
            else if(prop.Kind == MacaronPropKind.Direction) DrawDirection(p, prop);
            else if(prop.Kind == MacaronPropKind.Range2) DrawPair(p, prop);
            else if(prop.InverseScale) DrawInverseScale(p, prop);
            else if(!string.IsNullOrEmpty(prop.ColorExtra)) DrawSliderWithColor(p, prop, Find(prop.ColorExtra));
            else MacaronGUI.PropertyRow(m_MaterialEditor, p, prop.Content);

            if(prop.Name == "_MCR_OccQuality")
            {
                Material[] targets = Targets();
                for(int i = 0; i < targets.Length; i++)
                {
                    Material t = targets[i];
                    if(t != null && t.HasProperty("_MCR_OccQuality") && Mathf.Approximately(t.GetFloat("_MCR_OccQuality"), MacaronCore.OccQualityPhoto))
                    {
                        EditorGUILayout.HelpBox(ML.T(MacaronCore.OccPhotoWarning), MessageType.Warning);
                        break;
                    }
                }
            }
        }

        private void DrawSliderWithColor(MaterialProperty sliderProp, MacaronProp prop, MaterialProperty colorProp)
        {
            if(colorProp == null)
            {
                MacaronGUI.PropertyRow(m_MaterialEditor, sliderProp, prop.Content);
                return;
            }
            Rect row = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            const float colorW = 46f;
            const float gap = 4f;
            Rect sliderRect = new Rect(row.x, row.y, Mathf.Max(60f, row.width - colorW - gap), row.height);
            Rect colorRect = new Rect(sliderRect.xMax + gap, row.y, colorW, row.height);

#if UNITY_2022_1_OR_NEWER
            MaterialEditor.BeginProperty(sliderRect, sliderProp);
#endif
            float oldLabelWidth = EditorGUIUtility.labelWidth;
            float oldFieldWidth = EditorGUIUtility.fieldWidth;
            try
            {
                if(m_MaterialEditor != null) m_MaterialEditor.SetDefaultGUIWidths();
                EditorGUIUtility.labelWidth = Mathf.Min(oldLabelWidth, sliderRect.width * 0.5f);
                EditorGUI.showMixedValue = sliderProp.hasMixedValue;
                EditorGUI.BeginChangeCheck();
                Vector2 lim = sliderProp.rangeLimits;
                float val = lim.y > lim.x
                    ? EditorGUI.Slider(sliderRect, prop.Content, sliderProp.floatValue, lim.x, lim.y)
                    : EditorGUI.FloatField(sliderRect, prop.Content, sliderProp.floatValue);
                if(EditorGUI.EndChangeCheck()) sliderProp.floatValue = val;
            }
            finally
            {
                EditorGUI.showMixedValue = false;
                EditorGUIUtility.labelWidth = oldLabelWidth;
                EditorGUIUtility.fieldWidth = oldFieldWidth;
#if UNITY_2022_1_OR_NEWER
                MaterialEditor.EndProperty();
#endif
            }

#if UNITY_2022_1_OR_NEWER
            MaterialEditor.BeginProperty(colorRect, colorProp);
#endif
            try
            {
                EditorGUI.showMixedValue = colorProp.hasMixedValue;
                EditorGUI.BeginChangeCheck();
                Color next = EditorGUI.ColorField(colorRect, GUIContent.none, colorProp.colorValue);
                if(EditorGUI.EndChangeCheck()) colorProp.colorValue = next;
            }
            finally
            {
                EditorGUI.showMixedValue = false;
#if UNITY_2022_1_OR_NEWER
                MaterialEditor.EndProperty();
#endif
            }
        }

        private void DrawInverseScale(MaterialProperty p, MacaronProp prop)
        {
            float tiling = Mathf.Max(p.floatValue, 0.25f);
            float uvSize = 1f / tiling;
            Rect rect = EditorGUILayout.GetControlRect(true, MaterialEditor.GetDefaultPropertyHeight(p), EditorStyles.layerMaskField);
#if UNITY_2022_1_OR_NEWER
            MaterialEditor.BeginProperty(rect, p);
#endif
            float oldLabelWidth = EditorGUIUtility.labelWidth;
            float oldFieldWidth = EditorGUIUtility.fieldWidth;
            try
            {
                if(m_MaterialEditor != null) m_MaterialEditor.SetDefaultGUIWidths();
                EditorGUIUtility.labelWidth = oldLabelWidth;
                EditorGUI.showMixedValue = p.hasMixedValue;
                EditorGUI.BeginChangeCheck();
                float next = EditorGUI.Slider(rect, prop.Content, uvSize, 0.0125f, 2f);
                if(EditorGUI.EndChangeCheck()) p.floatValue = Mathf.Clamp(1f / Mathf.Max(next, 0.0125f), 0.25f, 80f);
            }
            finally
            {
                EditorGUI.showMixedValue = false;
                EditorGUIUtility.labelWidth = oldLabelWidth;
                EditorGUIUtility.fieldWidth = oldFieldWidth;
#if UNITY_2022_1_OR_NEWER
                MaterialEditor.EndProperty();
#endif
            }
        }

        private void DrawTexture(MaterialProperty p, MacaronProp prop)
        {
            MaterialProperty extra = Find(prop.TextureExtra);
            if(extra == null) m_MaterialEditor.TexturePropertySingleLine(prop.Content, p);
            else m_MaterialEditor.TexturePropertySingleLine(prop.Content, p, extra);
            if(!prop.ScaleOffset || p.textureValue == null) return;
            EditorGUI.indentLevel++;
            m_MaterialEditor.TextureScaleOffsetProperty(p);
            EditorGUI.indentLevel--;
        }

        // Popup over a list of float values. A stored value that is not in the list shows as mixed and is kept
        // until the user picks an entry.
        private static void DrawChoice(MaterialProperty p, MacaronProp prop, Func<string, float> get)
        {
            float[] values;
            GUIContent[] labels = prop.Choices(get, out values);
            float shown = prop.ShownValue(p.floatValue, get);
            int current = Array.FindIndex(values, x => Mathf.Approximately(x, shown));
            EditorGUI.showMixedValue = p.hasMixedValue || current < 0;
            EditorGUI.BeginChangeCheck();
            int picked = prop.Tabs
                ? MacaronGUI.TabRow(prop.Content, p.hasMixedValue ? -1 : current, labels)
                : MacaronGUI.PopupRow(prop.Content, Mathf.Max(current, 0), labels);
            if(EditorGUI.EndChangeCheck() && picked >= 0)
            {
                float value = values[Mathf.Clamp(picked, 0, values.Length - 1)];
                if(prop.Name == MacaronCore.PropOccMethod || prop.Name == MacaronCore.PropSkinKind)
                {
                    // Each method keeps its own shared settings (first switch to SSAO: SSAO starting values).
                    Undo.RecordObjects(p.targets, prop.Name == MacaronCore.PropSkinKind ? "lilMCR Part Detail Kind" : "lilMCR Occlusion Method");
                    foreach(UnityEngine.Object o in p.targets)
                    {
                        Material m = o as Material;
                        if(m == null) continue;
                        MacaronCore.SwitchPopup(m, prop.Name, value);
                        EditorUtility.SetDirty(m);
                    }
                    EditorGUI.showMixedValue = false;
                    GUIUtility.ExitGUI();      // the other rows hold the old values for this frame
                }
                p.floatValue = value;
                // Only avatar-space directions contribute to the generated shadow controls.
                if(prop.Name == MacaronCore.PropShadowSpace)
                    MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(p.targets.OfType<Material>());
                // The gradient needs the avatar's height and the avatar space its axis: write them from the open scene.
                if((prop.Name == MacaronCore.PropRimGradient && value > 0.5f) || (prop.Name == "_MCR_OffsetRimSpace" && value < 0.5f))
                    MacaronCore.WriteAvatarBasisFromScene(new HashSet<Material>(p.targets.OfType<Material>()));
            }
            EditorGUI.showMixedValue = false;
        }

        // Vector property holding two values (.x / .y): a heading and one slider per value.
        private static void DrawPair(MaterialProperty p, MacaronProp prop)
        {
            EditorGUILayout.LabelField(prop.Content);
            EditorGUI.indentLevel++;
            Vector4 v = p.vectorValue;
            bool prevMixed = EditorGUI.showMixedValue;
            for(int c = 0; c < 2; c++)
            {
                bool compMixed = false;
                if(p.targets != null && p.targets.Length > 1)
                {
                    float first = v[c];
                    for(int i = 0; i < p.targets.Length; i++)
                    {
                        Material tm = p.targets[i] as Material;
                        if(tm == null || !tm.HasProperty(p.name)) continue;
                        if(!Mathf.Approximately(tm.GetVector(p.name)[c], first)) { compMixed = true; break; }
                    }
                }
                EditorGUI.showMixedValue = compMixed;
                EditorGUI.BeginChangeCheck();
                float next = EditorGUILayout.Slider(ML.T(prop.PairLabels[c]), v[c], prop.PairMin, prop.PairMax);
                if(EditorGUI.EndChangeCheck())
                {
                    if(p.targets != null && p.targets.Length > 1)
                    {
                        Undo.RecordObjects(p.targets, "Edit " + p.name);
                        for(int i = 0; i < p.targets.Length; i++)
                        {
                            Material tm = p.targets[i] as Material;
                            if(tm == null || !tm.HasProperty(p.name)) continue;
                            Vector4 mv = tm.GetVector(p.name);
                            mv[c] = next;
                            tm.SetVector(p.name, mv);
                            EditorUtility.SetDirty(tm);
                        }
                        GUI.changed = true;
                    }
                    else
                    {
                        v[c] = next;
                        p.vectorValue = v;
                    }
                }
            }
            EditorGUI.showMixedValue = prevMixed;
            EditorGUI.indentLevel--;
        }

        private void DrawDirection(MaterialProperty p, MacaronProp prop)
        {
            int space = Mathf.RoundToInt(ValueOf(prop.SpaceProp ?? MacaronCore.PropShadowSpace));
            if(prop.Name != MacaronCore.PropShadowDirection)
            {
                // A direction of its own: no converter default, and it is not the starting value of the light menu.
                EditorGUILayout.LabelField(prop.Content);
                Vector3 own = p.vectorValue;
                Vector3 ownDefault = MacaronCore.DefaultVector(activeMaterial != null ? activeMaterial.shader : null, prop.Name);
                if(MacaronGUI.DirectionPad(ref own, space, p.hasMixedValue, ownDefault, false)) p.vectorValue = new Vector4(own.x, own.y, own.z, 0f);
                return;
            }
            string tip = ML.T("點擊或拖曳圓盤設定光從哪裡照過來，影子會落在相反方向。");
            if(space == 0) tip += "\n" + ML.T("角色的正面方向由轉換工具自動寫入。改變了角色或骨架的方向時，請從右上角選單執行「重新偵測角色方向」。");
            EditorGUILayout.LabelField(new GUIContent(ML.T("光源方向"), tip));
            Vector3 dir = p.vectorValue;
            Vector3 reset = MacaronCore.DefaultDirectionFor(activeMaterial, space);
            EventType evType = Event.current.type;
            if(MacaronGUI.DirectionPad(ref dir, space, p.hasMixedValue, reset))
            {
                p.vectorValue = new Vector4(dir.x, dir.y, dir.z, 0f);
                if(evType != EventType.MouseDrag && evType != EventType.MouseDown)
                {
                    MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(Targets());
                }
                else
                {
                    shadowDirSyncPending = true;
                }
            }
            if(evType == EventType.MouseUp && shadowDirSyncPending)
            {
                shadowDirSyncPending = false;
                MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(Targets());
            }
        }

        private bool shadowDirSyncPending;

        //------------------------------------------------------------------------------------------
        // Editing (all selected materials, with Undo)

        private Material[] Targets()
        {
            Material[] selected = m_MaterialEditor != null && m_MaterialEditor.targets != null
                ? m_MaterialEditor.targets.OfType<Material>().ToArray()
                : new Material[0];
            if(selected.Length == 0 && activeMaterial != null) selected = new[] { activeMaterial };
            return selected;
        }

        private void EditTargets(string undoName, Action<Material> edit)
        {
            Material[] targets = Targets();
            if(targets.Length == 0) return;
            Undo.RecordObjects(targets, undoName);
            foreach(Material m in targets)
            {
                edit(m);
                MacaronCore.SyncShaderKeywords(m);
                EditorUtility.SetDirty(m);
            }
        }

        private void ResetSection(MacaronSection section)
        {
            EditTargets("Reset lilMCR Section", m =>
            {
                if(section.EnableProp != null) MacaronCore.ResetPropertyToDefault(m, section.EnableProp, false);
                foreach(MacaronProp prop in section.Props) MacaronCore.ResetPropertyToDefault(m, prop.Name, false);
                if(section.Id == "occ") MacaronCore.ClearOccMethodStore(m);
                else if(section.Id == "uzu") m.SetOverrideTag(MacaronUzumore.SetupTag, "");
                else if(section.Id == "skin") MacaronCore.ClearBundledSkinTexture(m);
                else if(section.Id == MacaronCore.FinishSection) MacaronCore.ResetPatternTexture(m);
            });
            if(section.Id == "shadow") MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(Targets());
        }

        // "⋮" options button placed inside the right end of the Macaron foldout header. The icon is looked up once;
        // the menu is only built when the button is pressed and drops down under the button.
        private static GUIContent menuIcon;
        private static GUIStyle menuButtonStyle;

        private static GUIContent MenuIcon
        {
            get
            {
                if(menuIcon == null)
                {
                    GUIContent builtin = EditorGUIUtility.IconContent("_Menu");
                    menuIcon = builtin != null && builtin.image != null ? new GUIContent(builtin.image) : new GUIContent("⋮");
                    menuIcon.tooltip = "lilMCR";
                }
                return menuIcon;
            }
        }

        private void MenuButton(Rect header)
        {
            if(Event.current.type == EventType.Layout || header.height < 1f) return;
            float size = Mathf.Min(header.height, EditorGUIUtility.singleLineHeight + 2f);
            Rect button = new Rect(header.xMax - size - 2f, header.center.y - size * 0.5f, size, size);
            if(menuButtonStyle == null) menuButtonStyle = GUI.skin.FindStyle("IconButton") ?? EditorStyles.label;
            if(!EditorGUI.DropdownButton(button, MenuIcon, FocusType.Passive, menuButtonStyle)) return;
            BuildMenu().DropDown(button);
        }

        private GenericMenu BuildMenu()
        {
            GenericMenu menu = new GenericMenu();
            // Everyday actions first
            menu.AddItem(new GUIContent(ML.T("複製設定")), false, CopySettings);
            GUIContent paste = new GUIContent(ML.T("貼上設定"));
            if(copiedSettings != null) menu.AddItem(paste, false, PasteSettings);
            else menu.AddDisabledItem(paste);
            menu.AddSeparator(string.Empty);
            // Workflow & maintenance tools
            menu.AddItem(new GUIContent(ML.T("開啟批次設定視窗")), false, MacaronBatchEditor.Open);
            menu.AddItem(new GUIContent(ML.T("重新偵測角色方向（從場景）")), false, DetectAvatarAxis);
            menu.AddSeparator(string.Empty);
            // Preferences
            ML.AddLanguageMenu(menu, "Language/");
            menu.AddSeparator(string.Empty);
            // Resets last, away from the everyday actions
            menu.AddItem(new GUIContent(ML.T("全部重置為預設值")), false, () => ResetAll(false));
            menu.AddItem(new GUIContent(ML.T("全部重置為預設值（連遮罩貼圖一起）")), false, () => ResetAll(true));
            return menu;
        }

        private void ResetAll(bool includeTextures)
        {
            bool keepPcssOnly = false;
            if(currentDepthLocked && currentAvatar != null)
            {
                int choice = EditorUtility.DisplayDialogComplex("lilMCR",
                    ML.T("重置為預設值會開啟深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。"),
                    ML.T("安裝深度光源並套用"),
                    ML.T("取消"),
                    ML.T("僅套用非深度設定（保持純 PCSS）"));
                if(choice == 1) return;
                if(choice == 0) MacaronDepthSource.InstallAndSync(currentAvatar);
                else keepPcssOnly = true;
            }
            EditTargets("Reset lilMCR", m =>
            {
                MacaronCore.ResetToDefaults(m, includeTextures);
                if(keepPcssOnly)
                {
                    if(m.HasProperty("_MCR_OccEnable")) m.SetFloat("_MCR_OccEnable", 0f);
                    if(m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
                    if(m.HasProperty("_MCR_DepthRimEnable")) m.SetFloat("_MCR_DepthRimEnable", 0f);
                }
            });
            MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(Targets());
        }

        // HideAndDontSave objects survive a domain reload as orphans; destroy the snapshot and clear caches before unload.
        [InitializeOnLoadMethod]
        private static void RegisterCopiedSettingsCleanup()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        }

        private static void OnBeforeAssemblyReload()
        {
            ReleaseCopiedSettings();
            InvalidateShaderCache();
        }

        private static void ReleaseCopiedSettings()
        {
            if(copiedSettings != null) UnityEngine.Object.DestroyImmediate(copiedSettings);
            copiedSettings = null;
        }

        private void CopySettings()
        {
            if(activeMaterial == null) return;
            ReleaseCopiedSettings();
            copiedSettings = new Material(activeMaterial) { hideFlags = HideFlags.HideAndDontSave };
        }

        private void PasteSettings()
        {
            Material source = copiedSettings;
            if(source == null || source.shader == null) return;
            bool skipDepthEnable = false;
            if(currentDepthLocked && currentAvatar != null && MacaronCore.UsesDepthFeatures(source))
            {
                int choice = EditorUtility.DisplayDialogComplex("lilMCR",
                    ML.T("貼上的設定包含深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。"),
                    ML.T("安裝深度光源並套用"),
                    ML.T("取消"),
                    ML.T("僅套用非深度設定（保持純 PCSS）"));
                if(choice == 1) return;
                if(choice == 0) MacaronDepthSource.InstallAndSync(currentAvatar);
                else skipDepthEnable = true;
            }
            string[] names = MacaronCore.McrPropertyIndices(source.shader)
                .Select(i => source.shader.GetPropertyName(i))
                .Where(n => !MacaronCore.IsAvatarDataProp(n))      // the avatar axis belongs to each renderer
                .Where(n => !MacaronCore.IsPerMeshProp(n))         // Uzumore Layer Offset belongs to each mesh
                .Where(n => n != "_MCR_IndentAdjActive")           // controlled by the Animator Contact Indent toggle (default 1)
                .ToArray();
            EditTargets("Paste lilMCR Settings", m =>
            {
                foreach(string n in names)
                {
                    if(skipDepthEnable && (n == "_MCR_OccEnable" || n == "_MCR_ShadowEnable" || n == "_MCR_DepthRimEnable")) continue;
                    MacaronCore.CopyProperty(source, m, n);
                }
                if(skipDepthEnable)
                {
                    if(m.HasProperty("_MCR_OccEnable")) m.SetFloat("_MCR_OccEnable", 0f);
                    if(m.HasProperty("_MCR_ShadowEnable")) m.SetFloat("_MCR_ShadowEnable", 0f);
                    if(m.HasProperty("_MCR_DepthRimEnable")) m.SetFloat("_MCR_DepthRimEnable", 0f);
                }
            });
            MacaronLightAdjuster.SyncShadowDirectionDefaultsForMaterials(Targets());
        }

        private void DetectAvatarAxis()
        {
            Material[] targets = Targets();
            if(targets.Length == 0) return;
            Undo.RecordObjects(targets, "Refresh lilMCR Avatar Axis");
            if(MacaronCore.WriteAvatarBasisFromScene(new HashSet<Material>(targets)) == 0)
            {
                EditorUtility.DisplayDialog("lilMCR", ML.T("在目前開啟的場景中找不到使用這個材質的角色。\n請先把角色放進場景再執行。"), "OK");
            }
        }

        //------------------------------------------------------------------------------------------
        // lilToon custom shader template: family-independent shader variant cache.

        protected virtual string TargetShaderFamily => shaderName;
        protected virtual string FallbackShaderFamily => null;
        protected virtual bool CanCacheMissingShaders => true;

        private static readonly Dictionary<string, Shader[]> shaderCache = new Dictionary<string, Shader[]>(StringComparer.Ordinal);
        private static readonly Dictionary<string, bool[]> shaderAttempted = new Dictionary<string, bool[]>(StringComparer.Ordinal);

        public static void InvalidateShaderCache()
        {
            shaderCache.Clear();
            shaderAttempted.Clear();
            Array.Clear(resolvedScratch, 0, resolvedScratch.Length);
            housekeepingCache.Clear();
        }

        private sealed class ShaderCachePostprocessor : AssetPostprocessor
        {
            private static readonly string[] TextureExtensions = { ".png", ".jpg", ".jpeg", ".tga", ".psd", ".exr", ".tif", ".tiff" };

            private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
            {
                if(HasPathWithExtension(importedAssets, ".lilcontainer")
                || HasPathWithExtension(deletedAssets, ".lilcontainer")
                || HasPathWithExtension(movedAssets, ".lilcontainer")
                || HasPathWithExtension(movedFromAssetPaths, ".lilcontainer"))
                {
                    InvalidateShaderCache();
                    return;
                }
                if(HasTexturePath(importedAssets) || HasTexturePath(deletedAssets)
                || HasTexturePath(movedAssets) || HasTexturePath(movedFromAssetPaths))
                {
                    housekeepingCache.Clear();
                }
            }

            private static bool HasPathWithExtension(string[] paths, string ext)
            {
                if(paths == null) return false;
                for(int i = 0; i < paths.Length; i++)
                {
                    string p = paths[i];
                    if(p != null && p.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }

            private static bool HasTexturePath(string[] paths)
            {
                if(paths == null) return false;
                for(int i = 0; i < paths.Length; i++)
                {
                    string p = paths[i];
                    if(string.IsNullOrEmpty(p)) continue;
                    for(int e = 0; e < TextureExtensions.Length; e++)
                    {
                        if(p.EndsWith(TextureExtensions[e], StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                return false;
            }
        }

        private static readonly string[] ShaderFormats =
        {
            "{0}/lilToon",
            "Hidden/{0}/Cutout",
            "Hidden/{0}/Transparent",
            "Hidden/{0}/OnePassTransparent",
            "Hidden/{0}/TwoPassTransparent",
            "Hidden/{0}/OpaqueOutline",
            "Hidden/{0}/CutoutOutline",
            "Hidden/{0}/TransparentOutline",
            "Hidden/{0}/OnePassTransparentOutline",
            "Hidden/{0}/TwoPassTransparentOutline",
            "{0}/[Optional] OutlineOnly/Opaque",
            "{0}/[Optional] OutlineOnly/Cutout",
            "{0}/[Optional] OutlineOnly/Transparent",
            "Hidden/{0}/Tessellation/Opaque",
            "Hidden/{0}/Tessellation/Cutout",
            "Hidden/{0}/Tessellation/Transparent",
            "Hidden/{0}/Tessellation/OnePassTransparent",
            "Hidden/{0}/Tessellation/TwoPassTransparent",
            "Hidden/{0}/Tessellation/OpaqueOutline",
            "Hidden/{0}/Tessellation/CutoutOutline",
            "Hidden/{0}/Tessellation/TransparentOutline",
            "Hidden/{0}/Tessellation/OnePassTransparentOutline",
            "Hidden/{0}/Tessellation/TwoPassTransparentOutline",
            "{0}/lilToonLite",
            "Hidden/{0}/Lite/Cutout",
            "Hidden/{0}/Lite/Transparent",
            "Hidden/{0}/Lite/OnePassTransparent",
            "Hidden/{0}/Lite/TwoPassTransparent",
            "Hidden/{0}/Lite/OpaqueOutline",
            "Hidden/{0}/Lite/CutoutOutline",
            "Hidden/{0}/Lite/TransparentOutline",
            "Hidden/{0}/Lite/OnePassTransparentOutline",
            "Hidden/{0}/Lite/TwoPassTransparentOutline",
            "Hidden/{0}/Refraction",
            "Hidden/{0}/RefractionBlur",
            "Hidden/{0}/Fur",
            "Hidden/{0}/FurCutout",
            "Hidden/{0}/FurTwoPass",
            "{0}/[Optional] FurOnly/Transparent",
            "{0}/[Optional] FurOnly/Cutout",
            "{0}/[Optional] FurOnly/TwoPass",
            "Hidden/{0}/Gem",
            "{0}/[Optional] FakeShadow",
            "{0}/[Optional] Overlay",
            "{0}/[Optional] OverlayOnePass",
            "{0}/[Optional] LiteOverlay",
            "{0}/[Optional] LiteOverlayOnePass",
            "{0}/lilToonMulti",
            "Hidden/{0}/MultiOutline",
            "Hidden/{0}/MultiRefraction",
            "Hidden/{0}/MultiFur",
            "Hidden/{0}/MultiGem",
        };

        private static readonly Shader[] resolvedScratch = new Shader[ShaderFormats.Length];

        protected override void ReplaceToCustomShaders()
        {
            ApplyFamilyToShaderManagerCore(TargetShaderFamily, FallbackShaderFamily, null, this);
        }

        protected static void ApplyFamilyToShaderManager(string family, string fallbackFamily, bool canCacheMissing)
        {
            ApplyFamilyToShaderManagerCore(family, fallbackFamily, canCacheMissing, null);
        }

        private static void ApplyFamilyToShaderManagerCore(string family, string fallbackFamily, bool? canCacheMissingOverride, MacaronInspector owner)
        {
            if(string.IsNullOrEmpty(family)) family = shaderName;
            Shader[] c;
            if(!shaderCache.TryGetValue(family, out c) || c == null || c.Length != ShaderFormats.Length)
            {
                c = new Shader[ShaderFormats.Length];
                shaderCache[family] = c;
            }
            bool[] attempted;
            if(!shaderAttempted.TryGetValue(family, out attempted) || attempted == null || attempted.Length != ShaderFormats.Length)
            {
                attempted = new bool[ShaderFormats.Length];
                shaderAttempted[family] = attempted;
            }
            bool hasFallback = !string.IsNullOrEmpty(fallbackFamily) && !string.Equals(fallbackFamily, family, StringComparison.Ordinal);
            bool? canCacheMissing = canCacheMissingOverride;
            Shader[] s = c;
            bool usingScratch = false;
            for(int i = 0; i < ShaderFormats.Length; i++)
            {
                if(!attempted[i])
                {
                    if(c[i] == null) c[i] = Shader.Find(string.Format(ShaderFormats[i], family));
                    if(c[i] == null)
                    {
                        if(!canCacheMissing.HasValue)
                            canCacheMissing = owner != null ? owner.CanCacheMissingShaders : true;
                        if(canCacheMissing.Value) attempted[i] = true;
                    }
                }
                if(c[i] == null && hasFallback)
                {
                    if(!usingScratch)
                    {
                        Array.Copy(c, resolvedScratch, ShaderFormats.Length);
                        s = resolvedScratch;
                        usingScratch = true;
                    }
                    s[i] = ResolveFallbackSlot(fallbackFamily, i);
                }
                else if(usingScratch)
                {
                    s[i] = c[i];
                }
            }
            AssignShaderManagerSlots(s);
            if(usingScratch) Array.Clear(resolvedScratch, 0, resolvedScratch.Length);
        }

        private static Shader ResolveFallbackSlot(string fallbackFamily, int index)
        {
            Shader[] fb;
            if(!shaderCache.TryGetValue(fallbackFamily, out fb) || fb == null || fb.Length != ShaderFormats.Length)
            {
                fb = new Shader[ShaderFormats.Length];
                shaderCache[fallbackFamily] = fb;
            }
            bool[] fbAttempted;
            if(!shaderAttempted.TryGetValue(fallbackFamily, out fbAttempted) || fbAttempted == null || fbAttempted.Length != ShaderFormats.Length)
            {
                fbAttempted = new bool[ShaderFormats.Length];
                shaderAttempted[fallbackFamily] = fbAttempted;
            }
            if(fb[index] == null && !fbAttempted[index])
            {
                fb[index] = Shader.Find(string.Format(ShaderFormats[index], fallbackFamily));
                if(fb[index] == null) fbAttempted[index] = true;
            }
            return fb[index];
        }

        private static void AssignShaderManagerSlots(Shader[] s)
        {
            lilShaderManager.lts         = s[0];
            lilShaderManager.ltsc        = s[1];
            lilShaderManager.ltst        = s[2];
            lilShaderManager.ltsot       = s[3];
            lilShaderManager.ltstt       = s[4];
            lilShaderManager.ltso        = s[5];
            lilShaderManager.ltsco       = s[6];
            lilShaderManager.ltsto       = s[7];
            lilShaderManager.ltsoto      = s[8];
            lilShaderManager.ltstto      = s[9];
            lilShaderManager.ltsoo       = s[10];
            lilShaderManager.ltscoo      = s[11];
            lilShaderManager.ltstoo      = s[12];
            lilShaderManager.ltstess     = s[13];
            lilShaderManager.ltstessc    = s[14];
            lilShaderManager.ltstesst    = s[15];
            lilShaderManager.ltstessot   = s[16];
            lilShaderManager.ltstesstt   = s[17];
            lilShaderManager.ltstesso    = s[18];
            lilShaderManager.ltstessco   = s[19];
            lilShaderManager.ltstessto   = s[20];
            lilShaderManager.ltstessoto  = s[21];
            lilShaderManager.ltstesstto  = s[22];
            lilShaderManager.ltsl        = s[23];
            lilShaderManager.ltslc       = s[24];
            lilShaderManager.ltslt       = s[25];
            lilShaderManager.ltslot      = s[26];
            lilShaderManager.ltsltt      = s[27];
            lilShaderManager.ltslo       = s[28];
            lilShaderManager.ltslco      = s[29];
            lilShaderManager.ltslto      = s[30];
            lilShaderManager.ltsloto     = s[31];
            lilShaderManager.ltsltto     = s[32];
            lilShaderManager.ltsref      = s[33];
            lilShaderManager.ltsrefb     = s[34];
            lilShaderManager.ltsfur      = s[35];
            lilShaderManager.ltsfurc     = s[36];
            lilShaderManager.ltsfurtwo   = s[37];
            lilShaderManager.ltsfuro     = s[38];
            lilShaderManager.ltsfuroc    = s[39];
            lilShaderManager.ltsfurotwo  = s[40];
            lilShaderManager.ltsgem      = s[41];
            lilShaderManager.ltsfs       = s[42];
            lilShaderManager.ltsover     = s[43];
            lilShaderManager.ltsoover    = s[44];
            lilShaderManager.ltslover    = s[45];
            lilShaderManager.ltsloover   = s[46];
            lilShaderManager.ltsm        = s[47];
            lilShaderManager.ltsmo       = s[48];
            lilShaderManager.ltsmref     = s[49];
            lilShaderManager.ltsmfur     = s[50];
            lilShaderManager.ltsmgem     = s[51];
        }
    }
}
#endif
