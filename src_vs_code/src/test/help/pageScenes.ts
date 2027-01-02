import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import type { ArchiveControls, GuardView, PanelView } from '../../panel/view';
import type { ArchivePageView } from '../../archivePage/archiveView';
import { buildArchiveView, monthKey } from '../../archivePage/archiveViewModel';
import type { LogPageView } from '../../logPage/logPageView';
import { buildMachinesView, NOTHING, type MachineFacts, type MachinesState } from '../../machinesPage/machinesViewModel';
import { buildPanelView } from '../../panel/viewModel';
import type { EffectiveConfig, Entry } from '../../settingsPage/effectiveConfig';
import type { WslcView } from '../../cleanup/wslcView';
import { buildSettingsView, type SettingsState } from '../../settingsPage/settingsViewModel';
import { TASKS_LABELS, type WindowsTasksView } from '../../windowsTasks/tasksView';
import { askedFolders, folders } from './buildScenes';
import { askedContainers, containers, listOfContainers } from './containerScenes';
import { INSTALL_TERMINAL, installAsked, OLD_VERSION, toast } from './drawnScenes';
import { CONTROLS, machinePost, NO_GPU, SIDE_FRAMES } from './sideScenes';
import { pageFrame, tabHead, type Frame, type Scene, type Show } from './stage';
import { key, NEWEST, snapshot, statusOf } from './world';

// ---- Logs, Now ----

const GUARD: GuardView = { line: 'Windows Time guard: installed — last run 2027-01-15 08:58: the Windows Time service runs and the clock was resynchronised', level: 'ok', buttons: [{ id: 'removeWindowsTimeGuard', label: 'Remove the Windows Time guard', enabled: true }], engine: '' };

const TASKS: WindowsTasksView = {
  copy: { line: `Windows daemon copy: ${NEWEST} (0123456789ab) staged`, level: 'ok' },
  tasks: [{ id: 'watch', line: 'Windows watch task: installed, last run 2027-01-15 10:10: succeeded', level: 'ok' }, { id: 'archive', line: 'Windows archive task: not installed', level: 'none' }],
  dry: 'Windows tasks, dry run: yes - the first 7 days run dry: until 2027-01-20 08:00Z', buttons: Object.entries(TASKS_LABELS).map(([id, label]) => ({ id: id as keyof typeof TASKS_LABELS, label, enabled: true })),
};

const ARCHIVE: ArchiveControls = {
  line: 'Archive folder: /srv/archive/sessions', level: 'ok', previewNote: '', reading: '', lock: 'No archive run in progress', lastRun: 'Last archive run: done — 12 copied, 9 removed, 0.3 GB, 2027-01-15 05:00',
  agents: [
    { name: 'Claude Code', due: '18 sessions · 36 files · 0.4 GB older than 14 d', retention: 'its own cleanup deletes after 30 d', badge: '' },
    { name: 'Codex', due: '31 sessions · 31 files · 0.9 GB older than 14 d', retention: 'no deletion of its own known', badge: '' },
  ],
  buttons: [{ id: 'chooseArchiveFolder', label: 'Choose archive folder…', enabled: true }, { id: 'stopArchiving', label: 'Stop archiving', enabled: true }, { id: 'archiveNow', label: 'Archive now…', enabled: true }, { id: 'openArchive', label: 'Open archive…', enabled: true }],
};

const SECTIONS = ['memory', 'topHolders', 'swap', 'disk', 'folders', 'containers', 'containerStarts', 'cleanup', 'health', 'aiAgents', 'lastCleanup'] as const;

const NOW_VIEW: PanelView = buildPanelView(snapshot(), CONTROLS, GUARD, ARCHIVE, NO_GPU, undefined, { line: `Windows daemon: ${NEWEST} — the build this extension carries`, level: 'none' }, TASKS);

/** Only these sections of Logs > Now, and only `rows` of them when they are named. */
function now(name: string, shown: readonly (typeof SECTIONS)[number][], { rows, ...show }: Show & { readonly rows?: readonly string[] } = {}, width = 900): Scene {
  const sections = NOW_VIEW.sections.map((s) => ({ ...s, rows: s.rows.filter((row) => rows === undefined || rows.includes(row.id)) }));
  const without = [...SECTIONS.filter((id) => !shown.includes(id)).map((id) => `section[data-section="${id}"]`), ...(show.without ?? [])];

  return { name, width, frames: [pageFrame('logs', [machinePost('wsl', 'now'), { type: 'view', view: { ...NOW_VIEW, sections } }], { head: tabHead('AI OS Care — Logs'), ...show, without })] };
}

// ---- Machines ----

const DOCTOR = { healthy: true, checks: [{ id: 'lastRun', state: 'ok', detail: '20270115T090000Z-3120: completed, 0.2 h ago' }] };

