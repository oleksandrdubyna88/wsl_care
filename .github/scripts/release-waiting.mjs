#!/usr/bin/env node
/**
 * How many merged changes wait for a release, for each release line (daily-full.yml and release-please.yml ask).
 *
 *   node .github/scripts/release-waiting.mjs
 *
 * A squash merge is one commit, so a line's number is its commits under its folder since its tag. A line with no tag yet
 * waits. Outputs: `waiting` (any line has at least one) and `due` (any line has BATCH or more: time for a release).
 * Exit 2 when git or the configuration cannot be read: a check that cannot look must not say "nothing waits".
 */
import { execFileSync } from 'node:child_process';
import { appendFileSync, readFileSync } from 'node:fs';

const BATCH = 5;
const git = (...args) => execFileSync('git', args, { encoding: 'utf8', timeout: 60_000 }).trim();

function count(folder, component, version) {
  const tag = `${component}-v${version}`;
  if (typeof version !== 'string' || git('tag', '--list', tag) === '') return { tag, n: Infinity };
  const n = Number.parseInt(git('rev-list', '--count', `refs/tags/${tag}..HEAD`, '--', `${folder}/`), 10);
  if (Number.isNaN(n)) throw new TypeError(`git gave no count for ${tag}`);
  return { tag, n };
}

try {
  const { packages } = JSON.parse(readFileSync('release-please-config.json', 'utf8'));
  const versions = JSON.parse(readFileSync('.release-please-manifest.json', 'utf8'));
  const lines = Object.entries(packages).map(([folder, p]) => count(folder, p.component, versions[folder]));
  if (lines.length === 0) throw new TypeError('no package in release-please-config.json');
  const said = [
    ...lines.map(({ tag, n }) => `${tag}: ${n === Infinity ? 'not released yet' : `${n} merged change(s) wait`}`),
    `waiting=${lines.some(({ n }) => n > 0)}`,
    `due=${lines.some(({ n }) => n >= BATCH)}`,
  ];
  console.log(said.join('\n'));
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `${said.slice(-2).join('\n')}\n`);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${said.map((s) => `- ${s}`).join('\n')}\n`);
} catch (error) {
  console.error(`release-waiting: ${error.message}`);
  process.exitCode = 2;
}
