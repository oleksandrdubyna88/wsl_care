#!/usr/bin/env node
/**
 * Did both suites already pass on this commit in an earlier daily run? (daily-full.yml)
 *
 *   node .github/scripts/full-run-passed.mjs <check-runs.json>     (gh api --paginate --slurp …/commits/<sha>/check-runs)
 *
 * The proof is one green check for EVERY leg below, under the job name of the daily run, each leg judged by its newest run.
 * Every doubt answers `passed=false`, which runs the suites. A renamed leg is not found, so the suites run.
 */
import { appendFileSync, readFileSync } from 'node:fs';

const LEGS = [
  ...['linux-x64', 'linux-arm64', 'win-x64'].map((rid) => `daemon / daemon · build · test · aot (${rid})`),
  ...['windows-latest', 'ubuntu-24.04'].map((os) => `extension / extension · typecheck · lint · test (${os})`),
];

const runs = JSON.parse(readFileSync(process.argv[2], 'utf8')).flatMap((page) => page.check_runs);
const missing = LEGS.filter((leg) => {
  const own = runs.filter((r) => r.name === leg && r.app?.slug === 'github-actions')
    .sort((a, b) => Date.parse(b.started_at) - Date.parse(a.started_at));
  return own[0]?.conclusion !== 'success';
});
console.log(missing.length === 0 ? 'both suites already passed on this commit' : `no green full run of: ${missing.join(', ')}`);
if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `passed=${missing.length === 0}\n`);
