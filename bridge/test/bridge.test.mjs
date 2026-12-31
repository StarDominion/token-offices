import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { after, before, test } from 'node:test';
import WebSocket from 'ws';

const here = import.meta.dirname;
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'office-'));
const claudeHome = path.join(tmp, 'claude');
const work = path.join(tmp, 'my project');
const SESSION = '11111111-2222-4333-8444-555555555555';
const projectDir = path.join(claudeHome, 'projects', 'p');
const transcript = path.join(projectDir, `${SESSION}.jsonl`);
let bridge, state, ws;
const inbox = [];

const line = o => JSON.stringify(o) + '\n';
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
const screens = id => inbox.filter(m => m.t === 'screen' && m.id === id).flatMap(m => Object.values(m.lines)).map(runs => runs.map(r => r[1]).join('')).join('\n');
const hook = (body, agent = '') => fetch(`http://127.0.0.1:${state.port}/hook`, {
  method: 'POST', body: JSON.stringify({ session_id: SESSION, cwd: work, transcript_path: transcript, ...body }),
  headers: { authorization: `Bearer ${state.token}`, 'x-office-agent': agent },
});

before(async () => {
  fs.mkdirSync(work, { recursive: true });
  fs.mkdirSync(projectDir, { recursive: true });
  fs.writeFileSync(transcript, line({ type: 'user', cwd: work, message: { content: 'hello there' } }) + line({ type: 'ai-title', aiTitle: 'Greeting' }));
  const isWin = process.platform === 'win32';
  const fake = path.join(tmp, isWin ? 'claude.cmd' : 'claude');
  fs.writeFileSync(fake, isWin ? `@"${process.execPath}" "${path.join(here, 'fake-claude.mjs')}" %*\r\n` : `#!/bin/sh\nexec "${process.execPath}" "${path.join(here, 'fake-claude.mjs')}" "$@"\n`, { mode: 0o755 });
  bridge = spawn(process.execPath, [path.join(here, '..', 'server.mjs')], {
    env: { ...process.env, CLAUDECODE: '1', CLAUDE_CONFIG_DIR: claudeHome, CODEX_HOME: path.join(tmp, 'codex'), AI_OFFICE_HOME: path.join(tmp, 'home'), AI_OFFICE_CLAUDE: fake },
    stdio: ['ignore', 'inherit', 'inherit'],
  });
  const file = path.join(tmp, 'home', 'bridge.json');
  await wait('the bridge', () => fs.existsSync(file));
  state = JSON.parse(fs.readFileSync(file, 'utf8'));
  ws = new WebSocket(`ws://127.0.0.1:${state.port}`, { headers: { authorization: `Bearer ${state.token}` } });
  ws.on('message', d => inbox.push(JSON.parse(d)));
  await wait('hello', () => inbox.find(m => m.t === 'hello'));
});
after(async () => {
  ws?.close();
  bridge?.kill();
  await new Promise(r => setTimeout(r, 300));
  fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 });
});

test('refuses requests without the token, and any request from a web page', async () => {
  const url = `http://127.0.0.1:${state.port}/health`;
  assert.equal((await fetch(url)).status, 403);
  assert.equal((await fetch(url, { headers: { authorization: `Bearer ${state.token}`, origin: 'https://example.com' } })).status, 403);
  assert.equal((await fetch(url, { headers: { authorization: `Bearer ${state.token}` } })).status, 200);
  const status = await new Promise(resolve => {
    const bad = new WebSocket(`ws://127.0.0.1:${state.port}`);
    bad.on('unexpected-response', (_, res) => resolve(res.statusCode));
    bad.on('error', () => {});
  });
  assert.equal(status, 403);
});

