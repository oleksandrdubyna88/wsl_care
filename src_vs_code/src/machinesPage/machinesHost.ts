import { ownVersion } from '../client/handshake';
import type { DaemonVersion, Failure, StatusAnswer, VerbOutcome } from '../client/outcome';
import type { TerminalTarget, WslCareClient } from '../client/WslCareClient';
import { failureText } from '../failureText';
import { NEW_ID_COMMAND, SERVER_COMMAND, WSL_COMMAND, WSL_USER } from '../install/installCommand';
import type { TerminalSpec } from '../install/installFlow';
import type { InstallUi } from '../install/installUi';
import { serverKey, THIS_WSL, type MachineKey } from '../servers/machines';
import type { SshCareClient } from '../servers/SshCareClient';
import type { SshRoute } from '../servers/sshRoute';
import type { ServersHost, ServerState } from '../servers/serversHost';
import { configuredHosts, runsCommands } from '../servers/sshConfig';
import { MAX_HOSTS, sshHostsOf, type SshAlias } from '../servers/sshHosts';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import type { MachinesControllerOptions, Target } from './machinesController';
import { withFound, type MachineFacts } from './machinesViewModel';

/** Where the Machines page gets its machines from, and how it reaches each: `wsl.exe` for this WSL, `ssh.exe` for a server. */

export interface MachinesHostOptions {
  readonly client: Pick<WslCareClient, 'run' | 'terminalTarget'>;
  readonly ssh: Pick<SshCareClient, 'status' | 'body' | 'route' | 'terminal'>;
  readonly servers: Pick<ServersHost, 'view' | 'seen'>;
  readonly wslStatus: () => VerbOutcome | undefined;
  /** `status` of this WSL, read now and shown by every page. */
  readonly readWsl: () => Promise<VerbOutcome>;
  /** The text of the person's SSH configuration; `''` when there is none. */
  readonly sshConfig: () => Promise<string>;
  /** The setting as it is now, also with what this extension can not use in it. */
  readonly savedHosts: () => readonly unknown[];
  readonly saveHosts: (hosts: readonly unknown[]) => Promise<void>;
  readonly ui: InstallUi;
}

function versionText(version: DaemonVersion | undefined): string | undefined {
  if (version === undefined || version.kind === 'notRead') {
    return undefined;
  }

  return version.kind === 'release' ? version.parts.join('.') : 'built from source';
}

export function statusOf(outcome: VerbOutcome | undefined): StatusAnswer | undefined {
  return outcome?.kind === 'answered' && outcome.answer.verb === 'status' ? outcome.answer : undefined;
}

const THIS = 'This WSL';
const RESOLVED_AT_ONCE = 8;

function wslName(distro: string): string {
  return `${THIS} (${distro})`;
}

/** The distribution that the default is NOW, when it is not the one that the person was asked about. */
function changed(asked: string, distro: string): string | undefined {
  return asked === THIS || asked === wslName(distro) ? undefined : `the default distribution is now ${distro}, and you were asked about ${asked}`;
}

const UNREAD: MachineFacts = { key: THIS_WSL, name: THIS, machine: THIS_WSL, known: true, status: undefined, version: undefined, failure: undefined };

function wslFacts(outcome: VerbOutcome | undefined): MachineFacts {
  if (outcome === undefined) {
    return UNREAD;
  }
  const named = { ...UNREAD, name: 'distro' in outcome ? wslName(outcome.distro) : THIS };

  return outcome.kind === 'answered' ? { ...named, status: statusOf(outcome), version: versionText(outcome.daemonVersion) } : { ...named, failure: failureText(outcome).sentence };
}

