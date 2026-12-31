// What the office knows about Codex: where it keeps its conversations ("rollouts"), which of them are
// open, and what their entries mean. Like Claude Code's transcripts the format is internal, so everything
// here tolerates surprises. Written against Codex 0.172.
import fs from 'node:fs';
import path from 'node:path';
import { CODEX_HOME, PLUGIN_DIR } from './paths.mjs';
import { clean, indent, oneLine, resultLines } from './transcript.mjs';

export const SESSIONS = path.join(CODEX_HOME, 'sessions');
const LOCKS = path.join(CODEX_HOME, 'thread-writer-locks');
const NAMES = path.join(CODEX_HOME, 'session_index.jsonl');
const HEAD = 1024 * 1024;     // the first prompt comes after the instructions, which are long
const DAY = 86_400_000;
const LISTED = 300;           // rollouts to look at for the list of projects

/** The id of the conversation that a rollout holds, or "" for any other file. */
export const threadOf = file => /^rollout-.*?-([0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})\.jsonl$/i.exec(path.basename(file))?.[1].toLowerCase() ?? '';

// ---- starting it -----------------------------------------------------------------------------------

const EVENTS = ['SessionStart', 'UserPromptSubmit', 'PermissionRequest', 'SubagentStart', 'SubagentStop', 'Stop', 'Interrupt', 'SessionEnd'];

/**
 * Hooks for one session, without changing any settings. Codex shows them to the user and asks once whether
 * they can be trusted. The answer holds until the command below changes.
 */
export function hookArgs() {
  const report = path.join(PLUGIN_DIR, 'scripts', 'report.mjs').replace(/\\/g, '/');
  const command = JSON.stringify(`node "${report}" codex`); // a TOML string is written like one in JSON
  return EVENTS.flatMap(event => {
    const how = event === 'Interrupt' || event === 'SessionEnd' ? 'timeout=3' : 'timeout=5,async=true';
    return ['-c', `hooks.${event}=[{hooks=[{type="command",command=${command},${how}}]}]`];
  });
}

/** While it waits for the user, Codex says so in the title of its terminal. */
export const asksInTitle = title => title.includes('Action Required');

// ---- finding conversations --------------------------------------------------------------------------

const found = new Map();

/** The file of a conversation. Its id begins with the time it was made, which says in which folder it is. */
export function findRollout(id) {
  id = String(id).toLowerCase();
  if (found.has(id)) return found.get(id);
  const time = parseInt(id.replace('-', '').slice(0, 12), 16);
  for (const shift of [0, -DAY, DAY]) {
    const d = new Date(time + shift);
    if (Number.isNaN(d.getTime())) return null;
    const dir = path.join(SESSIONS, String(d.getFullYear()), String(d.getMonth() + 1).padStart(2, '0'), String(d.getDate()).padStart(2, '0'));
    let names = [];
    try { names = fs.readdirSync(dir); } catch { continue; }
    const name = names.find(n => threadOf(n) === id);
    if (!name) continue;
    found.set(id, path.join(dir, name));
    return found.get(id);
  }
  return null;
}

const heads = new Map();

/** What the beginning of a rollout says: { meta, title }, or null when there is nothing to read yet. */
export function readHead(file) {
  if (heads.has(file)) return heads.get(file);
  let text = '';
  let whole = false;
  try {
    const fd = fs.openSync(file, 'r');
    try {
      const chunk = Buffer.alloc(Math.min(HEAD, fs.fstatSync(fd).size));
      text = chunk.toString('utf8', 0, fs.readSync(fd, chunk, 0, chunk.length, 0));
      whole = chunk.length === HEAD;
    } finally { fs.closeSync(fd); }
  } catch { return null; }
  const head = { meta: null, title: '' };
  for (const line of text.split('\n')) {
    if (head.meta && !line.includes('"UserMessage"')) continue;
    let entry;
    try { entry = JSON.parse(line); } catch { continue; }
    if (!head.meta && entry.type === 'session_meta') head.meta = entry.payload;
    else if (entry.payload?.item?.type === 'UserMessage' && isOwn(entry, head.meta)) { head.title = oneLine(promptOf(entry.payload.item), 60); break; }
  }
  if (!head.meta) return null;
  if (head.title || whole || isSub(head.meta)) heads.set(file, head);
  return head;
}

/** Only the first conversation of a tree was started by the user; the others are its subagents, or Codex's own. */
export const isSub = meta => !!meta?.source?.subagent;
export const isSpawned = meta => !!meta?.source?.subagent?.thread_spawn;
/** Someone sits at a console, as opposed to a script that runs `codex exec`. */
export const isConsole = meta => meta?.source === 'cli';

