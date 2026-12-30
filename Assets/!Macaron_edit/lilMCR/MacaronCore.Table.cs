#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace liltoon_MCR
{
    // Property table (material Inspector / Batch Settings). Part of MacaronCore (see MacaronCore.cs).
    public static partial class MacaronCore
    {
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

        private static MacaronProp Under(string toggle, MacaronProp p) { p.ParentToggle = toggle; return p; }
        private static MacaronProp UnderEither(string toggle, string other, MacaronProp p) { p.ParentOther = other; return Under(toggle, p); }
        private static MacaronProp Direction(string name, string label, string spaceProp, string tooltip = null)
        {
            return new MacaronProp { Name = name, Label = label, Kind = MacaronPropKind.Direction, SpaceProp = spaceProp, Tooltip = tooltip };
        }

        private static bool IsOffsetRim(Func<string, float> g) { return g(PropRimMode) > 0.5f; }
        private static bool IsDepthRim(Func<string, float> g) { return !IsOffsetRim(g); }

        // A mask row with its strength on the same line (two entries: the texture and its amount).
        private static void AddMask(MacaronSection section, string toggle, string name, string label, string amountLabel, string tooltip)
        {
            MacaronProp mask = Under(toggle, P(name, label, MacaronPropKind.Texture, tooltip));
            mask.TextureExtra = name + "Amount";
            section.Props.Add(mask);
            MacaronProp amount = Under(toggle, P(name + "Amount", amountLabel, MacaronPropKind.Slider));
            amount.InlineExtra = true;
            section.Props.Add(amount);
        }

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
            // Keep option 4 hidden and normalize legacy materials (Standard no 2x2 -> Standard).
            occ.Props.Add(HideOptions(Popup("_MCR_OccQuality", "品質", new[] { "輕量", "標準", "標準（無 2×2）", "精細", "最高", "⚠️ 拍照用（超高負擔）" }, new[] { 0f, 1f, 4f, 2f, 3f, OccQualityPhoto }),
                (g, v) => Mathf.Approximately(v, OccQualityNo2x2), v => OccQualityStandard));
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
            MacaronProp rimMode = Popup(PropRimMode, "輪廓光類型", new[] { "深度輪廓光", "Offset Rim" }, new[] { 0f, 1f },
                "深度輪廓光：沿著前後景交界發光。Offset Rim：光從指定方向照出一道乾淨的邊光，寬度是實際公分，遠近看起來一致。兩種只會計算選中的那一種，各自的設定都會保留。");
            rimMode.Tabs = true;
            rim.Props.Add(rimMode);
            rim.Props.Add(When(P("_MCR_DepthRimColor", "輪廓光顏色", MacaronPropKind.Color), IsDepthRim));
            rim.Props.Add(When(P("_MCR_DepthRimIntensity", "輪廓光強度", MacaronPropKind.Slider), IsDepthRim));
            rim.Props.Add(When(Popup("_MCR_DepthRimDirection", "照射方向",
                new[] { "全輪廓", "朝向光源", "逆光限定" }, new[] { 0f, 1f, 2f },
                "全輪廓：所有前後景交界都會發光；朝向光源：跟隨固定方向光源，只在受光側亮起；逆光限定：僅在背對鏡頭的光線下亮出髮絲與邊緣光暈。"), IsDepthRim));
            rim.Props.Add(When(P("_MCR_DepthRimWidth", "輪廓光寬度 (px)", MacaronPropKind.Slider, "邊緣往內偵測深度斷差的像素寬度。"), IsDepthRim));
            rim.Props.Add(When(P("_MCR_DepthRimThreshold", "深度斷差門檻 (m)", MacaronPropKind.Slider, "相鄰像素深度差超過此距離才判定為輪廓邊界，避開斜坡面誤觸。"), IsDepthRim));
            rim.Props.Add(When(P("_MCR_DepthRimPower", "邊緣收斂", MacaronPropKind.Slider, "越高則輪廓光越貼緊極邊緣；越低則光暈越柔和寬厚。"), IsDepthRim));
            rim.Props.Add(When(P("_MCR_DepthRimAlbedoTint", "輪廓光帶入底色", MacaronPropKind.Slider, "讓輪廓光帶入材質本身的色相。"), IsDepthRim));
            rim.Props.Add(When(P("_MCR_OffsetRimColor", "主光顏色", MacaronPropKind.Color), IsOffsetRim));
            rim.Props.Add(When(P("_MCR_OffsetRimIntensity", "主光強度", MacaronPropKind.Slider), IsOffsetRim));
            rim.Props.Add(When(Direction("_MCR_OffsetRimDirection", "主光方向", "_MCR_OffsetRimSpace", "點擊或拖曳圓盤設定光從哪裡照過來，邊光會出現在同一側。"), IsOffsetRim));
            rim.Props.Add(When(P("_MCR_OffsetRimWidth", "邊光寬度（公分）", MacaronPropKind.Slider, "角色身上的實際寬度，走近或走遠都一樣。貼近看時會自動限制在畫面的一定比例內。"), IsOffsetRim));
            rim.Props.Add(When(P("_MCR_OffsetRimSoftness", "邊緣柔和度", MacaronPropKind.Slider, "0 = 俐落的動畫風邊光；1 = 往內慢慢淡掉。"), IsOffsetRim));
            rim.Props.Add(When(P("_MCR_OffsetRimAlbedoTint", "邊光帶入底色", MacaronPropKind.Slider, "讓輪廓光帶入材質本身的色相。"), IsOffsetRim));
            rim.Props.Add(When(P("_MCR_OffsetRimDual", "第二道光", MacaronPropKind.Toggle, "從另一側再加一道不同顏色的邊光。關閉時不計算。"), IsOffsetRim));
            rim.Props.Add(When(Under("_MCR_OffsetRimDual", P("_MCR_OffsetRimColor2", "第二道光顏色", MacaronPropKind.Color)), IsOffsetRim));
            rim.Props.Add(When(Under("_MCR_OffsetRimDual", P("_MCR_OffsetRimIntensity2", "第二道光強度", MacaronPropKind.Slider)), IsOffsetRim));
            rim.Props.Add(When(Under("_MCR_OffsetRimDual", Direction("_MCR_OffsetRimDirection2", "第二道光方向", "_MCR_OffsetRimSpace", "點擊或拖曳圓盤設定光從哪裡照過來，邊光會出現在同一側。")), IsOffsetRim));
            rim.Props.Add(When(Under("_MCR_OffsetRimDual", P("_MCR_OffsetRimBlend", "模糊兩色界線", MacaronPropKind.Toggle, "開啟：兩個顏色在交界處慢慢混合。關閉：一條俐落的界線直接分成兩色。")), IsOffsetRim));
            rim.Props.Add(When(Under("_MCR_OffsetRimBlend", P("_MCR_OffsetRimBlendWidth", "模糊範圍", MacaronPropKind.Slider, "數值越大，兩個顏色混合的範圍越寬。")), g => IsOffsetRim(g) && g("_MCR_OffsetRimDual") > 0.5f));
            rim.Props.Add(When(Popup(PropRimGradient, "上下漸層", new[] { "關閉", "由上往下", "由下往上" }, new[] { 0f, 1f, 2f },
                "沿著角色身高從不亮漸變到全亮。由上往下：頭部不亮，越往腳越亮；由下往上：腳部不亮，越往頭越亮。"), IsOffsetRim));
            rim.Props.Add(When(Pair("_MCR_OffsetRimGradientRange", "漸層範圍（身高）", "下緣", "上緣", 0f, 1f,
                "漸層在身高的哪一段變化。0 = 腳底、1 = 頭頂，範圍以外維持不亮或全亮。"), g => IsOffsetRim(g) && g(PropRimGradient) > 0.5f));
            rim.Props.Add(When(Adv(Popup("_MCR_OffsetRimSpace", "方向基準", SpaceLabels, new[] { 0f, 1f, 2f })), IsOffsetRim));
            rim.Props.Add(When(Adv(P("_MCR_OffsetRimFollow", "跟隨光照選單方向", MacaronPropKind.Toggle, "遊戲內光照選單調整「光源方向」或「陰影方向」的上下左右時，邊光一起轉；兩道光會維持相對位置。兩者都有使用時以光源方向為準。關閉則固定在上面設定的方向。")), IsOffsetRim));
            rim.Props.Add(When(Adv(P("_MCR_OffsetRimThreshold", "邊光深度門檻 (m)", MacaronPropKind.Slider, "前後距離超過這個值才會出現邊光。身體上出現多餘的光時調高，手貼近身體卻沒有邊光時調低。")), IsOffsetRim));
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
                "白 = 可凹陷、黑 = 排除（R 通道）。建議將眼皮與睫毛周圍塗黑排除。"), g => g("_MCR_IndentMaskSource") < 0.5f || g("_MCR_IndentSoftMask") > 0.5f);
            indentMask.TextureExtra = "_MCR_IndentMaskAmount";
            indent.Props.Add(indentMask);
            indent.Props.Add(P("_MCR_IndentSoftMask", "柔軟度跟著遮罩", MacaronPropKind.Toggle,
                "用凹陷遮罩的 G 通道決定每個位置有多軟：白 = 最軟（使用上面的柔軟範圍）、黑 = 最硬、灰色依深淺平滑過渡，畫成漸層就會慢慢變硬；黑白直接相接會出現摺痕，漸層建議 5 公分以上。深度仍由 R 通道控制；純灰階的圖兩者會一起變，只想改柔軟度時把遮罩強度調成 0。貼圖請關閉 sRGB。"));
            indent.Props.Add(Under("_MCR_IndentSoftMask", P("_MCR_IndentSoftMin", "黑色擴散範圍 (m)", MacaronPropKind.Slider,
                "遮罩全黑的位置，凹陷往外擴散多寬。數字越小越硬，不會超過上面的柔軟範圍，也不會改變凹陷深度。")));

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
            // Halftone and droplets: main pass, same materials as GT7.
            finish.Props.Add(P(PropHalftone, "漫畫網點", MacaronPropKind.Toggle, "把暗部畫成漫畫印刷的網點。網點大小是實際公分，身上每個部位都一樣大；遠看太小時會自動淡成平均的顏色，不會閃爍。"));
            finish.Props.Add(P(PropPcssHalftone, "PCSS 網點", MacaronPropKind.Toggle, "把 PCSS／PCF 的落影畫成網點。和「漫畫網點」分開開關，可以只開其中一個；樣式、大小、密度等設定兩者共用。"));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, Popup("_MCR_HalftoneKind", "網點樣式",
                new[] { "圓點", "斜線", "交叉線", "菱格", "波浪", "手繪排線", "噴點", "星形" }, new[] { 0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f })));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, P("_MCR_HalftoneSize", "網點大小（公分）", MacaronPropKind.Slider, "網點和間距一起放大縮小。")));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, P("_MCR_HalftoneDensity", "網點密度", MacaronPropKind.Slider, "網點之間的距離，點的大小不變。越大越密、越深；1 = 標準。")));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, P("_MCR_HalftoneAngle", "網點角度", MacaronPropKind.Slider)));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, P("_MCR_HalftoneUV", "網點跟著 UV", MacaronPropKind.Toggle, "關閉（建議）：像把網點紙蓋在畫面上，斜線在每個部位、每個面都是同一個方向，角色轉身時線條會在表面上滑動。開啟：網點貼在模型的 UV 上，不會滑動，但方向會跟著 UV 轉。")));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, P("_MCR_HalftoneStrength", "網點強度", MacaronPropKind.Slider)));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, P("_MCR_HalftoneLess", "減少影子", MacaronPropKind.Slider, "覺得影子太多時調高：影子從邊緣往內縮，其他暗部也跟著變淡。0 = 原本的影子範圍，1 = 沒有影子。「漫畫網點」和「PCSS 網點」都會套用。")));
            finish.Props.Add(UnderEither(PropHalftone, PropPcssHalftone, P("_MCR_HalftoneSoft", "邊緣漸層", MacaronPropKind.Slider, "影子邊緣的網點由小慢慢變大，越高漸層越寬。0 = 邊緣直接切開。")));
            finish.Props.Add(Under(PropHalftone, P("_MCR_HalftoneColor", "網點顏色", MacaronPropKind.Color, "只用在「漫畫網點」。「PCSS 網點」用的是 PCSS 的影子顏色。")));
            finish.Props.Add(Under(PropHalftone, P("_MCR_HalftoneFlat", "影子平塗程度", MacaronPropKind.Slider, "把原本的影子塗平，讓網點更清楚。0 = 保留原本的影子。只用在「漫畫網點」。")));

            finish.Props.Add(P(PropDroplet, "水滴", MacaronPropKind.Toggle, "停在表面的水珠，加上往下流的水滴。不論姿勢，永遠朝世界的下方流；接近水平的面只有水珠。大小是實際公分，身上每個部位都一樣大。"));
            finish.Props.Add(Under(PropDroplet, P("_MCR_DropletBeads", "水珠密度", MacaronPropKind.Slider, "停在表面不動的水珠有多密，大小不變。0 = 沒有水珠。")));
            finish.Props.Add(Under(PropDroplet, P("_MCR_DropletFlow", "水流密度", MacaronPropKind.Slider, "往下流的水滴與水痕有多密，大小不變。0 = 沒有水流。")));
            finish.Props.Add(Under(PropDroplet, P("_MCR_DropletSize", "水滴大小（公分）", MacaronPropKind.Slider)));
            finish.Props.Add(Under(PropDroplet, P("_MCR_DropletSpeed", "流動速度（公分／秒）", MacaronPropKind.Slider)));
            finish.Props.Add(Under(PropDroplet, P("_MCR_DropletShine", "水滴反光", MacaronPropKind.Slider, "光源照在水上的亮點。")));
            finish.Props.Add(Under(PropDroplet, P("_MCR_DropletReflect", "反射世界", MacaronPropKind.Slider, "水面映出世界的天空盒或反射探針，像真的水。0 = 不反射。")));
            AddMask(finish, PropDroplet, PropDropletMask, "水滴遮罩", "水滴遮罩強度", "白 = 有水滴、黑 = 沒有水滴（R 通道）。");

            // PCSS pass: only materials with lilMCR PCSS have these; no effect while the shadow type is PCF.
            finish.Props.Add(P(PropTransmission, "逆光透光", MacaronPropKind.Toggle, "光從背後照過來時，耳朵、手指、薄布這類較薄的地方會透出光。需要 PCSS。"));
            finish.Props.Add(Under(PropTransmission, P("_lilMCRPCSS_TransColor", "逆光透光顏色", MacaronPropKind.Color)));
            finish.Props.Add(Under(PropTransmission, P("_lilMCRPCSS_TransStrength", "透光強度", MacaronPropKind.Slider)));
            finish.Props.Add(Under(PropTransmission, P("_lilMCRPCSS_TransDepth", "可透厚度（公分）", MacaronPropKind.Slider, "比這個厚的地方不會透光。")));
            AddMask(finish, PropTransmission, PropTransmissionMask, "透光遮罩", "透光遮罩強度", "白 = 會透光、黑 = 不透光（R 通道）。");

            finish.Props.Add(P(PropPattern, "落影圖樣", MacaronPropKind.Toggle, "像陽光穿過樹葉或百葉窗，在角色身上落下圖樣，並和真正的影子自然融合。需要 PCSS。"));
            finish.Props.Add(Under(PropPattern, Popup(PropPatternKind, "圖樣",
                new[] { "樹影", "百葉窗", "窗格", "水波光", "星星", "櫻花", "菱格", "自訂貼圖" }, new[] { 0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f })));
            finish.Props.Add(When(Under(PropPattern, P(PropPatternTex, "自訂圖樣貼圖", MacaronPropKind.Texture, "白 = 影子、黑 = 光（R 通道）。請用可以無縫重複的貼圖。")),
                g => Mathf.RoundToInt(g(PropPatternKind)) == PatternKindOwn));
            finish.Props.Add(Under(PropPattern, Popup("_lilMCRPCSS_PatternArea", "圖樣套用範圍",
                new[] { "正面光照區", "影子區", "全部套用" }, new[] { 0f, 1f, 2f },
                "正面光照區：圖樣落在照到光的地方，背面維持原本的影子並平順過渡。影子區：照到光的地方不變，影子裡透出圖樣的光。全部套用：圖樣從光照區連續到影子區。")));
            finish.Props.Add(Under(PropPattern, P("_lilMCRPCSS_PatternStrength", "圖樣強度", MacaronPropKind.Slider)));
            finish.Props.Add(Under(PropPattern, P("_lilMCRPCSS_PatternSize", "圖樣放大縮小", MacaronPropKind.Slider, "整個圖樣放大或縮小。1 = 標準，2 = 兩倍大，0.5 = 一半。")));
            finish.Props.Add(Under(PropPattern, P("_lilMCRPCSS_PatternDensity", "圖樣密度", MacaronPropKind.Slider, "圖案的多寡；百葉窗、窗格、菱格則是線條的粗細。1 = 標準。自訂貼圖是調整深色範圍的多寡，1 = 貼圖原樣。")));
            finish.Props.Add(Under(PropPattern, P("_lilMCRPCSS_PatternAngle", "圖樣旋轉", MacaronPropKind.Slider)));
            finish.Props.Add(Under(PropPattern, Pair("_lilMCRPCSS_PatternOffset", "圖樣位置", "左右", "上下", -1f, 1f)));
            finish.Props.Add(Under(PropPattern, Pair("_lilMCRPCSS_PatternScroll", "飄動速度", "左右", "上下", -0.5f, 0.5f, "圖樣慢慢移動的速度。0 = 不動。")));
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

    }
}
#endif
