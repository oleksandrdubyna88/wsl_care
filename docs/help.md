<!-- Written by src_vs_code/scripts/help-doc.mjs from src_vs_code/media/help/en.json. -->

- [Start with AI OS Care](#start-with-ai-os-care)
- [The side panel and the status bar](#the-side-panel-and-the-status-bar)
- [The timer only counts](#the-timer-only-counts)
- [Machines: install and update the daemon](#machines-install-and-update-the-daemon)
- [Updates](#updates)
- [Servers](#servers)
- [Check now and the timer](#check-now-and-the-timer)
- [Clean…](#clean)
- [A cleanup does not finish](#a-cleanup-does-not-finish)
- [All cleanups and other actions, A1 to A27](#all-cleanups-and-other-actions-a1-to-a27)
- [Old build folders of .NET](#old-build-folders-of-net)
- [WSL containers: clean what is not used](#wsl-containers-clean-what-is-not-used)
- [Top holders: programs that hold memory](#top-holders-programs-that-hold-memory)
- [Logs, view Now](#logs-view-now)
- [Logs, view History](#logs-view-history)
- [Memory and swap](#memory-and-swap)
- [Disk space](#disk-space)
- [Docker and its containers](#docker-and-its-containers)
- [Health: all checks and their limits](#health-all-checks-and-their-limits)
- [Log database](#log-database)
- [Shared folder (NAS)](#shared-folder-nas)
- [Settings of the daemon](#settings-of-the-daemon)
- [A setting has no effect](#a-setting-has-no-effect)
- [Settings in VS Code](#settings-in-vs-code)
- [Windows Time](#windows-time)
- [Graphics card is off](#graphics-card-is-off)
- [Windows tasks: watch and archive](#windows-tasks-watch-and-archive)
- [Cleanup of the Windows temp folder](#cleanup-of-the-windows-temp-folder)
- [AI agents](#ai-agents)
- [Archive of AI sessions](#archive-of-ai-sessions)
- [Page Archive: look and restore](#page-archive-look-and-restore)
- [Is the machine busy: wsl-care busy](#is-the-machine-busy-wsl-care-busy)
- [Commands of wsl-care](#commands-of-wsl-care)
- [Git worktrees on Windows](#git-worktrees-on-windows)
- [Logs of the program itself](#logs-of-the-program-itself)
- [What it never does](#what-it-never-does)
- [Remove AI OS Care](#remove-ai-os-care)
- [Ask an AI, or search by an error](#ask-an-ai-or-search-by-an-error)

# Start

## Start with AI OS Care

AI OS Care watches the memory, the disk, Docker and your development tools inside WSL. It shows the figures in VS Code, and it can clean up.

It has two parts. The extension is what you see in VS Code. The daemon is a small program with the name `wsl-care`: it works inside WSL, measures, and does the cleaning.

It can also watch Linux servers through SSH. See [Servers](#servers).

### Why you need it

After days of builds, tests and AI agents, WSL holds much memory and Docker holds much disk space. AI OS Care shows what holds it. Later it can remove the leftovers by itself.

### Set it up

You need:

- Windows (64-bit, x64) with WSL 2. A distribution of WSL 1 does not work.
- Ubuntu 24.04 or newer in WSL, with systemd. systemd is the part of Linux that starts services.
- VS Code 1.85 or newer.

If you use Docker, have it running while you install.

### How to use it

Install the daemon:

- Click the icon **AI OS Care** in the activity bar of VS Code. The panel says that the daemon is not installed. If it says `WSL stopped`, press **Start WSL and check** first.
- Press **Install daemon**. The page [Machines](#machines-install-and-update-the-daemon) opens.
- Press **Install** in the line **This WSL**, and then **Install** in the question.
- A terminal opens and shows each step. In WSL it asks for no password. On a server, `ssh` and `sudo` may ask for one. You type it into the terminal, and the extension never sees it.
- Wait for the end. The first full check is near the end and can take several minutes. Then the installer checks that everything works.

The installer also adds the two Linux tools `sysstat` and `atop` when they are missing. They record the load of the machine.

What happens next:

- The panel and the status bar show the figures. See [The side panel and the status bar](#the-side-panel-and-the-status-bar).
- A timer inside WSL starts a full check every 4 hours. This is the default. It works only while WSL runs.
- In the first 7 days the timer only counts what it could remove. It removes nothing.
- After that week it still only counts, until you let it clean. See [The timer only counts](#the-timer-only-counts).
- The daemon installs its own new versions. See [Updates](#updates).

You do not have to wait. **Check now** measures at once, and **Clean…** cleans after a question.

### When something goes wrong

- **You see** The status bar shows `AI OS Care: daemon not installed`.
  - **Why** The extension is there, but the daemon is missing in this distribution.
  - **What to do** Press **Install daemon** in the panel.
- **You see** The terminal says `systemd is not running here, and wsl-care needs it.`
  - **Why** systemd is switched off in this distribution.
  - **What to do** Add the two lines `[boot]` and `systemd=true` to `/etc/wsl.conf`. Close your work in WSL, run `wsl --terminate Ubuntu` in Windows with the name of your distribution, and install again.
- **You see** `unsupported distro`
  - **Why** The distribution is older than Ubuntu 24.04.
  - **What to do** Use a distribution with Ubuntu 24.04 or newer. If you have one already, write its name into the setting `wslCare.distro`.
- **You see** `needs WSL 2`
  - **Why** The distribution runs as WSL 1.
  - **What to do** Convert it with `wsl --set-version Ubuntu 2` in Windows, or choose another one in the setting `wslCare.distro`.
- **You see** The terminal says `This did not work. The reason is above. Press Enter to close.`
  - **Why** The installation stopped at one step.
  - **What to do** Read the lines above this one before you press Enter. Correct the reason and press **Install** again.

## The side panel and the status bar

The side panel is the short view of one machine: this WSL or a server. It opens with the icon **AI OS Care** in the activity bar.

The status bar at the bottom of VS Code shows the most important figures all the time. A click on it opens the panel.

### Why you need it

You see at once whether the machine has a problem, and you can check or clean it from the same place. All details are on the page Logs, see [Logs: Now](#logs-view-now).

### How to use it

The panel from top to bottom:

- **The graphics card of this PC**, only when it does not work. Press the line to read all of it. It stays there for every machine.
- **Machines.** The list of your machines: **This WSL**, then your [servers](#servers). Each line has the name, what it is, and its state: `ok`, `warning`, `critical`, or `not read`. Press a line to choose the machine. Everything below is about the chosen one.
- **The chosen machine.** Its name, and a line that says how old the figures are, for example `Read 4 min ago`. **Open in Logs** opens the page with all details.
- **Check now** and **Clean…** (it cleans what is switched on for the timer). The line below says if it can clean now.
- **Messages.** What this machine needs: a server that does not answer, a stopped WSL, an old daemon, or a timer that only counts. Some messages have a button, for example **Update daemon**.
- **Now.** At most ten figures. Swap is disk space that Linux uses when memory is full. **A cleanup can free** is what the last dry run counted, or what could be removed now.
- **Cleanup.** The last check, the last cleanup, and a table with the runs, the cleanups and the freed bytes of 24 hours, 7 days and 30 days.
- **Only on this PC.** The Windows disks and the empty space in the virtual disk. Only This WSL has this part. The Windows program reads the disks too. So this figure is also new while WSL is stopped and the other figures are old (see [Disk space](#disk-space)).

The icons in the title are **Refresh**, **Machines**, **Settings**, **Logs**, **Log database** and the yellow question mark of this help. The commands are also in the Command Palette of VS Code: press F1 and type `AI OS Care`.

The status bar normally reads `WSL RAM 41% · swap 0.0G · 5 containers`. Yellow is a warning about memory or load, a restart that is needed, or a graphics card that could not be checked. Red is critical: memory, a full Windows drive, a graphics card that is off, or a server. More marks can follow:

- `· update daemon`: a newer daemon is available.
- `· GPU off`: a graphics card does not work. `· GPU ?`: this could not be checked. See [Graphics card](#graphics-card-is-off).
- `· <drive>: low space`: a Windows drive is almost full.
- `· Windows: low memory`: Windows is short of memory, and WSL does not answer. See [Memory](#memory-and-swap).
- `· web: critical` or `· 2 servers: critical`: a server needs you.
- `?` in place of a number: this figure could not be read. Hold the mouse over the bar to see why.

The colours come from your theme. Without figures the bar shows a short reason, for example `WSL stopped`.

Only the VS Code window that you work in asks for new figures, every 120 seconds. You can change this in `wslCare.refreshSeconds`.

**Notifications.** When a check becomes critical, for example the memory or a full Windows drive, VS Code shows one message with the words of the daemon. **Open panel** shows This WSL here. **Do not show for today** hides this one check until midnight. Each change is told one time, also with several windows open and after a restart of VS Code. The check is told again only after it was not critical for an hour, so a value that moves around its limit makes one message. The message changes nothing on your machine. Servers are not told this way: the status bar and the list **Machines** show them. To switch the messages off, or to get them for warnings too, change `wslCare.notifications`.

### When something goes wrong

- **You see** `WSL stopped`
  - **Why** The distribution does not run. The extension never starts a stopped WSL by itself.
  - **What to do** Press **Start WSL and check** in the panel, or open a WSL terminal. An installation of the daemon starts WSL too, and it asks you first.
- **You see** A figure says `not read`.
  - **Why** The daemon gave no value for it. It is not zero.
  - **What to do** Press **Refresh**. If it stays, press **Check now**: some figures come only from a full check.
- **You see** A machine in the list says `critical` or `warning`.
  - **Why** That machine has a problem, also when you look at another one now.
  - **What to do** Press its line, then **Open in Logs**. For a server the section Findings says what it is, for This WSL the section [Health](#health-all-checks-and-their-limits).
- **You see** The figures are paler, and the line says `No answer. Figures from 2 h ago`.
  - **Why** The machine does not answer now. You see its own last figures, never those of another machine.
  - **What to do** Read the message below the buttons: it says why. Correct it and press **Refresh**.
- **You see** `Windows + WSL only`
  - **Why** This VS Code does not run on Windows.
  - **What to do** Use the extension in VS Code on Windows. A window that is connected to WSL is fine.
- **You see** `AI OS Care: timed out`
  - **Why** The daemon did not answer in time. Often the machine is very busy.
  - **What to do** Wait a little and press **Refresh**. If it happens often, raise `wslCare.timeouts.statusSeconds`.

## The timer only counts

A dry run is a run that only counts. It finds everything that a cleanup would remove, writes down how much it is, and removes nothing.

After an installation the timer works like this. Two things hold it back:

- The first 7 days after its first run. They cannot be made shorter. An administrator can make them longer.
- The setting `dryRun`. It is on by default and does not switch itself off.

The timer cleans only when the week is over **and** `dryRun` is off. So it cleans nothing until you allow it.

### Why you need it

You can see what the timer would remove on your machine before it removes anything. If a cleanup is not for you, switch it off in this time.

### How to use it

See what it counted:

- The panel says `The newest timer run was a dry run: it cleaned nothing.` When it is known, it also says how much the last run would have freed.
- Open the page [Logs: History](#logs-view-history). The column **Dry run** says `yes`. **Show objects** lists the details of a run.

Let the timer clean in this WSL:

- Press the gear in the title of the panel. The page Settings opens.
- Look at the section **Cleaning** and switch off what you do not want.
- At the top, next to **The timer:**, press **Clean**.
- Read the question `Let the timer clean?` and press **Let it clean**.

Or do the same in a WSL terminal, as your own user:

```
wsl-care config set dryRun false
```

You may do this on the first day. The timer then starts to clean when the 7 days are over. **Only count** on the same page takes it back.

On a server the page Settings only shows the value. Log in there as root, and write `"dryRun": false` into `/etc/wsl-care/config.json`. The command above does not help there: on a server the settings of an ordinary account can make the timer more careful, but not less.

**Your own buttons are different.** **Clean…** and the other cleanup buttons remove for real after you confirm, also in the first week. The automatic [update](#updates) of the daemon works in this time too.

### When something goes wrong

- **You see** `The newest timer run was a dry run: it cleaned nothing.`
  - **Why** The first week is not over, or `dryRun` is still on.
  - **What to do** Open the page Settings. When **Only count** is active, press **Clean**. When **Clean** is active already, wait for the end of the week.
- **You see** You switched to **Clean**, and the next timer run still says `yes` under Dry run.
  - **Why** The first 7 days count from the first run of the timer, whatever the setting says.
  - **What to do** Nothing to do. The timer starts to clean by itself after them.
- **You see** The timer cleaned before, and now it only counts again.
  - **Why** A settings file had an error and was repaired by a command. When the repair lost a value, the daemon switches `dryRun` on to be safe.
  - **What to do** Check your switches on the page Settings, then press **Clean** again. See [A setting has no effect](#a-setting-has-no-effect).
- **You see** A machine with several accounts does not run some cleanups, although it may clean.
  - **Why** The daemon cannot tell for which account it should work. A server then runs only the cleanups of the machine itself. WSL runs none.
  - **What to do** Name one account in `/etc/wsl.conf`: the line `[user]`, and below it `default=` with the name of the account.
- **You see** The timer still cleans nothing, and the page Settings says `because a settings file has an error`
  - **Why** With an error in a settings file the daemon only watches. It removes nothing, whatever `dryRun` says.
  - **What to do** Correct the file. See [A setting has no effect](#a-setting-has-no-effect).

## Machines: install and update the daemon

The page **Machines** lists this WSL and your servers. It shows which daemon each one has, whether the daemon works, and whether it updates itself. You install and update the daemon here.

### Why you need it

Each machine has its own daemon. Here you see all of them together, and you do not have to log in on each one to find an old or a broken one.

### Set it up

The list needs no setup. It holds:

- this WSL,
- the servers of the setting `wslCare.sshHosts`,
- the other `Host` names of your SSH configuration, the file `%USERPROFILE%\.ssh\config`.

Names with `*` or `?`, Git services like GitHub, and files that come in with `Include` are left out. **Add another server…** adds a name that is missing. The name must work in your SSH configuration.

### How to use it

Open the page with the cloud icon in the title of the panel. It checks this WSL and all your servers together. A name that is only in your SSH configuration is not contacted before you install on it and confirm.

The columns:

- **Machine**: the name, and where it comes from.
- **Daemon**: the installed version.
- **Works?**: the answer of the daemon's own check, for example `yes, last run completed, 0.4 h ago`.
- **Updates itself**: `yes`, or why not.

The buttons:

- **Install** or **Update** in a line works on this machine. When the machine did not answer, the button is called **Install or update**. It is missing when there is nothing to do.
- **Check** looks at one machine again, **Check all** at this WSL and the servers of your settings. This is a check of the installation. It does not measure like [Check now](#check-now-and-the-timer).
- **Install or update all** works on each machine that lacks the daemon or has an old one. This includes names that are only in your SSH configuration, so read the list in the question.
- **Install or update the chosen ones** works on the lines that you ticked.

Before an installation you get one question with the list of the machines. Press **Install**. Each machine then gets its own terminal. In WSL no password is asked. On a server, `ssh` and `sudo` may ask for one there.

Settings and the dry run stay as they are. A new server is added to `wslCare.sshHosts` when its daemon answers.

### When something goes wrong

- **You see** `managed by web`
  - **Why** This name leads to the same machine as `web`. A machine has one daemon, whatever the number of accounts. The name that logs in as root takes care of it. Without one, it is the first name that answered.
  - **What to do** Nothing to do. Install and update in the line `web`.
- **You see** `not contacted`
  - **Why** The name is only in your SSH configuration.
  - **What to do** Press **Install** if you want to watch this server. If not, leave it.
- **You see** **Works?** starts with `no:`
  - **Why** The daemon found a problem in its own check, for example a service that does not run.
  - **What to do** Read the text after it. Correct it and press **Check**. More is in [Health](#health-all-checks-and-their-limits).
- **You see** `web: not installed, ssh could not connect or log in. Run "ssh web" in a terminal to see why`
  - **Why** SSH did not reach the server, or the login was refused.
  - **What to do** Run `ssh web` in a Windows terminal and correct what it says. Then press **Install** again.
- **You see** `its terminal was closed before the end, so it is not known if it is installed`
  - **Why** You closed the terminal while it worked.
  - **What to do** Choose this machine in the side panel and press **Refresh** in its title. Then look at the column **Daemon** again. Install again if it is empty or old, or if the machine is not in the side panel yet. A second installation does no harm.
- **You see** `the setting wslCare.sshHosts holds 10 servers already`
  - **Why** The daemon is installed, but the list of servers is full.
  - **What to do** Take a server that you do not need out of `wslCare.sshHosts`. Then use **Add another server…**.

## Updates

The daemon in WSL or on a server installs its own new versions. You do not have to do anything after the first installation. This works from version 0.9.0 on.

The extension is updated by VS Code like any other extension. The Windows program of AI OS Care comes inside the extension and is updated with it.

### Why you need it

An old daemon misses corrections and new cleanups. The automatic update keeps every machine current, and it puts the old version back when the new one does not work.

### Set it up

Nothing to set up. Automatic updates are on by default.

### How to use it

**When it updates.** After a full run of the timer that ended well, the daemon looks for a new version. It installs the version when all of this is true:

- The settings `update.auto` and `update.check` are on, as they are by default.
- The version has been out for at least 24 hours. This is the default of `update.minAgeHours`.
- Its checksum is right, and GitHub's proof says that the project itself built it.
- The new program starts on this machine and accepts your settings.

**The way back.** The new version has two minutes to answer. It must also be healthy if the old one was. If not, the old files come back, and this version is tried again after 7 days. When a download or a check before that failed, it tries again after one day. An update that a power failure cut is taken back when the machine starts again. Your settings are never changed.

**Update now.** This does not wait 24 hours, and it works when automatic updates are off. Open the page [Machines](#machines-install-and-update-the-daemon) and press **Update**. Or run this in a terminal of the machine:

```
sudo wsl-care update run
```

To see what the automatic update would do next, without a change:

```
wsl-care update next
```

**Turn it off in this WSL.** On the page Settings, in the section **Updates**, switch off **Automatic updates** and confirm with **Turn off**. Only an administrator can change the waiting time, in `/etc/wsl-care/config.json`.

**Turn it off on a server.** Log in there and run:

```
sudo wsl-care update auto off
```

`sudo wsl-care update auto on` switches it on again.

### When something goes wrong

- **You see** `AI OS Care: daemon 0.8.0 is installed, 0.11.0 is available.`
  - **Why** The daemon is older than the version that the extension knows. You get this notification one time for each pair of versions, and only for this WSL. Your servers are on the page Machines.
  - **What to do** Press **Update**. The page Machines opens, and you start the update there. A daemon older than 0.9.0 needs this one time.
- **You see** The column **Updates itself** says `yes, but 0.11.0 did not work:` and a reason.
  - **Why** The last update failed, and the old version still runs.
  - **What to do** Read the reason. Press **Update** to try again now, or wait until the daemon tries again by itself.
- **You see** `no, turned off there`
  - **Why** Somebody switched automatic updates off on this machine.
  - **What to do** Switch them on again, or update by hand on the page Machines.
- **You see** `not yet: this version can not`
  - **Why** The daemon of this machine cannot update itself. This came with version 0.9.0.
  - **What to do** Press **Update** in this line. After that it updates itself.
- **You see** The reason says `MiB are free and an update needs 512`.
  - **Why** The disk of the machine is almost full.
  - **What to do** Free some space, see [Disk](#disk-space). Then press **Update**.

## Servers

The panel can also show Linux servers, up to 10 of them. You do not need a remote window for each one.

The extension connects with the `ssh` program of Windows and your own SSH configuration. It stores no key and no password.

### Why you need it

A full disk or too little memory on a server shows up in VS Code before something stops. You can check and clean the server with the same buttons as your WSL.

### Set it up

The server runs Ubuntu 24.04 or newer with systemd. Windows needs its own OpenSSH client, which is part of Windows. Then each server needs three things: the daemon, a key that works without a question, and a host key that this PC knows. The host key is how SSH recognises the server.

1. Give the server a name, a so-called alias, in `%USERPROFILE%\.ssh\config`:

```
Host web
  HostName web.example.com
  User root
  IdentityFile ~/.ssh/id_ed25519
```

2. Connect one time in a Windows terminal. Compare the host key that SSH shows with the real one, and accept it:

```
ssh web
```

3. Install the daemon on the page [Machines](#machines-install-and-update-the-daemon). The server is then added to your settings. If the daemon is there already, use **Add another server…**, or write the setting yourself:

```
"wslCare.sshHosts": ["web", "build"]
```

A key with a passphrase works only when an SSH agent holds it, because the extension cannot ask you for it.

### How to use it

Press the line of the server in the list **Machines** of the panel. The panel, the page Logs and the page Settings then show this server. The figures are read every 5 minutes while you use VS Code (`wslCare.servers.refreshMinutes`).

**Which account.** Any account that can run `wsl-care` is enough to see the figures. **Check now**, **Clean…** and **Stop** need an alias that logs in as root. The extension never uses `sudo` for them.

**What is different on a server:**

- A Docker volume without a container is never removed, because it can hold a database. But when a stopped container is removed, its volumes without a name go with it.
- The page Logs shows the rows without buttons. Use the buttons in the side panel.
- The settings of a server are shown and not changed. Change them on the server.
- There are no figures about Windows, no archive of AI sessions and no message that the timer only counts. See [The timer only counts](#the-timer-only-counts).

If you reach the server through a jump host, set `BatchMode yes` and `StrictHostKeyChecking yes` for the jump host in your SSH configuration.

### When something goes wrong

- **You see** `the host key is not known: connect one time in a terminal and check the key`
  - **Why** This PC never connected to the server.
  - **What to do** Run `ssh web` in a Windows terminal, check the key and accept it. Then press **Refresh**.
- **You see** `the host key CHANGED: do not connect before you know why`
  - **Why** The server shows another key than before. It may be a new installation, or another machine that answers in its place.
  - **What to do** Ask the person who runs the server. Remove the old key with `ssh-keygen -R` and the address only when you know the reason.
- **You see** `authentication failed: check the alias and the key; polling can not ask for a password`
  - **Why** The server refused the key, or the login needs a password or a passphrase.
  - **What to do** Test it in a Windows terminal with `ssh -o BatchMode=yes web /opt/wsl-care/bin/wsl-care status`. This must work without a question. Use the `ssh` of Windows, not the one of Git Bash.
- **You see** `The account of "web" may not clean on that server.`
  - **Why** The alias logs in with an ordinary account.
  - **What to do** Use an alias with `User root` for this server. The server must allow a root login with a key.
- **You see** `the wsl-care daemon is not installed`
  - **Why** SSH works, but the daemon is missing or cannot start.
  - **What to do** Open the page Machines and install it.
- **You see** `does not answer` with the name of the server, and a reason
  - **Why** The newest connection failed. You see the older figures, and the line under the name says from when they are. After three failures the server is asked less often, up to one hour apart.
  - **What to do** Correct the reason and press **Refresh**. This asks the server at once, unless it was asked in the last 30 seconds.
- **You see** `the name is not known: check the alias in your SSH configuration`, or `the server can not be reached`
  - **Why** Windows does not find the address of the server, or the server is off or behind a firewall.
  - **What to do** Run `ssh web` in a Windows terminal and correct what it says. Check the line `HostName`.

# Check and clean

## Check now and the timer

A full check measures everything about a machine one time and records it. You start it with **Check now**, or the timer starts it.

**Check now** only measures. It never cleans. A run of the timer measures and can then clean, when you allowed that. See [The timer only counts](#the-timer-only-counts).

### Why you need it

The panel reads memory and swap all the time. Other figures take longer, and only a full check measures them. Press **Check now** when you do not want to wait for the timer.

### Set it up

Nothing to set up. The timer runs every 4 hours by default, at 00:00, 04:00, 08:00 and so on. When WSL was off at that time, it runs one time after the next start. The check can begin later: the timer waits until WSL has run for 15 minutes, and up to 20 minutes more while the computer is busy.

To change the period, write this as root into `/etc/wsl-care/config.json`. The number must divide 24, for example 2, 6 or 12. Keep the other lines of the file.

```
{ "timer": { "periodHours": 6 } }
```

Then run the installer again in WSL, because it gives the new period to the system:

```
curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- --distro-name "$WSL_DISTRO_NAME"
```

On a server leave out `--distro-name "$WSL_DISTRO_NAME"`.

### How to use it

Press **Check now** in the side panel. For this WSL the same button is also on the page **Logs**, view **Now**, section Cleanup. There it has the name **Run full check now**. On a server you need an alias that logs in as root.

The panel shows `Checking… the full check`. You can go on with your work. At the end a notification comes, and **Last check** shows the new time.

A full check measures:

- memory, swap, and how much time the programs lose waiting for the processor or the disk,
- Docker: its disk use, the memory of each container, and what each cleanup would free,
- in WSL: the clock, the virtual disk files, the Windows drives and the memory of Windows,
- the health of the system: failed services, messages of the kernel and programs that were killed for memory,
- one time a day: the size of big folders, for example the caches and the build folders.

It can take several minutes.

### When something goes wrong

- **You see** **Check now** is grey, and the line below it says `Cleaning…` or `Checking…`.
  - **Why** Another run works now, perhaps a run of the timer. Only one run works at a time.
  - **What to do** Wait until it ends. If it does not end, see [A cleanup does not finish](#a-cleanup-does-not-finish).
- **You see** The result says `freed 0.0 GB, 0 objects removed`.
  - **Why** A check by hand only measures.
  - **What to do** This is right. To clean, use [Clean…](#clean).
- **You see** **Last check** says `none in the last 7 days`.
  - **Why** WSL was off, or the timer does not run.
  - **What to do** Press **Check now**. Then open the page Machines and read the column **Works?**.
- **You see** The period in the settings is new, but the timer keeps the old one.
  - **Why** The system still has the old period. The page Machines then reports a problem with the units.
  - **What to do** Run the installer again, as described above.
- **You see** `may not clean on that server.`
  - **Why** The name logs in as an ordinary user. A full check on a server needs root.
  - **What to do** Add a name to your SSH configuration that logs in as root. See [Servers](#servers).

## Clean…

**Clean…** removes leftovers of Docker and of package tools. It works now and does not wait for the timer. Before it removes something, it shows a list and asks you.

It takes only the cleanups that the timer is allowed to do too, and only when there is something to remove. It does not wait for the limits of the timer, and the [dry run](#the-timer-only-counts) does not hold it back. With the default settings these are volumes without a name, containers left by tests, image layers without a name, the build cache, and the leftovers of apt and snap.

### Why you need it

Use it when the disk is almost full, or when you do not want to wait for the timer. You see what goes away and how much space you get.

### Set it up

Nothing to set up. The switches on the page Settings, in the section **Cleaning**, decide which cleanups **Clean…** takes. On a server you need an alias that logs in as root, see [Servers](#servers).

### How to use it

- Press **Clean…** in the side panel.
- Read the question, for example `Clean the 3 selected rows in "Ubuntu"?`. It names each cleanup, the number of objects and the size.
- Press **Clean**. **Cancel** changes nothing.
- Some cleanups touch your own data or force new downloads. Then a second question comes: `This cleanup also touches your own data or forces downloads. Clean anyway?` Press **Clean anyway** only when you agree.
- The line below the buttons shows `Cleaning…`, the cleanup that works now, and when it started.
- At the end you see the result, for example `freed 4.2 GB, 12 objects removed`.

Containers, images and the build cache are checked again at the start, so the numbers can change a little.

**One cleanup only.** Press **Open in Logs** and go to the section Cleanup. Each line has its own button, for example **Clean A4**. Here you can also run a cleanup that the timer may not do, like unused images. **Select A4** ticks a line, and **Clean selected** runs all ticked lines together. These buttons exist only for this WSL. On a server use **Clean…**. It does not take `A4`, the volumes without a container. But a container that is removed takes its volumes without a name with it.

**Your button is stronger than the timer.** The timer makes the build cache smaller, down to 20 GB by default. Your button removes all of it that is not in use, so the next builds take longer. When the computer is busy or a build runs, the build cache is left out, and the result says `deferred`.

**Why some cleanups have no button here.** Some other cleanups, like the one of the page cache or of idle programs, need the right moment, and the timer waits for it. All of them are in [All cleanups](#all-cleanups-and-other-actions-a1-to-a27).

### When something goes wrong

- **You see** `Docker has nothing to clean now`
  - **Why** No cleanup that is switched on has something to remove now.
  - **What to do** Nothing to do. To see what uses the space, open [Disk](#disk-space) or [Containers](#docker-and-its-containers).
- **You see** `The preview was older than 5 minutes when it was confirmed, so it was taken again — check the new numbers.`
  - **Why** You waited long before you pressed **Clean**.
  - **What to do** Read the new question and confirm again.
- **You see** `What can be cleaned was not read:` and a reason
  - **Why** Docker or the daemon did not answer.
  - **What to do** Check that Docker runs, then press **Refresh**.
- **You see** `This installation is set to observe only; it runs no cleanup.`
  - **Why** A settings file has an error, so the daemon removes nothing.
  - **What to do** Open the page Settings and read the error. See [A setting has no effect](#a-setting-has-no-effect).
- **You see** Space was freed, but the Windows drive is not emptier.
  - **Why** The space is free inside WSL. The file of the virtual disk on Windows does not become smaller by itself.
  - **What to do** See [Disk](#disk-space).
- **You see** `The preview kept expiring before it was confirmed; nothing was started.`
  - **Why** Your answers took longer than 5 minutes, several times. When there are two questions, the time counts for both together.
  - **What to do** Press **Clean…** again and answer within 5 minutes.

## A cleanup does not finish

A cleanup or a check is a run. The daemon does it, not VS Code. So a run goes on when you close or reload the window, and the panel finds it again.

The panel always shows the state that the daemon reports. Each run has an id that looks like `20270102T080000Z-123`.

### Why you need it

Only one run works at a time. While one is not finished, **Check now** and **Clean…** are grey. This article says when to wait, when to stop, and what to look at before you try again.

### How to use it

What the state means:

- `Queued…`: the daemon took the run and it starts soon. Wait a minute.
- `Cleaning…`, `Checking…`: it works. Large images or a big build cache can take many minutes.
- `Waiting for the result of…`: the panel asks for the result. Wait.
- `Wedged:`: the run hangs. Its process is there, but it gives no sign of life, or it made no step for 20 minutes. The daemon never kills it by itself.
- `died; the next run records it interrupted.`: the process is gone, for example because WSL was shut down.

**Stop a run that hangs.** The button **Stop** takes the place of **Clean…**, only in the state `Wedged:`. A run that works normally has no Stop.

- Press **Stop**, then **Stop** again in the question.
- Wait up to two minutes. The run is then recorded as interrupted, at the latest by the next run.
- What it already removed stays removed.

**Before you try again.** First find out what the run did. Do not start the same cleanup only because you saw no result.

- Open the page [Logs: History](#logs-view-history), choose **Today** and find the run. **Show objects** lists what it removed.
- Or ask in a terminal of that machine, with the id of your run:

```
wsl-care runs show 20270102T080000Z-123
```

- `done`: the run ended. Look at the result of each cleanup: one can have failed or been left out.
- `interrupted`: a part may be done. Press **Check now** and then **Clean…**. Read the new list before you confirm.
- `refused`: the run did not start its work. The text says why.
- `queued` or `running`: wait.
- `unknown`: the daemon cannot find this run. The id is wrong, or the run is so old that it was deleted. The text gives the reason.

### When something goes wrong

- **You see** `Wedged: run <id>` and a button **Stop**
  - **Why** The run hangs. Often Docker does not answer.
  - **What to do** Check if `docker ps` answers in a terminal. Then press **Stop**. Restart Docker if it hangs too, and clean again.
- **You see** `the daemon cannot stop it from here`
  - **Why** The run was started in a terminal, or the daemon is too old for this. The message names the process number, the pid.
  - **What to do** Go to the terminal where it was started and press Ctrl+C. If it is gone, end the process with `sudo kill` and the pid.
- **You see** `state unknown — no answer that it ended within 30 minutes`
  - **Why** The daemon did not say that the run still works, so the panel stopped waiting.
  - **What to do** Look at it with `wsl-care runs show` and its id.
- **You see** `was interrupted:` and a reason
  - **Why** The run was stopped, or its process ended too early.
  - **What to do** Look at what it removed. Then press **Check now** and clean again.
- **You see** `never ran: the daemon recorded no run of it.`
  - **Why** The panel found no such run in the history of the daemon. Mostly this means that it did not start.
  - **What to do** Look at the page **Logs**, view **History**. If no run stands there at that time, press **Clean…** again.
- **You see** `died; the next run records it interrupted.` stays in the panel.
  - **Why** No run came after it, so nobody recorded the end.
  - **What to do** Press **Check now**. The check records it, and the line goes away.
- **You see** `the record could not be read`, or `cannot be told apart`
  - **Why** The panel cannot say how the run ended.
  - **What to do** Look for the run on the page **Logs**, view **History**, before you clean again.

## All cleanups and other actions, A1 to A27

The daemon is the small program `wsl-care` that works inside WSL or on a server. Everything it can do to your machine is an action with an id, such as `A4`. This article lists every action. The number 22 is not used yet.

A timer starts the daemon by itself, every 4 hours by default (`timer.periodHours`). It runs an action only when the switch `auto.<id>` is on and the limit of the action is reached. In the first 7 days, and as long as `dryRun` is on, the timer only counts and removes nothing. That is the [dry run](#the-timer-only-counts). A button cleans for real, after a question. The dry run and the limits of the timer do not count for it. The checks for safety do.

### Why you need it

You meet these ids on buttons, in the history and in the settings. Read here what an id does before you press its button or turn on its switch.

### How to use it

The buttons are on the page **Logs**, view **Now**, section Cleanup. There is one per row, for example **Clean A4**. The button **Clean…** in the side panel takes only the rows that the timer may clean too. An action without a button runs by the timer, or in a terminal inside WSL:

```
sudo wsl-care act A10 --preview
sudo wsl-care act A10 --confirm
```

"On" and "off" below say whether the timer does it by default.

Docker:

- `A4`: removes volumes without a name that no container uses. The daemon must have seen them without a container for 1 day (`volumes.anonymousOlderThanDays`). The timer starts above 100 volumes (`volumes.anonymousMaxCount`) or 20 GB (`volumes.anonymousMaxGb`). On. Button. On a server neither the timer nor a button does it.
- `A5`: removes containers that stopped 7 days ago or earlier (`containers.stoppedOlderThanDays`), with their volumes without a name. Containers of a compose project are kept. Off. Button.
- `A5Testcontainers`: removes stopped containers of Testcontainers after 2 hours (`containers.testcontainersOlderThanHours`), with their volumes without a name. On. Button.
- `A6`: removes images without a name that no container uses. No age limit. On. Button.
- `A6Unused`: removes all images that no container uses and that were made 7 days ago or earlier (`images.unusedOlderThanDays`), also images with a name. The timer starts above 10 GB together (`images.unusedMaxGb`). Off. Button.
- `A7`: removes build cache that is not in use. The timer starts above 20 GB (`buildCache.maxGb`) and cleans down to that size. The button has no such limit. When the computer is busy or a build runs, both leave it out, and the result says `deferred`. On. Button.

Downloads and caches of tools:

- `A8`: empties the npm cache. The timer starts above 5 GB (`npm.maxCacheGb`). Off. Button.
- `A9`: removes all downloaded apt packages and the snap versions that are switched off. The timer starts when the packages take more than 200 MB (`aptCache.triggerMb`) or when there is such a snap version. On. Button.
- `A12`: removes Playwright browsers that no project uses, and the download cache of NuGet. Terminal only: the timer does not start it, even with `auto.A12` on. No button.
- `A14`: removes old server versions of VS Code, Cursor and Windsurf, and their outdated extensions. It keeps the newest 2 (`editorServers.keepNewest`) and every version in use. On. No button.
- `A17`: lets pnpm, uv and pip trim their own caches. The timer starts when one cache is above 5 GB (`toolCaches.triggerGb`). Off. No button.
- `A24`: removes the `bin` and `obj` folders of a .NET project in `~/git` when nothing in them changed for 30 days (`buildOutput.olderThanDays`), no program uses them, and a build writes every file again. Folders with a database, a key, a `publish` folder or an unknown file stay. The timer starts when they take more than 10 GB together (`buildOutput.minGb`). Looking can take a few minutes, and the next build of these projects takes longer. Off. Button **Look and clean now…** on the page Settings, see [Old build folders](#old-build-folders-of-net).

WSL containers of Windows (`wslc`, containers without Docker). See [WSL containers](#wsl-containers-clean-what-is-not-used):

- `A25`: removes stopped containers that were not used for 30 days (`wslContainers.unusedDays`). Off. Button on the page Settings.
- `A26`: removes images that no container has and that were not used for the same time. Off. Button on the page Settings.
- `A27`: removes large files with an old read date, only in the volumes that you name (`wslContainers.volumes`). Off. Button on the page Settings.

System, disk and Windows:

- `A10`: removes closed files of the system journal older than 30 days (`journal.keepDays`). The timer starts when the journal is above 1 GB (`journal.maxGb`). On. No button.
- `A15`: tells the virtual disk which blocks are free (a trim), every 7 days (`trim.periodDays`) and only when nothing else does it. It deletes no file. On. No button.
- `A23`: removes old files of known tools from the temporary folder of Windows, after 7 days (`temp.olderThanDays`). Its switch is on, but it runs only when you start it in a terminal of Windows. The extension has no button for it. See [Windows temporary files](#cleanup-of-the-windows-temp-folder).

Memory and clock. These free no disk space:

- `A1`: drops the page cache when available memory is below 15 % (`thresholds.memAvailableActPercent`), or when the cache is above 12 GiB (`thresholds.pageCacheActGib`) and available memory below 30 % (`thresholds.pageCacheActAvailablePercent`). On. No button.
- `A2`: joins free memory into large blocks, after `A1`, when almost no large block is left (fewer than 4, `thresholds.order7ActBlocks`), or when the kernel did not get the memory that it asked for. Between two full checks, a small check looks for that last one every 5 minutes. It runs `A2` at most once in 30 minutes (`memory.allocationFailureCooldownMinutes`). On. No button.
- `A16`: corrects the clock of WSL when it is more than 5 seconds wrong (`clock.maxDriftSeconds`) in two readings with at least 5 minutes between them, and a second clock agrees. Not on a server. On. No button.

Actions that stop programs. See [Programs](#top-holders-programs-that-hold-memory):

- `A3`: stops all your .NET build servers together, when one of them started 4 hours ago or earlier (`buildServers.idleHours`) and none did anything for 60 minutes (`buildServers.idleMinutes`). Never while a `dotnet` build or test runs. On. No button.
- `A11`: ends forgotten development programs older than 8 hours (`processes.idleOlderThanHours`) that do nothing. On. No button.
- `A18`: ends forgotten AI agent programs that did nothing for 4 hours (`processes.aiAgentsIdleHours`). The timer never does it. Terminal only.
- `A19`: ends MCP servers that are idle for 60 minutes (`mcpWatchdog.idleMinutes`), or 10 minutes when their agent is gone (`mcpWatchdog.orphanIdleMinutes`), or busy for 30 minutes without a log line (`mcpWatchdog.busyMinutes`). For programs that you added yourself only the 60 minutes count, and only while an agent uses them. On. No button.
- `A21`: ends relays to Windows MCP servers whose client is gone, after 10 idle minutes (`mcpWatchdog.orphanIdleMinutes`). On. Button **Stop client-gone relays…** in the section AI agents.

Actions that move your AI sessions. They are not cleanups:

- `A13`: moves sessions older than 14 days (`archive.olderThanDays`) to your [archive](#archive-of-ai-sessions). On, but nothing happens before you choose a folder. Button **Archive now…**.
- `A20`: puts archived sessions back. Only you start it, with the button on the page [Archive](#page-archive-look-and-restore).

To switch one off for the timer, open **Settings**, go to **Cleaning** and press its switch. `A12`, `A18` and `A20` have none, because the timer never does them. `A23` follows the settings of the Windows program. Or type in a terminal inside WSL:

```
wsl-care config set auto.A9 false
```

To protect a container, a volume or an image, give it the label `wsl-care.keep=true` when you make it. The label does not protect the build cache.

```
docker volume create --label wsl-care.keep=true my-data
docker run --label wsl-care.keep=true my-image
```

### When something goes wrong

- **You see** `nothing to clean` beside a row, and its button is grey
  - **Why** Nothing fits this cleanup now. There can be younger objects.
  - **What to do** Nothing to do. Lower the age in **Settings**, part **When to clean**, when you want them removed earlier.
- **You see** `This cleanup also touches your own data or forces downloads. Clean anyway?`
  - **Why** You chose `A5`, `A6Unused` or `A8`. They remove your own stopped containers, images with a name, or downloads that you may need again.
  - **What to do** Read the list. Press **Clean anyway** only when you can make or download these things again.
- **You see** `unavailable — ` and a reason, beside a row
  - **Why** The daemon could not read the figures. Mostly Docker does not run.
  - **What to do** Start Docker and press **Refresh**.
- **You see** `Docker has nothing to clean now. The other cleanups run by the timer.`
  - **Why** **Clean…** in the side panel takes only Docker and cache rows whose switch is on.
  - **What to do** For a row that is switched off, such as `A5`, press its own button on the page **Logs**.
- **You see** The build cache is above its limit, but `A7` did not run
  - **Why** It waits for a calm computer: a load below 20 % of the processors for 5 minutes (`idle.cpuPercent`, `idle.minutes`) and no build. `A1` and `A15` wait in the same way.
  - **What to do** Let the computer rest. The next run of the timer tries again.

## Old build folders of .NET

A build of a .NET project writes its files into the folders `bin` and `obj`. They stay there when you no longer work on the project. The button **Look and clean now…** on the page **Settings** finds the old ones in `~/git` and removes them. This is the cleanup `A24`.

Old means that nothing in them changed for 30 days. You choose the number of days.

### Why you need it

Many projects can hold many gigabytes here. A build writes the files again, so you lose only time. The next build of these projects takes longer.

### How to use it

Press the gear in the title of the side panel. In the part **Cleaning** find **Old build folders**. The button stands below the age and the size.

- Look at **Old build folders: older than**. The button uses this age. If you type another one, press **Apply** first.
- Press **Look and clean now…**. Nothing is removed yet. Looking can take several minutes, and you may close the page: a notification tells you when there is nothing to clean or looking did not work.
- Read the question. It names the machine, the number of projects, their size, the largest ones and why others stay.
- Press **Clean**. It can take half an hour or longer. VS Code may be closed.

Good to know:

- Cleaning looks again. It may remove old folders that were not in the list, and it skips folders that changed.
- It removes files also while the timer only counts. The [dry run](#the-timer-only-counts) is a setting of the timer.
- The size (`buildOutput.minGb`) is only for the timer.
- On a server choose it in the side panel first. Your login there must be root.
- A folder stays when a program uses it, git tracks a file in it, or it holds a database, a key, a folder `publish` or a file that a build may not write again.

The timer can do it too: switch **Old build folders** on. It is off at the start.

### When something goes wrong

- **You see** There is no button below **Old build folders**
  - **Why** The daemon is older than 0.12.0, or it did not answer yet.
  - **What to do** Update the daemon, see [Updates](#updates). Then press **Read again**.
- **You see** `Not everything was looked at: the time limit was reached.`
  - **Why** There are many files. Looking stops after 300 seconds (`buildOutput.scanMaxSeconds`). A list of a part is never cleaned.
  - **What to do** Press **Look again**: the second look is often faster. If it happens again, raise `buildOutput.scanMaxSeconds` in **All other settings**, or for a server in `/etc/wsl-care/config.json` there.
- **You see** `Nothing to clean.` but the folders are large
  - **Why** They are younger than the age, or something in them may not come back with a build. The line below it counts the reasons.
  - **What to do** Lower the age, press **Apply** and look again. Folders that still stay may hold files that no build makes again, so delete one yourself only when you know what is inside.
- **You see** `Not possible with this login: cleaning needs root`
  - **Why** A server is chosen, and you log in there as another account.
  - **What to do** Use a login of root for this server in your SSH configuration, see [Servers](#servers). Then press **Read again**.
- **You see** `The age is 7 days now, and the page showed 30.`
  - **Why** The setting was changed in another window or in a terminal. Nothing was removed.
  - **What to do** Press **Read again**, look at the age and press the button again.
- **You see** `there is no single target user`
  - **Why** The daemon does not know whose `~/git` it may clean.
  - **What to do** Name the user in `/etc/wsl.conf` of that machine: the line `[user]` and below it `default=` with the name.

## WSL containers: clean what is not used

Windows can run containers without Docker, with the program `wslc`. Their images, stopped containers and volumes are on a disk of their own, and Windows never removes old ones. These three cleanups can do it. All three are off at the start.

- `A25` removes stopped containers that were not used for 30 days (`wslContainers.unusedDays`). Volumes stay.
- `A26` removes images that no container has and that were not used for the same time.
- `A27` removes large files with an old read date, only in the volumes that you name (`wslContainers.volumes`).

### Why you need it

Images and AI models can take hundreds of gigabytes. When this disk is full, the next download or the next write of a container fails, even when Windows has much free space.

### How to use it

Press the gear in the title of the side panel. In the part **Cleaning** find the rows that begin with **WSL containers**. Each cleanup has its switch, its settings, and its button below them.

- Press **Look and clean now…** below one of them. Nothing is removed yet.
- For images and for files a list opens, and nothing is ticked in it. Tick what may go: single lines, or a line **All …**. Read the warning below that line. Containers have no list, because the daemon judges them again at the end.
- Read the question and press **Remove**.

Or press **Look and clean all three…**. One list shows containers, images and files. What is known to be unused is ticked already, what has a warning is not. After one question the three cleanups run one after the other. With **Stop after this part** the next one does not start.

What the dates can not tell:

- The daemon sees the containers that exist when it looks. It can miss one that lived only between two looks. Such an image has the words `a later one is possible`.
- Linux writes down when a file was read, but not when a container opened the volume read-only (`:ro`). Then the date is too old. The list warns when this happened or can have happened. So remove only files that you can get again.

The timer is more careful:

- It starts these cleanups at most every 7 days (`wslContainers.everyDays`). For that it may start the virtual machine of the containers (`wslContainers.startMachine`).
- It removes an image or a file only after it watched for as many days as you set. So it removes none of them in the first weeks.
- On a computer where new containers are made it cleans only the volumes that you name in `wslContainers.writableVolumes`. Name a volume there only when no container opens it read-only.
- It leaves a volume whole when a file in it can be a database that points to the other files.

What always stays:

- A volume itself, and every file in a volume that you did not name.
- A file that matches `wslContainers.keepFiles`. Put the names of your own models there, because they may exist nowhere else. Programs like Ollama keep the names of models in a list file, and a pattern does not find them there.
- A file below 100 MB (`wslContainers.minFileMb`).
- An image that was built on this computer, until you switch on `wslContainers.removeLocalImages`.

The space becomes free inside the disk of the containers. The file of this disk in Windows stays as large as before until you compact it, see [Disk](#disk-space).

### When something goes wrong

- **You see** There are no rows **WSL containers**, or no buttons below them
  - **Why** A server is chosen, the daemon is too old for these cleanups, or it did not answer yet.
  - **What to do** Choose this WSL in the side panel, and update the daemon, see [Updates](#updates). Then press **Read again**.
- **You see** `Name a volume above first.`
  - **Why** No volume is named, so no file may be removed.
  - **What to do** Type the names into **Volumes to clean** and press **Apply**. `wslc volume list` in Windows shows them.
- **You see** `1 stays: ` and a name, after the cleaning
  - **Why** The daemon looks again just before it removes something. A container uses it now, or it changed after the list was made.
  - **What to do** Read the reason behind the name. Stop the container if you do not need it, and look again.
- **You see** `not started, because it is not known how the part before ended`
  - **Why** The daemon gave no answer about the last cleaning. It may still go on, so no other one starts beside it.
  - **What to do** Look for the run on the page **Logs**, see [History](#logs-view-history). When it has ended, press the button again.

## Top holders: programs that hold memory

The section Top holders is on the page **Logs**, view **Now**. It shows which programs hold memory now, and how much each container held at the last full check.

It has four tables (three for a server, without the last one): the largest programs, the programs added up by family (such as `dotnet-build-servers`, `ai-agents` or `vscode-server`), the containers by memory, and the programs that work in folders of the Windows drives.

### Why you need it

When WSL is slow or full, you want to know who is responsible. Development tools often leave programs behind: build servers, test programs, servers of AI agents. Nobody uses them, but they keep their memory.

### How to use it

- Open **Logs**, press **Now** and go to Top holders. The first table lists up to 30 programs (`processes.topCount`).
- To stop a program, close its window or its terminal. The extension has no button for a single program.
- Or use the number from the column `PID` in a terminal inside WSL:

```
kill 12345
```

The daemon stops some forgotten programs by itself: .NET build servers that do nothing (`A3`), test programs and language servers that nobody uses any more (`A11`), and idle MCP servers (`A19`). An MCP server is a helper program that an AI agent starts. [All cleanups](#all-cleanups-and-other-actions-a1-to-a27) has the limits.

The timer never ends an AI agent. You can end forgotten agent programs in a terminal. Look at the list first:

```
sudo wsl-care act A18 --preview
sudo wsl-care act A18 --confirm
```

A second timer, the watch, looks at the MCP servers every 5 minutes (`mcpWatchdog.periodMinutes`). It ends one that is idle for 60 minutes, or for 10 minutes when its agent is gone. It also ends one that uses the processor for 30 minutes and writes nothing to its log. In the [dry run](#the-timer-only-counts) it ends nothing.

The watch knows `coai-mcp` and `playwright-mcp`. Add other programs by file name, without a path and without `.exe`, separated by commas:

```
wsl-care config set mcpServers.programs my-mcp,other-mcp
```

Names such as `node`, `python3` or `npx` are refused, because many programs run under them.

**Stop relays**: an agent inside WSL can use an MCP server that is a Windows program. A small relay inside WSL connects the two. When the agent is gone, the relay and the Windows program can stay. Go to the section AI agents and press **Stop client-gone relays…**. Read the list, then press **Stop relays**. When the relay ends, its Windows program ends too. A relay can ignore the polite signal; the result says so. The watch does the same while `auto.A21` is on.

### When something goes wrong

- **You see** An AI agent says that an MCP server is disconnected
  - **Why** The watch ended the server because it was idle.
  - **What to do** Type `/mcp` in the agent's session to connect again. To wait longer, raise `mcpWatchdog.idleMinutes`. To stop this, switch off **Idle MCP servers** in **Settings**.
- **You see** **Stop client-gone relays…** is grey
  - **Why** Another cleanup runs, or the daemon is too old for it.
  - **What to do** Wait for the cleanup to end. If it stays grey, [update the daemon](#updates).
- **You see** `mcp.cpu` has the level `warn` in the section Health
  - **Why** The MCP servers together use more than one full processor core (`mcpServers.warnCpuPercent`).
  - **What to do** Find them in Top holders. Close the agent session that started them, or wait for the watch.
- **You see** A program stays in the list after `kill`
  - **Why** It ignores the polite signal, or it belongs to another user.
  - **What to do** Look at the PID, the user and the command again with `ps -fp` and the PID. Only when you are sure that it is the right program, use `kill -9`. Work that is not saved is lost. Leave programs of `root` alone unless you know them.
- **You see** `No relay's client is shown gone, so nothing was stopped.`
  - **Why** No relay was found whose agent is clearly gone and that did nothing for 10 minutes.
  - **What to do** Nothing to do. When you closed an agent just now, wait 10 minutes and try again.

# See what happens

## Logs, view Now

The page **Logs** has two views. **Now** shows the state of one machine in detail. [History](#logs-view-history) shows what earlier runs did.

The side panel shows at most ten figures. **Now** shows everything behind them.

### Why you need it

Use it when the side panel or the status bar shows a warning and you want to know the reason. It is also the page with one button per cleanup.

### How to use it

- Press **Logs** in the title of the side panel, or **Open in Logs** in the panel.
- Choose the machine in the list **Machines**: this WSL or one of your [servers](#servers). **Windows** is in the list too, but it has the view [History](#logs-view-history) alone. Each line has the state of the machine, for example `critical`.
- Press **Now** and go down to the section you need.

The sections from top to bottom:

- Memory: see [Memory](#memory-and-swap).
- Top holders: the programs that hold memory. See [Programs](#top-holders-programs-that-hold-memory).
- Swap: see [Memory](#memory-and-swap).
- Disk and Folders: see [Disk](#disk-space).
- Containers and Container starts: see [Containers](#docker-and-its-containers).
- Cleanup: the rows with their buttons, and **Run full check now**. See [All cleanups](#all-cleanups-and-other-actions-a1-to-a27).
- Health: the checks with their limits. See [Health](#health-all-checks-and-their-limits).
- AI agents: the [archive](#archive-of-ai-sessions) of sessions and the relays to Windows.
- Last cleanup: what the newest cleanup did. **Logs** there opens this run in the history.

Figures have two ages. `this sample` means live: the daemon measured it for this view. The extension asks again every 120 seconds (`wslCare.refreshSeconds`), and only in the window you work in. `the full run, 2.0 h ago` means that the figure comes from the last full check, because it takes too long to measure every time. The timer makes a full check every 4 hours by default.

The cleanup rows and the checks of the daemon are asked again only when you open the page or press **Refresh**. **Refresh** does not make a full check. For that press **Run full check now**.

A server is asked every 5 minutes (`wslCare.servers.refreshMinutes`). Its page starts with the section Findings and has no cleanup buttons. Use **Clean…** in the side panel for a server. It works when the server is in your list under an alias that logs in as root.

### When something goes wrong

- **You see** `unavailable — ` and a reason
  - **Why** The daemon could not measure this figure. It is not zero. Zero is shown as a number, such as `0.0 GiB`.
  - **What to do** Read the reason. Often Docker does not run, or the first full check is not done yet.
- **You see** `update the daemon to see this`
  - **Why** The daemon on this machine is older than the extension and does not send this figure.
  - **What to do** [Update the daemon](#machines-install-and-update-the-daemon).
- **You see** `Not read now:` and a reason, on the page of a server
  - **Why** The server did not answer. The figures below are from the last time it did.
  - **What to do** Check the connection with `ssh` and the name of the server in a terminal. Then press **Refresh**.
- **You see** You changed a limit and the level stays the same
  - **Why** This limit is for a figure that only a full check measures.
  - **What to do** Press **Run full check now**.

## Logs, view History

The view **History** shows what the daemon did: every run, what it freed, and every object it removed.

A run is a check or a cleanup that the daemon recorded.

### Why you need it

Use it to see whether the cleanups help, or to find out where a container, a volume or an image went.

### How to use it

Open **Logs**, choose a machine and press **History**. Then choose a period:

- **Today** or **Yesterday**.
- One day: choose the date and press **Show day**.
- Several days: choose two dates and press **Show range**.
- **This run**: the last cleanup.

Days are days of your own time zone. The page remembers the period.

The blocks from top to bottom:

- Totals: what was freed, per action.
- Runs: how many there were, and who started them.
- Max / min: the best run, and the highest and lowest figures.
- Trend: memory and swap from run to run.
- Run list: one line per run.

Press **Show objects** in a line of the run list. You see the removed objects with their size when it is known, the objects that were not removed with the reason, and the commands with their results. For images and build cache Docker tells only the sum. **Hide objects** closes it.

The daemon keeps its runs for 90 days (`runs.historyRetentionDays`, from 7 to 366). The [log database](#log-database) on your PC collects them every 30 minutes while VS Code is open (`wslCare.logs.collectMinutes`), and keeps them longer. So you can also open the history of a server that is off and of a machine that you removed from the list. A line under the period says where the figures come from, for example `From the machine itself.`

If you chose a [shared folder](#shared-folder-nas), machines that only another PC collects are in the list too, for example `web (office-pc)`. Such a machine has a history and no view **Now**.

**Windows.** Choose **Windows** in the list to see what was deleted on Windows itself. It works while WSL is stopped too, and it starts nothing. Only a cleanup is recorded there, for example the one of [the TEMP folder](#cleanup-of-the-windows-temp-folder). So the list is often empty, and that is normal. The [watch task](#windows-tasks-watch-and-archive) only measures. What the archive task moved is on the page [Archive](#page-archive-look-and-restore). Windows has no view **Now**, and its runs have no figures of memory and swap.

In a terminal inside WSL, `wsl-care runs` shows the list, `wsl-care logs` the totals, and `wsl-care runs show` with the number of a run its details. They use UTC days, so a run near midnight can be on another day.

### When something goes wrong

- **You see** Runs are there, but `Freed in total` is zero
  - **Why** Nothing reached its limit, or the runs were [dry runs](#the-timer-only-counts). Actions on memory and programs free no disk space.
  - **What to do** Look at the column `Dry run` in the run list, and at `The dry runs would have freed` in the block Runs.
- **You see** `(clamped to the 90 days that are kept)`
  - **Why** Some of the days you chose are outside the time that is kept.
  - **What to do** Choose other days. To keep more on the machine, raise `runs.historyRetentionDays`.
- **You see** `From the log database, collected 12 min ago. Later runs are not in it.`
  - **Why** The machine did not answer, or it can only be read from the log database: a server that you removed, or a machine of another PC.
  - **What to do** Press **Refresh** when the machine is on again. Newer runs are collected then, if the machine still keeps them.
- **You see** The list of Windows is empty: `That is normal for Windows: only a cleanup is recorded here.`
  - **Why** On Windows the daemon records a run only when it cleans. The watch task measures and records no run, and the archive task has a record of its own.
  - **What to do** There is nothing to repair. See the archived sessions on the page [Archive](#page-archive-look-and-restore). If you did start [the cleanup of TEMP](#cleanup-of-the-windows-temp-folder), choose a period with that day.
- **You see** `(its details are lost)`
  - **Why** The line of the run exists, but its file with the objects does not.
  - **What to do** The totals are still right. Press **Show objects** anyway: when the [log database](#log-database) collected the run before its details were lost, it shows them.
- **You see** **This run** is grey
  - **Why** No cleanup is recorded yet, the machine did not answer, or the history comes only from the log database.
  - **What to do** Hold the mouse over the button to read the reason. Choose a day instead.
- **You see** `the run history could not be read:` and a reason
  - **Why** The file with the history on this machine is damaged or cannot be opened.
  - **What to do** Look with `wsl-care doctor` in a terminal. The [log database](#log-database) still has what was collected before.

## Memory and swap

WSL is a virtual machine, and it gets a part of the memory of your PC. The sections Memory and Swap show how this part is used. They are on the page **Logs**, view **Now**.

Linux fills unused memory with copies of files it has read. This is the page cache. So `Free` is often small, and that is fine. The important figure is `Available (MemAvailable)`: what programs can still get.

### Why you need it

When available memory runs out, everything becomes slow, and Linux can kill programs. With these figures you see early whether programs or only the cache fill the memory.

### How to use it

Read the rows in this order:

- `VM ceiling (MemTotal)`: all the memory WSL may use.
- `Available (MemAvailable)` and its share. A warning below 25 % (`thresholds.memAvailableWarnPercent`), critical below 15 % (`thresholds.memAvailableActPercent`).
- `Page cache`: a warning above 15 GiB (`thresholds.pageCacheWarnGib`). Linux gives it back to programs, but Windows does not get it back quickly.
- `Anonymous`: memory that programs hold for their own data.
- `Fragmentation`: free memory can be split into small pieces, and WSL sometimes needs large ones. A warning below 32 large blocks, critical below 4 (`thresholds.order7ActBlocks`).
- `Unattributed`: memory that no program, container or cache explains. Linux itself, Docker Desktop or another distribution may hold it.
- `Windows: commit charge`: memory that Windows has promised to all programs, as a share of its limit. At the limit, programs get no more memory. A warning above 80 % (`thresholds.hostCommitWarnPercent`), critical above 90 % (`thresholds.hostCommitCriticalPercent`). The full check in WSL and the Windows program both read it, and the newer reading counts. The Windows program is asked about every 2 minutes while you use VS Code, also when WSL is stopped. It has its own settings, so change a limit there too, as in [Disk space](#disk-space).
- `Swap used`: memory moved to the disk, which is much slower. A warning above 4 GiB (`thresholds.swapWarnGb`), or with less than 4 GiB of swap left (`thresholds.swapFreeWarnGb`) when you have more than 4 GiB of swap.

More checks are in the section [Health](#health-all-checks-and-their-limits). `memory.pressure` warns when programs wait for memory. `memory.inactiveAnon` warns when programs hold more than 15 GiB that they do not use. `memory.committed` warns when Linux has promised programs more than 80 % of all memory. A promise is not use yet. `wslconfig.memory` is critical when WSL uses more than 90 % of its ceiling.

What the daemon does by itself: it drops the page cache (`A1`), joins free blocks (`A2`) and stops [forgotten programs](#top-holders-programs-that-hold-memory). It cannot make a program in use smaller, and it never changes the limit of WSL.

You set that limit in the file `.wslconfig` in your Windows user folder. The daemon only advises and never writes this file. This is its advice. Choose sizes that fit your PC:

```
[wsl2]
memory=36GB
swap=16GB
[experimental]
autoMemoryReclaim=dropcache
```

`autoMemoryReclaim=dropcache` gives unused cache back to Windows. The file works after `wsl --shutdown`. This command ends everything that runs in WSL, so save your work first.

Programs in WSL that work in folders of the Windows drives are slow and fill memory with file data. Top holders lists them in the row `Processes working under /mnt`. Keep your projects in your Linux home folder `~`.

### When something goes wrong

- **You see** `Free` is almost zero, and `Available` is high
  - **Why** The page cache uses the rest. Programs get it back when they need it.
  - **What to do** Nothing to do.
- **You see** Available memory is low and `Page cache` is small
  - **Why** Programs or containers hold the memory.
  - **What to do** Open Top holders. Close what you do not need, or stop a container.
- **You see** `kernel.oomKills` is above 0
  - **Why** Linux had no memory left and killed a program. `warn` means that only a group with its own limit, such as a container, was full.
  - **What to do** For `critical`, find the large programs in Top holders, and give WSL more memory or swap in `.wslconfig`. For `warn`, raise the limit of this container or service. `wsl-care status --json` names it.
- **You see** `inconsistentSample` in the row `Unattributed`
  - **Why** The figures were read one after another, and the memory changed in between.
  - **What to do** Press **Refresh**.
- **You see** Windows is short of memory, but WSL has much available
  - **Why** WSL keeps memory that it once took.
  - **What to do** Set `autoMemoryReclaim=dropcache`. To get all of it back at once, close your work and run `wsl --shutdown`.

## Disk space

The sections Disk and Folders are on the page **Logs**, view **Now**. They show the disk inside WSL, the drives of Windows, and the folders that usually grow.

WSL keeps its whole disk in one file on a Windows drive, a virtual disk (`.vhdx`). The file grows when you write. It does not shrink when you delete.

### Why you need it

Your Windows drive can be full although you deleted much inside WSL. Here you see where the space is: in WSL, in a folder, or as empty space in the file.

### How to use it

Look at the row `The distribution's / file system`. It is the disk inside WSL. A warning comes above 80 % (`thresholds.rootUsedWarnPercent`).

Look at `Windows volumes: worst free`. It names each Windows drive with its free space. A warning comes below 30 GiB or 10 %, critical is below 10 GiB or 3 %. For drives below 100 GiB only the percentage counts, and drives below 8 GiB are not checked. To ignore a drive, put its letter into `disk.volumeFreeIgnoreLetters`.

Two programs read the drives: the full check in WSL, and the Windows program. The panel shows the newer reading. The Windows program is asked about every 2 minutes while you use VS Code, also when WSL is stopped. With the [Windows tasks](#windows-tasks-watch-and-archive) it uses the figures that the watch wrote in the last 15 minutes (`disk.volumeSampleMaxAgePeriods`), so a full drive shows after about 7 minutes, or up to 17 if the watch has just stopped working. Without such figures it reads the drives itself and waits at most 5 seconds for them (`disk.volumeReadTimeoutSeconds`). The Windows program has its own settings. If you changed a limit or ignored a drive, do the same there, in PowerShell: `& $care config set disk.volumeFreeIgnoreLetters E`. The page about the Windows tasks shows how to set `$care`.

Look at the disks themselves in `Verdicts`. `disk.physical` is what Windows says about the health of each disk: `Warning` is a warning, `Unhealthy` is critical. `disk.events` counts the disk errors that Windows wrote into its log in the last 7 days (`disk.eventsWarnDays`). One bad block, one hardware error or one predicted failure is enough for a warning. Of the smaller errors it takes 3 on one disk (`disk.eventsWarnCount`). The errors of a small USB stick do not count.

Look at `Virtual disks: file − guest = gap`. The gap is empty space inside the file. A warning comes above 20 GiB (`disk.vhdxGapWarnGib`). The section Health also warns when a disk file grows more than 10 GiB a day (`disk.vhdxGrowth`), and when its Windows drive has less than 100 GiB free or less than the file can still grow (`disk.hostFree`).

Look at Folders. The table shows `Size` and `Growth since the previous walk`: the caches of npm, apt and NuGet, your `~/.cache`, the VS Code server, the git worktrees in `~/git/_wt`, and the build output. The folders are measured about once a day.

Build output is every folder in `~/git` with the name `bin` or `obj`. Folders inside `.git` and `node_modules` do not count. Above 100 GB (`thresholds.buildOutputWarnGb`) the check `disk.buildOutput` warns. The daemon removes old build output only when you switch `A24` on, press **Look and clean now…**, or when you start it in a terminal, see [Old build folders](#old-build-folders-of-net). Or clean it with your build tool, for example `dotnet clean`. Before you delete a `bin` folder yourself, look inside: in some projects it holds scripts of the project, and no build makes them again.

Your repositories are not in `~/git`, or not all of them? Name their folders in `walk.repositoryFolders`, for example `/srv/repos`. The daily measurement then includes them, and Folders shows a row for each. On the page **Settings** the setting is in the part **All other settings**. On a server root writes it into `/etc/wsl-care/config.json`:

```
{ "walk": { "repositoryFolders": ["/srv/repos"] } }
```

You see the new figure after the next daily measurement. When a folder does not exist or can not be read, the check `disk.buildOutput` is `unknown` and its reason names the folder. Only when the other folders are above the limit already, it warns, with `at least` before the size. The setting is for the measurement only. It gives no cleanup a new folder.

To make the virtual disk file smaller, first [clean](#clean). Then close your work, because the next command ends everything in WSL:

```
wsl --shutdown
```

After that, compact the file as an administrator of Windows. When the gap is above its limit, its row shows the exact commands for your file, with `Optimize-VHD` or with `diskpart`. The product never does this for you. Do not switch on the sparse mode of WSL to save space: there were reports of damaged data. The gap of Docker Desktop's own disk is an estimate.

WSL containers of Windows (`wslc`) have a disk file of their own. The section Health shows its size as `disk.wslc`, with a warning from 200 GiB (`disk.wslcWarnGib`). The row `WSL containers: free space inside their disk` shows how much is free inside it, and the reason names the largest volumes: a warning below 10 % (`disk.wslcFreeWarnPercent`), critical below 3 % (`disk.wslcFreeCriticalPercent`). The daemon asks only while the machine of the containers runs, otherwise you see the last figure with its date. Nothing there is removed before you switch a cleanup on or press its button, see [WSL containers](#wsl-containers-clean-what-is-not-used). Look with these commands in Windows before you delete anything, because it can be the only copy:

```
wslc volume list
wslc images
```

### When something goes wrong

- **You see** The status bar shows the letter of a drive and `: low space`
  - **Why** This Windows drive is below the critical limit. Point at the status bar to see how old the reading is.
  - **What to do** Free space on the drive, then press **Check now** in the side panel. While WSL is stopped, press **Run the Windows watch now** instead (see [Windows tasks](#windows-tasks-watch-and-archive)), or wait some minutes.
- **You see** `disk.physical` or `disk.events` has the level `warn` or `critical`
  - **Why** Windows reports that a disk fails, or it wrote errors of this disk into its log. Windows can give a disk another number after a restart, so compare the model in the column `Value`.
  - **What to do** Copy the data of this disk to another disk first. Then check the cable and the health of the disk with the tool of its maker. Replace a disk that is `Unhealthy`. When the text says `a controller`, Windows named no disk: then copy the data of every internal disk.
- **You see** You cleaned many GB, and the Windows drive is as full as before
  - **Why** The space is free inside the virtual disk, but the file keeps its size.
  - **What to do** Compact the file as described above.
- **You see** `this distro's name is not known yet`
  - **Why** The daemon does not know which disk file belongs to this distribution.
  - **What to do** Press **Run full check now** one time. It records the name.
- **You see** `at least ` before the size of a folder
  - **Why** The folder has so many files that the measurement stopped at its limit. The real size can be larger.
  - **What to do** Nothing is wrong. Look inside the folder in a terminal with `du -sh`.
- **You see** No growth is shown for a folder or a disk file
  - **Why** Growth needs two complete measurements, for a disk file at least one hour apart. A folder whose size starts with `at least ` has no growth figure.
  - **What to do** Wait for the next one. Folders are measured about once a day.

## Docker and its containers

The page **Logs**, view **Now**, shows Docker in three sections. Containers shows what runs and how much space Docker uses. Container starts shows what started in the last 24 hours. Cleanup shows what can be removed, and some settings of Docker that let it grow.

### Why you need it

Docker keeps almost everything: stopped containers, old images, volumes, build cache and logs. Each test run adds more. Here you see what grows, before the disk is full.

### How to use it

In Containers, look at `Running now`: each running container with its memory. `Docker totals (docker system df)` shows the size of images, containers, volumes and build cache, and how much of it Docker can give back.

In Container starts, look at `Started in the last 24 h`. It counts the starts, and how many came from Testcontainers, a library that starts containers for tests. The table names the images that started most often. Many starts can mean that something starts again and again.

In Cleanup, press the button of a row to remove what is not used. See [All cleanups](#all-cleanups-and-other-actions-a1-to-a27) for the limits. Three rows there only inform you:

- `Containers logging without max-size`: Docker never shortens the log of these containers, so one container can fill the disk. Set `max-size` in the `log-opts` of Docker's `daemon.json`, or in the compose file. It works for containers that are made after that.
- `Builder garbage collection (daemon.json)`: with `absent`, the settings of Docker Desktop hold no limit for the build cache. `A7` limits it when the timer cleans.
- `Forgotten buildx builders`: builders that look left behind after a build, with their cache. The product finds them by name and does not remove them. One can still be in use, so look with `docker buildx ls` first. Then remove it with `docker buildx rm` and its name.

What is always kept:

- Volumes with a name. They can hold your databases. The row `Kept named volumes (never cleaned)` lists them with their sizes. If you are sure that no project needs one, make a copy of its data, then remove it with `docker volume rm` and its name. It cannot be restored.
- Stopped containers of a docker compose project. `A5` never takes them. Only test containers of Testcontainers are an exception: `A5Testcontainers` takes them.
- Anything with the label `wsl-care.keep=true`. The build cache has no such label.

The section Health also warns with `containers.noMemoryLimit` when a container without a memory limit holds more than 25 % of the memory (`containers.noLimitWarnPercent`). The column `anon + shmem` shows the figure that counts.

WSL containers of Windows (`wslc`) are not in these lists. They have cleanups of their own, see [WSL containers](#wsl-containers-clean-what-is-not-used). For their disk see [Disk](#disk-space).

### When something goes wrong

- **You see** `partial (1 gap)` beside the number of starts
  - **Why** For some time nobody counted: Docker was stopped, or the daemon's service `wsl-care-events` did not run. The real number can be higher.
  - **What to do** Nothing to do. The table shows the time and the reason of the gap. The word goes away when the gap is more than 24 hours old.
- **You see** `absent — the build cache grows until it is pruned`
  - **Why** The `daemon.json` of Docker Desktop has no part `builder.gc`.
  - **What to do** Add it in the settings of Docker Desktop, or let `A7` do the work.
- **You see** The log size of a container is `unavailable`
  - **Why** The daemon cannot read the log file. Docker Desktop, for example, keeps the logs inside its own virtual machine.
  - **What to do** Set `max-size` anyway. The container has no limit.
- **You see** A stopped container is old, and **Clean A5** does not take it
  - **Why** It belongs to a compose project, it has the label `wsl-care.keep=true`, or it is a test container, which **Clean A5Testcontainers** takes.
  - **What to do** Remove one container with `docker rm` and its name. `docker compose down` in the project also stops and removes the containers that run. Data in a volume without a name can be lost, so copy it first.
- **You see** `docker system prune` would free more than the product offers
  - **Why** The product also keeps what is still young, for example an image that was made yesterday.
  - **What to do** Lower the ages in **Settings**, part **When to clean**, if you want more.

## Health: all checks and their limits

The section Health is on the page **Logs**, view **Now**. It shows whether the daemon itself works, and every check of your machine with its limit.

`Healthy` and the table `Checks` are about the daemon: its configuration, its services, its last run. The table `Verdicts` has one line per check of the machine, with its level, its value and its limit.

### Why you need it

A machine often breaks slowly: a service fails, the clock is wrong, a log fills up. These checks tell you before you notice it.

### How to use it

- Look at `Healthy`. With `no`, find the line with the state `problem` in `Checks`.
- Look at the levels in `Verdicts`. `ok` is fine. `warn` means look at it soon, `critical` means now. `unknown` means that it could not be measured.
- Read the columns `Value` and `Limit`. Many limits name their setting.

The line of text above the table has the colour of the worst check: the warning colour of your VS Code theme, mostly yellow, or the error colour, mostly red.

Checks of the system:

- `systemd.failedUnits`: services of Linux that failed. See them with `systemctl --failed`.
- `journal.size` and `journal.history`: the system log is above 1 GiB, or it reaches back less than 7 days.
- `host.rebootRequired`: updates wait for a restart.
- `kernel.oomKills` and `kernel.allocationFailures`: Linux ran out of memory, or found no large block.
- `kernel.allocationFailuresRecurring`: the checks met this three times or more in 24 hours. The field `reason` (see below) names the next step: let `A2` run, change `.wslconfig`, or give more memory.
- `collectors.sysstat` and `collectors.atop`: two small tools that record the load. They wrote nothing for more than 30 minutes, or their files cannot be read.
- `systemd.wslPro`: the service of Ubuntu Pro runs. Without Ubuntu Pro in Windows it does nothing useful and tries to connect again every 20 seconds.
- `daemon.update`: a newer daemon exists, and this machine does not install it by itself.

Checks of the clock:

- `clock.drift`: WSL and Windows differed by more than 5 seconds two times, at least 5 minutes apart.
- `clock.reference`: a clock on the internet says that Windows or WSL is wrong.
- `clock.timeService`: the service Windows Time does not run, or Windows does not start it automatically. See [Windows Time](#windows-time).
- `clock.jumps` and `clock.fight`: the clock is corrected too often, or it was set back so often that the system log became short.

Checks for things that were left behind:

- `processes.runaway`: known programs that nobody uses any more: without a terminal and a parent, and with 1 hour of processor time or 7 days of age.
- `tools.oldVersions`: more than 5 versions of one AI agent program or editor server in one folder.
- `tmp.entries`: more than 10000 entries in `/tmp` of Linux.
- `npm.cache` and the lines that start with `docker.`: a cleanup is above its limit.

Checks of wsl-care itself. They never colour the status bar:

- `selfCost.cpu`: its services used more than 600 seconds of processor time in 24 hours.
- `selfCost.memory`: one of its services held more than 90 percent of its memory limit.
- `selfCost.state`: its records and logs are larger than 500 MB.
- `selfCost.calls`: one account started it more than 300 times within one hour.

Checks of load: `pressure.cpu` and `pressure.io` say that programs wait for the processor or the disk. The lines that start with `mcp.` are about [MCP servers](#top-holders-programs-that-hold-memory). The lines that start with `memory.` are in [Memory](#memory-and-swap), those with `disk.` in [Disk](#disk-space). `containers.noMemoryLimit` is in [Docker](#docker-and-its-containers). `host.commit` and `host.compression` are about the memory of Windows. `host.commit` is the newer of two readings, see [Memory](#memory-and-swap). `host.compression` comes from the last full check.

To change a limit, open [Settings](#settings-of-the-daemon), part **When to warn**. The other limits are in **All other settings**, where you can search. Live checks use the new limit at once. The others use it after the next full check.

The table shows numbers, not names. For the reason of every check, type in a terminal inside WSL and read the field `reason`:

```
wsl-care status --json
```

`wsl-care doctor` shows the table `Checks` in a terminal.

### When something goes wrong

- **You see** `systemd.failedUnits` has the value `1`
  - **Why** A service of Linux failed to start or stopped with an error.
  - **What to do** Run `systemctl --failed`, then `systemctl status` and the name. Read the error and repair the service. Switch it off only when you know that you do not need it. To ignore one, add its name to `systemd.ignoredFailedUnits`.
- **You see** `host.rebootRequired` has the value `yes`
  - **Why** Linux installed updates that work only after a restart.
  - **What to do** Save your work and run `wsl --shutdown` in Windows. It ends everything in WSL. On a server, restart the server.
- **You see** `lastRun` has the state `problem`
  - **Why** There is no full check yet, the last one failed, or it is older than the timer allows. WSL was perhaps off.
  - **What to do** Press **Run full check now**. If it stays, look at the service with `systemctl status wsl-care.timer`.
- **You see** `Configuration error` shows `the daemon runs observe-only`
  - **Why** A settings file has an error, so the daemon only watches and cleans nothing.
  - **What to do** See [a setting has no effect](#a-setting-has-no-effect).
- **You see** `collector.sysstat` or `collector.atop` has the state `problem`
  - **Why** The tool is not installed, or it does not record.
  - **What to do** Look with `systemctl status sysstat atop`. If a tool is missing or does not record, [install the daemon again](#machines-install-and-update-the-daemon). It sets up both.
- **You see** `tools.oldVersions` has the level `warn`
  - **Why** Updates of a tool left their old versions behind.
  - **What to do** Nothing is deleted for you by this check. Remove the old versions with the tool itself. Old editor servers are removed by `A14`.
- **You see** A line that starts with `selfCost.` has the level `warn`
  - **Why** wsl-care itself uses more than it should. For `selfCost.calls` the reason can also be a script that asks it often.
  - **What to do** Read the field `reason` of `wsl-care status --json`: it names the service or the folder. For `selfCost.calls`, close VS Code windows that you do not need. For the others, look for runs that failed or took long in [Logs](#logs-view-history). If the use is normal for you, raise the limit in [Settings](#settings-of-the-daemon), part **When to warn**.
- **You see** `eventsFollower` has the state `problem`
  - **Why** The service that counts container starts does not run, or Docker is stopped.
  - **What to do** Start Docker. Then look with `systemctl status wsl-care-events`. Cleanups still work, only the number of starts has a gap.
- **You see** `runDetails` has the state `problem`
  - **Why** The list of objects of some older runs is lost. Their totals are still there.
  - **What to do** Nothing to do. New runs are not affected.
- **You see** `unitConfig` has the state `problem`
  - **Why** Settings of the services were changed after the installation, so Linux still uses the old ones.
  - **What to do** [Install the daemon again](#machines-install-and-update-the-daemon). Your settings are kept.

# Log database

## Log database

The log database is one file on this PC. It holds the runs of all your machines: this WSL, Windows and every server in `wslCare.sshHosts`. A run is one check or one cleanup by `wsl-care`, the small program (the daemon) that works on each machine.

The page **Log database** shows where the file is, which machines are in it, and when each one was last collected.

### Why you need it

A machine keeps its own runs for 90 days by default. The database keeps them after that. You can also read the history of a server that is switched off.

### Set it up

There is nothing to set up. While you use a window of VS Code, the extension collects from one machine after another. A new server in `wslCare.sshHosts` joins by itself. Each machine needs daemon 0.11.0 or newer.

Two [settings of VS Code](#settings-in-vs-code) belong to it:

- `wslCare.logs.collectMinutes` (30): how often each machine is collected.
- `wslCare.logs.maxRunIndex` (9999): the highest place in a list of runs that the page **Logs** can still open.

### How to use it

Press the database button in the title of the side panel. Or run `AI OS Care: Log database` from the Command Palette.

The card **This PC** shows the size, the number of runs and the path. By default the file is `history.db`, in the folder `history` inside `wsl-care` in `%LOCALAPPDATA%`. The daemon also knows a place for Linux (`~/.local/share/wsl-care/history`) and macOS (`~/Library/Application Support/wsl-care/history`), but this page uses the file on Windows.

- **Open folder** shows the file in Explorer.
- **Move…** asks for a new folder, copies the database there and checks the copy. The old files stay until you remove them.
- **Remove the old files…** appears when old files are left after a move or a restore. A file that can still be read is deleted only when the database in use has everything that it holds.
- **Restore…** adds the runs of a backup file. Nothing that is there already is lost.

The table **Machines of this PC** has one row per machine: when it was collected, its runs and its state. `works` means that all is well. `its runs are collected soon` means that you only need to wait. **Show runs** opens the [history](#logs-view-history) of that machine.

To keep one database for several PCs, see [the shared folder](#shared-folder-nas).

### When something goes wrong

- **You see** `its daemon is too old`
  - **Why** That machine has a daemon from before 0.11.0. It cannot hand over its runs.
  - **What to do** Press **Update the daemon** in the row. The page [Machines](#machines-install-and-update-the-daemon) opens.
- **You see** `has the same id as web: it is a copy of it, and is not collected`
  - **Why** The server was cloned, and the copy still has the id of the first machine. Their runs would be mixed.
  - **What to do** Press **Give it a new id…** in the row of the copy, then **Give a new id**. A terminal opens. It may ask for the password of the account there. Nothing else changes on that server.
- **You see** `the database is damaged`, `database disk image is malformed` or `file is not a database`
  - **Why** The file cannot be read any more, for example after a disk error.
  - **What to do** Press **Restore…** and choose a backup. The damaged file stays as an old file, and a new database starts from the backup. Without a backup, each machine still has the runs that it kept, normally of 90 days.
- **You see** `a database that is in use does not work on a network drive; the shared folder is for that`
  - **Why** You chose a network folder in **Move…**.
  - **What to do** Choose a folder on a disk of this PC. Use the card **Shared folder (NAS)** for the network folder.
- **You see** `a cloud program copies this folder while the database is written, and that damages it`
  - **Why** You chose a folder that OneDrive copies.
  - **What to do** Choose a folder that no cloud program copies.
- **You see** `no longer in the list; its runs are kept`
  - **Why** You took the server out of `wslCare.sshHosts`.
  - **What to do** Nothing. Its old runs stay readable with **Show runs**. Put the server back into the setting to collect it again.
- **You see** `some older runs were deleted there before they were collected`, or `runs have no details`
  - **Why** The machine deleted its oldest runs before this PC collected them, or it lost the details of a run.
  - **What to do** Nothing to do. Use VS Code at least once in 90 days, or raise `runs.historyRetentionDays` on that machine.
- **You see** `That place is on the other machine of this window.`
  - **Why** This VS Code window is connected to WSL or to a server, so it offers folders of that machine.
  - **What to do** Open a window without a connection and choose the folder there.

## Shared folder (NAS)

Several PCs can put their log databases together in one folder, for example on a NAS. Each PC writes only its own part there. From all the parts one common database is built, and it stays separated by PC.

The database that your PC works with stays on your own disk. The folder gets copies.

### Why you need it

You see the machines of your other PCs on this PC, also when those PCs are off. And there is a second copy of your runs.

### Set it up

You need a folder that every PC can write to. Then do this on each PC:

- Open the page **Log database** and find the card **Shared folder (NAS)**.
- Press **Choose…** and select the same folder on every PC.
- Read the question and press **Share and copy now**.

The files are not encrypted. They hold names of machines, folders and programs. Choose a folder that only the right people can open.

### How to use it

After `Share and copy now` the card says `Copying now…`. Then it shows how old the copy is and how many PCs are in the folder.

With **Copy:** you choose the schedule: **Only by the button**, **Every 6 hours** or **Once a day**. This writes the setting `wslCare.logs.copyHours` (24 by default). You can type any number of hours from 0 to 168 in the settings of VS Code; 0 means only by the button. Copies run while you use a window of VS Code.

**Copy now** copies at once. After a failure this button is called **Try again**.

The table **Other PCs in the shared database** lists each other PC with its machines. **Show runs of** and the name of a machine opens the history of that machine. For the other machines of that PC choose the button with their name on the page **Logs**. A run that two PCs collected from the same server is there only once.

In your folder you find `wsl-care/parts`, with a folder for each PC, and `wsl-care/history.db`, the common database. Do not change these files by hand.

**Stop sharing** ends the copies from this PC. What is in the folder stays there, and your own runs on this PC stay as they are. The other PCs leave the table.

### When something goes wrong

- **You see** `The last copy did not work:` and then `there is no folder` or `the shared folder did not answer within`
  - **Why** The NAS is off, or this PC has no connection to it.
  - **What to do** Nothing is lost: the runs stay on this PC and collecting goes on. With a schedule the extension tries again after 5 minutes, and later less often, up to once an hour. With **Only by the button**, or when the NAS is back, press **Try again**. Until then you still see the other PCs as they were at the last copy.
- **You see** `the shared folder is too slow: the work in it was not done within`
  - **Why** The copy did not finish in 15 minutes.
  - **What to do** Check the connection. Try it by cable, or at a time when the NAS has less to do. Then press **Try again**.
- **You see** `This PC's part is in the shared folder, but the shared database there is still the one before`
  - **Why** Your part arrived, but the common file could not be replaced. Another PC or program had it open, for example.
  - **What to do** Wait for the next copy, or press **Copy now**. It builds the common file again.
- **You see** The other PC is not in the table
  - **Why** It has not copied yet, or it uses another folder.
  - **What to do** On that PC, check that the card shows the same folder, and press **Copy now** there. Then press **Copy now** on this PC.
- **You see** `a copy to the folder is running; try again when it is done`
  - **Why** You pressed a button while a copy was at work.
  - **What to do** Wait until the card shows the new copy, then press again.
- **You see** **Choose…** ends with `there is no folder` or `the shared folder did not answer within`
  - **Why** The folder could not be reached when you chose it. So it was not saved, and the extension does not try again by itself.
  - **What to do** Connect to the NAS and press **Choose…** again.

# Settings

## Settings of the daemon

The page **Settings** changes how `wsl-care` works: what its timer cleans, from which limit, and when you are warned. `wsl-care` is the daemon, the small program inside WSL or on a server. The timer is the clock that starts it, every 4 hours by default.

The page shows the machine that is chosen in the side panel. Its heading names it, for example `for this WSL (Ubuntu)`.

The settings of the extension itself are in VS Code, see [Settings in VS Code](#settings-in-vs-code).

### Why you need it

You decide what is removed without asking you. And you need no terminal and no JSON file for it.

### How to use it

Press the gear in the title of the side panel. The page has five sections: **Updates**, **Cleaning**, **When to clean**, **When to warn** and **All other settings**. The buttons on the left jump to them.

- **The timer:** choose **Only count** or **Clean**. With **Only count** nothing is removed; this is called a [dry run](#the-timer-only-counts). It is on at the start. **Clean** asks first and names the cleanups that are switched on. In the first 7 days after its first run the timer still only counts.
- **A switch:** the button shows the state now, **On** or **Off**. Press it to change the state. Some changes ask first, because more can be removed after them.
- **A number:** type it and press **Apply**.
- **Search:** in **All other settings**, type a part of the setting's name, for example `archive`.
- **Reset:** takes your own value away. The button is there only when you set one.

Each value comes from one of three places. The one further down in the list wins, but some settings belong to the computer only:

- `default`: built into `wsl-care`.
- `this computer's file`: `/etc/wsl-care/config.json`, for an administrator.
- `you`: `~/.config/wsl-care/config.json`. The page writes only this file. On a server it can make the timer more careful, but not less.

**Automatic updates** is different. It belongs to the whole machine. The page asks, and then writes it as root, the administrator of Linux. See [Updates](#updates).

In a terminal inside WSL you can do the same:

```
wsl-care config get
wsl-care config set dryRun true
wsl-care config reset dryRun
```

### When something goes wrong

- **You see** `These are the settings of web. They can not be changed from here`
  - **Why** A server is chosen. The page can only read its settings.
  - **What to do** Log in there as root and change the value in `/etc/wsl-care/config.json`. To make the timer only more careful, your own account can type `wsl-care config set <key> <value>` without `sudo`. For automatic updates, run `sudo wsl-care update auto on` or `sudo wsl-care update auto off` there.
- **You see** `Only an administrator changes it, in /etc/wsl-care/config.json.`
  - **Why** The setting belongs to the whole machine, for example `update.minAgeHours`, the age a new version must have before it is installed (24 hours by default).
  - **What to do** Edit that file as root. See [A setting has no effect](#a-setting-has-no-effect).
- **You see** `The timer never does it. It runs only from a terminal.`
  - **Why** This cleanup, `A12`, downloads a lot again, so only you start it. It has no button.
  - **What to do** Run `sudo wsl-care act A12 --preview` in a terminal, and then the same with `--confirm`. See [All cleanups](#all-cleanups-and-other-actions-a1-to-a27).
- **You see** `Only the wsl-care program of Windows uses it, and that program reads a settings file of its own in Windows.`
  - **Why** The setting is for Windows. A value in WSL changes nothing.
  - **What to do** Change it with the Windows program, see [Windows tasks](#windows-tasks-watch-and-archive).
- **You see** `but the daemon still uses`, after `Saved`
  - **Why** Your value is in your file, but another rule is stronger.
  - **What to do** See [A setting has no effect](#a-setting-has-no-effect).
- **You see** `It is not known if the last change was saved. Read the settings again before the next change.`
  - **Why** The daemon did not answer in time after a change.
  - **What to do** Press **Read again**. Then look at the value and change it again if needed.
- **You see** `The default user of this distribution may not change the settings.`
  - **Why** WSL starts this distribution as root, and root has no settings of its own here.
  - **What to do** Name your user in `/etc/wsl.conf`: the line `[user]` and below it `default=` with the name. Then restart the distribution.

## A setting has no effect

You changed a setting of `wsl-care`, but it still works as before. There are a few reasons for that. The page **Settings** or the command `wsl-care doctor` tells you which one it is.

The most important one is an error in a settings file. Then `wsl-care` only looks and reports. It cleans nothing until the file is correct. It calls this `observe-only`.

### Why you need it

A cleanup must not work with settings that it understood only in part. So one wrong line stops all cleaning, and not only that one setting.

### How to use it

Open a terminal in WSL, or on the server, and run these two commands. They only read.

```
wsl-care doctor
wsl-care config get
```

`wsl-care doctor` checks the installation. Its line `config` says `every layer is valid`, or it names the file, the line and the error. `wsl-care config get` shows every value and where it comes from: `default`, `machine` or `user`.

Then look for your reason:

- **An error in your file.** Correct `~/.config/wsl-care/config.json`, or set a value of your own with `wsl-care config set <key> <value>`. That command also repairs the file. It keeps what it can read and names what it dropped.
- **An error in the computer's file.** An administrator must correct `/etc/wsl-care/config.json` by hand.
- **A setting for the computer only.** Some settings count only in `/etc/wsl-care/config.json`. A value in your file is ignored, and `wsl-care` says so.
- **Rules for root.** The timer runs as root, the administrator of Linux. It accepts your file only when the file is yours, is no link, is not larger than 256 KiB, and nobody else may write it. Otherwise it cleans nothing.
- **A setting of the timer itself,** such as `timer.periodHours` or `units.memoryMaxMb`. It is written into the system when `wsl-care` is installed. Change it in `/etc/wsl-care/config.json`, then run the installer again in WSL:

```
curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- --distro-name "$WSL_DISTRO_NAME"
```

On a server, leave out `--distro-name` and the name after it.

Last, check the [dry run](#the-timer-only-counts). While `dryRun` is on, and in the first 7 days, the timer removes nothing. That is not an error.

### When something goes wrong

- **You see** `Nothing is cleaned, whatever the switches say, because a settings file has an error. Correct the file, then read again.`
  - **Why** The file named below the message has a typing error, an unknown name, or a value out of range.
  - **What to do** Open the file at the line that is shown, correct it, and press **Read again**.
- **You see** `it was moved to` … `and a valid file written in its place.`
  - **Why** Your file was not valid JSON. `wsl-care config set` moved it aside. Its new name starts with `config.json.broken-`.
  - **What to do** Open the old file and set the values you need again. The repair normally also turns the dry run on, so that nothing is removed before you look. When all is right: `wsl-care config set dryRun false`.
- **You see** `is set only in the machine layer (/etc/wsl-care/config.json); the user value is ignored`
  - **Why** This setting is for the whole computer.
  - **What to do** Set it in `/etc/wsl-care/config.json` as root. Remove it from your file with `wsl-care config reset <key>`.
- **You see** `the root timer ignores this value:`
  - **Why** On a server, and in a WSL that cannot start Windows programs, your file may make the timer more careful, but not less. The settings of the log files of root always work this way.
  - **What to do** Set the value in `/etc/wsl-care/config.json` as root.
- **You see** `does not match the machine configuration` and `run install.sh again`, from `wsl-care doctor`
  - **Why** A setting of the timer was changed after the installation.
  - **What to do** Run the installer again with the command above.
- **You see** `Nothing was written.` after `sudo wsl-care config set`
  - **Why** Your settings belong to you, not to root.
  - **What to do** Run the same command without `sudo`.
- **You see** Your switches count in `wsl-care config get`, but the timer does not follow them
  - **Why** There are several accounts, and the daemon does not know whose settings it should read. In WSL the timer then cleans nothing.
  - **What to do** Name one account in `/etc/wsl.conf`: the line `[user]` and below it `default=` with the name. Then restart the distribution.

## Settings in VS Code

These are the settings of the extension: which machines it shows, how often it asks them, and how long it waits. Their names start with `wslCare.`.

What is cleaned, and when, is not here. Those are settings of `wsl-care` itself, on the page [Settings](#settings-of-the-daemon).

### Why you need it

The defaults are right for most people. You need this list when you add a server, when you want fewer reads, or when a message names a setting.

### How to use it

Press the gear in the title of the side panel, then **Settings of the extension**. Or open the settings of VS Code and search for `wslCare`. They are settings of your user. The settings file of a project cannot change them. The number in brackets is the default.

**Machines**

- `wslCare.distro` (empty): the WSL distribution to show. Empty means the default one of WSL.
- `wslCare.sshHosts` (empty): your [servers](#servers), up to 10 `Host` names from your SSH configuration.
- `wslCare.refreshSeconds` (120): how often this WSL is read while you use the window.
- `wslCare.servers.refreshMinutes` (5): how often the servers are read.

**Notifications**

- `wslCare.notifications` (critical): when a message about a check of This WSL or of Windows appears: `off` is never, `critical` is when a check becomes critical, and `criticalAndWarning` is also when it gets a warning. See [the status bar](#the-side-panel-and-the-status-bar).

**Help**

- `wslCare.helpLanguage` (auto): the language of this help. `auto` takes the language of VS Code, and English when the help does not have it.

**Log database**

- `wslCare.logs.collectMinutes` (30): how often the runs of each machine are collected.
- `wslCare.logs.copyHours` (24): how often they are copied to the [shared folder](#shared-folder-nas). 0 means only by the button.
- `wslCare.logs.maxRunIndex` (9999): the highest place in a list of runs that the page **Logs** can still open.

**Graphics card**

- `wslCare.gpu.checkMinutes` (15): how often the cards are checked. 0 means no checks by time.
- `wslCare.gpu.enableSettleSeconds` (3): the wait after **Enable** before the card is read again.
- `wslCare.gpu.ollamaLogTailKiB` (256): how much of the end of Ollama's log is read.

**Windows Time and Windows tasks**

- `wslCare.windowsTime.setAutomaticStart` (on): **Start Windows Time** and the guard also make the service start with Windows.
- `wslCare.windowsTime.guard.everyHours` (4): how often the [guard](#windows-time) runs.
- `wslCare.windowsTime.guard.minMinutesBetweenStarts` (10): the guard starts the service at most once in this time.
- `wslCare.windowsTime.guard.delaySeconds` (60): how long the guard waits after an event.
- `wslCare.windowsTime.guard.timeLimitMinutes` (5): how long one run of the guard may take.
- `wslCare.windowsTasks.busyRetrySeconds` (3): the wait before the one retry when another run is at work.

A change for the guard counts only after you install the guard again.

**Cleanups that you start**

- `wslCare.cleanup.followPollSeconds` (4): how often a running cleanup is asked for news.
- `wslCare.cleanup.followCeilingMinutes` (30): how long it is followed while the daemon does not say that it still works. After that its state is unknown.
- `wslCare.cleanup.unknownDetachFollowSeconds` (60): how long to look for a run when its start gave no clear answer.
- `wslCare.cleanup.requestGraceSeconds` (90): the wait before such a start is looked up in the history.
- `wslCare.cleanup.previewExpiryMinutes` (5): an older preview is taken again before you confirm.
- `wslCare.cleanup.previewRounds` (3): how many previews are taken at most, with the first one.
- `wslCare.cleanup.journalEntries` (32): how many started cleanups are followed at the same time.
- `wslCare.cleanup.recordReadTries` (3): how many times the result of a run is read when it cannot be read at once.
- `wslCare.cleanup.recordReadBackoffSeconds` (8): the wait before the second try. Each later wait is longer by the same time.
- `wslCare.cleanup.settleAtOnce` (4): how many finished runs are read at the same time.
- `wslCare.cleanup.tombstoneMinutes` (10): how long this window remembers that another window already finished a cleanup.
- `wslCare.cleanup.resultsKept` (5): how many results are shown.

**Timeouts, in seconds**

This is how long the extension waits for an answer. Raise one only when a message names it or when something is often too slow.

- `wslCare.timeouts.statusSeconds` (20): the figures of this WSL
- `wslCare.timeouts.windowsStatusSeconds` (20): the figures that Windows gives
- `wslCare.timeouts.serverStatusSeconds` (20): the figures of a server
- `wslCare.timeouts.versionSeconds` (20): asking a daemon for its version
- `wslCare.timeouts.doctorSeconds` (120): the check of an installation
- `wslCare.timeouts.previewSeconds` (350): what all cleanups together would free, for the panel
- `wslCare.timeouts.previewPerDockerRowSeconds` (350): the preview of one Docker cleanup, for each of them
- `wslCare.timeouts.archivePreviewSeconds` (630): the preview and the list of the archive
- `wslCare.timeouts.collectSeconds` (180): one step of collecting runs for the log database
- `wslCare.timeouts.logDatabaseSeconds` (1200): moving, restoring, sharing or copying the log database
- `wslCare.timeouts.runReadSeconds` (20): reading runs and the archive; raise it when the archive is on a slow network folder
- `wslCare.timeouts.detachSeconds` (690): handing a cleanup or a full check to the daemon
- `wslCare.timeouts.stopSeconds` (150): stopping a run
- `wslCare.timeouts.windowsTimeFixSeconds` (180): **Start Windows Time**
- `wslCare.timeouts.windowsTimeGuardSeconds` (180): installing or removing the guard
- `wslCare.timeouts.windowsTimeGuardQuerySeconds` (30): asking Task Scheduler about the tasks
- `wslCare.timeouts.windowsTasksStageSeconds` (60): copying the program for the Windows tasks
- `wslCare.timeouts.windowsTasksSeconds` (60): installing, starting or removing a Windows task
- `wslCare.timeouts.engineProbeSeconds` (20): looking for PowerShell 7
- `wslCare.timeouts.gpuQuerySeconds` (20): reading the graphics cards
- `wslCare.timeouts.gpuEnableSeconds` (120): **Enable** for a graphics card
- `wslCare.timeouts.wslListSeconds` (15): listing the WSL distributions

### When something goes wrong

- **You see** `The daemon did not answer within`
  - **Why** WSL or the disk was very busy, or the daemon hangs.
  - **What to do** Refresh once more. When it happens often, raise `wslCare.timeouts.statusSeconds`.
- **You see** `Check the wslCare.distro setting.`
  - **Why** The setting names a distribution that WSL does not have or that is not allowed.
  - **What to do** Correct the name, or empty the setting. `wsl -l` in a Windows terminal lists the names.
- **You see** You typed a number, and another one is used
  - **Why** Each number has a smallest and a largest value. Outside them, the nearest allowed value is used. Use whole numbers: with a fraction, most settings take their default.
  - **What to do** Type the number in the settings of VS Code. It shows an error when the number is too small or too large. Some timeouts are also raised by the extension when the daemon needs more time.
- **You see** A setting in `.vscode/settings.json` of a project does nothing
  - **Why** The extension takes its settings only from your user.
  - **What to do** Put it into the user settings.

# Windows

## Windows Time

Windows Time is the service of Windows that keeps the clock right. On many PCs it does not run all the time. Then the clock can drift, and WSL follows it, because WSL takes its time from Windows.

AI OS Care tells you about it, starts the service with one button, and can install a guard that checks the service and starts it again.

### Why you need it

With a wrong clock, sign-ins and secure connections fail, `git` and build tools see wrong file times, and logs are hard to compare.

### Set it up

The guard is optional. It is one task in the Task Scheduler of Windows, and it runs as SYSTEM, the system account.

- Open the page **Logs**, then **Now**, then the section [Health](#health-all-checks-and-their-limits).
- Press **Install the Windows Time guard**. The exact script opens, so you can read it.
- Press **Install it (one UAC prompt follows)** and answer Windows' question for an administrator.

The guard runs when Windows starts, when you log on, every 4 hours, when the service stops, and when its start type is changed. It starts the service at most once in 10 minutes. You can change the numbers in [VS Code](#settings-in-vs-code); then install the guard again.

### How to use it

The button **Start Windows Time** appears in the side panel, below **Check now**, when the last full check found one of these:

- The service does not run.
- Windows does not start the service automatically. You can switch this warning off with `clock.manualStartWarns`.
- The clock of Windows is wrong by more than the limit, normally 30 seconds.

Press it. A question shows the exact script. Press **Run it (one UAC prompt follows)** and answer Windows' question. The service starts, the clock is set, and a full check follows. The service will also start with Windows from now on. If you do not want that, switch `wslCare.windowsTime.setAutomaticStart` off before you press the button.

How far the clock is off, and against what it was compared, is in **Logs**, **Now**, section **Health**.

To check the guard, read the line `Windows Time guard:` in the same section. It says `not installed`, or `installed` with the last run and its result.

To remove it, press **Remove the Windows Time guard**, then **Remove it (one UAC prompt follows)**. The task is deleted. The service keeps its current start type.

### When something goes wrong

- **You see** `the Windows Time service is not running, so nothing corrects Windows' clock`
  - **Why** Windows or another program stopped the service. On a PC outside a company network Windows starts it only now and then, so this alone is not a fault.
  - **What to do** Press **Start Windows Time**. If it stops again, install the guard.
- **You see** `Nothing was changed: the UAC prompt was declined.`
  - **Why** You answered No to Windows' question, or closed it.
  - **What to do** Press the button again and answer Yes. You need the rights of an administrator.
- **You see** `failed three times — it may not have found a time source yet; check again in a minute`
  - **Why** The service runs, but it has no answer from a time server yet.
  - **What to do** Wait a minute, then press **Check now** in the side panel. If it stays, check the internet connection and the firewall.
- **You see** `installed, but disabled in Task Scheduler — install it again to enable it`
  - **Why** Somebody switched the task off.
  - **What to do** Press **Install the Windows Time guard** again.
- **You see** `installed, but not as the current settings would install it`
  - **Why** The extension or a setting changed after the installation, or the task was edited.
  - **What to do** Install the guard again. It replaces the old task.
- **You see** `Waiting for the elevated PowerShell that installs it (answer the UAC prompt, or wait for it to end)…`
  - **Why** Windows still waits for your answer.
  - **What to do** Look for the question of Windows. It can be behind another window or in the taskbar. After 3 minutes the extension stops waiting, but the question can still be open, and Yes still does the work.

## Graphics card is off

Windows or a driver can switch a graphics card off. Often nothing tells you. AI OS Care asks Windows about the cards and shows an alert at the top of the side panel when one does not work. The alert stays there when you choose a server.

It needs no administrator rights to look. It looks when VS Code starts, when the panel opens, when you refresh, and every 15 minutes.

### Why you need it

Without the card, local AI models run on the processor and are very slow, or they do not start. The alert tells you the cause before you search in the model or in its settings.

### Set it up

There is nothing to set up. `wslCare.gpu.checkMinutes` changes how often it looks. 0 stops the checks by time.

### How to use it

The alert is one line. Press it to read all of it: it names the card and a code, for example `(code 22: it is disabled)`. The code is the same one that Device Manager of Windows shows. Below it you read what to do.

- **Code 22:** the card is disabled. This is the only code that the extension can repair.
- **Codes 24, 41, 45, 47:** Windows does not see the card. Check that it sits well and has power. Check the cable of an external card. Then restart Windows.
- **Codes 1, 18, 19, 28, 32, 37, 39, 40, 48, 52:** reinstall the graphics driver, then restart Windows.
- **Other known codes, such as 31 and 43:** restart Windows. If that does not help, reinstall the driver.

To repair code 22:

- Press **Enable**.
- Read the question. It shows the exact script.
- Press **Run it (one UAC prompt follows)** and answer Windows' question for an administrator.
- The card is read again and you see the result. If you use Ollama, start it again, so that it finds the card.

Only this one card is changed. No restart is needed.

The alert can also tell what Ollama chose at its last start, for example `chose the CPU.` It reads this from the end of Ollama's log, `%LOCALAPPDATA%\Ollama\server.log`. Without Ollama you see nothing about it.

The status bar shows `GPU off` while a card does not work. When all is well, the section [Health](#health-all-checks-and-their-limits) says so.

The daemon writes the same fault into its record at each full check: `gpu.adapters` in `Verdicts`. It can be some hours old, so the alert is usually newer.

### When something goes wrong

- **You see** `It is disabled. Enable it — no restart is needed.`
  - **Why** A person, a program or a driver update disabled the card.
  - **What to do** Press **Enable**.
- **You see** `is enabled, but still not working` and a code
  - **Why** The card was switched on, but it has another problem now.
  - **What to do** Restart Windows. Then follow the advice for the new code.
- **You see** `GPU state could not be checked:` and `GPU ?` in the status bar
  - **Why** Windows did not answer in time, or the answer could not be read. It does not mean that the card is off.
  - **What to do** Refresh. If it happens often, raise `wslCare.timeouts.gpuQuerySeconds`.
- **You see** `Nothing was done: that device is no longer disabled.`
  - **Why** The card was enabled by someone else between the alert and your answer.
  - **What to do** Nothing. Refresh to see the current state.
- **You see** The card works, but Ollama still uses the processor
  - **Why** Ollama looks for the card only when it starts.
  - **What to do** Close Ollama completely and start it again.
- **You see** `Nothing was changed: the UAC prompt was declined.`
  - **Why** You answered No to Windows' question, or closed it.
  - **What to do** Press **Enable** again and answer Yes. You need the rights of an administrator.

## Windows tasks: watch and archive

The `wsl-care` in WSL does not clean Windows. For Windows the extension brings its own program, `wsl-care.exe`. Two optional tasks in the Task Scheduler of Windows can start it:

- The **watch** measures the free space of the drives and the MCP servers that run on Windows, every 5 minutes. It measures and deletes its own old records. It stops no program. MCP servers are the helper programs of AI agents.
- The **archive** moves old sessions of AI agents on Windows into your archive folder, every 4 hours.

### Why you need it

The watch records over time how much processor time the MCP servers on Windows use. One look cannot tell you that. The archive keeps old sessions before the agent deletes them.

### Set it up

Open **Logs**, **Now**, section [Health](#health-all-checks-and-their-limits). Press **Install the Windows watch task** or **Install the Windows archive task**. The script opens, so you can read it. Then press **Install it (one PowerShell, not elevated)**. No administrator is needed.

The program is first copied into the folder `wsl-care` in `%LOCALAPPDATA%` and checked. The task starts this copy, so an update of the extension does not break it.

The archive needs two settings of the Windows program. They are not the settings of WSL, and no page changes them. Use PowerShell, and put your own folder in the second line. It must exist already:

```
$care = (Get-ChildItem "$env:USERPROFILE/.vscode/extensions/*ai-os-care*/bin/wsl-care.exe" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName
& $care config set archive.baseFolder "<your archive folder>"
& $care config set dryRun false
```

Until `dryRun` is off, and in the 7 days after its first run, the archive only counts.

### How to use it

The section **Health** has one line for the copy and one for each task, for example `Windows watch task: installed, last run` with the time and `succeeded`.

- **Run the Windows watch now** and **Archive Windows sessions now** start a task at once. Press **Start it now (one PowerShell, not elevated)** in the question.
- After an update of the extension, press the install button again. The line tells you when that is needed.
- **Remove the Windows tasks** deletes both tasks and the copies. A copy that runs at that moment stays until the next time. Press **Remove them (one PowerShell, not elevated)**.

The tasks run as you, and only while you are logged on to Windows. The first run comes some time after you log on: 60 seconds for the watch, 20 minutes for the archive.

The page [Archive](#page-archive-look-and-restore) shows the sessions that the task archived. Choose **Windows** there. The page [Logs](#logs-view-history) has **Windows** too, but these two tasks write no run there: it shows the cleanups of Windows.

### When something goes wrong

- **You see** `installed — this version's copy is not staged, install again to update`
  - **Why** The extension was updated. The task still starts the older copy.
  - **What to do** Press the install button of that task again.
- **You see** `installed, but disabled in Task Scheduler — install again to enable it`
  - **Why** Somebody switched the task off.
  - **What to do** Install it again.
- **You see** `skipped — another run held the run lock (normal)`
  - **Why** Two runs wanted to work at the same time, so this one was left out. The next one works again.
  - **What to do** Nothing.
- **You see** `refused — it ran elevated, which it never may (exit 81)`
  - **Why** The task ran with administrator rights. This happens when UAC is off, or with the built-in account Administrator.
  - **What to do** Turn UAC on, or use a normal account.
- **You see** The archive task says `succeeded`, but no session was moved
  - **Why** The dry run is on, no archive folder is set for Windows, or no session is old enough.
  - **What to do** Read the line `Windows tasks, dry run:` below the tasks. Then check the two settings: open PowerShell, run the first line of the setup above, and then `& $care config get`.
- **You see** `the configuration is in error (exit 78)`
  - **Why** The settings file of the Windows program has an error. It is `config.json` in the folder `wsl-care` in `%APPDATA%`, or the one for all users in `%PROGRAMDATA%`.
  - **What to do** Open PowerShell, run the first line of the setup above, and then `& $care config get`. It names the error. Correct the file.
- **You see** `ended at its deadline — its whole tree was ended (exit 84)`
  - **Why** The run took longer than a task may take, so it was stopped.
  - **What to do** Nothing to do when it happens once: the next run goes on. If it happens often, check that the archive folder can be reached and is not slow.

## Cleanup of the Windows temp folder

The Windows program `wsl-care.exe` can delete old folders and files from `%LOCALAPPDATA%\Temp`. Its name in the product is `A23`.

It works only in a terminal. The extension has no button for it, and the product does not install a task for it. So nothing is deleted there until you do it yourself.

### Why you need it

Build tools and AI agents leave many folders in the temp folder, and nobody removes them. This cleanup takes only names that are on a list, and only old ones.

### Set it up

Open PowerShell on Windows as yourself, not as an administrator. This line finds the program that the extension brought:

```
$care = (Get-ChildItem "$env:USERPROFILE/.vscode/extensions/*ai-os-care*/bin/wsl-care.exe" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName
```

### How to use it

**1. Look first.** This deletes nothing:

```
& $care tasks preview cleanup
```

The preview counts what can go (`eligible`), what is too new (`young`) and what stays for another reason, with the reason.

**2. Delete.** This deletes at once. The setting `dryRun` does not hold it back:

```
& $care act A23 --confirm
```

An entry goes only when all of this is true:

- Its name fits the list `temp.allowGlobs`. By default: `coai-*`, `wsl-care-test-*`, `stage-*`, `mindex-*`, `git-commit-*`, `docrag-*`, `bge-seed-*`.
- Nothing in it was changed in the last 7 days (`temp.olderThanDays`).
- It belongs to your account.

The folder `claude`, folders that hold a `.git`, and links always stay.

One run deletes at most 5000 entries (`temp.maxItemsPerRun`) and looks for at most 120 seconds (`temp.scanMaxSeconds`). The next run goes on with the rest. Change a limit with `& $care config set`. The page **Settings** does not read Windows, so it does not show these values.

**3. See what was deleted.** Open **Logs**, choose **Windows** and press **Show objects** in the line of the run. See [the history](#logs-view-history).

**A task.** `wsl-care.exe` also knows a daily task for this cleanup. That is why the preview speaks of a dry run. The extension does not install this task, so the cleanup runs only when you start it.

### When something goes wrong

- **You see** `would be eligible if allowed`
  - **Why** These entries are old enough, but their names are not on the list.
  - **What to do** If you are sure that you do not need them, add their pattern. The new list replaces the old one, so write the old patterns too, in quotes and with commas: `& $care config set temp.allowGlobs "coai-*,wsl-care-test-*,stage-*,mindex-*,git-commit-*,docrag-*,bge-seed-*,mytool-*"`.
- **You see** `they name different folders, so nothing is deleted`
  - **Why** The variable `TMP` or `TEMP` names another folder than `%LOCALAPPDATA%\Temp`.
  - **What to do** This cleanup works only on the normal folder. Clean your own folder by hand.
- **You see** `a git working folder - never deleted`
  - **Why** Somebody may still work there.
  - **What to do** Look into it. Delete it by hand when you do not need it.
- **You see** The program refuses and ends with exit code 81
  - **Why** The terminal runs as an administrator.
  - **What to do** Open a normal PowerShell and try again.
- **You see** `deferred` has a number
  - **Why** The run reached a limit before it saw everything.
  - **What to do** Run the cleanup again. It goes on where it stopped.

# AI agents

## AI agents

AI agents such as Claude Code or Codex keep their data in folders in your home: settings, logs, and one file for each session. These folders grow. The daemon (the small program `wsl-care` inside WSL) finds the agents, measures their folders and counts their sessions.

It knows twelve agents: Claude Code, Codex, Gemini CLI, Antigravity, GitHub Copilot CLI, Rovo Dev, Ollama, Cursor agent, Qwen Code, Kiro, Aider and Windsurf. You see the list only in a terminal. The extension has no list of agents. Its section **AI agents** shows only the [archive](#archive-of-ai-sessions).

### Why you need it

Look here when your home folder grows and you do not know why, or before you turn on the archive.

For the first four agents the daemon also knows how sessions are stored. So it counts them, and the archive can move them.

### Set it up

Nothing to set up for the twelve agents.

To add an agent of your own, first ask what the daemon sees. Run it as your own user, not with `sudo`:

```
wsl-care agents probe ~/.local/bin/mycli
```

It does not start the program. It looks for folders with the same name in your home and says if they can be added. Then write a file `agents.json`, with full paths:

```
[{ "cli": "<full path of the program>", "side": "wsl", "name": "mycli",
   "dataFolders": ["<full path of your home>/.mycli"],
   "sessionGlob": "sessions/*.jsonl" }]
```

`sessionGlob` says where the session files are, inside the first folder. Leave it out when you do not know. With it, the sessions are counted. To archive them too, add `manual:mycli` to the setting `archive.agents`. Save the list:

```
wsl-care config set aiAgents.extra - < agents.json
```

The file replaces the whole list. If one entry is refused, nothing is written.

### How to use it

Open a terminal in WSL and run:

```
wsl-care agents list
```

Each line has the name, the size of the folders, the number of sessions, how the agent was found, and its version when it is known. The timer measures the sizes once a day. To measure now, which can take up to a minute:

```
wsl-care agents list --measure
```

Where the sessions of the first four are:

- Claude Code: `~/.claude/projects`
- Codex: `~/.codex/sessions`
- Gemini CLI: `~/.gemini/tmp`, in the folders `chats`
- Antigravity: `~/.gemini/antigravity-cli/conversations`

What is never touched:

- No cleanup deletes anything in a folder of an agent. Only the archive moves old sessions, and only after you choose a folder for it.
- A folder named `memory` is never entered.
- To find the agents, nothing is started and no file of a session is opened.
- The folders of an agent that you add are protected in the same way.

### When something goes wrong

- **You see** `more catalogue agent(s) not found here`
  - **Why** The daemon knows these agents, but this distribution has neither their program nor their folder.
  - **What to do** Nothing to do. An agent that you use on Windows is not in this list.
- **You see** A dash (`—`) instead of a size or a number of sessions
  - **Why** The daily measuring did not run yet, or the daemon does not know how this agent stores its sessions.
  - **What to do** Add `--measure` to measure now. For an agent without a known place of sessions the dash stays.
- **You see** `agents probe runs as the user who owns the CLI, not as uid 0`
  - **Why** You ran the command with `sudo`.
  - **What to do** Run it again without `sudo`.
- **You see** Your own agent is refused, and nothing was written
  - **Why** Each folder must exist, be inside your home and on the same disk. It must not overlap `~/git`, a folder of a known agent, or a folder that a cleanup cleans.
  - **What to do** Read the reason after the name of the folder. Correct that folder in `agents.json` and run `config set` again.

## Archive of AI sessions

The archive moves old sessions of AI agents from your home into a folder that you choose, for example on a big drive or on your NAS. It sorts them by agent, year and month.

It works for Claude Code, Codex, Gemini CLI and Antigravity. It is off until you choose a folder.

### Why you need it

Sessions pile up and make your home big. Some agents also delete their old sessions themselves. Claude Code does it after 30 days by default. The archive takes a session before that, so you can still read it later.

### Set it up

- Create a folder for the archive first. The daemon never creates it.
- Open **Logs**, **Now**, section **AI agents**.
- Press **Choose archive folder…** and pick the folder.
- Read the warnings in the question, then press **Use this folder**.

The folder must be one you can write to. It cannot be your home, the top of a drive or of a network share, a temporary folder, or a place in or around `~/git` or a folder of an agent. No part of its path may be a link. A drive of Windows must be visible inside WSL.

The archived files are not encrypted. They hold all that the agents saw. Choose a folder that only you can read.

### How to use it

After that the daemon works by its timer (the schedule in WSL that starts it). While the timer only counts, it moves nothing. See [dry run](#the-timer-only-counts). **Archive now…** works in this time too.

- A session is due when nothing in it changed for 14 days (`archive.olderThanDays`).
- It is copied, and the copy is compared with the original.
- At least 24 hours later (`archive.removeAfterHours`) the copy is checked again. Only then the original is removed from the folder of the agent.
- When the agent itself deletes sooner, the session is due earlier. The section shows the age that counts.

A session that is open stays where it is. Sessions of Claude Code also stay while it works in their project.

**Archive now…** does not wait for the timer. It shows what would move. Nothing moves before you press **Archive**.

**Stop archiving** only empties the setting of the folder. Nothing that is archived comes back, and nothing is deleted. It does not stop an archive that runs at that moment. To bring sessions back, see [restore](#page-archive-look-and-restore).

If a move is cut, for example because WSL was closed, nothing is lost. The next archive finishes it or puts it back. A file that it cannot put back safely is kept aside, and the report names it. Only when a file lies in the archive and no list names it, run this as your own user:

```
wsl-care archive reconcile --scan
```

It adds such files to the list of the archive as recovered. It changes nothing in the folders of the agents.

Sessions of agents on Windows have their own archive. See [Windows tasks](#windows-tasks-watch-and-archive).

### When something goes wrong

- **You see** `Archive: off — no archive folder is chosen, so aged AI sessions are not archived`
  - **Why** No folder is set. This is the normal start.
  - **What to do** Press **Choose archive folder…**, or leave it off.
- **You see** `That folder cannot hold the archive`
  - **Why** The folder breaks one of the rules. The reason follows in the same message, for example that it does not exist or is the root of a drive.
  - **What to do** Create the folder, or choose one inside it, and try again. Nothing was written.
- **You see** `sessions are deleted before the archive takes them at`
  - **Why** The agent deletes its sessions sooner than the archive would take them.
  - **What to do** Let the agent keep sessions longer. For Claude Code that is `cleanupPeriodDays` in its own settings. Raise `archive.agentRetentionDays` to the same number.
- **You see** `Archive now is not available:`
  - **Why** No folder is set, the folder is being changed, or the daemon is too old. The reason stands after the colon.
  - **What to do** Choose a folder, wait a moment, or [update the daemon](#machines-install-and-update-the-daemon).

## Page Archive: look and restore

The page **Archive** lists the sessions that were archived, by agent and by month. From here you bring them back into the folder of their agent.

It shows one side at a time: the archive of this WSL distribution, or the one of Windows on this PC. The sessions of Windows you can only look at here. To restore them, use a terminal, as described below.

### Why you need it

You want to continue or read an old session, and the agent no longer lists it.

### How to use it

- Open **Logs**, **Now**, section **AI agents**, and press **Open archive…**.
- Choose in the list **Archive of** whose archive you want to see: **This WSL** or **Windows**. The name at the top always says which one it is. **Select** and **Restore** are there only for **This WSL**.
- Find the agent and the month, and press **Show entries**.
- Press **Select** on each session that you want. **Select month** takes the newest ones of a month that fit into one restore.
- Press **Restore**, read the question, and press **Restore** there.

**Windows** opens also while WSL is stopped. The page tells you when the archive task of Windows only counts and moves nothing, and how the last archive run ended. An empty list is normal until the task has moved a session.

The page has no search field. Use the month and the column **Archived** to find a session.

A session shows only its file name, because the path holds the name of your project folder. **Show full session paths** shows all of it. It is off again each time you open the page.

What a restore does:

- It copies the files back under their old names, as your own user.
- It never replaces a file. A session that is already back is skipped. One whose file is there with another content is refused. There is one exception. When the archive could remove only a part of a session, the missing files come back, and changed files stay as they are.
- The copy in the archive stays.

You can select a session only when its copy is verified and its original was removed, as a whole or in part. Verified means that this machine can prove that it archived the session itself. Others, for example recovered ones, you restore in a terminal. First look for the id of the session at the start of its line, then restore that one:

```
wsl-care archive list
wsl-care archive restore --entry <id> --accept-unverified
```

Do that only when you know where the file comes from.

For Windows, open PowerShell as yourself, not as an administrator, and run:

```
$care = (Get-ChildItem "$env:USERPROFILE/.vscode/extensions/*ai-os-care*/bin/wsl-care.exe" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName
& $care archive list
& $care archive restore --entry <id>
```

For a session that is not verified, add `--accept-unverified` to the last line.

### When something goes wrong

- **You see** `Nothing is archived here yet.`
  - **Why** The archive is off, or no session was old enough, or the timer still only counts.
  - **What to do** Look at the section **AI agents** in **Logs**, **Now**. See [Archive](#archive-of-ai-sessions). For Windows, see [Windows tasks](#windows-tasks-watch-and-archive).
- **You see** `Dry run: the Windows archive task only previews`
  - **Why** The archive task of Windows counts what it would move. In this mode it moves nothing.
  - **What to do** Nothing. Or end the dry run, see [Windows tasks](#windows-tasks-watch-and-archive).
- **You see** `There is no staged copy of this version of the Windows program`
  - **Why** The copy of the Windows program that the tasks start is missing for this version of the extension. So the page cannot ask whether the task only counts. The list of the sessions is right.
  - **What to do** If you want to archive the sessions of Windows, press **Install the Windows archive task**. See [Windows tasks](#windows-tasks-watch-and-archive).
- **You see** `No archive folder is set for Windows`
  - **Why** Windows has its own setting for the folder, and it is empty. This is the normal start.
  - **What to do** Set the folder, see [Windows tasks](#windows-tasks-watch-and-archive).
- **You see** `no — restore it in a terminal with --accept-unverified`
  - **Why** The list of the archive has a line for this session that this machine did not write, or a scan found the file.
  - **What to do** Check that you know the session. Then use the command above with its id.
- **You see** `archived — still at its source`
  - **Why** The session was copied, and the original is not removed yet.
  - **What to do** Nothing to restore. The agent still has it.
- **You see** `One restore takes at most`
  - **Why** You selected as many sessions as one restore allows. The number is the setting `archive.maxRestoreEntries`.
  - **What to do** Restore these first, or press **Clear selection**.
- **You see** `The daemon could not list the archive:`
  - **Why** Mostly the folder of the archive cannot be reached: the drive or the NAS is off. The reason stands after the colon.
  - **What to do** Make the folder reachable and press **Refresh**.
- **You see** A restore failed in the middle
  - **Why** A file could not be written, for example because the disk is full. Files that were already copied back stay there.
  - **What to do** Read the reason, correct it, and restore the same session again. Files that are back already are skipped.

## Is the machine busy: wsl-care busy

`wsl-care busy` answers one question: is this machine too busy to start heavy work now? It is made for scripts and AI agents. It reads a few small files of Linux and answers in milliseconds.

The answer is one line and a number, the exit code. The line starts with one word. A script reads the number.

### Why you need it

Two agents that build and test at the same time make each other slow. An agent that asks first can wait a moment.

The answer is advice. It locks nothing and stops nothing.

### Set it up

Nothing to set up. The command only looks at the share of the last minute in which work had to wait. The limits are settings:

- `thresholds.cpuPressureWarnPercent`: processor, 20 %
- `thresholds.ioPressureWarnPercent`: disk, 10 %
- `thresholds.memoryPressureWarn`: memory, 10 %

### How to use it

Run it in WSL or on a server, as any user:

```
wsl-care busy
```

What the answers mean:

- `calm`, exit code 0: start the work.
- `busy`, exit code 83: wait. The line names what is over its limit.
- `unknown`, exit code 0: the machine does not tell. Start the work.
- Any other exit code: the question failed, for example because the daemon is too old. Start the work and say so.

A good rule for an agent: wait about 30, 60 and then 120 seconds between questions, but not more than 10 minutes in all. Then start anyway and say it. Make the waits a little random, so that two agents do not ask at the same moment. Example for bash:

```
for wait in 30 60 120 120 120; do
  code=0; wsl-care busy || code=$?
  [ "$code" = 83 ] || break
  sleep $((wait * (75 + RANDOM % 51) / 100))
done
wsl-care busy || echo "wsl-care busy: exit code $?, starting anyway" >&2
nice -n 19 npm test
```

`nice -n 19` lets other programs go first. Put your own command after it.

To teach your AI agent, write this into its file of instructions: "Before a build or a full test run, run `wsl-care busy`. On exit code 83 wait and ask again, at most 10 minutes."

### When something goes wrong

- **You see** Exit code 83 in a script
  - **Why** The machine is busy. This is an answer, not an error.
  - **What to do** Wait and ask again. When your script stops at each error (`set -e`), write `code=0; wsl-care busy || code=$?`.
- **You see** `unknown`
  - **Why** The Windows program cannot see this, because only Linux has these numbers. In Linux one of the files could not be read.
  - **What to do** Start the work. On Windows, ask inside WSL.
- **You see** Exit code 2
  - **Why** The daemon is too old and does not know the command.
  - **What to do** Start your work. Then [update the daemon](#machines-install-and-update-the-daemon).
- **You see** It is always `busy`
  - **Why** A program uses the machine all the time, or a limit is too low for it.
  - **What to do** Look at [the programs](#top-holders-programs-that-hold-memory) that use the most. If all is well, raise the limit that the line names, on the page **Settings**.

# More

## Commands of wsl-care

Almost all that the extension shows comes from commands of the daemon, the program `wsl-care` in WSL or on a server. You can run the same commands in a terminal.

`wsl-care --help` prints all of them with their options. Most of them take `--json` for scripts.

### Why you need it

Use the terminal on a server without VS Code, in a script, or when the panel cannot read the daemon.

### How to use it

These clean nothing. Most of them write a small log file of the call.

- `wsl-care status`: memory, programs, containers and disk now
- `wsl-care doctor`: does the installation work
- `wsl-care preview --all`: what each cleanup would free now
- `wsl-care busy`: is the machine too [busy](#is-the-machine-busy-wsl-care-busy) for heavy work
- `wsl-care config get`: all settings and where each value comes from
- `wsl-care logs`: what the cleanups of a period freed
- `wsl-care runs`: each run of a period; `wsl-care runs show <run>` opens one
- `wsl-care agents list` and `wsl-care agents probe <path>`: [AI agents](#ai-agents)
- `wsl-care archive status`, `archive list`, `archive preview`, `archive check-base <folder>`: the [archive](#archive-of-ai-sessions)
- `wsl-care update next`: which version it would install; it asks GitHub
- `wsl-care --version` (and `wsl-care --help`): the version, and the list of commands

These change something:

- `sudo wsl-care collect`: makes and records a full check; it cleans nothing when you start it
- `wsl-care config set <key> <value>` and `wsl-care config reset <key>`: a setting, as your own user
- `sudo wsl-care act A7 --preview`: shows what a cleanup would remove; with `--confirm` it removes it; `sudo wsl-care act --stop <run>` stops a run that hangs, when a button or the timer started it
- `sudo wsl-care update run`: installs the newest version; `sudo wsl-care update auto off` turns updates off
- `wsl-care archive run`, `archive restore`, `archive reconcile --scan`: move, bring back, repair the list
- `sudo wsl-care source renew`: a new id for a server that is a copy of another one

These belong to the Windows program `wsl-care.exe` in the folder `bin` of the extension:

- `wsl-care.exe worktrees roots set`, `worktrees roots clear`, `worktrees scan`: the report of [git worktrees](#git-worktrees-on-windows)
- `wsl-care.exe tasks render <task>` and `tasks preview cleanup`: show a [Windows task](#windows-tasks-watch-and-archive), and what the [Windows temp cleanup](#cleanup-of-the-windows-temp-folder) would do; both only read
- `wsl-care.exe store status`: the [log database](#log-database); `store move`, `discard`, `merge`, `share` and `copy` change it, and the page **Log database** has buttons for them

The timer, the services and the extension call these. You do not need them: `wsl-care watch`, `wsl-care events follow`, `wsl-care units dropin`, `wsl-care update recover`, `wsl-care act --request`, `wsl-care archive reach`, `wsl-care runs export`, `wsl-care tasks run`, `wsl-care tasks stage`, `wsl-care store request`, `wsl-care store add`, `wsl-care store read`.

Exit codes that matter:

- 0: the command worked. Its text says what was done: a cleanup can also have had nothing to do
- 1: it failed, or the result could not be recorded
- 2: the command is not written correctly
- 3: a cleanup failed, the others ran
- 4: the history cannot be read
- 75: another run works now, try later
- 76: a run hangs, or its process cannot be checked
- 77: needs `sudo`
- 78: an error in a settings file, so nothing is cleaned
- 79: the state of the running cleanup cannot be read
- 81: must not run with `sudo`
- 83: the machine is busy
- 84: a Windows task took too long and was stopped
- 130: you stopped it with Ctrl+C

### When something goes wrong

- **You see** `unknown verb or option`
  - **Why** The command is misspelled, or the daemon is older than the command.
  - **What to do** Run `wsl-care --help` to see what this version has.
- **You see** Exit code 75
  - **Why** The timer or another person runs a cleanup or a check.
  - **What to do** Look at `wsl-care status`, wait until it ends, and try again.
- **You see** Exit code 77 or 81
  - **Why** 77: the command needs the administrator. 81: the command belongs to your own user.
  - **What to do** For 77 put `sudo` in front. For 81 leave it out.
- **You see** The days in `logs` do not match your days
  - **Why** In the terminal a day is a day of UTC. The page **Logs** uses your local days.
  - **What to do** Give exact times with an offset: `wsl-care logs --from <time> --to <time>`.

## Git worktrees on Windows

A git worktree is a second working folder of the same repository. AI agents make many of them, and each can hold gigabytes of build output.

The Windows program of AI OS Care can look at the folders that you name and report which worktrees nobody uses. It deletes nothing. There is no button and no list for it in the extension. You run it in a terminal on Windows.

### Why you need it

You see which old worktrees you can remove yourself, and how much space their build output takes.

### Set it up

The program is `wsl-care.exe` in the folder `bin` of the extension. You find the extension in `%USERPROFILE%`, in the folder `.vscode\extensions`. Its name starts with `remsoftdev.ai-os-care`. Open PowerShell in that folder `bin`.

Name the folders that hold your worktrees, one per line. Name the parent folder, not each worktree:

```
"<drive>:\work", "<drive>:\worktrees" | ./wsl-care.exe worktrees roots set
```

It answers `accepted` or `refused` with the reason for each. If one is refused, nothing is saved. A new list replaces the old one. At most 8 folders are allowed (`worktrees.maxRoots`).

A folder must exist on a local drive. It cannot be the top of a drive, your Windows profile, or a temporary folder.

### How to use it

Start the report:

```
./wsl-care.exe worktrees scan
```

It can take up to 15 minutes. It prints one line for each folder that you named, and a sum. It saves the report. `./wsl-care.exe status` shows the last one with its age.

The words in the report:

- `idle`: nothing was written in the worktree for 3 days (`worktrees.idleDays`). Files inside build output do not count.
- `orphan`: the repository no longer knows this folder. Its git data is gone.
- `locked`: somebody protected it with `git worktree lock`.
- `kept`: build output that the report does not count as free to remove. The reason stands beside it: for example it was used a short time ago, git tracks a file in it, or it holds a database or a key.
- `reclaimable`: build output that git itself ignores and that can be built again.

To remove a worktree, look into it first. Then use `git worktree remove <folder>` on Windows, in its repository.

Never run `git worktree prune` inside WSL for a repository of Windows. WSL does not see the folders under their Windows names, so git would forget worktrees that still exist.

To stop the reports, run `./wsl-care.exe worktrees roots clear`.

### When something goes wrong

- **You see** `no root configured — choose folders (wsl-care.exe worktrees roots set)`
  - **Why** No folder was named yet.
  - **What to do** Name the parent folders as shown above.
- **You see** `"wsl-care worktrees" is the Windows binary's`
  - **Why** You ran the command inside WSL. Only the Windows program has this report.
  - **What to do** Run `./wsl-care.exe` in PowerShell on Windows.
- **You see** `scan INCOMPLETE`
  - **Why** The time or the number of files was used up. What it did not reach is unknown, and never called idle.
  - **What to do** Name fewer folders, or raise `worktrees.scanMaxSeconds` or `worktrees.scanMaxEntries` with `./wsl-care.exe config set`.
- **You see** `reclaimable: unknown`
  - **Why** The program found no git on Windows that it can use. The reason follows.
  - **What to do** Install Git for Windows, then run the scan again.

## Logs of the program itself

AI OS Care has two parts, and each has its own log. The extension writes into the window **Output** of VS Code. The daemon `wsl-care` writes files in WSL or on the server.

This is not the history of the cleanups. That one is on the page [Logs](#logs-view-history).

### Why you need it

You need these logs when something failed and the message is not enough, or when you report a problem.

### Set it up

Two settings of the daemon decide what its log files hold. Both are on the page **Settings**:

- `logging.minimumLevel`: how much is written. `Information` is the default. `Debug` writes more.
- `logging.retentionDays`: after how many days a file is deleted. The default is 14. With 0 the files stay for ever.

### How to use it

The log of the extension:

- In VS Code open **View**, **Output**.
- Choose `AI OS Care` in the list at the top right of that window.

It writes only errors there, so an empty log is good.

The log files of the daemon. It makes one file for most calls, in a folder for each day. Days and times are in UTC:

- Runs of the timer and of cleanups: `/var/log/wsl-care`
- Calls as your own user, also those of the extension: `~/.local/state/wsl-care/logs`
- The Windows program: the folder `wsl-care` in `%LOCALAPPDATA%`, there `logs`

To see what the system says about the last runs of the timer:

```
journalctl -u wsl-care.service -n 50
```

In a terminal the answer of a command and its messages are two separate streams. The answer goes to stdout, log lines and errors go to stderr. So this file holds only the answer:

```
wsl-care status --json > status.json
```

Add `2> messages.txt` to keep the messages too.

To report a problem, open an issue at [GitHub](https://github.com/oleksandrdubyna88/wsl_care/issues). Send:

- the exact text of the error and what you pressed
- the version of the extension and the answer of `wsl-care --version`
- the answer of `wsl-care doctor`
- the log file of the call that failed

Issues are public. Remove names first: of users, machines, servers, projects, folders and containers. The daemon hides passwords that it recognises in command lines. It can miss one, so read the text before you send it.

### When something goes wrong

- **You see** `AI OS Care` is not in the list of **Output**
  - **Why** The extension did not start in this window, or it is turned off.
  - **What to do** Open the panel of AI OS Care once. If that does not work, look at the page **Extensions** of VS Code.
- **You see** `is not writable` and `continuing with console logging only`
  - **Why** The daemon cannot write into its log folder. Often the folder belongs to another user.
  - **What to do** Only the log is missing. Read the answer of the command as usual. If the folder is in your home, look at its owner and give it back to your user. Do not change the owner of a system folder such as `/var/log/wsl-care`.
- **You see** There is no log file of a day
  - **Why** No call was made, or the file is older than `logging.retentionDays`.
  - **What to do** Raise the number of days. Files that are already deleted do not come back.

## What it never does

AI OS Care removes files and ends programs, so it has strict limits. This article lists them.

Each cleanup in the extension shows first what it would remove, and asks. The timer (the schedule in WSL that starts the daemon) cleans by itself only after the first days, and only when you turned [dry run](#the-timer-only-counts) off. Dry run means that it only counts.

### Why you need it

You should know what can go before you press **Clean**, and what stays in any case.

### How to use it

Never deleted:

- Docker volumes that have a name, and volumes of a container that stays. When a stopped container is removed, its volumes without a name go with it
- images that a container uses
- anything in a folder of an AI agent; the [archive](#archive-of-ai-sessions) moves old sessions, and only into a folder that you chose
- anything in `~/git`

It also never runs `docker system prune`, `docker volume prune`, `git worktree prune` or `wsl --shutdown`.

Before a cleanup:

- You see a list and sizes. A list older than 5 minutes is made again before it counts.
- Cleanups that touch your own data, or that force big downloads, ask a second time. The button is **Clean anyway**.
- Just before it removes something, the daemon looks at it again. What is in use by then stays. So less can go than the list showed.

Rights:

- A cleanup runs as root, the administrator of Linux. The extension has a short fixed list of such calls. It takes nothing for them from the folder that you have open.
- On a server the buttons clean only when the SSH name logs in as root. The timer of the server needs no SSH. Volumes that belong to no container are never removed there.
- On Windows only three things need the administrator: Windows Time, its guard, and a graphics card that is turned off. You see the script first, and Windows asks you.
- A stopped WSL is not started by reading. Only **Start WSL and check** and an installation start it.

Secrets: passwords and keys that the daemon recognises in command lines are shown as `<redacted>`. It can miss one. The files of the log database are not encrypted. They hold names of machines, folders and programs.

What goes to the network:

- The extension sends no usage data. It only connects to your own servers with `ssh`.
- The daemon asks GitHub for new versions and downloads them. `sudo wsl-care update auto off` stops the downloads. To stop the question to GitHub too, set `update.check` to `false` in `/etc/wsl-care/config.json`.
- The daemon reads the time from a web server to check the clock. The default is `https://www.microsoft.com`. An administrator can change or empty `clock.referenceUrl`.

### When something goes wrong

- **You see** `This cleanup also touches your own data or forces downloads. Clean anyway?`
  - **Why** You chose a cleanup that removes, for example, your stopped containers or images that you must download again.
  - **What to do** Read the line for each cleanup. Press **Clean anyway** only when you do not need these things. Otherwise close the question. Nothing happens.
- **You see** Less was removed than the question showed
  - **Why** Something was in use again when the daemon looked the second time.
  - **What to do** Nothing to do. Open the run on the page **Logs** to see what stayed and why.
- **You see** You want a volume without a name to stay
  - **Why** A volume without a name and without a container can be removed when it is old.
  - **What to do** Give the volume a name. Or make it with the label `wsl-care.keep=true`. The daemon leaves such a volume alone.

## Remove AI OS Care

Up to three things of AI OS Care are installed: the tasks in Windows, the daemon in WSL and on each server, and the extension in VS Code. Removing the extension alone does not remove the others. The daemon would go on with its timer.

### Why you need it

Go in this order. The buttons that remove the Windows parts are in the extension, so it goes last.

### Set it up

Before you start:

- Bring back the archived sessions that you still want in your agents. See [restore](#page-archive-look-and-restore). The archive folder itself stays.
- If you share the log database with another PC, press **Stop sharing** on the page **Log database**. The shared folder stays as it is.

### How to use it

First, the Windows parts. Open **Logs**, **Now**, section **Health**. Press **Remove the Windows tasks** and **Remove the Windows Time guard**, if you installed them. For the guard Windows asks for the administrator.

Second, the daemon. In a terminal in WSL, and on each server, run one of these. This one keeps the history, the logs and the settings of the machine:

```
curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- --uninstall
```

This one removes them too. This cannot be undone:

```
curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- --uninstall --purge
```

Add `--dry-run` at the end to see what it would do. Then it changes nothing.

`--purge` removes `/var/lib/wsl-care`, `/var/log/wsl-care` and `/etc/wsl-care`. Both commands leave these:

- your own settings in `~/.config/wsl-care`, and your logs in `~/.local/state/wsl-care`
- the programs `sysstat` and `atop`, and the file `/etc/wsl.conf`
- the folder of your archive

Third, the extension. In VS Code open **Extensions**, find **AI OS Care** and press **Uninstall**.

Last, what is left on Windows. Delete it by hand when you do not need it:

- the folder `wsl-care` in `%LOCALAPPDATA%`: logs, and the log database in `history`
- the folder `wsl-care` in `%APPDATA%`: settings of the Windows program
- the lines that start with `wslCare.` in the user settings of VS Code

If you moved the log database, it is where you moved it. The page **Log database** shows the place, so look before you remove the extension.

### When something goes wrong

- **You see** `a wsl-care run holds the run lock`
  - **Why** A check or a cleanup still works. So the data was not removed.
  - **What to do** Wait until it ends. Then run the same command with `--uninstall --purge` again.
- **You see** `part of wsl-care is already removed; run the same uninstall again`
  - **Why** The removal stopped in the middle. The reason stands above this line.
  - **What to do** Correct the reason and run the same command again. It goes on with the rest.
- **You see** `--purge goes with --uninstall`
  - **Why** `--purge` was given alone.
  - **What to do** Use both words, as in the command above.
- **You see** The panel says `daemon not installed` after the removal
  - **Why** This is right. The extension is still there and finds no daemon.
  - **What to do** Remove the extension too, or install the daemon again on the page [Machines](#machines-install-and-update-the-daemon).

## Ask an AI, or search by an error

This article is for an AI assistant that helps you with AI OS Care. It is also for you, when you search by the text of an error. Each case starts with the exact text from the product.

Press **Copy for an AI** in this article and paste it into your assistant, together with your question. **Copy the whole help for an AI** copies all articles at once.

### Why you need it

An assistant that does not know this product guesses. Some common advice, such as `docker system prune` or `wsl --shutdown`, can cost you data or your open work.

### Set it up

Facts for the assistant. AI OS Care is a VS Code extension on Windows. It shows what the daemon reports. The daemon is the program `wsl-care` inside WSL or on a Linux server. A timer of systemd starts it.

Where things are in WSL and on a server:

- the program: `/opt/wsl-care/bin/wsl-care`
- settings of the user: `~/.config/wsl-care/config.json`
- settings of the machine: `/etc/wsl-care/config.json`
- history: `/var/lib/wsl-care`
- logs: `/var/log/wsl-care` and `~/.local/state/wsl-care/logs`
- units of systemd: `wsl-care.timer`, `wsl-care.service`, `wsl-care-watch.timer`, `wsl-care-watch.service`, `wsl-care-events.service`, `wsl-care-act@.service` for a cleanup from a button, `wsl-care-update.service`, `wsl-care-recover.service`

On Windows:

- the Windows program: `wsl-care.exe` in the folder `bin` of the extension
- its settings: the folder `wsl-care` in `%APPDATA%`
- its logs and the log database: the folder `wsl-care` in `%LOCALAPPDATA%`
- the log of the extension: VS Code, **Output**, `AI OS Care`

These commands clean nothing. Most of them only write a small log file of the call:

- `wsl-care --version`, `wsl-care doctor`, `wsl-care status`, `wsl-care busy`
- `wsl-care config get`, `wsl-care logs`, `wsl-care runs`, `wsl-care runs show <run>`
- `wsl-care preview --all`: can take minutes, because it asks Docker
- `wsl-care archive status`, `archive list`, `archive preview`: as the user, without `sudo`
- `wsl-care update next`: what the automatic update would do

These look harmless, but they write something: `collect`, `watch`, `worktrees scan`, `archive reconcile`, `source renew`.

Ask the user for:

- the exact text of the error, and where it stands: status bar, panel, page or terminal
- which machine it is: this WSL, Windows or a server
- the version of the extension, and the answer of `wsl-care --version`
- what was done just before

### How to use it

Order of the work:

- Find the text of the error in the cases below.
- If WSL is stopped, say so before you run anything in it. Each command through `wsl.exe` starts it. `wsl.exe --list --verbose` only looks.
- Run `wsl-care doctor`. It says what is wrong with the installation. Its exit code is 0 also when it finds a problem, so read the text.
- Run `wsl-care status`, then `wsl-care config get`.
- For a cleanup, run `wsl-care runs --period today` and then `wsl-care runs show <run>`.
- Explain the cause in one or two sentences. Propose one change. Wait for the user's yes.
- After the change run the same reading command again.

What an assistant must not do without the word of the user:

- clean something: `wsl-care act` with `--confirm`, or `wsl-care archive run`
- run `docker system prune`, `docker volume prune` or `docker rm`
- run `wsl --shutdown`, or change `.wslconfig` or `/etc/wsl.conf`
- set `dryRun` to `false`, turn a cleanup on, or change a limit
- delete or move files in a folder of an AI agent, in `~/git` or in Claude's temporary folder
- run `git worktree prune`; inside WSL never for a repository of Windows
- install, update or remove the daemon, or use `--purge`
- restore with `--accept-unverified`
- run `source renew`, `store move`, `store merge` or `store discard`
- accept a new or changed host key of a server
- end a run that hangs

Two more rules. When it is not known how a cleanup ended, do not start it again. Look at `wsl-care runs` first. And do not put names of users, machines, servers or projects into a public issue.

### When something goes wrong

- **You see** `WSL stopped`
  - **Why** The distribution does not run, or WSL did not say that it runs. The extension never starts it by itself.
  - **What to do** Look with `wsl.exe --list --verbose` on Windows. `Stopped` confirms it. If the user wants it to run, press **Start WSL and check** in the panel.
- **You see** `WSL not found`
  - **Why** Windows has no working `wsl.exe`, or the extension cannot find it.
  - **What to do** Run `wsl.exe --status` on Windows. If Windows does not know the command, WSL is not installed. Install it with the user, then press **Refresh**.
- **You see** `Windows + WSL only`
  - **Why** The extension runs on a system that is not Windows. It works only on Windows.
  - **What to do** Look which system VS Code itself runs on. On Linux or a Mac there is nothing to repair. On a Linux server use the commands of `wsl-care` in a terminal instead.
- **You see** `distribution refused` and `Check the wslCare.distro setting.`, or `no default distribution`
  - **Why** The setting `wslCare.distro` names a distribution that WSL does not list, the name has a sign that is not allowed, or it is empty and WSL has no default.
  - **What to do** Run `wsl.exe --list --verbose`. Put the name of the right distribution from that list into `wslCare.distro`.
- **You see** `needs WSL 2`
  - **Why** The distribution uses WSL 1. The daemon needs WSL 2.
  - **What to do** Run `wsl.exe --list --verbose`. The column VERSION shows 1. Changing it takes time and needs a backup, so ask the user before `wsl.exe --set-version <name> 2`.
- **You see** `runs as uid 0`
  - **Why** The default user of the distribution is root. The extension reads only as a normal user.
  - **What to do** Run `whoami` in the distribution. If it answers `root`, set a default user: `wsl.exe --manage <distribution> --set-default-user <user>`, with the name that the message gives. Then the distribution must restart. Ask first, because it ends open work.
- **You see** `timed out` and `The daemon did not answer within`
  - **Why** The machine is very busy, or Docker or a disk does not answer.
  - **What to do** Run `wsl-care busy`, then `wsl-care status`. When it is `busy`, wait. When only Docker is slow, look at `docker info`. If the machine is always slow, raise the setting under `wslCare.timeouts` that belongs to the call.
- **You see** `daemon not installed`
  - **Why** There is no `wsl-care` in this distribution.
  - **What to do** Run `ls /opt/wsl-care/bin`. If the file is missing, open [Machines](#machines-install-and-update-the-daemon) and press **Install** with the user.
- **You see** `daemon too old`, or `this extension needs`, or `needs a newer extension`
  - **Why** The extension and the daemon do not fit together: one of them is too old.
  - **What to do** Run `wsl-care --version` and `wsl-care update next`. The second one says which version it would install, or why none. When the daemon is too old, press **Update** on the page [Machines](#machines-install-and-update-the-daemon). When the extension is too old, update it in VS Code, on the page **Extensions**.
- **You see** `unsupported distro`
  - **Why** The daemon needs Ubuntu 24.04 or newer.
  - **What to do** Run `cat /etc/os-release`. With an older version the daemon cannot run there. The way is a newer distribution.
- **You see** `needs root: an update replaces the installed program and its units`
  - **Why** `wsl-care update run` was started without `sudo`.
  - **What to do** Run `wsl-care update next` to see what would be installed. Then, with a yes, `sudo wsl-care update run`.
- **You see** `The newest timer run was a dry run: it cleaned nothing.`
  - **Why** The timer only counts for 7 days after its first run. After that the setting `dryRun` keeps it so.
  - **What to do** Run `wsl-care config get dryRun`. If it is `true` and the user wants the timer to clean, choose **Clean** for the timer on the page **Settings**. On a server it is a line in `/etc/wsl-care/config.json`. See [dry run](#the-timer-only-counts).
- **You see** `a run is in flight`, or `Another run holds the daemon; nothing was written.`
  - **Why** A check or a cleanup works now. Only one can run at a time.
  - **What to do** Run `wsl-care status`. The line about the running run says what it is. Wait until it ends.
- **You see** `a run is wedged`, or `the daemon cannot stop it from here`
  - **Why** A run hangs, or its process cannot be checked. It blocks the others.
  - **What to do** Run `wsl-care status`. It names the run and the reason. The panel shows the button **Stop** in the place of **Clean…**, and the message below names the run. Press it only with a yes. When the daemon cannot stop it, it was mostly started by hand in a terminal. Look at it with `ps -fp <pid>` before anything is ended. See [a cleanup hangs](#a-cleanup-does-not-finish).
- **You see** `state unknown — no answer that it ended within`
  - **Why** The extension stopped following the run. The run can still work.
  - **What to do** Run `wsl-care runs show <run>`. `running` means wait. If it is done, the answer shows the result. Do not start the cleanup again before you know.
- **You see** `needs systemd`
  - **Why** The distribution works without systemd. A cleanup runs as a unit of systemd and there is no other way.
  - **What to do** Run `ps -p 1 -o comm=`. If the answer is not `systemd`, `/etc/wsl.conf` needs `systemd=true` under `[boot]`, and the distribution must restart. Ask first.
- **You see** `too many containers for a quick preview`
  - **Why** The preview took too long, and more than 100 containers were running.
  - **What to do** Run `wsl-care preview --all` in a terminal and see how long it takes. Then raise `wslCare.timeouts.previewSeconds` above that time.
- **You see** `Nothing is cleaned, whatever the switches say, because a settings file has an error.`, `the daemon runs observe-only`, or `observe-only`
  - **Why** A settings file is broken. To be safe, the daemon only looks and cleans nothing.
  - **What to do** Run `wsl-care config get`. It names the file and the error, mostly with the line. Correct that line. When the file cannot be read, look at its rights. See [settings are ignored](#a-setting-has-no-effect).
- **You see** `Only an administrator changes it, in /etc/wsl-care/config.json.`
  - **Why** This setting belongs to the machine, not to the user.
  - **What to do** Run `wsl-care config get <key>` to see the value and where it comes from. Show the user the line for `/etc/wsl-care/config.json`. Editing that file needs `sudo`.
- **You see** `The daemon does not follow this value:`
  - **Why** The value is saved, but the daemon uses another one. For some settings a user may only choose the safer direction.
  - **What to do** Run `wsl-care config get <key>`. It shows the value that counts. The reason stands after the message. An administrator can set it for the machine.
- **You see** `It is not known if the last change was saved. Read the settings again before the next change.`
  - **Why** The daemon did not answer after the change.
  - **What to do** Press **Read again** on the page **Settings**, or run `wsl-care config get <key>`. Change it again only if the old value is still there.
- **You see** `the host key CHANGED: do not connect before you know why`
  - **Why** The server shows another identity than before. It was installed again, or someone stands between.
  - **What to do** Run `ssh -G <alias>` to see the real address and port, then `ssh-keygen -F <address>` to see the key that this PC knows. When the port is not 22, it is `ssh-keygen -F "[<address>]:<port>"`. Ask the user if the server was installed again, and compare the new key with the provider. Never remove the old key without that.
- **You see** `the host key is not known: connect one time in a terminal and check the key`
  - **Why** This PC has no key of this server that it trusts.
  - **What to do** The user connects one time with `ssh <alias>` in a Windows terminal, compares the key with the one of the provider, and accepts it.
- **You see** `authentication failed: check the alias and the key; polling can not ask for a password`
  - **Why** The key is missing, or it needs a passphrase. The extension cannot type one.
  - **What to do** Run `ssh -o BatchMode=yes <alias> true` in a Windows terminal. If it fails, add the key to the server, or load it into the SSH agent of Windows.
- **You see** `the server can not be reached`, or `the name is not known: check the alias in your SSH configuration`
  - **Why** The server is off, the network is not there, or the name is wrong.
  - **What to do** Run `ssh -G <alias>`. It shows the address and the port and does not connect. Correct them in the SSH configuration, or start the VPN or the server.
- **You see** `the account may not clean`
  - **Why** The SSH name logs in as a normal user. Cleaning a server needs root.
  - **What to do** Run `ssh <alias> id -u`. Only the answer `0` can clean. Reading works without it. To clean, use a `Host` name that logs in as root.
- **You see** `The last copy did not work:`
  - **Why** The shared folder could not be written. Nothing is lost: the runs stay on this PC.
  - **What to do** Read the reason on the page **Log database**. Open the folder in the Windows Explorer. When it opens, press **Try again**.
- **You see** `it is a copy of it, and is not collected`
  - **Why** Two machines have the same id, because one was made as a copy of the other.
  - **What to do** Look at the page **Log database** to see both names. Press **Give it a new id…** for the copy, or run `sudo wsl-care source renew` there. Ask first which one is the copy.
- **You see** `The database was not moved:`
  - **Why** The new folder does not fit. The reason follows, for example that a cloud program copies it.
  - **What to do** Run `./wsl-care.exe store status` in the folder `bin` of the extension. It shows where the database is now. The old one still works. Choose a folder on a local drive that no cloud program copies.
- **You see** `the database of collected runs is in use by another window; nothing was stored, try again`
  - **Why** Another VS Code window writes into the database.
  - **What to do** Nothing is lost. Wait a minute. It is collected again by itself. If it stays, close the other windows of VS Code.
- **You see** The button **Start Windows Time** in the panel, or `the Windows Time service is not running`
  - **Why** The Windows service that sets the clock does not run, Windows does not start it automatically, or the clock of Windows is already wrong.
  - **What to do** Run `Get-Service w32time | Select-Object Status, StartType` in PowerShell. With `Stopped` or `Manual`, or when the clock is wrong, press **Start Windows Time**. Windows asks for the administrator. See [Windows Time](#windows-time).
- **You see** `installed, but not as the current settings would install it`
  - **Why** The guard of Windows Time is there, but it is from another version, or a setting was changed.
  - **What to do** Read the line of the guard in **Logs**, **Now**, section **Health**. Press **Install the Windows Time guard** again.
- **You see** `GPU off` in the status bar
  - **Why** Windows reports that a graphics card does not work. Programs such as Ollama then use the processor or do not start.
  - **What to do** Run `Get-PnpDevice -Class Display` in PowerShell and read the alert in the panel. With code 22 the card is turned off: press **Enable** with the name of the card. With code 43 restart Windows first, then look at the driver. See [graphics card](#graphics-card-is-off).
- **You see** `GPU state could not be checked:`, or `GPU ?` in the status bar
  - **Why** The question to Windows failed or took too long. It does not mean that the card is broken.
  - **What to do** Press **Refresh**. If it stays, run `Get-PnpDevice -Class Display`. If that is slow, raise `wslCare.timeouts.gpuQuerySeconds`.
- **You see** `installed, but disabled in Task Scheduler — install again to enable it`
  - **Why** Somebody turned the Windows task off.
  - **What to do** Run `Get-ScheduledTask -TaskPath "*wsl-care*"` in PowerShell. `Disabled` confirms it. Ask if that was on purpose. If not, install the task again in section **Health**.
- **You see** `refused — it ran elevated, which it never may (exit 81)`
  - **Why** The Windows task was started with the rights of the administrator. It works only as the normal user.
  - **What to do** Run `Get-ScheduledTask -TaskPath "*wsl-care*"` to see the tasks. Press **Remove the Windows tasks** and install them again from the extension.
- **You see** `Archive: unavailable`, or `That folder cannot hold the archive`
  - **Why** `unavailable`: the extension got no usable answer from the daemon, and the reason follows, for example `WSL stopped`. The other text: the chosen folder breaks a rule.
  - **What to do** For `unavailable`, look for the reason in this article. For a folder, run `wsl-care archive check-base <folder>` as the user. It says `accepted` or the rule that fails. Correct the folder, or choose another one. See [Archive](#archive-of-ai-sessions).
- **You see** `archive run runs as the user whose sessions the archive moves, not as uid 0`, exit code 81
  - **Why** The command was started with `sudo`.
  - **What to do** Nothing was touched. Look with `wsl-care archive status`, without `sudo`. The archive itself moves files: ask the person before you run it, also without `sudo`.
- **You see** Exit code 75, 76 or 78
  - **Why** 75: another run works now. 76: a run hangs. 78: a settings file has an error, so the daemon cleans nothing.
  - **What to do** Run `wsl-care status`. With 75 wait and try later. With 76 see [a cleanup hangs](#a-cleanup-does-not-finish). With 78 run `wsl-care config get` and correct the line that it names.
- **You see** Exit code 77, 81 or 83
  - **Why** 77: needs `sudo`. 81: must run without `sudo`. 83: the answer of `wsl-care busy`, the machine is busy.
  - **What to do** Run `id -u` to see who you are: `0` is root. For 83 wait and ask again. See [the commands](#commands-of-wsl-care).
- **You see** `WSL failed`, or `wsl.exe failed:`
  - **Why** `wsl.exe` itself ended with an error or did not answer.
  - **What to do** Read the text after the colon. Run `wsl.exe --list --verbose` in a Windows terminal. If that fails too, the problem is in WSL and not in this product. Restarting Windows often helps; `wsl --shutdown` ends all open work, so ask first.
- **You see** `server not read`, or `was not read:`
  - **Why** The extension got no figures from a server. The reason stands after the colon.
  - **What to do** Look for that reason in this article, for example `the host key is not known` or `the server can not be reached`. With `the wsl-care daemon is not installed`, open [Machines](#machines-install-and-update-the-daemon).
- **You see** `needs root`, with `WSL could not run the daemon as root in this distribution, so cleanups are unavailable:`
  - **Why** A cleanup runs as root, and WSL did not start it. Figures still work.
  - **What to do** Run `wsl.exe -d <distribution> -u root -- id -u` in a Windows terminal. `0` is right. If it fails, read its text: the cause is in WSL or in `/etc/wsl.conf`.
- **You see** `did not start`, with `The cleanup's unit would not start; nothing runs, and its request was removed.`
  - **Why** systemd refused to start the service of the cleanup. Nothing was cleaned.
  - **What to do** Run `systemctl status "wsl-care-act@*"` and `journalctl -n 50`. If files of the service are missing, [install the daemon again](#machines-install-and-update-the-daemon) with the user.
- **You see** `preview again`, `preview unreadable`, or `The preview kept expiring before it was confirmed; nothing was started.`
  - **Why** The list that was shown is too old, belongs to another distribution, or could not be read. Nothing was started.
  - **What to do** Press the button again and confirm within 5 minutes.
- **You see** `a cleanup call is in flight`, or `too many requests`
  - **Why** An earlier press of a button still waits for its answer, or the daemon holds as many requests as it accepts.
  - **What to do** Wait a minute and look at the panel. Run `wsl-care status` to see what works now.
- **You see** `state unknown — the record could not be read`
  - **Why** The run ended or still works, but its result could not be read.
  - **What to do** Run `wsl-care runs show <run>` with the number from the message. Do not start the cleanup again before you know.
- **You see** `an action failed`
  - **Why** At least one part of a cleanup failed. The others worked, failed or were left out.
  - **What to do** Run `wsl-care runs show <run>`. It shows why, and mostly the command that failed with its text. Often Docker was stopped in the middle.
- **You see** `state unreadable`, or `records unreadable`, exit codes 79 and 4
  - **Why** The files of the daemon in `/var/lib/wsl-care` are damaged or cannot be read.
  - **What to do** Run `wsl-care doctor` and `ls -la /var/lib/wsl-care`. Look at free space with `df -h /`. Do not delete these files: they are the history.
- **You see** `unreadable answer`, `refused by the daemon`, or `daemon defect`
  - **Why** The daemon answered with something that the extension does not understand, or it had an error of its own.
  - **What to do** Run `wsl-care --version` and `wsl-care doctor`. Update the daemon and the extension. If it stays, collect the text for a report, see [the logs](#logs-of-the-program-itself).
- **You see** `low space` after the letter of a drive, in the status bar
  - **Why** A Windows drive is below its critical limit.
  - **What to do** Run `Get-Volume` in PowerShell. Look for big files with the user. A cleanup in WSL alone does not make the drive emptier, see [disk](#disk-space).
- **You see** `ended at its deadline — its whole tree was ended (exit 84)`
  - **Why** A Windows task worked longer than it may.
  - **What to do** Once is not a problem. If it happens again, check that the archive folder can be reached. See [Windows tasks](#windows-tasks-watch-and-archive).
