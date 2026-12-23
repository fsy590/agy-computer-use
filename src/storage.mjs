// Shared storage retention utilities (screenshot pruning).
import fs from 'node:fs';
import path from 'node:path';

export function pruneScreenshots(screenshotsDir, options = {}) {
  const maxFiles = Math.max(
    1,
    Number(options.maxFiles ?? process.env.AGY_CUA_MAX_SCREENSHOTS ?? 200) || 200,
  );
  const maxAgeMs = Math.max(
    1000,
    Number(options.maxAgeMs ?? process.env.AGY_CUA_SCREENSHOT_MAX_AGE_MS ?? 7 * 24 * 60 * 60 * 1000) ||
      7 * 24 * 60 * 60 * 1000,
  );

  let deleted = 0;
  let kept = 0;
  try {
    if (!fs.existsSync(screenshotsDir)) return { deleted: 0, kept: 0 };
    const now = Date.now();
    const entries = [];
    for (const name of fs.readdirSync(screenshotsDir)) {
      if (!name.toLowerCase().endsWith('.png')) continue;
      const fullPath = path.join(screenshotsDir, name);
      try {
        const st = fs.statSync(fullPath);
        if (!st.isFile()) continue;
        if (now - st.mtimeMs > maxAgeMs) {
          fs.unlinkSync(fullPath);
          deleted++;
        } else {
          entries.push({ fullPath, mtimeMs: st.mtimeMs });
        }
      } catch {
        // ignore transient file errors
      }
    }

    entries.sort((a, b) => b.mtimeMs - a.mtimeMs);
    for (let i = maxFiles; i < entries.length; i++) {
      try {
        fs.unlinkSync(entries[i].fullPath);
        deleted++;
      } catch {
        // ignore
      }
    }
    kept = Math.min(entries.length, maxFiles);
  } catch {
    // never fail tool calls due to cleanup I/O
  }
  return { deleted, kept };
}
