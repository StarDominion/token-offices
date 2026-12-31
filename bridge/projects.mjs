// Lists the projects Claude Code and Codex have worked in, with their recent sessions.
import fs from 'node:fs';
import path from 'node:path';
import { listCodexProjects } from './codex.mjs';
import { CLAUDE_HOME } from './paths.mjs';

const PROJECTS = path.join(CLAUDE_HOME, 'projects');
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
export const isUuid = s => typeof s === 'string' && UUID.test(s);

function slice(file, bytes, fromEnd) {
  const fd = fs.openSync(file, 'r');
  try {
    const size = fs.fstatSync(fd).size;
    const buf = Buffer.alloc(Math.min(size, bytes));
    fs.readSync(fd, buf, 0, buf.length, fromEnd ? size - buf.length : 0);
    return buf.toString('utf8');
  } finally { fs.closeSync(fd); }
}

const lastMatch = (text, key) => {
  const all = [...text.matchAll(new RegExp(`"${key}":("(?:[^"\\\\]|\\\\.)*")`, 'g'))];
  try { return all.length ? JSON.parse(all.at(-1)[1]) : ''; } catch { return ''; }
};

export function listProjects(sessionsPer = 6) {
  const all = new Map();
  for (const project of [...listClaudeProjects(sessionsPer), ...listCodexProjects(sessionsPer)]) {
    const key = process.platform === 'win32' ? project.cwd.toLowerCase() : project.cwd;
    const same = all.get(key);
    if (!same) { all.set(key, project); continue; }
    same.time = Math.max(same.time, project.time);
    same.sessions = [...same.sessions, ...project.sessions].sort((a, b) => b.time - a.time).slice(0, sessionsPer);
  }
  return [...all.values()].sort((a, b) => b.time - a.time);
}

function listClaudeProjects(sessionsPer) {
  const byCwd = new Map();
  let dirs = [];
  try { dirs = fs.readdirSync(PROJECTS, { withFileTypes: true }).filter(d => d.isDirectory()); } catch { return []; }
  for (const d of dirs) {
    const dir = path.join(PROJECTS, d.name);
    let files = [];
    try {
      files = fs.readdirSync(dir).filter(f => f.endsWith('.jsonl') && isUuid(f.slice(0, -6)))
        .map(f => ({ id: f.slice(0, -6), file: path.join(dir, f), time: fs.statSync(path.join(dir, f)).mtimeMs }))
        .sort((a, b) => b.time - a.time).slice(0, sessionsPer);
    } catch { continue; }
    let cwd = '';
    const sessions = [];
    for (const f of files) {
      let tail = '';
      try {
        tail = slice(f.file, 256 * 1024, true);
        cwd ||= lastMatch(slice(f.file, 256 * 1024, false), 'cwd') || lastMatch(tail, 'cwd');
      } catch { continue; }
      const title = lastMatch(tail, 'customTitle') || lastMatch(tail, 'aiTitle') || lastMatch(tail, 'lastPrompt');
      if (title) sessions.push({ id: f.id, title: title.replace(/\s+/g, ' ').slice(0, 80), time: Math.round(f.time / 1000), harness: 'claude' });
    }
    if (!cwd || !fs.existsSync(cwd)) continue;
    const key = process.platform === 'win32' ? cwd.toLowerCase() : cwd;
    if (!byCwd.has(key)) byCwd.set(key, { cwd, name: path.basename(cwd), time: Math.round(files[0].time / 1000), sessions });
  }
  return [...byCwd.values()];
}

/** The transcript file of a session, wherever its project folder is. */
export function findTranscript(sessionId) {
  if (!isUuid(sessionId)) return null;
  try {
    for (const d of fs.readdirSync(PROJECTS)) {
      const f = path.join(PROJECTS, d, `${sessionId}.jsonl`);
      if (fs.existsSync(f)) return f;
    }
  } catch { /* no projects yet */ }
  return null;
}
