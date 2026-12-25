using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    public enum BodyStudioPresetCategory
    {
        User = 0,
        HeadRatio = 1,
        AnimeArchetype = 2,
    }

    [Serializable]
    public sealed class BodyStudioPresetData
    {
        public int version = 1;
        public string id = "";
        public string name = "Custom";
        public string description = "";
        public string savedAtUtc = "";
        public BodyStudioPresetCategory category = BodyStudioPresetCategory.User;
        public float targetHeadRatio = 0f;
        public BodyTargetProfile targets;
        public BodyMainParams main = BodyMainParams.Default();
        public BodyFineParams fine = BodyFineParams.Default();

        public BodyStudioPresetData Clone()
        {
            var copy = new BodyStudioPresetData
            {
                version = version,
                id = id ?? "",
                name = name ?? "Custom",
                description = description ?? "",
                savedAtUtc = savedAtUtc ?? "",
                category = category,
                targetHeadRatio = targetHeadRatio,
                targets = targets,
                main = main,
                fine = fine,
            };
            copy.main.Clamp();
            copy.fine.Clamp();
            return copy;
        }
    }

    /// <summary>
    /// JSON import/export, head-to-body ratio presets, and anime archetype body proportion presets.
    /// Zero .asset files are created; operates purely in memory and JSON string serialization.
    /// </summary>
    public static class BodyStudioPreset
    {
        public const int CurrentFormatVersion = 1;
        public const string NotAPresetKey = "這份 JSON 不是單一的 Body Studio 體型預設。";

        public static string ToJson(MacaronBodyStudio studio, string presetName = null, bool prettyPrint = true)
        {
            return ToJson(
                studio != null ? studio.main : BodyMainParams.Default(),
                studio != null ? studio.fine : BodyFineParams.Default(),
                string.IsNullOrWhiteSpace(presetName)
                    ? (studio != null && !string.IsNullOrWhiteSpace(studio.activePresetName) ? studio.activePresetName : "Custom")
                    : presetName,
                prettyPrint);
        }

        public static string ToJson(BodyStudioDraft draft, string presetName = null, bool prettyPrint = true)
        {
            return ToJson(
                draft != null ? draft.main : BodyMainParams.Default(),
                draft != null ? draft.fine : BodyFineParams.Default(),
                string.IsNullOrWhiteSpace(presetName)
                    ? (draft != null && !string.IsNullOrWhiteSpace(draft.activePresetName) ? draft.activePresetName : "Custom")
                    : presetName,
                prettyPrint);
        }

        public static string ToJson(BodyMainParams main, BodyFineParams fine, string presetName, bool prettyPrint = true)
        {
            var data = new BodyStudioPresetData
            {
                version = CurrentFormatVersion,
                name = string.IsNullOrWhiteSpace(presetName) ? "Custom" : presetName,
                category = BodyStudioPresetCategory.User,
                main = main,
                fine = fine,
            };
            data.main.Clamp();
            data.fine.Clamp();
            return JsonUtility.ToJson(data, prettyPrint);
        }

        public static bool TryFromJson(string json, out BodyStudioPresetData data, out string error)
        {
            data = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "Preset JSON is empty.";
                return false;
            }
            try
            {
                // JsonUtility ignores fields it does not know, so any JSON object would pass as a preset with default values.
                var found = new BodyStudioPresetData { main = default, fine = default };
                JsonUtility.FromJsonOverwrite(json, found);
                if (found.main.Equals(default(BodyMainParams)) && found.fine.Equals(default(BodyFineParams)))
                {
                    error = NotAPresetKey;
                    return false;
                }
                var parsed = new BodyStudioPresetData();
                JsonUtility.FromJsonOverwrite(json, parsed);
                if (parsed.version <= 0)
                {
                    error = "Invalid preset version.";
                    return false;
                }
                parsed.main.Clamp();
                parsed.fine.Clamp();
                if (string.IsNullOrWhiteSpace(parsed.name)) parsed.name = "Imported Preset";
                data = parsed;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void ApplyTo(BodyStudioPresetData data, MacaronBodyStudio studio)
        {
            if (data == null || studio == null) return;
            BodyMainParams m = data.main;
            BodyFineParams f = data.fine;
            m.Clamp();
            f.Clamp();
            studio.main = m;
            studio.fine = f;
            studio.activePresetName = data.name ?? "";
        }

        public static void ApplyTo(BodyStudioPresetData data, BodyStudioDraft draft, string displayNameOverride = null)
        {
            if (data == null || draft == null) return;
            BodyMainParams m = data.main;
            BodyFineParams f = data.fine;
            m.Clamp();
            f.Clamp();
            draft.main = m;
            draft.fine = f;
            draft.activePresetName = !string.IsNullOrWhiteSpace(displayNameOverride)
                ? displayNameOverride
                : (data.name ?? "");
        }

        /// <summary>
        /// Backwards-compatible accessor returning anime archetype presets.
        /// </summary>
        public static List<BodyStudioPresetData> GetBuiltInPresets()
        {
            return GetAnimeArchetypePresets();
        }

        /// <summary>
        /// Common 2.5-to-8 head-to-body ratio presets solved adaptively against the avatar's baseline proportions.
        /// Static parameters act as fallbacks when Humanoid baseline metrics cannot be measured.
        /// </summary>
        public static List<BodyStudioPresetData> GetHeadRatioPresets()
        {
            var list = new List<BodyStudioPresetData>(11);

            AddHeadRatio(list, 2.5f, "2.5 頭身（超Ｑ版娃娃）", "超Ｑ版大頭娃娃身形，適合可愛玩偶與徽章風", 0.76f, 1.46f, 0.72f, 0.80f, 0.76f);
            AddHeadRatio(list, 3.0f, "3 頭身（Ｑ版黏土人）", "經典三頭身Ｑ版比例，圓潤短肢、頭部飽滿", 0.80f, 1.38f, 0.77f, 0.84f, 0.82f);
            AddHeadRatio(list, 4.0f, "4 頭身（ミニキャラ）", "迷你Ｑ版動漫角色常見比例，輕巧可愛", 0.86f, 1.24f, 0.85f, 0.90f, 0.88f);
            AddHeadRatio(list, 4.5f, "4.5 頭身（幼年／可愛系）", "偏軟萌的童顏比例，保留活動自然感", 0.90f, 1.16f, 0.90f, 0.94f, 0.92f);
            AddHeadRatio(list, 5.0f, "5 頭身（日系幼萌／正太蘿莉）", "標準日系可愛幼年／蘿莉／正太黃金比例", 0.94f, 1.08f, 0.96f, 0.97f, 0.96f);
            AddHeadRatio(list, 5.5f, "5.5 頭身（日系萌系／偏嬌小）", "偏軟萌的日系嬌小比例，頭部略顯圓潤可愛", 0.98f, 1.02f, 1.00f, 1.00f, 0.99f);
            AddHeadRatio(list, 6.0f, "6 頭身（均衡標準比例）", "頭身與四肢比例均衡的自然六頭身體態", 1.01f, 0.96f, 1.04f, 1.02f, 1.02f);
            AddHeadRatio(list, 6.5f, "6.5 頭身（標準動漫身形）", "王道動畫與輕小說常見的高挑修長比例", 1.04f, 0.91f, 1.08f, 1.03f, 1.05f);
            AddHeadRatio(list, 7.0f, "7 頭身（成年寫實／御姐美男）", "接近真人與寫實系動漫的修長成年體態", 1.07f, 0.86f, 1.12f, 1.04f, 1.07f);
            AddHeadRatio(list, 7.5f, "7.5 頭身（九頭身預備／高挑）", "視覺極為修長的高挑御姐或俊美青年體態", 1.10f, 0.81f, 1.17f, 1.05f, 1.10f);
            AddHeadRatio(list, 8.0f, "8 頭身（模特兒／八頭身黃金比）", "時尚伸展台與少女漫長腿超修長黃金比例", 1.13f, 0.77f, 1.22f, 1.07f, 1.13f);

            return list;
        }

        private static void AddHeadRatio(
            List<BodyStudioPresetData> list,
            float targetRatio,
            string name,
            string desc,
            float height,
            float headSize,
            float legLength,
            float torsoLength,
            float armLength)
        {
            BodyMainParams m = BodyMainParams.Default();
            m.overallHeight = height;
            m.headSize = headSize;
            m.legLength = SymmetricFloat.Create(legLength);
            m.torsoLength = torsoLength;
            m.armLength = SymmetricFloat.Create(armLength);
            m.Clamp();

            BodyFineParams f = BodyFineParams.Default();
            f.Clamp();

            float tNorm = Mathf.Clamp01((targetRatio - 2.5f) / 5.5f);
            var targets = new BodyTargetProfile
            {
                useAdaptiveTargets = true,
                targetHeightMeters = 0f,
                targetHeadRatio = targetRatio,
                targetLegRatio = Mathf.Lerp(0.46f, 0.67f, tNorm),
            };

            list.Add(new BodyStudioPresetData
            {
                version = CurrentFormatVersion,
                id = "headratio_" + targetRatio.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
                name = name,
                description = desc,
                category = BodyStudioPresetCategory.HeadRatio,
                targetHeadRatio = targetRatio,
                targets = targets,
                main = m,
                fine = f,
            });
        }

        /// <summary>
        /// Curated anime and VRChat archetype proportions with localized titles and descriptions.
        /// </summary>
        public static List<BodyStudioPresetData> GetAnimeArchetypePresets()
        {
            var list = new List<BodyStudioPresetData>(16);

            // 1. Default
            list.Add(new BodyStudioPresetData
            {
                version = CurrentFormatVersion,
                id = "anime_default",
                name = "還原預設（原始體型）",
                description = "完全恢復角色原始出廠骨架比例",
                category = BodyStudioPresetCategory.AnimeArchetype,
                main = BodyMainParams.Default(),
                fine = BodyFineParams.Default(),
            });

            // 2. Petite Loli
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 0.80f;
                m.headSize = 1.16f;
                m.neckLength = 0.94f;
                m.neckThickness = 0.94f;
                m.shoulderWidth = SymmetricFloat.Create(-0.014f);
                m.breastSize = SymmetricFloat.Create(0.68f);
                m.breastProjection = SymmetricFloat.Create(0.72f);
                m.torsoWaistWidth = 0.95f;
                m.torsoLength = 0.93f;
                m.hipWidth = 0.96f;
                m.armLength = SymmetricFloat.Create(0.92f);
                m.armThickness = SymmetricFloat.Create(0.94f);
                m.legLength = SymmetricFloat.Create(0.91f);
                var f = BodyFineParams.Default();
                f.handSize = SymmetricFloat.Create(0.92f);
                f.footSize = SymmetricFloat.Create(0.90f);
                AddAnime(list, "anime_loli", "軟萌幼女／蘿莉", "嬌小身高、圓潤頭身與窄肩平板線條", m, f,
                    MakeTarget(1.18f, 4.6f, 0.54f, 0.106f, 0.084f, 0.098f, 0.042f));
            }

            // 3. Chibi Mascot
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 0.76f;
                m.headSize = 1.38f;
                m.neckLength = 0.88f;
                m.shoulderWidth = SymmetricFloat.Create(-0.012f);
                m.breastSize = SymmetricFloat.Create(0.75f);
                m.torsoWaistWidth = 1.05f;
                m.torsoWaistDepth = 1.06f;
                m.torsoLength = 0.88f;
                m.hipWidth = 1.04f;
                m.armLength = SymmetricFloat.Create(0.84f);
                m.armThickness = SymmetricFloat.Create(1.06f);
                m.legLength = SymmetricFloat.Create(0.78f);
                m.thighThickness = SymmetricFloat.Create(1.05f);
                var f = BodyFineParams.Default();
                f.handSize = SymmetricFloat.Create(1.08f);
                f.footSize = SymmetricFloat.Create(1.06f);
                AddAnime(list, "anime_chibi", "Ｑ版吉祥物", "大幅放大頭部並縮短四肢的可愛布偶體型", m, f,
                    MakeTarget(1.00f, 3.2f, 0.47f, 0.116f, 0.098f, 0.108f, 0.048f));
            }

            // 4. Moe Bishoujo
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 0.94f;
                m.headSize = 1.05f;
                m.shoulderWidth = SymmetricFloat.Create(-0.008f);
                m.breastSize = SymmetricFloat.Create(0.92f);
                m.torsoWaistWidth = 0.93f;
                m.torsoWaistDepth = 0.94f;
                m.hipWidth = 0.99f;
                m.armLength = SymmetricFloat.Create(0.97f);
                m.armThickness = SymmetricFloat.Create(0.92f);
                m.legLength = SymmetricFloat.Create(0.98f);
                m.calfThickness = SymmetricFloat.Create(0.95f);
                var f = BodyFineParams.Default();
                f.handSize = SymmetricFloat.Create(0.95f);
                f.footSize = SymmetricFloat.Create(0.95f);
                AddAnime(list, "anime_moe", "日系萌系少女", "輕巧纖細肩線與柔和五頭半甜美輪廓", m, f,
                    MakeTarget(1.44f, 5.5f, 0.59f, 0.112f, 0.082f, 0.102f, 0.043f));
            }

            // 5. Genki Idol
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 0.98f;
                m.headSize = 1.01f;
                m.neckLength = 1.02f;
                m.shoulderWidth = SymmetricFloat.Create(-0.004f);
                m.breastSize = SymmetricFloat.Create(1.00f);
                m.torsoWaistWidth = 0.92f;
                m.torsoWaistDepth = 0.94f;
                m.hipWidth = 1.02f;
                m.armThickness = SymmetricFloat.Create(0.95f);
                m.legLength = SymmetricFloat.Create(1.06f);
                m.thighThickness = SymmetricFloat.Create(0.97f);
                m.calfThickness = SymmetricFloat.Create(0.95f);
                var f = BodyFineParams.Default();
                f.shoulderPosture = SymmetricFloat.Create(-0.004f);
                f.thighGap = SymmetricFloat.Create(0.003f);
                AddAnime(list, "anime_idol", "元氣少女／偶像風", "輕盈長腿搭配緊實細腰的舞台偶像比例", m, f,
                    MakeTarget(1.54f, 6.0f, 0.61f, 0.115f, 0.079f, 0.102f, 0.042f));
            }

            // 6. Slender Bishoujo
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.02f;
                m.headSize = 0.95f;
                m.neckLength = 1.06f;
                m.neckThickness = 0.93f;
                m.shoulderWidth = SymmetricFloat.Create(-0.005f);
                m.breastSize = SymmetricFloat.Create(0.90f);
                m.torsoWaistWidth = 0.88f;
                m.torsoWaistDepth = 0.90f;
                m.hipWidth = 0.95f;
                m.armLength = SymmetricFloat.Create(1.03f);
                m.armThickness = SymmetricFloat.Create(0.89f);
                m.legLength = SymmetricFloat.Create(1.08f);
                m.thighThickness = SymmetricFloat.Create(0.90f);
                m.calfThickness = SymmetricFloat.Create(0.90f);
                var f = BodyFineParams.Default();
                f.thighGap = SymmetricFloat.Create(0.006f);
                f.ankleThickness = SymmetricFloat.Create(0.92f);
                AddAnime(list, "anime_slender", "纖細美少女", "纖腰細肢、修長頸部與透明感美少女體態", m, f,
                    MakeTarget(1.60f, 6.4f, 0.62f, 0.108f, 0.072f, 0.090f, 0.035f));
            }

            // 7. Soft Plump / Chubby
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 0.97f;
                m.headSize = 1.01f;
                m.neckThickness = 1.02f;
                m.breastSize = SymmetricFloat.Create(1.26f);
                m.breastProjection = SymmetricFloat.Create(1.18f);
                m.torsoWaistWidth = 1.03f;
                m.torsoWaistDepth = 1.05f;
                m.hipWidth = 1.15f;
                m.hipDepth = 1.14f;
                m.armThickness = SymmetricFloat.Create(1.10f);
                m.thighThickness = SymmetricFloat.Create(1.16f);
                m.calfThickness = SymmetricFloat.Create(1.08f);
                var f = BodyFineParams.Default();
                f.hipMeatSize = SymmetricFloat.Create(1.16f);
                f.thighDepth = SymmetricFloat.Create(1.10f);
                AddAnime(list, "anime_plump", "豐滿微肉感", "柔和飽滿的大腿、臀部與自然柔軟體態", m, f,
                    MakeTarget(1.52f, 5.8f, 0.59f, 0.122f, 0.104f, 0.126f, 0.056f));
            }

            // 8. Glamorous Hourglass / Gyaru
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.03f;
                m.headSize = 0.94f;
                m.neckLength = 1.04f;
                m.breastSize = SymmetricFloat.Create(1.38f);
                m.breastProjection = SymmetricFloat.Create(1.26f);
                m.breastSpacing = SymmetricFloat.Create(-0.004f);
                m.torsoWaistWidth = 0.84f;
                m.torsoWaistDepth = 0.87f;
                m.hipWidth = 1.18f;
                m.hipDepth = 1.16f;
                m.armThickness = SymmetricFloat.Create(0.95f);
                m.legLength = SymmetricFloat.Create(1.07f);
                m.thighThickness = SymmetricFloat.Create(1.12f);
                m.calfThickness = SymmetricFloat.Create(0.96f);
                var f = BodyFineParams.Default();
                f.hipMeatSize = SymmetricFloat.Create(1.18f);
                f.hipMeatWidth = SymmetricFloat.Create(1.10f);
                f.thighDepth = SymmetricFloat.Create(1.08f);
                AddAnime(list, "anime_hourglass", "極致沙漏／辣妹風", "極窄細腰對比豐胸寬臀的性感曲線", m, f,
                    MakeTarget(1.62f, 6.5f, 0.63f, 0.118f, 0.070f, 0.128f, 0.052f));
            }

            // 9. Tall Onee-san
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.09f;
                m.headSize = 0.91f;
                m.neckLength = 1.07f;
                m.shoulderWidth = SymmetricFloat.Create(0.004f);
                m.breastSize = SymmetricFloat.Create(1.16f);
                m.breastProjection = SymmetricFloat.Create(1.10f);
                m.torsoWaistWidth = 0.90f;
                m.torsoWaistDepth = 0.93f;
                m.torsoLength = 1.04f;
                m.hipWidth = 1.06f;
                m.hipDepth = 1.05f;
                m.armLength = SymmetricFloat.Create(1.06f);
                m.armThickness = SymmetricFloat.Create(0.94f);
                m.legLength = SymmetricFloat.Create(1.12f);
                m.thighThickness = SymmetricFloat.Create(1.01f);
                m.calfThickness = SymmetricFloat.Create(0.95f);
                var f = BodyFineParams.Default();
                f.thighGap = SymmetricFloat.Create(0.004f);
                AddAnime(list, "anime_oneesan", "高挑御姐", "成熟修長七頭身搭配優雅腰臀比例", m, f,
                    MakeTarget(1.69f, 7.0f, 0.64f, 0.122f, 0.078f, 0.110f, 0.044f));
            }

            // 10. Supermodel
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.13f;
                m.headSize = 0.84f;
                m.neckLength = 1.10f;
                m.neckThickness = 0.92f;
                m.shoulderWidth = SymmetricFloat.Create(0.006f);
                m.breastSize = SymmetricFloat.Create(0.98f);
                m.torsoWaistWidth = 0.87f;
                m.torsoWaistDepth = 0.89f;
                m.torsoLength = 1.05f;
                m.hipWidth = 0.98f;
                m.armLength = SymmetricFloat.Create(1.10f);
                m.armThickness = SymmetricFloat.Create(0.90f);
                m.legLength = SymmetricFloat.Create(1.20f);
                m.thighThickness = SymmetricFloat.Create(0.92f);
                m.calfThickness = SymmetricFloat.Create(0.90f);
                var f = BodyFineParams.Default();
                f.thighGap = SymmetricFloat.Create(0.008f);
                f.calfLengthRatio = SymmetricFloat.Create(1.08f);
                AddAnime(list, "anime_model", "模特兒超修長", "接近八頭身的長腿高挑伸展台比例", m, f,
                    MakeTarget(1.76f, 7.7f, 0.67f, 0.124f, 0.073f, 0.096f, 0.037f));
            }

            // 11. Athletic Fit
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.03f;
                m.headSize = 0.96f;
                m.neckThickness = 1.06f;
                m.shoulderWidth = SymmetricFloat.Create(0.012f);
                m.breastSize = SymmetricFloat.Create(0.96f);
                m.torsoWaistWidth = 0.98f;
                m.torsoWaistDepth = 1.00f;
                m.hipWidth = 1.01f;
                m.armLength = SymmetricFloat.Create(1.02f);
                m.armThickness = SymmetricFloat.Create(1.07f);
                m.legLength = SymmetricFloat.Create(1.04f);
                m.thighThickness = SymmetricFloat.Create(1.08f);
                m.calfThickness = SymmetricFloat.Create(1.06f);
                var f = BodyFineParams.Default();
                f.thighDepth = SymmetricFloat.Create(1.06f);
                AddAnime(list, "anime_athletic", "運動健康系", "勻稱緊實的肩背與充滿線條感的腿部肌理", m, f,
                    MakeTarget(1.63f, 6.6f, 0.62f, 0.135f, 0.092f, 0.106f, 0.050f));
            }

            // 12. Androgynous / Boyish
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.02f;
                m.headSize = 0.96f;
                m.neckThickness = 1.03f;
                m.shoulderWidth = SymmetricFloat.Create(0.014f);
                m.breastSize = SymmetricFloat.Create(0.62f);
                m.breastProjection = SymmetricFloat.Create(0.65f);
                m.torsoWaistWidth = 1.02f;
                m.torsoWaistDepth = 1.02f;
                m.torsoLength = 1.03f;
                m.hipWidth = 0.92f;
                m.hipDepth = 0.94f;
                m.armLength = SymmetricFloat.Create(1.04f);
                m.armThickness = SymmetricFloat.Create(1.00f);
                m.legLength = SymmetricFloat.Create(1.05f);
                m.thighThickness = SymmetricFloat.Create(0.94f);
                var f = BodyFineParams.Default();
                f.thighGap = SymmetricFloat.Create(0.005f);
                AddAnime(list, "anime_androgynous", "中性／假小子", "俐落平胸與直線窄臀的帥氣中性比例", m, f,
                    MakeTarget(1.62f, 6.5f, 0.62f, 0.136f, 0.094f, 0.090f, 0.040f));
            }

            // 13. Shota / Petite Boy
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 0.87f;
                m.headSize = 1.10f;
                m.neckThickness = 0.98f;
                m.shoulderWidth = SymmetricFloat.Create(-0.004f);
                m.breastSize = SymmetricFloat.Create(0.65f);
                m.breastProjection = SymmetricFloat.Create(0.68f);
                m.torsoWaistWidth = 1.00f;
                m.torsoLength = 0.95f;
                m.hipWidth = 0.93f;
                m.armLength = SymmetricFloat.Create(0.96f);
                m.armThickness = SymmetricFloat.Create(0.97f);
                m.legLength = SymmetricFloat.Create(0.94f);
                m.thighThickness = SymmetricFloat.Create(0.94f);
                var f = BodyFineParams.Default();
                f.handSize = SymmetricFloat.Create(0.96f);
                AddAnime(list, "anime_shota", "正太／嬌小少年", "少年感直筒身形搭配較幼態的五頭比例", m, f,
                    MakeTarget(1.36f, 5.2f, 0.56f, 0.120f, 0.092f, 0.092f, 0.041f));
            }

            // 14. Anime Ikemen Teen
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.06f;
                m.headSize = 0.93f;
                m.neckLength = 1.04f;
                m.neckThickness = 1.05f;
                m.shoulderWidth = SymmetricFloat.Create(0.020f);
                m.breastSize = SymmetricFloat.Create(0.65f);
                m.breastProjection = SymmetricFloat.Create(0.72f);
                m.torsoWaistWidth = 0.98f;
                m.torsoWaistDepth = 1.01f;
                m.torsoLength = 1.04f;
                m.hipWidth = 0.91f;
                m.hipDepth = 0.94f;
                m.armLength = SymmetricFloat.Create(1.06f);
                m.armThickness = SymmetricFloat.Create(1.02f);
                m.legLength = SymmetricFloat.Create(1.08f);
                m.thighThickness = SymmetricFloat.Create(0.97f);
                var f = BodyFineParams.Default();
                f.collarboneLength = SymmetricFloat.Create(1.08f);
                f.handSize = SymmetricFloat.Create(1.04f);
                AddAnime(list, "anime_teenboy", "清爽動漫少年", "俐落寬肩窄腰的日系動畫男主身形", m, f,
                    MakeTarget(1.68f, 6.7f, 0.62f, 0.146f, 0.096f, 0.094f, 0.042f));
            }

            // 15. Tall Handsome / Butler
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.14f;
                m.headSize = 0.87f;
                m.neckLength = 1.06f;
                m.neckThickness = 1.08f;
                m.shoulderWidth = SymmetricFloat.Create(0.028f);
                m.breastSize = SymmetricFloat.Create(0.70f);
                m.breastProjection = SymmetricFloat.Create(0.75f);
                m.torsoWaistWidth = 1.00f;
                m.torsoWaistDepth = 1.03f;
                m.torsoLength = 1.06f;
                m.hipWidth = 0.93f;
                m.hipDepth = 0.95f;
                m.armLength = SymmetricFloat.Create(1.10f);
                m.armThickness = SymmetricFloat.Create(1.05f);
                m.legLength = SymmetricFloat.Create(1.14f);
                m.thighThickness = SymmetricFloat.Create(1.00f);
                var f = BodyFineParams.Default();
                f.collarboneLength = SymmetricFloat.Create(1.12f);
                f.handSize = SymmetricFloat.Create(1.06f);
                f.footLength = SymmetricFloat.Create(1.06f);
                AddAnime(list, "anime_butler", "高大美男／執事", "寬肩長腿的優雅修長成年男性比例", m, f,
                    MakeTarget(1.80f, 7.3f, 0.64f, 0.156f, 0.098f, 0.096f, 0.044f));
            }

            // 16. Muscular Hero
            {
                var m = BodyMainParams.Default();
                m.overallHeight = 1.15f;
                m.headSize = 0.88f;
                m.neckThickness = 1.18f;
                m.shoulderWidth = SymmetricFloat.Create(0.040f);
                m.breastSize = SymmetricFloat.Create(0.85f);
                m.breastProjection = SymmetricFloat.Create(0.88f);
                m.torsoWaistWidth = 1.08f;
                m.torsoWaistDepth = 1.12f;
                m.torsoLength = 1.05f;
                m.hipWidth = 0.98f;
                m.hipDepth = 1.02f;
                m.armLength = SymmetricFloat.Create(1.08f);
                m.armThickness = SymmetricFloat.Create(1.22f);
                m.legLength = SymmetricFloat.Create(1.08f);
                m.thighThickness = SymmetricFloat.Create(1.16f);
                m.calfThickness = SymmetricFloat.Create(1.14f);
                var f = BodyFineParams.Default();
                f.collarboneLength = SymmetricFloat.Create(1.16f);
                f.upperArmThickness = SymmetricFloat.Create(1.10f);
                f.handSize = SymmetricFloat.Create(1.10f);
                AddAnime(list, "anime_muscular", "精壯型男", "寬厚胸肩、強壯四肢的倒三角硬派身形", m, f,
                    MakeTarget(1.82f, 7.2f, 0.62f, 0.172f, 0.114f, 0.108f, 0.056f));
            }

            return list;
        }

        private static BodyTargetProfile MakeTarget(
            float heightMeters,
            float headRatio,
            float legRatio,
            float shoulderToHeight,
            float waistToHeight,
            float hipToHeight,
            float thighToHeight)
        {
            return new BodyTargetProfile
            {
                useAdaptiveTargets = true,
                targetHeightMeters = heightMeters,
                targetHeadRatio = headRatio,
                targetLegRatio = legRatio,
                targetShoulderToHeight = shoulderToHeight,
                targetWaistToHeight = waistToHeight,
                targetHipToHeight = hipToHeight,
                targetThighToHeight = thighToHeight,
            };
        }

        private static void AddAnime(
            List<BodyStudioPresetData> list,
            string id,
            string name,
            string desc,
            BodyMainParams main,
            BodyFineParams fine,
            BodyTargetProfile targets)
        {
            main.Clamp();
            fine.Clamp();
            list.Add(new BodyStudioPresetData
            {
                version = CurrentFormatVersion,
                id = id,
                name = name,
                description = desc,
                category = BodyStudioPresetCategory.AnimeArchetype,
                targetHeadRatio = targets.targetHeadRatio,
                targets = targets,
                main = main,
                fine = fine,
            });
        }
    }
}
