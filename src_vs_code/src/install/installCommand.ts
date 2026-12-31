import { INSTALL_DAEMON, INSTALL_DAEMON_SHA256 } from '../client/handshake';
import { DAEMON_PATH } from '../client/WslCareClient';

/**
 * The ONE place where the text is built that installs or updates the daemon of a machine. It runs in a terminal that the person
 * sees, after a question, and never in the background: a password is typed there, into `sudo` or `ssh`, and nowhere else.
 *
 * - A daemon that can update itself does so (`wsl-care update run`): it takes the newest release and never an older one.
 * - Otherwise `install.sh` is downloaded from the TAG of the release this extension names, compared with the SHA-256 compiled in here,
 *   and only then run. It checks who built the release itself, and brings the program that it needs for that. A daemon without the
 *   update is older than any release named here, so this is never a step back.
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

function script(options: string): string {
  return [
    'set -u',
    'f=$(mktemp) || exit 1',
    'trap "rm -f $f" EXIT',
    'r=""',
    '[ "$(id -u)" = 0 ] || r=sudo',
    `if [ -f ${UPDATES_ITSELF} ]; then $r ${DAEMON_PATH} update run; `
      + `else curl -fsSL -o "$f" ${INSTALLER} && echo "${checked(INSTALL_DAEMON_SHA256, SHA256)}  $f" | sha256sum -c - && $r sh "$f" --version ${INSTALL_VERSION}${options}; fi`,
    'c=$?',
    '[ $c = 0 ] || { echo; echo "This did not work. The reason is above. Press Enter to close."; read -r _; }',
    'exit $c',
  ].join('; ');
}

/** WSL sets the variable; without the name the daemon can not find the distribution's disk file on Windows. */
export const WSL_SCRIPT = script(' --distro-name "$WSL_DISTRO_NAME"');
export const SERVER_SCRIPT = script('');

/** In WSL the terminal is root's from the start, so no password is asked. */
export const WSL_USER: readonly string[] = ['-u', 'root'];
