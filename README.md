<div align="center">

<img src=".github/assets/banner.png" alt="lilMCR" width="100%">

<br>

[![version](https://img.shields.io/badge/version-v2.0.4-ff8fab?style=for-the-badge)](https://github.com/IROHAuwu/lilMCR/releases)
[![lilToon](https://img.shields.io/badge/lilToon-2.x-8ecae6?style=for-the-badge)](https://github.com/lilxyzw/lilToon)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar-b8a1ff?style=for-the-badge)](https://creators.vrchat.com/avatars/)
[![Unity](https://img.shields.io/badge/Unity-2022.3-555?style=for-the-badge&logo=unity)](https://unity.com/)

**English** · [繁體中文](README.zh-TW.md) · [日本語](README.ja.md)

</div>

---

lilMCR is a custom shader and modular avatar toolset for [lilToon](https://github.com/lilxyzw/lilToon) 2.x.
It keeps lilToon's look and settings, and adds contact shadows, occlusion, depth rim light, contact indent, part detail, light adjustment, PCSS soft shadows, and a set of non-destructive avatar tools.

<table>
<tr>
<td align="center">🌗<br><b>Shadows & Depth</b><br><sub>Contact Shadow · Occlusion · Depth Rim</sub></td>
<td align="center">🤏<br><b>Contact Indent</b><br><sub>Real-time skin &amp; cloth deformation</sub></td>
<td align="center">💡<br><b>PCSS Soft Shadows</b><br><sub>PCSS-Only mode: 1 light, zero depth cost</sub></td>
<td align="center">🛠️<br><b>Avatar Tools</b><br><sub>Color Changer · Sheer Hair · Neck Seam…</sub></td>
</tr>
</table>

## 📑 Contents

- [Features](#-features)
- [Installation](#-installation)
- [Quick start](#-quick-start)
- [Folder structure](#-folder-structure)
- [Languages](#-languages)
- [License and credits](#-license-and-credits)
- [Author](#-author)

## ✨ Features

### 🎨 Shader

| Feature | Description |
|---|---|
| **Contact Shadow** | Tight shadows on the avatar that follow the light direction. Edge tinting colors the shadow boundary. The affected area can be limited with a mask |
| **Occlusion** | Darkens creases and places where surfaces meet. Four methods (SSAO, Soft SSAO, GTAO, Ray March), with a Transparent Shadow Threshold for semi-transparent materials. GTAO uses fewer steps per direction by default (about 1.3–1.5× faster, same grain); **Full Steps** restores the original count |
| **Depth Rim Light** | Crisp silhouette rim light from the real foreground / background depth difference |
| **Skin Press** 🆕 | Real-time smooth surface indentation, thin-layer backface protection, pressure blush, crease shading, and proximity hand shadow driven by VRChat Contacts (fingers, palms, or custom `MCR_Indent` senders). Features one-click setup inside **Batch Settings**, automatic linking to the unified `lilMCR` Master Switch, a live cross-section visual preview diagram, 4 curated presets, per-mesh material picking, baked `UV6` smooth normals, anti-self-hand-crush weighting, and dedicated or shared Global Mask G channel masks |
| **Part Detail** | Micro-detail textures and dedicated highlights for skin, cloth fiber, stockings, silk, knit, leather, brushed metal, hair strands, or your own normal map, plus Clearcoat / Wetness and Sheer / Denier |
| **Uzumore** | When a camera goes inside a mesh, vertices are pushed back in front of it so you can't see through |
| **Local Only** | lilMCR effects show only on your own client; other players see regular lilToon |
| **PCSS-Only Mode** | Only 1 PCSS spot light (stays `Poor` rank). Depth sampling is compiled out with `_MCR_NO_DEPTH_FX`, and no depth light is created |
| **Adaptive Screen Quality** | Shadow and occlusion quality follows how much of the screen the avatar covers |

All main lilToon variants are supported by Skin Press except Lite and FakeShadow (Opaque, Cutout, Transparent, Outline, Fur, Refraction, Overlay, Multi, and PCSS). Standard lilMCR depth/detail effects support all lilToon variants.

### 🧰 Tools

Everything is under **`Macaron`** in the Unity menu bar.
Helper objects and Modular Avatar menu items added to an avatar are consolidated under a single **`lilMCR/`** root object and unified **`lilMCR`** VRChat expression menu (`lilMCR on / off`, `lilMCR Light`, `World Shadow`). Skin Press shares the single `lilMCR on / off` master switch with 0 extra synced parameter bits.

| Tool | Menu | Description |
|---|---|---|
| **Avatar Converter** | `Macaron/lilMCR/Avatar Converter` | Drop in an avatar, pick **Full Mode** or **PCSS-Only**, and convert its lilToon materials in one click. Original materials are never modified |
| **Batch Settings** | `Macaron/lilMCR/Batch Settings` | Edit every lilMCR / lilToon material of an avatar, a folder, or the whole project in one unified hub — including one-click **Skin Press** setup, live cross-section preview, Scene fake-hand/test-hand controls, and Avatar Contact settings |
| **Light Adjuster** | `Macaron/Light Adjuster` | Brightness, color temperature, saturation and light direction under the unified **`lilMCR`** VRChat menu (`lilMCR Light` + `lilMCR on / off`) |
| **World Shadow** | `Macaron/World Shadow` | Sets up local and remote world shadows under the unified **`lilMCR`** VRChat menu (`World Shadow`) |
| **Mask Generator** | `Macaron/Mask Generator` | Paint mask textures (including Skin Press masks) directly on the UV layout without touching meshes or source textures. Saves are named and listed in a library: one click applies, edits or deletes a past mask |
| **Skin Press** 🆕 | `Macaron/Skin Press 肌のへこみ` | Set up VRChat Contact skin indentation (`lilMCR/lilMCR_SkinPress`) with per-mesh material selection, a unified articulated Test Hand (Palm + 5 Fingers, live in Edit Mode & Play Mode), NDMF post-AAO receiver generation and `UV6` smooth-normal / hand-weight baking |
| **Mesh Editor** 🆕 | `Macaron/Mesh Editor メッシュ編集` | Select mesh triangles on the UV canvas or in the Scene View (with bidirectional highlight) to Delete, Detach to a sibling object, Flip Normals, or Mirror L↔R while preserving bones, BlendShapes, and VRCPhysBones, plus one-click restore to the original mesh asset |
| **Color Changer** | `Macaron/Color Changer` | One-click outfit, hair and eye recoloring with live preview and palettes. Non-destructive with NDMF, or baked export |
| **Sheer Hair** | `Macaron/Sheer Hair` | Eyes and brows show through the bangs, plus a fake hair shadow on the face only (NDMF, non-destructive). UV selections can be saved by name and reapplied in one click |
| **Eye AO Guard** | `Macaron/Eye AO Guard 白目のAO対策` | Adds a depth-only eye cover mesh (separate object or submesh) so screen-space AO no longer darkens the eye whites |
| **Edge Fade** | `Macaron/Edge Fade 眉・アイラインのぼかし` | Softens hard UV/texture edges for eyebrows and eyeliners with live preview and baked export |
| **Face Fix** 🆕 | `Macaron/Face Fix 顔のシェイプ修正` | Non-destructive NDMF eyelid & mouth BlendShape repair so face edits stay aligned across expressions and eye tracking |
| **Menu Studio** 🆕 | `Macaron/Menu Studio メニュー編集` | Visual VRChat expression menu editor with live Scene preview (toggles, FX layers, Radial, 2D stick, Cycle, Snapshot, and center titles) |
| **Neck Seam** | `Macaron/Neck Seam` | Blends color, normals, material and bone weights across the head-to-body neck seam |
| **Photo Craft** 🆕 | `Macaron/Photo Craft テクスチャ編集` | Paint and edit PSD or image layers, preview edits on the avatar, and save or bake lilToon main textures 1–3. Editor only |

### 🧩 Add-ons

| Folder | Description |
|---|---|
| **lilMCR PCSS** | Percentage-closer soft shadows from a dedicated spot light. Optional PCF (light) mode, base-color penumbra tint, one-click PCSS-Only setup for standard lilToon materials, and a no-shadow casting mask. Hardware comparison filtering makes the soft shadow about 1.4–1.9× faster. Menu: `Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | Compresses synced parameters with NDMF only when an avatar goes over VRChat's 256-bit limit. Otherwise it changes nothing. Menu: `Macaron/Param Compressor` |
| **Skin Press** 🆕 | Real-time VRChat Contacts deformation and NDMF `UV6` smooth-normal baker (`lilMCR_Indent`). Menu: `Macaron/Skin Press 肌のへこみ` |
| **Mesh Editor** 🆕 | Interactive UV & Scene View mesh triangle cutter, detacher, normal flipper and L↔R mirror (`lilMCR_MeshEditor`). Menu: `Macaron/Mesh Editor メッシュ編集` |
| **Color Changer / Sheer Hair / Neck Seam** | Independent modules. Keep or delete each one without affecting the core shader |

> [!TIP]
> Every add-on and tool module lives in its own folder. Delete the ones you don't need.

## 📦 Installation

**Requirements**

| Package | Required | Used for |
|---|:---:|---|
| [lilToon](https://github.com/lilxyzw/lilToon) 2.x | ✅ | Base shader |
| VRChat SDK (Avatars) | ✅ | Avatar upload, menus, Contacts. Skin Press needs **3.10.6 or later** (Material Contacts) |
| [Modular Avatar](https://modular-avatar.nadena.dev/) | ⭕ | Unified `lilMCR` in-game menus (Light Adjuster, World Shadow, Skin Press master switch); **Menu Studio** requires **1.10.0 or later** |
| [NDMF](https://github.com/bdunderscore/ndmf) | ⭕ | Param Compressor, Skin Press, non-destructive Color Changer, Sheer Hair, Eye AO Guard, Face Fix; **Menu Studio** requires **1.0.0 or later** |

**Steps**

1. Install lilToon in your project.
2. Download the `.unitypackage` from [Releases](https://github.com/IROHAuwu/lilMCR/releases) and import it.
   Or copy this repository's `Assets/!Macaron_edit` folder into your project's `Assets/`.

## 🚀 Quick start

1. Open `Macaron > lilMCR > Avatar Converter`.
2. Drag your avatar into the window and pick **Full Mode** or **PCSS-Only**.
3. Press convert. Fine-tune afterwards with `Batch Settings`, `lilMCR PCSS`, `Skin Press`, or `Mesh Editor`.

Generated assets go to `Assets/lilMCR/` (`ConvertedMaterials`, `Generated`, `ColorChanger`, `NeckSeam`, `MeshEditor`). Older `Assets/liltoon_MCR_*` paths are still read and restored.

**Photo Craft:** Choose a scene avatar, renderer and material in Photo Craft. Edits are previewed live; use **Save Separately** to make PNGs and a reopenable editing draft, or **Merge to Main 1** for supported materials. The layered PSD workflow targets 8-bit RGB PSD; Photoshop-only editable elements (such as text and smart objects) are not fully supported. Photo Craft provides Japanese and Traditional Chinese UI.

## 📁 Folder structure

```
Assets/!Macaron_edit/
├─ lilMCR/                  Main shader, inspector, converter, batch settings, World Shadow, Light Adjuster
├─ lilMCR_PCSS/             PCSS soft shadow add-on
├─ lilMCR_ParamCompressor/  NDMF parameter compressor
├─ lilMCR_MaskGenerator/    UV mask generator
├─ lilMCR_Indent/           Skin Press deformation, preview & NDMF smooth-normal baker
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

## 🌐 Languages

Every tool UI except Photo Craft is available in **English, 繁體中文, 日本語 and 한국어**, and follows the language selected in the lilToon inspector. Photo Craft provides **繁體中文 and 日本語** UI.

## 📜 License and credits

- **lilToon** by lilxyzw. See [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt)
- **UzumoreShader** by sigmal00 (MIT). The Uzumore feature follows its idea; the implementation in lilMCR is its own
- **ND Parameter Compressor** by sakuraimikoto33 (MIT), itself based on Laura's Param Compressor (MIT)
- **PhotoCraft** v0.24.6 by ArtCraft Team and contributors (MIT option), and Lucide / Feather icons. See [Photo Craft third-party notices](Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/ThirdPartyNotices.txt).

Full third-party notices are in the `THIRD_PARTY_NOTICES.txt` of each folder.

## 👤 Author

**Macaron_uwu** ([@IROHAuwu](https://github.com/IROHAuwu))

<div align="center">
<sub>Made with 💜 for VRChat avatars</sub>
</div>
