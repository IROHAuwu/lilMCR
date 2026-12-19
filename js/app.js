// Master Application Orchestrator for lilMCR Flagship Product Site & WebGL2 Rendering Lab
// Connects:
// - 4-Language i18n (JA default / ZH-TW / EN / KO)
// - Living WebGL2 Avatar Stage (`LilMCRLabRenderer`)
// - 5-Chapter Scrollytelling Camera & Shader Choreography
// - Progressive Parameter Inspector (1-Click Presets + Core Controls + Collapsible HLSL Drawer)
// - Hardware `gl.scissor` Split-Screen Slider & 2D Hemisphere Sun Pad
// - Local Drag-and-Drop `.vrm` / `.glb` Avatar Preview
// - Complete 15-Tool Reference Hub + Mini Unity 2022.3 Simulator + Changelog + Licenses

import { UI } from './docs-data.js';
import { LAB_I18N } from './i18n-lab.js';
import { createDocsHub } from './docs-hub.js';
import { DEFAULT_PARAMS, LOOK_PRESETS } from './engine/sh-presets.js';
import { LilMCRLabRenderer } from './engine/lilmcr-renderer.js';

const BRAND_MARK_SVG = `
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" aria-hidden="true">
    <rect x="2.5" y="2.5" width="19" height="19" rx="6" stroke="currentColor" stroke-width="1.8" />
    <path d="M7.5 14.5C7.5 11.2 10.2 8.5 13.5 8.5C15.1 8.5 16.5 9.1 17.5 10.1" stroke="#A89BF9" stroke-width="2" stroke-linecap="round"/>
    <circle cx="13.5" cy="13.5" r="2.6" fill="#8B7CF6" />
  </svg>
`;

const CHAPTER_IDS = ['core', 'pcss', 'world', 'sheer', 'indent'];

