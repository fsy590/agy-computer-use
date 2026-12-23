// Safety guardrails, app/domain authorization store, human takeover state, and JSONL audit log.
// Inspired by DeepSeek Harness packages/computer-use/cua (dsh-v0.3.0-rc.4, MIT License).

import fs from 'node:fs';
import path from 'node:path';

const DEFAULT_DENIED_APPS = [
  '1password',
  'keepass',
  'keepassxc',
  'bitwarden',
  'lastpass',
  'dashlane',
  'enpass',
  'credentialuibroker',
  'consent',
  'regedit',
  'diskpart',
  'secpol',
  'gpedit',
  'mstsc',
];

function createDefaultPolicy() {
  return {
    version: 1,
    desktop: {
      approvalMode: 'ask', // 'ask' (fail-closed, default) | 'session_auto'
      allowedApps: [],
      deniedApps: [...DEFAULT_DENIED_APPS],
      allowSystemInput: false,
    },
    browser: {
      allowedDomains: [],
      deniedDomains: [],
      allowLocalhost: true,
      allowFileUrls: false,
      allowEval: false,
    },
    overlay: {
      enabled: true,
      color: '#3B82F6',
      dotSize: 14,
      showRing: true,
      showBorder: true,
      showBadge: true,
      preview: true,
      previewX: null,
      previewY: null,
      previewWidth: 520,
      previewHeight: 340,
      previewOpacity: 255,
      previewSmartHide: true,
      previewCollapsed: false,
    },
  };
}

function normalizeToken(value) {
  return String(value ?? '').trim().toLowerCase();
}

function stripExe(name) {
  const low = normalizeToken(name);
  return low.endsWith('.exe') ? low.slice(0, -4) : low;
}

function matchAppRule(rule, candidate) {
  const r = normalizeToken(rule);
  if (!r) return false;
  const rBase = stripExe(path.basename(r));
  const fields = [
    normalizeToken(candidate.appId),
    normalizeToken(candidate.processName),
    stripExe(candidate.processName),
    normalizeToken(candidate.executablePath),
    candidate.executablePath ? stripExe(path.basename(candidate.executablePath)) : '',
  ].filter(Boolean);

  for (const field of fields) {
    if (field === r || field === rBase) return true;
  }
  return false;
}

function matchDomainRule(rule, hostname) {
  const r = normalizeToken(rule).replace(/^\*\./, '');
  const h = normalizeToken(hostname);
  if (!r || !h) return false;
  return h === r || h.endsWith(`.${r}`);
}

export class GuardError extends Error {
  constructor(code, message, details = undefined) {
    super(message);
    this.name = 'GuardError';
    this.code = code;
    this.details = details;
  }
}

export class CuaGuard {
  constructor(dataDir) {
    this.dataDir = dataDir;
    this.policyPath = path.join(dataDir, 'policy.json');
    this.logsDir = path.join(dataDir, 'logs');
    fs.mkdirSync(this.dataDir, { recursive: true });
    fs.mkdirSync(this.logsDir, { recursive: true });

    this.policy = this._loadPolicy();
    this.sessionAllowedApps = new Set();
    this.sessionDeniedApps = new Set();
    this.sessionAllowedDomains = new Set();
    this.sessionAllowSystemInput = null; // null = inherit persistent policy
    this.sessionSystemInputExpiresAt = null;
    this.sessionAllowEval = null;
    this.paused = false;
    this.autoPaused = false;
    this.emergencyStopped = false;
    this.pauseReason = null;
    this.pausedAt = null;
    this.resumeFrom = null;
    this.pausedContext = null;
    this.lastAutoResumedAt = null;
  }

  _loadPolicy() {
    if (!fs.existsSync(this.policyPath)) {
      const def = createDefaultPolicy();
      this._savePolicy(def);
      return def;
    }
    try {
      const raw = JSON.parse(fs.readFileSync(this.policyPath, 'utf8'));
      const def = createDefaultPolicy();
      return {
        version: 1,
        desktop: { ...def.desktop, ...(raw.desktop || {}) },
        browser: { ...def.browser, ...(raw.browser || {}) },
        overlay: { ...def.overlay, ...(raw.overlay || {}) },
      };
    } catch {
      const def = createDefaultPolicy();
      this._savePolicy(def);
      return def;
    }
  }

  _savePolicy(policy = this.policy) {
    const tmp = `${this.policyPath}.tmp`;
    fs.writeFileSync(tmp, JSON.stringify(policy, null, 2) + '\n', 'utf8');
    fs.renameSync(tmp, this.policyPath);
  }

