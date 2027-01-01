import type { ProcessResult } from '../process/runner';

/**
 * Where a name of the SSH configuration leads, from `ssh -G`: OpenSSH prints the values that it would use and connects to nobody. So an
 * `Include`, a `Host *` and a second block for the same name count as they do in a connection. Only `CanonicalizeHostname` is off,
 * because it asks DNS. Pure.
 */

export interface SshRoute {
  /** Equal for two names of one machine: the address, the port, and the way there. */
  readonly machine: string;
  /** It logs in as root. */
  readonly root: boolean;
}

/** One address behind two jump hosts is two machines. */
const ROUTE = ['hostname', 'port', 'proxyjump', 'proxycommand'] as const;

/** `undefined` when the answer names no address: such a name stands alone. */
export function sshRouteOf(answer: ProcessResult): SshRoute | undefined {
  const stdout = answer.kind === 'exited' && answer.code === 0 ? answer.stdout.toString('utf8') : '';
  const values = new Map(stdout.split(/\r?\n/).map((line) => [line.replace(/ .*$/, ''), line.replace(/^\S+ ?/, '')]));

  return values.has('hostname') ? routeOf(values) : undefined;
}

function routeOf(values: ReadonlyMap<string, string>): SshRoute {
  return { machine: ROUTE.map((name) => values.get(name) ?? '').join(' '), root: /^root$/.test(values.get('user') ?? '') };
}
