// The robots of the office in Play (monitor.mjs has those of Monitor). They are hired once and stay; sessions and subagents are the tasks they
// are given. A robot with several tasks at once keeps switching between them, which costs tokens.
// What each robot has done comes from the hooks and transcripts, so keeping count uses no tokens.
import fs from 'node:fs';
import path from 'node:path';
import { EventEmitter } from 'node:events';
import { OFFICE_HOME } from './paths.mjs';

const LOST_PER_TASK = 0.25; // of the tokens, for every task beyond the first
const PRICE = 50_000;       // of the second robot; every further one costs this much more
const LEVELS = 10;          // after the last one comes the next prestige
export const NAMES = ['Bolt', 'Pixel', 'Rusty', 'Gizmo', 'Sprocket', 'Widget', 'Cog', 'Dynamo', 'Ratchet', 'Turbo', 'Servo', 'Fizz', 'Piston', 'Nibble', 'Tinker', 'Clank'];
const COUNTS = ['paid', 'started', 'ended', 'commands', 'lines', 'tokens'];

/** Only what is being worked on takes a robot's time, not a session that waits for its user. */
const isRunning = a => a.state === 'working';
const keyOf = a => (a.kind === 'sub' ? `${a.session}/${a.key}` : a.session);

/** The part of the tokens that is left when a robot does this many tasks at once. */
export const shareOf = running => Math.max(0, 1 - LOST_PER_TASK * Math.max(0, running - 1));

export const experienceOf = r => r.started * 10 + r.ended * 50 + r.commands + Math.floor(r.lines / 10);

/** Every level takes more than the one before, and every prestige more than the last. */
export function rankOf(experience) {
  for (let prestige = 0; ; prestige++) {
    for (let level = 1; level <= LEVELS; level++) {
      const needed = 100 * level * (prestige + 1);
      if (experience < needed) return { prestige, level, experience, needed };
      experience -= needed;
    }
  }
}

/** Raises "changed" when there is something new to show, and "moved" with a task that went to another robot. */
export class Crew extends EventEmitter {
  constructor(file = path.join(OFFICE_HOME, 'robots.json')) {
    super();
    this.file = file;
    this.tasks = new Set();
    /** The most tasks each robot had at once since tokens were last counted. */
    this.peaks = new Map();
    /** Robots that were hired and are not at their desk yet. They get no work until they are. */
    this.arriving = new Set();
    /** Says whether the user is looking at a task, which then stays where it is. */
    this.isWatched = () => false;
    this.load();
    this.shown = JSON.stringify(this.view());
  }

  load() {
    let saved = null;
    try { saved = JSON.parse(fs.readFileSync(this.file, 'utf8')); } catch (e) {
      // Keep a file we could not read rather than overwriting it.
      if (e.code !== 'ENOENT') try { fs.renameSync(this.file, `${this.file}.unreadable`); } catch { /* leave it */ }
    }
    this.robots = (Array.isArray(saved?.robots) ? saved.robots : []).filter(r => r?.id && r.name).map(r => ({
      id: String(r.id), name: String(r.name), ...Object.fromEntries(COUNTS.map(k => [k, Number.isFinite(r[k]) && r[k] > 0 ? Math.trunc(r[k]) : 0])),
    }));
    /** Which robot has each task that has not ended, also while the office is closed. */
    this.open = new Map(Object.entries(saved?.open ?? {}));
    // The first one comes with the office.
    if (!this.robots.length) this.add(0);
  }

  save() {
    try {
      fs.mkdirSync(path.dirname(this.file), { recursive: true, mode: 0o700 });
      const next = `${this.file}.new`;
      fs.writeFileSync(next, JSON.stringify({ robots: this.robots, open: Object.fromEntries(this.open) }, null, 2));
      fs.renameSync(next, this.file);
    } catch (e) { console.error('robots:', e.message); }
  }

  view() {
    return this.robots.map(r => {
      const running = this.runningAt(r);
      return { ...r, ...rankOf(experienceOf(r)), running, share: shareOf(running), arriving: this.arriving.has(r.id) };
    });
  }

  publish() {
    const now = JSON.stringify(this.view());
    if (now === this.shown) return;
    this.shown = now;
    this.emit('changed');
  }

  // ---- hiring ----------------------------------------------------------------------------------

  get price() { return PRICE * this.robots.length; }

  add(paid) {
    const id = String(Math.max(0, ...this.robots.map(r => Number(r.id) || 0)) + 1);
    const taken = new Set(this.robots.map(r => r.name));
    const name = NAMES.find(n => !taken.has(n)) ?? `Unit ${id}`;
    this.robots.push({ id, name, ...Object.fromEntries(COUNTS.map(k => [k, 0])), paid });
    this.save();
    return id;
  }

  hire() {
    this.arriving.add(this.add(this.price));
    this.publish();
  }

  /** A robot has reached its desk, and takes over work from those with more than one task. */
  ready(id) {
    if (this.arriving.delete(id)) this.settle();
  }

