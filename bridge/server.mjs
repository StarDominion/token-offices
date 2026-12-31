// The bridge between Claude Code or Codex and the 3D office. Listens on this computer only.
//   POST /hook   events from the plugin
//   GET  /health is the bridge up?
//   POST /stop   send everyone home, close the office and stop
//   WS   /       the office itself
// Every request needs the random token in ~/.ai-office/bridge.json. Whoever holds it can start
// sessions and type into them, so requests that come from a web page are refused outright.
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { randomBytes, timingSafeEqual } from 'node:crypto';
import { WebSocketServer } from 'ws';
import { OFFICE_HOME, ROOT, STATE_FILE } from './paths.mjs';
import { Crew } from './crew.mjs';
import { HARNESSES, Office } from './office.mjs';
import { Monitor } from './monitor.mjs';
import { listProjects } from './projects.mjs';
import { openSave } from './saves.mjs';
import { Wallet } from './wallet.mjs';

const IDLE_EXIT = 90_000;
const CATCH_UP = 3_000;
const MAX_HOOK = 8 * 1024 * 1024;

// Started by the office window there is no console to print to.
if (process.argv.includes('--log')) {
  fs.mkdirSync(OFFICE_HOME, { recursive: true });
  const log = fs.createWriteStream(`${OFFICE_HOME}/bridge.log`);
  console.log = console.error = (...args) => log.write(`${new Date().toISOString()} ${args.map(x => x?.stack || x).join(' ')}\n`);
}

async function alreadyRunning() {
  try {
    const s = JSON.parse(fs.readFileSync(STATE_FILE, 'utf8'));
    const r = await fetch(`http://127.0.0.1:${s.port}/health`, { headers: { authorization: `Bearer ${s.token}` }, signal: AbortSignal.timeout(1500) });
    return r.ok;
  } catch { return false; }
}

if (await alreadyRunning()) {
  console.log('The office bridge is already running.');
  process.exit(0);
}

const token = randomBytes(32).toString('hex');
const expected = Buffer.from(`Bearer ${token}`);
const allowed = req => {
  const got = Buffer.from(String(req.headers.authorization || ''));
  return !req.headers.origin && got.length === expected.length && timingSafeEqual(got, expected);
};

const office = new Office();
const wallet = new Wallet();
const clients = new Set();
/** Which kinds of agent can be started on this computer. */
const installed = () => Object.fromEntries(Object.entries(HARNESSES).map(([id, h]) => [id, !!h.find()]));
const send = (ws, msg) => { if (ws.readyState === 1) ws.send(JSON.stringify(msg)); };
const robots = () => ({ robots: crew.view(), price: crew.price });
/** A window in which nobody has chosen a mode yet only needs to hear when to close. */
const broadcast = msg => { const s = JSON.stringify(msg); for (const ws of clients) if (ws.readyState === 1 && (ws.inside || msg.t === 'quit')) ws.send(s); };

/** The ways to use the office, by who works in it. */
const MODES = { play: folder => new Crew(path.join(folder, 'robots.json')), monitor: () => new Monitor(file => wallet.measure(file)) };
let save, crew;
/** What was earned since the save that is open was made. */
const earned = () => wallet.earned - save.base;
function run(mode, id = '') {
  if (crew) count(); // what was written until now belongs to the robots from before
  save = openSave(mode, id, wallet.earned);
  crew?.removeAllListeners();
  crew = MODES[mode](save.folder);
  crew.isWatched = id => [...clients].some(ws => ws.focus === id);
  crew.on('changed', () => broadcast({ t: 'robots', ...robots() }));
  office.employ(crew);
  crew.counted();
  // By now every session that is still there has been found.
  setTimeout(() => crew.catchUp(), CATCH_UP);
}
// Monitor leaves no traces, so that is what goes on until someone has chosen.
run('monitor');

const server = http.createServer((req, res) => {
  const reply = (code, body = {}) => { res.writeHead(code, { 'content-type': 'application/json' }); res.end(JSON.stringify(body)); };
  if (!allowed(req)) return reply(403);
  if (req.method === 'GET' && req.url === '/health') {
    return reply(200, { ok: true, pid: process.pid, ...installed(), clients: clients.size, agents: [...office.agents.values()].map(a => office.view(a)) });
  }
  if (req.method === 'POST' && req.url === '/stop') {
    reply(200);
    stop();
    return;
  }
  if (req.method === 'POST' && req.url === '/hook') {
    const parts = [];
    let size = 0;
    req.on('data', d => { size += d.length; if (size > MAX_HOOK) req.destroy(); else parts.push(d); });
    req.on('end', () => {
      try { office.hook(JSON.parse(Buffer.concat(parts).toString('utf8')), req.headers['x-office-agent'], req.headers['x-office-harness']); } catch (e) { console.error('hook:', e.message); }
      reply(200);
    });
    return;
  }
  reply(404);
});

