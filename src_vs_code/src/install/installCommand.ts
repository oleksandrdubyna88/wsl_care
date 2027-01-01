import { INSTALL_DAEMON, INSTALL_DAEMON_SHA256 } from '../client/handshake';
import { DAEMON_PATH } from '../client/WslCareClient';

/**
 * The ONE place where the text is built that installs or updates the daemon of a machine. It runs in a terminal that the person
 * sees, after a question, and never in the background: a password is typed there, into `sudo` or `ssh`, and nowhere else.
 *
 * - The whole of it runs as root, in ONE shell. So the file that is checked is root's own, and nobody can change it before it runs.
 * - A daemon that can update itself does so (`wsl-care update run`): it takes the newest release and never an older one.
 * - Otherwise `install.sh` is downloaded from the TAG of the release this extension names, compared with the SHA-256 compiled in here,
 *   and only then run. It checks who built the release itself, and brings the program that it needs for that.
 * - A daemon that is newer than that release is left alone: `install.sh` would replace it.
 * - No value of a page, a setting or a daemon is in the text. It holds no single quote, because a server's shell gets it inside them.
 * - It ends with the installer's own exit code. After a failure it waits for Enter, so the reason stays on the screen.
 */

const REPOSITORY = 'oleksandrdubyna88/wsl_care';

/** A release version as `install.sh` accepts it for `--version`, without a pre-release part (no released one has it). */
const RELEASE_VERSION = /^\d+\.\d+\.\d+$/;
const SHA256 = /^[0-9a-f]{64}$/;

function checked(value: string, shape: RegExp): string {
  if (!shape.test(value)) {
    throw new Error(`installCommand: "${value}" is not a release or its SHA-256`);
  }

  return value;
}

/** The release that a machine without a daemon, or with one that can not update itself, gets. */
export const INSTALL_VERSION = checked(INSTALL_DAEMON, RELEASE_VERSION);

const INSTALLER = `https://raw.githubusercontent.com/${REPOSITORY}/refs/tags/daemon-v${INSTALL_VERSION}/install.sh`;
/** The unit that every daemon with the update has. */
const UPDATES_ITSELF = '/etc/systemd/system/wsl-care-update.service';

/** Runs its first argument as root, and keeps the terminal open when that failed, also when `sudo` refused. */
const AS_ROOT = [
  'r=""',
  '[ "$(id -u)" = 0 ] || r=sudo',
  '$r /bin/sh -c "$1"',
  'c=$?',
  '[ $c = 0 ] || { echo; echo "This did not work. The reason is above. Press Enter to close."; read -r _; }',
  'exit $c',
].join('; ');

function command(options: string): readonly string[] {
  const script = [
    'set -u',
    `v=$(${DAEMON_PATH} --version 2>/dev/null | cut -d+ -f1)`,
    `if [ -n "$v" ] && [ -f ${UPDATES_ITSELF} ]; then exec ${DAEMON_PATH} update run; fi`,
    `n=$({ echo "$v"; echo ${INSTALL_VERSION}; } | sort -V | tail -n 1)`,
    `[ "$n" = ${INSTALL_VERSION} ] || { echo "This machine has the daemon $v, and that is not older than ${INSTALL_VERSION}. Nothing was changed."; exit 1; }`,
    'f=$(mktemp) || exit 1',
    'trap "rm -f $f" EXIT',
    `curl -fsSL -o "$f" ${INSTALLER} && echo "${checked(INSTALL_DAEMON_SHA256, SHA256)}  $f" | sha256sum -c - && sh "$f" --version ${INSTALL_VERSION}${options}`,
  ].join('; ');

  return ['/bin/sh', '-c', AS_ROOT, 'sh', script];
}

/** WSL sets the variable; without the name the daemon can not find the distribution's disk file on Windows. */
export const WSL_COMMAND = command(' --distro-name "$WSL_DISTRO_NAME"');
export const SERVER_COMMAND = command('');

/** A copied server gets an id of its own for its run records. Nothing of a page or an answer is in it. */
export const NEW_ID_COMMAND: readonly string[] = ['/bin/sh', '-c', AS_ROOT, 'sh', `${DAEMON_PATH} source renew`];

/** In WSL the terminal is root's from the start, so no password is asked. */
export const WSL_USER = ['-u', 'root'] as const;