/** What to call a subagent: its role if it has one, and the name of its task. */
export function describeSub(meta) {
  const by = meta?.source?.subagent?.thread_spawn ?? {};
  const task = String(by.agent_path ?? '').split('/').at(-1).replace(/_/g, ' ').trim();
  return { type: oneLine(by.agent_role || 'subagent', 40), title: oneLine(task ? task[0].toUpperCase() + task.slice(1) : by.agent_nickname ?? '', 60) };
}

let names = { time: 0, byId: new Map() };

/** The name of a conversation. Codex appends to one file whenever one gets a name; the last one counts. */
export function nameOf(id) {
  try {
    const time = fs.statSync(NAMES).mtimeMs;
    if (time !== names.time) {
      const byId = new Map();
      for (const line of fs.readFileSync(NAMES, 'utf8').split('\n')) {
        try { const n = JSON.parse(line); byId.set(n.id, oneLine(n.thread_name, 60)); } catch { /* an empty or half line */ }
      }
      names = { time, byId };
    }
  } catch { return ''; }
  return names.byId.get(id) ?? '';
}

/**
 * The conversations that are open in some Codex. It holds a lock on a file for each, and may leave the
 * file behind when it is killed.
 */
export function openThreads() {
  let files = [];
  try { files = fs.readdirSync(LOCKS); } catch { return new Set(); }
  const ids = files.filter(f => /^[0-9a-f-]{36}\.lock$/i.test(f)).map(f => f.slice(0, -5).toLowerCase());
  if (!ids.length) return new Set();
  const held = process.platform === 'linux' ? heldOnLinux() : null;
  return new Set(ids.filter(id => {
    const file = path.join(LOCKS, `${id}.lock`);
    try {
      if (held) return held.has(fs.statSync(file).ino);
      // Windows does not let anyone read a locked file. Elsewhere only a lock of one's own would tell,
      // which could keep Codex out, so there a conversation counts as open while it is in use.
      if (process.platform === 'win32') return isLocked(file);
      const rollout = findRollout(id);
      return !!rollout && Date.now() - fs.statSync(rollout).mtimeMs < DAY / 24;
    } catch { return false; }
  }));
}

function isLocked(file) {
  const fd = fs.openSync(file, 'r');
  try { fs.readSync(fd, Buffer.alloc(1), 0, 1, 0); return false; } catch (e) { return e.code === 'EBUSY'; } finally { fs.closeSync(fd); }
}

function heldOnLinux() {
  try {
    return new Set(fs.readFileSync('/proc/locks', 'utf8').split('\n').map(l => Number(/\s[0-9a-f]+:[0-9a-f]+:(\d+)\s/i.exec(l)?.[1])));
  } catch { return null; }
}

/** Is a turn going on? The last mark of a beginning or an end tells. */
export function isBusy(file) {
  let text = '';
  try {
    const fd = fs.openSync(file, 'r');
    try {
      const size = fs.fstatSync(fd).size;
      const chunk = Buffer.alloc(Math.min(size, 256 * 1024));
      text = chunk.toString('utf8', 0, fs.readSync(fd, chunk, 0, chunk.length, size - chunk.length));
    } finally { fs.closeSync(fd); }
  } catch { return false; }
  const last = mark => text.lastIndexOf(`"payload":{"type":"${mark}"`);
  const end = Math.max(last('task_complete'), last('turn_aborted'));
  return last('task_started') > end || end < 0;
}

/** The projects Codex has worked in, in the form of projects.mjs. Runs of scripts are left out, as Codex itself does. */
export function listCodexProjects(sessionsPer = 6) {
  let files = [];
  try { files = fs.readdirSync(SESSIONS, { recursive: true }).filter(threadOf); } catch { return []; }
  const recent = [];
  for (const name of files) {
    const file = path.join(SESSIONS, name);
    try { recent.push({ file, time: fs.statSync(file).mtimeMs }); } catch { /* deleted just now */ }
  }
  const byCwd = new Map();
  for (const { file, time } of recent.sort((a, b) => b.time - a.time).slice(0, LISTED)) {
    const head = readHead(file);
    if (!head || isSub(head.meta) || head.meta.source === 'exec' || typeof head.meta.cwd !== 'string' || !fs.existsSync(head.meta.cwd)) continue;
    const { cwd } = head.meta;
    const key = process.platform === 'win32' ? cwd.toLowerCase() : cwd;
    const at = Math.round(time / 1000);
    if (!byCwd.has(key)) byCwd.set(key, { cwd, name: path.basename(cwd), time: at, sessions: [] });
    const { sessions } = byCwd.get(key);
    const id = threadOf(file);
    const title = nameOf(id) || head.title;
    if (title && sessions.length < sessionsPer) sessions.push({ id, title, time: at, harness: 'codex' });
  }
  return [...byCwd.values()];
}

