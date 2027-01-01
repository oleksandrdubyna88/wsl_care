import * as vscode from 'vscode';

import type { SourceId } from '../client/storeVerbs';
import { installUiFor, type InstallRecorder } from '../install/installUi';
import type { LogDatabase } from '../logDatabase/logWiring';
import type { MachinesHost } from '../machinesPage/machinesHost';
import type { ServersHost } from '../servers/serversHost';
import { NUMBER_SETTINGS, type Numbers } from '../settings/numbers';
import type { OutcomeStore } from '../state/outcomeStore';
import { LogPagePanel, logPageUi } from './logPagePanel';

/** The page "Log database" on the extension's own parts: itself, its command, and the changes it follows. */

export interface LogPageParts {
  readonly logDatabase: LogDatabase;
  readonly machinesHost: Pick<MachinesHost, 'newIdTerminal' | 'readAgain'>;
  readonly servers: Pick<ServersHost, 'onChange'>;
  readonly store: Pick<OutcomeStore, 'onChange'>;
  readonly install: InstallRecorder;
  readonly testMode: boolean;
  readonly log: { readonly error: (line: string) => void };
  readonly openMachines: () => void;
  readonly showRuns: (id: SourceId) => void;
  readonly numbers: () => Numbers;
  readonly settings: () => vscode.WorkspaceConfiguration;
}

export function logDatabasePage(context: vscode.ExtensionContext, { logDatabase, machinesHost, servers, store, install, testMode, log, openMachines, showRuns, numbers, settings }: LogPageParts): void {
  const { collector, copier } = logDatabase;
  const page = new LogPagePanel(context.extensionUri, {
    collector, copier, store: logDatabase.store, ui: logPageUi(installUiFor(testMode, install), testMode), openMachines, showRuns,
    copyHours: () => numbers().copyHours, saveCopyHours: async (hours) => { await settings().update(NUMBER_SETTINGS.copyHours.key, hours, vscode.ConfigurationTarget.Global); },
    newIdTerminal: machinesHost.newIdTerminal, readAgain: machinesHost.readAgain, wallNow: () => Date.now(),
  }, (line) => { log.error(line); });
  const changed = (): void => { page.changed(); };
  context.subscriptions.push(page, vscode.commands.registerCommand('wslCare.openLogDatabase', () => { page.show(); }), ...[collector, copier, servers, store].map((source) => ({ dispose: source.onChange(changed) })),
    vscode.workspace.onDidChangeConfiguration((event) => { if (event.affectsConfiguration(`wslCare.${NUMBER_SETTINGS.copyHours.key}`)) { changed(); } }));
}