test('runs a session in a real terminal, takes input, and clears the desk on exit', async () => {
  ws.send(JSON.stringify({ t: 'spawn', cwd: work, ref: 'r1' }));
  const { id } = await wait('spawned', () => inbox.find(m => m.t === 'spawned' && m.ref === 'r1'));
  ws.send(JSON.stringify({ t: 'focus', id }));
  await wait('output', () => screens(id).includes('fake claude'));
  assert.match(screens(id), /nested=no agent=yes/);
  await wait('the rest', () => screens(id).includes('╭──╮'));
  const colored = inbox.filter(m => m.t === 'screen' && m.id === id).flatMap(m => Object.values(m.lines)).flat().find(r => r[1].includes('colour'));
  assert.equal(colored[2], 0xd97757);
  ws.send(JSON.stringify({ t: 'input', id, data: 'typed' }));
  await wait('echo', () => screens(id).includes('typed'));
  ws.send(JSON.stringify({ t: 'input', id, data: '\x03' }));
  await wait('leaving', () => inbox.find(m => m.t === 'gone' && m.id === id));
});

test('keeps the desk when a session crashes, so the error can be read', async () => {
  ws.send(JSON.stringify({ t: 'spawn', cwd: work, ref: 'r2' }));
  const { id } = await wait('spawned', () => inbox.find(m => m.t === 'spawned' && m.ref === 'r2'));
  await wait('output', () => screens(id).includes('fake claude'));
  ws.send(JSON.stringify({ t: 'input', id, data: 'x' }));
  await wait('exited', () => latest(id)?.state === 'exited');
  ws.send(JSON.stringify({ t: 'close', id }));
  await wait('leaving', () => inbox.find(m => m.t === 'gone' && m.id === id));
});

test('rejects a folder that does not exist', async () => {
  ws.send(JSON.stringify({ t: 'spawn', cwd: path.join(tmp, 'nope') }));
  await wait('error', () => inbox.find(m => m.t === 'error' && m.message.startsWith('Not a folder')));
});

test('follows an outside session, its permission prompts and its subagents', async () => {
  await hook({ hook_event_name: 'UserPromptSubmit' });
  const { id } = (await wait('watched', () => inbox.find(m => m.t === 'agent' && m.agent.kind === 'watched'))).agent;
  await wait('transcript', () => screens(id).includes('hello there'));
  await wait('title', () => latest(id).title === 'Greeting');

  // The tool request lands in the file after the hook: the prompt must stay up.
  await hook({ hook_event_name: 'PermissionRequest', tool_name: 'Bash' });
  await wait('attention', () => latest(id).state === 'attention');
  fs.appendFileSync(transcript, line({ type: 'assistant', message: { content: [{ type: 'tool_use', name: 'Bash', input: { command: 'ls' } }] } }));
  await wait('tool shown', () => screens(id).includes('Bash(ls)'));
  assert.equal(latest(id).state, 'attention');
  fs.appendFileSync(transcript, line({ type: 'user', message: { content: [{ type: 'tool_result', content: 'esc\x1b[2Jape' }] } }));
  await wait('answered', () => latest(id).state === 'working');
  await wait('result', () => screens(id).includes('esc[2Jape')); // control characters are stripped

  const subs = path.join(projectDir, SESSION, 'subagents');
  fs.mkdirSync(subs, { recursive: true });
  fs.writeFileSync(path.join(subs, 'agent-abc.meta.json'), JSON.stringify({ agentType: 'Explore', description: 'Find things' }));
  fs.writeFileSync(path.join(subs, 'agent-abc.jsonl'), line({ type: 'user', message: { content: 'go look' } }));
  await hook({ hook_event_name: 'SubagentStart', agent_id: 'abc', agent_type: 'Explore' });
  const sub = (await wait('subagent', () => inbox.find(m => m.t === 'agent' && m.agent.kind === 'sub'))).agent;
  assert.equal(sub.parent, id);
  assert.equal(sub.type, 'Explore');
  await wait('subagent screen', () => screens(sub.id).includes('go look'));

  await hook({ hook_event_name: 'PermissionRequest', tool_name: 'Read', agent_id: 'abc' });
  await wait('both ask', () => latest(id).state === 'attention' && latest(sub.id).state === 'attention');
  fs.appendFileSync(path.join(subs, 'agent-abc.jsonl'), line({ type: 'user', message: { content: [{ type: 'tool_result', content: 'ok' }] } }));
  await wait('both resume', () => latest(id).state === 'working' && latest(sub.id).state === 'working');

  await hook({ hook_event_name: 'SubagentStop', agent_id: 'abc' });
  await wait('subagent done', () => latest(sub.id).state === 'done');
  fs.writeFileSync(path.join(subs, 'agent-abc.meta.json'), JSON.stringify({ agentType: 'Explore', description: 'Find things', finished: true }));
  await hook({ hook_event_name: 'SessionEnd' });
  await wait('both gone', () => [id, sub.id].every(x => inbox.some(m => m.t === 'gone' && m.id === x)));
});

