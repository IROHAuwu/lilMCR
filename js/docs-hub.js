// Integrated 15-Tool Documentation Hub, Detail Shell, Mini Unity 2022.3 Simulator, Changelog & Licenses
import { UI, ICON_SRCS, ICONS, TOOLS, TAB_ICONS } from './docs-data.js';
import { LAB_I18N } from './i18n-lab.js';

const SHOWCASE_TOOL_IDS = [
  'lilmcr-core',
  'pcss',
  'world-shadow',
  'skin-press'
];

const LAB_LINKED_TOOLS = {
  'lilmcr-core': 'core',
  'pcss': 'pcss',
  'world-shadow': 'world',
  'sheer-hair': 'sheer',
  'skin-press': 'indent'
};

let changelogDataPromise = null;
let licensesDataPromise = null;
let miniUnityDataPromise = null;
let heroTerrainModulePromise = null;
let miniUnityCache = null;

function loadChangelogData() {
  if (!changelogDataPromise) {
    changelogDataPromise = import('./data/changelog-data.js')
      .then((m) => m.CHANGELOG)
      .catch((err) => { changelogDataPromise = null; throw err; });
  }
  return changelogDataPromise;
}

function loadLicensesData() {
  if (!licensesDataPromise) {
    licensesDataPromise = import('./data/licenses-data.js')
      .then((m) => m.LICENSES)
      .catch((err) => { licensesDataPromise = null; throw err; });
  }
  return licensesDataPromise;
}

function loadMiniUnityData() {
  if (!miniUnityDataPromise) {
    miniUnityDataPromise = import('./data/mini-unity-data.js')
      .then((m) => {
        miniUnityCache = m;
        return m;
      })
      .catch((err) => { miniUnityDataPromise = null; throw err; });
  }
  return miniUnityDataPromise;
}

function loadHeroTerrainModule() {
  if (!heroTerrainModulePromise) {
    heroTerrainModulePromise = import('./hero-terrain-gl.js')
      .catch((err) => { heroTerrainModulePromise = null; throw err; });
  }
  return heroTerrainModulePromise;
}

function prefersReducedMotion() {
  return Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
}

