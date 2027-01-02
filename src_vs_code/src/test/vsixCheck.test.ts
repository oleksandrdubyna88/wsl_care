import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { BUNDLED_EXE_FILE, shippedAllowlist } from './support/bundledExe';
import { BUNDLE, EXTENSION_ROOT } from './support/paths';
import { additional, critical } from './support/suites';
import { listLines, machineUserNames, VSIX_OWN_FILES, vsixEntryName, vsixFindings, type VsixCheckOptions } from './support/vsixCheck';

/**
 * The `.vsix` content checks, each shown RED by planting the offending content into an otherwise clean archive.
 * `scripts/check-vsix.mjs` runs the same function over the real `.vsix`.
 */

const SHIPPED = shippedAllowlist();
const ALLOWLIST = SHIPPED.files;
const DENYLIST = listLines(fs.readFileSync(path.join(EXTENSION_ROOT, 'vsix-denylist.txt'), 'utf8'));
const OPTIONS: VsixCheckOptions = { expectedFiles: ALLOWLIST, deniedWords: ['someowner', ...DENYLIST], release: false, ...(SHIPPED.exe === undefined ? {} : { bundledExeDigest: SHIPPED.exe.digest }) };
const BUNDLE_ENTRY = 'extension/dist/extension.js';
const BACKSLASH = String.fromCharCode(92);
/** The vsixmanifest of a targeted package, as vsce 4.0.0 writes its Identity (E7.S5a §3.3). */
const TARGETED_MANIFEST = '<?xml version="1.0"?><PackageManifest><Metadata><Identity Language="en-US" Id="ai-os-care" Version="0.4.0" Publisher="p" TargetPlatform="win32-x64"/></Metadata></PackageManifest>';

/** A clean archive: every allowlisted file as vsce names it, from disk (the fetched exe as fetched), plus vsce's own two files. */
function cleanEntries(): Map<string, Buffer> {
  assert.ok(fs.existsSync(BUNDLE), 'npm test bundles before it tests');
  const entries = new Map<string, Buffer>(VSIX_OWN_FILES.map((name) => [name, Buffer.from(name === 'extension.vsixmanifest' ? TARGETED_MANIFEST : '<?xml version="1.0"?><x/>')]));
  for (const file of ALLOWLIST) {
    entries.set(vsixEntryName(file), fs.readFileSync(path.join(EXTENSION_ROOT, file)));
  }

  return entries;
}

function planted(entry: string, text: string): Map<string, Buffer> {
  const entries = cleanEntries();
  const before = entries.get(entry) ?? Buffer.alloc(0);
  entries.set(entry, Buffer.concat([before, Buffer.from(`\n${text}\n`, 'utf8')]));

  return entries;
}

function inBundle(literal: string): Map<string, Buffer> {
  return planted(BUNDLE_ENTRY, `var planted = ${JSON.stringify(literal)};`);
}

/** A stand-in exe carrying exactly what the real one carries and the text scan would refuse: the runner's build path and `\wsl`. */
const FAKE_EXE = Buffer.from(`MZ${BACKSLASH}${BACKSLASH}wsl.localhost D:${BACKSLASH}a${BACKSLASH}wsl_care${BACKSLASH}src build`, 'utf8');
const EXE_ENTRY = 'extension/bin/wsl-care.exe';

/** The clean archive with the stand-in exe, and options that know `digest` and list the exe. */
function withExe(digest: string): { entries: Map<string, Buffer>; options: VsixCheckOptions } {
  const entries = cleanEntries();
  entries.delete(EXE_ENTRY);
  entries.set(EXE_ENTRY, FAKE_EXE);
  const expectedFiles = [...new Set([...ALLOWLIST, BUNDLED_EXE_FILE])];

  return { entries, options: { ...OPTIONS, expectedFiles, bundledExeDigest: digest } };
}

critical('E7.S5a: a wrong digest is refused, and the exe is then scanned like any file', () => {
  const { entries, options } = withExe('0'.repeat(64));
  const findings = vsixFindings(entries, options).join(' | ');
  assert.match(findings, /extension\/bin\/wsl-care\.exe is not the fetched member: its SHA-256 is [0-9a-f]{64}, bin\/wsl-care\.exe\.sha256 says 0{64}/);
  assert.match(findings, /extension\/bin\/wsl-care\.exe:1 holds a drive path/);
});

/** The names `scripts/check-vsix.mjs` denies for a machine whose account reads as `candidates`, plus the denylist. */
function machineOptions(candidates: readonly (string | undefined)[]): VsixCheckOptions {
  return { ...OPTIONS, deniedWords: [...machineUserNames(candidates), ...DENYLIST] };
}

additional('a PERSON\'s account is still refused in prose — as a path segment and as a word — even beside a service account', () => {
  const options = machineOptions(['jdoe', 'JDoe', 'runner']);
  const asPath = vsixFindings(planted('extension/changelog.md', `notes in C:${BACKSLASH}Users${BACKSLASH}jdoe${BACKSLASH}notes, the runner said`), options);
  assert.deepEqual(asPath.map((f) => f.replace(/:\d+/, '')), ['extension/changelog.md holds a drive path', 'extension/changelog.md holds denied word #1 (a user name or a denylist entry; not printed)']);
  const asWord = vsixFindings(planted('extension/readme.md', 'thanks jdoe for the runner'), options);
  assert.deepEqual(vsixFindings(planted('extension/readme.md', 'the folder %APPDATA% of Windows'), options), [], 'a variable that is the same on every PC');
  assert.equal(vsixFindings(planted('extension/readme.md', 'the folder AppData of Windows'), options).length, 1);
  assert.deepEqual(vsixFindings(planted('extension/readme.md', `la extensión:${BACKSLASH}n`), options), [], 'an accented word is no drive');
  assert.deepEqual(asWord, ['extension/readme.md holds denied word #1 (a user name or a denylist entry; not printed)']);
  assert.equal(asWord.join(' ').toLowerCase().includes('jdoe'), false, 'the name itself is never printed');
  assert.equal(vsixFindings(inBundle('built by jdoe'), options).length, 1, 'and in a string literal of the bundle');
});
