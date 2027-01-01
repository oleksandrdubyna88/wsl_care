import { failureText } from '../failureText';
import type { ProcessResult } from '../process/runner';
import { safeText } from '../text/safeText';
import { DAEMON_EXIT } from './exitCodes';
import { classifyDirectExit } from './failures';
import { endingReason } from './windowsTasks';

/**
 * A page of a machine's runs as the machine wrote it. The collector checks whose runs it holds, and the daemon of the log
 * database checks the runs.
 */
export type Exported = { readonly page: Buffer } | { readonly reason: string };

/** The setting that a timeout of the exchange names. */
export const COLLECT_SETTING = 'wslCare.timeouts.collectSeconds';

const REASON_CHARS = 200;

/** The sentence of a daemon that ended with a code other than 0. */
export function directReason(code: number, stderr: Buffer): string {
  return safeText(failureText(classifyDirectExit(code, stderr)).sentence, REASON_CHARS);
}

export function exportedOf(result: ProcessResult, reasonOf: (code: number, stderr: Buffer) => string = directReason): Exported {
  if (result.kind !== 'exited') {
    return { reason: endingReason(result, COLLECT_SETTING) };
  }

  return result.code === DAEMON_EXIT.ok ? { page: result.stdout } : { reason: reasonOf(result.code, result.stderr) };
}
