// Multi-language dictionary for the Flagship Product Site, Scrollytelling & WebGL2 Rendering Lab (JA / ZH / EN / KO)
export const LAB_I18N = {
  ja: {
    navLab: '3D 実験室',
    navStory: 'コア機能',
    navTools: '全ツール図鑑',
    heroTitle: 'VRChat アバターの光影をブラウザでそのまま体験',
    heroSub: 'Unity を開かずに lilMCR の遮蔽・PCSS・ワールド影・前髪透け・肌のへこみを実機シェーダーで検証できます。',
    heroCtaLab: 'フル画面 3D 実験室を開く',
    splitBefore: '標準 lilToon 基底',
    splitAfter: 'lilMCR フル適用',
    splitToggle: '前後比較',
    fullLabEnter: '全画面モード',
    fullLabExit: 'ページ表示へ戻る',
    poseIdle: '待機モーション',
    poseStatic: '静止ポーズ',
    dropBtn: '.vrm / .glb 読込',
    dropReset: 'Unity-Chan に戻す',
    dropOverlayTitle: '.vrm / .glb アバターをドロップして即座に試着',
    dropOverlaySub: 'ローカルメモリ内のみで処理され、外部サーバーへ送信されることはありません。',
    loadingModel: '3D モデルとシェーダーを準備中...',
    modelReady: '読込完了',
    perfLabel: '描画品質',
    perfAuto: '自動保護',
    perfUltra: '高精細',
    perfBalanced: '標準',
    perfSaver: '軽量',
    sunPadLabel: '光源の向き (ドラッグ)',
    indentHint: 'モデル上をクリック・ドラッグして指で押し込み (右クリックで視点回転)',
    indentPinMode: '押し込みピン留め',
    indentClearPins: 'ピン全解除',
    inspectorTitle: 'シェーダー調整',
    presetLabel: 'スタイルプリセット',
    advExpand: '詳細 HLSL パラメータを展開',
    advCollapse: '詳細パラメータを閉じる',
    resetParams: '初期値に戻す',
    tryInLab: '3D 実験室で試す',
    toolsHeading: 'すべてのシェーダーと改変ツール',
    toolsSub: '15 種類の非破壊ツールとシェーダー拡張。カードを選択すると詳細な使い方と Unity 模擬操作を確認できます。',
    uclNotice: '© Unity Technologies Japan/UCL — デフォルト 3D プレビューモデルはユニティちゃんライセンス条項 (UCL 2.0) に基づき提供されています。',

    lighting: {
      label: 'ライティング環境',
      studio: 'スタジオ柔光',
      sunset: '夕暮れ逆光',
      neon: 'クラブネオン',
      noon: '直射ハード光'
    },

    presets: {
      balanced: '標準バランス',
      porcelain: '陶器ツヤ肌',
      nylon: 'シルク＆40Dタイツ',
      warmPcss: '暖色アニメ半影',
      crispCel: 'くっきりセル調'
    },

    chapters: [
      {
        id: 'core',
        title: '立体感を生む 4 種の遮蔽と微細肌質感',
        desc: 'GTAO・Ray March・ソフト SSAO・SSAO の 4 方式に加え、距離に応じた接触陰影の彩度暖色化、9 種類の部位ディテール（毛穴・繊維・タイツ・シルク・クリアコート）、GT7 トーンマッピングを 1 パスに統合。',
        focusLabel: 'lilMCR メインシェーダー'
      },
      {
        id: 'pcss',
        title: '距離で自然に溶ける PCSS と手描き風半影',
        desc: '遮蔽物からの距離を Blocker Search で計測し、髪先はシャープに、肩へ落ちる影は柔らかくぼかします。境界に 2 色の半影ティントを乗せることで、肌が灰色にくすむのを防ぎます。',
        focusLabel: 'lilMCR PCSS ソフトシャドウ'
      },
      {
        id: 'world',
        title: 'ワールドの床と壁に落ちる自分のシルエット',
        desc: '専用正投影深度と Vogel 9 点フィルタにより、ワールド側の床や壁の折れ目に沿って自然な接地影を投影。ステンシルビット 128 でアバター自身への二重乗算を完全に除外します。',
        focusLabel: 'World Shadow ワールド影'
      },
      {
        id: 'sheer',
        title: '5 段階ステンシルで前髪から瞳だけを透かす',
        desc: '顔・目眉マスク・疑似影・最前面深度（HairDepth）・半透明前髪を正確な順序で描画。裏側の髪束が透けて重なる破綻を防ぎ、横顔では 3 段階 Bayer ディザで自然に不透明へ戻ります。',
        focusLabel: 'Sheer Hair 前髪透け＆疑似影'
      },
      {
        id: 'indent',
        title: '指先で触れた瞬間にへこみ、赤みが差す肌',
        desc: 'UV6 八面体スムース法線と五次 C2 プロファイルにより、メッシュの継ぎ目を割らずに滑らかなへこみ・周囲の盛り上がり・圧迫チーク・手の接近影をリアルタイムに再現します。',
        focusLabel: 'Skin Press 接触インデント'
      }
    ],

    controls: {
      tabs: {
        core: 'メイン',
        pcss: 'PCSS',
        world: '接地影',
        sheer: '前髪透け',
        indent: '肌プレス'
      },
      occEnable: '環境光遮蔽 (AO)',
      occMethod: 'AO 方式',
      occMethods: ['SSAO', 'Ray March', 'GTAO', 'ソフト SSAO'],
      occAmount: '遮蔽の強さ',
      contactEnable: 'コンタクトシャドウ',
      contactIntensity: '接触影の濃さ',
      contactLength: '接触影の長さ (m)',
      contactWarmth: '影境界の彩度暖色',
      skinEnable: '部位ディテール質感',
      skinKind: '素材タイプ',
      skinKinds: ['肌 (毛穴・血管)', '布繊維', '法線マップ', 'ストッキング', 'シルク', 'ニット', 'レザー', 'ヘアライン金属', '髪の流れ'],
      skinSpecular: '微細ハイライト',
      skinScatter: '肌サブサーフェス散乱',
      skinCoat: 'クリアコート・濡れ感',
      skinSheer: 'タイツ透け感 (デニール)',
      depthRim: '深度リムライト強度',
      lightTemp: 'ライト色温度 (寒⇄暖)',
      fixedBright: '明るさ固定 (ネオン耐性)',
      gt7Tone: 'GT7 トーンマッピング',

      pcssEnable: 'PCSS ソフトシャドウ',
      pcssMode: 'フィルタ方式',
      pcssModes: ['PCSS (距離可変)', 'PCF (均一軽量)'],
      pcssStrength: '落影の濃さ',
      pcssLightSize: '光源サイズ・柔らかさ',
      pcssPenumbra: '半影暖色ティント',
      pcssBlocker: 'ブロッカー探索範囲 (m)',
      pcssMinBlur: '最小ぼかし (px)',
      pcssQuality: 'サンプリング品質',

      wsEnable: 'ワールド接地影',
      wsStrength: '投影の濃さ',
      wsSoftness: 'エッジの柔らかさ',
      wsTintWarm: '透過カラー明度',
      wsRes: 'キャプチャ解像度',

      shEnable: '前髪の瞳透け',
      shOpacity: '前髪の不透明度',
      shAngleFade: '横顔の自動フェード',
      shFadeEnd: 'フェード終了角度 (°)',
      shFakeShadow: '前髪の疑似影',
      shShadowOffset: '疑似影の距離 (mm)',

      indEnable: 'マウス押し込み操作',
      indShape: '接触形状',
      indShapes: ['指先 (6mm)', '手のひら', '大きめ球体'],
      indDepth: '最大へこみ深さ (mm)',
      indSoftness: '周辺の柔らかさ (mm)',
      indBulge: '周囲のぷに盛り上がり',
      indBlush: '圧迫チーク赤み',
      indBlushMode: '赤みブレンド',
      indBlushModes: ['ソフト血色', '乗算', '暖色散乱'],
      indProxShadow: '手の接近シャドウ'
    }
  },

  zh: {
    navLab: '3D 實驗室',
    navStory: '核心渲染',
    navTools: '全工具圖鑑',
    heroTitle: '免開 Unity 直接在瀏覽器體驗真實 lilMCR 光影',
    heroSub: '即時測試環境遮蔽、PCSS 軟陰影、世界落影、透瀏海與手指按壓凹陷，視覺表現無限貼近 Unity 實機。',
    heroCtaLab: '展開全螢幕 3D 實驗室',
    splitBefore: '原版 lilToon 基底',
    splitAfter: 'lilMCR 全功能開啟',
    splitToggle: '分屏對比',
    fullLabEnter: '全螢幕實驗室',
    fullLabExit: '返回產品頁',
    poseIdle: '呼吸待機動作',
    poseStatic: '靜止標準姿勢',
    dropBtn: '載入 .vrm / .glb',
    dropReset: '還原 Unity-Chan',
    dropOverlayTitle: '放開滑鼠即可套用你的 .vrm / .glb 角色模型',
    dropOverlaySub: '全程於瀏覽器本地記憶體運算，絕不上傳任何模型檔案。',
    loadingModel: '正在載入 3D 角色與編譯 WebGL2 著色器...',
    modelReady: '就緒',
    perfLabel: '渲染品質',
    perfAuto: '自動保護',
    perfUltra: '極致',
    perfBalanced: '平衡',
    perfSaver: '輕量',
    sunPadLabel: '主光源方向 (拖曳)',
    indentHint: '直接在模型臉頰或肩膀點擊・拖曳即可按出凹陷（右鍵旋轉視角）',
    indentPinMode: '釘選按壓點',
    indentClearPins: '清除釘選',
    inspectorTitle: '即時參數面板',
    presetLabel: '一鍵風格預設',
    advExpand: '展開進階 HLSL 參數',
    advCollapse: '收合進階參數',
    resetParams: '重置目前參數',
    tryInLab: '在 3D 實驗室試玩',
    toolsHeading: '完整 15 款著色器與改模工具圖鑑',
    toolsSub: '點選任一卡片即可查看完整教學步驟、常見問題與互動式 Unity 2022.3 模擬視窗。',
    uclNotice: '© Unity Technologies Japan/UCL · 預設 3D 預覽角色模型係依 Unity-Chan 授權條款 (UCL 2.0) 提供展示。',

    lighting: {
      label: '打光情境',
      studio: '棚拍柔光',
      sunset: '夕陽逆光',
      neon: '夜店霓虹',
      noon: '烈日硬影'
    },

    presets: {
      balanced: '官方標準平衡',
      porcelain: '白皙水光肌',
      nylon: '絲綢與 40D 絲襪',
      warmPcss: '暖調手繪半影',
      crispCel: '俐落賽璐璐'
    },

    chapters: [
      {
        id: 'core',
        title: '四種真實深度遮蔽與九種微細部位質感',
        desc: '內建 GTAO、Ray March、柔和 SSAO 與標準 SSAO，結合接觸陰影邊緣暖色飽和帶、9 種微紋理材質（毛孔微血管、布料、絲襪丹尼數、清漆濕潤感）與 GT7 色調映射。',
        focusLabel: 'lilMCR 主著色器'
      },
      {
        id: 'pcss',
        title: '隨距離自然化開的 PCSS 與雙色手繪半影',
        desc: '透過 Blocker Search 精算遮擋距離，髮梢貼臉處俐落清晰、落於肩頸處自然柔化；獨創亮暗雙色半影著色（Penumbra Tint），徹底告別死灰膚色。',
        focusLabel: 'lilMCR PCSS 軟陰影'
      },
      {
        id: 'world',
        title: '精準貼合世界地板與牆角摺線的立體落影',
        desc: '以正交深度捕捉搭配 Vogel 9 點旋轉濾波，讓角色剪影自然投射於地板與立牆轉折處，並藉由 Stencil Bit 128 完美排除角色自身不重複壓暗。',
        focusLabel: 'World Shadow 世界影'
      },
      {
        id: 'sheer',
        title: '五階段硬體 Stencil 讓雙眼自然透出瀏海',
        desc: '嚴格重現臉部標記、眼眉遮罩、瀏海假影、最前層深度（HairDepth）與半透明髮片順序，杜絕內層後髮穿幫，轉至側面時以 3 階 Bayer 抖動平滑恢復不透明。',
        focusLabel: 'Sheer Hair 透瀏海與假影'
      },
      {
        id: 'indent',
        title: '滑鼠指尖觸碰瞬間凹陷並泛起自然紅暈',
        desc: '即時烘焙 UV6 八面體焊接平滑法線並執行五次多項式 C2 形變，呈現無裂縫的柔軟凹窩、周圍肉感隆起、受壓腮紅與手部接近暗影。',
        focusLabel: 'Skin Press 觸碰壓痕'
      }
    ],

    controls: {
      tabs: {
        core: '主著色器',
        pcss: 'PCSS',
        world: '世界影',
        sheer: '透瀏海',
        indent: '觸碰壓痕'
      },
      occEnable: '環境光遮蔽 (AO)',
      occMethod: '遮蔽演算法',
      occMethods: ['SSAO', 'Ray March', 'GTAO', '柔和 SSAO'],
      occAmount: '遮蔽強度',
      contactEnable: '螢幕空間接觸陰影',
      contactIntensity: '接觸影濃度',
      contactLength: '接觸影長度 (m)',
      contactWarmth: '陰影邊緣飽和暖色',
      skinEnable: '部位微紋理質感',
      skinKind: '材質種類',
      skinKinds: ['肌膚 (毛孔・微血管)', '布料纖維', '自訂法線', '絲襪', '絲綢緞面', '針織毛線', '皮革', '拉絲金屬', '髮絲天使環'],
      skinSpecular: '微細高光強度',
      skinScatter: '肌膚次表面散射',
      skinCoat: '清漆光澤與濕潤感',
      skinSheer: '絲襪透膚感 (丹尼數)',
      depthRim: '深度輪廓光強度',
      lightTemp: '光線色溫 (冷⇄暖)',
      fixedBright: '恆定亮度 (抗夜店偏色)',
      gt7Tone: 'GT7 色調映射',

      pcssEnable: 'PCSS 軟陰影',
      pcssMode: '濾波模式',
      pcssModes: ['PCSS (距離漸變)', 'PCF (固定輕量)'],
      pcssStrength: '落影濃度',
      pcssLightSize: '光源半徑 (軟硬度)',
      pcssPenumbra: '雙色半影暖調',
      pcssBlocker: '遮擋搜尋範圍 (m)',
      pcssMinBlur: '最小柔化半徑 (px)',
      pcssQuality: '取樣品質檔位',

      wsEnable: '世界環境接地影',
      wsStrength: '投影強度',
      wsSoftness: '邊緣柔化半徑',
      wsTintWarm: '陰影透射明度',
      wsRes: '深度貼圖解析度',

      shEnable: '透瀏海眼眉顯現',
      shOpacity: '瀏海不透明度',
      shAngleFade: '側面視角自動淡出',
      shFadeEnd: '側面淡出角度 (°)',
      shFakeShadow: '瀏海投射假影',
      shShadowOffset: '假影偏移距離 (mm)',

      indEnable: '滑鼠點擊按壓互動',
      indShape: '觸碰器形狀',
      indShapes: ['手指尖 (6mm)', '手掌膠囊體', '寬面軟球'],
      indDepth: '最大按壓深度 (mm)',
      indSoftness: '邊緣柔化寬度 (mm)',
      indBulge: '體積守恆隆起環',
      indBlush: '受壓泛紅強度',
      indBlushMode: '泛紅混合模式',
      indBlushModes: ['柔和血色', '色彩乘算', '暖調散射'],
      indProxShadow: '手部接近陰影'
    }
  },

  en: {
    navLab: '3D Lab',
    navStory: 'Core Shaders',
    navTools: 'All 15 Tools',
    heroTitle: 'Test authentic lilMCR avatar shaders live in your browser',
    heroSub: 'Experience screen-space occlusion, PCSS soft shadows, World Shadow, Sheer Hair, and interactive Skin Press without opening Unity.',
    heroCtaLab: 'Open Fullscreen 3D Lab',
    splitBefore: 'Base lilToon',
    splitAfter: 'lilMCR Full Stack',
    splitToggle: 'Split compare',
    fullLabEnter: 'Fullscreen Lab',
    fullLabExit: 'Back to page',
    poseIdle: 'Idle motion',
    poseStatic: 'Static pose',
    dropBtn: 'Load .vrm / .glb',
    dropReset: 'Reset to Unity-Chan',
    dropOverlayTitle: 'Drop your .vrm or .glb avatar to preview instantly',
    dropOverlaySub: 'Processed strictly in local browser memory. Nothing is uploaded.',
    loadingModel: 'Preparing 3D avatar and compiling WebGL2 shaders...',
    modelReady: 'Ready',
    perfLabel: 'Quality',
    perfAuto: 'Auto guard',
    perfUltra: 'Ultra',
    perfBalanced: 'Balanced',
    perfSaver: 'Light',
    sunPadLabel: 'Key light direction',
    indentHint: 'Click and drag on cheeks or shoulders to press skin (Right-drag to orbit)',
    indentPinMode: 'Pin press points',
    indentClearPins: 'Clear pins',
    inspectorTitle: 'Shader controls',
    presetLabel: 'Look presets',
    advExpand: 'Show advanced HLSL sliders',
    advCollapse: 'Hide advanced sliders',
    resetParams: 'Reset defaults',
    tryInLab: 'Try in 3D Lab',
    toolsHeading: 'Complete suite of 15 shaders and avatar tools',
    toolsSub: 'Select any module below to explore step-by-step guides, troubleshooting FAQs, and interactive Unity 2022.3 simulations.',
    uclNotice: '© Unity Technologies Japan/UCL · Default 3D preview model is provided under the Unity-Chan License Terms (UCL 2.0).',

    lighting: {
      label: 'Lighting scene',
      studio: 'Studio soft',
      sunset: 'Sunset rim',
      neon: 'Club neon',
      noon: 'Harsh sun'
    },

    presets: {
      balanced: 'Balanced default',
      porcelain: 'Dewy porcelain',
      nylon: 'Silk & 40D sheer',
      warmPcss: 'Warm anime penumbra',
      crispCel: 'Crisp cel shade'
    },

    chapters: [
      {
        id: 'core',
        title: 'Four depth occlusion engines and micro-surface skin',
        desc: 'Combines GTAO, Ray March, Soft SSAO, and classic SSAO with warm penumbra contact shadows, nine physical micro-detail materials, clearcoat wetness, and SIGGRAPH 2025 GT7 tone mapping.',
        focusLabel: 'lilMCR Core Shader'
      },
      {
        id: 'pcss',
        title: 'Distance-hardening PCSS with dual-tone penumbra tint',
        desc: 'True blocker search keeps hair-tip shadows crisp near the face while melting softly across the shoulders. Dual light-and-shadow penumbra tinting prevents muddy gray skin.',
        focusLabel: 'lilMCR PCSS Soft Shadows'
      },
      {
        id: 'world',
        title: 'Grounded avatar silhouettes across world floors and walls',
        desc: 'Projects an orthographic depth capture onto studio floors and corner walls with a rotated 9-tap Vogel disk while stencil bit 128 keeps the avatar itself untouched.',
        focusLabel: 'World Shadow'
      },
      {
        id: 'sheer',
        title: 'Five-pass hardware stencil bangs without sorting glitches',
        desc: 'Draws face marks, eye-and-brow masks, strand fake shadows, nearest-layer HairDepth, and translucent bangs in strict stencil order with 3-step Bayer side-angle fade.',
        focusLabel: 'Sheer Hair'
      },
      {
        id: 'indent',
        title: 'Tactile C2 skin indentation with live pressure blush',
        desc: 'Decodes welded octahedral smooth normals in UV6 to deform cheeks and limbs seamlessly with volume-preserving bulge rings, pressure blush, and hand proximity shadows.',
        focusLabel: 'Skin Press Indent'
      }
    ],

    controls: {
      tabs: {
        core: 'Core',
        pcss: 'PCSS',
        world: 'World',
        sheer: 'Sheer',
        indent: 'Indent'
      },
      occEnable: 'Ambient occlusion',
      occMethod: 'AO method',
      occMethods: ['SSAO', 'Ray March', 'GTAO', 'Soft SSAO'],
      occAmount: 'Occlusion amount',
      contactEnable: 'Contact shadow',
      contactIntensity: 'Shadow intensity',
      contactLength: 'Shadow length (m)',
      contactWarmth: 'Edge warmth tint',
      skinEnable: 'Micro-surface detail',
      skinKind: 'Material kind',
      skinKinds: ['Skin', 'Cloth fiber', 'Normal map', 'Stocking', 'Silk', 'Knit', 'Leather', 'Brushed metal', 'Hair strand'],
      skinSpecular: 'Micro highlight',
      skinScatter: 'Subsurface scatter',
      skinCoat: 'Clearcoat & wetness',
      skinSheer: 'Sheer denier rim',
      depthRim: 'Depth rim intensity',
      lightTemp: 'Color temperature',
      fixedBright: 'Fixed brightness',
      gt7Tone: 'GT7 tone mapping',

      pcssEnable: 'PCSS soft shadows',
      pcssMode: 'Shadow mode',
      pcssModes: ['PCSS (Variable)', 'PCF (Uniform)'],
      pcssStrength: 'Shadow strength',
      pcssLightSize: 'Light size (softness)',
      pcssPenumbra: 'Penumbra warm tint',
      pcssBlocker: 'Blocker range (m)',
      pcssMinBlur: 'Minimum blur (px)',
      pcssQuality: 'Filter quality',

      wsEnable: 'World ground shadow',
      wsStrength: 'Projection strength',
      wsSoftness: 'Vogel softness',
      wsTintWarm: 'Transmission brightness',
      wsRes: 'Capture resolution',

      shEnable: 'Sheer bangs reveal',
      shOpacity: 'Bangs opacity',
      shAngleFade: 'Side-view angle fade',
      shFadeEnd: 'Fade end angle (°)',
      shFakeShadow: 'Bangs fake shadow',
      shShadowOffset: 'Shadow offset (mm)',

      indEnable: 'Interactive touch press',
      indShape: 'Collider shape',
      indShapes: ['Fingertip (6mm)', 'Palm capsule', 'Wide sphere'],
      indDepth: 'Max dent depth (mm)',
      indSoftness: 'Edge softness (mm)',
      indBulge: 'Volume bulge ring',
      indBlush: 'Pressure blush',
      indBlushMode: 'Blush blend',
      indBlushModes: ['Soft blush', 'Multiply', 'Warm scatter'],
      indProxShadow: 'Proximity shadow'
    }
  },

  ko: {
    navLab: '3D 실험실',
    navStory: '핵심 렌더링',
    navTools: '전체 도구 도감',
    heroTitle: 'Unity 없이 브라우저에서 바로 체험하는 lilMCR 광원 실험실',
    heroSub: '차폐(AO), PCSS 소프트 섀도우, 월드 그림자, 앞머리 투과, 피부 눌림 효과를 실제 WebGL2 셰이더로 즉시 테스트하세요.',
    heroCtaLab: '전체 화면 3D 실험실 열기',
    splitBefore: '기본 lilToon',
    splitAfter: 'lilMCR 전체 적용',
    splitToggle: '화면 분할 비교',
    fullLabEnter: '전체 화면 모드',
    fullLabExit: '페이지로 돌아가기',
    poseIdle: '대기 모션',
    poseStatic: '정지 포즈',
    dropBtn: '.vrm / .glb 불러오기',
    dropReset: 'Unity-Chan 복원',
    dropOverlayTitle: '.vrm / .glb 아바타 파일을 드롭하여 즉시 테스트',
    dropOverlaySub: '모든 처리는 브라우저 로컬 메모리에서만 수행되며 서버로 전송되지 않습니다.',
    loadingModel: '3D 아바타 및 WebGL2 셰이더 준비 중...',
    modelReady: '준비 완료',
    perfLabel: '렌더링 품질',
    perfAuto: '자동 보호',
    perfUltra: '울트라',
    perfBalanced: '표준',
    perfSaver: '경량',
    sunPadLabel: '주광원 방향 (드래그)',
    indentHint: '모델의 볼이나 어깨를 클릭·드래그하여 눌러보세요 (우클릭 시점 회전)',
    indentPinMode: '눌림 위치 고정',
    indentClearPins: '고정 해제',
    inspectorTitle: '실시간 셰이더 제어',
    presetLabel: '스타일 프리셋',
    advExpand: '고급 HLSL 파라미터 펼치기',
    advCollapse: '고급 파라미터 접기',
    resetParams: '기본값 복원',
    tryInLab: '3D 실험실에서 체험',
    toolsHeading: '15종 셰이더 및 아바타 개변 도구 전체 도감',
    toolsSub: '카드를 클릭하면 상세 사용법, 자주 묻는 질문, 인터랙티브 Unity 2022.3 시뮬레이터를 확인할 수 있습니다.',
    uclNotice: '© Unity Technologies Japan/UCL · 기본 3D 프리뷰 모델은 유니티짱 라이선스 조항 (UCL 2.0)에 따라 제공됩니다.',

    lighting: {
      label: '조명 프리셋',
      studio: '스튜디오 소프트',
      sunset: '노을 역광',
      neon: '클럽 네온',
      noon: '강한 직사광'
    },

    presets: {
      balanced: '표준 밸런스',
      porcelain: '촉촉 도자기 피부',
      nylon: '실크 & 40D 스타킹',
      warmPcss: '따뜻한 반영 틴트',
      crispCel: '선명한 셀 셰이딩'
    },

    chapters: [
      {
        id: 'core',
        title: '4가지 깊이 차폐와 9가지 부위별 미세 질감',
        desc: 'GTAO, Ray March, 소프트 SSAO, SSAO 및 컨택트 섀도우 경계 채도 보정, 9종 미세 텍스처(피부 모공, 스타킹, 실크, 클리어코트), GT7 톤매핑을 통합했습니다.',
        focusLabel: 'lilMCR 메인 셰이더'
      },
      {
        id: 'pcss',
        title: '거리에 따라 자연스럽게 번지는 PCSS와 투톤 반영',
        desc: 'Blocker Search로 거리를 계산해 앞머리 끝은 선명하고 어깨 그림자는 부드럽게 표현하며, 2색 반영 틴트로 피부가 칙칙해지는 현상을 막아줍니다.',
        focusLabel: 'lilMCR PCSS 소프트 섀도우'
      },
      {
        id: 'world',
        title: '월드 바닥과 벽면을 따라 떨어지는 실시간 그림자',
        desc: '직교 깊이 캡처와 Vogel 9탭 필터로 바닥과 벽 모서리에 자연스러운 그림자를 투영하며 스텐실 비트 128로 아바타 본체는 완벽히 제외합니다.',
        focusLabel: 'World Shadow 월드 그림자'
      },
      {
        id: 'sheer',
        title: '5단계 하드웨어 스텐실로 앞머리 너머 눈동자 투과',
        desc: '얼굴 마크, 눈·눈썹 마스크, 가짜 그림자, 최전면 깊이(HairDepth), 반투명 앞머리를 정확한 순서로 그려 뒷머리 겹침 오류 없이 깔끔하게 투과합니다.',
        focusLabel: 'Sheer Hair 앞머리 투과'
      },
      {
        id: 'indent',
        title: '손끝이 닿는 순간 부드럽게 눌리고 홍조가 도는 피부',
        desc: 'UV6 팔면체 스무스 노멀과 C2 곡선 변형으로 심 갈라짐 없이 매끄러운 눌림, 주변 볼륨 융기, 압박 홍조 및 손 접근 그림자를 재현합니다.',
        focusLabel: 'Skin Press 피부 눌림'
      }
    ],

    controls: {
      tabs: {
        core: '메인',
        pcss: 'PCSS',
        world: '월드영',
        sheer: '앞머리',
        indent: '피부눌림'
      },
      occEnable: '환경광 차폐 (AO)',
      occMethod: 'AO 방식',
      occMethods: ['SSAO', 'Ray March', 'GTAO', '소프트 SSAO'],
      occAmount: '차폐 강도',
      contactEnable: '컨택트 섀도우',
      contactIntensity: '접촉 그림자 농도',
      contactLength: '접촉 그림자 길이 (m)',
      contactWarmth: '그림자 경계 난색화',
      skinEnable: '부위 미세 질감',
      skinKind: '재질 종류',
      skinKinds: ['피부', '천 섬유', '노멀맵', '스타킹', '실크', '니트', '가죽', '브러시드 메탈', '머릿결'],
      skinSpecular: '미세 하이라이트',
      skinScatter: '피부 산란광',
      skinCoat: '클리어코트 & 젖음',
      skinSheer: '스타킹 데니어 투과',
      depthRim: '뎁스 림라이트 강도',
      lightTemp: '색온도 (한⇄난)',
      fixedBright: '밝기 고정 (네온 보호)',
      gt7Tone: 'GT7 톤매핑',

      pcssEnable: 'PCSS 소프트 섀도우',
      pcssMode: '필터 모드',
      pcssModes: ['PCSS (거리 가변)', 'PCF (균일 경량)'],
      pcssStrength: '그림자 강도',
      pcssLightSize: '광원 크기 (부드러움)',
      pcssPenumbra: '반영 난색 틴트',
      pcssBlocker: '블로커 탐색 범위 (m)',
      pcssMinBlur: '최소 블러 (px)',
      pcssQuality: '샘플링 품질',

      wsEnable: '월드 접지 그림자',
      wsStrength: '투영 강도',
      wsSoftness: '엣지 부드러움',
      wsTintWarm: '투과 색상 명도',
      wsRes: '캡처 해상도',

      shEnable: '앞머리 눈 투과',
      shOpacity: '앞머리 불투명도',
      shAngleFade: '측면 시야 자동 페이드',
      shFadeEnd: '페이드 종료 각도 (°)',
      shFakeShadow: '앞머리 가짜 그림자',
      shShadowOffset: '그림자 오프셋 (mm)',

      indEnable: '마우스 터치 눌림',
      indShape: '접촉 형태',
      indShapes: ['손가락 끝 (6mm)', '손바닥 캡슐', '넓은 구체'],
      indDepth: '최대 눌림 깊이 (mm)',
      indSoftness: '주변 부드러움 (mm)',
      indBulge: '주변 볼륨 융기',
      indBlush: '압박 홍조 강도',
      indBlushMode: '홍조 블렌드',
      indBlushModes: ['소프트 혈색', '곱하기', '난색 산란'],
      indProxShadow: '손 접근 그림자'
    }
  }
};