  isSystemInputAllowed() {
    if (this.sessionAllowSystemInput !== null) {
      if (
        this.sessionAllowSystemInput === true &&
        this.sessionSystemInputExpiresAt !== null &&
        Date.now() >= this.sessionSystemInputExpiresAt
      ) {
        this.sessionAllowSystemInput = null;
        this.sessionSystemInputExpiresAt = null;
        this.audit({
          tool: 'cua_guard',
          action: 'system_input_expired',
          decision: 'info',
          reason: 'Session Level 1 system input grant expired automatically.',
        });
        return Boolean(this.policy.desktop.allowSystemInput);
      }
      return Boolean(this.sessionAllowSystemInput);
    }
    return Boolean(this.policy.desktop.allowSystemInput);
  }

  isEvalAllowed() {
    if (this.sessionAllowEval !== null) return Boolean(this.sessionAllowEval);
    return Boolean(this.policy.browser.allowEval);
  }

  assertNotPaused(actionName, scope = 'desktop') {
    if (!this.paused) return;
    // Automatic desktop-input yield pause should not block unrelated isolated Playwright browser actions.
    if (scope === 'browser' && this.autoPaused) return;
    throw new GuardError(
      'PAUSED_FOR_TAKEOVER',
      `Computer Use is currently paused for human takeover (${this.pauseReason || 'user control'}). Call cua_guard(action="resume") only after the user hands control back.`,
      {
        action: actionName,
        pausedAt: this.pausedAt,
        reason: this.pauseReason,
        autoPaused: this.autoPaused,
        resumeFrom: this.resumeFrom,
        pausedContext: this.pausedContext,
      },
    );
  }

  assertDesktopAppAllowed(candidate, operation = 'desktop_access') {
    const appLabel = candidate.processName || candidate.appId || candidate.executablePath || 'unknown-app';
    for (const rule of this.policy.desktop.deniedApps || []) {
      if (matchAppRule(rule, candidate)) {
        throw new GuardError(
          'APP_DENIED',
          `Access to "${appLabel}" is blocked by the denied-apps safety list (matched "${rule}"). Sensitive apps such as password managers, UAC prompts, and registry editors are blocked by default.`,
          { app: candidate, matchedRule: rule, operation },
        );
      }
    }
    for (const rule of this.sessionDeniedApps) {
      if (matchAppRule(rule, candidate)) {
        throw new GuardError(
          'APP_DENIED',
          `Access to "${appLabel}" was denied for this session. Do not bypass user refusal.`,
          { app: candidate, matchedRule: rule, operation },
        );
      }
    }

    if (this.policy.desktop.approvalMode === 'session_auto') {
      return true;
    }

    for (const rule of this.policy.desktop.allowedApps || []) {
      if (matchAppRule(rule, candidate)) return true;
    }
    for (const rule of this.sessionAllowedApps) {
      if (matchAppRule(rule, candidate)) return true;
    }

    throw new GuardError(
      'APP_APPROVAL_REQUIRED',
      `Application "${appLabel}" is not yet authorized for desktop automation (${operation}). Ask the user for confirmation in chat, then call cua_guard(action="grant_app", app="${candidate.processName || candidate.appId}", scope="session") (or scope="always" if the user requests permanent access).`,
      {
        operation,
        processName: candidate.processName,
        appId: candidate.appId,
        executablePath: candidate.executablePath,
        title: candidate.title,
      },
    );
  }

  assertSystemInputAllowed(actionName) {
    if (!this.isSystemInputAllowed()) {
      throw new GuardError(
        'SYSTEM_INPUT_DISABLED',
        `Level 1 system input (${actionName} with useSystemInput=true) is disabled by default. Prefer Level 4 UIA/background actions first. If system input is genuinely required, ask the user for a handover in chat, then call cua_guard(action="set_system_input", enabled=true, scope="session").`,
        { action: actionName },
      );
    }
  }

