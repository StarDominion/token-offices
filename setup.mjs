// One-time setup: installs the bridge's packages, builds the office and records where Godot is.
//   node setup.mjs [--if-needed] [path to Godot 4.8 .NET]
// With --if-needed it does nothing when the office is set up and built from the current code.
// Needs Node.js 20+, the .NET 10 SDK and the .NET ("mono") build of Godot 4.8.
import fs from 'node:fs';
import path from 'node:path';
import { execSync, spawnSync } from 'node:child_process';
import { OFFICE_HOME, ROOT } from './bridge/paths.mjs';

const configFile = path.join(OFFICE_HOME, 'config.json');
const args = process.argv.slice(2).filter(a => a && a !== '--if-needed');
let config = {};
try { config = JSON.parse(fs.readFileSync(configFile, 'utf8')); } catch { /* first run */ }
const godot = args[0] || config.godot;

function isReady() {
  const office = path.join(ROOT, 'office');
  const built = path.join(office, '.godot', 'mono', 'temp', 'bin', 'Debug', 'AiOffice.dll');
  if (args[0] || config.root !== ROOT || !fs.existsSync(config.godot || '') || !fs.existsSync(built)) return false;
  if (!fs.existsSync(path.join(ROOT, 'bridge', 'node_modules', 'node-pty'))) return false;
  const sources = [path.join(office, 'AiOffice.csproj'), path.join(office, 'project.godot')];
  for (const dir of ['scripts', 'test']) for (const f of fs.readdirSync(path.join(office, dir))) if (f.endsWith('.cs')) sources.push(path.join(office, dir, f));
  const time = fs.statSync(built).mtimeMs;
  return sources.every(f => fs.statSync(f).mtimeMs <= time);
}
if (process.argv.includes('--if-needed') && isReady()) process.exit(0);

/** Accepts the program or the folder it was unzipped into. Only .NET builds have GodotSharp beside them. */
function resolveGodot(p) {
  if (!p || !fs.existsSync(p)) return null;
  const dir = fs.statSync(p).isDirectory() ? p : path.dirname(p);
  if (!fs.existsSync(path.join(dir, 'GodotSharp'))) return null;
  if (dir !== p) return path.resolve(p);
  const exe = fs.readdirSync(p).find(f => /^godot.*(\.exe|x86_64|arm64)$/i.test(f) && !/console/i.test(f));
  return exe ? path.resolve(p, exe) : null;
}

// Look next to this folder when no path was given.
const nearby = fs.readdirSync(path.dirname(ROOT)).filter(d => /^Godot_v4\.8-stable.*mono/i.test(d)).map(d => path.join(path.dirname(ROOT), d));
const found = (args[0] ? [args[0]] : [godot, ...nearby]).map(resolveGodot).find(Boolean);
if (!found) {
  console.error(args[0]
    ? `This is not a .NET build of Godot (no GodotSharp folder beside it): ${args[0]}`
    : 'The .NET build of Godot 4.8 was not found. Start again with its path: start.bat <path to Godot>');
  process.exit(1);
}

if (!fs.existsSync(path.join(ROOT, 'bridge', 'node_modules', 'node-pty'))) {
  console.log('Installing the bridge packages…');
  execSync('npm install --no-fund --no-audit', { cwd: path.join(ROOT, 'bridge'), stdio: 'inherit' });
}
console.log('Building the office…');
const build = spawnSync('dotnet', ['build', path.join(ROOT, 'office', 'AiOffice.csproj'), '--nologo', '-v', 'q'], { stdio: 'inherit' });
if (build.status !== 0) {
  console.error(build.error ? 'The .NET SDK was not found. Install version 10 from dotnet.microsoft.com.' : 'The build failed.');
  process.exit(1);
}
spawnSync(found, ['--headless', '--path', path.join(ROOT, 'office'), '--import'], { stdio: 'ignore' });

fs.mkdirSync(OFFICE_HOME, { recursive: true });
fs.writeFileSync(configFile, JSON.stringify({ root: ROOT, godot: found }, null, 2));
console.log(`Ready. Godot: ${found}`);
