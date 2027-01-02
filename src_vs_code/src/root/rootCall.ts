import { ALONE_IDS, SERVER_ALONE_IDS, SERVER_ROW_IDS } from '../cleanup/rowIds';
import { daemonArgv } from '../client/WslCareClient';
import { ceilingMs, rootOpCall } from '../client/ceilings';
import { VERBS } from '../client/verbs';
import type { ProcessRequest, ProcessResult, Runner } from '../process/runner';
import { DEFAULT_NUMBERS, type Numbers } from '../settings/numbers';
import { sshArgs } from '../servers/SshCareClient';
import type { SshAlias } from '../servers/sshHosts';
import { FALLBACK_LIMITS, type DaemonLimits } from '../shared/daemonLimits';
import { isTickedId, MAX_PROCESS_ARGS, MAX_RESTORE_ENTRIES, shownCap, type ActionIds, type EntryIds, type RunId, type ShownKey, type ShownProcess, type VolumeName } from './rootIds';

/**
 * THE root boundary (E6.S2, plan §15f #2, §15j M1) — the ONE module of the extension that spells a root argv word: `-u`,
 * `root`, `act`, `collect`, `--preview`, `--confirm`, `--manual`, `--detach`, `--only`, `--entry` (E10.S2b), `-` and `--stop`. Every root call
 * the extension can make is one op of the closed `ROOT_OPS` union below, built from typed values only (`rootIds.ts`'s
 * validators are the one road in), and started only through the runner seam it is handed — this module imports no
 * process API (`eslint.config.mjs`). It is a confused-deputy boundary, not a malware one: any process of this Windows user
 * can already run `wsl -u root`; what must never happen is a webview, a workspace setting or a daemon answer steering WHICH
 * root call is made.
 *
 * <p>Never `--timer` (the timer's mark is the systemd timer's alone), never `--user`, never `config`: no op spells them,
 * and `eslint.config.mjs` refuses `--user`, `--timer` and `config` even here. Prose belongs to
 * `rootFailureText.ts`, not here.</p>
 *
 * <p><b>The host's ceilings (plan §15k #19, §15q N-2 / N-3)</b> come from `client/ceilings.ts` — the number settings, each
 * held strictly above the daemon's worst case for its call (`client/worstCases.ts`, `ceilings.test.ts`). Every op is a
 * SHORT call — the long work runs in the daemon's own unit:</p>
 * <ul>
 *   <li>`preview` — `act <ids> --preview --json` runs each action's own preview, and EACH Docker row takes its own Docker
 *       snapshot (`DockerLook.TakeAsync`): the ceiling is the per-Docker-row setting × the Docker rows asked, plus A9's
 *       snap listing and a base — not `preview --all`'s one snapshot (N-2).</li>
 *   <li>`confirm` / `fullCheck` (`collect --detach`, the *Run full check now* button, §15j M9) — a DETACH: the daemon reads
 *       the shown list (10 s), sweeps the request folder under the run lock — ONE `systemctl show` per queued request, up
 *       to 32 (N-3: two already outran the old 90 s) — writes the request, starts the unit (30 s) and, when that start
 *       timed out, asks the unit once more (15 s). A detach that outruns its ceiling is OUTCOME UNKNOWN, never a failure:
 *       the caller follows `status.running` (plan §15k #3).</li>
 *   <li>`stop` — `act --stop` runs `systemctl stop <unit>` with its 120 s ceiling (the units carry `TimeoutStopSec=90`).</li>
 *   <li>`rootCheck` — `--version` answers before the machine is read, as the read-only `--version`.</li>
 * </ul>
 */

export const ROOT_OPS = ['preview', 'confirm', 'stop', 'fullCheck', 'rootCheck', 'restorePreview', 'restoreConfirm', 'autoUpdate'] as const;

export type RootOpName = (typeof ROOT_OPS)[number];

/**
 * The closed set of root calls. A confirm is ALWAYS detached (`--manual --detach`: the long run lives in the daemon's
 * template unit and survives a reload, §15j B2) and A4 is ALWAYS bound to the list its preview showed (`--only -`, the
 * names on stdin — never `--volume` argv: 387 names would near Windows' 32 767-character command line, §15f #7; a full
 * 10 000-name list, 650 000 bytes, relays through `wsl.exe` byte for byte — research/2026-10-03_wsl_exe_facts.md row 20).
 */
export type RootOp =
  | { readonly op: 'preview'; readonly ids: ActionIds }
  | { readonly op: 'confirm'; readonly ids: ActionIds; readonly shown: readonly (VolumeName | ShownKey)[] | undefined; readonly processes?: readonly ShownProcess[] }
  | { readonly op: 'stop'; readonly runId: RunId }
  | { readonly op: 'fullCheck' }
  | { readonly op: 'rootCheck' }
  /** E10.S2b: A20's preview and its detached confirm — the entry ids on STDIN (`--entry -`), never argv (25 characters an id against a
   *  32 767-character command line, plan §15s D7). Neither takes a row id or an A4 list: A20 is named here, by `RESTORE_ID`. */
  | { readonly op: 'restorePreview'; readonly entries: EntryIds }
  | { readonly op: 'restoreConfirm'; readonly entries: EntryIds }
  /** Whether the daemon of this WSL installs its new releases by itself: root's own setting (`update.auto`). */
  | { readonly op: 'autoUpdate'; readonly on: boolean };

