// Everyone in the office. Three kinds of agent:
//   managed  a Claude Code session running in a pseudo-terminal owned by this process
//   watched  a session running somewhere else (VS Code, another terminal); shown read-only
//   sub      a subagent of either, shown from its own transcript
// Each of them is a task for one of the robots, see crew.mjs.
import fs from 'node:fs';
import path from 'node:path';
import { randomUUID } from 'node:crypto';
import { EventEmitter } from 'node:events';
import pty from 'node-pty';
import { CLAUDE_HOME, PLUGIN_DIR, cleanEnv, findClaude } from './paths.mjs';
import { Screen, COLS, ROWS } from './screen.mjs';
import { Tail, readState, render } from './transcript.mjs';
import { findTranscript, isUuid } from './projects.mjs';

const SUB_LINGER = 12_000;           // how long a finished subagent stays at its desk
const SUB_RECENT = 60_000;           // a subagent already running when we first look must be this fresh
const SUB_STALE = 45 * 60_000;       // give up on a subagent that went silent without saying it stopped
const START_GRACE = 6_000;           // how long a new session may take before it counts as stuck
const ATTENTION = new Set(['permission_prompt', 'elicitation_dialog', 'elicitation_url_dialog', 'agent_needs_input']);

const subKey = id => String(id).replace(/^agent-/, '');

export class Office extends EventEmitter {
  constructor(crew) {
    super();
    this.crew = crew;
    crew.on('moved', a => this.changed(a));
    this.agents = new Map();
    this.ended = new Set(); // watched sessions that said goodbye but may linger in the registry
  }

  // ---- shared -------------------------------------------------------------------------------

  add(fields) {
    const a = { id: randomUUID(), parent: '', title: '', type: '', state: 'idle', activity: '', session: '', ...fields };
    this.agents.set(a.id, a);
    this.crew.take(a);
    this.changed(a);
    return a;
  }

  changed(a) { if (this.agents.has(a.id)) this.emit('agent', this.view(a)); }

  view(a) {
    return {
      id: a.id, kind: a.kind, parent: a.parent, cwd: a.cwd, project: path.basename(a.cwd || '') || 'claude',
      title: a.title, type: a.type, robot: a.robot, state: a.state, activity: a.activity, session: a.session,
    };
  }

  set(a, patch) {
    let diff = false;
    for (const [k, v] of Object.entries(patch)) if (v !== undefined && a[k] !== v) { a[k] = v; diff = true; }
    if (patch.state) a.stateAt = Date.now();
    if (!diff) return;
    if (patch.state) this.crew.settle();
    this.changed(a);
  }

  /** Takes an agent out. One that has not ended goes on somewhere else, where the office does not see it. */
  remove(a, ended = true) {
    if (!this.agents.delete(a.id)) return;
    for (const s of [...this.agents.values()]) if (s.parent === a.id) this.remove(s, ended);
    this.crew.release(a, ended);
    a.screen?.dispose();
    this.emit('gone', a.id);
  }

  bySession(session) {
    for (const a of this.agents.values()) if (a.kind !== 'sub' && a.session === session) return a;
    return null;
  }

  /** Whose transcript this is. Hooks and folder listings may spell the same path differently. */
  byFile(file) {
    const same = f => (process.platform === 'win32' ? path.resolve(f).toLowerCase() : path.resolve(f));
    const wanted = same(file);
    for (const a of this.agents.values()) if (a.file && same(a.file) === wanted) return a;
    return null;
  }

  follow(a, file, { show }) {
    a.file = file;
    a.tail = new Tail(file, entry => {
      if (show) { const text = render(entry); if (text) a.screen.write(text); }
      if (a.catchingUp && a.kind !== 'sub') { const { title } = readState(entry); if (title) a.title = title; return; }
      const next = readState(entry);
      if (a.kind === 'sub') { delete next.title; if (next.state === 'idle') delete next.state; }
      // The request that opened a permission prompt often reaches the file after the hook did, so
      // only a result or a new prompt (both "user" entries) shows that the prompt was answered.
      if (a.state === 'attention' && entry.type === 'assistant' && next.state === 'working') return;
      this.set(a, next);
      const boss = a.kind === 'sub' && entry.type === 'user' ? this.agents.get(a.parent) : null;
      if (boss?.state === 'attention' && boss.askedBy === a.key) this.set(boss, { state: 'working', activity: 'Delegating' });
    });
    a.catchingUp = true;
    a.tail.poll();
    a.catchingUp = false;
    this.changed(a);
  }

