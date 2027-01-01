import { performance } from 'node:perf_hooks';

import type { WindowsCareClient } from '../client/WindowsCareClient';
import type { Runner } from '../process/runner';
import type { ServersHost } from '../servers/serversHost';
import type { Numbers } from '../settings/numbers';
import type { OutcomeStore } from '../state/outcomeStore';
import { Collector } from './collector';
import { Copier } from './copier';
import { exportFrom, logMachines, type ExportClients } from './logHost';
import { StoreClient } from './storeClient';
import { storeStatusOf } from './storeStatus';

/** The log database's collector and copier on the extension's own clients, runner and readings. */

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

/** The parts of the log database, as the page and the extension use them. */
export interface LogDatabase {
  readonly collector: Collector;
  readonly copier: Copier;
  readonly store: StoreClient;
  readonly start: () => void;
  readonly dispose: () => void;
}

export function logDatabaseOf({ runner, windows, store: outcomes, servers, numbers, focused, every, log, ...clients }: LogParts): LogDatabase {
  const timeoutMs = (): number => numbers().collectSeconds * 1000;
  const store = new StoreClient({ runner, exe: () => windows.exe(), timeoutMs, wholeMs: () => numbers().logDatabaseSeconds * 1000 });
  const clocks = { focused, now: () => performance.now(), wallNow: () => Date.now(), every, log };
  const collector = new Collector({
    ...clocks, store, machines: () => logMachines(outcomes.snapshot(), servers.view()), exportRuns: exportFrom({ ...clients, windows, timeoutMs }), collectMs: () => numbers().collectMinutes * 60_000,
  });
  const copier = new Copier({
    ...clocks, store, refresh: () => collector.refresh(), copyMs: () => numbers().copyHours * 3_600_000,
    share: () => storeStatusOf(collector.view().database).share,
  });

  return { collector, copier, store, start: () => { collector.start(); copier.start(); }, dispose: () => { collector.dispose(); copier.dispose(); } };
}
