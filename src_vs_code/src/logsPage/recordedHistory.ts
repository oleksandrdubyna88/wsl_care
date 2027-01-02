import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { SourceId } from '../client/storeVerbs';
import type { HistoryRead } from '../client/verbs';
import { failureText } from '../failureText';
import type { CollectorView } from '../logDatabase/collector';
import type { LogKey } from '../logDatabase/logMachines';
import type { StoreClient } from '../logDatabase/storeClient';
import { age, safeText } from '../panel/format';
import type { MachineChoice } from '../servers/machineChoice';
import { recordKey, WINDOWS_KEY, type RecordKey } from '../servers/machines';
import { machineMessage, withRecorded, withWindows, type SwitchMessage, type SwitchView } from '../servers/switchView';
import { daemonLimitsOf } from '../shared/daemonLimits';
import { DAY_MS } from '../shared/instants';
import { daysSince } from './period';
import { listedFor, onlyRecorded, recordedOf, type Recorded } from './recordedMachines';
import type { WindowsHistory } from './windowsSide';

/**
 * Where the history of the Logs page comes from (#285): from the machine itself, or from the log database, which also has the runs of
 * machines that do not answer, and of machines that only another PC collects.
 *
 * The page shows the machine that the side panel chose too, or one that only this page has: Windows, or a machine of the database alone.
 *
 * The daemon sums a period up, so one period is answered by ONE place. Only the machine has the runs since its last collection, and
 * only the database has those that the machine deleted.
 */

interface RecordedHistoryOptions {
  readonly collected: () => CollectorView;
  readonly store: Pick<StoreClient, 'read'>;
  readonly choice: Pick<MachineChoice, 'key' | 'choose' | 'onChange'>;
  /** Reads the chosen listed machine. */
  readonly readMachine: (request: HistoryRead) => Promise<ReadOutcome>;
  /** Its newest `status`. */
  readonly status: () => VerbOutcome | undefined;
  /** Windows itself. */
  readonly windows: WindowsHistory;
  readonly wallNow: () => number;
}

/** What the page needs to know of the chosen machine's collected runs. */
export interface RecordedState {
  /** The database can answer for it. */
  readonly known: boolean;
  /** Nobody else can. */
  readonly only: boolean;
  /** How many days back its oldest run is. */
  readonly days: number;
  /** They are runs of Windows, of this PC or of another one. */
  readonly windows: boolean;
}

/** The answers of one period, and where they come from. Together, because the next answers can come from somewhere else. */
export interface Round {
  readonly outcomes: readonly ReadOutcome[];
  readonly origin: () => string;
}

type Place = (request: HistoryRead) => Promise<ReadOutcome>;
type Window = Extract<HistoryRead, { readonly from: string }>;

/** Which machine a question is about. Another one can be chosen before the answer is there. */
interface Asked {
  readonly record: Recorded;
  readonly only: boolean;
  readonly key: LogKey | RecordKey;
}

interface Origin {
  readonly place: 'database' | 'machine';
  readonly window: Window;
  /** Why the other place was not read. */
  readonly failure: string;
}

const DATABASE = 'the log database';

export const NO_ORIGIN = (): string => '';

function isWindow(request: HistoryRead | undefined): request is Window {
  return request !== undefined && request.read !== 'runsShow';
}

function failureOf(outcomes: readonly ReadOutcome[]): string | undefined {
  return outcomes.flatMap((outcome) => (outcome.kind === 'read' ? [] : [failureText(outcome).sentence]))[0];
}

/** The database cannot say what the run did: it has no such run, or not its details. */
function saysLittle(outcome: ReadOutcome): boolean {
  return outcome.kind !== 'read' || outcome.body.state === 'unknown' || outcome.body.detailState === 'lost';
}

export class RecordedHistory {
  /** The machine that this page alone has; `undefined` while it shows the one of the side panel. Not kept over a reload. */
  private beside: typeof WINDOWS_KEY | RecordKey | undefined;

  constructor(private readonly options: RecordedHistoryOptions) {
    // Also when the side panel chooses: both pages show that machine then.
    options.choice.onChange(() => { this.showListed(); });
  }

