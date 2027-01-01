import { sshHostsOf, type SshAlias } from './sshHosts';

/**
 * The servers that the person's own OpenSSH configuration names, as an offer: nothing is contacted. Left out are patterns, names that
 * `wslCare.sshHosts` can not hold, and the git services, which give no shell. A file of an `Include` is not read. Pure.
 */

const GIT_SERVICE = /(^|\.)(github\.com|gitlab\.com|bitbucket\.org|dev\.azure\.com|visualstudio\.com|codeberg\.org)$/i;

const OPENS_BLOCK: ReadonlySet<string> = new Set(['host', 'match']);

interface Block {
  readonly names: readonly string[];
  readonly address: string | undefined;
}

/** "Host a b" and "Host=a b" are the same line to `ssh`. */
function wordsOf(line: string): readonly string[] {
  return line.trim().replace(/^(\w+)\s*=\s*/, '$1 ').split(/\s+/).map((word) => word.replace(/^"(.*)"$/, '$1'));
}

function opened(keyword: string, values: readonly string[]): Block {
  return { names: keyword === 'host' ? values : [], address: undefined };
}

/** `ssh` takes the first `HostName` of a block. */
function addressed(blocks: readonly Block[], address: string | undefined): readonly Block[] {
  return blocks.map((block, i) => (i === blocks.length - 1 ? { ...block, address: block.address ?? address } : block));
}

function after(blocks: readonly Block[], line: string): readonly Block[] {
  const [first = '', ...values] = wordsOf(line);
  const keyword = first.toLowerCase();
  if (OPENS_BLOCK.has(keyword)) {
    return [...blocks, opened(keyword, values)];
  }

  return keyword === 'hostname' ? addressed(blocks, values[0]) : blocks;
}

function givesShell({ names, address }: Block): boolean {
  return ![...names, address ?? ''].some((name) => GIT_SERVICE.test(name));
}

/** `ssh` runs the command of a `Match … exec` even when it only reads the configuration, and the command may contact a server. */
export function runsCommands(config: string): boolean {
  return /^\s*Match\b.*\bexec\b/im.test(config);
}

export function configuredHosts(config: string): readonly SshAlias[] {
  const names = config.split(/\r?\n/).reduce(after, [] as readonly Block[]).filter(givesShell).flatMap((block) => block.names);

  return sshHostsOf(names, Number.POSITIVE_INFINITY);
}
