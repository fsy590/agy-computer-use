<div align="center">
  <img src="assets/logo.svg" alt="agy-computer-use logo" width="96" height="96" />
  <h1>agy-computer-use</h1>
  <p><strong>Zero-focus-steal Windows Desktop &amp; Isolated Playwright Computer Use Plugin for Google Antigravity</strong></p>
  <p>
    <a href="README.md"><strong>English</strong></a> ·
    <a href="README.zh-CN.md">简体中文</a> ·
    <a href="docs/DEMO_RECORDING_GUIDE.md">Demo GIF Recording Guide</a>
  </p>
  <p>
    <img alt="Version" src="https://img.shields.io/badge/version-v0.9.4-38BDF8?style=flat-square" />
    <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%20x64-6366F1?style=flat-square" />
    <img alt="Runtime" src="https://img.shields.io/badge/native-.NET%20Framework%204.x%20(Zero%20SDK)-A855F7?style=flat-square" />
    <img alt="License" src="https://img.shields.io/badge/license-MIT-34D399?style=flat-square" />
  </p>
</div>

---

## Live Concept Preview & Demo Showcase

<div align="center">
  <img src="assets/demo-overview.svg" alt="agy-computer-use zero-focus-steal background automation with DWM Picture-in-Picture preview" width="100%" />
</div>

> **Keep coding, browsing, or gaming while AI automates Windows apps behind your active window.**
> Minimized targets auto-restore pinned to `HWND_BOTTOM`, a GPU-composited **DWM Picture-in-Picture** card shows live progress on top without stealing focus, and pressing **`Esc` twice** anywhere triggers an instant physical emergency stop.

### Feature Demo Scenarios

