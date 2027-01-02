import assert from 'node:assert/strict';
import * as childProcess from 'node:child_process';
import * as fs from 'node:fs';
import * as os from 'node:os';
import * as path from 'node:path';

import type { TaskName } from '../client/verbs';
import { renderResultOf, type RenderResult } from '../client/windowsTasks';
import { parseSchedulerAnswer } from '../scheduler/schedulerAnswer';
import { SUMMARY_FUNCTION } from '../scheduler/taskSummary';
import { windowsTasksState, type CopyState, type WindowsTasksState } from '../windowsTasks/tasksState';
import { windowsTasksView, type WindowsTasksView } from '../windowsTasks/tasksView';
import { MUTATING } from './support/noRealWsl';
import { schedulerStdout, type TaskFixture } from './support/schedulerAnswers';
import { additional, critical } from './support/suites';
import { exited, renderAnswer, RENDER_GOLDEN, STAGED_DIGEST, STAGED_EXE } from './support/windowsTasks';

/**
 * The Windows tasks' part of the panel, all pure; the Windows leg checks the summary against Task Scheduler's own
 * parser.
 */

const PIN = '0.4.0';
const LOCAL = (iso: string): string => `<${iso}>`;

function render(task: TaskName): RenderResult {
  return renderResultOf(exited(0, renderAnswer(`${task} from the staged copy`)), task, STAGED_DIGEST, STAGED_EXE);
}

const WATCH = render('watch');
const ARCHIVE = render('archive');

/** What Task Scheduler stores and reads back for a render's summary: a trigger delay `PT60S` becomes `PT1M` (measured 2026-10-10). */
function registered(result: RenderResult): readonly string[] {
  return (result.kind === 'registrable' || result.kind === 'notRegistrable' ? result.answer.summary : []).map((line) => line.replaceAll('delay=PT60S', 'delay=PT1M'));
}

const STAGED: CopyState = { kind: 'staged', digest: STAGED_DIGEST, renders: { watch: WATCH, archive: ARCHIVE } };

function task(name: TaskName, over: Partial<TaskFixture> = {}): TaskFixture {
  return { name, summary: registered(name === 'watch' ? WATCH : ARCHIVE), ...over };
}

function stateOf(tasks: readonly TaskFixture[]): WindowsTasksState {
  return windowsTasksState(parseSchedulerAnswer(schedulerStdout({ tasks })), STAGED);
}

function viewOf(state: WindowsTasksState): WindowsTasksView {
  return windowsTasksView(state, PIN, LOCAL);
}

function lineOf(view: WindowsTasksView, id: TaskName): string {
  return view.tasks.find((t) => t.id === id)?.line ?? '';
}

critical('the level of each row: a failing last run, a disabled task and an update warn; running and a normal run are ok; not installed is none', () => {
  const level = (over: Partial<TaskFixture>): string => viewOf(stateOf([task('watch', over)])).tasks[0]?.level ?? '';
  assert.equal(level({ lastResult: '0' }), 'ok');
  assert.equal(level({ lastResult: '75' }), 'ok', 'exit 75: another run held the run lock — normal');
  assert.equal(level({ lastResult: '1' }), 'warn');
  assert.equal(level({ lastResult: '84' }), 'warn');
  assert.equal(level({ enabled: 'False' }), 'warn');
  assert.equal(level({ state: '4' }), 'ok');
  assert.equal(level({ unreadable: '0x80070005' }), 'unknown');
});

critical('up to date: every field of the summary counts — the principal, the interval, the limit and the action each make a task "not as this version would install it"', () => {
  const changes: readonly (readonly [string, (line: string) => string])[] = [
    ['principal', (l) => l.replace(/principal=\S+/, 'principal=S-1-5-21-1-1-1-1001')],
    ['interval', (l) => l.replace('interval=PT5M', 'interval=PT6M')],
    ['limit', (l) => l.replace('limit=PT20M', 'limit=PT21M')],
    ['action', (l) => l.replace('args=tasks run watch --json', 'args=tasks run watch')],
    ['path', (l) => l.replace('wsl-care.exe args', 'other.exe args')],
  ];
  for (const [name, change] of changes) {
    const line = lineOf(viewOf(stateOf([task('watch', { summary: registered(WATCH).map(change) })])), 'watch');
    assert.match(line, /not as this version would install it/, name);
  }
  assert.match(lineOf(viewOf(stateOf([task('watch', { summary: registered(WATCH).slice(0, 3) })])), 'watch'), /not as this version would install it/, 'a missing action line');
});

function goldenAnswers(): readonly { readonly name: string; readonly xml: string; readonly summary: readonly string[] }[] {
  const golden = JSON.parse(fs.readFileSync(RENDER_GOLDEN, 'utf8')) as { answers: { name: string; answer: { xml: string; summary: string[] } }[] };

  return golden.answers.map((a) => ({ name: a.name, xml: a.answer.xml, summary: a.answer.summary }));
}

const WINDOWS_ONLY = { skip: process.platform !== 'win32' ? 'Windows PowerShell and Task Scheduler exist on the Windows leg only' : false } as const;

const POWERSHELL = `${process.env.SystemRoot ?? 'C:\\Windows'}\\System32\\WindowsPowerShell\\v1.0\\powershell.exe`;

additional('the Windows leg reads back the golden XML as the golden summary: Task Scheduler parses each XML IN MEMORY (nothing registered) and SUMMARY_FUNCTION\'s lines are the golden\'s', WINDOWS_ONLY, () => {
  assert.equal(MUTATING.test(SUMMARY_FUNCTION), false);
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'testsToDelete-wr-e2-'));
  try {
    fs.writeFileSync(path.join(dir, 'summary.ps1'), SUMMARY_FUNCTION, 'utf8');
    for (const { name, xml, summary } of goldenAnswers()) {
      fs.writeFileSync(path.join(dir, 'task.xml'), xml, 'utf8');
      const script = "$ErrorActionPreference = 'Stop'; $s = New-Object -ComObject Schedule.Service; $s.Connect(); $d = $s.NewTask(0); $d.XmlText = [System.IO.File]::ReadAllText((Join-Path $args[0] 'task.xml')); . ([ScriptBlock]::Create([System.IO.File]::ReadAllText((Join-Path $args[0] 'summary.ps1')))); Get-WslCareSummary $d";
      assert.equal(MUTATING.test(script), false, 'a check script may only read');
      const result = childProcess.spawnSync(POWERSHELL, ['-NoProfile', '-NonInteractive', '-Command', `& { ${script} }`, dir], { encoding: 'utf8', timeout: 60_000 });
      assert.equal(result.status, 0, `${name}: ${result.stdout}${result.stderr}`);
      const lines = result.stdout.trim().split(/\r?\n/);
      assert.deepEqual(lines, [...summary], name);
    }
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});
