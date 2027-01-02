# Architecture

AI OS Care keeps one developer workstation (Windows with WSL 2) fast during the working day. It measures the
machine, records what it finds, and cleans only what is known to be safe.

This file is for a person or an agent who starts from a fresh clone. The code is the truth. If this file and the
code differ, correct this file.

## The two parts

| Part | Folder | What it is |
|---|---|---|
| **wsl-care** | `src_daemon/` | A command-line program in C# (.NET 10, Native AOT). systemd timers start it in WSL. The same program is built for Windows as `wsl-care.exe`. |
| **AI OS Care** | `src_vs_code/` | A VS Code extension in TypeScript. It shows the state, the logs and the archive, and it starts cleanups that a person confirms. |

"Daemon" means the program and its timers. Only `events follow` is a process that runs all the time.

The daemon does all measurements and all cleanups. The extension decides nothing about safety. It asks, shows, and
sends the choice of the person.

## How the parts talk

**The call.** The extension starts `%SystemRoot%\System32\wsl.exe -d <distro> [-u root] --cd / --exec
/opt/wsl-care/bin/wsl-care <verb>`. It uses an absolute path and no shell. The Windows binary is started directly, also
with an absolute path. `src/process/runner.ts` is the only place that starts a process.

**The answer.** stdout is the answer, normally JSON. stderr is the log. The exit code gives the result.

**Root.** Only `src/root/rootCall.ts` can use `-u root`. It has a closed list of operations. Reads run as the user.

**Capabilities.** The extension checks `status.capabilities` and `status.actions`. It does not decide from the version
number. The names are in `Status/Capabilities.cs`.

**Compatibility rules**

- `schemaVersion` is 1. It changes only when a change breaks a reader. A new field does not change it.
- A reader ignores an unknown field. An absent field means "update the daemon".
- An unknown enum value is shown as "unknown". It never counts as good.
- A value that cannot be read has a reason. It is never 0 (`Reading<T>` in the daemon).

**Contract files** in `contracts/` are made from the code, and tests keep them equal to it:

| File | Holds |
|---|---|
| `actions.json` | action ids and their order |
| `config-keys.json` | each configuration key: type, range, default, safe direction, who may set it |
| `exit-codes.json` | each exit code |
| `history-reasons.json`, `status-limits.json` | closed words and limits that the extension reads |
| `golden/`, `requests/` | example answers and requests that both parts test against |

### CLI verbs

`CommandLine.Commands` is the one register. The parser and `--help` both use it.

| Group | Verbs |
|---|---|
| Read | `status`, `preview --all`, `doctor`, `busy`, `logs`, `runs`, `runs show <id>`, `runs export -`, `agents list`, `agents probe <path>` |
| Measure and act | `collect`, `watch`, `events follow`, `act <ids> --preview` or `--confirm`, `act --request <id>`, `act --stop <id>` |
| Collected runs (on the PC) | `store request`, `store add -`, `store status` |
| Configuration | `config get`, `config set`, `config reset`, `units dropin <unit>` |
| Archive | `archive check-base`, `preview`, `run`, `reach`, `status`, `list`, `restore`, `reconcile --scan` |
| Windows only | `tasks render`, `run`, `preview`, `stage`; `worktrees roots set`, `roots clear`, `scan` |

**Exit codes to know:** 0 done, 1 run failed, 2 wrong usage, 3 an action failed, 75 another run holds the lock, 76 the
running run gives no sign of life, 77 needs root, 78 observe-only (invalid configuration, nothing is cleaned), 81 must not
run as root or elevated, 83 the machine is busy, 130 stopped by a signal.

## Module map: the daemon

`src/WslCare.Core` has all rules and has no package references. `src/WslCare.Cli` has the parser, one class for each
command, the logging and the exit codes.