  // ---- managed sessions -----------------------------------------------------------------------

  spawn({ cwd, resume, fork, prompt, robot }) {
    if (typeof cwd !== 'string' || !path.isAbsolute(cwd) || !fs.existsSync(cwd) || !fs.statSync(cwd).isDirectory()) {
      throw new Error(`Not a folder: ${cwd}`);
    }
    if (resume && !isUuid(resume)) throw new Error('That session id is not valid');
    if (resume && !fork) {
      const other = this.bySession(resume);
      if (other?.kind === 'managed') throw new Error('That session already has a desk in the office');
      if (other) throw new Error('That session is open somewhere else. Continue it as a copy instead.');
    }
    const claude = findClaude();
    if (!claude) throw new Error('Claude Code was not found. Install it, or set AI_OFFICE_CLAUDE to its path.');

    const id = randomUUID();
    const session = resume && !fork ? resume : randomUUID();
    const args = [...claude.args, '--plugin-dir', PLUGIN_DIR];
    if (resume) args.push('--resume', resume);
    if (resume && fork) args.push('--fork-session');
    if (session !== resume) args.push('--session-id', session);
    if (typeof prompt === 'string' && prompt.trim()) args.push('--', prompt.trim());

    const proc = pty.spawn(claude.file, args, {
      name: 'xterm-256color', cols: COLS, rows: ROWS, cwd, env: cleanEnv({ AI_OFFICE_AGENT: id }),
    });
    const a = this.add({ id, kind: 'managed', cwd, session, state: 'starting', proc, startedAt: Date.now(), robot: String(robot ?? '') });
    a.screen = new Screen({ onReply: data => { if (!a.exited) proc.write(data); } });
    proc.onData(data => a.screen.write(data));
    proc.onExit(({ exitCode }) => {
      a.exited = true;
      for (const s of [...this.agents.values()]) if (s.parent === a.id) this.remove(s);
      if (exitCode === 0 || a.closing) return this.remove(a);
      a.screen.write(`\r\n\x1b[0m\x1b[31m[Claude Code exited with code ${exitCode}. End this session to take it off the robot's screen.]\x1b[0m`);
      this.set(a, { state: 'exited', activity: '' });
    });
    return a;
  }

