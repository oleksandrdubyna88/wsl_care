import { classifyDirectExit } from '../client/failures';
import { checkedBody, ownVersion, parseAnswer, versionRefusal } from '../client/handshake';
import type { BodyAnswer, DaemonVersion, JsonObject, ReadOutcome, StatusAnswer, VerbOutcome } from '../client/outcome';
import { answerExitsOf } from '../client/runReadChecks';
import type { MachineRead } from '../client/verbs';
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

const NO_VERSION: DaemonVersion = { kind: 'notRead', reason: 'no version' };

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

/** Why a command on a server ended with this code: `ssh`'s own words, a missing daemon, or the daemon's. */
export function exitReason(code: number, stderr: Buffer): string {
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

function notExited(result: Exclude<ProcessResult, { kind: 'exited' }>): string {
  return endingReason(result, 'wslCare.timeouts.serverStatusSeconds');
}

export function serverReadOf(result: ProcessResult): ServerRead {
  if (result.kind !== 'exited') {
    return failed(notExited(result));
  }

  return result.code === 0 ? answerOf(result.stdout) : failed(exitReason(result.code, result.stderr));
}

function bodyOrReason(code: number, stdout: Buffer, stderr: Buffer, read: MachineRead['read']): JsonObject | string {
  const checked = answerExitsOf(read).has(code) ? checkedBody(stdout.toString('utf8')) : undefined;
  if (checked === undefined) {
    return exitReason(code, stderr);
  }

  return 'kind' in checked ? safeText(failureText(checked).sentence, REASON_CHARS) : checked.body;
}

const SLOW_SETTINGS = { preview: 'wslCare.timeouts.previewSeconds', doctor: 'wslCare.timeouts.doctorSeconds' } as const;

function slowOrReason(result: ProcessResult, verb: BodyAnswer['verb']): BodyAnswer | string {
  if (result.kind !== 'exited') {
    return endingReason(result, SLOW_SETTINGS[verb]);
  }
  if (result.code !== 0) {
    return exitReason(result.code, result.stderr);
  }
  const parsed = parseAnswer(verb, result.stdout.toString('utf8'));

  return 'kind' in parsed ? safeText(failureText(parsed).sentence, REASON_CHARS) : (parsed as BodyAnswer);
}

/** The preview or the doctor of a server, in the shape of this WSL's. */
export function serverBodyOf(result: ProcessResult, server: string, verb: BodyAnswer['verb']): VerbOutcome {
  const answer = slowOrReason(result, verb);

  return typeof answer === 'string'
    ? { kind: 'serverFailed', verb, server, reason: answer }
    : { kind: 'answered', verb, distro: server, answer, daemonVersion: ownVersion(answer) ?? NO_VERSION };
}

/** One read of a server's run history. A server that did not answer is a failure with its reason, never an empty history. */
export function serverHistoryOf(result: ProcessResult, server: string, read: MachineRead['read']): ReadOutcome {
  const answer = result.kind === 'exited' ? bodyOrReason(result.code, result.stdout, result.stderr, read) : notExited(result);

  return typeof answer === 'string' ? { kind: 'serverFailed', server, reason: answer, read } : { kind: 'read', read, distro: server, body: answer };
}
