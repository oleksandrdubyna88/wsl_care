import * as fs from 'node:fs';
import * as path from 'node:path';

import { bodyOf, type Body } from './body';

/**
 * Where the tests find the repository's files — resolved from THIS compiled file (`out/test/support/paths.js`), never
 * from the working directory, so a run from any folder reads the same files (TypeScript doctrine §4: build in place).
 */

/** `src_vs_code/`. */
export const EXTENSION_ROOT = path.resolve(__dirname, '..', '..', '..');

/** The repository root, one above the extension. */
export const REPOSITORY_ROOT = path.resolve(EXTENSION_ROOT, '..');

/** `src_vs_code/src/` — the TypeScript sources the structural tests read. */
export const SOURCE_ROOT = path.join(EXTENSION_ROOT, 'src');

/** The compiled strict fake `wsl.exe` — a Node script, started through the same runner seam as the real one. */
export const FAKE_SCRIPT = path.join(EXTENSION_ROOT, 'out', 'test', 'fake', 'fakeWsl.js');

/** The bundle esbuild writes — what ships. */
export const BUNDLE = path.join(EXTENSION_ROOT, 'dist', 'extension.js');

/** `contracts/golden/` — written by the daemon's scenario harness (E5.S0), only READ here (plan §15g m7). */
export const GOLDEN_ROOT = path.join(REPOSITORY_ROOT, 'contracts', 'golden');

/** Every golden set present — `head` (E5.S0) and, once frozen at the E5 live gate, `daemon-0.1.0` — DERIVED from the folder. */
export function goldenSets(): string[] {
  return fs.readdirSync(GOLDEN_ROOT, { withFileTypes: true }).filter((e) => e.isDirectory()).map((e) => e.name).sort();
}

/** One golden file of `set`, parsed and CHECKED to be an object (`body.ts`) — `act-a13-preview-action.json`, `runs-show-done.json`. */
export function goldenFile(name: string, set = 'head'): Body {
  return bodyOf(JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, set, name), 'utf8')), `${set}/${name}`);
}

/** What the Windows program answers to `status`, parsed: made by the daemon's own verb over a Windows layout (#239). */
export const WINDOWS_STATUS = path.join(GOLDEN_ROOT, 'windows-status.json');

/** One golden answer by its verb, parsed. */
export function golden(set: string, verb: 'status' | 'preview' | 'doctor'): Body {
  return goldenFile(`${verb}.json`, set);
}

/** The panel's page script — what the webview runs, loaded from `media/` (`localResourceRoots`). */
export const PAGE_SCRIPT = path.join(EXTENSION_ROOT, 'media', 'panel.js');
