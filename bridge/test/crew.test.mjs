import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { after, test } from 'node:test';
import { Crew, experienceOf, rankOf, shareOf } from '../crew.mjs';
import { linesAdded } from '../wallet.mjs';

const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'crew-'));
after(() => fs.rmSync(tmp, { recursive: true, force: true }));

let files = 0;
const newFile = () => path.join(tmp, `${++files}.json`);
const hire = crew => { crew.hire(); crew.ready(crew.robots.at(-1).id); };
const newCrew = (robots = 1, file = newFile()) => {
  const crew = new Crew(file);
  while (crew.robots.length < robots) hire(crew);
  return crew;
};
let ids = 0;
const task = (crew, state = 'working', more = {}) => {
  const a = { id: `a${++ids}`, kind: 'managed', session: `s${ids}`, state, ...more };
  crew.take(a);
  return a;
};
const set = (crew, a, state) => { a.state = state; crew.settle(); };
const loads = crew => crew.view().map(r => r.running);

test('every task beyond the first costs a quarter of the tokens', () => {
  assert.deepEqual([0, 1, 2, 3, 4, 5, 9].map(shareOf), [1, 1, 0.75, 0.5, 0.25, 0, 0]);
  const crew = newCrew(1);
  const a = task(crew);
  assert.equal(crew.work(a, { tokens: 1000, commands: 0, lines: 0 }), 1000);
  const b = task(crew);
  assert.equal(crew.work(a, { tokens: 1000, commands: 2, lines: 30 }), 750);
  // The last tokens of a task are counted just after it stops.
  set(crew, b, 'idle');
  assert.equal(crew.work(b, { tokens: 1000, commands: 0, lines: 0 }), 750);
  crew.counted();
  assert.equal(crew.work(a, { tokens: 1000, commands: 0, lines: 0 }), 1000);
  const [{ tokens, commands, lines }] = crew.view();
  assert.deepEqual({ tokens, commands, lines }, { tokens: 3500, commands: 2, lines: 30 });
});

test('only robots with too much to do lose tokens', () => {
  const crew = newCrew(2);
  const all = [task(crew), task(crew), task(crew)];
  assert.deepEqual(loads(crew).sort(), [1, 2]);
  const kept = all.map(a => crew.work(a, { tokens: 100, commands: 0, lines: 0 })).sort((a, b) => a - b);
  assert.deepEqual(kept, [75, 75, 100]);
});

test('work is shared out again when a robot is free, but not what the user is looking at', () => {
  const crew = newCrew(2);
  const [a, b, c, d] = [task(crew, 'idle'), task(crew, 'idle'), task(crew, 'idle'), task(crew, 'idle')];
  assert.deepEqual([a.robot, b.robot, c.robot, d.robot], ['1', '2', '1', '2']);
  const moved = [];
  crew.on('moved', x => moved.push(x));
  crew.isWatched = id => id === c.id;
  set(crew, a, 'working');
  set(crew, c, 'working');
  // One that waits goes the other way, so that both keep two.
  assert.deepEqual([a.robot, b.robot, c.robot, d.robot], ['2', '2', '1', '1']);
  assert.deepEqual(moved, [a, d]);
  crew.isWatched = () => true;
  set(crew, a, 'idle');
  const e = task(crew, 'working', { robot: '1' });
  assert.equal(e.robot, '1');
  assert.deepEqual(loads(crew), [2, 0]);
  crew.isWatched = () => false;
  crew.settle();
  assert.deepEqual(loads(crew), [1, 1]);
});

test('a new robot takes tasks from those with more than one, once it is at its desk', () => {
  const crew = newCrew(1);
  const all = [task(crew), task(crew), task(crew, 'idle'), task(crew, 'attention')];
  crew.hire();
  const counts = () => crew.robots.map(r => crew.tasksOf(r).length);
  assert.deepEqual([counts(), crew.view().map(r => r.arriving)], [[4, 0], [false, true]]);
  all.push(task(crew));
  crew.counted();
  assert.deepEqual(counts(), [5, 0]);
  crew.ready('2');
  assert.deepEqual([loads(crew), counts()], [[2, 1], [3, 2]]);
  assert.equal(crew.view()[1].arriving, false);
  hire(crew);
  assert.deepEqual([loads(crew), counts().sort()], [[1, 1, 1], [1, 2, 2]]);

  // A single task stays where it is, and so does the one that the user looks at.
  const other = newCrew(1);
  const [one] = [task(other)];
  hire(other);
  assert.equal(one.robot, '1');
  const third = newCrew(1);
  const [x, y] = [task(third, 'idle'), task(third, 'idle')];
  third.isWatched = id => id === y.id;
  hire(third);
  assert.deepEqual([x.robot, y.robot], ['2', '1']);
});