  assertUrlAllowed(rawUrl) {
    let parsed;
    try {
      parsed = new URL(rawUrl);
    } catch {
      throw new GuardError('INVALID_URL', `Invalid URL: ${rawUrl}`);
    }

    const protocol = parsed.protocol.toLowerCase();
    if (protocol === 'about:' && parsed.href === 'about:blank') return true;
    if (protocol === 'file:') {
      if (!this.policy.browser.allowFileUrls) {
        throw new GuardError(
          'URL_BLOCKED',
          `file:// URLs are blocked by browser safety policy (${rawUrl}). Enable only if the user explicitly requests local file preview in Playwright.`,
        );
      }
      return true;
    }
    if (protocol !== 'http:' && protocol !== 'https:') {
      throw new GuardError(
        'URL_BLOCKED',
        `Blocked browser scheme "${protocol}". Only http:// and https:// URLs are allowed.`,
      );
    }

    const host = parsed.hostname.toLowerCase();
    const isLocal = host === 'localhost' || host === '127.0.0.1' || host === '::1' || host === '[::1]';
    if (isLocal && !this.policy.browser.allowLocalhost) {
      throw new GuardError('URL_BLOCKED', `Localhost navigation is disabled by policy (${rawUrl}).`);
    }

    for (const rule of this.policy.browser.deniedDomains || []) {
      if (matchDomainRule(rule, host)) {
        throw new GuardError('URL_BLOCKED', `Domain "${host}" is blocked by browser deniedDomains rule "${rule}".`);
      }
    }

    const allowlist = [
      ...(this.policy.browser.allowedDomains || []),
      ...Array.from(this.sessionAllowedDomains),
    ];
    if (allowlist.length > 0 && !(isLocal && this.policy.browser.allowLocalhost)) {
      const ok = allowlist.some((rule) => matchDomainRule(rule, host));
      if (!ok) {
        throw new GuardError(
          'DOMAIN_APPROVAL_REQUIRED',
          `Domain "${host}" is not in the configured browser allowlist. Ask the user and call cua_guard(action="grant_domain", domain="${host}", scope="session") to allow it.`,
          { host, url: rawUrl },
        );
      }
    }
    return true;
  }

  assertEvalAllowed() {
    if (!this.isEvalAllowed()) {
      throw new GuardError(
        'EVAL_DISABLED',
        'Arbitrary browser_act(action="eval") is disabled by default. Use browser_observe and structured actions instead, or enable via cua_guard(action="set_eval", enabled=true, scope="session") after user consent.',
      );
    }
  }

  grantApp(app, scope = 'session') {
    const token = normalizeToken(app);
    if (!token) throw new GuardError('INVALID_ARGUMENT', 'app identifier is required.');
    this.sessionDeniedApps.delete(token);
    if (scope === 'always') {
      const list = new Set((this.policy.desktop.allowedApps || []).map(normalizeToken));
      list.add(token);
      this.policy.desktop.allowedApps = Array.from(list);
      this._savePolicy();
    } else {
      this.sessionAllowedApps.add(token);
    }
    return this.getSummary();
  }

  revokeApp(app, deny = false, scope = 'session') {
    const token = normalizeToken(app);
    if (!token) throw new GuardError('INVALID_ARGUMENT', 'app identifier is required.');
    this.sessionAllowedApps.delete(token);
    this.policy.desktop.allowedApps = (this.policy.desktop.allowedApps || []).filter(
      (x) => normalizeToken(x) !== token,
    );
    if (deny) {
      if (scope === 'always') {
        const list = new Set((this.policy.desktop.deniedApps || []).map(normalizeToken));
        list.add(token);
        this.policy.desktop.deniedApps = Array.from(list);
      } else {
        this.sessionDeniedApps.add(token);
      }
    }
    this._savePolicy();
    return this.getSummary();
  }

  grantDomain(domain, scope = 'session') {
    const token = normalizeToken(domain);
    if (!token) throw new GuardError('INVALID_ARGUMENT', 'domain is required.');
    if (scope === 'always') {
      const list = new Set((this.policy.browser.allowedDomains || []).map(normalizeToken));
      list.add(token);
      this.policy.browser.allowedDomains = Array.from(list);
      this._savePolicy();
    } else {
      this.sessionAllowedDomains.add(token);
    }
    return this.getSummary();
  }

  denyDomain(domain) {
    const token = normalizeToken(domain);
    if (!token) throw new GuardError('INVALID_ARGUMENT', 'domain is required.');
    this.sessionAllowedDomains.delete(token);
    const list = new Set((this.policy.browser.deniedDomains || []).map(normalizeToken));
    list.add(token);
    this.policy.browser.deniedDomains = Array.from(list);
    this._savePolicy();
    return this.getSummary();
  }

  setSystemInput(enabled, scope = 'session', expiresInMs = 300_000) {
    const val = Boolean(enabled);
    if (scope === 'always') {
      this.policy.desktop.allowSystemInput = val;
      this.sessionAllowSystemInput = null;
      this.sessionSystemInputExpiresAt = null;
      this._savePolicy();
    } else {
      this.sessionAllowSystemInput = val;
      if (val) {
        const rawTtl = Number(expiresInMs);
        const ttl = Number.isFinite(rawTtl) && rawTtl > 0 ? Math.max(100, Math.min(3_600_000, rawTtl)) : 300_000;
        this.sessionSystemInputExpiresAt = Date.now() + ttl;
      } else {
        this.sessionSystemInputExpiresAt = null;
      }
    }
    return this.getSummary();
  }

