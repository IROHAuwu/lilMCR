<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v1.7.0-ff8fab?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-8ecae6?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-b8a1ff?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-555?style=for-the-badge&logo=unity)](https://unity.com/)

[English](README.md) · [繁體中文](README.zh-TW.md) · **日本語**

</div>

---

lilMCR は [lilToon](https://github.com/lilxyzw/lilToon) 2.x 用のカスタムシェーダー＆アバターツール集です。
lilToon の見た目と設定はそのままに、接触影・オクルージョン・深度リムライト・部位ディテール・ライト調整・PCSS ソフトシャドウ、そして非破壊のアバターツールを追加します。

<table>
<tr>
<td align="center">🌗<br><b>影と深度</b><br><sub>接触影・オクルージョン・深度リム</sub></td>
<td align="center">🧵<br><b>部位ディテール</b><br><sub>肌・布・シルク・レザー・髪…</sub></td>
<td align="center">💡<br><b>PCSS ソフトシャドウ</b><br><sub>PCSS のみモード：1 ライト・深度負荷ゼロ</sub></td>
<td align="center">🛠️<br><b>アバターツール</b><br><sub>Color Changer・Sheer Hair・Neck Seam…</sub></td>
</tr>
</table>

## 📑 目次

- [機能](#-機能)
- [導入方法](#-導入方法)
- [クイックスタート](#-クイックスタート)
- [旧バージョンからのアップデート](#-旧バージョンからのアップデート)
- [フォルダ構成](#-フォルダ構成)
- [対応言語](#-対応言語)
- [ライセンス・クレジット](#-ライセンスクレジット)
- [作者](#-作者)

## ✨ 機能

### 🎨 シェーダー

| 機能 | 説明 |
|---|---|
| **接触影** Contact Shadow | ライト方向に沿ってアバターに落ちる密着した影。境界の着色に対応し、マスクで範囲を限定できます |
| **オクルージョン** Occlusion | くぼみや面の接する部分を暗くして立体感を出します。4 方式（SSAO・ソフト SSAO・GTAO・Ray March）と半透明用の影しきい値つき |
| **深度リムライト** Depth Rim Light | 画面上の実際の前景／背景の深度差から、くっきりした輪郭光を出します |
| **部位ディテール** Part Detail | 肌・布の繊維・ストッキング・シルク・ニット・レザー・ヘアライン金属・髪の流れ、または自前のノーマルマップのディテールと専用ハイライト。クリアコート／濡れ、透け感（デニール）にも対応 |
| **埋もれ** Uzumore | カメラがメッシュの中に入ったとき、頂点をカメラの手前に押し戻して中が見えないようにします |
| **自分だけに表示** Local Only | lilMCR の効果は自分の画面だけに表示され、他のプレイヤーには通常の lilToon として見えます |
| **PCSS のみモード** | PCSS 用スポットライト 1 つだけ（`Poor` ランクを維持）。`_MCR_NO_DEPTH_FX` で深度サンプリングをコンパイル時に除外し、深度ライトも作りません |
| **画面占有率に応じた画質** | アバターが画面に占める大きさに合わせて、影とオクルージョンの品質を自動調整します |

lilToon の全バリアントに対応：不透明・カットアウト・半透明・ファー・宝石・アウトライン・Lite・Multi など。

### 🧰 ツール

すべて Unity メニューバーの **`Macaron`** にあります。
ツールがアバターに追加するオブジェクトは、アバター直下の **`lilMCR/`** 1 つにまとめられます。

| ツール | メニュー | 説明 |
|---|---|---|
| **アバター変換** | `Macaron/lilMCR/Avatar Converter 変換` | アバターを入れて**フルモード**か **PCSS のみ**を選び、ワンクリックで lilToon マテリアルを変換。元のマテリアルは変更しません |
| **一括設定** | `Macaron/lilMCR/Batch Settings 一括設定` | アバター・フォルダ・プロジェクト全体の lilMCR／lilToon マテリアルをまとめて編集 |
| **Light Adjuster** | `Macaron/Light Adjuster 光調整` | VRChat のメニュー（`lilMCR ライト`）から明るさ・色温度・彩度・ライト方向を調整し、lilMCR のオン／オフも切り替えられます |
| **World Shadow** | `Macaron/World Shadow ワールド影` | ローカル／リモートのワールド影をセットアップ |
| **Mask Generator** | `Macaron/Mask Generator マスク生成` | メッシュや元テクスチャに触れず、UV 上に直接マスクを描けます |
| **Color Changer** 🆕 | `Macaron/Color Changer 色替え` | 衣装・髪・目をワンクリックで色替え。ライブプレビューとパレット保存つき。NDMF で非破壊、またはベイクして書き出し |
| **Sheer Hair** 🆕 | `Macaron/Sheer Hair 前髪の透け・疑似影` | 前髪越しに目と眉を透かし、顔にだけ落ちるフェイクシャドウを追加（NDMF・非破壊） |
| **Neck Seam** 🆕 | `Macaron/Neck Seam 首のつなぎ目` | 頭と体の首のつなぎ目の色・法線・マテリアル・ボーンウェイトをなじませます |

### 🧩 アドオン

| フォルダ | 説明 |
|---|---|
| **lilMCR PCSS** | 専用スポットライトによる PCSS ソフトシャドウ。PCF（軽量）モード、半影の色付け、通常の lilToon マテリアルへのワンクリック PCSS のみ適用、影を落とさないマスクに対応。メニュー：`Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | 同期パラメータが VRChat の 256 bit 上限を超えたときだけ NDMF で圧縮し、超えなければ何も変更しません。メニュー：`Macaron/Param Compressor パラメータ圧縮` |
| **Color Changer／Sheer Hair／Neck Seam** | 独立したモジュール。個別に残したり削除したりしても本体シェーダーに影響しません |

> [!TIP]
> アドオンとツールはそれぞれ独立したフォルダです。不要なものはフォルダごと削除できます。

## 📦 導入方法

**必要なもの**

| パッケージ | 必須 | 用途 |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | ベースシェーダー |
| VRChat SDK（Avatars） | ✅ | アバターのアップロード、メニュー |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | Light Adjuster と World Shadow のゲーム内メニュー |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | Param Compressor、非破壊の Color Changer、Sheer Hair |

**手順**

1. プロジェクトに lilToon を導入します。
2. [Releases](https://github.com/IROHAuwu/lilMCR/releases) から `.unitypackage` をダウンロードしてインポートします。
   または、このリポジトリの `Assets/!Macaron_edit` フォルダをプロジェクトの `Assets/` にコピーします。

## 🚀 クイックスタート

1. `Macaron > lilMCR > Avatar Converter 変換` を開きます。
2. アバターをウィンドウにドラッグし、**フルモード**か **PCSS のみ**を選びます。
3. 変換を押します。あとは `一括設定` や `lilMCR PCSS` で微調整できます。

生成されたアセットは `Assets/lilMCR/`（`ConvertedMaterials`・`Generated`・`ColorChanger`・`NeckSeam`）に保存されます。旧バージョンの `Assets/liltoon_MCR_*` も引き続き読み込み・復元できます。

## 🔄 旧バージョンからのアップデート

v1.7.0 は **v1.6.x** や **lilMCR All Tool v1.0.x** の上にそのままインポートできます。

旧バージョンでセットアップしたアバターは、lilMCR のオブジェクトがアバター直下に散らばっていることがあります。**アバター変換**を開いてアバターを選び、**旧オブジェクトを lilMCR/ フォルダへ整理**を押すと、1 か所にまとめられます。

<div align="center">
<img src=".github/assets/hierarchy_before_after.png" alt="整理前後の Hierarchy" width="80%">
</div>

> [!NOTE]
> 自作のアニメーションが移動対象のオブジェクトを参照している場合は、移動する前に一覧で確認できます。整理は Ctrl+Z で元に戻せます。

## 📁 フォルダ構成

```
Assets/!Macaron_edit/
├─ lilMCR/                  本体シェーダー、インスペクター、変換、一括設定、World Shadow、Light Adjuster
├─ lilMCR_PCSS/             PCSS ソフトシャドウ アドオン
├─ lilMCR_ParamCompressor/  NDMF パラメータ圧縮
├─ lilMCR_MaskGenerator/    UV マスク生成
├─ lilMCR_ColorChanger/     衣装・髪・目の色替えツール
├─ lilMCR_SheerHair/        前髪の透け・疑似影（NDMF）
└─ lilMCR_NeckSeam/         首のつなぎ目なじませツール
```

## 🌐 対応言語

すべてのツール UI が **English・繁體中文・日本語・한국어** に対応し、lilToon インスペクターの言語設定に従います。

## 📜 ライセンス・クレジット

- **lilToon** — lilxyzw。ライセンスは [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt) を参照
- **UzumoreShader** — sigmal00（MIT）。埋もれ機能はその考え方を参考にしており、実装は lilMCR 独自のものです
- **ND Parameter Compressor** — sakuraimikoto33（MIT）。Laura's Param Compressor（MIT）がベースです

サードパーティの表記は各フォルダの `THIRD_PARTY_NOTICES.txt` にあります。

## 👤 作者

<a href="https://github.com/IROHAuwu"><img src="https://github.com/IROHAuwu.png" width="64" alt="IROHAuwu" style="border-radius:50%"></a>

**Macaron_uwu**（[@IROHAuwu](https://github.com/IROHAuwu)）

<div align="center">
<sub>Made with 💜 for VRChat avatars</sub>
</div>
