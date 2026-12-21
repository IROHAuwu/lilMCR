<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v2.2.1-827ae0?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![docs](https://img.shields.io/badge/Docs_%26_Lab-WebGL2_Live-22233a?style=for-the-badge&logoColor=b9b2ee)](https://irohauwu.github.io/lilMCR/)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-646b94?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-5f58c4?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-161824?style=for-the-badge&logo=unity&logoColor=b9b2ee)](https://unity.com/)

[English](README.md) · **繁體中文** · [日本語](README.ja.md)

<br>

[**互動式文件**](https://irohauwu.github.io/lilMCR/) &nbsp;·&nbsp; [**3D WebGL2 體驗室**](https://irohauwu.github.io/lilMCR/#lab) &nbsp;·&nbsp; [**更新履歷**](https://irohauwu.github.io/lilMCR/#changelog) &nbsp;·&nbsp; [**Releases**](https://github.com/IROHAuwu/lilMCR/releases)

</div>

---

**lilMCR** 是專為 [lilToon](https://github.com/lilxyzw/lilToon) 2.x 打造的模組化自訂著色器與非破壞角色工具組。
在完整保留 lilToon 外觀與設定的前提下，加上深度接觸陰影、遮蔽、深度輪廓光、PCSS 軟陰影、世界落影、即時按壓凹陷與非破壞骨架體型調整，並將所有改模工具整合於 Unity 的 **`Macaron`** 選單。

<table>
<tr>
<td align="center" width="25%"><b>陰影與深度</b><br><sub>接觸陰影・遮蔽<br>Photo 品質・深度輪廓光</sub></td>
<td align="center" width="25%"><b>Body Studio</b> <sup>NEW</sup><br><sub>非破壞骨架體型調整<br>防穿模・0 bit 切換</sub></td>
<td align="center" width="25%"><b>Skin Press・PCSS</b><br><sub>VRChat Contacts 凹陷<br>僅 PCSS（1 盞燈）</sub></td>
<td align="center" width="25%"><b>角色工具</b><br><sub>Menu Studio・Face Fix<br>Photo Craft・Mesh Editor…</sub></td>
</tr>
</table>

> [!NOTE]
> 不必開啟 Unity，也能直接在瀏覽器透過 [**WebGL2 即時體驗室**](https://irohauwu.github.io/lilMCR/#lab) 預覽 lilMCR 的各項著色器效果。

## ✦ v2.2.1 · Body Studio 與 MA Floor Adjuster 相容性修正

- Body Studio 完成自動貼地與手動高度調整後，會再加上 **MA Floor Adjuster** 原本的高度偏移。即使將調整器掛在腳骨下，也不會重複計算腿長變化，角色根物件與調整器的本地位置都會保留。
- 預覽會跟著調整器的高度更新。若同時啟用多個地板物件，MA 會略過調整，Body Studio 也會顯示警告。請只啟用一個地板物件。

## ✦ v2.2.0 重點更新

- **Skin Press GPU 接觸細分與解析法線** — 硬體 GPU 細分（`Hull`/`Domain`）支援鏡頭距離 LOD、接觸區域局部加密與解析表面法線，並與 `lilMCR PCSS` 細分管線完全同步（需 `VRChat SDK 3.10.6+`）。
- **Body Studio 專業求解器與診斷報表（`lilMCR_BodyStudio`）** — Active-Set PCG 多層衣物防穿模求解搭配 Kabsch 剛體孤島保留（鈕扣／扣環／背帶）、GPU 間隙與邊應變熱力圖、5 項真實圍度量測與反求（cm）、靜態 Constraint／Contact／SPS 半徑保護、斜向骨骼縮放，以及 JSON 診斷報告匯出。
- **陰影、色調映射與參數壓縮** — 新增接觸陰影方向與角度控制、World Shadow 深度精度同步、簡化 GT7 ICtCp 色調映射（`mcr_gt7_tone.hlsl`），並改善 `lilMCR Param Compressor` 的 256 bit 子集壓縮與階梯滑桿保護。
- **跨模組穩定性強化** — 修復 `Menu Studio`（獨立複製子選單、即時 Radial／Cycle 快照）、`Mesh Editor`（跨衣裝鏡像骨骼範圍隔離、混合拓撲防護、GUID 核對 Undo）、`Face Fix`（加權 Bézier 與普通表情 Clip 防護）、`Eye AO Guard`（停用 `SkinnedMeshRenderer` 同步停用）、`UV Mask`（就地修改網格拓撲自動重載）、`Edge Fade`／`Color Changer`（逐軸 wrap mode 與外部修改防護）、`Sheer Hair`（縮放角色選取修正）以及 `PCSS-Only` 動畫材質同步。

## ✦ 目錄

- [功能](#-功能)
- [安裝](#-安裝)
- [快速開始](#-快速開始)
- [資料夾結構](#-資料夾結構)
- [語言](#-語言)
- [授權與致謝](#-授權與致謝)
- [作者](#-作者)

## ✦ 功能

### 著色器

| 功能 | 說明 |
|---|---|
| **接觸陰影** Contact Shadow | 依光源方向在角色身上產生貼合陰影，支援邊界著色與遮罩範圍控制 |
| **遮蔽** Occlusion | 讓凹陷與貼合處變暗，增加立體感。四種方式（`SSAO`、`柔和 SSAO`、`GTAO`、`Ray March`）、**Photo** 品質層級、65% 雙邊四像素濾波與半透明陰影門檻。GTAO 預設減少每方向步數（約快 1.3～1.5 倍且顆粒相同）；勾選「完整步數」可恢復原版精度 |
| **深度輪廓光** Depth Rim Light | 依畫面真實前景／背景深度差產生俐落輪廓光 |
| **Skin Press（肌膚按壓凹陷）** | 透過 VRChat Contacts 即時偵測手指、手掌或自訂 `MCR_Indent` 接觸，產生平滑表面凹陷、薄片背面防穿透、凹陷泛紅、立體微陰影與乾淨手部暗影；支援在 **Batch Settings（統一設定）** 一鍵加入、自動連動 `lilMCR` 總開關、即時 2D 剖面視覺預覽圖、4 種預設風格、網格與個別材質球勾選、烘焙 `UV6` 平滑法線與避免自己雙手互壓 |
| **部位細節** Part Detail | 皮膚、布料纖維、黑絲、絲綢、針織、皮革、金屬刮痕、頭髮流線或自備法線貼圖的細節與專屬高光，並支援透明漆／濕潤與透膚丹數感 |
| **埋入** Uzumore | 鏡頭進入網格內部時，把頂點推回鏡頭前方，避免看穿 |
| **僅自己可見** Local Only | lilMCR 的效果只在自己畫面顯示，其他玩家看到一般 lilToon |
| **僅 PCSS 模式** | 只用 1 盞 PCSS 聚光燈（維持 `Poor` 等級）。以 `_MCR_NO_DEPTH_FX` 在編譯時移除深度採樣，也不建立深度光源 |
| **自適應畫質** | 依角色在畫面中的佔比自動調整陰影與遮蔽品質 |

Skin Press（肌膚按壓凹陷）支援除 Lite 與 FakeShadow 之外的所有 lilToon 變體（`Opaque`、`Cutout`、`Transparent`、`Outline`、`Fur`、`Refraction`、`Overlay`、`Multi`、`PCSS`）。標準 lilMCR 深度與細節功能支援 lilToon 所有變體。

### 工具（`Macaron/` 底下共 15 個模組）

工具加到角色上的物件與 Modular Avatar 選單項目，統一收納在單一 **`lilMCR/`** 容器與統一的 **`lilMCR`** VRChat 主選單（`lilMCR 總開關`、`lilMCR 光照`、`世界落影`）。Skin Press 共用單一總開關，**不額外佔用任何同步參數（0 bit）**。

| 工具 | 選單 | 說明 |
|---|---|---|
| **角色轉換** | `Macaron/lilMCR/Avatar Converter 変換` | 放入角色，選擇**完整模式**或**僅 PCSS**，不更動原始材質一鍵轉換 |
| **批次設定** | `Macaron/lilMCR/Batch Settings 一括設定` | 一次調整整個角色、資料夾或專案的 lilMCR／lilToon 材質；內建一鍵加入 **Skin Press**、即時剖面視覺圖與測試手控制 |
| **Light Adjuster** | `Macaron/Light Adjuster 光調整` | 在統一的 **`lilMCR`** VRChat 選單調整亮度、色溫、飽和度與光源方向 |
| **World Shadow** | `Macaron/World Shadow ワールド影` | 在統一的 **`lilMCR`** VRChat 選單建立 PC 本地與遠端世界落影 |
| **Mask Generator** | `Macaron/Mask Generator マスク生成` | 直接在 UV 上繪製遮罩貼圖（含肌膚按壓遮罩），不更動網格與原貼圖，支援命名收藏庫 |
| **Skin Press（肌膚按壓凹陷）** | `Macaron/Skin Press 肌のへこみ` | 設定 VRChat Contacts 按壓凹陷（`lilMCR/lilMCR_SkinPress`），支援自選網格／材質球、Edit／Play 一體化測試手、AAO 合併追蹤、NDMF（AAO 後）Receiver 自動建立與 `UV6` 平滑法線烘焙 |
| **Body Studio（體型調整）** <sup>NEW</sup> | `Macaron/Body Studio 体型調整` | 非破壞 Humanoid 骨架比例調整器：主／細小部位、2D 正面／側面預覽與部位標記、11 種頭身比／16 種動漫體型／JSON 預設庫、多層衣物防穿模求解器、`AnimationMode` 動作預覽、接地／ViewPosition／PhysBone／MA Scale 保護與選配 0 bit 遊戲內切換（最多 8 組） |
| **Face Fix** | `Macaron/Face Fix 顔のシェイプ修正` | NDMF 非破壞性眼瞼與嘴部 BlendShape 修復，讓改臉設定在表情切換與面捕時維持對齊 |
| **Menu Studio** | `Macaron/Menu Studio メニュー編集` | 視覺化 8 格 VRChat 表情選單編輯器，支援 Scene 即時預覽、Fast Load、VRCFury／SPS 與 lilycalInventory（開關、FX 層、圓盤、2D 搖桿、循環鈕、快照、置中標題） |
| **Mesh Editor（網格編輯器）** | `Macaron/Mesh Editor メッシュ編集` | 在 UV 畫布或 Scene 視窗選取三角面（雙向高亮），執行刪除、分離、反轉法線或左右鏡像，完整保留骨骼、BlendShape 與動態骨骼，並支援一鍵還原 |
| **Color Changer** | `Macaron/Color Changer 色替え` | 衣裝、頭髮、眼睛一鍵換色，支援即時預覽、色票收藏、NDMF 非破壞建置或烘焙匯出 |
| **Sheer Hair** | `Macaron/Sheer Hair 前髪の透け・疑似影` | 讓眼睛、眉毛透過瀏海，並只在臉上產生瀏海假影（NDMF 非破壞）。支援 UV 選取範圍命名保存 |
| **Eye AO Guard** | `Macaron/Eye AO Guard 白目のAO対策` | 在眼白前方建立僅寫入深度的眼蓋網格，避免螢幕空間 AO 使眼白發黑 |
| **Edge Fade** | `Macaron/Edge Fade 眉・アイラインのぼかし` | 柔化眉毛與眼線硬邊，支援即時預覽與烘焙匯出 |
| **Neck Seam** | `Macaron/Neck Seam 首のつなぎ目` | 沿頭身接縫自然銜接顏色、法線、材質與骨骼權重 |
| **Photo Craft** | `Macaron/Photo Craft テクスチャ編集` | 編輯與繪製 8-bit RGB PSD／圖層，即時預覽角色，可分別儲存 PNG／草稿或合併烘焙至 lilToon 主色 1～3（僅限編輯器） |

### 附加元件

| 模組 | 說明 |
|---|---|
| **lilMCR PCSS** | 專用聚光燈的 PCSS 軟陰影，支援 PCF（輕量）、半影著色、對原版 lilToon 一鍵套用僅 PCSS、硬體比較濾波（約快 1.4～1.9 倍）與反轉不投影遮罩（`_MCR_NO_CASTER_MASK`）。選單：`Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | 只有在同步參數超過 VRChat 256 bit 上限時才用 NDMF 壓縮。選單：`Macaron/Param Compressor パラメータ圧縮` |
| **Body Studio** <sup>NEW</sup> | 獨立的非破壞骨架比例調整與衣物防穿模模組（`lilMCR_BodyStudio`）。選單：`Macaron/Body Studio 体型調整` |
| **Skin Press／Mesh Editor** | 獨立的 Contacts 按壓凹陷（`lilMCR_Indent`）與 UV／Scene 網格編輯（`lilMCR_MeshEditor`）模組 |
| **Color Changer／Sheer Hair／Neck Seam** | 獨立模組，可個別保留或刪除，不影響主著色器 |

> [!TIP]
> 每個附加元件與工具模組皆位於 `Assets/!Macaron_edit/` 下的獨立資料夾，不需要的可以直接刪除。

## ✦ 安裝

**需求**

| 套件 | 必要 | 用途 |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | 基礎著色器 |
| VRChat SDK（Avatars） | ✅ | 角色上傳、選單、Contacts（Skin Press 需 **3.10.6 以上**） |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | **Body Studio**（即時預覽與建置必須）、Param Compressor、Skin Press、非破壞 Color Changer、Sheer Hair、Eye AO Guard、Face Fix；**Menu Studio** 需 **1.0.0 以上** |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | 統一 `lilMCR` 遊戲內選單、**Body Studio** 選配遊戲內體型切換；**Menu Studio** 需 **1.10.0 以上** |

**步驟**

1. 先在 Unity 2022.3 專案中安裝 **lilToon 2.x**。
2. 從 [Releases](https://github.com/IROHAuwu/lilMCR/releases) 下載 `.unitypackage` 並匯入，或將本儲存庫的 `Assets/!Macaron_edit` 資料夾複製到專案的 `Assets/` 底下。

## ✦ 快速開始

1. 開啟 `Macaron > lilMCR > Avatar Converter 変換`。
2. 拖入角色，選擇**完整模式**或**僅 PCSS**並按下轉換。
3. 之後可依需求使用 **批次設定**、**lilMCR PCSS**、**Body Studio**、**Skin Press** 或 **Mesh Editor** 微調。

產生的資產會放在 `Assets/lilMCR/`（`ConvertedMaterials`、`Generated`、`ColorChanger`、`NeckSeam`、`MeshEditor`）。舊版 `Assets/liltoon_MCR_*` 路徑仍可讀取與還原。

**Photo Craft：**選取場景角色、Renderer 與材質即可即時預覽。可使用「分別儲存」保留 PNG 與可再編輯的草稿，或對支援的材質使用「合成至主色 1」。分層編輯以 8-bit RGB PSD 為主，Photoshop 文字與智慧型物件等專用可編輯元素並非完整支援。支援繁中與日文。

## ✦ 資料夾結構

```text
Assets/!Macaron_edit/
├─ lilMCR/                  主著色器、Inspector、轉換器、批次設定、World Shadow、Light Adjuster、Shader Stripper
├─ lilMCR_PCSS/             PCSS 軟陰影附加元件
├─ lilMCR_ParamCompressor/  NDMF 參數壓縮
├─ lilMCR_MaskGenerator/    UV 遮罩產生器
├─ lilMCR_Indent/           Skin Press 按壓凹陷、預覽、AAO 追蹤與 NDMF 平滑法線烘焙
├─ lilMCR_BodyStudio/       Body Studio 非破壞體型調整、衣物防穿模與動作預覽（NDMF）
├─ lilMCR_MeshEditor/       互動式 UV／Scene 網格編輯器（刪除／分離／反轉法線／左右鏡像）
├─ lilMCR_ColorChanger/     衣裝／頭髮／眼睛換色工具
├─ lilMCR_SheerHair/        透髮與瀏海假影（NDMF）
├─ lilMCR_EyeAOCap/         眼白 AO 深度遮罩（NDMF）
├─ lilMCR_EdgeFade/         眉毛／眼線邊緣柔化
├─ lilMCR_FaceFix/          非破壞性眼瞼／嘴部 BlendShape 修復（NDMF）
├─ lilMCR_MenuStudio/       視覺化 VRChat 表情選單編輯與預覽（MA + NDMF）
├─ lilMCR_PhotoCraft/       PSD 與主色 1～3 貼圖編輯器
└─ lilMCR_NeckSeam/         頭身接縫銜接工具
```

## ✦ 語言

除 Photo Craft 外，所有工具介面（包含 **Body Studio**）皆支援 **English、繁體中文、日本語、한국어**，並跟隨 lilToon Inspector 的語言設定；Photo Craft 提供 **繁體中文與日本語** 介面。

## ✦ 授權與致謝

- **lilToon** — lilxyzw。授權見 [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt)
- **UzumoreShader** — sigmal00（MIT）。埋入功能參考其構想，實作為 lilMCR 自行撰寫
- **ND Parameter Compressor** — sakuraimikoto33（MIT），其基礎為 Laura's Param Compressor（MIT）
- **PhotoCraft** v0.24.6 由 ArtCraft Team 與貢獻者製作（採 MIT 授權），另包含 Lucide／Feather 圖示。詳見 [Photo Craft 第三方授權](Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/ThirdPartyNotices.txt)。
- **GT7 Tone Mapping** — Polyphony Digital Inc.（MIT），改編應用於 [`mcr_gt7_tone.hlsl`](Assets/!Macaron_edit/lilMCR/mcr_gt7_tone.hlsl)
- **UnityPCSS** — Lucas Norr / TheMasonX（MIT 參考），詳見 [`lilMCR_PCSS/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR_PCSS/THIRD_PARTY_NOTICES.txt)
- **OKLab** — Björn Ottosson（MIT），詳見 [`lilMCR_ColorChanger/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR_ColorChanger/THIRD_PARTY_NOTICES.txt)
- **細節貼圖** 取自 Poly Haven 與 ambientCG（CC0 1.0），詳見 [`lilMCR/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR/THIRD_PARTY_NOTICES.txt)

完整的第三方聲明見各資料夾內的 `THIRD_PARTY_NOTICES.txt`。

## ✦ 作者

**Macaron_uwu**（[@IROHAuwu](https://github.com/IROHAuwu)）

<div align="center">
<sub>✦ Crafted for VRChat avatars · <a href="https://irohauwu.github.io/lilMCR/">irohauwu.github.io/lilMCR</a> ✦</sub>
</div>