  input(id, data) {
    const a = this.agents.get(id);
    if (a?.kind !== 'managed' || a.exited || typeof data !== 'string') return;
    // Cursor keys change form when a program asks for "application" mode.
    if (a.screen.term.modes.applicationCursorKeysMode) data = data.replace(/^\x1b\[([ABCDHF])$/, '\x1bO$1');
    a.screen.toBottom();
    a.proc.write(data);
  }

  paste(id, text) {
    const a = this.agents.get(id);
    if (a?.kind !== 'managed' || a.exited || typeof text !== 'string') return;
    const body = text.replace(/\r\n?/g, '\n').replace(/\x1b/g, '');
    a.screen.toBottom();
    a.proc.write(a.screen.term.modes.bracketedPasteMode ? `\x1b[200~${body}\x1b[201~` : body.replace(/\n/g, '\r'));
  }

  scroll(id, lines) {
    const a = this.agents.get(id);
    if (!a || !Number.isInteger(lines)) return;
    a.screen.scroll(lines, a.kind === 'managed' && !a.exited ? d => a.proc.write(d) : null);
  }

  close(id) {
    const a = this.agents.get(id);
    if (!a || a.kind === 'sub') return;
    if (a.kind === 'watched') { this.ended.add(a.session); this.remove(a, false); return; }
    if (a.exited) { this.remove(a); return; }
    a.closing = true;
    a.proc.kill();
  }

  closeAll() { for (const a of [...this.agents.values()]) if (a.kind === 'managed') this.close(a.id); }

  get managedCount() { return [...this.agents.values()].filter(a => a.kind === 'managed' && !a.exited).length; }

  // ---- watched sessions ------------------------------------------------------------------------

  watch(session, cwd, file, title = '') {
    if (!isUuid(session) || !cwd) return null;
    const a = this.add({ kind: 'watched', cwd, session, title });
    a.screen = new Screen();
    a.screen.write(`\x1b[2mWatching a session that is running outside the office (read-only)\x1b[0m\r\n`);
    file = file && fs.existsSync(file) ? file : findTranscript(session);
    if (file) this.follow(a, file, { show: true });
    return a;
  }

  /** Claude Code keeps one small file per running session; it tells us who is already at work. */
  readRegistry() {
    const dir = path.join(CLAUDE_HOME, 'sessions');
    const live = new Map();
    let names = [];
    try { names = fs.readdirSync(dir).filter(f => /^\d+\.json$/.test(f)); } catch { return; }
    for (const name of names) {
      try {
        const s = JSON.parse(fs.readFileSync(path.join(dir, name), 'utf8'));
        if (isUuid(s.sessionId) && typeof s.cwd === 'string' && isAlive(s.pid)) live.set(s.sessionId, s);
      } catch { /* being rewritten; next poll gets it */ }
    }
    for (const [id, s] of live) {
      const a = this.bySession(id);
      if (!a) {
        if (!this.ended.has(id) && !this.isNested(s.pid)) this.watch(id, s.cwd, null, s.name);
        continue;
      }
      if (s.name && (a.kind === 'managed' || a.kind === 'watched')) this.set(a, { title: s.name });
      if (a.kind === 'watched') a.pid = s.pid;
      // Hooks and transcript lines can arrive out of order; the registry has the last word.
      if (Date.now() - (a.stateAt || 0) < 1500) continue;
      if (s.status === 'busy' && a.state === 'idle') this.set(a, { state: 'working' });
      else if (s.status === 'idle' && a.state === 'working') this.set(a, { state: 'idle', activity: '' });
    }
    for (const id of this.ended) if (!live.has(id)) this.ended.delete(id);
    for (const a of [...this.agents.values()]) if (a.kind === 'watched' && a.pid && !isAlive(a.pid)) this.remove(a);
  }

  /** The process of a managed session registers itself too, before its hooks tell us its id. */
  isNested(pid) { return [...this.agents.values()].some(a => a.kind === 'managed' && a.proc.pid === pid); }

  // ---- subagents ---------------------------------------------------------------------------------

  findSubs(parent) {
    if (!parent.file) return;
    const dir = path.join(parent.file.replace(/\.jsonl$/, ''), 'subagents');
    let names = [];
    try { names = fs.readdirSync(dir, { recursive: true }); } catch { return; }
    parent.seen ??= new Set();
    for (const name of names) {
      const m = /(?:^|[\\/])agent-([\w-]+)\.jsonl$/.exec(name);
      if (!m || parent.seen.has(m[1])) continue;
      const file = path.join(dir, name);
      const meta = readMeta(file);
      let age = Infinity;
      try { age = Date.now() - fs.statSync(file).mtimeMs; } catch { continue; }
      parent.seen.add(m[1]);
      if (meta.finished !== true && age < SUB_RECENT) this.addSub(parent, m[1], file, meta);
    }
  }

  addSub(parent, key, file, meta = {}) {
    const a = this.add({
      kind: 'sub', parent: parent.id, key, cwd: parent.cwd, session: parent.session, state: 'working',
      type: String(meta.agentType || 'subagent'), title: String(meta.description || ''),
    });
    a.screen = new Screen();
    a.screen.write(`\x1b[2m${a.type} subagent of ${path.basename(parent.cwd)}\x1b[0m\r\n`);
    this.follow(a, file, { show: true });
    return a;
  }

  sub(parent, agentId) {
    return [...this.agents.values()].find(s => s.parent === parent.id && s.key === subKey(agentId));
  }

  finishSub(a) {
    if (a.doneAt) return;
    a.doneAt = Date.now();
    a.screen.write('\r\n\x1b[32m✔ Finished\x1b[0m\r\n');
    this.set(a, { state: 'done', activity: '' });
  }

  // ---- events from the plugin's hooks ------------------------------------------------------------

  hook(event, agentId) {
    const session = event.session_id;
    if (!isUuid(session)) return;
    const name = event.hook_event_name;
    let a = this.bySession(session);

    // A session in the office changes id on /clear and /resume. A `claude` started by a tool inside
    // that session inherits its environment, so only those sources may move the desk to a new id.
    const host = this.agents.get(agentId);
    if (!a && host?.kind === 'managed' && name === 'SessionStart' && ['clear', 'resume', 'fork', 'compact'].includes(event.source)) {
      a = host;
      a.file = null;
      a.tail = null;
      a.seen = null;
      // One conversation has ended and another begins, for the same robot.
      this.crew.release(a);
      this.set(a, { session, title: '' });
      this.crew.take(a);
    }
    if (!a) {
      if (name === 'SessionEnd') return;
      this.ended.delete(session);
      a = this.watch(session, event.cwd, event.transcript_path);
      if (!a) return;
    }
    if (a.kind === 'managed' && !a.file && event.transcript_path && fs.existsSync(event.transcript_path)) {
      this.follow(a, event.transcript_path, { show: false });
    }

    switch (name) {
      case 'SessionStart': this.set(a, { state: 'idle', activity: '' }); break;
      case 'UserPromptSubmit': this.set(a, { state: 'working', activity: 'Thinking' }); break;
      case 'Stop': case 'Interrupt': this.set(a, { state: 'idle', activity: '' }); break;
      case 'StopFailure': this.set(a, { state: 'attention', activity: `Stopped: ${String(event.error || 'error').replace(/_/g, ' ')}` }); break;
      case 'PermissionRequest': {
        const ask = { state: 'attention', activity: event.tool_name === 'AskUserQuestion' ? 'Has a question' : `Asks to use ${event.tool_name}` };
        a.askedBy = event.agent_id ? subKey(event.agent_id) : '';
        this.set(a, ask);
        const sub = this.sub(a, event.agent_id);
        if (sub) this.set(sub, ask);
        break;
      }
      case 'Notification':
        if (ATTENTION.has(event.notification_type) && a.state !== 'attention') this.set(a, { state: 'attention', activity: 'Needs you' });
        break;
      case 'SubagentStart': this.findSubs(a); break;
      case 'SubagentStop': {
        this.findSubs(a);
        const sub = this.sub(a, event.agent_id);
        if (sub) { sub.tail.poll(); this.finishSub(sub); }
        break;
      }
      case 'SessionEnd':
        if (a.kind === 'watched') { this.ended.add(session); this.remove(a); }
        break;
    }
  }

  // ---- heartbeat ---------------------------------------------------------------------------------

  poll() {
    this.readRegistry();
    const now = Date.now();
    for (const a of [...this.agents.values()]) {
      if (!this.agents.has(a.id)) continue;
      if (a.kind !== 'sub') {
        // Covers a transcript that did not exist yet when the session was first seen.
        if (!a.file) {
          const file = findTranscript(a.session);
          if (file) this.follow(a, file, { show: a.kind === 'watched' });
        }
        a.tail?.poll();
        this.findSubs(a);
        // No sign of life from the hooks yet: most likely it is asking whether to trust the folder.
        if (a.state === 'starting' && now - a.startedAt > START_GRACE) this.set(a, { state: 'attention', activity: 'Look at my screen' });
        continue;
      }
      if (a.doneAt) {
        if (now - a.doneAt > SUB_LINGER) this.remove(a);
        continue;
      }
      a.tail.poll();
      const meta = readMeta(a.file);
      if (meta.description && !a.title) this.set(a, { title: String(meta.description), type: String(meta.agentType || a.type) });
      let mtime = now;
      try { mtime = fs.statSync(a.file).mtimeMs; } catch { /* deleted: finish below */ mtime = 0; }
      if (meta.finished === true || now - mtime > SUB_STALE) this.finishSub(a);
    }
  }
}

function readMeta(file) {
  try { return JSON.parse(fs.readFileSync(file.replace(/\.jsonl$/, '.meta.json'), 'utf8')); } catch { return {}; }
}

function isAlive(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; }
}
