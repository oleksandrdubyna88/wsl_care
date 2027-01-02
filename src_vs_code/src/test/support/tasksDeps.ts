import type { TasksHostDeps } from '../../windowsTasks/tasksHost';
import { newTasksRecorder, recordingTasksUi, type TasksRecorder } from '../../windowsTasks/tasksRecorder';
import { fixedEngine, PS51_READ } from './engines';
import { MapStore } from './memento';
import { EXTENSION, exited, stageFixture, windowsClient } from './windowsTasks';
import { CleanupReads } from '../../windowsTasks/cleanupReads';
import { goldenFile } from './paths';

/**
 * What the Windows tasks' host needs beside the read and the client (WR-E3): Test-mode surfaces that record and answer from a script, a fixed
 * engine, a store, a clock and a wait that waits for nothing. `recordingTasksUi` is the product's own Test-mode surface — the real runner
 * is never reached (no PowerShell can start, and the tripwire would refuse the install / remove request besides).
 */
export interface QuietTasks {
  readonly recorder: TasksRecorder;
  readonly store: MapStore;
  readonly deps: Pick<TasksHostDeps, 'cleanup' | 'ui' | 'engine' | 'durable' | 'nowUtcMs' | 'sleep' | 'opTimeoutMs' | 'stageTimeoutMs' | 'busyRetryMs' | 'extensionFolder' | 'log'>;
}

export function quietTasks(now: () => number): QuietTasks {
  const recorder = newTasksRecorder();
  const store = new MapStore();

  return {
    recorder, store,
    deps: {
      cleanup: new CleanupReads(windowsClient((request) => Promise.resolve(exited(0, request.args[0] === 'config' ? goldenFile('config-get.json') : stageFixture('preview-cleanup.json')))), now),
      ui: recordingTasksUi(recorder),
      engine: fixedEngine(PS51_READ),
      durable: store,
      nowUtcMs: now,
      sleep: () => Promise.resolve(),
      opTimeoutMs: () => 60_000,
      stageTimeoutMs: () => 60_000,
      busyRetryMs: () => 3_000,
      extensionFolder: EXTENSION.fsPath,
      log: () => undefined,
    },
  };
}
