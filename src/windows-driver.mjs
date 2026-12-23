// Persistent NDJSON bridge to native agy-cua-windows.exe helper + StartApps discovery.
// Inspired by DeepSeek Harness packages/computer-use/cua-windows (dsh-v0.3.0-rc.4, MIT License).

import { spawn, execFile } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import readline from 'node:readline';
import { pruneScreenshots } from './storage.mjs';

export class NativeHelperError extends Error {
  constructor(code, message, details = undefined) {
    super(message);
    this.name = 'NativeHelperError';
    this.code = code;
    this.details = details;
  }
}

export class WindowsDriver {
  constructor(pluginRoot, dataDir) {
    this.pluginRoot = pluginRoot;
    this.dataDir = dataDir;
    this.helperPath = path.join(pluginRoot, 'dist', 'bin', 'agy-cua-windows.exe');
    this.screenshotsDir = path.join(dataDir, 'screenshots');
    fs.mkdirSync(this.screenshotsDir, { recursive: true });

    this.proc = null;
    this.rl = null;
    this.helperMtimeMs = 0;
    this.reqSeq = 0;
    this.pending = new Map();
    this.lastScreenshotMeta = new Map(); // windowId -> { scaleX, scaleY, pixelWidth, pixelHeight, windowWidth, windowHeight }
    this.startAppsCache = null;
    this.startAppsCachedAt = 0;
    this.onEvent = null;
  }

  _statHelperMtime() {
    try {
      const st = fs.statSync(this.helperPath);
      return st.isFile() ? st.mtimeMs : 0;
    } catch {
      return 0;
    }
  }

  _ensureRunning() {
    const mtime = this._statHelperMtime();
    if (this.proc && !this.proc.killed && this.proc.exitCode === null) {
      if (mtime > 0 && this.helperMtimeMs > 0 && mtime !== this.helperMtimeMs && this.pending.size === 0) {
        const oldProc = this.proc;
        this.proc = null;
        this.rl = null;
        this.helperMtimeMs = 0;
        try {
          oldProc.kill();
        } catch {
          // ignore
        }
      } else {
        return;
      }
    }
    if (!mtime) {
      throw new NativeHelperError(
        'HELPER_MISSING',
        `Native Windows helper not found at ${this.helperPath}. Run native/build-native.ps1 to compile it.`,
      );
    }

    const child = spawn(this.helperPath, [], {
      stdio: ['pipe', 'pipe', 'pipe'],
      windowsHide: true,
    });
    this.proc = child;
    this.helperMtimeMs = mtime;

    const rl = readline.createInterface({ input: child.stdout });
    this.rl = rl;

    rl.on('line', (line) => {
      const trimmed = line.trim();
      if (!trimmed) return;
      let msg;
      try {
        msg = JSON.parse(trimmed);
      } catch {
        return;
      }
      if (msg && msg.event && !msg.id) {
        if (typeof this.onEvent === 'function') {
          try {
            this.onEvent(msg);
          } catch {
            // ignore listener errors
          }
        }
        return;
      }
      const entry = this.pending.get(String(msg.id));
      if (!entry) return;
      this.pending.delete(String(msg.id));
      clearTimeout(entry.timer);
      if (msg.ok) {
        entry.resolve(msg.result);
      } else {
        const err = msg.error || { code: 'NATIVE_ERROR', message: 'Unknown native error' };
        entry.reject(new NativeHelperError(err.code || 'NATIVE_ERROR', err.message || 'Unknown error'));
      }
    });

    child.stderr.on('data', () => {
      // Diagnostic stderr from native helper; intentionally ignored on stdout channel.
    });

    child.on('exit', (code, signal) => {
      if (this.proc !== child) return;
      this.proc = null;
      this.rl = null;
      this.helperMtimeMs = 0;
      for (const [id, entry] of this.pending.entries()) {
        clearTimeout(entry.timer);
        entry.reject(
          new NativeHelperError(
            'HELPER_EXITED',
            `Native Windows helper exited unexpectedly (code=${code}, signal=${signal}).`,
          ),
        );
        this.pending.delete(id);
      }
    });
  }