const wss = new WebSocketServer({ noServer: true, maxPayload: 4 * 1024 * 1024 });
server.on('upgrade', (req, socket, head) => {
  if (!allowed(req)) { socket.end('HTTP/1.1 403 Forbidden\r\n\r\n'); return; }
  wss.handleUpgrade(req, socket, head, ws => {
    clients.add(ws);
    ws.on('close', () => {
      clients.delete(ws);
      // Nobody is left to see robots walk to their desks.
      if (!clients.size) for (const id of [...crew.arriving]) crew.ready(id);
    });
    ws.on('error', e => console.error('client:', e.message));
    ws.on('message', data => { try { command(ws, JSON.parse(data)); } catch (e) { send(ws, { t: 'error', message: e.message }); } });
    // The window asks for a mode once the user has chosen one.
    if (!req.url.endsWith('?wait')) try { enter(ws, 'play'); } catch (e) { send(ws, { t: 'error', message: e.message }); }
  });
});

/** Shows the office to a window, in the mode and with the save that it wants. */
function enter(ws, mode, id = '') {
  if (!Object.hasOwn(MODES, mode)) throw new Error(`Unknown mode: ${mode}`);
  if (mode !== save.mode || id !== save.id) {
    if ([...clients].some(other => other !== ws && other.inside)) throw new Error('The office is already open with another save, in another window. Close that one first.');
    run(mode, id);
  }
  ws.inside = true;
  send(ws, { t: 'hello', mode, save: save.id, ...installed(), earned: earned(), ...robots(), agents: [...office.agents.values()].map(a => office.view(a)) });
  for (const a of office.agents.values()) send(ws, { t: 'screen', id: a.id, ...a.screen.frame(true) });
}

function command(ws, m) {
  switch (m.t) {
    case 'mode': enter(ws, m.mode, m.save); break;
    case 'spawn': {
      const a = office.spawn(m);
      send(ws, { t: 'spawned', id: a.id, ref: m.ref ?? '' });
      break;
    }
    case 'input': office.input(m.id, m.data); break;
    case 'paste': office.paste(m.id, m.text); break;
    case 'scroll': office.scroll(m.id, Math.trunc(m.lines)); break;
    case 'focus': ws.focus = m.id; crew.settle(); break;
    case 'hire': crew.hire(); break;
    case 'ready': crew.ready(m.id); break;
    case 'dismiss': crew.dismiss(m.id); break;
    case 'close': office.close(m.id); break;
    case 'close_all': office.closeAll(); break;
    case 'projects': send(ws, { t: 'projects', projects: listProjects() }); break;
    default: throw new Error(`Unknown command: ${m.t}`);
  }
}

office.on('agent', agent => broadcast({ t: 'agent', agent }));
office.on('gone', id => broadcast({ t: 'gone', id }));
wallet.on('earned', files => {
  // By robot: the tokens that were written, and what is left of them.
  const gains = {};
  for (const [file, { tokens, kept }] of files) {
    const robot = office.byFile(file)?.robot;
    if (!robot || !tokens) continue;
    const gain = gains[robot] ??= { written: 0, kept: 0 };
    gain.written += tokens;
    gain.kept += kept;
  }
  broadcast({ t: 'wallet', earned: earned(), gains });
});

// The screen you are sitting at updates at 30 fps; the ones across the room do not need to.
let tick = 0;
setInterval(() => {
  tick++;
  if (!clients.size) return;
  const focused = new Set([...clients].map(ws => ws.focus));
  for (const a of office.agents.values()) {
    if (!a.screen || (tick % 6 && !focused.has(a.id))) continue;
    const f = a.screen.frame();
    if (f) broadcast({ t: 'screen', id: a.id, ...f });
  }
}, 33);

const poll = () => { try { office.poll(); } catch (e) { console.error('poll:', e); } };
setInterval(poll, 700);
const count = () => { try { wallet.poll(); crew.counted(); } catch (e) { console.error('wallet:', e); } };
setInterval(count, 2000);

// Nobody watching and nobody working: go home.
let quietSince = Date.now();
setInterval(() => {
  if (clients.size || office.managedCount) quietSince = Date.now();
  else if (Date.now() - quietSince > IDLE_EXIT) stop();
}, 5000);

let stopping = false;
async function stop() {
  if (stopping) return;
  stopping = true;
  count();
  broadcast({ t: 'quit' });
  office.closeAll();
  for (const end = Date.now() + 3000; (clients.size || office.managedCount) && Date.now() < end;) await new Promise(r => setTimeout(r, 50));
  try { if (JSON.parse(fs.readFileSync(STATE_FILE, 'utf8')).pid === process.pid) fs.unlinkSync(STATE_FILE); } catch { /* already gone */ }
  process.exit(0);
}
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(signal, stop);
// Started by start.mjs: do not outlive it, however it ended.
process.on('disconnect', stop);

server.listen(0, '127.0.0.1', () => {
  poll();
  // What was written while the office was closed is paid in full, since no robot had a part in it.
  count();
  wallet.pays = (file, gain) => { const a = office.byFile(file); return a ? crew.work(a, gain) : gain.tokens; };
  fs.mkdirSync(OFFICE_HOME, { recursive: true, mode: 0o700 });
  const tmp = `${STATE_FILE}.${process.pid}`;
  fs.writeFileSync(tmp, JSON.stringify({ port: server.address().port, token, pid: process.pid, root: ROOT }), { mode: 0o600 });
  fs.renameSync(tmp, STATE_FILE);
  console.log(`Office bridge on 127.0.0.1:${server.address().port}`);
});
