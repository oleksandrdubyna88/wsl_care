import type { Verb } from '../client/verbs';
import type { Failure, ReadOutcome, VerbOutcome } from '../client/outcome';
import { exportedOf, type Exported } from '../client/runExport';
import { readRefusal } from '../client/runReadChecks';
import { EXPORT_TAIL } from '../client/storeVerbs';
import { runReadTail, VERBS, type MachineRead } from '../client/verbs';
import { DAEMON_PATH } from '../client/WslCareClient';
import type { ProcessResult, Runner } from '../process/runner';
import { system32File } from '../wsl/wslExecutable';
import type { SshAlias } from './sshHosts';
import { sshRouteOf, type SshRoute } from './sshRoute';
import { exitReason, serverBodyOf, serverHistoryOf, serverReadOf, type ServerRead } from './sshStatus';

/**
 * Reads one server's `status` and its run history with Windows' own OpenSSH, by its absolute path. Read-only.
 *
 * The server's shell reads the words after the alias again. So only fixed words, and values of one checked shape (an instant,
 * a run id: `client/runReadChecks.ts`), go there. A read that carries a path is not in {@link MachineRead}.
 *
 * The options win over the person's SSH configuration: nothing is asked (`BatchMode`), an unknown host key is refused, and a
 * read opens no forwarding, no agent, no shared connection and no local command. No key or password is read or stored here.
 * They reach the server alone: a jump host (`ProxyJump`) is a second `ssh` that follows the person's configuration.
 */

/** An empty pipe, closed at once: some builds of Windows' OpenSSH hang after the answer when their input is the NUL device. */
const NO_INPUT = Buffer.alloc(0);

/** For a call that nobody sees: `ssh` may not ask. */
const UNSEEN: readonly string[] = ['BatchMode=yes', 'StrictHostKeyChecking=yes'];

const OPTIONS: readonly string[] = [
  'ConnectTimeout=10',
  // A dead connection ends in half a minute, long before the ceiling of a slow call.
  'ServerAliveInterval=15',
  'ServerAliveCountMax=2',
  'ClearAllForwardings=yes',
  'ForwardAgent=no',
  'ForwardX11=no',
  'PermitLocalCommand=no',
  'RemoteCommand=none',
  'ControlMaster=no',
  'ControlPath=none',
];

function flags(options: readonly string[]): readonly string[] {
  return options.flatMap((option) => ['-o', option]);
}

export function sshArgs(alias: SshAlias, tail: readonly string[]): readonly string[] {
  return ['-T', ...flags([...UNSEEN, ...OPTIONS]), '--', alias, DAEMON_PATH, ...tail];
}

/** A command in a terminal that the person sees: `ssh` may ask there for a password, or if a new host key is right. */
export function sshTerminalArgs(alias: SshAlias, command: readonly string[]): readonly string[] {
  if (command.some((word) => word.includes("'"))) {
    throw new Error('sshTerminalArgs: a single quote would end the word for the shell of the server');
  }

  return ['-t', ...flags(OPTIONS), '--', alias, command.map((word) => `'${word}'`).join(' ')];
}

export interface SshClientOptions {
  readonly runner: Runner;
  readonly platform: string;
  readonly env: Readonly<Record<string, string | undefined>>;
  readonly timeoutMs: () => number;
  readonly slowTimeoutMs: (verb: SlowVerb) => number;
}

/** The two reads that take long: `preview --all` says what a cleanup would free, `doctor` whether the daemon works. Neither changes anything. */
export type SlowVerb = Extract<Verb, 'preview' | 'doctor'>;

const NO_SSH = 'Windows OpenSSH (System32\\OpenSSH\\ssh.exe) is needed, and this extension host does not have it';

export class SshCareClient {
  constructor(private readonly options: SshClientOptions) {}

  async status(alias: SshAlias): Promise<ServerRead> {
    const result = await this.ask(alias, VERBS.status);

    return result === undefined ? { kind: 'failed', reason: NO_SSH } : serverReadOf(result);
  }

  async read(alias: SshAlias, request: MachineRead): Promise<ReadOutcome> {
    const { read } = request;
    const refusal = readRefusal(request);
    if (refusal !== undefined) {
      return { kind: 'readRefused', detail: refusal, read };
    }
    const result = await this.ask(alias, runReadTail(request));

    return result === undefined ? { kind: 'serverFailed', server: alias, reason: NO_SSH, read } : serverHistoryOf(result, alias, read);
  }

  async body(alias: SshAlias, verb: SlowVerb): Promise<VerbOutcome> {
    const result = await this.ask(alias, VERBS[verb], this.options.slowTimeoutMs(verb));

    return result === undefined ? { kind: 'serverFailed', verb, server: alias, reason: NO_SSH } : serverBodyOf(result, alias, verb);
  }

  /** Where the name leads, as OpenSSH resolves it on this PC, without a question to DNS. The server is not contacted. */
  async route(alias: SshAlias): Promise<SshRoute | undefined> {
    const file = this.file();

    return file === undefined ? undefined : sshRouteOf(await this.options.runner({ file, args: ['-G', '-o', 'CanonicalizeHostname=no', '--', alias], timeoutMs: this.options.timeoutMs(), stdin: NO_INPUT }));
  }

  /** Where an acting call goes: `ssh.exe` and the alias, or why there is none. */
  target(alias: SshAlias): { readonly ssh: string; readonly distro: SshAlias } | Failure {
    const ssh = this.file();

    return ssh === undefined ? { kind: 'serverFailed', server: alias, reason: NO_SSH } : { ssh, distro: alias };
  }

  /** A terminal on the server that runs `command`: nothing is started here. */
  terminal(alias: SshAlias, command: readonly string[]): { readonly kind: 'terminal'; readonly shellPath: string; readonly shellArgs: readonly string[] } | Failure {
    const ssh = this.file();

    return ssh === undefined ? { kind: 'serverFailed', server: alias, reason: NO_SSH } : { kind: 'terminal', shellPath: ssh, shellArgs: sshTerminalArgs(alias, command) };
  }

  /** The machine's runs for the log database. The request goes on stdin, so the server's shell reads no value of it. */
  async exportRuns(alias: SshAlias, request: Buffer, timeoutMs: number): Promise<Exported> {
    const result = await this.ask(alias, EXPORT_TAIL, timeoutMs, request);

    return result === undefined ? { reason: NO_SSH } : exportedOf(result, exitReason);
  }

  private file(): string | undefined {
    return this.options.platform === 'win32' ? system32File(this.options.env, 'OpenSSH', 'ssh.exe') : undefined;
  }

  private async ask(alias: SshAlias, tail: readonly string[], timeoutMs = this.options.timeoutMs(), stdin: Buffer = NO_INPUT): Promise<ProcessResult | undefined> {
    const file = this.file();

    return file === undefined ? undefined : this.options.runner({ file, args: sshArgs(alias, tail), timeoutMs, stdin });
  }
}
