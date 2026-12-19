using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using liltoon_MCR;

namespace Chromaloom
{
    internal static class PhotoCraftText
    {
        internal static string L(string zh, string ja)
        {
            var lang = ML.Current;
            if (lang == ML.Language.Japanese) return ja;
            if (lang == ML.Language.ChineseTraditional || zh == null || !EnKoTable.TryGetValue(zh, out string[] row)) return zh;
            return lang == ML.Language.Korean ? row[1] : row[0];
        }

        // zh -> { en, ko } (Japanese is passed inline at each L(zh, ja) call site).
        private static readonly Dictionary<string, string[]> EnKoTable = new Dictionary<string, string[]>
        {
            { "流量", new[] { "Flow", "흐름" } },
            { "筆刷設定", new[] { "Brush Settings", "브러시 설정" } },
            { "模式", new[] { "Mode", "모드" } },
            { "筆刷", new[] { "Brush", "브러시" } },
            { "正常", new[] { "Normal", "표준" } },
            { "色彩增值", new[] { "Multiply", "곱하기" } },
            { "濾色", new[] { "Screen", "스크린" } },
            { "清除", new[] { "Clear", "지우기" } },
            { "不透明度", new[] { "Opacity", "불투명도" } },
            { "大小", new[] { "Size", "크기" } },
            { "硬度", new[] { "Hardness", "경도" } },
            { "畫布取色  I", new[] { "Pick from Canvas  I", "캔버스에서 색상 추출  I" } },
            { "色票", new[] { "Swatches", "색상 견본" } },
            { "大小 (px)", new[] { "Size (px)", "크기 (px)" } },
            { "硬度 (%)", new[] { "Hardness (%)", "경도 (%)" } },
            { "柔圓", new[] { "Soft Round", "부드러운 원" } },
            { "硬圓", new[] { "Hard Round", "딱딱한 원" } },
            { "預設", new[] { "Presets", "프리셋" } },
            { "最近用色", new[] { "Recent Colors", "최근 색상" } },
            { "自訂色票", new[] { "Custom Swatches", "사용자 지정 견본" } },
            { "加入目前顏色", new[] { "Add Current Color", "현재 색상 추가" } },
            { "用目前顏色覆寫", new[] { "Overwrite with Current Color", "현재 색상으로 덮어쓰기" } },
            { "移除色票", new[] { "Remove Swatch", "견본 제거" } },
            { "底圖工作副本", new[] { "Base Working Copy", "배경 작업 사본" } },
            { "沒有已複製的像素", new[] { "No copied pixels", "복사된 픽셀이 없습니다" } },
            { "貼上", new[] { "Paste", "붙여넣기" } },
            { "貼上超過 Undo 記憶體上限。", new[] { "Paste exceeds the undo memory limit.", "붙여넣기가 실행 취소 메모리 한도를 초과했습니다." } },
            { "請選擇可見的 PSD 像素層；剪下或刪除前請先解鎖。", new[] { "Select a visible PSD pixel layer; unlock it before cutting or deleting.", "보이는 PSD 픽셀 레이어를 선택하세요. 잘라내기/삭제 전에 잠금을 해제하세요." } },
            { "請選擇可見的繪製層；要修改 PSD 底圖請切換至 PSD 像素層。", new[] { "Select a visible paint layer; switch to a PSD pixel layer to edit the PSD base.", "보이는 그리기 레이어를 선택하세요. PSD 원본은 PSD 픽셀 레이어에서 편집하세요." } },
            { "選區與像素層沒有交集", new[] { "Selection does not intersect this pixel layer", "선택 영역과 픽셀 레이어가 겹치지 않습니다" } },
            { "此操作超出 Undo 記憶體上限，請先儲存。", new[] { "This action exceeds the undo memory limit. Save first.", "이 작업은 실행 취소 메모리 한도를 초과합니다. 먼저 저장하세요." } },
            { "此圖層超出 Undo 記憶體上限，請先儲存。", new[] { "This layer exceeds the undo memory limit. Save first.", "이 레이어는 실행 취소 메모리 한도를 초과합니다. 먼저 저장하세요." } },
            { "此 PSD 的特殊遮罩或通道不能安全擴張。框外請新增像素層。", new[] { "Special masks or channels in this PSD cannot be safely expanded. Add a pixel layer for outside edits.", "이 PSD의 특수 마스크나 채널은 안전하게 확장할 수 없습니다. 영역 밖은 새 픽셀 레이어를 추가하세요." } },
            { "此 PSD 的畫布擴張超過 Undo 記憶體上限；仍可繪製現有範圍。", new[] { "PSD canvas expansion exceeds the undo memory limit; existing bounds remain paintable.", "PSD 캔버스 확장이 실행 취소 메모리 한도를 초과했습니다. 기존 범위에는 계속 그릴 수 있습니다." } },
            { "筆觸到達記憶體上限；先前畫出的部分仍可復原。", new[] { "Stroke reached the memory limit; earlier strokes can still be undone.", "스트로크가 메모리 한도에 도달했습니다. 이전 부분은 실행 취소할 수 있습니다." } },
            { "筆觸到達記憶體上限，已停止繼續繪製。", new[] { "Stroke reached the memory limit and stopped painting.", "스트로크가 메모리 한도에 도달하여 그리기를 중지했습니다." } },
            { "此筆操作超過復原記憶體上限，未保留歷史。", new[] { "This edit exceeds the undo memory limit; history was not kept.", "이 작업은 실행 취소 메모리 한도를 초과하여 기록이 저장되지 않았습니다." } },
            { "此筆達到記憶體上限，已停筆；先前畫出的部分仍可復原。", new[] { "Stroke reached the memory limit and stopped; earlier strokes can still be undone.", "스트로크가 메모리 한도에 도달해 중지했습니다. 이전 부분은 실행 취소할 수 있습니다." } },
            { "圖層已改變，請重新指定 PSD 選區。", new[] { "Layer changed. Please reselect the PSD area.", "레이어가 변경되었습니다. PSD 선택 영역을 다시 지정하세요." } },
            { "無法加入圖片並保留復原。請確認圖層未鎖定，以及圖層未超過復原記憶體上限。", new[] { "Cannot insert image with undo history. Check that the layer is unlocked and within the undo memory limit.", "실행 취소 기록을 유지하며 이미지를 추가할 수 없습니다. 레이어 잠금과 메모리 한도를 확인하세요." } },
            { "請選擇可移動的像素圖層；原始底圖、鎖定或帶遮罩的 PSD 圖層不移動。", new[] { "Select a movable pixel layer; base, locked, or masked PSD layers cannot be moved.", "이동 가능한 픽셀 레이어를 선택하세요. 배경, 잠금, 마스크가 있는 PSD 레이어는 이동할 수 없습니다." } },
            { "此裝置不支援圖層變形。", new[] { "Layer transform is not supported on this device.", "이 환경에서는 레이어 변형을 지원하지 않습니다." } },
            { "變形尺寸超過圖層或 Undo 記憶體上限。", new[] { "Transform size exceeds the layer or undo memory limit.", "변형 크기가 레이어 또는 실행 취소 메모리 한도를 초과합니다." } },
            { "向前推移", new[] { "Forward Warp", "앞으로 밀기" } },
            { "重建", new[] { "Reconstruct", "재구성" } },
            { "平滑變形", new[] { "Smooth", "부드럽게" } },
            { "順時針旋轉", new[] { "Twirl CW", "시계 방향 회전" } },
            { "逆時針旋轉", new[] { "Twirl CCW", "반시계 방향 회전" } },
            { "收縮", new[] { "Pucker", "오므리기" } },
            { "膨脹", new[] { "Bloat", "부풀리기" } },
            { "向左推移", new[] { "Push Left", "왼쪽으로 밀기" } },
            { "液化 · 選取像素層後在畫布拖曳", new[] { "Liquify · Select a pixel layer and drag on the canvas", "픽셀 유동화 · 픽셀 레이어 선택 후 캔버스에서 드래그" } },
            { "密度", new[] { "Density", "밀도" } },
            { "力道", new[] { "Pressure", "압력" } },
            { "速率", new[] { "Rate", "속도" } },
            { "此裝置不支援液化著色器。", new[] { "Liquify shader is not supported on this device.", "이 환경에서는 픽셀 유동화 셰이더를 지원하지 않습니다." } },
            { "液化需要選取可見、未鎖定的 PSD 像素層。", new[] { "Liquify requires a visible, unlocked PSD pixel layer.", "픽셀 유동화를 사용하려면 보이고 잠기지 않은 PSD 픽셀 레이어를 선택하세요." } },
            { "這個像素層超出液化的顯示記憶體上限。", new[] { "This pixel layer exceeds the VRAM limit for Liquify.", "이 픽셀 레이어는 픽셀 유동화의 VRAM 한도를 초과합니다." } },
            { "請選取可見的像素繪製層；PSD 原圖請在 PSD 圖層中選取。", new[] { "Select a visible paint layer, or select a PSD pixel layer for PSD artwork.", "보이는 그리기 레이어를 선택하거나 PSD 레이어에서 픽셀 레이어를 선택하세요." } },
            { "底圖工作副本超出 Undo 記憶體上限，請先儲存。", new[] { "Base working copy exceeds the undo memory limit. Save first.", "배경 작업 사본이 실행 취소 메모리 한도를 초과했습니다. 먼저 저장하세요." } },
            { "這組圖層超出 Undo 記憶體上限；請先儲存編輯稿。", new[] { "This layer set exceeds the undo memory limit. Save the draft first.", "이 레이어 그룹은 실행 취소 메모리 한도를 초과했습니다. 먼저 편집본을 저장하세요." } },
            { "選擇 Unity 貼圖", new[] { "Select Unity texture", "Unity 텍스처 선택" } },
            { "選取", new[] { "Select", "선택" } },
            { "主色 ", new[] { "Main ", "메인 " } },
            { "未儲存的編輯", new[] { "Unsaved Changes", "저장되지 않은 변경" } },
            { "進入播放模式會清除未儲存的主色編輯。要分別儲存目前的編輯嗎？", new[] { "Entering Play Mode will clear unsaved edits. Save each edited material now?", "플레이 모드로 들어가면 저장되지 않은 편집이 사라집니다. 지금 개별 저장할까요?" } },
            { "儲存並播放", new[] { "Save & Play", "저장 후 재생" } },
            { "放棄並播放", new[] { "Discard & Play", "버리고 재생" } },
            { "取消播放", new[] { "Cancel Play", "재생 취소" } },
            { "切換模型", new[] { "Switch Model", "모델 전환" } },
            { "未儲存的編輯會清除。", new[] { "Unsaved edits will be lost.", "저장되지 않은 편집 내용이 사라집니다." } },
            { "切換", new[] { "Switch", "전환" } },
            { "取消", new[] { "Cancel", "취소" } },
            { "無法載入合成著色器", new[] { "Failed to load composite shader", "합성 셰이더를 불러올 수 없습니다." } },
            { "材質已變更，請重新讀取。", new[] { "Material changed. Please reload.", "머티리얼이 변경되었습니다. 다시 불러오세요." } },
            { "繪製 ", new[] { "Paint ", "그리기 " } },
            { "調整 ", new[] { "Adjust ", "조정 " } },
            { "主色 1 需要一張貼圖。", new[] { "Main 1 requires a texture.", "메인 1에는 텍스처가 필요합니다." } },
            { "啟用的主色缺少圖片。", new[] { "An enabled main layer is missing a texture.", "활성화된 메인 레이어에 텍스처가 없습니다." } },
            { "HDR 顏色無法合成至一般 PNG，請分別儲存。", new[] { "HDR colors cannot be flattened into a standard PNG. Save separately.", "HDR 색상은 일반 PNG로 합칠 수 없습니다. 개별 저장하세요." } },
            { " 含特殊 UV、透明度、貼花或光照，請分別儲存。", new[] { " uses special UVs, transparency, decal, or lighting. Save separately.", " 항목에 특수 UV, 투명도, 데칼 또는 라이팅이 포함되어 있습니다. 개별 저장하세요." } },
            { "不同 UV 空間無法合併，請分別儲存。", new[] { "Different UV spaces cannot be merged. Save separately.", "UV 공간이 달라 병합할 수 없습니다. 개별 저장하세요." } },
            { "主色烘焙器未就緒", new[] { "Main texture baker shader is not ready", "메인 텍스처 베이크 셰이더가 준비되지 않았습니다." } },
            { "PNG 匯入失敗", new[] { "Failed to import PNG", "PNG 가져오기에 실패했습니다." } },
            { "貼圖載入失敗", new[] { "Failed to load texture", "텍스처를 불러올 수 없습니다." } },
            { "模型已改變", new[] { "Model changed", "모델이 변경되었습니다." } },
            { "請先退出播放或動畫預覽", new[] { "Exit Play Mode or Animation Preview first", "먼저 플레이 모드 또는 애니메이션 미리보기를 종료하세요." } },
            { "請使用專案內的材質和貼圖。", new[] { "Use materials and textures inside the project.", "프로젝트 내의 머티리얼과 텍스처를 사용하세요." } },
            { "目錄建立失敗", new[] { "Failed to create folder", "폴더를 생성할 수 없습니다." } },
            { "PSD 匯入失敗，未套用", new[] { "PSD import failed; changes were not applied", "PSD 가져오기에 실패해 적용하지 않았습니다." } },
            { "資產建立失敗", new[] { "Failed to create asset", "에셋 생성에 실패했습니다." } },
            { "目標已變更，未套用", new[] { "Target changed; changes were not applied", "대상이 변경되어 적용하지 않았습니다." } },
            { "已套用   ", new[] { "Applied   ", "적용됨   " } },
            { "此材質沒有同目錄的 Layers.asset。", new[] { "No Layers.asset found next to this material.", "이 머티리얼과 같은 폴더에 Layers.asset이 없습니다." } },
            { "開啟編輯稿", new[] { "Open Draft", "편집본 열기" } },
            { "取代此組尚未儲存的編輯？", new[] { "Replace unsaved edits in this material group?", "이 머티리얼 그룹의 저장되지 않은 편집을 덮어쓸까요?" } },
            { "開啟", new[] { "Open", "열기" } },
            { "無法切換 Sheer Hair 預覽，請檢查 NDMF 設定。", new[] { "Cannot toggle Sheer Hair preview. Check NDMF settings.", "Sheer Hair 미리보기를 전환할 수 없습니다. NDMF 설정을 확인하세요." } },
            { "變暗", new[] { "Darken", "어둡게 하기" } },
            { "加深顏色", new[] { "Color Burn", "색상 번" } },
            { "線性加深", new[] { "Linear Burn", "선형 번" } },
            { "變亮", new[] { "Lighten", "밝게 하기" } },
            { "加亮顏色", new[] { "Color Dodge", "색상 닷지" } },
            { "線性加亮", new[] { "Linear Dodge", "선형 닷지" } },
            { "覆蓋", new[] { "Overlay", "오버레이" } },
            { "柔光", new[] { "Soft Light", "소프트 라이트" } },
            { "實光", new[] { "Hard Light", "하드 라이트" } },
            { "強烈光源", new[] { "Vivid Light", "선명한 라이트" } },
            { "線性光源", new[] { "Linear Light", "선형 라이트" } },
            { "小光源", new[] { "Pin Light", "핀 라이트" } },
            { "實色疊印", new[] { "Hard Mix", "하드 혼합" } },
            { "差異化", new[] { "Difference", "차이" } },
            { "排除", new[] { "Exclusion", "제외" } },
            { "減去", new[] { "Subtract", "빼기" } },
            { "除以", new[] { "Divide", "나누기" } },
            { "色相", new[] { "Hue", "색조" } },
            { "飽和度", new[] { "Saturation", "채도" } },
            { "顏色", new[] { "Color", "색상" } },
            { "明度", new[] { "Luminosity", "광도" } },
            { "穿透", new[] { "Pass Through", "통과" } },
            { "溶解", new[] { "Dissolve", "디졸브" } },
            { "較暗顏色", new[] { "Darker Color", "어두운 색상" } },
            { "較亮顏色", new[] { "Lighter Color", "밝은 색상" } },
            { "PSD 區段超出範圍", new[] { "PSD section out of bounds", "PSD 섹션이 범위를 벗어났습니다." } },
            { "像素範圍不支援", new[] { "Unsupported image dimensions", "지원하지 않는 이미지 크기입니다." } },
            { "需要 PSD v1", new[] { "PSD v1 is required", "PSD v1 형식이 필요합니다." } },
            { "需要 8-bit RGB / RGBA PSD", new[] { "8-bit RGB / RGBA PSD is required", "8비트 RGB / RGBA PSD가 필요합니다." } },
            { "沒有圖層資料", new[] { "No layer data found", "레이어 데이터가 없습니다." } },
            { "沒有可編輯圖層", new[] { "No editable layers found", "편집 가능한 레이어가 없습니다." } },
            { "PSD 通道資料不足", new[] { "Incomplete PSD channel data", "PSD 채널 데이터가 부족합니다." } },
            { "群組界線錯誤", new[] { "Invalid group boundary", "그룹 경계가 올바르지 않습니다." } },
            { "群組未結束", new[] { "Unclosed group in PSD", "닫히지 않은 그룹이 있습니다." } },
            { "來源 PSD 已變更，請重新載入。", new[] { "Source PSD changed. Please reload.", "원본 PSD가 변경되었습니다. 다시 불러오세요." } },
            { "PSD 檔案超過 2GB 上限，無法以 PSD v1 儲存。", new[] { "PSD exceeds the 2 GB limit for PSD v1.", "PSD 파일이 2GB 한도를 초과하여 PSD v1으로 저장할 수 없습니다." } },
            { "請使用新檔名，保留來源檔", new[] { "Choose a new filename to preserve the source file", "원본 파일을 보존하려면 새 파일 이름을 사용하세요." } },
            { "圖層數量超出限制", new[] { "Layer count exceeds limit", "레이어 수가 한도를 초과했습니다." } },
            { "色調校正＋色階", new[] { "Tone + Levels", "색조 보정 + 레벨" } },
            { "群組", new[] { "Group", "그룹" } },
            { "圖層", new[] { "Layer", "레이어" } },
            { "請選擇可見、未鎖定的像素層", new[] { "Select a visible, unlocked pixel layer", "보이고 잠기지 않은 픽셀 레이어를 선택하세요." } },
            { "PSD GPU 合成不可用", new[] { "PSD GPU compositing is unavailable", "PSD GPU 합성을 사용할 수 없습니다." } },
            { "群組深度超出限制", new[] { "Group nesting exceeds limit", "그룹 중첩 깊이가 한도를 초과했습니다." } },
            { "暫不支援特效層 ", new[] { "Unsupported effect layer ", "지원하지 않는 효과 레이어 " } },
            { "不支援混合模式 ", new[] { "Unsupported blend mode ", "지원하지 않는 혼합 모드 " } },
            { "PSD 遮罩缺少像素通道", new[] { "PSD mask is missing pixel channel", "PSD 마스크에 픽셀 채널이 없습니다" } },
            { "此 PSD 遮罩使用尚未支援的格式，未變更。", new[] { "This PSD mask format is not supported yet and was left unchanged.", "이 PSD 마스크 형식은 아직 지원되지 않아 변경하지 않았습니다." } },
            { "請先圈選像素範圍", new[] { "Make a pixel selection first", "먼저 픽셀 영역을 선택하세요" } },
            { "圖層超出 Undo 記憶體上限。", new[] { "Layer exceeds the undo memory limit.", "레이어가 실행 취소 메모리 한도를 초과했습니다." } },
            { "圖層超出 Undo 記憶體上限，請先儲存。", new[] { "Layer exceeds the undo memory limit. Save first.", "레이어가 실행 취소 메모리 한도를 초과했습니다. 먼저 저장하세요." } },
            { "開啟材質編輯稿", new[] { "Open Material Draft", "머티리얼 편집본 열기" } },
            { "另存分層 PSD", new[] { "Save Layered PSD As", "레이어 PSD로 다른 이름 저장" } },
            { "分別儲存並套用", new[] { "Save & Apply Separately", "개별 저장 및 적용" } },
            { "合成至主色 1", new[] { "Flatten into Main 1", "메인 1로 병합" } },
            { "複製像素", new[] { "Copy Pixels", "픽셀 복사" } },
            { "貼上像素", new[] { "Paste Pixels", "픽셀 붙여넣기" } },
            { "剪下像素", new[] { "Cut Pixels", "픽셀 잘라내기" } },
            { "清除像素", new[] { "Clear Pixels", "픽셀 지우기" } },
            { "復原  Ctrl+Z", new[] { "Undo  Ctrl+Z", "실행 취소  Ctrl+Z" } },
            { "重做  Ctrl+Y", new[] { "Redo  Ctrl+Y", "다시 실행  Ctrl+Y" } },
            { "取消選取範圍", new[] { "Deselect", "선택 해제" } },
            { "新增像素層", new[] { "New Pixel Layer", "새 픽셀 레이어" } },
            { "新增群組", new[] { "New Group", "새 그룹" } },
            { "選取圖層建立群組", new[] { "Group Selected Layer", "선택 레이어 그룹화" } },
            { "重新命名", new[] { "Rename", "이름 바꾸기" } },
            { "剪裁至下方圖層", new[] { "Clip to Layer Below", "아래 레이어에 클리핑" } },
            { "顯示 / 隱藏", new[] { "Show / Hide", "표시 / 숨기기" } },
            { "像素遮罩/從矩形選取建立", new[] { "Pixel Mask/From Selection", "픽셀 마스크/선택 영역에서 만들기" } },
            { "像素遮罩/顯示選取範圍", new[] { "Pixel Mask/Reveal Selection", "픽셀 마스크/선택 영역 표시" } },
            { "像素遮罩/隱藏選取範圍", new[] { "Pixel Mask/Hide Selection", "픽셀 마스크/선택 영역 숨기기" } },
            { "像素遮罩/反轉", new[] { "Pixel Mask/Invert", "픽셀 마스크/반전" } },
            { "像素遮罩/切換啟用", new[] { "Pixel Mask/Toggle Enabled", "픽셀 마스크/활성 전환" } },
            { "像素遮罩/移除", new[] { "Pixel Mask/Remove", "픽셀 마스크/제거" } },
            { "新增色調校正＋色階圖層", new[] { "New Tone + Levels Layer", "새 색조 보정 + 레벨 레이어" } },
            { "顯示材質調整圖層", new[] { "Show Material Layers", "머티리얼 조정 레이어 표시" } },
            { "顯示 PSD 圖層", new[] { "Show PSD Layers", "PSD 레이어 표시" } },
            { "搜尋 PSD 圖層", new[] { "Search PSD Layers", "PSD 레이어 검색" } },
            { "切換圖層鎖定", new[] { "Toggle Layer Lock", "레이어 잠금 전환" } },
            { "符合視窗", new[] { "Fit to Window", "창에 맞추기" } },
            { "符合所選圖層", new[] { "Fit Selected Layer", "선택 레이어에 맞추기" } },
            { "放大", new[] { "Zoom In", "확대" } },
            { "縮小", new[] { "Zoom Out", "축소" } },
            { "檔案", new[] { "File", "파일" } },
            { "編輯", new[] { "Edit", "편집" } },
            { "檢視", new[] { "View", "보기" } },
            { "工作區選單", new[] { "Workspace Menu", "작업 영역 메뉴" } },
            { "已另存分層 PSD   ", new[] { "Saved layered PSD   ", "레이어 PSD 저장됨   " } },
            { "（合併調整層可在 Photo Craft 編輯）", new[] { "(combined adjustment layer editable in Photo Craft)", "(복합 조정 레이어는 Photo Craft에서 편집 가능)" } },
            { "重置此圖層色調", new[] { "Reset this layer's tone", "이 레이어의 색조 초기화" } },
            { "彩度", new[] { "Chroma", "채도" } },
            { "   /   圖層", new[] { "   /   Layers", "   /   레이어" } },
            { "刪除目前圖層", new[] { "Delete selected layer", "선택한 레이어 삭제" } },
            { "移除圖層", new[] { "Remove Layer", "레이어 제거" } },
            { "移除", new[] { "Remove", "제거" } },
            { "關閉搜尋", new[] { "Close search", "검색 닫기" } },
            { "切換可見性", new[] { "Toggle visibility", "표시 전환" } },
            { "展開 / 收合", new[] { "Expand / Collapse", "펼치기 / 접기" } },
            { "所選圖層設定", new[] { "Selected Layer Settings", "선택 레이어 설정" } },
            { "橢圓選區", new[] { "Elliptical Marquee", "타원 선택" } },
            { "單列選區", new[] { "Single Row Marquee", "단일 행 선택" } },
            { "單欄選區", new[] { "Single Column Marquee", "단일 열 선택" } },
            { "自由套索", new[] { "Free Lasso", "올가미" } },
            { "多邊形套索", new[] { "Polygonal Lasso", "다각형 올가미" } },
            { "選區筆刷", new[] { "Selection Brush", "선택 브러시" } },
            { "魔術棒", new[] { "Magic Wand", "마술봉" } },
            { "矩形選區", new[] { "Rectangular Marquee", "사각형 선택" } },
            { "新選區", new[] { "New Selection", "새 선택" } },
            { "加入  Shift", new[] { "Add  Shift", "추가  Shift" } },
            { "減去  Alt", new[] { "Subtract  Alt", "빼기  Alt" } },
            { "交集  Shift+Alt", new[] { "Intersect  Shift+Alt", "교차  Shift+Alt" } },
            { "半徑 px", new[] { "Radius px", "반경 px" } },
            { "容差", new[] { "Tolerance", "허용 오차" } },
            { "雙擊或 Enter 結束", new[] { "Double-click or press Enter to finish", "더블 클릭 또는 Enter로 완료" } },
            { "選區已達 16 個組合；請重新建立選區。", new[] { "Selection reached 16 operations. Start a new selection.", "선택 조합이 16개에 도달했습니다. 새로 선택하세요." } },
            { "不規則選區超過 1,677 萬像素；請縮小範圍。", new[] { "Irregular selection exceeds 16.77M pixels. Make it smaller.", "비정형 선택 영역이 1,677만 픽셀을 초과했습니다. 범위를 줄이세요." } },
            { "魔術棒支援最多 419 萬像素；較大貼圖請用套索。", new[] { "Magic Wand supports up to 4.19M pixels; use Lasso for larger textures.", "마술봉은 최대 419만 픽셀까지 지원합니다. 큰 텍스처는 올가미를 사용하세요." } },
            { "此檢視的選區太大；請縮小選區後再編輯。", new[] { "Selection is too large for this view. Shrink it before editing.", "이 보기에서 선택 영역이 너무 큽니다. 범위를 줄인 뒤 편집하세요." } },
            { "平移  H", new[] { "Pan  H", "손  H" } },
            { "縮放  Z", new[] { "Zoom  Z", "확대/축소  Z" } },
            { "矩形選區  M", new[] { "Marquee  M", "사각형 선택  M" } },
            { "吸管  I", new[] { "Eyedropper  I", "스포이드  I" } },
            { "筆刷  B", new[] { "Brush  B", "브러시  B" } },
            { "橡皮擦  E", new[] { "Eraser  E", "지우개  E" } },
            { "色階  L", new[] { "Levels  L", "레벨  L" } },
            { "色調校正  T", new[] { "Tone  T", "색조 보정  T" } },
            { "移動／變形  V", new[] { "Move / Transform  V", "이동 / 변형  V" } },
            { "液化  U", new[] { "Liquify  U", "픽셀 유동화  U" } },
            { "圖層不透明度", new[] { "Layer Opacity", "레이어 불투명도" } },
            { "請返回編輯模式", new[] { "Return to Edit Mode first", "편집 모드로 돌아가세요" } },
            { "重新讀取模型", new[] { "Reload Model", "모델 다시 불러오기" } },
            { "開啟同目錄的編輯稿", new[] { "Open draft in same folder", "같은 폴더의 편집본 열기" } },
            { "比較原始材質", new[] { "Compare with original material", "원본 머티리얼과 비교" } },
            { "取選取", new[] { "From Selection", "선택에서" } },
            { "找不到可編輯的主色", new[] { "No editable main texture found", "편집 가능한 메인 텍스처를 찾을 수 없습니다" } },
            { "拖入場景中的模型", new[] { "Drop a model from the Scene", "씬의 모델을 드래그하세요" } },
            { "使用目前選取", new[] { "Use Selected Object", "현재 선택 사용" } },
            { "目標已變更，請重讀", new[] { "Target changed. Please reload.", "대상이 변경되었습니다. 다시 불러오세요." } },
            { "配適", new[] { "Fit", "맞추기" } },
            { "無貼圖", new[] { "No Texture", "텍스처 없음" } },
            { "符合畫面", new[] { "Fit View", "화면에 맞추기" } },
            { "還原此材質", new[] { "Revert this material", "이 머티리얼 되돌리기" } },
            { "還原", new[] { "Revert", "되돌리기" } },
            { "放棄這組的編輯？", new[] { "Discard edits for this material group?", "이 머티리얼 그룹의 편집을 버릴까요?" } },
            { "分別儲存", new[] { "Save Separately", "개별 저장" } },
            { "還有尚未儲存的主色編輯。儲存會分別輸出目前編輯的材質組。", new[] { "There are unsaved edits. Saving exports each edited material group separately.", "저장되지 않은 편집이 있습니다. 저장하면 편집 중인 머티리얼 그룹별로 출력합니다." } },
            { "移動／變形 · 拖角等比，Shift 自由", new[] { "Move / Transform · Drag corner for uniform, Shift for free", "이동 / 변형 · 모서리 드래그 비율 유지, Shift 자유" } },
            { "從 Project 拖入圖片建立底層", new[] { "Drop an image from Project to create the base layer", "Project에서 이미지를 드래그해 배경 레이어 생성" } },
            { "請選擇可見、未鎖定的 PSD 像素層", new[] { "Select a visible, unlocked PSD pixel layer", "보이고 잠기지 않은 PSD 픽셀 레이어를 선택하세요." } },
            { "Gamma", new[] { "Gamma", "감마" } },
            { "色階", new[] { "Levels", "레벨" } },
            { "只重置色階，不變更色調", new[] { "Reset levels only, keeping tone", "색조는 유지하고 레벨만 초기화" } },
            { "黑點", new[] { "Black", "블랙" } },
            { "中間調", new[] { "Midtone", "중간 톤" } },
            { "白點", new[] { "White", "화이트" } },
            { "輸出黑", new[] { "Out Black", "출력 블랙" } },
            { "輸出白", new[] { "Out White", "출력 화이트" } },
            { "屬性", new[] { "Properties", "속성" } },
            { "展開屬性", new[] { "Expand Properties", "속성 펼치기" } },
            { "收合屬性", new[] { "Collapse Properties", "속성 접기" } },
            { " 層", new[] { " layers", " 레이어" } },
            { "回主色", new[] { "Back to Main", "메인으로" } },
            { "原始像素層", new[] { "Original Pixel Layer", "원본 픽셀 레이어" } },
            { "PSD 無法完整合成，顯示 Unity 匯入圖。", new[] { "PSD cannot be fully composited; showing Unity's imported texture.", "PSD를 완전히 합성할 수 없어 Unity 임포트 이미지를 표시합니다." } },
            { "重置色調", new[] { "Reset Tone", "색조 초기화" } },
            { "整體不透明度", new[] { "Master Opacity", "전체 불투명도" } },
            { "混合", new[] { "Blend", "혼합" } },
            { "一般", new[] { "Normal", "표준" } },
            { "加算", new[] { "Add", "더하기" } },
            { "相乘", new[] { "Multiply", "곱하기" } },
            { "編輯筆刷圖層", new[] { "Edit Brush Layer", "브러시 레이어 편집" } },
            { "染色", new[] { "Tint", "착색" } },
            { "清除選區   ", new[] { "Clear Selection   ", "선택 지우기   " } },
            { "新增繪製圖層", new[] { "New Paint Layer", "그리기 레이어 추가" } },
            { "刪除圖層", new[] { "Delete Layer", "레이어 삭제" } },
            { "刪除", new[] { "Delete", "삭제" } },
            { "上移", new[] { "Move Up", "위로" } },
            { "下移", new[] { "Move Down", "아래로" } },
            { "從 Project 拖入圖片", new[] { "Drop an image from Project", "Project에서 이미지를 드래그" } },
        };
    }

