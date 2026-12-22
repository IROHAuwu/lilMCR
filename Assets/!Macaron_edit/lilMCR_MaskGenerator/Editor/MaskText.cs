using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace LilMCR.MaskGenerator
{
    internal static class MaskText
    {
        // Optional bridge: no reference to the Macaron assembly, no circular dependency.
        static readonly Type LanguageType = Type.GetType("liltoon_MCR.ML, liltoon_MCR.Editor");
        static readonly PropertyInfo CurrentProperty = LanguageType == null ? null : LanguageType.GetProperty("Current");
        static readonly MethodInfo PopupMethod = LanguageType == null ? null : LanguageType.GetMethod("LanguagePopup");
        internal static int Current
        {
            get
            {
                if(CurrentProperty != null) return Convert.ToInt32(CurrentProperty.GetValue(null));
                int value = EditorPrefs.GetInt("Macaron.Language", 0);
                return value >= 1 && value <= 4 ? value : 2;
            }
        }
        public static string T(string key)
        {
            if(key == null) return null;
            int lang = Current;
            string[] row;
            if(lang == 1 || !Table.TryGetValue(key, out row)) return key;
            if(lang == 4 && row.Length > 2) return row[2];     // Korean
            return row[lang == 3 ? 1 : 0];
        }
        public static void LanguagePopup()
        {
            if(PopupMethod != null) { PopupMethod.Invoke(null, null); return; }
            int old = EditorPrefs.GetInt("Macaron.Language", 0);
            int next = EditorGUILayout.Popup("Language", Mathf.Clamp(old, 0, 4),
                new[] { "Auto (English)", "繁體中文", "English", "日本語", "한국어" });
            if(next != old) { EditorPrefs.SetInt("Macaron.Language", next); InternalEditorUtility.RepaintAllViews(); }
        }
        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            { "使用已儲存的遮罩", new[] { "Use a saved mask", "保存済みのマスクを使う", "저장한 마스크 사용" } },
            { "遮罩圖片", new[] { "Mask image", "マスク画像", "마스크 이미지" } },
            { "拖入以前生成的遮罩 PNG（黑色 = 選中的區域）。同一個角色、UV 相同時可以直接重複使用。", new[] { "Drop in a mask PNG generated earlier (black = selected area). It can be reused as is for the same avatar with the same UVs.", "以前に生成したマスク PNG をドラッグしてください（黒 = 選択した範囲）。同じアバターで UV が同じなら、そのまま再利用できます。", "예전에 생성한 마스크 PNG를 끌어 넣으세요(검은색 = 선택한 영역). 같은 아바타에서 UV가 같으면 그대로 다시 쓸 수 있습니다." } },
            { "直接套用", new[] { "Apply as is", "そのまま適用", "그대로 적용" } },
            { "不重新生成，把這張遮罩套用到目前材質的「套用目標」。", new[] { "Applies this mask to the current material's \"Apply to\" target without generating a new one.", "生成し直さずに、このマスクを現在のマテリアルの「適用先」に適用します。", "새로 생성하지 않고 이 마스크를 현재 머티리얼의 \"적용 대상\"에 적용합니다." } },
            { "讀入為選取範圍", new[] { "Load as selection", "選択範囲として読み込む", "선택 범위로 불러오기" } },
            { "把遮罩的黑色部分讀回成橘色選取，可以再修改後重新生成。", new[] { "Turns the black part of the mask back into the orange selection, so you can adjust it and generate again.", "マスクの黒い部分をオレンジの選択に戻します。調整してから生成し直せます。", "마스크의 검은 부분을 주황색 선택으로 되돌립니다. 수정한 뒤 다시 생성할 수 있습니다." } },
            { "無法套用", new[] { "Cannot apply", "適用できません", "적용할 수 없음" } },
            { "這張是目前材質的主貼圖，不是遮罩。", new[] { "This is the current material's main texture, not a mask.", "これは現在のマテリアルのメインテクスチャで、マスクではありません。", "이것은 현재 머티리얼의 메인 텍스처이며 마스크가 아닙니다." } },
            { "不產生陰影遮罩", new[] { "No-shadow casting mask", "影を生成しないマスク", "그림자 생성 제외 마스크" } },
            { "選中的 UV 面 → 黑色 → 不產生陰影", new[] { "Selected UV faces → black → no shadow casting", "選択した UV 面 → 黒 → 影を生成しない", "선택한 UV 면 → 검은색 → 그림자를 드리우지 않음" } },
            { "UV 遮罩生成器", new[] { "UV Mask Generator", "UV マスク生成", "UV 마스크 생성기" } },
            { "選中的 UV 面 → 黑色遮罩 → 不受效果影響", new[] { "Selected UV faces → black mask → effects excluded", "選択した UV 面 → 黒いマスク → 効果の対象外", "선택한 UV 면 → 검은 마스크 → 효과 대상에서 제외" } },
            { "模型 Renderer", new[] { "Model Renderer", "モデルの Renderer", "모델 Renderer" } },
            { "使用目前選取物件", new[] { "Use selected object", "選択中のオブジェクトを使用", "현재 선택한 오브젝트 사용" } },
            { "重新讀取 UV", new[] { "Reload UVs", "UV を再読み込み", "UV 다시 읽기" } },
            { "重設視野", new[] { "Reset view", "表示をリセット", "보기 초기화" } },
            { "無材質", new[] { "No material", "マテリアルなし", "머티리얼 없음" } },
            { "材質槽 / Submesh", new[] { "Material slot / Submesh", "マテリアルスロット / サブメッシュ", "머티리얼 슬롯 / 서브메시" } },
            { "三角面", new[] { "Triangles", "三角面", "삼각면" } },
            { "UV 島", new[] { "UV islands", "UV アイランド", "UV 아일랜드" } },
            { "網格", new[] { "Wireframe", "ワイヤー", "와이어프레임" } },
            { "全選", new[] { "Select all", "すべて選択", "모두 선택" } },
            { "清除", new[] { "Clear", "クリア", "지우기" } },
            { "反選", new[] { "Invert", "選択を反転", "선택 반전" } },
            { "復原", new[] { "Undo selection", "選択を元に戻す", "선택 되돌리기" } },
            { "左鍵拖曳以圓形筆刷選取；Shift＋左鍵取消；[ / ] 調整筆刷大小；中鍵移動；滾輪縮放。重疊 UV 共用遮罩。", new[] { "Left-drag to select with the round brush; Shift+left to deselect; [ / ] to resize the brush; middle-drag to pan; wheel to zoom. Overlapping UVs share the mask.", "左ドラッグで円形ブラシ選択、Shift＋左で解除、[ / ] でブラシサイズ変更、中ドラッグで移動、ホイールで拡大縮小。重複する UV はマスクを共有します。", "왼쪽 드래그로 원형 브러시 선택, Shift+왼쪽으로 해제, [ / ]로 브러시 크기 조절, 가운데 드래그로 이동, 휠로 확대/축소. 겹치는 UV는 마스크를 공유합니다." } },
            { "筆刷大小", new[] { "Brush size", "ブラシサイズ", "브러시 크기" } },
            { "已選 {0} / {1} 個三角面（橘色）", new[] { "Selected {0} / {1} triangles (orange)", "選択中：{0} / {1} 三角面（オレンジ）", "삼각면 {0} / {1}개 선택됨 (주황색)" } },
            { "輸出大小", new[] { "Output resolution", "出力解像度", "출력 크기" } },
            { "黑色區域擴張（像素）", new[] { "Black region padding (pixels)", "黒い領域の拡張（ピクセル）", "검은 영역 확장 (픽셀)" } },
            { "套用目標", new[] { "Apply to", "適用先", "적용 대상" } },
            { "全域遮罩（含 PCSS）", new[] { "Global mask (including PCSS)", "全体マスク（PCSS を含む）", "전체 마스크 (PCSS 포함)" } },
            { "AO 遮罩", new[] { "AO mask", "AO マスク", "AO 마스크" } },
            { "Contact Shadow 遮罩", new[] { "Contact shadow mask", "コンタクトシャドウマスク", "접촉 그림자 마스크" } },
            { "生成 PNG 並自動套用…", new[] { "Generate PNG and apply…", "PNG を生成して適用…", "PNG 생성 후 자동 적용…" } },
            { "生成成功後會自動套用至目前材質的指定遮罩，強度設為 1；AO 遮罩反轉設為關閉。共用此材質的物件都會受影響，材質修改可用 Unity Undo 復原。", new[] { "After generation, the mask is applied to the current material with strength 1 and AO mask inversion off. All objects sharing the material are affected. Material changes support Unity Undo.", "生成後、現在のマテリアルに強度 1 で適用し、AO マスクの反転をオフにします。同じマテリアルを共有するすべてのオブジェクトに影響します。マテリアルの変更は Unity Undo で戻せます。", "생성에 성공하면 현재 머티리얼의 지정한 마스크에 자동으로 적용하고 강도를 1로, AO 마스크 반전을 끔으로 설정합니다. 이 머티리얼을 공유하는 모든 오브젝트에 영향을 주며, 머티리얼 변경은 Unity Undo로 되돌릴 수 있습니다." } },
            { "目前材質不支援此遮罩目標，請選擇 lilMCR 或 lilMCR PCSS 材質。", new[] { "This material does not support the mask target. Select a lilMCR or lilMCR PCSS material.", "このマテリアルは選択したマスクに対応していません。lilMCR または lilMCR PCSS マテリアルを選択してください。", "현재 머티리얼은 이 마스크 대상을 지원하지 않습니다. lilMCR 또는 lilMCR PCSS 머티리얼을 선택하세요." } },
            { "找不到 Mesh；請選擇 SkinnedMeshRenderer 或 MeshRenderer。", new[] { "No mesh found. Select a SkinnedMeshRenderer or MeshRenderer.", "メッシュがありません。SkinnedMeshRenderer または MeshRenderer を選択してください。", "Mesh를 찾을 수 없습니다. SkinnedMeshRenderer 또는 MeshRenderer를 선택하세요." } },
            { "材質槽沒有對應的 Submesh。", new[] { "The material slot has no matching submesh.", "マテリアルスロットに対応するサブメッシュがありません。", "머티리얼 슬롯에 대응하는 서브메시가 없습니다." } },
            { "此槽沒有材質。", new[] { "This slot has no material.", "このスロットにマテリアルがありません。", "이 슬롯에는 머티리얼이 없습니다." } },
            { "只支援三角形拓撲。", new[] { "Only triangle topology is supported.", "三角形のトポロジーのみ対応しています。", "삼각형 토폴로지만 지원합니다." } },
            { "沒有有效的 UV0 或三角面。", new[] { "No valid UV0 or triangles.", "有効な UV0 または三角面がありません。", "유효한 UV0 또는 삼각면이 없습니다." } },
            { "UV 含有無效數值（NaN 或無限大），無法使用。請檢查模型的 UV0。", new[] { "The UVs contain invalid values (NaN or infinity) and cannot be used. Check UV0 of the model.", "UV に無効な値（NaN または無限大）が含まれているため使用できません。モデルの UV0 を確認してください。", "UV에 잘못된 값(NaN 또는 무한대)이 있어 사용할 수 없습니다. 모델의 UV0을 확인하세요." } },
            { "這個材質有超出 0–1 的 UV 格（例如 UDIM Discard），已依貼圖的 Repeat 模式環繞對應到 0–1 貼圖上。對應後重疊的部位會共用同一塊遮罩。", new[] { "This material has UV tiles outside 0–1 (for example UDIM Discard). They are wrapped onto the 0–1 texture, the way a Repeat texture is read. Parts that overlap after wrapping share the same mask area.", "このマテリアルには 0～1 の範囲外の UV タイル（UDIM Discard など）があります。テクスチャの Repeat と同じように 0～1 のテクスチャへ折り返して対応させています。折り返し後に重なる部分は同じマスク領域を共有します。", "이 머티리얼에는 0–1을 벗어난 UV 타일(예: UDIM Discard)이 있습니다. 텍스처의 Repeat 방식대로 0–1 텍스처 위로 반복해 대응시켰습니다. 대응 후 겹치는 부분은 같은 마스크 영역을 공유합니다." } },
            { "使用 UV0 與 MainTex Tiling/Offset。UV 動畫、旋轉、Parallax 或其他動態 UV 變形不在本工具預覽範圍內。", new[] { "Uses UV0 and MainTex tiling/offset. UV animation, rotation, parallax and other dynamic UV deformation are not previewed.", "UV0 と MainTex のタイリング／オフセットを使用します。UV アニメーション、回転、視差、その他の動的 UV 変形はプレビュー対象外です。", "UV0과 MainTex Tiling/Offset을 사용합니다. UV 애니메이션, 회전, Parallax 등 동적인 UV 변형은 미리보기에 반영되지 않습니다." } },
            { "生成並套用遮罩", new[] { "Generate and apply mask", "マスクを生成して適用", "마스크 생성 및 적용" } },
            { "選中的區域會輸出為黑色，並自動套用至目前選擇的遮罩目標。", new[] { "Selected areas are exported in black and applied to the selected mask target.", "選択した領域を黒で出力し、選択したマスク先に自動適用します。", "선택한 영역은 검은색으로 출력되며, 현재 선택한 마스크 대상에 자동으로 적용됩니다." } },
            { "無法覆蓋", new[] { "Cannot overwrite", "上書きできません", "덮어쓸 수 없음" } },
            { "請勿覆蓋目前作為背景的主貼圖。", new[] { "Do not overwrite the main texture used as the background.", "背景として使用中のメインテクスチャは上書きできません。", "배경으로 쓰고 있는 메인 텍스처는 덮어쓰지 마세요." } },
            { "確定", new[] { "OK", "OK", "확인" } },
            { "輸出遮罩", new[] { "Export mask", "マスクを出力", "마스크 출력" } },
            { "填入 UV 三角面與擴張邊界…", new[] { "Rasterizing UV faces and padding…", "UV 面の描画と境界の拡張中…", "UV 삼각면 채우기 및 경계 확장 중…" } },
            { "遮罩匯入失敗，材質未套用。", new[] { "Mask import failed; the material was not updated.", "マスクのインポートに失敗しました。マテリアルには適用していません。", "마스크 임포트에 실패해 머티리얼에 적용하지 않았습니다." } },
            { "輸出失敗", new[] { "Export failed", "出力に失敗しました", "출력 실패" } },
            { "埋入遮罩", new[] { "Uzumore mask", "埋もれマスク", "파묻힘 마스크" } },
            { "PCSS 遮罩", new[] { "PCSS mask", "PCSS マスク", "PCSS 마스크" } },
            { "選中的 UV 面 → 黑色 → 沒有 PCSS 影子", new[] { "Selected UV faces → black → no PCSS shadow", "選択した UV 面 → 黒 → PCSS の影なし", "선택한 UV 면 → 검은색 → PCSS 그림자 없음" } },
            { "白色 = 有 PCSS 影子／黑色 = 沒有 PCSS 影子（只影響 PCSS，不影響 AO 與 Contact Shadow）。選中的面輸出為黑色，其餘為白色。", new[] { "White = PCSS shadow / black = no PCSS shadow (PCSS only; AO and Contact Shadow are not affected). Selected faces are written black, the rest white.", "白 = PCSS の影あり／黒 = PCSS の影なし（PCSS のみ。AO と Contact Shadow には影響しません）。選択した面が黒、それ以外が白で出力されます。", "흰색 = PCSS 그림자 있음 / 검은색 = PCSS 그림자 없음 (PCSS만 해당, AO와 Contact Shadow에는 영향 없음). 선택한 면은 검은색, 나머지는 흰색으로 출력됩니다." } },
            { "PCSS 遮罩只適用於 lilMCR PCSS 材質（Macaron/PCSS）。請先用 lilMCR PCSS Setup 轉換材質。", new[] { "The PCSS mask is only for lilMCR PCSS materials (Macaron/PCSS). Convert the materials with lilMCR PCSS Setup first.", "PCSS マスクは lilMCR PCSS マテリアル（Macaron/PCSS）専用です。先に lilMCR PCSS Setup でマテリアルを変換してください。", "PCSS 마스크는 lilMCR PCSS 머티리얼(Macaron/PCSS) 전용입니다. 먼저 lilMCR PCSS Setup으로 머티리얼을 변환하세요." } },
            { "選中的 UV 面 → 黑色 → 排除埋入（不推回）", new[] { "Selected UV faces → black → excluded from Uzumore (not pushed back)", "選択した UV 面 → 黒 → 埋もれの対象外（押し戻さない）", "선택한 UV 면 → 검은색 → 파묻힘 제외 (밀어내지 않음)" } },
            { "白色 = 有埋入效果（鏡頭穿入時推回）／黑色 = 排除（不推回，例如脖子、背後）。選中的面輸出為黑色，其餘為白色。", new[] { "White = Uzumore on (pushed back when a camera goes inside) / Black = excluded (not pushed back, e.g. neck, back). Selected faces are exported black, the rest white.", "白 = 埋もれ効果あり（カメラがめり込んだとき押し戻す）／黒 = 対象外（押し戻さない。例：首、背中）。選択した面は黒、それ以外は白で出力します。", "흰색 = 파묻힘 적용 (카메라가 들어오면 밀어냄) / 검은색 = 제외 (밀어내지 않음, 예: 목, 등). 선택한 면은 검은색, 나머지는 흰색으로 출력합니다." } },
            { "白色 = 正常產生陰影／黑色 = 不產生陰影。選中的面輸出為黑色，其餘為白色。", new[] { "White = casts shadows / Black = no shadow casting. Selected faces are exported black, the rest white.", "白 = 通常どおり影を生成／黒 = 影を生成しない。選択した面は黒、それ以外は白で出力します。", "흰색 = 그림자를 드리움 / 검은색 = 그림자를 드리우지 않음. 선택한 면은 검은색, 나머지는 흰색으로 출력합니다." } },
            { "白色 = 有效果／黑色 = 排除效果。選中的面輸出為黑色，其餘為白色。", new[] { "White = effect on / Black = effect excluded. Selected faces are exported black, the rest white.", "白 = 効果あり／黒 = 効果の対象外。選択した面は黒、それ以外は白で出力します。", "흰색 = 효과 적용 / 검은색 = 효과 제외. 선택한 면은 검은색, 나머지는 흰색으로 출력합니다." } },
            { "部位細節遮罩", new[] { "Part Detail mask", "部位ディテールマスク", "부위 디테일 마스크" } },
            { "選中的 UV 面 → 黑色 → 排除部位細節", new[] { "Selected UV faces → black → excluded from Part Detail", "選択した UV 面 → 黒 → 部位ディテールの対象外", "선택한 UV 면 → 검은색 → 부위 디테일 제외" } },
            { "白色 = 有部位細節效果／黑色 = 排除（不套用細紋與高光）。選中的面輸出為黑色，其餘為白色。", new[] { "White = Part Detail on / Black = excluded (no detail or highlight). Selected faces are exported black, the rest white.", "白 = 部位ディテール効果あり／黒 = 対象外（凹凸とハイライトを適用しない）。選択した面は黒、それ以外は白で出力します。", "흰색 = 부위 디테일 적용 / 검은색 = 제외 (요철과 하이라이트 미적용). 선택한 면은 검은색, 나머지는 흰색으로 출력됩니다." } },
            { "PCSS 不產生陰影遮罩", new[] { "PCSS no-shadow casting mask", "PCSS 影を生成しないマスク", "PCSS 그림자 생성 제외 마스크" } },
            { "選中的 UV 面 → 黑色 → 不產生 PCSS 影子", new[] { "Selected UV faces → black → no PCSS shadow cast", "選択した UV 面 → 黒 → PCSS の影を生成しない", "선택한 UV 면 → 검은색 → PCSS 그림자를 드리우지 않음" } },
            { "白色 = 正常產生 PCSS 影子／黑色 = 不產生 PCSS 影子（只影響 PCSS 專用光源，不影響 AO、Contact Shadow 與其他光源）。選中的面輸出為黑色，其餘為白色。", new[] { "White = casts PCSS shadow / Black = no PCSS shadow cast (dedicated PCSS light only; AO, Contact Shadow and other lights are not affected). Selected faces are exported black, the rest white.", "白 = 通常どおり PCSS の影を生成／黒 = PCSS の影を生成しない（PCSS 専用ライトのみ。AO・Contact Shadow・その他のライトには影響しません）。選択した面は黒、それ以外は白で出力します。", "흰색 = PCSS 그림자를 드리움 / 검은색 = PCSS 그림자를 드리우지 않음 (PCSS 전용 라이트만 해당, AO·Contact Shadow 및 다른 라이트에는 영향 없음). 선택한 면은 검은색, 나머지는 흰색으로 출력됩니다." } },
            { "此半透明／折射材質同時開啟「部位細節」與一般遮罩可能超過 GPU 的 64 貼圖限制。請關閉其中一項或改用不透明材質。", new[] { "Enabling Part Detail together with general masks on this transparent / refraction material may exceed the GPU's 64-texture limit. Turn off one of them or use an opaque material.", "この半透明／屈折マテリアルで「部位ディテール」と一般マスクを同時に有効にすると、GPU の 64 テクスチャ上限を超える場合があります。どちらか一方をオフにするか、不透明マテリアルを使用してください。", "이 반투명/굴절 머티리얼에서 '부위 디테일'과 일반 마스크를 함께 켜면 GPU의 64 텍스처 제한을 초과할 수 있습니다. 둘 중 하나를 끄거나 불투명 머티리얼을 사용하세요." } },
            { "肌膚按壓遮罩", new[] { "Skin Press mask", "肌のへこみマスク", "피부 눌림 마스크" } },
            { "選中的 UV 面 → 黑色 → 排除肌膚按壓凹陷", new[] { "Selected UV faces → black → excluded from Skin Press", "選択した UV 面 → 黒 → 肌のへこみの対象外", "선택한 UV 면 → 검은색 → 피부 눌림 제외" } },
            { "白色 = 可凹陷／黑色 = 排除（不產生肌膚按壓凹陷）。選中的面輸出為黑色，其餘為白色。", new[] { "White = indents / Black = excluded (no Skin Press). Selected faces are exported black, the rest white.", "白 = 凹みあり／黒 = 対象外（肌のへこみなし）。選択した面が黒、それ以外が白で出力します。", "흰색 = 눌림 적용 / 검은색 = 제외 (피부 눌림 미적용). 선택한 면은 검은색, 나머지는 흰색으로 출력됩니다." } },
            { "此半透明／折射材質同時開啟「部位細節」、肌膚按壓凹陷與專用遮罩可能超過 GPU 的 64 貼圖限制。建議將凹陷遮罩改用「共用整體遮罩 G 通道」（並清除專用遮罩），或改用不透明／Cutout 材質。", new[] { "Enabling Part Detail, Skin Press, and a dedicated indent mask on this transparent / refraction material may exceed the GPU's 64-texture limit. Switch Indent Mask Source to Shared Global Mask (G) and clear the dedicated mask, or use an opaque / Cutout material.", "この半透明／屈折マテリアルで「部位ディテール」、肌のへこみ、専用マスクを同時に有効にすると、GPU の 64 テクスチャ上限を超える場合があります。凹みマスクのソースを「全体マスク G チャンネル」に変更（専用マスクを解除）するか、不透明／Cutout マテリアルを使用してください。", "이 반투명/굴절 머티리얼에서 '부위 디테일', 피부 눌림, 전용 마스크를 함께 켜면 GPU의 64 텍스처 제한을 초과할 수 있습니다. 함몰 마스크 소스를 '전체 마스크 G 채널'로 바꾸거나(전용 마스크 해제) 불투명/Cutout 머티리얼을 사용하세요." } },
            { "水滴遮罩", new[] { "Droplet mask", "水滴マスク", "물방울 마스크" } },
            { "選中的 UV 面 → 黑色 → 沒有水滴", new[] { "Selected UV faces → black → no droplets", "選択した UV 面 → 黒 → 水滴なし", "선택한 UV 면 → 검은색 → 물방울 없음" } },
            { "白色 = 有水滴／黑色 = 沒有水滴。選中的面輸出為黑色，其餘為白色。", new[] { "White = droplets / Black = no droplets. Selected faces are exported black, the rest white.", "白 = 水滴あり／黒 = 水滴なし。選択した面は黒、それ以外は白で出力します。", "흰색 = 물방울 있음 / 검은색 = 물방울 없음. 선택한 면은 검은색, 나머지는 흰색으로 출력됩니다." } },
            { "透光遮罩", new[] { "Transmission mask", "透過光マスク", "투과광 마스크" } },
            { "選中的 UV 面 → 黑色 → 不透光", new[] { "Selected UV faces → black → no transmission", "選択した UV 面 → 黒 → 光を通さない", "선택한 UV 면 → 검은색 → 빛이 투과되지 않음" } },
            { "白色 = 會透光／黑色 = 不透光。選中的面輸出為黑色，其餘為白色。", new[] { "White = lets light through / Black = does not. Selected faces are exported black, the rest white.", "白 = 光を通す／黒 = 光を通さない。選択した面は黒、それ以外は白で出力します。", "흰색 = 빛이 투과됨 / 검은색 = 투과되지 않음. 선택한 면은 검은색, 나머지는 흰색으로 출력됩니다." } },
            { "儲存名稱", new[] { "Save name", "保存名", "저장 이름" } },
            { "生成的遮罩用這個名稱儲存。之後可以在「已儲存的遮罩」清單中一鍵套用。", new[] { "The generated mask is saved under this name. Later it can be applied with one click from the \"Saved masks\" list.", "生成したマスクはこの名前で保存されます。あとで「保存済みのマスク」一覧からワンクリックで適用できます。", "생성한 마스크는 이 이름으로 저장됩니다. 나중에 '저장된 마스크' 목록에서 한 번에 적용할 수 있습니다." } },
            { "生成並套用", new[] { "Generate and apply", "生成して適用", "생성 후 적용" } },
            { "已儲存的遮罩…", new[] { "Saved masks…", "保存済みのマスク…", "저장된 마스크…" } },
            { "列出以前儲存的遮罩。按名稱直接套用到目前材質；「編輯」讀回成選取範圍再修改。", new[] { "Lists the masks saved earlier. Click a name to apply it to the current material; \"Edit\" loads it back as the selection to change it.", "以前に保存したマスクを一覧表示します。名前をクリックすると現在のマテリアルに適用、「編集」で選択範囲として読み戻して修正できます。", "예전에 저장한 마스크를 목록으로 보여 줍니다. 이름을 누르면 현재 머티리얼에 적용되고, '편집'은 선택 범위로 다시 불러와 수정합니다." } },
            { "名稱已存在", new[] { "Name already exists", "同じ名前があります", "이름이 이미 있습니다" } },
            { "已經有名為「{0}」的遮罩。要覆蓋嗎？使用它的材質也會一起更新。", new[] { "A mask named \"{0}\" already exists. Overwrite it? Materials that use it are updated too.", "「{0}」という名前のマスクがすでにあります。上書きしますか？これを使っているマテリアルも更新されます。", "'{0}' 이름의 마스크가 이미 있습니다. 덮어쓸까요? 이 마스크를 쓰는 머티리얼도 함께 바뀝니다." } },
            { "覆蓋", new[] { "Overwrite", "上書き", "덮어쓰기" } },
            { "取消", new[] { "Cancel", "キャンセル", "취소" } },
            { "未知用途", new[] { "Unknown use", "用途不明", "용도 알 수 없음" } },
            { "目前材質沒有這個遮罩欄位。請先選擇模型與材質槽。", new[] { "The current material has no slot for this mask. Choose the model and material slot first.", "現在のマテリアルにはこのマスクの欄がありません。先にモデルとマテリアルスロットを選んでください。", "현재 머티리얼에는 이 마스크 칸이 없습니다. 먼저 모델과 머티리얼 슬롯을 고르세요." } },
            { "目標已變更或無效。請確認材質槽和選取範圍後再試。", new[] { "The target changed or is unavailable. Check the material slot and selection, then try again.", "対象が変更されたか、無効です。マテリアルスロットと選択範囲を確認し、もう一度お試しください。", "대상이 변경되었거나 유효하지 않습니다. 머티리얼 슬롯과 선택 영역을 확인한 후 다시 시도하세요." } },
            { "已套用「{0}」。", new[] { "Applied \"{0}\".", "「{0}」を適用しました。", "'{0}'을(를) 적용했습니다." } },
            { "已把「{0}」讀回成選取範圍。", new[] { "Loaded \"{0}\" back as the selection.", "「{0}」を選択範囲として読み戻しました。", "'{0}'을(를) 선택 범위로 다시 불러왔습니다." } },
            { "刪除遮罩", new[] { "Delete mask", "マスクを削除", "마스크 삭제" } },
            { "要刪除「{0}」嗎？正在使用它的材質會失去這張遮罩。", new[] { "Delete \"{0}\"? Materials that use it lose this mask.", "「{0}」を削除しますか？これを使っているマテリアルはこのマスクを失います。", "'{0}'을(를) 삭제할까요? 이 마스크를 쓰는 머티리얼은 마스크가 사라집니다." } },
            { "刪除", new[] { "Delete", "削除", "삭제" } },
            { "已儲存的遮罩", new[] { "Saved masks", "保存済みのマスク", "저장된 마스크" } },
            { "還沒有儲存的遮罩。用「生成並套用」生成後會出現在這裡。", new[] { "No saved masks yet. Masks made with \"Generate and apply\" appear here.", "まだ保存されたマスクはありません。「生成して適用」で作ったマスクがここに表示されます。", "아직 저장된 마스크가 없습니다. '생성 후 적용'으로 만든 마스크가 여기에 표시됩니다." } },
            { "（網格已改變）", new[] { "(mesh changed)", "（メッシュが変更されています）", "(메시가 바뀜)" } },
            { "（目前模型）", new[] { "(this model)", "（現在のモデル）", "(현재 모델)" } },
            { "按一下直接套用到目前材質。", new[] { "Click to apply it to the current material.", "クリックで現在のマテリアルに適用します。", "누르면 현재 머티리얼에 바로 적용됩니다." } },
            { "編輯", new[] { "Edit", "編集", "편집" } },
            { "把遮罩的黑色部分讀回成橘色選取，可以再修改後用同一個名稱重新生成。", new[] { "Loads the mask's black area back as the orange selection; change it and generate again under the same name.", "マスクの黒い部分をオレンジの選択として読み戻します。修正して同じ名前で再生成できます。", "마스크의 검은 부분을 주황색 선택으로 다시 불러옵니다. 수정한 뒤 같은 이름으로 다시 생성할 수 있습니다." } },
            { "刪除這個遮罩。", new[] { "Delete this mask.", "このマスクを削除します。", "이 마스크를 삭제합니다." } },
            { "目前槽位為暫存預覽材質，請先關閉預覽後再套用。", new[] { "This slot is using a temporary preview material. Turn off preview before applying.", "このスロットは一時プレビュー用マテリアルです。プレビューをオフにしてから適用してください。", "이 슬롯은 임시 미리보기 머티리얼을 사용 중입니다. 미리보기를 끈 후 적용하세요." } },
        };
    }
}
