// Follows a session's transcript file and turns it into console text and a "doing now" label.
// The transcript format is internal to Claude Code, so everything here tolerates surprises.
import fs from 'node:fs';
import path from 'node:path';

const FIRST_READ = 2 * 1024 * 1024;

export class Tail {
  constructor(file, onEntry) {
    this.file = file;
    this.onEntry = onEntry;
    this.pos = -1;
    this.rest = Buffer.alloc(0);
  }

  poll() {
    let size;
    try { size = fs.statSync(this.file).size; } catch { return; }
    let skipPartial = false;
    if (this.pos < 0) { this.pos = Math.max(0, size - FIRST_READ); skipPartial = this.pos > 0; }
    if (size < this.pos) { this.pos = 0; this.rest = Buffer.alloc(0); }
    if (size === this.pos) return;
    let chunk = Buffer.alloc(size - this.pos);
    let fd;
    try {
      fd = fs.openSync(this.file, 'r');
      chunk = chunk.subarray(0, fs.readSync(fd, chunk, 0, chunk.length, this.pos));
    } catch { return; } finally { if (fd !== undefined) fs.closeSync(fd); }
    this.pos += chunk.length;
    let data = Buffer.concat([this.rest, chunk]);
    if (skipPartial) data = data.subarray(data.indexOf(10) + 1);
    let nl;
    while ((nl = data.indexOf(10)) >= 0) {
      const line = data.subarray(0, nl);
      data = data.subarray(nl + 1);
      const head = line.subarray(0, 40).toString('latin1');
      if (!line.length || head.includes('"type":"api-request')) continue; // large and never shown
      let entry;
      try { entry = JSON.parse(line.toString('utf8')); } catch { continue; }
      try { this.onEntry(entry); } catch (e) { console.error('transcript entry skipped:', e.message); }
    }
    this.rest = Buffer.from(data);
  }
}

const VERBS = {
  Bash: 'Running', PowerShell: 'Running', Read: 'Reading', Edit: 'Editing', Write: 'Writing', NotebookEdit: 'Editing',
  Grep: 'Searching', Glob: 'Finding', WebFetch: 'Fetching', WebSearch: 'Searching the web', Agent: 'Delegating', Task: 'Delegating',
  AskUserQuestion: 'Asking you', SubagentHandback: 'Reporting back', TodoWrite: 'Planning', Skill: 'Using a skill',
};

/** Strips control characters so transcript text can never drive the terminal. */
export const clean = s => String(s ?? '').replace(/\r\n?/g, '\n').replace(/\t/g, '    ').replace(/[\x00-\x09\x0b-\x1f\x7f-\x9f]/g, '');
export const oneLine = (s, n) => { const t = clean(s).replace(/\s+/g, ' ').trim(); return t.length > n ? t.slice(0, n - 1) + '…' : t; };

function toolTarget(name, input = {}) {
  if (input.file_path || input.notebook_path) return path.basename(String(input.file_path || input.notebook_path).replace(/\\/g, '/'));
  return input.description || input.command || input.pattern || input.query || input.url || input.skill || input.prompt || '';
}

export function toolLabel(name, input) {
  const target = oneLine(toolTarget(name, input), 42);
  return `${VERBS[name] || clean(name).replace(/^mcp__/, '').replace(/__/g, ' ')} ${target}`.trim();
}

function resultText(content) {
  if (typeof content === 'string') return content;
  if (Array.isArray(content)) return content.map(c => (c.type === 'text' ? c.text : `[${c.type}]`)).join('\n');
  return '';
}

/** Notes the harness adds as if they were prompts, such as "background task finished". */
const isNotice = entry => entry.isMeta || (entry.type === 'user' && entry.origin?.kind && entry.origin.kind !== 'human');

export const indent = s => clean(s).split('\n').join('\r\n  ');

