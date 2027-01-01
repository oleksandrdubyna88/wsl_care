import { sshHostsOf, type SshAlias } from './sshHosts';

/**
 * The servers that the person's own OpenSSH configuration names, as an offer: nothing is contacted. Left out are patterns, names that
 * `wslCare.sshHosts` can not hold, and the git services, which give no shell. A file of an `Include` is not read. Pure.
 */

const GIT_SERVICE = /(^|\.)(github\.com|gitlab\.com|bitbucket\.org|dev\.azure\.com|visualstudio\.com|codeberg\.org)$/i;

const OPENS_BLOCK: ReadonlySet<string> = new Set(['host', 'match']);

/** `ssh` takes the first value that it finds for each of them. */
const KEPT: ReadonlySet<string> = new Set(['hostname', 'port', 'user']);

interface Block {
  readonly names: readonly string[];
  readonly values: Readonly<Record<string, string>>;
}

/** One name of the configuration, and where it leads. */
export interface ConfiguredHost {
  readonly alias: SshAlias;
  /** Equal for two names of one machine: the address and the port. */
  readonly machine: string;
  readonly root: boolean;
}

/** "Host a b" and "Host=a b" are the same line to `ssh`. */
function wordsOf(line: string): readonly string[] {
  return line.trim().replace(/^(\w+)\s*=\s*/, '$1 ').split(/\s+/).map((word) => word.replace(/^"(.*)"$/, '$1'));
}

function opened(keyword: string, names: readonly string[]): Block {
  return { names: keyword === 'host' ? names : [], values: {} };
}

function valued(blocks: readonly Block[], keyword: string, value = ''): readonly Block[] {
  return blocks.map((block, i) => (i === blocks.length - 1 ? { ...block, values: { [keyword]: value, ...block.values } } : block));
}

function after(blocks: readonly Block[], line: string): readonly Block[] {
  const [first = '', ...values] = wordsOf(line);
  const keyword = first.toLowerCase();
  if (OPENS_BLOCK.has(keyword)) {
    return [...blocks, opened(keyword, values)];
  }

  return KEPT.has(keyword) ? valued(blocks, keyword, values[0]) : blocks;
}

function givesShell({ names, values }: Block): boolean {
  return ![...names, values.hostname ?? ''].some((name) => GIT_SERVICE.test(name));
}

/** A name without a `HostName` is its own address. `%h` in one stands for the name. */
function hostOf(alias: SshAlias, { values }: Block): ConfiguredHost {
  const address = (values.hostname ?? alias).replaceAll('%h', alias).toLowerCase();

  return { alias, machine: `${address}:${values.port ?? '22'}`, root: /^root$/.test(values.user ?? '') };
}

export function configuredHosts(config: string): readonly ConfiguredHost[] {
  const hosts = config.split(/\r?\n/).reduce(after, [] as readonly Block[]).filter(givesShell)
    .flatMap((block) => sshHostsOf(block.names, Number.POSITIVE_INFINITY).map((alias) => hostOf(alias, block)));

  return hosts.filter(({ alias }, i) => hosts.findIndex((host) => host.alias === alias) === i);
}