/** The launcher and the validated, listed, running distribution — `WslCareClient.rootTarget()`'s answer. */
interface WslTarget {
  readonly wsl: string;
  readonly distro: string;
}

/** A server of `wslCare.sshHosts`: Windows' `ssh.exe`, and the alias where a distribution's name stands. */
interface ServerTarget {
  readonly ssh: string;
  readonly distro: SshAlias;
}

export type RootTarget = WslTarget | ServerTarget;

/** The connection's own time, on top of the ceiling of the same call in this WSL. */
const CONNECT_MS = 10_000;

function forServer(ids: readonly string[]): boolean {
  return ids.every((id) => SERVER_ROW_IDS.includes(id) || SERVER_ALONE_IDS.includes(id));
}

/** Such an action has a question of its own, so it goes with no other one: in this WSL too. */
function mixed(ids: readonly string[]): boolean {
  return ids.length > 1 && ids.some((id) => ALONE_IDS.includes(id));
}

/** The ops that exist on a server; the others start nothing there. The server's shell reads their words again, so they are fixed words, ids of the closed list and a run id. */
const ON_A_SERVER: { readonly [K in RootOpName]?: (op: Extract<RootOp, { op: K }>) => boolean } = {
  preview: (op) => forServer(op.ids),
  confirm: (op) => forServer(op.ids),
  stop: () => true,
  fullCheck: () => true,
};

function onServer(op: RootOp): boolean {
  const allowed = ON_A_SERVER[op.op] as ((op: RootOp) => boolean) | undefined;

  return allowed !== undefined && allowed(op);
}

/** An op's ceiling under `numbers` — see the header. */
export function rootTimeoutMs(op: RootOp, numbers: Numbers = DEFAULT_NUMBERS, limits: DaemonLimits = FALLBACK_LIMITS): number {
  return ceilingMs(numbers, rootOpCall(op), limits);
}

/** What a full check's run holds as its actions in `status.running` (`["collect"]`) — what a follow with no run id may adopt. */
export const FULL_CHECK_ACTIONS: readonly string[] = ['collect'];

/**
 * What a history line says the run WAS (plan §15o, the additive `kind`): a full check or an `act`. Spelt here because the
 * two values are the root verbs' own words, which only this module spells.
 */
export const RUN_KINDS = { fullCheck: 'collect', act: 'act' } as const;

const AS_ROOT = ['-u', 'root'];

/** The one action the restore ops act on (E10.S2b). */
const RESTORE_ID = 'A20';

/** Taken out of every root call's environment (review S2): `wsl.exe` would carry the Windows variables it names into root's. */
const NOT_FOR_ROOT = ['WSLENV'];

type Tails = { readonly [K in RootOpName]: (op: Extract<RootOp, { op: K }>) => readonly string[] | undefined };

/** The daemon tail of each op — typed by the op, so an op added to `ROOT_OPS` without its tail does not compile. */
const TAILS: Tails = {
  preview: (op) => (mixed(op.ids) ? undefined : ['act', op.ids.join(','), '--preview', '--json']),
  confirm: (op) => (mixed(op.ids) ? undefined : confirmTail(op.ids, op.shown, op.processes)),
  stop: (op) => ['act', '--stop', op.runId, '--json'],
  fullCheck: () => ['collect', '--detach', '--json'],
  rootCheck: () => VERBS.version,
  restorePreview: () => ['act', RESTORE_ID, '--preview', '--entry', '-', '--json'],
  restoreConfirm: () => ['act', RESTORE_ID, '--confirm', '--manual', '--detach', '--entry', '-', '--json'],
  autoUpdate: (op) => ['update', 'auto', op.on ? 'on' : 'off'],
};

/** The daemon tail of `op`, or `undefined` when the op cannot be built (a shown list that does not match its ids, or longer than the cap in force). */
function tailOf(op: RootOp, limits: DaemonLimits): readonly string[] | undefined {
  const tail = TAILS[op.op] as (op: RootOp) => readonly string[] | undefined;

  return fitsCap(op, limits) ? tail(op) : undefined;
}

/**
 * A shown list exists exactly when A4 is confirmed, a NON-EMPTY process list exactly when A21 is (S7b.2b: `--process <pid:start>`,
 * one pair per process, as argv; an empty list would be a bare button run, which the daemon refuses): without one the
 * action would re-select live, and each list belongs to its own ids alone — never both in one call.
 */
