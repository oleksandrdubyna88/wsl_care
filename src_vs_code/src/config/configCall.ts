import type { JudgedFolder } from '../archive/judgedFolder';
import { ceilingMs } from '../client/ceilings';
import { DAEMON_EXIT } from '../client/exitCodes';
import { classifyExit, daemonMessages, launchFailure } from '../client/failures';
import type { Failure } from '../client/outcome';
import { DAEMON_PATH, daemonArgv } from '../client/WslCareClient';
import type { ProcessRequest, ProcessResult, Runner } from '../process/runner';
import type { SettingKey } from '../settingsPage/keyRules';
import { DEFAULT_NUMBERS, type Numbers } from '../settings/numbers';
import { FALLBACK_LIMITS, type DaemonLimits } from '../shared/daemonLimits';
import { safeText } from '../text/safeText';

/**
 * THE user-layer writer (E10.S1, plan §15s): the ONE module of the extension that spells `config set` and `config reset`. It writes
 * the archive folder, which must be a folder that the daemon's `archive check-base` accepted (`JudgedFolder`: nothing else
 * type-checks), or the empty value that stops the archive; and for the Settings page one key of the compiled table
 * (`SettingKey`), set or reset. Never `-u`: the user layer is the person's own. Its argv is built by the client's `daemonArgv`, as
 * `rootCall.ts`'s is, and started only through the runner seam it is handed — this module imports no process API, and
 * `eslint.config.mjs` refuses a root word here.
 *
 * <p>`config set` and `config reset` answer in TEXT (the key's effective value, one line), not JSON: the exit is read on its own. 0
 * is written; 2 (refused: the daemon's own judgment of the folder failed, or the value broke the key's rule), 81 (the
 * distribution's default user is root) and 70 (a defect) are the client's failures with the daemon's own `wsl-care:` lines.
 * Neither answers 78: an observe-only configuration still writes the user layer.</p>
 *
 * <p>Its ceiling is the run-read ceiling (`wslCare.timeouts.runReadSeconds`): the daemon judges the folder as `check-base` does
 * (one mount read, no child) and writes one file.</p>
 */

export type ArchiveOp = { readonly op: 'setBaseFolder'; readonly folder: JudgedFolder } | { readonly op: 'clearBaseFolder' };

export type SettingOp = { readonly op: 'setKey'; readonly key: SettingKey; readonly value: string } | { readonly op: 'resetKey'; readonly key: SettingKey };

export type ConfigOp = ArchiveOp | SettingOp;

/** Where a config call goes: the launcher and a validated, listed, running distribution (`WslCareClient.rootTarget()`'s answer). */
export interface ConfigTarget {
  readonly wsl: string;
  readonly distro: string;
}

/** What one config call ends in: written (with the daemon's one line, and what it noted, or `''`), or the client's reading of why not. */
export type ConfigOutcome = { readonly kind: 'written'; readonly line: string; readonly notes: string } | Failure;

const BASE_FOLDER_KEY = 'archive.baseFolder';

type Tails = { readonly [K in ConfigOp['op']]: (op: Extract<ConfigOp, { op: K }>) => readonly string[] };

/** The words after the verb, by the op: an op added to `ConfigOp` without them does not compile. */
const TAILS: Tails = {
  setBaseFolder: (op) => ['set', BASE_FOLDER_KEY, op.folder],
  clearBaseFolder: () => ['set', BASE_FOLDER_KEY, ''],
  setKey: (op) => ['set', settable(op.key), op.value],
  resetKey: (op) => ['reset', settable(op.key)],
};

/** The archive folder is set only after the daemon judged it, and taken away only by *Stop archiving*. */
function settable(key: SettingKey): string {
  if (key === BASE_FOLDER_KEY) {
    throw new RangeError(`${BASE_FOLDER_KEY} is set by its own flow`);
  }

  return key;
}

/** The daemon tail of `op`. Pure. */
export function configTail(op: ConfigOp): readonly string[] {
  const tail = TAILS[op.op] as (op: ConfigOp) => readonly string[];

  return ['config', ...tail(op)];
}

/** The one request `op` makes in `target`. Pure. */
export function configRequest(target: ConfigTarget, op: ConfigOp, numbers: Numbers = DEFAULT_NUMBERS, limits: DaemonLimits = FALLBACK_LIMITS): ProcessRequest {
  return { file: target.wsl, args: daemonArgv(target.distro, configTail(op)), timeoutMs: ceilingMs(numbers, { call: 'runRead' }, limits) };
}

/** Start `op` through `runner`, and read how it ended. */
export async function callConfig(runner: Runner, target: ConfigTarget, op: ConfigOp, numbers: Numbers = DEFAULT_NUMBERS, limits: DaemonLimits = FALLBACK_LIMITS): Promise<ConfigOutcome> {
  return configOutcomeOf(await runner(configRequest(target, op, numbers, limits)), target.distro);
}

/** What the daemon noted although it wrote: a setting that it dropped, or a timer that it set back to counting. */
function notesOf(stderr: Buffer): string {
  return safeText(daemonMessages(stderr.toString('utf8')).map((line) => line.replace(/^wsl-care:\s*/, '')).join(' '), 1024);
}

/** A config call's ending. Pure. */
export function configOutcomeOf(result: ProcessResult, distro: string): ConfigOutcome {
  if (result.kind !== 'exited') {
    return launchFailure(result, 'daemonCall');
  }

  return result.code === DAEMON_EXIT.ok ? { kind: 'written', line: result.stdout.toString('utf8').trim(), notes: notesOf(result.stderr) } : classifyExit(result.code, result.stdout, result.stderr, distro, DAEMON_PATH);
}
