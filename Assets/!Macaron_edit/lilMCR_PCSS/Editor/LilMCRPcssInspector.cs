#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using lilMCR.PCSS;
using liltoon_MCR;

namespace lilToon
{
    /// <summary>
    /// Inspector of the PCSS variants ("Macaron/PCSS/..."): Macaron's own inspector (whatever its current version draws),
    /// with the PCSS section added as a child of the Macaron block (after AO / contact shadow).
    /// Rendering mode changes in lilToon's UI pick the PCSS variant of the new shader.
    /// </summary>
    public class LilMCRPcssInspector : MacaronInspector
    {
        private const string Prefix = "_lilMCRPCSS_";
        private const string MasterSwitch = "_MCR_Active";
        private const string SectionId = "pcss";      // folded by default, like the Macaron sections

        private static bool openShadow = true;
        private static bool openAdvanced;
        private static bool openMask = true;
        private const string MaskGeneratorMenu = "Macaron/Mask Generator マスク生成";   // optional lilMCR_MaskGenerator add-on

        private static string cachedPcfLabel;
        private static GUIContent[] cachedModeLabels;
        private static string cachedMaskTitle;
        private static string cachedMaskTip;
        private static GUIContent cachedMaskContent;
        private static string cachedCasterMaskTitle;
        private static string cachedCasterMaskTip;
        private static GUIContent cachedCasterMaskContent;
        private static readonly Dictionary<string, string> FullPropNames = new Dictionary<string, string>();
        private readonly Dictionary<string, MaterialProperty> pcss = new Dictionary<string, MaterialProperty>();

        protected override void LoadCustomProperties(MaterialProperty[] properties, Material material)
        {
            base.LoadCustomProperties(properties, material);
            pcss.Clear();
            foreach(MaterialProperty p in properties)
            {
                if(p != null && p.name.StartsWith(Prefix, System.StringComparison.Ordinal)) pcss[p.name] = p;
            }
        }

        // Drawn inside the Macaron block (MacaronInspector.DrawCustomProperties calls it), so PCSS always stays
        // under the Macaron header, also when more add-on sections are added later.
        protected override void DrawChildSections(Material material)
        {
            base.DrawChildSections(material);
            if(pcss.Count == 0) return;
            if(ChildSectionFoldout(SectionId, "PCSS")) DrawPcss(material);
        }

        protected override string TargetShaderFamily => LilMCRPcssGenerator.PcssShaderName;
        protected override string FallbackShaderFamily => LilMCRPcssGenerator.SourceShaderName;
        protected override bool CanCacheMissingShaders => LilMCRPcssGenerator.CanCacheMissingPcssShaders;

        /// <summary>Points every lilToon shader slot to its cached PCSS variant (with single-slot Macaron fallback).</summary>
        [System.Obsolete("PCSS shaders are resolved directly by MacaronInspector.ReplaceToCustomShaders via family cache.")]
        public static void RemapToPcss()
        {
            ApplyFamilyToShaderManager(
                LilMCRPcssGenerator.PcssShaderName,
                LilMCRPcssGenerator.SourceShaderName,
                LilMCRPcssGenerator.CanCacheMissingPcssShaders);
        }

        //------------------------------------------------------------------------------------------

        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            { "SelfOnly", "僅自身陰影" }, { "ShadowColor", "影子顏色" }, { "AlbedoTint", "沿用底色" }, { "ShadowSaturation", "影子飽和度" }, { "BackShadow", "背光面的影子" }, { "Strength", "影子強度" }, { "PenumbraTint", "半影著色" }, { "PenumbraAlbedo", "半影沿用底色" }, { "PenumbraSaturation", "半影飽和度" }, { "PenumbraColor", "半影顏色（亮側）" }, { "PenumbraColor2", "半影顏色（影側）" }, { "LightSize", "柔和度（光源大小）" },
            { "BlockerRange", "遮擋物搜尋範圍" }, { "Quality", "品質" }, { "MinBlur", "最小模糊" },
            { "NormalBias", "法線偏移" }, { "DepthBias", "深度偏移" }, { "ConeEdge", "光錐邊緣柔和度" }, { "ScreenLOD", "依畫面大小調整品質" },
        };

        private MaterialProperty P(string name)
        {
            string fullName;
            if(!FullPropNames.TryGetValue(name, out fullName))
            {
                fullName = Prefix + name;
                FullPropNames[name] = fullName;
            }
            MaterialProperty p;
            return pcss.TryGetValue(fullName, out p) ? p : null;
        }

