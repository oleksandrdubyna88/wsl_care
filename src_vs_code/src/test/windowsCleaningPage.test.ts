import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

import type { TempPreviewResult } from '../client/tempPreview';
import { tempPreviewOf } from '../client/tempPreview';
import type { DryState } from '../client/windowsTasks';
import type { ProcessResult } from '../process/runner';
import { SchedulerHost } from '../scheduler/schedulerHost';
import { CleaningController } from '../windowsCleaningPage/cleaningController';
import type { CleaningView } from '../windowsCleaningPage/cleaningView';
import { buildCleaningView, type CleaningFacts } from '../windowsCleaningPage/cleaningViewModel';
import { hasEnded, RunFollow } from '../windowsCleaningPage/runFollow';
import { mayHaveRecord, readCleanupRecord, type CleanupRecord, type CleanupRecordRead } from '../windowsTasks/cleanupRecord';
import { CleanupReads } from '../windowsTasks/cleanupReads';
import { cleanupDoes, type CleanupSettings } from '../windowsTasks/cleanupState';
import { TasksHost } from '../windowsTasks/tasksHost';
import { schedulerReadOf, type LastRun } from '../scheduler/schedulerAnswer';
import { bodyOf, type Body } from './support/body';
import { Element, runPageScript, type Page } from './support/pageHarness';
import { EXTENSION_ROOT, goldenFile } from './support/paths';
import { exited as printed } from './support/recordingRunner';
import { TEST_ENV } from './support/fakeWorld';
import { schedulerStdout, type TaskFixture } from './support/schedulerAnswers';
import { additional, critical } from './support/suites';
import { quietTasks, type QuietTasks } from './support/tasksDeps';
import { exited, registeredSummary, renderAnswer, renderAnswerOf, stageFixture, STAGED_DIGEST, windowsClient } from './support/windowsTasks';

/** The page "Cleaning on Windows": what it says in each state, what it reads, and that it starts only what a button offers. */

const NOW = Date.parse('2026-10-16T14:02:00Z');
const PROGRAM = "C:\\Users\\user\\it's here\\wsl-care.exe";
const SETTINGS: CleanupSettings = { names: ['coai-*', 'stage-*'], olderThanDays: 7, firstDays: 7, on: true, perRun: 5000, listed: 20, broken: false };
const DRY = { first: { dryRun: true, setting: true, week: 'notStarted', reason: '' }, running: { dryRun: true, setting: false, week: 'running', until: '2026-10-20T08:00:00Z', reason: '' }, only: { dryRun: true, setting: true, week: 'passed', reason: '' }, acts: { dryRun: false, setting: false, week: 'passed', reason: '' } } satisfies Record<string, DryState>;

function copyWith(dry: DryState): CleaningFacts['copy'] {
  return { kind: 'staged', digest: STAGED_DIGEST, renders: { cleanup: { kind: 'registrable', answer: { ...renderAnswerOf('cleanup from the staged copy', 'cleanup'), dry } } } };
}

const RAN = (result = 0): Extract<LastRun, { kind: 'ran' }> => ({ kind: 'ran', utc: '2026-10-16T08:00:00Z', result });

function facts(over: Partial<CleaningFacts> = {}): CleaningFacts {
  return { row: { kind: 'installed', lastRun: RAN() }, lastRun: RAN(), record: undefined, copy: copyWith(DRY.acts), settings: SETTINGS, look: { kind: 'none' }, held: false, program: PROGRAM, now: NOW, ...over };
}

const textOf = (view: CleaningView): string => [view.what, view.rule.text, ...view.lines.map(({ text }) => text), view.command?.why ?? '', view.command?.text ?? '', view.folder, view.stays, JSON.stringify(view.lists)].join('\n');
const shown = (over: Partial<CleaningFacts> = {}): string => textOf(buildCleaningView(facts(over)));
const buttons = (over: Partial<CleaningFacts> = {}): string[] => buildCleaningView(facts(over)).buttons.map(({ label, enabled }) => `${enabled ? '' : 'off '}${label}`);

function done(result: TempPreviewResult): CleaningFacts['look'] {
  return { kind: 'done', atUtcMs: NOW, result };
}

function look(name: string, over: Body = {}): CleaningFacts['look'] {
  return done(tempPreviewOf(exited(0, { ...stageFixture(name), ...over })));
}

// ---- the view ----

