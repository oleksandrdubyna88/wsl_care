import assert from 'node:assert/strict';

import type { VerbOutcome } from '../client/outcome';
import { HealthNoticeHost, MUTE, OPEN_PANEL } from '../reminders/healthNoticeHost';
import { findingsOf } from '../reminders/healthFindings';
import type { Snapshot } from '../state/outcomeStore';
import { OutcomeStore } from '../state/outcomeStore';
import { answered, commitRead, failed, headBody, volumesRead, windowsBody, type Entry } from './support/outcomes';
import { MapStore } from './support/memento';
import { critical } from './support/suites';

/** One message when a check becomes critical (#221): not two for one change, and none for what is known. */

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
/** In the morning by the local time, for the button counts local days. */
const START = new Date(2027, 0, 2, 8).getTime();
const STOPPED = failed('status', { kind: 'stopped', distro: 'Ubuntu' });
const NO_ANSWER = failed('status', { kind: 'timedOut', timeoutMs: 1 });
type Level = 'ok' | 'warn' | 'critical' | 'unknown';

/** This WSL's answer: every check is ok but the named ones, and the volumes were read `volumesAge` seconds ago. */
function wsl(levels: Readonly<Record<string, Level>> = {}, volumesAge = 4 * 3600, volumes: 'ok' | 'critical' = 'ok'): VerbOutcome {
  const body = headBody('status');
  const verdicts = body.verdicts as Entry[];
  Object.keys(levels).forEach((id) => assert.ok(verdicts.some((v) => v.id === id), id));
  verdicts.forEach((v) => { v.level = levels[String(v.id)] ?? 'ok'; });

  return volumesRead(body, volumesAge, volumes);
}

const MEMORY = 'memory.available';

/** One PC: its clock, what its windows share, and the setting. */
class Pc {
  now = START;
  setting: unknown = 'critical';
  readonly durable = new MapStore();
}

/** One window, with its own store of answers and the messages that it showed. */
class Window {
  focused = true;
  answer: string | undefined;
  opened = 0;
  readonly shown: string[] = [];
  readonly logged: string[] = [];
  private readonly store: OutcomeStore;
  private readonly host: HealthNoticeHost;

  constructor(private readonly pc: Pc, show?: () => Promise<string | undefined>) {
    this.store = new OutcomeStore(() => pc.now - START);
    this.host = new HealthNoticeHost({
      snapshot: () => this.store.snapshot(), focused: () => this.focused, setting: () => pc.setting, durable: pc.durable, wallNow: () => pc.now, storeNow: () => pc.now - START,
      show: (text) => { this.shown.push(text); return show?.() ?? Promise.resolve(this.answer); }, openPanel: () => { this.opened += 1; }, log: (line) => { this.logged.push(line); },
    });
  }

  /** One poll, `after` ms after the last one: what each side answered. */
  async poll(after: number, status: VerbOutcome, windows?: VerbOutcome): Promise<number> {
    this.pc.now += after;
    this.store.set('status', status);
    if (windows !== undefined) {
      this.store.setWindowsStatus(windows);
    }
    await this.host.polled();
    await new Promise((resolve) => { setImmediate(resolve); });
    await this.host.polled();

    return this.shown.length;
  }
}

critical('a check that becomes critical is told one time, with the words of the daemon, in one of several windows and not again after a reload', async () => {
  const pc = new Pc();
  const [first, second, unfocused] = [new Window(pc), new Window(pc), new Window(pc)];
  unfocused.focused = false;
  assert.equal(await first.poll(0, wsl()), 0);
  const low = wsl({ [MEMORY]: 'critical' });
  assert.equal(await unfocused.poll(0, low), 0, 'only the window with the focus tells');
  await first.poll(2 * MINUTE, low);
  assert.deepEqual(first.shown, [`AI OS Care: ${MEMORY} is critical: 66.8 %. MemAvailable is above both thresholds`]);
  for (const window of [first, second, new Window(pc), first]) {
    await window.poll(3 * HOUR, low);
  }
  unfocused.focused = true;
  await unfocused.poll(0, low);
  assert.deepEqual([first, second, unfocused].map(({ shown }) => shown.length), [1, 0, 0]);
});

critical('what was critical before the first poll is told too, and nothing that was not read counts as calm', async () => {
  const pc = new Pc();
  const window = new Window(pc);
  assert.equal(await window.poll(0, wsl({ [MEMORY]: 'critical' })), 1);
  for (const gone of [wsl({ [MEMORY]: 'unknown' }), NO_ANSWER, STOPPED]) {
    await window.poll(2 * HOUR, gone);
  }
  assert.equal(await window.poll(2 * HOUR, wsl({ [MEMORY]: 'critical' })), 1);
});