| Folder in `WslCare.Core` | Job |
|---|---|
| `Collectors`, `Health`, `Docker`, `Folders`, `Mcp` | measure: `/proc`, systemd, Docker, folder sizes, clock, MCP servers |
| `Collect` | the full run: order of steps, waiting after boot, the detail record |
| `Thresholds` | turn measurements into verdicts (`ok`, `warning`, `critical`, `unknown`) |
| `Actions` | the cleanups; `Actions/Engine` has the gates, the run state and the requests |
| `Processes` | start commands, the command policy, signals, redaction of secrets |
| `Files` | file access and the deletion policy |
| `Config` | the key register, the three layers, the only writer of the user layer |
| `Records`, `History`, `Events` | run records, reading them again, container starts |
| `Agents`, `Archive` | the catalogue of AI agents (`agents.json`), the session archive |
| `Scheduler`, `Worktrees` | Windows tasks, the worktree report |
| `Status`, `Preview`, `Doctor`, `Watch` | the answers of these verbs |
| `Hosting`, `Systemd`, `Json` | paths, privileges, unit drop-ins, JSON helpers |

Tests are in `src_daemon/tests/`. `WslCare.Scenarios` runs the built program with fake tools.
`WslCare.LiveContract` runs against the real tools of a machine and is not in CI.

## Module map: the extension

The extension always runs on the Windows side (`extensionKind: ["ui"]`).

| Folder in `src_vs_code/src` | Job |
|---|---|
| `process`, `wsl`, `client` | start processes, find distros, typed reads, version handshake |
| `root` | the closed list of root calls, the cleanup controller, the gate for actions |
| `config` | the only writer of the user configuration; today it writes only `archive.baseFolder` |
| `cleanup` | preview, confirm, follow a run, result text |
| `panel`, `logsPage`, `archivePage`, `archive` | view models and hosts of the pages |
| `side` | the short side panel, and `Pages`: every view, history read and action follows the ONE chosen machine |
| `poll`, `state`, `statusBar` | regular `status` read, the store, the status bar item |
| `reminders` | what the person is told without asking: an old daemon, dry run, a check that became critical |
| `windowsTasks`, `windowsTime`, `scheduler`, `powershell`, `gpu` | Windows tasks, clock service, GPU |
| `machinesPage` | which machine has which daemon, whether it works, and its installation |
| `relays`, `install`, `bundled`, `settings`, `webview` | relay cleanup, install command, bundled binary, number settings, page bundle |

The page scripts are in `src_vs_code/media/`. They show text that the host prepared. They write it with `textContent`
and compute nothing. A page can send only messages of a closed set.

**Rules of the extension**

- Every command has a button in the panel (`panel/commandButtons.ts`).
- Only the focused window polls. The default is 120 seconds and the minimum is 30.
- A check that becomes critical is told in one notification, by the focused window, from its regular poll (`reminders/healthNoticeHost.ts`).
  It is told again only after an hour of calm (`healthEpisodes.ts`). All windows share what was told through `globalState`.
- A stopped distro is never started, unless a person presses *Start WSL and check* or confirms an installation there.
- A cleanup button always shows a preview first. The confirm sends only what the person saw.
- The Machines page installs or updates a daemon only after a question, in a terminal that the person sees. A name that is
  only in the SSH configuration is not contacted before that.

## How a run works

### What starts a run

| Unit | When | Command |
|---|---|---|
| `wsl-care.timer` | every 4 hours, also after a missed time | `collect --timer` |
| `wsl-care-watch.timer` | every 5 minutes | `watch --timer` (only A19 and A21) |
| `wsl-care-events.service` | always | `events follow` (container starts) |
| `wsl-care-act@<runId>.service` | when a button is confirmed | `act --request <runId>` |

A button run is detached. The CLI writes a request file and starts the unit. The run does not depend on VS Code. The
extension follows it with `status` and `runs show`.

### The steps of a full run