  /** Lets a robot go. The others take over what it was doing. */
  dismiss(id) {
    const robot = this.find(id);
    if (!robot) return;
    if (this.robots.length === 1) throw new Error('The last robot has to stay');
    this.robots = this.robots.filter(r => r !== robot);
    this.peaks.delete(id);
    this.arriving.delete(id);
    const left = [...this.tasks].filter(a => a.robot === id);
    for (const a of left) this.give(a, this.freest());
    for (const [key, owner] of this.open) if (owner === id) this.open.set(key, this.robots[0].id);
    // The new owners are told first, so that nobody holds a task of a robot that is gone.
    for (const a of left) this.emit('moved', a);
    this.save();
    this.settle();
  }

  // ---- tasks -----------------------------------------------------------------------------------

  find(id) { return this.robots.find(r => r.id === id); }
  runningAt(robot) { return this.tasksOf(robot).filter(isRunning).length; }
  tasksOf(robot) { return [...this.tasks].filter(a => a.robot === robot.id); }
  /** Those that can be given work, which is everyone if nobody has arrived. */
  present() {
    const here = this.robots.filter(r => !this.arriving.has(r.id));
    return here.length ? here : this.robots;
  }
  /** From the least to the most busy. What is running counts first. */
  byLoad() {
    const load = new Map(this.present().map(r => [r, this.runningAt(r) * 1000 + this.tasksOf(r).length]));
    return [...load.keys()].sort((a, b) => load.get(a) - load.get(b));
  }
  freest() { return this.byLoad()[0]; }

  give(a, robot) {
    a.robot = robot.id;
    this.open.set(keyOf(a), robot.id);
  }

  /** A robot for a new task: the one that had it before, the one that was asked for, or the least busy. */
  take(a) {
    const before = this.find(this.open.get(keyOf(a)));
    const robot = before ?? this.find(a.robot) ?? this.freest();
    if (!before) robot.started++;
    this.give(a, robot);
    this.tasks.add(a);
    this.save();
    this.settle(a);
  }

  /** A task got its own id only after it was given to a robot. */
  rename(a, session) {
    this.open.delete(keyOf(a));
    a.session = session;
    this.open.set(keyOf(a), a.robot);
    this.save();
  }

  /** One conversation has ended and another begins, for the same robot. */
  renew(a, change) {
    this.release(a);
    change();
    this.take(a);
  }

  /** A task has ended, or was only taken out of the office. */
  release(a, ended = true) {
    if (!this.tasks.delete(a)) return;
    if (ended) this.end(keyOf(a));
    this.save();
    this.settle();
  }

  end(key) {
    const robot = this.find(this.open.get(key));
    if (robot) robot.ended++;
    this.open.delete(key);
  }

  /** Ends the tasks that were finished somewhere else while the office was closed. */
  catchUp() {
    const present = new Set([...this.tasks].map(keyOf));
    for (const key of [...this.open.keys()]) if (!present.has(key)) this.end(key);
    this.save();
    this.publish();
  }

  /** Shares the work out again, so that nobody has two tasks more than somebody else: first what is running, then the rest.
   *  A task that was only just given to a robot stays there. */
  settle(added = null) {
    const moved = new Set();
    const move = (from, to, which) => {
      const task = this.tasksOf(from).findLast(a => which(a) && a !== added && !this.isWatched(a.id));
      if (!task) return false;
      this.give(task, to);
      moved.add(task);
      return true;
    };
    for (;;) {
      const robots = this.byLoad();
      const [idlest, busiest] = [robots[0], robots.at(-1)];
      if (this.runningAt(busiest) - this.runningAt(idlest) < 2 || !move(busiest, idlest, isRunning)) break;
    }
    for (;;) {
      const count = r => this.tasksOf(r).length;
      const robots = this.present().sort((a, b) => count(b) - count(a));
      const least = robots.at(-1);
      if (!robots.some(r => count(r) - count(least) >= 2 && move(r, least, a => !isRunning(a)))) break;
    }
    if (moved.size) this.save();
    for (const r of this.robots) this.peaks.set(r.id, Math.max(this.peaks.get(r.id) ?? 0, this.runningAt(r)));
    this.publish();
    for (const a of moved) this.emit('moved', a);
  }

  // ---- work ------------------------------------------------------------------------------------

  /** Notes what was done for a task. Returns the tokens that are left of what was written. */
  work(a, { tokens, commands, lines }) {
    const robot = this.find(a.robot);
    if (!robot) return tokens;
    const kept = Math.round(tokens * shareOf(this.peaks.get(robot.id) ?? 0));
    robot.tokens += kept;
    robot.commands += commands;
    robot.lines += lines;
    return kept;
  }

  /** To be called after every count of the tokens. */
  counted() {
    const before = this.shown;
    this.publish();
    if (this.shown !== before) this.save();
    this.peaks.clear();
    this.settle();
  }
}