function confirmTail(ids: ActionIds, shown: readonly string[] | undefined, processes: readonly ShownProcess[] | undefined): readonly string[] | undefined {
  if (!listsMatch(ids, shown, processes)) {
    return undefined;
  }
  const only = shown === undefined ? [] : ['--only', '-'];
  const pairs = (processes ?? []).flatMap((process) => ['--process', process]);

  return ['act', ids.join(','), '--confirm', '--manual', '--detach', ...only, ...pairs, '--json'];
}

/** A4, A26 and A27 with a shown list and only they with one, the keys of A26 and A27 never none; A21 ALONE with a NON-EMPTY process list and only A21 with one; never both lists. */
function listsMatch(ids: ActionIds, shown: readonly string[] | undefined, processes: readonly ShownProcess[] | undefined): boolean {
  return shownMatch(ids, shown) && relaysMatch(ids, processes) && (shown === undefined || processes === undefined);
}

function shownMatch(ids: ActionIds, shown: readonly string[] | undefined): boolean {
  const ticked = ids.some(isTickedId);

  return (ids.includes('A4') || ticked) === (shown !== undefined) && (!ticked || lengthOf(shown) > 0);
}

/** The code round's finding 3: a process list goes with A21 alone — never a cleanup id beside it under the relay stop's modal. */
function relaysMatch(ids: ActionIds, processes: readonly ShownProcess[] | undefined): boolean {
  return ids.includes('A21') ? ids.length === 1 && lengthOf(processes) > 0 : processes === undefined;
}

function lengthOf(list: readonly unknown[] | undefined): number {
  return list === undefined ? 0 : list.length;
}

type Lines = { readonly [K in RootOpName]: (op: Extract<RootOp, { op: K }>) => readonly string[] | undefined };

/** The lines each op pipes on stdin — A4's shown names (`--only -`), A20's entry ids (`--entry -`, E10.S2b) — or none. Typed by the op. */
const LINES: Lines = {
  preview: () => undefined,
  confirm: (op) => op.shown,
  stop: () => undefined,
  fullCheck: () => undefined,
  rootCheck: () => undefined,
  restorePreview: (op) => op.entries,
  restoreConfirm: (op) => op.entries,
  autoUpdate: () => undefined,
};

function linesOf(op: RootOp): readonly string[] | undefined {
  return (LINES[op.op] as (op: RootOp) => readonly string[] | undefined)(op);
}

/** The lines as the daemon reads a stdin list: one per line, every line ended. */
function stdinOf(op: RootOp): { readonly stdin?: Buffer } {
  const lines = linesOf(op);

  return lines === undefined ? {} : { stdin: Buffer.from(lines.map((line) => `${line}\n`).join('')) };
}

/** A confirm's shown list fits the cap in force (daemon #17), its process list that cap and the command line's (S7b.2b), and a restore's entry ids that cap and one restore's (E10.S2b). */
function fitsCap(op: RootOp, limits: DaemonLimits): boolean {
  const cap = shownCap(limits.maxShownNames);

  return op.op === 'confirm' ? listsFit(lengthOf(op.shown), lengthOf(op.processes), cap) : lengthOf(linesOf(op)) <= Math.min(cap, MAX_RESTORE_ENTRIES);
}

function listsFit(shown: number, processes: number, cap: number): boolean {
  return shown <= cap && processes <= Math.min(cap, MAX_PROCESS_ARGS);
}

/** The one request `op` makes in `target`, or `undefined` when the op cannot be built. Pure. */
export function rootRequest(target: RootTarget, op: RootOp, numbers: Numbers = DEFAULT_NUMBERS, limits: DaemonLimits = FALLBACK_LIMITS): ProcessRequest | undefined {
  const tail = tailOf(op, limits);

  return tail === undefined ? undefined : requestIn(target, op, tail, rootTimeoutMs(op, numbers, limits));
}

function requestIn(target: RootTarget, op: RootOp, tail: readonly string[], timeoutMs: number): ProcessRequest | undefined {
  return 'ssh' in target ? serverRequest(target, op, tail, timeoutMs) : { file: target.wsl, args: daemonArgv(target.distro, tail, AS_ROOT), timeoutMs, withoutEnv: NOT_FOR_ROOT, ...stdinOf(op) };
}

/** No `sudo` and no password: the account of the alias may do it, or the daemon refuses. */
function serverRequest(target: ServerTarget, op: RootOp, tail: readonly string[], timeoutMs: number): ProcessRequest | undefined {
  return !onServer(op) ? undefined : { file: target.ssh, args: sshArgs(target.distro, tail), timeoutMs: timeoutMs + CONNECT_MS, stdin: Buffer.alloc(0) };
}

/** Start `op` through `runner` — or nothing, when it cannot be built. */
export async function callRoot(runner: Runner, target: RootTarget, op: RootOp, numbers: Numbers = DEFAULT_NUMBERS, limits: DaemonLimits = FALLBACK_LIMITS): Promise<ProcessResult | undefined> {
  const request = rootRequest(target, op, numbers, limits);

  return request === undefined ? undefined : runner(request);
}