critical('while nothing may be deleted the page says so, until when, and with the command that ends the setting, which it never runs', () => {
  const first = shown({ copy: copyWith(DRY.first) });
  assert.match(first, /A run only counts now, it deletes nothing\. The 7 days of counting begin with the first run/);
  assert.match(first, /Nothing is deleted before the days of counting are over/);
  assert.ok(first.includes("& 'C:\\Users\\user\\it''s here\\wsl-care.exe' config set dryRun false"), 'the command is whole, with its quote doubled');
  const week = shown({ copy: copyWith(DRY.running) });
  assert.match(week, /A run only counts until .*20.*, it deletes nothing/);
  assert.doesNotMatch(week, /dryRun/, 'the setting is off, so there is nothing to switch');
  assert.match(shown({ copy: copyWith(DRY.only) }), /The first days of counting are over\. Nothing is deleted only because the setting dryRun/);
  assert.match(shown(), /A run deletes now\./);
  assert.doesNotMatch(shown(), /config set/);
  assert.match(shown({ settings: { ...SETTINGS, on: false } }), /A run does nothing now.*auto\.A23[^]*config set auto\.A23 true/);
});

critical('what was not read is said as not known, and never as "it deletes nothing" or "nothing was found"', () => {
  assert.deepEqual([cleanupDoes({ ...SETTINGS, broken: true }, DRY.acts).kind, cleanupDoes('exit 70', DRY.acts).kind, cleanupDoes(SETTINGS, undefined).kind], ['broken', 'notKnown', 'notKnown']);
  const unknown = shown({ copy: { kind: 'unreadable', digest: STAGED_DIGEST, reason: 'blocked' } });
  assert.match(unknown, /It is not known if a run deletes now/);
  const settings = shown({ settings: 'exit 70' });
  assert.match(settings, /The list of names and the age are not known/);
  assert.match(settings, /It is not known if a run deletes now/);
  for (const result of [{ kind: 'elevated' }, { kind: 'timedOut', timeoutMs: 180_000 }, { kind: 'failed', reason: 'x' }] as const) {
    assert.doesNotMatch(shown({ look: done(result) }), /nothing old enough|0 entries/);
  }
  assert.match(shown({ look: done({ kind: 'timedOut', timeoutMs: 180_000 }) }), /did not end in 180 seconds and was stopped\. No result is shown.*windowsTempPreviewSeconds/);
  assert.match(shown({ look: done({ kind: 'elevated' }) }), /VS Code runs as an administrator.*switch it on/);
  assert.match(shown({ look: look('preview-cleanup-refused.json') }), /the program refuses to clean here\. Nothing can go\. the temp directory is the profile root/);
});

critical('the list stands on the page: what can go, what is old but not on the list, what else stays; the folder of Claude is named as staying', () => {
  const view = buildCleaningView(facts({ look: look('preview-cleanup.json') }));
  assert.deepEqual(view.lists.map(({ title }) => title), ['Can go: 2 entries, 1.3 kB (logical size)', 'Old enough, but not on the list (they stay)']);
  assert.deepEqual(view.lists[0]?.groups.map(({ title, paths }) => [title, paths.length]), [['coai-*: 1 entry, 1.0 kB', 1], ['wsl-care-test-*: 1 entry, 300 B', 1]]);
  assert.match(view.stays, /2 entries younger than 7 days; 1 entry: the folder Claude Code keeps under the temp directory - never cleaned/);
  assert.match(view.folder, /AppData\\Local\\Temp$/);
  const limited = buildCleaningView(facts({ look: look('preview-cleanup-limited.json') }));
  assert.match(limited.lists[1]?.title ?? '', /ran out of time here, so there can be more/);
  assert.deepEqual([limited.lists[1]?.groups[0]?.more, limited.lists[1]?.more], ['and 4 more', 'and 12 more groups of names']);
  const none = look('preview-cleanup.json', { counts: { ...(stageFixture('preview-cleanup.json').counts as Body), eligible: 0 } });
  assert.match(shown({ look: none }), /nothing old enough was found\. 8 entries stay/);
});

critical('each state of the task offers only what fits it', () => {
  const row = (kind: string, more: object = {}): Partial<CleaningFacts> => ({ row: { kind, ...more } as CleaningFacts['row'] });
  assert.deepEqual(buttons(row('notInstalled')), ['Look first', 'Install the daily task…']);
  assert.deepEqual(buttons(), ['Look first', 'Run the task now…', 'Remove the task…']);
  assert.deepEqual(buttons(row('updateNeeded', { why: 'differs', detail: '' })), ['Look first', 'Install again…', 'Remove the task…'], 'another version is never started');
  assert.deepEqual(buttons(row('disabled')), ['Look first', 'Install again…', 'Remove the task…']);
  assert.deepEqual(buttons(row('running', { byCode: false })), ['Look first', 'off Run the task now…', 'off Remove the task…']);
  assert.deepEqual(buttons(row('unknown', { reason: 'x' })), ['Look first']);
  assert.deepEqual(buttons({ held: true }), ['Look first', 'off Run the task now…', 'off Remove the task…']);
  assert.deepEqual(buttons({ look: { kind: 'looking' } })[0], 'off Look first');
  assert.deepEqual(buttons({ settings: { ...SETTINGS, broken: true } }), ['Look first', 'Remove the task…']);
  assert.match(shown(row('notInstalled')), /The daily task is not installed\. Nothing is deleted\./);
});

