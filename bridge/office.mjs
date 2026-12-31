// Everyone in the office. Three kinds of agent:
//   managed  a session of Claude Code or Codex, running in a pseudo-terminal owned by this process
//   watched  a session running somewhere else (VS Code, another terminal); shown read-only
//   sub      a subagent of either, shown from its own transcript
// Each of them is a task for one of the robots, see crew.mjs and monitor.mjs.
import fs from 'node:fs';
import path from 'node:path';
import { randomUUID } from 'node:crypto';
import { EventEmitter } from 'node:events';
import pty from 'node-pty';
import * as codex from './codex.mjs';
import { CLAUDE_HOME, PLUGIN_DIR, cleanEnv, findClaude, findCodex } from './paths.mjs';
import { Screen, COLS, ROWS } from './screen.mjs';
import * as claude from './transcript.mjs';
import { findTranscript, isUuid } from './projects.mjs';

const SUB_LINGER = 12_000;           // how long a finished subagent stays at its desk
const SUB_RECENT = 60_000;           // a subagent already running when we first look must be this fresh
const SUB_STALE = 45 * 60_000;       // give up on a subagent that went silent without saying it stopped
const START_GRACE = 6_000;           // how long a new session may take before it counts as stuck
const CLAIM_GRACE = 3_000;           // how long hooks may take to say which desk a new Codex conversation is at
const LOCK_GRACE = 2_000;            // a Codex session is over when its lock has been gone for this long
const LOOK = 'Look at my screen';
const ATTENTION = new Set(['permission_prompt', 'elicitation_dialog', 'elicitation_url_dialog', 'agent_needs_input']);

/** The programs that sessions run in: what they are called, and how to read their transcripts. */
export const HARNESSES = {
  claude: { name: 'Claude Code', variable: 'AI_OFFICE_CLAUDE', find: findClaude, ...claude, transcriptOf: findTranscript },
  codex: { name: 'Codex', variable: 'AI_OFFICE_CODEX', find: findCodex, ...codex, transcriptOf: codex.findRollout },
};

const subKey = id => String(id).replace(/^agent-/, '');

export class Office extends EventEmitter {
  constructor() {
    super();
    this.crew = null;
    this.agents = new Map();
    this.ended = new Set(); // watched sessions that said goodbye but may linger in the registry
    this.left = new Set();  // the same for Codex, and conversations that a desk has moved on from
    this.noticed = new Map(); // when each open Codex conversation without a desk was first seen
    this.touched = new Map(); // when the file of each Codex subagent was last looked into
  }

  /** From now on these robots do the work, also what is going on already. */
  employ(crew) {
    this.crew = crew;
    crew.on('moved', a => this.changed(a));
    for (const a of this.agents.values()) {
      a.robot = '';
      crew.take(a);
    }
  }

  // ---- shared -------------------------------------------------------------------------------

  add(fields) {
    const a = { id: randomUUID(), harness: 'claude', parent: '', title: '', type: '', state: 'idle', activity: '', session: '', ...fields };
    this.agents.set(a.id, a);
    this.crew.take(a);
    this.changed(a);
    return a;
  }

  changed(a) { if (this.agents.has(a.id)) this.emit('agent', this.view(a)); }

