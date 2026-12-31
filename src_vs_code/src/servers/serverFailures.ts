import { DAEMON_EXIT } from '../client/exitCodes';
import type { ProcessResult } from '../process/runner';
import { exitReason } from './sshStatus';
import { ownExit } from '../root/rootFailures';
import type { RootFailure } from '../root/rootOutcome';

/** How an acting call to a SERVER that did not answer is read: the daemon's own codes, else the words of `ssh`. Pure. */
export function serverExitFailure(result: Extract<ProcessResult, { kind: 'exited' }>, server: string): RootFailure {
  if (result.code === DAEMON_EXIT.needsRoot) {
    return { kind: 'accountRefused', server };
  }

  return ownExit(result) ?? { kind: 'serverFailed', server, reason: exitReason(result.code, result.stderr) };
}