function facts(name: string, text: string, version: string | undefined): MachineFacts {
  const old = version === undefined || version === NEWEST ? {} : { capabilities: [] };

  return { key: key(text), name, known: true, version, status: version === undefined ? undefined : statusOf(version, old), failure: version === undefined ? 'the wsl-care daemon is not installed' : undefined, machine: text };
}

function machines(web: string, build: string | undefined, state: Partial<MachinesState> = {}, wsl = NEWEST): unknown {
  const all = [facts('This WSL (Ubuntu)', 'wsl', wsl), facts('web', 'ssh:web', web), facts('build', 'ssh:build', build)];
  const checked = new Map(all.filter(({ version }) => version !== undefined).map((machine) => [machine.key, { body: DOCTOR }]));

  return { type: 'machines', view: buildMachinesView(all, { ...NOTHING, checked, ...state }) };
}

const MACHINES_HEAD = tabHead('AI OS Care — Machines');

function machinesFrame(post: unknown, show: Show = {}, ms?: number): Frame {
  return pageFrame('machines', [post], { head: MACHINES_HEAD, ...show }, ms);
}

// ---- Log database ----

const ROWS: LogPageView['rows'] = [
  { key: key('wsl') as never, name: 'This WSL (Ubuntu)', collected: '4 min ago', runs: '512', state: 'works', level: 'ok', action: '', source: 'a' as never },
  { key: 'windows' as never, name: 'Windows', collected: '4 min ago', runs: '96', state: 'works', level: 'ok', action: '', source: 'b' as never },
  { key: key('ssh:web') as never, name: 'web', collected: '12 min ago', runs: '348', state: 'works', level: 'ok', action: '', source: 'c' as never },
  { key: key('ssh:build') as never, name: 'build', collected: 'never', runs: '0', state: 'its runs are collected soon', level: 'ok', action: '', source: '' },
];
const HOURS = [{ hours: 0, label: 'Only by the button', chosen: false }, { hours: 6, label: 'Every 6 hours', chosen: false }, { hours: 24, label: 'Once a day', chosen: true }];
const OFF: LogPageView['share'] = { line: 'No folder is chosen. Several PCs can keep one database together in a folder, for example on a NAS.', level: 'unknown', place: '', on: false, copying: false, copy: 'Copy now', hours: HOURS, schedule: '' };
const ON: LogPageView['share'] = { ...OFF, line: 'Copied 1 min ago. 2 PCs in it.', level: 'none', place: '\\\\nas\\shared\\wsl-care', on: true };

function logDatabase(share: LogPageView['share'], others: LogPageView['others'] = []): unknown {
  const pc = { line: '18.4 MB, 956 runs, since 2026-10-18', level: 'none' as const, place: 'C:\\Users\\user\\AppData\\Local\\wsl-care\\history\\history.db', readable: true, old: '' };

  return { type: 'logDatabase', view: { pc, share, rows: ROWS, others, busy: share.copying ? 'Copying now…' : '', free: !share.copying, reading: false, notice: '', noticeLevel: 'none' } satisfies LogPageView };
}

function logFrame(post: unknown, ms?: number): Frame {
  return pageFrame('logDatabase', [post], { head: tabHead('AI OS Care — Log database') }, ms);
}

// ---- Settings ----

const CONTRACT = JSON.parse(readFileSync(resolve(__dirname, '../../../../contracts/config-keys.json'), 'utf8')) as { readonly keys: readonly { readonly name: string; readonly default: Entry['value'] }[] };

function config(own: Readonly<Record<string, Entry['value']>> = {}, errors: readonly string[] = []): EffectiveConfig {
  return { distro: 'Ubuntu', errors, observeOnly: errors.length > 0, entries: new Map(CONTRACT.keys.map(({ name, default: value }) => [name, name in own ? { value: own[name] ?? value, layer: 'user', notice: '' } : { value, layer: 'default', notice: '' }])) };
}

const SETTINGS: SettingsState = { generation: 1, server: undefined, config: config(), reading: false, busy: false, forbidden: false, unknown: false, notice: '', noticeLevel: 'none', skips: undefined };

function settings(state: Partial<SettingsState>, show: Show = {}, ms?: number, old = folders(), wslc?: WslcView): Frame {
  return pageFrame('settings', [{ type: 'settings', view: buildSettingsView({ ...SETTINGS, ...state }, old, wslc) }], { head: tabHead('AI OS Care — Settings'), ...show }, ms);
}

const only = (...kept: readonly string[]): readonly string[] => ['updates', 'cleaning', 'limits', 'warnings', 'all'].filter((id) => !kept.includes(id)).map((id) => `section[data-section="${id}"]`);
/** A long list is cut after its first rows. */
const FEW = 'section[data-section="cleaning"] tr[data-row]:nth-child(n+7), td[data-folders]';

