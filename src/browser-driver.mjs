// Isolated Playwright browser driver (reuses system Chrome / Edge without touching user profiles).
// Provides ARIA snapshots, indexed interactive element refs (e1, e2...), screenshots, and guarded actions.

import fs from 'node:fs';
import path from 'node:path';
import { chromium } from 'playwright-core';
import { pruneScreenshots } from './storage.mjs';

const CHROME_CANDIDATES = [
  'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
];

const EDGE_CANDIDATES = [
  'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
  'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
];

export function detectBrowserBinary(preference = 'auto') {
  const pref = String(preference || 'auto').toLowerCase();
  const pick = (list) => list.find((p) => fs.existsSync(p)) || null;
  if (pref === 'chrome') return { kind: 'chrome', executablePath: pick(CHROME_CANDIDATES) };
  if (pref === 'edge' || pref === 'msedge') return { kind: 'edge', executablePath: pick(EDGE_CANDIDATES) };
  const chrome = pick(CHROME_CANDIDATES);
  if (chrome) return { kind: 'chrome', executablePath: chrome };
  const edge = pick(EDGE_CANDIDATES);
  if (edge) return { kind: 'edge', executablePath: edge };
  return { kind: 'chromium', executablePath: null };
}

export class BrowserDriverError extends Error {
  constructor(code, message) {
    super(message);
    this.name = 'BrowserDriverError';
    this.code = code;
  }
}

const OVERLAY_COLOR_PRESETS = {
  blue: '#3B82F6',
  pink: '#EC4899',
  purple: '#A855F7',
  mint: '#10B981',
  amber: '#F59E0B',
  cyan: '#06B6D4',
  red: '#EF4444',
};

