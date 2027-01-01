import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { SourceId } from '../client/storeVerbs';
import type { HistoryRead } from '../client/verbs';
import { failureText } from '../failureText';
import type { CollectorView } from '../logDatabase/collector';
import type { StoreClient } from '../logDatabase/storeClient';
import { age, safeText } from '../panel/format';
import type { MachineChoice } from '../servers/machineChoice';
import { recordKey, type MachineKey, type RecordKey } from '../servers/machines';
import { withRecorded, type SwitchMessage, type SwitchView } from '../servers/switchView';
import { daemonLimitsOf } from '../shared/daemonLimits';
import { DAY_MS } from '../shared/instants';
import { daysSince } from './period';
import { listedFor, onlyRecorded, recordedOf, type Recorded } from './recordedMachines';

/**
 * Where the history of the Logs page comes from (#285): from the machine itself, or from the log database, which also has the runs of
 * machines that do not answer, of Windows, and of machines that only another PC collects.
 *
 * The daemon sums a period up, so one period is answered by ONE place. Only the machine has the runs since its last collection, and
 * only the database has those that the machine deleted.
 */

export interface RecordedHistoryOptions {
  readonly collected: () => CollectorView;
  readonly store: Pick<StoreClient, 'read'>;
  readonly choice: Pick<MachineChoice, 'key' | 'choose' | 'onChange'>;
  /** Reads the chosen listed machine. */
  readonly readMachine: (request: HistoryRead) => Promise<ReadOutcome>;
  /** Its newest `status`. */
  readonly status: () => VerbOutcome | undefined;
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
  readonly key: MachineKey | RecordKey;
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
  private only: RecordKey | undefined;

  constructor(private readonly options: RecordedHistoryOptions) {
    // Also when the side panel chooses: both pages show that machine then.
    options.choice.onChange(() => { this.only = undefined; });
  }

  /** Names the chosen machine; another name is another history. */
  key(): MachineKey | RecordKey {
    return this.onlyOne() === undefined ? this.options.choice.key() : (this.only as RecordKey);
  }

  status(): VerbOutcome | undefined {
    return this.onlyOne() === undefined ? this.options.status() : undefined;
  }

  choose(message: SwitchMessage): void {
    if (message.type === 'machine') {
      this.options.choice.choose(message.key);
    } else if (message.type === 'recorded') {
      this.only = this.onlyOnes().some((one) => recordKey(one) === message.key) ? message.key : this.only;
    }
  }

  /** The machine with these runs: the button that only the database has, or else its own one. False when neither is there any more. */
  chooseSource(id: SourceId): boolean {
    const only = this.onlyOnes().find((one) => one.id === id);
    if (only !== undefined) {
      this.choose({ type: 'recorded', key: recordKey(only) });
      return true;
    }
    const key = listedFor(id, this.options.collected());
    if (key !== undefined) {
      this.choose({ type: 'machine', key });
    }

    return key !== undefined;
  }

  /** The switch with the machines that only the database has. They have no *Now*. */
  machines(view: SwitchView): SwitchView {
    const chosen = this.onlyOne();

    return withRecorded(view, this.onlyOnes().map((one) => ({ key: recordKey(one), name: one.name })), chosen && { key: recordKey(chosen), name: chosen.name, line: this.collectedText(chosen) });
  }

  state(): RecordedState {
    const record = this.record();

    return { known: record !== undefined, only: this.onlyOne() !== undefined, days: record?.first === undefined ? 0 : daysSince(record.first, this.options.wallNow()) };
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
      return this.options.readMachine(request);
    }
    const stored = await this.fromDatabase(asked.record)(request);

    return saysLittle(stored) && this.mayAskMachine(asked) ? this.better(stored, request) : stored;
  }

  private async better(stored: ReadOutcome, request: HistoryRead): Promise<ReadOutcome> {
    const told = await this.options.readMachine(request);
    const hasRun = stored.kind === 'read' && stored.body.state !== 'unknown';

    return hasRun && saysLittle(told) ? stored : told;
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
    return Promise.all(requests.map(place === 'machine' ? this.options.readMachine : this.fromDatabase(record)));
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
    const one = this.only === undefined ? undefined : this.onlyOnes().find((known) => recordKey(known) === this.only);
    this.only = one && this.only;

    return one;
  }

  private record(): Recorded | undefined {
    return this.onlyOne() ?? recordedOf(this.options.choice.key(), this.options.collected());
  }

  private keptDays(): number {
    const status = this.options.status();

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
