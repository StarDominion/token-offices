// Stands in for Codex in tests. Like the real one it begins a rollout at the first prompt, runs the hooks
// it was given, and says in its title when it waits for the user.
//   ask    asks for a permission, which "y" gives
//   fail   the turn ends with an error
//   /new   begins another conversation with the next prompt
import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';

const args = process.argv.slice(2);
const how = ['resume', 'fork'].includes(args[0]) ? args.shift() : '';
const rest = args.includes('--') ? args.splice(args.indexOf('--')).slice(1) : [];
const from = how ? rest.shift() : '';
const hooks = {};
args.forEach((arg, i) => {
  const m = args[i - 1] === '-c' && /^hooks\.(\w+)=.*command=("(?:[^"\\]|\\.)*")/.exec(arg);
  if (m) hooks[m[1]] = JSON.parse(m[2]);
});

const title = text => process.stdout.write(`\x1b]0;${text}\x07`);
const say = text => process.stdout.write(`${text}\r\n`);
let id = '';
let file = '';
let count = 0;

/** As Codex makes them: the first 48 bits are the time. */
const newId = () => {
  const time = Date.now().toString(16).padStart(12, '0');
  const random = [...crypto.getRandomValues(new Uint8Array(8))].map(b => b.toString(16).padStart(2, '0')).join('');
  return `${time.slice(0, 8)}-${time.slice(8)}-7${random.slice(0, 3)}-8${random.slice(3, 6)}-${random.slice(4, 16)}`;
};
const write = (type, payload) => fs.appendFileSync(file, JSON.stringify({ timestamp: new Date().toISOString(), ordinal: count++, type, payload }) + '\n');
const event = payload => write('event_msg', payload);
const item = body => event({ type: 'item_completed', thread_id: id, item: body });
const hook = (name, extra = {}) => new Promise(done => {
  if (!hooks[name]) { done(); return; }
  const child = spawn(hooks[name], { shell: true, stdio: ['pipe', 'ignore', 'ignore'], windowsHide: true });
  child.on('close', done);
  child.stdin.end(JSON.stringify({ hook_event_name: name, session_id: id, cwd: process.cwd(), transcript_path: file, ...extra }));
});

function begin(source) {
  id = newId();
  const now = new Date();
  const dir = path.join(process.env.CODEX_HOME, 'sessions', String(now.getFullYear()), String(now.getMonth() + 1).padStart(2, '0'), String(now.getDate()).padStart(2, '0'));
  fs.mkdirSync(dir, { recursive: true });
  file = path.join(dir, `rollout-2026-01-01T00-00-00-${id}.jsonl`);
  write('session_meta', { id, session_id: id, cwd: process.cwd(), source: 'cli', timestamp: now.toISOString(), ...(from ? { forked_from_id: from } : {}) });
  // The hooks of one turn overtake each other in the real one too.
  hook('UserPromptSubmit').then(() => hook('SessionStart', { source }));
}

function end(text) {
  write('token_usage_record', { thread_id: id, response_id: `${id}-${count}`, usage: { input_tokens: 1000, output_tokens: 30 } });
  item({ type: 'AgentMessage', content: [{ type: 'Text', text }] });
  event({ type: 'task_complete' });
  title('my project');
  say(text);
  hook('Stop');
}

function prompt(text) {
  if (text === '/new') { id = ''; return; }
  if (!id) begin(how === 'fork' ? 'fork' : 'startup');
  event({ type: 'task_started' });
  item({ type: 'UserMessage', content: [{ type: 'text', text }] });
  title('⠋ my project');
  if (text === 'fail') { event({ type: 'task_complete', error: { message: '{"error":{"message":"No such model"}}', codex_error_info: 'other' } }); return; }
  if (text !== 'ask') { end(`did ${text}`); return; }
  write('response_item', { type: 'custom_tool_call', name: 'exec', input: 'await tools.exec_command({cmd:"make it"})' });
  title('[ ! ] Action Required | my project');
  hook('PermissionRequest', { tool_name: 'Bash', tool_input: { command: 'make it' } });
}

function answer() {
  title('⠋ my project');
  item({ type: 'CommandExecution', command: ['bash', '-lc', 'make it'], status: 'completed', exit_code: 0, aggregated_output: 'made' });
  item({ type: 'FileChange', status: 'completed', changes: { 'a.txt': { type: 'add', content: 'one\ntwo\n' }, 'b.txt': { type: 'update', unified_diff: '@@ -1 +1,2 @@\n one\n-two\n+zwei\n+drei\n' } } });
  end('done');
}

process.stdin.setRawMode?.(true);
title('C:\\codex.exe');
say(`fake codex ${how} agent=${process.env.AI_OFFICE_AGENT ? 'yes' : 'no'} daemon=${args.includes('--no-daemon') ? 'no' : 'yes'} hooks=${Object.keys(hooks).length}`);
title('my project');
if (how === 'resume') {
  id = from;
  file = fs.readdirSync(path.join(process.env.CODEX_HOME, 'sessions'), { recursive: true }).map(f => path.join(process.env.CODEX_HOME, 'sessions', f)).find(f => f.includes(from));
  count = 1000;
}
if (rest.length) prompt(rest[0]);
let typed = '';
process.stdin.on('data', d => {
  for (const c of d.toString()) {
    if (c === '\x03') process.exit(0);
    else if (c === 'y' && !typed) answer();
    else if (c === '\r') { prompt(typed); typed = ''; } else typed += c;
  }
});
