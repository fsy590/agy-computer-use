# agy-computer-use

Antigravity Computer Use plugin combining **native Windows desktop automation**, a **non-activating visual pointer & window border overlay**, and **isolated Playwright browser automation** in a single guarded MCP server.

## Credits & License

- Licensed under the **MIT License**.
- Desktop architecture, 4-level disruption model (L4 → L3 → L2 → L1), Windows UI Automation tree format, Win32 background/system input separation, input-gap protection, visual overlay design, and operating safety rules are adapted from **DeepSeek Harness** (`github.com/deepseek-ai/deepseek-harness`, `packages/computer-use/*`, tag `dsh-v0.3.0-rc.4`, MIT License, Copyright (c) 2026 DeepSeek).

## Components

| Component | Path | Description |
| --- | --- | --- |
| Native Windows Helper | `native/CuaWindowsHelper.cs` -> `dist/bin/agy-cua-windows.exe` | Zero-SDK x64 .NET Framework 4.x helper (PerMonitorV2 DPI, Raw Input keyboard/mouse separation with `AgentTag` filtering & global passive `Double-Esc` physical emergency stop, UIA tree + native `filter` search + patterns + pagination + `details`-safe diff + `getElementCenter`, non-activating background `window_show` pinned to `HWND_BOTTOM` with `onlyIfMinimized` auto-live support, zero-focus-steal Win32 `WM_SETTEXT` and Chromium/Electron `Chrome_WidgetWin_*` background `WM_LBUTTONDOWN/UP` + Unicode `WM_CHAR` with `requiresForegroundConfirmation` guardrail, occlusion-checked `PrintWindow` capture + optional Set-of-Marks `[1][2]...` annotation, background `PostMessage`/`WM_MOUSEWHEEL` + `SendInput`) |
| Visual Overlay | `native/overlay/src/*.cs` -> `dist/bin/agy-cua-pointer.exe` + `src/pointer.mjs` | Zero-dependency WPF transparent click-through non-activating overlay (`WS_EX_NOACTIVATE \| TOOLWINDOW \| TRANSPARENT`, `WDA_EXCLUDEFROMCAPTURE`, PerMonitorV2 DPI). Luminous customizable dot + breathing ring + frosted action pill badge + window border + lazy-constructed DWM Picture-in-Picture live preview (`preview`, `previewX`/`previewY` persisted with edge snapping, `previewWidth` 160..1600, `previewHeight` 120..1000, `previewOpacity` 1..255, `previewSmartHide` auto-hide when target is foreground, `previewCollapsed` pill mode) with cross-process click-through stage, draggable 30-DIP header featuring `S/M/L` preset toggle, double-click collapse, one-click `置底`/`恢复实时` background toggle, persistent display when target is minimized, hidden/cloaked auto-suspend, smart occlusion yield to PiP, live config via `cua_guard(set_overlay)`, and automatic `mtime` hot-reload |
| Windows Driver | `src/windows-driver.mjs` | Persistent NDJSON IPC bridge with idle `mtime` hot-reload, `Get-StartApps` discovery (300s cache), screenshot-to-window coordinate scaling, element center + label lookup, automatic screenshot retention pruning |
| Playwright Driver | `src/browser-driver.mjs` | Isolated Chrome/Edge Playwright sessions, ARIA snapshots, interactive `[eN]` refs, closed Shadow DOM visual dot + click ripple (auto-hidden on screenshots, zero ARIA/innerText pollution), multi-tab management, console error capture, automatic screenshot pruning |
| Guardrails & Audit | `src/guard.mjs` | Persistent `policy.json`, fail-closed desktop app approval, sensitive app blocklist, domain allowlist/blocklist, TTL-expiring Level 1 opt-in gate, manual takeover + desktop-scoped auto-pause with 30s idle auto-resume, daily JSONL audit logs |
| MCP Server | `dist/mcp-server.mjs` | 10 MCP tools (`cua_status`, `cua_guard`, `desktop_apps`, `desktop_observe`, `desktop_act`, `desktop_batch`, `browser_session`, `browser_observe`, `browser_act`, `browser_batch`) with uniform `retryable` error metadata, L1->L4 auto-fallback, visual overlay & PiP integration, resumable batch progress, and `AGY_CUA_DATA_DIR` support |

## Rebuild Native Binaries (Optional)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ./native/build-native.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File ./native/overlay/build-pointer.ps1
```

## Run End-to-End Tests

```powershell
node ./tests/e2e.test.mjs
```
