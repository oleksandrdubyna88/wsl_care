import { ownVersion } from '../client/handshake';
import type { DaemonVersion, Failure, StatusAnswer, VerbOutcome } from '../client/outcome';
import type { WslCareClient } from '../client/WslCareClient';
import { failureText } from '../failureText';
import { SERVER_SCRIPT, WSL_SCRIPT, WSL_USER } from '../install/installCommand';
import type { TerminalSpec } from '../install/installFlow';
import type { InstallUi } from '../install/installUi';
import { serverKey, THIS_WSL, type MachineKey } from '../servers/machines';
import type { SshCareClient } from '../servers/SshCareClient';
import type { ServersHost, ServerState } from '../servers/serversHost';
import { configuredHosts } from '../servers/sshConfig';
import { MAX_HOSTS, sshHostsOf, type SshAlias } from '../servers/sshHosts';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import type { MachinesControllerOptions, Target } from './machinesController';
import { withFound, type MachineFacts } from './machinesViewModel';

/** Where the Machines page gets its machines from, and how it reaches each: `wsl.exe` for this WSL, `ssh.exe` for a server. */

export interface MachinesHostOptions {
  readonly client: Pick<WslCareClient, 'run' | 'terminalTarget'>;
  readonly ssh: Pick<SshCareClient, 'status' | 'body' | 'terminal'>;
  readonly servers: Pick<ServersHost, 'view' | 'seen'>;
  readonly wslStatus: () => VerbOutcome | undefined;
  /** Reads this WSL again for every page. */
  readonly refreshWsl: () => Promise<void>;
  /** The text of the person's SSH configuration; `''` when there is none. */
  readonly sshConfig: () => Promise<string>;
  readonly saveHosts: (hosts: readonly string[]) => Promise<void>;
  readonly ui: InstallUi;
}

function versionText(version: DaemonVersion | undefined): string | undefined {
  if (version === undefined || version.kind === 'notRead') {
    return undefined;
  }

  return version.kind === 'release' ? version.parts.join('.') : 'built from source';
}

function statusOf(outcome: VerbOutcome | undefined): StatusAnswer | undefined {
  return outcome?.kind === 'answered' && outcome.answer.verb === 'status' ? outcome.answer : undefined;
}

function wslFacts(outcome: VerbOutcome | undefined): MachineFacts {
  const facts = { key: THIS_WSL, name: 'This WSL', known: true, status: statusOf(outcome) } as const;
  if (outcome?.kind !== 'answered') {
    return { ...facts, version: undefined, failure: outcome === undefined ? undefined : failureText(outcome).sentence };
  }

  return { ...facts, name: `This WSL (${outcome.distro})`, version: versionText(outcome.daemonVersion), failure: undefined };
}

function serverFacts({ alias, good, failure }: ServerState): MachineFacts {
  return { key: serverKey(alias), name: alias, known: true, version: versionText(good?.read.version), status: good?.read.answer, failure };
}

function aliasOf(key: MachineKey): SshAlias {
  const [alias] = sshHostsOf([key.slice(serverKey('').length)]);
  if (alias === undefined) {
    throw new Error(`the machine ${key} is not a server`);
  }

  return alias;
}

export class MachinesHost implements Omit<MachinesControllerOptions, 'post'> {
  readonly confirm: MachinesControllerOptions['confirm'];
  readonly run: MachinesControllerOptions['run'];

  private found: readonly SshAlias[] = [];

  constructor(private readonly options: MachinesHostOptions) {
    this.confirm = options.ui.confirm;
    this.run = options.ui.run;
  }

  readonly machines = (): readonly MachineFacts[] => {
    const known = [wslFacts(this.options.wslStatus()), ...this.options.servers.view().map(serverFacts)];

    return withFound(known, this.found.map((alias) => ({ key: serverKey(alias), name: alias })));
  };

  readonly look = async (): Promise<void> => {
    this.found = configuredHosts(await this.options.sshConfig());
  };

  readonly doctor = (key: MachineKey): Promise<VerbOutcome> => (key === THIS_WSL ? this.options.client.run('doctor', DEFAULT_TARGET) : this.options.ssh.body(aliasOf(key), 'doctor'));

  readonly terminal = async ({ key, name }: Target): Promise<TerminalSpec | Failure> => {
    const target = key === THIS_WSL ? await this.options.client.terminalTarget(DEFAULT_TARGET, { asUser: WSL_USER, script: WSL_SCRIPT }) : this.options.ssh.terminal(aliasOf(key), SERVER_SCRIPT);

    return target.kind === 'terminal' ? { name: `AI OS Care: ${name}`, shellPath: target.shellPath, shellArgs: target.shellArgs, env: { WSLENV: null } } : target;
  };

  readonly remember = ({ key }: Target): Promise<string | undefined> => this.save(aliasOf(key));

  readonly version = async ({ key }: Target): Promise<{ readonly version: string } | { readonly reason: string }> => {
    const read = key === THIS_WSL ? await this.wslAgain() : await this.serverAgain(aliasOf(key));

    return read.version === undefined ? { reason: read.failure ?? 'it names no version' } : { version: read.version };
  };

  readonly addServer = async (): Promise<string | undefined> => {
    const typed = await this.options.ui.askServer((text) => (sshHostsOf([text]).length === 1 ? undefined : 'A Host name of your SSH configuration: letters, digits, ".", "_" and "-", without a user'));
    const [alias] = sshHostsOf([typed]);

    return alias === undefined ? undefined : this.save(alias);
  };

  private async save(alias: SshAlias): Promise<string | undefined> {
    const hosts = this.options.servers.view().map((state) => state.alias);
    if (hosts.includes(alias)) {
      return undefined;
    }
    if (hosts.length >= MAX_HOSTS) {
      return `the setting wslCare.sshHosts holds ${MAX_HOSTS} servers already`;
    }
    await this.options.saveHosts([...hosts, alias]);

    return undefined;
  }

  private async wslAgain(): Promise<Pick<MachineFacts, 'version' | 'failure'>> {
    await this.options.refreshWsl();

    return wslFacts(await this.options.client.run('status', DEFAULT_TARGET));
  }

  private async serverAgain(alias: SshAlias): Promise<Pick<MachineFacts, 'version' | 'failure'>> {
    const read = await this.options.ssh.status(alias);
    this.options.servers.seen(alias, read);

    return read.kind === 'failed' ? { version: undefined, failure: read.reason } : { version: versionText(ownVersion(read.answer)), failure: undefined };
  }
}
