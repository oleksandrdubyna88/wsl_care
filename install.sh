#!/bin/sh
# Install wsl-care — the daemon that keeps a WSL distro from degrading over the working day — into the
# WSL distro this runs in.
#
#   curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- --distro-name "$WSL_DISTRO_NAME"
#   curl -fsSL …/install.sh | sudo sh -s -- --dry-run                  # every step printed, nothing changed
#   curl -fsSL …/install.sh | sudo sh -s -- --uninstall [--purge]
#
# WHAT IT CHANGES ON THIS MACHINE, and nothing else:
#   /opt/wsl-care/bin/wsl-care                  the binary (0755), linked from /usr/local/bin/wsl-care
#   /etc/systemd/system/wsl-care.service        the timer's full run (`collect --timer`)
#   /etc/systemd/system/wsl-care.timer          every 4 hours, enabled and started
#   /etc/systemd/system/wsl-care-events.service the container-start follower, enabled and started
#   /etc/systemd/system/wsl-care-watch.service  the watch's run (`watch --timer`: the MCP servers' CPU, A19)
#   /etc/systemd/system/wsl-care-watch.timer    every 5 minutes, enabled and started — when the release ships them (E14 S2b)
#   /etc/systemd/system/<unit>.d/50-wsl-care-config.conf  each unit's values from the machine configuration
#                                               (the timer's period, Nice, MemoryMax, TimeoutStopSec, RestartSec),
#                                               rendered by the installed binary: `wsl-care units dropin <unit>`
#   /etc/wsl-care/config.json                   the machine configuration layer — ONLY when none exists
#   /var/lib/wsl-care, /var/log/wsl-care        its state and run logs (root-owned, 0755)
#   sysstat and atop                            installed with apt when missing, collection switched on
#                                               (debconf sysstat/enable) and their services enabled
#   /etc/wsl.conf                               ONLY with --set-default-user <name>, and only when it
#                                               names no default user yet: `[user] default=<name>` is added
# Then it runs one full `collect` (it measures and records, it never cleans), and verifies every side
# effect: sar and atop on PATH, both units active, `wsl-care doctor --json` healthy. A failed step exits
# non-zero naming the step. With --distro-name <name> (E15.S2b) that first run gets the name as WSL_DISTRO_NAME,
# and the root collect records it in /var/lib/wsl-care/distro-name.json — the installer never writes that file
# itself: the daemon is its one writer. The timer's runs have no WSL_DISTRO_NAME; the file is how they find this
# distro's own virtual disk. The installing user's shell expands "$WSL_DISTRO_NAME" BEFORE sudo, whose default
# env_reset would drop the variable.
#
# WHAT IT NEVER DOES, whatever the arguments (plan §3, Phase 0 — those stay with the owner, by hand):
# touch .wslconfig, wsl-pro.service, the clock services, snapd, any worktree; run `git worktree prune`,
# `wsl --shutdown` or sudo; rewrite an existing machine configuration or an existing `[user] default=`;
# eval anything it downloaded.
#
# WHAT IT VERIFIES, AND WHAT EACH CHECK PROVES. The archive's .sha256 is checked first: it proves the bytes
# were not corrupted on the way — NOT who made them, because whoever can replace the archive can replace
# its .sha256 beside it. Authenticity is the build-provenance attestation: it proves that THIS repository's
# release workflow, run for THE TAG of the version installed (`release.yml@refs/tags/daemon-v<version>`, an
# exact certificate identity) on a GitHub-hosted runner, built exactly these bytes. A build of release.yml
# from any other ref — a pushed branch that edits the workflow and keeps its attest step — is refused.
#
# HOW THE ATTESTATION IS VERIFIED, and why that way (measured 2026-10-03):
#   1. root fetches it ITSELF, unauthenticated, from GitHub's attestation API for the archive's digest. The
#      API answers each attestation by a `bundle_url` only (snappy-compressed JSON); the bundle is fetched and
#      decompressed here (awk over od: POSIX tools, no jq, no Python).
#   2. root runs `gh attestation verify --bundle <that file>` ITSELF, with gh's configuration, cache and home
#      inside this run's temporary folder and no token: a bundle needs no login, so nobody's gh login, config
#      or Sigstore cache — not the person who ran sudo, not root's — has a say in the verdict. gh still fetches
#      Sigstore's trusted root over the network (TUF, from tuf-repo-cdn.sigstore.dev, unauthenticated).
#   3. gh must be 2.56.0 or newer: older releases cannot read today's public-good trusted root (gh 2.49.0 to
#      2.55.0 fail with "unsupported tlog public key type: PKIX_ED25519"), and Ubuntu 24.04's own gh is
#      2.45.0, which has no `gh attestation` at all.
#   4. A machine without such a gh needs no hand-made step (#257): the installer fetches ONE fixed gh release, checks it against the
#      SHA-256 written in this file, uses it for this run only and removes it. Nothing of it stays, and no gh is installed.
# When that is not possible either, the installer stops before it downloads the archive; `--skip-attestation` proceeds
# knowingly, says so loudly, and still checks the .sha256.
#
# `sh`, not `bash`: POSIX only, no eval, every expansion quoted. It needs root and says so; it never calls
# sudo itself.
set -eu
umask 022

readonly REPO="oleksandrdubyna88/wsl_care"
# The release workflow that signs the archives (plan §15 #12, E4.S2). The identity an attestation must carry is
# this workflow AT the release tag (SIGNER_IDENTITY, set once the version is known), matched EXACTLY with
# `--cert-identity`. Never `--signer-workflow`: gh matches that as a PREFIX of the identity, so release.yml run
# from any branch would pass (observed with gh 2.97.0: `--signer-workflow …/deploy` accepted `…/deployment.yml@
# refs/heads/trunk`).
readonly SIGNER_WORKFLOW="$REPO/.github/workflows/release.yml"
# The oldest gh whose `attestation verify --bundle` verifies a public-good attestation today (bisected over the
# gh releases on 2026-10-03: 2.55.0 fails on the trusted root's Ed25519 tlog key, 2.56.0 verifies).
readonly GH_MIN_VERSION="2.56.0"
# The gh this run brings along when the machine has none that can verify (#257), and the SHA-256 of its two archives. The three
# values change together; `gh_<version>_checksums.txt` of that release holds the sums.
readonly GH_OWN_VERSION="2.103.2"
readonly GH_OWN_SHA256_AMD64="62ccf747115ddc61237efffdde66a3c8f70ba249433dc64f70801089b59c59c8"
readonly GH_OWN_SHA256_ARM64="4c3e99a50bd8b181a3fe9d69b25dd978bac768148d88f01507c6b4d1ef61a443"
# The REST API version the attestation request asks for (2022-11-28 answers with a deprecation date).
readonly GITHUB_API_VERSION="2026-03-10"
# Bounds on what an attestation download may be: bundles per archive, compressed and decompressed bytes.
readonly MAX_BUNDLES=10
readonly MAX_BUNDLE_BYTES=1048576
readonly MAX_BUNDLE_JSON_BYTES=4194304

readonly BIN_DIR="/opt/wsl-care/bin"
readonly BIN_PATH="$BIN_DIR/wsl-care"
readonly LINK_PATH="/usr/local/bin/wsl-care"
readonly UNIT_DIR="/etc/systemd/system"
readonly UNITS="wsl-care.service wsl-care.timer wsl-care-events.service wsl-care-act@.service wsl-care-watch.timer wsl-care-watch.service wsl-care-update.service wsl-care-recover.service"
# E14 S2b, #257: the units of the watch and of the automatic update are installed and enabled only when the release ships them. This installer (main) installs the
# NEWEST daemon release, and a release from before the watch has none — it must still install.
readonly OPTIONAL_UNITS="wsl-care-watch.timer wsl-care-watch.service wsl-care-update.service wsl-care-recover.service"
# What an automatic update keeps beside the program, and the file that says one is not finished (src_daemon, UpdateLayout).
readonly UPDATE_FOLDERS="/opt/wsl-care/update /opt/wsl-care/previous"
readonly DROPIN_NAME="50-wsl-care-config.conf"
readonly CONFIG_DIR="/etc/wsl-care"
readonly CONFIG_FILE="$CONFIG_DIR/config.json"
readonly STATE_DIR="/var/lib/wsl-care"
readonly UPDATE_MARKER="$STATE_DIR/update-pending.json"
# Held by the daemon while it updates itself, and by this script while it replaces or removes the same files.
readonly UPDATE_LOCK="/run/wsl-care-update.lock"
readonly LOG_DIR="/var/log/wsl-care"
readonly LOCK_FILE="/run/wsl-care.lock"
readonly WSL_CONF="/etc/wsl.conf"
readonly SYSSTAT_DEFAULT="/etc/default/sysstat"

# Every path this script WRITES or READS as a file sits under this prefix. Empty — the real machine — unless
# a test sets it: the installer's tests run it over a temporary tree with fake systemctl / apt-get / gh / curl
# on PATH, and the prefix is what keeps /etc, /opt and /usr/local untouched there.
ROOT="${WSL_CARE_INSTALL_ROOT:-}"
# How long the final `doctor --json` may take to turn healthy (the follower's first marker, a first sample) — on the WALL clock
# (retro review of PR #8: counting only the sleeps let 120 s stretch to about 50 minutes of 120 s doctor calls).
DOCTOR_SECONDS="${WSL_CARE_INSTALL_DOCTOR_SECONDS:-120}"
# How long an upgrade waits for a live or queued run to end before it refuses (plan §15k #16: 10 minutes).
RUN_WAIT_SECONDS="${WSL_CARE_INSTALL_RUN_WAIT_SECONDS:-600}"
# How often the wait says it is still waiting (coai E6 code round #4), and the escape for an installed binary that cannot answer.
PROGRESS_SECONDS="${WSL_CARE_INSTALL_PROGRESS_SECONDS:-30}"
SKIP_RUN_WAIT="${WSL_CARE_INSTALL_SKIP_RUN_WAIT:-0}"
# How long ONE systemctl call that waits for a systemd job may take (retro review of PR #8, G2): measured on WSL Ubuntu,
# sysstat.service is Type=oneshot with TimeoutStartUSec=infinity and JobTimeoutUSec=infinity, so `enable --now` had no ceiling at
# all. 15 minutes: above a stop's worst case under the configuration's own limits — TimeoutStopSec at most 300 s
# (units.stopTimeoutSeconds), then as long again for the SIGKILL phase.
SYSTEMCTL_SECONDS="${WSL_CARE_INSTALL_SYSTEMCTL_SECONDS:-900}"
# How long ONE `status --json` of the installed binary may take during the upgrade wait (retro review of PR #11, G1: it was a
# bare 30 in the call). Each call also ends at the wait's deadline (see wait_for_runs).
STATUS_SECONDS="${WSL_CARE_INSTALL_STATUS_SECONDS:-30}"
# The largest value any of the ceilings above may be given: a day.
readonly MAX_CEILING_SECONDS=86400

