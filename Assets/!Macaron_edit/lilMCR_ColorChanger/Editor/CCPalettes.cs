using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR.ColorChanger
{
    public class CCPalette
    {
        public string name;
        public string category;
        public Color[] colors = new Color[4];
        public MacaronColorSet asset;

        public CCPalette(string name, string category, string a, string b, string c, string d)
        {
            this.name = name;
            this.category = category;
            colors = new[] { Hex(a), Hex(b), Hex(c), Hex(d) };
        }

        public CCPalette(string name, Color a, Color b, Color c, Color d)
        {
            this.name = name;
            colors = new[] { a, b, c, d };
        }

        static Color Hex(string s)
        {
            Color c;
            return ColorUtility.TryParseHtmlString(s, out c) ? c : Color.magenta;
        }
    }

    // A color the generators work from, already in OKLCh.
    public struct CCSeed
    {
        public Color color;
        public float l, c, h;

        // chromaFloor keeps a near-gray seed's hue meaningful for the hue-turning rules.
        public static CCSeed Of(Color srgb, float chromaFloor = 0f)
        {
            Vector3 lch = CCMath.SrgbToLch(srgb);
            return new CCSeed { color = srgb, l = lch.x, c = Mathf.Max(lch.y, chromaFloor), h = lch.z };
        }

        public static CCSeed Of(Color srgb, Vector3 lch)
        {
            return new CCSeed { color = srgb, l = lch.x, c = lch.y, h = lch.z };
        }
    }

    // How one channel of a derived color is chosen: a set value, or the seed's value shifted (lightness)
    // or scaled (chroma) and then held between low and high.
    public struct CCRule
    {
        public bool follow;
        public float value, low, high;

        public float Lightness(float seed) { return follow ? Mathf.Min(Mathf.Max(seed + value, low), high) : value; }
        public float Chroma(float seed) { return follow ? Mathf.Min(Mathf.Max(seed, low), high) * value : value; }
    }

    // One color of a scheme: either a seed as it is, or a lightness / chroma rule plus a hue turn from that seed.
    public struct CCTone
    {
        public int seed;
        public bool asIs;
        public CCRule light, chroma;
        public float turn;

        public Color From(CCSeed[] seeds)
        {
            CCSeed s = seeds[seed];
            if(asIs) return s.color;
            return CCPalettes.Lch(light.Lightness(s.l), chroma.Chroma(s.c), s.h + turn);
        }
    }

    public class CCScheme
    {
        public readonly string name;
        public readonly CCTone[] tones;

        public CCScheme(string name, params CCTone[] tones)
        {
            this.name = name;
            this.tones = tones;
        }

        public CCPalette Build(CCSeed[] seeds)
        {
            return new CCPalette(name, tones[0].From(seeds), tones[1].From(seeds), tones[2].From(seeds), tones[3].From(seeds));
        }
    }

    public static class CCPalettes
    {
        public static readonly string[] HairCategories = { "自然", "粉彩", "甜美", "冷調", "奇幻", "挑染", "白底柔色" };

        public static readonly CCPalette[] HairSets =
        {
            new CCPalette("可可棕", "自然", "#6A483A", "#3E2A22", "#C79A6B", "#6A483A"),
            new CCPalette("奶茶米", "自然", "#C9A98A", "#8C6A55", "#F7DCC0", "#C9A98A"),
            new CCPalette("黑檀", "自然", "#2A2830", "#4A3F5C", "#8A7FA8", "#2A2830"),
            new CCPalette("蜂蜜金", "自然", "#E7B75E", "#A9773F", "#FFF0C8", "#E7B75E"),
            new CCPalette("灰褐", "自然", "#8E8580", "#5C5552", "#D8CFC8", "#8E8580"),
            new CCPalette("草莓牛奶", "粉彩", "#FDBFD1", "#FFFFFF", "#E58FB0", "#FDBFD1"),
            new CCPalette("薰衣草", "粉彩", "#C6BAF7", "#F2EEFF", "#9C86D8", "#C6BAF7"),
            new CCPalette("薄荷", "粉彩", "#C8E3DF", "#F4FFFB", "#7CC8B4", "#C8E3DF"),
            new CCPalette("天空藍", "粉彩", "#BAD9F6", "#FFFFFF", "#86B4E6", "#BAD9F6"),
            new CCPalette("杏桃", "粉彩", "#F8CDAB", "#FFF2E6", "#EE9C7A", "#F8CDAB"),
            new CCPalette("櫻花", "甜美", "#F2A7BE", "#FFE4EC", "#C9577E", "#F2A7BE"),
            new CCPalette("莓果", "甜美", "#D45C86", "#F4B6C9", "#7A2B52", "#D45C86"),
            new CCPalette("棉花糖", "甜美", "#F4D3E6", "#CFE6FA", "#F9F3B8", "#F4D3E6"),
            new CCPalette("蜜桃", "甜美", "#F7A98B", "#FFE1D3", "#E46B6B", "#F7A98B"),
            new CCPalette("銀白", "冷調", "#E4E6EC", "#9AA4B8", "#4E5A78", "#E4E6EC"),
            new CCPalette("冰藍", "冷調", "#9FC6E8", "#2F4F83", "#E8F6FF", "#9FC6E8"),
            new CCPalette("墨黑紅", "冷調", "#26232B", "#BC2F41", "#6B1F2E", "#26232B"),
            new CCPalette("暗夜紫", "冷調", "#3B2F5C", "#8E6ED8", "#D8C9FF", "#3B2F5C"),
            new CCPalette("人魚", "奇幻", "#7FD6D2", "#B9A6F0", "#FAB0D8", "#7FD6D2"),
            new CCPalette("星空", "奇幻", "#2C3466", "#7E6FD6", "#F2D7FF", "#2C3466"),
            new CCPalette("極光", "奇幻", "#9CE6C3", "#88A8F0", "#E9ABEC", "#9CE6C3"),
            new CCPalette("獨角獸", "奇幻", "#F4E3F8", "#A8E0F4", "#FCB0D1", "#F4E3F8"),
            new CCPalette("黑底粉挑", "挑染", "#221F26", "#F28CB6", "#F28CB6", "#221F26"),
            new CCPalette("白底藍挑", "挑染", "#F1F1F4", "#6E9CF0", "#6E9CF0", "#F1F1F4"),
            new CCPalette("金底紅挑", "挑染", "#E8C57A", "#D9434E", "#D9434E", "#E8C57A"),
            new CCPalette("銀底紫挑", "挑染", "#D9DBE3", "#9A6FE0", "#9A6FE0", "#D9DBE3"),
            // White hair carrying a whisper of color: base, inner tint, a slightly deeper tint for streaks.
            new CCPalette("白奶霜", "白底柔色", "#F4F0E9", "#EADCCB", "#F2D0B4", "#F4F0E9"),
            new CCPalette("白粉霧", "白底柔色", "#F5EEF0", "#EDCFD8", "#E3A2B8", "#F5EEF0"),
            new CCPalette("白薄荷", "白底柔色", "#EFF5F2", "#CDEADD", "#93CDB8", "#EFF5F2"),
            new CCPalette("白冰藍", "白底柔色", "#EEF2F7", "#CCDDF1", "#98B8E3", "#EEF2F7"),
            new CCPalette("白薰衣", "白底柔色", "#F2F0F7", "#DCD2F0", "#AE9BDD", "#F2F0F7"),
            new CCPalette("白杏奶", "白底柔色", "#F7F1EA", "#F4D5BD", "#EBAE87", "#F7F1EA"),
            new CCPalette("白銀灰", "白底柔色", "#EDEEF1", "#D2D6DE", "#A2A9B8", "#EDEEF1"),
            new CCPalette("白水花", "白底柔色", "#EDF5F7", "#C2E5EC", "#73C1CD", "#EDF5F7"),
            new CCPalette("白檸檬", "白底柔色", "#F7F5E9", "#F1E7B0", "#E3C86C", "#F7F5E9"),
        };

        public static readonly string[] Categories = { "柔和同色系", "白底軟色", "流行趨勢", "日系穿搭", "粉彩", "甜美", "優雅", "冷調", "暗黑系", "大地色", "街頭", "霓虹", "和風", "季節" };

        public static readonly CCPalette[] BuiltIn =
        {
            new CCPalette("紫藤奶霜", "粉彩", "#B9A9E8", "#F4F1FA", "#F4B8C9", "#6E6390"),
            new CCPalette("薄荷蘇打", "粉彩", "#9FDCCB", "#F5FBF8", "#F7D08A", "#4E7D74"),
            new CCPalette("草莓奶霜", "粉彩", "#F3A9BE", "#FFF5F4", "#A8D8F0", "#8A4F63"),
            new CCPalette("天空棉花糖", "粉彩", "#A9C9F2", "#FDFCFF", "#F8C0D9", "#4F6A93"),
            new CCPalette("櫻桃果醬", "甜美", "#D2456A", "#FBE9EE", "#EBC764", "#582136"),
            new CCPalette("蜜桃汽水", "甜美", "#F7A68A", "#FFF3EA", "#7CC6C2", "#8A4A3C"),
            new CCPalette("莓果優格", "甜美", "#B36BB8", "#F7EDF6", "#F19FB8", "#442852"),
            new CCPalette("檸檬塔", "甜美", "#F2D56B", "#FFFAE6", "#E7869B", "#6C5A2E"),
            new CCPalette("午夜絲絨", "優雅", "#2D3A6B", "#E8E4DA", "#C7A460", "#14182B"),
            new CCPalette("酒紅禮服", "優雅", "#7A1F3A", "#F0E6E0", "#C9A46B", "#2A0E17"),
            new CCPalette("珍珠灰", "優雅", "#A7A9B4", "#F6F5F3", "#C59BB0", "#3C3E48"),
            new CCPalette("孔雀綠", "優雅", "#1F6B5A", "#EFEBDD", "#C6A360", "#0F2E27"),
            new CCPalette("冰河", "冷調", "#6FA8DC", "#EAF3FA", "#B4E1F0", "#22384F"),
            new CCPalette("鋼鐵", "冷調", "#5E6B7A", "#D9DEE3", "#4FC3F7", "#1E242B"),
            new CCPalette("深海", "冷調", "#1F4E79", "#CFE3F1", "#43C6AC", "#0B1C2C"),
            new CCPalette("月光", "冷調", "#8E9BC8", "#F1F2F8", "#D6D9F0", "#2E3350"),
            new CCPalette("黑薔薇", "暗黑系", "#1C1A22", "#3A3542", "#A50E3A", "#E8E2EA"),
            new CCPalette("紫水晶", "暗黑系", "#4B2C6F", "#D8CCE6", "#B03A6E", "#1A1024"),
            new CCPalette("血月", "暗黑系", "#5C0F1A", "#1A1416", "#C9C3C0", "#931125"),
            new CCPalette("墓園百合", "暗黑系", "#2B2B33", "#E9E6EE", "#7B6B9E", "#151418"),
            new CCPalette("森林", "大地色", "#4E7A4A", "#EDE6D3", "#BB8745", "#2C3A2A"),
            new CCPalette("燕麥拿鐵", "大地色", "#C9B79C", "#F5EFE6", "#8E9A6A", "#5B4636"),
            new CCPalette("素燒花盆", "大地色", "#A8553A", "#E6D7C1", "#7C9A7A", "#3E241A"),
            new CCPalette("苔蘚", "大地色", "#7A8450", "#E6E3D2", "#C2A36B", "#3B3F2A"),
            new CCPalette("霓虹萊姆", "街頭", "#2A2A2E", "#F2F2F2", "#C6F432", "#FF4FA0"),
            new CCPalette("消防紅", "街頭", "#D7263D", "#1B1B1E", "#F5F5F5", "#F4D35E"),
            new CCPalette("迷彩", "街頭", "#5B6B47", "#C2B79A", "#E86A33", "#2A2F23"),
            new CCPalette("靛藍丹寧", "街頭", "#34507A", "#D9D4C7", "#E39B48", "#1C2433"),
            new CCPalette("電光紫", "霓虹", "#6A3CF0", "#14121F", "#3BE0F2", "#F84997"),
            new CCPalette("數位青", "霓虹", "#01CADD", "#0E1A24", "#F2F5F7", "#F25CB6"),
            new CCPalette("熱粉", "霓虹", "#FF3D8B", "#1A1420", "#FDE56A", "#6B5CFF"),
            new CCPalette("螢光毒菇", "霓虹", "#7CFC3A", "#101410", "#2E2E36", "#B44BFF"),
            new CCPalette("櫻", "和風", "#F5BBCA", "#FBF5F2", "#8C6A86", "#5B3B4A"),
            new CCPalette("藍染", "和風", "#2D4570", "#EEE8DC", "#C04B3E", "#182238"),
            new CCPalette("抹茶", "和風", "#8AA35A", "#F2EEDF", "#C46A6A", "#3F4A2B"),
            new CCPalette("紅葉", "和風", "#C44C2F", "#F3E7D3", "#E3A33B", "#4A1F17"),
            new CCPalette("夏日海灘", "季節", "#3FB4D8", "#FFF8E8", "#FFB026", "#1D5E78"),
            new CCPalette("秋日楓糖", "季節", "#B5652B", "#F4E6D0", "#7E302E", "#3E2614"),
            new CCPalette("冬青", "季節", "#AA0F2A", "#F6F2EE", "#2F6B3F", "#1F1C1D"),
            new CCPalette("春日花園", "季節", "#E7A0C0", "#F8F7EC", "#9BC47A", "#6A4B7A"),
            new CCPalette("櫻花粉", "柔和同色系", "#E0AEB8", "#FAEAED", "#FFC3B8", "#815D6B"),
            new CCPalette("蜜桃", "柔和同色系", "#E1B1A1", "#FAEBE6", "#F3CCA4", "#845E59"),
            new CCPalette("杏桃", "柔和同色系", "#DBB697", "#F8ECE3", "#E6D3A1", "#81614F"),
            new CCPalette("奶茶", "柔和同色系", "#D7B894", "#F7EDE2", "#E0D5A1", "#80624C"),
            new CCPalette("檸檬奶霜", "柔和同色系", "#C4C097", "#F1EFE2", "#C7DEAD", "#756847"),
            new CCPalette("抹茶拿鐵", "柔和同色系", "#B5C59B", "#ECF1E4", "#B2E2BF", "#696C4B"),
            new CCPalette("薄荷", "柔和同色系", "#9ACBB4", "#E4F3EB", "#9EE3E1", "#52725B"),
            new CCPalette("湖水", "柔和同色系", "#90CACD", "#E1F2F3", "#A5DEF8", "#45736E"),
            new CCPalette("天空", "柔和同色系", "#96C6DD", "#E3F1F8", "#BBD6FE", "#46707D"),
            new CCPalette("霧藍", "柔和同色系", "#A4C0E4", "#E7EFFB", "#CDCFFF", "#4B6E86"),
            new CCPalette("薰衣草", "柔和同色系", "#BCB8E2", "#EEEDFA", "#E8C7F2", "#626686"),
            new CCPalette("藕紫", "柔和同色系", "#CDB3D9", "#F3EBF7", "#F6C3E0", "#6F6282"),
            new CCPalette("玫瑰", "柔和同色系", "#DDAEC3", "#F9EAF0", "#FFC3C3", "#7D5E73"),
            new CCPalette("暖灰", "柔和同色系", "#C7BBB2", "#F1EEEB", "#DCD4BE", "#716661"),
            new CCPalette("冷灰", "柔和同色系", "#B5BFC9", "#ECEFF2", "#CFD3E8", "#616A71"),
            new CCPalette("雲白", "流行趨勢", "#F0EEE9", "#D5D5D7", "#AEB8A0", "#4A4A4F"),
            new CCPalette("冰藍", "流行趨勢", "#9CCFF0", "#D7EFFF", "#FF5C34", "#2B4A66"),
            new CCPalette("梅子黑", "流行趨勢", "#351E28", "#E8DDE0", "#E9F056", "#7A4A5E"),
            new CCPalette("柿子橘", "流行趨勢", "#FF5C34", "#FFF1E8", "#351E28", "#FFC0AD"),
            new CCPalette("芥末綠", "流行趨勢", "#E9F056", "#2E2E33", "#AEB8A0", "#F5F5EF"),
            new CCPalette("玉石", "流行趨勢", "#AEB8A0", "#F2F1EA", "#D7EFFF", "#4E5A45"),
            new CCPalette("大地", "流行趨勢", "#C46A4A", "#EFE6DA", "#CC9A3A", "#8E8A84"),
            new CCPalette("鼠尾草", "流行趨勢", "#B5C1A3", "#F4F2EA", "#C46A4A", "#5E6B55"),
            new CCPalette("人魚", "流行趨勢", "#7FD6D1", "#E9F5F4", "#F2A7C3", "#4A6FA5"),
            new CCPalette("黑金", "流行趨勢", "#1C1A1E", "#3A363D", "#C1A35D", "#EDE6D6"),
            new CCPalette("日曬粉彩", "流行趨勢", "#EACAC3", "#FFF6EE", "#A8CFE0", "#C99A7E"),
            new CCPalette("偶像", "日系穿搭", "#F59BBF", "#FDF3F7", "#7EC8F0", "#493B60"),
            new CCPalette("地雷系", "日系穿搭", "#1B1A1F", "#FCC0D5", "#E04A7A", "#F5EFF2"),
            new CCPalette("量產型", "日系穿搭", "#FBC1DA", "#FFF7FA", "#C5B8DB", "#8C6A80"),
            new CCPalette("學院", "日系穿搭", "#2B3A5C", "#F2EEE3", "#B03A3A", "#C7A460"),
            new CCPalette("水手服", "日系穿搭", "#25406E", "#F7F7F5", "#D33A3A", "#8FB8DE"),
            new CCPalette("糖果", "甜美", "#FF8FB1", "#FFF4C2", "#8FE3D0", "#A98BFF"),
            new CCPalette("薄荷巧克力", "甜美", "#9FE0CF", "#F3FBF8", "#5B382F", "#3A2620"),
            new CCPalette("葡萄汽水", "甜美", "#8B6FD6", "#EFEAFB", "#9EE6C4", "#3A2E5C"),
            new CCPalette("蜂蜜檸檬", "甜美", "#F8C640", "#FFF8E1", "#E8834A", "#6B4A1E"),
            new CCPalette("灰粉", "優雅", "#C9A9B0", "#F2ECEE", "#7E8C9A", "#4A3F45"),
            new CCPalette("迷霧藍灰", "冷調", "#8FA3B8", "#E9EEF3", "#D8B4A0", "#36414D"),
            new CCPalette("復古七〇", "大地色", "#D9822B", "#F6E3C0", "#6B8E4E", "#7A3B2A"),
            new CCPalette("桔梗", "和風", "#6C5BA8", "#F1EEF7", "#E5C14C", "#2F254A"),
            new CCPalette("珊瑚", "季節", "#F28B7D", "#FFF2EE", "#49B8A8", "#5A2E2A"),
            new CCPalette("深夜書房", "暗黑系", "#262147", "#CFCAD6", "#B8925A", "#0E1020"),
            new CCPalette("珠光鐳射", "霓虹", "#B49CFF", "#E9F7FF", "#7BF0ED", "#2A2636"),
            // Trend colors of 2026-2027 (Color of the Year picks, S/S 27 and A/W 27/28 forecasts, summer 2026 runways),
            // each worked into a four-role outfit palette of our own.
            new CCPalette("水花青", "流行趨勢", "#5EC7BC", "#F2FAF8", "#FFAE96", "#1D5654"),
            new CCPalette("心動粉", "流行趨勢", "#F9C9CA", "#FFF7F5", "#86C2B8", "#77434E"),
            new CCPalette("明亮藍", "流行趨勢", "#3553D8", "#F1F3FA", "#FF8C45", "#111937"),
            new CCPalette("活力橘", "流行趨勢", "#F26E2B", "#FFF4EA", "#3159CF", "#3A1E13"),
            new CCPalette("波普粉", "流行趨勢", "#EE7DB0", "#FFF1F7", "#9CCF6A", "#47213E"),
            new CCPalette("草原綠", "流行趨勢", "#7CA563", "#F4F2E5", "#E6B04B", "#2E3B26"),
            new CCPalette("陶土", "流行趨勢", "#B8836F", "#F2E8DE", "#7C9884", "#4A2F28"),
            new CCPalette("赤褐", "流行趨勢", "#8C3A29", "#EFE3D3", "#D6A63E", "#2A1611"),
            new CCPalette("寧靜丁香", "流行趨勢", "#B8A4D7", "#F6F3FA", "#E6C467", "#4A3E62"),
            new CCPalette("玉米黃", "流行趨勢", "#E6BF56", "#FFF9E7", "#5B7CCD", "#493918"),
            new CCPalette("深林綠", "流行趨勢", "#1E4936", "#E8EDE3", "#C77F48", "#0D1E16"),
            new CCPalette("果凍薄荷", "流行趨勢", "#A3E2C9", "#F6FCF9", "#F6A6BF", "#3C6C5F"),
            new CCPalette("柑橘派對", "流行趨勢", "#F6A13A", "#FFFBE9", "#B4D649", "#39481D"),
            new CCPalette("煙燻玉", "流行趨勢", "#4E7C70", "#E7EEEA", "#DDA27C", "#1D2F2B"),
            // White leads; a soft color pairs with it, a second soft color pops, a muted deeper shade draws the details.
            new CCPalette("白霧粉", "白底軟色", "#F8F5F3", "#E7C8CC", "#D3E4EE", "#8A6470"),
            new CCPalette("白薄荷", "白底軟色", "#F5F9F6", "#CCE0D4", "#F4D9C6", "#4F7A6A"),
            new CCPalette("白冰藍", "白底軟色", "#F3F7FB", "#C4D8EE", "#F1D3DE", "#4D6684"),
            new CCPalette("白薰衣", "白底軟色", "#F7F5FA", "#D5CBEB", "#F2D8E0", "#625A86"),
            new CCPalette("白杏奶", "白底軟色", "#FBF7F1", "#F2D1B4", "#CFE0D0", "#8A6450"),
            new CCPalette("白鼠尾草", "白底軟色", "#F6F7F2", "#CAD5BE", "#E8D4C8", "#5B6750"),
            new CCPalette("白檸檬", "白底軟色", "#FBFAF2", "#F1E6A8", "#C9DCEB", "#7A6E3A"),
            new CCPalette("白丁香", "白底軟色", "#F8F6F9", "#E0CDE6", "#CCE4E0", "#6E5A78"),
            new CCPalette("白珊瑚", "白底軟色", "#FCF7F5", "#F4C1B7", "#BFDDE0", "#8E5548"),
            new CCPalette("白灰藍", "白底軟色", "#F5F6F8", "#BFC9D6", "#E6D3C9", "#4C5868"),
            new CCPalette("白燕麥", "白底軟色", "#FAF8F3", "#E2D5C2", "#C8D3DC", "#6E5E4C"),
            new CCPalette("白蜜桃", "白底軟色", "#FDF8F4", "#FBD0BE", "#F3E4AE", "#8F5F52"),
            new CCPalette("白莓霜", "白底軟色", "#FAF6F7", "#E7C0D2", "#D8D2EE", "#7E4A62"),
            new CCPalette("白抹茶", "白底軟色", "#F8F8F0", "#D7DCA6", "#F0CFC9", "#5F6A33"),
            new CCPalette("白奶咖", "白底軟色", "#FAF7F2", "#D9C6B4", "#EED7DC", "#5A463A"),
            new CCPalette("白水花", "白底軟色", "#F4FAFA", "#BFE5E4", "#F3D0C6", "#36706B"),
        };

        public static readonly string[] HairPresetNames = { "黑", "深棕", "栗色", "金棕", "金", "白金", "銀", "灰", "粉", "紫", "藍", "水藍", "綠", "紅", "橘", "酒紅" };
        public static readonly string[] HairPresetHex =
        {
            "#1E1B22", "#3B2A24", "#6A3E2A", "#A0703F", "#E3C27A", "#EDE6D6", "#C9CCD6", "#8A8C96",
            "#F2A7C3", "#9B7FD2", "#5E86D6", "#8FD3E8", "#6FB58A", "#C0393B", "#E88A4A", "#6B1F33",
        };

        public static Color HairPreset(int i)
        {
            Color c;
            ColorUtility.TryParseHtmlString(HairPresetHex[i], out c);
            return c;
        }

        public static Color Lch(float l, float c, float h) { return CCMath.LchToSrgb(Mathf.Clamp01(l), Mathf.Max(0f, c), Mathf.Repeat(h, 360f)); }

        // ---------------------------------------------------------------- scheme rules

        // A gray main color has no usable hue; this much chroma keeps the hue-turning schemes stable.
        const float HueHoldChroma = 0.02f;
        // Pops and contrast colors never fall below this chroma, so a muted main still gets a visible accent.
        const float AccentChroma = 0.08f;
        const float Open = float.PositiveInfinity;

        static CCRule Set(float v) { return new CCRule { value = v }; }
        static CCRule Shift(float by = 0f, float low = -Open, float high = Open) { return new CCRule { follow = true, value = by, low = low, high = high }; }
        static CCRule Scale(float by = 1f, float low = -Open, float high = Open) { return new CCRule { follow = true, value = by, low = low, high = high }; }
        static CCTone AsIs(int seed) { return new CCTone { seed = seed, asIs = true }; }
        static CCTone Tone(int seed, CCRule light, CCRule chroma, float turn = 0f) { return new CCTone { seed = seed, light = light, chroma = chroma, turn = turn }; }

        const int Main = 0;
        static readonly CCScheme[] MainSchemes =
        {
            new CCScheme("類似色", AsIs(Main), Tone(Main, Set(0.95f), Set(0.02f)), Tone(Main, Shift(), Scale(1f, AccentChroma), 32f), Tone(Main, Set(0.3f), Scale(0.6f), -16f)),
            new CCScheme("互補色", AsIs(Main), Tone(Main, Set(0.95f), Set(0.015f)), Tone(Main, Shift(0f, 0.55f), Scale(1f, AccentChroma), 180f), Tone(Main, Set(0.28f), Scale(0.5f))),
            new CCScheme("分裂互補", AsIs(Main), Tone(Main, Set(0.94f), Set(0.02f)), Tone(Main, Set(0.7f), Scale(1f, AccentChroma), 150f), Tone(Main, Set(0.4f), Scale(0.8f, AccentChroma), 210f)),
            new CCScheme("三角配色", AsIs(Main), Tone(Main, Set(0.95f), Set(0.02f)), Tone(Main, Set(0.72f), Scale(1f, AccentChroma), 120f), Tone(Main, Set(0.5f), Scale(0.8f, AccentChroma), 240f)),
            new CCScheme("單色漸層", AsIs(Main), Tone(Main, Shift(0.25f), Scale(0.35f)), Tone(Main, Shift(-0.15f), Scale(1f)), Tone(Main, Shift(-0.35f), Scale(0.7f))),
            new CCScheme("粉彩", Tone(Main, Set(0.86f), Scale(1f, high: 0.07f)), Tone(Main, Set(0.97f), Set(0.012f)), Tone(Main, Set(0.85f), Set(0.08f), 60f), Tone(Main, Set(0.45f), Scale(1f, high: 0.08f))),
            new CCScheme("暗色調", Tone(Main, Set(0.35f), Scale(1f, high: 0.1f)), Tone(Main, Set(0.18f), Set(0.015f)), Tone(Main, Set(0.68f), Scale(1f, AccentChroma), 180f), Tone(Main, Set(0.9f), Set(0.015f))),
            new CCScheme("黑白點綴", Tone(Main, Set(0.2f), Set(0.01f)), Tone(Main, Set(0.96f), Set(0.005f)), AsIs(Main), Tone(Main, Set(0.55f), Set(0.01f))),
        };

        const int Hair = 0, Eye = 1;
        static readonly CCScheme[] AvatarSchemes =
        {
            new CCScheme("髮色主調", AsIs(Hair), Tone(Hair, Set(0.95f), Set(0.02f)), AsIs(Eye), Tone(Hair, Set(0.28f), Scale(0.6f))),
            new CCScheme("瞳色主調", AsIs(Eye), Tone(Eye, Set(0.95f), Set(0.02f)), AsIs(Hair), Tone(Eye, Set(0.28f), Scale(0.6f))),
            new CCScheme("深色底點綴", Tone(Hair, Set(0.24f), Set(0.02f)), Tone(Hair, Set(0.95f), Set(0.01f)), AsIs(Hair), AsIs(Eye)),
            new CCScheme("柔和", Tone(Hair, Set(0.86f), Scale(1f, high: 0.06f)), Tone(Hair, Set(0.97f), Set(0.01f)), Tone(Eye, Set(0.84f), Scale(1f, high: 0.08f)), Tone(Hair, Set(0.5f), Scale(1f, high: 0.08f))),
            new CCScheme("瞳色對比", AsIs(Eye), Tone(Eye, Set(0.94f), Set(0.015f)), Tone(Eye, Set(0.7f), Scale(1f, AccentChroma), 180f), Tone(Eye, Set(0.3f), Set(0.03f))),
            new CCScheme("白底", Tone(Eye, Set(0.95f), Set(0.015f)), AsIs(Eye), AsIs(Hair), Tone(Hair, Set(0.3f), Set(0.03f))),
        };

        // Seeds: the outfit's base, pair, pop and detail (the base held at a little chroma).
        static readonly CCTone[] HairFromOutfitTones =
        {
            AsIs(0), AsIs(1), AsIs(2), AsIs(3),
            Tone(0, Set(0.86f), Scale(1f, high: 0.07f)),
            Tone(0, Set(0.68f), Scale(1f, 0.06f, 0.12f)),
            Tone(0, Set(0.36f), Scale(1f, high: 0.08f)),
            Tone(2, Set(0.84f), Scale(1f, 0.03f, 0.08f)),
            Tone(2, Set(0.62f), Scale(1f, 0.05f, 0.12f)),
            Tone(3, Set(0.82f), Scale(1f, 0.03f, 0.07f)),
            Tone(0, Set(0.78f), Scale(1f, high: 0.06f), 30f),
            Tone(0, Set(0.88f), Set(0.015f)),
            Tone(0, Set(0.22f), Set(0.02f)),
        };

        static readonly CCTone[] HairAccentsFromOutfitTones =
        {
            AsIs(2), AsIs(3), AsIs(1),
            Tone(0, Set(0.78f), Scale(1f, 0.06f, 0.12f), 180f),
            Tone(0, Set(0.8f), Scale(1f, 0.05f, 0.1f), 45f),
            Tone(0, Set(0.8f), Scale(1f, 0.05f, 0.1f), -45f),
        };

        static readonly CCTone[] AccentsFromHairTones =
        {
            Tone(0, Shift(0.15f, high: 0.95f), Scale(0.8f)),
            Tone(0, Shift(-0.25f, 0.2f), Scale(0.9f)),
            Tone(0, Set(0.8f), Scale(1f, 0.05f, 0.12f), 35f),
            Tone(0, Set(0.8f), Scale(1f, 0.05f, 0.12f), -35f),
            Tone(0, Set(0.82f), Scale(1f, 0.05f, 0.09f), 180f),
            Tone(0, Set(0.72f), Scale(1f, 0.05f, 0.12f), 150f),
            Tone(0, Set(0.72f), Scale(1f, 0.05f, 0.12f), 210f),
            Tone(0, Set(0.94f), Set(0.02f)),
        };

        static List<CCPalette> Build(CCScheme[] schemes, CCSeed[] seeds)
        {
            return schemes.Select(s => s.Build(seeds)).ToList();
        }

        static List<Color> Build(CCTone[] tones, CCSeed[] seeds)
        {
            return Distinct(tones.Select(t => t.From(seeds)).ToList());
        }

        public static List<CCPalette> FromMain(Color main)
        {
            return Build(MainSchemes, new[] { CCSeed.Of(main, HueHoldChroma) });
        }

        public static List<CCPalette> FromAvatar(Color hair, Color eye)
        {
            return Build(AvatarSchemes, new[] { CCSeed.Of(hair), CCSeed.Of(eye) });
        }

        public static List<Color> HairFromOutfit(Color[] o)
        {
            return Build(HairFromOutfitTones, new[] { CCSeed.Of(o[0], 0.03f), CCSeed.Of(o[1]), CCSeed.Of(o[2]), CCSeed.Of(o[3]) });
        }

        public static List<Color> HairAccentsFromOutfit(Color[] o)
        {
            return Build(HairAccentsFromOutfitTones, new[] { CCSeed.Of(o[0]), CCSeed.Of(o[1]), CCSeed.Of(o[2]), CCSeed.Of(o[3]) });
        }

        public static List<Color> AccentsFromHair(Color hair)
        {
            return Build(AccentsFromHairTones, new[] { CCSeed.Of(hair) });
        }

        public static CCPalette Random(System.Random rng)
        {
            float hue = (float)rng.NextDouble() * 360f;
            float l = 0.45f + (float)rng.NextDouble() * 0.4f;
            float c = 0.05f + (float)rng.NextDouble() * 0.1f;
            Color main = Lch(l, c, hue);
            List<CCPalette> sets = FromMain(main);
            CCPalette p = sets[rng.Next(sets.Count)];
            return new CCPalette("隨機", p.colors[0], p.colors[1], p.colors[2], p.colors[3]);
        }

        static List<Color> Distinct(List<Color> list)
        {
            var r = new List<Color>();
            foreach(var c in list)
                if(r.All(x => (CCMath.SrgbToLab(x) - CCMath.SrgbToLab(c)).magnitude > 0.03f)) r.Add(c);
            return r;
        }

        // Picks a photo's colors as density peaks, weighting pixels by visual salience: closer to the
        // image center and more colorful pixels count more, so the subject wins over a plain background.
        public static List<CCCluster> PhotoColors(Texture2D photo)
        {
            int w = Mathf.Min(192, photo.width), h = Mathf.Max(1, Mathf.RoundToInt(w * photo.height / (float)photo.width));
            Color[] px = CCGpu.ReadColors(photo, w, h);
            var samples = new List<Vector3>();
            var area = new List<float>();
            var salience = new List<float>();
            for(int y = 0; y < h; y++)
                for(int x = 0; x < w; x++)
                {
                    Color c = px[y * w + x];
                    if(c.a < 0.05f) continue;
                    Vector3 lab = CCMath.SrgbToLab(c);
                    float dx = (x + 0.5f) / w - 0.5f, dy = (y + 0.5f) / h - 0.5f;
                    float center = Mathf.Exp(-(dx * dx + dy * dy) / (2f * 0.3f * 0.3f));
                    float chroma = Mathf.Clamp01(CCMath.ToLch(lab).y / 0.12f);
                    samples.Add(lab);
                    area.Add(c.a);
                    salience.Add(c.a * (0.35f + 0.65f * center) * (1f + 2f * chroma));
                }
            if(samples.Count == 0) return new List<CCCluster>();
            CCSpace space;
            List<CCCluster> cl = CCPeaks.Find(samples, salience, new CCPeaks.Options { maxPeaks = 8, bandwidth = 0.05f, minShare = 0.01f }, out space);
            if(cl.Count == 0) return cl;
            var emb = cl.Select(c => space.Embed(c.lab)).ToArray();
            var share = new float[cl.Count];
            float total = 0f;
            for(int i = 0; i < samples.Count; i++)
            {
                Vector3 e = space.Embed(samples[i]);
                int owner = 0; float ownerDist = float.MaxValue;
                for(int c = 0; c < cl.Count; c++)
                {
                    float dist = (e - emb[c]).sqrMagnitude;
                    if(dist < ownerDist) { ownerDist = dist; owner = c; }
                }
                share[owner] += area[i];
                total += area[i];
            }
            var result = new List<CCCluster>();
            for(int c = 0; c < cl.Count; c++) result.Add(new CCCluster { lab = cl[c].lab, weight = share[c] / Mathf.Max(total, 1e-6f) });
            result.Sort((x, y) => y.weight.CompareTo(x.weight));
            return result;
        }

        // How much a photo color's share of the picture counts toward being the focal color: small shares still
        // count a little, and the curve flattens so a large dull area cannot outweigh a vivid one.
        const float PresenceFloor = 0.02f, PresenceCurve = 0.35f;
        // Below this chroma a color reads as neutral and has no hue worth contrasting against.
        const float ChromaticMin = 0.04f;

        static float Presence(float share) { return Mathf.Pow(share + PresenceFloor, PresenceCurve); }

        // The focal palette around the photo's focal color: the color itself, a near-white of its hue, and a deep shade of it.
        static readonly CCTone[] FocalTones =
        {
            AsIs(0),
            Tone(0, Set(0.94f), Set(0.015f)),
            Tone(0, Shift(0f, high: 0.32f), Scale(1f, high: 0.05f)),
        };

        public static List<CCPalette> FromPhoto(List<CCCluster> cl)
        {
            var list = new List<CCPalette>();
            if(cl == null || cl.Count == 0) return list;
            Func<Vector3, Color> C = lab => CCMath.LabToSrgb(lab);
            Func<CCCluster, Vector3> lch = c => CCMath.ToLch(c.lab);
            var byArea = cl.OrderByDescending(c => c.weight).ToList();
            var byL = cl.OrderBy(c => c.lab.x).ToList();
            float medianL = byL[byL.Count / 2].lab.x;
            Func<List<CCCluster>, int, Vector3> at = (src, i) => src[Mathf.Min(i, src.Count - 1)].lab;

            list.Add(new CCPalette("整體印象", C(at(byArea, 0)), C(at(byArea, 1)), C(at(byArea, 2)), C(at(byArea, 3))));

            var lights = byArea.Where(c => c.lab.x >= medianL).ToList();
            var darks = byArea.Where(c => c.lab.x < medianL).ToList();
            if(lights.Count == 0) lights = byArea;
            if(darks.Count == 0) darks = byArea;
            CCCluster lightest = byL[byL.Count - 1], darkest = byL[0];
            CCCluster vivid = cl.OrderByDescending(c => lch(c).y).First();
            list.Add(new CCPalette("亮部取色", C(lights[0].lab), C(lightest.lab), C(vivid.lab), C(darkest.lab)));

            CCCluster darkPair = darks.Count > 1 ? darks[1] : darkest;
            CCCluster brightVivid = lights.OrderByDescending(c => lch(c).y).First();
            list.Add(new CCPalette("暗部取色", C(darks[0].lab), C(darkPair.lab), C(brightVivid.lab), C(lightest.lab)));

            // Focal color: colorful and present, with chroma counting more than raw area.
            CCCluster focal = cl.OrderByDescending(c => lch(c).y * Presence(c.weight)).First();
            CCCluster far = cl.Where(c => c.lab != focal.lab && lch(c).y > ChromaticMin)
                              .OrderByDescending(c => Mathf.Abs(CCMath.HueDelta(lch(focal).z, lch(c).z))).FirstOrDefault();
            var focalSeed = new[] { CCSeed.Of(C(focal.lab), lch(focal)) };
            list.Add(new CCPalette("焦點色", FocalTones[0].From(focalSeed), FocalTones[1].From(focalSeed),
                far.weight > 0f ? C(far.lab) : C(lightest.lab), FocalTones[2].From(focalSeed)));

            Func<float, Vector3> q = t => byL[Mathf.Clamp(Mathf.RoundToInt(t * (byL.Count - 1)), 0, byL.Count - 1)].lab;
            list.Add(new CCPalette("明度階梯", C(q(0.66f)), C(q(1f)), C(q(0.33f)), C(q(0f))));
            return list;
        }

        public static List<CCPalette> ShuffleFromPhoto(List<CCCluster> cl, System.Random rng, int count)
        {
            var list = new List<CCPalette>();
            if(cl == null || cl.Count == 0) return list;
            for(int n = 0; n < count; n++)
            {
                // Draw without replacement; the chance of each color falls with its area rank.
                var pool = cl.OrderByDescending(c => c.weight).ToList();
                var rank = pool.Select((c, idx) => 1f / (idx + 1.5f)).ToList();
                var picked = new List<CCCluster>();
                while(picked.Count < 4 && pool.Count > 0)
                {
                    float ticket = (float)rng.NextDouble() * rank.Sum();
                    int i = 0;
                    while(i < pool.Count - 1 && (ticket -= rank[i]) > 0f) i++;
                    picked.Add(pool[i]);
                    pool.RemoveAt(i);
                    rank.RemoveAt(i);
                }
                while(picked.Count < 4) picked.Add(picked[picked.Count - 1]);
                picked = picked.OrderByDescending(c => c.weight).ToList();
                if(rng.Next(2) == 0)
                {
                    int v = 0;
                    for(int k = 1; k < 4; k++) if(CCMath.ToLch(picked[k].lab).y > CCMath.ToLch(picked[v].lab).y) v = k;
                    if(v != 2) { var t = picked[2]; picked[2] = picked[v]; picked[v] = t; }
                }
                list.Add(new CCPalette(CCText.F("隨機 {0}", n + 1), CCMath.LabToSrgb(picked[0].lab), CCMath.LabToSrgb(picked[1].lab), CCMath.LabToSrgb(picked[2].lab), CCMath.LabToSrgb(picked[3].lab)));
            }
            return list;
        }

        public static string LastPhotoDir
        {
            get
            {
                string d = EditorPrefs.GetString("lilMCR.ColorChanger.ImageFolder", "");
                return !string.IsNullOrEmpty(d) && Directory.Exists(d) ? d : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            }
            set { EditorPrefs.SetString("lilMCR.ColorChanger.ImageFolder", value ?? ""); }
        }

        // Outfit prefabs often have an Animator of their own, so the nearest one is not always the avatar.
        static GameObject AvatarOf(GameObject inside)
        {
            Transform avatar = null, animated = null;
            for(Transform t = inside.transform; t != null; t = t.parent)
            {
                if(CCMaterials.IsAvatarRoot(t.gameObject)) avatar = t;
                if(t.GetComponent<Animator>() != null) animated = t;
            }
            return avatar != null ? avatar.gameObject : animated != null ? animated.gameObject : inside;
        }

        public static bool ReadAvatarColors(GameObject inside, out Color hair, out Color eye, out bool hasHair, out bool hasEye)
        {
            hair = Color.gray; eye = Color.gray; hasHair = false; hasEye = false;
            if(inside == null) return false;
            GameObject avatar = AvatarOf(inside);
            using(var s = new CCSession())
            {
                s.Analyze(avatar, MacaronColorChanger.FindFor(avatar), false);
                var hj = s.hairJobs.Where(j => j.category == CCCategory.Hair).OrderByDescending(j => j.meshArea).FirstOrDefault();
                if(hj != null) { hair = CCMath.LabToSrgb(hj.reference); hasHair = true; }
                var ej = s.eyeJobs.FirstOrDefault(j => j.iris != null);
                if(ej != null) { eye = CCMath.LabToSrgb(ej.reference); hasEye = true; }
            }
            return hasHair || hasEye;
        }

        public static string SetFolder { get { return CCOutput.PaletteRoot; } }

        public static List<CCPalette> Saved()
        {
            var list = new List<CCPalette>();
            foreach(string guid in AssetDatabase.FindAssets("t:" + typeof(MacaronColorSet).Name))
            {
                var a = AssetDatabase.LoadAssetAtPath<MacaronColorSet>(AssetDatabase.GUIDToAssetPath(guid));
                if(a == null) continue;
                string n = string.IsNullOrWhiteSpace(a.displayName) ? a.name : a.displayName;
                list.Add(new CCPalette(n, a.baseColor, a.pair, a.pop, a.detail) { asset = a });
            }
            return list.OrderBy(p => p.name).ToList();
        }

        public static MacaronColorSet Save(string name, CCOutfitSettings o)
        {
            CCOutput.EnsureFolder(SetFolder);
            string file = CCSession.SafeFileName(string.IsNullOrWhiteSpace(name) ? "Palette" : name.Trim());
            string path = SetFolder + "/" + file + ".asset";
            MacaronColorSet existing = Find(name);
            // Another favorite can use the same file name ("Pink" and "pink"): never replace it unasked.
            if(existing == null) path = AssetDatabase.GenerateUniqueAssetPath(path);
            MacaronColorSet a = existing != null ? existing : ScriptableObject.CreateInstance<MacaronColorSet>();
            a.displayName = string.IsNullOrWhiteSpace(name) ? file : name.Trim();
            a.baseColor = o.baseColor; a.pair = o.pair; a.pop = o.pop; a.detail = o.detail;
            if(existing == null) AssetDatabase.CreateAsset(a, path);
            EditorUtility.SetDirty(a);
            AssetDatabase.SaveAssets();
            return a;
        }

        public static bool Exists(string name)
        {
            return Find(name) != null;
        }

        static MacaronColorSet Find(string name)
        {
            string n = string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
            foreach(CCPalette p in Saved()) if(p.asset != null && p.name == n) return p.asset;
            return null;
        }

        public static void Delete(CCPalette p)
        {
            if(p == null || p.asset == null) return;
            AssetDatabase.MoveAssetToTrash(AssetDatabase.GetAssetPath(p.asset));
        }

        public static Texture2D LoadPhoto(string path)
        {
            if(string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            if(!t.LoadImage(File.ReadAllBytes(path))) { UnityEngine.Object.DestroyImmediate(t); return null; }
            return t;
        }
    }
}
