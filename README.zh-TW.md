<div align="center">

# lilMCR

**以 lilToon 為基礎的 VRChat 角色著色器與工具組**

![version](https://img.shields.io/badge/version-v1.7.0-ff8fab)
![lilToon](https://img.shields.io/badge/lilToon-2.x-8ecae6)
![platform](https://img.shields.io/badge/VRChat-Avatar-b8a1ff)
![UI](https://img.shields.io/badge/UI-繁中%20%7C%20English%20%7C%20日本語%20%7C%20한국어-lightgrey)

[English](README.md) | **繁體中文**

</div>

lilMCR 是 [lilToon](https://github.com/lilxyzw/lilToon) 2.x 的自訂著色器與模組化角色工具組。
在保留 lilToon 原有外觀與設定的前提下，加上接觸陰影、遮蔽、深度輪廓光、部位細節、光線調整、PCSS 軟陰影，並整合多款非破壞性角色製作工具。

## ✨ 功能

### 著色器
| 功能 | 說明 |
|---|---|
| **接觸陰影** Contact Shadow | 依光源方向在角色身上產生貼近的陰影，可用遮罩控制範圍 |
| **遮蔽** Occlusion | 讓凹陷與貼合處變暗，增加立體感。提供四種方式（SSAO、柔和 SSAO、GTAO、Ray March）與半透明陰影門檻 |
| **深度輪廓光** Depth Rim Light | 依畫面真實前景／背景深度斷差產生俐落輪廓邊緣光 |
| **部位細節** Part Detail | 內建皮膚、布料纖維、黑絲、絲綢、針織、皮革、金屬刮痕、頭髮流線與自備法線貼圖的專屬高光模型，並支援透明漆／濕潤層與透膚丹數感 |
| **埋入** Uzumore | 鏡頭進入網格內部時，把頂點推回鏡頭前方，避免穿模看穿 |
| **僅自己可見** Local Only | lilMCR 的效果只在自己的畫面顯示，其他玩家看到的是一般 lilToon |
| **僅 PCSS 模式（零深度負擔）** | 僅需 1 盞 PCSS 專用聚光燈（維持 `Poor` 等級），透過 `_MCR_NO_DEPTH_FX` 編譯期裁除深度採樣且完全不建立深度光源；缺少深度光源時相關 UI 會自動灰階鎖定並提供一鍵補裝／還原 |
| **自適應畫質** | 依畫面佔比自動調整陰影與遮蔽的品質 |

支援 lilToon 的所有變體（不透明、Cutout、透明、Fur、Gem、Outline、Lite、Multi 等）。

### 工具
選單位置：Unity 上方的 **`Macaron`**。角色上的附掛物件會整齊收攏在單一 **`lilMCR/`** 根容器底下（完整向後相容舊版角色，並提供一鍵整理遷移）。

| 工具 | 選單 | 說明 |
|---|---|---|
| **角色轉換** | `lilMCR/Avatar Converter` | 放入角色、選擇「完整模式」或「僅 PCSS（零深度・1 燈 Poor）」，一鍵轉換 lilToon 材質。原始材質不會被修改 |
| **批次設定** | `lilMCR/Batch Settings` | 一次調整整個角色、資料夾或專案的 lilMCR 與 lilToon 材質 |
| **Light Adjuster** | 由轉換工具加入 / `Light Adjuster` | 在 VRChat 選單（`lilMCR 光照`）調整亮度、色溫、飽和度、光源方向，並可開關 lilMCR |
| **World Shadow** | `World Shadow` | PC 本地與遠端世界陰影設定工具 |
| **Mask Generator** | `Mask Generator` | 直接在 UV 上繪製遮罩貼圖，不更動網格與原貼圖 |
| **Color Changer** | `Color Changer` | 衣裝、頭髮、眼睛換色工具（支援 NDMF 非破壞性建置與匯出烘焙、即時預覽與色票收藏） |
| **Neck Seam** | `Neck Seam` | 沿頭身接縫自然銜接顏色、法線、材質與骨骼權重 |
| **Sheer Hair** | `Sheer Hair` | NDMF 非破壞性透髮（眼睛／眉毛透過瀏海）與臉部專用瀏海假影 |

### 附加元件
| 資料夾 | 說明 |
|---|---|
| **lilMCR PCSS** | 專用聚光燈 PCSS 軟陰影，支援 PCF（輕量）切換、半影著色、原版 lilToon 一鍵純 PCSS 與 PCSS 不產生陰影遮罩。選單：`Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | 上傳時若同步參數超過 VRChat 256 bit 上限自動以 NDMF 壓縮；未超過則完全不更動 |
| **lilMCR Color Changer / Neck Seam / Sheer Hair** | 獨立模組資料夾，可自由保留或刪除，不影響主著色器 |

附加元件都是獨立資料夾，不需要的可以直接刪除。

## 📦 安裝

**需求**
- [lilToon](https://github.com/lilxyzw/lilToon) 2.x
- VRChat SDK（Avatars）
- [Modular Avatar](https://modular-avatar.nadena.dev/)（Light Adjuster 與世界落影遊戲內選單需要）
- [NDMF](https://github.com/bdunderscore/ndmf)（選用 — Param Compressor、非破壞性 Color Changer 與 Sheer Hair 需要）

**步驟**
1. 先在專案內裝好 lilToon。
2. 從 [Releases](https://github.com/IROHAuwu/lilMCR/releases) 下載，或直接下載本儲存庫。
3. 將 `Assets/!Macaron_edit` 資料夾複製到 Unity 專案的 `Assets/` 底下。

## 🚀 快速開始

1. 開啟 `Macaron > lilMCR > Avatar Converter`。
2. 把角色拖進視窗，選擇 **完整模式** 或 **僅 PCSS 模式**。
3. 按下轉換。完成後可用 `Batch Settings` 或 `lilMCR PCSS` 微調。

新產生的資產會統一存放在 `Assets/lilMCR/`（`ConvertedMaterials`、`Generated`、`ColorChanger`、`NeckSeam`），並完整相容舊版 `Assets/liltoon_MCR_*` 路徑的讀取與還原。

## 📁 資料夾結構

```
Assets/!Macaron_edit/
├─ lilMCR/                  主著色器、Inspector、轉換器、批次設定、World Shadow、Light Adjuster
├─ lilMCR_PCSS/             PCSS 軟陰影附加元件
├─ lilMCR_ParamCompressor/  NDMF 參數壓縮工具
├─ lilMCR_MaskGenerator/    UV 遮罩產生器
├─ lilMCR_ColorChanger/     衣裝／頭髮／眼睛換色工具
├─ lilMCR_NeckSeam/         頭身接縫自然銜接工具
└─ lilMCR_SheerHair/        NDMF 透髮與瀏海假影工具
```

## 🌐 語言

所有工具介面皆支援繁體中文、English、日本語、한국어，預設跟隨 lilToon Inspector 的語言設定。

## 📜 授權與致謝

- **lilToon** — lilxyzw。授權見 [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt)
- **UzumoreShader** — sigmal00（MIT）。埋入功能參考其構想，實作為 lilMCR 自行撰寫
- **ND Parameter Compressor** — sakuraimikoto33（MIT），其基礎為 Laura's Param Compressor（MIT）

完整的第三方聲明見各資料夾內的 `THIRD_PARTY_NOTICES.txt`。