test('earns the tokens that sessions write, once', async () => {
  // The two tasks of the test before count until the next look at the transcripts, every two seconds.
  await new Promise(r => setTimeout(r, 2200));
  const earned = () => inbox.filter(m => m.t === 'wallet').at(-1)?.earned ?? 0;
  assert.equal(inbox.find(m => m.t === 'hello').earned, 0);
  const now = new Date().toISOString();
  const reply = (id, output, extra = {}) => line({
    type: 'assistant', timestamp: now, ...extra,
    message: { id, usage: { input_tokens: 5, cache_creation_input_tokens: 100, cache_read_input_tokens: 9999, output_tokens: output }, content: [] },
  });
  await hook({ hook_event_name: 'UserPromptSubmit' });
  const { id } = await wait('watched', () => inbox.filter(m => m.t === 'agent' && m.agent.kind === 'watched').at(-1)?.agent);
  // One response in two lines, the second with the final count, then half of the next one.
  const next = reply('m2', 20);
  fs.appendFileSync(transcript, reply('m1', 10) + reply('m1', 40) + next.slice(0, 50));
  await wait('the first response', () => earned() === 40);
  const { robot } = latest(id);
  assert.deepEqual(inbox.filter(m => m.t === 'wallet').at(-1).gains[robot], { written: 40, kept: 40 });
  fs.appendFileSync(transcript, next.slice(50));
  await wait('the second', () => earned() === 60);
  // A continued copy brings the old responses along in a new file.
  fs.writeFileSync(path.join(projectDir, '22222222-2222-4333-8444-555555555555.jsonl'),
    reply('m1', 40, { timestamp: new Date(Date.now() - 60_000).toISOString() }) + reply('m3', 1));
  await wait('the copy', () => earned() === 61);
  const saved = JSON.parse(fs.readFileSync(path.join(tmp, 'home', 'wallet.json'), 'utf8'));
  assert.equal(saved.earned, 61);

  // What was done is noted for the robot. The call that failed wrote nothing.
  const stats = () => { const { started, ended, commands, lines, tokens } = inbox.filter(m => m.t === 'robots').at(-1).robots[0]; return { started, ended, commands, lines, tokens }; };
  const before = stats();
  const write = (call, content) => ({ type: 'tool_use', id: call, name: 'Write', input: { file_path: 'a.txt', content } });
  const done = (call, failed) => line({ type: 'user', timestamp: now, message: { content: [{ type: 'tool_result', tool_use_id: call, content: 'ok', is_error: failed }] } });
  const calls = line({ type: 'assistant', timestamp: now, message: { id: 'm4', usage: { output_tokens: 7 }, content: [write('t1', 'one\ntwo\nthree\n'), write('t2', 'four\n')] } });
  fs.appendFileSync(transcript, calls);
  await wait('the commands', () => stats().commands === before.commands + 2);
  assert.equal(stats().lines, before.lines);
  fs.appendFileSync(transcript, done('t1', false) + done('t2', true));
  await wait('the lines', () => stats().lines === before.lines + 3);
  await hook({ hook_event_name: 'SessionEnd' });
  await wait('the end', () => stats().ended === before.ended + 1);
  assert.deepEqual(stats(), { ...before, ended: before.ended + 1, commands: before.commands + 2, lines: before.lines + 3, tokens: before.tokens + 7 });
});