/** Only the switch, the age and the size of the old build folders, and what stands below them. */
const ROWS_OF_FOLDERS = [...only('cleaning'), 'section[data-section="cleaning"] tr[data-row]:not([data-row="auto.A24"]):not([data-row^="buildOutput."])'];

function oldFolders(show: Show, ms: number, old = folders()): Frame {
  return settings({}, { ...show, without: ROWS_OF_FOLDERS }, ms, old);
}

/** The rows of WSL containers that stand nearest to the button of all three, and what stands below them. */
const ROWS_OF_CONTAINERS = [...only('cleaning'), 'td[data-folders]', 'td[data-wslc="wslContainers.unusedDays"]', 'td[data-wslc="wslContainers.removeLocalImages"]', 'section[data-section="cleaning"] tr[data-row]:not([data-row="auto.A27"]):not([data-row="wslContainers.volumes"]):not([data-row="wslContainers.keepFiles"]):not([data-row="wslContainers.startMachine"])'];

function wslContainers(show: Show, ms: number, facts: Parameters<typeof containers>[0] = {}): Frame {
  return settings({ config: config({ 'wslContainers.volumes': ['models', 'cache'], 'wslContainers.keepFiles': ['*my-model*'] }) }, { ...show, without: ROWS_OF_CONTAINERS }, ms, folders(), containers(facts));
}

const CLEANED = ['Stopped containers: 2 containers removed.', 'Images: 1 image removed, 11.4 GB.', 'Files in volumes: 2 files removed, 34.4 GB.'];

// ---- Archive ----

type Session = readonly [agent: string, month: string, key: string, files: number, megabytes: number, day: number];

const SESSIONS: readonly Session[] = [
  ...Array.from({ length: 22 }, (_, i): Session => ['claude', '2026/11', `shop/older-${i}.jsonl`, 1, 2.2, 20]),
  ['claude', '2026/12', 'shop/shop-checkout.jsonl', 2, 4.2, 28], ['claude', '2026/12', 'shop/mail-templates.jsonl', 1, 1.8, 27], ['claude', '2026/12', 'shop/search-index.jsonl', 3, 6, 26],
  ...Array.from({ length: 31 }, (_, i): Session => ['codex', '2026/12', `12/rollout-${i}.jsonl`, 1, 3.8, 25]),
];
const CHOSEN = [22, 23];
const entryId = (i: number): string => i.toString(16).padStart(16, '0');

function archive(step: 0 | 1 | 2): ArchivePageView {
  const entries = SESSIONS.map(([agent, month, name, files, size, day], i) => ({
    entryId: entryId(i), agent, month, key: name, files, bytes: size * 1e6, status: step === 2 && CHOSEN.includes(i) ? 'restored' : 'sourceRemoved', verified: true, archivedAtUtc: `${month.replace('/', '-')}-${day}T05:00:00Z`,
  }));
  const body = { schemaVersion: 1, outcome: 'done', baseFolder: '/srv/archive/sessions', side: 'wsl', sideFolder: 'wsl-Ubuntu', entries };

  return buildArchiveView({
    side: 'wsl', windows: { status: undefined, copy: { kind: 'unavailable' } }, list: { kind: 'read', distro: 'Ubuntu', body }, generation: 1, selection: new Set(step === 1 ? CHOSEN.map(entryId) : []), ceiling: 200, restore: { inFlight: false, state: '', blocker: '' }, starting: false,
    expanded: new Set(step === 0 ? [] : [monthKey('claude', '2026/12')]), pathsShown: false, notice: '', noticeLevel: 'none',
  });
}

function archiveFrame(step: 0 | 1 | 2, ms: number, lit: readonly string[] = []): Frame {
  return pageFrame('archive', [{ type: 'view', view: archive(step) }], { head: tabHead('AI OS Care — Archive'), lit }, ms);
}

/** The side of Windows in its first week: nothing is moved yet, and the page says why. */
function archiveOfWindows(): ArchivePageView {
  const own = { schemaVersion: 1, baseFolder: 'N:\\archive\\sessions', side: 'windows', sideFolder: 'windows-office-pc' };
  const dry = { dryRun: true, setting: true, week: 'running', reason: 'the setting dryRun is on; the first 7 days run dry: until 2027-01-20 09:00Z' };
  const answer = { task: 'archive', taskPath: '', registrable: true, reason: '', userSid: '', command: '', digest: '', version: NEWEST, numbers: [], executionTimeLimitMinutes: 60, summary: [], xml: '', dry } as const;

  return buildArchiveView({
    side: 'windows', list: { kind: 'read', body: { ...own, outcome: 'done', entries: [] } }, generation: 2, selection: new Set(), ceiling: undefined, restore: { inFlight: false, state: '', blocker: '' }, starting: false,
    windows: { status: { kind: 'read', read: 'archiveStatus', body: { ...own, lock: { state: 'free' }, lastRun: null } }, copy: { kind: 'staged', digest: '', renders: { archive: { kind: 'registrable', answer } } } },
    expanded: new Set(), pathsShown: false, notice: '', noticeLevel: 'none',
  });
}