  setEval(enabled, scope = 'session') {
    const val = Boolean(enabled);
    if (scope === 'always') {
      this.policy.browser.allowEval = val;
      this.sessionAllowEval = null;
      this._savePolicy();
    } else {
      this.sessionAllowEval = val;
    }
    return this.getSummary();
  }

  setApprovalMode(mode) {
    if (mode !== 'ask' && mode !== 'session_auto') {
      throw new GuardError('INVALID_ARGUMENT', 'approvalMode must be "ask" or "session_auto".');
    }
    this.policy.desktop.approvalMode = mode;
    this._savePolicy();
    return this.getSummary();
  }

  getOverlayConfig() {
    const def = createDefaultPolicy().overlay;
    return { ...def, ...(this.policy.overlay || {}) };
  }

  setOverlayConfig(patch = {}) {
    const cur = this.getOverlayConfig();
    if (patch.enabled !== undefined) cur.enabled = Boolean(patch.enabled);
    if (typeof patch.color === 'string' && patch.color.trim()) cur.color = patch.color.trim();
    if (patch.dotSize !== undefined && Number.isFinite(Number(patch.dotSize))) {
      cur.dotSize = Math.max(8, Math.min(28, Math.round(Number(patch.dotSize))));
    }
    if (patch.showRing !== undefined) cur.showRing = Boolean(patch.showRing);
    if (patch.showBorder !== undefined) cur.showBorder = Boolean(patch.showBorder);
    if (patch.showBadge !== undefined) cur.showBadge = Boolean(patch.showBadge);
    if (patch.preview !== undefined) cur.preview = Boolean(patch.preview);
    if (patch.previewX === null) {
      cur.previewX = null;
    } else if (patch.previewX !== undefined && Number.isFinite(Number(patch.previewX))) {
      cur.previewX = Math.round(Number(patch.previewX));
    }
    if (patch.previewY === null) {
      cur.previewY = null;
    } else if (patch.previewY !== undefined && Number.isFinite(Number(patch.previewY))) {
      cur.previewY = Math.round(Number(patch.previewY));
    }
    if (patch.previewWidth !== undefined && Number.isFinite(Number(patch.previewWidth))) {
      cur.previewWidth = Math.max(160, Math.min(1600, Math.round(Number(patch.previewWidth))));
    }
    if (patch.previewHeight !== undefined && Number.isFinite(Number(patch.previewHeight))) {
      cur.previewHeight = Math.max(120, Math.min(1000, Math.round(Number(patch.previewHeight))));
    }
    if (patch.previewOpacity !== undefined && Number.isFinite(Number(patch.previewOpacity))) {
      cur.previewOpacity = Math.max(1, Math.min(255, Math.round(Number(patch.previewOpacity))));
    }
    if (patch.previewSmartHide !== undefined) cur.previewSmartHide = Boolean(patch.previewSmartHide);
    if (patch.previewCollapsed !== undefined) cur.previewCollapsed = Boolean(patch.previewCollapsed);
    this.policy.overlay = cur;
    this._savePolicy();
    return { ...cur };
  }

  pause(reason = 'User takeover requested') {
    this.paused = true;
    this.autoPaused = false;
    this.emergencyStopped = false;
    this.pauseReason = reason;
    this.pausedAt = new Date().toISOString();
    this.resumeFrom = null;
    this.pausedContext = null;
    return this.getSummary();
  }

  emergencyStop(trigger = 'double_esc', count = 1) {
    this.paused = true;
    this.autoPaused = false;
    this.emergencyStopped = true;
    this.pauseReason = `EMERGENCY_STOP (${trigger}): physical hotkey pressed by user`;
    this.pausedAt = new Date().toISOString();
    this.audit({
      tool: 'cua_guard',
      action: 'emergency_stop',
      trigger,
      count,
      decision: 'paused',
    });
    return this.getSummary();
  }

  autoPause(reason = 'auto: user input detected, yielding control', context = null) {
    this.paused = true;
    this.autoPaused = true;
    this.emergencyStopped = false;
    this.pauseReason = reason;
    this.pausedAt = new Date().toISOString();
    this.resumeFrom = context && typeof context.resumeFrom === 'number' ? context.resumeFrom : null;
    this.pausedContext = context || null;
    this.audit({
      tool: 'cua_guard',
      action: 'auto_pause',
      decision: 'paused',
      reason,
      resumeFrom: this.resumeFrom,
      context: this.pausedContext,
    });
    return this.getSummary();
  }