function serverFacts({ alias, good, failure }: ServerState): MachineFacts {
  return { key: serverKey(alias), name: alias, machine: serverKey(alias), known: true, version: versionText(good?.read.version), status: good?.read.answer, failure };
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
  private routes: ReadonlyMap<MachineKey, SshRoute> = new Map();
  private saving: Promise<unknown> = Promise.resolve();

  constructor(private readonly options: MachinesHostOptions) {
    this.confirm = options.ui.confirm;
    this.run = options.ui.run;
  }

  readonly machines = (): readonly MachineFacts[] => {
    const known = [wslFacts(this.options.wslStatus()), ...this.options.servers.view().map(serverFacts)];

    return withFound(known, this.found.map((alias) => ({ key: serverKey(alias), name: alias })), this.routes);
  };

  readonly look = async (): Promise<void> => {
    const config = await this.options.sshConfig();
    const found = configuredHosts(config);
    await this.resolve([...new Set([...this.options.servers.view().map(({ alias }) => alias), ...(runsCommands(config) ? [] : found)])]);
    this.found = found;
  };

  readonly doctor = (key: MachineKey): Promise<VerbOutcome> => (key === THIS_WSL ? this.options.client.run('doctor', DEFAULT_TARGET) : this.options.ssh.body(aliasOf(key), 'doctor'));

  readonly terminal = ({ key, name }: Target): Promise<TerminalSpec | Failure> => this.terminalOf(key, name, key === THIS_WSL ? WSL_COMMAND : SERVER_COMMAND);

  /** A terminal in which a copied machine gets an id of its own for its run records. */
  readonly newIdTerminal = (key: MachineKey, name: string): Promise<TerminalSpec | Failure> => this.terminalOf(key, name, NEW_ID_COMMAND);

  /** Asks the machine for its status now, and every page then shows it. */
  readonly readAgain = async (key: MachineKey): Promise<void> => {
    await (key === THIS_WSL ? this.options.readWsl() : this.serverAgain(aliasOf(key)));
  };

  private readonly terminalOf = async (key: MachineKey, name: string, command: readonly string[]): Promise<TerminalSpec | Failure> => {
    const target = key === THIS_WSL ? await this.wslTerminal(name, command) : this.options.ssh.terminal(aliasOf(key), command);

    return target.kind === 'terminal' ? { name: `AI OS Care: ${name}`, shellPath: target.shellPath, shellArgs: target.shellArgs, env: { WSLENV: null } } : target;
  };

  readonly remember = ({ key }: Target): Promise<string | undefined> => this.save(aliasOf(key));

  readonly version = async ({ key, name }: Target): Promise<{ readonly version: string } | { readonly reason: string }> => {
    const read = key === THIS_WSL ? await this.wslAgain(name) : await this.installedOn(aliasOf(key));

    return read.version === undefined ? { reason: read.failure ?? 'it names no version' } : { version: read.version };
  };

  readonly addServer = async (): Promise<string | undefined> => {
    const typed = await this.options.ui.askServer((text) => (sshHostsOf([text]).length === 1 ? undefined : 'A Host name of your SSH configuration: letters, digits, ".", "_" and "-", without a user'));
    const [alias] = sshHostsOf([typed]);

    return alias === undefined ? undefined : this.save(alias);
  };

  /** One after the other: two servers that end together must not write over each other. */
  private save(alias: SshAlias): Promise<string | undefined> {
    const saved = this.saving.then(() => this.saveNow(alias)).catch((error: unknown) => `the setting could not be written (${String(error)})`);
    this.saving = saved;

    return saved;
  }

  private async saveNow(alias: SshAlias): Promise<string | undefined> {
    const saved = this.options.savedHosts();
    const hosts = sshHostsOf(saved);
    if (hosts.includes(alias)) {
      return undefined;
    }
    if (hosts.length >= MAX_HOSTS) {
      return `the setting wslCare.sshHosts holds ${MAX_HOSTS} servers already`;
    }
    await this.options.saveHosts([...saved, alias]);

    return undefined;
  }

  private async wslTerminal(name: string, command: readonly string[]): Promise<TerminalTarget | Failure> {
    const target = await this.options.client.terminalTarget(DEFAULT_TARGET, { asUser: WSL_USER, command });
    const reason = target.kind === 'terminal' ? changed(name, target.distro) : undefined;

    return target.kind === 'terminal' && reason !== undefined ? { kind: 'distroRefused', distro: target.distro, reason } : target;
  }

  private async wslAgain(name: string): Promise<Pick<MachineFacts, 'version' | 'failure'>> {
    const outcome = await this.options.readWsl();
    const reason = outcome.kind === 'answered' ? changed(name, outcome.distro) : undefined;

    return reason === undefined ? wslFacts(outcome) : { version: undefined, failure: reason };
  }

  /** Some at a time: each is a program that starts, and a configuration may hold hundreds of names. */
  private async resolve(aliases: readonly SshAlias[]): Promise<void> {
    const routes = await Promise.all(aliases.slice(0, RESOLVED_AT_ONCE).map(async (alias) => [serverKey(alias), await this.options.ssh.route(alias)] as const));
    this.routes = new Map([...this.routes, ...routes.flatMap(([key, route]) => (route === undefined ? [] : [[key, route] as const]))]);
    if (aliases.length > RESOLVED_AT_ONCE) {
      await this.resolve(aliases.slice(RESOLVED_AT_ONCE));
    }
  }

  private async installedOn(alias: SshAlias): Promise<Pick<MachineFacts, 'version' | 'failure'>> {
    // It was contacted now, so its way may be known too.
    await this.resolve([alias]);
    const [read] = await Promise.all([this.serverAgain(alias), this.otherNames(serverKey(alias))]);

    return read;
  }

  /** The daemon is new for the other names of the machine too: what they showed until now is old. */
  private async otherNames(key: MachineKey): Promise<void> {
    const machines = this.machines();
    const machine = machines.find((one) => one.key === key)?.machine;
    await Promise.all(machines.filter((one) => one.known && one.key !== key && one.machine === machine).map((one) => this.serverAgain(aliasOf(one.key))));
  }

  private async serverAgain(alias: SshAlias): Promise<Pick<MachineFacts, 'version' | 'failure'>> {
    const read = await this.options.ssh.status(alias);
    this.options.servers.seen(alias, read);

    return read.kind === 'failed' ? { version: undefined, failure: read.reason } : { version: versionText(ownVersion(read.answer)), failure: undefined };
  }
}
