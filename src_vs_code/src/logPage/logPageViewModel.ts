import type { CollectorView, MachineLog } from '../logDatabase/collector';
import type { LogRole } from '../logDatabase/logMachines';
import { storeStatusOf, type SharingPc, type StoredMachine, type StoreStatus } from '../logDatabase/storeStatus';
import { age, safeText } from '../panel/format';
import type { ViewLevel } from '../panel/view';
import { localMinuteOf, sizeText } from '../text/format';
import { HOURS } from './logPageMessages';
import type { HourChoice, LogPageView, LogRow, OtherPc, PcCard, ShareCard } from './logPageView';

/** The page "Log database" from what the collector, the copier and the setting say. Pure. */

export interface PageState {
  /** What runs now; `''` while its question is open; `undefined`: nothing. */
  readonly busy: string | undefined;
  readonly notice: string;
  readonly noticeLevel: ViewLevel;
  /** The status is being read because the person asked. */
  readonly reading: boolean;
  /** The machines whose terminal for a new id is open. */
  readonly renewing: ReadonlySet<string>;
}

export interface PageFacts {
  readonly collector: CollectorView;
  readonly copier: { readonly copying: boolean; readonly failure: string | undefined };
  readonly copyHours: number;
  readonly now: number;
}

interface Words {
  readonly state: string;
  readonly level: ViewLevel;
  readonly action?: LogRow['action'];
}

function ago(at: number | undefined, now: number): string {
  return at === undefined ? 'never' : age(Math.max(0, now - at) / 1000);
}

function many(count: number, one: string, more: string): string {
  return `${count} ${count === 1 ? one : more}`;
}

function sumOf(machines: readonly StoredMachine[]): number {
  return machines.reduce((sum, { runs }) => sum + runs, 0);
}

function sinceText(machines: readonly StoredMachine[]): string {
  const first = machines.flatMap((machine) => machine.first ?? []);

  return first.length === 0 ? '' : `, since ${localMinuteOf(new Date(Math.min(...first)).toISOString()).slice(0, 10)}`;
}

function pcLine(read: boolean, { exists, bytes, machines }: StoreStatus): string {
  if (!read) {
    return 'The database was not read yet.';
  }

  return exists ? `${sizeText(bytes)}, ${many(sumOf(machines), 'run', 'runs')}${sinceText(machines)}` : 'Nothing was collected yet.';
}

function pcCard(status: StoreStatus, { database, failure }: CollectorView): PcCard {
  const common = { place: safeText(status.file), old: safeText(status.old.join(', ')) };

  return failure === undefined ? { ...common, line: pcLine(database !== undefined, status), level: 'none', readable: status.exists } : { ...common, line: safeText(failure), level: 'critical', readable: false };
}

const HOUR_LABELS: { readonly [H in (typeof HOURS)[number]]: string } = { 0: 'Only by the button', 6: 'Every 6 hours', 24: 'Once a day' };

function hourChoices(copyHours: number): readonly HourChoice[] {
  return HOURS.map((hours) => ({ hours, label: HOUR_LABELS[hours], chosen: hours === copyHours }));
}

/** How the last copy went: this line, before the one that says what is there. */
function copyWords({ copying, failure }: PageFacts['copier'], copied: number | undefined, now: number): { readonly line: string; readonly level: ViewLevel } {
  if (copying) {
    return { line: 'Copying now…', level: 'none' };
  }

  return failure === undefined ? { line: copied === undefined ? 'Nothing was copied yet.' : `Copied ${ago(copied, now)}.`, level: 'none' }
    : { line: `The last copy did not work: ${safeText(failure)}. Nothing is lost: the runs stay on this PC. Last good copy: ${ago(copied, now)}.`, level: 'warn' };
}

function shareCard({ share, others }: StoreStatus, { copier, copyHours, now }: PageFacts): ShareCard {
  const hours = hourChoices(copyHours);
  const common = { copying: copier.copying, copy: copier.failure === undefined ? 'Copy now' : 'Try again', hours, schedule: hours.some(({ chosen }) => chosen) ? '' : `every ${copyHours} hours, from the settings` };
  if (share === undefined) {
    return { ...common, level: 'unknown', place: '', on: false, line: 'No folder is chosen. Several PCs can keep one database together in a folder, for example on a NAS.' };
  }
  const { line, level } = copyWords(copier, share.copied, now);

  return { ...common, line: `${line} ${many(others.length + 1, 'PC', 'PCs')} in it.`, level, place: safeText(share.folder), on: true };
}

const CARE: readonly ((machine: StoredMachine) => string)[] = [
  ({ withoutDetail }) => (withoutDetail === 0 ? '' : `${many(withoutDetail, 'run has', 'runs have')} no details`),
  ({ conflicts }) => (conflicts === 0 ? '' : `${many(conflicts, 'run has', 'runs have')} two different records, and both are kept`),
  ({ gaps }) => (gaps === 0 ? '' : 'some older runs were deleted there before they were collected'),
];

