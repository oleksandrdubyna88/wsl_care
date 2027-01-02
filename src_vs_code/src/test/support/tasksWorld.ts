import type { ProcessRequest, ProcessResult } from '../../process/runner';
import { schedulerReadOf, type SchedulerRead } from '../../scheduler/schedulerAnswer';
import type { WindowsCareClient } from '../../client/WindowsCareClient';
import { TASKS_REMOVE_TAIL, TASKS_STAGE_TAIL } from '../../client/verbs';
import { recordingTasksUi, newTasksRecorder, type TasksRecorder } from '../../windowsTasks/tasksRecorder';
import { readPending } from '../../windowsTasks/tasksPending';
import type { TasksFlowDeps } from '../../windowsTasks/tasksFlow';
import { fixedEngine, PS51_READ } from './engines';
import { MapStore } from './memento';
import { schedulerStdout, type SchedulerFixture } from './schedulerAnswers';
import { exited as textExited } from './recordingRunner';
import { goldenFile } from './paths';
import type { Body } from './body';
import { CleanupReads } from '../../windowsTasks/cleanupReads';
import { EXTENSION, exited, renderAnswer, stageFixture, windowsClient } from './windowsTasks';
import type { EngineRead } from '../../powershell/engineSource';

/**
 * One made-up machine for the Windows tasks' flow tests (WR-E3): the REAL Windows client over a runner that starts NOTHING — it answers the
 * daemon's `tasks` verbs from the golden render answers and the stage fixtures, by exact argv — and the flow's surfaces recorded in ONE
 * event list, so a test can pin the ORDER of every step. No PowerShell is started: the install / remove request goes to the recorder.
 */

/** Every request any collaborator made, in order, with who made it. */
export interface Call {
  readonly who: 'daemon' | 'powershell';
  readonly request: ProcessRequest;
}

export interface WorldOptions {
  readonly read?: SchedulerFixture | SchedulerRead;
  readonly engine?: readonly [EngineRead, EngineRead];
  readonly answer?: boolean;
  readonly run?: (request: ProcessRequest) => Promise<ProcessResult>;
  readonly now?: number;
  readonly store?: MapStore;
  /** What the Windows program answers to `config get`, the look at the temp folder, and the render of the cleanup. */
  readonly program?: CleanupAnswers;
}

export interface CleanupAnswers {
  readonly config?: (calls: number) => Body;
  readonly look?: () => ProcessResult;
  readonly render?: (calls: number) => Body;
}

export interface World {
  readonly deps: TasksFlowDeps;
  readonly events: string[];
  readonly calls: Call[];
  readonly recorder: TasksRecorder;
  readonly store: MapStore;
  readonly client: WindowsCareClient;
  /** The requests of the ONE unelevated PowerShell, as the recorder saw them. */
  ps(): ProcessRequest[];
  daemon(): string[];
}

function isRead(read: SchedulerFixture | SchedulerRead): read is SchedulerRead {
  return 'kind' in read;
}

function readOf(read: SchedulerFixture | SchedulerRead | undefined): SchedulerRead {
  if (read !== undefined && isRead(read)) {
    return read;
  }

  return schedulerReadOf(textExited(0, schedulerStdout(read ?? {})));
}

export function tasksWorld(options: WorldOptions = {}): World {
  const events: string[] = [];
  const calls: Call[] = [];
  const recorder = newTasksRecorder();
  recorder.answer = options.answer ?? true;
  const store = options.store ?? new MapStore();
  const now = options.now ?? 1_000_000;
  const daemon = (request: ProcessRequest): ProcessResult => {
    const argv = request.args.join(' ');
    calls.push({ who: 'daemon', request });
    if (argv === TASKS_STAGE_TAIL.join(' ')) {
      events.push('stage');

      return exited(0, stageFixture('stage-staged.json'));
    }
    if (argv === TASKS_REMOVE_TAIL.join(' ')) {
      events.push('stageRemove');

      return exited(0, stageFixture('stage-remove-removed.json'));
    }
    const { config, look, render } = options.program ?? {};
    if (argv === 'config get --json') {
      events.push('settings');

      return exited(0, config === undefined ? goldenFile('config-get.json') : config(events.filter((e) => e === 'settings').length));
    }
    if (argv === 'tasks preview cleanup --json') {
      events.push('look');

      return look === undefined ? exited(0, stageFixture('preview-cleanup.json')) : look();
    }
    const task = request.args[2] ?? '';
    events.push('render');

    return exited(0, task === 'cleanup' && render !== undefined ? render(events.filter((e) => e === 'render').length) : renderAnswer(`${task} from the staged copy`));
  };
  const client = windowsClient((request) => Promise.resolve(daemon(request)));
  const [before, after] = options.engine ?? [PS51_READ, PS51_READ];
  const pendingNow = (): string => {
    const pending = readPending(store, now);

    return pending === undefined ? 'none' : pending.op === 'remove' ? 'remove' : `${pending.op}:${pending.task}`;
  };
  const ui = recordingTasksUi(recorder);
  const reads = new CleanupReads(client, () => now);
  const deps: TasksFlowDeps = {
    client,
    cleanup: { readSettings: () => reads.readSettings(), lookNow: () => reads.lookNow(), readTasks: () => { events.push('tasks'); return Promise.resolve(readOf(options.read)); } },
    read: () => readOf(options.read),
    engine: fixedEngine(before, after, events),
    ui: {
      show: (text, task) => { events.push('show'); return ui.show(text, task); },
      confirm: (prompt) => { events.push('confirm'); return ui.confirm(prompt); },
      run: async (request, title) => {
        events.push(`run(pending=${pendingNow()})`);
        calls.push({ who: 'powershell', request });
        if (options.run !== undefined) {
          recorder.requests.push(request);
          return options.run(request);
        }

        return ui.run(request, title);
      },
      report: (message, failed) => { events.push('report'); ui.report(message, failed); },
    },
    durable: store,
    nowUtcMs: () => now,
    sleep: () => { events.push('sleep'); return Promise.resolve(); },
    timeoutMs: () => 60_000,
    stageTimeoutMs: () => 60_000,
    busyRetryMs: () => 3_000,
    afterRun: () => { events.push('query'); },
    extensionFolder: EXTENSION.fsPath,
    log: () => undefined,
  };

  return {
    deps, events, calls, recorder, store, client,
    ps: () => calls.filter((c) => c.who === 'powershell').map((c) => c.request),
    daemon: () => calls.filter((c) => c.who === 'daemon').map((c) => c.request.args.join(' ')),
  };
}

/** The script a request's `-EncodedCommand` carries: what PowerShell decodes, byte for byte. */
export function decoded(request: ProcessRequest | undefined): string {
  return Buffer.from(request?.args[3] ?? '', 'base64').toString('utf16le');
}
