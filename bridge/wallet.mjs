// The money of the office: tokens that Claude Code and Codex wrote on this computer, in the office or not. On the
// way it also counts the commands that were run and the lines that were written, for the robots.
// Counted from the transcripts, also for the time the office was closed. The office window keeps
// track of what was spent; this side only ever adds.
import fs from 'node:fs';
import path from 'node:path';
import { EventEmitter } from 'node:events';
import { SESSIONS, isTool, linesWritten, threadOf } from './codex.mjs';
import { CLAUDE_HOME, OFFICE_HOME } from './paths.mjs';

const MOST_AT_ONCE = 64 * 1024 * 1024;
const COPY_AGE = 5_000; // an entry this much older than its file was copied there from another conversation

/** What one response is worth: the tokens that were written. What was read to write it does not count. */
export function worthOf(usage) {
  const written = usage?.output_tokens;
  return Number.isFinite(written) && written > 0 ? Math.trunc(written) : 0;
}

const linesOf = text => (typeof text === 'string' && text ? text.replace(/\r?\n$/, '').split(/\r?\n/) : []);

/** How many lines a tool call adds to a file: all of a new file, or those of an edit that were not there before. */
export function linesAdded(name, input = {}) {
  if (name === 'Write') return linesOf(input?.content).length;
  if (name === 'NotebookEdit') return input?.edit_mode === 'delete' ? 0 : linesOf(input?.new_source).length;
  if (name !== 'Edit') return 0;
  const old = new Map();
  for (const l of linesOf(input?.old_string)) old.set(l, (old.get(l) ?? 0) + 1);
  return linesOf(input?.new_string).filter(l => { const n = old.get(l) ?? 0; old.set(l, n - 1); return n <= 0; }).length;
}

export class Wallet extends EventEmitter {
  constructor(folder = path.join(CLAUDE_HOME, 'projects'), file = path.join(OFFICE_HOME, 'wallet.json'), codexFolder = SESSIONS) {
    super();
    this.folders = { claude: folder, codex: codexFolder };
    this.file = file;
    /** Lines in tool calls that have no result yet. A call that is refused or fails adds none. */
    this.pending = new Map();
    /** Decides how many of the tokens in a transcript are kept. */
    this.pays = (_, gain) => gain.tokens;
    this.load();
  }

  load() {
    let saved = null;
    try { saved = JSON.parse(fs.readFileSync(this.file, 'utf8')); } catch (e) {
      // Keep a wallet we could not read rather than overwriting it.
      if (e.code !== 'ENOENT') try { fs.renameSync(this.file, `${this.file}.unreadable`); } catch { /* leave it */ }
    }
    this.earned = Number.isFinite(saved?.earned) ? saved.earned : 0;
    this.since = Number.isFinite(saved?.since) ? saved.since : Date.now();
    /** For each transcript: how far it was read, and the last response with what was paid for it. */
    this.read = new Map(Object.entries(saved?.read ?? {}));
    if (saved?.codex) return;
    // What was used before there was an office does not count, nor what Codex did before the office knew it.
    for (const { name, size, harness } of this.transcripts()) if (!saved || harness === 'codex') this.read.set(name, { at: size });
    this.save();
  }

  transcripts() {
    const all = [];
    for (const [harness, folder] of Object.entries(this.folders)) {
      let names = [];
      try { names = fs.readdirSync(folder, { recursive: true }); } catch { continue; }
      for (const name of names) {
        if (harness === 'codex' ? !threadOf(name) : !name.endsWith('.jsonl')) continue;
        const file = path.join(folder, name);
        try {
          const s = fs.statSync(file);
          all.push({ name: harness === 'codex' ? `codex:${name}` : name, file, harness, size: s.size, born: s.birthtimeMs });
        } catch { /* deleted just now */ }
      }
    }
    return all;
  }

  /** Counts what is new. Raises "earned" with { tokens, commands, lines, kept } for each transcript that has more. */
  poll() {
    const gains = new Map();
    let moved = false;
    const all = this.transcripts();
    for (const t of all) {
      const known = this.read.get(t.name) ?? { at: 0 };
      if (t.size === known.at) continue;
      // Codex can write a file anew, with the same things in it.
      if (t.size < known.at) known.at = t.harness === 'codex' ? t.size : 0;
      this.read.set(t.name, known);
      moved = true;
      const gain = { tokens: 0, commands: 0, lines: 0 };
      this.count(t, known, gain);
      if (!gain.tokens && !gain.commands && !gain.lines) continue;
      gains.set(t.file, { ...gain, kept: this.pays(t.file, gain) });
    }
    if (!moved) return;
    const present = new Set(all.map(t => t.name));
    for (const name of this.read.keys()) if (!present.has(name)) this.read.delete(name);
    for (const { kept } of gains.values()) this.earned += kept;
    this.save();
    if (gains.size) this.emit('earned', gains);
  }

