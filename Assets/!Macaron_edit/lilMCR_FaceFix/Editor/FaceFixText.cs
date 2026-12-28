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
            { "Scene 預覽", new[] { "Scene Preview", "Scene プレビュー", "Scene 미리보기" } },
            { "停止預覽", new[] { "Stop Preview", "プレビュー停止", "미리보기 중지" } },
            { "進階設定", new[] { "Advanced", "詳細設定", "고급 설정" } },
            { "請先在 Hierarchy 選擇角色。", new[] {
                "Select an avatar in the Hierarchy first.",
                "先に Hierarchy でアバターを選択してください。",
                "먼저 Hierarchy에서 아바타를 선택하세요." } },
            { "臉部 Renderer", new[] { "Face Renderer", "顔の Renderer", "얼굴 Renderer" } },
            { "自動尋找臉部", new[] { "Find the face", "顔を自動検出", "얼굴 자동 찾기" } },
            { "請指定臉部的 Skinned Mesh Renderer。", new[] {
                "Assign the face Skinned Mesh Renderer.",
                "顔の Skinned Mesh Renderer を指定してください。",
                "얼굴의 Skinned Mesh Renderer를 지정하세요." } },
            { "運作模式", new[] { "Apply Mode", "適用モード", "적용 모드" } },
            { "眨眼基準鍵", new[] { "Eyelid Anchor Key", "まぶた基準キー", "눈꺼풀 기준 키" } },
            { "自動偵測", new[] { "Auto Detect", "自動検出", "자동 감지" } },
            { "重新掃描", new[] { "Rescan", "再スキャン", "다시 스캔" } },
            { "＋ 手動加入 Shape Key...", new[] { "+ Add Shape Key...", "+ シェイプキーを手動追加...", "+ 셰이프 키 수동 추가..." } },
            { "測試目標", new[] { "Test Target", "テスト対象", "테스트 대상" } },
            { "改用燒入基準", new[] { "Switch to Bake Base", "ベースにベイクへ切替", "베이스 베이크로 전환" } },
            { "{0} 已經有另一個 Face Fix，這個元件不會重複套用。", new[] {
                "{0} already has another Face Fix component. This one will be skipped.",
                "{0} にはすでに別の Face Fix があるため、このコンポーネントは適用されません。",
                "{0}에 이미 다른 Face Fix가 있어 이 컴포넌트는 건너뜁니다." } },
            { "動畫衝突", new[] { "Anim Conflict", "アニメ競合", "애니메이션 충돌" } },
            { "超限值", new[] { "Out of 0-100", "範囲外", "범위 초과" } },
            { "還原原始 Mesh", new[] { "Restore Original Mesh", "元の Mesh に戻す", "원본 Mesh 복원" } },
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
        };
    }
}
