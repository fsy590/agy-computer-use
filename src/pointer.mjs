// pointer.mjs — optional visual overlay client for agy-computer-use.
//
// Pairs with the agy-cua-pointer.exe overlay (WPF, click-through, never activating, excluded from screen
// capture). It draws a small cursor where desktop_act is about to operate and a border around the window
// it is operating, so the user can see what the agent is doing instead of watching the desktop change by
// itself.
//
// Design rule, and the reason this file is so forgiving: drawing is a courtesy, never a dependency.
// Every failure of the overlay (missing exe, crash, timeout, weird geometry) is swallowed and reported as
// { drew: false }, so an unavailable overlay can never fail an operation that would otherwise succeed.
//
// Wire-up (three lines in mcp-server.mjs):
//
//   import { PointerOverlay } from '../src/pointer.mjs';
//   const pointer = new PointerOverlay({ exePath: path.join(PLUGIN_ROOT, 'dist', 'agy-cua-pointer.exe') });
//   // before dispatching an action:
//   await pointer.show({ hwnd: targetHwnd, x, y, gesture: 'click' });
//   // when the turn ends or the tool is disabled:
//   await pointer.dispose();

import { spawn } from 'node:child_process';
import fs from 'node:fs';

const READY_TIMEOUT_MS = 4000;
const CALL_TIMEOUT_MS = 6000;
const RESPAWN_BACKOFF_MS = 30000;

export class PointerOverlay {
  /**
   * @param {object} [options]
   * @param {string} options.exePath   absolute path to agy-cua-pointer.exe
   * @param {(line: string) => void} [options.log]  diagnostics sink; defaults to no logging
   * @param {boolean} [options.capturable]  true to let the overlay appear in screen captures (debugging only)
   * @param {boolean} [options.border]  set false to draw the pointer alone
   */
  constructor(options = {}) {
    this.exePath = options.exePath || '';
    this.log = typeof options.log === 'function' ? options.log : () => {};
    this.args = [];
    if (options.capturable) this.args.push('--capture');
    if (options.border === false) this.args.push('--no-border');

    this.proc = null;
    this.buffer = '';
    this.seq = 0;
    this.pending = new Map();
    this.ready = null;
    this.disabledUntil = 0;
    this.disposed = false;
    this.exeMtimeMs = 0;
    this.themeConfig = options.themeConfig || null;
    this.onEvent = typeof options.onEvent === 'function' ? options.onEvent : null;
  }

  _statMtime() {
    if (!this.exePath) return 0;
    try {
      const st = fs.statSync(this.exePath);
      return st.isFile() ? st.mtimeMs : 0;
    } catch {
      return 0;
    }
  }

  /** True when the overlay exe is present; the caller can skip every show() call when this is false. */
  get available() {
    return this._statMtime() > 0;
  }

  // ---- lifecycle ------------------------------------------------------------------

