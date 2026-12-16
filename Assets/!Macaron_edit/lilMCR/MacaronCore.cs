#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if VRC_SDK_VRCSDK3
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    //==============================================================================================
    // Property table shared by the material Inspector and the Batch Settings window.
    // Default values are NOT written here: they come from lilCustomShaderProperties.lilblock,
    // so there is exactly one place that defines them.
    //==============================================================================================

    // Vec4: four values of a Vector property, one slider each (Batch Settings only; e.g. lilToon _MainTexHSVG).
    public enum MacaronPropKind { Toggle, Slider, Popup, Color, Texture, Direction, Range2, Vec4 }

    public enum MacaronIndentPreset { SoftFace = 0, SoftSkin = 1, SquishyCheek = 2, Cloth = 3 }

    public sealed class MacaronProp
    {
        public string Name;
        public string Label;
        public string Tooltip;
        public MacaronPropKind Kind;
        public string[] Options;
        public float[] Values;
        public bool Advanced;
        public string SubHeader;            // small heading drawn above this row
        public string TextureExtra;         // Texture rows: property drawn on the same line in the Inspector
        public bool InlineExtra;            // this row is drawn as TextureExtra of a texture row (Inspector skips it)
        public string ColorExtra;           // Slider rows: color property drawn on the same line
        public bool ColorInlineExtra;       // this row is drawn as ColorExtra of a slider row (both Inspector & BatchEditor skip it)
        public bool ScaleOffset;            // Texture rows: show Tiling / Offset
        public string SpaceProp;            // Direction rows: the "方向基準" property (null = Contact Shadow's)
        public string[] PairLabels;         // Range2 rows: labels of .x / .y
        public float PairMin, PairMax;      // Range2 rows: slider range of both values
        public string[] VecLabels;          // Vec4 rows: labels of .x / .y / .z / .w
        public float[] VecMin, VecMax;      // Vec4 rows: slider range per value (NaN = plain number field for that value)
        public bool VecLastToggle;          // Vec4 rows: the last value is an on / off switch (lilToon [lilFFFB])
        public bool Hdr;                    // Color rows: HDR color picker (lilToon [lilHDR] colors)
        public bool InverseScale;           // Slider stored as tiling multiplier, displayed inversely as UV scale (1 / tiling)
        public bool Lil;                    // Label / SubHeader / Options are lilToon's own text keys (LilLoc), not Macaron's
        public Func<Func<string, float>, bool> Visible;
        public Func<Func<string, float>, float, bool> OptionHidden;   // Popup rows: options (by value) not offered right now
        public Func<float, float> HiddenAs;                          // a stored hidden value shows as this offered value

        // Label / Tooltip are stored in Traditional Chinese and translated when drawn (MacaronLocalization.cs).
        // The translated GUIContents are kept until the UI language changes, so drawing a row does not allocate.
        private string cachedStamp;
        private GUIContent cachedContent;
        private GUIContent[] cachedOptions;

        private void RefreshCache()
        {
            string now = Lil ? LilLoc.Stamp : ((int)ML.Current).ToString();
            if(cachedContent != null && cachedStamp == now) return;
            cachedStamp = now;
            cachedContent = new GUIContent(Text(Label), ML.T(Tooltip));
            cachedOptions = null;
            choiceLabels = null;
            if(Options != null)
            {
                cachedOptions = new GUIContent[Options.Length];
                for(int i = 0; i < Options.Length; i++) cachedOptions[i] = new GUIContent(Text(Options[i]));
            }
        }

        /// <summary>A label of this row in the current language (lilToon's own text for lilToon rows).</summary>
        public string Text(string key) { return Lil ? LilLoc.T(key) : ML.T(key); }

        public GUIContent Content { get { RefreshCache(); return cachedContent; } }
        public bool IsVisible(Func<string, float> get) { return Visible == null || Visible(get); }

        // Offered options of a Popup row (OptionHidden removes some in the current state). Rebuilt only when the set
        // of offered options or the UI language changes.
        private int choiceMask = -1;
        private GUIContent[] choiceLabels;
        private float[] choiceValues;

        public GUIContent[] Choices(Func<string, float> get, out float[] values)
        {
            RefreshCache();
            if(OptionHidden == null || Values == null || cachedOptions == null)
            {
                values = Values;
                return cachedOptions;
            }
            int mask = 0;
            for(int i = 0; i < Values.Length && i < 31; i++) if(!OptionHidden(get, Values[i])) mask |= 1 << i;
            if(choiceLabels == null || mask != choiceMask)
            {
                var labels = new List<GUIContent>();
                var vals = new List<float>();
                for(int i = 0; i < Values.Length && i < cachedOptions.Length; i++)
                {
                    if(i < 31 && (mask & (1 << i)) == 0) continue;
                    labels.Add(cachedOptions[i]);
                    vals.Add(Values[i]);
                }
                choiceMask = mask;
                choiceLabels = labels.ToArray();
                choiceValues = vals.ToArray();
            }
            values = choiceValues;
            return choiceLabels;
        }

        /// <summary>The value a Popup row shows for a stored value (a hidden option shows as its HiddenAs value).</summary>
        public float ShownValue(float stored, Func<string, float> get)
        {
            return OptionHidden != null && HiddenAs != null && OptionHidden(get, stored) ? HiddenAs(stored) : stored;
        }
    }

    public sealed class MacaronSection
    {
        public string Id;
        public string Title;
        public bool Lil;                    // Title is a lilToon text key (LilLoc)
        public string DisplayTitle { get { return Lil ? LilLoc.T(Title) : ML.T(Title); } }
        public string EnableProp;
        public string Help;
        public List<MacaronProp> Props = new List<MacaronProp>();
    }

    public static class MacaronCore
    {
        public const string ShaderRoot = "Macaron";
        public const string ShaderMain = ShaderRoot + "/lilToon";
        public const string PropPrefix = "_MCR_";
        public const string ConvertedMaterialsDir = "Assets/lilMCR/ConvertedMaterials";
        public const string LegacyConvertedMaterialsDir = "Assets/liltoon_MCR_ConvertedMaterials";
        public const string GeneratedDir = "Assets/lilMCR/Generated";
        public const string LegacyGeneratedDir = "Assets/liltoon_MCR_Generated";
        public const string ConvertedFolder = ConvertedMaterialsDir;
        public const string ConvertedSuffix = "_MCR";
        public const string DepthSourceName = MacaronContainer.LegacyDepthSourceName;   // legacy constant; new code uses MacaronContainer.DepthSourceName
        public const string MenuRoot = "Macaron/";

        /// <summary>True when path lies inside either the current (Assets/lilMCR/ConvertedMaterials) or legacy converted materials directory.</summary>
        public static bool IsConvertedMaterialsPath(string path)
        {
            if(string.IsNullOrEmpty(path)) return false;
            return path.StartsWith(ConvertedMaterialsDir + "/", StringComparison.Ordinal)
                || path.StartsWith(LegacyConvertedMaterialsDir + "/", StringComparison.Ordinal);
        }

        public const string FinishSection = "finishlook";
        internal const string FinishGT7 = "_MCR_FinishGT7";

        internal static bool IsFinishProperty(string name)
        {
            return name == FinishGT7;
        }

        internal static bool SupportsFinish(Material m) { return SupportsFinishProperty(m, FinishGT7); }

        internal static bool SupportsFinishProperty(Material m, string property)
        {
            if(!m || !m.shader || !m.HasProperty(FinishGT7) ||
               UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null ||
               SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 ||
               QualitySettings.activeColorSpace != ColorSpace.Linear) return false;
            switch(m.shader.name.Replace("Macaron/PCSS/", "Macaron/"))
            {
                case "Macaron/lilToon":
                case "Hidden/Macaron/OpaqueOutline":
                case "Hidden/Macaron/Cutout":
                case "Hidden/Macaron/CutoutOutline": return true;
                case "Hidden/Macaron/Transparent":
                case "Hidden/Macaron/TransparentOutline":
                case "Hidden/Macaron/OnePassTransparent":
                case "Hidden/Macaron/OnePassTransparentOutline":
                case "Hidden/Macaron/TwoPassTransparent":
                case "Hidden/Macaron/TwoPassTransparentOutline": return IsFinishProperty(property);
                default: return false;
            }
        }

        public const string PropShadowSpace = "_MCR_ShadowSpace";
        public const string PropShadowDirection = "_MCR_ShadowDirection";
        public static readonly string[] BasisProps = { "_MCR_AvatarBasisX", "_MCR_AvatarBasisY", "_MCR_AvatarBasisZ" };

        // Stored in Traditional Chinese; draw them through ML.T / ML.TA. Must stay above Sections (static init order).
        public static readonly string[] SpaceLabels = { "跟隨角色", "跟隨鏡頭", "世界座標" };
        public static readonly string[] SpaceHelp =
        {
            "從角色正面看的方向。角色轉身、走動時，影子方向跟著角色一起轉，不受世界光源影響。",
            "以畫面為基準：不論從哪個角度看，影子都落在畫面上的同一個方向。",
            "以世界座標 X / Y / Z 為基準（前後 = Z 軸）。"
        };

        public static readonly List<MacaronSection> Sections = BuildSections();

        /// <summary>Standard lilToon settings shown in Batch Settings ("lilToon 標準設定"). These are lilToon's own
        /// properties: the material Inspector never draws them (lilToon does), Macaron's reset / copy / tiers never touch them.</summary>
        public static readonly List<MacaronSection> LilToonSections = BuildLilToonSections();

        //------------------------------------------------------------------------------------------
        // Table

        private static MacaronProp P(string name, string label, MacaronPropKind kind, string tooltip = null)
        {
            return new MacaronProp { Name = name, Label = label, Kind = kind, Tooltip = tooltip };
        }

        private static MacaronProp Popup(string name, string label, string[] options, float[] values, string tooltip = null)
        {
            return new MacaronProp { Name = name, Label = label, Kind = MacaronPropKind.Popup, Options = options, Values = values, Tooltip = tooltip };
        }

        // Two values stored in .x / .y of a Vector property, each drawn as its own slider.
        private static MacaronProp Pair(string name, string label, string labelX, string labelY, float min, float max, string tooltip = null)
        {
            return new MacaronProp
            {
                Name = name, Label = label, Kind = MacaronPropKind.Range2, Tooltip = tooltip,
                PairLabels = new[] { labelX, labelY }, PairMin = min, PairMax = max
            };
        }

        private static MacaronProp Adv(MacaronProp p) { p.Advanced = true; return p; }
        private static MacaronProp When(MacaronProp p, Func<Func<string, float>, bool> visible) { p.Visible = visible; return p; }
        private static MacaronProp HideOptions(MacaronProp p, Func<Func<string, float>, float, bool> hidden, Func<float, float> shownAs)
        {
            p.OptionHidden = hidden;
            p.HiddenAs = shownAs;
            return p;
        }
        private static MacaronProp Head(MacaronProp p, string subHeader) { p.SubHeader = subHeader; return p; }

        // 0 SSAO / 1 Ray March / 2 GTAO / 3 Soft SSAO
        private static int OccMethodOf(Func<string, float> g) { return Mathf.RoundToInt(g("_MCR_OccMethod")); }
        private static bool IsSSAO(Func<string, float> g) { return OccMethodOf(g) == 0; }
        private static bool IsRay(Func<string, float> g) { return OccMethodOf(g) == 1; }
        private static bool IsGTAO(Func<string, float> g) { return OccMethodOf(g) == 2; }
        private static bool IsSoft(Func<string, float> g) { return OccMethodOf(g) == 3; }
        private static bool IsSSAOOrSoft(Func<string, float> g) { return IsSSAO(g) || IsSoft(g); }
        // Settings shared by Ray March and GTAO (Focus, Thickness, scale mode, far tint).
        private static bool IsMetric(Func<string, float> g) { return IsRay(g) || IsGTAO(g); }

        private static List<MacaronSection> BuildSections()
        {
            List<MacaronSection> list = new List<MacaronSection>();

            //--------------------------------------------------------------------------------------
            MacaronSection basic = new MacaronSection { Id = "basic", Title = "基本設定", EnableProp = "_MCR_Active" };
            basic.Props.Add(P("_MCR_Amount", "整體強度", MacaronPropKind.Slider, "遮蔽與接觸陰影的總強度。"));
            // Local Only (mcr_local_only.hlsl, MacaronLocalOnly.cs). A user choice: not part of the quality tiers.
            basic.Props.Add(P("_MCR_LocalOnly", "僅自己可見", MacaronPropKind.Toggle, "開啟後，lilMCR 的所有效果（遮蔽、接觸陰影、埋入、光照調節、世界陰影、PCSS）只在你自己的畫面顯示；其他玩家看到的是沒有 lilMCR 效果的原版 lilToon。需要光照調節器（判斷是不是自己）；沒有光照調節器時連自己也看不到效果。你自己的鏡子與相機會拍到效果。也可以在光照調節器勾選「僅自己可見」加入選單，在遊戲中切換（預設不加入）。"));
            basic.Props.Add(P("_MCR_FloorBrightness", "最低亮度", MacaronPropKind.Slider, "不會比原本顏色的這個比例更暗（0.25 = 最暗到原本的 25%）。避免角色變全黑。"));
            basic.Props.Add(P("_MCR_NormalSmooth", "法線平滑", MacaronPropKind.Slider, "以平滑法線判斷遮蔽，消除沿著多邊形出現的一格一格陰影。通常保持 1。"));
            basic.Props.Add(Adv(Pair("_MCR_FadeDistance", "距離淡出 (m)", "開始", "結束", 0f, 50f, "從「開始」到「結束」之間效果逐漸消失。結束 ≤ 開始 = 不淡出。")));
            basic.Props.Add(Adv(P("_MCR_AlphaAware", "半透明時避開被遮住的部分", MacaronPropKind.Toggle, "半透明材質：被不透明物體擋住的地方不加遮蔽與接觸陰影。")));
            basic.Props.Add(P("_MCR_AlphaShadowCutoff", "半透明陰影門檻", MacaronPropKind.Slider, "半透明材質寫入深度（產生 AO／接觸影）的透明度門檻。低於此值不產生陰影，高於此值以抖動漸進過渡到完全不透明；1 = 僅完全不透明部分產生陰影。"));
            MacaronProp globalMask = Adv(P("_MCR_GlobalMask", "整體遮罩", MacaronPropKind.Texture, "白 = 有效果、黑 = 無效果（R 通道）。"));
            globalMask.TextureExtra = "_MCR_GlobalMaskAmount";
            globalMask.ScaleOffset = true;
            basic.Props.Add(globalMask);
            MacaronProp globalMaskAmount = Adv(P("_MCR_GlobalMaskAmount", "整體遮罩強度", MacaronPropKind.Slider));
            globalMaskAmount.InlineExtra = true;
            basic.Props.Add(globalMaskAmount);
            var casterMask = Adv(P("_MCR_CasterMask", "不產生陰影遮罩", MacaronPropKind.Texture,
                "黑色不產生陰影；白色正常投影。保留角色本身外觀，與接收遮罩分開。世界陰影須建立 / 更新一次。"));
            casterMask.TextureExtra = "_MCR_CasterMaskAmount"; casterMask.ScaleOffset = true;
            basic.Props.Add(casterMask);
            var casterAmount = Adv(P("_MCR_CasterMaskAmount", "不產生陰影遮罩強度", MacaronPropKind.Slider));
            casterAmount.InlineExtra = true; basic.Props.Add(casterAmount);
            list.Add(basic);

            //--------------------------------------------------------------------------------------
            MacaronSection occ = new MacaronSection { Id = "occ", Title = "遮蔽（環境光遮蔽）", EnableProp = "_MCR_OccEnable" };
            occ.Props.Add(Popup("_MCR_OccMethod", "方式", new[] { "SSAO（輕量）", "柔和 SSAO（輕量）", "光線步進 Ray March（高負擔）", "GTAO（高負擔）" }, new[] { 0f, 3f, 1f, 2f },
                "Ray March 效能負擔比 SSAO 高。GTAO 依遮蔽物的角度計算被遮住的比例，陰影柔和且遠近一致。"));
            // "Standard (no 2x2)" only differs from Standard in Ray March (2x2 quad share); SSAO / GTAO do not offer it.
            occ.Props.Add(HideOptions(Popup("_MCR_OccQuality", "品質", new[] { "輕量", "標準", "標準（無 2×2）", "精細", "最高" }, new[] { 0f, 1f, 4f, 2f, 3f },
                "Ray March（DX11）：標準 = 相鄰 2×2 像素各打約一半光線再合併，輕量 = 各約 1/4；輪廓、深度落差、折角處自動完整採樣。標準（無 2×2）= 標準的採樣數但每個像素自己完整計算，不會因合併而模糊。精細、最高不分攤。"),
                (g, v) => Mathf.Approximately(v, OccQualityNo2x2) && !IsRay(g), v => OccQualityStandard));
            occ.Props.Add(When(Adv(P("_MCR_OccScreenLOD", "依畫面大小調整品質", MacaronPropKind.Toggle, "減少看不出差別的採樣：Ray March 範圍在畫面上很小時減少採樣、近看時限制範圍在畫面上的大小。關閉可保留原本的品質與範圍。")), g => !IsSSAO(g)));
            occ.Props.Add(P("_MCR_OccAmount", "濃度", MacaronPropKind.Slider));
            occ.Props.Add(P("_MCR_OccContrast", "對比", MacaronPropKind.Slider, "-1 = 淡的遮蔽也明顯、0 = 不變、1 = 淡的更淡、濃的更濃。"));

            occ.Props.Add(When(P("_MCR_SSAOReach", "範圍 (px)", MacaronPropKind.Slider), IsSSAO));
            // Same control as GTAO's Front Distance (same text, so the translations are shared).
            occ.Props.Add(When(P("_MCR_SSAODepthReach", "前後距離 (m)", MacaronPropKind.Slider,
                "遮蔽物最遠可以離這一點多遠（例如稍微離開臉的頭髮、離開胸口的手）。只影響前後，影子往左右擴張的寬度由「範圍」決定。"), IsSSAO));
            occ.Props.Add(When(Adv(P("_MCR_SSAOBias", "自我遮蔽容許 (m)", MacaronPropKind.Slider,
                "高出平滑表面不到這個距離的部分視為表面本身。出現一格一格的陰影時稍微加大。")), IsSSAO));
            occ.Props.Add(When(P("_MCR_SSAOSpread", "陰影傾向", MacaronPropKind.Slider,
                "0 = 強調輪廓與縫隙、1 = 像落影一樣在突出物下方大片變暗。"), IsSSAO));
            occ.Props.Add(When(Adv(P("_MCR_SSAOEdgeReject", "輪廓抑制", MacaronPropKind.Slider,
                "減弱幾乎側對鏡頭的面（角色外輪廓）上的遮蔽，消除黑色描邊。")), IsSSAOOrSoft));

            // Soft SSAO: same labels / help as the other methods where the control means the same.
            occ.Props.Add(When(P("_MCR_SoftRadius", "範圍 (m)", MacaronPropKind.Slider, "多遠的遮蔽物會影響這一點。"), IsSoft));
            occ.Props.Add(When(P("_MCR_SoftDepthReach", "前後距離 (m)", MacaronPropKind.Slider,
                "遮蔽物最遠可以離這一點多遠（例如稍微離開臉的頭髮、離開胸口的手）。只影響前後，影子往左右擴張的寬度由「範圍」決定。"), IsSoft));
            occ.Props.Add(When(P("_MCR_SoftFocus", "集中度", MacaronPropKind.Slider,
                "0 = 範圍內平均取樣（漸層較寬）、1 = 集中在這一點附近（縫隙較深、外圍較淡）。"), IsSoft));
            occ.Props.Add(When(Adv(P("_MCR_SoftLift", "離面程度", MacaronPropKind.Slider,
                "取樣點離開表面的程度。0 = 貼著表面（彎曲的面會自己變暗）、1 = 只沿著法線方向。")), IsSoft));
            occ.Props.Add(When(Adv(P("_MCR_SoftBias", "自我遮蔽容許 (m)", MacaronPropKind.Slider,
                "高出平滑表面不到這個距離的部分視為表面本身。出現一格一格的陰影時稍微加大。")), IsSoft));
            occ.Props.Add(When(Adv(P("_MCR_SoftClean", "去除自我遮蔽", MacaronPropKind.Slider,
                "0 = 不處理：背向鏡頭轉過去的面會整片淡淡變暗（較柔和）。1 = 只有真正被擋住的地方變暗（較乾淨）。")), IsSoft));

            occ.Props.Add(When(P("_MCR_OccReach", "範圍 (m)", MacaronPropKind.Slider, "多遠的遮蔽物會影響這一點。"), IsRay));
            // GTAO has its own Reach with a smaller range of values (same label and help, so the translations are shared).
            occ.Props.Add(When(P("_MCR_GTAOReach", "範圍 (m)", MacaronPropKind.Slider, "多遠的遮蔽物會影響這一點。"), IsGTAO));
            occ.Props.Add(When(P("_MCR_GTAODepthReach", "前後距離 (m)", MacaronPropKind.Slider,
                "遮蔽物最遠可以離這一點多遠（例如稍微離開臉的頭髮、離開胸口的手）。只影響前後，影子往左右擴張的寬度由「範圍」決定。"), IsGTAO));
            occ.Props.Add(When(P("_MCR_GTAOSoftness", "邊緣漸層", MacaronPropKind.Slider,
                "遮蔽往範圍邊緣淡出的柔和程度。0 = 在範圍邊緣明顯切斷、1 = 從中心開始逐漸變淡。"), IsGTAO));
            occ.Props.Add(When(P("_MCR_GTAOFullSteps", "完整步數（原版）", MacaronPropKind.Toggle,
                "每個方向的取樣步數恢復為原版（輕量 4、標準 6、精細 8、最高 12；關閉時為 3／4／6／8）。能抓到更細的遮蔽物，但 GTAO 負擔約增加為 1.3～1.5 倍。關閉時顆粒幾乎相同。"), IsGTAO));
            occ.Props.Add(When(P("_MCR_GTAOBitmask", "可見度位元遮罩", MacaronPropKind.Toggle,
                "依「遮蔽物厚度」判斷光線能否從遮蔽物後方穿過，細髮絲、手指、衣服邊緣後面不再出現過深的黑邊。取樣數相同，負擔略增。關閉 = 原本的 GTAO。"), IsGTAO));
            occ.Props.Add(When(P("_MCR_OccFocus", "集中度", MacaronPropKind.Slider, "0 = 遠處的遮蔽物也有影響、1 = 只有很近的縫隙變暗。"), IsMetric));
            occ.Props.Add(When(Adv(P("_MCR_OccThickness", "遮蔽物厚度 (m)", MacaronPropKind.Slider)), IsMetric));
            occ.Props.Add(When(Adv(P("_MCR_OccSoftness", "柔和度", MacaronPropKind.Slider, "越大雜訊越少、邊緣越柔和；0 = 最銳利。")), IsRay));
            occ.Props.Add(When(Adv(P("_MCR_OccAngle", "角度範圍 (度)", MacaronPropKind.Slider, "只看法線周圍這個角度內的遮蔽。")), IsRay));
            occ.Props.Add(When(Adv(Popup("_MCR_OccScaleMode", "範圍單位", new[] { "公尺（固定大小）", "畫面（跟隨縮放）" }, new[] { 0f, 1f },
                "畫面：鏡頭拉近（FOV 變小）時範圍跟著放大，在畫面上看起來一樣大。")), IsMetric));
            occ.Props.Add(When(P("_MCR_GTAOWideAmount", "大範圍遮蔽強度", MacaronPropKind.Slider,
                "在「範圍」之外再加一圈較大的柔和遮蔽（例如手臂、頭髮在身體上的大片陰影）。0 = 關閉。"), IsGTAO));
            occ.Props.Add(When(P("_MCR_GTAOWideReach", "大範圍遮蔽範圍 (m)", MacaronPropKind.Slider),
                g => IsGTAO(g) && g("_MCR_GTAOWideAmount") > 0f));

            occ.Props.Add(Head(P("_MCR_OccTintNear", "近處顏色", MacaronPropKind.Color), "顏色"));
            occ.Props.Add(When(P("_MCR_OccTintFar", "遠處顏色", MacaronPropKind.Color, "遮蔽物離得越遠，顏色越接近這個。"), IsMetric));
            occ.Props.Add(P("_MCR_OccAlbedoTint", "帶入底色", MacaronPropKind.Slider, "遮蔽的顏色帶上材質本身的顏色（像縫隙裡的反光），避免變灰。"));
            occ.Props.Add(P("_MCR_OccReflection", "遮蔽反射", MacaronPropKind.Slider, "遮蔽處額外減弱反射、MatCap、邊緣光、亮片。"));
            occ.Props.Add(When(P("_MCR_OccSpecDirectional", "方向性遮蔽反射", MacaronPropKind.Toggle,
                "依遮蔽的方向判斷反射是否被擋住：反射朝向開闊處時保留，朝向遮蔽物時減弱。不增加取樣。關閉 = 原本的方式。"), IsMetric));
            occ.Props.Add(When(P("_MCR_OccLightTint", "擋光處帶影子色", MacaronPropKind.Slider,
                "遮蔽物位於接觸影的光源方向時，遮蔽的顏色往影子顏色靠近。不增加取樣。0 = 關閉。"), IsMetric));
            occ.Props.Add(Adv(P("_MCR_OccNoise", "隨機抖動", MacaronPropKind.Slider)));

            occ.Props.Add(Adv(Popup("_MCR_OccBlend", "合成方式", new[] { "減算", "乘算" }, new[] { 1f, 0f })));
            MacaronProp occMask = Adv(P("_MCR_OccMask", "遮蔽遮罩", MacaronPropKind.Texture, "白 = 有遮蔽、黑 = 無遮蔽（R 通道）。"));
            occMask.TextureExtra = "_MCR_OccMaskAmount";
            occ.Props.Add(occMask);
            MacaronProp occMaskAmount = Adv(P("_MCR_OccMaskAmount", "遮蔽遮罩強度", MacaronPropKind.Slider));
            occMaskAmount.InlineExtra = true;
            occ.Props.Add(occMaskAmount);
            occ.Props.Add(Adv(P("_MCR_OccMaskFlip", "反轉遮蔽遮罩", MacaronPropKind.Toggle)));
            list.Add(occ);

            //--------------------------------------------------------------------------------------
            MacaronSection shadow = new MacaronSection
            {
                Id = "shadow", Title = "接觸陰影（固定方向）", EnableProp = "_MCR_ShadowEnable",
                Help = "使用自己設定的光源方向，不受世界光源影響。其他玩家或物體擋在前面時也不會變黑。"
            };
            shadow.Props.Add(P("_MCR_ShadowIntensity", "濃度", MacaronPropKind.Slider));
            shadow.Props.Add(P("_MCR_ShadowColor", "顏色", MacaronPropKind.Color));
            shadow.Props.Add(P("_MCR_ShadowAlbedoTint", "帶入底色", MacaronPropKind.Slider,
                "0 = 固定陰影顏色、1 = 帶入材質本身的底色色相，避免接觸陰影顯灰髒。"));
            shadow.Props.Add(P("_MCR_ShadowEdgeWarmth", "陰影邊緣飽和色", MacaronPropKind.Slider,
                "在柔和接觸陰影的半影邊緣帶入高飽和底色（需配合柔和度），讓影子落點邊緣貼合物件本身顏色。0 = 關閉。"));
            shadow.Props.Add(Popup(PropShadowSpace, "方向基準", SpaceLabels, new[] { 0f, 1f, 2f }));
            shadow.Props.Add(P(PropShadowDirection, "光源方向", MacaronPropKind.Direction, "點擊或拖曳圓盤設定光從哪裡照過來。影子會落在相反方向。"));
            shadow.Props.Add(P("_MCR_ShadowLength", "影子長度 (m)", MacaronPropKind.Slider));
            shadow.Props.Add(P("_MCR_ShadowSoftness", "柔和度 (度)", MacaronPropKind.Slider, "0 = 銳利，數值越大邊緣越柔和。"));
            shadow.Props.Add(When(P("_MCR_ShadowFromGTAO", "由 GTAO 計算（實驗）", MacaronPropKind.Toggle,
                "遮蔽使用 GTAO 時，把其中一個方向轉向光源，直接用它的結果判斷接觸影，省下接觸影自己的步進。影子長度超過 GTAO 範圍、或光源正對／背對鏡頭時自動改回原本的計算。關閉 = 原本的方式。"), IsGTAO));
            shadow.Props.Add(Popup("_MCR_ShadowQuality", "品質", new[] { "最低", "低", "中", "高", "極高" }, new[] { -1f, 0f, 1f, 2f, 3f },
                "最低：1 條光線、5 步，影子長時會出現分層，適合短影子或遠景。"));
            shadow.Props.Add(Adv(P("_MCR_ShadowScreenLOD", "依畫面大小調整品質", MacaronPropKind.Toggle, "近看時限制影子在畫面上的長度以降低負擔。關閉可保留原本的長度。")));
            shadow.Props.Add(Adv(P("_MCR_ShadowReject", "忽略前方物體距離 (m)", MacaronPropKind.Slider,
                "比這個距離更靠近鏡頭的物體（例如其他玩家）不會投下陰影。")));
            shadow.Props.Add(Adv(P("_MCR_ShadowThickness", "遮蔽物厚度 (m)", MacaronPropKind.Slider)));
            shadow.Props.Add(Adv(Pair("_MCR_ShadowOffset", "起點偏移 (m)", "深度", "法線", 0f, 0.02f, "出現一格一格的自我陰影時稍微加大。")));
            shadow.Props.Add(Adv(P("_MCR_ShadowNormalReject", "背光面排除", MacaronPropKind.Slider)));
            shadow.Props.Add(Adv(P("_MCR_ShadowBackShade", "背光面陰影", MacaronPropKind.Slider, "背對光源的面也加上陰影（像簡單的明暗）。")));
            shadow.Props.Add(Adv(P("_MCR_ShadowJitter", "隨機抖動", MacaronPropKind.Slider)));
            MacaronProp shadowMask = Adv(P("_MCR_ShadowMask", "陰影遮罩", MacaronPropKind.Texture, "白 = 有陰影、黑 = 無陰影（R 通道）。"));
            shadowMask.TextureExtra = "_MCR_ShadowMaskAmount";
            shadow.Props.Add(shadowMask);
            MacaronProp shadowMaskAmount = Adv(P("_MCR_ShadowMaskAmount", "陰影遮罩強度", MacaronPropKind.Slider));
            shadowMaskAmount.InlineExtra = true;
            shadow.Props.Add(shadowMaskAmount);
            list.Add(shadow);

            //--------------------------------------------------------------------------------------
            MacaronSection rim = new MacaronSection
            {
                Id = "rim", Title = "深度輪廓光", EnableProp = "_MCR_DepthRimEnable",
                Help = "利用畫面深度偵測前景與背景的真實邊界，只在幾何分離處產生俐落的邊緣光，避免整顆材質像氣球發光。"
            };
            rim.Props.Add(P("_MCR_DepthRimColor", "輪廓光顏色", MacaronPropKind.Color));
            rim.Props.Add(P("_MCR_DepthRimIntensity", "輪廓光強度", MacaronPropKind.Slider));
            rim.Props.Add(Popup("_MCR_DepthRimDirection", "照射方向",
                new[] { "全輪廓", "朝向光源", "逆光限定" }, new[] { 0f, 1f, 2f },
                "全輪廓：所有前後景交界都會發光；朝向光源：跟隨固定方向光源，只在受光側亮起；逆光限定：僅在背對鏡頭的光線下亮出髮絲與邊緣光暈。"));
            rim.Props.Add(P("_MCR_DepthRimWidth", "輪廓光寬度 (px)", MacaronPropKind.Slider, "邊緣往內偵測深度斷差的像素寬度。"));
            rim.Props.Add(P("_MCR_DepthRimThreshold", "深度斷差門檻 (m)", MacaronPropKind.Slider, "相鄰像素深度差超過此距離才判定為輪廓邊界，避開斜坡面誤觸。"));
            rim.Props.Add(P("_MCR_DepthRimPower", "邊緣收斂", MacaronPropKind.Slider, "越高則輪廓光越貼緊極邊緣；越低則光暈越柔和寬厚。"));
            rim.Props.Add(P("_MCR_DepthRimAlbedoTint", "輪廓光帶入底色", MacaronPropKind.Slider, "讓輪廓光帶入材質本身的色相。"));
            rim.Props.Add(Adv(P("_MCR_DepthRimMaskAmount", "共用遮蔽遮罩強度", MacaronPropKind.Slider, "重複利用遮蔽遮罩貼圖限制輪廓光範圍（0 = 不受遮罩限制）。")));
            list.Add(rim);

            //--------------------------------------------------------------------------------------
            // Uzumore (custom_insert.hlsl, Macaron_UzumoreOS). On / Brightness are part of every quality tier; Reach and
            // Layer Offset are per avatar (MacaronUzumore.Setup: Converter, or Batch Settings when it is turned on).
            MacaronSection uzu = new MacaronSection
            {
                Id = "uzu", Title = "埋入（鏡頭穿入）", EnableProp = "_MCR_UzuEnable",
                Help = "鏡頭（自己或其他玩家）鑽進網格時，把被穿過的表面推回鏡頭前方，就看不到網格內側。預設開啟；轉換器會依角色自動設定推回範圍與圖層間距。"
            };
            uzu.Props.Add(P("_MCR_UzuAmount", "推回範圍 (m)", MacaronPropKind.Slider,
                "鏡頭穿入多深以內的表面會被推回。一般身高的角色約 0.1～0.2。太大時，貼在你背後的玩家視野可能被擋住。"));
            uzu.Props.Add(P("_MCR_UzuBrightness", "埋住時的亮度", MacaronPropKind.Slider, "被推到眼前的表面的亮度（1 = 不變暗）。"));
            uzu.Props.Add(P("_MCR_UzuSelf", "自己的視角也套用", MacaronPropKind.Toggle,
                "預設關閉：只有別人的視角會推回。需要光照調節器（轉換時預設加入）；沒有光照調節器時自己的視角一律推回。"));
            uzu.Props.Add(Adv(P("_MCR_UzuBackReject", "背面不推回", MacaronPropKind.Slider,
                "角色背面的表面不推回，避免擋住貼在你背後的玩家視野。依角色方向判斷。")));
            uzu.Props.Add(Adv(P("_MCR_UzuBias", "圖層間距 (m)", MacaronPropKind.Slider,
                "防止重疊的網格閃爍。越內層設越大，例如頭髮 0.001、衣服 0.0015、身體 0.002（轉換器會自動設定）。")));
            MacaronProp uzuMask = Adv(P("_MCR_UzuMask", "埋入遮罩", MacaronPropKind.Texture, "白 = 有埋入效果（推回）、黑 = 排除（不推回）（R 通道）。可用遮罩生成器製作。"));
            uzuMask.TextureExtra = "_MCR_UzuMaskAmount";
            uzu.Props.Add(uzuMask);
            MacaronProp uzuMaskAmount = Adv(P("_MCR_UzuMaskAmount", "埋入遮罩強度", MacaronPropKind.Slider));
            uzuMaskAmount.InlineExtra = true;
            uzu.Props.Add(uzuMaskAmount);
            list.Add(uzu);

            //--------------------------------------------------------------------------------------
            // Skin (custom_insert.hlsl, Macaron_Skin). Off by default and not part of any quality tier: it is meant for
            // the skin materials only. Turning it on fills an empty detail texture slot (EnsureSkinTexture).
            MacaronSection skin = new MacaronSection
            {
                Id = "skin", Title = "部位細節", EnableProp = "_MCR_SkinEnable",
                Help = "在皮膚、布料、絲襪、皮革、拉絲金屬或頭髮上加上細紋與對應材質的專屬高光。全部由 lilMCR 自己繪製，不會更動材質原本的 lilToon 設定。用「種類」選擇材質預設，建議只開在需要的材質上。"
            };
            skin.Props.Add(Popup(PropSkinKind, "種類",
                new[] { "皮膚", "布料纖維", "黑絲／絲襪", "絲綢／緞面", "針織／毛線", "皮革", "金屬刮痕", "頭髮流線", "自備法線貼圖" },
                new[] { 0f, 1f, 3f, 4f, 5f, 6f, 7f, 8f, 2f },
                "切換時會換成對應的細紋貼圖、獨立高光模型與該種類的起始數值（布料與其他材質不再共用皮膚高光）。自備法線貼圖：把自己的法線貼圖放進「細紋貼圖」時使用，只取凹凸；放入後會自動切到這一項。"));
            skin.Props.Add(P("_MCR_SkinDetail", "細紋強度", MacaronPropKind.Slider, "皮膚紋理與毛孔的凹凸感。0 = 沒有細紋。"));
            skin.Props.Add(P("_MCR_SkinLilNormal", "套用到 lilToon 的反光", MacaronPropKind.Slider, "讓 lilToon 本身的反射、MatCap、邊緣光也跟著細紋起伏。0 = 只有部位細節自己的高光有細紋。"));
            skin.Props.Add(Adv(P("_MCR_SkinWide", "大範圍起伏", MacaronPropKind.Slider, "把同一張貼圖放大、轉個角度再疊一層，讓細紋不會看起來太規律。這一層固定跟著 UV，不受「均勻密度」控制，所以預設是 0。")));
            skin.Props.Add(P("_MCR_SkinEven", "均勻密度", MacaronPropKind.Toggle, "不管 UV 怎麼拉伸（包含形態鍵造成的拉伸），細紋在表面上都保持同樣的大小。會多讀 3 次貼圖。關閉時細紋直接跟著 UV，拉伸的地方紋路也會被拉長。"));
            skin.Props.Add(When(P("_MCR_SkinSize", "細紋大小 (m)", MacaronPropKind.Slider, "一張細紋貼圖在表面上蓋住的寬度。數值越小紋路越細。"), g => g("_MCR_SkinEven") > 0.5f));
            MacaronProp skinUvSize = When(P("_MCR_SkinTiling", "細紋大小 (UV)", MacaronPropKind.Slider, "單張細紋在 UV 空間佔據的相對大小。往左拉變小（更密）、往右拉變大（更疏），與開啟均勻密度時方向一致。"), g => g("_MCR_SkinEven") <= 0.5f);
            skinUvSize.InverseScale = true;
            skin.Props.Add(skinUvSize);
            skin.Props.Add(P("_MCR_SkinSpecular", "高光強度", MacaronPropKind.Slider));
            skin.Props.Add(P("_MCR_SkinSmoothness", "光滑度", MacaronPropKind.Slider, "數值越大高光越小越亮（像出汗或上油），越小越霧面。"));
            skin.Props.Add(P("_MCR_SkinAniso", "各向異性", MacaronPropKind.Slider,
                "0 = 圓形高光；正值沿 U 方向拉長、負值沿 V 方向拉長（黑絲、絲綢、金屬刮痕、頭髮流線）。若方向垂直於預期可切換正負號。"));
            skin.Props.Add(P("_MCR_SkinSpecTint", "高光帶入底色", MacaronPropKind.Slider,
                "讓高光與邊緣柔光帶入材質底色。0 = 中性白光（皮膚／皮革）；布料、絲綢、頭髮可設中段；金屬刮痕建議調高。"));
            skin.Props.Add(P("_MCR_SkinSheen", "邊緣柔光", MacaronPropKind.Slider, "斜看皮膚時邊緣的一層淡淡反光。"));
            skin.Props.Add(P("_MCR_SkinScatter", "透光感", MacaronPropKind.Slider, "明暗交界處的暖色，以及逆光時邊緣的透光。"));
            skin.Props.Add(Adv(P("_MCR_SkinScatterColor", "透光顏色", MacaronPropKind.Color)));
            skin.Props.Add(Head(P("_MCR_SkinCoat", "透明漆強度", MacaronPropKind.Slider, "在表層細紋之上再疊加一層獨立的介電質透明反光膜，適合汗水、唇蜜、漆皮與乳膠。"), "透明漆與濕潤層"));
            skin.Props.Add(When(Adv(P("_MCR_SkinCoatSmoothness", "透明漆光滑度", MacaronPropKind.Slider, "表層透明薄膜的銳利程度；即使底層有毛孔或皮革紋，這層反光依然光滑。")), g => g("_MCR_SkinCoat") > 0.001f));
            skin.Props.Add(When(Adv(P("_MCR_SkinCoatWetDarken", "濕潤深邃度", MacaronPropKind.Slider, "模擬水分或油脂滲入後折射率變化帶來的底色加深與飽滿感。")), g => g("_MCR_SkinCoat") > 0.001f));
            skin.Props.Add(Head(P("_MCR_SkinSheer", "透膚丹數感", MacaronPropKind.Slider, "正視時透出底層膚色與材質，斜看邊緣時漸變為濃郁紗線色；適合黑絲襪、薄紗、絲絨。"), "透膚／丹數邊緣"));
            skin.Props.Add(When(Adv(P("_MCR_SkinSheerColor", "邊緣紗線顏色", MacaronPropKind.Color)), g => g("_MCR_SkinSheer") > 0.001f));
            skin.Props.Add(When(Adv(P("_MCR_SkinSheerPower", "透膚邊緣收斂", MacaronPropKind.Slider, "控制正視透明區域與斜角濃密邊緣的過渡陡峭度。")), g => g("_MCR_SkinSheer") > 0.001f));
            skin.Props.Add(When(P("_MCR_SkinMottle", "膚色斑駁", MacaronPropKind.Slider, "讓膚色有自然的深淺不均、小斑點與淡淡的微血管。"), g => Mathf.Abs(g(PropSkinKind) - 2f) > 0.5f));
            skin.Props.Add(When(Adv(P("_MCR_SkinMottleColor", "斑駁顏色", MacaronPropKind.Color)), g => Mathf.Abs(g(PropSkinKind) - 2f) > 0.5f));
            skin.Props.Add(Adv(P("_MCR_SkinTex", "細紋貼圖", MacaronPropKind.Texture, "RG = 法線、B = 凹陷、A = 顏色變化（低於 0.5 = 斑駁、高於 0.5 = 微血管）。留空時開啟會自動填入內附的貼圖。")));
            MacaronProp skinMask = Adv(P("_MCR_SkinMask", "部位細節遮罩", MacaronPropKind.Texture, "白 = 有部位細節效果、黑 = 排除（R 通道）。可用遮罩生成器製作。"));
            skinMask.TextureExtra = "_MCR_SkinMaskAmount";
            skin.Props.Add(skinMask);
            MacaronProp skinMaskAmount = Adv(P("_MCR_SkinMaskAmount", "部位細節遮罩強度", MacaronPropKind.Slider));
            skinMaskAmount.InlineExtra = true;
            skin.Props.Add(skinMaskAmount);
            list.Add(skin);

            //--------------------------------------------------------------------------------------
            // Skin Press (VRChat Contacts smooth deformation + per-pixel blush & shading)
            MacaronSection indent = new MacaronSection
            {
                Id = "indent", Title = "肌膚按壓凹陷", EnableProp = "_MCR_IndentEnable",
                Help = "透過 VRChat Contacts 即時偵測手指與手掌接觸，在皮膚或布料表面產生平滑凹陷、泛紅與接觸暗影。需於角色加上 MacaronIndent 元件並使用 NDMF 建置。"
            };
            // Basic (6 intuitive controls + inline blush/shadow colors; visual diagram drawn above)
            indent.Props.Add(P("_MCR_IndentMaxDepth", "凹陷深度 (m)", MacaronPropKind.Slider,
                "按下去有多深。臉部建議 0.004~0.006m，身體軟綿部位建議 0.008~0.012m。"));
            indent.Props.Add(P("_MCR_IndentSoftness", "柔軟範圍 (m)", MacaronPropKind.Slider,
                "凹陷擴散多寬、邊緣有多柔和。"));
            indent.Props.Add(P("_MCR_IndentBulge", "周圍擠出", MacaronPropKind.Slider,
                "手指旁邊微微鼓起的肉感。"));
            MacaronProp indentTint = P("_MCR_IndentTintStrength", "按壓泛紅", MacaronPropKind.Slider,
                "受壓處帶出的紅潤或變色程度，右側可選顏色。柔和混合模式會跟隨現場亮度，在暗房不會不自然發亮。");
            indentTint.ColorExtra = "_MCR_IndentTintColor";
            indent.Props.Add(indentTint);
            MacaronProp indentTintColor = P("_MCR_IndentTintColor", "泛紅／變色顏色", MacaronPropKind.Color);
            indentTintColor.ColorInlineExtra = true;
            indent.Props.Add(indentTintColor);
            MacaronProp indentShadow = P("_MCR_IndentShadowIntensity", "接觸陰影", MacaronPropKind.Slider,
                "手指靠近時的乾淨接觸陰影，右側可選陰影色。");
            indentShadow.ColorExtra = "_MCR_IndentShadowColor";
            indent.Props.Add(indentShadow);
            MacaronProp indentShadowColor = P("_MCR_IndentShadowColor", "手部陰影顏色", MacaronPropKind.Color);
            indentShadowColor.ColorInlineExtra = true;
            indent.Props.Add(indentShadowColor);
            MacaronProp indentMask = When(P("_MCR_IndentMask", "排除遮罩", MacaronPropKind.Texture,
                "白 = 可凹陷、黑 = 排除（R 通道）。建議將眼皮與睫毛周圍塗黑排除。"), g => g("_MCR_IndentMaskSource") < 0.5f);
            indentMask.TextureExtra = "_MCR_IndentMaskAmount";
            indent.Props.Add(indentMask);

            // Advanced (expert fine-tuning, folded by default for 100% backward compatibility)
            indent.Props.Add(Adv(Head(P("_MCR_IndentAmount", "凹陷總強度", MacaronPropKind.Slider), "變形細節")));
            indent.Props.Add(Adv(P("_MCR_IndentSharpness", "凹陷曲線軟硬", MacaronPropKind.Slider,
                "小於 1 較圓潤平緩（適合臉頰），大於 1 較集中俐落（適合布料）。")));
            indent.Props.Add(Adv(P("_MCR_IndentSideSquish", "橫向擠壓展開", MacaronPropKind.Slider,
                "被壓處外圍順著表面橫向微微推開，呈現柔軟肉感。")));
            indent.Props.Add(Adv(P("_MCR_IndentNormalStrength", "法線變形強度", MacaronPropKind.Slider,
                "控制凹陷內側的光影折角，調低可避免卡通賽璐璐陰影過銳或生硬破面。")));
            indent.Props.Add(Adv(P("_MCR_IndentBackFade", "薄片／背面防穿透", MacaronPropKind.Slider,
                "衰減背面與側邊法線方向的位移，避免眼皮、睫毛或薄層衣物在擠壓時反穿破圖。")));

            indent.Props.Add(Adv(Head(Popup("_MCR_IndentTintBlend", "泛紅混合模式", new[] { "柔和混合", "色彩相乘", "柔光提暖" }, new[] { 0f, 1f, 2f }), "泛紅細節")));
            indent.Props.Add(Adv(P("_MCR_IndentTintFalloff", "泛紅範圍柔和度", MacaronPropKind.Slider)));

            indent.Props.Add(Adv(Head(P("_MCR_IndentCreaseStrength", "凹陷立體陰影", MacaronPropKind.Slider,
                "在凹陷邊緣與谷底加上乾淨柔和的微陰影，強調按壓立體感。"), "陰影細節")));
            indent.Props.Add(Adv(P("_MCR_IndentCreaseColor", "立體陰影顏色", MacaronPropKind.Color)));
            indent.Props.Add(Adv(P("_MCR_IndentShadowAlbedoTint", "陰影帶入底色", MacaronPropKind.Slider,
                "讓凹陷陰影融合材質原本底色，呈現乾淨通透的膚色加深而非灰黑髒污。")));
            indent.Props.Add(Adv(P("_MCR_IndentShadowSoftness", "手部陰影範圍", MacaronPropKind.Slider)));
            indent.Props.Add(Adv(P("_MCR_IndentShadowFalloff", "手部陰影柔和度", MacaronPropKind.Slider)));

            indent.Props.Add(Adv(Head(P("_MCR_IndentRadiusScale", "手指半徑倍率", MacaronPropKind.Slider), "手部大小與遮罩")));
            indent.Props.Add(Adv(P("_MCR_IndentPalmScale", "手掌大小倍率", MacaronPropKind.Slider)));
            indent.Props.Add(Adv(P("_MCR_IndentExcludeOwnHands", "避免自己的手壓扁自己", MacaronPropKind.Toggle)));
            indent.Props.Add(Adv(Popup("_MCR_IndentMaskSource", "遮罩來源", new[] { "專用遮罩貼圖", "共用整體遮罩 G 通道" }, new[] { 0f, 1f })));
            MacaronProp indentMaskAmount = Adv(P("_MCR_IndentMaskAmount", "凹陷遮罩強度", MacaronPropKind.Slider));
            indentMaskAmount.InlineExtra = true;
            indent.Props.Add(indentMaskAmount);
            indent.Props.Add(Adv(P("_MCR_IndentCustomRadius", "自訂接觸半徑 (m)", MacaronPropKind.Slider)));
            indent.Props.Add(Adv(P("_MCR_IndentCustomHeight", "自訂接觸高度 (m)", MacaronPropKind.Slider)));
            list.Add(indent);

            var finish = new MacaronSection { Id = FinishSection, Title = "其他" };
            finish.Props.Add(P(FinishGT7, "GT7（材質 SDR）", MacaronPropKind.Slider, "以中灰校正的 GT7 材質色調映射。支援一般透明，保持 Alpha，不修改世界後製。"));
            list.Add(finish);

            return list;
        }

        private static MacaronProp Hdr(MacaronProp p) { p.Hdr = true; return p; }

        // lilToon property names / ranges follow lilToon's lts.shader, labels are lilToon's own text keys (LilLoc), in the
        // order of lilToon's Inspector. A material whose shader lacks a property (Lite, Fur, Gem ...) is skipped for it.
        private static MacaronProp L(string name, string key, MacaronPropKind kind, string tooltip = null)
        {
            return new MacaronProp { Name = name, Label = key, Kind = kind, Tooltip = tooltip, Lil = true };
        }

        private static MacaronProp LPopup(string name, string key, string[] optionKeys, float[] values)
        {
            return new MacaronProp { Name = name, Label = key, Kind = MacaronPropKind.Popup, Options = optionKeys, Values = values, Lil = true };
        }

        private static MacaronProp LVec(string name, string key, string[] labelKeys, float[] min = null, float[] max = null)
        {
            return new MacaronProp { Name = name, Label = key, Kind = MacaronPropKind.Vec4, VecLabels = labelKeys, VecMin = min, VecMax = max, Lil = true };
        }

        private static MacaronSection LSection(string id, string titleKey, string enableProp = null, string help = null)
        {
            return new MacaronSection { Id = id, Title = titleKey, Lil = true, EnableProp = enableProp, Help = help };
        }

        private static bool ShadowMask(Func<string, float> g, int type) { return Mathf.RoundToInt(g("_ShadowMaskType")) == type; }

        // One lilToon MatCap block ("_MatCap" or "_MatCap2nd" prefix). Lite materials only have part of it; the rest is skipped.
        private static MacaronSection LMatCap(string id, string titleKey, string enableProp, string p)
        {
            MacaronSection s = LSection(id, titleKey, enableProp);
            s.Props.Add(Hdr(L(p + "Color", "sColor", MacaronPropKind.Color)));
            s.Props.Add(L(p + "Tex", "sMatCap+ (+sTexture+)", MacaronPropKind.Texture));
            s.Props.Add(L(p + "MainStrength", "sMainColorPower", MacaronPropKind.Slider));
            s.Props.Add(L(p + "NormalStrength", "sNormalStrength", MacaronPropKind.Slider));
            s.Props.Add(L(p + "BlendMask", "sMask", MacaronPropKind.Texture));
            s.Props.Add(L(p + "Blend", "sMask+ +sStrength", MacaronPropKind.Slider));
            s.Props.Add(L(p + "EnableLighting", "sEnableLighting", MacaronPropKind.Slider));
            s.Props.Add(L(p + "ShadowMask", "sShadowMask", MacaronPropKind.Slider));
            s.Props.Add(L(p + "BackfaceMask", "sBackfaceMask", MacaronPropKind.Toggle));
            s.Props.Add(L(p + "Lod", "sBlur", MacaronPropKind.Slider));
            s.Props.Add(LPopup(p + "BlendMode", "sBlendMode", new[] { "sBlendModeNormal", "sBlendModeAdd", "sBlendModeScreen", "sBlendModeMul" }, new[] { 0f, 1f, 2f, 3f }));
            // Less used options open under "Advanced".
            s.Props.Add(Adv(L(p + "ApplyTransparency", "sApplyTransparency", MacaronPropKind.Toggle)));
            s.Props.Add(Adv(LVec(p + "BlendUV1", "sBlendUV1", new[] { "X", "Y" }, new[] { 0f, 0f }, new[] { 1f, 1f })));
            s.Props.Add(Adv(L(p + "ZRotCancel", "sMatCapZRotCancel", MacaronPropKind.Toggle)));
            s.Props.Add(Adv(L(p + "Perspective", "sFixPerspective", MacaronPropKind.Toggle)));
            s.Props.Add(Adv(L(p + "VRParallaxStrength", "sVRParallaxStrength", MacaronPropKind.Slider)));
            s.Props.Add(Adv(L(p + "CustomNormal", "sMatCapCustomNormal", MacaronPropKind.Toggle)));
            string custom = p + "CustomNormal";
            s.Props.Add(When(Adv(L(p + "BumpMap", "sNormalMap", MacaronPropKind.Texture)), g => g(custom) > 0.5f));
            s.Props.Add(When(Adv(L(p + "BumpScale", "sNormalMap+ (+sStrength+)", MacaronPropKind.Slider)), g => g(custom) > 0.5f));
            return s;
        }

        private static List<MacaronSection> BuildLilToonSections()
        {
            List<MacaronSection> list = new List<MacaronSection>();

            MacaronSection light = LSection("lil_light", "sLightingSettings");
            light.Props.Add(L("_LightMinLimit", "sLightMinLimit", MacaronPropKind.Slider));
            light.Props.Add(L("_LightMaxLimit", "sLightMaxLimit", MacaronPropKind.Slider));
            light.Props.Add(L("_MonochromeLighting", "sMonochromeLighting", MacaronPropKind.Slider));
            light.Props.Add(L("_AsUnlit", "sAsUnlit", MacaronPropKind.Slider));
            light.Props.Add(L("_VertexLightStrength", "sVertexLightStrength", MacaronPropKind.Slider));
            light.Props.Add(Adv(L("_lilDirectionalLightStrength", "sDirectionalLightStrength", MacaronPropKind.Slider)));
            light.Props.Add(Adv(L("_BeforeExposureLimit", "sBeforeExposureLimit", MacaronPropKind.Slider)));
            list.Add(light);

            // Shadow: every option of lilToon's shadow block.
            MacaronSection shadow = LSection("lil_shadow", "sShadowSetting", "_UseShadow");
            shadow.Props.Add(LPopup("_ShadowMaskType", "sMaskType", new[] { "sStrength", "sFlat", "SDF" }, new[] { 0f, 1f, 2f }));
            shadow.Props.Add(L("_ShadowStrengthMask", "sStrengthMask", MacaronPropKind.Texture));
            shadow.Props.Add(L("_ShadowStrengthMaskLOD", "LOD", MacaronPropKind.Slider));
            shadow.Props.Add(When(L("_ShadowFlatBorder", "sBorder", MacaronPropKind.Slider), g => ShadowMask(g, 1)));
            shadow.Props.Add(When(L("_ShadowFlatBlur", "sBlur", MacaronPropKind.Slider), g => !ShadowMask(g, 0)));
            shadow.Props.Add(L("_ShadowStrength", "sStrength", MacaronPropKind.Slider));
            shadow.Props.Add(Head(LPopup("_ShadowColorType", "sColorType", new[] { "sColorTypeNormal", "sColorTypeLUT" }, new[] { 0f, 1f }), "sShadow1stColor"));
            shadow.Props.Add(L("_ShadowColor", "sShadow1stColor", MacaronPropKind.Color));
            shadow.Props.Add(L("_ShadowColorTex", "sShadow1stColor+ (+sTexture+)", MacaronPropKind.Texture));
            shadow.Props.Add(L("_ShadowBorder", "sBorder", MacaronPropKind.Slider));
            shadow.Props.Add(L("_ShadowBlur", "sBlur", MacaronPropKind.Slider));
            shadow.Props.Add(L("_ShadowNormalStrength", "sNormalStrength", MacaronPropKind.Slider));
            shadow.Props.Add(L("_ShadowReceive", "sReceiveShadow", MacaronPropKind.Slider));

            shadow.Props.Add(Head(L("_Shadow2ndColor", "sShadow2ndColor", MacaronPropKind.Color), "sShadow2ndColor"));
            shadow.Props.Add(L("_Shadow2ndColorTex", "sShadow2ndColor+ (+sTexture+)", MacaronPropKind.Texture));
            shadow.Props.Add(L("_Shadow2ndBorder", "sBorder", MacaronPropKind.Slider));
            shadow.Props.Add(L("_Shadow2ndBlur", "sBlur", MacaronPropKind.Slider));
            shadow.Props.Add(L("_Shadow2ndNormalStrength", "sNormalStrength", MacaronPropKind.Slider));
            shadow.Props.Add(L("_Shadow2ndReceive", "sReceiveShadow", MacaronPropKind.Slider));

            shadow.Props.Add(Head(L("_Shadow3rdColor", "sShadow3rdColor", MacaronPropKind.Color), "sShadow3rdColor"));
            shadow.Props.Add(L("_Shadow3rdColorTex", "sShadow3rdColor+ (+sTexture+)", MacaronPropKind.Texture));
            shadow.Props.Add(L("_Shadow3rdBorder", "sBorder", MacaronPropKind.Slider));
            shadow.Props.Add(L("_Shadow3rdBlur", "sBlur", MacaronPropKind.Slider));
            shadow.Props.Add(L("_Shadow3rdNormalStrength", "sNormalStrength", MacaronPropKind.Slider));
            shadow.Props.Add(L("_Shadow3rdReceive", "sReceiveShadow", MacaronPropKind.Slider));

            shadow.Props.Add(Head(L("_ShadowBorderColor", "sShadowBorderColor", MacaronPropKind.Color), "sShadowBorderColor"));
            shadow.Props.Add(L("_ShadowBorderRange", "sShadowBorderRange", MacaronPropKind.Slider));
            shadow.Props.Add(Head(L("_ShadowMainStrength", "sContrast", MacaronPropKind.Slider), "sShadow"));
            shadow.Props.Add(L("_ShadowEnvStrength", "sShadowEnvStrength", MacaronPropKind.Slider));
            shadow.Props.Add(L("_lilShadowCasterBias", "Shadow Caster Bias", MacaronPropKind.Slider));
            shadow.Props.Add(Head(L("_ShadowBlurMask", "sBlurMask", MacaronPropKind.Texture), "sBlurMask"));
            shadow.Props.Add(L("_ShadowBlurMaskLOD", "LOD", MacaronPropKind.Slider));
            shadow.Props.Add(Head(L("_ShadowBorderMask", "AO Map", MacaronPropKind.Texture), "AO Map"));
            shadow.Props.Add(L("_ShadowBorderMaskLOD", "LOD", MacaronPropKind.Slider));
            shadow.Props.Add(L("_ShadowPostAO", "sIgnoreBorderProperties", MacaronPropKind.Toggle));
            shadow.Props.Add(LVec("_ShadowAOShift", "AO Map", new[] { "1st Scale", "1st Offset", "2nd Scale", "2nd Offset" }));
            shadow.Props.Add(LVec("_ShadowAOShift2", "AO Map", new[] { "3rd Scale", "3rd Offset" }));
            // 2nd / 3rd shadow and the less used options open under "Advanced", like lilToon keeps them further down.
            for(int i = 0; i < shadow.Props.Count; i++)
            {
                string n = shadow.Props[i].Name;
                if(n.StartsWith("_Shadow2nd") || n.StartsWith("_Shadow3rd") || n.StartsWith("_ShadowBorderColor") || n == "_ShadowBorderRange"
                    || n.StartsWith("_ShadowBlurMask") || n.StartsWith("_ShadowBorderMask") || n.StartsWith("_ShadowAOShift")
                    || n == "_ShadowPostAO" || n == "_lilShadowCasterBias" || n == "_ShadowStrengthMaskLOD")
                    shadow.Props[i].Advanced = true;
            }
            list.Add(shadow);

            MacaronSection rimShade = LSection("lil_rimshade", "RimShade", "_UseRimShade");
            rimShade.Props.Add(L("_RimShadeColor", "sColor", MacaronPropKind.Color));
            rimShade.Props.Add(L("_RimShadeMask", "sMask", MacaronPropKind.Texture));
            rimShade.Props.Add(L("_RimShadeNormalStrength", "sNormalStrength", MacaronPropKind.Slider));
            rimShade.Props.Add(L("_RimShadeBorder", "sBorder", MacaronPropKind.Slider));
            rimShade.Props.Add(L("_RimShadeBlur", "sBlur", MacaronPropKind.Slider));
            rimShade.Props.Add(L("_RimShadeFresnelPower", "sFresnelPower", MacaronPropKind.Slider));
            list.Add(rimShade);

            // MatCap 1st / 2nd: lilToon's MatCap block, same rows and order as its Inspector.
            list.Add(LMatCap("lil_matcap", "sMatCap", "_UseMatCap", "_MatCap"));
            list.Add(LMatCap("lil_matcap2nd", "sMatCap2nd", "_UseMatCap2nd", "_MatCap2nd"));

            MacaronSection rim = LSection("lil_rim", "sRimLight", "_UseRim");
            rim.Props.Add(Hdr(L("_RimColor", "sColor", MacaronPropKind.Color)));
            rim.Props.Add(L("_RimBorder", "sBorder", MacaronPropKind.Slider));
            rim.Props.Add(L("_RimBlur", "sBlur", MacaronPropKind.Slider));
            rim.Props.Add(L("_RimFresnelPower", "sFresnelPower", MacaronPropKind.Slider));
            rim.Props.Add(L("_RimEnableLighting", "sEnableLighting", MacaronPropKind.Slider));
            list.Add(rim);

            MacaronSection backlight = LSection("lil_backlight", "sBacklight", "_UseBacklight");
            backlight.Props.Add(Hdr(L("_BacklightColor", "sColor", MacaronPropKind.Color)));
            backlight.Props.Add(L("_BacklightBorder", "sBorder", MacaronPropKind.Slider));
            backlight.Props.Add(L("_BacklightBlur", "sBlur", MacaronPropKind.Slider));
            list.Add(backlight);

            MacaronSection outline = LSection("lil_outline", "sOutline", null, "只會套用到有輪廓線的材質。");
            outline.Props.Add(Hdr(L("_OutlineColor", "sColor", MacaronPropKind.Color)));
            outline.Props.Add(L("_OutlineWidth", "sWidth", MacaronPropKind.Slider));
            outline.Props.Add(L("_OutlineEnableLighting", "sEnableLighting", MacaronPropKind.Slider));
            list.Add(outline);

            // Distance Fade: lilToon's block (not drawn by lilToon for Gem; Gem materials are skipped by its Inspector only).
            MacaronSection fade = LSection("lil_distancefade", "sDistanceFade");
            fade.Props.Add(Hdr(L("_DistanceFadeColor", "sColor", MacaronPropKind.Color)));
            MacaronProp fadeSettings = LVec("_DistanceFade", "sDistanceFade", new[] { "sStartDistance", "sEndDistance", "sStrength", "sBackfaceForceShadow" },
                new[] { float.NaN, float.NaN, 0f, 0f }, new[] { float.NaN, float.NaN, 1f, 1f });
            fadeSettings.VecLastToggle = true;
            fade.Props.Add(fadeSettings);
            fade.Props.Add(LPopup("_DistanceFadeMode", "Mode", new[] { "sVertex", "sDissolveModePosition" }, new[] { 0f, 1f }));
            fade.Props.Add(Head(Hdr(L("_DistanceFadeRimColor", "sColor", MacaronPropKind.Color)), "sRimLight"));
            fade.Props.Add(L("_DistanceFadeRimFresnelPower", "sFresnelPower", MacaronPropKind.Slider));
            list.Add(fade);

            MacaronSection color = LSection("lil_color", "sColorAdjust");
            color.Props.Add(LVec("_MainTexHSVG", "sColorAdjust", new[] { "sHue", "sSaturation", "sValue", "sGamma" },
                new[] { -0.5f, 0f, 0f, 0.01f }, new[] { 0.5f, 2f, 2f, 2f }));
            list.Add(color);

            return list;
        }

        /// <summary>Every property name used by LilToonSections (enable switches included).</summary>
        public static IEnumerable<string> LilToonPropertyNames()
        {
            foreach(MacaronSection s in LilToonSections)
            {
                if(s.EnableProp != null) yield return s.EnableProp;
                foreach(MacaronProp p in s.Props) yield return p.Name;
            }
        }

        /// <summary>Any lilToon-based material (lilToon itself, Macaron and other lilToon custom shaders).</summary>
        public static bool IsLilToonMaterial(Material m)
        {
            return m != null && m.shader != null && m.HasProperty("_lilToonVersion");
        }

        //------------------------------------------------------------------------------------------
        // Shader helpers

        public static Shader MainShader { get { return Shader.Find(ShaderMain); } }

        public static bool IsMacaronShader(Shader shader)
        {
            if(shader == null) return false;
            // "Macaron/lilToon" and the hidden variants "Hidden/Macaron/..."
            string n = shader.name;
            return n.StartsWith(ShaderRoot + "/", StringComparison.Ordinal) || n.StartsWith("Hidden/" + ShaderRoot + "/", StringComparison.Ordinal);
        }

        public static bool IsMacaronMaterial(Material m)
        {
            return m != null && IsMacaronShader(m.shader);
        }

        public static bool IsBasisProp(string name)
        {
            return Array.IndexOf(BasisProps, name) >= 0;
        }

        /// <summary>Per-avatar data written by the tools: never reset, copied or batch-edited.</summary>
        public static bool IsAvatarDataProp(string name)
        {
            // _MCR_UzuIsLocal: animated by the IsLocal layer (Uzumore, Local Only), its stored value must stay 0.
            return IsBasisProp(name) || name == "_MCR_WorldCapture" || name == "_MCR_UzuIsLocal";
        }

        /// <summary>Set per mesh (Uzumore Layer Offset: inner meshes larger): editable, but never copied from one material
        /// to another (Copy / Paste settings, "Apply all settings of this material").</summary>
        public static bool IsPerMeshProp(string name)
        {
            return name == "_MCR_UzuBias";
        }

        //------------------------------------------------------------------------------------------
        // World capture pass (MCR_WORLD_CAPTURE, LightMode "Always")
        //
        // The pass is submitted for every camera that sees the material, even though it only draws inside this
        // avatar's own world-shadow capture (_MCR_WorldCapture.w = capture key). Materials without a capture key
        // switch it off per material. Material.SetShaderPassEnabled works by LightMode, so this is only done
        // when the capture pass is the shader's single "Always" pass; otherwise the pass stays on (safe default).
        // The capture key is static per material (never animated), so the pass state is derived from it.

        public const string CaptureLightMode = "Always";
        public const string CapturePassName = "MCR_WORLD_CAPTURE";
        // Not cached: lilToon regenerates the shader in place, and a pass scan is a few iterations.
        private static readonly HashSet<string> warnedAlways = new HashSet<string>();

        /// <summary>True when the capture pass is the only "Always" pass of the shader (safe to toggle by LightMode).</summary>
        public static bool CapturePassToggleable(Material m)
        {
            Shader shader = m == null ? null : m.shader;
            if(shader == null) return false;
            bool result;
#if UNITY_2021_2_OR_NEWER
            int always = 0;
            bool hasCapture = false;
            var lightMode = new ShaderTagId("LightMode");
            for(int i = 0; i < shader.passCount; i++)
            {
                if(shader.FindPassTagValue(i, lightMode).name != CaptureLightMode) continue;
                always++;
                hasCapture |= m.GetPassName(i) == CapturePassName;
            }
            result = always == 1 && hasCapture;
            if(always > 1 && warnedAlways.Add(shader.name))
                Debug.LogWarning("[lilMCR] " + shader.name + ": more than one \"Always\" pass; the world capture pass is left enabled.");
#else
            result = false;
#endif
            return result;
        }

        // Skin: the detail texture shipped with lilMCR (Textures/MCR_SkinDetail.png).
        public const string SkinTexGuid = "c3a1f0d2b7e44c6f9a58d1e2037b64aa";

        // Cloth fiber: plain weave (Textures/MCR_ClothDetail.png), same channel layout as the skin texture.
        public const string ClothTexGuid = "d4b2e1c3a8f55d70ab69e2f3148c75bb";

        // Dedicated per-kind detail textures (RG normal, B cavity, A variation):
        //   Stocking / Silk / Knit: packed from Poly Haven CC0 scans (cotton_jersey, crepe_satin, knitted_fleece).
        //   Leather / Brushed Metal: packed from ambientCG CC0 scans (Leather026, Metal009 + scratches).
        //   Hair Strand: procedural seamless multi-lock strand detail texture.
        public const string StockingTexGuid     = "a1c3e5f7091b42d48e6a2c4d8f01b2c3";
        public const string SilkTexGuid         = "b2d4f6a8102c43e59f7b3d5e9a12c3d4";
        public const string KnitTexGuid         = "c3e5a7b9213d44f6a08c4e6fab23d4e5";
        public const string LeatherTexGuid      = "d4f6b8ca324e45a7b19d5f70bc34e5f6";
        public const string BrushedMetalTexGuid = "e5a7c9db435f46b8c2ae6081cd45f6a7";
        public const string HairTexGuid         = "f6b8daec546047c9d3bf7192de56a7b8";

        public const string PropSkinKind = "_MCR_SkinKind";

        private static readonly Dictionary<string, float> BundledSkinKindByGuid = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { SkinTexGuid, 0f },
            { ClothTexGuid, 1f },
            { StockingTexGuid, 3f },
            { SilkTexGuid, 4f },
            { KnitTexGuid, 5f },
            { LeatherTexGuid, 6f },
            { BrushedMetalTexGuid, 7f },
            { HairTexGuid, 8f },
        };

        private static bool IsBundledSkinTexture(Texture t)
        {
            if(t == null) return false;
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(t));
            return !string.IsNullOrEmpty(guid) && BundledSkinKindByGuid.ContainsKey(guid);
        }

        /// <summary>Clears _MCR_SkinTex when it holds one of lilMCR's bundled detail textures (preserving custom user textures).</summary>
        public static void ClearBundledSkinTexture(Material m)
        {
            if(m == null || !m.HasProperty("_MCR_SkinTex")) return;
            if(IsBundledSkinTexture(m.GetTexture("_MCR_SkinTex"))) m.SetTexture("_MCR_SkinTex", null);
        }

        private static bool IsNormalMapAsset(Texture t)
        {
            if(t == null) return false;
            TextureImporter importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;
            return importer != null && importer.textureType == TextureImporterType.NormalMap;
        }

        private static bool IsCustomNormalKind(float kind)
        {
            return Mathf.Abs(kind - 2f) < 0.5f;
        }

        private static string SkinKindTexGuid(Material m)
        {
            int kind = m.HasProperty(PropSkinKind) ? Mathf.RoundToInt(m.GetFloat(PropSkinKind)) : 0;
            SkinKindPreset p;
            return SkinKindPresets.TryGetValue(kind, out p) ? p.TexGuid : SkinTexGuid;
        }

        private struct SkinKindPreset
        {
            public string TexGuid;
            public float Detail, LilNormal, Even, Size, Tiling, Wide, Specular, Smoothness, Aniso, SpecTint, Sheen, Scatter, Coat, CoatSmooth, CoatWet, Sheer, SheerPower, Mottle;
            public Color MottleColor, SheerColor;
        }

        private static readonly Dictionary<int, SkinKindPreset> SkinKindPresets = new Dictionary<int, SkinKindPreset>
        {
            // 0: Skin
            { 0, new SkinKindPreset { TexGuid = SkinTexGuid, Detail = 1.0f, LilNormal = 1.0f, Even = 1f, Size = 0.04f, Tiling = 30f, Wide = 0f, Specular = 1.5f, Smoothness = 0.5f, Aniso = 0f, SpecTint = 0f, Sheen = 0.3f, Scatter = 0.5f, Coat = 0f, CoatSmooth = 0.92f, CoatWet = 0f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0.35f, MottleColor = new Color(0.8f, 0.52f, 0.48f, 1f) } },
            // 1: Cloth Fiber
            { 1, new SkinKindPreset { TexGuid = ClothTexGuid, Detail = 1.0f, LilNormal = 0.8f, Even = 1f, Size = 0.06f, Tiling = 16f, Wide = 0f, Specular = 0.25f, Smoothness = 0.15f, Aniso = 0f, SpecTint = 0.25f, Sheen = 0.65f, Scatter = 0f, Coat = 0f, CoatSmooth = 0.85f, CoatWet = 0f, Sheer = 0.15f, SheerColor = new Color(0.90f, 0.90f, 0.92f, 1f), SheerPower = 3.2f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 3: Stocking (fine sheer weft-knit nylon)
            { 3, new SkinKindPreset { TexGuid = StockingTexGuid, Detail = 0.90f, LilNormal = 0.65f, Even = 1f, Size = 0.18f, Tiling = 10f, Wide = 0f, Specular = 1.1f, Smoothness = 0.55f, Aniso = 0.55f, SpecTint = 0.35f, Sheen = 0.85f, Scatter = 0.10f, Coat = 0f, CoatSmooth = 0.90f, CoatWet = 0f, Sheer = 0.75f, SheerColor = new Color(0.10f, 0.09f, 0.12f, 1f), SheerPower = 2.0f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 4: Silk / Satin (fine diagonal satin twill weave)
            { 4, new SkinKindPreset { TexGuid = SilkTexGuid, Detail = 0.55f, LilNormal = 0.55f, Even = 1f, Size = 0.20f, Tiling = 10f, Wide = 0f, Specular = 1.85f, Smoothness = 0.78f, Aniso = 0.72f, SpecTint = 0.55f, Sheen = 0.55f, Scatter = 0f, Coat = 0.15f, CoatSmooth = 0.88f, CoatWet = 0f, Sheer = 0.40f, SheerColor = new Color(0.96f, 0.94f, 0.98f, 1f), SheerPower = 2.4f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 5: Knit / Wool (chunky interlocking knit loops)
            { 5, new SkinKindPreset { TexGuid = KnitTexGuid, Detail = 1.25f, LilNormal = 1.0f, Even = 1f, Size = 0.22f, Tiling = 6f, Wide = 0.15f, Specular = 0.20f, Smoothness = 0.10f, Aniso = -0.35f, SpecTint = 0.45f, Sheen = 0.85f, Scatter = 0f, Coat = 0f, CoatSmooth = 0.80f, CoatWet = 0f, Sheer = 0.35f, SheerColor = new Color(0.95f, 0.93f, 0.90f, 1f), SheerPower = 2.8f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 6: Leather (uniform organic pebble grain)
            { 6, new SkinKindPreset { TexGuid = LeatherTexGuid, Detail = 1.15f, LilNormal = 1.0f, Even = 1f, Size = 0.20f, Tiling = 7f, Wide = 0.25f, Specular = 1.65f, Smoothness = 0.62f, Aniso = 0f, SpecTint = 0.10f, Sheen = 0.25f, Scatter = 0f, Coat = 0.45f, CoatSmooth = 0.86f, CoatWet = 0.15f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0.12f, MottleColor = new Color(0.45f, 0.40f, 0.36f, 1f) } },
            // 7: Brushed Metal (directional brushed hairline + scratches)
            { 7, new SkinKindPreset { TexGuid = BrushedMetalTexGuid, Detail = 0.85f, LilNormal = 0.90f, Even = 0f, Size = 0.20f, Tiling = 6f, Wide = 0f, Specular = 2.40f, Smoothness = 0.72f, Aniso = 0.78f, SpecTint = 0.95f, Sheen = 0.20f, Scatter = 0f, Coat = 0.20f, CoatSmooth = 0.94f, CoatWet = 0f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
            // 8: Hair Strand (multi-lock silky vertical strands)
            { 8, new SkinKindPreset { TexGuid = HairTexGuid, Detail = 0.85f, LilNormal = 0.50f, Even = 0f, Size = 0.18f, Tiling = 8f, Wide = 0f, Specular = 1.50f, Smoothness = 0.65f, Aniso = -0.75f, SpecTint = 0.55f, Sheen = 0.30f, Scatter = 0.15f, Coat = 0.15f, CoatSmooth = 0.90f, CoatWet = 0f, Sheer = 0f, SheerColor = new Color(0.12f, 0.10f, 0.14f, 1f), SheerPower = 2.2f, Mottle = 0f, MottleColor = new Color(0.55f, 0.55f, 0.55f, 1f) } },
        };

        private static void SetColorIfPresent(Material m, string prop, Color val)
        {
            if(m.HasProperty(prop)) m.SetColor(prop, val);
        }

        private struct IndentPresetData
        {
            public float MaxDepth, Softness, Sharpness, Bulge, SideSquish, NormalStrength, BackFade;
            public float TintStrength, TintBlend, TintFalloff;
            public float CreaseStrength;
            public float ShadowIntensity, ShadowAlbedoTint, ShadowSoftness, ShadowFalloff;
            public Color TintColor, CreaseColor, ShadowColor;
        }

        private static readonly Dictionary<MacaronIndentPreset, IndentPresetData> IndentPresets = new Dictionary<MacaronIndentPreset, IndentPresetData>
        {
            {
                MacaronIndentPreset.SoftFace, new IndentPresetData
                {
                    MaxDepth = 0.005f, Softness = 0.010f, Sharpness = 0.90f, Bulge = 0.08f, SideSquish = 0.20f,
                    NormalStrength = 0.40f, BackFade = 0.95f,
                    TintStrength = 0.22f, TintColor = new Color(0.98f, 0.58f, 0.58f, 1f), TintBlend = 0f, TintFalloff = 1.10f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.82f, 0.64f, 0.64f, 1f),
                    ShadowIntensity = 0.28f, ShadowColor = new Color(0.74f, 0.62f, 0.64f, 1f), ShadowAlbedoTint = 0.70f,
                    ShadowSoftness = 1.25f, ShadowFalloff = 1.30f,
                }
            },
            {
                MacaronIndentPreset.SoftSkin, new IndentPresetData
                {
                    MaxDepth = 0.006f, Softness = 0.012f, Sharpness = 1.00f, Bulge = 0.15f, SideSquish = 0.35f,
                    NormalStrength = 0.55f, BackFade = 0.85f,
                    TintStrength = 0.26f, TintColor = new Color(0.96f, 0.54f, 0.54f, 1f), TintBlend = 0f, TintFalloff = 1.00f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.76f, 0.56f, 0.56f, 1f),
                    ShadowIntensity = 0.35f, ShadowColor = new Color(0.68f, 0.56f, 0.58f, 1f), ShadowAlbedoTint = 0.65f,
                    ShadowSoftness = 1.35f, ShadowFalloff = 1.20f,
                }
            },
            {
                MacaronIndentPreset.SquishyCheek, new IndentPresetData
                {
                    MaxDepth = 0.010f, Softness = 0.016f, Sharpness = 0.85f, Bulge = 0.25f, SideSquish = 0.40f,
                    NormalStrength = 0.60f, BackFade = 0.85f,
                    TintStrength = 0.32f, TintColor = new Color(0.98f, 0.50f, 0.52f, 1f), TintBlend = 0f, TintFalloff = 1.15f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.76f, 0.55f, 0.56f, 1f),
                    ShadowIntensity = 0.35f, ShadowColor = new Color(0.68f, 0.55f, 0.58f, 1f), ShadowAlbedoTint = 0.65f,
                    ShadowSoftness = 1.45f, ShadowFalloff = 1.20f,
                }
            },
            {
                MacaronIndentPreset.Cloth, new IndentPresetData
                {
                    MaxDepth = 0.007f, Softness = 0.009f, Sharpness = 1.35f, Bulge = 0.08f, SideSquish = 0.15f,
                    NormalStrength = 0.75f, BackFade = 0.90f,
                    TintStrength = 0.00f, TintColor = new Color(0.85f, 0.85f, 0.88f, 1f), TintBlend = 1f, TintFalloff = 1.00f,
                    CreaseStrength = 0.5f, CreaseColor = new Color(0.64f, 0.64f, 0.70f, 1f),
                    ShadowIntensity = 0.40f, ShadowColor = new Color(0.58f, 0.58f, 0.64f, 1f), ShadowAlbedoTint = 0.75f,
                    ShadowSoftness = 1.25f, ShadowFalloff = 1.10f,
                }
            },
        };

        /// <summary>Applies a curated Contact Indent feel/shading preset to m. Caller records Undo / marks dirty.</summary>
        public static void ApplyIndentPreset(Material m, MacaronIndentPreset preset)
        {
            if(m == null || !IndentPresets.TryGetValue(preset, out IndentPresetData d)) return;
            SetFloatIfPresent(m, "_MCR_IndentMaxDepth", d.MaxDepth);
            SetFloatIfPresent(m, "_MCR_IndentSoftness", d.Softness);
            SetFloatIfPresent(m, "_MCR_IndentSharpness", d.Sharpness);
            SetFloatIfPresent(m, "_MCR_IndentBulge", d.Bulge);
            SetFloatIfPresent(m, "_MCR_IndentSideSquish", d.SideSquish);
            SetFloatIfPresent(m, "_MCR_IndentNormalStrength", d.NormalStrength);
            SetFloatIfPresent(m, "_MCR_IndentBackFade", d.BackFade);
            SetFloatIfPresent(m, "_MCR_IndentTintStrength", d.TintStrength);
            SetColorIfPresent(m, "_MCR_IndentTintColor", d.TintColor);
            SetFloatIfPresent(m, "_MCR_IndentTintBlend", d.TintBlend);
            SetFloatIfPresent(m, "_MCR_IndentTintFalloff", d.TintFalloff);
            SetFloatIfPresent(m, "_MCR_IndentCreaseStrength", d.CreaseStrength);
            SetColorIfPresent(m, "_MCR_IndentCreaseColor", d.CreaseColor);
            SetFloatIfPresent(m, "_MCR_IndentShadowIntensity", d.ShadowIntensity);
            SetColorIfPresent(m, "_MCR_IndentShadowColor", d.ShadowColor);
            SetFloatIfPresent(m, "_MCR_IndentShadowAlbedoTint", d.ShadowAlbedoTint);
            SetFloatIfPresent(m, "_MCR_IndentShadowSoftness", d.ShadowSoftness);
            SetFloatIfPresent(m, "_MCR_IndentShadowFalloff", d.ShadowFalloff);
        }

        /// <summary>True when a material name looks like eyes, eyelashes, teeth, tongue, or hair (typically skipped for skin indentation).</summary>
        public static bool IsLikelyDelicateNonSkinMaterial(Material m)
        {
            if(m == null) return false;
            string n = m.name.ToLowerInvariant();
            if(n.IndexOf("lash", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("brow", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("cornea", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("iris", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("pupil", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("highlight", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("sclera", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("tear", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("tooth", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("teeth", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("tongue", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("hair", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("ahoge", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("bangs", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("twintail", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("まつげ", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("まつ毛", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("瞳", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("眉", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("白目", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("歯", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("舌", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("髪", StringComparison.Ordinal) >= 0 ||
               n.IndexOf("目", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
            if(n.IndexOf("eye", StringComparison.Ordinal) >= 0 &&
               n.IndexOf("eyelid", StringComparison.Ordinal) < 0 &&
               n.IndexOf("face", StringComparison.Ordinal) < 0)
            {
                return true;
            }
            return false;
        }

        private static void SetFloatIfPresent(Material m, string prop, float val)
        {
            if(m.HasProperty(prop)) m.SetFloat(prop, val);
        }

        /// <summary>Kind popup changed: sets the starting values of that kind and swaps the detail texture, unless the
        /// slot holds a texture of the user's own. The caller records Undo / marks dirty.</summary>
        public static void SwitchSkinKind(Material m, float kind)
        {
            if(m == null || !m.HasProperty(PropSkinKind)) return;
            if(IsCustomNormalKind(kind))
            {
                // A normal map of the user's own: the values stay, only the bundled texture leaves the slot (it is not
                // in the normal map layout).
                m.SetFloat(PropSkinKind, 2f);
                if(m.HasProperty("_MCR_SkinTex") && IsBundledSkinTexture(m.GetTexture("_MCR_SkinTex"))) m.SetTexture("_MCR_SkinTex", null);
                return;
            }
            int k = Mathf.RoundToInt(kind);
            if(!SkinKindPresets.TryGetValue(k, out SkinKindPreset p)) { k = 0; p = SkinKindPresets[0]; }
            m.SetFloat(PropSkinKind, k);
            SetFloatIfPresent(m, "_MCR_SkinDetail", p.Detail);
            SetFloatIfPresent(m, "_MCR_SkinLilNormal", p.LilNormal);
            SetFloatIfPresent(m, "_MCR_SkinEven", p.Even);
            SetFloatIfPresent(m, "_MCR_SkinSize", p.Size);
            SetFloatIfPresent(m, "_MCR_SkinTiling", p.Tiling);
            SetFloatIfPresent(m, "_MCR_SkinWide", p.Wide);
            SetFloatIfPresent(m, "_MCR_SkinSpecular", p.Specular);
            SetFloatIfPresent(m, "_MCR_SkinSmoothness", p.Smoothness);
            SetFloatIfPresent(m, "_MCR_SkinAniso", p.Aniso);
            SetFloatIfPresent(m, "_MCR_SkinSpecTint", p.SpecTint);
            SetFloatIfPresent(m, "_MCR_SkinSheen", p.Sheen);
            SetFloatIfPresent(m, "_MCR_SkinScatter", p.Scatter);
            SetFloatIfPresent(m, "_MCR_SkinCoat", p.Coat);
            SetFloatIfPresent(m, "_MCR_SkinCoatSmoothness", p.CoatSmooth);
            SetFloatIfPresent(m, "_MCR_SkinCoatWetDarken", p.CoatWet);
            SetFloatIfPresent(m, "_MCR_SkinSheer", p.Sheer);
            SetFloatIfPresent(m, "_MCR_SkinSheerPower", p.SheerPower);
            if(m.HasProperty("_MCR_SkinSheerColor")) m.SetColor("_MCR_SkinSheerColor", p.SheerColor);
            SetFloatIfPresent(m, "_MCR_SkinMottle", p.Mottle);
            if(m.HasProperty("_MCR_SkinMottleColor")) m.SetColor("_MCR_SkinMottleColor", p.MottleColor);
            if(!m.HasProperty("_MCR_SkinTex")) return;
            // A detail texture of the user's own (lilMCR layout) stays; a normal map cannot be used by these kinds.
            Texture held = m.GetTexture("_MCR_SkinTex");
            if(held != null && !IsBundledSkinTexture(held) && !IsNormalMapAsset(held)) return;
            Texture tex = AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(p.TexGuid));
            if(tex != null) m.SetTexture("_MCR_SkinTex", tex);
        }

        /// <summary>True when changing this popup does more than set its float value (SwitchPopup).</summary>
        public static bool IsSwitchPopup(string name)
        {
            return name == PropOccMethod || name == PropSkinKind;
        }

        /// <summary>Popups whose change does more than set the value. Returns false for an ordinary popup.</summary>
        public static bool SwitchPopup(Material m, string name, float value)
        {
            if(name == PropOccMethod) { SwitchOccMethod(m, value); return true; }
            if(name == PropSkinKind) { SwitchSkinKind(m, value); return true; }
            return false;
        }

        /// <summary>Skin turned on with an empty detail texture slot: fills in the texture shipped with lilMCR.
        /// Returns true when the material was changed (the caller records Undo / marks dirty).</summary>
        public static bool EnsureSkinTexture(Material m)
        {
            if(m == null || !m.HasProperty("_MCR_SkinTex") || !m.HasProperty("_MCR_SkinEnable")) return false;
            Texture held = m.GetTexture("_MCR_SkinTex");
            if(held != null)
            {
                // The kind follows the texture: a texture imported as a normal map is read as one (kind 2), and the
                // bundled textures never are. Read in the wrong layout, part of a normal map ended up in the color
                // variation, which follows the UV whatever Even Density says (two patterns at once).
                if(!m.HasProperty(PropSkinKind)) return false;
                bool asNormalMap = IsCustomNormalKind(m.GetFloat(PropSkinKind));
                if(IsBundledSkinTexture(held))
                {
                    if(!asNormalMap) return false;
                    string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(held));
                    float restoredKind;
                    m.SetFloat(PropSkinKind, BundledSkinKindByGuid.TryGetValue(guid, out restoredKind) ? restoredKind : 0f);
                    return true;
                }
                if(asNormalMap || !IsNormalMapAsset(held)) return false;
                m.SetFloat(PropSkinKind, 2f);
                return true;
            }
            if(m.GetFloat("_MCR_SkinEnable") <= 0.5f) return false;
            if(m.HasProperty(PropSkinKind) && IsCustomNormalKind(m.GetFloat(PropSkinKind))) return false;    // waits for the user's normal map
            Texture tex = AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(SkinKindTexGuid(m)));
            if(tex == null) return false;
            m.SetTexture("_MCR_SkinTex", tex);
            return true;
        }

        public const string KeywordSkin = "_MCR_SKIN_ON";
        public const string KeywordMasks = "_MCR_MASKS_ON";
        public const string KeywordNoDepthFx = "_MCR_NO_DEPTH_FX";
        public const string KeywordIndent = "_MCR_INDENT_ON";
        public const string KeywordOccSSAO = "_MCR_OCC_SSAO";
        public const string KeywordOccRay = "_MCR_OCC_RAY";
        public const string KeywordOccGTAO = "_MCR_OCC_GTAO";
        public const string KeywordOccSoft = "_MCR_OCC_SOFT";
        private static readonly string[] OccMethodKeywords =
        {
            KeywordOccSSAO,
            KeywordOccRay,
            KeywordOccGTAO,
            KeywordOccSoft,
        };

        // Mask textures gated by _MCR_MASKS_ON (in ForwardBase).
        // _MCR_CasterMask is only sampled in ShadowCaster/Depth/MCR_WORLD_CAPTURE; _MCR_SkinMask is gated by _MCR_SKIN_ON.
        public static readonly string[] MaskTextureProps =
        {
            "_MCR_GlobalMask",
            "_MCR_OccMask",
            "_MCR_ShadowMask",
            "_MCR_UzuMask",
            "_MCR_IndentMask",
        };

        /// <summary>True when any depth-dependent lilMCR feature (Occlusion, Contact Shadow, Depth Rim) is enabled on m.</summary>
        public static bool UsesDepthFeatures(Material m)
        {
            if(m == null) return false;
            bool occ = m.HasProperty("_MCR_OccEnable") && m.GetFloat("_MCR_OccEnable") >= 0.5f;
            bool shd = m.HasProperty("_MCR_ShadowEnable") && m.GetFloat("_MCR_ShadowEnable") >= 0.5f;
            bool rim = m.HasProperty("_MCR_DepthRimEnable") && m.GetFloat("_MCR_DepthRimEnable") >= 0.5f;
            return occ || shd || rim;
        }

        /// <summary>True when a heavy transparent/refraction shader enables _MCR_SKIN_ON + _MCR_MASKS_ON
        /// with depth effects active (or Refraction with _MCR_SKIN_ON + _MCR_INDENT_ON + _MCR_MASKS_ON).</summary>
        public static bool Exceeds64TextureBudget(Material m)
        {
            if(m == null || m.shader == null || !m.HasProperty("_MCR_Active")) return false;
            bool useSkin = m.HasProperty("_MCR_SkinEnable") && m.GetFloat("_MCR_SkinEnable") > 0.5f;
            if(!useSkin) return false;
            bool useDepth = UsesDepthFeatures(m);
            bool useIndent = m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f;
            bool hasMasks = false;
            for(int i = 0; i < MaskTextureProps.Length; i++)
            {
                string prop = MaskTextureProps[i];
                if(!useIndent && prop == "_MCR_IndentMask") continue;
                if(m.HasProperty(prop) && m.GetTexture(prop) != null) { hasMasks = true; break; }
            }
            if(!hasMasks) return false;
            string sn = m.shader.name;
            if(sn.IndexOf("Lite", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("Gem", StringComparison.OrdinalIgnoreCase) >= 0 ||
               sn.IndexOf("OutlineOnly", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            bool isRefraction = sn.IndexOf("Refraction", StringComparison.OrdinalIgnoreCase) >= 0;
            if(!useDepth && !(isRefraction && useIndent)) return false;
            return sn.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   isRefraction ||
                   sn.IndexOf("Overlay", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (sn.IndexOf("Multi", StringComparison.OrdinalIgnoreCase) >= 0 && m.renderQueue >= 2450);
        }

        /// <summary>Keeps lilMCR's local feature keywords in sync with material properties so unused
        /// textures and depth-effect passes are compiled out. Returns true when the material was changed.</summary>
        public static bool SyncShaderKeywords(Material m)
        {
            return SyncShaderKeywords(m, false, true);
        }

        /// <summary>SyncShaderKeywords with optional forceAllowDepthFx (keeps _MCR_NO_DEPTH_FX disabled for animated materials).</summary>
        public static bool SyncShaderKeywords(Material m, bool forceAllowDepthFx)
        {
            return SyncShaderKeywords(m, forceAllowDepthFx, true);
        }

        /// <summary>SyncShaderKeywords for NDMF build clones. forceAllowIndent keeps _MCR_INDENT_ON, and lets _MCR_IndentMask
        /// count for _MCR_MASKS_ON, on a material whose _MCR_IndentEnable is 0 at rest but turned on by an animation.</summary>
        public static bool SyncShaderKeywordsForBuild(Material m, bool forceAllowDepthFx, bool forceAllowIndent, bool forceAllowDynamicOcc = false)
        {
            return SyncShaderKeywords(m, forceAllowDepthFx, true, forceAllowIndent, forceAllowDynamicOcc);
        }

        internal static bool SyncShaderKeywords(Material m, bool forceAllowDepthFx, bool syncNoDepthFx, bool forceAllowIndent = false, bool forceAllowDynamicOcc = false)
        {
            if(m == null || m.shader == null || !m.HasProperty("_MCR_Active")) return false;
            bool wantSkin = m.HasProperty("_MCR_SkinEnable") && m.GetFloat("_MCR_SkinEnable") > 0.5f;
            bool wantIndent = forceAllowIndent || (m.HasProperty("_MCR_IndentEnable") && m.GetFloat("_MCR_IndentEnable") > 0.5f);
            bool wantMasks = false;
            for(int i = 0; i < MaskTextureProps.Length; i++)
            {
                string prop = MaskTextureProps[i];
                if(!wantIndent && prop == "_MCR_IndentMask") continue;
                if(m.HasProperty(prop) && m.GetTexture(prop) != null)
                {
                    wantMasks = true;
                    break;
                }
            }
            bool changed = false;
            if(m.IsKeywordEnabled(KeywordSkin) != wantSkin)
            {
                if(wantSkin) m.EnableKeyword(KeywordSkin); else m.DisableKeyword(KeywordSkin);
                changed = true;
            }
            if(m.IsKeywordEnabled(KeywordMasks) != wantMasks)
            {
                if(wantMasks) m.EnableKeyword(KeywordMasks); else m.DisableKeyword(KeywordMasks);
                changed = true;
            }
            if(m.IsKeywordEnabled(KeywordIndent) != wantIndent)
            {
                if(wantIndent) m.EnableKeyword(KeywordIndent); else m.DisableKeyword(KeywordIndent);
                changed = true;
            }
            if(syncNoDepthFx)
            {
                bool wantNoDepthFx = !forceAllowDepthFx && !UsesDepthFeatures(m);
                if(m.IsKeywordEnabled(KeywordNoDepthFx) != wantNoDepthFx)
                {
                    if(wantNoDepthFx) m.EnableKeyword(KeywordNoDepthFx); else m.DisableKeyword(KeywordNoDepthFx);
                    changed = true;
                }
                string wantOccKw = null;
                if(!wantNoDepthFx && !forceAllowDynamicOcc && m.HasProperty(PropOccMethod))
                {
                    int method = Mathf.RoundToInt(m.GetFloat(PropOccMethod));
                    if(method == 0) wantOccKw = KeywordOccSSAO;
                    else if(method == 1) wantOccKw = KeywordOccRay;
                    else if(method == 2) wantOccKw = KeywordOccGTAO;
                    else if(method == 3) wantOccKw = KeywordOccSoft;
                }
                for(int i = 0; i < OccMethodKeywords.Length; i++)
                {
                    string kw = OccMethodKeywords[i];
                    bool want = kw == wantOccKw;
                    if(m.IsKeywordEnabled(kw) != want)
                    {
                        if(want) m.EnableKeyword(kw); else m.DisableKeyword(kw);
                        changed = true;
                    }
                }
            }
            return changed;
        }

        /// <summary>True when any non-LightAdjuster animation clip on avatar animates _MCR_OccEnable, _MCR_ShadowEnable, or _MCR_DepthRimEnable.</summary>
        public static bool HasAnimatedDepthProps(GameObject avatar)
        {
            if(avatar == null) return false;
            string adjusterCtrlPath = AdjusterControllerPath(avatar);
            foreach(AnimationClip clip in CollectAvatarAnimationClips(avatar))
            {
                if(clip == null) continue;
                if(!string.IsNullOrEmpty(adjusterCtrlPath) && string.Equals(AssetDatabase.GetAssetPath(clip), adjusterCtrlPath, StringComparison.Ordinal))
                    continue;
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                if(bindings == null) continue;
                for(int i = 0; i < bindings.Length; i++)
                {
                    if(IsAnimatedDepthPropName(bindings[i].propertyName)) return true;
                }
            }
            return false;
        }

        /// <summary>Returns the set of materials on avatar whose depth feature enable switches are animated by any clip
        /// (falls back conservatively to all avatar materials if a binding path cannot be resolved directly).</summary>
        public static HashSet<Material> CollectAnimatedDepthMaterials(GameObject avatar)
        {
            return CollectAnimatedMaterialsByProp(avatar, IsAnimatedDepthPropName);
        }

        private static bool IsAnimatedDepthPropName(string propName)
        {
            return string.Equals(propName, "material._MCR_OccEnable", StringComparison.Ordinal)
                || string.Equals(propName, "material._MCR_ShadowEnable", StringComparison.Ordinal)
                || string.Equals(propName, "material._MCR_DepthRimEnable", StringComparison.Ordinal);
        }

        private static bool IsAnimatedIndentPropName(string propName)
        {
            return string.Equals(propName, "material._MCR_IndentEnable", StringComparison.Ordinal);
        }

        private static bool IsAnimatedOccMethodPropName(string propName)
        {
            return string.Equals(propName, "material._MCR_OccMethod", StringComparison.Ordinal);
        }

        /// <summary>Returns the set of materials on avatar whose _MCR_IndentEnable switch is animated by any clip.</summary>
        public static HashSet<Material> CollectAnimatedIndentMaterials(GameObject avatar)
        {
            return CollectAnimatedMaterialsByProp(avatar, IsAnimatedIndentPropName);
        }

        /// <summary>Returns the set of materials on avatar whose _MCR_OccMethod is animated by any clip (keeps dynamic fallback).</summary>
        public static HashSet<Material> CollectAnimatedOccMethodMaterials(GameObject avatar)
        {
            return CollectAnimatedMaterialsByProp(avatar, IsAnimatedOccMethodPropName);
        }

        private static HashSet<Material> CollectAnimatedMaterialsByProp(GameObject avatar, Func<string, bool> propPredicate)
        {
            var result = new HashSet<Material>();
            if(avatar == null) return result;
            string adjusterCtrlPath = AdjusterControllerPath(avatar);
            var animatedPaths = new HashSet<string>(StringComparer.Ordinal);
            bool unresolvedBinding = false;

            foreach(AnimationClip clip in CollectAvatarAnimationClips(avatar))
            {
                if(clip == null) continue;
                if(!string.IsNullOrEmpty(adjusterCtrlPath) && string.Equals(AssetDatabase.GetAssetPath(clip), adjusterCtrlPath, StringComparison.Ordinal))
                    continue;
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                if(bindings == null) continue;
                for(int i = 0; i < bindings.Length; i++)
                {
                    if(!propPredicate(bindings[i].propertyName)) continue;
                    string path = bindings[i].path ?? "";
                    animatedPaths.Add(path);
                    Transform t = string.IsNullOrEmpty(path) ? avatar.transform : avatar.transform.Find(path);
                    if(t == null)
                    {
                        unresolvedBinding = true;
                        continue;
                    }
                    foreach(Renderer r in t.GetComponents<Renderer>())
                    {
                        if(r == null) continue;
                        foreach(Material m in r.sharedMaterials)
                            if(m != null) result.Add(m);
                    }
                }
            }

            if(unresolvedBinding)
            {
                foreach(Material m in CollectAvatarMaterials(avatar))
                    if(m != null) result.Add(m);
                return result;
            }

            if(animatedPaths.Count > 0)
            {
                foreach(AnimationClip clip in CollectAvatarAnimationClips(avatar))
                {
                    if(clip == null) continue;
                    foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    {
                        if(!animatedPaths.Contains(b.path ?? "")) continue;
                        foreach(ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(clip, b))
                        {
                            Material km = k.value as Material;
                            if(km != null) result.Add(km);
                        }
                    }
                }
            }
            return result;
        }

        private static string AdjusterControllerPath(GameObject avatar)
        {
            Transform adj = MacaronContainer.FindLightAdjuster(avatar);
            if(adj == null) return null;
            Type mergeType = MacaronLightAdjuster.MAType("ModularAvatarMergeAnimator");
            Component merge = mergeType != null ? adj.GetComponent(mergeType) : null;
            UnityEngine.Object ctrl = merge != null ? MacaronLightAdjuster.GetMember(merge, "animator") as UnityEngine.Object : null;
            return ctrl != null ? AssetDatabase.GetAssetPath(ctrl) : null;
        }

        /// <summary>SyncShaderKeywords for every lilMCR material under Assets/ and loaded scenes.
        /// Keeps _MCR_NO_DEPTH_FX untouched during whole-project background scans so animated materials and Material Variants stay safe.</summary>
        public static int SyncAllProjectMaterialKeywords()
        {
            int count = 0;
            var visited = new HashSet<Material>();
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            for(int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                // Only .mat files can be lilMCR materials that need a fix (materials inside models are read-only).
                if(string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;
                // Loading a material also loads its textures: skip text-serialized files that are not lilMCR.
                if(!MayBeMacaronMaterialFile(path)) continue;
                Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if(m == null || !visited.Add(m)) continue;
                if(SyncShaderKeywords(m, false, false))
                {
                    EditorUtility.SetDirty(m);
                    count++;
                }
            }
            Renderer[] renderers = UnityEngine.Object.FindObjectsOfType<Renderer>(true);
            for(int i = 0; i < renderers.Length; i++)
            {
                count += SyncMaterialKeywords(renderers[i].sharedMaterials, visited, null, false);
            }
            return count;
        }

        internal static List<Material> CollectAvatarMaterials(GameObject avatar)
        {
            var result = new List<Material>();
            if(avatar == null) return result;
            var seen = new HashSet<Material>();
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(r == null) continue;
                foreach(Material m in r.sharedMaterials)
                    if(m != null && seen.Add(m)) result.Add(m);
            }
            foreach(UnityEngine.Object o in EditorUtility.CollectDependencies(new UnityEngine.Object[] { avatar }))
            {
                Material m = o as Material;
                if(m != null && seen.Add(m)) result.Add(m);
            }
            return result;
        }

        /// <summary>SyncShaderKeywords for every lilMCR material an avatar uses: on its renderers and anything it
        /// references (animator controllers, animation clips with material swaps, Modular Avatar components).
        /// Disables _MCR_NO_DEPTH_FX on materials whose depth enable switches are animated.</summary>
        public static int SyncAvatarMaterialKeywords(GameObject avatar)
        {
            if(avatar == null) return 0;
            var visited = new HashSet<Material>();
            HashSet<Material> animatedDepthMats = CollectAnimatedDepthMaterials(avatar);
            HashSet<Material> animatedIndentMats = CollectAnimatedIndentMaterials(avatar);
            HashSet<Material> animatedOccMats = CollectAnimatedOccMethodMaterials(avatar);
            return SyncMaterialKeywords(CollectAvatarMaterials(avatar), visited, animatedDepthMats, true, animatedIndentMats, animatedOccMats);
        }

        private static int SyncMaterialKeywords(IList<Material> mats, HashSet<Material> visited, HashSet<Material> forceAllowDepthFxMats, bool syncNoDepthFx, HashSet<Material> forceAllowIndentMats = null, HashSet<Material> forceAllowDynamicOccMats = null)
        {
            if(mats == null) return 0;
            int count = 0;
            for(int j = 0; j < mats.Count; j++)
            {
                Material m = mats[j];
                if(m == null || !visited.Add(m)) continue;
                bool allowDepth = forceAllowDepthFxMats != null && forceAllowDepthFxMats.Contains(m);
                bool allowIndent = forceAllowIndentMats != null && forceAllowIndentMats.Contains(m);
                bool allowDynamicOcc = forceAllowDynamicOccMats != null && forceAllowDynamicOccMats.Contains(m);
                if(SyncShaderKeywords(m, allowDepth, syncNoDepthFx, allowIndent, allowDynamicOcc))
                {
                    EditorUtility.SetDirty(m);
                    count++;
                }
            }
            return count;
        }

        // False only for a text-serialized material file that neither mentions a lilMCR property nor is a Material
        // Variant (a variant stores only what it overrides, so it may inherit every lilMCR value from its parent).
        // Binary or unreadable files return true (they are loaded and checked).
        internal static bool MayBeMacaronMaterialFile(string path)
        {
            try
            {
                string text = System.IO.File.ReadAllText(path);
                if(!text.StartsWith("%YAML", StringComparison.Ordinal)) return true;
                if(text.IndexOf("_MCR_", StringComparison.Ordinal) >= 0) return true;
                // Plain materials write "m_Parent: {fileID: 0}"; anything else is a variant (older files have no m_Parent).
                int parent = text.IndexOf("m_Parent:", StringComparison.Ordinal);
                return parent >= 0 && text.IndexOf("m_Parent: {fileID: 0}", parent, StringComparison.Ordinal) != parent;
            }
            catch(Exception)
            {
                return true;
            }
        }

        /// <summary>Enables the capture pass only for materials that take part in a world shadow capture.
        /// Returns true when the material was changed (the caller records Undo / marks dirty).</summary>
        public static bool SyncCapturePass(Material m)
        {
            bool want;
            if(!CapturePassNeedsChange(m, out want)) return false;
            m.SetShaderPassEnabled(CaptureLightMode, want);
            return true;
        }

        // Wanted state of the capture pass; true when the material's current state differs from it.
        private static bool CapturePassNeedsChange(Material m, out bool want)
        {
            want = true;
            if(m == null || !m.HasProperty("_MCR_WorldCapture")) return false;
            want = m.GetVector("_MCR_WorldCapture").w > 0.5f || !CapturePassToggleable(m);
            return m.GetShaderPassEnabled(CaptureLightMode) != want;
        }

        /// <summary>SyncCapturePass for every material of an avatar (renderers and animation/dependency materials), with Undo. Returns the number changed.</summary>
        public static int SyncCapturePasses(GameObject avatar)
        {
            if(avatar == null) return 0;
            int changed = 0;
            foreach(Material m in CollectAvatarMaterials(avatar))
            {
                bool want;
                if(m == null || !CapturePassNeedsChange(m, out want)) continue;
                Undo.RecordObject(m, "Macaron Capture Pass");
                m.SetShaderPassEnabled(CaptureLightMode, want);
                EditorUtility.SetDirty(m);
                changed++;
            }
            return changed;
        }

        public static IEnumerable<int> McrPropertyIndices(Shader shader)
        {
            if(shader == null) yield break;
            int count = shader.GetPropertyCount();
            for(int i = 0; i < count; i++)
            {
                if(shader.GetPropertyName(i).StartsWith(PropPrefix, StringComparison.Ordinal)) yield return i;
            }
        }

        /// <summary>All _MCR_ properties back to the shader defaults (= Natural). The avatar axis is kept.</summary>
        public static void ResetToDefaults(Material m, bool includeTextures)
        {
            if(m == null || m.shader == null) return;
            Shader shader = m.shader;
            foreach(int i in McrPropertyIndices(shader))
            {
                string name = shader.GetPropertyName(i);
                if(IsAvatarDataProp(name)) continue;
                SetToDefault(m, shader, i, includeTextures);
            }
            if(!includeTextures) ClearBundledSkinTexture(m);
            ClearOccMethodStore(m);
            m.SetOverrideTag(TierTag, "");
            m.SetOverrideTag(LegacyTierTag, "");
            // Uzumore's per-avatar values are back at the defaults: let Batch Settings set them up again.
            m.SetOverrideTag(MacaronUzumore.SetupTag, "");
            // The direction chosen in the Converter is this material's default.
            int space;
            Vector3 direction;
            if(TryGetConvertedDirection(m, out space, out direction)) ApplyDirection(m, space, direction);
            SyncShaderKeywords(m);
        }

        //------------------------------------------------------------------------------------------
        // Occlusion method switch (SSAO / Ray March / GTAO)
        //
        // Some occlusion settings are used by both methods. Each method keeps its own copy: when the method changes,
        // the values of the method being left are stored in a material override tag and the stored values of the
        // new method are restored. The first switch to SSAO (nothing stored yet) applies the SSAO starting values.

        public const string PropOccMethod = "_MCR_OccMethod";
        private const string OccStoreTag = "MCR_OccStore";

        /// <summary>Occlusion settings shared by every method (kept per method).</summary>
        public static readonly string[] OccSharedProps =
        {
            "_MCR_OccQuality", "_MCR_OccScreenLOD", "_MCR_OccAmount", "_MCR_OccContrast", "_MCR_OccNoise",
            "_MCR_OccTintNear", "_MCR_OccAlbedoTint", "_MCR_OccReflection", "_MCR_OccBlend",
        };

        // SSAO starting values. Shared ones are always applied on the first switch; SSAO-only ones only while they
        // are still at the shader default (an earlier SSAO setup of this material is kept).
        private static readonly KeyValuePair<string, Vector4>[] SsaoSharedStart =
        {
            new KeyValuePair<string, Vector4>("_MCR_OccQuality", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccScreenLOD", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccAmount", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccContrast", new Vector4(0f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccNoise", new Vector4(0.5f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccTintNear", new Vector4(99f / 255f, 99f / 255f, 99f / 255f, 1f)),   // #636363
            new KeyValuePair<string, Vector4>("_MCR_OccAlbedoTint", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccReflection", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccBlend", new Vector4(0f, 0, 0, 0)),
        };
        private static readonly KeyValuePair<string, Vector4>[] SsaoOwnStart =
        {
            new KeyValuePair<string, Vector4>("_MCR_SSAOReach", new Vector4(2f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_SSAODepthReach", new Vector4(0.01f, 0, 0, 0)),
        };

        // Soft SSAO starting values of the shared settings (its own settings start from the shader defaults).
        private static readonly KeyValuePair<string, Vector4>[] SoftSharedStart =
        {
            new KeyValuePair<string, Vector4>("_MCR_OccQuality", new Vector4(1f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccAmount", new Vector4(0.8f, 0, 0, 0)),
            new KeyValuePair<string, Vector4>("_MCR_OccNoise", new Vector4(0.2f, 0, 0, 0)),
        };

        private static string OccStoreTagName(int method) { return OccStoreTag + method; }

        /// <summary>Changes the occlusion method of a material, keeping each method's own shared settings.
        /// The caller records Undo and marks the material dirty.</summary>
        // Occlusion Quality values: Standard, and Standard without the 2x2 quad share (Ray March only).
        public const float OccQualityStandard = 1f, OccQualityNo2x2 = 4f;

        public static void SwitchOccMethod(Material m, float method)
        {
            if(m == null || !m.HasProperty(PropOccMethod)) return;
            int from = Mathf.RoundToInt(m.GetFloat(PropOccMethod));
            int to = Mathf.RoundToInt(method);
            m.SetFloat(PropOccMethod, method);
            if(from == to) return;

            m.SetOverrideTag(OccStoreTagName(from), SerializeProps(m, OccSharedProps));
            string stored = m.GetTag(OccStoreTagName(to), false, "");
            if(!string.IsNullOrEmpty(stored))
            {
                DeserializeProps(m, stored);
            }
            else if(to == 0)
            {
                foreach(var kv in SsaoSharedStart) SetValue(m, kv.Key, kv.Value);
                foreach(var kv in SsaoOwnStart) if(IsAtDefault(m, kv.Key)) SetValue(m, kv.Key, kv.Value);
            }
            else
            {
                // First switch to Ray March / GTAO / Soft SSAO: the shared settings start from the shader defaults.
                foreach(string name in OccSharedProps) ResetPropertyToDefault(m, name);
                if(to == 3) foreach(var kv in SoftSharedStart) SetValue(m, kv.Key, kv.Value);
            }
            // SSAO / GTAO have no 2x2 share: "Standard (no 2x2)" is the same as Standard there and is not offered.
            if(to != 1 && m.HasProperty("_MCR_OccQuality") && Mathf.Approximately(m.GetFloat("_MCR_OccQuality"), OccQualityNo2x2))
                m.SetFloat("_MCR_OccQuality", OccQualityStandard);
        }

        //------------------------------------------------------------------------------------------
        // Quality tiers (one-click presets: Converter, Batch Settings, lilMCR PCSS Batch)
        //
        // Every Macaron (_MCR_) and lilMCR PCSS (_lilMCRPCSS_) value of the tier is written; PCSS values are skipped on
        // materials without PCSS. Not written: per-avatar data (avatar axis, world capture key), the shadow direction
        // chosen in the Converter, mask textures, and the PCSS light's own data (light ID, projection, reach) and the
        // avatar-wide "self shadows only" option. The occlusion method changes through SwitchOccMethod, so the
        // per-method settings of the method that is left are kept for a later manual switch.

        public const int TierLightest = 0, TierLight = 1, TierStandard = 2, TierHigh = 3, TierOverkill = 4;
        // Styles follow the quality tiers (TierStyleFirst..TierMax); the buttons show them in a block of their own.
        public const int TierStyleDeep = 5, TierStylePink = 6, TierStyleCyan = 7, TierStyleStd = 8;
        public const int TierStyleFirst = TierStyleDeep;
        /// <summary>The last tier (tiers are 0..TierMax).</summary>
        public const int TierMax = TierStyleStd;
        public const string TierStyleHeader = "風格化";
        public static readonly string[] TierLabels = { "最輕量", "輕量", "標準", "高品質", "Overkill", "POI風(濃)", "POI風(軟粉)", "POI風(軟青)", "POI風(超濃)" };
        // Order of the style buttons (the tier numbers stay as they are: materials store them).
        public static readonly int[] TierStyleOrder = { TierStyleDeep, TierStyleStd, TierStylePink, TierStyleCyan };
        public static readonly string[] TierTooltips =
        {
            "預估成本：角色像素 +40～70%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +50～90%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +80～140%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +110～190%（對比 lilMCR 全關）。",
            "預估成本：角色像素 +280～500%（對比 lilMCR 全關），PCSS 陰影貼圖另佔約 256 MB 顯示記憶體。",
            "柔和 SSAO（最高品質，每像素 32 次取樣）搭配柔邊的接觸陰影。縫隙的陰影又深又窄，顏色跟著材質本身的顏色。",
            "柔和 SSAO（最高品質，每像素 32 次取樣）搭配細的接觸陰影，陰影帶粉色。粉色會套用到所有材質，要改請調「近處顏色」或把「帶入底色」調回 1。",
            "和「POI風(軟粉)」相同的柔和 SSAO 與細接觸陰影，陰影改為淡青色。顏色會套用到所有材質，要改請調「近處顏色」或把「帶入底色」調回 1。",
            "柔和 SSAO（最高品質，每像素 32 次取樣）範圍中等、顏色為黑色，搭配較長（5 cm）的灰色接觸陰影。影子比「POI風(濃)」更長、範圍更大，背光面也會整片變暗。",
        };

        private static KeyValuePair<string, Vector4> T(string name, float x, float y, float z, float w)
        {
            return new KeyValuePair<string, Vector4>(name, new Vector4(x, y, z, w));
        }

        // Base table = Ray March Standard (no 2x2). Every other tier is this table with some values changed
        // (WithOverrides), so every tier writes the same set of properties.
        private static readonly KeyValuePair<string, Vector4>[] TierBase_ =
        {
            T("_MCR_Active", 1f, 0f, 0f, 0f),
            T("_MCR_AdjActive", 1f, 0f, 0f, 0f),
            T("_MCR_AdjLocalOnly", 0f, 0f, 0f, 0f),
            T("_MCR_AdjBrightness", 1f, 0f, 0f, 0f),
            T("_MCR_AdjFixedBrightness", 0f, 0f, 0f, 0f),
            T("_MCR_AdjLightColorInfluence", 1f, 0f, 0f, 0f),
            T("_MCR_AdjLightPitch", 45f, 0f, 0f, 0f),
            T("_MCR_AdjLightStrength", 0f, 0f, 0f, 0f),
            T("_MCR_AdjLightYaw", 0f, 0f, 0f, 0f),
            T("_MCR_AdjSaturation", 1f, 0f, 0f, 0f),
            T("_MCR_AdjTemperature", 0f, 0f, 0f, 0f),
            T("_MCR_AlphaAware", 1f, 0f, 0f, 0f),
            T("_MCR_AlphaShadowCutoff", 0.5f, 0f, 0f, 0f),
            T("_MCR_Amount", 1f, 0f, 0f, 0f),
            T("_MCR_CasterMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_FloorBrightness", 0f, 0f, 0f, 0f),
            T("_MCR_GlobalMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_NormalSmooth", 1f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 1f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccAngle", 60f, 0f, 0f, 0f),
            T("_MCR_OccBlend", 0f, 0f, 0f, 0f),
            T("_MCR_OccContrast", 0f, 0f, 0f, 0f),
            T("_MCR_OccEnable", 1f, 0f, 0f, 0f),
            T("_MCR_OccFocus", 0.5f, 0f, 0f, 0f),
            T("_MCR_OccMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccMaskFlip", 0f, 0f, 0f, 0f),
            T("_MCR_OccMethod", 1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 0.5f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 4f, 0f, 0f, 0f),
            T("_MCR_OccReach", 0.02f, 0f, 0f, 0f),
            T("_MCR_OccReflection", 1f, 0f, 0f, 0f),
            T("_MCR_OccScaleMode", 0f, 0f, 0f, 0f),
            T("_MCR_OccScreenLOD", 1f, 0f, 0f, 0f),
            T("_MCR_OccSoftness", 1f, 0f, 0f, 0f),
            T("_MCR_OccThickness", 0.015f, 0f, 0f, 0f),
            T("_MCR_SSAOReach", 9.5f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowAlbedoTint", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0.4f, 0f, 0f, 0f),
            T("_MCR_ShadowEnable", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowJitter", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowLength", 0.005f, 0f, 0f, 0f),
            T("_MCR_ShadowMaskAmount", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowNormalReject", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowReject", 0.2f, 0f, 0f, 0f),
            T("_MCR_ShadowScreenLOD", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowSoftness", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowThickness", 0.0005f, 0f, 0f, 0f),
            T("_lilMCRPCSS_AlbedoTint", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_BackShadow", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_BlockerRange", 0.5f, 0f, 0f, 0f),
            T("_lilMCRPCSS_ConeEdge", 0.01f, 0f, 0f, 0f),
            T("_lilMCRPCSS_DepthBias", 0f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Enable", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_LightSize", 0.012f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MaxLevel", 0.0005f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 2f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Mode", 0f, 0f, 0f, 0f),
            T("_lilMCRPCSS_NormalBias", 4f, 0f, 0f, 0f),
            T("_lilMCRPCSS_PenumbraAlbedo", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_PenumbraSaturation", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_PenumbraTint", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_ShadowSaturation", 0.1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Strength", 1f, 0f, 0f, 0f),
            T("_MCR_FadeDistance", 0f, 5f, 0f, 0f),
            T("_MCR_OccTintFar", 0f, 0f, 0f, 1f),
            T("_MCR_OccTintNear", 0.37f, 0.37f, 0.37f, 1f),
            T("_MCR_SSAODepthReach", 0.04f, 0f, 0f, 0f),
            T("_MCR_SSAOBias", 0.0008f, 0f, 0f, 0f),
            T("_MCR_SSAOSpread", 0.35f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0.0025f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 0.4f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.22f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftRadius", 0.0165f, 0f, 0f, 0f),
            T("_MCR_SSAOEdgeReject", 0.3f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0.21960777f, 0.21960777f, 0.21960777f, 1f),
            T("_MCR_ShadowOffset", 0f, 0.001f, 0f, 0f),
            T("_lilMCRPCSS_ShadowColor", 0.7f, 0.7f, 0.7f, 1f),
            T("_lilMCRPCSS_PenumbraColor", 1f, 0.6f, 0.4f, 1f),
            T("_lilMCRPCSS_PenumbraColor2", 0.85f, 0.35f, 0.5f, 1f),
            // GTAO (shader defaults; the High tier overrides them)
            T("_MCR_GTAOReach", 0.01f, 0f, 0f, 0f),
            T("_MCR_GTAODepthReach", 0.05f, 0f, 0f, 0f),
            T("_MCR_GTAOSoftness", 0.6f, 0f, 0f, 0f),
            T("_MCR_GTAOFullSteps", 0f, 0f, 0f, 0f),
            T("_MCR_GTAOWideAmount", 0f, 0f, 0f, 0f),
            T("_MCR_GTAOWideReach", 0.06f, 0f, 0f, 0f),
            // Uzumore: reset non-mesh options back to defaults, keeping per-mesh Layer Offset (_MCR_UzuBias) and
            // avatar-scaled Reach (_MCR_UzuAmount) intact for Folder/Project batch edits.
            T("_MCR_UzuEnable", 1f, 0f, 0f, 0f),
            T("_MCR_UzuBrightness", 0.2f, 0f, 0f, 0f),
            T("_MCR_UzuBackReject", 0.5f, 0f, 0f, 0f),
            T("_MCR_UzuSelf", 0f, 0f, 0f, 0f),
            T("_MCR_UzuMaskAmount", 1f, 0f, 0f, 0f),
            // Depth Rim Light: enabled on all quality tiers (0..4), disabled on POI styles (5..8).
            // Written explicitly on every tier so applying a tier always resets custom edits.
            T("_MCR_DepthRimEnable", 1f, 0f, 0f, 0f),
            T("_MCR_DepthRimColor", 1f, 1f, 1f, 1f),
            T("_MCR_DepthRimIntensity", 0.85f, 0f, 0f, 0f),
            T("_MCR_DepthRimDirection", 1f, 0f, 0f, 0f),
            T("_MCR_DepthRimWidth", 2f, 0f, 0f, 0f),
            T("_MCR_DepthRimThreshold", 0.03f, 0f, 0f, 0f),
            T("_MCR_DepthRimPower", 2.5f, 0f, 0f, 0f),
            T("_MCR_DepthRimAlbedoTint", 0.25f, 0f, 0f, 0f),
            T("_MCR_DepthRimMaskAmount", 1f, 0f, 0f, 0f),
        };

        // The other tiers are the base (High) tier with these values changed.
        private static readonly KeyValuePair<string, Vector4>[] TierLightest_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 0f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 0f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 0.2f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0.5f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0.5943396f, 0.5943396f, 0.5943396f, 1f),
            T("_MCR_SSAOReach", 2.5f, 0f, 0f, 0f),
            T("_MCR_SSAODepthReach", 0.016f, 0f, 0f, 0f),
            T("_MCR_SSAOBias", 0f, 0f, 0f, 0f),
            T("_MCR_SSAOSpread", 0.6f, 0f, 0f, 0f),
            T("_MCR_SSAOEdgeReject", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", -1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 1.5f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 0f, 0f, 0f, 0f),
        });

        // Standard: Ray March Standard (no 2x2) from TierBase_, medium contact shadow, Low PCSS sampling.
        private static readonly KeyValuePair<string, Vector4>[] TierStandard_ = WithOverrides(new[]
        {
            T("_MCR_OccThickness", 0.005f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 0f, 0f, 0f, 0f),
        });

        // High: GTAO Fine with a soft gradient, medium contact shadow, Standard PCSS sampling (from TierBase_).
        private static readonly KeyValuePair<string, Vector4>[] HighOverrides =
        {
            T("_MCR_OccMethod", 2f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 2f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 1f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0.424528122f, 0.422525644f, 0.422525644f, 1f),
            T("_MCR_GTAOReach", 0.01f, 0f, 0f, 0f),
            T("_MCR_GTAODepthReach", 0.09f, 0f, 0f, 0f),
            T("_MCR_GTAOSoftness", 1f, 0f, 0f, 0f),
            T("_MCR_GTAOWideAmount", 0f, 0f, 0f, 0f),
            T("_MCR_GTAOWideReach", 0.06f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 1f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 2f, 0f, 0f, 0f),
        };
        private static readonly KeyValuePair<string, Vector4>[] TierHigh_ = WithOverrides(HighOverrides);

        // Light: the Lightest SSAO at Standard quality, a Low contact shadow, Low PCSS sampling and minimum blur 2.
        private static readonly KeyValuePair<string, Vector4>[] TierLight_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 0f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 1f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 0.2f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0.5f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0.5943396f, 0.5943396f, 0.5943396f, 1f),
            T("_MCR_SSAOReach", 2.5f, 0f, 0f, 0f),
            T("_MCR_SSAODepthReach", 0.016f, 0f, 0f, 0f),
            T("_MCR_SSAOBias", 0f, 0f, 0f, 0f),
            T("_MCR_SSAOSpread", 0.6f, 0f, 0f, 0f),
            T("_MCR_SSAOEdgeReject", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 0f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 2f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 0f, 0f, 0f, 0f),
        });

        // (TierStandard_ and TierHigh_ are defined above.)

        // Overkill: everything at the highest quality.
        private static readonly KeyValuePair<string, Vector4>[] TierOverkill_ = WithOverrides(new[]
        {
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            // Enough directions at this quality for a mostly fixed pattern: far less grain.
            T("_MCR_OccNoise", 0.2f, 0f, 0f, 0f),
            T("_MCR_OccThickness", 0.005f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 3f, 0f, 0f, 0f),
            T("_lilMCRPCSS_MinBlur", 3f, 0f, 0f, 0f),
            T("_lilMCRPCSS_Quality", 3f, 0f, 0f, 0f),
        });

        // Styles: looks to choose from, shown in their own block under the quality tiers. Each one is a tier of its own
        // (the High table with its overrides), so it can be applied, recorded and replaced like any other tier.

        // Deep soft creases: Soft SSAO at its best quality with a short Radius gathered near the pixel and the
        // contrast curve at its strongest (narrow, deep crease shading in the material's own color), and a soft-edged
        // contact shadow without the back side shade.
        private static readonly KeyValuePair<string, Vector4>[] TierStyleDeep_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 3f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccContrast", -1f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 0.2f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 1f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0f, 0f, 0f, 1f),
            T("_MCR_SSAOEdgeReject", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftRadius", 0.004f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.7f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.7f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0f, 0f, 0f, 1f),
            T("_MCR_ShadowLength", 0.0079f, 0f, 0f, 0f),
            T("_MCR_ShadowSoftness", 12.69f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 2f, 0f, 0f, 0f),
            T("_MCR_ShadowJitter", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0f, 0f, 0f, 0f),
            T("_MCR_DepthRimEnable", 0f, 0f, 0f, 0f),
        });

        // Soft pink: Soft SSAO at its best quality with a wide, gentle falloff, and a thin contact shadow without the
        // back side shade. The shading is a fixed skin-shadow pink on every material (Albedo Tint off).
        private static readonly KeyValuePair<string, Vector4>[] StylePinkOverrides =
        {
            T("_MCR_OccMethod", 3f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 0.8f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 0.2f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0.856f, 0.698f, 0.724f, 1f),
            T("_MCR_SoftRadius", 0.0165f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.22f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0.0025f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 0.4f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0.896f, 0.706f, 0.769f, 1f),
            T("_MCR_ShadowJitter", 1f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0f, 0f, 0f, 0f),
            T("_MCR_DepthRimEnable", 0f, 0f, 0f, 0f),
        };
        private static readonly KeyValuePair<string, Vector4>[] TierStylePink_ = WithOverrides(StylePinkOverrides);

        // Soft cyan: Soft pink with a pale cyan (#B2C9DA) for both the occlusion tint and the contact shadow.
        // (Soft SSAO only uses the near tint; the far tint is left alone so it cannot leak into another method.)
        private static readonly KeyValuePair<string, Vector4>[] TierStyleCyan_ = WithOverrides(StylePinkOverrides, new[]
        {
            T("_MCR_OccTintNear", 0.698f, 0.788f, 0.855f, 1f),
            T("_MCR_ShadowColor", 0.698f, 0.788f, 0.855f, 1f),
        });

        // Standard: Soft SSAO at its best quality with a medium Radius and a plain black tint, and a longer gray contact
        // shadow with most of the back side shade.
        private static readonly KeyValuePair<string, Vector4>[] TierStyleStd_ = WithOverrides(new[]
        {
            T("_MCR_OccMethod", 3f, 0f, 0f, 0f),
            T("_MCR_OccQuality", 3f, 0f, 0f, 0f),
            T("_MCR_OccAmount", 1f, 0f, 0f, 0f),
            T("_MCR_OccContrast", -0.2f, 0f, 0f, 0f),
            T("_MCR_OccNoise", 0.2f, 0f, 0f, 0f),
            T("_MCR_OccAlbedoTint", 0f, 0f, 0f, 0f),
            T("_MCR_OccTintNear", 0f, 0f, 0f, 1f),
            T("_MCR_SSAOEdgeReject", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftRadius", 0.009f, 0f, 0f, 0f),
            T("_MCR_SoftDepthReach", 0.3f, 0f, 0f, 0f),
            T("_MCR_SoftFocus", 0.38f, 0f, 0f, 0f),
            T("_MCR_SoftLift", 0.09f, 0f, 0f, 0f),
            T("_MCR_SoftBias", 0.0006f, 0f, 0f, 0f),
            T("_MCR_SoftClean", 0.38f, 0f, 0f, 0f),
            T("_MCR_ShadowIntensity", 0.865f, 0f, 0f, 0f),
            T("_MCR_ShadowColor", 0.311f, 0.311f, 0.311f, 1f),
            T("_MCR_ShadowLength", 0.05f, 0f, 0f, 0f),
            T("_MCR_ShadowThickness", 0.003f, 0f, 0f, 0f),
            // Keeps surfaces that face away from the light from shading themselves (long shadow, thick occluder).
            T("_MCR_ShadowNormalReject", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowSoftness", 0f, 0f, 0f, 0f),
            T("_MCR_ShadowQuality", 2f, 0f, 0f, 0f),
            T("_MCR_ShadowJitter", 0.5f, 0f, 0f, 0f),
            T("_MCR_ShadowBackShade", 0.75f, 0f, 0f, 0f),
            T("_MCR_ShadowEdgeWarmth", 0f, 0f, 0f, 0f),
            T("_MCR_DepthRimEnable", 0f, 0f, 0f, 0f),
        });

        // The base table with the override lists applied in order (a later list wins).
        private static KeyValuePair<string, Vector4>[] WithOverrides(params KeyValuePair<string, Vector4>[][] overrideLists)
        {
            var result = (KeyValuePair<string, Vector4>[])TierBase_.Clone();
            foreach(var overrides in overrideLists)
            {
                for(int i = 0; i < result.Length; i++)
                {
                    foreach(var o in overrides) if(o.Key == result[i].Key) result[i] = o;
                }
            }
            return result;
        }

        private static KeyValuePair<string, Vector4>[] TierValues(int tier)
        {
            switch(tier)
            {
                case TierLightest: return TierLightest_;
                case TierLight: return TierLight_;
                case TierHigh: return TierHigh_;
                case TierOverkill: return TierOverkill_;
                case TierStyleDeep: return TierStyleDeep_;
                case TierStylePink: return TierStylePink_;
                case TierStyleCyan: return TierStyleCyan_;
                case TierStyleStd: return TierStyleStd_;
                default: return TierStandard_;
            }
        }

        /// <summary>Applies a quality tier to one material. The caller records Undo and marks it dirty.</summary>
        public static void ApplyTier(Material m, int tier)
        {
            if(m == null || m.shader == null || !m.HasProperty(PropOccMethod)) return;
            bool isFur = m.shader.name.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0;
            KeyValuePair<string, Vector4>[] values = TierValues(tier);
            foreach(var kv in values)
            {
                if(kv.Key == PropOccMethod) { SwitchOccMethod(m, kv.Value.x); break; }
            }
            foreach(var kv in values)
            {
                if(kv.Key == PropOccMethod) continue;
                if(isFur && (kv.Key == "_MCR_OccEnable" || kv.Key == "_MCR_ShadowEnable" || kv.Key == "_MCR_DepthRimEnable")) continue;
                SetValue(m, kv.Key, kv.Value);
            }
            int applied = tier >= TierLightest && tier <= TierMax ? tier : TierStandard;
            m.SetOverrideTag(TierTag, applied.ToString(System.Globalization.CultureInfo.InvariantCulture));
            m.SetOverrideTag(LegacyTierTag, "");
            SyncShaderKeywords(m);
        }

        // The tier last applied to a material is kept in an override tag, so lilMCR PCSS can follow it when it is set up later.
        // "MCR_Tier" is an older 4-tier numbering (0 Lightest, 1 Light, 2 High, 3 Overkill), still read for older materials.
        private const string TierTag = "MCR_Tier2";
        private const string LegacyTierTag = "MCR_Tier";
        private static readonly int[] LegacyTierMap = { TierLightest, TierLight, TierHigh, TierOverkill };

        /// <summary>The quality tier last applied to the material, or -1 (never applied, or reset since).</summary>
        public static int AppliedTier(Material m)
        {
            if(m == null) return -1;
            var ns = System.Globalization.NumberStyles.Integer;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            int t;
            if(int.TryParse(m.GetTag(TierTag, false, ""), ns, ci, out t))
                return t >= TierLightest && t <= TierMax ? t : -1;
            if(int.TryParse(m.GetTag(LegacyTierTag, false, ""), ns, ci, out t) && t >= 0 && t < LegacyTierMap.Length)
                return LegacyTierMap[t];
            return -1;
        }

        /// <summary>The quality tier applied to most of the avatar's materials, or -1 when none has one.</summary>
        public static int AppliedTier(GameObject avatar)
        {
            if(avatar == null) return -1;
            int[] votes = new int[TierMax + 1];
            var seen = new HashSet<Material>();
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || !seen.Add(m)) continue;
                    int t = AppliedTier(m);
                    if(t >= 0) votes[t]++;
                }
            }
            int best = -1;
            for(int t = 0; t < votes.Length; t++) if(votes[t] > 0 && (best < 0 || votes[t] > votes[best])) best = t;
            return best;
        }

        /// <summary>Writes only the tier values whose names start with prefix (lilMCR PCSS values after its shader swap).</summary>
        public static void ApplyTierValues(Material m, int tier, string prefix)
        {
            if(m == null || m.shader == null) return;
            foreach(var kv in TierValues(tier)) if(kv.Key.StartsWith(prefix, StringComparison.Ordinal)) SetValue(m, kv.Key, kv.Value);
        }

        /// <summary>Per-avatar part of a tier that lives outside Macaron. lilMCR PCSS registers the shadow map
        /// resolution of its light here (Macaron cannot reference the add-on's assembly).</summary>
        public static event Action<GameObject, int> TierAppliedToAvatar;

        /// <summary>Call after ApplyTier on an avatar's materials.</summary>
        public static void ApplyTierToAvatar(GameObject avatar, int tier) { ApplyTierToAvatar(avatar, tier, null); }

        /// <summary>ApplyTierToAvatar that leaves the given materials alone (the Converter's excluded materials).</summary>
        public static void ApplyTierToAvatar(GameObject avatar, int tier, ICollection<Material> exclude)
        {
            string unused;
            ApplyTierToAvatar(avatar, tier, exclude, out unused);
        }

        internal static void ApplyTierToAvatar(GameObject avatar, int tier, ICollection<Material> exclude, out string uzumoreMessage)
        {
            uzumoreMessage = "";
            if(avatar == null) return;
            // The tier reset Uzumore's Reach / Layer Offset: set them for this avatar again.
            uzumoreMessage = MacaronUzumore.Setup(avatar, exclude);
            if(TierAppliedToAvatar != null) TierAppliedToAvatar(avatar, tier);
        }

        /// <summary>ApplyTier for several materials with one Undo step. Returns the number changed.</summary>
        public static int ApplyTier(IEnumerable<Material> materials, int tier)
        {
            var list = new List<Material>();
            foreach(Material m in materials) if(m != null && m.HasProperty(PropOccMethod) && !list.Contains(m)) list.Add(m);
            if(list.Count == 0) return 0;
            Undo.RecordObjects(list.ToArray(), "Macaron Quality Tier");
            foreach(Material m in list)
            {
                ApplyTier(m, tier);
                EditorUtility.SetDirty(m);
            }
            return list.Count;
        }

        // Highest value of _MCR_OccMethod (0 SSAO, 1 Ray March, 2 GTAO, 3 Soft SSAO).
        public const int MaxOccMethod = 3;

        public static void ClearOccMethodStore(Material m)
        {
            if(m == null) return;
            for(int method = 0; method <= MaxOccMethod; method++) m.SetOverrideTag(OccStoreTagName(method), "");
        }

        // Float / Range / Color / Vector properties only: name=x,y,z,w;...
        private static string SerializeProps(Material m, string[] names)
        {
            var sb = new System.Text.StringBuilder();
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach(string name in names)
            {
                int i = m.shader.FindPropertyIndex(name);
                if(i < 0) continue;
                Vector4 v = GetValue(m, name, m.shader.GetPropertyType(i));
                sb.Append(name).Append('=')
                  .Append(v.x.ToString("R", ci)).Append(',').Append(v.y.ToString("R", ci)).Append(',')
                  .Append(v.z.ToString("R", ci)).Append(',').Append(v.w.ToString("R", ci)).Append(';');
            }
            return sb.ToString();
        }

        private static void DeserializeProps(Material m, string data)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach(string entry in data.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = entry.IndexOf('=');
                if(eq <= 0) continue;
                string name = entry.Substring(0, eq);
                if(Array.IndexOf(OccSharedProps, name) < 0) continue;      // only the shared settings
                string[] parts = entry.Substring(eq + 1).Split(',');
                if(parts.Length != 4) continue;
                var v = new Vector4();
                bool ok = true;
                for(int c = 0; c < 4; c++)
                {
                    float f;
                    if(!float.TryParse(parts[c], System.Globalization.NumberStyles.Float, ci, out f)) { ok = false; break; }
                    v[c] = f;
                }
                if(ok) SetValue(m, name, v);
            }
        }

        private static Vector4 GetValue(Material m, string name, UnityEngine.Rendering.ShaderPropertyType type)
        {
            if(type == UnityEngine.Rendering.ShaderPropertyType.Color) { Color c = m.GetColor(name); return new Vector4(c.r, c.g, c.b, c.a); }
            if(type == UnityEngine.Rendering.ShaderPropertyType.Vector) return m.GetVector(name);
            return new Vector4(m.GetFloat(name), 0, 0, 0);
        }

        private static void SetValue(Material m, string name, Vector4 v)
        {
            int i = m.shader.FindPropertyIndex(name);
            if(i < 0) return;
            var type = m.shader.GetPropertyType(i);
            if(type == UnityEngine.Rendering.ShaderPropertyType.Color) m.SetColor(name, new Color(v.x, v.y, v.z, v.w));
            else if(type == UnityEngine.Rendering.ShaderPropertyType.Vector) m.SetVector(name, v);
#if UNITY_2021_1_OR_NEWER
            else if(type == UnityEngine.Rendering.ShaderPropertyType.Int) m.SetInt(name, Mathf.RoundToInt(v.x));
#endif
            else if(type == UnityEngine.Rendering.ShaderPropertyType.Float || type == UnityEngine.Rendering.ShaderPropertyType.Range) m.SetFloat(name, v.x);
        }

        private static bool IsAtDefault(Material m, string name)
        {
            int i = m.shader.FindPropertyIndex(name);
            if(i < 0) return false;
            var type = m.shader.GetPropertyType(i);
            Vector4 cur = GetValue(m, name, type);
            Vector4 def = type == UnityEngine.Rendering.ShaderPropertyType.Vector || type == UnityEngine.Rendering.ShaderPropertyType.Color
                ? m.shader.GetPropertyDefaultVectorValue(i)
                : new Vector4(m.shader.GetPropertyDefaultFloatValue(i), 0, 0, 0);
            return (cur - def).sqrMagnitude < 1e-10f;
        }

        public static void ResetPropertyToDefault(Material m, string name, bool includeTextures = true)
        {
            if(m == null || m.shader == null) return;
            int i = m.shader.FindPropertyIndex(name);
            if(i < 0) return;
            int space;
            Vector3 direction;
            if((name == PropShadowDirection || name == PropShadowSpace) && TryGetConvertedDirection(m, out space, out direction))
            {
                // The direction chosen in the Converter is this material's default.
                if(name == PropShadowDirection) m.SetVector(name, new Vector4(direction.x, direction.y, direction.z, 0f));
                else m.SetFloat(name, space);
                return;
            }
            SetToDefault(m, m.shader, i, includeTextures);
        }

        private static void SetToDefault(Material m, Shader shader, int i, bool includeTextures)
        {
            string name = shader.GetPropertyName(i);
            switch(shader.GetPropertyType(i))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    m.SetFloat(name, shader.GetPropertyDefaultFloatValue(i));
                    break;
                case ShaderPropertyType.Color:
                    m.SetColor(name, shader.GetPropertyDefaultVectorValue(i));
                    break;
                case ShaderPropertyType.Vector:
                    m.SetVector(name, shader.GetPropertyDefaultVectorValue(i));
                    break;
                case ShaderPropertyType.Texture:
                    if(!includeTextures) break;
                    m.SetTexture(name, null);
                    m.SetTextureScale(name, Vector2.one);
                    m.SetTextureOffset(name, Vector2.zero);
                    break;
            }
        }

        /// <summary>Copies one property (any type) from src to dst. Both must have it.</summary>
        public static void CopyProperty(Material src, Material dst, string name)
        {
            if(src == null || dst == null || dst.shader == null) return;
            if(!src.HasProperty(name) || !dst.HasProperty(name)) return;
            int i = dst.shader.FindPropertyIndex(name);
            if(i < 0) return;
            switch(dst.shader.GetPropertyType(i))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    dst.SetFloat(name, src.GetFloat(name));
                    break;
                case ShaderPropertyType.Color:
                    dst.SetColor(name, src.GetColor(name));
                    break;
                case ShaderPropertyType.Vector:
                    dst.SetVector(name, src.GetVector(name));
                    break;
                case ShaderPropertyType.Texture:
                    dst.SetTexture(name, src.GetTexture(name));
                    dst.SetTextureScale(name, src.GetTextureScale(name));
                    dst.SetTextureOffset(name, src.GetTextureOffset(name));
                    break;
            }
        }

        public static Vector3 DefaultDirection()
        {
            Shader s = MainShader;
            if(s != null)
            {
                int i = s.FindPropertyIndex(PropShadowDirection);
                if(i >= 0)
                {
                    Vector4 v = s.GetPropertyDefaultVectorValue(i);
                    Vector3 d = new Vector3(v.x, v.y, v.z);
                    if(d.sqrMagnitude > 1e-6f) return d.normalized;
                }
            }
            return new Vector3(-0.35820895f, 0.23880596f, 0.9025841f).normalized;
        }

        /// <summary>The shader default of the Contact Shadow "方向基準" (0 Avatar / 1 Camera / 2 World).</summary>
        public static int DefaultSpace()
        {
            Shader s = MainShader;
            if(s != null)
            {
                int i = s.FindPropertyIndex(PropShadowSpace);
                if(i >= 0) return Mathf.Clamp(Mathf.RoundToInt(s.GetPropertyDefaultFloatValue(i)), 0, 2);
            }
            return 0;
        }

        //------------------------------------------------------------------------------------------
        // Direction chosen in the Converter. It is the "default" of the material from then on: the reset buttons and the
        // direction pad's "恢復預設方向" use it instead of the shader default.

        private const string ConvertedDirectionTag = "MCR_ConvertDir";

        public static void SetConvertedDirection(Material m, int space, Vector3 direction)
        {
            if(m == null) return;
            if(direction.sqrMagnitude < 1e-6f) direction = Vector3.up;
            direction.Normalize();
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            m.SetOverrideTag(ConvertedDirectionTag, string.Format(ci, "{0:R},{1:R},{2:R},{3}", direction.x, direction.y, direction.z, space));
        }

        /// <summary>The direction / space written by the Converter. false for materials converted before it was recorded.</summary>
        public static bool TryGetConvertedDirection(Material m, out int space, out Vector3 direction)
        {
            space = DefaultSpace();
            direction = DefaultDirection();
            if(m == null) return false;
            string[] parts = m.GetTag(ConvertedDirectionTag, false, "").Split(',');
            if(parts.Length != 4) return false;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var ns = System.Globalization.NumberStyles.Float;
            float x, y, z;
            int sp;
            if(!float.TryParse(parts[0], ns, ci, out x) || !float.TryParse(parts[1], ns, ci, out y) || !float.TryParse(parts[2], ns, ci, out z)
                || !int.TryParse(parts[3], System.Globalization.NumberStyles.Integer, ci, out sp)) return false;
            Vector3 d = new Vector3(x, y, z);
            if(d.sqrMagnitude < 1e-6f) return false;
            space = Mathf.Clamp(sp, 0, 2);
            direction = d.normalized;
            return true;
        }

        /// <summary>Reset target of the direction pad: the conversion direction when it was made in the same space, else the shader default.</summary>
        public static Vector3 DefaultDirectionFor(Material m, int space)
        {
            int convertedSpace;
            Vector3 d;
            return TryGetConvertedDirection(m, out convertedSpace, out d) && convertedSpace == space ? d : DefaultDirection();
        }

        public static void ApplyDirection(Material m, int space, Vector3 direction)
        {
            if(m == null) return;
            if(direction.sqrMagnitude < 1e-6f) direction = Vector3.up;
            direction.Normalize();
            if(m.HasProperty(PropShadowSpace)) m.SetFloat(PropShadowSpace, space);
            if(m.HasProperty(PropShadowDirection)) m.SetVector(PropShadowDirection, new Vector4(direction.x, direction.y, direction.z, 0f));
        }

        //------------------------------------------------------------------------------------------
        // Avatar axis ("跟隨角色" space)
        //
        // The shader turns the direction into object space with _MCR_AvatarBasisX/Y/Z and then uses
        // unity_ObjectToWorld. For a SkinnedMeshRenderer that matrix is the root bone (or the renderer
        // when there is no root bone), so the axes are written in that space.
        //   X = right as seen from the front (= the avatar's left), Y = up, Z = the avatar's front.

        public static Transform ObjectSpaceTransform(Renderer r)
        {
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            if(smr != null && smr.rootBone != null) return smr.rootBone;
            return r.transform;
        }

        public static void ComputeAvatarBasis(Renderer r, Transform avatarRoot, out Vector3 bx, out Vector3 by, out Vector3 bz)
        {
            Transform root = avatarRoot != null ? avatarRoot : r.transform.root;
            Matrix4x4 worldToObject = ObjectSpaceTransform(r).worldToLocalMatrix;
            bx = SafeNormalize(worldToObject.MultiplyVector(-root.right), Vector3.left);
            by = SafeNormalize(worldToObject.MultiplyVector(root.up), Vector3.up);
            bz = SafeNormalize(worldToObject.MultiplyVector(root.forward), Vector3.forward);
        }

        public static void WriteAvatarBasis(Material m, Renderer r, Transform avatarRoot)
        {
            if(m == null || r == null || !m.HasProperty(BasisProps[0])) return;
            Vector3 bx, by, bz;
            ComputeAvatarBasis(r, avatarRoot, out bx, out by, out bz);
            m.SetVector(BasisProps[0], new Vector4(bx.x, bx.y, bx.z, 0f));
            m.SetVector(BasisProps[1], new Vector4(by.x, by.y, by.z, 0f));
            m.SetVector(BasisProps[2], new Vector4(bz.x, bz.y, bz.z, 0f));
        }

        private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        {
            return v.sqrMagnitude > 1e-10f ? v.normalized : fallback;
        }

        /// <summary>VRC Avatar Descriptor above t, else the top-most Animator, else the hierarchy root.</summary>
        public static Transform FindAvatarRoot(Transform t)
        {
            Transform animatorRoot = null;
            for(Transform cur = t; cur != null; cur = cur.parent)
            {
                foreach(Component c in cur.GetComponents<Component>())
                {
                    if(c != null && c.GetType().Name == "VRCAvatarDescriptor") return cur;
                }
                if(cur.GetComponent<Animator>() != null) animatorRoot = cur;
            }
            return animatorRoot != null ? animatorRoot : (t != null ? t.root : null);
        }

        /// <summary>Renderers of an avatar, SkinnedMeshRenderers first (their space wins when a material is shared).</summary>
        public static List<Renderer> AvatarRenderers(GameObject avatar)
        {
            List<Renderer> list = new List<Renderer>();
            if(avatar == null) return list;
            list.AddRange(avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            foreach(Renderer r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                if(r is SkinnedMeshRenderer) continue;
                if(r is MeshRenderer) list.Add(r);
            }
            return list;
        }

        /// <summary>Writes the avatar axis of every given material that appears in the avatar. Returns the count.</summary>
        public static int WriteAvatarBasisForAvatar(GameObject avatar, ICollection<Material> only)
        {
            if(avatar == null) return 0;
            HashSet<Material> done = new HashSet<Material>();
            foreach(Renderer r in AvatarRenderers(avatar))
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || done.Contains(m) || !IsMacaronMaterial(m)) continue;
                    if(only != null && !only.Contains(m)) continue;
                    WriteAvatarBasis(m, r, avatar.transform);
                    EditorUtility.SetDirty(m);
                    done.Add(m);
                }
            }
            return done.Count;
        }

        /// <summary>Finds the materials in the open scenes and writes their avatar axis. Returns the count.</summary>
        public static int WriteAvatarBasisFromScene(ICollection<Material> materials)
        {
            HashSet<Material> done = new HashSet<Material>();
            List<Renderer> renderers = new List<Renderer>();
            renderers.AddRange(UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>(true));
            renderers.AddRange(UnityEngine.Object.FindObjectsOfType<MeshRenderer>(true));
            foreach(Renderer r in renderers)
            {
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null || done.Contains(m) || !materials.Contains(m)) continue;
                    WriteAvatarBasis(m, r, FindAvatarRoot(r.transform));
                    EditorUtility.SetDirty(m);
                    done.Add(m);
                }
            }
            return done.Count;
        }

        //------------------------------------------------------------------------------------------
        // Misc

        // Creates an asset folder and any missing parents, deepest existing ancestor first (recursive).
        public static void EnsureFolder(string assetPath)
        {
            string path = assetPath.Replace('\\', '/').TrimEnd('/');
            if(path.Length == 0 || AssetDatabase.IsValidFolder(path)) return;
            int cut = path.LastIndexOf('/');
            if(cut <= 0) return;                      // "Assets" itself always exists
            string parent = path.Substring(0, cut);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(cut + 1));
        }

        private static readonly HashSet<char> InvalidFileChars = new HashSet<char>(System.IO.Path.GetInvalidFileNameChars());

        // One pass over the name with a single buffer (instead of one string copy per invalid character).
        public static string SafeFileName(string name)
        {
            if(string.IsNullOrEmpty(name)) return "Avatar";
            char[] chars = name.ToCharArray();
            for(int i = 0; i < chars.Length; i++) if(InvalidFileChars.Contains(chars[i])) chars[i] = '_';
            string safe = new string(chars).Trim();
            return safe.Length == 0 ? "Avatar" : safe;
        }

        //------------------------------------------------------------------------------------------
        // Cross-avatar asset ownership (unloaded Prefabs, Scenes, AnimatorControllers, AnimationClips)

        private const double OwnershipCacheTtlSeconds = 2.0;
        private static int s_ownershipCacheAvatarId;
        private static double s_ownershipCacheExpiresAt;
        private static readonly Dictionary<string, bool> s_ownershipDiskCache = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_ownershipProtectedPaths = new HashSet<string>(StringComparer.Ordinal);
        private static readonly int[] HexNibbleLut = CreateHexNibbleLut();

        private sealed class GuidNeedle
        {
            public byte[] Bytes;
            public List<string> CandidatePaths;
        }

        private static int[] CreateHexNibbleLut()
        {
            var lut = new int[256];
            for(int i = 0; i < lut.Length; i++) lut[i] = -1;
            for(int c = '0'; c <= '9'; c++) lut[c] = c - '0';
            for(int c = 'a'; c <= 'f'; c++) lut[c] = 10 + c - 'a';
            return lut;
        }

        /// <summary>Clears cached cross-avatar disk scan results after asset topology changes.</summary>
        public static void InvalidateOwnershipCache()
        {
            s_ownershipCacheExpiresAt = 0.0;
            s_ownershipDiskCache.Clear();
            s_ownershipProtectedPaths.Clear();
            s_variantChildren = null;
        }

        // Material Variant tree of the project: parent .mat path -> child variant .mat paths (direct children only).
        // Built from the "m_Parent:" line of each .mat (text) or its direct dependencies (binary), cached until an
        // asset import/move/delete invalidates the ownership cache, or for VariantMapTtlSeconds at most.
        private const double VariantMapTtlSeconds = 30.0;
        private static Dictionary<string, List<string>> s_variantChildren;
        private static double s_variantChildrenExpiresAt;

        private static Dictionary<string, List<string>> MaterialVariantChildren()
        {
            double now = EditorApplication.timeSinceStartup;
            if(s_variantChildren != null && now < s_variantChildrenExpiresAt) return s_variantChildren;

            var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            var matPaths = new List<string>(guids.Length);
            for(int i = 0; i < guids.Length; i++)
            {
                string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                if(!string.IsNullOrEmpty(p) && p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) matPaths.Add(p);
            }

            // child path -> parent GUID (text files, read in parallel); binary files resolved on the main thread.
            var parentGuidOf = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            var binary = new ConcurrentBag<string>();
            // Only the head of each file is read: Unity writes m_Parent right after m_Name / m_Shader of the material, so a
            // project with thousands of materials is not read in full every time (files without it are not variants).
            Parallel.ForEach(matPaths, () => new byte[4096], (p, loopState, buf) =>
            {
                try
                {
                    int read;
                    using(var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
                        read = fs.Read(buf, 0, buf.Length);
                    string text = Encoding.UTF8.GetString(buf, 0, Math.Max(read, 0));
                    if(!text.StartsWith("%YAML", StringComparison.Ordinal)) { binary.Add(p); return buf; }
                    int at = text.IndexOf("m_Parent: {fileID: ", StringComparison.Ordinal);
                    if(at < 0) return buf;
                    int g = text.IndexOf("guid: ", at, Math.Min(96, text.Length - at), StringComparison.Ordinal);
                    if(g < 0 || g + 6 + 32 > text.Length) return buf;   // "m_Parent: {fileID: 0}" = not a variant
                    string guid = text.Substring(g + 6, 32);
                    parentGuidOf[p] = guid;
                }
                catch(Exception) { binary.Add(p); }
                return buf;
            }, _ => { });

            foreach(var kv in parentGuidOf)
            {
                string parentPath = AssetDatabase.GUIDToAssetPath(kv.Value);
                if(string.IsNullOrEmpty(parentPath)) continue;
                AddVariantEdge(map, parentPath, kv.Key);
            }
            foreach(string p in binary)
            {
                foreach(string dep in AssetDatabase.GetDependencies(p, false))
                {
                    if(dep != p && dep.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) AddVariantEdge(map, dep, p);
                }
            }

            s_variantChildren = map;
            s_variantChildrenExpiresAt = now + VariantMapTtlSeconds;
            return map;
        }

        private static void AddVariantEdge(Dictionary<string, List<string>> map, string parentPath, string childPath)
        {
            List<string> list;
            if(!map.TryGetValue(parentPath, out list))
            {
                list = new List<string>(1);
                map.Add(parentPath, list);
            }
            if(!list.Contains(childPath)) list.Add(childPath);
        }

        // Every Material Variant that inherits (directly or through other variants) from a candidate material, mapped
        // to the candidates it inherits from. A change to a candidate shows up in all of them, so a reference to any of
        // them outside the avatar counts as a reference to the candidate. Null when no candidate is a .mat.
        private static Dictionary<string, List<string>> CollectVariantDescendants(HashSet<string> candidates)
        {
            bool anyMaterial = false;
            foreach(string cp in candidates)
            {
                if(cp.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) { anyMaterial = true; break; }
            }
            if(!anyMaterial) return null;

            Dictionary<string, List<string>> children = MaterialVariantChildren();
            if(children.Count == 0) return null;
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach(string cp in candidates)
            {
                if(!cp.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;
                var visited = new HashSet<string>(StringComparer.Ordinal) { cp };
                var queue = new Queue<string>();
                queue.Enqueue(cp);
                while(queue.Count > 0)
                {
                    List<string> kids;
                    if(!children.TryGetValue(queue.Dequeue(), out kids)) continue;
                    foreach(string kid in kids)
                    {
                        if(!visited.Add(kid)) continue;   // also guards against a broken parent cycle
                        queue.Enqueue(kid);
                        AddVariantEdge(result, kid, cp);
                    }
                }
            }
            return result.Count > 0 ? result : null;
        }

        public static void MarkAssetExclusiveForAvatar(string assetPath, GameObject avatar)
        {
            if(string.IsNullOrEmpty(assetPath)) return;
            int avatarId = avatar != null ? avatar.GetInstanceID() : 0;
            double now = EditorApplication.timeSinceStartup;
            if(s_ownershipCacheAvatarId != avatarId || now >= s_ownershipCacheExpiresAt)
            {
                s_ownershipDiskCache.Clear();
                s_ownershipProtectedPaths.Clear();
                s_ownershipCacheAvatarId = avatarId;
            }
            s_ownershipDiskCache[assetPath] = false;
            s_ownershipProtectedPaths.Add(assetPath);
            s_ownershipCacheExpiresAt = now + OwnershipCacheTtlSeconds;
        }

        internal static bool ShouldInvalidateOwnershipCache(string[] importedAssets, string[] deletedAssets, string[] movedAssets)
        {
            if((deletedAssets != null && deletedAssets.Length > 0) || (movedAssets != null && movedAssets.Length > 0))
                return true;
            if(importedAssets == null || importedAssets.Length == 0) return false;
            for(int i = 0; i < importedAssets.Length; i++)
            {
                string p = importedAssets[i];
                if(string.IsNullOrEmpty(p) || s_ownershipProtectedPaths.Contains(p)) continue;
                string ext = System.IO.Path.GetExtension(p);
                if(string.Equals(ext, ".prefab", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".unity", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".controller", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".overrideController", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".anim", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".mat", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>True when assetPath is referenced by any Renderer, Animator/MA MergeAnimator, Prefab, unloaded Scene, or unattached animation asset outside avatar.</summary>
        public static bool IsAssetReferencedOutsideAvatar(string assetPath, GameObject avatar)
        {
            if(string.IsNullOrEmpty(assetPath)) return false;
            return FindExternallyReferencedAssets(avatar, new[] { assetPath }).Contains(assetPath);
        }

        /// <summary>
        /// Returns the subset of candidateAssetPaths referenced outside avatar (in open scenes, other Prefabs/Variants,
        /// unloaded Scenes, or standalone AnimatorControllers/AnimationClips not owned by avatar).
        /// Excludes avatar's own live references, own Prefab asset, and own animator dependency tree so repeated updates preserve GUIDs.
        /// </summary>
        public static HashSet<string> FindExternallyReferencedAssets(GameObject avatar, IEnumerable<string> candidateAssetPaths)
        {
            var external = new HashSet<string>(StringComparer.Ordinal);
            if(candidateAssetPaths == null) return external;

            var candidates = new HashSet<string>(StringComparer.Ordinal);
            foreach(string p in candidateAssetPaths)
            {
                if(!string.IsNullOrEmpty(p)) candidates.Add(p);
            }
            if(candidates.Count == 0) return external;

            Type mergeType = FindReflectionType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator", "ModularAvatarMergeAnimator");

            // Material Variants inheriting from a candidate: a reference to one of them is a reference to the candidate.
            Dictionary<string, List<string>> variantOf = CollectVariantDescendants(candidates);
            Action<string> hit = p =>
            {
                if(string.IsNullOrEmpty(p)) return;
                if(candidates.Contains(p)) external.Add(p);
                List<string> ancestors;
                if(variantOf != null && variantOf.TryGetValue(p, out ancestors))
                {
                    for(int i = 0; i < ancestors.Count; i++) external.Add(ancestors[i]);
                }
            };

            // 1. Live objects in open scenes outside avatar (captures unsaved edits in loaded scenes, < 1 ms).
            foreach(Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
            {
                if(r == null || EditorUtility.IsPersistent(r)) continue;
                if(avatar != null && r.transform.IsChildOf(avatar.transform)) continue;
                foreach(Material m in r.sharedMaterials)
                {
                    if(m == null) continue;
                    hit(AssetDatabase.GetAssetPath(m));
                    // In-memory parent chain too (covers a variant that is not saved yet, or not a .mat file).
                    Material parent = m.isVariant ? m.parent : null;
                    for(int depth = 0; parent != null && depth < 16; depth++)
                    {
                        string pp = AssetDatabase.GetAssetPath(parent);
                        if(!string.IsNullOrEmpty(pp) && candidates.Contains(pp)) external.Add(pp);
                        parent = parent.isVariant ? parent.parent : null;
                    }
                }
            }

            bool allControllers = true;
            foreach(string cp in candidates)
            {
                if(!IsControllerAssetPath(cp)) { allControllers = false; break; }
            }

            var checkedExternalAnimAssets = new HashSet<string>(StringComparer.Ordinal);
            Action<UnityEngine.Object> checkExternalAnimAsset = obj =>
            {
                if(obj == null) return;
                string p = AssetDatabase.GetAssetPath(obj);
                if(!string.IsNullOrEmpty(p) && checkedExternalAnimAssets.Add(p))
                {
                    hit(p);
                    if(!allControllers)
                    {
                        foreach(string dep in AssetDatabase.GetDependencies(p, false)) hit(dep);
                    }
                }
                if(allControllers)
                {
                    var ov = obj as AnimatorOverrideController;
                    if(ov != null && ov.runtimeAnimatorController != null)
                    {
                        string bp = AssetDatabase.GetAssetPath(ov.runtimeAnimatorController);
                        if(!string.IsNullOrEmpty(bp) && candidates.Contains(bp)) external.Add(bp);
                    }
                    return;
                }
                var rc = obj as RuntimeAnimatorController;
                if(rc != null)
                {
                    foreach(AnimationClip clip in rc.animationClips)
                    {
                        if(clip == null) continue;
                        string cp = AssetDatabase.GetAssetPath(clip);
                        if(string.IsNullOrEmpty(cp) || !checkedExternalAnimAssets.Add(cp)) continue;
                        hit(cp);
                        foreach(string dep in AssetDatabase.GetDependencies(cp, false)) hit(dep);
                    }
                }
            };

            foreach(Animator anim in UnityEngine.Object.FindObjectsOfType<Animator>(true))
            {
                if(anim == null || EditorUtility.IsPersistent(anim)) continue;
                if(avatar != null && anim.transform.IsChildOf(avatar.transform)) continue;
                if(anim.runtimeAnimatorController != null)
                    checkExternalAnimAsset(anim.runtimeAnimatorController);
            }
#if VRC_SDK_VRCSDK3
            foreach(VRCAvatarDescriptor desc in UnityEngine.Object.FindObjectsOfType<VRCAvatarDescriptor>(true))
            {
                if(desc == null || EditorUtility.IsPersistent(desc)) continue;
                if(avatar != null && desc.transform.IsChildOf(avatar.transform)) continue;
                CollectVrcDescriptorControllers(desc, checkExternalAnimAsset);
            }
#endif
            if(mergeType != null)
            {
                foreach(UnityEngine.Object obj in UnityEngine.Object.FindObjectsOfType(mergeType, true))
                {
                    Component c = obj as Component;
                    if(c == null || EditorUtility.IsPersistent(c)) continue;
                    if(avatar != null && c.transform.IsChildOf(avatar.transform)) continue;
                    UnityEngine.Object ctrl = ReadObjectMember(c, "animator");
                    if(ctrl != null) checkExternalAnimAsset(ctrl);
                }
            }

            string selfPrefabPath = null;
            if(avatar != null)
            {
#if UNITY_2021_2_OR_NEWER
                var stage = PrefabStageUtility.GetPrefabStage(avatar);
                if(stage != null && !string.IsNullOrEmpty(stage.assetPath) && avatar.transform == stage.prefabContentsRoot.transform)
                    selfPrefabPath = stage.assetPath;
#endif
                if(string.IsNullOrEmpty(selfPrefabPath) && PrefabUtility.GetNearestPrefabInstanceRoot(avatar) == avatar)
                    selfPrefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(avatar);
            }

            var nestedSelfPrefabPaths = CollectNestedPrefabPaths(avatar, selfPrefabPath);
            if(nestedSelfPrefabPaths.Count > 0)
            {
                foreach(Transform tr in UnityEngine.Object.FindObjectsOfType<Transform>(true))
                {
                    if(tr == null || EditorUtility.IsPersistent(tr)) continue;
                    if(avatar != null && tr.IsChildOf(avatar.transform)) continue;
                    GameObject go = tr.gameObject;
                    if(!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                    string extPrefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                    if(string.IsNullOrEmpty(extPrefabPath) || !nestedSelfPrefabPaths.Contains(extPrefabPath)) continue;
                    nestedSelfPrefabPaths.Remove(extPrefabPath);
                    foreach(string dep in AssetDatabase.GetDependencies(extPrefabPath, true)) hit(dep);
                }
            }
            if(external.Count == candidates.Count) return external;

            int avatarId = avatar != null ? avatar.GetInstanceID() : 0;
            double now = EditorApplication.timeSinceStartup;
            bool cacheValid = s_ownershipCacheAvatarId == avatarId && now < s_ownershipCacheExpiresAt;
            if(!cacheValid)
            {
                s_ownershipDiskCache.Clear();
                s_ownershipProtectedPaths.Clear();
                s_ownershipCacheAvatarId = avatarId;
            }

            var diskQuery = new HashSet<string>(StringComparer.Ordinal);
            foreach(string cp in candidates)
            {
                if(external.Contains(cp)) continue;
                bool cachedDiskExt;
                if(cacheValid && s_ownershipDiskCache.TryGetValue(cp, out cachedDiskExt))
                {
                    if(cachedDiskExt) external.Add(cp);
                }
                else
                {
                    diskQuery.Add(cp);
                }
            }
            if(diskQuery.Count == 0) return external;

            var openScenePaths = new HashSet<string>(StringComparer.Ordinal);
            for(int i = 0; i < SceneManager.sceneCount; i++)
            {
                string sp = SceneManager.GetSceneAt(i).path;
                if(!string.IsNullOrEmpty(sp)) openScenePaths.Add(sp);
            }

            // Collect animation assets / controllers owned directly by avatar with shallow direct dependencies (fast).
            var selfOwnedAnimAssets = new HashSet<string>(StringComparer.Ordinal);
            if(avatar != null)
            {
                var pendingSelf = new Queue<string>();
                Action<string> enqueueSelf = path =>
                {
                    if(!string.IsNullOrEmpty(path) && selfOwnedAnimAssets.Add(path))
                        pendingSelf.Enqueue(path);
                };
                CollectComponentAnimatorPaths(avatar.transform, mergeType, enqueueSelf);
                while(pendingSelf.Count > 0)
                {
                    string sp = pendingSelf.Dequeue();
                    foreach(string dep in AssetDatabase.GetDependencies(sp, false))
                    {
                        if(IsAnimationAssetPath(dep)) enqueueSelf(dep);
                    }
                }
            }

            HashSet<string> diskExternal = EditorSettings.serializationMode == SerializationMode.ForceText
                ? FindDiskExternalReferencesFast(diskQuery, candidates, selfPrefabPath, nestedSelfPrefabPaths, openScenePaths, selfOwnedAnimAssets, variantOf)
                : FindDiskExternalReferencesFallback(diskQuery, candidates, selfPrefabPath, nestedSelfPrefabPaths, openScenePaths, selfOwnedAnimAssets, variantOf);

            double expiresAt = EditorApplication.timeSinceStartup + OwnershipCacheTtlSeconds;
            s_ownershipCacheAvatarId = avatarId;
            s_ownershipCacheExpiresAt = expiresAt;
            foreach(string cp in diskQuery)
            {
                bool isExt = diskExternal.Contains(cp);
                s_ownershipDiskCache[cp] = isExt;
                if(isExt) external.Add(cp);
            }
            return external;
        }

        private static HashSet<string> CollectNestedPrefabPaths(GameObject avatar, string selfPrefabPath)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if(avatar == null) return result;
            foreach(Transform tr in avatar.GetComponentsInChildren<Transform>(true))
            {
                if(tr == null) continue;
                GameObject go = tr.gameObject;
                if(!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                string p = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                if(!string.IsNullOrEmpty(p) && p != selfPrefabPath) result.Add(p);
            }
            return result;
        }

        private static bool IsControllerAssetPath(string path)
        {
            return path.EndsWith(".controller", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".overrideController", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAnimationAssetPath(string path)
        {
            return IsControllerAssetPath(path) || path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase);
        }

        private static HashSet<string> FindDiskExternalReferencesFast(
            HashSet<string> diskQuery,
            HashSet<string> allCandidates,
            string selfPrefabPath,
            HashSet<string> nestedSelfPrefabPaths,
            HashSet<string> openScenePaths,
            HashSet<string> selfOwnedAnimAssets,
            Dictionary<string, List<string>> variantOf)
        {
            var foundExternal = new HashSet<string>(StringComparer.Ordinal);
            var guidMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var fallbackNeedles = new HashSet<string>(StringComparer.Ordinal);
            bool controllersOnly = true;

            Action<string, string> addGuidMapping = (guid, targetCandidate) =>
            {
                if(string.IsNullOrEmpty(guid) || guid.Length != 32) return;
                guid = guid.ToLowerInvariant();
                for(int i = 0; i < 32; i++)
                {
                    if(HexNibbleLut[guid[i]] < 0) return;
                }
                List<string> list;
                if(!guidMap.TryGetValue(guid, out list))
                {
                    list = new List<string>(1);
                    guidMap.Add(guid, list);
                }
                if(!list.Contains(targetCandidate)) list.Add(targetCandidate);
            };

            foreach(string cp in diskQuery)
            {
                if(!IsControllerAssetPath(cp)) controllersOnly = false;
                string g = AssetDatabase.AssetPathToGUID(cp);
                if(!string.IsNullOrEmpty(g) && g.Length == 32) addGuidMapping(g, cp);
                else fallbackNeedles.Add(cp);
            }

            // A Prefab/Scene/clip that references a Material Variant of a candidate (B -> V -> M) is caught through V's GUID.
            // The variants themselves are not skipped by the scan below, but .mat files are not scanned (the variant tree
            // already covers material-to-material references).
            Func<string, List<string>> diskTargetsOf = path =>
            {
                List<string> targets = null;
                if(diskQuery.Contains(path)) targets = new List<string> { path };
                List<string> ancestors;
                if(variantOf != null && variantOf.TryGetValue(path, out ancestors))
                {
                    for(int i = 0; i < ancestors.Count; i++)
                    {
                        if(!diskQuery.Contains(ancestors[i])) continue;
                        if(targets == null) targets = new List<string>(1);
                        if(!targets.Contains(ancestors[i])) targets.Add(ancestors[i]);
                    }
                }
                return targets;
            };
            if(variantOf != null)
            {
                foreach(var kv in variantOf)
                {
                    List<string> targets = diskTargetsOf(kv.Key);
                    if(targets == null) continue;
                    string vg = AssetDatabase.AssetPathToGUID(kv.Key);
                    if(string.IsNullOrEmpty(vg) || vg.Length != 32) continue;
                    for(int i = 0; i < targets.Count; i++) addGuidMapping(vg, targets[i]);
                }
            }

            // Catch unloaded Prefab Variants / Scenes that reference candidates indirectly via selfPrefabPath.
            if(!string.IsNullOrEmpty(selfPrefabPath))
            {
                string selfPrefabGuid = AssetDatabase.AssetPathToGUID(selfPrefabPath);
                if(!string.IsNullOrEmpty(selfPrefabGuid) && selfPrefabGuid.Length == 32)
                {
                    foreach(string dep in AssetDatabase.GetDependencies(selfPrefabPath, true))
                    {
                        if(diskQuery.Contains(dep)) addGuidMapping(selfPrefabGuid, dep);
                    }
                }
            }

            // Exclude nested child prefabs inside avatar from direct scan, but catch unloaded Prefabs / Scenes that mount them.
            if(nestedSelfPrefabPaths != null)
            {
                foreach(string np in nestedSelfPrefabPaths)
                {
                    string npGuid = AssetDatabase.AssetPathToGUID(np);
                    if(string.IsNullOrEmpty(npGuid) || npGuid.Length != 32) continue;
                    foreach(string dep in AssetDatabase.GetDependencies(np, true))
                    {
                        List<string> dTargets = diskTargetsOf(dep);
                        if(dTargets == null) continue;
                        for(int t = 0; t < dTargets.Count; t++) addGuidMapping(npGuid, dTargets[t]);
                    }
                }
            }

            // Propagate references through avatar's own controllers/clips so shared clips used by external prefabs are still caught.
            if(selfOwnedAnimAssets.Count > 0)
            {
                var directDepsCache = new Dictionary<string, string[]>(StringComparer.Ordinal);
                var selfToCandidates = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var reverseSelfEdges = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var bfs = new Queue<string>();

                foreach(string selfPath in selfOwnedAnimAssets)
                {
                    if(allCandidates.Contains(selfPath)) continue;
                    string[] deps = AssetDatabase.GetDependencies(selfPath, false);
                    directDepsCache[selfPath] = deps;
                    for(int i = 0; i < deps.Length; i++)
                    {
                        string d = deps[i];
                        List<string> dTargets = diskTargetsOf(d);
                        if(dTargets != null)
                        {
                            List<string> mapped;
                            if(!selfToCandidates.TryGetValue(selfPath, out mapped))
                            {
                                mapped = new List<string>(1);
                                selfToCandidates.Add(selfPath, mapped);
                                bfs.Enqueue(selfPath);
                            }
                            for(int t = 0; t < dTargets.Count; t++)
                            {
                                if(!mapped.Contains(dTargets[t])) mapped.Add(dTargets[t]);
                            }
                        }
                        if(selfOwnedAnimAssets.Contains(d) && !string.Equals(d, selfPath, StringComparison.Ordinal))
                        {
                            List<string> parents;
                            if(!reverseSelfEdges.TryGetValue(d, out parents))
                            {
                                parents = new List<string>(1);
                                reverseSelfEdges.Add(d, parents);
                            }
                            if(!parents.Contains(selfPath)) parents.Add(selfPath);
                        }
                    }
                }

                while(bfs.Count > 0)
                {
                    string child = bfs.Dequeue();
                    List<string> childTargets = selfToCandidates[child];
                    List<string> parents;
                    if(!reverseSelfEdges.TryGetValue(child, out parents)) continue;
                    for(int i = 0; i < parents.Count; i++)
                    {
                        string parent = parents[i];
                        List<string> pTargets;
                        if(!selfToCandidates.TryGetValue(parent, out pTargets))
                        {
                            pTargets = new List<string>(childTargets.Count);
                            selfToCandidates.Add(parent, pTargets);
                            bfs.Enqueue(parent);
                        }
                        for(int j = 0; j < childTargets.Count; j++)
                        {
                            if(!pTargets.Contains(childTargets[j])) pTargets.Add(childTargets[j]);
                        }
                    }
                }

                foreach(var kv in selfToCandidates)
                {
                    string sg = AssetDatabase.AssetPathToGUID(kv.Key);
                    if(string.IsNullOrEmpty(sg) || sg.Length != 32) continue;
                    for(int i = 0; i < kv.Value.Count; i++) addGuidMapping(sg, kv.Value[i]);
                }
            }

            if(guidMap.Count > 0 && fallbackNeedles.Count == 0)
            {
                var buckets = new List<GuidNeedle>[256];
                foreach(var kv in guidMap)
                {
                    int b0 = HexNibbleLut[kv.Key[0]];
                    int b1 = HexNibbleLut[kv.Key[1]];
                    int idx = (b0 << 4) | b1;
                    if(buckets[idx] == null) buckets[idx] = new List<GuidNeedle>(1);
                    buckets[idx].Add(new GuidNeedle
                    {
                        Bytes = Encoding.ASCII.GetBytes(kv.Key),
                        CandidatePaths = kv.Value
                    });
                }
                var bucketArrays = new GuidNeedle[256][];
                for(int i = 0; i < 256; i++)
                {
                    if(buckets[i] != null) bucketArrays[i] = buckets[i].ToArray();
                }

                string dataDir = System.IO.Path.GetFullPath(Application.dataPath);
                string projectRoot = System.IO.Path.GetDirectoryName(dataDir);
                var skipFullPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Action<string> addSkipAssetPath = ap =>
                {
                    if(string.IsNullOrEmpty(ap)) return;
                    try
                    {
                        skipFullPaths.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(projectRoot, ap)));
                    }
                    catch(Exception) { }
                };
                addSkipAssetPath(selfPrefabPath);
                if(nestedSelfPrefabPaths != null) foreach(string np in nestedSelfPrefabPaths) addSkipAssetPath(np);
                foreach(string sp in openScenePaths) addSkipAssetPath(sp);
                foreach(string cp in allCandidates) addSkipAssetPath(cp);
                foreach(string sa in selfOwnedAnimAssets) addSkipAssetPath(sa);

                var filesToScan = new List<string>();
                foreach(string full in Directory.EnumerateFiles(dataDir, "*", SearchOption.AllDirectories))
                {
                    string ext = System.IO.Path.GetExtension(full);
                    bool match = string.Equals(ext, ".prefab", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ext, ".unity", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ext, ".overrideController", StringComparison.OrdinalIgnoreCase);
                    if(!match && !controllersOnly)
                    {
                        match = string.Equals(ext, ".controller", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(ext, ".anim", StringComparison.OrdinalIgnoreCase);
                    }
                    if(match && !skipFullPaths.Contains(full)) filesToScan.Add(full);
                }

                var nonYamlFiles = new ConcurrentBag<string>();
                object hitLock = new object();
                int targetCount = diskQuery.Count;
                bool allFound = false;

                Parallel.ForEach(filesToScan, () => new byte[65536], (file, loopState, buf) =>
                {
                    if(loopState.ShouldExitCurrentIteration || System.Threading.Volatile.Read(ref allFound)) return buf;
                    try
                    {
                        using(var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan))
                        {
                            int read = fs.Read(buf, 0, buf.Length);
                            if(read <= 0) return buf;
                            int headerOffset = (read >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) ? 3 : 0;
                            bool isYaml = read >= headerOffset + 5
                                && buf[headerOffset] == (byte)'%'
                                && buf[headerOffset + 1] == (byte)'Y'
                                && buf[headerOffset + 2] == (byte)'A'
                                && buf[headerOffset + 3] == (byte)'M'
                                && buf[headerOffset + 4] == (byte)'L';
                            if(!isYaml)
                            {
                                nonYamlFiles.Add(file);
                                return buf;
                            }

                            int carry = 0;
                            bool firstChunk = true;
                            while(true)
                            {
                                if(!firstChunk)
                                {
                                    read = fs.Read(buf, carry, buf.Length - carry);
                                    if(read <= 0) break;
                                }
                                firstChunk = false;
                                int total = carry + read;
                                int limit = total - 38;
                                for(int i = 0; i <= limit; i++)
                                {
                                    if(buf[i] == (byte)'g' && buf[i + 5] == (byte)' '
                                        && buf[i + 1] == (byte)'u' && buf[i + 2] == (byte)'i'
                                        && buf[i + 3] == (byte)'d' && buf[i + 4] == (byte)':')
                                    {
                                        int h0 = HexNibbleLut[buf[i + 6]];
                                        int h1 = HexNibbleLut[buf[i + 7]];
                                        if(h0 >= 0 && h1 >= 0)
                                        {
                                            GuidNeedle[] bucket = bucketArrays[(h0 << 4) | h1];
                                            if(bucket != null)
                                            {
                                                for(int b = 0; b < bucket.Length; b++)
                                                {
                                                    byte[] nb = bucket[b].Bytes;
                                                    bool eq = true;
                                                    for(int j = 2; j < 32; j++)
                                                    {
                                                        if(buf[i + 6 + j] != nb[j]) { eq = false; break; }
                                                    }
                                                    if(eq)
                                                    {
                                                        lock(hitLock)
                                                        {
                                                            List<string> cands = bucket[b].CandidatePaths;
                                                            for(int c = 0; c < cands.Count; c++) foundExternal.Add(cands[c]);
                                                            if(foundExternal.Count >= targetCount)
                                                            {
                                                                System.Threading.Volatile.Write(ref allFound, true);
                                                                loopState.Stop();
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                        i += 37;
                                    }
                                }
                                if(loopState.ShouldExitCurrentIteration || System.Threading.Volatile.Read(ref allFound)) break;
                                carry = total < 37 ? total : 37;
                                Buffer.BlockCopy(buf, total - carry, buf, 0, carry);
                            }
                        }
                    }
                    catch(Exception)
                    {
                        nonYamlFiles.Add(file);
                    }
                    return buf;
                }, _ => { });

                if(foundExternal.Count < targetCount && !nonYamlFiles.IsEmpty)
                {
                    int projPrefixLen = projectRoot.TrimEnd('\\', '/').Length + 1;
                    foreach(string nyFull in nonYamlFiles)
                    {
                        if(foundExternal.Count >= targetCount) break;
                        if(nyFull.Length <= projPrefixLen) continue;
                        string assetPath = nyFull.Substring(projPrefixLen).Replace('\\', '/');
                        foreach(string dep in AssetDatabase.GetDependencies(assetPath, true)) AddDiskHit(dep, diskQuery, variantOf, foundExternal);
                    }
                }
                return foundExternal;
            }

            return FindDiskExternalReferencesFallback(diskQuery, allCandidates, selfPrefabPath, nestedSelfPrefabPaths, openScenePaths, selfOwnedAnimAssets, variantOf);
        }

        private static HashSet<string> FindDiskExternalReferencesFallback(
            HashSet<string> diskQuery,
            HashSet<string> allCandidates,
            string selfPrefabPath,
            HashSet<string> nestedSelfPrefabPaths,
            HashSet<string> openScenePaths,
            HashSet<string> selfOwnedAnimAssets,
            Dictionary<string, List<string>> variantOf)
        {
            var external = new HashSet<string>(StringComparer.Ordinal);

            // 2. All Prefabs (including Prefab Variants) and unloaded Scenes on disk.
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab t:Scene", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(string.IsNullOrEmpty(path)) continue;
                if(path == selfPrefabPath || (nestedSelfPrefabPaths != null && nestedSelfPrefabPaths.Contains(path)) || openScenePaths.Contains(path)) continue;
                foreach(string dep in AssetDatabase.GetDependencies(path, true)) AddDiskHit(dep, diskQuery, variantOf, external);
                if(external.Count == diskQuery.Count) return external;
            }

            // 3. Standalone / unattached AnimatorControllers & AnimationClips not owned by avatar.
            foreach(string guid in AssetDatabase.FindAssets("t:AnimatorController t:AnimatorOverrideController t:AnimationClip", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(string.IsNullOrEmpty(path)) continue;
                if(allCandidates.Contains(path) || selfOwnedAnimAssets.Contains(path)) continue;
                foreach(string dep in AssetDatabase.GetDependencies(path, true)) AddDiskHit(dep, diskQuery, variantOf, external);
                if(external.Count == diskQuery.Count) return external;
            }

            return external;
        }

        // dep is a candidate, or a Material Variant inheriting from candidates: record the candidates still queried.
        private static void AddDiskHit(string dep, HashSet<string> diskQuery, Dictionary<string, List<string>> variantOf, HashSet<string> external)
        {
            if(diskQuery.Contains(dep)) external.Add(dep);
            List<string> ancestors;
            if(variantOf == null || !variantOf.TryGetValue(dep, out ancestors)) return;
            for(int i = 0; i < ancestors.Count; i++)
            {
                if(diskQuery.Contains(ancestors[i])) external.Add(ancestors[i]);
            }
        }

        // Material-swap keys (outfit toggles...) in the avatar's own clips that still point at an isolated original are
        // rebound to the copy. Only clips nothing outside the avatar uses are edited; a shared or read-only clip is kept
        // as it is and returned ("name (path)"): it still puts the original material back when it plays.
        public static List<string> RemapAvatarClipMaterials(GameObject avatar, Dictionary<Material, Material> remap, string undoName)
        {
            var kept = new List<string>();
            if(avatar == null || remap == null || remap.Count == 0) return kept;
            var affected = new List<AnimationClip>();
            foreach(AnimationClip clip in CollectAvatarAnimationClips(avatar))
            {
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    bool uses = false;
                    foreach(ObjectReferenceKeyframe k in AnimationUtility.GetObjectReferenceCurve(clip, b))
                    {
                        Material km = k.value as Material;
                        if(km != null && remap.ContainsKey(km)) { uses = true; break; }
                    }
                    if(uses) { affected.Add(clip); break; }
                }
            }
            if(affected.Count == 0) return kept;

            var clipPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach(AnimationClip clip in affected)
            {
                string p = AssetDatabase.GetAssetPath(clip);
                if(!string.IsNullOrEmpty(p)) clipPaths.Add(p);
            }
            HashSet<string> sharedClipPaths = clipPaths.Count > 0
                ? FindExternallyReferencedAssets(avatar, clipPaths)
                : new HashSet<string>(StringComparer.Ordinal);

            foreach(AnimationClip clip in affected)
            {
                string p = AssetDatabase.GetAssetPath(clip);
                bool editable = !string.IsNullOrEmpty(p) && p.StartsWith("Assets/", StringComparison.Ordinal)
                    && (p.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".controller", StringComparison.OrdinalIgnoreCase))
                    && !sharedClipPaths.Contains(p);
                if(!editable)
                {
                    kept.Add(clip.name + (string.IsNullOrEmpty(p) ? "" : " (" + p + ")"));
                    continue;
                }
                Undo.RecordObject(clip, undoName);
                foreach(EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                    bool changed = false;
                    for(int i = 0; i < keys.Length; i++)
                    {
                        Material km = keys[i].value as Material;
                        Material replacement;
                        if(km != null && remap.TryGetValue(km, out replacement))
                        {
                            keys[i].value = replacement;
                            changed = true;
                        }
                    }
                    if(changed) AnimationUtility.SetObjectReferenceCurve(clip, b, keys);
                }
                EditorUtility.SetDirty(clip);
                MarkAssetExclusiveForAvatar(p, avatar);
            }
            return kept;
        }

        /// <summary>Animation clips of the controllers on avatar (Animators, VRC descriptor layers, MA Merge Animator),
        /// each once. Clips of an AnimatorOverrideController are the overriding ones.</summary>
        public static List<AnimationClip> CollectAvatarAnimationClips(GameObject avatar)
        {
            var result = new List<AnimationClip>();
            if(avatar == null) return result;
            var seen = new HashSet<AnimationClip>();
            Type mergeType = FindReflectionType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator", "ModularAvatarMergeAnimator");
            Action<UnityEngine.Object> visit = obj =>
            {
                var rc = obj as RuntimeAnimatorController;
                if(rc == null) return;
                foreach(AnimationClip clip in rc.animationClips)
                {
                    if(clip != null && seen.Add(clip)) result.Add(clip);
                }
            };
            foreach(Animator anim in avatar.GetComponentsInChildren<Animator>(true))
            {
                if(anim != null && anim.runtimeAnimatorController != null) visit(anim.runtimeAnimatorController);
            }
#if VRC_SDK_VRCSDK3
            foreach(VRCAvatarDescriptor desc in avatar.GetComponentsInChildren<VRCAvatarDescriptor>(true))
            {
                if(desc != null) CollectVrcDescriptorControllers(desc, visit);
            }
#endif
            if(mergeType != null)
            {
                foreach(Component c in avatar.GetComponentsInChildren(mergeType, true))
                {
                    if(c == null) continue;
                    UnityEngine.Object ctrl = ReadObjectMember(c, "animator");
                    if(ctrl != null) visit(ctrl);
                }
            }
            return result;
        }

        private static void CollectComponentAnimatorPaths(Transform root, Type mergeType, Action<string> onPath)
        {
            Action<UnityEngine.Object> visitController = obj =>
            {
                if(obj == null) return;
                string p = AssetDatabase.GetAssetPath(obj);
                if(!string.IsNullOrEmpty(p)) onPath(p);
                var rc = obj as RuntimeAnimatorController;
                if(rc != null)
                {
                    foreach(AnimationClip clip in rc.animationClips)
                    {
                        if(clip == null) continue;
                        string cp = AssetDatabase.GetAssetPath(clip);
                        if(!string.IsNullOrEmpty(cp)) onPath(cp);
                    }
                }
            };

            foreach(Animator anim in root.GetComponentsInChildren<Animator>(true))
            {
                if(anim != null && anim.runtimeAnimatorController != null)
                    visitController(anim.runtimeAnimatorController);
            }
#if VRC_SDK_VRCSDK3
            foreach(VRCAvatarDescriptor desc in root.GetComponentsInChildren<VRCAvatarDescriptor>(true))
            {
                if(desc != null) CollectVrcDescriptorControllers(desc, visitController);
            }
#endif
            if(mergeType != null)
            {
                foreach(Component c in root.GetComponentsInChildren(mergeType, true))
                {
                    if(c == null) continue;
                    UnityEngine.Object ctrl = ReadObjectMember(c, "animator");
                    if(ctrl != null) visitController(ctrl);
                }
            }
        }

#if VRC_SDK_VRCSDK3
        private static void CollectVrcDescriptorControllers(VRCAvatarDescriptor desc, Action<UnityEngine.Object> onController)
        {
            CollectAnimLayers(desc.baseAnimationLayers, onController);
            CollectAnimLayers(desc.specialAnimationLayers, onController);
        }

        private static void CollectAnimLayers(VRCAvatarDescriptor.CustomAnimLayer[] layers, Action<UnityEngine.Object> onController)
        {
            if(layers == null) return;
            for(int i = 0; i < layers.Length; i++)
            {
                if(layers[i].isDefault || layers[i].animatorController == null) continue;
                onController(layers[i].animatorController);
            }
        }
#endif

        private static Type FindReflectionType(string fullName, string shortName)
        {
            foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType(fullName, false);
                if(t != null) return t;
            }
            foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach(Type t in a.GetTypes())
                    {
                        if(t.Name == shortName) return t;
                    }
                }
                catch(ReflectionTypeLoadException) { }
            }
            return null;
        }

        private static UnityEngine.Object ReadObjectMember(object obj, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = obj.GetType();
            PropertyInfo p = t.GetProperty(name, flags);
            if(p != null) return p.GetValue(obj, null) as UnityEngine.Object;
            FieldInfo f = t.GetField(name, flags);
            return f != null ? f.GetValue(obj) as UnityEngine.Object : null;
        }
    }

    //==============================================================================================
    // Small GUI pieces shared by the windows and the Inspector
    //==============================================================================================
    // Cross-assembly optional bridge populated by lilMCR_Indent.Editor when installed.
    // Keeps liltoon_MCR.Editor compilable if the lilMCR_Indent module is removed.
    //==============================================================================================

    public static class MacaronIndentBridge
    {
        public static Func<GameObject, bool> HasIndent;
        public static Func<GameObject, Renderer, bool> HasTarget;
        public static Func<Material, Material> GetPreviewSource;
        public static Action SyncPreviewSourceEdits;
        public static Func<GameObject, Renderer, int, Material, bool> GetSlotEnabled;
        public static Func<GameObject, Renderer, int, Material, bool, string> SetMaterialSlot;
        public static Func<GameObject, bool, string> AddOrUpdateIndent;
        public static Func<GameObject, string> RemoveIndent;
        public static Action<GameObject, Action> DrawEmbeddedAvatarPanel;
        public static Action<GameObject> OpenSetupWindow;
        public static Action OnUnifiedWindowClosed;
        public static bool IsAvailable { get { return AddOrUpdateIndent != null; } }
    }

    //==============================================================================================

    public static class MacaronGUI
    {
        // Pale blue-violet palette
        public static readonly Color Accent = new Color(0.74f, 0.72f, 0.96f);      // lavender
        public static readonly Color AccentDark = new Color(0.44f, 0.42f, 0.68f);  // deep periwinkle (banner)
        public static readonly Color Mint = new Color(0.70f, 0.82f, 0.98f);        // pale sky blue (positive chip)
        public static readonly Color Lemon = new Color(0.86f, 0.78f, 0.98f);       // pale lilac (secondary chip / light dot)
        public static readonly Color Neutral = new Color(0.80f, 0.80f, 0.88f);     // grey-lavender (inactive chip)

        private static GUIStyle titleStyle, subtitleStyle, stepStyle, chipStyle, badgeStyle, centerMini, bigButtonStyle;
        private static Texture2D bannerGradient;
        private static readonly Texture2D[] stepBadges = new Texture2D[10];

        private static void InitStyles()
        {
            if(titleStyle == null)
            {
                titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 16 };
                titleStyle.normal.textColor = Color.white;
                subtitleStyle = new GUIStyle(EditorStyles.label) { wordWrap = true };
                subtitleStyle.normal.textColor = new Color(1f, 1f, 1f, 0.86f);
                stepStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 13,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    contentOffset = Vector2.zero
                };
                chipStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    contentOffset = Vector2.zero
                };
                chipStyle.normal.textColor = new Color(0.12f, 0.12f, 0.16f);
                badgeStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 11,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    contentOffset = Vector2.zero
                };
                badgeStyle.normal.textColor = new Color(0.14f, 0.12f, 0.24f);
                centerMini = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            }
            if(bannerGradient == null)
            {
                bannerGradient = new Texture2D(1, 16, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                Color top = new Color(0.49f, 0.46f, 0.74f, 1f);
                Color bot = new Color(0.37f, 0.35f, 0.59f, 1f);
                for(int y = 0; y < 16; y++)
                {
                    float t = y / 15f;
                    bannerGradient.SetPixel(0, y, Color.Lerp(bot, top, t));
                }
                bannerGradient.Apply();
            }
        }

        private static float SdSegment(float px, float py, float ax, float ay, float bx, float by)
        {
            float pax = px - ax, pay = py - ay;
            float bax = bx - ax, bay = by - ay;
            float h = Mathf.Clamp01((pax * bax + pay * bay) / (bax * bax + bay * bay + 1e-9f));
            float dx = pax - bax * h, dy = pay - bay * h;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static float Dist2(float dx, float dy) { return Mathf.Sqrt(dx * dx + dy * dy); }

        private static float SdArcSafe(float px, float py, float cx, float cy, float r, float a0Deg, float a1Deg)
        {
            float ang = Mathf.Atan2(py - cy, px - cx) * Mathf.Rad2Deg;
            float d = ((ang - a0Deg) % 360f + 360f) % 360f;
            float span = ((a1Deg - a0Deg) % 360f + 360f) % 360f;
            if(span <= 0.001f) span = 360f;
            if(d <= span) return Mathf.Abs(Dist2(px - cx, py - cy) - r);
            float r0 = a0Deg * Mathf.Deg2Rad, r1 = a1Deg * Mathf.Deg2Rad;
            float d0 = Dist2(px - (cx + r * Mathf.Cos(r0)), py - (cy + r * Mathf.Sin(r0)));
            float d1 = Dist2(px - (cx + r * Mathf.Cos(r1)), py - (cy + r * Mathf.Sin(r1)));
            return Mathf.Min(d0, d1);
        }

        private static float DigitDist(int n, float x, float y)
        {
            switch(n)
            {
                case 1:
                    return Mathf.Min(
                        SdSegment(x, y, 0.03f, -0.43f, 0.03f, 0.43f),
                        Mathf.Min(
                            SdSegment(x, y, 0.03f, 0.43f, -0.17f, 0.27f),
                            SdSegment(x, y, -0.18f, -0.43f, 0.22f, -0.43f)));
                case 2:
                {
                    float prx = 0.24f * Mathf.Cos(-15f * Mathf.Deg2Rad);
                    float pry = 0.19f + 0.24f * Mathf.Sin(-15f * Mathf.Deg2Rad);
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, 0.19f, 0.24f, -15f, 165f),
                        Mathf.Min(
                            SdSegment(x, y, prx, pry, -0.25f, -0.42f),
                            SdSegment(x, y, -0.25f, -0.42f, 0.26f, -0.42f)));
                }
                case 3:
                    return Mathf.Min(
                        SdArcSafe(x, y, -0.02f, 0.22f, 0.21f, -90f, 155f),
                        Mathf.Min(
                            SdArcSafe(x, y, -0.02f, -0.21f, 0.23f, -155f, 90f),
                            SdSegment(x, y, -0.07f, 0.01f, -0.02f, 0.01f)));
                case 4:
                    return Mathf.Min(
                        SdSegment(x, y, 0.12f, -0.43f, 0.12f, 0.43f),
                        Mathf.Min(
                            SdSegment(x, y, 0.12f, 0.43f, -0.27f, -0.14f),
                            SdSegment(x, y, -0.27f, -0.14f, 0.28f, -0.14f)));
                case 5:
                    return Mathf.Min(
                        SdSegment(x, y, 0.22f, 0.42f, -0.20f, 0.42f),
                        Mathf.Min(
                            SdSegment(x, y, -0.20f, 0.42f, -0.22f, 0.04f),
                            SdArcSafe(x, y, -0.01f, -0.18f, 0.25f, -155f, 115f)));
                case 6:
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, -0.18f, 0.24f, 0f, 360f),
                        SdArcSafe(x, y, 0.04f, 0.02f, 0.28f, 75f, 200f));
                case 7:
                    return Mathf.Min(
                        SdSegment(x, y, -0.25f, 0.42f, 0.25f, 0.42f),
                        SdSegment(x, y, 0.25f, 0.42f, -0.08f, -0.43f));
                case 8:
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, 0.22f, 0.20f, 0f, 360f),
                        SdArcSafe(x, y, 0f, -0.20f, 0.23f, 0f, 360f));
                case 9:
                    return Mathf.Min(
                        SdArcSafe(x, y, 0f, 0.18f, 0.24f, 0f, 360f),
                        SdArcSafe(x, y, -0.04f, -0.02f, 0.28f, -105f, 20f));
                default:
                    return 10f;
            }
        }

        private static Texture2D GetStepBadge(int n)
        {
            if(n < 1 || n > 9) return null;
            if(stepBadges[n] != null) return stepBadges[n];
            const int sz = 64;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            Color ink = new Color(0.14f, 0.12f, 0.24f, 1f);
            Color ringCol = Color.white;
            const float stroke = 0.095f;
            const float aa = 2.2f / sz;
            Color[] pixels = new Color[sz * sz];
            for(int j = 0; j < sz; j++)
            {
                float y = ((j + 0.5f) / sz) * 2f - 1f;
                int row = j * sz;
                for(int i = 0; i < sz; i++)
                {
                    float x = ((i + 0.5f) / sz) * 2f - 1f;
                    float r = Dist2(x, y);
                    float circA = Mathf.Clamp01((0.94f - r) / aa + 0.5f);
                    if(circA <= 0f) { pixels[row + i] = Color.clear; continue; }
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.89f) / (aa * 1.4f)) * 0.22f;
                    Color baseCol = Color.Lerp(Accent, ringCol, rim);
                    float dd = DigitDist(n, x, y);
                    float digA = Mathf.Clamp01((stroke - dd) / (aa * 1.1f) + 0.5f);
                    Color finalCol = Color.Lerp(baseCol, ink, digA);
                    finalCol.a = circA;
                    pixels[row + i] = finalCol;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(true);
            stepBadges[n] = tex;
            return tex;
        }

        public static void Banner(string title, string subtitle)
        {
            InitStyles();
            Rect r = GUILayoutUtility.GetRect(10f, 52f, GUILayout.ExpandWidth(true));
            if(Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(r, bannerGradient, ScaleMode.StretchToFill);
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1f), new Color(1f, 1f, 1f, 0.16f));
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 2.5f, r.width, 2.5f), Accent);
            }
            GUI.Label(new Rect(r.x + 12f, r.y + 6f, r.width - 24f, 22f), title, titleStyle);
            GUI.Label(new Rect(r.x + 12f, r.y + 27f, r.width - 24f, 20f), subtitle, subtitleStyle);
            GUILayout.Space(6f);
        }

        public static void Step(int number, string title, string tooltip = null)
        {
            InitStyles();
            Rect r = GUILayoutUtility.GetRect(10f, 24f, GUILayout.ExpandWidth(true));
            GUIContent content = tooltip == null ? new GUIContent(title) : new GUIContent(title, tooltip);
            Rect badge = new Rect(r.x + 1f, r.y + 3f, 18f, 18f);
            Texture2D badgeTex = GetStepBadge(number);
            if(Event.current.type == EventType.Repaint)
            {
                bool pro = EditorGUIUtility.isProSkin;
                if(badgeTex != null)
                {
                    GUI.DrawTexture(badge, badgeTex, ScaleMode.ScaleToFit, true);
                }
                else
                {
                    GUI.DrawTexture(badge, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, Accent, 0f, 9f);
                }

                float titleW = stepStyle.CalcSize(content).x;
                float lineX = r.x + 26f + titleW + 8f;
                if(lineX < r.xMax - 8f)
                {
                    Color rule = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.22f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.25f);
                    EditorGUI.DrawRect(new Rect(lineX, badge.center.y, r.xMax - lineX - 2f, 1f), rule);
                }
            }
            if(badgeTex == null) GUI.Label(badge, number.ToString(), badgeStyle);
            GUI.Label(new Rect(r.x + 26f, r.y, r.width - 26f, r.height), content, stepStyle);
        }

        public static void Chip(string text, Color color, float width, string tooltip = null)
        {
            InitStyles();
            Rect r = GUILayoutUtility.GetRect(width, 20f, GUILayout.Width(width));
            if(Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, 4f);
                Color border = new Color(color.r * 0.62f, color.g * 0.62f, color.b * 0.68f, 0.55f);
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border, 1f, 4f);
            }
            GUI.Label(r, tooltip == null ? new GUIContent(text) : new GUIContent(text, tooltip), chipStyle);
        }

        // Style buttons per row (the block grows by rows as styles are added).
        private const int StylesPerRow = 4;

        /// <summary>The quality tier buttons in one row and, under them, the style buttons in a block of their own.
        /// Returns the tier clicked, or -1.</summary>
        public static int TierButtons(int highlighted = -1)
        {
            int clicked = -1;
            Color old = GUI.backgroundColor;
            using(new EditorGUILayout.HorizontalScope())
            {
                for(int i = 0; i < MacaronCore.TierStyleFirst; i++)
                {
                    GUI.backgroundColor = i == highlighted ? Accent : old;
                    if(TierButton(i)) clicked = i;
                }
            }
            GUI.backgroundColor = old;
            GUILayout.Space(2f);
            EditorGUILayout.LabelField(ML.T(MacaronCore.TierStyleHeader), EditorStyles.miniBoldLabel);
            for(int first = 0; first < MacaronCore.TierStyleOrder.Length; first += StylesPerRow)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    for(int n = 0; n < StylesPerRow; n++)
                    {
                        // An unfinished row keeps the button width of a full one.
                        if(first + n >= MacaronCore.TierStyleOrder.Length) { GUILayout.Label(GUIContent.none, GUILayout.Height(24f)); continue; }
                        int i = MacaronCore.TierStyleOrder[first + n];
                        GUI.backgroundColor = i == highlighted ? Accent : old;
                        if(TierButton(i)) clicked = i;
                    }
                }
            }
            GUI.backgroundColor = old;
            return clicked;
        }

        private static bool TierButton(int tier)
        {
            return GUILayout.Button(new GUIContent(ML.T(MacaronCore.TierLabels[tier]), ML.T(MacaronCore.TierTooltips[tier])), GUILayout.Height(24f));
        }

        public static bool BigButton(string text, float height)
        {
            return BigButton(new GUIContent(text), height);
        }

        public static bool BigButton(GUIContent content, float height)
        {
            if(bigButtonStyle == null)
            {
                bigButtonStyle = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fontSize = 13 };
            }
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = Accent;
            bool clicked = GUILayout.Button(content, bigButtonStyle, GUILayout.Height(height));
            GUI.backgroundColor = old;
            return clicked;
        }

        //------------------------------------------------------------------------------------------
        // Foldouts
        //
        // Parent header  = full width, same look as lilToon's own section headers (lilEditorGUI.Foldout).
        // Child header   = lined up with lilToon's own child boxes (the margins of lilEditorGUI.boxOuter), a little lower
        //                  than the parent header, so a child (AO, contact shadow, PCSS ...) is told apart from its parent
        //                  (Macaron) by its width and height, with the same text size as lilToon.
        // InsetFoldout   = small foldout used inside a box ("進階設定"); its arrow is moved well inside the box border.

        public const float ChildIndent = 14f;
        private const float InsetArrow = 14f;
        // Arrow of the header foldouts: clear of the rounded left border of the header box.
        private const float HeaderArrowX = 10f;
        private static GUIStyle childHeaderStyle, parentHeaderStyle;
        private static bool headerSkinPro;

        private static void InitHeaders()
        {
            if(childHeaderStyle != null && headerSkinPro == EditorGUIUtility.isProSkin) return;
            headerSkinPro = EditorGUIUtility.isProSkin;
            GUIStyle module = GUI.skin.FindStyle("ShurikenModuleTitle") ?? EditorStyles.helpBox;
            parentHeaderStyle = new GUIStyle(module)
            {
                font = EditorStyles.label.font,
                fontSize = EditorStyles.label.fontSize,
                fontStyle = EditorStyles.label.fontStyle,
                border = new RectOffset(15, 7, 4, 4),
                contentOffset = new Vector2(HeaderArrowX + 16f, -2f),
                fixedHeight = 22f
            };
            childHeaderStyle = new GUIStyle(module)
            {
                font = EditorStyles.label.font,
                fontSize = EditorStyles.label.fontSize,
                fontStyle = EditorStyles.label.fontStyle,
                border = new RectOffset(15, 7, 4, 4),
                contentOffset = new Vector2(HeaderArrowX + 16f, -2f),
                fixedHeight = 20f
            };
        }

        private static bool HeaderFoldout(Rect rect, string title, bool open, GUIStyle style)
        {
            Event e = Event.current;
            if(e.type == EventType.Repaint)
            {
                style.Draw(rect, new GUIContent(title), false, false, false, false);
                if(open)
                {
                    Color bar = EditorGUIUtility.isProSkin ? Accent : AccentDark;
                    EditorGUI.DrawRect(new Rect(rect.x + 2f, rect.y + 3f, 2.5f, rect.height - 6f), bar);
                }
                Rect arrow = new Rect(rect.x + HeaderArrowX, rect.y + Mathf.Max(1f, (rect.height - 13f) * 0.5f - 1f), 13f, 13f);
                EditorStyles.foldout.Draw(arrow, false, false, open, false);
            }
            if(e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                open = !open;
                e.Use();
            }
            return open;
        }

        /// <summary>Full-width section header (lilToon style). Used for parents in windows (lilToon draws its own in the Inspector).</summary>
        public static bool ParentFoldout(string title, bool open)
        {
            InitHeaders();
            Rect rect = GUILayoutUtility.GetRect(16f, 22f, parentHeaderStyle, GUILayout.ExpandWidth(true));
            return HeaderFoldout(rect, title, open, parentHeaderStyle);
        }

        /// <summary>Child section header, lined up with lilToon's child boxes (boxOuter margins) and a little lower than the
        /// parent header. Draw the child's box with lilEditorGUI.boxOuter right below it so both edges line up.</summary>
        public static bool ChildFoldout(string title, bool open)
        {
            InitHeaders();
            RectOffset margin = global::lilToon.lilEditorGUI.boxOuter.margin;
            Rect rect = GUILayoutUtility.GetRect(16f, 20f, childHeaderStyle, GUILayout.ExpandWidth(true));
            rect.xMin += margin.left;
            rect.xMax -= margin.right;
            return HeaderFoldout(rect, title, open, childHeaderStyle);
        }

        /// <summary>Foldout inside a box: the arrow sits a few pixels inside the box instead of on its border.</summary>
        public static bool InsetFoldout(bool open, string title)
        {
            Rect r = EditorGUILayout.GetControlRect();
            int indent = EditorGUI.indentLevel;
            r.xMin += InsetArrow + indent * 15f;
            EditorGUI.indentLevel = 0;
            try
            {
                return EditorGUI.Foldout(r, open, title, true);
            }
            finally
            {
                EditorGUI.indentLevel = indent;
            }
        }

        /// <summary>Indents everything drawn inside it by ChildIndent (child header + its box), so children are narrower than the parent.</summary>
        // GUI.Scope skips CloseScope while the GUI is exiting (GUIUtility.ExitGUI), like Unity's own layout scopes.
        public sealed class ChildScope : GUI.Scope
        {
            public ChildScope() : this(ChildIndent) { }

            public ChildScope(float indent)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(indent);
                EditorGUILayout.BeginVertical();
            }

            protected override void CloseScope()
            {
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
            }
        }

        //------------------------------------------------------------------------------------------
        // Light direction pad
        //
        // A disc = the light seen from the front (avatar space) / from the camera / along world Z.
        // Center = light straight from the front, rim = light from the side. "前 / 後" picks the hemisphere.
        // The arrow shows where the shadow falls.

        private static readonly int PadHash = "MacaronDirectionPad".GetHashCode();

        /// <returns>true when the user changed the direction.</returns>
        /// <param name="resetDirection">Direction of the "恢復預設方向" button (the conversion direction); null = shader default.</param>
        public static bool DirectionPad(ref Vector3 direction, int space, bool mixed, Vector3? resetDirection = null)
        {
            InitStyles();
            Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.up;
            bool changed = false;

            float size = Mathf.Clamp(EditorGUIUtility.currentViewWidth * 0.36f, 110f, 150f);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(EditorGUI.indentLevel * 15f + 4f);
            Rect pad = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));

            EditorGUILayout.BeginVertical();
            bool front = dir.z >= 0f;
            int sel = GUILayout.Toolbar(front ? 0 : 1, new[] { ML.T("光在前方"), ML.T("光在後方") });
            if(sel != (front ? 0 : 1))
            {
                float z = Mathf.Max(Mathf.Abs(dir.z), 0.3f) * (sel == 0 ? 1f : -1f);
                Vector2 xy = new Vector2(dir.x, dir.y);
                float xyLen = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                xy = xy.sqrMagnitude > 1e-6f ? xy.normalized * xyLen : new Vector2(0f, xyLen);
                dir = new Vector3(xy.x, xy.y, z);
                changed = true;
            }

            GUILayout.Space(4f);
            string axisTip = ML.T(space == 0 ? "以「從正面看角色」時的左右為準。" : (space == 1 ? "以畫面的上下左右為準。" : "圓盤 = 世界 X / Y，前後 = 世界 Z。"));
            if(mixed) EditorGUILayout.LabelField(new GUIContent(ML.T("（多個材質的方向不同）"), axisTip), EditorStyles.wordWrappedMiniLabel);
            else EditorGUILayout.LabelField(new GUIContent(Describe(dir, space), axisTip), EditorStyles.wordWrappedLabel);
            GUILayout.FlexibleSpace();
            if(GUILayout.Button(ML.T("恢復預設方向"), EditorStyles.miniButton))
            {
                dir = resetDirection.HasValue && resetDirection.Value.sqrMagnitude > 1e-6f
                    ? resetDirection.Value.normalized : MacaronCore.DefaultDirection();
                changed = true;
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            // Mouse
            int id = GUIUtility.GetControlID(PadHash, FocusType.Passive, pad);
            Event e = Event.current;
            Vector2 c = pad.center;
            float radius = pad.width * 0.5f - 8f;
            switch(e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if(e.button == 0 && pad.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        dir = FromPad(e.mousePosition, c, radius, front);
                        changed = true;
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if(GUIUtility.hotControl == id)
                    {
                        dir = FromPad(e.mousePosition, c, radius, front);
                        changed = true;
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if(GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        e.Use();
                    }
                    break;
                case EventType.Repaint:
                    DrawPad(pad, c, radius, dir, space, mixed);
                    break;
            }

            if(changed)
            {
                direction = dir.normalized;
                GUI.changed = true;
            }
            return changed;
        }

        private static Vector3 FromPad(Vector2 mouse, Vector2 c, float radius, bool front)
        {
            Vector2 v = (mouse - c) / radius;
            v.y = -v.y;
            if(v.magnitude > 1f) v.Normalize();
            float z = Mathf.Sqrt(Mathf.Max(0f, 1f - v.sqrMagnitude));
            z = Mathf.Max(z, 0.02f) * (front ? 1f : -1f);
            return new Vector3(v.x, v.y, z).normalized;
        }

        private static void DrawPad(Rect pad, Vector2 c, float radius, Vector3 dir, int space, bool mixed)
        {
            bool pro = EditorGUIUtility.isProSkin;
            Color padBg = pro ? new Color(0.15f, 0.15f, 0.20f, 1f) : new Color(0.86f, 0.86f, 0.94f, 1f);
            Color padBorder = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.30f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.38f);
            GUI.DrawTexture(pad, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, padBg, 0f, 4f);
            GUI.DrawTexture(pad, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, padBorder, 1f, 4f);

            // Faint tint on the disc: shows where it can be dragged
            Handles.color = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.06f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.08f);
            Handles.DrawSolidDisc(new Vector3(c.x, c.y, 0f), Vector3.forward, radius);

            Color guide = pro ? new Color(1f, 1f, 1f, 0.18f) : new Color(0f, 0f, 0f, 0.20f);
            Handles.color = guide;
            Handles.DrawWireDisc(new Vector3(c.x, c.y, 0f), Vector3.forward, radius);
            Handles.DrawWireDisc(new Vector3(c.x, c.y, 0f), Vector3.forward, radius * 0.5f);
            Handles.DrawLine(new Vector3(c.x - radius, c.y, 0f), new Vector3(c.x + radius, c.y, 0f));
            Handles.DrawLine(new Vector3(c.x, c.y - radius, 0f), new Vector3(c.x, c.y + radius, 0f));

            // Figure (avatar space) or screen frame (camera / world)
            Color figure = pro ? new Color(0.76f, 0.76f, 0.95f, 0.55f) : new Color(0.32f, 0.30f, 0.52f, 0.45f);
            Handles.color = figure;
            if(space == 0)
            {
                Handles.DrawSolidDisc(new Vector3(c.x, c.y - radius * 0.36f, 0f), Vector3.forward, radius * 0.2f);
                Rect body = new Rect(c.x - radius * 0.24f, c.y - radius * 0.12f, radius * 0.48f, radius * 0.72f);
                GUI.DrawTexture(body, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, figure, 0f, 6f);
            }
            else
            {
                Rect frame = new Rect(c.x - radius * 0.42f, c.y - radius * 0.28f, radius * 0.84f, radius * 0.56f);
                Handles.DrawSolidRectangleWithOutline(frame, new Color(figure.r, figure.g, figure.b, 0.12f), figure);
            }

            if(mixed) return;

            Vector2 lightPx = c + new Vector2(dir.x, -dir.y) * radius;
            bool front = dir.z >= 0f;

            // Shadow arrow: opposite of the light, length = how much it is a side light
            Vector2 toShadow = -(lightPx - c);
            float side = toShadow.magnitude / radius;
            if(side > 0.05f)
            {
                Vector2 n = toShadow.normalized;
                Vector2 start = c + n * radius * 0.08f;
                Vector2 end = c + n * radius * (0.25f + 0.55f * side);
                Handles.color = new Color(0.24f, 0.20f, 0.48f, pro ? 0.95f : 0.85f);
                Handles.DrawAAPolyLine(4f, new Vector3(start.x, start.y, 0f), new Vector3(end.x, end.y, 0f));
                Vector2 left = new Vector2(-n.y, n.x);
                Vector3[] head =
                {
                    new Vector3(end.x + n.x * 7f, end.y + n.y * 7f, 0f),
                    new Vector3(end.x + left.x * 5f, end.y + left.y * 5f, 0f),
                    new Vector3(end.x - left.x * 5f, end.y - left.y * 5f, 0f)
                };
                Handles.DrawAAConvexPolygon(head);
            }

            // Light
            Handles.color = new Color(1f, 1f, 1f, 0.35f);
            Handles.DrawAAPolyLine(1.5f, new Vector3(c.x, c.y, 0f), new Vector3(lightPx.x, lightPx.y, 0f));
            if(front)
            {
                Handles.color = new Color(Lemon.r, Lemon.g, Lemon.b, 0.28f);
                Handles.DrawSolidDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 10.5f);
                Handles.color = Lemon;
                Handles.DrawSolidDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 6.5f);
            }
            else
            {
                Handles.color = new Color(Lemon.r, Lemon.g, Lemon.b, 0.55f);
                Handles.DrawWireDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 7f);
                Handles.DrawWireDisc(new Vector3(lightPx.x, lightPx.y, 0f), Vector3.forward, 5f);
            }

            GUI.Label(new Rect(pad.x, pad.yMax - 16f, pad.width, 14f), ML.T(front ? "● 光在前方" : "○ 光在後方"), centerMini);
        }

        public static string Describe(Vector3 dir, int space)
        {
            int h = dir.x < -0.3f ? -1 : (dir.x > 0.3f ? 1 : 0);    // -1 left, 1 right
            int v = dir.y > 0.3f ? 1 : (dir.y < -0.3f ? -1 : 0);     // 1 up, -1 down
            int d = dir.z > 0.35f ? 1 : (dir.z < -0.35f ? -1 : 0);   // 1 front, -1 back, 0 side
            switch(ML.Current)
            {
                case ML.Language.English:
                {
                    string from = DescribeEn(h, v, "front");
                    string to = (h != 0 || v != 0) ? DescribeEn(-h, -v, null) : "straight behind (barely visible)";
                    string side = d > 0 ? "front" : (d < 0 ? "back" : "side");
                    return "Light from the " + from + " (" + side + ")\nShadow falls to the " + to;
                }
                case ML.Language.Korean:
                {
                    string from = DescribeKo(h, v, "정면");
                    string to = (h != 0 || v != 0) ? DescribeKo(-h, -v, null) : "바로 뒤 (거의 보이지 않음)";
                    string side = d > 0 ? "앞쪽" : (d < 0 ? "뒤쪽" : "측면");
                    return from + "·" + side + "에서 빛이 비침\n그림자 방향: " + to;
                }
                case ML.Language.Japanese:
                {
                    string from = DescribeJa(h, v, "正面");
                    string to = (h != 0 || v != 0) ? DescribeJa(-h, -v, null) : "真後ろ（ほぼ見えない）";
                    string side = d > 0 ? "前方" : (d < 0 ? "後方" : "側面");
                    return from + "・" + side + "から光が当たる\n影の向き：" + to;
                }
                default:
                {
                    string hs = h < 0 ? "左" : (h > 0 ? "右" : "");
                    string vs = v > 0 ? "上" : (v < 0 ? "下" : "");
                    string ds = d > 0 ? "前方" : (d < 0 ? "後方" : "側面");
                    string from = (hs + vs).Length > 0 ? (hs + vs) : "正";
                    string sh = h < 0 ? "右" : (h > 0 ? "左" : "");
                    string sv = v > 0 ? "下" : (v < 0 ? "上" : "");
                    string to = (sh + sv).Length > 0 ? (sh + sv) : "正後方（幾乎看不到）";
                    return "光從" + from + "・" + ds + "照過來\n影子落向：" + to;
                }
            }
        }

        private static string DescribeEn(int h, int v, string center)
        {
            string hs = h < 0 ? "left" : (h > 0 ? "right" : "");
            string vs = v > 0 ? "upper" : (v < 0 ? "lower" : "");
            if(hs.Length == 0 && vs.Length == 0) return center;
            if(hs.Length == 0) return v > 0 ? "top" : "bottom";
            return vs.Length > 0 ? vs + " " + hs : hs;
        }

        private static string DescribeKo(int h, int v, string center)
        {
            string hs = h < 0 ? "왼쪽" : (h > 0 ? "오른쪽" : "");
            string vs = v > 0 ? "위" : (v < 0 ? "아래" : "");
            if(hs.Length == 0 && vs.Length == 0) return center;
            if(hs.Length == 0) return vs;
            return vs.Length > 0 ? hs + " " + vs : hs;
        }

        private static string DescribeJa(int h, int v, string center)
        {
            string vs = v > 0 ? "上" : (v < 0 ? "下" : "");
            string hs = h < 0 ? "左" : (h > 0 ? "右" : "");
            if(hs.Length == 0 && vs.Length == 0) return center;
            return hs + vs;
        }

        //------------------------------------------------------------------------------------------
        // Skin Press live 2D cross-section preview diagram

        private const int IndentCurveSamples = 48;
        private static readonly Vector3[] indentCurvePts = new Vector3[IndentCurveSamples + 1];
        private static readonly float[] indentCurveY = new float[IndentCurveSamples + 1];
        private static readonly float[] indentDentArr = new float[IndentCurveSamples + 1];
        private static readonly float[] indentShadowArr = new float[IndentCurveSamples + 1];

        /// <summary>
        /// Draws a live cross-section diagram of a finger pressing into skin, reflecting Depth, Softness,
        /// Bulge, Blush, and Contact Shadow in real time.
        /// </summary>
        public static void IndentPreviewCard(
            bool enabled,
            float maxDepth,
            float softness,
            float bulge,
            float sharpness,
            float tintStrength,
            Color tintColor,
            float shadowIntensity,
            Color shadowColor,
            bool mixed)
        {
            InitStyles();
            Rect card = GUILayoutUtility.GetRect(10f, 108f, GUILayout.ExpandWidth(true));
            Rect plot = new Rect(card.x + 8f, card.y + 6f, Mathf.Max(40f, card.width - 16f), card.height - 28f);
            Rect info = new Rect(card.x + 8f, card.yMax - 20f, Mathf.Max(40f, card.width - 16f), 16f);

            if(Event.current.type == EventType.Repaint)
            {
                bool pro = EditorGUIUtility.isProSkin;
                Color bg = pro ? new Color(0.15f, 0.15f, 0.20f, 1f) : new Color(0.89f, 0.89f, 0.95f, 1f);
                Color border = pro ? new Color(Accent.r, Accent.g, Accent.b, 0.30f) : new Color(AccentDark.r, AccentDark.g, AccentDark.b, 0.38f);
                GUI.DrawTexture(card, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, bg, 0f, 6f);
                GUI.DrawTexture(card, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border, 1f, 6f);

                float effDepth = mixed ? 0.006f : Mathf.Clamp(maxDepth, 0f, 0.025f);
                float effSoft = mixed ? 0.012f : Mathf.Clamp(softness, 0.003f, 0.045f);
                float effBulge = mixed ? 0.15f : Mathf.Clamp(bulge, 0f, 0.6f);
                float effSharp = mixed ? 1f : Mathf.Clamp(sharpness, 0.4f, 2.5f);
                float effTint = (enabled && !mixed) ? Mathf.Clamp01(tintStrength) : (enabled ? 0.25f : 0.05f);
                float effShadow = (enabled && !mixed) ? Mathf.Clamp01(shadowIntensity) : (enabled ? 0.35f : 0.05f);
                Color effTintCol = mixed ? new Color(0.96f, 0.54f, 0.54f, 1f) : tintColor;
                Color effShadowCol = mixed ? new Color(0.68f, 0.56f, 0.58f, 1f) : shadowColor;

                float restY = plot.y + plot.height * 0.42f;
                float bottomY = plot.yMax - 2f;
                float maxDepthPx = Mathf.Max(8f, (bottomY - restY) * 0.68f);
                float depthPx = (effDepth / 0.020f) * maxDepthPx * (enabled ? 1f : 0.35f);
                depthPx = Mathf.Clamp(depthPx, enabled ? 2f : 1f, maxDepthPx);

                const float halfSpanM = 0.036f;
                const float fingerRadiusM = 0.006f;
                float pxPerM = (plot.width * 0.5f) / halfSpanM;
                float fingerRPx = Mathf.Clamp(fingerRadiusM * pxPerM, 10f, 20f);
                float cx = plot.center.x;
                float tipBottomY = restY + depthPx;

                for(int i = 0; i <= IndentCurveSamples; i++)
                {
                    float u = (i / (float)IndentCurveSamples) * 2f - 1f;
                    float x = cx + u * (plot.width * 0.5f);
                    float distM = Mathf.Abs(u) * halfSpanM;

                    float dent;
                    if(distM <= fingerRadiusM)
                    {
                        float k = distM / fingerRadiusM;
                        float cap = Mathf.Sqrt(Mathf.Max(0f, 1f - k * k * 0.72f));
                        float edgeWeight = Mathf.Clamp01(effSoft / (effSoft + 0.004f));
                        dent = Mathf.Lerp(cap, 1f - k * k * 0.32f, 0.35f * edgeWeight);
                    }
                    else
                    {
                        float t = Mathf.Clamp01(1f - (distM - fingerRadiusM) / effSoft);
                        float smooth = t * t * (3f - 2f * t);
                        dent = 0.68f * Mathf.Pow(smooth, effSharp);
                    }

                    // Side bulge peaking cleanly outside finger shoulder
                    float bDist = Mathf.Max(0f, distM - fingerRadiusM * 0.85f);
                    float bCenter = effSoft * 0.55f + 0.002f;
                    float bWidth = Mathf.Max(0.004f, effSoft * 0.55f);
                    float bArg = (bDist - bCenter) / bWidth;
                    float bulgeLift = effBulge * Mathf.Exp(-bArg * bArg * 1.6f) * (enabled ? 0.55f : 0.15f);

                    float y = Mathf.Clamp(restY + depthPx * (dent - bulgeLift), plot.y + 8f, bottomY - 3f);
                    indentCurveY[i] = y;
                    indentDentArr[i] = Mathf.Clamp01(dent);
                    indentShadowArr[i] = Mathf.Clamp01(Mathf.Exp(-(distM * distM) / (effSoft * effSoft * 0.75f + 1e-5f)));
                    indentCurvePts[i] = new Vector3(x, y, 0f);
                }

                Color prevHandles = Handles.color;
                try
                {
                    // Skin base color & per-slice blush / contact shadow gradient
                    Color skinBase = pro
                        ? new Color(0.95f, 0.79f, 0.72f, enabled ? 0.36f : 0.16f)
                        : new Color(0.96f, 0.78f, 0.70f, enabled ? 0.55f : 0.25f);
                    for(int i = 0; i < IndentCurveSamples; i++)
                    {
                        float x0 = indentCurvePts[i].x;
                        float x1 = indentCurvePts[i + 1].x;
                        float y0 = indentCurveY[i];
                        float y1 = indentCurveY[i + 1];
                        float dentAvg = 0.5f * (indentDentArr[i] + indentDentArr[i + 1]);
                        float shdAvg = 0.5f * (indentShadowArr[i] + indentShadowArr[i + 1]);

                        Color slice = skinBase;
                        if(effTint > 0.001f)
                        {
                            Color blush = effTintCol;
                            blush.a = slice.a;
                            slice = Color.Lerp(slice, blush, Mathf.Clamp01(dentAvg * effTint * 0.95f));
                        }
                        if(effShadow > 0.001f)
                        {
                            Color shd = effShadowCol;
                            shd.a = slice.a;
                            slice = Color.Lerp(slice, shd, Mathf.Clamp01(shdAvg * effShadow * 0.65f));
                        }

                        Handles.color = slice;
                        Handles.DrawAAConvexPolygon(
                            new Vector3(x0, y0, 0f),
                            new Vector3(x1, y1, 0f),
                            new Vector3(x1, bottomY, 0f),
                            new Vector3(x0, bottomY, 0f));
                    }

                    // Reference rest-surface line
                    Handles.color = pro ? new Color(1f, 1f, 1f, 0.14f) : new Color(0f, 0f, 0f, 0.16f);
                    Handles.DrawLine(new Vector3(plot.x, restY, 0f), new Vector3(plot.xMax, restY, 0f));

                    // Deformed surface contour
                    Handles.color = enabled
                        ? (pro ? new Color(0.98f, 0.85f, 0.79f, 0.92f) : new Color(0.45f, 0.30f, 0.26f, 0.92f))
                        : (pro ? new Color(0.75f, 0.75f, 0.82f, 0.45f) : new Color(0.45f, 0.45f, 0.52f, 0.45f));
                    Handles.DrawAAPolyLine(2.2f, indentCurvePts);

                    // Stylized fingertip capsule pressing into center pit
                    float tipCenterY = tipBottomY - fingerRPx * 0.82f;
                    float stemTopY = Mathf.Max(plot.y + 2f, tipCenterY - fingerRPx * 1.4f);
                    Color fingerFill = pro
                        ? new Color(Accent.r, Accent.g, Accent.b, enabled ? 0.28f : 0.12f)
                        : new Color(AccentDark.r, AccentDark.g, AccentDark.b, enabled ? 0.24f : 0.10f);
                    Color fingerStroke = pro
                        ? new Color(Accent.r, Accent.g, Accent.b, enabled ? 0.90f : 0.40f)
                        : new Color(AccentDark.r, AccentDark.g, AccentDark.b, enabled ? 0.85f : 0.40f);

                    Handles.color = fingerFill;
                    Handles.DrawSolidDisc(new Vector3(cx, tipCenterY, 0f), Vector3.forward, fingerRPx);
                    if(tipCenterY > stemTopY)
                    {
                        Handles.DrawAAConvexPolygon(
                            new Vector3(cx - fingerRPx, stemTopY, 0f),
                            new Vector3(cx + fingerRPx, stemTopY, 0f),
                            new Vector3(cx + fingerRPx, tipCenterY, 0f),
                            new Vector3(cx - fingerRPx, tipCenterY, 0f));
                    }
                    Handles.color = fingerStroke;
                    Handles.DrawWireArc(new Vector3(cx, tipCenterY, 0f), Vector3.forward, Vector3.left, 180f, fingerRPx);
                    Handles.DrawAAPolyLine(1.8f,
                        new Vector3(cx - fingerRPx, stemTopY, 0f),
                        new Vector3(cx - fingerRPx, tipCenterY, 0f));
                    Handles.DrawAAPolyLine(1.8f,
                        new Vector3(cx + fingerRPx, stemTopY, 0f),
                        new Vector3(cx + fingerRPx, tipCenterY, 0f));
                }
                finally
                {
                    Handles.color = prevHandles;
                }

                // Footer metrics + live blush/shadow color dots
                string summary;
                if(mixed) summary = ML.T("多材質數值混合（拖曳下方滑桿可統一）");
                else if(!enabled) summary = ML.T("目前未啟用（勾選上方開關即可即時預覽效果）");
                else summary = ML.F("深度 {0:0.0} mm · 柔軟 {1:0.0} mm · 擠出 {2:0}%", maxDepth * 1000f, softness * 1000f, bulge * 100f);

                float dotsW = !mixed ? 96f : 0f;
                GUI.Label(new Rect(info.x, info.y, info.width - dotsW, info.height), summary, EditorStyles.miniLabel);

                if(!mixed)
                {
                    float rx = info.xMax;
                    Color swatchBorder = pro ? new Color(1f, 1f, 1f, 0.25f) : new Color(0f, 0f, 0f, 0.25f);
                    Color shdSwatch = new Color(shadowColor.r, shadowColor.g, shadowColor.b, Mathf.Lerp(0.25f, 1f, shadowIntensity));
                    Rect shdBox = new Rect(rx - 12f, info.y + 3f, 10f, 10f);
                    GUI.DrawTexture(shdBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, shdSwatch, 0f, 2f);
                    GUI.DrawTexture(shdBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, swatchBorder, 1f, 2f);
                    Rect shdLbl = new Rect(shdBox.x - 32f, info.y, 30f, info.height);
                    GUI.Label(shdLbl, ML.T("陰影"), EditorStyles.miniLabel);

                    Color blushSwatch = new Color(tintColor.r, tintColor.g, tintColor.b, Mathf.Lerp(0.25f, 1f, tintStrength));
                    Rect blushBox = new Rect(shdLbl.x - 16f, info.y + 3f, 10f, 10f);
                    GUI.DrawTexture(blushBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, blushSwatch, 0f, 2f);
                    GUI.DrawTexture(blushBox, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, swatchBorder, 1f, 2f);
                    Rect blushLbl = new Rect(blushBox.x - 32f, info.y, 30f, info.height);
                    GUI.Label(blushLbl, ML.T("泛紅"), EditorStyles.miniLabel);
                }
            }
            GUILayout.Space(4f);
        }
    }

    // Automatically migrates existing lilMCR materials (and newly imported materials) so _MCR_SKIN_ON and
    // _MCR_MASKS_ON stay in sync without requiring manual clicks.
    // The whole-project pass loads every lilMCR material (and its textures), which takes a while in a project with
    // many avatars, so it runs once per project: a stamp in Library/ records that it was done. Raise ScanVersion when
    // the keyword rules change so updated projects are migrated again. Afterwards the Inspector, lilMCR's own tools
    // and the upload hook keep the keywords right.
    [InitializeOnLoad]
    internal sealed class MacaronKeywordAutoSync : AssetPostprocessor
    {
        private const string ScanVersion = "3";   // 3: occlusion method keywords (_MCR_OCC_*)
        private const string StampPath = "Library/lilMCR_KeywordScan.txt";

        static MacaronKeywordAutoSync()
        {
            if(ScanDone()) return;
            EditorApplication.delayCall += () =>
            {
                if(ScanDone()) return;
                if(MacaronCore.SyncAllProjectMaterialKeywords() > 0) AssetDatabase.SaveAssets();
                try { System.IO.File.WriteAllText(StampPath, ScanVersion); }
                catch(Exception e) { Debug.LogWarning("[lilMCR] " + e.Message); }
            };
        }

        private static bool ScanDone()
        {
            try { return System.IO.File.Exists(StampPath) && System.IO.File.ReadAllText(StampPath).Trim() == ScanVersion; }
            catch(Exception) { return false; }
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if(MacaronCore.ShouldInvalidateOwnershipCache(importedAssets, deletedAssets, movedAssets))
                MacaronCore.InvalidateOwnershipCache();
            if(importedAssets == null || importedAssets.Length == 0) return;
            List<string> matPaths = null;
            for(int i = 0; i < importedAssets.Length; i++)
            {
                string p = importedAssets[i];
                if(p != null && p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                    && p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)
                    && MacaronCore.MayBeMacaronMaterialFile(p))
                {
                    if(matPaths == null) matPaths = new List<string>();
                    matPaths.Add(p);
                }
            }
            if(matPaths == null) return;
            EditorApplication.delayCall += () =>
            {
                for(int i = 0; i < matPaths.Count; i++)
                {
                    Material m = AssetDatabase.LoadAssetAtPath<Material>(matPaths[i]);
                    if(m != null && MacaronCore.SyncShaderKeywords(m, false, false)) EditorUtility.SetDirty(m);
                }
            };
        }
    }

    internal sealed class MacaronKeywordBuildSync : IPreprocessBuildWithReport
    {
        public int callbackOrder { get { return 0; } }

        public void OnPreprocessBuild(BuildReport report)
        {
            MacaronCore.SyncAllProjectMaterialKeywords();
        }
    }

#if VRC_SDK_VRCSDK3
    // VRChat avatar uploads build asset bundles, which do not call IPreprocessBuildWithReport. lilToon's inspector also
    // clears every keyword of a material when it is edited (re-synced only while the lilMCR section is drawn), so the
    // avatar's materials are synced once more right before the upload. Runs before NDMF (-11000), so materials that
    // NDMF tools copy already carry the right keywords.
    public sealed class MacaronKeywordAvatarSync : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder { get { return -12000; } }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            try
            {
                int n = MacaronCore.SyncAvatarMaterialKeywords(avatarGameObject);
                n += MacaronCore.SyncCapturePasses(avatarGameObject);
                if(n > 0) Debug.Log("[lilMCR] " + n + " material(s): shader keywords / capture pass updated before upload.");
            }
            catch(Exception e)
            {
                // Never stop an upload because of this.
                Debug.LogWarning("[lilMCR] " + e.Message);
            }
            return true;
        }
    }
#endif
}
#endif
