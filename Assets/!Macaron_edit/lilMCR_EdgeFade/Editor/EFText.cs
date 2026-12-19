using System.Collections.Generic;
using liltoon_MCR;

namespace lilMCR.EdgeFade
{
    /// <summary>
    /// UI text. Written in Traditional Chinese like the rest of lilMCR and shown in the language lilMCR uses
    /// (ML.Current: the Language popup of every lilMCR window, "Auto" follows lilToon).
    /// </summary>
    internal static class EFText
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
            { "0 = 保留原色；1 = 完全扣除混入邊緣的底色。", new[] { "0 = keep the original colors; 1 = fully remove the background mixed into the edges.", "0 = 元の色のまま、1 = 縁に混ざった下地色を完全に取り除きます。", "0 = 원래 색 유지, 1 = 가장자리에 섞인 바탕색을 완전히 제거합니다." } },
            { "{0}：這個材質已經含有邊緣淡出的遮罩（可能是轉換或複製出來的），再套用會疊加兩次淡出。請改從原本的材質套用。", new[] { "{0}: this material already has an edge fade mask (likely a converted or duplicated copy); applying again stacks a second fade. Apply from the original material instead.", "{0}：このマテリアルには既に縁のぼかしマスクがあります（変換または複製されたコピーの可能性）。再度適用するとぼかしが二重になります。元のマテリアルから適用してください。", "{0}: 이 머티리얼에는 이미 가장자리 페이드 마스크가 있습니다(변환되거나 복제된 사본일 수 있음). 다시 적용하면 페이드가 두 번 겹칩니다. 원래 머티리얼에서 적용하세요." } },
            { "Scene 預覽期間會暫停 NDMF 預覽，關閉預覽或視窗後自動恢復。", new[] { "NDMF previews are paused while the Scene preview is on and come back when it or the window is closed.", "Scene プレビュー中は NDMF のプレビューを一時停止し、プレビューかウィンドウを閉じると元に戻ります。", "Scene 미리보기 중에는 NDMF 미리보기를 일시 정지하고, 미리보기나 창을 닫으면 자동으로 복원합니다." } },
            { "{0}：這個材質還包含皮膚等其他部分，Render Queue 改為 {1}，讓皮膚繼續有 SSAO 和接觸影。", new[] { "{0}: this material also holds skin and other parts, so Render Queue is set to {1} to keep SSAO and contact shadows on the skin.", "{0}：このマテリアルには肌など他の部分も含まれるため、肌の SSAO と接触影を保つよう Render Queue を {1} にしました。", "{0}: 이 머티리얼에는 피부 등 다른 부분도 포함되어 있어, 피부의 SSAO와 접촉 그림자를 유지하도록 Render Queue를 {1}(으)로 설정했습니다." } },
            { "2501 以上不會被畫進深度貼圖，世界 AO 不會在薄片邊緣產生光暈。建議：眉毛 2501、眼線 2502、睫毛 2503。材質還包含皮膚時會自動改用 2460，讓皮膚保有 SSAO 和接觸影。", new[] { "2501 and above is not drawn into the depth texture, so world AO makes no halo around the sheet. Suggested: brows 2501, eye lines 2502, lashes 2503. When the material also holds skin, 2460 is used instead so the skin keeps SSAO and contact shadows.", "2501 以上は深度テクスチャに描かれないため、ワールドの AO が薄いメッシュの縁に光輪を作りません。おすすめ：眉 2501、アイライン 2502、まつ毛 2503。マテリアルに肌も含まれる場合は、肌の SSAO と接触影を保つため自動で 2460 になります。", "2501 이상은 깊이 텍스처에 그려지지 않아 월드 AO가 얇은 메시 가장자리에 후광을 만들지 않습니다. 권장: 눈썹 2501, 아이라인 2502, 속눈썹 2503. 머티리얼에 피부도 포함되어 있으면 피부의 SSAO와 접촉 그림자를 유지하도록 자동으로 2460을 사용합니다." } },
            { "Render Queue", new[] { "Render Queue", "Render Queue", "Render Queue" } },
            { "{0}：不是 lilToon 系列的 Shader，只替換了貼圖，請自行改成半透明模式。", new[] { "{0}: not a lilToon-based shader; only the texture was replaced. Switch it to a transparent mode yourself.", "{0}：lilToon 系のシェーダーではないため、テクスチャだけ置き換えました。半透明モードへの切り替えは手動で行ってください。", "{0}: lilToon 계열 셰이더가 아니어서 텍스처만 교체했습니다. 반투명 모드로 직접 바꿔 주세요." } },
            { "{0}：找不到對應的半透明 Shader，只替換了貼圖。", new[] { "{0}: no matching transparent shader was found; only the texture was replaced.", "{0}：対応する半透明シェーダーが見つからないため、テクスチャだけ置き換えました。", "{0}: 대응하는 반투명 셰이더를 찾지 못해 텍스처만 교체했습니다." } },
            { "{0}：材質沒有主貼圖，無法套用。", new[] { "{0}: the material has no main texture, so it cannot be applied.", "{0}：マテリアルにメインテクスチャがないため適用できません。", "{0}: 머티리얼에 메인 텍스처가 없어 적용할 수 없습니다." } },
            { "{0}：網格已變更，請重新選取範圍。", new[] { "{0}: the mesh has changed. Select the area again.", "{0}：メッシュが変更されました。範囲を選び直してください。", "{0}: 메시가 변경되었습니다. 범위를 다시 선택하세요." } },
            { "{0}：網格沒有 UV。", new[] { "{0}: the mesh has no UV.", "{0}：メッシュに UV がありません。", "{0}: 메시에 UV가 없습니다." } },
            { "{0}：這種 Shader 不會自動切換模式，只替換了貼圖。", new[] { "{0}: this kind of shader is not switched automatically; only the texture was replaced.", "{0}：この種類のシェーダーはモードを自動で切り替えないため、テクスチャだけ置き換えました。", "{0}: 이런 종류의 셰이더는 모드를 자동으로 바꾸지 않아 텍스처만 교체했습니다." } },
            { "透明度的套用方式", new[] { "How the alpha is applied", "透明度の適用方法", "투명도 적용 방식" } },
            { "取代", new[] { "Replace", "置き換え", "대체" } },
            { "保持原本模式", new[] { "Keep the current mode", "元のモードのまま", "원래 모드 유지" } },
            { "半透明（建議）", new[] { "Transparent (recommended)", "半透明（推奨）", "반투명 (권장)" } },
            { "半透明：漸層最平滑（建議）。Alpha to Coverage：保留深度寫入，排序問題最少，但沒有 MSAA 時等於裁切。保持：只替換貼圖。", new[] { "Transparent: the smoothest gradient (recommended). Alpha to Coverage: keeps depth writing and has the fewest sorting issues, but without MSAA it is a cutout. Keep: only the texture is replaced.", "半透明：最もなめらかなグラデーション（推奨）。Alpha to Coverage：深度書き込みを残し、並び順の問題が最も少ないですが、MSAA がないとカットアウトと同じです。そのまま：テクスチャだけ置き換えます。", "반투명: 가장 부드러운 그라데이션 (권장). Alpha to Coverage: 깊이 기록을 유지해 정렬 문제가 가장 적지만 MSAA가 없으면 컷아웃과 같습니다. 유지: 텍스처만 교체합니다." } },
            { "固定（公釐）", new[] { "Fixed (millimeters)", "固定（ミリ）", "고정 (밀리미터)" } },
            { "大於 1 = 邊緣更快變透明；小於 1 = 邊緣保留更多。", new[] { "Above 1 = the edge becomes transparent sooner; below 1 = more of the edge is kept.", "1 より大きい = 縁が早く透明になる、1 より小さい = 縁が多く残る。", "1보다 크면 가장자리가 더 빨리 투명해지고, 1보다 작으면 가장자리가 더 많이 남습니다." } },
            { "容許度", new[] { "Tolerance", "許容度", "허용도" } },
            { "寬度單位", new[] { "Width unit", "幅の単位", "폭 단위" } },
            { "底色", new[] { "Background color", "下地色", "바탕색" } },
            { "底色 RGB({0},{1},{2})，容許度 {3:F3}，過渡 {4:F3}", new[] { "Background RGB({0},{1},{2}), tolerance {3:F3}, transition {4:F3}", "下地色 RGB({0},{1},{2})、許容度 {3:F3}、遷移 {4:F3}", "바탕색 RGB({0},{1},{2}), 허용도 {3:F3}, 전환 {4:F3}" } },
            { "描繪模式", new[] { "Render mode", "描画モード", "렌더링 모드" } },
            { "曲線", new[] { "Curve", "カーブ", "커브" } },
            { "曲線強度 (gamma)", new[] { "Curve strength (gamma)", "カーブの強さ (gamma)", "커브 강도 (gamma)" } },
            { "最低不透明度", new[] { "Minimum opacity", "最小不透明度", "최소 불투명도" } },
            { "最高不透明度", new[] { "Maximum opacity", "最大不透明度", "최대 불투명도" } },
            { "柔和", new[] { "Soft", "やわらか", "부드럽게" } },
            { "正值 = 從更內側開始淡出；負值 = 邊緣保留更多顏色。", new[] { "Positive = the fade starts further in; negative = more color is kept at the edge.", "正の値 = より内側からフェード、負の値 = 縁に色を多く残します。", "양수 = 더 안쪽부터 페이드, 음수 = 가장자리에 색을 더 남깁니다." } },
            { "清除", new[] { "Clear", "クリア", "비우기" } },
            { "漸層寬度", new[] { "Fade width", "グラデーション幅", "그라데이션 폭" } },
            { "漸層寬度 (mm)", new[] { "Fade width (mm)", "グラデーション幅 (mm)", "그라데이션 폭 (mm)" } },
            { "結果遮罩", new[] { "Result mask", "結果のマスク", "결과 마스크" } },
            { "線性", new[] { "Linear", "リニア", "선형" } },
            { "自動判斷底色", new[] { "Detect the background color", "下地色を自動判定", "바탕색 자동 판정" } },
            { "自然", new[] { "Natural", "自然", "자연스럽게" } },
            { "貼圖", new[] { "Texture", "テクスチャ", "텍스처" } },
            { "過渡寬度", new[] { "Transition width", "遷移の幅", "전환 폭" } },
            { "遮罩解析度", new[] { "Mask resolution", "マスク解像度", "마스크 해상도" } },
            { "選取範圍的邊界也淡出", new[] { "Fade at the selection border too", "選択範囲の境目もフェード", "선택 범위 경계도 페이드" } },
            { "邊緣偏移", new[] { "Edge offset", "縁のオフセット", "가장자리 오프셋" } },
            { "邊緣淡出", new[] { "Edge Fade", "縁のぼかし", "가장자리 페이드" } },
            { "重設檢視", new[] { "Reset view", "表示をリセット", "보기 초기화" } },
            { "銳利", new[] { "Sharp", "シャープ", "선명하게" } },
            { "預設", new[] { "Presets", "プリセット", "프리셋" } },
            { "{0}：材質沒有主貼圖，改用網格邊緣。", new[] { "{0}: the material has no main texture; using the mesh edge instead.", "{0}：マテリアルにメインテクスチャがないため、メッシュの縁を使います。", "{0}: 머티리얼에 메인 텍스처가 없어 메시 가장자리를 사용합니다." } },
            { "{0}：選取範圍內找不到與底色不同的圖案，整片都會變透明。請關閉「自動判斷底色」手動指定，或改用網格邊緣。", new[] { "{0}: no drawing different from the background was found in the selection, so all of it becomes transparent. Turn off \"Detect background automatically\" and set it by hand, or use the mesh edge.", "{0}：選択範囲に下地と違う模様が見つからず、全体が透明になります。「下地色を自動判定」をオフにして手動で指定するか、メッシュの縁を使ってください。", "{0}: 선택 범위에서 바탕색과 다른 무늬를 찾지 못해 전체가 투명해집니다. '바탕색 자동 판정'을 끄고 직접 지정하거나 메시 가장자리를 사용하세요." } },
            { "{0}：選取範圍外圍的顏色不一致，自動判斷的底色可能不準。", new[] { "{0}: the colors around the selection's outline differ, so the detected background may be off.", "{0}：選択範囲の外周の色がそろっていないため、自動判定した下地色は正確でない可能性があります。", "{0}: 선택 범위 외곽의 색이 고르지 않아 자동 판정한 바탕색이 정확하지 않을 수 있습니다." } },
            { "儲存位置：{0}", new[] { "Saved to: {0}", "保存先：{0}", "저장 위치: {0}" } },
            { "去除底色殘邊", new[] { "Remove background fringe", "下地色のフチを除去", "바탕색 잔테두리 제거" } },
            { "套用", new[] { "Apply", "適用", "적용" } },
            { "已套用。檔案儲存在 {0}", new[] { "Applied. Files saved in {0}", "適用しました。ファイルは {0} に保存されています。", "적용했습니다. 파일은 {0}에 저장되었습니다." } },
            { "已還原。產生的檔案沒有刪除。", new[] { "Restored. The generated files were not deleted.", "元に戻しました。生成したファイルは削除されていません。", "되돌렸습니다. 생성된 파일은 삭제되지 않았습니다." } },
            { "從輪廓到中心的距離中，有多少比例用來淡出。", new[] { "How much of the distance from the outline to the center fades.", "輪郭から中心までの距離のうち、フェードに使う割合。", "윤곽에서 중심까지의 거리 중 페이드에 쓰는 비율." } },
            { "沒有可以套用的對象。請先選取範圍。", new[] { "Nothing to apply. Select an area first.", "適用できる対象がありません。先に範囲を選択してください。", "적용할 대상이 없습니다. 먼저 범위를 선택하세요." } },
            { "相乘", new[] { "Multiply", "乗算", "곱하기" } },
            { "相對（形狀大小的比例）", new[] { "Relative (part of the shape's size)", "相対（形の大きさに対する割合）", "상대 (형태 크기에 대한 비율)" } },
            { "網格線", new[] { "Wire", "ワイヤー", "와이어" } },
            { "網格邊緣", new[] { "Mesh edge", "メッシュの縁", "메시 가장자리" } },
            { "自動（建議）", new[] { "Auto (recommended)", "自動（推奨）", "자동 (권장)" } },
            { "自動：原本不透明的材質用「取代」（貼圖原本的透明度沒有被用過，可能是任意值），原本就半透明的用「相乘」。", new[] { "Auto: materials that were opaque use Replace (their texture alpha was never shown and may hold anything); materials that were already transparent use Multiply.", "自動：もともと不透明のマテリアルは「置き換え」（テクスチャの透明度は使われておらず、任意の値の可能性があります）、もともと半透明のものは「乗算」を使います。", "자동: 원래 불투명한 머티리얼은 '대체'(텍스처의 투명도가 쓰인 적이 없어 임의의 값일 수 있음), 원래 반투명한 머티리얼은 '곱하기'를 사용합니다." } },
            { "輸出", new[] { "Output", "出力", "출력" } },
            { "還原原本的材質", new[] { "Restore original material", "元のマテリアルに戻す", "원래 머티리얼로 되돌리기" } },
            { "重新套用", new[] { "Apply again", "再適用", "다시 적용" } },
            { "網格邊緣判斷的 UV 島：只選了網格片的一部分時，選取範圍與未選取部分的交界也當作邊緣。", new[] { "Mesh edge islands: when only part of a mesh piece is selected, the border between selected and unselected triangles also counts as an edge.", "メッシュの縁で判定する UV アイランド：メッシュの一部だけを選んだとき、選択範囲と未選択部分の境目も縁として扱います。", "메시 가장자리 판정 UV 섬: 메시 조각의 일부만 선택했을 때 선택 범위와 선택하지 않은 부분의 경계도 가장자리로 취급합니다." } },
            { "已選 {0} 個三角面（網格邊緣 {1}）", new[] { "{0} triangles selected ({1} by mesh edge)", "{0} 個の三角面を選択中（メッシュの縁 {1}）", "삼각형 {0}개 선택됨 (메시 가장자리 {1})" } },
            { "新加入的 UV 島", new[] { "New islands use", "新しく選ぶアイランド", "새로 고르는 UV 섬" } },
            { "全部改為網格邊緣", new[] { "All to mesh edge", "すべてメッシュの縁", "모두 메시 가장자리로" } },
            { "全部改為顏色判斷", new[] { "All to color", "すべて色判定", "모두 색 판정으로" } },
            { "原本的材質不是專案中的檔案，無法套用。", new[] { "The original material is not a file in the project, so it cannot be applied.", "元のマテリアルがプロジェクト内のファイルではないため、適用できません。", "원래 머티리얼이 프로젝트 안의 파일이 아니어서 적용할 수 없습니다." } },
            { "只處理與外圈相連的底色", new[] { "Only background connected to the outer ring", "外周につながった下地色だけ", "바깥 테두리와 이어진 바탕색만" } },
            { "和底色的差距在這個值以下的顏色完全透明。", new[] { "Colors this close to the background or closer become fully transparent.", "下地色との差がこの値以下の色は完全に透明になります。", "바탕색과의 차이가 이 값 이하인 색은 완전히 투명해집니다." } },
            { "在 Scene 中預覽", new[] { "Preview in the Scene", "Scene でプレビュー", "Scene에서 미리보기" } },
            { "外圈漸層（所有 UV 島）", new[] { "Outline fade (all islands)", "外周グラデーション（すべての UV アイランド）", "외곽 그라데이션 (모든 UV 섬)" } },
            { "左鍵：加入／移除 UV 島。右鍵：切換判斷方式（橘色 = 顏色判斷：接近底色且在外圈的部分變透明；藍色 = 只從網格邊緣淡出）。滾輪縮放、中鍵拖曳移動。", new[] { "Left-click: add / remove a UV island. Right-click: switch how it is shaped (orange = color: parts close to the background color and on the outer ring become transparent; blue = fade from the mesh edge only). Scroll to zoom, middle-drag to pan.", "左クリック：UV アイランドを追加／解除。右クリック：判定方法を切り替え（オレンジ = 色判定：下地色に近く外周にある部分を透明に。青 = メッシュの縁からのフェードのみ）。ホイールで拡大、中ボタンドラッグで移動。", "왼쪽 클릭: UV 섬 추가/제거. 오른쪽 클릭: 판정 방식 전환 (주황색 = 색 판정: 바탕색에 가깝고 바깥 테두리에 있는 부분을 투명하게, 파란색 = 메시 가장자리에서만 페이드). 휠로 확대, 가운데 버튼 드래그로 이동." } },
            { "找不到原本的材質。", new[] { "The original material was not found.", "元のマテリアルが見つかりません。", "원래 머티리얼을 찾을 수 없습니다." } },
            { "用 UV 島外圈的顏色當作底色（通常是白色）。", new[] { "Uses the color on the island's outer ring as the background (usually white).", "UV アイランドの外周の色を下地色として使います（通常は白）。", "UV 섬 바깥 테두리의 색을 바탕색으로 사용합니다 (보통 흰색)." } },
            { "網格", new[] { "Mesh", "メッシュ", "메시" } },
            { "被圖案包住的小塊同色部分（高光等）保持不透明。", new[] { "Small background-colored spots enclosed by the drawing (highlights) stay opaque.", "模様に囲まれた小さな同色部分（ハイライトなど）は不透明のままにします。", "무늬에 둘러싸인 작은 같은 색 부분(하이라이트 등)은 불투명하게 유지합니다." } },
            { "請指定要處理的網格（Skinned Mesh Renderer 或 Mesh Renderer）。", new[] { "Set the mesh to process (Skinned Mesh Renderer or Mesh Renderer).", "処理するメッシュ（Skinned Mesh Renderer または Mesh Renderer）を指定してください。", "처리할 메시(Skinned Mesh Renderer 또는 Mesh Renderer)를 지정하세요." } },
            { "讓眉毛、眼線、眼睛等薄片網格的邊緣柔和地變透明，不需要自己畫遮罩。選擇網格與材質槽，在右邊點選要處理的 UV 島，確認 Scene 中的預覽後按「套用」：會產生半透明材質與遮罩貼圖並替換到網格上（不會在角色上新增物件）。", new[] { "Softens the edges of thin sheets such as brows, eye lines and eyes into transparency, no mask painting needed. Pick the mesh and material slot, click the UV islands on the right, check the preview in the Scene and press Apply: a transparent material and a mask texture are created and put on the mesh (nothing is added to the avatar).", "眉・アイライン・目などの薄いメッシュの縁をやわらかく透明にします。マスクを描く必要はありません。メッシュとマテリアルスロットを選び、右側で処理する UV アイランドをクリックし、Scene のプレビューを確認して「適用」を押すと、半透明マテリアルとマスクテクスチャを作成してメッシュに設定します（アバターにオブジェクトは追加しません）。", "눈썹, 아이라인, 눈 등 얇은 메시의 가장자리를 부드럽게 투명하게 만듭니다. 마스크를 그릴 필요가 없습니다. 메시와 머티리얼 슬롯을 고르고 오른쪽에서 처리할 UV 섬을 클릭한 뒤 Scene의 미리보기를 확인하고 '적용'을 누르면 반투명 머티리얼과 마스크 텍스처를 만들어 메시에 설정합니다 (아바타에 오브젝트를 추가하지 않습니다)." } },
            { "越大，從透明到不透明的過渡越柔和。", new[] { "Higher: a softer change from transparent to opaque.", "大きいほど、透明から不透明への変化がやわらかくなります。", "클수록 투명에서 불투명으로의 변화가 부드러워집니다." } },
            { "顏色判斷", new[] { "Color", "色判定", "색 판정" } },
            { "顏色判斷（橘色的 UV 島）", new[] { "Color (orange islands)", "色判定（オレンジの UV アイランド）", "색 판정 (주황색 UV 섬)" } },
            { "透明度低於這個值的像素不畫。太大會切掉淡出的部分，建議 0.001。", new[] { "Pixels with alpha below this are not drawn. Too high cuts the fade off; 0.001 recommended.", "透明度がこの値より低いピクセルは描画しません。大きすぎるとフェード部分が切れます。0.001 推奨。", "투명도가 이 값보다 낮은 픽셀은 그리지 않습니다. 너무 크면 페이드 부분이 잘립니다. 0.001 권장." } },
            { "網格三角面數已變更（{0} → {1}），已清除先前儲存的選取範圍，請重新選取。", new[] { "The mesh triangle count changed ({0} -> {1}). The previously saved selection was cleared; please select the area again.", "メッシュの三角面数が変更されました（{0} → {1}）。保存されていた選択範囲をクリアしました。範囲を選び直してください。", "메시의 삼각형 수가 변경되었습니다({0} → {1}). 이전에 저장된 선택 범위를 지웠으니 영역을 다시 선택해 주세요." } },
            { "先前選取的三角面已在網格編輯中全數移除，已清除選取範圍，請重新選取。", new[] { "All previously selected triangles were removed by the mesh edit. The selection was cleared; please select the area again.", "選択していた三角面はメッシュ編集ですべて削除されました。選択範囲をクリアしました。範囲を選び直してください。", "이전에 선택한 삼각형이 메시 편집으로 모두 제거되었습니다. 선택 범위를 지웠으니 영역을 다시 선택해 주세요." } },
            { "還原後的網格無法讀取幾何資料，無法對應先前的選取範圍，已清除選取，請重新選取。", new[] { "The restored mesh is not readable, so the previous selection could not be remapped. The selection was cleared; please select the area again.", "復元後のメッシュはジオメトリを読み取れないため、以前の選択範囲を対応付けられませんでした。選択範囲をクリアしました。範囲を選び直してください。", "복원된 메시의 지오메트리를 읽을 수 없어 이전 선택 범위를 매핑할 수 없습니다. 선택 범위를 지웠으니 영역을 다시 선택해 주세요." } },
            { "背面剔除", new[] { "Backface culling", "裏面カリング", "뒷면 컬링" } },
            { "剔除背面（建議）", new[] { "Cull Back (recommended)", "裏面をカリング（推奨）", "뒷면 컬링 (권장)" } },
            { "保持原本設定", new[] { "Keep original", "元の設定を保持", "원래 설정 유지" } },
            { "雙層封閉的眼睛／虹膜若保留 Cull Off，半透明前景會與背面互搶深度而產生鋸齒破面。建議剔除背面；單層雙面薄片需從背面觀看時再選「保持原本設定」。", new[] { "Closed double-layer eyes/irises with Cull Off self-occlude when made transparent with ZWrite On, causing sawtooth cracks. Cull Back is recommended; choose Keep original only for single-sheet double-sided parts.", "二層で閉じた目・虹彩を Cull Off のまま ZWrite On の半透明にすると、前後面が深度を取り合ってギザギザの破綻が起きます。裏面カリングを推奨します。片面シートを裏から見る場合のみ「元の設定を保持」を選んでください。", "양면이 닫힌 눈/홍채에 Cull Off를 유지한 채 ZWrite On 반투명으로 바꾸면 앞뒤가 깊이를 다투어 톱니 깨짐이 생깁니다. 뒷면 컬링을 권장하며, 양면이 보여야 하는 단층 시트에만 '원래 설정 유지'를 선택하세요." } },
        };
    }
}