test('hires robots, and lets them go again', async () => {
  const last = () => inbox.filter(m => m.t === 'robots').at(-1);
  assert.deepEqual(inbox.find(m => m.t === 'hello').robots.map(r => r.paid), [0]);
  ws.send(JSON.stringify({ t: 'hire' }));
  await wait('the second robot', () => last().robots.length === 2);
  assert.deepEqual([last().robots[1].paid, last().price], [50_000, 100_000]);
  assert.deepEqual(last().robots.map(r => r.arriving), [false, true]);
  ws.send(JSON.stringify({ t: 'ready', id: last().robots[1].id }));
  await wait('it to be at its desk', () => !last().robots[1].arriving);
  ws.send(JSON.stringify({ t: 'dismiss', id: last().robots[0].id }));
  await wait('the first to leave', () => last().robots.length === 1);
  ws.send(JSON.stringify({ t: 'dismiss', id: last().robots[0].id }));
  await wait('error', () => inbox.find(m => m.t === 'error' && m.message.startsWith('The last robot')));
});

test('lists projects with their sessions', async () => {
  ws.send(JSON.stringify({ t: 'projects' }));
  const { projects } = await wait('projects', () => inbox.find(m => m.t === 'projects'));
  assert.equal(projects[0].cwd, work);
  assert.equal(projects[0].sessions[0].title, 'Greeting');
});

test('goes on in the other mode, where every agent has a robot of its own', async () => {
  const connect = async () => {
    const got = [];
    const socket = new WebSocket(`ws://127.0.0.1:${state.port}/?wait`, { headers: { authorization: `Bearer ${state.token}` } });
    socket.on('message', d => got.push(JSON.parse(d)));
    await new Promise(r => socket.on('open', r));
    return { got, choose: mode => socket.send(JSON.stringify({ t: 'mode', mode })), close: () => socket.close() };
  };
  const hello = c => wait('hello', () => c.got.filter(m => m.t === 'hello').at(-1));
  const file = path.join(tmp, 'home', 'robots.json');
  await hook({ hook_event_name: 'UserPromptSubmit' });
  const { id } = await wait('watched', () => inbox.filter(m => m.t === 'agent' && m.agent.kind === 'watched').at(-1)?.agent);

  const other = await connect();
  other.choose('monitor');
  await wait('a refusal', () => other.got.find(m => m.t === 'error' && m.message.includes('another window')));
  assert.equal(other.got.some(m => m.t !== 'error'), false); // nothing is shown before a mode is chosen
  ws.close();
  await wait('the first window to close', () => ws.readyState === 3);
  await new Promise(r => setTimeout(r, 200));
  const before = JSON.parse(fs.readFileSync(file, 'utf8')).robots;
  other.choose('monitor');
  const { mode, robots, agents } = await hello(other);
  assert.equal(mode, 'monitor');
  assert.deepEqual(agents.map(a => a.id), [id]);
  // What was done in the tests before, all of it. One of the two calls failed.
  assert.deepEqual(robots.map(r => [r.id, r.agent, r.tokens, r.commands, r.lines]), [[agents[0].robot, id, 67, 2, 3]]);

  other.close();
  await new Promise(r => setTimeout(r, 200));
  const back = await connect();
  back.choose('play');
  const again = await hello(back);
  assert.equal(again.mode, 'play');
  assert.deepEqual(again.robots.map(r => [r.id, r.name, r.tokens]), before.map(r => [r.id, r.name, r.tokens]));
  assert.equal(again.agents[0].robot, before[0].id);
  back.close();
});
