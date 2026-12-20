using System.Collections.Generic;
using System.Runtime.CompilerServices;
using liltoon_MCR;

// The NDMF plugin reports build warnings with these four-language strings.
[assembly: InternalsVisibleTo("lilMCR.Indent.NDMF")]

namespace liltoon_MCR.Indent
{
    /// <summary>
    /// 4-language UI text table for lilMCR_Indent. Keys are Traditional Chinese and formatted via ML.Current.
    /// </summary>
    internal static class IT
    {
        public static string T(string zh)
        {
            if (zh == null) return null;
            ML.Language lang = ML.Current;
            if (lang == ML.Language.ChineseTraditional || !Table.TryGetValue(zh, out string[] row)) return zh;
            switch (lang)
            {
                case ML.Language.Japanese: return row[1];
                case ML.Language.Korean: return row[2];
                default: return row[0];
            }
        }

        public static string F(string zh, params object[] args)
        {
            return string.Format(T(zh), args);
        }

        /// <summary>Text of a fixed language column (0 = Traditional Chinese, 1 = English, 2 = Japanese, 3 = Korean),
        /// for consumers that choose their own language (NDMF error reports).</summary>
        internal static string ForColumn(string zh, int column)
        {
            if (zh == null || column <= 0 || !Table.TryGetValue(zh, out string[] row)) return zh;
            int i = column - 1;
            return i < row.Length && !string.IsNullOrEmpty(row[i]) ? row[i] : zh;
        }

