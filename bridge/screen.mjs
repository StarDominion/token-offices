// A terminal screen: feeds bytes to xterm's headless emulator and reads back changed rows.
import xterm from '@xterm/headless';
import unicode11 from '@xterm/addon-unicode11';

export const COLS = 110;
export const ROWS = 32;
export const DEFAULT_FG = 0xd6dbe5;
export const DEFAULT_BG = 0x10131a;

const BOLD = 1, DIM = 2, ITALIC = 4, UNDERLINE = 8, STRIKE = 16;

const PALETTE = (() => {
  const p = [0x1c2029, 0xe5636f, 0x7fc98a, 0xe6c07b, 0x6cb0f5, 0xc793e6, 0x5fc4cf, 0xc8cfda,
    0x6b7486, 0xff8791, 0xa0e3a9, 0xffdb94, 0x93c8ff, 0xe0b2f7, 0x86dfe8, 0xffffff];
  const level = [0, 95, 135, 175, 215, 255];
  for (let i = 0; i < 216; i++) p.push(level[Math.floor(i / 36)] << 16 | level[Math.floor(i / 6) % 6] << 8 | level[i % 6]);
  for (let i = 0; i < 24; i++) { const v = 8 + i * 10; p.push(v << 16 | v << 8 | v); }
  return p;
})();

export class Screen {
  constructor({ cols = COLS, rows = ROWS, onReply } = {}) {
    this.term = new xterm.Terminal({
      cols, rows, scrollback: 4000, allowProposedApi: true, convertEol: false,
      ...(process.platform === 'win32' && onReply ? { windowsPty: { backend: 'conpty', buildNumber: 19045 } } : {}),
    });
    this.term.loadAddon(new unicode11.Unicode11Addon());
    this.term.unicode.activeVersion = '11';
    // Programs ask the terminal questions (cursor position, device type); answers go back to them.
    if (onReply) this.term.onData(onReply);
    this.sent = [];
    this.dirty = true;
  }

  write(data) {
    this.term.write(data, () => { this.dirty = true; });
  }

  /** Wheel: programs that track the mouse get the event, otherwise scroll our own history. */
  scroll(lines, toProgram) {
    if (toProgram && this.term.modes.mouseTrackingMode !== 'none') {
      const code = lines < 0 ? 64 : 65;
      const at = `${this.term.cols >> 1};${this.term.rows >> 1}`;
      toProgram(`\x1b[<${code};${at}M`.repeat(Math.min(10, Math.abs(lines))));
      return;
    }
    this.term.scrollLines(lines);
    this.dirty = true;
  }

  toBottom() {
    this.term.scrollToBottom();
    this.dirty = true;
  }

  /** Changed rows since the last call, or every row when `full`. Null when nothing changed. */
  frame(full = false) {
    if (!full && !this.dirty) return null;
    this.dirty = false;
    const buf = this.term.buffer.active;
    const { cols, rows } = this.term;
    const lines = {};
    let changed = full;
    for (let y = 0; y < rows; y++) {
      const runs = readRow(buf.getLine(buf.viewportY + y), cols);
      const key = JSON.stringify(runs);
      if (full || this.sent[y] !== key) { lines[y] = runs; this.sent[y] = key; changed = true; }
    }
    const back = buf.baseY - buf.viewportY;
    const hidden = back > 0 || !!this.term._core?.coreService?.isCursorHidden;
    const cursor = hidden ? [-1, -1] : [buf.cursorX, buf.cursorY];
    if (String(cursor) !== String(this.cursor) || back !== this.back) changed = true;
    this.cursor = cursor;
    this.back = back;
    return changed ? { cols, rows, full, lines, cursor, back } : null;
  }

  text() {
    const buf = this.term.buffer.active;
    return Array.from({ length: this.term.rows }, (_, y) => buf.getLine(buf.viewportY + y)?.translateToString(true) ?? '').join('\n');
  }

  dispose() { this.term.dispose(); }
}

/**
 * One row as [x, text, fg, bg, flags, cellsPerChar] runs. bg is -1 for the screen's own background.
 * Printable ASCII is grouped by style; other characters only with copies of themselves, because
 * the client has to place each of those on the grid itself.
 */
function readRow(line, cols) {
  const runs = [];
  if (!line) return runs;
  let run = null;
  const cell = line.getCell(0);
  for (let x = 0; x < cols; x++) {
    if (!line.getCell(x, cell)) break;
    const width = cell.getWidth();
    if (width === 0) continue;
    let fg = cell.isFgDefault() ? DEFAULT_FG : cell.isFgRGB() ? cell.getFgColor() : PALETTE[cell.getFgColor()];
    let bg = cell.isBgDefault() ? -1 : cell.isBgRGB() ? cell.getBgColor() : PALETTE[cell.getBgColor()];
    if (cell.isInverse()) [fg, bg] = [bg === -1 ? DEFAULT_BG : bg, fg];
    let ch = cell.getChars() || ' ';
    if (cell.isInvisible()) ch = ' ';
    const flags = (cell.isBold() ? BOLD : 0) | (cell.isDim() ? DIM : 0) | (cell.isItalic() ? ITALIC : 0)
      | (cell.isUnderline() ? UNDERLINE : 0) | (cell.isStrikethrough() ? STRIKE : 0);
    const kind = ch.length === 1 && ch >= ' ' && ch <= '~' ? 'a' : ch;
    if (run && run.kind === kind && run.fg === fg && run.bg === bg && run.flags === flags && run.width === width) run.text += ch;
    else { run = { kind, x, text: ch, fg, bg, flags, width }; runs.push(run); }
  }
  return runs
    .filter(r => r.bg !== -1 || r.flags & (UNDERLINE | STRIKE) || r.text.trim() !== '')
    .map(r => [r.x, r.text, r.fg, r.bg, r.flags, r.width]);
}