/** The first lines of what a tool gave back. */
export function resultLines(text, failed) {
  const lines = clean(text).split('\n').filter(l => l.trim());
  const shown = lines.slice(0, 4).map((l, i) => `${i ? '     ' : '  ⎿  '}${l.slice(0, 200)}`);
  if (lines.length > 4) shown.push(`     … +${lines.length - 4} lines`);
  return `${failed ? '\x1b[31m' : '\x1b[2m'}${shown.join('\r\n') || '  ⎿  (no output)'}\x1b[0m\r\n`;
}

/** Console text for one transcript entry, in the style of Claude Code's own output. */
export function render(entry) {
  const content = entry.message?.content;
  if (!content || isNotice(entry) || (entry.type !== 'user' && entry.type !== 'assistant')) return '';
  const blocks = typeof content === 'string' ? [{ type: 'text', text: content }] : content;
  let out = '';
  for (const b of blocks) {
    if (b.type === 'text' && b.text?.trim()) {
      if (entry.type === 'user') {
        const text = b.text.replace(/<system-reminder>[\s\S]*?<\/system-reminder>/g, '').replace(/<ide_[a-z_]+>[\s\S]*?<\/ide_[a-z_]+>/g, '').trim();
        if (text) out += `\r\n\x1b[48;2;42;48;62m\x1b[1m> ${indent(text)}\x1b[K\x1b[0m\r\n`;
      } else {
        const text = indent(b.text.trim()).replace(/\*\*([^*\r\n]+)\*\*/g, '\x1b[1m$1\x1b[22m').replace(/`([^`\r\n]+)`/g, '\x1b[38;2;150;190;255m$1\x1b[39m');
        out += `\r\n\x1b[97m●\x1b[0m ${text}\r\n`;
      }
    } else if (b.type === 'thinking') {
      out += `\r\n\x1b[2;3m✻ Thinking…\x1b[0m\r\n`;
    } else if (b.type === 'tool_use' && b.name === 'SubagentHandback' && b.input?.message) {
      out += `\r\n\x1b[36m●\x1b[0m \x1b[1mReport\x1b[0m\r\n  ${indent(b.input.message)}\r\n`;
    } else if (b.type === 'tool_use') {
      out += `\r\n\x1b[32m●\x1b[0m \x1b[1m${clean(b.name)}\x1b[0m(${oneLine(b.input?.command || toolTarget(b.name, b.input), 160)})\r\n`;
    } else if (b.type === 'tool_result') {
      out += resultLines(resultText(b.content), b.is_error);
    }
  }
  return out;
}

/**
 * Does an entry show that the user has answered? The request that opened a permission prompt often reaches
 * the file after the hook did, so only a result or a new prompt (both "user" entries) does.
 */
export const isAnswer = entry => entry.type === 'user';

/** What an entry says about the agent: { activity?, state?, title? }. */
export function readState(entry) {
  if (entry.type === 'ai-title' && entry.aiTitle) return { title: oneLine(entry.aiTitle, 60) };
  if (entry.type === 'custom-title' && entry.customTitle) return { title: oneLine(entry.customTitle, 60) };
  const content = entry.message?.content;
  if (isNotice(entry)) return {};
  if (entry.type === 'user') {
    if (Array.isArray(content) && content.some(b => b.type === 'tool_result')) return { state: 'working', activity: 'Thinking' };
    const text = typeof content === 'string' ? content : content?.map(b => b.text || '').join(' ') || '';
    if (text.includes('[Request interrupted')) return { state: 'idle', activity: '' };
    return { state: 'working', activity: 'Thinking' };
  }
  if (entry.type === 'assistant' && Array.isArray(content)) {
    const tool = content.findLast(b => b.type === 'tool_use');
    if (tool) return { state: 'working', activity: toolLabel(tool.name, tool.input) };
    if (entry.message.stop_reason === 'end_turn' && content.some(b => b.type === 'text')) return { state: 'idle', activity: '' };
    return { state: 'working', activity: content.some(b => b.type === 'text') ? 'Writing a reply' : 'Thinking' };
  }
  return {};
}
