using System.Collections.Generic;
using System.Runtime.CompilerServices;
using liltoon_MCR;

[assembly: InternalsVisibleTo("lilMCR.EyeAOCap.NDMF")]

namespace lilMCR.EyeAOCap
{
    /// <summary>
    /// UI text. Written in Traditional Chinese like the rest of lilMCR and shown in the language lilMCR uses
    /// (ML.Current: the Language popup of every lilMCR window, "Auto" follows lilToon).
    /// </summary>
    internal static class EyeCapText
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
            { "這個臉部 Renderer 屬於別的角色，請改選這個角色自己的臉部。", new[] {
                "This face Renderer belongs to another avatar. Choose the face of this avatar.",
                "この顔の Renderer は別のアバターのものです。このアバター自身の顔を指定してください。",
                "이 얼굴 Renderer는 다른 아바타의 것입니다. 이 아바타의 얼굴을 지정하세요." } },
            { "Scene 預覽", new[] {
                "Scene Preview",
                "Scene プレビュー",
                "Scene 미리보기" } },
            { "停止預覽", new[] {
                "Stop Preview",
                "プレビュー停止",
                "미리보기 중지" } },
            { "已選 {0} 個", new[] {
                "{0} selected",
                "{0} 個選択",
                "{0}개 선택" } },
            { "形狀", new[] {
                "Shape",
                "形状",
                "형태" } },
            { "找不到 Shader，請重新匯入套件。", new[] {
                "Shader not found. Reimport the package.",
                "Shader が見つかりません。パッケージを再インポートしてください。",
                "Shader를 찾을 수 없습니다. 패키지를 다시 가져오세요." } },
            { "眼洞", new[] {
                "Eye Holes",
                "目の穴",
                "눈 구멍" } },
            { "臉部", new[] {
                "Face",
                "顔",
                "얼굴" } },
            { "臉部有額外材質欄位，無法預覽。", new[] {
                "The face has extra material slots; preview unavailable.",
                "顔に追加マテリアル枠があるためプレビューできません。",
                "얼굴에 추가 머티리얼 슬롯이 있어 미리보기를 할 수 없습니다." } },
            { "輸出", new[] {
                "Output",
                "出力",
                "출력" } },
            { "避免世界 AO 壓暗眼白。", new[] {
                "Keeps world AO from darkening the eye whites.",
                "ワールドの AO で白目が暗くなるのを防ぎます。",
                "월드 AO가 흰자를 어둡게 하지 않도록 합니다." } },
            { "離開此元件時自動關閉。", new[] {
                "Turns off when you leave this component.",
                "このコンポーネントを離れると自動で停止します。",
                "이 컴포넌트를 벗어나면 자동으로 꺼집니다." } },
            { "需要 NDMF。", new[] {
                "Requires NDMF.",
                "NDMF が必要です。",
                "NDMF가 필요합니다." } },
            { "預覽", new[] {
                "Preview",
                "プレビュー",
                "미리보기" } },
            { "眼白 AO 防止", new[] { "Eye AO Guard", "白目のAO対策", "흰자위 AO 방지" } },
            { "在眼洞上產生一片只寫入深度貼圖的隱形蓋子，世界的 AO（後處理）不會再把眼白壓暗。蓋子跟著眨眼與所有表情變形，不改變外觀。", new[] {
                "Adds an invisible lid over the eye openings that only exists in the depth texture, so world AO (post processing) no longer darkens the eye whites. The lid follows blinking and every expression and does not change the look.",
                "目の穴に深度テクスチャにだけ書き込む見えないふたを作り、ワールドの AO（ポストプロセス）が白目を暗くしないようにします。ふたはまばたきや全ての表情に合わせて変形し、見た目は変わりません。",
                "눈 구멍 위에 깊이 텍스처에만 기록되는 보이지 않는 덮개를 만들어, 월드 AO(포스트 프로세싱)가 흰자위를 어둡게 하지 않게 합니다. 덮개는 눈 깜빡임과 모든 표정을 따라 변형되며 외형은 바뀌지 않습니다." } },
            { "這個元件需要 NDMF 才會在預覽與上傳時套用（安裝 Modular Avatar 等工具時會一起裝好）。", new[] {
                "This component requires NDMF to preview and apply on upload (installed automatically with Modular Avatar or similar tools).",
                "このコンポーネントのプレビューとアップロード時の適用には NDMF が必要です（Modular Avatar などのツールと一緒にインストールされます）。",
                "이 컴포넌트는 미리보기 및 업로드 시 적용을 위해 NDMF가 필요합니다 (Modular Avatar 등 도구와 함께 설치됩니다)." } },
            { "找不到眼白 AO 防止的 Shader，請重新匯入套件。", new[] { "The Eye AO Guard shader is missing. Re-import the package.", "白目のAO対策のシェーダーが見つかりません。パッケージを再インポートしてください。", "흰자위 AO 방지 셰이더를 찾을 수 없습니다. 패키지를 다시 가져오세요." } },
            { "請先在 Hierarchy 選擇角色。", new[] { "Select an avatar in the Hierarchy first.", "先に Hierarchy でアバターを選択してください。", "먼저 Hierarchy에서 아바타를 선택하세요." } },
            { "臉部 Renderer", new[] { "Face Renderer", "顔の Renderer", "얼굴 Renderer" } },
            { "自動尋找臉部", new[] { "Find the face", "顔を自動検出", "얼굴 자동 찾기" } },
            { "請指定臉部的 Skinned Mesh Renderer。", new[] { "Set the Skinned Mesh Renderer of the face.", "顔の Skinned Mesh Renderer を指定してください。", "얼굴의 Skinned Mesh Renderer를 지정하세요." } },
            { "眼洞的找法", new[] { "Eye opening", "目の穴の検出", "눈 구멍 찾기" } },
            { "自動", new[] { "Auto", "自動", "자동" } },
            { "眨眼區域", new[] { "Blink region", "まばたき範囲", "깜빡임 영역" } },
            { "手動", new[] { "Manual", "手動", "수동" } },
            { "眨眼 Shape Key", new[] { "Blink shape key", "まばたきシェイプキー", "깜빡임 셰이프 키" } },
            { "往內退 (m)", new[] { "Inset (m)", "内側に下げる (m)", "안쪽으로 (m)" } },
            { "整片蓋子往眼睛內側退的距離，保留眼瞼邊緣的深度（睫毛與眼瞼的接觸陰影）。", new[] {
                "How far the whole lid moves into the eye, keeping the depth at the eyelid edge (contact shading of lashes and eyelids).",
                "ふた全体を目の内側へ下げる距離。まぶたの縁の深度（まつ毛とまぶたの接触影）を残します。",
                "덮개 전체를 눈 안쪽으로 넣는 거리. 눈꺼풀 가장자리의 깊이(속눈썹과 눈꺼풀의 접촉 그림자)를 유지합니다." } },
            { "中央隆起 (m)", new[] { "Dome height (m)", "中央の盛り上がり (m)", "중앙 돌출 (m)" } },
            { "蓋子中央往外隆起的高度，讓蓋子接上臉的弧度，眼睛邊緣的 AO 殘留會更少。建議 3–6 mm；0 = 平的蓋子。", new[] {
                "How far the middle of the lid bulges outward so it continues the curve of the face; less AO is left along the eye rim. 3–6 mm recommended; 0 = a flat lid.",
                "フタの中央を外側に盛り上げる高さ。顔の丸みにつながり、目のフチに残る AO が減ります。3〜6 mm 推奨、0 = 平らなフタ。",
                "뚜껑 가운데를 바깥으로 솟게 하는 높이로, 얼굴의 곡면에 이어져 눈 가장자리에 남는 AO가 줄어듭니다. 3–6 mm 권장, 0 = 평평한 뚜껑." } },
            { "輸出方式", new[] { "Output", "出力方法", "출력 방식" } },
            { "獨立 Renderer：不投影，用 Modular Avatar 同步 Shape Key（建議）。子網格：加在臉部網格上，任何臉部動畫都會同步，但會跟臉一起投影。", new[] {
                "Separate renderer: casts no shadow, shape keys synced by Modular Avatar (recommended). Sub mesh: added to the face mesh, follows any face animation but casts shadows with the face.",
                "独立 Renderer：影を落とさず、Modular Avatar でシェイプキーを同期（推奨）。サブメッシュ：顔メッシュに追加。顔のどのアニメーションにも追従しますが、顔と一緒に影を落とします。",
                "독립 Renderer: 그림자를 드리우지 않고 Modular Avatar로 셰이프 키를 동기화 (권장). 서브메시: 얼굴 메시에 추가되어 모든 얼굴 애니메이션을 따르지만 얼굴과 함께 그림자를 드리웁니다." } },
            { "獨立 Renderer（建議）", new[] { "Own renderer (recommended)", "独立 Renderer（推奨）", "독립 Renderer (권장)" } },
            { "臉部子網格", new[] { "Face sub mesh", "顔のサブメッシュ", "얼굴 서브메시" } },
            { "加入選單開關", new[] { "Add menu toggle", "メニューにトグルを追加", "메뉴 토글 추가" } },
            { "預設開啟", new[] { "On by default", "初期状態でオン", "기본값 켜짐" } },
            { "頂點合併距離 (m)", new[] { "Weld distance (m)", "頂点の結合距離 (m)", "정점 병합 거리 (m)" } },
            { "會在 {0} 個眼洞加上蓋子（Scene 中以綠色顯示）。", new[] { "A lid is added to {0} eye opening(s) (green in the Scene).", "{0} 個の目の穴にふたを付けます（Scene に緑で表示）。", "눈 구멍 {0}개에 덮개를 추가합니다 (Scene에 초록색으로 표시)." } },
            { "找不到指定的眨眼 Shape Key。", new[] { "The blink shape key was not found.", "指定したまばたきシェイプキーが見つかりません。", "지정한 깜빡임 셰이프 키를 찾을 수 없습니다." } },
            { "眨眼 Shape Key 幾乎沒有移動任何頂點。", new[] { "The blink shape key moves almost no vertices.", "まばたきシェイプキーがほとんど頂点を動かしていません。", "깜빡임 셰이프 키가 정점을 거의 움직이지 않습니다." } },
            { "眼洞的形狀無法三角化。", new[] { "The eye opening could not be triangulated.", "目の穴の形を三角形分割できません。", "눈 구멍 모양을 삼각형으로 나눌 수 없습니다." } },
            { "沒有 Modular Avatar，無法同步表情，改用臉部子網格輸出。", new[] {
                "Modular Avatar is not installed, so expressions cannot be synced; the face sub mesh output is used instead.",
                "Modular Avatar がないため表情を同期できません。顔のサブメッシュとして出力します。",
                "Modular Avatar가 없어 표정을 동기화할 수 없으므로 얼굴 서브메시로 출력합니다." } },
            { "眼白和皮膚是不同材質、以重疊頂點相接，已用材質的分界找到眼洞。", new[] { "The eye whites are a different material joined to the skin by overlapping vertices; the openings were found at the material border.", "白目と肌は別マテリアルで、重なった頂点でつながっています。マテリアルの境目で目の穴を見つけました。", "흰자와 피부는 다른 머티리얼이며 겹친 정점으로 이어져 있습니다. 머티리얼 경계에서 눈 구멍을 찾았습니다." } },
            { "眼白和皮膚以重疊頂點相接，已用 UV 島的分界找到眼洞。", new[] { "The eye whites are joined to the skin by overlapping vertices; the openings were found at the UV island border.", "白目と肌は重なった頂点でつながっています。UV アイランドの境目で目の穴を見つけました。", "흰자와 피부는 겹친 정점으로 이어져 있습니다. UV 섬 경계에서 눈 구멍을 찾았습니다." } },
            { "只找到一隻眼睛的開口。請改用「手動」，在 UV 選取視窗中選取兩隻眼睛。", new[] { "Only one eye's opening was found. Use Manual and pick both eyes in the UV selection window.", "片目の穴しか見つかりませんでした。「手動」にして、UV 選択ウィンドウで両目を選んでください。", "한쪽 눈의 구멍만 찾았습니다. '수동'으로 바꾸고 UV 선택 창에서 양쪽 눈을 선택하세요." } },
            { "臉部網格已變更，請重新選取範圍。", new[] { "The face mesh has changed. Select the area again.", "顔メッシュが変更されました。範囲を選び直してください。", "얼굴 메시가 변경되었습니다. 범위를 다시 선택하세요." } },
            { "開啟 UV 選取視窗", new[] { "Open UV selection window", "UV 選択ウィンドウを開く", "UV 선택 창 열기" } },
            { "眼洞的 UV 選取", new[] { "Eye opening UV selection", "目の穴の UV 選択", "눈 구멍 UV 선택" } },
            { "材質", new[] { "Material", "マテリアル", "머티리얼" } },
            { "清除", new[] { "Clear", "クリア", "지우기" } },
            { "重設檢視", new[] { "Reset view", "表示をリセット", "보기 초기화" } },
            { "網格線", new[] { "Wire", "ワイヤー", "와이어" } },
            { "臉部有額外材質欄位，為保留原本的額外 Pass，此處不顯示合併預覽。", new[] { "The face has extra material passes. The combined preview is skipped to preserve them.", "顔に追加のマテリアルパスがあるため、そのパスを保つように結合プレビューを省略します。", "얼굴에 추가 머티리얼 패스가 있으므로 기존 패스를 유지하기 위해 결합 미리보기를 건너뜁니다." } },
            { "停止 Scene 預覽", new[] { "Stop Scene preview", "Scene プレビューを止める", "Scene 미리보기 중지" } },
            { "在 Scene 中預覽蓋子", new[] { "Preview the lid in the Scene", "Scene でフタをプレビュー", "Scene에서 뚜껑 미리보기" } },
            { "臉部有額外的材質欄位，又沒有 Modular Avatar，無法加入蓋子。", new[] { "The face has extra material slots and Modular Avatar is not installed, so the lid cannot be added.", "顔に追加のマテリアル枠があり、Modular Avatar も無いため、蓋を追加できません。", "얼굴에 추가 머티리얼 슬롯이 있고 Modular Avatar도 없어서 뚜껑을 추가할 수 없습니다." } },
            { "{0} 已經有另一個 Eye AO Guard，這個不會套用。", new[] { "{0} already has another Eye AO Guard; this one is not applied.", "{0} には既に別の Eye AO Guard があるため、これは適用されません。", "{0}에는 이미 다른 Eye AO Guard가 있어 이것은 적용되지 않습니다." } },
            { "選擇其他物件時預覽會自動關閉。", new[] { "The preview turns off when another object is selected.", "他のオブジェクトを選択するとプレビューは自動でオフになります。", "다른 오브젝트를 선택하면 미리보기가 자동으로 꺼집니다." } },
            { "預覽預設關閉（計算較重）。上傳時一定會套用。", new[] { "The preview is off by default (it is heavy to compute). The lid is always applied at upload.", "プレビューは初期状態でオフです（計算が重いため）。アップロード時は必ず適用されます。", "미리보기는 기본적으로 꺼져 있습니다 (계산이 무겁기 때문). 업로드 시에는 항상 적용됩니다." } },
            { "還沒有選取眼洞。請按「開啟 UV 選取視窗」，點選皮膚 UV 上的眼洞。", new[] { "No eye opening is picked yet. Press 'Open UV selection window' and click the eye openings on the skin's UV.", "まだ目の穴が選択されていません。「UV 選択ウィンドウを開く」を押して、肌の UV 上の目の穴をクリックしてください。", "아직 눈 구멍을 선택하지 않았습니다. 'UV 선택 창 열기'를 누르고 피부 UV의 눈 구멍을 클릭하세요." } },
            { "自動找不到眼洞的開口。請把「眼洞的找法」改成「手動」，在 UV 選取視窗中點選皮膚 UV 上的眼洞。", new[] { "No eye opening was found automatically. Set 'Eye opening' to Manual and click the eye openings on the skin's UV in the UV selection window.", "目の穴を自動で見つけられませんでした。「目の穴の検出」を「手動」にして、UV 選択ウィンドウで肌の UV 上の目の穴をクリックしてください。", "눈 구멍을 자동으로 찾지 못했습니다. '눈 구멍 찾기'를 '수동'으로 바꾸고 UV 선택 창에서 피부 UV의 눈 구멍을 클릭하세요." } },
            { "在 UV 選取視窗中點選皮膚 UV 上的眼洞，洞的外框就是蓋子的形狀。", new[] { "Click the eye openings on the skin's UV in the UV selection window; the outline of each hole becomes the lid.", "UV 選択ウィンドウで肌の UV 上の目の穴をクリックします。穴の外枠がフタの形になります。", "UV 선택 창에서 피부 UV의 눈 구멍을 클릭합니다. 구멍의 외곽선이 뚜껑의 모양이 됩니다." } },
            { "已選 {0} 個眼洞", new[] { "{0} openings picked", "{0} 個の目の穴を選択中", "눈 구멍 {0}개 선택됨" } },
            { "自動：臉部網格在眼睛骨骼附近的開口。眨眼區域：眨眼 Shape Key 會移動的範圍。手動：在 UV 選取視窗中點選眼洞。", new[] { "Auto: openings of the face mesh near the eye bones. Blink region: what the blink shape key moves. Manual: click the eye openings in the UV selection window.", "自動：目のボーン付近にある顔メッシュの穴。まばたき範囲：まばたきシェイプキーが動かす範囲。手動：UV 選択ウィンドウで目の穴をクリック。", "자동: 눈 본 근처에 있는 얼굴 메시의 구멍. 깜빡임 영역: 깜빡임 셰이프 키가 움직이는 범위. 수동: UV 선택 창에서 눈 구멍을 클릭." } },
            { "點一下皮膚 UV 上的眼洞（白框）就會選取（橘色 = 已選）。左右眼共用 UV 時一次會選到兩隻。洞的外框就是蓋子的形狀，Scene 中以綠色顯示。滾輪縮放、中鍵拖曳移動。", new[] { "Click an eye opening (white outline) on the skin's UV to pick it (orange = picked). When both eyes share the UV, one click picks both. The outline of the hole becomes the lid, shown in green in the Scene. Scroll to zoom, middle-drag to pan.", "肌の UV 上の目の穴（白枠）をクリックすると選択されます（オレンジ = 選択中）。左右の目が UV を共有している場合は一度に両方選ばれます。穴の外枠がフタの形になり、Scene に緑で表示されます。ホイールで拡大、中ボタンドラッグで移動。", "피부 UV의 눈 구멍(흰 테두리)을 클릭하면 선택됩니다 (주황색 = 선택됨). 양쪽 눈이 UV를 공유하면 한 번에 둘 다 선택됩니다. 구멍의 외곽선이 뚜껑 모양이 되며 Scene에 초록색으로 표시됩니다. 휠로 확대, 가운데 버튼 드래그로 이동." } },
            { "已選 {0} 個眼洞（這個材質有 {1} 個洞）", new[] { "{0} openings picked ({1} holes in this material)", "{0} 個の目の穴を選択中（このマテリアルの穴：{1} 個）", "눈 구멍 {0}개 선택됨 (이 머티리얼의 구멍 {1}개)" } },
            { "這個材質的 UV 上沒有洞。請切換到皮膚的材質。", new[] { "This material's UV has no holes. Switch to the skin's material.", "このマテリアルの UV には穴がありません。肌のマテリアルに切り替えてください。", "이 머티리얼의 UV에는 구멍이 없습니다. 피부 머티리얼로 전환하세요." } },
        };
    }
}
