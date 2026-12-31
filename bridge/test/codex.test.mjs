import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { after, before, test } from 'node:test';
import WebSocket from 'ws';

const here = import.meta.dirname;
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'office-codex-'));
const codexHome = path.join(tmp, 'codex');
const work = path.join(tmp, 'my project');
const today = new Date();
const folder = path.join(codexHome, 'sessions', String(today.getFullYear()), String(today.getMonth() + 1).padStart(2, '0'), String(today.getDate()).padStart(2, '0'));
process.env.CODEX_HOME = codexHome;
const codex = await import('../codex.mjs');
let bridge, state, ws, locks;
const inbox = [];

const wait = async (what, fn, ms = 8000) => {
  const end = Date.now() + ms;
  for (;;) {
    const v = fn();
    if (v) return v;
    if (Date.now() > end) assert.fail(`timed out waiting for ${what}`);
    await new Promise(r => setTimeout(r, 40));
  }
};
const latest = id => inbox.filter(m => m.t === 'agent' && m.agent.id === id).at(-1)?.agent;
const seen = id => inbox.filter(m => m.t === 'agent' && m.agent.id === id).map(m => m.agent);
const gone = id => inbox.some(m => m.t === 'gone' && m.id === id);
const screens = id => inbox.filter(m => m.t === 'screen' && m.id === id).flatMap(m => Object.values(m.lines)).map(runs => runs.map(r => r[1]).join('')).join('\n');
const send = m => ws.send(JSON.stringify(m));
const robot = () => inbox.filter(m => m.t === 'robots').at(-1)?.robots[0] ?? inbox.find(m => m.t === 'hello').robots[0];
const hook = (session, name, extra = {}) => fetch(`http://127.0.0.1:${state.port}/hook`, {
  method: 'POST', body: JSON.stringify({ hook_event_name: name, session_id: session, cwd: work, ...extra }),
  headers: { authorization: `Bearer ${state.token}`, 'x-office-harness': 'codex' },
});
let refs = 0;
const desk = async options => {
  const ref = `r${++refs}`;
  send({ t: 'spawn', harness: 'codex', cwd: work, ref, ...options });
  const { id } = await wait('spawned', () => inbox.find(m => m.t === 'spawned' && m.ref === ref));
  send({ t: 'focus', id });
  return id;
};
const type = (id, text) => send({ t: 'input', id, data: text });
const leave = async id => { type(id, '\x03'); await wait('leaving', () => gone(id)); };

/** A conversation that some other Codex has open. */
const idFor = n => `${Date.now().toString(16).padStart(12, '0').replace(/^(.{8})/, '$1-')}-7000-8000-${String(n).padStart(12, '0')}`;
const rollout = (id, meta, entries) => {
  const file = path.join(folder, `rollout-2026-01-01T00-00-00-${id}.jsonl`);
  let ordinal = 0;
  const add = (kind, payload) => fs.appendFileSync(file, JSON.stringify({ timestamp: new Date().toISOString(), ordinal: ordinal++, type: kind, payload }) + '\n');
  fs.mkdirSync(folder, { recursive: true });
  add('session_meta', { id, session_id: id, cwd: work, source: 'cli', timestamp: new Date().toISOString(), ...meta });
  for (const [kind, payload] of entries) add(kind, payload);
  return add;
};
const lockFile = id => path.join(codexHome, 'thread-writer-locks', `${id}.lock`);
const said = text => ['event_msg', { type: 'item_completed', item: { type: 'UserMessage', content: [{ text }] } }];
const started = ['event_msg', { type: 'task_started' }];
const complete = ['event_msg', { type: 'task_complete' }];

/** Holds files locked the way Codex does. Node cannot do that by itself. */
function locker() {
  const isWin = process.platform === 'win32';
  const script = '$held=@{}; [Console]::Out.WriteLine("ready"); while ($line = [Console]::In.ReadLine()) { $file = $line.Substring(1); if ($line[0] -eq "+") { $f = [IO.File]::Open($file, "OpenOrCreate", "ReadWrite", "ReadWrite"); $f.Lock(0, 1); $held[$file] = $f } else { $held[$file].Close() }; [Console]::Out.WriteLine($line) }';
  const shell = isWin && spawn('powershell', ['-NoProfile', '-Command', script], { stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true });
  let out = '';
  if (shell) shell.stdout.on('data', d => { out += d; });
  const others = new Map();
  fs.mkdirSync(path.dirname(lockFile('x')), { recursive: true });
  const tell = async line => { out = out.replaceAll(line, ''); shell.stdin.write(`${line}\n`); await wait(`the lock ${line}`, () => out.includes(line)); };
  return {
    ready: () => wait('the locker', () => !shell || out.includes('ready'), 15_000),
    async hold(id) {
      if (shell) { await tell(`+${lockFile(id)}`); return; }
      fs.writeFileSync(lockFile(id), '');
      if (process.platform === 'linux') others.set(id, spawn('flock', [lockFile(id), 'sleep', '60'], { stdio: 'ignore', detached: true }));
    },
    async free(id) {
      if (shell) await tell(`-${lockFile(id)}`);
      else if (others.has(id)) process.kill(-others.get(id).pid);
      else fs.rmSync(lockFile(id));
    },
    stop() { if (shell) shell.kill(); for (const o of others.values()) try { process.kill(-o.pid); } catch { /* freed */ } },
  };
}

