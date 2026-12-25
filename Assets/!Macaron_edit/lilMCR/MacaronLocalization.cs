#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace liltoon_MCR
{
    //==============================================================================================
    // UI language: Traditional Chinese (source text) / English / Japanese / Korean.
    //
    // Every UI string in the tools is written in Traditional Chinese and passed through ML.T / ML.F;
    // the table below maps it to English, Japanese and Korean. A string missing from the table is shown in
    // Chinese (nothing breaks).
    //
    // "Auto" (the default) follows lilToon's language setting (the language selector at the top of
    // the lilToon Inspector): ja -> Japanese, ko -> Korean, zh -> Traditional Chinese, everything else -> English.
    // The choice is stored per user in EditorPrefs ("Macaron.Language").
    //==============================================================================================
    public static class ML
    {
        public enum Language { Auto = 0, ChineseTraditional = 1, English = 2, Japanese = 3, Korean = 4 }

        private const string PrefKey = "Macaron.Language";
        private static int cachedSetting = -1;

        public static Language Setting
        {
            get
            {
                if(cachedSetting < 0) cachedSetting = EditorPrefs.GetInt(PrefKey, 0);
                return cachedSetting >= 0 && cachedSetting <= 4 ? (Language)cachedSetting : Language.Auto;
            }
            set
            {
                cachedSetting = (int)value;
                EditorPrefs.SetInt(PrefKey, cachedSetting);
            }
        }

        /// <summary>The language the UI is drawn in now (never Auto).</summary>
        public static Language Current
        {
            get
            {
                Language s = Setting;
                return s == Language.Auto ? FromLilToon() : s;
            }
        }

        // lilToon's setting is read at most twice a second (it is a ScriptableSingleton, cheap, but called per label).
        private static double lilCacheTime = -1.0;
        private static Language lilCacheLang = Language.English;

        public static Language FromLilToon()
        {
            double now = EditorApplication.timeSinceStartup;
            if(lilCacheTime >= 0.0 && now - lilCacheTime < 0.5 && now >= lilCacheTime) return lilCacheLang;
            string code = null;
            try
            {
                code = global::lilToon.lilLanguageManager.langSet.languageName;
            }
            catch(Exception)
            {
                code = null;
            }
            lilCacheLang = FromCode(code);
            lilCacheTime = now;
            return lilCacheLang;
        }

        /// <summary>"ja-JP" -> Japanese, "ko-KR" -> Korean, "zh-Hant" / "zh-Hans" / "zh-TW" ... -> Traditional Chinese, others -> English.</summary>
        public static Language FromCode(string code)
        {
            if(string.IsNullOrEmpty(code)) return Language.English;
            string c = code.Trim().ToLowerInvariant();
            if(c.StartsWith("ja", StringComparison.Ordinal)) return Language.Japanese;
            if(c.StartsWith("ko", StringComparison.Ordinal)) return Language.Korean;
            if(c.StartsWith("zh", StringComparison.Ordinal)) return Language.ChineseTraditional;
            return Language.English;
        }

        //------------------------------------------------------------------------------------------

        /// <summary>Translates a Traditional Chinese UI string. null stays null.</summary>
        public static string T(string zh)
        {
            if(zh == null) return null;
            Language lang = Current;
            if(lang == Language.ChineseTraditional) return zh;
            string[] e;
            if(!Map.TryGetValue(zh, out e)) return zh;
            string s = lang == Language.Japanese ? e[2] : (lang == Language.Korean ? (e.Length > 3 ? e[3] : e[1]) : e[1]);
            return string.IsNullOrEmpty(s) ? zh : s;
        }

        /// <summary>T + string.Format. The key contains {0}, {1}...</summary>
        public static string F(string zhFormat, params object[] args)
        {
            string format = T(zhFormat);
            try { return string.Format(format, args); }
            catch(FormatException) { return string.Format(zhFormat, args); }
        }

        public static string[] TA(string[] zh)
        {
            if(zh == null) return null;
            string[] r = new string[zh.Length];
            for(int i = 0; i < zh.Length; i++) r[i] = T(zh[i]);
            return r;
        }

        //------------------------------------------------------------------------------------------
        // Selectors

        private static readonly string[] FixedNames = { null, "繁體中文", "English", "日本語", "한국어" };

        private static string AutoName(Language shown)
        {
            switch(shown)
            {
                case Language.Japanese: return "自動（lilToon に合わせる）";
                case Language.English: return "Auto (follow lilToon)";
                case Language.Korean: return "자동 (lilToon 설정 따름)";
                default: return "自動（跟隨 lilToon）";
            }
        }

        private static string[] PopupNames()
        {
            return new[] { AutoName(Current), FixedNames[1], FixedNames[2], FixedNames[3], FixedNames[4] };
        }

        /// <summary>A small right-aligned "Language" popup. Returns true when the user changed it.</summary>
        public static bool LanguagePopup()
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            GUILayout.Label("Language", EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
            int old = (int)Setting;
            int sel = EditorGUILayout.Popup(old, PopupNames(), GUILayout.Width(190f));
            EditorGUILayout.EndHorizontal();
            if(sel == old) return false;
            SetAndRepaint((Language)sel);
            return true;
        }

        /// <summary>Adds "prefix + language" items (with a check mark) to a context menu.</summary>
        public static void AddLanguageMenu(GenericMenu menu, string prefix)
        {
            string[] names = PopupNames();
            Language current = Setting;
            for(int i = 0; i < names.Length; i++)
            {
                Language l = (Language)i;
                menu.AddItem(new GUIContent(prefix + names[i]), current == l, () => SetAndRepaint(l));
            }
        }

        private static void SetAndRepaint(Language l)
        {
            Setting = l;
            lilCacheTime = -1.0;
            InternalEditorUtility.RepaintAllViews();
        }

        //------------------------------------------------------------------------------------------
        // Table: { Traditional Chinese (key), English, Japanese, Korean }

        private static Dictionary<string, string[]> map;
        private static Dictionary<string, string[]> Map
        {
            get
            {
                if(map != null) return map;
                Dictionary<string, string[]> m = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach(string[] e in Table)
                {
                    if(e == null || e.Length < 3) continue;
                    m[e[0]] = e;
                }
                map = m;
                return map;
            }
        }

        private static readonly string[][] Table =
        {
            new[] { "方向來源", "Direction source", "方向の基準", "방향 소스" },
            new[] { "lilMCR 預設光向（45°）", "lilMCR default light direction (45°)", "lilMCR の初期ライト方向（45°）", "lilMCR 기본 광원 방향 (45°)" },
            new[] { "沿用材質接觸陰影方向", "Use material contact-shadow direction", "マテリアルのコンタクトシャドウ方向を使用", "머티리얼의 접촉 그림자 방향 사용" },
            new[] { "建立 / 更新", "Create / update", "作成・更新", "생성 / 업데이트" },
            new[] { "世界落影已建立，使用選定方向。", "World shadow created using the selected direction.", "選択した方向でワールド影を作成しました。", "선택한 방향으로 월드 그림자를 생성했습니다." },
            new[] { "預設使用 lilMCR 光照方向，可改為沿用材質方向。PC 支援本地與遠端投影。", "Uses the lilMCR default light direction, with an option to inherit material direction. PC local and remote projection supported.", "初期設定は lilMCR のライト方向です。マテリアルの方向にも切り替えられます。PC のローカル・リモート投影に対応します。", "lilMCR 기본 광원 방향을 사용하며, 머티리얼 방향을 따르도록 바꿀 수 있습니다. PC에서 로컬 및 원격 투영을 지원합니다." },
            new[] { " 舊版模組請執行建立 / 更新，以換成支援遠端顯示的角色識別捕捉與選單。", " For older modules, use Create / update to install owner-tagged capture and menus that support remote display.", " 旧版のモジュールは「作成・更新」でリモート表示に対応した識別付き撮影とメニューに更新してください。", " 이전 버전 모듈은 생성 / 업데이트를 실행해 원격 표시를 지원하는 아바타 식별 캡처와 메뉴로 교체하세요." },
            new[] { "遠端顯示需要對方保留你的攝影機（好友或 Show Avatar）。請使用更新後的 lilMCR／PCSS；其他角色擋住捕捉視線時，影子可能有缺口。", "Remote display requires your camera to be retained on the viewer's client (friends or Show Avatar). Use updated lilMCR/PCSS; another avatar blocking the capture view can leave gaps in your shadow.", "リモート表示には、相手側でカメラが保持される必要があります（フレンドまたは Show Avatar）。更新済みの lilMCR／PCSS を使用してください。他のアバターが撮影を遮ると、影が一部欠ける場合があります。", "원격 표시는 상대가 당신의 카메라를 유지하고 있어야 합니다 (친구 또는 Show Avatar). 업데이트된 lilMCR/PCSS를 사용하세요. 다른 아바타가 캡처 시야를 가리면 그림자에 빈 곳이 생길 수 있습니다." },
            new[] { "遠端世界陰影需要更新後的 lilMCR 或 lilMCR PCSS 材質，請先轉換角色材質。", "Remote world shadows require updated lilMCR or lilMCR PCSS materials. Convert the avatar materials first.", "リモートのワールド影には更新済みの lilMCR または lilMCR PCSS マテリアルが必要です。先にアバターのマテリアルを変換してください。", "원격 월드 그림자에는 업데이트된 lilMCR 또는 lilMCR PCSS 머티리얼이 필요합니다. 먼저 아바타 머티리얼을 변환하세요." },
            new[] { "世界落影需要 lilMCR PCSS。請先匯入 lilMCR_PCSS 資料夾。", "World Shadow requires lilMCR PCSS. Import the lilMCR_PCSS folder first.", "ワールド影には lilMCR PCSS が必要です。先に lilMCR_PCSS フォルダーをインポートしてください。", "월드 그림자에는 lilMCR PCSS가 필요합니다. 먼저 lilMCR_PCSS 폴더를 임포트하세요." },
            new[] { "此角色尚未套用 lilMCR PCSS。請先用 lilMCR PCSS 設定套用後，再建立世界落影。", "lilMCR PCSS is not applied to this avatar. Apply it in lilMCR PCSS Setup before creating World Shadow.", "このアバターには lilMCR PCSS が適用されていません。lilMCR PCSS の設定で適用してから、ワールド影を作成してください。", "이 아바타에는 아직 lilMCR PCSS가 적용되지 않았습니다. lilMCR PCSS 설정에서 적용한 뒤 월드 그림자를 생성하세요." },
            new[] { "開啟 lilMCR PCSS 設定", "Open lilMCR PCSS Setup", "lilMCR PCSS の設定を開く", "lilMCR PCSS 설정 열기" },
            new[] { "目前裝置不支援世界陰影所需的浮點數貼圖。", "This device does not support the floating-point texture format required for world shadows.", "このデバイスはワールド影に必要な浮動小数点テクスチャ形式に対応していません。", "현재 기기는 월드 그림자에 필요한 부동소수점 텍스처를 지원하지 않습니다." },
            new[] { " 以下材質不支援角色識別，不會作為世界陰影來源：{0}。", " These materials do not support owner identification and will not cast world shadows: {0}.", " 次のマテリアルはアバター識別に非対応のため、ワールド影の生成元にはなりません：{0}。", " 다음 머티리얼은 아바타 식별을 지원하지 않아 월드 그림자를 드리우지 않습니다: {0}." },
            new[] { "不產生陰影遮罩", "No-shadow casting mask", "影を生成しないマスク", "그림자 생성 제외 마스크" },
            new[] { "不產生陰影遮罩強度", "No-shadow mask strength", "影を生成しないマスクの強度", "그림자 생성 제외 마스크 강도" },
            new[] { "黑色不產生陰影；白色正常投影。保留角色本身外觀，與接收遮罩分開。世界陰影須建立 / 更新一次。", "Black areas do not cast shadows; white areas cast normally. Avatar appearance is preserved. This is separate from the receiving mask. Create/update World Shadow once to enable it.", "黒い部分は影を生成せず、白い部分は通常どおり投影します。アバターの見た目は変わりません。影を受けるマスクとは別です。ワールド影を一度作成・更新してください。", "검은 부분은 그림자를 드리우지 않고, 흰 부분은 정상적으로 드리웁니다. 아바타 외형은 유지되며 받는 쪽 마스크와는 별개입니다. 월드 그림자를 한 번 생성 / 업데이트해야 적용됩니다." },
            new[] { "lilMCR 世界落影", "lilMCR World Shadow", "lilMCR ワールド影", "lilMCR 월드 그림자" },
            new[] { "世界落影", "World Shadow", "ワールド影", "월드 그림자" },
            new[] { "世界落影設定", "World shadow settings", "ワールド影の設定", "월드 그림자 설정" },
            new[] { "強度", "Strength", "強度", "강도" },
            new[] { "柔度", "Softness", "ぼかし", "부드러움" },
            new[] { "陰影透射色", "Transmission color", "影の透過色", "그림자 투과색" },
            new[] { "輕量 512", "Low 512", "軽量 512", "가벼움 512" },
            new[] { "標準 1024", "Standard 1024", "標準 1024", "표준 1024" },
            new[] { "精細 2048", "High 2048", "高精細 2048", "정밀 2048" },
            new[] { "遊戲內選單可調整固定／跟隨角色、360° 方向與陰影長短。變更語言後請重新建立／更新，套用遊戲內選單文字。", "The in-game menu controls fixed/follow mode, 360° direction and shadow length. After changing language, create/update again to apply the in-game menu labels.", "ゲーム内メニューで固定・アバター追従、360° の方向、影の長さを調整できます。言語変更後は、再度作成・更新してゲーム内メニューの表示に反映してください。", "게임 내 메뉴에서 고정/아바타 추종, 360° 방향, 그림자 길이를 조절할 수 있습니다. 언어를 바꾼 뒤에는 다시 생성 / 업데이트해야 게임 내 메뉴 문구가 바뀝니다." },
            new[] { "建立與維護", "Create and maintain", "作成とメンテナンス", "생성 및 관리" },
            new[] { "修復角色接收 / 共用深度光（保留投影設定）", "Repair receivers / shared depth light (keep settings)", "影の受け取り・共通深度ライトを修復（設定を保持）", "아바타 수신 / 공유 깊이 라이트 복구 (투영 설정 유지)" },
            new[] { "移除世界落影", "Remove world shadow", "ワールド影を削除", "월드 그림자 제거" },
            new[] { "已移除場景物件，產生的資產保留。", "Scene object removed. Generated assets are retained.", "シーン内のオブジェクトを削除しました。生成済みのアセットは保持します。", "씬 오브젝트를 제거했습니다. 생성된 에셋은 남아 있습니다." },
            new[] { "已移除場景物件，產生的資產保留。有 {0} 個材質仍被其他角色共用，未清除其投影資料。", "Scene object removed. Generated assets are retained. Kept capture data on {0} shared material(s) still used by another avatar.", "シーン内のオブジェクトを削除しました。生成済みのアセットは保持します。他のアバターと共有されている {0} 個のマテリアルの投影データは維持しました。", "씬 오브젝트를 제거했습니다. 생성된 에셋은 남아 있습니다. 다른 아바타와 공유 중인 {0}개 머티리얼의 투영 데이터는 유지했습니다." },
            new[] { "角色尚未建立世界落影，請使用建立 / 更新。", "This avatar has no world shadow yet. Use Create / update.", "このアバターにはワールド影がありません。「作成・更新」を使用してください。", "이 아바타에는 아직 월드 그림자가 없습니다. 생성 / 업데이트를 사용하세요." },
            new[] { "已修復接收設定並統一深度方向光；保留原本的投影方向、品質與顏色。", "Receiver settings and the shared depth light were repaired. Projection direction, quality and color were preserved.", "影の受け取り設定と共通深度ライトを修復しました。投影方向・品質・色は保持しています。", "수신 설정을 복구하고 공유 깊이 라이트를 통일했습니다. 기존 투영 방향, 품질, 색상은 유지됩니다." },
            new[] { "角色材質的陰影方向不一致。請先用角色轉換器統一方向。", "Avatar materials have different shadow directions. Unify them in Avatar Converter first.", "アバターのマテリアル間で影の方向が異なります。先にアバター変換で方向を統一してください。", "아바타 머티리얼의 그림자 방향이 서로 다릅니다. 먼저 아바타 변환기에서 방향을 통일하세요." },
            new[] { "請選擇場景角色。", "Select an avatar in the scene.", "シーン内のアバターを選択してください。", "씬의 아바타를 선택하세요." },
            new[] { "世界落影不支援觀看相機座標。請在轉換器選擇跟隨角色或世界座標，再建立落影。", "World Shadow does not support view-camera space. Select avatar or world space in the converter before creating it.", "ワールド影はカメラ座標に対応していません。変換ツールでアバター追従またはワールド座標を選択してから作成してください。", "월드 그림자는 카메라 기준 좌표를 지원하지 않습니다. 변환기에서 아바타 추종 또는 월드 좌표를 선택한 뒤 생성하세요." },
            new[] { "找不到 WorldShadow Shader。", "WorldShadow shader was not found.", "WorldShadow シェーダーが見つかりません。", "WorldShadow 셰이더를 찾을 수 없습니다." },
            new[] { "世界落影需要角色根物件使用正值等比例縮放。", "World Shadow requires a positive, uniform scale on the avatar root.", "ワールド影には、アバターのルートを正の値で均等にスケールする必要があります。", "월드 그림자는 아바타 루트가 양수의 균일한 스케일이어야 합니다." },
            new[] { " 已排除角色接收世界落影。", " The avatar is excluded from receiving world shadows.", " アバターへのワールド影の重ね描きを除外しました。", " 아바타가 월드 그림자를 받지 않도록 제외했습니다." },
            new[] { " 以下材質未能自動排除（不支援或已有自訂 Stencil）：{0}。這些部位仍可能收到投影；動畫切換材質亦須使用已排除版本。", " These materials could not be excluded automatically (unsupported or custom stencil): {0}. They may still receive projection; material-swap animations must also use excluded copies.", " 次のマテリアルは自動除外できません（非対応または独自の Stencil）：{0}。これらの部位には影が投影される可能性があります。マテリアル切替アニメーションにも除外済みのコピーを使用してください。", " 다음 머티리얼은 자동으로 제외하지 못했습니다 (미지원 또는 사용자 지정 스텐실): {0}. 이 부분에는 여전히 투영이 생길 수 있으며, 머티리얼 교체 애니메이션도 제외된 복사본을 사용해야 합니다." },
            new[] { " 未安裝 Modular Avatar：僅建立投影，沒有遊戲內開關。", " Modular Avatar is not installed: projection only, without in-game controls.", " Modular Avatar が未導入のため、投影のみを作成しました。ゲーム内操作はありません。", " Modular Avatar가 설치되지 않음: 투영만 생성하며 게임 내 스위치는 없습니다." },
            new[] { "開關", "On / off", "オン・オフ", "켜기 / 끄기" },
            new[] { "方向（360°）", "Direction (360°)", "方向（360°）", "방향 (360°)" },
            new[] { "長短與傾角", "Length / tilt", "長さ・傾き", "길이 / 기울기" },
            new[] { "固定方向", "Fix direction", "方向を固定", "방향 고정" },
            new[] { " 已加入世界落影選單開關。", " World shadow menu controls added.", " ワールド影のメニュー操作を追加しました。", " 월드 그림자 메뉴 스위치를 추가했습니다." },
            new[] { " 未安裝 VRChat SDK：僅建立投影，沒有遊戲內開關。", " VRChat SDK is not installed: projection only, without in-game controls.", " VRChat SDK が未導入のため、投影のみを作成しました。ゲーム内操作はありません。", " VRChat SDK가 설치되지 않음: 투영만 생성하며 게임 내 스위치는 없습니다." },
            new[] { "轉換時統一最低亮度 0.06、最高亮度 1；Fur 材質關閉 AO 與接觸陰影。", "Conversion sets minimum brightness to 0.06 and maximum brightness to 1. AO and contact shadows are disabled for Fur materials.", "変換時に最低明るさを 0.06、最高明るさを 1 に統一します。Fur マテリアルでは AO とコンタクトシャドウを無効にします。", "변환 시 최소 밝기 0.06, 최대 밝기 1로 통일하고, Fur 머티리얼은 AO와 접촉 그림자를 끕니다." },
            new[] { "遮罩生成器（選用）", "Mask generator (optional)", "マスク生成（任意）", "마스크 생성기 (선택)" },
            new[] { "開啟遮罩生成器", "Open mask generator", "マスク生成ツールを開く", "마스크 생성기 열기" },
            new[] { "轉換後可選取 UV 網格，生成遮罩並自動套用。", "After conversion, select UV faces to generate and automatically apply a mask.", "変換後、UV 面を選択してマスクを生成し、自動適用できます。", "변환 후 UV 면을 선택해 마스크를 만들고 자동으로 적용할 수 있습니다." },
            new[] { "請匯入獨立的 lilMCR_MaskGenerator 資料夾以使用此功能。", "Import the separate lilMCR_MaskGenerator folder to use this feature.", "この機能を使うには、別フォルダーの lilMCR_MaskGenerator をインポートしてください。", "이 기능을 사용하려면 별도의 lilMCR_MaskGenerator 폴더를 임포트하세요." },
            new[] { "額外操作（選用）", "Additional actions (optional)", "その他の操作（任意）", "추가 작업 (선택)" },
            // ---- Shared -------------------------------------------------------------------------
            new[] { "重置", "Reset", "リセット", "초기화" },
            new[] { "進階設定", "Advanced", "詳細設定", "고급 설정" },
            new[] { "取消", "Cancel", "キャンセル", "취소" },
            new[] { "套用", "Apply", "適用", "적용" },
            new[] { "選擇角色", "Select the avatar", "アバターを選択", "아바타 선택" },
            new[] { "角色", "Avatar", "アバター", "아바타" },
            new[] { "資料夾", "Folder", "フォルダ", "폴더" },
            new[] { "整個專案", "Whole project", "プロジェクト全体", "프로젝트 전체" },
            new[] { "啟用", "Enable", "有効", "사용" },
            new[] { "請放入場景（Hierarchy）中的角色，而不是 Project 裡的 Prefab。", "Drop the avatar from the scene (Hierarchy), not a Prefab from the Project window.", "Project のプレハブではなく、シーン（Hierarchy）上のアバターを入れてください。", "Project 창의 Prefab이 아니라 씬(Hierarchy)에 있는 아바타를 넣으세요." },
            new[] { "找不到 lilMCR 著色器（{0}）。", "lilMCR shader not found ({0}).", "lilMCR シェーダーが見つかりません（{0}）。", "lilMCR 셰이더를 찾을 수 없습니다 ({0})." },

            // ---- Direction ----------------------------------------------------------------------
            new[] { "跟隨角色", "Follow avatar", "アバター基準", "아바타 추종" },
            new[] { "跟隨鏡頭", "Follow camera", "カメラ基準", "카메라 추종" },
            new[] { "世界座標", "World", "ワールド座標", "월드 좌표" },
            new[] { "從角色正面看的方向。角色轉身、走動時，影子方向跟著角色一起轉，不受世界光源影響。", "Direction as seen from the avatar's front. The shadow turns with the avatar when it turns or walks, and does not depend on the world's lights.", "アバターを正面から見た向きです。アバターが振り向いたり歩いたりしても影の向きは一緒に回り、ワールドのライトには影響されません。", "아바타 정면에서 본 방향입니다. 아바타가 돌거나 걸어도 그림자 방향이 함께 돌며, 월드 광원의 영향을 받지 않습니다." },
            new[] { "以畫面為基準：不論從哪個角度看，影子都落在畫面上的同一個方向。", "Screen based: the shadow always falls to the same side of the screen, from any viewing angle.", "画面基準：どの角度から見ても、影は画面上の同じ方向に落ちます。", "화면 기준: 어느 각도에서 보든 그림자가 화면의 같은 쪽으로 떨어집니다." },
            new[] { "以世界座標 X / Y / Z 為基準（前後 = Z 軸）。", "Based on the world X / Y / Z axes (front / back = Z axis).", "ワールド座標 X / Y / Z 基準（前後 = Z 軸）。", "월드 X / Y / Z 축 기준 (앞뒤 = Z 축)." },
            new[] { "光源方向", "Light direction", "光源の向き", "광원 방향" },
            new[] { "點擊或拖曳圓盤設定光從哪裡照過來，影子會落在相反方向。", "Click or drag on the disc to set where the light comes from. The shadow falls on the opposite side.", "円をクリック／ドラッグして光の来る方向を設定します。影は反対側に落ちます。", "원판을 클릭하거나 드래그해 빛이 오는 방향을 정합니다. 그림자는 반대쪽에 생깁니다." },
            new[] { "點擊或拖曳圓盤設定光從哪裡照過來。影子會落在相反方向。", "Click or drag on the disc to set where the light comes from. The shadow falls on the opposite side.", "円をクリック／ドラッグして光の来る方向を設定します。影は反対側に落ちます。", "원판을 클릭하거나 드래그해 빛이 오는 방향을 정합니다. 그림자는 반대쪽에 생깁니다." },
            new[] { "光在前方", "Light in front", "光は前方", "빛이 앞쪽" },
            new[] { "光在後方", "Light behind", "光は後方", "빛이 뒤쪽" },
            new[] { "● 光在前方", "● Light in front", "● 光は前方", "● 빛이 앞쪽" },
            new[] { "○ 光在後方", "○ Light behind", "○ 光は後方", "○ 빛이 뒤쪽" },
            new[] { "（多個材質的方向不同）", "(the selected materials have different directions)", "（複数のマテリアルで向きが異なります）", "(선택한 머티리얼들의 방향이 서로 다름)" },
            new[] { "以「從正面看角色」時的左右為準。", "Left / right as seen when looking at the avatar from the front.", "「アバターを正面から見たとき」の左右が基準です。", "아바타를 정면에서 볼 때의 좌우 기준입니다." },
            new[] { "以畫面的上下左右為準。", "Up / down / left / right of the screen.", "画面の上下左右が基準です。", "화면의 상하좌우 기준입니다." },
            new[] { "圓盤 = 世界 X / Y，前後 = 世界 Z。", "Disc = world X / Y, front / back = world Z.", "円 = ワールド X / Y、前後 = ワールド Z。", "원판 = 월드 X / Y, 앞뒤 = 월드 Z." },
            new[] { "恢復預設方向", "Default direction", "既定の向きに戻す", "기본 방향으로" },
            new[] { "角色的正面方向由轉換工具自動寫入。改變了角色或骨架的方向時，請從右上角選單執行「重新偵測角色方向」。", "The avatar's front axis is written by the converter. After rotating the avatar or its armature, run \"Re-detect avatar direction\" from the menu at the top right.", "アバターの正面方向は変換ツールが自動で書き込みます。アバターやアーマチュアの向きを変えたときは、右上のメニューから「アバターの向きを再検出」を実行してください。", "아바타의 정면 방향은 변환 도구가 자동으로 기록합니다. 아바타나 아마추어의 방향을 바꿨다면 오른쪽 위 메뉴에서 \"아바타 방향 다시 감지\"를 실행하세요." },

            // ---- Sections: basic ----------------------------------------------------------------
            new[] { "其他", "Other", "その他", "기타" },
            new[] { "GT7（材質 SDR）", "GT7 (material SDR)", "GT7（マテリアル SDR）", "GT7 (재질 SDR)" },
            new[] { "以中灰校正的 GT7 材質色調映射。支援一般透明，保持 Alpha，不修改世界後製。", "Mid-gray calibrated GT7 mapping. Keeps alpha and does not change world post-processing.", "中間グレーを基準とした GT7。アルファとワールドの後処理は変更しません。", "중간 회색을 기준으로 한 GT7입니다. 알파와 월드 후처리는 변경하지 않습니다." },
            new[] { "GT7 支援 PC 線性 BRP／D3D11 的不透明、剪裁與一般透明材質。", "GT7 supports opaque, cutout, and regular transparent materials in PC linear BRP/D3D11.", "GT7 は PC リニア BRP／D3D11 の不透明、カットアウト、通常の透過に対応します。", "GT7은 PC 리니어 BRP/D3D11의 불투명, 컷아웃, 일반 투명 재질을 지원합니다." },
            new[] { "基本設定", "Basic", "基本設定", "기본 설정" },
            new[] { "整體強度", "Overall strength", "全体の強さ", "전체 강도" },
            new[] { "僅自己可見", "Local only", "自分だけに表示", "나에게만 표시" },
            new[] { "開啟後，lilMCR 的所有效果（遮蔽、接觸陰影、埋入、光照調節、世界陰影、PCSS）只在你自己的畫面顯示；其他玩家看到的是沒有 lilMCR 效果的原版 lilToon。需要光照調節器（判斷是不是自己）；沒有光照調節器時連自己也看不到效果。你自己的鏡子與相機會拍到效果。也可以在光照調節器勾選「僅自己可見」加入選單，在遊戲中切換（預設不加入）。", "On: every lilMCR effect (occlusion, contact shadow, Uzumore, Light Adjuster, World Shadow, PCSS) is shown only on your own screen; other players see plain lilToon without lilMCR. Needs the Light Adjuster (it tells whether the viewer is you); without it you do not see the effect either. Your own mirrors and cameras show it. You can also tick \"Local only\" in the Light Adjuster items to switch it from the avatar menu in game (not added by default).", "オンにすると、lilMCR のすべての効果（遮蔽、接触影、埋もれ、ライト調整、ワールド影、PCSS）が自分の画面にだけ表示され、他のプレイヤーには lilMCR の効果がない通常の lilToon として表示されます。ライト調整が必要です（自分かどうかを判定）。ライト調整がない場合は自分にも効果が表示されません。自分のミラーやカメラには効果が写ります。ライト調整の項目で「自分だけに表示」にチェックすると、ゲーム内のメニューから切り替えられます（既定では追加しません）。", "켜면 lilMCR의 모든 효과(차폐, 접촉 그림자, 파묻힘, 라이트 조절, 월드 그림자, PCSS)가 내 화면에만 표시되고, 다른 플레이어에게는 lilMCR 효과가 없는 일반 lilToon으로 보입니다. 라이트 조절기가 필요합니다 (나인지 판단). 없으면 나에게도 효과가 보이지 않습니다. 내 거울과 카메라에는 효과가 찍힙니다. 라이트 조절기 항목에서 \"나에게만 표시\"를 체크하면 게임 안 메뉴에서 전환할 수 있습니다 (기본으로는 추가하지 않음)." },
            new[] { "以平滑法線判斷遮蔽，消除沿著多邊形出現的一格一格陰影。通常保持 1。", "Uses smoothed normals for occlusion, removing faceted shading along polygons. Usually keep at 1.", "平滑化した法線で遮蔽を判定し、ポリゴンに沿ったカクカクした影を消します。通常は 1 のままにします。", "매끄러운 노멀로 차폐를 판정해 폴리곤을 따라 생기는 계단 모양 그림자를 없앱니다. 보통 1로 둡니다." },
            new[] { "整體遮罩", "Global mask", "全体マスク", "전체 마스크" },
            new[] { "白 = 有效果、黑 = 無效果（R 通道）。", "White = effect, black = no effect (R channel).", "白 = 効果あり、黒 = 効果なし（R チャンネル）。", "흰색 = 효과 있음, 검은색 = 효과 없음 (R 채널)." },
            new[] { "整體遮罩強度", "Global mask strength", "全体マスクの強さ", "전체 마스크 강도" },

            // ---- Sections: AO -------------------------------------------------------------------
            new[] { "方式", "Method", "方式", "방식" },
            new[] { "SSAO（輕量）", "SSAO (light)", "SSAO（軽量）", "SSAO (가벼움)" },
            new[] { "部位細節", "Part Detail", "部位ディテール", "부위 디테일" },
            new[] { "在皮膚、布料、絲襪、皮革、拉絲金屬或頭髮上加上細紋與對應材質的專屬高光。全部由 lilMCR 自己繪製，不會更動材質原本的 lilToon 設定。用「種類」選擇材質預設，建議只開在需要的材質上。", "Adds fine surface detail and a dedicated material highlight to skin, cloth, stockings, leather, brushed metal, or hair. Everything is drawn by lilMCR itself; the material's own lilToon settings are not changed. Pick a material preset with Kind; turning it on only for the materials that need it is recommended.", "肌・布・ストッキング・革・ヘアライン金属・髪に細かな凹凸と各材質専用のハイライトを加えます。すべて lilMCR 自身が描画し、マテリアル本来の lilToon 設定は変更しません。「種類」で材質プリセットを選びます。必要なマテリアルだけでオンにすることをおすすめします。", "피부, 천, 스타킹, 가죽, 헤어라인 금속, 머리카락에 미세한 요철과 재질별 전용 하이라이트를 더합니다. 모두 lilMCR이 직접 그리며, 머티리얼 본래의 lilToon 설정은 바꾸지 않습니다. '종류'에서 재질 프리셋을 선택하세요. 필요한 머티리얼에만 켜는 것을 권장합니다." },
            new[] { "細紋強度", "Detail Strength", "凹凸の強さ", "요철 강도" },
            new[] { "皮膚紋理與毛孔的凹凸感。0 = 沒有細紋。", "Relief of the skin texture and pores. 0 = no detail.", "肌理と毛穴の凹凸感。0 = 凹凸なし。", "피부결과 모공의 요철감. 0 = 요철 없음." },
            new[] { "套用到 lilToon 的反光", "Detail on lilToon", "lilToon の反射にも適用", "lilToon 반사에도 적용" },
            new[] { "讓 lilToon 本身的反射、MatCap、邊緣光也跟著細紋起伏。0 = 只有部位細節自己的高光有細紋。", "lilToon's own reflection, MatCap and rim light follow the detail too. 0 = only the Part Detail highlight shows the detail.", "lilToon 本来の反射・MatCap・リムライトにも凹凸を反映します。0 = 部位ディテールのハイライトだけに凹凸が出ます。", "lilToon 자체의 반사, MatCap, 림 라이트에도 요철을 반영합니다. 0 = 부위 디테일의 하이라이트에만 요철이 나타납니다." },
            new[] { "均勻密度", "Even Density", "密度を均一にする", "균일한 밀도" },
            new[] { "種類", "Kind", "種類", "종류" },
            new[] { "皮膚", "Skin", "肌", "피부" },
            new[] { "布料纖維", "Cloth Fiber", "布の繊維", "천 섬유" },
            new[] { "黑絲／絲襪", "Stockings / Nylon", "ストッキング", "스타킹" },
            new[] { "絲綢／緞面", "Silk / Satin", "シルク／サテン", "실크 / 새틴" },
            new[] { "針織／毛線", "Knit / Wool", "ニット／ウール", "니트 / 울" },
            new[] { "皮革", "Leather", "レザー", "가죽" },
            new[] { "金屬刮痕", "Brushed Metal", "ヘアライン金属", "브러시드 메탈" },
            new[] { "頭髮流線", "Hair Strand", "髪のツヤ帯", "머리카락 결" },
            new[] { "自備法線貼圖", "Your Own Normal Map", "自前のノーマルマップ", "직접 준비한 노멀 맵" },
            new[] { "大範圍起伏", "Large Detail", "大きな起伏", "큰 굴곡" },
            new[] { "切換時會換成對應的細紋貼圖、獨立高光模型與該種類的起始數值（布料與其他材質不再共用皮膚高光）。自備法線貼圖：把自己的法線貼圖放進「細紋貼圖」時使用，只取凹凸；放入後會自動切到這一項。", "Switching swaps in the matching detail texture, dedicated highlight model, and the starting values of that kind (cloth and other materials no longer share the skin highlight). Your Own Normal Map: for a normal map of your own placed in Detail Texture; only its bumps are used. Placing one there selects this automatically.", "切り替えると対応するディテールテクスチャ・専用のハイライトモデル・その種類の初期値に切り替わります（布などの材質が肌のハイライトを共用しなくなります）。自前のノーマルマップ：「凹凸テクスチャ」に自分のノーマルマップを入れるときに使います。凹凸だけを使い、入れると自動でこの項目に切り替わります。", "전환하면 해당 디테일 텍스처와 전용 하이라이트 모델, 그 종류의 시작값으로 설정됩니다(천 등의 재질이 피부 하이라이트를 공유하지 않습니다). 직접 준비한 노멀 맵: '요철 텍스처'에 자신의 노멀 맵을 넣을 때 사용합니다. 요철만 사용하며, 넣으면 자동으로 이 항목으로 바뀝니다." },
            new[] { "把同一張貼圖放大、轉個角度再疊一層，讓細紋不會看起來太規律。這一層固定跟著 UV，不受「均勻密度」控制，所以預設是 0。", "Adds the same texture once more, enlarged and turned, so the detail does not look too regular. This layer always follows the UV and is not affected by Even Density, so it is 0 by default.", "同じテクスチャを拡大し、角度を変えてもう一層重ね、模様が規則的に見えないようにします。この層は常に UV に従い、「密度を均一にする」の影響を受けないため、初期値は 0 です。", "같은 텍스처를 확대하고 각도를 바꿔 한 겹 더 겹쳐서 무늬가 너무 규칙적으로 보이지 않게 합니다. 이 층은 항상 UV를 따르며 '균일한 밀도'의 영향을 받지 않으므로 기본값은 0입니다." },
            new[] { "不管 UV 怎麼拉伸（包含形態鍵造成的拉伸），細紋在表面上都保持同樣的大小。會多讀 3 次貼圖。關閉時細紋直接跟著 UV，拉伸的地方紋路也會被拉長。", "The detail keeps the same size on the surface however the UV is stretched (blend shapes included). Costs 3 more texture reads. Off: the detail follows the UV, so it is stretched wherever the UV is.", "UV がどう伸びていても（シェイプキーによる伸びも含む）、凹凸は表面上で同じ大きさを保ちます。テクスチャの読み取りが 3 回増えます。オフでは凹凸が UV にそのまま従い、伸びた所では模様も伸びます。", "UV가 어떻게 늘어나든(셰이프 키로 인한 늘어남 포함) 요철이 표면에서 같은 크기를 유지합니다. 텍스처 읽기가 3회 늘어납니다. 끄면 요철이 UV를 그대로 따라가 늘어난 곳에서는 무늬도 늘어납니다." },
            new[] { "細紋大小 (m)", "Detail Size (m)", "凹凸の大きさ (m)", "요철 크기 (m)" },
            new[] { "一張細紋貼圖在表面上蓋住的寬度。數值越小紋路越細。", "The width one tile of the detail texture covers on the surface. Smaller = finer detail.", "凹凸テクスチャ 1 枚が表面上で覆う幅。小さいほど細かくなります。", "요철 텍스처 한 장이 표면에서 덮는 너비. 작을수록 결이 고와집니다." },
            new[] { "細紋密度", "Detail Tiling", "凹凸の細かさ", "요철 밀도" },
            new[] { "細紋貼圖在 UV 上重複的次數。數值越大紋路越細。", "How many times the detail texture repeats across the UV. Larger = finer detail.", "凹凸テクスチャが UV 上で繰り返される回数。大きいほど細かくなります。", "요철 텍스처가 UV에서 반복되는 횟수. 클수록 결이 고와집니다." },
            new[] { "高光強度", "Highlight", "ハイライトの強さ", "하이라이트 강도" },
            new[] { "光滑度", "Smoothness", "なめらかさ", "매끄러움" },
            new[] { "數值越大高光越小越亮（像出汗或上油），越小越霧面。", "Larger = a smaller, brighter highlight (sweaty or oiled); smaller = more matte.", "大きいほどハイライトが小さく明るく（汗やオイルのように）、小さいほどマットになります。", "클수록 하이라이트가 작고 밝아지며(땀이나 오일처럼), 작을수록 매트해집니다." },
            new[] { "各向異性", "Anisotropy", "異方性", "이방성" },
            new[] { "0 = 圓形高光；正值沿 U 方向拉長、負值沿 V 方向拉長（黑絲、絲綢、金屬刮痕、頭髮流線）。若方向垂直於預期可切換正負號。", "0 = isotropic highlight; positive stretches along U and negative along V (stockings, silk, brushed metal, hair strand). Flip the sign if perpendicular to your UV direction.", "0 = 等方ハイライト。正の値で U 方向、負の値で V 方向に伸びます（ストッキング、シルク、ヘアライン金属、髪のツヤ帯）。向きが逆の場合は符号を反転してください。", "0 = 원형 하이라이트. 양수는 U 방향, 음수는 V 방향으로 길어집니다(스타킹, 실크, 헤어라인 금속, 머리카락 결). 방향이 반대로 보이면 부호를 반전하세요." },
            new[] { "高光帶入底色", "Highlight Albedo Tint", "ハイライトにベース色を反映", "하이라이트 베이스 색 반영" },
            new[] { "讓高光與邊緣柔光帶入材質底色。0 = 中性白光（皮膚／皮革）；布料、絲綢、頭髮可設中段；金屬刮痕建議調高。", "Tints the highlight and sheen with the material's albedo. 0 = neutral white (skin / leather); use medium for cloth, silk, and hair; set high for brushed metal.", "ハイライトとふちの柔らかい光にベースカラーを反映します。0 = 無彩色の白（肌／革）。布・シルク・髪は中間値、ヘアライン金属は高めがおすすめです。", "하이라이트와 가장자리 광택에 베이스 색상을 반영합니다. 0 = 중성 백색(피부 / 가죽), 천·실크·머리카락은 중간값, 브러시드 메탈은 높게 설정하는 것을 권장합니다." },
            new[] { "邊緣柔光", "Sheen", "ふちの柔らかい光", "가장자리 광택" },
            new[] { "斜看皮膚時邊緣的一層淡淡反光。", "A faint reflection along the edges where the skin is seen at a grazing angle.", "肌を斜めから見たときに、ふちに出る淡い反射。", "피부를 비스듬히 볼 때 가장자리에 생기는 옅은 반사." },
            new[] { "透光感", "Scattering", "透け感", "투과감" },
            new[] { "明暗交界處的暖色，以及逆光時邊緣的透光。", "A warm tint along the shadow edge, and light showing through thin edges when backlit.", "明暗の境目の暖色と、逆光時にふちが透ける光。", "명암 경계의 따뜻한 색과, 역광일 때 가장자리로 비치는 빛." },
            new[] { "透光顏色", "Scattering Color", "透け感の色", "투과 색상" },
            new[] { "膚色斑駁", "Mottling", "色むら", "피부 얼룩" },
            new[] { "讓膚色有自然的深淺不均、小斑點與淡淡的微血管。", "Gives the skin tone natural unevenness, small spots and faint capillaries.", "肌色に自然な濃淡、小さな斑点、うっすらとした毛細血管を加えます。", "피부색에 자연스러운 농담, 작은 반점, 옅은 모세혈관을 더합니다." },
            new[] { "斑駁顏色", "Mottling Color", "色むらの色", "얼룩 색상" },
            new[] { "細紋貼圖", "Detail Texture", "凹凸テクスチャ", "요철 텍스처" },
            new[] { "RG = 法線、B = 凹陷、A = 顏色變化（低於 0.5 = 斑駁、高於 0.5 = 微血管）。留空時開啟會自動填入內附的貼圖。", "RG = normal, B = cavity, A = color variation (below 0.5 = mottling, above 0.5 = capillaries). When empty, turning Skin on fills in the texture shipped with lilMCR.", "RG = 法線、B = くぼみ、A = 色の変化（0.5 未満 = 色むら、0.5 超 = 毛細血管）。空のまま有効にすると同梱のテクスチャが自動で入ります。", "RG = 노멀, B = 오목함, A = 색 변화 (0.5 미만 = 얼룩, 0.5 초과 = 모세혈관). 비어 있으면 켤 때 동봉된 텍스처가 자동으로 들어갑니다." },
            new[] { "部位細節遮罩", "Part Detail Mask", "部位ディテールマスク", "부위 디테일 마스크" },
            new[] { "白 = 有部位細節效果、黑 = 排除（R 通道）。可用遮罩生成器製作。", "White = effect applied, black = excluded (R channel). Can be made with the Mask Generator.", "白 = 効果あり、黒 = 除外（R チャンネル）。マスクジェネレーターで作成できます。", "흰색 = 효과 있음, 검은색 = 제외 (R 채널). 마스크 생성기로 만들 수 있습니다." },
            new[] { "部位細節遮罩強度", "Part Detail Mask Amount", "部位ディテールマスクの強さ", "부위 디테일 마스크 강도" },
            new[] { "風格化", "Stylized", "スタイル", "스타일" },
            new[] { "POI風(濃)", "POI style (deep)", "POI風（濃）", "POI풍 (진함)" },
            new[] { "POI風(軟粉)", "POI style (soft pink)", "POI風（ソフトピンク）", "POI풍 (소프트 핑크)" },
            new[] { "柔和 SSAO（最高品質，每像素 32 次取樣）搭配細的接觸陰影，陰影帶粉色。粉色會套用到所有材質，要改請調「近處顏色」或把「帶入底色」調回 1。", "Soft SSAO (best quality, 32 samples per pixel) with a thin contact shadow and a pink shadow tint. The pink is applied to every material; to change it, adjust Near Color or set Albedo Tint back to 1.", "ソフト SSAO（最高品質、1ピクセルあたり32サンプル）と細い接触影、影はピンク色です。ピンク色はすべてのマテリアルに適用されます。変更するには「近くの色」を調整するか、「ベースカラーを反映」を 1 に戻してください。", "소프트 SSAO (최고 품질, 픽셀당 32 샘플)와 가는 접촉 그림자, 그림자는 분홍색입니다. 분홍색은 모든 머티리얼에 적용됩니다. 바꾸려면 '가까운 곳 색상'을 조정하거나 '베이스 색 반영'을 1로 되돌리세요." },
            new[] { "POI風(軟青)", "POI style (soft cyan)", "POI風（ソフトシアン）", "POI풍 (소프트 시안)" },
            new[] { "和「POI風(軟粉)」相同的柔和 SSAO 與細接觸陰影，陰影改為淡青色。顏色會套用到所有材質，要改請調「近處顏色」或把「帶入底色」調回 1。", "The same Soft SSAO and thin contact shadow as POI style (soft pink), with a pale cyan shadow tint. The color is applied to every material; to change it, adjust Near Color or set Albedo Tint back to 1.", "「POI風（ソフトピンク）」と同じソフト SSAO と細い接触影で、影は淡い水色です。色はすべてのマテリアルに適用されます。変更するには「近くの色」を調整するか、「ベースカラーを反映」を 1 に戻してください。", "POI풍 (소프트 핑크)와 같은 소프트 SSAO와 가는 접촉 그림자이며, 그림자는 연한 청록색입니다. 색은 모든 머티리얼에 적용됩니다. 바꾸려면 '가까운 곳 색상'을 조정하거나 '베이스 색 반영'을 1로 되돌리세요." },
            new[] { "POI風(超濃)", "POI style (extra deep)", "POI風（超濃）", "POI풍 (매우 진함)" },
            new[] { "柔和 SSAO（最高品質，每像素 32 次取樣）範圍中等、顏色為黑色，搭配較長（5 cm）的灰色接觸陰影。影子比「POI風(濃)」更長、範圍更大，背光面也會整片變暗。", "Soft SSAO (best quality, 32 samples per pixel) with a medium radius and a black tint, with a longer (5 cm) gray contact shadow. The shadow is longer and covers more than POI style (deep), and the side facing away from the light is shaded as a whole.", "ソフト SSAO（最高品質、1ピクセルあたり32サンプル）を中くらいの範囲・黒色で、長め（5 cm）の灰色の接触影と組み合わせます。「POI風（濃）」より影が長く広くかかり、光の当たらない側も全体的に暗くなります。", "소프트 SSAO (최고 품질, 픽셀당 32 샘플)를 중간 범위·검은색으로, 긴(5 cm) 회색 접촉 그림자와 함께 씁니다. POI풍 (진함)보다 그림자가 더 길고 넓게 드리우며, 빛이 닿지 않는 쪽도 전체적으로 어두워집니다." },
            new[] { "柔和 SSAO（最高品質，每像素 32 次取樣）搭配柔邊的接觸陰影。縫隙的陰影又深又窄，顏色跟著材質本身的顏色。", "Soft SSAO (best quality, 32 samples per pixel) with a soft-edged contact shadow. Crease shading is deep and narrow, in the material's own color.", "ソフト SSAO（最高品質、1ピクセルあたり32サンプル）とやわらかい縁の接触影。すき間の影は濃く細く、マテリアル自身の色になります。", "소프트 SSAO (최고 품질, 픽셀당 32 샘플)와 가장자리가 부드러운 접촉 그림자. 틈의 그림자는 진하고 좁으며 머티리얼 자체의 색을 따릅니다." },
            new[] { "柔和 SSAO（輕量）", "Soft SSAO (light)", "ソフト SSAO（軽量）", "소프트 SSAO (가벼움)" },
            new[] { "0 = 範圍內平均取樣（漸層較寬）、1 = 集中在這一點附近（縫隙較深、外圍較淡）。", "0 = samples spread evenly over the range (wider gradient), 1 = gathered near this point (deeper creases, fainter outer part).", "0 = 範囲内を均等にサンプリング（グラデーションが広い）、1 = この点の近くに集中（すき間が濃く、外側は薄い）。", "0 = 범위 안에서 고르게 샘플링 (그라데이션이 넓음), 1 = 이 점 근처에 집중 (틈이 진하고 바깥쪽은 옅음)." },
            new[] { "離面程度", "Lift off the surface", "表面からの離れ具合", "표면에서 띄우는 정도" },
            new[] { "取樣點離開表面的程度。0 = 貼著表面（彎曲的面會自己變暗）、1 = 只沿著法線方向。", "How far the sample points stay away from the surface. 0 = along the surface (curved surfaces shade themselves), 1 = only along the normal.", "サンプル点が表面から離れる度合い。0 = 表面に沿う（曲面は自分自身で暗くなる）、1 = 法線方向のみ。", "샘플 지점이 표면에서 떨어지는 정도. 0 = 표면을 따라감 (곡면은 스스로 어두워짐), 1 = 노멀 방향만." },
            new[] { "去除自我遮蔽", "Remove self-occlusion", "セルフオクルージョンの除去", "셀프 오클루전 제거" },
            new[] { "0 = 不處理：背向鏡頭轉過去的面會整片淡淡變暗（較柔和）。1 = 只有真正被擋住的地方變暗（較乾淨）。", "0 = none: surfaces turning away from the camera get a light, even shade (softer). 1 = only places that are really covered darken (cleaner).", "0 = なし：カメラから背を向けていく面が全体的にうっすら暗くなります（やわらかい）。1 = 実際に遮られている所だけが暗くなります（すっきり）。", "0 = 없음: 카메라에서 돌아서는 면이 전체적으로 옅게 어두워집니다 (부드러움). 1 = 실제로 가려진 곳만 어두워집니다 (깔끔함)." },
            new[] { "光線步進 Ray March（高負擔）", "Ray March (heavy)", "レイマーチ Ray March（高負荷）", "레이 마칭 Ray March (부하 높음)" },
            new[] { "越高越細緻、負擔越大。每個像素都自己完整計算。", "Higher = finer and heavier. Every pixel computes its full result itself.", "高いほど精細で負荷も大きくなります。各ピクセルがすべて自分で計算します。", "높을수록 정밀하고 부하도 커집니다. 모든 픽셀이 스스로 전부 계산합니다." },
            new[] { "高品質", "High", "高品質", "고품질" },
            new[] { "最輕量", "Lightest", "最軽量", "최경량" },
            new[] { "預估成本：角色像素 +40～70%（對比 lilMCR 全關）。", "Estimated cost: +40-70% on the avatar's pixels (vs. lilMCR all off).", "推定コスト：アバターのピクセル +40-70%（lilMCR 全オフ比）。", "예상 비용: 아바타 픽셀 +40-70% (lilMCR 전부 끔 대비)." },
            new[] { "預估成本：角色像素 +50～90%（對比 lilMCR 全關）。", "Estimated cost: +50-90% on the avatar's pixels (vs. lilMCR all off).", "推定コスト：アバターのピクセル +50-90%（lilMCR 全オフ比）。", "예상 비용: 아바타 픽셀 +50-90% (lilMCR 전부 끔 대비)." },
            new[] { "預估成本：角色像素 +80～140%（對比 lilMCR 全關）。", "Estimated cost: +80-140% on the avatar's pixels (vs. lilMCR all off).", "推定コスト：アバターのピクセル +80-140%（lilMCR 全オフ比）。", "예상 비용: 아바타 픽셀 +80-140% (lilMCR 전부 끔 대비)." },
            new[] { "預估成本：角色像素 +110～190%（對比 lilMCR 全關）。", "Estimated cost: +110-190% on the avatar's pixels (vs. lilMCR all off).", "推定コスト：アバターのピクセル +110-190%（lilMCR 全オフ比）。", "예상 비용: 아바타 픽셀 +110-190% (lilMCR 전부 끔 대비)." },
            new[] { "Overkill", "Overkill", "Overkill", "Overkill" },
            new[] { "預估成本：角色像素 +280～500%（對比 lilMCR 全關），PCSS 陰影貼圖另佔約 256 MB 顯示記憶體。", "Estimated cost: +280-500% on the avatar's pixels (vs. lilMCR all off); the PCSS shadow map also takes about 256 MB of video memory.", "推定コスト：アバターのピクセル +280-500%（lilMCR 全オフ比）、PCSS シャドウマップがさらに約 256 MB のビデオメモリを使用。", "예상 비용: 아바타 픽셀 +280-500% (lilMCR 전부 끔 대비), PCSS 그림자 맵이 추가로 약 256 MB의 비디오 메모리 사용." },
            new[] { "品質檔次", "Quality tier", "品質プリセット", "품질 프리셋" },
            new[] { "一鍵套用品質檔次", "One-click quality tier", "品質プリセットを一括適用", "품질 프리셋 한 번에 적용" },
            new[] { "依畫面大小調整品質", "Adapt quality to screen size", "画面サイズに応じて品質を調整", "화면 크기에 맞춰 품질 조정" },
            new[] { "減少看不出差別的採樣：Ray March 範圍在畫面上很小時減少採樣、近看時限制範圍在畫面上的大小。關閉可保留原本的品質與範圍。", "Skips samples you cannot see: fewer Ray March samples when the reach is small on screen, and a limited on-screen reach up close. Turn off to keep the full quality and reach.", "見た目に出ないサンプルを減らします：Ray March の範囲が画面上で小さいときのサンプル削減、近くで見るときの画面上の範囲制限。オフにすると元の品質と範囲のままになります。", "보이지 않는 샘플을 줄입니다: Ray March 범위가 화면에서 작을 때 샘플 감소, 가까이서 볼 때 화면상 범위 제한. 끄면 원래 품질과 범위를 유지합니다." },
            new[] { "近看時限制影子在畫面上的長度以降低負擔。關閉可保留原本的長度。", "Limits the on-screen shadow length up close to keep the cost down. Turn off to keep the full length.", "近くで見るときは影の画面上の長さを制限して負荷を抑えます。オフにすると元の長さのままになります。", "가까이서 볼 때 화면상의 그림자 길이를 제한해 부담을 줄입니다. 끄면 원래 길이를 유지합니다." },
            new[] { "濃度", "Intensity", "濃さ", "농도" },
            new[] { "範圍 (px)", "Radius (px)", "範囲 (px)", "범위 (px)" },
            new[] { "隨機抖動", "Jitter", "ジッター", "지터" },
            new[] { "品質", "Quality", "品質", "품질" },
            new[] { "低", "Low", "低", "낮음" },
            new[] { "中", "Medium", "中", "중간" },
            new[] { "高", "High", "高", "높음" },
            new[] { "極高", "Very high", "最高", "매우 높음" },
            new[] { "最低", "Lowest", "最低", "최저" },
            new[] { "最低：1 條光線、5 步，影子長時會出現分層，適合短影子或遠景。", "Lowest: 1 ray, 5 steps. Long shadows can show layers; suited to short shadows or far views.", "最低：レイ 1 本・5 ステップ。長い影では段が出ることがあり、短い影や遠景向けです。", "최저: 광선 1개, 5단계. 그림자가 길면 층이 보일 수 있어 짧은 그림자나 원경에 적합합니다." },
            new[] { "輕量", "Light", "軽量", "가벼움" },
            new[] { "標準", "Standard", "標準", "표준" },
            new[] { "標準（無 2×2）", "Standard (no 2x2)", "標準（2×2 なし）", "표준 (2×2 없음)" },
            new[] { "精細", "Fine", "精細", "정밀" },
            new[] { "最高", "Best", "最高", "최고" },
            new[] { "⚠️ 拍照用（超高負擔）", "⚠️ Photo (Very Heavy)", "⚠️ 撮影用（超高負荷）", "⚠️ 촬영용 (초고부하)" },
            new[] { "僅供靜態攝影與特寫截圖使用，會大幅增加 GPU 負擔。不建議作為日常常駐設定（VR 頭顯會自動降一檔為最高，拍照相機與桌機則全效執行）。", "For still photography and close-up screenshots only; heavily increases GPU load. Not recommended for everyday use (VR headset drops one level to Best, while photo camera and desktop run at full quality).", "静止画撮影やアップのスクリーンショット専用です。GPU 負荷が大幅に増加するため常時使用は推奨されません（VR ヘッドセットでは自動で 1 段階下の最高に下がり、撮影カメラとデスクトップではフル品質で動作します）。", "정지 사진 촬영 및 클로즈업 스크린샷 전용으로 GPU 부하가 크게 증가합니다. 일상 상시 사용은 권장하지 않습니다 (VR 헤드셋에서는 자동으로 한 단계 낮춘 최고 등급으로, 촬영 카메라와 데스크톱에서는 최대 품질로 동작합니다)." },
            new[] { "顏色", "Color", "色", "색상" },
            new[] { "合成方式", "Blend mode", "合成モード", "합성 방식" },
            new[] { "乘算", "Multiply", "乗算", "곱하기" },
            new[] { "減算", "Subtract", "減算", "빼기" },

            // ---- Sections: contact shadow -------------------------------------------------------
            new[] { "接觸陰影（固定方向）", "Contact shadow (fixed direction)", "接触影（固定方向）", "접촉 그림자 (고정 방향)" },
            new[] { "使用自己設定的光源方向，不受世界光源影響。其他玩家或物體擋在前面時也不會變黑。", "Uses a light direction you set, independent of the world's lights. Other players or objects in front do not darken it.", "自分で設定した光の向きを使い、ワールドのライトに影響されません。他のプレイヤーや物が手前にあっても黒くなりません。", "직접 정한 광원 방향을 사용하며 월드 광원의 영향을 받지 않습니다. 다른 플레이어나 물체가 앞을 가려도 검게 변하지 않습니다." },
            new[] { "方向基準", "Direction space", "方向の基準", "방향 기준" },
            new[] { "影子長度 (m)", "Shadow length (m)", "影の長さ (m)", "그림자 길이 (m)" },
            new[] { "柔和度 (度)", "Softness (degrees)", "柔らかさ (度)", "부드러움 (도)" },
            new[] { "0 = 銳利，數值越大邊緣越柔和。", "0 = sharp; higher values give softer edges.", "0 = くっきり。値が大きいほど縁が柔らかくなります。", "0 = 선명, 값이 클수록 가장자리가 부드러워집니다." },
            new[] { "忽略前方物體距離 (m)", "Ignore closer than (m)", "手前を無視する距離 (m)", "무시할 앞쪽 물체 거리 (m)" },
            new[] { "比這個距離更靠近鏡頭的物體（例如其他玩家）不會投下陰影。", "Objects closer to the camera than this (e.g. other players) do not cast the shadow.", "これよりカメラに近い物体（他のプレイヤーなど）は影を落としません。", "이 거리보다 카메라에 가까운 물체 (예: 다른 플레이어)는 그림자를 드리우지 않습니다." },
            new[] { "遮蔽物厚度 (m)", "Occluder thickness (m)", "遮蔽物の厚み (m)", "차폐물 두께 (m)" },
            new[] { "背光面排除", "Back-facing rejection", "裏向き面の除外", "역광면 제외" },
            new[] { "背光面陰影", "Back-facing shade", "裏向き面の影", "역광면 그림자" },
            new[] { "背對光源的面也加上陰影（像簡單的明暗）。", "Also shades faces turned away from the light (like simple shading).", "光源に背を向けた面にも影を付けます（簡単な陰影のように）。", "광원을 등진 면에도 그림자를 넣습니다 (간단한 명암처럼)." },
            new[] { "陰影遮罩", "Shadow mask", "影マスク", "그림자 마스크" },
            new[] { "白 = 有陰影、黑 = 無陰影（R 通道）。", "White = shadow, black = no shadow (R channel).", "白 = 影あり、黒 = 影なし（R チャンネル）。", "흰색 = 그림자 있음, 검은색 = 그림자 없음 (R 채널)." },
            new[] { "陰影遮罩強度", "Shadow mask strength", "影マスクの強さ", "그림자 마스크 강도" },
            new[] { "0 = 固定陰影顏色、1 = 帶入材質本身的底色色相，避免接觸陰影顯灰髒。", "0 = fixed shadow color, 1 = inherits the material's own albedo hue so contact shadows do not look muddy gray.", "0 = 固定の影色、1 = マテリアル自身のベース色相を反映し、接触影が濁った灰色になるのを防ぎます。", "0 = 고정 그림자 색, 1 = 머티리얼 본래의 베이스 색상을 반영해 접촉 그림자가 탁한 회색이 되는 것을 방지합니다." },
            new[] { "陰影邊緣飽和色", "Edge saturation tint", "影の縁の高彩度ベース色", "경계 고채도 베이스 색" },
            new[] { "在柔和接觸陰影的半影邊緣帶入高飽和底色（需配合柔和度），讓影子落點邊緣貼合物件本身顏色。0 = 關閉。", "Applies a high-saturation albedo hue to the soft contact shadow penumbra edge (requires Softness > 0) so the shadow edge stays true to the receiver surface color. 0 = off.", "ソフトな接触影の半影エッジに高彩度のベースカラーを反映し（柔らかさ > 0 が必要）、影の落ち際をオブジェクト本来の色になじませます。0 = オフ。", "부드러운 접촉 그림자의 반영 경계에 고채도 베이스 색상을 반영해(부드러움 > 0 필요) 그림자 경계가 오브젝트 본래 색상에 어울리게 합니다. 0 = 끔." },

            // ---- Sections: occlusion and options ------------------------------------------------
            new[] { "同時會在角色底下建立 lilMCR/lilMCR_DepthSource（讓 Unity 產生深度貼圖用的光源，已經有就不會重複建立）。", "lilMCR/lilMCR_DepthSource (a light that makes Unity render the depth texture) is also created under the avatar (not twice).", "アバターの下に lilMCR/lilMCR_DepthSource（Unity に深度テクスチャを描画させるライト）も作成します（すでにある場合は作成しません）。", "아바타 아래에 lilMCR/lilMCR_DepthSource (Unity가 깊이 텍스처를 만들게 하는 라이트)도 함께 생성합니다 (이미 있으면 중복 생성하지 않음)." },
            new[] { "已把 lilMCR_DepthSource（產生深度貼圖用的光源）加到角色底下。", "Added lilMCR_DepthSource (the light that enables the depth texture) under the avatar.", "lilMCR_DepthSource（深度テクスチャ用のライト）をアバターの下に追加しました。", "lilMCR_DepthSource (깊이 텍스처용 라이트)를 아바타 아래에 추가했습니다." },
            new[] { "遮蔽與接觸陰影的總強度。", "Overall strength of occlusion and contact shadow.", "遮蔽と接触影の全体の強さ。", "차폐와 접촉 그림자의 전체 강도입니다." },
            new[] { "最低亮度", "Floor brightness", "最低の明るさ", "최저 밝기" },
            new[] { "不會比原本顏色的這個比例更暗（0.25 = 最暗到原本的 25%）。避免角色變全黑。", "Never darker than this fraction of the original color (0.25 = down to 25%). Keeps the avatar from turning black.", "元の色のこの割合より暗くなりません（0.25 = 元の 25% まで）。アバターが真っ黒になるのを防ぎます。", "원래 색의 이 비율보다 어두워지지 않습니다 (0.25 = 최대 원래의 25%까지). 아바타가 새까맣게 되는 것을 막습니다." },
            new[] { "法線平滑", "Normal smoothing", "法線の平滑化", "노멀 스무딩" },
            new[] { "距離淡出 (m)", "Distance fade (m)", "距離フェード (m)", "거리 페이드 (m)" },
            new[] { "開始", "Start", "開始", "시작" },
            new[] { "結束", "End", "終了", "끝" },
            new[] { "從「開始」到「結束」之間效果逐漸消失。結束 ≤ 開始 = 不淡出。", "The effect fades out between Start and End. End ≤ Start = no fade.", "「開始」から「終了」の間で効果が消えていきます。終了 ≤ 開始 = フェードなし。", "\"시작\"부터 \"끝\" 사이에서 효과가 점점 사라집니다. 끝 ≤ 시작 = 페이드 없음." },
            new[] { "半透明時避開被遮住的部分", "Transparent: skip covered parts", "半透明時は隠れた部分を除外", "반투명일 때 가려진 부분 제외" },
            new[] { "半透明材質：被不透明物體擋住的地方不加遮蔽與接觸陰影。", "Transparent materials: no occlusion or contact shadow where an opaque object covers the surface.", "半透明マテリアル：不透明な物体に隠れた部分には遮蔽と接触影を付けません。", "반투명 머티리얼: 불투명한 물체에 가려진 곳에는 차폐와 접촉 그림자를 넣지 않습니다." },
            new[] { "半透明陰影門檻", "Transparent shadow threshold", "半透明の影しきい値", "반투명 그림자 임계값" },
            new[] { "半透明材質寫入深度（產生 AO／接觸影）的透明度門檻。低於此值不產生陰影，高於此值以抖動漸進過渡到完全不透明；1 = 僅完全不透明部分產生陰影。", "Alpha threshold for transparent materials to cast AO / contact shadows. Below this value no shadow is cast; above it coverage ramps smoothly to opaque via dithering; 1 = opaque parts only.", "半透明マテリアルが深度を書き込む（AO／接触影を落とす）透明度のしきい値。この値未満は影を落とさず、超えるとディザで不透明まで滑らかに移行します。1 = 完全不透明部分のみ。", "반투명 머티리얼이 깊이를 기록(AO / 접촉 그림자 생성)하는 투명도 임계값. 이 값 미만은 그림자를 만들지 않고, 이상부터는 디더로 불투명까지 부드럽게 전환됩니다. 1 = 완전 불투명 부분만." },
            new[] { "遮蔽（環境光遮蔽）", "Occlusion (ambient occlusion)", "遮蔽（アンビエントオクルージョン）", "차폐 (앰비언트 오클루전)" },
            new[] { "對比", "Contrast", "コントラスト", "대비" },
            new[] { "-1 = 淡的遮蔽也明顯、0 = 不變、1 = 淡的更淡、濃的更濃。", "-1 = faint occlusion stands out, 0 = unchanged, 1 = faint gets fainter and strong gets stronger.", "-1 = 薄い遮蔽も目立つ、0 = そのまま、1 = 薄い所はより薄く、濃い所はより濃く。", "-1 = 옅은 차폐도 뚜렷하게, 0 = 그대로, 1 = 옅은 것은 더 옅게, 진한 것은 더 진하게." },
            new[] { "範圍 (m)", "Reach (m)", "範囲 (m)", "범위 (m)" },
            new[] { "多遠的遮蔽物會影響這一點。", "How far away an occluder can still affect a point.", "どのくらい離れた遮蔽物まで影響するか。", "얼마나 떨어진 차폐물까지 이 지점에 영향을 주는지." },
            new[] { "集中度", "Focus", "集中度", "집중도" },
            new[] { "0 = 遠處的遮蔽物也有影響、1 = 只有很近的縫隙變暗。", "0 = far occluders count too, 1 = only the closest crevices darken.", "0 = 遠くの遮蔽物も影響、1 = ごく近い隙間だけが暗くなります。", "0 = 먼 차폐물도 영향, 1 = 아주 가까운 틈만 어두워짐." },
            new[] { "柔和度", "Softness", "柔らかさ", "부드러움" },
            new[] { "越大雜訊越少、邊緣越柔和；0 = 最銳利。", "Higher = less noise and softer edges; 0 = sharpest.", "大きいほどノイズが減り縁が柔らかくなります。0 = 最もくっきり。", "클수록 노이즈가 적고 가장자리가 부드러워집니다. 0 = 가장 선명." },
            new[] { "角度範圍 (度)", "Angle (degrees)", "角度範囲 (度)", "각도 범위 (도)" },
            new[] { "只看法線周圍這個角度內的遮蔽。", "Only looks for occluders within this angle around the normal.", "法線の周りのこの角度内の遮蔽だけを見ます。", "노멀 주변 이 각도 안의 차폐만 봅니다." },
            new[] { "範圍單位", "Reach unit", "範囲の単位", "범위 단위" },
            new[] { "公尺（固定大小）", "Meters (fixed size)", "メートル（固定サイズ）", "미터 (고정 크기)" },
            new[] { "畫面（跟隨縮放）", "Screen (follows zoom)", "画面（ズームに追従）", "화면 (줌 추종)" },
            new[] { "畫面：鏡頭拉近（FOV 變小）時範圍跟著放大，在畫面上看起來一樣大。", "Screen: when the camera zooms in (smaller FOV) the reach grows so it looks the same size on screen.", "画面：カメラをズーム（FOV を小さく）すると範囲も大きくなり、画面上で同じ大きさに見えます。", "화면: 카메라를 당겨 (FOV가 작아지면) 범위도 커져서 화면에서 같은 크기로 보입니다." },
            new[] { "近處顏色", "Near color", "近くの色", "가까운 곳 색상" },
            new[] { "遠處顏色", "Far color", "遠くの色", "먼 곳 색상" },
            new[] { "遮蔽物離得越遠，顏色越接近這個。", "The farther the occluder, the closer the color gets to this.", "遮蔽物が遠いほど、この色に近づきます。", "차폐물이 멀수록 색이 이 색에 가까워집니다." },
            new[] { "帶入底色", "Albedo tint", "ベースカラーを反映", "베이스 색 반영" },
            new[] { "遮蔽的顏色帶上材質本身的顏色（像縫隙裡的反光），避免變灰。", "Tints the occlusion with the material's own color (like light bouncing in a crease) so it does not turn gray.", "遮蔽の色にマテリアル自体の色を乗せ（隙間での照り返しのように）、灰色になるのを防ぎます。", "차폐 색에 머티리얼 자체의 색을 입혀 (틈 안의 반사광처럼) 회색이 되지 않게 합니다." },
            new[] { "遮蔽反射", "Occlude reflections", "反射を遮蔽", "반사 차폐" },
            new[] { "遮蔽處額外減弱反射、MatCap、邊緣光、亮片。", "Also reduces reflection, MatCap, rim light and glitter in occluded areas.", "遮蔽された部分の反射・MatCap・リムライト・ラメをさらに弱めます。", "차폐된 곳에서 반사, MatCap, 림 라이트, 반짝임을 추가로 줄입니다." },
            new[] { "遮蔽遮罩", "Occlusion mask", "遮蔽マスク", "차폐 마스크" },
            new[] { "白 = 有遮蔽、黑 = 無遮蔽（R 通道）。", "White = occlusion, black = no occlusion (R channel).", "白 = 遮蔽あり、黒 = 遮蔽なし（R チャンネル）。", "흰색 = 차폐 있음, 검은색 = 차폐 없음 (R 채널)." },
            new[] { "遮蔽遮罩強度", "Occlusion mask strength", "遮蔽マスクの強さ", "차폐 마스크 강도" },
            new[] { "反轉遮蔽遮罩", "Invert occlusion mask", "遮蔽マスクを反転", "차폐 마스크 반전" },
            new[] { "起點偏移 (m)", "Start offset (m)", "開始位置のオフセット (m)", "시작점 오프셋 (m)" },
            new[] { "法線", "Normal", "法線", "노멀" },
            new[] { "出現一格一格的自我陰影時稍微加大。", "Raise slightly if blocky self-shadowing appears.", "ブロック状の自己影が出るときは少し上げてください。", "계단 모양의 자기 그림자가 보이면 조금 키우세요." },

            new[] { "深度", "Depth", "深度", "깊이" },

            // ---- lilToon setting ----------------------------------------------------------------

            // ---- Material Inspector -------------------------------------------------------------
            new[] { "把這個區塊恢復成預設值", "Reset this section to defaults", "このセクションを既定値に戻す", "이 섹션을 기본값으로 되돌리기" },
            new[] { "全部重置為預設值", "Reset all to defaults", "すべて既定値に戻す", "모두 기본값으로 초기화" },
            new[] { "全部重置為預設值（連遮罩貼圖一起）", "Reset all to defaults (including mask textures)", "すべて既定値に戻す（マスクテクスチャも含む）", "모두 기본값으로 초기화 (마스크 텍스처 포함)" },
            new[] { "複製設定", "Copy settings", "設定をコピー", "설정 복사" },
            new[] { "貼上設定", "Paste settings", "設定を貼り付け", "설정 붙여넣기" },
            new[] { "重新偵測角色方向（從場景）", "Re-detect avatar direction (from the scene)", "アバターの向きを再検出（シーンから）", "아바타 방향 다시 감지 (씬에서)" },
            new[] { "開啟批次設定視窗", "Open Batch Settings", "一括設定ウィンドウを開く", "일괄 설정 창 열기" },
            new[] { "在目前開啟的場景中找不到使用這個材質的角色。\n請先把角色放進場景再執行。", "No avatar using this material was found in the open scenes.\nPut the avatar in the scene first.", "開いているシーンに、このマテリアルを使うアバターが見つかりません。\n先にアバターをシーンに置いてから実行してください。", "열려 있는 씬에서 이 머티리얼을 사용하는 아바타를 찾을 수 없습니다.\n먼저 아바타를 씬에 넣은 뒤 실행하세요." },

            // ---- Batch Settings -----------------------------------------------------------------
            new[] { "lilMCR 批次設定", "lilMCR Batch Settings", "lilMCR 一括設定", "lilMCR 일괄 설정" },
            new[] { "要修改哪些材質", "Which materials", "対象のマテリアル", "수정할 머티리얼" },
            new[] { "使用轉換資料夾（{0}）", "Use the converted folder ({0})", "変換フォルダを使う（{0}）", "변환 폴더 사용 ({0})" },
            new[] { "Assets 內所有使用 lilMCR 著色器的材質。", "Every material in Assets that uses a lilMCR shader.", "Assets 内で lilMCR シェーダーを使うすべてのマテリアル。", "Assets 안에서 lilMCR 셰이더를 사용하는 모든 머티리얼." },
            new[] { "找到 {0} 個 lilMCR 材質（{1} 個會被修改）", "{0} lilMCR material(s) found ({1} will be changed)", "lilMCR マテリアル {0} 個（変更対象 {1} 個）", "lilMCR 머티리얼 {0}개 발견 ({1}개 수정됨)" },
            new[] { "全部材質重置為預設值", "Reset all materials to defaults", "全マテリアルを既定値に戻す", "모든 머티리얼을 기본값으로 초기화" },
            new[] { "重新偵測角色方向", "Re-detect avatar direction", "アバターの向きを再検出", "아바타 방향 다시 감지" },
            new[] { "{0} 個材質的 lilMCR 設定全部恢復成預設值？\n（影子方向的角色軸會保留，可用 Ctrl+Z 復原）", "Reset all lilMCR settings of {0} material(s) to the defaults?\n(The avatar axis for the shadow direction is kept. Ctrl+Z to undo.)", "{0} 個のマテリアルの lilMCR 設定をすべて既定値に戻しますか？\n（影の向き用のアバター軸は保持されます。Ctrl+Z で元に戻せます）", "머티리얼 {0}개의 lilMCR 설정을 모두 기본값으로 되돌릴까요?\n(그림자 방향의 아바타 축은 유지되며 Ctrl+Z로 되돌릴 수 있습니다)" },
            new[] { "{0} 個材質已重置為預設值。", "{0} material(s) reset to the defaults.", "{0} 個のマテリアルを既定値に戻しました。", "머티리얼 {0}개를 기본값으로 초기화했습니다." },
            new[] { "已重新偵測 {0} 個材質的角色方向。", "Re-detected the avatar direction of {0} material(s).", "{0} 個のマテリアルのアバターの向きを再検出しました。", "머티리얼 {0}개의 아바타 방향을 다시 감지했습니다." },

            // ---- Avatar Converter ---------------------------------------------------------------
            new[] { "lilMCR 角色轉換", "lilMCR Avatar Converter", "lilMCR アバター変換", "lilMCR 아바타 변환" },
            new[] { "把角色拖進來，選好影子方向，按一下就完成。", "Drop the avatar in, pick the shadow direction, press one button.", "アバターを入れて、影の向きを選び、ボタンを押すだけ。", "아바타를 넣고 그림자 방향을 고른 뒤 버튼 한 번이면 끝납니다." },
            new[] { "把角色拖進來，選好模式與影子方向，按一下就完成。", "Drop the avatar in, choose the mode and shadow direction, and press one button.", "アバターを入れて、モードと影の向きを選び、ボタンを押すだけ。", "아바타를 넣고 모드와 그림자 방향을 고른 뒤 버튼 한 번이면 끝납니다." },
            new[] { "找不到 lilMCR 著色器（{0}）。\n請確認 lilToon 已安裝，且著色器資料夾裡的 .lilcontainer 檔案完整。", "lilMCR shader not found ({0}).\nCheck that lilToon is installed and that the .lilcontainer files in the shader folder are complete.", "lilMCR シェーダーが見つかりません（{0}）。\nlilToon がインストールされていること、シェーダーフォルダの .lilcontainer ファイルが揃っていることを確認してください。", "lilMCR 셰이더를 찾을 수 없습니다 ({0}).\nlilToon이 설치되어 있고 셰이더 폴더의 .lilcontainer 파일이 모두 있는지 확인하세요." },
            new[] { "從 Hierarchy 拖曳角色到上方欄位。", "Drag the avatar from the Hierarchy into the field above.", "Hierarchy からアバターを上の欄にドラッグしてください。", "Hierarchy에서 아바타를 위 칸으로 드래그하세요." },
            new[] { "影子方向", "Shadow direction", "影の向き", "그림자 방향" },
            new[] { "轉換", "Convert", "変換", "변환" },
            new[] { "開始轉換（{0} 個材質）", "Convert ({0} material(s))", "変換する（{0} 個のマテリアル）", "변환 시작 (머티리얼 {0}개)" },
            new[] { "開始轉換", "Convert", "変換する", "변환 시작" },
            new[] { "轉換後的材質存放在 {0}/<角色名稱>，原本的材質不會被修改。可用 Ctrl+Z 復原。", "Converted materials are saved to {0}/<avatar name>. The original materials are not modified. Ctrl+Z to undo.", "変換後のマテリアルは {0}/<アバター名> に保存されます。元のマテリアルは変更されません。Ctrl+Z で元に戻せます。", "변환된 머티리얼은 {0}/<아바타 이름>에 저장되며 원래 머티리얼은 수정되지 않습니다. Ctrl+Z로 되돌릴 수 있습니다." },
            new[] { "還原", "Restore", "元に戻す", "복원" },
            new[] { "換回原本的材質（{0} 個）", "Restore the original materials ({0})", "元のマテリアルに戻す（{0} 個）", "원래 머티리얼로 되돌리기 ({0}개)" },
            new[] { "換回原本的材質", "Restore the original materials", "元のマテリアルに戻す", "원래 머티리얼로 되돌리기" },
            new[] { "同時移除 lilMCR_DepthSource、光照調節器和世界落影", "Also remove depth light, Light Adjuster and World Shadow", "lilMCR_DepthSource・ライト調整・World Shadow も削除する", "lilMCR_DepthSource, 라이트 조절기, 월드 그림자도 함께 제거" },
            new[] { "只會換回角色上的材質，轉換產生的材質檔不會刪除。可用 Ctrl+Z 復原。", "Only the materials on the avatar are swapped back; the converted material files are not deleted. Ctrl+Z undoes it.", "アバターのマテリアルを戻すだけで、変換で作成したマテリアルファイルは削除されません。Ctrl+Z で元に戻せます。", "아바타의 머티리얼만 되돌리며, 변환으로 만든 머티리얼 파일은 삭제하지 않습니다. Ctrl+Z로 되돌릴 수 있습니다." },
            new[] { "有 {0} 個 lilMCR 材質找不到原本的材質（原本的材質已被刪除或改名，或本來就是 lilMCR 材質），會保持不變。", "{0} lilMCR material(s) have no original to go back to (the original was deleted or renamed, or it was a lilMCR material from the start) and stay as they are.", "{0} 個の lilMCR マテリアルは元のマテリアルが見つからないため（削除・名前変更済み、または最初から lilMCR マテリアル）、そのままになります。", "lilMCR 머티리얼 {0}개는 원래 머티리얼을 찾을 수 없어 (원래 머티리얼이 삭제되었거나 이름이 바뀌었거나, 처음부터 lilMCR 머티리얼) 그대로 둡니다." },
            new[] { "已換回 {0} 個原本的材質。", "Restored {0} original material(s).", "{0} 個のマテリアルを元に戻しました。", "원래 머티리얼 {0}개로 되돌렸습니다." },
            new[] { "已移除 lilMCR_DepthSource。", "lilMCR_DepthSource removed.", "lilMCR_DepthSource を削除しました。", "lilMCR_DepthSource를 제거했습니다." },
            new[] { "已移除光照調節器。", "Light Adjuster removed.", "ライト調整を削除しました。", "라이트 조절기를 제거했습니다." },
            new[] { "已移除世界落影。", "World Shadow removed.", "ワールド影を削除しました。", "월드 그림자를 제거했습니다." },
            new[] { "開啟批次設定（一次調整全部材質）", "Open Batch Settings (adjust all materials at once)", "一括設定を開く（全マテリアルをまとめて調整）", "일괄 설정 열기 (모든 머티리얼을 한 번에 조정)" },
            new[] { "轉換 {0}", "Convert {0}", "変換 {0}", "변환 {0}" },
            new[] { "重置 {0}", "Reset {0}", "リセット {0}", "초기화 {0}" },
            new[] { "不支援 {0}", "Unsupported {0}", "非対応 {0}", "미지원 {0}" },
            new[] { "「重置」= 已經是 lilMCR 的材質，設定會恢復成預設值並套用下面的影子方向（遮罩貼圖會保留）。", "\"Reset\" = already lilMCR: its settings go back to the defaults with the shadow direction below (mask textures are kept).", "「リセット」= すでに lilMCR のマテリアル。設定を既定値に戻し、下の影の向きを適用します（マスクテクスチャは保持されます）。", "\"초기화\" = 이미 lilMCR인 머티리얼은 설정을 기본값으로 되돌리고 아래의 그림자 방향을 적용합니다 (마스크 텍스처는 유지됩니다)." },
            new[] { "材質清單（{0}）", "Materials ({0})", "マテリアル一覧（{0}）", "머티리얼 목록 ({0})" },
            new[] { "略過", "Skip", "スキップ", "건너뜀" },
            new[] { "除外", "Excluded", "除外", "제외" },
            new[] { "設為除外", "Exclude", "除外する", "제외하기" },
            new[] { "取消除外", "Include", "除外を解除", "제외 해제" },
            new[] { "除外 {0}", "Excluded {0}", "除外 {0}", "제외 {0}" },
            new[] { "除外的材質（{0}）", "Excluded materials ({0})", "除外するマテリアル（{0}）", "제외할 머티리얼 ({0})" },
            new[] { "除外的材質不會被轉換，也不會被重置或改動，維持現在的樣子。換成另一個角色時清單會清空。", "Excluded materials are not converted, reset or changed in any way: they stay exactly as they are. The list is emptied when another avatar is put in.", "除外したマテリアルは変換もリセットも変更もされず、現在の状態のまま残ります。別のアバターを入れるとリストは空になります。", "제외한 머티리얼은 변환, 초기화, 변경되지 않고 현재 상태 그대로 유지됩니다. 다른 아바타를 넣으면 목록이 비워집니다." },
            new[] { "把材質拖到這裡，或直接拖入物件（可以是整個母級）：底下用到的材質會全部加入", "Drop materials here, or drop an object (a whole parent is fine): every material used under it is added", "ここにマテリアルをドロップ、またはオブジェクト（親ごとでも可）をドロップ：その下で使われているマテリアルがすべて追加されます", "여기에 머티리얼을 드롭하거나 오브젝트(부모 전체도 가능)를 드롭하세요: 그 아래에서 사용 중인 머티리얼이 모두 추가됩니다" },
            new[] { "加入目前選取的物件", "Add the selected objects", "選択中のオブジェクトを追加", "선택한 오브젝트 추가" },
            new[] { "全部取消", "Clear all", "すべて解除", "모두 해제" },
            new[] { "找不到材質。請拖入材質，或底下有 Renderer 的物件。", "No material found. Drop a material, or an object with renderers under it.", "マテリアルが見つかりません。マテリアル、または Renderer を含むオブジェクトをドロップしてください。", "머티리얼을 찾을 수 없습니다. 머티리얼 또는 Renderer가 있는 오브젝트를 드롭하세요." },
            new[] { "找到 {0} 個材質，新加入 {1} 個。", "Found {0} materials, {1} newly added.", "{0} 個のマテリアルが見つかり、{1} 個を新しく追加しました。", "머티리얼 {0}개를 찾았고, {1}개를 새로 추가했습니다." },
            new[] { "這個角色沒有使用", "Not used by this avatar", "このアバターでは未使用", "이 아바타에서 미사용" },
            new[] { "除外  {0} : 未變更", "Excluded  {0} : unchanged", "除外  {0} : 変更なし", "제외  {0} : 변경 없음" },
            new[] { "除外的 {0} 個材質沒有變更。", "{0} excluded materials were left unchanged.", "除外した {0} 個のマテリアルは変更していません。", "제외한 머티리얼 {0}개는 변경하지 않았습니다." },
            new[] { "找不到轉換目標：{0}（.lilcontainer 可能被刪除）", "Conversion target not found: {0} (the .lilcontainer may have been deleted)", "変換先が見つかりません：{0}（.lilcontainer が削除された可能性があります）", "변환 대상을 찾을 수 없습니다: {0} (.lilcontainer가 삭제되었을 수 있음)" },
            new[] { "沒有對應版本的 lilToon 著色器（[Optional] 系列或其他客製著色器）：{0}", "lilToon shader without a matching variant ([Optional] series or another custom shader): {0}", "対応する版がない lilToon シェーダー（[Optional] 系や他のカスタムシェーダー）：{0}", "대응하는 버전이 없는 lilToon 셰이더 ([Optional] 계열 또는 다른 커스텀 셰이더): {0}" },
            new[] { "不支援的著色器：{0}", "Unsupported shader: {0}", "非対応のシェーダー：{0}", "지원하지 않는 셰이더: {0}" },
            new[] { "轉換  {0} : {1} → {2}", "Convert  {0} : {1} → {2}", "変換  {0} : {1} → {2}", "변환  {0} : {1} → {2}" },
            new[] { "重置  {0}", "Reset  {0}", "リセット  {0}", "초기화  {0}" },
            new[] { "重置  {0} : 其他角色也在使用，已為這個角色建立副本（原材質未變更）", "Reset  {0} : also used by another avatar; this avatar got its own copy (the original is unchanged)", "リセット  {0} : 他のアバターも使用しているため、このアバター用の複製を作成しました（元のマテリアルは変更なし）", "초기화  {0} : 다른 아바타도 사용 중이라 이 아바타용 복제본을 만들었습니다 (원본 머티리얼은 변경 없음)" },
            new[] { "失敗  {0} : 其他角色也在使用這個材質，但無法為這個角色建立副本，保持原樣。", "Failed  {0} : another avatar also uses this material, but a copy for this avatar could not be made; left as it is.", "失敗  {0} : 他のアバターもこのマテリアルを使用していますが、このアバター用の複製を作成できません。そのままにします。", "실패  {0} : 다른 아바타도 이 머티리얼을 사용하지만 이 아바타용 복제본을 만들 수 없습니다. 그대로 둡니다." },
            new[] { "注意  {0} : 這個動畫也被其他角色使用（或是唯讀），仍會切換回共用的原材質。", "Note  {0} : this animation is also used by another avatar (or is read-only), so it still switches to the shared original material.", "注意  {0} : このアニメーションは他のアバターも使用している（または読み取り専用）ため、共有の元マテリアルに切り替わります。", "주의  {0} : 이 애니메이션은 다른 아바타도 사용 중이거나 읽기 전용이라 여전히 공유 원본 머티리얼로 전환됩니다." },
            new[] { "注意  {0} : 這個動畫也被其他角色使用（或是唯讀），仍會切換回轉換後的材質。", "Note  {0} : this animation is also used by another avatar (or is read-only), so it still switches to the converted material.", "注意  {0} : このアニメーションは他のアバターも使用している（または読み取り専用）ため、変換後のマテリアルに切り替わります。", "주의  {0} : 이 애니메이션은 다른 아바타도 사용 중이거나 읽기 전용이라 여전히 변환된 머티리얼로 전환됩니다." },
            new[] { "略過  {0} : {1}", "Skip  {0} : {1}", "スキップ  {0} : {1}", "건너뜀  {0} : {1}" },
            new[] { "失敗  {0} : 無法複製這個材質（材質資產可能已損壞，例如找不到父材質的 Material Variant），保持原樣。", "Failed  {0} : this material could not be copied (the asset may be broken, e.g. a Material Variant whose parent is missing); left as it is.", "失敗  {0} : このマテリアルを複製できません（親マテリアルが見つからない Material Variant など、アセットが壊れている可能性があります）。そのままにします。", "실패  {0} : 이 머티리얼을 복제할 수 없습니다 (부모 머티리얼이 없는 Material Variant 등 에셋이 손상되었을 수 있음). 그대로 둡니다." },
            new[] { "有 {0} 個材質無法複製，已保持原樣（材質資產可能已損壞，例如找不到父材質的 Material Variant）。", "{0} material(s) could not be copied and were left as they are (the asset may be broken, e.g. a Material Variant whose parent is missing).", "{0} 個のマテリアルを複製できなかったため、そのままにしました（親マテリアルが見つからない Material Variant など、アセットが壊れている可能性があります）。", "머티리얼 {0}개를 복제할 수 없어 그대로 두었습니다 (부모 머티리얼이 없는 Material Variant 등 에셋이 손상되었을 수 있음)." },
            new[] { "完成！轉換 {0}、重置 {1}、略過 {2}。", "Done! Converted {0}, reset {1}, skipped {2}.", "完了！変換 {0}、リセット {1}、スキップ {2}。", "완료! 변환 {0}, 초기화 {1}, 건너뜀 {2}." },
            new[] { "詳細內容已輸出到 Console。", "Details were written to the Console.", "詳細は Console に出力しました。", "자세한 내용은 Console에 출력했습니다." },
            new[] { "注意  {0} 被多個不同骨骼空間的 Renderer 共用（{1} / {2}），「跟隨角色」方向以 {1} 為準。", "Note  {0} is shared by renderers in different bone spaces ({1} / {2}); the \"Follow avatar\" direction uses {1}.", "注意  {0} は異なるボーン空間の Renderer で共有されています（{1} / {2}）。「アバター基準」の向きは {1} が基準になります。", "주의  {0}은(는) 서로 다른 본 공간의 Renderer가 공유합니다 ({1} / {2}). \"아바타 추종\" 방향은 {1} 기준입니다." },
            new[] { "一次修改所有已轉換材質的設定。改動會立刻套用到全部目標材質。", "Change the settings of many converted materials at once. Every change is applied to all target materials immediately.", "変換済みマテリアルの設定をまとめて変更します。変更はすぐにすべての対象マテリアルへ適用されます。", "변환된 머티리얼의 설정을 한 번에 바꿉니다. 변경 사항은 모든 대상 머티리얼에 즉시 적용됩니다." },
            new[] { "修改設定（立即套用）", "Change settings (applied immediately)", "設定を変更（即時適用）", "설정 변경 (즉시 적용)" },
            new[] { "沒有要修改的材質。請先在上面選擇角色、資料夾或整個專案。", "No materials to change. Pick an avatar, a folder or the whole project above first.", "変更するマテリアルがありません。上でアバター、フォルダー、またはプロジェクト全体を選んでください。", "수정할 머티리얼이 없습니다. 먼저 위에서 아바타, 폴더 또는 프로젝트 전체를 선택하세요." },
            new[] { "顯示的是第一個材質的數值；顯示「—」的項目代表各材質的數值不同，修改後會統一。", "Values shown are from the first material. Rows shown as \"—\" differ between materials; changing them makes them all the same.", "表示されているのは最初のマテリアルの値です。「—」の項目はマテリアルごとに値が異なり、変更すると統一されます。", "첫 번째 머티리얼의 값이 표시됩니다. \"—\"로 표시된 항목은 머티리얼마다 값이 다르며, 수정하면 하나로 통일됩니다." },
            new[] { "套用這個材質的全部設定", "Apply all settings from this material", "このマテリアルの設定をすべて適用", "이 머티리얼의 설정을 모두 적용" },
            new[] { "「{0}」已套用到 {1} 個材質。（可用 Ctrl+Z 復原）", "\"{0}\" applied to {1} materials. (Ctrl+Z to undo)", "「{0}」を {1} 個のマテリアルに適用しました。（Ctrl+Z で元に戻せます）", "\"{0}\"을(를) 머티리얼 {1}개에 적용했습니다. (Ctrl+Z로 되돌리기)" },
            new[] { "把「{0}」的全部 lilMCR 設定套用到 {1} 個材質？\n（影子方向的角色軸會保留，可用 Ctrl+Z 復原）", "Apply all lilMCR settings of \"{0}\" to {1} materials?\n(The avatar axis used by the shadow direction is kept. Ctrl+Z to undo.)", "「{0}」の lilMCR 設定をすべて {1} 個のマテリアルに適用しますか？\n（影の方向用のアバター軸は保持されます。Ctrl+Z で元に戻せます）", "\"{0}\"의 lilMCR 설정을 모두 머티리얼 {1}개에 적용할까요?\n(그림자 방향의 아바타 축은 유지되며 Ctrl+Z로 되돌릴 수 있습니다)" },
            new[] { "已把「{0}」的設定套用到 {1} 個材質。（可用 Ctrl+Z 復原）", "Applied the settings of \"{0}\" to {1} materials. (Ctrl+Z to undo)", "「{0}」の設定を {1} 個のマテリアルに適用しました。（Ctrl+Z で元に戻せます）", "\"{0}\"의 설정을 머티리얼 {1}개에 적용했습니다. (Ctrl+Z로 되돌리기)" },
            new[] { "加入光照調節器（Modular Avatar 選單）", "Add the Light Adjuster (Modular Avatar menu)", "ライト調整（Modular Avatar メニュー）を追加", "라이트 조절기 추가 (Modular Avatar 메뉴)" },
            new[] { "僅更新選單（不重新轉換材質）", "Update Menu Only (No Material Re-conversion)", "メニューのみ更新（マテリアル再変換なし）", "메뉴만 업데이트 (머티리얼 재변환 없음)" },
            new[] { "僅加入選單（不轉換材質）", "Add Menu Only (No Material Conversion)", "メニューのみ追加（マテリアル変換なし）", "메뉴만 추가 (머티리얼 변환 없음)" },
            new[] { "僅依上方勾選項目建立或更新所選角色的 Modular Avatar 選單，不會修改或重新轉換材質（支援 Ctrl+Z 復原）。", "Only creates or updates the selected avatar's Modular Avatar menu from the items checked above. Materials are not modified or converted again (Ctrl+Z to undo).", "上でチェックした項目に合わせて、選択中のアバターの Modular Avatar メニューだけを作成・更新します。マテリアルの変更や再変換は行いません（Ctrl+Z で元に戻せます）。", "위에서 선택한 항목에 맞춰 선택한 아바타의 Modular Avatar 메뉴만 만들거나 업데이트합니다. 머티리얼은 수정하거나 다시 변환하지 않습니다 (Ctrl+Z로 되돌릴 수 있습니다)." },
            new[] { "需要 Modular Avatar 才能使用光照調節器。", "The Light Adjuster needs Modular Avatar.", "ライト調整には Modular Avatar が必要です。", "라이트 조절기를 사용하려면 Modular Avatar가 필요합니다." },
            new[] { "lilMCR 總開關", "lilMCR on / off", "lilMCR オン／オフ", "lilMCR 전체 스위치" },
            new[] { "亮度", "Brightness", "明るさ", "밝기" },
            new[] { "固定亮度", "Fixed Brightness", "明るさ固定", "밝기 고정" },
            new[] { "光源顏色影響", "Light Color Influence", "光の色の影響", "광원 색 영향" },
            new[] { "色溫", "Color Temperature", "色温度", "색온도" },
            new[] { "彩度", "Saturation", "彩度", "채도" },
            new[] { "固定方向強度", "Custom Light Direction", "固定方向の強さ", "고정 방향 강도" },
            new[] { "陰影方向", "Shadow direction", "影の方向", "그림자 방향" },
            new[] { "固定陰影方向", "Custom Shadow Direction", "影の方向を固定", "그림자 방향 고정" },
            new[] { "鎖定世界方向", "Lock to World", "ワールドに固定", "월드 방향 고정" },
            new[] { "左右", "Left / Right", "左右", "좌우" },
            new[] { "上下", "Up / Down", "上下", "상하" },
            new[] { "已加入光照調節器（Modular Avatar 選單：{0}）。", "Light Adjuster added (Modular Avatar menu: {0}).", "ライト調整を追加しました（Modular Avatar メニュー：{0}）。", "라이트 조절기를 추가했습니다 (Modular Avatar 메뉴: {0})." },
            new[] { "已更新光照調節器（Modular Avatar 選單：{0}）。", "Light Adjuster updated (Modular Avatar menu: {0}).", "ライト調整を更新しました（Modular Avatar メニュー：{0}）。", "라이트 조절기를 업데이트했습니다 (Modular Avatar 메뉴: {0})." },
            new[] { "lilMCR 光照", "lilMCR Light", "lilMCR ライト", "lilMCR 라이트" },
            new[] { "lilMCR 光照調節器", "lilMCR Light Adjuster", "lilMCR ライト調整", "lilMCR 라이트 조절기" },
            new[] { "專案沒有 Modular Avatar（或 VRChat Avatars SDK），沒有加入光照調節器。", "Modular Avatar (or the VRChat Avatars SDK) is not in the project: the Light Adjuster was not added.", "プロジェクトに Modular Avatar（または VRChat Avatars SDK）がないため、ライト調整は追加されませんでした。", "프로젝트에 Modular Avatar (또는 VRChat Avatars SDK)가 없어 라이트 조절기를 추가하지 않았습니다." },
            new[] { "沒有選擇任何光照項目，沒有加入光照調節器。", "No Light Adjuster item is selected: the Light Adjuster was not added.", "ライト調整の項目が選択されていないため、ライト調整は追加されませんでした。", "선택한 라이트 항목이 없어 라이트 조절기를 추가하지 않았습니다." },
            new[] { "這個角色沒有 lilMCR 材質，沒有加入光照調節器。", "This avatar has no lilMCR materials: the Light Adjuster was not added.", "このアバターには lilMCR マテリアルがないため、ライト調整は追加されませんでした。", "이 아바타에는 lilMCR 머티리얼이 없어 라이트 조절기를 추가하지 않았습니다." },
            new[] { "這個角色沒有光照調節器。", "This avatar has no Light Adjuster.", "このアバターにはライト調整がありません。", "이 아바타에는 라이트 조절기가 없습니다." },
            new[] { "從「{0}」移除光照調節器物件？（可用 Ctrl+Z 復原；產生的動畫檔不會刪除）", "Remove the Light Adjuster object from \"{0}\"? (Ctrl+Z to undo; the generated animation file is not deleted)", "「{0}」からライト調整オブジェクトを削除しますか？（Ctrl+Z で元に戻せます。生成したアニメーションファイルは削除されません）", "\"{0}\"에서 라이트 조절기 오브젝트를 제거할까요? (Ctrl+Z로 되돌릴 수 있으며, 생성된 애니메이션 파일은 삭제되지 않습니다)" },
            new[] { "移除", "Remove", "削除", "제거" },
            // GTAO, SSAO range
            new[] { "陰影傾向", "Shading style", "陰影の傾向", "음영 경향" },
            new[] { "0 = 強調輪廓與縫隙、1 = 像落影一樣在突出物下方大片變暗。", "0 = emphasize contours and gaps, 1 = broad darkening under overhangs, like a cast shadow.", "0 = 輪郭や隙間を強調、1 = 落ち影のように張り出しの下を広く暗くします。", "0 = 윤곽과 틈을 강조, 1 = 드리운 그림자처럼 튀어나온 부분 아래를 넓게 어둡게 합니다." },
            new[] { "輪廓抑制", "Edge rejection", "輪郭の抑制", "윤곽 억제" },
            new[] { "減弱幾乎側對鏡頭的面（角色外輪廓）上的遮蔽，消除黑色描邊。", "Weakens occlusion on surfaces seen nearly edge-on (the avatar's outline), removing dark rims.", "視線とほぼ平行な面（アバターの輪郭）の遮へいを弱め、黒い縁取りを抑えます。", "시선과 거의 평행한 면(아바타 외곽)의 차폐를 약하게 해 검은 테두리를 없앱니다." },
            new[] { "網格", "Meshes", "メッシュ", "메시" },
            new[] { "GTAO（高負擔）", "GTAO (heavy)", "GTAO（高負荷）", "GTAO (고부하)" },
            new[] { "Ray March 效能負擔比 SSAO 高。GTAO 依遮蔽物的角度計算被遮住的比例，陰影柔和且遠近一致。", "Ray March costs more than SSAO. GTAO measures how much of the surroundings is covered from the angles of the occluders: soft and consistent near and far.", "Ray March は SSAO より負荷が高めです。GTAO は遮へい物の角度から覆われている割合を計算し、柔らかく遠近で一貫した陰影になります。", "Ray March는 SSAO보다 부하가 큽니다. GTAO는 차폐물의 각도로 가려진 비율을 계산해 부드럽고 거리와 관계없이 일관된 그림자를 만듭니다." },
            new[] { "自我遮蔽容許 (m)", "Self-occlusion tolerance (m)", "セルフオクルージョン許容 (m)", "자기 차폐 허용 (m)" },
            new[] { "高出平滑表面不到這個距離的部分視為表面本身。出現一格一格的陰影時稍微加大。", "Points less than this above the smooth surface count as the surface itself. Raise it slightly if blocky shading appears.", "なめらかな表面からこの距離未満の部分は表面そのものとみなします。ブロック状の影が出るときは少し大きくしてください。", "매끄러운 표면보다 이 거리 미만으로 높은 부분은 표면 자체로 봅니다. 계단 모양 그림자가 생기면 조금 늘리세요." },
            new[] { "前後距離 (m)", "Front distance (m)", "前後の距離 (m)", "앞뒤 거리 (m)" },
            new[] { "遮蔽物最遠可以離這一點多遠（例如稍微離開臉的頭髮、離開胸口的手）。只影響前後，影子往左右擴張的寬度由「範圍」決定。", "How far from the point an occluder may be (such as hair slightly off the face or a hand off the chest). It only reaches forward; how wide the shading spreads sideways is set by Reach.", "遮へい物がこの点からどこまで離れていてもよいか（顔から少し離れた髪、胸から離れた手など）。前後方向だけに効き、影が左右に広がる幅は「範囲」で決まります。", "차폐물이 이 지점에서 얼마나 떨어져 있어도 되는지 (얼굴에서 조금 떨어진 머리카락, 가슴에서 떨어진 손 등). 앞뒤 방향에만 적용되며, 그림자가 좌우로 퍼지는 폭은 \"범위\"가 정합니다." },
            new[] { "大範圍遮蔽強度", "Wide occlusion amount", "広範囲オクルージョンの強さ", "넓은 범위 차폐 강도" },
            new[] { "在「範圍」之外再加一圈較大的柔和遮蔽（例如手臂、頭髮在身體上的大片陰影）。0 = 關閉。", "Adds a larger, softer band of occlusion beyond Reach (such as broad shading from arms or hair on the body). 0 = off.", "「範囲」の外側に、より大きく柔らかい遮へいを追加します（腕や髪が体に落とす広い陰影など）。0 = オフ。", "\"범위\" 바깥에 더 크고 부드러운 차폐를 추가합니다 (팔이나 머리카락이 몸에 드리우는 넓은 음영 등). 0 = 끄기." },
            new[] { "大範圍遮蔽範圍 (m)", "Wide occlusion reach (m)", "広範囲オクルージョンの範囲 (m)", "넓은 범위 차폐 범위 (m)" },
            new[] { "邊緣漸層", "Edge gradient", "端のグラデーション", "가장자리 그라데이션" },
            new[] { "完整步數（原版）", "Full steps (original)", "フルステップ（従来）", "전체 스텝 (기존)" },
            new[] { "每個方向的取樣步數恢復為原版（輕量 4、標準 6、精細 8、最高 12；關閉時為 3／4／6／8）。能抓到更細的遮蔽物，但 GTAO 負擔約增加為 1.3～1.5 倍。關閉時顆粒幾乎相同。", "Restores the original samples per direction (Light 4, Standard 6, Fine 8, Best 12; 3 / 4 / 6 / 8 when off). Catches finer occluders, but GTAO costs about 1.3–1.5× as much. The grain is almost the same when off.", "方向ごとのサンプル数を従来の値に戻します（軽量 4、標準 6、精細 8、最高 12。オフでは 3／4／6／8）。より細かい遮蔽物を拾えますが、GTAO の負荷は約 1.3～1.5 倍になります。オフでも粒状感はほぼ同じです。", "방향당 샘플 스텝 수를 기존 값으로 되돌립니다 (가벼움 4, 표준 6, 정밀 8, 최고 12. 끄면 3 / 4 / 6 / 8). 더 작은 차폐물까지 잡지만 GTAO 부하가 약 1.3~1.5배가 됩니다. 꺼도 입자감은 거의 같습니다." },
            new[] { "遮蔽往範圍邊緣淡出的柔和程度。0 = 在範圍邊緣明顯切斷、1 = 從中心開始逐漸變淡。", "How softly the occlusion fades out toward the edge of Reach. 0 = cut off sharply at the edge of Reach, 1 = fades gradually from the center.", "遮へいが範囲の端に向かってどれだけ柔らかく薄れるか。0 = 範囲の端ではっきり切れる、1 = 中心から徐々に薄くなる。", "차폐가 범위 끝으로 갈수록 얼마나 부드럽게 옅어지는지. 0 = 범위 끝에서 뚜렷하게 끊김, 1 = 중심부터 서서히 옅어짐." },
            // lilToon standard settings (Batch Settings), upload notice, parameters compression
            new[] { "lilToon 標準設定", "lilToon standard settings", "lilToon 標準設定", "lilToon 기본 설정" },
            new[] { "統一調整 lilToon 本身的設定（光照、陰影、邊緣光、背光、輪廓線、色調）。不會改動 lilMCR 的設定。", "Adjust lilToon's own settings (lighting, shadow, rim light, backlight, outline, color) on all targets at once. lilMCR settings are not changed.", "lilToon 本体の設定（ライティング・影・リムライト・逆光・輪郭線・色調）をまとめて調整します。lilMCR の設定は変更しません。", "lilToon 자체 설정(라이팅, 그림자, 림 라이트, 역광, 윤곽선, 색조)을 한 번에 조정합니다. lilMCR 설정은 바뀌지 않습니다." },
            new[] { "也套用到未轉換的 lilToon 材質（{0} 個）", "Also apply to unconverted lilToon materials ({0})", "未変換の lilToon マテリアルにも適用（{0} 個）", "변환하지 않은 lilToon 머티리얼에도 적용 ({0}개)" },
            new[] { "會修改 {0} 個 lilToon 材質。", "{0} lilToon materials will be changed.", "{0} 個の lilToon マテリアルを変更します。", "lilToon 머티리얼 {0}개를 수정합니다." },
            new[] { "沒有可修改的 lilToon 材質。請先在上面選擇角色、資料夾或整個專案。", "No lilToon materials to change. Pick an avatar, a folder or the whole project above first.", "変更できる lilToon マテリアルがありません。上でアバター、フォルダー、またはプロジェクト全体を選んでください。", "수정할 lilToon 머티리얼이 없습니다. 먼저 위에서 아바타, 폴더 또는 프로젝트 전체를 선택하세요." },
            new[] { "只會套用到有輪廓線的材質。", "Only applied to materials with an outline.", "輪郭線のあるマテリアルにだけ適用されます。", "윤곽선이 있는 머티리얼에만 적용됩니다." },
            new[] { "溫馨提示", "Heads-up", "お知らせ", "안내" },
            new[] { "上傳失敗：選單的參數太多了", "Upload failed: the menus use too many parameters", "アップロード失敗：メニューのパラメーターが多すぎます", "업로드 실패: 메뉴 파라미터가 너무 많습니다" },
            new[] { "VRChat 同步參數（Expression Parameters）的上限是 {0} bit。這個角色的選單、開關太多，超過了上限，所以無法上傳。", "VRChat allows {0} bits of synced parameters (Expression Parameters). This avatar has too many menus and toggles and goes over that limit, so it cannot be uploaded.", "VRChat の同期パラメーター（Expression Parameters）の上限は {0} bit です。このアバターはメニューやトグルが多すぎて上限を超えているため、アップロードできません。", "VRChat 동기화 파라미터(Expression Parameters)의 상한은 {0} bit입니다. 이 아바타는 메뉴와 토글이 너무 많아 상한을 넘었기 때문에 업로드할 수 없습니다." },
            new[] { "請刪減一些不需要的選單或開關，或是加入「parameters 壓縮」後再上傳一次。", "Remove some menus or toggles you don't need, or add \"parameters compression\" and upload again.", "不要なメニューやトグルを減らすか、「パラメーター圧縮」を追加してからもう一度アップロードしてください。", "필요 없는 메뉴나 토글을 줄이거나, \"파라미터 압축\"을 추가한 뒤 다시 업로드하세요." },
            new[] { "parameters 壓縮需要 NDMF（Modular Avatar）與 VRChat Avatars SDK。", "Parameters compression needs NDMF (Modular Avatar) and the VRChat Avatars SDK.", "パラメーター圧縮には NDMF（Modular Avatar）と VRChat Avatars SDK が必要です。", "파라미터 압축에는 NDMF(Modular Avatar)와 VRChat Avatars SDK가 필요합니다." },
            new[] { "這個角色已經加入 parameters 壓縮，但參數仍然超過上限。請刪減一些選單或開關。", "This avatar already has parameters compression, but it is still over the limit. Remove some menus or toggles.", "このアバターにはパラメーター圧縮が追加済みですが、まだ上限を超えています。メニューやトグルを減らしてください。", "이 아바타에는 이미 파라미터 압축이 추가되어 있지만 여전히 상한을 넘습니다. 메뉴나 토글을 줄이세요." },
            new[] { "這個角色已經加入 parameters 壓縮。", "This avatar already has parameters compression.", "このアバターにはパラメーター圧縮が追加済みです。", "이 아바타에는 이미 파라미터 압축이 추가되어 있습니다." },
            new[] { "這個角色的 Expression Parameters 檔案本身就已經使用 {0} / {1} bit。上傳前的檢查會直接看這個檔案，壓縮無法讓它通過，請先在這個檔案中刪減參數。", "The avatar's own Expression Parameters asset already uses {0} / {1} bits. The pre-upload check reads this asset directly and compression cannot get it through: remove parameters from this asset first.", "このアバターの Expression Parameters ファイル自体がすでに {0} / {1} bit を使っています。アップロード前のチェックはこのファイルを直接確認するため、圧縮では通過できません。先にこのファイルのパラメーターを減らしてください。", "이 아바타의 Expression Parameters 파일 자체가 이미 {0} / {1} bit를 사용합니다. 업로드 전 검사는 이 파일을 직접 확인하므로 압축으로는 통과할 수 없습니다. 먼저 이 파일에서 파라미터를 줄이세요." },
            new[] { "添加 parameters 壓縮", "Add parameters compression", "パラメーター圧縮を追加", "파라미터 압축 추가" },
            new[] { "關閉視窗", "Close", "ウィンドウを閉じる", "창 닫기" },
            new[] { "添加", "Add", "追加", "추가" },
            new[] { "已在「{0}」底下加入「{1}」。請再上傳一次。", "Added \"{1}\" under \"{0}\". Please upload again.", "「{0}」の下に「{1}」を追加しました。もう一度アップロードしてください。", "\"{0}\" 아래에 \"{1}\"을(를) 추가했습니다. 다시 업로드하세요." },
            new[] { "parameters 壓縮會把一部分同步參數改成「輪流同步」。加入前請先了解可能發生的問題：\n\n・其他玩家看到的開關、數值會比較慢才同步（約 0.1～0.2 秒 × 輪流的次數），快速切換時可能看起來延遲或跳過中間的變化。\n・Float 參數以 -1～1 的範圍同步，超出這個範圍的值會被截斷。\n・在 FX 動畫控制器中加入一個圖層；Write Defaults 依角色多數的設定決定。\n・與 VRCFury 的參數壓縮或其他參數壓縮工具一起使用時，可能互相衝突。\n・臉部追蹤（VRCFT）與 VRChat 內建參數不會被壓縮。\n\n只會在上傳時處理，不會修改原本的動畫或參數檔案；原本就沒有超過上限的角色不會被壓縮。刪除加入的物件即可還原。", "Parameters compression makes part of the synced parameters take turns on shared sync slots. Possible problems:\n\n・Other players see toggles and values update later (about 0.1–0.2 s × the number of turns); fast changes can look delayed or skip in-between values.\n・Float parameters are synced in the -1 to 1 range; values outside it are clipped.\n・One layer is added to the FX animator controller; Write Defaults follows most of the avatar's states.\n・It can conflict with VRCFury's parameter compressor or other compression tools.\n・Face tracking (VRCFT) and VRChat built-in parameters are never compressed.\n\nIt only runs while uploading and never changes your original animators or parameter assets. Avatars that are already within the limit are not compressed. Delete the added object to undo.", "パラメーター圧縮は、同期パラメーターの一部を「順番に同期」する方式に変えます。追加する前に、起こりうる問題を確認してください：\n\n・他のプレイヤーから見たトグルや値の反映が遅くなります（約 0.1～0.2 秒 × 順番の回数）。素早く切り替えると遅れて見えたり、途中の変化が飛ばされることがあります。\n・Float パラメーターは -1～1 の範囲で同期され、範囲外の値は切り捨てられます。\n・FX アニメーターコントローラーにレイヤーを 1 つ追加します。Write Defaults はアバターの多数派の設定に合わせます。\n・VRCFury のパラメーター圧縮や他の圧縮ツールと併用すると、競合することがあります。\n・フェイストラッキング（VRCFT）と VRChat の組み込みパラメーターは圧縮しません。\n\nアップロード時にだけ処理され、元のアニメーターやパラメーターファイルは変更しません。もともと上限を超えていないアバターは圧縮されません。追加したオブジェクトを削除すれば元に戻ります。", "파라미터 압축은 동기화 파라미터 일부를 \"번갈아 동기화\"하는 방식으로 바꿉니다. 추가하기 전에 발생할 수 있는 문제를 확인하세요:\n\n・다른 플레이어에게 보이는 토글과 값이 늦게 반영됩니다 (약 0.1~0.2초 × 순번 횟수). 빠르게 전환하면 지연되거나 중간 변화가 생략되어 보일 수 있습니다.\n・Float 파라미터는 -1~1 범위로 동기화되며, 범위를 벗어난 값은 잘립니다.\n・FX 애니메이터 컨트롤러에 레이어를 하나 추가합니다. Write Defaults는 아바타 다수의 설정을 따릅니다.\n・VRCFury의 파라미터 압축이나 다른 압축 도구와 함께 사용하면 충돌할 수 있습니다.\n・페이스 트래킹(VRCFT)과 VRChat 기본 파라미터는 압축하지 않습니다.\n\n업로드할 때만 처리되며 원래 애니메이터나 파라미터 파일은 수정하지 않습니다. 원래 상한을 넘지 않는 아바타는 압축하지 않습니다. 추가한 오브젝트를 삭제하면 되돌릴 수 있습니다." },
            new[] { "上傳時，只有同步參數超過 VRChat 上限（256 bit）才會壓縮；沒有超過時不做任何改變。不會修改原本的動畫或參數檔案，刪除這個物件即可還原。", "While uploading, parameters are compressed only when the synced parameters are over VRChat's limit (256 bits); otherwise nothing changes. Your original animators and parameter assets are never modified. Delete this object to undo.", "アップロード時、同期パラメーターが VRChat の上限（256 bit）を超えている場合だけ圧縮します。超えていなければ何も変更しません。元のアニメーターやパラメーターファイルは変更されません。このオブジェクトを削除すれば元に戻ります。", "업로드할 때 동기화 파라미터가 VRChat 상한(256 bit)을 넘을 때만 압축합니다. 넘지 않으면 아무것도 바꾸지 않습니다. 원래 애니메이터나 파라미터 파일은 수정하지 않으며, 이 오브젝트를 삭제하면 되돌릴 수 있습니다." },
            new[] { "最多輪流次數", "Max sync steps", "最大同期ステップ数", "최대 동기화 단계" },
            new[] { "會使用能低於上限的最少次數；次數越多，其他玩家看到的延遲越長。", "The fewest steps that fit within the limit are used. More steps = more delay for other players.", "上限内に収まる最少のステップ数を使います。多いほど他のプレイヤーから見た遅延が長くなります。", "상한 안에 들어가는 최소 단계 수를 사용합니다. 단계가 많을수록 다른 플레이어에게 보이는 지연이 길어집니다." },
            new[] { "不壓縮 Bool", "Don't compress Bool", "Bool を圧縮しない", "Bool 압축 안 함" },
            new[] { "不壓縮 Int", "Don't compress Int", "Int を圧縮しない", "Int 압축 안 함" },
            new[] { "不壓縮 Float", "Don't compress Float", "Float を圧縮しない", "Float 압축 안 함" },
            new[] { "不壓縮的名稱開頭", "Excluded name prefixes", "圧縮しない名前の先頭", "압축 제외 이름 접두사" },
            new[] { "不壓縮的名稱結尾", "Excluded name suffixes", "圧縮しない名前の末尾", "압축 제외 이름 접미사" },
            new[] { "參數使用量（預估）", "Parameter usage (estimate)", "パラメーター使用量（見積もり）", "파라미터 사용량 (예상)" },
            new[] { "重新計算", "Recalculate", "再計算", "다시 계산" },
            new[] { "壓縮前", "Before", "圧縮前", "압축 전" },
            new[] { "壓縮後", "After", "圧縮後", "압축 후" },
            new[] { "輪流同步用", "Turn-taking sync", "順番同期用", "교대 동기화용" },
            new[] { "上限", "Limit", "上限", "상한" },
            new[] { "沒有超過上限：上傳時不會壓縮。", "Within the limit: nothing is compressed while uploading.", "上限以内です：アップロード時に圧縮しません。", "상한 이내입니다: 업로드할 때 압축하지 않습니다." },
            new[] { "壓縮後仍超過上限，請刪減一些選單或開關，或調高「最多輪流次數」。", "Still over the limit after compression: remove some menu items or toggles, or raise \"Max sync steps\".", "圧縮後も上限を超えます。メニューやスイッチを減らすか、「最大同期ステップ数」を上げてください。", "압축 후에도 상한을 넘습니다. 메뉴나 스위치를 줄이거나 \"최대 동기화 단계\"를 올리세요." },
            new[] { "{0} 個 Int/Float、{1} 個 Bool 會分 {2} 次輪流同步。", "{0} Int/Float and {1} Bool parameters take turns in {2} steps.", "Int/Float {0} 個と Bool {1} 個を {2} 回に分けて順番に同期します。", "Int/Float {0}개와 Bool {1}개를 {2}번에 나눠 번갈아 동기화합니다." },
            new[] { "上次上傳：{0} → {1} bit", "Last upload: {0} → {1} bits", "前回のアップロード：{0} → {1} bit", "지난 업로드: {0} → {1} bit" },
            new[] { "預估值：依角色的 Expression Parameters 與 Modular Avatar 等工具提供的參數計算，實際以上傳時為準。", "Estimate from the avatar's Expression Parameters and the parameters reported by tools such as Modular Avatar; the upload decides the final result.", "アバターの Expression Parameters と、Modular Avatar などのツールが提供するパラメーターから計算した見積もりです。実際の結果はアップロード時に決まります。", "아바타의 Expression Parameters와 Modular Avatar 등 도구가 제공하는 파라미터로 계산한 예상치입니다. 실제 결과는 업로드할 때 정해집니다." },
            new[] { "預估值：只計算角色的 Expression Parameters 檔案（無法讀取其他工具的參數），實際以上傳時為準。", "Estimate from the avatar's Expression Parameters asset only (the parameters of other tools could not be read); the upload decides the final result.", "アバターの Expression Parameters ファイルだけから計算した見積もりです（他のツールのパラメーターは読み取れませんでした）。実際の結果はアップロード時に決まります。", "아바타의 Expression Parameters 파일만으로 계산한 예상치입니다 (다른 도구의 파라미터는 읽을 수 없었습니다). 실제 결과는 업로드할 때 정해집니다." },
            new[] { "注意：時分輪流壓縮並非 VRChat 官方支援機制。在人數較多的大型房間中，VRChat 的 Interest System（距離與頻寬管理系統）會降低遠端玩家的同步頻率或略過中間封包，可能導致遠處玩家看到的服裝／開關長期不同步、延遲放大或卡在舊狀態。建議優先使用 VRChat SDK 3.10.6+ 的「官方原生可變位元最佳化」（0 延遲、純狀態同步、不受 Interest System 影響），或刪減不必要的同步參數。", "Warning: Turn-taking (time-division) compression is NOT officially supported by VRChat. In large or crowded instances, VRChat's Interest System throttles update rates and may skip intermediate packets for distant players, causing toggles and outfits to stay desynced, heavily delayed, or stuck in an old state remotely. Prefer VRChat SDK 3.10.6+ native variable bit width optimization (0 latency, stateful, unaffected by the Interest System) or reduce unnecessary synced parameters.", "注意：順番同期（時分割）圧縮は VRChat 公式サポート機能ではありません。大人数のインスタンスでは VRChat の Interest System（距離・帯域管理）により遠距離プレイヤーへの同期頻度が制限されたり中間パケットが省略されたりするため、遠くのプレイヤーから衣装やスイッチが長時間非同期・大幅遅延・古い状態のままになる場合があります。VRChat SDK 3.10.6+ の公式可変ビット幅最適化（遅延ゼロ・ステートフル・Interest System の影響なし）を優先するか、不要な同期パラメーターを減らすことを推奨します。", "주의: 교대(시분할) 동기화 압축은 VRChat 공식 지원 기능이 아닙니다. 인원이 많은 대형 인스턴스에서는 VRChat의 Interest System(거리·대역폭 관리)으로 인해 원거리 플레이어의 동기화 주기가 줄어들거나 중간 패킷이 생략되어, 멀리 있는 플레이어에게 의상/토글이 오래 비동기화되거나 지연·이전 상태로 고정될 수 있습니다. VRChat SDK 3.10.6+의 공식 가변 비트 폭 최적화(지연 없음, 상태 기반, Interest System 영향 없음)를 우선 사용하거나 불필요한 동기화 파라미터를 줄이는 것을 권장합니다." },
            new[] { "偵測到 VRChat SDK 3.10.6+：parameters 壓縮會優先使用「官方原生可變位元最佳化」（0 延遲、不新增 FX 圖層、不受 Interest System 影響）：\n\n・自動分析選單與動畫值域，將小範圍 Int 無損縮減至精確位元數，並在需要時將安全的 [0, 1] Float 轉為無符號位元。\n・臉部追蹤（VRCFT／原生臉追）、VRChat 內建參數、Contact／PhysBone／Raycast、OSC 與 FaceEmo 核心參數皆自動排除。\n・若原生最佳化後仍超過 256 bit，會自動僅對剩餘超標部分以最少步數退回時分壓縮確保可順利上傳（可於元件 Inspector 取消勾選，改為純原生模式）。\n\n只會在上傳時處理，不會修改原本的動畫或參數檔案；原本就沒有超過上限的角色不會被改動。刪除加入的物件即可還原。", "VRChat SDK 3.10.6+ detected: parameters compression prioritizes official native variable bit width optimization (0 latency, no added FX layer, unaffected by the Interest System):\n\n・Statically analyzes menus and animators to shrink small-range Ints losslessly and convert safe [0, 1] Floats to unsigned bit widths when needed.\n・Face tracking (VRCFT & native FT), VRChat built-ins, Contact / PhysBone / Raycast, OSC, and FaceEmo core parameters are automatically excluded.\n・If usage is still over 256 bits after native optimization, only the remaining overflow falls back to minimal turn-taking compression so upload succeeds (uncheck in the Inspector for native-only mode).\n\nRuns only during upload and never modifies your original animators or parameter assets. Avatars already within the limit are untouched. Delete the added object to undo.", "VRChat SDK 3.10.6+ を検出しました：パラメーター圧縮は公式の可変ビット幅最適化を優先します（遅延ゼロ・FX レイヤー追加なし・Interest System の影響なし）：\n\n・メニューとアニメーターの値域を静的解析し、小さい範囲の Int を無損失で削減し、必要に応じて安全な [0, 1] Float を符号なしビット幅へ最適化します。\n・フェイストラッキング（VRCFT／公式 FT）、VRChat 組み込み、Contact／PhysBone／Raycast、OSC、FaceEmo の主要パラメーターは自動で除外されます。\n・公式最適化後も 256 bit を超える場合は、超過分のみ最小ステップの順番同期圧縮へ自動フォールバックしてアップロード可能にします（Inspector でオフにして公式のみにも変更可能）。\n\nアップロード時にだけ処理され、元のアニメーターやパラメーターファイルは変更しません。上限以内のアバターは何も変更されません。追加したオブジェクトを削除すれば元に戻ります。", "VRChat SDK 3.10.6+ 감지됨: 파라미터 압축은 공식 가변 비트 폭 최적화를 우선 사용합니다 (지연 없음, FX 레이어 추가 없음, Interest System 영향 없음):\n\n・메뉴와 애니메이터의 값 범위를 정적 분석하여 작은 범위의 Int를 무손실로 줄이고, 필요 시 안전한 [0, 1] Float를 부호 없음 비트 폭으로 최적화합니다.\n・페이스 트래킹(VRCFT 및 공식 FT), VRChat 기본 파라미터, Contact/PhysBone/Raycast, OSC, FaceEmo 핵심 파라미터는 자동 제외됩니다.\n・공식 최적화 후에도 256 bit를 초과하면 남은 초과분만 최소 단계 교대 압축으로 자동 폴백하여 업로드할 수 있게 합니다 (Inspector에서 해제하여 공식 전용 모드로 변경 가능).\n\n업로드할 때만 처리되며 원래 애니메이터나 파라미터 파일은 수정하지 않습니다. 이미 상한 이내인 아바타는 변경되지 않습니다. 추가한 오브젝트를 삭제하면 되돌릴 수 있습니다." },
            new[] { "目前 VRChat SDK 低於 3.10.6：將自動使用時分輪流壓縮。升級至 SDK 3.10.6+ 可啟用 0 延遲的官方原生可變位元最佳化。", "VRChat SDK is below 3.10.6: using turn-taking compression automatically. Upgrade to SDK 3.10.6+ for zero-latency native variable bit width optimization.", "現在の VRChat SDK は 3.10.6 未満のため、自動で順番同期圧縮を使用します。SDK 3.10.6+ に更新すると遅延ゼロの公式可変ビット幅最適化が使えます。", "현재 VRChat SDK가 3.10.6 미만이어서 교대 동기화 압축을 자동 사용합니다. SDK 3.10.6+로 업그레이드하면 지연 없는 공식 가변 비트 폭 최적화를 사용할 수 있습니다." },
            new[] { "優先使用官方原生可變位元（SDK 3.10.6+，0 延遲）", "Prefer native variable bit width (SDK 3.10.6+, 0 latency)", "公式の可変ビット幅を優先使用（SDK 3.10.6+・遅延なし）", "공식 가변 비트 폭 우선 사용 (SDK 3.10.6+, 지연 없음)" },
            new[] { "允許最佳化 Float 位元與符號（[0, 1] 轉無符號）", "Optimize Float bit width & sign ([0, 1] to unsigned)", "Float のビット幅・符号を最適化（[0, 1] を符号なしへ）", "Float 비트 폭 및 부호 최적화 ([0, 1] 부호 없음 전환)" },
            new[] { "Float 最低位元下限", "Minimum Float bit width", "Float 最小ビット幅", "Float 최소 비트 폭" },
            new[] { "超標時允許退回時分壓縮（非官方，含延遲風險）", "Allow time-division fallback (unofficial, adds delay)", "上限超過時は順番同期へフォールバック（非公式・遅延あり）", "초과 시 교대 압축 폴백 허용 (비공식, 지연 위험)" },
            new[] { "原始", "Original", "元の値", "원본" },
            new[] { "原生位元 (0延遲)", "Native bits (0ms)", "公式可変 (遅延0)", "공식 비트 (지연0)" },
            new[] { "時分壓縮 (選用)", "Turn-taking (opt)", "順番同期 (任意)", "교대 압축 (선택)" },
            new[] { "（已停用）", "(Disabled)", "（無効）", "(비활성)" },
            new[] { "（未啟用：參數未超過上限）", "(Inactive: within limit)", "（未使用：上限以内）", "(미사용: 상한 이내)" },
            new[] { "（未啟用：原生最佳化已符合 256 bit 上限）", "(Inactive: native optimization already fits 256 bits)", "（未使用：公式最適化で 256 bit 以内に収まっています）", "(미사용: 공식 최적화로 이미 256 bit 이내)" },
            new[] { "（已停用：需勾選退回時分壓縮）", "(Disabled: enable turn-taking fallback to use)", "（無効：順番同期フォールバックを有効にしてください）", "(비활성: 교대 압축 폴백을 켜야 사용 가능)" },
            new[] { "（已停用；若啟用預估 ~{0} bit / {1} 次輪流）", "(Disabled; if enabled ~{0} bits / {1} steps)", "（無効：有効時は約 {0} bit／{1} ステップ）", "(비활성; 활성화 시 예상 ~{0} bit / {1}단계)" },
            new[] { "不壓縮的完整名稱", "Exclude exact names", "除外する完全一致名", "제외할 정확한 이름" },
            new[] { "排除", "Skip", "除外", "제외" },
            new[] { "恢復", "Keep", "復帰", "복원" },
            new[] { "原生省下", "Native saved", "公式削減", "공식 절감" },
            new[] { "上次上傳：{0} → 原生 {1} bit", "Last upload: {0} → Native {1} bits", "前回のアップロード：{0} → 公式 {1} bit", "지난 업로드: {0} → 공식 {1} bit" },
            new[] { "上次上傳：{0} → 原生 {1} → 時分 {2} bit", "Last upload: {0} → Native {1} → Turn-taking {2} bits", "前回のアップロード：{0} → 公式 {1} → 順番同期 {2} bit", "지난 업로드: {0} → 공식 {1} → 교대 {2} bit" },
            new[] { "偵測到 VRCFury 元件：VRCFury 產生的參數無法於編輯器預估，將於實際上傳時自動納入處理。", "VRCFury detected: parameters generated by VRCFury cannot be estimated in the editor and will be included during upload.", "VRCFury を検出しました：VRCFury が生成するパラメーターはエディターで見積もれないため、アップロード時に自動で反映されます。", "VRCFury 감지됨: VRCFury가 생성하는 파라미터는 에디터에서 예상할 수 없으며 실제 업로드 시 자동 반영됩니다." },
            new[] { "偵測到 VRCFury Full Controller：已於預估中納入其參數檔，最終結果以上傳時為準。", "VRCFury Full Controller detected: its parameter assets are included in this estimate; upload decides the final result.", "VRCFury Full Controller を検出しました：パラメーターアセットを見積もりに反映しています（最終結果はアップロード時に決まります）。", "VRCFury Full Controller 감지됨: 파라미터 에셋을 예상치에 반영했습니다 (최종 결과는 업로드 시 결정됩니다)." },
            new[] { "偵測到 VRCFury 元件：Full Controller 參數已納入預估，其餘動態產生的 Toggle／SPS 參數將於實際上傳時自動納入處理。", "VRCFury detected: Full Controller parameters are included in this estimate; dynamic Toggle / SPS parameters will be included during upload.", "VRCFury を検出しました：Full Controller のパラメーターは見積もりに含まれます。その他の動的 Toggle／SPS パラメーターはアップロード時に反映されます。", "VRCFury 감지됨: Full Controller 파라미터는 예상치에 포함되며, 동적 Toggle / SPS 파라미터는 업로드 시 자동 반영됩니다." },
            new[] { "官方原生可變位元已將 {0} 個 Int、{1} 個 Float 最佳化（省 {2} bit，0 延遲）。", "Native variable bit width optimized {0} Int and {1} Float parameters (saved {2} bits, 0 latency).", "公式の可変ビット幅で Int {0} 個・Float {1} 個を最適化しました（{2} bit 削減・遅延なし）。", "공식 가변 비트 폭으로 Int {0}개, Float {1}개를 최적화했습니다 ({2} bit 절감, 지연 없음)." },
            new[] { "原生最佳化後仍超出 {0} bit；若要對剩餘量補壓，可勾選下方「超標時允許退回時分壓縮」（預估可壓至 ~{1} bit / {2} 次輪流），並請先閱讀警語。", "Still {0} bits over after native optimization. To compress the remainder, enable \"Allow time-division fallback\" below (estimated ~{1} bits in {2} steps) after reading the warning.", "公式最適化後も {0} bit 超過しています。超過分を追加圧縮するには、警告を読んだ上で下の「上限超過時は順番同期へフォールバック」を有効にしてください（見積もり約 {1} bit／{2} ステップ）。", "공식 최적화 후에도 {0} bit 초과합니다. 남은 초과분을 압축하려면 경고를 확인한 뒤 아래 '초과 시 교대 압축 폴백 허용'을 켜세요 (예상 ~{1} bit / {2}단계)." },
            new[] { "原生可變位元已最佳化至 {0} / {1} bit（仍超出 {2} bit）。目前已停用退回時分壓縮；請刪減參數、調低 Float 最低位元，或重新勾選「超標時允許退回時分壓縮」。", "Native variable bit width reduced usage to {0} / {1} bits ({2} bits still over). Time-division fallback is disabled: remove parameters, lower Min Float Bit Width, or re-enable time-division fallback.", "公式可変ビット幅で {0} / {1} bit まで削減しましたが、まだ {2} bit 超過しています。順番同期フォールバックは無効です。パラメーターを減らすか、Float 最小ビット幅を下げるか、フォールバックを有効にしてください。", "공식 가변 비트 폭으로 {0} / {1} bit까지 줄였으나 여전히 {2} bit 초과합니다. 교대 압축 폴백이 꺼져 있습니다. 파라미터를 줄이거나 Float 최소 비트 폭을 낮추거나 폴백을 다시 켜세요." },
            new[] { "官方原生可變位元與退回時分壓縮皆已停用：上傳時不會壓縮。", "Both native variable bit width and time-division fallback are disabled: nothing will be compressed on upload.", "公式可変ビット幅と順番同期フォールバックが両方とも無効のため、アップロード時に圧縮しません。", "공식 가변 비트 폭과 교대 압축 폴백이 모두 꺼져 있어 업로드 시 압축하지 않습니다." },
            new[] { "官方原生先省下 {0} bit，再將剩餘 {1} 個 Int/Float、{2} 個 Bool 分 {3} 次輪流同步。", "Native bit width saved {0} bits first; {1} remaining Int/Float and {2} Bool parameters take turns in {3} steps.", "公式可変ビット幅で先に {0} bit 削減し、残りの Int/Float {1} 個・Bool {2} 個を {3} 回に分けて順番同期します。", "공식 가변 비트 폭으로 먼저 {0} bit를 줄이고, 남은 Int/Float {1}개와 Bool {2}개를 {3}단계로 교대 동기화합니다." },
            new[] { "參數最佳化明細（已縮減 {0}、保留 {1}）", "Parameter optimization details ({0} reduced, {1} kept)", "パラメーター最適化の詳細（削減 {0}・維持 {1}）", "파라미터 최적화 상세 (축소 {0}, 유지 {1})" },
            new[] { "這個角色已經加入 parameters 壓縮，但參數仍然超過上限。請刪減一些選單或開關，或在壓縮元件中調低 Float 最低位元／勾選退回時分壓縮。", "This avatar already has parameters compression, but it is still over the limit. Remove some menus or toggles, or lower Min Float Bit Width / enable time-division fallback on the compressor component.", "このアバターにはパラメーター圧縮が追加済みですが、まだ上限を超えています。メニューやトグルを減らすか、圧縮コンポーネントで Float 最小ビット幅を下げる／順番同期フォールバックを有効にしてください。", "이 아바타에는 이미 파라미터 압축이 추가되어 있지만 여전히 상한을 넘습니다. 메뉴나 토글을 줄이거나 압축 컴포넌트에서 Float 최소 비트 폭을 낮추거나 교대 압축 폴백을 켜세요." },
            new[] { "這個角色的 Expression Parameters 檔案本身就已經使用 {0} / {1} bit。上傳前的檢查會直接看這個檔案，壓縮無法讓它通過；請先刪減參數，或在該檔案勾選 Show Advanced Options 調低個別參數的 Bit Width。", "The avatar's own Expression Parameters asset already uses {0} / {1} bits. The pre-upload check reads this asset directly and compression cannot get it through; remove parameters or enable Show Advanced Options on that asset to lower individual Bit Widths.", "このアバターの Expression Parameters ファイル自体がすでに {0} / {1} bit を使っています。アップロード前のチェックはこのファイルを直接確認するため、圧縮では通過できません。パラメーターを減らすか、そのファイルで Show Advanced Options を有効にして個別の Bit Width を下げてください。", "이 아바타의 Expression Parameters 파일 자체가 이미 {0} / {1} bit를 사용합니다. 업로드 전 검사는 이 파일을 직접 확인하므로 압축으로는 통과할 수 없습니다. 파라미터를 줄이거나 해당 파일에서 Show Advanced Options를 켜서 개별 Bit Width를 낮추세요." },

            // Uzumore
            new[] { "埋入（鏡頭穿入）預設開啟，自己的視角預設不推回（需要光照調節器）。推回範圍依角色身高、圖層間距依網格自動設定。可在批次設定中開關。", "Uzumore (camera inside the mesh) is on by default and not applied to your own view (needs the Light Adjuster). The reach is set from the avatar's height and the layer offset per mesh. Switch it in Batch Settings.", "埋もれ（カメラのめり込み）は既定でオン、自分の視点には適用しません（ライト調整が必要）。押し戻す範囲はアバターの身長、レイヤー間隔はメッシュごとに自動設定します。一括設定でオン／オフできます。", "파묻힘(카메라 관통)은 기본으로 켜져 있고 내 시점에는 적용하지 않습니다 (라이트 조절기 필요). 범위는 아바타 키에 맞춰, 레이어 간격은 메시별로 자동 설정합니다. 일괄 설정에서 켜고 끌 수 있습니다." },
            new[] { "自己的視角也套用", "Also in your own view", "自分の視点にも適用", "내 시점에도 적용" },
            new[] { "預設關閉：只有別人的視角會推回。需要光照調節器（轉換時預設加入）；沒有光照調節器時自己的視角一律推回。", "Off by default: only other players' views are pushed back. Needs the Light Adjuster (added by the Converter by default); without it your own view is always pushed back.", "既定ではオフ：他のプレイヤーの視点だけ押し戻します。ライト調整が必要です（変換時に既定で追加）。ライト調整がない場合は自分の視点も常に押し戻します。", "기본은 꺼짐: 다른 플레이어의 시점만 밀어냅니다. 라이트 조절기가 필요합니다 (변환 시 기본으로 추가). 없으면 내 시점도 항상 밀어냅니다." },
            new[] { "沒有選擇任何光照項目：只加入埋入用的圖層（自己的視角不推回），不加入選單。", "No light item selected: only the Uzumore layer (own view not pushed back) is added, without a menu.", "ライト項目が選択されていません：埋もれ用のレイヤー（自分の視点は押し戻さない）だけを追加し、メニューは追加しません。", "선택한 라이트 항목이 없습니다: 파묻힘용 레이어(내 시점은 밀어내지 않음)만 추가하고 메뉴는 추가하지 않습니다." },
            new[] { "這個角色沒有 lilMCR 材質，沒有設定埋入。", "This avatar has no lilMCR materials: Uzumore was not set up.", "このアバターには lilMCR マテリアルがないため、埋もれは設定されませんでした。", "이 아바타에는 lilMCR 머티리얼이 없어 파묻힘을 설정하지 않았습니다." },
            new[] { "已設定 {0} 個材質的埋入（推回範圍 {1:0.00} m，可在批次設定中開關）。", "Uzumore set up on {0} materials (reach {1:0.00} m; switch it in Batch Settings).", "{0} 個のマテリアルに埋もれを設定しました（押し戻す範囲 {1:0.00} m、一括設定でオン／オフできます）。", "{0}개 머티리얼에 파묻힘을 설정했습니다 (범위 {1:0.00} m, 일괄 설정에서 켜고 끌 수 있습니다)." },
            new[] { "埋入（鏡頭穿入）", "Uzumore (camera inside the mesh)", "埋もれ（カメラのめり込み）", "파묻힘 (카메라 관통)" },
            new[] { "鏡頭（自己或其他玩家）鑽進網格時，把被穿過的表面推回鏡頭前方，就看不到網格內側。預設開啟；轉換器會依角色自動設定推回範圍與圖層間距。", "When a camera (yours or another player's) goes inside the mesh, the surface it went through is pushed back in front of it, so the inside of the mesh is not visible. On by default; the Converter sets the reach and layer offsets for each avatar.", "カメラ（自分や他のプレイヤー）がメッシュの内側に入ったとき、通り抜けた面をカメラの前に押し戻し、メッシュの内側が見えないようにします。既定でオン。押し戻す範囲とレイヤー間隔は変換時にアバターごとに自動設定されます。", "카메라(자신 또는 다른 플레이어)가 메시 안으로 들어가면, 통과한 면을 카메라 앞으로 밀어내 메시 안쪽이 보이지 않게 합니다. 기본으로 켜져 있으며, 범위와 레이어 간격은 변환할 때 아바타별로 자동 설정됩니다." },
            new[] { "推回範圍 (m)", "Push-back reach (m)", "押し戻す範囲 (m)", "밀어내기 범위 (m)" },
            new[] { "鏡頭穿入多深以內的表面會被推回。一般身高的角色約 0.1～0.2。太大時，貼在你背後的玩家視野可能被擋住。", "Surfaces the camera went past by up to this depth are pushed back. About 0.1–0.2 for an average-height avatar. Too large a value can block the view of a player right behind you.", "カメラがこの深さまでめり込んだ面を押し戻します。一般的な身長のアバターで 0.1～0.2 程度。大きすぎると、背後に密着したプレイヤーの視界をふさぐことがあります。", "카메라가 이 깊이까지 파고든 면을 밀어냅니다. 일반적인 키의 아바타는 약 0.1~0.2. 너무 크면 뒤에 바짝 붙은 플레이어의 시야를 가릴 수 있습니다." },
            new[] { "埋住時的亮度", "Brightness when buried", "埋もれたときの明るさ", "파묻혔을 때 밝기" },
            new[] { "被推到眼前的表面的亮度（1 = 不變暗）。", "Brightness of the surface pushed in front of the camera (1 = not darkened).", "カメラの前に押し戻された面の明るさ（1 = 暗くしない）。", "카메라 앞으로 밀려난 면의 밝기 (1 = 어둡게 하지 않음)." },
            new[] { "背面不推回", "Don't push the back side", "背面は押し戻さない", "뒷면은 밀어내지 않음" },
            new[] { "角色背面的表面不推回，避免擋住貼在你背後的玩家視野。依角色方向判斷。", "Surfaces on the back of the avatar are not pushed back, so a player right behind you is not blinded. Uses the avatar's facing direction.", "アバターの背面は押し戻さず、背後に密着したプレイヤーの視界をふさがないようにします。アバターの向きで判定します。", "아바타 뒷면은 밀어내지 않아 뒤에 바짝 붙은 플레이어의 시야를 가리지 않습니다. 아바타 방향으로 판단합니다." },
            new[] { "圖層間距 (m)", "Layer offset (m)", "レイヤー間隔 (m)", "레이어 간격 (m)" },
            new[] { "防止重疊的網格閃爍。越內層設越大，例如頭髮 0.001、衣服 0.0015、身體 0.002（轉換器會自動設定）。", "Keeps overlapping meshes from flickering. Larger for inner layers, e.g. hair 0.001, clothes 0.0015, body 0.002 (set automatically by the Converter).", "重なったメッシュのちらつきを防ぎます。内側ほど大きく、例：髪 0.001、服 0.0015、体 0.002（変換時に自動設定）。", "겹친 메시의 깜박임을 막습니다. 안쪽일수록 크게, 예: 머리카락 0.001, 옷 0.0015, 몸 0.002 (변환 시 자동 설정)." },
            new[] { "埋入遮罩", "Uzumore mask", "埋もれマスク", "파묻힘 마스크" },
            new[] { "白 = 有埋入效果（推回）、黑 = 排除（不推回）（R 通道）。可用遮罩生成器製作。", "White = Uzumore on (pushed back), black = excluded (not pushed back) (R channel). Can be made with the Mask Generator.", "白 = 埋もれ効果あり（押し戻す）、黒 = 対象外（押し戻さない）（R チャンネル）。マスク生成で作成できます。", "흰색 = 파묻힘 적용 (밀어냄), 검은색 = 제외 (밀어내지 않음) (R 채널). 마스크 생성기로 만들 수 있습니다." },
            new[] { "埋入遮罩強度", "Uzumore mask strength", "埋もれマスクの強さ", "파묻힘 마스크 강도" },

            // Streamlined UI foldouts / steps
            new[] { "品質與轉換", "Quality & Convert", "品質と変換", "품질 및 변환" },
            new[] { "從其他材質複製設定", "Copy settings from another material", "別のマテリアルから設定をコピー", "다른 머티리얼에서 설정 복사" },
            new[] { "還原原本的材質", "Restore original materials", "元のマテリアルに戻す", "원래 머티리얼로 복원" },
            new[] { "維護與移除", "Maintenance & Remove", "メンテナンスと削除", "유지 관리 및 제거" },
            new[] { "已移除 lilMCR_PCSS_Light。", "Removed lilMCR_PCSS_Light.", "lilMCR_PCSS_Light を削除しました。", "lilMCR_PCSS_Light 를 제거했습니다." },
            new[] { "此半透明／折射材質同時啟用了「部位細節」與遮罩，可能超過 DX11 的 64 張貼圖上限。建議改用 Cutout、移除遮罩，或關閉部位細節。", "This transparent / refraction material enables both Part Detail and masks, which may exceed DX11's 64-texture limit. Consider switching to Cutout, removing masks, or disabling Part Detail.", "この半透明／屈折マテリアルは「部位ディテール」とマスクを同時に使用しており、DX11 の 64 テクスチャ上限を超える可能性があります。Cutout への変更、マスクの削除、または部位ディテールの無効化をおすすめします。", "이 반투명/굴절 머티리얼은 '부위 디테일'과 마스크를 함께 켜 DX11의 64 텍스처 상한을 초과할 수 있습니다. Cutout으로 변경하거나 마스크 제거 또는 부위 디테일 해제를 권장합니다." },

            // Unified UV detail size, Depth Rim Light, Clearcoat/Wetness, and Sheer/Denier
            new[] { "細紋大小 (UV)", "Detail size (UV)", "細紋サイズ (UV)", "디테일 크기 (UV)" },
            new[] { "單張細紋在 UV 空間佔據的相對大小。往左拉變小（更密）、往右拉變大（更疏），與開啟均勻密度時方向一致。", "Relative size of one detail tile in UV space. Lower = smaller/denser, higher = larger/sparser, matching Even Density.", "UV 空間における細紋 1 枚の相対サイズです。左に動かすと細かく、右に動かすと大きくなり、均一密度オン時と同じ操作方向になります。", "UV 공간에서 디테일 1타일이 차지하는 상대 크기입니다. 왼쪽으로 당기면 작고 촘촘해지고 오른쪽으로 당기면 커져 균일 밀도 켬과 방향이 같습니다." },
            new[] { "深度輪廓光", "Depth Rim Light", "深度リムライト", "깊이 림 라이트" },
            new[] { "利用畫面深度偵測前景與背景的真實邊界，只在幾何分離處產生俐落的邊緣光，避免整顆材質像氣球發光。", "Uses screen depth discontinuities to detect true foreground-background separation, illuminating silhouette edges crisply without ballooning.", "画面深度の不連続から前後景の境界を検出し、ジオメトリが離れる輪郭だけをシャープに照らします。", "화면 깊이의 불연속을 감지해 실제 전경-배경 경계에만 선명한 림 라이트를 넣습니다." },
            new[] { "輪廓光顏色", "Rim Light Color", "リムライト色", "림 라이트 색상" },
            new[] { "輪廓光強度", "Rim Light Intensity", "リムライト強度", "림 라이트 강도" },
            new[] { "照射方向", "Light Direction", "照射方向", "조사 방향" },
            new[] { "全輪廓", "All Silhouettes", "全輪廓", "전체 윤곽" },
            new[] { "朝向光源", "Light-Facing", "光源向き", "광원 방향" },
            new[] { "逆光限定", "Backlit Only", "逆光限定", "역광 전용" },
            new[] { "全輪廓：所有前後景交界都會發光；朝向光源：跟隨固定方向光源，只在受光側亮起；逆光限定：僅在背對鏡頭的光線下亮出髮絲與邊緣光暈。", "All Silhouettes: lights every depth boundary; Light-Facing: follows the fixed directional light on the lit side; Backlit Only: glows mainly when the light comes from behind the subject.", "全輪廓：すべての境界が発光／光源向き：固定光源の受光側のみ発光／逆光限定：カメラに背を向ける逆光時のみ髪や輪郭が光ります。", "전체 윤곽: 모든 깊이 경계 발광 / 광원 방향: 고정 광원의 수광면만 강조 / 역광 전용: 뒤에서 비추는 역광일 때만 윤곽이 빛납니다." },
            new[] { "輪廓光寬度 (px)", "Rim Width (px)", "リム幅 (px)", "림 너비 (px)" },
            new[] { "邊緣往內偵測深度斷差的像素寬度。", "Pixel width inward from silhouettes used to sample depth jumps.", "輪郭から内側へ深度差をサンプリングするピクセル幅。", "윤곽선 안쪽에서 깊이 차이를 샘플링하는 픽셀 너비입니다." },
            new[] { "深度斷差門檻 (m)", "Depth Jump Threshold (m)", "深度差閾値 (m)", "깊이 단차 임계값 (m)" },
            new[] { "相鄰像素深度差超過此距離才判定為輪廓邊界，避開斜坡面誤觸。", "Minimum depth separation over the surface plane required to trigger the rim, preventing false edges on slanted faces.", "面接線からの深度差がこの値を超えたときのみ輪廓と判定し、斜面の誤反応を防ぎます。", "표면 접선 평면 대비 이 거리 이상 깊이가 떨어질 때만 경계로 판정해 경사면 오탐을 방지합니다." },
            new[] { "邊緣收斂", "Rim Falloff", "リム減衰", "림 감쇠" },
            new[] { "越高則輪廓光越貼緊極邊緣；越低則光暈越柔和寬厚。", "Higher values tighten the rim toward extreme grazing edges; lower values create a softer glow.", "高いほど極端な斜め縁に集中し、低いほど柔らかく広がります。", "값이 높을수록 극단적인 가장자리에 집중되고 낮을수록 부드럽게 퍼집니다." },
            new[] { "輪廓光帶入底色", "Rim Albedo Tint", "リムへ地色を反映", "림 밑색 반영" },
            new[] { "讓輪廓光帶入材質本身的色相。", "Tints the depth rim light toward the material's base hue.", "リムライトの色にマテリアルの色相を混ぜます。", "림 라이트에 머티리얼 고유의 색조를 섞습니다." },
            new[] { "共用遮蔽遮罩強度", "Shared Occlusion Mask", "遮蔽マスク共用強度", "차폐 마스크 공유 강도" },
            new[] { "重複利用遮蔽遮罩貼圖限制輪廓光範圍（0 = 不受遮罩限制）。", "Reuses the Occlusion Mask texture to mask the depth rim (0 = unmasked).", "遮蔽マスクテクスチャを再利用してリムの範囲を制限します（0 = 無制限）。", "차폐 마스크 텍스처를 재사용해 림 범위를 제한합니다 (0 = 제한 없음)." },
            new[] { "透明漆與濕潤層", "Clearcoat & Wetness", "クリアコート・濡れ層", "클리어코트 및 젖음층" },
            new[] { "透明漆強度", "Clearcoat Strength", "クリアコート強度", "클리어코트 강도" },
            new[] { "在表層細紋之上再疊加一層獨立的介電質透明反光膜，適合汗水、唇蜜、漆皮與乳膠。", "Adds a separate smooth dielectric clearcoat layer above the micro-detail normals, ideal for sweat, lip gloss, vinyl, and latex.", "微細法線の上に独立した平滑な誘電体クリアコートを重ねます。汗・リップグロス・エナメル・ラテックスに最適です。", "미세 법선 위에 독립된 매끄러운 유전체 클리어코트 막을 얹어 땀·립글로스·라텍스 표현에 적합합니다." },
            new[] { "透明漆光滑度", "Clearcoat Smoothness", "クリアコート滑らかさ", "클리어코트 매끄러움" },
            new[] { "表層透明薄膜的銳利程度；即使底層有毛孔或皮革紋，這層反光依然光滑。", "Sharpness of the upper clearcoat lobe; stays smooth even over bumpy pores or leather grain.", "上層クリアコートの鋭さ。下地に毛穴や革シボがあっても滑らかなハイライトを保ちます。", "상층 클리어코트 하이라이트의 선명도. 아래층에 모공이나 가죽 요철이 있어도 매끄러운 광택을 유지합니다." },
            new[] { "濕潤深邃度", "Wetness Darkening", "濡れ深み効果", "젖음 채도 깊이" },
            new[] { "模擬水分或油脂滲入後折射率變化帶來的底色加深與飽滿感。", "Simulates moisture or oil darkening and saturating the underlying diffuse albedo.", "水分や油分による屈折率変化で下地の色が深く鮮やかになる濡れ質感を再現します。", "수분이나 유분 침투에 따른 굴절률 변화로 바탕색이 깊고 진해지는 젖음 질감을 표현합니다." },
            new[] { "透膚／丹數邊緣", "Sheer & Denier", "シアー・デニール", "시어 및 데니아" },
            new[] { "透膚丹數感", "Sheer / Denier Strength", "シアー・デニール感", "시어 / 데니아 강도" },
            new[] { "正視時透出底層膚色與材質，斜看邊緣時漸變為濃郁紗線色；適合黑絲襪、薄紗、絲絨。", "Reveals base skin/albedo head-on while shifting toward dense tinted fiber along grazing curves; ideal for tights, chiffon, and velvet.", "正面からは下地や肌が透け、斜め縁では濃い繊維色へ遷移します。タイツ・シフォン・ベルベットに最適です。", "정면에서는 피부와 바탕색이 비치고 측면 가장자리로 갈수록 짙은 원사 색으로 변해 스타킹·쉬폰·벨벳에 적합합니다." },
            new[] { "邊緣紗線顏色", "Sheer Rim Color", "シアー縁カラー", "시어 가장자리 색상" },
            new[] { "透膚邊緣收斂", "Sheer Edge Tightness", "シアー縁収束", "시어 가장자리 집중" },
            new[] { "控制正視透明區域與斜角濃密邊緣的過渡陡峭度。", "Controls the steepness between the sheer front view and the dense grazing rim.", "正面の透け感と斜め縁の濃さの切り替わりの急峻さを調整します。", "정면의 비침과 측면 가장자리 밀도 사이의 전환 기울기를 조절합니다." },

            // PCSS-Only mode, Depth Source lock/restore, unified lilMCR/ container & migration
            new[] { "轉換模式", "Conversion mode", "変換モード", "변환 모드" },
            new[] { "完整模式（AO / 接觸影 / 深度光）", "Full mode (AO / Contact Shadow / Depth Light)", "フルモード（AO・接触影・深度ライト）", "전체 모드 (AO / 접촉 그림자 / 깊이 라이트)" },
            new[] { "啟用完整 lilMCR 深度功能並建立 lilMCR_DepthSource（使用深度貼圖）。", "Enables full lilMCR depth features and creates lilMCR_DepthSource (uses the camera depth texture).", "lilMCR のすべての深度機能を有効にし、lilMCR_DepthSource を作成します（深度テクスチャを使用）。", "lilMCR 전체 깊이 기능을 켜고 lilMCR_DepthSource를 생성합니다 (깊이 텍스처 사용)." },
            new[] { "僅 PCSS（零深度・1 燈 Poor）", "PCSS-Only (Zero Depth · 1 Light Poor)", "PCSS のみ（深度負荷ゼロ・1 ライト Poor）", "PCSS 전용 (깊이 부하 0 · 1 라이트 Poor)" },
            new[] { "僅使用 PCSS 柔影，關閉所有深度功能（_MCR_NO_DEPTH_FX）且不建立深度光源，維持 1 盞燈（Poor）與零深度貼圖負擔。", "Uses PCSS soft shadows only: disables all depth features (_MCR_NO_DEPTH_FX) without a depth light, keeping 1 light (Poor) and zero depth-texture overhead.", "PCSS ソフトシャドウのみを使用します。深度機能をすべてオフ（_MCR_NO_DEPTH_FX）にして深度ライトを作成せず、1 ライト（Poor）・深度テクスチャ負荷ゼロを維持します。", "PCSS 부드러운 그림자만 사용합니다. 모든 깊이 기능을 끄고(_MCR_NO_DEPTH_FX) 깊이 라이트를 만들지 않아 1 라이트(Poor)와 깊이 텍스처 부하 0을 유지합니다." },
            new[] { "僅 PCSS 轉換", "PCSS-Only Convert", "PCSS のみ変換", "PCSS 전용 변환" },
            new[] { "僅 PCSS 模式會關閉 AO、接觸陰影、深度輪廓光與埋入並啟用零深度變體（零 _CameraDepthTexture 負擔），不建立深度光源，讓角色僅保留 1 盞 PCSS 專用燈（維持 Poor 等級）。", "PCSS-Only mode disables AO, Contact Shadow, Depth Rim and Uzumore, enables the zero-depth variant (zero _CameraDepthTexture cost), and omits the depth light so the avatar keeps only 1 PCSS light (Poor rank).", "PCSS のみモードは AO・接触影・深度リムライト・埋もれをオフにして深度ゼロ変種を有効化し、深度ライトを作成せず PCSS 専用ライト 1 灯のみ（Poor ランク）に抑えます。", "PCSS 전용 모드는 AO, 접촉 그림자, 깊이 림 라이트, 파묻힘을 끄고 깊이 제로 변형을 활성화하며 깊이 라이트를 만들지 않아 PCSS 전용 라이트 1개(Poor 등급)만 유지합니다." },
            new[] { "轉換後自動套用 lilMCR PCSS（建立專用聚光燈並切換 PCSS 著色器）", "Automatically apply lilMCR PCSS after conversion (adds spot light and switches to PCSS shaders)", "変換後に lilMCR PCSS を自動適用（専用スポットライトを追加し PCSS シェーダーへ切替）", "변환 후 lilMCR PCSS 자동 적용 (전용 스포트라이트 추가 및 PCSS 셰이더 전환)" },
            new[] { "尚未偵測到 lilMCR_PCSS 資料夾。仍可轉換為零深度 lilMCR 材質，匯入 lilMCR_PCSS 後再套用即可。", "lilMCR_PCSS folder was not detected. You can still convert to zero-depth lilMCR materials and apply lilMCR PCSS after importing it.", "lilMCR_PCSS フォルダが見つかりません。深度ゼロの lilMCR マテリアルへ変換し、後で lilMCR_PCSS を導入して適用できます。", "lilMCR_PCSS 폴더가 감지되지 않았습니다. 깊이 제로 lilMCR 머티리얼로 먼저 변환한 뒤 lilMCR_PCSS를 임포트해 적용할 수 있습니다." },
            new[] { "僅 PCSS 模式不建立深度光源，深度功能全關並啟用零深度變體。", "PCSS-Only mode does not create a depth light; depth features stay off with the zero-depth variant enabled.", "PCSS のみモードは深度ライトを作成せず、深度機能をすべてオフにして深度ゼロ変種を有効にします。", "PCSS 전용 모드는 깊이 라이트를 만들지 않으며 모든 깊이 기능을 끄고 깊이 제로 변형을 활성화합니다." },
            new[] { "開始僅 PCSS 轉換（{0} 個材質）", "Convert for PCSS-Only ({0} material(s))", "PCSS のみ変換を開始（{0} 個のマテリアル）", "PCSS 전용 변환 시작 (머티리얼 {0}개)" },
            new[] { "開始僅 PCSS 轉換", "Convert for PCSS-Only", "PCSS のみ変換を開始", "PCSS 전용 변환 시작" },
            new[] { "僅 PCSS 轉換完成！轉換 {0}、重置 {1}、略過 {2}（未建立深度光源，已啟用零深度變體）。", "PCSS-Only conversion complete! Converted {0}, reset {1}, skipped {2} (no depth light created; zero-depth variant enabled).", "PCSS のみ変換が完了しました！変換 {0}、リセット {1}、スキップ {2}（深度ライト未作成・深度ゼロ変種を有効化）。", "PCSS 전용 변환 완료! 변환 {0}, 초기화 {1}, 건너뜀 {2} (깊이 라이트 미생성, 깊이 제로 변형 활성화)." },
            new[] { "已自動套用 lilMCR PCSS。", "lilMCR PCSS was automatically applied.", "lilMCR PCSS を自動で適用しました。", "lilMCR PCSS를 자동으로 적용했습니다." },
            new[] { "需深度光源", "Depth Light required", "深度ライト必要", "깊이 라이트 필요" },
            new[] { "深度光源：已就緒", "Depth Light: Ready", "深度ライト：有効", "깊이 라이트: 준비됨" },
            new[] { "深度光源：已停用", "Depth Light: Disabled", "深度ライト：無効", "깊이 라이트: 비활성" },
            new[] { "深度光源：未安裝", "Depth Light: Missing", "深度ライト：未導入", "깊이 라이트: 미설치" },
            new[] { "安裝深度光源", "Install Depth Light", "深度ライトを追加", "깊이 라이트 설치" },
            new[] { "移除深度光源", "Remove Depth Light", "深度ライトを削除", "깊이 라이트 제거" },
            new[] { "這個角色的材質、動畫和選單都沒有用到深度光源，但它仍會算 1 盞燈，也會增加顯示卡的負擔。如果角色上有其他著色器需要它，請保留。", "No material, animation or menu of this avatar uses the Depth Light. It still counts as 1 light and costs GPU time. Keep it if another shader on the avatar needs it.", "このアバターのマテリアル・アニメーション・メニューは、どれも深度ライトを使っていません。それでもライト 1 灯として数えられ、GPU の負荷にもなります。ほかのシェーダーが必要とする場合は残してください。", "이 아바타의 머티리얼, 애니메이션, 메뉴는 깊이 라이트를 사용하지 않습니다. 그래도 라이트 1개로 계산되고 GPU 부담도 생깁니다. 아바타의 다른 셰이더에 필요하다면 그대로 두세요." },
            new[] { "重新啟用深度光源", "Re-enable Depth Light", "深度ライトを再有効化", "깊이 라이트 다시 켜기" },
            new[] { "一鍵安裝深度光源並解鎖", "Install Depth Light & Unlock", "ワンクリックで深度ライトを追加して解除", "원클릭으로 깊이 라이트 설치 및 잠금 해제" },
            new[] { "一鍵重新啟用深度光源", "Re-enable Depth Light & Unlock", "ワンクリックで深度ライトを再有効化", "원클릭으로 깊이 라이트 다시 켜기" },
            new[] { "關閉深度功能（切換為純 PCSS）", "Disable Depth Features (PCSS-Only)", "深度機能をオフ（PCSS のみに切替）", "깊이 기능 끄기 (PCSS 전용 전환)" },
            new[] { "此角色的深度光源（lilMCR_DepthSource）目前已停用，遮蔽、接觸陰影與深度輪廓光無法運作。", "This avatar's Depth Light (lilMCR_DepthSource) is currently disabled. Occlusion, Contact Shadow, and Depth Rim cannot work.", "このアバターの深度ライト（lilMCR_DepthSource）は現在無効のため、遮へい・接触影・深度リムライトは機能しません。", "이 아바타의 깊이 라이트(lilMCR_DepthSource)가 비활성 상태라 차폐, 접촉 그림자, 깊이 림 라이트가 작동하지 않습니다." },
            new[] { "此角色目前沒有深度光源（僅 PCSS 模式或已移除），遮蔽、接觸陰影與深度輪廓光無法運作。", "This avatar has no Depth Light (PCSS-Only mode or removed). Occlusion, Contact Shadow, and Depth Rim cannot work.", "このアバターには深度ライトがありません（PCSS のみモードまたは削除済み）。遮へい・接触影・深度リムライトは機能しません。", "이 아바타에는 깊이 라이트가 없습니다 (PCSS 전용 모드 또는 삭제됨). 차폐, 접촉 그림자, 깊이 림 라이트가 작동하지 않습니다." },
            new[] { "此角色目前沒有深度光源（僅 PCSS 模式）；建立世界落影時會自動加入 lilMCR_DepthSource（+1 盞 Directional Light）。", "This avatar currently has no Depth Light (PCSS-Only mode); creating World Shadow will automatically add lilMCR_DepthSource (+1 Directional Light).", "このアバターには現在深度ライトがありません（PCSS のみモード）。ワールド影を作成すると lilMCR_DepthSource（Directional Light +1）が自動で追加されます。", "이 아바타에는 현재 깊이 라이트가 없습니다 (PCSS 전용 모드). 월드 그림자를 생성하면 lilMCR_DepthSource(Directional Light +1)가 자동으로 추가됩니다." },
            new[] { "重置為預設值會開啟深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。", "Resetting to defaults enables depth features (Occlusion / Contact Shadow / Depth Rim), but this avatar currently has no Depth Light.", "既定値に戻すと深度機能（遮へい・接触影・深度リムライト）がオンになりますが、このアバターには深度ライトがありません。", "기본값으로 초기화하면 깊이 기능(차폐/접촉 그림자/깊이 림 라이트)이 켜지지만, 이 아바타에는 깊이 라이트가 없습니다." },
            new[] { "貼上的設定包含深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。", "The pasted settings include depth features (Occlusion / Contact Shadow / Depth Rim), but this avatar currently has no Depth Light.", "貼り付ける設定には深度機能（遮へい・接触影・深度リムライト）が含まれますが、このアバターには深度ライトがありません。", "붙여넣을 설정에 깊이 기능(차폐/접촉 그림자/깊이 림 라이트)이 포함되어 있지만, 이 아바타에는 깊이 라이트가 없습니다." },
            new[] { "套用品質檔次會開啟深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。", "Applying a quality tier enables depth features (Occlusion / Contact Shadow / Depth Rim), but this avatar currently has no Depth Light.", "品質プリセットを適用すると深度機能（遮へい・接触影・深度リムライト）がオンになりますが、このアバターには深度ライトがありません。", "품질 프리셋을 적용하면 깊이 기능(차폐/접촉 그림자/깊이 림 라이트)이 켜지지만, 이 아바타에는 깊이 라이트가 없습니다." },
            new[] { "來源材質包含深度功能（遮蔽／接觸陰影／深度輪廓光），但此角色目前缺少深度光源。", "The source material enables depth features (Occlusion / Contact Shadow / Depth Rim), but this avatar currently has no Depth Light.", "コピー元のマテリアルでは深度機能（遮へい・接触影・深度リムライト）がオンですが、このアバターには深度ライトがありません。", "원본 머티리얼에 깊이 기능(차폐/접촉 그림자/깊이 림 라이트)이 켜져 있지만, 이 아바타에는 깊이 라이트가 없습니다." },
            new[] { "安裝深度光源並套用", "Install Depth Light & Apply", "深度ライトを追加して適用", "깊이 라이트 설치 후 적용" },
            new[] { "僅套用非深度設定（保持純 PCSS）", "Apply Non-Depth Settings Only (Keep PCSS-Only)", "深度以外の設定のみ適用（PCSS のみ維持）", "비깊이 설정만 적용 (PCSS 전용 유지)" },
            new[] { "偵測到 {0} 個舊版根目錄物件，可整合至單一 lilMCR/ 資料夾（不影響既有功能）。", "Detected {0} legacy root object(s). You can organize them into a single lilMCR/ folder (existing behavior is preserved).", "旧バージョンのルート直下オブジェクトが {0} 個見つかりました。単一の lilMCR/ フォルダに整理できます（既存機能は維持されます）。", "기존 루트 오브젝트 {0}개가 감지되었습니다. 단일 lilMCR/ 폴더로 정리할 수 있습니다 (기존 기능 유지)." },
            new[] { "整理舊版物件至 lilMCR/ 資料夾", "Organize Legacy Objects into lilMCR/", "旧オブジェクトを lilMCR/ フォルダへ整理", "기존 오브젝트를 lilMCR/ 폴더로 정리" },
            new[] { "角色根目錄沒有需要整理的舊版 lilMCR 物件。", "No legacy lilMCR objects found at the avatar root.", "アバター直下に整理が必要な旧 lilMCR オブジェクトはありません。", "아바타 루트에 정리할 기존 lilMCR 오브젝트가 없습니다." },
            new[] { "有 {0} 個舊版物件屬於 Prefab 內部結構，無法在場景直接搬移。請在 Prefab 模式（Prefab Stage）開啟此角色後再執行整理。", "{0} legacy object(s) belong to a Prefab asset and cannot be reparented in the scene. Open this avatar in Prefab Stage to organize them.", "{0} 個の旧オブジェクトはプレハブ内部構造のためシーン上で直接移動できません。Prefab モード（Prefab Stage）で開いてから整理してください。", "기존 오브젝트 {0}개는 Prefab 내부 구조라 씬에서 직접 이동할 수 없습니다. Prefab 모드(Prefab Stage)에서 열어 정리하세요." },
            new[] { "偵測到下列自訂動畫有引用舊版物件路徑，搬移進 lilMCR/ 後這些動畫路徑可能需要手動更新：\n\n{0}\n是否仍要繼續整理？（可用 Ctrl+Z 復原）", "The following custom animations reference legacy object paths and may need manual path updates after moving into lilMCR/:\n\n{0}\nContinue organizing anyway? (Ctrl+Z to undo)", "次のカスタムアニメーションが旧オブジェクトパスを参照しているため、lilMCR/ への移動後にパス修正が必要になる場合があります：\n\n{0}\nこのまま整理を続けますか？（Ctrl+Z で元に戻せます）", "다음 사용자 지정 애니메이션이 기존 오브젝트 경로를 참조하므로 lilMCR/로 이동한 뒤 경로 수정이 필요할 수 있습니다:\n\n{0}\n계속 정리할까요? (Ctrl+Z로 되돌릴 수 있음)" },
            new[] { "繼續整理", "Continue", "続行", "계속 정리" },
            new[] { "已將 {0} 個舊版物件整理至 lilMCR/ 資料夾。", "Organized {0} legacy object(s) into the lilMCR/ folder.", "{0} 個の旧オブジェクトを lilMCR/ フォルダへ整理しました。", "기존 오브젝트 {0}개를 lilMCR/ 폴더로 정리했습니다." },
            new[] { "已自動更新 {0} 個世界落影動畫片段路徑。", "Automatically updated paths in {0} World Shadow animation clip(s).", "ワールド影のアニメーションクリップ {0} 個のパスを自動更新しました。", "월드 그림자 애니메이션 클립 {0}개의 경로를 자동 업데이트했습니다." },
            new[] { "另有 {0} 個物件屬於 Prefab 內部結構而略過（如需整理請在 Prefab 模式中執行）。", "Skipped {0} object(s) inside a Prefab instance (open Prefab Stage to organize them).", "他に {0} 個のオブジェクトはプレハブ内部構造のためスキップしました（整理する場合は Prefab モードで実行してください）。", "다른 오브젝트 {0}개는 Prefab 내부 구조라 건너뛰었습니다 (정리하려면 Prefab 모드에서 실행하세요)." },
            new[] { "有 {0} 個模組屬於 Prefab 內部結構無法直接移除（如需移除請在 Prefab 模式操作）。", "{0} module(s) belong to a Prefab instance and could not be removed directly (open Prefab Stage to remove them).", "{0} 個のモジュールはプレハブ内部構造のため直接削除できませんでした（削除する場合は Prefab モードで操作してください）。", "모듈 {0}개는 Prefab 내부 구조라 직접 제거할 수 없었습니다 (제거하려면 Prefab 모드에서 작업하세요)." },
            new[] { "光照調節器屬於 Prefab 內部結構，請在 Prefab 模式（Prefab Stage）中移除。", "The Light Adjuster belongs to a Prefab instance. Open Prefab Stage to remove it.", "ライト調整はプレハブ内部構造のため、Prefab モード（Prefab Stage）で削除してください。", "라이트 조절기는 Prefab 내부 구조입니다. Prefab 모드(Prefab Stage)에서 제거하세요." },
            new[] { "世界落影物件屬於 Prefab 內部結構，請在 Prefab 模式（Prefab Stage）中移除。", "The World Shadow object belongs to a Prefab instance. Open Prefab Stage to remove it.", "ワールド影オブジェクトはプレハブ内部構造のため、Prefab モード（Prefab Stage）で削除してください。", "월드 그림자 오브젝트는 Prefab 내부 구조입니다. Prefab 모드(Prefab Stage)에서 제거하세요." },
            new[] { "既有的世界落影物件屬於 Prefab 內部結構，請先在 Prefab 模式（Prefab Stage）開啟此角色後再更新。", "The existing World Shadow object belongs to a Prefab instance. Open this avatar in Prefab Stage before updating.", "既存のワールド影オブジェクトはプレハブ内部構造のため、Prefab モード（Prefab Stage）でこのアバターを開いてから更新してください。", "기존 월드 그림자 오브젝트는 Prefab 내부 구조입니다. 먼저 Prefab 모드(Prefab Stage)에서 이 아바타를 연 뒤 업데이트하세요." },
            // Skin Press
            new[] { "肌膚按壓凹陷", "Skin Press", "肌のへこみ", "피부 눌림" },
            new[] { "透過 VRChat Contacts 即時偵測手指與手掌接觸，在皮膚或布料表面產生平滑凹陷、泛紅與接觸暗影。需於角色加上 MacaronIndent 元件並使用 NDMF 建置。", "Deforms skin or cloth smoothly with blush and proximity shading using VRChat Contacts. Requires the MacaronIndent component and NDMF at build time.", "VRChat Contacts を用いて指や手の接触を検出し、肌や衣装を滑らかに凹ませて赤みと接触影を加えます。MacaronIndent コンポーネントと NDMF ビルドが必要です。", "VRChat Contacts로 손가락·손 접촉을 감지해 피부나 의상에 부드러운 함몰과 홍조·접촉 음영을 만듭니다. MacaronIndent 컴포넌트와 NDMF 빌드가 필요합니다." },
            new[] { "預設風格", "Presets", "プリセット", "프리셋" },
            new[] { "柔和臉部", "Soft Face", "やわらか顔", "부드러운 얼굴" },
            new[] { "彈性肌膚", "Elastic Skin", "弾力肌", "탄력 피부" },
            new[] { "Q彈軟綿", "Plush Cheek", "もちもち頬", "말랑 볼" },
            new[] { "布料衣物", "Cloth", "布・衣装", "의상 천" },
            new[] { "凹陷總強度", "Indent Amount", "凹みの強さ", "함몰 강도" },
            new[] { "最大凹陷深度 (m)", "Max Depth (m)", "最大凹み深さ (m)", "최대 함몰 깊이 (m)" },
            new[] { "臉部或眼周建議 0.004~0.006m，身體或軟綿部位建議 0.008~0.013m；過深易造成薄片穿模。", "0.004–0.006 m is recommended around the face/eyes, and 0.008–0.013 m for body or plush areas; excessive depth can clip thin layers.", "顔や目元には 0.004〜0.006 m、体や柔らかい部位には 0.008〜0.013 m を推奨します。深すぎると薄い面が突き抜けることがあります。", "얼굴·눈가는 0.004~0.006m, 신체·부드러운 부위는 0.008~0.013m를 권장하며 너무 깊으면 얇은 부위가 관통될 수 있습니다." },
            new[] { "邊緣柔和度 (m)", "Edge Softness (m)", "境界の滑らかさ (m)", "경계 부드러움 (m)" },
            new[] { "凹陷曲線軟硬", "Curve Sharpness", "凹みカーブの硬さ", "함몰 곡선 선명도" },
            new[] { "小於 1 較圓潤平緩（適合臉頰），大於 1 較集中俐落（適合布料）。", "Values below 1 give a wider, gentler slope (cheeks); values above 1 tighten the profile (cloth).", "1 未満で広く丸みのある傾斜（頬向け）、1 超で引き締まった輪郭（布向け）になります。", "1 미만은 넓고 둥근 곡선(볼 적합), 1 초과는 또렷한 곡선(의상 적합)이 됩니다." },
            new[] { "周圍擠出膨脹", "Volume Bulge", "周囲の盛り上がり", "주변 밀림 팽창" },
            new[] { "橫向擠壓展開", "Sideways Squish", "横方向の押し広がり", "가로 눌림 퍼짐" },
            new[] { "被壓處外圍順著表面橫向微微推開，呈現柔軟肉感。", "Gently spreads surrounding skin laterally along the surface for a soft plush feel.", "押された周囲の肌を表面に沿ってわずかに外へ押し広げ、柔らかな肉感を出します。", "눌린 주변 피부를 표면 방향으로 살짝 밀어 부드러운 볼륨감을 만듭니다." },
            new[] { "法線變形強度", "Normal Strength", "法線変形強度", "노멀 변형 강도" },
            new[] { "控制凹陷內側的光影折角，調低可避免卡通賽璐璐陰影過銳或生硬破面。", "Controls shading curvature inside the dent; lowering avoids harsh cel-shading edges.", "凹み内側の陰影の曲がり具合を調整します。下げるとトゥーン影のギザつきを抑えられます。", "함몰 내부 음영 굴곡 강도를 조절합니다. 낮추면 셀 음영 각짐을 줄일 수 있습니다." },
            new[] { "薄片／背面防穿透", "Thin / Backface Protection", "薄面・裏側の貫通防止", "얇은 면 / 뒷면 관통 방지" },
            new[] { "衰減背面與側邊法線方向的位移，避免眼皮、睫毛或薄層衣物在擠壓時反穿破圖。", "Fades displacement on back-facing or thin rims so eyelids, lashes, and thin fabric do not clip inward.", "裏向きや側面法線の変位を抑え、まぶた・まつ毛・薄い布が内側に突き抜けて破綻するのを防ぎます。", "뒷면·측면 법선 방향 변위를 줄여 눈꺼풀·속눈썹·얇은 천이 안쪽으로 뚫리는 현상을 방지합니다." },
            new[] { "凹陷泛紅與色澤", "Pressure Blush & Tint", "押圧の赤み・色合い", "압력 홍조 및 색조" },
            new[] { "泛紅／變色強度", "Blush / Tint Strength", "赤み・色変化の強さ", "홍조 / 색조 강도" },
            new[] { "受壓處柔和帶出紅潤或指定色調；柔和混合模式會跟隨現場亮度，在暗房不會不自然發亮。", "Blends a soft blush or tint into pressed skin; Soft Blush follows world lighting so it never glows in dark worlds.", "押された部分に自然な赤みや色味を加えます。ソフトブレンドはワールドの明るさに追従し、暗いワールドでも浮きません。", "눌린 부위에 자연스러운 홍조나 색조를 더합니다. 부드러운 혼합은 월드 밝기에 맞춰 어두운 곳에서도 뜨지 않습니다." },
            new[] { "泛紅／變色顏色", "Blush / Tint Color", "赤み・色変化の色", "홍조 / 색조 색상" },
            new[] { "泛紅混合模式", "Blush Blend Mode", "赤みブレンド方式", "홍조 혼합 모드" },
            new[] { "柔和混合", "Soft Blush", "ソフトブレンド", "부드러운 혼합" },
            new[] { "色彩相乘", "Multiply", "乗算", "곱하기" },
            new[] { "柔光提暖", "Warm Subsurface", "ウォーム透過", "따뜻한 투과" },
            new[] { "泛紅範圍柔和度", "Blush Softness", "赤みの広がり", "홍조 부드러움" },
            new[] { "立體明暗與手部陰影", "Crease & Hand Shadow", "立体陰影・手の影", "입체 음영 및 손 그림자" },
            new[] { "凹陷立體陰影", "Crease Shading", "凹み立体陰影", "함몰 입체 음영" },
            new[] { "在凹陷邊緣與谷底加上乾淨柔和的微陰影，強調按壓立體感。", "Adds clean soft crease shading along the depressed bowl to accentuate depth.", "凹みの内側にすっきりとした柔らかい陰影を加え、押された立体感を引き立てます。", "함몰 안쪽과 경계에 깔끔한 음영을 더해 눌린 입체감을 강조합니다." },
            new[] { "立體陰影顏色", "Crease Color", "立体陰影の色", "입체 음영 색상" },
            new[] { "接觸大小與遮罩", "Contact Size & Mask", "接触サイズとマスク", "접촉 크기 및 마스크" },
            new[] { "手指半徑倍率", "Finger Radius Scale", "指半径倍率", "손가락 반지름 배율" },
            new[] { "手掌大小倍率", "Palm Scale", "手のひら倍率", "손바닥 배율" },
            new[] { "自訂接觸半徑 (m)", "Custom Sender Radius (m)", "カスタム半径 (m)", "사용자 지정 반지름 (m)" },
            new[] { "自訂接觸高度 (m)", "Custom Sender Height (m)", "カスタム高さ (m)", "사용자 지정 높이 (m)" },
            new[] { "避免自己的手壓扁自己", "Prevent Self-Hand Crush", "自分の手同士の潰れを防止", "자기 손끼리 눌림 방지" },
            new[] { "手部陰影強度", "Hand Shadow Intensity", "手の影の強さ", "손 그림자 강도" },
            new[] { "手部陰影顏色", "Hand Shadow Color", "手の影の色", "손 그림자 색상" },
            new[] { "陰影帶入底色", "Shadow Albedo Tint", "影のベース色反映", "그림자 기본색 반영" },
            new[] { "讓凹陷陰影融合材質原本底色，呈現乾淨通透的膚色加深而非灰黑髒污。", "Tints indent shadows with the underlying surface color for clean translucent shading instead of muddy gray.", "凹み影に元テクスチャの色味を混ぜ、灰黒く濁らない透明感のある陰影にします。", "함몰 그림자에 원래 재질 색을 섞어 탁한 회색 대신 깨끗한 음영으로 만듭니다." },
            new[] { "手部陰影範圍", "Hand Shadow Range", "手の影の範囲", "손 그림자 범위" },
            new[] { "手部陰影柔和度", "Hand Shadow Softness", "手の影の柔らかさ", "손 그림자 부드러움" },
            new[] { "遮罩來源", "Mask Source", "マスクソース", "마스크 소스" },
            new[] { "專用遮罩貼圖", "Dedicated Mask", "専用マスク", "전용 마스크" },
            new[] { "共用整體遮罩 G 通道", "Shared Global Mask (G)", "全体マスク G チャンネル", "전체 마스크 G 채널" },
            new[] { "凹陷遮罩", "Indent Mask", "凹みマスク", "함몰 마스크" },
            new[] { "白 = 可凹陷、黑 = 排除（R 通道）。建議將眼皮與睫毛周圍塗黑排除。", "White = indents, black = excluded (R channel). Painting eyelids/lashes black is recommended.", "白 = 凹む・黒 = 除外（R チャンネル）。まぶたやまつ毛周りは黒く除外するとより安定します。", "흰색 = 함몰, 검은색 = 제외 (R 채널). 눈꺼풀·속눈썹 주변은 검게 제외하는 것을 권장합니다." },
            new[] { "凹陷遮罩強度", "Indent Mask Amount", "凹みマスク強さ", "함몰 마스크 강도" },
            new[] { "此角色尚未掛載 MacaronIndent 元件。可透過上方選單「Macaron/Skin Press 肌のへこみ」加入以啟用 Contacts 接收與 NDMF 平滑法線烘焙。", "This avatar does not have a MacaronIndent component yet. Add it via 'Macaron/Skin Press 肌のへこみ' to enable VRChat Contacts reception and NDMF smooth-normal baking.", "このアバターには MacaronIndent コンポーネントが未設定です。上部メニュー「Macaron/Skin Press 肌のへこみ」から追加すると、Contacts 受信と NDMF スムース法線ベイクが有効になります。", "이 아바타에는 아직 MacaronIndent 컴포넌트가 없습니다. 상단 메뉴 'Macaron/Skin Press 肌のへこみ'에서 추가해 Contacts 수신 및 NDMF 스무스 노멀 베이크를 활성화하세요." },
            new[] { " 未安裝 Modular Avatar：僅建立元件，沒有遊戲內開關。", " Modular Avatar is not installed: component added without an in-game menu toggle.", " Modular Avatar 未導入：コンポーネントのみ追加（ゲーム内スイッチなし）。", " Modular Avatar 미설치: 컴포넌트만 추가되었으며 게임 내 토글은 없습니다." },
            new[] { " 已併入 lilMCR 總開關（不額外新增獨立開關）。", " Linked to the unified lilMCR Master Switch (no separate toggle).", " 統合された lilMCR マスタースイッチに連動しました（個別トグルなし）。", " 통합 lilMCR 마스터 스위치에 연동되었습니다 (개별 토글 없음)." },
            new[] { " 光照調節器未包含總開關：Skin Press 維持常開。", " The Light Adjuster has no master switch: Skin Press stays on.", " ライト調整にマスタースイッチが含まれていないため、肌のへこみは常にオンです。", " 라이트 조절기에 마스터 스위치가 없어 피부 눌림은 항상 켜져 있습니다." },
            new[] { "開啟 Skin Press 設定視窗…", "Open Skin Press Window…", "肌のへこみ設定ウィンドウを開く…", "피부 눌림 설정 창 열기…" },
            new[] { "此半透明／折射材質同時啟用了「部位細節」、凹陷遮罩與其他遮罩，可能超過 DX11 的 64 張貼圖上限。Refraction 材質建議將凹陷遮罩來源改為「共用整體遮罩 G 通道」（並清除專用凹陷遮罩），或改用 Cutout／關閉部位細節。", "Enabling Part Detail together with Skin Press and dedicated masks on this transparent / refraction material may exceed DX11's 64-texture limit. For Refraction materials, switch Indent Mask Source to Shared Global Mask (G) and clear the dedicated mask, or use Cutout / turn off Part Detail.", "この半透明／屈折マテリアルで「部位ディテール」・肌のへこみ・専用マスクを同時に有効にすると、DX11 の 64 テクスチャ上限を超える場合があります。Refraction マテリアルでは凹みマスクソースを「全体マスク G チャンネル」に変更（専用マスクを解除）するか、Cutout の使用／部位ディテールのオフをお勧めします。", "이 반투명/굴절 머티리얼에서 '부위 디테일', 피부 눌림, 전용 마스크를 함께 켜면 DX11의 64 텍스처 제한을 초과할 수 있습니다. Refraction 머티리얼은 함몰 마스크 소스를 '전체 마스크 G 채널'로 바꾸거나(전용 마스크 해제) Cutout 사용 또는 부위 디테일을 끄는 것을 권장합니다." },
            // Unified & simplified Skin Press UI
            new[] { "凹陷深度 (m)", "Depth (m)", "深さ (m)", "함몰 깊이 (m)" },
            new[] { "按下去有多深。臉部建議 0.004~0.006m，身體軟綿部位建議 0.008~0.012m。", "How deep the surface presses in. Recommended: 0.004–0.006 m for face, 0.008–0.012 m for soft body.", "どれだけ深く凹むかを設定します。顔には 0.004〜0.006 m、柔らかな体には 0.008〜0.012 m を推奨します。", "표면이 들어가는 깊이입니다. 얼굴은 0.004~0.006m, 부드러운 신체는 0.008~0.012m를 권장합니다." },
            new[] { "柔軟範圍 (m)", "Softness (m)", "広がり・柔らかさ (m)", "부드러운 범위 (m)" },
            new[] { "凹陷擴散多寬、邊緣有多柔和。", "How wide and smoothly the dent fades out.", "凹みがどれだけ広く滑らかに広がるかを調整します。", "함몰이 얼마나 넓고 부드럽게 퍼지는지 조절합니다." },
            new[] { "周圍擠出", "Side Bulge", "周囲のふくらみ", "주변 밀림" },
            new[] { "手指旁邊微微鼓起的肉感。", "Soft displaced skin bulge rising around the finger.", "指の周りに押し出される柔らかなふくらみを加えます。", "손가락 주변으로 살짝 밀려 올라오는 살결 느낌을 줍니다." },
            new[] { "按壓泛紅", "Pressure Blush", "押圧の赤み", "압력 홍조" },
            new[] { "受壓處帶出的紅潤或變色程度，右側可選顏色。柔和混合模式會跟隨現場亮度，在暗房不會不自然發亮。", "Blush strength and color (swatch on the right) in the pressed area. Soft Blush follows world lighting.", "押された部分の赤みの強さと色（右の枠）です。ソフトブレンドは周囲の明るさに馴染みます。", "눌린 부위의 홍조 강도와 색상(오른쪽)입니다. 부드러운 혼합은 주변 조명에 자연스럽게 맞춰집니다." },
            new[] { "接觸陰影", "Contact Shadow", "接触影", "접촉 그림자" },
            new[] { "手指靠近時的乾淨接觸陰影，右側可選陰影色。", "Clean proximity shadow intensity and tint color (swatch on the right).", "指が近づいたときのクリアな接触影の強さと色（右の枠）です。", "손이 가까워질 때 생기는 깔끔한 접촉 그림자 강도와 색상(오른쪽)입니다." },
            new[] { "排除遮罩", "Area Mask", "範囲マスク", "영역 마스크" },
            new[] { "變形細節", "Deformation Details", "変形の詳細", "변형 세부 설정" },
            new[] { "泛紅細節", "Blush Details", "赤みの詳細", "홍조 세부 설정" },
            new[] { "陰影細節", "Shadow Details", "影の詳細", "그림자 세부 설정" },
            new[] { "手部大小與遮罩", "Hand Scale & Mask", "手のサイズとマスク", "손 크기 및 마스크" },
            new[] { "多材質數值混合（拖曳下方滑桿可統一）", "Mixed values across materials (adjust below to unify)", "複数マテリアルで値が異なります（下の操作で統一）", "머티리얼별 값이 다릅니다(아래에서 조정해 통일)" },
            new[] { "目前未啟用（勾選上方開關即可即時預覽效果）", "Disabled (enable above to preview indentation)", "オフ（上のスイッチをオンにするとプレビューされます）", "꺼짐(위 스위치를 켜면 바로 미리보기됩니다)" },
            new[] { "深度 {0:0.0} mm · 柔軟 {1:0.0} mm · 擠出 {2:0}%", "Depth {0:0.0} mm · Softness {1:0.0} mm · Bulge {2:0}%", "深さ {0:0.0} mm · 広がり {1:0.0} mm · ふくらみ {2:0}%", "깊이 {0:0.0} mm · 범위 {1:0.0} mm · 밀림 {2:0}%" },
            new[] { "陰影", "Shadow", "影", "그림자" },
            new[] { "泛紅", "Blush", "赤み", "홍조" },
            new[] { "此角色尚未加入 Skin Press（需掛載接收器並自動連動總開關）。", "Skin Press is not added to this avatar yet (adds the Contact receiver and links the Master Switch).", "このアバターにはまだ Skin Press が追加されていません（Contact 受信設定とマスタースイッチ連動を追加します）。", "이 아바타에 아직 Skin Press가 추가되지 않았습니다(Contact 수신기와 마스터 스위치 연동을 자동 추가합니다)." },
            new[] { "一鍵加入 Skin Press 到角色", "Add Skin Press to Avatar (1-Click)", "アバターにワンクリックで Skin Press を追加", "원클릭으로 아바타에 Skin Press 추가" },
            new[] { "Skin Press：已啟用", "Skin Press: Active", "Skin Press：有効", "Skin Press: 활성" },
            new[] { "Skin Press：未加入", "Skin Press: Not Added", "Skin Press：未追加", "Skin Press: 미추가" },
            new[] { "一鍵加入 Skin Press", "Add Skin Press (1-Click)", "Skin Press をワンクリック追加", "Skin Press 원클릭 추가" },
            new[] { "展開 Skin Press 設定", "Open Skin Press Section", "Skin Press 設定を開く", "Skin Press 설정 펼치기" },
            new[] { "在 lilMCR 統一設定中調整…", "Adjust in lilMCR Batch Settings…", "lilMCR 一括設定でまとめて調整…", "lilMCR 통합 설정에서 조정…" },
            new[] { "一鍵在角色加上 Skin Press 接收器、自動連動 lilMCR 總開關，並智慧開啟皮膚材質。", "One click adds the Skin Press receiver to the avatar, binds it to the lilMCR Master Switch, and auto-enables skin materials.", "ワンクリックで Skin Press 受信コンポーネント追加・lilMCR マスタースイッチ連動・肌マテリアル有効化を行います。", "원클릭으로 Skin Press 수신기 추가, lilMCR 마스터 스위치 자동 연동, 피부 머티리얼 활성화를 수행합니다." },
            new[] { "一鍵加入 Skin Press（自動連動總開關＋開啟皮膚）", "Add Skin Press (Auto-Link Master Switch + Skin)", "Skin Press をワンクリック追加（総スイッチ連動＋肌有効化）", "원클릭 Skin Press 추가 (마스터 스위치 + 피부 자동 켜기)" },
            new[] { "加入 Skin Press", "Add Skin Press", "Skin Press を追加", "Skin Press 추가" },
            new[] { " 未安裝 VRChat SDK：僅建立元件，沒有遊戲內開關。", " VRChat SDK is not installed: component added without an in-game toggle.", " VRChat SDK 未導入：コンポーネントのみ追加（ゲーム内スイッチなし）。", " VRChat SDK 미설치: 컴포넌트만 추가되었으며 게임 내 토글은 없습니다." },

            // Offset Rim, halftone, droplets, transmission and shadow pattern
            new[] { "輪廓光類型", "Rim type", "リムの種類", "림 종류" },
            new[] { "深度輪廓光：沿著前後景交界發光。Offset Rim：光從指定方向照出一道乾淨的邊光，寬度是實際公分，遠近看起來一致。兩種只會計算選中的那一種，各自的設定都會保留。", "Depth Rim Light: glows along every foreground / background edge. Offset Rim: a clean edge light from the direction you choose, with a width in real centimeters that looks the same near and far. Only the selected type is computed; the settings of both are kept.", "深度リムライト：前後の境目に沿って光ります。Offset Rim：指定した方向からのくっきりした縁の光で、幅は実際の cm なので遠近で変わりません。計算されるのは選んだ方だけで、両方の設定は保持されます。", "깊이 림 라이트: 앞뒤 경계를 따라 빛납니다. Offset Rim: 지정한 방향에서 비추는 깔끔한 가장자리 빛으로, 폭이 실제 cm라 거리와 상관없이 같아 보입니다. 선택한 쪽만 계산되며 두 설정은 모두 유지됩니다." },
            new[] { "主光顏色", "Main light color", "メインライトの色", "메인 라이트 색상" },
            new[] { "主光強度", "Main light strength", "メインライトの強さ", "메인 라이트 강도" },
            new[] { "主光方向", "Main light direction", "メインライトの向き", "메인 라이트 방향" },
            new[] { "點擊或拖曳圓盤設定光從哪裡照過來，邊光會出現在同一側。", "Click or drag on the disc to set where the light comes from. The rim appears on the same side.", "円をクリック／ドラッグして光の来る方向を設定します。リムは同じ側に出ます。", "원판을 클릭하거나 드래그해 빛이 오는 방향을 정합니다. 림은 같은 쪽에 나타납니다." },
            new[] { "邊光寬度（公分）", "Rim width (cm)", "リムの幅（cm）", "림 너비 (cm)" },
            new[] { "角色身上的實際寬度，走近或走遠都一樣。貼近看時會自動限制在畫面的一定比例內。", "Real width on the avatar, the same near and far. Very close up it is limited to a part of the screen.", "アバター上の実際の幅で、遠近で変わりません。至近距離では画面に対する割合で自動的に制限されます。", "아바타 위의 실제 폭이라 가까이서나 멀리서나 같습니다. 아주 가까이서는 화면 비율에 맞춰 자동으로 제한됩니다." },
            new[] { "邊緣柔和度", "Edge softness", "縁の柔らかさ", "가장자리 부드러움" },
            new[] { "0 = 俐落的動畫風邊光；1 = 往內慢慢淡掉。", "0 = crisp anime-style edge; 1 = fades out toward the inside.", "0 = くっきりしたアニメ調の縁、1 = 内側へなだらかに消えます。", "0 = 또렷한 애니메이션풍 가장자리, 1 = 안쪽으로 서서히 사라집니다." },
            new[] { "邊光帶入底色", "Rim uses base color", "リムに地色を反映", "림에 밑색 반영" },
            new[] { "第二道光", "Second light", "2 つ目のライト", "두 번째 라이트" },
            new[] { "從另一側再加一道不同顏色的邊光。關閉時不計算。", "Adds another rim in a different color from the other side. Not computed while off.", "反対側から別の色のリムを追加します。オフのときは計算されません。", "반대쪽에서 다른 색의 림을 추가합니다. 꺼져 있으면 계산하지 않습니다." },
            new[] { "第二道光顏色", "Second light color", "2 つ目のライトの色", "두 번째 라이트 색상" },
            new[] { "第二道光強度", "Second light strength", "2 つ目のライトの強さ", "두 번째 라이트 강도" },
            new[] { "第二道光方向", "Second light direction", "2 つ目のライトの向き", "두 번째 라이트 방향" },
            new[] { "模糊兩色界線", "Blur the color border", "2 色の境目をぼかす", "두 색의 경계 흐리게" },
            new[] { "開啟：兩個顏色在交界處慢慢混合。關閉：一條俐落的界線直接分成兩色。", "On: the two colors blend where they meet. Off: one crisp line splits them.", "オン：2 色が境目でなだらかに混ざります。オフ：くっきりした 1 本の線で 2 色に分かれます。", "켜기: 두 색이 만나는 곳에서 서서히 섞입니다. 끄기: 또렷한 선 하나로 두 색이 나뉩니다." },
            new[] { "模糊範圍", "Blur width", "ぼかしの幅", "흐림 범위" },
            new[] { "數值越大，兩個顏色混合的範圍越寬。", "Larger values blend the two colors over a wider part of the outline.", "大きいほど、2 色が混ざる範囲が広がります。", "값이 클수록 두 색이 섞이는 범위가 넓어집니다." },
            new[] { "上下漸層", "Height gradient", "上下グラデーション", "상하 그라데이션" },
            new[] { "關閉", "Off", "オフ", "끄기" },
            new[] { "由上往下", "Top to bottom", "上から下へ", "위에서 아래로" },
            new[] { "由下往上", "Bottom to top", "下から上へ", "아래에서 위로" },
            new[] { "沿著角色身高從不亮漸變到全亮。由上往下：頭部不亮，越往腳越亮；由下往上：腳部不亮，越往頭越亮。", "Goes from no light to full light along the height of the avatar. Top to bottom: dark at the head, brighter toward the feet. Bottom to top: dark at the feet, brighter toward the head.", "アバターの身長に沿って、光なしから全開まで変化します。上から下へ：頭は光らず、足に近いほど明るくなります。下から上へ：足は光らず、頭に近いほど明るくなります。", "아바타의 키를 따라 빛 없음에서 최대 밝기까지 변합니다. 위에서 아래로: 머리는 빛나지 않고 발 쪽으로 갈수록 밝아집니다. 아래에서 위로: 발은 빛나지 않고 머리 쪽으로 갈수록 밝아집니다." },
            new[] { "漸層範圍（身高）", "Gradient range (height)", "グラデーションの範囲（身長）", "그라데이션 범위 (키)" },
            new[] { "下緣", "Lower", "下端", "하단" },
            new[] { "上緣", "Upper", "上端", "상단" },
            new[] { "漸層在身高的哪一段變化。0 = 腳底、1 = 頭頂，範圍以外維持不亮或全亮。", "The part of the body height where the gradient changes. 0 = soles, 1 = top of the head. Outside it the rim stays off or fully lit.", "身長のどの部分で変化するか。0 = 足の裏、1 = 頭頂。範囲の外は光なし、または全開のままです。", "키의 어느 구간에서 변하는지 정합니다. 0 = 발바닥, 1 = 정수리. 범위 밖은 꺼짐 또는 최대 밝기를 유지합니다." },
            new[] { "跟隨光照選單方向", "Follow the light menu", "ライトメニューの向きに追従", "라이트 메뉴 방향 따라가기" },
            new[] { "遊戲內光照選單調整「光源方向」或「陰影方向」的上下左右時，邊光一起轉；兩道光會維持相對位置。兩者都有使用時以光源方向為準。關閉則固定在上面設定的方向。", "When Light Direction or Shadow Direction is changed in the in-game light menu, the rim turns with it; both lights keep their arrangement. If both are in use, Light Direction counts. Off: the rim stays in the direction set above.", "ゲーム内のライトメニューで「光源の向き」または「影の方向」を変えると、リムも一緒に回ります。2 つのライトの位置関係は保たれます。両方を使っている場合は光源の向きが優先されます。オフ：上で設定した向きのままです。", "게임 안 라이트 메뉴에서 '광원 방향'이나 '그림자 방향'을 바꾸면 림도 함께 돌아갑니다. 두 라이트의 위치 관계는 유지됩니다. 둘 다 쓰는 경우 광원 방향이 우선합니다. 끄기: 위에서 정한 방향에 고정됩니다." },
            new[] { "邊光深度門檻 (m)", "Rim depth threshold (m)", "リムの深度しきい値 (m)", "림 깊이 임계값 (m)" },
            new[] { "前後距離超過這個值才會出現邊光。身體上出現多餘的光時調高，手貼近身體卻沒有邊光時調低。", "The rim appears only where the distance behind the edge is larger than this. Raise it when stray light shows on the body, lower it when a hand close to the body gets no rim.", "前後の距離がこの値を超えた所だけにリムが出ます。体に余分な光が出るときは上げ、体に近い手にリムが出ないときは下げます。", "앞뒤 거리가 이 값보다 클 때만 림이 나타납니다. 몸에 불필요한 빛이 보이면 올리고, 몸 가까이 있는 손에 림이 없으면 내리세요." },
            new[] { "PCF 不支援，請切換為 PCSS。", "Not available with PCF. Switch the shadow type to PCSS.", "PCF では使えません。影の種類を PCSS に切り替えてください。", "PCF에서는 지원하지 않습니다. 그림자 종류를 PCSS로 바꾸세요." },
            new[] { "漫畫網點", "Halftone", "漫画トーン", "만화 스크린톤" },
            new[] { "把暗部畫成漫畫印刷的網點。網點大小是實際公分，身上每個部位都一樣大；遠看太小時會自動淡成平均的顏色，不會閃爍。", "Draws the shaded parts as a printed manga screen. Sizes are real centimeters, the same on every body part. When too small to see from far away it fades to the average color instead of flickering.", "暗い部分を漫画のスクリーントーンで描きます。大きさは実際の cm で、どの部位でも同じです。遠くて細かすぎるときは平均の色になじみ、ちらつきません。", "어두운 부분을 만화 인쇄 망점으로 그립니다. 크기는 실제 cm라 모든 부위에서 같습니다. 멀어서 너무 작아지면 평균 색으로 옅어져 깜박이지 않습니다." },
            new[] { "網點樣式", "Style", "トーンの種類", "톤 스타일" },
            new[] { "圓點", "Dots", "ドット", "원형 점" },
            new[] { "斜線", "Lines", "斜線", "사선" },
            new[] { "交叉線", "Cross lines", "クロス線", "교차선" },
            new[] { "菱格", "Diamonds", "ひし形", "마름모" },
            new[] { "波浪", "Waves", "波", "물결" },
            new[] { "手繪排線", "Hand-drawn hatching", "手描きハッチング", "손그림 해칭" },
            new[] { "噴點", "Speckles", "砂目", "스페클" },
            new[] { "星形", "Stars", "星形", "별 모양" },
            new[] { "網點顏色", "Halftone color", "トーンの色", "톤 색상" },
            new[] { "網點大小（公分）", "Halftone size (cm)", "トーンの大きさ（cm）", "톤 크기 (cm)" },
            new[] { "網點和間距一起放大縮小。", "Dots and gaps grow and shrink together.", "点と間隔が一緒に大きく・小さくなります。", "점과 간격이 함께 커지고 작아집니다." },
            new[] { "網點密度", "Halftone density", "トーンの密度", "톤 밀도" },
            new[] { "網點之間的距離，點的大小不變。越大越密、越深；1 = 標準。", "How close the dots are. Their size stays the same. Higher = denser and darker; 1 = standard.", "点どうしの間隔です。点の大きさは変わりません。上げるほど密で濃くなります。1 = 標準。", "점 사이의 간격입니다. 점의 크기는 그대로입니다. 높을수록 촘촘하고 진해집니다. 1 = 기본." },
            new[] { "網點角度", "Halftone angle", "トーンの角度", "톤 각도" },
            new[] { "網點跟著 UV", "Halftone follows UV", "トーンを UV に合わせる", "톤을 UV에 맞추기" },
            new[] { "關閉（建議）：像把網點紙蓋在畫面上，斜線在每個部位、每個面都是同一個方向，角色轉身時線條會在表面上滑動。開啟：網點貼在模型的 UV 上，不會滑動，但方向會跟著 UV 轉。", "Off (recommended): like tone film laid over the picture. Lines run in one direction on every part and face, and slide over the surface when the avatar turns. On: the pattern sticks to the model's UVs and does not slide, but its direction turns with the UVs.", "オフ（推奨）：画面にトーンを重ねたように、どの部位・どの面でも斜線が同じ向きになります。アバターが向きを変えると線は表面を滑ります。オン：モデルの UV に貼り付くので滑りませんが、向きは UV に合わせて変わります。", "끄기(권장): 화면 위에 톤을 덮은 것처럼 모든 부위와 면에서 사선이 같은 방향입니다. 아바타가 돌면 선이 표면 위를 미끄러집니다. 켜기: 모델의 UV에 붙어 미끄러지지 않지만 방향이 UV를 따라 바뀝니다." },
            new[] { "網點強度", "Halftone strength", "トーンの強さ", "톤 강도" },
            new[] { "減少影子", "Less shadow", "影を減らす", "그림자 줄이기" },
            new[] { "覺得影子太多時調高：影子從邊緣往內縮，其他暗部也跟著變淡。0 = 原本的影子範圍，1 = 沒有影子。「漫畫網點」和「PCSS 網點」都會套用。", "Raise it when there is too much shadow: the shaded area shrinks from its edge inward and other dark parts get lighter. 0 = the original area, 1 = no shadow. Applies to both Halftone and PCSS halftone.", "影が多すぎるときに上げます。影が縁から内側へ縮み、ほかの暗い部分も薄くなります。0 = 元の範囲、1 = 影なし。「漫画トーン」と「PCSS トーン」の両方に効きます。", "그림자가 너무 많을 때 올리세요. 그림자가 가장자리부터 안쪽으로 줄고 다른 어두운 부분도 옅어집니다. 0 = 원래 범위, 1 = 그림자 없음. '만화 스크린톤'과 'PCSS 톤' 모두에 적용됩니다." },
            new[] { "影子邊緣的網點由小慢慢變大，越高漸層越寬。0 = 邊緣直接切開。", "Dots start small at the edge of the shadow and grow inward. Higher = wider gradient. 0 = a hard edge.", "影の縁の点が小さく始まり、内側へ少しずつ大きくなります。上げるほど幅が広くなります。0 = はっきりした縁。", "그림자 가장자리의 점이 작게 시작해 안쪽으로 커집니다. 높을수록 넓어집니다. 0 = 뚜렷한 가장자리." },
            new[] { "影子平塗程度", "Flat shadow", "影の平塗り具合", "그림자 평면화" },
            new[] { "把原本的影子塗平，讓網點更清楚。0 = 保留原本的影子。只用在「漫畫網點」。", "Flattens the original shading so the pattern reads clearly. 0 = keeps the original shading. Only for Halftone.", "元の影を平らに塗り、トーンを見やすくします。0 = 元の影のまま。「漫画トーン」だけに効きます。", "원래 그림자를 평평하게 칠해 톤이 또렷해집니다. 0 = 원래 그림자 유지. '만화 스크린톤'에만 적용됩니다." },
            new[] { "PCSS 網點", "PCSS halftone", "PCSS トーン", "PCSS 톤" },
            new[] { "把 PCSS／PCF 的落影畫成網點。和「漫畫網點」分開開關，可以只開其中一個；樣式、大小、密度等設定兩者共用。", "Draws the PCSS / PCF cast shadow as a halftone. Separate from Halftone, so you can use only one of them; style, size, density and so on are shared.", "PCSS／PCF の落ち影をトーンで描きます。「漫画トーン」とは別のスイッチで、片方だけでも使えます。種類・大きさ・密度などの設定は共通です。", "PCSS/PCF 그림자를 톤으로 그립니다. '만화 스크린톤'과 별개의 스위치라 하나만 켤 수도 있습니다. 스타일, 크기, 밀도 등의 설정은 함께 사용합니다." },
            new[] { "只用在「漫畫網點」。「PCSS 網點」用的是 PCSS 的影子顏色。", "Only for Halftone. PCSS halftone uses the shadow color of PCSS.", "「漫画トーン」だけに効きます。「PCSS トーン」は PCSS の影の色を使います。", "'만화 스크린톤'에만 적용됩니다. 'PCSS 톤'은 PCSS의 그림자 색을 사용합니다." },
            new[] { "水滴", "Water droplets", "水滴", "물방울" },
            new[] { "停在表面的水珠，加上往下流的水滴。不論姿勢，永遠朝世界的下方流；接近水平的面只有水珠。大小是實際公分，身上每個部位都一樣大。", "Beads that stay on the surface plus drops that run down, always toward the ground whatever the pose. Nearly level surfaces only get beads. Sizes are real centimeters, the same on every body part.", "表面に留まる水の粒と、流れ落ちる水滴です。どんなポーズでも必ず地面に向かって流れ、水平に近い面には粒だけが付きます。大きさは実際の cm で、どの部位でも同じです。", "표면에 맺힌 물방울과 흘러내리는 물방울입니다. 어떤 자세에서도 항상 땅 쪽으로 흐르며, 수평에 가까운 면에는 맺힌 물방울만 생깁니다. 크기는 실제 cm라 모든 부위에서 같습니다." },
            new[] { "水珠密度", "Bead density", "水の粒の密度", "맺힌 물방울 밀도" },
            new[] { "停在表面不動的水珠有多密，大小不變。0 = 沒有水珠。", "How many beads stay in place. Their size stays the same. 0 = none.", "表面に留まる粒の多さです。大きさは変わりません。0 = なし。", "표면에 맺힌 물방울의 많고 적음입니다. 크기는 그대로입니다. 0 = 없음." },
            new[] { "水流密度", "Running drop density", "流れる水滴の密度", "흐르는 물방울 밀도" },
            new[] { "往下流的水滴與水痕有多密，大小不變。0 = 沒有水流。", "How many drops run down, with their trails. Their size stays the same. 0 = none.", "流れ落ちる水滴と水の跡の多さです。大きさは変わりません。0 = なし。", "흘러내리는 물방울과 물 자국의 많고 적음입니다. 크기는 그대로입니다. 0 = 없음." },
            new[] { "水滴大小（公分）", "Droplet size (cm)", "水滴の大きさ（cm）", "물방울 크기 (cm)" },
            new[] { "流動速度（公分／秒）", "Flow speed (cm/s)", "流れる速さ（cm/秒）", "흐르는 속도 (cm/초)" },
            new[] { "水滴反光", "Droplet shine", "水滴の光沢", "물방울 반사" },
            new[] { "光源照在水上的亮點。", "The bright spot of the light on the water.", "光源が水に映る明るい点です。", "광원이 물에 비치는 밝은 점입니다." },
            new[] { "反射世界", "World reflection", "ワールドの映り込み", "월드 반사" },
            new[] { "水面映出世界的天空盒或反射探針，像真的水。0 = 不反射。", "The water mirrors the skybox or reflection probe of the world, like real water. 0 = none.", "水面にワールドのスカイボックスやリフレクションプローブが映り、本物の水のように見えます。0 = なし。", "물 표면에 월드의 스카이박스나 리플렉션 프로브가 비쳐 진짜 물처럼 보입니다. 0 = 없음." },
            new[] { "水滴遮罩", "Droplet mask", "水滴マスク", "물방울 마스크" },
            new[] { "水滴遮罩強度", "Droplet mask strength", "水滴マスクの強さ", "물방울 마스크 강도" },
            new[] { "白 = 有水滴、黑 = 沒有水滴（R 通道）。", "White = droplets, black = no droplets (R channel).", "白 = 水滴あり、黒 = 水滴なし（R チャンネル）。", "흰색 = 물방울 있음, 검은색 = 물방울 없음 (R 채널)." },
            new[] { "逆光透光", "Backlight transmission", "逆光の透過", "역광 투과" },
            new[] { "光從背後照過來時，耳朵、手指、薄布這類較薄的地方會透出光。需要 PCSS。", "Thin parts such as ears, fingers and light cloth glow when the light comes from behind. Needs PCSS.", "後ろから光が当たると、耳・指・薄い布などの薄い部分が透けて光ります。PCSS が必要です。", "뒤에서 빛이 비치면 귀, 손가락, 얇은 천처럼 얇은 부분이 비쳐 빛납니다. PCSS가 필요합니다." },
            new[] { "逆光透光顏色", "Transmission color", "透過光の色", "투과광 색상" },
            new[] { "透光強度", "Transmission strength", "透過光の強さ", "투과광 강도" },
            new[] { "可透厚度（公分）", "Max thickness (cm)", "光が通る厚さ（cm）", "투과 두께 (cm)" },
            new[] { "比這個厚的地方不會透光。", "Parts thicker than this let no light through.", "これより厚い部分は光を通しません。", "이보다 두꺼운 부분은 빛이 투과되지 않습니다." },
            new[] { "透光遮罩", "Transmission mask", "透過光マスク", "투과광 마스크" },
            new[] { "透光遮罩強度", "Transmission mask strength", "透過光マスクの強さ", "투과광 마스크 강도" },
            new[] { "白 = 會透光、黑 = 不透光（R 通道）。", "White = lets light through, black = does not (R channel).", "白 = 光を通す、黒 = 通さない（R チャンネル）。", "흰색 = 빛이 투과됨, 검은색 = 투과되지 않음 (R 채널)." },
            new[] { "落影圖樣", "Shadow pattern", "影の模様", "그림자 무늬" },
            new[] { "像陽光穿過樹葉或百葉窗，在角色身上落下圖樣，並和真正的影子自然融合。需要 PCSS。", "Casts a pattern on the avatar, like sunlight through leaves or blinds, blended with the real shadow. Needs PCSS.", "木漏れ日やブラインド越しの光のような模様をアバターに落とし、本来の影と自然になじませます。PCSS が必要です。", "나뭇잎이나 블라인드 사이로 비친 햇빛 같은 무늬를 아바타에 드리우고 실제 그림자와 자연스럽게 섞습니다. PCSS가 필요합니다." },
            new[] { "圖樣", "Pattern", "模様", "무늬" },
            new[] { "樹影", "Leaves", "木漏れ日", "나뭇잎" },
            new[] { "百葉窗", "Blinds", "ブラインド", "블라인드" },
            new[] { "窗格", "Window", "窓枠", "창틀" },
            new[] { "水波光", "Water caustics", "水面のゆらぎ", "물결 빛" },
            new[] { "星星", "Stars", "星", "별" },
            new[] { "櫻花", "Cherry blossoms", "桜", "벚꽃" },
            new[] { "自訂貼圖", "Your own texture", "自分のテクスチャ", "직접 지정한 텍스처" },
            new[] { "自訂圖樣貼圖", "Pattern texture", "模様テクスチャ", "무늬 텍스처" },
            new[] { "白 = 影子、黑 = 光（R 通道）。請用可以無縫重複的貼圖。", "White = shadow, black = light (R channel). Use a texture that repeats seamlessly.", "白 = 影、黒 = 光（R チャンネル）。継ぎ目なく繰り返せるテクスチャを使ってください。", "흰색 = 그림자, 검은색 = 빛 (R 채널). 이음매 없이 반복되는 텍스처를 사용하세요." },
            new[] { "圖樣強度", "Pattern strength", "模様の強さ", "무늬 강도" },
            new[] { "圖樣放大縮小", "Pattern size", "模様の拡大・縮小", "무늬 확대/축소" },
            new[] { "整個圖樣放大或縮小。1 = 標準，2 = 兩倍大，0.5 = 一半。", "Makes the whole pattern larger or smaller. 1 = standard, 2 = twice as large, 0.5 = half.", "模様全体を拡大・縮小します。1 = 標準、2 = 2 倍、0.5 = 半分。", "무늬 전체를 확대하거나 축소합니다. 1 = 기본, 2 = 두 배, 0.5 = 절반." },
            new[] { "圖樣密度", "Pattern density", "模様の密度", "무늬 밀도" },
            new[] { "圖案的多寡；百葉窗、窗格、菱格則是線條的粗細。1 = 標準。自訂貼圖是調整深色範圍的多寡，1 = 貼圖原樣。", "How many figures there are. For blinds, window and diamonds: how thick the bars are. 1 = standard. For your own texture: how much of it is shadow, 1 = the texture as it is.", "模様の多さです。ブラインド・窓枠・ひし形では線の太さになります。1 = 標準。自分のテクスチャでは影になる範囲の広さで、1 = テクスチャのまま。", "무늬의 많고 적음입니다. 블라인드, 창틀, 마름모에서는 선의 굵기입니다. 1 = 기본. 직접 지정한 텍스처에서는 그림자가 되는 범위이며, 1 = 텍스처 그대로." },
            new[] { "圖樣旋轉", "Pattern rotation", "模様の回転", "무늬 회전" },
            new[] { "圖樣位置", "Pattern position", "模様の位置", "무늬 위치" },
            new[] { "飄動速度", "Drift speed", "動く速さ", "움직이는 속도" },
            new[] { "圖樣慢慢移動的速度。0 = 不動。", "How fast the pattern drifts. 0 = still.", "模様がゆっくり動く速さ。0 = 動きません。", "무늬가 천천히 움직이는 속도. 0 = 정지." },
            new[] { "圖樣套用範圍", "Where the pattern shows", "模様を付ける範囲", "무늬 적용 범위" },
            new[] { "正面光照區", "Lit part", "光の当たる部分", "빛을 받는 부분" },
            new[] { "影子區", "Shadow", "影の部分", "그림자 부분" },
            new[] { "全部套用", "Both", "両方", "모두 적용" },
            new[] { "正面光照區：圖樣落在照到光的地方，背面維持原本的影子並平順過渡。影子區：照到光的地方不變，影子裡透出圖樣的光。全部套用：圖樣從光照區連續到影子區。", "Lit part: the pattern falls where the light reaches; the back keeps its plain shadow with a smooth transition. Shadow: the lit part stays as it is and light shines through the pattern inside the shadow. Both: the pattern continues from the lit part into the shadow.", "光の当たる部分：光が届く所に模様が落ち、背面は元の影のままなめらかにつながります。影の部分：光の当たる所は変わらず、影の中に模様の光が差し込みます。両方：模様が光の部分から影の中まで続きます。", "빛을 받는 부분: 빛이 닿는 곳에 무늬가 생기고, 뒷면은 원래 그림자를 유지하며 부드럽게 이어집니다. 그림자 부분: 빛을 받는 곳은 그대로 두고, 그림자 안에 무늬 모양의 빛이 비칩니다. 모두 적용: 무늬가 빛을 받는 부분에서 그림자까지 이어집니다." },
        };

        /// <summary>Every key of the table.</summary>
        public static IEnumerable<string> Keys { get { return Map.Keys; } }
    }

    //==============================================================================================
    // lilToon's own UI strings, for rows that edit lilToon's own settings (Batch Settings > lilToon standard settings),
    // so they read exactly like lilToon's Inspector in all four languages.
    //
    //   Language "Auto": lilToon's text in lilToon's current language (lilLanguageManager.GetLoc), identical to its Inspector.
    //   Fixed language : lilToon's translation file of that language (Editor/Localization/<code>.po of the lilToon package).
    // Keys follow lilToon's display names: "a+b" joins parts, "a|b|c" uses the first part. A key lilToon does not have is
    // shown as it is (lilToon does the same, e.g. "Shadow Caster Bias").
    //==============================================================================================
    public static class LilLoc
    {
        private const string LocalizationFolderGUID = "2feb2bcbf5b4ef043910b310c21b6ba7";   // lilToon/Editor/Localization
        private static readonly Dictionary<ML.Language, Dictionary<string, string>> tables = new Dictionary<ML.Language, Dictionary<string, string>>();

        /// <summary>Changes when the text of LilLoc.T may change (Macaron language setting, lilToon language).</summary>
        public static string Stamp
        {
            get
            {
                string lil = "";
                try { lil = global::lilToon.lilLanguageManager.langSet.languageName; } catch(Exception) { lil = ""; }
                return (int)ML.Setting + "/" + (int)ML.Current + "/" + lil;
            }
        }

        public static string T(string key)
        {
            if(string.IsNullOrEmpty(key)) return key;
            string label = key.Split('|')[0];
            string[] parts = label.Split('+');
            if(parts.Length == 1) return Get(label);
            var sb = new System.Text.StringBuilder();
            foreach(string part in parts) sb.Append(Get(part));
            return sb.ToString();
        }

        public static string[] TA(string[] keys)
        {
            if(keys == null) return null;
            string[] r = new string[keys.Length];
            for(int i = 0; i < keys.Length; i++) r[i] = T(keys[i]);
            return r;
        }

        private static string Get(string key)
        {
            string v;
            if(ML.Setting == ML.Language.Auto && TryLilToon(key, out v)) return v;
            Dictionary<string, string> table = Table(ML.Current);
            if(table != null && table.TryGetValue(key, out v) && !string.IsNullOrEmpty(v)) return v;
            if(TryLilToon(key, out v)) return v;
            table = Table(ML.Language.English);
            if(table != null && table.TryGetValue(key, out v) && !string.IsNullOrEmpty(v)) return v;
            return key;
        }

        private static bool TryLilToon(string key, out string value)
        {
            value = null;
            try
            {
                value = global::lilToon.lilLanguageManager.GetLoc(key);
            }
            catch(Exception)
            {
                value = null;
            }
            return !string.IsNullOrEmpty(value) && value != key;
        }

        private static string FileCode(ML.Language lang)
        {
            switch(lang)
            {
                case ML.Language.Japanese: return "ja-JP";
                case ML.Language.Korean: return "ko-KR";
                case ML.Language.ChineseTraditional: return "zh-Hant";
                default: return "en-US";
            }
        }

        private static Dictionary<string, string> Table(ML.Language lang)
        {
            Dictionary<string, string> table;
            if(tables.TryGetValue(lang, out table)) return table;
            table = null;
            try
            {
                string folder = AssetDatabase.GUIDToAssetPath(LocalizationFolderGUID);
                if(string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                {
                    // Moved / re-imported lilToon: next to its language manager script.
                    foreach(string guid in AssetDatabase.FindAssets("lilLanguageManager t:MonoScript"))
                    {
                        string script = AssetDatabase.GUIDToAssetPath(guid);
                        string candidate = System.IO.Path.GetDirectoryName(script).Replace('\\', '/') + "/Localization";
                        if(AssetDatabase.IsValidFolder(candidate)) { folder = candidate; break; }
                    }
                }
                string path = folder + "/" + FileCode(lang) + ".po";
                if(!string.IsNullOrEmpty(folder) && System.IO.File.Exists(path)) table = ParsePo(System.IO.File.ReadAllText(path));
            }
            catch(Exception)
            {
                table = null;
            }
            tables[lang] = table;
            return table;
        }

        // Minimal gettext reader: msgid / msgstr pairs, continuation lines, \" \\ \n \t escapes.
        private static Dictionary<string, string> ParsePo(string text)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            string id = null;
            var current = new System.Text.StringBuilder();
            bool inId = false, inStr = false;
            System.Action flush = () =>
            {
                if(inStr && id != null && id.Length > 0) map[id] = current.ToString();
            };
            foreach(string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                if(line.StartsWith("msgid ", StringComparison.Ordinal))
                {
                    flush();
                    inId = true; inStr = false; id = null;
                    current.Length = 0;
                    current.Append(Unquote(line.Substring(6)));
                }
                else if(line.StartsWith("msgstr ", StringComparison.Ordinal))
                {
                    id = current.ToString();
                    inId = false; inStr = true;
                    current.Length = 0;
                    current.Append(Unquote(line.Substring(7)));
                }
                else if(line.StartsWith("\"", StringComparison.Ordinal) && (inId || inStr))
                {
                    current.Append(Unquote(line));
                }
            }
            flush();
            return map;
        }

        private static string Unquote(string s)
        {
            s = s.Trim();
            if(s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2);
            var sb = new System.Text.StringBuilder(s.Length);
            for(int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if(c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                switch(n)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    default: sb.Append(n); break;
                }
            }
            return sb.ToString();
        }
    }
}
#endif
