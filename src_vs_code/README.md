# AI OS Care

**Preview.** A view of what the `wsl-care` daemon measures inside WSL: memory, swap, disk, containers, the biggest holders
and what each cleanup would free — in the status bar and in a side panel — and the daemon's cleanups, each run only after
you confirm it. **Windows with WSL only**; the daemon is installed inside the distribution, by the page
**Machines**.

## What you see

- **The status bar** — `WSL RAM <used>% · swap <x>G · <n> containers`, coloured by the worst memory or kernel warning
  the daemon reports; "WSL stopped" when the distribution is not running. A click opens the panel.
- **The panel** (the *AI OS Care* icon in the activity bar) — short: the list of your machines (this WSL and each server) with their state, and for the
  chosen one **Check now** and **Clean…**, at most ten figures, the last check and cleanup, and the runs, cleanups and bytes freed of
  24 hours, 7 and 30 days. The icons in its title are **Refresh**, **Machines**, **Settings**, **Logs**, **Log database** and the yellow **Help**.
- **The Help** (the yellow question mark in the panel's title) — every page, cleanup and command with a picture, what each error means
  and what to do, in English, Russian, Ukrainian, German and Spanish. Search it by the text of an error, or copy an article for your AI assistant.
- **The Logs page, Now** — everything about the chosen machine: Memory, Top holders, Swap, Disk, Folders, Containers,
  Container starts, Cleanup (what each cleanup would free, with **Clean**, **Select**, **Clean selected** and **Run full
  check now**), Health, AI agents, Last cleanup. *AI agents* shows the daemon's AI-session archive: the folder it archives
  into, per agent what is old enough to be archived, and a warning when an agent's own cleanup deletes its sessions sooner
  than the archive would take them — with **Choose archive folder…**, **Stop archiving** and **Archive now…**. A figure the daemon could not read says
  why ("unavailable — reason"); nothing is shown as a made-up 0. A server shows its rows without buttons.
- **A notification when a check becomes critical** — one message with the daemon's own text, in the window that you work in, with
  **Open panel** and **Do not show for today** (for that one check). A change is told one time, also with several windows and after a reload, and
  the same check is told again only after it was calm for an hour. It uses the answers of the regular poll and changes nothing. Servers are not included.
- **The Log database** (the button with the database in the panel's title) — one database on your PC with the runs of this WSL, of
  Windows and of every server, also of runs that the machine itself no longer keeps. It is filled by itself while you use VS Code. You
  can move it, restore it from a backup, and share it with your other PCs in a folder, for example on a NAS.
- **The Logs page, History** (*Logs* in the panel's title, or beside *Last cleanup*) — what the runs of a period did: This run,
  Today, Yesterday, a day or a range of your LOCAL days (the 90 the daemon keeps). Totals, runs with and without a
  cleanup, the runs that freed the most and the least, each figure's max and min, the MemAvailable and swap trend, and the
  run list — *Show objects* lists every object a run removed, and every command it ran with its exit. The archive's actions are
  named — "archive of AI sessions" (its detail per agent), "restore of archived sessions" (the sessions put back), "stop of
  client-gone relays". Shown exactly
  as the daemon answers; the chosen period survives a reload. **Windows** is in the list of machines too, also while WSL is stopped: its cleanups, with every
  object they removed. An empty list is normal there, and the page says so. Windows has no *Now*.
- **The Settings page** (the gear in the panel's title) — the settings of the chosen machine's `wsl-care` daemon, on one page:
  whether the timer only counts or cleans, whether the daemon installs its own new versions, then every cleanup, when to clean, when to warn, and all other settings with a search.
  Each shows where its value comes from, and your own can be reset. A change that lets more be removed is asked first. A cleanup that is
  on and that the timer of a server leaves out says why. The settings
  of a server are shown and not changed, and so are the few that only the Windows program uses. **Settings of the extension** opens the table under *Settings* below in VS Code.
  **Look and clean now…** in *Cleaning* looks for old `bin` and `obj` folders of .NET projects under `~/git` of that machine, with the age shown above it, and asks before it removes them
  (`act A24`, always alone). The command *AI OS Care: Old build folders: look and clean now…* opens the page at this button.
- **The page *Cleaning on Windows*** (**Cleaning on Windows…** on the Settings page, or *AI OS Care: Cleaning on Windows: old files in the temp folder*) — the cleanup of your
  Windows temp folder by the Windows program of this extension, without WSL and without administrator rights. **Look first** lists on the page what
  can go and what stays. **Install the daily task…**, **Run the task now…** and **Remove the task…** each ask first. In its first 7 days the task
  only counts, and after them it deletes only when you switch off the setting `dryRun` of the Windows program; the page shows the command and never runs it.
  Before a run that deletes, the page looks again and the question names what it found. The last result stands on the page, and
  **Runs on Windows in Logs…** shows every removed folder. Only names on a list go, unchanged for 7 days; the folder `claude` always stays.
- **The Archive page** (**Open archive…** in *AI agents*, or *AI OS Care: Open the AI-session archive*) — what this
  distribution's archive holds: per agent, per month, each archived session with its files, size, status (still at its
  source, removed there, partly back, restored …), whether it is verified, and when it was archived. A session's path is
  shortened to its file name until you press **Show full session paths** — it holds a project's folder name. An unverified
  session removed at its source says how to restore it in a terminal (`--accept-unverified`). Browsing changes nothing.
  The list **Archive of** chooses the side, **This WSL** or **Windows**, and the page always names it. Windows also opens while WSL
  is stopped; it shows its sessions, its last run, and whether its archive task only previews (then nothing was moved). Its
  sessions are restored in a terminal, not from the page.
- **Restore** (on the Archive page, for this WSL) — **Select** verified sessions removed at their source (or **Select month**: the
  newest that fit) and press **Restore**. The page says how many one restore takes. A modal first names what comes back,
  and nothing is restored before you press **Restore**; the daemon copies the files back into the agent's folder as your
  user and never overwrites one. The page shows *Restoring…* while it runs — also after a reload — and reads the archive
  again when it ends, so the restored sessions read *restored*. An unverified session is restored only in a terminal.

- **A GPU that is not working** (since 2026-10-10) — Windows' display adapters are read on their own (unelevated, at start,
  on panel open and *Refresh*, and every `wslCare.gpu.checkMinutes`). Any adapter whose Device Manager code is not 0 is an
  ALERT at the very top of the panel — its name, the code and its meaning, the fix in plain words (whether it needs a
  restart), what it costs (local models such as Ollama run on the CPU or do not start) and Ollama's own last choice from
  its `server.log` — and `· GPU off` on the status bar in the error colour; a check that could not run reads `· GPU ?`.
  A **disabled** adapter (code 22) gets **Enable <name>**: a modal shows the exact elevated script and the program it
  elevates first, then ONE elevated PowerShell (one UAC prompt) re-checks the device and runs `Enable-PnpDevice` for
  exactly it, and the panel says what Windows reports afterwards ("enabled — code 0", or the code it still has and whether
  to restart) and which engine ran: PowerShell 7 — the MSI install, or else the Store build by its resolved package path
  under `%ProgramFiles%\WindowsApps`, each one only when the extension's own read of Windows verified its Microsoft
  signature (at every read, and once more right before the launch) — or Windows PowerShell 5.1 when neither is there.
  While a check runs the *Health* section says so; the last answer stays on screen.

## What it runs, and when

- **Reading** — it asks the daemon four questions: `status --json`, `preview --all --json`, `doctor --json` and
  `--version` — and, for the cleanups' results and the Logs page, three about runs: `runs show <run> --json`,
  `runs --from <instant> --to <instant> --json` and `logs --from <instant> --to <instant> --json` — and, for the archive,
  `archive status --json`, `archive preview --json` and `archive check-base <folder> --json`, and for the Archive page
  `archive list --json`, and for the Settings page `config get --json`. They run as your own user and change nothing.
- **A setting, and only when you change it.** The Settings page writes one setting at a time, as `config set <key> <value>` or
  `config reset <key>` — as your own user, never as root. *Automatic updates* is the one exception: it is root's own setting, and its switch
  runs `update auto on` or `update auto off` as root, after a question. Any other setting that only an administrator may change has no control there.
- **The archive folder.** **Choose archive folder…** opens a folder dialog; the daemon checks the
  folder (as your user, the one that will write the archive) and says why when it cannot hold the archive — then nothing is
  written. An accepted folder is shown with the daemon's warnings, and only **Use this folder** writes it, as
  `config set archive.baseFolder <the folder>` — as your own user, never as root. **Stop archiving** writes the empty value;
  nothing already archived is touched. Nothing is moved when you choose: the daemon archives a session only once it is old
  enough.
- **Archive now…** runs the daemon's archive at once instead of waiting for its timer. It is a cleanup-like root call
  (`act A13 --preview`, then `act A13 --confirm --manual --detach`): a modal first names each agent's sessions and bytes,
  and nothing is moved before you press **Archive**. The daemon moves the sessions as your user with its own binary, and a
  session leaves its agent's folder only after its archived copy was verified. The panel follows the run to its result,
  across a reload, as it follows a cleanup. A first archive over a slow network folder can take long: the section reads **Archiving…** until
  the run ends. Only when the daemon does not say for `wslCare.cleanup.followCeilingMinutes` (30 by default) that it still works, the notice says that
  the run's state is unknown and names the daemon's `runs show`.
- **Cleaning — only after you confirm, and only through seven calls.** A cleanup needs root inside the distribution, so
  the extension has exactly seven root calls, all built in one place and nowhere else: a cleanup's preview
  (`act <ids> --preview`), its run once you confirmed (`act <ids> --confirm --manual --detach`, with the list of volumes
  the preview showed handed over on stdin), stopping a wedged run (`act --stop <run>`), *Run full check now*
  (`collect --detach`), a root check (`--version`), and *Restore*'s preview and run (`act A20 --preview --entry -`,
  `act A20 --confirm --manual --detach --entry -`, the archived sessions' ids handed over on stdin). It never sends the timer's mark, never changes a daemon setting
  other than the archive folder above, and never acts on an action the daemon does not offer. A confirmed cleanup runs in the daemon's own systemd
  unit, so reloading the window does not cut it off: the panel writes the run down before it starts and follows it to its
  result — "Cleaning… A4" after a reload, then what it freed; a run that died says *interrupted*. (Whether the run also
  survives closing every WSL window is measured before the first release.)
- **Each cleanup shows its preview first** — a modal with what each action removes and how much, and a second one for the
  actions that touch your own data or force downloads (A5, A6Unused, A8, A11, A12), naming the setting they use. A preview
  older than five minutes when you confirm is taken again. *Clean selected* runs all ticked rows as one run.
- **The daemon must be new enough to clean.** Whether it may act is decided by what the daemon says it can do; an older
  one reads "Update daemon" and nothing is run.
- **A stopped WSL is never started.** Before each question it asks `wsl.exe` whether the distribution is running; when
  it is not, nothing is called in it. **Start WSL and check** in the panel is the one button that starts it.
- Only the focused VS Code window polls, every `wslCare.refreshSeconds` seconds (default 120), and only for `status`.
  The Windows program is asked too, at most every 120 seconds, also while WSL is stopped. The Windows drives are shown from the newer of the
  two readings, so a full drive is seen in about 7 minutes with the watch task installed.
- No telemetry and no network calls of its own.

## The Windows tasks

Two of the three opt-in scheduled tasks are described here; the third one has the page *Cleaning on Windows*. They run the bundled Windows daemon for you, in a Task Scheduler folder named for the `wsl-care` daemon: `watch` (samples the Windows MCP servers into the daemon's CPU ledger every few minutes) and `archive` (archives the Windows side's aged AI sessions). The panel's *Health* section has three buttons — **Install the Windows watch task**, **Install the Windows archive task** and **Remove the Windows tasks**, and **Run the Windows watch now** / **Archive Windows sessions now** (a press on a task that is not installed says so) (also in the command palette, each ending "(as you, not elevated)…"). A start-now asks Task Scheduler to run the registered task exactly as its next trigger would; if the task is already running nothing new is started and the panel says so.

- **One PowerShell, as you.** It is not elevated, Windows asks nothing, and the task runs as your own account with an interactive token at the least privilege — never SYSTEM. It runs only while you are logged on.
- **A verified copy.** An install first asks the daemon to copy its bundled exe to a staging folder under `%LOCALAPPDATA%` (one folder per SHA-256 digest) and to read the copy back; the task starts THAT copy, never the extension folder. The modal says the copy is already there; a decline leaves it, and *Remove the Windows tasks* deletes it.
- **You read what runs.** The exact PowerShell script — with the task definition the daemon rendered inside it — opens in a read-only tab beside the modal, and the modal names the program (PowerShell 7 when it is installed and verified, else Windows PowerShell 5.1), the triggers, the deadlines and the dry-run state. The extension checks the render before it shows it: your own account, an interactive token, the staged path — nothing else is registered.
- **Dry first.** Until the dry run ends the tasks only sample or preview. This extension never writes the daemon's settings; to turn the dry run off, run the Windows daemon's own `config set dryRun false` (the exe in the extension's `bin` folder) in a terminal once you have read the dry week.
- **Remove** deletes all three tasks, then the folder only when nothing else is in it (the Windows Time guard's task keeps it), then every staged copy; a copy whose exe is still executing is kept and named, and the next install or removal retries it.

## Install the daemon

The button with the cloud at the top of the panel opens the page **Machines**. It lists this WSL, your servers and the other `Host`
names of your SSH configuration, and shows for each: which daemon it has, whether the daemon works, and whether it updates itself.

**Install** or **Update** asks one question and then opens a terminal for each machine that you chose. In WSL no password is asked.
On a server, `ssh` and `sudo` may ask for one in the terminal; the extension never sees it. The terminal downloads the installer of a
fixed release, compares it with the hash that the extension carries, and runs it. The installer checks who built the release. The
settings of the machine and its dry run stay as they are. A server that was new is added to `wslCare.sshHosts`.

**Install or update all** asks once, and then opens a terminal for each machine that lacks the daemon or has an old one.

A machine has one daemon, whatever the number of accounts. When several `Host` names have the same address, port and jump host, the
name that logs in as root has the daemon in its care. The others say "managed by" and that name, and offer no installation.

A machine that is only in your SSH configuration is not contacted before you press **Install** there. A daemon from 0.9.0 on looks for new
releases itself and installs them one day after they came out, unless you turned that off.

The machine needs systemd and Ubuntu 24.04 or newer. The installer checks that and stops before it changes anything.

## Servers

The panel can show Linux servers beside WSL, without a remote window on each. Put the `Host` aliases of your OpenSSH
configuration (`%USERPROFILE%\.ssh\config`) into `wslCare.sshHosts`:

```json
"wslCare.sshHosts": ["my-server", "my-other-server"]
```

Each server needs three things: the `wsl-care` daemon, a key that works without a question, and a host key that this computer
knows already. The buttons at the top of the panel and of the Logs page then choose the machine: this WSL, or a server. The line
below them shows its state, memory, swap, disk and the age of the reading. The panel shows the figures and the totals of the chosen
machine, and the Logs page all its rows and its history. The status bar shows a server only when it is critical.

The extension runs six commands there by itself, and each only reads: `wsl-care status --json` every few minutes, and `logs`, `runs`,
`runs show`, `preview` and `config get` for the server that you chose. They change nothing on the server except the daemon's own log of the call.

*Check now*, *Clean…* and *Stop* work on the chosen server too. *Clean…* shows what the `wsl-care` daemon of that server would remove and
asks first. For these three the alias must log in as root on the server; another account can only read, and the panel says so. Volumes are
never cleaned on a server, because a volume without a container can hold a database.

The extension reads and stores no key or password and never accepts an unknown host key of the server. A jump host (`ProxyJump`)
follows your own OpenSSH configuration: set `BatchMode yes` and `StrictHostKeyChecking yes` for it there.

## Settings

All are user settings only (`"scope": "application"`), so a repository's `.vscode/settings.json` cannot change them:

| Setting | Default | Meaning |
|---|---|---|
| `wslCare.distro` | empty | The distribution to show. Empty means WSL's default distribution. A name `wsl.exe --list` does not report is refused before anything starts. |
| `wslCare.sshHosts` | empty | Up to 10 `Host` aliases of your own OpenSSH configuration: Linux servers to show beside WSL. See *Servers*. |
| `wslCare.refreshSeconds` | 120 | How often the focused window asks for `status`, in seconds (at least 30). |
| `wslCare.notifications` | critical | When a notification tells about a check of this WSL or of Windows: `off`, `critical` (a check becomes critical) or `criticalAndWarning` (also when it gets a warning). |
| `wslCare.helpLanguage` | auto | The language of the Help page: `auto` (the language of VS Code, else English), `en`, `ru`, `uk`, `de` or `es`. |

`wslCare.timeouts.windowsTasksSeconds` (60, 10–600) bounds the ONE PowerShell of an install or removal of the Windows tasks, and `wslCare.windowsTasks.busyRetrySeconds` (3, 1–60) is the wait before the ONE retry when the daemon's run lock is busy.

Every other number the extension uses is a setting too — each with its range; a value outside it is clamped. A call's
ceiling can never be set at or below the daemon's own worst case for that call: its minimum is that worst case plus 10 s.

| Setting | Default | Range | Meaning |
|---|---|---|---|
| `wslCare.timeouts.statusSeconds` | 20 | 12–600 | How long `status --json` may take before `wsl.exe` is stopped and the call reads "timed out", in seconds. |
| `wslCare.timeouts.windowsStatusSeconds` | 20 | 20–600 | How long `status --json` of the bundled Windows daemon may take before it is stopped and the reading reads "timed out", in seconds — it waits one MCP CPU window, can wait for a drive that does not answer, and starts no process. |
| `wslCare.timeouts.windowsTempPreviewSeconds` | 180 | 130–3700 | How long *Look first* on the page *Cleaning on Windows* may take, in seconds: it only reads what the cleanup of the Windows temp folder could delete. It must be longer than `temp.scanMaxSeconds` of the Windows program (120 by default), so raise both together. At this limit the look and everything it started are ended, and no result is shown. |
| `wslCare.timeouts.serverStatusSeconds` | 20 | 12–120 | How long one read of a server may take, the connection included, before `ssh.exe` is stopped, in seconds. |
| `wslCare.servers.refreshMinutes` | 5 | 1–1440 | How often the focused window reads each server, in minutes. A server that failed three times is asked less often: up to an hour apart, or at the set interval if that is longer. |
| `wslCare.timeouts.versionSeconds` | 20 | 10–600 | How long `--version` may take (also the privileged check before a cleanup), in seconds. |
| `wslCare.timeouts.doctorSeconds` | 120 | 119–3600 | How long `doctor --json` may take, in seconds — at least its worst case: four `systemctl show`, `systemctl --version` and `docker version`, each to its ceiling. |
| `wslCare.timeouts.previewSeconds` | 350 | 340–7200 | How long `preview --all --json` (one Docker snapshot, up to 100 containers) may take, in seconds. |
| `wslCare.timeouts.previewPerDockerRowSeconds` | 350 | 340–7200 | A cleanup's preview (`act <ids> --preview`) takes ONE Docker snapshot per Docker row (A4–A7): its ceiling is this many seconds per Docker row, plus A9's snap listing and a margin. |
| `wslCare.timeouts.collectSeconds` | 180 | 60–1800 | How long one call for the log database may take, in seconds: a page of runs from a machine (at most 3 MB, over SSH for a server), or storing it. |
| `wslCare.timeouts.logDatabaseSeconds` | 1200 | 1020–7200 | How long moving, restoring or sharing the log database may take, in seconds. It is above the time after which the daemon itself gives up a copy to the shared folder. |
| `wslCare.timeouts.runReadSeconds` | 20 | 10–600 | How long `runs show`, `runs` and `logs` may take, in seconds — and the archive calls that start no child: `archive status`, `archive check-base` and the archive folder write (`config set archive.baseFolder`, which judges the folder again). Raise it when the archive folder is on a slow network share. |
| `wslCare.timeouts.archivePreviewSeconds` | 630 | 610–7200 | How long `archive preview --json` (what the AI-session archive would move) and `archive list --json` (what it holds, the Archive page) may take, in seconds — above the daemon ceiling `archive.previewTimeoutSeconds` at its maximum (600). |
| `wslCare.timeouts.detachSeconds` | 690 | 681–7200 | How long a cleanup's confirm or *Run full check now* may take to hand the run to its unit, in seconds — at least the daemon's worst case: the shown list, one `systemctl show` per queued request (up to 32), the start and one more `systemctl show`. A detach that outruns it is followed as "outcome unknown", never reported as failed. |
| `wslCare.timeouts.wslListSeconds` | 15 | 5–300 | How long each of the three `wsl.exe --list` questions asked before a daemon call may take, in seconds (measured: about 50 ms each, warm). |
| `wslCare.timeouts.stopSeconds` | 150 | 134–3600 | How long *Stop* (`act --stop`, one `systemctl stop`) may take, in seconds. |
| `wslCare.cleanup.followPollSeconds` | 4 | 2–60 | While a cleanup is in flight, how often the focused window asks `status`, in seconds. |
| `wslCare.cleanup.unknownDetachFollowSeconds` | 60 | 10–600 | A detach whose outcome is unknown and named no run id: how long the panel looks for its run in `status.running` before it hands the question to the durable poll, in seconds. |
| `wslCare.cleanup.followCeilingMinutes` | 30 | 5–1440 | How long a cleanup is followed, while the daemon does not say that it still works, before it reads "state unknown" with its run id, in minutes (after one last read of its record). |
| `wslCare.cleanup.requestGraceSeconds` | 90 | 70–900 | How long a confirm whose run id was never seen waits before it is resolved from the run history, in seconds (above the daemon's own 60 s request grace). |
| `wslCare.cleanup.previewRounds` | 3 | 1–10 | How many times a preview that expired before the last confirmation is taken again before the cleanup is given up, saying so. |
| `wslCare.cleanup.previewExpiryMinutes` | 5 | 1–60 | A preview older than this when you confirm is taken again first, in minutes. |
| `wslCare.cleanup.recordReadTries` | 3 | 1–10 | How many times the record of a finished cleanup is read (`runs show`, `runs`) before it reads "the record could not be read". |
| `wslCare.cleanup.recordReadBackoffSeconds` | 8 | 1–300 | How much longer each new try of a failed record read waits than the one before, in seconds (the first try at once). |
| `wslCare.cleanup.settleAtOnce` | 4 | 1–32 | How many followed cleanups are settled at the same time in one poll. |
| `wslCare.cleanup.tombstoneMinutes` | 10 | 1–1440 | How long a cleanup another window removed from the shared journal is remembered as removed, so a stale list in a second window does not write it back, in minutes. |
| `wslCare.cleanup.resultsKept` | 5 | 1–50 | How many past cleanup results *Last cleanup* in the panel lists (newest first; the daemon keeps them all). |
| `wslCare.cleanup.journalEntries` | 32 | 4–256 | How many started cleanups whose result has not appeared yet the extension keeps following; past it a new cleanup is refused, none dropped. |
| `wslCare.timeouts.gpuQuerySeconds` | 20 | 5–120 | How long the read-only query of Windows' display adapters behind the panel's GPU alert may take, in seconds (measured: 0.6–1.5 s, once 6.2 s). |
| `wslCare.timeouts.gpuEnableSeconds` | 120 | 30–600 | How long *Enable <GPU>* may take, in seconds — it waits for YOU at the UAC prompt, then enables one display adapter. |
| `wslCare.gpu.checkMinutes` | 15 | 0–1440 | How often Windows' display adapters are read for the GPU alert, in minutes, besides when the panel opens or is refreshed (0 = only then). Each read starts one Windows PowerShell. |
| `wslCare.gpu.enableSettleSeconds` | 3 | 0–60 | How long *Enable <GPU>*'s elevated script waits after `Enable-PnpDevice` before it ends, so the re-read that follows sees the driver started, in seconds. |
| `wslCare.gpu.ollamaLogTailKiB` | 256 | 16–4096 | How much of the end of Ollama's server.log is read for the device it last chose, in KiB. |
| `wslCare.logs.collectMinutes` | 30 | 5–1440 | How often the focused window collects the run logs of each machine into the log database, in minutes. |
| `wslCare.logs.copyHours` | 24 | 0–168 | How often the focused window copies the log database to the shared folder, in hours (0 = only by the button on the page *Log database*). It does nothing while no folder is chosen there. |
| `wslCare.logs.maxRunIndex` | 9999 | 100–100000 | The largest run-list index the Logs page may name (a bound on its messages; the host still checks the index against the list it read). |

Some numbers are NOT settings, because they mirror the daemon and a second copy could drift: the days of history it
keeps, the clock skew and grace it allows a request, how long it waits after a killed command and for `systemctl stop`.
They are read from the daemon's own `status` answer (`limits`), each with its default until a daemon says otherwise —
and every call's ceiling is raised, when needed, to stay above the daemon's worst case under them.

## Workspace trust

AI OS Care works in untrusted (Restricted Mode) workspaces too, and that is deliberate: no input from the workspace reaches a
root call. Every setting it reads is `"scope": "application"` — a user setting, which a repository's
`.vscode/settings.json` cannot set — and none of its calls takes a value from the open folder, its files or its tasks.
What a cleanup acts on comes from the daemon's own preview and your confirmation in a VS Code dialog, never from the
workspace, so trusting or not trusting a folder changes nothing about what it can run.

## Requirements

- Windows 10/11 with WSL 2. The extension runs on the Windows side (also in a Remote – WSL window); on any other system
  it says "Windows + WSL only" and asks nothing.
- VS Code 1.85 or newer.
- The `wsl-care` daemon in the distribution (see above).

## Source, issues and licence

Source and issues: [github.com/oleksandrdubyna88/wsl_care](https://github.com/oleksandrdubyna88/wsl_care). MIT licence.
Every release's `.vsix` is also attached to its GitHub release, with a build-provenance attestation.