    public sealed partial class PhotoCraft
    {
        void LanguageButton(float left)
        {
            var area=R(left,6,33,23);
            string lang;
            switch(ML.Current)
            {
                case ML.Language.Japanese: lang="JA"; break;
                case ML.Language.English: lang="EN"; break;
                case ML.Language.Korean: lang="KO"; break;
                default: lang="繁中"; break;
            }
            if(!Pill(area,lang))return;
            var menu=new GenericMenu();
            ML.AddLanguageMenu(menu,"");
            menu.DropDown(area);
        }

        const string PreviewCoordinatorId="lilMCR.PhotoCraft";
        const string MpbLayerId="lilMCR.PhotoCraft";
        const int MpbLayerPriority=20;
        static readonly HashSet<PhotoCraft> s_instances=new HashSet<PhotoCraft>();
        static bool s_coordinatorRegistered;

        // MacaronPreviewCoordinator automatically mirrors per-slot MaterialPropertyBlocks onto active NDMF
        // preview proxy renderers, so Photo Craft previews live on Body Studio / MA deformed avatars without
        // excluding the avatar from NDMF preview.
        bool previewVisible,hasDirectPreviewExclusion,suspendedByCoordinator;
        GameObject previewTarget;

        [InitializeOnLoadMethod]
        static void RegisterPreviewCoordinator()
        {
            if(s_coordinatorRegistered)return;
            s_coordinatorRegistered=true;
            MacaronPreviewCoordinator.RegisterLivePreview(new MacaronLivePreviewRegistration
            {
                Id=PreviewCoordinatorId,
                OwnerWindowTypeName=nameof(PhotoCraft),
                IsActive=IsAnyPreviewActive,
                Suspend=SuspendAllPreviews,
                Resume=ResumeAllPreviews,
                RestoreCloneForBuild=RestoreCloneForBuild,
            });
            AssemblyReloadEvents.beforeAssemblyReload-=OnStaticBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload+=OnStaticBeforeAssemblyReload;
        }
        static void OnStaticBeforeAssemblyReload()
        {
            AssemblyReloadEvents.beforeAssemblyReload-=OnStaticBeforeAssemblyReload;
            s_coordinatorRegistered=false;
            MacaronPreviewCoordinator.UnregisterLivePreview(PreviewCoordinatorId);
        }
        static bool IsAnyPreviewActive()
        {
            foreach(var w in s_instances)
                if(w!=null&&(w.suspendedByCoordinator||w.hasDirectPreviewExclusion||w.groups.Exists(g=>g.activeSlots.Count!=0)))
                    return true;
            return false;
        }
        static void SuspendAllPreviews()
        {
            if(s_instances.Count==0)return;
            foreach(var w in new List<PhotoCraft>(s_instances))
                if(w!=null)w.SuspendPreview();
        }
        static void ResumeAllPreviews()
        {
            if(s_instances.Count==0)return;
            foreach(var w in new List<PhotoCraft>(s_instances))
                if(w!=null)w.ResumePreview();
        }
        static int RestoreCloneForBuild(GameObject avatarRoot)
        {
            if(avatarRoot!=null)MacaronPreviewCoordinator.ClearPropertyBlockLayer(avatarRoot,MpbLayerId);
            return 0;
        }
        void SuspendPreview()
        {
            if(suspendedByCoordinator){ReleaseDirectPreview();return;}
            if(!hasDirectPreviewExclusion&&!groups.Exists(g=>g.activeSlots.Count!=0))return;
            suspendedByCoordinator=true;
            foreach(var g in groups)Restore(g);
            ReleaseDirectPreview();
        }
        void ResumePreview()
        {
            if(!suspendedByCoordinator)return;
            suspendedByCoordinator=false;
            if(compare||!mesh||EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var g in groups)
            {
                if(!g.dirty&&!g.psdPreview)continue;
                try{Preview(g);}
                catch(Exception e){message=e.GetBaseException().Message;failed=true;}
            }
            SyncDirectPreview();
            Repaint();
        }

