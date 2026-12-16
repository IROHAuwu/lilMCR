# dev-2.0 交接（2026-12-16）

內部資料，不對外公開。

## 環境

- Repo：IROHAuwu/lilMCR，分支 `dev-2.0`（最新 5ebc8a9）。比較基準：`main`（1.8.7）、`1.8.8` 分支。
- Push：`git -c push.negotiate=true push -q origin dev-2.0`（remote 會印一行 moved，無害）。
- Unity 專案
  - TEST：`C:\Users\a0919\Documents\Codex\VRChatWorlds\TEST`（Unity 2022.3.22f1），開發與目視確認用。
  - fps_test：`D:\UNITY\fps_test`，效能測試用。
- TEST 寫入方式：Menu Studio 資料夾不能直接寫入。
  1. 先寫到 `Assets/!Macaron_edit/lilMCR/_incoming~/<相對路徑>`（結尾有 `~`，Unity 不匯入）。
  2. 再用 Unity `System.IO.File.Copy` 複製到正確位置。
  3. 最後 `AssetDatabase.Refresh()`。
  4. Face Fix、lilMCR 核心等資料夾可以直接寫入。
- 待清理：`lilMCR/_incoming~` 和 `lilMCR/_backup~` 要由使用者自己刪除，AI 刪不了。
- Unity MCP `execute_code` 使用 CodeDom（C# 6）：不能用 local function，`Object` 要寫成 `UnityEngine.Object`。
- 不開 Unity 的編譯檢查：`/home/claude/msc/build.sh`，只涵蓋 Menu Studio（mono mcs + Unity 2019 DLL + stubs）。

## 使用者規則（必須遵守）

- 效能測試只動 `fps_test`。要另建測試場景，不改既有場景。
- 產品之間有衝突時，先回報使用者，不要自行處理。
- 不修改、不複製、不轉發競品程式碼。
- 需要使用者決定的事一律先問。
- 數據優先。誤差內的差距不判勝負，推測要標明。
- 報告是內部資料；公開版不得出現其他產品或品牌名稱。
- 任何地方都不要 2×2 像素共用，也不要模糊（blur）處理。
- 目視測試：每個檢查項目一個模型，物件名稱寫要看什麼，全部預設關閉，由使用者自己打開。
- UI 原則：人性化、簡單直觀，防呆要做好，但不要放一大堆註解。不要讓使用者手動輸入參數名稱。
- 回覆用繁體中文，專業、簡短。

## 這一輪完成的內容（dev-2.0，c235e9b → 5ebc8a9）

### Menu Studio（`lilMCR_MenuStudio`）

- **轉盤與介面**
  - VRChat 風格轉盤：名稱支援 rich text（粗體、顏色、大小、mark、u、s）。
  - 子選單顯示三條線徽章；自製「下一頁、返回、禁止、垃圾桶」圖示（`Icons~/draw_ui.py`）。
  - 圖示 46px。最外層頂格顯示紅色禁止標誌。
- **拖曳與刪除**
  - 拖曳時預覽放下後的排列，其他格會滑開讓位。
  - 轉盤下方有垃圾桶：拖進去就刪除，Delete 按鈕已移除。
- **已移除的按鈕**：防誤觸、開啟子選單、在 Inspector 編輯、MA Reaction Debugger。
- **右側面板**
  - 分成「外觀」框（名稱、樣式、圖示）和「設定」框。
  - 圖示庫、拍攝面板在換選取項目時自動關閉。
  - B／I 是開關；上色／螢光會取代上一次，不會疊加。
- **Radial、2D 搖桿、循環鈕**
  - Radial 用圓盤：拖圓環＝預覽，拖紫色標記＝預設值。
  - 每個驅動有關鍵點軌道：拖點移動、點空白新增、右鍵刪除。
  - 2D 搖桿是圓形觸控板，放開會回到中央。
  - 預覽改為直接設定被驅動的值，再還原（`MSPreview.ApplyDrives`），不再透過 humanoid Animator 取樣，修正了角色下沉的問題。
  - 換選取、關視窗、存場景、進 Play、重新編譯、上傳時都會還原。
- **開始編輯**：一鍵把所有選單轉成 MA 物件。
- **開關目標**
  - 逐一列出物件（名稱、顯示／隱藏、✕）。
  - 角色原本選單的開關改為讀取角色自己的動畫，列出它切換的物件（`MenuStudioFx.cs`）。
