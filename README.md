<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v1.7.0-ff8fab?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-8ecae6?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-b8a1ff?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-555?style=for-the-badge&logo=unity)](https://unity.com/)

**English** · [繁體中文](README.zh-TW.md) · [日本語](README.ja.md)

</div>

---

lilMCR is a custom shader and modular avatar toolset for [lilToon](https://github.com/lilxyzw/lilToon) 2.x.
It keeps lilToon's look and settings, and adds contact shadows, occlusion, depth rim light, part detail, light adjustment, PCSS soft shadows, and a set of non-destructive avatar tools.

<table>
<tr>
<td align="center">🌗<br><b>Shadows & Depth</b><br><sub>Contact Shadow · Occlusion · Depth Rim</sub></td>
<td align="center">🧵<br><b>Part Detail</b><br><sub>Skin · Cloth · Silk · Leather · Hair…</sub></td>
<td align="center">💡<br><b>PCSS Soft Shadows</b><br><sub>PCSS-Only mode: 1 light, zero depth cost</sub></td>
<td align="center">🛠️<br><b>Avatar Tools</b><br><sub>Color Changer · Sheer Hair · Neck Seam…</sub></td>
</tr>
</table>

## 📑 Contents

- [Features](#-features)
- [Installation](#-installation)
- [Quick start](#-quick-start)
- [Upgrading from older versions](#-upgrading-from-older-versions)
- [Folder structure](#-folder-structure)
- [Languages](#-languages)
- [License and credits](#-license-and-credits)
- [Author](#-author)

## ✨ Features

### 🎨 Shader

| Feature | Description |
|---|---|
| **Contact Shadow** | Tight shadows on the avatar that follow the light direction. Edge tinting colors the shadow boundary. The affected area can be limited with a mask |
| **Occlusion** | Darkens creases and places where surfaces meet. Four methods (SSAO, Soft SSAO, GTAO, Ray March), with a Transparent Shadow Threshold for semi-transparent materials |
| **Depth Rim Light** | Crisp silhouette rim light from the real foreground / background depth difference |
| **Part Detail** | Micro-detail textures and dedicated highlights for skin, cloth fiber, stockings, silk, knit, leather, brushed metal, hair strands, or your own normal map, plus Clearcoat / Wetness and Sheer / Denier |
| **Uzumore** | When a camera goes inside a mesh, vertices are pushed back in front of it so you can't see through |
| **Local Only** | lilMCR effects show only on your own client; other players see regular lilToon |
| **PCSS-Only Mode** | Only 1 PCSS spot light (stays `Poor` rank). Depth sampling is compiled out with `_MCR_NO_DEPTH_FX`, and no depth light is created |
| **Adaptive Screen Quality** | Shadow and occlusion quality follows how much of the screen the avatar covers |

All lilToon variants are supported: Opaque, Cutout, Transparent, Fur, Gem, Outline, Lite, Multi and more.

### 🧰 Tools

Everything is under **`Macaron`** in the Unity menu bar.
Helper objects that the tools add to an avatar are grouped under a single **`lilMCR/`** object on the avatar.

| Tool | Menu | Description |
|---|---|---|
| **Avatar Converter** | `Macaron/lilMCR/Avatar Converter` | Drop in an avatar, pick **Full Mode** or **PCSS-Only**, and convert its lilToon materials in one click. Original materials are never modified |
| **Batch Settings** | `Macaron/lilMCR/Batch Settings` | Edit every lilMCR / lilToon material of an avatar, a folder, or the whole project at once |
| **Light Adjuster** | `Macaron/Light Adjuster` | Brightness, color temperature, saturation and light direction from the VRChat menu (`lilMCR Light`), plus an on / off switch for lilMCR |
| **World Shadow** | `Macaron/World Shadow` | Sets up local and remote world shadows |
| **Mask Generator** | `Macaron/Mask Generator` | Paint mask textures directly on the UV layout without touching meshes or source textures |
| **Color Changer** 🆕 | `Macaron/Color Changer` | One-click outfit, hair and eye recoloring with live preview and palettes. Non-destructive with NDMF, or baked export |
| **Sheer Hair** 🆕 | `Macaron/Sheer Hair` | Eyes and brows show through the bangs, plus a fake hair shadow on the face only (NDMF, non-destructive) |
| **Neck Seam** 🆕 | `Macaron/Neck Seam` | Blends color, normals, material and bone weights across the head-to-body neck seam |

### 🧩 Add-ons

| Folder | Description |
|---|---|
| **lilMCR PCSS** | Percentage-closer soft shadows from a dedicated spot light. Optional PCF (light) mode, base-color penumbra tint, one-click PCSS-Only setup for standard lilToon materials, and a no-shadow casting mask. Menu: `Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | Compresses synced parameters with NDMF only when an avatar goes over VRChat's 256-bit limit. Otherwise it changes nothing. Menu: `Macaron/Param Compressor` |
| **Color Changer / Sheer Hair / Neck Seam** | Independent modules. Keep or delete each one without affecting the core shader |

> [!TIP]
> Every add-on and tool module lives in its own folder. Delete the ones you don't need.

## 📦 Installation

**Requirements**

| Package | Required | Used for |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | Base shader |
| VRChat SDK (Avatars) | ✅ | Avatar upload, menus |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | In-game menus of Light Adjuster and World Shadow |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | Param Compressor, non-destructive Color Changer, Sheer Hair |

**Steps**

1. Install lilToon in your project.
2. Download the `.unitypackage` from [Releases](https://github.com/IROHAuwu/lilMCR/releases) and import it.
   Or copy this repository's `Assets/!Macaron_edit` folder into your project's `Assets/`.

## 🚀 Quick start

1. Open `Macaron > lilMCR > Avatar Converter`.
2. Drag your avatar into the window and pick **Full Mode** or **PCSS-Only**.
3. Press convert. Fine-tune afterwards with `Batch Settings` or `lilMCR PCSS`.

Generated assets go to `Assets/lilMCR/` (`ConvertedMaterials`, `Generated`, `ColorChanger`, `NeckSeam`). Older `Assets/liltoon_MCR_*` paths are still read and restored.

## 🔄 Upgrading from older versions

You can import v1.7.0 directly over **v1.6.x** or **lilMCR All Tool v1.0.x**.

Avatars set up with an older version may still have their lilMCR objects scattered under the avatar root. Open the **Avatar Converter**, select the avatar, and press **Organize Legacy Objects into lilMCR/** to move them into one place.

<div align="center">
<img src=".github/assets/hierarchy_before_after.png" alt="Hierarchy before and after organizing" width="80%">
</div>

> [!NOTE]
> If a custom animation of yours refers to one of the moved objects, a dialog lists it before anything is moved. The operation can be undone with Ctrl+Z.

## 📁 Folder structure

```
Assets/!Macaron_edit/
├─ lilMCR/                  Main shader, inspector, converter, batch settings, World Shadow, Light Adjuster
├─ lilMCR_PCSS/             PCSS soft shadow add-on
├─ lilMCR_ParamCompressor/  NDMF parameter compressor
├─ lilMCR_MaskGenerator/    UV mask generator
├─ lilMCR_ColorChanger/     Outfit / hair / eye recolor tool
├─ lilMCR_SheerHair/        Sheer bangs and fake hair shadow (NDMF)
└─ lilMCR_NeckSeam/         Neck seam blending tool
```

## 🌐 Languages

Every tool UI is available in **English, 繁體中文, 日本語 and 한국어**, and follows the language selected in the lilToon inspector.

## 📜 License and credits

- **lilToon** by lilxyzw. See [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt)
- **UzumoreShader** by sigmal00 (MIT). The Uzumore feature follows its idea; the implementation in lilMCR is its own
- **ND Parameter Compressor** by sakuraimikoto33 (MIT), itself based on Laura's Param Compressor (MIT)

Full third-party notices are in the `THIRD_PARTY_NOTICES.txt` of each folder.

## 👤 Author

<a href="https://github.com/IROHAuwu"><img src="https://github.com/IROHAuwu.png" width="64" alt="IROHAuwu" style="border-radius:50%"></a>

**Macaron_uwu** ([@IROHAuwu](https://github.com/IROHAuwu))

<div align="center">
<sub>Made with 💜 for VRChat avatars</sub>
</div>