function storedWords(stored: StoredMachine | undefined): Words {
  if (stored === undefined) {
    return { state: 'its runs are collected soon', level: 'ok' };
  }
  const care = CARE.map((words) => words(stored)).filter((text) => text !== '').join('; ');

  return care === '' ? { state: 'works', level: 'ok' } : { state: care, level: 'warn' };
}

function collectedWords({ collecting, failure }: MachineLog, stored: StoredMachine | undefined): Words {
  if (collecting) {
    return { state: 'its runs are being collected now…', level: 'none' };
  }

  return failure === undefined ? storedWords(stored) : { state: safeText(failure), level: 'warn' };
}

type RoleWords = { readonly [K in LogRole['kind']]: (role: Extract<LogRole, { readonly kind: K }>, machine: MachineLog, stored: StoredMachine | undefined) => Words };

const ROLES: RoleWords = {
  collect: (_role, machine, stored) => collectedWords(machine, stored),
  silent: (_role, { machine }) => (machine.failure === undefined ? { state: 'it did not answer yet', level: 'unknown' } : { state: `does not answer: ${safeText(machine.failure)}`, level: 'warn' }),
  tooOld: () => ({ state: 'its daemon is too old', level: 'warn', action: 'update' }),
  empty: () => ({ state: 'it recorded no run yet', level: 'unknown' }),
  same: ({ as }) => ({ state: `the same machine as ${as}, collected once`, level: 'ok' }),
  copy: ({ of }) => ({ state: `has the same id as ${of}: it is a copy of it, and is not collected`, level: 'critical', action: 'renew' }),
};

function storedOf({ machine, role }: MachineLog, stored: readonly StoredMachine[]): StoredMachine | undefined {
  // A machine that is not collected under an id of its own has the runs of its name, when it had any.
  return stored.find(({ id, name }) => (role.kind === 'collect' ? id === role.id : name === machine.name));
}

function wordsOf(machine: MachineLog, stored: StoredMachine | undefined): Words {
  return (ROLES[machine.role.kind] as (role: LogRole, machine: MachineLog, stored: StoredMachine | undefined) => Words)(machine.role, machine, stored);
}

function idOf(machine: Pick<StoredMachine, 'id'> | undefined): LogRow['source'] {
  return machine?.id ?? '';
}

function numbersOf(stored: StoredMachine | undefined, now: number): Pick<LogRow, 'collected' | 'runs' | 'source'> {
  return { collected: ago(stored?.collected, now), runs: String(stored?.runs ?? 0), source: idOf(stored) };
}

const AT_WORK: Words = { state: 'its terminal is open', level: 'none' };

function rowOf(machine: MachineLog, stored: StoredMachine | undefined, now: number, renewing: ReadonlySet<string>): LogRow {
  const { key, name } = machine.machine;

  return { key, name, ...numbersOf(stored, now), action: '', ...(renewing.has(key) ? AT_WORK : wordsOf(machine, stored)) };
}

function goneRow(machine: StoredMachine, now: number): LogRow {
  return { key: '', name: safeText(machine.name), ...numbersOf(machine, now), state: 'no longer in the list; its runs are kept', level: 'unknown', action: '' };
}

/** A machine of another PC that this one does not collect itself, if there is one. */
function foreign({ machines }: SharingPc, own: readonly StoredMachine[]): Pick<OtherPc, 'source' | 'sourceName'> {
  const machine = machines.find(({ id }) => !own.some((here) => here.id === id)) ?? machines[0];

  return machine === undefined ? { source: '', sourceName: '' } : { source: machine.id, sourceName: safeText(machine.name) };
}

function otherPc({ name, problem, machines, collected }: SharingPc, source: Pick<OtherPc, 'source' | 'sourceName'>, now: number): OtherPc {
  const line = `${many(machines.length, 'machine', 'machines')}${machines.length === 0 ? '' : `: ${machines.map((machine) => machine.name).join(', ')}`}. Collected ${ago(collected, now)}.`;

  return problem === undefined ? { name: safeText(name), line: safeText(line), level: 'none', ...source } : { name: safeText(name), line: safeText(problem), level: 'warn', ...source };
}

function rowsOf({ collector: { machines }, now }: PageFacts, stored: readonly StoredMachine[], renewing: ReadonlySet<string>): readonly LogRow[] {
  const pairs = machines.map((machine) => ({ machine, known: storedOf(machine, stored) }));
  const shown = new Set(pairs.map(({ known }) => known?.id));

  return [...pairs.map(({ machine, known }) => rowOf(machine, known, now, renewing)), ...stored.filter(({ id }) => !shown.has(id)).map((machine) => goneRow(machine, now))];
}

export function buildLogPageView(facts: PageFacts, { busy, notice, noticeLevel, renewing, reading }: PageState): LogPageView {
  const status = storeStatusOf(facts.collector.database);

  return {
    pc: pcCard(status, facts.collector), share: shareCard(status, facts), rows: rowsOf(facts, status.machines, renewing), others: status.others.map((pc) => otherPc(pc, foreign(pc, status.machines), facts.now)),
    busy: busy ?? '', free: busy === undefined, reading, notice, noticeLevel,
  };
}
