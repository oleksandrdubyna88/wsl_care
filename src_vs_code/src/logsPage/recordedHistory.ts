import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { SourceId } from '../client/storeVerbs';
import type { HistoryRead } from '../client/verbs';
import { failureText } from '../failureText';
import type { CollectorView } from '../logDatabase/collector';
import type { StoreClient } from '../logDatabase/storeClient';
import { age, safeText } from '../panel/format';
import type { MachineChoice } from '../servers/machineChoice';
import type { MachineKey } from '../servers/machines';
import { withRecorded, type SwitchMessage, type SwitchView } from '../servers/switchView';
import { daemonLimitsOf } from '../shared/daemonLimits';
import { DAY_MS } from '../shared/instants';
import { listedFor, onlyRecorded, recordedOf, recordKey, type Recorded, type RecordKey } from './recordedMachines';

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
  /** Where the shown period comes from. */
  readonly line: string;
}

type Place = (request: HistoryRead) => Promise<ReadOutcome>;
type Window = Extract<HistoryRead, { readonly from: string }>;

interface Origin {
  readonly place: 'database' | 'machine';
  readonly window: Window;
  /** Why the other place was not read. */
  readonly failure: string;
}

const DATABASE = 'the log database';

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
  private origin: Origin | undefined;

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

    return { known: record !== undefined, only: this.onlyOne() !== undefined, days: this.daysOf(record), line: record === undefined ? '' : this.line(record) };
  }

  /** The reads of one period, all from one place. The second place is tried once, when the first one fails. */
  async round(requests: readonly HistoryRead[]): Promise<readonly ReadOutcome[]> {
    const [window, record] = [requests.find(isWindow), this.record()];
    this.origin = undefined;
    if (record === undefined || window === undefined) {
      return Promise.all(requests.map((request) => this.read(request)));
    }

    return this.roundOf(requests, window, record);
  }

  /** One run. What the database has of a run does not change any more, so it is asked first; the rest only the machine knows. */
  async read(request: HistoryRead): Promise<ReadOutcome> {
    const record = this.record();
    if (record === undefined) {
      return this.options.readMachine(request);
    }
    const stored = await this.fromDatabase(record)(request);

    return this.onlyOne() === undefined && saysLittle(stored) ? this.better(stored, request) : stored;
  }

  private async better(stored: ReadOutcome, request: HistoryRead): Promise<ReadOutcome> {
    const told = await this.options.readMachine(request);

    return saysLittle(told) && stored.kind === 'read' ? stored : told;
  }

  private async roundOf(requests: readonly HistoryRead[], window: Window, record: Recorded): Promise<readonly ReadOutcome[]> {
    const [first, second] = this.places(window, record);
    const answers = await this.allFrom(first, requests, record);
    const failure = failureOf(answers);
    if (failure === undefined) {
      this.origin = { place: first, window, failure: '' };
    }

    return failure === undefined || second === undefined ? answers : this.instead(answers, { place: second, window, failure }, requests, record);
  }

  /** The second place, or the first one's own failures when that does not help either. */
  private async instead(failed: readonly ReadOutcome[], origin: Origin, requests: readonly HistoryRead[], record: Recorded): Promise<readonly ReadOutcome[]> {
    const answers = await this.allFrom(origin.place, requests, record);
    const helped = failureOf(answers) === undefined;
    this.origin = helped ? origin : undefined;

    return helped ? answers : failed;
  }

  private allFrom(place: Origin['place'], requests: readonly HistoryRead[], record: Recorded): Promise<readonly ReadOutcome[]> {
    return Promise.all(requests.map(place === 'machine' ? this.options.readMachine : this.fromDatabase(record)));
  }

  /** Whom to ask, and whom when that fails. A machine is not asked for days that it does not keep: it would answer with fewer runs. */
  private places(window: Window, { collected = 0 }: Recorded): readonly [Origin['place'], Origin['place']?] {
    if (!this.machineKeeps(window)) {
      return ['database'];
    }

    return Date.parse(window.to) <= collected ? ['database', 'machine'] : ['machine', 'database'];
  }

  private machineKeeps({ from }: Window): boolean {
    return this.onlyOne() === undefined && Date.parse(from) >= this.options.wallNow() - this.keptDays() * DAY_MS;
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

  /** The chosen machine when only the database has it; it may be gone since. */
  private onlyOne(): Recorded | undefined {
    return this.only === undefined ? undefined : this.onlyOnes().find((one) => recordKey(one) === this.only);
  }

  private record(): Recorded | undefined {
    return this.onlyOne() ?? recordedOf(this.options.choice.key(), this.options.collected());
  }

  private keptDays(): number {
    const status = this.options.status();

    return daemonLimitsOf(status?.kind === 'answered' && status.answer.verb === 'status' ? status.answer.body : undefined).historyRetentionDays;
  }

  private daysOf(record: Recorded | undefined): number {
    return record?.first === undefined ? 0 : Math.ceil((this.options.wallNow() - record.first) / DAY_MS) + 1;
  }

  private collectedText({ collected }: Recorded): string {
    return collected === undefined ? 'its first collection is not complete' : `collected ${age(Math.max(0, this.options.wallNow() - collected) / 1000)}`;
  }

  private line(record: Recorded): string {
    if (this.origin === undefined) {
      return '';
    }
    const { place, failure, window } = this.origin;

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
