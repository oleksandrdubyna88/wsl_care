import { parseDaemonVersion } from '../../client/handshake';
import type { StatusAnswer, VerbOutcome } from '../../client/outcome';
import { INSTALL_VERSION } from '../../install/installCommand';
import { machineKeyOf, type MachineKey } from '../../servers/machines';
import type { Snapshot } from '../../state/outcomeStore';
import { answered, type Body } from '../support/outcomes';

/**
 * The invented machines of the help's pictures: this WSL "Ubuntu" on the PC "office-pc", the servers "web" and "build", the user "user".
 * Every name, path and figure here is made up. Nothing is read from a machine or from a recorded answer of one.
 */

const GIB = 1024 ** 3;
export const AT = '2027-01-15T09:00:00+00:00';
export const NOW = Date.parse('2027-01-15T09:12:00Z');
export const NEWEST = INSTALL_VERSION;

const gib = (n: number): Body => ({ available: true, bytes: Math.round(n * GIB) });
const gb = (n: number): Body => ({ available: true, bytes: Math.round(n * 1e9) });
const value = (n: number): Body => ({ available: true, value: n });

export function key(text: string): MachineKey {
  const known = machineKeyOf(text);
  if (known === undefined) {
    throw new Error(`no machine key: ${text}`);
  }

  return known;
}

const HOME = '/home/user';

function program(pid: number, name: string, held: number, hours: number, family: string, commandLine: string): Body {
  const [file = '', ...rest] = commandLine.split(' ');

  return {
    pid, ppid: 1, user: 'user', name, state: 'S', rssAnonBytes: held * GIB, rssShmemBytes: 0, heldBytes: held * GIB, ageSeconds: value(hours * 3600), cpuSeconds: value(60), cwd: { available: true, value: `${HOME}/git/shop` },
    commandLine, program: file.split('/').at(-1), argumentsShown: rest, argumentsTotal: rest.length, family, orphaned: false, hasTty: false, underMnt: false,
  };
}

const TOP = [
  program(4120, 'dotnet', 3.4, 26, 'dotnet-build-servers', '/usr/bin/dotnet MSBuild.dll /nodeReuse:true'),
  program(2210, 'claude', 1.6, 7, 'ai-agents', `${HOME}/.local/bin/claude --resume`),
  program(1804, 'node', 1.2, 30, 'vscode-server', `${HOME}/.vscode-server/bin/node server-main.js`),
  program(5233, 'java', 0.9, 3, 'other', '/usr/bin/java -jar shop-api.jar'),
  program(5410, 'testhost', 0.6, 19, 'testhost', '/usr/bin/dotnet testhost.dll --port 40011'),
];
const WALKER = { ...program(6120, 'node', 0.4, 2, 'node', '/usr/bin/node watch.js'), cwd: { available: true, value: '/mnt/d/work/shop' }, underMnt: true };

const CONTAINERS: readonly (readonly [string, number, number])[] = [['shop-db', 0.9, 2.4], ['shop-cache', 0.2, 0.3], ['mail-test', 0.1, 0.1]];
const id = (i: number): string => String(i + 1).repeat(64);

function verdict(name: string, level: string, shown: string, limit: string, reason = '', source = 'fullRun'): Body {
  return { id: name, level, value: shown, limit, reason, basis: { source, evaluatedAt: AT, ageSeconds: source === 'sample' ? 0 : 720, ...(source === 'sample' ? {} : { runId: '20270115T090000Z-3120' }) } };
}

export const VERDICTS: readonly Body[] = [
  verdict('memory.available', 'ok', '41.3 %', 'warn < 25 %, critical < 15 %', '', 'sample'),
  verdict('memory.pageCache', 'ok', '6.20 GiB', 'warn > 15 GiB', '', 'sample'),
  verdict('memory.swap', 'warn', '5.10 GiB', 'warn > 4 GiB', 'swap in use (thresholds.swapWarnGb)', 'sample'),
  verdict('pressure.cpu', 'ok', 'some avg10 1.2, avg60 3.4', 'warn: some avg60 > 20', '', 'sample'),
  verdict('pressure.io', 'ok', 'some avg10 0.1, avg60 0.6', 'warn: some avg60 > 10', '', 'sample'),
  verdict('disk.root', 'ok', '62.0 %', 'warn > 80 %', '', 'sample'),
  verdict('kernel.oomKills', 'ok', '0', 'critical when the machine ran out of memory'),
  verdict('journal.size', 'warn', '1.40 GiB', 'warn > 1 GiB', 'journal on disk (A10 vacuums it)'),
  verdict('journal.history', 'ok', '24.0 days (oldest entry 2026-12-22 08:10Z)', 'warn when the oldest entry is less than 7 days old', 'how far back the journal reaches'),
  verdict('clock.jumps', 'ok', '3 in 4.0 h (3 per 4 h)', 'warn > 100 per 4 h', 'below the limit'),
  verdict('systemd.failedUnits', 'warn', '1', 'warn at 1 or more failed units', 'failed units: shop-sync.service'),
  verdict('host.rebootRequired', 'ok', 'no', 'warn when the system asks for a restart'),
  verdict('processes.runaway', 'ok', '0', 'warn at 1 or more forgotten programs'),
  verdict('host.commit', 'ok', '41.6 of 64.0 GiB = 65.0 %', 'warn > 80 %, critical > 90 % of the commit limit', "Windows' commit charge against its commit limit: when the charge reaches the limit, allocations fail", 'sample'),
  verdict('disk.hostFree', 'ok', 'C: 212.0 GiB free', 'warn < 100 GiB'),
  verdict('disk.volumeFree', 'warn', 'D: 26.4 GiB free (9.1 %) — warn; C: 212.0 GiB free (44.6 %) — ok', 'warn < 30 GiB or < 10 %', 'D: below the warn limit'),
  verdict('disk.wslcInside', 'warn', 'default: 81.9 of 1007 GB free (8.1 %)', 'warn < 10 % free, critical < 3 % free', 'the images hold 210.4 GB; the largest volumes: models 512.6 GB, cache 96.3 GB'),
  verdict('disk.vhdxGap', 'warn', 'Ubuntu: 198.5 − 155.0 = 43.5 GiB', 'warn > 20 GiB', 'the file holds more than its guest uses'),
];