  call(method, params = {}, timeoutMs = 30000) {
    this._ensureRunning();
    const id = String(++this.reqSeq);
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(new NativeHelperError('TIMEOUT', `Native method "${method}" timed out after ${timeoutMs}ms.`));
      }, timeoutMs);

      this.pending.set(id, { resolve, reject, timer });
      try {
        this.proc.stdin.write(JSON.stringify({ id, method, params }) + '\n', 'utf8');
      } catch (err) {
        clearTimeout(timer);
        this.pending.delete(id);
        reject(new NativeHelperError('IPC_WRITE_FAILED', err.message));
      }
    });
  }

  async getCapabilities() {
    return this.call('getCapabilities');
  }

  async getIdleStatus() {
    return this.call('getIdleStatus', {}, 5000);
  }

  async clearEmergencyStop() {
    if (!this.proc || this.proc.killed || this.proc.exitCode !== null) {
      return { emergencyStopped: false };
    }
    return this.call('clearEmergencyStop', {}, 5000);
  }

  async listApps() {
    return this.call('listApps');
  }

  async listWindows(filter = '') {
    return this.call('listWindows', { filter });
  }

  async describeWindow(windowId) {
    return this.call('describeWindow', { windowId: String(windowId) });
  }

  async getElementCenter(windowId, snapshotId = '', elementId = '') {
    if (!windowId || !elementId) return null;
    try {
      return await this.call(
        'getElementCenter',
        {
          windowId: String(windowId),
          snapshotId: snapshotId || '',
          elementId: String(elementId),
        },
        3000,
      );
    } catch {
      return null;
    }
  }

  async findApps(query = '') {
    const q = String(query ?? '').trim();
    if (q && path.isAbsolute(q)) {
      const exists = fs.existsSync(q);
      return exists
        ? [
            {
              id: q,
              displayName: path.basename(q, path.extname(q)),
              launchTarget: q,
              source: 'filesystem',
            },
          ]
        : [];
    }

    const now = Date.now();
    if (!this.startAppsCache || now - this.startAppsCachedAt > 300_000) {
      this.startAppsCache = await this._queryStartApps();
      this.startAppsCachedAt = now;
    }

    const running = await this.listApps();
    const runningMap = new Map();
    for (const app of running) {
      runningMap.set(String(app.id).toLowerCase(), app);
      if (app.name) runningMap.set(String(app.name).toLowerCase(), app);
    }

    const merged = [];
    const seen = new Set();
    for (const item of this.startAppsCache) {
      const id = item.AppID || '';
      const name = item.Name || id;
      if (!id) continue;
      if (q && !name.toLowerCase().includes(q.toLowerCase()) && !id.toLowerCase().includes(q.toLowerCase())) {
        continue;
      }
      const key = id.toLowerCase();
      if (seen.has(key)) continue;
      seen.add(key);
      merged.push({
        id,
        displayName: name,
        launchTarget: `shell:AppsFolder\\${id}`,
        isRunning: runningMap.has(key) || runningMap.has(name.toLowerCase()),
        source: 'startapps',
      });
    }

    for (const app of running) {
      const key = String(app.id).toLowerCase();
      if (seen.has(key)) continue;
      if (
        q &&
        !String(app.name || '').toLowerCase().includes(q.toLowerCase()) &&
        !String(app.id || '').toLowerCase().includes(q.toLowerCase()) &&
        !String(app.executablePath || '').toLowerCase().includes(q.toLowerCase())
      ) {
        continue;
      }
      merged.push({
        id: app.id,
        displayName: app.name,
        launchTarget: app.executablePath || app.id,
        isRunning: true,
        source: 'running',
      });
    }

    return merged.slice(0, 50);
  }

  _queryStartApps() {
    return new Promise((resolve) => {
      const psCmd =
        '[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false); ' +
        'Get-StartApps | Select-Object Name, AppID | ConvertTo-Json -Compress';
      execFile(
        'powershell.exe',
        ['-NoProfile', '-NonInteractive', '-Command', psCmd],
        { maxBuffer: 8 * 1024 * 1024, timeout: 15000, windowsHide: true },
        (err, stdout) => {
          if (err || !stdout) return resolve([]);
          try {
            const parsed = JSON.parse(stdout.trim());
            resolve(Array.isArray(parsed) ? parsed : parsed ? [parsed] : []);
          } catch {
            resolve([]);
          }
        },
      );
    });
  }

  async launchApp(target, args = '', maxWaitMs = 8000) {
    return this.call('launchApp', { target, args, maxWaitMs }, Math.max(15000, maxWaitMs + 5000));
  }

  async getAccessibilityTree(windowId, options = {}) {
    return this.call(
      'getAccessibilityTree',
      {
        windowId: String(windowId),
        maxElements: options.maxElements ?? 1500,
        maxDepth: options.maxDepth ?? 20,
        includeMenus: Boolean(options.includeMenus),
        details: Boolean(options.details),
        showDiff: Boolean(options.showDiff),
        offset: options.offset ?? 0,
        rootElementId: options.rootElementId || '',
        filter: options.filter || '',
      },
      30000,
    );
  }

  async screenshot(options = {}) {
    const stamp = `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
    const tag = options.fullScreen ? 'screen' : `win-${options.windowId}`;
    const outputPath = path.join(this.screenshotsDir, `${tag}-${stamp}.png`);
    const res = await this.call(
      'screenshot',
      {
        windowId: options.windowId ? String(options.windowId) : '',
        fullScreen: Boolean(options.fullScreen),
        maxLongEdge: options.maxLongEdge ?? 1600,
        som: Boolean(options.som),
        outputPath,
      },
      25000,
    );
    if (!options.fullScreen && options.windowId) {
      this.lastScreenshotMeta.set(String(options.windowId), {
        scaleX: res.scaleX || 1,
        scaleY: res.scaleY || 1,
        pixelWidth: res.pixelWidth,
        pixelHeight: res.pixelHeight,
        windowWidth: res.windowWidth,
        windowHeight: res.windowHeight,
      });
    }
    pruneScreenshots(this.screenshotsDir);
    return res;
  }

  // Maps screenshot-space pixels back to physical window pixels when coordinates came from a scaled screenshot.
  mapCoordinate(windowId, x, y, relative, coordinateSpace = 'window') {
    if (relative || coordinateSpace !== 'screenshot') {
      return { x, y };
    }
    const meta = this.lastScreenshotMeta.get(String(windowId));
    if (!meta) return { x, y };
    return {
      x: x * (meta.scaleX || 1),
      y: y * (meta.scaleY || 1),
    };
  }

  async reset() {
    this.lastScreenshotMeta.clear();
    if (!this.proc || this.proc.killed || this.proc.exitCode !== null) {
      return { ok: true, releasedInputs: 0 };
    }
    return this.call('reset', {});
  }

  dispose() {
    if (this.proc && !this.proc.killed) {
      try {
        this.proc.stdin.end();
      } catch {
        // ignore
      }
      setTimeout(() => {
        if (this.proc && this.proc.exitCode === null) {
          try {
            this.proc.kill();
          } catch {
            // ignore
          }
        }
      }, 500);
    }
  }
}