// ---- what entries mean --------------------------------------------------------------------------------

/** A subagent's rollout may begin with a copy of the conversation that it came from. */
export function isOwn(entry, meta) {
  if (Number.isFinite(meta?.subagent_history_start_ordinal) && entry.ordinal < meta.subagent_history_start_ordinal) return false;
  return !entry.payload?.thread_id || !meta?.id || entry.payload.thread_id === meta.id;
}

const textOf = content => (Array.isArray(content) ? content.map(c => c?.text ?? '').join('') : String(content ?? ''));
/** The editor extension puts what is open in the editor before the prompt. */
const promptOf = item => textOf(item.content).split('## My request for Codex:').at(-1).trim();

/** The end of a wrapped command such as `powershell.exe -Command "…"` or `bash -lc "…"`. */
const commandOf = item => (Array.isArray(item.command) ? item.command.at(-1) : item.command) ?? '';
const fileName = file => path.basename(String(file).replace(/\\/g, '/'));

/** The kinds of item that stand for the use of a tool. */
const TOOLS = new Set(['CommandExecution', 'FileChange', 'McpToolCall', 'DynamicToolCall', 'WebSearch', 'ImageView', 'ImageGeneration', 'Extension', 'CollabAgentToolCall']);
export const isTool = item => TOOLS.has(item?.type);

const linesIn = text => (text ? String(text).replace(/\r?\n$/, '').split('\n') : []);
/** The lines that a change adds to a file. */
const added = change => (change.type === 'add' ? linesIn(change.content) : change.type === 'update' ? linesIn(change.unified_diff).filter(l => /^\+(?!\+\+ )/.test(l)).map(l => l.slice(1)) : []);

/** How many lines were written. A change that was refused or failed adds none. */
export function linesWritten(item) {
  if (item?.type !== 'FileChange' || item.status !== 'completed') return 0;
  return Object.values(item.changes ?? {}).reduce((sum, change) => sum + added(change).length, 0);
}

function parse(json) { try { return JSON.parse(json) ?? {}; } catch { return {}; } }