# Every ceiling below ends its command with SIGTERM and, when that is ignored, SIGKILL after a grace (`timeout -k`): a child
# that traps SIGTERM never outlives its ceiling by more than the grace (retro review of PR #8). The first run gets longer to
# record that it was stopped.
readonly KILL_GRACE_SECONDS=10
readonly COLLECT_KILL_GRACE_SECONDS=30
# The installed binary's one full run, the first time (it measures and records; it never cleans).
readonly FIRST_RUN_SECONDS=900
# One `doctor` call at least gets this long, even when the wait's deadline is nearer — the last look at the deadline, and the
# readable report printed beside a refusal.
readonly DOCTOR_CALL_FLOOR_SECONDS=10
# The same for one `status --json` near the upgrade wait's deadline (retro review of PR #11, G3).
readonly STATUS_CALL_FLOOR_SECONDS=5
# One `units dropin`, one gh call, `apt-get update`.
readonly DROPIN_CALL_SECONDS=60
readonly GH_CALL_SECONDS=180
readonly APT_UPDATE_SECONDS=600

export DEBIAN_FRONTEND=noninteractive

WORK=""
# The gh that verifies: the machine's own, or the one this run brings along (GH_FOLDER, when it can not run from WORK).
GH="gh"
GH_FOLDER=""
WAIT_DEADLINE=0
DRY_RUN=0
CHANGED=0

say() { printf 'wsl-care-install: %s\n' "$*"; }
warn() { printf 'wsl-care-install: %s\n' "$*" >&2; }
have() { command -v "$1" >/dev/null 2>&1; }

# Anything typed by a person or read from a download, made safe to print: every byte outside the
# printable set (a newline, an escape sequence) becomes "?".
printable() { printf '%s' "$1" | tr -c '[:print:]' '?'; }

# $1 the step, the rest the reason. Once something was written, the person also learns how to get back.
fail() {
  failed_step=$1
  shift
  printf 'wsl-care-install: FAILED at step "%s": %s\n' "$failed_step" "$*" >&2
  if [ "$CHANGED" = 1 ] && [ "$UNINSTALL" = 1 ]; then
    printf 'wsl-care-install: part of wsl-care is already removed; run the same uninstall again: %s\n' "$(rerun_command)" >&2
  elif [ "$CHANGED" = 1 ]; then
    printf 'wsl-care-install: part of the installation is in place; re-run the installer, or remove it with: sh -s -- --uninstall\n' >&2
  fi
  exit 1
}

# Runs a command that changes the machine, or — under --dry-run — only says it would.
run() {
  if [ "$DRY_RUN" = 1 ]; then
    say "would run: $*"
    return 0
  fi
  CHANGED=1
  "$@"
}

# $1 the step a failure names, the rest systemctl's arguments: a call that WAITS for a systemd job (start, stop, restart,
# daemon-reload), under SYSTEMCTL_SECONDS and the kill grace (retro review of PR #8, G2). A ceiling reached ends only the WAIT:
# the job is PID 1's and may still be running, which the failure says. Under --dry-run it prints the systemctl command alone.
systemctl_job() {
  job_step=$1
  shift
  if [ "$DRY_RUN" = 1 ]; then
    say "would run: systemctl $*"
    return 0
  fi
  CHANGED=1
  job_code=0
  timeout -k "$KILL_GRACE_SECONDS" "$SYSTEMCTL_SECONDS" systemctl "$@" || job_code=$?
  case "$job_code" in
    0) return 0 ;;
    124 | 137) fail "$job_step" "systemctl $* did not finish within ${SYSTEMCTL_SECONDS}s (WSL_CARE_INSTALL_SYSTEMCTL_SECONDS); the systemd job may still be running — see: systemctl list-jobs" ;;
    *) fail "$job_step" "systemctl $* failed (exit $job_code)" ;;
  esac
}

cleanup() {
  if [ -n "$WORK" ] && [ -d "$WORK" ]; then
    rm -rf -- "$WORK"
  fi
  if [ -n "$GH_FOLDER" ] && [ -d "$GH_FOLDER" ]; then
    rm -rf -- "$GH_FOLDER"
  fi
}
trap cleanup EXIT
trap 'cleanup; exit 130' INT
trap 'cleanup; exit 143' TERM

usage() {
  cat <<'EOF'
Install wsl-care into this WSL distro or this Linux server (run as root).

  curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- [options]

  --version <x.y.z>           install this daemon release instead of the newest daemon-v* release
  --skip-attestation          do not verify the build-provenance attestation (no `gh` needed — otherwise
                              the machine's gh, or one fetched for this check); printed loudly — the .sha256 integrity check
                              still applies
  --set-default-user <name>   add `[user] default=<name>` to /etc/wsl.conf, only when it names no default
                              user yet — the user wsl-care's per-user cleanups act for (WSL also logs in
                              as that user from the next distro start)
  --distro-name <name>        (WSL only) this distro's WSL name: the first full run records it, so the timer's runs find
                              this distro's own virtual disk. Pass "$WSL_DISTRO_NAME" — your shell expands it
                              before sudo, which drops the variable. WSL's rule: a letter or digit, then up to
                              63 letters, digits, '.', '_' or '-'; any other name is refused. An empty value
                              records nothing (and says so)
  --dry-run                   print every step and change nothing (downloads and verifies into a temporary
                              folder that is removed); root is not needed
  --uninstall                 stop and remove the units, the binary and its link; KEEP the history
                              (/var/lib/wsl-care), the run logs (/var/log/wsl-care) and the machine
                              configuration (/etc/wsl-care)
  --purge                     with --uninstall: remove those three as well — only while no wsl-care run holds
                              the run lock (/run/wsl-care.lock); a run started by hand refuses the purge, and
                              nothing of the state is removed (needs flock, from util-linux)
  -h, --help                  this text

Ceilings, from the environment (whole seconds; a malformed value is refused before anything runs):
  WSL_CARE_INSTALL_SYSTEMCTL_SECONDS  each systemctl call that waits for a systemd job (default 900)
  WSL_CARE_INSTALL_DOCTOR_SECONDS     how long the final health check may take to turn healthy (default 120)
  WSL_CARE_INSTALL_RUN_WAIT_SECONDS   how long an upgrade waits for a run in flight to end (default 600)
  WSL_CARE_INSTALL_PROGRESS_SECONDS   how often that wait says it is still waiting (default 30)
  WSL_CARE_INSTALL_STATUS_SECONDS     one status question to the installed binary during that wait (default 30)
EOF
}

usage_fail() {
  printf 'wsl-care-install: %s (see --help)\n' "$1" >&2
  exit 2
}

# --- arguments -----------------------------------------------------------------------------------
VERSION=""
SKIP_ATTESTATION=0
UNINSTALL=0
PURGE=0
DEFAULT_USER=""
DISTRO_NAME=""
DISTRO_NAME_GIVEN=0
# The arguments as the re-run line prints them. An empty argument is shown as '': "$*" would drop it, and a pasted
# `--distro-name` without its (empty) value is a usage error (E15.S2b own review).
ARGS_SHOWN=""
for arg in "$@"; do
  case "$arg" in
    '') ARGS_SHOWN="$ARGS_SHOWN ''" ;;
    *) ARGS_SHOWN="$ARGS_SHOWN $(printable "$arg")" ;;
  esac
done
ARGS_SHOWN=${ARGS_SHOWN# }

while [ $# -gt 0 ]; do
  case "$1" in
    --version)
      [ $# -ge 2 ] || usage_fail "--version needs a value"
      VERSION=$2
      shift 2
      ;;
    --skip-attestation) SKIP_ATTESTATION=1; shift ;;
    --uninstall) UNINSTALL=1; shift ;;
    --purge) PURGE=1; shift ;;
    --set-default-user)
      [ $# -ge 2 ] || usage_fail "--set-default-user needs a user name"
      DEFAULT_USER=$2
      shift 2
      ;;
    --distro-name)
      # An EMPTY operand is a value (the one-liner run outside WSL, where "$WSL_DISTRO_NAME" expands to nothing); NO operand is not.
      [ $# -ge 2 ] || usage_fail "--distro-name needs a value (pass \"\$WSL_DISTRO_NAME\"; an empty one records no name)"
      DISTRO_NAME=$2
      DISTRO_NAME_GIVEN=1
      shift 2
      ;;
    --dry-run) DRY_RUN=1; shift ;;
    -h | --help) usage; exit 0 ;;
    *) usage_fail "unknown argument: $(printable "$1")" ;;
  esac
done

# $1 a value, $2 an extended regular expression it must match whole. The `case` first refuses any byte
# outside the safe set — a newline included — so grep sees exactly one line.
matches() {
  case "$1" in
    '' | *[!0-9A-Za-z._-]*) return 1 ;;
  esac
  printf '%s\n' "$1" | grep -Eq "$2"
}