        void ReleaseDirectPreview()
        {
            hasDirectPreviewExclusion=false;
            previewTarget=null;
            MacaronPreviewCoordinator.ReleaseNdmfAvatarExclusion(this);
        }
        void SyncDirectPreview()
        {
            if(!previewVisible||suspendedByCoordinator||!mesh||compare||EditorApplication.isPlayingOrWillChangePlaymode||
               !groups.Exists(g=>g.activeSlots.Count!=0)){
                ReleaseDirectPreview();
                return;
            }
            previewTarget=mesh.gameObject;
        }

        bool hairWarning;
        void OnFocus(){PauseHair();}
        void OnBecameVisible(){PauseHair();}
        void OnBecameInvisible(){ResumeHair();}
        void PauseHair(){previewVisible=true;PauseHairPlugin();SyncDirectPreview();}
        // Shared with Color Changer: the Sheer Hair preview stays off while either tool is open.
        void PauseHairPlugin()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            Exception e;
            if(!MacaronHairPreviewPause.Acquire(this,out e))ReportHair(e);
        }
        void ResumeHair()
        {
            previewVisible=false;ReleaseDirectPreview();
            Exception e;
            if(!MacaronHairPreviewPause.Release(this,out e))ReportHair(e);
        }
        void ReportHair(Exception e)
        {
            if(hairWarning)return;
            hairWarning=true;
            message=PhotoCraftText.L("無法切換 Sheer Hair 預覽，請檢查 NDMF 設定。","Sheer Hair のプレビューを切り替えられません。NDMF 設定を確認してください。");
            failed=true;
            Debug.LogWarning("[PhotoCraft] "+message+" "+e.GetBaseException().Message);
        }
    }
}