  async start() {
    if (this.disposed) return false;
    const mtime = this._statMtime();
    if (!mtime) return false;
    if (this.proc && this.proc.exitCode === null) {
      if (this.exeMtimeMs && mtime !== this.exeMtimeMs) {
        return this.reload();
      }
      return true;
    }
    if (Date.now() < this.disabledUntil) return false;

    let child;
    try {
      child = spawn(this.exePath, this.args, { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
      this.proc = child;
      this.exeMtimeMs = mtime;
    } catch (error) {
      this._fail(`spawn failed: ${error.message}`);
      return false;
    }

    child.stdout.setEncoding('utf8');
    child.stdout.on('data', (chunk) => {
      if (this.proc === child) this._read(chunk);
    });
    child.stderr.setEncoding('utf8');
    child.stderr.on('data', (chunk) => this.log(`[pointer] ${String(chunk).trim()}`));
    child.on('error', (error) => {
      if (this.proc === child) this._fail(error.message);
    });
    child.on('exit', (code) => this._exit(child, code));

    this.ready = new Promise((resolve) => {
      const timer = setTimeout(() => {
        this._onReady = null;
        this._onReadyFail = null;
        resolve(false);
      }, READY_TIMEOUT_MS);
      this._onReady = () => {
        clearTimeout(timer);
        this._onReady = null;
        this._onReadyFail = null;
        resolve(true);
      };
      this._onReadyFail = () => {
        clearTimeout(timer);
        this._onReady = null;
        this._onReadyFail = null;
        resolve(false);
      };
    });
    const ok = await this.ready;
    if (ok && this.themeConfig) {
      await this._call('config', this.themeConfig, 2000).catch(() => {});
    }
    return ok;
  }

  async reload() {
    if (this.disposed) return false;
    const oldProc = this.proc;
    this.proc = null;
    this.exeMtimeMs = 0;
    this.disabledUntil = 0;
    if (oldProc && oldProc.exitCode === null) {
      try {
        oldProc.stdin.write(`${JSON.stringify({ id: ++this.seq, method: 'shutdown' })}\n`);
      } catch {
        // ignore
      }
      setTimeout(() => {
        try {
          if (oldProc.exitCode === null) oldProc.kill();
        } catch {
          // ignore
        }
      }, 400);
    }
    return this.start();
  }

  async configure(config = {}) {
    this.themeConfig = { ...(this.themeConfig || {}), ...config };
    if (!this.proc || this.proc.exitCode !== null) {
      return { configured: true, deferred: true, ...this.themeConfig };
    }
    try {
      return await this._call('config', this.themeConfig, 2000);
    } catch {
      return { configured: false };
    }
  }

  _exit(child, code) {
    if (this.proc !== child) return;
    if (child.exitCode !== null && code !== 0 && !this.disposed) {
      this._fail(`overlay exited with code ${code}`);
    }
    this.proc = null;
    if (this._onReadyFail) this._onReadyFail();
    for (const entry of this.pending.values()) entry.resolve({ drew: false });
    this.pending.clear();
  }

  _fail(reason) {
    this.log(`[pointer] disabled for a while: ${reason}`);
    this.disabledUntil = Date.now() + RESPAWN_BACKOFF_MS;
  }

  async dispose() {
    this.disposed = true;
    if (!this.proc || this.proc.exitCode !== null) return;
    try {
      await this._call('shutdown', {}, 1500);
    } catch {
      // ignore
    }
    const proc = this.proc;
    setTimeout(() => {
      try {
        if (proc && proc.exitCode === null) proc.kill();
      } catch {
        // ignore
      }
    }, 600);
  }

  killSync() {
    this.disposed = true;
    try {
      if (this.proc && this.proc.exitCode === null) this.proc.kill();
    } catch {
      // ignore
    }
  }

  // ---- drawing --------------------------------------------------------------------

  /**
   * Draw the pointer at a window-local point, the same space desktop_act speaks.
   *
   * @param {object} request
   * @param {string|number} request.hwnd  target window handle (required for window-local x/y)
   * @param {number} request.x
   * @param {number} request.y
   * @param {'move'|'click'|'drag'} [request.gesture]
   * @param {number} [request.toX]  drag end, window-local
   * @param {number} [request.toY]
   * @param {boolean} [request.relative]  treat x/y as 0..999 permille of the window
   * @param {boolean} [request.awaitDispatch]  hold the answer until the pointer has arrived
   * @param {number} [request.travelMs]
   * @param {number} [request.timeoutMs]
   * @returns {Promise<{drew: boolean, arrived?: boolean}>}
   */
  async show(request) {
    if (!(await this.start())) return { drew: false };
    const params = {
      hwnd: Number(request.hwnd) || 0,
      x: Number(request.x),
      y: Number(request.y),
      gesture: request.gesture || 'move',
    };
    if (Number.isFinite(request.toX)) params.toX = Number(request.toX);
    if (Number.isFinite(request.toY)) params.toY = Number(request.toY);
    if (request.relative) params.relative = true;
    if (Number.isFinite(request.travelMs)) params.durationMs = Number(request.travelMs);
    if (request.awaitDispatch) params.awaitDispatch = true;
    if (typeof request.label === 'string' && request.label.trim()) params.label = request.label.trim();

    const timeout = Number(request.timeoutMs) > 0 ? Number(request.timeoutMs) : CALL_TIMEOUT_MS;
    try {
      const result = await this._call('pointer', params, timeout);
      if (!result || result.drew === false) return { drew: false };
      return { drew: true, arrived: Boolean(result.arrived) };
    } catch (error) {
      this.log(`[pointer] show failed: ${error.message}`);
      return { drew: false };
    }
  }

  /** Outline a window so the user knows which one the agent has hold of. */
  async focusWindow(hwnd) {
    if (!(await this.start())) return { drew: false };
    try {
      return await this._call('border', { hwnd: Number(hwnd) || 0 }, CALL_TIMEOUT_MS);
    } catch (error) {
      this.log(`[pointer] border failed: ${error.message}`);
      return { drew: false };
    }
  }

  /** Register or update the DWM Picture-in-Picture live preview thumbnail for a source window. */
  async preview({ hwnd, x, y, width, height, opacity, force, smartHide, collapsed, resetPosition } = {}) {
    if (!(await this.start())) return { drew: false };
    const params = { hwnd: Number(hwnd) || 0 };
    if (x !== null && x !== undefined && Number.isFinite(Number(x))) params.x = Math.round(Number(x));
    if (y !== null && y !== undefined && Number.isFinite(Number(y))) params.y = Math.round(Number(y));
    if (width !== null && width !== undefined && Number.isFinite(Number(width))) params.w = Math.round(Number(width));
    if (height !== null && height !== undefined && Number.isFinite(Number(height))) params.h = Math.round(Number(height));
    if (opacity !== null && opacity !== undefined && Number.isFinite(Number(opacity))) {
      params.opacity = Math.max(1, Math.min(255, Math.round(Number(opacity))));
    }
    if (force) params.force = true;
    if (smartHide !== undefined) params.smartHide = Boolean(smartHide);
    if (collapsed !== undefined) params.collapsed = Boolean(collapsed);
    if (resetPosition) params.resetPosition = true;
    try {
      const result = await this._call('preview', params, CALL_TIMEOUT_MS);
      if (!result || result.drew === false || result.userClosed === true || result.hr !== 0) {
        return { ...(result || {}), drew: false };
      }
      return { ...result, drew: true };
    } catch (error) {
      this.log(`[pointer] preview failed: ${error.message}`);
      return { drew: false };
    }
  }

  /** Clear and unregister the DWM Picture-in-Picture preview window. */
  async previewClear() {
    if (!this.proc || this.proc.exitCode !== null) return { cleared: true };
    try {
      return await this._call('preview_clear', {}, 2000);
    } catch {
      return { cleared: false };
    }
  }

  /** Drop everything the overlay is showing (optionally after a short grace delay). */
  async settle(afterMs = 0) {
    if (!this.proc || this.proc.exitCode !== null) return;
    try {
      const params = Number(afterMs) > 0 ? { afterMs: Math.round(Number(afterMs)) } : {};
      await this._call('settle', params, 2000);
    } catch {
      // ignore
    }
  }

  // ---- IPC ------------------------------------------------------------------------

  _read(chunk) {
    this.buffer += chunk;
    let index;
    while ((index = this.buffer.indexOf('\n')) >= 0) {
      const line = this.buffer.slice(0, index).trim();
      this.buffer = this.buffer.slice(index + 1);
      if (!line) continue;
      let message;
      try {
        message = JSON.parse(line);
      } catch {
        continue;
      }
      if (message.event === 'ready') {
        if (this._onReady) this._onReady();
        continue;
      }
      if (typeof message.event === 'string' && message.event) {
        if (typeof this.onEvent === 'function') {
          try {
            this.onEvent(message);
          } catch {
            // ignore user event handler errors
          }
        }
        continue;
      }
      const entry = this.pending.get(String(message.id));
      if (!entry) continue;
      this.pending.delete(String(message.id));
      clearTimeout(entry.timer);
      if (message.ok) {
        const res = message.result || {};
        entry.resolve(res.drew === undefined ? { ...res, drew: true } : res);
      } else entry.reject(new Error(message.error?.message || 'overlay error'));
    }
  }

  _call(method, params, timeoutMs) {
    return new Promise((resolve, reject) => {
      if (!this.proc || this.proc.exitCode !== null) {
        resolve({ drew: false });
        return;
      }
      const id = ++this.seq;
      const timer = setTimeout(() => {
        this.pending.delete(String(id));
        resolve({ drew: false });
      }, timeoutMs || CALL_TIMEOUT_MS);
      this.pending.set(String(id), { resolve, reject, timer });
      try {
        this.proc.stdin.write(`${JSON.stringify({ id, method, ...params })}\n`);
      } catch (error) {
        clearTimeout(timer);
        this.pending.delete(String(id));
        resolve({ drew: false });
        this.log(`[pointer] write failed: ${error.message}`);
      }
    });
  }
}

export default PointerOverlay;