import type { Failure, ReadOutcome, VerbOutcome } from '../client/outcome';
import { readRefusal } from '../client/runReadChecks';
import { runReadTail, VERBS, type HistoryRead } from '../client/verbs';
import { DAEMON_PATH } from '../client/WslCareClient';
import type { ProcessResult, Runner } from '../process/runner';
import { system32File } from '../wsl/wslExecutable';
import type { SshAlias } from './sshHosts';
import { serverHistoryOf, serverPreviewOf, serverReadOf, type ServerRead } from './sshStatus';

/**
 * Reads one server's `status` and its run history with Windows' own OpenSSH, by its absolute path. Read-only.
 *
 * The server's shell reads the words after the alias again. So only fixed words, and values of one checked shape (an instant,
 * a run id: `client/runReadChecks.ts`), go there. A read that carries a path is not in {@link HistoryRead}.
 *
 * The options win over the person's SSH configuration: nothing is asked (`BatchMode`), an unknown host key is refused, and a
 * read opens no forwarding, no agent, no shared connection and no local command. No key or password is read or stored here.
 * They reach the server alone: a jump host (`ProxyJump`) is a second `ssh` that follows the person's configuration.
 */

/** An empty pipe, closed at once: some builds of Windows' OpenSSH hang after the answer when their input is the NUL device. */
const NO_INPUT = Buffer.alloc(0);

const OPTIONS: readonly string[] = [
  'BatchMode=yes',
  'ConnectTimeout=10',
  // A dead connection ends in half a minute, long before the ceiling of a slow call.
  'ServerAliveInterval=15',
  'ServerAliveCountMax=2',
  'StrictHostKeyChecking=yes',
  'ClearAllForwardings=yes',
  'ForwardAgent=no',
  'ForwardX11=no',
  'PermitLocalCommand=no',
  'RemoteCommand=none',
  'ControlMaster=no',
  'ControlPath=none',
];

export function sshArgs(alias: SshAlias, tail: readonly string[]): readonly string[] {
  return ['-T', ...OPTIONS.flatMap((option) => ['-o', option]), '--', alias, DAEMON_PATH, ...tail];
}

export interface SshClientOptions {
  readonly runner: Runner;
  readonly platform: string;
  readonly env: Readonly<Record<string, string | undefined>>;
  readonly timeoutMs: () => number;
  readonly previewTimeoutMs: () => number;
}

const NO_SSH = 'Windows OpenSSH (System32\\OpenSSH\\ssh.exe) is needed, and this extension host does not have it';

export class SshCareClient {
  constructor(private readonly options: SshClientOptions) {}

  async status(alias: SshAlias): Promise<ServerRead> {
    const result = await this.ask(alias, VERBS.status);

    return result === undefined ? { kind: 'failed', reason: NO_SSH } : serverReadOf(result);
  }

  async read(alias: SshAlias, request: HistoryRead): Promise<ReadOutcome> {
    const { read } = request;
    const refusal = readRefusal(request);
    if (refusal !== undefined) {
      return { kind: 'readRefused', detail: refusal, read };
    }
    const result = await this.ask(alias, runReadTail(request));

    return result === undefined ? { kind: 'serverFailed', server: alias, reason: NO_SSH, read } : serverHistoryOf(result, alias, read);
  }

  /** What a cleanup would free, as the daemon counts it (`preview --all`); it removes nothing. */
  async preview(alias: SshAlias): Promise<VerbOutcome> {
    const result = await this.ask(alias, VERBS.preview, this.options.previewTimeoutMs());

    return result === undefined ? { kind: 'serverFailed', verb: 'preview', server: alias, reason: NO_SSH } : serverPreviewOf(result, alias);
  }

  /** Where an acting call goes: `ssh.exe` and the alias, or why there is none. */
  target(alias: SshAlias): { readonly ssh: string; readonly distro: SshAlias } | Failure {
    const ssh = this.file();

    return ssh === undefined ? { kind: 'serverFailed', server: alias, reason: NO_SSH } : { ssh, distro: alias };
  }

  private file(): string | undefined {
    return this.options.platform === 'win32' ? system32File(this.options.env, 'OpenSSH', 'ssh.exe') : undefined;
  }

  private async ask(alias: SshAlias, tail: readonly string[], timeoutMs = this.options.timeoutMs()): Promise<ProcessResult | undefined> {
    const file = this.file();

    return file === undefined ? undefined : this.options.runner({ file, args: sshArgs(alias, tail), timeoutMs, stdin: NO_INPUT });
  }
}
