// Application Controller for lilMCR Documentation Hub & Lazy-Loaded 3D WebGL2 Lab
// - Instant Homepage: Zero WebGL / Three.js / FBX requests until the user enters `#lab`
// - Original lilMCR Brand Identity & 15-Tool Interactive Documentation
// - Concise 5-Tab WebGL2 Real-Time Shader Lab (Soft SSAO, Depth Rim, PCSS, World Shadow, Sheer Hair, Skin Press)

import { UI } from './docs-data.js';
import { LAB_I18N } from './i18n-lab.js';
import { createDocsHub } from './docs-hub.js';

const TAB_IDS = ['core', 'pcss', 'world', 'sheer', 'indent'];

const LOCALE_FONT_URLS = {
  ja: 'https://fonts.googleapis.com/css2?family=Noto+Sans+JP:wght@400;500;700&family=Zen+Kaku+Gothic+New:wght@400;500;700&display=swap',
  zh: 'https://fonts.googleapis.com/css2?family=Noto+Sans+TC:wght@400;500;700&display=swap',
  ko: 'https://fonts.googleapis.com/css2?family=Noto+Sans+KR:wght@400;500;700&display=swap'
};
const loadedLocaleFonts = new Set();

function ensureLocaleFont(lang) {
  const href = LOCALE_FONT_URLS[lang];
  if (!href || loadedLocaleFonts.has(lang)) return;
  loadedLocaleFonts.add(lang);
  const link = document.createElement('link');
  link.rel = 'stylesheet';
  link.href = href;
  link.crossOrigin = 'anonymous';
  link.referrerPolicy = 'no-referrer';
  document.head.appendChild(link);
}

function prefersReducedMotion() {
  return Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
}

function bindRovingHorizontalGroup(container, itemSelector, onActivate) {
  if (!container) return;
  container.addEventListener('keydown', (e) => {
    const items = Array.from(container.querySelectorAll(itemSelector));
    const cur = items.indexOf(document.activeElement);
    if (cur === -1 || !items.length) return;
    let next = -1;
    if (e.key === 'ArrowRight' || e.key === 'ArrowDown') next = (cur + 1) % items.length;
    else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp') next = (cur - 1 + items.length) % items.length;
    else if (e.key === 'Home') next = 0;
    else if (e.key === 'End') next = items.length - 1;
    if (next !== -1) {
      e.preventDefault();
      items[next].focus();
      onActivate(items[next]);
    }
  });
}