  view(a) {
    return {
      id: a.id, kind: a.kind, harness: a.harness, parent: a.parent, cwd: a.cwd, project: path.basename(a.cwd || '') || a.harness,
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
    if (a.harness === 'codex') { this.followCodex(a, file, { show }); return; }
    const { readState, render, isAnswer } = claude;
    a.tail = new claude.Tail(file, entry => {
      if (show) { const text = render(entry); if (text) a.screen.write(text); }
      if (a.catchingUp && a.kind !== 'sub') { const { title } = readState(entry); if (title) a.title = title; return; }
      const next = readState(entry);
      if (a.kind === 'sub') { delete next.title; if (next.state === 'idle') delete next.state; }
      if (a.state === 'attention' && !isAnswer(entry) && next.state === 'working') return;
      this.set(a, next);
      if (isAnswer(entry)) this.answered(a);
    });
    a.catchingUp = true;
    a.tail.poll();
    a.catchingUp = false;
    this.changed(a);
  }

  /** The session that a subagent belongs to showed its question too. */
  answered(a) {
    const boss = a.kind === 'sub' ? this.agents.get(a.parent) : null;
    if (boss?.state === 'attention' && boss.askedBy === a.key) this.set(boss, { state: 'working', activity: 'Delegating' });
  }

  /** Hooks of Codex can arrive in any order, but its rollout always says whether a turn is going on. */
  followCodex(a, file, { show }) {
    const meta = codex.readHead(file)?.meta;
    let caughtUp = null;
    a.tail = new claude.Tail(file, entry => {
      if (!codex.isOwn(entry, meta)) return;
      if (show) { const text = codex.render(entry); if (text) a.screen.write(text); }
      if (entry.type === 'turn_context') a.reviewer = entry.payload?.approvals_reviewer;
      const time = Date.parse(entry.timestamp);
      // What was said before a conversation was continued here says nothing about now.
      if (a.kind === 'managed' && time < a.startedAt) return;
      const next = codex.readState(entry);
      if (caughtUp) { Object.assign(caughtUp, next); return; }
      const answer = codex.isAnswer(entry) && !(time <= a.askedAt);
      if (a.state === 'attention' && next.state === 'working' && (!answer || a.asking)) return;
      this.setCodex(a, next);
      if (answer) this.answered(a);
    });
    caughtUp = {};
    a.tail.poll();
    const state = caughtUp;
    caughtUp = null;
    if (!a.asking || state.state !== 'working') this.setCodex(a, state);
    this.changed(a);
  }

  setCodex(a, next) {
    // A subagent is done after its turn, however that ended.
    if (a.kind === 'sub' && (next.state === 'idle' || next.activity?.startsWith('Stopped'))) this.finishSub(a);
    else if (!a.doneAt) this.set(a, next);
  }

  // ---- managed sessions -----------------------------------------------------------------------

  spawn({ cwd, resume, fork, prompt, robot, harness = 'claude' }) {
    if (typeof cwd !== 'string' || !path.isAbsolute(cwd) || !fs.existsSync(cwd) || !fs.statSync(cwd).isDirectory()) {
      throw new Error(`Not a folder: ${cwd}`);
    }
    if (!Object.hasOwn(HARNESSES, harness)) throw new Error(`Unknown kind of agent: ${harness}`);
    if (resume && !isUuid(resume)) throw new Error('That session id is not valid');
    if (resume && !fork) {
      const other = this.bySession(resume);
      if (other?.kind === 'managed') throw new Error('That session already has a desk in the office');
      if (other) throw new Error('That session is open somewhere else. Continue it as a copy instead.');
    }
    const { name, variable, find } = HARNESSES[harness];
    const program = find();
    if (!program) throw new Error(`${name} was not found. Install it, or set ${variable} to its path.`);

    const id = randomUUID();
    const session = resume && !fork ? resume : randomUUID();
    const task = typeof prompt === 'string' ? prompt.trim() : '';
    const args = [...program.args];
    if (harness === 'codex') {
      if (resume) args.push(fork ? 'fork' : 'resume');
      // Sessions that share a server also share its environment, and hooks could not tell their desks apart.
      args.push('--no-daemon', ...codex.hookArgs());
      if (resume || task) args.push('--');
      if (resume) args.push(resume);
    } else {
      args.push('--plugin-dir', PLUGIN_DIR);
      if (resume) args.push('--resume', resume);
      if (resume && fork) args.push('--fork-session');
      if (session !== resume) args.push('--session-id', session);
      if (task) args.push('--');
    }
    if (task) args.push(task);

    const proc = pty.spawn(program.file, args, {
      name: 'xterm-256color', cols: COLS, rows: ROWS, cwd, env: cleanEnv({ AI_OFFICE_AGENT: id }),
    });
    const a = this.add({ id, kind: 'managed', harness, cwd, session, state: 'starting', proc, startedAt: Date.now(), robot: String(robot ?? '') });
    // Codex chooses its own id for a new conversation, and tells when that begins.
    a.bound = harness !== 'codex' || session === resume;
    if (harness === 'codex') this.left.delete(session);
    a.screen = new Screen({ onReply: data => { if (!a.exited) proc.write(data); } });
    if (harness === 'codex') a.screen.term.onTitleChange(title => this.titled(a, title));
    proc.onData(data => a.screen.write(data));
    proc.onExit(({ exitCode }) => {
      a.exited = true;
      if (harness === 'codex') this.left.add(a.session); // its lock may outlast it for a moment
      for (const s of [...this.agents.values()]) if (s.parent === a.id) this.remove(s);
      if (exitCode === 0 || a.closing) return this.remove(a);
      a.screen.write(`\r\n\x1b[0m\x1b[31m[${name} exited with code ${exitCode}. End this session to take it off the robot's screen.]\x1b[0m`);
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
    if (a.kind === 'watched') { (a.harness === 'codex' ? this.left : this.ended).add(a.session); this.remove(a, false); return; }
    if (a.exited) { this.remove(a); return; }
    a.closing = true;
    a.proc.kill();
  }

  closeAll() { for (const a of [...this.agents.values()]) if (a.kind === 'managed') this.close(a.id); }

  get managedCount() { return [...this.agents.values()].filter(a => a.kind === 'managed' && !a.exited).length; }

  // ---- watched sessions ------------------------------------------------------------------------

  watch(session, cwd, file, title = '', harness = 'claude') {
    if (!isUuid(session) || !cwd) return null;
    const a = this.add({ kind: 'watched', harness, cwd, session, title });
    a.screen = new Screen();
    a.screen.write(`\x1b[2mWatching a session that is running outside the office (read-only)\x1b[0m\r\n`);
    file = file && fs.existsSync(file) ? file : HARNESSES[harness].transcriptOf(session);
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

  /** Codex has no such list, but holds a lock for each conversation that is open. */
  readLocks() {
    const now = Date.now();
    const open = codex.openThreads();
    for (const id of open) {
      if (this.bySession(id) || this.left.has(id)) continue;
      const file = codex.findRollout(id); // there is none before the first prompt
      const head = file && codex.readHead(file);
      if (!head) continue;
      if (codex.isSub(head.meta)) { this.noticeSub(id, file, head.meta); continue; }
      if (!this.noticed.has(id)) this.noticed.set(id, now);
      const desks = [...this.agents.values()].filter(a => a.kind === 'managed' && a.harness === 'codex' && !a.exited && samePath(a.cwd, head.meta.cwd));
      if (desks.length && codex.isConsole(head.meta)) {
        // Most likely it is at one of these, and a hook is about to say so.
        if (now - this.noticed.get(id) < CLAIM_GRACE) continue;
        // No hook came, so the user does not trust them. It still must be here if only one desk is waiting.
        const waiting = desks.filter(a => !a.bound && a.startedAt <= Date.parse(head.meta.timestamp));
        if (waiting.length === 1) { this.moveTo(waiting[0], id); continue; }
      }
      this.watch(id, head.meta.cwd, file, codex.nameOf(id) || head.title, 'codex');
    }
    for (const id of this.left) if (!open.has(id)) this.left.delete(id);
    for (const id of this.noticed.keys()) if (!open.has(id)) this.noticed.delete(id);
    for (const id of this.touched.keys()) if (!open.has(id)) this.touched.delete(id);
    for (const a of [...this.agents.values()]) {
      if (a.harness !== 'codex' || a.kind === 'managed' || a.doneAt) continue;
      if (open.has(a.kind === 'sub' ? a.key : a.session)) { a.lostAt = 0; continue; }
      a.lostAt ||= now;
      if (now - a.lostAt < LOCK_GRACE) continue;
      if (a.kind === 'sub') this.finishSub(a);
      else this.remove(a);
    }
  }

  /** The conversation at a desk has begun, or the user went on to another one there. */
  moveTo(a, session) {
    if (a.bound) {
      this.left.add(a.session); // it stays open in the same process
      a.file = a.tail = null;
      a.askedAt = 0;
      this.crew.renew(a, () => this.set(a, { session, title: '' }));
    } else {
      this.crew.rename(a, session);
      a.bound = true;
      this.changed(a);
    }
    this.left.delete(session);
  }

  /** The title of the console tells when Codex waits for the user, also for things that it has no hooks for. */
  titled(a, title) {
    const asking = codex.asksInTitle(title);
    // Windows begins with the path of the program. Codex sets its own title when questions about trust are out of the way.
    if (!asking && !/[\\/]/.test(title) && (a.state === 'starting' || a.activity === LOOK)) this.set(a, { state: 'idle', activity: '' });
    if (asking === !!a.asking) return;
    a.asking = asking;
    if (asking) { if (a.state !== 'attention') this.set(a, { state: 'attention', activity: 'Needs you' }); return; }
    for (const x of this.agents.values()) {
      if ((x === a || x.parent === a.id) && x.state === 'attention' && !x.activity.startsWith('Stopped')) this.set(x, { state: 'working', activity: 'Thinking' });
    }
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
      harness: parent.harness, type: String(meta.agentType || 'subagent'), title: String(meta.description || ''),
    });
    a.screen = new Screen();
    a.screen.write(`\x1b[2m${a.type} subagent of ${path.basename(parent.cwd)}\x1b[0m\r\n`);
    this.follow(a, file, { show: true });
    return a;
  }

  sub(parent, agentId) {
    return [...this.agents.values()].find(s => s.parent === parent.id && s.key === subKey(agentId));
  }

  codexSub(parent, id) {
    const there = this.sub(parent, id);
    if (there) return there;
    const file = codex.findRollout(id);
    const head = file && codex.readHead(file);
    if (!head || !codex.isSpawned(head.meta)) return null;
    const { type, title } = codex.describeSub(head.meta);
    return this.addSub(parent, id, file, { agentType: type, description: title });
  }

  /** Codex keeps subagents open when they are done, and may give them more to do. */
  noticeSub(id, file, meta) {
    const parent = this.bySession(meta.session_id);
    if (!parent || !codex.isSpawned(meta) || this.sub(parent, id)) return;
    let time;
    try { time = fs.statSync(file).mtimeMs; } catch { return; }
    if (this.touched.get(id) === time || Date.now() - time > SUB_RECENT) return;
    this.touched.set(id, time);
    if (codex.isBusy(file)) this.codexSub(parent, id);
  }

  finishSub(a) {
    if (a.doneAt) return;
    a.doneAt = Date.now();
    a.screen.write('\r\n\x1b[32m✔ Finished\x1b[0m\r\n');
    this.set(a, { state: 'done', activity: '' });
  }

  // ---- events from the plugin's hooks ------------------------------------------------------------

  hook(event, agentId, harness) {
    const session = event.session_id;
    if (!isUuid(session)) return;
    if (harness === 'codex') { this.codexHook(event, agentId); return; }
    const name = event.hook_event_name;
    let a = this.bySession(session);

    // A session in the office changes id on /clear and /resume. A `claude` started by a tool inside
    // that session inherits its environment, so only those sources may move the desk to a new id.
    const host = this.agents.get(agentId);
    if (!a && host?.kind === 'managed' && host.harness === 'claude' && name === 'SessionStart' && ['clear', 'resume', 'fork', 'compact'].includes(event.source)) {
      a = host;
      a.file = null;
      a.tail = null;
      a.seen = null;
      this.crew.renew(a, () => this.set(a, { session, title: '' }));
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

  /** Several of these can be on their way at once and overtake each other, so they do not say what goes on now. */
  codexHook(event, agentId) {
    const session = event.session_id.toLowerCase();
    const name = event.hook_event_name;
    let a = this.bySession(session);

    // Something that runs inside a session inherits its environment, but is not at a console itself.
    const host = this.agents.get(agentId);
    if (host?.kind === 'managed' && host.harness === 'codex' && a !== host) {
      const begins = name === 'SessionStart' || name === 'UserPromptSubmit';
      if (name !== 'SessionEnd' && (begins || !host.bound) && codex.isConsole(codex.readHead(codex.findRollout(session) ?? '')?.meta)) {
        if (a) this.remove(a, false);
        this.moveTo(a = host, session);
      }
    }
    if (!a) {
      if (name === 'SessionStart' || name === 'UserPromptSubmit') this.left.delete(session);
      if (name === 'SessionEnd' || this.left.has(session)) return;
      a = this.watch(session, event.cwd, null, '', 'codex');
      if (!a) return;
    }
    if (!a.file) {
      const file = codex.findRollout(session);
      if (file) this.follow(a, file, { show: a.kind === 'watched' });
    }
    a.tail?.poll();

    const sub = event.agent_id && name !== 'SubagentStop' ? this.codexSub(a, event.agent_id) : null;
    if (name === 'PermissionRequest') {
      // Codex can be told to have another model decide.
      if (((sub ?? a).reviewer ?? 'user') !== 'user') return;
      const what = { Bash: 'run a command', apply_patch: 'edit files' }[event.tool_name] ?? `use ${event.tool_name}`;
      const ask = { state: 'attention', activity: `Asks to ${what}` };
      a.askedBy = sub?.key ?? '';
      for (const x of [a, sub]) if (x) { x.askedAt = Date.now(); this.set(x, ask); }
    } else if (name === 'SessionEnd' && a.kind === 'watched') {
      this.left.add(session);
      this.remove(a);
    }
  }

  // ---- heartbeat ---------------------------------------------------------------------------------

  poll() {
    this.readRegistry();
    this.readLocks();
    const now = Date.now();
    for (const a of [...this.agents.values()]) {
      if (!this.agents.has(a.id)) continue;
      if (a.kind !== 'sub') {
        // Covers a transcript that did not exist yet when the session was first seen.
        if (!a.file) {
          const file = a.harness === 'codex' && !a.bound && a.kind === 'managed' ? null : HARNESSES[a.harness].transcriptOf(a.session);
          if (file) this.follow(a, file, { show: a.kind === 'watched' });
        }
        a.tail?.poll();
        if (a.harness === 'claude') this.findSubs(a);
        else if (a.file) this.set(a, { title: codex.nameOf(a.session) || codex.readHead(a.file)?.title || undefined });
        // No sign of life from the hooks yet: most likely it is asking whether to trust the folder.
        if (a.state === 'starting' && now - a.startedAt > START_GRACE) this.set(a, { state: 'attention', activity: LOOK });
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

function samePath(a, b) {
  const plain = p => (process.platform === 'win32' ? path.resolve(String(p)).toLowerCase() : path.resolve(String(p)));
  return plain(a) === plain(b);
}

function readMeta(file) {
  try { return JSON.parse(fs.readFileSync(file.replace(/\.jsonl$/, '.meta.json'), 'utf8')); } catch { return {}; }
}

function isAlive(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; }
}