  /** Everything that was done in one transcript up to where it was counted, also before there was an office. */
  measure(file) {
    const same = f => (process.platform === 'win32' ? path.resolve(f).toLowerCase() : path.resolve(f));
    const gain = { tokens: 0, commands: 0, lines: 0 };
    const t = this.transcripts().find(x => same(x.file) === same(file));
    if (!t) return gain;
    const { pending } = this;
    this.pending = new Map();
    this.count({ ...t, size: this.read.get(t.name)?.at ?? 0, whole: true }, { at: 0 }, gain);
    this.pending = pending;
    return gain;
  }

  count(t, known, gain) {
    while (known.at < t.size) {
      const chunk = Buffer.alloc(Math.min(t.size - known.at, MOST_AT_ONCE));
      let fd;
      let got = 0;
      try {
        fd = fs.openSync(t.file, 'r');
        got = fs.readSync(fd, chunk, 0, chunk.length, known.at);
      } catch { return; } finally { if (fd !== undefined) fs.closeSync(fd); }
      const end = chunk.subarray(0, got).lastIndexOf(10) + 1;
      if (end === 0) {
        // Half a line: wait for the rest of it, unless it is too long to be a response.
        if (got < MOST_AT_ONCE) return;
        known.at += got;
        continue;
      }
      known.at += end;
      for (let from = 0; from < end;) {
        const to = chunk.indexOf(10, from);
        const line = chunk.subarray(from, to);
        from = to + 1;
        if (t.harness === 'codex') { if (line.includes('"token_usage_record"') || line.includes('"item_completed"')) this.lookCodex(line, t, known, gain); }
        else if (line.includes('"usage"') || this.pending.size && line.includes('"tool_result"')) this.look(line, t, known, gain);
      }
    }
  }

  look(line, t, known, gain) {
    let entry;
    try { entry = JSON.parse(line.toString('utf8')); } catch { return; }
    const time = Date.parse(entry?.timestamp);
    if (!t.whole && time < this.since || time < t.born - COPY_AGE) return;
    const parts = Array.isArray(entry?.message?.content) ? entry.message.content : [];
    if (entry?.type === 'user') {
      for (const { tool_use_id: call, is_error: failed } of parts) {
        if (!failed) gain.lines += this.pending.get(call) ?? 0;
        this.pending.delete(call);
      }
      return;
    }
    const id = entry?.message?.id;
    if (entry?.type !== 'assistant' || !id) return;
    for (const { type, id: call, name, input } of parts) {
      if (type !== 'tool_use') continue;
      gain.commands++;
      const lines = linesAdded(name, input);
      if (lines) this.pending.set(call, lines);
    }
    // A response takes several lines, one for each part of it, and each repeats the usage so far.
    const worth = worthOf(entry.message.usage);
    const paid = known.id === id ? known.paid : 0;
    if (worth <= paid) return;
    known.id = id;
    known.paid = worth;
    gain.tokens += worth - paid;
  }

  /** Codex notes the usage of each response once, and what a tool has done when it is finished. */
  lookCodex(line, t, known, gain) {
    let entry;
    try { entry = JSON.parse(line.toString('utf8')); } catch { return; }
    const p = entry?.payload;
    if (!p || !t.whole && Date.parse(entry.timestamp) < this.since || p.thread_id !== threadOf(t.name)) return;
    if (entry.type === 'token_usage_record') {
      if (known.id === p.response_id) return;
      known.id = p.response_id;
      gain.tokens += worthOf(p.usage);
    } else if (p.type === 'item_completed' && isTool(p.item)) {
      gain.commands++;
      gain.lines += linesWritten(p.item);
    }
  }

  save() {
    try {
      fs.mkdirSync(path.dirname(this.file), { recursive: true, mode: 0o700 });
      const next = `${this.file}.new`;
      fs.writeFileSync(next, JSON.stringify({ earned: this.earned, since: this.since, codex: true, read: Object.fromEntries(this.read) }));
      fs.renameSync(next, this.file);
    } catch (e) { console.error('wallet:', e.message); }
  }
}
