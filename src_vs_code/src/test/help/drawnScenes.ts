import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { barView, withGpuMark, withMark, type BarView } from '../../statusBar/statusBarModel';
import { installPrompt } from '../../install/installFlow';
import { secondModal } from '../../cleanup/modalText';
import { drawnFrame, escaped, question, type Scene } from './stage';
import { memoryOf, NEWEST, statusOutcome } from './world';

/** What is not a page of the extension: terminals, the status bar, a notification, VS Code's own windows. The texts are invented; their form is the program's own. */

export function terminal(text: string, title = 'user@pc: ~'): string {
  const lines = escaped(text).split('\n').map((line) => (/^(?:\$|PS&gt;) /.test(line) ? `<i>${line}</i>` : line));

  return `<div class="cap" style="margin-top:0">${escaped(title)}</div><pre class="terminal">${lines.join('\n')}</pre>`;
}

function shell(name: string, text: string, width: number, title?: string): Scene {
  return { name, width, frames: [drawnFrame(terminal(text, title))] };
}

const COLOURS: Readonly<Record<BarView['level'], string>> = { none: '#181818', warn: '#7a6400', critical: '#c72e0f' };

function bar(caption: string, view: BarView): string {
  return `<div class="cap">${escaped(caption)}</div><div class="bar"><span>main</span><span>0 errors</span><span style="background:${COLOURS[view.level]};color:#fff">${escaped(view.text)}</span></div>`;
}

const CALM = barView(statusOutcome({ ...memoryOf(59, 0), verdicts: [] }));

const BARS = [
  bar('All is normal', CALM),
  bar('A warning: much swap is used', barView(statusOutcome())),
  bar('WSL is stopped', barView({ kind: 'stopped', distro: 'Ubuntu' } as never)),
  bar('A graphics card is off', withGpuMark(CALM, { text: ' · GPU off', level: 'critical', lines: [] })),
  bar('A server is critical', withMark(CALM, { text: ' · web: critical', level: 'critical', lines: [] })),
].join('');

export function toast(text: string, buttons: readonly string[]): string {
  return `<div class="toast">${escaped(text)}<div>${buttons.map((label, i) => `<span class="fake${i === 0 ? ' main' : ''}">${escaped(label)}</span>`).join('')}</div></div>`;
}

/** A version from before the daemon could update itself. */
export const OLD_VERSION = '0.8.0';

export const INSTALL_TERMINAL = drawnFrame(terminal([
  '$ ssh build', `wsl-care-install: release daemon-v${NEWEST}, linux-x64: wsl-care-${NEWEST}-linux-x64.tar.gz`, 'wsl-care-install: checksum ok: 0123456789ab… (integrity: the bytes arrived as published)', 'wsl-care-install: sysstat and atop: already installed',
  'wsl-care-install: recording the first full run (/opt/wsl-care/bin/wsl-care collect: it measures and records, it never cleans); …', 'wsl-care-install: first full run recorded', 'wsl-care-install: verified: sar, atop, wsl-care.timer, wsl-care-watch.timer, wsl-care-events.service, doctor healthy', `wsl-care-install: installed wsl-care ${NEWEST} (linux-x64). Status: wsl-care status · health: wsl-care doctor ·`,
].join('\n'), 'AI OS Care: build'), 3200);

export function installAsked(): string {
  const { message, detail, confirm } = installPrompt([{ name: 'web', version: OLD_VERSION, target: NEWEST, wsl: false, added: false }, { name: 'build', version: undefined, target: NEWEST, wsl: false, added: false }] as never);

  return question(message, detail, [confirm, 'Cancel']);
}

function sure(): string {
  const second = secondModal(['A6Unused', 'A8'] as never);
  if (second === undefined) {
    throw new Error('no second question');
  }

  return `<div style="height:300px"></div>${question(second.message, second.detail, [second.confirm, 'Cancel'])}`;
}

