// Where things live on disk, and how to find the Claude Code executable.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const PLUGIN_DIR = path.join(ROOT, 'plugin');
export const CLAUDE_HOME = process.env.CLAUDE_CONFIG_DIR || path.join(os.homedir(), '.claude');
export const OFFICE_HOME = process.env.AI_OFFICE_HOME || path.join(os.homedir(), '.ai-office');
export const STATE_FILE = path.join(OFFICE_HOME, 'bridge.json');

const isWin = process.platform === 'win32';

/** Returns { file, args } to launch Claude Code, or null when it is not installed. */
export function findClaude() {
  const wrap = f => (/\.(cmd|bat)$/i.test(f)
    ? { file: process.env.ComSpec || 'cmd.exe', args: ['/d', '/c', f] }
    : { file: f, args: [] });

  if (process.env.AI_OFFICE_CLAUDE) return wrap(process.env.AI_OFFICE_CLAUDE);

  const names = isWin ? ['claude.exe', 'claude.cmd'] : ['claude'];
  const dirs = [...(process.env.PATH || '').split(path.delimiter), path.join(os.homedir(), '.local', 'bin')];
  for (const name of names) {
    for (const dir of dirs) {
      if (dir && fs.existsSync(path.join(dir, name))) return wrap(path.join(dir, name));
    }
  }

  // The VS Code extension carries its own copy; use the newest one.
  const ext = path.join(os.homedir(), '.vscode', 'extensions');
  let found = [];
  try {
    found = fs.readdirSync(ext)
      .map(d => ({ d, v: /^anthropic\.claude-code-(\d+)\.(\d+)\.(\d+)/.exec(d) }))
      .filter(x => x.v)
      .sort((a, b) => b.v[1] - a.v[1] || b.v[2] - a.v[2] || b.v[3] - a.v[3])
      .map(x => path.join(ext, x.d, 'resources', 'native-binary', isWin ? 'claude.exe' : 'claude'))
      .filter(f => fs.existsSync(f));
  } catch { /* VS Code is not installed */ }
  return found.length ? wrap(found[0]) : null;
}

/**
 * The environment for a session started by the office. When the bridge itself was started from
 * inside a Claude session, that session's private variables must not leak into the new one.
 */
export function cleanEnv(extra = {}) {
  const env = { ...process.env };
  if (env.CLAUDECODE || env.CLAUDE_CODE_CHILD_SESSION) {
    const keep = /^CLAUDE_CODE_(USE_|SKIP_|GIT_BASH_PATH|OAUTH_TOKEN|MAX_|DISABLE_)/;
    for (const k of Object.keys(env)) {
      if (k === 'CLAUDE_CONFIG_DIR' || keep.test(k)) continue;
      if (/^CLAUDE/.test(k) || k === 'AI_AGENT') delete env[k];
    }
  }
  for (const k of Object.keys(env)) if (/^(ELECTRON_RUN_AS_NODE|VSCODE_)/.test(k)) delete env[k];
  return { ...env, TERM: 'xterm-256color', COLORTERM: 'truecolor', ...extra };
}
