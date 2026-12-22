// Lazy-loaded Licenses data for #licenses route
export const LICENSES = [
  {
    "id": "unity-chan-ucl",
    "name": "Unity-Chan (ユニティちゃん) 3D Model & Motion Data",
    "license": "Unity-Chan License (UCL) 2.0",
    "badgeType": "ref",
    "copyright": "© Unity Technologies Japan/UCL",
    "url": "https://unity-chan.com/contents/license_jp/",
    "modules": [
      "WebGL2 Lab"
    ],
    "sourceFiles": [
      "docs/assets/unitychan/unitychan.fbx",
      "docs/assets/unitychan/unitychan_WAIT00.fbx"
    ],
    "desc": {
      "ja": "本サイトの WebGL2 リアルタイムシェーダー実験室におけるデフォルトプレビューモデルおよび待機モーションは、ユニティちゃんライセンス条項（UCL 2.0）の「アセットストアおよび配布プラットフォームにおけるシェーダー・ツールのプレビュー利用」に基づき提供されています。© Unity Technologies Japan/UCL",
      "zh": "本站 WebGL2 即時渲染實驗室之預設展示角色模型與待機動作，係依據 Unity-Chan 授權條款（UCL 2.0）規範提供著色器與改模工具預覽使用。© Unity Technologies Japan/UCL",
      "en": "The default preview character model and idle motion in the WebGL2 interactive rendering lab are provided under the Unity-Chan License Terms (UCL 2.0). © Unity Technologies Japan/UCL",
      "ko": "본 사이트의 WebGL2 실시간 렌더링 실험실 기본 프리뷰 캐릭터 모델 및 대기 모션은 유니티짱 라이선스 조항(UCL 2.0)에 따라 제공됩니다. © Unity Technologies Japan/UCL"
    },
    "fullText": "© Unity Technologies Japan/UCL\nThis content is licensed under the \"Unity-Chan\" License Terms and Conditions 2.0.\nOfficial License Terms (JP): https://unity-chan.com/contents/license_jp/\nOfficial License Terms (EN): https://unity-chan.com/contents/license_en/"
  },
  {
    "id": "liltoon",
    "name": "lilToon",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright (c) 2020-2024 lilxyzw",
    "url": "https://github.com/lilxyzw/lilToon",
    "modules": [
      "lilMCR",
      "lilMCR_PCSS"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR/LICENSE_lilToon.txt",
      "Assets/!Macaron_edit/lilMCR_PCSS/THIRD_PARTY_NOTICES.txt"
    ],
    "desc": {
      "ja": "lilMCR（Macaron）および lilMCR PCSS は lilToon の公式カスタムシェーダーテンプレートを基盤として構築されています。custom.hlsl・custom_insert.hlsl（lil_common_macro.hlsl ベース）・MacaronLayerToneBaker.shader（lilToon 2.4.1 ltspass_baker.shader 派生）・各 .lilblock テンプレート・CustomInspector.cs の変換テンプレート部・生成された .lilcontainer シェーダーに lilToon 由来のコードが含まれます。",
      "zh": "lilMCR（Macaron）與 lilMCR PCSS 以 lilToon 官方自訂 Shader 範本為基礎建構。custom.hlsl、custom_insert.hlsl（基於 lil_common_macro.hlsl）、MacaronLayerToneBaker.shader（衍生自 lilToon 2.4.1 ltspass_baker.shader）、各 .lilblock 範本、CustomInspector.cs 的轉換範本區塊及產生的 .lilcontainer 著色器皆包含源自 lilToon 的程式碼。",
      "en": "lilMCR (Macaron) and lilMCR PCSS are custom shaders built on the official lilToon custom shader template. Derived code is included in custom.hlsl, custom_insert.hlsl (based on lil_common_macro.hlsl), MacaronLayerToneBaker.shader (derived from lilToon 2.4.1 ltspass_baker.shader), .lilblock templates, CustomInspector.cs, and generated .lilcontainer shader files.",
      "ko": "lilMCR(Macaron) 및 lilMCR PCSS는 lilToon 공식 커스텀 셰이더 템플릿을 기반으로 제작되었습니다. custom.hlsl, custom_insert.hlsl, MacaronLayerToneBaker.shader, .lilblock 템플릿, CustomInspector.cs 및 생성된 .lilcontainer 셰이더에 lilToon 파생 코드가 포함되어 있습니다."
    },
    "fullText": "MIT License\n\nCopyright (c) 2020-2024 lilxyzw\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  {
    "id": "gt7-tone",
    "name": "GT7 Tone Mapping (ICtCp / SDR)",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright (c) 2025 Polyphony Digital Inc.",
    "url": "https://blog.selfshadow.com/publications/s2025-shading-course/pdi/supplemental/gt7_tone_mapping.cpp",
    "modules": [
      "lilMCR"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR/mcr_gt7_tone.hlsl"
    ],
    "desc": {
      "ja": "K. Yasutomi, K. Suzuki & H. Uchimura (SIGGRAPH 2025) による Polyphony Digital GT7 Tone Mapping リファレンス 1.0（2025-08-10）を、リニア Rec.709 マテリアル向け SDR 固定定数・ベクトルカーブ・行列統合・D65 原色変換として mcr_gt7_tone.hlsl に適合させています。",
      "zh": "改編自 Polyphony Digital 的 GT7 Tone Mapping 參考實作 1.0（2025-08-10；K. Yasutomi, K. Suzuki & H. Uchimura, SIGGRAPH 2025），於 mcr_gt7_tone.hlsl 調整為適用於線性 Rec.709 材質的 SDR 固定常數、向量曲線、折疊矩陣與 D65 原色轉換。",
      "en": "Adapted from Polyphony Digital's GT7 Tone Mapping reference 1.0 (2025-08-10; K. Yasutomi, K. Suzuki & H. Uchimura, SIGGRAPH 2025) in mcr_gt7_tone.hlsl with fixed SDR constants, vector curve, folded matrices, D65 primary conversion, and Rec.709 gamut clipping.",
      "ko": "Polyphony Digital의 GT7 Tone Mapping 레퍼런스 1.0(2025-08-10, SIGGRAPH 2025)을 선형 Rec.709 머티리얼용 SDR 고정 상수 및 D65 색역 변환에 맞게 mcr_gt7_tone.hlsl로 적용했습니다."
    },
    "fullText": "MIT License\n\nCopyright (c) 2025 Polyphony Digital Inc.\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  {
    "id": "uzumore",
    "name": "UzumoreShader",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright (c) 2023 sigmal00",
    "url": "https://github.com/sigmal00/UzumoreShaderVPM",
    "modules": [
      "lilMCR"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR/THIRD_PARTY_NOTICES.txt"
    ],
    "desc": {
      "ja": "lilMCR の埋もれ機能（custom_insert.hlsl の Macaron_UzumoreOS / Macaron_UzumoreFS、MacaronUzumore.cs）は、カメラがメッシュ内部に入った際に頂点をカメラ前方へ押し戻す UzumoreShader のアイデアを参考にしています。実装自体は lilMCR 独自のものです。",
      "zh": "lilMCR 的埋入（Uzumore）功能（custom_insert.hlsl 的 Macaron_UzumoreOS / Macaron_UzumoreFS 與 MacaronUzumore.cs）參考了 sigmal00 的 UzumoreShader 構想（鏡頭進入網格內部時將頂點推回鏡頭前方）；實際程式碼為 lilMCR 自行撰寫。",
      "en": "The Uzumore feature in lilMCR (Macaron_UzumoreOS / Macaron_UzumoreFS in custom_insert.hlsl, MacaronUzumore.cs) follows the idea of UzumoreShader by sigmal00 (pushing vertices back in front of the camera when inside a mesh). The implementation in lilMCR is its own.",
      "ko": "lilMCR의 파묻힘(Uzumore) 기능은 카메라가 메시 내부로 들어갔을 때 정점을 카메라 앞으로 밀어내는 sigmal00의 UzumoreShader 아이디어를 참고했으며, 구현은 lilMCR 독자적으로 작성되었습니다."
    },
    "fullText": "MIT License\n\nCopyright (c) 2023 sigmal00\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  {
    "id": "detail-textures",
    "name": "Poly Haven & ambientCG Detail Textures",
    "license": "CC0 1.0 Universal",
    "badgeType": "cc0",
    "copyright": "Poly Haven / ambientCG (Public Domain Dedication)",
    "url": "https://polyhaven.com/",
    "modules": [
      "lilMCR"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR/THIRD_PARTY_NOTICES.txt"
    ],
    "desc": {
      "ja": "部位ディテール用の同梱テクスチャ（Textures/MCR_*.png）は、以下の CC0 1.0 素材を lilMCR の RGBA ディテール形式（RG = タンジェント空間ノーマル XY、B = キャビティ、A = 色変化）へチャンネルパックして収録しています。※ MCR_HairDetail.png は lilMCR 独自のオリジナルテクスチャです。",
      "zh": "部位細節內建貼圖（Textures/MCR_*.png）係將下列 CC0 1.0 素材重新通道打包為 lilMCR 的 RGBA 格式（RG = 切線空間法線 XY、B = 縫隙凹陷、A = 色彩變化）後隨套件發佈。※ MCR_HairDetail.png 為 lilMCR 原創無縫髮流貼圖。",
      "en": "Bundled Part Detail textures (Textures/MCR_*.png) are channel-packed into lilMCR's RGBA detail format (RG = tangent-space normal XY, B = cavity, A = color variation) from the following CC0 1.0 Universal sources. MCR_HairDetail.png is an original seamless texture created for lilMCR.",
      "ko": "부위 디테일 내장 텍스처(Textures/MCR_*.png)는 아래 CC0 1.0 소재를 lilMCR의 RGBA 디테일 형식(RG=탄젠트 노멀 XY, B=캐비티, A=색상 변화)으로 채널 패킹해 포함했습니다. (MCR_HairDetail.png는 lilMCR 오리지널 텍스처)"
    },
    "items": [
      {
        "label": "MCR_StockingDetail.png",
        "text": "Derived from \"Cotton Jersey\" (cotton_jersey) by Poly Haven — CC0 1.0 Universal",
        "url": "https://polyhaven.com/a/cotton_jersey"
      },
      {
        "label": "MCR_SilkDetail.png",
        "text": "Derived from \"Crepe Satin\" (crepe_satin) by Poly Haven — CC0 1.0 Universal",
        "url": "https://polyhaven.com/a/crepe_satin"
      },
      {
        "label": "MCR_KnitDetail.png",
        "text": "Derived from \"Knitted Fleece\" (knitted_fleece) by Poly Haven — CC0 1.0 Universal",
        "url": "https://polyhaven.com/a/knitted_fleece"
      },
      {
        "label": "MCR_LeatherDetail.png",
        "text": "Derived from \"Leather 026\" (Leather026) by ambientCG — CC0 1.0 Universal",
        "url": "https://ambientcg.com/view?id=Leather026"
      },
      {
        "label": "MCR_BrushedMetalDetail.png",
        "text": "Derived from \"Metal 009\" (Metal009) by ambientCG — CC0 1.0 Universal",
        "url": "https://ambientcg.com/view?id=Metal009"
      }
    ],
    "fullText": "CC0 1.0 Universal (Public Domain Dedication)\n\n- MCR_StockingDetail.png: Derived from \"Cotton Jersey\" (cotton_jersey) by Poly Haven\n  (https://polyhaven.com/a/cotton_jersey), CC0 1.0 Universal.\n- MCR_SilkDetail.png: Derived from \"Crepe Satin\" (crepe_satin) by Poly Haven\n  (https://polyhaven.com/a/crepe_satin), CC0 1.0 Universal.\n- MCR_KnitDetail.png: Derived from \"Knitted Fleece\" (knitted_fleece) by Poly Haven\n  (https://polyhaven.com/a/knitted_fleece), CC0 1.0 Universal.\n- MCR_LeatherDetail.png: Derived from \"Leather 026\" (Leather026) by ambientCG\n  (https://ambientcg.com/view?id=Leather026), CC0 1.0 Universal.\n- MCR_BrushedMetalDetail.png: Derived from \"Metal 009\" (Metal009) by ambientCG\n  (https://ambientcg.com/view?id=Metal009), CC0 1.0 Universal.\n\nChannel-packed into lilMCR's RGBA detail format (RG = tangent-space normal XY, B = cavity,\nA = color variation) for bundled distribution.\n- MCR_HairDetail.png: Original seamless hair-strand detail texture created for lilMCR."
  },
  {
    "id": "unity-pcss",
    "name": "UnityPCSS & PCSS Public References",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright (c) 2017 Lucas Norr",
    "url": "https://github.com/TheMasonX/UnityPCSS",
    "modules": [
      "lilMCR_PCSS"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR_PCSS/THIRD_PARTY_NOTICES.txt"
    ],
    "desc": {
      "ja": "lilMCR PCSS のソフトシャドウ（Percentage-Closer Soft Shadows）実装は、UnityPCSS（MIT）および以下の公開資料を参考にしています。",
      "zh": "lilMCR PCSS 的軟陰影（Percentage-Closer Soft Shadows）實作參考了 UnityPCSS（MIT）與下列公開技術文獻。",
      "en": "The PCSS (percentage-closer soft shadows) implementation in lilMCR PCSS references UnityPCSS (MIT) along with the following public technical papers.",
      "ko": "lilMCR PCSS의 소프트 섀도우 구현은 UnityPCSS(MIT) 및 아래 공개 기술 문헌을 참고했습니다."
    },
    "items": [
      {
        "label": "NVIDIA (2005)",
        "text": "R. Fernando, \"Percentage-Closer Soft Shadows\", NVIDIA, 2005"
      },
      {
        "label": "SIGGRAPH 2014",
        "text": "J. Jimenez, \"Next Generation Post Processing in Call of Duty: Advanced Warfare\" (Interleaved Gradient Noise), SIGGRAPH 2014"
      },
      {
        "label": "UnityPCSS",
        "text": "TheMasonX / Lucas Norr — MIT License",
        "url": "https://github.com/TheMasonX/UnityPCSS"
      }
    ],
    "fullText": "MIT License\n\nCopyright (c) 2017 Lucas Norr\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  {
    "id": "param-compressor",
    "name": "ND Parameter Compressor / Laura's Param Compressor",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright (c) 2025 sakuraimikoto33 / Copyright (c) 2025 Laura",
    "url": "https://github.com/sakuraimikoto33/ParamCompressor",
    "modules": [
      "lilMCR_ParamCompressor"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR_ParamCompressor/THIRD_PARTY_NOTICES.txt"
    ],
    "desc": {
      "ja": "lilMCR_ParamCompressor のビルドパス（Editor/MacaronParamCompressorPass.cs）は、Laura's Param Compressor をベースとした ND Parameter Compressor（いずれも MIT License）から移植しています。",
      "zh": "lilMCR_ParamCompressor 的建置流程（Editor/MacaronParamCompressorPass.cs）移植自以 Laura's Param Compressor 為基礎的 ND Parameter Compressor（兩者皆採 MIT License）。",
      "en": "The NDMF build pass in Editor/MacaronParamCompressorPass.cs is ported from ND Parameter Compressor, which is based on Laura's Param Compressor (both licensed under the MIT License).",
      "ko": "Editor/MacaronParamCompressorPass.cs의 빌드 패스는 Laura's Param Compressor를 기반으로 한 ND Parameter Compressor(모두 MIT License)에서 포팅되었습니다."
    },
    "fullText": "MIT License\n\nCopyright (c) 2025 sakuraimikoto33\n\nThis project includes or uses software originally developed by:\nCopyright (c) 2025 Laura\nLicensed under the MIT License.\n\nThe following is the original license notice:\n\nCopyright (c) 2025 Laura\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  {
    "id": "oklab",
    "name": "OKLab Color Space & sRGB Gamut Clipping",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright (c) 2021 Björn Ottosson",
    "url": "https://bottosson.github.io/",
    "modules": [
      "lilMCR_ColorChanger"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR_ColorChanger/THIRD_PARTY_NOTICES.txt"
    ],
    "desc": {
      "ja": "Color Changer（Editor/CCMath.cs、Editor/Shaders/MacaronColorChanger.shader）で Björn Ottosson の OKLab 色空間および sRGB ガマットクリッピング（MIT）を使用しています。また色クラスタリングには Mean Shift アルゴリズム（Comaniciu & Meer, 2002；アルゴリズムのみ参照、コード転載なし）を使用しています。",
      "zh": "Color Changer（Editor/CCMath.cs 與 Editor/Shaders/MacaronColorChanger.shader）採用 Björn Ottosson 的 OKLab 色彩空間與 sRGB 色域裁切（MIT），並參考 Mean Shift 演算法（Comaniciu & Meer, 2002；僅參考演算法，未複製程式碼）。",
      "en": "Used in Color Changer (Editor/CCMath.cs and Editor/Shaders/MacaronColorChanger.shader) for OKLab perceptual color space and sRGB gamut clipping (MIT). Also references the Mean Shift algorithm (Comaniciu & Meer, 2002; algorithm only, no code copied).",
      "ko": "Color Changer(CCMath.cs, MacaronColorChanger.shader)에 Björn Ottosson의 OKLab 색 공간 및 sRGB 색역 클리핑(MIT)을 사용하며, Mean Shift 알고리즘(Comaniciu & Meer, 2002, 알고리즘만 참고)을 활용합니다."
    },
    "items": [
      {
        "label": "OKLab (2020)",
        "text": "Björn Ottosson, \"A perceptual color space for image processing\" (2020)",
        "url": "https://bottosson.github.io/"
      },
      {
        "label": "sRGB Gamut Clipping (2021)",
        "text": "Björn Ottosson, \"sRGB gamut clipping\" (2021) — MIT License",
        "url": "https://bottosson.github.io/"
      },
      {
        "label": "Mean Shift (2002)",
        "text": "D. Comaniciu and P. Meer, \"Mean Shift: A Robust Approach Toward Feature Space Analysis\", IEEE TPAMI 24(5), 2002 (Algorithm only; no code copied)"
      }
    ],
    "fullText": "MIT License\n\nCopyright (c) 2021 Björn Ottosson\n\nPermission is hereby granted, free of charge, to any person obtaining a copy of this software and\nassociated documentation files (the \"Software\"), to deal in the Software without restriction,\nincluding without limitation the rights to use, copy, modify, merge, publish, distribute,\nsublicense, and/or sell copies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all copies or\nsubstantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT\nNOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND\nNONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES\nOR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN\nCONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE."
  },
  {
    "id": "photocraft",
    "name": "PhotoCraft v0.24.6",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright (c) 2026 ArtCraft Team and the PhotoCraft contributors",
    "url": "https://github.com/storytold/photocraft/tree/v0.24.6",
    "modules": [
      "lilMCR_PhotoCraft"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/ThirdPartyNotices.txt"
    ],
    "desc": {
      "ja": "Photo Craft（lilMCR_PhotoCraft）では、PhotoCraft v0.24.6（MIT を選択）の Studio テーマ・ツールレール・levels_q / levels_gamma・一部グリフ・8-bit RGB ブレンドおよび塗りつぶし式（psblend.rs）・丸筆プロファイルと soft_exp（paint/src/lib.rs）・カバレッジ累積（paint/src/render.rs）・ゆがみアルゴリズム（liquify.rs）を Unity 向けに適合して使用しています。Unity エディター UI および PSD 入出力はアップストリームとは別実装です。",
      "zh": "Photo Craft（lilMCR_PhotoCraft）選用 PhotoCraft v0.24.6 的 MIT 授權，將其 Studio 主題、工具列、levels_q / levels_gamma、部分圖示字形、8-bit RGB 混合與填滿公式（psblend.rs）、圓筆刷曲線與 soft_exp（paint/src/lib.rs）、覆蓋率累積（paint/src/render.rs）與液化演算法（liquify.rs）改編至 Unity；Unity 編輯器介面與 PSD 讀寫非上游程式本身。",
      "en": "lilMCR_PhotoCraft adapts PhotoCraft v0.24.6 (under the MIT License option) for Unity: Studio theme, tool rail, levels_q / levels_gamma, selected glyphs, 8-bit RGB blend & Fill formulas (psblend.rs), round-tip profile & soft_exp (paint/src/lib.rs), coverage accumulation (paint/src/render.rs), and liquify algorithm (liquify.rs). The Unity editor and PSD I/O are not the upstream application.",
      "ko": "lilMCR_PhotoCraft는 PhotoCraft v0.24.6(MIT 선택)의 Studio 테마, 툴 레일, levels_q/levels_gamma, 8-bit RGB 블렌드 및 채우기 수식(psblend.rs), 브러시 프로필/커버리지(paint), 유동화 알고리즘(liquify.rs)을 Unity에 맞게 적용했습니다."
    },
    "fullText": "MIT License\n\nCopyright (c) 2026 ArtCraft Team and the PhotoCraft contributors\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  {
    "id": "lucide-feather",
    "name": "Lucide Icons & Feather Icons",
    "license": "ISC / MIT License",
    "badgeType": "isc",
    "copyright": "Copyright (c) 2026 Lucide Icons and Contributors / Copyright (c) 2013-present Cole Bemis",
    "url": "https://github.com/lucide-icons/lucide",
    "modules": [
      "lilMCR_PhotoCraft"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/ThirdPartyNotices.txt",
      "Assets/!Macaron_edit/lilMCR_PhotoCraft/Editor/LiquifyPointer-LICENSE.txt"
    ],
    "desc": {
      "ja": "Photo Craft のツールアイコン（LiquifyPointer 等を含む）に Lucide アイコン（ISC License）および Feather プロジェクト由来のアイコン（MIT License）を使用しています。",
      "zh": "Photo Craft 的工具列圖示（含 LiquifyPointer 等）使用 Lucide 圖示（ISC License）以及衍生自 Feather 專案之圖示（MIT License）。",
      "en": "Photo Craft uses Lucide icons (ISC License, including LiquifyPointer) and Feather-derived icons (MIT License) for its editor UI.",
      "ko": "Photo Craft의 도구 아이콘(LiquifyPointer 포함)에 Lucide 아이콘(ISC License) 및 Feather 프로젝트 파생 아이콘(MIT License)을 사용합니다."
    },
    "fullText": "Lucide icons (including Feather-derived icons) — https://github.com/lucide-icons/lucide\nISC License\n\nCopyright (c) 2026 Lucide Icons and Contributors\n\nPermission to use, copy, modify, and/or distribute this software for any\npurpose with or without fee is hereby granted, provided that the above\ncopyright notice and this permission notice appear in all copies.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\" AND THE AUTHOR DISCLAIMS ALL WARRANTIES\nWITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF\nMERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR\nANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES\nWHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN\nACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF\nOR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.\n\n---\n\nThe following Lucide icons are derived from the Feather project:\n\nairplay, alert-circle, alert-octagon, alert-triangle, aperture, arrow-down-circle, arrow-down-left, arrow-down-right, arrow-down, arrow-left-circle, arrow-left, arrow-right-circle, arrow-right, arrow-up-circle, arrow-up-left, arrow-up-right, arrow-up, at-sign, calendar, cast, check, chevron-down, chevron-left, chevron-right, chevron-up, chevrons-down, chevrons-left, chevrons-right, chevrons-up, circle, clipboard, clock, code, columns, command, compass, corner-down-left, corner-down-right, corner-left-down, corner-left-up, corner-right-down, corner-right-up, corner-up-left, corner-up-right, crosshair, database, divide-circle, divide-square, dollar-sign, download, external-link, feather, frown, hash, headphones, help-circle, info, italic, key, layout, life-buoy, link-2, link, loader, lock, log-in, log-out, maximize, meh, minimize, minimize-2, minus-circle, minus-square, minus, monitor, moon, more-horizontal, more-vertical, move, music, navigation-2, navigation, octagon, pause-circle, percent, plus-circle, plus-square, plus, power, radio, rss, search, server, share, shopping-bag, sidebar, smartphone, smile, square, table-2, tablet, target, terminal, trash-2, trash, triangle, tv, type, upload, x-circle, x-octagon, x-square, x, zoom-in, zoom-out\n\nThe MIT License (MIT) (for the icons listed above)\n\nCopyright (c) 2013-present Cole Bemis\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  {
    "id": "skin-press-ref",
    "name": "Skin Press (lilMCR_Indent) — Octahedral Normal Encoding",
    "license": "Reference / Original",
    "badgeType": "ref",
    "copyright": "Original lilMCR extension (Cigolle et al., 2014 reference)",
    "url": "",
    "modules": [
      "lilMCR_Indent"
    ],
    "sourceFiles": [
      "Assets/!Macaron_edit/lilMCR_Indent/THIRD_PARTY_NOTICES.txt"
    ],
    "desc": {
      "ja": "lilMCR_Indent（Skin Press）は lilMCR 向けに作成されたオリジナル拡張モジュールです。VRChat Avatars SDK の Contact システム（VRCContactSender / VRCContactReceiver Material Contacts）と連携し、UV6 スムース法線格納に標準的な八面体単位ベクトル符号化（Cigolle et al., 2014, \"A Survey of Efficient Representations for Independent Unit Vectors\", JCGT）を使用しています。",
      "zh": "lilMCR_Indent（Skin Press）為專為 lilMCR 開發的原創擴充模組，整合 VRChat Avatars SDK Contact 系統（VRCContactSender / VRCContactReceiver Material Contacts），並採用標準八面體單位向量編碼（Cigolle et al., 2014, \"A Survey of Efficient Representations for Independent Unit Vectors\", JCGT）儲存 UV6 平滑法線。",
      "en": "lilMCR_Indent (Skin Press) is an original extension created for lilMCR. It integrates with the VRChat Avatars SDK Contact system (VRCContactSender / VRCContactReceiver Material Contacts) and uses standard octahedral unit-vector encoding (Cigolle et al., 2014, \"A Survey of Efficient Representations for Independent Unit Vectors\", JCGT) for UV6 smooth-normal storage.",
      "ko": "lilMCR_Indent(Skin Press)는 lilMCR용 오리지널 확장 모듈로, VRChat Avatars SDK Contact 시스템과 연동하며 UV6 스무스 노멀 저장에 표준 팔면체 단위 벡터 인코딩(Cigolle et al., 2014, JCGT)을 사용합니다."
    },
    "fullText": "lilMCR Contact Indent (lilMCR_Indent) - third party notices\n\nThis module is an original extension created for lilMCR (Macaron).\nIt integrates with the VRChat Avatars SDK Contact system (VRCContactSender / VRCContactReceiver\nMaterial Contacts) and uses standard octahedral unit-vector encoding (Cigolle et al., 2014,\n\"A Survey of Efficient Representations for Independent Unit Vectors\", JCGT) for UV6 smooth-normal\nstorage."
  },
  {
    "id": "threejs-vrm",
    "name": "Three.js & @pixiv/three-vrm (WebGL2 Viewer Runtime)",
    "license": "MIT License",
    "badgeType": "mit",
    "copyright": "Copyright © 2010-2025 Three.js authors / Copyright (c) 2019 Pixiv Inc.",
    "url": "https://github.com/mrdoob/three.js",
    "modules": [
      "WebGL2 Lab"
    ],
    "sourceFiles": [
      "docs/index.html"
    ],
    "desc": {
      "ja": "WebGL2 インタラクティブ実験室の 3D 描画基盤および .glb / .vrm アバターのドラッグ＆ドロップ読み込みに Three.js と @pixiv/three-vrm（いずれも MIT License）を使用しています。lilMCR 本体 UnityPackage には含まれません。",
      "zh": "WebGL2 互動實驗室採用 Three.js 與 @pixiv/three-vrm（皆為 MIT License）負責瀏覽器端 3D 管線與本地 .glb / .vrm 模型拖放載入（不包含於 lilMCR UnityPackage 本體內）。",
      "en": "Used strictly in the web showcase for WebGL2 rendering and local client-side .glb / .vrm avatar drag-and-drop preview (not bundled inside the lilMCR UnityPackage).",
      "ko": "웹 쇼케이스의 WebGL2 렌더링 및 로컬 .glb / .vrm 아바타 드래그 앤 드롭 미리보기에 Three.js 및 @pixiv/three-vrm(모두 MIT License)을 사용합니다."
    },
    "fullText": "MIT License\n\nCopyright © 2010-2025 Three.js authors\nCopyright (c) 2019 Pixiv Inc.\n\nPermission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the \"Software\"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software."
  }
];
