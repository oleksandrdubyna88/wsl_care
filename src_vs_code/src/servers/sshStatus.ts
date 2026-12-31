import { classifyDirectExit } from '../client/failures';
import { ownVersion, parseAnswer, versionRefusal } from '../client/handshake';
import type { DaemonVersion, StatusAnswer } from '../client/outcome';
import { endingReason } from '../client/windowsTasks';
import { failureText } from '../failureText';
import type { ProcessResult } from '../process/runner';
import { safeText } from '../text/safeText';

/** What one read of a server ended in. Every ending is a sentence for the person; none is a throw. Pure. */
export type ServerRead =
  | { readonly kind: 'answered'; readonly answer: StatusAnswer; readonly version: DaemonVersion | undefined }
  | { readonly kind: 'failed'; readonly reason: string };

/** `ssh` itself exits with 255; every other code is the remote command's. */
const SSH_FAILED = 255;
/** What a login shell exits with when the program is missing (127) or may not run (126). */
const NO_PROGRAM: ReadonlySet<number> = new Set([126, 127]);

const REASON_CHARS = 200;

/** The words of OpenSSH's own refusals, the first match wins. */
const SSH_WORDS: readonly (readonly [RegExp, string])[] = [
  [/REMOTE HOST IDENTIFICATION HAS CHANGED/, 'the host key CHANGED: do not connect before you know why'],
  [/Host key verification failed|No \S+ host key is known/, 'the host key is not known: connect one time in a terminal and check the key'],
  [/Permission denied|Too many authentication failures/, 'authentication failed: check the alias and the key; polling can not ask for a password'],
  [/Could not resolve hostname/, 'the name is not known: check the alias in your SSH configuration'],
  [/timed out|Connection refused|No route to host|Network is unreachable/i, 'the server can not be reached'],
];

function failed(reason: string): ServerRead {
  return { kind: 'failed', reason };
}

function sshReason(stderr: Buffer): string {
  const said = stderr.toString('utf8');
  const lines = said.split(/\r?\n/).filter((line) => line.trim() !== '');

  return SSH_WORDS.find(([words]) => words.test(said))?.[1] ?? `ssh failed: ${safeText(lines.at(-1) ?? 'it gave no reason', REASON_CHARS)}`;
}

function exitReason(code: number, stderr: Buffer): string {
  if (code === SSH_FAILED) {
    return sshReason(stderr);
  }

  return NO_PROGRAM.has(code) ? 'the wsl-care daemon is not installed' : safeText(failureText(classifyDirectExit(code, stderr)).sentence, REASON_CHARS);
}

function judged(answer: StatusAnswer): ServerRead {
  const version = ownVersion(answer);
  const refusal = version === undefined ? undefined : versionRefusal(version);

  return refusal === undefined ? { kind: 'answered', answer, version } : failed(failureText(refusal).sentence);
}

function answerOf(stdout: Buffer): ServerRead {
  const parsed = parseAnswer('status', stdout.toString('utf8'));
  if ('kind' in parsed) {
    return failed(failureText(parsed).sentence);
  }

  return parsed.verb === 'status' ? judged(parsed) : failed('the answer is not a status');
}

export function serverReadOf(result: ProcessResult): ServerRead {
  if (result.kind !== 'exited') {
    return failed(endingReason(result, 'wslCare.timeouts.serverStatusSeconds'));
  }

  return result.code === 0 ? answerOf(result.stdout) : failed(exitReason(result.code, result.stderr));
}