  /** Names the chosen machine; another name is another history. */
  key(): LogKey | RecordKey {
    return this.chosenBeside() ?? this.options.choice.key();
  }

  status(): VerbOutcome | undefined {
    if (this.isWindows()) {
      return this.options.windows.status();
    }

    return this.isListed() ? this.options.status() : undefined;
  }

  /** The page shows the machine of the side panel. */
  isListed(): boolean {
    return this.chosenBeside() === undefined;
  }

  showListed(): void {
    this.beside = undefined;
  }

  choose(message: SwitchMessage): void {
    if (message.type === 'machine') {
      this.options.choice.choose(message.key);
    } else {
      this.beside = this.besideOf(message) ?? this.beside;
    }
  }

  /** The machine of this page alone that the message names; nothing for one that the switch does not show. */
  private besideOf(message: SwitchMessage): typeof WINDOWS_KEY | RecordKey | undefined {
    if (message.type === WINDOWS_KEY) {
      return WINDOWS_KEY;
    }

    return message.type === 'recorded' && this.onlyOnes().some((one) => recordKey(one) === message.key) ? message.key : undefined;
  }

  /** The machine with these runs: the button that only the database has, or else its own one. False when neither is there any more. */
  chooseSource(id: SourceId): boolean {
    const only = this.onlyOnes().find((one) => one.id === id);
    const choice = machineMessage(only === undefined ? listedFor(id, this.options.collected()) : recordKey(only));
    if (choice !== undefined) {
      this.choose(choice);
    }

    return choice !== undefined;
  }

  /** The switch with Windows and the machines that only the database has. They have no *Now*. */
  machines(view: SwitchView): SwitchView {
    const chosen = this.onlyOne();

    return withRecorded(withWindows(view, this.isWindows()), this.onlyOnes().map((one) => ({ key: recordKey(one), name: one.name })), chosen && { key: recordKey(chosen), name: chosen.name, line: this.collectedText(chosen) });
  }

  state(): RecordedState {
    const record = this.record();
    const { first, windows } = record ?? { first: undefined, windows: this.isWindows() };

    return { known: record !== undefined, only: this.onlyOne() !== undefined, days: first === undefined ? 0 : daysSince(first, this.options.wallNow()), windows };
  }

  /** The reads of one period, all from one place. The second place is tried once, when the first one fails. */
  async round(requests: readonly HistoryRead[]): Promise<Round> {
    const [window, asked] = [requests.find(isWindow), this.asked()];
    if (asked === undefined || window === undefined) {
      return { outcomes: await Promise.all(requests.map((request) => this.read(request))), origin: NO_ORIGIN };
    }

    return this.roundOf(requests, window, asked);
  }

  /** One run. What the database has of a run does not change any more, so it is asked first; the rest only the machine knows. */
  async read(request: HistoryRead): Promise<ReadOutcome> {
    const asked = this.asked();
    if (asked === undefined) {
      return this.readLive(request);
    }
    const stored = await this.fromDatabase(asked.record)(request);

    return saysLittle(stored) && this.mayAskMachine(asked) ? this.better(stored, request) : stored;
  }

  private async better(stored: ReadOutcome, request: HistoryRead): Promise<ReadOutcome> {
    const told = await this.readLive(request);
    const hasRun = stored.kind === 'read' && stored.body.state !== 'unknown';

    return hasRun && saysLittle(told) ? stored : told;
  }

  /** Asks the chosen machine itself. */
  private readLive(request: HistoryRead): Promise<ReadOutcome> {
    return this.isWindows() ? this.options.windows.read(request) : this.options.readMachine(request);
  }

  private asked(): Asked | undefined {
    const record = this.record();

    return record === undefined ? undefined : { record, only: this.onlyOne() !== undefined, key: this.key() };
  }

  /** The machine is the one that is chosen now, and a run of another one is not its business. */
  private mayAskMachine({ only, key }: Asked): boolean {
    return !only && key === this.key();
  }

  private async roundOf(requests: readonly HistoryRead[], window: Window, asked: Asked): Promise<Round> {
    const [first, second] = this.places(window, asked);
    const outcomes = await this.allFrom(first, requests, asked.record);
    const failure = failureOf(outcomes);
    if (failure === undefined) {
      return { outcomes, origin: () => this.line(asked.record, { place: first, window, failure: '' }) };
    }

    return second === undefined ? { outcomes, origin: NO_ORIGIN } : this.instead(outcomes, { place: second, window, failure }, requests, asked);
  }