const MANIFEST = JSON.parse(readFileSync(resolve(__dirname, '../../../package.json'), 'utf8')) as { readonly contributes: { readonly configuration: { readonly properties: Readonly<Record<string, { readonly markdownDescription?: string; readonly description?: string }>> } } };

/** The first sentences of the setting's own text. */
function about(name: string): string {
  const { markdownDescription, description } = MANIFEST.contributes.configuration.properties[name] ?? {};

  return String(markdownDescription ?? description).split('. ').slice(0, 2).join('. ').replaceAll('`', '').replace(/\.?$/, '.');
}

function setting(name: string, about: string, value: string): string {
  return `<p style="margin:14px 0 2px"><b>${escaped(name)}</b></p><p style="margin:0 0 6px;color:#9d9d9d">${escaped(about)}</p>${value}`;
}

const box = (text: string): string => `<div style="display:inline-block;background:#313131;border:1px solid #3c3c3c;padding:4px 10px;min-width:220px">${escaped(text)}</div>`;
const SERVERS = ['web', 'build'].map((name) => `<div style="background:#2a2d2e;padding:4px 10px;margin:2px 0;width:320px">${name}</div>`).join('') + '<span class="fake main" style="display:inline-block;margin-top:6px">Add Item</span>';
const HEAD = '<div style="background:#313131;border:1px solid #0078d4;padding:6px 10px;margin-bottom:12px">wslCare</div><div class="cap">User · Extensions · AI OS Care</div>';

export const SSH_SETTING = `${setting('Wsl Care: Ssh Hosts', about('wslCare.sshHosts'), SERVERS)}`;

const SETTINGS = HEAD + [
  setting('Wsl Care: Distro', about('wslCare.distro'), box('\u00a0')), SSH_SETTING,
  setting('Wsl Care: Refresh Seconds', about('wslCare.refreshSeconds'), box('120')), setting('Wsl Care: Help Language', about('wslCare.helpLanguage'), box('auto')),
].join('');

const STATUS = `$ wsl-care status
wsl-care status (wsl), sampled 2027-01-15 09:12:00Z in 21 ms
memory: 9.9 GiB available of 24.0 GiB (41.3 %); page cache 6.2 GiB; anon 12.4 GiB (inactive 5.2 GiB); swap 5.1 GiB of 12.0 GiB
disk /: 155.0 GiB used of 250.0 GiB (62.0 %)
processes: 148 counted, 9 in containers; top: dotnet 4120 3.40 GiB, claude 2210 1.60 GiB, node 1804 1.20 GiB
containers: 3, 1.20 GiB anon+shmem (1.40 GiB memory.current)
unattributed: 0.60 GiB
host: 21.4 GiB available of 63.8 GiB
docker stats: from run 20270115T090000Z-3120, 720 s old
windows clock: from run 20270115T090000Z-3120, 720 s old
…
verdicts: 5 warn (memory.swap, journal.size, systemd.failedUnits, disk.volumeFree, disk.vhdxGap), 42 ok
running: none
last cleanup: run 20270115T070000Z-2911 (manual), 2 removed, freed 3.17 GiB
container starts, last 24 h: 34 (21 Testcontainers)`;

const AGENTS = `$ wsl-care agents list
wsl-care agents (wsl) — sizes: the full run 20270115T090000Z-3120, 0.2 h ago
  Claude Code            2140.6 MiB  sessions    148  by binary+folder  2.1.300
  Codex                  5312.0 MiB  sessions    402  by binary+folder
  Gemini CLI               88.4 MiB  sessions     23  by folder
  GitHub Copilot CLI        0.4 MiB  sessions      —  by folder
8 more catalogue agent(s) not found here`;

const BUSY = `$ wsl-care busy
calm: PSI some avg60 cpu 3.4, io 0.6, memory 0; load 2.1
$ echo $?
0

$ wsl-care busy
busy: PSI some avg60 cpu 38.2, io 2.1, memory 0; load 21.4 — cpu avg60 38.2 > 20 (thresholds.cpuPressureWarnPercent)
$ echo $?
83`;