function initApp() {
  // 1. Language state (default Japanese per VRChat / BOOTH primary audience, with saved preference)
  let currentLang = 'ja';
  try {
    const saved = localStorage.getItem('lilmcr_lang');
    if (saved && LAB_I18N[saved]) currentLang = saved;
  } catch (e) {}

  let activeChapter = 'core';
  let activeInspectorTab = 'core';
  let activePreset = 'balanced';
  let advExpanded = false;
  let isFullscreenLab = false;
  let splitActive = true;
  let splitRatio = 0.28;
  let customAvatarLoaded = false;

  // DOM References
  const topbar = document.getElementById('topbar');
  const skipLink = document.getElementById('skipLink');
  const brandLogoSlot = document.getElementById('brandLogoSlot');
  const footerLogoSlot = document.getElementById('footerLogoSlot');
  const brandHomeBtn = document.getElementById('brandHomeBtn');
  const mobileMenuBtn = document.getElementById('mobileMenuBtn');
  const navLabBtn = document.getElementById('navLabBtn');
  const navStoryLink = document.getElementById('navStoryLink');
  const navToolsLink = document.getElementById('navToolsLink');
  const langSelect = document.getElementById('langSelect');
  const changelogNavBtn = document.getElementById('changelogNavBtn');
  const licensesNavBtn = document.getElementById('licensesNavBtn');
  const dlBtn = document.getElementById('dlBtn');

  const heroTitle = document.getElementById('heroTitle');
  const heroSub = document.getElementById('heroSub');
  const heroFullLabBtn = document.getElementById('heroFullLabBtn');

  const scrollySection = document.getElementById('scrollySection');
  const toolsSection = document.getElementById('toolsSection');
  const labWorkbench = document.getElementById('labWorkbench');
  const glCanvas = document.getElementById('glCanvas');

  const splitOverlay = document.getElementById('splitOverlay');
  const splitBeforeLbl = document.getElementById('splitBeforeLbl');
  const splitAfterLbl = document.getElementById('splitAfterLbl');
  const splitLine = document.getElementById('splitLine');
  const splitToggleBtn = document.getElementById('splitToggleBtn');
  const splitToggleText = document.getElementById('splitToggleText');

  const sunPad = document.getElementById('sunPad');
  const sunDot = document.getElementById('sunDot');
  const sunPadLabel = document.getElementById('sunPadLabel');

  const perfSelect = document.getElementById('perfSelect');
  const optPerfAuto = document.getElementById('optPerfAuto');
  const optPerfUltra = document.getElementById('optPerfUltra');
  const optPerfBalanced = document.getElementById('optPerfBalanced');
  const optPerfSaver = document.getElementById('optPerfSaver');
  const fpsReadout = document.getElementById('fpsReadout');

  const avatarFileInput = document.getElementById('avatarFileInput');
  const uploadAvatarBtn = document.getElementById('uploadAvatarBtn');
  const uploadAvatarText = document.getElementById('uploadAvatarText');
  const resetAvatarBtn = document.getElementById('resetAvatarBtn');
  const fullscreenLabBtn = document.getElementById('fullscreenLabBtn');
  const fullscreenLabText = document.getElementById('fullscreenLabText');

  const fsInspectorMount = document.getElementById('fsInspectorMount');
  const indentHintText = document.getElementById('indentHintText');

  const envStudioBtn = document.getElementById('envStudioBtn');
  const envSunsetBtn = document.getElementById('envSunsetBtn');
  const envNeonBtn = document.getElementById('envNeonBtn');
  const envNoonBtn = document.getElementById('envNoonBtn');
  const poseIdleBtn = document.getElementById('poseIdleBtn');
  const poseStaticBtn = document.getElementById('poseStaticBtn');

  const dropOverlayTitle = document.getElementById('dropOverlayTitle');
  const dropOverlaySub = document.getElementById('dropOverlaySub');
  const stageLoader = document.getElementById('stageLoader');
  const stageLoaderText = document.getElementById('stageLoaderText');

  const storyChaptersMount = document.getElementById('storyChaptersMount');
  const footerLicBtn = document.getElementById('footerLicBtn');
  const footerClBtn = document.getElementById('footerClBtn');
  const uclNoticeText = document.getElementById('uclNoticeText');

  if (brandLogoSlot) brandLogoSlot.innerHTML = BRAND_MARK_SVG;
  if (footerLogoSlot) footerLogoSlot.innerHTML = BRAND_MARK_SVG;
  if (langSelect) langSelect.value = currentLang;

  function tLab() {
    return LAB_I18N[currentLang] || LAB_I18N.ja;
  }
  function tUI() {
    return UI[currentLang] || UI.ja;
  }
  function esc(s) {
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  }

  // 2. Initialize WebGL2 Multi-Pass Lab Renderer
  const labRenderer = new LilMCRLabRenderer({
    canvas: glCanvas,
    onFpsUpdate: (fps) => {
      if (fpsReadout) fpsReadout.textContent = `${fps} FPS`;
    },
    onLoadState: (loading) => {
      if (!stageLoader) return;
      stageLoader.classList.toggle('is-hidden', !loading);
    },
    onQualityAutoStep: () => {
      // Auto guard adjusted internal tier seamlessly
    }
  });

  // Single live Inspector Panel node shared between inline chapter & fullscreen floating dock
  const inspectorRoot = document.createElement('div');
  inspectorRoot.className = 'inspector-panel';

  // 3. Initialize 15-Tool Documentation Hub
  const docsHub = createDocsHub({
    getLang: () => currentLang,
    setLang: (nextLang) => applyLanguage(nextLang),
    onJumpToLabChapter: (chapterId) => {
      docsHub.navigate('home');
      setFullscreenLab(false);
      requestAnimationFrame(() => {
        activateChapter(chapterId, { focusCamera: true, scrollIntoView: true });
      });
    },
    onRouteChange: (route) => {
      if (route !== 'home' && isFullscreenLab) {
        setFullscreenLab(false);
      }
      if (route === 'home') {
        requestAnimationFrame(() => labRenderer.handleResize());
      }
    }
  });

  // 4. Sun Hemisphere Pad Synchronization
  function syncSunPadDot() {
    if (!sunDot) return;
    const { azimuthDeg, elevationDeg } = labRenderer.getSunAngles();
    const az = (azimuthDeg * Math.PI) / 180;
    const el = (elevationDeg * Math.PI) / 180;
    const horiz = Math.cos(el);
    const nx = Math.sin(az) * horiz;
    const ny = Math.cos(az) * horiz;
    sunDot.style.left = `${50 + nx * 42}%`;
    sunDot.style.top = `${50 + ny * 42}%`;
  }

  function bindSunPad() {
    if (!sunPad) return;
    let draggingSun = false;

    const updateFromEvent = (e) => {
      const rect = sunPad.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return;
      const cx = rect.left + rect.width * 0.5;
      const cy = rect.top + rect.height * 0.5;
      let nx = (e.clientX - cx) / (rect.width * 0.42);
      let ny = (e.clientY - cy) / (rect.height * 0.42);
      const r = Math.hypot(nx, ny);
      if (r > 1.0) {
        nx /= r;
        ny /= r;
      }
      const clampedR = Math.min(1.0, r);
      const elevationDeg = Math.max(8, (Math.acos(clampedR * 0.95) * 180) / Math.PI);
      const azimuthDeg = (Math.atan2(nx, ny) * 180) / Math.PI;
      labRenderer.setSunAngles(azimuthDeg, elevationDeg);
      syncSunPadDot();
    };

    sunPad.addEventListener('pointerdown', (e) => {
      draggingSun = true;
      sunPad.setPointerCapture(e.pointerId);
      updateFromEvent(e);
    });
    sunPad.addEventListener('pointermove', (e) => {
      if (!draggingSun) return;
      updateFromEvent(e);
    });
    const endDrag = () => { draggingSun = false; };
    sunPad.addEventListener('pointerup', endDrag);
    sunPad.addEventListener('pointercancel', endDrag);
  }

  // 5. Split-Screen Scissor Slider & Keyboard Control
  function updateSplitUI() {
    const pct = Math.round(splitRatio * 100);
    if (splitOverlay) splitOverlay.classList.toggle('is-active', splitActive);
    if (splitToggleBtn) {
      splitToggleBtn.classList.toggle('is-active', splitActive);
      splitToggleBtn.setAttribute('aria-pressed', String(splitActive));
    }
    if (splitLine) {
      splitLine.style.left = `${pct}%`;
      splitLine.setAttribute('aria-valuenow', String(pct));
    }
    labRenderer.setSplitScreen(splitActive, splitRatio);
  }

  function bindSplitSlider() {
    if (splitToggleBtn) {
      splitToggleBtn.addEventListener('click', () => {
        splitActive = !splitActive;
        updateSplitUI();
      });
    }
    if (!splitLine || !labWorkbench) return;

    let draggingSplit = false;
    const setFromClientX = (clientX) => {
      const rect = labWorkbench.getBoundingClientRect();
      if (rect.width <= 0) return;
      splitRatio = Math.max(0.05, Math.min(0.95, (clientX - rect.left) / rect.width));
      updateSplitUI();
    };

    splitLine.addEventListener('pointerdown', (e) => {
      e.stopPropagation();
      draggingSplit = true;
      splitLine.setPointerCapture(e.pointerId);
    });
    splitLine.addEventListener('pointermove', (e) => {
      if (!draggingSplit) return;
      setFromClientX(e.clientX);
    });
    const stopSplit = () => { draggingSplit = false; };
    splitLine.addEventListener('pointerup', stopSplit);
    splitLine.addEventListener('pointercancel', stopSplit);

    splitLine.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowLeft') {
        e.preventDefault();
        splitRatio = Math.max(0.05, splitRatio - 0.04);
        updateSplitUI();
      } else if (e.key === 'ArrowRight') {
        e.preventDefault();
        splitRatio = Math.min(0.95, splitRatio + 0.04);
        updateSplitUI();
      } else if (e.key === 'Home') {
        e.preventDefault();
        splitRatio = 0.08;
        updateSplitUI();
      } else if (e.key === 'End') {
        e.preventDefault();
        splitRatio = 0.92;
        updateSplitUI();
      }
    });
  }

  // 6. Progressive Parameter Inspector Schema & Rendering
  function getTabControlSpecs(c) {
    return {
      core: {
        core: [
          { type: 'switch', key: 'occEnable', label: c.occEnable },
          { type: 'select', key: 'occMethod', label: c.occMethod, options: c.occMethods.map((lbl, idx) => ({ value: idx, label: lbl })) },
          { type: 'range', key: 'occAmount', label: c.occAmount, min: 0, max: 1.5, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'select', key: 'skinKind', label: c.skinKind, options: c.skinKinds.map((lbl, idx) => ({ value: idx, label: lbl })) },
          { type: 'range', key: 'depthRim', label: c.depthRim, min: 0, max: 1.2, step: 0.01, fmt: v => `${Math.round(v * 100)}%` }
        ],
        adv: [
          { type: 'switch', key: 'skinEnable', label: c.skinEnable },
          { type: 'range', key: 'skinSpecular', label: c.skinSpecular, min: 0, max: 1.5, step: 0.01, fmt: v => v.toFixed(2) },
          { type: 'range', key: 'skinScatter', label: c.skinScatter, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'range', key: 'skinCoat', label: c.skinCoat, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'range', key: 'skinSheer', label: c.skinSheer, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'switch', key: 'contactEnable', label: c.contactEnable },
          { type: 'range', key: 'contactIntensity', label: c.contactIntensity, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'range', key: 'contactLength', label: c.contactLength, min: 0.01, max: 0.20, step: 0.005, fmt: v => `${v.toFixed(3)}m` },
          { type: 'range', key: 'contactWarmth', label: c.contactWarmth, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'range', key: 'lightTemp', label: c.lightTemp, min: -1.0, max: 1.0, step: 0.02, fmt: v => (v > 0 ? `+${v.toFixed(2)}` : v.toFixed(2)) },
          { type: 'range', key: 'fixedBright', label: c.fixedBright, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'range', key: 'gt7Tone', label: c.gt7Tone, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` }
        ]
      },

      pcss: {
        core: [
          { type: 'switch', key: 'pcssEnable', label: c.pcssEnable },
          { type: 'range', key: 'pcssLightSize', label: c.pcssLightSize, min: 0, max: 0.22, step: 0.002, fmt: v => v.toFixed(3) },
          { type: 'range', key: 'pcssStrength', label: c.pcssStrength, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'range', key: 'pcssPenumbra', label: c.pcssPenumbra, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` }
        ],
        adv: [
          { type: 'select', key: 'pcssMode', label: c.pcssMode, options: c.pcssModes.map((lbl, idx) => ({ value: idx, label: lbl })) },
          { type: 'range', key: 'pcssBlocker', label: c.pcssBlocker, min: 0.05, max: 0.80, step: 0.01, fmt: v => `${v.toFixed(2)}m` },
          { type: 'range', key: 'pcssMinBlur', label: c.pcssMinBlur, min: 0, max: 4.0, step: 0.05, fmt: v => `${v.toFixed(1)}px` },
          { type: 'range', key: 'pcssQuality', label: c.pcssQuality, min: 0, max: 3, step: 1, fmt: v => ['Low', 'Med', 'High', 'Ultra'][Math.round(v)] || 'High' }
        ]
      },

      world: {
        core: [
          { type: 'switch', key: 'wsEnable', label: c.wsEnable },
          { type: 'range', key: 'wsStrength', label: c.wsStrength, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'range', key: 'wsSoftness', label: c.wsSoftness, min: 0, max: 6.0, step: 0.1, fmt: v => v.toFixed(1) }
        ],
        adv: [
          { type: 'range', key: 'wsTintWarm', label: c.wsTintWarm, min: 0.12, max: 0.78, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          {
            type: 'select',
            key: 'wsRes',
            label: c.wsRes,
            options: [
              { value: 512, label: '512 px' },
              { value: 1024, label: '1024 px' },
              { value: 2048, label: '2048 px' }
            ]
          }
        ]
      },

      sheer: {
        core: [
          { type: 'switch', key: 'shEnable', label: c.shEnable },
          { type: 'range', key: 'shOpacity', label: c.shOpacity, min: 0.10, max: 0.95, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'switch', key: 'shFakeShadow', label: c.shFakeShadow }
        ],
        adv: [
          { type: 'switch', key: 'shAngleFade', label: c.shAngleFade },
          { type: 'range', key: 'shFadeEnd', label: c.shFadeEnd, min: 22, max: 75, step: 1, fmt: v => `${Math.round(v)}°` },
          { type: 'range', key: 'shShadowOffset', label: c.shShadowOffset, min: 0.5, max: 6.0, step: 0.1, fmt: v => `${v.toFixed(1)}mm` }
        ]
      },

      indent: {
        core: [
          { type: 'switch', key: 'indEnable', label: c.indEnable },
          { type: 'select', key: 'indShape', label: c.indShape, options: c.indShapes.map((lbl, idx) => ({ value: idx, label: lbl })) },
          { type: 'range', key: 'indDepth', label: c.indDepth, min: 2, max: 28, step: 0.5, fmt: v => `${v.toFixed(1)}mm` },
          { type: 'range', key: 'indBlush', label: c.indBlush, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'indentPins' }
        ],
        adv: [
          { type: 'range', key: 'indSoftness', label: c.indSoftness, min: 4, max: 36, step: 0.5, fmt: v => `${v.toFixed(1)}mm` },
          { type: 'range', key: 'indBulge', label: c.indBulge, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
          { type: 'select', key: 'indBlushMode', label: c.indBlushMode, options: c.indBlushModes.map((lbl, idx) => ({ value: idx, label: lbl })) },
          { type: 'range', key: 'indProxShadow', label: c.indProxShadow, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` }
        ]
      }
    };
  }

  function renderControlRowHtml(spec, curParams, lab) {
    if (spec.type === 'indentPins') {
      return `
        <div class="ctrl-btn-row">
          <button type="button" class="ctrl-mini-btn ${labRenderer.pinMode ? 'is-active' : ''}" data-pin-toggle="1">${esc(lab.indentPinMode)}</button>
          <button type="button" class="ctrl-mini-btn" data-pin-clear="1">${esc(lab.indentClearPins)}</button>
        </div>
      `;
    }
    const val = curParams[spec.key];
    if (spec.type === 'switch') {
      const checked = Boolean(val);
      return `
        <div class="ctrl-row-inline">
          <span class="ctrl-label">${esc(spec.label)}</span>
          <button type="button" class="ctrl-switch" role="switch" aria-checked="${checked}" aria-label="${esc(spec.label)}" data-ctrl-switch="${spec.key}"></button>
        </div>
      `;
    }
    if (spec.type === 'select') {
      return `
        <div class="ctrl-row-inline">
          <span class="ctrl-label">${esc(spec.label)}</span>
          <select class="ctrl-select" aria-label="${esc(spec.label)}" data-ctrl-select="${spec.key}">
            ${spec.options.map(o => `<option value="${o.value}" ${Number(val) === Number(o.value) ? 'selected' : ''}>${esc(o.label)}</option>`).join('')}
          </select>
        </div>
      `;
    }
    const numVal = Number(val ?? 0);
    const disp = spec.fmt ? spec.fmt(numVal) : String(numVal);
    return `
      <div class="ctrl-row">
        <div class="ctrl-row-inline">
          <span class="ctrl-label">${esc(spec.label)}</span>
          <span class="ctrl-val" data-ctrl-readout="${spec.key}">${esc(disp)}</span>
        </div>
        <input type="range" class="ctrl-range" min="${spec.min}" max="${spec.max}" step="${spec.step}" value="${numVal}" aria-label="${esc(spec.label)}" data-ctrl-range="${spec.key}" />
      </div>
    `;
  }

  function renderInspector() {
    const lab = tLab();
    const c = lab.controls;
    const curParams = labRenderer.getParams();
    const specsByTab = getTabControlSpecs(c);
    const activeSpec = specsByTab[activeInspectorTab] || specsByTab.core;

    const presetKeys = ['balanced', 'porcelain', 'nylon', 'warmPcss', 'crispCel'];

    inspectorRoot.innerHTML = `
      <div class="insp-head">
        <h3>${esc(lab.inspectorTitle)}</h3>
        <button type="button" class="insp-reset-btn" data-insp-reset="1">${esc(lab.resetParams)}</button>
      </div>

      <div class="preset-strip">
        <label class="preset-strip-label" for="lookPresetSelect">${esc(lab.presetLabel)}</label>
        <select class="preset-select" id="lookPresetSelect">
          ${presetKeys.map(pk => `<option value="${pk}" ${activePreset === pk ? 'selected' : ''}>${esc(lab.presets[pk])}</option>`).join('')}
        </select>
      </div>

      <div class="insp-tabs" role="tablist">
        ${CHAPTER_IDS.map(tid => `
          <button type="button" class="insp-tab ${activeInspectorTab === tid ? 'is-active' : ''}" role="tab" aria-selected="${activeInspectorTab === tid}" data-insp-tab="${tid}">
            ${esc(c.tabs[tid])}
          </button>
        `).join('')}
      </div>

      <div class="ctrl-list">
        ${activeSpec.core.map(s => renderControlRowHtml(s, curParams, lab)).join('')}
      </div>

      <button type="button" class="adv-toggle-btn" data-adv-toggle="1" aria-expanded="${advExpanded}">
        <span>${esc(advExpanded ? lab.advCollapse : lab.advExpand)}</span>
        <span aria-hidden="true">${advExpanded ? '▴' : '▾'}</span>
      </button>

      <div class="adv-drawer ${advExpanded ? 'is-open' : ''}">
        ${activeSpec.adv.map(s => renderControlRowHtml(s, curParams, lab)).join('')}
      </div>
    `;

    // Bind events inside inspectorRoot
    const allSpecs = [...activeSpec.core, ...activeSpec.adv];
    const specMap = new Map(allSpecs.filter(s => s.key).map(s => [s.key, s]));

    const presetSel = inspectorRoot.querySelector('#lookPresetSelect');
    if (presetSel) {
      presetSel.addEventListener('change', (e) => {
        const pk = e.target.value;
        if (LOOK_PRESETS[pk]) {
          activePreset = pk;
          labRenderer.setParams({ ...LOOK_PRESETS[pk] });
          renderInspector();
        }
      });
    }

    const resetBtn = inspectorRoot.querySelector('[data-insp-reset]');
    if (resetBtn) {
      resetBtn.addEventListener('click', () => {
        activePreset = 'balanced';
        labRenderer.setParams({ ...DEFAULT_PARAMS });
        labRenderer.clearPinnedContacts();
        renderInspector();
      });
    }

    inspectorRoot.querySelectorAll('[data-insp-tab]').forEach(btn => {
      btn.addEventListener('click', (e) => {
        e.stopPropagation();
        const tid = btn.getAttribute('data-insp-tab');
        activeInspectorTab = tid;
        syncIndentUiMode();
        if (isFullscreenLab) {
          labRenderer.focusChapterCamera(tid, false);
        }
        renderInspector();
      });
    });

    const advBtn = inspectorRoot.querySelector('[data-adv-toggle]');
    if (advBtn) {
      advBtn.addEventListener('click', (e) => {
        e.stopPropagation();
        advExpanded = !advExpanded;
        renderInspector();
      });
    }

    inspectorRoot.querySelectorAll('[data-ctrl-switch]').forEach(sw => {
      sw.addEventListener('click', (e) => {
        e.stopPropagation();
        const key = sw.getAttribute('data-ctrl-switch');
        const next = sw.getAttribute('aria-checked') !== 'true';
        sw.setAttribute('aria-checked', String(next));
        labRenderer.setParams({ [key]: next });
      });
    });

    inspectorRoot.querySelectorAll('[data-ctrl-select]').forEach(sel => {
      sel.addEventListener('click', e => e.stopPropagation());
      sel.addEventListener('change', (e) => {
        const key = sel.getAttribute('data-ctrl-select');
        labRenderer.setParams({ [key]: Number(e.target.value) });
      });
    });

    inspectorRoot.querySelectorAll('[data-ctrl-range]').forEach(rng => {
      const key = rng.getAttribute('data-ctrl-range');
      const spec = specMap.get(key);
      const readout = inspectorRoot.querySelector(`[data-ctrl-readout="${key}"]`);
      rng.addEventListener('click', e => e.stopPropagation());
      rng.addEventListener('input', () => {
        const v = Number(rng.value);
        if (readout && spec?.fmt) readout.textContent = spec.fmt(v);
        labRenderer.setParams({ [key]: v });
      });
      rng.addEventListener('dblclick', (e) => {
        e.stopPropagation();
        if (DEFAULT_PARAMS[key] !== undefined) {
          const defVal = DEFAULT_PARAMS[key];
          rng.value = String(defVal);
          if (readout && spec?.fmt) readout.textContent = spec.fmt(defVal);
          labRenderer.setParams({ [key]: defVal });
        }
      });
    });

    const pinToggle = inspectorRoot.querySelector('[data-pin-toggle]');
    if (pinToggle) {
      pinToggle.addEventListener('click', (e) => {
        e.stopPropagation();
        labRenderer.pinMode = !labRenderer.pinMode;
        pinToggle.classList.toggle('is-active', labRenderer.pinMode);
      });
    }

    const pinClear = inspectorRoot.querySelector('[data-pin-clear]');
    if (pinClear) {
      pinClear.addEventListener('click', (e) => {
        e.stopPropagation();
        labRenderer.clearPinnedContacts();
      });
    }
  }

  function syncIndentUiMode() {
    const indentActive = activeInspectorTab === 'indent';
    labRenderer.setIndentInteractiveMode(indentActive);
    if (labWorkbench) {
      labWorkbench.classList.toggle('is-indent-mode', indentActive);
    }
  }

  function mountInspectorToCurrentHost() {
    if (isFullscreenLab && fsInspectorMount) {
      fsInspectorMount.appendChild(inspectorRoot);
      return;
    }
    if (!storyChaptersMount) return;
    const activeSlot = storyChaptersMount.querySelector(`.story-chapter[data-chapter="${activeChapter}"] .chapter-inline-controls`);
    if (activeSlot && inspectorRoot.parentElement !== activeSlot) {
      activeSlot.appendChild(inspectorRoot);
    }
  }

  // 7. Scrollytelling Chapters & IntersectionObserver Choreography
  let chapterObserver = null;

  function renderStoryChapters() {
    if (!storyChaptersMount) return;
    const lab = tLab();

    if (chapterObserver) {
      chapterObserver.disconnect();
      chapterObserver = null;
    }

    storyChaptersMount.innerHTML = lab.chapters.map((ch) => `
      <article class="story-chapter ${ch.id === activeChapter ? 'is-active' : ''}" data-chapter="${ch.id}">
        <h2>${esc(ch.title)}</h2>
        <p>${esc(ch.desc)}</p>
        <div class="chapter-inline-controls"></div>
      </article>
    `).join('');

    storyChaptersMount.querySelectorAll('.story-chapter').forEach((card) => {
      card.addEventListener('click', (e) => {
        if (e.target.closest('.inspector-panel')) return;
        const cid = card.getAttribute('data-chapter');
        activateChapter(cid, { focusCamera: true, scrollIntoView: false });
      });
    });

    mountInspectorToCurrentHost();

    chapterObserver = new IntersectionObserver(
      (entries) => {
        if (isFullscreenLab || docsHub.getRoute() !== 'home') return;
        // Only auto-switch on desktop sticky layout where stage and chapters sit side-by-side
        if (window.innerWidth <= 1080) return;
        for (const entry of entries) {
          if (entry.isIntersecting) {
            const cid = entry.target.getAttribute('data-chapter');
            if (cid && cid !== activeChapter) {
              activateChapter(cid, { focusCamera: true, scrollIntoView: false });
            }
          }
        }
      },
      { rootMargin: '-28% 0px -46% 0px', threshold: 0.15 }
    );

    storyChaptersMount.querySelectorAll('.story-chapter').forEach((el) => {
      chapterObserver.observe(el);
    });
  }

  function activateChapter(chapterId, { focusCamera = true, scrollIntoView = false } = {}) {
    if (!CHAPTER_IDS.includes(chapterId)) chapterId = 'core';
    activeChapter = chapterId;
    activeInspectorTab = chapterId;

    if (storyChaptersMount) {
      storyChaptersMount.querySelectorAll('.story-chapter').forEach((card) => {
        const isCur = card.getAttribute('data-chapter') === chapterId;
        card.classList.toggle('is-active', isCur);
      });
    }

    syncIndentUiMode();
    renderInspector();
    mountInspectorToCurrentHost();

    if (focusCamera) {
      labRenderer.focusChapterCamera(chapterId, false);
    }

    if (scrollIntoView && storyChaptersMount) {
      const targetEl = storyChaptersMount.querySelector(`.story-chapter[data-chapter="${chapterId}"]`) || scrollySection;
      if (targetEl) targetEl.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }
  }

  // 8. Fullscreen 100dvh Lab Takeover
  function setFullscreenLab(enable) {
    isFullscreenLab = Boolean(enable);
    document.body.classList.toggle('is-lab-fullscreen', isFullscreenLab);
    const lab = tLab();
    if (fullscreenLabText) {
      fullscreenLabText.textContent = isFullscreenLab ? lab.fullLabExit : lab.fullLabEnter;
    }
    if (fullscreenLabBtn) {
      fullscreenLabBtn.classList.toggle('is-active', isFullscreenLab);
    }
    mountInspectorToCurrentHost();
    requestAnimationFrame(() => labRenderer.handleResize());
  }

  // 9. Local Client-Side `.vrm` / `.glb` Drag-and-Drop & File Upload
  async function handleAvatarFile(file) {
    if (!file) return;
    if (!/\.(vrm|glb|gltf)$/i.test(file.name)) return;
    const ok = await labRenderer.loadUserAvatarFile(file);
    if (ok) {
      customAvatarLoaded = true;
      if (resetAvatarBtn) resetAvatarBtn.hidden = false;
    }
  }

  function bindAvatarUploadAndDrop() {
    if (uploadAvatarBtn && avatarFileInput) {
      uploadAvatarBtn.addEventListener('click', () => avatarFileInput.click());
      avatarFileInput.addEventListener('change', (e) => {
        const f = e.target.files?.[0];
        if (f) handleAvatarFile(f);
        avatarFileInput.value = '';
      });
    }

    if (resetAvatarBtn) {
      resetAvatarBtn.addEventListener('click', async () => {
        customAvatarLoaded = false;
        resetAvatarBtn.hidden = true;
        await labRenderer.loadDefaultUnityChan();
      });
    }

    if (!labWorkbench) return;
    let dragCounter = 0;

    labWorkbench.addEventListener('dragenter', (e) => {
      e.preventDefault();
      dragCounter++;
      labWorkbench.classList.add('is-dragover');
    });
    labWorkbench.addEventListener('dragover', (e) => {
      e.preventDefault();
      if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy';
    });
    labWorkbench.addEventListener('dragleave', () => {
      dragCounter = Math.max(0, dragCounter - 1);
      if (dragCounter === 0) labWorkbench.classList.remove('is-dragover');
    });
    labWorkbench.addEventListener('drop', (e) => {
      e.preventDefault();
      dragCounter = 0;
      labWorkbench.classList.remove('is-dragover');
      const f = e.dataTransfer?.files?.[0];
      if (f) handleAvatarFile(f);
    });
  }

  // 10. Multi-Language Text Sync (`ja` / `zh` / `en` / `ko`)
  function applyLanguage(nextLang) {
    if (!LAB_I18N[nextLang]) nextLang = 'ja';
    currentLang = nextLang;
    try { localStorage.setItem('lilmcr_lang', currentLang); } catch (e) {}

    document.documentElement.lang = currentLang === 'zh' ? 'zh-Hant' : currentLang;
    if (langSelect && langSelect.value !== currentLang) langSelect.value = currentLang;

    const lab = tLab();
    const ui = tUI();
    document.title = ui.pageTitle;

    if (skipLink) skipLink.textContent = ui.skipLink;
    if (navLabBtn) navLabBtn.textContent = lab.navLab;
    if (navStoryLink) navStoryLink.textContent = lab.navStory;
    if (navToolsLink) navToolsLink.textContent = lab.navTools;
    if (changelogNavBtn) changelogNavBtn.textContent = ui.changelogBtn;
    if (licensesNavBtn) licensesNavBtn.textContent = ui.licensesBtn;
    if (dlBtn) dlBtn.textContent = ui.download;

    if (heroTitle) heroTitle.textContent = lab.heroTitle;
    if (heroSub) heroSub.textContent = lab.heroSub;
    if (heroFullLabBtn) heroFullLabBtn.textContent = lab.heroCtaLab;

    if (splitBeforeLbl) splitBeforeLbl.textContent = lab.splitBefore;
    if (splitAfterLbl) splitAfterLbl.textContent = lab.splitAfter;
    if (splitToggleText) splitToggleText.textContent = lab.splitToggle;
    if (sunPadLabel) sunPadLabel.textContent = lab.sunPadLabel;

    if (optPerfAuto) optPerfAuto.textContent = lab.perfAuto;
    if (optPerfUltra) optPerfUltra.textContent = lab.perfUltra;
    if (optPerfBalanced) optPerfBalanced.textContent = lab.perfBalanced;
    if (optPerfSaver) optPerfSaver.textContent = lab.perfSaver;

    if (uploadAvatarText) uploadAvatarText.textContent = lab.dropBtn;
    if (resetAvatarBtn) resetAvatarBtn.textContent = lab.dropReset;
    if (fullscreenLabText) fullscreenLabText.textContent = isFullscreenLab ? lab.fullLabExit : lab.fullLabEnter;
    if (indentHintText) indentHintText.textContent = lab.indentHint;

    if (envStudioBtn) envStudioBtn.textContent = lab.lighting.studio;
    if (envSunsetBtn) envSunsetBtn.textContent = lab.lighting.sunset;
    if (envNeonBtn) envNeonBtn.textContent = lab.lighting.neon;
    if (envNoonBtn) envNoonBtn.textContent = lab.lighting.noon;
    if (poseIdleBtn) poseIdleBtn.textContent = lab.poseIdle;
    if (poseStaticBtn) poseStaticBtn.textContent = lab.poseStatic;

    if (dropOverlayTitle) dropOverlayTitle.textContent = lab.dropOverlayTitle;
    if (dropOverlaySub) dropOverlaySub.textContent = lab.dropOverlaySub;
    if (stageLoaderText) stageLoaderText.textContent = lab.loadingModel;

    if (footerLicBtn) footerLicBtn.textContent = ui.licensesBtn;
    if (footerClBtn) footerClBtn.textContent = ui.changelogBtn;
    if (uclNoticeText) uclNoticeText.textContent = lab.uclNotice;

    renderStoryChapters();
    renderInspector();
    docsHub.refreshLanguage();
  }

  // 11. Global Header, Lighting Dock, Pose Dock & Keyboard Bindings
  const syncScrollHeader = () => {
    const scrolled = window.scrollY > 12;
    document.body.classList.toggle('is-scrolled', scrolled);
    if (topbar) topbar.classList.toggle('is-scrolled', scrolled);
  };
  window.addEventListener('scroll', syncScrollHeader, { passive: true });
  syncScrollHeader();

  if (langSelect) {
    langSelect.addEventListener('change', (e) => applyLanguage(e.target.value));
  }

  if (brandHomeBtn) {
    brandHomeBtn.addEventListener('click', () => {
      setFullscreenLab(false);
      docsHub.navigate('home');
      window.scrollTo({ top: 0, behavior: 'smooth' });
    });
  }

  if (navLabBtn) {
    navLabBtn.addEventListener('click', () => {
      docsHub.navigate('home');
      setFullscreenLab(!isFullscreenLab);
    });
  }

  if (navStoryLink) {
    navStoryLink.addEventListener('click', (e) => {
      if (docsHub.getRoute() !== 'home' || isFullscreenLab) {
        e.preventDefault();
        setFullscreenLab(false);
        docsHub.navigate('home');
        requestAnimationFrame(() => scrollySection?.scrollIntoView({ behavior: 'smooth' }));
      }
    });
  }

  if (navToolsLink) {
    navToolsLink.addEventListener('click', (e) => {
      if (docsHub.getRoute() !== 'home' || isFullscreenLab) {
        e.preventDefault();
        setFullscreenLab(false);
        docsHub.navigate('home');
        requestAnimationFrame(() => toolsSection?.scrollIntoView({ behavior: 'smooth' }));
      }
    });
  }

  if (mobileMenuBtn) {
    mobileMenuBtn.addEventListener('click', () => {
      if (docsHub.getRoute() !== 'home') {
        const sb = document.getElementById('detailSidebar');
        docsHub.toggleDrawer(!sb?.classList.contains('open'));
      } else {
        setFullscreenLab(false);
        toolsSection?.scrollIntoView({ behavior: 'smooth' });
      }
    });
  }

  if (heroFullLabBtn) {
    heroFullLabBtn.addEventListener('click', () => setFullscreenLab(true));
  }
  if (fullscreenLabBtn) {
    fullscreenLabBtn.addEventListener('click', () => setFullscreenLab(!isFullscreenLab));
  }

  window.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && isFullscreenLab) {
      setFullscreenLab(false);
    }
  });

  if (perfSelect) {
    perfSelect.addEventListener('change', (e) => {
      labRenderer.setPerformanceMode(e.target.value);
    });
  }

  document.querySelectorAll('[data-env]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const env = btn.getAttribute('data-env');
      document.querySelectorAll('[data-env]').forEach(b => b.classList.toggle('is-active', b === btn));
      labRenderer.applyLightingEnvironment(env, false);
      syncSunPadDot();
    });
  });

  document.querySelectorAll('[data-pose]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const pose = btn.getAttribute('data-pose');
      document.querySelectorAll('[data-pose]').forEach(b => b.classList.toggle('is-active', b === btn));
      labRenderer.setPoseMode(pose);
    });
  });

  bindSunPad();
  bindSplitSlider();
  bindAvatarUploadAndDrop();
  applyLanguage(currentLang);
  updateSplitUI();
  syncSunPadDot();

  // Boot default Unity-Chan 3D model
  labRenderer.loadDefaultUnityChan().then(() => {
    syncSunPadDot();
  });
}

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', initApp);
} else {
  initApp();
}