const FOLDERS: readonly (readonly [string, string, number, number])[] = [
  ['npm-cache', `${HOME}/.npm`, 6.8, 0.4], ['nuget-packages', `${HOME}/.nuget/packages`, 11.2, 0.9], ['user-cache', `${HOME}/.cache`, 4.1, 0.2],
  ['vscode-server', `${HOME}/.vscode-server`, 3.3, 0], ['git-build-output', `${HOME}/git`, 38.6, 2.7],
];

const MEMORY: Body = {
  available: true, total: gib(24), memAvailable: gib(9.9), availablePercent: value(41.3), free: gib(3.1), anonPages: gib(12.4), inactiveAnon: gib(5.2), shmem: gib(0.3), pageCache: gib(6.2), swapTotal: gib(12), swapUsed: gib(5.1),
  fragmentation: { available: true, zone: 'Normal', blocksOrder4Plus: 5210, blocksOrder7Plus: 640, bytesOrder4Plus: 2 * GIB, bytesOrder7Plus: 1.4 * GIB },
};

const STATUS: Body = {
  schemaVersion: 1, side: 'wsl', sampledAt: AT, observeOnly: false, configError: [], configNotices: [], hostKind: 'wsl', productVersion: NEWEST,
  vm: {
    available: true, memory: MEMORY,
    processes: {
      available: true, count: 148, top: TOP, mntWalkers: [WALKER],
      families: [{ name: 'dotnet-build-servers', count: 4, heldBytes: 3.9 * GIB }, { name: 'ai-agents', count: 3, heldBytes: 2.2 * GIB }, { name: 'vscode-server', count: 12, heldBytes: 2 * GIB }, { name: 'other', count: 40, heldBytes: 1.5 * GIB }, { name: 'testhost', count: 1, heldBytes: 0.6 * GIB }, { name: 'node', count: 1, heldBytes: 0.4 * GIB }],
    },
    containers: { available: true, count: 3, memoryCurrentTotal: 1.4 * GIB, anonShmemTotal: 1.2 * GIB, items: CONTAINERS.map(([, held], i) => ({ id: id(i), memoryCurrent: gib(held * 1.2), anonShmem: gib(held) })) },
    unattributed: { state: 'remainder', bytes: 0.6 * GIB },
    disk: { available: true, path: '/', totalBytes: 250 * GIB, usedBytes: 155 * GIB, availableBytes: 95 * GIB, usedPercent: 62 },
  },
  slow: { containerStats: { available: true, runId: '20270115T090000Z-3120', sampledAt: AT, ageSeconds: 720, containers: CONTAINERS.map(([name, held, cpuPercent], i) => ({ id: id(i), name, memoryBytes: held * GIB, cpuPercent })) } },
  containerStarts: { from: '2027-01-14T09:00:00+00:00', to: AT, starts: 34, testcontainers: 21, complete: false, gaps: [{ from: '2027-01-14T22:10:00Z', to: '2027-01-14T22:40:00Z', reason: 'Docker was stopped' }], topImages: [{ image: 'postgres:17', starts: 21 }, { image: 'redis:8', starts: 9 }, { image: 'shop-api:dev', starts: 4 }] },
  folders: { available: true, runId: '20270115T090000Z-3120', sampledAt: AT, ageSeconds: 720, measuredThisRun: true, folders: FOLDERS.map(([name, path, size, growth]) => ({ id: name, path, size: gb(size), growthSincePrevious: gb(growth) })) },
  verdicts: VERDICTS, actions: [], capabilities: ['update.self'], running: { state: 'none' }, update: { automatic: true, minAgeHours: 24 },
  lastCleanup: { runId: '20270115T070000Z-2911', startedAt: '2027-01-15T07:00:00+00:00', trigger: 'manual', freedBytes: 3_400_000_000, count: 2 },
};

