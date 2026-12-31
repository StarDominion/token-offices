// Passes a hook event to the office, if one is open. Never prints and never fails: output from a
// hook would end up in the conversation, and a closed office must not get in the way.
// The argument says which program calls it: claude if there is none, or codex.
import { ask, readJson } from './office-home.mjs';

if (readJson('bridge.json')) {
  const parts = [];
  for await (const part of process.stdin) parts.push(part);
  await ask('/hook', { method: 'POST', body: Buffer.concat(parts), headers: { 'x-office-harness': process.argv[2] || 'claude' } });
}