// ---- the last run ----

function record(action: Partial<CleanupRecord['action']>, over: Partial<CleanupRecord> = {}): CleanupRecordRead {
  return { kind: 'found', record: { line: {} as CleanupRecord['line'], action: { id: 'A23', status: 'ran', count: 1200, freedBytes: 3_400_000_000, ...action } as CleanupRecord['action'], listed: 0, reason: '', ...over } };
}

critical('the last run says the exact number that stayed, and "at least" only for an older program whose list is full', () => {
  const line = (read: CleanupRecordRead | undefined, result = 0): string => shown({ lastRun: RAN(result), record: read });
  assert.match(line(record({ keptInUse: 23 }, { listed: 20 })), /Last run: .*1,200 entries deleted, 3\.\d GB \(logical size\)\. 23 entries stayed because a program uses them\./);
  assert.doesNotMatch(line(record({ keptInUse: 23 }, { listed: 20 })), /At least/);
  assert.match(line(record({}, { listed: 20 })), /At least 20 could not be deleted completely/);
  assert.match(line(record({}, { listed: 3 })), /deleted, .*\. 3 could not be deleted completely/);
  assert.match(line(record({ keptInUse: 1 }, { listed: 3 })), /1 entry stayed because a program uses it\. Others could not be deleted completely for another reason/);
  assert.doesNotMatch(line(record({ keptInUse: 0 })), /stayed/);
  assert.match(line(record({ status: 'dryRun' })), /It only counted: nothing was deleted/);
  assert.match(line(record({ status: 'interrupted', count: 4 })), /4 entries deleted.*It was interrupted/);
  assert.match(line(undefined, 75), /did nothing, because another run was busy\. The next run tries again/);
  assert.match(line(undefined, 81), /Switch UAC on/);
  assert.match(line({ kind: 'none' }), /There is no record of what it did/);
  assert.doesNotMatch(line(record({ keptInUse: 23 })), /freed/i);
});

critical('a record belongs to the last run only when the timer started it with that run, and one without a record is not looked for', async () => {
  const body = bodyOf(structuredClone(stageFixture('runs-windows-a23.json')), 'runs');
  const asked: string[] = [];
  const client = windowsClient((request) => { asked.push(request.args.join(' ')); return Promise.resolve(exited(0, request.args[1] === 'show' ? stageFixture('runs-show-a23-done.json') : body)); });
  const read = (utc: string): Promise<CleanupRecordRead> => readCleanupRecord(client, { ...RAN(), utc }, Date.parse('2026-10-02T00:00:00Z'));
  const found = await read('2026-10-01T20:59:59Z');
  assert.deepEqual(found.kind === 'found' ? [found.record.line.runId, found.record.action.count, found.record.listed] : found, ['20261001T210000Z-4242', 12, 5]);
  assert.ok(asked[0]?.includes('2026-10-01T20:59:58Z'), asked[0]);
  assert.equal((await read('2026-10-01T20:00:00Z')).kind, 'none', 'the archive run of that time is not the cleanup');
  assert.equal((await read('2026-10-01T10:30:00Z')).kind, 'none', 'an older run is not shown for a newer one');
  (body.runs as Body[]).forEach((line) => { line.trigger = 'manual'; });
  assert.equal((await read('2026-10-01T20:59:59Z')).kind, 'none');
  assert.deepEqual([0, 75, 78, 81, 0x8007_0002, 0x41306].map((result) => mayHaveRecord(RAN(result))), [true, false, false, false, false, true]);
});

// ---- the follow ----

