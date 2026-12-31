import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { after, test } from 'node:test';
import { Monitor } from '../monitor.mjs';
import { Wallet } from '../wallet.mjs';

const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'monitor-'));
after(() => fs.rmSync(tmp, { recursive: true, force: true }));

const agent = (id, more = {}) => ({ id, kind: 'managed', session: `s-${id}`, state: 'working', ...more });

test('every agent has a robot of its own, for as long as it is there', () => {
  const crew = new Monitor(() => ({ tokens: 0, commands: 0, lines: 0 }));
  let changes = 0;
  crew.on('changed', () => changes++);
  const all = ['a', 'b', 'c'].map(id => agent(id, { robot: '1' }));
  for (const a of all) crew.take(a);
  assert.deepEqual(crew.view().map(r => r.agent), ['a', 'b', 'c']);
  assert.equal(new Set(all.map(a => a.robot)).size, 3);
  assert.equal(new Set(crew.view().map(r => r.name)).size, 3);
  crew.release(all[1]);
  assert.deepEqual(crew.view().map(r => r.agent), ['a', 'c']);
  assert.equal(changes, 4);
  // A robot that comes later is not mistaken for one that left.
  const d = agent('d');
  crew.take(d);
  assert.ok(!all.some(a => a.robot === d.robot));
});

test('a robot shows what its own agent did, all of it and once', () => {
  const folder = path.join(tmp, 'projects');
  fs.mkdirSync(folder);
  const file = path.join(folder, 'one.jsonl');
  const reply = (id, output, time = Date.now()) => JSON.stringify({
    type: 'assistant', timestamp: new Date(time).toISOString(), message: { id, usage: { output_tokens: output }, content: [{ type: 'tool_use', id: `t-${id}`, name: 'Bash', input: {} }] },
  }) + '\n';
  // From before there was an office: that is no money, but it is what the agent did.
  fs.writeFileSync(file, reply('m1', 100));
  const wallet = new Wallet(folder, path.join(tmp, 'wallet.json'), path.join(tmp, 'codex'));
  const crew = new Monitor(f => wallet.measure(f));
  const a = agent('a', { file });
  wallet.pays = (_, gain) => crew.work(a, gain);
  const count = () => { wallet.poll(); crew.counted(); return crew.view().map(r => [r.tokens, r.commands]); };
  crew.take(a);
  // More is written before the first count, and after it.
  fs.appendFileSync(file, reply('m2', 20));
  assert.deepEqual([count(), wallet.earned], [[[120, 2]], 20]);
  fs.appendFileSync(file, reply('m3', 3));
  assert.deepEqual([count(), wallet.earned], [[[123, 3]], 23]);
  assert.deepEqual(count(), [[123, 3]]);
  // Two at once lose nothing.
  crew.take(agent('b'));
  fs.appendFileSync(file, reply('m4', 1000));
  assert.deepEqual([count()[0], wallet.earned], [[1123, 4], 1023]);

  // After /clear it is another conversation, at the same desk.
  const { robot } = a;
  crew.renew(a, () => { a.session = 'next'; a.file = null; });
  assert.deepEqual([a.robot, count()[0]], [robot, [0, 0]]);
  a.file = path.join(folder, 'two.jsonl');
  fs.writeFileSync(a.file, reply('m5', 7));
  assert.deepEqual(count()[0], [7, 1]);
});
