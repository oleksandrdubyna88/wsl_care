import { DAEMON_EXIT } from '../client/exitCodes';
import { daemonMessages } from '../client/failures';
import { checkedBody } from '../client/handshake';
import type { JsonObject } from '../client/outcome';
import { COLLECT_SETTING, directReason } from '../client/runExport';
import { readRefusal } from '../client/runReadChecks';
import {
  STORE_COPY_TAIL, STORE_DISCARD_TAIL, STORE_STATUS_TAIL, storeAddTail, storeMergeTail, storeMoveTail, storeReadTail, storeRequestTail, storeShareTail, type SourceId,
} from '../client/storeVerbs';
import type { HistoryRead } from '../client/verbs';
import { endingReason } from '../client/windowsTasks';
import { failureText } from '../failureText';
import { signed32, type ProcessResult, type Runner } from '../process/runner';
import { safeText } from '../text/safeText';

/** The log database of this PC (#285). Only the bundled Windows exe opens it; this asks the exe and reads its JSON. */

export type StoreAnswer = { readonly body: JsonObject } | StoreFailure;

/** `busy`: another window writes, so later it works. `refused`: this page or request is bad. `unusable`: the database itself. */
export interface StoreFailure {
  readonly kind: 'busy' | 'refused' | 'unusable';
  readonly reason: string;
}

export interface StoreClientOptions {
  readonly runner: Runner;
  /** The bundled exe, or why none is started here. */
  readonly exe: () => string | { readonly reason: string };
  readonly timeoutMs: () => number;
  /** For the verbs that copy whole databases. */
  readonly wholeMs: () => number;
}

interface Ceiling {
  readonly ms: () => number;
  readonly setting: string;
}

const WHOLE_SETTING = 'wslCare.timeouts.logDatabaseSeconds';
const REASON_CHARS = 300;

/** The reason of a refusal is the daemon's own message on stderr; log lines stand before it. */
function refusal(code: number, stderr: Buffer): string {
  const told = daemonMessages(stderr.toString('utf8')).map((line) => line.replace(/^wsl-care: /, '')).join(' ');

  return told === '' ? directReason(code, stderr) : safeText(told, REASON_CHARS);
}

const KINDS: Readonly<Record<number, StoreFailure['kind']>> = { [DAEMON_EXIT.busy]: 'busy', [DAEMON_EXIT.usage]: 'refused' };

function unusable(reason: string): StoreFailure {
  return { kind: 'unusable', reason };
}

function bodyOf(stdout: Buffer): StoreAnswer {
  const checked = checkedBody(stdout.toString('utf8'));

  return 'kind' in checked ? unusable(failureText(checked).sentence) : { body: checked.body };
}

function answerOf(result: ProcessResult, setting: string): StoreAnswer {
  if (result.kind !== 'exited') {
    return unusable(endingReason(result, setting));
  }

  return result.code === DAEMON_EXIT.ok ? bodyOf(result.stdout) : { kind: KINDS[result.code] ?? 'unusable', reason: refusal(signed32(result.code), result.stderr) };
}

export class StoreClient {
  private readonly single: Ceiling;
  private readonly whole: Ceiling;

  constructor(private readonly options: StoreClientOptions) {
    this.single = { ms: options.timeoutMs, setting: COLLECT_SETTING };
    this.whole = { ms: options.wholeMs, setting: WHOLE_SETTING };
  }

  /** Why this PC can not keep the database at all. */
  problem(): string | undefined {
    const exe = this.options.exe();

    return typeof exe === 'string' ? undefined : exe.reason;
  }

  status(): Promise<StoreAnswer> {
    return this.ask(STORE_STATUS_TAIL);
  }

  /** What to ask a machine for: everything that the database does not have of it. */
  request(id: SourceId): Promise<StoreAnswer> {
    return this.ask(storeRequestTail(id));
  }

  add(page: Buffer, name: string): Promise<StoreAnswer> {
    return this.ask(storeAddTail(name), page);
  }

  /** Runs of a collected machine, as that machine would answer. */
  async read(id: SourceId, shared: boolean, request: HistoryRead): Promise<StoreAnswer> {
    const refused = readRefusal(request);

    return refused === undefined ? this.ask(storeReadTail(id, shared, request)) : { kind: 'refused', reason: refused };
  }

  move(folder: string): Promise<StoreAnswer> {
    return this.ask(storeMoveTail(folder), undefined, this.whole);
  }

  /** Removes the files that a move or a restore left. */
  discard(): Promise<StoreAnswer> {
    return this.ask(STORE_DISCARD_TAIL, undefined, this.whole);
  }

  merge(file: string): Promise<StoreAnswer> {
    return this.ask(storeMergeTail(file), undefined, this.whole);
  }

  share(folder: string | undefined): Promise<StoreAnswer> {
    return this.ask(storeShareTail(folder), undefined, this.whole);
  }

  copy(): Promise<StoreAnswer> {
    return this.ask(STORE_COPY_TAIL, undefined, this.whole);
  }

  private async ask(args: readonly string[], stdin?: Buffer, { ms, setting }: Ceiling = this.single): Promise<StoreAnswer> {
    const file = this.options.exe();
    if (typeof file !== 'string') {
      return unusable(file.reason);
    }

    return answerOf(await this.options.runner({ file, args, timeoutMs: ms(), ...(stdin === undefined ? {} : { stdin }) }), setting);
  }
}