critical('the page asks until the run that was started is over, more and more seldom, and never longer than the ceiling', async () => {
  const at = (task: Partial<TaskFixture>): ReturnType<typeof schedulerReadOf> => schedulerReadOf(printed(0, schedulerStdout({ tasks: [{ name: 'cleanup', summary: registeredSummary('cleanup'), ...task }] })));
  const press = Date.parse('2026-10-16T08:00:00.700Z');
  assert.equal(hasEnded(at({}), press), true, 'Task Scheduler cuts the second');
  assert.equal(hasEnded(at({ lastRunUtc: '2026-10-16T07:59:59Z' }), press), false, 'the run before it');
  assert.equal(hasEnded(at({ state: '4', lastResult: '267009' }), press), false);
  assert.equal(hasEnded({ kind: 'unknown', cause: 'failed', reason: '' }, press), false);
  let now = 0;
  const waits: number[] = [];
  const follow = new RunFollow({ read: () => Promise.resolve(at({ state: '4' })), nowUtcMs: () => now, pollMs: () => 4_000, ceilingMs: () => 200_000, sleep: (ms) => { waits.push(ms); now += ms; return Promise.resolve(); } });
  await follow.start(press);
  assert.deepEqual([waits, now, follow.running], [[4_000, 8_000, 16_000, 32_000, 60_000, 60_000, 20_000], 200_000, false]);
});

// ---- the host ----

/** One PC of the tests: what Task Scheduler and the Windows program answer, and everything that was asked of them. */
class Pc {
  task: Partial<TaskFixture> | undefined = { lastRunUtc: '2026-10-01T20:59:59Z' };
  now = Date.parse('2026-10-02T00:00:00Z');
  render = renderAnswer('cleanup from the staged copy');
  readonly asked: string[] = [];
  readonly views: CleaningView[] = [];
  readonly opened: string[] = [];
  onSleep: () => void = () => undefined;
  readonly quiet: QuietTasks = quietTasks(() => this.now);
  readonly page: CleaningController;

  constructor() {
    const client = windowsClient((request) => { this.asked.push(request.args.join(' ')); return Promise.resolve(this.answer(request.args)); });
    const scheduler = new SchedulerHost({ env: TEST_ENV, queryTimeoutMs: () => 1, script: '', query: () => { this.asked.push('Task Scheduler'); return Promise.resolve(printed(0, schedulerStdout({ tasks: this.task === undefined ? [] : [{ name: 'cleanup', summary: registeredSummary('cleanup'), ...this.task }] }))); } });
    const reads = new CleanupReads(client, () => this.now);
    const tasks = new TasksHost({ scheduler, client, pin: '0.14.0', formatInstant: (iso) => iso, ...this.quiet.deps, cleanup: reads });
    this.page = new CleaningController({
      tasks, scheduler, reads, client, openSettings: () => { this.opened.push('settings'); }, openRuns: () => { this.opened.push('runs'); }, post: (view) => { this.views.push(view); },
      nowUtcMs: () => this.now, sleep: (ms) => { this.now += ms; this.onSleep(); return new Promise((resolve) => { setImmediate(resolve); }); }, pollMs: () => 4_000, ceilingMs: () => 60_000,
    });
  }

  private answer(args: readonly string[]): ProcessResult {
    if (args[1] === 'render') {
      return exited(0, args[2] === 'cleanup' ? this.render : renderAnswer(`${args[2] ?? ''} from the staged copy`));
    }
    const answers: Readonly<Record<string, Body>> = {
      'config get': goldenFile('config-get.json'), 'tasks preview': stageFixture('preview-cleanup.json'),
      'runs show': stageFixture('runs-show-a23-done.json'), 'tasks stage': stageFixture('stage-staged.json'),
    };

    return exited(0, answers[args.slice(0, 2).join(' ')] ?? stageFixture('runs-windows-a23.json'));
  }

  async send(type: string): Promise<void> {
    await this.page.receive({ type });
    for (let i = 0; i < 20; i += 1) {
      await new Promise((resolve) => { setImmediate(resolve); });
    }
  }

  get text(): string {
    return textOf(this.views.at(-1) ?? assert.fail('no view was posted'));
  }

  /** What was asked since the last call. */
  news(): string[] {
    return this.asked.splice(0);
  }
}

critical('opening the page only reads, also with WSL stopped: the task, the settings and the record of the last run; it does not look by itself', async () => {
  const pc = new Pc();
  await pc.send('ready');
  const asked = pc.news();
  assert.ok(asked.every((one) => /^(Task Scheduler|tasks render \w+ --json|config get --json|runs .*)$/.test(one)), asked.join('\n'));
  assert.match(pc.text, /The daily task is installed/);
  assert.match(pc.text, /12 entries deleted/);
  assert.equal(pc.quiet.recorder.requests.length, 0);
  await pc.send('look');
  assert.deepEqual(pc.news(), ['tasks preview cleanup --json']);
  assert.match(pc.text, /2 entries can go/);
  await pc.send('settings');
  await pc.send('runs');
  assert.deepEqual([pc.opened, pc.news()], [['settings', 'runs'], []]);
});