readonly VERSION_PATTERN='^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$'
readonly USER_PATTERN='^[a-z_][a-z0-9_-]{0,31}$'
# WSL's rule for a distribution name — the SAME body as the daemon's DistroIdentity.NamePatternText and the extension's DISTRO_NAME,
# held equal by ArchitectureTests.The_installer_and_the_daemon_share_one_distro_name_rule (E15.S2b).
readonly DISTRO_NAME_PATTERN='^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$'

if [ "$PURGE" = 1 ] && [ "$UNINSTALL" = 0 ]; then
  usage_fail "--purge goes with --uninstall"
fi
if [ "$UNINSTALL" = 1 ] && { [ -n "$VERSION" ] || [ "$SKIP_ATTESTATION" = 1 ] || [ -n "$DEFAULT_USER" ] || [ "$DISTRO_NAME_GIVEN" = 1 ]; }; then
  usage_fail "--uninstall takes only --purge and --dry-run"
fi
if [ -n "$DISTRO_NAME" ] && ! matches "$DISTRO_NAME" "$DISTRO_NAME_PATTERN"; then
  usage_fail "--distro-name takes a WSL distribution name: a letter or digit, then up to 63 letters, digits, '.', '_' or '-' (got \"$(printable "$DISTRO_NAME")\")"
fi
if [ -n "$VERSION" ] && ! matches "$VERSION" "$VERSION_PATTERN"; then
  usage_fail "--version must look like 1.2.3 (got \"$(printable "$VERSION")\")"
fi
if [ -n "$DEFAULT_USER" ] && ! matches "$DEFAULT_USER" "$USER_PATTERN"; then
  usage_fail "--set-default-user takes a Linux user name (got \"$(printable "$DEFAULT_USER")\")"
