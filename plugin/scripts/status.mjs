// Prints who is in the office right now.
import { ask } from './office-home.mjs';

const health = await (await ask('/health'))?.json();
if (!health) console.log('The office is closed.');
else {
  console.log(`The office is open with ${health.agents.length} agent(s).`);
  for (const a of health.agents) {
    const kind = { managed: 'session', watched: 'session outside the office', sub: a.type === 'subagent' ? a.type : `${a.type} subagent` }[a.kind];
    console.log(`- ${a.project}: ${a.title || 'untitled'} (${a.harness === 'codex' ? 'Codex' : 'Claude Code'} ${kind}), ${a.state}${a.activity ? `, ${a.activity}` : ''}`);
  }
}
