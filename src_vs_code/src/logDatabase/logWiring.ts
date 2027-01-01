import { performance } from 'node:perf_hooks';

import type { WindowsCareClient } from '../client/WindowsCareClient';
import type { Runner } from '../process/runner';
import type { ServersHost } from '../servers/serversHost';
import type { Numbers } from '../settings/numbers';
import type { OutcomeStore } from '../state/outcomeStore';
import { Collector } from './collector';
import { exportFrom, logMachines, type ExportClients } from './logHost';
import { StoreClient } from './storeClient';

/** The log database's collector on the extension's own clients, runner and readings. */

export interface LogParts extends Omit<ExportClients, 'timeoutMs' | 'windows'> {
  readonly windows: ExportClients['windows'] & Pick<WindowsCareClient, 'exe'>;
  readonly runner: Runner;
  readonly store: Pick<OutcomeStore, 'snapshot'>;
  readonly servers: Pick<ServersHost, 'view'>;
  readonly focused: () => boolean;
  readonly numbers: () => Numbers;
  readonly every: (ms: number, run: () => void) => () => void;
  readonly log: (line: string) => void;
}

export function collectorOf({ runner, windows, store, servers, numbers, focused, every, log, ...clients }: LogParts): Collector {
  const timeoutMs = (): number => numbers().collectSeconds * 1000;

  return new Collector({
    machines: () => logMachines(store.snapshot(), servers.view()), exportRuns: exportFrom({ ...clients, windows, timeoutMs }), store: new StoreClient({ runner, exe: () => windows.exe(), timeoutMs }),
    focused, now: () => performance.now(), wallNow: () => Date.now(), collectMs: () => numbers().collectMinutes * 60_000, every, log,
  });
}