critical('a message that no free button offers starts nothing', async () => {
  const pc = new Pc();
  pc.task = undefined;
  await pc.send('ready');
  pc.news();
  await pc.send('run');
  await pc.send('remove');
  for (const raw of [{ type: 'delete' }, { type: 'run', path: 'C:\\' }, 'run', null, { type: 'toString' }]) {
    await pc.page.receive(raw);
  }
  assert.deepEqual([pc.news(), pc.quiet.recorder.prompts.length, pc.quiet.recorder.requests.length], [[], 0, 0]);
});

critical('after the start the page follows the run to its end and then shows what it did; a closed page asks nothing more', async () => {
  const pc = new Pc();
  pc.quiet.recorder.answer = true;
  await pc.send('ready');
  pc.task = { lastRunUtc: '2026-10-02T00:00:00Z', state: '4', lastResult: '267009' };
  let polls = 0;
  pc.onSleep = () => { polls += 1; if (polls === 3) { pc.task = { lastRunUtc: '2026-10-02T00:00:00Z' }; } };
  // The registered task must be ready when it is started.
  const running = pc.task;
  pc.task = { lastRunUtc: '2026-10-01T20:59:59Z' };
  const { run } = pc.quiet.deps.ui;
  Object.assign(pc.quiet.deps.ui, { run: (...args: Parameters<typeof run>) => { pc.task = running; return run(...args); } });
  await pc.send('run');
  assert.equal(pc.quiet.recorder.requests.length, 1, 'one PowerShell');
  assert.equal(polls, 3, pc.text);
  assert.ok(pc.views.some((view) => textOf(view).includes('It works now, since')));
  assert.match(pc.text, /The daily task is installed/);
  pc.page.closed();
  pc.news();
  const before = pc.views.length;
  await pc.page.refresh();
  assert.equal(pc.views.length, before, 'a closed page gets no view');
});

// ---- the page script ----

const SCRIPT = readFileSync(join(EXTENSION_ROOT, 'media', 'windowsCleaning.js'), 'utf8');

function pageOf(view: CleaningView): { readonly page: Page; readonly root: Element; readonly post: (next: CleaningView) => void } {
  const root = new Element('MAIN');
  const page = runPageScript(SCRIPT, { 'windows-cleaning': root });
  const post = (next: CleaningView): void => { page.message({ type: 'windowsCleaning', view: next }); };
  post(view);

  return { page, root, post };
}

critical('the page draws every line, sends only the name of the button, and keeps an open group and the focus when new figures arrive', () => {
  const view = buildCleaningView(facts({ look: look('preview-cleanup.json'), copy: copyWith(DRY.first) }));
  const { page, root, post } = pageOf(view);
  for (const { text } of view.lines) {
    assert.ok(root.textContent.includes(text), text);
  }
  const press = (name: string): Element => root.all(`[data-press="${name}"]`)[0] ?? assert.fail(name);
  ['refresh', 'settings', 'runs', 'look', 'run', 'remove'].forEach((name) => { page.click(press(name)); });
  assert.deepEqual(page.posted, ['ready', 'refresh', 'settings', 'runs', 'look', 'run', 'remove'].map((type) => ({ type })));
  const groups = (): Element[] => root.all('button[data-group]');
  const paths = (): boolean[] => root.all('ul[data-paths]').map(({ hidden }) => hidden);
  assert.deepEqual([groups().length, paths()], [5, [true, true, true, true, true]]);
  const first = groups()[0] ?? assert.fail();
  page.focus(first);
  page.click(first);
  root.children.splice = (): never => assert.fail('the live part left the page: a screen reader would say nothing of the new lines');
  assert.equal(first.attributes['aria-expanded'], 'true');
  post({ ...view, held: true } as CleaningView);
  assert.deepEqual(paths(), [false, true, true, true, true]);
  assert.equal(page.activeElement?.dataset.press, groups()[0]?.dataset.press);
  post(buildCleaningView(facts({ row: { kind: 'running', byCode: false } })));
  page.click(press('run'));
  assert.equal(page.posted.length, 7, 'a greyed button sends nothing');
});

additional('the words of the page promise no free space and name no timer of WSL as the switch', () => {
  const everything = [shown({ copy: copyWith(DRY.first), look: look('preview-cleanup.json') }), shown({ record: record({ keptInUse: 3 }) }), SCRIPT].join('\n');
  assert.doesNotMatch(everything, /\bfreed\b|disk space/i);
  assert.match(shown({ copy: copyWith(DRY.first) }), /switch “The timer” of the page Settings is only for WSL/);
});
