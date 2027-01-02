import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { HistoryRead } from '../client/verbs';
import type { WindowsCareClient } from '../client/WindowsCareClient';
import { WINDOWS_SIDE } from '../client/windowsStatus';
import type { WindowsReadOutcome } from '../client/windowsTasks';
import { isJson, list, num } from '../panel/read';
import type { LogsBlock, LogsState, ReadState } from './logsView';

/**
 * The side of Windows on the Logs page (issue #245): how its runs are read, and what only this side says.
 *
 * `runs`, `logs` and `runs show` are asked of the BUNDLED exe, as the Archive page asks its list (`archivePage/archiveSides.ts`): it is there
 * without any installed task, and it reads the same history as the staged copy that a task starts. So no staged copy is needed here.
 */

export interface WindowsHistory {
  readonly read: (request: HistoryRead) => Promise<ReadOutcome>;
  /** The newest `status` of Windows. */
  readonly status: () => VerbOutcome | undefined;
}

const ANSWERS: { readonly [K in WindowsReadOutcome['kind']]: (outcome: Extract<WindowsReadOutcome, { kind: K }>) => ReadOutcome } = {
  read: (outcome) => ({ ...outcome, distro: WINDOWS_SIDE }),
  readRefused: (outcome) => outcome,
  unavailable: ({ read, reason }) => ({ kind: 'serverFailed', read, server: WINDOWS_SIDE, reason }),
  failed: ({ read, reason }) => ({ kind: 'serverFailed', read, server: WINDOWS_SIDE, reason }),
};

export function windowsHistoryOf(client: Pick<WindowsCareClient, 'read'>, status: WindowsHistory['status']): WindowsHistory {
  return {
    status,
    read: async (request) => {
      const outcome = await client.read(request);

      return (ANSWERS[outcome.kind] as (o: WindowsReadOutcome) => ReadOutcome)(outcome);
    },
  };
}

// ---- What the page says of it ----

/** In the daemon only a cleanup writes a run on Windows: the watch measures, and the archive has records of its own. */
const EMPTY = 'That is normal for Windows: only a cleanup is recorded here. The watch task measures and records no run, and the runs of the archive task are on the page Archive.';

const NO_FIGURES = 'Runs of Windows do not record these figures. They are measured in WSL and on servers.';

function isZero(read: ReadState, key: string): boolean {
  return read.kind === 'answered' && num(read.body, key) === 0;
}

/** An empty list of Windows is explained, but only when the daemon could read every line of it. */
export function emptyListNotes({ windows, runs, logs }: LogsState): readonly string[] {
  return windows && isZero(runs, 'count') && isZero(logs, 'unparseableLines') ? [EMPTY] : [];
}

/** The blocks with figures of memory, swap and disk, and whether the answer has none of them. */
const WITHOUT: Readonly<Record<string, (state: LogsState) => boolean>> = {
  extremes: ({ logs }) => logs.kind === 'answered' && !list(logs.body, 'metrics').some((metric) => num(metric, 'samples') !== 0),
  trend: ({ runs }) => runs.kind === 'answered' && !list(runs.body, 'runs').some((run) => isJson(run.metrics)),
};

/** A block of Windows that has no such figures says why. */
export function explained(block: LogsBlock, state: LogsState): LogsBlock {
  return state.windows && WITHOUT[block.id]?.(state) === true ? { ...block, notes: [NO_FIGURES] } : block;
}