before(async () => {
  fs.mkdirSync(work, { recursive: true });
  locks = locker();
  // What Codex did before the office knew about it is not paid for.
  rollout(idFor(1), {}, [started, said('long ago'), ['token_usage_record', { thread_id: idFor(1), response_id: 'old', usage: { output_tokens: 999 } }], complete]);
  bridge = spawn(process.execPath, [path.join(here, '..', 'server.mjs')], {
    env: { ...process.env, CLAUDE_CONFIG_DIR: path.join(tmp, 'claude'), AI_OFFICE_HOME: path.join(tmp, 'home'), AI_OFFICE_CODEX: path.join(here, 'fake-codex.mjs') },
    stdio: ['ignore', 'inherit', 'inherit'],
  });
  const file = path.join(tmp, 'home', 'bridge.json');
  await wait('the bridge', () => fs.existsSync(file));
  state = JSON.parse(fs.readFileSync(file, 'utf8'));
  ws = new WebSocket(`ws://127.0.0.1:${state.port}`, { headers: { authorization: `Bearer ${state.token}` } });
  ws.on('message', d => inbox.push(JSON.parse(d)));
  await wait('hello', () => inbox.find(m => m.t === 'hello'));
  await locks.ready();
});
after(async () => {
  ws?.close();
  bridge?.kill();
  locks?.stop();
  await new Promise(r => setTimeout(r, 300));
  fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 });
});

test('runs Codex at a desk, and learns the id of its conversation at the first prompt', async () => {
  assert.equal(inbox.find(m => m.t === 'hello').codex, true);
  const before = robot().started;
  const id = await desk();
  await wait('output', () => screens(id).includes('fake codex'));
  assert.match(screens(id), /agent=yes daemon=no hooks=8/);
  await wait('ready', () => latest(id).state === 'idle');
  const first = latest(id).session;
  type(id, 'hello\r');
  await wait('the conversation', () => latest(id).session !== first && latest(id).title === 'hello');
  assert.equal(latest(id).harness, 'codex');
  await wait('the end of the turn', () => latest(id).state === 'idle');
  // It is still the same task, and nobody else has it.
  assert.equal(robot().started, before + 1);
  assert.equal(inbox.some(m => m.t === 'agent' && m.agent.kind === 'watched'), false);

  const second = latest(id).session;
  type(id, '/new\r');
  type(id, 'again\r');
  await wait('another conversation', () => latest(id).title === 'again');
  assert.notEqual(latest(id).session, second);
  await wait('another task', () => robot().started === before + 2 && robot().ended >= 1);
  await leave(id);
});

test('raises a hand while Codex waits, and counts what was done after that', async () => {
  // Tokens of the test before are counted every two seconds.
  await new Promise(r => setTimeout(r, 2200));
  const { commands, lines, tokens } = robot();
  const id = await desk({ prompt: 'ask' });
  await wait('the question', () => latest(id)?.activity === 'Asks to run a command');
  assert.equal(latest(id).state, 'attention');
  const from = seen(id).length;
  await new Promise(r => setTimeout(r, 900));
  assert.ok(seen(id).slice(from).every(a => a.state === 'attention'), 'it stays up until there is an answer');
  type(id, 'y');
  await wait('the end', () => latest(id).state === 'idle');
  await wait('the work', () => robot().commands === commands + 2 && robot().lines === lines + 4 && robot().tokens === tokens + 30);
  type(id, 'fail\r');
  await wait('the error', () => latest(id).activity === 'Stopped: No such model');
  await leave(id);
});

test('goes on with an earlier conversation, or with a copy', async () => {
  const id = await desk({ prompt: 'one' });
  await wait('the title', () => latest(id)?.title === 'one' && latest(id).state === 'idle');
  const { session } = latest(id);
  send({ t: 'spawn', harness: 'codex', cwd: work, resume: session });
  await wait('a refusal', () => inbox.find(m => m.t === 'error' && m.message.includes('already has a desk')));
  await leave(id);

  const [same, copy] = [await desk({ resume: session, prompt: 'two' }), await desk({ resume: session, fork: true, prompt: 'three' })];
  await wait('the same', () => screens(same).includes('fake codex resume') && latest(same).title === 'one' && latest(same).state === 'idle');
  assert.ok(seen(same).every(a => a.session === session));
  await wait('the copy', () => latest(copy).title === 'three');
  assert.notEqual(latest(copy).session, session);
  await leave(same);
  await leave(copy);
});

