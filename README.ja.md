<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v2.2.1-827ae0?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![docs](https://img.shields.io/badge/Docs_%26_Lab-WebGL2_Live-22233a?style=for-the-badge&logoColor=b9b2ee)](https://irohauwu.github.io/lilMCR/)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-646b94?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-5f58c4?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-161824?style=for-the-badge&logo=unity&logoColor=b9b2ee)](https://unity.com/)

[English](README.md) · [繁體中文](README.zh-TW.md) · **日本語**

<br>

[**ドキュメント**](https://irohauwu.github.io/lilMCR/) &nbsp;·&nbsp; [**3D WebGL2 体験ラボ**](https://irohauwu.github.io/lilMCR/#lab) &nbsp;·&nbsp; [**更新履歴**](https://irohauwu.github.io/lilMCR/#changelog) &nbsp;·&nbsp; [**Releases**](https://github.com/IROHAuwu/lilMCR/releases)

</div>

---

**lilMCR** は [lilToon](https://github.com/lilxyzw/lilToon) 2.x 向けのカスタムシェーダー＆非破壊アバターツール集です。
lilToon の見た目と操作感をそのままに、深度ベースの接触影・オクルージョン・深度リムライト・PCSS ソフトシャドウ・ワールド影・リアルタイム接触凹み・骨格体型調整など、VRChat 改変に必要なツールを Unity の **`Macaron`** メニューに集約しています。

<table>
<tr>
<td align="center" width="25%"><b>影と深度</b><br><sub>接触影・オクルージョン<br>Photo 品質・深度リム</sub></td>
<td align="center" width="25%"><b>Body Studio</b> <sup>NEW</sup><br><sub>非破壊の骨格体型調整<br>貫通防止・0 bit 切替</sub></td>
<td align="center" width="25%"><b>Skin Press・PCSS</b><br><sub>VRChat Contacts 凹み<br>PCSS のみ（1 ライト）</sub></td>
<td align="center" width="25%"><b>アバターツール</b><br><sub>Menu Studio・Face Fix<br>Photo Craft・Mesh Editor…</sub></td>
</tr>
</table>

> [!NOTE]
> Unity を開かずにブラウザ上でシェーダー機能を試せる [**WebGL2 リアルタイム体験ラボ**](https://irohauwu.github.io/lilMCR/#lab) も公開しています。

## ✦ v2.2.1 · Body Studio と MA Floor Adjuster の互換性を修正

- Body Studio の自動接地補正と手動の高さ調整に、**MA Floor Adjuster** で設定した元のオフセットを加算します。足のボーンの下に配置しても脚の長さの変化を二重に反映せず、アバターのルートと調整用オブジェクトのローカル位置を維持します。
- プレビューにも調整用オブジェクトの高さを反映します。複数のオブジェクトが同時に有効だと MA が床の調整をスキップするため、Body Studio に警告を表示します。調整用オブジェクトは 1 つだけ有効にしてください。

## ✦ v2.2.0 の主な更新

- **Skin Press GPU 接触テッセレーション＆解析法線** — ハードウェア GPU テッセレーション（`Hull`/`Domain`）によるカメラ距離 LOD・接触領域の局所細分化・解析表面法線に対応し、`lilMCR PCSS` のテッセレーションとも完全同期（`VRChat SDK 3.10.6+`）。
- **Body Studio 上位ソルバー＆診断レポート（`lilMCR_BodyStudio`）** — Active-Set PCG 多層衣装貫通防止ソルバー＋Kabsch 剛体アイランド保持（ボタン・バックル・ストラップ）、GPU クリアランス＆辺ひずみヒートマップ、5 箇所の周径計測＆逆算（cm）、静的 Constraint／Contact／SPS 半径保護、斜交ボーンスケール、JSON 診断レポート出力に対応。
- **影・トーンマッピング・パラメータ圧縮** — 接触影の方向・角度コントロール、World Shadow 深度精度同期、軽量化した GT7 ICtCp トーンマッピング（`mcr_gt7_tone.hlsl`）、`lilMCR Param Compressor` の 256 bit サブセット圧縮と階段状スライダー保護を改善。
- **モジュール横断の堅牢化** — `Menu Studio`（サブメニュー独立複製、ライブ Radial／Cycle スナップショット）、`Mesh Editor`（衣装間のミラーボーン混線防止、混合トポロジ保護、GUID 検証 Undo）、`Face Fix`（重み付き Bézier と通常表情 Clip 保護）、`Eye AO Guard`（`SkinnedMeshRenderer` 無効化同期）、`UV Mask`（メッシュ変更時の自動再読込）、`Edge Fade`／`Color Changer`（軸別 wrap mode と外部編集保護）、`Sheer Hair`（スケール変更アバターの選択補正）、`PCSS-Only` アニメーションマテリアル同期を修正。

## ✦ 目次

- [機能](#-機能)
- [導入方法](#-導入方法)
- [クイックスタート](#-クイックスタート)
- [フォルダ構成](#-フォルダ構成)
- [対応言語](#-対応言語)
- [ライセンス・クレジット](#-ライセンスクレジット)
- [作者](#-作者)

## ✦ 機能

### シェーダー

| 機能 | 説明 |
|---|---|
| **接触影** Contact Shadow | ライト方向に沿ってアバターに落ちる密着した影。境界の着色とマスク制御に対応 |
| **オクルージョン** Occlusion | くぼみや面の接する部分を暗くします。4 方式（`SSAO`・`ソフト SSAO`・`GTAO`・`Ray March`）、**Photo** 品質プリセット、65% バイラテラルクアッドフィルタ、半透明用の影しきい値に対応。GTAO は既定でステップ数を減らして約 1.3～1.5 倍高速（粒状感は同じ）、「フルステップ」で従来の精度に戻せます |
| **深度リムライト** Depth Rim Light | 画面上の実際の前景／背景の深度差から、くっきりした輪郭光を描画します |
| **Skin Press（肌のへこみ）** | VRChat Contacts で指・手のひら・カスタム `MCR_Indent` の接触を検出し、薄面貫通防止つきの滑らかな凹み・押圧の赤み・立体陰影・クリアな手の影をリアルタイム描画。**一括設定（Batch Settings）** からのワンクリック導入、`lilMCR` マスタースイッチ自動連動、断面ビジュアル図、4 種のプリセット、メッシュ別マテリアル選択、`UV6` スムース法線ベイク、自分の手同士の潰れ防止に対応 |
| **部位ディテール** Part Detail | 肌・布の繊維・ストッキング・シルク・ニット・レザー・ヘアライン金属・髪の流れ、または自前のノーマルマップのディテールと専用ハイライト。クリアコート／濡れ、透け感（デニール）にも対応 |
| **埋もれ** Uzumore | カメラがメッシュの中に入ったとき、頂点をカメラの手前に押し戻して内部が見えないようにします |
| **自分だけに表示** Local Only | lilMCR の効果を自分の画面だけに表示し、他のプレイヤーには通常の lilToon として見せます |
| **PCSS のみモード** | PCSS 用スポットライト 1 つだけ（`Poor` ランクを維持）。`_MCR_NO_DEPTH_FX` で深度サンプリングをコンパイル時に除外し、深度ライトも作りません |
| **画面占有率に応じた画質** | アバターが画面に占める大きさに合わせて、影とオクルージョンの品質を自動調整します |

Skin Press（肌のへこみ）は Lite と FakeShadow を除く主要バリアント（`Opaque`・`Cutout`・`Transparent`・`Outline`・`Fur`・`Refraction`・`Overlay`・`Multi`・`PCSS`）に対応します。標準の lilMCR 深度・ディテール機能は全バリアントに対応しています。

### ツール（`Macaron/` 配下・全 15 モジュール）

アバターへ追加するオブジェクトと Modular Avatar メニュー項目は、アバター直下の **`lilMCR/`** と統合ルートメニュー **`lilMCR`**（`lilMCR オン／オフ`・`lilMCR ライト`・`ワールド影`）に集約されます。Skin Press は単一のマスタースイッチを共有し、**追加の同期パラメータを消費しません（0 bit）**。

| ツール | メニュー | 説明 |
|---|---|---|
| **アバター変換** | `Macaron/lilMCR/Avatar Converter 変換` | アバターを入れて**フルモード**か **PCSS のみ**を選び、元のマテリアルを変更せずワンクリック変換 |
| **一括設定** | `Macaron/lilMCR/Batch Settings 一括設定` | アバター・フォルダ・プロジェクト全体の lilMCR／lilToon マテリアルをまとめて編集。**Skin Press** の導入・断面図・テスト手操作もこの画面で完結 |
| **Light Adjuster** | `Macaron/Light Adjuster 光調整` | 統合 VRChat メニュー **`lilMCR`** から明るさ・色温度・彩度・ライト方向を調整 |
| **World Shadow** | `Macaron/World Shadow ワールド影` | 統合 VRChat メニュー **`lilMCR`** に PC ローカル／リモートのワールド影をセットアップ |
| **Mask Generator** | `Macaron/Mask Generator マスク生成` | メッシュや元テクスチャに触れず UV 上に直接マスク（Skin Press 用含む）を描画。名前付きライブラリ保存に対応 |
| **Skin Press（肌のへこみ）** | `Macaron/Skin Press 肌のへこみ` | VRChat Contacts 肌のへこみ（`lilMCR/lilMCR_SkinPress`）設定。メッシュ別選択、Edit／Play 両対応の統合テストハンド、AAO マージ追跡、NDMF（AAO 後）Receiver 自動生成、`UV6` スムース法線ベイクに対応 |
| **Body Studio（体型調整）** <sup>NEW</sup> | `Macaron/Body Studio 体型調整` | 非破壊 Humanoid 骨格比率エディター。メイン／詳細部位、2D 正面・側面プレビュー＆部位マーカー、頭身 11 種・アニメ 16 種・JSON プリセット庫、多層衣装貫通防止ソルバー、`AnimationMode` ポーズ確認、接地・ViewPosition・PhysBone・MA Scale 保護、任意のゲーム内切替（初期オフ＝0 bit／最大 8 種）に対応 |
| **Face Fix** | `Macaron/Face Fix 顔のシェイプ修正` | NDMF 非破壊のまぶた・口元 BlendShape 修復。表情やフェイストラッキング時のズレを防止 |
| **Menu Studio** | `Macaron/Menu Studio メニュー編集` | ビジュアル 8 枠 VRChat Expression Menu エディター。Scene ライブプレビュー、Fast Load、VRCFury／SPS・lilycalInventory に対応（トグル・FX・Radial・2D・サイクル・スナップ・中央タイトル） |
| **Mesh Editor（メッシュ編集）** | `Macaron/Mesh Editor メッシュ編集` | UV キャンバス／Scene ビューで三角形を選択（双方向ハイライト）し、削除・分離・法線反転・左右ミラーを実行。ボーン・BlendShape・VRCPhysBone を維持し、ワンクリック復元に対応 |
| **Color Changer** | `Macaron/Color Changer 色替え` | 衣装・髪・目をワンクリックで色替え。ライブプレビュー・パレット保存・NDMF 非破壊／ベイク書き出しに対応 |
| **Sheer Hair** | `Macaron/Sheer Hair 前髪の透け・疑似影` | 前髪越しに目と眉を透かし、顔にだけ落ちるフェイクシャドウを追加（NDMF・非破壊）。UV 選択範囲の名前付き保存に対応 |
| **Eye AO Guard** | `Macaron/Eye AO Guard 白目のAO対策` | 深度のみの目元カバーメッシュを追加し、スクリーンスペース AO による白目の黒ずみを防止 |
| **Edge Fade** | `Macaron/Edge Fade 眉・アイラインのぼかし` | 眉やアイラインの硬い境界をぼかし、リアルタイムプレビューとベイク書き出しに対応 |
| **Neck Seam** | `Macaron/Neck Seam 首のつなぎ目` | 頭と体の首のつなぎ目の色・法線・マテリアル・ボーンウェイトをなじませます |
| **Photo Craft** | `Macaron/Photo Craft テクスチャ編集` | 8-bit RGB PSD・画像レイヤーを編集し、アバター上で即時プレビュー。PNG／編集データ個別保存、メインカラー 1～3 統合に対応（エディター専用） |

### アドオン

| モジュール | 説明 |
|---|---|
| **lilMCR PCSS** | 専用スポットライトによる PCSS ソフトシャドウ。PCF（軽量）モード、半影色付け、標準 lilToon へのワンクリック PCSS のみ適用、ハードウェア比較フィルタ（約 1.4～1.9 倍高速）、反転 `_MCR_NO_CASTER_MASK` に対応。メニュー：`Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | 同期パラメータが VRChat の 256 bit 上限を超えたときだけ NDMF で圧縮。メニュー：`Macaron/Param Compressor パラメータ圧縮` |
| **Body Studio** <sup>NEW</sup> | 独立した非破壊骨格体型調整＆衣装貫通防止モジュール（`lilMCR_BodyStudio`）。メニュー：`Macaron/Body Studio 体型調整` |
| **Skin Press／Mesh Editor** | 独立した Contacts 凹み変形（`lilMCR_Indent`）・UV／Scene メッシュ編集（`lilMCR_MeshEditor`）モジュール |
| **Color Changer／Sheer Hair／Neck Seam** | 独立モジュール。個別に削除しても本体シェーダーに影響しません |

> [!TIP]
> 各アドオンとツールは `Assets/!Macaron_edit/` 配下の独立フォルダです。不要なものはフォルダごと削除できます。

## ✦ 導入方法

**必要なもの**

| パッケージ | 必須 | 用途 |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | ベースシェーダー |
| VRChat SDK（Avatars） | ✅ | アバターのアップロード・メニュー・Contacts（Skin Press は **3.10.6 以降**） |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | **Body Studio**（プレビュー・ビルド必須）、Param Compressor、Skin Press、非破壊 Color Changer、Sheer Hair、Eye AO Guard、Face Fix。**Menu Studio** は **1.0.0 以降** |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | 統合 `lilMCR` ゲーム内メニュー、**Body Studio** の任意ゲーム内切替。**Menu Studio** は **1.10.0 以降** |

**手順**

1. Unity 2022.3 プロジェクトに **lilToon 2.x** を導入します。
2. [Releases](https://github.com/IROHAuwu/lilMCR/releases) から `.unitypackage` をダウンロードしてインポートするか、`Assets/!Macaron_edit` フォルダを `Assets/` にコピーします。

## ✦ クイックスタート

1. `Macaron > lilMCR > Avatar Converter 変換` を開きます。
2. アバターをドラッグし、**フルモード**か **PCSS のみ**を選んで変換します。
3. 必要に応じて **一括設定**・**lilMCR PCSS**・**Body Studio**・**Skin Press**・**Mesh Editor** で調整します。

生成アセットは `Assets/lilMCR/`（`ConvertedMaterials`・`Generated`・`ColorChanger`・`NeckSeam`・`MeshEditor`）に保存されます。旧 `Assets/liltoon_MCR_*` も引き続き読み込み・復元できます。

**Photo Craft：**シーン内のアバター・Renderer・マテリアルを選んで編集します。「個別に保存」で PNG と再編集用データを残し、対応マテリアルでは「メイン1に統合」も選べます。8-bit RGB PSD 対象（テキストやスマートオブジェクト等の固有要素は非完全対応）。日本語・繁体字中国語対応。

## ✦ フォルダ構成

```text
Assets/!Macaron_edit/
├─ lilMCR/                  本体シェーダー、インスペクター、変換、一括設定、World Shadow、Light Adjuster、Shader Stripper
├─ lilMCR_PCSS/             PCSS ソフトシャドウ アドオン
├─ lilMCR_ParamCompressor/  NDMF パラメータ圧縮
├─ lilMCR_MaskGenerator/    UV マスク生成
├─ lilMCR_Indent/           Skin Press 肌のへこみ変形・プレビュー・AAO 追跡・NDMF スムース法線ベイク
├─ lilMCR_BodyStudio/       Body Studio 非破壊体型調整・衣装貫通防止・ポーズ確認（NDMF）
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

## ✦ 対応言語

Photo Craft を除くすべてのツール UI（**Body Studio** を含む）が **English・繁體中文・日本語・한국어** に対応し、lilToon インスペクターの言語設定に従います。Photo Craft は **繁體中文・日本語** に対応しています。

## ✦ ライセンス・クレジット

- **lilToon** — lilxyzw。ライセンスは [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt) を参照
- **UzumoreShader** — sigmal00（MIT）。埋もれ機能はその考え方を参考にしており、実装は lilMCR 独自のものです
- **ND Parameter Compressor** — sakuraimikoto33（MIT）。Laura's Param Compressor（MIT）がベースです
- **PhotoCraft** v0.24.6（ArtCraft Team とコントリビューター、MIT を選択）、Lucide / Feather アイコン。詳細は [Photo Craft のサードパーティーライセンス](Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/ThirdPartyNotices.txt) を参照してください。
- **GT7 Tone Mapping** — Polyphony Digital Inc.（MIT）。[`mcr_gt7_tone.hlsl`](Assets/!Macaron_edit/lilMCR/mcr_gt7_tone.hlsl) に組み込み
- **UnityPCSS** — Lucas Norr / TheMasonX（MIT 参考）。詳細は [`lilMCR_PCSS/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR_PCSS/THIRD_PARTY_NOTICES.txt) を参照
- **OKLab** — Björn Ottosson（MIT）。詳細は [`lilMCR_ColorChanger/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR_ColorChanger/THIRD_PARTY_NOTICES.txt) を参照
- **ディテールテクスチャ** — Poly Haven・ambientCG 由来（CC0 1.0）。詳細は [`lilMCR/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR/THIRD_PARTY_NOTICES.txt) を参照

サードパーティの表記は各フォルダの `THIRD_PARTY_NOTICES.txt` にあります。

## ✦ 作者

**Macaron_uwu**（[@IROHAuwu](https://github.com/IROHAuwu)）

<div align="center">
<sub>✦ Crafted for VRChat avatars · <a href="https://irohauwu.github.io/lilMCR/">irohauwu.github.io/lilMCR</a> ✦</sub>
</div>
