// Runs the bridge and the office window together, for start.sh. Both stop when this is stopped
// (Ctrl+C, or closing the terminal) and when the window is closed, unless agents were left working.
import path from 'node:path';
import { spawn } from 'node:child_process';
import { ROOT } from './paths.mjs';
import { ask, readJson } from '../plugin/scripts/office-home.mjs';

const sleep = ms => new Promise(r => setTimeout(r, ms));
/** What the bridge says about itself, or null without one. On a busy computer it may not answer the first time. */
async function health(tries = 3) {
  while (readJson('bridge.json')) {
    try { const r = await ask('/health'); if (r?.ok) return await r.json(); } catch { /* cut off halfway */ }
    if (--tries <= 0) break;
    await sleep(200);
  }
  return null;
}
const working = h => h.agents.filter(a => a.kind === 'managed' && a.state !== 'exited').length;
const isAlive = pid => { try { process.kill(pid, 0); return true; } catch { return false; } };
const until = async (done, ms) => { for (const end = Date.now() + ms; !done() && Date.now() < end;) await sleep(50); return done(); };
// The office must not inherit the identity of a session that this was started from.
const env = Object.fromEntries(Object.entries(process.env).filter(([k]) => k !== 'AI_OFFICE_AGENT'));

let bridge = null; // only when it was started here
let game = null;
const runs = child => !!child?.pid && child.exitCode === null && child.signalCode === null;

/** Asks the bridge to send everyone home and stop. One from before it knew that request is ended directly. */
async function stopBridge() {
  // Only a bridge that answers, or our own while it runs: the number of one that ended may belong to another program by now.
  const pid = (await health())?.pid ?? (runs(bridge) ? bridge.pid : 0);
  if (!pid) return;
  const asked = await ask('/stop', { method: 'POST' });
  if (asked?.status !== 404 && await until(() => !isAlive(pid), 5000)) return;
  try { process.kill(pid); } catch { /* it just stopped */ }
}

let stopping = false;
async function stop(code = 0) {
  if (stopping) return;
  stopping = true;
  console.log('Closing the office and its bridge.');
  // The bridge tells the window to close. A window that is not connected yet does not hear that.
  await Promise.all([stopBridge(), until(() => !runs(game), 2000).then(closed => closed || game.kill())]);
  process.exit(code);
}
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(signal, () => stop());

// ---- the bridge ---------------------------------------------------------------------------------

const running = await health();
if (running?.clients) {
  console.log('The office is already open. Close it first to run it from here.');
  process.exit(1);
}
if (running && working(running)) {
  console.log('Using the bridge that is already running, because agents are working in it.');
} else {
  // One left over from an earlier start may be out of date.
  if (running) await stopBridge();
  // If this process is killed, Windows ends the bridge and the window with it. Elsewhere the channel
  // closes, which tells the bridge to stop and close the window.
  bridge = spawn(process.execPath, [path.join(ROOT, 'bridge', 'server.mjs')], { stdio: ['ignore', 'inherit', 'inherit', 'ipc'], env });
  const end = Date.now() + 15_000;
  while (!stopping && (await health(1))?.pid !== bridge.pid) {
    if (bridge.exitCode !== null || Date.now() > end) {
      console.error('The bridge did not start.');
      bridge.kill();
      process.exit(1);
    }
    await sleep(100);
  }
}

// ---- the window ---------------------------------------------------------------------------------

if (!stopping) {
  // Tests put a script in place of the window.
  const [program, args] = process.env.AI_OFFICE_GAME
    ? [process.execPath, [process.env.AI_OFFICE_GAME]]
    : [readJson('config.json')?.godot, ['--path', path.join(ROOT, 'office')]];
  game = spawn(program, args, { stdio: 'ignore', env });
  game.on('error', e => { console.error(`Godot could not be started: ${e.message}`); stop(1); });
  game.on('exit', closed);
  console.log('The office is open. Close its window or press Ctrl+C here to stop it and the bridge.');
}

/** Whoever chose "Leave them working" keeps the bridge until those agents are done, or until Ctrl+C. */
async function closed() {
  const announce = Date.now() + 3000; // agents that were sent home need a moment to leave
  for (let told = false; !stopping; await sleep(500)) {
    const h = await health();
    if (stopping) return;
    // Silence is no reason to send anyone home: only a bridge that says it is empty is stopped.
    if (!h && runs(bridge)) continue;
    if (!h) process.exit(0);
    if (!h.clients && !working(h)) return stop();
    if (told || Date.now() < announce) continue;
    told = true;
    console.log(`The window is closed, but agents are still working (${working(h)}). Press Ctrl+C to send them home and stop the bridge.`);
  }
}
