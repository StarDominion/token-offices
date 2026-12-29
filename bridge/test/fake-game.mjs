// Stands in for the office window: connects, closes when the bridge says so or when a file named "close" appears.
import fs from 'node:fs';
import path from 'node:path';
import WebSocket from 'ws';

const home = process.env.AI_OFFICE_HOME;
const { port, token } = JSON.parse(fs.readFileSync(path.join(home, 'bridge.json'), 'utf8'));
const ws = new WebSocket(`ws://127.0.0.1:${port}`, { headers: { authorization: `Bearer ${token}` } });
ws.on('message', d => { if (JSON.parse(d).t === 'quit') process.exit(0); });
fs.writeFileSync(path.join(home, 'game.pid'), String(process.pid));
setInterval(() => { if (fs.existsSync(path.join(home, 'close'))) process.exit(0); }, 50);