- **互斥**
  - 涵蓋整個選單，不只同一頁。
  - 靠角色動畫或 Merge Animator 運作的開關會鎖住：改參數名稱會讓它們失效。
- **快照**（原「造型快照」，全部改叫「快照」）
  - 「記下現在的樣子」改為讀取場景實際狀態：MA 開關看物件，角色動畫看該值的動畫內容，條件嚴格比對。
  - 每一行改成「不變／開／關」。
- 新建資料夾預設使用資料夾圖示。

### Face Fix（`lilMCR_FaceFix`）

- 第二步驟「修正項目」：修正閉眼、修正嘴巴是兩顆左右各半的按鈕，開啟時亮紫、關閉時暗灰。
- Scene 預覽預設關閉，只有使用者手動開啟才會執行；離開元件就關閉。
- **非破壞模式的建置處理**（`FaceFixAnimPatch.cs`，從 `FaceFixPlugin.Apply` 呼叫）
  - 表情動畫中「只把改編鍵歸零」的曲線，在動畫複製品裡改成改編值。
  - 表情真的用到該鍵（非 0）時保留不動。
  - 處理範圍：descriptor 圖層、Animator、MA Merge Animator（依 pathMode 和 relativePathRoot 決定路徑基準）。
  - 專案裡的資產不會被修改。
  - lilMCR 核心新增 `MacaronBuildClipUtility.RebindOneController`。
- **燒入建議的提示**：只在「表情也用到改編鍵」或「數值超出 0–100」時出現，文字會寫出實際原因。

## 已知狀況 / 等使用者決定

- **TEST 的 Salt_Another FX 圖層被清空**：場景對 Prefab 有覆寫，FX 被設回 Default、沒有 controller；Prefab 本身是 Salt_FX。
  - 影響：角色原本的開關和表情在場景裡都不會作用。
  - 原因不明，Menu Studio 和 Face Fix 都沒有改動畫圖層的程式碼。
  - 是否 Revert 由使用者決定，尚未回覆。
- **GTAO 雜點隨相機移動太明顯**：已提出「噪聲 0.75／增加取樣方向／貼表面雜點」三個方案，使用者尚未選擇。
- **之前就未決的事項**：baking、是否保留 blue noise、是否保留 PCSS 螢幕座標 B、AAO 版本上限警告。
- **未更新的文件**：
  - 測試清單：https://claude.ai/artifact/DX8u7htCAyCiJ37qLPqkBK
  - Todo：https://claude.ai/artifact/RgSjAnPVhKgwXWynvJHSAu
  - Menu Studio 企劃：https://claude.ai/artifact/9gP8dMBc2hTnn9pa6kziRB
- **Menu Studio 未做**：Radial 和快照的拖曳目前只用程式模擬確認，還沒有在 VRChat 實機確認；中央標題偏移的 VRChat 10 項檢查也還沒做。

## 剩下的作業（使用者指定）

### 1. 與 1.8.7 的效能差距

- 在 fps_test 另建場景，比較 `main`（1.8.7）與 `dev-2.0`。
- 測試項目：各遮蔽模式（GTAO／Ray March／SSAO／Soft，各 Tier）、ScreenLOD、Shadow from Occlusion、blue noise、PCSS-B。
- 測完要還原 fps_test 的設定。
- 依結果更新 High Tier 的成本說明文字。
- 報告依「數據優先」規則撰寫。

### 2. 與 FaceEmo 的相容性

- 確認 Face Fix、Menu Studio、FaceEmo 能否同時使用。
- 重點：
  - FaceEmo 產生的 MA Merge Animator 表情，FaceFixAnimPatch 能否正確處理（路徑基準、Write Defaults）。
  - NDMF 建置順序。
  - Menu Studio「開始編輯」會不會轉換或移動 FaceEmo 的選單，或與它衝突。
- 發現衝突先回報使用者，不要自行處理。

### 3. 實際運作與表情使用情況

- Face Fix：非破壞模式和燒入模式各上傳一次（或 Play 模式＋NDMF），確認表情播放時閉眼和嘴巴修正正常，改編沒有被蓋掉。
- Menu Studio：確認轉換後的選單在 VRChat 或 Av3Emulator 正常運作，包括開關、互斥、Radial、2D 搖桿、循環鈕、快照、中央標題。

### 4. 從頭到尾除錯

- 編譯、主控台錯誤和警告、Undo、Prefab 覆寫、預覽殘留、多語系字串（四語、重複鍵）、上傳時的 build guard。
