// Concise Multi-Language Strings for the Dedicated 3D WebGL2 Shader Lab (JA / ZH / EN / KO)
export const LAB_I18N = {
  ja: {
    navIntro: 'Intro',
    navShaders: 'コアシェーダー',
    navTools: 'ツール一覧',
    navLab: '3D 体験ラボ',
    browseToolsBtn: 'ツール一覧を見る',
    heroLeadA: 'VRChat アバターのための、',
    heroLeadB: '光影と改変のスタジオ。',
    showcaseHeading: 'コアシェーダー',
    indexHeading: 'ツール一覧',
    footerTag: 'lilToon 2.x 拡張シェーダー＆改変ツール集',
    enterLabBtn: '3D シェーダー体験を開く',
    enterLabTop: '3D 体験ラボ',
    exitLab: '← ホームへ戻る',
    tryInLab: '3D 体験ラボで試す',
    splitBefore: '標準 lilToon',
    splitAfter: 'lilMCR 適用',
    splitToggle: '前後比較',
    poseIdle: '待機動作',
    poseStatic: '静止',
    dropBtn: '.vrm / .glb',
    dropReset: 'Unity-Chan',
    dropOverlayTitle: '.vrm / .glb をドロップして試着',
    dropOverlaySub: 'ローカルメモリ内のみで処理されます',
    loadingModel: '3D モデルを読み込み中...',
    perfAuto: '自動保護',
    perfUltra: '高精細',
    perfBalanced: '標準',
    perfSaver: '軽量',
    sunPadLabel: '光源向き',
    indentHint: 'モデルをクリック・ドラッグして押し込み（右ドラッグで視点回転）',
    indentPinMode: 'ピン留め',
    indentClearPins: 'クリア',
    resetParams: 'リセット',
    uclNotice: '© Unity Technologies Japan/UCL',

    lighting: {
      studio: 'スタジオ',
      sunset: '夕暮れ',
      neon: 'ネオン',
      noon: '直射光'
    },

    presets: {
      balanced: '標準バランス',
      porcelain: '陶器ツヤ肌',
      nylon: 'シルク＆タイツ',
      warmPcss: '暖色アニメ半影',
      crispCel: 'くっきりセル調'
    },

    controls: {
      tabs: {
        core: 'メイン',
        pcss: 'PCSS',
        world: '接地影',
        sheer: '前髪透け',
        indent: '肌プレス'
      },
      occEnable: 'ソフト SSAO',
      occAmount: 'ソフト SSAO 強さ',
      occRadius: '遮蔽の広がり',
      depthRim: '深度リムライト',
      contactIntensity: '接触影の濃さ',
      skinKind: '部位質感',
      skinKinds: ['肌 (標準)', '布繊維', '法線マップ', 'ストッキング', 'シルク', 'ニット', 'レザー', 'ヘアライン金属', '髪の流れ'],
      gt7Tone: 'GT7 トーンマップ',

      pcssEnable: 'PCSS ソフト影',
      pcssLightSize: '光源サイズ (柔らかさ)',
      pcssStrength: '落影の濃さ',
      pcssPenumbra: '半影暖色ティント',

      wsEnable: 'ワールド接地影',
      wsStrength: '投影の濃さ',
      wsSoftness: 'エッジぼかし',

      shEnable: '前髪の瞳透け',
      shOpacity: '前髪の不透明度',
      shFakeShadow: '前髪の疑似影',
      shShadowOffset: '疑似影の距離',

      indEnable: '押し込み操作',
      indShape: '接触形状',
      indShapes: ['指先', '手のひら', '広め球体'],
      indDepth: 'へこみ深さ',
      indBlush: '圧迫チーク赤み'
    }
  },

  zh: {
    navIntro: 'Intro',
    navShaders: '核心著色器',
    navTools: '全部工具',
    navLab: '3D 體驗室',
    browseToolsBtn: '瀏覽全部工具',
    heroLeadA: '專為 VRChat 打造的',
    heroLeadB: '光影與改編工作室。',
    showcaseHeading: '核心著色器',
    indexHeading: '全部工具',
    footerTag: 'lilToon 2.x 擴充著色器與改編工具集',
    enterLabBtn: '開啟 3D 即時體驗室',
    enterLabTop: '3D 體驗室',
    exitLab: '← 返回首頁',
    tryInLab: '在 3D 體驗室試玩',
    splitBefore: '原版 lilToon',
    splitAfter: 'lilMCR 效果',
    splitToggle: '前後對比',
    poseIdle: '待機動作',
    poseStatic: '靜止',
    dropBtn: '.vrm / .glb',
    dropReset: 'Unity-Chan',
    dropOverlayTitle: '拖放 .vrm / .glb 角色即時試套',
    dropOverlaySub: '僅於本地瀏覽器記憶體運算，不會上傳檔案',
    loadingModel: '正在載入 3D 模型...',
    perfAuto: '自動保護',
    perfUltra: '極致',
    perfBalanced: '標準',
    perfSaver: '輕量',
    sunPadLabel: '光源方向',
    indentHint: '點擊或拖曳角色臉頰即可按壓凹陷（右鍵旋轉視角）',
    indentPinMode: '釘選按壓',
    indentClearPins: '清除',
    resetParams: '重置',
    uclNotice: '© Unity Technologies Japan/UCL',

    lighting: {
      studio: '棚拍柔光',
      sunset: '夕陽逆光',
      neon: '夜店霓虹',
      noon: '烈日硬影'
    },

    presets: {
      balanced: '標準平衡',
      porcelain: '水光陶瓷肌',
      nylon: '絲綢與絲襪',
      warmPcss: '暖調手繪半影',
      crispCel: '俐落賽璐璐'
    },

    controls: {
      tabs: {
        core: '主著色器',
        pcss: 'PCSS',
        world: '世界影',
        sheer: '透瀏海',
        indent: '觸碰壓痕'
      },
      occEnable: '軟 SSAO 遮蔽',
      occAmount: '軟 SSAO 強度',
      occRadius: '軟 SSAO 半徑',
      depthRim: '深度邊緣光',
      contactIntensity: '接觸陰影濃度',
      skinKind: '部位微質感',
      skinKinds: ['肌膚 (預設)', '布料纖維', '自訂法線', '絲襪', '絲綢緞面', '針織毛線', '皮革', '拉絲金屬', '髮絲天使環'],
      gt7Tone: 'GT7 色調映射',

      pcssEnable: 'PCSS 軟陰影',
      pcssLightSize: '光源半徑 (軟硬度)',
      pcssStrength: '落影濃度',
      pcssPenumbra: '雙色暖調半影',

      wsEnable: '世界環境接地影',
      wsStrength: '投影濃度',
      wsSoftness: '邊緣柔化',

      shEnable: '透瀏海顯眼',
      shOpacity: '瀏海不透明度',
      shFakeShadow: '瀏海疑似影',
      shShadowOffset: '疑似影偏移',

      indEnable: '滑鼠點擊按壓',
      indShape: '觸碰形狀',
      indShapes: ['手指尖', '手掌', '寬面軟球'],
      indDepth: '按壓深度',
      indBlush: '受壓泛紅'
    }
  },

  en: {
    navIntro: 'Intro',
    navShaders: 'Shaders',
    navTools: 'All tools',
    navLab: '3D Lab',
    browseToolsBtn: 'Browse tools',
    heroLeadA: 'Sculpted light and tools ',
    heroLeadB: 'for VRChat avatars.',
    showcaseHeading: 'Core shaders',
    indexHeading: 'All tools',
    footerTag: 'lilToon 2.x shader extensions & avatar toolkit',
    enterLabBtn: 'Open 3D Live Shader Lab',
    enterLabTop: '3D Lab',
    exitLab: '← Back to Home',
    tryInLab: 'Try in 3D Lab',
    splitBefore: 'Base lilToon',
    splitAfter: 'lilMCR On',
    splitToggle: 'Compare',
    poseIdle: 'Idle',
    poseStatic: 'Static',
    dropBtn: '.vrm / .glb',
    dropReset: 'Unity-Chan',
    dropOverlayTitle: 'Drop .vrm / .glb avatar to preview',
    dropOverlaySub: 'Processed strictly in local browser memory',
    loadingModel: 'Loading 3D avatar...',
    perfAuto: 'Auto',
    perfUltra: 'Ultra',
    perfBalanced: 'Balanced',
    perfSaver: 'Light',
    sunPadLabel: 'Light dir',
    indentHint: 'Click and drag on cheeks to press skin (Right-drag to orbit)',
    indentPinMode: 'Pin',
    indentClearPins: 'Clear',
    resetParams: 'Reset',
    uclNotice: '© Unity Technologies Japan/UCL',

    lighting: {
      studio: 'Studio',
      sunset: 'Sunset',
      neon: 'Neon',
      noon: 'Noon'
    },

    presets: {
      balanced: 'Balanced default',
      porcelain: 'Dewy porcelain',
      nylon: 'Silk & sheer',
      warmPcss: 'Warm penumbra',
      crispCel: 'Crisp cel'
    },

    controls: {
      tabs: {
        core: 'Core',
        pcss: 'PCSS',
        world: 'World',
        sheer: 'Sheer',
        indent: 'Indent'
      },
      occEnable: 'Soft SSAO',
      occAmount: 'Soft SSAO amount',
      occRadius: 'Soft SSAO radius',
      depthRim: 'Depth rim light',
      contactIntensity: 'Contact shadow',
      skinKind: 'Surface detail',
      skinKinds: ['Skin', 'Cloth fiber', 'Normal map', 'Stocking', 'Silk', 'Knit', 'Leather', 'Brushed metal', 'Hair strand'],
      gt7Tone: 'GT7 tone map',

      pcssEnable: 'PCSS soft shadow',
      pcssLightSize: 'Light size',
      pcssStrength: 'Shadow strength',
      pcssPenumbra: 'Penumbra warmth',

      wsEnable: 'World ground shadow',
      wsStrength: 'Shadow strength',
      wsSoftness: 'Edge softness',

      shEnable: 'Sheer bangs',
      shOpacity: 'Bangs opacity',
      shFakeShadow: 'Fake strand shadow',
      shShadowOffset: 'Shadow offset',

      indEnable: 'Touch skin press',
      indShape: 'Collider shape',
      indShapes: ['Fingertip', 'Palm', 'Wide sphere'],
      indDepth: 'Press depth',
      indBlush: 'Pressure blush'
    }
  },

  ko: {
    navIntro: 'Intro',
    navShaders: '코어 셰이더',
    navTools: '전체 도구',
    navLab: '3D 체험실',
    browseToolsBtn: '도구 둘러보기',
    heroLeadA: 'VRChat 아바타를 위한 ',
    heroLeadB: '빛과 그림자 스튜디오.',
    showcaseHeading: '코어 셰이더',
    indexHeading: '전체 도구',
    footerTag: 'lilToon 2.x 확장 셰이더 & 커스텀 툴킷',
    enterLabBtn: '3D 실시간 체험실 열기',
    enterLabTop: '3D 체험실',
    exitLab: '← 홈으로',
    tryInLab: '3D 체험실에서 테스트',
    splitBefore: '기본 lilToon',
    splitAfter: 'lilMCR 적용',
    splitToggle: '비교',
    poseIdle: '대기',
    poseStatic: '정지',
    dropBtn: '.vrm / .glb',
    dropReset: 'Unity-Chan',
    dropOverlayTitle: '.vrm / .glb 아바타 드롭',
    dropOverlaySub: '브라우저 로컬 메모리에서만 처리됩니다',
    loadingModel: '3D 모델 불러오는 중...',
    perfAuto: '자동',
    perfUltra: '울트라',
    perfBalanced: '표준',
    perfSaver: '경량',
    sunPadLabel: '광원 방향',
    indentHint: '모델의 볼을 클릭·드래그하여 눌러보세요 (우클릭 회전)',
    indentPinMode: '고정',
    indentClearPins: '해제',
    resetParams: '초기화',
    uclNotice: '© Unity Technologies Japan/UCL',

    lighting: {
      studio: '스튜디오',
      sunset: '노을',
      neon: '네온',
      noon: '직사광'
    },

    presets: {
      balanced: '표준 밸런스',
      porcelain: '도자기 피부',
      nylon: '실크 & 스타킹',
      warmPcss: '따뜻한 반영',
      crispCel: '선명한 셀'
    },

    controls: {
      tabs: {
        core: '메인',
        pcss: 'PCSS',
        world: '월드영',
        sheer: '앞머리',
        indent: '피부눌림'
      },
      occEnable: '소프트 SSAO',
      occAmount: '소프트 SSAO 강도',
      occRadius: '차폐 반경',
      depthRim: '깊이 림라이트',
      contactIntensity: '접촉 그림자',
      skinKind: '표면 질감',
      skinKinds: ['피부', '천 섬유', '노멀맵', '스타킹', '실크', '니트', '가죽', '브러시드 메탈', '머릿결'],
      gt7Tone: 'GT7 톤매핑',

      pcssEnable: 'PCSS 그림자',
      pcssLightSize: '광원 크기',
      pcssStrength: '그림자 농도',
      pcssPenumbra: '반영 난색 틴트',

      wsEnable: '월드 접지 그림자',
      wsStrength: '투영 농도',
      wsSoftness: '엣지 부드러움',

      shEnable: '앞머리 투과',
      shOpacity: '앞머리 불투명도',
      shFakeShadow: '앞머리 가짜 그림자',
      shShadowOffset: '그림자 거리',

      indEnable: '터치 피부 눌림',
      indShape: '접촉 형태',
      indShapes: ['손가락', '손바닥', '넓은 구체'],
      indDepth: '눌림 깊이',
      indBlush: '압박 홍조'
    }
  }
};
