import assert from 'node:assert/strict';

import { ceilingMs } from '../client/ceilings';
import { VERB_NAMES, VERBS } from '../client/verbs';
import { WslCareClient } from '../client/WslCareClient';
import type { ProcessResult } from '../process/runner';
import { DEFAULT_NUMBERS } from '../settings/numbers';
import { TEST_ENV } from './support/fakeWorld';
import { golden } from './support/paths';
import { daemonArgv, exited, exitedUtf16, LIST_QUIET, LIST_RUNNING, LIST_VERBOSE, recordingRunner, verboseTable, type Scripted } from './support/recordingRunner';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { additional, critical } from './support/suites';

/**
 * `WslCareClient` against a recording runner that starts nothing: the exact argv it builds, what it asks WSL first,
 * and what it refuses before any spawn.
 */

const STATUS = JSON.stringify({ ...golden('head', 'status'), productVersion: '0.1.0' });

function wslAnswers(names: readonly string[], running: readonly string[], defaultName: string | undefined): Record<string, Scripted> {
  return {
    [LIST_QUIET]: exitedUtf16(0, names.map((n) => `${n}\r\n`).join('')),
    [LIST_VERBOSE]: exitedUtf16(0, verboseTable(names.map((name) => ({ name, running: running.includes(name) })), defaultName)),
    [LIST_RUNNING]: exitedUtf16(0, running.map((n) => `${n}\r\n`).join('')),
  };
}

function client(script: Record<string, Scripted>, distro = ''): { c: WslCareClient; rec: ReturnType<typeof recordingRunner> } {
  const rec = recordingRunner(script);
  return { c: new WslCareClient({ runner: rec.runner, platform: 'win32', env: TEST_ENV, distroSetting: () => distro }), rec };
}

critical('each verb sends exactly its closed tail after --exec /opt/wsl-care/bin/wsl-care, with its own ceiling', async () => {
  for (const verb of VERB_NAMES) {
    const answer = verb === 'version' ? exited(0, '0.1.0\n') : exited(0, verb === 'status' ? STATUS : JSON.stringify(golden('head', verb)));
    const { c, rec } = client({ ...wslAnswers(['Ubuntu'], ['Ubuntu'], 'Ubuntu'), [daemonArgv('Ubuntu', VERBS[verb])]: answer, [daemonArgv('Ubuntu', VERBS.version)]: exited(0, '0.1.0\n') }, 'Ubuntu');
    const outcome = await c.run(verb, DEFAULT_TARGET);
    assert.equal(outcome.kind, 'answered', `${verb}: ${JSON.stringify(outcome)}`);
    const daemonCalls = rec.requests.filter((r) => r.args[0] === '-d');
    assert.equal(daemonCalls[0]?.args.join(' '), daemonArgv('Ubuntu', VERBS[verb]), verb);
    assert.equal(daemonCalls[0]?.timeoutMs, ceilingMs(DEFAULT_NUMBERS, { call: verb }), verb);
  }
});

critical('an out-of-pattern distribution is refused before ANY spawn', async () => {
  for (const bad of ['-u', '--user root', 'Ubuntu; rm -rf /', '$(id)', 'a b']) {
    const { c, rec } = client({}, bad);
    const outcome = await c.run('status', DEFAULT_TARGET);
    assert.equal(outcome.kind, 'distroRefused', bad);
    assert.equal(rec.requests.length, 0, `${bad}: nothing may be started`);
  }
});

critical('a STOPPED distribution gets no -d call at all — polling never starts the VM', async () => {
  const { c, rec } = client(wslAnswers(['Ubuntu', 'docker-desktop'], ['docker-desktop'], 'Ubuntu'));
  const outcome = await c.run('status', DEFAULT_TARGET);
  assert.deepEqual(outcome, { kind: 'stopped', verb: 'status', distro: 'Ubuntu' });
  assert.ok(rec.argvs().every((a) => !a.startsWith('-d ')), rec.argvs().join(' | '));
});

additional('when the running check itself fails, the distribution is treated as stopped — still no -d call', async () => {
  const { c, rec } = client({ ...wslAnswers(['Ubuntu'], [], 'Ubuntu'), [LIST_RUNNING]: exitedUtf16(-1, 'There are no running distributions.\r\n') });
  assert.equal((await c.run('status', DEFAULT_TARGET)).kind, 'stopped');
  assert.ok(rec.argvs().every((a) => !a.startsWith('-d ')));
});

critical('one call per verb in flight: a second run of the same verb shares the first; another verb runs alongside', async () => {
  let release: (r: ProcessResult) => void = () => undefined;
  const gate = new Promise<ProcessResult>((resolve) => { release = resolve; });
  const { c, rec } = client({ ...wslAnswers(['Ubuntu'], ['Ubuntu'], 'Ubuntu'), [daemonArgv('Ubuntu', VERBS.status)]: () => gate, [daemonArgv('Ubuntu', VERBS.version)]: exited(0, '0.1.0\n') });
  const first = c.run('status', DEFAULT_TARGET);
  const second = c.run('status', DEFAULT_TARGET);
  const version = await c.run('version', DEFAULT_TARGET);
  assert.equal(version.kind, 'answered');
  release(exited(0, STATUS));
  const [a, b] = await Promise.all([first, second]);
  assert.equal(a, b, 'the same outcome object: one call, two callers');
  assert.equal(rec.argvs().filter((x) => x === daemonArgv('Ubuntu', VERBS.status)).length, 1);
  const third = await c.run('status', DEFAULT_TARGET);
  assert.equal(third.kind, 'answered');
  assert.equal(rec.argvs().filter((x) => x === daemonArgv('Ubuntu', VERBS.status)).length, 2, 'a call after the first ended runs again');
});