export function createDocsHub({ getLang, setLang, onOpenLab, onRouteChange }) {
  const logoSrc = ICON_SRCS.spark;
  const state = {
    route: 'home',
    cat: 'all',
    query: '',
    clQuery: '',
    clTag: 'all',
    licQuery: '',
    licMod: 'all',
    licExpandAll: false,
    tab: 'features',
    shaderMode: 'full',
    openFaq: {},
    activeStep: 0,
    usageMode: 'text',
    simDone: false,
    batchPopup: null,
    detailShellMounted: false,
    uc: {
      outfitColor: '#8B7CF6',
      accentColor: '#CABDF3',
      shadowBlur: 58,
      wsStrength: 40,
      wsSoftness: 15,
      wsFollowMat: false,
      wsQuality: 1024,
      contactShadow: 65,
      rimLight: 40,
      lightBack: false,
      skinDent: 62,
      sheerAlpha: 0.45,
      blush: true,
      eyesClosed: false,
      uvMaskTorso: true,
      uvMaskFace: false,
      uvMaskHair: false,
      uvMeshSleeve: true,
      uvBrowPainted: true,
      uvWire: true,
      uvHairEyes: true,
      uvHairBrows: true,
      uvMaskSkirt: false,
      jacketOn: true,
      ribbonOn: true,
      bsTab: 'main',
      bsRegion: 'height',
      bsHeight: 100,
      bsHead: 100,
      bsBust: 100,
      bsWaist: 100,
      bsLeg: 100,
      bsNeck: 100,
      bsShoulder: 100,
      bsThigh: 100,
      bsCloth: true,
      bsPose: 'rest',
      bsPreset: 'balanced',
      bsApplied: true
    }
  };

  const directoryMount = document.getElementById('toolsDirectoryMount');
  const subpageRoot = document.getElementById('subpageRoot');
  const topbarEl = document.getElementById('topbar');
  const backdrop = document.getElementById('backdrop');
  const liveAnnouncer = document.getElementById('liveAnnouncer');
  let disposeHeroTerrain = null;
  let railObserver = null;
  let revealObserver = null;
  let subpageRevealObserver = null;
  let scrollCleanup = null;
  let hasPlayedIntro = false;
  let lastRenderedLang = null;
  let introTimers = [];
  let gameToastTimer = 0;
  let announceDebounceTimer = 0;
  let heroGameApi = null;
  let homeRenderGen = 0;
  let routeRenderGen = 0;
  const mobileDrawerMq = window.matchMedia ? window.matchMedia('(max-width: 900px)') : null;

  function clearIntroTimers() {
    while (introTimers.length) clearTimeout(introTimers.pop());
    if (gameToastTimer) {
      clearTimeout(gameToastTimer);
      gameToastTimer = 0;
    }
  }

  function finishIntroOverlayImmediate() {
    clearIntroTimers();
    document.documentElement.classList.remove('is-intro-boot');
    document.body.classList.remove('is-intro-stage');
    const ov = document.getElementById('vpIntroOverlay');
    if (ov) ov.remove();
  }

  function startFrostedIntro() {
    const reducedMotion = Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
    const hash = window.location.hash || '';
    const onDirectSub = hash === '#lab' || hash.startsWith('#lab/') || hash === '#changelog' || hash === '#licenses' || hash.startsWith('#tool/');
    if (hasPlayedIntro || reducedMotion || onDirectSub || state.route !== 'home') {
      document.documentElement.classList.remove('is-intro-boot');
      return false;
    }
    hasPlayedIntro = true;

    clearIntroTimers();
    // Background frosted veil ONLY (no duplicate HTML text — the single real 3D WebGL2 lilMCR animates seamlessly!)
    document.body.classList.add('is-intro-stage');
    const existing = document.getElementById('vpIntroOverlay');
    if (existing) existing.remove();
    const ov = document.createElement('div');
    ov.id = 'vpIntroOverlay';
    ov.className = 'vp-intro-overlay';
    ov.setAttribute('aria-hidden', 'true');
    ov.innerHTML = `<div class="vp-intro-glass"></div>`;
    document.body.appendChild(ov);

    // Safety fallback in case tab was backgrounded
    introTimers.push(setTimeout(() => {
      document.documentElement.classList.remove('is-intro-boot');
      document.body.classList.remove('is-intro-stage');
    }, 4100));
    introTimers.push(setTimeout(() => {
      const node = document.getElementById('vpIntroOverlay');
      if (node) node.remove();
    }, 4900));
    return true;
  }

  function clearSubpageMotion() {
    if (subpageRevealObserver) {
      subpageRevealObserver.disconnect();
      subpageRevealObserver = null;
    }
  }

  function bindSpotlightPointer(cards) {
    if (prefersReducedMotion()) return;
    cards.forEach((card) => {
      let rect = null;
      let raf = 0;
      let mx = 50;
      let my = 20;
      card.addEventListener('pointerenter', () => {
        rect = card.getBoundingClientRect();
      }, { passive: true });
      card.addEventListener('pointermove', (e) => {
        if (!rect || rect.width <= 0 || rect.height <= 0) rect = card.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return;
        mx = ((e.clientX - rect.left) / rect.width) * 100;
        my = ((e.clientY - rect.top) / rect.height) * 100;
        if (!raf) {
          raf = requestAnimationFrame(() => {
            card.style.setProperty('--mx', `${mx.toFixed(1)}%`);
            card.style.setProperty('--my', `${my.toFixed(1)}%`);
            raf = 0;
          });
        }
      }, { passive: true });
      card.addEventListener('pointerleave', () => {
        rect = null;
      }, { passive: true });
    });
  }

  function bindSubpageMotion(root, animateHeader = true) {
    if (!root) return;
    clearSubpageMotion();
    const reducedMotion = prefersReducedMotion();

    bindSpotlightPointer(root.querySelectorAll('.cl-card, .lic-card, .feat-card, .faq-card, .pager-card'));

    const headEls = animateHeader ? root.querySelectorAll('.cl-head, .cl-controls, .lic-toolbar') : [];
    headEls.forEach((el, i) => {
      el.classList.add('sub-enter');
      el.style.setProperty('--rv-delay', `${i * 55}ms`);
    });

    const items = Array.from(root.querySelectorAll('.cl-card, .lic-card, .feat-card, .step-row, .note-box, .faq-card'));
    items.forEach((el, i) => {
      el.classList.add('sub-reveal');
      el.style.setProperty('--rv-delay', `${Math.min(i, 6) * 40}ms`);
    });

    if (reducedMotion || !('IntersectionObserver' in window)) {
      items.forEach(el => el.classList.add('is-revealed'));
      return;
    }

    subpageRevealObserver = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        if (!entry.isIntersecting) continue;
        entry.target.classList.add('is-revealed');
        subpageRevealObserver.unobserve(entry.target);
      }
    }, { rootMargin: '0px 0px -4% 0px', threshold: 0.02 });
    items.forEach(el => subpageRevealObserver.observe(el));
  }

  function unmountHeroTerrain() {
    homeRenderGen++;
    clearIntroTimers();
    heroGameApi = null;
    if (railObserver) {
      railObserver.disconnect();
      railObserver = null;
    }
    if (revealObserver) {
      revealObserver.disconnect();
      revealObserver = null;
    }
    if (scrollCleanup) {
      scrollCleanup();
      scrollCleanup = null;
    }
    if (disposeHeroTerrain) {
      disposeHeroTerrain();
      disposeHeroTerrain = null;
    }
  }

  function lang() { return getLang(); }
  function tUI() { return UI[lang()] || UI.ja; }
  function tLab() { return LAB_I18N[lang()] || LAB_I18N.ja; }
  function tTool(tool) { return tool.l[lang()] || tool.l.ja; }
  function tMU() { return (miniUnityCache?.MU_I18N?.[lang()]) || (miniUnityCache?.MU_I18N?.ja) || {}; }
  function esc(s) { return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;'); }

  function announce(msg, delayMs = 0) {
    if (!liveAnnouncer) return;
    if (announceDebounceTimer) {
      clearTimeout(announceDebounceTimer);
      announceDebounceTimer = 0;
    }
    const emit = () => {
      liveAnnouncer.textContent = '';
      requestAnimationFrame(() => { liveAnnouncer.textContent = msg; });
    };
    if (delayMs > 0) {
      announceDebounceTimer = setTimeout(emit, delayMs);
    } else {
      emit();
    }
  }

  function syncTitle() {
    const ui = tUI();
    if (state.route === 'home') {
      document.title = ui.pageTitle;
    } else if (state.route === 'changelog') {
      document.title = `${ui.clTitle} | lilMCR`;
    } else if (state.route === 'licenses') {
      document.title = `${ui.licTitle.replace(/^■\s*/, '')} | lilMCR`;
    } else {
      const tool = TOOLS.find(t => t.id === state.route);
      document.title = tool ? `${tTool(tool).name} | lilMCR` : ui.pageTitle;
    }
  }

  function focusMainContent() {
    if (state.route === 'home') {
      const h1 = directoryMount?.querySelector('h1');
      if (h1) {
        h1.tabIndex = -1;
        h1.focus({ preventScroll: true });
        return;
      }
      const main = directoryMount?.querySelector('main');
      if (main) { main.tabIndex = -1; main.focus({ preventScroll: true }); }
      return;
    }
    const heading = subpageRoot?.querySelector('h1');
    if (heading) {
      heading.tabIndex = -1;
      heading.focus();
      return;
    }
    const main = subpageRoot?.querySelector('main');
    if (main) { main.tabIndex = -1; main.focus(); }
  }

  function bindTablistKeyboard(container) {
    if (!container) return;
    container.addEventListener('keydown', (e) => {
      const tabs = Array.from(container.querySelectorAll('[role="tab"]'));
      const cur = tabs.indexOf(document.activeElement);
      if (cur === -1) return;
      let next = -1;
      if (e.key === 'ArrowRight') next = (cur + 1) % tabs.length;
      else if (e.key === 'ArrowLeft') next = (cur - 1 + tabs.length) % tabs.length;
      else if (e.key === 'Home') next = 0;
      else if (e.key === 'End') next = tabs.length - 1;
      if (next !== -1) {
        e.preventDefault();
        tabs[next].focus();
        tabs[next].click();
      }
    });
  }

  function toggleDrawer(open, { restoreFocus = true } = {}) {
    const sb = document.getElementById('detailSidebar');
    const mobBtn = document.getElementById('mobileMenuBtn');
    const detailMain = document.getElementById('detailMain');
    const isMobile = Boolean(mobileDrawerMq && mobileDrawerMq.matches);
    const shouldOpen = Boolean(open) && isMobile;

    if (mobBtn) mobBtn.setAttribute('aria-expanded', String(shouldOpen));
    if (sb) {
      const wasOpen = sb.classList.contains('open');
      sb.classList.toggle('open', shouldOpen);
      if (shouldOpen) {
        sb.setAttribute('role', 'dialog');
        sb.setAttribute('aria-modal', 'true');
        if (detailMain) detailMain.inert = true;
        if (topbarEl) topbarEl.inert = true;
        const closeBtn = sb.querySelector('#sidebarCloseBtn') || sb.querySelector('button');
        if (closeBtn) closeBtn.focus();
      } else {
        sb.removeAttribute('role');
        sb.removeAttribute('aria-modal');
        if (detailMain) detailMain.inert = false;
        if (topbarEl) topbarEl.inert = false;
        if (wasOpen && restoreFocus && mobBtn && sb.contains(document.activeElement)) {
          mobBtn.focus();
        }
      }
    }
    if (backdrop) backdrop.classList.toggle('open', shouldOpen);
  }

  function getFilteredTools() {
    const q = state.query.trim().toLowerCase();
    return TOOLS.filter(tool => {
      if (state.cat !== 'all' && tool.cat !== state.cat) return false;
      if (!q) return true;
      const loc = tTool(tool);
      return loc.name.toLowerCase().includes(q) || loc.hook.toLowerCase().includes(q) || tool.menu.toLowerCase().includes(q);
    });
  }

  function renderDirectoryCardsHtml(list) {
    const ui = tUI();
    if (!list.length) return `<div class="empty-msg">${esc(ui.empty)}</div>`;

    const shaders = list.filter(t => t.cat === 'shader');
    const tools = list.filter(t => t.cat === 'tool');
    let out = '';

    const renderGroup = (items, title) => `
      <div class="obs-tool-group">
        <h3 class="obs-group-title">${esc(title)}</h3>
        <div class="obs-tool-grid">
          ${items.map(tool => {
            const loc = tTool(tool);
            return `
              <button type="button" class="obs-tool-card" data-doc-nav="${tool.id}">
                <div class="obs-tool-head">
                  <div class="obs-tool-icon">${ICONS[tool.icon] || ICONS.spark}</div>
                  <svg class="obs-tool-chevron" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><line x1="7" y1="17" x2="17" y2="7"/><polyline points="7 7 17 7 17 17"/></svg>
                </div>
                <div class="obs-tool-copy">
                  <h3>${esc(loc.name)}</h3>
                  <p>${esc(loc.hook)}</p>
                </div>
              </button>`;
          }).join('')}
        </div>
      </div>`;

    if (shaders.length) out += renderGroup(shaders, ui.cats.shader);
    if (tools.length) out += renderGroup(tools, ui.cats.tool);
    return out;
  }

  function bindOpticalSurfaceEffects(root) {
    if (!root || prefersReducedMotion()) return;

    root.querySelectorAll('.obs-showcase-card').forEach((card) => {
      let rect = null;
      let raf = 0;
      let mx = 50;
      let my = 24;
      let rx = 0;
      let ry = 0;
      card.addEventListener('pointerenter', () => {
        rect = card.getBoundingClientRect();
      }, { passive: true });
      card.addEventListener('pointermove', (e) => {
        if (!rect || rect.width <= 0 || rect.height <= 0) rect = card.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return;
        const nx = (e.clientX - rect.left) / rect.width;
        const ny = (e.clientY - rect.top) / rect.height;
        mx = nx * 100;
        my = ny * 100;
        rx = (0.5 - ny) * 4.5;
        ry = (nx - 0.5) * 4.5;
        if (!raf) {
          raf = requestAnimationFrame(() => {
            card.style.setProperty('--mx', `${mx.toFixed(1)}%`);
            card.style.setProperty('--my', `${my.toFixed(1)}%`);
            card.style.setProperty('--rx', `${rx.toFixed(2)}deg`);
            card.style.setProperty('--ry', `${ry.toFixed(2)}deg`);
            raf = 0;
          });
        }
      }, { passive: true });
      card.addEventListener('pointerleave', () => {
        rect = null;
        card.style.setProperty('--rx', '0deg');
        card.style.setProperty('--ry', '0deg');
      });
    });

    bindSpotlightPointer(root.querySelectorAll('.obs-tool-card'));
  }

  function renderHomeDirectory() {
    if (!directoryMount) return;
    unmountHeroTerrain();
    const ui = tUI();
    const lab = tLab();
    const catKeys = ['all', 'shader', 'tool'];
    const counts = {
      all: TOOLS.length,
      shader: TOOLS.filter(t => t.cat === 'shader').length,
      tool: TOOLS.filter(t => t.cat === 'tool').length
    };
    const showcaseTools = SHOWCASE_TOOL_IDS
      .map(id => TOOLS.find(t => t.id === id))
      .filter(Boolean);
    const list = getFilteredTools();

    const shouldPlayIntro = startFrostedIntro();

    directoryMount.innerHTML = `
      <main class="obs-home">
        <nav class="vp-rail" id="vpRail" aria-label="Section navigation">
          <button type="button" class="vp-rail-item is-active" data-scroll-target="heroTop">${esc(lab.navIntro)}</button>
          <button type="button" class="vp-rail-item" data-scroll-target="coreShaders">${esc(lab.navShaders)}</button>
          <button type="button" class="vp-rail-item" data-scroll-target="toolsList">${esc(lab.navTools)}</button>
        </nav>

        <section class="obs-hero vp-hero" id="heroTop">
          <div class="obs-hero-media" aria-hidden="true">
            <canvas class="hero-terrain-canvas" id="heroTerrainCanvas" aria-hidden="true"></canvas>
          </div>
          <div class="vp-hero-scrim" aria-hidden="true"></div>

          <div class="vp-hero-bottom">
            <h1 class="sr-only">lilMCR</h1>
          </div>

          <div class="vp-game-hud" id="vpGameHud" aria-label="Valley discovery progress">
            <span class="vp-game-toast" id="vpGameToast" aria-live="polite"></span>
            <div class="vp-game-row">
              <span class="vp-gdot" data-gdot="0"></span>
              <span class="vp-gdot" data-gdot="1"></span>
              <span class="vp-gdot" data-gdot="2"></span>
              <span class="vp-gdot" data-gdot="3"></span>
            </div>
            <div class="vp-game-finale">
              <button type="button" class="vp-game-cta" data-open-lab="core" id="vpGameCta">${esc(lab.enterLabBtn)} ↗</button>
              <button type="button" class="vp-game-reset" id="vpGameReset" title="${esc(lab.gameReset)}" aria-label="${esc(lab.gameReset)}">↺</button>
            </div>
          </div>
        </section>

        <section class="obs-showcase" id="coreShaders">
          <div class="obs-container">
            <h2 class="obs-section-title reveal-item">${esc(lab.showcaseHeading)}</h2>
            <div class="obs-shader-grid">
              ${showcaseTools.map((tool, idx) => {
                const loc = tTool(tool);
                const num = String(idx + 1).padStart(2, '0');
                return `
                  <button type="button" class="obs-showcase-card reveal-item" style="--rv-delay:${idx * 75}ms" data-doc-nav="${tool.id}">
                    <div class="obs-showcase-head">
                      <div class="obs-showcase-badge">
                        <span class="obs-showcase-ico">${ICONS[tool.icon] || ICONS.spark}</span>
                        <span class="obs-showcase-num">${num}</span>
                      </div>
                      <span class="obs-card-arrow" aria-hidden="true">
                        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><line x1="7" y1="17" x2="17" y2="7"/><polyline points="7 7 17 7 17 17"/></svg>
                      </span>
                    </div>
                    <div class="obs-showcase-copy">
                      <h3>${esc(loc.name)}</h3>
                      <p>${esc(loc.hook)}</p>
                    </div>
                  </button>`;
              }).join('')}
            </div>

            <div class="obs-env-strip reveal-item">
              <div class="obs-env-cell">
                <span class="obs-env-k">${esc(ui.req1Label)}</span>
                <span class="obs-env-v">${esc(ui.req1Val)}</span>
              </div>
              <div class="obs-env-cell">
                <span class="obs-env-k">${esc(ui.req2Label)}</span>
                <span class="obs-env-v">${esc(ui.req2Val)}</span>
              </div>
              <div class="obs-env-cell">
                <span class="obs-env-k">${esc(ui.req3Label)}</span>
                <span class="obs-env-v">${esc(ui.req3Val)}</span>
              </div>
            </div>
          </div>
        </section>

        <section class="obs-index" id="toolsList">
          <div class="obs-container">
            <h2 class="obs-section-title reveal-item">${esc(lab.indexHeading)}</h2>
            <div class="index-toolbar reveal-item">
              <div class="cat-tabs" id="homeCatTabs" role="tablist" aria-label="${esc(lab.indexHeading)}">
                <div class="tab-glider" id="homeCatGlider" aria-hidden="true"></div>
                ${catKeys.map(ck => `
                  <button type="button" class="cat-btn ${state.cat === ck ? 'active' : ''}" data-cat="${ck}" role="tab" aria-selected="${state.cat === ck}">
                    <span>${esc(ui.cats[ck])}</span>
                    <span class="cat-count">${counts[ck]}</span>
                  </button>
                `).join('')}
              </div>
              <search class="search-box">
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><circle cx="11" cy="11" r="8"/><path d="M21 21l-4.3-4.3"/></svg>
                <input type="search" class="search-input" id="homeSearch" value="${esc(state.query)}" placeholder="${esc(ui.searchPh)}" aria-label="${esc(ui.searchPh)}" />
              </search>
            </div>
            <div id="cardsGrid">${renderDirectoryCardsHtml(list)}</div>
          </div>
        </section>

        <div class="obs-footer-wrap reveal-item">
          <footer class="obs-footer">
            <div class="obs-footer-top">
              <div class="obs-footer-brand">
                <img src="${logoSrc}" alt="" width="28" height="28" loading="lazy" decoding="async" />
                <div>
                  <strong>lilMCR</strong>
                  <span>${esc(lab.footerTag)}</span>
                </div>
              </div>
              <div class="obs-footer-links">
                <button type="button" data-doc-nav="licenses">${esc(ui.licensesBtn)}</button>
                <button type="button" data-doc-nav="changelog">${esc(ui.changelogBtn)}</button>
                <a href="https://killmeplzzzzzz.booth.pm/items/9022653" target="_blank" rel="noopener noreferrer">BOOTH</a>
                <a href="https://github.com/IROHAuwu/lilMCR" target="_blank" rel="noopener noreferrer">GitHub</a>
              </div>
            </div>
            <div class="obs-watermark" aria-hidden="true">lilMCR</div>
          </footer>
        </div>
      </main>
    `;

    bindOpticalSurfaceEffects(directoryMount);

    directoryMount.querySelectorAll('[data-scroll-target]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const id = btn.getAttribute('data-scroll-target');
        const target = id ? document.getElementById(id) : null;
        if (target) target.scrollIntoView({ behavior: prefersReducedMotion() ? 'instant' : 'smooth', block: 'start' });
      });
    });

    if (state.route === 'home') {
      const mountGen = ++homeRenderGen;
      const heroCanvas = document.getElementById('heroTerrainCanvas');
      const heroSec = directoryMount.querySelector('.obs-hero');
      let heroScrollProgress = 0;

      const reducedMotion = prefersReducedMotion();

      let scrollRaf = 0;
      const syncScrollMotion = () => {
        scrollRaf = 0;
        if (!heroSec) return;
        const h = Math.max(1, heroSec.offsetHeight);
        heroScrollProgress = Math.max(0, Math.min(1, window.scrollY / h));
        if (!reducedMotion) {
          heroSec.style.setProperty('--vp-hero-p', heroScrollProgress.toFixed(4));
        }
      };
      const onScroll = () => {
        if (!scrollRaf) scrollRaf = requestAnimationFrame(syncScrollMotion);
      };
      window.addEventListener('scroll', onScroll, { passive: true });
      syncScrollMotion();
      scrollCleanup = () => {
        window.removeEventListener('scroll', onScroll);
        if (scrollRaf) cancelAnimationFrame(scrollRaf);
      };

      if (heroCanvas && heroSec) {
        const hudEl = document.getElementById('vpGameHud');
        const toastEl = document.getElementById('vpGameToast');
        const showToast = (msg) => {
          if (!toastEl || !msg) return;
          toastEl.textContent = msg;
          toastEl.classList.add('is-show');
          if (gameToastTimer) clearTimeout(gameToastTimer);
          gameToastTimer = setTimeout(() => {
            toastEl.classList.remove('is-show');
          }, 2400);
        };
        const resetBtn = document.getElementById('vpGameReset');
        if (resetBtn) {
          resetBtn.addEventListener('click', (e) => {
            e.stopPropagation();
            if (heroGameApi && typeof heroGameApi.resetGame === 'function') heroGameApi.resetGame();
            if (hudEl) {
              hudEl.classList.remove('is-complete');
              hudEl.querySelectorAll('.vp-gdot').forEach(d => d.classList.remove('is-lit'));
            }
            if (toastEl) toastEl.classList.remove('is-show');
          });
        }

        loadHeroTerrainModule().then(({ mountHeroTerrainGL }) => {
          if (mountGen !== homeRenderGen || state.route !== 'home' || !heroCanvas.isConnected) return;
          disposeHeroTerrain = mountHeroTerrainGL(heroCanvas, heroSec, {
            getScrollProgress: () => heroScrollProgress,
            playIntro: shouldPlayIntro,
            onGameApi: (api) => { heroGameApi = api; },
            onGameEvent: (ev) => {
              if (ev.type === 'spark' && hudEl) {
                const dot = hudEl.querySelector(`.vp-gdot[data-gdot="${ev.index}"]`);
                if (dot) dot.classList.add('is-lit');
                showToast(ev.label);
              }
              if (ev.allDone && hudEl) hudEl.classList.add('is-complete');
            },
            onIntroUIReveal: () => {
              clearIntroTimers();
              document.documentElement.classList.remove('is-intro-boot');
              document.body.classList.remove('is-intro-stage');
              introTimers.push(setTimeout(() => {
                const node = document.getElementById('vpIntroOverlay');
                if (node) node.remove();
              }, 1100));
            }
          });
          if (!disposeHeroTerrain) finishIntroOverlayImmediate();
        }).catch(() => {
          finishIntroOverlayImmediate();
        });
      }

      // Staggered scroll-reveal choreography on home sections & tool grid cards
      const gridCards = directoryMount.querySelectorAll('#cardsGrid .obs-tool-card');
      gridCards.forEach((card, i) => {
        card.classList.add('reveal-item');
        card.style.setProperty('--rv-delay', `${(i % 3) * 55}ms`);
      });
      const revealEls = Array.from(directoryMount.querySelectorAll('.reveal-item'));
      if (reducedMotion || !('IntersectionObserver' in window)) {
        revealEls.forEach(el => el.classList.add('is-revealed'));
      } else {
        revealObserver = new IntersectionObserver((entries) => {
          for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            entry.target.classList.add('is-revealed');
            revealObserver.unobserve(entry.target);
          }
        }, { rootMargin: '0px 0px -8% 0px', threshold: 0.04 });
        revealEls.forEach(el => revealObserver.observe(el));
      }

      const railItems = Array.from(directoryMount.querySelectorAll('#vpRail .vp-rail-item[data-scroll-target]'));
      const sectionIds = railItems.map(el => el.getAttribute('data-scroll-target'));
      const sections = sectionIds.map(id => document.getElementById(id)).filter(Boolean);
      if (sections.length && 'IntersectionObserver' in window) {
        railObserver = new IntersectionObserver((entries) => {
          for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            const curId = entry.target.id;
            railItems.forEach((btn) => {
              btn.classList.toggle('is-active', btn.getAttribute('data-scroll-target') === curId);
            });
          }
        }, { rootMargin: '-28% 0px -56% 0px', threshold: 0.01 });
        sections.forEach(sec => railObserver.observe(sec));
      }
    }

    function syncHomeGlider(instant) {
      const wrap = document.getElementById('homeCatTabs');
      const glider = document.getElementById('homeCatGlider');
      if (!wrap || !glider) return;
      const active = wrap.querySelector('.cat-btn.active');
      if (!active) { glider.style.opacity = '0'; return; }
      if (instant) glider.style.transition = 'none';
      glider.style.opacity = '1';
      glider.style.width = active.offsetWidth + 'px';
      glider.style.transform = 'translateX(' + active.offsetLeft + 'px)';
      if (instant) { void glider.offsetWidth; glider.style.transition = ''; }
    }
    requestAnimationFrame(() => syncHomeGlider(true));
    bindTablistKeyboard(document.getElementById('homeCatTabs'));

    directoryMount.querySelectorAll('.cat-btn').forEach(btn => {
      btn.addEventListener('click', () => {
        const nextCat = btn.getAttribute('data-cat');
        if (nextCat === state.cat) return;
        const prevIdx = catKeys.indexOf(state.cat);
        const nextIdx = catKeys.indexOf(nextCat);
        state.cat = nextCat;
        directoryMount.querySelectorAll('.cat-btn').forEach(b => {
          const active = b === btn;
          b.classList.toggle('active', active);
          b.setAttribute('aria-selected', String(active));
        });
        syncHomeGlider(false);
        const filtered = getFilteredTools();
        const grid = document.getElementById('cardsGrid');
        if (grid) {
          grid.innerHTML = `<div class="dir-swap-x ${nextIdx < prevIdx ? 'dir-left' : ''}">${renderDirectoryCardsHtml(filtered)}</div>`;
          bindOpticalSurfaceEffects(grid);
        }
        announce(`${ui.cats[nextCat]} (${filtered.length})`);
      });
    });

    const searchInp = document.getElementById('homeSearch');
    if (searchInp) {
      searchInp.addEventListener('input', (e) => {
        state.query = e.target.value;
        const grid = document.getElementById('cardsGrid');
        if (grid) {
          grid.innerHTML = renderDirectoryCardsHtml(getFilteredTools());
          bindOpticalSurfaceEffects(grid);
        }
      });
    }
  }

  /* ---- Mini Unity 2022.3 Simulator ---- */
  function isSelectFirstTool(toolId) { return toolId === 'face-fix'; }

  function computeBodyStudioMetrics(u) {
    const hScale = (u.bsHeight ?? 100) / 100;
    const headS = (u.bsHead ?? 100) / 100;
    const neckS = (u.bsNeck ?? 100) / 100;
    const legS = (u.bsLeg ?? 100) / 100;
    const headH = 24 * headS;
    const torsoH = 48 * (0.22 * neckS + 0.78);
    const legH = 72 * legS;
    const totalUnit = headH + torsoH + legH;
    const estHeightCm = (totalUnit * hScale * (152 / 144));
    const headRatio = totalUnit / Math.max(8, headH);
    return {
      estHeightCm: estHeightCm.toFixed(1),
      headRatio: headRatio.toFixed(1),
      headH,
      torsoH,
      legH,
      hScale
    };
  }

  function renderBodyStudioMetrics(u) {
    const m = tMU();
    const calc = computeBodyStudioMetrics(u);
    return `
      <div class="bs-metric"><small>${m.bsEstHeight}</small><strong>${calc.estHeightCm} cm</strong></div>
      <div class="bs-metric"><small>${m.bsHeadRatio}</small><strong>${calc.headRatio} H</strong></div>`;
  }

  function renderBodyStudioSvg(u) {
    const headS = (u.bsHead ?? 100) / 100;
    const bustS = (u.bsBust ?? 100) / 100;
    const waistS = (u.bsWaist ?? 100) / 100;
    const legS = (u.bsLeg ?? 100) / 100;
    const neckS = (u.bsNeck ?? 100) / 100;
    const shoulderS = (u.bsShoulder ?? 100) / 100;
    const thighS = (u.bsThigh ?? 100) / 100;
    const hScale = (u.bsHeight ?? 100) / 100;
    const pose = u.bsPose || 'rest';
    const region = u.bsRegion || 'height';
    const clothOn = u.bsCloth !== false;

    const crouchDip = pose === 'crouch' ? 20 : 0;
    const idleShift = pose === 'idle' ? 2.5 : 0;

    // Normalized body heights pinned to floor y = 172 (visualizing Floor Protection)
    const floorY = 172;
    const scalePx = 0.88 * (0.65 + 0.35 * hScale);
    const legPx = Math.max(42, (72 * legS - crouchDip) * scalePx);
    const pelvisY = floorY - legPx;
    const torsoPx = 42 * scalePx;
    const shoulderY = pelvisY - torsoPx;
    const neckPx = 8.5 * neckS * scalePx;
    const headR = Math.max(7.5, Math.min(18, 12.2 * headS * scalePx));
    const headY = shoulderY - neckPx - headR;

    const shoulderHW = 16.5 * shoulderS * scalePx;
    const waistHW = 10.0 * waistS * scalePx;
    const hipHW = (13.6 + (thighS - 1) * 4.5) * scalePx;
    const legGap = 5.4 * scalePx;
    const thighW = 6.3 * thighS * scalePx;
    const calfW = 4.4 * (0.65 + 0.35 * thighS) * scalePx;

    const armSpread = pose === 'rest' ? 16 : (pose === 'idle' ? 8 : 11);
    const elbowDrop = pose === 'crouch' ? 14 : 21;
    const handDrop = pose === 'crouch' ? 28 : 42;
    const kneeBendX = pose === 'crouch' ? 7 : 0;

    const cx = 90 + idleShift;
    const topHeadY = Math.max(8, headY - headR);
    const isAct = (id) => region === id;
    const mFill = (id) => (isAct(id) ? '#c9c2ff' : '#7f78dc');

    const torsoPath = [
      `M ${cx - shoulderHW} ${shoulderY}`,
      `Q ${cx} ${shoulderY - 3.2 * scalePx} ${cx + shoulderHW} ${shoulderY}`,
      `C ${cx + shoulderHW * 0.92} ${shoulderY + torsoPx * 0.35}, ${cx + waistHW} ${pelvisY - torsoPx * 0.36}, ${cx + waistHW} ${pelvisY - torsoPx * 0.22}`,
      `C ${cx + waistHW} ${pelvisY - torsoPx * 0.08}, ${cx + hipHW} ${pelvisY - torsoPx * 0.04}, ${cx + hipHW} ${pelvisY + 4 * scalePx}`,
      `L ${cx - hipHW} ${pelvisY + 4 * scalePx}`,
      `C ${cx - hipHW} ${pelvisY - torsoPx * 0.04}, ${cx - waistHW} ${pelvisY - torsoPx * 0.08}, ${cx - waistHW} ${pelvisY - torsoPx * 0.22}`,
      `C ${cx - waistHW} ${pelvisY - torsoPx * 0.36}, ${cx - shoulderHW * 0.92} ${shoulderY + torsoPx * 0.35}, ${cx - shoulderHW} ${shoulderY}`,
      'Z'
    ].join(' ');

    const bustR = Math.max(3.6, 5.8 * bustS * scalePx);
    const bustY = shoulderY + torsoPx * 0.31;
    const bustXOff = (5.3 + (bustS - 1) * 1.4) * scalePx;

    const lLegPath = `M ${cx - hipHW * 0.78} ${pelvisY + 2} L ${cx - legGap - kneeBendX} ${pelvisY + legPx * 0.52} L ${cx - legGap - 1} ${floorY} L ${cx - legGap + calfW} ${floorY} L ${cx - legGap - kneeBendX * 0.5 + calfW * 1.1} ${pelvisY + legPx * 0.52} L ${cx - legGap + thighW * 0.45} ${pelvisY + 6} Z`;
    const rLegPath = `M ${cx + hipHW * 0.78} ${pelvisY + 2} L ${cx + legGap + kneeBendX} ${pelvisY + legPx * 0.52} L ${cx + legGap + 1} ${floorY} L ${cx + legGap - calfW} ${floorY} L ${cx + legGap + kneeBendX * 0.5 - calfW * 1.1} ${pelvisY + legPx * 0.52} L ${cx + legGap - thighW * 0.45} ${pelvisY + 6} Z`;

    const clothPad = clothOn ? 3.2 : 0;
    const clothHalo = clothOn ? `<path d="${torsoPath}" fill="none" stroke="rgba(164,156,245,0.42)" stroke-width="${clothPad * 1.9}" stroke-linejoin="round" stroke-dasharray="3 2"/>` : '';

    const markers = [
      { id: 'height', x: 24, y: (topHeadY + floorY) * 0.5 },
      { id: 'head', x: cx, y: headY },
      { id: 'bust', x: cx, y: bustY },
      { id: 'waist', x: cx, y: pelvisY - torsoPx * 0.24 },
      { id: 'leg', x: cx + legGap + 1, y: pelvisY + legPx * 0.5 }
    ];

    return `
      <svg class="bs-svg" viewBox="0 0 180 188" aria-label="Body Studio 2D Silhouette">
        <defs>
          <linearGradient id="bsBodyGrad" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#cbc4ff" stop-opacity="0.92"/>
            <stop offset="52%" stop-color="#7c74db" stop-opacity="0.88"/>
            <stop offset="100%" stop-color="#484e84" stop-opacity="0.9"/>
          </linearGradient>
          <radialGradient id="bsFloorGlow" cx="50%" cy="50%" r="50%">
            <stop offset="0%" stop-color="#8b83ea" stop-opacity="0.45"/>
            <stop offset="100%" stop-color="#8b83ea" stop-opacity="0"/>
          </radialGradient>
        </defs>
        <g stroke="rgba(182,178,228,0.1)" stroke-width="1" stroke-dasharray="2 4">
          <line x1="16" y1="${floorY}" x2="164" y2="${floorY}" stroke="rgba(156,148,228,0.42)" stroke-dasharray="none"/>
          <line x1="36" y1="${shoulderY}" x2="154" y2="${shoulderY}"/>
          <line x1="36" y1="${pelvisY}" x2="154" y2="${pelvisY}"/>
          <line x1="36" y1="${topHeadY}" x2="154" y2="${topHeadY}"/>
        </g>
        <line x1="24" y1="${topHeadY}" x2="24" y2="${floorY}" stroke="rgba(156,148,228,0.45)" stroke-width="1.2"/>
        <line x1="20" y1="${topHeadY}" x2="28" y2="${topHeadY}" stroke="rgba(156,148,228,0.65)" stroke-width="1.2"/>
        <line x1="20" y1="${floorY}" x2="28" y2="${floorY}" stroke="rgba(156,148,228,0.65)" stroke-width="1.2"/>
        <ellipse cx="${cx}" cy="${floorY}" rx="34" ry="4.5" fill="url(#bsFloorGlow)"/>
        ${clothHalo}
        <g fill="url(#bsBodyGrad)">
          <rect x="${cx - 3.6 * scalePx}" y="${shoulderY - neckPx - 2}" width="${7.2 * scalePx}" height="${neckPx + 5}" rx="2"/>
          <ellipse cx="${cx}" cy="${headY}" rx="${headR * 0.88}" ry="${headR}"/>
          <path d="${torsoPath}"/>
          <path d="${lLegPath}"/>
          <path d="${rLegPath}"/>
          <path d="M ${cx - shoulderHW + 1} ${shoulderY + 2} L ${cx - shoulderHW - armSpread * 0.72} ${shoulderY + elbowDrop * scalePx} L ${cx - shoulderHW - armSpread} ${shoulderY + handDrop * scalePx}" stroke="url(#bsBodyGrad)" stroke-width="${5.0 * scalePx}" stroke-linecap="round" fill="none"/>
          <path d="M ${cx + shoulderHW - 1} ${shoulderY + 2} L ${cx + shoulderHW + armSpread * 0.72} ${shoulderY + elbowDrop * scalePx} L ${cx + shoulderHW + armSpread} ${shoulderY + handDrop * scalePx}" stroke="url(#bsBodyGrad)" stroke-width="${5.0 * scalePx}" stroke-linecap="round" fill="none"/>
        </g>
        <g fill="rgba(220,214,255,0.28)" stroke="rgba(235,232,255,0.34)" stroke-width="0.6">
          <ellipse cx="${cx - bustXOff}" cy="${bustY}" rx="${bustR}" ry="${bustR * 0.82}"/>
          <ellipse cx="${cx + bustXOff}" cy="${bustY}" rx="${bustR}" ry="${bustR * 0.82}"/>
        </g>
        ${markers.map(pt => `
          <g class="bs-marker ${isAct(pt.id) ? 'is-active' : ''}" data-bs-region="${pt.id}">
            ${isAct(pt.id) ? `<circle cx="${pt.x}" cy="${pt.y}" r="7.5" fill="rgba(164,156,245,0.24)" stroke="rgba(196,190,255,0.75)" stroke-width="1"/>` : ''}
            <circle cx="${pt.x}" cy="${pt.y}" r="3.2" fill="${mFill(pt.id)}" stroke="#10121c" stroke-width="1"/>
          </g>`).join('')}
      </svg>`;
  }

  function renderUnityScene() {
    return `
      <div class="mu-pane">
        <div class="u-tabbar">
          <div style="display:flex;align-items:flex-end">
            <span class="u-tab-active"><span>#</span>Scene</span>
            <span class="u-tab-inactive">Game</span>
          </div>
          <span class="u-tab-kebab">⋮</span>
        </div>
        <div class="mu-scene-bar">
          <span>Shaded ▾ &nbsp; 2D &nbsp; 💡</span>
          <span>Gizmos ▾</span>
        </div>
        <div class="mu-scene-stage" style="background:linear-gradient(180deg,#2B2F3A 0%,#262930 52%,#1F2127 52%,#1C1D22 100%)">
          <div class="mu-scene-grid"></div>
          <svg class="mu-gizmo" viewBox="0 0 46 52" aria-hidden="true">
            <line x1="23" y1="20" x2="38" y2="20" stroke="#E05A5A" stroke-width="2"/>
            <line x1="23" y1="20" x2="23" y2="5" stroke="#62C76E" stroke-width="2"/>
            <line x1="23" y1="20" x2="12" y2="30" stroke="#5A9CF0" stroke-width="2"/>
            <circle cx="38" cy="20" r="2.2" fill="#E05A5A"/>
            <circle cx="23" cy="5" r="2.2" fill="#62C76E"/>
            <circle cx="12" cy="30" r="2.2" fill="#5A9CF0"/>
            <rect x="19" y="16" width="8" height="8" rx="1" fill="#8C8C96" stroke="#222" stroke-width="0.8"/>
            <text x="23" y="46" fill="#9A9AA4" font-size="8" text-anchor="middle">Persp</text>
          </svg>
        </div>
      </div>`;
  }

  function renderUnityChanUV(mode) {
    if (!miniUnityCache) return '';
    const { UV_TEX_FULL, UV_TEX_FACE, UV_TEX_OUTFIT } = miniUnityCache;
    const u = state.uc;
    const m = tMU();
    const wireOp = u.uvWire !== false ? 0.36 : 0;
    if (mode === 'face-psd') {
      return `
        <div style="position:relative;width:100%;height:100%">
          <img src="${UV_TEX_FACE}" alt="Face_Base.psd UV" width="256" height="256" decoding="async" style="width:100%;height:100%;object-fit:cover;display:block" />
          <svg class="u-uv-svg" viewBox="0 0 100 100" style="position:absolute;inset:0;width:100%;height:100%;pointer-events:none">
            ${u.blush
              ? '<ellipse cx="30" cy="54" rx="10" ry="5" fill="rgba(255,104,148,0.34)"/><ellipse cx="70" cy="54" rx="10" ry="5" fill="rgba(255,104,148,0.34)"/>'
              : '<ellipse cx="30" cy="54" rx="10" ry="5" fill="rgba(246,214,198,0.58)"/><ellipse cx="70" cy="54" rx="10" ry="5" fill="rgba(246,214,198,0.58)"/>'}
          </svg>
          <span class="pc-canvas-tag">Face_Base.psd (UV0)</span>
        </div>`;
    }
    if (mode === 'hair-uv') {
      const eyesOn = u.uvHairEyes;
      const browsOn = u.uvHairBrows;
      return `
        <div class="u-uv-svg-wrap">
          <svg class="u-uv-svg" viewBox="0 0 200 200" aria-label="Sheer Hair Face UV Picker">
            <image href="${UV_TEX_FACE}" x="0" y="0" width="200" height="200" preserveAspectRatio="xMidYMid slice"/>
            <g stroke="rgba(115,190,255,${wireOp})" stroke-width="0.65" fill="none">
              <path d="M40,20 L160,20 L174,105 L100,152 L26,105 Z"/>
              <line x1="100" y1="20" x2="100" y2="152"/><line x1="26" y1="84" x2="174" y2="84"/>
            </g>
            <g class="u-uv-island ${browsOn ? 'is-painted' : ''}" data-uc-hairuv="uvHairBrows">
              <rect x="46" y="52" width="44" height="16" rx="4" fill="${browsOn ? 'rgba(255,148,42,0.52)' : 'rgba(115,168,255,0.12)'}" stroke="${browsOn ? '#FFB969' : '#73A8FF'}" stroke-width="1.2"/>
              <rect x="110" y="52" width="44" height="16" rx="4" fill="${browsOn ? 'rgba(255,148,42,0.52)' : 'rgba(115,168,255,0.12)'}" stroke="${browsOn ? '#FFB969' : '#73A8FF'}" stroke-width="1.2"/>
            </g>
            <g class="u-uv-island ${eyesOn ? 'is-painted' : ''}" data-uc-hairuv="uvHairEyes">
              <rect x="44" y="70" width="48" height="30" rx="5" fill="${eyesOn ? 'rgba(255,148,42,0.52)' : 'rgba(115,168,255,0.12)'}" stroke="${eyesOn ? '#FFB969' : '#73A8FF'}" stroke-width="1.4"/>
              <rect x="108" y="70" width="48" height="30" rx="5" fill="${eyesOn ? 'rgba(255,148,42,0.52)' : 'rgba(115,168,255,0.12)'}" stroke="${eyesOn ? '#FFB969' : '#73A8FF'}" stroke-width="1.4"/>
            </g>
          </svg>
        </div>`;
    }
    if (mode === 'brow') {
      return `
        <div class="u-uv-svg-wrap">
          <svg class="u-uv-svg" viewBox="0 0 180 104" aria-label="Eyebrow UV Texture">
            <image href="${UV_TEX_FACE}" x="0" y="-22" width="180" height="180" preserveAspectRatio="xMidYMid slice"/>
            <g class="u-uv-island ${u.uvBrowPainted ? 'is-painted' : ''}" data-uc-uvbrow="1" data-mu-step="3">
              <rect x="38" y="24" width="44" height="18" rx="4" fill="${u.uvBrowPainted ? 'rgba(255,148,42,0.48)' : 'rgba(115,168,255,0.14)'}" stroke="${u.uvBrowPainted ? '#FFB969' : '#73A8FF'}" stroke-width="1.3"/>
              <rect x="98" y="24" width="44" height="18" rx="4" fill="${u.uvBrowPainted ? 'rgba(255,148,42,0.48)' : 'rgba(115,168,255,0.14)'}" stroke="${u.uvBrowPainted ? '#FFB969' : '#73A8FF'}" stroke-width="1.3"/>
            </g>
            <rect x="0" y="86" width="180" height="18" fill="rgba(16,16,20,0.78)"/>
            <text x="90" y="98" fill="#D2D2DC" font-size="8.5" text-anchor="middle">${m.uvBrow} · UV0</text>
          </svg>
        </div>`;
    }
    if (mode === 'outfit') {
      const sel = u.uvMeshSleeve;
      return `
        <div class="u-uv-svg-wrap">
          <svg class="u-uv-svg" viewBox="0 0 220 116" aria-label="Outfit UV Wireframe">
            <image href="${UV_TEX_OUTFIT}" x="0" y="0" width="220" height="116" preserveAspectRatio="xMidYMid slice"/>
            <g class="u-uv-island ${sel ? 'is-selected' : ''}" data-uc-uvsleeve="1" data-mu-step="3">
              <rect x="4" y="56" width="32" height="56" rx="4" fill="${sel ? 'rgba(232,145,207,0.48)' : 'rgba(115,168,255,0.1)'}" stroke="${sel ? '#E891CF' : '#73A8FF'}" stroke-width="1.4"/>
              <rect x="78" y="56" width="32" height="56" rx="4" fill="${sel ? 'rgba(232,145,207,0.48)' : 'rgba(115,168,255,0.1)'}" stroke="${sel ? '#E891CF' : '#73A8FF'}" stroke-width="1.4"/>
            </g>
          </svg>
        </div>`;
    }
    return `
      <div class="u-uv-svg-wrap">
        <svg class="u-uv-svg" viewBox="0 0 200 200" aria-label="Avatar UV Atlas">
          <image href="${UV_TEX_FULL}" x="0" y="0" width="200" height="200" preserveAspectRatio="xMidYMid slice"/>
          <g stroke="rgba(115,190,255,${wireOp})" stroke-width="0.65" fill="none">
            <line x1="100" y1="0" x2="100" y2="200"/><line x1="0" y1="100" x2="200" y2="100"/>
          </g>
          <g class="u-uv-island ${u.uvMaskFace ? 'is-painted' : ''}" data-uc-uvisland="uvMaskFace" data-mu-step="3">
            <rect x="4" y="4" width="92" height="92" rx="3" fill="${u.uvMaskFace ? 'rgba(255,148,42,0.44)' : 'transparent'}" stroke="${u.uvMaskFace ? '#FFB969' : 'rgba(115,168,255,0.45)'}" stroke-width="1.2"/>
          </g>
          <g class="u-uv-island ${u.uvMaskHair ? 'is-painted' : ''}" data-uc-uvisland="uvMaskHair" data-mu-step="3">
            <rect x="104" y="4" width="92" height="92" rx="3" fill="${u.uvMaskHair ? 'rgba(255,148,42,0.44)' : 'transparent'}" stroke="${u.uvMaskHair ? '#FFB969' : 'rgba(115,168,255,0.45)'}" stroke-width="1.2"/>
          </g>
          <g class="u-uv-island ${u.uvMaskTorso ? 'is-painted' : ''}" data-uc-uvisland="uvMaskTorso" data-mu-step="3">
            <rect x="4" y="104" width="92" height="92" rx="3" fill="${u.uvMaskTorso ? 'rgba(255,148,42,0.44)' : 'transparent'}" stroke="${u.uvMaskTorso ? '#FFB969' : 'rgba(115,168,255,0.45)'}" stroke-width="1.2"/>
          </g>
          <g class="u-uv-island ${u.uvMaskSkirt ? 'is-painted' : ''}" data-uc-uvisland="uvMaskSkirt" data-mu-step="3">
            <rect x="104" y="104" width="92" height="92" rx="3" fill="${u.uvMaskSkirt ? 'rgba(255,148,42,0.44)' : 'transparent'}" stroke="${u.uvMaskSkirt ? '#FFB969' : 'rgba(115,168,255,0.45)'}" stroke-width="1.2"/>
          </g>
        </svg>
      </div>`;
  }

  function buildMiniUnityMenuRows(tool, step, ptr) {
    if (!miniUnityCache) return '';
    const { UNITY_MACARON_MENU } = miniUnityCache;
    const selFirst = isSelectFirstTool(tool.id);
    const menuStep = selFirst ? 1 : 0;
    const nextStep = selFirst ? 2 : 1;
    return UNITY_MACARON_MENU.map((item) => {
      if (item.sep) return '<div class="mu-dd-sep"></div>';
      const isCur = item.toolId === tool.id && (
        !item.sub ||
        (tool.id === 'lilmcr-core' && item.label === 'lilMCR') ||
        (tool.id === 'pcss' && item.label === 'lilMCR PCSS') ||
        (tool.id === 'param-compressor' && item.label.startsWith('Param Compressor'))
      );
      const disabledCur = isCur && selFirst && step === 0;
      const subHtml = item.children ? `
        <div class="mu-subdd">
          ${item.children.map((c, ci) => {
            const isLeafTarget = isCur && ci === 0;
            const batchAttr = c.openBatch ? ` data-mu-openbatch="${c.openBatch}"` : '';
            return `<button type="button" class="mu-dd-row ${isLeafTarget ? 'is-target' : ''}" ${isLeafTarget ? `data-mu-step="${nextStep}"` : `data-mu-jump="${c.toolId}"`}${batchAttr}>
              <span>${c.label}</span>${isLeafTarget && step === menuStep ? ptr : ''}
            </button>`;
          }).join('')}
        </div>` : '';

      return `
        <div class="mu-dd-wrap ${isCur && item.children && step === menuStep ? 'sub-open' : ''}">
          <button type="button" class="mu-dd-row ${isCur ? 'is-target' : ''} ${disabledCur ? 'u-dis' : ''}" ${disabledCur ? 'disabled' : (isCur ? `data-mu-step="${nextStep}"` : `data-mu-jump="${item.toolId}"`)}>
            <span>${item.label}</span>
            <span style="display:inline-flex;align-items:center;gap:4px">${isCur && !item.children && step === menuStep ? ptr : ''}${item.sub ? '<span>▸</span>' : ''}</span>
          </button>
          ${subHtml}
        </div>`;
    }).join('');
  }

  function buildMiniUnityHier(tool, step, ptr) {
    const selFirst = isSelectFirstTool(tool.id);
    const dragHint = (name) => {
      if (selFirst) return (step === 0 && name === 'UnityChan') ? ptr : '';
      if (step !== 1) return '';
      const bodyTools = ['eye-ao-guard', 'edge-fade', 'mask-generator', 'sheer-hair'];
      const outfitTools = ['mesh-editor'];
      if (bodyTools.includes(tool.id) && name === 'Body') return ptr;
      if (outfitTools.includes(tool.id) && name === 'Outfit_Dress') return ptr;
      if (!bodyTools.includes(tool.id) && !outfitTools.includes(tool.id) && tool.id !== 'photo-craft' && name === 'UnityChan') return ptr;
      return '';
    };
    const hierDim = selFirst ? (step === 1) : (step === 0);
    const unityChanSel = selFirst ? (step === 1) : (step >= 1);
    return `
      <div class="mu-pane ${hierDim ? 'is-soft' : ''}">
        <div class="u-tabbar"><span class="u-tab-active"><span>≡</span>Hierarchy</span><span class="u-tab-kebab">⋮</span></div>
        <div class="u-hier-toolbar"><span>＋ ▾</span><span class="u-hier-search">🔍</span></div>
        <div class="u-hier-scene">▾ SampleScene*</div>
        <div class="u-hier-list">
          <button type="button" class="u-hrow ${unityChanSel ? 'u-sel' : ''}" draggable="true" data-mu-drag="UnityChan" ${selFirst && step === 0 ? 'data-mu-step="1"' : ''}>
            <span class="u-tri">▾</span><span class="u-cube prefab"></span><span class="u-prefab-name">UnityChan</span>${dragHint('UnityChan')}
          </button>
          <button type="button" class="u-hrow u-sub" draggable="true" data-mu-drag="Armature"><span class="u-tri">▸</span><span class="u-cube"></span><span>Armature</span></button>
          <button type="button" class="u-hrow u-sub" draggable="true" data-mu-drag="Body"><span class="u-tri"></span><span class="u-cube"></span><span>Body</span>${dragHint('Body')}</button>
          <button type="button" class="u-hrow u-sub" draggable="true" data-mu-drag="Hair_Front"><span class="u-tri"></span><span class="u-cube"></span><span>Hair_Front</span></button>
          <button type="button" class="u-hrow u-sub" draggable="true" data-mu-drag="Outfit_Dress"><span class="u-tri"></span><span class="u-cube"></span><span>Outfit_Dress</span>${dragHint('Outfit_Dress')}</button>
        </div>
      </div>`;
  }

  function buildMiniUnitySteps(step, doneAll) {
    return `
      ${[0, 1, 2, 3].map(i => `<button type="button" class="mu-sdot ${doneAll || i < step ? 'done' : (i === step ? 'active' : '')}" data-mu-jumpstep="${i}">${doneAll && i === 3 ? '✓' : i + 1}</button>`).join('')}
      <button type="button" class="mu-sdot" data-mu-replay="1" title="Reset">↺</button>`;
  }

  function buildFloatingBatchWindow(doneAll, ptr) {
    if (!state.batchPopup) return '';
    const u = state.uc;
    const m = tMU();
    if (state.batchPopup === 'core') {
      return `
        <div class="mu-float-win" role="dialog" aria-label="lilMCR Batch Settings">
          <div class="mu-float-head"><span class="u-tab-active"><span>⊞</span>${m.batchCoreTab}</span><button type="button" class="mu-float-close" data-mu-closebatch="1" aria-label="Close">✕</button></div>
          <div class="u-body">
            <div class="mcr-banner"><div class="mcr-banner-title">${m.batchCoreTab}</div><div class="mcr-banner-sub">${m.batchCoreSub}</div></div>
            <div class="u-srow"><span class="u-flabel">${m.contactShadow}</span><input type="range" min="0" max="100" value="${u.contactShadow || 65}" data-uc-range="contactShadow" data-unit="%" /><span class="u-numbox">${u.contactShadow || 65}%</span></div>
            <div class="u-srow"><span class="u-flabel">${m.depthRim}</span><input type="range" min="0" max="100" value="${u.rimLight || 40}" data-uc-range="rimLight" data-unit="%" /><span class="u-numbox">${u.rimLight || 40}%</span></div>
            <div class="u-btn-row"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.btnBatchApplied : m.btnBatchDone} ${!doneAll ? ptr : ''}</button></div>
          </div>
        </div>`;
    }
    if (state.batchPopup === 'pcss') {
      return `
        <div class="mu-float-win" role="dialog" aria-label="lilMCR PCSS Batch">
          <div class="mu-float-head"><span class="u-tab-active"><span>⊞</span>${m.batchPcssTab}</span><button type="button" class="mu-float-close" data-mu-closebatch="1" aria-label="Close">✕</button></div>
          <div class="u-body">
            <div class="mcr-banner"><div class="mcr-banner-title">${m.batchPcssTab}</div><div class="mcr-banner-sub">${m.batchPcssSub}</div></div>
            <div class="u-srow"><span class="u-flabel">${m.pcssSoft}</span><input type="range" min="10" max="100" value="${u.shadowBlur || 58}" data-uc-range="shadowBlur" data-unit="%" /><span class="u-numbox">${u.shadowBlur || 58}%</span></div>
            <div class="u-btn-row"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.btnPcssDone : m.btnConfirm} ${!doneAll ? ptr : ''}</button></div>
          </div>
        </div>`;
    }
    if (state.batchPopup === 'hair-uv') {
      const picked = (u.uvHairEyes ? 30 : 0) + (u.uvHairBrows ? 12 : 0);
      return `
        <div class="mu-float-win" role="dialog" aria-label="Sheer Hair UV Picker">
          <div class="mu-float-head"><span class="u-tab-active"><span>⊞</span>${m.hairUvTab}</span><button type="button" class="mu-float-close" data-mu-closebatch="1" aria-label="Close">✕</button></div>
          <div class="u-body">
            <div style="font-weight:700;font-size:10px;color:#E6E6EE;margin-bottom:4px">${m.hairUvHint}</div>
            <div id="muHairUvCanvas">${renderUnityChanUV('hair-uv')}</div>
            <div id="muHairUvCount" style="font-size:9.5px;color:#C8C8D4;margin:4px 0">${m.uvPicked.replace('{0}', String(picked))}</div>
            <div class="u-btn-row"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.shDone : m.btnConfirm} ${!doneAll ? ptr : ''}</button></div>
          </div>
        </div>`;
    }
    return '';
  }

  function buildLiveToolPane(toolId, step, doneAll, ptr) {
    const m = tMU();
    const curLang = lang();
    const tab = (name, ico = '⊞') => `<div class="u-tabbar"><span class="u-tab-active"><span>${ico}</span>${name}</span><span class="u-tab-kebab">⋮</span></div>`;
    const langPop = () => `
      <div class="u-lang-row">
        <span>${m.langLabel}</span>
        <select class="u-lang-select" data-mu-lang="1" aria-label="Tool Language">
          <option value="ja" ${curLang === 'ja' ? 'selected' : ''}>日本語</option>
          <option value="zh" ${curLang === 'zh' ? 'selected' : ''}>繁體中文</option>
          <option value="en" ${curLang === 'en' ? 'selected' : ''}>English</option>
          <option value="ko" ${curLang === 'ko' ? 'selected' : ''}>한국어</option>
        </select>
      </div>`;
    const compHead = (title) => `<div class="u-comp-head"><span class="u-comp-left"><span class="u-tri">▾</span><span class="u-cs-ico">C#</span><span>${title}</span></span><span class="u-tab-kebab">? ⋮</span></div>`;
    const dropField = (label, assignedName, emptyLabel, isTargetStep) => `
      <div class="u-frow">
        <span class="u-flabel">${label}</span>
        <div style="display:flex;align-items:center;gap:4px;min-width:0">
          <div class="u-obj ${assignedName ? '' : 'is-empty'}" style="flex:1" data-mu-drop="1">
            <span class="u-obj-l"><span style="color:${assignedName ? '#7CC0FF' : '#777'}">◇</span><span>${assignedName || emptyLabel}</span></span>
            <span class="u-obj-pick">◎</span>
          </div>
          ${isTargetStep ? ptr : ''}
        </div>
      </div>`;

    if (step === 0 || (isSelectFirstTool(toolId) && step === 1)) {
      const selInfo = (isSelectFirstTool(toolId) && step === 1) ? 'UnityChan (GameObject)' : 'Inspector';
      return `<div class="mu-pane is-soft">${tab('Inspector', 'ⓘ')}<div class="mu-idle">${selInfo}</div></div>`;
    }

    const assigned = step >= 2;
    const u = state.uc;

    switch (toolId) {
      case 'lilmcr-core':
        return `<div class="mu-pane">${tab(m.coreTab)}<div class="u-body">
          <div class="mcr-banner"><div class="mcr-banner-title">lilMCR</div><div class="mcr-banner-sub">${m.coreSub}</div></div>
          ${langPop()}
          <div class="mcr-step-hdr"><span class="mcr-step-num">1</span><span>${m.stepAvatar}</span></div>
          <div class="mcr-box">${dropField('Avatar', assigned ? 'UnityChan' : '', 'None (GameObject)', step === 1)}</div>
          <div class="mcr-step-hdr ${assigned ? '' : 'u-dis'}"><span class="mcr-step-num">3</span><span>${m.stepQualConv}</span></div>
          <div class="mcr-box ${assigned ? '' : 'u-dis'}">
            <div class="u-btn-row"><button type="button" class="u-btn u-big ${step >= 3 ? 'u-done' : 'u-mcr'}" data-mu-step="3">${step >= 3 ? m.btnConverted : m.btnConvert} ${step === 2 ? ptr : ''}</button></div>
          </div>
          ${step >= 3 ? `<div class="u-helpbox ok"><span>✓</span><span>${m.coreDoneMsg}</span></div><div class="u-btn-row"><button type="button" class="u-btn u-big u-mcr" data-mu-openbatch="core">${m.btnOpenBatchCore} ${!state.batchPopup && !doneAll ? ptr : ''}</button></div>` : ''}
        </div></div>`;
      case 'pcss':
        return `<div class="mu-pane">${tab(m.pcssTab)}<div class="u-body">
          <div class="mcr-banner"><div class="mcr-banner-title">lilMCR PCSS</div><div class="mcr-banner-sub">${m.pcssSub}</div></div>
          ${langPop()}
          <div class="mcr-box">${dropField('Avatar', assigned ? 'UnityChan' : '', 'None (GameObject)', step === 1)}</div>
          <div class="mcr-box ${assigned ? '' : 'u-dis'}"><div class="u-btn-row"><button type="button" class="u-btn u-big ${step >= 3 ? 'u-done' : 'u-mcr'}" data-mu-step="3">${step >= 3 ? m.btnAppliedPcss : m.btnApply} ${step === 2 ? ptr : ''}</button></div></div>
          ${step >= 3 ? `<div class="u-helpbox ok"><span>✓</span><span>${m.pcssDoneMsg}</span></div><div class="u-btn-row"><button type="button" class="u-btn u-big u-mcr" data-mu-openbatch="pcss">${m.btnOpenBatchPcss} ${!state.batchPopup && !doneAll ? ptr : ''}</button></div>` : ''}
        </div></div>`;
      case 'world-shadow':
        return `<div class="mu-pane">${tab(m.wsTab)}<div class="u-body">
          <div class="mcr-banner"><div class="mcr-banner-title">${m.wsTab}</div><div class="mcr-banner-sub">${m.wsSub}</div></div>
          ${langPop()}
          <div class="mcr-box">${dropField(m.avatarLabel, assigned ? 'UnityChan' : '', 'None (GameObject)', step === 1)}</div>
          <div class="mcr-box ${assigned ? '' : 'u-dis'}">
            <div class="u-srow"><span class="u-flabel">${m.wsStrength}</span><input type="range" min="0" max="100" value="${u.wsStrength ?? 40}" data-uc-range="wsStrength" /><span class="u-numbox">${((u.wsStrength ?? 40) / 100).toFixed(2)}</span></div>
            <div class="u-srow"><span class="u-flabel">${m.wsSoftness}</span><input type="range" min="0" max="60" value="${u.wsSoftness ?? 15}" data-uc-range="wsSoftness" /><span class="u-numbox">${((u.wsSoftness ?? 15) / 10).toFixed(1)}</span></div>
            <div class="u-btn-row"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.wsBtnDone : m.wsBtnCreate} ${step >= 2 && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
      case 'skin-press':
        return `<div class="mu-pane">${tab(m.spTab)}<div class="u-body">
          <div class="mcr-banner"><div class="mcr-banner-title">${m.spTab}</div><div class="mcr-banner-sub">${m.spSub}</div></div>
          ${langPop()}
          <div class="mcr-box">
            ${dropField('Avatar', assigned ? 'UnityChan' : '', 'None (GameObject)', step === 1)}
            ${assigned && step === 2 ? `<div class="u-btn-row"><button type="button" class="u-btn u-big u-mcr" data-mu-step="3">${m.spAddBtn} ${ptr}</button></div>` : ''}
          </div>
          <div class="mcr-box ${step >= 3 ? '' : 'u-dis'}">
            <div class="u-srow"><span class="u-flabel">${m.spTestDepth}</span><input type="range" min="0" max="100" value="${u.skinDent || 62}" data-uc-range="skinDent" data-unit="%" /><span class="u-numbox">${u.skinDent || 62}%</span></div>
            <div class="u-btn-row"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.spHandDone : m.spMakeHand} ${step >= 3 && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
      case 'sheer-hair':
        return `<div class="mu-pane">${tab('Inspector', 'ⓘ')}${compHead('Macaron Sheer Hair (Script)')}<div class="u-body">
          ${langPop()}
          ${dropField(m.shFaceRen, assigned ? 'Body' : '', 'None (Renderer)', step === 1)}
          <div class="${assigned ? '' : 'u-dis'}">
            <button type="button" class="u-check u-on" data-sim-toggle data-mu-step="3"><span class="u-check-box">✓</span>0: Hair_Main (lilMCR) ${step === 2 ? ptr : ''}</button>
            <div class="u-srow" style="margin-top:5px"><span class="u-flabel">${m.shAlpha}</span><input type="range" min="15" max="100" value="${Math.round(u.sheerAlpha * 100)}" data-uc-range="sheerAlpha" data-unit="%" /><span class="u-numbox">${Math.round(u.sheerAlpha * 100)}%</span></div>
            <div class="u-btn-row ${step >= 3 ? '' : 'u-dis'}"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-openbatch="hair-uv">${doneAll ? m.shDone : m.shUvBtn} ${step >= 3 && !state.batchPopup && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
      case 'photo-craft':
        return `<div class="mu-pane pc-theme">${tab('PhotoCraft')}<div class="u-body">
          ${langPop()}
          ${dropField('PSD / Material', assigned ? 'Face_Base.psd' : '', 'None (PSD / Texture)', step === 1)}
          <div class="pc-layout ${assigned ? '' : 'u-dis'}" style="margin-top:5px">
            <div class="pc-rail"><button type="button" class="pc-tool u-on">V</button><button type="button" class="pc-tool">B</button><button type="button" class="pc-tool">U</button></div>
            <div class="pc-canvas">${renderUnityChanUV('face-psd')}</div>
            <div class="pc-layers"><div class="pc-lrow u-marked"><span>Eye_Blush</span><button type="button" class="u-eye-btn ${u.blush ? '' : 'u-off'}" data-uc-blush="1">👁 ${step === 2 ? ptr : ''}</button></div></div>
          </div>
          <div class="u-btn-row ${step >= 3 ? '' : 'u-dis'}"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.pcBakeDone : m.pcBake} ${step >= 3 && !doneAll ? ptr : ''}</button></div>
        </div></div>`;
      case 'color-changer':
        return `<div class="mu-pane">${tab('lilMCR · Color Changer')}<div class="u-body">
          ${langPop()}
          ${dropField('Target', assigned ? 'UnityChan' : '', 'None (GameObject)', step === 1)}
          <div class="${assigned ? '' : 'u-dis'}">
            <div class="cc-swatches">
              <button type="button" class="cc-sw ${u.outfitColor === '#8B7CF6' ? 'u-on' : ''}" style="background:#8B7CF6" data-uc-color="#8B7CF6"></button>
              <button type="button" class="cc-sw ${u.outfitColor === '#73A8FF' ? 'u-on' : ''}" style="background:#73A8FF" data-uc-color="#73A8FF"></button>
              <button type="button" class="cc-sw ${u.outfitColor === '#E891CF' ? 'u-on' : ''}" style="background:#E891CF" data-uc-color="#E891CF"></button>
              <button type="button" class="cc-sw ${u.outfitColor === '#45C4B8' ? 'u-on' : ''}" style="background:#45C4B8" data-uc-color="#45C4B8"></button>
            </div>
            <div class="u-btn-row ${step >= 3 ? '' : 'u-dis'}"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.ccDone : m.ccApply} ${step >= 3 && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
      case 'menu-studio':
        return `<div class="mu-pane">${tab('Menu Studio')}<div class="u-body">
          <div class="mcr-banner"><div class="mcr-banner-title">lilMCR Menu Studio</div><div class="mcr-banner-sub">${m.msSub}</div></div>
          ${langPop()}
          ${dropField('Avatar', assigned ? 'UnityChan' : '', 'None (VRCAvatarDescriptor)', step === 1)}
          ${assigned && step === 2 ? `<div class="mcr-box"><button type="button" class="u-btn u-big u-mcr" style="width:100%" data-mu-step="3">${m.msStartEdit} ${ptr}</button></div>` : ''}
          ${step >= 3 ? `<div class="u-btn-row"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.msDocDone : m.msDocBtn} ${!doneAll ? ptr : ''}</button></div>` : ''}
        </div></div>`;
      case 'body-studio': {
        const bsTab = u.bsTab || 'main';
        const bsPreset = u.bsPreset || 'balanced';
        const bsPose = u.bsPose || 'rest';
        const bsDirty = !u.bsApplied && !doneAll;
        const bsRow = (label, key, min, max, unit = '%') => {
          const val = u[key] ?? 100;
          return `<div class="u-srow"><span class="u-flabel">${label}</span><input type="range" min="${min}" max="${max}" value="${val}" data-uc-range="${key}" data-unit="${unit}" data-bs-slider="1" /><span class="u-numbox">${val}${unit}</span></div>`;
        };
        const tabBodyHtml = bsTab === 'main'
          ? `${bsRow(m.bsHeight, 'bsHeight', 75, 125)}${bsRow(m.bsHead, 'bsHead', 70, 145)}${bsRow(m.bsBust, 'bsBust', 60, 150)}${bsRow(m.bsWaist, 'bsWaist', 75, 130)}${bsRow(m.bsLeg, 'bsLeg', 80, 125)}`
          : (bsTab === 'fine'
            ? `${bsRow(m.bsNeck, 'bsNeck', 75, 135)}${bsRow(m.bsShoulder, 'bsShoulder', 85, 125)}${bsRow(m.bsThigh, 'bsThigh', 80, 135)}
               <button type="button" class="u-check bs-check ${u.bsCloth !== false ? 'u-on' : ''}" data-bs-cloth="1"><span class="u-check-box">${u.bsCloth !== false ? '✓' : ''}</span>${m.bsCloth}</button>`
            : `<div class="bs-presets">
                <button type="button" class="bs-pbtn ${bsPreset === 'balanced' ? 'is-on' : ''}" data-bs-preset="balanced">${m.bsPresetBal}</button>
                <button type="button" class="bs-pbtn ${bsPreset === 'petite' ? 'is-on' : ''}" data-bs-preset="petite">${m.bsPresetPetite}</button>
                <button type="button" class="bs-pbtn ${bsPreset === 'model' ? 'is-on' : ''}" data-bs-preset="model">${m.bsPresetModel}</button>
                <button type="button" class="bs-pbtn" data-bs-preset="reset">${m.bsPresetReset}</button>
               </div>`);
        return `<div class="mu-pane bs-sim-shell">${tab(m.bsTab)}<div class="u-body">
          <div class="mcr-banner"><div class="mcr-banner-title">${m.bsTab}</div><div class="mcr-banner-sub">${m.bsSub}</div></div>
          ${langPop()}
          ${dropField(m.avatarLabel, assigned ? 'UnityChan' : '', 'None (Humanoid)', step === 1)}
          <div class="bs-sim-body ${assigned ? '' : 'u-dis'}">
            <div class="bs-stage">
              <div class="bs-stage-svg" id="bsSilhouetteSlot">${renderBodyStudioSvg(u)}</div>
              <div class="bs-stage-side">
                <div class="bs-metrics" id="bsMetricsSlot">${renderBodyStudioMetrics(u)}</div>
                <div class="bs-pose-row">
                  <button type="button" class="bs-chip ${bsPose === 'rest' ? 'is-on' : ''}" data-bs-pose="rest">${m.bsPoseRest}</button>
                  <button type="button" class="bs-chip ${bsPose === 'idle' ? 'is-on' : ''}" data-bs-pose="idle">${m.bsPoseIdle}</button>
                  <button type="button" class="bs-chip ${bsPose === 'crouch' ? 'is-on' : ''}" data-bs-pose="crouch">${m.bsPoseCrouch}</button>
                </div>
              </div>
            </div>
            <div class="bs-tabs" role="tablist" aria-label="Body Studio controls">
              <button type="button" class="bs-tab ${bsTab === 'main' ? 'is-on' : ''}" role="tab" aria-selected="${bsTab === 'main'}" data-bs-tab="main">${m.bsMainTab}</button>
              <button type="button" class="bs-tab ${bsTab === 'fine' ? 'is-on' : ''}" role="tab" aria-selected="${bsTab === 'fine'}" data-bs-tab="fine">${m.bsFineTab}</button>
              <button type="button" class="bs-tab ${bsTab === 'presets' ? 'is-on' : ''}" role="tab" aria-selected="${bsTab === 'presets'}" data-bs-tab="presets">${m.bsPresetTab}</button>
            </div>
            <div class="bs-tab-body">${tabBodyHtml}</div>
            <div class="bs-draft-bar">
              <span class="bs-draft-badge ${bsDirty ? 'is-dirty' : 'is-clean'}" id="bsDraftBadge">${bsDirty ? m.bsDraftDirty : m.bsDraftClean}</span>
              <button type="button" class="u-btn ${doneAll || u.bsApplied ? 'u-done' : 'u-mcr'}" data-mu-finish="1" data-bs-apply="1">${doneAll ? m.bsApplied : m.bsApply} ${step >= 2 && !doneAll && bsDirty ? ptr : ''}</button>
            </div>
          </div>
        </div></div>`;
      }
      case 'mesh-editor':
        return `<div class="mu-pane">${tab(m.meTab)}<div class="u-body">
          ${langPop()}
          ${dropField(m.meRen, assigned ? 'Outfit_Dress' : '', 'None (Renderer)', step === 1)}
          <div class="${assigned ? '' : 'u-dis'}">
            <div style="margin-top:4px">${renderUnityChanUV('outfit')}</div>
            <div class="u-btn-row ${step >= 3 ? '' : 'u-dis'}"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.meDone : m.meDelete} ${step >= 3 && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
      case 'mask-generator':
        return `<div class="mu-pane">${tab('Mask Generator')}<div class="u-body">
          ${langPop()}
          ${dropField(m.meRen, assigned ? 'Body' : '', 'None (Renderer)', step === 1)}
          <div class="${assigned ? '' : 'u-dis'}">
            <div style="margin-top:4px">${renderUnityChanUV('body')}</div>
            <div class="u-btn-row ${step >= 3 ? '' : 'u-dis'}"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.mgDone : m.mgExport} ${step >= 3 && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
      case 'edge-fade':
        return `<div class="mu-pane">${tab(m.efTab)}<div class="u-body">
          ${langPop()}
          ${dropField(m.efMesh, assigned ? 'Body' : '', 'None (Renderer)', step === 1)}
          <div class="${assigned ? '' : 'u-dis'}">
            <div style="margin-top:4px">${renderUnityChanUV('brow')}</div>
            <div class="u-btn-row ${step >= 3 ? '' : 'u-dis'}"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? m.efDone : m.btnApply} ${step >= 3 && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
      default:
        return `<div class="mu-pane">${tab('Inspector', 'ⓘ')}<div class="u-body">
          ${langPop()}
          ${dropField('Avatar / Mesh', assigned ? 'UnityChan' : '', 'None (Object)', step === 1)}
          <div class="${assigned ? '' : 'u-dis'}">
            ${step === 2 ? `<div class="u-btn-row"><button type="button" class="u-btn u-big u-mcr" data-mu-step="3">${m.btnApply} ${ptr}</button></div>` : ''}
            <div class="u-btn-row ${step >= 3 ? '' : 'u-dis'}"><button type="button" class="u-btn u-big ${doneAll ? 'u-done' : 'u-mcr'}" data-mu-finish="1">${doneAll ? '✓ OK' : m.btnConfirm} ${step >= 3 && !doneAll ? ptr : ''}</button></div>
          </div>
        </div></div>`;
    }
  }

  function renderMiniUnity(tool) {
    const step = Math.max(0, Math.min(3, state.activeStep || 0));
    const doneAll = Boolean(state.simDone);
    const ptr = '<span class="u-ptr" aria-hidden="true">◀</span>';
    const menuOpen = isSelectFirstTool(tool.id) ? (step === 1) : (step === 0);

    const projectHtml = `
      <div class="mu-project">
        <div class="u-tabbar">
          <div style="display:flex;align-items:flex-end">
            <span class="u-tab-active"><span>▤</span>Project</span>
            <span class="u-tab-inactive">Console</span>
          </div>
          <span class="u-tab-kebab">⋮</span>
        </div>
        <div class="mu-proj-body">
          <div class="mu-proj-tree">
            <div class="u-hrow"><span class="u-tri">▾</span><span>📁 Assets</span></div>
            <div class="u-hrow u-sub u-sel"><span class="u-tri">▾</span><span>📁 !Macaron_edit</span></div>
            <div class="u-hrow u-sub"><span class="u-tri">▸</span><span>📁 UnityChan</span></div>
          </div>
          <div class="mu-proj-grid">
            <button type="button" class="mu-asset" draggable="true" data-mu-drag="UnityChan">
              <span class="mu-asset-ico">🧊</span><span class="mu-asset-name">UnityChan.prefab</span>
            </button>
            <button type="button" class="mu-asset">
              <span class="mu-asset-ico">⚪</span><span class="mu-asset-name">Body_Skin.mat</span>
            </button>
            <button type="button" class="mu-asset ${tool.id === 'photo-craft' && step === 1 ? 'u-sel' : ''}" draggable="true" data-mu-drag="Face_Base.psd">
              <span class="mu-asset-ico">🖼</span><span class="mu-asset-name">Face_Base.psd</span>
            </button>
            <button type="button" class="mu-asset">
              <span class="mu-asset-ico">✨</span><span class="mu-asset-name">lilMCR.shader</span>
            </button>
          </div>
        </div>
      </div>`;

    return `
      <div class="mini-unity" id="miniUnity" data-tool="${tool.id}">
        <div class="mu-topbar">
          <div class="mu-menus">
            <span class="mu-mitem">File</span><span class="mu-mitem">Edit</span><span class="mu-mitem">Assets</span><span class="mu-mitem">GameObject</span><span class="mu-mitem">Component</span>
            <div class="mu-macaron-anchor">
              <button type="button" class="mu-macaron-btn ${menuOpen ? 'open' : ''}" id="muMacaronToggle"><span>Macaron</span></button>
              <div class="mu-dd ${menuOpen ? 'open' : ''}" id="muMacaronDd">${buildMiniUnityMenuRows(tool, step, ptr)}</div>
            </div>
            <span class="mu-mitem">Window</span>
          </div>
          <div class="mu-steps" id="muStepsSlot">${buildMiniUnitySteps(step, doneAll)}</div>
        </div>
        <div class="mu-playbar" aria-hidden="true">
          <div class="mu-play-group"><span class="mu-pbtn active">✥</span><span class="mu-pbtn">↻</span><span class="mu-pbtn">⤢</span></div>
          <div class="mu-play-group"><span class="mu-pbtn">▶</span><span class="mu-pbtn">⏸</span><span class="mu-pbtn">⏭</span></div>
          <div class="mu-play-group"><span class="mu-pbtn">Default ▾</span></div>
        </div>
        <div class="mu-workspace">
          <div id="muHierSlot" style="display:contents">${buildMiniUnityHier(tool, step, ptr)}</div>
          ${renderUnityScene()}
          <div id="muRightSlot" style="display:contents">${buildLiveToolPane(tool.id, step, doneAll, ptr)}</div>
          <div id="muFloatSlot" style="display:contents">${buildFloatingBatchWindow(doneAll, ptr)}</div>
        </div>
        ${projectHtml}
      </div>`;
  }

  function renderTabBody(tool) {
    const ui = tUI();
    const loc = tTool(tool);

    if (state.tab === 'features') {
      const extra = tool.id === 'lilmcr-core' ? `
        <div class="mini-compare">
          <div>
            <strong style="display:block;font-size:0.94rem;">${esc(ui.modeTitle)}</strong>
            <span style="font-size:0.86rem;color:var(--ink-soft);">
              ${esc(state.shaderMode === 'full' ? ui.modeFullDesc : ui.modePcssDesc)}
            </span>
          </div>
          <div class="mini-switch">
            <button type="button" class="${state.shaderMode === 'full' ? 'active' : ''}" data-smode="full">${esc(ui.modeFullBtn)}</button>
            <button type="button" class="${state.shaderMode === 'pcss' ? 'active' : ''}" data-smode="pcss">${esc(ui.modePcssBtn)}</button>
          </div>
        </div>` : '';

      return `
        <div class="tab-panel">
          <div class="feat-grid">
            ${loc.features.map(f => `<div class="feat-card"><h3>${esc(f.t)}</h3><p>${esc(f.d)}</p></div>`).join('')}
          </div>
          ${extra}
        </div>`;
    }

    if (state.tab === 'usage') {
      const mode = state.usageMode || 'text';
      const subTabBar = `
        <div class="usage-mode-bar">
          <div class="usage-subtabs" role="tablist" aria-label="Usage view mode">
            <button type="button" role="tab" class="usage-subtab ${mode === 'text' ? 'active' : ''}" data-usage-mode="text" aria-selected="${mode === 'text'}">
              <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.1" aria-hidden="true"><line x1="8" y1="6" x2="21" y2="6"/><line x1="8" y1="12" x2="21" y2="12"/><line x1="8" y1="18" x2="21" y2="18"/><line x1="3" y1="6" x2="3.01" y2="6"/><line x1="3" y1="12" x2="3.01" y2="12"/><line x1="3" y1="18" x2="3.01" y2="18"/></svg>
              <span>${esc(ui.usageTabText)}</span>
            </button>
            <button type="button" role="tab" class="usage-subtab ${mode === 'sim' ? 'active' : ''}" data-usage-mode="sim" aria-selected="${mode === 'sim'}">
              <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.1" aria-hidden="true"><path d="M12 2L2 7l10 5 10-5-10-5z"/><path d="M2 17l10 5 10-5"/><path d="M2 12l10 5 10-5"/></svg>
              <span>${esc(ui.usageTabSim)}</span>
            </button>
          </div>
        </div>`;

      if (mode === 'text') {
        return `
          <div class="tab-panel">
            ${subTabBar}
            <div class="steps-panel">
              ${loc.steps.map((s, i) => `
                <div class="step-row">
                  <div class="step-badge">${i + 1}</div>
                  <div><h3>${esc(s.t)}</h3><p>${esc(s.d)}</p></div>
                </div>`).join('')}
            </div>
          </div>`;
      }
      if (!miniUnityCache) {
        return `<div class="tab-panel">${subTabBar}<div class="empty-msg"><progress class="loader-ring" aria-label="Loading"></progress></div></div>`;
      }
      return `<div class="tab-panel">${subTabBar}${renderMiniUnity(tool)}</div>`;
    }

    if (state.tab === 'notes') {
      return `
        <div class="tab-panel notes">
          ${loc.notes.map(n => `
            <div class="note-box ${n.kind === 'tip' ? 'tip' : ''}">
              <div class="note-ico" aria-hidden="true">
                ${n.kind === 'tip'
                  ? '<svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round"><circle cx="12" cy="12" r="10"/><line x1="12" y1="16" x2="12" y2="12"/><line x1="12" y1="8" x2="12.01" y2="8"/></svg>'
                  : '<svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><path d="M10.3 3.9L1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/></svg>'
                }
              </div>
              <div>
                <strong>${esc(n.t)}</strong>
                <p>${esc(n.d)}</p>
              </div>
            </div>`).join('')}
        </div>`;
    }

    return `
      <section class="tab-panel faqs" aria-label="${esc(ui.tabs.faq)}">
        ${loc.faqs.map((f, i) => {
          const key = `${tool.id}-${i}`;
          const isOpen = state.openFaq[key] !== undefined ? state.openFaq[key] : i === 0;
          return `
            <details class="faq-card" data-fq="${key}"${isOpen ? ' open' : ''}>
              <summary class="faq-btn">
                <span class="faq-q-badge" aria-hidden="true">Q</span>
                <span>${esc(f.q)}</span>
                <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" aria-hidden="true"><polyline points="6 9 12 15 18 9"/></svg>
              </summary>
              <div class="faq-ans">${f.a}</div>
            </details>`;
        }).join('')}
      </section>`;
  }

  function bindTabInnerEvents(tool) {
    if (!subpageRoot) return;
    subpageRoot.querySelectorAll('[data-smode]').forEach(btn => {
      btn.addEventListener('click', () => {
        state.shaderMode = btn.getAttribute('data-smode');
        const bodyEl = document.getElementById('tabBody');
        if (bodyEl) { bodyEl.innerHTML = renderTabBody(tool); bindTabInnerEvents(tool); }
      });
    });

    if (state.tab === 'usage') {
      const rerenderUsage = () => {
        const bodyEl = document.getElementById('tabBody');
        if (bodyEl) { bodyEl.innerHTML = renderTabBody(tool); bindTabInnerEvents(tool); }
      };

      const syncMiniUnity = () => rerenderUsage();

      bindTablistKeyboard(subpageRoot.querySelector('.usage-subtabs'));
      subpageRoot.querySelectorAll('[data-usage-mode]').forEach(btn => {
        btn.addEventListener('click', async () => {
          const nextMode = btn.getAttribute('data-usage-mode');
          state.usageMode = nextMode;
          if (nextMode === 'sim' && !miniUnityCache) {
            rerenderUsage();
            try {
              await loadMiniUnityData();
              if (state.route === tool.id && state.tab === 'usage' && state.usageMode === 'sim') {
                rerenderUsage();
              }
            } catch (err) {
              console.error('Failed to load Mini Unity data:', err);
              state.usageMode = 'text';
              if (state.route === tool.id && state.tab === 'usage') rerenderUsage();
            }
            return;
          }
          rerenderUsage();
        });
      });

      if (state.usageMode === 'sim' && !miniUnityCache) {
        loadMiniUnityData().then(() => {
          if (state.route === tool.id && state.tab === 'usage' && state.usageMode === 'sim') {
            rerenderUsage();
          }
        }).catch(() => {
          state.usageMode = 'text';
          if (state.route === tool.id && state.tab === 'usage') rerenderUsage();
        });
      }

      const muRoot = document.getElementById('miniUnity');
      if (muRoot) {
        const macBtn = document.getElementById('muMacaronToggle');
        const macDd = document.getElementById('muMacaronDd');
        if (macBtn && macDd) {
          macBtn.addEventListener('click', (e) => {
            e.stopPropagation();
            macBtn.classList.toggle('open', macDd.classList.toggle('open'));
          });
        }
        muRoot.querySelectorAll('[data-mu-jumpstep]').forEach(b => b.addEventListener('click', () => {
          state.activeStep = Number(b.getAttribute('data-mu-jumpstep'));
          state.simDone = false;
          if (state.activeStep < 3) state.batchPopup = null;
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-mu-replay]').forEach(b => b.addEventListener('click', () => {
          state.activeStep = 0; state.simDone = false; state.batchPopup = null; syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-mu-jump]').forEach(b => b.addEventListener('click', (e) => {
          e.stopPropagation();
          const dest = b.getAttribute('data-mu-jump');
          if (dest) navigate(dest);
        }));
        muRoot.querySelectorAll('[data-mu-step]').forEach(b => b.addEventListener('click', (e) => {
          e.stopPropagation();
          const next = Number(b.getAttribute('data-mu-step'));
          if (next > state.activeStep) { state.activeStep = next; state.simDone = false; syncMiniUnity(); }
        }));
        muRoot.querySelectorAll('[data-mu-openbatch]').forEach(b => b.addEventListener('click', (e) => {
          e.stopPropagation();
          state.batchPopup = b.getAttribute('data-mu-openbatch');
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-mu-closebatch]').forEach(b => b.addEventListener('click', (e) => {
          e.stopPropagation();
          state.batchPopup = null;
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-mu-finish]').forEach(b => b.addEventListener('click', (e) => {
          e.stopPropagation();
          if (b.hasAttribute('data-bs-apply')) state.uc.bsApplied = true;
          state.simDone = true;
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-mu-drop], [data-mu-drag]').forEach(el => el.addEventListener('click', () => {
          // Elements carrying [data-mu-step] already advance cleanly (prevents Face Fix skipping Macaron menu step!)
          if (el.hasAttribute('data-mu-step')) return;
          if (state.activeStep === 1 && !isSelectFirstTool(tool.id)) { state.activeStep = 2; syncMiniUnity(); }
        }));
        muRoot.querySelectorAll('[data-uc-color]').forEach(sw => sw.addEventListener('click', () => {
          state.uc.outfitColor = sw.getAttribute('data-uc-color');
          state.activeStep = 3;
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-uc-blush]').forEach(b => b.addEventListener('click', () => {
          state.uc.blush = !state.uc.blush;
          state.activeStep = 3;
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-uc-uvisland], [data-uc-uvsleeve], [data-uc-uvbrow], [data-uc-hairuv]').forEach(el => el.addEventListener('click', (e) => {
          e.stopPropagation();
          const k = el.getAttribute('data-uc-uvisland') || el.getAttribute('data-uc-hairuv');
          if (k) state.uc[k] = !state.uc[k];
          if (el.hasAttribute('data-uc-uvsleeve')) state.uc.uvMeshSleeve = !state.uc.uvMeshSleeve;
          if (el.hasAttribute('data-uc-uvbrow')) state.uc.uvBrowPainted = !state.uc.uvBrowPainted;
          if (state.activeStep < 3) state.activeStep = 3;
          syncMiniUnity();
        }));
        const markBsDirty = () => {
          state.uc.bsApplied = false;
          state.simDone = false;
          if (state.activeStep < 3) state.activeStep = 3;
        };
        const bsPresets = {
          balanced: { bsHeight: 100, bsHead: 100, bsBust: 100, bsWaist: 100, bsLeg: 100, bsNeck: 100, bsShoulder: 100, bsThigh: 100 },
          petite:   { bsHeight: 88,  bsHead: 118, bsBust: 86,  bsWaist: 96,  bsLeg: 88,  bsNeck: 94,  bsShoulder: 92,  bsThigh: 96 },
          model:    { bsHeight: 108, bsHead: 80,  bsBust: 108, bsWaist: 88,  bsLeg: 120, bsNeck: 112, bsShoulder: 106, bsThigh: 98 },
          reset:    { bsHeight: 100, bsHead: 100, bsBust: 100, bsWaist: 100, bsLeg: 100, bsNeck: 100, bsShoulder: 100, bsThigh: 100 }
        };
        bindTablistKeyboard(muRoot.querySelector('.bs-tabs'));
        muRoot.querySelectorAll('[data-bs-tab]').forEach(b => b.addEventListener('click', () => {
          state.uc.bsTab = b.getAttribute('data-bs-tab');
          syncMiniUnity();
        }));
        const bsSvgSlot = document.getElementById('bsSilhouetteSlot');
        if (bsSvgSlot) {
          bsSvgSlot.addEventListener('click', (e) => {
            const g = e.target && e.target.closest ? e.target.closest('[data-bs-region]') : null;
            if (!g) return;
            e.stopPropagation();
            if (state.activeStep < 2) return;
            state.uc.bsRegion = g.getAttribute('data-bs-region');
            syncMiniUnity();
          });
        }
        muRoot.querySelectorAll('[data-bs-pose]').forEach(b => b.addEventListener('click', () => {
          state.uc.bsPose = b.getAttribute('data-bs-pose');
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-bs-cloth]').forEach(b => b.addEventListener('click', () => {
          state.uc.bsCloth = state.uc.bsCloth === false;
          markBsDirty();
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-bs-preset]').forEach(b => b.addEventListener('click', () => {
          const p = b.getAttribute('data-bs-preset');
          const vals = bsPresets[p];
          if (vals) Object.assign(state.uc, vals);
          state.uc.bsPreset = p === 'reset' ? 'balanced' : p;
          markBsDirty();
          syncMiniUnity();
        }));
        muRoot.querySelectorAll('[data-uc-range]').forEach(inp => inp.addEventListener('input', () => {
          const k = inp.getAttribute('data-uc-range');
          const v = Number(inp.value);
          state.uc[k] = k === 'sheerAlpha' ? v / 100 : v;
          const nb = inp.parentElement && inp.parentElement.querySelector('.u-numbox');
          if (nb) {
            if (k === 'wsStrength') nb.textContent = (v / 100).toFixed(2);
            else if (k === 'wsSoftness') nb.textContent = (v / 10).toFixed(1);
            else nb.textContent = v + (inp.getAttribute('data-unit') || '');
          }
          if (inp.hasAttribute('data-bs-slider')) {
            state.uc.bsApplied = false;
            state.simDone = false;
            state.uc.bsPreset = '';
            const svgSlot = document.getElementById('bsSilhouetteSlot');
            if (svgSlot) svgSlot.innerHTML = renderBodyStudioSvg(state.uc);
            const metricsSlot = document.getElementById('bsMetricsSlot');
            if (metricsSlot) metricsSlot.innerHTML = renderBodyStudioMetrics(state.uc);
            const badge = document.getElementById('bsDraftBadge');
            if (badge) {
              badge.textContent = tMU().bsDraftDirty;
              badge.classList.remove('is-clean');
              badge.classList.add('is-dirty');
            }
          }
        }));
        muRoot.querySelectorAll('[data-mu-lang]').forEach(sel => sel.addEventListener('change', () => {
          setLang(sel.value);
        }));
      }
    }

    subpageRoot.querySelectorAll('details.faq-card').forEach((card) => {
      const key = card.getAttribute('data-fq');
      card.addEventListener('toggle', () => {
        if (key) state.openFaq[key] = card.open;
      });
    });
  }

  function renderDetailMainOnly(toolId, animate = true) {
    const mainEl = document.getElementById('detailMain');
    if (!mainEl) return;
    const idx = TOOLS.findIndex(t => t.id === toolId);
    const tool = TOOLS[idx];
    if (!tool) return;

    const ui = tUI();
    const lab = tLab();
    const loc = tTool(tool);
    const prev = idx > 0 ? TOOLS[idx - 1] : null;
    const next = idx < TOOLS.length - 1 ? TOOLS[idx + 1] : null;
    const labChapter = LAB_LINKED_TOOLS[tool.id];

    const tabDefs = [
      { k: 'features', label: ui.tabs.features, count: loc.features.length },
      { k: 'usage', label: ui.tabs.usage, count: loc.steps.length },
      { k: 'notes', label: ui.tabs.notes, count: loc.notes.length },
      { k: 'faq', label: ui.tabs.faq, count: loc.faqs.length }
    ];

    mainEl.innerHTML = `
      <div class="${animate ? 'detail-pane-enter' : ''}">
        <div class="detail-header">
          <div class="detail-title-row">
            <div class="detail-ico">${ICONS[tool.icon] || ICONS.spark}</div>
            <div style="flex:1;min-width:0">
              <h1>${esc(loc.name)}</h1>
            </div>
            ${labChapter ? `<button type="button" class="btn-primary" data-jump-lab="${labChapter}">${esc(lab.tryInLab)}</button>` : ''}
          </div>
          <p class="detail-one-liner">${esc(loc.hook)}</p>
          <div class="detail-meta-row">
            <span class="menu-path-pill">${esc(tool.menu)}</span>
            <span class="tag-pill">${esc(loc.tag)}</span>
          </div>
        </div>

        <div class="section-tabs" id="detailSecTabs" role="tablist" aria-label="${esc(loc.name)}">
          <div class="sec-glider" id="detailSecGlider" aria-hidden="true"></div>
          ${tabDefs.map(td => `
            <button type="button" class="sec-tab ${state.tab === td.k ? 'active' : ''}" id="secTab-${td.k}" data-tab="${td.k}" role="tab" aria-selected="${state.tab === td.k}">
              ${TAB_ICONS[td.k]}
              <span>${esc(td.label)}</span>
              <span class="tab-count">${td.count}</span>
            </button>
          `).join('')}
        </div>

        <div id="tabBody" role="tabpanel" aria-labelledby="secTab-${state.tab}">${renderTabBody(tool)}</div>

        <nav class="pager" aria-label="Tool pagination">
          ${prev
            ? `<button type="button" class="pager-card" data-doc-nav="${prev.id}"><small>${esc(ui.prevLabel)}</small><span>${esc(tTool(prev).name)}</span></button>`
            : `<button type="button" class="pager-card" data-doc-nav="home"><small>${esc(ui.backLabel)}</small><span>${esc(ui.homeName)}</span></button>`}
          ${next
            ? `<button type="button" class="pager-card right" data-doc-nav="${next.id}"><small>${esc(ui.nextLabel)}</small><span>${esc(tTool(next).name)}</span></button>`
            : `<button type="button" class="pager-card right" data-doc-nav="home"><small>${esc(ui.topLabel)}</small><span>${esc(ui.homeName)}</span></button>`}
        </nav>
      </div>`;

    function syncSecGlider(instant) {
      const wrap = document.getElementById('detailSecTabs');
      const glider = document.getElementById('detailSecGlider');
      if (!wrap || !glider) return;
      const tabs = Array.from(wrap.querySelectorAll('.sec-tab'));
      const activeIdx = tabs.findIndex(b => b.classList.contains('active'));
      if (activeIdx < 0 || window.innerWidth <= 640) { glider.style.opacity = '0'; return; }
      if (instant) glider.style.transition = 'none';
      glider.style.opacity = '1';
      glider.style.width = '';
      glider.style.transform = '';
      glider.style.setProperty('--tab-idx', String(activeIdx));
      if (instant) { void glider.offsetWidth; glider.style.transition = ''; }
    }
    requestAnimationFrame(() => syncSecGlider(true));
    bindTablistKeyboard(document.getElementById('detailSecTabs'));

    mainEl.querySelectorAll('.sec-tab').forEach(btn => {
      btn.addEventListener('click', () => {
        const nextTab = btn.getAttribute('data-tab');
        if (nextTab === state.tab) return;
        state.tab = nextTab;
        mainEl.querySelectorAll('.sec-tab').forEach(b => {
          const active = b === btn;
          b.classList.toggle('active', active);
          b.setAttribute('aria-selected', String(active));
        });
        syncSecGlider(false);
        const tabBodyEl = document.getElementById('tabBody');
        if (tabBodyEl) {
          tabBodyEl.setAttribute('aria-labelledby', `secTab-${nextTab}`);
          tabBodyEl.innerHTML = renderTabBody(tool);
          bindTabInnerEvents(tool);
          bindSubpageMotion(tabBodyEl, false);
        }
      });
    });

    mainEl.querySelectorAll('[data-jump-lab]').forEach(btn => {
      btn.addEventListener('click', () => {
        const ch = btn.getAttribute('data-jump-lab');
        if (onOpenLab) onOpenLab(ch);
      });
    });

    bindTabInnerEvents(tool);
    bindSubpageMotion(mainEl, false);
  }

  function mountDetailShell(toolId) {
    if (!subpageRoot) return;
    const ui = tUI();
    const groupKeys = ['shader', 'tool'];

    subpageRoot.innerHTML = `
      <div class="detail-shell">
        <aside class="sidebar" id="detailSidebar" aria-label="Tool Navigation">
          <div class="sidebar-top-row">
            <button type="button" class="back-home-btn" data-doc-nav="home">
              <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.3" stroke-linecap="round" aria-hidden="true"><path d="M19 12H5M12 19l-7-7 7-7"/></svg>
              <span id="backHomeLabel">${esc(ui.backHome)}</span>
            </button>
            <button type="button" class="sidebar-close-btn" id="sidebarCloseBtn" aria-label="Close">✕</button>
          </div>
          <div class="sidebar-nav-wrap" id="sidebarNavWrap">
            <div class="side-active-rail" id="sideActiveRail" aria-hidden="true"></div>
            ${groupKeys.map(gk => {
              const items = TOOLS.filter(t => t.cat === gk);
              return `
                <div class="side-group-title" data-sg="${gk}">${esc(ui.cats[gk])}</div>
                ${items.map(item => `
                  <button type="button" class="side-link ${item.id === toolId ? 'active' : ''}" data-doc-nav="${item.id}" data-side-id="${item.id}"${item.id === toolId ? ' aria-current="page"' : ''}>
                    <img class="side-ico" src="${ICON_SRCS[item.icon] || ICON_SRCS.spark}" alt="" width="18" height="18" decoding="async" />
                    <span class="side-name">${esc(tTool(item).name)}</span>
                  </button>
                `).join('')}
              `;
            }).join('')}
          </div>
        </aside>
        <main class="detail-main" id="detailMain"></main>
      </div>`;

    const closeBtn = document.getElementById('sidebarCloseBtn');
    if (closeBtn) closeBtn.addEventListener('click', () => toggleDrawer(false));

    state.detailShellMounted = true;
    requestAnimationFrame(() => {
      const wrap = document.getElementById('sidebarNavWrap');
      const rail = document.getElementById('sideActiveRail');
      const active = wrap && wrap.querySelector('.side-link.active');
      if (active && rail) {
        rail.style.opacity = '1';
        rail.style.height = (active.offsetHeight - 10) + 'px';
        rail.style.transform = 'translateY(' + (active.offsetTop + 5) + 'px)';
      }
    });
    renderDetailMainOnly(toolId, true);
  }

  function buildChangelogCardsHtml(entries) {
    const ui = tUI();
    const q = (state.clQuery || '').trim().toLowerCase();
    const tag = state.clTag || 'all';

    const filtered = [];
    for (const entry of entries) {
      const rawItems = (lang() === 'zh' && entry.zh) ? entry.zh : entry.ja;
      let items = tag === 'all' ? rawItems : rawItems.filter(it => it.k === tag);
      if (q) {
        const verMatch = (entry.ver + ' ' + entry.date).toLowerCase().includes(q);
        if (!verMatch) {
          items = items.filter(it => it.t.toLowerCase().includes(q));
          if (!items.length) continue;
        }
      }
      filtered.push({ entry, items });
    }

    const html = filtered.map(({ entry, items }) => {
      const note = (lang() === 'zh' && entry.note_zh) ? entry.note_zh : (entry.note_ja || '');
      const isEmpty = items.length === 0;
      return `
        <article class="cl-card ${entry.major && !isEmpty ? 'is-major' : ''} ${isEmpty ? 'is-empty' : ''}">
          <div class="cl-card-head">
            <span class="cl-ver">${esc(entry.ver)}</span>
            <span class="cl-date">${esc(entry.date)}</span>
          </div>
          ${isEmpty ? `<p class="cl-none">${esc(ui.clNone || '')}</p>` : `<ul class="cl-list">${items.map(it => `<li>${esc(it.t)}</li>`).join('')}</ul>`}
          ${note && tag === 'all' ? `<div class="cl-note">${esc(note)}</div>` : ''}
        </article>`;
    }).join('') || `<div class="empty-msg">${esc(ui.empty)}</div>`;

    return { html, count: filtered.length };
  }

  async function renderChangelog(gen = routeRenderGen) {
    if (!subpageRoot) return;
    const entries = await loadChangelogData();
    if (gen !== routeRenderGen || state.route !== 'changelog') return;

    const ui = tUI();
    const tag = state.clTag || 'all';
    const { html: cards } = buildChangelogCardsHtml(entries);

    subpageRoot.innerHTML = `
      <main class="cl-page">
        <div class="cl-head">
          <div>
            <h1>${esc(ui.clTitle)}</h1>
            <p>${esc(ui.clSub)}</p>
          </div>
          <button type="button" class="top-link" data-doc-nav="home">${esc(ui.clBack)}</button>
        </div>
        <div class="cl-controls">
          <search class="cl-search-wrap">
            <input type="search" class="cl-search" id="clSearchInput" value="${esc(state.clQuery || '')}" placeholder="${esc(ui.clSearch)}" aria-label="${esc(ui.clSearch)}" />
          </search>
          <div class="cl-pills" role="group" aria-label="${esc(ui.clTitle)}">
            ${['all', 'new', 'perf', 'fix'].map(k => {
              const lbl = k === 'all' ? ui.clAll : (k === 'new' ? ui.clNew : (k === 'perf' ? ui.clPerf : ui.clFix));
              const active = tag === k;
              return `<button type="button" class="cl-pill ${active ? 'active' : ''}" aria-pressed="${active}" data-cl-tag="${k}">${esc(lbl)}</button>`;
            }).join('')}
          </div>
        </div>
        <div class="cl-timeline" id="clTimeline">${cards}</div>
      </main>`;

    const updateChangelogList = (shouldAnnounce = false) => {
      const timeline = document.getElementById('clTimeline');
      if (!timeline) return;
      const res = buildChangelogCardsHtml(entries);
      timeline.innerHTML = res.html;
      bindSubpageMotion(timeline, false);
      timeline.querySelectorAll('.sub-reveal').forEach(el => el.classList.add('is-revealed'));
      if (shouldAnnounce) announce(`${ui.clTitle}: ${res.count}`, 220);
    };

    const inp = document.getElementById('clSearchInput');
    if (inp) {
      inp.addEventListener('input', () => {
        state.clQuery = inp.value;
        updateChangelogList(true);
      });
    }
    subpageRoot.querySelectorAll('[data-cl-tag]').forEach(btn => {
      btn.addEventListener('click', () => {
        state.clTag = btn.getAttribute('data-cl-tag');
        subpageRoot.querySelectorAll('[data-cl-tag]').forEach((b) => {
          const active = b === btn;
          b.classList.toggle('active', active);
          b.setAttribute('aria-pressed', String(active));
        });
        updateChangelogList(true);
      });
    });
    bindSubpageMotion(subpageRoot, true);
  }

  function buildLicensesCardsHtml(entries) {
    const ui = tUI();
    const q = (state.licQuery || '').trim().toLowerCase();
    const mod = state.licMod || 'all';
    const expandAll = !!state.licExpandAll;

    const filtered = entries.filter(entry => {
      if (mod !== 'all' && !entry.modules.includes(mod)) return false;
      if (!q) return true;
      const descText = entry.desc[lang()] || entry.desc.ja;
      const hay = [entry.name, entry.license, entry.copyright, entry.modules.join(' '), descText, entry.fullText].join(' ').toLowerCase();
      return hay.includes(q);
    });

    const html = filtered.map(entry => {
      const desc = entry.desc[lang()] || entry.desc.ja;
      const badgeCls = entry.badgeType === 'cc0' ? 'is-cc0' : (entry.badgeType === 'isc' ? 'is-isc' : (entry.badgeType === 'ref' ? 'is-ref' : ''));
      const uclLogo = entry.id === 'unity-chan-ucl'
        ? `<img src="assets/unitychan/ucl_logo_light.svg" alt="Unity-Chan License" width="147" height="127" loading="lazy" decoding="async" style="height:44px;width:auto;margin-bottom:10px;display:block" />`
        : '';
      const itemsHtml = entry.items && entry.items.length
        ? `<ul class="lic-items">${entry.items.map(it => {
            const link = it.url ? ` — <a href="${esc(it.url)}" target="_blank" rel="noopener noreferrer">${esc(it.url)}</a>` : '';
            return `<li><strong>${esc(it.label)}</strong>: ${esc(it.text)}${link}</li>`;
          }).join('')}</ul>`
        : '';
      return `
        <article class="lic-card">
          ${uclLogo}
          <div class="lic-card-head">
            <div class="lic-title-wrap">
              <h2 class="lic-title">${esc(entry.name)}</h2>
              <span class="lic-badge ${badgeCls}">${esc(entry.license)}</span>
            </div>
            <div class="lic-title-wrap">
              ${entry.modules.map(m => `<span class="lic-mod-tag">${esc(m)}</span>`).join('')}
            </div>
          </div>
          <div class="lic-meta">
            <span>${esc(entry.copyright)}</span>
            ${entry.url ? `<a class="lic-link" href="${esc(entry.url)}" target="_blank" rel="noopener noreferrer">${esc(entry.url)}</a>` : ''}
          </div>
          <p class="lic-desc">${esc(desc)}</p>
          ${itemsHtml}
          <div class="lic-source-path">${esc(ui.licSourceLabel)}${entry.sourceFiles.map(f => esc(f)).join(' / ')}</div>
          <details class="lic-details"${expandAll ? ' open' : ''}>
            <summary>${esc(ui.licShowText)}</summary>
            <pre class="lic-pre" tabindex="0" role="region" aria-label="${esc(entry.name)} ${esc(entry.license)}">${esc(entry.fullText)}</pre>
          </details>
        </article>`;
    }).join('') || `<div class="empty-msg">${esc(ui.licEmpty)}</div>`;

    return { html, count: filtered.length };
  }

  async function renderLicenses(gen = routeRenderGen) {
    if (!subpageRoot) return;
    const entries = await loadLicensesData();
    if (gen !== routeRenderGen || state.route !== 'licenses') return;

    const ui = tUI();
    const mod = state.licMod || 'all';
    const expandAll = !!state.licExpandAll;
    const modKeys = ['all', 'WebGL2 Lab', 'lilMCR', 'lilMCR_PCSS', 'lilMCR_ParamCompressor', 'lilMCR_ColorChanger', 'lilMCR_PhotoCraft', 'lilMCR_Indent'];
    const modLabel = (k) => k === 'all' ? ui.licAll : (k === 'lilMCR' || k === 'WebGL2 Lab' ? k : k.replace(/^lilMCR_/, ''));
    const { html: cards } = buildLicensesCardsHtml(entries);

    subpageRoot.innerHTML = `
      <main class="cl-page">
        <div class="cl-head">
          <div>
            <h1>${esc(ui.licTitle.replace(/^■\s*/, ''))}</h1>
            <p>${esc(ui.licSub)}</p>
          </div>
          <button type="button" class="top-link" data-doc-nav="home">${esc(ui.clBack)}</button>
        </div>
        <div class="cl-controls">
          <search class="cl-search-wrap">
            <input type="search" class="cl-search" id="licSearchInput" value="${esc(state.licQuery || '')}" placeholder="${esc(ui.licSearch)}" aria-label="${esc(ui.licSearch)}" />
          </search>
          <button type="button" class="lic-expand-btn" id="licExpandAllBtn" aria-expanded="${expandAll}">${esc(expandAll ? ui.licCollapseAll : ui.licExpandAll)}</button>
        </div>
        <div class="lic-toolbar">
          <div class="cl-pills" role="group" aria-label="${esc(ui.licTitle.replace(/^■\s*/, ''))}">
            ${modKeys.map(k => {
              const active = mod === k;
              return `<button type="button" class="cl-pill ${active ? 'active' : ''}" aria-pressed="${active}" data-lic-mod="${k}">${esc(modLabel(k))}</button>`;
            }).join('')}
          </div>
        </div>
        <div class="lic-list" id="licList">${cards}</div>
      </main>`;

    const licListEl = document.getElementById('licList');
    const expBtn = document.getElementById('licExpandAllBtn');

    const syncExpandBtnFromDom = () => {
      if (!licListEl || !expBtn) return;
      const items = Array.from(licListEl.querySelectorAll('details.lic-details'));
      const allOpen = items.length > 0 && items.every((d) => d.open);
      state.licExpandAll = allOpen;
      expBtn.setAttribute('aria-expanded', String(allOpen));
      expBtn.textContent = allOpen ? ui.licCollapseAll : ui.licExpandAll;
    };

    const updateLicensesList = (shouldAnnounce = false) => {
      if (!licListEl) return;
      const res = buildLicensesCardsHtml(entries);
      licListEl.innerHTML = res.html;
      bindSubpageMotion(licListEl, false);
      licListEl.querySelectorAll('.sub-reveal').forEach(el => el.classList.add('is-revealed'));
      syncExpandBtnFromDom();
      if (shouldAnnounce) announce(`${ui.licTitle.replace(/^■\s*/, '')}: ${res.count}`, 220);
    };

    if (licListEl) {
      licListEl.addEventListener('toggle', (ev) => {
        if (ev.target && ev.target.matches && ev.target.matches('details.lic-details')) {
          syncExpandBtnFromDom();
        }
      }, { capture: true });
    }

    const inp = document.getElementById('licSearchInput');
    if (inp) {
      inp.addEventListener('input', () => {
        state.licQuery = inp.value;
        updateLicensesList(true);
      });
    }
    subpageRoot.querySelectorAll('[data-lic-mod]').forEach(btn => {
      btn.addEventListener('click', () => {
        state.licMod = btn.getAttribute('data-lic-mod');
        subpageRoot.querySelectorAll('[data-lic-mod]').forEach((b) => {
          const active = b === btn;
          b.classList.toggle('active', active);
          b.setAttribute('aria-pressed', String(active));
        });
        updateLicensesList(true);
      });
    });
    if (expBtn) {
      expBtn.addEventListener('click', () => {
        const nextOpen = expBtn.getAttribute('aria-expanded') !== 'true';
        state.licExpandAll = nextOpen;
        if (licListEl) {
          licListEl.querySelectorAll('details.lic-details').forEach((d) => { d.open = nextOpen; });
        }
        syncExpandBtnFromDom();
      });
    }
    bindSubpageMotion(subpageRoot, true);
  }

  function syncSidebarRail(instant) {
    const wrap = document.getElementById('sidebarNavWrap');
    const rail = document.getElementById('sideActiveRail');
    if (!wrap || !rail) return;
    const active = wrap.querySelector('.side-link.active');
    if (!active) { rail.style.opacity = '0'; return; }
    if (instant) rail.style.transition = 'none';
    rail.style.opacity = '1';
    rail.style.height = (active.offsetHeight - 10) + 'px';
    rail.style.transform = 'translateY(' + (active.offsetTop + 5) + 'px)';
    if (instant) { void rail.offsetWidth; rail.style.transition = ''; }
  }

  function syncSidebarActive(toolId) {
    document.querySelectorAll('#detailSidebar .side-link').forEach(btn => {
      const isCur = btn.getAttribute('data-side-id') === toolId;
      btn.classList.toggle('active', isCur);
      if (isCur) btn.setAttribute('aria-current', 'page');
      else btn.removeAttribute('aria-current');
    });
    syncSidebarRail(false);
  }

  function navigate(route, pushHash = true, { useTransition = true } = {}) {
    const valid = route === 'home' || route === 'changelog' || route === 'licenses' || TOOLS.some(t => t.id === route);
    const nextRoute = valid ? route : 'home';
    const prevRoute = state.route;
    const gen = ++routeRenderGen;
    state.route = nextRoute;
    state.tab = 'features';
    state.activeStep = 0;
    state.batchPopup = null;

    if (pushHash) {
      const h = nextRoute === 'home' ? '' : (nextRoute === 'changelog' ? '#changelog' : (nextRoute === 'licenses' ? '#licenses' : '#tool/' + nextRoute));
      if (h) window.location.hash = h;
      else if (window.location.hash) history.replaceState(null, '', window.location.pathname + window.location.search);
    }

    toggleDrawer(false, { restoreFocus: false });
    const isSubpage = nextRoute !== 'home';
    const applyRouteUpdate = async () => {
      document.body.classList.toggle('is-subpage-view', isSubpage);
      const mobBtn = document.getElementById('mobileMenuBtn');
      if (mobBtn) mobBtn.classList.toggle('show-on-detail', nextRoute !== 'home' && nextRoute !== 'changelog' && nextRoute !== 'licenses');
      const clNav = document.getElementById('changelogNavBtn');
      if (clNav) clNav.classList.toggle('is-active', nextRoute === 'changelog');
      const licNav = document.getElementById('licensesNavBtn');
      if (licNav) licNav.classList.toggle('is-active', nextRoute === 'licenses');
      if (onRouteChange) onRouteChange(nextRoute);
      syncTitle();

      if (nextRoute === 'home') {
        state.detailShellMounted = false;
        if (subpageRoot) subpageRoot.replaceChildren();
        renderHomeDirectory();
        return;
      }

      window.scrollTo({ top: 0, behavior: 'instant' });
      unmountHeroTerrain();
      if (nextRoute === 'changelog') {
        state.detailShellMounted = false;
        try {
          await renderChangelog(gen);
        } catch (err) {
          console.error('Failed to load changelog:', err);
          if (gen === routeRenderGen && subpageRoot) subpageRoot.innerHTML = `<main class="cl-page"><div class="empty-msg">${esc(tUI().empty)}</div></main>`;
        }
      } else if (nextRoute === 'licenses') {
        state.detailShellMounted = false;
        try {
          await renderLicenses(gen);
        } catch (err) {
          console.error('Failed to load licenses:', err);
          if (gen === routeRenderGen && subpageRoot) subpageRoot.innerHTML = `<main class="cl-page"><div class="empty-msg">${esc(tUI().licEmpty)}</div></main>`;
        }
      } else if (state.detailShellMounted && document.getElementById('detailSidebar') && document.getElementById('detailMain')) {
        if (prevRoute !== nextRoute) {
          syncSidebarActive(nextRoute);
          toggleDrawer(false, { restoreFocus: false });
          renderDetailMainOnly(nextRoute, true);
        }
      } else {
        mountDetailShell(nextRoute);
      }
    };

    const routeChanged = prevRoute !== nextRoute;
    const shouldTransition = useTransition && routeChanged && Boolean(document.startViewTransition) && !prefersReducedMotion();

    if (shouldTransition) {
      const vt = document.startViewTransition(() => applyRouteUpdate());
      vt.ready.catch(() => {});
      vt.finished.catch(() => {}).finally(() => {
        if (pushHash && gen === routeRenderGen) focusMainContent();
      });
    } else {
      Promise.resolve(applyRouteUpdate()).then(() => {
        if (pushHash && routeChanged && gen === routeRenderGen) focusMainContent();
      });
    }
  }

  function parseHash() {
    const h = (window.location.hash || '').replace(/^#/, '');
    if (h === 'lab' || h.startsWith('lab/')) return null;
    if (h === 'changelog') return 'changelog';
    if (h === 'licenses') return 'licenses';
    if (h.startsWith('tool/')) {
      const id = h.slice(5);
      if (TOOLS.some(t => t.id === id)) return id;
    }
    return 'home';
  }

  function patchHomeLanguageInPlace() {
    const ui = tUI();
    const lab = tLab();
    const railMap = {
      heroTop: lab.navIntro,
      coreShaders: lab.navShaders,
      toolsList: lab.navTools
    };
    directoryMount.querySelectorAll('#vpRail .vp-rail-item[data-scroll-target]').forEach((btn) => {
      const k = btn.getAttribute('data-scroll-target');
      if (railMap[k]) btn.textContent = railMap[k];
    });

    const showTitle = directoryMount.querySelector('#coreShaders .obs-section-title');
    if (showTitle) showTitle.textContent = lab.showcaseHeading;
    directoryMount.querySelectorAll('#coreShaders .obs-showcase-card').forEach((card) => {
      const id = card.getAttribute('data-doc-nav');
      const tool = TOOLS.find(t => t.id === id);
      if (!tool) return;
      const loc = tTool(tool);
      const h3 = card.querySelector('h3');
      const p = card.querySelector('p');
      if (h3) h3.textContent = loc.name;
      if (p) p.textContent = loc.hook;
    });

    const envPairs = [
      [ui.req1Label, ui.req1Val],
      [ui.req2Label, ui.req2Val],
      [ui.req3Label, ui.req3Val]
    ];
    directoryMount.querySelectorAll('.obs-env-cell').forEach((cell, i) => {
      if (!envPairs[i]) return;
      const k = cell.querySelector('.obs-env-k');
      const v = cell.querySelector('.obs-env-v');
      if (k) k.textContent = envPairs[i][0];
      if (v) v.textContent = envPairs[i][1];
    });

    const idxTitle = directoryMount.querySelector('#toolsList .obs-section-title');
    if (idxTitle) idxTitle.textContent = lab.indexHeading;
    directoryMount.querySelectorAll('#homeCatTabs .cat-btn').forEach((btn) => {
      const ck = btn.getAttribute('data-cat');
      const span = btn.querySelector('span');
      if (span && ui.cats[ck]) span.textContent = ui.cats[ck];
    });
    const wrap = document.getElementById('homeCatTabs');
    const glider = document.getElementById('homeCatGlider');
    const active = wrap && wrap.querySelector('.cat-btn.active');
    if (active && glider) {
      glider.style.transition = 'none';
      glider.style.width = active.offsetWidth + 'px';
      glider.style.transform = 'translateX(' + active.offsetLeft + 'px)';
      void glider.offsetWidth;
      glider.style.transition = '';
    }

    const searchEl = document.getElementById('homeSearch');
    if (searchEl) {
      searchEl.placeholder = ui.searchPh;
      searchEl.setAttribute('aria-label', ui.searchPh);
    }

    const grid = document.getElementById('cardsGrid');
    if (grid) {
      grid.innerHTML = renderDirectoryCardsHtml(getFilteredTools());
      bindOpticalSurfaceEffects(grid);
    }

    const footTag = directoryMount.querySelector('.obs-footer-brand span');
    if (footTag) footTag.textContent = lab.footerTag;
    const footLic = directoryMount.querySelector('.obs-footer-links button[data-doc-nav="licenses"]');
    if (footLic) footLic.textContent = ui.licensesBtn;
    const footCl = directoryMount.querySelector('.obs-footer-links button[data-doc-nav="changelog"]');
    if (footCl) footCl.textContent = ui.changelogBtn;
    const gameCta = document.getElementById('vpGameCta');
    if (gameCta) gameCta.textContent = `${lab.enterLabBtn} ↗`;
    const gameReset = document.getElementById('vpGameReset');
    if (gameReset) {
      gameReset.title = lab.gameReset;
      gameReset.setAttribute('aria-label', lab.gameReset);
    }
  }

  function refreshLanguage() {
    const cur = lang();
    if (lastRenderedLang === cur) return;
    lastRenderedLang = cur;

    if (state.route === 'home') {
      if (document.getElementById('heroTerrainCanvas')) {
        patchHomeLanguageInPlace();
      } else {
        renderHomeDirectory();
      }
      return;
    }

    // Update subpage smoothly without destroying WebGL2 hero or flashing reveal animations
    const revealAll = () => {
      if (!subpageRoot) return;
      subpageRoot.querySelectorAll('.sub-reveal').forEach(el => el.classList.add('is-revealed'));
      subpageRoot.querySelectorAll('.sub-enter').forEach(el => { el.classList.remove('sub-enter'); });
    };
    const gen = ++routeRenderGen;
    if (state.route === 'changelog') {
      renderChangelog(gen).then(revealAll);
    } else if (state.route === 'licenses') {
      renderLicenses(gen).then(revealAll);
    } else {
      mountDetailShell(state.route);
      revealAll();
    }
  }

  document.addEventListener('click', (e) => {
    const openLabBtn = e.target.closest('[data-open-lab]');
    if (openLabBtn) {
      if (onOpenLab) onOpenLab(openLabBtn.getAttribute('data-open-lab') || 'core');
      return;
    }
    const target = e.target.closest('[data-doc-nav], [data-nav]');
    if (target) {
      navigate(target.getAttribute('data-doc-nav') || target.getAttribute('data-nav'));
    }
  });

  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape') return;
    const sb = document.getElementById('detailSidebar');
    if (sb && sb.classList.contains('open')) {
      e.preventDefault();
      toggleDrawer(false);
      return;
    }
    if (state.batchPopup && state.tab === 'usage') {
      const tool = TOOLS.find(t => t.id === state.route);
      if (tool) {
        e.preventDefault();
        state.batchPopup = null;
        const bodyEl = document.getElementById('tabBody');
        if (bodyEl) { bodyEl.innerHTML = renderTabBody(tool); bindTabInnerEvents(tool); }
      }
    }
  });

  if (mobileDrawerMq && typeof mobileDrawerMq.addEventListener === 'function') {
    mobileDrawerMq.addEventListener('change', (ev) => {
      if (!ev.matches) toggleDrawer(false, { restoreFocus: false });
    });
  }

  if (backdrop) backdrop.addEventListener('click', () => toggleDrawer(false));
  window.addEventListener('hashchange', () => {
    const next = parseHash();
    if (next === null) return;
    if (next !== state.route) navigate(next, false);
  });

  lastRenderedLang = lang();
  const initRoute = parseHash();
  if (initRoute && initRoute !== 'home') {
    navigate(initRoute, false, { useTransition: false });
  } else {
    renderHomeDirectory();
    syncTitle();
  }

  return {
    navigate,
    refreshLanguage,
    toggleDrawer,
    syncTitle,
    focusMainContent,
    setHeroPaused: (paused) => {
      if (heroGameApi && typeof heroGameApi.setPaused === 'function') {
        heroGameApi.setPaused(paused);
      }
    },
    getRoute: () => state.route,
    UI
  };
}
