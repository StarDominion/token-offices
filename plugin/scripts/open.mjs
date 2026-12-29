// Opens the 3D office window. The location is recorded by setup.mjs in ~/.ai-office/config.json.
import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { ask, readJson } from './office-home.mjs';

const config = readJson('config.json');
if (!config?.root || !fs.existsSync(path.join(config.root, 'office', 'project.godot'))) {
  console.log('The office is not set up on this computer. Run "node setup.mjs" in the godot-ai-office folder first.');
  process.exit(1);
}
if (!config.godot || !fs.existsSync(config.godot)) {
  console.log(`Godot was not found at ${config.godot || '(not set)'}. Run "node setup.mjs <path to Godot 4.8 .NET>" in ${config.root}.`);
  process.exit(1);
}
const health = await (await ask('/health'))?.json();
if (health?.clients > 0) {
  console.log('The office is already open.');
  process.exit(0);
}
// The office must not inherit this session's identity.
const env = Object.fromEntries(Object.entries(process.env).filter(([k]) => k !== 'AI_OFFICE_AGENT'));
spawn(config.godot, ['--path', path.join(config.root, 'office')], { detached: true, stdio: 'ignore', env }).unref();
console.log('Opening the office.');
