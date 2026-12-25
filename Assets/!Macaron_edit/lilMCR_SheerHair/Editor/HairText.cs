using System.Collections.Generic;
using liltoon_MCR;

namespace Macaron.Hair
{
    /// <summary>
    /// UI text. Written in Traditional Chinese like the rest of lilMCR and shown in the language lilMCR uses
    /// (ML.Current: the Language popup of every lilMCR window, "Auto" follows lilToon).
    /// </summary>
    internal static class HT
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
            { "Sheer Hair 設定未完成", new[] { "Sheer Hair is not configured", "Sheer Hair の設定が完了していません", "Sheer Hair 설정이 완료되지 않았습니다" } },
            { "請指定有網格的臉部 Renderer。", new[] { "Assign a face Renderer with a mesh.", "メッシュがある顔の Renderer を指定してください。", "메시가 있는 얼굴 Renderer를 지정하세요." } },
            { "這個臉部 Renderer 屬於別的角色，請改選這個角色自己的臉部。", new[] { "This face Renderer belongs to another avatar. Choose the face of this avatar.", "この顔の Renderer は別のアバターのものです。このアバター自身の顔を指定してください。", "이 얼굴 Renderer는 다른 아바타의 것입니다. 이 아바타의 얼굴을 지정하세요." } },
            { "請指定頭髮 Renderer，並勾選至少一個含三角形的 lilToon 或 lilMCR 頭髮材質槽。FakeShadow 不能單獨使用。", new[] { "Assign a hair Renderer and select a lilToon or lilMCR hair slot with triangles. FakeShadow alone cannot be used.", "髪の Renderer を指定し、三角形を含む lilToon または lilMCR の髪のスロットを選択してください。FakeShadow 単独では使用できません。", "머리카락 Renderer를 지정하고 삼각형이 있는 lilToon 또는 lilMCR 머리카락 슬롯을 선택하세요. FakeShadow만 사용할 수 없습니다." } },
            { "已略過「{0}」，沒有勾選可用的頭髮材質槽。", new[] { "Skipped “{0}” because no usable hair slot is selected.", "有効な髪のスロットが選択されていないため「{0}」をスキップしました。", "사용 가능한 머리카락 슬롯이 선택되지 않아 “{0}”을 건너뛰었습니다." } },
            { "請選取透髮的眼睛或眉毛區域，或關閉透髮。", new[] { "Select the eye or brow area or disable Sheer Hair.", "目または眉の範囲を選択するか、透け髪をオフにしてください。", "눈이나 눈썹 영역을 선택하거나 앞머리 투과를 끄세요." } },
            { "透髮區域的面都已被其他工具（例如 Modular Avatar）移除，因此不套用透髮。", new[] { "Other tools (for example Modular Avatar) removed every face of the sheer area, so the hair stays opaque there.", "透ける範囲の面はすべて他のツール（Modular Avatar など）によって削除されたため、髪の透けは適用されません。", "투과 영역의 면이 모두 다른 도구(예: Modular Avatar)에 의해 제거되어 앞머리 투과를 적용하지 않습니다." } },
            { "請勾選可接收假影的臉部材質槽，或關閉假影。", new[] { "Select a compatible face slot to receive the shadow or disable Fake Shadow.", "疑似影を受ける対応する顔のスロットを選択するか、疑似影をオフにしてください。", "가짜 그림자를 받을 수 있는 얼굴 슬롯을 선택하거나 가짜 그림자를 끄세요." } },
            { "臉部網格、材質槽或三角形已失效，請重新選取透髮區域。", new[] { "The face mesh, material slot or triangles have changed. Select the Sheer Hair area again.", "顔のメッシュ、マテリアルスロット、または三角形が無効です。透ける範囲を選び直してください。", "얼굴 메시, 머티리얼 슬롯 또는 삼각형이 유효하지 않습니다. 투과 영역을 다시 선택하세요." } },
            { "定位 Sheer Hair 元件", new[] { "Locate Sheer Hair component", "Sheer Hair コンポーネントを表示", "Sheer Hair 컴포넌트 찾기" } },
            { "透髮・假影", new[] { "Sheer Hair / Fake Shadow", "前髪の透け・疑似影", "투과 앞머리 · 가짜 그림자" } },
            { "頭髮上原本的 FakeShadow 會沿用它的顏色與方向，改用不會畫到頭髮上的方式繪製（瀏海不再覆寫它的 Stencil 值）。", new[] {
                "The FakeShadow already on the hair keeps its color and direction but is drawn the way that never lands on the hair (the sheer bangs no longer cover its stencil value).",
                "髪にある既存の FakeShadow は色と向きをそのまま使い、髪の上に描かれない方法で描画します（透ける前髪はそのステンシル値を上書きしなくなるため）。",
                "머리카락에 있는 기존 FakeShadow는 색과 방향을 그대로 쓰고, 머리카락 위에 그려지지 않는 방식으로 그립니다 (투과 앞머리가 그 스텐실 값을 덮지 않으므로)." } },
            { "眼睛透過瀏海，瀏海影子落在臉上。", new[] { "Eyes through the bangs, bangs shadow on the face.", "前髪越しの目と、顔に落ちる前髪の影。", "앞머리 너머의 눈과 얼굴에 떨어지는 앞머리 그림자." } },
            { "建置時由 NDMF 套用，場景中的角色不會被修改；Scene 中顯示的是 NDMF 預覽（Tools ▸ NDMF ▸ Preview 可開關）。", new[] {
                "Applied by NDMF at build time; the scene avatar is never modified. The Scene view shows the NDMF preview (Tools ▸ NDMF ▸ Preview).",
                "ビルド時に NDMF が適用し、シーンのアバターは変更しません。Scene には NDMF プレビューが表示されます（Tools ▸ NDMF ▸ Preview）。",
                "빌드 시 NDMF가 적용하며 씬의 아바타는 변경되지 않습니다. Scene에는 NDMF 미리보기가 표시됩니다 (Tools ▸ NDMF ▸ Preview)." } },
            { "這個元件需要 NDMF 才會在預覽與上傳時套用（安裝 Modular Avatar 等工具時會一起裝好）。", new[] {
                "This component requires NDMF to preview and apply on upload (installed automatically with Modular Avatar or similar tools).",
                "このコンポーネントのプレビューとアップロード時の適用には NDMF が必要です（Modular Avatar などのツールと一緒にインストールされます）。",
                "이 컴포넌트는 미리보기 및 업로드 시 적용을 위해 NDMF가 필요합니다 (Modular Avatar 등 도구와 함께 설치됩니다)." } },
            { "找不到 lilMCR Sheer Hair 的 Shader，請重新匯入套件。", new[] { "lilMCR Sheer Hair shaders are missing. Re-import the package.", "lilMCR Sheer Hair のシェーダーが見つかりません。パッケージを再インポートしてください。", "lilMCR Sheer Hair 셰이더를 찾을 수 없습니다. 패키지를 다시 가져오세요." } },
            { "自動設定", new[] { "Auto setup", "自動設定", "자동 설정" } },
            { "重新偵測臉部、頭髮、接收材質，並匯入原本的 FakeShadow 設定。", new[] { "Detects the face, hair and receiver materials again and imports an existing FakeShadow.", "顔・髪・受け側マテリアルを検出し直し、既存の FakeShadow 設定を取り込みます。", "얼굴, 머리카락, 받는 머티리얼을 다시 감지하고 기존 FakeShadow 설정을 가져옵니다." } },
            { "臉部", new[] { "Face", "顔", "얼굴" } },
            { "臉部 Renderer", new[] { "Face Renderer", "顔の Renderer", "얼굴 Renderer" } },
            { "請指定臉部（通常是 Body 或 Face）。", new[] { "Set the face (usually Body or Face).", "顔を指定してください（通常は Body か Face）。", "얼굴을 지정하세요 (보통 Body 또는 Face)." } },
            { "頭髮", new[] { "Hair", "髪", "머리카락" } },
            { "瀏海、側髮等會擋住臉的頭髮。", new[] { "Bangs, side locks: hair that covers the face.", "前髪・横髪など、顔にかかる髪。", "앞머리, 옆머리 등 얼굴을 가리는 머리카락." } },
            { "點一下加入／移除。滑鼠移到按鈕上會在 Scene 標示該網格。", new[] { "Click to add / remove. Hover a button to highlight the mesh in the Scene.", "クリックで追加／解除。ボタンにマウスを乗せると Scene でメッシュを表示します。", "클릭하여 추가/제거. 버튼에 마우스를 올리면 Scene에서 메시를 표시합니다." } },
            { "追加網格", new[] { "Add Mesh", "メッシュを追加", "메시 추가" } },
            { "把這個角色底下的網格拖進來，加入頭髮清單（偵測不到的頭髮可用這個方式加入）。", new[] {
                "Drag a mesh of this avatar here to add it to the hair list (for hair that is not detected).",
                "このアバターのメッシュをドラッグして髪リストに追加します（検出されない髪はここから追加できます）。",
                "이 아바타의 메시를 끌어다 놓아 머리카락 목록에 추가합니다 (감지되지 않는 머리카락은 여기서 추가할 수 있습니다)." } },
            { "臉部 Renderer 不能加入頭髮清單。", new[] {
                "The face renderer cannot be added to the hair list.",
                "顔の Renderer は髪リストに追加できません。",
                "얼굴 Renderer는 머리카락 목록에 추가할 수 없습니다." } },
            { "只能加入這個角色底下、有網格的 Skinned Mesh Renderer 或 Mesh Renderer。", new[] {
                "Only a Skinned Mesh Renderer or Mesh Renderer with a mesh under this avatar can be added.",
                "このアバターの中にある、メッシュを持つ Skinned Mesh Renderer または Mesh Renderer のみ追加できます。",
                "이 아바타 안에 있고 메시가 있는 Skinned Mesh Renderer 또는 Mesh Renderer만 추가할 수 있습니다." } },
            { "在 Scene 點選頭髮", new[] { "Pick hair in Scene", "Scene で髪を選択", "Scene에서 머리카락 선택" } },
            { "Scene 點選中…（再按一次結束）", new[] { "Picking in Scene… (click again to finish)", "Scene で選択中…（もう一度押して終了）", "Scene에서 선택 중… (다시 눌러 종료)" } },
            { "清空", new[] { "Clear", "クリア", "비우기" } },
            { "請至少選擇一個頭髮。", new[] { "Select at least one hair mesh.", "髪を一つ以上選択してください。", "머리카락을 하나 이상 선택하세요." } },
            { "（空）", new[] { "(empty)", "（空）", "(비어 있음)" } },
            { "透髮", new[] { "Sheer bangs", "前髪の透け", "투과" } },
            { "眼睛、眉毛透過瀏海顯示。", new[] { "Eyes and brows show through the bangs.", "目・眉を前髪越しに表示します。", "눈과 눈썹이 앞머리 너머로 보입니다." } },
            { "啟用透髮", new[] { "Enable sheer bangs", "前髪の透けを有効", "투과 사용" } },
            { "透出區域", new[] { "Sheer area", "透過する範囲", "투과 영역" } },
            { "已選 {0} 個三角面（橘色）", new[] { "{0} triangles selected (orange)", "{0} 個の三角面を選択中（オレンジ）", "삼각면 {0}개 선택 (주황색)" } },
            { "尚未選取眼睛／眉毛。", new[] { "No eye / brow area selected yet.", "目・眉がまだ選択されていません。", "아직 눈/눈썹을 선택하지 않았습니다." } },
            { "UV 選取…", new[] { "UV selection…", "UV で選択…", "UV 선택…" } },
            { "選取眼睛類材質", new[] { "Select eye materials", "目に使うマテリアルを指定", "눈 머티리얼 선택" } },
            { "清除選取", new[] { "Clear selection", "選択をクリア", "선택 지우기" } },
            { "三角面", new[] { "Triangles", "三角面", "삼각면" } },
            { "UV 島", new[] { "UV islands", "UV アイランド", "UV 아일랜드" } },
            { "筆刷大小", new[] { "Brush size", "ブラシサイズ", "브러시 크기" } },
            { "臉部沒有名稱像眼睛／眉毛的材質。請用「UV 選取…」選取。", new[] {
                "The face has no material named like eyes / brows. Select them with \"UV selection…\".",
                "顔に目・眉らしい名前のマテリアルがありません。「UV で選択…」で選択してください。",
                "얼굴에 눈/눈썹 같은 이름의 머티리얼이 없습니다. \"UV 선택…\"으로 선택하세요." } },
            { "瀏海不透明度", new[] { "Bangs opacity", "前髪の不透明度", "앞머리 불투명도" } },
            { "眼睛前方的頭髮保留多少。0＝完全透出眼睛，1＝不透。", new[] { "How much of the hair in front of the eyes stays. 0 = eyes fully visible, 1 = opaque.", "目の前の髪をどれだけ残すか。0＝目が完全に見える、1＝透けない。", "눈 앞 머리카락을 얼마나 남길지. 0 = 눈이 완전히 보임, 1 = 불투명." } },
            { "側面淡出", new[] { "Side fade", "横からフェード", "측면 페이드" } },
            { "從側面／上下看時漸漸恢復成不透明的頭髮。", new[] { "Seen from the side / above / below, the hair gradually turns opaque again.", "横・上下から見るほど髪が不透明に戻ります。", "옆/위/아래에서 볼수록 머리카락이 다시 불투명해집니다." } },
            { "淡出角度", new[] { "Fade angle", "フェード角度", "페이드 각도" } },
            { "透出區域關閉 lilMCR 遮蔽", new[] { "No lilMCR occlusion in the area", "透過範囲の lilMCR 遮蔽をオフ", "투과 영역의 lilMCR 차폐 끄기" } },
            { "瀏海在深度貼圖裡蓋住眼睛，lilMCR 的 AO／接觸影會把透出的眼睛壓暗，並在半透明瀏海上留下方塊點。開啟後選取區域與其上的半透明瀏海不計算 lilMCR 遮蔽。", new[] {
                "The bangs cover the eyes in the depth texture, so lilMCR's AO / contact shadow darkens the eyes seen through them and leaves square dots on the sheer bangs. On: no lilMCR occlusion in the selected area and on the sheer bangs over it.",
                "深度テクスチャでは前髪が目を覆っているため、lilMCR の AO／接触影が透けた目を暗くし、半透明の前髪に四角い点が出ます。オンで選択範囲とその上の半透明の前髪では lilMCR 遮蔽を計算しません。",
                "깊이 텍스처에서 앞머리가 눈을 덮어 lilMCR의 AO/접촉 그림자가 비치는 눈을 어둡게 하고 반투명 앞머리에 사각 점을 남깁니다. 켜면 선택 영역과 그 위의 반투명 앞머리에서 lilMCR 차폐를 계산하지 않습니다." } },
            { "假影", new[] { "Fake shadow", "疑似影", "가짜 그림자" } },
            { "瀏海投在臉上的影子；頭髮蓋住的地方不會畫，所以不會出現在頭髮上。", new[] { "Shadow of the bangs on the face; wherever hair covers the face it is not drawn, so it never shows on the hair.", "前髪が顔に落とす影。髪が重なる部分には描かないので、髪の上には出ません。", "앞머리가 얼굴에 드리우는 그림자. 머리카락이 덮인 곳에는 그리지 않아 머리카락 위에는 나타나지 않습니다." } },
            { "啟用假影", new[] { "Enable fake shadow", "疑似影を有効", "가짜 그림자 사용" } },
            { "關閉接觸影", new[] { "Contact shadow off", "接触影をオフ", "접촉 그림자 끄기" } },
            { "接觸影：已關閉", new[] { "Contact shadow: off", "接触影：オフ", "접촉 그림자: 꺼짐" } },
            { "關閉接收假影的臉部材質的 lilMCR 接觸影，避免和假影重疊變得太黑。只在建置時套用，不會修改原本的材質；再按一次恢復。", new[] {
                "Turns lilMCR's contact shadow off on the face materials that receive the fake shadow, so the two do not stack too dark. Applied at build time only; the original materials are not changed. Click again to restore.",
                "疑似影を受ける顔マテリアルの lilMCR 接触影をオフにし、疑似影と重なって暗くなりすぎるのを防ぎます。ビルド時のみ適用し、元のマテリアルは変更しません。もう一度押すと戻ります。",
                "가짜 그림자를 받는 얼굴 머티리얼의 lilMCR 접촉 그림자를 꺼서 겹쳐 너무 어두워지는 것을 막습니다. 빌드 시에만 적용되며 원래 머티리얼은 변경되지 않습니다. 다시 누르면 복원됩니다." } },
            { "接收假影的臉部材質", new[] { "Face materials that receive the shadow", "影を受ける顔マテリアル", "그림자를 받는 얼굴 머티리얼" } },
            { "影子顏色", new[] { "Shadow color", "影の色", "그림자 색" } },
            { "乘在臉上的顏色；Alpha＝強度。", new[] { "Multiplied onto the face; alpha = strength.", "顔に乗算する色。Alpha＝強さ。", "얼굴에 곱해지는 색. 알파 = 강도." } },
            { "影子顏色貼圖", new[] { "Shadow color texture", "影の色テクスチャ", "그림자 색 텍스처" } },
            { "依頭髮 UV 乘上的顏色，與 lilToon FakeShadow 的主貼圖相同（可空）。", new[] { "Color multiplied by the hair UV, same as lilToon FakeShadow's main texture (optional).", "髪の UV で乗算する色。lilToon FakeShadow のメインテクスチャと同じ（空でも可）。", "머리카락 UV로 곱하는 색. lilToon FakeShadow의 메인 텍스처와 같음 (비워도 됨)." } },
            { "方向", new[] { "Direction", "向き", "방향" } },
            { "加在光源方向上的偏移（與 lilToon FakeShadow 的「向き」相同）。", new[] { "Added to the light direction (same as lilToon FakeShadow's direction).", "ライト方向に加える向き（lilToon FakeShadow の「向き」と同じ）。", "광원 방향에 더하는 방향 (lilToon FakeShadow의 방향과 같음)." } },
            { "距離 (m)", new[] { "Offset (m)", "距離 (m)", "거리 (m)" } },
            { "影子離開頭髮的距離。", new[] { "How far the shadow is pushed from the hair.", "影を髪から離す距離。", "그림자를 머리카락에서 떨어뜨리는 거리." } },
            { "依頭髮透明度裁切", new[] { "Cut by hair alpha", "髪の透明度で切り抜く", "머리카락 알파로 자르기" } },
            { "髮片／透明頭髮只投出髮絲形狀，不會投出四邊形。", new[] { "Card / transparent hair casts the strands, not rectangles.", "板ポリ・半透明の髪は毛束の形だけを落とします（四角形になりません）。", "카드/반투명 머리카락은 사각형이 아닌 머리카락 모양만 드리웁니다." } },
            { "從現有 FakeShadow 匯入", new[] { "Import from existing FakeShadow", "既存の FakeShadow から取り込む", "기존 FakeShadow에서 가져오기" } },
            { "已從 {0} 匯入假影設定。", new[] { "Fake shadow settings imported from {0}.", "{0} から疑似影の設定を取り込みました。", "{0}에서 가짜 그림자 설정을 가져왔습니다." } },
            { "所選頭髮上沒有 lilToon FakeShadow 材質。", new[] { "The selected hair has no lilToon FakeShadow material.", "選択した髪に lilToon FakeShadow マテリアルがありません。", "선택한 머리카락에 lilToon FakeShadow 머티리얼이 없습니다." } },
            { "原本的 lilToon FakeShadow 材質會自動移除，由此取代。", new[] { "An existing lilToon FakeShadow material is removed and replaced by this one.", "既存の lilToon FakeShadow マテリアルは自動で外し、これに置き換えます。", "기존 lilToon FakeShadow 머티리얼은 자동으로 제거되고 이것으로 대체됩니다." } },
            { "以下動畫會替換臉部／頭髮的材質，播放時透髮與假影會暫時失效：\n{0}", new[] {
                "These animations swap face / hair materials; sheer bangs and fake shadow are off while they play:\n{0}",
                "次のアニメーションは顔／髪のマテリアルを差し替えます。再生中は前髪の透けと疑似影が無効になります：\n{0}",
                "다음 애니메이션은 얼굴/머리카락 머티리얼을 교체합니다. 재생 중에는 투과와 가짜 그림자가 꺼집니다:\n{0}" } },
            { "請先在 Hierarchy 選取角色（Avatar 根物件）。", new[] { "Select the avatar (root object) in the Hierarchy first.", "先に Hierarchy でアバター（ルート）を選択してください。", "먼저 Hierarchy에서 아바타(루트 오브젝트)를 선택하세요." } },
            { "確定", new[] { "OK", "OK", "확인" } },
            // UV window
            { "透髮 UV 選取", new[] { "Sheer bangs UV selection", "前髪の透け UV 選択", "투과 UV 선택" } },
            { "選中的 UV 面 → 眼睛／眉毛透過瀏海", new[] { "Selected UV faces → eyes / brows show through the bangs", "選択した UV 面 → 前髪越しに目・眉が見える", "선택한 UV 면 → 앞머리 너머로 눈/눈썹이 보임" } },
            { "模型 Renderer", new[] { "Model Renderer", "モデルの Renderer", "모델 Renderer" } },
            { "材質槽 / Submesh", new[] { "Material slot / Submesh", "マテリアルスロット / サブメッシュ", "머티리얼 슬롯 / 서브메시" } },
            { "無材質", new[] { "No material", "マテリアルなし", "머티리얼 없음" } },
            { "重新讀取 UV", new[] { "Reload UVs", "UV を再読み込み", "UV 다시 읽기" } },
            { "重設視野", new[] { "Reset view", "表示をリセット", "보기 초기화" } },
            { "網格", new[] { "Wireframe", "ワイヤー", "와이어프레임" } },
            { "全選", new[] { "Select all", "すべて選択", "모두 선택" } },
            { "清除", new[] { "Clear", "クリア", "지우기" } },
            { "反選", new[] { "Invert", "選択を反転", "선택 반전" } },
            { "復原", new[] { "Undo selection", "選択を元に戻す", "선택 되돌리기" } },
            { "左鍵拖曳以圓形筆刷選取；Shift＋左鍵取消；[ / ] 調整筆刷大小；中鍵移動；滾輪縮放。", new[] {
                "Drag with the left button to select with a round brush; Shift + left button removes; [ / ] change the brush size; middle button pans; wheel zooms.",
                "左ドラッグで円形ブラシ選択、Shift＋左で解除、[ / ] でブラシサイズ、中ボタンで移動、ホイールで拡大縮小。",
                "왼쪽 드래그로 원형 브러시 선택, Shift+왼쪽으로 해제, [ / ]로 브러시 크기, 가운데 버튼으로 이동, 휠로 확대/축소." } },
            { "已選 {0} / {1} 個三角面（橘色）", new[] { "{0} / {1} triangles selected (orange)", "{0} / {1} 個の三角面を選択中（オレンジ）", "삼각면 {0} / {1}개 선택 (주황색)" } },
            { "選取會即時存入元件，Scene 的 NDMF 預覽會同步更新。", new[] { "The selection is saved to the component right away; the NDMF preview in the Scene follows.", "選択はすぐコンポーネントに保存され、Scene の NDMF プレビューにも反映されます。", "선택은 즉시 컴포넌트에 저장되고 Scene의 NDMF 미리보기에도 반영됩니다." } },
            { "請從 lilMCR Sheer Hair 元件的「UV 選取…」按鈕開啟。", new[] { "Open this from the \"UV selection…\" button of the lilMCR Sheer Hair component.", "lilMCR Sheer Hair コンポーネントの「UV で選択…」ボタンから開いてください。", "lilMCR Sheer Hair 컴포넌트의 \"UV 선택…\" 버튼에서 여세요." } },
            { "找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。", new[] { "No mesh: select a SkinnedMeshRenderer or MeshRenderer.", "Mesh が見つかりません。SkinnedMeshRenderer か MeshRenderer を選んでください。", "메시가 없습니다. SkinnedMeshRenderer 또는 MeshRenderer를 선택하세요." } },
            { "Mesh 沒有任何 Submesh。", new[] { "This mesh has no submeshes.", "このメッシュにはサブメッシュがありません。", "이 메시에 서브메시가 없습니다." } },
            { "儲存／載入選取範圍", new[] { "Save / load the selection", "選択範囲の保存・読み込み", "선택 범위 저장 / 불러오기" } },
            { "選取範圍圖", new[] { "Selection image", "選択範囲画像", "선택 범위 이미지" } },
            { "以 PNG 保存的選取範圍（黑色 = 選中）。同一個角色、UV 相同時，在別的改版也能載入；遮罩生成器做的遮罩也可以用。", new[] { "A selection saved as PNG (black = selected). It can be loaded in another edit of the same avatar with the same UVs; masks made by the Mask Generator work too.", "PNG で保存した選択範囲（黒 = 選択）。同じアバターで UV が同じなら、別の改変でも読み込めます。マスク生成で作ったマスクも使えます。", "PNG로 저장한 선택 범위(검은색 = 선택). 같은 아바타에서 UV가 같으면 다른 개변에서도 불러올 수 있으며, 마스크 생성기로 만든 마스크도 쓸 수 있습니다." } },
            { "儲存目前選取…", new[] { "Save selection…", "選択範囲を保存…", "현재 선택 저장…" } },
            { "把這個材質槽的選取範圍存成 PNG。", new[] { "Saves this material slot's selection as a PNG.", "このマテリアルスロットの選択範囲を PNG で保存します。", "이 머티리얼 슬롯의 선택 범위를 PNG로 저장합니다." } },
            { "載入到目前材質槽", new[] { "Load into this slot", "このスロットに読み込む", "현재 슬롯에 불러오기" } },
            { "用選取範圍圖取代這個材質槽目前的選取（可用「復原」取消）。", new[] { "Replaces this material slot's selection with the selection image (\"Undo selection\" takes it back).", "このマテリアルスロットの選択を選択範囲画像で置き換えます（「選択を元に戻す」で戻せます）。", "이 머티리얼 슬롯의 선택을 선택 범위 이미지로 바꿉니다(\"선택 되돌리기\"로 취소 가능)." } },
            { "儲存選取範圍", new[] { "Save selection", "選択範囲を保存", "선택 범위 저장" } },
            { "選中的區域會存成黑色。", new[] { "The selected area is saved in black.", "選択した範囲は黒で保存されます。", "선택한 영역은 검은색으로 저장됩니다." } },
            { "已儲存 {0} 個三角面的選取範圍。", new[] { "Saved the selection of {0} triangles.", "{0} 個の三角面の選択範囲を保存しました。", "삼각면 {0}개의 선택 범위를 저장했습니다." } },
            { "已載入 {0} 個三角面。", new[] { "Loaded {0} triangles.", "{0} 個の三角面を読み込みました。", "삼각면 {0}개를 불러왔습니다." } },
            { "只支援三角形拓撲。", new[] { "Only triangle topology is supported.", "三角形トポロジーのみ対応です。", "삼각형 토폴로지만 지원합니다." } },
            { "儲存名稱", new[] { "Save name", "保存名", "저장 이름" } },
            { "目前選取用這個名稱儲存。之後可以在「已儲存的範圍」清單中一鍵載入。", new[] { "The current selection is saved under this name. Later it can be loaded with one click from the \"Saved selections\" list.", "現在の選択をこの名前で保存します。あとで「保存済みの範囲」一覧からワンクリックで読み込めます。", "현재 선택을 이 이름으로 저장합니다. 나중에 '저장된 범위' 목록에서 한 번에 불러올 수 있습니다." } },
            { "儲存", new[] { "Save", "保存", "저장" } },
            { "把這個材質槽的選取範圍用上面的名稱儲存。", new[] { "Saves this material slot's selection under the name above.", "このマテリアルスロットの選択範囲を上の名前で保存します。", "이 머티리얼 슬롯의 선택 범위를 위의 이름으로 저장합니다." } },
            { "已儲存的範圍…", new[] { "Saved selections…", "保存済みの範囲…", "저장된 범위…" } },
            { "列出以前儲存的選取範圍（也包含遮罩生成器的遮罩）。按一下就載入到目前材質槽，可用「復原」取消。", new[] { "Lists the selections saved earlier (and the Mask Generator's masks). One click loads it into this material slot; \"Undo selection\" takes it back.", "以前に保存した選択範囲（マスク生成のマスクも含む）を一覧表示します。クリックで現在のマテリアルスロットに読み込み、「選択を元に戻す」で戻せます。", "예전에 저장한 선택 범위(마스크 생성기의 마스크 포함)를 목록으로 보여 줍니다. 누르면 현재 머티리얼 슬롯에 불러오고, \"선택 되돌리기\"로 취소할 수 있습니다." } },
            { "名稱已存在", new[] { "Name already exists", "同じ名前があります", "이름이 이미 있습니다" } },
            { "已經有名為「{0}」的選取範圍。要覆蓋嗎？", new[] { "A selection named \"{0}\" already exists. Overwrite it?", "「{0}」という名前の選択範囲がすでにあります。上書きしますか？", "'{0}' 이름의 선택 범위가 이미 있습니다. 덮어쓸까요?" } },
            { "覆蓋", new[] { "Overwrite", "上書き", "덮어쓰기" } },
            { "取消", new[] { "Cancel", "キャンセル", "취소" } },
            { "已儲存的範圍", new[] { "Saved selections", "保存済みの範囲", "저장된 범위" } },
            { "還沒有儲存的選取範圍。用「儲存」存下目前選取後會出現在這裡。", new[] { "No saved selections yet. Selections saved with \"Save\" appear here.", "まだ保存された選択範囲はありません。「保存」で保存した選択がここに表示されます。", "아직 저장된 선택 범위가 없습니다. '저장'으로 저장한 선택이 여기에 표시됩니다." } },
            { "遮罩生成器的遮罩", new[] { "Mask Generator masks", "マスク生成のマスク", "마스크 생성기의 마스크" } },
            { "（網格已改變）", new[] { "(mesh changed)", "（メッシュが変更されています）", "(메시가 바뀜)" } },
            { "（目前模型）", new[] { "(this model)", "（現在のモデル）", "(현재 모델)" } },
            { "按一下載入到目前材質槽。", new[] { "Click to load it into this material slot.", "クリックで現在のマテリアルスロットに読み込みます。", "누르면 현재 머티리얼 슬롯에 불러옵니다." } },
            { "刪除這個選取範圍。", new[] { "Delete this selection.", "この選択範囲を削除します。", "이 선택 범위를 삭제합니다." } },
            { "刪除選取範圍", new[] { "Delete selection", "選択範囲を削除", "선택 범위 삭제" } },
            { "假影：沒有勾選接收假影的臉部材質，假影未套用。", new[] { "Fake shadow: no face material slot is checked to receive it, so it was not applied.", "疑似影：影を受ける顔マテリアルが選択されていないため、適用されませんでした。", "가짜 그림자: 그림자를 받을 얼굴 머티리얼이 선택되지 않아 적용되지 않았습니다." } },
            { "臉部材質的 Render Queue 太大（{0}），頭髮需要排到 2500 之後，不會寫入深度貼圖（lilMCR 的 AO／接觸影可能變淡）。", new[] { "The face material's Render Queue is too high ({0}); the hair must draw past 2500 and will not write depth (lilMCR AO / contact shadows may look weaker).", "顔マテリアルの Render Queue が大きすぎるため（{0}）、髪は 2500 以降に描画され深度テクスチャに書き込まれません（lilMCR の AO／コンタクトシャドウが薄くなる可能性があります）。", "얼굴 머티리얼의 Render Queue가 너무 높아({0}) 머리카락이 2500 이후에 그려지며 깊이 텍스처에 기록되지 않습니다(lilMCR의 AO/접촉 그림자가 옅어질 수 있습니다)." } },
            { "假影：臉部材質 {0} 不是 lilToon／lilMCR，略過。", new[] { "Fake shadow: face material {0} is not lilToon / lilMCR; skipped.", "疑似影：顔マテリアル {0} は lilToon／lilMCR ではないためスキップしました。", "가짜 그림자: 얼굴 머티리얼 {0}이(가) lilToon/lilMCR이 아니므로 건너뜁니다." } },
            { "{0}：原本的 FakeShadow 材質已由本工具的假影取代。", new[] { "{0}: the original FakeShadow material was replaced by this tool's fake shadow.", "{0}：元の FakeShadow マテリアルはこのツールの疑似影に置き換えられました。", "{0}: 기존 FakeShadow 머티리얼이 이 도구의 가짜 그림자로 대체되었습니다." } },
            { "臉部網格的 UV8 原本有資料，選取區域的頂點已被側面淡出使用。", new[] { "The face mesh's UV8 already had data; vertices in the selected area were overwritten for side fade-out.", "顔メッシュの UV8 に既存データがあり、選択範囲の頂点が側面フェード用に上書きされました。", "얼굴 메시의 UV8에 기존 데이터가 있어 선택 영역의 정점이 측면 페이드용으로 덮어쓰기되었습니다." } },
            { "找不到 Shader「{0}」。請確認 lilMCR_SheerHair 已完整匯入。", new[] { "Shader \"{0}\" was not found. Make sure lilMCR_SheerHair is fully imported.", "Shader「{0}」が見つかりません。lilMCR_SheerHair が完全にインポートされているか確認してください。", "Shader \"{0}\"을(를) 찾을 수 없습니다. lilMCR_SheerHair가 완전히 임포트되었는지 확인하세요." } },
            { "透髮：找不到 {0} 的透明版本，{1} 在眼睛前會維持不透明。", new[] { "Sheer Hair: no transparent variant found for {0}; {1} will stay opaque in front of the eyes.", "透け髪：{0} の透過バリアントが見つからないため、{1} は目の前で不透明のままになります。", "앞머리 투과: {0}의 투명 변형을 찾을 수 없어 {1}이(가) 눈 앞에서 불투명하게 유지됩니다." } },
            { "要刪除「{0}」嗎？", new[] { "Delete \"{0}\"?", "「{0}」を削除しますか？", "'{0}'을(를) 삭제할까요?" } },
            { "刪除", new[] { "Delete", "削除", "삭제" } },
            { "Sheer Hair 預覽目前已由下列工具暫停：{0}。Play Mode 與上傳不受影響，關閉該工具視窗後會自動恢復。", new[] { "Sheer Hair preview is currently paused by: {0}. Play Mode and uploads are unaffected; it will resume automatically when those windows close.", "Sheer Hair プレビューは現在次のツールによって一時停止されています：{0}。Play モードとアップロードには影響しません。ツールを閉じると自動で再開します。", "Sheer Hair 미리보기가 현재 다음 도구에 의해 일시 중지됨: {0}. 플레이 모드와 업로드에는 영향이 없으며 해당 창을 닫으면 자동으로 다시 켜집니다." } },
            { "NDMF 預覽目前停用了 Sheer Hair，Scene 中不會顯示效果（Play Mode 與上傳不受影響）。", new[] { "Sheer Hair is currently disabled in NDMF Preview, so it is hidden in the Scene view (Play Mode and uploads are unaffected).", "NDMF プレビューで Sheer Hair が無効になっているため、Scene には表示されません（Play モードとアップロードには影響しません）。", "NDMF 미리보기에서 Sheer Hair가 비활성화되어 Scene에 표시되지 않습니다 (플레이 모드와 업로드에는 영향 없음)." } },
            { "重新啟用", new[] { "Re-enable", "再有効化", "다시 활성화" } },
        };
    }
}
