// Stands in for Claude Code in tests: prints its arguments and environment, then echoes input.
process.stdin.setRawMode?.(true);
process.stdout.write(`\x1b[1mfake claude\x1b[0m\r\nargs=${process.argv.slice(2).length} nested=${process.env.CLAUDECODE ?? 'no'} agent=${process.env.AI_OFFICE_AGENT ? 'yes' : 'no'}\r\n`);
process.stdout.write('╭──╮\r\n\x1b[38;2;217;119;87m✻ colour\x1b[0m\r\n> ');
process.stdin.on('data', d => {
  const s = d.toString();
  if (s === '\x03') process.exit(0);
  if (s === 'x') process.exit(3);
  process.stdout.write(s.replace(/\r/g, '\r\n> '));
});
