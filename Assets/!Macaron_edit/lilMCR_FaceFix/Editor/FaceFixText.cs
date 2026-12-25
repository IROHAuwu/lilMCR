using System.Collections.Generic;
using System.Runtime.CompilerServices;
using liltoon_MCR;

[assembly: InternalsVisibleTo("lilMCR.FaceFix.NDMF")]

namespace lilMCR.FaceFix
{
    /// <summary>
    /// 4-language UI localization table (zh -> en, ja, ko) synced with ML.Current.
    /// </summary>
    internal static class FaceFixText
    {
        public static string T(string zh)
        {
            if (zh == null) return null;
            var lang = ML.Current;
            if (lang == ML.Language.ChineseTraditional || !Table.TryGetValue(zh, out var row)) return zh;
            switch (lang)
            {
                case ML.Language.Japanese: return row[1];
                case ML.Language.Korean: return row[2];
                default: return row[0];
            }
        }

        public static string F(string zh, params object[] args) { return string.Format(T(zh), args); }

        // zh -> { en, ja, ko }
        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            { "這個臉部 Renderer 屬於別的角色，請改選這個角色自己的臉部。", new[] { "This face Renderer belongs to another avatar. Choose the face of this avatar.", "この顔の Renderer は別のアバターのものです。このアバター自身の顔を指定してください。", "이 얼굴 Renderer는 다른 아바타의 것입니다. 이 아바타의 얼굴을 지정하세요." } },
            { "找不到要修正的鍵。眨眼只閉一半時，在「進階設定」開啟「包含低信心目標」。", new[] { "No keys to fix. If the blink only half-closes, turn on \"Include low-confidence targets\" in Advanced.", "修正するキーが見つかりません。まばたきが半分しか閉じない場合は「詳細設定」で「低信頼ターゲットを含める」をオンにしてください。", "수정할 키가 없습니다. 눈 감기가 반만 닫히면 “고급 설정”에서 “낮은 신뢰도 대상 포함”을 켜세요." } },
            { "已永久燒入，Scene 顯示的就是結果。", new[] { "Permanently baked: the Scene shows the result.", "焼き込み済み：Scene に表示されているのが結果です。", "영구 베이크됨: Scene에 보이는 것이 결과입니다." } },
            { "已套用永久燒入。", new[] { "Permanent bake applied.", "永久焼き込みを適用済み。", "영구 베이크 적용됨." } },
            { "需要 NDMF。未安裝時請使用「永久燒入」。", new[] { "Needs NDMF. Without it, use \"Permanent Bake\".", "NDMF が必要です。未導入の場合は「永久焼き込み」を使ってください。", "NDMF가 필요합니다. 없으면 “영구 베이크”를 사용하세요." } },
            { "遮罩柔邊", new[] { "Mask softness", "マスクのぼかし", "마스크 부드러움" } },
            { "（無）", new[] { "(None)", "（なし）", "(없음)" } },
            { "改編鍵（{0}）", new[] { "Edit keys ({0})", "改変キー（{0}）", "변경 키 ({0})" } },
            { "眨眼基準鍵「{0}」權重為 {1:0.#}%，請歸零。", new[] { "Blink reference key \"{0}\" is at {1:0.#}%; set it to 0.", "まばたき基準キー「{0}」が {1:0.#}% です。0 に戻してください。", "눈 깜빡임 기준 키 “{0}”이(가) {1:0.#}%입니다. 0으로 되돌리세요." } },
            { "修正目標（{0}）", new[] { "Fix targets ({0})", "修正ターゲット（{0}）", "수정 대상 ({0})" } },
            { "重設", new[] { "Reset", "リセット", "초기화" } },
            { "{0} 個改編鍵使用 MMD 共通名稱，在 MMD 世界可能被歸零。", new[] { "{0} edit keys use common MMD names and may be reset in MMD worlds.", "{0} 個の改変キーが MMD 共通名を使っており、MMD ワールドでリセットされる可能性があります。", "{0}개의 변경 키가 MMD 공통 이름을 써서 MMD 월드에서 초기화될 수 있습니다." } },
            { "永久燒入", new[] { "Permanent Bake", "永久焼き込み", "영구 베이크" } },
            { "包含低信心目標", new[] { "Include low-confidence targets", "低信頼ターゲットを含める", "낮은 신뢰도 대상 포함" } },
            { "沒有改編鍵。", new[] { "No edit keys.", "改変キーはありません。", "변경 키가 없습니다." } },
            { "使用 Triturbo FTF 時請選「非破壞」。", new[] { "With Triturbo FTF, choose \"Non-destructive\".", "Triturbo FTF 使用時は「非破壊」を選んでください。", "Triturbo FTF 사용 시 “비파괴”를 선택하세요." } },
            { "權重 (%)", new[] { "Weight (%)", "ウェイト (%)", "가중치 (%)" } },
            { "燒入基準", new[] { "Bake into base", "ベースに焼き込み", "베이스에 베이크" } },
            { "修正項目", new[] { "What to fix", "修正する部分", "수정 항목" } },
            { "修正閉眼", new[] { "Fix closed eyes", "目閉じを修正", "눈 감기 수정" } },
            { "避開 Triturbo FTF 管理的鍵", new[] { "Skip keys managed by Triturbo FTF", "Triturbo FTF 管理のキーを除外", "Triturbo FTF가 관리하는 키 제외" } },
            { "防眼球穿模", new[] { "Eyeball clipping guard", "眼球の貫通防止", "안구 뚫림 방지" } },
            { "使用 FermataFT 時請勿永久燒入。", new[] { "Do not permanently bake with FermataFT.", "FermataFT 使用時は永久焼き込みしないでください。", "FermataFT 사용 시 영구 베이크하지 마세요." } },
            { "眼球間距 (m)", new[] { "Eyeball margin (m)", "眼球との間隔 (m)", "안구 간격 (m)" } },
            { "非破壞", new[] { "Non-destructive", "非破壊", "비파괴" } },
            { "非FT用", new[] { "Non-FT", "非FT用", "비FT용" } },
            { "修正嘴巴", new[] { "Fix mouth", "口を修正", "입 수정" } },
            { "非破壞：建置時抵銷改編。燒入基準：建置時把改編寫入網格，表情動畫不會蓋掉改編。", new[] { "Non-destructive: edits are offset at build. Bake into base: edits are written into the mesh at build, so expression animations cannot override them.", "非破壊：ビルド時に改変を打ち消します。ベースに焼き込み：ビルド時に改変をメッシュへ書き込み、表情アニメで上書きされません。", "비파괴: 빌드 시 변경을 상쇄합니다. 베이스에 베이크: 빌드 시 변경을 메시에 기록해 표정 애니메이션이 덮어쓰지 않습니다." } },
            { "離開此元件時自動關閉。", new[] { "Turns off when you leave this component.", "このコンポーネントを離れると自動でオフになります。", "이 컴포넌트를 벗어나면 자동으로 꺼집니다." } },
            { "{0} 個改編鍵也被表情動畫使用，那些表情播放時修正會不準，建議改用燒入基準。", new[] { "{0} edit keys are also used by expression animations; the repair is off while those play. Bake into base is recommended.", "{0} 個の改変キーが表情アニメでも使われ、その表情中は修正がずれます。ベースに焼き込みをおすすめします。", "{0}개의 변경 키가 표정 애니메이션에서도 쓰여 그 표정 중에는 수정이 어긋납니다. 베이스에 베이크를 권장합니다." } },
            { "{0} 個改編鍵超出 0–100，建議改用燒入基準。", new[] { "{0} edit keys are outside 0–100; Bake into base is recommended.", "{0} 個の改変キーが 0–100 の範囲外です。ベースに焼き込みをおすすめします。", "{0}개의 변경 키가 0–100 범위를 벗어났습니다. 베이스에 베이크를 권장합니다." } },
            { "{0} 個改編鍵也被表情動畫使用、{1} 個超出 0–100，建議改用燒入基準。", new[] { "{0} edit keys are also used by expression animations and {1} are outside 0–100; Bake into base is recommended.", "{0} 個の改変キーが表情アニメでも使われ、{1} 個が 0–100 の範囲外です。ベースに焼き込みをおすすめします。", "{0}개의 변경 키가 표정 애니메이션에서도 쓰이고 {1}개가 0–100 범위를 벗어났습니다. 베이스에 베이크를 권장합니다." } },

