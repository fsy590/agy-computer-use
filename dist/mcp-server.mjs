#!/usr/bin/env node
// Agy Computer Use MCP Server (Windows Native UIA/Win32 + Isolated Playwright Browser)
// Architecture and safety invariants inspired by DeepSeek Harness packages/computer-use/* (dsh-v0.3.0-rc.4, MIT License).

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Server } from '@modelcontextprotocol/sdk/server/index.js';
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js';
import { CallToolRequestSchema, ListToolsRequestSchema } from '@modelcontextprotocol/sdk/types.js';
import { CuaGuard, GuardError } from '../src/guard.mjs';
import { WindowsDriver, NativeHelperError } from '../src/windows-driver.mjs';
import { PlaywrightDriver, BrowserDriverError } from '../src/browser-driver.mjs';
import { PointerOverlay } from '../src/pointer.mjs';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const PLUGIN_ROOT = path.resolve(__dirname, '..');
const PLUGIN_VERSION = (() => {
  try {
    const meta = JSON.parse(fs.readFileSync(path.join(PLUGIN_ROOT, 'plugin.json'), 'utf8'));
    return String(meta?.version || '0.0.0');
  } catch {
    return '0.0.0';
  }
})();

function parseDataDir(argv) {
  for (const arg of argv) {
    if (arg.startsWith('--data-dir=')) {
      const val = arg.slice('--data-dir='.length).trim();
      if (val && !val.includes('${')) return path.resolve(val);
    }
  }
  const envDir = String(process.env.AGY_CUA_DATA_DIR || '').trim();
  if (envDir) return path.resolve(envDir);
  return path.join(os.homedir(), '.gemini', 'config', 'agy-computer-use-data');
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

const FALLBACK_ELIGIBLE_ACTIONS = new Set(['click', 'mouse_move', 'scroll', 'type_text', 'press_key', 'paste']);
const FALLBACK_TRIGGER_CODES = new Set(['USER_ACTIVE', 'FOREGROUND_REQUIRED', 'WINDOW_OBSCURED']);
const RETRYABLE_ERROR_CODES = new Set([
  'USER_ACTIVE',
  'WINDOW_CHANGED',
  'STALE_SNAPSHOT',
  'FOREGROUND_REQUIRED',
  'WINDOW_OBSCURED',
  'ELEMENT_DISABLED',
  'ELEMENT_GONE',
]);

const DATA_DIR = parseDataDir(process.argv.slice(2));
const AUTO_RESUME_IDLE_MS = Math.max(
  1000,
  Number(process.env.AGY_CUA_AUTO_RESUME_IDLE_MS) || 30_000,
);
const PREVIEW_IDLE_CLOSE_MS = (() => {
  const raw = Number(process.env.AGY_CUA_PREVIEW_IDLE_MS);
  if (Number.isFinite(raw) && raw > 0) return Math.round(raw);
  return 0;
})();
const POINTER_EXE =
  String(process.env.AGY_CUA_POINTER_EXE || '').trim() ||
  path.join(PLUGIN_ROOT, 'dist', 'bin', 'agy-cua-pointer.exe');
const guard = new CuaGuard(DATA_DIR);
const winDriver = new WindowsDriver(PLUGIN_ROOT, DATA_DIR);
const browserDriver = new PlaywrightDriver(DATA_DIR, guard.getOverlayConfig());
// Visual overlay is a courtesy, never a dependency: missing exe / crash / timeout degrades silently.
const pointer = new PointerOverlay({
  exePath: POINTER_EXE,
  capturable: process.env.AGY_CUA_POINTER_CAPTURE === '1',
  themeConfig: guard.getOverlayConfig(),
});

// Track last observed/acted window + exact turn-lifecycle PiP auto-open/auto-close (v0.9.4).
// Opens automatically when desktop_observe/desktop_act/desktop_batch runs, stays open for the entire turn,
// and closes immediately when Antigravity's Stop hook signals turn completion (hooks/stop-preview.mjs).
const PREVIEW_SESSION_FILE = path.join(DATA_DIR, '.preview-session.json');
const PREVIEW_STOP_FILE = path.join(DATA_DIR, '.preview-stop');

let lastTargetHwnd = 0;
let previewIdleTimer = null;
let previewActive = false;
let previewDismissedForBurst = false;
let needResetNativeUserClosed = false;
let activeDesktopOps = 0;
let lastDesktopOpStartedAt = 0;
let stopSignalWatcher = null;
let stopSignalPollTimer = null;

function safeUnlink(filePath) {
  try {
    if (fs.existsSync(filePath)) fs.unlinkSync(filePath);
  } catch {
    // ignore cleanup failures
  }
}

// Clean up any stale preview session markers left by a previous process crash.
safeUnlink(PREVIEW_SESSION_FILE);
safeUnlink(PREVIEW_STOP_FILE);

function stopWatchingStopSignal() {
  if (stopSignalWatcher) {
    try {
      stopSignalWatcher.close();
    } catch {
      // ignore
    }
    stopSignalWatcher = null;
  }
  if (stopSignalPollTimer) {
    clearInterval(stopSignalPollTimer);
    stopSignalPollTimer = null;
  }
}

function writePreviewSessionMarker() {
  try {
    fs.writeFileSync(
      PREVIEW_SESSION_FILE,
      JSON.stringify({
        pid: process.pid,
        active: previewActive,
        dismissedForBurst: previewDismissedForBurst,
        updatedAt: Date.now(),
      }),
      'utf8',
    );
  } catch {
    // ignore marker write errors
  }
}

function handleStopSignalCheck() {
  if (!previewActive && !previewDismissedForBurst) {
    stopWatchingStopSignal();
    safeUnlink(PREVIEW_SESSION_FILE);
    return;
  }
  if (activeDesktopOps > 0) return;
  if (!fs.existsSync(PREVIEW_STOP_FILE)) return;

  let sigTs = 0;
  try {
    const raw = fs.readFileSync(PREVIEW_STOP_FILE, 'utf8');
    const parsed = JSON.parse(raw);
    sigTs = Number(parsed?.ts) || 0;
  } catch {
    sigTs = Date.now();
  }
  safeUnlink(PREVIEW_STOP_FILE);

  // Ignore stale stop signals older than the latest desktop operation start.
  if (sigTs > 0 && lastDesktopOpStartedAt > 0 && sigTs < lastDesktopOpStartedAt) {
    return;
  }

  cancelPreviewIdleTimer();
  stopWatchingStopSignal();
  safeUnlink(PREVIEW_SESSION_FILE);
  const wasActive = previewActive;
  previewActive = false;
  previewDismissedForBurst = false;
  if (wasActive) {
    void pointer.previewClear();
    void pointer.settle();
  }
}

function ensureStopSignalWatcher() {
  writePreviewSessionMarker();
  if (!stopSignalWatcher) {
    try {
      stopSignalWatcher = fs.watch(DATA_DIR, (_eventType, filename) => {
        if (!filename || filename === '.preview-stop') {
          handleStopSignalCheck();
        }
      });
      if (typeof stopSignalWatcher.unref === 'function') stopSignalWatcher.unref();
      stopSignalWatcher.on('error', () => {
        // Fallback poll timer still covers stop signal delivery.
      });
    } catch {
      stopSignalWatcher = null;
    }
  }
  if (!stopSignalPollTimer) {
    stopSignalPollTimer = setInterval(handleStopSignalCheck, 150);
    if (typeof stopSignalPollTimer.unref === 'function') stopSignalPollTimer.unref();
  }
}

function beginDesktopOp() {
  if (activeDesktopOps === 0) {
    safeUnlink(PREVIEW_STOP_FILE);
  }
  activeDesktopOps += 1;
  lastDesktopOpStartedAt = Date.now();
  cancelPreviewIdleTimer();
}

function endDesktopOp() {
  activeDesktopOps = Math.max(0, activeDesktopOps - 1);
  if (activeDesktopOps === 0 && (previewActive || previewDismissedForBurst)) {
    handleStopSignalCheck();
    if (previewActive || previewDismissedForBurst) {
      schedulePreviewIdleClose();
    }
  }
}

function cancelPreviewIdleTimer() {
  if (previewIdleTimer) {
    clearTimeout(previewIdleTimer);
    previewIdleTimer = null;
  }
}

function schedulePreviewIdleClose() {
  cancelPreviewIdleTimer();
  if (PREVIEW_IDLE_CLOSE_MS <= 0) return;
  if (activeDesktopOps > 0) return;
  if (!previewActive && !previewDismissedForBurst) return;
  previewIdleTimer = setTimeout(() => {
    previewIdleTimer = null;
    stopWatchingStopSignal();
    safeUnlink(PREVIEW_SESSION_FILE);
    safeUnlink(PREVIEW_STOP_FILE);
    const wasActive = previewActive;
    previewActive = false;
    previewDismissedForBurst = false;
    if (wasActive) {
      void pointer.previewClear();
      void pointer.settle();
    }
  }, PREVIEW_IDLE_CLOSE_MS);
  if (typeof previewIdleTimer.unref === 'function') previewIdleTimer.unref();
}

async function clearPreviewState() {
  cancelPreviewIdleTimer();
  stopWatchingStopSignal();
  safeUnlink(PREVIEW_SESSION_FILE);
  safeUnlink(PREVIEW_STOP_FILE);
  previewActive = false;
  previewDismissedForBurst = false;
  return pointer.previewClear();
}

async function ensurePreview(hwnd, ovCfg, force = false, resetPosition = false) {
  const target = Number(hwnd) || 0;
  if (!target || !ovCfg?.enabled || !ovCfg?.preview) return { drew: false };
  if (force) {
    previewDismissedForBurst = false;
    safeUnlink(PREVIEW_STOP_FILE);
    lastDesktopOpStartedAt = Date.now();
  } else if (previewDismissedForBurst) {
    ensureStopSignalWatcher();
    schedulePreviewIdleClose();
    return { drew: false, userClosed: true, reason: 'user-closed', dismissedForBurst: true };
  }
  const x = ovCfg.previewX !== null && ovCfg.previewX !== undefined && Number.isFinite(Number(ovCfg.previewX))
    ? Math.round(Number(ovCfg.previewX))
    : undefined;
  const y = ovCfg.previewY !== null && ovCfg.previewY !== undefined && Number.isFinite(Number(ovCfg.previewY))
    ? Math.round(Number(ovCfg.previewY))
    : undefined;
  const width = Number(ovCfg.previewWidth) || 520;
  const height = Number(ovCfg.previewHeight) || 340;
  const opacity = Number.isFinite(Number(ovCfg.previewOpacity))
    ? Math.max(1, Math.min(255, Math.round(Number(ovCfg.previewOpacity))))
    : 255;
  const smartHide = ovCfg.previewSmartHide !== false;
  const collapsed = Boolean(ovCfg.previewCollapsed);
  const forceToNative = Boolean(force || needResetNativeUserClosed);
  const res = await pointer.preview({
    hwnd: target,
    x,
    y,
    width,
    height,
    opacity,
    smartHide,
    collapsed,
    resetPosition,
    force: forceToNative,
  });
  if (forceToNative && res && res.userClosed !== true) {
    needResetNativeUserClosed = false;
  }
  if (res && (res.userClosed === true || res.reason === 'user-closed')) {
    previewDismissedForBurst = true;
    previewActive = false;
    needResetNativeUserClosed = true;
    ensureStopSignalWatcher();
    schedulePreviewIdleClose();
    return res;
  }
  if (res && (res.drew === true || res.suspended === true)) {
    previewActive = true;
    ensureStopSignalWatcher();
    schedulePreviewIdleClose();
  }
  return res;
}

// Persist direct user interactions on the PiP card (drag-snap, S/M/L resize, double-click collapse).
// Clicking × dismisses PiP for the current turn only (does NOT permanently disable overlay.preview in policy.json).
pointer.onEvent = (evt) => {
  if (evt?.event !== 'preview_state') return;
  if (evt.reason === 'closed' || evt.preview === false) {
    previewDismissedForBurst = true;
    previewActive = false;
    needResetNativeUserClosed = true;
    ensureStopSignalWatcher();
    schedulePreviewIdleClose();
    return;
  }
  const patch = {};
  if (evt.x !== null && evt.x !== undefined && Number.isFinite(Number(evt.x))) patch.previewX = Math.round(Number(evt.x));
  if (evt.y !== null && evt.y !== undefined && Number.isFinite(Number(evt.y))) patch.previewY = Math.round(Number(evt.y));
  if (evt.w !== null && evt.w !== undefined && Number.isFinite(Number(evt.w))) patch.previewWidth = Math.round(Number(evt.w));
  if (evt.h !== null && evt.h !== undefined && Number.isFinite(Number(evt.h))) patch.previewHeight = Math.round(Number(evt.h));
  if (typeof evt.collapsed === 'boolean') patch.previewCollapsed = evt.collapsed;
  if (typeof evt.smartHide === 'boolean') patch.previewSmartHide = evt.smartHide;
  if (Object.keys(patch).length > 0) {
    guard.setOverlayConfig(patch);
  }
  if (previewActive) {
    schedulePreviewIdleClose();
  }
};

// Wire global physical emergency stop (Double-Esc via Raw Input) directly to hard takeover pause + overlay clear.
winDriver.onEvent = (evt) => {
  if (evt?.event === 'emergency_stop') {
    guard.emergencyStop(evt.trigger || 'double_esc', evt.count || 1);
    void clearPreviewState();
    void pointer.settle();
  }
};

const TOOL_DEFINITIONS = [
  {
    name: 'cua_status',
    description:
      'Inspect Computer Use runtime status: Windows native helper capabilities (session lock, elevation, screens, held inputs), Playwright browser status and detected Chrome/Edge paths, and active safety guardrails/grants.',
    inputSchema: { type: 'object', properties: {}, additionalProperties: false },
    annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
  },
  {
    name: 'cua_guard',
    description:
      'Manage Computer Use guardrails: status/audit_log, grant/revoke desktop apps or browser domains, toggle Level 1 system input/JS eval, configure pointer/PiP overlay, takeover/resume, or reset.',
    inputSchema: {
      type: 'object',
      properties: {
        action: {
          type: 'string',
          enum: [
            'status',
            'grant_app',
            'revoke_app',
            'grant_domain',
            'deny_domain',
            'set_system_input',
            'set_eval',
            'set_approval_mode',
            'set_overlay',
            'takeover',
            'resume',
            'reset',
            'audit_log',
          ],
        },
        app: { type: 'string', description: 'Process/path/AUMID.' },
        deny: { type: 'boolean' },
        domain: { type: 'string', description: 'Hostname/pattern.' },
        enabled: { type: 'boolean' },
        color: { type: 'string', description: 'Hex or preset.' },
        dotSize: { type: 'integer', minimum: 8, maximum: 28 },
        showRing: { type: 'boolean' },
        showBorder: { type: 'boolean' },
        showBadge: { type: 'boolean' },
        preview: { type: 'boolean' },
        previewX: { type: 'integer', minimum: -32768, maximum: 32768 },
        previewY: { type: 'integer', minimum: -32768, maximum: 32768 },
        resetPreviewPosition: { type: 'boolean', description: 'Clear saved PiP x/y.' },
        previewWidth: { type: 'integer', minimum: 160, maximum: 1600 },
        previewHeight: { type: 'integer', minimum: 120, maximum: 1000 },
        previewOpacity: { type: 'integer', minimum: 1, maximum: 255 },
        previewSmartHide: { type: 'boolean', description: 'Hide PiP when target is foreground.' },
        previewCollapsed: { type: 'boolean', description: 'Collapse PiP to titlebar pill.' },
        reload: { type: 'boolean' },
        expiresInMs: { type: 'integer', minimum: 100, maximum: 3600000 },
        mode: { type: 'string', enum: ['ask', 'session_auto'], description: 'Approval mode.' },
        scope: { type: 'string', enum: ['session', 'always'], description: 'Grant lifetime.' },
        reason: { type: 'string' },
        closeBrowser: { type: 'boolean' },
        limit: { type: 'integer', minimum: 1, maximum: 200 },
      },
      required: ['action'],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false },
  },
  {
    name: 'desktop_apps',
    description:
      'Discover or launch Windows desktop applications and enumerate visible top-level windows. Read-only actions (list, find, list_windows) work without app authorization; launch enforces app approval and takeover guardrails.',
    inputSchema: {
      type: 'object',
      properties: {
        action: { type: 'string', enum: ['list', 'find', 'list_windows', 'launch'] },
        query: { type: 'string', description: 'For find: partial app name, AppID, or absolute .exe path.' },
        filter: { type: 'string', description: 'For list_windows: filter by windowId, processName, title, or appId.' },
        target: { type: 'string', description: 'For launch: absolute .exe path or shell:AppsFolder\\<AppID>.' },
        args: { type: 'string', description: 'Optional command-line arguments for launch.' },
      },
      required: ['action'],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: true },
  },
  {
    name: 'desktop_observe',
    description:
      'Observe an authorized Windows window via UI Automation accessibility tree (Level 4, zero focus stealing) and/or window/desktop screenshot. Prefer mode="tree" first; use mode="screenshot" or "both" when visual layout is needed.',
    inputSchema: {
      type: 'object',
      properties: {
        windowId: { type: 'string', description: 'Target HWND windowId from desktop_apps.' },
        mode: { type: 'string', enum: ['tree', 'screenshot', 'both'], description: 'Observation mode (default: tree).' },
        fullScreen: { type: 'boolean', description: 'Capture full virtual desktop screenshot instead of a single window.' },
        maxElements: { type: 'integer', minimum: 1, maximum: 10000, description: 'Max UIA nodes (default 1500).' },
        maxDepth: { type: 'integer', minimum: 1, maximum: 100, description: 'Max UIA tree depth (default 20).' },
        offset: { type: 'integer', minimum: 0, maximum: 100000, description: 'Element offset for continuing a truncated UIA tree.' },
        rootElementId: { type: 'string', description: 'Optional RuntimeId from previous snapshot to observe a subtree.' },
        filter: {
          type: 'string',
          description: 'Optional case-insensitive UIA substring filter (supports "|" OR terms, e.g. "Edit|发送消息"); preserves ancestor hierarchy and avoids dumping huge trees.',
        },
        includeMenus: { type: 'boolean', description: 'Expand Menu node children in UIA tree.' },
        details: { type: 'boolean', description: 'Include window-local bounds=[x,y,w,h] on UIA nodes.' },
        showDiff: { type: 'boolean', description: 'Return compact diff against the previous tree of this window.' },
        maxLongEdge: { type: 'integer', minimum: 320, maximum: 4096, description: 'Screenshot downscale cap (default 1600).' },
        som: {
          type: 'boolean',
          description: 'Set-of-Marks mode: annotate window screenshot with numbered [1][2]... boxes and return somMarks (elementId + center x,y).',
        },
        includeInlineImage: {
          type: 'boolean',
          description: 'If true, also attach the PNG as an inline MCP image block (default false; file path is always returned).',
        },
      },
      additionalProperties: false,
    },
    annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
  },
  {
    name: 'desktop_act',
    description:
      'Execute one Windows desktop action on an authorized window (minimized targets auto-restore to HWND_BOTTOM without stealing focus). Prefer Level 4 UIA or background input (useSystemInput=false); use window_activate or useSystemInput=true only when needed.',
    inputSchema: {
      type: 'object',
      properties: {
        action: {
          type: 'string',
          enum: [
            'invoke',
            'set_value',
            'perform_action',
            'list_actions',
            'click',
            'mouse_move',
            'toggle_mouse',
            'drag',
            'scroll',
            'type_text',
            'paste',
            'press_key',
            'send_key_event',
            'window_show',
            'window_activate',
            'window_minimize',
            'release_held_inputs',
          ],
        },
        windowId: { type: 'string', description: 'Target HWND.' },
        snapshotId: { type: 'string', description: 'Latest snapshotId.' },
        elementId: { type: 'string', description: 'UIA RuntimeId.' },
        patternAction: { type: 'string', description: 'Pattern.Action (e.g. ExpandCollapse.Expand).' },
        argument: { type: 'string', description: 'Optional perform_action arg.' },
        value: { type: 'string', description: 'Value for set_value.' },
        x: { type: 'number', description: 'Window X (0..999 if relative).' },
        y: { type: 'number', description: 'Window Y (0..999 if relative).' },
        fromX: { type: 'number' },
        fromY: { type: 'number' },
        toX: { type: 'number' },
        toY: { type: 'number' },
        relative: { type: 'boolean', description: 'Use 0..999 relative coords.' },
        coordinateSpace: { type: 'string', enum: ['window', 'screenshot'] },
        mouseButton: { type: 'string', enum: ['left', 'right', 'middle'] },
        clickCount: { type: 'integer', minimum: 1, maximum: 3 },
        holdMs: { type: 'integer', minimum: 0, maximum: 5000 },
        durationMs: { type: 'integer', minimum: 50, maximum: 10000 },
        steps: { type: 'integer', minimum: 2, maximum: 100 },
        deltaLinesX: { type: 'integer', minimum: -20, maximum: 20 },
        deltaLinesY: { type: 'integer', minimum: -20, maximum: 20 },
        text: { type: 'string' },
        restoreClipboard: { type: 'boolean' },
        key: { type: 'string' },
        modifiers: { type: 'array', items: { type: 'string', enum: ['ctrl', 'control', 'alt', 'shift', 'win'] } },
        direction: { type: 'string', enum: ['down', 'up'] },
        useSystemInput: { type: 'boolean', description: 'Level 1 SendInput (default false).' },
        autoFallback: { type: 'boolean', description: 'Fallback L1->L4 (default true).' },
        maxWaitMs: { type: 'integer', minimum: 50, maximum: 30000 },
        sensitive: { type: 'boolean', description: 'Redact text/value in logs.' },
      },
      required: ['action'],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, destructiveHint: true, idempotentHint: false, openWorldHint: true },
  },
  {
    name: 'desktop_batch',
    description:
      'Execute a sequence of desktop_act steps on one authorized window with partial-progress reporting (completed/resumeFrom/results) and automatic human-yielding pause if continuous user input is detected.',
    inputSchema: {
      type: 'object',
      properties: {
        windowId: { type: 'string' },
        steps: {
          type: 'array',
          minItems: 1,
          maxItems: 15,
          items: {
            type: 'object',
            properties: {
              waitBeforeMs: { type: 'integer', minimum: 0, maximum: 10000 },
              waitAfterMs: { type: 'integer', minimum: 0, maximum: 10000 },
            },
            additionalProperties: true,
          },
        },
        yieldOnUserInput: {
          type: 'string',
          enum: ['auto', 'always', 'never'],
          description: 'Human-yielding pause mode: "auto" pauses on continuous user input during Level 1/2 steps or target-window interaction (while letting Level 4 background steps run freely when mouse is elsewhere); "always" pauses on any sustained user input; "never" disables pre-step pause.',
        },
        userActiveWindowMs: {
          type: 'integer',
          minimum: 200,
          maximum: 5000,
          description: 'Sustained user input duration (ms) before triggering auto-pause (default 1000).',
        },
        autoFallback: {
          type: 'boolean',
          description: 'Default autoFallback setting for Level 1 steps in this batch (default true).',
        },
        observeAfter: { type: 'boolean', description: 'Run desktop_observe(mode="tree") after steps complete, pause, or fail.' },
        showDiff: { type: 'boolean', description: 'Use showDiff=true for observeAfter.' },
      },
      required: ['windowId', 'steps'],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, destructiveHint: true, idempotentHint: false, openWorldHint: true },
  },
  {
    name: 'browser_session',
    description:
      'Manage an isolated Playwright browser session using installed Chrome or Edge (never touches user browser profiles). Supports launch, status, targets, new_tab, switch_tab, close_tab, and stop.',
    inputSchema: {
      type: 'object',
      properties: {
        action: { type: 'string', enum: ['launch', 'status', 'targets', 'new_tab', 'switch_tab', 'close_tab', 'stop'] },
        browser: { type: 'string', enum: ['auto', 'chrome', 'edge'], description: 'Browser binary preference (default: auto).' },
        headless: { type: 'boolean', description: 'Run headless (default: false so user can watch and take over).' },
        profile: { type: 'string', description: 'Optional isolated persistent profile name under plugin data dir.' },
        viewportWidth: { type: 'integer', minimum: 320, maximum: 3840 },
        viewportHeight: { type: 'integer', minimum: 240, maximum: 2160 },
        url: { type: 'string', description: 'Optional initial URL for launch or new_tab.' },
        pageId: { type: 'string', description: 'Target tab ID for switch_tab / close_tab.' },
      },
      required: ['action'],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: true },
  },
  {
    name: 'browser_observe',
    description:
      'Observe the active (or specified) Playwright tab: returns URL, title, indexed interactive element refs (e1, e2...), ARIA accessibility snapshot, recent console errors, and optional PNG screenshot.',
    inputSchema: {
      type: 'object',
      properties: {
        pageId: { type: 'string', description: 'Optional tab ID from browser_session(targets).' },
        maxElements: { type: 'integer', minimum: 10, maximum: 500, description: 'Max indexed interactive elements (default 150).' },
        includeAria: { type: 'boolean', description: 'Include Playwright ARIA snapshot (default true).' },
        includeText: { type: 'boolean', description: 'Include visible document body text excerpt (default false).' },
        screenshot: { type: 'boolean', description: 'Capture PNG screenshot to disk (default false).' },
        fullPage: { type: 'boolean', description: 'Capture full scrollable page when screenshot=true.' },
        includeInlineImage: { type: 'boolean', description: 'Attach screenshot inline in MCP result (default false).' },
      },
      additionalProperties: false,
    },
    annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
  },
  {
    name: 'browser_act',
    description:
      'Perform one guarded Playwright browser action by element ref (e.g. "e5" from browser_observe), Playwright selector, or viewport coordinates (x, y). Enforces domain policies and takeover pause.',
    inputSchema: {
      type: 'object',
      properties: {
        action: {
          type: 'string',
          enum: [
            'goto',
            'back',
            'forward',
            'reload',
            'click',
            'dblclick',
            'right_click',
            'hover',
            'fill',
            'type',
            'press',
            'select_option',
            'check',
            'uncheck',
            'scroll',
            'drag',
            'wait',
            'upload_file',
            'eval',
          ],
        },
        pageId: { type: 'string' },
        url: { type: 'string' },
        waitUntil: { type: 'string', enum: ['load', 'domcontentloaded', 'networkidle', 'commit'] },
        ref: { type: 'string', description: 'Element ref from browser_observe (e.g. "e1").' },
        selector: { type: 'string', description: 'Playwright locator selector (CSS, text=..., role=...).' },
        x: { type: 'number' },
        y: { type: 'number' },
        fromX: { type: 'number' },
        fromY: { type: 'number' },
        toX: { type: 'number' },
        toY: { type: 'number' },
        mouseButton: { type: 'string', enum: ['left', 'right', 'middle'] },
        text: { type: 'string' },
        key: { type: 'string' },
        value: { type: 'string' },
        label: { type: 'string' },
        deltaX: { type: 'number' },
        deltaY: { type: 'number' },
        delayMs: { type: 'integer', minimum: 0, maximum: 1000 },
        waitMs: { type: 'integer', minimum: 50, maximum: 30000 },
        steps: { type: 'integer', minimum: 2, maximum: 100 },
        timeoutMs: { type: 'integer', minimum: 1000, maximum: 60000 },
        files: { type: 'array', items: { type: 'string' } },
        expression: { type: 'string', description: 'JS expression for eval (disabled by default via cua_guard).' },
        sensitive: { type: 'boolean', description: 'If true, redact text payload from audit logs.' },
      },
      required: ['action'],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, destructiveHint: true, idempotentHint: false, openWorldHint: true },
  },
  {
    name: 'browser_batch',
    description:
      'Execute a sequence of up to 20 browser_act steps sequentially in Playwright, stopping on first error, with optional final browser_observe.',
    inputSchema: {
      type: 'object',
      properties: {
        pageId: { type: 'string' },
        steps: {
          type: 'array',
          minItems: 1,
          maxItems: 20,
          items: { type: 'object', additionalProperties: true },
        },
        observeAfter: { type: 'boolean', description: 'Run browser_observe after steps complete.' },
        screenshotAfter: { type: 'boolean', description: 'Take screenshot in observeAfter.' },
      },
      required: ['steps'],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, destructiveHint: true, idempotentHint: false, openWorldHint: true },
  },
];

function okJson(data, inlineImagePath = null) {
  const content = [{ type: 'text', text: JSON.stringify(data, null, 2) }];
  if (inlineImagePath && fs.existsSync(inlineImagePath)) {
    const b64 = fs.readFileSync(inlineImagePath).toString('base64');
    content.push({ type: 'image', data: b64, mimeType: 'image/png' });
  }
  return { content };
}

function errJson(err) {
  const code = err?.code || 'INTERNAL_ERROR';
  const message = err?.message || String(err);
  const payload = { ok: false, code, message, retryable: RETRYABLE_ERROR_CODES.has(code) };
  if (err?.details !== undefined) payload.details = err.details;
  return {
    content: [{ type: 'text', text: JSON.stringify(payload, null, 2) }],
    isError: true,
  };
}

function sanitizeForAudit(args) {
  if (!args || typeof args !== 'object') return args;
  const copy = { ...args };
  if (copy.sensitive) {
    if ('text' in copy) copy.text = '[REDACTED]';
    if ('value' in copy) copy.value = '[REDACTED]';
  }
  return copy;
}

async function authorizeWindow(windowId, operation) {
  const winInfo = await winDriver.describeWindow(windowId);
  guard.assertDesktopAppAllowed(winInfo, operation);
  return winInfo;
}

async function dispatchDesktopNative(action, windowId, args, useSystemInput) {
  const maxWaitMs = Number(args.maxWaitMs) > 0 ? Math.max(50, Math.min(30000, Number(args.maxWaitMs))) : 8000;
  const callTimeout = Math.max(30000, maxWaitMs + 10000);

  switch (action) {
    case 'list_actions':
      return winDriver.call('listActions', {
        windowId,
        snapshotId: args.snapshotId || '',
        elementId: args.elementId || '',
      });
    case 'invoke':
      return winDriver.call('invoke', {
        windowId,
        snapshotId: args.snapshotId || '',
        elementId: args.elementId || '',
      });
    case 'set_value':
      return winDriver.call('setValue', {
        windowId,
        snapshotId: args.snapshotId || '',
        elementId: args.elementId || '',
        value: args.value,
        verifyFallback: args.verifyFallback !== false,
      });
    case 'perform_action':
      return winDriver.call('performAction', {
        windowId,
        snapshotId: args.snapshotId || '',
        elementId: args.elementId || '',
        action: args.patternAction || '',
        argument: args.argument ?? null,
      });
    case 'window_show':
      return winDriver.call('windowShow', { windowId });
    case 'window_activate':
      return winDriver.call('windowActivate', { windowId, maxWaitMs }, callTimeout);
    case 'window_minimize':
      return winDriver.call('windowMinimize', { windowId });
    case 'click': {
      const mapped =
        typeof args.x === 'number' && typeof args.y === 'number'
          ? winDriver.mapCoordinate(windowId, args.x, args.y, Boolean(args.relative), args.coordinateSpace || 'window')
          : { x: -1, y: -1 };
      return winDriver.call(
        'click',
        {
          windowId,
          snapshotId: args.snapshotId || '',
          elementId: args.elementId || '',
          x: mapped.x,
          y: mapped.y,
          relative: Boolean(args.relative),
          mouseButton: args.mouseButton || 'left',
          clickCount: args.clickCount ?? 1,
          modifiers: args.modifiers || [],
          holdMs: args.holdMs ?? 0,
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    }
    case 'mouse_move': {
      const mapped =
        typeof args.x === 'number' && typeof args.y === 'number'
          ? winDriver.mapCoordinate(windowId, args.x, args.y, Boolean(args.relative), args.coordinateSpace || 'window')
          : { x: -1, y: -1 };
      return winDriver.call(
        'mouseMove',
        {
          windowId,
          snapshotId: args.snapshotId || '',
          elementId: args.elementId || '',
          x: mapped.x,
          y: mapped.y,
          relative: Boolean(args.relative),
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    }
    case 'drag': {
      const from = winDriver.mapCoordinate(
        windowId,
        args.fromX,
        args.fromY,
        Boolean(args.relative),
        args.coordinateSpace || 'window',
      );
      const to = winDriver.mapCoordinate(
        windowId,
        args.toX,
        args.toY,
        Boolean(args.relative),
        args.coordinateSpace || 'window',
      );
      return winDriver.call(
        'drag',
        {
          windowId,
          fromX: from.x,
          fromY: from.y,
          toX: to.x,
          toY: to.y,
          relative: Boolean(args.relative),
          mouseButton: args.mouseButton || 'left',
          durationMs: args.durationMs ?? 250,
          steps: args.steps ?? 12,
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    }
    case 'scroll': {
      const hasCoords = typeof args.x === 'number' && typeof args.y === 'number';
      const rel = hasCoords ? Boolean(args.relative) : true;
      const mapped = hasCoords
        ? winDriver.mapCoordinate(windowId, args.x, args.y, rel, args.coordinateSpace || 'window')
        : { x: 500, y: 500 };
      return winDriver.call(
        'scroll',
        {
          windowId,
          x: mapped.x,
          y: mapped.y,
          relative: rel,
          deltaLinesX: args.deltaLinesX ?? 0,
          deltaLinesY: args.deltaLinesY ?? -3,
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    }
    case 'type_text':
      return winDriver.call(
        'typeText',
        {
          windowId,
          text: String(args.text ?? ''),
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    case 'paste':
      return winDriver.call(
        'paste',
        {
          windowId,
          text: String(args.text ?? ''),
          restoreClipboard: args.restoreClipboard !== false,
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    case 'press_key':
      return winDriver.call(
        'pressKey',
        {
          windowId,
          key: String(args.key || ''),
          modifiers: args.modifiers || [],
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    case 'send_key_event':
      return winDriver.call(
        'sendKeyEvent',
        {
          windowId,
          key: String(args.key || ''),
          direction: String(args.direction || 'down'),
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    case 'toggle_mouse':
      return winDriver.call(
        'toggleMouse',
        {
          windowId,
          mouseButton: String(args.mouseButton || 'left'),
          direction: String(args.direction || 'down'),
          useSystemInput,
          maxWaitMs,
        },
        callTimeout,
      );
    default:
      throw new GuardError('UNSUPPORTED', `Unknown desktop_act action: ${action}`);
  }
}

const POINTER_ACTIONS = new Set(['click', 'mouse_move', 'scroll', 'drag']);
const ELEMENT_POINTER_ACTIONS = new Set(['invoke', 'set_value', 'perform_action']);
const BORDER_ACTIONS = new Set(['type_text', 'paste', 'press_key', 'window_activate', 'window_show']);

function formatActionBadge(action, elementName = '') {
  const cleanName = String(elementName || '').trim().replace(/\s+/g, ' ').slice(0, 14);
  const verbMap = {
    invoke: '点击',
    click: '点击',
    set_value: '输入',
    perform_action: '操作',
    scroll: '滚动',
    drag: '拖拽',
    mouse_move: '移动',
  };
  const verb = verbMap[action] || '';
  if (!verb) return '';
  return cleanName ? `${verb} · ${cleanName}` : verb;
}

async function drawPointer(action, windowId, args) {
  const ovCfg = guard.getOverlayConfig();
  if (!ovCfg.enabled) return;
  const hwnd = Number(windowId) || 0;
  if (!hwnd) return;
  lastTargetHwnd = hwnd;
  const allowBorder = ovCfg.showBorder !== false;
  const allowBadge = ovCfg.showBadge !== false;
  const allowPreview = ovCfg.preview === true;
  try {
    if (allowPreview) {
      await ensurePreview(hwnd, ovCfg, false);
    }
    const space = args.coordinateSpace || 'window';
    const map = (x, y) =>
      Number.isFinite(x) && Number.isFinite(y)
        ? winDriver.mapCoordinate(windowId, x, y, Boolean(args.relative), space)
        : null;

    if (action === 'drag') {
      const from = map(args.fromX, args.fromY);
      const to = map(args.toX, args.toY);
      if (!from || !to) return;
      if (allowBorder) await pointer.focusWindow(hwnd);
      await pointer.show({
        hwnd,
        x: from.x,
        y: from.y,
        gesture: 'drag',
        toX: to.x,
        toY: to.y,
        relative: Boolean(args.relative),
        label: allowBadge ? formatActionBadge('drag') : '',
      });
      return;
    }

    if (POINTER_ACTIONS.has(action)) {
      if (allowBorder) await pointer.focusWindow(hwnd);
      const hasCoords = Number.isFinite(args.x) && Number.isFinite(args.y);
      if (hasCoords) {
        const point = map(args.x, args.y);
        await pointer.show({
          hwnd,
          x: point.x,
          y: point.y,
          gesture: action === 'click' ? 'click' : 'move',
          relative: Boolean(args.relative),
          label: allowBadge ? formatActionBadge(action) : '',
        });
        return;
      }
      if (args.elementId) {
        const center = await winDriver.getElementCenter(windowId, args.snapshotId || '', args.elementId);
        if (center && center.hasCenter && Number.isFinite(center.x) && Number.isFinite(center.y)) {
          await pointer.show({
            hwnd,
            x: center.x,
            y: center.y,
            gesture: action === 'click' ? 'click' : 'move',
            relative: false,
            label: allowBadge ? formatActionBadge(action, center.name) : '',
          });
          return;
        }
      }
      await pointer.show({
        hwnd,
        x: 500,
        y: 500,
        gesture: action === 'click' ? 'click' : 'move',
        relative: true,
        label: allowBadge ? formatActionBadge(action) : '',
      });
      return;
    }

    if (ELEMENT_POINTER_ACTIONS.has(action)) {
      if (allowBorder) await pointer.focusWindow(hwnd);
      if (args.elementId) {
        const center = await winDriver.getElementCenter(windowId, args.snapshotId || '', args.elementId);
        if (center && center.hasCenter && Number.isFinite(center.x) && Number.isFinite(center.y)) {
          await pointer.show({
            hwnd,
            x: center.x,
            y: center.y,
            gesture: action === 'set_value' ? 'move' : 'click',
            relative: false,
            label: allowBadge ? formatActionBadge(action, center.name) : '',
          });
        }
      }
      return;
    }

    if (BORDER_ACTIONS.has(action) && allowBorder) {
      await pointer.focusWindow(hwnd);
    }
  } catch {
    // Drawing failure must never block or fail a desktop operation.
  }
}

async function maybeAutoResume() {
  if (!guard.paused || !guard.autoPaused) return false;
  const idle = await winDriver.getIdleStatus().catch(() => null);
  const allIdle = Number(idle?.allIdleMs);
  if (Number.isFinite(allIdle) && allIdle >= AUTO_RESUME_IDLE_MS) {
    guard.autoResume(allIdle);
    return true;
  }
  return false;
}

async function executeDesktopAct(args) {
  const action = String(args.action || '');
  if (action === 'release_held_inputs') {
    return winDriver.call('releaseHeldInputs', {});
  }

  const windowId = String(args.windowId || '');
  if (!windowId) throw new GuardError('INVALID_ARGUMENT', `windowId is required for desktop_act(${action}).`);

  let autoResumed = false;
  const readOnlyActions = new Set(['list_actions']);
  if (!readOnlyActions.has(action)) {
    autoResumed = await maybeAutoResume();
    guard.assertNotPaused(`desktop_act:${action}`, 'desktop');
  }

  await authorizeWindow(windowId, `desktop_act:${action}`);

  const useSystemInput = Boolean(args.useSystemInput);
  if (useSystemInput) {
    guard.assertSystemInputAllowed(`desktop_act:${action}`);
  }

  beginDesktopOp();
  try {
    // Hybrid auto-live (v0.9.0): if the target window is minimized when AI acts on it, silently restore it
    // behind the user's active screen (HWND_BOTTOM) so PiP switches to 60fps live and background controls respond.
    const AUTO_UNMINIMIZE_SKIP = new Set(['window_minimize', 'window_show', 'window_activate', 'list_actions', 'release_held_inputs']);
    let autoUnminimized = false;
    let autoUnminFgChanged = false;
    if (!AUTO_UNMINIMIZE_SKIP.has(action)) {
      const showRes = await winDriver.call('windowShow', { windowId, onlyIfMinimized: true }).catch(() => null);
      if (showRes && showRes.wasMinimized) {
        autoUnminimized = true;
        autoUnminFgChanged = Boolean(showRes.foregroundChanged);
        await sleep(90);
      }
    }

    await drawPointer(action, windowId, args);

    const canFallback = useSystemInput && args.autoFallback !== false && FALLBACK_ELIGIBLE_ACTIONS.has(action);
    let fallbackReason = null;
    let originalErr = null;

    try {
      const res = await dispatchDesktopNative(action, windowId, args, useSystemInput);
      if (res && res.userActive === true && res.dispatched === false) {
        fallbackReason = res.code || 'USER_ACTIVE';
        originalErr = new NativeHelperError('USER_ACTIVE', res.message || 'User input is currently active.', {
          idleMs: res.idleMs,
          inputScope: res.inputScope,
          retryable: true,
          retryAfterMs: 2000,
        });
      } else {
        return {
          ...res,
          ...(autoResumed ? { autoResumed: true } : {}),
          ...(autoUnminimized
            ? {
                autoUnminimizedToBackground: true,
                foregroundChanged: Boolean(res?.foregroundChanged) || autoUnminFgChanged,
              }
            : {}),
        };
      }
    } catch (err) {
      if (canFallback && FALLBACK_TRIGGER_CODES.has(err?.code)) {
        fallbackReason = err.code;
        originalErr = err;
      } else {
        throw err;
      }
    }

    if (canFallback && fallbackReason) {
      try {
        const fbRes = await dispatchDesktopNative(action, windowId, args, false);
        guard.audit({
          tool: 'desktop_act',
          action,
          windowId,
          decision: 'fallback',
          route: 'window-message-fallback',
          fallbackFrom: fallbackReason,
        });
        return {
          ...fbRes,
          ...(autoResumed ? { autoResumed: true } : {}),
          ...(autoUnminimized
            ? {
                autoUnminimizedToBackground: true,
                foregroundChanged: Boolean(fbRes?.foregroundChanged) || autoUnminFgChanged,
              }
            : {}),
          route: 'window-message-fallback',
          fallbackFrom: fallbackReason,
          needsVerify: true,
          note: `Level 1 could not execute (${fallbackReason}); fell back to background window-message injection. Verify result via UIA tree or screenshot.`,
        };
      } catch (fbErr) {
        throw new NativeHelperError(
          originalErr.code || fallbackReason,
          `${originalErr.message} (Background fallback also failed: ${fbErr?.message || String(fbErr)})`,
          {
            ...(originalErr.details || {}),
            fallbackAttempted: true,
            fallbackErrorCode: fbErr?.code || 'ERROR',
            fallbackError: fbErr?.message || String(fbErr),
          },
        );
      }
    }

    throw originalErr;
  } finally {
    endDesktopOp();
  }
}

async function detectSustainedUserTakeover(windowId, step, yieldMode, sustainMs, prevStepDisruptive = false) {
  if (yieldMode === 'never') return null;

  const isSystemStep = Boolean(step.useSystemInput);
  const isActivateStep = step.action === 'window_activate';
  const idle0 = await winDriver.getIdleStatus().catch(() => null);
  if (!idle0) return null;

  const targetingSameWindow = Boolean(idle0.cursorWindowId && String(idle0.cursorWindowId) === String(windowId));
  const shouldWatch =
    yieldMode === 'always' ||
    isSystemStep ||
    isActivateStep ||
    (prevStepDisruptive && targetingSameWindow);
  if (!shouldWatch) return null;

  const checkKeyboardOnly = isActivateStep && !isSystemStep && yieldMode !== 'always' && !targetingSameWindow;
  const pickIdle = (st) => (checkKeyboardOnly ? Number(st.keyboardIdleMs) : Number(st.allIdleMs));

  const firstIdle = pickIdle(idle0);
  if (!Number.isFinite(firstIdle) || firstIdle >= 200) return null;

  const targetDuration = Math.max(200, Math.min(5000, Number(sustainMs) || 1000));
  const started = Date.now();
  while (Date.now() - started < targetDuration) {
    await sleep(Math.min(150, Math.max(40, targetDuration - (Date.now() - started))));
    const st = await winDriver.getIdleStatus().catch(() => null);
    if (!st) return null;
    const curIdle = pickIdle(st);
    if (!Number.isFinite(curIdle) || curIdle >= 200) {
      return null; // User stopped; safe to continue without pausing.
    }
  }

  const finalStatus = await winDriver.getIdleStatus().catch(() => idle0);
  return {
    scope: checkKeyboardOnly ? 'keyboard' : 'all',
    idleMs: pickIdle(finalStatus),
    cursorWindowId: finalStatus?.cursorWindowId || null,
    sustainedMs: Date.now() - started,
  };
}

async function handleTool(name, args = {}) {
  const started = Date.now();
  let decision = 'allow';
  let errorCode = null;

  try {
    switch (name) {
      case 'cua_status': {
        const capabilities = await winDriver.getCapabilities();
        return okJson({
          ok: true,
          version: PLUGIN_VERSION,
          pluginRoot: PLUGIN_ROOT,
          dataDir: DATA_DIR,
          desktop: capabilities,
          overlay: {
            available: pointer.available,
            running: Boolean(pointer.proc && pointer.proc.exitCode === null),
            previewActive,
            previewCloseMode: PREVIEW_IDLE_CLOSE_MS > 0 ? 'stop-hook+idle' : 'stop-hook',
            previewAutoCloseMs: PREVIEW_IDLE_CLOSE_MS,
            exePath: POINTER_EXE,
            config: guard.getOverlayConfig(),
          },
          emergencyStop: {
            hotkey: 'Double-Esc (within 450ms)',
            latched: Boolean(guard.emergencyStopped || capabilities?.inputMonitor?.emergencyStopped),
            count: Number(capabilities?.inputMonitor?.emergencyStopCount) || 0,
          },
          browser: browserDriver.getStatus(),
          guard: guard.getSummary(),
        });
      }

      case 'cua_guard': {
        const action = String(args.action || '');
        let result;
        let autoResumed = false;
        switch (action) {
          case 'status':
            autoResumed = await maybeAutoResume();
            result = { ...guard.getSummary(), ...(autoResumed ? { autoResumed: true } : {}) };
            break;
          case 'grant_app':
            result = guard.grantApp(args.app, args.scope || 'session');
            break;
          case 'revoke_app':
            result = guard.revokeApp(args.app, Boolean(args.deny), args.scope || 'session');
            break;
          case 'grant_domain':
            result = guard.grantDomain(args.domain, args.scope || 'session');
            break;
          case 'deny_domain':
            result = guard.denyDomain(args.domain);
            break;
          case 'set_system_input':
            result = guard.setSystemInput(Boolean(args.enabled), args.scope || 'session', args.expiresInMs);
            break;
          case 'set_eval':
            result = guard.setEval(Boolean(args.enabled), args.scope || 'session');
            break;
          case 'set_approval_mode':
            result = guard.setApprovalMode(args.mode);
            break;
          case 'set_overlay': {
            const resetPos = Boolean(args.resetPreviewPosition) || args.previewX === null || args.previewY === null;
            const cfg = guard.setOverlayConfig({
              enabled: args.enabled,
              color: args.color,
              dotSize: args.dotSize,
              showRing: args.showRing,
              showBorder: args.showBorder,
              showBadge: args.showBadge,
              preview: args.preview,
              previewX: resetPos ? null : args.previewX,
              previewY: resetPos ? null : args.previewY,
              previewWidth: args.previewWidth,
              previewHeight: args.previewHeight,
              previewOpacity: args.previewOpacity,
              previewSmartHide: args.previewSmartHide,
              previewCollapsed: args.previewCollapsed,
            });
            browserDriver.setOverlayConfig(cfg);
            let live = null;
            if (!cfg.enabled) {
              await clearPreviewState();
              await pointer.settle();
              live = { settled: true, previewCleared: true };
            } else if (args.reload) {
              await pointer.configure(cfg);
              const reloaded = await pointer.reload();
              needResetNativeUserClosed = false;
              live = { reloaded };
              if (cfg.preview && lastTargetHwnd) {
                live.preview = await ensurePreview(lastTargetHwnd, cfg, true, resetPos);
              }
            } else {
              live = await pointer.configure(cfg);
              if (args.preview === false) {
                await clearPreviewState();
                live = { ...(live || {}), previewCleared: true };
              } else if (
                cfg.preview &&
                (args.preview === true ||
                  resetPos ||
                  args.previewX !== undefined ||
                  args.previewY !== undefined ||
                  args.previewWidth !== undefined ||
                  args.previewHeight !== undefined ||
                  args.previewOpacity !== undefined ||
                  args.previewSmartHide !== undefined ||
                  args.previewCollapsed !== undefined)
              ) {
                if (lastTargetHwnd) {
                  live = {
                    ...(live || {}),
                    preview: await ensurePreview(lastTargetHwnd, cfg, args.preview === true, resetPos),
                  };
                } else {
                  live = { ...(live || {}), previewAppearsOnNextAction: true };
                }
              }
            }
            result = { overlay: guard.getOverlayConfig(), live };
            break;
          }
          case 'takeover':
            await clearPreviewState();
            await pointer.settle();
            result = guard.pause(args.reason || 'Human takeover requested');
            break;
          case 'resume':
            await winDriver.clearEmergencyStop().catch(() => {});
            result = guard.resume();
            break;
          case 'reset': {
            await clearPreviewState();
            await pointer.settle();
            const nativeRes = await winDriver.reset();
            let browserRes = null;
            if (args.closeBrowser) browserRes = await browserDriver.stop();
            guard.resetSessionGrants();
            result = { reset: true, native: nativeRes, browser: browserRes, guard: guard.getSummary() };
            break;
          }
          case 'audit_log':
            result = { entries: guard.readRecentAudit(args.limit || 20) };
            break;
          default:
            throw new GuardError('UNSUPPORTED', `Unknown cua_guard action: ${action}`);
        }
        return okJson({ ok: true, action, result });
      }

      case 'desktop_apps': {
        const action = String(args.action || '');
        if (action === 'list') {
          const apps = await winDriver.listApps();
          return okJson({ ok: true, count: apps.length, apps });
        }
        if (action === 'find') {
          const apps = await winDriver.findApps(args.query || '');
          return okJson({ ok: true, count: apps.length, apps });
        }
        if (action === 'list_windows') {
          const windows = await winDriver.listWindows(args.filter || '');
          return okJson({ ok: true, count: windows.length, windows });
        }
        if (action === 'launch') {
          const autoResumed = await maybeAutoResume();
          guard.assertNotPaused('desktop_apps:launch', 'desktop');
          const target = String(args.target || '');
          if (!target) throw new GuardError('INVALID_ARGUMENT', 'target is required for launch.');
          guard.assertDesktopAppAllowed(
            {
              appId: target,
              processName: path.basename(target, path.extname(target)),
              executablePath: target,
              title: target,
            },
            'desktop_apps:launch',
          );
          const launched = await winDriver.launchApp(target, args.args || '');
          if (launched && launched.userActive === true && launched.dispatched === false) {
            throw new NativeHelperError('USER_ACTIVE', launched.message || 'Keyboard activity detected while launching app.', {
              idleMs: launched.idleMs,
              inputScope: launched.inputScope,
              retryable: true,
              retryAfterMs: 2000,
            });
          }
          return okJson({ ok: true, ...(autoResumed ? { autoResumed: true } : {}), ...launched });
        }
        throw new GuardError('UNSUPPORTED', `Unknown desktop_apps action: ${action}`);
      }

      case 'desktop_observe': {
        const mode = args.mode || (args.fullScreen || args.som ? 'screenshot' : 'tree');
        const fullScreen = Boolean(args.fullScreen);
        if (fullScreen) {
          const shot = await winDriver.screenshot({ fullScreen: true, maxLongEdge: args.maxLongEdge ?? 1600 });
          return okJson({ ok: true, mode: 'screenshot', fullScreen: true, screenshot: shot }, args.includeInlineImage ? shot.path : null);
        }

        const windowId = String(args.windowId || '');
        if (!windowId) throw new GuardError('INVALID_ARGUMENT', 'windowId is required unless fullScreen=true.');
        await authorizeWindow(windowId, `desktop_observe:${mode}`);
        const hwndNum = Number(windowId) || 0;
        if (hwndNum) lastTargetHwnd = hwndNum;

        beginDesktopOp();
        try {
          const ovCfg = guard.getOverlayConfig();
          if (hwndNum && ovCfg.enabled && ovCfg.preview) {
            await ensurePreview(hwndNum, ovCfg, false);
          }

          const result = { ok: true, mode, windowId };
          let inlinePath = null;

          if (mode === 'tree' || mode === 'both') {
            result.accessibility = await winDriver.getAccessibilityTree(windowId, {
              maxElements: args.maxElements,
              maxDepth: args.maxDepth,
              offset: args.offset,
              rootElementId: args.rootElementId,
              filter: args.filter,
              includeMenus: args.includeMenus,
              details: args.details,
              showDiff: args.showDiff,
            });
          }
          if (mode === 'screenshot' || mode === 'both') {
            const shot = await winDriver.screenshot({
              windowId,
              fullScreen: false,
              maxLongEdge: args.maxLongEdge ?? 1600,
              som: Boolean(args.som),
            });
            result.screenshot = shot;
            if (args.includeInlineImage) inlinePath = shot.path;
          }
          return okJson(result, inlinePath);
        } finally {
          endDesktopOp();
        }
      }

      case 'desktop_act': {
        const res = await executeDesktopAct(args);
        return okJson({ ok: true, action: args.action, ...res });
      }

      case 'desktop_batch': {
        const windowId = String(args.windowId || '');
        const steps = Array.isArray(args.steps) ? args.steps : [];
        if (!windowId || steps.length === 0) {
          throw new GuardError('INVALID_ARGUMENT', 'windowId and non-empty steps are required.');
        }
        const autoResumed = await maybeAutoResume();
        guard.assertNotPaused('desktop_batch', 'desktop');
        await authorizeWindow(windowId, 'desktop_batch');

        beginDesktopOp();
        try {
          const yieldMode = args.yieldOnUserInput || 'auto';
          const sustainMs = Number(args.userActiveWindowMs) || 1000;
          const batchAutoFallback = args.autoFallback !== false;
          const results = [];
          let prevStepDisruptive = false;

          const buildAutoPauseResponse = async (stepIndex, step, takeoverInfo) => {
            guard.autoPause('auto: user input detected, yielding control', {
              windowId,
              completed: stepIndex,
              resumeFrom: stepIndex,
              total: steps.length,
              action: step?.action || null,
              takeoverInfo,
            });
            decision = 'paused';
            const out = {
              ok: true,
              paused: true,
              autoPaused: true,
              reason: 'USER_TOOK_OVER',
              completed: stepIndex,
              resumeFrom: stepIndex,
              total: steps.length,
              results,
              takeoverInfo,
              resumeHint: `User input detected; paused safely before step ${stepIndex}. Auto-resumes after ${Math.round(AUTO_RESUME_IDLE_MS / 1000)}s of inactivity, or call cua_guard(action="resume") after user hands control back, then continue from resumeFrom=${stepIndex}.`,
            };
            if (args.observeAfter) {
              try {
                out.accessibility = await winDriver.getAccessibilityTree(windowId, { showDiff: false });
              } catch {
                // ignore observe errors during auto-pause
              }
            }
            await pointer.settle();
            return okJson(out);
          };

          for (let i = 0; i < steps.length; i++) {
            const step = steps[i] || {};
            if (step.waitBeforeMs > 0) await sleep(Math.min(10000, step.waitBeforeMs));

            if (guard.paused && guard.emergencyStopped) {
              decision = 'paused';
              await pointer.settle();
              return okJson({
                ok: true,
                paused: true,
                emergencyStop: true,
                reason: 'EMERGENCY_STOP',
                completed: i,
                resumeFrom: i,
                total: steps.length,
                results,
                resumeHint: `Physical emergency stop (Double-Esc) halted batch before step ${i}. Call cua_guard(action="resume") only after user explicitly tells you to continue.`,
              });
            }

            const takeover = await detectSustainedUserTakeover(
              windowId,
              step,
              yieldMode,
              sustainMs,
              prevStepDisruptive,
            );
            if (guard.paused && guard.emergencyStopped) {
              decision = 'paused';
              await pointer.settle();
              return okJson({
                ok: true,
                paused: true,
                emergencyStop: true,
                reason: 'EMERGENCY_STOP',
                completed: i,
                resumeFrom: i,
                total: steps.length,
                results,
                resumeHint: `Physical emergency stop (Double-Esc) halted batch before step ${i}. Call cua_guard(action="resume") only after user explicitly tells you to continue.`,
              });
            }
            if (takeover) {
              return buildAutoPauseResponse(i, step, takeover);
            }

            try {
              const stepArgs = {
                autoFallback: batchAutoFallback,
                ...step,
                windowId: step.windowId || windowId,
              };
              const r = await executeDesktopAct(stepArgs);
              results.push({ index: i, action: step.action, result: r });
              prevStepDisruptive = Boolean(step.useSystemInput) || step.action === 'window_activate';
            } catch (err) {
              if (err?.code === 'USER_ACTIVE') {
                return buildAutoPauseResponse(i, step, {
                  scope: err?.details?.inputScope || 'all',
                  idleMs: err?.details?.idleMs ?? null,
                  message: err.message,
                });
              }
              decision = err instanceof GuardError ? 'blocked' : 'error';
              errorCode = err?.code || 'ERROR';
              const out = {
                ok: false,
                code: errorCode,
                message: err?.message || String(err),
                details: err?.details,
                completed: i,
                resumeFrom: i,
                total: steps.length,
                results,
                retryable: RETRYABLE_ERROR_CODES.has(errorCode),
                retryAfterMs: errorCode === 'USER_ACTIVE' ? 2000 : 0,
              };
              if (args.observeAfter) {
                try {
                  out.accessibility = await winDriver.getAccessibilityTree(windowId, { showDiff: false });
                } catch {
                  // ignore observe error on failure path
                }
              }
              await pointer.settle();
              return {
                content: [{ type: 'text', text: JSON.stringify(out, null, 2) }],
                isError: true,
              };
            }

            if (step.waitAfterMs > 0) await sleep(Math.min(10000, step.waitAfterMs));
          }

          const out = {
            ok: true,
            ...(autoResumed ? { autoResumed: true } : {}),
            completed: results.length,
            total: steps.length,
            results,
          };
          if (args.observeAfter) {
            out.accessibility = await winDriver.getAccessibilityTree(windowId, { showDiff: Boolean(args.showDiff) });
          }
          await pointer.settle(2000);
          return okJson(out);
        } finally {
          endDesktopOp();
        }
      }

      case 'browser_session': {
        const action = String(args.action || '');
        switch (action) {
          case 'status':
            return okJson({ ok: true, ...browserDriver.getStatus() });
          case 'targets':
            return okJson({ ok: true, targets: await browserDriver.listTargets() });
          case 'launch':
            guard.assertNotPaused('browser_session:launch', 'browser');
            return okJson({ ok: true, ...(await browserDriver.launch(args, guard)) });
          case 'new_tab':
            guard.assertNotPaused('browser_session:new_tab', 'browser');
            return okJson({ ok: true, ...(await browserDriver.newTab(args.url || '', guard)) });
          case 'switch_tab':
            guard.assertNotPaused('browser_session:switch_tab', 'browser');
            return okJson({ ok: true, ...(await browserDriver.switchTab(args.pageId)) });
          case 'close_tab':
            guard.assertNotPaused('browser_session:close_tab', 'browser');
            return okJson({ ok: true, ...(await browserDriver.closeTab(args.pageId)) });
          case 'stop':
            return okJson({ ok: true, ...(await browserDriver.stop()) });
          default:
            throw new GuardError('UNSUPPORTED', `Unknown browser_session action: ${action}`);
        }
      }

      case 'browser_observe': {
        const obs = await browserDriver.observe({
          pageId: args.pageId,
          maxElements: args.maxElements,
          includeAria: args.includeAria,
          includeText: args.includeText,
          screenshot: args.screenshot,
          fullPage: args.fullPage,
        });
        const inlinePath = args.includeInlineImage && obs.screenshot ? obs.screenshot.path : null;
        return okJson({ ok: true, ...obs }, inlinePath);
      }

      case 'browser_act': {
        guard.assertNotPaused(`browser_act:${args.action}`, 'browser');
        const res = await browserDriver.act(String(args.action || ''), args, guard);
        return okJson({ ok: true, action: args.action, ...res });
      }

      case 'browser_batch': {
        guard.assertNotPaused('browser_batch', 'browser');
        const steps = Array.isArray(args.steps) ? args.steps : [];
        if (steps.length === 0) throw new GuardError('INVALID_ARGUMENT', 'steps must be non-empty.');
        const results = [];
        for (let i = 0; i < steps.length; i++) {
          const step = steps[i];
          try {
            const r = await browserDriver.act(String(step.action || ''), { pageId: args.pageId, ...step }, guard);
            results.push({ index: i, action: step.action, result: r });
          } catch (err) {
            decision = err instanceof GuardError ? 'blocked' : 'error';
            errorCode = err?.code || 'ERROR';
            const out = {
              ok: false,
              code: errorCode,
              message: err?.message || String(err),
              completed: i,
              resumeFrom: i,
              total: steps.length,
              results,
              retryable: RETRYABLE_ERROR_CODES.has(errorCode),
            };
            if (args.observeAfter) {
              try {
                out.observation = await browserDriver.observe({
                  pageId: args.pageId,
                  screenshot: Boolean(args.screenshotAfter),
                });
              } catch {
                // ignore
              }
            }
            return {
              content: [{ type: 'text', text: JSON.stringify(out, null, 2) }],
              isError: true,
            };
          }
        }
        const out = { ok: true, completed: results.length, total: steps.length, results };
        if (args.observeAfter) {
          out.observation = await browserDriver.observe({
            pageId: args.pageId,
            screenshot: Boolean(args.screenshotAfter),
          });
        }
        return okJson(out);
      }

      default:
        throw new GuardError('UNKNOWN_TOOL', `Unknown tool: ${name}`);
    }
  } catch (err) {
    decision = err instanceof GuardError ? 'blocked' : 'error';
    errorCode = err?.code || (err instanceof NativeHelperError || err instanceof BrowserDriverError ? err.code : 'ERROR');
    return errJson(err);
  } finally {
    if (name !== 'cua_status') {
      guard.audit({
        tool: name,
        action: args?.action || null,
        args: sanitizeForAudit(args),
        decision,
        errorCode,
        durationMs: Date.now() - started,
      });
    }
  }
}

const server = new Server(
  { name: 'agy-computer-use', version: PLUGIN_VERSION },
  {
    capabilities: { tools: { listChanged: false } },
    instructions:
      'Agy Computer Use: observe and automate Windows desktop apps (UI Automation + background/system input + window capture + non-activating visual pointer/border overlay, adapted from DeepSeek Harness dsh-v0.3.0-rc.4 MIT) and isolated Playwright browsers (Chrome/Edge). Follow the computer-use skill: prefer CLI/API first, open exact target pages with launch+args (e.g. shell:RecycleBinFolder), start at Level 4 UIA/ARIA without window_activate, verify state changes with showDiff, list items and ask before irreversible actions, and stop immediately if paused for user takeover.',
  },
);

server.setRequestHandler(ListToolsRequestSchema, async () => ({
  tools: TOOL_DEFINITIONS,
}));

server.setRequestHandler(CallToolRequestSchema, async (request) => {
  const { name, arguments: args = {} } = request.params;
  return handleTool(name, args);
});

async function shutdown() {
  cancelPreviewIdleTimer();
  stopWatchingStopSignal();
  safeUnlink(PREVIEW_SESSION_FILE);
  safeUnlink(PREVIEW_STOP_FILE);
  try {
    await pointer.dispose();
  } catch {
    // ignore
  }
  try {
    await browserDriver.stop();
  } catch {
    // ignore
  }
  try {
    winDriver.dispose();
  } catch {
    // ignore
  }
  process.exit(0);
}

process.on('exit', () => {
  pointer.killSync();
});
process.on('SIGINT', shutdown);
process.on('SIGTERM', shutdown);
process.stdin.on('end', () => {
  void shutdown();
});

const transport = new StdioServerTransport();
await server.connect(transport);
