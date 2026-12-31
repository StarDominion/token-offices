// Where things live on disk, and how to find Claude Code and Codex.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const PLUGIN_DIR = path.join(ROOT, 'plugin');
export const CLAUDE_HOME = process.env.CLAUDE_CONFIG_DIR || path.join(os.homedir(), '.claude');
export const CODEX_HOME = process.env.CODEX_HOME || path.join(os.homedir(), '.codex');
export const OFFICE_HOME = process.env.AI_OFFICE_HOME || path.join(os.homedir(), '.ai-office');
export const STATE_FILE = path.join(OFFICE_HOME, 'bridge.json');

const isWin = process.platform === 'win32';

const wrap = f => (/\.(cmd|bat)$/i.test(f)
  ? { file: process.env.ComSpec || 'cmd.exe', args: ['/d', '/c', f] }
  : /\.m?js$/i.test(f) ? { file: process.execPath, args: [f] } : { file: f, args: [] });

function findOnPath(names) {
  const dirs = [...(process.env.PATH || '').split(path.delimiter), path.join(os.homedir(), '.local', 'bin')];
  for (const name of names) {
    for (const dir of dirs) {
      if (dir && fs.existsSync(path.join(dir, name))) return path.join(dir, name);
    }
  }
  return null;
}

/** The newest copy that a VS Code extension carries. The pattern has three groups for the version. */
function findInExtension(pattern, ...inside) {
  const ext = path.join(os.homedir(), '.vscode', 'extensions');
  try {
    return fs.readdirSync(ext)
      .map(d => ({ d, v: pattern.exec(d) }))
      .filter(x => x.v)
      .sort((a, b) => b.v[1] - a.v[1] || b.v[2] - a.v[2] || b.v[3] - a.v[3])
      .map(x => path.join(ext, x.d, ...inside))
      .find(f => fs.existsSync(f)) ?? null;
  } catch { return null; /* VS Code is not installed */ }
}

/** Returns { file, args } to launch Claude Code, or null when it is not installed. */
export function findClaude() {
  if (process.env.AI_OFFICE_CLAUDE) return wrap(process.env.AI_OFFICE_CLAUDE);

  const file = findOnPath(isWin ? ['claude.exe', 'claude.cmd'] : ['claude'])
    ?? findInExtension(/^anthropic\.claude-code-(\d+)\.(\d+)\.(\d+)/, 'resources', 'native-binary', isWin ? 'claude.exe' : 'claude');
  return file && wrap(file);
}

/** The same for Codex. */
export function findCodex() {
  if (process.env.AI_OFFICE_CODEX) return wrap(process.env.AI_OFFICE_CODEX);
  const file = findOnPath(isWin ? ['codex.exe', 'codex.cmd'] : ['codex'])
    ?? findInExtension(/^openai\.chatgpt-(\d+)\.(\d+)\.(\d+)/, 'bin', `${isWin ? 'windows' : process.platform === 'darwin' ? 'macos' : 'linux'}-${process.arch === 'arm64' ? 'aarch64' : 'x86_64'}`, isWin ? 'codex.exe' : 'codex');
  // The hooks are given as arguments with quotes in them, which do not survive a batch file.
  const script = file && path.join(path.dirname(file), 'node_modules', '@openai', 'codex', 'bin', 'codex.js');
  return file && wrap(/\.cmd$/i.test(file) && fs.existsSync(script) ? script : file);
}

/**
 * The environment for a session started by the office. When the bridge itself was started from
 * inside a session, that session's private variables must not leak into the new one.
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
  for (const k of Object.keys(env)) if (/^(ELECTRON_RUN_AS_NODE|VSCODE_|CODEX_(THREAD_ID|SANDBOX|CI$))/.test(k)) delete env[k];
  return { ...env, TERM: 'xterm-256color', COLORTERM: 'truecolor', ...extra };
}