test('shows sessions of Codex elsewhere while they are open, with their subagents', async () => {
  const [id, sub] = [idFor(21), idFor(22)];
  const add = rollout(id, {}, [started, said('look at this')]);
  await locks.hold(id);
  const a = await wait('the session', () => inbox.find(m => m.t === 'agent' && m.agent.kind === 'watched' && m.agent.session === id)?.agent);
  await wait('what was said', () => screens(a.id).includes('look at this'));
  assert.deepEqual([latest(a.id).harness, latest(a.id).state, latest(a.id).title], ['codex', 'working', 'look at this']);

  // The subagent begins with a copy of the conversation so far, which is not its own.
  const spawned = { session_id: id, source: { subagent: { thread_spawn: { parent_thread_id: id, depth: 1, agent_path: '/root/find_things', agent_role: null } } }, subagent_history_start_ordinal: 3 };
  const addSub = rollout(sub, spawned, [started, complete, started, ['event_msg', { type: 'item_completed', thread_id: sub, item: { type: 'AgentMessage', content: [{ text: 'on my way' }] } }]]);
  await locks.hold(sub);
  await hook(id, 'SubagentStart', { agent_id: sub, agent_type: 'default' });
  const s = await wait('the subagent', () => inbox.find(m => m.t === 'agent' && m.agent.kind === 'sub')?.agent);
  assert.deepEqual([s.parent, s.type, s.title, s.harness], [a.id, 'subagent', 'Find things', 'codex']);
  await wait('its screen', () => screens(s.id).includes('on my way'));

  await hook(id, 'PermissionRequest', { tool_name: 'apply_patch', agent_id: sub });
  await wait('both ask', () => [a.id, s.id].every(x => latest(x).activity === 'Asks to edit files'));
  addSub('event_msg', { type: 'item_completed', thread_id: sub, item: { type: 'FileChange', status: 'completed', changes: {} } });
  await wait('both go on', () => [a.id, s.id].every(x => latest(x).state === 'working'));
  addSub('event_msg', { type: 'task_complete' });
  await wait('the subagent is done', () => latest(s.id).state === 'done');

  // Another model decides here, so there is nothing to ask the user.
  add('turn_context', { approvals_reviewer: 'auto_review' });
  await hook(id, 'PermissionRequest', { tool_name: 'Bash' });
  add('event_msg', { type: 'task_complete' });
  await wait('the end of the turn', () => latest(a.id).state === 'idle');
  assert.equal(seen(a.id).filter(x => x.activity === 'Asks to run a command').length, 0);
  await locks.free(sub);
  await locks.free(id);
  await wait('they leave', () => gone(a.id) && gone(s.id));
});

test('finds the conversation at a desk when the user does not trust the hooks', async () => {
  const id = await desk();
  await wait('ready', () => latest(id)?.state === 'idle');
  const session = idFor(31);
  rollout(session, {}, [started, said('without hooks'), complete]);
  await locks.hold(session);
  await wait('the conversation', () => latest(id).session === session);
  assert.equal(inbox.some(m => m.t === 'agent' && m.agent.kind === 'watched' && m.agent.session === session), false);
  await leave(id);
  await locks.free(session);
});

test('lists its projects, and pays only for what was written since', async () => {
  send({ t: 'projects' });
  const { projects } = await wait('projects', () => inbox.find(m => m.t === 'projects'));
  assert.equal(projects.length, 1);
  assert.equal(projects[0].cwd, work);
  assert.ok(projects[0].sessions.length > 3 && projects[0].sessions.every(s => s.harness === 'codex' && s.title));
  assert.ok(!projects[0].sessions.some(s => s.title === 'Find things'));
  const earned = inbox.filter(m => m.t === 'wallet').at(-1).earned;
  assert.ok(earned > 0 && earned % 30 === 0, `earned ${earned}`);
});

test('understands what Codex writes', () => {
  const call = (name, input, type = 'custom_tool_call') => codex.readState({ type: 'response_item', payload: { type, name, ...(type === 'function_call' ? { arguments: JSON.stringify(input) } : { input }) } }).activity;
  assert.equal(call('exec', 'const r = await tools.exec_command({cmd:"npm \\"x\\" test"})'), 'Running npm "x" test');
  assert.equal(call('exec', 'await tools.apply_patch("*** Begin Patch\\n*** Update File: src/deep/a.cs\\n@@")'), 'Editing a.cs');
  assert.equal(call('exec', 'await tools.mcp__github__search({})'), 'github search');
  assert.equal(call('shell', { command: ['bash', '-lc', 'ls'] }, 'function_call'), 'Running ls');
  assert.deepEqual(codex.readState({ type: 'response_item', payload: { type: 'function_call', name: 'request_user_input' } }), { state: 'attention', activity: 'Has a question' });
  assert.equal(codex.linesWritten({ type: 'FileChange', status: 'declined', changes: { a: { type: 'add', content: 'x\n' } } }), 0);
  for (const odd of [{}, { type: 'event_msg' }, { type: 'event_msg', payload: { type: 'item_completed' } }, { type: 'response_item', payload: { type: 'function_call', arguments: '{' } }]) {
    codex.readState(odd);
    codex.render(odd);
    codex.isAnswer(odd);
  }
  // On one line, with nothing that a terminal would act on.
  assert.ok(!/[\x07\x1b]\[2J/.test(codex.render({ type: 'event_msg', payload: { type: 'item_completed', item: { type: 'UserMessage', content: [{ text: 'a\x1b[2Jb' }] } } })));
});
