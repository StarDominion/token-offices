// The offices that the user can go back to. The first of each mode has no id and keeps its files in the folder
// of the office itself. The window makes the others, each in a folder with a save.json that has its name and mode.
import fs from 'node:fs';
import path from 'node:path';
import { OFFICE_HOME } from './paths.mjs';

/** Finds a save. A new one is told how many tokens were earned before it, since those do not count for it. */
export function openSave(mode, id, earned, home = OFFICE_HOME) {
  if (!id) return { id: '', mode, folder: home, base: 0 };
  if (typeof id !== 'string' || !/^[a-z0-9]{1,40}$/i.test(id)) throw new Error('That save is not valid');
  const folder = path.join(home, 'saves', id);
  const file = path.join(folder, 'save.json');
  let about;
  try { about = JSON.parse(fs.readFileSync(file, 'utf8')); } catch { throw new Error('That save could not be read'); }
  if (about?.mode !== mode) throw new Error('That save belongs to the other mode');
  if (!Number.isFinite(about.base)) {
    about.base = earned;
    fs.writeFileSync(`${file}.new`, JSON.stringify(about));
    fs.renameSync(`${file}.new`, file);
  }
  return { id, mode, folder, base: about.base };
}