fi
case "$ROOT" in
  '') ;;
  /*[!A-Za-z0-9._/-]* | *..*) usage_fail "WSL_CARE_INSTALL_ROOT must be a plain absolute path" ;;
  /*) say "every file goes under $ROOT (WSL_CARE_INSTALL_ROOT) — a test prefix, not this machine" ;;
  *) usage_fail "WSL_CARE_INSTALL_ROOT must be an absolute path" ;;
esac
# $1 a variable's name, $2 its value, $3 the least value it may take: a whole number of seconds from $3 to MAX_CEILING_SECONDS,
# written without a leading zero (shell arithmetic would read 010 as octal) — or a usage refusal naming the variable, before
# anything runs (retro review of PR #8, O5: a RUN_WAIT that is not a number made the wait's `-ge` an error inside `if`, false
# for ever, so an upgrade waited without end).
seconds_or_refuse() {
  case "$2" in
    '' | *[!0-9]* | 0?*) usage_fail "$1 must be a whole number of seconds (got \"$(printable "$2")\")" ;;
  esac
  if [ "${#2}" -gt "${#MAX_CEILING_SECONDS}" ] || [ "$2" -lt "$3" ] || [ "$2" -gt "$MAX_CEILING_SECONDS" ]; then
    usage_fail "$1 must be from $3 to $MAX_CEILING_SECONDS seconds (got $2)"
  fi
}
seconds_or_refuse WSL_CARE_INSTALL_DOCTOR_SECONDS "$DOCTOR_SECONDS" 0
seconds_or_refuse WSL_CARE_INSTALL_RUN_WAIT_SECONDS "$RUN_WAIT_SECONDS" 0
seconds_or_refuse WSL_CARE_INSTALL_PROGRESS_SECONDS "$PROGRESS_SECONDS" 1
# 0 is refused for these two: `timeout 0` means NO ceiling.
seconds_or_refuse WSL_CARE_INSTALL_SYSTEMCTL_SECONDS "$SYSTEMCTL_SECONDS" 1
seconds_or_refuse WSL_CARE_INSTALL_STATUS_SECONDS "$STATUS_SECONDS" 1

# --- reading this machine --------------------------------------------------------------------------

# The `default` key of the [user] section of /etc/wsl.conf, read the way the daemon reads it
# (WslCare.Core TargetUserDiscovery.DefaultUser; a test runs both over the same files): trimmed lines, `#` and `;`
# comments, section names and keys case-insensitive, the value trimmed of spaces and quotes, the FIRST
# `default` of the section wins. Empty when there is none.
wsl_conf_default() {
  [ -f "$ROOT$WSL_CONF" ] || return 0
  awk '
    { sub(/\r$/, ""); line = $0; gsub(/^[ \t]+|[ \t]+$/, "", line) }
    line ~ /^\[.*\]$/ { section = tolower(substr(line, 2, length(line) - 2)); gsub(/^[ \t]+|[ \t]+$/, "", section); next }
    line ~ /^[#;]/ { next }
    {
      eq = index(line, "=")
      if (eq <= 1 || section != "user") next
      key = tolower(substr(line, 1, eq - 1)); gsub(/^[ \t]+|[ \t]+$/, "", key)
      if (key != "default") next
      value = substr(line, eq + 1); gsub(/^[ \t]+|[ \t]+$/, "", value); gsub(/^["\047]+|["\047]+$/, "", value)
      print value
      exit
    }
  ' "$ROOT$WSL_CONF"
}

# Whether this is WSL, by the rule of the daemon (HostKinds.Of): a kernel release that can not be read counts as WSL.
on_wsl() {
  release=$(cat "$ROOT/proc/sys/kernel/osrelease" 2> /dev/null) || return 0
  case "$release" in
    '' | *[Mm][Ii][Cc][Rr][Oo][Ss][Oo][Ff][Tt]*) return 0 ;;
    *) return 1 ;;
  esac
}

# Whether /etc/wsl.conf has a [user] section at all.
wsl_conf_has_user_section() {
  [ -f "$ROOT$WSL_CONF" ] || return 1
  awk '
    { sub(/\r$/, ""); line = $0; gsub(/^[ \t]+|[ \t]+$/, "", line) }
    line ~ /^\[.*\]$/ { s = tolower(substr(line, 2, length(line) - 2)); gsub(/^[ \t]+|[ \t]+$/, "", s); if (s == "user") { found = 1; exit } }
    END { exit found ? 0 : 1 }
  ' "$ROOT$WSL_CONF"
}

user_exists() {
  [ -f "$ROOT/etc/passwd" ] && awk -F: -v u="$1" '$1 == u { found = 1 } END { exit found ? 0 : 1 }' "$ROOT/etc/passwd"
}

sysstat_enabled() {
  [ -f "$ROOT$SYSSTAT_DEFAULT" ] && grep -Eq '^ENABLED="?true"?[[:space:]]*$' "$ROOT$SYSSTAT_DEFAULT"
}

# $1 url, $2 destination file, $3 ceiling in seconds, then any extra curl arguments (request headers). HTTPS
# only, redirects included (a release asset redirects to GitHub's object store); a ceiling on every transfer.
fetch() {
  url=$1
  out=$2
  ceiling=$3
  shift 3
  curl --url "$url" --fail --silent --show-error --location --proto '=https' --proto-redir '=https' \
    --tlsv1.2 --retry 3 --connect-timeout 15 --max-time "$ceiling" --output "$out" "$@"
}

# $1 >= $2, both x.y.z — numerically, field by field.
version_at_least() {
  case "$1" in '' | *[!0-9.]*) return 1 ;; esac
  [ "$(printf '%s\n%s\n' "$2" "$1" | sort -t. -k1,1n -k2,2n -k3,3n | head -n 1)" = "$2" ]
}

# Runs gh as THIS process (root, or the dry-run's user) with its configuration, cache, data, state and home inside
# this run's temporary folder and every token variable removed: nobody's login, config or Sigstore cache takes part
# in the verdict. A ceiling on every call.
gh_isolated() {
  (
    unset GH_TOKEN GITHUB_TOKEN GH_ENTERPRISE_TOKEN GITHUB_ENTERPRISE_TOKEN GH_HOST GH_REPO
    HOME="$WORK/gh/home"
    GH_CONFIG_DIR="$WORK/gh/config"
    XDG_CONFIG_HOME="$WORK/gh/config"
    XDG_CACHE_HOME="$WORK/gh/cache"
    XDG_DATA_HOME="$WORK/gh/data"
    XDG_STATE_HOME="$WORK/gh/state"
    GH_NO_UPDATE_NOTIFIER=1
    GH_PROMPT_DISABLED=1
    export HOME GH_CONFIG_DIR XDG_CONFIG_HOME XDG_CACHE_HOME XDG_DATA_HOME XDG_STATE_HOME GH_NO_UPDATE_NOTIFIER GH_PROMPT_DISABLED
    exec timeout -k "$KILL_GRACE_SECONDS" "$GH_CALL_SECONDS" "$GH" "$@"
  )
}

# $1 a file in snappy's raw block format (what GitHub serves an attestation bundle as: a varint length, then
# literal and copy elements), $2 where the decompressed bytes go. awk over `od`, POSIX tools only; LC_ALL=C so
# every awk writes each value as ONE byte (mawk and gawk alike — a bundle holds bytes above 127). Refuses a stream
# that ends early, a copy that reaches before the output's start, a length that does not match, a NUL byte, and a
# declared length above MAX_BUNDLE_JSON_BYTES. A wrong decoding cannot pass anything: gh verifies what comes out.
unsnappy() {
  od -An -v -tu1 "$1" | LC_ALL=C awk -v max="$MAX_BUNDLE_JSON_BYTES" '
    function bad(why) { printf "snappy: %s\n", why > "/dev/stderr"; failed = 1; exit 1 }
    function need(count) { if (p + count > n) bad("the stream ends inside an element") }
    { for (i = 1; i <= NF; i++) b[n++] = $i + 0 }
    END {
      if (failed) exit 1
      len = 0; mul = 1
      do {
        need(1); c = b[p++]; len += (c % 128) * mul; mul *= 128
        if (mul > 34359738368) bad("the length does not end")
      } while (c >= 128)
      if (len > max) bad("the declared length " len " is above " max " bytes")
      o = 0
      while (p < n) {
        tag = b[p++]; kind = tag % 4
        if (kind == 0) {
          l = int(tag / 4)
          if (l >= 60) { k = l - 59; need(k); l = 0; m = 1; for (j = 0; j < k; j++) { l += b[p++] * m; m *= 256 } }
          l++
          need(l)
          if (o + l > len) bad("a literal runs past the declared length")
          for (j = 0; j < l; j++) out[o++] = b[p++]
          continue
        }
        if (kind == 1) { need(1); l = int(tag / 4) % 8 + 4; off = int(tag / 32) * 256 + b[p++] }
        else if (kind == 2) { need(2); l = int(tag / 4) + 1; off = b[p] + b[p + 1] * 256; p += 2 }
        else { need(4); l = int(tag / 4) + 1; off = b[p] + b[p + 1] * 256 + b[p + 2] * 65536 + b[p + 3] * 16777216; p += 4 }
        if (off < 1 || off > o) bad("a copy reaches before the start of the output")
        if (o + l > len) bad("a copy runs past the declared length")
        for (j = 0; j < l; j++) { out[o] = out[o - off]; o++ }
      }
      if (o != len) bad("the stream holds " o " bytes, its header says " len)
      for (j = 0; j < o; j++) {
        if (out[j] == 0) bad("a NUL byte - not a JSON bundle")
        printf "%c", out[j]
      }
    }' > "$2"
}

# --- preflight, shared -------------------------------------------------------------------------------

# The command that starts THIS installer again: from the ref it is pinned to — the tag of --version, spelt
# refs/tags/daemon-v<version> so no branch of that name can be served instead; main when no version was given — with
# the arguments it was given (printable) plus $1, when there is one. Every "re-run" line this script prints is this one.
rerun_command() {
  if [ -n "$VERSION" ]; then
    rerun_ref="refs/tags/daemon-v$VERSION"
  else
    rerun_ref="main"
  fi
  rerun_args="$ARGS_SHOWN${1:+ $1}"
  printf 'curl -fsSL https://raw.githubusercontent.com/%s/%s/install.sh | sudo sh -s -- %s' "$REPO" "$rerun_ref" "${rerun_args# }"
}

preflight_common() {
  os=$(uname -s)
  [ "$os" = Linux ] || fail preflight "this installs into Linux (a WSL distro or a server); this is $(printable "$os")"
  if [ "$DRY_RUN" = 1 ]; then
    say "dry run: nothing will be changed, and root is not needed for it"
  elif [ "$(id -u)" != 0 ]; then
    fail preflight "run it as root — it installs units and packages. It never calls sudo itself; re-run:
  $(rerun_command)"
  fi
  # sd_booted(3): systemd is PID 1 exactly when this directory exists.
  [ -d "$ROOT/run/systemd/system" ] || fail preflight "systemd is not running here, and wsl-care needs it. In WSL, add
  [boot]
  systemd=true
to /etc/wsl.conf yourself, restart the distro from Windows (wsl --terminate <distro>), and run this again."
  for tool in systemctl awk sed grep tr; do
    have "$tool" || fail preflight "$tool is not installed"
  done
}

# Whether the release being installed ships <unit>: every unit but an OPTIONAL one always does (unpack checks them).
shipped() {
  case " $OPTIONAL_UNITS " in
    *" $1 "*) [ -f "$SRC/systemd/$1" ] ;;
    *) return 0 ;;
  esac
}

# Ends the update unit, which puts back what it replaced, and keeps every other update away until this script ends: two
# installations never write the same files. $1 is the step that asks.
stop_update() {
  if [ -f "$ROOT$UNIT_DIR/wsl-care-update.service" ]; then systemctl_job "$1" stop wsl-care-update.service; fi
  if [ "$DRY_RUN" = 1 ] || ! have flock; then return 0; fi
  exec 8> "$ROOT$UPDATE_LOCK"
  flock -n 8 || fail "$1" "\`wsl-care update\` is running (it holds $UPDATE_LOCK); run this again when it has ended"
}

# The watch timer's name — or $1 when given — when the release ships it; nothing otherwise (E14 S2b).
watch_timer() {
  if shipped wsl-care-watch.timer; then printf '%s' "${1:-wsl-care-watch.timer}"; fi
}

# A unit this release does not ship (E14 S2b, own code review): an older release installed over one with the watch — its binary
# has no `watch` verb, so a watch unit left in place would fail every few minutes. The timer is disabled first (UNITS lists it
# before its service), then the service stopped; the unit file and its drop-in go. Nothing when the unit is not there.
retire() {
  if [ ! -f "$ROOT$UNIT_DIR/$1" ]; then
    say "this release ships no $1: not installed"
    return 0
  fi
  case "$1" in
    *.timer) systemctl_job install-units disable --now "$1" ;;
    *) systemctl_job install-units stop "$1" ;;
  esac
  run rm -f -- "$ROOT$UNIT_DIR/$1" || fail install-units "could not remove $UNIT_DIR/$1"
  if [ -f "$ROOT$UNIT_DIR/$1.d/$DROPIN_NAME" ]; then
    run rm -f -- "$ROOT$UNIT_DIR/$1.d/$DROPIN_NAME" || fail install-units "could not remove $UNIT_DIR/$1.d/$DROPIN_NAME"
  fi
  if [ -d "$ROOT$UNIT_DIR/$1.d" ] && [ -z "$(ls -A "$ROOT$UNIT_DIR/$1.d")" ]; then run rmdir -- "$ROOT$UNIT_DIR/$1.d"; fi
  say "removed $UNIT_DIR/$1: this release does not ship it, and its binary does not know it"
}

# --- uninstall -----------------------------------------------------------------------------------------
uninstall() {
  preflight_common
  if [ "$PURGE" = 1 ]; then
    have flock || fail preflight "flock (from util-linux) is not installed: --purge removes the state only while it holds the run lock $LOCK_FILE; nothing was changed"
  fi
  say "uninstalling wsl-care"
  enabled=""
  for unit in wsl-care.timer wsl-care-watch.timer wsl-care-events.service wsl-care-recover.service; do
    if [ -f "$ROOT$UNIT_DIR/$unit" ]; then enabled="$enabled $unit"; fi
  done
  if [ -n "$enabled" ]; then
    # shellcheck disable=SC2086 # a list of fixed unit names, split on purpose
    systemctl_job units disable --now $enabled
  fi
  if [ -f "$ROOT$UNIT_DIR/wsl-care.service" ]; then
    systemctl_job units stop wsl-care.service
  fi
  if [ -f "$ROOT$UNIT_DIR/wsl-care-watch.service" ]; then
    systemctl_job units stop wsl-care-watch.service
  fi
  stop_update units
  if [ -f "$ROOT$UNIT_DIR/wsl-care-act@.service" ]; then
    # Every detached run still loaded (E6.S1): its unit file is about to go. systemctl matches the pattern against loaded
    # units only, so none loaded is no error. Quoted: the pattern is systemctl's, never the shell's.
    systemctl_job units stop 'wsl-care-act@*.service'
  fi
  for unit in $UNITS; do
    if [ -f "$ROOT$UNIT_DIR/$unit" ]; then run rm -f -- "$ROOT$UNIT_DIR/$unit"; fi
    if [ -f "$ROOT$UNIT_DIR/$unit.d/$DROPIN_NAME" ]; then run rm -f -- "$ROOT$UNIT_DIR/$unit.d/$DROPIN_NAME"; fi
    if [ -d "$ROOT$UNIT_DIR/$unit.d" ] && [ -z "$(ls -A "$ROOT$UNIT_DIR/$unit.d")" ]; then run rmdir -- "$ROOT$UNIT_DIR/$unit.d"; fi
  done
  systemctl_job units daemon-reload

  if [ -h "$ROOT$LINK_PATH" ] && [ "$(readlink "$ROOT$LINK_PATH")" = "$BIN_PATH" ]; then
    run rm -f -- "$ROOT$LINK_PATH"
  elif [ -e "$ROOT$LINK_PATH" ] || [ -h "$ROOT$LINK_PATH" ]; then
    warn "left $LINK_PATH alone: it is not the link this installer makes"
  fi
  if [ -e "$ROOT$BIN_PATH" ]; then run rm -f -- "$ROOT$BIN_PATH"; fi
  # A .new an interrupted install left beside it (E6.S1 review).
  if [ -e "$ROOT$BIN_PATH.new" ] || [ -h "$ROOT$BIN_PATH.new" ]; then run rm -f -- "$ROOT$BIN_PATH.new"; fi
  for dir in $UPDATE_FOLDERS; do
    if [ -d "$ROOT$dir" ]; then run rm -rf -- "$ROOT$dir"; fi
  done
  for dir in "$BIN_DIR" /opt/wsl-care; do
    if [ -d "$ROOT$dir" ] && [ -z "$(ls -A "$ROOT$dir")" ]; then run rmdir -- "$ROOT$dir"; fi
  done

  if [ "$PURGE" = 1 ]; then
    purge_state
  else
    say "kept: $STATE_DIR (history, run details, container starts), $LOG_DIR (run logs),"
    say "      $CONFIG_DIR (machine configuration) — --uninstall --purge removes them"
  fi
  say "never removed: sysstat and atop (other tools may use them), /etc/wsl.conf, every user's ~/.config/wsl-care"

  if [ "$DRY_RUN" = 1 ]; then
    say "dry run: nothing was changed"
    return 0
  fi
  for unit in $UNITS; do
    [ ! -e "$ROOT$UNIT_DIR/$unit" ] || fail "verify: units removed" "$UNIT_DIR/$unit is still there"
  done
  if systemctl is-active --quiet wsl-care.timer; then
    fail "verify: timer stopped" "wsl-care.timer is still active"
  fi
  [ ! -e "$ROOT$BIN_PATH" ] || fail "verify: binary removed" "$BIN_PATH is still there"
  say "uninstalled"
}

# --purge (retro review of PR #8, G1): the state goes only while THIS script holds the run lock. The daemon's RunLock is flock(2)
# on $LOCK_FILE (.NET's FileShare.None), so a run started by hand — `sudo wsl-care collect` in a terminal — that still holds it is
# never left writing into folders being removed: the purge refuses, and nothing of the state goes. By now the units are stopped
# and the binary is gone, so no new run can start; the lock file itself is removed LAST, inside the locked section — with no
# binary left, nothing can open and lock a new file at that path in between.
purge_state() {
  say "--purge: removing exactly these:"
  say "  $STATE_DIR   (history.jsonl, run details, container starts, volume-seen.json, running.json)"
  say "  $LOG_DIR   (the run logs)"
  say "  $CONFIG_DIR   (the machine configuration layer)"
  say "  $LOCK_FILE   (the run lock)"
  if [ "$DRY_RUN" = 1 ]; then
    say "would take the run lock first: flock -n $LOCK_FILE (a wsl-care run holding it refuses the purge)"
    purge_paths
    return 0
  fi
  # `true`, a regular builtin: a redirection it cannot make fails the command, never the shell — so the refusal is ours.
  true >> "$ROOT$LOCK_FILE" || fail purge "could not open the run lock $LOCK_FILE; nothing of the state was removed"
  exec 9>> "$ROOT$LOCK_FILE"
  lock_code=0
  flock -n -E 75 9 || lock_code=$?
  case "$lock_code" in
    0) ;;
    75) fail purge "a wsl-care run holds the run lock $LOCK_FILE (one started by hand, such as sudo wsl-care collect, is still going), so nothing of the state was removed; run --uninstall --purge again when it ends" ;;
    *) fail purge "flock -n $LOCK_FILE failed (exit $lock_code); nothing of the state was removed" ;;
  esac
  purge_paths
  exec 9>&-
}

# The three folders, then the run lock itself — LAST (see purge_state).
purge_paths() {
  for dir in "$STATE_DIR" "$LOG_DIR" "$CONFIG_DIR"; do
    if [ -e "$ROOT$dir" ]; then run rm -rf -- "$ROOT$dir"; fi
  done
  if [ -e "$ROOT$LOCK_FILE" ]; then run rm -f -- "$ROOT$LOCK_FILE"; fi
}

# --- install ---------------------------------------------------------------------------------------

install_preflight() {
  preflight_common
  [ -z "$DISTRO_NAME" ] || on_wsl || fail preflight "--distro-name is for WSL only, and this is a plain Linux machine: run this again without it"
  case $(uname -m) in
    x86_64 | amd64) RID=linux-x64 ;;
    aarch64 | arm64) RID=linux-arm64 ;;
    *) fail preflight "unsupported architecture $(printable "$(uname -m)"): releases exist for x86_64 and aarch64" ;;
  esac
  for tool in curl sha256sum tar gzip install ln mktemp timeout cut; do
    have "$tool" || fail preflight "$tool is not installed"
  done
  if ! have sar || ! have atop || ! sysstat_enabled; then
    for tool in apt-get debconf-set-selections dpkg-reconfigure; do
      have "$tool" || fail preflight "$tool is not installed, and sysstat / atop need installing or switching on"
    done
  fi
  for tool in od sort head tail wc; do
    have "$tool" || fail preflight "$tool is not installed"
  done
  if [ -e "$ROOT$LINK_PATH" ] || [ -h "$ROOT$LINK_PATH" ]; then
    if [ ! -h "$ROOT$LINK_PATH" ] || [ "$(readlink "$ROOT$LINK_PATH")" != "$BIN_PATH" ]; then
      fail preflight "$LINK_PATH exists and is not this installer's link to $BIN_PATH — remove it yourself, then run this again"
    fi
  fi
  wsl_conf_preflight
}

# Decides what happens to /etc/wsl.conf BEFORE anything is installed, so a request that cannot be honoured
# refuses with nothing changed. WSL_CONF_ACTION: keep | write | advise.
wsl_conf_preflight() {
  CURRENT_DEFAULT=$(wsl_conf_default)
  if [ -n "$CURRENT_DEFAULT" ]; then
    WSL_CONF_ACTION="keep"
  elif [ -z "$DEFAULT_USER" ]; then
    WSL_CONF_ACTION="advise"
  else
    user_exists "$DEFAULT_USER" || fail preflight "--set-default-user: there is no user \"$DEFAULT_USER\" in /etc/passwd"
    [ ! -h "$ROOT$WSL_CONF" ] || fail preflight "$WSL_CONF is a symbolic link; it is never rewritten — add [user] default=$DEFAULT_USER yourself"
    if wsl_conf_has_user_section; then
      fail preflight "$WSL_CONF has a [user] section without default= — add default=$DEFAULT_USER to it yourself; an existing section is never rewritten"
    fi
    WSL_CONF_ACTION="write"
  fi
}

# What is left when no gh can verify, said once for every refusal below. The skip line is the LAST resort and names the SAME
# installer and release this run was started with (E5 code round, security #3): an install pinned with --version — what the
# extension's *Install daemon* types — is never pointed at main's installer and the newest daemon, unverified.
gh_advice() {
  printf '%s' "Nothing was installed. Run this again when the network answers, or install gh $GH_MIN_VERSION or newer from GitHub's
apt repository (https://cli.github.com/packages; the steps: https://github.com/cli/cli/blob/trunk/docs/install_linux.md); no gh login is needed.
LAST RESORT, knowingly WITHOUT the attestation (the .sha256 integrity check still applies) — the same installer and
release you started, with --skip-attestation added:
  $(rerun_command --skip-attestation)"
}

# Whether $GH can verify a bundle against today's trusted root, with the flags the verification uses. Its version alone is not
# enough (gh 2.49 to 2.55 have the command and cannot verify), nor is the command's presence alone (Ubuntu's 2.45.0 lacks it):
# both are asked. GH_WHY says why not.
gh_can_verify() {
  if ! have "$GH"; then
    GH_WHY="the GitHub CLI (gh) is not installed"
    return 1
  fi
  gh_version=$(gh_isolated --version 2>/dev/null | sed -n '1s/^gh version \([0-9][0-9]*\.[0-9][0-9]*\.[0-9][0-9]*\).*/\1/p') || gh_version=""
  if ! version_at_least "$gh_version" "$GH_MIN_VERSION"; then
    GH_WHY="gh ${gh_version:-of an unknown version} is older than $GH_MIN_VERSION, the oldest that verifies a release attestation today"
    return 1
  fi
  if ! gh_help=$(gh_isolated attestation verify --help 2>&1); then
    GH_WHY="this gh ($gh_version) has no working \`gh attestation verify\`"
    return 1
  fi
  for flag in --bundle --cert-identity --deny-self-hosted-runners --repo; do
    case "$gh_help" in
      *"$flag "*) ;;
      *) GH_WHY="this gh ($gh_version) offers no $flag for \`gh attestation verify\`"; return 1 ;;
    esac
  done
}

