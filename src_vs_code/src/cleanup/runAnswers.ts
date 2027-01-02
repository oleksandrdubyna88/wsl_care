import { readEnum, type EnumRead } from '../client/enumValue';
import type { JsonObject } from '../client/outcome';
import { runningOf } from '../root/rootAnswers';
import { runIdOf, type RunId } from '../root/rootIds';
import type { RunningBlock } from '../root/rootOutcome';
import { RUN_KINDS } from '../root/cleanupController';

/**
 * The two run reads' answers (E6.S3, plan §15j M3 / M7), read as untrusted input: every enum through `readEnum` (an unknown
 * value is "unknown (<value>)", never a crash, §15j m1), every run id through `runIdOf`, every other key ignored. Only what
 * the panel's durable poll and its *Last cleanup* need is read — the full detail (every object removed, the commands)
 * stays the daemon's to show.
 */

/** `runs show`'s states (the daemon's `RunShowState.All`). */
const RUN_SHOW_STATES = ['queued', 'running', 'done', 'refused', 'interrupted', 'unknown'] as const;

type RunShowState = (typeof RUN_SHOW_STATES)[number];

/** One action of a run line: what it did, what it removed, what it freed, and what it had to keep. */
interface RunLineAction {
  readonly id: string;
  readonly status: string;
  readonly count: number;
  readonly freedBytes: number;
  /** The entries that stayed because a program holds a file in them open (A23) — nothing when the line does not say: another action, a dry run, or an older daemon. */
  readonly keptInUse?: number | undefined;
}

/** What a run WAS (plan §15o, additive): a full check (`collect`) or an `act` — the values spelt by `root/rootCall.ts`. */
type RunKind = (typeof RUN_KINDS)[keyof typeof RUN_KINDS];

const KNOWN_KINDS: readonly RunKind[] = Object.values(RUN_KINDS);

/** One history line, as `runs` and `runs show` answer it. */
export interface RunLine {
  readonly runId: RunId | undefined;
  /** §15o's `kind` — absent on a line from a daemon older than it, and when the value is not one this build knows. */
  readonly kind?: RunKind | undefined;
  readonly trigger: string;
  readonly startedAt: string;
  readonly outcome: string;
  readonly freedBytes: number | undefined;
  readonly actions: readonly RunLineAction[];
  readonly reason: string;
}

/** What a run says about what it did NOT do, from its details. */
export interface RunRest {
  /** The objects that stayed, each with the reason. */
  readonly kept: readonly { readonly name: string; readonly why: string }[];
  /** How many objects of the list that the person was shown were not what they had been. */
  readonly changed: number;
  /** Why an action did nothing, or what went wrong. */
  readonly reasons: readonly string[];
}

/** `runs show <runId> --json`. */
export interface RunShow {
  readonly runId: RunId | undefined;
  readonly state: EnumRead<RunShowState>;
  readonly reason: string;
  readonly line: RunLine | undefined;
  readonly running: RunningBlock | undefined;
  /** Absent when the details are not there. */
  readonly rest?: RunRest;
}

function isObject(value: unknown): value is JsonObject {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function stringOr(value: unknown, fallback = ''): string {
  return typeof value === 'string' ? value : fallback;
}

function count(value: unknown): number {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 ? value : 0;
}

function optionalCount(value: unknown): number | undefined {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 ? value : undefined;
}

function actionOf(value: unknown): RunLineAction[] {
  return isObject(value) && typeof value.id === 'string' ? [{ id: value.id, status: stringOr(value.status), count: count(value.count), freedBytes: count(value.freedBytes), keptInUse: optionalCount(value.keptInUse) }] : [];
}

/** §15o's `kind`, strictly: exactly one of the known kinds — any other value (a later daemon's, a case variant) reads as absent. */
function kindOf(value: unknown): RunKind | undefined {
  return KNOWN_KINDS.find((kind) => kind === value);
}

/** One history line, or nothing when it is not an object. */
function lineOf(value: unknown): RunLine[] {
  if (!isObject(value)) {
    return [];
  }
  const actions = Array.isArray(value.actions) ? value.actions.flatMap(actionOf) : [];

  return [{ runId: runIdOf(value.runId), kind: kindOf(value.kind), trigger: stringOr(value.trigger), startedAt: stringOr(value.startedAt), outcome: stringOr(value.outcome), freedBytes: optionalCount(value.freedBytes), actions, reason: stringOr(value.reason) }];
}

/** `runs show <runId> --json`, read. */
export function parseRunShow(body: JsonObject): RunShow {
  const running = isObject(body.running) ? runningOf({ running: body.running }) : undefined;

  return { runId: runIdOf(body.runId), state: readEnum(body.state, RUN_SHOW_STATES), reason: stringOr(body.reason), line: lineOf(body.run)[0], running, ...(isObject(body.detail) ? { rest: restOf(body.detail) } : {}) };
}

function objectsOf(value: unknown): readonly JsonObject[] {
  return Array.isArray(value) ? value.filter(isObject) : [];
}

function part(value: JsonObject, name: string): JsonObject {
  const found = value[name];

  return isObject(found) ? found : {};
}

function keptBy(action: JsonObject): RunRest['kept'] {
  return objectsOf(part(action, 'run').notRemoved).map((item) => ({ name: stringOr(item.name), why: stringOr(item.note) }));
}

function reasonsOf(action: JsonObject): readonly string[] {
  return [action.status === 'ran' ? '' : stringOr(action.reason), stringOr(part(action, 'run').failure)].filter((reason) => reason !== '');
}

function restOf(detail: JsonObject): RunRest {
  const actions = objectsOf(detail.actions);

  return {
    kept: actions.flatMap(keptBy), reasons: actions.flatMap(reasonsOf),
    changed: actions.reduce((sum, action) => sum + count(part(part(action, 'preview'), 'facts').shownNotCandidates), 0),
  };
}

/** `runs --json`: every line of the window, in the daemon's order. */
export function parseRuns(body: JsonObject): readonly RunLine[] {
  return Array.isArray(body.runs) ? body.runs.flatMap(lineOf) : [];
}

/** The states a run never leaves: done, refused, interrupted — and unknown, which ends a poll too (plan §15k #4). */
const TERMINAL: ReadonlySet<RunShowState> = new Set<RunShowState>(['done', 'refused', 'interrupted', 'unknown']);

/**
 * Whether polling may stop at this state: done, refused, interrupted, unknown (plan §15k #4) — and a value this build does
 * not know, which a later daemon may add: a poll that waited on it would wait for a state it cannot recognise, so it ends,
 * shown as "unknown (<value>)".
 */
export function isTerminal(state: EnumRead<RunShowState>): boolean {
  return state.kind === 'unknown' || TERMINAL.has(state.value);
}

function isState(read: EnumRead<string> | undefined, state: string): boolean {
  return read?.kind === 'known' && read.value === state;
}

/** Whether `runs show` says that the run goes on. `running` alone does not: the daemon says it of a wedged run too. */
export function isAlive(show: RunShow): boolean {
  return isState(show.state, 'queued') || (isState(show.state, 'running') && show.running !== undefined && ['queued', 'live'].some((state) => isState(show.running?.state, state)));
}
