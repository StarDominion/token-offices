// Runs the tests without a window, each against a private bridge and stand-ins for Claude Code and Codex.
//   node office/test/run.mjs            all of them, at the same time
//   node office/test/run.mjs robots     only one: smoke, crew, robots, desks, idle, building, shredder, painting, board, monitor or saves
// Never opens a window, moves the mouse or takes keyboard input.
// Uses no Claude or Codex usage and touches none of ~/.claude, ~/.codex and ~/.ai-office.
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { ROOT } from '../../bridge/paths.mjs';

const godot = process.env.GODOT || JSON.parse(fs.readFileSync(path.join(os.homedir(), '.ai-office', 'config.json'), 'utf8')).godot;

const scene = process.argv[2];
if (!scene) {
  // Each test gets its own process and folder, and its output is kept together.
  const codes = await Promise.all(['smoke', 'crew', 'robots', 'desks', 'idle', 'building', 'shredder', 'painting', 'board', 'monitor', 'saves'].map(name => new Promise(done => {
    const child = spawn(process.execPath, [import.meta.filename, name], { stdio: ['ignore', 'pipe', 'pipe'] });
    let text = '';
    for (const pipe of [child.stdout, child.stderr]) pipe.setEncoding('utf8').on('data', d => { text += d; });
    child.on('close', code => { console.log(`---- ${name}\n${text.trim()}`); done(code ?? 1); });
  })));
  process.exit(Math.max(...codes));
}

const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'office-smoke-'));
const claudeHome = path.join(tmp, 'claude');
const project = path.join(tmp, 'space-game');
const session = '11111111-2222-4333-8444-555555555555';
const dir = path.join(claudeHome, 'projects', 'p');
const subs = path.join(dir, session, 'subagents');
fs.mkdirSync(project, { recursive: true });
fs.mkdirSync(subs, { recursive: true });
fs.mkdirSync(path.join(claudeHome, 'sessions'));

const write = (file, entries) => fs.writeFileSync(file, entries.map(e => JSON.stringify(e) + '\n').join(''));
const tool = (name, input) => ({ type: 'assistant', message: { content: [{ type: 'tool_use', name, input }] } });
const result = content => ({ type: 'user', message: { content: [{ type: 'tool_result', content }] } });
write(path.join(dir, `${session}.jsonl`), [
  { type: 'user', cwd: project, message: { content: 'Tidy up the shaders' } },
  { type: 'ai-title', aiTitle: 'Tidy up the shaders' },
  { type: 'assistant', message: { content: [{ type: 'text', text: "I'll send two helpers to look at the **planet** and `sky` shaders first." }] } },
  tool('Agent', { description: 'Read the shaders' }),
]);
for (const [id, type, description] of [['a1', 'Explore', 'Look through the shaders'], ['a2', 'general-purpose', 'Measure frame times']]) {
  write(path.join(subs, `agent-${id}.jsonl`), [
    { type: 'user', message: { content: description } }, tool('Grep', { pattern: 'fragment\\(' }),
    result('planet.gdshader:12\nsky.gdshader:8\nwater.gdshader:31'), tool('Read', { file_path: 'planet.gdshader' }),
  ]);
  fs.writeFileSync(path.join(subs, `agent-${id}.meta.json`), JSON.stringify({ agentType: type, description }));
}
fs.writeFileSync(path.join(claudeHome, 'sessions', `${process.pid}.json`), JSON.stringify({ pid: process.pid, sessionId: session, cwd: project, status: 'busy', name: 'Tidy up the shaders' }));

const fake = path.join(ROOT, 'bridge', 'test', 'fake-claude.mjs');
const isWin = process.platform === 'win32';
const claude = path.join(tmp, isWin ? 'claude.cmd' : 'claude');
fs.writeFileSync(claude, isWin ? `@"${process.execPath}" "${fake}" %*\r\n` : `#!/bin/sh\nexec "${process.execPath}" "${fake}" "$@"\n`, { mode: 0o755 });

