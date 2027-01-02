#!/usr/bin/env node
/**
 * Runs the compiled tests of one suite: `node scripts/run-tests.mjs [critical|additional|all]` (default `all`; anything
 * else exits 2). A test is declared through `src/test/support/suites.ts` alone; `WSL_CARE_SUITE`, which this script sets,
 * decides there which tests are registered. A file that declares no test of the asked suite is not started, and a run that
 * executed no test at all is red.
 *
 * The files are found by walking `out/test` rather than by a glob: a quoted glob reaches node verbatim on Linux, unquoted
 * cmd passes it verbatim on Windows, and `node --test <dir>` once executed the DIRECTORY as a module.
 *
 * Every test process is started with `--require out/test/support/noRealWsl.js`: a tripwire that makes any attempt to
 * spawn a `wsl` / `wsl.exe` throw inside the test process, so no test can reach the real WSL.
 */
import { spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readdirSync, readFileSync } from 'node:fs';
import { availableParallelism, tmpdir } from 'node:os';
import { join } from 'node:path';

import { removeFolder } from './remove-folder.mjs';

const SUITES = ['critical', 'additional'];
const TEST_DIR = join('out', 'test');
const SUFFIX = '.test.js';
const TRIPWIRE = join(TEST_DIR, 'support', 'noRealWsl.js');

const asked = process.argv.slice(2);
const suite = asked[0] ?? 'all';
if (asked.length > 1 || ![...SUITES, 'all'].includes(suite)) {
  console.error(`run-tests: unknown suite ${JSON.stringify(asked.join(' '))} — critical, additional or all (the default)`);
  process.exit(2);
}

// Lowered before anything is spawned, so every test process inherits it — BelowNormal on Windows, nice 19
// elsewhere, nothing under CI.
await import('./lower-priority.mjs');

/**
 * At most 8 test files at once. A CAP, never a raise: node's default is CPUs - 1, so below
 * nine threads — a CI runner — this is exactly that default.
 */
const TEST_CONCURRENCY = Math.max(1, Math.min(8, availableParallelism() - 1));

/** Every `*.test.js` under `dir`, depth first, sorted; an absent directory contributes nothing. */
function discover(dir) {
  let entries;
  try {
    entries = readdirSync(dir, { withFileTypes: true });
  } catch {
    return [];
  }

  return entries
    .sort((a, b) => a.name.localeCompare(b.name))
    .flatMap((entry) => {
      const full = join(dir, entry.name);
      if (entry.isDirectory()) {
        return discover(full);
      }

      return entry.name.endsWith(SUFFIX) ? [full] : [];
    });
}

/** The suites a compiled test file declares tests of: tsc writes each call as `(0, suites_1.critical)(…)`. */
function suitesOf(file) {
  const text = readFileSync(file, 'utf8');

  return SUITES.filter((name) => new RegExp(`\\bsuites_\\d+\\.${name}\\)?\\(`).test(text));
}

function refuse(why) {
  console.error(`run-tests: ${why}`);
  process.exit(1);
}

const found = discover(TEST_DIR).map((file) => ({ file, suites: suitesOf(file) }));
if (found.length === 0) {
  refuse(`no compiled test files in ${TEST_DIR} — did the compile step run?`);
}
if (!existsSync(TRIPWIRE)) {
  refuse(`the tripwire ${TRIPWIRE} is missing — refusing to run tests that could reach the real wsl.exe`);
}
const undeclared = found.filter((f) => f.suites.length === 0).map((f) => f.file);
if (undeclared.length > 0) {
  refuse(`no critical() or additional() test in ${undeclared.join(', ')}`);
}
const files = found.filter((f) => suite === 'all' || f.suites.includes(suite)).map((f) => f.file);
if (files.length === 0) {
  refuse(`no test file declares a test of the suite ${suite}`);
}
console.log(`run-tests: suite ${suite}, ${files.length} of ${found.length} compiled test file(s)`);

const folder = mkdtempSync(join(tmpdir(), 'wsl-care-tests-'));
const counts = join(folder, 'counts.json');
const result = spawnSync(process.execPath, [
  '--require', `./${TRIPWIRE.split('\\').join('/')}`,
  '--test', `--test-concurrency=${TEST_CONCURRENCY}`,
  '--test-reporter=spec', '--test-reporter-destination=stdout',
  '--test-reporter=./scripts/count-reporter.mjs', `--test-reporter-destination=${counts}`,
  ...files,
], { stdio: 'inherit', env: { ...process.env, WSL_CARE_SUITE: suite } });
const { executed, skipped } = existsSync(counts) ? JSON.parse(readFileSync(counts, 'utf8') || '{}') : {};
removeFolder(folder);

console.log(`run-tests: suite ${suite}, ${executed ?? 0} test(s) executed, ${skipped ?? 0} skipped on this machine`);
if (!executed) {
  refuse(`the suite ${suite} executed no test`);
}
process.exit(result.status ?? 1);
