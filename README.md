# wsl_care

Keeps the WSL VM on this machine from degrading over the working day: a systemd timer inside `Ubuntu`
that records memory, disk and Docker state every 4 hours and applies safe cleanups, plus a VS Code
extension that shows the state and runs cleanups on demand.

| Folder | Holds |
|---|---|
| `src_daemon/` | the C# Native AOT daemon/CLI `wsl-care` — today the foundation seams, the `config` verbs, `status` (memory, processes, containers, disk), `preview` (what each Docker cleanup would free), the full run `collect`, `doctor`, the container-start follower `events follow`, and the action engine behind `act` with every cleanup — the journal vacuum, the irreversible ones (A4–A9, A11, A12, A14, A17, and the button-only A18 of E7.S2b) and A1–A3, A15, A16 — all built and shipping in `daemon-v0.1.0` |
| `src_vs_code/` | the VS Code extension **AI OS Care** (Marketplace id `remsoftdev.ai-os-care`) — in development: its client of the daemon, the status bar and the panel, since E6.S2 the root boundary, since E6.S3 the cleanup buttons on it, since E6.S4 the Logs page, and their tests — [Extension (preview)](#extension-preview) below |
| [ARCHITECTURE.md](ARCHITECTURE.md) | how the system is built, its invariants, and the measured facts it rests on |
| `install.sh`, `src_daemon/systemd/`, `src_daemon/config/machine.json` | the installer, the systemd units and the machine configuration layer it installs |
| `release-please-config.json`, `.github/workflows/release*.yml`, `.github/scripts/`, `.github/rulesets/`, [docs/repo-settings.md](docs/repo-settings.md) | the release pipeline — [Release](#release) below |

## Install

Inside the WSL distro (Ubuntu 24.04 or newer, systemd running), as root:

```bash
curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- --distro-name "$WSL_DISTRO_NAME"
curl -fsSL …/install.sh | sudo sh -s -- --dry-run          # print every step, change nothing (root not needed)
curl -fsSL …/install.sh | sudo sh -s -- --version 0.1.0    # a given release instead of the newest daemon-v*
```

**On a Linux server** (Ubuntu 24.04 or newer, not WSL) the same command installs the daemon; leave `--distro-name` out. There
`status` says `"hostKind": "linux"`, the checks about Windows and WSL are left out, and the daily folder walk also measures each
account's home and the temp folder (sizes only).

**`--distro-name <name>`** gives the installer this distro's WSL name. Your shell expands `"$WSL_DISTRO_NAME"` before
`sudo` runs (sudo's default `env_reset` drops the variable itself). The installer checks the name against WSL's rule
(a letter or digit, then up to 63 letters, digits, `.`, `_` or `-`) and refuses any other name before it changes
anything. It does not write the name itself: it gives the name to its first full run as `WSL_DISTRO_NAME`, and that root
`collect` records it in `/var/lib/wsl-care/distro-name.json`. The timer's runs have no `WSL_DISTRO_NAME`; this file is
how they find this distro's own virtual disk for the `disk.*` verdicts. An empty value (the command typed outside WSL)
records nothing, and the installer says so; then the panel's *Run full check now* records the name later. Without the
argument nothing is recorded at install. `--distro-name` without a value is a usage error, and `--uninstall` refuses the
argument. The VS Code extension's install command adds the argument only after a daemon release ships it.

**What it checks before installing anything.** It downloads the newest `daemon-v*` release for this machine
(`linux-x64` or `linux-arm64`; never `releases/latest`, which is the VS Code extension), and its `.sha256`:

- the **checksum** proves the archive arrived as it was published — integrity, not authorship: whoever can
  replace the archive can replace its `.sha256` too;
- the **build-provenance attestation** proves that this repository's `release.yml`, run for **the tag of the version
  being installed** on a GitHub-hosted runner, built those bytes — the exact certificate identity
  `https://github.com/oleksandrdubyna88/wsl_care/.github/workflows/release.yml@refs/tags/daemon-v<version>`
  (`--cert-identity`, plus `--deny-self-hosted-runners`), so a build of `release.yml` from any branch is refused. The
  installer, as root, fetches the attestation itself from GitHub's attestation API (unauthenticated; the bundle comes
  snappy-compressed and is decompressed with `od` and `awk`) and runs `gh attestation verify --bundle` with gh's
  configuration, cache and home inside its own temporary folder and no token — **no gh login is needed**, and nobody's
  gh login or settings take part in the verdict. gh still fetches Sigstore's trusted root over the network. It needs
  the [GitHub CLI](https://cli.github.com) **2.56.0 or newer** (Ubuntu 24.04's own is older). Without a usable one on the
  machine the installer downloads the `gh` whose SHA-256 it knows into its own temporary folder, uses it for this check and
  removes it with that folder. To proceed knowingly without the check — printed loudly, and the checksum still applies:

  ```bash
  curl -fsSL …/install.sh | sudo sh -s -- --skip-attestation
  ```

A mismatch, a missing `.sha256`, a refused attestation, or an archive holding anything but regular files under one
folder (no `..`, no link) stops it with nothing installed.

**What it changes on the machine** — and nothing else:

| Path / thing | What |
|---|---|
| `/opt/wsl-care/bin/wsl-care` (0755), linked from `/usr/local/bin/wsl-care` | the binary; root and the units always use the absolute path |
| `/etc/systemd/system/wsl-care.service` | the timer's full run, `wsl-care collect --timer` (oneshot, `Nice=19`, idle I/O, `MemoryMax=1G` for the run and every tool it starts, `NoNewPrivileges=yes`; a run ends at `timer.runLimitMinutes` (6 h, above its derived worst case), and one that makes no step for 20 min reads wedged, so *Stop* can end it) |
| `/etc/systemd/system/wsl-care.timer` | every 4 hours on the clock (00:00, 04:00, …), catching up ONCE after a night the VM was off; enabled and started |
| `/etc/systemd/system/wsl-care-events.service` | the container-start follower, `wsl-care events follow`, `Restart=always` after 30 s; enabled and started |
| `/etc/systemd/system/wsl-care-watch.service`, `wsl-care-watch.timer` | the watch (E14 S2b): `wsl-care watch --timer` every `mcpWatchdog.periodMinutes` (5) after the timer starts (at boot, or at install) and after each run — the full run's hardening, ended at `mcpWatchdog.runLimitMinutes` (10); enabled and started. Installed only when the release ships them; installing a release from before the watch over one that has it stops and removes them |
| `/etc/systemd/system/wsl-care-update.service`, `wsl-care-recover.service` | the [automatic update](#automatic-updates): the first starts after each full run that ended well, the second at the start of the machine and only when an update was cut |
| `/etc/systemd/system/<unit>.d/50-wsl-care-config.conf` | each unit's configured values — the timer's period, the services' `Nice`, `MemoryMax`, `TimeoutStopSec`, the follower's `RestartSec` — rendered from the machine layer by the installed binary (`wsl-care units dropin <unit>`); written on every install, so running the installer again after editing the machine layer applies it; `wsl-care doctor` says when one no longer matches |
| `/etc/wsl-care/config.json` | the machine configuration layer — written **only when none exists**, and empty (comments only: every value stays the binary's default); an existing one is never overwritten |
| `/var/lib/wsl-care`, `/var/log/wsl-care` | the state and the run logs, root's, 0755 |
| `/var/lib/wsl-care/distro-name.json` | **only** with a non-empty `--distro-name <name>`: written by the first full run (the daemon's root `collect`), never by the installer itself |
| `sysstat`, `atop` | installed with `apt-get` when missing; sysstat's collection switched on through its own debconf setting; both services enabled |
| `/etc/wsl.conf` | **only** with `--set-default-user <name>`, and only when it names no default user yet: `[user] default=<name>` is added (the user wsl-care's per-user cleanups act for — WSL also logs in as that user from the next distro start). Without the flag nothing is written; the installer says how to name one |

Then it runs one full `collect` (it measures and records — a `collect` outside the timer never cleans) and verifies
every side effect: `sar` and `atop` on `PATH`, `systemctl is-active` for both units, and
`/opt/wsl-care/bin/wsl-care doctor --json` healthy (waiting up to 2 minutes for the follower's first marker). A step
that fails exits non-zero with `FAILED at step "<step>"` and what it found. It never calls `sudo`, never touches
`.wslconfig`, `wsl-pro.service`, the clock services, snapd or any worktree, and never evaluates what it downloads.
`doctor` reports the events follower as a problem while Docker cannot be reached, so install with Docker running.

**What the unit restricts — and the two places it could bite.** `wsl-care.service` is deliberately NOT sandboxed
(every `Protect*` / `Private*` directive would break a named cleanup — the unit file lists which). It sets two
limits, both unobserved until the first live install (`POST_DEPLOY.md` #11 checks them there):

- `MemoryMax=1G` covers the run AND every child it starts (`npm cache clean`, `dotnet nuget locals`, `pip`/`uv`/`pnpm`,
  the Docker CLI, the daily folder walk). If the journal shows a child OOM-killed, raise it in a drop-in
  (`systemctl edit wsl-care.service`). A peak of 1 GB alone is no fault: most of it is the kernel's cache of the file
  names the folder walk read, which the kernel takes back at the limit.
- `NoNewPrivileges=yes` also blocks the AppArmor profile change a **snap** application makes as it starts. A Docker
  installed as a snap (`/snap/bin/docker`) would then fail under the timer — every Docker figure unavailable, A4–A7
  refused — while working from a terminal. Docker Desktop's CLI and apt's `docker-ce` are not snaps. If yours is,
  either install Docker from apt, or override `NoNewPrivileges=no` in a drop-in.

**Uninstall:**

```bash
curl -fsSL …/install.sh | sudo sh -s -- --uninstall           # units stopped and removed, binary and link removed
curl -fsSL …/install.sh | sudo sh -s -- --uninstall --purge   # … and the state, the logs and the machine configuration
```

`--uninstall` keeps `/var/lib/wsl-care` (history, run details, container starts), `/var/log/wsl-care` (run logs) and
`/etc/wsl-care` (the machine layer). `--purge` removes exactly those three and `/run/wsl-care.lock`, and names each
before removing it — only while it holds the run lock (`flock`, from util-linux): a wsl-care run started by hand that
still holds it (`sudo wsl-care collect` in a terminal) refuses the purge, nothing of the state is removed, and the same
command purges once that run has ended. Never removed: sysstat and atop (other tools may use them), `/etc/wsl.conf`,
every user's `~/.config/wsl-care`.

**The installer's ceilings** — environment variables, whole seconds (a malformed value is refused before anything runs):
`WSL_CARE_INSTALL_SYSTEMCTL_SECONDS` (900) for each `systemctl` call that waits for a systemd job,
`WSL_CARE_INSTALL_DOCTOR_SECONDS` (120) for the final health check to turn healthy, `WSL_CARE_INSTALL_RUN_WAIT_SECONDS`
(600) for an upgrade to wait for a run in flight, `WSL_CARE_INSTALL_PROGRESS_SECONDS` (30) for how often it says so, and
`WSL_CARE_INSTALL_STATUS_SECONDS` (30) for one status question during that wait. Each wait ends on the wall clock; a
command that ignores SIGTERM at its ceiling is killed 10 s later (30 s for the first full run, which may take several
minutes and is announced before it starts).

### Automatic updates

After a full run the daemon of a distro or a server looks for its own newer release and installs it (`wsl-care update run`). It needs
no command from you after the first installation. The Windows program comes with the VS Code extension and is updated with it.

- **When.** The release must have been out for `update.minAgeHours` (0–720, 24), so a bad one can be withdrawn before most machines take
  it. A release that did not work on this machine is tried again after 7 days, one that could not be downloaded or checked after one day.
- **Check first.** The archive must match its `.sha256` and carry the attestation of this repository's release workflow for that very tag,
  the same two checks as `install.sh`, with a GitHub CLI whose SHA-256 is built in. Then the new program must start here and accept the
  machine's configuration. Until all of that passed, nothing is replaced.
- **Way back.** The old program and units are kept in `/opt/wsl-care/previous`. The new version gets two minutes to answer, and to be healthy when
  the old one was; otherwise every old file is put back. After a power failure in the middle, `wsl-care-recover.service` does it at the
  next start. Your configuration is never changed.
- **See and change it.** `wsl-care status` and the `daemon.update` figure say what is installed, what is waiting and how the last update
  ended. `sudo wsl-care update auto off` turns it off (`update.auto`, default `true`), `sudo wsl-care update run` installs the newest release
  now, `wsl-care update next` only says what would happen.

It asks `api.github.com` and downloads from `github.com` and GitHub's own store, with the fixed user agent `wsl-care` and nothing about
the machine.

## Configuration

Settings come from three layers, each overriding the last: the defaults embedded in the binary, the
machine file, and the user file. The daemon runs without VS Code, so the files are the truth; the
extension's settings are an editor for the user file.

| Layer | Linux (WSL distro) | Windows |
|---|---|---|
| machine | `/etc/wsl-care/config.json` | `%ProgramData%\wsl-care\config.json` |
| user | `~/.config/wsl-care/config.json` (`$XDG_CONFIG_HOME` honoured) | `%APPDATA%\wsl-care\config.json` |

```bash
wsl-care config get                      # every setting, its value, and the layer it came from
wsl-care config get volumes.anonymousMaxGb --json
wsl-care config set volumes.anonymousMaxGb 25   # validated; a refused value exits 2 with one "wsl-care:" line
wsl-care config reset volumes.anonymousMaxGb    # back to the machine/default value
```

`config set` and `config reset` write only the user file, atomically. A layer that is unreadable,
not JSON, or holds an unknown key or an out-of-range value never stops the daemon and is never
replaced by defaults: the run becomes **observe-only** (collect and report, no cleanup), every answer
carries `configError {file, line, message}`, and `config set` still works — it keeps the keys it could
still read, drops the rest by name, and moves a file it cannot parse to `config.json.broken-<utc>`
(`-2`, `-3`, … appended when that name is already taken; an earlier broken file is never
overwritten). A repair that loses anything besides the key you are writing also writes `dryRun = true` into the user
file and says so — a lost `auto.A4 = false` would otherwise be `auto.A4 = true` (its default) at the next timer run —
so the timer only previews until you have checked your settings and run `wsl-care config set dryRun false`. A command
that is refused (too large, a broken coupled rule) moves nothing: the broken file stays where it was, and a broken file
the daemon could read is copied aside, so it stays in place until the repaired one replaces it. Every `wsl-care:` message is one line: control characters in what it quotes — a key
you typed, a key read from the file, a path — are shown as `?`.

**What a setting can and cannot do** (plan §15q R1). No setting is free text: `processes.families` takes only the named
families (`dotnet-build-servers`, `testhost`, `docker-desktop-proxy`, `language-servers` — the C# language server, an A11 suspect once its VS Code window closed; in A11's defaults since E14 S3b with the first two —, `vscode-server` — which
also matches the VS Code server itself, daemonised and so "orphaned": do not list it for A11 —, `node` — never `other`, the
catch-all, and never `ai-agents`), `distro` a distribution name, `archive.baseFolder` an absolute path (or a Windows share)
that `config set` writes only when the archive's folder rules accept it (*AI-session archive* below), `archive.agents` only
agents whose session layout was confirmed. No setting changes what may run or be
deleted — only when a declared cleanup runs and with which bounded number. `contracts/config-keys.json` lists every key
with its range, its default and what it means to a root run.

**Every number is a setting** (the owner's rule, plan §15q *E7.S2c*). Behaviour — thresholds, ages, triggers, the walk's
interval, how many processes the top list keeps — is an ordinary key. A limit on what ROOT reads, does or waits for — a
command's timeout, an output or file cap, a queue, a walk's budget, the timer's period (`timer.periodHours`, a divisor of 24),
the units' `Nice` / `MemoryMax` / `TimeoutStopSec`, the timer run's limit (`timer.runLimitMinutes`), the watchdog that calls a run
that makes no step for 20 min wedged (`running.noProgressMinutes`) — is a **machine-file-only** key with a hard range: lower it freely, raise
it only up to its maximum (a few, like `requests.graceSeconds`, may only be raised). Limits that depend on each other are
checked together (a wedged time of at least three heartbeats, a stop ceiling 30 s above the unit's own stop, …): a
contradiction from the machine file is a `configError` naming the rule (the values below stay in force), one from your file a
notice — the value not taken — and `config set` refuses it. `contracts/config-keys.json` lists each key's range
and default; the defaults are the values this build always had. A unit value changed in the machine file takes effect
when the installer writes the drop-ins again (`doctor`'s `unitConfig` says so). `status --json` carries `limits` — the
values a client mirrors instead of copying (`contracts/status-limits.json`).

**The user file and root.** The root timer reads your user file every 4 h, so it reads it the way root reads a file
another account controls: a regular file you own, nobody else may write it, reached from your home through NO link
(a linked `~/.config/wsl-care` counts too), never waited on, at most 256 KiB. Anything else — a link, a FIFO, a
group-writable file — is a `configError` saying how to fix it, and the run is observe-only; `config set` repairs a linked
layer by replacing the LINK with a regular file holding the values it read (the file it pointed at is untouched). A run
whose configuration was refused prunes no log folder (it does not know your retention). Two more rules, each said as `configNotices {file, line, key, message}`
in `status`, `doctor`, `config get` and the run's detail, never an error: root's own log level and log retention only
tighten from your file (a level no higher, a retention no shorter than the layers below; 0 keeps for ever); and when
WSL interop is DISABLED in the distro — then your account cannot become root on its own — every root-effective value of
your file only tightens (`dryRun` on, an `auto` off, a longer age, a larger trigger) — and your own unprivileged
`status` / `config get` / `doctor` then say which of your values the root timer ignores — the reason once, as the notice
without a key, then one short line per value. Every run's detail lists the
settings it used that did not come from the defaults, with their layer (`config`), and `status` carries the user file's
SHA-256 (`userLayerDigest`).

Run logs go to `/var/log/wsl-care/{yyyy-MM-dd}/wsl-care-{HH-mm-ss}-{pid}.log` (Linux) or
`%LOCALAPPDATA%\wsl-care\logs\…` (Windows), one file per run, UTC — a run that may not write
`/var/log/wsl-care` (yours, without root) logs to `$XDG_STATE_HOME/wsl-care/logs` instead; `logging.minimumLevel` and
`logging.retentionDays` (14) are settings like any other; the console log goes to **stderr** (stdout
carries only answers), so a refusal's `wsl-care:` message may sit beside a log line there. Set
`WSL_CARE_ROOT=<dir>` to lay every
path — configuration, state, logs, the protected folders — out under one directory; tests and
scenario runs use it so nothing real is ever touched.

## Status

```bash
wsl-care status --json    # the fast snapshot the extension reads; schemaVersion 1
wsl-care status           # the same, as a few lines for a terminal
```

`status` answers in well under 2 s — plus the MCP servers' CPU window (1 s by default) when an AI agent's MCP server runs
that its CPU ledger has no baseline of —
and starts no process: it reads `/proc` and the cgroup tree (inside
the distro) or asks Windows for its counters (`wsl-care.exe`), and nothing else. Inside the distro it
reports VM memory (`MemAvailable`, page cache, anonymous and inactive anonymous memory, shared memory,
swap), free high-order blocks (order 4 and 7) in the zones an ordinary kernel request can use, pressure (PSI) for memory, I/O and CPU, the
top 30 processes by `RssAnon` + `RssShmem` with their family, owner, age, CPU time, working directory and
command line (ONE redaction rule on both binaries: a secret flag's value, a `NAME=value` with a secret word, a URL's userinfo and
secret query values, a creds-shaped token — GitHub, OpenAI / Anthropic, Stripe, Slack, AWS, Google, GitLab, npm, PyPI, DigitalOcean,
Hugging Face, SendGrid, JWT, PEM, age, the CredsForDevs config key —, a blob holding a secret word and a separator, and a bare
high-entropy token all become `<redacted>`, 200 characters; paths, GUIDs, npm specs and plain words stay; every row also carries
`program`, `argumentsShown` (at most `processes.shownSafeArgs` safe arguments) and `argumentsTotal`, so a view can hide the line by
default), the processes working under `/mnt/`, the
containers' memory from their cgroups, the memory nobody can name (*unattributed*, or *inconsistent
sample* when the parts exceed the whole) and `df /`. On Windows it reports host RAM, the system drive and
the VM's `vmmemWSL` working set. Each binary names the other as the source of the side it does not read.

`docker stats` and the Windows clock take a slow process, so only a full run samples them; `status`
reports them from the last full run in `history.jsonl` with their age (`collect`, below). Until a full run exists
they are `"available": false` with that reason. `status` also counts the container starts of the last 24 h from the
follower's files (`containerStarts`: complete, or partial with each gap named) and shows the daily folder sizes of
the last run that measured them (`folders`, with their growth). Every figure that cannot be
read is `"available": false` with a `reason`, never 0. A broken configuration layer is named in the answer
(`observeOnly`, `configError`) and `status` still answers.

**Verdicts.** `status --json` also answers `verdicts` — every threshold of the plan as the same records a full run writes
into its detail (`id`, `level` = `ok` / `warn` / `critical` / `unknown`, `value`, `limit`, `reason`), each with its
`basis`. The thresholds the fast sample decides (memory, page cache, inactive anonymous memory, swap, fragmentation,
pressure, the VM's ceiling, `/`) are judged **now**, with the configuration in force — `wsl-care config set
thresholds.memAvailableWarnPercent 30` changes the next answer (`basis.source: "sample"`). The ones only a full run can
judge (kernel allocation failures and OOM kills, the journal, clock jumps and drift, the Windows Time service, which clock
is wrong against an independent reference and whether two time-keepers fight over the distro's clock — `clock.timeService`,
`clock.reference`, `clock.fight` since 2026-10-08 — failed units, sysstat / atop,
`discard`, the Docker and npm figures) are carried exactly as the newest full run recorded them, with its run id and
age (`basis.source: "fullRun"`), or are `unknown` with the reason when no full run is recorded; a setting changed since
reaches them at the next full run. The text form prints one line: `verdicts: 1 critical (memory.fragmentation), 2 warn
(…), 12 ok, 8 unknown`. And `productVersion` names the build exactly as `--version` prints it.

**What runs, what this build can do, the last cleanup.** `status --json` also answers `actions` (the action ids this
binary holds for its own side, in the order a run takes them), `capabilities` (what this build can do beyond the first
release's verbs: `act.shownList`, `runs.show`, `running.block`, `logs.instantRange`, … `config.contract`, `agents.list`, `agents.probe`, `config.agentsExtra`, `status.mcpServers` — what a client acts on, never the
version number), `running` — `none`, `queued` (a run accepted and not started yet), `live` (acting: the run, its actions,
the one it is on, its pid and how old its heartbeat is), `wedged` (alive, heartbeat older than 30 s — nothing is killed),
`dead` (its process is gone and no run has swept it yet — status only REPORTS it; the next root run records it
`interrupted`), `unknown` (the pid cannot be inspected) or `unreadable` — and `lastCleanup` (the newest run that removed
or freed something: run id, start, trigger, objects removed, bytes freed; `available: false` with the reason before the
first). `status` stays read-only and needs no root for any of it. The text form adds a `running:` and a `last cleanup:` line.

**MCP servers of the AI agents.** `status --json` answers `mcpServers` (and every full run's detail carries the same
block): every process of a watched MCP server (`mcpServers.watched`, closed over the built-in catalogue — `coai-mcp`, and
`playwright-mcp` as `npx @playwright/mcp` runs it: the `node` process whose script is `…/node_modules/…/playwright-mcp`, never
its `npm exec` launcher; both watched by default — plus the user's own programs, `mcpServers.programs`: program file names such as `["creds-mcp"]`, at most 32,
default empty, each refused when it names an AI agent's program, an interpreter, shell or launcher such as `node`,
`python3` or `npx` (every script they run has that argv[0]), `wsl-care` or a catalogue server — a name only a later
build refuses is left out of the layer with a notice, never an error; such a server has no known
log layout, so its starts are the `liveYounger` lower bound) whose parent chain reaches an AI-agent session, or that was
left behind when its agent died (`orphaned`). Per
instance: pid, owner (the agent session's pid, name and redacted command line), user, state, age, **CPU % of one core
measured over the interval since that process's previous sample** (`cpuBasis: "interval"`, `cpuIntervalSeconds`: from a
small ledger of each instance's CPU ticks, `mcp-cpu.json`, a point between `mcpServers.cpuIntervalMinSeconds`, 120, and
`mcpServers.cpuIntervalMaxMinutes`, 20, old — a server that burns in a burst about once a minute is seen; the 2026-10-07
evening's servers read `idle` at 0 % in a one-second window) **or, with no such point, across a window**
(`cpuBasis: "window"`, `mcpServers.cpuWindowMilliseconds`, default 1 000 ms: two `/proc` reads; the wait happens only for
an instance without a baseline). The ledger is the caller's own: an unprivileged `status` keeps it in
`$XDG_STATE_HOME/wsl-care/` (default `~/.local/state/wsl-care/`, the one file `status` writes, and only while an MCP server
runs), the root timer in `/var/lib/wsl-care/`; `status` as root reads root's and writes nothing; `cpuBaseline` says where
and whether this answer's readings were kept. Memory held (`RssAnon + RssShmem`), the newest write of its own run log, and a `kind`:
`starting` (below `mcpServers.idleCpuPercent`, 2 %, and younger than `mcpServers.idleMinAgeMinutes`, 10), `idle`,
`busy`, `busyWithoutActivity` (busy while its log was last written more than `mcpServers.activityWindowMinutes`, 10, ago
— the state measured on 2026-10-06: seven `coai-mcp` at 27–54 % of a core each with no log line for 10+ minutes) or
`unknown`. Per server: the instances and the **starts in the last `mcpServers.startsWindowMinutes`** (10), counted from
the names of its run logs (`~/.local/share/coai-mcp/logs/<UTC day>/coai-mcp-<HH-mm-ss>-<pid>.log`, names and dates only,
no file opened), each start listed with its time, pid, last log write and whether it still runs (`startTimes`, newest
first, at most `mcpServers.maxStartsListed`, 50) — the restart storm of 2026-10-06 was 34 starts in 10 minutes, and it began
at 16:50Z, before the update it was first blamed on, which only the start times show. Three verdicts judge them now:
`mcp.instances` (warn above `mcpServers.warnInstances`, 12), `mcp.cpu` (warn above `mcpServers.warnCpuPercent`, 100 % of
one core in total), `mcp.starts` (warn when a server started more than `mcpServers.warnStarts`, 10, times in the window).
Read-only towards the servers: nothing is stopped. The Windows binary answers this block unavailable and counts its own side
in `windowsMcpServers` (below). Capability `status.mcpServers`; `limits` publishes `mcpCpuWindowMilliseconds` and
`mcpLogListMilliseconds`, the two waits a client's `status` ceiling must allow for. The text form adds one line:
`mcp servers: 7 (0 idle, 7 busy without a log write), 2.6 cores (7 over their last interval, 0 over a 1000 ms window),
0.40 GiB; starts coai-mcp 34 in 10 min`.

**The Windows side's MCP servers (E14 S7a, `wsl-care.exe status --json` only).** The 2026-10-07 evening counted 85
`creds-mcp.exe` on Windows, 66 with a parent that no longer existed, 1.32 GB together; on 2026-10-09, 35 of them ran under
ONE VS Code WSL connection (`wsl.exe`). The Windows binary now counts `coai-mcp.exe` (when `mcpServers.watched` holds it),
`creds-mcp.exe` and the programs in `mcpServers.programs`, matched by exe name without case, into a `windowsMcpServers`
block: `count`, `idleCount`, `orphanedCount`, `memoryRead`, `held` (Σ private bytes) and `workingSet` over the instances whose memory was read (unavailable when none was — never 0), `cpuCores`, per server
`servers[]{name, count, idle, orphaned, workingSet}`, per owner `owners[]{kind, parent, count}` (the "35 under one
`wsl.exe`" line), and up to `mcpServers.maxInstances` `instances[]` (largest private bytes first) with pid, owner
(`agent` — a catalogue agent such as `claude.exe` above it; `interop` — a `wsl.exe` parent, whose caller in the distro
Windows cannot see; `orphaned` — the parent is gone, or its pid now belongs to a process created after the child; `other`),
creation time, CPU % of one core across `mcpServers.cpuWindowMilliseconds`, working set, private bytes, session id and
idle. A process that cannot be opened has those figures unavailable with the reason, never 0. It is READ-ONLY: one
Toolhelp snapshot and query-only handles, nothing started, signalled or stopped — stopping on Windows is a separate story
that waits for the owner. The `host` block gains `vmmemAdvice` when `vmmemWSL` holds more than `wslConfig.vmmemAdviceGb`
(24): the reclaim setting `[experimental] autoMemoryReclaim=dropcache` when `.wslconfig` does not already set it (shown,
never written), and `wsl --shutdown` as the last resort that ends every WSL session. The distro's binary carries neither.
The text form adds `windows mcp servers: 42 (42 idle, 0 orphaned), 0.0 cores, 0.7 GiB private (42 read); 36 under wsl.exe
(pid 38052), 2 under claude.exe (pid 27852)` and, when there is advice, `vmmem advice: …`.

**Compatibility.** `schemaVersion` changes only on a breaking change; a field added later (like `verdicts`,
`productVersion`, `actions`, `capabilities`, `running` and `lastCleanup`) never bumps it, so a reader ignores keys it does
not know, treats an absent newer field as "update the daemon to see this", and reads an enum value it does not know as
unknown, never as a crash.

## Preview

```bash
wsl-care preview --all --json   # every cleanup row with its count and reclaimable bytes; schemaVersion 1
wsl-care preview --all          # the same, one line per row
```

`preview` asks Docker — read commands only: `version`, `system df [-v]`, `volume ls --filter dangling=true`,
`container inspect` through a template that names its fields (never a container's environment) — and answers one
row per cleanup of the 2026-10-02 one-time run, each with the age limit in force and the `auto` switch that lets the
timer run it: A4 unattached anonymous volumes, A5 stopped containers (A5Testcontainers apart), A6 dangling and
A6Unused unused images, A7 build cache, A8 (the npm cache) and A9 (the apt cache, disabled snap revisions) from the
daily folder walk of the last full run, with its age. Next to them: the
named volumes no container uses (kept — a person decides), Docker's own totals per type, and a hygiene audit
(containers logging without `max-size`, Docker Desktop's builder GC, forgotten buildx builders). Nothing is removed.

When Docker cannot answer, every Docker figure is `"available": false` with `docker.kind` —
`notInstalled`, `daemonStopped`, `socketRefused`, `timedOut`, `commandFailed`, `refused`, `unparseable` — and the
reason; never 0, and the exit code is still 0. Each Docker command has its own ceiling (10 s for the first probe,
2 min for `system df`) and is killed with its process tree when it passes it.

A4's age is the first time the daemon saw a volume unattached, kept in `/var/lib/wsl-care/volume-seen.json`. Only
a process that may write the state directory records it — root, on an installed machine (the timer); run as your
own user, `preview` reads the record, writes nothing and says `read-only` in `volumeSeen`.

## Collect — the full run

```bash
sudo wsl-care collect --json   # the timer's target: everything, recorded; schemaVersion 1
wsl-care collect               # as yourself: the same measurements, printed, NOTHING recorded ("read-only")
```

`collect` is everything at once: the fast snapshot of `status`, Docker's full numbers and the cleanup rows of
`preview`, `docker stats`, the distro's clock against Windows' (`powershell.exe`, its launch latency subtracted, which also
prints the Windows Time service's state) and against an independent reference (the HTTP `Date` of `clock.referenceUrl`, one
`curl --head`, else timesyncd when it is synchronised), the
health of the distro (failed units — `systemd.failedUnits` warns only for a unit NOT in `systemd.ignoredFailedUnits`, a list of
systemd unit names with the default `getty@tty1.service`, which hits its start limit on every WSL boot because WSL has no tty1; an
ignored unit is still named in the reason —, the journal's size and how far back it reaches, clock jumps, the kernel's page
allocation failures and OOM kills since the last run, time sync, `wsl-pro.service`, `discard` / `fstrim.timer`, whether
sysstat and atop still collect, whether the system asks for a restart, programs somebody forgot), the `.wslconfig` audit, once a day the folder sizes (`~/.npm`, `/var/cache/apt`,
disabled snap revisions, `~/git/_wt`, `~/.nuget/packages`, `~/.cache`, `~/.vscode-server`, `bin/` + `obj/` under
`~/git` — links never followed, a ceiling per folder; the build output in `~/git/_wt` is a part of that folder's row and not of
`~/git`'s, and a walk that was cut at its ceiling shows "at least" and no growth; `walk.repositoryFolders` adds folders), and the container starts of the last 24 h. Every threshold of
plan §4 is judged over it: `ok`, `warn`, `critical`, or `unknown` when the figure could not be read. The VM's memory
ceiling is shown against the recommendation `memory=36GB` in `.wslconfig` and is red above 90 % — the recommendation is
shown, `.wslconfig` is never written. The run detail's `health.wslConfig.advice` lists each line the file does not already
say — `[wsl2]` `memory=36GB` (`wslConfig.recommendedMemoryGb`), `swap=16GB` (`wslConfig.recommendedSwapGb`, 0 = no swap line),
`[experimental]` `autoMemoryReclaim=dropcache` — with what the file says now and the measurement behind it; it is advice for
you to copy, never applied. A file that already sets `memory=` gets no memory line: that size is your decision. Every command is a read; each has its ceiling.

Eight of those verdicts report what a person otherwise finds by hand; none of them stops or deletes anything:
- `kernel.oomKills` is critical when the MACHINE ran out of memory and a warning when only a limited group did — a unit, a scope or a
  container that hit its own limit; the reason names the group and how often. A kill counts as a group's only when the kernel's own
  summary of that kill says so. (If the journal lost the end of one kill and the start of the next, the two halves read as one.)
- `host.rebootRequired` warns while `/run/reboot-required` exists and names the packages; on a system that never writes that
  file it is `unknown`.
- `processes.runaway` warns about programs of `processes.runawayPrograms` (default `bash`, `sh`, `dash`, `zsh`, `tail`, `node`,
  `python3`, `dotnet`, `testhost`; an empty list turns it off) that have no living parent, no terminal and no systemd service above
  them, and used `processes.runawayCpuHours` (1–8760, 1) hours of CPU or are `processes.runawayAgeDays` (1–3650, 7) days old. AI
  agents, editor servers, language servers and .NET build servers are left out. It shows pid, program, user, age and CPU, never an
  argument.
- `disk.buildOutput` warns when the daily folder walk found more than `thresholds.buildOutputWarnGb` (1–100000, 100) GB in `bin` and
  `obj` under `~/git`; a walk that reached its ceiling below the limit is `unknown`.
  Without a folder `~/git` nothing is measured, and the value says so.
  `walk.repositoryFolders` names up to 16 more folders with repositories (none by default), for a server that keeps them outside the
  homes: `{ "walk": { "repositoryFolders": ["/srv/repos"] } }` in `/etc/wsl-care/config.json`. Without WSL interop root takes them
  only from that file. They are for this REPORT only: the setting gives no cleanup,
  `A24` included, a new folder.
  - Each has a row of its own, and the verdict judges all of them together with `~/git`. A folder named twice is
    counted once. One inside another folder that is measured is counted there, and its row says so. A bind mount of such a folder is counted for itself.
  - A folder that is missing, a link, unreadable, or not read to its end makes the verdict `unknown` and is named, unless the rest
    is above the limit already. Links in it are not followed.
  - They share the time limit of `~/git` (`walk.maxSeconds`), so a run may take no longer than before; the
    order of the list decides who gets the time first. A change shows after the next daily walk.
  - `/`, `/var` itself, and the system folders (`/etc`, `/usr`, `/proc`, `/run` and the like) with all in them are refused, and so is
    a relative path.
- `memory.swap`, when it warns, names up to three processes outside the containers that hold the most swap.
- `containers.noMemoryLimit` warns when a container without a memory limit holds more than `containers.noLimitWarnPercent` (1–100, 25)
  percent of the machine's memory. A small one without a limit is only counted in the reason.
- `tmp.entries` warns above `thresholds.tmpEntriesWarn` (100–100000, 10000) files and folders directly in `/tmp`.
- `tools.oldVersions` warns when one folder holds more than `thresholds.toolVersionsWarn` (1–1000, 5) versions of an agent CLI or an
  editor server (Claude Code, Codex, VS Code Server, Cursor Server). It names the folder and deletes nothing.
- `selfCost.*` say what wsl-care itself costs. They never colour the status bar.
  - `selfCost.cpu` warns above `thresholds.selfCpuSecondsWarn` (1–86400, 600) seconds of processor time in 24 hours, for all wsl-care
    services together. Commands that you or the extension start are not in it.
  - `selfCost.memory` warns when one service held more than `thresholds.selfMemoryPercentWarn` (1–100, 90) percent of its own memory
    limit. It is read once a second during a full run, without the cache that the kernel can take back.
  - `selfCost.state` warns when the records and logs of wsl-care hold more than `thresholds.selfStateMbWarn` (1–100000, 500) MB. The
    reason names the largest folder and, when a full run could read them, its disk reads and writes.
  - `selfCost.calls` warns when one account started the program more than `thresholds.selfCallsPerHourWarn` (1–100000, 300) times in
    any 60 minutes of the last day. The logs do not say who started a run: the extension, a timer or a person.

`daemon.update` names a newer published daemon release with both versions. It warns when this machine does not install that release by
itself: automatic updates are off, or the last one failed ([Automatic updates](#automatic-updates)). For it a full run asks
GitHub once (`api.github.com/repos/oleksandrdubyna88/wsl_care/releases`: no login, the fixed user agent `wsl-care`, nothing about
the machine). A request that failed is `unknown`, never "up to date"; a build without a release version is `unknown` too and asks
nothing. To turn the request off, set `update.check` to `false` (default `true`). `update.timeoutSeconds` (1–30, 10) and
`update.outputCapBytes` (262144–4194304, 4194304) bound it. All `update.*` keys are read from the machine configuration only.

Since E15.S1 the full run also starts a second fixed Windows PowerShell script (after the clock probe; never `status`, never the
watch) and records in the run detail's `health.windowsDisk` what it read: each distro's virtual disk and Docker's data disk
(size, sparse bit, last write), the lettered volumes with the disk each is on, the physical disks and their health, the
reliability counters' refusal (they need elevation, which wsl-care never asks for), the System log's storage events of the last
`disk.eventsSinceDays` (60) days counted per day, provider, id and disk (at most `disk.eventsMaxRead`, 5000, read, and at most
`disk.eventGroupsMax`, 500, groups printed — the report says when it cut them), commit and
Memory Compression, Windows' edition, build and install date, the machine id and the display adapters' problem codes. Its
ceiling is `health.windowsDiskTimeoutSeconds` (30).

**Which PowerShell the daemon uses** (E15.S1b). The clock probe always runs under Windows PowerShell 5.1 (`powershell.exe`,
System32). The disk script runs under the MSI PowerShell 7 (`C:\Program Files\PowerShell\7\pwsh.exe`) when the clock probe
verified it in the same run — a real file (no link) under the known Program Files folder, which the environment's
`ProgramFiles` names too, with a valid Authenticode signature from Microsoft — and under Windows PowerShell 5.1 otherwise.
The Store build of `pwsh` and its alias are never used: they are files the Windows user can replace. So `pwsh.exe` is
never taken from `PATH`: the daemon starts it only from `Program Files/PowerShell/7` on the mounted system drive. The run detail says
which one ran and why, in `health.windowsDisk.engine` (`program` — the file that was started —, `reason`). If the MSI pwsh
cannot be started, Windows PowerShell 5.1 runs the script instead and the reason says so. Both engines run the same fixed script; it pins
the module path and imports the Storage module from System32 by its absolute path, because pwsh 7 has none of its own.

**The virtual disks and the hosting volume** (E15.S2, a report: nothing acts on these). From those facts each full run judges every
virtual disk and records the figures in its detail's `disk` section; `status --json` carries the newest run's section as `disk`,
with its basis (`fullRun`, the run, its end, its age). For each disk: its hosting volume, what its guest uses, the GAP (file −
guest), its GROWTH per day since the previous full run and how much more it can grow. How the guest's usage is found
(`mappedBy`): `mount` — this distro's own `/` (its size is the disk's virtual size, so the possible growth is that size − the
file); `dockerDf` — Docker's data disk, by the `docker system df` the run already asks (Docker's own totals: an estimate, not the
filesystem); `none` — another distro, whose filesystem is not mounted here. This distro is found by its NAME, never by size: a
root `collect` started through `wsl.exe` (the panel's *Run full check now*) carries `WSL_DISTRO_NAME` and records it in
`/var/lib/wsl-care/distro-name.json`; the timer's run, a systemd unit without that variable, reads it back. Until the name is
recorded no distro is mapped, and the reason says how it becomes known. Seven verdicts (only a CRITICAL `disk.volumeFree` marks the status bar, below; the others never colour it):
- `disk.vhdxGap` warns when a mapped file is more than `disk.vhdxGapWarnGib` (1–1024, 20) GiB larger than its guest uses. Its
  value reads "file − guest = gap"; a distro file that is not sparse gets the advice, as TEXT, of compaction with WSL stopped (`wsl --shutdown`, then `Optimize-VHD` or `diskpart compact vdisk`, as an administrator — wsl-care never compacts) and the warning that sparse VHD is NOT advised (WSL disabled it after data-corruption reports, and a sparse VHDX cannot be compacted).
- `disk.vhdxGrowth` warns when a file grows faster than `disk.vhdxGrowthWarnGibPerDay` (1–1024, 10) GiB a day. Growth is the
  difference of TWO measured sizes of the same file, so it is unknown after the first run, and two sizes less than
  `disk.growthMinHours` (1–48, 1) hours apart give "too close to the previous measurement" (1 GiB in 10 minutes would read as
  144 GiB a day).
- `disk.hostFree` warns when a volume that holds virtual disks has less free than `disk.hostFreeWarnGib` (1–10240, 100) GiB, or
  less than the KNOWN possible growth of its files. While the possible growth of any file on it is unknown it is `unknown`, never
  `ok`: the value still shows the free space, and the reason counts the files whose growth is not known.
- `disk.wslc` (#272) warns when the disk file of a WSL containers session (`wslc`, containers without Docker) has
  `disk.wslcWarnGib` (0–10240, 200; 0 = never) GiB or more. Its value names every session's file and the memory of the container
  machine. The daemon finds the files on the Windows drive and does not ask `wslc.exe` for it. The file stays as large as it was when
  something in it is removed, until it is compacted.
- `disk.wslcInside` (#344) judges the free space INSIDE that disk: warn under `disk.wslcFreeWarnPercent` (1–90, 10) %, critical under
  `disk.wslcFreeCriticalPercent` (1–90, 3) %. The reason names what all images hold and the three largest volumes. A question to
  `wslc.exe` starts a virtual machine, so a full run asks only when that machine runs already; otherwise the verdict is `unknown` and shows
  the last figure with its date, never `ok` from an old one.
- `disk.volumeFree` (E19.S1) judges EVERY lettered Windows volume — not only the ones that hold virtual disks — from the same Windows
  disk sample, so D: running out of room is seen even when no VHDX lives there. Per volume it is an OR, critical first: **critical**
  when less than `disk.volumeFreeCriticalGib` (1–10240, 10) GiB is free or less than `disk.volumeFreeCriticalPercent` (1–90, 3) %,
  **warn** under `disk.volumeFreeWarnGib` (1–10240, 30) GiB or `disk.volumeFreeWarnPercent` (1–90, 10) %. The GiB floors apply only to
  a volume of at least `disk.volumeFreeAbsoluteMinSizeGib` (8–10240, 100) GiB; a smaller volume is judged by percent alone, so a 16 GiB
  volume with 12 GiB free does not warn for ever. A volume under `disk.volumeFreeMinSizeGib` (1–1024, 8) GiB — the keyboard's 29.7 MiB
  USB stick — or whose letter is in `disk.volumeFreeIgnoreLetters` (a list of capital letters, none by default) is not judged; the
  reason still lists it. Across volumes critical beats warn beats `unknown` beats `ok`: a volume whose size or free space could not
  be read makes the verdict `unknown`, never `ok`, and never hides a critical one. The value names the worst volume first
  (`D: 4.1 GiB free (2.1 %) — critical; C: 988.8 GiB free (41.2 %) — ok`). `status --json`'s `disk.lettered` lists every volume with its
  figures, level and the rule that judged it (`gib-or-percent`, `percent`, or `not judged: <why>`). Two programs read the volumes: the distro's full run (every four hours by default)
  and the Windows program (next paragraph). The extension shows the NEWER of the two readings, and the bar's tooltip says how old it is. **The status bar** gains a mark only
  when this verdict is critical: ` · D: low space` and the error colour, the tooltip's first line giving the volume's free space, its share
  and the reading's age; a warn stays in the panel's *Disk* section (*Windows volumes: worst free*), and a mark never lowers the bar's level.
- **`disk.volumeFree` on Windows** (#239). `wsl-care.exe status` judges the volumes itself, by the same rule and the same keys, and starts no
  process for it. It takes the sample that the Windows watch wrote (`%LOCALAPPDATA%\wsl-care\volumes.json`, see *Watch*); `basis.ageSeconds` is
  the age of that sample. When the sample is missing, can not be read, is dated in the future, or is older than
  `disk.volumeSampleMaxAgePeriods` (1–12, 3) periods of `mcpWatchdog.periodMinutes` (so 15 minutes), `status` reads the drives itself, and the
  reason starts with `read live by status`. Fixed and removable drives are read; network, CD and RAM drives are not. All drives together
  have `disk.volumeReadTimeoutSeconds` (1–8, 5) to answer. A drive that does not, or an empty card reader, is listed without its size, and
  the verdict is then `unknown` at best: `disk.volumeFreeIgnoreLetters` takes such a letter out.
  - **How fast a full volume is seen.** In about 7 minutes with the watch task installed: at most 5 until the next sample, and at most
    `wslCare.refreshSeconds` (120, and never less than 120 for the Windows program) until the extension asks. Without the task, in about 2
    minutes, for each `status` then reads the drives. When the task stops, the last sample counts for 15 minutes, so about 17. A watch that
    finds the run lock busy, or can not write, adds a period. The extension asks only while a VS Code window has the focus: with no window in
    focus nothing is said. It also works while WSL is stopped.
  - **Each program has its own settings file.** The Settings page writes the one in WSL. Limits or ignored letters that you changed there must
    also be set for the Windows program, for example `wsl-care.exe config set disk.volumeFreeIgnoreLetters E`.

- `disk.physical` (#230) is Windows' own health of every physical disk: `Warning` warns, `Unhealthy` is critical. `Unknown` counts only on a
  disk that holds, or may hold, a working volume: a lettered one of at least `disk.volumeFreeMinSizeGib`: a USB stick often has no health.
- `disk.events` (#230) warns about the storage errors in Windows' System log of the last `disk.eventsWarnDays` (1–60, 7) UTC calendar days,
  today included, on a disk that holds a working volume. One is enough of `disk` 7 (bad block), 52 (failure predicted) and 154 (hardware error); of `disk` 11, 51, 153 and
  `stornvme` / `storahci` 129 it takes `disk.eventsWarnCount` (1–1000, 3) together on one disk. Errors of another disk are named and do not
  warn. It is never critical, because an event names its disk by number and Windows can give a number to another disk after a restart: the value
  shows the model of the disk that has the number TODAY. Resets (129) without a disk warn as "a controller": their two
  drivers serve internal disks. Other errors without a disk make the verdict `unknown` when they, with those of one working disk, reach the limit.
  When `disk.eventsSinceDays` is shorter than these days, it decides, and the limit says so. When the read was cut inside these days and nothing warns, it is `unknown`, never `ok`.

Windows refuses the reliability counters without administrator rights, always, so there is no verdict of them, only the refusal in the run detail.
`gpu.adapters` (#230), from the same script, is critical when a display adapter has a Device Manager problem code other than 0. The meanings are in
`contracts/gpu-problem-codes.json`, which the extension's own table is tested against. The extension reads the adapters itself and more often, so its
alert and not this verdict speaks in the side panel.

The four older defaults are STARTING VALUES; only one comes from a measurement (2026-10-10): 20 GiB is under half of
the 43.7 GiB gap measured on Ubuntu's VHDX (D2/D3), so that measured case warns; 100 GiB is about 4 % of the 2.4 TiB system
volume (D1) — a floor, not a measured need; 10 GiB a day is not measured (D3 has only write volume, and writes are not growth —
the first weeks of growth figures calibrate it); 1 h keeps the extrapolation factor at 24 or below. The seven `disk.volumeFree*` defaults are STARTING VALUES too: D: was 30.6 GiB free four
days before it hit 0 (D1), and a worktree's build output is about 1.7–2.4 GB, so 10 GiB is four or five builds; on the 2.4 TiB C: the 10 %
floor warns at about 245 GiB, acceptable for a warning. The Windows binary's
`status` says the distro reads the virtual disks, and its `host.vhdx` points at the distro's `status.disk`.

**Before the evening** (E14 S5, a report: nothing acts on these):
- `memory.swapFree` warns when the swap LEFT is under `thresholds.swapFreeWarnGb` (4). The 2026-10-07 evening had 2.4 GB of
  12 GB left. A swap no larger than the key is judged by `memory.swap` only.
- `memory.committed` warns when what the kernel PROMISED (`Committed_AS`) is above `thresholds.committedWarnPercent` (80) of
  `MemTotal`. The evening was at 104 %, a calm machine at about 46 %. Linux over-commits, so this warns of promises, not of use;
  the extension's status bar therefore leaves it out (the panel lists it), while `memory.swapFree` colours the bar.
- A1's and A2's trigger reason also says whether memory pressure (PSI some avg60 above `thresholds.memoryPressureWarn`, the
  `wsl-care busy` rule) WOULD have fired them. Whether they fire does not change: the run records collect the evidence
  first.

**Windows memory pressure** (E15.S5, a report: nothing acts on these). Three verdicts, judged by ONE rule on both roads: the
Windows binary's `status` judges its own sample (`GlobalMemoryStatusEx`, the process list), and the distro's full run judges the
Windows disk script's `commit=` / `compression=` lines, so the distro's `status` carries `host.commit` and `host.compression` with
`basis: fullRun` and their age. On the Windows binary a sampled verdict replaces the carried one of the same id, and `host.vmmem`
(which nothing carries) is added after them, so a `status` never lists an id twice.
- `host.commit`: Windows' commit charge as a share of its commit limit ("charge of limit = %"). Warn above
  `thresholds.hostCommitWarnPercent` (50–99, 80), critical above `thresholds.hostCommitCriticalPercent` (51–100, 90). A layer that
  sets the critical value at or below the warn value is refused (a coupled limit).
- `host.compression`: the Memory Compression process's working set. Warn above `thresholds.hostCompressionWarnGb` (1–256, 8) GiB.
- `host.vmmem`: the WSL VM's working set as Windows sees it (`vmmemWSL`). Warn above the existing `wslConfig.vmmemAdviceGb`; its
  reason is the vmmem advice text itself. Only the Windows binary reads and judges it; the distro's `status` has no `host.vmmem`
  (the full run reads no vmmem).

A figure that was not read is `unknown` with its reason, never `ok`. The three defaults are PROVISIONAL starting values. Measured on
the owner's machine 4.4 h after boot under heavy agent load (2026-10-12): commit 68.8 % (the same on both
roads to 0.01 %), compression 6.0 GiB, vmmem 18.9 GiB. So the defaults stay quiet on a normal heavy day; the records of the full
runs calibrate them later. The extension's status bar colours on the `host.*` verdicts. For `host.commit` every view and the
notification take the newer of the two roads' readings (#358), so a critical charge shows at the next poll, also while WSL is stopped
(then as the mark ` · Windows: low memory`). Each road judges by its own settings file: a limit changed on the Settings page must also be set
for the Windows program, for example `wsl-care.exe config set thresholds.hostCommitWarnPercent 85`.

Recorded in this order: the run's detail `/var/lib/wsl-care/runs/{yyyy-MM-dd}/{runId}.json` (written whole or not at
all), then one line in `history.jsonl` that names it, then the run log is closed. Each run first reconciles: a detail
whose line is missing gets a line with outcome `interrupted`; a line whose detail is gone is reported *detail lost*. It
then keeps 90 days of history (a detail goes only after its line did) and 14 days of container-start files. One run at
a time (`run.lock`). Run without root it measures and prints the same, writes nothing, says `read-only: run as root to
record`, and logs to `$XDG_STATE_HOME/wsl-care/logs`.

**The timer's full run also acts.** When the timer starts `collect --timer` (its unit's `ExecStart` says so; `INVOCATION_ID`, which every descendant of a systemd unit inherits, is never read), the run measures, then — under
the same lock, before anything is recorded — passes every action through the action engine as the timer (see *Act*
below: each action's `auto` switch, trigger, idle wait and the first week's dry run decide), and records the measurement
and the actions in the SAME run: one detail (with a `timerPass` part listing every action's preview and result) and one
history line. A `collect` you start yourself, or the panel's *Run full check now*, measures only; a button's `act` is its
own run. An action that fails there is recorded and logged; the exit code stays 0.

`sudo wsl-care collect --detach [--json]` hands the same run to systemd and answers at once — see *Detached runs* below.

Exit codes: 0 recorded (or read-only) · 1 the run could not be recorded (the reason on stderr) · 2 usage · 75 another
run holds the lock · 70 a defect.

## Doctor

```bash
wsl-care doctor --json   # healthy: true|false, one check per part, the versions; schemaVersion 1
wsl-care doctor
```

Read-only: the configuration (observe-only is a problem), the state directory, the last run (older than the timer's
period plus `timer.lateSlackMinutes` — 5 h by default — or failed), lost run details, whether every unit drop-in still says
what the machine layer says (`unitConfig`), `wsl-care.timer` / `wsl-care-watch.timer` / `wsl-care-events.service` / `sysstat.service` / `atop.service`, whether
sysstat and atop wrote in the last 30 minutes, whether the events follower is current, and the versions of `wsl-care`,
Docker, systemd and the kernel. Root reachability is the extension's check (`notChecked` here). It exits 0 whatever it
finds; `healthy` is the verdict.

## Watch — the MCP servers every few minutes

```bash
sudo wsl-care watch --json        # what the watch timer runs as "watch --timer"; without the flag A19 never acts
```

The 4-hour timer cannot see an MCP server that burns a core with no log line (the evening of 2026-10-07: eight of them, 6.9
cores), because its readings are hours apart and a CPU figure over hours stops describing now. The watch (`wsl-care-watch.timer`,
every `mcpWatchdog.periodMinutes`, 5) takes THE run lock without waiting — exit 75 when a full run or an act holds it — and
records root's MCP CPU ledger (`/var/lib/wsl-care/mcp-cpu.json`: each server measured over the minutes since its previous
sample) and the agents' CPU history (A19's, A18's and A3's idle evidence). Then, only as `watch --timer`, with `auto.A19` on and
the timer's dry-run rules saying real, it runs A19 as a recorded `act` (trigger `timer`) on the servers it has not tried before
(`/var/lib/wsl-care/mcp-watch.json`, written BEFORE the act, given back when the act could not take the lock). A watch that stops
nothing writes no history line; during a dry run it only samples, and the full run's pass records what A19 would do. Exit codes:
0 sampled or acted (a failed action is in the act's record), 1 the act could not be recorded, 2 on the Windows binary, 75 another
run holds the lock, 77 not root. The timer's own full run now waits up to `requests.lockWaitSeconds` (30) for a lock the watch
holds for its seconds, instead of being lost to the next slot.

The watch has a second job. The kernel can fail to get a large block of memory while much memory is free, and then it refuses, for
example, a new connection between Windows and WSL. One WSL had 22 such failures in two days, in groups some minutes apart. So
`watch --timer` asks the kernel log for a `page allocation failure`, and runs A2 as a recorded `act`. It asks from the later of two
instants: the start of the timer's last completed full run, and the last failure check that A2 has answered
(`/var/lib/wsl-care/memory-watch.json`). The watch does this at most once in `memory.allocationFailureCooldownMinutes` (30); a later
failure waits and is not lost. The timer's full run looks from the same instant, so it does not compact again for a failure that A2 has answered. When A2 fails, the failure is not answered: the watch tries again after that time, or the timer's full run does, when it comes first. The watch needs `auto.A2` and no dry run, and no switch of A19. When the kernel log can not be read,
nothing runs, and `watch --json` says so in `memory.reason`.

A2 also runs at once in the timer's full run when fewer than `thresholds.order7ActBlocks` (4) free blocks of 512 KB or larger are left. Below
the same number `memory.fragmentation` is critical; below `thresholds.order7WarnBlocks` (32) it warns.

Compaction is not always enough. When failures are met three times in 24 hours, `kernel.allocationFailuresRecurring` warns, and its `reason`
names the next step for this machine: let the timer run A2, or `autoMemoryReclaim=dropcache` in `.wslconfig`, or more memory. It counts the watch's
compactions and the full runs that found failures, and takes the larger number, because both can speak of one failure.

**The Windows watch** (the task `\wsl-care\watch`, through `wsl-care.exe tasks run watch`) takes its own run lock in the same way. First it writes
the size and the free space of every fixed and removable lettered volume to `%LOCALAPPDATA%\wsl-care\volumes.json` (#239), one file,
overwritten each period. Then it records the CPU ledger of the Windows MCP servers and sweeps old run records. A sample that can not be
written is in `watch --json` (`volumes.reason`) and in the log, and the rest of the watch runs. The distro's watch reads no Windows volume.

An `act`, also one of the watch, does not change since when a full run counts failed allocations, OOM kills and clock jumps: always since
the last completed full run.

## Tasks render — the Windows runner's task XML (WR-D1)

```powershell
wsl-care.exe tasks render watch --json     # or: archive; without --json a person reads it
```

The first step of the Windows runner: the Windows binary renders the XML
of its two per-user scheduled tasks — `\wsl-care\watch`, at logon + `windowsTasks.watchLogonDelaySeconds` (60) and then every
`mcpWatchdog.periodMinutes` (5), and `\wsl-care\archive`, at logon + `windowsTasks.archiveLogonDelayMinutes` (20) and then every
`windowsTasks.archiveEveryHours` (4) — as you (`InteractiveToken`, `LeastPrivilege`, never elevated), running the staged copy
with `tasks run <task> --json`. The answer also carries the numbers it used, the summary lines Task Scheduler's read-back of the
XML must print, the Windows dry-run state (read without starting the week) and `registrable`: true only when the exe that
answered is a verified staged copy, `%LOCALAPPDATA%\wsl-care\bin\<sha256>\wsl-care.exe` whose bytes hash to its folder's name and
whose `stage.json` agrees — never the extension folder's exe. It registers nothing and writes nothing; staging, the supervised
run and the extension's buttons are later steps. Exit codes: 0 answered (registrable or not), 2 on the distro's binary, 78 while
a configuration layer is in error.

## Worktrees — where the space of your git worktrees went (E19.S3)

```powershell
'D:\work', 'E:\repos' | wsl-care.exe worktrees roots set --json   # the folders that HOLD your worktrees, one per line, on stdin
wsl-care.exe worktrees scan --json                                # read-only; writes %LOCALAPPDATA%\wsl-care\worktrees.json
wsl-care.exe worktrees roots clear
```

The Windows binary's report of the folders you choose (`worktrees.roots`, the parents of your worktrees; `config set worktrees.roots` is the same through the same
rules). A root must be a folder on a local fixed drive, not a drive root, not behind a link, not your profile or a folder around it, not in or around an AI agent's
folder or Claude's temporary folder, and not inside or over another root; the verb is all or nothing, and every path comes back with its own verdict. The scan
deletes nothing and starts no process but git's three read-only questions (below). For each direct child folder it says what it is from file reads alone — a worktree (locked or not), an orphan whose git folder is gone,
a worktree made inside WSL (a `/mnt/<letter>/…` pointer is read as the Windows folder it is; any other pointer is left alone as made elsewhere), a main clone, not
git — how long each worktree and orphan has been idle (`worktrees.idleDays`, 3: the newest write outside its build output, each build folder's own write and git's
admin files), and its build output (`bin`/`obj` beside a project file, `node_modules` beside a `package.json`), kept whole when it holds a nested repository or any
file that is not a build artifact (a database, a key, an `.env`, anything written after the build) — with that file named. A walk past `worktrees.scanMaxEntries` /
`scanMaxSeconds`, or an unreadable folder, leaves a folder unknown, never idle. `status` shows the report with its age and the verdict `worktrees.reclaimable`.

**What is reclaimable** is only what a cleanup would be allowed to delete: the logical bytes of the build-output folders that pass every check — idle folder, not
locked, nothing in them but build artifacts — and git's confirmation. For a candidate in such a folder the binary asks git three read-only questions: which working
tree is this (`rev-parse --show-toplevel`, which must be the folder itself), does it track a file inside (`ls-files`), and does an ignore rule cover it
(`check-ignore`, read per name, never by the exit code; a negated rule counts as not ignored). The report shows `a24` (worktrees) and `a24Orphans` (an orphan whose
repository is still there: "ignore rules confirmed; tracked files NOT checked"), and everything else under `retained` with the reason (recent, locked, tracked, not ignored,
git refused, …); when the scan had no git to ask, the figures are absent, never zero. The verdict warns above `worktrees.reclaimableWarnGib` GiB confirmed by git
(a figure below it that a budget or a git failure may have understated is `unknown`, never `ok`). Git runs with a clean environment (no home, no user or system
configuration, discovery stopped at the root), never changes a repository's index, and is the `git.exe` of `C:\Program Files\Git` only when no non-administrator could
replace it (or the one an administrator names in `worktrees.gitPath`, same rule) — never one found on `PATH`. Keys: `worktrees.gitPath` (machine layer),
`worktrees.gitTimeoutSeconds` (30), `worktrees.gitNamesPerCall` (64), `worktrees.gitCommandLineMaxChars` (7000).

## Busy — may an agent start heavy work now?

```bash
wsl-care busy --json   # state: calm | busy | unknown, reasons, the three PSI files, the load
wsl-care busy          # one line: "busy: PSI some avg60 cpu 28.5, io 1.2, memory 0; load 36.1 — cpu avg60 28.5 > 20 (…)"
```

It reads `/proc/pressure/{cpu,io,memory}` and `/proc/loadavg` and nothing else, in milliseconds. It does not walk the
processes, does not open the MCP window, reads no history and writes nothing but its own run log (every verb writes one, per
the logging rule); any user may run it. The state:
- **busy** when a pressure (PSI `some avg60`) is above its key: cpu `thresholds.cpuPressureWarnPercent` (20), io
  `thresholds.ioPressureWarnPercent` (10), memory `thresholds.memoryPressureWarn` (10). Each crossing is named with its value
  and key.
- **calm** when all three were read and none crosses.
- **unknown** when one could not be read (a kernel without PSI, the Windows binary).

The load is shown, never judged. `status` shows the same rule as the verdicts `pressure.cpu` and `pressure.io`, and the
extension's status bar takes `pressure.*` with `memory.*` and `kernel.*`, so it turns warn while the machine is busy. `memory.pressure` is a different question (has the VM been
struggling, avg60 or avg300) and keeps its rule.

**The agent-side contract.** Poll it before a heavy step: a build, a test suite, an install.

| exit | meaning | what the agent does |
|---|---|---|
| `0` | calm, or unknown (`state` says which) | go |
| `83` | busy (`machineBusy` in `contracts/exit-codes.json`) | wait with a bounded, JITTERED backoff — about 30 s, 60 s, 120 s, each ± 25 %, at most 10 minutes in all — then go anyway and say so |
| anything else | the signal itself failed (an old binary without the verb answers 2, usage) | say so in the session's log, then go: a broken signal never blocks work |

It is advice, never a lock or a queue: the daemon starts and stops nothing because of it. The jitter is what keeps twenty
waiting agents from all starting at the same second when the pressure falls.

A bash loop (bash for `$RANDOM`; it is safe under `set -euo pipefail`, never waits past the 600 s budget, and says what it is
waiting for):

```bash
#!/usr/bin/env bash
waited=0; step=30
while true; do
  rc=0; why=$(wsl-care busy 2>&1) || rc=$?
  if [ "$rc" -ne 83 ]; then
    if [ "$rc" -ne 0 ]; then echo "wsl-care busy failed ($rc): $why; going on" >&2; fi
    break
  fi
  left=$(( 600 - waited ))
  if [ "$left" -le 0 ]; then echo "machine still busy after ${waited}s; going on" >&2; break; fi
  pause=$(( step * (75 + RANDOM % 51) / 100 ))
  if [ "$pause" -gt "$left" ]; then pause=$left; fi
  echo "$why; waiting ${pause}s" >&2
  sleep "$pause"; waited=$(( waited + pause ))
  if [ "$step" -lt 120 ]; then step=$(( step * 2 )); fi
done
```

**Then run the heavy step at low priority** (E14 S4, measured 2026-10-09): `nice -n 19 <command…>`, and for `dotnet build`,
`publish`, `pack` or `run`, `--disable-build-servers` as well (an MSBuild worker already alive at nice 0 could otherwise do
the build's work at normal priority). `dotnet test` under the Microsoft Testing Platform does not take that option: build
first with it, then run the test executable (or `dotnet test --no-build`) under `nice -n 19`. In this WSL every session and everything it starts share one cgroup (`/init.scope`) and
the kernel has no autogroup, so `nice` really works there: a nice-19 loop got 1.4 % of a contended CPU beside a nice-0 one.
Do **not** use `systemd-run --user --scope -p CPUWeight=…`: it moves the job into another cgroup, where it got 7–21 times
MORE CPU than a session's process (three runs). No `wsl-care low` verb exists, because `nice` already does the job; `ionice` and
`IOWeight` have nothing to act on (every disk's scheduler is `none`, `io.cost` is not configured).

## Events follow — container starts

```bash
sudo wsl-care events follow          # the wsl-care-events unit's target: runs until SIGTERM / SIGINT
sudo wsl-care events follow --once   # catch up (markers, one backfill) and stop
```

Docker forgets: its event buffer is in memory and short (91 seconds of healthcheck events when measured here), and
`docker ps` forgets removed containers. The follower records every container start (image, name, Testcontainers label)
in `/var/lib/wsl-care/container-starts/{yyyy-MM-dd}.jsonl`, with markers that say how far the record is complete. When
Docker is down it waits in the process — 5 s, doubling to 5 minutes — and writes nothing until Docker answers; then ONE
backfill recovers what Docker still holds, and whatever it cannot prove it holds is ONE `gap` marker with its reason.
A 24-hour count that overlaps a gap is **partial** and names it, until a whole 24 h lies after the gap. It exits 0 on
a signal (writing its stop marker), 1 when it may not write the state directory, 75 when another follower runs, and
otherwise only on a defect — so `Restart=always` does not cycle while Docker is merely down.

## Act — run a cleanup

```bash
sudo wsl-care act A4,A5 --preview --json       # what they would do, from LIVE state; nothing run but reads, nothing written
sudo wsl-care act A5,A4 --confirm --json       # do it (in the fixed order A5 -> A4): one run at a time, recorded
sudo wsl-care act A4 --confirm --manual --only shown.txt --json   # the panel's button: only the volumes its preview SHOWED
sudo wsl-care act A27 --confirm --only keys.txt                    # the same for A27 (files) and A26 (images): only those with these keys
wsl-care act A10 --preview                     # as yourself: refused whole ("needs root", exit 77) - nothing read, nothing written
```

Every answer names `productVersion`. A4's preview answer carries `shown` — EVERY volume name it selected (the 20
`items` are for reading; `shown` is what a button sends back, at most 10 000 — past that `shownTruncated: true`, and only
the shown names go). `--manual` (the panel) and `--timer` (the systemd timer) are exclusive: both together are refused. A
confirm cut off by a signal — Ctrl+C, SIGTERM, or SIGHUP when the terminal or the `wsl.exe` that started it goes away —
kills its child and records itself `interrupted` naming the signal: the action it was on is `interrupted` (with what Docker
had already confirmed removed, for A4 / A5), the actions it never reached `interrupted / not run`; it exits 130.

Every `act` runs as **root** (the timer is root; the panel's button reaches root through an argv allowlist). Started by
anyone else it refuses the whole run before the lock or any state is touched. A destructive run from the CLI needs
`--confirm` — the button passes it after you confirmed the preview, together with `--manual` (the run is recorded with
the trigger `manual`; a terminal's as `cli`). Every action previews from LIVE state, removes only what it re-checked,
counts an object already gone as *already gone* (not a failure), and MEASURES what it freed:

| Action | What it runs | Freed is | Notes |
|---|---|---|---|
| `A4` | `docker volume rm <64-hex>…` — never `prune` | the `system df -v` sizes, read just before, of exactly the volumes Docker confirmed | anonymous volumes only, unattached, no `wsl-care.keep=true`, first seen ≥ `volumes.anonymousOlderThanDays` ago; refuses on Docker < 23 or an unreadable version; a button run removes only the volumes passed with `--volume <name>` (repeatable) / `--only <file>` (one name per line) and refuses without them |
| `A5`, `A5Testcontainers` | `docker rm -v <id>…` — never `-f` | the confirmed containers' layers + their anonymous volumes Docker no longer lists | stopped ≥ `containers.stoppedOlderThanDays` / Testcontainers ≥ `containers.testcontainersOlderThanHours`; keep label respected; **`A5` never takes a container of a docker compose project** (the `com.docker.compose.project` label — a stopped dev stack is the project's, and its anonymous volumes would go with it): it counts them in a note, "containers of a docker compose project (kept — compose owns them)", and `wsl-care preview --all` names the projects (at most five, then `more: N`; `--json` carries them as the note's `names`); the panel shows only counts, no note and no names. `A5Testcontainers` is unchanged: a Testcontainers compose module's containers carry its label and are taken |
| `A6`, `A6Unused` | `docker image prune -f` / `-a -f --filter until=<h>h`, both with `--filter label!=wsl-care.keep=true` | Docker's own "Total reclaimed space" | never an image any container uses; no prune when the preview selects nothing |
| `A7` | the timer: `docker builder prune -f --max-used-space <buildCache.maxGb>GB` (or `--keep-storage`, whichever THIS Docker's help lists); a button: `-a -f` | Docker's own "Total:" | waits for an idle machine |
| `A8` | `npm cache clean --force` as the target user | `~/.npm` walked before and after | npm not installed = a skip |
| `A9` | `apt-get clean`; `snap remove <name> --revision=<n>` of revisions STILL disabled | `/var/cache/apt` before/after + the snap files gone | a missing tool skips its part |
| `A10` | `journalctl --vacuum-time=<journal.keepDays>d` | the journal files gone after | archived files only |
| `A11` | `SIGTERM`, `SIGKILL` after 10 s — by pid AND start time (a `pidfd`), never by name | memory, not disk (not counted) | **on by default since E14 S3b** (the owner's decision of 2026-10-09; before it, off), and the daemon's dry-run rules (`dryRun`, the first week) still decide whether the timer ends anything or only records what it would; default families `dotnet-build-servers`, `testhost`, `language-servers`; only suspects: orphaned, in `processes.families`, older than `processes.idleOlderThanHours`, no terminal, not root's — and only the TARGET user's processes (no single target user: no suspects) — no CPU in a 5 s window and none since |
| `A18` | the same signals, of the target user's ORPHANED AI-agent processes (claude, codex, gemini, …) — a **button only**: the timer never selects it, whatever any setting says (it has no `auto` switch); a button run ends only the processes its preview SHOWED (`--process <pid:start>`, each still eligible) | memory, not disk (not counted) | only when ALL hold: the `ai-agents` family, the target user's, re-parented to init (never a `systemd --user` service), no terminal, no child process, attributable to one catalogue agent whose session layout is confirmed and whose program resolves into that agent's own install, **no CPU for `processes.aiAgentsIdleHours` (default 4 h) measured** — the timer's full runs record each such process's CPU by pid + boot + start time, on the wall AND the monotonic clock, in `/var/lib/wsl-care/agent-cpu.json` (0600), so the first runs end nothing and a gap or a clock jump restarts the wait — an environment that moves no agent home, and sessions of that agent found, none written in the same window; each re-read just before its signal |
| `A19` | the same signals, of the target user's IDLE or BUSY-WITHOUT-ACTIVITY MCP servers (`coai-mcp` and `playwright-mcp`, the watched catalogue, and the user's own `mcpServers.programs`; Playwright at work keeps a browser child, which keeps it) — a button AND the timer: `auto.A19` is **on by default** (the owner's decision of 2026-10-08), and the daemon's dry-run rules (`dryRun`, the first week) still decide whether the timer stops anything or only records what it would; a button run stops only the processes its preview SHOWED (`--process <pid:start>`) | memory, not disk (not counted) | only when ALL hold: an instance of a watched MCP server (the PROGRAM is the server — an agent is never one), the target user's, never root's, no terminal, no child process, the process the snapshot saw, and **no CPU for `mcpWatchdog.idleMinutes` (default 60 min) measured** by identity over the same CPU history A18 uses (which now records the MCP servers too) — `mcpWatchdog.orphanIdleMinutes` (default 10) for a server re-parented to init (its agent died) — but never an orphan of a user-listed program, whose name may then be another program's; on the 4-hour timer that is a floor (a server is stopped at the first run that sees it unchanged since the previous one); the agent's session may need `/mcp` to reconnect a stopped server. **Busy half (E14 S2b):** with the same guards, a server busy without a log write for `mcpWatchdog.busyMinutes` (default 30) — an unbroken chain of interval readings in ROOT's CPU ledger, each no further apart than `mcpServers.cpuIntervalMaxMinutes` (20), the newest no older than that; never a user's ledger — is a target too; its signal keeps the identity, account and terminal re-checks and drops only the CPU one (a busy server moves its CPU by definition). The watch (*Watch*, above) makes both halves act within minutes |
| `A13` | `runuser -u <you> -- /opt/wsl-care/bin/wsl-care archive preview / reach / run --budget-seconds <n> --run-id <runId> --json` — the product's OWN root-owned binary, run as YOU; root never opens a session file nor the archive | the bytes the removals took from the agents' folders after their copies were verified again — **moved**, not deleted | acts only with `archive.baseFolder` set; the timer waits for idle unless a session is close to its agent's own deletion; its run takes the run limit's slack (at most `archive.runBudgetMinutes`); the run detail names agents and counts, never a session — `archive list --run <runId>` (as you) names them |
| `A20` | `runuser -u <you> -- /opt/wsl-care/bin/wsl-care archive restore --entry <id>,… --json` | nothing (a restore frees nothing) | a **button only**: restores only the entries its preview SHOWED (`--entry <id>`, or `--entry -` with the ids on stdin, one per line — what the extension sends; each judged again), verified ones removed at their source; at most `archive.maxRestoreEntries` per press |
| `A12` | deletes the Playwright browsers no project's `browsers.json` references; `dotnet nuget locals http-cache --clear` as the user | each folder before, counted when gone | a button only; refuses the Playwright part when what is referenced cannot be told |
| `A14` | deletes VS Code / Cursor / Windsurf server builds no process uses, keeping the newest 2, and `.obsolete` extensions | each folder before, counted when gone | every delete judged by the deletion policy |
| `A17` | `pnpm store prune`, `uv cache prune`, `pip cache purge` as the target user | each cache before/after | `cargo sweep` is not run (it would delete under `~/git`); Gradle prunes its own caches |
| `A24` | `runuser -u <you> -- /opt/wsl-care/bin/wsl-care build-output scan / clean --run-id <runId> --budget-seconds <n> --json`: the product's own binary as you, never root in your folders | the size of each file, counted when it was removed | **off by default**: the one cleanup that deletes under `~/git`. It takes the `bin` and `obj` of a .NET project together, when the newest file in both is at least `buildOutput.olderThanDays` old and **every** file is proven to be one a build writes again: named by the SDK's own record of the build and not later than the last write of that configuration, or the same bytes as a tracked source, a package or the SDK, or, in `obj`, one of the names that only the SDK gives (such as `App.AssemblyInfo.cs` or `project.assets.json`). Any other text in `bin` than the SDK's own manifests needs the same bytes. An edit by hand of a file that only a build writes is not noticed when a later build of that configuration covered it. It keeps a project when git tracks a file there, when no `.gitignore` of the repository covers the folder, when there is a database, a key, an `.env` file, a link or a `publish` folder inside, when a process of yours is seen to use it, or when a service file, one of the usual shell start-up files or an MCP setting of a known agent names it. Processes that hide their files are counted in the preview. A run judges afresh, once more right before each removal, and is not bound to the list its preview showed. Linux removes by name, so a file that another program puts in the place of an old one in that very moment is lost. Programs of other accounts and of containers are not seen. The timer: above `buildOutput.minGb`, on an idle machine. Not built for the Windows side |
| `A25` | `wslc.exe --session <your session> container remove <64-hex>`, one at a time, never forced | the used space on the disk of WSL containers before and after | **off by default**. Containers of WSL containers (`wslc`, without Docker) that stopped, and were not used for `wslContainers.unusedDays` (7–3650, 30) days. Files that exist only inside them are lost; their volumes stay. Kept: the label `wsl-care.keep=true`, a compose project, every state but stopped and created. Each is asked about again right before |
| `A26` | `wslc.exe --session <your session> image remove --no-prune sha256:<64-hex>`, one at a time, never forced | the same | **off by default**. Images that no container has and from which none was made for `wslContainers.unusedDays` days. Kept: an image with the label, with more than one name, one whose last use is not known or was not watched for so long, and one that was built here (it may exist nowhere else) unless `wslContainers.removeLocalImages` is on. A run that is not the timer's removes only images of the shown list (`--only`), and there you may choose an image that was not watched for so long |
| `A27` | inside your session, one fixed `find <volume>/_data -xdev -type f -links 1 -size +… -atime +… -mtime +… -ctime +… ( -inum … -path … -o … ) -delete` | the sizes of the files that it printed as removed | **off by default**, and without work until you name a volume in `wslContainers.volumes` (none). Files of `wslContainers.minFileMb` (10–100000, 100) MB or more that were not read and not changed for `wslContainers.unreadDays` (7–3650, 30) days, at most `wslContainers.maxFiles` (1000) in one run, the largest first. See [WSL containers](#wsl-containers) |
| `A1` | `sync`, then `sysctl -w vm.drop_caches=1` (never another value) | memory, not disk: the page cache and `MemAvailable` before/after | the timer: `MemAvailable` below `thresholds.memAvailableActPercent`, or a page cache above 12 GiB with less than 30 % available; waits for an idle machine on the timer |
| `A2` | `sysctl -w vm.compact_memory=1` | the free 512 KiB (order-7) blocks before/after | the timer: after A1 ran, or AT ONCE — without waiting for idle — when no order-7 block is left or the kernel logged a `page allocation failure` since the timer's last full run. The five-minute watch asks the kernel log too |
| `A3` | `dotnet build-server shutdown` as the target user | the build servers gone after (memory, not disk) | the timer: a server alive for `buildServers.idleHours` AND none used CPU for `buildServers.idleMinutes` (default 60, measured by identity over the timer's CPU history, which now records the build servers too — the command stops every server at once, so one that works, or one not measured yet, holds the timer; on the 4-hour timer the window is a floor); refused while any `dotnet build`, `test` or `run` is alive, a button too (a button is not held by idleness) |
| `A15` | `fstrim -av` | what fstrim reports trimmed per filesystem (returned to the VHDX) | the timer: weekly, only without `discard` on `/` and with `fstrim.timer` off; waits for an idle machine |
| `A16` | `chronyc makestep` (chronyd running) or `hwclock -s` | the clock offset before/after | skipped when time sync reports synchronised or the clock agrees — and, since 2026-10-08, unless an independent reference shows the step brings the distro CLOSER to true time: a wrong Windows clock, or no reference at all, is never stepped to; the timer: once per drift seen on two observations 5 minutes apart (`clock.maxDriftSeconds`); at most once an hour |

#### WSL containers

`A25`, `A26` and `A27` clean what WSL containers no longer use. They work in the session of your Windows account alone, started from the
distro; an elevated one is refused, because it has other containers.

- **Who starts the virtual machine.** Every question to `wslc.exe` starts it: about 4 seconds and 1 to 2 GB of memory, and it stops about 30
  seconds after the last work. `status`, `preview --all`, the watch and the verdicts never start it. The timer may start it once in
  `wslContainers.everyDays` (1–90, 7) days, and never with `wslContainers.startMachine` off; a machine that runs is looked at in every full
  run. One race stays: when the machine stops between our look at Windows and the question, the question starts it again. Your own
  `act … --preview` and `--confirm` start it too.
- **The first week of each cleanup only records**, also when the first week of wsl-care is over. It begins when the timer first has something
  to show, and the record names it. In `A27` each volume has a week of its own, and a volume in its week is shown with its files beside one
  that is cleaned already. The week begins again when the switch was off, when the timer did not ask for 14 days, or on another disk.
- **What is known about the last use.** Docker keeps none for an image and none for a container that is gone. wsl-care takes what the disk
  still says and what its own looks saw (`/var/lib/wsl-care/wsl-containers.json`). **What was before the first look is not known**, so `A26`
  and `A27` of the timer remove nothing until `unusedDays` or `unreadDays` (and one) have passed since it; the same after that file was lost
  or damaged, on another disk, and after you set a longer age than before. For a volume the preview names the first day on which the timer can
  remove something, as long as no container runs there unseen until then; for images it only counts those that were not watched for long enough.
  You can still choose images and files yourself: the preview lists them with their last known date and says that later uses are not known. Images that you remove must be downloaded again, so one that has no registry to come from is not offered.
- **The date of a read can be wrong**, and wsl-care then counts the later date:
  - Linux writes it about once in a day, so one day is added to the limit.
  - **A container that mounts the volume read-only (`:ro`) reads without leaving a date.** The timer leaves a volume alone for
    `unreadDays` after such a mount was seen, and after **any** container came or went that nobody can account for: then any volume may have
    been read. Docker's own events account for it only while the virtual machine goes on running. So **on a PC where new containers are made,
    the timer cleans only the volumes in `wslContainers.writableVolumes`; the others are for you to clean by hand**. That setting names the
    volumes, among `wslContainers.volumes`, that you never mount read-only. A read-only mount that is seen counts more than the setting.
  - A program that maps a file, as model servers do, leaves one date at the start and none after it. A file that was read after a container
    with its volume started counts as used until that container ended.
  - You can still choose files yourself: the preview says what is not known.
- **What A27 never touches:** a volume that is not named, one that a running container uses, one that a container has as the folder of an AI
  agent, one where reads leave no date, a store of Docker or containerd (`overlay2`, `io.containerd.*`, `docker/registry/v2` and the like), the
  files of a git repository (a folder with `HEAD`, `objects` and `refs`; large files checked out beside its `.git` are not protected), what is
  recognised as a database, one that containers had at more places than wsl-care can remember (1000 for all volumes), and files that
  `wslContainers.keepFiles` matches (`*` and `?`; by the name of the file, of a folder above it, by its path, or by the name of a link in the
  volume that leads to it). Name there what you made yourself: a volume may be the only copy.
- **What A27 cannot see**, so do not name such a volume, or keep its files by a pattern:
  - A store that names its models only inside a list file, as Ollama does (`manifests/…` names `blobs/sha256-…`): a pattern with the name of
    the model matches nothing there. Keep `blobs`, or a single `sha256-…`.
  - A database is recognised by the names of its files. Names that only a database server uses, such as `PG_VERSION`, `ibdata1` or `*.db-wal`
    (PostgreSQL, MySQL, MongoDB, RocksDB, Lucene and others), keep the whole volume. Names that many programs use, such as `*.db` or `*.sqlite`,
    keep the whole volume from the timer, because such a file can point to content anywhere in it; the record names the file. By hand you can
    choose files outside its folder, and the preview warns that they can belong to that database. At the top of the volume such a file keeps
    all of it from you too. `Thumbs.db` counts as nothing. A database with other names is not recognised.
  - A link from another volume or from inside an image; a program that asks Linux not to write the date (`O_NOATIME`); a container that was
    given the folder of the volume by its path and is gone before a look.
- **A run of `A26` or `A27` that is not the timer's** removes only images or files from the list that it gets, and refuses without one:
  `act A27 --preview --json` answers each file with a `key`, and `act A27 --confirm --only <file>` takes the keys, one per line; the same for
  `A26`. A file that was read, changed or moved after the preview has another key and stays, and so does an image that got another name or
  another last known use. `A4`, `A26` and `A27` each need a run of their own when it carries such a list.
- When the clock in the session differs by more than 5 minutes, or one answer cannot be read, nothing is removed.

As root, every per-user path — the daily folder walk, the caches above, the user configuration layer — is the
**target user's** home (`/etc/wsl.conf` `[user] default=`, else the single login account), never root's; when the target
is ambiguous the user layer is skipped. In WSL the timer then runs no action at all (a switch you turned off in your layer
cannot be seen, and a default must not turn it back on). On a server the timer still runs the cleanups of the machine itself
(`A6`, `A7`, `A9`, `A10` and the like): there the machine layer alone decides about them, so switch off in `/etc/wsl-care/config.json` what must not run. That also
holds for a server that had an older version, where the first week's dry run may be over already. `status` names the actions that
the timer leaves out (`timerSkips`). A button's machine-scoped actions run in both cases, every user-scoped action refuses
naming the accounts (set `[user] default=` in `/etc/wsl.conf`, or `install.sh --set-default-user <name>`). `config set` / `config reset` refuse to run as root for the target user (a
root-owned file would lock them out of their own settings) with exit **81**: run them as yourself.

**A tool's own configuration can move its cache.** `npm` (`~/.npmrc` `cache=`), `pip` (`pip.conf` `cache-dir`), `uv`
(`uv.toml`) and `pnpm` (`store-dir`) read their configuration files from the user's home, and A8 / A17 run them as that
user. So before its own cleanup each tool is ASKED where its cache is (`npm config get cache`, `pip cache dir`, `uv cache
dir`, `pnpm store path`); a cache inside an AI agent's folder — or an answer that cannot be read — means that tool is not
run, said in the run. Not seen: a cache moved only by a variable in the user's shell — the tools run with a clean
environment, so such a variable does not apply to them either.

What a run does, in order: takes THE run lock (`/run/wsl-care.lock`, shared with `collect` — the second one refuses
with exit 75 and waits for nothing); sweeps a `running.json` a dead run left (recorded as `interrupted`) or refuses when
a live run is still acting (75) or has stopped beating (**wedged**, 76 — nothing is ever killed automatically); then for
each action: the live preview, its gates, the run, the measured result; a failing action is recorded and the run goes
on. While it acts, `/var/lib/wsl-care/running.json` names the action, the pid and its start, and a heartbeat every 5 s.

Under the systemd timer (`--timer`) each action also needs its `auto.<A#>` switch and its trigger, heavy
actions wait for an idle machine, and the timer **runs dry for its first 7 days** (from its first action pass, recorded
in `/var/lib/wsl-care/first-timer-run.json`) and for as long as `dryRun` is on — a dry run previews and records what
it would have freed. A button never runs dry.

Every command any action or collector starts passes ONE filter first: the never-list (no shell anywhere, no
`docker system prune` / `docker volume prune`, no `vm.drop_caches` but 1, no `git worktree prune`, no `wsl --shutdown`,
no delete by command, no path under `~/git` or an AI agent's folder as an argument, …) and then deny-by-default — only an argv a
component declared as a template runs. A tool run as the target user goes through `runuser -u <user> -- <full path>`
with a clean environment.

Exit codes: 0 previewed / recorded · 1 not recorded · 2 usage (unknown or unbuilt action, the other side's action) ·
3 an action failed · 75 busy · 76 wedged · 77 needs root · 78 observe-only (an invalid configuration layer) · 130 interrupted.

### Detached runs — what the panel's buttons use

```bash
sudo wsl-care act A10 --confirm --manual --detach --json          # answers {"result":"accepted","runId":…,"unit":"wsl-care-act@<runId>.service"} at once
printf '%s\n' <64-hex>… | sudo wsl-care act A4 --confirm --manual --detach --only - --json   # A4's shown list on stdin
sudo wsl-care collect --detach --json                              # the full run, the same way
wsl-care runs show <runId> --json                                  # follow it: queued → running → done / refused / interrupted
sudo wsl-care act --stop <runId> --json                            # a WEDGED run only: systemd stops its unit
```

A confirm started from a window that may close (a VS Code reload) must outlive it, so `--detach` never runs the work
itself: it writes the REQUEST `/var/lib/wsl-care/requests/<runId>.json` (0644, created exclusively — the persisted
*queued* state `status` and `runs show` read) and runs `systemctl start --no-block wsl-care-act@<runId>.service`, the
template unit this install ships, whose `ExecStart` is `wsl-care act --request <runId>`. That run re-reads the request
through the same hardened reader `status` uses (root's, no group / other write, at most 1 MiB, validated), records
itself under THAT run id, and removes the request once its `running.json` stands. When another run holds the lock it is
recorded `refused` with the reason — never a silent busy. Every root run (`collect`, `act --request`) first sweeps the
request folder — and so does every `--detach`, under the lock: a request whose run has a history line only loses its file; one
older than 60 s on the monotonic clock (or written in an earlier boot) whose unit has no queued job and is not active is
recorded `interrupted` and goes; one that cannot be used is recorded `refused` and goes. `--only -` reads the shown list from stdin under the
same 1 MiB cap and a 10 s ceiling for the end of input. There is no synchronous fallback: without systemd a detach is
refused (69). At most 32 requests wait at once (73). `act --stop` asks systemd to stop a wedged run's unit — only when
its process lives in `wsl-care.service` or its own `wsl-care-act@<runId>.service`; SIGTERM lets it record itself
`interrupted`, and one that is still there after 90 s is killed and recorded by the next root run's sweep with that reason.

A request an earlier boot left behind is reported `dead` by `status` (`interrupted` by `runs show`) until the next root run
records it. An upgrade waits at most 10 minutes for a run in flight, saying so every 30 s; when the installed binary cannot
answer at all, `WSL_CARE_INSTALL_SKIP_RUN_WAIT=1` skips that wait.

A start that times out asks the unit: accepted when systemd holds the job, `result: unknown` (exit 0, the request kept) when
its state cannot be read. Nothing the daemon writes is group or world writable, whatever the umask.

Exit codes of the detached verbs: 0 accepted / unknown / recorded / stopping · 2 usage, or nothing to stop · 69 no systemd · 71 the
unit would not start (its request removed) · 73 the request budget is full · 75 / 76 / 79 busy / wedged / state unreadable
(at `--request` time RECORDED as `refused`, and a success for the unit) · 77 needs root · 80 no request names the run
(a no-op).

## Logs and runs — what the runs of a period did

```bash
wsl-care logs --json                              # today (UTC): freed per action and in total, runs with/without a cleanup, max/min
wsl-care logs --period yesterday
wsl-care logs --period 2026-10-01 --action A4     # one UTC day, one action, every volume it removed
wsl-care runs --period 2026-09-28..2026-10-02 --json   # every run of a range: trigger, outcome, dry run, actions, freed
wsl-care logs --from 2026-10-02T00:00:00+03:00 --to 2026-10-03T00:00:00+03:00 --json   # a LOCAL day, as two instants
wsl-care runs show 20261002T040000Z-1234 --json     # one run: its state, every object removed and not, commands and exits
```

Read-only: anyone may ask (no lock, nothing written). A run belongs to the UTC day it started. `logs` answers the Logs
page: what was freed in total and per action (with object counts), how many runs did and did not clean anything, the
dry runs apart with what they would have freed, the runs by trigger (timer, button, terminal), the run that freed the
most and the least, each recorded figure's maximum and minimum with its time (`MemAvailable`, page cache, swap, `/`,
Docker reclaimable, container starts) and, per cleanup, every object it removed — and those it did not, with why — from
the run's detail file. Memory actions (A1, A2, A3, A11, A18, A19) free no disk and count no bytes. Periods: `today` (the
default), `yesterday`, `yyyy-MM-dd`, `yyyy-MM-dd..yyyy-MM-dd` (UTC days, at most 366) — or `--from <instant> --to
<instant>`, two RFC 3339 instants with their offset spelt out (`Z` or `+03:00`; a bare date or a time without an offset is
refused, never read in this machine's zone), half-open (from inclusive, to exclusive), at most 366 days: how a client asks
for a LOCAL day, which crosses UTC midnight. `runs` lines carry the `metrics` their history line recorded (a full run's
`MemAvailable`, page cache, swap, `/`, Docker reclaimable, container starts; none for an `act`), and its `kind`: `collect` for
a full check — whatever started or ended it — or `act`; a line's `actions` list only what its actions did, so a full check
that never reached its actions (refused, cut off, swept) has none. A line written before `kind` existed, or whose kind
cannot be known — a request that could not be read, an orphaned run whose detail cannot be read or is of a kind this
version does not know, a dead run whose running state named no kind (and was not an older full check's) or one this
version does not know — has no `kind`. A kind this version does not know (written by a newer version, met after a
downgrade) is answered as written and never taken for `collect` or `act`; the line still counts, and `runs show` answers
such a run's detail as `unreadable` with a `detailProblem` saying why.

`runs show <runId>` answers one run: `done` (with its history line and its detail — every action, every object it removed
and did not remove, every command it ran and its exit), `refused`, `interrupted` (also a run whose process died before
anything recorded it), `running` (its `running` block), `queued`, or `unknown` (nothing names it — never existed here, or
older than the 90-day retention). An action's `run` in the detail lists the first 20 objects it did not remove (`preview.maxItems`). The
Windows TEMP cleanup (A23) also counts all the entries that stayed because a program holds a file in them open: `keptInUse`, in `run` and in
the action of the history line, which `runs` answers too. Only a sharing or a lock violation counts: for "access denied" Windows does not
say whether a program uses the file. The field is absent for other actions, for a dry run and in a record of an older daemon. Read-only like `logs`. Exit codes: 0 answered (an empty period, an unknown run too) ·
2 a period or a run id that is none of these · 4 the history exists but cannot be read.

`runs export -` is for a program that collects the runs of many machines. It reads one JSON object from stdin and answers one page:

```bash
echo '{"schemaVersion":1}' | wsl-care runs export -
```

The object may name `from` (an instant), `after` (the `next` of the page before) and `held` (the runs the collector has: `runId`, `state`,
`source`, `redaction`). The page has `runs`, each with its history line and its `detail`: a `state` (`complete`, `none`, `lost`, `tooLarge`,
`unreadable`), the digest of the file (`source`) and, when complete, the text packed with gzip in base64url (`gzip`) with the digest and the
length of the unpacked text. `next` is absent on the last page; `oldestKept` is the start of the oldest run this machine still keeps.

- A run that the collector holds complete is not sent again while its file is the same, nor after the file is gone.
- A detail written before daemon 0.9.0 kept the texts of commands as they were. Its texts go through the redaction rule when it is exported;
  the file on this machine is not changed.
- `source.id` is a random id that the first recorded run writes to `source-id.json` in the state folder. Without it nothing is exported, and
  `problem` says so (exit 0: the next recorded run writes it). A history or an id that cannot be read is exit 4. `status --json` has the same `source`. Copied servers answer with one `source.id` and different `bootId`s; `sudo wsl-care source renew` on one of them gives it an id of its own; its records stay, and are collected again under the new id.

The `store` verbs keep the runs of many machines in one database on the PC where VS Code runs. The extension calls them; each answers JSON.

```bash
wsl-care store request --source <id> | ssh server wsl-care runs export - | wsl-care store add - --name server
wsl-care store status
```

- The file is `history.db` in `%LOCALAPPDATA%\wsl-care\history`, on Linux in `~/.local/share/wsl-care/history`, on macOS in
  `~/Library/Application Support/wsl-care/history`. After a move `store status` says where it is. The file is opened by the SQLite that the system has: `winsqlite3.dll` on Windows, `libsqlite3.so.0` on Linux.
- `store request` writes the request for a machine: everything except what the database has of it (it names the 4,000 newest of them;
  one that it does not name may come again). `store add` stores a page whole or not at
  all, and answers the `next` request while the machine has more.
- A run that is held complete is never replaced by an incomplete copy, or by one under an older redaction rule. A copy under a newer rule
  replaces it. A different copy under the same rule is kept beside it and counted in `conflicts`.
- `gaps` are times in which a machine may have deleted runs before they were collected.
- `store move --to <folder>` copies the database, checks the copy and uses it from then on. A network drive and a folder inside OneDrive
  are refused, because both damage a database that is in use. The old file stays until `store discard`.
- `store discard` deletes the old databases that `store status` lists: what a move left, and a damaged one that `store merge` replaced. It
  refuses while one of them holds a run or a detail that the one in use does not have, or while the one in use is damaged.
- `store merge --from <file>` takes the runs of a backup in, and nothing that is there already is lost to it. A damaged database stays as
  it is, and a new one starts from the backup. There is no command that puts an old state back in place of the present one.
- `store share --to <folder>` names a folder, mostly on a NAS, that several PCs use together, and `store copy` does the work: this PC puts a
  whole copy of its database into `wsl-care/parts/<its id>/`, and builds `wsl-care/history.db` from the parts of all PCs. It is one database:
  the tables `pc` and `pc_source` say which PC collects which machine, and a run that two PCs collected is in it once. A PC writes only its
  own part, so none can damage the runs of another. Each PC keeps a local copy of the shared database, and `store status` shows its PCs also
  while the folder is off. Nothing in the folder is the only place of a run: what goes wrong there is right again after the next copy. The
  files are not encrypted. `store share --off` ends it on this PC and leaves the folder as it is.
- `store read --source <id> logs …`, `… runs …` and `… runs show <runId>` answer for a collected machine with the same options and
  the same JSON as on the machine itself. A run that is not collected yet is `unknown`, also when it is running there. `--shared` after the id reads the database of all PCs.
- Exit codes: 0 done · 2 the page, the folder or the backup cannot be used · 4 the database refused or could not be used · 75 another window is writing, try again.

## AI agents — which are here, and how much they hold

```bash
wsl-care agents list --json             # the catalogue agents found here, sizes from the newest full run (with its age)
wsl-care agents list --measure --json   # the same, the folders walked NOW (at most 60 s), with the five largest sessions
```

`--measure` says on stderr what it is about to walk ("measuring N agent folder(s), up to 60 s…") and each folder as it starts;
stdout carries only the answer.

An agent is found by a binary on `PATH`, an npm global package, or a data folder (`~/.claude`, `~/.codex`, `~/.gemini`,
… — the catalogue, `src_daemon/src/WslCare.Core/Agents/agents.json`, twelve agents). **Nothing is ever started**: a
version is read from disk — a native install's link target (`…/versions/2.1.3`) or the npm package's `package.json` — or
it says "not asked". Every data folder is measured by listing and `stat` alone, never opening a file (a test proves it at
the system-call level with inotify): no link is followed, a folder named `memory` is never entered (of any agent), nor a
folder on another filesystem (a bind mount onto `/mnt/c`, named "different filesystem"). Sessions are counted only where
the layout is confirmed (Claude Code, Codex, Gemini CLI, Antigravity), with the oldest and newest date; elsewhere "—"
with why, never 0.

The root timer's daily full run walks the agents' folders too (one 3-minute budget for all of them; what it does not
reach says "not measured this run"), and records totals, counts and dates — never a session's name. Without `--measure`
the answer reads that run; before the first full run it says so and how to measure. An agent with a folder that was not
measured has no total (the reason is given), never a part shown as the whole. `growthBytes` compares two whole walks, and
`aiAgents.warnGb` / `aiAgents.sessionWarnMb` add a warning. As root only folders count (root neither searches the user's
`PATH` nor reads their packages). Read-only: nothing is written. Every catalogue folder is a protected root (no cleanup
deletes under it) and a never-list name (no command naming it runs). Exit codes: 0 answered · 2 usage.

### Your own AI agents — `aiAgents.extra` and `agents probe`

```bash
wsl-care agents probe /home/me/.local/bin/mycli --json        # as YOU, never as root: what the CLI is, its folders, sizes
wsl-care config set aiAgents.extra - < agents.json            # the list, from stdin only (JSON, at most 1 MiB, 10 s)
```

`agents probe` looks at the file (a regular file this user may start — `access(X_OK)`; it is never started and no byte of it is read),
takes a name from the FILE NAME, and lists the folders such a CLI conventionally keeps (`~/.<name>`, `~/.config/<name>`,
`~/.local/share/<name>`, `~/.cache/<name>`) with their sizes and whether each could be a manual agent's folder. As root it
refuses with exit **81**, naming uid 0 and the fix (set the distribution's default user).

`aiAgents.extra` holds at most 16 entries `{ "cli", "side": "wsl" | "windows", "name", "dataFolders": [1–8 absolute paths],
"sessionGlob" }` (a glob relative to the first folder: letters, digits, `.`, `_`, `-`, `*`, and whole `**` segments). Each
data folder must really lie inside your home, on the home's own filesystem, and must not be, sit inside or contain `~/git`,
a catalogue agent's folder ("already tracked"), any folder a cleanup cleans (`~/.npm`, `~/.cache/ms-playwright`, the NuGet
http-cache, the editor servers, the pnpm / uv / pip caches) or wsl-care's own folders. `config set` judges every entry and
writes nothing when one is refused; the root timer judges them AGAIN on every run. A refused entry is not walked (the
answer says why) — but its folders stay protected all the same: no cleanup deletes under a manual agent's folder, and a
cleanup whose folder overlaps one refuses. Protection is bounded: a folder outside every home, a filesystem root, or one that
is or holds wsl-care's own folders is not protected at all (it would stop root writing its own state) and is reported as a
configuration notice. The `cli` path is never looked at by the daemon. Windows entries are kept for the Windows binary (E7.S5b).

`agents list` finds a binary in your own bin folders (`~/.local/bin`, `~/.cargo/bin`, `~/.npm-global/bin`, nvm's default)
and the system's, whatever the `PATH` a `wsl.exe --exec` call gets; a `PATH` folder under `/mnt/` (Windows' own, on drvfs)
is never searched. A version is read along the binary's own links — a native install's `…/versions/<v>`, or the npm package
the binary runs. A walk or a listing never starts in a folder reached through a link below the home, nor on another
filesystem than the home's; a session's size holds its companion files (Claude Code's session folder and file history,
Antigravity's `brain/` and annotations).

## AI-session archive — where it may live (E9.S0; the move E9.S2, the restore E9.S3, the timer E9.S4)

```bash
wsl-care archive check-base 'V:\ai-archive' --json             # as YOU, never as root: may the archive live there?
wsl-care config set archive.baseFolder /mnt/v/ai-archive       # written only when the same rules accept the folder
```

The archive MOVES old AI sessions into `<base>/<agent>/<yyyy>/<MM>/…` — and the process that moves them is YOURS, never root's
(plan §15r D1), so the folder is judged as you: it must already exist (it is never created), be reached through no link, be no
drive, share or filesystem root and not your home, not be, hold or sit inside an AI agent's folder, `~/git`, Claude's temporary
folder, the temporary folder, a folder a cleanup removes or wsl-care's own folders, lie on a filesystem that survives a
shutdown (never `tmpfs`), and be writable by you. Inside the distribution a Windows path is answered with the folder it is
mounted at (`V:\ai-archive` → `/mnt/v/ai-archive`, from the mount table); a drive the distribution has not mounted is refused.
An accepted folder may come with warnings — other accounts may read it (archived sessions hold what the agents saw:
`chmod 700` it; on Windows, the folder's Everyone / Users / Authenticated Users permissions), or it lies on the distribution's
own disk — and notes (a FAT drive's 2-second times, a drvfs mount's reported modes). A refused folder is an answer (exit 0,
`accepted: false` and its `rule`); as root the verb — and `config set archive.baseFolder` — refuses with exit **81**. A folder on a
Windows drive is judged as the Windows folder it is too: never inside your Windows profile's agent folders, its `AppData`, its
temporary folder or `git`, nor any profile's (`C:\Users\<anyone>\AppData`, `…\.claude`); a folder reached through a bind mount
is judged where it really lies; on Windows a share back to this machine (`\\wsl$`, `\\localhost`, this machine's name, `C$`) is
refused — name the folder by its drive. A folder on the way that another account owns is warned about. A path is taken as it
reads: an empty or `.` segment (`//mnt/c`, `/mnt/./c`) is refused, and on a Windows drive so is an 8.3 short name
(`CLAUDE~1`); before the first full run has found your Windows profile, a folder on a Windows drive is accepted with a warning.

Which agents are archived is `archive.agents` (Claude Code, Codex, Gemini CLI, Antigravity — the layouts confirmed on
2026-10-02); a manual agent of `aiAgents.extra` that names its `sessionGlob` may be added as `manual:<name>` (never by default). The ages are settings with a rule between them: a session is copied when its newest file is older than
`archive.olderThanDays` (14), removed from your side `archive.removeAfterHours` (24) later, and both stay
`archive.marginDays` (7) ahead of the agent's own deletion, `archive.agentRetentionDays` (30, Claude Code's default
`cleanupPeriodDays` — raise it with that setting). A value that breaks the rule is not taken.

### What it would move — `archive preview` (E9.S1)

```bash
wsl-care archive preview                      # as YOU: per agent, what is due now, what is kept and why
wsl-care archive preview --agent claude-code --json
```

Read-only: it lists the agents' folders and looks at file times — it opens no session file and writes nothing (the one file it
reads is Claude Code's own `cleanupPeriodDays`: the managed settings first, then `settings.json` under `CLAUDE_CONFIG_DIR` or
`~/.claude`). One session is moved as ONE unit with its companions (Claude Code's `<session>/` folder and `file-history`,
Antigravity's SQLite sidecars …), aged and filed by the NEWEST write of any of its files, under the month of that write in
this side's time zone. A session becomes due at `archive.olderThanDays` — or earlier when the agent deletes its own sessions
sooner than that leaves room for (Claude Code's retention − `archive.marginDays` − the removal delay; never below 1 day, and
said in a warning). A due session stays where it is, counted with its reason, when one of its files is open in a process, Claude
Code is working in its project, its database may be open (a `-wal` beside it), it names what never moves (a session called
`memory.jsonl` is refused whole), one of its names cannot exist on a Windows drive (`< > : " \ | ? *`, a reserved device name
such as `con`, a trailing dot or space, invalid UTF-8, two names differing only by case), or not all of it could be seen. Only a
COMPLETE open-file scan lets a session move: a scan cut by its time keeps every due session. On Windows the Restart Manager is
asked who holds each session's files (nothing is opened); a holder, an error or a question past `archive.inUseScanSeconds` keeps
the session. Claude Code's working folder cannot be read there, so while a Claude Code runs on Windows (or whether one runs cannot
be told) a Claude Code session moves only when every one of its files was untouched for `archive.windowsIdleDays` (7 days by
default) — judged from the files' times when asked, again before the removal. A file dated after the machine's clock by more than
`archive.clockSkewMinutes` (10) keeps its session, and a session counts as idle only past the window and that tolerance together;
a time that cannot be read keeps it, and the open-file check still holds a session whose files are held. Claude Code is not archived while `CLAUDE_CONFIG_DIR` points
elsewhere than `~/.claude`; `--agent` previews an agent `archive.agents` does not hold, marked `enabled: false`. As root it
refuses with exit **81**.

### The timer and the buttons — A13 and A20 (E9.S4)

The timer (and the *Archive now* button) runs **A13**; restoring from the panel is **A20** (A19 is the idle MCP servers' stop).
Both are root's actions that do nothing themselves: each starts the product's OWN installed binary as you —
`runuser -u <you> -- /opt/wsl-care/bin/wsl-care archive …` — and only when that binary and every folder above it belong to root
and nobody else may write them (never a `wsl-care` found in your `~/.local/bin`). The child gets a clean environment and an
empty stdin. A13 first runs `archive preview`, then a short `archive reach` (the side's lock FIRST, then the base judged and
reached within `archive.reachabilitySeconds` — a share that stopped answering holds that short child and the lock, never the run;
a second reach beside it answers `busy` at once), then the streamed `archive run`. When the side's lock is another run's — your own
`archive run` in a terminal, most likely — A13 does nothing this time and says so. A timer run gives it what is left of
`timer.runLimitMinutes` after the actions behind it and `archive.finishGraceMinutes`, at most `archive.runBudgetMinutes`; below
`archive.minRunMinutes` it skips. A20 fails, naming why, when its child stopped before it restored anything. Every line the child prints is progress, so a long run reads
live and a silent one reads wedged. Root records every child it starts (and the binary under it, also right before a kill) and
starts no second one while one of them is still alive — a process stuck in the kernel on a share; a record it cannot write stops
the archive's actions, saying why. Root reads only COUNTS from the child's answer (judged
first: its schema, its closed sets, every number in range, root's own run id): the run detail names agents, never a session. Both
refuse where the `runuser` PAM stack PAM would read — `/etc/pam.d/runuser`, else `/usr/lib/pam.d/runuser`, else the stack of
`other` — or a file it includes names `pam_systemd` (the child would get a login session root does not bound), and where that
stack cannot be checked at all: none found, a file that is a link or not root's alone, an include by a path. `doctor` says so
(`archive.runuser`).

## Extension (preview)

`src_vs_code/` is the VS Code extension **AI OS Care** — Marketplace id `remsoftdev.ai-os-care` (publisher `remsoftdev`,
the extension id `ai-os-care`; both permanent) — in development (E5), not published yet. The daemon it shows keeps its
name, `wsl-care`; the settings and commands keep their `wslCare.*` keys. What exists today
(E5.S1–E6.S4): its client, a **status-bar item**, a **panel** whose cleanups run only after you confirm them, the
**Logs page**, the ***Machines*** page, and its packaging and
release pipeline as files and tests (the publisher `remsoftdev` was created by the owner on 2026-10-06 — the E5 live
gate; the Marketplace listing is the owner's, [docs/repo-settings.md](docs/repo-settings.md) steps 9–11).

- **The Machines page** (the button with the cloud, *Install daemon* and *Update daemon*; `src_vs_code/src/machinesPage/`) lists this
  WSL, the servers of `wslCare.sshHosts`, and the other `Host` names of your SSH configuration (without patterns, git services and
  the files of an `Include`). For each it shows the daemon's version, whether it works (`doctor --json`) and whether it updates
  itself. Opening the page checks this WSL and your servers, and contacts nobody else.
  `ssh -G`, which connects to nobody, says where each name leads (not for names outside the setting when the configuration has a
  `Match … exec`, whose command it would run). Names with one address, port, `ProxyJump` and `ProxyCommand` are one machine with one
  daemon: the name that logs in as root has it in its care (without one, the first name whose daemon answered), and the others say
  *managed by* it and offer no installation. *Install or update all* installs once on each machine that needs it, and a machine gets
  one installation at a time.
  *Install* and *Update* ask one question, and then open a terminal for each machine: in WSL as root through `wsl.exe`, on a server
  through `ssh -t`, where `ssh` and `sudo` may ask for a password. The extension never sees it. A daemon that can update itself runs
  `wsl-care update run`. Otherwise the terminal downloads `install.sh` from the tag of `INSTALL_DAEMON` (the newest release that
  `POST_DEPLOY.md` records as verified), compares it with the SHA-256 that the extension carries, and runs it, never with
  `--skip-attestation`. All of that runs as root in one shell, and a daemon that is newer than the pinned release stays. The page says "installed" only when the terminal ended well and the daemon answers with the version. A server
  that was new is then added to `wslCare.sshHosts`.
- **The Log database page** (the button with the database; `src_vs_code/src/logPage/`, `src_vs_code/src/logDatabase/`) shows the one
  database on this PC with the runs of every machine: this WSL, Windows and the servers of the setting. The window in use collects each
  machine every 30 minutes (`wslCare.logs.collectMinutes`) and copies the database to the shared folder once a day
  (`wslCare.logs.copyHours`); a folder that hangs holds no collection up. The page moves the database, takes a backup in, removes the
  files that a move left, and chooses or leaves the shared folder; each of these asks first. A path comes from VS Code's own dialogs,
  never from the page. For each machine it says why it is not collected. A copied server, which still has the id of the original, gets
  *Give it a new id…*: a terminal that runs `wsl-care source renew` there as root.
- **Reminders.** When the installed daemon is older than `INSTALL_DAEMON`, the panel says so and shows *Update daemon* (it
  opens the Machines page), the status bar adds "update daemon", and one notification comes for each pair of versions.
  When the timer's newest run of the last week was a dry run, the panel says that nothing is cleaned and how much would be freed.
- **The package** is ONE `win32-x64` `.vsix` (`npm run package` is `vsce package --target win32-x64`, named
  `ai-os-care-win32-x64-<version>.vsix`; E7.S5a — Linux, macOS and Windows on Arm keep the last universal release on
  the Marketplace, 0.5.0 or earlier) holding exactly `vsix-files.txt` (`.vscodeignore` is an allowlist), the bundled Windows daemon
  `bin/wsl-care.exe` among them: the attested member of `daemon-v<bundledDaemon>` (`src_vs_code/min-daemon.json`),
  fetched and verified by `npm run fetch:windows-daemon` (`.github/scripts/fetch-windows-daemon.sh`: the release's asset
  set, the exact attestation, the one zip member) and git-ignored. `npm run check:vsix` opens the package and refuses
  machine paths, this machine's user name, e-mail addresses, source maps and a bundle built for another version — the exe
  alone is exempt from that text scan, by its exact path and only with its fetched digest — on every pull request, on
  both CI legs. The panel's *Health* section shows the bundled exe's `--version` against the pin (a mismatch, or a
  refused start with Windows' own message, is said).

- **The status bar** reads `WSL RAM <used>% · swap <x>G · <n> containers`, coloured (theme colours) by the worst memory
  or kernel verdict the daemon reports; "WSL stopped" when the distribution is not running; "daemon not installed",
  "unsupported distro" or "needs a newer extension" when that is the answer. A daemon too old to report verdicts leaves
  it uncoloured and says so in the tooltip. A click opens the panel.
- **The panel** (the *AI OS Care* icon in the activity bar) is short: the list *Machines* (this WSL and each server of
  `wslCare.sshHosts`, with its state), and for the chosen one *Check now*, *Clean…*, at most ten figures, the last check, the last cleanup,
  and the runs, the cleanups and the bytes freed of 24 hours, 7 and 30 days. A choice moves no row and no button: every line down to
  the buttons, and the one below them, is always there. A line under the name says how old the figures are, and a machine that does not answer keeps its own last ones, paler.
  *Clean…* takes only what the timer may clean too. Its title bar has *Refresh*, *Machines*, *Settings*, *Logs*, *Log database* and *Help*. An alert of this PC's
  graphics card stands above the list for every machine. What needs you (an old daemon, dry run left on, a stopped distribution) shows
  below the buttons, with its own. A figure that could not be read says so; nothing is ever shown as a made-up 0.
- **The full view** is on the Logs page, *Now*: Memory, Top holders, Swap, Disk, Folders, Containers, Container starts, Cleanup,
  Health, AI agents and Last cleanup, with their buttons. A server shows its rows without buttons (*Check now* and *Clean…* are in the side panel). *Start WSL and check* and
  the terminal of an installation are the only two things in the extension that start WSL.
- **The Settings page** (the gear, `src_vs_code/src/settingsPage/`) shows the daemon's own settings (`config get --json`) and
  changes those of this WSL with `config set` / `config reset`, as the user. What may be changed, its range and its safe direction
  come from `contracts/config-keys.json` (`npm run bundle` refuses a stale copy; `node scripts/setting-keys.mjs` renews it). A
  change in the loose direction is asked first. Only `src/config/configCall.ts` builds the write. `update.auto` is a machine key, so its
  switch is a root call of its own (`update auto on|off`, `src/root/rootCall.ts`). What `status` names in `timerSkips` is marked at its cleanup.
- **The Help page** (the yellow question mark, `src_vs_code/src/help/`) holds 36 articles in five languages, with a search by the text of an
  error and a copy for an AI assistant. The texts are `src_vs_code/media/help/<language>.json`. The pictures are the real pages over invented
  machines (`src_vs_code/src/test/help/`), never a screen of a real one. After a change of a page or a text: `npm run compile`, then
  `node scripts/help-pictures.mjs --tools <folder>` (its header says what the folder needs) and `node scripts/help-doc.mjs`, which writes
  [docs/help.md](docs/help.md). `help.test.ts` refuses a language that lacks an article or changes a command, a picture with a hidden text,
  and a setting, an action or a button that the help does not name.
- **Every number of the extension is a setting** (application scope, each with its range — `src_vs_code/README.md` lists them): the call
  ceilings (`wslCare.timeouts.*`), the durable poll (`wslCare.cleanup.*`), the Logs page's index bound. A ceiling's minimum
  is the daemon's own worst case for that call plus 10 s, derived from the daemon's per-command ceilings in ONE place
  (`src/client/worstCases.ts`); a cleanup's preview waits for one Docker snapshot PER Docker row it asks.
- **Servers.** `wslCare.sshHosts` names up to 10 `Host` aliases of the person's OpenSSH configuration. `src/servers/` reads each with
  Windows' `ssh.exe`, by absolute path and with fixed options (no question, no unknown host key, no forwarding):
  `status --json` every 5 minutes while the window has focus, 3 at once, less often after 3 failures, and `logs`, `runs`,
  `runs show` and `preview --all` of the chosen server.
- **Check and clean on a server.** *Check now*, *Clean…* and *Stop* act on the chosen server by the same steps as in this WSL
  (preview, question, confirm, follow), with a session, a journal and a clock of its own for each server (`src/servers/serverSession.ts`).
  They need an alias that logs in as root there; the extension uses no `sudo` and asks for no password. Volumes (A4), the archive and
  the relays are never touched on a server.
- **When it asks.** Only the focused VS Code window polls, every `wslCare.refreshSeconds` (default 120, 30 to 86 400), and only for
  `status`; the cleanup and health figures are read when the panel opens or Refresh is pressed. A stopped distribution
  is never asked anything (each `status` the daemon answers writes one run-log file).

- **Reading.** It asks the daemon, as your own user: `status --json`, `preview --all --json`, `doctor --json`,
  `--version`, and for the run history `runs show <runId> --json`, `runs --from … --to … --json` and
  `logs --from … --to … --json`, and for the archive `archive status`, `archive preview`, `archive check-base <folder>` and
  (the Archive page, E10.S2a) `archive list`, each `--json`. It changes ONE daemon setting, and only when you choose it:
  `archive.baseFolder` (*Choose archive folder…* / *Stop archiving*, E10.S1a — as your own user, never as root).
- **Start Windows Time (2026-10-08).** When the newest full run found the Windows Time service not running or not starting
  Automatic, or Windows' clock wrong against the reference, the panel offers **Start Windows Time** (also the command
  *AI OS Care: Start Windows Time…*). A modal shows the exact script first; on confirmation ONE Windows PowerShell runs it
  elevated — Windows' UAC asks you — to set the service to start Automatic (`wslCare.windowsTime.setAutomaticStart`,
  default on), start it and run `w32tm /resync /force`; then a full check runs so the panel shows the result. Nothing
  else on Windows is changed, and nothing restarts the service if other software stops it again — that is the guard below.
- **A GPU that is not working (2026-10-10).** The extension reads Windows' display
  adapters itself (`Win32_VideoController`, unelevated — the Windows binary is not bundled yet), at start, on panel open
  and *Refresh*, and every `wslCare.gpu.checkMinutes` (15). An adapter at a Device Manager code other than 0 is an alert at
  the very TOP of the panel (name, code and meaning, the fix and whether it needs a restart, the consequence for local
  models, and Ollama's last `inference compute` line from `%LOCALAPPDATA%\Ollama\server.log`) and `· GPU off` on the status
  bar; a check that could not run is `· GPU ?`. Code 22 (disabled) gets **Enable <name>** (also *AI OS Care: Enable a
  disabled GPU…*): a modal with the exact script and the program it elevates, then ONE elevated PowerShell through *Start
  Windows Time*'s launcher re-checks the device and runs `Enable-PnpDevice`; the outcome is worded from what Windows
  reports afterwards and names the engine that ran. The engine is **PowerShell 7** — the MSI install under
  `%ProgramFiles%\PowerShell\7` when the extension's own read verified its signature there (at the path Windows' known-folder
  API names, not the environment's), else the Store build by its RESOLVED package path
  `%ProgramFiles%\WindowsApps\Microsoft.PowerShell_<version>_<arch>__8wekyb3d8bbwe\pwsh.exe` (a folder only TrustedInstaller
  writes), which the extension's own read of Windows resolves with `Get-AppxPackage` and verifies (a real file, Authenticode
  Valid from Microsoft) at every read and once more right after the modal, before the launch — and Windows PowerShell 5.1
  when neither is there (the owner's decision of 2026-10-10, the path of 2026-10-11; the user's alias under
  `%LOCALAPPDATA%` is never started). The button names the read it was rendered from, so a press after a newer read is
  refused and Windows read again. Nothing in `status` / `doctor` about the GPU yet (story G2).
- **The Windows Time guard (2026-10-08).** *AI OS Care: Install the Windows Time guard…* (also a button on the panel's
  *Health* section) registers ONE scheduled task, `\wsl-care\windows-time-guard`, that runs as SYSTEM at startup, at logon,
  every `wslCare.windowsTime.guard.everyHours` (4) hours, when the Windows Time service logs that it is stopping (its own
  event 258 — the Service Control Manager's 7036 is not logged on Windows 11 at all, measured 2026-10-08) and when its
  start type is changed (the Service Control Manager's 7040 for `W32Time`, so — while `wslCare.windowsTime.setAutomaticStart`
  is on — a *disabled* is undone about `…guard.delaySeconds` (60) seconds later; with it off the run cannot start a
  disabled service and its last result says so). A guard installed before that fifth trigger reads *install it again*. Each run only sets
  the start type to Automatic (while `wslCare.windowsTime.setAutomaticStart` is on), starts the service — at most once per
  `…guard.minMinutesBetweenStarts` (10) minutes, so it never loops against software that stops it again — and runs
  `w32tm /resync /force`. Before anything runs, the exact elevated script (the task's XML inside it) opens in a read-only
  tab and a modal names what will run; then ONE UAC prompt. The panel's line shows, from Task Scheduler itself, whether the
  guard is installed, whether it is what the current settings would install, and its last result. *Remove the Windows Time
  guard…* deletes the task, its folder and its rate-limit stamp (the service's start type is left as it is). The settings
  `wslCare.windowsTime.guard.*` are baked in at install: change one and the panel says to install it again.
- **The cleanup buttons (E6.S3).** Each cleanup row has **Clean** and **Select**; **Clean selected (n)** runs every ticked
  row as ONE run; **Run full check now** starts a full measurement (it does not clean); a wedged run of the daemon's own
  units gets **Stop** (any other wedged run is named with its pid). A press asks the daemon for a fresh preview, shows it in
  a modal (what each action removes, how much; A4 removes exactly the volumes listed; A5 / A6 / A7 are re-checked when they
  run) and — for A5, A6Unused, A8, A11 and A12 — a second modal naming the setting they use; a preview older than five
  minutes when you confirm is taken again first. Only then is the cleanup confirmed. The run is written to VS Code's
  `globalState` before the call goes out and followed — `status` every 4 s while it is in flight, then ONE `runs show` — until
  its result is shown, so a reload shows "Cleaning… A4" from the daemon and then the result; a run that died reads
  *interrupted*, a refused one its reason, one with no answer in 30 minutes "state unknown" with its run id. *Last cleanup*
  shows the daemon's newest cleanup (`status.lastCleanup`), the results this window showed and "Docker after" with the time
  it was read. Every button's state comes from what the daemon reports, never from the button alone.
- **The Logs page (E6.S4).** *Logs* in the panel's title bar (*AI OS Care: Logs*) and *Logs* beside *Last cleanup* open
  it in the editor area. The same buttons choose the machine; *Now* is its full view and *History* its runs. Periods: **This run** (the last cleanup, `runs show`), **Today**, **Yesterday**, a **day** or a
  **range** from the date picker — LOCAL days, asked as the instants of their local midnights (`logs` and `runs --from
  <instant> --to <instant> --json`), so a summer-time day of 23 or 25 hours is that day; the picker offers only the 90
  days the daemon keeps, and an older day is clamped (and says so). It shows the daemon's answers as they came — nothing is
  added up on the page: **Totals** (freed, objects, per action), **Runs** (with / without a cleanup, dry runs and what
  they would have freed, by trigger, failed, interrupted), **Max / min** (the runs that freed the most and the least, each
  figure's max and min with its time), the **trend** (each full run's MemAvailable and
  swap, as a table) and the **run list** (since E10.S2c the archive's actions are named: "A13 ran (n) — archive of AI
  sessions", "A20 ran (n) — restore of archived sessions", "A21 ran (n) — stop of client-gone relays", and the detail tables of
  A13 and A20 are titled for what they hold: per agent, and the sessions put back by entry id, sizes in the unit they reach); *Show objects* on a line reads that run's `runs show` — every object removed and
  not removed, every command and its exit. The period is kept in VS Code's `globalState`, so it survives a reload. The
  page sends the host only a period's name, the picker's days or a line's index — never a run id or an argument; all
  three reads are unprivileged.
- **The Archive page (E10.S2a).** **Open archive…** in the panel's *AI agents* section (*AI OS Care: Open the AI-session
  archive*) opens it in the editor area. It reads `archive list --json` as your own user — nothing else, nothing as root —
  and shows this distribution's archive per agent and month: each archived session's files, size, status, whether it is
  verified, and when it was archived. Session paths read short until **Show full session paths** is pressed; an unverified
  session removed at its source says to restore it in a terminal with `--accept-unverified`. The page sends the host only a
  month's or an entry's index (with the generation of the view it came from) or the toggle — never a path or an id. The
  Windows archive is E13's.
- **Restore (E10.S2b).** On the Archive page **Select** a verified session removed at its source, or **Select month**, and
  press **Restore**. One restore takes at most `min(restoreCeiling, act.maxShownNames)` sessions (the page says how many);
  an unverified session is never selectable. The ids go to the cleanup host — never from the page to a command — and through
  the same transaction as a cleanup: a root preview `act A20 --preview --entry - --json` with the ids on stdin, a modal that
  names what comes back and how ("Restore N archived sessions…"), the run written down BEFORE the confirm, then ONE
  detached `act A20 --confirm --manual --detach --entry - --json` that pipes the ids the preview SHOWED — a list the daemon
  cut is never confirmed as the whole. The daemon copies the files back as the target user and never overwrites one. The
  page reads *Restoring…* from the daemon's own status (it survives a reload), and reads its list again when the run ends.
- **The root boundary (E6.S2).** A cleanup needs root, so the
  extension holds exactly seven root calls, built in ONE module (`src/root/rootCall.ts`) from a closed set and started only
  through the runner seam: `-d <distro> -u root --cd / --exec /opt/wsl-care/bin/wsl-care` followed by
  `act <ids> --preview --json`, `act <ids> --confirm --manual --detach [--only -] --json` (A4's volumes, exactly the ones
  its preview showed, on stdin), `act --stop <runId> --json`, `collect --detach --json` (*Run full check now*), the
  root check `--version` — and, since E10.S2b, *Restore*'s `act A20 --preview --entry - --json` and
  `act A20 --confirm --manual --detach --entry - --json` (archived entry ids, 16 hex each, on stdin; A20 never through a
  cleanup call). Never `--timer`, `--user` or `config`; a confirm is always detached (it runs in the daemon's
  own unit and survives a reload). The ids are the extension's compiled registry ∩ `status.actions`; whether the daemon
  may act at all is decided by `status.capabilities` (an older one reads "Update daemon", naming the minimum, and nothing
  runs); one root call at a time per distribution; every root call runs without the Windows `WSLENV`; a detach whose
  outcome is unknown (a timeout, an exit that may have come after the request was written) is never reported as a
  failure — a run id the daemon named is handed back for the panel to follow, and with none only the panel's own run of
  exactly those actions is recognised in `status.running`; a preview is confirmed once. Tests over the sources AND the shipped bundle hold that only that module
  spells a root word and only the host-side cleanup controller imports it; the strict fake refuses a synchronous confirm,
  stdin anywhere but `--only -` and an id outside the intersection.
- **What it needs.** Windows with WSL (`extensionKind: ["ui"]`: it runs on the Windows side, also in a Remote – WSL
  window) and the daemon installed in the distribution by `install.sh` (`/opt/wsl-care/bin/wsl-care`; systemd; Ubuntu
  24.04 or newer — an older glibc is reported as an unsupported distribution).
- **How it reaches the daemon.** `%SystemRoot%\System32\wsl.exe -d <distro> --cd / --exec /opt/wsl-care/bin/wsl-care
  <verb>` — the absolute launcher, never a shell, never `--`. It first asks `wsl.exe` whether the distribution exists
  and is running; **a stopped distribution is never started** (no call is made into it at all).
- **Settings** (user settings only — `"scope": "application"`, so a repository's `.vscode/settings.json` cannot change
  them): `wslCare.distro` — empty means WSL's default distribution (the one `wsl.exe -l -v` marks with `*`); a name
  `wsl.exe --list` does not report is refused — and `wslCare.refreshSeconds` (default 120, at least 30).

The extension's one dependency from outside the public registry is the webview kit, `@oleksandrdubyna88/vscode-webview-kit`
(pinned to `0.2.0`; `npm run bundle` puts its tabs and its styles into `dist/kit/` for the side panel and the Logs page), published to **GitHub
Packages**. `src_vs_code/.npmrc` points the scope there and reads the token from the environment — it holds no secret. To install
it you need a **classic personal access token with the `read:packages` scope in `NODE_AUTH_TOKEN`** (a `gh` login without that
scope is refused: GitHub Packages answers 401, 403 or 404 for a package you may not read). **Install with the token present and
scripts off, then run the scripts without it** — `npm ci --ignore-scripts`, then unset `NODE_AUTH_TOKEN`, then `npm rebuild` —
and never a plain `npm ci` with the token set, so no dependency's install script ever runs beside it. CI does exactly that: its own
read-only token reaches the install step alone.

Dependabot reaches GitHub Packages through the package's **Manage Actions access** grant to this repository ([GitHub changelog, 2026-09-08](https://github.blog/changelog/2026-09-08-automatic-dependabot-access-to-github-hosted-registries/)) — there is no `dependabot.yml` change and no secret. Without that grant the grouped npm update job for `src_vs_code`
may fail entirely, security updates included; the grant is the same one CI's install needs. This is confirmed only when the first Dependabot npm run on `src_vs_code` succeeds.

```bash
cd src_vs_code
export NODE_AUTH_TOKEN=...            # a classic PAT with read:packages (PowerShell: $env:NODE_AUTH_TOKEN = '...')
npm ci --ignore-scripts               # the kit is fetched here, and no install script runs
unset NODE_AUTH_TOKEN                 # PowerShell: Remove-Item Env:NODE_AUTH_TOKEN
npm rebuild                           # the install scripts the build needs (esbuild, vsce-sign), without the token
npm run typecheck && npm run lint
npm test        # compile, bundle (dist/extension.js and dist/kit/), then both suites — no test can start the real wsl.exe
npm run test:critical     # one suite; npm run test:additional is the other
npm run test:host   # the extension in a real VS Code 1.85.0 and stable (downloads into .vscode-test/; xvfb-run on Linux)
npm run fetch:windows-daemon   # bin/wsl-care.exe: the attested daemon-v<bundledDaemon> member (gh signed in)
npm run package        # vsce package --target win32-x64: ai-os-care-win32-x64-<version>.vsix (runs the stamped bundle first)
npm run check:vsix     # the leak checks on that .vsix (after npm test, which compiles the checker)
npm run icon:make      # redraw media/icon.png from its recipe (src/test/support/iconPng.ts) — no third-party art
```

## Tests

There are two suites and no other. **Critical** holds the breaks nobody can live with: a lost file, a stopped process that
was not chosen, a wrong command as root, an update that does not start. **Additional** holds the breaks that cost a user
something and that a person can work around. In C# a test carries `[Critical]` or `[Additional]`; in TypeScript it is
declared with `critical(…)` or `additional(…)`. What a rule can hold, a rule holds: `scripts/source-rules.mjs` and
`src_vs_code/eslint.config.mjs`.

**When they run.** A pull request runs neither suite: it checks format, build, types, lint, the rules, the AOT publish with a
smoke run, and the `.vsix`. Both suites run on release-please's pull request, on the release tag, and once a day on `main`
while a merged change waits for a release (`daily-full.yml`; a red run opens one issue). *Actions → ci · daemon* or
*ci · extension → Run workflow* runs them for a branch.

`docs/test-triage-2026-12-31.tsv` records the decision for each of the 4,794 tests that existed on 2026-12-31: kept, removed
or turned into a rule, why, and which test covers a removed one.

## Release

A daemon release is the tag `daemon-v<version>` and a GitHub release carrying, for each of `linux-x64`, `linux-arm64`
and `win-x64`, an archive and its `.sha256`, each archive with a build-provenance attestation signed by
`.github/workflows/release.yml` — what `install.sh` downloads and verifies.

| Archive | Holds |
|---|---|
| `wsl-care-<version>-linux-x64.tar.gz`, `…-linux-arm64.tar.gz` | `wsl-care-<version>-<rid>/` with `wsl-care` (0755), `systemd/` (every unit of `src_daemon/systemd/`) and `config/machine.json` (the empty machine layer) — regular files and folders only, owner 0:0 |
| `wsl-care-<version>-win-x64.zip` | `wsl-care-<version>-win-x64/wsl-care.exe` alone — the Windows probe ships no units and no distro machine layer |
| `<archive>.sha256` | one line, `<sha-256>  <archive name>` (`sha256sum -c` reads it as it is) |

**How one happens.**

1. Conventional commits land on `main`: under `src_daemon/`, `feat:` makes a minor release, `fix:` a patch (before 1.0.0
   a breaking change is a minor too); `ci:`, `chore:`, `docs:`, `test:` make none, and a commit touching nothing under
   `src_daemon/` — only `.github/` or root files — is never a daemon release.
2. When a release line has **five** merged changes that are not released, **release-please** opens one pull request bumping
   `src_daemon/version.txt` and the manifest and writing `src_daemon/CHANGELOG.md`, and keeps it up to date. To release
   sooner, run it by hand (`gh workflow run release-please.yml`). On that pull request CI runs both test suites. Merging it
   is the decision to release.
3. The run that the merge starts creates the tag and a DRAFT release, with the release App's token so that the tag starts
   `release.yml`.
4. **`release.yml`**, on that tag alone: a guard (the tag is `daemon-v<version>`, `version.txt` at the tag agrees, the
   commit is on `main`); per RID on its own runner (`ubuntu-24.04`, `ubuntu-24.04-arm`, `windows-latest` — Native AOT
   does not cross-compile) the three test executables, the AOT publish, the same smoke every pull request runs, the
   archive; then a job that builds nothing and restores no package checks the archives and signs each attestation (the only
   job that can sign); then ONE job uploads every asset onto the draft, checks the draft holds every RID's archive
   and a matching `.sha256` and nothing else, and only then publishes it. One failed leg publishes nothing; a failure
   leaves an invisible draft, fixed forward — a release tag is never moved or deleted.

The scripts the workflows run are in `.github/scripts/` (`smoke-daemon.sh`, `package-daemon.sh`, `release-guard.sh`,
`verify-release-assets.sh`, and the asset contract they share, `lib/daemon-assets.sh`). Every pull request runs the
smoke AND packs the release archive from its leg's published binary on all three runners — the Windows zip included —
checks that pair and opens the printed path outside bash; the scenario suite runs the packaging, guard and
completeness scripts too. Only what needs the release itself (the App token's tag, the attestation, the upload, the
publish) first runs on a release day.

**What the owner creates once** — settings, not code, applied with the commands and the probes in
[docs/repo-settings.md](docs/repo-settings.md):

- the `dew-flow-release-please` GitHub App installed on this repository, and its two Actions secrets
  `RELEASE_PLEASE_APP_ID` and `RELEASE_PLEASE_APP_PRIVATE_KEY` (without them release-please stops in its first step and
  says which is missing);
- the tag ruleset (`.github/rulesets/tags-daemon.json`: only the App creates a `daemon-v*` tag, nobody updates or deletes
  one) and the `main` ruleset (`.github/rulesets/branch-main.json`: pull requests, linear history, the eight required
  checks — the extension's two legs since E5.S1), each verified by a probe that must be refused;
- optionally `SONAR_TOKEN` (Actions AND Dependabot stores) with the SonarCloud project `remsoftdev_wsl_care` — until
  then `sonarcloud.yml` skips with a warning;
- the CodeRabbit App enabled for this repository (`.coderabbit.yaml` is read from then on);
- for the extension (the E5 live gate): the Marketplace publisher (done 2026-10-06: `remsoftdev`), the `marketplace` Environment (a required reviewer,
  `extension-v*` tags only) and the Trusted Publishing policy of the publisher (no
  stored token), and the tag ruleset `.github/rulesets/tags-extension.json` (steps 9–11).

### The extension's release

An extension release is the tag `extension-v<version>`: release-please's `extension` package (the `node` strategy over
`src_vs_code/package.json`; the first release is `0.1.0`) cuts it with a DRAFT release, and the tag starts
**`release-extension.yml`** — a file of its own, so no daemon release can reach the Marketplace:

1. **guard** — the tag matches `package.json`'s version, the publisher is real, the commit is on `main`, and the
   **daemon versions** of `src_vs_code/min-daemon.json`, as the bundle step emits them — the minimum the extension renders
   (`minDaemonForRender`), since E6.S2 the one it acts with (`minDaemonForActions`), and since #37 the release an
   installation takes (`installDaemon`, at or above both, with the hash of its installer) — are published releases, each of them, and `POST_DEPLOY.md`'s
   last-verified daemon is at or above the install pin, and **the first public extension stays root-free**: a checkout carrying
   the root module is refused unless the release is above `extension-v0.1.0` AND that tag's own tree carries no root
   module AND it is a published, non-draft GitHub release — keyed on the tags, never on the manifest (`release-extension-guard.sh`; the build's check-vsix refuses the bundle the same way);
2. **build** — the bundled `wsl-care.exe` fetched first (the guard's `bundled_daemon`, attested), every test, `vsce package
   --target win32-x64` once, the leak checks with `--release` and the guard's pins, the `.vsix`'s `.sha256`; it can read the
   repository and nothing more;
3. **attest** — the only job that can sign: it downloads the build's `.vsix`, checks it against its `.sha256`, RE-DERIVES the
   bundled exe from the attested daemon release and compares it byte for byte (`verify-bundled-exe.sh` — the build is the
   untrusted domain), and only then attests it — no npm, no node, no dependency checkout;
4. **github-draft** — the `.vsix` and `.sha256` uploaded to the draft and read back FIRST, so the rollback source exists
   before anything is public;
5. **publish-marketplace** — in the protected `marketplace` Environment: skipped when the Marketplace already serves the
   version, otherwise `vsce publish --packagePath` of the attested file, then a bounded wait until it is served;
6. **github-public** — the draft compared once more with the attested build, then made public, last.

Re-run with **Re-run failed jobs** only — never *Re-run all jobs*, which rebuilds a `.vsix` that is not byte-identical
while the Marketplace may already serve the first. An asset on a release is never replaced, draft or public: the draft
upload adds only what is missing, and both GitHub jobs refuse a release that holds other bytes than this run's build; the
Marketplace job skips a version it already serves; making public is a no-op the second time. A failure leaves a draft;
it is fixed forward with the next patch — an `extension-v*` tag is never moved or deleted.

**Rollback — one command, nothing built:** install a previous release's `.vsix` from GitHub, its attestation verified
first — that `release-extension.yml`, run for THAT tag on a GitHub-hosted runner, built exactly these bytes (the exact
identity: `--signer-workflow` would be a prefix match, which a run from any branch passes):

```bash
# the package is ai-os-care-<previous>.vsix up to 0.5.0 and ai-os-care-win32-x64-<previous>.vsix from the first win32-x64 release on (E7.S5a)
gh release download extension-v<previous> -R oleksandrdubyna88/wsl_care --pattern '*.vsix' && gh attestation verify ai-os-care-<previous>.vsix --repo oleksandrdubyna88/wsl_care --cert-identity "https://github.com/oleksandrdubyna88/wsl_care/.github/workflows/release-extension.yml@refs/tags/extension-v<previous>" --deny-self-hosted-runners && code --install-extension ai-os-care-<previous>.vsix
```

— or ship the next patch. Every extension release keeps its `.vsix` and `.sha256` as release assets, which do not
expire (a workflow artifact does).

## Build and test

Needs the .NET 10 SDK (`global.json` pins `10.0.100` with `rollForward: latestFeature`). Every
MSBuild command carries `-m:4`; the root `Directory.Build.rsp` adds `-nr:false`. Local builds and test runs go through
`scripts/low-priority.mjs` (BelowNormal on Windows, nice 19 elsewhere), and each test executable caps itself at
8 threads (`xunit.runner.json`, copied for local builds only); CI is exempt.

```bash
node scripts/low-priority.mjs dotnet build wsl_care.slnx -c Release -m:4

# Tests are xUnit v3 executables — run them directly, NEVER `dotnet test` (no VSTest host here)
node scripts/low-priority.mjs ./src_daemon/tests/WslCare.Core.Tests/bin/Release/net10.0/WslCare.Core.Tests.exe
node scripts/low-priority.mjs ./src_daemon/tests/WslCare.Cli.Tests/bin/Release/net10.0/WslCare.Cli.Tests.exe
node scripts/low-priority.mjs ./src_daemon/tests/WslCare.Cli.Tests/bin/Release/net10.0/WslCare.Cli.Tests.exe --filter-method "*Version*"

# One suite: every test carries [Critical] or [Additional] (WslCare.TestSupport/Suites)
node scripts/low-priority.mjs ./src_daemon/tests/WslCare.Core.Tests/bin/Release/net10.0/WslCare.Core.Tests.exe --filter-trait suite=critical

# The rules a source file can break on its own: the two seams, the policy, the workflows, private data, a test without a mark
node scripts/source-rules.mjs

# The scenario harness: the BUILT wsl-care over a temp WSL_CARE_ROOT, fake docker/systemctl/journalctl/powershell
# alone on its PATH
node scripts/low-priority.mjs ./src_daemon/tests/WslCare.Scenarios/bin/Release/net10.0/WslCare.Scenarios.exe

# The live contract: the REAL docker / systemctl / journalctl of this machine against the product's parsers.
# Not run by CI. A missing tool or daemon is a skip with its reason; WSL_CARE_REQUIRE_LIVE=1 (release) makes it a failure.
# Run it inside WSL Ubuntu for the systemd half; WSL_CARE_LIVE_CAPTURE=<dir> records each answer (fixture capture).
node scripts/low-priority.mjs ./src_daemon/tests/WslCare.LiveContract/bin/Release/net10.0/WslCare.LiveContract.exe
WSL_CARE_REQUIRE_LIVE=1 node scripts/low-priority.mjs ./src_daemon/tests/WslCare.LiveContract/bin/Release/net10.0/WslCare.LiveContract.exe

# Formatting, as CI checks it (reports, never rewrites)
dotnet format wsl_care.slnx --verify-no-changes

# Native AOT binary (on Windows the MSVC build tools are needed, with vswhere.exe on PATH)
dotnet publish src_daemon/src/WslCare.Cli/WslCare.Cli.csproj -c Release -r win-x64 -o artifacts/publish/win-x64 -m:4
./artifacts/publish/win-x64/wsl-care.exe --help
```

On Linux drop the `.exe` and publish with `-r linux-x64` or `-r linux-arm64` on an arm64 host (needs
`clang` and `zlib1g-dev`; Native AOT does not cross-compile). CI runs all of the above on `linux-x64`,
`linux-arm64` and `win-x64`. The daemon's version is `src_daemon/version.txt`.

The extension builds and tests with Node (CI: Node 22, `ci · extension` on `windows-latest` and `ubuntu-24.04`) —
the commands are in [Extension (preview)](#extension-preview).