        private void Row(string name)
        {
            MaterialProperty p = P(name);
            if(name == "SelfOnly" && p != null)
            {
                EditorGUI.showMixedValue = p.hasMixedValue;
                EditorGUI.BeginChangeCheck();
                bool next = EditorGUILayout.Toggle(PcssText.S("僅自身陰影"), p.floatValue > 0.5f);
                bool changed = EditorGUI.EndChangeCheck();
                EditorGUI.showMixedValue = false;
                if(changed)
                {
                    var materials = new List<Material>();
                    foreach(var target in p.targets) if(target is Material) materials.Add((Material)target);
                    LilMCRPcssSharedShadow.Set(materials, next);
                }
                EditorGUILayout.LabelField(PcssText.S("角色共用：修改此項會同步所有 PCSS 材質。"), EditorStyles.wordWrappedMiniLabel);
                return;
            }
            if(name == "Mode" && p != null)
            {
                // Two buttons: one click switches the shadow type, the sliders below stay as they are.
                int current = Mathf.Clamp(Mathf.RoundToInt(p.floatValue), 0, 1);
                EditorGUI.BeginChangeCheck();
                string pcfLabel = PcssText.S("PCF（輕量）");
                if(cachedModeLabels == null || cachedPcfLabel != pcfLabel)
                {
                    cachedPcfLabel = pcfLabel;
                    cachedModeLabels = new[] { new GUIContent("PCSS"), new GUIContent(pcfLabel) };
                }
                int next = MacaronGUI.TabRow(new GUIContent(PcssText.S("影子類型")), p.hasMixedValue ? -1 : current, cachedModeLabels);
                if(EditorGUI.EndChangeCheck() && next >= 0) p.floatValue = next;
                EditorGUILayout.LabelField(PcssText.S("PCSS：離遮擋物越遠越柔和。PCF：整體同一個柔和度，較省效能。兩種共用同一張陰影貼圖和下面的拉桿。"), EditorStyles.wordWrappedMiniLabel);
                return;
            }
            string zh;
            // PCF has no blocker search: the range is not used there.
            MaterialProperty type = name == "BlockerRange" ? P("Mode") : null;
            using(new EditorGUI.DisabledScope(type != null && !type.hasMixedValue && type.floatValue > 0.5f))
            {
                if(p != null)
                {
                    var label = new GUIContent(Labels.TryGetValue(name, out zh) ? PcssText.S(zh) : p.displayName);
                    MacaronGUI.PropertyRow(m_MaterialEditor, p, label, name == "Quality");
                }
            }
            if(name == "ScreenLOD" && p != null)
                EditorGUILayout.LabelField(PcssText.S("近看時陰影貼圖一格跨過多個像素，寬半影改用少一級的取樣。關閉可保留原本的取樣數。"), EditorStyles.wordWrappedMiniLabel);
            if(name == "DepthBias" && p != null)
                EditorGUILayout.LabelField(PcssText.S("基礎偏移為 0.002 m；此值為額外偏移，0 即使用基礎值。條紋出現時調高，影子分離時調低。"), EditorStyles.wordWrappedMiniLabel);
        }

        // PCSS-only masks: receiver mask (where PCSS shadow appears) and caster mask (where PCSS shadow is cast).
        private void DrawMask()
        {
            MaterialProperty mask = P("Mask");
            MaterialProperty amount = P("MaskAmount");
            if(mask != null)
            {
                string maskTitle = PcssText.S("PCSS 遮罩");
                string maskTip = PcssText.S("白色 = 有 PCSS 影子／黑色 = 沒有 PCSS 影子（R 通道，主貼圖 UV）。");
                if(cachedMaskContent == null || cachedMaskTitle != maskTitle || cachedMaskTip != maskTip)
                {
                    cachedMaskTitle = maskTitle;
                    cachedMaskTip = maskTip;
                    cachedMaskContent = new GUIContent(maskTitle, maskTip);
                }
                m_MaterialEditor.TexturePropertySingleLine(cachedMaskContent, mask, amount);
                EditorGUILayout.LabelField(PcssText.S("只影響 PCSS 影子；lilMCR 的全域遮罩仍會一起套用。可用遮罩生成器的「PCSS 遮罩」生成並自動套用。"), EditorStyles.wordWrappedMiniLabel);
            }
            MaterialProperty casterMask = P("CasterMask");
            MaterialProperty casterAmount = P("CasterMaskAmount");
            if(casterMask != null)
            {
                GUILayout.Space(4f);
                string casterTitle = PcssText.S("PCSS 不產生陰影遮罩");
                string casterTip = PcssText.S("白色 = 產生 PCSS 影子／黑色 = 不產生 PCSS 影子（R 通道，主貼圖 UV）。");
                if(cachedCasterMaskContent == null || cachedCasterMaskTitle != casterTitle || cachedCasterMaskTip != casterTip)
                {
                    cachedCasterMaskTitle = casterTitle;
                    cachedCasterMaskTip = casterTip;
                    cachedCasterMaskContent = new GUIContent(casterTitle, casterTip);
                }
                m_MaterialEditor.TexturePropertySingleLine(cachedCasterMaskContent, casterMask, casterAmount);
                EditorGUILayout.LabelField(PcssText.S("只影響 PCSS 專用光源的落影，不影響 AO、接觸影與其他光源。可用遮罩生成器的「PCSS 不產生陰影遮罩」生成並自動套用。"), EditorStyles.wordWrappedMiniLabel);
            }
            if(mask != null || casterMask != null)
            {
                if(GUILayout.Button(PcssText.S("開啟遮罩生成器")))
                {
                    if(!EditorApplication.ExecuteMenuItem(MaskGeneratorMenu))
                        EditorUtility.DisplayDialog("lilMCR PCSS", PcssText.S("請匯入獨立的 lilMCR_MaskGenerator 資料夾以使用此功能。"), "OK");
                }
            }
        }