  resume() {
    this.paused = false;
    this.autoPaused = false;
    this.emergencyStopped = false;
    this.pauseReason = null;
    this.pausedAt = null;
    this.resumeFrom = null;
    this.pausedContext = null;
    return this.getSummary();
  }

  autoResume(idleMs = null) {
    const prevContext = this.pausedContext;
    const prevResumeFrom = this.resumeFrom;
    this.paused = false;
    this.autoPaused = false;
    this.emergencyStopped = false;
    this.pauseReason = null;
    this.pausedAt = null;
    this.resumeFrom = null;
    this.pausedContext = null;
    this.lastAutoResumedAt = new Date().toISOString();
    this.audit({
      tool: 'cua_guard',
      action: 'auto_resume',
      decision: 'allow',
      autoResumed: true,
      idleMs,
      resumeFrom: prevResumeFrom,
      context: prevContext,
    });
    return this.getSummary();
  }

  resetSessionGrants() {
    this.sessionAllowedApps.clear();
    this.sessionDeniedApps.clear();
    this.sessionAllowedDomains.clear();
    this.sessionAllowSystemInput = null;
    this.sessionSystemInputExpiresAt = null;
    this.sessionAllowEval = null;
    this.paused = false;
    this.autoPaused = false;
    this.emergencyStopped = false;
    this.pauseReason = null;
    this.pausedAt = null;
    this.resumeFrom = null;
    this.pausedContext = null;
    this.lastAutoResumedAt = null;
  }

  audit(entry) {
    try {
      const dateStr = new Date().toISOString().slice(0, 10);
      const logFile = path.join(this.logsDir, `audit-${dateStr}.jsonl`);
      const safeEntry = {
        ts: new Date().toISOString(),
        ...entry,
      };
      fs.appendFileSync(logFile, JSON.stringify(safeEntry) + '\n', 'utf8');
    } catch {
      // Never fail a tool call because of audit file I/O.
    }
  }

  readRecentAudit(limit = 20) {
    const clamped = Math.max(1, Math.min(200, Number(limit) || 20));
    try {
      const files = fs
        .readdirSync(this.logsDir)
        .filter((f) => f.startsWith('audit-') && f.endsWith('.jsonl'))
        .sort()
        .reverse();
      const rows = [];
      for (const file of files) {
        const lines = fs
          .readFileSync(path.join(this.logsDir, file), 'utf8')
          .split(/\r?\n/)
          .filter(Boolean);
        for (let i = lines.length - 1; i >= 0 && rows.length < clamped; i--) {
          try {
            rows.push(JSON.parse(lines[i]));
          } catch {
            // ignore malformed line
          }
        }
        if (rows.length >= clamped) break;
      }
      return rows;
    } catch {
      return [];
    }
  }

  getSummary() {
    const sysAllowed = this.isSystemInputAllowed();
    const expiresAtMs = sysAllowed && this.sessionAllowSystemInput === true ? this.sessionSystemInputExpiresAt : null;
    return {
      policyPath: this.policyPath,
      paused: this.paused,
      autoPaused: this.autoPaused,
      emergencyStopped: this.emergencyStopped,
      pauseReason: this.pauseReason,
      pausedAt: this.pausedAt,
      resumeFrom: this.resumeFrom,
      pausedContext: this.pausedContext,
      lastAutoResumedAt: this.lastAutoResumedAt,
      desktop: {
        approvalMode: this.policy.desktop.approvalMode,
        systemInputAllowed: sysAllowed,
        systemInputExpiresAt: expiresAtMs ? new Date(expiresAtMs).toISOString() : null,
        systemInputRemainingMs: expiresAtMs ? Math.max(0, expiresAtMs - Date.now()) : null,
        persistentAllowedApps: this.policy.desktop.allowedApps,
        sessionAllowedApps: Array.from(this.sessionAllowedApps),
        deniedApps: this.policy.desktop.deniedApps,
        sessionDeniedApps: Array.from(this.sessionDeniedApps),
      },
      browser: {
        evalAllowed: this.isEvalAllowed(),
        allowLocalhost: this.policy.browser.allowLocalhost,
        allowFileUrls: this.policy.browser.allowFileUrls,
        persistentAllowedDomains: this.policy.browser.allowedDomains,
        sessionAllowedDomains: Array.from(this.sessionAllowedDomains),
        deniedDomains: this.policy.browser.deniedDomains,
      },
      overlay: this.getOverlayConfig(),
    };
  }
}