critical('a value that moves around the limit for a day is one message; after an hour of calm the next change is told', async () => {
  const pc = new Pc();
  const window = new Window(pc);
  for (let i = 0; i < 48; i += 1) {
    await window.poll(30 * MINUTE, wsl({ [MEMORY]: i % 2 === 0 ? 'critical' : 'ok' }));
  }
  assert.equal(window.shown.length, 1);
  await window.poll(10 * MINUTE, wsl());
  assert.equal(await window.poll(HOUR - 11 * MINUTE, wsl({ [MEMORY]: 'critical' })), 1);
  await window.poll(MINUTE, wsl());
  assert.equal(await window.poll(HOUR, wsl({ [MEMORY]: 'critical' })), 2);
});

critical('the setting: off tells nothing, the default leaves warnings out, and a changed setting brings up nothing that is known', async () => {
  const pc = new Pc();
  const window = new Window(pc);
  const bad = wsl({ [MEMORY]: 'critical', 'memory.swap': 'warn' });
  pc.setting = 'off';
  assert.equal(await window.poll(0, bad), 0);
  pc.setting = 'criticalAndWarning';
  assert.equal(await window.poll(2 * MINUTE, bad), 0);
  await window.poll(2 * MINUTE, wsl({ [MEMORY]: 'critical', 'memory.swap': 'warn', 'disk.root': 'warn' }));
  assert.match(window.shown.join('\n'), /^AI OS Care: disk\.root has a warning: [^\n]*$/);
  for (const byHand of [undefined, 'loud']) {
    const other = new Pc();
    other.setting = byHand;
    const fresh = new Window(other);
    await fresh.poll(0, bad);
    assert.deepEqual(fresh.shown.map((text) => text.split(' ')[3]), [MEMORY], 'the default is critical only');
  }
});

critical('with warnings on, a jump to critical is one message, a warning that gets worse is a second one, and a way back is none', async () => {
  const pc = new Pc();
  pc.setting = 'criticalAndWarning';
  const window = new Window(pc);
  const levels: readonly Level[] = ['critical', 'warn', 'ok'];
  for (const level of levels) {
    await window.poll(2 * MINUTE, wsl({ [MEMORY]: level }));
  }
  assert.equal(window.shown.length, 1);
  await window.poll(2 * HOUR, wsl({ [MEMORY]: 'warn' }));
  await window.poll(2 * MINUTE, wsl({ [MEMORY]: 'critical' }));
  assert.deepEqual(window.shown.slice(1).map((text) => /is critical|has a warning/.exec(text)?.[0]), ['has a warning', 'is critical']);
});

critical('a full Windows disk is told while WSL is stopped, and an old reading of the full check changes nothing', async () => {
  const pc = new Pc();
  const window = new Window(pc);
  const windows = (level: 'ok' | 'critical'): VerbOutcome => volumesRead(windowsBody(), 0, level);
  await window.poll(0, STOPPED, windows('ok'));
  await window.poll(2 * HOUR, STOPPED, windows('critical'));
  assert.deepEqual(window.shown, ['AI OS Care: disk.volumeFree is critical: D: 9.0 GiB free (5.0 %) — critical']);
  // The full check read the disk 1 hour ago, before it was full. The Windows program does not answer one time.
  await window.poll(2 * HOUR, wsl({}, 0), windows('critical'));
  await window.poll(2 * MINUTE, wsl({}, 3600), NO_ANSWER);
  assert.equal(await window.poll(2 * MINUTE, wsl({}, 3720), windows('critical')), 1, 'the calm of an old reading is no calm');

  await window.poll(2 * MINUTE, wsl({}, 3840), windows('ok'));
  await window.poll(3 * HOUR, wsl({}, 3600, 'critical'), windows('ok'));
  assert.equal(await window.poll(2 * MINUTE, wsl({}, 3720, 'critical'), NO_ANSWER), 1, 'nor does an old critical reading come back');

  const before = new Window(pc);
  assert.equal(await before.poll(2 * HOUR, STOPPED, windows('critical')), 1);
  const reloaded = new Window(pc);
  await reloaded.poll(2 * HOUR, wsl({}, 3 * 3600), NO_ANSWER);
  assert.equal(await reloaded.poll(2 * MINUTE, STOPPED, windows('critical')), 0, 'a new window knows when it became critical');
});