        // zh -> { en, ja, ko }
        private static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            {
                "Skin Press 需要 VRChat SDK 3.10.6 以上。目前的 SDK 較舊，上傳時不會套用，請更新 VRChat SDK。",
                new[] { "Skin Press needs VRChat SDK 3.10.6 or later. This SDK is older, so Skin Press will not be applied on upload. Please update the VRChat SDK.",
                    "Skin Press には VRChat SDK 3.10.6 以降が必要です。現在の SDK は古いため、アップロード時に適用されません。VRChat SDK を更新してください。",
                    "Skin Press는 VRChat SDK 3.10.6 이상이 필요합니다. 현재 SDK가 오래되어 업로드 시 적용되지 않습니다. VRChat SDK를 업데이트하세요." }
            },
            {
                "皮膚凹陷設定",
                new[] { "Skin Press Setup", "肌のへこみ設定", "피부 눌림 설정" }
            },
            {
                "透過 VRChat Contacts 即時偵測手指與手掌接觸，在皮膚或布料表面產生平滑凹陷與接觸暗影。",
                new[] {
                    "Deforms skin or cloth smoothly with proximity shading using VRChat Contacts.",
                    "VRChat Contacts で指や手の接触を検出し、肌や衣装を滑らかに凹ませて接触影を加えます。",
                    "VRChat Contacts로 손가락·손 접촉을 감지해 피부나 의상에 부드러운 함몰과 접촉 음영을 만듭니다."
                }
            },
            {
                "請在場景中選取角色。",
                new[] { "Please select an avatar in the scene.", "シーン内のアバターを選択してください。", "씬에서 아바타를 선택하세요." }
            },
            {
                "找不到任何含 lilMCR 材質的 Renderer。請先使用 Avatar Converter 將材質轉換為 lilMCR。",
                new[] {
                    "No Renderer using a lilMCR material was found. Convert materials with Avatar Converter first.",
                    "lilMCR マテリアルを使用する Renderer が見つかりません。先に Avatar Converter で変換してください。",
                    "lilMCR 머티리얼을 사용하는 Renderer를 찾을 수 없습니다. 먼저 Avatar Converter로 변환하세요."
                }
            },
            {
                "在角色加入 Skin Press 設定",
                new[] { "Add / Update Skin Press on Avatar", "アバターに Skin Press を追加・更新", "아바타에 Skin Press 추가·업데이트" }
            },
            {
                "更新 Skin Press 與總開關",
                new[] { "Update Skin Press & Master Switch", "Skin Press とマスタースイッチを更新", "Skin Press 및 마스터 스위치 업데이트" }
            },
            {
                "已保留自訂物件上的 Skin Press；未移動物件或變更選單。",
                new[] {
                    "Skin Press was kept on your object. Its position and menus were not changed.",
                    "既存のオブジェクトに Skin Press を残し、階層やメニューは変更しませんでした。",
                    "기존 오브젝트에 Skin Press를 유지했습니다. 계층과 메뉴는 변경하지 않았습니다."
                }
            },
            {
                "從角色移除 lilMCR_Indent",
                new[] { "Remove Skin Press from Avatar", "アバターから Skin Press を削除", "아바타에서 Skin Press 제거" }
            },
            {
                "移至 lilMCR_Indent 元件",
                new[] { "Select lilMCR_Indent", "lilMCR_Indent を選択", "lilMCR_Indent 선택" }
            },
            {
                "開啟 Skin Press 設定視窗",
                new[] { "Open Skin Press Setup Window", "肌のへこみ設定ウィンドウを開く", "피부 눌림 설정 창 열기" }
            },
            {
                "同步 lilMCR 總開關",
                new[] { "Sync lilMCR Master Switch", "lilMCR マスタースイッチを同期", "lilMCR 마스터 스위치 동기화" }
            },
            {
                "移除總開關連動",
                new[] { "Unlink Master Switch", "マスタースイッチ連動を解除", "마스터 스위치 연동 해제" }
            },
            {
                "此物件屬於 Prefab 內部結構，無法在場景直接移除，請開啟 Prefab 模式（Prefab Stage）操作。",
                new[] {
                    "This object belongs to a Prefab instance and cannot be removed directly in the scene. Open Prefab Stage to remove it.",
                    "このオブジェクトは Prefab 内部構造のためシーン上で直接削除できません。Prefab Stage で操作してください。",
                    "이 오브젝트는 Prefab 내부 구조이므로 씬에서 직접 제거할 수 없습니다. Prefab Stage에서 제거하세요."
                }
            },
            {
                "以下材質也被其他角色使用：\n{0}\n\n要一併關閉這些材質的 Skin Press 嗎？",
                new[] {
                    "These materials are also used by other avatars:\n{0}\n\nTurn Skin Press off on them as well?",
                    "以下のマテリアルは他のアバターでも使用されています：\n{0}\n\nこれらのマテリアルの肌のへこみもオフにしますか？",
                    "다음 머티리얼은 다른 아바타에서도 사용 중입니다:\n{0}\n\n이 머티리얼의 피부 눌림도 함께 끌까요?"
                }
            },
            {
                "移除目標網格",
                new[] { "Remove Target Mesh", "対象メッシュを削除", "대상 메시 제거" }
            },
            {
                "一併關閉",
                new[] { "Turn Off", "オフにする", "함께 끄기" }
            },
            {
                "保留",
                new[] { "Keep", "残す", "유지" }
            },
            {
                "此角色尚未安裝 NDMF；建置時不會自動烘焙平滑法線或產生 Contact Receiver。",
                new[] {
                    "NDMF is not installed in this project. Smooth normals and Contact Receivers will not be generated on build.",
                    "このプロジェクトには NDMF が未導入です。ビルド時にスムース法線ベイクや Contact Receiver 生成は行われません。",
                    "이 프로젝트에 NDMF가 설치되어 있지 않습니다. 빌드 시 스무스 노멀 베이크 및 Contact Receiver가 생성되지 않습니다."
                }
            },
            {
                "接觸接收設定",
                new[] { "Contact Receiver Settings", "Contact 受信設定", "Contact 수신 설정" }
            },
            {
                "目標網格",
                new[] { "Target Renderers", "対象レンダラー", "대상 렌더러" }
            },
            {
                "自動偵測含 lilMCR 材質的網格",
                new[] { "Auto-detect Renderers with lilMCR materials", "lilMCR マテリアルのレンダラーを自動検出", "lilMCR 머티리얼 렌더러 자동 감지" }
            },
            {
                "新增目標網格欄位",
                new[] { "Add Renderer Slot", "レンダラー枠を追加", "렌더러 슬롯 추가" }
            },
            {
                "接收自己的手（allowSelf）",
                new[] { "Allow Self (allowSelf)", "自分の手を許可 (allowSelf)", "자신의 손 허용 (allowSelf)" }
            },
            {
                "接收他人的手（allowOthers）",
                new[] { "Allow Others (allowOthers)", "他人の手を許可 (allowOthers)", "타인의 손 허용 (allowOthers)" }
            },
            {
                "避免自己的手壓扁自己（需搭配材質勾選）",
                new[] { "Prevent Self-Hand Crush (material option)", "自分の手同士の潰れを防止 (マテリアル連動)", "자기 손끼리 눌림 방지 (머티리얼 연동)" }
            },
            {
                "已開啟 allowSelf：建置時會透過 Humanoid 左右手骨骼權重（UV6）自動區分左手與右手，確保左手不會壓扁自己的左手、右手不會壓扁自己的右手，同時保留雙手互觸或觸碰身體的效果。",
                new[] {
                    "allowSelf is enabled: UV6 Humanoid LeftHand/RightHand bone weights are baked on build so your left hand never crushes itself and your right hand never crushes itself, while left-vs-right and hand-vs-body indentation still work.",
                    "allowSelf が有効です：ビルド時に Humanoid 左右手ボーンのウェイト（UV6）をベイクし、同じ手同士の押し潰しを防ぎつつ両手や体への接触凹みを維持します。",
                    "allowSelf가 켜져 있습니다: 빌드 시 Humanoid 왼손/오른손 본 가중치(UV6)를 베이크하여 같은 손끼리 눌리는 현상을 방지하면서도 반대쪽 손·신체 접촉 함몰은 그대로 유지합니다."
                }
            },
            {
                "僅自己可見（不計入 Contact 效能等級）",
                new[] { "Local Only (0 Contact Rank cost)", "自分のみ表示 (Contact ランク負荷 0)", "자신에게만 표시 (Contact 등급 비용 0)" }
            },
            {
                "建置時烘焙平滑法線與手部權重（UV6）",
                new[] { "Bake Smooth Normals & Hand Weights (UV6)", "ビルド時にスムース法線と手ウェイトをベイク (UV6)", "빌드 시 스무스 노멀·손 가중치 베이크 (UV6)" }
            },
            {
                "併入 lilMCR 總開關（不新增獨立開關）",
                new[] { "Bind to lilMCR Master Switch (no separate toggle)", "lilMCR マスタースイッチに統合（個別トグルなし）", "lilMCR 마스터 스위치에 통합 (개별 토글 없음)" }
            },
            {
                "建置前自動同步材質關鍵字",
                new[] { "Sync Material Keywords on Build", "ビルド時にマテリアルキーワードを同期", "빌드 시 머티리얼 키워드 동기화" }
            },
            {
                "額外接收標籤 (Extra Tags)",
                new[] { "Extra Collision Tags", "追加タグ (Extra Tags)", "추가 태그 (Extra Tags)" }
            },
            {
                "新增標籤",
                new[] { "Add Tag", "タグを追加", "태그 추가" }
            },
            {
                "目前目標網格數為 {0}（每個 VRCContactReceiver 上限 4 個），建置時將自動建立 {1} 個 Receiver。",
                new[] {
                    "Target renderers: {0} (limit 4 per VRCContactReceiver). {1} receiver(s) will be generated on build.",
                    "対象レンダラー数: {0}（1 Receiver あたり上限 4）。ビルド時に {1} 個の Receiver を生成します。",
                    "대상 렌더러 수: {0} (Receiver당 최대 4개). 빌드 시 {1}개의 Receiver가 생성됩니다."
                }
            },
            {
                "目標網格中有 {0} / {1} 個 lilMCR 材質尚未開啟 Skin Press。",
                new[] {
                    "{0} of {1} lilMCR material(s) on target renderers still have Skin Press disabled.",
                    "対象レンダラー上の {0} / {1} 個の lilMCR マテリアルで「肌のへこみ」がオフになっています。",
                    "대상 렌더러의 {0} / {1}개 lilMCR 머티리얼에서 '피부 눌림'이 꺼져 있습니다."
                }
            },
            {
                "全部目標材質已開啟 Skin Press（共 {0} 個）。",
                new[] {
                    "Skin Press is enabled on all {0} target lilMCR material(s).",
                    "対象 lilMCR マテリアル {0} 個すべてで「肌のへこみ」が有効です。",
                    "모든 대상 lilMCR 머티리얼({0}개)에서 '피부 눌림'이 켜져 있습니다."
                }
            },
            {
                "一鍵開啟目標材質的皮膚凹陷",
                new[] { "Enable Contact Indent on Target Materials", "対象マテリアルの接触凹みを一括有効化", "대상 머티리얼의 접촉 함몰 일괄 켜기" }
            },
            {
                "Scene 假手預覽",
                new[] { "Scene Fake Hand Preview", "Scene 疑似ハンドプレビュー", "Scene 가상 손 미리보기" }
            },
            {
                "僅在 Scene 視圖透過 MaterialPropertyBlock 模擬接觸，不會修改角色資產；進入 Play Mode 或建置時會自動清除。",
                new[] {
                    "Simulates contacts in Scene View via MaterialPropertyBlock without editing avatar assets. Cleared automatically on Play Mode or build.",
                    "Scene ビュー上でのみ MaterialPropertyBlock で接触を模擬し、アバター資産は変更しません。Play 開始やビルド時に自動クリアされます。",
                    "Scene 뷰에서만 MaterialPropertyBlock으로 접촉을 시뮬레이션하며 아바타 에셋을 수정하지 않습니다. Play 모드나 빌드 시 자동 초기화됩니다."
                }
            },
            {
                "啟用 Scene 假手預覽",
                new[] { "Enable Scene Fake Hand Preview", "Scene 疑似ハンドプレビューを有効化", "Scene 가상 손 미리보기 켜기" }
            },
            {
                "假手形狀",
                new[] { "Contact Shape", "接触形状", "접촉 형태" }
            },
            {
                "手指（球體 r = 0.006m）",
                new[] { "Finger (Sphere r = 0.006m)", "指（球 r = 0.006m）", "손가락 (구 r = 0.006m)" }
            },
            {
                "手掌（膠囊 r = 0.014m, h = 0.056m）",
                new[] { "Hand / Palm (Capsule r = 0.014m, h = 0.056m)", "手のひら（カプセル r = 0.014m, h = 0.056m）", "손바닥 (캡슐 r = 0.014m, h = 0.056m)" }
            },
            {
                "自訂 Contact（MCR_Indent）",
                new[] { "Custom Contact (MCR_Indent)", "カスタム Contact (MCR_Indent)", "사용자 지정 Contact (MCR_Indent)" }
            },
            {
                "模擬身分",
                new[] { "Simulated Sender", "送信者シミュレーション", "송신자 시뮬레이션" }
            },
            {
                "其他玩家的手 (Other)",
                new[] { "Other Player (Other)", "他プレイヤーの手 (Other)", "다른 플레이어 (Other)" }
            },
            {
                "自己的左手 (Self L)",
                new[] { "Own Left Hand (Self L)", "自分の左手 (Self L)", "자신의 왼손 (Self L)" }
            },
            {
                "自己的右手 (Self R)",
                new[] { "Own Right Hand (Self R)", "自分の右手 (Self R)", "자신의 오른손 (Self R)" }
            },
            {
                "操作模式",
                new[] { "Handle Mode", "操作モード", "핸들 모드" }
            },
            {
                "移動",
                new[] { "Move", "移動", "이동" }
            },
            {
                "旋轉",
                new[] { "Rotate", "回転", "회전" }
            },
            {
                "重設假手位置",
                new[] { "Reset Hand Position", "位置をリセット", "손 위치 초기화" }
            },
            {
                "依目前設定（allowSelf = false），他人的手可測試凹陷，自己的手會被過濾；可開啟 allowSelf 或切換為 Other 測試。",
                new[] {
                    "Current settings have allowSelf = false. Switch to Other or enable allowSelf to test self-contacts.",
                    "現在 allowSelf = false です。確認するには Other に切り替えるか allowSelf をオンにしてください。",
                    "현재 allowSelf = false 상태입니다. Other로 전환하거나 allowSelf를 켜서 테스트하세요."
                }
            },
            {
                "場景測試手物件 (VRCContactSender)",
                new[] { "Scene Test Hand Object (VRCContactSender)", "シーンテストハンド (VRCContactSender)", "씬 테스트 손 오브젝트 (VRCContactSender)" }
            },
            {
                "在場景根目錄建立實體測試物件 lilMCR_TestHand（位於角色外，不會被上傳）。可在編輯模式預先擺位再進入 Play Mode 測試真實 Contact，亦可於 Play Mode 中直接建立或更新。",
                new[] {
                    "Creates a visible scene-root object lilMCR_TestHand outside the avatar (never uploaded). Position it in Edit Mode before entering Play Mode, or create/update it directly during Play Mode.",
                    "アバター外のシーンルートに実体オブジェクト lilMCR_TestHand を作成します（アップロード対象外）。編集モードで事前配置して Play Mode で確認でき、Play 中の作成・更新も可能です。",
                    "아바타 외부 씬 루트에 실제 오브젝트 lilMCR_TestHand를 생성합니다(업로드 제외). 편집 모드에서 미리 배치한 뒤 Play 모드에서 테스트하거나 Play 중 직접 생성·수정할 수 있습니다."
                }
            },
            {
                "建立 / 更新場景測試手",
                new[] { "Create / Update Test Hand", "テストハンドを作成・更新", "테스트 손 생성 / 업데이트" }
            },
            {
                "移除測試手",
                new[] { "Remove Test Hand", "テストハンド削除", "테스트 손 제거" }
            },
            {
                "Play Mode 測試手 (VRCContactSender)",
                new[] { "Play Mode Test Hand (VRCContactSender)", "Play Mode テストハンド (VRCContactSender)", "Play 모드 테스트 손 (VRCContactSender)" }
            },
            {
                "生成 / 更新 Play Mode 測試手",
                new[] { "Spawn / Update Play Mode Test Hand", "Play Mode テストハンドを生成・更新", "Play 모드 테스트 손 생성/업데이트" }
            },
            {
                "移除 Play Mode 測試手",
                new[] { "Destroy Play Mode Test Hand", "Play Mode テストハンドを削除", "Play 모드 테스트 손 제거" }
            },
            {
                "選取並聚焦測試手",
                new[] { "Select & Focus Test Hand", "テストハンドを選択・フォーカス", "테스트 손 선택 및 포커스" }
            },
            {
                "自訂顯示半徑 (m)",
                new[] { "Preview Custom Radius (m)", "プレビュー半径 (m)", "미리보기 반지름 (m)" }
            },
            {
                "自訂顯示高度 (m)",
                new[] { "Preview Custom Height (m)", "プレビュー高さ (m)", "미리보기 높이 (m)" }
            },
            {
                "縮放倍率",
                new[] { "Scale", "スケール", "스케일" }
            },
            {
                "自訂名稱標籤（選填）",
                new[] { "Optional Extra Tag", "任意タグ", "선택 태그" }
            },
            {
                "清除預覽",
                new[] { "Clear Preview", "プレビューをクリア", "미리보기 지우기" }
            },
            {
                "智慧開啟皮膚（略過眼／髮）",
                new[] { "Smart Enable Skin (Skip Eyes/Hair)", "肌のみ自動有効化（目・髪を除外）", "피부 자동 켜기(눈/머리카락 제외)" }
            },
            {
                "全部開啟",
                new[] { "Enable All", "すべてオン", "모두 켜기" }
            },
            {
                "全部關閉",
                new[] { "Disable All", "すべてオフ", "모두 끄기" }
            },
            {
                "批次套用預設：",
                new[] { "Apply Preset:", "一括プリセット:", "일괄 프리셋:" }
            },
            {
                "柔和臉部",
                new[] { "Soft Face", "やわらか顔", "부드러운 얼굴" }
            },
            {
                "彈性肌膚",
                new[] { "Elastic Skin", "弾力肌", "탄력 피부" }
            },
            {
                "Q彈軟綿",
                new[] { "Plush Cheek", "もちもち頬", "말랑 볼" }
            },
            {
                "布料衣物",
                new[] { "Cloth", "布・衣装", "의상 천" }
            },
            {
                "各材質狀態（點擊右側可快速選取編輯）",
                new[] { "Material Status (click Select to inspect)", "マテリアル一覧（右ボタンで選択）", "머티리얼 상태(오른쪽 버튼으로 선택)" }
            },
            {
                "[建議略過]",
                new[] { "[Skip Suggested]", "[除外推奨]", "[제외 권장]" }
            },
            {
                "選取",
                new[] { "Select", "選択", "선택" }
            },
            {
                "已自動連動 lilMCR 總開關",
                new[] { "Linked to lilMCR Master Switch", "lilMCR マスタースイッチに自動連動", "lilMCR 마스터 스위치 자동 연동됨" }
            },
            {
                "在 lilMCR 統一設定中編輯（含視覺圖與測試手）",
                new[] { "Open in lilMCR Unified Settings (Visual & Preview)", "lilMCR 統合設定で編集（ビジュアル図・テストハンド付）", "lilMCR 통합 설정에서 편집 (시각 프리뷰/테스트 손)" }
            },
            {
                "開啟獨立 Skin Press 工具視窗",
                new[] { "Open Standalone Skin Press Tool Window", "独立 Skin Press ツールウィンドウを開く", "독립 Skin Press 도구 창 열기" }
            },
            {
                "元件進階設定",
                new[] { "Advanced Component Options", "コンポーネント詳細設定", "컴포넌트 고급 설정" }
            },
            {
                "進階視窗…",
                new[] { "Full Tool…", "詳細ツール…", "고급 창…" }
            },
            {
                "移除",
                new[] { "Remove", "削除", "제거" }
            },
            {
                "接收他人的手",
                new[] { "Allow Others", "他人の手を許可", "타인의 손 허용" }
            },
            {
                "接收自己的手",
                new[] { "Allow Self", "自分の手を許可", "자신의 손 허용" }
            },
            {
                "已啟用防誤壓（自動區分自己左右手與身體）。",
                new[] { "Self-hand anti-crush active (separates own L/R hands from body).", "自分同士の押し潰し防止が有効（左右の手と体を自動判別）。", "자기 손 눌림 방지 활성 (좌우 손·신체 자동 구분)." }
            },
            {
                "皮膚材質：已啟用 {0} / {1}",
                new[] { "Skin Materials: {0} / {1} enabled", "肌マテリアル：{0} / {1} 有効", "피부 머티리얼: {0} / {1} 켜짐" }
            },
            {
                "收合明細",
                new[] { "Hide List", "一覧を隠す", "목록 접기" }
            },
            {
                "各材質…",
                new[] { "Materials…", "マテリアル…", "머티리얼…" }
            },
            {
                "手指",
                new[] { "Finger", "指", "손가락" }
            },
            {
                "手掌",
                new[] { "Palm", "手のひら", "손바닥" }
            },
            {
                "建立測試手",
                new[] { "Spawn Test Hand", "テストハンド作成", "테스트 손 생성" }
            },
            {
                "更新測試手",
                new[] { "Update Test Hand", "テストハンド更新", "테스트 손 업데이트" }
            },
            {
                "他人",
                new[] { "Other", "他人", "타인" }
            },
            {
                "自己左手",
                new[] { "Self L", "自分の左手", "내 왼손" }
            },
            {
                "自己右手",
                new[] { "Self R", "自分の右手", "내 오른손" }
            },
            {
                "重設",
                new[] { "Reset", "リセット", "초기화" }
            },
            {
                "加入 Skin Press",
                new[] { "Add Skin Press", "Skin Press を追加", "Skin Press 추가" }
            },
            {
                "從角色移除 Skin Press",
                new[] { "Remove Skin Press from Avatar", "アバターから Skin Press を削除", "아바타에서 Skin Press 제거" }
            },
            {
                "請先點擊上方「加入 Skin Press」。",
                new[] { "Click \"Add Skin Press\" above first.", "先に上の「Skin Press を追加」をクリックしてください。", "먼저 위 'Skin Press 추가'를 클릭하세요." }
            },
            {
                "目標網格與材質",
                new[] { "Target Meshes & Materials", "対象メッシュ・マテリアル", "대상 메시 및 머티리얼" }
            },
            {
                "選擇網格",
                new[] { "Pick Mesh", "メッシュ選択", "메시 선택" }
            },
            {
                "放入網格 (Mesh)",
                new[] { "Add Mesh (Drag Here)", "メッシュを追加", "메시 추가 (드래그)" }
            },
            {
                "此網格沒有 lilMCR 材質。",
                new[] { "This mesh has no lilMCR materials.", "このメッシュには lilMCR マテリアルがありません。", "이 메시에는 lilMCR 머티리얼이 없습니다." }
            },
            {
                "請拖曳或選擇要套用凹陷的網格，再勾選要啟用的材質球。",
                new[] { "Drag in or pick a Mesh, then check the materials you want to indent.", "凹ませたいメッシュを追加し、有効にするマテリアルにチェックを入れてください。", "함몰을 적용할 메시를 추가하고 켤 머티리얼을 선택하세요." }
            },
            {
                "無可新增的 lilMCR 網格",
                new[] { "No remaining meshes with lilMCR materials", "追加可能な lilMCR メッシュがありません", "추가할 수 있는 lilMCR 메시가 없습니다" }
            },
            {
                "製作測試手",
                new[] { "Create Test Hand", "テストハンド作成", "테스트 손 만들기" }
            },
            {
                "刪除測試手",
                new[] { "Delete Test Hand", "テストハンド削除", "테스트 손 삭제" }
            },
            {
                "重設位置",
                new[] { "Reset Position", "位置をリセット", "위치 초기화" }
            },
            {
                "lilMCR Skin Press：目標網格「{0}」在建置時已被合併或移除（例如 AAO Merge Skinned Mesh），已自動改套用到合併後的「{1}」。",
                new[] {
                    "lilMCR Skin Press: target mesh \"{0}\" was merged or removed during the build (for example by AAO Merge Skinned Mesh). Skin Press was applied to the merged \"{1}\" instead.",
                    "lilMCR Skin Press：対象メッシュ「{0}」はビルド中に統合または削除されました（AAO Merge Skinned Mesh など）。統合後の「{1}」に自動で適用しました。",
                    "lilMCR Skin Press: 대상 메시 \"{0}\"이(가) 빌드 중 병합되거나 제거되었습니다 (예: AAO Merge Skinned Mesh). 병합된 \"{1}\"에 자동으로 적용했습니다."
                }
            },
            {
                "lilMCR Skin Press：目標網格「{0}」在建置時已被合併或移除，且沒有可接續的合併後網格，這部分不會產生凹陷。請把合併後的輸出網格加入 Skin Press 目標，或不要合併此網格。",
                new[] {
                    "lilMCR Skin Press: target mesh \"{0}\" was merged or removed during the build, and no merged mesh took its place, so it gets no indentation. Add the merged output mesh to the Skin Press targets, or do not merge this mesh.",
                    "lilMCR Skin Press：対象メッシュ「{0}」はビルド中に統合または削除され、引き継ぐ統合後のメッシュがないため、へこみは適用されません。統合後の出力メッシュを Skin Press の対象に追加するか、このメッシュを統合しないでください。",
                    "lilMCR Skin Press: 대상 메시 \"{0}\"이(가) 빌드 중 병합되거나 제거되었고, 이를 이어받을 병합된 메시가 없어 함몰이 적용되지 않습니다. 병합된 출력 메시를 Skin Press 대상에 추가하거나 이 메시를 병합하지 마세요."
                }
            },
            {
                "「接收他人的手」與「接收自己的手」皆已關閉，建置後不會觸發任何凹陷。",
                new[] {
                    "Both \"Allow Others\" and \"Allow Self\" are off, so no indentation will trigger after building.",
                    "「他人の手を許可」と「自分の手を許可」の両方がオフのため、ビルド後にへこみは発生しません。",
                    "\"타인의 손 허용\"과 \"자신의 손 허용\"이 모두 꺼져 있어 빌드 후 눌림 효과가 작동하지 않습니다."
                }
            },
            {
                "已加入目標網格，但尚未勾選任何材質球；請勾選下方材質球以啟用 Skin Press。",
                new[] {
                    "Target mesh(es) added, but no materials are enabled yet. Check at least one material below to enable Skin Press.",
                    "対象メッシュは追加されていますが、有効なマテリアルが選択されていません。下のマテリアルにチェックを入れて Skin Press を有効にしてください。",
                    "대상 메시가 추가되었지만 활성화된 머티리얼이 없습니다. 아래 머티리얼을 체크하여 Skin Press를 활성화하세요."
                }
            },
            {
                "偵測到 AAO Merge Skinned Mesh 會合併目標網格（{0}），但該元件所在物件缺少 SkinnedMeshRenderer，建置時可能導致凹陷失效。",
                new[] {
                    "AAO Merge Skinned Mesh is set to merge target mesh(es) ({0}), but the component's GameObject has no SkinnedMeshRenderer. Indentation may fail on build.",
                    "AAO Merge Skinned Mesh が対象メッシュ（{0}）を統合する設定ですが、そのコンポーネントのオブジェクトに SkinnedMeshRenderer がなく、ビルド時にへこみが無効になる可能性があります。",
                    "AAO Merge Skinned Mesh가 대상 메시({0})를 병합하도록 설정되어 있지만, 해당 컴포넌트 오브젝트에 SkinnedMeshRenderer가 없어 빌드 시 눌림 효과가 실패할 수 있습니다."
                }
            },
            {
                "偵測到 AAO Merge Skinned Mesh 會將目標網格（{0}）合併到「{1}」。建置時會自動追蹤到合併後的網格；若合併後材質被改動或仍無凹陷，請將「{1}」加入目標網格或取消合併該網格。",
                new[] {
                    "AAO Merge Skinned Mesh merges target mesh(es) ({0}) into \"{1}\". Builds will try to follow the merged mesh automatically; if its materials change or indentation does not appear, add \"{1}\" to Target Meshes or keep the mesh unmerged.",
                    "AAO Merge Skinned Mesh により対象メッシュ（{0}）が「{1}」に統合されます。ビルド時に統合先を追跡しますが、統合後のマテリアルが変わる場合やへこまない場合は「{1}」を対象メッシュに追加するか統合対象から外してください。",
                    "AAO Merge Skinned Mesh가 대상 메시({0})를 \"{1}\"(으)로 병합합니다. 빌드 시 병합된 메시를 자동으로 추적하지만, 병합 후 머티리얼이 변경되거나 눌림이 적용되지 않으면 \"{1}\"을(를) 대상 메시에 추가하거나 병합에서 제외하세요."
                }
            },
            {
                "偵測到 AAO Merge Skinned Mesh 會將目標網格（{0}）合併到「{1}」（已在目標清單中），建置時會自動套用到合併後的網格。",
                new[] {
                    "AAO Merge Skinned Mesh merges target mesh(es) ({0}) into \"{1}\" (already in Target Meshes). Builds will apply Skin Press to the merged mesh automatically.",
                    "AAO Merge Skinned Mesh により対象メッシュ（{0}）が「{1}」（対象リストに登録済み）に統合されます。ビルド時は統合後のメッシュに自動で適用されます。",
                    "AAO Merge Skinned Mesh가 대상 메시({0})를 \"{1}\"(대상 목록에 이미 포함됨)로 병합합니다. 빌드 시 병합된 메시에 자동으로 적용됩니다."
                }
            },
            {
                "偵測到 AAO Merge Skinned Mesh 會將目標網格（{0}）合併到「{1}」，建置時會自動偵測並套用到合併後的網格。",
                new[] {
                    "AAO Merge Skinned Mesh merges target mesh(es) ({0}) into \"{1}\". Auto-detect mode will automatically follow and apply Skin Press to the merged mesh on build.",
                    "AAO Merge Skinned Mesh により対象メッシュ（{0}）が「{1}」に統合されます。自動検出モードにより、ビルド時は統合後のメッシュへ自動で適用されます。",
                    "AAO Merge Skinned Mesh가 대상 메시({0})를 \"{1}\"(으)로 병합합니다. 자동 감지 모드에서 빌드 시 병합된 메시에 자동으로 적용됩니다."
                }
            },
            {
                "偵測到舊版 Avatar Optimizer（AAO < 1.9.0）的 Trace and Optimize 已啟用自動合併網格；舊版 AAO 可能無法自動追蹤 Skin Press 的目標網格，建議更新至 AAO 1.9.0 以上，或在 AAO 中關閉自動合併網格。",
                new[] {
                    "Older Avatar Optimizer (AAO < 1.9.0) has Trace and Optimize auto-merging meshes enabled. Legacy AAO may fail to remap Skin Press targets; update AAO to 1.9.0+ or disable auto-merging in Trace and Optimize.",
                    "旧バージョンの Avatar Optimizer（AAO 1.9.0 未満）の Trace and Optimize で自動メッシュ統合が有効です。旧版 AAO では Skin Press の対象を追跡できない場合があるため、AAO 1.9.0 以上へ更新するか自動統合を無効にしてください。",
                    "구버전 Avatar Optimizer(AAO < 1.9.0)의 Trace and Optimize에서 자동 메시 병합이 켜져 있습니다. 구버전 AAO는 Skin Press 대상을 자동 추적하지 못할 수 있으므로 AAO 1.9.0 이상으로 업데이트하거나 자동 병합을 끄세요."
                }
            },
            {
                "PC 自動接觸細分（平滑輪廓）",
                new[] {
                    "PC Auto-Tessellation (Smooth Silhouette)",
                    "PC 自動接触テッセレーション（輪郭を滑らかに）",
                    "PC 자동 접촉 테셀레이션 (윤곽선 매끄럽게)"
                }
            },
            {
                "逐像素平滑法線已常駐啟用；開啟後僅於 PC 建置與預覽時自動細分接觸處外輪廓，不修改專案材質資產（Quest／Android 與特殊著色器自動維持平滑法線）。",
                new[] {
                    "Smooth per-pixel normals (Plan C) are always active. When enabled, subdivides contact silhouettes on PC builds and preview without modifying material assets on disk (Quest/Android and special shaders stay on smooth per-pixel normals).",
                    "ピクセル単位のスムース法線（Plan C）は常時有効です。オンにすると PC ビルドとプレビュー時のみ接触部の輪郭を自動分割し、元のマテリアル資産は変更しません（Quest／Android や特殊シェーダーは自動でスムース法線を維持します）。",
                    "픽셀 단위 스무스 노멀(Plan C)은 항상 활성화되어 있습니다. 켜면 PC 빌드 및 미리보기에서만 접촉 부위 윤곽선을 자동 분할하며 원본 머티리얼 에셋은 수정하지 않습니다(Quest/Android 및 특수 셰이더는 스무스 노멀을 유지합니다)."
                }
            },
            {
                "最大細分倍率",
                new[] {
                    "Max Factor",
                    "最大分割倍率 (Max Factor)",
                    "최대 분할 배율 (Max Factor)"
                }
            },
            {
                "接觸處三角形的最大細分上限（1～16，預設 6）。數值越高輪廓越圓潤，GPU 頂點負擔略增。",
                new[] {
                    "Maximum subdivision factor at contact points (1-16, default 6). Higher values produce smoother silhouettes with slightly higher GPU cost.",
                    "接触部分の最大分割数（1～16、既定値 6）。高いほど輪郭が滑らかになりますが GPU 負荷がわずかに増えます。",
                    "접촉 부위의 최대 분할 계수(1~16, 기본값 6). 값이 높을수록 윤곽선이 매끄러워지지만 GPU 부하가 약간 증가합니다."
                }
            },
            {
                "目標邊長 (mm)",
                new[] {
                    "Target Edge (mm)",
                    "目標エッジ長 (mm)",
                    "목표 엣지 길이 (mm)"
                }
            },
            {
                "細分後的目標三角形邊長（2～20 mm，預設 5 mm）。數值越小網格越細密；原本已夠細的網格不會多餘細分。",
                new[] {
                    "Target subdivided edge length in millimeters (2-20 mm, default 5 mm). Smaller values subdivide more finely; already-dense meshes are not over-subdivided.",
                    "分割後の目標エッジ長（2～20 mm、既定値 5 mm）。小さいほど細かく分割され、十分に細かいメッシュは過剰に分割されません。",
                    "분할 후 목표 삼각형 엣지 길이(2~20 mm, 기본값 5 mm). 작을수록 더 세밀하게 분할되며 이미 조밀한 메시는 불필요하게 분할되지 않습니다."
                }
            },
            {
                "目前建置目標非 PC 桌機平台，上傳時將自動略過硬體細分並維持逐像素平滑法線（切換回 Windows／Linux 即可自動生效）。",
                new[] {
                    "Current build target is not PC Standalone. Hardware tessellation will be skipped automatically on upload while keeping smooth per-pixel normals (switch back to Windows/Linux to activate).",
                    "現在のビルドターゲットは PC デスクトップではないため、アップロード時はハードウェア分割を自動でスキップしスムース法線を維持します（Windows／Linux に戻すと有効になります）。",
                    "현재 빌드 타깃이 PC 데스크톱이 아니므로 업로드 시 하드웨어 테셀레이션을 자동으로 건너뛰고 스무스 노멀을 유지합니다(Windows/Linux로 전환하면 자동 적용됩니다)."
                }
            }
        };
    }
}