const WORKTREES = `PS> ./wsl-care.exe worktrees scan
D:\\work\\shop-wt: 14 folders - 12 worktrees (1 locked), 1 orphans, 0 made elsewhere, 1 main clones, 0 not git; 5 idle over 3 days; build output 29 folders 21.7 GiB (0 kept whole); 0 unknown
scan complete in 42.6 s; reclaimable: 16.9 GiB (24 in worktrees, 2 in orphans, git-confirmed); kept: its folder was written to within worktrees.idleDays (3)`;

const TEMP = `PS> & $care tasks preview cleanup
tasks preview cleanup: C:\\Users\\user\\AppData\\Local\\Temp; cutoff 2027-01-08T09:12:00Z (temp.olderThanDays 7); eligible 212, would be eligible if allowed 31, young 64, excluded 9, unknown 0, changed 0, not allowed 31, deferred 0; 1842300416 logical bytes
dry run (A23's own week): yes - the dry-run week has not started: the first timer or task run starts it
pass: started (unknown), 0 of 316 names decided, 0 completed; the next run starts after (unknown)
eligible coai-*: 148 (1204112384 bytes), showing 3:
    C:\\Users\\user\\AppData\\Local\\Temp\\coai-1a2b
    C:\\Users\\user\\AppData\\Local\\Temp\\coai-3c4d
    C:\\Users\\user\\AppData\\Local\\Temp\\coai-5e6f
    ... and 145 more
eligible git-commit-*: 64 (638188032 bytes), showing 1:
    C:\\Users\\user\\AppData\\Local\\Temp\\git-commit-7a8b
    ... and 63 more
…`;

const REMOVAL = `$ curl -fsSL https://raw.githubusercontent.com/oleksandrdubyna88/wsl_care/main/install.sh | sudo sh -s -- --uninstall
wsl-care-install: uninstalling wsl-care
wsl-care-install: kept: /var/lib/wsl-care (history, run details, container starts), /var/log/wsl-care (run logs),
wsl-care-install:       /etc/wsl-care (machine configuration) — --uninstall --purge removes them
wsl-care-install: never removed: sysstat and atop (other tools may use them), /etc/wsl.conf, every user's ~/.config/wsl-care
wsl-care-install: uninstalled`;

const OUTPUT = `<div style="display:flex;gap:18px;font-size:11px;color:#9d9d9d;border-bottom:1px solid #3a3a3a;padding-bottom:8px;margin-bottom:10px"><span>PROBLEMS</span><span style="color:#fff;border-bottom:1px solid #0078d4">OUTPUT</span><span>TERMINAL</span><span style="margin-left:auto;background:#313131;border:1px solid #3c3c3c;padding:3px 26px 3px 10px;color:#fff;font-size:12px" class="lit">AI OS Care</span></div><pre class="terminal">${escaped(`2027-01-15 10:02:11.204 [error] web: it did not answer within 20 s (wslCare.timeouts.serverStatusSeconds)
2027-01-15 10:07:12.018 [error] Windows tasks: the sweep of a stale pending record failed: Error: the file is in use`)}</pre>`;

export const DRAWN_SCENES: readonly Scene[] = [
  { name: 'status-bar', width: 620, frames: [drawnFrame(BARS)] },
  { name: 'safety', width: 620, frames: [drawnFrame(sure())] },
  { name: 'settings-vscode', width: 660, frames: [drawnFrame(SETTINGS)] },
  { name: 'program-logs', width: 860, frames: [drawnFrame(OUTPUT)] },
  shell('terminal', STATUS, 980), shell('ai-agents', AGENTS, 800), shell('busy', BUSY, 620), shell('worktrees', WORKTREES, 860, 'PowerShell'), shell('windows-temp', TEMP, 900, 'PowerShell'), shell('uninstall', REMOVAL, 940),
];