/** What a call is about to do. Codex mostly writes small scripts that call its tools; the first tool counts. */
function callLabel(call) {
  const input = String(call.input ?? '');
  const args = parse(call.arguments);
  const command = args.cmd ?? [args.command].flat().at(-1);
  const patch = /\*\*\* (Add|Update|Delete) File: (.+?)(?:\\n|\n|$)/.exec(input);
  if (patch) return `${{ Add: 'Writing', Update: 'Editing', Delete: 'Deleting' }[patch[1]]} ${oneLine(fileName(patch[2]), 42)}`;
  if (call.name === 'exec') {
    const cmd = /\bcmd["']?\s*:\s*("(?:[^"\\]|\\.)*"|'(?:[^'\\]|\\.)*'|`(?:[^`\\]|\\.)*`)/.exec(input)?.[1];
    if (cmd) return `Running ${oneLine(cmd[0] === '"' ? parse(cmd) : cmd.slice(1, -1), 42)}`;
    const tool = /\btools\.(\w+)/.exec(input)?.[1];
    return tool ? oneLine(tool.replace(/^mcp__/, '').replace(/_+/g, ' '), 42) : 'Running a script';
  }
  if (call.type === 'web_search_call') return 'Searching the web';
  if (command) return `Running ${oneLine(command, 42)}`;
  switch (call.name) {
    case 'spawn_agent': return `Delegating ${oneLine(args.task_name?.replace(/_/g, ' '), 42)}`.trim();
    case 'wait_agent': return 'Waiting for subagents';
    case 'wait': return 'Waiting for a command';
    case 'update_plan': return 'Planning';
    default: return oneLine(String(call.name ?? 'Using a tool').replace(/_+/g, ' '), 42);
  }
}

function whyStopped(error) {
  const kind = error.codex_error_info;
  if (typeof kind === 'string' && kind !== 'other') return kind.replace(/_/g, ' ');
  const message = String(error.message ?? 'error');
  return oneLine(parse(message).error?.message ?? message, 60);
}

/** What an entry says about the agent: { activity?, state? }. */
export function readState(entry) {
  const p = entry.payload ?? {};
  if (entry.type === 'response_item') {
    if (p.type === 'function_call' && p.name === 'request_user_input') return { state: 'attention', activity: 'Has a question' };
    if (/_call$/.test(p.type)) return { state: 'working', activity: callLabel(p) };
    if (/_call_output$/.test(p.type)) return { state: 'working', activity: 'Thinking' };
    return {};
  }
  if (entry.type !== 'event_msg') return {};
  switch (p.type) {
    case 'task_started': return { state: 'working', activity: 'Thinking' };
    case 'task_complete': return p.error ? { state: 'attention', activity: `Stopped: ${whyStopped(p.error)}` } : { state: 'idle', activity: '' };
    case 'turn_aborted': return { state: 'idle', activity: '' };
    case 'item_completed': return { state: 'working', activity: p.item?.type === 'AgentMessage' ? 'Writing a reply' : 'Thinking' };
    default: return {};
  }
}

/**
 * Does an entry show that the user has answered? A script that waits for a permission reports back
 * now and then, so the output of one does not.
 */
export function isAnswer(entry) {
  const p = entry.payload ?? {};
  if (entry.type === 'response_item') return p.type === 'function_call_output';
  return entry.type === 'event_msg' && (p.type === 'task_started' || p.type === 'item_completed' && (isTool(p.item) || p.item?.type === 'UserMessage'));
}

const bullet = (color, title, rest = '') => `\r\n\x1b[${color}m●\x1b[0m \x1b[1m${title}\x1b[0m${rest}\r\n`;

/** Console text for one entry, in the same style as for Claude Code. */
export function render(entry) {
  const p = entry.payload ?? {};
  if (entry.type === 'response_item' && p.name === 'request_user_input') {
    return (parse(p.arguments).questions ?? []).map(q => bullet(33, 'Question', ` ${indent(q.question)}`)).join('');
  }
  if (entry.type !== 'event_msg') return '';
  if (p.type === 'task_complete' && p.error) return `\r\n\x1b[31m■ Stopped: ${whyStopped(p.error)}\x1b[0m\r\n`;
  if (p.type === 'turn_aborted') return `\r\n\x1b[31m■ Interrupted\x1b[0m\r\n`;
  if (p.type !== 'item_completed') return '';
  const item = p.item ?? {};
  switch (item.type) {
    case 'UserMessage': {
      const text = promptOf(item);
      return text ? `\r\n\x1b[48;2;42;48;62m\x1b[1m> ${indent(text)}\x1b[K\x1b[0m\r\n` : '';
    }
    case 'AgentMessage': case 'Plan': {
      const text = indent((item.text ?? textOf(item.content)).trim()).replace(/\*\*([^*\r\n]+)\*\*/g, '\x1b[1m$1\x1b[22m').replace(/`([^`\r\n]+)`/g, '\x1b[38;2;150;190;255m$1\x1b[39m');
      return text ? `\r\n\x1b[97m●\x1b[0m ${text}\r\n` : '';
    }
    case 'Reasoning': return `\r\n\x1b[2;3m✻ Thinking…\x1b[0m\r\n`;
    case 'CommandExecution': return bullet(32, 'Ran', ` ${oneLine(commandOf(item), 160)}`) + resultLines(item.aggregated_output, item.status !== 'completed' || !!item.exit_code);
    case 'FileChange': return Object.entries(item.changes ?? {}).map(([file, change]) => {
      const failed = item.status !== 'completed';
      return bullet(32, { add: 'Wrote', update: 'Edited', delete: 'Deleted' }[change.type] ?? 'Changed', ` ${oneLine(fileName(file), 100)}`)
        + resultLines(failed ? item.stderr || `Not done: ${item.status}` : added(change).join('\n') || 'done', failed);
    }).join('');
    case 'McpToolCall': case 'DynamicToolCall': return bullet(32, clean(item.tool), item.server ? ` ${clean(item.server)}` : '');
    case 'WebSearch': return bullet(32, 'Searched the web', ` ${oneLine(item.query, 160)}`);
    case 'SubAgentActivity': return item.kind === 'started' ? bullet(36, 'Subagent', ` ${describeSub({ source: { subagent: { thread_spawn: { agent_path: item.agent_path } } } }).title}`) : '';
    case 'Extension': case 'ImageGeneration': case 'ImageView': return bullet(32, oneLine(String(item.kind ?? item.type).replace(/[._]/g, ' '), 60));
    case 'ContextCompaction': return `\r\n\x1b[2m✻ Conversation compacted\x1b[0m\r\n`;
    default: return '';
  }
}