        private void DrawPcss(Material material)
        {
            if(pcss.Count == 0) return;

            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = MacaronGUI.WideLabels;
            try
            {
                using(new EditorGUILayout.VerticalScope(boxOuter))
                {
                    // One switch: lilMCR PCSS follows lilMCR's master switch (_MCR_Active).
                    bool disabled = false;
                    bool anyEnabled = false;
                    bool anyDisabled = false;
                    if(m_MaterialEditor != null && m_MaterialEditor.targets != null && m_MaterialEditor.targets.Length > 0)
                    {
                        foreach(Object t in m_MaterialEditor.targets)
                        {
                            if(!(t is Material tm) || !tm.HasProperty(MasterSwitch)) continue;
                            if(tm.GetFloat(MasterSwitch) <= 0.5f) anyDisabled = true;
                            else anyEnabled = true;
                        }
                        disabled = anyDisabled && !anyEnabled;
                    }
                    else
                    {
                        disabled = material.HasProperty(MasterSwitch) && material.GetFloat(MasterSwitch) <= 0.5f;
                    }
                    EditorGUILayout.LabelField("PCSS", customToggleFont);
                    string stateLabel = anyEnabled && anyDisabled
                        ? "開關：跟隨 lilMCR 總開關（部分開啟）"
                        : (disabled ? "開關：跟隨 lilMCR 總開關（目前關閉）" : "開關：跟隨 lilMCR 總開關（目前開啟）");
                    EditorGUILayout.LabelField(PcssText.S(stateLabel), EditorStyles.miniLabel);

                    using(new EditorGUILayout.VerticalScope(boxInner))
                    {
                        MaterialProperty id = P("LightId");
                        MaterialProperty reach = P("Reach");
                        if(id != null && reach != null && !id.hasMixedValue)
                        {
                            EditorGUILayout.LabelField(id.floatValue >= 0.5f
                                ? PcssText.F("專用光源 ID：{0}　範圍：{1:0.00} m", Mathf.RoundToInt(id.floatValue), reach.floatValue)
                                : PcssText.S("這個材質還沒有專用光源（請執行 Setup）。"), EditorStyles.miniLabel);
                        }

                        using(new EditorGUI.DisabledScope(disabled))
                        {
                            openShadow = MacaronGUI.InsetFoldout(openShadow, PcssText.S("影子"));
                            if(openShadow)
                            {
                                EditorGUI.indentLevel++;
                                Row("SelfOnly");
                                Row("Strength");
                                Row("ShadowColor");
                                Row("AlbedoTint");
                                Row("ShadowSaturation");
                                Row("PenumbraTint");
                                Row("PenumbraAlbedo");
                                Row("PenumbraSaturation");
                                Row("PenumbraColor");
                                Row("PenumbraColor2");
                                Row("BackShadow");
                                Row("Mode");
                                Row("LightSize");
                                Row("BlockerRange");
                                Row("Quality");
                                Row("MinBlur");
                                EditorGUI.indentLevel--;
                            }

                            openMask = MacaronGUI.InsetFoldout(openMask, PcssText.S("遮罩"));
                            if(openMask)
                            {
                                EditorGUI.indentLevel++;
                                DrawMask();
                                EditorGUI.indentLevel--;
                            }

                            openAdvanced = MacaronGUI.InsetFoldout(openAdvanced, PcssText.S("進階"));
                            if(openAdvanced)
                            {
                                EditorGUI.indentLevel++;
                                Row("NormalBias");
                                Row("DepthBias");
                                Row("ConeEdge");
                                Row("ScreenLOD");
                                EditorGUI.indentLevel--;
                            }
                        }
                    }
                }
            }
            finally
            {
                EditorGUIUtility.labelWidth = labelWidth;
            }
        }
    }
}
#endif
