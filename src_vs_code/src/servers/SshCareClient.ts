import { VERBS } from '../client/verbs';
import { DAEMON_PATH } from '../client/WslCareClient';
import type { Runner } from '../process/runner';
import { system32File } from '../wsl/wslExecutable';
import type { SshAlias } from './sshHosts';
import { serverReadOf, type ServerRead } from './sshStatus';

/**
 * Reads one server's `status --json` with Windows' own OpenSSH, by its absolute path. Read-only: this is the one command that
 * the extension sends to a server.
 *
 * The options win over the person's SSH configuration: nothing is asked (`BatchMode`), an unknown host key is refused, and a
 * read opens no forwarding, no agent, no shared connection and no local command. No key or password is read or stored here.
 */

const OPTIONS: readonly string[] = [
  'BatchMode=yes',
  'ConnectTimeout=10',
  'StrictHostKeyChecking=yes',
  'ClearAllForwardings=yes',
  'ForwardAgent=no',
  'ForwardX11=no',
  'PermitLocalCommand=no',
  'RemoteCommand=none',
  'ControlMaster=no',
  'ControlPath=none',
];

export function sshArgs(alias: SshAlias): readonly string[] {
  return ['-T', ...OPTIONS.flatMap((option) => ['-o', option]), '--', alias, DAEMON_PATH, ...VERBS.status];
}

export interface SshClientOptions {
  readonly runner: Runner;
  readonly platform: string;
  readonly env: Readonly<Record<string, string | undefined>>;
  readonly timeoutMs: () => number;
}

export class SshCareClient {
  constructor(private readonly options: SshClientOptions) {}

  async status(alias: SshAlias): Promise<ServerRead> {
    const file = this.options.platform === 'win32' ? system32File(this.options.env, 'OpenSSH', 'ssh.exe') : undefined;
    if (file === undefined) {
      return { kind: 'failed', reason: 'Windows OpenSSH (System32\\OpenSSH\\ssh.exe) is needed, and this extension host does not have it' };
    }

    return serverReadOf(await this.options.runner({ file, args: sshArgs(alias), timeoutMs: this.options.timeoutMs() }));
  }
}
