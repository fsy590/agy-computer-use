// Antigravity Stop lifecycle hook for agy-computer-use.
// Fires the moment an agent turn ends (NO_TOOL_CALL / USER_CANCELED / ERROR / etc.)
// and immediately signals the running MCP server to close the PiP preview window.
// Strictly fail-open (<20ms on idle turns); always emits `{}` on stdout.

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const SESSION_FILE = '.preview-session.json';
const STOP_SIGNAL_FILE = '.preview-stop';

function resolvePluginName() {
  try {
    const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
    const meta = JSON.parse(fs.readFileSync(path.join(root, 'plugin.json'), 'utf8'));
    if (typeof meta?.name === 'string' && meta.name.trim()) return meta.name.trim();
  } catch {
    // ignore
  }
  return 'agy-computer-use';
}

function collectCandidateDataDirs(payload, env) {
  const dirs = [];
  const add = (dir) => {
    if (typeof dir !== 'string') return;
    const trimmed = dir.trim();
    if (!trimmed || trimmed.includes('${')) return;
    const abs = path.resolve(trimmed);
    if (!dirs.includes(abs)) dirs.push(abs);
  };

  add(env?.AGY_CUA_DATA_DIR);
  add(env?.PLUGIN_DATA);

  const pluginName = resolvePluginName();
  if (typeof payload?.artifactDirectoryPath === 'string' && payload.artifactDirectoryPath.trim()) {
    // <appDataDir>/brain/<conversationId> -> <appDataDir>/plugin_data/<pluginName>
    add(path.resolve(payload.artifactDirectoryPath.trim(), '..', '..', 'plugin_data', pluginName));
  }

  let home = '';
  try {
    home = os.homedir();
  } catch {
    home = '';
  }
  if (home) {
    add(path.join(home, '.gemini', 'antigravity', 'plugin_data', pluginName));
    add(path.join(home, '.gemini', 'antigravity-ide', 'plugin_data', pluginName));
    add(path.join(home, '.gemini', 'antigravity-cli', 'plugin_data', pluginName));
    add(path.join(home, '.gemini', 'config', 'agy-computer-use-data'));
  }
  return dirs;
}

export function signalPreviewStop(payload = {}, env = process.env) {
  let signaled = 0;
  const dirs = collectCandidateDataDirs(payload, env);
  const now = Date.now();
  const body = JSON.stringify({
    ts: now,
    reason: String(payload?.terminationReason || 'stop'),
    conversationId: payload?.conversationId ? String(payload.conversationId) : null,
  });

  for (const dir of dirs) {
    try {
      const marker = path.join(dir, SESSION_FILE);
      if (!fs.existsSync(marker)) continue;
      const tmp = path.join(dir, `${STOP_SIGNAL_FILE}.${process.pid}.${now}.tmp`);
      const target = path.join(dir, STOP_SIGNAL_FILE);
      fs.writeFileSync(tmp, body, 'utf8');
      fs.renameSync(tmp, target);
      signaled += 1;
    } catch {
      // Fail open; never disrupt agent turn termination.
    }
  }
  return signaled;
}

async function readStdinUtf8() {
  if (process.stdin.isTTY) return '';
  const chunks = [];
  for await (const chunk of process.stdin) {
    chunks.push(typeof chunk === 'string' ? Buffer.from(chunk, 'utf8') : chunk);
  }
  return Buffer.concat(chunks).toString('utf8');
}

function isDirectExecution() {
  if (!process.argv[1]) return false;
  try {
    return fs.realpathSync(path.resolve(process.argv[1])) === fs.realpathSync(fileURLToPath(import.meta.url));
  } catch {
    try {
      return pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url;
    } catch {
      return false;
    }
  }
}

async function main() {
  try {
    const raw = await readStdinUtf8();
    const payload = raw.trim() ? JSON.parse(raw) : {};
    signalPreviewStop(payload, process.env);
  } catch {
    // Fail open on malformed stdin or I/O error.
  }
  process.stdout.on('error', () => {
    process.exitCode = 0;
  });
  process.stdout.write('{}\n');
}

if (isDirectExecution()) {
  main();
}