1. **Wait.** After a boot, wait until the machine is up for 15 minutes. Then wait up to 20 minutes while it is busy.
2. **Lock.** Take `/run/wsl-care.lock`. `collect`, `act` and `watch` share it. A second run gets exit code 75.
3. **Clean up state.** Handle a run that died. Remove old records.
4. **Collect.** Memory, processes, health, Docker. Folder sizes only when the last walk is more than 20 hours old.
5. **Thresholds.** Make the verdicts.
6. **Act.** Only with `--timer`. Go through the actions in the fixed order.
7. **Record.** Write the detail file first, then one line in the history.

During the run, `running.json` gets a heartbeat every 5 seconds. After 30 seconds without a heartbeat the run is
"wedged". The daemon never kills a wedged run by itself.

### The gates before an action

An action runs only when each gate is open. The gates are asked in this order:

1. The action belongs to this side (WSL or Windows).
2. The configuration is valid. If not, the daemon only observes.
3. Timer only: the user configuration was read, and the switch `auto.<id>` is on.
4. A live preview works. If the preview cannot be read, the action is refused.
5. Timer only: the trigger of the action is reached.
6. The target user is known, for an action in a user's home.
7. The machine is idle, for a heavy action.
8. It is not a dry run.

One failed action does not stop the run. Each result has a reason in the record.

**Dry run.** The timer cleans nothing while `dryRun` is `true` (the default), or in the first 7 days. It records what it
would do. A button is never a dry run.

### Records

