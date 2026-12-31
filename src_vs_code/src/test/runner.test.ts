import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';

import { KILL_GRACE_MS, OUTPUT_LIMITS, spawnRunner, type ProcessResult } from '../process/runner';
import { additional, critical } from './support/suites';

/**
 * The runner seam against `node -e` children (never `wsl.exe`): argv verbatim with no shell, every wait bounded, and
 * the child killed when it is not.
 */

const node = process.execPath;

function script(body: string, timeoutMs = 10_000): Promise<ProcessResult> {
  return spawnRunner({ file: node, args: ['-e', body], timeoutMs });
}

function alive(pid: number): boolean {
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
}

critical('argv reaches the child verbatim — no shell expands, splits or quotes it', async () => {
  const tricky = ['$HOME', '%PATH%', 'a b', '"quoted"', '&& echo pwned', "it's", '*', '-u root'];
  const result = await spawnRunner({ file: node, args: ['-e', 'process.stdout.write(JSON.stringify(process.argv.slice(1)))', ...tricky], timeoutMs: 10_000 });
  assert.ok(result.kind === 'exited', JSON.stringify(result));
  assert.deepEqual(JSON.parse(result.stdout.toString('utf8')), tricky);
});

critical('a child past its ceiling is reported timed out within the ceiling plus the kill grace, and is dead afterwards', async () => {
  const started = Date.now();
  const result = await script('process.stdout.write(String(process.pid)); setTimeout(() => {}, 60_000)', 700);
  const elapsed = Date.now() - started;
  assert.equal(result.kind, 'timedOut', JSON.stringify(result));
  assert.ok(result.kind === 'timedOut');
  assert.equal(result.timeoutMs, 700);
  assert.ok(elapsed < 700 + KILL_GRACE_MS + 3_000, `the runner waited ${elapsed} ms`);
  const pid = Number(result.stdout.toString('utf8'));
  assert.ok(pid > 0, 'the child printed its pid before hanging');
  assert.equal(alive(pid), false, `the timed-out child ${pid} is still running`);
});

additional('a child that floods stdout past the cap is killed and reported, not buffered without bound', async () => {
  const result = await script(`const b = Buffer.alloc(1024 * 1024, 120); for (let i = 0; i < ${OUTPUT_LIMITS.stdout / (1024 * 1024) + 2}; i++) process.stdout.write(b);`, 60_000);
  assert.deepEqual(result, { kind: 'tooMuchOutput', stream: 'stdout', limitBytes: OUTPUT_LIMITS.stdout });
});

/** A child that reads stdin to its end and prints how many bytes arrived and their SHA-256. */
const STDIN_DIGEST = "const h = require('node:crypto').createHash('sha256'); let n = 0; process.stdin.on('data', (c) => { n += c.length; h.update(c); }); process.stdin.on('end', () => process.stdout.write(JSON.stringify([n, h.digest('hex')])));";

/** 10 000 anonymous-volume names, one per line — the most A4's shown list may carry (650 000 bytes, research facts row 20). */
function tenThousandNames(): Buffer {
  const lines = Array.from({ length: 10_000 }, (_, i) => `${i.toString(16).padStart(8, '0')}${'ab'.repeat(28)}\n`);
  return Buffer.from(lines.join(''), 'utf8');
}

critical('stdin reaches the child byte for byte and is ENDED: 650 000 bytes arrive whole and the child sees its end', async () => {
  const input = tenThousandNames();
  assert.equal(input.length, 650_000);
  const result = await spawnRunner({ file: node, args: ['-e', STDIN_DIGEST], timeoutMs: 10_000, stdin: input });
  assert.ok(result.kind === 'exited', JSON.stringify(result));
  const expected = createHash('sha256').update(input).digest('hex');
  assert.deepEqual(JSON.parse(result.stdout.toString('utf8')), [650_000, expected]);
});

additional('S2: withoutEnv removes a variable from the inherited environment — even when the request itself sets it', async () => {
  const before = process.env.WSLENV;
  process.env.WSLENV = 'PATH/l:USERPROFILE/p';
  try {
    const probe = ['-e', 'process.stdout.write(JSON.stringify([process.env.WSLENV ?? null, typeof process.env.PATH]))'];
    const kept = await spawnRunner({ file: node, args: probe, timeoutMs: 10_000 });
    assert.ok(kept.kind === 'exited');
    assert.deepEqual(JSON.parse(kept.stdout.toString('utf8')), ['PATH/l:USERPROFILE/p', 'string'], 'without withoutEnv it is inherited (the subject is present)');
    const stripped = await spawnRunner({ file: node, args: probe, timeoutMs: 10_000, env: { WSLENV: 'x' }, withoutEnv: ['WSLENV'] });
    assert.ok(stripped.kind === 'exited');
    assert.deepEqual(JSON.parse(stripped.stdout.toString('utf8')), [null, 'string'], 'gone, and the rest of the environment kept');
  } finally {
    if (before === undefined) {
      delete process.env.WSLENV;
    } else {
      process.env.WSLENV = before;
    }
  }
});