const home = path.join(tmp, 'home');
/** An image of 40 x 20 pixels. */
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR42mNQOOAwIIhh1OJRi0ctHrV41OJRi0ctHrV45FgMAIa2hC5TpAFiAAAAAElFTkSuQmCC', 'base64');
const GONE = 'http://127.0.0.1:1/gone.png';
fs.mkdirSync(home);
const isNew = ['building', 'crew', 'monitor', 'saves'].includes(scene);
if (!isNew) {
  // One robot for each agent that is there already, and one that is free.
  fs.writeFileSync(path.join(home, 'robots.json'), JSON.stringify({ robots: ['Ada', 'Bob', 'Cleo', 'Dot'].map((name, i) => ({ id: String(i + 1), name })) }));
  // A big room with a desk for everyone, in the format from when the office was at the top of a tower.
  const items = [
    ['desk', 8, 4, 0], ['desk', 14, 4, 0], ['desk', 20, 4, 0], ['desk', 26, 4, 0], ['desk', 8, 11, 0], ['desk', 14, 11, 0], ['desk', 20, 11, 0], ['desk', 26, 11, 0],
    ['small_desk', 13, 19, 0], ['small_desk', 17, 19, 0], ['shelf', 9, 0, 2], ['board', 14, 0, 2], ['coffee', 21, 0, 2], ['cooler', 25, 0, 2], ['rack', 34, 0, 2], ['rack', 32, 0, 2],
    ['rug', 2, 19, 0], ['sofa', 3, 22, 0], ['table', 4, 19, 0], ['lamp', 1, 22, 0], ['tree', 0, 12, 0], ['plant', 7, 0, 0], ['plant', 12, 4, 0], ['plant', 24, 4, 0], ['tree', 34, 24, 0], ['divider', 10, 20, 1],
  ].map(([type, x, z, turns], i) => ({ id: String(i + 1), type, x, z, turns, project: '' }));
  if (scene === 'painting') items.push({ id: '99', type: 'painting', x: 12, z: 0, turns: 2, picture: GONE });
  fs.writeFileSync(path.join(home, 'layout.json'), JSON.stringify({ width: 36, depth: 26, items }));
} else {
  // Once Play has begun and has its robots, the session outside uses some tokens. The monitor test puts that file there itself.
  const counting = setInterval(() => {
    if (!['bridge.json', 'robots.json'].every(f => fs.existsSync(path.join(home, f)))) return;
    clearInterval(counting);
    const usage = { input_tokens: 1_000_000, cache_creation_input_tokens: 3_000_000, cache_read_input_tokens: 900_000_000, output_tokens: 5_000_000 };
    fs.appendFileSync(path.join(dir, `${session}.jsonl`), JSON.stringify({ type: 'assistant', timestamp: new Date().toISOString(), message: { id: 'm1', usage, content: [{ type: 'tool_use', name: 'Bash', input: { command: 'make' } }] } }) + '\n');
  }, 500);
  counting.unref();
}
// Pictures for the painting test: a site that answers, and a copy of one from a site that no longer does.
const site = http.createServer((ask, answer) => {
  const [code, type, body, wait] = {
    '/wide.png': [200, 'image/png', PNG, 0], '/slow.png': [200, 'image/png', PNG, 700],
    '/page': [200, 'text/html', '<p>a page</p>', 0], '/text.png': [200, 'image/png', 'not an image', 0],
  }[ask.url] ?? [404, 'text/plain', 'missing', 0];
  setTimeout(() => answer.writeHead(code, { 'Content-Type': type }).end(body), wait);
});
if (scene === 'painting') {
  await new Promise(ready => site.listen(0, '127.0.0.1', ready));
  fs.mkdirSync(path.join(home, 'pictures'));
  fs.writeFileSync(path.join(home, 'pictures', crypto.createHash('sha256').update(GONE).digest('hex').toUpperCase()), PNG);
}
const run = spawn(godot, ['--headless', '--path', path.join(ROOT, 'office'), `res://test/${scene}.tscn`], {
  env: { ...process.env, AI_OFFICE_HOME: home, CLAUDE_CONFIG_DIR: claudeHome, CODEX_HOME: path.join(tmp, 'codex'), AI_OFFICE_CLAUDE: claude,
    AI_OFFICE_CODEX: path.join(ROOT, 'bridge', 'test', 'fake-codex.mjs'), TEST_PICTURES: `http://127.0.0.1:${site.address()?.port}`,
  },
  stdio: ['ignore', 'inherit', 'inherit'],
});
const timer = setTimeout(() => { console.log('FAIL timed out'); run.kill(); }, 75_000);
run.on('exit', async code => {
  clearTimeout(timer);
  try { console.log(fs.readFileSync(path.join(home, 'bridge.log'), 'utf8').trim()); } catch { console.log('no bridge log'); }
  try { process.kill(JSON.parse(fs.readFileSync(path.join(home, 'bridge.json'), 'utf8')).pid); } catch { /* never started */ }
  await new Promise(r => setTimeout(r, 500));
  fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 });
  process.exit(code ?? 1);
});