            { "臉部形態修正", new[] { "Face Shape Fix", "顔のシェイプ修正", "얼굴 셰이프 수정" } },
            { "修正臉部改編造成的閉眼與口型破圖。", new[] {
                "Repairs closed-eye and mouth shapes broken by face edits.",
                "顔の改変で崩れた閉じ目と口の形を修正します。",
                "얼굴 커스텀으로 깨진 감은 눈과 입 모양을 수정합니다." } },
            { "臉部", new[] { "Face", "顔", "얼굴" } },
            { "修正方式", new[] { "How to Fix", "修正方法", "수정 방식" } },
            { "偵測結果", new[] { "Detected Shape Keys", "検出結果", "감지 결과" } },
            { "預覽", new[] { "Preview", "プレビュー", "미리보기" } },
            { "Scene 預覽", new[] { "Scene Preview", "Scene プレビュー", "Scene 미리보기" } },
            { "停止預覽", new[] { "Stop Preview", "プレビュー停止", "미리보기 중지" } },
            { "離開此元件時自動關閉，回來時自動開啟。", new[] {
                "Turns off when you leave this component and back on when you return.",
                "このコンポーネントを離れると自動でオフ、戻ると自動でオンになります。",
                "이 컴포넌트를 벗어나면 자동으로 꺼지고, 돌아오면 자동으로 켜집니다." } },
            { "進階設定", new[] { "Advanced", "詳細設定", "고급 설정" } },
            { "Face Fix（免 Preset）", new[] {
                "Face Fix (Preset-Free)",
                "Face Fix（プリセット不要）",
                "Face Fix (프리셋 불필요)" } },
            { "利用幾何錨點與頂點級軟遮罩，自動辨識臉部改編鍵並修正閉眼與口型破圖；不需要任何外部 Preset。", new[] {
                "Uses geometric anchors and per-vertex soft masks to automatically isolate facial edits and repair eyelid closure and mouth shapes without presets.",
                "幾何アンカーと頂点単位のソフトマスクにより、プリセット不要で顔改変によるまぶた・口元の破綻を自動修復します。",
                "지오메트리 앵커와 정점 단위 소프트 마스크로 프리셋 없이 얼굴 커스텀에 의한 눈꺼풀·입 모양 깨짐을 자동 복구합니다." } },
            { "請先在 Hierarchy 選擇角色。", new[] {
                "Select an avatar in the Hierarchy first.",
                "先に Hierarchy でアバターを選択してください。",
                "먼저 Hierarchy에서 아바타를 선택하세요." } },
            { "這個元件需要 NDMF 才會在非破壞模式套用；若未安裝 NDMF，可使用下方的「永久燒入」。", new[] {
                "Non-destructive mode requires NDMF. Without NDMF, you can still use Permanent Bake below.",
                "非破壊モードには NDMF が必要です。NDMF がない場合は下の「ベイク（永久適用）」を使用できます。",
                "비파괴 모드에는 NDMF가 필요합니다. NDMF가 없으면 아래의 '영구 베이크'를 사용할 수 있습니다." } },
            { "臉部 Renderer", new[] { "Face Renderer", "顔の Renderer", "얼굴 Renderer" } },
            { "自動尋找臉部", new[] { "Find the face", "顔を自動検出", "얼굴 자동 찾기" } },
            { "請指定臉部的 Skinned Mesh Renderer。", new[] {
                "Assign the face Skinned Mesh Renderer.",
                "顔の Skinned Mesh Renderer を指定してください。",
                "얼굴의 Skinned Mesh Renderer를 지정하세요." } },
            { "運作模式", new[] { "Apply Mode", "適用モード", "적용 모드" } },
            { "非破壞 (NDMF 建置時抵銷)", new[] {
                "Non-Destructive (NDMF Cancel)",
                "非破壊（NDMF ビルド時に打ち消し）",
                "비파괴 (NDMF 빌드 시 상쇄)" } },
            { "燒入基準 (NDMF 建置時將改編寫入基礎網格)", new[] {
                "Bake Base on Build (NDMF)",
                "ベースにベイク（NDMF ビルド時）",
                "베이스에 베이크 (NDMF 빌드 시)" } },
            { "修正眨眼／閉眼表情", new[] { "Fix Eyes & Eyelids", "まばたき・目の表情を修正", "눈 깜빡임·눈 표정 수정" } },
            { "同時修正口型／Viseme", new[] { "Fix Mouth & Visemes", "口元・リップシンクも修正", "입 모양·립싱크도 수정" } },
            { "眨眼基準鍵", new[] { "Eyelid Anchor Key", "まぶた基準キー", "눈꺼풀 기준 키" } },
            { "自動偵測", new[] { "Auto Detect", "自動検出", "자동 감지" } },
            { "重新掃描", new[] { "Rescan", "再スキャン", "다시 스캔" } },
            { "重設手動調整", new[] { "Reset Overrides", "手動設定をリセット", "수동 설정 초기화" } },
            { "搜尋 Shape Key", new[] { "Search Shape Keys", "シェイプキー検索", "셰이프 키 검색" } },
            { "＋ 手動加入 Shape Key...", new[] { "+ Add Shape Key...", "+ シェイプキーを手動追加...", "+ 셰이프 키 수동 추가..." } },
            { "即時預覽 (Scene View)", new[] { "Live Preview (Scene View)", "ライブプレビュー (Scene View)", "실시간 미리보기 (Scene View)" } },
            { "測試目標", new[] { "Test Target", "テスト対象", "테스트 대상" } },
            { "預覽權重 (%)", new[] { "Preview Weight (%)", "プレビュー値 (%)", "미리보기 가중치 (%)" } },
            { "偵測到：{0} 個改編鍵、{1} 個待修目標（自動排除 {2} 個眼球／高光頂點）。", new[] {
                "Detected: {0} modifier(s), {1} repair target(s) ({2} eyeball/highlight vertices excluded).",
                "検出結果：改変キー {0} 個、修正対象 {1} 個（眼球・ハイライト頂点 {2} 個を自動除外）。",
                "감지됨: 커스텀 키 {0}개, 복구 대상 {1}개 (안구·하이라이트 정점 {2}개 자동 제외)." } },
            { "偵測到 {0} 個改編鍵會被動畫歸零，或數值超出 0–100。建議切換為「燒入基準」，否則表情動畫會蓋掉您的臉部改編。", new[] {
                "{0} active modifier(s) are reset to 0 by animations or outside 0-100. Switching to Bake Base is recommended so animations do not overwrite your face edits.",
                "アニメーションで 0 に戻される、または 0〜100 範囲外の改変キーが {0} 個あります。表情で改変が戻らないよう「ベースにベイク」をおすすめします。",
                "애니메이션에 의해 0으로 초기화되거나 0–100 범위를 벗어난 커스텀 키가 {0}개 있습니다. 표정이 얼굴 커스텀을 덮어쓰지 않도록 '베이스에 베이크' 전환을 권장합니다." } },
            { "改用燒入基準", new[] { "Switch to Bake Base", "ベースにベイクへ切替", "베이스 베이크로 전환" } },
            { "場景上的基準眨眼鍵「{0}」目前權重為 {1:0.#}%（非 0）。系統已將其排除於改編鍵之外；請確認是否為誤留預覽值。", new[] {
                "Eyelid anchor '{0}' has non-zero scene weight ({1:0.#}%). Excluded from modifiers; verify this is not left over from previewing.",
                "基準まぶたキー「{0}」の現在の値が {1:0.#}% です。改変キーから除外しましたが、テスト値の戻し忘れでないかご確認ください。",
                "기준 눈꺼풀 키 '{0}'의 현재 값이 {1:0.#}%입니다. 커스텀 키에서 제외되었으나 미리보기 잔여 값인지 확인하세요." } },
            { "{0} 已經有另一個 Face Fix，這個元件不會重複套用。", new[] {
                "{0} already has another Face Fix component. This one will be skipped.",
                "{0} にはすでに別の Face Fix があるため、このコンポーネントは適用されません。",
                "{0}에 이미 다른 Face Fix가 있어 이 컴포넌트는 건너뜁니다." } },
            { "改編鍵清單 ({0} 已選)", new[] { "Active Modifiers ({0} selected)", "改変キー一覧（{0} 個選択）", "활성 커스텀 키 ({0}개 선택)" } },
            { "修復目標清單 ({0} 已選)", new[] { "Repair Targets ({0} selected)", "修正対象一覧（{0} 個選択）", "복구 대상 목록 ({0}개 선택)" } },
            { "找不到非零權重的改編鍵（目前臉部維持預設形狀）。", new[] {
                "No non-zero modifier BlendShapes found on the face mesh.",
                "値が 0 以外の改変シェイプキーはありません。",
                "가중치가 0이 아닌 커스텀 셰이프 키가 없습니다." } },
            { "動畫衝突", new[] { "Anim Conflict", "アニメ競合", "애니메이션 충돌" } },
            { "超限值", new[] { "Out of 0-100", "範囲外", "범위 초과" } },
            { "包含低信心度目標（半睜眼／特殊表情）", new[] {
                "Include Low-Confidence Targets",
                "低信頼度の対象も含める（ジト目・特殊表情など）",
                "신뢰도가 낮은 대상 포함 (반쯤 감은 눈·특수 표정)" } },
            { "有改編鍵但沒有找到修復目標。若眨眼鍵本身只閉一半，請在「進階設定」開啟「包含低信心度目標」，或在修復目標清單手動指定。", new[] {
                "Modifiers were found but no repair targets. If the blink key itself only closes halfway, turn on \"Include Low-Confidence Targets\" under Advanced, or pick targets in the target list.",
                "改変キーはありますが修復対象が見つかりません。まばたきキー自体が半分しか閉じない場合は、「詳細設定」で「低信頼度の対象も含める」をオンにするか、対象リストで手動指定してください。",
                "변형 키는 있지만 복구 대상을 찾지 못했습니다. 깜빡임 키 자체가 절반만 감기는 경우 \"고급 설정\"에서 \"신뢰도가 낮은 대상 포함\"을 켜거나 대상 목록에서 직접 지정하세요." } },
            { "幾何與防呆設定", new[] { "Geometry & Safety", "幾何・フェイルセーフ設定", "지오메트리 및 안전 설정" } },
            { "軟遮罩柔邊圈數", new[] { "Mask Feather Rings", "マスクぼかしリング数", "마스크 페더 링 수" } },
            { "眼球球面防穿模", new[] { "Eyeball Penetration Guard", "眼球めり込み防止ガード", "안구 관통 방지 가드" } },
            { "眼球安全間距 (m)", new[] { "Eyeball Margin (m)", "眼球マージン (m)", "안구 여유 거리 (m)" } },
            { "永久燒入（選用／無 NDMF 環境）", new[] {
                "Permanent Bake (Optional / Non-NDMF)",
                "永久ベイク（任意／NDMF を使わない場合）",
                "영구 베이크 (선택 / 비-NDMF 환경)" } },
            { "已套用永久燒入網格；建置時會跳過 NDMF 重複處理。可隨時按下方按鈕還原原始網格。", new[] {
                "A permanently baked mesh is active; NDMF build pass will skip duplicate processing. You can restore the original mesh anytime.",
                "永久ベイク済みメッシュが適用されています（NDMF ビルド時は重複処理されません）。いつでも元のメッシュへ戻せます。",
                "영구 베이크된 메시가 적용 중입니다(NDMF 빌드 시 중복 처리 생략). 언제든지 원본 메시로 복원할 수 있습니다." } },
            { "永久燒入為 Mesh 資產", new[] { "Bake Permanent Mesh Asset", "Mesh アセットとして永久ベイク", "영구 Mesh 에셋으로 베이크" } },
            { "還原原始 Mesh", new[] { "Restore Original Mesh", "元の Mesh に戻す", "원본 Mesh 복원" } },
            { "與 Eye AO Guard／Sheer Hair 相容：本工具會在建置前段優先完成 BlendShape 修復，後續防眼白 AO 與瀏海透視可無縫承接。", new[] {
                "Compatible with Eye AO Guard & Sheer Hair: repairs run earlier in Transforming phase so downstream depth lids and hair passes inherit repaired shapes.",
                "Eye AO Guard・Sheer Hair と互換：ビルド前半でシェイプ修復を完了するため、後続の白目AO対策や透け髪パスもそのまま追従します。",
                "Eye AO Guard·Sheer Hair와 호환: 빌드 초반에 셰이프 복구를 완료하므로 후속 눈 흰자 AO 방지 및 앞머리 투시 패스가 그대로 이어집니다." } },
            { "左眼", new[] { "L", "左", "좌" } },
            { "右眼", new[] { "R", "右", "우" } },
            { "雙眼", new[] { "Both", "両目", "양눈" } },
            { "口部", new[] { "Mouth", "口", "입" } },
            { "覆寫", new[] { "Override", "手動指定", "수동 지정" } },
            { "自動", new[] { "Auto", "自動", "자동" } },
            { "確定永久燒入", new[] { "Confirm Permanent Bake", "永久ベイクの確認", "영구 베이크 확인" } },
            { "這會在 Assets/lilMCR/FaceFix/ 建立新 Mesh 資產並指派給角色（原始 FBX 不會被修改，之後也可按還原恢復）。是否繼續？", new[] {
                "This creates a new Mesh asset under Assets/lilMCR/FaceFix/ and assigns it to the face renderer (source FBX is untouched and can be restored anytime). Continue?",
                "Assets/lilMCR/FaceFix/ に新しい Mesh アセットを作成して適用します（元の FBX は変更されず、いつでも復元可能です）。続行しますか？",
                "Assets/lilMCR/FaceFix/에 새 Mesh 에셋을 생성하여 적용합니다(원본 FBX는 수정되지 않으며 언제든 복원 가능). 계속할까요?" } },
            { "繼續", new[] { "Continue", "続行", "계속" } },
            { "取消", new[] { "Cancel", "キャンセル", "취소" } },
            { "已完成永久燒入：{0}", new[] { "Permanent bake saved: {0}", "永久ベイクを保存しました：{0}", "영구 베이크 저장 완료: {0}" } },
            { "找不到原始 Mesh（檔案已刪除或改名），無法還原或重新燒入。請先在臉部 Renderer 指定原始 Mesh。", new[] { "The original mesh is missing (its file was deleted or renamed), so it cannot be restored or baked again. Assign the original mesh to the face renderer first.", "元の Mesh が見つかりません（ファイルの削除または名前の変更）。復元も再焼き込みもできません。先に顔の Renderer に元の Mesh を設定してください。", "원본 Mesh를 찾을 수 없습니다(파일이 삭제되었거나 이름이 바뀜). 복원하거나 다시 베이크할 수 없습니다. 먼저 얼굴 Renderer에 원본 Mesh를 지정하세요." } },
            { "已還原原始 Mesh 與權重。", new[] { "Restored original mesh and weights.", "元の Mesh とウェイトを復元しました。", "원본 Mesh와 가중치를 복원했습니다." } },
            { "沒有已啟用的改編鍵，無需建立永久燒入網格。", new[] {
                "No active modifier BlendShapes are selected; nothing to bake.",
                "有効な改変シェイプキーがないため、ベイクする必要はありません。",
                "선택된 활성 커스텀 셰이프 키가 없어 베이크할 항목이 없습니다." } },
            { "無法建立修復後網格，請檢查臉部網格與設定。", new[] {
                "Could not build repaired mesh. Check the face mesh and settings.",
                "修復メッシュを生成できませんでした。顔メッシュと設定を確認してください。",
                "복구 메시를 생성할 수 없습니다. 얼굴 메시와 설정을 확인하세요." } },
            { "目前臉部套用的是暫時預覽網格，請先關閉其他工具預覽後再執行永久燒入。", new[] {
                "The face renderer is currently using a temporary preview mesh. Disable other previews before permanent baking.",
                "現在、顔メッシュに一時プレビューメッシュが適用されています。他のプレビューを閉じてから永久ベイクを実行してください。",
                "현재 얼굴 렌더러에 임시 미리보기 메시가 적용되어 있습니다. 다른 미리보기를 끈 후 영구 베이크를 실행하세요." } },
            { "MMD衝突", new[] { "MMD Conflict", "MMD競合", "MMD 충돌" } },
            { "已偵測標準規範 ({0})：保留全部 Shape Key 名稱與索引，並自動保護 {1} 個非閉眼／加成型／組合修正型鍵避免雙重抵銷或誤判。", new[] {
                "Standards detected ({0}): preserves all BlendShape names and indices, and automatically protects {1} non-closure / additive / corrective key(s) from double subtraction or misclassification.",
                "標準規格を検出 ({0})：すべてのシェイプキー名と順序を保持し、非閉眼・加算・補正系キー {1} 個を二重打ち消しや誤判定から自動保護します。",
                "표준 규격 감지됨 ({0}): 모든 셰이프 키 이름과 인덱스를 유지하며, 비폐안·가산·보정형 키 {1}개를 이중 상쇄 및 오인식으로부터 자동 보호합니다." } },
            { "已偵測標準規範 ({0})：保留全部 Shape Key 名稱與索引，與眼動、口型及外部動畫完全相容。", new[] {
                "Standards detected ({0}): preserves all BlendShape names and indices for full compatibility with eye look, lip sync, and external animations.",
                "標準規格を検出 ({0})：すべてのシェイプキー名と順序を保持し、視線・リップシンク・外部アニメーションと完全互換で動作します。",
                "표준 규격 감지됨 ({0}): 모든 셰이프 키 이름과 인덱스를 유지하여 시선, 립싱크 및 외부 애니메이션과 완벽히 호환됩니다." } },
            { "偵測到 {0} 個改編鍵使用 MMD 共通名稱（如 じと目／笑い／困る／あ 等）：進入 MMD 世界跳舞時可能會被世界動畫歸零。若常去 MMD 世界，建議改用「燒入基準」模式。", new[] {
                "{0} active modifier(s) use shared MMD morph names (e.g., じと目, 笑い, 困る, あ) that MMD worlds may animate back to 0. Switching to Bake Base is recommended if you visit MMD worlds.",
                "MMD 共通モーフ名（じと目・笑い・困る・あ 等）の改変キーが {0} 個あります。MMD ワールドでは演出により 0 に戻されることがあるため、よく利用する場合は「ベースにベイク」をおすすめします。",
                "MMD 공용 모프 이름(じと目, 笑い, 困る, あ 등)을 사용하는 커스텀 키가 {0}개 있습니다. MMD 월드에서는 월드 애니메이션으로 0으로 초기화될 수 있으므로 '베이스에 베이크' 전환을 권장합니다." } },
            { "自動避開 Triturbo FTF 已管理的改編鍵（防雙重抵銷）", new[] {
                "Skip modifiers already managed by Triturbo FTF (avoid double-cancel)",
                "Triturbo FTF が管理する改変キーを自動除外（二重打ち消し防止）",
                "Triturbo FTF가 관리하는 커스텀 키 자동 제외 (이중 상쇄 방지)" } },
            { "偵測到 Triturbo FTF，已自動略過 {0} 個交由其處理的改編鍵。", new[] {
                "Triturbo FTF detected: automatically skipped {0} modifier(s) already handled by Triturbo FTF.",
                "Triturbo FTF を検出：重複しないよう管理対象の改変キー {0} 個を自動スキップしました。",
                "Triturbo FTF 감지됨: 중복 상쇄를 막기 위해 관리 중인 커스텀 키 {0}개를 건너뛰었습니다." } },
            { "偵測到 Triturbo FTF：建議維持「非破壞」模式（Triturbo FTF 在 Generating 階段讀取場景權重，若使用「燒入基準」會比它更晚執行）。", new[] {
                "Triturbo FTF detected: Non-Destructive mode is recommended because Triturbo FTF reads scene weights during Generating phase before Bake Base runs.",
                "Triturbo FTF 検出中：Triturbo FTF は Generating 段階で値を読み取るため、「非破壊」モードのご利用をおすすめします。",
                "Triturbo FTF 감지됨: Triturbo FTF가 Generating 단계에서 가중치를 읽으므로 '비파괴' 모드를 권장합니다." } },
            { "偵測到 FermataFT NDMF 網格修補：請勿使用「永久燒入」（會改變原始頂點雜湊並導致 FermataFT 驗證失敗）；請改用上方 NDMF 非破壞模式。", new[] {
                "FermataFT NDMF mesh patch detected: avoid Permanent Bake (changing the source mesh breaks FermataFT's vertex hash check). Use NDMF mode above instead.",
                "FermataFT の NDMF パッチを検出：「永久ベイク」を行うと元メッシュのハッシュが変わりパッチが適用できなくなるため、上の NDMF モードをご利用ください。",
                "FermataFT NDMF 메시 패치 감지됨: 영구 베이크를 사용하면 원본 정점 해시가 바뀌어 패치가 실패하므로 위의 NDMF 모드를 사용하세요." } },
        };
    }
}
