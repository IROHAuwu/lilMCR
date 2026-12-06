<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v1.7.0-ff8fab?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-8ecae6?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-b8a1ff?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-555?style=for-the-badge&logo=unity)](https://unity.com/)

[English](README.md) · **繁體中文** · [日本語](README.ja.md)

</div>

---

lilMCR 是 [lilToon](https://github.com/lilxyzw/lilToon) 2.x 的自訂著色器與模組化角色工具組。
在保留 lilToon 原有外觀與設定的前提下，加上接觸陰影、遮蔽、深度輪廓光、部位細節、光線調整、PCSS 軟陰影，並整合多款非破壞性角色工具。

<table>
<tr>
<td align="center">🌗<br><b>陰影與深度</b><br><sub>接觸陰影・遮蔽・深度輪廓光</sub></td>
<td align="center">🧵<br><b>部位細節</b><br><sub>皮膚・布料・絲綢・皮革・頭髮…</sub></td>
<td align="center">💡<br><b>PCSS 軟陰影</b><br><sub>僅 PCSS 模式：1 盞燈、零深度負擔</sub></td>
<td align="center">🛠️<br><b>角色工具</b><br><sub>Color Changer・Sheer Hair・Neck Seam…</sub></td>
</tr>
</table>

## 📑 目錄

- [功能](#-功能)
- [安裝](#-安裝)
- [快速開始](#-快速開始)
- [從舊版升級](#-從舊版升級)
- [資料夾結構](#-資料夾結構)
- [語言](#-語言)
- [授權與致謝](#-授權與致謝)
- [作者](#-作者)

## ✨ 功能

### 🎨 著色器

| 功能 | 說明 |
|---|---|
| **接觸陰影** Contact Shadow | 依光源方向在角色身上產生貼近的陰影，邊界可著色，並可用遮罩限制範圍 |
| **遮蔽** Occlusion | 讓凹陷與貼合處變暗，增加立體感。四種方式（SSAO、柔和 SSAO、GTAO、Ray March），並有半透明陰影門檻 |
| **深度輪廓光** Depth Rim Light | 依畫面真實的前景／背景深度差產生俐落的輪廓光 |
| **部位細節** Part Detail | 皮膚、布料纖維、黑絲、絲綢、針織、皮革、金屬刮痕、頭髮流線或自備法線貼圖的細節與專屬高光，並支援透明漆／濕潤與透膚丹數感 |
| **埋入** Uzumore | 鏡頭進入網格內部時，把頂點推回鏡頭前方，避免看穿 |
| **僅自己可見** Local Only | lilMCR 的效果只在自己的畫面顯示，其他玩家看到的是一般 lilToon |
| **僅 PCSS 模式** | 只用 1 盞 PCSS 聚光燈（維持 `Poor` 等級）。以 `_MCR_NO_DEPTH_FX` 在編譯時拿掉深度採樣，也不建立深度光源 |
| **自適應畫質** | 依角色在畫面中的佔比自動調整陰影與遮蔽品質 |

支援 lilToon 所有變體：不透明、Cutout、透明、Fur、Gem、Outline、Lite、Multi 等。

### 🧰 工具

全部位在 Unity 上方選單的 **`Macaron`**。
工具加到角色上的物件，會統一收在角色底下的 **`lilMCR/`** 物件裡。

| 工具 | 選單 | 說明 |
|---|---|---|
| **角色轉換** | `Macaron/lilMCR/Avatar Converter` | 放入角色，選擇**完整模式**或**僅 PCSS**，一鍵轉換 lilToon 材質。原始材質不會被修改 |
| **批次設定** | `Macaron/lilMCR/Batch Settings` | 一次調整整個角色、資料夾或專案的 lilMCR／lilToon 材質 |
| **Light Adjuster** | `Macaron/Light Adjuster` | 在 VRChat 選單（`lilMCR 光照`）調整亮度、色溫、飽和度與光源方向，並可開關 lilMCR |
| **World Shadow** | `Macaron/World Shadow` | 本地與遠端的世界落影設定 |
| **Mask Generator** | `Macaron/Mask Generator` | 直接在 UV 上繪製遮罩貼圖，不更動網格與原貼圖 |
| **Color Changer** 🆕 | `Macaron/Color Changer` | 衣裝、頭髮、眼睛一鍵換色，可即時預覽與收藏色票。支援 NDMF 非破壞性建置或烘焙匯出 |
| **Sheer Hair** 🆕 | `Macaron/Sheer Hair` | 讓眼睛、眉毛透過瀏海，並只在臉上產生瀏海假影（NDMF 非破壞性） |
| **Neck Seam** 🆕 | `Macaron/Neck Seam` | 沿頭身接縫自然銜接顏色、法線、材質與骨骼權重 |

### 🧩 附加元件

| 資料夾 | 說明 |
|---|---|
| **lilMCR PCSS** | 專用聚光燈的 PCSS 軟陰影。可切換 PCF（輕量）、半影著色、對原版 lilToon 材質一鍵套用僅 PCSS，以及不產生陰影的遮罩。選單：`Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | 只有在同步參數超過 VRChat 256 bit 上限時才用 NDMF 壓縮，沒超過就完全不動。選單：`Macaron/Param Compressor` |
| **Color Changer／Sheer Hair／Neck Seam** | 獨立模組，可個別保留或刪除，不影響主著色器 |

> [!TIP]
> 每個附加元件與工具模組都是獨立資料夾，不需要的可以直接刪除。

## 📦 安裝

**需求**

| 套件 | 必要 | 用途 |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | 基礎著色器 |
| VRChat SDK（Avatars） | ✅ | 角色上傳、選單 |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | Light Adjuster 與 World Shadow 的遊戲內選單 |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | Param Compressor、非破壞性 Color Changer、Sheer Hair |

**步驟**

1. 先在專案裡安裝 lilToon。
2. 從 [Releases](https://github.com/IROHAuwu/lilMCR/releases) 下載 `.unitypackage` 並匯入。
   或把本儲存庫的 `Assets/!Macaron_edit` 資料夾複製到專案的 `Assets/` 底下。

## 🚀 快速開始

1. 開啟 `Macaron > lilMCR > Avatar Converter`。
2. 把角色拖進視窗，選擇**完整模式**或**僅 PCSS**。
3. 按下轉換。之後可用 `Batch Settings` 或 `lilMCR PCSS` 微調。

產生的資產會放在 `Assets/lilMCR/`（`ConvertedMaterials`、`Generated`、`ColorChanger`、`NeckSeam`）。舊版 `Assets/liltoon_MCR_*` 路徑仍可讀取與還原。

## 🔄 從舊版升級

可以直接把 v1.7.0 匯入覆蓋 **v1.6.x** 或 **lilMCR All Tool v1.0.x**。

用舊版設定過的角色，lilMCR 物件可能還散落在角色根目錄。打開**角色轉換**，選擇角色後按下**整理舊版物件至 lilMCR/ 資料夾**，就會一次收進同一個地方。

<div align="center">
<img src=".github/assets/hierarchy_before_after.png" alt="整理前後的 Hierarchy" width="80%">
</div>

> [!NOTE]
> 如果你自己的動畫有用到要搬移的物件，搬移前會先跳出清單讓你確認。整理後也可以用 Ctrl+Z 復原。

## 📁 資料夾結構

```
Assets/!Macaron_edit/
├─ lilMCR/                  主著色器、Inspector、轉換器、批次設定、World Shadow、Light Adjuster
├─ lilMCR_PCSS/             PCSS 軟陰影附加元件
├─ lilMCR_ParamCompressor/  NDMF 參數壓縮
├─ lilMCR_MaskGenerator/    UV 遮罩產生器
├─ lilMCR_ColorChanger/     衣裝／頭髮／眼睛換色工具
├─ lilMCR_SheerHair/        透髮與瀏海假影（NDMF）
└─ lilMCR_NeckSeam/         頭身接縫銜接工具
```

## 🌐 語言

所有工具介面皆支援 **English、繁體中文、日本語、한국어**，並跟隨 lilToon Inspector 的語言設定。

## 📜 授權與致謝

- **lilToon** — lilxyzw。授權見 [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt)
- **UzumoreShader** — sigmal00（MIT）。埋入功能參考其構想，實作為 lilMCR 自行撰寫
- **ND Parameter Compressor** — sakuraimikoto33（MIT），其基礎為 Laura's Param Compressor（MIT）

完整的第三方聲明見各資料夾內的 `THIRD_PARTY_NOTICES.txt`。

## 👤 作者

<a href="https://github.com/IROHAuwu"><img src="https://github.com/IROHAuwu.png" width="64" alt="IROHAuwu" style="border-radius:50%"></a>

**Macaron_uwu**（[@IROHAuwu](https://github.com/IROHAuwu)）

<div align="center">
<sub>Made with 💜 for VRChat avatars</sub>
</div>
