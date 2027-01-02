import type { TempPreviewResult } from '../client/tempPreview';
import type { WindowsCareClient } from '../client/WindowsCareClient';
import type { DryState, RenderAnswer } from '../client/windowsTasks';
import type { Engine } from '../powershell/engineTypes';
import { taskOf, type SchedulerRead } from '../scheduler/schedulerAnswer';
import { summariesMatch } from '../scheduler/taskSummary';
import { runCleanupPrompt, type RunPromise } from './cleanupPrompts';
import { cleanupDoes, type CleanupDoes, type CleanupSettings } from './cleanupState';
import { runBlock } from './runBlock';
import type { TasksOutcome } from './tasksOutcome';
import type { TasksPrompt } from './tasksPrompts';

/**
 * What is read before the person is asked to start the cleanup of the temp folder. Everything is read fresh: the registered task, the render of
 * the staged copy, the settings. When these say that the run DELETES, a new look is made too, and the question names what it found. Any answer
 * that is missing or does not fit means no question and no start: "not known" is never taken for "it only counts".
 */

export interface CleanupFlowReads {
  readonly readSettings: () => Promise<CleanupSettings | string>;
  readonly lookNow: () => Promise<TempPreviewResult>;
  /** Task Scheduler, read after this call. */
  readonly readTasks: () => Promise<SchedulerRead>;
}

interface CleanupRunDeps {
  readonly client: Pick<WindowsCareClient, 'bundledDigest' | 'tasksRender'>;
  readonly cleanup: CleanupFlowReads;
  readonly nowUtcMs: () => number;
}

export interface RunQuestion {
  readonly prompt: (script: string, engine: Engine) => TasksPrompt;
  /** Asked after the yes: why the start would not be what the question said, or `''`. */
  readonly changed: () => Promise<string>;
}

const AGAIN = 'the daily task is not as this version would install it — install it again first';
const CHANGED = 'Nothing was started: what the cleanup of the Windows temp folder does now has changed while the question was open. Press the button again.';

function notStarted(reason: string): TasksOutcome {
  return { kind: 'notStarted', reason };
}

function notNeeded(sentence: string): TasksOutcome {
  return { kind: 'notNeeded', sentence };
}

/** The settings for a question: known and without an error, or why there is no question. */
export async function cleanupSettings({ readSettings }: Pick<CleanupFlowReads, 'readSettings'>): Promise<CleanupSettings | TasksOutcome> {
  const settings = await readSettings();
  if (typeof settings === 'string') {
    return notStarted(`the settings of the Windows program could not be read: ${settings}`);
  }

  return settings.broken ? notStarted('the settings file of the Windows program has an error; correct it first') : settings;
}

function isRegistered(read: SchedulerRead, { summary }: RenderAnswer): boolean {
  const row = read.kind === 'read' ? taskOf(read, 'cleanup') : undefined;

  return row?.kind === 'present' && summariesMatch(row.summary, summary);
}

/** The dry state of the staged copy's own render, when the registered task is the one that this copy would install. */
async function dryNow({ client }: CleanupRunDeps, read: SchedulerRead): Promise<DryState | string> {
  const digest = await client.bundledDigest();
  if (digest.kind !== 'digest') {
    return digest.reason;
  }
  const render = await client.tasksRender('cleanup', digest.digest);
  if (render.kind !== 'registrable') {
    return `${AGAIN} (${render.reason})`;
  }

  return isRegistered(read, render.answer) ? render.answer.dry : AGAIN;
}

/** What a run does now, or why there is no question. */
async function doesNow(deps: CleanupRunDeps): Promise<CleanupDoes | TasksOutcome> {
  const read = await deps.cleanup.readTasks();
  const blocked = runBlock('cleanup', read);
  if (blocked !== undefined) {
    return blocked;
  }
  const dry = await dryNow(deps, read);
  if (typeof dry === 'string') {
    return notStarted(dry);
  }
  const settings = await cleanupSettings(deps.cleanup);

  return 'kind' in settings ? settings : cleanupDoes(settings, dry);
}

const NO_LOOK: { readonly [K in Exclude<TempPreviewResult['kind'], 'looked'>]: (result: Extract<TempPreviewResult, { kind: K }>) => string } = {
  elevated: () => 'the look at the temp folder was refused, because VS Code runs as an administrator',
  timedOut: ({ timeoutMs }) => `the look at the temp folder did not end in ${Math.round(timeoutMs / 1000)} seconds (setting wslCare.timeouts.windowsTempPreviewSeconds)`,
  wrongSide: ({ reason }) => reason,
  unavailable: ({ reason }) => reason,
  failed: ({ reason }) => `the look at the temp folder failed: ${reason}`,
};

/** The fresh look at what the run would delete. Without a whole answer there is no question. */
async function deletion({ cleanup }: CleanupRunDeps): Promise<RunPromise | TasksOutcome> {
  const result = await cleanup.lookNow();
  if (result.kind !== 'looked') {
    return notStarted((NO_LOOK[result.kind] as (r: TempPreviewResult) => string)(result));
  }
  const { preview } = result;
  if (preview.refusal !== '') {
    return notStarted(`the program refuses to clean here: ${preview.refusal}`);
  }

  return preview.counts.eligible === 0 ? notNeeded('Nothing was started: no old entry of the Windows temp folder can go now.') : { kind: 'deletes', preview };
}

const PROMISES: { readonly [K in CleanupDoes['kind']]: (does: Extract<CleanupDoes, { kind: K }>, deps: CleanupRunDeps) => Promise<RunPromise | TasksOutcome> } = {
  notKnown: () => Promise.resolve(notStarted('it is not known what a run does now')),
  broken: () => Promise.resolve(notStarted('the settings file of the Windows program has an error; correct it first')),
  // Such a run would do nothing, but the daemon would begin its first days of counting with it (`ActionEngine.PassAsync`).
  switchedOff: () => Promise.resolve(notNeeded('Nothing was started: the switch auto.A23 of the Windows program is off, so a run does nothing. The page shows the command that switches it on.')),
  counts: (does) => Promise.resolve({ kind: 'counts', does }),
  deletes: (_does, deps) => deletion(deps),
};

const DOES_KINDS: ReadonlySet<string> = new Set(Object.keys(PROMISES));

function isDoes(value: CleanupDoes | TasksOutcome): value is CleanupDoes {
  return DOES_KINDS.has(value.kind);
}

async function promised(deps: CleanupRunDeps): Promise<RunPromise | TasksOutcome> {
  const does = await doesNow(deps);

  return isDoes(does) ? (PROMISES[does.kind] as (d: CleanupDoes, r: CleanupRunDeps) => Promise<RunPromise | TasksOutcome>)(does, deps) : does;
}

/** The question before a start of the cleanup, or the outcome that ends it before one. */
export async function cleanupQuestion(deps: CleanupRunDeps): Promise<RunQuestion | TasksOutcome> {
  const promise = await promised(deps);
  if (promise.kind !== 'counts' && promise.kind !== 'deletes') {
    return promise;
  }

  return {
    prompt: (_script, engine) => runCleanupPrompt(promise, engine, deps.nowUtcMs()),
    // The first days of counting can end while the question is open, and a setting can change in a terminal.
    changed: async () => ((await doesNow(deps)).kind === promise.kind ? '' : CHANGED),
  };
}
