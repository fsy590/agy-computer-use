// End-to-end verification for agy-computer-use MCP server (Windows UIA/Win32 + Playwright + Guardrails).
import assert from 'node:assert/strict';
import { spawn, execFileSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Client } from '@modelcontextprotocol/sdk/client/index.js';
import { StdioClientTransport } from '@modelcontextprotocol/sdk/client/stdio.js';
import { PointerOverlay } from '../src/pointer.mjs';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const PLUGIN_ROOT = path.resolve(__dirname, '..');
const SERVER_PATH = path.join(PLUGIN_ROOT, 'dist', 'mcp-server.mjs');

function parseToolResult(res) {
  const textBlock = (res.content || []).find((c) => c.type === 'text');
  assert.ok(textBlock, 'Expected text block in tool result');
  return { isError: Boolean(res.isError), data: JSON.parse(textBlock.text), raw: res };
}

function startWinFormsFixture() {
  const script = `
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$form = New-Object System.Windows.Forms.Form
$form.Text = 'AgyCuaTestFixtureWindow'
$form.Size = New-Object System.Drawing.Size(420, 260)
$form.StartPosition = 'Manual'
$form.Location = New-Object System.Drawing.Point(80, 80)
$form.ShowInTaskbar = $true

$tb = New-Object System.Windows.Forms.TextBox
$tb.Name = 'TestInput'
$tb.AccessibleName = 'FixtureInput'
$tb.Location = New-Object System.Drawing.Point(20, 20)
$tb.Size = New-Object System.Drawing.Size(360, 28)

$cb = New-Object System.Windows.Forms.CheckBox
$cb.Name = 'TestCheck'
$cb.Text = 'Enable Feature'
$cb.Location = New-Object System.Drawing.Point(20, 62)
$cb.Size = New-Object System.Drawing.Size(200, 24)

$lbl = New-Object System.Windows.Forms.Label
$lbl.Name = 'StatusLabel'
$lbl.Text = 'STATUS:IDLE'
$lbl.Location = New-Object System.Drawing.Point(20, 145)
$lbl.Size = New-Object System.Drawing.Size(360, 24)

$wheelLbl = New-Object System.Windows.Forms.Label
$wheelLbl.Name = 'WheelLabel'
$wheelLbl.Text = 'WHEEL:0'
$wheelLbl.Location = New-Object System.Drawing.Point(20, 175)
$wheelLbl.Size = New-Object System.Drawing.Size(360, 24)

$script:wheelTotal = 0
$script:clickTotal = 0

$btn = New-Object System.Windows.Forms.Button
$btn.Name = 'ApplyBtn'
$btn.Text = 'Apply Now'
$btn.Location = New-Object System.Drawing.Point(20, 98)
$btn.Size = New-Object System.Drawing.Size(120, 32)
$btn.Add_Click({
  $script:clickTotal++
  $lbl.Text = 'STATUS:APPLIED:' + $tb.Text + ':' + $cb.Checked + ':C' + $script:clickTotal
})

$disabledBtn = New-Object System.Windows.Forms.Button
$disabledBtn.Name = 'DisabledBtn'
$disabledBtn.Text = 'Disabled Action'
$disabledBtn.Enabled = $false
$disabledBtn.Location = New-Object System.Drawing.Point(160, 98)
$disabledBtn.Size = New-Object System.Drawing.Size(130, 32)

$form.Add_MouseWheel({
  param($s, $e)
  $script:wheelTotal += $e.Delta
  $wheelLbl.Text = 'WHEEL:' + $script:wheelTotal
})
$tb.Add_MouseWheel({
  param($s, $e)
  $script:wheelTotal += $e.Delta
  $wheelLbl.Text = 'WHEEL:' + $script:wheelTotal
})

$form.Controls.AddRange(@($tb, $cb, $btn, $disabledBtn, $lbl, $wheelLbl))
$form.Add_Shown({
  [Console]::Out.WriteLine('HWND:' + $form.Handle.ToInt64())
  [Console]::Out.Flush()
})
[System.Windows.Forms.Application]::Run($form)
`;
  const proc = spawn('powershell.exe', ['-NoProfile', '-NonInteractive', '-STA', '-Command', script], {
    stdio: ['ignore', 'pipe', 'pipe'],
    windowsHide: false,
  });

  const ready = new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('WinForms fixture timed out')), 15000);
    let buf = '';
    proc.stdout.on('data', (chunk) => {
      buf += chunk.toString('utf8');
      const m = buf.match(/HWND:(\d+)/);
      if (m) {
        clearTimeout(timer);
        resolve({ hwnd: m[1], pid: proc.pid });
      }
    });
    proc.on('exit', (code) => {
      clearTimeout(timer);
      reject(new Error(`WinForms fixture exited early (code=${code})`));
    });
  });

  return {
    ready,
    close() {
      try {
        proc.kill();
      } catch {
        // ignore
      }
    },
  };
}

function startLocalTestServer() {
  const html = `<!doctype html>
<html>
<head><meta charset="utf-8"><title>Agy Playwright Test Page</title></head>
<body>
  <h1>Playwright E2E Fixture</h1>
  <label for="nameInput">Name</label>
  <input id="nameInput" type="text" placeholder="Enter your name" />
  <label><input id="agreeBox" type="checkbox" /> I agree</label>
  <button id="submitBtn" type="button">Submit Form</button>
  <textarea id="bgMemo" aria-label="BgChromiumInput" style="display:block;width:480px;height:140px;margin-top:12px;">旧残留文本 Old-123
第二行残留</textarea>
  <div id="bgCe" role="textbox" aria-label="BgContentEditable" contenteditable="true" style="width:480px;height:80px;margin-top:8px;border:1px solid #999;"><p><br></p></div>
  <div id="result">PENDING</div>
  <script>
    document.getElementById('submitBtn').addEventListener('click', () => {
      const v = document.getElementById('nameInput').value;
      const c = document.getElementById('agreeBox').checked;
      document.getElementById('result').textContent = 'SUBMITTED:' + v + ':' + c;
    });
  </script>
</body>
</html>`;

  const server = http.createServer((req, res) => {
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
    res.end(html);
  });

  return new Promise((resolve) => {
    server.listen(0, '127.0.0.1', () => {
      const { port } = server.address();
      resolve({
        url: `http://127.0.0.1:${port}/`,
        close: () => new Promise((r) => server.close(r)),
      });
    });
  });
}

const tempDataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'agy-cua-test-'));
const testIdleFile = path.join(tempDataDir, 'test-idle.json');
const fixture = startWinFormsFixture();
const httpServer = await startLocalTestServer();

function setSimulatedIdle(obj) {
  if (!obj) {
    try { fs.unlinkSync(testIdleFile); } catch {}
    return;
  }
  fs.writeFileSync(testIdleFile, JSON.stringify(obj), 'utf8');
}

const transport = new StdioClientTransport({
  command: process.execPath,
  args: [SERVER_PATH],
  env: {
    ...process.env,
    AGY_CUA_DATA_DIR: tempDataDir,
    AGY_CUA_TEST_MODE: '1',
    AGY_CUA_TEST_IDLE_FILE: testIdleFile,
    AGY_CUA_MAX_SCREENSHOTS: '3',
  },
});
const PLUGIN_META = JSON.parse(fs.readFileSync(path.join(PLUGIN_ROOT, 'plugin.json'), 'utf8'));
const client = new Client({ name: 'agy-cua-e2e', version: PLUGIN_META.version }, { capabilities: {} });

