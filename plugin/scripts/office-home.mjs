import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

export const OFFICE_HOME = process.env.AI_OFFICE_HOME || path.join(os.homedir(), '.ai-office');

export function readJson(name) {
  try { return JSON.parse(fs.readFileSync(path.join(OFFICE_HOME, name), 'utf8')); } catch { return null; }
}

export async function ask(url, options = {}) {
  const bridge = readJson('bridge.json');
  if (!bridge) return null;
  try {
    return await fetch(`http://127.0.0.1:${bridge.port}${url}`, {
      ...options,
      headers: { authorization: `Bearer ${bridge.token}`, 'x-office-agent': process.env.AI_OFFICE_AGENT || '', ...options.headers },
      signal: AbortSignal.timeout(1200),
    });
  } catch { return null; }
}