# BEFORE the archive is downloaded: a gh that can verify it — the machine's own, or the fixed release this run brings along.
gh_preflight() {
  [ "$SKIP_ATTESTATION" = 0 ] || return 0
  mkdir -m 0700 "$WORK/gh" "$WORK/gh/home" "$WORK/gh/config" "$WORK/gh/cache" "$WORK/gh/data" "$WORK/gh/state"
  gh_can_verify && return 0
  say "$GH_WHY: using gh $GH_OWN_VERSION for this run only"
  bring_gh
  gh_can_verify || fail preflight "$GH_WHY. $(gh_advice)"
}

# The fixed gh release into this run's temporary folder. Its bytes are checked against the sum in THIS file before anything reads
# them, and only the program is taken out of the archive. A /tmp mounted noexec can not start it: then it goes beside the
# installation, into a folder that is removed with this run too. A dry run changes nothing there and says what is missing.
bring_gh() {
  case "$RID" in
    linux-x64) gh_name="gh_${GH_OWN_VERSION}_linux_amd64"; gh_sum=$GH_OWN_SHA256_AMD64 ;;
    *) gh_name="gh_${GH_OWN_VERSION}_linux_arm64"; gh_sum=$GH_OWN_SHA256_ARM64 ;;
  esac
  gh_url="https://github.com/cli/cli/releases/download/v$GH_OWN_VERSION/$gh_name.tar.gz"
  fetch "$gh_url" "$WORK/gh/gh.tar.gz" 300 || fail preflight "could not download $gh_url. $(gh_advice)"
  gh_actual=$(sha256sum "$WORK/gh/gh.tar.gz" | cut -d' ' -f1)
  [ "$gh_actual" = "$gh_sum" ] || fail preflight "$gh_name.tar.gz is not the file this installer knows, so it is not used.
  expected $gh_sum
  actual   $gh_actual
$(gh_advice)"
  mkdir -m 0700 "$WORK/gh/bin"
  tar -xzOf "$WORK/gh/gh.tar.gz" "$gh_name/bin/gh" > "$WORK/gh/bin/gh" || fail preflight "$gh_name.tar.gz holds no $gh_name/bin/gh. $(gh_advice)"
  chmod 0700 "$WORK/gh/bin/gh"
  GH="$WORK/gh/bin/gh"
  if gh_isolated --version >/dev/null 2>&1; then
    return 0
  fi
  if [ "$DRY_RUN" = 1 ]; then
    fail preflight "gh can not start from ${TMPDIR:-/tmp} (mounted noexec?). A real run would start it from a folder in /opt; for a dry run set TMPDIR to a folder that may start programs"
  fi
  GH_FOLDER=$(mktemp -d "$ROOT/opt/wsl-care-gh.XXXXXX") || fail preflight "gh can not run from ${TMPDIR:-/tmp} and no folder could be made in /opt. $(gh_advice)"
  mv "$GH" "$GH_FOLDER/gh" || fail preflight "could not move gh to $GH_FOLDER. $(gh_advice)"
  GH="$GH_FOLDER/gh"
}

