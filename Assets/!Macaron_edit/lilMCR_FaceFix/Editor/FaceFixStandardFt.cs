using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.FaceFix
{
    [Flags]
    internal enum FtStandardMask
    {
        None = 0,
        UnifiedExpressions = 1 << 0,
        ARKit = 1 << 1,
        SRanipal = 1 << 2,
        MetaMovement = 1 << 3,
    }

    internal enum FtStandardRole
    {
        None = 0,
        MarkerOrBase = 1,
        EyeClosureTarget = 2,
        NonClosureUpperOrTongueFt = 3,
        JawOpenFt = 4,
        MouthClosureCorrectiveFt = 5,
        MouthAdditiveFt = 6,
        CorrectiveOrComboFt = 7,
    }

    internal enum VrcMmdRole
    {
        None = 0,
        VrcBlink = 1,
        VrcEyeLookNonClosure = 2,
        VrcViseme = 3,
        MmdEyeClosure = 4,
        MmdLipVowel = 5,
        MmdExpressionOrEffect = 6,
    }

    /// <summary>
    /// Standard Face Tracking BlendShape taxonomy covering VRCFaceTracking Unified Expressions (102),
    /// Apple ARKit 52 / PerfectSync, HTC Vive SRanipal, and Meta Movement / Quest Pro.
    /// Zero dependency on external presets or third-party assemblies.
    /// </summary>
    internal static class FaceFixStandardFt
    {
        static readonly string[] ExplicitPrefixes =
        {
            "ft_", "ft.", "vrcft_", "vrcft.", "arkit_", "arkit.", "ue_", "ue.",
            "sr_", "sranipal_", "meta_", "fb_", "nativeft_", "fermata_"
        };

        static readonly HashSet<string> MarkerOrBaseKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "ft", "ftbase", "vrcftbase", "mouthtrackingbase", "mouthtrackingbase*",
            "facetrackingbase", "eyetrackingbase", "unifiedexpressions"
        };

        static readonly HashSet<string> EyeClosureKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            // Unified Expressions & Native FT
            "eyeclosed", "eyeclosedleft", "eyeclosedright", "eyeclosedl", "eyeclosedr",
            "eyeclosedjoyful", "eyeclosedjoyfulleft", "eyeclosedjoyfulright",
            "eyeclosedjoyfull", "eyeclosedjoyfulr",
            "eyelidclosed", "eyelidclosedleft", "eyelidclosedright", "eyelidclosedl", "eyelidclosedr",
            // ARKit 52
            "eyeblinkleft", "eyeblinkright", "eyeblinkl", "eyeblinkr",
            // SRanipal
            "eyeleftblink", "eyerightblink",
            // Meta Movement
            "eyesclosedl", "eyesclosedr", "eyesclosedleft", "eyesclosedright"
        };

        static readonly HashSet<string> LeftClosureKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "eyeclosedleft", "eyeclosedl", "eyeclosedjoyfulleft", "eyeclosedjoyfull",
            "eyelidclosedleft", "eyelidclosedl", "eyeblinkleft", "eyeblinkl",
            "eyeleftblink", "eyesclosedl", "eyesclosedleft"
        };

        static readonly HashSet<string> RightClosureKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "eyeclosedright", "eyeclosedr", "eyeclosedjoyfulright", "eyeclosedjoyfulr",
            "eyelidclosedright", "eyelidclosedr", "eyeblinkright", "eyeblinkr",
            "eyerightblink", "eyesclosedr", "eyesclosedright"
        };

        static readonly HashSet<string> JawOpenKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "jawopen", "jawdrop"
        };

        static readonly HashSet<string> MouthClosureCorrectiveKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "mouthclosed", "mouthclose", "mouthapeshape", "lipstoward", "jawclosed"
        };

        static readonly HashSet<string> NonClosureUpperOrTongueKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            // Gaze, wide, squint, pupil (UE + ARKit)
            "eyelookinleft", "eyelookinright", "eyelookoutleft", "eyelookoutright",
            "eyelookupleft", "eyelookupright", "eyelookdownleft", "eyelookdownright",
            "eyewide", "eyewideleft", "eyewideright", "eyewidel", "eyewider",
            "eyesquint", "eyesquintleft", "eyesquintright", "eyesquintl", "eyesquintr",
            "eyedilation", "eyedilationleft", "eyedilationright",
            "eyeconstrict", "eyeconstrictleft", "eyeconstrictright",
            "eyeirissmall", "eyeirissmallleft", "eyeirissmallright",
            "eyepupildilation", "eyepupildilationleft", "eyepupildilationright",
            "eyepupilconstrict", "eyepupilconstrictleft", "eyepupilconstrictright",
            // SRanipal eye + brow
            "eyeleftwide", "eyerightwide", "eyeleftsqueeze", "eyerightsqueeze",
            "eyeleftleft", "eyeleftright", "eyeleftup", "eyeleftdown",
            "eyerightright", "eyerightleft", "eyerightup", "eyerightdown",
            // Meta eye + brow + cheek + nose
            "eyeslookdownl", "eyeslookdownr", "eyeslookleftl", "eyeslookleftr",
            "eyeslookrightl", "eyeslookrightr", "eyeslookupl", "eyeslookupr",
            "lidtightenerl", "lidtightenerr", "upperlidraiserl", "upperlidraiserr",
            "innerbrowraiserl", "innerbrowraiserr", "outerbrowraiserl", "outerbrowraiserr",
            "browlowererl", "browlowererr",
            "cheekpuffl", "cheekpuffr", "cheekraiserl", "cheekraiserr", "cheeksuckl", "cheeksuckr",
            "nosewrinklerl", "nosewrinklerr",
            // UE + ARKit brows, cheeks, nose
            "browpinchleft", "browpinchright",
            "browlowerer", "browlowererleft", "browlowererright",
            "browinnerup", "browinnerupleft", "browinnerupright",
            "browouterup", "browouterupleft", "browouterupright",
            "browdownleft", "browdownright",
            "browupleft", "browupright",
            "browexpressionleft", "browexpressionright",
            "cheeksquint", "cheeksquintleft", "cheeksquintright",
            "cheekpuff", "cheekpuffleft", "cheekpuffright",
            "cheeksuck", "cheeksuckleft", "cheeksuckright",
            "cheekraiserleft", "cheekraiserright",
            "nosesneer", "nosesneerleft", "nosesneerright",
            "nosewrinkle", "nosewrinkleleft", "nosewrinkleright",
            "nasaldilation", "nasaldilationleft", "nasaldilationright",
            "nasalconstrict", "nasalconstrictleft", "nasalconstrictright",
            // Tongue (UE + ARKit + SRanipal + Meta)
            "tongueout", "tongueup", "tonguedown", "tongueleft", "tongueright",
            "tongueroll", "tonguebenddown", "tonguecurlup", "tonguesquish", "tongueflat",
            "tonguetwistleft", "tonguetwistright",
            "tonguelongstep1", "tonguelongstep2",
            "tongueupleftmorph", "tongueuprightmorph", "tonguedownleftmorph", "tonguedownrightmorph",
            "tonguetipinterdental", "tonguetipalveolar",
            "tonguefrontdorsalpalate", "tonguemiddorsalpalate", "tonguebackdorsalvelar", "tongueretreat"
        };

        static readonly HashSet<string> MouthAdditiveKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            // Jaw (non-JawOpen)
            "jawleft", "jawright", "jawforward", "jawbackward", "jawclench",
            "jawsidewaysleft", "jawsidewaysright", "jawthrust", "jawmandibleraise",
            // Mouth & lip directional / additive (UE + ARKit + SRanipal + Meta)
            "mouthupperup", "mouthupperupleft", "mouthupperupright",
            "mouthlowerdown", "mouthlowerdownleft", "mouthlowerdownright",
            "mouthupperdeepen", "mouthupperdeepenleft", "mouthupperdeepenright",
            "mouthupperleft", "mouthupperright", "mouthlowerleft", "mouthlowerright",
            "mouthupperoverturn", "mouthloweroverturn",
            "mouthupperinside", "mouthlowerinside", "mouthloweroverlay",
            "mouthsmileleft", "mouthsmileright",
            "mouthsadleft", "mouthsadright",
            "mouthfrownleft", "mouthfrownright",
            "mouthstretchleft", "mouthstretchright",
            "mouthtightenerleft", "mouthtightenerright",
            "mouthpress", "mouthpressleft", "mouthpressright",
            "mouthdimple", "mouthdimpleleft", "mouthdimpleright",
            "mouthraiserupper", "mouthraiserlower",
            "mouthcornerpullleft", "mouthcornerpullright",
            "mouthcornerslantleft", "mouthcornerslantright",
            "mouthshrugupper", "mouthshruglower",
            "mouthrollupper", "mouthrolllower",
            "mouthfunnel", "mouthpucker", "mouthpout", "mouthoshape",
            "mouthleft", "mouthright", "mouthx",
            "lipsuck", "lipsuckupper", "lipsucklower",
            "lipsuckupperleft", "lipsuckupperright", "lipsucklowerleft", "lipsucklowerright",
            "lipsuckcornerleft", "lipsuckcornerright",
            "lipsucklt", "lipsuckrt", "lipsucklb", "lipsuckrb",
            "lipfunnel", "lipfunnelupper", "lipfunnellower",
            "lipfunnelupperleft", "lipfunnelupperright", "lipfunnellowerleft", "lipfunnellowerright",
            "lipfunnelerlt", "lipfunnelerrt", "lipfunnelerlb", "lipfunnelerrb",
            "lippucker", "lippuckerupper", "lippuckerlower", "lippuckerl", "lippuckerr",
            "lippuckerupperleft", "lippuckerupperright", "lippuckerlowerleft", "lippuckerlowerright",
            "liprollupper", "liprolllower",
            "lipcornerdepressorl", "lipcornerdepressorr",
            "lipcornerpullerl", "lipcornerpullerr",
            "lippressorl", "lippressorr",
            "lipstretcherl", "lipstretcherr",
            "liptightenerl", "liptightenerr",
            "lowerlipdepressorl", "lowerlipdepressorr",
            "upperlipraiserl", "upperlipraiserr",
            "chinraiserb", "chinraisert", "dimplerl", "dimplerr"
        };

        // Shorthand tokens commonly paired in corrective blendshape names (e.g. "MUU-MLD", "MUU-JawOpenCorrection")
        static readonly HashSet<string> CorrectiveShorthandTokens = new HashSet<string>(StringComparer.Ordinal)
        {
            "muu", "muul", "muur", "mld", "mldl", "mldr", "msl", "msr", "mfl", "mfr",
            "mdl", "mdr", "mpl", "mpr", "mrl", "mru", "msu", "msl2", "ec", "ecl", "ecr", "jo", "mc"
        };

        // Exclusive signature keys per standard for accurate UI reporting
        static readonly HashSet<string> UeExclusiveKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "eyeclosed", "eyeclosedleft", "eyeclosedright", "eyeclosedjoyful",
            "browpinchleft", "browpinchright", "browlowererleft", "browlowererright",
            "mouthclosed", "lipsuckupper", "lipsucklower", "lipfunnelupper", "lipfunnellower",
            "mouthraiserupper", "mouthraiserlower", "mouthcornerpullleft", "mouthcornerpullright",
            "mouthsadleft", "mouthsadright", "mouthtightenerleft", "mouthtightenerright",
            "eyeirissmall", "eyedilation", "eyeconstrict", "tongueroll", "tonguebenddown", "tonguecurlup"
        };

        static readonly HashSet<string> ArkitExclusiveKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "eyeblinkleft", "eyeblinkright", "mouthclose", "browdownleft", "browdownright",
            "mouthshrugupper", "mouthshruglower", "mouthrollupper", "mouthrolllower",
            "mouthfunnel", "mouthpucker", "mouthleft", "mouthright"
        };

        static readonly HashSet<string> SranipalExclusiveKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "eyeleftblink", "eyerightblink", "eyeleftwide", "eyerightwide",
            "eyeleftsqueeze", "eyerightsqueeze", "mouthapeshape", "mouthoshape", "mouthpout",
            "mouthupperoverturn", "mouthloweroverturn", "mouthloweroverlay",
            "tonguelongstep1", "tonguelongstep2"
        };

        static readonly HashSet<string> MetaExclusiveKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "eyesclosedl", "eyesclosedr", "jawdrop", "lipstoward",
            "lidtightenerl", "lidtightenerr", "upperlidraiserl", "upperlidraiserr",
            "innerbrowraiserl", "innerbrowraiserr", "lipcornerpullerl", "lipcornerpullerr",
            "lipfunnelerlt", "lipsucklt", "chinraisert", "chinraiserb", "nosewrinklerl"
        };

        public static FtStandardRole ClassifyStandardFt(string shapeName)
        {
            if (string.IsNullOrEmpty(shapeName)) return FtStandardRole.None;

            string trimmed = StripKnownFtPrefix(shapeName.Trim());
            if (trimmed.Length == 0) return FtStandardRole.None;

            // Decorative separators like "-----FT-----" or "===FT==="
            if (IsDecorativeMarker(shapeName)) return FtStandardRole.MarkerOrBase;

            // Check multi-term corrective/combination FT names BEFORE removing '-' or '+'
            if (IsCorrectiveOrComboFtName(trimmed)) return FtStandardRole.CorrectiveOrComboFt;

            string norm = NormalizeKey(trimmed);
            if (MarkerOrBaseKeys.Contains(norm)) return FtStandardRole.MarkerOrBase;
            return ClassifyNormalizedSingleKey(norm);
        }

        public static bool TryGetUnilateralEyeClosureSide(string shapeName, out bool isLeft, out bool isRight)
        {
            isLeft = false;
            isRight = false;
            if (string.IsNullOrEmpty(shapeName)) return false;

            string norm = NormalizeKey(StripKnownFtPrefix(shapeName.Trim()));
            isLeft = LeftClosureKeys.Contains(norm);
            isRight = RightClosureKeys.Contains(norm);
            return isLeft ^ isRight;
        }

        public static void AnalyzeMeshFtSignature(
            Mesh mesh,
            out FtStandardMask standards,
            out int standardMatchCount,
            out bool hasJawOpenFt,
            out int leftBlinkFtIdx,
            out int rightBlinkFtIdx,
            out FtStandardRole[] roles)
        {
            standards = FtStandardMask.None;
            standardMatchCount = 0;
            hasJawOpenFt = false;
            leftBlinkFtIdx = -1;
            rightBlinkFtIdx = -1;

            if (mesh == null)
            {
                roles = Array.Empty<FtStandardRole>();
                return;
            }

            int sc = mesh.blendShapeCount;
            roles = new FtStandardRole[sc];
            int ueHits = 0, arkitHits = 0, sranipalHits = 0, metaHits = 0;

            for (int i = 0; i < sc; i++)
            {
                string sn = mesh.GetBlendShapeName(i);
                FtStandardRole role = ClassifyStandardFt(sn);
                roles[i] = role;
                if (role == FtStandardRole.None) continue;

                if (role != FtStandardRole.MarkerOrBase && role != FtStandardRole.CorrectiveOrComboFt)
                    standardMatchCount++;

                if (role == FtStandardRole.JawOpenFt) hasJawOpenFt = true;
                if (role == FtStandardRole.EyeClosureTarget && TryGetUnilateralEyeClosureSide(sn, out bool isL, out bool isR))
                {
                    if (isL && leftBlinkFtIdx < 0) leftBlinkFtIdx = i;
                    if (isR && rightBlinkFtIdx < 0) rightBlinkFtIdx = i;
                }

                string norm = NormalizeKey(StripKnownFtPrefix(sn.Trim()));
                if (UeExclusiveKeys.Contains(norm)) ueHits++;
                if (ArkitExclusiveKeys.Contains(norm)) arkitHits++;
                if (SranipalExclusiveKeys.Contains(norm)) sranipalHits++;
                if (MetaExclusiveKeys.Contains(norm)) metaHits++;
            }

            if (ueHits >= 2) standards |= FtStandardMask.UnifiedExpressions;
            if (arkitHits >= 2) standards |= FtStandardMask.ARKit;
            if (sranipalHits >= 2) standards |= FtStandardMask.SRanipal;
            if (metaHits >= 2) standards |= FtStandardMask.MetaMovement;
            if (standards == FtStandardMask.None && standardMatchCount >= 8)
                standards |= FtStandardMask.UnifiedExpressions;
        }

        static readonly HashSet<string> VrcBlinkKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "vrc.blink", "vrc.blink_left", "vrc.blink_right"
        };

        static readonly HashSet<string> VrcEyeLookNonClosureKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "vrc.lowerlid_left", "vrc.lowerlid_right", "vrc.lowerlid",
            "vrc.look_up", "vrc.look_down", "vrc.looking_up", "vrc.looking_down"
        };

        static readonly HashSet<string> VrcVisemeExactKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "vrc.v_sil", "vrc.v_pp", "vrc.v_ff", "vrc.v_th", "vrc.v_dd",
            "vrc.v_kk", "vrc.v_ch", "vrc.v_ss", "vrc.v_nn", "vrc.v_rr",
            "vrc.v_aa", "vrc.v_e", "vrc.v_ih", "vrc.v_oh", "vrc.v_ou"
        };

        static readonly HashSet<string> MmdEyeClosureKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "まばたき", "笑い",
            "ウィンク", "ウィンク右", "ウィンク左",
            "ウィンク２", "ウィンク２右", "ウィンク２左",
            "ウィンク2", "ウィンク2右", "ウィンク2左",
            "ｳｨﾝｸ", "ｳｨﾝｸ右", "ｳｨﾝｸ左",
            "ｳｨﾝｸ2", "ｳｨﾝｸ2右", "ｳｨﾝｸ2左",
            "ｳｨﾝｸ２", "ｳｨﾝｸ２右", "ｳｨﾝｸ２左",
            "なごみ", "はぅ", "><", "＞＜"
        };

        static readonly HashSet<string> MmdLeftWinkKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "ウィンク", "ウィンク左", "ウィンク２", "ウィンク２左", "ウィンク2", "ウィンク2左",
            "ｳｨﾝｸ", "ｳｨﾝｸ左", "ｳｨﾝｸ2", "ｳｨﾝｸ2左", "ｳｨﾝｸ２", "ｳｨﾝｸ２左"
        };

        static readonly HashSet<string> MmdRightWinkKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "ウィンク右", "ウィンク２右", "ウィンク2右",
            "ｳｨﾝｸ右", "ｳｨﾝｸ2右", "ｳｨﾝｸ２右"
        };

        static readonly HashSet<string> MmdLipVowelKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "あ", "い", "う", "え", "お",
            "あ２", "あ2", "い２", "い2", "う２", "う2", "え２", "え2", "お２", "お2"
        };

        static readonly HashSet<string> MmdNonClosureEffectOrBrowKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            // Pupils / effects (excluding じと目 intentionally so low-confidence mode can still repair it)
            "びっくり", "瞳小", "瞳大", "カメラ目", "ハイライト消し", "はぁと", "星目", "涙", "照れ", "青ざめ",
            // Brows
            "真面目", "困る", "にこり", "怒り", "上", "下", "前", "眉上", "眉下", "眉怒り", "眉困り"
        };

        static readonly HashSet<string> MmdExpressionOrEffectKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            // Eyes / pupils / effects
            "じと目", "びっくり", "きりっ", "瞳小", "瞳大", "カメラ目", "ハイライト消し", "はぁと", "星目", "涙", "照れ", "青ざめ",
            // Brows
            "真面目", "困る", "にこり", "怒り", "上", "下", "前", "眉上", "眉下", "眉怒り", "眉困り",
            // Mouth expressions
            "ワ", "にやり", "にっこり", "∧", "▲", "ω", "ω□", "ぺろっ",
            "口角上げ", "口角下げ", "口横広げ", "はんっ！", "お怒り", "口上", "口下", "口小", "口大"
        };

        public static bool IsMmdNonClosureEffectOrBrow(string shapeName)
        {
            if (string.IsNullOrEmpty(shapeName)) return false;
            return MmdNonClosureEffectOrBrowKeys.Contains(shapeName.Trim());
        }

        public static VrcMmdRole ClassifyVrcOrMmd(string shapeName)
        {
            if (string.IsNullOrEmpty(shapeName)) return VrcMmdRole.None;
            string t = shapeName.Trim();
            string lower = t.ToLowerInvariant();

            if (VrcBlinkKeys.Contains(lower)) return VrcMmdRole.VrcBlink;
            if (VrcEyeLookNonClosureKeys.Contains(lower)) return VrcMmdRole.VrcEyeLookNonClosure;
            if (VrcVisemeExactKeys.Contains(lower) || lower.StartsWith("vrc.v_", StringComparison.Ordinal)) return VrcMmdRole.VrcViseme;

            if (MmdEyeClosureKeys.Contains(t)) return VrcMmdRole.MmdEyeClosure;
            if (MmdLipVowelKeys.Contains(t)) return VrcMmdRole.MmdLipVowel;
            if (MmdExpressionOrEffectKeys.Contains(t)) return VrcMmdRole.MmdExpressionOrEffect;
            return VrcMmdRole.None;
        }

        public static void AnalyzeMeshVrcMmdSignature(
            Mesh mesh,
            out bool hasVrcStandard,
            out bool hasMmdStandard,
            out int leftBlinkIdx,
            out int rightBlinkIdx,
            out VrcMmdRole[] roles)
        {
            hasVrcStandard = false;
            hasMmdStandard = false;
            leftBlinkIdx = -1;
            rightBlinkIdx = -1;

            if (mesh == null)
            {
                roles = Array.Empty<VrcMmdRole>();
                return;
            }

            int sc = mesh.blendShapeCount;
            roles = new VrcMmdRole[sc];
            int vrcHits = 0, mmdHits = 0;
            bool vrcHasViseme = false, vrcHasEye = false;
            int vrcLeft = -1, vrcRight = -1;
            int mmdLeft = -1, mmdRight = -1;

            for (int i = 0; i < sc; i++)
            {
                string sn = mesh.GetBlendShapeName(i);
                VrcMmdRole role = ClassifyVrcOrMmd(sn);
                roles[i] = role;
                if (role == VrcMmdRole.None) continue;

                string t = sn.Trim();
                string lower = t.ToLowerInvariant();
                if (role == VrcMmdRole.VrcBlink || role == VrcMmdRole.VrcEyeLookNonClosure || role == VrcMmdRole.VrcViseme)
                {
                    vrcHits++;
                    if (role == VrcMmdRole.VrcViseme) vrcHasViseme = true;
                    else vrcHasEye = true;

                    if (lower == "vrc.blink_left" && vrcLeft < 0) vrcLeft = i;
                    else if (lower == "vrc.blink_right" && vrcRight < 0) vrcRight = i;
                }
                else
                {
                    mmdHits++;
                    if (role == VrcMmdRole.MmdEyeClosure)
                    {
                        if (MmdLeftWinkKeys.Contains(t) && mmdLeft < 0) mmdLeft = i;
                        else if (MmdRightWinkKeys.Contains(t) && mmdRight < 0) mmdRight = i;
                    }
                }
            }

            hasVrcStandard = vrcHits >= 2 || (vrcHasViseme && vrcHasEye);
            hasMmdStandard = mmdHits >= 5;

            if (vrcLeft >= 0 && vrcRight >= 0)
            {
                leftBlinkIdx = vrcLeft;
                rightBlinkIdx = vrcRight;
            }
            else if (hasMmdStandard && mmdLeft >= 0 && mmdRight >= 0)
            {
                leftBlinkIdx = mmdLeft;
                rightBlinkIdx = mmdRight;
            }
        }

        public static string FormatStandardsList(FtStandardMask standards)
        {
            if (standards == FtStandardMask.None) return "";
            var parts = new List<string>(4);
            if ((standards & FtStandardMask.UnifiedExpressions) != 0) parts.Add("Unified Expressions");
            if ((standards & FtStandardMask.ARKit) != 0) parts.Add("ARKit");
            if ((standards & FtStandardMask.SRanipal) != 0) parts.Add("SRanipal");
            if ((standards & FtStandardMask.MetaMovement) != 0) parts.Add("Meta Movement");
            return string.Join(", ", parts);
        }

        static FtStandardRole ClassifyNormalizedSingleKey(string norm)
        {
            FtStandardRole role = ClassifyListedKey(norm);
            if (role != FtStandardRole.None) return role;
            // ARKit exports often abbreviate the side: "mouthSmile_L" is mouthSmileLeft.
            if (norm.EndsWith("l", StringComparison.Ordinal)) return ClassifyListedKey(norm + "eft");
            if (norm.EndsWith("r", StringComparison.Ordinal)) return ClassifyListedKey(norm + "ight");
            return FtStandardRole.None;
        }

        static FtStandardRole ClassifyListedKey(string norm)
        {
            if (EyeClosureKeys.Contains(norm)) return FtStandardRole.EyeClosureTarget;
            if (JawOpenKeys.Contains(norm)) return FtStandardRole.JawOpenFt;
            if (MouthClosureCorrectiveKeys.Contains(norm)) return FtStandardRole.MouthClosureCorrectiveFt;
            if (NonClosureUpperOrTongueKeys.Contains(norm)) return FtStandardRole.NonClosureUpperOrTongueFt;
            if (MouthAdditiveKeys.Contains(norm)) return FtStandardRole.MouthAdditiveFt;
            return FtStandardRole.None;
        }

        static bool IsKnownFtOrShorthandToken(string rawToken)
        {
            string norm = NormalizeKey(rawToken);
            if (norm.Length == 0) return false;
            return ClassifyNormalizedSingleKey(norm) != FtStandardRole.None
                || CorrectiveShorthandTokens.Contains(norm);
        }

        static bool IsCorrectiveOrComboFtName(string trimmed)
        {
            string lowerNorm = NormalizeKey(trimmed);
            foreach (string suffix in new[] { "correction", "corrective" })
            {
                if (lowerNorm.EndsWith(suffix, StringComparison.Ordinal) && lowerNorm.Length > suffix.Length)
                {
                    string stem = lowerNorm.Substring(0, lowerNorm.Length - suffix.Length);
                    if (ClassifyNormalizedSingleKey(stem) != FtStandardRole.None || CorrectiveShorthandTokens.Contains(stem))
                        return true;
                }
            }

            if (trimmed.IndexOf('-') < 0 && trimmed.IndexOf('+') < 0) return false;

            string[] tokens = trimmed.Split(new[] { '-', '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2) return false;

            int knownCount = 0;
            bool hasCorrectionTag = false;
            for (int i = 0; i < tokens.Length; i++)
            {
                string tk = NormalizeKey(tokens[i]);
                if (tk.Length == 0) continue;
                if (tk.EndsWith("correction", StringComparison.Ordinal) || tk.EndsWith("corrective", StringComparison.Ordinal)
                    || tk == "fix" || tk == "combo")
                {
                    hasCorrectionTag = true;
                    string stripped = tk.EndsWith("correction", StringComparison.Ordinal)
                        ? tk.Substring(0, tk.Length - 10)
                        : (tk.EndsWith("corrective", StringComparison.Ordinal) ? tk.Substring(0, tk.Length - 10) : "");
                    if (stripped.Length > 0 && IsKnownFtOrShorthandToken(stripped)) knownCount++;
                    continue;
                }
                if (IsKnownFtOrShorthandToken(tk)) knownCount++;
            }

            return knownCount >= 2 || (knownCount >= 1 && hasCorrectionTag);
        }

        static bool IsDecorativeMarker(string raw)
        {
            string t = raw.Trim();
            if (t.IndexOf("FT", StringComparison.OrdinalIgnoreCase) < 0) return false;
            bool hasDashOrEq = t.Contains("---") || t.Contains("===") || t.Contains("***") || t.Contains("___");
            return hasDashOrEq;
        }

        static string StripKnownFtPrefix(string raw)
        {
            for (int i = 0; i < ExplicitPrefixes.Length; i++)
            {
                string p = ExplicitPrefixes[i];
                if (raw.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    return raw.Substring(p.Length);
            }
            return raw;
        }

        static string NormalizeKey(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '_' || ch == '-' || ch == '.' || ch == ' ') continue;
                sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }
    }
}