critical('a commit charge that becomes critical between two full checks is told at the next poll, also while WSL is stopped, and a read that fails tells nothing', async () => {
  const windows = (level: 'ok' | 'critical' | 'unknown'): VerbOutcome => { const body = windowsBody(); volumesRead(body, 0, 'ok'); return commitRead(body, 0, level); };
  const full = (age: number, level: 'ok' | 'critical'): VerbOutcome => { const body = headBody('status'); (body.verdicts as Entry[]).forEach((v) => { v.level = 'ok'; }); return commitRead(body, age, level); };
  const said = 'AI OS Care: host.commit is critical: 76.0 of 80.0 GiB = 95.0 %. Windows\' commit charge against its commit limit: when the charge reaches the limit, allocations fail';
  const window = new Window(new Pc());
  assert.equal(await window.poll(0, full(3600, 'ok'), windows('ok')), 0);
  await window.poll(2 * MINUTE, full(3720, 'ok'), windows('critical'));
  assert.deepEqual(window.shown, [said]);
  for (const [hours, silent] of [NO_ANSWER, windows('unknown'), NO_ANSWER, windows('critical')].entries()) {
    assert.equal(await window.poll(HOUR, full(3720 + (hours + 1) * 3600, 'ok'), silent), 1, 'it was critical all the time');
  }

  const stopped = new Window(new Pc());
  await stopped.poll(0, STOPPED, windows('ok'));
  await stopped.poll(2 * MINUTE, STOPPED, windows('critical'));
  assert.deepEqual(stopped.shown, [said]);

  const calm = new Window(new Pc());
  await calm.poll(0, full(4 * 3600, 'critical'), windows('ok'));
  assert.equal(await calm.poll(2 * MINUTE, full(4 * 3600 + 120, 'critical'), NO_ANSWER), 0, 'a critical reading of 4 hours ago is no news');
});

critical('the button mutes one check until the next day, and the other one opens the panel', async () => {
  const pc = new Pc();
  const window = new Window(pc);
  window.answer = MUTE;
  await window.poll(0, wsl({ [MEMORY]: 'critical' }));
  window.answer = OPEN_PANEL;
  const again = async (after: number): Promise<number> => {
    await window.poll(MINUTE, wsl());
    return window.poll(after, wsl({ [MEMORY]: 'critical', 'host.commit': 'critical' }));
  };
  assert.equal(await again(2 * HOUR), 2);
  assert.match(window.shown[1] ?? '', /host\.commit/, 'the other check is not muted');
  assert.equal(window.opened, 1);
  const reloaded = new Window(pc);
  await reloaded.poll(MINUTE, wsl());
  assert.equal(await reloaded.poll(2 * HOUR, wsl({ [MEMORY]: 'critical' })), 0, 'a reload keeps it muted');
  assert.equal(await again(24 * HOUR), 4, 'both are told on the next day');
});

critical('a message that waits for the person holds nothing back, and a store that refuses is logged', async () => {
  const pc = new Pc();
  const window = new Window(pc, () => new Promise<never>(() => undefined));
  await window.poll(0, wsl({ [MEMORY]: 'critical', 'host.commit': 'critical' }));
  assert.equal(await window.poll(2 * MINUTE, wsl({ [MEMORY]: 'critical', 'host.commit': 'critical', 'gpu.adapters': 'critical' })), 3);

  const broken = new Pc();
  broken.durable.update = () => Promise.reject(new Error('no space'));
  const other = new Window(broken);
  assert.ok(await other.poll(0, wsl({ [MEMORY]: 'critical' })) > 0);
  assert.match(other.logged[0] ?? '', /no space/);
});

critical('a clock that was hours ahead and is corrected does not silence a check', async () => {
  const pc = new Pc();
  const window = new Window(pc);
  await window.poll(0, wsl({ [MEMORY]: 'critical' }));
  await window.poll(MINUTE, wsl());
  await window.poll(-5 * HOUR, wsl());
  assert.equal(await window.poll(HOUR, wsl({ [MEMORY]: 'critical' })), 2);
});

critical('a figure is as old as the answer says, and the message says so when it is old', () => {
  const now = { wall: START, store: 90_000 };
  const body = headBody('status');
  const gpu = (body.verdicts as Entry[]).find((v) => v.id === 'gpu.adapters') ?? assert.fail();
  gpu.basis = { source: 'fullRun', ageSeconds: 7200 };
  const snapshot: Snapshot = { status: answered('status', body), statusAtMs: 60_000, preview: undefined, doctor: undefined, checking: false };
  const found = findingsOf(snapshot, now).find(({ id }) => id === 'gpu.adapters');
  assert.equal(found?.measuredAt, START - 30_000 - 7_200_000);
  assert.match(found?.text ?? '', /^AI OS Care: gpu\.adapters is critical: AMD .*\. Measured 2\.0 h ago$/);
});