  /** The second place, or the first one's own failures when that does not help either. */
  private async instead(failed: readonly ReadOutcome[], origin: Origin, requests: readonly HistoryRead[], asked: Asked): Promise<Round> {
    const outcomes = origin.place === 'database' || this.mayAskMachine(asked) ? await this.allFrom(origin.place, requests, asked.record) : failed;

    return failureOf(outcomes) === undefined ? { outcomes, origin: () => this.line(asked.record, origin) } : { outcomes: failed, origin: NO_ORIGIN };
  }

  private allFrom(place: Origin['place'], requests: readonly HistoryRead[], record: Recorded): Promise<readonly ReadOutcome[]> {
    return Promise.all(requests.map(place === 'machine' ? (request) => this.readLive(request) : this.fromDatabase(record)));
  }

  /** Whom to ask, and whom when that fails. A machine is not asked for days that it does not keep: it would answer with fewer runs. */
  private places(window: Window, asked: Asked): readonly [Origin['place'], Origin['place']?] {
    const { collected = 0 } = asked.record;
    if (!this.machineKeeps(window, asked)) {
      return ['database'];
    }

    return Date.parse(window.to) <= collected ? ['database', 'machine'] : ['machine', 'database'];
  }

  private machineKeeps({ from }: Window, { only }: Asked): boolean {
    return !only && Date.parse(from) >= this.options.wallNow() - this.keptDays() * DAY_MS;
  }

  private fromDatabase({ id, shared }: Recorded): Place {
    return async (request) => {
      const answer = await this.options.store.read(id, shared, request);

      return 'body' in answer ? { kind: 'read', read: request.read, distro: DATABASE, body: answer.body } : { kind: 'serverFailed', read: request.read, server: DATABASE, reason: answer.reason };
    };
  }

  private onlyOnes(): readonly Recorded[] {
    return onlyRecorded(this.options.collected());
  }

  /** The chosen machine when only the database has it. One that is gone is no longer chosen, also when it comes back. */
  private onlyOne(): Recorded | undefined {
    if (this.beside === undefined || this.isWindows()) {
      return undefined;
    }
    const one = this.onlyOnes().find((known) => recordKey(known) === this.beside);
    this.beside = one && this.beside;

    return one;
  }

  private isWindows(): boolean {
    return this.beside === WINDOWS_KEY;
  }

  private chosenBeside(): typeof WINDOWS_KEY | RecordKey | undefined {
    return this.isWindows() || this.onlyOne() !== undefined ? this.beside : undefined;
  }

  private record(): Recorded | undefined {
    return this.onlyOne() ?? recordedOf(this.isWindows() ? WINDOWS_KEY : this.options.choice.key(), this.options.collected());
  }

  private keptDays(): number {
    const status = this.status();

    return daemonLimitsOf(status?.kind === 'answered' && status.answer.verb === 'status' ? status.answer.body : undefined).historyRetentionDays;
  }

  private collectedText({ collected }: Recorded): string {
    return collected === undefined ? 'its first collection is not complete' : `collected ${age(Math.max(0, this.options.wallNow() - collected) / 1000)}`;
  }

  private line(record: Recorded, { place, failure, window }: Origin): string {
    return place === 'machine'
      ? ['From the machine itself.', failure].filter((part) => part !== '').join(' ')
      : this.databaseLine(record, failure, window);
  }

  private databaseLine(record: Recorded, failure: string, { to }: Window): string {
    const { collected, conflicts, byName } = record;
    const parts: readonly (readonly [boolean, string])[] = [
      [true, `From the log database, ${this.collectedText(record)}.`],
      [byName, 'The machine did not answer yet: these are the runs that were collected under its name.'],
      [collected !== undefined && Date.parse(to) > collected, 'Later runs are not in it.'],
      [failure !== '', safeText(failure)],
      [conflicts > 0, `Runs of this machine that came with two different records: ${conflicts}. The first record is shown.`],
    ];

    return parts.filter(([said]) => said).map(([, words]) => words).join(' ');
  }
}