try {
  await client.connect(transport);
  const srvInfo = client.getServerVersion();
  assert.equal(srvInfo?.version, PLUGIN_META.version, `MCP serverInfo.version must match plugin.json (${PLUGIN_META.version}), got ${srvInfo?.version}`);
  console.log(`[1/10] MCP connected (AGY_CUA_DATA_DIR env & serverInfo v${srvInfo?.version} verified)`);

  const { tools } = await client.listTools();
  const names = tools.map((t) => t.name).sort();
  assert.deepEqual(names, [
    'browser_act',
    'browser_batch',
    'browser_observe',
    'browser_session',
    'cua_guard',
    'cua_status',
    'desktop_act',
    'desktop_apps',
    'desktop_batch',
    'desktop_observe',
  ]);
  // Schema hygiene assertion: single JSON Schema type strings (no union arrays) + compact eager payload (< 2600 B per tool).
  for (const tool of tools) {
    const props = tool.inputSchema?.properties || {};
    for (const [propName, schema] of Object.entries(props)) {
      assert.equal(
        typeof schema.type,
        'string',
        `Tool ${tool.name}.${propName} must declare a single string JSON Schema type, got ${JSON.stringify(schema.type)}`,
      );
    }
    const serializedBytes = Buffer.byteLength(
      JSON.stringify({ name: tool.name, description: tool.description, parameters: tool.inputSchema }),
      'utf8',
    );
    assert.ok(
      serializedBytes < 2600,
      `Tool ${tool.name} serialized schema (${serializedBytes} B) must stay under 2600 B for eager host declaration compatibility`,
    );
  }
  console.log(`[2/10] Verified all ${names.length} MCP tools`);

  const statusRes = parseToolResult(await client.callTool({ name: 'cua_status', arguments: {} }));
  assert.equal(statusRes.isError, false);
  assert.equal(statusRes.data.version, PLUGIN_META.version, 'cua_status version should match plugin.json');
  assert.equal(statusRes.data.dataDir, path.resolve(tempDataDir));
  assert.equal(statusRes.data.desktop.platform, 'windows');
  assert.equal(statusRes.data.desktop.sessionLocked, false);
  assert.equal(statusRes.data.desktop.inputMonitor.rawInputActive, true, 'Raw Input monitor should be active');
  assert.equal(statusRes.data.overlay.available, true, 'Visual pointer overlay exe should be available');
  assert.equal(statusRes.data.emergencyStop.hotkey, 'Double-Esc (within 450ms)');
  assert.equal(statusRes.data.emergencyStop.latched, false);
  assert.equal(statusRes.data.guard.desktop.approvalMode, 'ask');
  assert.equal(statusRes.data.guard.desktop.systemInputAllowed, false);
  assert.equal(statusRes.data.overlay.config.preview, true, 'v0.9.4: preview must default to true (auto-open on use, close via Stop hook)');
  assert.equal(statusRes.data.overlay.previewCloseMode, 'stop-hook', 'v0.9.4: previewCloseMode must default to stop-hook');
  assert.equal(statusRes.data.overlay.previewAutoCloseMs, 0, 'v0.9.4: previewAutoCloseMs must default to 0 (no premature idle timer)');
  assert.equal(statusRes.data.overlay.config.previewSmartHide, true, 'v0.9.0: previewSmartHide must default to true');
  console.log('[3/10] cua_status verified (Raw Input monitor + overlay availability + browser detection + fail-closed policy)');

  const { hwnd } = await fixture.ready;
  await new Promise((r) => setTimeout(r, 350));

  // Verify desktop discovery
  const winList = parseToolResult(
    await client.callTool({ name: 'desktop_apps', arguments: { action: 'list_windows', filter: 'AgyCuaTestFixtureWindow' } }),
  );
  assert.equal(winList.isError, false);
  assert.ok(winList.data.windows.some((w) => w.windowId === hwnd), 'Fixture window should be discovered');

  // Verify fail-closed APP_APPROVAL_REQUIRED before granting app (+ R2 retryable=false on non-retryable error)
  const blockedObs = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree' } }),
  );
  assert.equal(blockedObs.isError, true);
  assert.equal(blockedObs.data.code, 'APP_APPROVAL_REQUIRED');
  assert.equal(blockedObs.data.retryable, false, 'APP_APPROVAL_REQUIRED should carry retryable: false');

  // Verify denied-apps blocklist (regedit)
  const deniedLaunch = parseToolResult(
    await client.callTool({ name: 'desktop_apps', arguments: { action: 'launch', target: 'regedit.exe' } }),
  );
  assert.equal(deniedLaunch.isError, true);
  assert.equal(deniedLaunch.data.code, 'APP_DENIED');

  // Grant session access to powershell fixture process
  const grantRes = parseToolResult(
    await client.callTool({ name: 'cua_guard', arguments: { action: 'grant_app', app: 'powershell', scope: 'session' } }),
  );
  assert.equal(grantRes.isError, false);

  // Observe tree + screenshot
  const obs1 = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'both', details: true } }),
  );
  assert.equal(obs1.isError, false);
  const tree1 = obs1.data.accessibility.tree;
  const snap1 = obs1.data.accessibility.snapshotId;
  assert.ok(tree1.includes('Apply Now'), 'UIA tree should include Apply Now button');
  assert.ok(tree1.includes('Enable Feature'), 'UIA tree should include Enable Feature checkbox');
  assert.ok(fs.existsSync(obs1.data.screenshot.path), 'Window screenshot should exist on disk');
  assert.ok(fs.statSync(obs1.data.screenshot.path).size > 500, 'Window screenshot should be non-empty');

  const extractId = (tree, pattern) => {
    const line = tree.split('\n').find((l) => pattern.test(l));
    assert.ok(line, `Could not find line matching ${pattern} in:\n${tree}`);
    const m = line.match(/\[([^\]]+)\]/);
    assert.ok(m, `Could not parse RuntimeId from ${line}`);
    return m[1];
  };

  const editId = extractId(tree1, /Edit .*FixtureInput|Edit .*TestInput/);
  const checkId = extractId(tree1, /CheckBox .*"Enable Feature"/);
  const btnId = extractId(tree1, /Button .*"Apply Now"/);
  const disabledBtnId = extractId(tree1, /Button .*"Disabled Action"/);

  // R2: Verify single-step errJson exposes retryable: true for ELEMENT_DISABLED & STALE_SNAPSHOT
  const disabledErr = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'invoke', windowId: hwnd, snapshotId: snap1, elementId: disabledBtnId },
    }),
  );
  assert.equal(disabledErr.isError, true);
  assert.equal(disabledErr.data.code, 'ELEMENT_DISABLED', `Disabled button invoke should fail with ELEMENT_DISABLED: ${JSON.stringify(disabledErr.data)}`);
  assert.equal(disabledErr.data.retryable, true, 'ELEMENT_DISABLED must expose retryable: true in single-step errJson');

  const staleErr = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'invoke', windowId: hwnd, snapshotId: 'stale-snap-000', elementId: btnId },
    }),
  );
  assert.equal(staleErr.isError, true);
  assert.equal(staleErr.data.code, 'STALE_SNAPSHOT');
  assert.equal(staleErr.data.retryable, true, 'STALE_SNAPSHOT must expose retryable: true in single-step errJson');

  // Level 4 UIA actions (no focus stealing!)
  const setRes = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'set_value', windowId: hwnd, snapshotId: snap1, elementId: editId, value: 'Hello-Gemineko' },
    }),
  );
  assert.equal(setRes.isError, false);
  assert.equal(setRes.data.verified, true, 'set_value should auto-verify on native edit control');
  assert.equal(setRes.data.foregroundChanged, false, 'v0.8.3: set_value must never steal foreground focus');

  // Verify live overlay theme config + hot-reload via cua_guard(set_overlay)
  const themeRes = parseToolResult(
    await client.callTool({
      name: 'cua_guard',
      arguments: { action: 'set_overlay', color: 'pink', dotSize: 18, showRing: true, showBorder: true, showBadge: true },
    }),
  );
  assert.equal(themeRes.isError, false);
  assert.equal(themeRes.data.result.overlay.color, 'pink');
  assert.equal(themeRes.data.result.overlay.dotSize, 18);

  const chkRes = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'invoke', windowId: hwnd, snapshotId: snap1, elementId: checkId },
    }),
  );
  assert.equal(chkRes.isError, false);

  const btnRes = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'invoke', windowId: hwnd, snapshotId: snap1, elementId: btnId },
    }),
  );
  assert.equal(btnRes.isError, false);

  // Confirm visual overlay spawned lazily, carries configured theme, and supports hot-reload
  const overlayStatus = parseToolResult(await client.callTool({ name: 'cua_status', arguments: {} }));
  assert.equal(overlayStatus.data.overlay.available, true);
  assert.equal(overlayStatus.data.overlay.running, true, 'Overlay process should be running after desktop_act');
  assert.equal(overlayStatus.data.overlay.config.color, 'pink');

  const reloadOv = parseToolResult(
    await client.callTool({
      name: 'cua_guard',
      arguments: { action: 'set_overlay', color: 'blue', dotSize: 14, reload: true },
    }),
  );
  assert.equal(reloadOv.isError, false);
  assert.equal(reloadOv.data.result.live.reloaded, true, 'set_overlay(reload=true) should hot-reload overlay cleanly');

  // Verify v0.8.1 DWM Picture-in-Picture real-time preview (P0-1 click-through, P0-2 Z-order on 2nd action, P1-2 instant show, P1-4 minimize/restore, P1-6 resize, WDA screenshot, silent degrade)
  const probeWin32 = (scriptBody) => {
    const out = execFileSync(
      'powershell',
      ['-NoProfile', '-Command', scriptBody],
      { encoding: 'utf8', windowsHide: true },
    ).trim();
    return JSON.parse(out);
  };

  const fgBeforePip = probeWin32(
    "Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P1 { [DllImport(\"user32.dll\")] public static extern IntPtr GetForegroundWindow(); }'; ConvertTo-Json @{ fg = [P1]::GetForegroundWindow().ToInt64() }",
  ).fg;

  // Pass previewSmartHide:false for this foreground-fixture section so click-through/Z-order/collapse/snap assertions
  // run deterministically even when WinForms fixture holds foreground; smartHide=true is explicitly tested below.
  const enablePip = parseToolResult(
    await client.callTool({
      name: 'cua_guard',
      arguments: {
        action: 'set_overlay',
        preview: true,
        previewWidth: 460,
        previewHeight: 300,
        previewOpacity: 235,
        previewSmartHide: false,
      },
    }),
  );
  assert.equal(enablePip.isError, false);
  assert.equal(enablePip.data.result.overlay.preview, true, 'set_overlay(preview=true) should persist preview=true');
  assert.equal(enablePip.data.result.overlay.previewWidth, 460);
  assert.equal(enablePip.data.result.overlay.previewHeight, 300);
  assert.equal(enablePip.data.result.overlay.previewOpacity, 235);
  assert.equal(
    enablePip.data.result.live?.preview?.drew,
    true,
    `P1-2: set_overlay(preview=true) should immediately show PiP for lastTargetHwnd: ${JSON.stringify(enablePip.data.result)}`,
  );
  assert.equal(enablePip.data.result.live?.preview?.opacity, 235, 'Native ShowPreview should apply previewOpacity');

  const cardHwnd = Number(enablePip.data.result.live?.preview?.cardHwnd || 0);
  const headerHwnd = Number(enablePip.data.result.live?.preview?.headerHwnd || 0);
  const dotHwnd = Number(enablePip.data.result.live?.preview?.dotHwnd || 0);
  assert.ok(cardHwnd > 0 && headerHwnd > 0 && dotHwnd > 0, `Preview should report cardHwnd/headerHwnd/dotHwnd: ${JSON.stringify(enablePip.data.result)}`);

  // Two consecutive desktop_act calls on the same window -> verify P0-1 (stage HTTRANSPARENT, header HTCLIENT) and P0-2 (mini-dot above PiP card on 2nd action!)
  const pipAct1 = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { windowId: hwnd, action: 'mouse_move', x: 180, y: 120, useSystemInput: false },
    }),
  );
  assert.equal(pipAct1.isError, false);
  const pipAct2 = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { windowId: hwnd, action: 'click', x: 340, y: 20, useSystemInput: false },
    }),
  );
  assert.equal(pipAct2.isError, false);
  await new Promise((r) => setTimeout(r, 450));

  const pipInspect = probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class PipCheck {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  public static bool IsAbove(IntPtr a, IntPtr b) {
    IntPtr cur = a;
    int guard = 0;
    while (cur != IntPtr.Zero && guard++ < 500) {
      cur = GetWindow(cur, 2); // GW_HWNDNEXT (below cur)
      if (cur == b) return true;
    }
    return false;
  }
}
'@
$card = [IntPtr]${cardHwnd}
$hdr = [IntPtr]${headerHwnd}
$dot = [IntPtr]${dotHwnd}
$cardVis = [PipCheck]::IsWindowVisible($card)
$dotVis = [PipCheck]::IsWindowVisible($dot)
$r = New-Object PipCheck+RECT
[PipCheck]::GetWindowRect($card, [ref]$r) | Out-Null
$headerPt = New-Object PipCheck+POINT; $headerPt.X = [int](($r.L + $r.R) / 2); $headerPt.Y = [int]($r.T + 14)
$stagePt = New-Object PipCheck+POINT; $stagePt.X = [int](($r.L + $r.R) / 2); $stagePt.Y = [int](($r.T + $r.B) / 2 + 20)
$headerHit = [PipCheck]::WindowFromPoint($headerPt).ToInt64()
$stageHit = [PipCheck]::WindowFromPoint($stagePt).ToInt64()
$dotAboveCard = [PipCheck]::IsAbove($dot, $card)
$fgNow = [PipCheck]::GetForegroundWindow().ToInt64()
ConvertTo-Json @{
  card = $card.ToInt64(); header = $hdr.ToInt64(); dot = $dot.ToInt64();
  cardVis = $cardVis; dotVis = $dotVis;
  headerHit = $headerHit; headerHittable = ($headerHit -eq $hdr.ToInt64());
  stageHit = $stageHit; stagePassThrough = ($stageHit -ne $card.ToInt64() -and $stageHit -ne $hdr.ToInt64());
  dotAboveCard = $dotAboveCard; fgNow = $fgNow
}
`);
  assert.equal(pipInspect.cardVis, true, `PiP card should be visible after 2nd action: ${JSON.stringify(pipInspect)}`);
  assert.equal(pipInspect.dotVis, true, `P0-2: mini-dot should remain visible after 2nd action: ${JSON.stringify(pipInspect)}`);
  assert.equal(pipInspect.dotAboveCard, true, `P0-2: mini-dot layer must sit ABOVE PiP card in Z-order: ${JSON.stringify(pipInspect)}`);
  assert.equal(pipInspect.headerHittable, true, `P0-1: PiP header must remain hittable (HTCLIENT) for dragging/closing: ${JSON.stringify(pipInspect)}`);
  assert.equal(pipInspect.stagePassThrough, true, `P0-1: PiP stage center must pass clicks through (HTTRANSPARENT), not return card HWND: ${JSON.stringify(pipInspect)}`);
  assert.ok(
    ![cardHwnd, headerHwnd, dotHwnd].includes(pipInspect.fgNow),
    `PiP must never become foreground focus: fgNow=${pipInspect.fgNow}, card=${cardHwnd}, hdr=${headerHwnd}, dot=${dotHwnd}`,
  );

  // Verify v0.8.4 + v0.9.0 Persistent PiP & Hybrid Auto-Live:
  // 1) Minimizing source window keeps PiP VISIBLE on top of the user's screen (using DWM's retained surface).
  // 2) Running a mutating desktop_act on that minimized window automatically restores it behind foreground (HWND_BOTTOM) with zero focus steal!
  const minRes = parseToolResult(
    await client.callTool({ name: 'desktop_act', arguments: { windowId: hwnd, action: 'window_minimize' } }),
  );
  assert.equal(minRes.isError, false);
  await new Promise((r) => setTimeout(r, 450));
  const minCheck = probeWin32(
    `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P2 { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h); }'; ConvertTo-Json @{ cardVis = [P2]::IsWindowVisible([IntPtr]${cardHwnd}); hdrVis = [P2]::IsWindowVisible([IntPtr]${headerHwnd}); dotVis = [P2]::IsWindowVisible([IntPtr]${dotHwnd}); iconic = [P2]::IsIconic([IntPtr]${Number(hwnd)}) }`,
  );
  assert.equal(minCheck.iconic, true, 'Fixture window should be minimized');
  assert.equal(minCheck.cardVis, true, `v0.8.4: PiP card must stay visible when source window is minimized: ${JSON.stringify(minCheck)}`);
  assert.equal(minCheck.hdrVis, true, `v0.8.4: PiP header must stay visible when source window is minimized: ${JSON.stringify(minCheck)}`);
  assert.equal(minCheck.dotVis, false, `v0.8.4: Stale mini-dot should hide while source window is minimized: ${JSON.stringify(minCheck)}`);

  // v0.9.0 Q3 Hybrid Auto-Live: acting on the minimized window auto-restores it to HWND_BOTTOM without stealing focus!
  const autoLiveAct = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { windowId: hwnd, action: 'mouse_move', x: 182, y: 121, useSystemInput: false },
    }),
  );
  assert.equal(autoLiveAct.isError, false);
  assert.equal(
    autoLiveAct.data.autoUnminimizedToBackground,
    true,
    `v0.9.0: Acting on minimized window should report autoUnminimizedToBackground=true: ${JSON.stringify(autoLiveAct.data)}`,
  );
  assert.equal(autoLiveAct.data.foregroundChanged, false, 'v0.9.0: Auto-unminimize during desktop_act must not steal focus');
  await new Promise((r) => setTimeout(r, 400));
  const restoreCheck = probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class P2b {
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
  public static bool IsBelow(IntPtr target, IntPtr above) {
    IntPtr cur = above;
    for (int i = 0; i < 500 && cur != IntPtr.Zero; i++) {
      cur = GetWindow(cur, 2);
      if (cur == target) return true;
    }
    return false;
  }
}
'@
$fg = [P2b]::GetForegroundWindow().ToInt64()
$belowFg = ($fg -eq ${Number(hwnd)}) -or [P2b]::IsBelow([IntPtr]${Number(hwnd)}, [IntPtr]$fg)
ConvertTo-Json @{ vis = [P2b]::IsWindowVisible([IntPtr]${cardHwnd}); iconic = [P2b]::IsIconic([IntPtr]${Number(hwnd)}); fg = $fg; belowFg = $belowFg }
`);
  assert.equal(restoreCheck.iconic, false, 'v0.9.0: Auto-unminimize should clear IsIconic');
  assert.equal(restoreCheck.vis, true, 'v0.9.0: PiP should stay visible and live after auto-unminimize');
  assert.equal(restoreCheck.belowFg, true, `v0.9.0: Auto-unminimize must keep restored window behind foreground (HWND_BOTTOM), got ${JSON.stringify(restoreCheck)}`);

  // v0.9.0 Q4: Verify double-click header collapse/expand + S/M/L resize + drag-snap persistence to policy.json!
  const collapseRes = parseToolResult(
    await client.callTool({
      name: 'cua_guard',
      arguments: { action: 'set_overlay', previewCollapsed: true },
    }),
  );
  assert.equal(collapseRes.isError, false);
  assert.equal(collapseRes.data.result.overlay.previewCollapsed, true);
  assert.ok(
    collapseRes.data.result.live?.preview?.dest?.visibleH > 0
      && collapseRes.data.result.live.preview.dest.visibleH < collapseRes.data.result.live.preview.dest.h,
    `v0.9.1: Collapsed PiP dest.visibleH must report actual header height (< dest.h): ${JSON.stringify(collapseRes.data.result.live?.preview?.dest)}`,
  );
  await new Promise((r) => setTimeout(r, 150));
  const collapsedCheck = probeWin32(
    `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class PCol { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ cardVis = [PCol]::IsWindowVisible([IntPtr]${cardHwnd}); hdrVis = [PCol]::IsWindowVisible([IntPtr]${headerHwnd}) }`,
  );
  assert.equal(collapsedCheck.cardVis, false, `v0.9.0: Collapsed PiP must hide thumbnail stage: ${JSON.stringify(collapsedCheck)}`);
  assert.equal(collapsedCheck.hdrVis, true, `v0.9.0: Collapsed PiP must keep compact header bar visible: ${JSON.stringify(collapsedCheck)}`);

  // Double-click header left area to expand back & persist previewCollapsed=false via preview_state event!
  const dblClickExpand = probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class DblHdr {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
'@
[DblHdr]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$card = [IntPtr]${cardHwnd}
$hdr = [IntPtr]${headerHwnd}
$r = New-Object DblHdr+RECT
[DblHdr]::GetWindowRect($hdr, [ref]$r) | Out-Null
$dpi = [DblHdr]::GetDpiForWindow($hdr)
$scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
$cx = [int]($r.L + [Math]::Round(70 * $scale))
$cy = [int](($r.T + $r.B) / 2)
$hp = New-Object DblHdr+POINT; $hp.X = $cx; $hp.Y = $cy
$hitHwnd = [DblHdr]::WindowFromPoint($hp).ToInt64()
$orig = New-Object DblHdr+POINT
[DblHdr]::GetCursorPos([ref]$orig) | Out-Null
[DblHdr]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 15
[DblHdr]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 12; [DblHdr]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 30
[DblHdr]::SetCursorPos($cx, $cy) | Out-Null
[DblHdr]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 12; [DblHdr]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 30
[DblHdr]::SetCursorPos($orig.X, $orig.Y) | Out-Null
Start-Sleep -Milliseconds 180
ConvertTo-Json @{ cx = $cx; cy = $cy; rect = @($r.L, $r.T, $r.R, $r.B); hitHwnd = $hitHwnd; hdr = $hdr.ToInt64(); cardVis = [DblHdr]::IsWindowVisible($card); hdrVis = [DblHdr]::IsWindowVisible($hdr) }
`);
  assert.equal(dblClickExpand.cardVis, true, `v0.9.0: Double-clicking collapsed header must expand PiP stage: ${JSON.stringify(dblClickExpand)}`);
  assert.equal(dblClickExpand.hdrVis, true, 'v0.9.0: Header must stay visible after expand');
  const policyAfterExpand = JSON.parse(fs.readFileSync(path.join(tempDataDir, 'policy.json'), 'utf8'));
  assert.equal(policyAfterExpand.overlay.previewCollapsed, false, 'v0.9.0: Double-click expand must persist previewCollapsed=false in policy.json');

  // Click S/M/L preset button on header (460x300 is preset M -> clicking cycles to L = 720x470 and persists!)
  const clickSizeBtn = probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class SizeBtnClick {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
'@
[SizeBtnClick]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$hdr = [IntPtr]${headerHwnd}
$r0 = New-Object SizeBtnClick+RECT
[SizeBtnClick]::GetWindowRect($hdr, [ref]$r0) | Out-Null
$dpi = [SizeBtnClick]::GetDpiForWindow($hdr)
$scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
$cx = [int]($r0.R - [Math]::Round(88.5 * $scale))
$cy = [int](($r0.T + $r0.B) / 2)
$orig = New-Object SizeBtnClick+POINT
[SizeBtnClick]::GetCursorPos([ref]$orig) | Out-Null
[SizeBtnClick]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 15
[SizeBtnClick]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 12; [SizeBtnClick]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 30
[SizeBtnClick]::SetCursorPos($orig.X, $orig.Y) | Out-Null
Start-Sleep -Milliseconds 180
$r1 = New-Object SizeBtnClick+RECT
[SizeBtnClick]::GetWindowRect($hdr, [ref]$r1) | Out-Null
ConvertTo-Json @{ beforeW = ($r0.R - $r0.L); afterW = ($r1.R - $r1.L) }
`);
  assert.equal(clickSizeBtn.afterW, 720, `v0.9.0: Clicking M size button must cycle to L (720px): ${JSON.stringify(clickSizeBtn)}`);
  const policyAfterResize = JSON.parse(fs.readFileSync(path.join(tempDataDir, 'policy.json'), 'utf8'));
  assert.equal(policyAfterResize.overlay.previewWidth, 720, 'v0.9.0: S/M/L click must persist previewWidth=720 in policy.json');
  assert.equal(policyAfterResize.overlay.previewHeight, 470, 'v0.9.0: S/M/L click must persist previewHeight=470 in policy.json');
  // Restore compact test size before drag-snap check
  await client.callTool({ name: 'cua_guard', arguments: { action: 'set_overlay', previewWidth: 460, previewHeight: 300 } });
  await new Promise((r) => setTimeout(r, 120));

  // Drag header near top-left corner to verify edge snap + previewX/previewY persistence!
  const dragSnapProbe = probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class DragSnap {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
'@
[DragSnap]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$hdr = [IntPtr]${headerHwnd}
$r0 = New-Object DragSnap+RECT
[DragSnap]::GetWindowRect($hdr, [ref]$r0) | Out-Null
$dpi = [DragSnap]::GetDpiForWindow($hdr)
$scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
$startX = [int]($r0.L + [Math]::Round(70 * $scale))
$startY = [int](($r0.T + $r0.B) / 2)
# Drag so window top-left lands around (24, 24) — within SnapThresholdPx=28 of EdgeGapPx=16!
$endX = $startX - ($r0.L - 24)
$endY = $startY - ($r0.T - 24)
$orig = New-Object DragSnap+POINT
[DragSnap]::GetCursorPos([ref]$orig) | Out-Null
[DragSnap]::SetCursorPos($startX, $startY) | Out-Null
Start-Sleep -Milliseconds 15
[DragSnap]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 25
[DragSnap]::SetCursorPos($endX, $endY) | Out-Null
Start-Sleep -Milliseconds 25
[DragSnap]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 25
[DragSnap]::SetCursorPos($orig.X, $orig.Y) | Out-Null
Start-Sleep -Milliseconds 180
$r1 = New-Object DragSnap+RECT
[DragSnap]::GetWindowRect($hdr, [ref]$r1) | Out-Null
ConvertTo-Json @{ beforeL = $r0.L; beforeT = $r0.T; afterL = $r1.L; afterT = $r1.T }
`);
  assert.equal(dragSnapProbe.afterL, 16, `v0.9.0: Dragging near left edge must snap to EdgeGapPx=16: ${JSON.stringify(dragSnapProbe)}`);
  assert.equal(dragSnapProbe.afterT, 16, `v0.9.0: Dragging near top edge must snap to EdgeGapPx=16: ${JSON.stringify(dragSnapProbe)}`);
  const policyAfterDrag = JSON.parse(fs.readFileSync(path.join(tempDataDir, 'policy.json'), 'utf8'));
  assert.equal(policyAfterDrag.overlay.previewX, 16, 'v0.9.0: Drag-snap must persist previewX=16 in policy.json');
  assert.equal(policyAfterDrag.overlay.previewY, 16, 'v0.9.0: Drag-snap must persist previewY=16 in policy.json');
  // Reset saved position back to default bottom-right coordinates using schema-safe resetPreviewPosition
  await client.callTool({ name: 'cua_guard', arguments: { action: 'set_overlay', resetPreviewPosition: true } });
  const policyAfterReset = JSON.parse(fs.readFileSync(path.join(tempDataDir, 'policy.json'), 'utf8'));
  assert.equal(policyAfterReset.overlay.previewX, null, 'v0.9.0: resetPreviewPosition must clear previewX to null');
  assert.equal(policyAfterReset.overlay.previewY, null, 'v0.9.0: resetPreviewPosition must clear previewY to null');
  await new Promise((r) => setTimeout(r, 150));

  // R1 E2E: Real click on PiP × close button -> next desktop_act on SAME hwnd & size must observe userClosed & persist preview=false -> set_overlay(preview=true) reopens immediately!
  const clickCloseProbe = probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class CloseBtnClick {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
}
'@
[CloseBtnClick]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$card = [IntPtr]${cardHwnd}
$hdr = [IntPtr]${headerHwnd}
$dot = [IntPtr]${dotHwnd}
$r = New-Object CloseBtnClick+RECT
[CloseBtnClick]::GetWindowRect($hdr, [ref]$r) | Out-Null
$dpi = [CloseBtnClick]::GetDpiForWindow($hdr)
$scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
$cx = [int]($r.R - [Math]::Round(18.5 * $scale))
$cy = [int](($r.T + $r.B) / 2)
$hitPt = New-Object CloseBtnClick+POINT; $hitPt.X = $cx; $hitPt.Y = $cy
$hitHwnd = [CloseBtnClick]::WindowFromPoint($hitPt).ToInt64()
$fgBeforeClick = [CloseBtnClick]::GetForegroundWindow().ToInt64()
$orig = New-Object CloseBtnClick+POINT
[CloseBtnClick]::GetCursorPos([ref]$orig) | Out-Null
[CloseBtnClick]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 15
[CloseBtnClick]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 15
[CloseBtnClick]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 30
[CloseBtnClick]::SetCursorPos($orig.X, $orig.Y) | Out-Null
Start-Sleep -Milliseconds 150
ConvertTo-Json @{
  cx = $cx; cy = $cy; rect = @($r.L, $r.T, $r.R, $r.B); hitHwnd = $hitHwnd; hdr = $hdr.ToInt64();
  cardVis = [CloseBtnClick]::IsWindowVisible($card);
  hdrVis = [CloseBtnClick]::IsWindowVisible($hdr);
  dotVis = [CloseBtnClick]::IsWindowVisible($dot);
  fgBeforeClick = $fgBeforeClick;
  fgNow = [CloseBtnClick]::GetForegroundWindow().ToInt64()
}
`);
  assert.equal(clickCloseProbe.cardVis, false, `Clicking × must hide PiP card: ${JSON.stringify(clickCloseProbe)}`);
  assert.equal(clickCloseProbe.hdrVis, false, `Clicking × must hide PiP header: ${JSON.stringify(clickCloseProbe)}`);
  assert.equal(clickCloseProbe.dotVis, false, `Clicking × must hide PiP mini-dot: ${JSON.stringify(clickCloseProbe)}`);
  assert.equal(clickCloseProbe.fgNow, clickCloseProbe.fgBeforeClick, 'Clicking × must not steal foreground focus');

  // R1 / v0.9.3 E2E: Real click on PiP × close button -> next immediate desktop_act in the SAME burst stays muted
  // WITHOUT permanently disabling overlay.preview in policy.json -> set_overlay(preview=true) reopens immediately!
  const afterCloseAct = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { windowId: hwnd, action: 'mouse_move', x: 185, y: 122, useSystemInput: false },
    }),
  );
  assert.equal(afterCloseAct.isError, false);
  const visStillHiddenInBurst = probeWin32(
    `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P2b { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ vis = [P2b]::IsWindowVisible([IntPtr]${cardHwnd}) }`,
  ).vis;
  assert.equal(visStillHiddenInBurst, false, 'v0.9.3: Clicking × must keep PiP muted for the remainder of the current burst');
  const guardAfterClose = parseToolResult(
    await client.callTool({ name: 'cua_guard', arguments: { action: 'status' } }),
  );
  assert.equal(
    guardAfterClose.data.result.overlay.preview,
    true,
    `v0.9.3: Clicking × must NOT permanently set overlay.preview=false: ${JSON.stringify(guardAfterClose.data.result.overlay)}`,
  );
  const persistedPolicy = JSON.parse(fs.readFileSync(path.join(tempDataDir, 'policy.json'), 'utf8'));
  assert.equal(persistedPolicy.overlay.preview, true, 'v0.9.3: policy.json must keep preview=true after burst-only × dismiss');

  // Re-enabling via set_overlay(preview=true) must immediately clear userClosed and reopen PiP!
  const reopenPip = parseToolResult(
    await client.callTool({
      name: 'cua_guard',
      arguments: { action: 'set_overlay', preview: true },
    }),
  );
  assert.equal(reopenPip.isError, false);
  assert.equal(reopenPip.data.result.overlay.preview, true);
  assert.equal(reopenPip.data.result.live?.preview?.drew, true, 'R1: set_overlay(preview=true) must reopen PiP immediately after ×');
  const visAfterReopen = probeWin32(
    `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P2c { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ vis = [P2c]::IsWindowVisible([IntPtr]${cardHwnd}) }`,
  ).vis;
  assert.equal(visAfterReopen, true, 'R1: PiP card must be visible immediately after set_overlay(preview=true)');

  // R4 E2E: WDA_EXCLUDEFROMCAPTURE proof (CopyFromScreen on tri-color source thumbnail must NOT show tri-color bands by default, MUST show them under --capture!)
  // Also verifies R6 (ShowPreview on minimized target suspends and auto-restores) + direct RPC + silent degrade.
  const triColorProc = spawn(
    'powershell.exe',
    [
      '-NoProfile',
      '-NonInteractive',
      '-STA',
      '-Command',
      `
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.Text = 'AgyCuaTriColorSource'
$f.FormBorderStyle = 'None'
$f.Size = New-Object System.Drawing.Size(360, 210)
$f.StartPosition = 'Manual'
$f.Location = New-Object System.Drawing.Point(60, 60)
$f.ShowInTaskbar = $false
$f.Add_Paint({
  param($s, $e)
  $w = [int]($s.ClientSize.Width / 3)
  $h = $s.ClientSize.Height
  $b1 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 51, 51))
  $b2 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(51, 204, 51))
  $b3 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 153, 0))
  $e.Graphics.FillRectangle($b1, 0, 0, $w, $h)
  $e.Graphics.FillRectangle($b2, $w, 0, $w, $h)
  $e.Graphics.FillRectangle($b3, 2 * $w, 0, $s.ClientSize.Width - 2 * $w, $h)
  $b1.Dispose(); $b2.Dispose(); $b3.Dispose()
})
$f.Add_Shown({
  [Console]::Out.WriteLine('TRI:' + $f.Handle.ToInt64())
  [Console]::Out.Flush()
})
[System.Windows.Forms.Application]::Run($f)
`,
    ],
    { stdio: ['ignore', 'pipe', 'pipe'], windowsHide: false },
  );
  const triHwnd = await new Promise((resolve, reject) => {
    const t = setTimeout(() => reject(new Error('Tri-color fixture timed out')), 10000);
    let buf = '';
    triColorProc.stdout.on('data', (c) => {
      buf += c.toString('utf8');
      const m = buf.match(/TRI:(\d+)/);
      if (m) {
        clearTimeout(t);
        resolve(Number(m[1]));
      }
    });
  });

  const sampleTriBands = (dest) => {
    const tw = dest.thumbRight - dest.thumbLeft;
    const th = dest.thumbBottom - dest.thumbTop;
    const x1 = Math.round(dest.x + dest.thumbLeft + tw * 0.16);
    const x2 = Math.round(dest.x + dest.thumbLeft + tw * 0.5);
    const x3 = Math.round(dest.x + dest.thumbLeft + tw * 0.84);
    const cy = Math.round(dest.y + dest.thumbTop + th * 0.5);
    return probeWin32(`