test('a task stays with the robot that the user gave it to', () => {
  const crew = newCrew(2);
  const [a, b] = [task(crew, 'working', { robot: '1' }), task(crew, 'starting', { robot: '1' })];
  assert.deepEqual([a.robot, b.robot], ['1', '1']);
  // Not when it has more than enough, but then an older one goes.
  const c = task(crew, 'idle', { robot: '1' });
  assert.deepEqual([a.robot, b.robot, c.robot], ['1', '2', '1']);
});

test('hiring gets more expensive, and a robot that is let go hands over its tasks', () => {
  const crew = newCrew(1);
  assert.equal(crew.price, 50_000);
  assert.throws(() => crew.dismiss('1'));
  crew.hire();
  crew.hire();
  assert.deepEqual(crew.view().map(r => r.paid), [0, 50_000, 100_000]);
  assert.equal(crew.price, 150_000);
  assert.equal(new Set(crew.robots.map(r => r.name)).size, 3);
  const a = task(crew, 'working', { robot: '3' });
  crew.dismiss('3');
  assert.notEqual(a.robot, '3');
  assert.deepEqual(loads(crew), [1, 0]);
});

test('sessions are counted once, also when the office was closed in between', () => {
  const file = newFile();
  const crew = newCrew(2, file);
  const [a, b, c] = [task(crew), task(crew), task(crew)];
  crew.release(a);
  crew.release(c, false); // only hidden: it goes on outside
  assert.deepEqual(crew.view().map(r => [r.started, r.ended]), [[2, 1], [1, 0]]);

  const next = new Crew(file);
  const again = { ...b, robot: undefined };
  next.take(again);
  assert.equal(again.robot, b.robot);
  next.catchUp();
  assert.deepEqual(next.view().map(r => [r.started, r.ended]), [[2, 2], [1, 0]]);
  assert.deepEqual(new Crew(file).view().map(r => [r.started, r.ended]), [[2, 2], [1, 0]]);
});

test('a file that cannot be read is kept', () => {
  const file = newFile();
  fs.writeFileSync(file, '{"robots": [');
  assert.equal(new Crew(file).robots.length, 1);
  assert.equal(fs.readFileSync(`${file}.unreadable`, 'utf8'), '{"robots": [');
});

test('experience adds up to levels and then to prestige', () => {
  assert.equal(experienceOf({ started: 1, ended: 1, commands: 68, lines: 95 }), 137);
  assert.deepEqual(rankOf(0), { prestige: 0, level: 1, experience: 0, needed: 100 });
  assert.deepEqual(rankOf(137), { prestige: 0, level: 2, experience: 37, needed: 200 });
  assert.equal(rankOf(5499).level, 10);
  assert.deepEqual(rankOf(5500), { prestige: 1, level: 1, experience: 0, needed: 200 });
  assert.deepEqual(rankOf(5500 + 11_000), { prestige: 2, level: 1, experience: 0, needed: 300 });
});

test('only new lines count as written', () => {
  assert.equal(linesAdded('Write', { content: 'a\nb\n\nc\n' }), 4);
  assert.equal(linesAdded('Edit', { old_string: 'a\nb\nc', new_string: 'a\nB\nc\nd' }), 2);
  assert.equal(linesAdded('Edit', { old_string: 'x', new_string: 'x\nx' }), 1);
  assert.equal(linesAdded('Edit', { old_string: 'a\nb', new_string: '' }), 0);
  assert.equal(linesAdded('Bash', { command: 'ls' }), 0);
  assert.equal(linesAdded('Write', undefined), 0);
});
