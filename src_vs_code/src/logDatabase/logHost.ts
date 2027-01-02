import type { VerbOutcome } from '../client/outcome';
import type { Exported } from '../client/runExport';
import type { WindowsCareClient } from '../client/WindowsCareClient';
import type { WslCareClient } from '../client/WslCareClient';
import { failureText } from '../failureText';
import { serverKey, THIS_WSL, WINDOWS_KEY, WINDOWS_NAME } from '../servers/machines';
import type { SshCareClient } from '../servers/SshCareClient';
import type { ServerState } from '../servers/serversHost';
import { sshHostsOf } from '../servers/sshHosts';
import type { Snapshot } from '../state/outcomeStore';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import type { LogKey, LogMachine } from './logMachines';

/** The machines of the log database, from the `status` that the extension reads anyway, and how the runs of each are fetched. */

function wordsOf(outcome: VerbOutcome | undefined): Pick<LogMachine, 'status' | 'failure'> {
  if (outcome === undefined) {
    return { status: undefined, failure: undefined };
  }
  if (outcome.kind !== 'answered') {
    return { status: undefined, failure: failureText(outcome).label };
  }

  return { status: 'body' in outcome.answer ? outcome.answer.body : undefined, failure: undefined };
}

/** With the distribution's name: the database keeps the runs of each distribution apart. */
function wslName(outcome: VerbOutcome | undefined): string {
  return outcome?.kind === 'answered' ? `This WSL (${outcome.distro})` : 'This WSL';
}

function serverMachine({ alias, good, failure }: ServerState): LogMachine {
  return { key: serverKey(alias), name: alias, status: good?.read.answer.body, failure };
}

export function logMachines({ status, windowsStatus }: Snapshot, servers: readonly ServerState[]): readonly LogMachine[] {
  return [{ key: THIS_WSL, name: wslName(status), ...wordsOf(status) }, { key: WINDOWS_KEY, name: WINDOWS_NAME, ...wordsOf(windowsStatus) }, ...servers.map(serverMachine)];
}

export interface ExportClients {
  readonly wsl: Pick<WslCareClient, 'exportRuns'>;
  readonly windows: Pick<WindowsCareClient, 'exportRuns'>;
  readonly ssh: Pick<SshCareClient, 'exportRuns'>;
  readonly timeoutMs: () => number;
}

export function exportFrom({ wsl, windows, ssh, timeoutMs }: ExportClients): (key: LogKey, request: Buffer) => Promise<Exported> {
  return async (key, request) => {
    if (key === THIS_WSL) {
      return wsl.exportRuns(request, DEFAULT_TARGET, timeoutMs());
    }
    if (key === WINDOWS_KEY) {
      return windows.exportRuns(request, timeoutMs());
    }
    const [alias] = sshHostsOf([key.slice(serverKey('').length)]);

    return alias === undefined ? { reason: 'it is not a server of the setting' } : ssh.exportRuns(alias, request, timeoutMs());
  };
}