function resolveOverlayHex(token) {
  const t = String(token || '').trim().toLowerCase();
  if (OVERLAY_COLOR_PRESETS[t]) return OVERLAY_COLOR_PRESETS[t];
  if (/^#[0-9a-f]{6}$/.test(t)) return t.toUpperCase();
  return '#3B82F6';
}

export class PlaywrightDriver {
  constructor(dataDir, overlayConfig = null) {
    this.dataDir = dataDir;
    this.screenshotsDir = path.join(dataDir, 'screenshots');
    this.profilesDir = path.join(dataDir, 'browser-profiles');
    fs.mkdirSync(this.screenshotsDir, { recursive: true });
    fs.mkdirSync(this.profilesDir, { recursive: true });

    this.browser = null;
    this.context = null;
    this.isPersistent = false;
    this.launchInfo = null;
    this.pages = new Map(); // pageId -> Page
    this.pageSeq = 0;
    this.activePageId = null;
    this.consoleErrors = new Map(); // pageId -> string[]
    this.overlayConfig = {
      enabled: true,
      color: '#3B82F6',
      dotSize: 14,
      showRing: true,
      showBadge: true,
      ...(overlayConfig || {}),
    };
  }

  setOverlayConfig(cfg = {}) {
    this.overlayConfig = { ...this.overlayConfig, ...cfg };
  }

  async _showBrowserPointer(page, point, gesture = 'move', label = '') {
    if (!this.overlayConfig || this.overlayConfig.enabled === false) return;
    if (!point || !Number.isFinite(point.x) || !Number.isFinite(point.y)) return;
    const hex = resolveOverlayHex(this.overlayConfig.color);
    const dotSize = Math.max(8, Math.min(28, Number(this.overlayConfig.dotSize) || 14));
    const showRing = this.overlayConfig.showRing !== false;
    const showBadge = this.overlayConfig.showBadge !== false;
    const badgeText = showBadge ? String(label || '').trim().slice(0, 24) : '';
    try {
      await page.evaluate(
        ({ x, y, gesture: g, hex: color, dotSize: size, showRing: ringOn, badgeText: text }) => {
          const HOST_ID = '__agy_cua_browser_overlay__';
          let ctrl = window.__agyCuaOverlayCtrl;
          let host = document.getElementById(HOST_ID);
          if (!host || !ctrl) {
            if (host) host.remove();
            host = document.createElement('div');
            host.id = HOST_ID;
            host.setAttribute('aria-hidden', 'true');
            host.style.cssText =
              'position:fixed;inset:0;pointer-events:none;z-index:2147483647;overflow:hidden;user-select:none;';
            const shadow = host.attachShadow({ mode: 'closed' });
            const style = document.createElement('style');
            style.textContent = `
              .wrap{position:fixed;left:0;top:0;will-change:transform,opacity;transition:transform 220ms cubic-bezier(.4,0,.2,1),opacity 360ms ease;opacity:0;}
              .wrap.on{opacity:1;}
              .halo{position:absolute;border-radius:50%;transform:translate(-50%,-50%);filter:blur(7px);opacity:.28;}
              .ring{position:absolute;border-radius:50%;transform:translate(-50%,-50%);border:1.5px solid var(--c);background:color-mix(in srgb,var(--c) 12%,transparent);animation:agyBreath 1.8s ease-in-out infinite;}
              .dot{position:absolute;border-radius:50%;transform:translate(-50%,-50%);border:1.5px solid color-mix(in srgb,var(--c) 75%,#000);box-shadow:0 0 10px color-mix(in srgb,var(--c) 60%,transparent);transition:transform 110ms ease-out;}
              .dot.press{transform:translate(-50%,-50%) scale(.76);}
              .wave{position:absolute;border-radius:50%;transform:translate(-50%,-50%) scale(.5);border:2px solid var(--c);opacity:.9;animation:agyWave 440ms ease-out forwards;}
              .badge{position:absolute;left:14px;top:10px;padding:2px 8px;border-radius:9px;background:rgba(16,23,39,.88);border:1px solid color-mix(in srgb,var(--c) 70%,#fff);color:#f4f8ff;font:600 11px/1.35 "Segoe UI","Microsoft YaHei UI",sans-serif;white-space:nowrap;max-width:170px;overflow:hidden;text-overflow:ellipsis;box-shadow:0 2px 10px rgba(0,0,0,.35);}
              .badge.left{left:auto;right:14px;}
              @keyframes agyBreath{0%,100%{transform:translate(-50%,-50%) scale(1);}50%{transform:translate(-50%,-50%) scale(1.14);}}
              @keyframes agyWave{to{transform:translate(-50%,-50%) scale(2.6);opacity:0;}}
            `;
            const wrap = document.createElement('div');
            wrap.className = 'wrap';
            const halo = document.createElement('div');
            halo.className = 'halo';
            const ring = document.createElement('div');
            ring.className = 'ring';
            const dot = document.createElement('div');
            dot.className = 'dot';
            const badge = document.createElement('div');
            badge.className = 'badge';
            wrap.append(halo, ring, dot, badge);
            shadow.append(style, wrap);
            (document.documentElement || document.body).appendChild(host);
            ctrl = { host, wrap, halo, ring, dot, badge, hideTimer: null };
            Object.defineProperty(window, '__agyCuaOverlayCtrl', { value: ctrl, configurable: true, writable: true });
          }

          ctrl.wrap.style.setProperty('--c', color);
          ctrl.dot.style.width = `${size}px`;
          ctrl.dot.style.height = `${size}px`;
          ctrl.dot.style.background = `radial-gradient(circle at 35% 30%, #f4faff 0%, color-mix(in srgb, ${color} 72%, #fff) 56%, ${color} 100%)`;
          ctrl.ring.style.width = `${Math.round(size * 2)}px`;
          ctrl.ring.style.height = `${Math.round(size * 2)}px`;
          ctrl.ring.style.display = ringOn ? 'block' : 'none';
          ctrl.halo.style.width = `${Math.round(size * 3.4)}px`;
          ctrl.halo.style.height = `${Math.round(size * 3.4)}px`;
          ctrl.halo.style.background = color;
          ctrl.halo.style.display = ringOn ? 'block' : 'none';

          if (text) {
            ctrl.badge.textContent = text;
            ctrl.badge.style.display = 'block';
            ctrl.badge.classList.toggle('left', x + 190 > window.innerWidth);
          } else {
            ctrl.badge.style.display = 'none';
          }

          ctrl.wrap.style.transform = `translate3d(${Math.round(x)}px, ${Math.round(y)}px, 0)`;
          ctrl.wrap.classList.add('on');

          if (g === 'click') {
            ctrl.dot.classList.add('press');
            setTimeout(() => ctrl.dot.classList.remove('press'), 120);
            const wave = document.createElement('div');
            wave.className = 'wave';
            const ws = Math.max(16, Math.round(size * 1.4));
            wave.style.width = `${ws}px`;
            wave.style.height = `${ws}px`;
            ctrl.wrap.insertBefore(wave, ctrl.dot);
            setTimeout(() => wave.remove(), 480);
          }

          if (ctrl.hideTimer) clearTimeout(ctrl.hideTimer);
          ctrl.hideTimer = setTimeout(() => {
            ctrl.wrap.classList.remove('on');
          }, 8000);
        },
        { x: point.x, y: point.y, gesture, hex, dotSize, showRing, badgeText },
      );
    } catch {
      // Visual feedback is strictly best-effort and must never fail browser actions.
    }
  }

  async _showLocatorPointer(page, loc, gesture, label) {
    if (!loc || !this.overlayConfig || this.overlayConfig.enabled === false) return;
    try {
      const box = await loc.boundingBox({ timeout: 800 });
      if (box && box.width > 0 && box.height > 0) {
        await this._showBrowserPointer(page, { x: box.x + box.width / 2, y: box.y + box.height / 2 }, gesture, label);
      }
    } catch {
      // ignore
    }
  }

  isRunning() {
    return Boolean(this.context);
  }

  _registerPage(page) {
    for (const [id, existing] of this.pages.entries()) {
      if (existing === page) return id;
    }
    const pageId = `tab-${++this.pageSeq}`;
    this.pages.set(pageId, page);
    this.consoleErrors.set(pageId, []);
    this.activePageId = pageId;

    const pushErr = (msg) => {
      const list = this.consoleErrors.get(pageId) || [];
      list.push(msg);
      if (list.length > 25) list.shift();
      this.consoleErrors.set(pageId, list);
    };

    page.on('console', (msg) => {
      if (msg.type() === 'error') pushErr(`[console.error] ${msg.text()}`);
    });
    page.on('pageerror', (err) => {
      pushErr(`[pageerror] ${err?.message || String(err)}`);
    });
    page.on('close', () => {
      this.pages.delete(pageId);
      this.consoleErrors.delete(pageId);
      if (this.activePageId === pageId) {
        const remaining = Array.from(this.pages.keys());
        this.activePageId = remaining.length > 0 ? remaining[remaining.length - 1] : null;
      }
    });
    return pageId;
  }

  _getPage(pageId) {
    if (!this.context) {
      throw new BrowserDriverError(
        'BROWSER_NOT_STARTED',
        'No Playwright browser session is running. Call browser_session(action="launch") first.',
      );
    }
    const targetId = pageId || this.activePageId;
    if (!targetId || !this.pages.has(targetId)) {
      const first = this.pages.keys().next().value;
      if (!first) {
        throw new BrowserDriverError('NO_PAGES', 'No open tabs in Playwright browser session.');
      }
      this.activePageId = first;
      return { pageId: first, page: this.pages.get(first) };
    }
    return { pageId: targetId, page: this.pages.get(targetId) };
  }

  async launch(options = {}, guard = null) {
    if (this.context) {
      const targets = await this.listTargets();
      return {
        alreadyRunning: true,
        ...this.launchInfo,
        activePageId: this.activePageId,
        targets,
      };
    }

    const detected = detectBrowserBinary(options.browser || 'auto');
    if (!detected.executablePath) {
      throw new BrowserDriverError(
        'BROWSER_BINARY_NOT_FOUND',
        'Could not locate installed Chrome or Edge executable on Windows.',
      );
    }

    const headless = options.headless !== undefined ? Boolean(options.headless) : false;
    const width = Number(options.viewportWidth) || 1280;
    const height = Number(options.viewportHeight) || 800;
    const profileName = options.profile ? String(options.profile).replace(/[^a-zA-Z0-9_-]/g, '') : '';

    const launchOpts = {
      executablePath: detected.executablePath,
      headless,
      args: ['--disable-blink-features=AutomationControlled', '--no-first-run', '--no-default-browser-check'],
    };

    if (profileName) {
      const profilePath = path.join(this.profilesDir, profileName);
      fs.mkdirSync(profilePath, { recursive: true });
      this.context = await chromium.launchPersistentContext(profilePath, {
        ...launchOpts,
        viewport: { width, height },
      });
      this.browser = null;
      this.isPersistent = true;
    } else {
      this.browser = await chromium.launch(launchOpts);
      this.context = await this.browser.newContext({ viewport: { width, height } });
      this.isPersistent = false;
    }

    this.context.on('page', (p) => this._registerPage(p));
    let initialPage = this.context.pages()[0];
    if (!initialPage) initialPage = await this.context.newPage();
    const pageId = this._registerPage(initialPage);

    this.launchInfo = {
      browser: detected.kind,
      executablePath: detected.executablePath,
      headless,
      profile: profileName || 'ephemeral',
      viewport: { width, height },
    };

    if (options.url) {
      if (guard) guard.assertUrlAllowed(options.url);
      await initialPage.goto(options.url, { waitUntil: 'domcontentloaded', timeout: 30000 });
    }

    const targets = await this.listTargets();
    return {
      alreadyRunning: false,
      ...this.launchInfo,
      activePageId: pageId,
      targets,
    };
  }

  async listTargets() {
    if (!this.context) return [];
    const out = [];
    for (const [pageId, page] of this.pages.entries()) {
      let title = '';
      try {
        title = await page.title();
      } catch {
        title = '';
      }
      out.push({
        pageId,
        url: page.url(),
        title,
        active: pageId === this.activePageId,
      });
    }
    return out;
  }

  async newTab(url = '', guard = null) {
    if (!this.context) {
      throw new BrowserDriverError('BROWSER_NOT_STARTED', 'Launch browser first.');
    }
    if (url && guard) guard.assertUrlAllowed(url);
    const page = await this.context.newPage();
    const pageId = this._registerPage(page);
    if (url) {
      await page.goto(url, { waitUntil: 'domcontentloaded', timeout: 30000 });
    }
    return { pageId, url: page.url(), title: await page.title().catch(() => '') };
  }

  async switchTab(pageId) {
    const { pageId: id, page } = this._getPage(pageId);
    this.activePageId = id;
    await page.bringToFront();
    return { pageId: id, url: page.url(), title: await page.title().catch(() => '') };
  }

  async closeTab(pageId) {
    const { pageId: id, page } = this._getPage(pageId);
    await page.close();
    return { closed: id, activePageId: this.activePageId };
  }

  async observe(options = {}) {
    const { pageId, page } = this._getPage(options.pageId);
    const maxElements = Math.max(10, Math.min(500, Number(options.maxElements) || 150));
    const includeAria = options.includeAria !== false;
    const includeText = Boolean(options.includeText);
    const takeScreenshot = Boolean(options.screenshot);

    const title = await page.title().catch(() => '');
    const url = page.url();

    // Non-invasive interactive element indexing: tags visible interactive controls with data-agy-ref="eN".
    const elements = await page.evaluate((limit) => {
      const prev = document.querySelectorAll('[data-agy-ref]');
      for (const el of prev) el.removeAttribute('data-agy-ref');

      const selector = [
        'a[href]',
        'button',
        'input',
        'textarea',
        'select',
        '[role="button"]',
        '[role="link"]',
        '[role="textbox"]',
        '[role="searchbox"]',
        '[role="checkbox"]',
        '[role="radio"]',
        '[role="tab"]',
        '[role="menuitem"]',
        '[role="combobox"]',
        '[role="option"]',
        '[role="switch"]',
        '[contenteditable="true"]',
      ].join(',');

      const nodes = Array.from(document.querySelectorAll(selector));
      const results = [];
      let seq = 0;

      for (const el of nodes) {
        if (results.length >= limit) break;
        const style = window.getComputedStyle(el);
        if (style.display === 'none' || style.visibility === 'hidden' || style.opacity === '0') continue;
        const rect = el.getBoundingClientRect();
        if (rect.width < 2 || rect.height < 2) continue;

        const ref = `e${++seq}`;
        el.setAttribute('data-agy-ref', ref);

        const tag = el.tagName.toLowerCase();
        const type = (el.getAttribute('type') || '').toLowerCase();
        const role = el.getAttribute('role') || (tag === 'a' ? 'link' : tag === 'button' ? 'button' : tag);
        const isPassword = tag === 'input' && type === 'password';
        const label = (
          el.getAttribute('aria-label') ||
          el.getAttribute('title') ||
          el.getAttribute('placeholder') ||
          (el.innerText || '').trim().replace(/\s+/g, ' ')
        ).slice(0, 120);

        let value = undefined;
        if (tag === 'input' || tag === 'textarea' || tag === 'select') {
          if (isPassword) {
            value = el.value ? '[REDACTED_PASSWORD]' : '';
          } else if (type === 'checkbox' || type === 'radio') {
            value = Boolean(el.checked);
          } else {
            value = String(el.value || '').slice(0, 120);
          }
        }

        const item = {
          ref,
          tag,
          role,
          type: type || undefined,
          label: label || undefined,
          value,
          href: tag === 'a' ? (el.getAttribute('href') || '').slice(0, 160) : undefined,
          disabled: Boolean(el.disabled || el.getAttribute('aria-disabled') === 'true') || undefined,
          bounds: {
            x: Math.round(rect.x),
            y: Math.round(rect.y),
            width: Math.round(rect.width),
            height: Math.round(rect.height),
          },
        };
        results.push(item);
      }
      return results;
    }, maxElements);

    let ariaSnapshot = null;
    if (includeAria) {
      try {
        const snap = await page.locator('body').ariaSnapshot({ timeout: 8000 });
        ariaSnapshot = snap.length > 16000 ? snap.slice(0, 16000) + '\n... [aria snapshot truncated]' : snap;
      } catch {
        ariaSnapshot = null;
      }
    }

    let textExcerpt = null;
    if (includeText) {
      try {
        const txt = await page.evaluate(() => (document.body?.innerText || '').trim());
        textExcerpt = txt.length > 8000 ? txt.slice(0, 8000) + '\n... [text truncated]' : txt;
      } catch {
        textExcerpt = null;
      }
    }

    let screenshot = null;
    if (takeScreenshot) {
      screenshot = await this.screenshot({
        pageId,
        fullPage: Boolean(options.fullPage),
      });
    }

    return {
      pageId,
      url,
      title,
      viewport: page.viewportSize(),
      elementCount: elements.length,
      elements,
      ariaSnapshot,
      textExcerpt,
      consoleErrors: [...(this.consoleErrors.get(pageId) || [])],
      screenshot,
    };
  }

  async screenshot(options = {}) {
    const { pageId, page } = this._getPage(options.pageId);
    const stamp = `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
    const outputPath = path.join(this.screenshotsDir, `browser-${pageId}-${stamp}.png`);
    // Hide the visual pointer overlay during capture (matching desktop WDA_EXCLUDEFROMCAPTURE).
    await page
      .evaluate(() => {
        const el = document.getElementById('__agy_cua_browser_overlay__');
        if (el) el.style.display = 'none';
      })
      .catch(() => {});
    try {
      await page.screenshot({
        path: outputPath,
        fullPage: Boolean(options.fullPage),
        type: 'png',
        timeout: 20000,
      });
    } finally {
      await page
        .evaluate(() => {
          const el = document.getElementById('__agy_cua_browser_overlay__');
          if (el) el.style.display = '';
        })
        .catch(() => {});
    }
    pruneScreenshots(this.screenshotsDir);
    const vp = page.viewportSize() || { width: 0, height: 0 };
    return {
      path: outputPath,
      mimeType: 'image/png',
      pageId,
      url: page.url(),
      viewportWidth: vp.width,
      viewportHeight: vp.height,
      fullPage: Boolean(options.fullPage),
    };
  }

  _resolveLocator(page, params) {
    if (params.ref) {
      return page.locator(`[data-agy-ref="${String(params.ref).replace(/"/g, '')}"]`).first();
    }
    if (params.selector) {
      return page.locator(String(params.selector)).first();
    }
    return null;
  }

  async act(action, params = {}, guard = null) {
    const { pageId, page } = this._getPage(params.pageId);
    const timeout = Math.max(1000, Math.min(60000, Number(params.timeoutMs) || 15000));

    switch (action) {
      case 'goto': {
        const url = String(params.url || '');
        if (!url) throw new BrowserDriverError('INVALID_ARGUMENT', 'url is required for goto.');
        if (guard) guard.assertUrlAllowed(url);
        const resp = await page.goto(url, { waitUntil: params.waitUntil || 'domcontentloaded', timeout });
        if (guard) guard.assertUrlAllowed(page.url());
        return {
          dispatched: true,
          pageId,
          url: page.url(),
          status: resp ? resp.status() : null,
          title: await page.title().catch(() => ''),
        };
      }
      case 'back':
        await page.goBack({ waitUntil: 'domcontentloaded', timeout });
        return { dispatched: true, pageId, url: page.url(), title: await page.title().catch(() => '') };
      case 'forward':
        await page.goForward({ waitUntil: 'domcontentloaded', timeout });
        return { dispatched: true, pageId, url: page.url(), title: await page.title().catch(() => '') };
      case 'reload':
        await page.reload({ waitUntil: 'domcontentloaded', timeout });
        return { dispatched: true, pageId, url: page.url(), title: await page.title().catch(() => '') };
      case 'click':
      case 'dblclick':
      case 'right_click':
      case 'hover': {
        const loc = this._resolveLocator(page, params);
        const button = action === 'right_click' ? 'right' : params.mouseButton || 'left';
        const gesture = action === 'hover' ? 'move' : 'click';
        const badge = action === 'hover' ? '悬停' : action === 'dblclick' ? '双击' : action === 'right_click' ? '右键' : '点击';
        if (loc) {
          await this._showLocatorPointer(page, loc, gesture, badge);
          if (action === 'hover') await loc.hover({ timeout });
          else if (action === 'dblclick') await loc.dblclick({ button, timeout });
          else await loc.click({ button, timeout });
        } else if (typeof params.x === 'number' && typeof params.y === 'number') {
          await this._showBrowserPointer(page, { x: params.x, y: params.y }, gesture, badge);
          if (action === 'hover') await page.mouse.move(params.x, params.y);
          else if (action === 'dblclick') await page.mouse.dblclick(params.x, params.y, { button });
          else await page.mouse.click(params.x, params.y, { button });
        } else {
          throw new BrowserDriverError('INVALID_ARGUMENT', `${action} requires ref, selector, or (x, y).`);
        }
        return { dispatched: true, pageId, url: page.url() };
      }
      case 'fill': {
        const loc = this._resolveLocator(page, params);
        if (!loc) throw new BrowserDriverError('INVALID_ARGUMENT', 'fill requires ref or selector.');
        await this._showLocatorPointer(page, loc, 'move', '输入');
        await loc.fill(String(params.text ?? ''), { timeout });
        return { dispatched: true, pageId };
      }
      case 'type': {
        const loc = this._resolveLocator(page, params);
        const text = String(params.text ?? '');
        if (loc) {
          await this._showLocatorPointer(page, loc, 'click', '输入');
          await loc.click({ timeout });
          await page.keyboard.type(text, { delay: Number(params.delayMs) || 15 });
        } else {
          await page.keyboard.type(text, { delay: Number(params.delayMs) || 15 });
        }
        return { dispatched: true, pageId, chars: text.length };
      }
      case 'press': {
        const key = String(params.key || '');
        if (!key) throw new BrowserDriverError('INVALID_ARGUMENT', 'press requires key.');
        const loc = this._resolveLocator(page, params);
        if (loc) await loc.press(key, { timeout });
        else await page.keyboard.press(key);
        return { dispatched: true, pageId, key };
      }
      case 'select_option': {
        const loc = this._resolveLocator(page, params);
        if (!loc) throw new BrowserDriverError('INVALID_ARGUMENT', 'select_option requires ref or selector.');
        await this._showLocatorPointer(page, loc, 'click', '选择');
        const val = params.value !== undefined ? params.value : params.label;
        const selected = await loc.selectOption(val, { timeout });
        return { dispatched: true, pageId, selected };
      }
      case 'check':
      case 'uncheck': {
        const loc = this._resolveLocator(page, params);
        if (!loc) throw new BrowserDriverError('INVALID_ARGUMENT', `${action} requires ref or selector.`);
        await this._showLocatorPointer(page, loc, 'click', action === 'check' ? '勾选' : '取消勾选');
        if (action === 'check') await loc.check({ timeout });
        else await loc.uncheck({ timeout });
        return { dispatched: true, pageId };
      }
      case 'scroll': {
        const dx = Number(params.deltaX) || 0;
        const dy = Number(params.deltaY ?? 500);
        const vp = page.viewportSize() || { width: 1280, height: 800 };
        const sx = typeof params.x === 'number' ? params.x : vp.width / 2;
        const sy = typeof params.y === 'number' ? params.y : vp.height / 2;
        await this._showBrowserPointer(page, { x: sx, y: sy }, 'move', '滚动');
        if (typeof params.x === 'number' && typeof params.y === 'number') {
          await page.mouse.move(params.x, params.y);
        }
        await page.mouse.wheel(dx, dy);
        return { dispatched: true, pageId, deltaX: dx, deltaY: dy };
      }
      case 'drag': {
        if (
          typeof params.fromX !== 'number' ||
          typeof params.fromY !== 'number' ||
          typeof params.toX !== 'number' ||
          typeof params.toY !== 'number'
        ) {
          throw new BrowserDriverError('INVALID_ARGUMENT', 'drag requires fromX, fromY, toX, toY.');
        }
        await this._showBrowserPointer(page, { x: params.fromX, y: params.fromY }, 'move', '拖拽');
        await page.mouse.move(params.fromX, params.fromY);
        await page.mouse.down();
        await this._showBrowserPointer(page, { x: params.toX, y: params.toY }, 'click', '拖拽');
        await page.mouse.move(params.toX, params.toY, { steps: Number(params.steps) || 12 });
        await page.mouse.up();
        return { dispatched: true, pageId };
      }
      case 'wait': {
        if (params.selector) {
          await page.locator(String(params.selector)).first().waitFor({ state: 'visible', timeout });
        } else {
          const ms = Math.max(50, Math.min(30000, Number(params.waitMs) || 1000));
          await page.waitForTimeout(ms);
        }
        return { dispatched: true, pageId };
      }
      case 'upload_file': {
        const loc = this._resolveLocator(page, params);
        if (!loc) throw new BrowserDriverError('INVALID_ARGUMENT', 'upload_file requires ref or selector.');
        const files = Array.isArray(params.files) ? params.files : params.file ? [params.file] : [];
        if (files.length === 0) throw new BrowserDriverError('INVALID_ARGUMENT', 'upload_file requires files.');
        await loc.setInputFiles(files, { timeout });
        return { dispatched: true, pageId, files };
      }
      case 'eval': {
        if (guard) guard.assertEvalAllowed();
        const expression = String(params.expression || '');
        if (!expression) throw new BrowserDriverError('INVALID_ARGUMENT', 'eval requires expression.');
        const result = await page.evaluate((code) => {
          // eslint-disable-next-line no-new-func
          return new Function(`return (${code})`)();
        }, expression);
        return { dispatched: true, pageId, result };
      }
      default:
        throw new BrowserDriverError('UNSUPPORTED', `Unknown browser action: ${action}`);
    }
  }

  async stop() {
    try {
      if (this.context) await this.context.close();
    } catch {
      // ignore
    }
    try {
      if (this.browser) await this.browser.close();
    } catch {
      // ignore
    }
    this.browser = null;
    this.context = null;
    this.isPersistent = false;
    this.launchInfo = null;
    this.pages.clear();
    this.consoleErrors.clear();
    this.activePageId = null;
    return { stopped: true };
  }

  getStatus() {
    return {
      running: this.isRunning(),
      launchInfo: this.launchInfo,
      activePageId: this.activePageId,
      tabCount: this.pages.size,
      detectedBinaries: {
        chrome: detectBrowserBinary('chrome').executablePath,
        edge: detectBrowserBinary('edge').executablePath,
      },
    };
  }
}
