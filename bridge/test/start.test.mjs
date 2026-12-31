// start.sh keeps the bridge and the window together. Runs in a terminal of its own, so that Ctrl+C is a real one.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { describe, test } from 'node:test';
import pty from 'node-pty';
import WebSocket from 'ws';

const here = import.meta.dirname;
const isWin = process.platform === 'win32';
// A number is soon given to another program, so whoever was seen to be gone stays gone.
const ended = new Set();
const watched = new Set();
const alive = pid => {
  watched.add(pid);
  if (!ended.has(pid)) try { process.kill(pid, 0); } catch { ended.add(pid); }
  return !ended.has(pid);
};
setInterval(() => watched.forEach(alive), 20).unref();
const wait = async (what, fn, ms = 12_000) => {
  for (const end = Date.now() + ms; ;) {
    const v = await fn();
    if (v) return v;
    if (Date.now() > end) assert.fail(`timed out waiting for ${what}`);
    await new Promise(r => setTimeout(r, 50));
  }
};

/** Starts everything in a folder of its own and hands over what a test needs to look at. */
async function office(t, { inTerminal = true } = {}) {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'office-start-'));
  const home = path.join(tmp, 'home');
  fs.mkdirSync(home);
  const fake = path.join(tmp, isWin ? 'claude.cmd' : 'claude');
  fs.writeFileSync(fake, isWin ? `@"${process.execPath}" "${path.join(here, 'fake-claude.mjs')}" %*\r\n` : `#!/bin/sh\nexec "${process.execPath}" "${path.join(here, 'fake-claude.mjs')}" "$@"\n`, { mode: 0o755 });
  const env = { ...process.env, AI_OFFICE_HOME: home, CLAUDE_CONFIG_DIR: path.join(tmp, 'claude'), CODEX_HOME: path.join(tmp, 'codex'), AI_OFFICE_CLAUDE: fake, AI_OFFICE_GAME: path.join(here, 'fake-game.mjs') };
  const o = { home, text: '', ended: false };
  o.run = () => {
    o.ended = false;
    const script = path.join(here, '..', 'start.mjs');
    if (!inTerminal) { o.term = spawn(process.execPath, [script], { cwd: tmp, env, stdio: 'ignore' }); return; }
    o.term = pty.spawn(process.execPath, [script], { cols: 200, rows: 30, cwd: tmp, env });
    o.term.onData(d => { o.text += d; });
    o.term.onExit(() => { o.ended = true; });
  };
  o.health = async () => {
    try {
      const s = JSON.parse(fs.readFileSync(path.join(home, 'bridge.json'), 'utf8'));
      return await (await fetch(`http://127.0.0.1:${s.port}/health`, { headers: { authorization: `Bearer ${s.token}` } })).json();
    } catch { return null; }
  };
  o.open = async () => {
    o.run();
    o.bridge = (await wait('the window', async () => { const h = await o.health(); return h?.clients && h; })).pid;
    o.game = await wait('the window', () => Number(fs.readFileSync(path.join(home, 'game.pid'), 'utf8')));
    for (const pid of [o.bridge, o.game, o.term.pid]) { ended.delete(pid); alive(pid); }
  };
  o.gone = async () => {
    await wait('everything to stop', () => !alive(o.bridge) && !alive(o.game) && !alive(o.term.pid));
    if (inTerminal) assert.equal(fs.existsSync(path.join(home, 'bridge.json')), false);
  };
  o.addAgent = async () => {
    const s = JSON.parse(fs.readFileSync(path.join(home, 'bridge.json'), 'utf8'));
    const ws = new WebSocket(`ws://127.0.0.1:${s.port}`, { headers: { authorization: `Bearer ${s.token}` } });
    await new Promise(r => ws.on('open', r));
    ws.send(JSON.stringify({ t: 'spawn', cwd: tmp }));
    await wait('the agent', async () => (await o.health()).agents.some(a => a.kind === 'managed'));
    ws.close();
    await wait('leaving', async () => (await o.health()).clients === 1);
  };
  t.after(async () => {
    for (const pid of [o.term?.pid, o.game, o.bridge]) if (pid && alive(pid)) process.kill(pid);
    await new Promise(r => setTimeout(r, 300));
    fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 });
  });
  await o.open();
  return o;
}

describe('start.mjs', { concurrency: true }, () => {
  test('Ctrl+C closes the window and the bridge', async t => {
    const o = await office(t);
    o.term.write('\x03');
    await o.gone();
  });

  test('closing the window stops the bridge', async t => {
    const o = await office(t);
    fs.writeFileSync(path.join(o.home, 'close'), '');
    await o.gone();
  });

  test('agents left working keep the bridge until Ctrl+C', async t => {
    const o = await office(t);
    await o.addAgent();
    fs.writeFileSync(path.join(o.home, 'close'), '');
    await wait('the message', () => o.text.includes('still working (1)'));
    assert.ok(alive(o.bridge));
    o.term.write('\x03');
    await o.gone();
  });

  test('nothing stays behind when it is killed', async t => {
    const o = await office(t, { inTerminal: false });
    process.kill(o.term.pid, 'SIGKILL');
    await o.gone();
  });

  test('a second start leaves the open office alone', async t => {
    const o = await office(t);
    const first = o.term;
    o.text = '';
    o.run();
    await wait('the second to end', () => o.ended);
    assert.match(o.text, /already open/);
    assert.ok(alive(o.bridge) && alive(o.game));
    o.term = first;
    first.write('\x03');
    await o.gone();
  });
});
