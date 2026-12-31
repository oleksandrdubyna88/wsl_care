/**
 * The setting `wslCare.sshHosts`: aliases of the person's own OpenSSH configuration. An alias starts with a letter or a digit
 * and holds no `@`, space or slash, so it can not be an option of `ssh` and can not name another account.
 */

export const MAX_HOSTS = 10;

const ALIAS = /^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$/;

declare const checked: unique symbol;

/** An alias that passed the pattern; only {@link sshHostsOf} makes one. */
export type SshAlias = string & { readonly [checked]: true };

function isAlias(value: unknown): value is SshAlias {
  return typeof value === 'string' && ALIAS.test(value);
}

/** The usable aliases of a list, each one time, at most `most`; anything else in it is left out. */
export function sshHostsOf(setting: unknown, most = MAX_HOSTS): readonly SshAlias[] {
  return Array.isArray(setting) ? [...new Set(setting.filter(isAlias))].slice(0, most) : [];
}
