import type { Failure } from '../client/outcome';
import { failureText } from '../failureText';
import { versionAtLeast } from '../client/handshake';
import { INSTALL_VERSION } from './installCommand';

/**
 * Installs or updates the daemon on the machines that the person chose: one question for all of them, then a terminal for each, and
 * for each the words of how it ended. "Installed" needs both: the terminal ended with 0, and the machine now answers with the version.
 * Everything outside comes in as a function, so the order is tested without VS Code.
 */

export interface InstallPrompt {
  readonly message: string;
  readonly detail: string;
  /** The one button that confirms; every other answer declines. */
  readonly confirm: string;
}

export interface TerminalSpec {
  readonly name: string;
  readonly shellPath: string;
  readonly shellArgs: readonly string[];
  /** `null` takes a variable out: `WSLENV` would carry Windows' own variables into root's. */
  readonly env: Readonly<Record<string, string | null>>;
}

export interface InstallMachine {
  readonly name: string;
  /** This WSL, not a server. */
  readonly wsl: boolean;
  /** The version it has, as far as it is known. */
  readonly version: string | undefined;
  /** The version that it must have afterwards. */
  readonly target: string;
  /** It is not in the setting yet. */
  readonly added: boolean;
}

export interface InstallDeps<M extends InstallMachine> {
  readonly confirm: (prompt: InstallPrompt) => Promise<boolean>;
  readonly terminal: (machine: M) => Promise<TerminalSpec | Failure>;
  /** Opens the terminal and waits for its end: the exit code, or `undefined` when the person closed it. */
  readonly run: (spec: TerminalSpec) => Promise<number | undefined>;
  /** Puts the server into the setting; the reason when that is not possible. */
  readonly remember: (machine: M) => Promise<string | undefined>;
  /** Reads the machine again: its version, or why it does not answer. */
  readonly version: (machine: M) => Promise<{ readonly version: string } | { readonly reason: string }>;
}

export interface InstallEnd {
  readonly good: boolean;
  readonly line: string;
}

function lineOf(machine: InstallMachine): string {
  const versions = machine.version === undefined ? 'its version is not known yet' : `${machine.version} becomes ${machine.target}`;
  const way = machine.wsl ? 'It runs as root through wsl.exe, without a password, and starts the distribution when it is stopped.' : 'It runs over ssh, and asks for a password there when the account is not root.';

  return `• ${machine.name}: ${versions}. ${way}${machine.added ? ' It is then added to your servers.' : ''}`;
}

export function installPrompt(machines: readonly InstallMachine[]): InstallPrompt {
  const [first] = machines;
  const where = machines.length === 1 ? (first?.name ?? '') : `${machines.length} machines`;

  return {
    message: `Install or update the daemon on ${where}?`,
    detail: [
      ...machines.map(lineOf), '',
      `Each machine gets its own terminal. A daemon that can update itself takes the newest release. Otherwise the installer of ${INSTALL_VERSION} is downloaded, compared with a fixed hash, and run.`,
      'Settings and dry run do not change. After this, a machine updates itself, unless updates are turned off there.',
    ].join('\n'),
    confirm: 'Install',
  };
}

function isFailure(spec: TerminalSpec | Failure): spec is Failure {
  return 'kind' in spec;
}

function bad(line: string): InstallEnd {
  return { good: false, line };
}

function unfinished({ name, wsl }: InstallMachine, code: number | undefined): InstallEnd {
  if (code === undefined) {
    return bad(`${name}: its terminal was closed before the end, so it is not known if it is installed`);
  }

  // `ssh` ends with 255 when it could not connect or log in, and its terminal is gone at once.
  return bad(code === 255 && !wsl ? `${name}: not installed, ssh could not connect or log in. Run "ssh ${name}" in a terminal to see why` : `${name}: not installed, the terminal ended with code ${code}`);
}

/** Only a server whose new daemon answered is added to the setting. */
async function installed<M extends InstallMachine>(deps: InstallDeps<M>, machine: M, version: string): Promise<InstallEnd> {
  const line = `${machine.name}: ${version} is installed`;
  if (!machine.added) {
    return { good: true, line };
  }
  const problem = await deps.remember(machine);

  return problem === undefined ? { good: true, line: `${line}, added to your servers` } : bad(`${line}, but it was not added to your servers: ${problem}`);
}

async function readBack<M extends InstallMachine>(deps: InstallDeps<M>, machine: M): Promise<InstallEnd> {
  const read = await deps.version(machine);
  if ('reason' in read) {
    return bad(`${machine.name}: the installation ended well, but the daemon can not be read from here: ${read.reason}`);
  }

  return versionAtLeast(read.version, machine.target) ? installed(deps, machine, read.version) : bad(`${machine.name}: the terminal ended well, but the daemon is still ${read.version}`);
}

async function installOne<M extends InstallMachine>(deps: InstallDeps<M>, machine: M): Promise<InstallEnd> {
  const spec = await deps.terminal(machine);
  if (isFailure(spec)) {
    return bad(`${machine.name}: no terminal could be opened. ${failureText(spec).sentence}`);
  }
  const code = await deps.run(spec);

  return code === 0 ? readBack(deps, machine) : unfinished(machine, code);
}

/** Asks once for all of them; `undefined` when the person said no. Each machine then has an end of its own, and none waits for another. */
export async function installOn<M extends InstallMachine>(deps: InstallDeps<M>, machines: readonly M[]): Promise<ReadonlyMap<M, Promise<InstallEnd>> | undefined> {
  if (!(await deps.confirm(installPrompt(machines)))) {
    return undefined;
  }

  return new Map(machines.map((machine) => [machine, installOne(deps, machine).catch((error: unknown) => bad(`${machine.name}: ${String(error)}`))]));
}