resolve_version() {
  if [ -n "$VERSION" ]; then
    return 0
  fi
  # The newest `daemon-v*` release, NOT releases/latest: this repository releases the daemon and the
  # VS Code extension, and "latest" is usually the extension's .vsix. Read WITHOUT jq and without trusting the
  # answer's layout: JSON holds no raw newline inside a string, so the answer is joined into one line and every
  # `"tag_name": "daemon-v<x.y.z>"` is taken from it (a pre-release such as -rc.1 does not match), then the HIGHEST
  # version wins, compared number by number — not the first one listed, and not one line of pretty-printed output.
  api="https://api.github.com/repos/$REPO/releases?per_page=100"
  fetch "$api" "$WORK/releases.json" 60 || fail resolve-release "could not read $api"
  tr -d '\r\n' < "$WORK/releases.json" | grep -o '"tag_name"[[:space:]]*:[[:space:]]*"daemon-v[0-9][0-9.]*"' \
    | sed 's/.*"daemon-v\([0-9.]*\)"$/\1/' | grep -E '^[0-9]+\.[0-9]+\.[0-9]+$' \
    | sort -t. -k1,1n -k2,2n -k3,3n | tail -n 1 > "$WORK/daemon-version" || true
  candidate=$(cat "$WORK/daemon-version")
  if [ -n "$candidate" ] && matches "$candidate" "$VERSION_PATTERN"; then
    VERSION=$candidate
    return 0
  fi
  fail resolve-release "no daemon-v* release found at $api — pass --version <x.y.z>"
}

download_and_verify() {
  NAME="wsl-care-$VERSION-$RID"
  ARCHIVE="$NAME.tar.gz"
  base="https://github.com/$REPO/releases/download/daemon-v$VERSION"
  say "release daemon-v$VERSION, $RID: $ARCHIVE"
  fetch "$base/$ARCHIVE" "$WORK/$ARCHIVE" 600 || fail download "could not download $base/$ARCHIVE"
  fetch "$base/$ARCHIVE.sha256" "$WORK/$ARCHIVE.sha256" 60 \
    || fail download "could not download $base/$ARCHIVE.sha256 — without it the archive cannot be checked, so nothing is installed"

  expected=$(sed -n '1s/^\([0-9A-Fa-f]\{64\}\)\([[:space:]].*\)\{0,1\}$/\1/p' "$WORK/$ARCHIVE.sha256" | tr 'A-F' 'a-f')
  [ -n "$expected" ] || fail checksum "$ARCHIVE.sha256 does not start with a SHA-256 — nothing is installed"
  actual=$(sha256sum "$WORK/$ARCHIVE" | cut -d' ' -f1)
  [ "$expected" = "$actual" ] || fail checksum "the archive does not match its .sha256 — nothing is installed.
  expected $expected
  actual   $actual"
  say "checksum ok: $actual (integrity: the bytes arrived as published)"

  if [ "$SKIP_ATTESTATION" = 1 ]; then
    {
      echo "=================================================================================="
      echo "wsl-care-install: ATTESTATION NOT VERIFIED (--skip-attestation)."
      echo "  The archive matches its .sha256 — it was not corrupted on the way. That does NOT"
      echo "  prove who built it: whoever can replace the archive can replace its .sha256 too."
      echo "=================================================================================="
    } >&2
  else
    verify_attestation
  fi
}

verify_attestation() {
  SIGNER_IDENTITY="https://github.com/$SIGNER_WORKFLOW@refs/tags/daemon-v$VERSION"
  api="https://api.github.com/repos/$REPO/attestations/sha256:$actual"
  fetch "$api" "$WORK/attestations.json" 60 --header 'Accept: application/vnd.github+json' --header "X-GitHub-Api-Version: $GITHUB_API_VERSION" \
    || fail attestation "could not read $api — nothing is installed"
  # Every bundle URL of the answer, whatever its whitespace: JSON holds no raw newline inside a string, so the
  # answer is joined into one line first. A JSON encoder may write & as \u0026 and / as \/.
  tr -d '\r\n' < "$WORK/attestations.json" | grep -o '"bundle_url"[[:space:]]*:[[:space:]]*"[^"]*"' \
    | sed -e 's/^"bundle_url"[[:space:]]*:[[:space:]]*"//' -e 's/"$//' -e 's/\\u0026/\&/g' -e 's/\\\//\//g' \
    | head -n "$MAX_BUNDLES" > "$WORK/bundle-urls" || true
  [ -s "$WORK/bundle-urls" ] || fail attestation "GitHub has no attestation for $ARCHIVE (sha256:$actual) — nothing is installed"
  number=0
  while IFS= read -r url; do
    number=$((number + 1))
    if verify_bundle "$url" "$WORK/bundle-$number"; then
      say "attestation ok: built by $SIGNER_IDENTITY on a GitHub-hosted runner (authenticity)"
      return 0
    fi
  done < "$WORK/bundle-urls"
  fail attestation "no attestation of $ARCHIVE was made by $SIGNER_IDENTITY on a GitHub-hosted runner (gh said why above) — nothing is installed"
}

# $1 a bundle URL from the attestation API, $2 the path stem to keep it under. 0 when gh verifies that bundle
# against the pinned identity; anything that stops one bundle (a download, a bad stream, gh's refusal) says why and
# leaves the next bundle its turn.
verify_bundle() {
  case "$1" in
    https://*) ;;
    *) warn "skipped an attestation whose bundle URL is not https: $(printable "$1")"; return 1 ;;
  esac
  if ! fetch "$1" "$2.json.sn" 60 || [ "$(wc -c < "$2.json.sn")" -gt "$MAX_BUNDLE_BYTES" ]; then
    warn "an attestation bundle could not be read (download failed or larger than $MAX_BUNDLE_BYTES bytes)"
    return 1
  fi
  if ! unsnappy "$2.json.sn" "$2.json"; then
    warn "an attestation bundle could not be read (not a snappy stream of a JSON bundle)"
    return 1
  fi
  gh_isolated attestation verify "$WORK/$ARCHIVE" --bundle "$2.json" --repo "$REPO" \
    --cert-identity "$SIGNER_IDENTITY" --deny-self-hosted-runners
}

