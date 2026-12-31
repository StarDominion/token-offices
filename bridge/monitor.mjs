// The robots of the office in Monitor: every session and every subagent has one of its own, which comes and
// goes with it. Nothing is bought or lost here, and nothing is kept: what a robot shows is what its agent
// has done, which is read from the transcript. Takes the place of the crew of Play, see crew.mjs.
import { EventEmitter } from 'node:events';
import { NAMES } from './crew.mjs';

const NOTHING = { tokens: 0, commands: 0, lines: 0 };

/** Raises "changed" when there is something new to show. */
export class Monitor extends EventEmitter {
  /** Needs a way to tell what was done in a transcript so far, see Wallet.measure. */
  constructor(measure) {
    super();
    this.measure = measure;
    this.robots = new Map(); // by agent
    this.lastId = 0;
    /** Nobody has to arrive before there is work, and nobody can be hired. */
    this.arriving = new Set();
    this.price = 0;
    this.shown = '[]';
  }

  view() { return [...this.robots.values()].map(({ file, ...r }) => r); }

  publish() {
    const now = JSON.stringify(this.view());
    if (now === this.shown) return;
    this.shown = now;
    this.emit('changed');
  }

  take(a) {
    const id = String(++this.lastId);
    const taken = new Set([...this.robots.values()].map(r => r.name));
    a.robot = id;
    this.robots.set(a, { id, name: NAMES.find(n => !taken.has(n)) ?? `Unit ${id}`, agent: a.id, ...NOTHING, file: null });
    this.publish();
  }

  release(a) { if (this.robots.delete(a)) this.publish(); }

  rename(a, session) { a.session = session; }

  /** The agent goes on with another conversation. Its robot stays, and counts from the start of that. */
  renew(a, change) {
    change();
    Object.assign(this.robots.get(a), NOTHING, { file: null });
    this.publish();
  }

  /** Everyone has one task, so there is nothing to share out. */
  settle() {}
  catchUp() {}

  /** Notes what was done. A transcript that was not measured yet is about to be, with this in it. */
  work(a, { tokens, commands, lines }) {
    const robot = this.robots.get(a);
    if (robot?.file && robot.file === a.file) {
      robot.tokens += tokens;
      robot.commands += commands;
      robot.lines += lines;
    }
    return tokens;
  }

  /** To be called after every count of the tokens. */
  counted() {
    for (const [a, robot] of this.robots) if (a.file && a.file !== robot.file) Object.assign(robot, this.measure(a.file), { file: a.file });
    this.publish();
  }
}