const ALONE = { type: 'machines', view: buildMachinesView([facts('This WSL (Ubuntu)', 'wsl', undefined)], NOTHING) };
const OLD = machines(OLD_VERSION, undefined);

export const PAGE_SCENES: readonly Scene[] = [
  { name: 'start', width: 760, frames: [SIDE_FRAMES.missing, machinesFrame(ALONE, { lit: ['button[data-act="install wsl"]'] }, 2800), SIDE_FRAMES.filled] },
  { name: 'machines', width: 860, frames: [machinesFrame(OLD, {}, 2600), machinesFrame(OLD, { over: installAsked() }, 4400), INSTALL_TERMINAL, machinesFrame(machines(NEWEST, NEWEST), {}, 3200)] },
  { name: 'updates', width: 860, frames: [machinesFrame(machines(NEWEST, NEWEST, {}, OLD_VERSION), { over: `<div style="display:flex;justify-content:flex-end"><div style="width:420px">${toast(`AI OS Care: daemon ${OLD_VERSION} is installed, ${NEWEST} is available.`, ['Update', 'Later'])}</div></div>` })] },
  { name: 'dry-run', width: 860, frames: [settings({}, { without: only() })] },
  { name: 'settings-page', width: 860, frames: [
    settings({}, { without: [...only('updates', 'cleaning'), FEW] }, 3200),
    settings({}, { without: only('all'), type: ['input[data-search]', 'archive.re'] }, 2800),
    settings({ config: config({ 'archive.removeAfterHours': 48 }) }, { without: only('all'), type: ['input[data-search]', 'archive.re'], lit: ['button[data-reset]'] }, 3200),
  ] },
  { name: 'build-folders', width: 860, frames: [
    oldFolders({ lit: ['button[data-folders-button]'] }, 3000), oldFolders({}, 2400, folders({ look: { kind: 'looking', distro: 'Ubuntu' } })), oldFolders({ over: askedFolders() }, 5200),
    oldFolders({}, 3200, folders({ last: { at: '2027-01-15T11:05:00Z', bytes: 95e9, projects: 120 } })),
  ] },
  { name: 'wsl-containers', width: 860, frames: [
    wslContainers({ lit: ['button[data-wslc-button="all"]'] }, 3000), wslContainers({ over: listOfContainers() }, 5200), wslContainers({ over: askedContainers() }, 5200),
    wslContainers({}, 3600, { all: { kind: 'ended', distro: 'Ubuntu', lines: CLEANED, level: 'info', again: true } }),
  ] },
  { name: 'settings-ignored', width: 860, frames: [settings({ config: config({}, ['/home/user/.config/wsl-care/config.json:4: \'"\' is invalid after a value. Expected either \',\', \'}\', or \']\'']) }, { without: [...only('updates', 'cleaning'), FEW] })] },
  { name: 'log-database', width: 900, frames: [logFrame(logDatabase(OFF))] },
  { name: 'shared-folder', width: 900, frames: [
    logFrame(logDatabase(OFF), 2400), logFrame(logDatabase({ ...ON, line: 'Copying now… 1 PC in it.', copying: true }), 2200),
    logFrame(logDatabase(ON, [{ name: 'office-pc', line: '2 machines: Ubuntu, Windows. Collected 3 h ago.', level: 'none', source: 'd' as never, sourceName: 'Ubuntu' }]), 3600),
  ] },
  now('logs-now', ['memory', 'topHolders', 'swap']),
  now('memory', ['memory', 'swap']),
  now('disk', ['disk', 'folders']),
  now('containers', ['containers', 'containerStarts']),
  now('programs', ['topHolders']),
  now('cleanups', ['cleanup']),
  now('health', ['health']),
  now('windows-tasks', ['health'], { rows: [] }),
  now('archive', ['aiAgents'], { rows: [] }),
  { name: 'archive-restore', width: 900, frames: [archiveFrame(0, 2400), archiveFrame(1, 3000, ['button[data-action="restore"]']), archiveFrame(2, 3200)] },
  { name: 'archive-windows', width: 900, frames: [pageFrame('archive', [{ type: 'view', view: archiveOfWindows() }], { head: tabHead('AI OS Care — Archive'), lit: ['button[data-machine="windows"]'] })] },
];
