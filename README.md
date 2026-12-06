<div align="center">

# lilMCR

**A lilToon-based avatar shader and toolset for VRChat**

![version](https://img.shields.io/badge/version-v1.6.6-ff8fab)
![lilToon](https://img.shields.io/badge/lilToon-2.x-8ecae6)
![platform](https://img.shields.io/badge/VRChat-Avatar-b8a1ff)
![UI](https://img.shields.io/badge/UI-English%20%7C%20繁中%20%7C%20日本語%20%7C%20한국어-lightgrey)

**English** | [繁體中文](README.zh-TW.md)

</div>

lilMCR is a custom shader and modular avatar toolset for [lilToon](https://github.com/lilxyzw/lilToon) 2.x.
It preserves lilToon's look and settings while adding contact shadows, occlusion, depth rim light, part detail, light adjustment, PCSS soft shadows, and integrated non-destructive avatar tools.

## ✨ Features

### Shader
| Feature | Description |
|---|---|
| **Contact Shadow** | Tight shadows on the avatar that follow the light direction. The affected area can be limited with a mask |
| **Occlusion** | Darkens creases and areas where surfaces meet for more depth. Four methods (SSAO, Soft SSAO, GTAO, Ray March), with a Transparent Shadow Threshold slider for semi-transparent materials |
| **Depth Rim Light** | Crisp silhouette rim lighting driven by real foreground/background depth separation |
| **Part Detail** | Micro-detail textures and dedicated BRDF highlights for skin, cloth fiber, stockings, silk, knit, leather, brushed metal, hair strands, or your own normal map, plus Clearcoat/Wetness and Sheer/Denier |
| **Uzumore** | When a camera goes inside a mesh, vertices are pushed back in front of the camera so you can't see through it |
| **Local Only** | lilMCR effects are shown only on your own client; other players see regular lilToon |
| **PCSS-Only Mode (Zero Depth Overhead)** | Uses only 1 PCSS spot light (`Poor` rank) with `_MCR_NO_DEPTH_FX` compiling out depth sampling and omitting the depth light completely. Depth-dependent UI sections automatically lock with a 1-click install/restore button |
| **Adaptive Screen Quality** | Shadow and occlusion quality adjusts to how much of the screen the avatar covers |

All lilToon variants are supported (Opaque, Cutout, Transparent, Fur, Gem, Outline, Lite, Multi and more).

### Tools
Found under **`Macaron`** in the Unity menu bar. Avatar helper objects are organized cleanly under a single **`lilMCR/`** container on the avatar (with full backward compatibility and 1-click migration for legacy avatars).

| Tool | Menu | Description |
|---|---|---|
| **Avatar Converter** | `lilMCR/Avatar Converter` | Drop in an avatar, pick Full Mode or PCSS-Only Mode (1 light, zero depth cost), and convert lilToon materials in one click. Original materials are never modified |
| **Batch Settings** | `lilMCR/Batch Settings` | Edit every lilMCR (and lilToon) material on an avatar, folder, or project at once |
| **Light Adjuster** | Added from the converter / `Light Adjuster` | Adjust brightness, color temperature, saturation, and light direction from the VRChat menu (`lilMCR Light`), and toggle lilMCR on or off |
| **World Shadow** | `World Shadow` | Setup tool for local and remote world shadows |
| **Mask Generator** | `Mask Generator` | Paint mask textures directly on the UV layout without modifying meshes or source textures |
| **Color Changer** | `Color Changer` | Non-destructive NDMF outfit, hair, and eye recoloring (or baked export) with live preview and palettes |
| **Neck Seam** | `Neck Seam` | Smoothly blends head-to-body neck color, normal, material, and bone weights |
| **Sheer Hair** | `Sheer Hair` | Non-destructive NDMF eyes/brows through bangs and face-only fake hair shadows |

### Add-ons
| Folder | Description |
|---|---|
| **lilMCR PCSS** | Percentage-closer soft shadows from a dedicated spot light, with optional PCF (light) mode, base-color penumbra tint, PCSS-Only 1-click setup, and a PCSS no-shadow casting mask. Menu: `Macaron/lilMCR PCSS` |
| **lilMCR Param Compressor** | Non-destructive NDMF synced parameter compressor that activates only when an avatar exceeds VRChat's 256-bit limit |
| **lilMCR Color Changer / Neck Seam / Sheer Hair** | Independent tool modules that can be kept or removed individually without breaking core lilMCR |

Each add-on lives in its own folder. Delete the ones you don't need.

## 📦 Installation

**Requirements**
- [lilToon](https://github.com/lilxyzw/lilToon) 2.x
- VRChat SDK (Avatars)
- [Modular Avatar](https://modular-avatar.nadena.dev/) (for Light Adjuster and World Shadow in-game menus)
- [NDMF](https://github.com/bdunderscore/ndmf) (optional — for Param Compressor, non-destructive Color Changer, and Sheer Hair)

**Steps**
1. Install lilToon in your project.
2. Download from [Releases](https://github.com/IROHAuwu/lilMCR/releases), or download this repository.
3. Copy the `Assets/!Macaron_edit` folder into your Unity project's `Assets/` folder.

## 🚀 Quick start

1. Open `Macaron > lilMCR > Avatar Converter`.
2. Drag your avatar into the window and pick **Full Mode** or **PCSS-Only Mode**.
3. Press convert. Fine-tune afterwards with `Batch Settings` or `lilMCR PCSS`.

Generated assets are placed neatly under `Assets/lilMCR/` (`ConvertedMaterials`, `Generated`, `ColorChanger`, `NeckSeam`) while preserving full backward compatibility with legacy `Assets/liltoon_MCR_*` paths.

## 📁 Folder structure

```
Assets/!Macaron_edit/
├─ lilMCR/                  Main shader, inspector, converter, batch editor, World Shadow, Light Adjuster
├─ lilMCR_PCSS/             PCSS soft shadow add-on
├─ lilMCR_ParamCompressor/  NDMF parameter compressor
├─ lilMCR_MaskGenerator/    UV mask generator
├─ lilMCR_ColorChanger/     Non-destructive & baked outfit/hair/eye recolor tool
├─ lilMCR_NeckSeam/         Head-body neck seam blending tool
└─ lilMCR_SheerHair/        NDMF sheer bangs & fake hair shadow tool
```

## 🌐 Languages

All tool UIs are available in English, Traditional Chinese, Japanese, and Korean. By default they follow the language selected in the lilToon inspector.

## 📜 License and credits

- **lilToon** by lilxyzw. See [`LICENSE_lilToon.txt`](Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt)
- **UzumoreShader** by sigmal00 (MIT). The Uzumore feature follows its idea; the implementation in lilMCR is its own
- **ND Parameter Compressor** by sakuraimikoto33 (MIT), itself based on Laura's Param Compressor (MIT)

Full third-party notices are in the `THIRD_PARTY_NOTICES.txt` file of each folder.