| # | Scenario | What It Demonstrates | Media Slot |
| :-: | :--- | :--- | :--- |
| **1** | **Zero-Focus-Steal + DWM PiP Live Preview** | AI observes & clicks a background window while your foreground window stays active; floating PiP shows live DWM thumbnail, luminous dot, frosted action pill, `S/M/L` resize, double-click collapse, and `置底` toggle. | <!-- Replace with: ![Background PiP Demo](assets/demo-background-pip.gif) --> *See [Recording Guide](docs/DEMO_RECORDING_GUIDE.md#scene-1-zero-focus-steal--dwm-pip-live-preview)* |
| **2** | **100% Occluded Chromium / Electron Typing** | Even when an Edge/Electron window is completely covered behind a maximized window, `set_value` sends batched Unicode `WM_CHAR` background input with anti-duplicate & upper-bound clear protection—zero screen switching. | <!-- Replace with: ![Occluded Typing Demo](assets/demo-occluded-typing.gif) --> *See [Recording Guide](docs/DEMO_RECORDING_GUIDE.md#scene-2-100-occluded-chromium--electron-background-typing)* |
| **3** | **Physical `Double-Esc` Stop & Isolated Playwright** | Pressing `Esc` twice within 450 ms halts any batch immediately (`emergencyStopped: true`); isolated Chrome/Edge Playwright sessions use ARIA `[eN]` refs + closed Shadow DOM visual dot without touching your browser profile. | <!-- Replace with: ![Safety & Playwright Demo](assets/demo-safety-playwright.gif) --> *See [Recording Guide](docs/DEMO_RECORDING_GUIDE.md#scene-3-double-esc-emergency-stop--isolated-playwright)* |

---

## Why `agy-computer-use`?

- **True Human-AI Coexistence (4-Level Disruption Model)**: Defaults to **Level 4** (UI Automation + Win32/Chromium background messages) and **Level 3** (`HWND_BOTTOM` background restore). Never fights your cursor or steals focus unless you explicitly opt in.
- **GPU DWM Picture-in-Picture & Non-Activating Visual Overlay**: Zero-dependency WPF click-through overlay (`WS_EX_NOACTIVATE | TOOLWINDOW | TRANSPARENT`, `WDA_EXCLUDEFROMCAPTURE` so it never pollutes screenshots) with customizable luminous dot, breathing ring, frosted action badge, smart occlusion yielding, `S/M/L` resize, edge snapping, and auto-dismiss on turn completion.
- **100%-Occluded Chromium / Electron Hardening**: Handles background `Chrome_WidgetWin_*` Unicode typing cleanly with GDI region occlusion checks, 60-second duplicate-write prevention, and upper-bound clear sweeps.
- **Fail-Closed Safety & Physical Emergency Stop**: Per-app authorization (`APP_APPROVAL_REQUIRED`), built-in sensitive-app blocklist (password managers, UAC, Registry), TTL-expiring Level 1 system input handover, Raw Input user-activity yield, global passive **`Double-Esc`** hard stop, and daily JSONL audit logs.
- **Isolated Playwright Browser Driver**: Clean Chrome/Edge automation with ARIA snapshots, `[eN]` interactive refs, domain allow/deny guardrails, and closed Shadow DOM click ripples (zero ARIA/screenshot pollution).

---

## Quick Install (Antigravity on Windows)

### Prerequisites
- **Windows 10 / 11 (x64)** with built-in .NET Framework 4.x (no extra .NET SDK needed)
- **Node.js 18+**
- **Google Antigravity** Desktop / CLI

### Option 1: Install from GitHub Release (Recommended)
1. Download `agy-computer-use-v0.9.4-src.zip` from [Releases](https://github.com/fsy590/agy-computer-use/releases).
2. Extract it to:
   ```text
   %USERPROFILE%\.gemini\config\plugins\agy-computer-use
   ```
3. Install Node dependencies and rebuild native binaries (if `dist/bin/*.exe` are not bundled):
   ```powershell
   cd "$env:USERPROFILE\.gemini\config\plugins\agy-computer-use"
   npm install
   npm run build:native
   npm run build:overlay
   ```
4. Restart Antigravity and verify by asking:
   > *"Check Computer Use status and list currently open desktop windows."*

### Option 2: Clone via Git
```powershell
git clone https://github.com/fsy590/agy-computer-use.git "$env:USERPROFILE\.gemini\config\plugins\agy-computer-use"
cd "$env:USERPROFILE\.gemini\config\plugins\agy-computer-use"
npm install
npm run build:native
npm run build:overlay
```

---

## 4-Level Disruption Model

| Level | Mode | Focus Steal | Use Case |
| :---: | :--- | :---: | :--- |
| **L4** *(Default)* | UIA Tree (`filter` / `showDiff`) + `invoke` / `set_value` / background `WM_*` | None | Reading UI, clicking controls, background Win32 & Chromium/Electron text entry |
| **L3** | `window_show` (`SW_SHOWNOACTIVATE` + `HWND_BOTTOM`) | None | Auto-restoring minimized targets behind your active screen for live observation/DWM PiP |
| **L2** | `window_activate` (explicit, Raw Input keyboard-safe) | Foreground | Only when L4 background routes are verified unsupported |
| **L1** *(Opt-In)* | `SendInput` (`useSystemInput: true`, TTL-expiring session grant) | Foreground | Last resort with automatic `L1 → L4` fallback on `USER_ACTIVE` / `WINDOW_OBSCURED` |

---

## Token & Quota Efficiency

Unlike traditional screenshot-loop Computer Use tools that upload a full-resolution image on every click, `agy-computer-use` is engineered to keep Antigravity quota and token usage low by default:

| Mode / State | Typical Overhead | Why |
| :--- | :---: | :--- |
| **Idle (Installed, Not Called)** | Negligible | Only eager tool schemas and concise routing rules sit in context (`desktop_batch` / `browser_batch` stay lazy-loaded). |
| **Default Desktop (`mode="tree"` + `filter` + `showDiff` + `desktop_batch`)** | **Very Low** (~300–1,500 tokens/turn) | Pure text UIA deltas with zero images; batching multi-step clicks/typing into a single turn cuts round-trip token overhead by **5–10×** compared to vision-only loops. |
| **Isolated Playwright (`browser_observe` ARIA `[eN]` + `browser_batch`)** | **Low** (~500–2,000 tokens/turn) | Compact ARIA accessibility tree with indexed `[eN]` refs and no inline screenshots by default. |
| **Visual / SoM (`mode="screenshot"` or `som: true` with `includeInlineImage: true`)** | **Medium–High** | Vision tokens + potential prompt-cache invalidation in long (>150k-token) sessions. Keep `includeInlineImage: false` (default) and inspect saved PNGs only when UIA/ARIA text is insufficient. |

### Built-In Quota-Saving Guardrails
- **Text-first observation**: Always query `desktop_observe(mode="tree", filter=..., showDiff=true)` before falling back to screenshots or Set-of-Marks (`som: true`).
- **No inline image spam**: `includeInlineImage` defaults to `false`; screenshots write to disk and are automatically pruned.
- **Single-turn batching**: Group repetitive desktop/browser actions into `desktop_batch` / `browser_batch` to minimize turn count.
- **Smart routing**: Use Antigravity's built-in `flash` browser subagent for casual web browsing, and reserve `agy-computer-use` for Windows native desktop apps, zero-focus-steal background automation, and deterministic desktop+browser workflows.

---

## MCP Tools Overview (10 Tools)

| Category | Tools | Highlights |
| :--- | :--- | :--- |
| **Status & Guardrails** | `cua_status`, `cua_guard` | Inspect runtime/grants; authorize/deny apps & domains; live-tune overlay & PiP (`set_overlay`); `takeover` / `resume` / `audit_log` |
| **Windows Desktop** | `desktop_apps`, `desktop_observe`, `desktop_act`, `desktop_batch` | App discovery & direct `shell:` launch; UIA tree + native `filter` + Set-of-Marks (`som: true`); L4–L1 actions; resumable user-yielding batches |
| **Isolated Playwright** | `browser_session`, `browser_observe`, `browser_act`, `browser_batch` | Isolated Chrome/Edge tabs; ARIA + `[eN]` refs; guarded actions; closed Shadow DOM visual dot |

### Live Overlay & PiP Customization Example

```json
{
  "action": "set_overlay",
  "color": "blue",
  "dotSize": 14,
  "showRing": true,
  "showBadge": true,
  "preview": true,
  "previewSmartHide": true,
  "previewOpacity": 240
}
```

---

## Architecture & Components

| Component | Path | Description |
| :--- | :--- | :--- |
| Native Windows Helper | `native/CuaWindowsHelper.cs` -> `dist/bin/agy-cua-windows.exe` | Zero-SDK x64 .NET Framework 4.x helper (PerMonitorV2 DPI, Raw Input with `AgentTag` & global `Double-Esc`, UIA tree/filter/diff, `HWND_BOTTOM` restore, Win32 & occluded Chromium background input, `PrintWindow` + SoM `[1][2]...`) |
| Visual Overlay & PiP | `native/overlay/src/*.cs` -> `dist/bin/agy-cua-pointer.exe` + `src/pointer.mjs` | Zero-dependency WPF transparent click-through overlay (`WDA_EXCLUDEFROMCAPTURE`, luminous dot, breathing ring, frosted badge, window border, GPU DWM PiP with `S/M/L`, collapse, edge snapping, `置底`/`恢复实时`, `mtime` hot-reload) |
| Windows Driver | `src/windows-driver.mjs` | Persistent NDJSON IPC bridge, `Get-StartApps` cache, screenshot scaling, element center lookup, automatic screenshot pruning |
| Playwright Driver | `src/browser-driver.mjs` | Isolated Chrome/Edge Playwright sessions, ARIA snapshots, `[eN]` refs, closed Shadow DOM visual dot + click ripple |
| Guardrails & Audit | `src/guard.mjs` | Persistent `policy.json`, fail-closed app/domain approval, sensitive-app blocklist, TTL Level 1 gate, manual/auto pause, daily JSONL audit logs |
| MCP Server & Hooks | `dist/mcp-server.mjs`, `hooks/stop-preview.mjs` | 10 MCP tools with uniform `retryable` errors, `L1 → L4` fallback, auto-close PiP hook on turn end, `AGY_CUA_DATA_DIR` support |

---

## Development & End-to-End Tests

```powershell
# Rebuild native helper & WPF overlay binaries
npm run build:native
npm run build:overlay

# Run full automated E2E suite
npm test
```

## Credits & License

- Licensed under the **MIT License** ([LICENSE](LICENSE)).
- Desktop architecture, 4-level disruption model (`L4 → L3 → L2 → L1`), Windows UI Automation tree format, Win32 background/system input separation, input-gap protection, visual overlay design, and operating safety rules are adapted from **DeepSeek Harness** (`github.com/deepseek-ai/deepseek-harness`, `packages/computer-use/*`, tag `dsh-v0.3.0-rc.4`, MIT License, Copyright (c) 2026 DeepSeek).