const CONTAINER_BASIS = 'writable layers (system df -v) + their anonymous volumes';
const IMAGE_BASIS = "unique image sizes (system df -v); Docker's images reclaimable is their sum";
const MEASURED = 'measured by the full run 20270115T090000Z-3120 0.2 h ago';

export const CLEAN_ROWS: readonly (readonly [string, string, number, number, boolean, string])[] = [
  ['A4', 'anonymous volumes no container uses, first seen unattached at least 1 day ago', 9, 2.6, true, 'volume sizes of docker system df -v'],
  ['A5', 'containers stopped at least 7 days ago, not Testcontainers, with the anonymous volumes they hold', 4, 0.5, false, CONTAINER_BASIS],
  ['A5Testcontainers', 'Testcontainers containers stopped at least 2 hours ago, with their anonymous volumes', 6, 0.3, true, CONTAINER_BASIS],
  ['A6', 'dangling images (no name, no tag) no container uses', 14, 5.9, true, IMAGE_BASIS],
  ['A6Unused', 'tagged images no container uses, created at least 7 days ago', 7, 8.2, false, IMAGE_BASIS],
  ['A7', 'build cache neither in use nor shared', 61, 11.4, true, "build-cache entry sizes (system df -v); Docker's build-cache reclaimable is their sum"],
  ['A8', 'the npm cache (~/.npm)', 1, 6.8, false, `folder size, ${MEASURED}`],
  ['A9', 'the apt cache and disabled snap revisions', 3, 0.4, true, `folder and snap file sizes, ${MEASURED}`],
];

const PREVIEW: Body = {
  schemaVersion: 1, side: 'wsl', sampledAt: AT, observeOnly: false, configError: [], docker: { available: true, serverVersion: '29.1.0', platform: 'Docker Engine - Community' },
  rows: CLEAN_ROWS.map(([row, what, count, size, auto, basis]) => ({ id: row, action: row, what, autoSwitch: `auto.${row}`, auto, basis, available: true, count, reclaimableBytes: size * 1e9, unsized: 0, notes: [] })),
  kept: { available: true, count: 2, bytes: 4_800_000_000, volumes: [{ name: 'shop-db-data', size: gb(4.1) }, { name: 'mail-data', size: gb(0.7) }] },
  totals: { available: true, types: [['Images', 31, 9, 21.4, 14.1], ['Containers', 13, 3, 0.9, 0.8], ['Local Volumes', 14, 3, 7.9, 2.6], ['Build Cache', 84, 0, 14.2, 11.4]].map(([type, totalCount, active, size, reclaimable]) => ({ type, totalCount, active, size: gb(Number(size)), reclaimable: gb(Number(reclaimable)) })) },
  hygiene: { unboundedLogs: { available: true, count: 1, containers: [{ container: 'shop-db', state: 'running', logSize: gb(1.9) }] }, builderGc: { available: true, present: false }, buildkit: { available: true, leftovers: [] } },
};

const DOCTOR: Body = {
  schemaVersion: 1, side: 'wsl', checkedAt: AT, healthy: true, observeOnly: false, configError: [], configNotices: [],
  checks: [
    { id: 'config', state: 'ok', detail: 'every layer is valid' }, { id: 'lastRun', state: 'ok', detail: '20270115T090000Z-3120: completed, 0.2 h ago' },
    { id: 'unit.wsl-care.timer', state: 'ok', detail: 'active (waiting), enabled' }, { id: 'unit.wsl-care-events.service', state: 'ok', detail: 'active (running), enabled' },
  ],
  versions: [{ component: 'wsl-care', available: true, version: NEWEST }, { component: 'docker', available: true, version: '29.1.0' }, { component: 'systemd', available: true, version: 'systemd 255' }],
};

/** What this WSL answered. */
export function snapshot(): Snapshot {
  return { status: statusOutcome(), preview: answered('preview', PREVIEW), doctor: answered('doctor', DOCTOR), checking: false };
}

/** The `status` of a machine with a daemon of `version`. */
export function statusOf(version: string, more: Body = {}): StatusAnswer {
  const outcome: VerbOutcome = answered('status', { ...STATUS, productVersion: version, ...more });
  if (outcome.kind !== 'answered' || outcome.answer.verb !== 'status') {
    throw new Error('the invented status does not parse');
  }

  return outcome.answer;
}

/** The same as an outcome, e.g. for the status bar. */
export function statusOutcome(more: Body = {}): VerbOutcome {
  return { ...answered('status', { ...STATUS, ...more }), daemonVersion: parseDaemonVersion(NEWEST) } as VerbOutcome;
}

/** A part of the status with other memory figures. */
export function memoryOf(availablePercent: number, swapGib: number): Body {
  return { vm: { ...(STATUS.vm as Body), memory: { ...MEMORY, availablePercent: value(availablePercent), swapUsed: gib(swapGib) } } };
}