# The archive must hold exactly regular files and folders under one top folder: no absolute name, no
# "..", no link or device — a link member would let a later member be written through it.
unpack() {
  tar -tzf "$WORK/$ARCHIVE" > "$WORK/members" 2>/dev/null || fail unpack "$ARCHIVE is not a gzip tar archive"
  while IFS= read -r member; do
    case "$member" in
      /* | .. | ../* | */../* | */..) fail unpack "a member leaves the archive's folder: $(printable "$member")" ;;
      "$NAME" | "$NAME"/*) ;;
      *) fail unpack "a member outside $NAME/: $(printable "$member")" ;;
    esac
  done < "$WORK/members"
  if tar -tvzf "$WORK/$ARCHIVE" | cut -c1 | grep -qv '^[-d]$'; then
    fail unpack "$ARCHIVE holds a link or a special file; only regular files and folders are accepted"
  fi
  mkdir "$WORK/x"
  tar -xzf "$WORK/$ARCHIVE" -C "$WORK/x" --no-same-owner --no-same-permissions || fail unpack "could not extract $ARCHIVE"
  SRC="$WORK/x/$NAME"
  for file in wsl-care systemd/wsl-care.service systemd/wsl-care.timer systemd/wsl-care-events.service systemd/wsl-care-act@.service config/machine.json; do
    [ -f "$SRC/$file" ] && [ ! -h "$SRC/$file" ] || fail unpack "$ARCHIVE has no $NAME/$file"
  done
}

# The running block of the INSTALLED binary's `status --json` (E6.S0), read without depending on its layout (coai E6 code
# round #1): the answer is flattened and the first "state" / "runId" after the "running" key is taken. Sets STATE and RUN_ID;
# fails (returns 1) when there is no answer at all — a status that crashed, timed out or printed nothing. An answer with no
# running block (a binary older than E6.S0) leaves STATE empty; a running block whose state cannot be read is "unparsed".
running_state() {
  STATE=""
  RUN_ID=""
  answer=$(timeout -k "$KILL_GRACE_SECONDS" "$(status_call_seconds)" "$ROOT$BIN_PATH" status --json 2>/dev/null) || return 1
  [ -n "$answer" ] || return 1
  flat=$(printf '%s' "$answer" | tr -d '\r\n')
  printf '%s' "$flat" | grep -q '"running"[[:space:]]*:[[:space:]]*{' || return 0
  block=$(printf '%s' "$flat" | sed 's/.*"running"[[:space:]]*:[[:space:]]*{//')
  STATE=$(printf '%s' "$block" | sed -n 's/^[^}]*"state"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p')
  RUN_ID=$(printf '%s' "$block" | sed -n 's/^[^}]*"runId"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p')
  [ -n "$STATE" ] || STATE="unparsed"
  return 0
}

# Whether a run is in flight — failing CLOSED (E6.S1 review S4, coai E6 code round #1): in flight UNLESS the running block's
# state is "none" or "dead", or there is no running block at all (an older binary); a state this installer does not know is in
# flight too, so a new state can never silently switch the wait off. No answer counts as in flight (NO_ANSWER=1). FLIGHT says why.
# Only a binary that does not EXIST is no run (a fresh install): one that exists and cannot be started answers nothing, so it takes
# the no-answer path (retro review of PR #11 — `[ -x ]` here skipped the wait as if nothing were in flight).
run_in_flight() {
  NO_ANSWER=0
  [ -e "$ROOT$BIN_PATH" ] || return 1
  if ! running_state; then
    NO_ANSWER=1
    FLIGHT="the installed binary gave no status answer"
    return 0
  fi
  case "$STATE" in
    "" | none | dead) return 1 ;;
  esac
  FLIGHT="a wsl-care run is $STATE${RUN_ID:+ ($RUN_ID)}"
  return 0
}

# The ceiling of the next `status --json`: STATUS_SECONDS, cut to what is left of the upgrade wait (WAIT_DEADLINE) but never
# below STATUS_CALL_FLOOR_SECONDS (unless the setting itself is lower) — so a call started just before the deadline cannot
# overrun it by a whole status call.
status_call_seconds() {
  left=$((WAIT_DEADLINE - $(date +%s)))
  [ "$left" -ge "$STATUS_CALL_FLOOR_SECONDS" ] || left=$STATUS_CALL_FLOOR_SECONDS
  [ "$left" -le "$STATUS_SECONDS" ] || left=$STATUS_SECONDS
  printf '%s' "$left"
}

# An upgrade never replaces the daemon under a run in flight (plan §15k #16): it waits, bounded on the WALL clock (coai E6 code
# round #8 — counting the sleeps let a hung status stretch the ceiling to over an hour), says so every PROGRESS_SECONDS (#4),
# and then REFUSES naming why — with the manual escape when the installed binary itself cannot answer (#5). Neither a status call
# nor a sleep reaches past the deadline (retro review of PR #11, G3): the refusal comes within RUN_WAIT_SECONDS plus one floor call.
wait_for_runs() {
  [ "$DRY_RUN" = 1 ] && return 0
  if [ "$SKIP_RUN_WAIT" = 1 ]; then
    warn "WSL_CARE_INSTALL_SKIP_RUN_WAIT=1: not checking for a run in flight"
    return 0
  fi
  started=$(date +%s)
  WAIT_DEADLINE=$((started + RUN_WAIT_SECONDS))
  noted=""
  while run_in_flight; do
    now=$(date +%s)
    elapsed=$((now - started))
    if [ "$now" -ge "$WAIT_DEADLINE" ]; then
      if [ "$NO_ANSWER" = 1 ]; then
        fail upgrade-wait "$FLIGHT for ${elapsed}s, so whether a run is in flight cannot be told; nothing was replaced. If no wsl-care run is in flight, remove $STATE_DIR/running.json and $STATE_DIR/requests/*.json by hand, or run this again with WSL_CARE_INSTALL_SKIP_RUN_WAIT=1 to skip this wait"
      fi
      fail upgrade-wait "$FLIGHT, still after ${elapsed}s (see: $BIN_PATH status); nothing was replaced - try again when it ends (a request a stopped distro left behind is swept by: sudo wsl-care collect)"
    fi
    if [ -z "$noted" ]; then
      say "$FLIGHT; waiting (at most ${RUN_WAIT_SECONDS}s)"
      noted=$now
    elif [ $((now - noted)) -ge "$PROGRESS_SECONDS" ]; then
      say "still waiting: ${STATE:-no answer}${RUN_ID:+ $RUN_ID}, ${elapsed}s of ${RUN_WAIT_SECONDS}s"
      noted=$now
    fi
    pause=$((WAIT_DEADLINE - now))
    [ "$pause" -le 5 ] || pause=5
    sleep "$pause"
  done
}

install_files() {
  UPGRADE=0
  if [ -e "$ROOT$BIN_PATH" ]; then UPGRADE=1; fi
  if [ "$UPGRADE" = 1 ]; then
    wait_for_runs
    stop_update install-binary
  fi
  run install -d -m 0755 "$ROOT/opt/wsl-care" "$ROOT$BIN_DIR" "$ROOT/usr/local/bin" \
    || fail install-binary "could not create $BIN_DIR"
  # Never over the running binary (plan §15k #16): a run in flight keeps its file, a new one starts the new file — the binary
  # goes in beside it and is RENAMED over it, one atomic step.
  run install -m 0755 "$SRC/wsl-care" "$ROOT$BIN_PATH.new" || fail install-binary "could not install $BIN_PATH.new"
  if ! run mv -f "$ROOT$BIN_PATH.new" "$ROOT$BIN_PATH"; then
    rm -f -- "$ROOT$BIN_PATH.new"
    fail install-binary "could not rename $BIN_PATH.new over $BIN_PATH"
  fi
  if [ ! -h "$ROOT$LINK_PATH" ]; then
    run ln -s "$BIN_PATH" "$ROOT$LINK_PATH" || fail install-binary "could not link $LINK_PATH"
  fi
  say "binary: $BIN_PATH, linked from $LINK_PATH"

  run install -d -m 0755 "$ROOT$UNIT_DIR" || fail install-units "could not create $UNIT_DIR"
  for unit in $UNITS; do
    if ! shipped "$unit"; then
      retire "$unit"
      continue
    fi
    run install -m 0644 "$SRC/systemd/$unit" "$ROOT$UNIT_DIR/$unit" || fail install-units "could not install $UNIT_DIR/$unit"
  done
  say "units: $UNITS in $UNIT_DIR"

  if [ -e "$ROOT$CONFIG_FILE" ] || [ -h "$ROOT$CONFIG_FILE" ]; then
    say "kept $CONFIG_FILE: an existing machine configuration is never overwritten"
  else
    run install -d -m 0755 "$ROOT$CONFIG_DIR" || fail machine-config "could not create $CONFIG_DIR"
    run install -m 0644 "$SRC/config/machine.json" "$ROOT$CONFIG_FILE" || fail machine-config "could not write $CONFIG_FILE"
    say "machine configuration: $CONFIG_FILE (empty: every value is the binary's default)"
  fi
  run install -d -m 0755 "$ROOT$STATE_DIR" "$ROOT$LOG_DIR" || fail install-binary "could not create $STATE_DIR and $LOG_DIR"
}

# E7.S2c: each unit's values that are configuration (the timer's period and run limit, the services' Nice, MemoryMax and
# TimeoutStopSec, the follower's RestartSec) go into a drop-in the INSTALLED binary renders from the machine layer — one
# definition, the key; this script never parses the configuration. Written on every install and upgrade, so running
# install.sh again after changing /etc/wsl-care/config.json applies it; `wsl-care doctor` names a drop-in that no longer
# matches. E7.S2b/S2c review C-M8: a binary that does not know the verb (an older release, `--version`; it answers 2) or that
# refuses an invalid machine configuration (78) gets no drop-in, said, and the stale one goes: the units keep their own values.
write_dropins() {
  for unit in $UNITS; do
    shipped "$unit" || continue
    # The two units of the automatic update have no value that comes from the configuration.
    case "$unit" in wsl-care-update.service | wsl-care-recover.service) continue ;; esac
    dir="$UNIT_DIR/$unit.d"
    if [ "$DRY_RUN" = 1 ]; then
      say "would write $dir/$DROPIN_NAME from: $BIN_PATH units dropin $unit"
      continue
    fi
    code=0
    timeout -k "$KILL_GRACE_SECONDS" "$DROPIN_CALL_SECONDS" "$ROOT$BIN_PATH" units dropin "$unit" > "$WORK/$DROPIN_NAME" || code=$?
    # coai E7 code round #6: an empty answer is no drop-in — never installed silently.
    if [ "$code" = 0 ] && [ ! -s "$WORK/$DROPIN_NAME" ]; then code=empty; fi
    case "$code" in
      0)
        install -d -m 0755 "$ROOT$dir" || fail install-units "could not create $dir"
        install -m 0644 "$WORK/$DROPIN_NAME" "$ROOT$dir/$DROPIN_NAME" || fail install-units "could not install $dir/$DROPIN_NAME"
        ;;
      empty)
        warn "no drop-in for $unit: $BIN_PATH units dropin $unit answered nothing; the unit keeps its own values"
        if [ -f "$ROOT$dir/$DROPIN_NAME" ]; then rm -f -- "$ROOT$dir/$DROPIN_NAME" || fail install-units "could not remove the stale $dir/$DROPIN_NAME"; fi
        ;;
      2 | 78)
        warn "no drop-in for $unit: $BIN_PATH units dropin $unit answered $code ($( [ "$code" = 2 ] && echo "a release before unit drop-ins" || echo "the machine configuration is in error")); the unit keeps its own values"
        if [ -f "$ROOT$dir/$DROPIN_NAME" ]; then rm -f -- "$ROOT$dir/$DROPIN_NAME" || fail install-units "could not remove the stale $dir/$DROPIN_NAME"; fi
        ;;
      *) fail install-units "$BIN_PATH units dropin $unit failed (exit $code)" ;;
    esac
  done
  say "unit drop-ins: $DROPIN_NAME for $UNITS, from the machine configuration"
}

apply_wsl_conf() {
  case "$WSL_CONF_ACTION" in
    keep)
      say "$WSL_CONF names the default user \"$(printable "$CURRENT_DEFAULT")\": wsl-care's per-user cleanups act for that user"
      if [ -n "$DEFAULT_USER" ] && [ "$DEFAULT_USER" != "$CURRENT_DEFAULT" ]; then
        warn "--set-default-user $DEFAULT_USER ignored: $WSL_CONF already names a default user, and it is never rewritten"
      fi
      ;;
    advise)
      if ! on_wsl; then
        say "With one login account (uid >= 1000) the timer cleans for it too. With several, only what belongs to the machine itself is cleaned."
        say "To name one of them: re-run with --set-default-user <name>. It is written to $WSL_CONF, which wsl-care reads on a server as well."
        return 0
      fi
      say "No default user is named in $WSL_CONF. wsl-care then acts for the single login account (uid >= 1000) and"
      say "refuses its per-user cleanups when there are several. To name one: re-run with --set-default-user <name>,"
      say "or add [user] default=<name> to $WSL_CONF yourself. Nothing was written there."
      ;;
    write)
      if [ "$DRY_RUN" = 1 ]; then
        say "would add [user] default=$DEFAULT_USER to $WSL_CONF"
        return 0
      fi
      CHANGED=1
      next="$ROOT$WSL_CONF.wsl-care-install.$$"
      {
        if [ -s "$ROOT$WSL_CONF" ]; then
          cat "$ROOT$WSL_CONF"
          printf '\n'
        fi
        printf '[user]\ndefault=%s\n' "$DEFAULT_USER"
      } > "$next" || fail wsl-conf "could not write $next"
      chmod 0644 "$next"
      mv -f "$next" "$ROOT$WSL_CONF" || fail wsl-conf "could not replace $WSL_CONF"
      if ! on_wsl; then
        say "added [user] default=$DEFAULT_USER to $WSL_CONF (--set-default-user): the timer cleans for that account"
        return 0
      fi
      say "added [user] default=$DEFAULT_USER to $WSL_CONF (--set-default-user). In WSL it also becomes the login"
      say "user from the next start of the distro (wsl --terminate <distro> from Windows)."
      ;;
  esac
}

install_packages() {
  need=""
  have sar || need="sysstat"
  have atop || need="$need atop"
  if [ -n "$need" ] || ! sysstat_enabled; then
    # sysstat collects only when its debconf switch is on (Ubuntu ships it off): the package's own,
    # documented setting rather than an edit of its file.
    printf 'sysstat sysstat/enable boolean true\n' > "$WORK/sysstat.debconf"
    run debconf-set-selections "$WORK/sysstat.debconf" || fail packages "debconf-set-selections failed"
  fi
  case "$need" in
    "") say "sysstat and atop: already installed" ;;
    *)
      run timeout -k "$KILL_GRACE_SECONDS" "$APT_UPDATE_SECONDS" apt-get update -q || fail packages "apt-get update failed"
      # No kill ceiling on the install itself: a dpkg killed mid-configure leaves a broken package
      # database, which is worse than a slow install. Its waits are bounded by apt's own lock timeout,
      # and its progress is on the terminal.
      case "$need" in
        sysstat) run apt-get install -y -q --no-install-recommends -o DPkg::Lock::Timeout=300 sysstat ;;
        " atop") run apt-get install -y -q --no-install-recommends -o DPkg::Lock::Timeout=300 atop ;;
        *) run apt-get install -y -q --no-install-recommends -o DPkg::Lock::Timeout=300 sysstat atop ;;
      esac || fail packages "apt-get install failed"
      ;;
  esac
  if [ "$DRY_RUN" = 0 ] && ! sysstat_enabled; then
    run dpkg-reconfigure -f noninteractive sysstat || fail packages "dpkg-reconfigure sysstat failed"
    sysstat_enabled || fail packages "sysstat collection is still off ($SYSSTAT_DEFAULT has no ENABLED=\"true\")"
  elif [ "$DRY_RUN" = 1 ] && ! sysstat_enabled; then
    say "would run: dpkg-reconfigure -f noninteractive sysstat (switches its collection on)"
  fi
}

enable_units() {
  systemctl_job enable-units daemon-reload
  if [ "$UPGRADE" = 1 ]; then
    # The follower keeps running the replaced binary until it restarts.
    systemctl_job enable-units try-restart wsl-care-events.service
  fi
  # shellcheck disable=SC2046 # the watch timer's name or nothing, split on purpose
  systemctl_job enable-units enable --now wsl-care.timer $(watch_timer) wsl-care-events.service
  if shipped wsl-care-recover.service; then systemctl_job enable-units enable wsl-care-recover.service; fi
  # Only now is everything replaced that a cut update left half done: until here a power cut still leads to the recovery.
  if [ -e "$ROOT$UPDATE_MARKER" ]; then run rm -f -- "$ROOT$UPDATE_MARKER"; fi
  systemctl_job enable-units enable --now sysstat.service atop.service
}

# E15.S2b: what the first full run does with --distro-name — it records the validated name (a ROOT collect records WSL_DISTRO_NAME
# through DistroIdentity.Record, the one writer of distro-name.json), or, for an empty value, nothing, which is said with how the
# name becomes known later. Without the argument nothing is said.
distro_name_said() {
  if [ -n "$DISTRO_NAME" ] && [ "$DRY_RUN" = 1 ]; then
    say "would record the distro name $DISTRO_NAME (through the first full run)"
  elif [ -n "$DISTRO_NAME" ]; then
    say "recording the distro name $DISTRO_NAME (through the first full run, as WSL_DISTRO_NAME)"
  elif [ "$DISTRO_NAME_GIVEN" = 1 ] && on_wsl; then
    say "--distro-name is empty: no distro name is recorded now; a root"
    say "collect started through wsl.exe records it later (the panel's Run full check now does)"
  fi
}

# Runs "$@" with WSL_DISTRO_NAME set to the validated --distro-name; WITHOUT it when the argument was given empty (an explicit
# "no name" — an inherited value is dropped, code round); and as it is when the argument was not given (root entered through
# wsl.exe -u root carries the value WSL set for this distro, the same trust as any root collect through wsl.exe; sudo removes it).
with_distro_name() {
  if [ -n "$DISTRO_NAME" ]; then
    env WSL_DISTRO_NAME="$DISTRO_NAME" "$@"
  elif [ "$DISTRO_NAME_GIVEN" = 1 ]; then
    (unset WSL_DISTRO_NAME; "$@")
  else
    "$@"
  fi
}

# Starting is not working: the installed binary records one full run, by its absolute path, as root. A
# collect started outside the timer measures and records; it never cleans. 75 = another run holds the lock
# (the timer fired first), which records just the same. Said BEFORE it starts (retro review of PR #8, G3): a full run takes
# minutes, and a terminal silent for that long reads as a hang.
first_run() {
  distro_name_said
  if [ "$DRY_RUN" = 1 ]; then
    say "would run: $BIN_PATH collect (one full run: measure and record, no cleanup)"
    return 0
  fi
  say "recording the first full run ($BIN_PATH collect: it measures and records, it never cleans); this may take several minutes — at most ${FIRST_RUN_SECONDS}s"
  code=0
  with_distro_name timeout -k "$COLLECT_KILL_GRACE_SECONDS" "$FIRST_RUN_SECONDS" "$ROOT$BIN_PATH" collect > /dev/null || code=$?
  case "$code" in
    0 | 75) say "first full run recorded" ;;
    *) fail first-run "$BIN_PATH collect exited $code" ;;
  esac
}

healthy() {
  printf '%s\n' "$1" | grep -Eq '^  "healthy": true,?[[:space:]]*$'
}

verify() {
  if [ "$DRY_RUN" = 1 ]; then
    say "would verify: sar and atop on PATH, wsl-care.timer $(watch_timer) wsl-care-events.service active, $BIN_PATH doctor --json healthy"
    return 0
  fi
  have sar || fail "verify: sysstat (sar on PATH)" "sar is not on PATH after installing sysstat"
  have atop || fail "verify: atop on PATH" "atop is not on PATH after installing it"
  # shellcheck disable=SC2046 # the watch timer's name or nothing, split on purpose
  for unit in wsl-care.timer $(watch_timer) wsl-care-events.service; do
    systemctl is-active --quiet "$unit" || fail "verify: $unit active" "systemctl is-active $unit: not active"
  done
  doctor_wait
  say "verified: sar, atop, wsl-care.timer, $(watch_timer "wsl-care-watch.timer, ")wsl-care-events.service, doctor healthy"
}

# `doctor --json` until it is healthy, for at most DOCTOR_SECONDS on the WALL clock (retro review of PR #8 — the old loop
# counted only its 5 s sleeps while each doctor call could take 120 s, so the 2-minute wait could stretch to ~50 minutes; the
# upgrade wait was fixed the same way in the coai E6 code round #8). Each call gets what is left of the deadline, at least
# DOCTOR_CALL_FLOOR_SECONDS (the last look comes AT the deadline), and every sleep ends at the deadline at the latest. Past the
# deadline come at most two calls of DOCTOR_CALL_FLOOR_SECONDS, each with its kill grace — the last look, then the readable
# report printed beside the refusal — so the refusal comes within DOCTOR_SECONDS + 2 x (DOCTOR_CALL_FLOOR_SECONDS +
# KILL_GRACE_SECONDS): 160 s with the defaults (PR #34 gate round: this said one call, and the readable report is a second).
doctor_wait() {
  started=$(date +%s)
  deadline=$((started + DOCTOR_SECONDS))
  while :; do
    call=$((deadline - $(date +%s)))
    [ "$call" -ge "$DOCTOR_CALL_FLOOR_SECONDS" ] || call=$DOCTOR_CALL_FLOOR_SECONDS
    report=$(timeout -k "$KILL_GRACE_SECONDS" "$call" "$ROOT$BIN_PATH" doctor --json 2>/dev/null) || report=""
    if healthy "$report"; then
      return 0
    fi
    now=$(date +%s)
    if [ "$now" -ge "$deadline" ]; then
      timeout -k "$KILL_GRACE_SECONDS" "$DOCTOR_CALL_FLOOR_SECONDS" "$ROOT$BIN_PATH" doctor >&2 || true
      fail "verify: doctor healthy" "$BIN_PATH doctor --json is still not healthy after $((now - started))s of a ${DOCTOR_SECONDS}s wait (WSL_CARE_INSTALL_DOCTOR_SECONDS) — the checks above say why"
    fi
    pause=$((deadline - now))
    [ "$pause" -le 5 ] || pause=5
    sleep "$pause"
  done
}

install_all() {
  install_preflight
  WORK=$(mktemp -d "${TMPDIR:-/tmp}/wsl-care-install.XXXXXX")
  gh_preflight
  resolve_version
  download_and_verify
  unpack
  install_files
  write_dropins
  apply_wsl_conf
  install_packages
  enable_units
  first_run
  verify
  if [ "$DRY_RUN" = 1 ]; then
    say "dry run: nothing was changed"
  else
    say "installed wsl-care $VERSION ($RID). Status: wsl-care status · health: wsl-care doctor ·"
    say "remove: curl -fsSL https://raw.githubusercontent.com/$REPO/main/install.sh | sudo sh -s -- --uninstall"
  fi
}

if [ "$UNINSTALL" = 1 ]; then
  uninstall
else
  install_all
fi