Add-Type -AssemblyName System.Drawing
$pts = @(@(${x1},${cy}), @(${x2},${cy}), @(${x3},${cy}))
$res = @()
foreach ($pt in $pts) {
  $bmp = New-Object System.Drawing.Bitmap(1, 1)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($pt[0], $pt[1], 0, 0, (New-Object System.Drawing.Size(1, 1)))
  $px = $bmp.GetPixel(0, 0)
  $g.Dispose(); $bmp.Dispose()
  $res += @{ r = [int]$px.R; g = [int]$px.G; b = [int]$px.B }
}
$isRed = ($res[0].r -gt 190 -and $res[0].g -lt 100 -and $res[0].b -lt 100)
$isGreen = ($res[1].g -gt 160 -and $res[1].r -lt 100 -and $res[1].b -lt 100)
$isOrange = ($res[2].r -gt 190 -and $res[2].g -gt 100 -and $res[2].g -lt 200 -and $res[2].b -lt 80)
ConvertTo-Json @{ samples = $res; matches = ([int]$isRed + [int]$isGreen + [int]$isOrange) }
`);
  };

  // Hide MCP server's PiP first so only our test overlay sits at the sampled rect
  await client.callTool({ name: 'cua_guard', arguments: { action: 'set_overlay', preview: false } });
  await new Promise((r) => setTimeout(r, 150));

  const wdaOverlay = new PointerOverlay({ exePath: path.join(PLUGIN_ROOT, 'dist', 'bin', 'agy-cua-pointer.exe') });
  const capOverlay = new PointerOverlay({
    exePath: path.join(PLUGIN_ROOT, 'dist', 'bin', 'agy-cua-pointer.exe'),
    capturable: true,
  });
  try {
    await new Promise((r) => setTimeout(r, 200));
    // N2 E2E: Lazy PreviewWindow construction — before first preview call, 0 "agy-cua preview*" HWNDs exist for this overlay PID!
    assert.equal(await wdaOverlay.start(), true, 'wdaOverlay should start cleanly');
    const ovPid = wdaOverlay.proc?.pid || 0;
    assert.ok(ovPid > 0, 'wdaOverlay should have a live PID');
    const countPreviewWindowsForPid = (targetPid) =>
      probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public class LazyCheck {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
  public static int CountPreview(uint targetPid) {
    int c = 0;
    EnumWindows((h, l) => {
      uint pid;
      GetWindowThreadProcessId(h, out pid);
      if (pid != targetPid) return true;
      var sb = new StringBuilder(128);
      GetWindowText(h, sb, sb.Capacity);
      if (sb.ToString().StartsWith("agy-cua preview", StringComparison.OrdinalIgnoreCase)) c++;
      return true;
    }, IntPtr.Zero);
    return c;
  }
}
'@
ConvertTo-Json @{ count = [LazyCheck]::CountPreview([uint32]${targetPid}) }
`).count;
    assert.equal(
      countPreviewWindowsForPid(ovPid),
      0,
      'N2: Fresh agy-cua-pointer.exe must construct 0 preview windows before first preview request (lazy init)',
    );

    const wdaRes = await wdaOverlay.preview({ hwnd: triHwnd, width: 420, height: 280, smartHide: false, force: true });
    assert.ok(
      countPreviewWindowsForPid(ovPid) >= 2,
      'N2: After first preview request, preview windows should be lazily constructed',
    );
    assert.equal(wdaRes.drew, true, `DWM WDA preview should succeed: ${JSON.stringify(wdaRes)}`);
    assert.equal(wdaRes.hr, 0, `DWM preview hr should be 0: ${JSON.stringify(wdaRes)}`);
    assert.ok(wdaRes.source && wdaRes.source.w > 100 && wdaRes.source.h > 100, `DWM source size missing: ${JSON.stringify(wdaRes)}`);
    await new Promise((r) => setTimeout(r, 220));
    const wdaSample = sampleTriBands(wdaRes.dest);
    assert.ok(
      wdaSample.matches < 3,
      `R4: Default WDA PiP must be excluded from CopyFromScreen (no tri-color bands), got: ${JSON.stringify(wdaSample)}`,
    );
    const clrWda = await wdaOverlay.previewClear();
    assert.equal(clrWda.cleared, true, 'previewClear should clear cleanly');

    // Positive control (--capture): same tri-color source & rect MUST render all 3 bands in CopyFromScreen
    const capRes = await capOverlay.preview({
      hwnd: triHwnd,
      x: wdaRes.dest.x,
      y: wdaRes.dest.y,
      width: 420,
      height: 280,
      smartHide: false,
      force: true,
    });
    assert.equal(capRes.drew, true, `Capturable DWM preview should succeed: ${JSON.stringify(capRes)}`);
    await new Promise((r) => setTimeout(r, 250));
    const capSample = sampleTriBands(capRes.dest);
    assert.equal(
      capSample.matches,
      3,
      `R4 positive control: --capture PiP must render all 3 tri-color bands, got: ${JSON.stringify(capSample)}`,
    );
    // v0.9.0 Q2 Smart Foreground Hide: targeting current foreground window with smartHide=true MUST auto-hide without stealing focus!
    const fgForSmartHide = probeWin32(
      "Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class PfgSh { [DllImport(\"user32.dll\")] public static extern IntPtr GetForegroundWindow(); }'; ConvertTo-Json @{ fg = [PfgSh]::GetForegroundWindow().ToInt64() }",
    ).fg;
    if (fgForSmartHide > 0) {
      const shHiddenRes = await wdaOverlay.preview({ hwnd: fgForSmartHide, width: 360, height: 240, smartHide: true, force: true });
      assert.equal(shHiddenRes.drew, true, `v0.9.0 smartHide preview should arm cleanly: ${JSON.stringify(shHiddenRes)}`);
      assert.equal(shHiddenRes.hiddenForForeground, true, `v0.9.0 smartHide must report hiddenForForeground=true when target is foreground: ${JSON.stringify(shHiddenRes)}`);
      const shVis = probeWin32(
        `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class PshV { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ cardVis = [PshV]::IsWindowVisible([IntPtr]${Number(shHiddenRes.cardHwnd)}); hdrVis = [PshV]::IsWindowVisible([IntPtr]${Number(shHiddenRes.headerHwnd)}) }`,
      );
      assert.equal(shVis.cardVis, false, `v0.9.0 smartHide must hide card when target is foreground: ${JSON.stringify(shVis)}`);
      assert.equal(shVis.hdrVis, false, `v0.9.0 smartHide must hide header when target is foreground: ${JSON.stringify(shVis)}`);
      // Switching smartHide=false on the exact same foreground window must immediately show the PiP card!
      const shShownRes = await wdaOverlay.preview({ hwnd: fgForSmartHide, width: 360, height: 240, smartHide: false, force: true });
      assert.equal(shShownRes.hiddenForForeground, false, `v0.9.0 smartHide=false must show PiP even for foreground target: ${JSON.stringify(shShownRes)}`);
      const shVis2 = probeWin32(
        `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class PshV2 { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ cardVis = [PshV2]::IsWindowVisible([IntPtr]${Number(shShownRes.cardHwnd)}) }`,
      );
      assert.equal(shVis2.cardVis, true, 'v0.9.0 smartHide=false must make card visible');
      await wdaOverlay.previewClear();
    }
    // v0.8.4: Even after minimizing triHwnd, --capture PiP MUST stay visible and retain all 3 tri-color bands via DWM!
    probeWin32(
      `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class MinTri { [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c); }'; [MinTri]::ShowWindow([IntPtr]${triHwnd}, 6) | Out-Null; ConvertTo-Json @{ ok = $true }`,
    );
    await new Promise((r) => setTimeout(r, 350));
    const capMinSample = sampleTriBands(capRes.dest);
    assert.equal(
      capMinSample.matches,
      3,
      `v0.8.4: Minimized source PiP must keep rendering all 3 tri-color bands, got: ${JSON.stringify(capMinSample)}`,
    );
    await capOverlay.previewClear();

    // v0.8.4: ShowPreview on ALREADY minimized window succeeds directly (drew=true, minimized=true);
    // truly hidden window (SW_HIDE, e.g. closed to tray) suspends and auto-restores via watchTimer when shown again!
    await client.callTool({ name: 'desktop_act', arguments: { windowId: hwnd, action: 'window_minimize' } });
    await new Promise((r) => setTimeout(r, 200));
    const minDirectRes = await wdaOverlay.preview({ hwnd: Number(hwnd), width: 420, height: 280, force: true });
    assert.equal(minDirectRes.drew, true, `v0.8.4: ShowPreview on already-minimized window must still render PiP: ${JSON.stringify(minDirectRes)}`);
    assert.equal(minDirectRes.minimized, true, `v0.8.4: ShowPreview on minimized window should report minimized=true: ${JSON.stringify(minDirectRes)}`);
    await wdaOverlay.previewClear();

    // Hide window (SW_HIDE) -> suspend -> show again (SW_SHOWNOACTIVATE + HWND_BOTTOM) -> watchTimer auto-restores!
    probeWin32(
      `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class HideWin { [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c); }'; [HideWin]::ShowWindow([IntPtr]${Number(hwnd)}, 0) | Out-Null; ConvertTo-Json @{ ok = $true }`,
    );
    await new Promise((r) => setTimeout(r, 150));
    const suspRes = await wdaOverlay.preview({ hwnd: Number(hwnd), width: 420, height: 280, force: true });
    assert.equal(suspRes.drew, false);
    assert.equal(suspRes.suspended, true, `R6: ShowPreview on hidden window should suspend instead of clearing: ${JSON.stringify(suspRes)}`);
    await client.callTool({ name: 'desktop_act', arguments: { windowId: hwnd, action: 'window_show' } });
    await new Promise((r) => setTimeout(r, 500));
    const visAutoRestored = probeWin32(
      `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P2d { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ vis = [P2d]::IsWindowVisible([IntPtr]${Number(wdaRes.cardHwnd)}) }`,
    ).vis;
    assert.equal(visAutoRestored, true, 'R6: Suspended PiP card must auto-restore via watchTimer when hidden window returns');
    await wdaOverlay.previewClear();
  } finally {
    try { triColorProc.kill(); } catch {}
    await wdaOverlay.dispose();
    await capOverlay.dispose();
  }

  const missingOverlay = new PointerOverlay({ exePath: path.join(PLUGIN_ROOT, 'dist', 'bin', 'does-not-exist-pointer.exe') });
  const missingRes = await missingOverlay.preview({ hwnd: Number(hwnd) });
  assert.equal(missingRes.drew, false, 'Missing overlay exe must silently degrade to { drew: false }');

  // Re-verify set_overlay(preview=false) hides cleanly
  await client.callTool({ name: 'cua_guard', arguments: { action: 'set_overlay', preview: true } });
  const disablePip = parseToolResult(
    await client.callTool({
      name: 'cua_guard',
      arguments: { action: 'set_overlay', preview: false },
    }),
  );
  assert.equal(disablePip.isError, false);
  assert.equal(disablePip.data.result.overlay.preview, false);
  assert.equal(disablePip.data.result.live.previewCleared, true, 'set_overlay(preview=false) should clear active PiP');
  await new Promise((r) => setTimeout(r, 150));
  const visAfterDisable = probeWin32(
    `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P3 { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ vis = [P3]::IsWindowVisible([IntPtr]${cardHwnd}) }`,
  ).vis;
  assert.equal(visAfterDisable, false, 'set_overlay(preview=false) must actually hide the PiP window');
  const policyAfterDisable = JSON.parse(fs.readFileSync(path.join(tempDataDir, 'policy.json'), 'utf8'));
  assert.equal(policyAfterDisable.overlay.preview, false, 'Explicit set_overlay(preview=false) must persist preview=false in policy.json');

  // v0.9.4 E2E: Exact turn-lifecycle PiP (auto-open on desktop_observe/act, stays open across pauses,
  // closes IMMEDIATELY when hooks/stop-preview.mjs Stop hook runs, burst-only × resets cleanly on Stop!)
  const stopHookScript = path.join(PLUGIN_ROOT, 'hooks', 'stop-preview.mjs');
  const hooksManifest = JSON.parse(fs.readFileSync(path.join(PLUGIN_ROOT, 'hooks.json'), 'utf8'));
  assert.ok(Array.isArray(hooksManifest['agy-computer-use']?.Stop) && hooksManifest['agy-computer-use'].Stop.length >= 1, 'v0.9.4: hooks.json must register Stop hook');

  const runStopHookCmd = (dataDir, reason = 'NO_TOOL_CALL') => {
    const out = execFileSync(process.execPath, [stopHookScript], {
      cwd: PLUGIN_ROOT,
      env: { ...process.env, PLUGIN_DATA: dataDir },
      input: JSON.stringify({ hookEventName: 'Stop', terminationReason: reason, conversationId: 'e2e-stop-test' }),
      encoding: 'utf8',
      windowsHide: true,
    }).trim();
    assert.equal(out, '{}', `v0.9.4: Stop hook must emit {} on stdout, got: ${out}`);
  };

  const stopDataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'agy-cua-stop-pip-'));
  const stopTransport = new StdioClientTransport({
    command: process.execPath,
    args: [SERVER_PATH],
    env: {
      ...process.env,
      AGY_CUA_DATA_DIR: stopDataDir,
      AGY_CUA_TEST_MODE: '1',
    },
  });
  const stopClient = new Client({ name: 'agy-cua-stop-e2e', version: PLUGIN_META.version }, { capabilities: {} });
  try {
    await stopClient.connect(stopTransport);
    await stopClient.callTool({ name: 'cua_guard', arguments: { action: 'grant_app', app: 'powershell', scope: 'session' } });
    // Disable smartHide before any window action (lastTargetHwnd=0 -> preview not open yet, preview stays default true)
    const stopCfgRes = parseToolResult(
      await stopClient.callTool({ name: 'cua_guard', arguments: { action: 'set_overlay', previewSmartHide: false, previewWidth: 380, previewHeight: 240 } }),
    );
    assert.equal(stopCfgRes.data.result.overlay.preview, true, 'v0.9.4: fresh policy must keep preview=true');
    const stBeforeUse = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stBeforeUse.data.overlay.previewActive, false, 'v0.9.4: PiP must stay closed before any window is targeted');
    assert.equal(stBeforeUse.data.overlay.previewAutoCloseMs, 0);
    assert.equal(stBeforeUse.data.overlay.previewCloseMode, 'stop-hook');

    // 1) desktop_observe automatically opens PiP without calling set_overlay(preview=true)
    const obsAutoOpen = parseToolResult(
      await stopClient.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree', filter: 'Apply Now' } }),
    );
    assert.equal(obsAutoOpen.isError, false);
    const stAfterObs = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stAfterObs.data.overlay.previewActive, true, 'v0.9.4: desktop_observe must auto-open PiP');
    assert.equal(fs.existsSync(path.join(stopDataDir, '.preview-session.json')), true, 'v0.9.4: active PiP must write .preview-session.json marker');

    // Fetch live card/header hwnds via harmless size refresh
    const stopGeo = parseToolResult(
      await stopClient.callTool({ name: 'cua_guard', arguments: { action: 'set_overlay', previewWidth: 380, previewHeight: 240 } }),
    );
    const stopCardHwnd = Number(stopGeo.data.result.live?.preview?.cardHwnd || 0);
    const stopHeaderHwnd = Number(stopGeo.data.result.live?.preview?.headerHwnd || 0);
    assert.ok(stopCardHwnd > 0 && stopHeaderHwnd > 0, `v0.9.4: expected live PiP hwnds: ${JSON.stringify(stopGeo.data.result)}`);

    // 2) Stays open while turn is still running (no premature timer closing it)
    await new Promise((r) => setTimeout(r, 450));
    const stStillOpen = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stStillOpen.data.overlay.previewActive, true, 'v0.9.4: PiP must stay open until Stop hook fires');

    // 3) Stop hook fires at turn end -> PiP closes IMMEDIATELY (<300ms)!
    runStopHookCmd(stopDataDir, 'NO_TOOL_CALL');
    await new Promise((r) => setTimeout(r, 250));
    const stAfterStop = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stAfterStop.data.overlay.previewActive, false, 'v0.9.4: Stop hook must immediately close PiP');
    assert.equal(fs.existsSync(path.join(stopDataDir, '.preview-session.json')), false, 'v0.9.4: Stop hook cleanup must remove .preview-session.json');
    const visAfterStop = probeWin32(
      `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P3s1 { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ vis = [P3s1]::IsWindowVisible([IntPtr]${stopCardHwnd}) }`,
    ).vis;
    assert.equal(visAfterStop, false, 'v0.9.4: PiP card must be physically hidden immediately after Stop hook');

    // 4) Next turn desktop_act automatically reopens PiP
    const actReopen = parseToolResult(
      await stopClient.callTool({ name: 'desktop_act', arguments: { windowId: hwnd, action: 'mouse_move', x: 170, y: 120, useSystemInput: false } }),
    );
    assert.equal(actReopen.isError, false);
    const stAfterReopen = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stAfterReopen.data.overlay.previewActive, true, 'v0.9.4: desktop_act on next turn must auto-reopen PiP');

    // 5) Click × mid-turn -> stays muted within THIS turn, keeps policy.json preview=true -> Stop hook resets -> next turn auto-reopens!
    const stopCloseClick = probeWin32(`
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class StopCloseClick {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
}
'@
[StopCloseClick]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$card = [IntPtr]${stopCardHwnd}; $hdr = [IntPtr]${stopHeaderHwnd}
$r = New-Object StopCloseClick+RECT; [StopCloseClick]::GetWindowRect($hdr, [ref]$r) | Out-Null
$dpi = [StopCloseClick]::GetDpiForWindow($hdr); $scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
$cx = [int]($r.R - [Math]::Round(18.5 * $scale)); $cy = [int](($r.T + $r.B) / 2)
$orig = New-Object StopCloseClick+POINT; [StopCloseClick]::GetCursorPos([ref]$orig) | Out-Null
[StopCloseClick]::SetCursorPos($cx, $cy) | Out-Null; Start-Sleep -Milliseconds 15
[StopCloseClick]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 15
[StopCloseClick]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 30
[StopCloseClick]::SetCursorPos($orig.X, $orig.Y) | Out-Null; Start-Sleep -Milliseconds 120
ConvertTo-Json @{ cardVis = [StopCloseClick]::IsWindowVisible($card) }
`);
    assert.equal(stopCloseClick.cardVis, false, 'v0.9.4: × click must hide PiP immediately');
    await stopClient.callTool({ name: 'desktop_act', arguments: { windowId: hwnd, action: 'mouse_move', x: 175, y: 122, useSystemInput: false } });
    const stMuted = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stMuted.data.overlay.previewActive, false, 'v0.9.4: PiP must stay muted for the rest of the turn after ×');

    // Turn finishes via Stop hook -> resets burst mute -> next turn desktop_observe auto-reopens PiP!
    runStopHookCmd(stopDataDir, 'NO_TOOL_CALL');
    await new Promise((r) => setTimeout(r, 250));
    await stopClient.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree', filter: 'Apply Now' } });
    const stNextTurn = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stNextTurn.data.overlay.previewActive, true, 'v0.9.4: Next turn after Stop hook must auto-reopen PiP even after earlier ×');
    const visNextTurn = probeWin32(
      `Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class P3b { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'; ConvertTo-Json @{ vis = [P3b]::IsWindowVisible([IntPtr]${stopCardHwnd}) }`,
    ).vis;
    assert.equal(visNextTurn, true, 'v0.9.4: PiP card must be physically visible on next turn after earlier × + Stop hook');

    // Final Stop hook cleanup (USER_CANCELED also closes immediately)
    runStopHookCmd(stopDataDir, 'USER_CANCELED');
    await new Promise((r) => setTimeout(r, 250));
    const stCanceled = parseToolResult(await stopClient.callTool({ name: 'cua_status', arguments: {} }));
    assert.equal(stCanceled.data.overlay.previewActive, false, 'v0.9.4: USER_CANCELED Stop hook must also close PiP immediately');
  } finally {
    try { await stopClient.close(); } catch {}
    try { fs.rmSync(stopDataDir, { recursive: true, force: true }); } catch {}
  }

  // Verify native UIA filter (Feature #1) returns compact filtered tree without breaking subsequent showDiff baseline!
  const filteredObs = parseToolResult(
    await client.callTool({
      name: 'desktop_observe',
      arguments: { windowId: hwnd, mode: 'tree', filter: 'Apply Now|FixtureInput' },
    }),
  );
  assert.equal(filteredObs.isError, false);
  assert.ok(filteredObs.data.accessibility.tree.includes('Apply Now'), 'Filtered UIA tree should include Apply Now');
  assert.ok(filteredObs.data.accessibility.tree.includes('FixtureInput'), 'Filtered UIA tree should include FixtureInput');
  assert.ok(!filteredObs.data.accessibility.tree.includes('WHEEL:0'), 'Filtered UIA tree should exclude unmatched nodes');
  assert.ok(filteredObs.data.accessibility.matchedCount >= 2, 'matchedCount should report >=2 matches');

  // Verify Set-of-Marks (som=true) annotated screenshot & somMarks -> direct Level 4 invoke!
  const somObs = parseToolResult(
    await client.callTool({
      name: 'desktop_observe',
      arguments: { windowId: hwnd, mode: 'screenshot', som: true },
    }),
  );
  assert.equal(somObs.isError, false, `SoM capture failed: ${JSON.stringify(somObs.data)}`);
  assert.equal(somObs.data.screenshot.som, true);
  assert.ok(somObs.data.screenshot.somCount >= 3, `Expected >=3 SoM marks, got ${somObs.data.screenshot.somCount}`);
  assert.ok(fs.existsSync(somObs.data.screenshot.path), 'SoM screenshot should exist on disk');
  const applyMark = somObs.data.screenshot.somMarks.find((m) => m.name === 'Apply Now');
  assert.ok(applyMark && applyMark.elementId && applyMark.x > 0 && applyMark.y > 0, 'SoM marks should include Apply Now with center coords');
  if (process.env.AGY_CUA_SAVE_SOM_COPY) {
    fs.copyFileSync(somObs.data.screenshot.path, process.env.AGY_CUA_SAVE_SOM_COPY);
  }
  const somInvoke = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: {
        action: 'invoke',
        windowId: hwnd,
        snapshotId: somObs.data.screenshot.snapshotId,
        elementId: applyMark.elementId,
      },
    }),
  );
  assert.equal(somInvoke.isError, false, 'SoM mark elementId + snapshotId should invoke directly');

  // Verify UIA diff STILL reflects applied state against full baseline even after a filtered query & toggling details!
  const obs2 = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree', details: false, showDiff: true } }),
  );
  assert.equal(obs2.isError, false);
  assert.ok(
    obs2.data.accessibility.tree.includes('STATUS:APPLIED:Hello-Gemineko:True:C2'),
    `Expected diff to show applied status (C2 after SoM invoke), got:\n${obs2.data.accessibility.tree}`,
  );
  assert.ok(
    !obs2.data.accessibility.tree.includes('Diff too large'),
    'Toggling details should not cause false full-tree diff fallback',
  );

  // Verify UIA truncation metadata + offset pagination (P1-5)
  const truncObs = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree', maxElements: 3 } }),
  );
  assert.equal(truncObs.isError, false);
  assert.equal(truncObs.data.accessibility.truncated, true);
  assert.ok(truncObs.data.accessibility.totalElements > 3, 'totalElements should exceed maxElements');
  assert.equal(truncObs.data.accessibility.nextOffset, 3);

  const page2Obs = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree', maxElements: 10, offset: 3 } }),
  );
  assert.equal(page2Obs.isError, false);
  assert.ok(page2Obs.data.accessibility.elementCount > 0, 'offset pagination should return remaining elements');

  // Re-establish full snapshot for subsequent actions
  const fullObs = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree', details: true } }),
  );
  assert.equal(fullObs.isError, false);
  const fullSnap = fullObs.data.accessibility.snapshotId;
  const fullBtnId = extractId(fullObs.data.accessibility.tree, /Button .*"Apply Now"/);

  // Verify Level 4 background scroll works WITHOUT enabling system input (P1-2)
  const scrollBg = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'scroll', windowId: hwnd, x: 500, y: 500, relative: true, deltaLinesY: -3 },
    }),
  );
  assert.equal(scrollBg.isError, false, `Background scroll failed: ${JSON.stringify(scrollBg.data)}`);
  assert.equal(scrollBg.data.route, 'window-message');
  await new Promise((r) => setTimeout(r, 120));
  const afterScroll = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree' } }),
  );
  assert.ok(
    afterScroll.data.accessibility.tree.includes('WHEEL:-120') || !afterScroll.data.accessibility.tree.includes('WHEEL:0'),
    `Expected WM_MOUSEWHEEL to update WheelLabel, got:\n${afterScroll.data.accessibility.tree}`,
  );
  const preTypeSnap = afterScroll.data.accessibility.snapshotId;
  const latestEditId = extractId(afterScroll.data.accessibility.tree, /Edit .*FixtureInput|Edit .*TestInput/);

  // Verify batched background WM_CHAR long-text throughput & exact Unicode integrity on WinForms Edit
  const clearEditRes = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'set_value', windowId: hwnd, snapshotId: preTypeSnap, elementId: latestEditId, value: '' },
    }),
  );
  assert.equal(clearEditRes.isError, false);
  const longMixedText =
    '你好大肥鱼！我是 Gemini，正在测试 agy-computer-use v0.9.1 后台长文本批处理输入速度与中文/ASCII 完整性校验：D:\\deepseek\\agy-cua\\REVIEW_v0.9.0.md — 1234567890 ABCDEFG abcdefg! 性能目标从 5.7 秒压进 1 秒内完成且绝不丢字不抢焦点。';
  const tTypeStart = Date.now();
  const bgTypeRes = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'type_text', windowId: hwnd, text: longMixedText, useSystemInput: false },
    }),
  );
  const typeElapsedMs = Date.now() - tTypeStart;
  assert.equal(bgTypeRes.isError, false, `Background type_text failed: ${JSON.stringify(bgTypeRes.data)}`);
  assert.equal(bgTypeRes.data.foregroundChanged, false, 'Background type_text must not steal focus');
  assert.equal(typeof bgTypeRes.data.occluded, 'boolean', 'v0.9.1: Background type_text must report boolean occluded');
  assert.ok(typeElapsedMs < 1500, `Batched background type_text (${longMixedText.length} chars) must complete <1500ms, took ${typeElapsedMs}ms`);
  await new Promise((r) => setTimeout(r, 80));
  const afterLongType = parseToolResult(
    await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'tree', filter: 'FixtureInput|TestInput|Apply Now' } }),
  );
  assert.ok(
    afterLongType.data.accessibility.tree.includes(JSON.stringify(longMixedText)),
    `Expected WinForms Edit to contain exact ${longMixedText.length}-char string, got:\n${afterLongType.data.accessibility.tree}`,
  );
  const latestSnap = afterLongType.data.accessibility.snapshotId;
  const latestBtnId = extractId(afterLongType.data.accessibility.tree, /Button .*"Apply Now"/);

  // Verify v0.9.1 N1: Win32 multiline EDIT background type_text inserts exact single CRLF per '\n' (no doubled newlines!)
  const mlProc = spawn(
    'powershell.exe',
    [
      '-NoProfile',
      '-NonInteractive',
      '-STA',
      '-Command',
      `
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.Text = 'AgyCuaMultilineFixture'
$f.Size = New-Object System.Drawing.Size(360, 200)
$f.StartPosition = 'Manual'
$f.Location = New-Object System.Drawing.Point(140, 140)
$ml = New-Object System.Windows.Forms.TextBox
$ml.Multiline = $true
$ml.AcceptsReturn = $true
$ml.Location = New-Object System.Drawing.Point(16, 16)
$ml.Size = New-Object System.Drawing.Size(310, 72)
$lbl = New-Object System.Windows.Forms.Label
$lbl.Name = 'MlMirror'
$lbl.Text = 'ML:'
$lbl.Location = New-Object System.Drawing.Point(16, 100)
$lbl.Size = New-Object System.Drawing.Size(310, 50)
$ml.Add_TextChanged({ $lbl.Text = 'ML:' + $ml.Text.Replace("\`r", '<CR>').Replace("\`n", '<LF>') })
$f.Controls.AddRange(@($ml, $lbl))
$f.Add_Shown({ [Console]::Out.WriteLine('MLHWND:' + $f.Handle.ToInt64()); [Console]::Out.Flush() })
[System.Windows.Forms.Application]::Run($f)
`,
    ],
    { stdio: ['ignore', 'pipe', 'pipe'], windowsHide: false },
  );
  try {
    const mlHwnd = await new Promise((resolve, reject) => {
      const t = setTimeout(() => reject(new Error('Multiline fixture timed out')), 10000);
      let buf = '';
      mlProc.stdout.on('data', (c) => {
        buf += c.toString('utf8');
        const m = buf.match(/MLHWND:(\d+)/);
        if (m) {
          clearTimeout(t);
          resolve(m[1]);
        }
      });
    });
    await client.callTool({ name: 'desktop_act', arguments: { action: 'window_minimize', windowId: mlHwnd } });
    await new Promise((r) => setTimeout(r, 150));
    const mlRes = parseToolResult(
      await client.callTool({
        name: 'desktop_act',
        arguments: { action: 'type_text', windowId: mlHwnd, text: 'L1 第一行\nL2 第二行\r\nL3 第三行', useSystemInput: false },
      }),
    );
    assert.equal(mlRes.isError, false, `Win32 multiline type_text failed: ${JSON.stringify(mlRes.data)}`);
    assert.equal(mlRes.data.foregroundChanged, false, 'Win32 multiline type_text must not steal focus');
    await new Promise((r) => setTimeout(r, 100));
    const mlObs = parseToolResult(
      await client.callTool({ name: 'desktop_observe', arguments: { windowId: mlHwnd, mode: 'tree', filter: 'MlMirror|ML:' } }),
    );
    assert.ok(
      mlObs.data.accessibility.tree.includes('ML:L1 第一行<CR><LF>L2 第二行<CR><LF>L3 第三行'),
      `v0.9.1 N1: Expected exact single <CR><LF> per newline in Win32 multiline EDIT, got:\n${mlObs.data.accessibility.tree}`,
    );
  } finally {
    try { mlProc.kill(); } catch {}
  }
  console.log(`[4/10] Windows desktop UIA + capture + Level 4 actions/scroll/batched-type (${typeElapsedMs}ms) + diff + pagination verified`);

  // Verify Level 1 system input is blocked by default & TTL expiration works (P1-1)
  const sysBlocked = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'click', windowId: hwnd, x: 50, y: 50, useSystemInput: true },
    }),
  );
  assert.equal(sysBlocked.isError, true);
  assert.equal(sysBlocked.data.code, 'SYSTEM_INPUT_DISABLED');

  const grantSysShort = parseToolResult(
    await client.callTool({
      name: 'cua_guard',
      arguments: { action: 'set_system_input', enabled: true, scope: 'session', expiresInMs: 250 },
    }),
  );
  assert.equal(grantSysShort.isError, false);
  assert.equal(grantSysShort.data.result.desktop.systemInputAllowed, true);
  assert.ok(grantSysShort.data.result.desktop.systemInputExpiresAt, 'Should report systemInputExpiresAt');
  await new Promise((r) => setTimeout(r, 320));
  const expiredCheck = parseToolResult(await client.callTool({ name: 'cua_guard', arguments: { action: 'status' } }));
  assert.equal(expiredCheck.data.result.desktop.systemInputAllowed, false, 'Session system input should auto-expire');

  // Re-enable system input with normal TTL and verify P0-3: L1 -> L4 window-message-fallback when user moves mouse!
  await client.callTool({
    name: 'cua_guard',
    arguments: { action: 'set_system_input', enabled: true, scope: 'session', expiresInMs: 60000 },
  });
  setSimulatedIdle({ allIdleMs: 50, keyboardIdleMs: 5000, mouseIdleMs: 50 });
  const fallbackClick = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: {
        action: 'click',
        windowId: hwnd,
        snapshotId: latestSnap,
        elementId: latestBtnId,
        useSystemInput: true,
        maxWaitMs: 120,
      },
    }),
  );
  assert.equal(fallbackClick.isError, false, `Expected L1->L4 fallback to succeed, got: ${JSON.stringify(fallbackClick.data)}`);
  assert.equal(fallbackClick.data.route, 'window-message-fallback');
  assert.equal(fallbackClick.data.needsVerify, true);

  // Verify v0.9.1 N3: L1->L4 fallback on a minimized target preserves autoUnminimizedToBackground & foregroundChanged=false!
  await client.callTool({ name: 'desktop_act', arguments: { action: 'window_minimize', windowId: hwnd } });
  await new Promise((r) => setTimeout(r, 200));
  const fallbackMinClick = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: {
        action: 'click',
        windowId: hwnd,
        x: 60,
        y: 112,
        useSystemInput: true,
        maxWaitMs: 120,
      },
    }),
  );
  assert.equal(fallbackMinClick.isError, false, `Expected minimized L1->L4 fallback to succeed: ${JSON.stringify(fallbackMinClick.data)}`);
  assert.equal(fallbackMinClick.data.route, 'window-message-fallback');
  assert.equal(fallbackMinClick.data.autoUnminimizedToBackground, true, `v0.9.1 N3: fallback must preserve autoUnminimizedToBackground=true: ${JSON.stringify(fallbackMinClick.data)}`);
  assert.equal(fallbackMinClick.data.foregroundChanged, false, 'v0.9.1 N3: minimized L1->L4 fallback must not steal focus');

  // Verify moving mouse (even over target window!) does NOT block pure Level 4 desktop_batch!
  setSimulatedIdle({ allIdleMs: 50, keyboardIdleMs: 5000, mouseIdleMs: 50, cursorWindowId: hwnd });
  const bgBatchWhileMouseMoves = parseToolResult(
    await client.callTool({
      name: 'desktop_batch',
      arguments: {
        windowId: hwnd,
        steps: [
          { action: 'invoke', snapshotId: latestSnap, elementId: latestBtnId },
          { action: 'scroll', x: 500, y: 500, relative: true, deltaLinesY: -3 },
        ],
      },
    }),
  );
  assert.equal(bgBatchWhileMouseMoves.isError, false);
  assert.equal(bgBatchWhileMouseMoves.data.paused, undefined, 'Pure Level 4 batch should not pause when user moves mouse over target window');
  assert.equal(bgBatchWhileMouseMoves.data.completed, 2);

  // Verify P0-4: sustained user input on disruptive L1 batch triggers auto-pause with completed/resumeFrom, then resume finishes!
  setSimulatedIdle({ allIdleMs: 10000, keyboardIdleMs: 10000, mouseIdleMs: 10000 });
  const pauseTimer = setTimeout(() => {
    setSimulatedIdle({ allIdleMs: 40, keyboardIdleMs: 40, mouseIdleMs: 40 });
  }, 120);
  const pausedBatch = parseToolResult(
    await client.callTool({
      name: 'desktop_batch',
      arguments: {
        windowId: hwnd,
        userActiveWindowMs: 350,
        observeAfter: true,
        steps: [
          { action: 'invoke', snapshotId: latestSnap, elementId: latestBtnId, waitAfterMs: 200 },
          { action: 'click', snapshotId: latestSnap, elementId: latestBtnId, useSystemInput: true, maxWaitMs: 120 },
          { action: 'invoke', snapshotId: latestSnap, elementId: latestBtnId },
        ],
      },
    }),
  );
  clearTimeout(pauseTimer);
  assert.equal(pausedBatch.isError, false, `Auto-pause should return ok:true paused:true, got: ${JSON.stringify(pausedBatch.data)}`);
  assert.equal(pausedBatch.data.paused, true);
  assert.equal(pausedBatch.data.autoPaused, true);
  assert.equal(pausedBatch.data.reason, 'USER_TOOK_OVER');
  assert.equal(pausedBatch.data.completed, 1);
  assert.equal(pausedBatch.data.resumeFrom, 1);
  assert.equal(pausedBatch.data.results.length, 1);
  assert.ok(pausedBatch.data.accessibility?.tree, 'observeAfter should still populate accessibility on auto-pause');

  // Verify cua_guard(status) exposes autoPaused & resumeFrom while user is still active
  const guardWhilePaused = parseToolResult(await client.callTool({ name: 'cua_guard', arguments: { action: 'status' } }));
  assert.equal(guardWhilePaused.data.result.paused, true);
  assert.equal(guardWhilePaused.data.result.autoPaused, true);
  assert.equal(guardWhilePaused.data.result.resumeFrom, 1);

  // Verify autoPaused auto-resumes cleanly after 30s of continuous inactivity (simulated allIdleMs=35000)
  const resumedSnap = pausedBatch.data.accessibility.snapshotId;
  const resumedBtnId = extractId(pausedBatch.data.accessibility.tree, /Button .*"Apply Now"/);
  setSimulatedIdle({ allIdleMs: 35000, keyboardIdleMs: 35000, mouseIdleMs: 35000 });
  const resumedBatch = parseToolResult(
    await client.callTool({
      name: 'desktop_batch',
      arguments: {
        windowId: hwnd,
        steps: [
          { action: 'invoke', snapshotId: resumedSnap, elementId: resumedBtnId },
          { action: 'invoke', snapshotId: resumedSnap, elementId: resumedBtnId },
        ],
      },
    }),
  );
  setSimulatedIdle(null);
  assert.equal(resumedBatch.isError, false, `Expected auto-resume to allow batch, got: ${JSON.stringify(resumedBatch.data)}`);
  assert.equal(resumedBatch.data.autoResumed, true, 'Batch should report autoResumed=true after 30s idle');
  assert.equal(resumedBatch.data.completed, 2);

  // Verify P0-2: non-pause error inside desktop_batch returns partial results + resumeFrom + observeAfter!
  const partialErrBatch = parseToolResult(
    await client.callTool({
      name: 'desktop_batch',
      arguments: {
        windowId: hwnd,
        observeAfter: true,
        steps: [
          { action: 'invoke', snapshotId: resumedSnap, elementId: resumedBtnId },
          { action: 'invoke', snapshotId: resumedSnap, elementId: '999/NON_EXISTENT' },
          { action: 'invoke', snapshotId: resumedSnap, elementId: resumedBtnId },
        ],
      },
    }),
  );
  assert.equal(partialErrBatch.isError, true);
  assert.equal(partialErrBatch.data.ok, false);
  assert.equal(partialErrBatch.data.completed, 1);
  assert.equal(partialErrBatch.data.resumeFrom, 1);
  assert.equal(partialErrBatch.data.total, 3);
  assert.equal(partialErrBatch.data.results.length, 1);
  assert.ok(partialErrBatch.data.accessibility?.tree, 'observeAfter should capture state even when batch fails');
  console.log('[5/10] System input TTL + L1->L4 fallback + batch partial progress + auto-pause/resume verified');

  // Verify screenshot pruning (AGY_CUA_MAX_SCREENSHOTS=3) (P1-4)
  for (let s = 0; s < 5; s++) {
    const sh = parseToolResult(
      await client.callTool({ name: 'desktop_observe', arguments: { windowId: hwnd, mode: 'screenshot' } }),
    );
    assert.equal(sh.isError, false);
    await new Promise((r) => setTimeout(r, 20));
  }
  const shotFiles = fs.readdirSync(path.join(tempDataDir, 'screenshots')).filter((f) => f.endsWith('.png'));
  assert.ok(shotFiles.length <= 3, `Expected screenshot pruning to keep <=3 PNGs, found ${shotFiles.length}`);
  console.log(`[6/10] Screenshot retention pruning verified (${shotFiles.length} PNGs kept)`);

  // Verify manual human takeover pause NEVER auto-resumes even with 35s idle, and blocks both desktop & browser
  setSimulatedIdle({ allIdleMs: 35000, keyboardIdleMs: 35000, mouseIdleMs: 35000 });
  await client.callTool({ name: 'cua_guard', arguments: { action: 'takeover', reason: 'E2E test pause' } });
  const pausedRes = parseToolResult(
    await client.callTool({
      name: 'desktop_act',
      arguments: { action: 'window_show', windowId: hwnd },
    }),
  );
  assert.equal(pausedRes.isError, true);
  assert.equal(pausedRes.data.code, 'PAUSED_FOR_TAKEOVER');
  const pausedBrowserRes = parseToolResult(
    await client.callTool({
      name: 'browser_session',
      arguments: { action: 'launch', browser: 'auto', headless: true, url: httpServer.url },
    }),
  );
  assert.equal(pausedBrowserRes.isError, true);
  assert.equal(pausedBrowserRes.data.code, 'PAUSED_FOR_TAKEOVER');
  setSimulatedIdle(null);
  await client.callTool({ name: 'cua_guard', arguments: { action: 'resume' } });

  // Verify physical Double-Esc emergency stop (async native event -> hard pause, no auto-resume, cleared on resume)
  setSimulatedIdle({ allIdleMs: 35000, keyboardIdleMs: 35000, mouseIdleMs: 35000, triggerEmergencyStop: true });
  const estopStatus = parseToolResult(await client.callTool({ name: 'cua_status', arguments: {} }));
  await new Promise((r) => setTimeout(r, 120));
  const estopGuard = parseToolResult(await client.callTool({ name: 'cua_guard', arguments: { action: 'status' } }));
  assert.equal(estopGuard.data.result.paused, true, 'Emergency stop must pause guard');
  assert.equal(estopGuard.data.result.autoPaused, false, 'Emergency stop must NOT be autoPaused');
  assert.equal(estopGuard.data.result.emergencyStopped, true, 'Emergency stop must set emergencyStopped=true');
  const blockedByEstop = parseToolResult(
    await client.callTool({ name: 'desktop_act', arguments: { action: 'window_show', windowId: hwnd } }),
  );
  assert.equal(blockedByEstop.isError, true);
  assert.equal(blockedByEstop.data.code, 'PAUSED_FOR_TAKEOVER');
  setSimulatedIdle(null);
  const resumeAfterEstop = parseToolResult(await client.callTool({ name: 'cua_guard', arguments: { action: 'resume' } }));
  assert.equal(resumeAfterEstop.data.result.paused, false);
  assert.equal(resumeAfterEstop.data.result.emergencyStopped, false);
  const statusAfterResume = parseToolResult(await client.callTool({ name: 'cua_status', arguments: {} }));
  assert.equal(statusAfterResume.data.emergencyStop.latched, false, 'Native emergency stop latch must clear on resume');
  console.log('[7/10] Manual takeover + physical Double-Esc emergency stop & resume verified');

  // Verify Playwright isolated browser end-to-end
  const launchBrowser = parseToolResult(
    await client.callTool({
      name: 'browser_session',
      arguments: { action: 'launch', browser: 'auto', headless: true, url: httpServer.url },
    }),
  );
  assert.equal(launchBrowser.isError, false);
  assert.ok(launchBrowser.data.targets.length >= 1);

  const bObs1 = parseToolResult(
    await client.callTool({ name: 'browser_observe', arguments: { includeAria: true, screenshot: true } }),
  );
  assert.equal(bObs1.isError, false);
  assert.equal(bObs1.data.title, 'Agy Playwright Test Page');
  assert.ok(bObs1.data.ariaSnapshot.includes('Playwright E2E Fixture'));
  assert.ok(fs.existsSync(bObs1.data.screenshot.path), 'Browser screenshot should exist');

  const inputRef = bObs1.data.elements.find((e) => e.tag === 'input' && e.type === 'text')?.ref;
  const checkRef = bObs1.data.elements.find((e) => e.tag === 'input' && e.type === 'checkbox')?.ref;
  const submitRef = bObs1.data.elements.find((e) => e.tag === 'button')?.ref;
  assert.ok(inputRef && checkRef && submitRef, 'Expected interactive refs from browser_observe');

  const batchRes = parseToolResult(
    await client.callTool({
      name: 'browser_batch',
      arguments: {
        steps: [
          { action: 'fill', ref: inputRef, text: 'DeepSeek-MIT' },
          { action: 'check', ref: checkRef },
          { action: 'click', ref: submitRef },
        ],
        observeAfter: true,
        screenshotAfter: true,
      },
    }),
  );
  assert.equal(batchRes.isError, false);
  assert.ok(
    batchRes.data.observation.ariaSnapshot.includes('SUBMITTED:DeepSeek-MIT:true'),
    'Playwright batch should update DOM state',
  );
  // Verify Closed Shadow DOM browser dot overlay causes ZERO ARIA or body.innerText pollution!
  const bObsAfter = parseToolResult(
    await client.callTool({ name: 'browser_observe', arguments: { includeAria: true, includeText: true, screenshot: true } }),
  );
  assert.equal(bObsAfter.isError, false);
  assert.ok(!bObsAfter.data.ariaSnapshot.includes('点击'), 'Browser overlay badge must not leak into ARIA snapshot');
  assert.ok(!bObsAfter.data.textExcerpt.includes('点击'), 'Browser overlay badge must not leak into document.body.innerText');
  assert.ok(!bObsAfter.data.textExcerpt.includes('输入'), 'Browser overlay badge must not leak into document.body.innerText');
  assert.ok(fs.existsSync(bObsAfter.data.screenshot.path), 'Browser screenshot with hidden overlay should succeed');

  // Verify browser guardrails: file:// blocked and eval disabled
  const fileBlocked = parseToolResult(
    await client.callTool({ name: 'browser_act', arguments: { action: 'goto', url: 'file:///C:/Windows/win.ini' } }),
  );
  assert.equal(fileBlocked.isError, true);
  assert.equal(fileBlocked.data.code, 'URL_BLOCKED');

  const evalBlocked = parseToolResult(
    await client.callTool({ name: 'browser_act', arguments: { action: 'eval', expression: '1+1' } }),
  );
  assert.equal(evalBlocked.isError, true);
  assert.equal(evalBlocked.data.code, 'EVAL_DISABLED');
  assert.equal(evalBlocked.data.retryable, false, 'EVAL_DISABLED should expose retryable: false');

  // N1 E2E: browser_batch error branch must also return retryable uniformly
  const batchErrRes = parseToolResult(
    await client.callTool({
      name: 'browser_batch',
      arguments: { steps: [{ action: 'goto', url: 'file:///C:/Windows/win.ini' }] },
    }),
  );
  assert.equal(batchErrRes.isError, true);
  assert.equal(batchErrRes.data.code, 'URL_BLOCKED');
  assert.equal(batchErrRes.data.retryable, false, 'N1: browser_batch error payload must include retryable');

  const stopBrowser = parseToolResult(await client.callTool({ name: 'browser_session', arguments: { action: 'stop' } }));
  assert.equal(stopBrowser.isError, false);

  // Verify true background Chromium (Chrome_WidgetWin_*) set_value: pre-clear multi-line residual text + fast batched long Chinese/ASCII + empty-string clear with ZERO focus steal!
  const bgChromiumLaunch = parseToolResult(
    await client.callTool({
      name: 'browser_session',
      arguments: { action: 'launch', browser: 'auto', headless: false, url: httpServer.url },
    }),
  );
  assert.equal(bgChromiumLaunch.isError, false, `Headed browser launch failed: ${JSON.stringify(bgChromiumLaunch.data)}`);
  try {
    await new Promise((r) => setTimeout(r, 400));
    const chromeWins = parseToolResult(
      await client.callTool({ name: 'desktop_apps', arguments: { action: 'list_windows', filter: 'Agy Playwright Test Page' } }),
    );
    assert.equal(chromeWins.isError, false);
    const chromeWin = (chromeWins.data.windows || []).find((w) => String(w.title || '').includes('Agy Playwright Test Page'));
    assert.ok(chromeWin, `Expected headed Playwright window in list_windows, got: ${JSON.stringify(chromeWins.data)}`);
    const chromeHwnd = chromeWin.windowId;
    const grantChrome = parseToolResult(
      await client.callTool({
        name: 'cua_guard',
        arguments: { action: 'grant_app', app: chromeWin.processName || 'msedge', scope: 'session' },
      }),
    );
    assert.equal(grantChrome.isError, false);

    // Push headed Chromium strictly behind foreground (minimize -> SW_SHOWNOACTIVATE + HWND_BOTTOM)
    await client.callTool({ name: 'desktop_act', arguments: { windowId: chromeHwnd, action: 'window_minimize' } });
    await new Promise((r) => setTimeout(r, 250));
    const bgShow = parseToolResult(
      await client.callTool({ name: 'desktop_act', arguments: { windowId: chromeHwnd, action: 'window_show' } }),
    );
    assert.equal(bgShow.isError, false);
    assert.equal(bgShow.data.foregroundChanged, false, 'Background Chromium window_show must not steal focus');
    await new Promise((r) => setTimeout(r, 200));

    // Chromium initializes web-content UIA lazily on the first accessibility query; poll briefly until the textarea appears.
    let chromeObs = null;
    for (let attempt = 0; attempt < 8; attempt++) {
      chromeObs = parseToolResult(
        await client.callTool({
          name: 'desktop_observe',
          arguments: { windowId: chromeHwnd, mode: 'tree', filter: 'BgChromiumInput|BgContentEditable', details: true },
        }),
      );
      assert.equal(chromeObs.isError, false);
      if (/Edit .*"BgChromiumInput"/.test(chromeObs.data.accessibility.tree || '')
        && /Edit .*"BgContentEditable"/.test(chromeObs.data.accessibility.tree || '')) break;
      await new Promise((r) => setTimeout(r, 250));
    }
    assert.equal(typeof chromeObs.data.accessibility.window.isOccluded, 'boolean', 'window metadata must expose boolean isOccluded');
    const bgTaId = extractId(chromeObs.data.accessibility.tree, /Edit .*"BgChromiumInput"/);
    const bgCeId = extractId(chromeObs.data.accessibility.tree, /Edit .*"BgContentEditable"/);
    const bgTaSnap = chromeObs.data.accessibility.snapshotId;

    const chromeLongText =
      '你好大肥鱼！这是真实后台 Chromium (Chrome_WidgetWin_*) 的 v0.9.1 回归测试：\n第二行：先清空多行旧残留，再高速注入 150+ 字中英混合多行文本 D:\\deepseek\\agy-cua\\REVIEW_v0.9.0.md\n第三行：验证单换行绝不翻倍、全程零抢焦点且逐字精确校验！#2026-12-22';
    const tChromeStart = Date.now();
    const chromeSetRes = parseToolResult(
      await client.callTool({
        name: 'desktop_act',
        arguments: {
          action: 'set_value',
          windowId: chromeHwnd,
          snapshotId: bgTaSnap,
          elementId: bgTaId,
          value: chromeLongText,
        },
      }),
    );
    const chromeElapsedMs = Date.now() - tChromeStart;
    assert.equal(chromeSetRes.isError, false, `Background Chromium set_value failed: ${JSON.stringify(chromeSetRes.data)}`);
    assert.equal(chromeSetRes.data.route, 'background-chromium-wm-char', `Expected background-chromium-wm-char route: ${JSON.stringify(chromeSetRes.data)}`);
    assert.equal(chromeSetRes.data.clearedExisting, true, `Expected pre-clear of multi-line residual text: ${JSON.stringify(chromeSetRes.data)}`);
    assert.equal(chromeSetRes.data.verified, true, `Expected verified=true on background Chromium set_value: ${JSON.stringify(chromeSetRes.data)}`);
    assert.equal(chromeSetRes.data.foregroundChanged, false, 'Background Chromium set_value must never steal focus');
    assert.equal(chromeSetRes.data.observedValue, chromeLongText, 'Background Chromium observedValue must match exact multi-line text without doubled newlines or residual prefix/suffix');
    assert.ok(chromeElapsedMs < 2500, `Background Chromium clear+type must finish <2500ms, took ${chromeElapsedMs}ms`);

    // Verify v0.9.1 N2: raw background type_text on Chromium exposes occlusion/Chromium diagnostics + hint!
    const rawChromeType = parseToolResult(
      await client.callTool({
        name: 'desktop_act',
        arguments: { action: 'type_text', windowId: chromeHwnd, text: 'N2', useSystemInput: false },
      }),
    );
    assert.equal(rawChromeType.isError, false);
    assert.equal(typeof rawChromeType.data.occluded, 'boolean');
    assert.equal(rawChromeType.data.isChromium, true, `v0.9.2 N2: raw Chromium type_text must report isChromium=true: ${JSON.stringify(rawChromeType.data)}`);
    assert.equal(rawChromeType.data.elementTargeted, false, 'v0.9.2 N11: raw type_text must report elementTargeted=false');
    assert.equal(typeof rawChromeType.data.threadFocusDetected, 'boolean', 'v0.9.2 N11: raw Chromium type_text must report boolean threadFocusDetected');
    assert.equal(rawChromeType.data.needsVerify, true, 'v0.9.2 N2: raw Chromium type_text must set needsVerify=true');
    assert.equal(typeof rawChromeType.data.hint, 'string', 'v0.9.1 N2: raw Chromium type_text must include actionable hint');

    // Verify empty-string clear on background Chromium also stays 100% background!
    const chromeClearRes = parseToolResult(
      await client.callTool({
        name: 'desktop_act',
        arguments: {
          action: 'set_value',
          windowId: chromeHwnd,
          snapshotId: bgTaSnap,
          elementId: bgTaId,
          value: '',
        },
      }),
    );
    assert.equal(chromeClearRes.isError, false);
    assert.equal(chromeClearRes.data.route, 'background-chromium-wm-char');
    assert.equal(chromeClearRes.data.clearedExisting, true);
    assert.equal(chromeClearRes.data.verified, true);
    assert.equal(chromeClearRes.data.foregroundChanged, false);
    assert.equal(chromeClearRes.data.observedValue, '');

    // Verify empty contenteditable ("\n") treats "" as a verified no-op without spurious Backspaces, and accepts clean background typing!
    const ceNoop = parseToolResult(
      await client.callTool({
        name: 'desktop_act',
        arguments: { action: 'set_value', windowId: chromeHwnd, snapshotId: bgTaSnap, elementId: bgCeId, value: '' },
      }),
    );
    assert.equal(ceNoop.isError, false);
    assert.equal(ceNoop.data.verified, true, `Empty contenteditable clear should be verified no-op: ${JSON.stringify(ceNoop.data)}`);
    assert.equal(ceNoop.data.clearedExisting, undefined, 'Empty contenteditable "\\n" must not run pre-clear');
    const ceText = '富文本背景输入-ContentEditable-v0.9.0';
    const ceType = parseToolResult(
      await client.callTool({
        name: 'desktop_act',
        arguments: { action: 'set_value', windowId: chromeHwnd, snapshotId: bgTaSnap, elementId: bgCeId, value: ceText },
      }),
    );
    assert.equal(ceType.isError, false);
    assert.equal(ceType.data.verified, true, `ContentEditable background set_value failed: ${JSON.stringify(ceType.data)}`);
    assert.equal(ceType.data.clearedExisting, undefined);
    assert.equal(ceType.data.foregroundChanged, false);
    console.log(`[8/10] Playwright isolated browser + ARIA + refs + batch + URL/eval + background Chromium pre-clear/long-type/contenteditable (${chromeElapsedMs}ms) verified`);
  } finally {
    await client.callTool({ name: 'browser_session', arguments: { action: 'stop' } }).catch(() => {});
  }

  // Verify audit log contains auto_pause, auto_resume, window-message-fallback, and system_input_expired + reset
  const auditRes = parseToolResult(await client.callTool({ name: 'cua_guard', arguments: { action: 'audit_log', limit: 80 } }));
  assert.equal(auditRes.isError, false);
  const entries = auditRes.data.result.entries;
  assert.ok(entries.length >= 10, 'Audit log should record tool calls');
  assert.ok(entries.some((e) => e.action === 'auto_pause'), 'Audit log should include auto_pause');
  assert.ok(entries.some((e) => e.action === 'auto_resume' && e.autoResumed === true), 'Audit log should include auto_resume');
  assert.ok(entries.some((e) => e.action === 'emergency_stop'), 'Audit log should include emergency_stop');
  assert.ok(entries.some((e) => e.route === 'window-message-fallback'), 'Audit log should include window-message-fallback');
  assert.ok(entries.some((e) => e.action === 'system_input_expired'), 'Audit log should include system_input_expired');

  const resetRes = parseToolResult(await client.callTool({ name: 'cua_guard', arguments: { action: 'reset' } }));
  assert.equal(resetRes.isError, false);
  console.log('[9/10] Audit log (auto_pause + auto_resume + emergency_stop + window-message-fallback + system_input_expired) & reset verified');

  console.log('[10/10] ALL E2E TESTS PASSED!');
} finally {
  fixture.close();
  await httpServer.close();
  await client.close();
  fs.rmSync(tempDataDir, { recursive: true, force: true });
}
