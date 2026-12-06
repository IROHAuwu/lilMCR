namespace liltoon_MCR.NeckSeam
{
    internal static class NeckText
    {
        public const string Version = "1.1.1";

        public static string Pick(string zh, string en, string ja, string ko)
        {
            switch (ML.Current)
            {
                case ML.Language.ChineseTraditional: return zh;
                case ML.Language.Japanese: return ja;
                case ML.Language.Korean: return ko;
                default: return en;
            }
        }

        public static string Title => Pick("頸部銜接", "Neck Seam", "首のつなぎ目", "목 경계 보정");
    }
}
