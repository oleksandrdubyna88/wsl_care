#!/usr/bin/env node
/**
 * Writes src/settingsPage/settingKeys.json: the part of contracts/config-keys.json that the Settings page needs. The keys that only
 * an administrator sets are there by name alone, and a key that no daemon code reads is left out.
 *
 *   node scripts/setting-keys.mjs           writes the file
 *   node scripts/setting-keys.mjs --check   fails when the file does not follow the contract
 */
import { readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const FILE = join(ROOT, 'src', 'settingsPage', 'settingKeys.json');
const FIELDS = ['name', 'shape', 'default', 'safeDirection', 'min', 'max', 'zeroIsUnbounded', 'allowed', 'oneOf'];

export function settingKeysText() {
  const { keys } = JSON.parse(readFileSync(join(ROOT, '..', 'contracts', 'config-keys.json'), 'utf8'));
  const used = keys.filter((key) => !key.daemonUnused);
  const editable = used.filter((key) => !key.machineOnly).map((key) => JSON.stringify(Object.fromEntries(FIELDS.filter((f) => key[f] !== undefined && key[f] !== false || f === 'default').map((f) => [f, key[f]]))));
  const machine = used.filter((key) => key.machineOnly).map((key) => JSON.stringify(key.name));
  const unused = keys.filter((key) => key.daemonUnused).map((key) => JSON.stringify(key.name));

  return `{\n"unused": [${unused.join(', ')}],\n"machine": [\n${machine.join(',\n')}\n],\n"keys": [\n${editable.join(',\n')}\n]\n}\n`;
}

export function settingKeysAreCurrent() {
  return readFileSync(FILE, 'utf8') === settingKeysText();
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  if (!process.argv.includes('--check')) {
    writeFileSync(FILE, settingKeysText());
  } else if (!settingKeysAreCurrent()) {
    console.error('settingKeys.json does not follow contracts/config-keys.json: run node scripts/setting-keys.mjs');
    process.exit(1);
  }
}