| Path | Holds | Kept |
|---|---|---|
| `/var/lib/wsl-care/history.jsonl` | one line for each run | 90 days |
| `/var/lib/wsl-care/runs/<day>/<runId>.json` | details of the run | 90 days |
| `/var/lib/wsl-care/*.json` | small state files (first seen volumes, CPU history, last clock fix, what was seen of WSL containers) | as needed |
| `/var/log/wsl-care/` | log of each root run | 14 days |
| `~/.local/state/wsl-care/logs/` | log of each user run | 14 days |
| `%LOCALAPPDATA%\wsl-care\` | state, staged binary and logs of the Windows side | as above |

Command lines in records are cut and secrets are removed. Session names of AI agents are never recorded.

## The actions

The order of a run is in `ActionId.ExecutionOrder`: containers and volumes first, then caches, processes and the
archive. Memory (A1, A2) is last.

"Auto" is the default of the switch `auto.<id>`. "Button" means that the timer never runs it.

| Id | Auto | What it may do | What it must never do |
|---|---|---|---|
| A1 | on | `sync`, then `vm.drop_caches=1`, when memory is low | use another value than 1 |
| A2 | on | `vm.compact_memory=1` | |
| A3 | on | `dotnet build-server shutdown` as the user, when all servers are idle | run while a dotnet build, test or run is alive |
| A4 | on | remove anonymous Docker volumes that no container uses | touch a named volume, use `prune`, run on Docker before 23 |
| A5 | off | remove containers stopped for 7 days, with their anonymous volumes | touch a container of a compose project, or a named volume |
| A5Testcontainers | on | the same for test containers after 2 hours | |
| A6 | on | remove dangling images | |
| A6Unused | off | remove images unused and older than 7 days, when more than 10 GB | remove an image that a container uses |
| A7 | on | limit the Docker build cache to 20 GB | |
| A8 | off | `npm cache clean` above 5 GB | |
| A9 | on | `apt-get clean`, remove disabled snap revisions | remove an active revision |
| A10 | on | keep 30 days of the system journal, when it is above 1 GB | |
| A11 | on | end idle, orphaned dev processes older than 8 hours | touch AI agents, unknown programs, or a process with a terminal |
| A12 | off | remove unused Playwright browsers and the NuGet HTTP cache | |
| A13 | on | move old AI sessions to the archive | delete without a verified copy |
| A14 | on | remove old editor server builds, keep the newest 2 | remove a build that a process uses |
| A15 | on | `fstrim -av` once a week, when `discard` is not on | |
| A16 | on | correct the WSL clock once for each drift | touch the Windows clock; step without a trusted reference |
| A17 | off | the own cleanup commands of pnpm, uv and pip | clean `target/` or other project folders |
| A18 | button | end orphaned AI-agent processes | end one with a terminal, a child, or a recent session |
| A19 | on | stop idle MCP servers | stop one with a child or a terminal |
| A20 | button | restore sessions from the archive | overwrite a file |
| A21 | on | end WSL relays whose client is gone | use SIGKILL; touch a program that is not in the list |
| A23 | on | Windows: remove old entries of `%TEMP%` that are in an allow-list | run elevated; touch other names, links, git trees or `claude` |
| A24 | off | remove the old `bin` and `obj` of .NET projects under `~/git`, as the user | touch any other folder there, a tracked file, or a file that nothing proves a build writes again |
| A25 | off | remove old stopped containers of WSL containers (`wslc`) | force one; touch its volumes, a compose project, or one that runs |
| A26 | off | remove unused images of WSL containers | remove one whose last use is not known, or one that was built here unless the setting says so; by the timer, one that was not watched for long enough |
| A27 | off | remove large files with an old read date in the volumes that the user named | touch a volume that is not named, is in use, is recognised as a database or holds an agent's folder; touch a store of Docker or containerd, a git repository, or the folder of a small database file; by the timer, one that may have been read without a date, or that has a small database file anywhere |

A label `wsl-care.keep=true` protects a Docker object from A4, A5 and A6, and an object of WSL containers from A25, A26 and A27.

### Rules for all actions

- **Commands.** `Processes/Policy` first asks the never-list, then the list of declared commands. A command that is not
  declared does not start. An action can use only its own commands.
- **Never-list.** Any shell; free PowerShell; `git worktree prune`; `docker system prune`; `docker volume prune`;
  `wsl --shutdown`, `--terminate`, `--unregister`; `rm`, `mv` and other delete commands; `sudo`, `env`, `xargs` and
  other wrappers; kill by name. The full list is in `NeverList.cs`.
  A command inside WSL containers runs in one fixed shape, and the list judges the command inside it too. One delete command is allowed there,
  because `IFileSystem` cannot reach those files: the `find` of A27 (`VolumeFileRemoval`), which asks every condition again for each file.
- **`git worktree prune` is there for a reason.** From WSL it removes the registration of every worktree that was made in
  Windows.
- **Files.** A file is deleted only through `IFileSystem`. `DeletionPolicy` judges each path after links are resolved.
- **Protected places.** `~/git`, the folders of AI agents, the temp folder of Claude, each `memory` folder, and the
  parents of these. Nothing in an agent folder is ever deleted. The archive can only move it.
  `~/git` has one exception: A24 may delete `bin` and `obj` directly in a project folder (`DeletionPermit.OldBuildOutput`).
  It works on open folders, compares each file with what it judged, and stops when one is new or different.
- **Processes.** A signal goes to a pid and its start time, through a pidfd. Idle is measured. No history means "not idle".
- **Lists.** Where a preview shows a list, the run acts only on objects that are in the shown list and that are still
  allowed now. A27 binds the yes to the file as it was shown: its size, its dates, and what was known about its volume; A26 binds it to the image, its name, its last known use, and whether later uses are known. One exception: A24 shows the 20 largest projects and its run judges all of them afresh. The preview says so.
- **Limits.** Each child process has a time limit and an output limit. On a timeout its whole process tree is ended.

### Which user

A cleanup in WSL runs as root. For actions in a home folder the target user is `[user] default=` of `/etc/wsl.conf`, or
the only login account with uid 1000 or more. If this is not clear, user actions are refused. Tools of the user run
through `runuser` with a clean environment.

## Settings: three layers

| Layer | Where | Who writes it |
|---|---|---|
| 1. Defaults | `Config/default.json`, in the binary | a release |
| 2. Machine | `/etc/wsl-care/config.json` | root, by hand |
| 3. User | `~/.config/wsl-care/config.json`, on Windows `%APPDATA%\wsl-care\config.json` | `wsl-care config set` |

A later layer wins. Rules:

- `ConfigKeys` is the one register. Each key has a type, a range and a safe direction. There is no key for free command
  text.
- An invalid file or value makes the daemon observe-only: it measures, and cleans nothing.
- Some keys can be set only in the machine layer. Some can only be made stricter by the user.
- Root does not trust the user layer fully. It reads the file only if the target user owns it and it is not a link. When
  WSL interop is off, root takes a user value only in the safe direction.
- When a repair of a broken user file loses values, the daemon keeps the old file as `config.json.broken-<time>` and
  sets `dryRun` to `true`.

The VS Code settings `wslCare.*` are a different thing. They control only the extension: the distro, the poll time and
time limits.

## The archive of AI sessions

Some AI agents delete their own old sessions. The archive moves them to a folder that the person selects, before that
happens.

- **Agents.** Claude Code, Codex, Gemini CLI and Antigravity CLI. Other agents in `agents.json` are only measured
  (`confirmed: false`).
- **Who does it.** A process of the user reads and writes each byte. Root only starts it and records counts.
- **Folder.** `<base>/<agent>/<year>/<month>/<side>/…`. The side is one distro or the Windows host. Each side and month
  has an `index.jsonl`. A key on the machine protects each line against changes.
- **Phase 1, copy.** Create a new file, write, flush, read back, compare the hash, then add the index line.
- **Phase 2, remove, 24 hours later.** Check the archived copy again, rename the original, compare the hash again, then
  remove it. If any file of the session changed, the whole session stays.
- **Restore.** It only creates files. It never overwrites. The archived copy stays.
- **Never moved.** `memory`, settings, login files, SQLite databases, and anything in a git tree.
- **Safe age.** `archive.olderThanDays` + 1 + `archive.marginDays` must not be more than `archive.agentRetentionDays`.
  With the defaults: 14 + 1 + 7 ≤ 30.
- **In use.** On Windows the Restart Manager answers. A Claude session whose id is in a running command line is kept.

## The Windows side

The `.vsix` contains `wsl-care.exe`. It comes from a daemon release and its attestation is checked. It runs without
administrator rights.

| Task in `\wsl-care\` | When | What |
|---|---|---|
| `watch` | every 5 minutes | free space of the Windows volumes (`volumes.json`), CPU history of MCP servers on Windows |
| `archive` | every 4 hours | archive the Windows sessions |
| `cleanup` | every 24 hours | A23. The daemon part is ready. The panel has no button for it yet |
| `windows-time-guard` | start, logon, every 4 hours, clock events | start the Windows Time service. Runs as SYSTEM |

- `wsl-care.exe status` judges `disk.volumeFree` from `volumes.json`, or reads the drives itself when the sample is too old. The distro's
  full run judges the same volumes every 4 hours. It judges the commit charge of Windows (`host.commit`) too, and `wsl-care.exe status`
  measures that one live. For both checks every view and the notification of the extension take the newer of the two readings
  (`src/readings/newest.ts`). When a read of the Windows program fails, its last measurement stays until a full run is newer.
- A person installs each task with a button. The first three run as this user.
- The binary is first copied to `%LOCALAPPDATA%\wsl-care\bin\<digest>\`. So an update of the extension does not break a
  running task.
- `tasks run` starts the work in a Job Object. When the time is over, the whole process tree ends (exit code 84).
- A step with administrator rights shows the exact script first. Then Windows asks for permission.
- The daemon also reads Windows facts from WSL with one fixed PowerShell script: clock, disks, virtual disk files,
  memory.
- `worktrees scan` only reports. It deletes nothing.

## Install and release

**Install.** `install.sh` is a POSIX shell script for root. It downloads one release, checks the `.sha256`, checks the
attestation with `gh` (it brings its own when the machine has none that is new enough), installs `/opt/wsl-care/bin/wsl-care`, the units, `sysstat` and `atop`, and does
one run that only measures. It never changes `.wslconfig` or an existing machine configuration. `--uninstall` keeps the
history. `--purge` removes it. It needs systemd and Ubuntu 24.04 or newer.

**Platforms.** `linux-x64`, `linux-arm64`, `win-x64`.

**Release of the daemon.** After five merged changes release-please opens a pull request, and CI runs both test suites on
it. The run that its merge starts creates the tag
`daemon-v<version>` and a draft release. The tag starts `release.yml`: guard, build and test on three platforms, attest,
publish.

**Release of the extension.** The same, with the tag `extension-v<version>` and `release-extension.yml`. One separate job
signs the file. The Marketplace step needs an approval and uses no stored token (`vsce publish --oidc`).

**Pins.** `src_vs_code/min-daemon.json` has four versions: the oldest daemon that can be shown, the oldest that can act,
the one that *Install daemon* installs, and the one in the `.vsix`. The release guard reads the line "Last verified" in
`POST_DEPLOY.md` on main.

## Build and test

```bash
node scripts/low-priority.mjs dotnet build wsl_care.slnx -c Debug -m:4
./src_daemon/tests/WslCare.Core.Tests/bin/Debug/net10.0/WslCare.Core.Tests   # the same for Cli.Tests and Scenarios
cd src_vs_code && npm ci && npm test
node scripts/source-rules.mjs   # from the root: the rules one source file can break
```

Two suites, Critical and Additional: `--filter-trait suite=critical` in C#, `npm run test:critical` in the extension.

Test projects are programs (xUnit v3). Do not use `dotnet test`. `npm ci` needs a token with `read:packages` in
`NODE_AUTH_TOKEN`, because the webview kit is in GitHub Packages.

## Facts that were measured

All numbers are from one workstation: 24 logical CPUs, 92 GB RAM, WSL 2 with a limit of about 46 GB. Measure again
before you change a rule that depends on one of them.

| Fact | Number | Date | Used by |
|---|---|---|---|
| Free memory of the WSL VM in a slow evening | 0.27 GB of 46 GB; 21 GB inactive, 19 GB page cache | 2026-10-01 | `Thresholds`, A1 |
| Free blocks of 64 KB or larger at that time | 0 | 2026-10-01 | `thresholds.order7WarnBlocks` 32, A2 |
| Free blocks of 512 KB or larger, DMA32 and Normal together, at 15 refused connections of a 16 GB WSL / in normal work | 0 to 2 / more than 400 | 2027-01-01 | `thresholds.order7ActBlocks` 4, A2 |
| Full runs (of 6 a day) that met failed allocations, on three days of that WSL; it had `autoMemoryReclaim=dropcache` and no A2 | 5, 2, 3 | 2026-12-29 to 31 | `kernel.allocationFailuresRecurring` warns at 3 in 24 h; with `dropcache` set the advice is more memory |
| Promised memory (`Committed_AS`): bad evening / calm day | 104 % / 46 % | 2026-10-07 / 02 | `thresholds.committedWarnPercent` 80 |
| Swap left in a bad evening | 2.4 GB of 12 GB | 2026-10-07 | `thresholds.swapFreeWarnGb` 4 |
| CPU pressure: bad evening / calm | 31 % / about 4 % | 2026-10-07 | `thresholds.cpuPressureWarnPercent` 20 |
| Load average 12 on 24 CPUs, but CPU pressure only 1.7 % | 51 % load | 2026-10-12 | idle gate; `archive.maxDeferHours` 24 |
| Unused anonymous Docker volumes | 387 volumes, 59.6 GB | 2026-10-02 | A4: more than 100 volumes or 20 GB |
| Build cache; part older than 7 days | 34.6 GB; almost 0 | 2026-10-02 | A7 uses a size limit, not an age |
| Compose containers that were stopped, but still wanted | 12 of 20 | 2026-10-15 | A5 never takes a compose container |
| Docker keeps only the newest events | 256 | 2026-10-02 | `events follow`, `Events/Coverage.cs` |
| Walk of a folder with many worktrees | about 1.9 million entries in 2 minutes | 2026-10-04 | `walk.maxEntries`, `walk.maxSeconds` |
| Docker Desktop steps the shared clock | every 30 s, 480 in 4 hours | 2026-10-12 | `thresholds.clockJumpsStepperFloorPer4h` 600 |
| Clock jumps back when Windows time was wrong | about 436 in 4 hours | 2026-10-08 | `thresholds.timeJumpsBackWarnPer4h` 10 |
| Windows clock error when its time service was stopped | about 7 200 s | 2026-10-08 | A16 needs a trusted reference |
| MCP servers that work without writing a log | 27 to 54 % of a CPU each | 2026-10-06 | `mcpWatchdog.*`, A19 |
| Work of an MCP server comes about once a minute | a 1 s sample misses it | 2026-10-07 | CPU history, 120 s to 20 min apart |
| A relay ends after SIGTERM | 26 ms; its Windows program about 0.2 s | 2026-10-09 | A21 uses SIGTERM only |
| Claude Code deletes its sessions | after 30 days | 2026-10-02 | `archive.agentRetentionDays` |
| Write to a network drive: from WSL / from Windows | about 2 / 15 files per second | 2026-10-02 | `archive.runBudgetMinutes` 30, two phases |
| Work of the first run while Docker started 12 containers | 4 minutes in the boot | 2026-10-10 | `timer.bootDelayMinutes` 15 |
| `wsl.exe` passes stdin | 650 000 bytes are complete | 2026-10-04 | lists go through `--only -` |
| `wsl.exe` that is closed sends a hang-up signal | a process that ignores it lives on | 2026-10-03 | button runs are systemd units |
| Text of `wsl.exe --list` | UTF-16LE; UTF-8 with `WSL_UTF8=1` | 2026-10-03 | `wsl/` decides from the bytes |
| `wsl.exe -- <cmd>` expands `$`; `--exec` does not | — | 2026-10-03 | always `--exec` |
| Virtual disk file larger than its content | 43.7 GiB | 2026-10-10 | `disk.vhdxGapWarnGib` 20 |
| Disk file of WSL containers that no check named | 930 GiB | 2026-12-31 | `disk.wslcWarnGib` 200 |
| The same disk from inside, named by no check | 13 of 1007 GB free, 99 % used | 2027-01-02 | `disk.wslcFreeCriticalPercent` 3, `disk.wslcFreeWarnPercent` 10 |
| First question to WSL containers, when it starts the machine | 3.8 s | 2027-01-02 | `wslContainers.questionTimeoutSeconds` 60 |
| Files of 100 MB or more in volumes with models | over 99 % of the bytes | 2027-01-02 | `wslContainers.minFileMb` 100 |
| Windows commit charge / compressed memory, busy day | 68.8 % / 6.0 GiB | 2026-10-12 | `hostCommitWarnPercent` 80, `hostCompressionWarnGb` 8 |
| Entries in one Windows `%TEMP%` | 165 579; 138 790 folders older than 7 days | 2026-10-11 | A23 limits, `temp.*` |
| A file that is open can still be deleted on Windows | yes, with share-delete | 2026-10-11 | A23 uses age and names, not "locked" |
| Scan of 321 worktrees | 1.3 million files, 66 GB, 83 s | 2026-10-15 | `worktrees.scanMaxEntries`, `scanMaxSeconds` |
| Oldest `gh` that verifies the attestation | 2.56.0 | 2026-10-03 | `install.sh` |

**Not measured yet:** if a detached run stays alive when every `wsl.exe` is closed and WSL wants to stop the distro.

## Old references in code comments

Comments in the code name plans and measurements that are no longer files: `todo/…`, `research/…`, "plan §15", story ids
such as `E9.S2`. They explain why a line is as it is. Read such a file from the last commit that had it:

```bash
git show 5b672a8:todo/PLAN_wsl_care_daemon.md
git show 5b672a8:research/module_daemon.md
```

Do not write new references of this kind. Write the reason in the comment, or name the issue.
