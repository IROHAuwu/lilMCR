<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v2.1.0-ff8fab?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-8ecae6?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-b8a1ff?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-555?style=for-the-badge&logo=unity)](https://unity.com/)

[English](README.md) · [繁體中文](README.zh-TW.md) · **日本語**

</div>

---

lilMCR は [lilToon](https://github.com/lilxyzw/lilToon) 2.x 用のカスタムシェーダー＆アバターツール集です。
lilToon の見た目と設定はそのままに、接触影・オクルージョン・深度リムライト・接触凹み・部位ディテール・ライト調整・PCSS ソフトシャドウ、そして非破壊のアバターツールを追加します。

<table>
<tr>
<td align="center">🌗<br><b>影と深度</b><br><sub>接触影・オクルージョン・深度リム</sub></td>
<td align="center">🤏<br><b>接触凹み</b><br><sub>Contacts によるリアルタイム凹み・接触影</sub></td>
<td align="center">💡<br><b>PCSS ソフトシャドウ</b><br><sub>PCSS のみモード：1 ライト・深度負荷ゼロ</sub></td>
<td align="center">🛠️<br><b>アバターツール</b><br><sub>Color Changer・Sheer Hair・Neck Seam…</sub></td>
</tr>
</table>

## 📑 目次

- [機能](#-機能)
- [導入方法](#-導入方法)
- [クイックスタート](#-クイックスタート)
- [フォルダ構成](#-フォルダ構成)
- [対応言語](#-対応言語)
- [ライセンス・クレジット](#-ライセンスクレジット)
- [作者](#-作者)

## ✨ 機能

### 🎨 シェーダー

| 機能 | 説明 |
|---|---|
| **接触影** Contact Shadow | ライト方向に沿ってアバターに落ちる密着した影。境界の着色に対応し、マスクで範囲を限定できます |
| **オクルージョン** Occlusion | くぼみや面の接する部分を暗くして立体感を出します。4 方式（SSAO・ソフト SSAO・GTAO・Ray March）と半透明用の影しきい値つき。GTAO は既定でステップ数を減らして約 1.3～1.5 倍高速（粒状感は同じ）、「フルステップ」で従来の精度に戻せます |
| **深度リムライト** Depth Rim Light | 画面上の実際の前景／背景の深度差から、くっきりした輪郭光を出します |
| **Skin Press（肌のへこみ）** 🆕 | VRChat Contacts で指・手のひら・カスタム `MCR_Indent` の接触を検出し、薄面貫通防止つきの滑らかな凹み・押圧の赤み・立体陰影・クリアな手の影をリアルタイム描画します。**一括設定（Batch Settings）** からのワンクリック導入、`lilMCR` マスタースイッチへの自動連動、リアルタイム断面ビジュアル図、4 種類のプリセット、メッシュ別の対象マテリアル選択、`UV6` スムース法線ベイク、自分の手同士の潰れ防止に対応 |
| **部位ディテール** Part Detail | 肌・布の繊維・ストッキング・シルク・ニット・レザー・ヘアライン金属・髪の流れ、または自前のノーマルマップのディテールと専用ハイライト。クリアコート／濡れ、透け感（デニール）にも対応 |
| **埋もれ** Uzumore | カメラがメッシュの中に入ったとき、頂点をカメラの手前に押し戻して中が見えないようにします |
| **自分だけに表示** Local Only | lilMCR の効果は自分の画面だけに表示され、他のプレイヤーには通常の lilToon として見えます |
| **PCSS のみモード** | PCSS 用スポットライト 1 つだけ（`Poor` ランクを維持）。`_MCR_NO_DEPTH_FX` で深度サンプリングをコンパイル時に除外し、深度ライトも作りません |
| **画面占有率に応じた画質** | アバターが画面に占める大きさに合わせて、影とオクルージョンの品質を自動調整します |

Skin Press（肌のへこみ）は Lite と FakeShadow を除く主要バリアント（Opaque・Cutout・Transparent・Outline・Fur・Refraction・Overlay・Multi・PCSS）に対応します。標準の lilMCR 深度・ディテール機能は全バリアントに対応しています。

### 🧰 ツール

すべて Unity メニューバーの **`Macaron`** にあります。
ツールがアバターに追加するオブジェクトと Modular Avatar メニュー項目は、アバター直下の **`lilMCR/`** と統合ルートメニュー **`lilMCR`**（`lilMCR オン／オフ`・`lilMCR ライト`・`ワールド影`）にまとめられます。Skin Press は単一の `lilMCR オン／オフ` マスタースイッチを共有し、追加の同期パラメータを消費しません。

| ツール | メニュー | 説明 |
|---|---|---|
| **アバター変換** | `Macaron/lilMCR/Avatar Converter 変換` | アバターを入れて**フルモード**か **PCSS のみ**を選び、ワンクリックで lilToon マテリアルを変換。元のマテリアルは変更しません |
| **一括設定** | `Macaron/lilMCR/Batch Settings 一括設定` | アバター・フォルダ・プロジェクト全体の lilMCR／lilToon マテリアルをまとめて編集。**Skin Press** のワンクリック導入・断面ビジュアル図・疑似ハンド／テストハンド操作もこの統合画面で完結します |
| **Light Adjuster** | `Macaron/Light Adjuster 光調整` | 統合 VRChat メニュー **`lilMCR`**（`lilMCR ライト` ＋ `lilMCR オン／オフ`）から明るさ・色温度・彩度・ライト方向を調整 |
| **World Shadow** | `Macaron/World Shadow ワールド影` | 統合 VRChat メニュー **`lilMCR`**（`ワールド影`）にローカル／リモートのワールド影をセットアップ |
| **Mask Generator** | `Macaron/Mask Generator マスク生成` | メッシュや元テクスチャに触れず、UV 上に直接マスク（Skin Press マスク含む）を描けます。名前を付けて保存し、一覧からワンクリックで適用・編集・削除できます |
| **Skin Press（肌のへこみ）** 🆕 | `Macaron/Skin Press 肌のへこみ` | VRChat Contacts による肌のへこみ（`lilMCR/lilMCR_SkinPress`）を設定。メッシュ別マテリアル選択、Edit Mode・Play Mode 両対応の統合テストハンド（手のひら＋5 本指）、NDMF（AAO 後）Receiver 自動生成と `UV6` スムース法線／手ウェイトベイクに対応 |
| **Mesh Editor（メッシュ編集）** 🆕 | `Macaron/Mesh Editor メッシュ編集` | UV キャンバスまたは Scene ビューでメッシュ三角形を選択（双方向ハイライト対応）し、削除・同階層への分離・法線反転・左右ミラーを実行。ボーン・BlendShape・VRCPhysBone を維持し、ワンクリックで元のメッシュアセットへの復元にも対応します |
| **Color Changer** | `Macaron/Color Changer 色替え` | 衣装・髪・目をワンクリックで色替え。ライブプレビューとパレット保存つき。NDMF で非破壊、またはベイクして書き出し |
| **Sheer Hair** | `Macaron/Sheer Hair 前髪の透け・疑似影` | 前髪越しに目と眉を透かし、顔にだけ落ちるフェイクシャドウを追加（NDMF・非破壊）。UV 選択範囲を名前付きで保存し、ワンクリックで再適用できます |
| **Eye AO Guard** | `Macaron/Eye AO Guard 白目のAO対策` | 深度のみの目元カバーメッシュ（別オブジェクト／サブメッシュ）を追加し、スクリーンスペース AO による白目の黒ずみを防ぎます |
| **Edge Fade** | `Macaron/Edge Fade 眉・アイラインのぼかし` | 眉やアイラインの硬い境界をぼかし、リアルタイムプレビューとベイク書き出しに対応します |
| **Face Fix** 🆕 | `Macaron/Face Fix 顔のシェイプ修正` | NDMF による非破壊のまぶた・口元 BlendShape 修復。表情やフェイストラッキング使用時も顔編集のズレを防ぎます |
| **Menu Studio** 🆕 | `Macaron/Menu Studio メニュー編集` | ビジュアル VRChat Expression Menu エディター。Scene ライブプレビュー（トグル・FX レイヤー・Radial・2D スティック・サイクル・スナップショット・中央タイトル）に対応 |
| **Neck Seam** | `Macaron/Neck Seam 首のつなぎ目` | 頭と体の首のつなぎ目の色・法線・マテリアル・ボーンウェイトをなじませます |
| **Photo Craft** 🆕 | `Macaron/Photo Craft テクスチャ編集` | PSD・画像レイヤーを編集し、アバター上で即時プレビュー。lilToon のメインカラー 1～3 を個別保存または統合できます。Unity エディター専用 |

### 🧩 アドオン

| フォルダ | 説明 |
|---|---|
| **lilMCR PCSS** | 専用スポットライトによる PCSS ソフトシャドウ。PCF（軽量）モード、半影の色付け、通常の lilToon マテリアルへのワンクリック PCSS のみ適用、影を落とさないマスクに対応。ハードウェア比較フィルタでソフトシャドウが約 1.4～1.9 倍高速。メニュー：`Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | 同期パラメータが VRChat の 256 bit 上限を超えたときだけ NDMF で圧縮し、超えなければ何も変更しません。メニュー：`Macaron/Param Compressor パラメータ圧縮` |
| **Skin Press** 🆕 | リアルタイム VRChat Contacts 肌のへこみ変形＆ NDMF `UV6` スムース法線ベイクモジュール（`lilMCR_Indent`）。メニュー：`Macaron/Skin Press 肌のへこみ` |
| **Mesh Editor** 🆕 | UV＆Scene ビュー対応のインタラクティブメッシュ編集ツール（削除・分離・法線反転・左右ミラー、`lilMCR_MeshEditor`）。メニュー：`Macaron/Mesh Editor メッシュ編集` |
| **Color Changer／Sheer Hair／Neck Seam** | 独立したモジュール。個別に残したり削除したりしても本体シェーダーに影響しません |

> [!TIP]
> アドオンとツールはそれぞれ独立したフォルダです。不要なものはフォルダごと削除できます。

## 📦 導入方法

**必要なもの**

| パッケージ | 必須 | 用途 |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | ベースシェーダー |
| VRChat SDK（Avatars） | ✅ | アバターのアップロード、メニュー、Contacts。Skin Press は **3.10.6 以降**が必要（Material Contacts） |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | 統合 `lilMCR` ゲーム内メニュー（Light Adjuster・World Shadow・Skin Press マスタースイッチ）。**Menu Studio** は **1.10.0 以降**が必要 |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | Param Compressor、Skin Press、非破壊の Color Changer、Sheer Hair、Eye AO Guard、Face Fix。**Menu Studio** は **1.0.0 以降**が必要 |

**手順**

1. プロジェクトに lilToon を導入します。
2. [Releases](https://github.com/IROHAuwu/lilMCR/releases) から `.unitypackage` をダウンロードしてインポートします。
   または、このリポジトリの `Assets/!Macaron_edit` フォルダをプロジェクトの `Assets/` にコピーします。

## 🚀 クイックスタート

1. `Macaron > lilMCR > Avatar Converter 変換` を開きます。
2. アバターをウィンドウにドラッグし、**フルモード**か **PCSS のみ**を選びます。
3. 変換を押します。あとは `一括設定` や `lilMCR PCSS`、`Skin Press`、`Mesh Editor` で微調整できます。

生成されたアセットは `Assets/lilMCR/`（`ConvertedMaterials`・`Generated`・`ColorChanger`・`NeckSeam`・`MeshEditor`）に保存されます。旧バージョンの `Assets/liltoon_MCR_*` も引き続き読み込み・復元できます。

**Photo Craft：**シーン内のアバター、Renderer、マテリアルを選んで編集します。プレビューは即時反映されます。「個別に保存」で PNG と編集データを残し、対応マテリアルでは「メイン1に統合」も選択できます。レイヤー編集は 8-bit RGB PSD が対象で、テキストやスマートオブジェクトなど Photoshop 固有の編集要素には完全対応していません。日本語・繁体字中国語対応。

## 📁 フォルダ構成

```
Assets/!Macaron_edit/
├─ lilMCR/                  本体シェーダー、インスペクター、変換、一括設定、World Shadow、Light Adjuster
├─ lilMCR_PCSS/             PCSS ソフトシャドウ アドオン
├─ lilMCR_ParamCompressor/  NDMF パラメータ圧縮
├─ lilMCR_MaskGenerator/    UV マスク生成
├─ lilMCR_Indent/           Skin Press 肌のへこみ変形・プレビュー・NDMF スムース法線ベイク
├─ lilMCR_MeshEditor/       UV＆Scene ビュー対応メッシュ編集（削除・分離・法線反転・左右ミラー）
├─ lilMCR_ColorChanger/     衣装・髪・目の色替えツール
├─ lilMCR_SheerHair/        前髪の透け・疑似影（NDMF）
├─ lilMCR_EyeAOCap/         白目の AO 対策用深度カバー（NDMF）
├─ lilMCR_EdgeFade/         眉・アイラインのぼかしツール
├─ lilMCR_FaceFix/          非破壊のまぶた・口元 BlendShape 修復（NDMF）
├─ lilMCR_MenuStudio/       ビジュアル VRChat メニュー編集＆プレビュー（MA + NDMF）
├─ lilMCR_PhotoCraft/       PSD・メインカラー 1～3 のテクスチャ編集
└─ lilMCR_NeckSeam/         首のつなぎ目なじませツール
```

## 🌐 対応言語

Photo Craft を除くすべてのツール UI が **English・繁體中文・日本語・한국어** に対応し、lilToon インスペクターの言語設定に従います。Photo Craft は **繁體中文・日本語** に対応しています。

## 📜 ライセンス・クレジット

- **lilToon** — lilxyzw。ライセンスは [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt) を参照
- **UzumoreShader** — sigmal00（MIT）。埋もれ機能はその考え方を参考にしており、実装は lilMCR 独自のものです
- **ND Parameter Compressor** — sakuraimikoto33（MIT）。Laura's Param Compressor（MIT）がベースです
- **PhotoCraft** v0.24.6（ArtCraft Team とコントリビューター、MIT を選択）、Lucide / Feather アイコン。詳細は [Photo Craft のサードパーティーライセンス](Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/ThirdPartyNotices.txt) を参照してください。

サードパーティの表記は各フォルダの `THIRD_PARTY_NOTICES.txt` にあります。

## 👤 作者

**Macaron_uwu**（[@IROHAuwu](https://github.com/IROHAuwu)）

<div align="center">
<sub>Made with 💜 for VRChat avatars</sub>
</div>
