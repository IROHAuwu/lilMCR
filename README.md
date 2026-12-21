<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v2.2.1-827ae0?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![docs](https://img.shields.io/badge/Docs_%26_Lab-WebGL2_Live-22233a?style=for-the-badge&logoColor=b9b2ee)](https://irohauwu.github.io/lilMCR/)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-646b94?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-5f58c4?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-161824?style=for-the-badge&logo=unity&logoColor=b9b2ee)](https://unity.com/)

**English** · [繁體中文](README.zh-TW.md) · [日本語](README.ja.md)

<br>

[**Interactive Docs**](https://irohauwu.github.io/lilMCR/) &nbsp;·&nbsp; [**3D WebGL2 Shader Lab**](https://irohauwu.github.io/lilMCR/#lab) &nbsp;·&nbsp; [**Changelog**](https://irohauwu.github.io/lilMCR/#changelog) &nbsp;·&nbsp; [**Releases**](https://github.com/IROHAuwu/lilMCR/releases)

</div>

---

**lilMCR** is a modular custom shader and non-destructive avatar toolset built for [lilToon](https://github.com/lilxyzw/lilToon) 2.x.
It preserves lilToon's look and workflow while adding depth-driven shadows, occlusion, rim lighting, PCSS soft shadows, world shadows, real-time contact indentation, skeleton proportion editing, and a unified suite of VRChat avatar tools — all consolidated cleanly under **`Macaron`** in Unity.

<table>
<tr>
<td align="center" width="25%"><b>Shadows &amp; Depth</b><br><sub>Contact Shadow · Occlusion<br>Photo Tier · Depth Rim</sub></td>
<td align="center" width="25%"><b>Body Studio</b> <sup>NEW</sup><br><sub>Humanoid Proportions<br>Cloth Anti-Clip · 0-bit Toggle</sub></td>
<td align="center" width="25%"><b>Skin Press &amp; PCSS</b><br><sub>VRChat Contacts Indent<br>PCSS-Only (1 Light)</sub></td>
<td align="center" width="25%"><b>Avatar Tools</b><br><sub>Menu Studio · Face Fix<br>Photo Craft · Mesh Editor…</sub></td>
</tr>
</table>

> [!NOTE]
> Try the **lilMCR** shader features directly in your browser without opening Unity in the [**WebGL2 Interactive Shader Lab**](https://irohauwu.github.io/lilMCR/#lab).

## ✦ v2.2.1 · Body Studio and MA Floor Adjuster

- Body Studio now adds your original **MA Floor Adjuster** offset to its automatic and manual floor corrections. A marker under a foot bone no longer counts the change in leg length twice. The avatar root and the marker's local position stay unchanged.
- The preview follows the marker height. If several floor objects are active, Body Studio warns you because MA skips the adjustment. Keep only one floor object active.

## ✦ v2.2.0 Highlights

- **Skin Press GPU Contact Tessellation & Analytical Normals** — Hardware GPU tessellation (`Hull`/`Domain`) with camera-distance LOD, localized contact-region refinement, analytical surface normals, and full `lilMCR PCSS` tessellation sync (`VRChat SDK 3.10.6+`).
- **Body Studio Pro Solver & Diagnostics (`lilMCR_BodyStudio`)** — Active-Set PCG multi-layer cloth anti-clipping with Kabsch rigid-island preservation (buttons/buckles/straps), GPU clearance & edge-strain heatmap, 5-circumference measurement & inverse solver (cm), static Constraint/Contact/SPS radius protection, oblique bone scaling, and JSON diagnostic report export.
- **Shadow, Tone Mapping & Parameter Compression** — Contact shadow direction & angle controls, World Shadow depth precision sync, simplified GT7 ICtCp tone mapping (`mcr_gt7_tone.hlsl`), and improved 256-bit subset packing & stepped-slider protection in `lilMCR Param Compressor`.
- **Cross-Module Hardening** — Reliability fixes across `Menu Studio` (independent submenu duplication, live Radial/Cycle snapshots), `Mesh Editor` (cross-outfit mirror bone scoping, mixed-topology guards, GUID-checked Undo), `Face Fix` (weighted Bézier & expression clip guards), `Eye AO Guard` (SkinnedMeshRenderer toggle sync), `UV Mask` (live mesh topology reload), `Edge Fade` / `Color Changer` (per-axis wrap modes & external edit guards), `Sheer Hair` (scaled avatar picking), and `PCSS-Only` animation material sync.

## ✦ Contents

- [Features](#-features)
- [Installation](#-installation)
- [Quick start](#-quick-start)
- [Folder structure](#-folder-structure)
- [Languages](#-languages)
- [License and credits](#-license-and-credits)
- [Author](#-author)

## ✦ Features

### Shader

| Feature | Description |
|---|---|
| **Contact Shadow** | Tight directional shadows across the avatar with edge tinting and mask support |
| **Occlusion** | Darkens creases and contact areas with four methods (`SSAO`, `Soft SSAO`, `GTAO`, `Ray March`), a **Photo** quality tier, 65% bilateral quad filtering, and a Transparent Shadow Threshold. GTAO defaults to fewer steps per direction (about 1.3–1.5× faster with matching grain); **Full Steps** restores the original count |
| **Depth Rim Light** | Crisp silhouette rim light derived from real foreground / background depth separation |
| **Skin Press** | Real-time smooth surface indentation, thin-layer backface protection, pressure blush, crease shading, and proximity hand shadows driven by VRChat Contacts (fingers, palms, or custom `MCR_Indent` senders). Supports one-click setup in **Batch Settings**, automatic `lilMCR` Master Switch linking, live cross-section preview, 4 presets, per-mesh material picking, baked `UV6` smooth normals, and anti-self-hand-crush weighting |
| **Part Detail** | Micro-detail textures and dedicated highlights for skin, cloth fiber, stockings, silk, knit, leather, brushed metal, hair strands, or custom normal maps, plus Clearcoat / Wetness and Sheer / Denier |
| **Uzumore** | Pushes vertices forward when a camera enters a mesh so surfaces stay solid instead of clipping through |
| **Local Only** | lilMCR effects render only on your own client; other players see standard lilToon |
| **PCSS-Only Mode** | Single PCSS spot light (maintains `Poor` rank). Depth sampling is compiled out with `_MCR_NO_DEPTH_FX`, and no depth light is created |
| **Adaptive Screen Quality** | Adjusts shadow and occlusion quality dynamically based on how much screen space the avatar covers |

All main lilToon variants are supported by Skin Press except Lite and FakeShadow (`Opaque`, `Cutout`, `Transparent`, `Outline`, `Fur`, `Refraction`, `Overlay`, `Multi`, and `PCSS`). Standard lilMCR depth and detail effects support all lilToon variants.

### Tools (15 Modules under `Macaron/`)

Helper objects and Modular Avatar menu items added to an avatar are consolidated under a single **`lilMCR/`** root object and unified **`lilMCR`** VRChat expression menu (`lilMCR on / off`, `lilMCR Light`, `World Shadow`). Skin Press shares the single `lilMCR on / off` master switch (**0 extra synced bits**).

| Tool | Menu | Description |
|---|---|---|
| **Avatar Converter** | `Macaron/lilMCR/Avatar Converter` | Drop in an avatar, pick **Full Mode** or **PCSS-Only**, and convert lilToon materials in one click without modifying originals |
| **Batch Settings** | `Macaron/lilMCR/Batch Settings` | Unified hub to edit every lilMCR / lilToon material across an avatar, folder, or project — including one-click **Skin Press** setup, live cross-section preview, and test-hand controls |
| **Light Adjuster** | `Macaron/Light Adjuster` | Brightness, color temperature, saturation, and light direction inside the unified **`lilMCR`** VRChat menu |
| **World Shadow** | `Macaron/World Shadow` | Sets up local and remote PC world silhouette shadows inside the unified **`lilMCR`** VRChat menu |
| **Mask Generator** | `Macaron/Mask Generator` | Paint mask textures (including Skin Press masks) directly on the UV layout without touching meshes or source textures, with a named preset library |
| **Skin Press** | `Macaron/Skin Press 肌のへこみ` | VRChat Contact skin indentation (`lilMCR/lilMCR_SkinPress`) with per-mesh material picking, articulated Test Hand (Edit & Play Mode), AAO merge tracking, NDMF post-AAO receiver generation, and `UV6` smooth-normal baking |
| **Body Studio** <sup>NEW</sup> | `Macaron/Body Studio 体型調整` | Non-destructive Humanoid skeleton proportion editor with Main/Fine tabs, 2D Front/Side/Both preview & clickable markers, 11 head ratios + 16 anime archetypes + custom JSON presets, cloth anti-clipping solver, `AnimationMode` pose preview, safety guards (Floor/ViewPosition/PhysBone/MA Scale), and optional 0-bit-default in-game toggle (up to 8 presets) |
| **Face Fix** | `Macaron/Face Fix 顔のシェイプ修正` | Non-destructive NDMF eyelid and mouth BlendShape repair so face edits stay aligned across expressions and eye tracking |
| **Menu Studio** | `Macaron/Menu Studio メニュー編集` | Visual 8-slot VRChat expression menu editor with live Scene preview, Fast Load, VRCFury/SPS & lilycalInventory support (toggles, FX layers, Radial, 2D stick, Cycle, Snapshot, and center titles) |
| **Mesh Editor** | `Macaron/Mesh Editor メッシュ編集` | Select mesh triangles on the UV canvas or Scene View (bidirectional highlight) to Delete, Detach, Flip Normals, or Mirror L↔R while preserving bones, BlendShapes, and VRCPhysBones, with one-click restore |
| **Color Changer** | `Macaron/Color Changer` | One-click outfit, hair, and eye recoloring with live preview, palettes, non-destructive NDMF builds, or baked export |
| **Sheer Hair** | `Macaron/Sheer Hair` | Lets eyes and brows show through bangs with a face-only fake hair shadow (NDMF, non-destructive) and saved UV selection presets |
| **Eye AO Guard** | `Macaron/Eye AO Guard 白目のAO対策` | Adds a depth-only eye cover mesh (separate object or submesh) so screen-space AO no longer darkens eye whites |
| **Edge Fade** | `Macaron/Edge Fade 眉・アイラインのぼかし` | Softens hard UV/texture edges for eyebrows and eyeliners with live preview and baked export |
| **Neck Seam** | `Macaron/Neck Seam` | Blends color, normals, material, and bone weights across the head-to-body neck seam |
| **Photo Craft** | `Macaron/Photo Craft テクスチャ編集` | Paint and edit 8-bit RGB PSD or image layers, preview live on the avatar, and save PNG/drafts or merge to lilToon main textures 1–3 (Editor only) |

### Add-ons

| Module | Description |
|---|---|
| **lilMCR PCSS** | Dedicated spot-light PCSS soft shadows with optional PCF (light) mode, base-color penumbra tint, one-click PCSS-Only setup for standard lilToon, hardware comparison filtering (about 1.4–1.9× faster), and a reverse no-caster mask (`_MCR_NO_CASTER_MASK`). Menu: `Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | Compresses synced parameters via NDMF only when an avatar exceeds VRChat's 256-bit limit. Menu: `Macaron/Param Compressor` |
| **Body Studio** <sup>NEW</sup> | Independent non-destructive proportion editor and cloth anti-clipping solver (`lilMCR_BodyStudio`). Menu: `Macaron/Body Studio 体型調整` |
| **Skin Press / Mesh Editor** | Independent VRChat Contact deformation (`lilMCR_Indent`) and UV/Scene mesh editing (`lilMCR_MeshEditor`) modules |
| **Color Changer / Sheer Hair / Neck Seam** | Independent modules — keep or delete each one without affecting the core shader |

> [!TIP]
> Every add-on and tool module lives in its own folder under `Assets/!Macaron_edit/`. Delete the ones you do not need.

## ✦ Installation

**Requirements**

| Package | Required | Used for |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | Base shader |
| VRChat SDK (Avatars) | ✅ | Avatar upload, menus, Contacts (**3.10.6+** required for Skin Press Material Contacts) |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | **Body Studio** (required for preview & build), Param Compressor, Skin Press, non-destructive Color Changer, Sheer Hair, Eye AO Guard, Face Fix; **Menu Studio** requires **1.0.0+** |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | Unified `lilMCR` in-game menus & optional **Body Studio** in-game toggle; **Menu Studio** requires **1.10.0+** |

**Steps**

1. Install **lilToon 2.x** in your Unity 2022.3 project.
2. Download the `.unitypackage` from [Releases](https://github.com/IROHAuwu/lilMCR/releases) and import it — or copy `Assets/!Macaron_edit` into your project's `Assets/`.

## ✦ Quick start

1. Open `Macaron > lilMCR > Avatar Converter`.
2. Drag your avatar into the window and pick **Full Mode** or **PCSS-Only**.
3. Click convert, then fine-tune with **Batch Settings**, **lilMCR PCSS**, **Body Studio**, **Skin Press**, or **Mesh Editor**.

Generated assets are stored under `Assets/lilMCR/` (`ConvertedMaterials`, `Generated`, `ColorChanger`, `NeckSeam`, `MeshEditor`). Older `Assets/liltoon_MCR_*` paths are still read and restored.

**Photo Craft:** Select a scene avatar, renderer, and material to preview edits live. Use **Save Separately** for PNGs and a reopenable draft, or **Merge to Main 1** for supported materials. Targets 8-bit RGB PSD; Photoshop-only editable elements (such as text and smart objects) are not fully supported. UI available in Japanese and Traditional Chinese.

## ✦ Folder structure

```text
Assets/!Macaron_edit/
├─ lilMCR/                  Main shader, inspector, converter, batch settings, World Shadow, Light Adjuster, Shader Stripper
├─ lilMCR_PCSS/             PCSS soft shadow add-on
├─ lilMCR_ParamCompressor/  NDMF parameter compressor
├─ lilMCR_MaskGenerator/    UV mask generator
├─ lilMCR_Indent/           Skin Press deformation, preview, AAO tracking & NDMF smooth-normal baker
├─ lilMCR_BodyStudio/       Body Studio non-destructive proportions, cloth anti-clip & pose preview (NDMF)
├─ lilMCR_MeshEditor/       Interactive UV & Scene View mesh editor (Delete / Detach / Flip / Mirror)
├─ lilMCR_ColorChanger/     Outfit / hair / eye recolor tool
├─ lilMCR_SheerHair/        Sheer bangs and fake hair shadow (NDMF)
├─ lilMCR_EyeAOCap/         Eye AO Guard depth cover for eye whites (NDMF)
├─ lilMCR_EdgeFade/         Eyebrow & eyeliner edge softener
├─ lilMCR_FaceFix/          Non-destructive eyelid & mouth BlendShape repair (NDMF)
├─ lilMCR_MenuStudio/       Visual VRChat expression menu editor & preview (MA + NDMF)
├─ lilMCR_PhotoCraft/       Photo Craft texture editor for PSD and main textures 1–3
└─ lilMCR_NeckSeam/         Neck seam blending tool
```

## ✦ Languages

Every tool UI except Photo Craft (including **Body Studio**) supports **English, 繁體中文, 日本語, and 한국어**, following the language selected in the lilToon inspector. Photo Craft provides **繁體中文 and 日本語** UI.

## ✦ License and credits

- **lilToon** by lilxyzw. See [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt)
- **UzumoreShader** by sigmal00 (MIT). The Uzumore feature follows its concept; the implementation in lilMCR is its own
- **ND Parameter Compressor** by sakuraimikoto33 (MIT), based on Laura's Param Compressor (MIT)
- **PhotoCraft** v0.24.6 by ArtCraft Team and contributors (MIT option), and Lucide / Feather icons. See [Photo Craft third-party notices](Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/ThirdPartyNotices.txt).
- **GT7 Tone Mapping** by Polyphony Digital Inc. (MIT) — adapted in [`mcr_gt7_tone.hlsl`](Assets/!Macaron_edit/lilMCR/mcr_gt7_tone.hlsl)
- **UnityPCSS** by Lucas Norr / TheMasonX (MIT reference) — see [`lilMCR_PCSS/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR_PCSS/THIRD_PARTY_NOTICES.txt)
- **OKLab** by Björn Ottosson (MIT) — see [`lilMCR_ColorChanger/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR_ColorChanger/THIRD_PARTY_NOTICES.txt)
- **Detail Textures** derived from Poly Haven & ambientCG (CC0 1.0) — see [`lilMCR/THIRD_PARTY_NOTICES.txt`](Assets/!Macaron_edit/lilMCR/THIRD_PARTY_NOTICES.txt)

Full third-party notices are located in each module's `THIRD_PARTY_NOTICES.txt`.

## ✦ Author

**Macaron_uwu** ([@IROHAuwu](https://github.com/IROHAuwu))

<div align="center">
<sub>✦ Crafted for VRChat avatars · <a href="https://irohauwu.github.io/lilMCR/">irohauwu.github.io/lilMCR</a> ✦</sub>
</div>