function initApp() {
  let currentLang = 'ja';
  try {
    const saved = localStorage.getItem('lilmcr_lang');
    if (saved && LAB_I18N[saved]) currentLang = saved;
  } catch (e) {}

  let isLabOpen = false;
  let activeInspectorTab = 'core';
  let activePreset = 'balanced';
  let splitActive = true;
  let splitRatio = 0.36;
  let hasFocusedInitialCam = false;
  let labOpenerEl = null;

  // Lazy-loaded 3D engine references (loaded ONLY when openLab() is invoked)
  let labBootPromise = null;
  let labRenderer = null;
  let DEFAULT_PARAMS = null;
  let LOOK_PRESETS = null;

  // DOM References
  const topbar = document.getElementById('topbar');
  const mainLanding = document.getElementById('mainLanding');
  const subpageRoot = document.getElementById('subpageRoot');
  const skipLink = document.getElementById('skipLink');
  const brandHomeBtn = document.getElementById('brandHomeBtn');
  const mobileMenuBtn = document.getElementById('mobileMenuBtn');
  const openLabTopBtn = document.getElementById('openLabTopBtn');
  const openLabTopText = document.getElementById('openLabTopText');
  const langSelect = document.getElementById('langSelect');
  const langDisplayText = document.getElementById('langDisplayText');
  const LANG_LABELS = { ja: '日本語', zh: '繁體中文', en: 'English', ko: '한국어' };
  const changelogNavBtn = document.getElementById('changelogNavBtn');
  const changelogNavText = document.getElementById('changelogNavText');
  const licensesNavBtn = document.getElementById('licensesNavBtn');
  const dlBtn = document.getElementById('dlBtn');

  const labPage = document.getElementById('labPage');
  const labWorkbench = document.getElementById('labWorkbench');
  const glCanvas = document.getElementById('glCanvas');
  const exitLabBtn = document.getElementById('exitLabBtn');
  const exitLabText = document.getElementById('exitLabText');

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

  const labInspectorMount = document.getElementById('labInspectorMount');
  const indentHintText = document.getElementById('indentHintText');

  const envStudioBtn = document.getElementById('envStudioBtn');
  const envSunsetBtn = document.getElementById('envSunsetBtn');
  const envNeonBtn = document.getElementById('envNeonBtn');
  const envNoonBtn = document.getElementById('envNoonBtn');
  const lightingSeg = document.getElementById('lightingSeg');
  const poseSeg = document.getElementById('poseSeg');
  const poseIdleBtn = document.getElementById('poseIdleBtn');
  const poseStaticBtn = document.getElementById('poseStaticBtn');

  const dropOverlayTitle = document.getElementById('dropOverlayTitle');
  const dropOverlaySub = document.getElementById('dropOverlaySub');
  const stageLoader = document.getElementById('stageLoader');
  const stageLoaderText = document.getElementById('stageLoaderText');
  const uclNoticeText = document.getElementById('uclNoticeText');

  if (langSelect) langSelect.value = currentLang;

  function tLab() { return LAB_I18N[currentLang] || LAB_I18N.ja; }
  function tUI() { return UI[currentLang] || UI.ja; }
  function esc(s) {
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  }

  // 1. Initialize Instant Homepage & 15-Tool Documentation Hub
  const docsHub = createDocsHub({
    getLang: () => currentLang,
    setLang: (nextLang) => applyLanguage(nextLang),
    onOpenLab: (tabId) => {
      openLab(tabId || 'core');
    },
    onRouteChange: () => {
      if (isLabOpen) closeLab({ pushHash: false, useTransition: false });
    }
  });

  // 2. Lazy-Load WebGL2 Engine & Assets ONLY when Entering #lab
  async function ensureLabBooted() {
    if (labRenderer) return labRenderer;
    if (labBootPromise) return labBootPromise;

    if (stageLoader) stageLoader.classList.remove('is-hidden');

    labBootPromise = Promise.all([
      import('./engine/lilmcr-renderer.js'),
      import('./engine/sh-presets.js')
    ]).then(async ([rendererMod, presetsMod]) => {
      DEFAULT_PARAMS = presetsMod.DEFAULT_PARAMS;
      LOOK_PRESETS = presetsMod.LOOK_PRESETS;

      labRenderer = new rendererMod.LilMCRLabRenderer({
        canvas: glCanvas,
        onFpsUpdate: (fps) => {
          if (fpsReadout) fpsReadout.textContent = `${fps} FPS`;
        },
        onLoadState: (loading) => {
          if (stageLoader) stageLoader.classList.toggle('is-hidden', !loading);
        }
      });

      syncSplitUI();
      syncSunPadDot();
      renderInspector();
      await labRenderer.loadDefaultUnityChan();
      return labRenderer;
    }).catch((err) => {
      labBootPromise = null;
      console.error('Failed to boot 3D Lab:', err);
      throw err;
    });

    return labBootPromise;
  }

  function setBackgroundShellInert(isInert) {
    if (topbar) topbar.inert = isInert;
    if (mainLanding) mainLanding.inert = isInert;
    if (subpageRoot) subpageRoot.inert = isInert;
  }

  async function openLab(tabId = 'core', { pushHash = true } = {}) {
    if (!TAB_IDS.includes(tabId)) tabId = 'core';
    if (!isLabOpen && document.activeElement instanceof HTMLElement) {
      labOpenerEl = document.activeElement;
    }
    activeInspectorTab = tabId;
    isLabOpen = true;

    const applyOpenDom = () => {
      if (labPage) labPage.hidden = false;
      document.body.classList.add('is-lab-open');
      setBackgroundShellInert(true);
      docsHub.setHeroPaused(true);
      document.title = `${tLab().enterLabTop} | lilMCR`;
    };

    if (document.startViewTransition && !prefersReducedMotion()) {
      const vt = document.startViewTransition(applyOpenDom);
      vt.ready.catch(() => {});
      vt.finished.catch(() => {}).finally(() => {
        if (isLabOpen && exitLabBtn) exitLabBtn.focus();
      });
    } else {
      applyOpenDom();
      if (exitLabBtn) exitLabBtn.focus();
    }

    if (pushHash) {
      const targetHash = tabId === 'core' ? '#lab' : `#lab/${tabId}`;
      if (window.location.hash !== targetHash) {
        window.location.hash = targetHash;
      }
    }

    await ensureLabBooted();
    if (!isLabOpen || !labRenderer) return;

    labRenderer.setPaused(false);
    labRenderer.handleResize();
    syncIndentUiMode();
    renderInspector();
    labRenderer.focusChapterCamera(tabId, !hasFocusedInitialCam);
    hasFocusedInitialCam = true;
  }

  function closeLab({ pushHash = true, useTransition = true } = {}) {
    if (!isLabOpen) return;
    isLabOpen = false;

    if (labRenderer) {
      labRenderer.setIndentInteractiveMode(false);
      labRenderer.setPaused(true);
    }

    const restoreFocus = () => {
      if (labOpenerEl && labOpenerEl.isConnected) {
        labOpenerEl.focus();
      }
      labOpenerEl = null;
    };

    const applyCloseDom = () => {
      if (labWorkbench) labWorkbench.classList.remove('is-indent-mode');
      if (labPage) labPage.hidden = true;
      document.body.classList.remove('is-lab-open');
      setBackgroundShellInert(false);
      docsHub.setHeroPaused(false);
      docsHub.syncTitle();
    };

    if (useTransition && document.startViewTransition && !prefersReducedMotion()) {
      const vt = document.startViewTransition(applyCloseDom);
      vt.ready.catch(() => {});
      vt.finished.catch(() => {}).finally(restoreFocus);
    } else {
      applyCloseDom();
      restoreFocus();
    }

    if (pushHash && (window.location.hash === '#lab' || window.location.hash.startsWith('#lab/'))) {
      const docRoute = docsHub.getRoute();
      const restoreHash = docRoute === 'home'
        ? ''
        : (docRoute === 'changelog' ? '#changelog' : (docRoute === 'licenses' ? '#licenses' : `#tool/${docRoute}`));
      if (restoreHash) {
        window.location.hash = restoreHash;
      } else {
        history.replaceState(null, '', window.location.pathname + window.location.search);
      }
    }
  }

  // 3. Sun Hemisphere Pad
  function syncSunPadDot() {
    if (!sunDot || !labRenderer) return;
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
      if (!labRenderer) return;
      const rect = sunPad.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return;
      const cx = rect.left + rect.width * 0.5;
      const cy = rect.top + rect.height * 0.5;
      let nx = (e.clientX - cx) / (rect.width * 0.42);
      let ny = (e.clientY - cy) / (rect.height * 0.42);
      const r = Math.hypot(nx, ny);
      if (r > 1.0) { nx /= r; ny /= r; }
      const clampedR = Math.min(1.0, r);
      const elevationDeg = Math.max(8, (Math.acos(clampedR * 0.95) * 180) / Math.PI);
      const azimuthDeg = (Math.atan2(nx, ny) * 180) / Math.PI;
      labRenderer.setSunAngles(azimuthDeg, elevationDeg);
      syncSunPadDot();
    };

    sunPad.addEventListener('pointerdown', (e) => {
      e.preventDefault();
      draggingSun = true;
      sunPad.setPointerCapture(e.pointerId);
      updateFromEvent(e);
    });
    sunPad.addEventListener('pointermove', (e) => {
      if (draggingSun) updateFromEvent(e);
    });
    const endDrag = () => { draggingSun = false; };
    sunPad.addEventListener('pointerup', endDrag);
    sunPad.addEventListener('pointercancel', endDrag);
  }

  // 4. Before/After Split-Screen Scissor Slider (Full 44px Center Circle Ball + 28px Line Strip)
  function syncSplitUI() {
    const pct = Math.round(splitRatio * 100);
    if (splitOverlay) splitOverlay.classList.toggle('is-active', splitActive);
    if (splitToggleBtn) {
      splitToggleBtn.classList.toggle('is-active', splitActive);
      splitToggleBtn.setAttribute('aria-pressed', String(splitActive));
    }
    if (splitLine) {
      splitLine.style.left = `${pct}%`;
      splitLine.setAttribute('aria-valuenow', String(pct));
      splitLine.setAttribute('aria-valuetext', `${pct}%`);
    }
    if (labRenderer) {
      labRenderer.setSplitScreen(splitActive, splitRatio);
    }
  }

  function bindSplitSlider() {
    if (splitToggleBtn) {
      splitToggleBtn.addEventListener('click', () => {
        splitActive = !splitActive;
        syncSplitUI();
      });
    }
    if (!splitLine || !labWorkbench) return;

    let draggingSplit = false;
    let grabOffsetPx = 0;

    const setFromClientX = (clientX) => {
      const rect = labWorkbench.getBoundingClientRect();
      if (rect.width <= 0) return;
      splitRatio = Math.max(0.05, Math.min(0.95, (clientX - grabOffsetPx - rect.left) / rect.width));
      syncSplitUI();
    };

    splitLine.addEventListener('pointerdown', (e) => {
      if (e.button !== undefined && e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      const rect = labWorkbench.getBoundingClientRect();
      const lineClientX = rect.left + splitRatio * rect.width;
      const delta = e.clientX - lineClientX;
      grabOffsetPx = Math.abs(delta) <= 26 ? delta : 0;
      draggingSplit = true;
      splitLine.setPointerCapture(e.pointerId);
    });

    splitLine.addEventListener('pointermove', (e) => {
      if (!draggingSplit) return;
      setFromClientX(e.clientX);
    });

    const stopSplit = () => {
      draggingSplit = false;
      grabOffsetPx = 0;
    };
    splitLine.addEventListener('pointerup', stopSplit);
    splitLine.addEventListener('pointercancel', stopSplit);

    splitLine.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowLeft') {
        e.preventDefault();
        splitRatio = Math.max(0.05, splitRatio - 0.04);
        syncSplitUI();
      } else if (e.key === 'ArrowRight') {
        e.preventDefault();
        splitRatio = Math.min(0.95, splitRatio + 0.04);
        syncSplitUI();
      } else if (e.key === 'Home') {
        e.preventDefault();
        splitRatio = 0.08;
        syncSplitUI();
      } else if (e.key === 'End') {
        e.preventDefault();
        splitRatio = 0.92;
        syncSplitUI();
      }
    });
  }

  // 5. Concise Parameter Inspector (Essential Controls Only)
  function getTabControls(c) {
    return {
      core: [
        { type: 'switch', key: 'occEnable', label: c.occEnable },
        { type: 'range', key: 'occAmount', label: c.occAmount, min: 0, max: 2.0, step: 0.02, fmt: v => `${Math.round(v * 100)}%` },
        { type: 'range', key: 'occRadius', label: c.occRadius, min: 0.006, max: 0.060, step: 0.002, fmt: v => `${Math.round(v * 1000)}mm` },
        { type: 'range', key: 'depthRim', label: c.depthRim, min: 0, max: 2.0, step: 0.02, fmt: v => `${Math.round(v * 100)}%` },
        { type: 'range', key: 'contactIntensity', label: c.contactIntensity, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
        { type: 'select', key: 'skinKind', label: c.skinKind, options: c.skinKinds.map((lbl, idx) => ({ value: idx, label: lbl })) },
        { type: 'range', key: 'gt7Tone', label: c.gt7Tone, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` }
      ],
      pcss: [
        { type: 'switch', key: 'pcssEnable', label: c.pcssEnable },
        { type: 'range', key: 'pcssLightSize', label: c.pcssLightSize, min: 0, max: 0.22, step: 0.002, fmt: v => v.toFixed(3) },
        { type: 'range', key: 'pcssStrength', label: c.pcssStrength, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
        { type: 'range', key: 'pcssPenumbra', label: c.pcssPenumbra, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` }
      ],
      world: [
        { type: 'switch', key: 'wsEnable', label: c.wsEnable },
        { type: 'range', key: 'wsStrength', label: c.wsStrength, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
        { type: 'range', key: 'wsSoftness', label: c.wsSoftness, min: 0, max: 6.0, step: 0.1, fmt: v => v.toFixed(1) }
      ],
      sheer: [
        { type: 'switch', key: 'shEnable', label: c.shEnable },
        { type: 'range', key: 'shOpacity', label: c.shOpacity, min: 0.10, max: 0.95, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
        { type: 'switch', key: 'shFakeShadow', label: c.shFakeShadow },
        { type: 'range', key: 'shShadowOffset', label: c.shShadowOffset, min: 0.5, max: 6.0, step: 0.1, fmt: v => `${v.toFixed(1)}mm` }
      ],
      indent: [
        { type: 'switch', key: 'indEnable', label: c.indEnable },
        { type: 'select', key: 'indShape', label: c.indShape, options: c.indShapes.map((lbl, idx) => ({ value: idx, label: lbl })) },
        { type: 'range', key: 'indDepth', label: c.indDepth, min: 2, max: 28, step: 0.5, fmt: v => `${v.toFixed(1)}mm` },
        { type: 'range', key: 'indBlush', label: c.indBlush, min: 0, max: 1.0, step: 0.01, fmt: v => `${Math.round(v * 100)}%` },
        { type: 'indentPins' }
      ]
    };
  }

  function renderControlRowHtml(spec, curParams, lab) {
    if (spec.type === 'indentPins') {
      return `
        <div class="ctrl-btn-row">
          <button type="button" class="ctrl-mini-btn ${labRenderer.pinMode ? 'is-active' : ''}" aria-pressed="${Boolean(labRenderer.pinMode)}" data-pin-toggle="1">${esc(lab.indentPinMode)}</button>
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
    if (!labInspectorMount || !labRenderer || !DEFAULT_PARAMS || !LOOK_PRESETS) return;
    const lab = tLab();
    const c = lab.controls;
    const curParams = labRenderer.getParams();
    const specsByTab = getTabControls(c);
    const activeSpecs = specsByTab[activeInspectorTab] || specsByTab.core;
    const presetKeys = ['balanced', 'porcelain', 'nylon', 'warmPcss', 'crispCel'];

    labInspectorMount.innerHTML = `
      <div class="inspector-panel">
        <div class="insp-head">
          <select class="preset-select" id="lookPresetSelect" aria-label="Look Preset">
            ${presetKeys.map(pk => `<option value="${pk}" ${activePreset === pk ? 'selected' : ''}>${esc(lab.presets[pk])}</option>`).join('')}
          </select>
          <button type="button" class="insp-reset-btn" data-insp-reset="1">${esc(lab.resetParams)}</button>
        </div>

        <div class="insp-tabs" role="tablist" aria-label="Shader categories">
          ${TAB_IDS.map(tid => `
            <button type="button" class="insp-tab ${activeInspectorTab === tid ? 'is-active' : ''}" role="tab" aria-selected="${activeInspectorTab === tid}" tabindex="${activeInspectorTab === tid ? '0' : '-1'}" data-insp-tab="${tid}">
              ${esc(c.tabs[tid])}
            </button>
          `).join('')}
        </div>

        <div class="ctrl-list">
          ${activeSpecs.map(s => renderControlRowHtml(s, curParams, lab)).join('')}
        </div>
      </div>
    `;

    const specMap = new Map(activeSpecs.filter(s => s.key).map(s => [s.key, s]));

    const presetSel = labInspectorMount.querySelector('#lookPresetSelect');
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

    const resetBtn = labInspectorMount.querySelector('[data-insp-reset]');
    if (resetBtn) {
      resetBtn.addEventListener('click', () => {
        activePreset = 'balanced';
        labRenderer.setParams({ ...DEFAULT_PARAMS });
        labRenderer.clearPinnedContacts();
        renderInspector();
      });
    }

    const activateInspTab = (btn, shouldFocus = false) => {
      const tid = btn.getAttribute('data-insp-tab');
      if (!tid) return;
      activeInspectorTab = tid;
      syncIndentUiMode();
      labRenderer.focusChapterCamera(tid, false);
      renderInspector();
      if (shouldFocus) {
        const nextBtn = labInspectorMount.querySelector(`[data-insp-tab="${tid}"]`);
        if (nextBtn) nextBtn.focus();
      }
    };

    labInspectorMount.querySelectorAll('[data-insp-tab]').forEach(btn => {
      btn.addEventListener('click', () => activateInspTab(btn, false));
    });
    bindRovingHorizontalGroup(labInspectorMount.querySelector('.insp-tabs'), '[role="tab"]', (btn) => activateInspTab(btn, true));

    labInspectorMount.querySelectorAll('[data-ctrl-switch]').forEach(sw => {
      sw.addEventListener('click', () => {
        const key = sw.getAttribute('data-ctrl-switch');
        const next = sw.getAttribute('aria-checked') !== 'true';
        sw.setAttribute('aria-checked', String(next));
        labRenderer.setParams({ [key]: next });
      });
    });

    labInspectorMount.querySelectorAll('[data-ctrl-select]').forEach(sel => {
      sel.addEventListener('change', (e) => {
        const key = sel.getAttribute('data-ctrl-select');
        labRenderer.setParams({ [key]: Number(e.target.value) });
      });
    });

    labInspectorMount.querySelectorAll('[data-ctrl-range]').forEach(rng => {
      const key = rng.getAttribute('data-ctrl-range');
      const spec = specMap.get(key);
      const readout = labInspectorMount.querySelector(`[data-ctrl-readout="${key}"]`);
      rng.addEventListener('input', () => {
        const v = Number(rng.value);
        if (readout && spec?.fmt) readout.textContent = spec.fmt(v);
        labRenderer.setParams({ [key]: v });
      });
      rng.addEventListener('dblclick', () => {
        if (DEFAULT_PARAMS[key] !== undefined) {
          const defVal = DEFAULT_PARAMS[key];
          rng.value = String(defVal);
          if (readout && spec?.fmt) readout.textContent = spec.fmt(defVal);
          labRenderer.setParams({ [key]: defVal });
        }
      });
    });

    const pinToggle = labInspectorMount.querySelector('[data-pin-toggle]');
    if (pinToggle) {
      pinToggle.addEventListener('click', () => {
        labRenderer.pinMode = !labRenderer.pinMode;
        pinToggle.classList.toggle('is-active', labRenderer.pinMode);
        pinToggle.setAttribute('aria-pressed', String(labRenderer.pinMode));
      });
    }

    const pinClear = labInspectorMount.querySelector('[data-pin-clear]');
    if (pinClear) {
      pinClear.addEventListener('click', () => {
        labRenderer.clearPinnedContacts();
      });
    }
  }

  function syncIndentUiMode() {
    const indentActive = isLabOpen && activeInspectorTab === 'indent';
    if (labRenderer) labRenderer.setIndentInteractiveMode(indentActive);
    if (labWorkbench) labWorkbench.classList.toggle('is-indent-mode', indentActive);
  }

  // 6. Local `.vrm` / `.glb` Drag-and-Drop & File Upload inside #lab
  async function handleAvatarFile(file) {
    if (!file || !/\.(vrm|glb|gltf)$/i.test(file.name)) return;
    await ensureLabBooted();
    if (!labRenderer) return;
    const ok = await labRenderer.loadUserAvatarFile(file);
    if (ok && resetAvatarBtn) {
      resetAvatarBtn.hidden = false;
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
        resetAvatarBtn.hidden = true;
        if (labRenderer) await labRenderer.loadDefaultUnityChan();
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

  // 7. Multi-Language Synchronization (`ja` / `zh` / `en` / `ko`)
  function applyLanguage(nextLang) {
    if (!LAB_I18N[nextLang]) nextLang = 'ja';
    currentLang = nextLang;
    try { localStorage.setItem('lilmcr_lang', currentLang); } catch (e) {}

    ensureLocaleFont(currentLang);
    document.documentElement.lang = currentLang === 'zh' ? 'zh-Hant' : currentLang;
    if (langSelect && langSelect.value !== currentLang) langSelect.value = currentLang;
    if (langDisplayText) langDisplayText.textContent = LANG_LABELS[currentLang] || '日本語';

    const lab = tLab();
    const ui = tUI();
    if (isLabOpen) {
      document.title = `${lab.enterLabTop} | lilMCR`;
    } else {
      docsHub.syncTitle();
    }

    if (skipLink) skipLink.textContent = ui.skipLink;
    if (openLabTopText) openLabTopText.textContent = lab.enterLabTop;
    if (exitLabText) exitLabText.textContent = lab.exitLab;
    if (changelogNavText) changelogNavText.textContent = ui.changelogBtn;
    if (changelogNavBtn) {
      changelogNavBtn.setAttribute('aria-label', ui.changelogBtn);
      changelogNavBtn.title = ui.changelogBtn;
    }
    if (licensesNavBtn) licensesNavBtn.textContent = ui.licensesBtn;
    if (dlBtn) dlBtn.textContent = ui.download;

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
    if (uclNoticeText) uclNoticeText.textContent = lab.uclNotice;

    docsHub.refreshLanguage();
    if (labRenderer) renderInspector();
  }

  // 8. Global Navigation, Hash Routing & Stage HUD Bindings
  if (skipLink) {
    skipLink.addEventListener('click', (e) => {
      e.preventDefault();
      if (isLabOpen && exitLabBtn) {
        exitLabBtn.focus();
      } else {
        docsHub.focusMainContent();
      }
    });
  }

  if (brandHomeBtn) {
    brandHomeBtn.addEventListener('click', () => {
      if (isLabOpen) closeLab();
      docsHub.navigate('home');
      window.scrollTo({ top: 0, behavior: prefersReducedMotion() ? 'instant' : 'smooth' });
    });
  }

  if (mobileMenuBtn) {
    mobileMenuBtn.addEventListener('click', () => {
      const sb = document.getElementById('detailSidebar');
      const isOpen = sb ? sb.classList.contains('open') : false;
      docsHub.toggleDrawer(!isOpen);
    });
  }

  if (openLabTopBtn) {
    openLabTopBtn.addEventListener('click', () => openLab('core'));
  }

  if (exitLabBtn) {
    exitLabBtn.addEventListener('click', () => closeLab());
  }

  if (langSelect) {
    langSelect.addEventListener('change', (e) => applyLanguage(e.target.value));
  }

  if (perfSelect) {
    perfSelect.addEventListener('change', (e) => {
      if (labRenderer) labRenderer.setPerformanceMode(e.target.value);
    });
  }

  const selectEnvBtn = (btn) => {
    const envKey = btn.getAttribute('data-env');
    document.querySelectorAll('[data-env]').forEach((b) => {
      const active = b === btn;
      b.classList.toggle('is-active', active);
      b.setAttribute('aria-checked', String(active));
      b.tabIndex = active ? 0 : -1;
    });
    if (labRenderer) {
      labRenderer.setEnvironment(envKey);
      syncSunPadDot();
    }
  };
  document.querySelectorAll('[data-env]').forEach((btn) => {
    btn.addEventListener('click', () => selectEnvBtn(btn));
  });
  bindRovingHorizontalGroup(lightingSeg, '[role="radio"]', selectEnvBtn);

  const selectPoseBtn = (btn) => {
    const poseKey = btn.getAttribute('data-pose');
    document.querySelectorAll('[data-pose]').forEach((b) => {
      const active = b === btn;
      b.classList.toggle('is-active', active);
      b.setAttribute('aria-checked', String(active));
      b.tabIndex = active ? 0 : -1;
    });
    if (labRenderer) labRenderer.setPoseMode(poseKey);
  };
  document.querySelectorAll('[data-pose]').forEach((btn) => {
    btn.addEventListener('click', () => selectPoseBtn(btn));
  });
  bindRovingHorizontalGroup(poseSeg, '[role="radio"]', selectPoseBtn);

  window.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && isLabOpen) {
      closeLab();
    }
  });

  const syncHashLabState = () => {
    const h = (window.location.hash || '').replace(/^#/, '');
    if (h === 'lab' || h.startsWith('lab/')) {
      const subTab = h.startsWith('lab/') ? h.slice(4) : 'core';
      openLab(subTab, { pushHash: false });
    } else if (isLabOpen) {
      closeLab({ pushHash: false });
    }
  };
  window.addEventListener('hashchange', syncHashLabState);

  const supportsScrollTimeline = typeof CSS !== 'undefined'
    && typeof CSS.supports === 'function'
    && CSS.supports('(animation-timeline: scroll()) and (animation-range: 0% 100%)');

  if (topbar && !supportsScrollTimeline) {
    let navRaf = 0;
    const applyNavScroll = () => {
      navRaf = 0;
      const t = Math.max(0, Math.min(1, window.scrollY / 260));
      const p = t * t * (3 - 2 * t);
      const r = Math.round(12 + (9 - 12) * p);
      const g = Math.round(13 + (10 - 13) * p);
      const b = Math.round(22 + (16 - 22) * p);
      const bgA = (0.14 + 0.58 * p).toFixed(3);
      const bdA = (0.03 + 0.065 * p).toFixed(3);
      const shA = (0.02 + 0.02 * p).toFixed(3);
      const blurPx = (14 + 8 * p).toFixed(1);
      const satPct = Math.round(128 + 16 * p);
      topbar.style.setProperty('--nav-bg', `rgba(${r}, ${g}, ${b}, ${bgA})`);
      topbar.style.setProperty('--nav-bd', `rgba(206, 202, 246, ${bdA})`);
      topbar.style.setProperty('--nav-sheen', `rgba(255, 255, 255, ${shA})`);
      topbar.style.setProperty('--nav-blur', `${blurPx}px`);
      topbar.style.setProperty('--nav-sat', `${satPct}%`);
      const scrolled = window.scrollY > 12;
      document.body.classList.toggle('is-scrolled', scrolled);
      topbar.classList.toggle('is-scrolled', scrolled);
    };
    const syncScroll = () => {
      if (!navRaf) navRaf = requestAnimationFrame(applyNavScroll);
    };
    window.addEventListener('scroll', syncScroll, { passive: true });
    applyNavScroll();
  }

  bindSunPad();
  bindSplitSlider();
  bindAvatarUploadAndDrop();
  applyLanguage(currentLang);
  syncHashLabState();
}

initApp();
